using System;
using System.Collections.Generic;

namespace FinanceExchange.ExchangeExtension.Domain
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

        public RegulationSnapshot()
        {
            statusMessage = string.Empty;
            inflation = new InflationView();
            regulator = new RegulatorView();
            policies = new List<PolicyView>();
            listings = new ListingsView();
            law = new LawView();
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
        /// <summary>
        /// 闸门状态（0=不限时段 1=交易中 2=午间休市 3=已收盘 5=尚未开盘）。
        ///
        /// **4 = 周末休市 是遗留值**：v0.5.5 起主模组不再下发 4（周末照常交易）。
        /// </summary>
        public int tradingSessionState;

        /// <summary>状态文案，如「交易中：上午盘（至 11:30）」「非交易时段：已收盘（下次开盘 明日 09:15）」。**不再有"周末休市"**。</summary>
        public string tradingSessionLabel;

        /// <summary>下一次开盘时间（已开盘为空串）。</summary>
        public string tradingSessionNextOpen;

        /// <summary>契约 §八 v1.1：时段限制开关当前态（渲染切换按钮用）。</summary>
        public bool tradingSessionEnabled;

        /// <summary>**遗留键**：v0.5.5 起「周末休市」已取消，主模组恒下发 false，界面不再据此显示任何"周末"文案。</summary>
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

        // ===== 契约 §5-R1：两套熔断互通 =====
        /// <summary>
        /// **主模组**的熔断态（`ExchangeStore.IsMarketHalted`）——
        /// 与 <see cref="circuitBroken"/>（本子项目的指数跌幅熔断）是两套独立开关。
        /// </summary>
        public bool mainMarketHalted;

        /// <summary>主模组熔断原因（主模组未熔断时为空串）。</summary>
        public string mainHaltReason;

        /// <summary>
        /// 展示口径：**任一为真**（见 `MarketHaltRules.IsHaltedForDisplay`）。
        /// 界面只读这一个布尔决定显不显示"熔断中"，避免"主模组熔断、面板显示正常"。
        /// </summary>
        public bool haltActive;

        public RegulatorView()
        {
            priceLimitPercent = RegulationState.kDefaultPriceLimitPercent;
            leverageCap = RegulationState.kDefaultLeverageCap;
            stampDutyPercent = RegulationState.kDefaultStampDutyPercent;
            circuitBreakerThreshold = RegulationState.kDefaultCircuitBreakerThreshold;
            circuitBrokenUntilDay = -1;
            mainHaltReason = string.Empty;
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
}
