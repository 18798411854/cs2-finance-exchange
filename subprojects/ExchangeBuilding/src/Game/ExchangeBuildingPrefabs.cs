using ExchangeBuilding.Domain;
using Game.Prefabs;
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace ExchangeBuilding
{
    /// <summary>
    /// 交易中心 prefab 的**唯一创建点**（幂等）。
    ///
    /// 做法（探针两轮实测确认过的路径）：
    ///   1. 枚举建筑 prefab，按 <see cref="BuildingRules"/> 的纯函数规则挑一个模板；
    ///   2. `PrefabSystem.DuplicatePrefab(template, "ExchangeTradingCenter")` —— 固定名，**永不改名**；
    ///   3. **显式写** `BuildingData` + `ObjectGeometryData` —— 实测 `CopyEntities` 不生效，
    ///      真正让占地/高度非 0 的就是这两步（见 docs/PROBE.md 第二轮）；
    ///   4. **绝不**加 `Game.Prefabs.Locked`（`Exclude<Locked>` 只看组件存在性，加了菜单就永远看不到它）；
    ///
    /// 只**登记** prefab，**从不放置建筑**。
    /// </summary>
    internal sealed class ExchangeBuildingPrefabs
    {
        public bool Ready;
        public string TemplateName = string.Empty;
        public string TemplateLotText = string.Empty;
        public double TemplateHeight;
        public Entity PrefabEntity = Entity.Null;
        public PrefabBase Prefab;

        /// <summary>派生出来的 prefab 是否可手动放置（建造菜单能找到）。</summary>
        public bool Placeable;

        /// <summary>prefab 上是否还带 <c>Locked</c>（**必须为 false**，否则菜单里看不到）。</summary>
        public bool LockedNow;

        /// <summary>菜单分组名 → 分组实体（枚举时顺便收集，供"模板没有分组"时兜底）。</summary>
        private readonly Dictionary<string, Entity> m_GroupByName = new Dictionary<string, Entity>(StringComparer.OrdinalIgnoreCase);

        /// <summary>最近一次失败的原因（由运行时系统**只报一次**）。空串表示没有失败。</summary>
        public string LastFailureReason = string.Empty;

        /// <summary>模板来源："覆盖"（设置里指定了名字）或"打分"（自动挑选）。</summary>

        public string TemplateSource = string.Empty;

        /// <summary>建造菜单里的分类名（取自 <c>UIObjectData.m_Group</c> 的 prefab 名）。</summary>
        public string MenuGroupName = string.Empty;

        /// <summary>
        /// 确保 prefab 存在（幂等）。返回是否就绪。
        /// </summary>
        public bool Ensure(EntityManager entityManager, PrefabSystem prefabSystem, bool forceRescan, string preferredTemplateName, bool useCustomPrefab)
        {
            if (prefabSystem == null)
            {
                return false;
            }

            if (Ready && !forceRescan && Prefab != null)
            {
                return true;
            }

            try
            {
                // 已经登记过（例如重扫）⇒ 直接复用，绝不重复创建（重复会造出第二个 PrefabID，存档必坏）。
                Entity existing;
                if (TryFindByName(entityManager, prefabSystem, BuildingCatalog.kPrefabName, out existing))
                {
                    PrefabBase prefab;
                    if (prefabSystem.TryGetPrefab(existing, out prefab) && prefab != null)
                    {
                        PrefabEntity = existing;
                        Prefab = prefab;
                        Placeable = DetectPlaceable(entityManager, existing);
                        MenuGroupName = ResolveMenuGroupName(entityManager, prefabSystem, existing);
                        // 旧 prefab 可能没有菜单分组 —— 复用路径也要补写，否则菜单里仍然找不到。
                        ApplyMenuGroup(entityManager, prefabSystem, existing, existing);
                        StripLocked(entityManager, existing);
                        LockedNow = Has<Locked>(entityManager, existing);
                        Ready = true;
                        ModDiagnostics.Info("复用已登记的交易中心 prefab（不重复创建）| 可放置=" + Placeable
                            + " | 菜单分组=" + (string.IsNullOrEmpty(MenuGroupName) ? "(无)" : MenuGroupName)
                   );;
                        return true;
                    }
                }

                // ===== 优先：自家 prefab（需要游戏里已经有包含它的 .cok 资产包）=====
                if (useCustomPrefab)
                {
                    Entity customEntity;
                    if (TryFindByName(entityManager, prefabSystem, BuildingCatalog.kPrefabName, out customEntity))
                    {
                        PrefabBase customPrefab;
                        if (prefabSystem.TryGetPrefab(customEntity, out customPrefab) && customPrefab != null)
                        {
                            PrefabEntity = customEntity;
                            Prefab = customPrefab;
                            Placeable = DetectPlaceable(entityManager, customEntity);
                            MenuGroupName = ResolveMenuGroupName(entityManager, prefabSystem, customEntity);
                            StripLocked(entityManager, customEntity);
                            LockedNow = Has<Locked>(entityManager, customEntity);
                            TemplateName = customPrefab.name + " (custom)";
                            TemplateSource = "自家 prefab";
                            Ready = true;
                            ModDiagnostics.Info("使用自家 prefab: " + customPrefab.name
                                + " | 可放置=" + Placeable
                                + " | 已锁定=" + LockedNow
                                + " | 菜单分组=" + (string.IsNullOrEmpty(MenuGroupName) ? "(无)" : MenuGroupName));
                            return true;
                        }
                    }

                    ModDiagnostics.Warn("设置里开了「使用自家 prefab」，但游戏里找不到 ExchangeTradingCenter"
                        + "（多半是没有对应的 .cok 资产包）⇒ 已回退到复制游戏自带建筑。");
                }

                List<BuildingCandidate> candidates = Enumerate(entityManager, prefabSystem);
                BuildingRules.TemplateChoice choice = BuildingRules.Choose(candidates, preferredTemplateName);

                // 日志说清"用了谁、为什么"：玩家报了名字之后，一眼就能确认有没有生效。
                if (choice.Index < 0)
                {
                    Ready = false;
                    LastFailureReason = "找不到可用模板（占地 "
                        + BuildingCatalog.kMinLotArea + "~" + BuildingCatalog.kMaxLotArea
                        + " 格²、必须可手动放置、非区划/签名/独特/升级件）"
                        + (choice.OverrideMissed ? "；" + choice.OverrideMissedReason : "");
                    return false; // 告警由运行时系统统一打，且**只打一次**
                }

                LastFailureReason = string.Empty;
                if (choice.OverrideMissed)
                {
                    LastFailureReason = "模板覆盖未生效：" + choice.OverrideMissedReason + " ⇒ 已回退到自动打分。";
                }

                int best = choice.Index;
                BuildingCandidate chosen = candidates[best];
                TemplateSource = choice.FromOverride ? "覆盖" : "打分";
                ModDiagnostics.Info("当前使用模板 = " + chosen.Name
                    + "（来源：" + TemplateSource + "）"
                    + (choice.FromOverride ? "" : "—— 按「可放置 + 体量 + 机构气质」自动挑"));

                // 前 5 名候选（名字/占地/高度/得分）⇒ 玩家可以看着名字挑，再填进设置里。
                DumpTopCandidates(candidates, chosen.Name);
                ModDiagnostics.Info("选中理由 = " + BuildingRules.ExplainChoice(chosen, choice.FromOverride));

                TemplateName = chosen.Name;
                TemplateLotText = chosen.LotText();
                TemplateHeight = chosen.Height;

                Entity templateEntity;
                if (!TryFindByName(entityManager, prefabSystem, chosen.Name, out templateEntity))
                {
                    ModDiagnostics.Warn("选中模板但找不到实体：" + chosen.Name);
                    Ready = false;
                    return false;
                }

                PrefabBase template = prefabSystem.GetPrefab<PrefabBase>(templateEntity);
                if (template == null)
                {
                    ModDiagnostics.Warn("拿不到模板 PrefabBase：" + chosen.Name);
                    Ready = false;
                    return false;
                }

                PrefabBase clone = prefabSystem.DuplicatePrefab(template, BuildingCatalog.kPrefabName);
                if (clone == null)
                {
                    ModDiagnostics.Warn("DuplicatePrefab 返回 null：" + chosen.Name);
                    Ready = false;
                    return false;
                }

                Entity cloneEntity;
                if (!prefabSystem.TryGetEntity(clone, out cloneEntity))
                {
                    ModDiagnostics.Warn("登记后拿不到 prefab 实体。");
                    Ready = false;
                    return false;
                }

                // ===== 几何：实测只有显式写入有效 =====
                string buildingWrite = CopyBuildingData(entityManager, templateEntity, cloneEntity);
                string geometryWrite = CopyGeometryData(entityManager, templateEntity, cloneEntity);

                // ===== 菜单分组：同样必须显式写入 =====
                // 实测 `ChirperPark03` 的克隆体 `UIObjectData.m_Group == Null` ⇒ 建造菜单里没有槽位
                // ⇒「可放置 + 已解锁」也永远找不到。这里按"模板自带 → 兜底 LargeParks → 任意分组"取值写入。
                string groupNote = ApplyMenuGroup(entityManager, prefabSystem, templateEntity, cloneEntity);

                // ===== 绝不给 prefab 加 Locked =====
                //
                // 踩过的坑（玩家实测两次"菜单里找不到"）：
                //   ECS 的 `Exclude<Locked>` 是**按组件存在性**过滤的，**不看启用状态**。
                //   所以只要实体上有 Locked 组件（哪怕 SetComponentEnabled(false)），
                //   所有 `WithNone<Locked>()` 的查询（菜单/建造工具就是这类）就再也看不到它。
                //
                // 因此：创建时**不加** Locked；若发现遗留的（旧版本存档/被模板带进来的）就**移除**。
                // "每城一个"改由运行时的 Destroy 拆多余来保证，不依赖菜单遮蔽。
                string lockState = "未加锁";
                try
                {
                    if (entityManager.HasComponent<Locked>(cloneEntity))
                    {
                        entityManager.RemoveComponent<Locked>(cloneEntity);
                        lockState = "已移除遗留 Locked";
                    }
                }
                catch (Exception exception)
                {
                    lockState = "移除遗留 Locked 失败(" + exception.Message + ")";
                }

                PrefabEntity = cloneEntity;
                Prefab = clone;
                Ready = true;

                MenuGroupName = ResolveMenuGroupName(entityManager, prefabSystem, cloneEntity);
                Placeable = DetectPlaceable(entityManager, cloneEntity);

                ModDiagnostics.Info("交易中心 prefab 就绪: " + BuildingCatalog.kPrefabName
                    + " | 模板 " + TemplateName + " (" + TemplateLotText + ", 高 " + TemplateHeight.ToString("0.0") + " m)"
                    + " | BuildingData " + buildingWrite
                    + " | ObjectGeometry " + geometryWrite
                    + " | Locked " + lockState);

                // 玩家实测：区划建筑派生出来也进不了建造菜单。这两行就是判据。
                LockedNow = Has<Locked>(entityManager, cloneEntity);
                ModDiagnostics.Info("prefab 可放置 = " + (Placeable ? "true" : "false")
                    + " | 已锁定=" + (LockedNow ? "true" : "false")
                    + " | zoned(区划)=" + Has<Game.Prefabs.SpawnableBuildingData>(entityManager, cloneEntity)
                    + " | placeableObject=" + Has<PlaceableObjectData>(entityManager, cloneEntity)
                    + " | 菜单分组=" + (string.IsNullOrEmpty(MenuGroupName) ? "(无)" : MenuGroupName)
                    + " | 分组写入=" + groupNote);
                ModDiagnostics.Info("去哪儿找：建造菜单 → 公园和广场 → " + BuildingCatalog.kPrimaryMenuGroupZh
                    + "（" + BuildingCatalog.kPrimaryMenuGroup + "）；若上面的菜单分组不是它，以日志为准。");

                if (!Placeable)
                {
                    ModDiagnostics.Warn("该 prefab **不可手动放置** ⇒ 玩家会在建造菜单里找不到它。"
                        + "把上面这行日志发回来，我按「可放置模板」重新选型。");
                }
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("登记交易中心 prefab 失败: " + exception.GetType().Name + ": " + exception.Message);
                Ready = false;
                return false;
            }
        }

        /// <summary>把模板的 <c>BuildingData</c>（占地 + 标志）写到克隆体。</summary>
        private static string CopyBuildingData(EntityManager entityManager, Entity template, Entity clone)
        {
            try
            {
                if (!entityManager.HasComponent<BuildingData>(template))
                {
                    return "跳过(模板无 BuildingData)";
                }

                BuildingData data = entityManager.GetComponentData<BuildingData>(template);
                if (entityManager.HasComponent<BuildingData>(clone))
                {
                    entityManager.SetComponentData(clone, data);
                }
                else
                {
                    entityManager.AddComponentData(clone, data);
                }

                return "成功(" + data.m_LotSize.x + "x" + data.m_LotSize.y + ")";
            }
            catch (Exception exception)
            {
                return "失败(" + exception.Message + ")";
            }
        }

        /// <summary>把模板的 <c>ObjectGeometryData</c>（尺寸/包围盒）写到克隆体。</summary>
        private static string CopyGeometryData(EntityManager entityManager, Entity template, Entity clone)
        {
            try
            {
                if (!entityManager.HasComponent<ObjectGeometryData>(template))
                {
                    return "跳过(模板无 ObjectGeometryData)";
                }

                ObjectGeometryData data = entityManager.GetComponentData<ObjectGeometryData>(template);
                if (entityManager.HasComponent<ObjectGeometryData>(clone))
                {
                    entityManager.SetComponentData(clone, data);
                }
                else
                {
                    entityManager.AddComponentData(clone, data);
                }

                return "成功(高 " + data.m_Size.y.ToString("0.0") + " m)";
            }
            catch (Exception exception)
            {
                return "失败(" + exception.Message + ")";
            }
        }

        /// <summary>枚举全部建筑 prefab（带统计标志），供纯函数规则挑选。</summary>
        public List<BuildingCandidate> Enumerate(EntityManager entityManager, PrefabSystem prefabSystem, bool collectGroups = true)
        {
            if (collectGroups)
            {
                m_GroupByName.Clear();
            }

            List<BuildingCandidate> list = new List<BuildingCandidate>();

            try
            {
                EntityQuery query = entityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<BuildingData>(),
                    ComponentType.ReadOnly<PrefabData>());

                NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
                try
                {
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity entity = entities[i];
                        BuildingCandidate candidate = new BuildingCandidate();

                        try
                        {
                            candidate.Name = prefabSystem.GetPrefabName(entity);
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        if (string.IsNullOrEmpty(candidate.Name))
                        {
                            continue;
                        }

                        try
                        {
                            BuildingData data = entityManager.GetComponentData<BuildingData>(entity);
                            candidate.LotWidth = data.m_LotSize.x;
                            candidate.LotHeight = data.m_LotSize.y;
                        }
                        catch (Exception)
                        {
                            candidate.LotWidth = 0;
                            candidate.LotHeight = 0;
                        }

                        try
                        {
                            if (entityManager.HasComponent<ObjectGeometryData>(entity))
                            {
                                candidate.Height = entityManager.GetComponentData<ObjectGeometryData>(entity).m_Size.y;
                            }
                        }
                        catch (Exception)
                        {
                            candidate.Height = 0f;
                        }

                        candidate.HasServiceObject = Has<ServiceObjectData>(entityManager, entity);
                        candidate.HasUniqueObject = Has<Game.Objects.UniqueObject>(entityManager, entity);
                        candidate.HasServiceUpgrade = Has<ServiceUpgradeData>(entityManager, entity);
                        candidate.HasSignatureBuilding = Has<SignatureBuildingData>(entityManager, entity);

                        // ===== 可手动放置（玩家实测"菜单里找不到"就是这三项决定的）=====
                        candidate.HasLocked = Has<Locked>(entityManager, entity);
                        candidate.HasSpawnableBuilding = Has<SpawnableBuildingData>(entityManager, entity);
                        candidate.HasPlaceableObject = Has<PlaceableObjectData>(entityManager, entity);

                        if (candidate.HasPlaceableObject)
                        {
                            try
                            {
                                candidate.ConstructionCost = (int)entityManager
                                    .GetComponentData<PlaceableObjectData>(entity).m_ConstructionCost;
                            }
                            catch (Exception)
                            {
                                candidate.ConstructionCost = 0;
                            }
                        }

                        try
                        {
                            if (entityManager.HasComponent<UIObjectData>(entity))
                            {
                                Entity group = entityManager.GetComponentData<UIObjectData>(entity).m_Group;
                                candidate.HasUIGroup = group != Entity.Null;
                                candidate.MenuGroupName = SafeGroupName(prefabSystem, group);

                                // 顺便把"分组名 → 实体"记下来：模板自己没分组时要用它兜底。
                                if (collectGroups && group != Entity.Null)
                                {
                                    string groupName = SafeGroupName(prefabSystem, group);
                                    if (!string.IsNullOrEmpty(groupName) && !m_GroupByName.ContainsKey(groupName))
                                    {
                                        m_GroupByName[groupName] = group;
                                    }
                                }
                            }
                        }
                        catch (Exception)
                        {
                            candidate.HasUIGroup = false;
                        }

                        list.Add(candidate);
                    }
                }
                finally
                {
                    entities.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("建筑枚举失败: " + exception.Message);
            }

            return list;
        }

        private static bool Has<T>(EntityManager entityManager, Entity entity) where T : struct, IComponentData
        {
            try
            {
                return entityManager.HasComponent<T>(entity);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>按 prefab 名找实体。</summary>
        public static bool TryFindByName(EntityManager entityManager, PrefabSystem prefabSystem, string name, out Entity entity)
        {
            entity = Entity.Null;
            if (string.IsNullOrEmpty(name) || prefabSystem == null)
            {
                return false;
            }

            try
            {
                EntityQuery query = entityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<BuildingData>(),
                    ComponentType.ReadOnly<PrefabData>());

                NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
                try
                {
                    for (int i = 0; i < entities.Length; i++)
                    {
                        string candidate;
                        try
                        {
                            candidate = prefabSystem.GetPrefabName(entities[i]);
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                        {
                            entity = entities[i];
                            return true;
                        }
                    }
                }
                finally
                {
                    entities.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("按名查找 prefab 失败: " + exception.Message);
            }

            return false;
        }

        /// <summary>
        /// 派生 prefab 是否**可手动放置**。
        /// 判据：有 <c>PlaceableObjectData</c>、没有 <c>SpawnableBuildingData</c>（区划专属）。
        /// </summary>
        public static bool DetectPlaceable(EntityManager entityManager, Entity entity)
        {
            try
            {
                return entityManager.HasComponent<PlaceableObjectData>(entity)
                    && !entityManager.HasComponent<SpawnableBuildingData>(entity);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>把 <c>UIObjectData.m_Group</c> 解析成分类名（拿不到就返回空串）。</summary>
        public static string ResolveMenuGroupName(EntityManager entityManager, PrefabSystem prefabSystem, Entity entity)
        {
            try
            {
                if (prefabSystem == null || !entityManager.HasComponent<UIObjectData>(entity))
                {
                    return string.Empty;
                }

                Entity group = entityManager.GetComponentData<UIObjectData>(entity).m_Group;
                if (group == Entity.Null)
                {
                    return string.Empty;
                }

                return prefabSystem.GetPrefabName(group);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// 打前 5 名候选（**只列可用的**），并提示怎么换成其中一个。
        /// 这样玩家不用猜名字，直接从日志里挑。
        /// </summary>
        private static void DumpTopCandidates(List<BuildingCandidate> candidates, string chosenName)
        {
            List<BuildingCandidate> usable = new List<BuildingCandidate>();
            for (int i = 0; i < candidates.Count; i++)
            {
                string reason;
                if (BuildingRules.IsUsable(candidates[i], out reason))
                {
                    usable.Add(candidates[i]);
                }
            }

            usable.Sort(CompareByScoreDescending);
            ModDiagnostics.Info("候选前 5（按得分；可用候选共 " + usable.Count + " 个）:");
            // 每人一行、信息齐全，方便直接复制：
            //   候选 1: <名> | 占地 6x6 (36 格2) | 高 42.0m | 得分 3140 | 组=LargeParks
            for (int i = 0; i < usable.Count && i < 5; i++)
            {
                BuildingCandidate candidate = usable[i];
                ModDiagnostics.Info("候选 " + (i + 1) + ": " + candidate.Name
                    + " | 占地 " + candidate.LotText()
                    + " | 高 " + candidate.Height.ToString("0.0") + "m"
                    + " | 得分 " + BuildingRules.Score(candidate)
                    + " | 组=" + (string.IsNullOrEmpty(candidate.MenuGroupName) ? "(无)" : candidate.MenuGroupName)
                    + (string.Equals(candidate.Name, chosenName, StringComparison.OrdinalIgnoreCase) ? "  <= 当前使用" : ""));
            }

            ModDiagnostics.Info("若想换成上面某一个，请在设置里填「指定模板 prefab 名」= <名>（留空=自动挑）");
        }

        private static int CompareByScoreDescending(BuildingCandidate a, BuildingCandidate b)
        {
            int scoreA = BuildingRules.Score(a);
            int scoreB = BuildingRules.Score(b);
            if (scoreA != scoreB)
            {
                return scoreB.CompareTo(scoreA);
            }

            return string.CompareOrdinal(a.Name, b.Name);
        }

        /// <summary>
        /// 给克隆体**显式写入** `UIObjectData.m_Group`（菜单归属）。
        ///
        /// 取值优先级：
        ///   1. **模板自带的**分组（最贴近原建筑的位置）；
        ///   2. 枚举时收集到的 `LargeParks`（实测交易中心最合适的位置：公园和广场 → 大型公园）；
        ///   3. 任意一个已知分组（保证至少有槽位）。
        ///
        /// 写不进去就返回原因，由调用方打进日志（`(无)` + WARN 是玩家"永远找不到"的直接判据）。
        /// </summary>
        private string ApplyMenuGroup(EntityManager entityManager, PrefabSystem prefabSystem,
            Entity templateEntity, Entity cloneEntity)
        {
            Entity group = Entity.Null;
            string source = string.Empty;

            // 1) 模板自带
            try
            {
                if (entityManager.HasComponent<UIObjectData>(templateEntity))
                {
                    UIObjectData templateData = entityManager.GetComponentData<UIObjectData>(templateEntity);
                    if (templateData.m_Group != Entity.Null)
                    {
                        group = templateData.m_Group;
                        source = "模板";
                    }
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("读模板分组失败: " + exception.Message);
            }

            // 2) / 3) 兜底
            if (group == Entity.Null && BuildingRules.ShouldUseFallbackMenuGroup(true))
            {
                Entity fallback;
                if (m_GroupByName.TryGetValue(BuildingCatalog.kPrimaryMenuGroup, out fallback))
                {
                    group = fallback;
                    source = "兜底:" + BuildingCatalog.kPrimaryMenuGroup;
                }
                else if (m_GroupByName.Count > 0)
                {
                    foreach (KeyValuePair<string, Entity> pair in m_GroupByName)
                    {
                        group = pair.Value;
                        source = "兜底(任意):" + pair.Key;
                        break;
                    }
                }
            }

            if (group == Entity.Null)
            {
                return "失败(没有可用分组)";
            }

            try
            {
                UIObjectData data;
                if (entityManager.HasComponent<UIObjectData>(cloneEntity))
                {
                    data = entityManager.GetComponentData<UIObjectData>(cloneEntity);
                    data.m_Group = group;
                    entityManager.SetComponentData(cloneEntity, data);
                }
                else
                {
                    data = new UIObjectData();
                    data.m_Group = group;
                    data.m_Priority = 0;
                    entityManager.AddComponentData(cloneEntity, data);
                }

                return "成功(" + source + " → " + SafeGroupName(prefabSystem, group) + ")";
            }
            catch (Exception exception)
            {
                return "失败(" + exception.Message + ")";
            }
        }

        /// <summary>安全地取分组 prefab 名（拿不到返回空串）。</summary>
        private static string SafeGroupName(PrefabSystem prefabSystem, Entity group)
        {
            try
            {
                return prefabSystem == null ? string.Empty : prefabSystem.GetPrefabName(group);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// **移除** prefab 上的 <c>Locked</c>（如果有）。
        ///
        /// 这是"菜单里找不到"的根治手段：`Exclude<Locked>` 只看组件存在性，
        /// 所以只要组件还在，prefab 就被菜单挡住 —— 哪怕它是 disabled 状态。
        /// </summary>
        public static bool StripLocked(EntityManager entityManager, Entity entity)
        {
            try
            {
                if (!entityManager.HasComponent<Locked>(entity))
                {
                    return false;
                }

                entityManager.RemoveComponent<Locked>(entity);
                ModDiagnostics.Info("已移除 prefab 上的 Locked（否则建造菜单会看不到它）。");
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("移除 Locked 失败: " + exception.Message
                    + " —— 建造菜单里可能仍看不到交易中心。");
                return false;
            }
        }
    }
}
