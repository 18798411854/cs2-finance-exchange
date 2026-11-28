using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **风险警示与退市状态机**（参照上交所 / 深交所《股票上市规则》第九章）。
    ///
    ///     Normal（正常）→ ST（其他风险警示）→ *ST（退市风险警示）→ Delisting（退市整理期）→ Delisted（终止上市）
    ///                                          ↑
    ///                              摘帽（撤销 ST/*ST，需玩家批准）
    ///                              重组上市（借壳，需玩家批准）
    ///
    /// ⚠️ 与 <see cref="Board"/> 的关系：<see cref="Board.RiskWarning"/> 是**交易制度**维度
    /// （决定涨跌停倍率 0.5），本状态机是**上市资格**维度。两者在本模组里**联动但不合并**：
    /// 状态进入 ST/*ST 时把 Board 切到 RiskWarning 以获得 ±5%，摘帽时切回主板。
    ///
    /// ⚠️ 与 <see cref="MarketAsset.Delisted"/> 的关系：`Delisted` 是**底层"停止交易"标记**
    /// （并购吸收退市与本规则体系共用），本枚举是**监管语义**。整理期（Delisting）刻意
    /// **不置** `Delisted`（真 A 股整理期仍可交易、只能卖出），整理期结束才置。
    /// 并购实现刻意不改（铁律：不碰 SettleMergers/ApproveMerger）——它继续直接用 `Delisted`，
    /// 因此并购退市的 <see cref="RiskWarningState"/> 停在 Normal，由界面按 `delisted` 键显示。
    /// </summary>
    [Serializable]
    public enum RiskWarningState
    {
        /// <summary>正常上市。</summary>
        Normal = 0,

        /// <summary>其他风险警示（ST），主板涨跌停 ±5%。</summary>
        St = 1,

        /// <summary>退市风险警示（*ST），主板涨跌停 ±5%。</summary>
        StarSt = 2,

        /// <summary>退市整理期（可卖出、不可开仓；前若干日无涨跌幅限制）。</summary>
        Delisting = 3,

        /// <summary>终止上市（停止交易）。</summary>
        Delisted = 4
    }

    /// <summary>
    /// **全部阈值常量**（授权口径：按游戏实际规模换算，不用 A 股绝对数）。
    ///
    /// 为什么必须集中定义：这些阈值散落会让"刚好触发 / 刚好不触发"的断言无法互相印证，
    /// 也会让玩家质疑"为什么这只票退了那只没退"。**任何阈值只能在这里改。**
    ///
    /// 换算依据（实测快照量级）：股价 10–100 元、单只总股本 960 万（本地）～数亿股（内置）、
    /// 单只市值 3.2 亿（FOR 实测 327,360,000）、日成交量几万～几十万股、一个游戏日 ≈ 288 tick。
    /// </summary>
    public static class RiskWarningThresholds
    {
        // =====================================================================
        // 交易类退市（直接终止上市，**没有 *ST 缓冲**）
        // =====================================================================

        /// <summary>
        /// **面值退市·价格下限**。
        /// 真实规则：连续 20 个交易日每日收盘价 &lt; 1 元 ⇒ 终止上市。
        /// 游戏内采用：价格阈值仍为 **1 元**（保留经典的"一元退市"），天数减半到 <see cref="ParValueDays"/>。
        /// 换算理由：1 元是 A 股最具辨识度的规则符号，且本模组股价区间 10–100 元，
        /// 跌到 1 元以下本身就是极端情形；只压缩天数以匹配更快的游戏节奏。
        /// </summary>
        public const double ParValuePrice = 1.0d;

        /// <summary>面值退市所需连续交易日数（真实 20 → 游戏 10）。</summary>
        public const int ParValueDays = 10;

        /// <summary>
        /// **市值退市·市值下限**（元）。
        /// 真实规则：连续 20 个交易日每日市值 &lt; 3 亿元 ⇒ 终止上市。
        /// 游戏内采用：**5,000 万元** × <see cref="MarketCapDays"/> 个交易日。
        /// 换算理由：3 亿对本地小公司（总股本约 960 万股）几乎等于"永不触发"，
        /// 5,000 万才筛得出真正的壳公司 —— 实测本地标的发行市值约 0.5–2 亿，跌破 5,000 万属于实质性缩水。
        /// </summary>
        public const double MarketCapFloor = 50000000d;

        /// <summary>市值退市所需连续交易日数（真实 20 → 游戏 15）。</summary>
        public const int MarketCapDays = 15;

        /// <summary>
        /// **成交量退市·成交量下限**（股 / **每拍平均**）。
        /// 真实规则：连续 120 个交易日累计成交量 &lt; 500 万股 ⇒ 终止上市。
        /// 游戏内采用：**连续 30 个交易日「每日每拍平均成交量」&lt; 6 万股**。
        ///
        /// 换算理由（**探针实测标定**，见 <c>tests\run-risk-probe.cmd</c>）：
        ///   · 实测正常股票每拍成交量 = 89,040 ～ 282,699 股（112 个样本，中位数 132,634）；
        ///   · 6 万股 = 实测下限的 **0.67 倍** ⇒ 正常标的有 1.48 倍安全边际，**不会误伤**；
        ///   · ST/*ST 的流动性系数 0.6 会把下限压到 89,040 × 0.6 = **53,424 股** ⇒ 低于 6 万，
        ///     即"被实施风险警示 + 本身就清淡"的标的会真的在 30 日后触发成交量退市。
        ///
        /// ⚠️ 为什么不用日线蜡烛里的 Volume：它是当日**所有 tick 之和**，
        /// 8 tick/日实测 ≈ 90 万～230 万股、真实 288 tick/日 ≈ 3000 万股以上 ⇒
        /// 同一个绝对阈值在测试与游戏里表现完全不同。改用"每拍平均"后跨节奏可比。
        ///
        /// ⚠️ 为什么不再保留"500 万股"这个数：按累计口径换算到本模组会大于任何真实成交量
        /// （实测每日累计 90 万～230 万股），**任何标的都会在 30 日内被退市** ✗。
        /// </summary>
        public const double VolumeFloorShares = 60000d;

        /// <summary>成交量退市所需连续交易日数（真实 120 → 游戏 30）。</summary>
        public const int VolumeDays = 30;

        // =====================================================================
        // 财务类风险警示（**替代口径**）
        //
        // ⚠️ 诚实声明：本游戏**没有财报系统**（没有营收 / 净利润 / 净资产 / 审计意见）。
        // 因此按授权改用两个可观测代理：
        //   ① 资金流：市民净持股变动 × 价格 ÷ 流通市值，逐日累加（数据源 CitizenHeldShares）；
        //   ② 价格跌幅：日线收盘价的窗口涨跌幅（数据源 DailyCandles）。
        // 替代关系：真实"净利润为负 + 营收 &lt; 1 亿" ≈ "资金持续净流出 + 股价持续下跌"，
        // 即用**市场对基本面的定价结果**替代**基本面报表本身**。这是游戏化简化，已在报告中写明。
        // =====================================================================

        /// <summary>
        /// **ST·资金净流出**：连续 N 个交易日累计净流出占流通市值比例上限。
        /// 真实规则：最近年度净利润为负 **且** 营业收入 &lt; 1 亿元（或净资产为负 / 审计保留意见）。
        /// 游戏内采用：连续 <see cref="StOutflowDays"/> 个交易日累计净流出 &gt; <see cref="StOutflowRatio"/>。
        /// 换算理由：亏损公司在真实市场表现为持续被资金抛弃，15% 的流通市值流出是"实质性失血"。
        /// </summary>
        public const int StOutflowDays = 5;

        /// <summary>ST·资金净流出比例阈值（占流通市值）。</summary>
        public const double StOutflowRatio = 0.15d;

        /// <summary>
        /// **ST·股价跌幅**：窗口天数。
        /// 真实规则：同上（净利润为负 + 营收 &lt; 1 亿）。
        /// 游戏内采用：<see cref="StDrawdownDays"/> 个交易日内跌幅 &gt; <see cref="StDrawdownRatio"/>。
        /// 换算理由：跌幅是"市场已判定基本面恶化"的直接证据，与资金流互为交叉验证。
        /// </summary>
        public const int StDrawdownDays = 20;

        /// <summary>ST·股价跌幅阈值（窗口内跌幅，正数表示下跌比例）。</summary>
        public const double StDrawdownRatio = 0.40d;

        /// <summary>
        /// **\*ST·资金净流出**：连续 N 个交易日累计净流出比例上限。
        /// 真实规则：净利润 / 净资产**连续两年**为负。
        /// 游戏内采用：连续 <see cref="StarStOutflowDays"/> 个交易日累计净流出 &gt; <see cref="StarStOutflowRatio"/>。
        /// 换算理由：比 ST 档更长窗口 + 更大比例，对应"连续两年"的严重程度升级。
        /// </summary>
        public const int StarStOutflowDays = 15;

        /// <summary>*ST·资金净流出比例阈值。</summary>
        public const double StarStOutflowRatio = 0.25d;

        /// <summary>
        /// **\*ST·股价跌幅**：窗口天数（真实"连续两年亏损" → 游戏 30 日）。
        /// </summary>
        public const int StarStDrawdownDays = 30;

        /// <summary>*ST·股价跌幅阈值（真实连续两年亏损 → 游戏窗口内跌幅 &gt; 55%）。</summary>
        public const double StarStDrawdownRatio = 0.55d;

        // =====================================================================
        // 摘帽（撤销 ST/*ST）
        //
        // 真实规则：最近年度净利润为正 **且** 净资产为正 **且** 营业收入 ≥ 1 亿元；
        //          或完成重大资产重组。
        // 游戏内采用：连续 N 日净流入 &gt; R **且** 10 日涨幅 &gt; 15%，**且** 需玩家批准。
        // 换算理由：与 ST 触发条件**严格对称**（流出 → 流入、下跌 → 上涨），
        // 否则会出现"触发容易、摘帽不可能"或反之的单向失衡。
        // =====================================================================

        /// <summary>摘帽·资金净流入所需连续交易日数。</summary>
        public const int RemoveWarningInflowDays = 5;

        /// <summary>摘帽·资金净流入比例阈值（占流通市值）。</summary>
        public const double RemoveWarningInflowRatio = 0.10d;

        /// <summary>摘帽·股价涨幅窗口天数。</summary>
        public const int RemoveWarningRallyDays = 10;

        /// <summary>摘帽·股价涨幅阈值（窗口内涨幅）。</summary>
        public const double RemoveWarningRallyRatio = 0.15d;

        // =====================================================================
        // 退市整理期
        // =====================================================================

        /// <summary>
        /// 整理期长度（交易日）。真实 30 → 游戏 10。
        /// 换算理由：30 个游戏日对玩家太久（一个游戏年只有 12 天），10 天足够观察"出逃"过程。
        /// </summary>
        public const int DelistingPeriodDays = 10;

        /// <summary>
        /// 整理期前 N 日**无涨跌幅限制**。真实 5 日 → 游戏 2 日。
        /// 换算理由：与 10 日整理期同比例缩放（30:5 = 10:1.67，取整为 2）。
        /// </summary>
        public const int DelistingNoLimitDays = 2;

        // =====================================================================
        // 市场影响
        // =====================================================================

        /// <summary>
        /// ST / *ST 的涨跌幅倍率（相对全市场默认 10% ⇒ **±5%**）。真实规则，不换算。
        /// 与 <see cref="BoardRules.LimitRatio"/> 的 <see cref="Board.RiskWarning"/> = 0.5 同一口径。
        /// </summary>
        public const double WarningPriceLimitRatio = 0.5d;

        /// <summary>整理期在"无限制日"结束后的涨跌幅倍率：主板 ±10%（真实规则）。</summary>
        public const double DelistingPriceLimitRatio = 1.0d;

        /// <summary>
        /// ST / *ST 的成交量系数（流动性下降）。真实市场 ST 股换手显著低于主板，取 0.6。
        /// </summary>
        public const double WarningVolumeFactor = 0.6d;

        // =====================================================================
        // 市民情绪联动
        // =====================================================================

        /// <summary>实施 ST 的一次性恐慌冲击（0..1，按 kPanicMemoryDecay 衰减）。</summary>
        public const double StPanicImpulse = 0.35d;

        /// <summary>实施 ST 的从众/持有意愿冲击（负 = 折价抛压）。</summary>
        public const double StHerdImpulse = -0.10d;

        /// <summary>实施 *ST 的一次性恐慌冲击（更强）。</summary>
        public const double StarStPanicImpulse = 0.60d;

        /// <summary>实施 *ST 的从众冲击（更强的折价抛压）。</summary>
        public const double StarStHerdImpulse = -0.25d;

        /// <summary>强制退市：恐慌顶格。</summary>
        public const double ForceDelistPanicImpulse = 1.0d;

        /// <summary>
        /// 强制退市：市民强制减持（"退市前出逃"）。
        /// 实现口径：通过从众冲击把市民目标权重压到接近 0，由
        /// <c>MarketEngine.DistributeCitizenHoldings</c> 在随后数拍真实卖出 ——
        /// 本模组的市民持仓是**聚合模拟**，没有逐笔强制卖单，这是诚实的近似。
        /// </summary>
        public const double ForceDelistHerdImpulse = -0.75d;

        /// <summary>摘帽：herd 正向冲击（情绪修复）。</summary>
        public const double RemoveWarningHerdImpulse = 0.30d;

        /// <summary>摘帽同时清掉的恐慌残留比例（1 = 全清）。</summary>
        public const double RemoveWarningPanicClear = 1.0d;

        /// <summary>重组上市：herd 强正向（重组预期）。</summary>
        public const double RestructuringHerdImpulse = 0.60d;

        /// <summary>
        /// ST 对市民**目标权重**的持续削减系数（kStWeightCut）。
        /// 语义：panic = 1 时目标权重 ×(1 − 0.5) = ×0.5。持续持有意愿下降。
        /// </summary>
        public const double StWeightCut = 0.50d;

        /// <summary>*ST 对市民目标权重的持续削减系数（kStarStWeightCut）。</summary>
        public const double StarStWeightCut = 0.70d;

        // =====================================================================
        // 外溢
        // =====================================================================

        /// <summary>
        /// **玩家手动退市**才允许外溢的全市场恐慌阈值：该标的市值占全市场市值 &gt; 5%。
        /// 个股级事件（ST/*ST/摘帽/重组）**一律不外溢** —— 这是玩家明确要求。
        /// </summary>
        public const double PlayerDelistSpilloverMarketCapShare = 0.05d;

        /// <summary>
        /// 外溢强度：市值占比每超出 1%，全市场 panic 增加该值（夹到 <see cref="SpilloverPanicMax"/>）。
        /// </summary>
        public const double PlayerDelistSpilloverPerShare = 0.08d;

        /// <summary>外溢 panic 的硬上限（"轻微外溢"）。</summary>
        public const double SpilloverPanicMax = 0.12d;

        /// <summary>涨跌幅倍率的下限（防止倍率被写成 0 而变成"不限制"）。</summary>
        public const double MinPriceLimitRatio = 0.01d;
    }

    /// <summary>
    /// 规则判定输入：**单支标的**的一组可观测序列。纯数据，无副作用，便于单测直接构造。
    ///
    /// 序列约定：**旧 → 新**（末尾是最近一个交易日）。
    /// 三个序列长度可以不等（成交量序列可能比收盘价序列短），逐条规则各自取尾部窗口。
    /// </summary>
    [Serializable]
    public sealed class RiskRuleInput
    {
        /// <summary>标的 id（诊断 / 日志用）。</summary>
        public string AssetId;

        /// <summary>交易代码。</summary>
        public string Symbol;

        /// <summary>现价。</summary>
        public double Price;

        /// <summary>总股本（股）。</summary>
        public double Shares;

        /// <summary>总市值（元）= 现价 × 总股本。</summary>
        public double MarketCap;

        /// <summary>
        /// 流通市值（元）：市民持有的真实股数 × 现价。
        /// 资金流比例的分母。为 0（旧档 / 市民未持仓）时退回 <see cref="MarketCap"/>。
        /// </summary>
        public double FloatMarketCap;

        /// <summary>日线收盘价序列（旧 → 新）。</summary>
        public List<double> DailyCloses;

        /// <summary>日线成交量序列（旧 → 新，单位：股）。</summary>
        public List<double> DailyVolumes;

        /// <summary>每日资金净流入占流通市值的比例序列（旧 → 新；正 = 净流入）。</summary>
        public List<double> DailyNetFlowRatios;

        public RiskRuleInput()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            DailyCloses = new List<double>();
            DailyVolumes = new List<double>();
            DailyNetFlowRatios = new List<double>();
        }

        /// <summary>资金流比例的分母（<see cref="FloatMarketCap"/> 为 0 时退回总市值）。</summary>
        public double FlowDenominator
        {
            get
            {
                if (FloatMarketCap > 0.0001d)
                {
                    return FloatMarketCap;
                }

                return MarketCap > 0.0001d ? MarketCap : 0d;
            }
        }
    }

    /// <summary>
    /// 一次判定的结果。**纯数据**：由 <see cref="RiskWarningRules.Evaluate"/> 填出，
    /// 供调用方决定是否落地（日志 / 状态迁移 / 情绪冲击）。
    /// </summary>
    [Serializable]
    public sealed class RiskDecision
    {
        /// <summary>判定出的目标状态。与当前状态相同 = 无变化。</summary>
        public RiskWarningState Target;

        /// <summary>触发原因代码（见 <see cref="RiskWarningReason"/>）。</summary>
        public string ReasonCode;

        /// <summary>触发原因文案（中文，供界面 / 日志）。</summary>
        public string ReasonText;

        /// <summary>触发的观测值（跌幅比例 / 流出比例 / 市值 / 成交量 / 价格）。</summary>
        public double Value;

        /// <summary>对应阈值。</summary>
        public double Threshold;

        /// <summary>已达成的连续窗口长度。</summary>
        public int Streak;

        /// <summary>该规则要求的窗口长度。</summary>
        public int RequiredDays;

        public RiskDecision()
        {
            Target = RiskWarningState.Normal;
            ReasonCode = string.Empty;
            ReasonText = string.Empty;
        }
    }

    /// <summary>
    /// 一条**风险警示 / 退市执行日志**（玩家手动操作与自动判定共用）。
    ///
    /// 为什么要单独一条记录而不是只写诊断日志：
    ///   ① 玩家要求"每次操作要有原因说明、执行日志、Revision 递增"，诊断日志不进存档；
    ///   ② 界面「风险警示与退市」区要显示"谁在什么时候把哪只票 ST 了"。
    /// </summary>
    [Serializable]
    public sealed class RiskActionRecord
    {
        /// <summary>执行时的游戏日。</summary>
        public int DayIndex;

        /// <summary>执行时的市场 revision（断言：每次操作必须递增）。</summary>
        public int Revision;

        /// <summary>标的 id。</summary>
        public string AssetId;

        /// <summary>交易代码（界面直接显示）。</summary>
        public string Symbol;

        /// <summary>操作代码（见 <see cref="RiskActionKind"/>）。</summary>
        public string Action;

        /// <summary>操作前状态。</summary>
        public int FromState;

        /// <summary>操作后状态。</summary>
        public int ToState;

        /// <summary>原因说明（玩家可留空）。</summary>
        public string Reason;

        /// <summary>是否玩家手动操作（false = 每日结算自动判定）。</summary>
        public bool Manual;

        public RiskActionRecord()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Action = string.Empty;
            Reason = string.Empty;
        }
    }

    /// <summary>操作代码（**固定文案**，界面与存档共用）。</summary>
    public static class RiskActionKind
    {
        /// <summary>实施其他风险警示（ST）。</summary>
        public const string ImplementSt = "st";

        /// <summary>实施退市风险警示（*ST）。</summary>
        public const string ImplementStarSt = "starSt";

        /// <summary>强制退市（进入退市整理期）。</summary>
        public const string ForceDelist = "delist";

        /// <summary>摘帽（撤销风险警示，回到正常上市）。</summary>
        public const string RemoveWarning = "removeWarning";

        /// <summary>批准重组上市（借壳）。</summary>
        public const string Restructuring = "restructuring";

        /// <summary>整理期结束 ⇒ 终止上市（自动）。</summary>
        public const string TerminateListing = "terminateListing";

        /// <summary>每日结算自动判定出的状态升级。</summary>
        public const string AutoEscalate = "autoEscalate";
    }

    /// <summary>触发原因代码（**固定文案**，界面与日志直接使用）。</summary>
    public static class RiskWarningReason
    {
        /// <summary>面值退市：连续 N 日收盘 &lt; 1 元。</summary>
        public const string ParValue = "parValue";

        /// <summary>市值退市：连续 N 日市值 &lt; 5,000 万。</summary>
        public const string MarketCap = "marketCap";

        /// <summary>成交量退市：连续 N 日成交量 &lt; 20 万股。</summary>
        public const string Volume = "volume";

        /// <summary>ST/*ST：资金持续净流出。</summary>
        public const string Outflow = "outflow";

        /// <summary>ST/*ST：窗口内股价跌幅达标。</summary>
        public const string Drawdown = "drawdown";

        /// <summary>玩家手动操作。</summary>
        public const string Manual = "manual";

        /// <summary>摘帽：资金净流入 + 股价上涨达标。</summary>
        public const string Recovery = "recovery";

        /// <summary>摘帽：完成重大资产重组（玩家批准）。</summary>
        public const string Restructuring = "restructuring";
    }

    /// <summary>
    /// **风险警示与退市规则引擎**（纯函数集合）。
    ///
    /// 为什么做成纯函数：① 与 <see cref="BoardRules"/> / <c>PanicOf</c> / <c>HerdOf</c> 同风格；
    /// ② "刚好触发 / 刚好不触发"的断言可以直接构造序列，不依赖行情推进的随机性；
    /// ③ 落地（改状态 / 记日志 / 打情绪冲击）全部由调用方 <c>ExchangeStore</c> 负责。
    /// </summary>
    public static class RiskWarningRules
    {
        // =====================================================================
        // 通用工具
        // =====================================================================

        /// <summary>把倍率夹到 [<see cref="RiskWarningThresholds.MinPriceLimitRatio"/>, 100]。</summary>
        public static double ClampRatio(double ratio)
        {
            if (double.IsNaN(ratio) || double.IsInfinity(ratio))
            {
                return 1d;
            }

            if (ratio < RiskWarningThresholds.MinPriceLimitRatio)
            {
                return RiskWarningThresholds.MinPriceLimitRatio;
            }

            return ratio > 100d ? 100d : ratio;
        }

        /// <summary>
        /// 尾部窗口的**总和**：取序列最后 <paramref name="days"/> 个非 NaN / 非 Infinity 值求和。
        /// 序列不足 <paramref name="days"/> 个 ⇒ 返回 0 且 <paramref name="complete"/> = false
        /// （旧档 / 新标的**不得**因为"没有历史"就被退市）。
        /// </summary>
        public static double TrailingSum(List<double> series, int days, out bool complete)
        {
            complete = false;
            if (series == null || days <= 0)
            {
                return 0d;
            }

            if (series.Count < days)
            {
                return 0d;
            }

            double sum = 0d;
            int taken = 0;
            for (int i = series.Count - 1; i >= 0 && taken < days; i--)
            {
                double value = series[i];
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    return 0d;
                }

                sum += value;
                taken += 1;
            }

            complete = taken == days;
            return complete ? sum : 0d;
        }

        /// <summary>
        /// 尾部**连续**满足 <paramref name="predicate"/> 的元素个数（从最后一个往前数，遇到不满足即停）。
        /// 返回 0 表示最近一日就不满足。
        /// </summary>
        public static int TrailingStreak(List<double> series, Func<double, bool> predicate)
        {
            if (series == null || predicate == null || series.Count == 0)
            {
                return 0;
            }

            int streak = 0;
            for (int i = series.Count - 1; i >= 0; i--)
            {
                double value = series[i];
                if (double.IsNaN(value) || double.IsInfinity(value) || !predicate(value))
                {
                    break;
                }

                streak += 1;
            }

            return streak;
        }

        /// <summary>
        /// 窗口涨跌幅：取序列最后 <paramref name="days"/> 个收盘价，返回
        /// `末尾收盘 ÷ 窗口首收盘 − 1`（负 = 下跌）。
        /// 序列不足 ⇒ 返回 0 且 <paramref name="complete"/> = false。
        /// </summary>
        public static double WindowReturn(List<double> closes, int days, out bool complete)
        {
            complete = false;
            if (closes == null || days < 2 || closes.Count < days)
            {
                return 0d;
            }

            double last = closes[closes.Count - 1];
            double first = closes[closes.Count - days];
            if (double.IsNaN(last) || double.IsInfinity(last)
                || double.IsNaN(first) || double.IsInfinity(first)
                || first <= 0.0001d)
            {
                return 0d;
            }

            complete = true;
            return last / first - 1d;
        }

        // =====================================================================
        // 交易类退市（三条，**直接终止上市**，没有 *ST 缓冲）
        // =====================================================================

        /// <summary>
        /// ⑤ 面值退市：连续 <see cref="RiskWarningThresholds.ParValueDays"/> 个交易日收盘价 &lt; 1 元。
        /// 用**日线收盘序列**判定（不是现价），与真实规则"每日收盘价"一致。
        /// </summary>
        public static bool IsParValueDelisting(RiskRuleInput input, out int streak, out double lastClose)
        {
            streak = 0;
            lastClose = 0d;
            if (input == null || input.DailyCloses == null || input.DailyCloses.Count == 0)
            {
                return false;
            }

            lastClose = input.DailyCloses[input.DailyCloses.Count - 1];
            double floor = RiskWarningThresholds.ParValuePrice;
            streak = TrailingStreak(input.DailyCloses, delegate(double close) { return close < floor; });
            return streak >= RiskWarningThresholds.ParValueDays;
        }

        /// <summary>
        /// ⑥ 市值退市：连续 <see cref="RiskWarningThresholds.MarketCapDays"/> 个交易日
        /// 收盘市值 &lt; <see cref="RiskWarningThresholds.MarketCapFloor"/>。
        ///
        /// 口径：市值 = 当日收盘价 × **当前总股本**。本模组总股本在两次并购之间为常量，
        /// 因此用当前股本回溯历史市值与逐日真实市值等价（并购会重置标的，不跨并购累积）。
        /// </summary>
        public static bool IsMarketCapDelisting(RiskRuleInput input, out int streak, out double lastMarketCap)
        {
            streak = 0;
            lastMarketCap = 0d;
            if (input == null || input.DailyCloses == null || input.DailyCloses.Count == 0 || input.Shares <= 0.0001d)
            {
                return false;
            }

            double floor = RiskWarningThresholds.MarketCapFloor;
            double shares = input.Shares;
            streak = TrailingStreak(input.DailyCloses, delegate(double close)
            {
                return close * shares < floor;
            });
            lastMarketCap = input.DailyCloses[input.DailyCloses.Count - 1] * shares;
            return streak >= RiskWarningThresholds.MarketCapDays;
        }

        /// <summary>
        /// ⑦ 成交量退市：连续 <see cref="RiskWarningThresholds.VolumeDays"/> 个交易日
        /// **每日每拍平均成交量** &lt; <see cref="RiskWarningThresholds.VolumeFloorShares"/>。
        ///
        /// ⚠️ 真实规则是"120 日**累计** &lt; 500 万股"，本模组换算为"每拍平均 &lt; 6 万股 × 30 日"
        /// （换算式与探针实测数字见常量注释）。
        /// 调用方必须喂**每拍平均**序列（<c>MarketAsset.RiskDailyAvgVolumes</c>），
        /// **不能**喂日线蜡烛的 Volume（那是当日所有 tick 之和，随每日 tick 数不同而差 36 倍）。
        /// </summary>
        public static bool IsVolumeDelisting(RiskRuleInput input, out int streak, out double lastVolume)
        {
            streak = 0;
            lastVolume = 0d;
            if (input == null || input.DailyVolumes == null || input.DailyVolumes.Count == 0)
            {
                return false;
            }

            lastVolume = input.DailyVolumes[input.DailyVolumes.Count - 1];
            double floor = RiskWarningThresholds.VolumeFloorShares;
            streak = TrailingStreak(input.DailyVolumes, delegate(double volume) { return volume < floor; });
            return streak >= RiskWarningThresholds.VolumeDays;
        }

        // =====================================================================
        // 资金流类判定（ST / *ST / 摘帽的替代口径）
        // =====================================================================

        /// <summary>
        /// 尾部 "连续 N 日累计净流出比例 &gt; 阈值" 判定。
        ///
        /// 口径：取序列最后 N 个日净流入比例求和，若 `-sum &gt; threshold`（累计净流出超过阈值）
        /// 且 `N` 个样本**都**是负的（"持续"流出，不是单日砸盘）⇒ 命中。
        /// 返回值为累计净流出比例（正数）。
        /// </summary>
        public static bool OutflowMatches(RiskRuleInput input, int days, double threshold, out double outflow)
        {
            outflow = 0d;
            if (input == null || input.DailyNetFlowRatios == null || days <= 0)
            {
                return false;
            }

            List<double> series = input.DailyNetFlowRatios;
            if (series.Count < days)
            {
                return false;
            }

            bool allOut = true;
            double sum = 0d;
            int taken = 0;
            for (int i = series.Count - 1; i >= 0 && taken < days; i--)
            {
                double value = series[i];
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    return false;
                }

                if (value >= 0d)
                {
                    allOut = false;
                }

                sum += value;
                taken += 1;
            }

            outflow = -sum;
            return allOut && outflow > threshold;
        }

        /// <summary>尾部 "连续 N 日累计净流入比例 &gt; 阈值" 判定（摘帽用），返回累计净流入比例。</summary>
        public static bool InflowMatches(RiskRuleInput input, int days, double threshold, out double inflow)
        {
            inflow = 0d;
            if (input == null || input.DailyNetFlowRatios == null || days <= 0)
            {
                return false;
            }

            List<double> series = input.DailyNetFlowRatios;
            if (series.Count < days)
            {
                return false;
            }

            bool allIn = true;
            double sum = 0d;
            int taken = 0;
            for (int i = series.Count - 1; i >= 0 && taken < days; i--)
            {
                double value = series[i];
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    return false;
                }

                if (value <= 0d)
                {
                    allIn = false;
                }

                sum += value;
                taken += 1;
            }

            inflow = sum;
            return allIn && inflow > threshold;
        }

        /// <summary>
        /// ① ST 条件：连续 5 日累计净流出 &gt; 15%，**或** 20 日跌幅 &gt; 40%。
        /// </summary>
        public static bool IsStCondition(RiskRuleInput input, out RiskDecision decision)
        {
            decision = null;
            if (input == null)
            {
                return false;
            }

            double outflow;
            if (OutflowMatches(
                input,
                RiskWarningThresholds.StOutflowDays,
                RiskWarningThresholds.StOutflowRatio,
                out outflow))
            {
                decision = new RiskDecision();
                decision.Target = RiskWarningState.St;
                decision.ReasonCode = RiskWarningReason.Outflow;
                decision.Value = outflow;
                decision.Threshold = RiskWarningThresholds.StOutflowRatio;
                decision.Streak = RiskWarningThresholds.StOutflowDays;
                decision.RequiredDays = RiskWarningThresholds.StOutflowDays;
                decision.ReasonText = "连续 " + RiskWarningThresholds.StOutflowDays
                    + " 个交易日累计资金净流出 " + (outflow * 100d).ToString("0.##")
                    + "%（> " + (RiskWarningThresholds.StOutflowRatio * 100d).ToString("0.##") + "%）";
                return true;
            }

            bool complete;
            double windowReturn = WindowReturn(input.DailyCloses, RiskWarningThresholds.StDrawdownDays, out complete);
            double drawdown = -windowReturn;
            if (complete && drawdown > RiskWarningThresholds.StDrawdownRatio)
            {
                decision = new RiskDecision();
                decision.Target = RiskWarningState.St;
                decision.ReasonCode = RiskWarningReason.Drawdown;
                decision.Value = drawdown;
                decision.Threshold = RiskWarningThresholds.StDrawdownRatio;
                decision.Streak = RiskWarningThresholds.StDrawdownDays;
                decision.RequiredDays = RiskWarningThresholds.StDrawdownDays;
                decision.ReasonText = "近 " + RiskWarningThresholds.StDrawdownDays
                    + " 个交易日累计下跌 " + (drawdown * 100d).ToString("0.##")
                    + "%（> " + (RiskWarningThresholds.StDrawdownRatio * 100d).ToString("0.##") + "%）";
                return true;
            }

            return false;
        }

        /// <summary>
        /// ②④ *ST 条件：连续 15 日累计净流出 &gt; 25%，**或** 30 日跌幅 &gt; 55%。
        /// </summary>
        public static bool IsStarStCondition(RiskRuleInput input, out RiskDecision decision)
        {
            decision = null;
            if (input == null)
            {
                return false;
            }

            double outflow;
            if (OutflowMatches(
                input,
                RiskWarningThresholds.StarStOutflowDays,
                RiskWarningThresholds.StarStOutflowRatio,
                out outflow))
            {
                decision = new RiskDecision();
                decision.Target = RiskWarningState.StarSt;
                decision.ReasonCode = RiskWarningReason.Outflow;
                decision.Value = outflow;
                decision.Threshold = RiskWarningThresholds.StarStOutflowRatio;
                decision.Streak = RiskWarningThresholds.StarStOutflowDays;
                decision.RequiredDays = RiskWarningThresholds.StarStOutflowDays;
                decision.ReasonText = "连续 " + RiskWarningThresholds.StarStOutflowDays
                    + " 个交易日累计资金净流出 " + (outflow * 100d).ToString("0.##")
                    + "%（> " + (RiskWarningThresholds.StarStOutflowRatio * 100d).ToString("0.##") + "%）";
                return true;
            }

            bool complete;
            double windowReturn = WindowReturn(input.DailyCloses, RiskWarningThresholds.StarStDrawdownDays, out complete);
            double drawdown = -windowReturn;
            if (complete && drawdown > RiskWarningThresholds.StarStDrawdownRatio)
            {
                decision = new RiskDecision();
                decision.Target = RiskWarningState.StarSt;
                decision.ReasonCode = RiskWarningReason.Drawdown;
                decision.Value = drawdown;
                decision.Threshold = RiskWarningThresholds.StarStDrawdownRatio;
                decision.Streak = RiskWarningThresholds.StarStDrawdownDays;
                decision.RequiredDays = RiskWarningThresholds.StarStDrawdownDays;
                decision.ReasonText = "近 " + RiskWarningThresholds.StarStDrawdownDays
                    + " 个交易日累计下跌 " + (drawdown * 100d).ToString("0.##")
                    + "%（> " + (RiskWarningThresholds.StarStDrawdownRatio * 100d).ToString("0.##") + "%）";
                return true;
            }

            return false;
        }

        /// <summary>
        /// ⑬⑭ 摘帽条件：连续 5 日净流入 &gt; 10%，**且** 10 日涨幅 &gt; 15%。
        ///
        /// 真实规则是"净利润为正 且 净资产为正 且 营收 ≥ 1 亿"，本模组用"资金净流入 + 股价上涨"
        /// 对称替代（见常量注释）。**两项必须同时满足**（真实规则也是"且"）。
        /// 注意：这里只判"财务条件"，**是否真摘帽还要玩家批准**（见 ExchangeStore.RemoveRiskWarning）。
        /// </summary>
        public static bool CanRemoveWarning(RiskRuleInput input, out RiskDecision decision)
        {
            decision = null;
            if (input == null)
            {
                return false;
            }

            double inflow;
            if (!InflowMatches(
                input,
                RiskWarningThresholds.RemoveWarningInflowDays,
                RiskWarningThresholds.RemoveWarningInflowRatio,
                out inflow))
            {
                return false;
            }

            bool complete;
            double rally = WindowReturn(input.DailyCloses, RiskWarningThresholds.RemoveWarningRallyDays, out complete);
            if (!complete || rally <= RiskWarningThresholds.RemoveWarningRallyRatio)
            {
                return false;
            }

            decision = new RiskDecision();
            decision.Target = RiskWarningState.Normal;
            decision.ReasonCode = RiskWarningReason.Recovery;
            decision.Value = inflow;
            decision.Threshold = RiskWarningThresholds.RemoveWarningInflowRatio;
            decision.Streak = RiskWarningThresholds.RemoveWarningInflowDays;
            decision.RequiredDays = RiskWarningThresholds.RemoveWarningInflowDays;
            decision.ReasonText = "连续 " + RiskWarningThresholds.RemoveWarningInflowDays
                + " 个交易日累计资金净流入 " + (inflow * 100d).ToString("0.##")
                + "%（> " + (RiskWarningThresholds.RemoveWarningInflowRatio * 100d).ToString("0.##")
                + "%）且近 " + RiskWarningThresholds.RemoveWarningRallyDays
                + " 个交易日上涨 " + (rally * 100d).ToString("0.##")
                + "%（> " + (RiskWarningThresholds.RemoveWarningRallyRatio * 100d).ToString("0.##") + "%）";
            return true;
        }

        // =====================================================================
        // 总判定
        // =====================================================================

        /// <summary>
        /// 一次完整判定（每日结算调用一次）。
        ///
        /// **判定顺序（不可交换）**：
        ///   1) 交易类退市（面值 / 市值 / 成交量）⇒ 直接 <see cref="RiskWarningState.Delisting"/>，
        ///      **没有 *ST 缓冲**（真实规则如此）；
        ///   2) *ST 条件 ⇒ <see cref="RiskWarningState.StarSt"/>；
        ///   3) ST 条件 ⇒ <see cref="RiskWarningState.St"/>；
        ///   4) 都不满足 ⇒ 返回 <see cref="RiskWarningState.Normal"/>（= "无变化"，
        ///      调用方按"不自动降级"处理 —— 摘帽必须玩家批准）。
        ///
        /// 返回 false ⇒ 无任何条件命中（<paramref name="decision"/> = null）。
        /// </summary>
        public static bool Evaluate(RiskRuleInput input, out RiskDecision decision)
        {
            decision = null;
            if (input == null)
            {
                return false;
            }

            // 1) 交易类退市：三条**并列**，任一命中即终止上市。
            int streak;
            double lastClose;
            if (IsParValueDelisting(input, out streak, out lastClose))
            {
                decision = new RiskDecision();
                decision.Target = RiskWarningState.Delisting;
                decision.ReasonCode = RiskWarningReason.ParValue;
                decision.Value = lastClose;
                decision.Threshold = RiskWarningThresholds.ParValuePrice;
                decision.Streak = streak;
                decision.RequiredDays = RiskWarningThresholds.ParValueDays;
                decision.ReasonText = "连续 " + streak + " 个交易日收盘价低于 "
                    + RiskWarningThresholds.ParValuePrice.ToString("0.##") + " 元（面值退市）";
                return true;
            }

            double lastMarketCap;
            if (IsMarketCapDelisting(input, out streak, out lastMarketCap))
            {
                decision = new RiskDecision();
                decision.Target = RiskWarningState.Delisting;
                decision.ReasonCode = RiskWarningReason.MarketCap;
                decision.Value = lastMarketCap;
                decision.Threshold = RiskWarningThresholds.MarketCapFloor;
                decision.Streak = streak;
                decision.RequiredDays = RiskWarningThresholds.MarketCapDays;
                decision.ReasonText = "连续 " + streak + " 个交易日市值低于 "
                    + (RiskWarningThresholds.MarketCapFloor / 10000d).ToString("0.##") + " 万元（市值退市）";
                return true;
            }

            double lastVolume;
            if (IsVolumeDelisting(input, out streak, out lastVolume))
            {
                decision = new RiskDecision();
                decision.Target = RiskWarningState.Delisting;
                decision.ReasonCode = RiskWarningReason.Volume;
                decision.Value = lastVolume;
                decision.Threshold = RiskWarningThresholds.VolumeFloorShares;
                decision.Streak = streak;
                decision.RequiredDays = RiskWarningThresholds.VolumeDays;
                decision.ReasonText = "连续 " + streak + " 个交易日每拍平均成交量低于 "
                    + RiskWarningThresholds.VolumeFloorShares.ToString("0") + " 股（成交量退市）";
                return true;
            }

            // 2) *ST（更严重，必须先判）
            RiskDecision starSt;
            if (IsStarStCondition(input, out starSt))
            {
                decision = starSt;
                return true;
            }

            // 3) ST
            RiskDecision st;
            if (IsStCondition(input, out st))
            {
                decision = st;
                return true;
            }

            return false;
        }

        // =====================================================================
        // 状态 → 市场影响映射（纯函数）
        // =====================================================================

        /// <summary>状态的强度序号（用于"只升级不降级"的比较）。</summary>
        public static int Severity(RiskWarningState state)
        {
            switch (state)
            {
                case RiskWarningState.St:
                    return 1;
                case RiskWarningState.StarSt:
                    return 2;
                case RiskWarningState.Delisting:
                    return 3;
                case RiskWarningState.Delisted:
                    return 4;
                default:
                    return 0;
            }
        }

        /// <summary>取两者中更严重的状态（自动判定只升不降）。</summary>
        public static RiskWarningState MoreSevere(RiskWarningState a, RiskWarningState b)
        {
            return Severity(a) >= Severity(b) ? a : b;
        }

        /// <summary>
        /// 状态对应的**名称前缀**（界面显示用）。正常 / 整理期 / 已退市均无前缀 ——
        /// 整理期的视觉标识是"退市整理"角标，不是 ST 前缀（真实 A 股亦然）。
        /// </summary>
        public static string DisplayPrefix(RiskWarningState state)
        {
            switch (state)
            {
                case RiskWarningState.St:
                    return "ST";
                case RiskWarningState.StarSt:
                    return "*ST";
                default:
                    return string.Empty;
            }
        }

        /// <summary>把前缀拼到名称前（无前缀时**原样返回**，保证非风险标的逐字不变）。</summary>
        public static string DecoratedName(RiskWarningState state, string name)
        {
            string prefix = DisplayPrefix(state);
            if (string.IsNullOrEmpty(prefix))
            {
                return name;
            }

            return prefix + (name ?? string.Empty);
        }

        /// <summary>状态的中文名（界面 / 日志）。</summary>
        public static string Describe(RiskWarningState state)
        {
            switch (state)
            {
                case RiskWarningState.St:
                    return "其他风险警示（ST）";
                case RiskWarningState.StarSt:
                    return "退市风险警示（*ST）";
                case RiskWarningState.Delisting:
                    return "退市整理期";
                case RiskWarningState.Delisted:
                    return "终止上市";
                default:
                    return "正常上市";
            }
        }

        /// <summary>
        /// ⑫ 成交量系数：ST / *ST ⇒ <see cref="RiskWarningThresholds.WarningVolumeFactor"/>（0.6）；
        /// 整理期 ⇒ 0.8（真实整理期换手仍偏低但高于 ST）；其余 = 1（**逐位不变**）。
        /// </summary>
        public static double VolumeFactor(RiskWarningState state)
        {
            switch (state)
            {
                case RiskWarningState.St:
                case RiskWarningState.StarSt:
                    return RiskWarningThresholds.WarningVolumeFactor;
                case RiskWarningState.Delisting:
                    return 0.8d;
                default:
                    return 1d;
            }
        }

        /// <summary>
        /// ⑧⑨ 涨跌幅倍率（相对全市场默认幅度）：
        ///   · ST / *ST ⇒ 0.5（默认 10% ⇒ ±5%）；
        ///   · 整理期前 <see cref="RiskWarningThresholds.DelistingNoLimitDays"/> 日 ⇒ **不限制**
        ///     （由调用方置 <see cref="MarketAsset.NoPriceLimit"/>），之后 1.0（±10%）；
        ///   · 其余 ⇒ 1.0（主板标准，**与改动前逐位一致**）。
        /// </summary>
        public static double PriceLimitRatio(RiskWarningState state, int delistingDayIndex)
        {
            switch (state)
            {
                case RiskWarningState.St:
                case RiskWarningState.StarSt:
                    return RiskWarningThresholds.WarningPriceLimitRatio;
                case RiskWarningState.Delisting:
                    if (delistingDayIndex < RiskWarningThresholds.DelistingNoLimitDays)
                    {
                        return 1d;
                    }

                    return RiskWarningThresholds.DelistingPriceLimitRatio;
                default:
                    return 1d;
            }
        }

        /// <summary>
        /// 整理期是否处于"无涨跌幅限制"阶段（前 <see cref="RiskWarningThresholds.DelistingNoLimitDays"/> 日）。
        /// </summary>
        public static bool IsDelistingFreePrice(RiskWarningState state, int delistingDayIndex)
        {
            return state == RiskWarningState.Delisting
                && delistingDayIndex < RiskWarningThresholds.DelistingNoLimitDays;
        }

        /// <summary>
        /// ⑯⑰ 市民**目标权重**的乘数（持续持有意愿）：
        ///   · ST ⇒ 1 − <see cref="RiskWarningThresholds.StWeightCut"/> = 0.5；
        ///   · *ST ⇒ 1 − <see cref="RiskWarningThresholds.StarStWeightCut"/> = 0.3；
        ///   · 其余 ⇒ **1（不做乘法，保证既有口径逐位不变）**。
        /// </summary>
        public static double CitizenWeightFactor(RiskWarningState state)
        {
            switch (state)
            {
                case RiskWarningState.St:
                    return 1d - RiskWarningThresholds.StWeightCut;
                case RiskWarningState.StarSt:
                    return 1d - RiskWarningThresholds.StarStWeightCut;
                default:
                    return 1d;
            }
        }

        /// <summary>
        /// 该状态是否存在**风险警示**（ST 或 *ST）。整理期 / 已退市不算（它们走另一条路径）。
        /// </summary>
        public static bool IsWarning(RiskWarningState state)
        {
            return state == RiskWarningState.St || state == RiskWarningState.StarSt;
        }

        /// <summary>
        /// 该状态是否**禁止新开仓**（整理期与已退市；平仓仍放行）。
        /// </summary>
        public static bool BlocksOpening(RiskWarningState state)
        {
            return state == RiskWarningState.Delisting || state == RiskWarningState.Delisted;
        }

        /// <summary>
        /// 整理期剩余交易日数（已结束 / 不在整理期 ⇒ 0）。
        /// </summary>
        public static int DelistingDaysRemaining(RiskWarningState state, int delistingDayIndex)
        {
            if (state != RiskWarningState.Delisting)
            {
                return 0;
            }

            int remaining = RiskWarningThresholds.DelistingPeriodDays - delistingDayIndex;
            return remaining > 0 ? remaining : 0;
        }

        /// <summary>
        /// 整理期是否已走完（应当终止上市）。
        /// </summary>
        public static bool IsDelistingPeriodOver(RiskWarningState state, int delistingDayIndex)
        {
            return state == RiskWarningState.Delisting
                && delistingDayIndex >= RiskWarningThresholds.DelistingPeriodDays;
        }

        // =====================================================================
        // 情绪冲击（纯函数：状态 → 一次性冲击强度）
        // =====================================================================

        /// <summary>
        /// ⑯⑰ 状态变更时对**该标的**的一次性 panic 冲击（0..1）。
        /// 只在"进入更严重状态"时生效；摘帽 / 重组是 herd 正向（返回 0）。
        /// </summary>
        public static double PanicImpulseFor(RiskWarningState target)
        {
            switch (target)
            {
                case RiskWarningState.St:
                    return RiskWarningThresholds.StPanicImpulse;
                case RiskWarningState.StarSt:
                    return RiskWarningThresholds.StarStPanicImpulse;
                case RiskWarningState.Delisting:
                    return RiskWarningThresholds.ForceDelistPanicImpulse;
                default:
                    return 0d;
            }
        }

        /// <summary>状态变更时对**该标的**的一次性 herd 冲击（−1..+1；负 = 抛压）。</summary>
        public static double HerdImpulseFor(RiskWarningState target)
        {
            switch (target)
            {
                case RiskWarningState.St:
                    return RiskWarningThresholds.StHerdImpulse;
                case RiskWarningState.StarSt:
                    return RiskWarningThresholds.StarStHerdImpulse;
                case RiskWarningState.Delisting:
                    return RiskWarningThresholds.ForceDelistHerdImpulse;
                default:
                    return 0d;
            }
        }
    }
}
