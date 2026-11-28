using ExchangeExtension.Domain;
using System;
using System.Collections;
using System.Reflection;

namespace ExchangeExtension
{
    /// <summary>
    /// 与主模组 FinanceExchange 的**反射桥接**（契约 §1 + §6）。
    ///
    /// 为什么不用直接引用：两个模组要能**独立安装、独立更新、任意加载顺序**。
    /// 直接引用主模组程序集会在主模组缺失时抛 TypeLoadException 让子项目整块失效；
    /// 反射桥接在缺失时只是安全降级（界面显示"未连接"）。
    ///
    /// 约定：桥接目标只读主模组的 **public static 成员与 public 字段**，
    /// 因此主模组重构内部实现不会破坏这里，但**不要随意改动这些公开成员的名字**。
    ///
    /// 所有调用都捕获异常并返回失败，**绝不把异常抛进游戏循环**。
    /// </summary>
    internal static class ExchangeBridge
    {
        private const string kMainAssembly = "FinanceExchange";
        private const string kStoreType = "FinanceExchange.Domain.ExchangeStore";
        private const string kSnapshotType = "FinanceExchange.Domain.ExchangeSnapshot";
        private const string kMarketIndexType = "FinanceExchange.Domain.MarketIndexView";
        private const string kAccountType = "FinanceExchange.Domain.ExchangeAccount";
        private const string kProgressType = "FinanceExchange.Domain.ExchangeProgressView";
        private const string kAssetQuoteType = "FinanceExchange.Domain.AssetQuote";
        private const string kRiskActionRecordType = "FinanceExchange.Domain.RiskActionRecord";

        // 股价异动监管（AbnormalMoveRules）的**只读**视图类型（主模组已实现的公开类型）。
        private const string kAbnormalPanelType = "FinanceExchange.Domain.AbnormalMovePanelView";
        private const string kAbnormalRowType = "FinanceExchange.Domain.AbnormalMoveRowView";

        // ===== 类型与方法解析结果 =====

        private static bool s_Resolved;

        /// <summary>解析失败/半解析的 WARN 是否已经打过（避免每 tick 刷屏，但**绝不静默**）。</summary>
        private static bool s_ResolveFailureLogged;

        private static MethodInfo s_BuildSnapshot;

        private static MethodInfo s_SuspendAsset;
        private static MethodInfo s_ResumeAsset;
        private static MethodInfo s_SetMarketHalted;
        private static MethodInfo s_IsMarketHaltedGetter;
        private static FieldInfo s_IsMarketHaltedField;
        private static MethodInfo s_SetPriceLimitPercent;
        private static MethodInfo s_SetRegulatorStampDutyPercent;
        private static MethodInfo s_SetRegulatorLeverageCap;
        private static MethodInfo s_RegisterListedCompany;

        // 契约 §二十四 追加：玩家自设上市公司名称（子项目面板的「改名」按钮用它）。
        private static MethodInfo s_RenameListedCompany;

        // 玩法第一批 ③：玩家「提议回购 / 提议增发」（面板已上市清单每行的两个按钮）。
        // 目标方法签名 bool RequestCapitalAction(string assetId, int kind, out string status)。
        private static MethodInfo s_RequestCapitalAction;

        /// <summary>
        /// 主模组 <c>AssetQuote.ListedCompanyId</c>：本地标的的**公司 id**（非本地标的为空串）。
        /// 用来把面板里的 companyId 换成主模组的 assetId（两者**不是**同一个 id，
        /// 本地标的的 assetId 形如 <c>LC_COMP000123</c>）——
        /// 拿 companyId 直接当 assetId 查永远查不到。
        /// 旧版主模组没有这一栏 ⇒ null ⇒ 回落到 <c>"LC_" + companyId</c> 约定。
        /// </summary>
        private static FieldInfo s_QuoteListedCompanyIdField;

        // 契约 §八 v1.1：主模组的「一键切换交易时段」写入口（子项目监管面板的按钮用它）。
        private static MethodInfo s_SetTradingHoursEnabled;

        private static FieldInfo s_MarketIndexField;
        private static FieldInfo s_IndexValueField;
        private static FieldInfo s_IndexChangePercentField;

        private static FieldInfo s_AccountField;
        private static FieldInfo s_RealizedPnlField;

        private static FieldInfo s_ExchangeField;
        private static FieldInfo s_TotalTaxBonusField;

        private static FieldInfo s_CitizenServiceFeesField;
        private static FieldInfo s_RegulatorCollectedTotalField;
        private static FieldInfo s_ListedCompanyCountField;
        private static FieldInfo s_TradingSessionStateField;
        private static FieldInfo s_TradingSessionLabelField;
        private static FieldInfo s_TradingSessionNextOpenField;
        private static FieldInfo s_TradingSessionEnabledField;
        private static FieldInfo s_CloseOnWeekendsField;

        // ===== 契约 §1（v1.2 追加）：爆仓统计的三个只读属性 getter =====
        private static MethodInfo s_LiquidationCountGetter;
        private static MethodInfo s_LiquidationLossGetter;
        private static MethodInfo s_LastLiquidationDayGetter;
        private static FieldInfo s_AssetsField;

        private static FieldInfo s_QuoteIdField;
        private static FieldInfo s_QuoteSymbolField;
        private static FieldInfo s_QuotePriceField;
        private static FieldInfo s_QuoteSuspendedField;
        private static FieldInfo s_QuoteIsLocalListingField;

        // ===== 金融法规（FINANCIAL_LAW-CONTRACT §1）的市场侧代理量 =====
        private static FieldInfo s_QuoteVolumeField;
        private static FieldInfo s_QuoteVolatilityField;
        private static FieldInfo s_QuoteCitizenSharePercentField;

        // ===== 风险警示与退市（参照上交所/深交所规则）=====
        // 读：主模组快照 assets[] 的 9 个风险字段（只读镜像）。
        // 写：5 个玩家操作，全部直接调用主模组的公开方法（本子项目不保存任何风险状态）。
        private static MethodInfo s_ImplementSt;
        private static MethodInfo s_ImplementStarSt;
        private static MethodInfo s_ForceDelist;
        private static MethodInfo s_RemoveRiskWarning;
        private static MethodInfo s_ApproveRestructuringListing;
        private static FieldInfo s_QuoteDisplayNameField;
        private static FieldInfo s_QuoteChangePercentField;
        private static FieldInfo s_QuoteRiskStateField;
        private static FieldInfo s_QuoteRiskStateNameField;
        private static FieldInfo s_QuoteRiskPrefixField;
        private static FieldInfo s_QuoteRiskReasonField;
        private static FieldInfo s_QuoteRiskStateSinceDayField;
        private static FieldInfo s_QuoteRiskDelistingDaysRemainingField;
        private static FieldInfo s_QuoteRiskDelistingDayIndexField;
        private static FieldInfo s_QuoteRiskBlocksOpeningField;

        /// <summary>
        /// 主模组 <c>AssetQuote.Delisted</c>（底层"已停止交易"标记）。
        ///
        /// 必须单独反射这一栏：并购退市只置它、**不**改 <c>RiskState</c>（主模组
        /// <c>ExchangeStore.SettleRiskWarning</c> 显式跳过"Delisted 但 RiskState 仍 Normal"的标的）
        /// ⇒ 只读 RiskState 的话，被并购退市的公司会一直显示「正常上市」。
        /// 旧版主模组没有这个字段时它是 null ⇒ ToBool 得 false，行为与改动前一致（安全降级）。
        /// </summary>
        private static FieldInfo s_QuoteDelistedField;

        // ===== 股价异动监管（AbnormalMoveRules，只读镜像）=====
        // 读 1：主模组快照顶层字段 `Abnormal`（AbnormalMovePanelView：Ready / FailureReason / Rows）。
        // 读 2：主模组快照 `assets[]` 每标的**已有的** 5 个预告字段。
        // ⚠️ 两处读的都是主模组**已经公开**的字段 ⇒ 主模组一个键都不用加。
        private static FieldInfo s_AbnormalPanelField;
        private static FieldInfo s_AbnormalPanelReadyField;
        private static FieldInfo s_AbnormalPanelFailureField;
        private static FieldInfo s_AbnormalPanelRowsField;

        private static FieldInfo s_AbnormalRowAssetIdField;
        private static FieldInfo s_AbnormalRowSymbolField;
        private static FieldInfo s_AbnormalRowNameField;
        private static FieldInfo s_AbnormalRowPriceField;
        private static FieldInfo s_AbnormalRowChangePercentField;
        private static FieldInfo s_AbnormalRowDirectionField;
        private static FieldInfo s_AbnormalRowWindowDaysField;
        private static FieldInfo s_AbnormalRowDeviationField;
        private static FieldInfo s_AbnormalRowDetectedDayField;
        private static FieldInfo s_AbnormalRowReleaseDayField;
        private static FieldInfo s_AbnormalRowReleasedField;
        private static FieldInfo s_AbnormalRowSeverityField;
        private static FieldInfo s_AbnormalRowTriggerField;
        private static FieldInfo s_AbnormalRowTurnoverField;
        private static FieldInfo s_AbnormalRowSuspendedField;
        private static FieldInfo s_AbnormalRowTitleField;
        private static FieldInfo s_AbnormalRowBodyField;

        private static FieldInfo s_QuoteAbnormalLevelField;
        private static FieldInfo s_QuotePercentToUpField;
        private static FieldInfo s_QuotePercentToDownField;
        private static FieldInfo s_QuoteAbnormalWindowField;
        private static FieldInfo s_QuoteForecastKindField;
        private static FieldInfo s_QuoteLockedUntilField;

        // ===== 风险执行日志（只读镜像自主模组的 RiskActionLog()）=====
        // 主模组保留最近 200 条；这里只镜像最新的 kMaxActionRows 条、由新到旧。
        private static MethodInfo s_RiskActionLog;
        private static FieldInfo s_ActionDayIndexField;
        private static FieldInfo s_ActionRevisionField;
        private static FieldInfo s_ActionAssetIdField;
        private static FieldInfo s_ActionSymbolField;
        private static FieldInfo s_ActionCodeField;
        private static FieldInfo s_ActionFromStateField;
        private static FieldInfo s_ActionToStateField;
        private static FieldInfo s_ActionReasonField;
        private static FieldInfo s_ActionManualField;

        /// <summary>主模组是否已就绪（程序集已加载且桥接目标齐全）。</summary>
        public static bool IsReady
        {
            get
            {
                Resolve();
                return s_BuildSnapshot != null;
            }
        }

        /// <summary>契约 §1 的 7 个方法里已解析到几个（诊断用）。</summary>
        public static int ReadyMethodCount()
        {
            Resolve();
            int count = 0;
            if (s_SuspendAsset != null) { count += 1; }
            if (s_ResumeAsset != null) { count += 1; }
            if (s_SetMarketHalted != null) { count += 1; }
            if (s_SetPriceLimitPercent != null) { count += 1; }
            if (s_SetRegulatorStampDutyPercent != null) { count += 1; }
            if (s_SetRegulatorLeverageCap != null) { count += 1; }
            if (s_RegisterListedCompany != null) { count += 1; }
            if (s_RenameListedCompany != null) { count += 1; }
            if (s_RequestCapitalAction != null) { count += 1; }
            return count;
        }

        /// <summary>
        /// 读取主模组的大盘指数。主模组未加载或读取失败时返回 false，
        /// 调用方应据此显示"未连接"而不是把 0 当成真实数据。
        /// </summary>
        public static bool TryReadMarketIndex(out double value, out double changePercent)
        {
            value = 0d;
            changePercent = 0d;

            object snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            try
            {
                object index = Get(s_MarketIndexField, snapshot);
                if (index == null)
                {
                    return false;
                }

                value = ToDouble(Get(s_IndexValueField, index));
                changePercent = ToDouble(Get(s_IndexChangePercentField, index));
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: market index read failed: " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 契约 §6：一次性读取通胀所需的全部量。
        /// 三个流入来源逐字对应主模组字段。
        /// </summary>
        public static bool TryReadRegulatorData(out RegulatorData data)
        {
            data = new RegulatorData();

            object snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            try
            {
                object account = Get(s_AccountField, snapshot);
                if (account != null)
                {
                    // 行情盈亏累计（流入①）——**累计已实现盈亏，可能为负**。
                    data.RealizedPnl = ToDouble(Get(s_RealizedPnlField, account));
                }

                object exchange = Get(s_ExchangeField, snapshot);
                if (exchange != null)
                {
                    // 税率加成累计（流入②）。
                    data.TaxBonus = ToDouble(Get(s_TotalTaxBonusField, exchange));
                }

                // 市民服务费累计（流入③，顶层 double）。
                data.ServiceFees = ToDouble(Get(s_CitizenServiceFeesField, snapshot));

                // 监管税收累计（回笼）。
                data.CollectedTotal = ToDouble(Get(s_RegulatorCollectedTotalField, snapshot));

                // 已上市本地公司数（契约 §1 的属性）。
                data.ListedCompanyCount = (int)ToDouble(Get(s_ListedCompanyCountField, snapshot));

                // 契约 §八：交易时段状态（主模组快照字段；读不到时安全降级为空串/0）。
                data.TradingSessionState = (int)ToDouble(Get(s_TradingSessionStateField, snapshot));
                data.TradingSessionLabel = Get(s_TradingSessionLabelField, snapshot) as string;
                data.TradingSessionNextOpen = Get(s_TradingSessionNextOpenField, snapshot) as string;
                data.TradingSessionEnabled = ToBool(Get(s_TradingSessionEnabledField, snapshot));
                data.CloseOnWeekends = ToBool(Get(s_CloseOnWeekendsField, snapshot));

                data.Ready = true;
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: regulator data read failed: " + exception.Message);
                data = new RegulatorData();
                return false;
            }
        }

        /// <summary>取某个 public static 只读属性的 getter（取不到返回 null）。</summary>
        private static MethodInfo GetStaticGetter(Type type, string memberName)
        {
            if (type == null || string.IsNullOrEmpty(memberName))
            {
                return null;
            }

            PropertyInfo property = type.GetProperty(
                memberName, BindingFlags.Public | BindingFlags.Static);
            return property == null ? null : property.GetGetMethod();
        }

        /// <summary>
        /// 契约 §八 v1.1：调用主模组的「一键切换交易时段」写入口。
        ///
        /// **唯一事实来源仍是主模组的 `Setting.Current.EnableTradingHours`** ——
        /// 主模组内部负责写设置 + `ApplyAndSave()` 持久化 + 立即推进闸门，
        /// 子项目只负责"按一下"。主模组未加载（或版本过旧没有该入口）时返回 false，
        /// 界面据此**隐藏按钮**（不会显示错误态、不会崩溃）。
        /// </summary>
        public static bool TrySetTradingHoursEnabled(bool enabled)
        {
            Resolve();
            if (s_SetTradingHoursEnabled == null)
            {
                return false;
            }

            try
            {
                object[] args = new object[] { enabled };
                object result = s_SetTradingHoursEnabled.Invoke(null, args);
                return result is bool && (bool)result;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled(
                    "Bridge: setTradingHoursEnabled failed: " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 契约 §1（v1.2）：读取主模组的**爆仓聚合统计**。
        ///
        /// ⚠️ 这是**全市场聚合量**（累计次数 / 累计亏损 / 最近爆仓日），
        /// **没有逐市民记录**；"由谁承担后果"由子项目的代理模型决定（见 DebtDeathRules）。
        /// 任一项取不到都返回 false（调用方据此判定"聚合侧无数据 ⇒ 不触发"）。
        /// </summary>
        public static bool TryReadLiquidationStats(out LiquidationStats stats)
        {
            stats = new LiquidationStats();

            Resolve();

            if (s_LiquidationCountGetter == null
                || s_LiquidationLossGetter == null
                || s_LastLiquidationDayGetter == null)
            {
                return false;
            }

            try
            {
                stats.Count = (int)ToDouble(s_LiquidationCountGetter.Invoke(null, null));
                stats.Loss = ToDouble(s_LiquidationLossGetter.Invoke(null, null));
                stats.LastDay = (int)ToDouble(s_LastLiquidationDayGetter.Invoke(null, null));
                stats.Ready = true;
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: liquidation stats read failed: " + exception.Message);
                stats = new LiquidationStats();
                return false;
            }
        }

        /// <summary>爆仓聚合统计（契约 §1 v1.2）。</summary>
        public struct LiquidationStats
        {
            /// <summary>累计爆仓（强制平仓）次数。</summary>
            public int Count;

            /// <summary>累计爆仓已实现亏损（正数）。</summary>
            public double Loss;

            /// <summary>最近一次爆仓的游戏日；从未爆仓为 -1。</summary>
            public int LastDay;

            /// <summary>是否成功读到（false 表示主模组未加载或版本过旧）。</summary>
            public bool Ready;
        }

        /// <summary>
        /// 契约 §6：把已上市公司的现价从主模组行情里回填。
        /// </summary>
        public static void RefreshListedQuotes()
        {
            object snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return;
            }

            try
            {
                object assetsObject = Get(s_AssetsField, snapshot);
                IEnumerable assets = assetsObject as IEnumerable;
                if (assets == null)
                {
                    return;
                }

                foreach (object quote in assets)
                {
                    if (quote == null)
                    {
                        continue;
                    }

                    // 只认本地上市公司（IsLocalListing）。
                    bool local = ToBool(Get(s_QuoteIsLocalListingField, quote));
                    if (!local)
                    {
                        continue;
                    }

                    string companyId = Get(s_QuoteIdField, quote) as string;
                    if (string.IsNullOrEmpty(companyId))
                    {
                        continue;
                    }

                    double price = ToDouble(Get(s_QuotePriceField, quote));
                    ExtensionStore.UpdateListedQuote(companyId, price, true);
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: quote refresh failed: " + exception.Message);
            }
        }

        /// <summary>查某标的当前是否已被主模组标记为停牌。</summary>
        public static bool TryReadAssetState(string assetId, out string symbol, out bool suspended, out string reason)
        {
            symbol = string.Empty;
            suspended = false;
            reason = string.Empty;

            object snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            try
            {
                object assetsObject = Get(s_AssetsField, snapshot);
                IEnumerable assets = assetsObject as IEnumerable;
                if (assets == null)
                {
                    return false;
                }

                foreach (object quote in assets)
                {
                    if (quote == null)
                    {
                        continue;
                    }

                    string id = Get(s_QuoteIdField, quote) as string;
                    if (!string.Equals(id, assetId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    symbol = Get(s_QuoteSymbolField, quote) as string;
                    suspended = ToBool(Get(s_QuoteSuspendedField, quote));
                    return true;
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: asset lookup failed: " + exception.Message);
            }

            return false;
        }

        /// <summary>取某标的的代码；取不到时回退成 assetId（界面仍可读）。</summary>
        public static string TryReadSymbol(string assetId)        {
            string symbol;
            bool suspended;
            string reason;
            if (TryReadAssetState(assetId, out symbol, out suspended, out reason) && !string.IsNullOrEmpty(symbol))
            {
                return symbol;
            }

            return assetId;
        }

        // ===================== 风险警示与退市（只读镜像 + 5 个写操作）=====================

        /// <summary>
        /// 把主模组快照里**全部股票**的风险状态读进来（含正常上市 —— 界面要能对任意标的实施 ST）。
        ///
        /// ⚠️ 每个标的读 **14** 栏：13 个风险字段 + <c>Delisted</c>（底层"已停止交易"）。
        /// 少了 <c>Delisted</c> 的话，**并购退市**的标的（主模组只置 Delisted、RiskState 仍是 0）
        /// 会在风险警示页签里永远显示「正常上市」—— 这正是本轮修的 bug。
        ///
        /// **三态**（以前只有一个 bridgeReady，把两种完全不同的故障压成同一句"需要主模组"，
        /// 玩家报的"主模组明明装着却读不到"就是被这句话掩盖的）：
        /// <list type="number">
        /// <item><description><c>bridgeReady = false && readFailed = false</c> ⇒ **主模组没加载**；
        /// <c>failureReason</c> 写明没找到的入口。</description></item>
        /// <item><description><c>readFailed = true</c> ⇒ **主模组加载了但读取失败**；
        /// <c>failureReason</c> 写具体原因（哪个类型.哪个方法(什么签名)、异常消息）。</description></item>
        /// <item><description><c>bridgeReady = true</c> ⇒ 读取成功；<c>assets</c> 为空就表示"暂无上市公司"。</description></item>
        /// </list>
        /// 只读：本方法**不修改**任何主模组状态。
        /// </summary>
        public static bool TryReadRiskWarning(out RiskWarningView view)
        {
            view = new RiskWarningView();
            view.bridgeReady = false;
            view.readFailed = false;
            view.failureReason = string.Empty;

            // ① 先分清"主模组没加载"与"加载了但读不到"。
            Resolve();
            if (s_BuildSnapshot == null)
            {
                view.failureReason = "未解析到 " + kStoreType + ".BuildSnapshot()（public static, 0 参数）";
                NoteBridgeFailure("risk", view.failureReason);
                return false;
            }

            // ② 调用主模组入口：抛异常 / 返回 null 都算"读取失败"，必须带出原因。
            object snapshot;
            string failure;
            if (!TryBuildSnapshot(out snapshot, out failure))
            {
                view.readFailed = true;
                view.failureReason = failure;
                NoteBridgeFailure("risk", failure);
                return false;
            }

            try
            {
                object assetsObject = Get(s_AssetsField, snapshot);
                IEnumerable assets = assetsObject as IEnumerable;
                if (assets == null)
                {
                    // 连上了却没有 assets：明说，而不是假装"没有任何标的"。
                    view.readFailed = true;
                    view.failureReason = s_AssetsField == null
                        ? "反射找不到 " + kSnapshotType + ".Assets（public 实例字段）"
                        : kSnapshotType + ".Assets 不是可枚举集合";
                    NoteBridgeFailure("risk", view.failureReason);
                    return false;
                }

                view.bridgeReady = true;

                foreach (object quote in assets)
                {
                    if (quote == null)
                    {
                        continue;
                    }

                    RiskAssetView row = new RiskAssetView();
                    row.assetId = (Get(s_QuoteIdField, quote) as string) ?? string.Empty;
                    row.symbol = (Get(s_QuoteSymbolField, quote) as string) ?? string.Empty;
                    row.name = (Get(s_QuoteDisplayNameField, quote) as string) ?? string.Empty;
                    row.price = ToDouble(Get(s_QuotePriceField, quote));
                    row.changePercent = ToDouble(Get(s_QuoteChangePercentField, quote));
                    // 主模组的两套退市标记都要搬：RiskState 是监管语义状态机，
                    // Delisted 是底层"已停止交易"（并购退市只有后者会置位）。
                    int rawState = ToInt(Get(s_QuoteRiskStateField, quote));
                    bool delistedFlag = ToBool(Get(s_QuoteDelistedField, quote));
                    row.state = rawState;
                    row.delisted = delistedFlag;
                    // 展示口径一律由领域层规则算（界面不重算，避免 (Delisted, RiskState) 两处各解一次）：
                    //   · displayState：已退市（含并购退市）折算成 4；
                    //   · mergerDelisted：区分「已退市（被并购）」与「终止上市」；
                    //   · visibleActions：已退市 / 整理期只留「重组上市」，不给死按钮。
                    row.displayState = RiskMirrorRules.DisplayState(rawState, delistedFlag);
                    row.mergerDelisted = RiskMirrorRules.IsMergerDelisted(rawState, delistedFlag);
                    row.visibleActions = RiskMirrorRules.VisibleActionList(rawState, delistedFlag);
                    row.stateName = (Get(s_QuoteRiskStateNameField, quote) as string) ?? string.Empty;
                    row.prefix = (Get(s_QuoteRiskPrefixField, quote) as string) ?? string.Empty;
                    row.reason = (Get(s_QuoteRiskReasonField, quote) as string) ?? string.Empty;
                    row.sinceDay = ToInt(Get(s_QuoteRiskStateSinceDayField, quote));
                    row.delistingDaysRemaining = ToInt(Get(s_QuoteRiskDelistingDaysRemainingField, quote));
                    row.delistingDayIndex = ToInt(Get(s_QuoteRiskDelistingDayIndexField, quote));
                    row.blocksOpening = ToBool(Get(s_QuoteRiskBlocksOpeningField, quote));

                    view.assets.Add(row);

                    // 计数口径与界面摘要一致：按 displayState（已退市含并购退市）。
                    if (row.displayState == 1 || row.displayState == 2)
                    {
                        view.warningCount += 1;
                    }
                    else if (row.displayState == 3)
                    {
                        view.delistingCount += 1;
                    }
                    else if (row.displayState == 4)
                    {
                        view.delistedCount += 1;
                    }
                }

                // ③ 风险执行日志（可选入口：旧版主模组没有它 ⇒ 日志区为空，不算故障）。
                ReadRiskActions(view);
                return true;
            }
            catch (Exception exception)
            {
                view.bridgeReady = false;
                view.readFailed = true;
                view.failureReason = "读取 " + kSnapshotType + ".Assets 时抛异常：" + RootMessage(exception);
                NoteBridgeFailure("risk", view.failureReason);
                return false;
            }
        }

        /// <summary>
        /// 把主模组的风险执行日志镜像进来（最多 <see cref="RiskWarningView.kMaxActionRows"/> 条、由新到旧）。
        ///
        /// 主模组的 <c>RiskActionLog()</c> 返回的是**旧 → 新**的只读副本（保留最近 200 条），
        /// 这里从尾部往前取；界面直接按数组顺序渲染即可。
        /// 旧版主模组没有这个入口时**静默跳过**（日志区为空 ≠ 主模组未连接）。
        /// </summary>
        private static void ReadRiskActions(RiskWarningView view)
        {
            if (view == null)
            {
                return;
            }

            Resolve();
            if (s_RiskActionLog == null)
            {
                return;
            }

            try
            {
                IList records = s_RiskActionLog.Invoke(null, null) as IList;
                if (records == null || records.Count == 0)
                {
                    return;
                }

                int take = Math.Min(records.Count, RiskWarningView.kMaxActionRows);
                for (int i = 0; i < take; i++)
                {
                    object record = records[records.Count - 1 - i];
                    if (record == null)
                    {
                        continue;
                    }

                    RiskActionEntryView row = new RiskActionEntryView();
                    row.dayIndex = ToInt(Get(s_ActionDayIndexField, record));
                    row.revision = ToInt(Get(s_ActionRevisionField, record));
                    row.assetId = (Get(s_ActionAssetIdField, record) as string) ?? string.Empty;
                    row.symbol = (Get(s_ActionSymbolField, record) as string) ?? string.Empty;
                    row.action = (Get(s_ActionCodeField, record) as string) ?? string.Empty;
                    row.fromState = ToInt(Get(s_ActionFromStateField, record));
                    row.toState = ToInt(Get(s_ActionToStateField, record));
                    row.reason = (Get(s_ActionReasonField, record) as string) ?? string.Empty;
                    row.manual = ToBool(Get(s_ActionManualField, record));
                    view.actions.Add(row);
                }
            }
            catch (Exception exception)
            {
                Warning("Bridge[risk] 调用 " + kStoreType + ".RiskActionLog() 抛异常：" + RootMessage(exception));
            }
        }

        /// <summary>
        /// 把主模组的「股价异动」面板（<c>ExchangeSnapshot.Abnormal</c>）**只读镜像**进来。
        ///
        /// 为什么必须补这一段：`AbnormalTab.tsx` 与 ABNORMAL-TAB-CONTRACT.md 早就按
        /// `snapshot.abnormal = { ready, failureReason, rows[] }` 写好了界面，
        /// 但子项目的 writer 从来没有写出这一节 ⇒ 页签永远显示"异动监管数据尚未接入"，
        /// 玩家看不到任何已异动标的。主模组侧早已实现（字段全 public），
        /// 因此这里**只做转发，主模组一个键都不用加**。
        ///
        /// 三态（照抄 <see cref="TryReadRiskWarning"/>，不要压成一句"需要主模组"）：
        /// <list type="number">
        /// <item><description><c>ready = false && failureReason 为空</c> ⇒ 主模组没加载；</description></item>
        /// <item><description><c>ready = false && failureReason 非空</c> ⇒ 装了但读不到（看原因）；</description></item>
        /// <item><description><c>ready = true</c> ⇒ 读取成功（rows 为空 = 当前没有异动标的）。</description></item>
        /// </list>
        /// 只读：本方法**不修改**任何主模组状态。
        /// </summary>
        public static bool TryReadAbnormalPanel(out AbnormalView view)
        {
            view = new AbnormalView();
            view.ready = false;
            view.failureReason = string.Empty;

            Resolve();
            if (s_BuildSnapshot == null)
            {
                // 主模组没加载 ⇒ 原因留空（界面按"尚未接入"显示，不当成 bug 报错）。
                return false;
            }

            object snapshot;
            string failure;
            if (!TryBuildSnapshot(out snapshot, out failure))
            {
                view.failureReason = failure;
                NoteBridgeFailure("abnormal", failure);
                return false;
            }

            try
            {
                object panel = Get(s_AbnormalPanelField, snapshot);
                if (panel == null)
                {
                    // 主模组装了但快照没有 Abnormal 字段：明说，而不是假装"没有异动"。
                    view.failureReason = s_AbnormalPanelField == null
                        ? "反射找不到 " + kSnapshotType + ".Abnormal（public 实例字段）"
                        : kSnapshotType + ".Abnormal 为 null";
                    NoteBridgeFailure("abnormal", view.failureReason);
                    return false;
                }

                bool panelReady = ToBool(Get(s_AbnormalPanelReadyField, panel));
                string panelFailure = (Get(s_AbnormalPanelFailureField, panel) as string) ?? string.Empty;

                // 主模组自己的就绪标记：它说没就绪（窗口样本不足等）就如实转发它的原因。
                view.ready = panelReady;
                view.failureReason = panelReady ? string.Empty : panelFailure;

                IEnumerable rows = Get(s_AbnormalPanelRowsField, panel) as IEnumerable;
                if (rows == null)
                {
                    view.ready = false;
                    view.failureReason = kAbnormalPanelType + ".Rows 不是可枚举集合";
                    NoteBridgeFailure("abnormal", view.failureReason);
                    return false;
                }

                foreach (object row in rows)
                {
                    if (row == null)
                    {
                        continue;
                    }

                    AbnormalMoveView item = new AbnormalMoveView();
                    item.assetId = (Get(s_AbnormalRowAssetIdField, row) as string) ?? string.Empty;
                    item.symbol = (Get(s_AbnormalRowSymbolField, row) as string) ?? string.Empty;
                    item.name = (Get(s_AbnormalRowNameField, row) as string) ?? string.Empty;
                    item.price = ToDouble(Get(s_AbnormalRowPriceField, row));
                    item.changePercent = ToDouble(Get(s_AbnormalRowChangePercentField, row));
                    item.direction = (Get(s_AbnormalRowDirectionField, row) as string) ?? string.Empty;
                    item.windowDays = ToInt(Get(s_AbnormalRowWindowDaysField, row));
                    item.cumulativeDeviationPercent = ToDouble(Get(s_AbnormalRowDeviationField, row));
                    item.detectedDay = ToIntOr(Get(s_AbnormalRowDetectedDayField, row), -1);
                    item.releaseDay = ToIntOr(Get(s_AbnormalRowReleaseDayField, row), -1);
                    item.released = ToBool(Get(s_AbnormalRowReleasedField, row));
                    item.severity = (Get(s_AbnormalRowSeverityField, row) as string) ?? string.Empty;
                    item.trigger = (Get(s_AbnormalRowTriggerField, row) as string) ?? string.Empty;
                    item.turnoverPercent = ToDouble(Get(s_AbnormalRowTurnoverField, row));
                    item.suspended = ToBool(Get(s_AbnormalRowSuspendedField, row));
                    item.announcementTitle = (Get(s_AbnormalRowTitleField, row) as string) ?? string.Empty;
                    item.announcementBody = (Get(s_AbnormalRowBodyField, row) as string) ?? string.Empty;

                    view.rows.Add(item);
                }

                // rows 读到了但主模组说"未就绪"（典型：指数收盘序列还不够长）：
                // ready 保持 false，界面显示主模组给出的原因 —— 这才是诚实口径。
                return view.ready;
            }
            catch (Exception exception)
            {
                view.ready = false;
                view.failureReason = "读取 " + kSnapshotType + ".Abnormal 时抛异常：" + RootMessage(exception);
                NoteBridgeFailure("abnormal", view.failureReason);
                return false;
            }
        }

        /// <summary>
        /// 读**异动预告**（顶层键 `abnormalForecast`）：全部标的的「再涨/再跌多少个百分点触发」。
        ///
        /// 数据源是主模组快照 <c>assets[]</c> 里**已经有**的 5 个公开字段
        /// （AbnormalMoveLevel / PercentToUpTrigger / PercentToDownTrigger /
        /// ForecastTriggerKind / AbnormalLockedUntilDay），因此**不需要给主模组加快照键**。
        /// 三个取值 <c>-1</c>（无数据）/ <c>-2</c>（已异动）**原样转发**，
        /// 由界面决定怎么显示 —— 这里绝不把哨兵值换算成 0（那会谎报"马上触发"）。
        /// </summary>
        public static bool TryReadAbnormalForecast(out AbnormalForecastView view)
        {
            view = new AbnormalForecastView();
            view.ready = false;
            view.failureReason = string.Empty;

            Resolve();
            if (s_BuildSnapshot == null)
            {
                return false;
            }

            object snapshot;
            string failure;
            if (!TryBuildSnapshot(out snapshot, out failure))
            {
                view.failureReason = failure;
                NoteBridgeFailure("abnormalForecast", failure);
                return false;
            }

            try
            {
                object assetsObject = Get(s_AssetsField, snapshot);
                IEnumerable assets = assetsObject as IEnumerable;
                if (assets == null)
                {
                    view.failureReason = s_AssetsField == null
                        ? "反射找不到 " + kSnapshotType + ".Assets（public 实例字段）"
                        : kSnapshotType + ".Assets 不是可枚举集合";
                    NoteBridgeFailure("abnormalForecast", view.failureReason);
                    return false;
                }

                foreach (object quote in assets)
                {
                    if (quote == null)
                    {
                        continue;
                    }

                    AbnormalForecastRowView row = new AbnormalForecastRowView();
                    row.assetId = (Get(s_QuoteIdField, quote) as string) ?? string.Empty;
                    row.symbol = (Get(s_QuoteSymbolField, quote) as string) ?? string.Empty;
                    row.name = (Get(s_QuoteDisplayNameField, quote) as string) ?? string.Empty;
                    row.price = ToDouble(Get(s_QuotePriceField, quote));
                    row.changePercent = ToDouble(Get(s_QuoteChangePercentField, quote));
                    row.moveLevel = ToInt(Get(s_QuoteAbnormalLevelField, quote));
                    row.percentToUpTrigger = ToDoubleOr(Get(s_QuotePercentToUpField, quote), kNoData);
                    row.percentToDownTrigger = ToDoubleOr(Get(s_QuotePercentToDownField, quote), kNoData);
                    row.windowDays = ToIntOr(Get(s_QuoteAbnormalWindowField, quote), -1);
                    row.forecastTriggerKind = (Get(s_QuoteForecastKindField, quote) as string) ?? string.Empty;
                    row.lockedUntilDay = ToIntOr(Get(s_QuoteLockedUntilField, quote), -1);
                    view.rows.Add(row);
                }

                view.ready = true;
                return true;
            }
            catch (Exception exception)
            {
                view.ready = false;
                view.failureReason = "读取 " + kSnapshotType + ".Assets 的异动预告字段时抛异常："
                    + RootMessage(exception);
                NoteBridgeFailure("abnormalForecast", view.failureReason);
                return false;
            }
        }

        /// <summary>预告哨兵：-1 = 窗口样本不足（主模组 AbnormalMoveThresholds.ForecastNoData）。</summary>
        private const double kNoData = -1d;

        /// <summary>实施 ST（其他风险警示）。</summary>
        public static bool TryImplementSt(string assetId, string reason, out string error)
        {
            Resolve();
            return InvokeBoolWithError(s_ImplementSt, new object[] { assetId, reason ?? string.Empty },
                "ImplementSt", out error);
        }

        /// <summary>实施 *ST（退市风险警示）。</summary>
        public static bool TryImplementStarSt(string assetId, string reason, out string error)
        {
            Resolve();
            return InvokeBoolWithError(s_ImplementStarSt, new object[] { assetId, reason ?? string.Empty },
                "ImplementStarSt", out error);
        }

        /// <summary>强制退市（进入退市整理期）。</summary>
        public static bool TryForceDelist(string assetId, string reason, out string error)
        {
            Resolve();
            return InvokeBoolWithError(s_ForceDelist, new object[] { assetId, reason ?? string.Empty },
                "ForceDelist", out error);
        }

        /// <summary>摘帽（撤销 ST / *ST）。<paramref name="force"/> = true 时跳过财务条件检查。</summary>
        public static bool TryRemoveRiskWarning(string assetId, string reason, bool force, out string error)
        {
            Resolve();
            return InvokeBoolWithError(s_RemoveRiskWarning,
                new object[] { assetId, reason ?? string.Empty, force }, "RemoveRiskWarning", out error);
        }

        /// <summary>批准重组上市（借壳）：状态回正常、股本按倍数变更、可选更名。</summary>
        public static bool TryApproveRestructuringListing(
            string assetId,
            string newName,
            double shareMultiplier,
            string reason,
            out string error)
        {
            Resolve();
            return InvokeBoolWithError(s_ApproveRestructuringListing,
                new object[] { assetId, newName ?? string.Empty, shareMultiplier, reason ?? string.Empty },
                "ApproveRestructuringListing", out error);
        }

        /// <summary>
        /// 读取金融法规嫌疑度模型所需的**市场侧强度代理**（契约 §1 第 3 条）：
        /// <list type="bullet">
        /// <item><description>成交量 = 所有标的 <c>AssetQuote.Volume</c> 之和</description></item>
        /// <item><description>波动 = 所有标的 <c>AssetQuote.Volatility</c> 的均值</description></item>
        /// <item><description>市民持仓集中度 = 最高的单一标的 <c>CitizenSharePercent</c> / 100
        /// （该字段是"占全部市民持仓市值的百分比"，最高值越大说明持仓越集中）</description></item>
        /// </list>
        ///
        /// 主模组未加载 / 读取失败时返回 false 并保持全 0 —— 安全降级，
        /// 此时嫌疑度只由家庭财产与教育程度决定，**不会**凭空放大。
        /// </summary>
        public static bool TryReadLawMarketSignals(out LawMarketSignals signals)
        {
            signals = new LawMarketSignals();

            object snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return false;
            }

            try
            {
                object assetsObject = Get(s_AssetsField, snapshot);
                IEnumerable assets = assetsObject as IEnumerable;
                if (assets == null)
                {
                    return false;
                }

                double volumeTotal = 0d;
                double volatilityTotal = 0d;
                double maxSharePercent = 0d;
                int counted = 0;

                foreach (object quote in assets)
                {
                    if (quote == null)
                    {
                        continue;
                    }

                    counted += 1;
                    volumeTotal += ToDouble(Get(s_QuoteVolumeField, quote));
                    volatilityTotal += ToDouble(Get(s_QuoteVolatilityField, quote));

                    double sharePercent = ToDouble(Get(s_QuoteCitizenSharePercentField, quote));
                    if (sharePercent > maxSharePercent)
                    {
                        maxSharePercent = sharePercent;
                    }

                    // 标的数量有限（几十个），这里只是兜底防止异常膨胀。
                    if (counted >= 512)
                    {
                        break;
                    }
                }

                signals.Volume = volumeTotal <= 0d ? 0d : volumeTotal;
                signals.Volatility = counted <= 0 ? 0d : volatilityTotal / counted;
                signals.Concentration = maxSharePercent <= 0d ? 0d : maxSharePercent / 100d;
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: law market signals read failed: " + exception.Message);
                signals = new LawMarketSignals();
                return false;
            }
        }

        // =====================================================================
        // 契约 §1：写入主模组
        // =====================================================================

        /// <summary>停牌。失败时通过 error 返回原因（主模组未连接也算失败）。</summary>
        public static bool TrySuspendAsset(string assetId, out string error)
        {
            return InvokeBool(s_SuspendAsset, new object[] { assetId, "监管决定" }, "SuspendAsset", out error);
        }

        /// <summary>复牌。</summary>
        public static bool TryResumeAsset(string assetId, out string error)
        {
            return InvokeBool(s_ResumeAsset, new object[] { assetId }, "ResumeAsset", out error);
        }

        /// <summary>
        /// 熔断执行（契约 §1 v1.1 新增）：<c>SetMarketHalted(bool halted, string reason)</c>。
        ///
        /// **判定仍然由子项目负责**，主模组只是执行方；这里只负责把决策下发。
        /// 失败（主模组未连接 / 调用抛异常）时返回 false，但**不清空本地的熔断状态**。
        /// </summary>
        public static bool TrySetMarketHalted(bool halted, string reason, out string error)
        {
            error = string.Empty;

            Resolve();
            if (s_SetMarketHalted == null)
            {
                error = "主模组未连接（缺少 SetMarketHalted）";
                return false;
            }

            try
            {
                s_SetMarketHalted.Invoke(null, new object[]
                {
                    halted,
                    halted ? (string.IsNullOrEmpty(reason) ? "大盘跌幅触发熔断" : reason) : string.Empty
                });
                return true;
            }
            catch (Exception exception)
            {
                error = "SetMarketHalted 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 只读回读主模组的熔断状态（契约 §1 的 <c>IsMarketHalted</c> 属性）。
        /// 仅用于**诊断/对账**：取值方式与 <c>ListedCompanyCount</c> 一致。
        /// 取不到时返回 false，并置 <paramref name="available"/> = false，
        /// 调用方据此区分"未连接"与"确实未熔断"。
        /// </summary>
        public static bool TryReadMarketHalted(out bool available)
        {
            available = false;

            Resolve();
            if (s_IsMarketHaltedGetter == null && s_IsMarketHaltedField == null)
            {
                return false;
            }

            try
            {
                object value = s_IsMarketHaltedGetter != null
                    ? s_IsMarketHaltedGetter.Invoke(null, null)
                    : ReadHaltedFromSnapshot();

                available = true;
                return value is bool && (bool)value;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: IsMarketHalted read failed: " + RootMessage(exception));
                available = false;
                return false;
            }
        }

        /// <summary>回退路径：从主模组快照的同名字段读熔断状态。</summary>
        private static object ReadHaltedFromSnapshot()
        {
            object snapshot;
            if (!TryBuildSnapshot(out snapshot))
            {
                return null;
            }

            return s_IsMarketHaltedField.GetValue(snapshot);
        }

        /// <summary>
        /// 契约 §1 的 <c>RegisterListedCompany</c>。
        ///
        /// 签名有 <c>out string error</c>：反射调用的返回值是 object[]，
        /// 因此传 `object[]{..., null}` 并用 **args[7]** 读回错误（契约明确要求）。
        /// </summary>
        public static bool TryRegisterListedCompany(string companyId, out string error)
        {
            error = string.Empty;

            Resolve();
            if (s_RegisterListedCompany == null)
            {
                error = "主模组未连接（缺少 RegisterListedCompany）";
                return false;
            }

            CompanyCandidate candidate = FindCandidate(companyId);
            if (candidate == null)
            {
                error = "本地没有该公司的登记信息";
                return false;
            }

            try
            {
                object[] args = new object[]
                {
                    companyId,
                    candidate.SuggestedSymbol,
                    // 中英文名：CS2 的公司品牌名只有一个显示串（本地化后即当前语言），
                    // 因此这里两栏传同一个名字，主模组按语言取用时都能显示。
                    candidate.Name,
                    candidate.Name,
                    candidate.SuggestedPrice,
                    candidate.SuggestedDepth,
                    candidate.SuggestedVolatility,
                    null
                };

                object result = s_RegisterListedCompany.Invoke(null, args);

                // 契约要求：args[7] 是 out string error。
                string registerError = args.Length > 7 ? args[7] as string : null;
                if (!string.IsNullOrEmpty(registerError))
                {
                    error = registerError;
                }

                bool ok = result is bool && (bool)result;
                if (!ok && string.IsNullOrEmpty(error))
                {
                    error = "主模组拒绝了上市注册（可能已存在同 id 标的）";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "RegisterListedCompany 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 契约 §二十四 追加：**玩家自设上市公司名称**（主模组 <c>ExchangeStore.RenameListedCompany</c>）。
        ///
        /// 反射约定与 <see cref="TryRegisterListedCompany"/> 一致：签名末尾是 <c>out string error</c>，
        /// 反射调用的返回值是 object[]，因此传 <c>object[]{companyId, newName, null}</c> 并用
        /// **args[2]** 读回错误文本（主模组的校验原因，供界面行内显示）。
        /// </summary>
        public static bool TryRenameListedCompany(string companyId, string newName, out string error)
        {
            error = string.Empty;

            Resolve();
            if (s_RenameListedCompany == null)
            {
                error = "主模组未连接（缺少 RenameListedCompany）";
                return false;
            }

            try
            {
                object[] args = new object[]
                {
                    companyId,
                    newName,
                    null
                };

                object result = s_RenameListedCompany.Invoke(null, args);

                string renameError = args.Length > 2 ? args[2] as string : null;
                if (!string.IsNullOrEmpty(renameError))
                {
                    error = renameError;
                }

                bool ok = result is bool && (bool)result;
                if (!ok && string.IsNullOrEmpty(error))
                {
                    error = "主模组拒绝了改名";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "RenameListedCompany 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 玩法第一批 ③：把面板里的 <c>companyId</c> 换成主模组的**标的 id**（assetId）。
        ///
        /// 为什么需要这层翻译：面板的已上市清单是按**公司 id** 索引的（<c>COMP000123</c>），
        /// 而主模组 <c>RequestCapitalAction</c> 收的是**标的 id**（本地标的形如 <c>LC_COMP000123</c>）。
        /// 直接拿 companyId 传过去只会得到"找不到这个标的"。
        ///
        /// 取值顺序：
        /// <list type="number">
        /// <item><description>快照 assets[] 里 <c>ListedCompanyId == companyId</c> 那一行的 <c>Id</c>（权威）；</description></item>
        /// <item><description>取不到（旧版主模组没有 <c>ListedCompanyId</c> 栏）⇒ 回落到
        /// <c>"LC_" + companyId</c>（<c>MarketEngine.BuildListedAssetId</c> 的公开约定）。</description></item>
        /// </list>
        /// 两条都走到时返回 false —— 让界面显示"找不到这个标的"，而不是拿一个假 id 去乱撞。
        /// </summary>
        public static bool TryResolveListedAssetId(string companyId, out string assetId)
        {
            assetId = string.Empty;
            if (string.IsNullOrEmpty(companyId))
            {
                return false;
            }

            Resolve();

            object snapshot;
            if (TryBuildSnapshot(out snapshot))
            {
                try
                {
                    object assetsObject = Get(s_AssetsField, snapshot);
                    IEnumerable assets = assetsObject as IEnumerable;
                    if (assets != null)
                    {
                        foreach (object quote in assets)
                        {
                            if (quote == null)
                            {
                                continue;
                            }

                            string owner = s_QuoteListedCompanyIdField == null
                                ? null
                                : Get(s_QuoteListedCompanyIdField, quote) as string;
                            if (string.IsNullOrEmpty(owner)
                                || !string.Equals(owner, companyId, StringComparison.Ordinal))
                            {
                                continue;
                            }

                            string id = Get(s_QuoteIdField, quote) as string;
                            if (!string.IsNullOrEmpty(id))
                            {
                                assetId = id;
                                return true;
                            }
                        }
                    }
                }
                catch (Exception exception)
                {
                    ModDiagnostics.InfoThrottled("Bridge: asset id lookup failed: " + exception.Message);
                }
            }

            // 回落：主模组的 id 约定是公开的（MarketEngine.BuildListedAssetId），
            // 因此即便 ListedCompanyId 读不到也还能命中；真不存在时主模组自己会拒绝。
            assetId = "LC_" + companyId;
            return true;
        }

        /// <summary>
        /// 玩法第一批 ③：玩家**提议回购 / 提议增发**。
        ///
        /// 转发给主模组 <c>ExchangeStore.RequestCapitalAction(assetId, kind, fractionPercent, out status)</c>：
        /// 频率闸门（同股 20 游戏日 / 全市场每日 1 次 / 每 12 游戏日 3 次）、持仓门槛与
        /// 比例区间（5% ~ 10%）全部由主模组裁决，本子项目**不做任何本地放行**。
        ///
        /// <paramref name="fractionPercent"/> 是**百分点**（5 表示 5%），不是 0..1 的比例 ——
        /// 与主模组 <c>CapitalActionRules.kPlayerFractionMinPercent/MaxPercent</c> 同单位。
        ///
        /// <paramref name="status"/> 是主模组给出的中文结果（成功 / 被拒原因），
        /// 界面直接显示 —— 玩家必须能看出"被哪一关拦住了"。
        /// </summary>
        public static bool TryRequestCapitalAction(
            string companyId, int kind, double fractionPercent, out string status)
        {
            status = string.Empty;

            string assetId;
            if (!TryResolveListedAssetId(companyId, out assetId))
            {
                status = "找不到这个标的";
                return false;
            }

            return InvokeBoolWithError(s_RequestCapitalAction,
                new object[] { assetId, kind, fractionPercent }, "RequestCapitalAction", out status);
        }

        /// <summary>
        /// 把当前监管参数**全量下发**到主模组（子项目是唯一决策方）。
        /// 每一项独立 try/catch：某一项失败不影响其它项。
        /// </summary>
        public static void PushRegulation(RegulationView view)
        {
            if (view == null)
            {
                return;
            }

            Resolve();

            object[] priceArgs = new object[] { view.PriceLimitPercent };
            InvokeVoid(s_SetPriceLimitPercent, priceArgs, "SetPriceLimitPercent");

            object[] dutyArgs = new object[] { view.StampDutyPercent };
            InvokeVoid(s_SetRegulatorStampDutyPercent, dutyArgs, "SetRegulatorStampDutyPercent");

            object[] leverageArgs = new object[] { view.LeverageCap };
            InvokeVoid(s_SetRegulatorLeverageCap, leverageArgs, "SetRegulatorLeverageCap");
        }

        /// <summary>主模组是否支持某项监管写入（界面据此显示"未连接"）。</summary>
        public static bool Supports(string memberName)
        {
            Resolve();
            if (string.Equals(memberName, "SuspendAsset", StringComparison.Ordinal)) { return s_SuspendAsset != null; }
            if (string.Equals(memberName, "ResumeAsset", StringComparison.Ordinal)) { return s_ResumeAsset != null; }
            if (string.Equals(memberName, "SetMarketHalted", StringComparison.Ordinal)) { return s_SetMarketHalted != null; }
            if (string.Equals(memberName, "IsMarketHalted", StringComparison.Ordinal)) { return s_IsMarketHaltedGetter != null; }
            if (string.Equals(memberName, "SetPriceLimitPercent", StringComparison.Ordinal)) { return s_SetPriceLimitPercent != null; }
            if (string.Equals(memberName, "SetRegulatorStampDutyPercent", StringComparison.Ordinal)) { return s_SetRegulatorStampDutyPercent != null; }
            if (string.Equals(memberName, "SetRegulatorLeverageCap", StringComparison.Ordinal)) { return s_SetRegulatorLeverageCap != null; }
            if (string.Equals(memberName, "RegisterListedCompany", StringComparison.Ordinal)) { return s_RegisterListedCompany != null; }
            // 契约 §二十四 追加：玩家自设上市公司名称。
            if (string.Equals(memberName, "RenameListedCompany", StringComparison.Ordinal)) { return s_RenameListedCompany != null; }
            // 玩法第一批 ③：玩家提议回购 / 增发（拿不到入口 ⇒ 界面按钮置灰，绝不假装成功）。
            if (string.Equals(memberName, "RequestCapitalAction", StringComparison.Ordinal)) { return s_RequestCapitalAction != null; }
            // 契约 §1（v1.2）：爆仓统计的三个只读属性。
            if (string.Equals(memberName, "LiquidationCount", StringComparison.Ordinal)) { return s_LiquidationCountGetter != null; }
            if (string.Equals(memberName, "LiquidationLoss", StringComparison.Ordinal)) { return s_LiquidationLossGetter != null; }
            if (string.Equals(memberName, "LastLiquidationDay", StringComparison.Ordinal)) { return s_LastLiquidationDayGetter != null; }
            if (string.Equals(memberName, "SetTradingHoursEnabled", StringComparison.Ordinal)) { return s_SetTradingHoursEnabled != null; }
            return false;
        }

        // =====================================================================
        // 反射基础设施
        // =====================================================================

        private static bool TryBuildSnapshot(out object snapshot)
        {
            string failure;
            return TryBuildSnapshot(out snapshot, out failure);
        }

        /// <summary>
        /// 调用主模组的 <c>BuildSnapshot()</c>，并把**失败原因**带出来（不静默）。
        /// 失败原因会进 <see cref="RiskWarningView.failureReason"/>，界面据此显示
        /// "主模组数据读取失败：&lt;具体原因&gt;"，而不是笼统的"需要主模组"。
        /// </summary>
        private static bool TryBuildSnapshot(out object snapshot, out string failure)
        {
            snapshot = null;
            failure = string.Empty;

            Resolve();
            if (s_BuildSnapshot == null)
            {
                failure = "未解析到 " + kStoreType + ".BuildSnapshot()（public static, 0 参数）";
                return false;
            }

            try
            {
                snapshot = s_BuildSnapshot.Invoke(null, null);
                if (snapshot == null)
                {
                    failure = kStoreType + ".BuildSnapshot() 返回 null";
                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                // 主模组尚未完成初始化或结构不匹配时安全降级，但**必须留下证据**。
                failure = "调用 " + kStoreType + ".BuildSnapshot() 抛异常：" + RootMessage(exception);
                NoteBridgeFailure("snapshot", failure);
                snapshot = null;
                return false;
            }
        }

        /// <summary>上一次已经 WARN 过的失败原因（同一条原因只打一次，原因变了立刻再打）。</summary>
        private static string s_LastFailure;

        /// <summary>
        /// 记录一次桥接失败：**绝不静默**。同一条原因只 WARN 一次，原因变化立即再 WARN，
        /// 并且同时走一次 <see cref="ModDiagnostics.InfoThrottled"/>（领域层诊断出口）。
        /// </summary>
        private static void NoteBridgeFailure(string area, string failure)
        {
            if (string.IsNullOrEmpty(failure))
            {
                return;
            }

            if (string.Equals(s_LastFailure, area + "|" + failure, StringComparison.Ordinal))
            {
                return;
            }

            s_LastFailure = area + "|" + failure;
            Warning("Bridge[" + area + "] " + failure);
        }

        /// <summary>输出一条 WARN（日志未初始化时退化成领域层诊断，绝不抛异常）。</summary>
        private static void Warning(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            try
            {
                Mod.log.Warn(message);
            }
            catch
            {
                // 日志系统未就绪 ⇒ 交给领域层诊断出口（仍然不是静默）。
                ModDiagnostics.InfoThrottled(message);
            }
        }

        private static CompanyCandidate FindCandidate(string companyId)
        {
            RegulationState state = ExtensionStore.SnapshotRegulation();
            return ListingSystem.FindCandidate(state, companyId);
        }

        private static bool InvokeBool(MethodInfo method, object[] args, string name, out string error)
        {
            error = string.Empty;

            Resolve();
            if (method == null)
            {
                error = "主模组未连接（缺少 " + name + "）";
                return false;
            }

            try
            {
                object result = method.Invoke(null, args);
                bool ok = result is bool && (bool)result;
                if (!ok)
                {
                    error = "主模组返回 false（可能状态已一致）";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = name + " 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        private static void InvokeVoid(MethodInfo method, object[] args, string name)
        {
            Resolve();
            if (method == null)
            {
                return;
            }

            try
            {
                method.Invoke(null, args);
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: " + name + " failed: " + RootMessage(exception));
            }
        }

        private static object Get(FieldInfo field, object instance)
        {
            if (field == null || instance == null)
            {
                return null;
            }

            return field.GetValue(instance);
        }

        /// <summary>
        /// 按"名字 + 参数个数"找主模组的风险操作重载。
        ///
        /// 为什么不用 <c>GetMethod(name, kPublicStatic)</c>：`RemoveRiskWarning` 有两个重载
        /// （带 force 的 4 参版与 3 参便捷版），只按名字会抛 AmbiguousMatchException。
        /// 按参数个数精确匹配即可，且**不硬编码参数类型**（主模组加个默认参数也不会崩）。
        /// </summary>
        private static MethodInfo FindRiskMethod(Type storeType, string name, int parameterCount)
        {
            if (storeType == null)
            {
                return null;
            }

            const BindingFlags kPublicStatic = BindingFlags.Public | BindingFlags.Static;

            try
            {
                MethodInfo[] methods = storeType.GetMethods(kPublicStatic);                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo candidate = methods[i];
                    if (candidate == null || !string.Equals(candidate.Name, name, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (candidate.GetParameters().Length == parameterCount)
                    {
                        return candidate;
                    }
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: risk method lookup failed (" + name + "): "
                    + exception.Message);
            }

            return null;
        }

        private static double ToDouble(object value)
        {
            if (value == null)
            {
                return 0d;
            }

            try
            {
                return Convert.ToDouble(value);
            }
            catch
            {
                return 0d;
            }
        }

        private static bool ToBool(object value)
        {
            if (value is bool)
            {
                return (bool)value;
            }

            return false;
        }

        private static int ToInt(object value)
        {
            if (value == null)
            {
                return 0;
            }

            try
            {
                return Convert.ToInt32(value);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// 取整数，**读不到时返回调用方给的哨兵值**（而不是 0）。
        ///
        /// 为什么必须有它：`detectedDay` / `releaseDay` / `lockedUntilDay` 用 -1 表示
        /// "未给出 / 未锁定"，若反射不到字段却回落成 0，界面就会显示"第 0 天"这种谎报。
        /// </summary>
        private static int ToIntOr(object value, int fallback)
        {
            if (value == null)
            {
                return fallback;
            }

            try
            {
                return Convert.ToInt32(value);
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>取浮点，读不到时返回哨兵值（预告距离的 -1 / 0 语义完全不同，不能混）。</summary>
        private static double ToDoubleOr(object value, double fallback)
        {
            if (value == null)
            {
                return fallback;
            }

            try
            {
                return Convert.ToDouble(value);
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>
        /// 调用"返回 bool 且带 <c>out string error</c>"的主模组方法。
        ///
        /// 反射调用 out 参数：把占位值放进 args 末尾，<c>Invoke</c> 会把 out 值**写回同一个数组**，
        /// 因此调用后读 <c>args[args.Length - 1]</c> 就是主模组给出的原因文案。
        /// 这比吞掉返回值友好得多 —— 界面能显示"为什么被拒"（例如摘帽条件不满足）。
        /// </summary>
        private static bool InvokeBoolWithError(MethodInfo method, object[] args, string name, out string error)
        {
            error = string.Empty;

            Resolve();
            if (method == null)
            {
                error = "主模组未连接（缺少 " + name + "）";
                return false;
            }

            object[] call = new object[args.Length + 1];
            for (int i = 0; i < args.Length; i++)
            {
                call[i] = args[i];
            }

            call[args.Length] = string.Empty;

            try
            {
                object result = method.Invoke(null, call);
                bool ok = result is bool && (bool)result;
                string detail = call[call.Length - 1] as string;
                if (!string.IsNullOrEmpty(detail))
                {
                    error = detail;
                }
                else if (!ok)
                {
                    error = "主模组返回 false（操作未生效）";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = name + " 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        private static string RootMessage(Exception exception)
        {
            if (exception == null)
            {
                return string.Empty;
            }

            Exception inner = exception is TargetInvocationException && exception.InnerException != null
                ? exception.InnerException
                : exception;
            return inner.GetType().Name + ": " + inner.Message;
        }

        private static void Resolve()
        {
            if (s_Resolved)
            {
                return;
            }

            // ⚠️ 这里**不能**在开头就把 s_Resolved 置 true。
            //
            // 旧实现是"一次失败永久锁死"：如果第一次调用发生在主模组程序集加载之前
            // （加载顺序不同 / 首个 tick 早于主模组初始化），后续所有桥接读取都会静默失败，
            // 玩家看到的就是"主模组明明装着却读不到"。
            // 现在：只有**真正解析到 BuildSnapshot 之后**才锁存；失败则下一次调用重试，
            // 并且用 WARN 把"要找哪个类型.哪个方法(什么签名)"写进日志，绝不静默。
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly assembly = assemblies[i];
                    if (!string.Equals(assembly.GetName().Name, kMainAssembly, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Type storeType = assembly.GetType(kStoreType, false);
                    Type snapshotType = assembly.GetType(kSnapshotType, false);
                    Type indexType = assembly.GetType(kMarketIndexType, false);
                    Type accountType = assembly.GetType(kAccountType, false);
                    Type progressType = assembly.GetType(kProgressType, false);
                    Type quoteType = assembly.GetType(kAssetQuoteType, false);
                    if (storeType == null || snapshotType == null || indexType == null)
                    {
                        // 半解析：类型缺失 ⇒ 不锁存，下次重试，并把缺的东西写进日志。
                        NoteResolveFailure("程序集 " + kMainAssembly + " 缺少类型："
                            + (storeType == null ? kStoreType + " " : string.Empty)
                            + (snapshotType == null ? kSnapshotType + " " : string.Empty)
                            + (indexType == null ? kMarketIndexType : string.Empty));
                        return;
                    }

                    const BindingFlags kPublicStatic = BindingFlags.Public | BindingFlags.Static;
                    const BindingFlags kPublicInstance = BindingFlags.Public | BindingFlags.Instance;

                    s_BuildSnapshot = storeType.GetMethod("BuildSnapshot", kPublicStatic);
                    if (s_BuildSnapshot == null)
                    {
                        NoteResolveFailure("找不到 " + kStoreType + ".BuildSnapshot()（public static, 0 参数, 返回 "
                            + kSnapshotType + "）");
                        return;
                    }

                    // ===== 契约 §1：7 个方法 + 2 个属性 =====
                    s_SuspendAsset = storeType.GetMethod("SuspendAsset", kPublicStatic);
                    s_ResumeAsset = storeType.GetMethod("ResumeAsset", kPublicStatic);
                    s_SetMarketHalted = storeType.GetMethod("SetMarketHalted", kPublicStatic);
                    s_SetPriceLimitPercent = storeType.GetMethod("SetPriceLimitPercent", kPublicStatic);
                    s_SetRegulatorStampDutyPercent = storeType.GetMethod("SetRegulatorStampDutyPercent", kPublicStatic);
                    s_SetRegulatorLeverageCap = storeType.GetMethod("SetRegulatorLeverageCap", kPublicStatic);
                    s_RegisterListedCompany = storeType.GetMethod("RegisterListedCompany", kPublicStatic);
                    // 契约 §二十四 追加：取不到就保持 null ⇒ Supports() 返回 false，
                    // 界面显示「未连接/不可改名」，绝不假装成功。
                    s_RenameListedCompany = storeType.GetMethod("RenameListedCompany", kPublicStatic);
                    // 玩法第一批 ③：玩家提议回购 / 增发。取不到保持 null ⇒ Supports() 为 false，
                    // 界面按钮不可用（与改名同一口径，绝不假装成功）。
                    s_RequestCapitalAction = storeType.GetMethod("RequestCapitalAction", kPublicStatic);
                    s_SetTradingHoursEnabled = storeType.GetMethod("SetTradingHoursEnabled", kPublicStatic);

                    // IsMarketHalted 是 public static 只读属性（契约 §1）。
                    // 兼容两种落地方式：get-only 属性，或快照上的同名字段。
                    PropertyInfo marketHalted = storeType.GetProperty("IsMarketHalted", kPublicStatic);
                    if (marketHalted != null && marketHalted.GetGetMethod() != null)
                    {
                        s_IsMarketHaltedGetter = marketHalted.GetGetMethod();
                    }
                    else
                    {
                        FieldInfo haltedField = snapshotType.GetField("IsMarketHalted", kPublicInstance);
                        if (haltedField != null)
                        {
                            s_IsMarketHaltedField = haltedField;
                        }
                    }

                    // 契约 §1 的 2 个属性 + §6 的读取路径：
                    // ListedCompanyCount / RegulatorCollectedTotal 在**快照里也有同名字段**，
                    // 因此直接读快照字段（对主模组的实现方式最不敏感）。
                    s_ListedCompanyCountField = snapshotType.GetField("ListedCompanyCount", kPublicInstance);
                    s_RegulatorCollectedTotalField = snapshotType.GetField("RegulatorCollectedTotal", kPublicInstance);

                    // 契约 §八：交易时段（主模组快照字段；取不到时安全降级为 0/空串）。
                    s_TradingSessionStateField = snapshotType.GetField("TradingSessionState", kPublicInstance);
                    s_TradingSessionLabelField = snapshotType.GetField("TradingSessionLabel", kPublicInstance);
                    s_TradingSessionNextOpenField = snapshotType.GetField("TradingSessionNextOpen", kPublicInstance);
                    // 契约 §八 v1.1：切换按钮所需的两个开关态。
                    s_TradingSessionEnabledField = snapshotType.GetField("TradingSessionEnabled", kPublicInstance);
                    s_CloseOnWeekendsField = snapshotType.GetField("CloseOnWeekends", kPublicInstance);

                    // ===== 契约 §1（v1.2 追加）：爆仓统计的三个只读属性 =====
                    // 它们是 **ExchangeStore 上的 public static 只读属性**（不在快照里），
                    // 所以按属性 getter 反射读取。取不到就保持 null → Supports() 返回 false，
                    // 界面/执法据此显示"未连接"，绝不把 0 当成真实爆仓数据。
                    s_LiquidationCountGetter = GetStaticGetter(storeType, "LiquidationCount");
                    s_LiquidationLossGetter = GetStaticGetter(storeType, "LiquidationLoss");
                    s_LastLiquidationDayGetter = GetStaticGetter(storeType, "LastLiquidationDay");

                    // ===== 契约 §6：读取路径 =====
                    s_MarketIndexField = snapshotType.GetField("MarketIndex", kPublicInstance);
                    s_IndexValueField = indexType.GetField("Value", kPublicInstance);
                    s_IndexChangePercentField = indexType.GetField("ChangePercent", kPublicInstance);

                    s_CitizenServiceFeesField = snapshotType.GetField("CitizenServiceFees", kPublicInstance);
                    s_AssetsField = snapshotType.GetField("Assets", kPublicInstance);

                    if (accountType != null)
                    {
                        s_AccountField = snapshotType.GetField("Account", kPublicInstance);
                        s_RealizedPnlField = accountType.GetField("RealizedPnl", kPublicInstance);
                    }

                    if (progressType != null)
                    {
                        s_ExchangeField = snapshotType.GetField("Exchange", kPublicInstance);
                        s_TotalTaxBonusField = progressType.GetField("TotalTaxBonus", kPublicInstance);
                    }

                    if (quoteType != null)
                    {
                        s_QuoteIdField = quoteType.GetField("Id", kPublicInstance);
                        s_QuoteSymbolField = quoteType.GetField("Symbol", kPublicInstance);
                        s_QuotePriceField = quoteType.GetField("Price", kPublicInstance);
                        s_QuoteSuspendedField = quoteType.GetField("Suspended", kPublicInstance);
                        s_QuoteIsLocalListingField = quoteType.GetField("IsLocalListing", kPublicInstance);
                        // 本地标的的**公司 id**（面板把 companyId 翻译成 assetId 时用；见 TryResolveListedAssetId）。
                        s_QuoteListedCompanyIdField = quoteType.GetField("ListedCompanyId", kPublicInstance);

                        // 市场侧强度代理（契约 §1 第 3 条）。
                        s_QuoteVolumeField = quoteType.GetField("Volume", kPublicInstance);
                        s_QuoteVolatilityField = quoteType.GetField("Volatility", kPublicInstance);
                        s_QuoteCitizenSharePercentField = quoteType.GetField("CitizenSharePercent", kPublicInstance);

                        // 风险警示与退市：显示名（已带 ST / *ST 前缀）+ 涨跌幅 + 9 个风险字段。
                        s_QuoteDisplayNameField = quoteType.GetField("DisplayName", kPublicInstance);
                        s_QuoteChangePercentField = quoteType.GetField("ChangePercent", kPublicInstance);
                        s_QuoteRiskStateField = quoteType.GetField("RiskState", kPublicInstance);
                        s_QuoteRiskStateNameField = quoteType.GetField("RiskStateName", kPublicInstance);
                        s_QuoteRiskPrefixField = quoteType.GetField("RiskPrefix", kPublicInstance);
                        s_QuoteRiskReasonField = quoteType.GetField("RiskReason", kPublicInstance);
                        s_QuoteRiskStateSinceDayField = quoteType.GetField("RiskStateSinceDay", kPublicInstance);
                        s_QuoteRiskDelistingDaysRemainingField =
                            quoteType.GetField("RiskDelistingDaysRemaining", kPublicInstance);
                        s_QuoteRiskDelistingDayIndexField =
                            quoteType.GetField("RiskDelistingDayIndex", kPublicInstance);
                        s_QuoteRiskBlocksOpeningField = quoteType.GetField("RiskBlocksOpening", kPublicInstance);
                        // 底层"已停止交易"标记（并购退市只置它、不改 RiskState）。
                        s_QuoteDelistedField = quoteType.GetField("Delisted", kPublicInstance);

                        // 股价异动预告（AbnormalMoveRules）：快照 assets[] 里**已有的** 6 个公开字段。
                        // 取不到就是 null ⇒ 预告行回落成 -1（数据不足），界面显示「—」，
                        // **绝不把读不到当成 0**（0 的含义是"再涨 0% 就到"，完全相反）。
                        // abnormalWindowDays：本组距离对应的窗口（3 一般 ±20% / 5 严重 ±60%），
                        // 取不到就回落 -1（界面按"口径未知"处理，不假装是一般异动）。
                        s_QuoteAbnormalLevelField = quoteType.GetField("AbnormalMoveLevel", kPublicInstance);
                        s_QuotePercentToUpField = quoteType.GetField("PercentToUpTrigger", kPublicInstance);
                        s_QuotePercentToDownField = quoteType.GetField("PercentToDownTrigger", kPublicInstance);
                        s_QuoteAbnormalWindowField = quoteType.GetField("AbnormalWindowDays", kPublicInstance);
                        s_QuoteForecastKindField = quoteType.GetField("ForecastTriggerKind", kPublicInstance);
                        s_QuoteLockedUntilField = quoteType.GetField("AbnormalLockedUntilDay", kPublicInstance);
                    }

                    // ===== 股价异动监管面板（只读镜像）=====
                    // 主模组快照的顶层字段 `Abnormal`（public 实例字段）+ 两个公开视图类型。
                    // 旧版主模组没有它 ⇒ 字段为 null ⇒ 界面显示"尚未接入"（不是"0 只异动"）。
                    s_AbnormalPanelField = snapshotType.GetField("Abnormal", kPublicInstance);
                    Type abnormalPanelType = assembly.GetType(kAbnormalPanelType, false);
                    if (abnormalPanelType != null)
                    {
                        s_AbnormalPanelReadyField = abnormalPanelType.GetField("Ready", kPublicInstance);
                        s_AbnormalPanelFailureField = abnormalPanelType.GetField("FailureReason", kPublicInstance);
                        s_AbnormalPanelRowsField = abnormalPanelType.GetField("Rows", kPublicInstance);
                    }

                    Type abnormalRowType = assembly.GetType(kAbnormalRowType, false);
                    if (abnormalRowType != null)
                    {
                        s_AbnormalRowAssetIdField = abnormalRowType.GetField("AssetId", kPublicInstance);
                        s_AbnormalRowSymbolField = abnormalRowType.GetField("Symbol", kPublicInstance);
                        s_AbnormalRowNameField = abnormalRowType.GetField("Name", kPublicInstance);
                        s_AbnormalRowPriceField = abnormalRowType.GetField("Price", kPublicInstance);
                        s_AbnormalRowChangePercentField = abnormalRowType.GetField("ChangePercent", kPublicInstance);
                        s_AbnormalRowDirectionField = abnormalRowType.GetField("Direction", kPublicInstance);
                        s_AbnormalRowWindowDaysField = abnormalRowType.GetField("WindowDays", kPublicInstance);
                        s_AbnormalRowDeviationField =
                            abnormalRowType.GetField("CumulativeDeviationPercent", kPublicInstance);
                        s_AbnormalRowDetectedDayField = abnormalRowType.GetField("DetectedDay", kPublicInstance);
                        s_AbnormalRowReleaseDayField = abnormalRowType.GetField("ReleaseDay", kPublicInstance);
                        s_AbnormalRowReleasedField = abnormalRowType.GetField("Released", kPublicInstance);
                        s_AbnormalRowSeverityField = abnormalRowType.GetField("Severity", kPublicInstance);
                        s_AbnormalRowTriggerField = abnormalRowType.GetField("Trigger", kPublicInstance);
                        s_AbnormalRowTurnoverField = abnormalRowType.GetField("TurnoverPercent", kPublicInstance);
                        s_AbnormalRowSuspendedField = abnormalRowType.GetField("Suspended", kPublicInstance);
                        s_AbnormalRowTitleField = abnormalRowType.GetField("AnnouncementTitle", kPublicInstance);
                        s_AbnormalRowBodyField = abnormalRowType.GetField("AnnouncementBody", kPublicInstance);
                    }

                    // ===== 风险执行日志（只读入口，可选）=====
                    // 主模组侧的 RiskActionRecord 是 public 实例字段；取不到就保持 null ⇒
                    // 日志区为空，但**不影响** risk.assets —— 旧版主模组没有这个入口。
                    s_RiskActionLog = storeType.GetMethod("RiskActionLog", kPublicStatic);
                    Type actionRecordType = assembly.GetType(kRiskActionRecordType, false);
                    if (s_RiskActionLog != null && actionRecordType != null)
                    {
                        s_ActionDayIndexField = actionRecordType.GetField("DayIndex", kPublicInstance);
                        s_ActionRevisionField = actionRecordType.GetField("Revision", kPublicInstance);
                        s_ActionAssetIdField = actionRecordType.GetField("AssetId", kPublicInstance);
                        s_ActionSymbolField = actionRecordType.GetField("Symbol", kPublicInstance);
                        s_ActionCodeField = actionRecordType.GetField("Action", kPublicInstance);
                        s_ActionFromStateField = actionRecordType.GetField("FromState", kPublicInstance);
                        s_ActionToStateField = actionRecordType.GetField("ToState", kPublicInstance);
                        s_ActionReasonField = actionRecordType.GetField("Reason", kPublicInstance);
                        s_ActionManualField = actionRecordType.GetField("Manual", kPublicInstance);
                    }

                    // ===== 风险警示与退市：玩家操作（5 个 public static bool 方法）=====
                    // 全部带 `out string error`；用 InvokeBoolWithError 反射调用。
                    // 取不到就保持 null ⇒ 界面隐藏按钮并显示"需要主模组"。
                    s_ImplementSt = FindRiskMethod(storeType, "ImplementSt", 3);
                    s_ImplementStarSt = FindRiskMethod(storeType, "ImplementStarSt", 3);
                    s_ForceDelist = FindRiskMethod(storeType, "ForceDelist", 3);
                    s_RemoveRiskWarning = FindRiskMethod(storeType, "RemoveRiskWarning", 4);
                    s_ApproveRestructuringListing = FindRiskMethod(storeType, "ApproveRestructuringListing", 5);

                    // ✅ 只有走到这里才算"解析成功"，此时才锁存（后续 tick 不再重复反射）。
                    s_Resolved = true;
                    return;
                }

                // 没有任何同名程序集：主模组可能还没加载（或玩家没装）⇒ 不锁存，下次重试。
                NoteResolveFailure("AppDomain 中找不到程序集 " + kMainAssembly
                    + "（要读的入口：" + kStoreType + ".BuildSnapshot()，public static, 0 参数）");
            }
            catch (Exception exception)
            {
                // 反射本身抛异常也**不能静默**：把要找的目标一起写进日志。
                NoteResolveFailure("解析 " + kStoreType + ".BuildSnapshot() 时抛异常：" + RootMessage(exception));
            }
        }

        /// <summary>
        /// 解析失败的 WARN（同一条原因只打一次，原因变化立刻再打）。
        ///
        /// 为什么必须打：旧实现的 catch 里只有 <c>InfoThrottled</c>，且失败后
        /// <c>s_Resolved</c> 已经置 true ⇒ 桥接永久死掉、日志里一个字都没有，
        /// 玩家只能看到"需要主模组"，我们只能靠猜。现在失败一定留下"要找什么"的证据。
        /// </summary>
        private static void NoteResolveFailure(string reason)
        {
            if (s_ResolveFailureLogged && string.Equals(s_LastFailure, "resolve|" + reason, StringComparison.Ordinal))
            {
                return;
            }

            s_ResolveFailureLogged = true;
            NoteBridgeFailure("resolve", reason);
        }
    }

    /// <summary>一次性读回的主模组监管相关量（契约 §6）。</summary>
    internal struct RegulatorData
    {
        public bool Ready;
        public double RealizedPnl;
        public double TaxBonus;
        public double ServiceFees;
        public double CollectedTotal;
        public int ListedCompanyCount;

        /// <summary>契约 §八：交易时段闸门状态（0=不限时段 1=交易中 2=午间休市 3=已收盘 4=周末休市 5=尚未开盘）。</summary>
        public int TradingSessionState;

        /// <summary>契约 §八：交易时段状态文案。</summary>
        public string TradingSessionLabel;

        /// <summary>契约 §八：下一次开盘时间（已开盘为空串）。</summary>
        public string TradingSessionNextOpen;

        /// <summary>契约 §八 v1.1：时段限制开关当前态（用于渲染切换按钮）。</summary>
        public bool TradingSessionEnabled;

        /// <summary>契约 §八 v1.1：「周末休市」开关当前态（与时段限制是两个独立开关）。</summary>
        public bool CloseOnWeekends;
    }

    /// <summary>
    /// 金融法规嫌疑度模型需要的**市场侧强度代理**（FINANCIAL_LAW-CONTRACT §1）。
    /// 全部来自主模组快照，读不到时保持 0（安全降级）。
    /// </summary>
    internal struct LawMarketSignals
    {
        /// <summary>全市场当日成交量合计。</summary>
        public double Volume;

        /// <summary>全市场平均波动率（0.25 = 25%）。</summary>
        public double Volatility;

        /// <summary>市民持仓集中度 0..1（最高单一标的占市民持仓市值的比例）。</summary>
        public double Concentration;
    }
}
