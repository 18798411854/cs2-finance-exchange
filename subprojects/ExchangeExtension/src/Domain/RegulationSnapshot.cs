using System;
using System.Collections.Generic;

namespace ExchangeExtension.Domain
{
    /// <summary>
    /// 推送给界面的监管快照。**字段名是冻结契约**（REGULATION-CONTRACT.md §2），
    /// 必须与 ui\src\extension\types.ts 里的 `RegulationSnapshot` 完全一致，
    /// 且 JSON 字段名由 <c>ExtensionSnapshotWriter</c> 逐字写出。
    ///
    /// 数值一律以 double 原样输出，几位小数由界面决定（cohtml 下禁止 toLocaleString）。
    /// </summary>
    [Serializable]
    public sealed class RegulationSnapshot
    {
        public int revision;
        public string statusMessage;

        /// <summary>监管面板小窗口模式（契约 §十六 v2.1）。</summary>
        public bool panelCompact;
        public InflationView inflation;
        public RegulatorView regulator;
        public List<PolicyView> policies;
        public ListingsView listings;

        /// <summary>金融法规与投机倒把执法视图（FINANCIAL_LAW-CONTRACT §3）。</summary>
        public LawView law;

        /// <summary>
        /// 风险警示与退市视图（参照上交所/深交所《股票上市规则》第九章）。
        /// 数据**只读来自主模组**（本子项目不保存任何风险状态 ⇒ 不可能与主模组不一致）。
        /// </summary>
        public RiskWarningView risk;

        /// <summary>
        /// 股价异动监管视图（顶层键 `abnormal`）——**只读镜像**自主模组快照的 `Abnormal` 面板。
        ///
        /// 为什么以前这个键一直缺席：`AbnormalTab.tsx` 早就按本契约写好了界面
        /// （docs\ABNORMAL-TAB-CONTRACT.md），但**子项目的 writer 从来没写出这一节**，
        /// 于是页签永远停在"异动监管数据尚未接入"。主模组这一侧其实早就实现了
        /// （`FinanceExchange.Domain.ExchangeSnapshot.Abnormal` + ExchangeStore.BuildAbnormalPanel），
        /// 差的就是这里的一次反射转发 —— 主模组**一个键都不用加**。
        /// </summary>
        public AbnormalView abnormal;

        /// <summary>
        /// 异动**预告**视图（顶层键 `abnormalForecast`）：再涨 / 再跌多少个百分点触发异动。
        ///
        /// 数据源是主模组快照 `assets[]` 的 6 个公开字段
        /// （AbnormalMoveLevel / PercentToUpTrigger / PercentToDownTrigger /
        /// **AbnormalWindowDays** / ForecastTriggerKind / AbnormalLockedUntilDay）。
        /// 前 5 个本来就存在；`abnormalWindowDays` 是本线为"区分一般 / 严重口径"
        /// **新增的 1 个每标的键**（主模组其余逻辑零改动）。
        /// </summary>
        public AbnormalForecastView abnormalForecast;

        public RegulationSnapshot()
        {
            statusMessage = string.Empty;
            inflation = new InflationView();
            regulator = new RegulatorView();
            policies = new List<PolicyView>();
            listings = new ListingsView();
            law = new LawView();
            risk = new RiskWarningView();
            abnormal = new AbnormalView();
            abnormalForecast = new AbnormalForecastView();
        }
    }

    /// <summary>
    /// 一行「风险警示与退市」标的（只读镜像自主模组快照的 assets 数组）。
    /// </summary>
    [Serializable]
    public sealed class RiskAssetView
    {
        public string assetId;
        public string symbol;

        /// <summary>显示名（**已带 ST / *ST 前缀**，主模组负责拼）。</summary>
        public string name;

        public double price;
        public double changePercent;

        /// <summary>风险状态：0 正常 / 1 ST / 2 *ST / 3 退市整理期 / 4 终止上市。</summary>
        public int state;

        /// <summary>
        /// 主模组底层的「**已停止交易**」标记（<c>AssetQuote.Delisted</c>，只读镜像）。
        ///
        /// 它和 <see cref="state"/> 是**两套**标记，缺一不可：
        ///   · 并购吸收（主模组 <c>ApproveMerger</c>）只置 <c>Delisted = true</c>，
        ///     <c>RiskState</c> 仍是 0（主模组 <c>SettleRiskWarning</c> 显式跳过这类标的），
        ///     所以它**永远**不会走到第 4 档；
        ///   · 整理期届满（<c>ApplyRiskStateLocked(Delisted)</c>）两者同时置位。
        /// 本字段就是为了让界面能看见第一种情况 —— 少了它，被并购退市的公司会一直显示「正常上市」。
        /// </summary>
        public bool delisted;

        /// <summary>
        /// **展示用**状态（0..4）：<see cref="delisted"/> 为 true 时一律折算成 4（已退市）。
        ///
        /// 由领域层 <see cref="RiskMirrorRules.DisplayState"/> 算出，界面**不重算** ——
        /// 否则 (Delisted=true, RiskState=0) 会在界面侧被统计进「正常」。
        /// </summary>
        public int displayState;

        /// <summary>
        /// 是否「被并购退市」：<see cref="delisted"/> 为 true 而 <see cref="state"/> 不是 4。
        /// 界面据此把标签写成「已退市（被并购）」，与整理期届满的「终止上市」区分。
        /// </summary>
        public bool mergerDelisted;

        /// <summary>
        /// 该行**真正打得动**的操作按钮代码（顺序即渲染顺序）：
        /// <c>st</c> / <c>starSt</c> / <c>delist</c> / <c>removeWarning</c> / <c>restructure</c>。
        ///
        /// 由 <see cref="RiskMirrorRules.VisibleActionCodes"/> 按状态算出：已退市 / 整理期
        /// 只剩 <c>restructure</c>（其余都会被主模组拒绝 ⇒ 不给玩家死按钮）。
        /// </summary>
        public List<string> visibleActions;

        /// <summary>状态中文名。</summary>
        public string stateName;

        /// <summary>名称前缀（"" / "ST" / "*ST"）。</summary>
        public string prefix;

        /// <summary>最近一次状态变更原因。</summary>
        public string reason;

        /// <summary>进入当前状态的游戏日（-1 = 从未变更）。</summary>
        public int sinceDay;

        /// <summary>整理期剩余交易日数（不在整理期 = 0）。</summary>
        public int delistingDaysRemaining;

        /// <summary>整理期已走过的交易日数（不在整理期 = 0）。</summary>
        public int delistingDayIndex;

        /// <summary>是否禁止新开仓（整理期 / 终止上市）。</summary>
        public bool blocksOpening;

        public RiskAssetView()
        {
            assetId = string.Empty;
            symbol = string.Empty;
            name = string.Empty;
            stateName = string.Empty;
            prefix = string.Empty;
            reason = string.Empty;
            sinceDay = -1;
            delisted = false;
            displayState = RiskMirrorRules.kStateNormal;
            mergerDelisted = false;
            visibleActions = new List<string>();
        }
    }

    /// <summary>
    /// 一条**风险执行日志**（只读镜像自主模组的 `ExchangeStore.RiskActionLog()`）。
    ///
    /// 主模组保留最近 200 条；桥接只镜像最新的 <c>kMaxActionRows</c> 条（界面用不到更多），
    /// 顺序为**由新到旧**，界面直接按数组顺序渲染即可。
    /// </summary>
    [Serializable]
    public sealed class RiskActionEntryView
    {
        /// <summary>执行时的游戏日。</summary>
        public int dayIndex;

        /// <summary>执行时的市场 revision。</summary>
        public int revision;

        /// <summary>标的 id（界面用它到 assets[] 里回查名称）。</summary>
        public string assetId;

        /// <summary>交易代码。</summary>
        public string symbol;

        /// <summary>操作代码：st / starSt / delist / removeWarning / restructuring / terminateListing / autoEscalate。</summary>
        public string action;

        /// <summary>操作前状态（0 正常 / 1 ST / 2 *ST / 3 整理期 / 4 终止上市）。</summary>
        public int fromState;

        /// <summary>操作后状态。</summary>
        public int toState;

        /// <summary>原因说明（玩家可留空）。</summary>
        public string reason;

        /// <summary>是否玩家手动操作（false = 每日结算自动判定）。</summary>
        public bool manual;

        public RiskActionEntryView()
        {
            assetId = string.Empty;
            symbol = string.Empty;
            action = string.Empty;
            reason = string.Empty;
        }
    }

    /// <summary>
    /// 风险警示与退市视图（REGULATION-CONTRACT §2 的 `risk`）。
    ///
    /// **诚实口径**：这是主模组监管状态的只读镜像。本子项目不落盘任何风险状态 ——
    /// 所有写操作（实施 ST / *ST / 强制退市 / 摘帽 / 批准重组）都通过反射调用主模组的
    /// 公开方法，成功与否由主模组的返回值决定，界面只显示结果。
    /// </summary>
    [Serializable]
    public sealed class RiskWarningView
    {
        /// <summary>主模组是否已连接（false ⇒ 界面显示"需要主模组"，并**隐藏操作按钮**）。</summary>
        public bool bridgeReady;

        /// <summary>
        /// **主模组已加载、但读取失败**（false 且 bridgeReady=false ⇒ 主模组根本没加载）。
        ///
        /// 为什么必须和 <see cref="bridgeReady"/> 分开：这两件事玩家看到的文案完全不同 ——
        /// "没装主模组"该让玩家去装，而"装了但读不到"是本模组的 bug，需要报出具体原因。
        /// 以前只有一个 bridgeReady，两种故障被压成同一句"需要主模组"，等于把 bug 藏起来。
        /// </summary>
        public bool readFailed;

        /// <summary>读取失败的具体原因（空串 = 没失败）。例如
        /// <c>FinanceExchange.Domain.ExchangeStore.BuildSnapshot() 抛异常：…</c>。</summary>
        public string failureReason;

        /// <summary>当前处于 ST / *ST 的标的数。</summary>
        public int warningCount;

        /// <summary>当前处于退市整理期的标的数。</summary>
        public int delistingCount;

        /// <summary>当前处于终止上市的标的数（含并购退市的标的）。</summary>
        public int delistedCount;

        /// <summary>最近一次操作的结果文案（空串 = 无）。</summary>
        public string message;

        /// <summary>全部股票的状态行（含正常上市 ⇒ 界面才能对任意标的实施 ST）。</summary>
        public List<RiskAssetView> assets;

        /// <summary>
        /// 风险执行日志（只读镜像自主模组的 <c>ExchangeStore.RiskActionLog()</c>）。
        ///
        /// 顺序**由新到旧**（主模组内部是旧→新，桥接反转），最多 <see cref="kMaxActionRows"/> 条；
        /// 界面直接按数组顺序渲染即可，不需要再排序。
        /// </summary>
        public List<RiskActionEntryView> actions;

        /// <summary>最多镜像多少条日志（主模组保留 200 条；界面最多显示一屏，多了只是白传）。</summary>
        public const int kMaxActionRows = 40;

        public RiskWarningView()
        {
            message = string.Empty;
            failureReason = string.Empty;
            assets = new List<RiskAssetView>();
            actions = new List<RiskActionEntryView>();
        }
    }

    /// <summary>
    /// 通胀视图（契约 §2 的 `inflation`）。
    /// **口径提醒**：这是「本模组自身注入资金」的度量，不是游戏原生通胀，
    /// 界面必须如实标注。
    /// </summary>
    [Serializable]
    public sealed class InflationView
    {
        /// <summary>通胀指数，100 = 基准，&gt;100 表示通胀。</summary>
        public double index;

        /// <summary>0..100 压力条。</summary>
        public double pressure;

        /// <summary>累计流入（本模组付给玩家的钱，只累加正向增量）。</summary>
        public double injected;

        /// <summary>累计回笼（税收等）。</summary>
        public double drained;

        /// <summary>净流动性 = injected − drained。</summary>
        public double net;

        /// <summary>已本地化的等级文案：温和 / 偏高 / 严重 / 恶性。</summary>
        public string level;

        public InflationView()
        {
            index = 100d;
            level = "温和";
        }
    }

    /// <summary>一条停牌记录（契约 §2 的 `regulator.suspended[]`）。</summary>
    [Serializable]
    public sealed class SuspendedAssetView
    {
        public string assetId;
        public string symbol;
        public string reason;
        public int dayIndex;

        public SuspendedAssetView()
        {
            assetId = string.Empty;
            symbol = string.Empty;
            reason = string.Empty;
        }
    }

    /// <summary>监管参数视图（契约 §2 的 `regulator`）。</summary>
    [Serializable]
    public sealed class RegulatorView
    {
        public double priceLimitPercent;
        public double leverageCap;
        public double stampDutyPercent;

        /// <summary>触发熔断的指数跌幅（%，正数表示跌幅）。</summary>
        public double circuitBreakerThreshold;

        public bool circuitBroken;

        /// <summary>熔断解除的游戏日；未熔断为 -1。</summary>
        public int circuitBrokenUntilDay;

        public int suspendedCount;
        public List<SuspendedAssetView> suspended;

        // ===== 契约 §八：交易时段（主模组闸门状态的只读同步）=====
        /// <summary>闸门状态（0=不限时段 1=交易中 2=午间休市 3=已收盘 4=周末休市 5=尚未开盘）。</summary>
        public int tradingSessionState;

        /// <summary>状态文案，如「交易中（至 11:30）」「周末休市（周一 09:15 开盘）」。</summary>
        public string tradingSessionLabel;

        /// <summary>下一次开盘时间（已开盘为空串）。</summary>
        public string tradingSessionNextOpen;

        /// <summary>契约 §八 v1.1：时段限制开关当前态（渲染切换按钮用）。</summary>
        public bool tradingSessionEnabled;

        /// <summary>契约 §八 v1.1：「周末休市」开关当前态（与时段限制是两个独立开关）。</summary>
        public bool closeOnWeekends;

        /// <summary>契约 §八 v1.1：桥接是否支持一键切换；false ⇒ 界面**隐藏按钮**。</summary>
        public bool tradingSessionToggleAvailable;

        /// <summary>累计税收。</summary>
        public double collectedTotal;

        /// <summary>异常交易警示次数。</summary>
        public int alertCount;

        /// <summary>当前生效政策数（附加信息，界面可选展示）。</summary>
        public int activePolicyCount;

        /// <summary>是否因熔断而全市场禁止开平仓。</summary>
        public bool tradingHalted;

        public RegulatorView()
        {
            priceLimitPercent = RegulationState.kDefaultPriceLimitPercent;
            leverageCap = RegulationState.kDefaultLeverageCap;
            stampDutyPercent = RegulationState.kDefaultStampDutyPercent;
            circuitBreakerThreshold = RegulationState.kDefaultCircuitBreakerThreshold;
            circuitBrokenUntilDay = -1;
            suspended = new List<SuspendedAssetView>();
        }
    }

    /// <summary>当前生效政策（契约 §2 的 `policies[]`）。</summary>
    [Serializable]
    public sealed class PolicyView
    {
        public string id;
        public string name;
        public string summary;
        public int remainingDays;
        public int totalDays;

        /// <summary>loose（宽松）/ tight（收紧）/ neutral。</summary>
        public string direction;

        public PolicyView()
        {
            id = string.Empty;
            name = string.Empty;
            summary = string.Empty;
            direction = PolicyDirection.Neutral;
        }
    }

    /// <summary>待审批公司（契约 §2 的 `listings.pending[]`）。</summary>
    [Serializable]
    public sealed class ListingCandidateView
    {
        public string companyId;
        public string name;
        public string sector;

        /// <summary>规模（员工容量）。</summary>
        public int scale;

        /// <summary>实际员工数。</summary>
        public int employees;

        public string suggestedSymbol;
        public double suggestedPrice;

        /// <summary>是否已达门槛。</summary>
        public bool eligible;

        /// <summary>未达门槛的原因文案。</summary>
        public string reason;

        public ListingCandidateView()
        {
            companyId = string.Empty;
            name = string.Empty;
            sector = string.Empty;
            suggestedSymbol = string.Empty;
            reason = string.Empty;
        }
    }

    /// <summary>已上市公司（契约 §2 的 `listings.listed[]`）。</summary>
    [Serializable]
    public sealed class ListingListedView
    {
        public string companyId;
        public string symbol;
        public string name;
        public int dayIndex;
        public double price;
        public double changePercent;

        public ListingListedView()
        {
            companyId = string.Empty;
            symbol = string.Empty;
            name = string.Empty;
        }
    }

    /// <summary>上市系统视图（契约 §2 的 `listings`）。</summary>
    [Serializable]
    public sealed class ListingsView
    {
        /// <summary>是否接受新股申请（政策可暂停 IPO）。</summary>
        public bool ipoOpen;

        /// <summary>规模门槛（员工数）。</summary>
        public int threshold;

        /// <summary>「一键审批」是否正在进行（界面据此显示进度）。</summary>
        public bool bulkActive;

        /// <summary>最近一次「一键审批」批准的家数。</summary>
        public int bulkApproved;

        /// <summary>最近一次「一键审批」跳过的家数（未达门槛 / 已上市 / 已驳回）。</summary>
        public int bulkSkipped;

        /// <summary>已批准但**尚未注册到主模组**的家数（进度显示用）。</summary>
        public int bulkPending;

        public List<ListingCandidateView> pending;
        public List<ListingListedView> listed;

        public ListingsView()
        {
            ipoOpen = true;
            threshold = ListingSystem.kDefaultThreshold;
            pending = new List<ListingCandidateView>();
            listed = new List<ListingListedView>();
        }
    }

    /// <summary>一条法规的展示项（FINANCIAL_LAW-CONTRACT §3 的 `law.articles[]`）。</summary>
    [Serializable]
    public sealed class LawArticleView
    {
        public string id;
        public string name;
        public string summary;
        public bool enabled;

        public LawArticleView()
        {
            id = string.Empty;
            name = string.Empty;
            summary = string.Empty;
        }
    }

    /// <summary>一条公示名单记录（FINANCIAL_LAW-CONTRACT §3 的 `law.convicted[]`）。</summary>
    [Serializable]
    public sealed class LawConvictionView
    {
        /// <summary>稳定 id（由实体 Index 派生，读档后不变）。</summary>
        public string citizenId;

        /// <summary>真实姓名，取不到则「市民 #N」。</summary>
        public string name;

        public string articleId;
        public string articleName;

        /// <summary>嫌疑度 0..100。</summary>
        public double suspicion;

        /// <summary>实际刑期（游戏日）。</summary>
        public int jailDays;

        /// <summary>实际没收金额。</summary>
        public int confiscated;

        /// <summary>判决时家庭财产。</summary>
        public int householdResources;

        /// <summary>判决游戏日。</summary>
        public int dayIndex;

        /// <summary>是否已释放。</summary>
        public bool released;

        /// <summary>事由（契约 §7）：空串 = 投机倒把；<c>"债务违约"</c> = 因债务破产死亡。</summary>
        public string cause;

        /// <summary>归因亏损 / 债务金额（仅"债务违约"记录非 0）。</summary>
        public double debtAmount;

        /// <summary>是否已死亡（"债务违约"记录恒为 true）。</summary>
        public bool deceased;

        public LawConvictionView()
        {
            citizenId = string.Empty;
            name = string.Empty;
            articleId = string.Empty;
            articleName = string.Empty;
        }
    }

    /// <summary>一套法规参数预设的展示项（契约 §4.1 的 `law.presets[]`）。</summary>
    [Serializable]
    public sealed class LawPresetView
    {
        /// <summary>loose / neutral / strict。</summary>
        public string id;

        /// <summary>已本地化的方案名（宽松 / 中性 / 严格）。</summary>
        public string name;

        public double suspicionThreshold;
        public int jailDays;
        public double confiscationPercent;

        public LawPresetView()
        {
            id = string.Empty;
            name = string.Empty;
        }
    }

    /// <summary>
    /// 金融法规视图（FINANCIAL_LAW-CONTRACT §3 的 `law`）。
    ///
    /// **诚实口径**：嫌疑度是基于家庭财产、教育程度与市场强度等**可观测代理**建模，
    /// 游戏没有逐笔市民交易记录 —— 界面必须如实标注这一点。
    /// </summary>
    [Serializable]
    public sealed class LawView
    {
        /// <summary>金融法规总开关。</summary>
        public bool enabled;

        /// <summary>专项打击进行中。</summary>
        public bool crackdownActive;

        /// <summary>投机嫌疑阈值 0..100。</summary>
        public double suspicionThreshold;

        /// <summary>基准刑期（游戏日）。</summary>
        public int jailDays;

        /// <summary>没收比例 0..100（%）。</summary>
        public double confiscationPercent;

        /// <summary>本日已审查市民数。</summary>
        public int scannedToday;

        /// <summary>累计判决人数。</summary>
        public int convictedTotal;

        /// <summary>当前在押人数。</summary>
        public int jailedNow;

        /// <summary>累计没收金额（入财政）。</summary>
        public double confiscatedTotal;

        /// <summary>上次执法游戏日；从未执法为 -1。</summary>
        public int lastSweepDay;

        // ===== 契约 §7：因债务违约死亡 =====

        /// <summary>总开关「因债务破产导致死亡」（**默认关**）。</summary>
        public bool debtDeathEnabled;

        /// <summary>今天已因债务违约死亡的人数。</summary>
        public int debtDeathsToday;

        /// <summary>累计因债务违约死亡的人数。</summary>
        public int debtDeathsTotal;

        /// <summary>聚合侧（主模组爆仓统计）是否可读；false ⇒ 界面显示"未连接"且**执法不触发**。</summary>
        public bool liquidationReady;

        /// <summary>累计爆仓次数（**全市场聚合量**，非逐市民）。</summary>
        public int liquidationCount;

        /// <summary>累计爆仓亏损（**全市场聚合量**，非逐市民）。</summary>
        public double liquidationLoss;

        public List<LawArticleView> articles;
        public List<LawConvictionView> convicted;

        /// <summary>三套参数预设（宽松 / 中性 / 严格，契约 §4.1）—— 界面按钮直接用这里的值。</summary>
        public List<LawPresetView> presets;

        public LawView()
        {
            enabled = FinancialLawState.kDefaultEnabled;
            suspicionThreshold = FinancialLawState.kDefaultSuspicionThreshold;
            jailDays = FinancialLawState.kDefaultJailDays;
            confiscationPercent = FinancialLawState.kDefaultConfiscationPercent;
            lastSweepDay = -1;
            articles = new List<LawArticleView>();
            convicted = new List<LawConvictionView>();
            presets = new List<LawPresetView>();
        }
    }

    /// <summary>
    /// 一行**股价异动**记录（顶层键 `abnormal` 的 `rows[]`）。
    ///
    /// 字段名与 subprojects\ExchangeExtension\docs\ABNORMAL-TAB-CONTRACT.md §2.2 逐字一致，
    /// 数据**只读镜像**自主模组的 `AbnormalMovePanelView.Rows`（本子项目不判定异动，
    /// 也不补任何缺失字段 ⇒ 不可能与主模组口径分叉）。
    /// </summary>
    [Serializable]
    public sealed class AbnormalMoveView
    {
        public string assetId;
        public string symbol;
        public string name;
        public double price;
        public double changePercent;

        /// <summary>方向：`up` / `down`（冻结值）。</summary>
        public string direction;

        /// <summary>观察窗口（交易日）：3 = 3 日口径，5 = 5 日严重口径。</summary>
        public int windowDays;

        /// <summary>相对指数的累计偏离（%，带符号）。</summary>
        public double cumulativeDeviationPercent;

        /// <summary>进入异动的游戏日（-1 = 未给出）。</summary>
        public int detectedDay;

        /// <summary>预期 / 实际解除日（-1 = 未给出）。</summary>
        public int releaseDay;

        /// <summary>是否已解除异动。</summary>
        public bool released;

        /// <summary>`general` / `severe`（冻结值）。</summary>
        public string severity;

        /// <summary>`deviation3` / `turnover3` / `severe5`（冻结代码）。</summary>
        public string trigger;

        /// <summary>窗口内累计换手率（%）。</summary>
        public double turnoverPercent;

        /// <summary>是否停牌核查。</summary>
        public bool suspended;

        /// <summary>公告标题（空串 = 界面自拼）。</summary>
        public string announcementTitle;

        /// <summary>公告正文（空串 = 界面用真实字段拼）。</summary>
        public string announcementBody;

        public AbnormalMoveView()
        {
            assetId = string.Empty;
            symbol = string.Empty;
            name = string.Empty;
            direction = string.Empty;
            severity = "general";
            trigger = string.Empty;
            detectedDay = -1;
            releaseDay = -1;
            announcementTitle = string.Empty;
            announcementBody = string.Empty;
        }
    }

    /// <summary>
    /// 股价异动视图（顶层键 `abnormal`）。
    ///
    /// 三态与 <see cref="RiskWarningView"/> 同款（否则两种完全不同的故障会被压成
    /// 同一句"需要主模组"，玩家报的"主模组明明装着却读不到"就是被那句话掩盖的）：
    /// <list type="number">
    /// <item><description><c>ready = false && failureReason 为空</c> ⇒ 主模组没加载；</description></item>
    /// <item><description><c>ready = false && failureReason 非空</c> ⇒ 装了但读不到（看原因）；</description></item>
    /// <item><description><c>ready = true</c> ⇒ 读取成功（rows 为空 = 当前没有异动标的）。</description></item>
    /// </list>
    /// </summary>
    [Serializable]
    public sealed class AbnormalView
    {
        /// <summary>数据链路是否就绪（主模组 `Abnormal` 面板已读到）。</summary>
        public bool ready;

        /// <summary>未就绪 / 读取失败的具体原因（空串 = 无）。界面原样显示。</summary>
        public string failureReason;

        /// <summary>异动记录（旧 → 新，与主模组同序；排序与筛选由界面现算）。</summary>
        public List<AbnormalMoveView> rows;

        public AbnormalView()
        {
            failureReason = string.Empty;
            rows = new List<AbnormalMoveView>();
        }
    }

    /// <summary>
    /// 一行**异动预告**（顶层键 `abnormalForecast` 的 `rows[]`）。
    ///
    /// 语义口径（**与主模组 AbnormalMoveThresholds 一致，界面不得自己换算**）：
    ///   · <c>percentToUpTrigger</c> = 「再涨多少个百分点触发上涨异动」；
    ///   · <c>percentToDownTrigger</c> = 「再跌多少个百分点触发下跌异动」；
    ///   · 两个值同为 <c>-1</c> ⇒ 窗口样本不足（**不编造数字**）；同为 <c>-2</c> ⇒ 已异动；
    ///   · <c>windowDays</c> = 本组距离对应的窗口（3 = 一般 ±20% / 5 = 严重 ±60%），
    ///     因为距离取的是"3 日与 5 日里更近的那个" —— 没有它界面分不清口径。
    /// </summary>
    [Serializable]
    public sealed class AbnormalForecastRowView
    {
        public string assetId;
        public string symbol;

        /// <summary>显示名（已带 ST / *ST 前缀，主模组负责拼）。</summary>
        public string name;

        public double price;
        public double changePercent;

        /// <summary>当前异动等级：0 正常 / 1 异常波动 / 2 严重异常波动。</summary>
        public int moveLevel;

        /// <summary>再涨多少百分点触发上涨异动（&gt;0 / -1 无数据 / -2 已异动）。</summary>
        public double percentToUpTrigger;

        /// <summary>再跌多少百分点触发下跌异动（&gt;0 / -1 无数据 / -2 已异动）。</summary>
        public double percentToDownTrigger;

        /// <summary>
        /// 本组距离对应的观察窗口（游戏日）：3 = 一般异动（累计偏离 ±20%）/
        /// 5 = 严重异动（±60%）/ -1 = 口径未知（主模组版本过旧或尚未算出窗口）。
        /// </summary>
        public int windowDays;

        /// <summary>预告触发类型：`none` / `deviation` / `turnover` / `triggered`。</summary>
        public string forecastTriggerKind;

        /// <summary>异动后的市民/机构卖出锁定到期日（-1 = 未锁定）。**玩家不受影响**。</summary>
        public int lockedUntilDay;

        public AbnormalForecastRowView()
        {
            assetId = string.Empty;
            symbol = string.Empty;
            name = string.Empty;
            forecastTriggerKind = string.Empty;
            windowDays = -1;
            lockedUntilDay = -1;
        }
    }

    /// <summary>
    /// 异动预告视图（顶层键 `abnormalForecast`）。三态口径与 <see cref="AbnormalView"/> 一致。
    ///
    /// 为什么单独发一节而不是塞进 `abnormal`：`abnormal` 是已异动**名单**（同一只标的
    /// 一条），预告是**每只标的**一个距离；两者行数、生命周期、失效条件都不同，
    /// 混在一个数组里会让"名单"里冒出几百只从未异动的标的。
    /// </summary>
    [Serializable]
    public sealed class AbnormalForecastView
    {
        public bool ready;
        public string failureReason;

        /// <summary>全部标的的预告行（含"太远 / 数据不足"，**过滤由界面做**）。</summary>
        public List<AbnormalForecastRowView> rows;

        public AbnormalForecastView()
        {
            failureReason = string.Empty;
            rows = new List<AbnormalForecastRowView>();
        }
    }
}
