using ExchangeBuilding.Domain;
using Game;
using Game.Prefabs;
using Game.Simulation;
using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Entities;

namespace ExchangeBuilding
{
    /// <summary>
    /// 只读探针系统：回答可行性报告 §十一 的 5 个待验证项。
    ///
    /// 它**只**做四件事，且每件都写日志：
    ///   ① 枚举游戏里全部建筑 prefab（名字 / 占地 / 高度 / 是否为服务或独特建筑）⇒ 回答"有没有合适的模板"；
    ///   ② 按 <see cref="BuildingRules"/> 的纯函数规则挑一个模板 ⇒ 回答"模板是谁、多大、多高"；
    ///   ③ <c>DuplicatePrefab</c> + <c>AddPrefab</c>（AddPrefab 在 Duplicate 内部完成）⇒ 回答"运行时能否造出 prefab"；
    ///      并回读 <c>Locked</c> / <c>IsAvailable</c> / <c>thumbnailUrl</c> / 占地 ⇒ 回答"菜单是否可见、缩略图是否正常"；
    ///   ④ 可选的 <c>Locked</c> 开关实验（默认开）⇒ 回答"遮蔽菜单"方案能不能成立。
    ///
    /// **绝不放置建筑、绝不修改已有 prefab**（安全边界）。
    /// </summary>
    public sealed class BuildingPrefabProbeSystem : GameSystemBase
    {
        /// <summary>探针专用 prefab 名（与产品的 kPrefabName 区分，避免互相干扰）。</summary>
        private const string kProbePrefabName = "ExchangeTradingCenter_Probe";

        private const int kMaxListedCandidates = 120;
        private const int kMaxListedRealNames = 20;
        /// <summary>每阶段之间的等待帧数（60 帧 ≈ 1 游戏秒）。</summary>
        private const int kStageGapFrames = 60;

        /// <summary>Locked 开关实验保持时长（帧）：10 游戏秒。</summary>
        private const int kLockHoldFrames = 600;

        /// <summary>最大重试次数（等 prefab 数据库就绪）。</summary>
        private const int kMaxAttempts = 90;

        private enum Stage
        {
            Waiting = 0,
            Enumerated = 1,
            Duplicated = 2,
            GeometryRecheck = 3,
            LockedOn = 4,
            Finished = 5
        }

        private PrefabSystem m_PrefabSystem;
        private SimulationSystem m_SimulationSystem;
        private TimeSystem m_TimeSystem;

        private Stage m_Stage = Stage.Waiting;
        private int m_NextStageFrame;
        private int m_Attempts;
        private bool m_Aborted;

        private PrefabBase m_Clone;
        private Entity m_CloneEntity = Entity.Null;
        private Entity m_TemplateEntity = Entity.Null;
        private string m_ChosenName = string.Empty;
        private BuildingCandidate m_Chosen;

        protected override void OnCreate()
        {
            base.OnCreate();

            try
            {
                m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
                m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
                m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            }
            catch (Exception exception)
            {
                m_Aborted = true;
                ModDiagnostics.Warn("Probe OnCreate failed: " + exception.Message);
            }
        }

        protected override void OnUpdate()
        {
            if (m_Aborted || m_Stage == Stage.Finished)
            {
                return;
            }

            Setting setting = Setting.Current;
            if (setting == null || !setting.ProbeEnabled)
            {
                if (m_Stage == Stage.Waiting)
                {
                    m_Stage = Stage.Finished; // 探针被关掉：直接退出，不写任何日志噪声
                }

                return;
            }

            int frame = CurrentFrame();
            if (frame < m_NextStageFrame)
            {
                return;
            }

            try
            {
                switch (m_Stage)
                {
                    case Stage.Waiting:
                        RunEnumerate(setting, frame);
                        break;

                    case Stage.Enumerated:
                        RunDuplicate(setting, frame);
                        break;

                    case Stage.Duplicated:
                        RunGeometryRecheck(frame);
                        break;

                    case Stage.GeometryRecheck:
                        RunLockTest(setting, frame);
                        break;

                    case Stage.LockedOn:
                        RunLockRestore(frame);
                        break;
                }
            }
            catch (Exception exception)
            {
                m_Aborted = true;
                m_Stage = Stage.Finished;
                ModDiagnostics.Warn("Probe aborted: " + exception.GetType().Name + ": " + exception.Message);
                ModDiagnostics.Warn("Probe 已中止；未放置任何建筑，未修改任何已有 prefab。");
            }
        }

        // =====================================================================
        // ① + ② 枚举与挑选
        // =====================================================================

        private void RunEnumerate(Setting setting, int frame)
        {
            m_Attempts += 1;

            List<BuildingCandidate> candidates = EnumerateBuildings(out int total);

            if (candidates.Count == 0)
            {
                if (m_Attempts >= kMaxAttempts)
                {
                    m_Aborted = true;
                    m_Stage = Stage.Finished;
                    ModDiagnostics.Warn("枚举不到任何建筑 prefab（已重试 " + m_Attempts + " 次）。"
                        + "可能 prefab 数据库尚未就绪；请确认是在**载入城市后**查看日志。");
                    return;
                }

                m_NextStageFrame = frame + kStageGapFrames;
                return;
            }

            LogHeader("① 建筑 prefab 枚举");
            ModDiagnostics.Info("枚举到建筑 prefab 共 " + total + " 个（可参与挑选的候选 " + candidates.Count + " 个）");

            int best = BuildingRules.PickBest(candidates);
            if (best < 0)
            {
                m_Aborted = true;
                m_Stage = Stage.Finished;
                ModDiagnostics.Warn("没有满足条件的模板（最小占地 " + BuildingCatalog.kMinLotArea + " 格²、排除服务/独特/签名/升级件）。");
                DumpCandidates(setting, candidates);
                return;
            }

            m_Chosen = candidates[best];
            m_ChosenName = m_Chosen.Name;

            // **真实 prefab 名**单独列一份：第一轮就是被"显示名 ≠ prefab 名"坑过一次。
            DumpRealNames(setting, candidates);
            DumpPlaceableCandidates(setting, candidates);
            DumpCandidates(setting, candidates);

            LogHeader("② 模板挑选结论");
            ModDiagnostics.Info("模板 prefab 名 : " + m_ChosenName);
            ModDiagnostics.Info("占地           : " + m_Chosen.LotWidth + " x " + m_Chosen.LotHeight
                + " 格 (" + m_Chosen.LotArea() + " 格² ≈ " + (m_Chosen.LotWidth * 8) + "m x " + (m_Chosen.LotHeight * 8) + "m)");
            ModDiagnostics.Info("模型高度       : " + m_Chosen.Height.ToString("0.0") + " m");
            ModDiagnostics.Info("服务/独特/升级/签名: "
                + (m_Chosen.HasServiceObject ? "service " : "")
                + (m_Chosen.HasUniqueObject ? "unique " : "")
                + (m_Chosen.HasServiceUpgrade ? "upgrade " : "")
                + (m_Chosen.HasSignatureBuilding ? "signature " : "")
                + "(全空 = 不带独特功能)");
            ModDiagnostics.Info("名字含首选关键字(" + "Commercial" + " 等): "
                + (BuildingCatalog.IsPreferredName(m_ChosenName) ? "是" : "否（退化为任意可用候选）"));
            ModDiagnostics.Info("占地落在允许区间(" + BuildingCatalog.kMinLotArea + "~" + BuildingCatalog.kMaxLotArea + " 格²): "
                + (BuildingRules.IsLotInRange(m_Chosen.LotWidth, m_Chosen.LotHeight) ? "是" : "否"));
            ModDiagnostics.Info("高度是否落在优先区间(" + BuildingCatalog.kMinPreferredHeight + "~" + BuildingCatalog.kMaxPreferredHeight + " m): "
                + (BuildingRules.IsHeightPreferred(m_Chosen.Height) ? "是" : "否（可能读不到高度）"));

            m_Stage = Stage.Enumerated;
            m_NextStageFrame = frame + kStageGapFrames;
        }

        /// <summary>枚举全部建筑 prefab，并只保留"可用候选"（返回的列表包含被排除项，供日志对照）。</summary>
        private List<BuildingCandidate> EnumerateBuildings(out int total)
        {
            List<BuildingCandidate> all = new List<BuildingCandidate>();
            total = 0;

            EntityQuery query = GetEntityQuery(
                ComponentType.ReadOnly<BuildingData>(),
                ComponentType.ReadOnly<PrefabData>());

            NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
            try
            {
                total = entities.Length;
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity entity = entities[i];

                    BuildingCandidate candidate = new BuildingCandidate();
                    candidate.Name = SafeName(entity);
                    if (string.IsNullOrEmpty(candidate.Name))
                    {
                        continue;
                    }

                    try
                    {
                        BuildingData buildingData = EntityManager.GetComponentData<BuildingData>(entity);
                        candidate.LotWidth = buildingData.m_LotSize.x;
                        candidate.LotHeight = buildingData.m_LotSize.y;
                    }
                    catch (Exception)
                    {
                        candidate.LotWidth = 0;
                        candidate.LotHeight = 0;
                    }

                    candidate.Height = SafeHeight(entity);
                    candidate.HasServiceObject = SafeHasComponent<ServiceObjectData>(entity);
                    candidate.HasUniqueObject = SafeHasComponent<Game.Objects.UniqueObject>(entity);
                    candidate.HasServiceUpgrade = SafeHasComponent<ServiceUpgradeData>(entity);
                    candidate.HasSignatureBuilding = SafeHasComponent<SignatureBuildingData>(entity);

                    all.Add(candidate);
                }
            }
            finally
            {
                entities.Dispose();
            }

            all.Sort(CompareByScoreDescending);
            return all;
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
        /// 「外观候选」清单：只列**可手动放置**（有 PlaceableObjectData、无 SpawnableBuildingData）的建筑，
        /// 按占地降序，并标出是否 signature / unique / service。
        ///
        /// 用途：想找"圆形/穹顶/大体量"的现成模板时，靠这份表在游戏里逐个看外观，
        /// 因为**离线无法判断模型长什么样**（网格在资产包里）。
        /// </summary>
        private void DumpPlaceableCandidates(Setting setting, List<BuildingCandidate> candidates)
        {
            if (setting.ListedCandidates <= 0)
            {
                return;
            }

            List<BuildingCandidate> placeable = new List<BuildingCandidate>();
            for (int i = 0; i < candidates.Count; i++)
            {
                BuildingCandidate candidate = candidates[i];
                if (candidate.HasPlaceableObject && !candidate.IsZoned())
                {
                    placeable.Add(candidate);
                }
            }

            placeable.Sort(CompareByAreaDescending);

            LogHeader("外观候选（可手动放置的建筑，按占地降序，前 40 个）");
            ModDiagnostics.Info("口径：有 PlaceableObjectData 且无 SpawnableBuildingData（不是区划建筑）");
            for (int i = 0; i < placeable.Count && i < 40; i++)
            {
                BuildingCandidate candidate = placeable[i];
                ModDiagnostics.Info("  " + (i + 1) + ". " + candidate.Name
                    + " | 占地 " + candidate.LotText()
                    + " | 高 " + candidate.Height.ToString("0.0") + " m"
                    + (candidate.HasSignatureBuilding ? " | signature" : "")
                    + (candidate.HasUniqueObject ? " | unique" : "")
                    + (candidate.HasServiceObject ? " | service" : "")
                    + (candidate.HasServiceUpgrade ? " | upgrade" : ""));
            }

            ModDiagnostics.Info("可手动放置的建筑合计 " + placeable.Count + " 个");
        }

        /// <summary>
        /// 单独打印一批**真实 prefab 名**（按占地降序），供人工核对"游戏里到底叫什么"。
        /// 第一轮探针把 `Locale.cok` 的显示名当成了 prefab 名，这个清单就是防这个坑的。
        /// </summary>
        private void DumpRealNames(Setting setting, List<BuildingCandidate> candidates)
        {
            List<BuildingCandidate> byArea = new List<BuildingCandidate>(candidates);
            byArea.Sort(CompareByAreaDescending);

            int limit = kMaxListedRealNames;
            if (setting.ListedCandidates <= 0)
            {
                limit = 0;
            }

            LogHeader("真实 prefab 名清单（按占地降序，前 " + limit + " 个；共 " + byArea.Count + " 个建筑 prefab）");
            for (int i = 0; i < byArea.Count && i < limit; i++)
            {
                BuildingCandidate candidate = byArea[i];
                ModDiagnostics.Info("  " + (i + 1) + ". " + candidate.Name
                    + " | 占地 " + candidate.LotText()
                    + " | 高 " + candidate.Height.ToString("0.0") + " m"
                    + (BuildingCatalog.IsPreferredName(candidate.Name) ? " | 首选" : ""));
            }

            if (limit == 0)
            {
                ModDiagnostics.Info("  （已按设置关闭明细）");
            }
        }

        private static int CompareByAreaDescending(BuildingCandidate a, BuildingCandidate b)
        {
            int areaA = a.LotArea();
            int areaB = b.LotArea();
            if (areaA != areaB)
            {
                return areaB.CompareTo(areaA);
            }

            return string.CompareOrdinal(a.Name, b.Name);
        }
        private void DumpCandidates(Setting setting, List<BuildingCandidate> candidates)        {
            int limit = setting.ListedCandidates;
            if (limit <= 0)
            {
                ModDiagnostics.Info("（候选明细已按设置关闭：ListedCandidates = 0）");
                return;
            }

            if (limit > kMaxListedCandidates)
            {
                limit = kMaxListedCandidates;
            }

            LogHeader("候选明细（按分数从高到低，前 " + limit + " 个；* = 可用）");

            int listed = 0;
            int usable = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                BuildingCandidate candidate = candidates[i];
                string reason;
                bool ok = BuildingRules.IsUsable(candidate, out reason);

                if (ok)
                {
                    usable += 1;
                }

                if (listed >= limit)
                {
                    continue;
                }

                ModDiagnostics.Info((ok ? "* " : "  ") + BuildingRules.DescribeCandidate(candidate)
                    + (ok ? "" : "  <= 排除: " + reason));
                listed += 1;
            }

            ModDiagnostics.Info("可用候选合计 " + usable + " 个（已列 " + listed + " 个）");
        }

        // =====================================================================
        // ③ 复制并注册（AddPrefab 在 DuplicatePrefab 内部完成）
        // =====================================================================

        private void RunDuplicate(Setting setting, int frame)
        {
            if (!setting.DuplicateEnabled)
            {
                LogHeader("③ 复制 prefab（已按设置跳过）");
                ModDiagnostics.Info("DuplicateEnabled = false：本会话只做了枚举，未新增任何 prefab。");
                m_Stage = Stage.Finished;
                return;
            }

            Entity templateEntity;
            if (!TryFindPrefabEntity(m_ChosenName, out templateEntity))
            {
                m_Aborted = true;
                m_Stage = Stage.Finished;
                ModDiagnostics.Warn("找不到模板 prefab 的实体：" + m_ChosenName);
                return;
            }

            PrefabBase template = null;
            try
            {
                template = m_PrefabSystem.GetPrefab<PrefabBase>(templateEntity);
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("GetPrefab 失败: " + exception.Message);
            }

            if (template == null)
            {
                m_Aborted = true;
                m_Stage = Stage.Finished;
                ModDiagnostics.Warn("拿不到模板 PrefabBase：" + m_ChosenName);
                return;
            }

            m_TemplateEntity = templateEntity;
            LogHeader("③ 复制 prefab + 注册");
            ModDiagnostics.Info("模板类型       : " + template.GetType().FullName);
            ModDiagnostics.Info("模板名字       : " + template.name);
            ModDiagnostics.Info("模板 asset     : " + (template.asset == null ? "(null)" : template.asset.name));
            ModDiagnostics.Info("新 prefab 名   : " + kProbePrefabName + "（固定名，改名会改变 PrefabID）");

            long before = DateTime.UtcNow.Ticks;
            m_Clone = m_PrefabSystem.DuplicatePrefab(template, kProbePrefabName);
            long after = DateTime.UtcNow.Ticks;

            if (m_Clone == null)
            {
                m_Aborted = true;
                m_Stage = Stage.Finished;
                ModDiagnostics.Warn("DuplicatePrefab 返回 null ⇒ 这条路不通（详见上一行的游戏日志）。");
                return;
            }

            ModDiagnostics.Info("DuplicatePrefab 成功，耗时 " + ((after - before) / 10000L) + " ms");
            ModDiagnostics.Info("新 prefab 类型 : " + m_Clone.GetType().FullName);
            ModDiagnostics.Info("新 prefab 名字 : " + m_Clone.name + "（改名成功 = " 
                + (string.Equals(m_Clone.name, kProbePrefabName, StringComparison.Ordinal) ? "是" : "否") + "）");

            Entity cloneEntity;
            if (m_PrefabSystem.TryGetEntity(m_Clone, out cloneEntity))
            {
                m_CloneEntity = cloneEntity;
                ModDiagnostics.Info("新 prefab 实体 : Entity(Index=" + cloneEntity.Index + ", Version=" + cloneEntity.Version + ")");
                ModDiagnostics.Info("GetPrefabName 回读: " + SafeName(cloneEntity));
                ModDiagnostics.Info("PrefabData.Index  : " + SafePrefabIndex(cloneEntity));
                // ⚠️ 第一轮探针就是在这里看到 0x0 / 0.0m：AddPrefab 只建实体，**不回填组件数据**。
                ModDiagnostics.Info("占地（注册后立即） : " + SafeLotText(cloneEntity));
                ModDiagnostics.Info("高度（注册后立即） : " + SafeHeight(cloneEntity).ToString("0.0") + " m");
                ModDiagnostics.Info("IsAvailable    : " + SafeIsAvailable(m_Clone));
                ModDiagnostics.Info("thumbnailUrl   : " + SafeThumbnail(m_Clone));
                ModDiagnostics.Info("Locked 组件存在: " + SafeHasComponent<Locked>(cloneEntity)
                    + "（true = 游戏认为它是未解锁内容）");
                ModDiagnostics.Info("Locked 当前启用: " + SafeLockedEnabled(cloneEntity));

                // ===== ③b 几何 / 资产修复（第一轮的两个 0 就是这里补上的）=====
                RepairCloneGeometry(setting, template, templateEntity, cloneEntity);
            }
            else
            {
                ModDiagnostics.Warn("注册后拿不到 prefab 实体（TryGetEntity = false）⇒ 该 prefab 不可用。");
            }

            ModDiagnostics.Info("提示：以上只是**注册**，没有放置任何建筑。建造菜单里应出现 "
                + kProbePrefabName + "（若 Locked 打开则看不到）。");

            // 下一帧再回读一次：区分"回读太早"与"根本没复制过来"。
            m_Stage = Stage.Duplicated;
            m_NextStageFrame = frame + 2;
        }

        /// <summary>
        /// ③b 修复克隆体的几何/资产。
        ///
        /// 背景：第一轮探针实测 `占地 0 x 0` / `高度 0.0 m` —— 说明
        /// <c>AddPrefab</c> 只用 <c>ComponentType[]</c> 建实体并写 <c>PrefabData</c>，
        /// **不会**把组件的**数据**从模板拷过来（`Clone` 拷的是 prefab 上的 ComponentBase 对象，
        /// 而这些对象的 <c>LateInitialize/Initialize</c> 是给**编辑器/资产加载**路径用的）。
        ///
        /// 修法按"从粗到细"三层，全部写日志，便于判断哪层真正起作用：
        ///   1. <c>clone.asset = template.asset</c> —— 让渲染/缩略图有资产可依（`set_asset` 是 public）；
        ///   2. <c>EntityManager.CopyEntities([template], [clone])</c> —— 一次性拷贝全部组件数据
        ///      （含 buffer）；archetype 不一致时它会抛，所以必须 try/catch；
        ///   3. 显式写 <c>BuildingData</c> / <c>ObjectGeometryData</c> —— 兜底，保证占地与高度一定正确。
        /// </summary>
        private void RepairCloneGeometry(Setting setting, PrefabBase template, Entity templateEntity, Entity cloneEntity)
        {
            LogHeader("③b 几何 / 资产修复");

            // --- 模板自己的数值（作为"应该被复制成什么"的对照）---
            ModDiagnostics.Info("模板 BuildingData   : " + SafeLotText(templateEntity));
            ModDiagnostics.Info("模板 ObjectGeometry : 高 " + SafeHeight(templateEntity).ToString("0.0") + " m");

            // --- 1) asset ---
            if (setting.CopyAsset)
            {
                try
                {
                    if (template.asset == null)
                    {
                        ModDiagnostics.Info("clone.asset 赋值    : 跳过（模板 asset 为 null）");
                    }
                    else
                    {
                        m_Clone.asset = template.asset;
                        ModDiagnostics.Info("clone.asset 赋值    : 成功（= " + template.asset.name + "）");
                    }
                }
                catch (Exception exception)
                {
                    ModDiagnostics.Warn("clone.asset 赋值失败: " + exception.Message);
                }
            }
            else
            {
                ModDiagnostics.Info("clone.asset 赋值    : 已按设置跳过（CopyAsset = false）");
            }

            // --- 2) CopyEntities（一次拷全部组件数据）---
            if (setting.CopyGeometry)
            {
                NativeArray<Entity> sources = new NativeArray<Entity>(1, Allocator.Temp);
                NativeArray<Entity> targets = new NativeArray<Entity>(1, Allocator.Temp);
                try
                {
                    sources[0] = templateEntity;
                    targets[0] = cloneEntity;
                    // CopyEntities 在本版 Unity.Entities 里标了 [Obsolete]（"某些上下文下不安全，
                    // 未来会移出公开 API；复制 prefab 实体请用 Instantiate"）。这里仍用它是因为
                    // **实体必须由 AddPrefab 创建**（只有它会把 prefab 注册进 m_Entities / m_PrefabIndices），
                    // 而 Instantiate 会造出一个没被注册的副本。因此：能拷就拷，拷不了就走下面的显式写入。
                    // 正式实现若发现它不稳，可只保留显式写入那条路。
#pragma warning disable 618
                    EntityManager.CopyEntities(sources, targets);
#pragma warning restore 618
                    ModDiagnostics.Info("CopyEntities        : 成功（全部组件数据已从模板拷到克隆体）");
                    ModDiagnostics.Info("回读（CopyEntities 后）: 占地 " + SafeLotText(cloneEntity)
                        + " 高 " + SafeHeight(cloneEntity).ToString("0.0") + " m");
                }
                catch (Exception exception)
                {
                    // archetype 不一致（AddPrefab 会额外加 Created/Updated/Locked）时这里会失败，
                    // 属于预期分支，由第 3 步兜底。
                    ModDiagnostics.Info("CopyEntities        : 失败（" + exception.GetType().Name + ": "
                        + exception.Message + "）⇒ 改用逐组件显式写入");
                }
                finally
                {
                    sources.Dispose();
                    targets.Dispose();
                }

                // --- 3) 显式写入关键组件（兜底，保证占地与高度非 0）---
                ModDiagnostics.Info("显式写 BuildingData : " + CopyBuildingData(templateEntity, cloneEntity));
                ModDiagnostics.Info("显式写 ObjectGeometry: " + CopyGeometryData(templateEntity, cloneEntity));
            }
            else
            {
                ModDiagnostics.Info("CopyEntities        : 已按设置跳过（CopyGeometry = false）");
            }

            // --- 立即回读 ---
            ModDiagnostics.Info("回读（修复后立即）  : 占地 " + SafeLotText(cloneEntity)
                + " 高 " + SafeHeight(cloneEntity).ToString("0.0") + " m");
        }

        /// <summary>把模板的 <c>BuildingData</c>（占地 + 标志）写到克隆体上。</summary>
        private string CopyBuildingData(Entity templateEntity, Entity cloneEntity)
        {
            try
            {
                if (!EntityManager.HasComponent<BuildingData>(templateEntity))
                {
                    return "跳过（模板没有 BuildingData）";
                }

                BuildingData data = EntityManager.GetComponentData<BuildingData>(templateEntity);
                if (EntityManager.HasComponent<BuildingData>(cloneEntity))
                {
                    EntityManager.SetComponentData(cloneEntity, data);
                }
                else
                {
                    EntityManager.AddComponentData(cloneEntity, data);
                }

                return "成功（" + data.m_LotSize.x + " x " + data.m_LotSize.y + "）";
            }
            catch (Exception exception)
            {
                return "失败（" + exception.GetType().Name + ": " + exception.Message + "）";
            }
        }

        /// <summary>把模板的 <c>ObjectGeometryData</c>（尺寸/包围盒）写到克隆体上。</summary>
        private string CopyGeometryData(Entity templateEntity, Entity cloneEntity)
        {
            try
            {
                if (!EntityManager.HasComponent<ObjectGeometryData>(templateEntity))
                {
                    return "跳过（模板没有 ObjectGeometryData）";
                }

                ObjectGeometryData data = EntityManager.GetComponentData<ObjectGeometryData>(templateEntity);
                if (EntityManager.HasComponent<ObjectGeometryData>(cloneEntity))
                {
                    EntityManager.SetComponentData(cloneEntity, data);
                }
                else
                {
                    EntityManager.AddComponentData(cloneEntity, data);
                }

                return "成功（高 " + data.m_Size.y.ToString("0.0") + " m）";
            }
            catch (Exception exception)
            {
                return "失败（" + exception.GetType().Name + ": " + exception.Message + "）";
            }
        }

        /// <summary>③c 下一帧回读：证明修复结果稳定（不是"回读太早"造成的假 0）。</summary>
        private void RunGeometryRecheck(int frame)
        {
            LogHeader("③c 下一帧回读（确认不是「回读太早」）");

            if (m_CloneEntity == Entity.Null)
            {
                ModDiagnostics.Warn("没有克隆体实体，跳过回读。");
                m_Stage = Stage.GeometryRecheck;
                m_NextStageFrame = frame + 2;
                return;
            }

            string lot = SafeLotText(m_CloneEntity);
            float height = SafeHeight(m_CloneEntity);

            ModDiagnostics.Info("回读（+2 帧）       : 占地 " + lot + " 高 " + height.ToString("0.0") + " m");
            ModDiagnostics.Info("占地是否为 0        : " + (lot.StartsWith("0 x 0", StringComparison.Ordinal) ? "是 ✗" : "否 ✓"));
            ModDiagnostics.Info("高度是否为 0        : " + (height <= 0.01f ? "是 ✗" : "否 ✓"));

            if (lot.StartsWith("0 x 0", StringComparison.Ordinal) || height <= 0.01f)
            {
                ModDiagnostics.Warn("几何仍为 0 ⇒ DuplicatePrefab 这条路需要换方案（改用「给已有建筑挂功能」）。");
            }

            m_Stage = Stage.GeometryRecheck;
            m_NextStageFrame = frame + kStageGapFrames;
        }

        // =====================================================================
        // ④ Locked 开关实验（每城一个 ⇒ 遮蔽菜单 的关键验证）
        // =====================================================================

        private void RunLockTest(Setting setting, int frame)
        {
            if (m_CloneEntity == Entity.Null)
            {
                m_Stage = Stage.Finished;
                return;
            }

            if (!setting.LockToggleTest)
            {
                LogHeader("④ Locked 开关实验（已按设置跳过）");
                ModDiagnostics.Info("LockToggleTest = false：本会话不做菜单遮蔽实验，新 prefab 保持可见。");
                LogHeader("探针结束");
                ModDiagnostics.Info("已放置建筑数 = 0（本探针从不放置）。");
                m_Stage = Stage.Finished;
                return;
            }

            LogHeader("④ Locked 开关实验（**已被证伪，产品不使用这条**）");
            ModDiagnostics.Info("结论先行：ECS 的 Exclude<Locked> 按**组件存在性**过滤、不看启用状态，");
            ModDiagnostics.Info("所以给 prefab 加 Locked（哪怕 SetComponentEnabled(false)）会让建造菜单永远看不到它。");
            ModDiagnostics.Info("产品版因此从不加 Locked；这里做实验只是为了留证据。");

            if (!SafeHasComponent<Locked>(m_CloneEntity))
            {
                try
                {
                    EntityManager.AddComponent<Locked>(m_CloneEntity);
                    ModDiagnostics.Info("新 prefab 原本没有 Locked 组件 ⇒ 已手动添加（这是「遮蔽菜单」方案的前提）。");
                }
                catch (Exception exception)
                {
                    ModDiagnostics.Warn("添加 Locked 失败: " + exception.Message);
                    m_Stage = Stage.Finished;
                    return;
                }
            }
            else
            {
                ModDiagnostics.Info("新 prefab 自带 Locked 组件（AddPrefab 判定它是 unlockable）。");
            }

            bool applied = SetLockedEnabled(m_CloneEntity, true);
            ModDiagnostics.Info("t+0s  已把 Locked 设为 **启用**（成功=" + applied
                + "）。若「遮蔽菜单」方案成立，此刻建造菜单里该项应**消失**。");
            ModDiagnostics.Info("      Locked 当前启用 = " + SafeLockedEnabled(m_CloneEntity));

            m_Stage = Stage.LockedOn;
            m_NextStageFrame = frame + kLockHoldFrames;
        }

        private void RunLockRestore(int frame)
        {
            LogHeader("④ Locked 实验收尾");

            bool applied = SetLockedEnabled(m_CloneEntity, false);
            ModDiagnostics.Info("t+10s 已把 Locked 恢复为 **禁用**（成功=" + applied
                + "）。此刻建造菜单里该项应**重新出现**。");
            ModDiagnostics.Info("      Locked 当前启用 = " + SafeLockedEnabled(m_CloneEntity));
            ModDiagnostics.Info("实验结论请对照：菜单在 t+0s 消失、t+10s 出现 ⇒ 方案 A 成立。");

            LogHeader("探针结束");
            ModDiagnostics.Info("已放置建筑数 = 0（本探针从不放置）。本会话新增 prefab 1 个："
                + kProbePrefabName);
            ModDiagnostics.Info("建议：验证完请关闭本模组（或至少在**不要**在意的存档上测试），"
                + "因为新增的 prefab 会出现在建造菜单里。");

            m_Stage = Stage.Finished;
        }

        // =====================================================================
        // 安全访问助手：任何一步失败都只降级，不抛
        // =====================================================================

        private int CurrentFrame()
        {
            try
            {
                return m_SimulationSystem == null ? 0 : (int)m_SimulationSystem.frameIndex;
            }
            catch
            {
                return 0;
            }
        }

        private string SafeName(Entity entity)
        {
            try
            {
                return m_PrefabSystem == null ? string.Empty : m_PrefabSystem.GetPrefabName(entity);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private float SafeHeight(Entity entity)
        {
            try
            {
                ObjectGeometryData geometry;
                if (EntityManager.HasComponent<ObjectGeometryData>(entity))
                {
                    geometry = EntityManager.GetComponentData<ObjectGeometryData>(entity);
                    return geometry.m_Size.y;
                }
            }
            catch (Exception)
            {
                // 取不到高度不影响挑选（只影响排序里的一项加分）。
            }

            return 0f;
        }

        private string SafeLotText(Entity entity)
        {
            try
            {
                BuildingData data = EntityManager.GetComponentData<BuildingData>(entity);
                return data.m_LotSize.x + " x " + data.m_LotSize.y
                    + " (" + (data.m_LotSize.x * data.m_LotSize.y) + " 格²)";
            }
            catch (Exception exception)
            {
                return "读取失败: " + exception.Message;
            }
        }

        private string SafePrefabIndex(Entity entity)
        {
            try
            {
                PrefabData data = EntityManager.GetComponentData<PrefabData>(entity);
                return data.m_Index.ToString();
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private string SafeIsAvailable(PrefabBase prefab)
        {
            try
            {
                return m_PrefabSystem.IsAvailable(prefab).ToString();
            }
            catch (Exception exception)
            {
                return "读取失败: " + exception.Message;
            }
        }

        private string SafeThumbnail(PrefabBase prefab)
        {
            try
            {
                string url = prefab.thumbnailUrl;
                return string.IsNullOrEmpty(url) ? "(空)" : url;
            }
            catch (Exception exception)
            {
                return "读取失败: " + exception.Message;
            }
        }

        private bool SafeHasComponent<T>(Entity entity) where T : struct, IComponentData
        {
            try
            {
                return EntityManager.HasComponent<T>(entity);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private bool SafeLockedEnabled(Entity entity)
        {
            try
            {
                if (!EntityManager.HasComponent<Locked>(entity))
                {
                    return false;
                }

                return EntityManager.IsComponentEnabled<Locked>(entity);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private bool SetLockedEnabled(Entity entity, bool enabled)
        {
            try
            {
                if (!EntityManager.HasComponent<Locked>(entity))
                {
                    return false;
                }

                EntityManager.SetComponentEnabled<Locked>(entity, enabled);
                return SafeLockedEnabled(entity) == enabled;
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("SetComponentEnabled<Locked>(" + enabled + ") 失败: " + exception.Message);
                return false;
            }
        }

        private bool TryFindPrefabEntity(string prefabName, out Entity entity)
        {
            entity = Entity.Null;
            if (string.IsNullOrEmpty(prefabName))
            {
                return false;
            }

            EntityQuery query = GetEntityQuery(
                ComponentType.ReadOnly<BuildingData>(),
                ComponentType.ReadOnly<PrefabData>());

            NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (string.Equals(SafeName(entities[i]), prefabName, StringComparison.OrdinalIgnoreCase))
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

            return false;
        }

        private static void LogHeader(string title)
        {
            ModDiagnostics.Info("==================== " + title + " ====================");
        }
    }
}
