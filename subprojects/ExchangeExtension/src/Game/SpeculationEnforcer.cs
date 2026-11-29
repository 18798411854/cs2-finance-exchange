using ExchangeExtension.Domain;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;

// Game.Prefabs.Prison 与 Game.Buildings.Prison 同名，这里显式取建筑组件。
using PrisonBuilding = Game.Buildings.Prison;

namespace ExchangeExtension
{
    /// <summary>
    /// 投机倒把执法：市民扫描 → 关监狱 → 没收财产 → 公示记录 → 刑期生命周期。
    ///
    /// <para><b>限流（契约 §5）</b>：每个游戏日最多执法一次，单次最多审查
    /// <see cref="FinancialLawState.kMaxScanPerSweep"/> 名市民、最多判决
    /// <see cref="FinancialLawState.kMaxConvictionsPerSweep"/> 人；专项打击立即执行但同样受限。
    /// 大地图上市民数远超 400，因此用 <see cref="FinancialLawState.ScanCursor"/> **轮转**取样，
    /// 否则永远只审到同一批人。</para>
    ///
    /// <para><b>排除（契约 §5.3）</b>：游客/通勤者、<c>ValidCitizen</c> 未置位、
    /// 已在押（已有 <c>Criminal</c> 组件）、儿童。</para>
    ///
    /// <para><b>关监狱</b>：直接给市民实体加 <see cref="Criminal"/> 组件
    /// （<c>m_Event = Entity.Null</c>、<c>m_Flags = Prisoner | Sentenced</c>、
    /// <c>m_JailTime = 刑期</c>），**不走** <c>Game.Events.AddCriminal</c> 事件链路。</para>
    ///
    /// <para><b>真的送进监狱（"监狱中囚犯人数"要上升）</b>——经 IL 逐条核对：
    /// <list type="number">
    /// <item><description>警察信息视图的囚犯人数 = **监狱建筑实体上 <c>Occupant</c> 缓冲区的长度**
    /// （<c>PoliceInfoviewUISystem/PrisonJob</c>：结果槽 6 累加 <c>PrisonData.m_PrisonerCapacity</c>、
    /// 槽 7 累加 <c>Occupant</c> 缓冲长度）；</description></item>
    /// <item><description>整个 Game.dll 里**唯一**向该缓冲添加条目的是
    /// <c>CitizenTravelPurposeSystem/ArriveJob</c>：它在处理"抵达"事件时，
    /// 若目标实体有 <c>Occupant</c> 缓冲就 <c>TryAddUniqueValue(new Occupant(citizen))</c>
    /// —— 也就是"人真的走到了那栋楼"；</description></item>
    /// <item><description><c>CitizenTravelPurposeSystem/CitizenArriveJob</c> 按
    /// <c>TravelPurpose.m_Purpose</c> 分派（<c>IL_01B5</c> 的 switch），
    /// **<c>GoingToPrison(19)</c> 的分支（<c>IL_04BE</c>）要求此刻
    /// <c>CurrentBuilding.m_CurrentBuilding</c> 已经是一所 <c>Prison</c>**：
    /// 满足才把用途改成 <c>InPrison(21)</c> 并投递 <c>Arrive{..., Occupant}</c>（<c>IL_04E2-0512</c>），
    /// 否则只是移除 <c>TravelPurpose</c>（<c>IL_051C</c>）—— **什么都不会发生**；</description></item>
    /// <item><description>而全 Game.dll 里**没有任何代码**把 <c>CurrentBuilding</c> 写成监狱：
    /// <c>TripNeededSystem/CitizenJob</c> 的"抵达落位"（<c>IL_11CD-11FB</c>）只对
    /// <c>GoingHome(3)</c> / <c>MovingAway(8)</c> 生效（其余用途 <c>V_98</c> 保持 <c>Entity.Null</c>），
    /// 另一处 <c>IL_110E</c> 只对"离开城市"生效。</description></item>
    /// <item><description><b>结论</b>：只写 <c>TripNeeded</c> 永远走不到 <c>Occupant</c>
    /// （实测 <c>escorted == convicted</c> 但人数不涨，正是这条）。
    /// 因此本类补上**游戏自己在"抵达"时会写的那两个组件**：
    /// <c>CurrentBuilding = 监狱</c> 且把 <c>Arrived</c> 置位
    /// （<c>TripNeededSystem/CitizenJob</c> 的 <c>IL_1115 / IL_1124</c> 就是这么做的），
    /// 出行用途置 <c>GoingToPrison(19)</c> —— 之后**仍然由游戏自己的**
    /// <c>CitizenArriveJob → ArriveJob</c> 把市民加进监狱的 <c>Occupant</c>。</description></item>
    /// </list>
    /// **我们绝不自己往 <c>Occupant</c> 里塞人、也不自己写 <c>InPrison(21)</c>**
    /// （那会绕过游戏的簿记）；只在**释放**时清理那一条已经不该再占用的记录
    /// （游戏自身的 <c>CriminalJob</c> 在监狱停用时也是这么移除的），否则囚犯人数只增不减。</para>
    ///
    /// <para><b>刑期由子项目自己管</b>：<c>CriminalSystem</c> 的查询只要求
    /// <c>Citizen + UpdateFrame + Criminal</c>，游戏自身的刑期处理依赖
    /// <c>CurrentBuilding</c> 等上下文。因此这里每个游戏日对账一次：
    /// 刑满即释放；未满则把 <c>m_JailTime</c> 重新对齐到剩余天数（防止被提前放走），
    /// 并保证 <c>Criminal</c> 组件与押送需求都还在。</para>
    ///
    /// <para>整个过程全部 try/catch，**绝不把异常抛进游戏循环**；
    /// 所有 <c>EntityManager</c> 写入都发生在 <c>GameSystemBase.OnUpdate</c> 的主模拟线程上。</para>
    /// </summary>
    internal sealed class SpeculationEnforcer
    {
        /// <summary>每个游戏日最多输出多少行"在押诊断"（避免刷屏，又够定位问题）。</summary>
        private const int kCustodyDiagnosticsPerDay = 8;

        /// <summary>日内探针的间隔（tick，约 15 秒一个 tick）。</summary>
        private const int kProbeIntervalTicks = 8;

        /// <summary>日内探针的总预算（整个会话最多打这么多行）。</summary>
        private const int kProbeBudget = 24;

        /// <summary>日内探针上次输出的 tick。</summary>
        private int m_LastProbeTick = int.MinValue;

        /// <summary>日内探针剩余预算。</summary>
        private int m_ProbeBudget = kProbeBudget;

        /// <summary>「爆仓统计不可用」只提示一次的哨兵。</summary>
        private bool m_DebtDeathWarned;

        private readonly World m_World;
        private CitySystem m_CitySystem;

        /// <summary>执法候选：<c>Citizen + HouseholdMember</c>，且**不在押**。</summary>
        private EntityQuery m_CitizenQuery;

        /// <summary>按实体 Index 重新定位任意市民（释放与在押对账用）。</summary>
        private EntityQuery m_AllCitizenQuery;

        /// <summary>监狱建筑。</summary>
        private EntityQuery m_PrisonQuery;

        private bool m_CitizenQueryReady;
        private bool m_AllCitizenQueryReady;
        private bool m_PrisonQueryReady;

        private int m_LastScanned;
        private int m_LastConvicted;
        private int m_LastReleased;
        private int m_LastEscorted;

        /// <summary>
        /// 是否启用"押送进监狱"（设置项 <c>Setting.EnablePrisonImprisonment</c>，默认开启）。
        /// 关闭后只加 <see cref="Criminal"/> 组件，不写出行需求，也不会体现在囚犯人数里。
        /// </summary>
        public bool PhysicalImprisonmentEnabled = true;

        /// <summary>
        /// **兜底**：直接落位 —— 自己把市民写进监狱的 <c>Occupant</c> 并把用途置为
        /// <c>InPrison(21)</c>。
        ///
        /// 这会**绕过游戏的行程簿记**，风险高于主机制（主机制只补 <c>CurrentBuilding</c>+<c>Arrived</c>，
        /// 由游戏自己写 <c>Occupant</c>）。因此它默认**关闭**，
        /// 只在主机制被实测证明走不通时才用（设置项 <c>Setting.ForceDirectImprisonment</c>）。
        /// 释放时的对称清理见 <see cref="RemoveStaleOccupancy"/>。
        /// </summary>
        public bool DirectImprisonmentEnabled;

        public SpeculationEnforcer(World world)
        {
            m_World = world;
        }

        /// <summary>最近一次执法审查的市民数（诊断用）。</summary>
        public int LastScanned
        {
            get { return m_LastScanned; }
        }

        /// <summary>最近一次执法判决的人数（诊断用）。</summary>
        public int LastConvicted
        {
            get { return m_LastConvicted; }
        }

        /// <summary>最近一次释放的人数（诊断用）。</summary>
        public int LastReleased
        {
            get { return m_LastReleased; }
        }

        /// <summary>最近一次成功写入"前往监狱"出行需求的人数（诊断用）。</summary>
        public int LastEscorted
        {
            get { return m_LastEscorted; }
        }

        /// <summary>
        /// 每个 tick 调用（调用方应先判断 <paramref name="dayAdvanced"/> 或专项打击）。
        ///
        /// 顺序：**执法 → 释放 → 在押对账**。
        /// 先释放再对账，保证刚刑满的人不会被同一 tick 的对账重新收监。
        /// </summary>
        public void Tick(int dayIndex, bool dayAdvanced)
        {
            m_LastScanned = 0;
            m_LastConvicted = 0;
            m_LastReleased = 0;
            m_LastEscorted = 0;

            if (m_World == null || !m_World.IsCreated)
            {
                return;
            }

            // 专项打击请求无论如何都要消费掉，避免"关掉法规后请求一直挂着"。
            bool crackdown = ExtensionStore.ConsumeCrackdown();

            // 执法门槛要同时看「模组总开关」与「法规总开关 + 条文开关」，
            // 因此用 IsLawEnforcementActive（它已经包含了 s_Enabled）。
            FinancialLawState law = ExtensionStore.SnapshotLaw();
            if (ExtensionStore.IsLawEnforcementActive())
            {
                bool dayDue = dayAdvanced && law.LastSweepDay != dayIndex;
                if (dayDue || crackdown)
                {
                    Sweep(dayIndex, law);
                }
            }

            // 释放流程**与法规开关无关**：关掉法规也必须继续放人，
            // 否则刑满的市民会永久卡在监狱里（刑期不会自己倒计时）。
            ProcessReleases(dayIndex);

            if (dayAdvanced)
            {
                EnforceCustody(dayIndex);
            }
        }

        // =====================================================================
        // 一、执法扫描
        // =====================================================================

        private void Sweep(int dayIndex, FinancialLawState law)
        {
            LawMarketSignals signals;
            ExchangeBridge.TryReadLawMarketSignals(out signals);
            int alertCount = ReadAlertCount();

            try
            {
                if (!EnsureCitizenQuery())
                {
                    return;
                }

                NativeArray<Entity> prisons = BuildPrisonList();

                NativeArray<Entity> citizens = m_CitizenQuery.ToEntityArray(Allocator.Temp);
                try
                {
                    EntityManager entityManager = m_World.EntityManager;
                    int total = citizens.Length;
                    if (total <= 0)
                    {
                        ExtensionStore.ReportLawSweep(dayIndex, 0, 0);
                        return;
                    }

                    int limit = FinancialLawState.kMaxScanPerSweep;
                    if (limit > total)
                    {
                        limit = total;
                    }

                    int start = law.ScanCursor % total;
                    if (start < 0)
                    {
                        start = 0;
                    }

                    int convictionCap = FinancialLawState.kMaxConvictionsPerSweep;
                    int scanned = 0;
                    int convicted = 0;

                    for (int i = 0; i < limit; i++)
                    {
                        if (convicted >= convictionCap)
                        {
                            // 判决额度用完就停手（契约 §5.1）。游标只推进真正审查过的数量，
                            // 下一个游戏日从这里接着扫。
                            break;
                        }

                        int slot = start + i;
                        if (slot >= total)
                        {
                            slot -= total;
                        }

                        Entity entity = citizens[slot];
                        if (entity == Entity.Null || !entityManager.Exists(entity))
                        {
                            continue;
                        }

                        scanned += 1;

                        if (TryConvict(entityManager, entity, dayIndex, law, signals, alertCount, prisons))
                        {
                            convicted += 1;
                        }
                    }

                    m_LastScanned = scanned;
                    m_LastConvicted = convicted;

                    int nextCursor = (start + scanned) % total;
                    ExtensionStore.ReportLawSweep(dayIndex, scanned, nextCursor);

                    ModDiagnostics.InfoThrottled(string.Format(
                        "Law sweep day={0} scanned={1} convicted={2} escorted={3} prisons={4} cursor={5}",
                        dayIndex, scanned, convicted, m_LastEscorted, prisons.Length, nextCursor));
                }
                finally
                {
                    citizens.Dispose();
                    prisons.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Law sweep failed: " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        /// <summary>
        /// 审查并（必要时）判决一名市民。返回是否真的判了。
        /// 所有排除条件（契约 §5.3）都在这里。
        /// </summary>
        private bool TryConvict(
            EntityManager entityManager,
            Entity entity,
            int dayIndex,
            FinancialLawState law,
            LawMarketSignals signals,
            int alertCount,
            NativeArray<Entity> prisons)
        {
            try
            {
                Citizen citizen = entityManager.GetComponentData<Citizen>(entity);
                CitizenFlags flags = citizen.m_State;

                // 游客 / 通勤者。
                if ((flags & CitizenFlags.Tourist) != 0 || (flags & CitizenFlags.Commuter) != 0)
                {
                    return false;
                }

                // 非法市民（ValidCitizen 未置位）。
                if ((flags & CitizenFlags.ValidCitizen) == 0)
                {
                    return false;
                }

                bool ageBit1 = (flags & CitizenFlags.AgeBit1) != 0;
                bool ageBit2 = (flags & CitizenFlags.AgeBit2) != 0;

                // 儿童（两个 AgeBit 都没置位 = CitizenAge.Child）。
                if (FinancialLawRules.IsChildFromBits(ageBit1, ageBit2))
                {
                    return false;
                }

                // 已在押由查询层排除（ComponentType.Exclude<Criminal>()），这里再兜一次底。
                if (entityManager.HasComponent<Criminal>(entity))
                {
                    return false;
                }

                // 家庭财产：HouseholdMember → Household.m_Resources。
                int resources = 0;
                Entity householdEntity = Entity.Null;
                HouseholdMember member = entityManager.GetComponentData<HouseholdMember>(entity);
                householdEntity = member.m_Household;

                if (householdEntity != Entity.Null
                    && entityManager.Exists(householdEntity)
                    && entityManager.HasComponent<Household>(householdEntity))
                {
                    resources = entityManager.GetComponentData<Household>(householdEntity).m_Resources;
                }

                int educationLevel = FinancialLawRules.EducationLevel(
                    (flags & CitizenFlags.EducationBit1) != 0,
                    (flags & CitizenFlags.EducationBit2) != 0,
                    (flags & CitizenFlags.EducationBit3) != 0);

                SuspicionInputs inputs = new SuspicionInputs();
                inputs.HouseholdResources = resources;
                inputs.EducationLevel = educationLevel;
                inputs.Volume = signals.Volume;
                inputs.Volatility = signals.Volatility;
                inputs.Concentration = signals.Concentration;
                inputs.AlertCount = alertCount;

                // 条文名按玩家当前界面语言取（界面语言由 UI 层通过 SetLanguage 写入）。
                LawVerdict verdict = FinancialLawRules.Evaluate(law, inputs, ExtensionStore.Language);
                if (!verdict.Convict)
                {
                    return false;
                }

                string citizenId = FinancialLawRules.CitizenIdFor(entity.Index, entity.Version);
                if (FinancialLawRules.HasUnreleasedConviction(law, citizenId))
                {
                    return false;
                }

                int jailDays = FinancialLawRules.JailDaysFor(law.JailDays, verdict.Suspicion);
                int confiscation = FinancialLawRules.ConfiscationFor(resources, law.ConfiscationPercent);

                // ===== 1) 真的关监狱（不用 AddCriminal 事件链路）=====
                Criminal criminal = new Criminal(
                    Entity.Null, CriminalFlags.Prisoner | CriminalFlags.Sentenced);
                criminal.m_JailTime = (ushort)jailDays;
                entityManager.AddComponentData(entity, criminal);

                // ===== 2) 真的押送：照游戏 GoToPrison 的配方写一条出行需求 =====
                Entity prison;
                if (PickPrison(entityManager, prisons, out prison)
                    && TryImprison(entityManager, entity, prison, prisons))
                {
                    m_LastEscorted += 1;
                }

                // ===== 3+4) 真的没收 + 等额入财政（A011 二轮：原子对）=====
                // 口径与主模组 PlayerMoneyBridge 完全一致：沙盒无限资金模式下
                // Add 不会真正改变余额，因此"只扣市民、不加财政"，但金额照常记录。
                // （A011 二轮）入账失败（城市实体缺失 / 组件不存在）⇒ 回滚没收：
                // 此前"先扣 Household.m_Resources、后 ApplyDelta"，两步之间失败会
                // 扣了市民的钱却没进财政 —— 资金凭空消失（守恒破坏）。回滚后本次
                // 判决照常记录（罚金按 0 计），下一轮执法可重试。
                int confiscated = 0;
                if (confiscation > 0
                    && householdEntity != Entity.Null
                    && entityManager.Exists(householdEntity)
                    && entityManager.HasComponent<Household>(householdEntity))
                {
                    Household household = entityManager.GetComponentData<Household>(householdEntity);
                    int deduct = household.m_Resources < confiscation ? household.m_Resources : confiscation;
                    if (deduct < 0)
                    {
                        deduct = 0;
                    }

                    if (deduct > 0)
                    {
                        household.m_Resources -= deduct;
                        entityManager.SetComponentData(householdEntity, household);
                        confiscated = deduct;

                        if (!PlayerMoneyBridge.ApplyDelta(entityManager, GetCitySystem(), deduct))
                        {
                            household.m_Resources += deduct;
                            entityManager.SetComponentData(householdEntity, household);
                            confiscated = 0;
                            ModDiagnostics.InfoThrottled("Law confiscation rolled back (city money unavailable)");
                        }
                    }
                }

                // ===== 5) 公示记录 =====
                string name = LocalizationResolver.TryResolveCitizenName(m_World, entity, entity.Index);
                if (string.IsNullOrEmpty(name))
                {
                    name = FinancialLawRules.FallbackName(entity.Index);
                }

                return ExtensionStore.RecordConviction(
                    citizenId,
                    name,
                    verdict.ArticleId,
                    verdict.ArticleName,
                    verdict.Suspicion,
                    jailDays,
                    confiscated,
                    resources,
                    dayIndex);
            }
            catch (Exception exception)
            {
                // 单个市民出错不影响整轮执法。
                ModDiagnostics.InfoThrottled("Law judgement skipped: " + exception.GetType().Name + ": " + exception.Message);
                return false;
            }
        }

        private static int ReadAlertCount()
        {
            RegulationState regulation = ExtensionStore.SnapshotRegulation();
            return regulation == null ? 0 : regulation.AlertCount;
        }

        // =====================================================================
        // 二、押送进监狱（照游戏 GoToPrison 的配方，不自己写 Occupant）
        // =====================================================================

        /// <summary>
        /// 选一所有空床位、且**没有停用**的监狱。
        /// 床位口径与游戏 <c>PrisonJob</c> 完全相同：容量取 prefab 的
        /// <c>PrisonData.m_PrisonerCapacity</c>，占用取该建筑 <c>Occupant</c> 缓冲的长度。
        /// </summary>
        private bool PickPrison(EntityManager entityManager, NativeArray<Entity> prisons, out Entity prison)
        {
            prison = Entity.Null;
            if (prisons.Length <= 0)
            {
                return false;
            }

            List<Entity> valid = new List<Entity>(prisons.Length);
            List<int> capacities = new List<int>(prisons.Length);
            List<int> occupancies = new List<int>(prisons.Length);

            for (int i = 0; i < prisons.Length; i++)
            {
                Entity candidate = prisons[i];
                if (candidate == Entity.Null || !entityManager.Exists(candidate)
                    || !entityManager.HasComponent<PrisonBuilding>(candidate))
                {
                    continue;
                }

                // 停用（Inactive）的监狱里 CriminalJob 会立刻把囚犯清出去，跳过。
                if (entityManager.HasComponent<Building>(candidate)
                    && BuildingUtils.CheckOption(
                        entityManager.GetComponentData<Building>(candidate), BuildingOption.Inactive))
                {
                    continue;
                }

                int capacity = 0;
                if (entityManager.HasComponent<PrefabRef>(candidate))
                {
                    Entity prefab = entityManager.GetComponentData<PrefabRef>(candidate).m_Prefab;
                    if (prefab != Entity.Null
                        && entityManager.Exists(prefab)
                        && entityManager.HasComponent<PrisonData>(prefab))
                    {
                        capacity = entityManager.GetComponentData<PrisonData>(prefab).m_PrisonerCapacity;
                    }
                }

                if (capacity <= 0)
                {
                    continue;
                }

                int occupancy = entityManager.HasBuffer<Occupant>(candidate)
                    ? entityManager.GetBuffer<Occupant>(candidate, true).Length
                    : 0;

                valid.Add(candidate);
                capacities.Add(capacity);
                occupancies.Add(occupancy);
            }

            int index = FinancialLawRules.SelectPrisonWithSpace(capacities.ToArray(), occupancies.ToArray());
            if (!FinancialLawRules.CanEscort(index))
            {
                return false;
            }

            prison = valid[index];
            return true;
        }

        /// <summary>
        /// 把市民**登记为"已经抵达监狱"**，剩下交给游戏自己。
        ///
        /// 写的就是游戏自己在"抵达"那一步会写的两个组件
        /// （<c>TripNeededSystem/CitizenJob</c> 的 <c>IL_1115 / IL_1124</c>）：
        /// <list type="number">
        /// <item><description><c>CurrentBuilding.m_CurrentBuilding = 监狱</c>；</description></item>
        /// <item><description><c>TravelPurpose.m_Purpose = GoingToPrison(19)</c>；</description></item>
        /// <item><description>把可启用组件 <c>Arrived</c> 置位。</description></item>
        /// </list>
        ///
        /// 之后游戏自己的 <c>CitizenArriveJob</c>（<c>GoingToPrison</c> 分支 <c>IL_04BE</c>）
        /// 会把用途改成 <c>InPrison(21)</c> 并投递 <c>Arrive{..., Occupant}</c>，
        /// 再由 <c>ArriveJob</c> 把市民加进监狱的 <c>Occupant</c> ——
        /// **我们完全不碰 <c>Occupant</c>，也不自己写 <c>InPrison</c>**。
        ///
        /// 幂等：已经在监狱里且已被登记为占用者 → 不再写。返回是否真的做了写入。
        /// </summary>
        private bool TryImprison(
            EntityManager entityManager, Entity citizen, Entity prison, NativeArray<Entity> prisons)
        {
            if (!PhysicalImprisonmentEnabled || prison == Entity.Null || !entityManager.Exists(prison))
            {
                return false;
            }

            // **先看这个人是不是已经在某所监狱的 Occupant 里**：
            // 游戏自己写进去的可能是另一所（我们每天重挑监狱会导致"每天换监"，既浪费又看不出效果）。
            Entity holding = FindPrisonHolding(entityManager, prisons, citizen);
            if (holding != Entity.Null)
            {
                prison = holding;
            }

            // 幂等：已经指向这所监狱、且已经是它的占用者 → 什么都不用做。
            bool insidePrison = entityManager.HasComponent<CurrentBuilding>(citizen)
                && entityManager.GetComponentData<CurrentBuilding>(citizen).m_CurrentBuilding == prison;
            bool alreadyOccupant = holding != Entity.Null;

            if (!FinancialLawRules.NeedsArrivalFinalization(insidePrison, alreadyOccupant))
            {
                return false;
            }

            // 1) 当前建筑 = 监狱。
            CurrentBuilding current = new CurrentBuilding();
            current.m_CurrentBuilding = prison;
            if (entityManager.HasComponent<CurrentBuilding>(citizen))
            {
                entityManager.SetComponentData(citizen, current);
            }
            else
            {
                entityManager.AddComponentData(citizen, current);
            }

            // 2) 出行用途 = GoingToPrison（CitizenArriveJob 的 switch 就是按它分派的）。
            TravelPurpose purpose = new TravelPurpose();
            purpose.m_Purpose = Purpose.GoingToPrison;
            if (entityManager.HasComponent<TravelPurpose>(citizen))
            {
                entityManager.SetComponentData(citizen, purpose);
            }
            else
            {
                entityManager.AddComponentData(citizen, purpose);
            }

            // 3) Arrived 置位（游戏在"抵达"时也是这么做的）。
            if (entityManager.HasComponent<Arrived>(citizen))
            {
                entityManager.SetComponentEnabled<Arrived>(citizen, true);
            }

            // 4) 去掉"还在路上"的出行需求，免得他又按旧的 TripNeeded 走出去。
            RemovePrisonTrip(entityManager, citizen, false);

            return true;
        }

        /// <summary>该市民在哪一所监狱的 <c>Occupant</c> 缓冲里；都没有则返回 <c>Entity.Null</c>。</summary>
        private static Entity FindPrisonHolding(
            EntityManager entityManager, NativeArray<Entity> prisons, Entity citizen)
        {
            for (int i = 0; i < prisons.Length; i++)
            {
                Entity building = prisons[i];
                if (building == Entity.Null || !entityManager.Exists(building))
                {
                    continue;
                }

                if (IsOccupant(entityManager, building, citizen))
                {
                    return building;
                }
            }

            return Entity.Null;
        }

        /// <summary>该市民是否已经登记在这所监狱的 <c>Occupant</c> 缓冲里（只读检查）。</summary>
        private static bool IsOccupant(EntityManager entityManager, Entity building, Entity citizen)
        {
            if (building == Entity.Null || !entityManager.Exists(building)
                || !entityManager.HasBuffer<Occupant>(building))
            {
                return false;
            }

            DynamicBuffer<Occupant> occupants = entityManager.GetBuffer<Occupant>(building, true);
            for (int i = 0; i < occupants.Length; i++)
            {
                if (occupants[i].m_Occupant == citizen)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// **兜底**：直接落位 —— 自己把市民写进监狱的 <c>Occupant</c> 缓冲，
        /// 并把 <c>TravelPurpose</c> 置成 <c>InPrison(21)</c>、<c>CurrentBuilding</c> 指向监狱。
        ///
        /// ⚠️ 这一步**绕过游戏的行程簿记**（正常情况下只有
        /// <c>CitizenTravelPurposeSystem/ArriveJob</c> 会向 <c>Occupant</c> 写人）。
        /// 因此它由 <see cref="DirectImprisonmentEnabled"/> 控制且默认关闭；
        /// 释放时由 <see cref="RemoveStaleOccupancy"/> 做对称清理。
        /// 返回是否真的写入了。
        /// </summary>
        private bool TryDirectImprison(EntityManager entityManager, Entity citizen, Entity prison)
        {
            if (!DirectImprisonmentEnabled || prison == Entity.Null || !entityManager.Exists(prison))
            {
                return false;
            }

            if (!FinancialLawRules.NeedsDirectOccupancy(IsOccupant(entityManager, prison, citizen)))
            {
                return false;
            }

            // 1) 写进监狱的 Occupant 缓冲（缺缓冲就补一个）。
            if (!entityManager.HasBuffer<Occupant>(prison))
            {
                entityManager.AddBuffer<Occupant>(prison);
            }

            DynamicBuffer<Occupant> occupants = entityManager.GetBuffer<Occupant>(prison);
            occupants.Add(new Occupant(citizen));

            // 2) 当前建筑 = 监狱，用途 = InPrison(21)（与游戏自己写的一致）。
            CurrentBuilding current = new CurrentBuilding();
            current.m_CurrentBuilding = prison;
            if (entityManager.HasComponent<CurrentBuilding>(citizen))
            {
                entityManager.SetComponentData(citizen, current);
            }
            else
            {
                entityManager.AddComponentData(citizen, current);
            }

            TravelPurpose purpose = new TravelPurpose();
            purpose.m_Purpose = Purpose.InPrison;
            if (entityManager.HasComponent<TravelPurpose>(citizen))
            {
                entityManager.SetComponentData(citizen, purpose);
            }
            else
            {
                entityManager.AddComponentData(citizen, purpose);
            }

            return true;
        }

        // =====================================================================
        // 三、刑期生命周期：刑满释放 + 界面赦免 + 在押对账
        // =====================================================================

        private void ProcessReleases(int dayIndex)
        {
            try
            {
                FinancialLawState law = ExtensionStore.SnapshotLaw();

                // 刑满自动释放（刑期由子项目自己管）。
                List<string> due = FinancialLawRules.DueForRelease(
                    law, dayIndex, FinancialLawState.kMaxReleasesPerTick);

                // 界面「释放」按钮提交的赦免请求。
                int room = FinancialLawState.kMaxReleasesPerTick - due.Count;
                if (room > 0 && ExtensionStore.HasPendingReleases())
                {
                    List<string> requested = ExtensionStore.TakePendingReleases(room);
                    for (int i = 0; i < requested.Count; i++)
                    {
                        due.Add(requested[i]);
                    }
                }

                if (due.Count == 0)
                {
                    return;
                }

                Dictionary<string, Entity> entities = BuildCitizenMap(due);
                EntityManager entityManager = m_World.EntityManager;

                for (int i = 0; i < due.Count; i++)
                {
                    string citizenId = due[i];
                    Entity entity;
                    if (!entities.TryGetValue(citizenId, out entity)
                        || entity == Entity.Null || !entityManager.Exists(entity))
                    {
                        // 实体已不存在 → 只标记录（契约 §4）。
                        if (ExtensionStore.MarkConvictReleased(citizenId))
                        {
                            m_LastReleased += 1;
                        }

                        continue;
                    }

                    bool removed = true;
                    try
                    {
                        RemovePrisonTrip(entityManager, entity, true);
                        RemoveStaleOccupancy(entityManager, entity);
                        if (entityManager.HasComponent<Criminal>(entity))
                        {
                            entityManager.RemoveComponent<Criminal>(entity);
                        }
                    }
                    catch (Exception exception)
                    {
                        removed = false;
                        ModDiagnostics.InfoThrottled("Release failed: " + exception.Message);
                    }

                    if (removed)
                    {
                        if (ExtensionStore.MarkConvictReleased(citizenId))
                        {
                            m_LastReleased += 1;
                        }
                    }
                    else
                    {
                        // 这一轮没成功：放回队列，下一个 tick 重试。
                        ExtensionStore.RequeueRelease(citizenId);
                    }
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Release pass failed: " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        /// <summary>
        /// 去掉市民身上"前往监狱"的出行需求。
        /// <paramref name="removeTravelPurpose"/> = true 时连 <c>TravelPurpose</c> 一起移除
        /// （释放时用，让他重新规划回家）；收监时传 false —— 因为那一步刚把
        /// <c>TravelPurpose.m_Purpose</c> 置成 <c>GoingToPrison</c> 交给游戏的抵达逻辑。
        /// </summary>
        private static void RemovePrisonTrip(
            EntityManager entityManager, Entity citizen, bool removeTravelPurpose)
        {
            if (entityManager.HasBuffer<TripNeeded>(citizen))
            {
                DynamicBuffer<TripNeeded> trips = entityManager.GetBuffer<TripNeeded>(citizen);
                for (int i = trips.Length - 1; i >= 0; i--)
                {
                    if ((int)trips[i].m_Purpose == FinancialLawRules.kPurposeGoingToPrison)
                    {
                        trips.RemoveAt(i);
                    }
                }
            }

            if (removeTravelPurpose && entityManager.HasComponent<TravelPurpose>(citizen))
            {
                entityManager.RemoveComponent<TravelPurpose>(citizen);
            }
        }

        /// <summary>
        /// 释放时清理监狱的占用记录。
        ///
        /// **新增**占用永远由游戏自己的抵达逻辑负责（我们不碰）；
        /// 这里只移除那一条"已经不该再占用"的记录 —— 游戏自身的 <c>CriminalJob</c>
        /// 在监狱停用时也是同样的移除写法，否则囚犯人数会只增不减。
        /// </summary>
        private static void RemoveStaleOccupancy(EntityManager entityManager, Entity citizen)
        {
            if (!entityManager.HasComponent<CurrentBuilding>(citizen))
            {
                return;
            }

            Entity building = entityManager.GetComponentData<CurrentBuilding>(citizen).m_CurrentBuilding;
            bool insidePrison = building != Entity.Null
                && entityManager.Exists(building)
                && entityManager.HasComponent<PrisonBuilding>(building);

            if (!FinancialLawRules.NeedsOccupancyCleanup(true, insidePrison))
            {
                return;
            }

            if (!entityManager.HasBuffer<Occupant>(building))
            {
                return;
            }

            DynamicBuffer<Occupant> occupants = entityManager.GetBuffer<Occupant>(building);
            for (int i = occupants.Length - 1; i >= 0; i--)
            {
                if (occupants[i].m_Occupant == citizen)
                {
                    occupants.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// 每个游戏日的**在押对账**：保证"记录说在押"的人真的在押。
        ///
        /// 做三件事：
        /// <list type="number">
        /// <item><description>实体已不存在 → 标记记录为已释放（契约 §4）；</description></item>
        /// <item><description><c>Criminal</c> 组件被别的系统清掉 → 补回来，
        /// 并把 <c>m_JailTime</c> 重新对齐到**剩余刑期**（游戏会自己递减它，
        /// 不对齐就可能被提前放走）；</description></item>
        /// <item><description>押送需求丢了 → 重新写一条（人可能已经走回家或被抓出去过）。</description></item>
        /// </list>
        /// </summary>
        private void EnforceCustody(int dayIndex)
        {
            try
            {
                FinancialLawState law = ExtensionStore.SnapshotLaw();
                List<string> ids = FinancialLawRules.UnreleasedIds(
                    law, FinancialLawState.kMaxConvictionRecords);
                if (ids.Count == 0)
                {
                    return;
                }

                Dictionary<string, Entity> entities = BuildCitizenMap(ids);
                EntityManager entityManager = m_World.EntityManager;
                NativeArray<Entity> prisons = BuildPrisonList();
                Entity prison = Entity.Null;
                bool havePrison = PickPrison(entityManager, prisons, out prison);

                // 每天最多输出这么多行在押诊断（够看清"行程没走 / 走了一半 / 到了没计入"）。
                int diagnosticsLeft = kCustodyDiagnosticsPerDay;

                try
                {
                    for (int i = 0; i < ids.Count; i++)
                    {
                        string citizenId = ids[i];

                        Entity entity;
                        if (!entities.TryGetValue(citizenId, out entity)
                            || entity == Entity.Null || !entityManager.Exists(entity))
                        {
                            // 市民已经不在了：只标记录。
                            ExtensionStore.MarkConvictReleased(citizenId);
                            continue;
                        }

                        ConvictionRecord record = FinancialLawRules.FindActiveSentence(law, citizenId);
                        if (record == null)
                        {
                            continue;
                        }

                        int remaining = FinancialLawRules.RemainingJailDays(record.SentenceEndDay, dayIndex);

                        // **姓名自愈**：早期版本的具名占位符按出现顺序拼接，把
                        // `{LAST_NAME}·{FIRST_NAME}` 拼成了 `FIRST_NAME·阿尔伯特` 并**存进存档**；
                        // 修好解析器不会改写旧记录，所以每天用真名覆盖一次。
                        // （TryResolveCitizenName 只在真的解析出名字时返回非空，不会用降级名覆盖。）
                        string resolvedName = LocalizationResolver.TryResolveCitizenName(
                            m_World, entity, entity.Index);
                        if (!string.IsNullOrEmpty(resolvedName))
                        {
                            ExtensionStore.RefreshConvictName(citizenId, resolvedName);
                        }

                        // 组件被别的系统清掉了 → 补回来；否则把刑期对齐到剩余天数。
                        if (!entityManager.HasComponent<Criminal>(entity))
                        {
                            Criminal restore = new Criminal(
                                Entity.Null, CriminalFlags.Prisoner | CriminalFlags.Sentenced);
                            restore.m_JailTime = (ushort)remaining;
                            entityManager.AddComponentData(entity, restore);
                        }
                        else
                        {
                            Criminal current = entityManager.GetComponentData<Criminal>(entity);
                            CriminalFlags desiredFlags = current.m_Flags
                                | CriminalFlags.Prisoner | CriminalFlags.Sentenced;
                            ushort desiredJail = (ushort)remaining;

                            if (current.m_Flags != desiredFlags || current.m_JailTime != desiredJail)
                            {
                                current.m_Flags = desiredFlags;
                                current.m_JailTime = desiredJail;
                                entityManager.SetComponentData(entity, current);
                            }
                        }

                        // ===== 诊断：先记录"我们介入之前"的状态 =====
                        // 这是判断"游戏到底有没有处理这条抵达"的关键：
                        //   * 如果游戏处理过，它一定会把 Arrived 关掉（IL_01A5）、
                        //     并且要么把用途改成 InPrison(21)（成功），要么移除 TravelPurpose（IL_051C 失败）；
                        //   * 所以 next day 看到 arrived 仍为 True 且 purpose 仍是 19 ⇒ 游戏**根本没处理这个人**。
                        string before = diagnosticsLeft > 0
                            ? DescribeCitizen(entityManager, entity, citizenId, prison)
                            : null;

                        // 主机制：照游戏"抵达"的写法登记（幂等）。
                        bool native = havePrison && TryImprison(entityManager, entity, prison, prisons);
                        if (native)
                        {
                            m_LastEscorted += 1;
                        }

                        // 兜底（默认关）：直接落位。只有主机制没做成、且开关打开时才走。
                        bool direct = false;
                        if (!native && DirectImprisonmentEnabled && havePrison)
                        {
                            direct = TryDirectImprison(entityManager, entity, prison);
                            if (direct)
                            {
                                m_LastEscorted += 1;
                            }
                        }

                        if (before != null)
                        {
                            diagnosticsLeft -= 1;
                            ModDiagnostics.Info(string.Format(
                                "Law custody day={0} id={1} before[{2}] native={3} direct={4} after[{5}]",
                                dayIndex, citizenId, before, native, direct,
                                DescribeCitizen(entityManager, entity, citizenId, prison)));
                        }
                    }
                    // Q2：把候选监狱的真实结构打出来，确认我们选中的到底是不是合法监狱建筑。
                    // **必须在 Dispose 之前**（NativeArray 一旦释放就不能再读，否则只会触发
                    // 节流异常日志、一行都打不出来 —— 这正是上一轮 "Law prison 一行都没有" 的原因）。
                    LogPrisonCandidates(dayIndex, entityManager, prisons, prison);
                }
                finally
                {
                    prisons.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Custody pass failed: " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        /// <summary>
        /// 把一名在押市民的关键状态渲染成一行（用于 <c>before[...]</c> / <c>after[...]</c>）：
        /// <code>
        /// flags=Prisoner, Sentenced(66) jail=23 purpose=GoingToPrison(19) cb=389154:1
        ///   occupant=False arrived=True trips=0 target=none
        /// </code>
        /// **判读要点**：游戏一旦处理过这次"抵达"，一定会把 <c>Arrived</c> 关掉
        /// （<c>CitizenArriveJob IL_01A5</c>），并且要么把 purpose 改成 <c>InPrison(21)</c>（成功），
        /// 要么移除 <c>TravelPurpose</c>（<c>IL_051C</c> 失败）。
        /// 所以第二天 <c>arrived</c> 仍然是 <c>True</c> 且 purpose 仍然是 19
        /// ⇒ **游戏根本没有处理这个人**（问题在查询/调度，不在分支内部）。
        /// </summary>
        private static string DescribeCitizen(
            EntityManager entityManager, Entity citizen, string citizenId, Entity prison)
        {
            try
            {
                string flags = "none";
                int flagsValue = -1;
                int jail = -1;
                if (entityManager.HasComponent<Criminal>(citizen))
                {
                    Criminal criminal = entityManager.GetComponentData<Criminal>(citizen);
                    flags = criminal.m_Flags.ToString();
                    flagsValue = (int)criminal.m_Flags;
                    jail = criminal.m_JailTime;
                }

                string purpose = "none";
                if (entityManager.HasComponent<TravelPurpose>(citizen))
                {
                    Purpose value = entityManager.GetComponentData<TravelPurpose>(citizen).m_Purpose;
                    purpose = value.ToString() + "(" + ((int)value).ToString() + ")";
                }

                string currentBuilding = "none";
                if (entityManager.HasComponent<CurrentBuilding>(citizen))
                {
                    currentBuilding = Describe(
                        citizen, entityManager.GetComponentData<CurrentBuilding>(citizen).m_CurrentBuilding);
                }

                string target = "none";
                if (entityManager.HasComponent<Target>(citizen))
                {
                    target = Describe(citizen, entityManager.GetComponentData<Target>(citizen).m_Target);
                }

                int trips = entityManager.HasBuffer<TripNeeded>(citizen)
                    ? entityManager.GetBuffer<TripNeeded>(citizen, true).Length
                    : -1;

                bool arrived = entityManager.HasComponent<Arrived>(citizen)
                    && entityManager.IsComponentEnabled<Arrived>(citizen);

                bool occupant = prison != Entity.Null && IsOccupant(entityManager, prison, citizen);

                return string.Format(
                    "flags={0}({1}) jail={2} purpose={3} cb={4} occupant={5} arrived={6} trips={7} target={8}",
                    flags, flagsValue, jail, purpose, currentBuilding, occupant, arrived, trips, target);
            }
            catch (Exception exception)
            {
                return "diagnostics failed: " + exception.Message;
            }
        }

        /// <summary>
        /// Q2 诊断：把候选监狱的真实结构打出来（每天最多 4 所）——
        /// 确认我们选中的到底是不是"带 <c>Game.Buildings.Prison</c> 的建筑实例"，
        /// 以及容量/占用/停用状态。字段：
        /// <code>
        /// Law prison[0] ent=389154:1 prisonComp=True directPrisonData=False prefab=222:1
        ///   prefabPrisonData=True cap=200 occ=12 inactive=False picked=True
        /// </code>
        /// </summary>
        private void LogPrisonCandidates(
            int dayIndex, EntityManager entityManager, NativeArray<Entity> prisons, Entity picked)
        {
            try
            {
                int limit = prisons.Length < 4 ? prisons.Length : 4;
                for (int i = 0; i < limit; i++)
                {
                    Entity candidate = prisons[i];
                    if (candidate == Entity.Null)
                    {
                        continue;
                    }

                    bool prisonComp = entityManager.Exists(candidate)
                        && entityManager.HasComponent<PrisonBuilding>(candidate);

                    // PrisonData 通常只在 prefab 上；这里也顺带查一下实例上有没有。
                    bool directData = entityManager.Exists(candidate)
                        && entityManager.HasComponent<PrisonData>(candidate);

                    Entity prefab = Entity.Null;
                    if (entityManager.Exists(candidate) && entityManager.HasComponent<PrefabRef>(candidate))
                    {
                        prefab = entityManager.GetComponentData<PrefabRef>(candidate).m_Prefab;
                    }

                    bool prefabData = prefab != Entity.Null
                        && entityManager.Exists(prefab)
                        && entityManager.HasComponent<PrisonData>(prefab);

                    int cap = prefabData
                        ? entityManager.GetComponentData<PrisonData>(prefab).m_PrisonerCapacity
                        : 0;

                    int occ = entityManager.Exists(candidate) && entityManager.HasBuffer<Occupant>(candidate)
                        ? entityManager.GetBuffer<Occupant>(candidate, true).Length
                        : -1;

                    bool inactive = entityManager.Exists(candidate)
                        && entityManager.HasComponent<Building>(candidate)
                        && BuildingUtils.CheckOption(
                            entityManager.GetComponentData<Building>(candidate), BuildingOption.Inactive);

                    ModDiagnostics.Info(string.Format(
                        "Law prison day={0} [{1}] ent={2} prisonComp={3} directPrisonData={4} prefab={5} "
                        + "prefabPrisonData={6} cap={7} occ={8} inactive={9} picked={10}",
                        dayIndex,
                        i,
                        Describe(candidate, candidate),
                        prisonComp,
                        directData,
                        Describe(candidate, prefab),
                        prefabData,
                        cap,
                        occ,
                        inactive,
                        candidate == picked));
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Prison diagnostics failed: " + exception.Message);
            }
        }

        /// <summary>
        /// **日内探针**：每 <see cref="kProbeIntervalTicks"/> 个 tick 输出**一名**在押市民的状态，
        /// 整个会话最多 <see cref="kProbeBudget"/> 行。
        ///
        /// 为什么需要它：`EnforceCustody` 每个游戏日只跑一次（一个游戏日约 72 分钟真实时间），
        /// 而 `CitizenArriveJob` 是每帧跑的 —— 只看"每天一行"无法判断游戏到底有没有处理这些人。
        /// 有了日内探针就能在**同一个游戏日内**看到
        /// <c>arrived</c> 是否被游戏关掉、<c>purpose</c> 是否变成 <c>InPrison(21)</c>。
        /// </summary>
        public void ProbeCustody(int dayIndex, int tickIndex)
        {
            if (m_ProbeBudget <= 0 || m_World == null || !m_World.IsCreated)
            {
                return;
            }

            if (m_LastProbeTick != int.MinValue && tickIndex - m_LastProbeTick < kProbeIntervalTicks)
            {
                return;
            }

            m_LastProbeTick = tickIndex;

            try
            {
                FinancialLawState law = ExtensionStore.SnapshotLaw();
                List<string> ids = FinancialLawRules.UnreleasedIds(law, 1);
                if (ids.Count == 0)
                {
                    return;
                }

                string citizenId = ids[0];
                EntityManager entityManager = m_World.EntityManager;
                Dictionary<string, Entity> map = BuildCitizenMap(ids);

                Entity entity;
                if (!map.TryGetValue(citizenId, out entity) || !entityManager.Exists(entity))
                {
                    m_ProbeBudget -= 1;
                    ModDiagnostics.Info(string.Format(
                        "Law probe day={0} tick={1} id={2} entity=gone", dayIndex, tickIndex, citizenId));
                    return;
                }

                NativeArray<Entity> prisons = BuildPrisonList();
                try
                {
                    Entity holding = FindPrisonHolding(entityManager, prisons, entity);
                    m_ProbeBudget -= 1;
                    ModDiagnostics.Info(string.Format(
                        "Law probe day={0} tick={1} id={2} anyPrisonOccupant={3} holding={4} [{5}]",
                        dayIndex,
                        tickIndex,
                        citizenId,
                        holding != Entity.Null,
                        Describe(holding, holding),
                        DescribeCitizen(entityManager, entity, citizenId, holding)));
                }
                finally
                {
                    prisons.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Custody probe failed: " + exception.Message);
            }
        }

        /// <summary>
        /// 契约 §7：**因债务违约死亡**。默认关闭；**关闭时整个方法零动作**（第一步就返回）。
        ///
        /// 判定链（组合语义，任何一侧缺数据都不触发）：
        /// 1) **聚合侧（真实数据）**：主模组的爆仓统计（累计次数 / 累计亏损 / 最近爆仓日）。
        ///    读不到 ⇒ 上报 ready=false ⇒ 直接返回。
        /// 2) **归因侧（代理模型）**：把全市场累计爆仓亏损按"归一化投机度 × 归一化财产规模"
        ///    分摊给**已有的投机判决记录**，得到每人的归因亏损与债务比。
        /// 3) **候选 → 写入**：债务比 ≥ 阈值、嫌疑度 ≥ 参与门槛、且不在幂等键里的人，
        ///    按每天上限挑出来，写 `HealthProblem{Dead|RequireTransport}`（= 10，与游戏自身逐位一致），
        ///    写成功之后才登记公示名单。
        ///
        /// **绝不删除实体**：尸体、灵车请求、死亡日志、死亡统计与人口曲线
        /// 全部由游戏的 `HealthProblemSystem/HealthProblemJob` 处理。
        /// </summary>
        public void EnforceDebtDeaths(int dayIndex)
        {
            try
            {
                // （A011 二轮硬修）模组总开关停用 ⇒ 债务死亡零动作。
                // 停用分支（ExtensionRuntimeSystem 的 !enabled 早退）虽声称"不做任何采集与下发"，
                // 但仍每游戏日调 RunLawEnforcement → 本方法；此处此前只查 EnableDebtDeath
                // 设置项，玩家关掉模组后处决照常执行（与"停用就不动"的注释自相矛盾）。
                // 刑期释放 / 在押对账在 Tick 内与执法分离，不受本门控影响。
                if (!ExtensionStore.IsEnabled())
                {
                    return;
                }

                DebtDeathSettingsSnapshot settings = ExtensionStore.ResolveDebtDeathSettings();
                if (settings == null || !settings.Enabled)
                {
                    // 关闭开关 ⇒ 完全不动作（连聚合数据都不上报，避免任何副作用）。
                    return;
                }

                // ===== 聚合侧：真实爆仓统计（读不到就不触发）=====
                ExchangeBridge.LiquidationStats stats;
                bool ready = ExchangeBridge.TryReadLiquidationStats(out stats);

                ExtensionStore.ReportLiquidationAggregate(
                    ready,
                    ready ? stats.Count : 0,
                    ready ? stats.Loss : 0d,
                    ready ? stats.LastDay : -1);

                if (!DebtDeathRules.AggregateConfirms(
                        ready, stats.Count, stats.Loss, stats.LastDay, settings.MinLoss))
                {
                    if (!ready && !m_DebtDeathWarned)
                    {
                        m_DebtDeathWarned = true;
                        ModDiagnostics.Info(
                            "Debt death: liquidation statistics unavailable -> enforcement stays off");
                    }

                    return;
                }

                if (m_World == null || !m_World.IsCreated)
                {
                    return;
                }

                ExtensionStore.RollDebtDeathDay(dayIndex);

                DebtDeathState state = ExtensionStore.SnapshotDebtDeath();
                List<DebtDeathCandidate> candidates = BuildDebtDeathCandidates(state);

                if (candidates.Count == 0)
                {
                    return;
                }

                double totalWeight = 0d;
                for (int i = 0; i < candidates.Count; i++)
                {
                    totalWeight += DebtDeathRules.AttributionWeight(
                        candidates[i].Suspicion, candidates[i].HouseholdResources);
                }

                for (int i = 0; i < candidates.Count; i++)
                {
                    DebtDeathCandidate candidate = candidates[i];
                    double weight = DebtDeathRules.AttributionWeight(
                        candidate.Suspicion, candidate.HouseholdResources);
                    candidate.AttributedLoss = DebtDeathRules.AttributedLoss(stats.Loss, weight, totalWeight);
                    candidate.DebtRatioPercent = DebtDeathRules.DebtRatioPercent(
                        candidate.AttributedLoss, candidate.HouseholdResources);
                }

                List<string> selected = DebtDeathRules.SelectToday(
                    settings, state.DeathsToday, candidates, totalWeight, state.Processed);

                if (selected.Count == 0)
                {
                    return;
                }

                EntityManager entityManager = m_World.EntityManager;
                Dictionary<string, Entity> map = BuildCitizenMap(selected);

                for (int i = 0; i < selected.Count; i++)
                {
                    string citizenId = selected[i];
                    DebtDeathCandidate candidate = FindCandidate(candidates, citizenId);
                    if (candidate == null)
                    {
                        continue;
                    }

                    Entity entity = Entity.Null;
                    bool exists = map.TryGetValue(citizenId, out entity)
                        && entity != Entity.Null
                        && entityManager.Exists(entity);

                    if (DebtDeathRules.ShouldSkipCandidate(exists))
                    {
                        // 已迁出 / 已删除 / 索引失效：安全跳过，并记进幂等键，避免天天重试。
                        ExtensionStore.RecordDebtDeath(
                            citizenId,
                            candidate.Name + "（已迁出）",
                            candidate.AttributedLoss,
                            candidate.HouseholdResources,
                            candidate.Suspicion,
                            dayIndex);
                        continue;
                    }

                    if (!ApplyFatalDebt(entityManager, entity))
                    {
                        continue;
                    }

                    // 先写死亡组件、成功之后才记账（顺序不能反：记账成功但写入失败会"白死"）。
                    ExtensionStore.RecordDebtDeath(
                        citizenId,
                        candidate.Name,
                        candidate.AttributedLoss,
                        candidate.HouseholdResources,
                        candidate.Suspicion,
                        dayIndex);

                    ModDiagnostics.Info(string.Format(
                        "Debt death day={0} id={1} name={2} attributedLoss={3} "
                        + "household={4} ratio={5:0.#}% suspicion={6:0.#} "
                        + "aggregate[liquidations={7} loss={8} lastDay={9}]",
                        dayIndex,
                        citizenId,
                        candidate.Name,
                        MoneyFormat.Format(candidate.AttributedLoss),
                        MoneyFormat.Format(candidate.HouseholdResources),
                        candidate.DebtRatioPercent,
                        candidate.Suspicion,
                        stats.Count,
                        MoneyFormat.Format(stats.Loss),
                        stats.LastDay));
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled(
                    "Debt death pass failed: " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        /// <summary>
        /// 写**致命**的健康问题（游戏自身的死亡状态）。
        ///
        /// 关键事实（IL 证据见 README §5.7）：
        /// - `HealthProblemFlags.Dead = 2`、`RequireTransport = 8`；游戏自己在
        ///   `AddHealthProblemSystem/FindCitizensInBuildingJob IL_00B3-00BD` 里也是 `or 10`。
        /// - `HealthProblemSystem` 的查询是 `Citizen + UpdateFrame + ReadWrite&lt;HealthProblem&gt;`
        ///   （排除 Deleted/Temp）—— **没有其他前置要求**。
        /// - 它是**持久组件**（走 UpdateFrame 分桶），不存在"写入时机不对就被忽略"的竞态。
        ///
        /// **不删除实体、不写别的组件**（行程/载具的清理在游戏的 `HealthProblemJob` 里做）。
        /// </summary>
        private static bool ApplyFatalDebt(EntityManager entityManager, Entity citizen)
        {
            try
            {
                if (entityManager.HasComponent<Deleted>(citizen))
                {
                    return false;
                }

                HealthProblemFlags fatal =
                    HealthProblemFlags.Dead | HealthProblemFlags.RequireTransport;

                if (entityManager.HasComponent<HealthProblem>(citizen))
                {
                    HealthProblem existing = entityManager.GetComponentData<HealthProblem>(citizen);
                    if ((existing.m_Flags & HealthProblemFlags.Dead) != 0)
                    {
                        // 已经是死亡状态：不再重复写入（幂等的第二道保险）。
                        return false;
                    }

                    existing.m_Flags = existing.m_Flags | fatal;
                    entityManager.SetComponentData(citizen, existing);
                    return true;
                }

                HealthProblem problem = new HealthProblem(Entity.Null, fatal);
                entityManager.AddComponentData(citizen, problem);
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Fatal debt write failed: " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 归因候选人 = **已有的投机判决记录**里还活着、还没被"债务违约"处理过的人。
        ///
        /// 为什么用它：这些人是投机嫌疑模型**已经认定参与过投机**的市民，
        /// 而且我们手上有他们的嫌疑度与家庭财产 —— 正是代理模型归因所需的两个输入。
        /// （游戏没有逐市民爆仓记录，见 DebtDeathRules 的口径声明。）
        /// </summary>
        private List<DebtDeathCandidate> BuildDebtDeathCandidates(DebtDeathState state)
        {
            List<DebtDeathCandidate> candidates = new List<DebtDeathCandidate>();

            FinancialLawState law = ExtensionStore.SnapshotLaw();
            if (law == null || law.Convictions == null)
            {
                return candidates;
            }

            for (int i = 0; i < law.Convictions.Count; i++)
            {
                ConvictionRecord record = law.Convictions[i];
                if (record == null || string.IsNullOrEmpty(record.CitizenId))
                {
                    continue;
                }

                // 只看投机记录（死因记录不再参与），且跳过幂等键里已处理过的人。
                if (record.Deceased || !string.IsNullOrEmpty(record.Cause))
                {
                    continue;
                }

                if (state != null && state.HasProcessed(record.CitizenId))
                {
                    continue;
                }

                DebtDeathCandidate candidate = new DebtDeathCandidate();
                candidate.CitizenId = record.CitizenId;
                candidate.Name = record.Name;
                candidate.Suspicion = record.Suspicion;
                candidate.HouseholdResources = record.HouseholdResources;
                candidates.Add(candidate);
            }

            return candidates;
        }

        private static DebtDeathCandidate FindCandidate(List<DebtDeathCandidate> candidates, string citizenId)
        {
            if (candidates == null)
            {
                return null;
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i] != null
                    && string.Equals(candidates[i].CitizenId, citizenId, StringComparison.Ordinal))
                {
                    return candidates[i];
                }
            }

            return null;
        }

        /// <summary>把实体渲染成 <c>idx:version</c>（诊断用）。</summary>
        private static string Describe(Entity entity, Entity value)
        {
            if (value == Entity.Null)
            {
                return "none";
            }

            return value.Index.ToString() + ":" + value.Version.ToString()
                + (entity == value ? "(self)" : string.Empty);
        }

        // =====================================================================
        // 四、查询与依赖
        // =====================================================================

        /// <summary>
        /// 执法候选查询：<c>Citizen + HouseholdMember</c>，
        /// 排除已删除/临时实体与**已在押**（有 Criminal）的市民。
        /// </summary>
        private bool EnsureCitizenQuery()
        {
            if (m_CitizenQueryReady)
            {
                return true;
            }

            try
            {
                m_CitizenQuery = m_World.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<Citizen>(),
                    ComponentType.ReadOnly<HouseholdMember>(),
                    ComponentType.Exclude<Criminal>(),
                    ComponentType.Exclude<Deleted>(),
                    ComponentType.Exclude<Temp>());
                m_CitizenQueryReady = true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Citizen query failed: " + exception.Message);
            }

            return m_CitizenQueryReady;
        }

        /// <summary>任意市民查询（按实体 Index 重新定位用）。</summary>
        private bool EnsureAllCitizenQuery()
        {
            if (m_AllCitizenQueryReady)
            {
                return true;
            }

            try
            {
                m_AllCitizenQuery = m_World.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<Citizen>(),
                    ComponentType.Exclude<Deleted>(),
                    ComponentType.Exclude<Temp>());
                m_AllCitizenQueryReady = true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("All-citizen query failed: " + exception.Message);
            }

            return m_AllCitizenQueryReady;
        }

        private bool EnsurePrisonQuery()
        {
            if (m_PrisonQueryReady)
            {
                return true;
            }

            try
            {
                m_PrisonQuery = m_World.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<PrisonBuilding>(),
                    ComponentType.Exclude<Deleted>(),
                    ComponentType.Exclude<Temp>());
                m_PrisonQueryReady = true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Prison query failed: " + exception.Message);
            }

            return m_PrisonQueryReady;
        }

        /// <summary>取监狱列表（失败时返回空数组，调用方照常 Dispose）。</summary>
        private NativeArray<Entity> BuildPrisonList()
        {
            if (!EnsurePrisonQuery())
            {
                return new NativeArray<Entity>(0, Allocator.Temp);
            }

            try
            {
                return m_PrisonQuery.ToEntityArray(Allocator.Temp);
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Prison list failed: " + exception.Message);
                return new NativeArray<Entity>(0, Allocator.Temp);
            }
        }

        /// <summary>
        /// 为给定的 citizenId 集合建立 **完整市民标识 → Entity** 映射（一次遍历，避免 N×M）。
        /// 新标识包含实体版本；旧存档的纯序号标识只能按原索引降级定位。
        /// 失败时返回空字典（调用方按"实体不存在"处理）。
        /// </summary>
        private Dictionary<string, Entity> BuildCitizenMap(List<string> citizenIds)
        {
            Dictionary<string, Entity> map = new Dictionary<string, Entity>(StringComparer.Ordinal);

            HashSet<string> wanted = new HashSet<string>(citizenIds, StringComparer.Ordinal);
            HashSet<int> legacyIndexes = new HashSet<int>();
            for (int i = 0; i < citizenIds.Count; i++)
            {
                if (FinancialLawRules.EntityVersionFromCitizenId(citizenIds[i]) < 0)
                {
                    int index = FinancialLawRules.EntityIndexFromCitizenId(citizenIds[i]);
                    if (index >= 0)
                    {
                        legacyIndexes.Add(index);
                    }
                }
            }

            if (wanted.Count == 0 || !EnsureAllCitizenQuery())
            {
                return map;
            }

            NativeArray<Entity> citizens = m_AllCitizenQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < citizens.Length; i++)
                {
                    Entity citizen = citizens[i];
                    string currentId = FinancialLawRules.CitizenIdFor(citizen.Index, citizen.Version);
                    if (wanted.Contains(currentId))
                    {
                        map[currentId] = citizen;
                    }

                    if (legacyIndexes.Contains(citizen.Index))
                    {
                        string legacyId = FinancialLawRules.CitizenIdFor(citizen.Index);
                        if (wanted.Contains(legacyId))
                        {
                            map[legacyId] = citizen;
                        }
                    }
                }
            }
            finally
            {
                citizens.Dispose();
            }

            return map;
        }

        private CitySystem GetCitySystem()
        {
            if (m_CitySystem == null && m_World != null && m_World.IsCreated)
            {
                try
                {
                    m_CitySystem = m_World.GetOrCreateSystemManaged<CitySystem>();
                }
                catch (Exception exception)
                {
                    ModDiagnostics.InfoThrottled("CitySystem unavailable: " + exception.Message);
                }
            }

            return m_CitySystem;
        }
    }
}
