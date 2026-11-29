using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ExchangeExtension.Domain
{
    /// <summary>
    /// 子项目的领域状态仓库（纯 C#，不依赖 Unity / 游戏程序集）。
    ///
    /// 游戏层（ExtensionRuntimeSystem）负责"采集数据"，这里负责"计算状态"，
    /// 界面层（ExtensionUISystem）只读取 <see cref="BuildSnapshot"/> 的只读视图。
    /// 三层这样分开，绝大多数逻辑都能用 tests\run-domain-tests.cmd 直接验证。
    ///
    /// 所有公开成员都加锁：游戏层在模拟线程写，UI 层在 UI 线程读。
    /// </summary>
    public static class ExtensionStore
    {
        private static readonly object s_Lock = new object();

        private static ExtensionState s_State = new ExtensionState();
        private static string s_StatusMessage = "Waiting for city data";
        private static bool s_Enabled = true;
        private static string s_Language = "zh";

        // 来自主模组（FinanceExchange）的桥接数据；桥接不可用时保持 0 且 BridgeReady=false。
        private static bool s_BridgeReady;
        private static double s_SourceIndexValue;
        private static double s_SourceIndexChangePercent;

        /// <summary>
        /// 风险警示与退市的**只读镜像**（由游戏层每 tick 从主模组桥接进来）。
        ///
        /// 为什么不进 <see cref="ExtensionState"/>：它完全派生自主模组，存下来只会
        /// 产生"两个真相"（读档后本子项目的旧值覆盖主模局的新值）。因此它**不落盘**，
        /// 每次 <c>FillRegulation</c> 直接引用当前镜像。
        /// </summary>
        private static RiskWarningView s_RiskView = new RiskWarningView();

        /// <summary>
        /// 股价异动监管（已异动名单 + 预告）的**只读镜像**（每 tick 由游戏层从主模组桥接进来）。
        ///
        /// 与 <see cref="s_RiskView"/> 同一套理由：它完全派生自主模组，落盘只会产生
        /// "两个真相"（读档后旧值覆盖主模组新值），因此**不进存档**。
        /// </summary>
        private static AbnormalView s_AbnormalView = new AbnormalView();

        /// <summary>异动预告的只读镜像（主模组快照 assets[] 的 5 个预告字段）。</summary>
        private static AbnormalForecastView s_AbnormalForecastView = new AbnormalForecastView();

        /// <summary>
        /// 写入风险警示镜像（游戏层从 <c>ExchangeBridge</c> 读到后调用）。
        /// 传 null ⇒ 视为"主模组未连接"。
        ///
        /// **镜像变了就必须 bump Revision**：界面快照只在 <see cref="Revision"/> 变化时重建
        /// （见 <c>ExtensionUISystem.OnUpdate</c>）。以前这里只换引用、不 bump，于是"主模组
        /// 那边的风险状态变了、这一侧完全没变"的情况要等别的字段碰巧变化才会上屏 ——
        /// 退市这种"只改风险状态"的事件正是如此。现在镜像内容逐字比对，变了就 +1。
        /// </summary>
        public static void SetRiskWarningView(RiskWarningView view)
        {
            lock (s_Lock)
            {
                RiskWarningView next = view ?? new RiskWarningView();
                if (!string.Equals(RiskMirrorSignatureLocked(s_RiskView), RiskMirrorSignatureLocked(next), StringComparison.Ordinal))
                {
                    s_RiskView = next;
                    s_State.Revision += 1;
                    return;
                }

                // 内容逐字相同：保持最新对象即可，不为"同一个镜像"制造无意义的重渲染。
                s_RiskView = next;
            }
        }

        /// <summary>
        /// 风险镜像的**内容指纹**（用于判断"镜像到底变没变"）。调用方必须已持有 <see cref="s_Lock"/>。
        ///
        /// 为什么用字符串指纹而不是逐字段比较：风险行有 14+ 个字段、最多上百行，
        /// 手写比较函数一定会漏字段（漏一个就是本条 bug 的翻版）；拼串则"新增字段忘加"也会
        /// 被这里立刻发现（指纹不变 ⇒ 界面不刷新）。价格 / 涨跌幅也进指纹 ⇒ 每拍都会变，
        /// 与改动前的行为一致（原来靠 ApplyTick 每拍 bump）。
        /// </summary>
        private static string RiskMirrorSignatureLocked(RiskWarningView view)
        {
            if (view == null)
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(256);
            builder.Append(view.bridgeReady ? '1' : '0');
            builder.Append(view.readFailed ? '1' : '0');
            builder.Append('|').Append(view.failureReason ?? string.Empty);
            builder.Append('|').Append(view.warningCount);
            builder.Append('|').Append(view.delistingCount);
            builder.Append('|').Append(view.delistedCount);
            builder.Append('|').Append(view.message ?? string.Empty);

            List<RiskAssetView> assets = view.assets;
            builder.Append("|A").Append(assets == null ? -1 : assets.Count);
            if (assets != null)
            {
                for (int i = 0; i < assets.Count; i++)
                {
                    RiskAssetView row = assets[i];
                    if (row == null)
                    {
                        builder.Append("|null");
                        continue;
                    }

                    builder.Append('|').Append(row.assetId ?? string.Empty);
                    builder.Append('~').Append(row.symbol ?? string.Empty);
                    builder.Append('~').Append(row.name ?? string.Empty);
                    builder.Append('~').Append(row.price.ToString("R", CultureInfo.InvariantCulture));
                    builder.Append('~').Append(row.changePercent.ToString("R", CultureInfo.InvariantCulture));
                    builder.Append('~').Append(row.state);
                    builder.Append('~').Append(row.delisted ? '1' : '0');
                    builder.Append('~').Append(row.displayState);
                    builder.Append('~').Append(row.mergerDelisted ? '1' : '0');
                    builder.Append('~').Append(row.stateName ?? string.Empty);
                    builder.Append('~').Append(row.prefix ?? string.Empty);
                    builder.Append('~').Append(row.reason ?? string.Empty);
                    builder.Append('~').Append(row.sinceDay);
                    builder.Append('~').Append(row.delistingDaysRemaining);
                    builder.Append('~').Append(row.delistingDayIndex);
                    builder.Append('~').Append(row.blocksOpening ? '1' : '0');
                    List<string> visible = row.visibleActions;
                    builder.Append('~').Append(visible == null ? -1 : visible.Count);
                    if (visible != null)
                    {
                        for (int j = 0; j < visible.Count; j++)
                        {
                            builder.Append(',').Append(visible[j] ?? string.Empty);
                        }
                    }
                }
            }

            List<RiskActionEntryView> actions = view.actions;
            builder.Append("|L").Append(actions == null ? -1 : actions.Count);
            if (actions != null)
            {
                for (int i = 0; i < actions.Count; i++)
                {
                    RiskActionEntryView entry = actions[i];
                    if (entry == null)
                    {
                        builder.Append("|null");
                        continue;
                    }

                    builder.Append('|').Append(entry.dayIndex);
                    builder.Append('~').Append(entry.revision);
                    builder.Append('~').Append(entry.assetId ?? string.Empty);
                    builder.Append('~').Append(entry.symbol ?? string.Empty);
                    builder.Append('~').Append(entry.action ?? string.Empty);
                    builder.Append('~').Append(entry.fromState);
                    builder.Append('~').Append(entry.toState);
                    builder.Append('~').Append(entry.reason ?? string.Empty);
                    builder.Append('~').Append(entry.manual ? '1' : '0');
                }
            }

            return builder.ToString();
        }

        /// <summary>写入股价异动镜像（已异动名单；游戏层每 tick 桥接后调用；null ⇒ 视为主模组未连接）。</summary>
        public static void SetAbnormalView(AbnormalView view)
        {
            lock (s_Lock)
            {
                s_AbnormalView = view ?? new AbnormalView();
            }
        }

        /// <summary>写入异动预告镜像（游戏层每 tick 桥接后调用；null ⇒ 视为主模组未连接）。</summary>
        public static void SetAbnormalForecastView(AbnormalForecastView view)
        {
            lock (s_Lock)
            {
                s_AbnormalForecastView = view ?? new AbnormalForecastView();
            }
        }

        /// <summary>当前风险警示镜像的只读副本（诊断 / 断言用）。</summary>
        public static RiskWarningView RiskWarningViewNow()
        {
            lock (s_Lock)
            {
                return s_RiskView;
            }
        }

        /// <summary>写入一条风险操作结果文案（成功 / 失败都会显示在监管面板）。</summary>
        public static void ReportRiskMessage(string message)
        {
            lock (s_Lock)
            {
                s_RiskView.message = message ?? string.Empty;
                s_State.Revision += 1;
            }
        }

        /// <summary>供界面判断是否需要刷新。</summary>
        public static int Revision
        {
            get
            {
                lock (s_Lock)
                {
                    return s_State.Revision;
                }
            }
        }

        public static bool Enabled
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Enabled;
                }
            }
        }

        public static string CityName
        {
            get
            {
                lock (s_Lock)
                {
                    return s_State.CityName;
                }
            }
        }

        /// <summary>界面语言（"zh" / "en"）。影响政策名与通胀等级文案。</summary>
        public static string Language
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Language;
                }
            }
        }

        public static void SetLanguage(string language)
        {
            lock (s_Lock)
            {
                s_Language = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
            }
        }

        /// <summary>新建城市或重开存档时清空状态。</summary>
        public static void Reset(string cityName)
        {
            Reset(cityName, RegulationState.kDefaultPriceLimitPercent, ListingSystem.kDefaultThreshold);
        }

        /// <summary>
        /// 新建城市或重开存档时清空状态，并用设置项里的默认值初始化监管参数与 IPO 门槛。
        /// </summary>
        public static void Reset(string cityName, double defaultPriceLimitPercent, int ipoThreshold)
        {
            lock (s_Lock)
            {
                s_State = new ExtensionState();
                s_State.CityName = string.IsNullOrEmpty(cityName) ? "New City" : cityName;
                s_State.Revision = 1;
                s_StatusMessage = "Initialized";

                s_State.Regulation.ResetToDefaults();
                s_State.Regulation.PriceLimitPercent = ExtensionRules.Clamp(
                    defaultPriceLimitPercent, 0d, RegulationRules.kMaxPriceLimitPercent);
                s_State.Regulation.ListingThreshold = ListingSystem.NormalizeThreshold(ipoThreshold);
                s_State.Regulation.SetIpoOpen(true);
                s_State.Regulation.EnsureInitialized();

                // 必须一并重置启用标志：否则上一个城市的"停用"状态会泄漏到新城市
                // （测试 test 就抓到过这个状态泄漏）。
                s_Enabled = true;
                s_BridgeReady = false;
                s_SourceIndexValue = 0d;
                s_SourceIndexChangePercent = 0d;
                s_PendingReleases.Clear();
                ModDiagnostics.Reset();
            }
        }

        public static void SetCityName(string cityName)
        {
            lock (s_Lock)
            {
                if (!string.IsNullOrEmpty(cityName))
                {
                    s_State.CityName = cityName;
                }
            }
        }

        public static void SetEnabled(bool enabled)
        {
            lock (s_Lock)
            {
                s_Enabled = enabled;
                s_State.Revision += 1;
                s_StatusMessage = enabled ? "Enabled" : "Disabled";
            }
        }

        /// <summary>
        /// 模组总开关当前状态（A011 二轮新增只读口）。
        /// 停用时采集与执法一概冻结，唯刑期释放 / 在押对账照旧（见 SpeculationEnforcer.Tick）。
        /// </summary>
        public static bool IsEnabled()
        {
            lock (s_Lock)
            {
                return s_Enabled;
            }
        }

        /// <summary>
        /// 记录来自主模组的桥接数据。桥接失败时传 bridgeReady=false，
        /// 界面会据此显示"未连接"，而不是把 0 当成真实数据。
        /// </summary>
        public static void SetSource(bool bridgeReady, double indexValue, double indexChangePercent)
        {
            lock (s_Lock)
            {
                s_BridgeReady = bridgeReady;
                s_SourceIndexValue = bridgeReady ? indexValue : 0d;
                s_SourceIndexChangePercent = bridgeReady ? indexChangePercent : 0d;
            }
        }

        /// <summary>每个行情 tick 由游戏层调用。</summary>
        public static void ApplyTick(int tickIndex, int dayIndex, double smoothing)
        {
            lock (s_Lock)
            {
                s_State.TickIndex = tickIndex;
                s_State.DayIndex = dayIndex;

                if (!s_Enabled)
                {
                    s_State.LastDelta = 0d;
                    return;
                }

                // 占位规则：把来源指数的涨跌幅按平滑系数累积进 Value。
                // 需求落地后，把这里替换成真正的业务规则（仍建议把纯计算搬到 ExtensionRules）。
                double raw = s_BridgeReady ? s_SourceIndexChangePercent : 0d;
                s_State.LastDelta = ExtensionRules.SmoothDelta(raw, smoothing);
                s_State.Value = ExtensionRules.Accumulate(s_State.Value, s_State.LastDelta);
                s_State.SampleCount += 1;
                s_State.Revision += 1;
                s_StatusMessage = s_BridgeReady
                    ? "Linked to FinanceExchange"
                    : "Standalone (FinanceExchange not loaded)";
            }
        }

        public static RegulationSnapshot BuildRegulationSnapshot()
        {
            lock (s_Lock)
            {
                RegulationSnapshot snapshot = new RegulationSnapshot();
                FillRegulation(snapshot);
                snapshot.panelCompact = s_State.PanelCompactMode;
                return snapshot;
            }
        }

        /// <summary>
        /// 把监管相关的全部字段填进快照（契约 §2）。
        /// 调用方必须已持有 <see cref="s_Lock"/>（或正在构造自己的副本）。
        /// </summary>
        private static void FillRegulation(ExtensionSnapshot target)
        {
            if (target == null)
            {
                return;
            }

            RegulationSnapshot regulation = new RegulationSnapshot();
            FillRegulation(regulation);
            regulation.panelCompact = s_State.PanelCompactMode;

            target.inflation = regulation.inflation;
            target.regulator = regulation.regulator;
            target.policies = regulation.policies;
            target.listings = regulation.listings;
            target.law = regulation.law;
            target.risk = regulation.risk;
            target.abnormal = regulation.abnormal;
            target.abnormalForecast = regulation.abnormalForecast;
        }

        /// <summary>调用方必须已持有 <see cref="s_Lock"/>。</summary>
        private static void FillRegulation(RegulationSnapshot snapshot)
        {
            RegulationState state = s_State.Regulation;
            if (state == null)
            {
                state = new RegulationState();
                s_State.Regulation = state;
            }

            state.EnsureInitialized();

            RegulationView view = RegulationEngine.Resolve(state);
            string language = s_Language;

            // ===== 风险警示与退市（只读镜像自主模组；本子项目不落盘）=====
            snapshot.risk = s_RiskView == null ? new RiskWarningView() : s_RiskView;

            // ===== 股价异动（已异动名单 + 预告）：同样是**只读镜像**，不落盘 =====
            snapshot.abnormal = s_AbnormalView == null ? new AbnormalView() : s_AbnormalView;
            snapshot.abnormalForecast = s_AbnormalForecastView == null
                ? new AbnormalForecastView()
                : s_AbnormalForecastView;

            snapshot.revision = s_State.Revision;
            snapshot.statusMessage = s_StatusMessage;

            // ===== inflation =====
            snapshot.inflation.index = state.Index;
            snapshot.inflation.pressure = state.Pressure;
            snapshot.inflation.injected = state.Injected;

            // drained = 印花税等已收税（state.Drained）+ 政策回吐（PolicyDrain）
            //         + 罚没回笼（Law.LawDrain，REGULATION-CONTRACT §5 的"罚没"项）
            double lawDrain = state.Law == null ? 0d : state.Law.LawDrain;
            snapshot.inflation.drained = state.Drained + state.PolicyDrain + lawDrain;
            snapshot.inflation.net = InflationRules.Safe(state.Injected) - snapshot.inflation.drained;
            snapshot.inflation.level = RegulationRules.LevelFor(state.Index);

            // ===== regulator =====
            snapshot.regulator.priceLimitPercent = view.PriceLimitPercent;
            snapshot.regulator.leverageCap = view.LeverageCap;
            snapshot.regulator.stampDutyPercent = view.StampDutyPercent;
            snapshot.regulator.circuitBreakerThreshold = view.CircuitBreakerThreshold;
            snapshot.regulator.circuitBroken = view.CircuitBroken;
            snapshot.regulator.circuitBrokenUntilDay = view.CircuitBroken ? state.CircuitBrokenUntilDay : -1;
            snapshot.regulator.collectedTotal = state.CollectedTotal;

            // 契约 §八：交易时段状态（主模组闸门状态的只读同步）。
            snapshot.regulator.tradingSessionState = s_TradingSessionState;
            snapshot.regulator.tradingSessionLabel = s_TradingSessionLabel;
            snapshot.regulator.tradingSessionNextOpen = s_TradingSessionNextOpen;
            snapshot.regulator.tradingSessionEnabled = s_TradingSessionEnabled;
            snapshot.regulator.closeOnWeekends = s_CloseOnWeekends;
            snapshot.regulator.tradingSessionToggleAvailable = s_TradingSessionToggleAvailable;
            snapshot.regulator.alertCount = state.AlertCount;
            snapshot.regulator.activePolicyCount = view.ActivePolicyCount;
            snapshot.regulator.tradingHalted = view.TradingHalted;

            List<SuspendedAssetEntry> suspended = RegulationEngine.SuspendedList(state);
            for (int i = 0; i < suspended.Count; i++)
            {
                SuspendedAssetEntry entry = suspended[i];
                if (entry == null)
                {
                    continue;
                }

                SuspendedAssetView item = new SuspendedAssetView();
                item.assetId = entry.AssetId;
                item.symbol = entry.Symbol;
                item.reason = entry.Reason;
                item.dayIndex = entry.DayIndex;
                snapshot.regulator.suspended.Add(item);
            }

            snapshot.regulator.suspendedCount = snapshot.regulator.suspended.Count;

            // ===== policies =====
            for (int i = 0; i < state.ActivePolicies.Count; i++)
            {
                ActivePolicy active = state.ActivePolicies[i];
                if (active == null)
                {
                    continue;
                }

                PolicyDefinition definition = PolicyCatalog.Find(active.Id);
                if (definition == null)
                {
                    continue;
                }

                PolicyView policy = new PolicyView();
                policy.id = definition.Id;
                policy.name = definition.Name(language);
                policy.summary = definition.Summary(language);
                policy.remainingDays = active.RemainingDays < 0 ? 0 : active.RemainingDays;
                policy.totalDays = active.TotalDays <= 0 ? definition.DurationDays : active.TotalDays;
                policy.direction = PolicyDirection.Normalize(definition.Direction);
                snapshot.policies.Add(policy);
            }

            // ===== listings =====
            snapshot.listings.ipoOpen = view.IpoOpen;
            snapshot.listings.threshold = state.ListingThreshold;

            List<CompanyCandidate> pending = ListingSystem.Pending(state);
            for (int i = 0; i < pending.Count; i++)
            {
                CompanyCandidate candidate = pending[i];
                ListingCandidateView item = new ListingCandidateView();
                item.companyId = candidate.CompanyId;
                item.name = candidate.Name;
                item.sector = candidate.Sector;
                item.scale = candidate.Scale;
                item.employees = candidate.Employees;
                item.suggestedSymbol = candidate.SuggestedSymbol;
                item.suggestedPrice = candidate.SuggestedPrice;
                item.eligible = candidate.Eligible;
                item.reason = candidate.Reason;
                snapshot.listings.pending.Add(item);
            }

            List<ListedCompany> listed = ListingSystem.Listed(state);
            for (int i = 0; i < listed.Count; i++)
            {
                ListedCompany company = listed[i];
                ListingListedView item = new ListingListedView();
                item.companyId = company.CompanyId;
                item.symbol = company.Symbol;
                item.name = company.Name;
                item.dayIndex = company.DayIndex;
                item.price = company.Price;
                item.changePercent = company.ChangePercent;
                snapshot.listings.listed.Add(item);
            }

            // ===== 「一键审批」进度（契约 §2 的 listings.bulk*）=====
            snapshot.listings.bulkActive = state.BulkActive;
            snapshot.listings.bulkApproved = state.LastBulkApproved;
            snapshot.listings.bulkSkipped = state.LastBulkSkipped;
            snapshot.listings.bulkPending = ListingSystem.AwaitingRegistration(state).Count;

            // ===== law（FINANCIAL_LAW-CONTRACT §3）=====
            FillLaw(snapshot.law, state.Law, language);
        }

        /// <summary>
        /// 填充金融法规视图。调用方必须已持有 <see cref="s_Lock"/>。
        /// 字段名与小写形态**逐字**对应契约 §3。
        /// </summary>
        private static void FillLaw(LawView view, FinancialLawState law, string language)
        {
            if (view == null)
            {
                return;
            }

            if (law == null)
            {
                law = new FinancialLawState();
            }

            law.EnsureInitialized();

            view.enabled = law.Enabled;
            view.crackdownActive = law.CrackdownActive;
            view.suspicionThreshold = law.SuspicionThreshold;
            view.jailDays = law.JailDays;
            view.confiscationPercent = law.ConfiscationPercent;
            view.scannedToday = law.ScannedToday;
            view.convictedTotal = law.ConvictedTotal;
            view.jailedNow = FinancialLawRules.JailedCount(law);
            view.confiscatedTotal = law.ConfiscatedTotal;
            view.lastSweepDay = law.LastSweepDay;

            // ===== 契约 §7：因债务违约死亡 =====
            view.debtDeathEnabled = IsDebtDeathEnabled();
            view.debtDeathsToday = law.DebtDeath == null ? 0 : law.DebtDeath.DeathsToday;
            view.debtDeathsTotal = law.DebtDeath == null ? 0 : law.DebtDeath.DeathsTotal;
            view.liquidationReady = s_Liquidation.Ready;
            view.liquidationCount = s_Liquidation.Count;
            view.liquidationLoss = s_Liquidation.Loss;

            view.articles.Clear();
            FinancialLawArticle[] all = FinancialLawCatalog.All();
            for (int i = 0; i < all.Length; i++)
            {
                FinancialLawArticle article = all[i];
                LawArticleView item = new LawArticleView();
                item.id = article.Id;
                item.name = article.Name(language);
                item.summary = article.Summary(language);
                item.enabled = FinancialLawRules.IsArticleEnabled(law, article.Id);
                view.articles.Add(item);
            }

            // 三套参数预设（宽松 / 中性 / 严格）：界面按钮直接读这里的值，
            // C# 侧是**唯一事实来源**，避免两端各写一份常量而漂移。
            view.presets.Clear();
            LawPreset[] presets = LawPresetCatalog.All();
            for (int i = 0; i < presets.Length; i++)
            {
                LawPreset preset = presets[i];
                LawPresetView item = new LawPresetView();
                item.id = preset.Id;
                item.name = preset.Name(language);
                item.suspicionThreshold = preset.SuspicionThreshold;
                item.jailDays = preset.JailDays;
                item.confiscationPercent = preset.ConfiscationPercent;
                view.presets.Add(item);
            }

            view.convicted.Clear();
            for (int i = 0; i < law.Convictions.Count; i++)
            {
                ConvictionRecord record = law.Convictions[i];
                if (record == null)
                {
                    continue;
                }

                LawConvictionView item = new LawConvictionView();
                item.citizenId = record.CitizenId;
                item.name = record.Name;
                item.articleId = record.ArticleId;
                item.articleName = record.ArticleName;
                item.suspicion = record.Suspicion;
                item.jailDays = record.JailDays;
                item.confiscated = record.Confiscated;
                item.householdResources = record.HouseholdResources;
                item.dayIndex = record.DayIndex;
                item.released = record.Released;
                item.cause = record.Cause == null ? string.Empty : record.Cause;
                item.debtAmount = record.DebtAmount;
                item.deceased = record.Deceased;
                view.convicted.Add(item);
            }
        }

        // =====================================================================
        // 金融监管：供游戏层与界面触发器调用的入口
        //
        // 约定：所有入口都在锁内修改 s_State.Regulation 并 **+1 Revision**，
        // 这样界面系统下一帧就会推送新快照。
        // =====================================================================

        /// <summary>最近一次处理的游戏日（界面触发器需要它给业务打时间戳）。</summary>
        public static int CurrentDayIndex()
        {
            lock (s_Lock)
            {
                return s_State.DayIndex;
            }
        }

        /// <summary>把一条面向玩家的提示写进状态（界面会显示在 statusMessage）。</summary>
        public static void ReportMessage(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            lock (s_Lock)
            {
                s_StatusMessage = message;
                s_State.Revision += 1;
            }
        }

        /// <summary>读监管状态（已加锁的防御性副本，调用方不得长期持有）。</summary>
        public static RegulationState SnapshotRegulation()
        {
            lock (s_Lock)
            {
                RegulationState state = s_State.Regulation;
                if (state == null)
                {
                    state = new RegulationState();
                    s_State.Regulation = state;
                }

                return state.Clone();
            }
        }

        /// <summary>按条件自动发布政策。返回是否真的出台了政策。</summary>
        public static bool AutoIssuePolicy(int dayIndex, out string policyId, out string reason)
        {
            lock (s_Lock)
            {
                bool issued = RegulationEngine.AutoIssue(
                    s_State.Regulation, dayIndex, out policyId, out reason);
                if (issued)
                {
                    s_State.Revision += 1;
                    s_StatusMessage = "监管自动出台政策：" + policyId;
                }

                return issued;
            }
        }

        /// <summary>主动发布一项政策。</summary>
        public static bool IssuePolicy(string policyId, int dayIndex, out string error)        {
            lock (s_Lock)
            {
                bool issued = RegulationEngine.IssuePolicy(
                    s_State.Regulation, policyId, dayIndex, "manual", out error);
                if (issued)
                {
                    s_State.Revision += 1;
                    s_StatusMessage = "已发布政策：" + policyId;
                }

                return issued;
            }
        }

        /// <summary>手动停牌。</summary>
        public static bool SuspendAsset(string assetId, string symbol, string reason, int dayIndex)
        {
            lock (s_Lock)
            {
                bool ok = RegulationEngine.Suspend(s_State.Regulation, assetId, symbol, reason, dayIndex);
                if (ok)
                {
                    s_State.Revision += 1;
                    s_StatusMessage = "已停牌：" + assetId;
                }

                return ok;
            }
        }

        /// <summary>手动复牌。</summary>
        public static bool ResumeAsset(string assetId)
        {
            lock (s_Lock)
            {
                bool ok = RegulationEngine.Resume(s_State.Regulation, assetId);
                if (ok)
                {
                    s_State.Revision += 1;
                    s_StatusMessage = "已复牌：" + assetId;
                }

                return ok;
            }
        }

        /// <summary>手动调整涨跌停幅度。</summary>
        public static void SetPriceLimit(double percent)
        {
            lock (s_Lock)
            {
                RegulationEngine.SetPriceLimit(s_State.Regulation, percent);
                s_State.Revision += 1;
                s_StatusMessage = "涨跌停调整为 " + percent.ToString("0.##") + "%";
            }
        }

        /// <summary>手动调整印花税。</summary>
        public static void SetStampDuty(double percent)
        {
            lock (s_Lock)
            {
                RegulationEngine.SetStampDuty(s_State.Regulation, percent);
                s_State.Revision += 1;
                s_StatusMessage = "印花税调整为 " + percent.ToString("0.###") + "%";
            }
        }

        /// <summary>手动调整杠杆上限。</summary>
        public static void SetLeverageCap(double maxLeverage)
        {
            lock (s_Lock)
            {
                RegulationEngine.SetLeverageCap(s_State.Regulation, maxLeverage);
                s_State.Revision += 1;
                s_StatusMessage = "杠杆上限调整为 " + maxLeverage.ToString("0.##") + " 倍";
            }
        }

        /// <summary>恢复默认监管参数并清空政策。</summary>
        public static void ResetRegulation()
        {
            lock (s_Lock)
            {
                RegulationEngine.ResetRegulation(s_State.Regulation);
                s_State.Revision += 1;
                s_StatusMessage = "监管参数已恢复默认";
            }
        }

        /// <summary>设置 IPO 规模门槛。</summary>
        public static void SetListingThreshold(int threshold)
        {
            lock (s_Lock)
            {
                s_State.Regulation.ListingThreshold = ListingSystem.NormalizeThreshold(threshold);
                s_State.Revision += 1;
            }
        }

        /// <summary>设置玩家侧的 IPO 开关。</summary>
        public static void SetIpoOpen(bool open)
        {
            lock (s_Lock)
            {
                s_State.Regulation.SetIpoOpen(open);
                s_State.Revision += 1;
                s_StatusMessage = open ? "已恢复 IPO 受理" : "已暂停 IPO 受理";
            }
        }

        /// <summary>登记（或刷新）候选公司。返回是否为新增。</summary>
        public static bool RegisterCompany(
            string companyId,
            string name,
            string sector,
            int scale,
            int employees,
            int dayIndex)
        {
            lock (s_Lock)
            {
                bool added;
                bool ok = ListingSystem.Register(
                    s_State.Regulation, companyId, name, sector, scale, employees, dayIndex, out added);
                if (ok && added)
                {
                    s_State.Revision += 1;
                }

                return ok && added;
            }
        }

        /// <summary>
        /// 审批队列变化（批准/驳回/回填注册结果）。
        /// 由界面触发器或游戏层调用；返回是否有实际变化。
        /// </summary>
        public static bool ApproveListing(string companyId, int dayIndex, out string error)
        {
            lock (s_Lock)
            {
                bool ok = ListingSystem.Approve(s_State.Regulation, companyId, dayIndex, out error);
                if (ok)
                {
                    s_State.Revision += 1;
                    s_StatusMessage = "已批准上市：" + companyId;
                }

                return ok;
            }
        }

        public static bool RejectListing(string companyId, out string error)
        {
            lock (s_Lock)
            {
                bool ok = ListingSystem.Reject(s_State.Regulation, companyId, out error);
                if (ok)
                {
                    s_State.Revision += 1;
                    s_StatusMessage = "已驳回上市申请：" + companyId;
                }

                return ok;
            }
        }

        /// <summary>回填主模组注册结果（成功→已上市，失败→留在待注册队列）。</summary>
        public static void MarkCompanyRegistration(string companyId, bool registered, string error)
        {
            lock (s_Lock)
            {
                if (ListingSystem.MarkRegistration(s_State.Regulation, companyId, registered, error))
                {
                    s_State.Revision += 1;
                    s_StatusMessage = registered
                        ? "上市注册完成：" + companyId
                        : "上市注册失败：" + (error == null ? string.Empty : error);
                }
            }
        }

        /// <summary>
        /// 用主模组行情刷新已上市公司现价。
        ///
        /// **价格真的变了才 bump revision**：界面（<c>ExtensionUISystem</c>）只在 revision
        /// 变化时重建快照。原先这里不 bump ⇒ 即便每拍都回填了新价，面板仍停在旧值，
        /// 「上市审批」底部那列「标的上市至今涨跌幅」看着就是"不实时"（玩家 2026-11-04 报障）。
        /// </summary>
        public static void UpdateListedQuote(string companyId, double price, bool found)
        {
            lock (s_Lock)
            {
                ListedCompany before = ListingSystem.FindListed(s_State.Regulation, companyId);
                double previousPrice = before == null ? double.NaN : before.Price;

                if (!ListingSystem.UpdateQuote(s_State.Regulation, companyId, price, found))
                {
                    return;
                }

                bool changed = double.IsNaN(previousPrice)
                    || Math.Abs(previousPrice - price) > 0.000001d;
                if (changed)
                {
                    s_State.Revision += 1;
                }
            }
        }

        /// <summary>
        /// 契约 §二十四 追加：**上市公司改名**的写入口委托（由游戏层挂上，指向主模组
        /// <c>ExchangeStore.RenameListedCompany</c>）。
        ///
        /// 领域层不能引用 ExchangeBridge（单测只编译 src\Domain），因此沿用
        /// <see cref="TradingSessionToggleHandler"/> 的套路：游戏层挂委托，
        /// 领域层只负责「拿到主模组的裁决 + 同步面板记录 + 自增 revision」。
        /// **名字的唯一事实来源仍是主模组**（长度 / 控制字符 / 重名校验与存档都在它那边）。
        /// </summary>
        public delegate bool ListedCompanyRenameCallback(string companyId, string newName, out string error);

        /// <summary>改名写入口（游戏层在启动时挂上）。为 null 表示主模组未连接。</summary>
        public static ListedCompanyRenameCallback ListedCompanyRenameHandler;

        /// <summary>
        /// 面板「改名」→ 主模组改名 → 成功后同步本面板已上市清单里的名字。
        ///
        /// 返回 false 时 <paramref name="error"/> 是**可以直接显示在行内**的短原因
        /// （界面不再弹 alert，见 ListingTab 的行内错误槽）。
        /// </summary>
        public static bool RenameListedCompany(string companyId, string newName, out string error)
        {
            error = string.Empty;

            string trimmed = newName == null ? string.Empty : newName.Trim();

            ListedCompanyRenameCallback handler = ListedCompanyRenameHandler;
            if (handler == null)
            {
                error = "主模组未连接：无法改名";
                return false;
            }

            if (string.IsNullOrEmpty(companyId))
            {
                error = "缺少公司 id";
                return false;
            }

            bool renamed;
            try
            {
                renamed = handler(companyId, trimmed, out error);
            }
            catch (Exception exception)
            {
                error = "改名调用失败：" + exception.Message;
                renamed = false;
            }

            if (!renamed)
            {
                if (string.IsNullOrEmpty(error))
                {
                    error = "主模组拒绝了改名";
                }

                return false;
            }

            lock (s_Lock)
            {
                ListingSystem.RenameListed(s_State.Regulation, companyId, trimmed);
                s_State.Revision += 1;
            }

            ModDiagnostics.Info("上市公司改名：" + companyId + " → " + trimmed);
            return true;
        }

        /// <summary>记录异常交易警示。</summary>
        public static void RecordAlert(int count)
        {
            lock (s_Lock)
            {
                RegulationEngine.RecordAlert(s_State.Regulation, count);
                s_State.Revision += 1;
            }
        }

        /// <summary>
        /// 契约 §八：由游戏层上报主模组的交易时段状态（每 tick 一次，界面据此显示状态与下一次开盘）。
        /// 未连接主模组时 status=0（不限时段）⇒ 界面显示"未连接/不限时段"，不会误报休市。
        /// </summary>
        public static void ReportTradingSession(
            int status, string label, string nextOpen,
            bool enabled, bool closeOnWeekends, bool toggleAvailable)
        {
            lock (s_Lock)
            {
                s_TradingSessionState = status;
                s_TradingSessionLabel = string.IsNullOrEmpty(label) ? string.Empty : label;
                s_TradingSessionNextOpen = string.IsNullOrEmpty(nextOpen) ? string.Empty : nextOpen;
                s_TradingSessionEnabled = enabled;
                s_CloseOnWeekends = closeOnWeekends;
                s_TradingSessionToggleAvailable = toggleAvailable;
            }
        }

        /// <summary>
        /// 契约 §八 v1.1：「一键切换交易时段」的**写入口委托**。
        ///
        /// 领域层不能引用 ExchangeBridge（单测只编译 src\Domain），
        /// 所以由游戏层挂上委托 —— 与主模组 TradingSessionToggleHandler 同一套路。
        /// **唯一事实来源仍是主模主模组的设置**，这里只做转发。
        /// </summary>
        public static Func<bool, bool> TradingSessionToggleHandler;

        /// <summary>
        /// 面板按钮：切换「规定时段 ↔ 不限时段」。
        /// 返回 true 表示主模组确认写入（已持久化）；false 表示桥接不可用或主模组版本过旧，
        /// 界面据此**隐藏按钮**并不显示任何错误态。
        /// </summary>
        public static bool SetTradingHoursEnabled(bool enabled)
        {
            Func<bool, bool> handler = TradingSessionToggleHandler;
            if (handler == null)
            {
                s_StatusMessage = "未连接主模组：无法切换交易时段";
                s_State.Revision += 1;
                return false;
            }

            bool applied;
            try
            {
                applied = handler(enabled);
            }
            catch (Exception)
            {
                applied = false;
            }

            s_StatusMessage = applied
                ? (enabled ? "交易时段限制已开启（按规则）" : "交易时段限制已关闭（不限时段）")
                : "切换交易时段失败：主模组未响应（设置与界面均未改变）";
            s_State.Revision += 1;
            return applied;
        }

        /// <summary>交易时段状态（契约 §八）。</summary>
        private static int s_TradingSessionState;

        /// <summary>交易时段状态文案（契约 §八）。</summary>
        private static string s_TradingSessionLabel = string.Empty;

        /// <summary>下一次开盘时间（契约 §八）。</summary>
        private static string s_TradingSessionNextOpen = string.Empty;

        /// <summary>契约 §八 v1.1：时段限制开关当前态。</summary>
        private static bool s_TradingSessionEnabled = true;

        /// <summary>契约 §八 v1.1：「周末休市」开关当前态。</summary>
        private static bool s_CloseOnWeekends = true;

        /// <summary>契约 §八 v1.1：桥接是否支持一键切换（不支持则界面隐藏按钮）。</summary>
        private static bool s_TradingSessionToggleAvailable;

        /// <summary>采样资金流并更新通胀度量。</summary>
        public static void UpdateInflation(
            double realizedPnl,
            double taxBonus,
            double serviceFees,
            double collectedTotal,
            double baseMonthlyIncome,
            bool bridgeReady)
        {
            lock (s_Lock)
            {
                RegulationEngine.UpdateInflation(
                    s_State.Regulation,
                    realizedPnl,
                    taxBonus,
                    serviceFees,
                    collectedTotal,
                    baseMonthlyIncome,
                    bridgeReady);
            }
        }

        /// <summary>
        /// 监管 tick：熔断判定、政策到期回滚、政策带来的持续回笼。
        /// </summary>
        public static void ApplyRegulationTick(int dayIndex, bool dayAdvanced, double indexChangePercent)
        {
            lock (s_Lock)
            {
                string expired;
                bool changed = RegulationEngine.Tick(
                    s_State.Regulation, dayIndex, dayAdvanced, indexChangePercent, out expired);

                if (!string.IsNullOrEmpty(expired))
                {
                    s_StatusMessage = "政策已到期：" + expired;
                }

                if (changed || !string.IsNullOrEmpty(expired))
                {
                    s_State.Revision += 1;
                }
            }
        }

        /// <summary>取当前监管全量视图（供游戏层全量下发到主模组）。</summary>
        public static RegulationView ResolveRegulation()
        {
            lock (s_Lock)
            {
                return RegulationEngine.Resolve(s_State.Regulation);
            }
        }

        // =====================================================================
        // 金融法规与投机倒把执法（FINANCIAL_LAW-CONTRACT）
        //
        // 分工：界面触发器只改**参数与名单意图**（这里），
        // 真正的市民扫描 / 关监狱 / 没收由游戏层在模拟线程执行（SpeculationEnforcer），
        // 因为结构性改动（AddComponentData / 组件数据写入）必须留在模拟线程。
        // =====================================================================

        /// <summary>
        /// 待处理的释放请求（界面线程入队，模拟线程消费）。
        ///
        /// 为什么不直接在触发器里移除 <c>Criminal</c> 组件：那是结构性改动，
        /// 必须发生在模拟线程并遵守 ECS 的同步点规则，否则会与正在运行的 Job 冲突。
        /// </summary>
        private static readonly List<string> s_PendingReleases = new List<string>();

        // =====================================================================
        //  「点击定位上市公司」请求队列（T-20261104-364，玩家 2026-11-04 需求）
        // =====================================================================

        /// <summary>
        /// 待处理的定位请求（界面线程入队，模拟线程消费）——与 <see cref="s_PendingReleases"/>
        /// 同一线程口径：cohtml 触发器回调运行在 UI 线程，**绝不能**碰 EntityManager。
        /// 队列长度 1：定位是幂等导航，连点只保留最后一次。
        /// </summary>
        private static string s_PendingLocate;

        /// <summary>UI 线程入口：请求定位一家上市公司（companyId 原样透传，校验在游戏层做）。</summary>
        public static void RequestLocate(string companyId)
        {
            if (string.IsNullOrEmpty(companyId))
            {
                return;
            }

            lock (s_Lock)
            {
                s_PendingLocate = companyId;
            }
        }

        /// <summary>游戏层取走（并清空）待定位请求；没有请求返回 null。</summary>
        public static string TakeLocateRequest()
        {
            lock (s_Lock)
            {
                string request = s_PendingLocate;
                s_PendingLocate = null;
                return request;
            }
        }

        /// <summary>取出（并移除）法规状态；调用方必须已持有 <see cref="s_Lock"/>。</summary>
        private static FinancialLawState EnsureLaw()
        {
            if (s_State.Regulation == null)
            {
                s_State.Regulation = new RegulationState();
            }

            if (s_State.Regulation.Law == null)
            {
                s_State.Regulation.Law = new FinancialLawState();
            }

            s_State.Regulation.Law.EnsureInitialized();
            return s_State.Regulation.Law;
        }

        /// <summary>当前是否应当执法：扩展启用 **且** 法规总开关开 **且** 至少一条条文启用。</summary>
        public static bool IsLawEnforcementActive()
        {
            lock (s_Lock)
            {
                if (!s_Enabled)
                {
                    return false;
                }

                FinancialLawState law = EnsureLaw();
                return FinancialLawRules.CanEnforce(law);
            }
        }

        // =====================================================================
        // 契约 §7：因债务违约死亡（聚合侧 + 归因侧）
        // =====================================================================

        /// <summary>聚合侧快照（主模组爆仓统计）。**全市场聚合量，非逐市民。**</summary>
        private static LiquidationAggregate s_Liquidation;

        /// <summary>
        /// 「债务违约死亡」的四项设置（由**游戏层**从 <c>Setting</c> 推进来）。
        ///
        /// 为什么不让领域层直接读设置：领域层是**纯 C#**，不引用 <c>src\Settings</c>
        /// （单测只编译 <c>src\Domain</c>）。与既有的"收监开关"同一套路：
        /// 设置由游戏层读，推进领域层。
        /// </summary>
        private static DebtDeathSettingsSnapshot s_DebtDeathSettings = new DebtDeathSettingsSnapshot();

        /// <summary>由游戏层推送「债务违约死亡」的设置（每 tick 推一次，界面即时反映）。</summary>
        public static void ReportDebtDeathSettings(
            bool enabled, double thresholdPercent, int dailyLimit, double minLoss)
        {
            lock (s_Lock)
            {
                DebtDeathSettingsSnapshot settings = new DebtDeathSettingsSnapshot();
                settings.Enabled = enabled;
                settings.ThresholdPercent = DebtDeathRules.NormalizeThreshold(thresholdPercent);
                settings.DailyLimit = DebtDeathRules.NormalizeDailyLimit(dailyLimit);
                settings.MinLoss = DebtDeathRules.NormalizeMinLoss(minLoss);
                s_DebtDeathSettings = settings;
            }
        }

        /// <summary>当前的总开关（**未推送时按关闭处理**）。</summary>
        public static bool IsDebtDeathEnabled()
        {
            lock (s_Lock)
            {
                return s_DebtDeathSettings != null && s_DebtDeathSettings.Enabled;
            }
        }

        /// <summary>当前的四项设置（未推送时给安全的默认值：关闭）。</summary>
        public static DebtDeathSettingsSnapshot ResolveDebtDeathSettings()
        {
            lock (s_Lock)
            {
                return s_DebtDeathSettings == null
                    ? new DebtDeathSettingsSnapshot()
                    : s_DebtDeathSettings.Clone();
            }
        }

        /// <summary>
        /// 由游戏层上报聚合侧（主模组爆仓统计）的读取结果。
        /// **读不到就上报 ready=false** ⇒ 整条执法链不触发（杜绝无数据源的假触发）。
        /// </summary>
        public static void ReportLiquidationAggregate(bool ready, int count, double loss, int lastDay)
        {
            lock (s_Lock)
            {
                LiquidationAggregate aggregate = new LiquidationAggregate();
                aggregate.Ready = ready;
                aggregate.Count = count < 0 ? 0 : count;
                aggregate.Loss = loss < 0d || double.IsNaN(loss) ? 0d : loss;
                aggregate.LastDay = lastDay;
                s_Liquidation = aggregate;
            }
        }

        /// <summary>聚合侧快照（只读副本）。</summary>
        public static LiquidationAggregate SnapshotLiquidation()
        {
            lock (s_Lock)
            {
                return s_Liquidation;
            }
        }

        /// <summary>主模组爆仓统计的聚合快照（契约 §1 v1.2 的三个访问器）。</summary>
        [Serializable]
        public struct LiquidationAggregate
        {
            /// <summary>是否成功读到（false ⇒ 不触发）。</summary>
            public bool Ready;

            /// <summary>累计爆仓次数。</summary>
            public int Count;

            /// <summary>累计爆仓亏损。</summary>
            public double Loss;

            /// <summary>最近一次爆仓的游戏日（-1 = 从未）。</summary>
            public int LastDay;
        }

        /// <summary>读法规状态（已加锁的防御性副本，调用方不得长期持有）。</summary>
        public static FinancialLawState SnapshotLaw()
        {
            lock (s_Lock)
            {
                return EnsureLaw().Clone();
            }
        }

        /// <summary>法规总开关（触发器 setLawEnabled）。</summary>
        public static void SetLawEnabled(bool enabled)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.Enabled = enabled;
                s_State.Revision += 1;
                s_StatusMessage = enabled ? "金融法规已启用" : "金融法规已停用";
            }
        }

        /// <summary>嫌疑阈值（触发器 setSuspicionThreshold，0..100）。</summary>
        public static void SetSuspicionThreshold(double value)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.SuspicionThreshold = FinancialLawRules.NormalizeThreshold(value);
                s_State.Revision += 1;
                s_StatusMessage = "投机嫌疑阈值调整为 " + law.SuspicionThreshold.ToString("0.##");
            }
        }

        /// <summary>基准刑期（触发器 setJailDays，1..360 游戏日）。</summary>
        public static void SetJailDays(int value)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.JailDays = FinancialLawRules.NormalizeJailDays(value);
                s_State.Revision += 1;
                s_StatusMessage = "基准刑期调整为 " + law.JailDays.ToString() + " 游戏日";
            }
        }

        /// <summary>没收比例（触发器 setConfiscationPercent，0..100 %）。</summary>
        public static void SetConfiscationPercent(double value)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.ConfiscationPercent = FinancialLawRules.NormalizeConfiscationPercent(value);
                s_State.Revision += 1;
                s_StatusMessage = "没收比例调整为 " + law.ConfiscationPercent.ToString("0.##") + "%";
            }
        }

        /// <summary>启用/停用某条法规（触发器 toggleArticle）。返回是否发生了变化。</summary>
        public static bool ToggleArticle(string articleId)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                bool changed = FinancialLawRules.ToggleArticle(law, articleId);
                if (changed)
                {
                    s_State.Revision += 1;
                    FinancialLawArticle article = FinancialLawCatalog.Find(articleId);
                    bool enabled = FinancialLawRules.IsArticleEnabled(law, articleId);
                    s_StatusMessage = (article == null ? articleId : article.NameZh)
                        + (enabled ? " 已启用" : " 已停用");
                }

                return changed;
            }
        }

        /// <summary>发起专项打击：游戏层会在下一个 tick 立即执行一次执法。</summary>
        public static void RequestCrackdown()
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.CrackdownActive = true;
                s_State.Revision += 1;
                s_StatusMessage = "已发起专项打击：下一次执法立即执行";
            }
        }

        /// <summary>游戏层消费专项打击请求（返回是否确实处于专项打击中）。</summary>
        public static bool ConsumeCrackdown()
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                if (!law.CrackdownActive)
                {
                    return false;
                }

                law.CrackdownActive = false;
                s_State.Revision += 1;
                return true;
            }
        }

        /// <summary>是否挂了专项打击请求（廉价读，游戏层每个 tick 都要问一次）。</summary>
        public static bool IsCrackdownRequested()
        {
            lock (s_Lock)
            {
                RegulationState regulation = s_State.Regulation;
                if (regulation == null || regulation.Law == null)
                {
                    return false;
                }

                return regulation.Law.CrackdownActive;
            }
        }

        /// <summary>
        /// 界面请求释放/赦免（触发器 releaseConvict）。
        /// 只入队：真正的「移除 Criminal 组件 + 标记 released」由模拟线程统一执行。
        /// </summary>
        public static bool RequestConvictRelease(string citizenId)
        {
            if (string.IsNullOrEmpty(citizenId))
            {
                return false;
            }

            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                if (FinancialLawRules.FindConviction(law, citizenId) == null)
                {
                    s_StatusMessage = "找不到该市民的判决记录：" + citizenId;
                    s_State.Revision += 1;
                    return false;
                }

                if (!s_PendingReleases.Contains(citizenId))
                {
                    s_PendingReleases.Add(citizenId);
                }

                s_State.Revision += 1;
                s_StatusMessage = "已提交赦免：" + citizenId + "（下一次执法结算时生效）";
                return true;
            }
        }

        /// <summary>游戏层取出待释放请求（最多 max 个，取走即出队）。</summary>
        public static List<string> TakePendingReleases(int max)
        {
            List<string> taken = new List<string>();
            lock (s_Lock)
            {
                if (max <= 0)
                {
                    return taken;
                }

                while (s_PendingReleases.Count > 0 && taken.Count < max)
                {
                    taken.Add(s_PendingReleases[0]);
                    s_PendingReleases.RemoveAt(0);
                }
            }

            return taken;
        }

        /// <summary>是否还有待处理的释放请求（供运行时系统决定要不要跑释放流程）。</summary>
        public static bool HasPendingReleases()
        {
            lock (s_Lock)
            {
                return s_PendingReleases.Count > 0;
            }
        }

        /// <summary>
        /// 把释放请求放回队列。游戏层某一轮没能真的移除 <c>Criminal</c> 组件时重试，
        /// 不会写提示、也不会推高 Revision（避免刷屏）。
        /// </summary>
        public static void RequeueRelease(string citizenId)
        {
            if (string.IsNullOrEmpty(citizenId))
            {
                return;
            }

            lock (s_Lock)
            {
                if (!s_PendingReleases.Contains(citizenId))
                {
                    s_PendingReleases.Add(citizenId);
                }
            }
        }

        /// <summary>
        /// 标记某市民已释放（游戏层**真的移除 Criminal 组件之后**才调用；
        /// 实体已不存在时也调用，即"只标记录"）。
        /// </summary>
        public static bool MarkConvictReleased(string citizenId)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                bool changed = FinancialLawRules.MarkReleased(law, citizenId);
                if (changed)
                {
                    s_State.Revision += 1;
                    s_StatusMessage = "已释放：" + citizenId;
                }

                return changed;
            }
        }

        /// <summary>
        /// **小窗口模式**（契约 §十六 v2.1）：只影响监管面板的外框尺寸（1600×1000），
        /// 不改任何数据与字号。状态进存档 ⇒ 重进保持。
        /// </summary>
        public static bool PanelCompactMode
        {
            get
            {
                lock (s_Lock)
                {
                    return s_State.PanelCompactMode;
                }
            }
        }

        /// <summary>切换小窗口模式（立即生效 + 落盘）。返回切换后的状态。</summary>
        public static bool SetPanelCompactMode(bool compact)
        {
            lock (s_Lock)
            {
                if (s_State.PanelCompactMode == compact)
                {
                    return compact;
                }

                s_State.PanelCompactMode = compact;
                s_State.Revision += 1;
                s_StatusMessage = compact ? "监管面板：小窗口模式" : "监管面板：全屏模式";
                return compact;
            }
        }
        /// <summary>清空公示名单记录（触发器 clearConvictions）。不影响在押状态与已没收金额。</summary>
        public static void ClearConvictions()
        {            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                FinancialLawRules.ClearConvictions(law);
                s_State.Revision += 1;
                s_StatusMessage = "公示名单已清空（在押状态与已没收金额不受影响）";
            }
        }

        /// <summary>
        /// 应用一套法规参数预设（触发器 applyLawPreset：`loose` / `neutral` / `strict`）。
        ///
        /// 只改**阈值 / 基准刑期 / 没收比例**，不动总开关与条文开关；未知 id 返回 false。
        /// </summary>
        public static bool ApplyLawPreset(string presetId)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                LawPreset preset = LawPresetCatalog.Find(presetId);
                if (preset == null)
                {
                    s_StatusMessage = "未知的法规方案：" + presetId;
                    s_State.Revision += 1;
                    return false;
                }

                bool changed = LawPresetCatalog.Apply(law, presetId);
                s_State.Revision += 1;
                s_StatusMessage = "已应用法规方案：" + preset.NameZh
                    + "（阈值 " + law.SuspicionThreshold.ToString("0.##")
                    + " / 刑期 " + law.JailDays + " 日 / 没收 "
                    + law.ConfiscationPercent.ToString("0.##") + "%）";
                return changed;
            }
        }

        // =====================================================================
        // 「一键审批」：分批批准所有达标公司（界面显示进度）
        // =====================================================================

        /// <summary>
        /// 请求「一键审批」（触发器 approveAllEligible）。
        /// 只置位标志并清零计数，真正的批准由**模拟线程**分批执行（避免界面卡死）。
        /// </summary>
        public static void RequestBulkApprove()
        {
            lock (s_Lock)
            {
                RegulationState state = s_State.Regulation;
                if (state == null)
                {
                    return;
                }

                state.BulkActive = true;
                state.LastBulkApproved = 0;
                state.LastBulkSkipped = 0;
                s_State.Revision += 1;
                s_StatusMessage = "一键审批已开始：正在分批批准达标公司…";
            }
        }

        /// <summary>「一键审批」是否还在进行（游戏层据此决定要不要继续分批）。</summary>
        public static bool IsBulkApproveActive()
        {
            lock (s_Lock)
            {
                RegulationState state = s_State.Regulation;
                return state != null && state.BulkActive;
            }
        }

        /// <summary>
        /// 分批执行「一键审批」：单次最多批准 <paramref name="maxBatch"/> 家。
        /// 返回本次是否**还有**未处理的达标公司（false 表示这一轮已经批完）。
        /// </summary>
        public static bool StepBulkApprove(int dayIndex, int maxBatch, out int approved, out int skipped)
        {
            approved = 0;
            skipped = 0;

            lock (s_Lock)
            {
                RegulationState state = s_State.Regulation;
                if (state == null || !state.BulkActive)
                {
                    return false;
                }

                int batch = maxBatch <= 0 ? 25 : maxBatch;
                ListingSystem.ApproveEligible(state, dayIndex, batch, out approved, out skipped);

                state.LastBulkApproved += approved;
                state.LastBulkSkipped += skipped;
                s_State.Revision += 1;

                // 本批一个都没批成（剩下的都是跳过项）→ 收尾。
                bool more = approved >= batch;
                if (!more)
                {
                    state.BulkActive = false;
                    s_StatusMessage = "一键审批完成：批准 " + state.LastBulkApproved
                        + " 家 / 跳过 " + state.LastBulkSkipped + " 家";
                }

                return more;
            }
        }

        /// <summary>把「一键审批」标记为完成（注册队列也清空时由游戏层调用）。</summary>
        public static void FinishBulkApprove()
        {
            lock (s_Lock)
            {
                RegulationState state = s_State.Regulation;
                if (state == null || !state.BulkActive)
                {
                    return;
                }

                state.BulkActive = false;
                s_State.Revision += 1;
                s_StatusMessage = "一键审批完成：批准 " + state.LastBulkApproved
                    + " 家 / 跳过 " + state.LastBulkSkipped + " 家";
            }
        }

        /// <summary>
        /// 用真名刷新一条已有的判决记录（**老存档里错误姓名的自愈**）。        ///
        /// 早期版本的具名占位符按出现顺序拼接，会把 `{LAST_NAME}·{FIRST_NAME}`
        /// 拼成 `FIRST_NAME·阿尔伯特` 并**存进存档**；修好解析器不会自动改写旧记录，
        /// 因此每天在押对账时用真名覆盖一次。返回是否发生了变化。
        /// </summary>
        public static bool RefreshConvictName(string citizenId, string name)
        {
            if (string.IsNullOrEmpty(citizenId) || string.IsNullOrEmpty(name))
            {
                return false;
            }

            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                bool changed = FinancialLawRules.UpdateConvictionName(law, citizenId, name);
                if (changed)
                {
                    s_State.Revision += 1;
                }

                return changed;
            }
        }

        /// <summary>
        /// 记录一次判决（由游戏层在**真的关监狱并扣款之后**调用）。
        /// 返回 false 表示该市民已有一条未释放的判决而被拒绝。
        /// </summary>
        public static bool RecordConviction(            string citizenId,
            string name,
            string articleId,
            string articleName,
            double suspicion,
            int jailDays,
            int confiscated,
            int householdResources,
            int dayIndex)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();

                ConvictionRecord record = new ConvictionRecord();
                record.CitizenId = citizenId;
                record.Name = name;
                record.ArticleId = articleId;
                record.ArticleName = articleName;
                record.Suspicion = suspicion;
                record.JailDays = jailDays;
                record.Confiscated = confiscated < 0 ? 0 : confiscated;
                record.HouseholdResources = householdResources;
                record.DayIndex = dayIndex;
                record.SentenceEndDay = FinancialLawRules.SentenceEndDayFor(dayIndex, jailDays);
                record.Released = false;

                bool added = FinancialLawRules.AddConviction(law, record);
                if (added)
                {
                    // 罚没同时计入通胀口径的「回笼」（REGULATION-CONTRACT §5：
                    // drained = 印花税 + 罚没 + 平准基金回吐）。
                    // 只有真的没收成功（record.Confiscated > 0）才累加；
                    // 沙盒无限资金模式下市民照样被扣款，因此同样累加。
                    if (record.Confiscated > 0)
                    {
                        law.LawDrain += record.Confiscated;
                    }

                    s_State.Revision += 1;
                    s_StatusMessage = "判决：" + name + " · " + articleName
                        + " · 刑期 " + jailDays + " 日 · 没收 " + MoneyFormat.Format(record.Confiscated);
                }

                return added;
            }
        }

        // =====================================================================
        // 「因债务违约死亡」（契约 §7）
        // =====================================================================

        /// <summary>取「债务违约死亡」的持久状态副本（游戏层读幂等键与当天计数）。</summary>
        public static DebtDeathState SnapshotDebtDeath()
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.EnsureInitialized();
                return law.DebtDeath;
            }
        }

        /// <summary>把当天计数按游戏日滚动（跨天清零；在每次执法前调用）。</summary>
        public static void RollDebtDeathDay(int dayIndex)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.EnsureInitialized();
                law.DebtDeath.RollDay(dayIndex);
            }
        }

        /// <summary>该市民是否已经被"债务违约"处理过（**幂等**：同一市民只死一次）。</summary>
        public static bool HasDebtDeathProcessed(string citizenId)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.EnsureInitialized();
                return law.DebtDeath.HasProcessed(citizenId);
            }
        }

        /// <summary>
        /// 记录一名**因债务违约死亡**的市民（由游戏层在**写死亡组件成功之后**调用）。
        ///
        /// 复用公示名单的既有结构：<c>Cause = "债务违约"</c>、<c>Deceased = true</c>、
        /// <c>JailDays = 0</c>、<c>Released = true</c>（没有可释放的对象，界面不显示释放按钮），
        /// **不进 <c>ActiveSentences</c>**（他不是囚犯）。
        /// 返回 false 表示重复调用（幂等键已存在）。
        /// </summary>
        public static bool RecordDebtDeath(
            string citizenId,
            string name,
            double debtAmount,
            double householdResources,
            double suspicion,
            int dayIndex)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();
                law.EnsureInitialized();

                if (law.DebtDeath.HasProcessed(citizenId))
                {
                    return false;
                }

                ConvictionRecord record = new ConvictionRecord();
                record.CitizenId = citizenId;
                record.Name = name;
                record.ArticleId = string.Empty;
                record.ArticleName = DebtDeathRules.kCause;
                record.Cause = DebtDeathRules.kCause;
                record.Suspicion = suspicion;
                record.JailDays = 0;
                record.Confiscated = 0;
                record.HouseholdResources = (int)Math.Round(householdResources);
                record.DayIndex = dayIndex;
                record.SentenceEndDay = dayIndex;
                record.Released = true;
                record.Deceased = true;
                record.DebtAmount = debtAmount < 0d ? 0d : debtAmount;

                bool added = FinancialLawRules.AddConviction(law, record);
                law.DebtDeath.MarkProcessed(citizenId, record.DebtAmount);

                if (added)
                {
                    s_State.Revision += 1;
                    s_StatusMessage = "债务违约死亡：" + name
                        + " · 债务 " + MoneyFormat.Format(record.DebtAmount)
                        + " · 财产 " + MoneyFormat.Format(record.HouseholdResources);
                }

                return added;
            }
        }

        /// <summary>
        /// 上报一次执法扫描结果（游戏层每个游戏日或专项打击后调用）。
        /// 负责重置"本日已审查"计数、推进扫描游标并刷新上次执法游戏日。
        /// </summary>
        public static void ReportLawSweep(int dayIndex, int scanned, int nextCursor)
        {
            lock (s_Lock)
            {
                FinancialLawState law = EnsureLaw();

                if (law.LastSweepDay != dayIndex)
                {
                    law.ScannedToday = 0;
                }

                law.ScannedToday += scanned < 0 ? 0 : scanned;
                law.ScanCursor = nextCursor < 0 ? 0 : nextCursor;
                law.LastSweepDay = dayIndex;
                law.SweepCount += 1;
                s_State.Revision += 1;
            }
        }

        public static ExtensionSnapshot BuildSnapshot()
        {
            lock (s_Lock)
            {
                ExtensionSnapshot snapshot = new ExtensionSnapshot();
                snapshot.Revision = s_State.Revision;
                snapshot.CityName = s_State.CityName;
                snapshot.PanelCompact = s_State.PanelCompactMode;
                snapshot.Value = s_State.Value;
                snapshot.LastDelta = s_State.LastDelta;
                snapshot.SampleCount = s_State.SampleCount;
                snapshot.Enabled = s_Enabled;
                snapshot.BridgeReady = s_BridgeReady;
                snapshot.SourceIndexValue = s_SourceIndexValue;
                snapshot.SourceIndexChangePercent = s_SourceIndexChangePercent;
                snapshot.StatusMessage = s_StatusMessage;

                // 把契约 §2 的监管字段一并塞进**同一个** snapshot 绑定
                // （绑定名仍为 ExchangeExtension/snapshot），界面只订阅一次。
                FillRegulation(snapshot);
                return snapshot;
            }
        }

        /// <summary>导出可落盘的状态（交给 Newtonsoft 序列化）。</summary>
        public static ExtensionState ExportState()
        {
            lock (s_Lock)
            {
                ExtensionState copy = s_State.Clone();
                copy.Revision = s_State.Revision;
                return copy;
            }
        }

        /// <summary>从存档恢复状态。</summary>
        public static void ImportState(ExtensionState state)
        {
            if (state == null)
            {
                return;
            }

            lock (s_Lock)
            {
                s_State = state.Clone();
                if (s_State.Regulation == null)
                {
                    s_State.Regulation = new RegulationState();
                }

                s_State.Regulation.EnsureInitialized();
                s_State.Revision += 1;
                s_StatusMessage = "Saved state loaded";
                ModDiagnostics.Reset();
            }
        }
    }
}
