using Game.Buildings;
using Game.Common;
using Game.Events;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using FinanceExchange.NaturalDisaster.Domain;
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace FinanceExchange.NaturalDisaster
{
    /// <summary>一次灾害落地的结果（用于公示记录）。</summary>
    internal sealed class DisasterApplyResult
    {
        public bool Applied;

        /// <summary>是否在游戏里真的产生了效果（false = 只做市场层，或降级）。</summary>
        public bool GameSideApplied;

        public string NoteZh = string.Empty;
        public string NoteEn = string.Empty;
        public string PrefabName = string.Empty;

        public int TargetsRequested;
        public int TargetsSelected;

        public float OriginX;
        public float OriginZ;
        public double Radius;

        /// <summary>被创建的事件实体（诊断用；模组**不持有**它的长期引用）。</summary>
        public Entity EventEntity = Entity.Null;
    }

    /// <summary>选中的目标集合。</summary>
    internal sealed class TargetSelection
    {
        public readonly List<Entity> Targets = new List<Entity>();
        public float OriginX;
        public float OriginZ;
        public double Radius;
        public int Requested;
        public int Candidates;

        /// <summary>城市里一个可打击目标都没有（空城 / 尚未加载完）。</summary>
        public bool EmptyCity;
    }

    /// <summary>
    /// 灾害落地器：**只做两件事**——挑目标、创建游戏自己的事件实体。
    ///
    /// 为什么这么薄：初始化、公示（EventJournal）、摧毁簿记（废墟 / 电网 / 水网）、
    /// 预警联动、超量自动删除，全部由游戏自己的系统完成（证据见 docs/IL-EVIDENCE.md）。
    /// 本模组**绝不**手工写 <c>Destroyed</c> / <c>OnFire</c> —— 那会绕过游戏的簿记并污染存档。
    /// </summary>
    internal static class DisasterApplier
    {
        /// <summary>
        /// 把一场灾害落到游戏里。
        /// </summary>
        /// <param name="entityManager">世界实体管理器。</param>
        /// <param name="catalog">运行时 prefab 枚举结论。</param>
        /// <param name="definition">灾害定义。</param>
        /// <param name="severity">严重度 1..4。</param>
        /// <param name="allowDestruction">设置项：是否允许摧毁建筑。</param>
        /// <param name="rng">确定性随机（落点用）。</param>
        /// <param name="frame">当前帧（写入 Duration）。</param>
        public static DisasterApplyResult Apply(
            EntityManager entityManager,
            DisasterPrefabCatalog catalog,
            DisasterDefinition definition,
            int severity,
            bool allowDestruction,
            DisasterRandom rng,
            int frame)
        {
            DisasterApplyResult result = new DisasterApplyResult();
            if (definition == null)
            {
                result.NoteZh = "灾害定义为空。";
                result.NoteEn = "The disaster definition is null.";
                return result;
            }

            int level = DisasterRules.Normalize(severity);
            double radius = DisasterRules.RadiusFor(definition, level);
            int requested = DisasterRules.TargetsFor(definition, level);
            result.TargetsRequested = requested;
            result.Radius = radius;

            try
            {
                if (definition.Simulated)
                {
                    return ApplySimulated(entityManager, catalog, definition, level, requested, radius, allowDestruction, rng, frame, result);
                }

                return ApplyReal(entityManager, catalog, definition, level, requested, radius, rng, frame, result);
            }
            catch (Exception exception)
            {
                result.Applied = false;
                result.GameSideApplied = false;
                result.NoteZh = "落地失败（已安全降级为仅市场层）：" + exception.GetType().Name + ": " + exception.Message;
                result.NoteEn = "Applying the disaster failed and degraded to market-only: " + exception.Message;
                ModDiagnostics.Warn("Disaster apply failed (" + definition.Id + "): " + exception.Message);
                return result;
            }
        }

        // =====================================================================
        // 真实灾害：实例化游戏自己的事件 prefab
        // =====================================================================

        private static DisasterApplyResult ApplyReal(
            EntityManager entityManager,
            DisasterPrefabCatalog catalog,
            DisasterDefinition definition,
            int severity,
            int requested,
            double radius,
            DisasterRandom rng,
            int frame,
            DisasterApplyResult result)
        {
            Entity prefab = catalog.EntityFor(definition.Id);
            if (prefab == Entity.Null)
            {
                result.Applied = false;
                result.GameSideApplied = false;
                result.NoteZh = "游戏里没有找到该灾害的 prefab，本次只做了市场层冲击。";
                result.NoteEn = "No prefab for this disaster was found; only the market shock was applied.";
                return result;
            }

            result.PrefabName = catalog.NameFor(definition.Id);

            // 挑目标：把落点写进 TargetElement，游戏的 InitializeSystem 就会围绕它初始化
            // （气象现象会以首个目标的坐标作为现象中心，火会从这些目标烧起）。
            TargetSelection selection = DisasterTargetSelector.Select(entityManager, radius, requested, rng);
            result.TargetsSelected = selection.Targets.Count;
            result.OriginX = selection.OriginX;
            result.OriginZ = selection.OriginZ;

            if (selection.EmptyCity)
            {
                result.Applied = false;
                result.GameSideApplied = false;
                result.NoteZh = "城市里还没有可作为目标的建筑或树木，本次只做了市场层冲击。";
                result.NoteEn = "The city has no building or tree to target yet; only the market shock was applied.";
                return result;
            }

            Entity eventEntity = CreateEventEntity(
                entityManager, prefab, selection.Targets, DisasterRules.EventFramesFor(severity), frame);

            result.Applied = true;
            result.GameSideApplied = true;
            result.EventEntity = eventEntity;
            result.NoteZh = "已按游戏自身的灾害管线创建事件实体（触发点 "
                + selection.OriginX.ToString("0") + ", " + selection.OriginZ.ToString("0") + "）。";
            result.NoteEn = "An event entity was created through the game's own disaster pipeline.";
            return result;
        }

        // =====================================================================
        // 模拟灾害：用游戏的「摧毁」事件 prefab 打一圈目标
        // =====================================================================

        private static DisasterApplyResult ApplySimulated(
            EntityManager entityManager,
            DisasterPrefabCatalog catalog,
            DisasterDefinition definition,
            int severity,
            int requested,
            double radius,
            bool allowDestruction,
            DisasterRandom rng,
            int frame,
            DisasterApplyResult result)
        {
            result.PrefabName = catalog.DestructionSourceName;

            if (!allowDestruction)
            {
                // 模拟灾害的全部效果都来自目标列表；不允许摧毁时它没有任何表现方式，
                // 因此如实报告"只做了市场层"，绝不去伪造别的效果。
                result.Applied = false;
                result.GameSideApplied = false;
                result.NoteZh = "设置关闭了「允许摧毁建筑」，模拟灾害没有别的表现方式，本次只做了市场层冲击。";
                result.NoteEn = "Building destruction is disabled and a simulated disaster has no other effect, "
                    + "so only the market shock was applied.";
                return result;
            }

            TargetSelection selection = DisasterTargetSelector.Select(entityManager, radius, requested, rng);
            result.TargetsSelected = selection.Targets.Count;
            result.OriginX = selection.OriginX;
            result.OriginZ = selection.OriginZ;

            if (selection.EmptyCity || selection.Targets.Count == 0)
            {
                result.Applied = false;
                result.GameSideApplied = false;
                result.NoteZh = "落点周围没有可摧毁的建筑或树木，本次只做了市场层冲击。";
                result.NoteEn = "No building or tree was in range; only the market shock was applied.";
                return result;
            }

            if (catalog.DestructionSource != Entity.Null)
            {
                // **首选路径**：实例化游戏自己的「摧毁」类事件 prefab，并把目标写进 TargetElement。
                // 游戏随后会自己产出 Damage + Destroy 子事件，且 m_Event 指向本事件
                // ⇒ 建筑的「摧毁原因」文案与图表都是游戏自己的那一套。
                Entity eventEntity = CreateEventEntity(
                    entityManager, catalog.DestructionSource, selection.Targets,
                    DisasterRules.EventFramesFor(severity), frame);

                result.Applied = true;
                result.GameSideApplied = true;
                result.EventEntity = eventEntity;
                result.NoteZh = "**模拟灾害**：已实例化游戏的「摧毁」事件 prefab（来源 "
                    + catalog.DestructionSourceName + "），摧毁与废墟簿记由游戏完成。";
                result.NoteEn = "**Simulated disaster**: the game's destruction event prefab was instantiated; "
                    + "the destruction and rubble bookkeeping is handled by the game.";
                return result;
            }

            // **降级路径**：没有任何「摧毁」类 prefab 可用时，直接发 Damage + Destroy 子事件，
            // m_Event = Entity.Null（接受"摧毁原因显示未知"）。
            int created = SendRawDestroyEvents(entityManager, selection.Targets, frame);
            result.Applied = created > 0;
            result.GameSideApplied = created > 0;
            result.NoteZh = "**模拟灾害**：未找到游戏的「摧毁」事件 prefab，已降级为直接下发 "
                + created + " 组损伤/摧毁事件（来源为空，摧毁原因文案可能显示未知）。";
            result.NoteEn = "**Simulated disaster**: no destruction event prefab was found, so "
                + created + " raw damage/destroy event pair(s) were sent (no source, the 'destroyed by' text may read unknown).";
            return result;
        }

        /// <summary>
        /// **唯一的实体创建点**：与游戏自己的 <c>WeatherHazardSystem/WeatherHazardJob::CreateWeatherEvent</c>
        /// 逐字同路径 —— <c>CreateEntity(EventData.m_Archetype)</c> + <c>SetComponent(PrefabRef)</c>，
        /// 再补上游戏初始化时需要读到的 <c>TargetElement</c> / <c>Duration</c>。
        /// </summary>
        private static Entity CreateEventEntity(
            EntityManager entityManager,
            Entity prefab,
            List<Entity> targets,
            int durationFrames,
            int frame)
        {
            EventData eventData = entityManager.GetComponentData<EventData>(prefab);

            // ⚠️ 这里刻意用 **两参数** 的 `CreateEntity(EntityArchetype, NativeArray<Entity>)`：
            // 一参数的 `CreateEntity(archetype)` 在重载解析时会碰到
            // `CreateEntity(ReadOnlySpan<ComponentType>)`，而 net48 没有 ReadOnlySpan
            // （游戏自带的 System.Memory.dll 只是 facade），会报 CS0518。
            // 两参数写法按 arity 过滤掉那个重载，因此编译干净、语义完全等价。
            Entity eventEntity;
            NativeArray<Entity> created = new NativeArray<Entity>(1, Allocator.Temp);
            try
            {
                entityManager.CreateEntity(eventData.m_Archetype, created);
                eventEntity = created[0];
            }
            finally
            {
                created.Dispose();
            }

            entityManager.SetComponentData(eventEntity, new PrefabRef(prefab));

            // TargetElement：EventPrefab 的 archetype 是否带它取决于 prefab 上挂了哪些
            // ComponentBase（气象/摧毁/火灾都会带上，但不做假设 —— 缺了就补）。
            DynamicBuffer<TargetElement> buffer;
            if (entityManager.HasBuffer<TargetElement>(eventEntity))
            {
                buffer = entityManager.GetBuffer<TargetElement>(eventEntity);
                buffer.Clear();
            }
            else
            {
                buffer = entityManager.AddBuffer<TargetElement>(eventEntity);
            }

            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    buffer.Add(new TargetElement(targets[i]));
                }
            }

            // Duration：气象现象的初始化会读它（为 0 时由游戏自己随机决定），
            // 摧毁事件则靠它被 EventTickSystem 到期回收 ⇒ 无论如何都要有，避免留下孤儿实体。
            Duration duration = new Duration();
            duration.m_StartFrame = (uint)(frame < 0 ? 0 : frame);
            duration.m_EndFrame = duration.m_StartFrame + (uint)(durationFrames < 1 ? 1 : durationFrames);

            if (entityManager.HasComponent<Duration>(eventEntity))
            {
                entityManager.SetComponentData(eventEntity, duration);
            }
            else
            {
                entityManager.AddComponentData(eventEntity, duration);
            }

            ModDiagnostics.Info("Disaster event created: prefab=" + prefab.Index
                + " targets=" + (targets == null ? 0 : targets.Count)
                + " endFrame=" + duration.m_EndFrame);

            return eventEntity;
        }

        /// <summary>
        /// 降级路径：直接下发 <c>Game.Objects.Damage</c> + <c>Game.Objects.Destroy</c> 子事件。
        ///
        /// 这条路径**只**在没有「摧毁」类 prefab 可用时使用；它仍然走游戏自己的
        /// <c>DamageSystem</c> / <c>DestroySystem</c>（簿记照样由游戏完成），
        /// 唯一差别是摧毁来源为空。
        /// </summary>
        private static int SendRawDestroyEvents(EntityManager entityManager, List<Entity> targets, int frame)
        {
            int created = 0;
            if (targets == null)
            {
                return created;
            }

            for (int i = 0; i < targets.Count; i++)
            {
                Entity target = targets[i];
                if (target == Entity.Null)
                {
                    continue;
                }

                // 损伤事件（游戏 InitializeDestruction 用的就是 (1,0,0)）。
                Entity damageEvent = entityManager.CreateEntity(
                    ComponentType.ReadWrite<Game.Common.Event>(),
                    ComponentType.ReadWrite<Game.Objects.Damage>());
                entityManager.SetComponentData(damageEvent,
                    new Game.Objects.Damage(target, new float3(1f, 0f, 0f)));

                // 摧毁事件（m_Event = Null：接受"摧毁原因显示未知"）。
                Entity destroyEvent = entityManager.CreateEntity(
                    ComponentType.ReadWrite<Game.Common.Event>(),
                    ComponentType.ReadWrite<Game.Objects.Destroy>());
                entityManager.SetComponentData(destroyEvent,
                    new Game.Objects.Destroy(target, Entity.Null));

                created += 1;
            }

            if (created > 0)
            {
                ModDiagnostics.Info("Disaster degraded path: " + created + " raw destroy event pair(s) sent at frame " + frame);
            }

            return created;
        }
    }

    /// <summary>
    /// 目标选择器：在落点半径内按距离挑最接近的建筑 / 树木。
    ///
    /// 目标候选与游戏自己的 <c>m_TargetQuery</c> 保持一致
    /// （<c>Any{Building, Tree}</c>、<c>None{Destroyed, Deleted, Temp}</c>），
    /// 只是这里只取建筑与树木 —— 道路与市民被摧毁/点燃不是玩家期待的效果。
    /// </summary>
    internal static class DisasterTargetSelector
    {
        private const int kMaxAnchorRetries = 5;

        public static TargetSelection Select(
            EntityManager entityManager,
            double radius,
            int maxTargets,
            DisasterRandom rng)
        {
            TargetSelection selection = new TargetSelection();
            selection.Radius = radius;
            selection.Requested = maxTargets < 1 ? 1 : maxTargets;

            List<Entity> candidates = new List<Entity>();
            List<float> xs = new List<float>();
            List<float> zs = new List<float>();

            Collect(entityManager, candidates, xs, zs);

            selection.Candidates = candidates.Count;
            if (candidates.Count == 0)
            {
                selection.EmptyCity = true;
                return selection;
            }

            int wanted = maxTargets < 1 ? 1 : maxTargets;

            // 落点：从候选里确定性地挑一个，再取距它最近的目标。
            // 半径 0（如单栋建筑起火）时目标就是落点自己。
            for (int attempt = 0; attempt < kMaxAnchorRetries; attempt++)
            {
                int anchor = rng.NextInt(candidates.Count);
                float originX = xs[anchor];
                float originZ = zs[anchor];
                selection.OriginX = originX;
                selection.OriginZ = originZ;

                SelectNearest(candidates, xs, zs, originX, originZ, radius, wanted, selection.Targets);

                if (selection.Targets.Count > 0)
                {
                    return selection;
                }

                // 半径太小时（孤立落点）换个落点再试。
            }

            return selection;
        }

        /// <summary>收集建筑与树木的位置（一次灾害只做一次，触发频率很低）。</summary>
        private static void Collect(
            EntityManager entityManager,
            List<Entity> entities,
            List<float> xs,
            List<float> zs)
        {
            CollectQuery(entityManager, entities, xs, zs,
                ComponentType.ReadOnly<Building>(),
                ComponentType.Exclude<Destroyed>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());

            CollectQuery(entityManager, entities, xs, zs,
                ComponentType.ReadOnly<Tree>(),
                ComponentType.Exclude<Destroyed>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
        }

        private static void CollectQuery(
            EntityManager entityManager,
            List<Entity> entities,
            List<float> xs,
            List<float> zs,
            ComponentType required,
            ComponentType exclude0,
            ComponentType exclude1,
            ComponentType exclude2)
        {
            try
            {
                EntityQuery query = entityManager.CreateEntityQuery(required, exclude0, exclude1, exclude2);
                NativeArray<Entity> found = query.ToEntityArray(Allocator.Temp);
                NativeArray<Transform> transforms = query.ToComponentDataArray<Transform>(Allocator.Temp);
                try
                {
                    int count = found.Length < transforms.Length ? found.Length : transforms.Length;
                    for (int i = 0; i < count; i++)
                    {
                        float3 position = transforms[i].m_Position;
                        entities.Add(found[i]);
                        xs.Add(position.x);
                        zs.Add(position.z);
                    }
                }
                finally
                {
                    found.Dispose();
                    transforms.Dispose();
                    query.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Target collection skipped: " + exception.Message);
            }
        }

        /// <summary>
        /// 取距落点最近的目标（半径内）。
        ///
        /// 用**有界插入**而不是全排序：候选可能上万，而目标数最多 160，
        /// 这样单次灾害的开销是 O(候选 × 目标) 且没有额外分配。
        /// </summary>
        private static void SelectNearest(
            List<Entity> candidates,
            List<float> xs,
            List<float> zs,
            float originX,
            float originZ,
            double radius,
            int wanted,
            List<Entity> output)
        {
            output.Clear();
            double radiusSquared = radius <= 0d ? 0d : radius * radius;

            List<double> bestDistances = new List<double>();

            for (int i = 0; i < candidates.Count; i++)
            {
                double dx = xs[i] - originX;
                double dz = zs[i] - originZ;
                double distance = dx * dx + dz * dz;

                if (radiusSquared > 0d && distance > radiusSquared)
                {
                    continue;
                }

                // 半径 0：只取落点自己（浮点误差用 1 个世界单位兜底）。
                if (radiusSquared <= 0d && distance > 1d)
                {
                    continue;
                }

                int insertAt = bestDistances.Count;
                for (int k = 0; k < bestDistances.Count; k++)
                {
                    if (distance < bestDistances[k])
                    {
                        insertAt = k;
                        break;
                    }
                }

                if (insertAt >= wanted)
                {
                    continue;
                }

                bestDistances.Insert(insertAt, distance);
                output.Insert(insertAt, candidates[i]);

                while (output.Count > wanted)
                {
                    output.RemoveAt(output.Count - 1);
                    bestDistances.RemoveAt(bestDistances.Count - 1);
                }
            }
        }
    }
}
