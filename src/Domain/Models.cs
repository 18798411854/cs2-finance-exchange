using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    [Serializable]
    public enum AssetKind
    {
        Stock,
        Futures
    }

    [Serializable]
    public enum OrderSide
    {
        Long,
        Short
    }

    [Serializable]
    public enum PositionSide
    {
        Long,
        Short
    }

    [Serializable]
    public enum FillAction
    {
        Open,
        Close,
        Liquidation,
        Reset
    }

    /// <summary>
    /// 股票板块。仿 A 股的三档涨跌停制度：
    /// 主板 ±10%、风险警示股（ST）±5%、科创/创业板块 ±20%。
    ///
    /// 实现上每个标的持有一个**涨跌停倍率**（<see cref="PriceLimitRatio"/>），
    /// 实际生效幅度 = 全市场默认幅度 × 该倍率，因此监管下发一次默认值即可整体缩放，
    /// 个股仍可用 <see cref="ExchangeStore.SetAssetPriceLimitRatio"/> 单独覆盖。
    /// </summary>
    [Serializable]
    public enum Board
    {
        /// <summary>主板：默认 ±10%。</summary>
        MainBoard,
        /// <summary>风险警示股（ST）：默认 ±5%。</summary>
        RiskWarning,
        /// <summary>科创 / 创业板块：默认 ±20%。</summary>
        GrowthBoard
    }

    /// <summary>
    /// 把板块映射为涨跌停倍率（相对全市场默认幅度的倍数）。
    /// 全市场默认 10% 时恰好得到 10% / 5% / 20%。
    /// </summary>
    public static class BoardRules
    {
        public static double LimitRatio(Board board)
        {
            switch (board)
            {
                case Board.RiskWarning:
                    // ⚠️ **唯一来源**（第二轮审计 P2）：风险警示的 0.5 倍率由
                    // RiskWarningThresholds.WarningPriceLimitRatio 定义；此处原先写死 0.5d
                    // ⇒ 同一个制度有两份定义，任何一处改动都会让"按板块算"与"按 ST 算"分叉。
                    return RiskWarningThresholds.WarningPriceLimitRatio;
                case Board.GrowthBoard:
                    return 2.0d;
                default:
                    return 1.0d;
            }
        }

        public static string Describe(Board board)
        {
            switch (board)
            {
                case Board.RiskWarning:
                    return "风险警示板";
                case Board.GrowthBoard:
                    return "科创创业板";
                default:
                    return "主板";
            }
        }
    }

    [Serializable]
    public enum MarketFactor
    {
        PopulationGrowth,
        Unemployment,
        HouseholdWealth,
        CommercialIncome,
        IndustrialIncome,
        OfficeIncome,
        Tourism,
        Trade,
        FiscalBalance,
        Seasonality,

        // 以下因子对应《城市：天际线》Financial Districts 股票系统里各支股票的行情驱动。
        AirPassengers,
        CruisePassengers,
        CrimeRate,
        TrafficFlow,
        HealthLevel,
        CarCount,
        FarmingIndustry,
        ForestryIndustry,
        OilIndustry,
        OreIndustry,
        DeathcareLoad,

        /// <summary>城市教育投入（「教育基金」的行情驱动）。</summary>
        EducationLevel
    }

    /// <summary>
    /// 股票解锁条件类型。对应《城市：天际线》Financial Districts 中每支股票在
    /// 交易所界面显示的解锁要求。
    /// </summary>
    [Serializable]
    public enum UnlockKind
    {
        None,
        AirPassengers,
        CruisePassengers,
        ExchangeLevel,
        DeathcareBuildings,
        FarmingIndustry,
        ForestryIndustry,
        OilIndustry,
        OreIndustry
    }

    [Serializable]
    public sealed class CityMetrics
    {
        public int TickIndex;
        public int DayIndex;
        public long Population;
        public double UnemploymentRate;
        public double HomelessnessRate;
        public double HouseholdWealth;
        public double CommercialTaxableIncome;
        public double IndustrialTaxableIncome;
        public double OfficeTaxableIncome;
        public double TouristCount;
        public double Trade;
        public double Income;
        public double Expense;
        public long Treasury;
        public int OfficeBuildingCount;
        public double Liquidity;

        // ===== 移植《城市：天际线》股票系统后新增的城市指标 =====
        /// <summary>机场每周客运量（CS1「雀航航空」解锁条件：至少 30）。</summary>
        public double AirPassengers;
        /// <summary>邮轮每周客运量（CS1「雀悦邮轮」解锁条件：至少 50）。</summary>
        public double CruisePassengers;
        /// <summary>城市犯罪率（CS1「非常合法公司」行情驱动）。</summary>
        public double CrimeRate;
        /// <summary>市民健康水平（CS1 医疗/殡葬服务基金共用同一驱动，方向相反）。</summary>
        public double HealthLevel;
        /// <summary>城市私家车数量（CS1「油腻汽油公司」行情驱动）。</summary>
        public double PersonalCarCount;
        /// <summary>货运卡车流量（CS1「交通果冻物流」行情驱动）。</summary>
        public double CargoTruckCount;
        /// <summary>农业产业建筑数量。</summary>
        public double FarmingIndustryCount;
        /// <summary>林业产业建筑数量（CS1 解锁条件：至少 200 格）。</summary>
        public double ForestryIndustryCount;
        /// <summary>石油产业建筑数量（CS1 解锁条件：至少 200 格）。</summary>
        public double OilIndustryCount;
        /// <summary>矿石产业建筑数量（CS1 解锁条件：至少 200 格）。</summary>
        public double OreIndustryCount;
        /// <summary>殡葬设施数量（CS1 殡葬服务基金解锁条件：至少 3 座）。</summary>
        public double DeathcareBuildingCount;
        /// <summary>
        /// 受教育 / 在读市民数量（CS2 StatisticType.EducationCount）。
        /// 「教育基金」的行情驱动：教育投入上升则基金走强。
        /// </summary>
        public double EducationCount;

        /// <summary>
        /// 办公税收入（来自预算系统，单位与游戏内一致）。
        /// CS1 的证券交易所税率加成作用于半径内的金融办公楼税收，
        /// 移植后按办公税收入的比例发放，因此需要单独采集该值。
        /// </summary>
        public double OfficeTaxIncome;
        /// <summary>办公应税收入统计项（用于诊断，CS2 中可能为 0）。</summary>
        public double OfficeTaxableIncomeStat;

        /// <summary>
        /// 预算系统的月度总收入 / 总支出。
        /// CS2 的 StatisticType.Income / Expense 在部分存档中恒为 0，
        /// 因此财政状况改用预算系统（预算面板同源）的数据，量纲为月度值。
        /// </summary>
        public double BudgetMonthlyIncome;
        public double BudgetMonthlyExpense;

        /// <summary>
        /// 每个游戏月的天数（取自游戏时间系统：一年 12 个月）。
        /// 用于把预算系统的月度金额折算成日均金额。
        /// </summary>
        public double DaysPerMonth;

        /// <summary>游戏一年的天数（CS2 为 12，即每个游戏日即预算面板的一个月）。</summary>
        public double DaysPerYear;
        /// <summary>Trade 统计项的原始值，用于诊断（部分存档恒为 0）。</summary>
        /// <summary>
        /// **货运量**（卡车+火车+船+空运的货运统计之和）。
        /// ⚠️ 历史遗留字段名：过去这里是 StatisticType.Trade 的读数，而该统计项在当前采样窗口
        /// **恒为 0**（见 FinanceExchangeRuntimeSystem 的注释与 IL 证据），会让消费者静默失效。
        /// 现在它等于 <see cref=""CargoTotal""/>。
        /// </summary>
        public double RawTrade;

        /// <summary>贸易/货运数据的来源标签（诊断用；例如 "Cargo"）。</summary>
        public string TradeSource;
        /// <summary>货运总量（卡车+火车+船+飞机），在 Trade 统计项失效时作为贸易活动的替代指标。</summary>
        public double CargoTotal;

        public CityMetrics Clone()
        {
            return (CityMetrics)MemberwiseClone();
        }
    }

    [Serializable]
    public sealed class FactorWeight
    {
        public MarketFactor Factor;
        public double Weight;

        public FactorWeight(MarketFactor factor, double weight)
        {
            Factor = factor;
            Weight = weight;
        }
    }

    /// <summary>一根蜡烛（K 线）。由同一个时间桶内的若干个行情 tick 聚合成。</summary>
    [Serializable]
    public sealed class Candle
    {
        /// <summary>
        /// 这根蜡烛的起始时刻，单位 = **游戏分钟**（绝对时间：DayIndex × 1440 + 当天分钟数）。
        ///
        /// 为什么必须记时间：界面要做真实的多周期重采样（5分/15分/日/周），
        /// 只有 OHLC 而没有时间戳时，任何「周期切换」都只能按根数截断窗口，
        /// 于是所有周期看到的是同一串数据（玩家反馈的「切周期内容完全一样」）。
        /// 时间戳同时也是坐标轴刻度的唯一来源（此前轴标签只能印 1..N 的索引）。
        /// </summary>
        public double Time;
        public double Open;
        public double High;
        public double Low;
        public double Close;
        public double Volume;

        public Candle Clone()
        {
            return (Candle)MemberwiseClone();
        }
    }

    [Serializable]
    public sealed class MarketAsset
    {
        public string Id;
        public string Symbol;
        public string DisplayNameZh;
        public string DisplayNameEn;
        public AssetKind Kind;
        public double Price;
        /// <summary>基期价格（标的创建时的价格）。大盘指数用它计算各成分股的价格相对数。</summary>
        public double BasePrice;
        public double PreviousClose;
        public double SessionOpen;
        public double FairValue;
        public double Volume;
        public double OpenInterest;
        public double Volatility;
        public double Multiplier;
        public double MarginRate;
        public double Spread;
        public int ExpiryDay;
        public List<FactorWeight> Factors;

        // ===== 解锁条件（股票沿用 CS1 的解锁要求，期货恒为已解锁）=====
        public UnlockKind Unlock;
        public double UnlockThreshold;
        public string UnlockDescriptionZh;
        public string UnlockDescriptionEn;

        /// <summary>本次行情 tick 评估出的解锁状态。</summary>
        public bool Unlocked;
        /// <summary>解锁条件的当前进度值。</summary>
        public double UnlockCurrent;

        // ===== K 线（蜡烛图）与日内高低 =====
        /// <summary>本交易日最高价。</summary>
        public double SessionHigh;
        /// <summary>本交易日最低价。</summary>
        public double SessionLow;
        /// <summary>已完成的蜡烛，按时间从旧到新。</summary>
        public List<Candle> Candles;
        /// <summary>正在形成中的蜡烛（会随每个 tick 刷新收盘价）。</summary>
        public Candle FormingCandle;
        /// <summary>当前这根蜡烛已聚合的 tick 数。</summary>
        public int CandleTicks;

        // ===== 日线（K 线多周期）=====
        /// <summary>
        /// 日线蜡烛：**每游戏日一根**，按时间从旧到新，最后一根是"今天"（每个 tick 刷新）。
        ///
        /// 为什么日内序列撑不起日/周周期：日内一根 = 5 游戏分钟，一天 288 根；
        /// 若靠日内序列聚合出日线，至少要保留 288 根才够画 1 根日线，攒够一周要 2016 根。
        /// 因此日线单独按日聚合、单独截断（120 日），周线由日线再按 7 日分桶得到。
        /// </summary>
        public List<Candle> DailyCandles;
        /// <summary>上一根蜡烛使用的时刻（游戏分钟），保证时间戳严格单调递增。</summary>
        public double LastCandleTime;

        // ===== 市场冲击（大额订单推动行情）=====
        /// <summary>
        /// 市场深度：基准情形下推动价格变化 1% 所需的名义金额。
        /// 实际生效值见 <see cref="EffectiveDepth"/>（会随城市流动性放大）。
        /// </summary>
        public double Depth;
        /// <summary>本 tick 生效的市场深度（含城市流动性放大），供界面显示与冲击计算使用。</summary>
        public double EffectiveDepth;
        /// <summary>尚未回归的临时冲击（相对幅度，正 = 高于冲击前价位）。</summary>
        public double ImpactOffset;

        // ===== 总股本与市值（契约 §九 v1.3）=====
        //
        // **为什么需要它**：过去"推动价格 1% 所需的名义金额"（Depth）是一个**固定名义量**，
        // 与市值无关 ⇒ 同样一笔钱在任何价位都推动同样的**百分比** ⇒ 价格越涨、市民资金流越大、
        // 推动越猛 ⇒ 正反馈泡沫（玩家实测出现 180 万亿的报价）。
        // 引入总股本后，冲击深度取 max(Depth, Price × Shares × DepthFraction)，
        // 即**随市值增长而变深**，同样金额对大盘股的推动按比例更小。
        //
        // ⚠️ 口径：本模组的"市值"是**游戏化的近似**（价格 × 总股本），
        // 不对应真实财务口径（没有净资产/盈利/稀释等概念）。
        /// <summary>总股本（股）。旧存档缺失时为 0，由引擎按 Depth 反推补齐，绝不参与除法。</summary>
        public double Shares;

        /// <summary>
        /// 估值上界的**棘轮锚**（契约 §十二 v1.8）：当价格**已经**高于上界时，记住它进入超限时的价位，
        /// 之后只**封顶**、绝不主动压低（玩家要求"已超限的现价保持原样"）。0 表示当前未超限；
        /// 读档后第一次夹取会自动重建（那时价格仍高于上界）。
        /// </summary>
        public double CeilingAnchor;

        /// <summary>
        /// 设立 <see cref="CeilingAnchor"/> 的游戏日（契约 §十二 v1.9）。
        /// 锚不是永久的：每过一天，允许上限按 MarketEngine.kAnchorRelaxPerDay 向上放松，
        /// 从而"基本面改善时价格能重新上行"，同时绝不把现价往下压。
        /// </summary>
        public int CeilingAnchorDay = -1;

        /// <summary>
        /// 突发事件当前已计入价格的相对冲击（契约 §十 v1.4）。每 tick 自然消退，
        /// 与玩家下单的 <see cref=""ImpactOffset""/> 分开记账，便于到期精确回归。
        /// </summary>
        public double EventImpact;

        // ===== 行情推进诊断（契约 §十二 v1.6）=====
        // 记录**本 tick 价格变动的分项**，用于回答"今天涨的是哪一项推的"。
        /// <summary>本 tick 的基本面项（= 归一化评分 × 波动率 × 系数）。</summary>
        public double LastFundamental;
        /// <summary>本 tick 的大盘情绪项（已按该标的因子可用性缩放）。</summary>
        public double LastCityMood;
        /// <summary>本 tick 的随机噪声项。</summary>
        public double LastNoise;
        /// <summary>本 tick 的均值回归项。</summary>
        public double LastMeanReversion;
        /// <summary>本 tick 的总收益（分项之和，已夹在单 tick 上限内）。</summary>
        public double LastReturn;

        /// <summary>市值 = 现价 × 总股本。总股本缺失时返回 0（调用方需判零）。</summary>
        public double MarketCap
        {
            get
            {
                if (Shares <= 0d || Price <= 0d)
                {
                    return 0d;
                }

                return Price * Shares;
            }
        }

        /// <summary>
        /// **自由流通股本**（股）= 总股本 − 限售股。
        /// 换手率分母、市民可卖量上限都用它 —— 否则新股上市初期（70% 股本限售）
        /// 换手率会被总股本稀释成一个荒谬的小值（断言⑧）。
        /// 非新股 / 无限售股时恰好等于总股本（旧口径逐位不变）。
        /// </summary>
        public double FreeFloatShares()
        {
            return ListingRules.FreeFloatShares(Shares, RestrictedShares);
        }

        /// <summary>限售股占总股本的比例（%，0..100）。</summary>
        public double RestrictedPercent()
        {
            return ListingRules.RestrictedPercent(Shares, RestrictedShares);
        }

        /// <summary>自由流通市值 = 现价 × 自由流通股本（限售股不计入）。</summary>
        public double FreeFloatMarketCap()
        {
            if (Price <= 0d)
            {
                return 0d;
            }

            return Price * FreeFloatShares();
        }

        // ===== 市民持仓（由「全民金融」附加模组提供总量，本引擎负责分布）=====
        /// <summary>市民持有的该标的市值。</summary>
        public double CitizenHoldingValue;
        /// <summary>市民持有的该标的数量（按现价折算）。</summary>
        public double CitizenHoldingQuantity;
        /// <summary>
        /// 市民持有的**真实股数**（契约 §三十 v1.0）：单调可加可减，是 T+N 冻结与三桶分层的锚点。
        /// 目前由 CitizenHoldingValue / Price 反推，因此与 CitizenHoldingQuantity 数值一致；
        /// 但语义不同 —— 将来市民买卖会直接改它，而不再靠 EMA 漂移。
        /// </summary>
        public double CitizenHeldShares;
        /// <summary>T+N 待交割股数（契约 §三十一 v1.0）：当日新增的持仓次日才可卖。
        /// **契约 §三十四 v1.0**：本字段改为**三桶冻结量之和**的只读汇总（向后兼容 / 诊断用），
        /// 真正的冻结记账在下面三个按桶字段里。</summary>
        public double CitizenFrozenShares;
        /// <summary>可卖日 = 冻结发生日 + SettleLag（-1 表示无冻结）。
        /// **契约 §三十四 v1.0**：改为三桶里**最晚**的可卖日（无冻结时为 -1），仅供旧口径诊断读取。</summary>
        public int CitizenFrozenSettleDay = -1;
        /// <summary>上一拍的真实股数，用于计算增量（决定是否产生新的冻结）。</summary>
        public double CitizenHeldSharesPrev;

        // ===== 按桶冻结（契约 §三十四 v1.0）：散户 T+1 / 大户 T+3 / 机构 T+3 =====
        /// <summary>散户桶待交割股数。</summary>
        public double CitizenFrozenSharesRetail;
        /// <summary>大户桶待交割股数。</summary>
        public double CitizenFrozenSharesAffluent;
        /// <summary>机构桶待交割股数。</summary>
        public double CitizenFrozenSharesInstitution;
        /// <summary>散户桶可卖日（-1 = 无冻结）。</summary>
        public int CitizenFrozenSettleDayRetail = -1;
        /// <summary>大户桶可卖日（-1 = 无冻结）。</summary>
        public int CitizenFrozenSettleDayAffluent = -1;
        /// <summary>机构桶可卖日（-1 = 无冻结）。</summary>
        public int CitizenFrozenSettleDayInstitution = -1;
        // ===== 市民三桶分层（契约 §三十二 v1.0）：散户 / 大户 / 机构 =====
        /// <summary>散户桶权重（0–1）。三个桶权重之和恒为 1。</summary>
        public double CitizenRetailWeight;
        /// <summary>大户桶权重（0–1）。</summary>
        public double CitizenAffluentWeight;
        /// <summary>机构桶权重（0–1）。</summary>
        public double CitizenInstitutionWeight;

        // ===== 5% 持股锁定（"以桶代主体"的简化，口径见 BlockHolderLockRules）=====
        // 市民持仓是**聚合**的一个股数，没有逐人账本；因此把三个桶当成三个"持有人"：
        // 某桶持股 / 总股本 > 5% ⇒ 该桶 10 个游戏日内不得减持（玩家不受影响）。
        // 只新增字段，不参与任何既有算式 ⇒ 未触发的标的逐位不变。
        /// <summary>散户桶锁定到期日（-1 = 未举牌 / 已解锁）。</summary>
        public int CitizenBlockHolderLockUntilRetail = -1;
        /// <summary>大户桶锁定到期日（-1 = 未举牌 / 已解锁）。</summary>
        public int CitizenBlockHolderLockUntilAffluent = -1;
        /// <summary>机构桶锁定到期日（-1 = 未举牌 / 已解锁）。</summary>
        public int CitizenBlockHolderLockUntilInstitution = -1;
        /// <summary>散户桶是否已举牌（占比曾超过 5% 且尚未跌破）。用于"第一次举牌才起算"。</summary>
        public bool CitizenBlockHolderArmedRetail;
        /// <summary>大户桶是否已举牌。</summary>
        public bool CitizenBlockHolderArmedAffluent;
        /// <summary>机构桶是否已举牌。</summary>
        public bool CitizenBlockHolderArmedInstitution;

        /// <summary>该标的占全部市民持仓市值的百分比（所有标的合计 100%）。</summary>
        public double CitizenSharePercent;
        /// <summary>市民持仓占该标的未平仓合约市值的百分比。</summary>
        public double CitizenFloatPercent;

        // ===== 金融监管执行状态（停牌 / 涨跌停 / 本地上市）=====
        /// <summary>所属板块。决定该标的的涨跌停倍率（见 <see cref="BoardRules"/>）。</summary>
        public Board Board;

        /// <summary>
        /// **行业板块**（契约 §十 v1.4 修正）：Industry / Commerce / Services / Finance / Futures。
        ///
        /// ⚠️ 与 <see cref="Board"/> **完全不是一回事**：Board 是"上市板"（主板/风险警示板/成长板），
        /// 属于**交易制度**维度；Sector 才是"这家公司做什么生意"的**行业**维度。
        /// 突发事件里的"行业/板块作用域"匹配的是**本字段**（历史上误用 Board ⇒ 板块事件永不打中标的）。
        /// 本地上市公司默认留空（不属于任何预设行业，因而不受行业事件影响）。
        /// </summary>
        public string Sector;

        /// <summary>该标的的行业板块（永不为 null）。</summary>
        public string SectorName
        {
            get { return Sector ?? string.Empty; }
        }
        /// <summary>
        /// 涨跌停倍率（相对全市场默认幅度）。主板 1.0、风险警示股 0.5、科创创业板 2.0。
        /// 全市场默认幅度由 <see cref="ExchangeStore.SetPriceLimitPercent"/> 下发。
        ///
        /// ⚠️ **期货（<see cref="AssetKind.Futures"/>）例外**：其涨跌幅恒为 ±30%，
        /// 本倍率对期货**无效**（ST 的 0.5 与成长板的 2.0 都改不动它）。
        /// 唯一裁决点是 <see cref="PriceLimitRules.Resolve"/>。
        /// </summary>
        public double PriceLimitRatio;
        /// <summary>是否处于停牌状态。停牌期间一律拒绝开仓与平仓。</summary>
        public bool Suspended;
        /// <summary>停牌原因（供界面显示）。复牌后清空。</summary>
        public string SuspendReason;

        /// <summary>
        /// 本次停牌是否属于**异动停牌核查**（<see cref="AbnormalMoveThresholds.HaltReasonPrefix"/>）。
        ///
        /// 为什么单独一个标记而不是复用 <see cref="SuspendReason"/> 的文本匹配：
        /// 产品口径要求「停牌核查期间**平仓放行**、只禁开新仓」（减风险动作永远放行），
        /// 而监管/上市公司那条线的 <see cref="Suspended"/> 语义是"开仓与平仓都拒"。
        /// 两个语义共用一个 bool 会互相踩 —— 用本标记把"可平仓的停牌"单独标出来。
        /// 不存盘：读档后按 <see cref="AbnormalMoveStateData"/> 里的 HaltDay 重建（见 ExchangeStore）。
        /// </summary>
        public bool AbnormalHaltActive;
        /// <summary>是否为本地公司上市动态加入的标的。</summary>
        public bool IsLocalListing;
        /// <summary>本地公司上市时使用的稳定公司 id；非本地标的为空。</summary>
        public string ListedCompanyId;

        // ===== 游戏公司实体绑定（玩家核查项追加，纯新增字段）=====
        //
        // 为什么需要：`ListedCompanyId` 只是**字符串**，由扫描那一刻的 entity.Index 派生，
        // 之后没有任何东西确认那个实体还在 ⇒ 公司被拆掉后标的会永远交易下去。
        // 现在把"哪一家"记成 Entity(Index, Version) 两栏，判定规则集中在
        // `ListedCompanyLink`：版本变了 ⇒ 另一个实体（Index 复用）⇒ 停牌；
        // 连续 5 个游戏日没被扫描到 ⇒ 停牌（**都不自动退市**，由玩家决定）。
        // 旧存档没有这些字段 ⇒ 默认 -1 = **未绑定** ⇒ 不报错、不自动停牌，
        // 下次扫描命中时自动补绑（`ExchangeStore.LinkListedCompanyEntity`）。

        /// <summary>绑定的游戏公司实体 Index；-1 = 未绑定（旧存档 / 非本地标的）。</summary>
        public int ListedEntityIndex = -1;

        /// <summary>绑定的游戏公司实体 Version；-1 = 只有 Index（旧口径）或未绑定。</summary>
        public int ListedEntityVersion = -1;

        /// <summary>最近一次扫描命中该实体的游戏日；-1 = 从未命中。</summary>
        public int ListedLastSeenDay = -1;

        /// <summary>最近一次观察到的**游戏公司名**（不是显示名；玩家改名不影响它）。</summary>
        public string ListedEntityName;

        /// <summary>最近一次观察到的游戏公司行业（中文，如「办公」）；仅用于版本缺失时的兜底比对。</summary>
        public string ListedSector;

        /// <summary>玩家是否手动改过这家公司的名字；true ⇒ 游戏改名**不再覆盖**显示名。</summary>
        public bool ListedPlayerRenamed;

        /// <summary>
        /// **最近一次人工复牌的游戏日**；-1 = 从未人工复牌（玩家裁定：复牌给宽限期）。
        ///
        /// 用途：停牌计时器取 <c>max(ListedLastSeenDay, ListedResumedDay)</c>，
        /// 于是玩家手动复牌后不会"第二天又被自动停牌"，而是从复牌日重新数观察期。
        /// 必须随存档往返：否则读档后宽限期丢失，一载入就又被停。
        /// </summary>
        public int ListedResumedDay = -1;

        /// <summary>
        /// **已退市**（被并购吸收，契约 §二十四 v3.2）。
        ///
        /// 为什么需要这个独立标记（事故）：并购批准时把被收购方的 <see cref="Shares"/> 置 0
        /// 表示"退市"，但 <see cref="MarketEngine.EnsureShares"/> 把 `Shares &lt;= 0` 当作
        /// "旧存档缺字段"、每 tick 按深度**反推重建股本** ⇒ 退市在下一拍就被撤销，
        /// 单测断言的"被收购方无可交易股本"只在批准那一刻成立 ✗；
        /// 同时同一标的会被反复收购（每次都给收购方永久叠加 `target.Shares × ratio` 股本）。
        /// 现在用本标记把"从未有过股本"与"被并购退市"区分开：`Delisted == true` 时
        /// `EnsureShares` 不再反推，股本恒为 0。
        /// </summary>
        public bool Delisted;

        // ===== 风险警示与退市状态机（参照上交所/深交所规则）=====
        //
        // ⚠️ 与 <see cref="Delisted"/> 的分工（务必分清，否则会写出互相打架的两套门禁）：
        //   · <see cref="Delisted"/>   = **底层"停止交易"标记**。并购吸收（ApproveMerger）与本状态机的
        //                               "终止上市"都会置 true；行情引擎/指数/龙虎榜/下单全部只认它。
        //                               **并购的实现刻意不改**。
        //   · <see cref="RiskState"/>  = **监管语义**状态机（正常/ST/*ST/整理期/终止），负责涨跌停倍率、
        //                               名称前缀、流动性、情绪联动与界面文案。
        //   整理期（Delisting）刻意**不置** Delisted：真 A 股整理期仍可交易，只是只能卖出。
        /// <summary>风险警示与退市状态（见 <see cref="RiskWarningState"/>）。</summary>
        public RiskWarningState RiskState;

        /// <summary>进入当前状态的游戏日（-1 = 从未变更）；供界面显示"已 ST N 天"。</summary>
        public int RiskStateSinceDay = -1;

        /// <summary>最近一次状态变更的原因文案（空串 = 无）。</summary>
        public string RiskReason;

        /// <summary>自动判定最近一次命中的连续窗口长度（诊断 / 界面用）。</summary>
        public int RiskStreak;

        /// <summary>进入整理期的游戏日（-1 = 不在整理期）。</summary>
        public int DelistingStartDay = -1;

        /// <summary>整理期已走过的交易日数（0 = 整理期第 1 日）。</summary>
        public int DelistingDayIndex;

        /// <summary>
        /// 是否**无涨跌幅限制**。有两个来源，**共用这一份表达**（不新造第二套无限价机制）：
        /// <list type="bullet">
        /// <item><description>退市整理期前 N 日 —— <see cref="RiskWarningRules.IsDelistingFreePrice"/>；</description></item>
        /// <item><description><b>新股上市初期前 5 个游戏日</b> —— <see cref="ListingRules.IsNoPriceLimitGrace"/>。</description></item>
        /// </list>
        /// <see cref="EffectivePriceLimit"/> 见到 true 直接返回 0（= 不限制）。
        /// 这是干净的口径：不去篡改 PriceLimitRatio（0 会被当成"缺字段退回 1"）。
        ///
        /// ⚠️ **期货（<see cref="AssetKind.Futures"/>）不受本标记影响**：期货幅度恒 ±30%，
        /// 即使 ST / 整理期 / 新股宽限把这位置成 true，<see cref="PriceLimitRules.Resolve"/>
        /// 的期货分支仍然返回 0.30（见该方法的优先级注释）。
        ///
        /// ⚠️ 唯一写入点是 <c>ExchangeStore.SyncRiskPriceLimit</c>：它把两个来源**或**起来
        /// 再落盘，因此任何一方到期都不会误清另一方的标记（优先级见该方法注释）。
        /// </summary>
        public bool NoPriceLimit;

        // ===== 新股上市（上市初期无涨跌幅 + 限售股；参照 A 股创业板 / 科创板规则）=====
        //
        // 为什么需要这几列（盘查结论 ③）：本模组的持仓只有两本账 —— 玩家的 Position 与
        // 市民 / 机构三桶聚合，**没有"控股股东持仓"**这个概念。因此股权冻结按**落地方案 B**：
        // 把总股本的一部分标记为限售股，**不分配给任何人**（市民拿不到、玩家也买不到），
        // 到期再由 ExchangeStore.SettleListings 释放为自由流通。
        //
        // ⚠️ 限售股永远是总股本的一部分（RestrictedShares ≤ Shares），不是额外增发。
        /// <summary>
        /// **上市日**（游戏日序号）；<b>-1 = 非新股</b>（内置标的 / 旧存档 / 并购重建）。
        ///
        /// 用途：① 上市初期前 5 个游戏日不设涨跌幅（<see cref="ListingRules.IsNoPriceLimitGrace"/>）；
        /// ② 限售股解除日 = 上市日 + 15 / + 30。
        /// </summary>
        public int ListingDayIndex = -1;

        /// <summary>限售股总量（股）= 大额档 + 小额档；限售期内**不可卖出**，到期释放为自由流通。</summary>
        public double RestrictedShares;

        /// <summary>大额档限售股（控股股东 45% + 发行商 10%），30 个游戏日限售。</summary>
        public double RestrictedSharesMajor;

        /// <summary>小额档限售股（其他原始股东 15%），15 个游戏日限售。</summary>
        public double RestrictedSharesMinor;

        /// <summary>大额档解除日（-1 = 无 / 已全部解禁）。</summary>
        public int RestrictedReleaseDayMajor = -1;

        /// <summary>小额档解除日（-1 = 无 / 已全部解禁）。</summary>
        public int RestrictedReleaseDayMinor = -1;

        /// <summary>
        /// 最近一条**上市相关公告**（"新股上市：前 5 日不限涨跌幅" / "限售股解禁"）。
        /// 空串 = 无。随存档往返，界面直接显示（不自己拼"第几天"）。
        /// </summary>
        public string ListingNotice;

        // ===== 股本事件（增发 / 回购注销，见 CapitalActionRules）=====
        //
        // 与上面「新股上市」是**两条独立的线**：
        //   · 上市限售股的解除日锚在 ListingDayIndex（大额 30 日 / 小额 15 日）；
        //   · 增发限售股的解除日锚在**增发当日**（15 个游戏日），与上市日无关。
        // 因此增发限售必须用独立字段 + 独立的释放逻辑（ExchangeStore.SettleCapitalActions），
        // 不能塞进 RestrictedSharesMinor —— 那会被 SettleListings 的"上市日 + 15"提前放掉。
        /// <summary>
        /// **增发限售股**（股）：增发新股中 20% 的部分，15 个游戏日内不得卖出。
        /// ⚠️ 它是 <see cref="RestrictedShares"/> 的**组成部分**（与上市的大额 / 小额档并列），
        /// 不是额外股本：<c>RestrictedShares = Major + Minor + CapitalLocked</c>。
        /// </summary>
        public double CapitalLockedShares;

        /// <summary>增发限售的解除日（游戏日序号；-1 = 无增发限售）。</summary>
        public int CapitalLockUntilDay = -1;

        /// <summary>
        /// 最近一条**股本事件公告**（增发 / 回购注销；空串 = 无）。
        /// 与 <see cref="ListingNotice"/> **刻意分开**：那条是"上市 / 解禁"公告，
        /// 混写会互相覆盖（上市公告会把增发公告冲掉，反之亦然）。
        /// </summary>
        public string CapitalActionNotice;

        /// <summary>
        /// 风险事件注入的**一次性恐慌冲击**（0..1）。每 tick 按
        /// <c>MarketEngine.kPanicMemoryDecay</c>（0.88）衰减 ⇒ 复用既有恐慌记忆机制，不另造衰减。
        /// 只在**该标的**上生效，不进入全市场 panic 聚合（个股事件不外溢）。
        /// </summary>
        public double RiskPanicImpulse;

        /// <summary>
        /// 风险事件注入的**一次性从众冲击**（−1..+1，负 = 折价抛压 / 强制减持）。
        /// 与 <see cref="RiskPanicImpulse"/> 走同一条衰减路径。
        /// </summary>
        public double RiskHerdImpulse;

        // ===== 股价异动监管的情绪通道（AbnormalMoveRules，**独立于上面那条 ST 通道**）=====
        //
        // 为什么必须独立：ST/退市那条线已经有 RiskPanicImpulse / RiskHerdImpulse，
        // 两边若共用一个字段，异动冲击会把 ST 冲击覆盖掉（或反之），两套规则互相打架。
        // 因此：① 字段独立；② 常量独立（AbnormalMoveThresholds，不放在 RiskWarningThresholds）；
        //       ③ 衰减路径**相同**（0.88/tick，复用 kPanicMemoryDecay 的节奏，不另造曲线）。
        // 消费点：MarketEngine.EffectivePanicOf（取大）/ HerdOf（叠加）/ 每标的价压项（新增）。

        /// <summary>
        /// 异动注入的**一次性恐慌冲击**（0..1）。向下异动时写入，向上异动恒为 0。
        /// 每 tick 按 0.88 衰减；**只作用于该标的**，不进入全市场 panic 聚合（不外溢）。
        /// </summary>
        public double AbnormalPanicImpulse;

        /// <summary>
        /// 异动注入的**一次性从众冲击**（−1..+1）：向上异动 &gt; 0（追涨）、向下异动 &lt; 0（跟卖）。
        /// 与 <see cref="AbnormalPanicImpulse"/> 走同一条衰减路径。
        /// </summary>
        public double AbnormalHerdImpulse;

        // ===== 股价异动：状态镜像（权威数据在 ExchangeStore 的 AbnormalMoveStateData）=====

        /// <summary>当前异动等级（0 = 正常 / 1 = 一般 / 2 = 严重）。由日结写入。</summary>
        public int AbnormalMoveLevel;

        /// <summary>最近一次异动触发的游戏日（-1 = 从未）。</summary>
        public int AbnormalMoveSinceDay = -1;

        /// <summary>本次停牌核查的停牌日（-1 = 未处于异动停牌）；快照与平仓闸门共用。</summary>
        public int AbnormalHaltDay = -1;

        /// <summary>还需上涨多少百分点触发异动（&gt;0 / -1 无数据 / -2 已异动）。</summary>
        public double AbnormalUpTriggerPercent = AbnormalMoveThresholds.ForecastNoData;

        /// <summary>还需下跌多少百分点触发异动（&gt;0 / -1 无数据 / -2 已异动）。</summary>
        public double AbnormalDownTriggerPercent = AbnormalMoveThresholds.ForecastNoData;

        /// <summary>预告触发类型（none / deviation / turnover / triggered）。</summary>
        public string AbnormalForecastKind = AbnormalMoveForecastKind.None;

        /// <summary>
        /// 复牌抛盘的**散户目标权重下调**（0..1，只作用于散户桶），每拍按 0.88 恢复。
        /// 严重异动停牌核查结束时由 ExchangeStore 触发（<c>NoteAbnormalResumeSelloff</c>）；
        /// 只影响散户桶 ⇒ 大户/机构/玩家都不受影响。不存盘（几十拍内自然归零）。
        /// </summary>
        public double AbnormalRetailSelloff;

        // ===== 市民三桶的**分桶持仓账本**（只在异动锁定 / 复牌抛盘期间维护）=====
        // -1 = 未初始化（读它的地方要退回"聚合 × 归一化权重"）。
        // 为什么需要它：聚合持仓 + 固定权重无法表达"某一桶被锁住不动、其它桶在卖"
        //（聚合一动，按权重算出来的每一桶都会跟着动）。玩家要求"只锁大户/机构、散户照常卖"，
        // 因此必须在这两个机制生效期间维护真正的分桶量；未生效时保持 -1、走旧的聚合路径，
        // 保证无异常标的的行为**逐位一致**。
        public double CitizenHoldingValueRetail = -1d;
        public double CitizenHoldingValueAffluent = -1d;
        public double CitizenHoldingValueInstitution = -1d;

        /// <summary>
        /// 异动触发后的**市民/机构卖出锁定期**（截至该游戏日，含；-1 = 未锁定）。
        /// 玩家完全不受影响（只拦市民/机构的减仓方向）。
        /// </summary>
        public int AbnormalLockUntilDay = -1;

        /// <summary>
        /// 预告用的**窗口起点收盘价**（= 3 日窗口最早那天的收盘）。
        /// 与 <see cref="AbnormalWindowIndexReturnPercent"/> 配合，让引擎每一拍都能
        /// 用**实时价格**重算偏离值：`dev% = (Price/起点 − 1) × 100 + 指数窗口收益%`。
        /// 0 = 无数据（未采样够）。
        /// </summary>
        public double AbnormalWindowStartClose;

        /// <summary>预告用的**指数窗口收益**（%，3 日窗口）。0 = 无数据 / 平盘。</summary>
        public double AbnormalWindowIndexReturnPercent;

        /// <summary>预告用的**窗口天数**（3 或 5；0 = 无数据）。</summary>
        public int AbnormalWindowDays;

        /// <summary>
        /// **今日**累计资金净流入名义额（元）：市民真实持股变动 × 现价，逐 tick 累加，日结算后清零。
        /// 这是"没有财报系统 ⇒ 用资金流替代净利润"的**唯一数据源**（见 RiskWarningRules 注释）。
        /// </summary>
        public double RiskFlowTodayNotional;

        /// <summary>
        /// 每日资金净流入占**流通市值**的比例序列（旧 → 新，最多 <c>ExchangeStore.kRiskFlowHistoryMax</c> 日）。
        ///
        /// ⚠️ **不进存档**：与 <c>MarketEngine</c> 的 panic 记忆同口径 —— 读档后约
        /// <c>StOutflowDays</c> 个游戏日自然重建。若强行存盘，旧档缺失时会被当成"0 流出"，
        /// 反而制造"读档即可洗白 ST"的漏洞。NULL 安全（构造时初始化）。
        /// </summary>
        public List<double> RiskDailyFlowRatios;

        /// <summary>
        /// **今日**成交量累计（股）。日结算时除以 <see cref="RiskVolumeTodayTicks"/> 得到
        /// "每日每拍平均成交量" —— 这是成交量退市判定的**唯一口径**。
        ///
        /// 为什么不用日线蜡烛的 Volume：它 = 该日所有 tick 之和，因此**依赖一个游戏日有多少 tick**
        /// （实测 8 tick/日 ≈ 90 万～230 万股；真实游戏 288 tick/日 ≈ 3000 万股以上）。
        /// 用"每拍平均"才是跨节奏可比的量，否则同一个阈值在测试与游戏里表现完全不同。
        /// </summary>
        public double RiskVolumeTodaySum;

        /// <summary>今日已累计的 tick 数（分母；0 表示尚未推进）。</summary>
        public int RiskVolumeTodayTicks;

        /// <summary>
        /// 每日**每拍平均成交量**序列（旧 → 新，最多 <c>ExchangeStore.kRiskFlowHistoryMax</c> 日）。
        /// 与 <see cref="RiskDailyFlowRatios"/> 同口径：不进存档、读档后自然重建。
        /// </summary>
        public List<double> RiskDailyAvgVolumes;

        // ===== 涨跌停封单（SEALED-ORDER-DESIGN.md §二）=====
        //
        // ⚠️ 第一原则：封单**只在涨跌幅限制开启时存在**（`ExchangeStore.ActivePriceLimit > 0`
        // 且非自由市场模式）。不生效时：不创建、恒为 0、界面显示「—」，已有封单在切换瞬间
        // 全部撤销并归还冻结资金 / 持仓（判定统一用 ActivePriceLimit，不另造开关）。
        //
        // 下面的 `SealedBuy*` / `SealedSell*` 六个量是**缓存**：唯一事实来源是
        // `SealedBuyOrders` / `SealedSellOrders` 两个真实队列，由
        // `SealedOrderRules.Refresh` 在每次队列变动后回写（断言⑧核对口径）。

        /// <summary>涨停方向封单股数合计（市民 + 玩家）。</summary>
        public double SealedBuyVolume;

        /// <summary>跌停方向封单股数合计（市民 + 玩家）。</summary>
        public double SealedSellVolume;

        /// <summary>涨停封单里的市民部分（股数）。</summary>
        public double SealedBuyCitizen;

        /// <summary>涨停封单里的玩家部分（股数）。</summary>
        public double SealedBuyPlayer;

        /// <summary>跌停封单里的市民部分（股数）。</summary>
        public double SealedSellCitizen;

        /// <summary>跌停封单里的玩家部分（股数）。</summary>
        public double SealedSellPlayer;

        /// <summary>
        /// 封单所属游戏日：**当前队列里最早一笔**的挂单日（-1 = 无封单）。
        /// 跨日清理按**逐笔**的 <see cref="SealedOrder.PlacedDay"/> 判定，本字段只作展示 / 诊断。
        /// </summary>
        public int SealedDay = -1;

        /// <summary>涨停方向的真实排队（时间优先：`Seq` 升序）。</summary>
        public List<SealedOrder> SealedBuyOrders;

        /// <summary>跌停方向的真实排队（时间优先）。</summary>
        public List<SealedOrder> SealedSellOrders;

        public MarketAsset()
        {
            Factors = new List<FactorWeight>();
            Candles = new List<Candle>();
            DailyCandles = new List<Candle>();
            Unlocked = true;
            SuspendReason = string.Empty;
            ListedCompanyId = string.Empty;
            ListingNotice = string.Empty;
            PriceLimitRatio = 1d;
            RiskReason = string.Empty;
            RiskState = RiskWarningState.Normal;
            RiskStateSinceDay = -1;
            DelistingStartDay = -1;
            RiskDailyFlowRatios = new List<double>();
            RiskDailyAvgVolumes = new List<double>();
            SealedBuyOrders = new List<SealedOrder>();
            SealedSellOrders = new List<SealedOrder>();
            SealedDay = -1;
        }

        /// <summary>
        /// 实际生效的涨跌停幅度（比例，例如 0.1 表示 ±10%）。
        /// **优先级（唯一裁决点 <see cref="PriceLimitRules.Resolve"/>）**：
        /// 自由市场模式（= 0）&gt; 期货恒 ±30% &gt; 股票（新股初期无限制 &gt; ST 5% &gt; 板块 10%/20%）。
        /// 返回 &lt;= 0 表示不限制。
        /// </summary>
        public double EffectivePriceLimit(double marketDefaultLimit)
        {
            // 只做转交：真正的优先级在 PriceLimitRules.Resolve（全市场唯一一处）。
            // 期货必须绕过 NoPriceLimit 与 PriceLimitRatio，而"绕过"只能有一处，
            // 否则 ST / 板块 / 上市这三条写入口迟早各自漏一次。
            return PriceLimitRules.Resolve(Kind, NoPriceLimit, PriceLimitRatio, marketDefaultLimit);
        }

        /// <summary>涨停价（现价不得高于该值）。不限制时返回 <see cref="double.MaxValue"/>。</summary>
        public double LimitUpPrice(double marketDefaultLimit)
        {
            double limit = EffectivePriceLimit(marketDefaultLimit);
            if (limit <= 0d || PreviousClose <= 0.0001d)
            {
                return double.MaxValue;
            }

            return PreviousClose * (1d + limit);
        }

        /// <summary>跌停价（现价不得低于该值）。不限制时返回 0（价格下限另有 0.1 的保底）。</summary>
        public double LimitDownPrice(double marketDefaultLimit)
        {
            double limit = EffectivePriceLimit(marketDefaultLimit);
            if (limit <= 0d || PreviousClose <= 0.0001d)
            {
                return 0d;
            }

            return PreviousClose * (1d - limit);
        }

        /// <summary>现价是否已触及涨停。</summary>
        public bool IsLimitUp(double marketDefaultLimit)
        {
            double limitUp = LimitUpPrice(marketDefaultLimit);
            return limitUp < double.MaxValue && Price >= limitUp - 0.000001d;
        }

        /// <summary>现价是否已触及跌停。</summary>
        public bool IsLimitDown(double marketDefaultLimit)
        {
            double limitDown = LimitDownPrice(marketDefaultLimit);
            return limitDown > 0d && Price <= limitDown + 0.000001d;
        }

        /// <summary>
        /// 把现价夹在 [跌停价, 涨停价] 区间内。**这是涨跌停的本质约束**：
        /// 无论是行情引擎的自然演化、大额订单冲击还是期货换月，价格都不能越过板块限制。
        /// </summary>
        public void ClampPriceToLimit(double marketDefaultLimit)
        {
            double limitUp = LimitUpPrice(marketDefaultLimit);
            if (limitUp < double.MaxValue && Price > limitUp)
            {
                Price = limitUp;
            }

            double limitDown = LimitDownPrice(marketDefaultLimit);
            if (limitDown > 0d && Price < limitDown)
            {
                Price = limitDown;
            }
        }

        public double BestBid
        {
            get { return Math.Max(0.01d, Price * (1d - Spread * 0.5d)); }
        }

        public double BestAsk
        {
            get { return Math.Max(0.02d, Price * (1d + Spread * 0.5d)); }
        }

        public double Change
        {
            get { return Price - PreviousClose; }
        }

        public double ChangePercent
        {
            get
            {
                if (Math.Abs(PreviousClose) < 0.000001d)
                {
                    return 0d;
                }

                return Change / PreviousClose * 100d;
            }
        }
    }

    [Serializable]
    public sealed class Position
    {
        public string Id;
        public string AssetId;
        public PositionSide Side;
        public int Quantity;
        public double EntryPrice;
        public double Multiplier;
        public double Leverage;
        public double Margin;
        public int OpenedTick;
        public int OpenedDay;
        public double UnrealizedPnl;
        public double SettledPnl;

        /// <summary>
        /// 融资额（两融化）：开仓名义 × (1 − 1/杠杆)，开仓时锁定。
        /// 1x 全款仓恒为 0 ⇒ 担保比例无穷 ⇒ 不会被强平（修掉"跌 65% 全款仓也爆"的缺陷）。
        /// 老存档缺失该字段时由 <see cref="Leverage"/> 反推（见 ExchangeStore 的导入兜底）。
        /// </summary>
        public double Borrowed;

        /// <summary>欠息（现金不足付息时滚动累积）——计入负债，参与强平判定。</summary>
        public double AccruedInterest;

        /// <summary>超限仓标记：老存档里杠杆高于当前上限的仓位，只许减不许增。</summary>
        public bool OverCap;

        /// <summary>该仓是否股票仓（两融口径）；期货仓不进担保比例判定。</summary>
        public bool IsStock;

        /// <summary>大宗接单锁定的股数与到期日（-1 = 无锁定）。</summary>
        public int LockedQuantity;
        public int LockUntilDay = -1;

        public bool IsLong
        {
            get { return Side == PositionSide.Long; }
        }
    }

    [Serializable]
    public sealed class Fill
    {
        public string Id;
        public string AssetId;
        public string Symbol;
        public OrderSide Side;
        public FillAction Action;
        public int Quantity;
        public double Price;
        public double Fee;
        /// <summary>本笔成交收取的监管税收（印花税）。与 <see cref="Fee"/>（玩家手续费）分开记账。</summary>
        public double RegulatorTax;
        public double RealizedPnl;
        public int TickIndex;
        public int DayIndex;
        public string Message;
    }

    [Serializable]
    public sealed class ExchangeAccount
    {
        public double StartingCapital;
        public double Cash;
        public double MarginUsed;
        public double RealizedPnl;
        public double TotalFees;
        public double ServiceFeeIncome;
        public double CitizenServiceFees;
        public double SettledPnl;
        public double Equity;
        public double AvailableMargin;
        public double MaintenanceMargin;
        public bool MarginCall;

        /// <summary>
        /// 集合竞价 / 隔夜挂单**冻结**的保证金（设计文档 §三）。
        ///
        /// 与 `PlaceOrder` 的冻结同口径（开仓名义 × 保证金率 ÷ 杠杆，含手续费），
        /// 区别只是"还没成交"：因此**不计入 <see cref="MarginUsed"/>**（没有仓位就没有占用），
        /// 但必须从可用保证金里扣掉，否则同一笔钱能被反复用于多张挂单。
        /// 成交时解冻，再按开盘价走真正的开仓（`ExchangeStore` 的开盘撮合路径）。
        /// </summary>
        public double AuctionFrozenMargin;

        /// <summary>
        /// 涨跌停封单**冻结**的保证金（`SEALED-ORDER-DESIGN.md` §三「资金占用」）。
        ///
        /// 与 <see cref="AuctionFrozenMargin"/> 同一口径、独立记账：两者都是"还没成交"的钱，
        /// 都不进 <see cref="MarginUsed"/>，都必须从可用保证金里扣掉；分开是为了让
        /// 「集合竞价冻结」与「封单冻结」各自可核对（混在一起时面板会显示
        /// "没有挂单却冻结着 X"，玩家无法判断钱被谁拿着）。
        /// </summary>
        public double SealedFrozenMargin;

        // ===== 证券交易所进程（CS1 五级建筑）=====
        /// <summary>交易所当前等级 1..5。</summary>
        public int ExchangeLevel;
        /// <summary>累计投资收益。CS1 语义：只累计盈利，亏损不减。</summary>
        public double InvestmentGains;
        /// <summary>累计已支付的交易所维护费。</summary>
        public double TotalUpkeepPaid;
        /// <summary>累计已发放的金融办公楼税率加成。</summary>
        public double TotalTaxBonus;
    }

    /// <summary>
    /// 证券交易所进程视图，对应 CS1 可升级的证券交易所独特建筑。
    /// </summary>
    [Serializable]
    public sealed class ExchangeProgressView
    {
        public int Level;
        public string Label;
        public double InvestmentGains;
        public double GainsRequiredForNext;
        public double GainsProgress;
        public double UpgradeCost;
        public double Upkeep;
        public double TaxBonusPercent;
        public bool MaxLevel;
        public bool CanUpgrade;
        public string ServiceUnlock;
        public string UniqueUnlock;
        public double TotalUpkeepPaid;
        public double TotalTaxBonus;
    }

    [Serializable]
    public sealed class OrderRequest
    {
        public string AssetId;
        public OrderSide Side;
        public int Quantity;
        public double Leverage;
        public double LimitPrice;
    }

    [Serializable]
    public sealed class AssetQuote
    {
        public string Id;
        public string Symbol;
        public string DisplayName;
        public AssetKind Kind;
        public double Price;
        public double PreviousClose;
        public double Change;
        public double ChangePercent;
        public double Bid;
        public double Ask;
        public double Volume;
        public double OpenInterest;
        public double Volatility;
        public double Multiplier;
        public double MarginRate;
        public int ExpiryDay;
        public int DaysToExpiry;
        public int PositionQuantity;
        public PositionSide PositionSide;
        public bool HasPosition;

        // ===== 总股本 / 市值（契约 §九 v1.3）=====
        /// <summary>基期价格（用于估值上界与相对涨跌参考）。</summary>
        public double BasePrice;
        /// <summary>总股本（股）。⚠️ 本模组的市值是**游戏化近似**，不对应真实财务口径。</summary>
        public double Shares;
        /// <summary>市值 = 现价 × 总股本。</summary>
        public double MarketCap;
        /// <summary>突发事件已计入价格的相对冲击（契约 §十 v1.4）。</summary>
        public double EventImpact;

        // ===== 行情推进诊断（契约 §十二 v1.6）=====
        // 记录**本 tick 价格变动的分项**，用于回答"今天涨的是哪一项推的"。
        /// <summary>本 tick 的基本面评分（已按可用因子归一化）。</summary>
        public double LastFundamental;
        /// <summary>本 tick 的大盘情绪项（已按该标的因子可用性缩放）。</summary>
        public double LastCityMood;
        /// <summary>本 tick 的随机噪声项。</summary>
        public double LastNoise;
        /// <summary>本 tick 的均值回归项。</summary>
        public double LastMeanReversion;
        /// <summary>本 tick 的总收益（= 上式之和，已夹在单日上限内）。</summary>
        public double LastReturn;

        // ===== 金融监管执行状态（供监管面板显示）=====
        /// <summary>是否停牌。</summary>
        public bool Suspended;
        /// <summary>停牌原因；未停牌时为空字符串。</summary>
        public string SuspendReason;
        /// <summary>该标的实际生效的涨跌停幅度（%，已含板块/个股倍率）。0 表示不限制。</summary>
        public double PriceLimitPercent;
        /// <summary>涨停价；不限制时界面应显示为「无」。</summary>
        public double DailyLimitUp;
        /// <summary>跌停价；不限制时为 0。</summary>
        public double DailyLimitDown;
        /// <summary>是否为本地公司上市动态加入的标的。</summary>
        public bool IsLocalListing;

        /// <summary>
        /// **本地上市公司的 companyId**（形如 <c>COMP000123</c>）；非本地标的为空串。
        ///
        /// 为什么不复用 <see cref="Id"/>：`Id` 是**标的 id**（本地标的形如 <c>LC_COMP000123</c>，
        /// 见 <c>MarketEngine.BuildListedAssetId</c>），而附加模组的「已上市」清单是按
        /// **公司 id** 索引的 ⇒ 拿标的 id 去查永远查不到。
        /// 这是玩家可见的 bug：监管面板上本地公司的「现价」永远停在发行价
        /// （`ExchangeExtension.ExchangeBridge.RefreshListedQuotes` 用 `quote.Id` 当 companyId
        /// 回填，而 `ListingSystem.FindListed` 按 companyId 比对 ⇒ 每次都会 false）。
        /// 两栏并出、由调用方各取所需，**不再让两个 id 混用**。
        /// </summary>
        public string ListedCompanyId;

        /// <summary>
        /// **已退市**（被并购吸收，契约 §二十四 v3.5）。
        ///
        /// 界面据此把行情列表里的这一行置灰、打「已退市」角标、禁用下单按钮；
        /// 领域层同时保证它的价格冻结在最后成交价、成交量恒为 0、不进指数成分、不进龙虎榜。
        /// 没有这个键的话，前端只有 `shares == 0` 这一条线索 —— 那既可能是"退市"，
        /// 也可能是"旧存档还没反推出股本"，两者在图上的表现完全不同。
        /// </summary>
        public bool Delisted;

        // ===== 风险警示与退市（监管面板「风险警示与退市」区）=====
        //
        // ⚠️ `DisplayName` 已经**带前缀**（`ST` / `*ST`），因此界面直接显示它即可；
        // `RiskDisplaySuffix` 之外的原始名不另发（避免界面拼错前缀顺序）。
        /// <summary>风险状态（0=正常 1=ST 2=*ST 3=退市整理期 4=终止上市）。</summary>
        public int RiskState;

        /// <summary>风险状态中文名（正常上市 / 其他风险警示（ST）/ …）。</summary>
        public string RiskStateName;

        /// <summary>名称前缀（空串 / "ST" / "*ST"）—— 界面需要单独上色时用它。</summary>
        public string RiskPrefix;

        /// <summary>最近一次状态变更原因（空串 = 无）。</summary>
        public string RiskReason;

        /// <summary>进入当前状态的游戏日（-1 = 从未变更）。</summary>
        public int RiskStateSinceDay;

        /// <summary>整理期剩余交易日数（不在整理期 = 0）。</summary>
        public int RiskDelistingDaysRemaining;

        /// <summary>整理期已走过的交易日数（不在整理期 = 0）。</summary>
        public int RiskDelistingDayIndex;

        /// <summary>整理期是否已进入"±10% 限制"阶段（前 2 日无限制 ⇒ false）。</summary>
        public bool RiskDelistingLimited;

        /// <summary>是否禁止新开仓（整理期 / 终止上市；平仓仍放行）。</summary>
        public bool RiskBlocksOpening;

        // ===== 股价异动监管（AbnormalMoveRules）=====
        /// <summary>当前异动等级（0 = 正常 / 1 = 异常波动 / 2 = 严重异常波动）。</summary>
        public int AbnormalMoveLevel;

        /// <summary>最近一次异动的游戏日（-1 = 从未异动）。</summary>
        public int AbnormalMoveSinceDay;

        /// <summary>
        /// 本次**异动停牌核查**的停牌日（-1 = 未处于异动停牌）。
        /// ⚠️ 与 <see cref="Suspended"/> 组合使用：`Suspended &amp;&amp; AbnormalHaltDay &gt;= 0`
        /// 表示"可平仓的停牌核查"，纯监管停牌则是"开仓与平仓都拒"。
        /// </summary>
        public int AbnormalHaltDay;

        /// <summary>
        /// **本组距离对应的观察窗口**（游戏日）：3 = 一般异动（累计偏离 ±20%），
        /// 5 = 严重异动（累计偏离 ±60%），0 / -1 = 尚未算出（无窗口基准）。
        ///
        /// 为什么必须下发：预告的两个距离是"3 日窗口与 5 日窗口里**更近的那个**"算出来的
        /// （见 ExchangeStore.RefreshAbnormalWindowLocked），所以**同一个距离可能是 ±20% 口径，
        /// 也可能是 ±60% 口径**。没有这个键，界面只能说"再涨 X% 触发上涨异动"，
        /// 玩家无法判断"离一般异动还差 X"还是"离严重异动还差 X" —— 两种后果差别极大
        /// （严重异动要停牌核查 1 天 + 1.8 倍情绪冲击）。
        /// 每标的 1 个键。
        /// </summary>
        public int AbnormalWindowDays;

        /// <summary>还需上涨多少百分点触发异动（&gt;0 / -1 无数据 / -2 已异动）。</summary>
        public double PercentToUpTrigger;

        /// <summary>还需下跌多少百分点触发异动（&gt;0 / -1 无数据 / -2 已异动）。</summary>
        public double PercentToDownTrigger;

        /// <summary>预告触发类型（none / deviation / turnover / triggered）。</summary>
        public string ForecastTriggerKind;

        /// <summary>异动触发后的市民/机构卖出锁定到期日（-1 = 未锁定）。**玩家不受影响**。</summary>
        public int AbnormalLockedUntilDay = -1;

        // ===== 新股上市（上市初期无涨跌幅 + 限售股）=====
        //
        // 这三个概念界面**不能自己推**：
        //   · 剩余不限涨跌幅日数要用"上市日 vs 当前游戏日"，
        //   · 解除日要用"上市日 + 15 / + 30"，
        //   · 自由流通股本要用"总股本 − 限售股"。
        // 任何一处让前端重算都会与领域层口径分叉，因此逐项下发。
        /// <summary>上市初期还剩几个游戏日**不设涨跌幅限制**（0 = 已恢复限制 / 非新股）。</summary>
        public int ListingNoLimitDays;

        /// <summary>限售股总量（股）。0 = 无限售股（非新股 / 已全部解禁）。</summary>
        public double RestrictedShares;

        /// <summary>限售股占总股本的比例（%，0..100）。</summary>
        public double RestrictedPercent;

        /// <summary>**下一个**限售解除日（游戏日序号）；-1 = 已全部解禁 / 非新股。</summary>
        public int RestrictedReleaseDay;

        /// <summary>自由流通股本（股）= 总股本 − 限售股（换手率分母口径）。</summary>
        public double FreeFloatShares;

        /// <summary>最近一条上市相关公告（空串 = 无；例：第 16 天小额限售解禁）。</summary>
        public string ListingNotice;

        /// <summary>
        /// 最近一条**股本事件公告**（增发 / 回购注销；空串 = 无）。
        /// 与 <see cref="ListingNotice"/> 分开下发，界面各显示一条。
        /// </summary>
        public string CapitalActionNotice;

        // ===== 总股本硬约束（可买量）：让玩家在**下单前**就知道还能买多少 =====
        //
        // 事故：总股本 `Shares` 一直下发，但界面没有任何"还能买多少"的口径 ⇒ 玩家只能
        // 下了单才知道被拒（拒单文案里才有数字），而且过去根本没有闸门。
        // 这三项与 `ShareSupplyRules` **同源**（领域层算完直接下发），界面**不许重算**：
        // 分母口径一旦分叉，就会出现"界面说能买 100 万、下单被拒"。
        /// <summary>可买量（股，向下取整）= max(0, 总股本 − 限售股 − 市民持仓 − 玩家多头持仓)。</summary>
        public double AvailableShares;

        /// <summary>玩家在该标的上的多头持仓（股）—— 共享可买池里"玩家已占用"的那一项。</summary>
        public double HeldByPlayer;

        /// <summary>市民/机构持仓（股）—— 共享可买池里"市民已占用"的那一项。</summary>
        public double HeldByCitizens;

        // ===== 下单单位（手）+ 板块准入门槛（真实 A 股 → 游戏映射）=====
        //
        // 这两个概念界面**都不能自己推**：
        //   · 板块归属只认 `MarketAsset.Board` 枚举 —— 拿 `PriceLimitPercent == 20 / 10` 反推会把
        //     主板误判成成长板（全市场默认幅度可被监管改写，`ExchangeStore.SetPriceLimitPercent`）；
        //   · "最低买多少股"必须与下单闸门（`BoardAccessRules`）同一份算式，否则会出现
        //     "界面让你点、点下去被拒"。
        // ⚠️ 手数三项对期货下发 0（= 不适用）：期货不是股份，按既有"张/手"口径走。
        /// <summary>板块代码（main / riskWarning / growth），来自 `MarketAsset.Board` 枚举。</summary>
        public string Board;

        /// <summary>1 手的股数（股票 = 100；期货 0 = 手数规则不适用）。</summary>
        public int LotSizeShares;

        /// <summary>最低买入手数（主板/ST = 1 手、成长板 = 2 手；期货 0 = 不适用）。</summary>
        public int MinBuyLots;

        /// <summary>最低买入股数（= 手数 × 100：100 / 200；期货 0 = 不适用）。</summary>
        public int MinBuyShares;

        /// <summary>
        /// 散户（市民散户桶）能否**买入**该板块：只能买主板 / 风险警示板（ST），成长板为 false。
        /// 与 `BoardAccessRules.RetailCanBuy` 同源 —— **玩家不受该门槛约束**（玩家豁免）。
        /// </summary>
        public bool RetailCanBuy;

        // ===== 市场冲击（供界面显示与冲击成本预估）=====
        /// <summary>本 tick 生效的市场深度：推动价格 1% 所需的名义金额。</summary>
        public double DepthNotional;
        /// <summary>当前尚未回归的临时冲击（百分比，正 = 价格高于冲击前）。</summary>
        public double ImpactPercent;

        // ===== 市民持仓（供界面显示每只标的的市民持仓占比）=====
        /// <summary>市民持有的该标的市值。</summary>
        public double CitizenHoldingValue;
        /// <summary>市民持有的该标的数量。</summary>
        public double CitizenHoldingQuantity;
        /// <summary>该标的占全部市民持仓市值的百分比（合计 100%）。</summary>
        public double CitizenSharePercent;
        /// <summary>市民持仓占该标的未平仓合约市值的百分比。</summary>
        public double CitizenFloatPercent;

        /// <summary>市民持有的真实股数（契约 §三十 v1.0 / schema 2）。旧档为 0，读档后由引擎补齐。</summary>
        public double CitizenHeldShares;

        // ===== 解锁状态（供界面置灰与显示进度）=====
        public bool Unlocked;
        public string UnlockDescription;
        public double UnlockCurrent;
        public double UnlockRequired;
        public double UnlockProgress;

        // ===== K 线（蜡烛图）与日内统计 =====
        /// <summary>本交易日开盘价。</summary>
        public double SessionOpen;
        /// <summary>本交易日最高价。</summary>
        public double SessionHigh;
        /// <summary>本交易日最低价。</summary>
        public double SessionLow;
        /// <summary>
        /// 扁平的蜡烛数据，每 5 个数字为一根：[开, 高, 低, 收, 量]，按时间从旧到新。
        /// 最后一根是仍在形成中的蜡烛，因此图表会随每个行情 tick 实时刷新。
        /// </summary>
        public List<double> Candles = new List<double>();
        /// <summary>
        /// 与 <see cref="Candles"/> **一一对应**的时刻（游戏分钟），一根蜡烛一个数。
        /// 界面用它做真实重采样与时间轴刻度，不再按根数猜时间。
        /// </summary>
        public List<double> CandleTimes = new List<double>();
        /// <summary>日线（每游戏日一根）：扁平 [开, 高, 低, 收, 量]，供「日K / 周K」周期使用。</summary>
        public List<double> DailyCandles = new List<double>();
        /// <summary>与 <see cref="DailyCandles"/> 一一对应的时刻（游戏分钟，取当日 00:00）。</summary>
        public List<double> DailyCandleTimes = new List<double>();

        // ===== 涨跌停封单（SEALED-ORDER-DESIGN.md §四）=====
        // 只在涨跌幅限制生效时才有意义；不生效（自由市场 / 幅度 0）时恒为 0，
        // 界面按 `priceLimitPercent <= 0` 显示「—」而不是 0（避免误读为"有封单但为 0"）。
        /// <summary>涨停方向封单股数（市民 + 玩家合计）。</summary>
        public double SealedBuyVolume;

        /// <summary>跌停方向封单股数（市民 + 玩家合计）。</summary>
        public double SealedSellVolume;

        /// <summary>涨停封单里市民占的百分比（0..100；无封单 = 0）。玩家部分 = 100 − 它。</summary>
        public double SealedBuyCitizenPercent;

        /// <summary>跌停封单里市民占的百分比（0..100；无封单 = 0）。玩家部分 = 100 − 它。</summary>
        public double SealedSellCitizenPercent;
    }

    [Serializable]
    public sealed class PositionView
    {
        public string Id;
        public string AssetId;
        public string Symbol;
        public PositionSide Side;
        public int Quantity;
        public double EntryPrice;
        public double MarkPrice;
        public double Multiplier;
        public double Leverage;
        public double Margin;
        public double UnrealizedPnl;
        public double ReturnOnMargin;

        /// <summary>
        /// 本笔持仓里已被**平仓竞价单 / 隔夜平仓单**冻结的股数（未成交剩余量之和）。
        ///
        /// 口径：可平仓量 = <see cref="Quantity"/> − <see cref="FrozenQuantity"/>。
        /// 与 `AuctionFrozenMargin`（冻结的钱）平行：这里冻结的是**持仓**，
        /// 所以既不进可用保证金，也不允许被普通 `ClosePosition` 重复平掉。
        /// 旧版 C# 快照没有这个键 ⇒ 界面按 0 处理（= 全部可平）。
        /// </summary>
        public int FrozenQuantity;

        // ===== 两融化（方案 A）：走 ext 通道下发，不计入 401 核心键 =====
        /// <summary>该仓融资额（1x 全款仓为 0）。</summary>
        public double Borrowed;

        /// <summary>该仓欠息（现金不足付息时滚动累积，计入负债）。</summary>
        public double AccruedInterest;

        /// <summary>担保比例（%）；无负债时给 9999 哨兵值，界面显示「无负债」。</summary>
        public double CollateralRatioPercent;

        /// <summary>超限仓（老存档里杠杆高于当前上限，只减不增）。</summary>
        public bool OverCap;
    }

    [Serializable]
    public sealed class FillView
    {
        public string Id;
        public string Symbol;
        public OrderSide Side;
        public FillAction Action;
        public int Quantity;
        public double Price;
        public double Fee;
        /// <summary>本笔成交的监管税收（印花税），与 <see cref="Fee"/> 分开展示。</summary>
        public double RegulatorTax;
        public double RealizedPnl;
        public int DayIndex;
        public string Message;
    }

    [Serializable]
    public sealed class FactorView
    {
        public MarketFactor Factor;
        public string Label;
        public double Value;
        public double Impact;
    }

    /// <summary>突发事件的界面视图（契约 §十 v1.4）。</summary>
    [Serializable]
    public sealed class MarketEventView
    {
        public string Id;
        public string Name;
        /// <summary>作用域：market / asset / sector。</summary>
        public string Scope;
        /// <summary>目标（单标的 id / 板块名；全市场为空）。</summary>
        public string Target;
        /// <summary>方向：+1 利好，-1 利空。</summary>
        public int Direction;
        /// <summary>幅度（%）。</summary>
        public double MagnitudePercent;
        /// <summary>剩余时长（游戏日）。</summary>
        public int RemainingDays;
        /// <summary>当前累计影响（相对幅度，例如 0.021 = 已计入 +2.1%）。</summary>
        public double AppliedImpact;

        public MarketEventView()
        {
            Id = string.Empty;
            Name = string.Empty;
            Scope = string.Empty;
            Target = string.Empty;
        }
    }

    /// <summary>
    /// 可手动触发的突发事件目录项（契约 §十 v1.4 的**只读适配**）。
    ///
    /// 直接映射 <see cref="MarketEventCatalog"/> 的静态定义，规则只有一份
    /// （`MarketEventCatalog.All()`）：界面只拿它渲染"可选事件"按钮列表，
    /// **不复制、也不重写**任何幅度 / 时长 / 作用域逻辑。
    /// </summary>
    [Serializable]
    public sealed class MarketEventOptionView
    {
        public string Id;
        /// <summary>中文名（游戏内界面以中文为主）。</summary>
        public string Name;
        /// <summary>作用域：market / asset / sector（见 MarketEventScope）。</summary>
        public string Scope;
        /// <summary>sector 作用域的目标板块（Board 名，例如 Industry / Commerce）；其余为空。</summary>
        public string Sector;
        /// <summary>方向：+1 利好（涨），-1 利空（跌）。</summary>
        public int Direction;
        /// <summary>幅度（%）。</summary>
        public double MagnitudePercent;
        /// <summary>持续时长（游戏日）。</summary>
        public int DurationDays;
        /// <summary>一句话说明。</summary>
        public string Summary;

        public MarketEventOptionView()
        {
            Id = string.Empty;
            Name = string.Empty;
            Scope = string.Empty;
            Sector = string.Empty;
            Summary = string.Empty;
        }
    }

    /// <summary>交割记录的界面视图（契约 §十五 v2.0）。</summary>
    [Serializable]
    public sealed class SettlementRecordView
    {
        /// <summary>交割发生的游戏日。</summary>
        public int DayIndex;
        /// <summary>被强制结算的标的数。</summary>
        public int AssetCount;
        /// <summary>被结算的总名义金额。</summary>
        public double TotalNotional;
        /// <summary>对市场的净影响（%，负值 = 净卖出压价）。</summary>
        public double NetImpactPercent;
        /// <summary>玩家持仓是否受影响（恒 false，玩家豁免）。</summary>
        public bool PlayerAffected;
    }

    /// <summary>
/// 「股价异动」面板的一行（UI 契约：subprojects\ExchangeExtension\docs\ABNORMAL-TAB-CONTRACT.md）。
/// 百分比一律是**百分数**（8.42 = 8.42%），避免前端再乘 100。
/// </summary>
[Serializable]
public sealed class AbnormalMoveRowView
{
    public string AssetId;
    public string Symbol;
    public string Name;
    public double Price;
    public double ChangePercent;
    /// <summary>方向："up" / "down"（冻结值，进入异动那天的方向）。</summary>
    public string Direction;
    /// <summary>窗口天数：3（一般口径）/ 5（严重口径）。</summary>
    public int WindowDays;
    /// <summary>相对指数的累计偏离（带符号，百分数）。</summary>
    public double CumulativeDeviationPercent;
    /// <summary>进入异动的游戏日。</summary>
    public int DetectedDay;
    /// <summary>预计解除日（-1 = 未知）。停牌核查 ⇒ 停牌结束日；否则 ⇒ 卖出锁定到期日。</summary>
    public int ReleaseDay = -1;
    /// <summary>是否已解除。</summary>
    public bool Released;
    /// <summary>严重度："general" / "severe"。</summary>
    public string Severity;
    /// <summary>触发代码："deviation3" / "turnover3" / "severe5"。</summary>
    public string Trigger;
    public double TurnoverPercent;
    public bool Suspended;
    public string AnnouncementTitle;
    public string AnnouncementBody;

    public AbnormalMoveRowView()
    {
        AssetId = string.Empty;
        Symbol = string.Empty;
        Name = string.Empty;
        Direction = "up";
        Severity = "general";
        Trigger = "deviation3";
        AnnouncementTitle = string.Empty;
        AnnouncementBody = string.Empty;
    }
}

/// <summary>「股价异动」面板（顶层键 abnormal）。空 rows + ready=false 时前端显示 failureReason。</summary>
[Serializable]
public sealed class AbnormalMovePanelView
{
    public bool Ready;
    public string FailureReason;
    public List<AbnormalMoveRowView> Rows;

    public AbnormalMovePanelView()
    {
        FailureReason = string.Empty;
        Rows = new List<AbnormalMoveRowView>();
    }
}
public sealed class ExchangeSnapshot
    {
        /// <summary>股价异动面板（AbnormalMoveRules）：顶层快照键 abnormal。</summary>
        public AbnormalMovePanelView Abnormal;

        public int Revision;
        public string CityName;
        public bool IsPaused;
        public bool MarketOpen;
        /// <summary>
        /// **遗留字段（v0.5.5 起不再用于拦截任何功能）**：城市里是否有金融办公楼
        /// （= <see cref="OfficeBuildingCount"/> &gt; 0）。
        /// 玩家要求"取消必须先建交易中心/金融办公楼才能交易"之后，下单 / 市银行 / 市民贷款 /
        /// 监管 / 指数 / 集合竞价都**不再**读它；保留它只为：① 旧存档/旧 UI 兼容，
        /// ② 面板展示与诊断。新代码**不要**再拿它当门槛。
        /// </summary>
        public bool BuildingReady;
        public int OfficeBuildingCount;
        public double Liquidity;
        public double CitizenParticipation;
        public double CitizenNetFlow;
        public int ActiveCitizenTraders;
        public double CitizenServiceFees;

        // ===== 股价异动监管（AbnormalMoveRules）——快照视图 =====
        /// <summary>
        /// 异动公告列表（旧 → 新；界面「公告」区渲染它）。
        /// 权威数据在 <see cref="ExchangeStateData.AbnormalMoves"/> 的 Records，这里只是只读副本。
        /// </summary>
        public List<AbnormalMoveRecord> AbnormalMoveNotices;

        // ===== 政策评估（PolicyImpactRules，玩法建议书第一批 ②）——快照视图 =====
        /// <summary>
        /// 每项政策变更的**前后对比**（新 → 旧；界面「政策评估」区渲染它）。
        ///
        /// 只读副本，权威数据是 <see cref="ExchangeStore.ReadPolicyChanges"/> 的日志 + 现算，
        /// 不新增任何存档字段。历史不够时对应行 <see cref="PolicyImpactRow.HasVerdict"/> = false。
        /// </summary>
        public List<PolicyImpactRow> PolicyImpact;

        /// <summary>
        /// 最近一次「提议公司行动」的结果文案（第一批 ③ 收敛版）。
        /// 空字符串 = 本次存档还没提过。走 ext 通道下发（契约 B），不占核心键。
        /// </summary>
        public string LastCapitalActionStatus;

        /// <summary>最近的派息记录（旧 → 新，最多 8 条）。见 DividendRules / ExchangeStore.SettleDividends。</summary>
        public List<DividendRecord> Dividends;

        /// <summary>
        /// 并购套利（第二批 ⑦）：每份待处理要约一行。
        /// 只读展示用 —— 报价由 MergerArbitrageRules 按"期望值 × (1 − 风险折价)"算，界面不得自算。
        /// </summary>
        public List<MergerArbitrageRow> MergerArbitrage;

        /// <summary>期权持仓（0.6.9 之后的新玩法）：只读视图，数字全部由 OptionRules 算好。</summary>
        public List<OptionRow> Options;

        /// <summary>期权链报价（能买什么）：每只标的 5 档行权价 × 认购/认沽。</summary>
        public List<OptionChainRow> OptionChain;

        /// <summary>最近披露的财报（旧 → 新，最多 12 条）——界面「最近财报」卡片的数据源。</summary>
        public List<EarningsRecord> EarningsRecords;

        /// <summary>在途业绩预告（还没被财报兑现的那份）。</summary>
        public List<EarningsAssetStateData> EarningsGuidance;

        /// <summary>打新（0.7.0 之后的新玩法）：在途与最近交割的发行，只读视图。</summary>
        public List<IpoRow> IpoIssues;

        /// <summary>我的申购（wb 契约 ext.ipoSubscriptions）。</summary>
        public List<IpoSubscriptionRow> IpoSubscriptions;

        /// <summary>董事席位（玩法 A）：我的席位与配额，走 ext 通道下发（ext.directorSeat*）。</summary>
        public List<DirectorSeatRow> DirectorSeats;

        /// <summary>分批出货（玩法 B）：在途卖单，走 ext 通道下发（ext.sellPlan*）。</summary>
        public List<SellPlanRow> SellPlans;

        /// <summary>指数定投（玩法 D）：单对象，走 ext 通道下发（ext.dipPlan*）；Mode 区分单只 / 全市场。</summary>
        public DipRow Dip;

        /// <summary>大宗折价接单（玩法 C）：机构超配挂出的可接单，走 ext 通道下发（ext.blockTrade*）。</summary>
        public List<BlockTradeRow> BlockTrades;

        /// <summary>可转债（玩法 E）：走 ext 通道下发（ext.convertibleBond*）。</summary>
        public List<ConvertibleBondRow> ConvertibleBonds;

        /// <summary>基金经理（轻量版）：每只基金一行，走 ext.funds 下发。</summary>
        public List<FundRowView> Funds;

        /// <summary>基金数量上限（固定 3，前端用于禁用「创建」）。</summary>
        public int FundLimit;

        /// <summary>基金解锁的交易所等级（固定 3）。</summary>
        public int FundUnlockLevel;

        /// <summary>市民资金池是否启用（0/1）；未启用时外部申购/赎回与盈亏对冲暂停。</summary>
        public int FundPoolAvailable;

        /// <summary>
        /// A010：本城市自动存档是否已暂停（0/1）。读档失败（损坏/空档/版本过高）时持久层
        /// SuspendSaves 保护原文件，此前玩家无任何感知——进度不再写入但界面无提示。
        /// 走 ext.saveSuspended 下发；状态真源在 Game 层 ExchangePersistence，
        /// 由其 Suspend/Resume 时推送镜像（ExchangeStore.SetSaveSuspended）。
        /// </summary>
        public int SaveSuspended;

        /// <summary>
        /// **城市托底基金**：真实持有股票、按日自动买卖，走 ext.backstop* 下发。
        /// 老快照缺失 ⇒ undefined ⇒ 前端空态引导。
        /// </summary>
        public BackstopRowView Backstop;

        /// <summary>冻结合计 / 中签合计 / 在途笔数（wb 契约 totals 三键）。</summary>
        public double IpoFrozenTotal;
        public int IpoAllottedTotal;
        public int IpoPendingCount;

        // ===== 两融化（方案 A）· 走 ext 通道 =====
        /// <summary>股票杠杆上限（2.8x）。</summary>
        public double StockLeverageCap;

        /// <summary>融资年利率（%）。</summary>
        public double FinanceRatePercent;

        /// <summary>融资负债合计（各仓 Borrowed + AccruedInterest）。</summary>
        public double FinanceDebt;

        /// <summary>累计融资利息（与银行利息分账）。</summary>
        public double FinanceInterestPaid;

        /// <summary>今日已计利息。</summary>
        public double FinanceInterestToday;

        /// <summary>累计权利金收入 / 累计赔付 / 赔付缺口（审计口径）。</summary>
        public double OptionTotalPremiumIn;
        public double OptionTotalPayoutOut;
        public double OptionShortfall;

        // ===== 上市公司增发 / 回购注销（CapitalActionRules）——快照视图 =====
        /// <summary>
        /// 股本事件公告列表（旧 → 新；界面「公告」区渲染它）。
        /// 权威数据在 <see cref="ExchangeStateData.CapitalActions"/> 的 Records，这里只是只读副本。
        /// </summary>
        public List<CapitalActionRecord> CapitalActionNotices;

        // ===== 市民与机构总持仓 / 交易冻结额（契约 §三十四 v1.0，全市场聚合）=====
        // 市值口径 = 股数 × 当前价；三桶 = 散户 / 大户 / 机构，合计 = 三者之和。
        // 只做**聚合**（不逐标的），因此只增加 8 个键，不会随标的数量膨胀。
        /// <summary>散户（市民）总持仓市值。</summary>
        public double CitizenHoldingsValueRetail;
        /// <summary>大户（市民）总持仓市值。</summary>
        public double CitizenHoldingsValueAffluent;
        /// <summary>机构总持仓市值。</summary>
        public double CitizenHoldingsValueInstitution;
        /// <summary>市民 + 机构合计持仓市值。</summary>
        public double CitizenHoldingsValueTotal;
        /// <summary>散户冻结（T+1 待交割）市值。</summary>
        public double CitizenFrozenValueRetail;
        /// <summary>大户冻结（T+3 待交割）市值。</summary>
        public double CitizenFrozenValueAffluent;
        /// <summary>机构冻结（T+3 待交割）市值。</summary>
        public double CitizenFrozenValueInstitution;
        /// <summary>冻结合计市值。</summary>
        public double CitizenFrozenValueTotal;

        // ===== 5% 持股锁定（"以桶代主体"）的**聚合**状态 =====
        // 只发聚合值（不逐标的），因此键数只 +9，不会随标的数量膨胀。
        // 界面「市民与机构持仓」区据此显示"哪个桶被锁 / 还剩几天"。
        /// <summary>举牌阈值（占总股本百分比，固定 5）。</summary>
        public double BlockHolderThresholdPercent;
        /// <summary>锁定期长度（游戏日，固定 10）。</summary>
        public int BlockHolderLockDays;
        /// <summary>当前有**任意**一桶处于锁定期的标的数。</summary>
        public int BlockHolderLockedAssetCount;
        /// <summary>散户桶处于锁定期的标的数。</summary>
        public int BlockHolderRetailLockedCount;
        /// <summary>大户桶处于锁定期的标的数。</summary>
        public int BlockHolderAffluentLockedCount;
        /// <summary>机构桶处于锁定期的标的数。</summary>
        public int BlockHolderInstitutionLockedCount;
        /// <summary>散户桶锁定里剩余天数最少的那个（无锁定 = 0）。</summary>
        public int BlockHolderRetailMinRemainingDays;
        /// <summary>大户桶锁定里剩余天数最少的那个（无锁定 = 0）。</summary>
        public int BlockHolderAffluentMinRemainingDays;
        /// <summary>机构桶锁定里剩余天数最少的那个（无锁定 = 0）。</summary>
        public int BlockHolderInstitutionMinRemainingDays;

        // ===== 市民 / 机构**真实资金池**（改造 A，全市场聚合）=====
        // 13 个键：三桶现金 / 现金合计 / 三桶总资产 / 总资产合计 / 当日收入 / 当日支出 /
        // 当日净流入 / 累计手续费 / 资金池是否启用。持仓市值沿用上面既有的
        // citizenHoldingsValue* 四个键（不重复下发），因此"现金 / 持仓 / 总资产"三件套
        // 在界面上是 现金(新) + citizenHoldingsValue(旧) + 总资产(新)。
        /// <summary>散户桶现金。</summary>
        public double CitizenCashRetail;
        /// <summary>大户桶现金。</summary>
        public double CitizenCashAffluent;
        /// <summary>机构桶现金（机构实体化后 = 各家现金之和）。</summary>
        public double CitizenCashInstitution;
        /// <summary>三桶现金合计。</summary>
        public double CitizenCashTotal;
        /// <summary>散户桶总资产 = 现金 + 持仓市值。</summary>
        public double CitizenAssetsRetail;
        /// <summary>大户桶总资产 = 现金 + 持仓市值。</summary>
        public double CitizenAssetsAffluent;
        /// <summary>机构桶总资产 = 现金 + 持仓市值。</summary>
        public double CitizenAssetsInstitution;
        /// <summary>三桶总资产合计。</summary>
        public double CitizenAssetsTotal;
        /// <summary>最近一次日结算的总收入。</summary>
        public double CitizenDailyIncome;
        /// <summary>最近一次日结算的总支出（消费 / 生活成本）。</summary>
        public double CitizenDailyExpense;
        /// <summary>最近一次日结算的净流入（收入 − 支出）。</summary>
        public double CitizenDailyNetInflow;
        /// <summary>市民交易累计手续费（被系统收走的部分）。</summary>
        public double CitizenFeePaidTotal;
        /// <summary>资金池是否已启用（false ⇒ 未注资，走旧路径逐位一致）。</summary>
        public bool CitizenCashEngaged;

        // ===== 机构实体化（改造 B）——快照视图 =====
        /// <summary>
        /// 每家机构一行（name / cash / holdingsValue / totalAssets / riskAppetite / board /
        /// locked / sinceDay / id）。**只随机构数量增长**（≤ 8 家），不随标的数量增长。
        ///
        /// ⚠️ 行字段复用既有键名（id / name / cash / board），因此新增的**唯一**键只有
        /// `institutions` + holdingsValue / totalAssets / riskAppetite / locked / sinceDay。
        /// </summary>
        public List<InstitutionRowView> Institutions;
        /// <summary>
        /// **机构实体合计持仓市值** = Σ 各家的逐标的股数 × 现价（断言 B⑨ 的聚合恒等式）。
        ///
        /// 与既有的 <see cref="CitizenHoldingsValueInstitution"/>（按三桶权重折算的城市口径）
        /// **刻意分开**：后者是"机构占市民总持仓的份额"，前者是"机构实体真的持有了多少"。
        /// 两者在机构正常买入后会趋于一致，但语义不同，界面两个都显示。
        /// </summary>
        public double CitizenInstitutionEntityValue;
        /// <summary>最近一次机构增减的公告文案（"机构「X」进入市场"）。</summary>
        public string InstitutionNotice;

        public ExchangeAccount Account;
        /// <summary>
        /// 交易所账户余额（拆账）：钱包到达软上限（190 亿）之后多出来的钱。
        /// 界面口径：总资产 = <see cref="ExchangeAccount.Cash"/>（钱包）+ 本字段。
        /// </summary>
        public long ExchangeReserve;
        public List<AssetQuote> Assets;
        public List<PositionView> Positions;
        public List<FillView> Fills;
        public List<FactorView> Factors;
        public string StatusMessage;

        /// <summary>当前玩家交易手续费率，单位 %。</summary>
        public double TradingFeePercent;
        /// <summary>当前市民交易手续费率，单位 %（供界面显示）。</summary>
        public double CitizenFeePercent;
        /// <summary>证券交易所等级、升级与税率加成信息。</summary>
        public ExchangeProgressView Exchange;
        /// <summary>爆仓（强制平仓）统计。</summary>
        public LiquidationStatsView Liquidations;
        /// <summary>大盘综合指数（**仅股票**成分）。</summary>
        public MarketIndexView MarketIndex;

        /// <summary>
        /// **期货指数**（v0.6.0 新增）：与 <see cref="MarketIndex"/> 完全独立的一份指数，
        /// 成分只含期货、按**持仓量加权**、基点 1000。
        ///
        /// 为什么必须分成两份：期货没有"总股本"，用股票指数的市值/深度加权口径
        /// 等于把两种资产混在一条线里；玩家看到的是"期货涨了、大盘跟着动"的伪相关。
        /// 两者的值 / 昨收 / 除数 / 历史在存档里也各自独立（见 <see cref="ExchangeStateData"/>），
        /// 因此任何一边的成分或价格变动都不会影响另一边。
        ///
        /// 无期货成分时为哨兵值（点位 0，见 <see cref="MarketEngine.kFuturesIndexSentinelValue"/>）。
        /// </summary>
        public MarketIndexView FuturesIndex;

        // ===== 金融监管执行量（供子项目「金融监管」读取）=====
        /// <summary>累计征收的监管税收（印花税等），供子项目计算资金回笼与通胀压力。</summary>
        public double RegulatorCollectedTotal;
        /// <summary>已上市的本地公司数量。</summary>
        public int ListedCompanyCount;

        // ===== 市民贷款 + 违约拍卖（契约 §二十三 v3.0，供主模组界面读取）=====
        /// <summary>聚合贷款组合（借款人数 / 本金 / 应收利息 / 逾期数 / 回收 / 坏账 / 回收率）。</summary>
        public CitizenLoanPortfolio CitizenLoans;
        /// <summary>待处置队列（需批准模式下由玩家逐个/一键拍卖）。</summary>
        public List<PendingDisposal> PendingDisposals;
        /// <summary>最近若干次拍卖记录。</summary>
        public List<AuctionRecord> AuctionRecords;
        /// <summary>当前是否有可拍卖项（界面按钮置亮用）。</summary>
        public bool AuctionAvailable;
        /// <summary>是否处于「拍卖需玩家批准」模式。</summary>
        public bool AuctionRequireApproval;
        /// <summary>待处置笔数。</summary>
        public int AuctionPendingCount;
        /// <summary>最近一次拍卖的结果码。</summary>
        public string LastAuctionStatus;
        /// <summary>最近一次拍卖的回收金额。</summary>
        public double LastAuctionRecovered;
        /// <summary>最近一次拍卖的坏账金额。</summary>
        public double LastAuctionWriteOff;
        /// <summary>Citizen loan interest rate (percent per year) - for the bank window slider.</summary>
        public double CitizenLoanRatePercent;
        /// <summary>Citizen loan term in days - for the bank window slider.</summary>
        public int CitizenLoanTermDays;
        /// <summary>Current installment index (0 = not started).</summary>
        public int LoanInstallmentIndexNow;
        /// <summary>Total installments.</summary>
        public int LoanInstallmentTotal;
        /// <summary>Next installment due day (-1 = none).</summary>
        public int LoanNextInstallmentDayNow;
        /// <summary>Overdue days (aggregate).</summary>
        public int LoanOverdueDays;
        /// <summary>This period's amount due.</summary>
        public double LoanPeriodDue;
        /// <summary>Prepayment penalty = outstanding principal * 10%.</summary>
        public double LoanPrepaymentPenalty;
        /// <summary>Per-citizen loan book for the UI (bounded to 50 entries).</summary>
        public List<CitizenLoanEntry> CitizenLoanBook;
        /// <summary>Loan approval mode (0 = auto, 1 = player).</summary>
        public int LoanApprovalModeValue;
        /// <summary>Pending loan applications.</summary>
        public List<CitizenLoanApplication> LoanPendingApplications;
        /// <summary>Interest actually collected so far.</summary>
        public double InterestPaid;
        /// <summary>Pending loan application count.</summary>
        public int LoanPendingCount;
        /// <summary>Loan approval history.</summary>
        public List<CitizenLoanDecisionRecord> LoanApprovalHistory;
        /// <summary>Last loan approval result code.</summary>
        public string LastLoanApprovalStatus;
        /// <summary>Number of entries in the loan book.</summary>
        public int CitizenLoanBookCount;
        /// <summary>Number of assets pending auction.</summary>
        public int LoanAuctionAssetCount;
        /// <summary>Current market value of everything pending auction.</summary>
        public double LoanAuctionMarketValue;
        /// <summary>Total claim (penalty + interest + principal) pending.</summary>
        public double LoanAuctionClaim;
        /// <summary>Expected recovery (same path as the real auction).</summary>
        public double LoanAuctionExpectedRecovery;
        /// <summary>Haircut percent = (1 - expected/marketValue) * 100.</summary>
        public double LoanAuctionHaircutPercent;
        /// <summary>Coverage percent = min(expected/claim, 1) * 100.</summary>
        public double LoanAuctionCoveragePercent;

        // ===== 收购 / 并购（契约 §二十四 v3.2，供主模组界面读取）=====
        /// <summary>待审并购提案（收购方市值大者发行，必须玩家批准）。</summary>
        public List<MergerProposal> MergerProposals;
        /// <summary>已裁决的并购记录（批准/驳回）。</summary>
        public List<MergerRecord> MergerRecords;
        /// <summary>待审提案数。</summary>
        public int MergerPendingCount;
        /// <summary>是否要求玩家批准（默认 true；**绝不自动通过**）。</summary>
        public bool MergerApprovalRequired;
        /// <summary>最近一次并购操作的结果码。</summary>
        public string LastMergerStatus;

        // ===== 市银行（契约 §十八 v2.5，供主模组界面读取）=====
        /// <summary>玩家在市银行的账户（存款/借款/累计利息/逾期天数）。</summary>
        public CityBankAccount CityBank;
        /// <summary>当前存款利率（% 年化）。</summary>
        public double BankDepositRatePercent;
        /// <summary>当前借款利率（% 年化，含逾期惩罚）。</summary>
        public double BankLoanRatePercent;
        /// <summary>剩余授信额度。</summary>
        public double BankAvailableCredit;
        /// <summary>当前城市信誉（0..1）。</summary>
        public double BankCreditScore;
        /// <summary>最近一次银行操作的结果码（契约 §十八 v2.6；null/空 = 还没操作过）。</summary>
        public string LastBankOperationStatus;
        /// <summary>最近一次银行操作的金额（0 = 还没操作过）。</summary>
        public double LastBankOperationAmount;

        // ===== 龙虎榜（契约 §二十一 v2.9，供主模组界面读取）=====
        /// <summary>龙虎榜记录（**最新在前**，最多 `LeaderboardKeepDays` 个交易日）。</summary>
        public List<LeaderboardEntry> Leaderboard;
        /// <summary>龙虎榜当前是否生效（时段限制与独立开关都要开）。</summary>
        public bool LeaderboardEnabled;
        /// <summary>滚动保留的交易日数。</summary>
        public int LeaderboardKeepDays;
        /// <summary>当前生效的「涨跌幅」上榜阈值（%，界面空态文案用）。</summary>
        public double LeaderboardChangePercent;
        /// <summary>当前生效的「换手率」上榜阈值（%，界面空态文案用）。</summary>
        public double LeaderboardTurnoverPercent;

        // ===== 市债券（契约 §二十 v2.7，供主模组界面读取）=====
        /// <summary>在发的市债券（无在发时 Active=false）。</summary>
        public CityBondState CityBond;
        /// <summary>债券价格（面值 100 的百分比）。</summary>
        public double BondPricePercent;
        /// <summary>债券到期收益率（% 年化）。</summary>
        public double BondYieldPercent;
        /// <summary>距到期天数（无在发债券时 -1）。</summary>
        public int BondDaysToMaturity;
        /// <summary>本次可发行上限（面值）。</summary>
        public double BondIssueCap;
        /// <summary>最近一次债券操作的结果码。</summary>
        public string LastBondOperationStatus;
        /// <summary>最近一次债券操作的金额。</summary>
        public double LastBondOperationAmount;
        /// <summary>市民最近一次债券净流入（+ 净买入 / − 净卖出）。</summary>
        public double BondCitizenFlow;

        // ===== 交割日（结算日）（契约 §十五 v2.0，供主模组界面读取）=====
        /// <summary>
        /// 市民资金流是否**真的接入**（契约 §十二 v2.1）。false ⇒ `cityMood` 恒 0 是"未接入"，
        /// 不是"计算结果为 0"。
        /// </summary>
        public bool CitizenFlowWired;

        /// <summary>交割日总开关。</summary>
        public bool SettlementEnabled;
        /// <summary>距下一个交割日还有几天（关闭时为 -1）。</summary>
        public int SettlementDaysUntilNext;
        /// <summary>预计会被结算的标的数（只读预估）。</summary>
        public int SettlementEstimateCount;
        /// <summary>预计会被结算的总名义金额（只读预估）。</summary>
        public double SettlementEstimateNotional;
        /// <summary>正在分批执行的待结算项数量（&gt; 0 表示结算进行中）。</summary>
        public int SettlementPendingCount;
        /// <summary>最近若干次交割记录。</summary>
        public List<SettlementRecordView> SettlementRecords;

        // ===== 突发事件（契约 §十 v1.4，供主模组界面读取）=====
        /// <summary>突发事件模式：off / random / manual。</summary>
        public string MarketEventMode;

        /// <summary>正在生效的突发事件。</summary>
        public List<MarketEventView> MarketEvents;

        /// <summary>
        /// 可手动触发的突发事件目录（只读适配 `MarketEventCatalog.All()`）。
        /// 界面在「玩家控制」模式下用它渲染可选事件按钮列表；规则仍只有领域层一份。
        /// </summary>
        public List<MarketEventOptionView> MarketEventOptions;

        // ===== 交易时段（契约 §八，供主模组界面与子项目「监管面板」读取）=====
        // 契约 §八 v1.3：**时钟绑定状态**必须一起下发 —— 界面不能再靠 `AuctionPhase == 0`
        // 反推"时钟是否连上"（那还会把"非交易时段"误报成"未连接时钟"）。
        /// <summary>游戏层是否已经推入可用时钟（false ⇒ 只有"不可用"这一种情况，原因见下）。</summary>
        public bool ClockReady;

        /// <summary>时钟是否为**推算值**（拿不到 `GetCurrentDateTime()` 时的兜底；界面必须标注）。</summary>
        public bool ClockInferred;

        /// <summary>时钟来源（`TimeSystem.GetCurrentDateTime` / `TimeSystem.normalizedTime` / `last-known`）。</summary>
        public string ClockSource;

        /// <summary>时钟**不可用**的原因（可用时为空串；界面显示「时钟不可用：&lt;原因&gt;」）。</summary>
        public string ClockUnavailableReason;

        /// <summary>状态条一行总汇：`游戏时钟已连接（…）· 周二 10:00 · 交易中（至 11:30）`。</summary>
        public string ClockStatus;

        /// <summary>当前是否处于**期货夜盘**（21:00–02:30；股票/基金没有夜盘）。</summary>
        public bool NightSession;

        /// <summary>
        /// 时段闸门状态（0=不限时段 1=交易中 2=午间休市 3=已收盘 5=尚未开盘）。
        ///
        /// **4 = 周末休市 是遗留值**：v0.5.5 起周末不再休市，C# **永远不会再下发 4**；
        /// 界面读到 4 时按「非交易时段」处理即可（老存档 / 老 DLL 的兼容路径）。
        /// </summary>
        public int TradingSessionState;

        /// <summary>
        /// 状态文案，如「交易中：上午盘（至 11:30）」「非交易时段：已收盘（下次开盘 明日 09:15）」。
        /// v0.5.5 起**不再有「周末休市（… 开盘）」这种文案**（周末照常交易）。
        /// </summary>
        public string TradingSessionLabel;

        /// <summary>下一次开盘时间文案（`"13:00"` / `"明日 09:15"` / `"周一 09:15"`；已开盘为空串）。</summary>
        public string TradingSessionNextOpen;

        /// <summary>当前是否允许下单（时段闸门）。</summary>
        public bool TradingSessionOpen;

        /// <summary>当前游戏时钟的星期（0=周日…6=周六，由游戏日历映射导出）。</summary>
        public int TradingSessionDayOfWeek;

        /// <summary>当前游戏时刻（一天内的分钟数，0..1439）。</summary>
        public int TradingSessionMinutes;

        /// <summary>时段限制开关的当前态（与设置页同源：Setting.EnableTradingHours）。</summary>
        public bool TradingSessionEnabled;

        /// <summary>
        /// **遗留快照键**：v0.5.5 起「周末休市」规则取消，此键恒为 `false`
        /// （键本身保留只为快照键集合稳定、不增删键；**任何一侧都不再据此挡交易**）。
        /// </summary>
        public bool CloseOnWeekends;
        /// <summary>全市场是否处于熔断（停止交易）状态。</summary>
        public bool MarketHalted;
        /// <summary>熔断原因；未熔断时为空字符串。</summary>
        public string HaltReason;

        // ===== 集合竞价 + 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md）=====
        //
        // 只加**聚合键 + 一个挂单数组**：虚拟盘口是对「当前选中标的」算的
        // （与蜡烛图同一口径，不随标的数量膨胀）。

        /// <summary>当前集合竞价阶段（见 <c>AuctionPhase</c>：0 未启用 / 1 隔夜 / 2 可撤 / 3 不可撤 / 4 静默 / 5 连续）。</summary>
        public int AuctionPhase;

        /// <summary>阶段文案（「集合竞价（可撤单）剩余 X 分钟」等，由领域层算好，界面不得自算）。</summary>
        public string AuctionPhaseLabel;

        /// <summary>本阶段剩余分钟数（隔夜 / 连续竞价阶段为 0）。</summary>
        public int AuctionRemainingMinutes;

        /// <summary>选中标的的**虚拟撮合价**（若此刻开盘的成交价；无挂单 = 昨收）。</summary>
        public double AuctionVirtualPrice;

        /// <summary>选中标的的**虚拟成交量**。</summary>
        public double AuctionVirtualVolume;

        /// <summary>选中标的的**未匹配量**（虚拟价上较重一侧的剩余量）。</summary>
        public double AuctionUnmatchedVolume;

        /// <summary>选中标的的挂单簿不平衡度（−1..+1，正 = 偏买）。</summary>
        public double AuctionImbalance;

        /// <summary>隔夜挂单笔数（活动中的）。</summary>
        public int OvernightOrderCount;

        /// <summary>全部活动挂单（玩家在前，按挂单时间）。「挂单」页签与撤单按钮的数据源。</summary>
        public List<AuctionOrderView> AuctionOrders;

        // ===== 涨跌停封单合计（SEALED-ORDER-DESIGN.md §四）=====
        // 只加**两个顶层聚合键**（不随标的数量膨胀）：全市场封单市值合计。
        // 单位是**万元**（设计 §四 原文口径）；界面要「亿元」时自己除以 10000。
        // 封单不生效（自由市场 / 幅度 0）时恒为 0，界面显示「—」。
        /// <summary>全市场涨停方向封单市值合计（万元）。</summary>
        public double SealedBuyValueTotal;

        /// <summary>全市场跌停方向封单市值合计（万元）。</summary>
        public double SealedSellValueTotal;

        /// <summary>
        /// **玩家自己的**封单（每笔一行，含 orderId / 方向 / 股数 / 挂单价 / 排队位置 / 是否可撤）。
        ///
        /// 没有它界面根本不知道该撤哪一笔（只有聚合量 + 市民占比 ⇒ 撤单按钮无从下手，
        /// 表现为"下了封单撤不掉"）。只出玩家那几笔，不会随市民封单数量膨胀。
        /// </summary>
        public List<SealedOrderView> PlayerSealedOrders;

        public ExchangeSnapshot()
        {
            Account = new ExchangeAccount();
            Liquidations = new LiquidationStatsView();
            MarketIndex = new MarketIndexView();
            Assets = new List<AssetQuote>();
            Positions = new List<PositionView>();
            Fills = new List<FillView>();
            Factors = new List<FactorView>();
            Exchange = new ExchangeProgressView();
            HaltReason = string.Empty;
            AuctionPhaseLabel = string.Empty;
            AuctionOrders = new List<AuctionOrderView>();
            PlayerSealedOrders = new List<SealedOrderView>();
            Funds = new List<FundRowView>();
            FundLimit = FundRules.kMaxFunds;
            FundUnlockLevel = FundRules.kUnlockLevel;
        }
    }

    /// <summary>
    /// 爆仓（强制平仓）统计，供界面展示。
    /// 口径与 TradingEngine.RecalculateAccount 一致：
    /// 维持保证金 = Σ|开仓价 × 数量 × 合约乘数| × 0.35，权益低于维持保证金即触发强平。
    /// </summary>
    [Serializable]
    public sealed class LiquidationStatsView
    {
        /// <summary>累计爆仓次数。</summary>
        public int Count;
        /// <summary>累计被强制平仓的名义金额。</summary>
        public double TotalNotional;
        /// <summary>累计爆仓造成的已实现亏损（亏损为负，这里取其绝对值）。</summary>
        public double TotalLoss;
        /// <summary>最近一次爆仓所在的游戏日。</summary>
        public int LastDayIndex;
        /// <summary>最近一次爆仓的标的代码；从未爆仓时为空。</summary>
        public string LastSymbol;
        /// <summary>当前占用的保证金。</summary>
        public double MarginUsed;
        /// <summary>当前维持保证金要求。</summary>
        public double MaintenanceMargin;
        /// <summary>当前权益。</summary>
        public double Equity;
        /// <summary>当前爆仓风险最高的标的代码。</summary>
        public string RiskSymbol;
        /// <summary>
        /// 风险最高持仓的「维持保证金 ÷ 自身保证金」百分比。
        /// 超过 100% 表示该持仓已满足爆仓条件。
        /// </summary>
        public double RiskPercent;
        /// <summary>当前已满足爆仓条件的持仓数量。</summary>
        public int AtRiskCount;

        public LiquidationStatsView()
        {
            LastSymbol = string.Empty;
            RiskSymbol = string.Empty;
        }
    }

    /// <summary>
    /// 大盘指数（综合指数）。编制方式与上证指数同源：**固定权重的拉氏指数**。
    ///
    ///     Index(t) = 基期点位 × Σ(w_i × p_i(t) / p_i(基期)) / Σ(w_i)
    ///
    /// 权重 w_i 取该标的的市场深度（流动性/规模代理），基期价格 p_i(基期) 为标的创建时的价格。
    /// 因此在起始时刻所有价格相对数均为 1，指数恰好等于基期点位。
    /// 权重在标的创建时固定，不随行情漂移（等价于真实指数只在再平衡时调整成分与权重）。
    /// </summary>
    [Serializable]
    public sealed class MarketIndexView
    {
        /// <summary>指数名称。</summary>
        public string Name;
        /// <summary>指数代码。</summary>
        public string Code;
        /// <summary>基期点位。</summary>
        public double BaseValue;
        /// <summary>当前点位。</summary>
        public double Value;
        /// <summary>昨收点位。</summary>
        public double PreviousClose;
        /// <summary>涨跌点数。</summary>
        public double Change;
        /// <summary>涨跌幅（%）。</summary>
        public double ChangePercent;
        /// <summary>今开点位。</summary>
        public double SessionOpen;
        /// <summary>今日最高点位。</summary>
        public double SessionHigh;
        /// <summary>今日最低点位。</summary>
        public double SessionLow;
        /// <summary>成分股数量。</summary>
        public int ConstituentCount;
        /// <summary>上涨家数。</summary>
        public int Advancers;
        /// <summary>下跌家数。</summary>
        public int Decliners;
        /// <summary>平盘家数。</summary>
        public int Unchanged;
        /// <summary>成分股总成交额。</summary>
        public double Turnover;

        /// <summary>
        /// **日收盘点位**（本轮 v0.6.0「期货独立大盘指数」新增，只对期货指数有意义）。
        ///
        /// 股票指数的日收盘等价于 <see cref="PreviousClose"/>（每个新交易日的第一拍把它写成昨收），
        /// 所以股票指数不需要单独字段，写入器也**不为它输出键**（界面不回归）。
        /// 期货指数按需求要"日结时记录一个日收盘点（供 K 线 / 异动用）"，
        /// 这里给出最近一个已结算交易日的收盘点位（完整的逐日收盘序列由引擎内部保存，
        /// 长度上限 120，快照只下发最新一点）。
        /// 无期货成分（哨兵态）时为 0。
        /// </summary>
        public double DailyClose;

        /// <summary>最近若干个 tick 的点位（由旧到新），用于界面绘制走势缩略线。</summary>
        public List<double> History;

        public MarketIndexView()
        {
            Name = string.Empty;
            Code = string.Empty;
            History = new List<double>();
        }
    }

    [Serializable]
    public sealed class CitizenFlowSummary
    {
        public double ParticipationRate;
        public double NetFlow;
        public int ActiveTraders;
        public double TradingVolume;
        public double AwarenessIndex;
        public double ServiceFeesPaid;
        /// <summary>
        /// 市民持有的股票/期货总市值。由附加模组按其模拟的交易容量估算，
        /// 主模组负责把它分布到各标的上并计算占比。
        /// </summary>
        public double CitizenHoldingsValue;
        public int Revision;

        public CitizenFlowSummary Clone()
        {
            return (CitizenFlowSummary)MemberwiseClone();
        }
    }

    [Serializable]
    public sealed class AssetStateData
    {
        public string Id;
        public double Price;
        public double PreviousClose;
        public double SessionOpen;
        public double FairValue;
        public double Volume;
        public double OpenInterest;
        public int ExpiryDay;
        /// <summary>解锁状态一旦达成即永久保留，与 CS1「交易所升级后不会降级」一致。</summary>
        public bool Unlocked;

        /// <summary>市民持有的真实股数（契约 §三十 v1.0 / schema 2）。旧档为 0，读档后由引擎补齐。</summary>
        public double CitizenHeldShares;
        /// <summary>T+N 待交割股数（契约 §三十一 v1.0）。</summary>
        public double CitizenFrozenShares;
        /// <summary>可卖日（-1 = 无冻结）。</summary>
        public int CitizenFrozenSettleDay = -1;
        /// <summary>上一拍真实股数（用于增量判定）。</summary>
        public double CitizenHeldSharesPrev;

        /// <summary>散户桶待交割股数（契约 §三十四 v1.0，schema 兼容：旧档缺失 = 0）。</summary>
        public double CitizenFrozenSharesRetail;
        /// <summary>大户桶待交割股数（契约 §三十四 v1.0）。</summary>
        public double CitizenFrozenSharesAffluent;
        /// <summary>机构桶待交割股数（契约 §三十四 v1.0）。</summary>
        public double CitizenFrozenSharesInstitution;
        /// <summary>散户桶可卖日（-1 = 无冻结）。</summary>
        public int CitizenFrozenSettleDayRetail = -1;
        /// <summary>大户桶可卖日（-1 = 无冻结）。</summary>
        public int CitizenFrozenSettleDayAffluent = -1;
        /// <summary>机构桶可卖日（-1 = 无冻结）。</summary>
        public int CitizenFrozenSettleDayInstitution = -1;

        /// <summary>散户桶权重（契约 §三十二 v1.0）。旧档缺失为 0，读档后由引擎补齐。</summary>
        public double CitizenRetailWeight;
        /// <summary>大户桶权重（契约 §三十二 v1.0）。</summary>
        public double CitizenAffluentWeight;
        /// <summary>机构桶权重（契约 §三十二 v1.0）。</summary>
        public double CitizenInstitutionWeight;

        // ===== 5% 持股锁定（"以桶代主体"，schema 兼容：旧档缺失 ⇒ -1 / false）=====
        /// <summary>散户桶锁定到期日（-1 = 未举牌 / 已解锁）。</summary>
        public int CitizenBlockHolderLockUntilRetail = -1;
        /// <summary>大户桶锁定到期日（-1 = 未举牌 / 已解锁）。</summary>
        public int CitizenBlockHolderLockUntilAffluent = -1;
        /// <summary>机构桶锁定到期日（-1 = 未举牌 / 已解锁）。</summary>
        public int CitizenBlockHolderLockUntilInstitution = -1;
        /// <summary>散户桶是否已举牌（决定"是否重置计时"）。</summary>
        public bool CitizenBlockHolderArmedRetail;
        /// <summary>大户桶是否已举牌。</summary>
        public bool CitizenBlockHolderArmedAffluent;
        /// <summary>机构桶是否已举牌。</summary>
        public bool CitizenBlockHolderArmedInstitution;

        /// <summary>总股本（契约 §九 v1.3）。旧存档缺失为 0，读档后由引擎补齐。</summary>
        public double Shares;

        /// <summary>突发事件已计入价格的相对冲击（契约 §十 v1.4），读档后继续消退。</summary>
        public double EventImpact;

        // ===== K 线存档 =====
        /// <summary>本交易日最高价。</summary>
        public double SessionHigh;
        /// <summary>本交易日最低价。</summary>
        public double SessionLow;
        /// <summary>扁平的蜡烛数据，每 5 个数字为一根 [开, 高, 低, 收, 量]。</summary>
        public List<double> Candles = new List<double>();
        /// <summary>日内蜡烛的时刻（游戏分钟），一根一个数，与 <see cref="Candles"/> 一一对应。</summary>
        public List<double> CandleTimes = new List<double>();
        /// <summary>日线蜡烛，每 5 个数字为一根 [开, 高, 低, 收, 量]。</summary>
        public List<double> DailyCandles = new List<double>();
        /// <summary>日线蜡烛的时刻（游戏分钟，当日 00:00），与 <see cref="DailyCandles"/> 一一对应。</summary>
        public List<double> DailyCandleTimes = new List<double>();

        // ===== 金融监管执行状态存档 =====
        /// <summary>是否停牌。</summary>
        public bool Suspended;
        /// <summary>停牌原因。</summary>
        public string SuspendReason;
        /// <summary>涨跌停倍率（相对全市场默认幅度）。</summary>
        public double PriceLimitRatio;
        /// <summary>是否为本地上市标的。</summary>
        public bool IsLocalListing;

        /// <summary>
        /// 是否已被并购退市（契约 §二十四 v3.2）。旧档缺失 ⇒ false（安全默认）。
        /// 没有它的话，读档后 `Shares = 0` 会被 `EnsureShares` 当成"旧档缺字段"重新反推，
        /// 退市状态一旦存档往返就丢失。
        /// </summary>
        public bool Delisted;

        // ===== 风险警示与退市状态存档（旧档缺失 ⇒ 枚举默认值 Normal / 数字默认 0）=====
        //
        // ⚠️ 存档结构版本（MarketEngine.kSchemaVersion）**不升**：全部是新增字段，
        // Newtonsoft 对缺失字段走类型默认值 ⇒ 旧档读入即"正常上市"，null 安全。
        // 但 `RiskStateSinceDay` / `DelistingStartDay` 的默认 0（而不是 -1）会让界面把
        // "从未变更"显示成"第 0 日变更"。因此**读档后统一按 -1 归一**（见 ImportRiskState）。
        /// <summary>风险警示状态（0=正常 1=ST 2=*ST 3=整理期 4=终止上市）。</summary>
        public int RiskState;

        /// <summary>进入当前状态的游戏日（-1 = 从未变更）。</summary>
        public int RiskStateSinceDay = -1;

        /// <summary>最近一次状态变更原因。</summary>
        public string RiskReason;

        /// <summary>最近一次自动判定的连续窗口长度。</summary>
        public int RiskStreak;

        /// <summary>进入整理期的游戏日（-1 = 不在整理期）。</summary>
        public int DelistingStartDay = -1;

        /// <summary>整理期已走过的交易日数。</summary>
        public int DelistingDayIndex;

        /// <summary>是否无涨跌幅限制（整理期前 N 日 / 新股上市初期前 5 日）。</summary>
        public bool NoPriceLimit;

        // ===== 新股上市（上市初期无涨跌幅 + 限售股）存档 =====
        //
        // 旧档缺失 ⇒ ListingDayIndex 保持字段初始值 **-1**（= 非新股）、限售股 0
        // ⇒ 老存档不会凭空多出 5 日无限制或限售股（断言⑨：往返后上市日 / 限售股 / 解除日全保留）。
        // 存档结构版本（kSchemaVersion）**不升**：全部是新增字段，Newtonsoft 缺字段走类型默认值。
        /// <summary>上市日（-1 = 非新股）。</summary>
        public int ListingDayIndex = -1;

        /// <summary>限售股总量（股）。</summary>
        public double RestrictedShares;

        /// <summary>大额档限售股（30 日）。</summary>
        public double RestrictedSharesMajor;

        /// <summary>小额档限售股（15 日）。</summary>
        public double RestrictedSharesMinor;

        /// <summary>大额档解除日（-1 = 无）。</summary>
        public int RestrictedReleaseDayMajor = -1;

        /// <summary>小额档解除日（-1 = 无）。</summary>
        public int RestrictedReleaseDayMinor = -1;

        /// <summary>最近一条上市相关公告（空串 = 无）。</summary>
        public string ListingNotice;

        // ===== 股本事件（增发 / 回购注销）存档 =====
        // 只**新增字段**，存档结构版本（kSchemaVersion）不升：Newtonsoft 对缺失字段走类型默认值
        // （0 / -1 / null）⇒ 旧档读入即"没有增发限售、没有股本事件公告"，null 安全。
        /// <summary>增发限售股（股）。</summary>
        public double CapitalLockedShares;

        /// <summary>增发限售解除日（-1 = 无）。</summary>
        public int CapitalLockUntilDay = -1;

        /// <summary>最近一条股本事件公告（空串 = 无）。</summary>
        public string CapitalActionNotice;

        // ===== 涨跌停封单存档（SEALED-ORDER-DESIGN.md §二 / §六）=====
        //
        // 只**新增字段**，存档结构版本（kSchemaVersion）不升：Newtonsoft 对缺失字段走
        // 类型默认值（0 / null），旧档读入即"没有封单"，null 安全。
        //
        // 真实排队由 `SealedOrders` 承载（断言⑪要求"数量与归属保留"），
        // 上面那组 `Sealed*Volume/Citizen/Player/Day` 是同名的**冗余快照**，
        // 读档时以 `SealedOrders` 为准、再按队列重算（见 ExchangeStore.ImportState）。
        /// <summary>涨停方向封单股数合计（导出时按队列重算，导入时以队列为准）。</summary>
        public double SealedBuyVolume;

        /// <summary>跌停方向封单股数合计。</summary>
        public double SealedSellVolume;

        /// <summary>涨停封单里的市民部分（股数）。</summary>
        public double SealedBuyCitizen;

        /// <summary>涨停封单里的玩家部分（股数）。</summary>
        public double SealedBuyPlayer;

        /// <summary>跌停封单里的市民部分（股数）。</summary>
        public double SealedSellCitizen;

        /// <summary>跌停封单里的玩家部分（股数）。</summary>
        public double SealedSellPlayer;

        /// <summary>封单所属游戏日（-1 = 无封单）。</summary>
        public int SealedDay = -1;

        /// <summary>
        /// 真实封单排队（玩家 + 市民）。旧档缺失 ⇒ <c>null</c> ⇒ 按"没有封单"处理。
        /// 一笔一条：Owner / Side / Quantity / Price / PlacedDay / FrozenAmount …
        /// </summary>
        public List<SealedOrder> SealedOrders;
    }

    /// <summary>
    /// 本地上市公司存档。本地标的由 <see cref="ExchangeStore.RegisterListedCompany"/> 动态加入，
    /// 读档时需要先把它重新注册回市场，再恢复行情状态，否则行情会随存档一起丢失。
    /// </summary>
    [Serializable]
    public sealed class ListedCompanyStateData
    {
        public string CompanyId;
        public string AssetId;
        public string Symbol;
        public string NameZh;
        public string NameEn;
        public double Price;
        public double Depth;
        public double Volatility;
        public int DayIndex;

        /// <summary>
        /// **已退市**（被并购吸收，契约 §二十四 v3.5）。旧档缺失 ⇒ false（安全默认）。
        ///
        /// 为什么退市公司也要进这张表（事故，探针实测）：`ApproveMerger` 会把被收购方从
        /// `s_ListedCompanies` 里摘掉（语义正确：它不再是一家上市公司），而
        /// `ImportState` 只按 `state.ListedCompanies` 重建本地标的 ⇒ **存档往返后
        /// 这个标的凭空消失**（探针：读档前 assets=21、读档后 20、B 不在市场里）。
        /// 这不是无害的：玩家在它上面的持仓仍在 `s_Trading.Positions` 里（保证金被继续占用），
        /// 但 `FindAsset` 返回 null ⇒ 持仓既不出现在界面、也无法平仓（探针：
        /// `ClosePosition` 返回 "Unknown asset"）。因此退市标的必须单独存一条
        /// "已摘牌的挂牌记录"，读档时按它把标的原样重建回来（身份字段都在这里）。
        /// </summary>
        public bool Delisted;

        // ===== 游戏公司实体绑定（玩家核查项追加，**纯新增字段**）=====
        //
        // 旧存档反序列化时这几个字段保持字段初始值 ⇒ EntityIndex = -1 = **未绑定**，
        // 于是"旧档视为未绑定、不报错、不自动停牌"这条兼容要求由**默认值**天然满足，
        // 不需要升 schema、也不需要迁移钩子（Newtonsoft 缺字段不会报错）。
        // `LastSeenDay` 必须一起存：否则读档后"连续未见"计时器归零，
        // 会变成"每次读档都重新给公司一次 5 天的缓刑"，消失的实体就永远停不了牌。

        /// <summary>绑定的游戏公司实体 Index；-1 = 未绑定。</summary>
        public int EntityIndex = -1;

        /// <summary>绑定的游戏公司实体 Version；-1 = 只有 Index 或未绑定。</summary>
        public int EntityVersion = -1;

        /// <summary>最近一次扫描命中该实体的游戏日；-1 = 从未命中。</summary>
        public int LastSeenDay = -1;

        /// <summary>最近一次观察到的游戏公司名（不是显示名）。</summary>
        public string EntityName;

        /// <summary>最近一次观察到的游戏公司行业（中文）。</summary>
        public string Sector;

        /// <summary>玩家是否手动改过名字；true ⇒ 游戏改名不再覆盖显示名。</summary>
        public bool PlayerRenamed;

        /// <summary>最近一次人工复牌的游戏日；-1 = 从未（人工复牌的宽限期基准）。</summary>
        public int ResumedDay = -1;
    }

    [Serializable]
    public sealed class PositionStateData
    {
        public string Id;
        public string AssetId;
        public PositionSide Side;
        public int Quantity;
        public double EntryPrice;
        public double Multiplier;
        public double Leverage;
        public double Margin;
        public double SettledPnl;
        public int OpenedTick;
        public int OpenedDay;
        public bool? IsStock;
        public double? Borrowed;
        public double? AccruedInterest;
        public bool? OverCap;
        public int LockedQuantity;
        public int LockUntilDay = -1;
    }

    [Serializable]
    public sealed class FillStateData
    {
        public string Id;
        public string AssetId;
        public string Symbol;
        public OrderSide Side;
        public FillAction Action;
        public int Quantity;
        public double Price;
        public double Fee;
        /// <summary>本笔成交收取的监管税收（印花税）。</summary>
        public double RegulatorTax;
        public double RealizedPnl;
        public int TickIndex;
        public int DayIndex;
        public string Message;
    }

    /// <summary>
    /// **市银行存档**（契约 §十八 v2.14，schema 3）。
    ///
    /// 事故（玩家实测，本次修复）：`s_BankSettings` / `s_BankAccount` 此前**从未进存档**，
    /// 重启游戏后存款、借款、累计利息、逾期天数全部归零（玩家截图：存款 $0.00、借款 $0.00、
    /// 累计利息 $0.00）。现在把「设置 + 账户」**整块**放进存档，以后再加字段只需改这一个类。
    ///
    /// 旧档（schema &lt; 3）没有这个字段 ⇒ 反序列化出来是 <c>null</c>，
    /// 由 `ExchangeStore.ImportBankState` 回落**安全默认**（默认设置 + 空账户），不会崩、也不会
    /// 清掉玩家的持仓 / 行情 / 债券等其它数据。
    /// </summary>
    [Serializable]
    public sealed class BankStateData
    {
        /// <summary>市银行设置（开关 / 存贷利率基数 / 信誉利差 / 授信系数 / 是否每日计息）。</summary>
        public CityBankSettings Settings;

        /// <summary>玩家在市银行的账户（存款 / 借款 / 最近结息日 / 累计利息 / 逾期天数）。</summary>
        public CityBankAccount Account;

        public BankStateData()
        {
            Settings = new CityBankSettings();
            Account = new CityBankAccount();
        }
    }

    /// <summary>
    /// **市民贷款 + 违约拍卖存档**（契约 §二十三 v3.19，schema 3）。
    ///
    /// 事故（玩家实测，本次修复）：这些状态此前**全在内存里**，重启游戏即丢 ——
    /// 待审队列（`s_LoanApplications`）、已放贷款明细（`s_LoanBook`）、聚合组合
    /// （`s_LoanPortfolio`，含"贷出总额"）、到期日（`s_LoanDueDay`）、
    /// 待处置 / 拍卖记录（`s_PendingDisposals` / `s_AuctionRecords`）以及各种计数器。
    ///
    /// 读档后处于"未放贷起点"，旧队列只剩内存残留 ⇒ 玩家看到"贷出总额变成新的一批"。
    ///
    /// 旧档（schema &lt; 3）没有这个字段 ⇒ <c>null</c> ⇒ 回落安全默认（见
    /// `ExchangeStore.ImportCitizenLoanState`）：空队列、`DueDay = -1`、默认设置。
    /// </summary>
    [Serializable]
    public sealed class CitizenLoanStateData
    {
        /// <summary>市民贷款设置（开关 / 利率 / 期限 / 违约金 / 宽限 / 拍卖需批准 / 放贷系数）。</summary>
        public CitizenLoanSettings Settings;

        /// <summary>聚合贷款组合（借款人数 / 未偿本金 / 应收利息 / 坏账 / 累计放贷 …）。</summary>
        public CitizenLoanPortfolio Portfolio;

        /// <summary>审批模式（0 = 自动，1 = 玩家审批；见 <see cref="LoanApprovalMode"/>）。</summary>
        public int ApprovalMode;

        /// <summary>本轮放贷的到期日（-1 = 未放贷）。逾期 / 可拍卖判定都依赖它。</summary>
        public int DueDay = -1;

        /// <summary>下一次允许放贷的日期（-1 = 现在即可）。</summary>
        public int NextIssueDay = -1;

        /// <summary>申请单编号计数器（不清零 ⇒ 重启后 applicationId 不会重号）。</summary>
        public int ApplicationCounter;

        /// <summary>贷款明细的稳定哈希计数器（不清零 ⇒ 重启后合成姓名仍然稳定）。</summary>
        public int BookCounter;

        /// <summary>本轮是否已经计过逾期违约金（**只允许计一次**）。</summary>
        public bool PenaltyCharged;

        /// <summary>当前分期起始日（-1 = 未开始）。</summary>
        public int InstallmentStartDay = -1;

        /// <summary>已扣到第几期（0 基）。</summary>
        public int InstallmentIndex;

        /// <summary>总期数（默认 1）。</summary>
        public int InstallmentTotal = 1;

        /// <summary>下一期到期日（-1 = 未开始）。</summary>
        public int NextInstallmentDay = -1;

        /// <summary>本期是否已计过逾期违约金（**只允许计一次**）。</summary>
        public bool OverduePenaltyCharged;

        /// <summary>待审贷款申请（有界 20 条，最旧优先淘汰）。</summary>
        public List<CitizenLoanApplication> Applications;

        /// <summary>审批历史（有界 100 条）。</summary>
        public List<CitizenLoanDecisionRecord> ApprovalHistory;

        /// <summary>逐笔贷款明细（有界 50 条，Σ 未偿本金必须等于聚合口径）。</summary>
        public List<CitizenLoanEntry> Book;

        /// <summary>待处置（违约拍卖）队列。</summary>
        public List<PendingDisposal> PendingDisposals;

        /// <summary>拍卖记录。</summary>
        public List<AuctionRecord> AuctionRecords;

        public CitizenLoanStateData()
        {
            Settings = new CitizenLoanSettings();
            Portfolio = new CitizenLoanPortfolio();
            Applications = new List<CitizenLoanApplication>();
            ApprovalHistory = new List<CitizenLoanDecisionRecord>();
            Book = new List<CitizenLoanEntry>();
            PendingDisposals = new List<PendingDisposal>();
            AuctionRecords = new List<AuctionRecord>();
        }
    }

    /// <summary>
    /// 一条驳回冷却（被收购方 assetId → 驳回日）。用平铺列表而不是 Dictionary，
    /// 与存档里其它集合保持同一序列化风格（Json.NET 两种都支持，平铺更易读、更好迁移）。
    /// </summary>
    [Serializable]
    public sealed class MergerCooldownStateData
    {
        public string TargetId;

        /// <summary>驳回当天的游戏日。</summary>
        public int LastRejectedDay;

        public MergerCooldownStateData()
        {
            TargetId = string.Empty;
        }
    }

    /// <summary>
    /// 并购状态存档（契约 §二十四 v3.2）：待审队列 / 已裁决记录 / 驳回冷却 / 下一次提案日。
    ///
    /// 此前这块**完全没进存档** ⇒ 重启游戏后待审申请与已裁决记录全部消失，
    /// 玩家看到的就是"申请凭空没了"（探针实测 pending 1→0、records 1→0）。
    /// 旧档里该字段缺失 ⇒ <c>null</c> ⇒ 读档走**安全默认**（空队列 + 排期 -1），
    /// 不清空任何其它数据、也不会抛异常，因此**不必升 schema**。
    /// </summary>
    [Serializable]
    public sealed class MergerStateData
    {
        /// <summary>待审提案（玩家还没裁决）。</summary>
        public List<MergerProposal> Pending;

        /// <summary>已裁决记录（保留最近 30 条，超出丢最旧）。</summary>
        public List<MergerRecord> Records;

        /// <summary>下一次允许生成提案的游戏日（-1 = 立即可用）。</summary>
        public int NextProposalDay = -1;

        /// <summary>驳回冷却（被收购方 → 驳回日）。</summary>
        public List<MergerCooldownStateData> Cooldowns;

        public MergerStateData()
        {
            Pending = new List<MergerProposal>();
            Records = new List<MergerRecord>();
            Cooldowns = new List<MergerCooldownStateData>();
        }
    }

    [Serializable]
    public sealed class ExchangeStateData
    {
        public int Revision;
        public int TickIndex;
        public int DayIndex;
        public int LastExchangeSettledDay = -1;
        public int LastFinanceInterestDay = -1;
        public bool IsPaused;
        public string CityName;
        public double StartingCapital;
        public double Cash;
        public double MarginUsed;
        public double RealizedPnl;
        public double TotalFees;
        public double ServiceFeeIncome;
        public double SettledPnl;
        public double CitizenServiceFees;
        public List<AssetStateData> Assets;
        public List<PositionStateData> Positions;
        public List<FillStateData> Fills;

        public SellPlanStateData SellPlans;
        public DipPlan Dip;
        public BlockTradeStateData BlockTrades;

        /// <summary>突发事件状态（契约 §十 v1.4）：模式、生效中的事件、确定性种子。</summary>
        public MarketEventState Events;

        /// <summary>估值回归的幂等版本号（契约 §十二 v1.7）：同一存档只做一次。</summary>
        /// <summary>存档结构版本（契约 §二十八 v1.0）：0 = 旧版存档（无版本标记）。</summary>
        public int SchemaVersion;

        public int ValuationRepairVersion;

        // ===== 交割日（结算日）（契约 §十五 v2.0）=====
        /// <summary>最近一次**已完成**的交割日（防止同一天重复触发）。</summary>
        public int LastSettlementDay = -1;

        /// <summary>等待分批结算的项（跨 tick / 跨存档保留，保证交割不丢失）。</summary>
        public List<SettlementPendingItem> SettlementPending;

        /// <summary>最近若干次交割记录（公示类数据）。</summary>
        public List<SettlementRecord> SettlementRecords;

        /// <summary>在发的市债券（契约 §二十 v2.7）：进存档，重进保持。</summary>
        public CityBondState CityBond;

        // ===== 证券交易所进程存档 =====
        public int ExchangeLevel;
        public double InvestmentGains;
        public double TotalUpkeepPaid;
        public double TotalTaxBonus;

        // ===== 金融监管存档 =====
        /// <summary>全市场默认涨跌停幅度（%），&lt;= 0 表示不限制。</summary>
        public double RegulatorPriceLimitPercent;
        /// <summary>印花税率（%），买卖双向按成交名义金额收取。</summary>
        public double RegulatorStampDutyPercent;
        /// <summary>杠杆上限。</summary>
        public double RegulatorLeverageCap;
        /// <summary>累计征收的监管税收。</summary>
        public double RegulatorCollectedTotal;
        /// <summary>本地上市公司（含其标的 id，读档时先重建标的再恢复行情）。</summary>
        public List<ListedCompanyStateData> ListedCompanies;
        /// <summary>全市场熔断（停止交易）状态。与停牌同样口径，读档后仍在熔断中。</summary>
        public bool MarketHalted;
        /// <summary>熔断原因。</summary>
        public string HaltReason;

        // ===== 市银行（契约 §十八 v2.14，schema 3）=====
        /// <summary>
        /// 市银行设置 + 玩家账户。旧档（schema &lt; 3）缺失 ⇒ <c>null</c> ⇒ 读档回落安全默认。
        /// 缺了它，重启游戏后存款 / 借款 / 累计利息 / 逾期天数全部归零（本次修复的玩家实测 bug）。
        /// </summary>
        public BankStateData Bank;

        // ===== 拆账：交易所账户（软上限之外的余额）=====
        /// <summary>
        /// 交易所账户（<see cref="ExchangeAccountData"/>：Reserve / TotalCredited / TotalRedeemed）。
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档按 0 处理（既有行为完全不变）。
        /// </summary>
        public ExchangeAccountData ExchangeAccount;

        // ===== 市民贷款 + 违约拍卖（契约 §二十三 v3.19，schema 3）=====
        /// <summary>
        /// 市民贷款设置 / 聚合组合 / 待审队列 / 贷款明细 / 待处置 / 拍卖记录 / 各种计数与日期。
        /// 旧档（schema &lt; 3）缺失 ⇒ <c>null</c> ⇒ 读档回落安全默认（空队列 + 未放贷）。
        /// </summary>
        public CitizenLoanStateData CitizenLoans;

        // ===== 并购（契约 §二十四 v3.2，schema 3 内兼容字段）=====
        /// <summary>
        /// 并购待审队列 / 已裁决记录 / 驳回冷却 / 下一次提案日。
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档回落安全默认（空队列 + 排期 -1），不需要升 schema。
        /// </summary>
        public MergerStateData Merger;

        /// <summary>
        /// 并购套利的**结算盐**（第二批 ⑦）：每个存档一个随机 long，一旦生成就跟着存档走。
        ///
        /// 三条约束：① **绝不进快照、绝不上界面**（进了就等于把答案告诉玩家）；
        /// ② 读档后必须**同一个值**（否则玩家存读档就能重抽成败）；
        /// ③ 旧存档没有这个字段 ⇒ 0 ⇒ 第一次结算时生成并落盘，不需要升 schema。
        /// </summary>
        public long ArbitrationSecret;

        // ===== 风险警示与退市执行日志（参照上交所/深交所规则）=====
        /// <summary>
        /// 玩家手动操作（实施 ST / *ST / 强制退市 / 摘帽 / 批准重组上市）的**执行日志**，
        /// 由旧到新，最多保留 <c>ExchangeStore.kRiskActionLogMax</c> 条。
        ///
        /// 为什么要进存档：断言⑱（状态与整理期进度往返保留）之外，玩家还需要在重新读档后
        /// 看到"这个 ST 是谁下的、什么时候、为什么"。旧档缺失 ⇒ <c>null</c> ⇒ 读档回落空日志。
        /// </summary>
        public List<RiskActionRecord> RiskActions;

        // ===== 股价异动监管（AbnormalMoveRules，参照 A 股异常波动核查规则）=====
        /// <summary>
        /// 异动监管状态：指数日收盘序列 / 每标的异动状态（等级、停牌日、冷却日、收盘采样）/
        /// 公告记录。断言⑨要求「存档往返后异动状态 / 停牌日 / 公告记录保留」。
        ///
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档回落空状态（**不需要升 schema**，与 Merger /
        /// CitizenLoans 同口径）：序列为空 ⇒ 规则不触发（fail-safe），不会误报。
        /// </summary>
        public AbnormalMoveStateData AbnormalMoves;

        // ===== 上市公司增发 / 回购注销（CapitalActionRules）=====
        /// <summary>
        /// 股本事件的整块状态：全市场冷却日 / 滚动窗口日号 / 每标的的间隔计数器（LastActionDay）/
        /// 连续涨跌日数 / 公告记录。
        ///
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档回落空状态（**不需要升 schema**，与 Merger /
        /// AbnormalMoves / CitizenLoans 同口径）。间隔计数器必须随存档往返（断言⑬）：
        /// 丢了它，读档后同一只股票会被立刻再触发一次，玩家看到"刚增发完又增发"。
        /// </summary>
        public CapitalActionStateData CapitalActions;

        /// <summary>
        /// **政策变更史**（玩法建议书第一批 ②）：每项政策哪天改、改成多少。
        ///
        /// 为什么必须进存档：政策评估卡片的所有数字都是从这份日志**现算**的
        /// （生效前 20 日 vs 生效后 20 日）。日志只活在内存里的话，玩家一读档卡片就空了 ——
        /// 而改政策恰恰是"过了几十天才想看效果"的操作，等于这个功能在最需要它的时候消失。
        ///
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档回落空列表（**不升 schema**，与 Merger /
        /// CapitalActions 同口径）。上限 <c>PolicyImpactRules.kMaxRecords</c> 条，
        /// 读档时同样夹一次（存档被手改坏也不会撑爆内存）。
        /// </summary>
        public List<PolicyImpactRecord> PolicyChanges;

        /// <summary>分红整块状态（⑥）：记录 + 每只标的的上次派息日。旧档缺失 ⇒ null ⇒ 空状态，不升 schema。</summary>
        public DividendStateData Dividends;

        /// <summary>期权持仓（0.6.9 之后的新玩法）：跟着存档走，否则读档后到期的期权会凭空消失。</summary>
        public OptionStateData Options;

        /// <summary>财报状态（0.7.0 之后的新玩法）：预告 + 已披露记录，跟着存档走。</summary>
        public EarningsStateData Earnings;

        /// <summary>打新状态（0.7.0 之后的新玩法）：在途申购与已交割记录，跟着存档走。</summary>
        public IpoStateData Ipo;

        /// <summary>
        /// 可转债（玩法 E，2026-11-06）：按标的各一张（AssetId 是主键），含转股价与两条连击计数。
        /// 旧档缺失 ⇒ null ⇒ 空状态（**不升 schema**，与董事席位/定投/大宗同口径）。
        /// </summary>
        public ConvertibleBondBook Convertibles;

        /// <summary>
        /// 董事席位状态（玩法 A，2026-11-06）：每个标的至多一席、一票否决配额与武装状态。
        ///
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档回落空状态（**不升 schema**，与 Ipo / Earnings 同口径）。
        /// 注意：这里的"席位"是**董事席位**，与 <c>BlockHolderLockRules</c> 的"举牌锁"是两套状态机，
        /// 共享 5% 门槛但互不推断（席位在不在 ≠ 有没有被锁）。
        /// </summary>
        public DirectorSeatStateData DirectorSeats;

        /// <summary>
        /// 基金经理（轻量版）：只持现金的模拟基金列表（最多 3 只）。
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档回落空列表（**不升 schema**，与 Merger / DirectorSeats 同口径）。
        /// </summary>
        public List<FundState> Funds;

        /// <summary>
        /// 城市托底基金（真实持仓）：额度 / 现金 / 计划参数 / 持仓明细。
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档按默认状态初始化（**不升 schema**，与 Funds 同口径）。
        /// </summary>
        public BackstopFundState Backstop;


        // ===== 大盘指数（契约 §三十七 v1.0）=====
        /// <summary>
        /// 指数点位 / 昨收点位 / 基期除数 / 走势历史。
        ///
        /// 为什么必须存：指数原先只在内存里算、**从不落盘** ⇒ 读档时 MarketEngine 是新建的，
        /// 点位回到基期 1000、昨收也是 1000，于是读档后第一个 tick 把"离基期的全部距离"
        /// 当成当天的涨跌幅（实测 −2.3% ~ −2.7%，点位凭空少 35.77 点）✗，
        /// 玩家看到的就是"指数和个股完全对不上"。
        ///
        /// **0 = 旧档缺失的安全哨兵**（真实点位恒 &gt; 0、除数恒 &gt; 0）：
        /// 字段为 0 / null 时 <see cref="MarketEngine.ImportState"/> 保留刚算出的数值、
        /// 除数回落 1、历史留空，绝不抛异常。
        /// </summary>
        public double IndexValue;

        /// <summary>昨收点位（当日涨跌幅的分母）。</summary>
        public double IndexPreviousClose;

        /// <summary>基期除数（新增成分股的调整基期结果），0 = 旧档缺失 ⇒ 回落 1。</summary>
        public double IndexDivisor;

        /// <summary>走势历史（由旧到新，最长 90 点）。旧档为 null ⇒ 留空。</summary>
        public List<double> IndexHistory;

        // ===== 期货指数（v0.6.0「期货独立大盘指数」）=====
        /// <summary>
        /// 期货指数点位 / 昨收 / 除数 / 走势历史 —— 与股票指数**完全独立**的四件套。
        ///
        /// 为什么必须另存：期货指数的成分口径（全部期货、按持仓量加权、基点 1000）与股票指数
        /// 完全不同，共用一套字段会让"剔除期货成分"和"股票新增成分"互相污染除数。
        ///
        /// **0 = 旧档缺失 / 无期货成分的安全哨兵**（真实点位恒 &gt; 0、除数恒 &gt; 0）：
        /// 字段为 0 / null 时 <see cref="MarketEngine.ImportState"/> 视为"从未建立"，
        /// 由下一次计算按当时价格重新建立基点 1000，绝不抛异常、也不影响股票指数。
        /// </summary>
        public double FuturesIndexValue;

        /// <summary>期货指数昨收点位（当日涨跌幅的分母），0 = 未建立。</summary>
        public double FuturesIndexPreviousClose;

        /// <summary>期货指数基期除数（成分增减 / 合约换月的调整结果），0 = 旧档缺失 ⇒ 回落 1。</summary>
        public double FuturesIndexDivisor;

        /// <summary>期货指数走势历史（由旧到新，最长 120 点）。旧档为 null ⇒ 留空。</summary>
        public List<double> FuturesIndexHistory;

        /// <summary>期货指数最近一个**已结算交易日**的收盘点位（日结时写入，0 = 暂无）。</summary>
        public double FuturesIndexDailyClose;

        /// <summary>
        /// 期货指数逐日收盘点（由旧到新，最长 120 点，供未来的日 K / 异动口径使用）。
        /// 旧档为 null ⇒ 留空。
        /// </summary>
        public List<double> FuturesIndexDailyCloses;

        /// <summary>
        /// 集合竞价 + 隔夜挂单状态（`AUCTION-OVERNIGHT-DESIGN.md` §八）。
        ///
        /// 为什么要进存档：设计文档的断言⑬要求「存档往返：未成交的集合竞价 / 隔夜订单保留」。
        /// 旧档（本次新增字段之前）里本对象为空 ⇒ 走安全默认（空队列 + 未撮合起始日），
        /// 既不抛异常，也不会清掉持仓 / 行情 / 债券等既有数据。
        /// </summary>
        public AuctionStateData Auction;

        // ===== 市民 / 机构真实资金池（改造 A）=====
        /// <summary>
        /// 三桶现金 / 启用标记 / 日结算游标 / 累计收入与支出 / 累计手续费。
        ///
        /// 为什么必须进存档：现金是**存量**，读档后归零等于"市民的存款凭空消失"，
        /// 而且会立刻把买入缩量到 0（市民再也不买）。旧档缺失 ⇒ <c>null</c> ⇒ 读档回落
        /// 「未启用 + 现金 0」的安全默认（与加钱之前的旧行为完全一致，见断言⑭）。
        /// **不升 schema**：纯新增字段，Newtonsoft 对缺失字段走构造函数默认值。
        /// </summary>
        public CitizenCashStateData CitizenCash;

        public ExchangeStateData()
        {
            Assets = new List<AssetStateData>();
            Positions = new List<PositionStateData>();
            Fills = new List<FillStateData>();
            ListedCompanies = new List<ListedCompanyStateData>();
            Merger = new MergerStateData();
            IndexHistory = new List<double>();
            FuturesIndexHistory = new List<double>();
            FuturesIndexDailyCloses = new List<double>();
            HaltReason = string.Empty;
            Auction = new AuctionStateData();
            Funds = new List<FundState>();
        }
    }

    /// <summary>
    /// **市民 / 机构真实资金池的存档块**（改造 A）。
    ///
    /// 口径（与 <see cref="CitizenCashRules"/> 一一对应）：
    /// * 三个桶各有真实现金，买入从桶现金里扣、卖出打进桶现金；
    /// * 每个游戏日结算一次「收入 − 支出」，差额（可含首次注资）进桶现金；
    /// * 累计收入 / 支出 / 手续费入档，读档后流水能继续累加，不会突然归零。
    /// </summary>
    [Serializable]
    public sealed class CitizenCashStateData
    {
        /// <summary>资金池是否已启用（旧档 / 未注资 ⇒ false ⇒ 走加钱之前的旧路径）。</summary>
        public bool Engaged;

        /// <summary>散户桶现金。</summary>
        public double RetailCash;

        /// <summary>大户桶现金。</summary>
        public double AffluentCash;

        /// <summary>机构桶现金。</summary>
        public double InstitutionCash;

        /// <summary>最近一次日结算的游戏日（-1 = 从未结算）。</summary>
        public int LastSettleDay = -1;

        /// <summary>最近一次日结算的总收入。</summary>
        public double DailyIncome;

        /// <summary>最近一次日结算的总支出。</summary>
        public double DailyExpense;

        /// <summary>累计收入。</summary>
        public double CumulativeIncome;

        /// <summary>累计支出。</summary>
        public double CumulativeExpense;

        /// <summary>累计手续费。</summary>
        public double CumulativeFees;

        // ===== A009 审查（中1）：在途 pending 累计器随档往返 =====
        // 入队后到下一日结入账前有一个游戏日的窗口，此前不进档 ⇒ 退出 / 崩溃 / 读旧档
        // 会把市民的分红 / 期权权利金 / 期权赔付整笔静默蒸发（玩家侧当拍已入档）。
        // 可空字段：旧档缺失（null）读回落 0，与存量档行为一致；schema 不升。
        /// <summary>在途市民现金分红（下一日结入账）。</summary>
        public double? PendingDividendIncome;

        /// <summary>在途期权权利金（下一日结入账）。</summary>
        public double? PendingOptionPremium;

        /// <summary>在途期权赔付（下一日结入账）。</summary>
        public double? PendingOptionPayout;

        // ===== 机构实体化（改造 B）=====
        /// <summary>
        /// 机构实体列表（每家含现金 / 逐标的股数 / 逐家 5% 锁状态）。
        ///
        /// 为什么必须进存档：机构是"真实的钱 + 真实的股票"，读档后如果重建，
        /// 它们会把已经在市民池里的份额再买一遍（凭空生成持仓）；
        /// 而且逐家 5% 锁的到期日一丢，玩家重开存档就能立刻减持 >5% 的仓位。
        /// 旧档缺失 ⇒ <c>null</c> ⇒ 读档回落空列表（不生成机构，行为与加 B 之前一致）。
        /// </summary>
        public List<InstitutionEntity> Institutions;

        /// <summary>下一家机构的名字 / 风险偏好序号（保证名字不重复、可复现）。</summary>
        public int NextInstitutionSerial;

        /// <summary>最近一次机构增减的公告文案。</summary>
        public string InstitutionNotice;

        public CitizenCashStateData()
        {
            LastSettleDay = -1;
            Institutions = new List<InstitutionEntity>();
            InstitutionNotice = string.Empty;
        }
    }

    /// <summary>
    /// 集合竞价 / 隔夜挂单的存档块。
    ///
    /// ⚠️ 存档结构版本（`kSchemaVersion` / `kCurrentSchemaVersion`）**不升**：
    /// 这是纯新增字段，Newtonsoft 对缺失字段走构造函数的默认值，旧档读入即"空队列"。
    /// </summary>
    [Serializable]
    public sealed class AuctionStateData
    {
        /// <summary>未成交 / 未撤销的挂单队列（玩家 + 市民）。</summary>
        public List<AuctionOrder> Orders;

        /// <summary>最近一次执行过 09:30 开盘撮合的游戏日（-1 = 还没撮合过，防止同一天重复撮合）。</summary>
        public int LastMatchDay;

        /// <summary>最近一次执行过 15:00 收盘失效的游戏日（-1 = 还没执行过）。</summary>
        public int LastExpireDay;

        /// <summary>最近一次生成市民集合竞价挂单的游戏日（-1 = 还没生成过，保证每天只生成一次）。</summary>
        public int LastCitizenDay;

        /// <summary>
        /// 旧档兼容字段：历史上存"开盘撮合后剩余**买**量累计"。
        ///
        /// 封单队列已由 `SealedOrderBook.cs` / `SealedOrderRules` 实现，唯一事实来源是各标的的
        /// `SealedBuyOrders` / `SealedSellOrders`；本字段现在只在导出时写入全市场合计的只读镜像，
        /// 读档**不**用它还原（见 `ExportAuctionState` / `ImportAuctionState`）。
        /// </summary>
        public double SealedBuyVolume;

        /// <summary>旧档兼容字段：开盘剩余**卖**量累计（语义同上，不参与读档还原）。</summary>
        public double SealedSellVolume;

        /// <summary>隔夜单买卖比给出的**次日** herd 偏置（一次性，结算后清零）。</summary>
        public double OvernightHerdBias;

        /// <summary>隔夜单买卖比给出的**次日** panic 偏置（一次性，结算后清零）。</summary>
        public double OvernightPanicBias;

        /// <summary>本 tick 推给行情的 herd 反馈（带衰减，存档只为读档后不突然归零）。</summary>
        public double HerdFeedback;

        /// <summary>本 tick 推给行情的 panic 反馈（同上）。</summary>
        public double PanicFeedback;

        public AuctionStateData()
        {
            Orders = new List<AuctionOrder>();
            LastMatchDay = -1;
            LastExpireDay = -1;
            LastCitizenDay = -1;
        }
    }

    /// <summary>
    /// 基金经理（轻量版）的**只读快照行**（写 ext.funds）。
    /// 数字全部由 FundRules / ExchangeStore 算好，前端不得自算净值、费用或盈亏。
    /// </summary>
    public sealed class FundRowView
    {
        public string Id;
        public string Name;
        public int Strategy;
        public string StrategyName;
        /// <summary>1 = 接受外部申购。</summary>
        public int Open;
        public double Nav;
        public double TotalShares;
        public double PlayerShares;
        public double ExternalShares;
        public double Aum;
        public double Cash;
        public double DayPnl;
        public double TotalPnl;
        public double MgmtFeePaid;
        public double PerfFeePaid;
        /// <summary>外部份额高水位金额（业绩报酬只对超过它的部分收）。</summary>
        public double ExternalHighWaterValue;
        /// <summary>累计市民交易费（费用沉淀，守恒等式单独计）。</summary>
        public double CitizenFeePaid;
        public double MgmtFeeAnnual;
        public double HighWaterNav;
        public int CreatedDay;
        public int LastRebalanceDay;
        public int LowNavDays;
        public double SettlementShortfall;
        public string Notice;
        /// <summary>1 = 已清盘（只保留当天一行用于提示）。</summary>
        public int Closed;

        /// <summary>净值曲线（逗号分隔，最新在最后；供界面画迷你走势）。</summary>
        public string NavHistory;
        /// <summary>净值序列最大回撤（0–1）。</summary>
        public double Drawdown;
        /// <summary>策略权重（`SYM:35.0/SYM2:25.0`，只读展示）。</summary>
        public string Basket;
        /// <summary>当前生效的调仓成本率（随规模上浮，0.001–0.003）。</summary>
        public double RebalanceCostRate;
        /// <summary>近 3 日简报覆盖的天数（0–3）。</summary>
        public int ReportDays;
        /// <summary>近 3 日累计净值收益（已扣费用）。</summary>
        public double ReportReturn;
        /// <summary>近 3 日策略盈亏合计。</summary>
        public double ReportPnl;
        /// <summary>近 3 日成本合计（管理费 + 业绩报酬 + 调仓）。</summary>
        public double ReportFee;
        /// <summary>近 3 日外部净流合计（申购为正、赎回为负）。</summary>
        public double ReportFlow;

        public FundRowView()
        {
            Id = string.Empty;
            Name = string.Empty;
            StrategyName = string.Empty;
            Notice = string.Empty;
            NavHistory = string.Empty;
            Basket = string.Empty;
        }
    }
}
