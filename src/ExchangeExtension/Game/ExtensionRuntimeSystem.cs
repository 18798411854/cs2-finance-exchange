using FinanceExchange.ExchangeExtension.Domain;
using Game;
using Game.City;
using Game.Simulation;
using System;
using System.Collections.Generic;
using FxDomain = FinanceExchange.Domain;

namespace FinanceExchange.ExchangeExtension
{
    /// <summary>
    /// 运行时系统：采集数据 → 交给领域层计算 → 把监管决策下发给主模组 → 落盘。
    ///
    /// 关键约定（都是从主模组踩坑总结来的）：
    ///   1. 用 tickIndex 去重，避免每帧都计算（CS2 的 OnUpdate 每帧都会调用）；
    ///   2. 每个 tick 都落盘，而不是只在游戏日切换时保存 —— 一个游戏日约 72 分钟，
    ///      期间强制结束游戏会丢掉全部进度；
    ///   3. 公司扫描**每个游戏日最多一次**（大地图上有上万个公司实体）；
    ///   4. 桥接失败一律安全降级（界面显示"未连接"，而不是把 0 当真数据）。
    /// </summary>
    public sealed class ExtensionRuntimeSystem : GameSystemBase
    {
        /// <summary>行情 tick 间隔（游戏分钟）。默认 5 分钟 ≈ 15 秒真实时间。</summary>
        private const int kIntervalMinutes = 5;

        /// <summary>熔断状态的强制对账间隔（tick 数）：约 20 × 15s ≈ 5 分钟真实时间。</summary>
        private const int kHaltResendTicks = 20;

        /// <summary>监管参数诊断的总预算（整个会话最多这么多行）。</summary>
        private const int kParameterDiagnostics = 6;

        /// <summary>监管参数诊断的剩余预算。</summary>
        private int m_ParameterDiagnosticsLeft = kParameterDiagnostics;

        /// <summary>熔断期间写诊断的间隔（tick 数）。</summary>
        private const int kHaltDiagnosticTicks = 20;

        private TimeSystem m_TimeSystem;
        private CityConfigurationSystem m_CityConfigurationSystem;
        private CityServiceBudgetSystem m_BudgetSystem;

        private CompanyScanner m_CompanyScanner;

        /// <summary>投机倒把执法（金融法规）：市民扫描 / 关监狱 / 没收 / 刑期生命周期。</summary>
        private SpeculationEnforcer m_SpeculationEnforcer;

        private string m_LoadedCityName;
        private int m_LastTickIndex = -1;
        private int m_LastDayIndex = -1;
        private int m_SaveCountdown;

        /// <summary>注册重试的节流倒计时。</summary>
        private int m_RegisterRetryCountdown;

        /// <summary>
        /// 最近一次**成功下发**给主模组的熔断状态（-1 = 本次会话尚未下发过任何状态）。
        /// 用它实现"只在状态变化时调用 SetMarketHalted"。
        /// </summary>
        private int m_LastSentHaltState = -1;

        /// <summary>
        /// 熔断状态的对账节流：即使状态没变，也每隔这么多 tick 重发一次，
        /// 避免主模组中途重载后与子项目的决策脱节。
        /// </summary>
        private int m_HaltResendCountdown;

        /// <summary>熔断持续期间的诊断节流（避免每个 tick 都写日志）。</summary>
        private int m_HaltDiagnosticCountdown;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_CityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            m_BudgetSystem = World.GetOrCreateSystemManaged<CityServiceBudgetSystem>();
            m_CompanyScanner = new CompanyScanner(World);
            m_SpeculationEnforcer = new SpeculationEnforcer(World);

            // 领域层的诊断出口挂到游戏日志上（领域层本身不依赖 Unity）。
            ModDiagnostics.Sink = FinanceExchange.Mod.log.Info;
        }

        protected override void OnUpdate()
        {
            // 注意：GameSystemBase.OnUpdate 是抽象成员，**不能**调用 base.OnUpdate()。
            if (m_TimeSystem == null)
            {
                return;
            }

            DateTime now = m_TimeSystem.GetCurrentDateTime();
            int slotsPerDay = Math.Max(1, 1440 / kIntervalMinutes);
            int dayIndex = now.Year * 366 + now.DayOfYear;
            int tickIndex = dayIndex * slotsPerDay
                + now.Hour * 60 / kIntervalMinutes
                + now.Minute / kIntervalMinutes;

            if (tickIndex == m_LastTickIndex)
            {
                return;
            }

            m_LastTickIndex = tickIndex;

            string cityName = m_CityConfigurationSystem == null
                ? "New City"
                : m_CityConfigurationSystem.cityName;
            if (string.IsNullOrEmpty(cityName))
            {
                cityName = "New City";
            }

            if (!string.Equals(m_LoadedCityName, cityName, StringComparison.Ordinal))
            {
                LoadCity(cityName);
            }

            Setting setting = Setting.Current;
            bool enabled = setting == null || setting.Enabled;
            ExtensionStore.SetEnabled(enabled);

            bool dayAdvanced = dayIndex != m_LastDayIndex;
            m_LastDayIndex = dayIndex;

            if (!enabled)
            {
                // 停用时只落盘，不做任何采集与下发（避免"关掉了还在动"）。
                //
                // 例外：法规执法的**刑期生命周期必须继续跑**。因为刑期由子项目自己管
                // （Criminal.m_JailTime 不会自动倒计时），如果连释放流程都停掉，
                // 玩家一关模组，在押市民就会永久卡在监狱里。
                RunLawEnforcement(dayIndex, dayAdvanced);
                SaveIfDue(cityName, setting);
                return;
            }

            // ===== 1) 从主模组读取指数与资金流（契约 §6）=====
            double indexValue;
            double indexChangePercent;
            bool bridged = ExchangeBridge.TryReadMarketIndex(out indexValue, out indexChangePercent);
            ExtensionStore.SetSource(bridged, indexValue, indexChangePercent);

            RegulatorData regulator;
            bool regulatorReady = ExchangeBridge.TryReadRegulatorData(out regulator);
            double baseIncome = ReadMonthlyBudgetIncome();

            // 契约 §八 v1.1：把「一键切换交易时段」的写入口挂到领域层（转发给主模组）。
            // 主模组缺失时处理器返回 false ⇒ 领域层报告失败、界面隐藏按钮，绝不显示错误态。
            ExtensionStore.TradingSessionToggleHandler = ExchangeBridge.TrySetTradingHoursEnabled;

            // 契约 §八：把主模组的交易时段状态同步进快照（监管面板据此显示状态与下一次开盘）。
            ExtensionStore.ReportTradingSession(
                regulatorReady ? regulator.TradingSessionState : 0,
                regulatorReady ? regulator.TradingSessionLabel : null,
                regulatorReady ? regulator.TradingSessionNextOpen : null,
                regulatorReady && regulator.TradingSessionEnabled,
                regulatorReady && regulator.CloseOnWeekends,
                ExchangeBridge.Supports("SetTradingHoursEnabled"));

            ExtensionStore.UpdateInflation(
                regulatorReady ? regulator.RealizedPnl : 0d,
                regulatorReady ? regulator.TaxBonus : 0d,
                regulatorReady ? regulator.ServiceFees : 0d,
                regulatorReady ? regulator.CollectedTotal : 0d,
                baseIncome,
                regulatorReady);

            // ===== 2) 监管 tick：熔断判定 + 政策到期回滚 + 政策回笼 =====
            ExtensionStore.ApplyRegulationTick(dayIndex, dayAdvanced, indexChangePercent);

            // ===== 3) 公司扫描（每个游戏日一次）+ 已上市行情回填 =====
            if (dayAdvanced)
            {
                if (m_CompanyScanner != null && !m_CompanyScanner.Scanned(dayIndex))
                {
                    int added = m_CompanyScanner.Scan(dayIndex);
                    // 上报扫描覆盖率（玩家裁定 ③）：主模组据此把"连续未见"的停牌窗口
                    // 从固定 5 天放宽到 ceil(公司数 / 单次上限) + 1 天，
                    // 这样无论城市多大都不会因为"轮转还没轮到"而误停牌。
                    //
                    // ⚠️ 只在**真的扫到公司**时上报：扫描抛异常时 LastScanTotal = 0，
                    // 若照报会把窗口从 9 天缩回 5 天 —— 大城市立刻会被误停牌。
                    // 宁可沿用上一次的覆盖率（可能偏保守），也不要因为一次失败而收窄。
                    if (m_CompanyScanner.LastScanTotal > 0)
                    {
                        ExchangeBridge.ReportCompanyScanCoverage(
                            m_CompanyScanner.LastScanTotal, CompanyScanner.kMaxPerScan);
                    }

                    ModDiagnostics.InfoThrottled(string.Format(
                        "Company scan day={0} newlyRegistered={1} total={2} window={3}d",
                        dayIndex,
                        added,
                        m_CompanyScanner.LastScanTotal,
                        FxDomain.ExchangeStore.EffectiveMissingDaysWindow));
                }

                ExchangeBridge.RefreshListedQuotes();
            }

            // ===== 3b) 上市公司实体存活复核（玩家核查项）=====
            // 判定归主模组：连续 N 个游戏日没被扫描到 ⇒ 停牌（N 由公司规模自适应，**绝不自动退市**）。
            // 未绑定的旧存档标的不受影响（主模组会直接返回 false）。
            if (dayAdvanced)
            {
                SuspendMissingListedCompanies(dayIndex);
            }

            // ===== 4) 监管自动发布政策（通胀超阈值自动加息/上调印花税等）=====
            if (dayAdvanced)
            {
                string autoPolicyId;
                string autoReason;
                if (ExtensionStore.AutoIssuePolicy(dayIndex, out autoPolicyId, out autoReason))
                {
                    FinanceExchange.Mod.log.Info("Auto policy issued: " + autoPolicyId + " (" + autoReason + ")");
                }
            }

            // ===== 4b) 金融法规与投机倒把执法（每游戏日一次 + 专项打击立即执行）=====
            RunLawEnforcement(dayIndex, dayAdvanced);

            // ===== 4c) 日内探针（每 8 个 tick 最多一行，整个会话 24 行）=====
            // 用来在**同一个游戏日内**观察游戏有没有处理我们写的"抵达"。
            if (m_SpeculationEnforcer != null)
            {
                m_SpeculationEnforcer.ProbeCustody(dayIndex, tickIndex);
            }

            // ===== 4d) 「一键审批」分批执行（每 tick 最多 25 家，界面不会卡）=====
            RunBulkApprove(dayIndex);

            // ===== 4e) 契约 §7：把「债务违约死亡」的四项设置推给领域层 =====
            // 领域层是纯 C#（不引用 Setting），与既有"收监开关"同一套路。
            // 每 tick 推一次，玩家改设置后界面与执法立即反映。
            Setting debtDeathSetting = Setting.Current;
            ExtensionStore.ReportDebtDeathSettings(
                debtDeathSetting != null && debtDeathSetting.EnableDebtDeath,
                debtDeathSetting == null ? 100d : debtDeathSetting.DebtDeathThresholdPercent,
                debtDeathSetting == null ? 3 : debtDeathSetting.DebtDeathDailyLimit,
                debtDeathSetting == null ? 0d : debtDeathSetting.DebtDeathMinLoss);

            // ===== 5) 把监管参数全量下发到主模组 =====
            RegulationView view = ExtensionStore.ResolveRegulation();
            ExchangeBridge.PushRegulation(view);

            // ===== 5a) 监管参数诊断（每天一次）：定位"涨跌停显示 100%"到底来自哪里 =====
            // 量纲说明：priceLimitPercent 的单位是「百分数」（10 = 10%），
            // 默认值 10、合法区间 [0, 100]，其中 0 表示"不限制"（界面另有该预设）。
            if (dayAdvanced && m_ParameterDiagnosticsLeft > 0)
            {
                m_ParameterDiagnosticsLeft -= 1;
                RegulationState baseState = ExtensionStore.SnapshotRegulation();
                Setting diagnosticsSetting = Setting.Current;
                ModDiagnostics.Info(string.Format(
                    "Regulation params day={0} effective.priceLimitPercent={1} base={2} "
                    + "setting.priceLimitPercent={3} activePolicies={4} max={5} default={6}",
                    dayIndex,
                    view.PriceLimitPercent,
                    baseState == null ? -1d : baseState.PriceLimitPercent,
                    diagnosticsSetting == null ? -1f : diagnosticsSetting.PriceLimitPercent,
                    view.ActivePolicyCount,
                    RegulationRules.kMaxPriceLimitPercent,
                    RegulationState.kDefaultPriceLimitPercent));
            }

            // ===== 5b) 熔断执行：判定在子项目，主模组只是执行方 =====
            DispatchMarketHalt(view, dayIndex);

            // ===== 5c) 契约 §5-R1：把**主模组**的熔断态回读上报（只读，不改判定）=====
            // 主模组可能被玩家/别的线手动 `SetMarketHalted`（不经过本子项目），
            // 所以这里每 tick 回读一次；面板按"任一为真即熔断中"显示，并注明来源。
            // 读不到时**沿用上一次已知值**（不假报"未熔断"）。
            bool mainHalted;
            string mainHaltReason;
            if (ExchangeBridge.TryReadMarketHalt(out mainHalted, out mainHaltReason))
            {
                ExtensionStore.ReportMainMarketHalt(mainHalted, mainHaltReason);
            }

            // ===== 6) 上市审批队列：把已批准但尚未注册成功的公司重试注册 =====
            if (dayAdvanced || m_RegisterRetryCountdown <= 0)
            {
                RetryPendingRegistrations();
                m_RegisterRetryCountdown = 4;
            }
            else
            {
                m_RegisterRetryCountdown -= 1;
            }

            // ===== 7) 既有的平滑示例字段（保留骨架行为）=====
            double smoothing = setting == null ? 0.25d : setting.Smoothing;
            ExtensionStore.ApplyTick(tickIndex, dayIndex, smoothing);

            // ===== 8) 落盘 =====
            SaveIfDue(cityName, setting);
        }

        protected override void OnDestroy()
        {
            if (!string.IsNullOrEmpty(m_LoadedCityName))
            {
                ExtensionPersistence.Save(m_LoadedCityName, ExtensionStore.ExportState());
            }

            base.OnDestroy();
        }

        /// <summary>
        /// 金融法规执法：每个游戏日一次例行执法 + 专项打击立即执行（契约 §5）。
        ///
        /// 注意这里**故意不受模组停用影响**：执法扫描只在启用且法规开启时才做，
        /// 但刑满释放 / 界面赦免 / 在押对账必须照常运行，否则关了模组就会有人永远蹲监狱。
        /// </summary>
        private void RunLawEnforcement(int dayIndex, bool dayAdvanced)
        {
            if (m_SpeculationEnforcer == null)
            {
                return;
            }

            if (!dayAdvanced && !ExtensionStore.IsCrackdownRequested())
            {
                return;
            }

            // 「真的收监」开关（设置项，默认开启）。关掉后只标记罪犯身份，监狱人口不会变化。
            Setting setting = Setting.Current;
            m_SpeculationEnforcer.PhysicalImprisonmentEnabled =
                setting == null || setting.EnablePrisonImprisonment;

            // 兜底「直接落位」（默认关）：绕过游戏抵达簿记，自己写 Occupant。
            m_SpeculationEnforcer.DirectImprisonmentEnabled =
                setting != null && setting.ForceDirectImprisonment;

            m_SpeculationEnforcer.Tick(dayIndex, dayAdvanced);

            // ===== 契约 §7：因债务违约死亡（**默认关闭**；关闭时零动作）=====
            // 只写 HealthProblem{Dead|RequireTransport} 一个组件，绝不删除实体 ——
            // 尸体、灵车、死亡日志、死亡统计与人口曲线全部由游戏自身系统处理。
            m_SpeculationEnforcer.EnforceDebtDeaths(dayIndex);
        }

        /// <summary>
        /// 「一键审批」：把界面请求的批量批准**分批**做完。
        ///
        /// 为什么不在触发器里一次做完：一次可能批准上百家公司，界面线程卡住比"慢一点"糟糕得多。
        /// 这里每 tick 最多批准 25 家；注册到主模组由既有的
        /// <see cref="RetryPendingRegistrations"/>（每 tick 最多 8 次反射调用）继续推进，
        /// 界面靠快照的 <c>listings.bulkActive/bulkApproved/bulkSkipped/bulkPending</c> 显示进度。
        /// </summary>
        private void RunBulkApprove(int dayIndex)
        {
            try
            {
                if (!ExtensionStore.IsBulkApproveActive())
                {
                    return;
                }

                const int kBulkBatchPerTick = 25;

                int approved;
                int skipped;
                bool more = ExtensionStore.StepBulkApprove(dayIndex, kBulkBatchPerTick, out approved, out skipped);
                if (more)
                {
                    return;
                }

                // 批准阶段结束；若还有待注册的公司，让它继续跑完再收尾。
                RegulationState state = ExtensionStore.SnapshotRegulation();
                if (ListingSystem.AwaitingRegistration(state).Count == 0)
                {
                    ExtensionStore.FinishBulkApprove();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bulk approve failed: " + exception.Message);
                ExtensionStore.FinishBulkApprove();
            }
        }

        /// <summary>
        /// 把熔断决策下发给主模组（契约 §1 v1.1：<c>SetMarketHalted(bool, string)</c>）。
        ///
        /// 规则：
        ///   * **判定仍然由子项目负责**（<see cref="RegulationView.CircuitBroken"/>），
        ///     主模组只是执行方，绝不回读它的状态来改判；
        ///   * **只在状态发生变化时调用**；此外每 <see cref="kHaltResendTicks"/> 个 tick
        ///     对账重发一次，防止主模组中途重载后与决策脱节；
        ///   * 下发失败（主模组未连接 / 调用抛异常）时**不改动**
        ///     <see cref="m_LastSentHaltState"/>，于是下一个 tick 会自动重试；
        ///     本地的熔断状态与快照字段**不会被清零**。
        /// </summary>
        private void DispatchMarketHalt(RegulationView view, int dayIndex)
        {
            if (view == null)
            {
                return;
            }

            bool halted = view.CircuitBroken;

            // 契约 §三十三「自由市场模式」（主模组关闭交易时段限制 ⇒ FreeMarketMode）：
            // **不触发自动熔断**。这里就是「自动 SetMarketHalted」的唯一触发点，所以只压掉**置位**；
            // 解除（halted=false）照常放行，否则上一 tick 已下发的熔断会被永久锁死在主模组里。
            // ⚠️ 玩家**手动**调用 ExchangeStore.SetMarketHalted 不经过这里，仍然照常可用。
            if (halted && FxDomain.ExchangeStore.FreeMarketMode)
            {
                halted = false;
            }

            // 决策规则放在领域层（纯函数，可单测）：
            // 状态变化时立即下发，否则按对账间隔重发。
            HaltDispatchDecision decision = RegulationRules.DecideHaltDispatch(
                m_LastSentHaltState, halted, m_HaltResendCountdown, kHaltResendTicks);

            m_HaltResendCountdown = decision.ResendCountdown;

            if (!decision.ShouldSend)
            {
                return;
            }

            string reason = halted
                ? "大盘跌幅触发熔断（解除日 " + view.CircuitBrokenUntilDay + "）"
                : string.Empty;

            string error;
            if (ExchangeBridge.TrySetMarketHalted(halted, reason, out error))
            {
                bool stateChanged = m_LastSentHaltState != (halted ? 1 : 0);
                m_LastSentHaltState = halted ? 1 : 0;

                if (stateChanged)
                {
                    FinanceExchange.Mod.log.Info(halted
                        ? "Market halted (circuit breaker) from day " + dayIndex
                        : "Market resumed from day " + dayIndex);
                }
            }
            else
            {
                // 降级：**不改动** m_LastSentHaltState，于是下一个 tick 会自动重试；
                // 本地的熔断状态与快照字段都不受影响。
                ModDiagnostics.InfoThrottled("Market halt not dispatched: " + error);
            }

            if (halted)
            {
                ReportHaltDiagnostics(view, dayIndex);
            }
        }

        /// <summary>熔断期间的诊断（与主模组状态对账，便于游戏内排查）。</summary>
        private void ReportHaltDiagnostics(RegulationView view, int dayIndex)
        {
            if (m_HaltDiagnosticCountdown > 0)
            {
                m_HaltDiagnosticCountdown -= 1;
                return;
            }

            m_HaltDiagnosticCountdown = kHaltDiagnosticTicks;

            bool readAvailable;
            bool remoteHalted = ExchangeBridge.TryReadMarketHalted(out readAvailable);

            ModDiagnostics.InfoThrottled(string.Format(
                "Circuit breaker active: day={0} until={1} threshold={2:0.##}% mainMod={3} agrees={4}",
                dayIndex,
                view.CircuitBrokenUntilDay,
                view.CircuitBreakerThreshold,
                readAvailable ? "connected" : "unavailable",
                readAvailable ? (remoteHalted == view.CircuitBroken).ToString() : "n/a"));
        }

        /// <summary>
        /// **每日一次的"上市公司还在不在"复核**（玩家核查项）。
        ///
        /// 对已上市清单里的每一家问主模组一句"该不该停牌"：
        ///   · 未绑定（旧存档）⇒ 主模组直接返回 false（安全）；
        ///   · 连续未见不足 5 日 ⇒ false（这是"限流没扫到"，不是消失）；
        ///   · 已达 5 日 ⇒ 主模组**自己复核天数并停牌** ⇒ 返回 true。
        ///
        /// 刻意**不**在这里判断天数：阈值只能有一处（`ListedCompanyLink.kMissingDaysBeforeSuspend`），
        /// 否则"扩展说 3 天、主模组说 5 天"这种口径分裂迟早出现。
        /// 也刻意**不**退市 —— 停牌后由玩家在监管面板决定退市/摘牌。
        /// </summary>
        private void SuspendMissingListedCompanies(int dayIndex)
        {
            RegulationState state = ExtensionStore.SnapshotRegulation();
            if (state == null)
            {
                return;
            }

            List<ListedCompany> listed = ListingSystem.Listed(state);
            int suspended = 0;
            for (int i = 0; i < listed.Count; i++)
            {
                ListedCompany company = listed[i];
                if (company == null || string.IsNullOrEmpty(company.CompanyId))
                {
                    continue;
                }

                // 本日刚扫描到的：计时器就是今天，绝不可能达阈值 ⇒ 省掉一次跨层调用。
                // （这同时让 ListedCompany.LastSeenDay 成为**真的被读**的镜像字段，
                //   而不是像以前那样"只写不读"。）
                if (company.LastSeenDay == dayIndex)
                {
                    continue;
                }

                string error;
                if (ExchangeBridge.TrySuspendListedCompanyMissing(company.CompanyId, dayIndex, out error))
                {
                    suspended += 1;
                }
            }

            if (suspended > 0)
            {
                FinanceExchange.Mod.log.Warn(
                    "Suspended " + suspended + " listed compan(y/ies) that disappeared from the city (day "
                    + dayIndex + "). They are NOT delisted; decide in the regulation panel.");
            }
        }

        /// <summary>
        /// 把「已批准但注册失败」的公司重新注册（主模组可能晚于本模组加载）。
        /// 每次最多尝试 <see cref="kMaxRegisterAttemptsPerTick"/> 家，避免一帧内爆量调用。
        /// </summary>
        private void RetryPendingRegistrations()
        {
            const int kMaxRegisterAttemptsPerTick = 8;

            RegulationState state = ExtensionStore.SnapshotRegulation();
            if (state == null || state.Listed == null)
            {
                return;
            }

            // 待注册 = 已批准但注册未成功的公司（见 ListingSystem.AwaitingRegistration）。
            List<CompanyCandidate> waiting = ListingSystem.AwaitingRegistration(state);
            int attempts = 0;
            for (int i = 0; i < waiting.Count && attempts < kMaxRegisterAttemptsPerTick; i++)
            {
                CompanyCandidate candidate = waiting[i];
                if (candidate == null)
                {
                    continue;
                }

                ListedCompany listed = ListingSystem.FindListed(state, candidate.CompanyId);
                if (listed == null || listed.Registered)
                {
                    continue;
                }

                attempts += 1;

                string error;
                bool registered = ExchangeBridge.TryRegisterListedCompany(candidate.CompanyId, out error);
                ExtensionStore.MarkCompanyRegistration(candidate.CompanyId, registered, error);

                if (registered)
                {
                    FinanceExchange.Mod.log.Info("Registered listed company: " + candidate.CompanyId + " " + candidate.SuggestedSymbol);
                }
            }
        }

        /// <summary>
        /// 通胀分母（契约 §6）：直接读游戏系统，不绕桥接。
        /// 取不到时保底 1。
        /// </summary>
        private double ReadMonthlyBudgetIncome()
        {
            if (m_BudgetSystem == null)
            {
                return 1d;
            }

            try
            {
                double income = m_BudgetSystem.GetTotalIncome();
                if (double.IsNaN(income) || double.IsInfinity(income) || income < 1d)
                {
                    return 1d;
                }

                return income;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Budget read failed: " + exception.Message);
                return 1d;
            }
        }

        private void SaveIfDue(string cityName, Setting setting)
        {
            int autosaveTicks = setting == null ? 5 : Math.Max(1, setting.AutosaveTicks);
            m_SaveCountdown -= 1;
            if (m_SaveCountdown <= 0)
            {
                m_SaveCountdown = autosaveTicks;
                ExtensionPersistence.Save(cityName, ExtensionStore.ExportState());
            }
        }

        private void LoadCity(string cityName)
        {
            m_LoadedCityName = cityName;
            m_SaveCountdown = 0;
            m_LastDayIndex = -1;
            m_HaltResendCountdown = 0;

            // 换城市时清掉财政零头，避免上一个城市的余数泄漏过来。
            PlayerMoneyBridge.ResetRemainder();

            Setting setting = Setting.Current;

            ExtensionState state;
            if (ExtensionPersistence.TryLoad(cityName, out state))
            {
                ExtensionStore.ImportState(state);
                ExtensionStore.SetCityName(cityName);

                // 门槛以设置项为准（玩家改过设置后，旧存档也应生效）。
                if (setting != null)
                {
                    ExtensionStore.SetListingThreshold(setting.ListingThreshold);
                    ExtensionStore.SetIpoOpen(true);
                }

                FinanceExchange.Mod.log.Info("Loaded extension state for city: " + cityName);
            }
            else
            {
                ExtensionStore.Reset(
                    cityName,
                    setting == null ? RegulationState.kDefaultPriceLimitPercent : setting.PriceLimitPercent,
                    setting == null ? ListingSystem.kDefaultThreshold : setting.ListingThreshold);
                ExtensionStore.SetCityName(cityName);
                FinanceExchange.Mod.log.Info("Started a new extension state for city: " + cityName);
            }
        }

        // =====================================================================
        // 诊断（供界面显示"主模组是否已连接"）
        // =====================================================================

        /// <summary>契约 §6 的读取链是否可用。</summary>
        public bool RegulatorReadReady
        {
            get { return ExchangeBridge.IsReady; }
        }
    }
}
