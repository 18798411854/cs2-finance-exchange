using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    public sealed class MarketEngine
    {
        /// <summary>
        /// 日内 K 线的**时间桶宽度**（游戏分钟）。
        ///
        /// 取 5 = 默认报价间隔（设置项 TickMinutes 的默认值），因此默认设置下
        /// **每个行情 tick 恰好形成一根**蜡烛（最细粒度 = 一个 tick = 5 游戏分钟）。
        /// 玩家把报价间隔调成 1 分钟时，5 个 tick 聚合成一根 —— 仍然按"同一时间桶内聚合"，
        /// 而不是旧实现那种"数够 3 个 tick 就收一根"（与真实时间无关，跨日也不断开）。
        /// </summary>
        private const int kCandleMinutes = 5;

        /// <summary>一个游戏日的分钟数（K 线时间戳与日线分桶都基于它）。</summary>
        private const int kMinutesPerDay = 1440;

        /// <summary>
        /// 每支标的保留的日内蜡烛上限。
        ///
        /// 60 → 240 的原因：界面要做 5/15/30/60 分钟的真实重采样，
        /// 60 根 × 15 分钟（旧粒度）= 15 游戏小时却只有 60 个点，
        /// 连 60 分钟周期都聚不出 20 根；240 根 × 5 分钟 ≈ 20 游戏小时,
        /// 5/15/30/60 分钟四个周期都能画出足够多的独立蜡烛。
        /// </summary>
        private const int kMaxCandles = 240;

        /// <summary>
        /// 每支标的保留的**日线**上限（120 个游戏日）。
        /// 日/周周期不能靠日内序列聚合（一天 288 根），必须单独按日聚合、单独截断。
        /// </summary>
        private const int kMaxDailyCandles = 120;

        /// <summary>
        /// 取不到游戏时钟时的兜底步长（游戏分钟）：每来一个 tick 就把时间戳推进这么久，
        /// 保证时间戳**严格单调递增**（否则界面按时间分桶会把多根蜡烛塞进同一格）。
        /// </summary>
        private const int kFallbackCandleStepMinutes = 5;

        private readonly List<MarketAsset> m_Assets;
        private CityMetrics m_PreviousMetrics;
        private int m_TickIndex;
        private int m_DayIndex;
        private string m_StatusMessage;
        private bool m_HasImportedState;
        private CitizenFlowSummary m_CitizenFlow;

        // =====================================================================
        // 市民 / 机构**真实资金池**（改造 A，规则见 CitizenCashRules）
        //
        // 事故（玩家实测）：市民买卖过去只改「目标持仓市值」，**不扣现金、卖出也不产生现金** ⇒
        // 资金不守恒，市民可以"无上限买"，这也是"市民持仓超过总股本"的深层原因
        // （ShareSupplyRules 只是在事后夹目标值，钱仍然凭空出现）。
        //
        // 现在的口径：
        //   · 三个桶各有真实现金（机构桶在实体化之后 = 各家之和）；
        //   · 每个游戏日结算一次「收入 − 支出」（城市指标驱动，含确定性随机成分）；
        //   · 买入必须先有钱，不够就**缩量**；卖出所得（扣手续费）打进现金；
        //   · 每拍核对 Δ现金 == 卖出所得 − 买入支出 − 手续费 + 收入 − 支出。
        //
        // ⚠️ 未启用（`m_CashEngaged == false`）时**完全走旧路径**：
        //    不结算、不拦买入、不记流水，所有既有数值逐位不变（断言⑭）。
        // =====================================================================

        /// <summary>散户桶现金（货币单位）。</summary>
        private double m_RetailCash;

        /// <summary>大户桶现金。</summary>
        private double m_AffluentCash;

        /// <summary>机构桶现金（机构实体化后 = 各家现金之和，见 <see cref="RebuildInstitutionCashFromEntities"/>）。</summary>
        private double m_InstitutionCash;

        /// <summary>资金池是否已启用（运行时由 <see cref="CitizenCashEnabled"/> 打开；旧档默认关闭）。</summary>
        private bool m_CashEngaged;

        /// <summary>最近一次日结算的游戏日（-1 = 从未结算 ⇒ 下一次结算同时做首次注资）。</summary>
        private int m_LastCashSettleDay = -1;

        /// <summary>最近一次日结算的总收入。</summary>
        private double m_LastDailyIncome;

        /// <summary>最近一次日结算的总支出。</summary>
        private double m_LastDailyExpense;

        /// <summary>累计收入。</summary>
        private double m_CumulativeIncome;

        /// <summary>累计支出。</summary>
        private double m_CumulativeExpense;

        /// <summary>累计手续费。</summary>
        private double m_CumulativeFees;

        // ===== 本拍流水（守恒断言的逐项核对依据）=====
        /// <summary>本拍开始时的三桶现金合计。</summary>
        private double m_CashAtTickStart;
        /// <summary>本拍买入支出（市值，不含手续费）。</summary>
        private double m_TickBuyValue;
        /// <summary>本拍卖出成交额（市值，不含手续费）。</summary>
        private double m_TickSellValue;
        /// <summary>本拍手续费。</summary>
        private double m_TickFee;
        /// <summary>本拍计入的收入（含首次注资）。</summary>
        private double m_TickIncome;

        /// <summary>
        /// 待入账的**市民分红**（玩法建议书 ⑥）：由 ExchangeStore 派息时排队，
        /// 在下一个日结算里随「收入」一起进三个桶。
        ///
        /// 为什么不直接改桶现金：那个类里的守恒核对（Δ现金 == 卖出 − 买入 − 费用 + 收入 − 支出）
        /// 会把绕过 income 的加钱判成漂移 —— 看起来只是日志变红，实际是"钱凭空多出来"的告警。
        /// </summary>
        private double m_PendingDividendIncome;

        /// <summary>排队的期权权利金（做市方收进来的钱，下一个日结计入 income）。</summary>
        private double m_PendingOptionPremium;

        /// <summary>排队的期权到期赔付（做市方赔出去的钱，下一个日结计入 expense）。</summary>
        private double m_PendingOptionPayout;

        /// <summary>本拍计入的支出。</summary>
        private double m_TickExpense;
        /// <summary>上一拍的守恒漂移。</summary>
        private double m_LastCashDrift;
        /// <summary>上一拍的守恒断言是否通过。</summary>
        private bool m_LastCashCheckOk = true;
        /// <summary>上一拍结束时的三桶现金合计。</summary>
        private double m_CashAtTickEnd;

        /// <summary>当前游戏时钟（一天内的分钟数，0..1439）；仅当 <see cref="m_HasMinuteOfDay"/> 为真时有效。</summary>
        private int m_MinuteOfDay;
        /// <summary>游戏层是否已经推入过时钟（未推入 ⇒ 蜡烛时间戳走兜底递推）。</summary>
        private bool m_HasMinuteOfDay;

        /// <summary>本 tick 的市场恐慌度（0..1），见 <see cref="ComputePanicMarket"/>。</summary>
        private double m_LastPanicMarket;

        // ===== 集合竞价 / 隔夜挂单 → 市民情绪信号（AUCTION-OVERNIGHT-DESIGN.md §四之二）=====
        //
        // 这里是**信号承载位**（由 ExchangeStore 每 tick 调 SetAuctionFeedback 写入），
        // 消费方是情绪线的 cityMood / CitizenWeight —— 本类不去改那两处（协作分工）。
        //   · herd（双向 −0.35..+0.35）：挂单簿偏买 ⇒ 正 ⇒ 市民追买（正反馈冲上涨停）；
        //   · panic 增量（只有正向）：虚拟价低于昨收越多 ⇒ 恐慌越强。
        /// <summary>当前生效的集合竞价 herd 信号（已夹取上限）。</summary>
        private double m_AuctionHerd;

        /// <summary>当前生效的集合竞价 panic 增量（已夹取上限，恒 ≥ 0）。</summary>
        private double m_AuctionPanic;

        /// <summary>Last day the "Factor input:" diagnostic was printed (-1 = never).</summary>
        private static int s_LastFactorInputDay = -1;

        /// <summary>Last day the "Factor score:" diagnostic was printed (-1 = never).</summary>
        private static int s_LastFactorScoreDay = -1;

        /// <summary>Contract 12 v2.17: log the zero-volatility repair once per session.</summary>
        private static bool s_VolatilityRepairedLogged;

        /// <summary>Last day the per-asset "Fund detail" probe printed (-1 = never).</summary>
        private static int s_FundDetailPrinted;

        // ===== 事件冲击明细的**按拍聚合器**（2026-11-14 卡顿修复）=====
        // 旧实现每个标的各写一行 "Event shock detail"，全市场事件时一次 19~159 行。
        private static int s_ShockDetailCount;
        private static int s_ShockDetailBlocked;
        private static double s_ShockDetailWantSum;

        /// <summary>取走本拍累计的冲击明细计数并清零（供汇总行使用）。</summary>
        public static void TakeShockDetailStats(out int count, out int blocked, out double wantSum)
        {
            count = s_ShockDetailCount;
            blocked = s_ShockDetailBlocked;
            wantSum = s_ShockDetailWantSum;
            s_ShockDetailCount = 0;
            s_ShockDetailBlocked = 0;
            s_ShockDetailWantSum = 0d;
        }

        // ===== 大盘综合指数（固定权重拉氏指数）=====
        /// <summary>指数基期点位。</summary>
        private const double kIndexBaseValue = 1000d;
        /// <summary>指数走势保留的 tick 数，供界面绘制缩略线。</summary>
        private const int kIndexHistoryLength = 90;

        private double m_IndexValue = kIndexBaseValue;
        private double m_IndexPreviousClose = kIndexBaseValue;
        private double m_IndexSessionOpen = kIndexBaseValue;
        private double m_IndexSessionHigh = kIndexBaseValue;
        private double m_IndexSessionLow = kIndexBaseValue;
        private int m_IndexConstituents;
        private int m_IndexAdvancers;
        private int m_IndexDecliners;
        private int m_IndexUnchanged;
        private double m_IndexTurnover;
        private readonly List<double> m_IndexHistory = new List<double>();
        private int m_ExchangeLevel = 1;

        /// <summary>
        /// 指数**除数**（divisor，除数修正法）。口径（0.6.0 起）：
        ///
        ///     点位   = 基期点位 × Σ(现价ᵢ × Qᵢ) / 除数
        ///     Qᵢ     = 自由流通股本ᵢ × 上限再分配系数
        ///     权重ᵢ  = 现价ᵢ × Qᵢ / Σ(现价ⱼ × Qⱼ)
        ///
        /// 除数的唯一职责是**吸收非价格事件**：成分增删、股本变动（增发 / 回购 / 并购 / 解禁）、
        /// 以及单只上限乘子的重解。所以它每次计算都按
        /// `除数 = 基期点位 × Σ(现价 × Q) / 点位` 反解一次（见 CommitIndexLevel）。
        ///
        /// ⚠️ 它的**绝对数值**因此变成"指数价值量级"（约 5e9），不再是 1 附近的相对量。
        /// 这不是 bug：旧口径 `Σ(w·p/p₀)/(Σw × 除数)` 里的 w 本身就是名义金额，
        /// 两者对"点位相对变化"的作用完全等价。存档仍用原字段 IndexDivisor 往返（断言⑧）；
        /// 旧档 divisor = 0 时按当前价值重解，读档不跳变。
        /// </summary>
        private double m_IndexDivisor = 1d;

        /// <summary>
        /// 单只成分股的**权重上限**（A 股沪深300 / 中证500 口径：10%）。
        /// 超出部分按其余成分的自由流通市值比例再分配（迭代至收敛，见 SolveIndexCapMultipliers）。
        /// </summary>
        public const double kMaxIndexConstituentWeight = 0.10d;

        /// <summary>权重迭代分配的收敛判据（权重是 0..1 的比例，1e-12 足够）。</summary>
        private const double kIndexWeightEpsilon = 1e-12d;

        /// <summary>
        /// 上一拍每只成分股的**调整后自由流通股本 Q**（股）：
        /// `Q = 自由流通股本 × 上限再分配系数`（系数可 &gt; 1，见 SolveIndexCapMultipliers）。
        ///
        /// 为什么必须留一拍：点位按 **上一拍的数量 × 本拍的价格** 推进，于是
        /// 「价格涨跌」只进点位、「股本 / 成分 / 上限乘子的变化」只进除数 ——
        /// 这正是真实指数用除数修正法（divisor adjustment）分离两类事件的做法。
        /// </summary>
        private readonly Dictionary<string, double> m_IndexPrevQuantity =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>
        /// 本拍每只成分股的**归一权重**（Σ = 1，单只 ≤ <see cref="kMaxIndexConstituentWeight"/>）。
        /// 它是权重的唯一对外出口（<see cref="IndexWeightOf"/>），与点位用的是同一份数量。
        /// </summary>
        private readonly Dictionary<string, double> m_IndexWeights =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>上一拍的指数价值 Σ(现价 × Q)；&lt;= 0 表示"没有上一拍"（构造 / 读档后首拍）。</summary>
        private double m_IndexPrevValueTotal;

        /// <summary>
        /// **上一次实际计入指数的成分股 id**（按 <see cref="m_Assets"/> 顺序，只含
        /// <see cref="IsIndexConstituent"/> 为真的标的）。
        ///
        /// 0.6.0 起它只作**诊断 / 断言**用途：成分增删的连续性已由
        /// 「上一拍数量表 + 自动反解除数」保证（见 <see cref="ComputeMarketIndex"/> 的 ①②③ 三步），
        /// 不再需要单独的 Rebase / 剔除修正分支。
        /// </summary>
        private readonly List<string> m_IndexConstituentIds = new List<string>();

        // ===== 期货指数（v0.6.0「期货独立大盘指数」）=====
        /// <summary>
        /// 期货指数的**全部独立状态 + 每拍推进**都封在 <see cref="FuturesIndexTracker"/> 里
        /// （值 / 昨收 / 除数 / 历史 / 日收盘 / 成分基线各一份，**不与股票指数共用任何字段**）。
        ///
        /// 为什么不在这个类里再摆一套 m_xxx 字段：
        /// 1) 两者编制口径完全不同（股票 = 固定权重深度拉氏指数；期货 = **持仓量加权**），
        ///    共用字段会让"股票新增成分"和"期货停牌剔除 / 合约换月"互相污染除数；
        /// 2) 期货指数必须有**合约换月（roll）**的除数修正 —— 换月是合约替换、不是行情涨跌，
        ///    这条规则只对期货成立，放在期货自己的对象里最不容易被股票指数的改动带坏；
        /// 3) 期货指数的口径可以用合成合约单独做单元测试，不必启动整个引擎。
        /// </summary>
        private readonly FuturesIndexTracker m_FuturesIndex = new FuturesIndexTracker();

        // ===== 金融监管：涨跌停 =====
        /// <summary>
        /// 全市场默认涨跌停幅度（比例，0.10 = ±10%）。由 ExchangeStore 依据监管下发值推入。
        /// &lt;= 0 表示不限制。
        /// </summary>
        private double m_DefaultPriceLimit = 0.10d;

        public MarketEngine()
        {
            m_Assets = new List<MarketAsset>();
            m_StatusMessage = "Market initialized";
            CreateDefaultMarket();
            // 给内置标的划板块（科创创业板 / 风险警示股 / 主板），
            // 使「板块 → 涨跌停倍率」的映射在初始行情上就生效。
            ApplyDefaultBoardMapping();
            // 总股本在**构造时**就补齐（契约 §九 v1.3，v0.5.4 缺陷①/③ 关联改动）：
            // 内置标的原本要等第一个 tick 才由 EnsureShares 反推股本，于是"开局第一拍之前"
            // 所有股票的 Shares 都是 0。指数成分口径现在要求 `Shares > 0`（排除并购后置 0 的空壳）
            // ⇒ 若不在构造时补齐，构造函数算出的成分数会是 0（面板开局显示"0 家成分股"）✗。
            // EnsureShares 用 BasePrice 反推（与第一个 tick 完全同一口径、同一数值），
            // 因此这里提前补齐不会改变任何既有价格/股本数值，只是把同一件事提前了一拍。
            for (int i = 0; i < m_Assets.Count; i++)
            {
                EnsureShares(m_Assets[i], DepthFractionOfMarketCap);
            }

            // 指数在构造时先算一次：此时所有价格都等于基期价格，
            // 因此初始点位恰好是基期点位，面板在任何 tick 之前也能显示有效指数。
            ComputeMarketIndex(false);
            // 期货指数同样在构造时先算一次：此刻全部合约都在基期价 ⇒ 点位恰好 = 1000，
            // 且除数被折成 1（与股票指数"同起点风格"，但两套状态互不相干）。
            m_FuturesIndex.Tick(m_Assets, false);
        }

        /// <summary>
        /// 内置标的的板块归属：
        /// 雀币与教育基金归**科创创业板**（±20%），非常合法公司为**风险警示股**（±5%），
        /// 其余股票为**主板**（±10%）。期货不设涨跌停倍率（保持主板倍率，但仍受默认幅度约束）。
        /// </summary>
        private void ApplyDefaultBoardMapping()
        {
            SetBoardLimitRatio(Board.GrowthBoard, new string[] { "CRYPTO", "EDUCATION" });
            SetBoardLimitRatio(Board.RiskWarning, new string[] { "LEGIT" });
        }

        public IList<MarketAsset> Assets
        {
            get { return m_Assets.AsReadOnly(); }
        }

        /// <summary>
        /// 全市场默认涨跌停幅度（比例）。设为 &lt;= 0 表示不限制。
        /// 个股的实际幅度 = 该值 × 标的的 <see cref="MarketAsset.PriceLimitRatio"/>。
        /// </summary>
        public double DefaultPriceLimit
        {
            get { return m_DefaultPriceLimit; }
            set { m_DefaultPriceLimit = value < 0d ? 0d : value; }
        }

        /// <summary>设置指定标的的涨跌停倍率（板块或个股覆盖）。</summary>
        public bool SetAssetPriceLimitRatio(string assetId, double ratio)
        {
            MarketAsset asset = FindAsset(assetId);
            if (asset == null)
            {
                return false;
            }

            asset.PriceLimitRatio = ratio <= 0d ? 1d : ratio;
            asset.ClampPriceToLimit(m_DefaultPriceLimit);
            ComputeMarketIndex(false);
            return true;
        }

        /// <summary>把某个板块的全部标的设为该板块的标准涨跌停倍率。</summary>
        public int SetBoardLimitRatio(Board board, string[] assetIds)
        {
            if (assetIds == null)
            {
                return 0;
            }

            double ratio = BoardRules.LimitRatio(board);
            int changed = 0;
            for (int i = 0; i < assetIds.Length; i++)
            {
                MarketAsset asset = FindAsset(assetIds[i]);
                if (asset == null)
                {
                    continue;
                }

                asset.Board = board;
                asset.PriceLimitRatio = ratio;
                asset.ClampPriceToLimit(m_DefaultPriceLimit);
                changed += 1;
            }

            if (changed > 0)
            {
                ComputeMarketIndex(false);
            }

            return changed;
        }

        /// <summary>把现价夹回该标的的涨跌停区间（监管参数变更后立即生效）。</summary>
        public void ClampAllPricesToLimit()
        {
            for (int i = 0; i < m_Assets.Count; i++)
            {
                m_Assets[i].ClampPriceToLimit(m_DefaultPriceLimit);
            }
        }

        /// <summary>
        /// 把涨跌停的**参照价**重定基到现价（从「无限制」切回「按规则」的那一刻调用）。
        ///
        /// 事故（玩家 2026-11-04 报障）：自由市场模式下个股与大盘涨了一大截，
        /// 一按「按规则」，下一拍 <see cref="MarketAsset.ClampPriceToLimit"/> 就把现价夹回
        /// [昨收 ±10%] —— 涨得越多被砍得越狠，玩家看到的是"切回规则，价格和大盘全被打回原样"。
        ///
        /// 修法：切换瞬间把每只标的的昨收（涨跌停基准）与指数昨收都对齐到现价，
        /// 限制于是从"此刻"开始生效，历史涨幅不被追溯没收。
        /// 只动基准，**不动现价**，也不动日内最高/最低（那两条是当日行情记录）。
        /// </summary>
        public void RebasePriceLimitsToCurrentPrice()
        {
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset.Price > 0.000001d)
                {
                    asset.PreviousClose = asset.Price;
                }
            }

            // 大盘同病同治：指数昨收不重定基的话，「涨跌家数 / 指数涨跌幅」会显示一次假暴跌。
            m_IndexPreviousClose = m_IndexValue;
        }

        /// <summary>
        /// 恢复默认监管状态：清除全部停牌、把涨跌停倍率复位为板块标准值。
        /// 本地上市标的本身保留（由 ExchangeStore 决定是否清除）。
        ///
        /// **指数基期除数不在这里复位**（契约 §三十七 v1.0）：除数记录的是"历史上加入过哪些成分股"，
        /// 与监管开关无关。以前这里无条件写回 1，等于把历次成分股再基期全部作废 ⇒
        /// 玩家每点一次「恢复默认监管」指数就凭空跳一次（有本地上市时实测 +0.077%）✗。
        /// 除数只在**新增成分股**（<see cref="RebaseIndexForNewConstituent"/>）与读档恢复时改变 ✓。
        /// </summary>
        public void ResetRegulation()
        {
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                asset.Suspended = false;
                asset.SuspendReason = string.Empty;
                asset.PriceLimitRatio = BoardRules.LimitRatio(asset.Board);
                asset.ClampPriceToLimit(m_DefaultPriceLimit);
            }
        }

        public int TickIndex
        {
            get { return m_TickIndex; }
        }

        public int DayIndex
        {
            get { return m_DayIndex; }
        }

        /// <summary>
        /// 推入当前游戏时钟（一天内的分钟数，0..1439），由 <see cref="ExchangeStore.SetGameClock"/> 每个 tick 调用。
        ///
        /// K 线时间戳的唯一来源：没有它，蜡烛只能靠"数 tick"推进时间，
        /// 跨日不断开、休市跳空也表达不出来，界面更无法按真实时间做多周期重采样。
        /// 测试/时钟未就绪时不推入 —— 蜡烛时间戳退回 <see cref="kFallbackCandleStepMinutes"/> 递推，
        /// 仍然严格单调递增。
        /// </summary>
        public void SetMinuteOfDay(int minutes)
        {
            if (minutes < 0)
            {
                minutes = 0;
            }

            if (minutes >= kMinutesPerDay)
            {
                minutes = kMinutesPerDay - 1;
            }

            m_MinuteOfDay = minutes;
            m_HasMinuteOfDay = true;
        }

        public string StatusMessage
        {
            get { return m_StatusMessage; }
        }

        /// <summary>
        /// 市民资金流是否真的接入（契约 §十二 v1.9）。
        /// 实测：游戏层没有任何 SetCitizenFlow 调用点 ⇒ 若 CitizenFinance 未安装/未桥接，
        /// 该流恒为空，cityMood 会恒为 0。诊断据此明确标注，避免被误读成"算出来就是 0"。
        /// </summary>
        public bool HasCitizenFlowData
        {
            get
            {
                if (m_CitizenFlow == null)
                {
                    return false;
                }

                return m_CitizenFlow.ParticipationRate > 0.0001d
                    || m_CitizenFlow.ActiveTraders > 0
                    || m_CitizenFlow.CitizenHoldingsValue > 0.0001d
                    || Math.Abs(m_CitizenFlow.NetFlow) > 0.0001d;
            }
        }

        public void SetCitizenFlow(CitizenFlowSummary flow)
        {
            m_CitizenFlow = flow == null ? null : flow.Clone();
        }

        // =====================================================================
        // 市民 / 机构真实资金池（改造 A）：对外只读视图 + 注资 / 启停入口
        // =====================================================================

        /// <summary>
        /// 资金池是否已启用。**由运行时（<c>FinanceExchangeRuntimeSystem</c> 的设置选项）打开**，
        /// 未打开时本类完全不碰现金 ⇒ 加钱之前的行为逐位不变（断言⑭）。
        /// 读档时若存档里带着现金（> 0）也会自动置真，避免"读档后市民突然买不起了"。
        /// </summary>
        public bool CitizenCashEnabled
        {
            get { return m_CashEngaged; }
            set { m_CashEngaged = value; }
        }

        /// <summary>
        /// 市民交易的手续费率（**单位 %**，0..2）。由 <c>ExchangeStore</c> 每 tick 从
        /// 既有设置 <c>ExchangeOptions.CitizenFeePercent</c> 推入。
        ///
        /// ⚠️ 手续费**实现**不在本类（那条线不动）：这里只按这个费率在资金池流水里记账，
        /// 保证「卖出所得 = 成交额 − 手续费」能逐位核对。
        /// </summary>
        public double CitizenFeePercent = 0.05d;

        /// <summary>三桶现金合计（只读）。</summary>
        public double CitizenCashTotal
        {
            get { return m_RetailCash + m_AffluentCash + m_InstitutionCash; }
        }

        /// <summary>上一拍的守恒漂移（0 = 完全守恒）。</summary>
        public double LastCitizenCashDrift
        {
            get { return m_LastCashDrift; }
        }

        /// <summary>上一拍的守恒断言是否通过。</summary>
        public bool LastCitizenCashCheckOk
        {
            get { return m_LastCashCheckOk; }
        }

        /// <summary>
        /// **注资**（正向累加）：三个桶各加一笔现金，并把资金池标记为已启用。
        ///
        /// 用途：
        /// <list type="bullet">
        /// <item><description>单测夹具：给既有用例"预先注资"，让现金约束不改变它们要测的别的规则；</description></item>
        /// <item><description>未来的政策 / 事件入口（例如城市补贴）。**不是界面按钮** ——
        /// 本模组的所有市民行为都是系统模拟，界面不加任何操作按钮。</description></item>
        /// </list>
        /// 负数 / NaN 一律按 0 处理（绝不允许注资把现金冲成负数）。
        /// </summary>
        public void SeedCitizenCash(double retailCash, double affluentCash, double institutionCash)
        {
            m_RetailCash = CitizenCashRules.ClampCash(m_RetailCash + CitizenCashRules.ClampCash(retailCash));
            m_AffluentCash = CitizenCashRules.ClampCash(m_AffluentCash + CitizenCashRules.ClampCash(affluentCash));
            m_InstitutionCash = CitizenCashRules.ClampCash(
                m_InstitutionCash + CitizenCashRules.ClampCash(institutionCash));
            m_CashEngaged = true;
        }

        /// <summary>按当前三桶权重把一笔总注资摊到三个桶上（夹具 / 诊断用）。</summary>
        public void SeedCitizenCashByWeight(double total)
        {
            if (double.IsNaN(total) || double.IsInfinity(total) || total <= 0d)
            {
                return;
            }

            double retail;
            double affluent;
            double institution;
            SeedTierWeights(out retail, out affluent, out institution);
            double retailPart;
            double affluentPart;
            double institutionPart;
            CitizenCashRules.SplitValue(total, retail, affluent, institution,
                out retailPart, out affluentPart, out institutionPart);
            SeedCitizenCash(retailPart, affluentPart, institutionPart);
        }

        /// <summary>三桶权重的**当前口径**（与日结算注资同一份算式）。</summary>
        private void SeedTierWeights(out double retail, out double affluent, out double institution)
        {
            double investable = CitizenTiers.InvestablePerCitizen(
                m_PreviousMetrics == null ? 0d : m_PreviousMetrics.HouseholdWealth,
                m_PreviousMetrics == null ? 0L : m_PreviousMetrics.Population);
            bool hasListedCompany = false;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                if (m_Assets[i] != null && !string.IsNullOrEmpty(m_Assets[i].ListedCompanyId))
                {
                    hasListedCompany = true;
                    break;
                }
            }

            CitizenTiers.BucketWeights(
                investable,
                hasListedCompany ? 50d : 0d,
                out retail,
                out affluent,
                out institution);
            // 机构实体化：只要场内有机构实体（或资金池已启用、等待第一家出现），
            // 机构份额就不得为 0 —— 否则机构桶永远拿不到钱、第一家具也永远建不出来（P0）。
            if (m_CashEngaged)
            {
                InstitutionEntityRules.ApplyInstitutionFloor(ref retail, ref affluent, ref institution);
            }

            double r;
            double a;
            double in2;
            CitizenCashRules.NormalizeWeights(retail, affluent, institution, out r, out a, out in2);
            retail = r;
            affluent = a;
            institution = in2;
        }

        /// <summary>
        /// 资金池的只读视图（快照 + 断言共用）。未启用时返回全 0 且 <c>Engaged = false</c>，
        /// 但**持仓市值仍然照实填**（那是既有字段，与资金池无关）。
        /// </summary>
        public CitizenCashView BuildCitizenCashView()
        {
            CitizenCashView view = new CitizenCashView();
            view.Engaged = m_CashEngaged;
            view.LastSettleDay = m_LastCashSettleDay;
            view.RetailCash = m_RetailCash;
            view.AffluentCash = m_AffluentCash;
            view.InstitutionCash = m_InstitutionCash;

            double retailHoldings;
            double affluentHoldings;
            double institutionHoldings;
            double retailFrozen;
            double affluentFrozen;
            double institutionFrozen;
            BuildCitizenTierTotals(
                out retailHoldings,
                out affluentHoldings,
                out institutionHoldings,
                out retailFrozen,
                out affluentFrozen,
                out institutionFrozen);
            view.RetailHoldingsValue = retailHoldings;
            view.AffluentHoldingsValue = affluentHoldings;
            view.InstitutionHoldingsValue = institutionHoldings;

            view.DailyIncome = m_LastDailyIncome;
            view.DailyExpense = m_LastDailyExpense;
            view.DailyNet = m_LastDailyIncome - m_LastDailyExpense;
            view.CumulativeIncome = m_CumulativeIncome;
            view.CumulativeExpense = m_CumulativeExpense;
            view.CumulativeFees = m_CumulativeFees;

            view.TickBuyValue = m_TickBuyValue;
            view.TickSellValue = m_TickSellValue;
            view.TickFee = m_TickFee;
            view.TickIncome = m_TickIncome;
            view.TickExpense = m_TickExpense;
            view.CashAtTickStart = m_CashAtTickStart;
            view.CashAtTickEnd = m_CashAtTickEnd;
            view.CashDelta = m_CashAtTickEnd - m_CashAtTickStart;
            view.ExpectedDelta = m_TickSellValue - m_TickBuyValue - m_TickFee + m_TickIncome - m_TickExpense;
            view.Drift = m_LastCashDrift;
            view.CheckOk = m_LastCashCheckOk;
            return view;
        }

        /// <summary>
        /// 每游戏日结算一次「收入 − 支出」（含首次注资）。
        ///
        /// 调用时机：<see cref="ApplyCityTick"/> 里算出 <c>newDay</c> 之后、分配持仓**之前** ——
        /// 必须早于 <see cref="DistributeCitizenHoldings"/>，否则"新的一天有新钱"要等到下一拍才生效，
        /// 玩家看到的是"收入到账了但今天一分钱都没买"。
        /// </summary>
        private void SettleCitizenCash(CityMetrics metrics, bool newDay)
        {
            if (!m_CashEngaged || metrics == null || !newDay)
            {
                return;
            }

            int day = metrics.DayIndex;
            if (day == m_LastCashSettleDay)
            {
                // 同一天只结一次（tick 频率远高于日频率，重复结算 = 凭空印钱）。
                return;
            }

            double retail;
            double affluent;
            double institution;
            SeedTierWeights(out retail, out affluent, out institution);
            CitizenCashSettlement settlement = CitizenCashRules.Settle(metrics, day, retail, affluent, institution);

            // 首次注资：资金池从 0 起会让第 1 天连 1 股都买不起（现金 0 ⇒ 缩量到 0）。
            bool seeding = m_LastCashSettleDay < 0;

            // ===== 资金池规模标定（玩家反馈"资金过少、对市场没有影响"的根因修复）=====
            // 口径：目标池 = 可交易自由流通市值 × 0.80；每日补足缺口的 8%；首日给目标的 55%。
            // 为什么不再用"30 天净收入"做首注：城市 10 万人口时它只有几十万，
            // 而流通市值在十亿量级 ⇒ 池子永远小到买不动任何东西（实测净流入/流通市值 ≈ 0.007%/日）。
            double floatCapitalization = FreeFloatCapitalization();
            double poolTarget = CitizenCashRules.PoolTarget(floatCapitalization);
            double injection = seeding
                ? CitizenCashRules.SeedAmount(poolTarget)
                : CitizenCashRules.Replenish(poolTarget, CitizenCashTotal);

            double injectionRetail = 0d;
            double injectionAffluent = 0d;
            double injectionInstitution = 0d;
            if (injection > 0d)
            {
                // 与收入同一套权重口径，但注资不扣"消费/生活成本"（它是存量储蓄搬家，不是新收入）。
                double injectionRetailW;
                double injectionAffluentW;
                double injectionInstitutionW;
                CitizenCashRules.NormalizeWeights(
                    retail, affluent, institution,
                    out injectionRetailW, out injectionAffluentW, out injectionInstitutionW);
                injectionRetail = injection * injectionRetailW;
                injectionAffluent = injection * injectionAffluentW;
                injectionInstitution = injection * injectionInstitutionW;
            }

            // 分红收入（玩法建议书 ⑥）：与「卖出所得 / 工资收入」同类，必须计入 income，
            // 否则 VerifyCitizenCashConservation 会把它判成漂移（"钱凭空多出来"的告警）。
            double dividendIncome = m_PendingDividendIncome;
            m_PendingDividendIncome = 0d;

            // 期权（0.6.9 之后）：权利金是市民（做市方）的收入，到期赔付是支出。
            // 两条都必须进 income / expense，否则 VerifyCitizenCashConservation 会判成漂移。
            double optionPremium = m_PendingOptionPremium;
            m_PendingOptionPremium = 0d;
            double optionPayout = m_PendingOptionPayout;
            m_PendingOptionPayout = 0d;

            double retailNet = settlement.RetailNet + injectionRetail;
            double affluentNet = settlement.AffluentNet + injectionAffluent;
            double institutionNet = settlement.InstitutionNet + injectionInstitution;

            if (optionPremium > 0d || optionPayout > 0d)
            {
                double optRetailW;
                double optAffluentW;
                double optInstitutionW;
                CitizenCashRules.NormalizeWeights(
                    retail, affluent, institution,
                    out optRetailW, out optAffluentW, out optInstitutionW);
                double optNet = optionPremium - optionPayout;
                retailNet += optNet * optRetailW;
                affluentNet += optNet * optAffluentW;
                institutionNet += optNet * optInstitutionW;
            }
            if (dividendIncome > 0d)
            {
                // 按三个桶的权重摊：与工资 / 注资同一套口径（机构桶在实体化时由 DistributeInstitutionCash 再分）。
                double divRetailW;
                double divAffluentW;
                double divInstitutionW;
                CitizenCashRules.NormalizeWeights(
                    retail, affluent, institution,
                    out divRetailW, out divAffluentW, out divInstitutionW);
                retailNet += dividendIncome * divRetailW;
                affluentNet += dividendIncome * divAffluentW;
                institutionNet += dividendIncome * divInstitutionW;
            }

            double income = settlement.GrossIncome + injection + dividendIncome + optionPremium;
            double expense = settlement.Expense + optionPayout;

            m_RetailCash = CitizenCashRules.ClampCash(m_RetailCash + retailNet);
            m_AffluentCash = CitizenCashRules.ClampCash(m_AffluentCash + affluentNet);
            if (m_Institutions.Count > 0)
            {
                // 机构桶的钱按各家 Size 分给实体（Σ 各家的现金 ≡ 机构桶现金）。
                DistributeInstitutionCash(institutionNet);
            }
            else
            {
                m_InstitutionCash = CitizenCashRules.ClampCash(m_InstitutionCash + institutionNet);
            }

            m_TickIncome += income;
            m_TickExpense += expense;
            m_LastDailyIncome = income;
            m_LastDailyExpense = expense;
            m_CumulativeIncome += income;
            m_CumulativeExpense += expense;
            m_LastCashSettleDay = day;

            ModDiagnostics.Info(string.Format(
                "Citizen cash settled day={0} income={1:0.##} expense={2:0.##} inject={3:0.##} target={4:0.##} seed={5} cash={6:0.##}",
                day, income, expense, injection, poolTarget, seeding, CitizenCashTotal));
        }

        /// <summary>
        /// 可交易自由流通市值合计（股票、未退市、股本 &gt; 0）。
        /// 资金池目标规模就是它乘以 <see cref="CitizenCashRules.kPoolTargetRatioOfFloat"/>。
        /// 期货不计入（期货不占用股票资金池，且没有股本）。
        /// </summary>
        private double FreeFloatCapitalization()
        {
            double sum = 0d;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null || asset.Delisted || asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                if (asset.Shares <= 0d || asset.Price <= 0d
                    || double.IsNaN(asset.Price) || double.IsInfinity(asset.Price))
                {
                    continue;
                }

                double value = asset.Price * asset.FreeFloatShares();
                if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0d)
                {
                    continue;
                }

                sum += value;
            }

            return sum;
        }

        /// <summary>
        /// 市民**已持股市值**合计（股票、未退市）。
        /// 资金池的"规模"口径是**总资产**（现金 + 持仓），不是只有现金 ——
        /// 否则市民把钱换成股票后，现金变少会被判定"缺口又变大"，反复注入 ⇒ 无限印钱。
        /// </summary>
        private double CitizenHoldingsTotal()
        {
            double sum = 0d;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null || asset.Delisted || asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                double value = asset.CitizenHoldingValue;
                if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0d)
                {
                    continue;
                }

                sum += value;
            }

            return sum;
        }

        /// <summary>
        /// 买入 / 卖出的**现金闸门**（唯一收口）。
        ///
        /// 入参 <paramref name="delta"/> 是「本拍持仓市值的期望变化」（已含 18% 逼近率）：
        /// * <c>&gt; 0</c> ⇒ 买入：按三桶权重**各自出钱**，谁不够就整体等比缩量
        ///   （不挪用别桶的钱，见断言④）；返回**缩量后**的买入市值。
        /// * <c>&lt; 0</c> ⇒ 卖出：成交额扣手续费后按权重打进三桶现金；返回原值（卖出不受资金限制）。
        ///
        /// 口径说明（刻意的简化，已如实记录）：三桶之间**互换份额**（例如成长板把散户的份额
        /// 转给机构）按"同一笔市民资金内部转移"处理，不额外收费 —— 资金池的总守恒不受影响，
        /// 逐桶现金则只在**净敞口变化**时收付。
        /// </summary>
        private double ApplyCitizenCashGate(MarketAsset asset, double delta)
        {
            if (double.IsNaN(delta) || double.IsInfinity(delta) || delta == 0d)
            {
                return 0d;
            }

            double retailWeight;
            double affluentWeight;
            double institutionWeight;
            NormalizeTierWeights(asset, out retailWeight, out affluentWeight, out institutionWeight);
            return ApplyCitizenCashGateForWeights(asset, delta, retailWeight, affluentWeight, institutionWeight);
        }

        /// <summary>
        /// 现金闸门的**参数化本体**（权重显式传入）。
        ///
        /// 为什么要拆出来：机构实体化之后，"散户+大户"那一份要单独过闸门
        /// （机构那一份由各家机构自己花自己的钱），此时三桶权重不再是整份的权重。
        /// 传入的就是 <see cref="ApplyCitizenCashGate"/> 算出来的同一组权重 ⇒ 未实体化时逐位一致。
        /// </summary>
        private double ApplyCitizenCashGateForWeights(
            MarketAsset asset,
            double delta,
            double retailWeight,
            double affluentWeight,
            double institutionWeight)
        {
            if (double.IsNaN(delta) || double.IsInfinity(delta) || delta == 0d)
            {
                return 0d;
            }

            double feePercent = CitizenFeePercent;
            double feeRate = CitizenCashRules.ClampFeePercent(feePercent) / 100d;

            if (delta > 0d)
            {
                double scale = 1d;
                scale = BucketAffordScale(scale, retailWeight, m_RetailCash, delta, feeRate);
                scale = BucketAffordScale(scale, affluentWeight, m_AffluentCash, delta, feeRate);
                scale = BucketAffordScale(scale, institutionWeight, m_InstitutionCash, delta, feeRate);
                if (scale < 0d)
                {
                    scale = 0d;
                }
                else if (scale > 1d)
                {
                    scale = 1d;
                }

                double buy = delta * scale;
                double fee = CitizenCashRules.FeeOn(buy, feePercent);
                double spendRetail;
                double spendAffluent;
                double spendInstitution;
                CitizenCashRules.SplitValue(
                    buy + fee,
                    retailWeight,
                    affluentWeight,
                    institutionWeight,
                    out spendRetail,
                    out spendAffluent,
                    out spendInstitution);
                m_RetailCash = CitizenCashRules.ClampCash(m_RetailCash - spendRetail);
                m_AffluentCash = CitizenCashRules.ClampCash(m_AffluentCash - spendAffluent);
                m_InstitutionCash = CitizenCashRules.ClampCash(m_InstitutionCash - spendInstitution);
                m_TickBuyValue += buy;
                m_TickFee += fee;
                m_CumulativeFees += fee;
                return buy;
            }

            double sell = -delta;
            double sellFee = CitizenCashRules.FeeOn(sell, feePercent);
            double proceeds = sell - sellFee;
            double cashRetail;
            double cashAffluent;
            double cashInstitution;
            CitizenCashRules.SplitValue(
                proceeds,
                retailWeight,
                affluentWeight,
                institutionWeight,
                out cashRetail,
                out cashAffluent,
                out cashInstitution);
            m_RetailCash = CitizenCashRules.ClampCash(m_RetailCash + cashRetail);
            m_AffluentCash = CitizenCashRules.ClampCash(m_AffluentCash + cashAffluent);
            m_InstitutionCash = CitizenCashRules.ClampCash(m_InstitutionCash + cashInstitution);
            m_TickSellValue += sell;
            m_TickFee += sellFee;
            m_CumulativeFees += sellFee;
            return -sell;
        }

        /// <summary>
        /// 某一桶能否负担它在本次买入里应出的钱；不够就把整体规模系数按比例压小。
        /// 桶权重为 0（该桶不参与）时直接跳过 ⇒ 不影响结果。
        /// </summary>
        private static double BucketAffordScale(
            double scale,
            double weight,
            double cash,
            double desiredBuyValue,
            double feeRate)
        {
            if (weight <= 0d || desiredBuyValue <= 0d)
            {
                return scale;
            }

            double need = desiredBuyValue * weight * (1d + feeRate);
            if (need <= 0d)
            {
                return scale;
            }

            double available = CitizenCashRules.ClampCash(cash);
            if (available + 0.0000001d >= need)
            {
                return scale;
            }

            double bucketScale = available <= 0d ? 0d : available / need;
            return bucketScale < scale ? bucketScale : scale;
        }

        /// <summary>
        /// **市民/机构侧"已成交"流水的现金记账**（唯一收口，第二轮审计 P0-2）。
        ///
        /// 谁会用（三条**真实成交通道**，过去全部只改持仓市值、从不碰现金）：
        ///   · 集合竞价成交 `<c>ExchangeStore.FillCitizenAuctionOrder</c>`；
        ///   · 涨停 / 跌停封单成交 `<c>ExchangeStore.FillCitizenSealedOrder</c>`；
        ///   · 回购注销 `<c>ExchangeStore.ApplyCapitalActionLocked</c>`（市民把股票卖回给公司）。
        ///
        /// 事故（探针实测）：这三条通道让市民"买到股票却没付钱""被回购却没收到钱" ——
        /// 现金 3,000,000 → 3,000,000、持仓市值 +200,000；回购 51.7 万股 × 10.01 ≈ 517 万凭空消失；
        /// 而守恒核对**看不到**任何异常（`TickBuyValue` / `TickSellValue` 也没记 ⇒ drift 恒为 0）。
        ///
        /// 口径（与 <see cref="ApplyCitizenCashGateForWeights"/> 的买/卖分支完全同源）：
        ///   · `signedNotional &gt; 0` = 买入：按三桶权重各自出钱、**现金不足时缩量**，
        ///     返回**实际入账的买入额**（不含手续费）；
        ///   · `signedNotional &lt; 0` = 卖出：成交额扣手续费后按权重打进三桶现金，
        ///     返回**实际成交额**（不含手续费）。
        ///   调用方的持仓变动 = 返回值 ⇒ 守恒等式
        ///   `Δ现金 == 卖出 − 买入 − 手续费 + 收入 − 支出` 逐项成立。
        ///
        /// ⚠️ 资金池未启用（`m_CashEngaged == false`）⇒ **原样返回、不动现金**：
        /// 与加资金池之前的旧行为逐位一致（旧档 / 未注资城市不受影响）。
        /// </summary>
        public double SettleCitizenTradeNotional(double signedNotional)
        {
            if (double.IsNaN(signedNotional) || double.IsInfinity(signedNotional) || signedNotional == 0d)
            {
                return 0d;
            }

            if (!m_CashEngaged)
            {
                // 没有真实现金池 ⇒ 记账口径不变（只回传成交额，不产生现金流水）。
                return signedNotional;
            }

            double feePercent = CitizenFeePercent;
            double feeRate = CitizenCashRules.ClampFeePercent(feePercent) / 100d;
            double retailWeight;
            double affluentWeight;
            double institutionWeight;
            SeedTierWeights(out retailWeight, out affluentWeight, out institutionWeight);

            if (signedNotional > 0d)
            {
                double cash = CitizenCashRules.ClampCash(m_RetailCash)
                    + CitizenCashRules.ClampCash(m_AffluentCash)
                    + CitizenCashRules.ClampCash(m_InstitutionCash);
                double affordable = cash / (1d + feeRate);
                double buy = signedNotional < affordable ? signedNotional : affordable;
                if (!(buy > 0d))
                {
                    return 0d;
                }

                double fee = CitizenCashRules.FeeOn(buy, feePercent);
                double spendRetail;
                double spendAffluent;
                double spendInstitution;
                CitizenCashRules.SplitValue(
                    buy + fee,
                    retailWeight,
                    affluentWeight,
                    institutionWeight,
                    out spendRetail,
                    out spendAffluent,
                    out spendInstitution);
                ApplyBucketCash(-spendRetail, -spendAffluent, -spendInstitution);
                m_TickBuyValue += buy;
                m_TickFee += fee;
                m_CumulativeFees += fee;
                return buy;
            }

            double sell = -signedNotional;
            double sellFee = CitizenCashRules.FeeOn(sell, feePercent);
            double proceeds = sell - sellFee;
            double cashRetail;
            double cashAffluent;
            double cashInstitution;
            CitizenCashRules.SplitValue(
                proceeds,
                retailWeight,
                affluentWeight,
                institutionWeight,
                out cashRetail,
                out cashAffluent,
                out cashInstitution);
            ApplyBucketCash(cashRetail, cashAffluent, cashInstitution);
            m_TickSellValue += sell;
            m_TickFee += sellFee;
            m_CumulativeFees += sellFee;
            return sell;
        }

        /// <summary>
        /// 把一笔现金增减落到三个桶（机构桶有实体时落到**各家的现金账**上并同步镜像）。
        /// 只做加法 + <see cref="CitizenCashRules.ClampCash"/>，不重算权重；
        /// 调用方负责保证"扣款不超支"（买入前已按可负担量缩量）。
        /// </summary>
        private void ApplyBucketCash(double retailDelta, double affluentDelta, double institutionDelta)
        {
            m_RetailCash = CitizenCashRules.ClampCash(m_RetailCash + retailDelta);
            m_AffluentCash = CitizenCashRules.ClampCash(m_AffluentCash + affluentDelta);
            if (m_Institutions.Count <= 0)
            {
                m_InstitutionCash = CitizenCashRules.ClampCash(m_InstitutionCash + institutionDelta);
                return;
            }

            if (institutionDelta != 0d)
            {
                // 机构桶的钱在各家实体账上：按**各家现金占比**分摊
                //（与 DistributeInstitutionCash 同口径；Σ 各家现金 ≡ 机构桶现金）。
                double sum = 0d;
                for (int i = 0; i < m_Institutions.Count; i++)
                {
                    InstitutionEntity institution = m_Institutions[i];
                    sum += CitizenCashRules.ClampCash(institution == null ? 0d : institution.Cash);
                }

                for (int i = 0; i < m_Institutions.Count; i++)
                {
                    InstitutionEntity institution = m_Institutions[i];
                    if (institution == null)
                    {
                        continue;
                    }

                    double share = sum > 0.000001d
                        ? CitizenCashRules.ClampCash(institution.Cash) / sum
                        : 1d / m_Institutions.Count;
                    institution.Cash = CitizenCashRules.ClampCash(institution.Cash + institutionDelta * share);
                }
            }

            SyncInstitutionCashPool();
        }

        /// <summary>
        /// 每拍结束时核对资金池守恒（断言③的实现）：
        /// <code>Δ现金 == 卖出所得 − 买入支出 − 手续费 + 收入 − 支出</code>
        ///
        /// 不抛异常（生产环境里浮点抖动不该炸掉存档），只记录漂移并打一条诊断日志。
        /// </summary>
        private void VerifyCitizenCashConservation()
        {
            m_CashAtTickEnd = m_RetailCash + m_AffluentCash + m_InstitutionCash;
            double cashDelta = m_CashAtTickEnd - m_CashAtTickStart;
            double expected = m_TickSellValue - m_TickBuyValue - m_TickFee + m_TickIncome - m_TickExpense;
            double drift = CitizenCashRules.ConservationDrift(
                cashDelta, m_TickSellValue, m_TickBuyValue, m_TickFee, m_TickIncome, m_TickExpense);
            double tolerance = CitizenCashRules.ConservationTolerance(
                m_TickSellValue + m_TickBuyValue + m_TickIncome + m_TickExpense + Math.Abs(cashDelta));
            m_LastCashDrift = drift;
            m_LastCashCheckOk = !m_CashEngaged || Math.Abs(drift) <= tolerance;
            if (m_CashEngaged && !m_LastCashCheckOk)
            {
                ModDiagnostics.Info(string.Format(
                    "Citizen cash conservation DRIFT={0:0.######} (delta={1:0.####} expected={2:0.####} "
                    + "sell={3:0.####} buy={4:0.####} fee={5:0.####} income={6:0.####} expense={7:0.####})",
                    drift, cashDelta, expected, m_TickSellValue, m_TickBuyValue, m_TickFee,
                    m_TickIncome, m_TickExpense));
            }
        }

        // =====================================================================
        // 机构实体化（改造 B，规则见 InstitutionEntityRules）
        //
        // 改造前"机构"只是三桶里的一个权重（CitizenInstitutionWeight）：持仓按权重折算，
        // 5% 限售 / 异动锁定只能"锁整个桶"，也没有"某一家是谁"的概念。
        //
        // 现在：N 家真实体（N = clamp(1 + 人口/25000, 1, 8)），每家有自己的现金 / 逐标的股数 /
        // 风险偏好 / 板块偏好；机构桶 = **各家之和**（聚合恒等式，断言 B⑨）。
        //
        // ⚠️ 三条硬约束：
        //   ① 机构只在**资金池已启用**时出现（没有真实现金就没有"机构"这回事，
        //      也保证未注资时旧行为逐位一致）；
        //   ② 机构现金之和 ≡ 机构桶现金（`m_InstitutionCash` 是 Σ 各家的镜像，
        //      每拍结束前同步 ⇒ 资金守恒断言仍然成立）；
        //   ③ 机构退出时持仓**不凭空消失**：价值原样留在市民池（聚合值 = 非机构 + 机构，
        //      实体一删即并入非机构部分），现金回到机构桶现金池再分给留下的机构。
        // =====================================================================

        /// <summary>市场里现存的机构实体（按生成顺序）。</summary>
        private readonly List<InstitutionEntity> m_Institutions = new List<InstitutionEntity>();

        /// <summary>下一家机构的名字 / 风险偏好序号。</summary>
        private int m_NextInstitutionSerial;

        /// <summary>最近一次机构增减的公告文案（界面 / 日志）。</summary>
        private string m_LastInstitutionNotice = string.Empty;

        /// <summary>
        /// 城市名（由 <c>ExchangeStore</c> 每 tick 推入）——用于机构中文命名
        /// （"新城鼎盛资本"这种），引擎不自己去问游戏层。
        /// </summary>
        public string CityName = string.Empty;

        /// <summary>快照用的机构公告文案。</summary>
        public string InstitutionNotice
        {
            get { return m_LastInstitutionNotice; }
        }

        /// <summary>当前机构家数。</summary>
        public int InstitutionCount
        {
            get { return m_Institutions.Count; }
        }

        /// <summary>
        /// 每家机构一行的快照视图（name / cash / holdingsValue / totalAssets / riskAppetite /
        /// preferredBoard / locked / lockedUntilDay / sinceDay + **真实逐标的持仓**）。
        /// </summary>
        public List<InstitutionRowView> BuildInstitutionRows()
        {
            List<InstitutionRowView> rows = new List<InstitutionRowView>();
            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                if (institution == null)
                {
                    continue;
                }

                double holdingsValue = institution.HoldingsValue(PriceOfAsset);
                InstitutionRowView row = new InstitutionRowView();
                row.Id = institution.Id;
                row.Name = institution.Name;
                row.Cash = institution.Cash;
                row.HoldingsValue = holdingsValue;
                row.TotalAssets = institution.Cash + holdingsValue;
                row.RiskAppetite = institution.RiskAppetite;
                row.PreferredBoard = InstitutionEntityRules.BoardCode(institution.PreferredBoard);
                row.Locked = InstitutionIsLocked(institution);
                row.LockedUntilDay = InstitutionLockUntilDay(institution);
                row.SinceDay = institution.SinceDay;
                FillInstitutionHoldings(institution, row.Holdings);
                rows.Add(row);
            }

            return rows;
        }

        /// <summary>
        /// 把一家的**真实**持仓填进快照明细：真实股数（账本原值）+ 市值 + 占总股本 %，
        /// 按市值降序，只保留前 <see cref="kMaxInstitutionHoldingRows"/> 行。
        /// </summary>
        private void FillInstitutionHoldings(InstitutionEntity institution, List<InstitutionHoldingRowView> target)
        {
            if (institution == null || target == null || institution.Holdings == null)
            {
                return;
            }

            List<InstitutionHoldingRowView> buffer = new List<InstitutionHoldingRowView>();
            for (int i = 0; i < institution.Holdings.Count; i++)
            {
                InstitutionHoldingData holding = institution.Holdings[i];
                if (holding == null || holding.Shares <= 0d || string.IsNullOrEmpty(holding.AssetId))
                {
                    continue;
                }

                MarketAsset asset = FindAsset(holding.AssetId);
                if (asset == null || asset.Price <= 0d)
                {
                    continue;
                }

                InstitutionHoldingRowView row = new InstitutionHoldingRowView();
                row.AssetId = asset.Id;
                row.Symbol = asset.Symbol;
                row.Name = asset.DisplayNameZh;
                row.Shares = holding.Shares;
                row.Value = holding.Shares * asset.Price;
                row.SharePercentOfCompany = BlockHolderLockRules.SharePercent(holding.Shares, asset.Shares);
                buffer.Add(row);
            }

            // 按市值降序（简单选择排序：行数 ≤ 标的数，规模很小）。
            for (int i = 0; i < buffer.Count; i++)
            {
                int best = i;
                for (int j = i + 1; j < buffer.Count; j++)
                {
                    if (buffer[j].Value > buffer[best].Value)
                    {
                        best = j;
                    }
                }

                if (best != i)
                {
                    InstitutionHoldingRowView swap = buffer[i];
                    buffer[i] = buffer[best];
                    buffer[best] = swap;
                }
            }

            int limit = buffer.Count < kMaxInstitutionHoldingRows ? buffer.Count : kMaxInstitutionHoldingRows;
            for (int i = 0; i < limit; i++)
            {
                target.Add(buffer[i]);
            }
        }

        /// <summary>快照里单家机构最多下发多少行持仓明细（"显示前 20 大持仓"）。</summary>
        public const int kMaxInstitutionHoldingRows = 20;

        /// <summary>该机构当前最晚的锁定到期日（-1 = 未锁定）。用于快照的 lockedUntilDay。</summary>
        private int InstitutionLockUntilDay(InstitutionEntity institution)
        {
            if (institution == null || institution.Holdings == null)
            {
                return -1;
            }

            int latest = -1;
            for (int i = 0; i < institution.Holdings.Count; i++)
            {
                InstitutionHoldingData holding = institution.Holdings[i];
                if (holding == null || holding.Shares <= 0d)
                {
                    continue;
                }

                if (holding.BlockHolderLockUntilDay > latest)
                {
                    latest = holding.BlockHolderLockUntilDay;
                }

                MarketAsset asset = FindAsset(holding.AssetId);
                if (asset != null && IsInstitutionSellLocked(asset) && latest < m_DayIndex + 1)
                {
                    // 桶级异动锁没有"到期日之外的剩余天数概念"，用窗口末日表达。
                    int windowEnd = asset.AbnormalLockUntilDay;
                    if (windowEnd > latest)
                    {
                        latest = windowEnd;
                    }
                }
            }

            return latest;
        }

        /// <summary>某机构此刻是否有任意一只持仓被"锁住不能减仓"（逐家 5% 锁 或 桶级异动锁）。</summary>
        private bool InstitutionIsLocked(InstitutionEntity institution)
        {
            if (institution == null || institution.Holdings == null)
            {
                return false;
            }

            for (int i = 0; i < institution.Holdings.Count; i++)
            {
                InstitutionHoldingData holding = institution.Holdings[i];
                if (holding == null || holding.Shares <= 0d)
                {
                    continue;
                }

                if (BlockHolderLockRules.IsLocked(holding.BlockHolderLockUntilDay, m_DayIndex))
                {
                    return true;
                }

                MarketAsset asset = FindAsset(holding.AssetId);
                if (asset != null && IsInstitutionSellLocked(asset))
                {
                    return true;
                }
            }

            return false;
        }

        private double PriceOfAsset(string assetId)
        {
            MarketAsset asset = string.IsNullOrEmpty(assetId) ? null : FindAsset(assetId);
            if (asset == null || asset.Price <= 0d)
            {
                return 0d;
            }

            return asset.Price;
        }

        /// <summary>某只标的的**机构实体**持仓市值（Σ 各家股数 × 现价）。</summary>
        public double InstitutionValueOf(MarketAsset asset)
        {
            if (asset == null || asset.Price <= 0d)
            {
                return 0d;
            }

            double shares = InstitutionHeldShares(asset.Id);
            return shares * asset.Price;
        }

        /// <summary>
        /// **机构实体化后的市民分配**：把"散户+大户"那一份与"机构"那一份拆开处理。
        ///
        /// <code>
        /// 非机构目标 = 市民目标 × (1 − 机构权重)   ← 走现金闸门，只花散户 + 大户的现金
        /// 机构目标   = 市民目标 × 机构权重        ← 逐家交易（各自现金 / 板块 / 整手 / 股本 / 锁）
        /// 新的市民持仓 = 非机构实现值 + 机构实现值（⇒ 机构桶 = 各家之和，断言 B⑨）
        /// </code>
        /// 返回的是相对当前值的 Δ（供调用方 `CitizenHoldingValue += Δ` 使用）。
        /// </summary>
        private double ApplyCitizenCashGateWithInstitutions(MarketAsset asset, double target)
        {
            double retailWeight;
            double affluentWeight;
            double institutionWeight;
            NormalizeTierWeights(asset, out retailWeight, out affluentWeight, out institutionWeight);

            double current = asset.CitizenHoldingValue;
            double institutionBefore = InstitutionValueOf(asset);
            double otherBefore = current - institutionBefore;
            if (double.IsNaN(otherBefore) || double.IsInfinity(otherBefore) || otherBefore < 0d)
            {
                otherBefore = 0d;
            }

            // ① 散户 + 大户：目标按"去掉机构份额"算，现金只花这两桶的（不挪用机构的钱）。
            //    机构份额 = max(城市口径, 30% 地板)：既保留既有城市权重语义，
            //    又保证机构实体一定有活干（否则极端情况下机构份额为 0 ⇒ 永远不买）。
            double instShare = institutionWeight;
            if (m_Institutions.Count > 0 && instShare < InstitutionEntityRules.kInstitutionFloorShare)
            {
                instShare = InstitutionEntityRules.kInstitutionFloorShare;
            }

            if (instShare > 1d)
            {
                instShare = 1d;
            }

            double otherTarget = target * (1d - instShare);
            double otherDelta = (otherTarget - otherBefore) * kCitizenHoldingAdapt;
            double gateSum = retailWeight + affluentWeight;
            double gateRetail = gateSum > 0d ? retailWeight / gateSum : 1d;
            double gateAffluent = gateSum > 0d ? affluentWeight / gateSum : 0d;
            otherDelta = ApplyCitizenCashGateForWeights(asset, otherDelta, gateRetail, gateAffluent, 0d);
            double otherAfter = otherBefore + otherDelta;
            if (double.IsNaN(otherAfter) || double.IsInfinity(otherAfter) || otherAfter < 0d)
            {
                otherAfter = 0d;
            }

            // ② 机构：逐家交易，返回 Σ 各家实现市值。
            double institutionTarget = target * instShare;
            double institutionAfter = TradeInstitutions(asset, institutionTarget, otherAfter);
            if (double.IsNaN(institutionAfter) || double.IsInfinity(institutionAfter) || institutionAfter < 0d)
            {
                institutionAfter = 0d;
            }

            // ③ ===== P0 硬夹取：市民总持仓（散户+大户+机构）不得超过总股本可买池 =====
            // 事故（并购线实测）：极端市民流下机构买入走的是"逐家"通道，
            // 若只靠逐家各自的上限，总持仓会略微越过 MaxCitizenShares
            // （实测 CPA：R+C+P = 9,619,904.78 > S = 9,600,000，超 19,904 股）。
            // 这里在**同一处**做最后一道夹取（与 ShareSupplyRules 同一口径），
            // 超出部分从机构那部分按比例削掉、并把变现所得记回各家现金（守恒）。
            double price = asset.Price > 0d ? asset.Price : 0d;
            if (price > 0d)
            {
                double playerHeld = PlayerHeldSharesProvider == null ? 0d : PlayerHeldSharesProvider(asset.Id);
                double maxCitizenShares = ShareSupplyRules.MaxCitizenShares(asset, playerHeld);
                double maxCitizenValue = maxCitizenShares * price;
                double totalAfter = otherAfter + institutionAfter;
                if (totalAfter > maxCitizenValue + 0.000001d)
                {
                    double excessValue = totalAfter - maxCitizenValue;
                    TrimInstitutionsToValue(asset, excessValue);
                    institutionAfter = InstitutionValueOf(asset);
                    if (double.IsNaN(institutionAfter) || double.IsInfinity(institutionAfter)
                        || institutionAfter < 0d)
                    {
                        institutionAfter = 0d;
                    }

                    totalAfter = otherAfter + institutionAfter;
                    if (totalAfter > maxCitizenValue + 0.000001d)
                    {
                        // 机构削到 0 仍然超 ⇒ 剩下的只能从散户/大户那部分削（同一口径，绝不越界）。
                        otherAfter = maxCitizenValue;
                    }
                }
            }

            // ④ 机构桶账本 = 各家之和（唯一事实来源，断言 B⑨）。
            asset.CitizenHoldingValueInstitution = institutionAfter;

            return otherAfter + institutionAfter - current;
        }

        /// <summary>
        /// **P0 收口**：把机构持仓整体削到"减少 <paramref name="excessValue"/> 市值"，
        /// 逐家按持仓比例卖出对应股数，变现所得（不收费）记回各家现金。
        ///
        /// 为什么必须收费与不收费之间选"不收费"：这是**夹取校正**而不是一笔真实成交，
        /// 收费会让"被夹掉的份额"凭空多出一笔手续费支出，守恒等式反而说不清。
        /// </summary>
        private void TrimInstitutionsToValue(MarketAsset asset, double excessValue)
        {
            if (asset == null || asset.Price <= 0d || excessValue <= 0d || m_Institutions.Count == 0)
            {
                return;
            }

            double price = asset.Price;
            double heldTotal = InstitutionValueOf(asset);
            if (heldTotal <= 0d)
            {
                return;
            }

            double ratio = excessValue / heldTotal;
            if (ratio > 1d)
            {
                ratio = 1d;
            }

            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                InstitutionHoldingData holding = institution == null ? null : institution.FindHolding(asset.Id);
                if (holding == null || holding.Shares <= 0d)
                {
                    continue;
                }

                double cutShares = holding.Shares * ratio;
                if (cutShares <= 0d)
                {
                    continue;
                }

                if (cutShares > holding.Shares)
                {
                    cutShares = holding.Shares;
                }

                double proceeds = cutShares * price;
                holding.Shares -= cutShares;
                if (holding.Shares < 0.000001d)
                {
                    holding.Shares = 0d;
                }

                institution.Cash = CitizenCashRules.ClampCash(institution.Cash + proceeds);
                // 记入本拍流水：这是"卖出所得"，守恒等式里必须出现，否则现金凭空增加。
                m_TickSellValue += proceeds;
            }

            SyncInstitutionCashPool();
        }

        /// <summary>
        /// **大宗接单专用**：从机构桶里真实扣减 <paramref name="shares"/> 股，并把等额现金记入各机构。
        ///
        /// 为什么必须由 MarketEngine 提供：机构持仓（<c>InstitutionHoldingData.Shares</c>）是私有状态，
        /// 外面拿到的是只读视图。任何"直接改持仓"的写法要么编译不过，要么绕开守恒。
        /// 本方法按各家持仓比例扣减，与 <see cref="TrimInstitutionsToValue"/> 同一套算法，返回**实际扣减股数**。
        /// </summary>
        public double TakeInstitutionShares(MarketAsset asset, double shares, double price)
        {
            if (asset == null || shares <= 0d || price <= 0d || m_Institutions.Count == 0)
            {
                return 0d;
            }

            double heldTotal = InstitutionHeldShares(asset.Id);
            if (heldTotal <= 0d)
            {
                return 0d;
            }

            double wanted = Math.Min(shares, heldTotal);
            double ratio = wanted / heldTotal;
            double taken = 0d;

            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                InstitutionHoldingData holding = institution == null ? null : institution.FindHolding(asset.Id);
                if (holding == null || holding.Shares <= 0d)
                {
                    continue;
                }

                double cut = holding.Shares * ratio;
                if (cut <= 0d)
                {
                    continue;
                }

                if (cut > holding.Shares)
                {
                    cut = holding.Shares;
                }

                holding.Shares -= cut;
                if (holding.Shares < 0.000001d)
                {
                    holding.Shares = 0d;
                }

                taken += cut;
                institution.Cash = CitizenCashRules.ClampCash(institution.Cash + cut * price);
                m_TickSellValue += cut * price;
            }

            SyncInstitutionCashPool();
            return taken;
        }

        /// <summary>并购换股：逐家迁移目标持仓到收购方，不产生现金。</summary>
        public double ConvertInstitutionHolding(string targetAssetId, string acquirerAssetId, double ratio)
        {
            if (string.IsNullOrEmpty(targetAssetId) || string.IsNullOrEmpty(acquirerAssetId)
                || !(ratio > 0d) || double.IsNaN(ratio) || double.IsInfinity(ratio))
            {
                return 0d;
            }

            double convertedTotal = 0d;
            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                InstitutionHoldingData target = institution == null ? null : institution.FindHolding(targetAssetId);
                if (target == null || !(target.Shares > 0d))
                {
                    continue;
                }

                double converted = target.Shares * ratio;
                InstitutionHoldingData acquirer = institution.EnsureHolding(acquirerAssetId);
                acquirer.Shares += converted;
                convertedTotal += converted;
                target.Shares = 0d;
                institution.Holdings.Remove(target);
            }

            return convertedTotal;
        }

        /// <summary>某机构在某只标的上的**真实持股数**（账本原值，断言 B㉒ 用）。</summary>
        public double InstitutionHeldSharesOf(string institutionId, string assetId)
        {
            if (string.IsNullOrEmpty(institutionId) || string.IsNullOrEmpty(assetId))
            {
                return 0d;
            }

            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                if (institution == null || !string.Equals(institution.Id, institutionId, StringComparison.Ordinal))
                {
                    continue;
                }

                InstitutionHoldingData holding = institution.FindHolding(assetId);
                return holding == null || holding.Shares <= 0d ? 0d : holding.Shares;
            }

            return 0d;
        }

        /// <summary>某只标的的**机构桶账本值**（= Σ 各家，改造 B 的唯一事实来源）。</summary>
        public double InstitutionLedgerValue(string assetId)
        {
            MarketAsset asset = string.IsNullOrEmpty(assetId) ? null : FindAsset(assetId);
            return asset == null ? 0d : asset.CitizenHoldingValueInstitution;
        }

        /// <summary>某只标的的**机构实体**持仓股数（Σ 各家）。</summary>
        public double InstitutionHeldShares(string assetId)
        {
            if (m_Institutions.Count == 0 || string.IsNullOrEmpty(assetId))
            {
                return 0d;
            }

            double total = 0d;
            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                InstitutionHoldingData holding = institution == null ? null : institution.FindHolding(assetId);
                if (holding != null && holding.Shares > 0d)
                {
                    total += holding.Shares;
                }
            }

            return total;
        }

        /// <summary>全市场机构实体持仓市值合计（快照 `citizenInstitutionEntityValue`）。</summary>
        public double InstitutionValueTotal()
        {
            double total = 0d;
            for (int i = 0; i < m_Institutions.Count; i++)
            {
                total += m_Institutions[i].HoldingsValue(PriceOfAsset);
            }

            return total;
        }

        /// <summary>机构桶现金 = Σ 各家现金（镜像同步，保证"桶 = 各家之和"）。</summary>
        private void SyncInstitutionCashPool()
        {
            if (m_Institutions.Count == 0)
            {
                return;
            }

            double sum = 0d;
            for (int i = 0; i < m_Institutions.Count; i++)
            {
                sum += CitizenCashRules.ClampCash(m_Institutions[i].Cash);
            }

            m_InstitutionCash = sum;
        }

        /// <summary>把一笔钱按各家现金比例发给机构（Σ 不变，只是重新分配）。</summary>
        private void DistributeInstitutionCash(double amount)
        {
            if (amount == 0d)
            {
                return;
            }

            if (m_Institutions.Count == 0)
            {
                m_InstitutionCash = CitizenCashRules.ClampCash(m_InstitutionCash + amount);
                return;
            }

            if (amount > 0d)
            {
                // 流入：按 Size 比例（规模大的机构分到更多）
                double sizeSum = 0d;
                for (int i = 0; i < m_Institutions.Count; i++)
                {
                    sizeSum += m_Institutions[i].Size > 0d ? m_Institutions[i].Size : 1d;
                }

                for (int i = 0; i < m_Institutions.Count; i++)
                {
                    double weight = m_Institutions[i].Size > 0d ? m_Institutions[i].Size : 1d;
                    m_Institutions[i].Cash = CitizenCashRules.ClampCash(
                        m_Institutions[i].Cash + amount * (weight / sizeSum));
                }
            }
            else
            {
                // 流出：按现有现金比例扣（没人有钱就都扣 0）
                double cashSum = 0d;
                for (int i = 0; i < m_Institutions.Count; i++)
                {
                    cashSum += CitizenCashRules.ClampCash(m_Institutions[i].Cash);
                }

                if (cashSum <= 0d)
                {
                    return;
                }

                double take = Math.Min(-amount, cashSum);
                for (int i = 0; i < m_Institutions.Count; i++)
                {
                    double share = CitizenCashRules.ClampCash(m_Institutions[i].Cash) / cashSum;
                    m_Institutions[i].Cash = CitizenCashRules.ClampCash(
                        m_Institutions[i].Cash - take * share);
                }
            }

            SyncInstitutionCashPool();
        }

        /// <summary>市场里是否存在成长板标的（决定会不会分配"只买成长板"的机构偏好）。</summary>
        private bool HasGrowthBoardAsset()
        {
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset != null && !asset.Delisted && asset.Kind == AssetKind.Stock
                    && BoardAccessRules.IsGrowthBoard(asset.Board))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 每游戏日检查一次机构家数（生成 / 退出 / 破产清理）。
        ///
        /// 顺序硬要求：在 <see cref="SettleCitizenCash"/> **之后** —— 新机构要有真钱可分，
        /// 否则"现金 &gt; 0"这条不变量在空池子时会立刻破掉。
        /// </summary>
        private void EnsureInstitutions(CityMetrics metrics, bool newDay)
        {
            if (!m_CashEngaged || metrics == null || !newDay)
            {
                return;
            }

            int target = InstitutionEntityRules.TargetCount(metrics.Population);

            // ① 破产 / 规模过小 ⇒ 退出（家数不变也要检查）。
            for (int i = m_Institutions.Count - 1; i >= 0; i--)
            {
                InstitutionEntity institution = m_Institutions[i];
                double holdingsValue = institution.HoldingsValue(PriceOfAsset);
                if (InstitutionEntityRules.ShouldExit(institution.Cash, holdingsValue))
                {
                    RemoveInstitution(i, "现金与持仓同时低于阈值，退出市场");
                    return;
                }
            }

            // ② 家数不足 ⇒ 逐个出现（每天最多 1 家）。
            if (m_Institutions.Count < target)
            {
                for (int spawn = 0; spawn < InstitutionEntityRules.kMaxSpawnsPerDay; spawn++)
                {
                    if (m_Institutions.Count >= target)
                    {
                        break;
                    }

                    if (!SpawnInstitution(metrics))
                    {
                        break;
                    }
                }

                return;
            }

            // ③ 家数过多 ⇒ 最小的那家退出。
            if (m_Institutions.Count > target)
            {
                int weakest = 0;
                double weakestAssets = double.MaxValue;
                for (int i = 0; i < m_Institutions.Count; i++)
                {
                    double assets = m_Institutions[i].Cash + m_Institutions[i].HoldingsValue(PriceOfAsset);
                    if (assets < weakestAssets)
                    {
                        weakestAssets = assets;
                        weakest = i;
                    }
                }

                RemoveInstitution(weakest, "城市规模缩小，规模最小的机构退出");
            }
        }

        /// <summary>
        /// 新建一家机构：现金从**机构桶现金池**里划走（不凭空印钱），名字/风险偏好/板块偏好
        /// 全部按序号确定性生成（中文名，绝不允许 "Inst1" 这类占位名）。
        /// </summary>
        private bool SpawnInstitution(CityMetrics metrics)
        {
            double pool = CitizenCashRules.ClampCash(m_InstitutionCash);
            int newCount = m_Institutions.Count + 1;
            double endowment = pool / newCount;
            if (endowment <= 0d)
            {
                // 池子里没钱 ⇒ 先不建（"没有钱就没有机构"），下一个结算日再试。
                if (m_LastInstitutionNotice.Length == 0 || !m_LastInstitutionNotice.StartsWith("资金池未注资"))
                {
                    m_LastInstitutionNotice = "资金池未注资：暂不生成新机构（等待日结算）";
                    ModDiagnostics.Info(m_LastInstitutionNotice);
                }

                return false;
            }

            // 从已有机构（或池子）里扣出这笔钱：Σ 各家现金 + 池子余额 保持守恒。
            if (m_Institutions.Count > 0)
            {
                DistributeInstitutionCash(-endowment);
            }

            InstitutionEntity institution = new InstitutionEntity();
            int serial = m_NextInstitutionSerial;
            m_NextInstitutionSerial = serial + 1;
            institution.Serial = serial;
            institution.Id = "INST-" + (serial + 1).ToString();
            institution.Name = InstitutionEntityRules.NameFor(CityName, serial);
            institution.Size = endowment;
            institution.Cash = endowment;
            institution.RiskAppetite = InstitutionEntityRules.RiskAppetiteFor(serial);
            institution.PreferredBoard = InstitutionEntityRules.PreferredBoardFor(serial, HasGrowthBoardAsset());
            institution.SinceDay = metrics.DayIndex;
            m_Institutions.Add(institution);

            m_LastInstitutionNotice = "机构「" + institution.Name + "」进入市场（第 "
                + m_Institutions.Count.ToString() + " 家，规模 "
                + endowment.ToString("0.##") + "）";
            ModDiagnostics.Info(m_LastInstitutionNotice + " board="
                + InstitutionEntityRules.BoardCode(institution.PreferredBoard)
                + " appetite=" + institution.RiskAppetite.ToString("0.###"));
            m_StatusMessage = m_LastInstitutionNotice;
            SyncInstitutionCashPool();
            return true;
        }

        /// <summary>
        /// 让一家机构退出：持仓**并入市民池**（价值原样留下，不凭空消失），
        /// 现金回到机构桶现金池再分给留下的机构。
        /// </summary>
        private void RemoveInstitution(int index, string reason)
        {
            if (index < 0 || index >= m_Institutions.Count)
            {
                return;
            }

            InstitutionEntity institution = m_Institutions[index];
            double releasedCash = CitizenCashRules.ClampCash(institution.Cash);
            m_Institutions.RemoveAt(index);
            // 它的持仓记录被丢弃 ⇒ InstitutionValueOf 归零 ⇒ 那部分价值自动算进
            // "非机构（散户+大户）"那一份 ⇒ 市民总持仓市值不变（断言 B⑰）。
            DistributeInstitutionCash(releasedCash);
            SyncInstitutionCashPool();

            m_LastInstitutionNotice = "机构「" + institution.Name + "」退出市场：" + reason
                + "（现金 " + releasedCash.ToString("0.##") + " 并入机构池，持仓留在市民池）";
            ModDiagnostics.Info(m_LastInstitutionNotice);
            m_StatusMessage = m_LastInstitutionNotice;
        }

        /// <summary>
        /// 机构份额的**逐家交易**（唯一收口）。
        ///
        /// 入参：<paramref name="institutionTargetValue"/> = 机构桶在该标的上的目标市值，
        /// <paramref name="otherValueAfter"/> = 该标的上"非机构（散户+大户）"那部分的市值。
        ///
        /// 每家买入必须**同时**满足：板块准入 + 整手 + 总股本可买量 + 自己现金够 + 没被锁；
        /// 卖出受"逐家 5% 锁"与"桶级异动锁（兼容口径：为真 ⇒ 全部机构都不能减仓）"约束。
        /// 返回：Σ 各家持仓市值（机构桶聚合值 = 这个数，断言 B⑨）。
        /// </summary>
        private double TradeInstitutions(MarketAsset asset, double institutionTargetValue, double otherValueAfter)
        {
            if (m_Institutions.Count == 0 || asset == null || asset.Price <= 0d)
            {
                return InstitutionValueOf(asset);
            }

            double price = asset.Price;
            double feePercent = CitizenFeePercent;
            double feeRate = CitizenCashRules.ClampFeePercent(feePercent) / 100d;
            double appetite = InstitutionEntityRules.AppetiteFactor(HerdOf(asset), EffectivePanicOf(asset));
            // 桶级异动锁（严重异动 ⇒ 全部机构都不许减仓；与逐家 5% 锁取"或"）
            bool bucketSellLocked = IsInstitutionSellLocked(asset);

            // 总股本可买量（共享池）：机构整体能再加多少股 = 可买量 − 非机构已占的股数 − 机构已持有。
            double playerHeld = PlayerHeldSharesProvider == null ? 0d : PlayerHeldSharesProvider(asset.Id);
            double maxCitizenShares = ShareSupplyRules.MaxCitizenShares(asset, playerHeld);
            double otherHeldShares = otherValueAfter > 0d ? otherValueAfter / price : 0d;
            double institutionHeldShares = InstitutionHeldShares(asset.Id);
            double capacityExtraShares = maxCitizenShares - otherHeldShares - institutionHeldShares;
            if (double.IsNaN(capacityExtraShares) || double.IsInfinity(capacityExtraShares)
                || capacityExtraShares < 0d)
            {
                capacityExtraShares = 0d;
            }

            // 目标份额的权重：规模 × (0.5 + 风险偏好)，只统计**板块准入合格**的机构。
            double weightSum = 0d;
            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                if (!InstitutionEntityRules.CanBuyBoard(institution.PreferredBoard, asset.Board)
                    && !HoldsAsset(institution, asset.Id))
                {
                    // 板块不合格**且本来就没持有** ⇒ 完全不参与该标的（权重 0）
                    continue;
                }

                weightSum += InstitutionWeight(institution);
            }

            double totalAfter = 0d;
            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                InstitutionHoldingData holding = institution.FindHolding(asset.Id);
                double heldShares = holding != null && holding.Shares > 0d ? holding.Shares : 0d;
                double heldValue = heldShares * price;

                double weight = InstitutionWeight(institution);
                double targetValue = weightSum > 0d ? institutionTargetValue * (weight / weightSum) : 0d;
                // 情绪调制"本拍的买入力度"（herd 追买 / panic 收手），不改目标值。
                double step = (targetValue - heldValue) * kCitizenHoldingAdapt * appetite;

                if (step > 0d)
                {
                    // ---- 买入：板块准入 ----
                    if (!InstitutionEntityRules.CanBuyBoard(institution.PreferredBoard, asset.Board))
                    {
                        step = 0d;
                    }

                    if (step > 0d)
                    {
                        // ---- 买入：自己现金够（含手续费）----
                        double affordable = institution.Cash / (1d + feeRate);
                        if (step > affordable)
                        {
                            step = affordable;
                        }

                        // ---- 买入：总股本可买量（共享池）----
                        double capacityValue = capacityExtraShares * price;
                        if (step > capacityValue)
                        {
                            step = capacityValue;
                        }

                        // ---- 买入：整手（1 手 = 100 股；成长板最低 2 手）----
                        double desiredShares = step / price;
                        double quantity = InstitutionEntityRules.LotFloor(desiredShares, asset.Board);
                        if (quantity <= 0d)
                        {
                            step = 0d;
                        }
                        else
                        {
                            step = quantity * price;
                            double cost = step * (1d + feeRate);
                            // 整手取整后可能略微超出可负担额：再退一手，绝不透支。
                            while (cost > institution.Cash + 0.000001d && quantity > 0d)
                            {
                                quantity -= BoardAccessRules.LotShares;
                                if (quantity < 0d)
                                {
                                    quantity = 0d;
                                }

                                step = quantity * price;
                                cost = step * (1d + feeRate);
                            }

                            if (quantity <= 0d)
                            {
                                step = 0d;
                            }
                            else
                            {
                                double fee = CitizenCashRules.FeeOn(step, feePercent);
                                institution.Cash = CitizenCashRules.ClampCash(institution.Cash - step - fee);
                                holding = institution.EnsureHolding(asset.Id);
                                holding.Shares += quantity;
                                heldShares += quantity;
                                capacityExtraShares -= quantity;
                                if (capacityExtraShares < 0d)
                                {
                                    capacityExtraShares = 0d;
                                }

                                m_TickBuyValue += step;
                                m_TickFee += fee;
                                m_CumulativeFees += fee;
                            }
                        }
                    }
                }
                else if (step < 0d)
                {
                    // ---- 卖出：桶级异动锁（兼容口径，全部机构）或逐家 5% 锁 ⇒ 不许减持 ----
                    bool institutionLocked = holding != null
                        && BlockHolderLockRules.IsLocked(holding.BlockHolderLockUntilDay, m_DayIndex);
                    double sell = -step;
                    if (sell > heldValue)
                    {
                        sell = heldValue;
                    }

                    if (bucketSellLocked || institutionLocked)
                    {
                        sell = 0d;
                    }

                    if (sell > 0d)
                    {
                        double quantity = sell / price;
                        if (quantity > heldShares)
                        {
                            quantity = heldShares;
                        }

                        double gross = quantity * price;
                        double fee = CitizenCashRules.FeeOn(gross, feePercent);
                        institution.Cash = CitizenCashRules.ClampCash(institution.Cash + gross - fee);
                        holding.Shares -= quantity;
                        if (holding.Shares < 0.000001d)
                        {
                            holding.Shares = 0d;
                        }

                        heldShares -= quantity;
                        m_TickSellValue += gross;
                        m_TickFee += fee;
                        m_CumulativeFees += fee;
                    }
                }

                // ---- 逐家 5% 锁状态推进（用最新股数；唯一状态机来自 BlockHolderLockRules）----
                if (holding != null)
                {
                    InstitutionEntityRules.AdvanceInstitutionLock(holding, asset.Shares, m_DayIndex);
                }

                totalAfter += heldShares * price;
            }

            return totalAfter;
        }

        private static double InstitutionWeight(InstitutionEntity institution)
        {
            if (institution == null)
            {
                return 0d;
            }

            double size = institution.Size > 0d ? institution.Size : 1d;
            return size * (0.5d + Math.Max(0d, Math.Min(1d, institution.RiskAppetite)));
        }

        private static bool HoldsAsset(InstitutionEntity institution, string assetId)
        {
            InstitutionHoldingData holding = institution == null ? null : institution.FindHolding(assetId);
            return holding != null && holding.Shares > 0d;
        }

        /// <summary>
        /// **机构实体**存档块（随 <see cref="CitizenCashStateData"/> 一起往返）：
        /// 实体列表 + 名字序号 + 公告。现金与持仓都在实体里，读到什么就是什么。
        /// </summary>
        private void WriteInstitutions(CitizenCashStateData state)
        {
            if (state == null)
            {
                return;
            }

            state.Institutions = new List<InstitutionEntity>();
            for (int i = 0; i < m_Institutions.Count; i++)
            {
                InstitutionEntity institution = m_Institutions[i];
                InstitutionEntity copy = new InstitutionEntity();
                copy.Id = institution.Id;
                copy.Serial = institution.Serial;
                copy.Name = institution.Name;
                copy.Size = institution.Size;
                copy.Cash = institution.Cash;
                copy.RiskAppetite = institution.RiskAppetite;
                copy.PreferredBoard = institution.PreferredBoard;
                copy.SinceDay = institution.SinceDay;
                copy.Holdings = new List<InstitutionHoldingData>();
                if (institution.Holdings != null)
                {
                    for (int h = 0; h < institution.Holdings.Count; h++)
                    {
                        InstitutionHoldingData source = institution.Holdings[h];
                        if (source == null || source.Shares <= 0d)
                        {
                            continue;
                        }

                        InstitutionHoldingData holding = new InstitutionHoldingData();
                        holding.AssetId = source.AssetId;
                        holding.Shares = source.Shares;
                        holding.BlockHolderArmed = source.BlockHolderArmed;
                        holding.BlockHolderLockUntilDay = source.BlockHolderLockUntilDay;
                        copy.Holdings.Add(holding);
                    }
                }

                state.Institutions.Add(copy);
            }

            state.NextInstitutionSerial = m_NextInstitutionSerial;
            state.InstitutionNotice = m_LastInstitutionNotice ?? string.Empty;
        }

        /// <summary>读档恢复机构实体（旧档缺失 ⇒ 空列表 ⇒ 不生成机构）。</summary>
        private void ReadInstitutions(CitizenCashStateData state)
        {
            m_Institutions.Clear();
            if (state == null)
            {
                m_NextInstitutionSerial = 0;
                m_LastInstitutionNotice = string.Empty;
                return;
            }

            m_NextInstitutionSerial = state.NextInstitutionSerial > 0 ? state.NextInstitutionSerial : 0;
            m_LastInstitutionNotice = state.InstitutionNotice ?? string.Empty;
            if (state.Institutions == null)
            {
                return;
            }

            for (int i = 0; i < state.Institutions.Count; i++)
            {
                InstitutionEntity source = state.Institutions[i];
                if (source == null || string.IsNullOrEmpty(source.Id))
                {
                    continue;
                }

                InstitutionEntity institution = new InstitutionEntity();
                institution.Id = source.Id;
                institution.Serial = source.Serial;
                institution.Name = string.IsNullOrEmpty(source.Name)
                    ? InstitutionEntityRules.NameFor(CityName, source.Serial)
                    : source.Name;
                institution.Size = source.Size > 0d ? source.Size : 0d;
                institution.Cash = CitizenCashRules.ClampCash(source.Cash);
                institution.RiskAppetite = source.RiskAppetite > 0d ? source.RiskAppetite : 0d;
                institution.PreferredBoard = source.PreferredBoard;
                institution.SinceDay = source.SinceDay;
                institution.Holdings = new List<InstitutionHoldingData>();
                if (source.Holdings != null)
                {
                    for (int h = 0; h < source.Holdings.Count; h++)
                    {
                        InstitutionHoldingData saved = source.Holdings[h];
                        if (saved == null || string.IsNullOrEmpty(saved.AssetId))
                        {
                            continue;
                        }

                        InstitutionHoldingData holding = new InstitutionHoldingData();
                        holding.AssetId = saved.AssetId;
                        holding.Shares = saved.Shares > 0d ? saved.Shares : 0d;
                        holding.BlockHolderArmed = saved.BlockHolderArmed;
                        holding.BlockHolderLockUntilDay =
                            saved.BlockHolderLockUntilDay >= 0 ? saved.BlockHolderLockUntilDay : -1;
                        institution.Holdings.Add(holding);
                    }
                }

                m_Institutions.Add(institution);
                if (source.Serial >= m_NextInstitutionSerial)
                {
                    m_NextInstitutionSerial = source.Serial + 1;
                }
            }

            SyncInstitutionCashPool();
        }

        /// <summary>
        /// 本 tick 的**市场恐慌度**（0..1，契约 §十二 v2.19）。
        ///
        /// 由每支标的的 <see cref="PanicOf"/> 按「市民基础权重」加权平均、再乘传染放大
        /// <see cref="kPanicMarketBreadth"/> 得到。只进 cityMood 的市民项与
        /// <see cref="CitizenWeight"/>，**不加快照键**（快照仍是 272 键）。
        ///
        /// 注意：聚合用**不含**恐慌削减的 <see cref="CitizenBaseWeight"/>，
        /// 否则「恐慌 ⇒ 权重下降 ⇒ 恐慌度下降」会形成自反馈，把板块恐慌度压到 0.2 以下。
        /// </summary>
        public double LastPanicMarket
        {
            get { return m_LastPanicMarket; }
        }

        // =====================================================================
        // 集合竞价 / 隔夜挂单 → 市民情绪（AUCTION-OVERNIGHT-DESIGN.md §四之二）
        //
        // ⚠️ 分工（与「情绪线」的协调）：本类**只承载"挂单簿 → 情绪信号"的承载位**，
        // 即把 `ExchangeStore` 每 tick 算出的 herd / panic 增量夹取后存下来，并对外只读暴露。
        // **cityMood 的市民项与 CitizenWeight 由情绪线统一消费**（那边正在加
        // herd / follow / pending），本节刻意**不**去改 cityMood，也不另建一套 herd 通道。
        //
        // 上限与衰减都在这里落地（设计 §四之二 D「反馈系数不设上限」是明令禁止的设计）：
        //   · 夹取：±AuctionRules.kAuctionFeedbackMax（0.35）；
        //   · 衰减：调用方每 tick 传"衰减后的绝对值"进来，本类再做一次夹取兜底
        //     ⇒ 即使调用方算错，也不会把情绪推出上限。
        // =====================================================================

        /// <summary>
        /// 集合竞价反馈的每 tick 衰减系数（与恐慌记忆同一常量 0.88）。
        /// **必须有衰减**：否则挂单簿一旦偏买就永久推高情绪，形成单向崩塌（设计 §四之二 D）。
        /// </summary>
        public const double kAuctionFeedbackDecay = kPanicMemoryDecay;

        /// <summary>herd 信号进入 cityMood 时的建议权重（**由情绪线使用**；本类不消费）。</summary>
        public const double kAuctionMoodWeight = 0.60d;

        /// <summary>
        /// 本 tick 生效的集合竞价 herd 信号（−0.35..+0.35，正 = 挂单簿偏买 ⇒ 市民追买）。
        ///
        /// **只读信号位**：情绪线把它并进 cityMood 的从众项即可（设计 §四之二 B 的正反馈），
        /// 集合竞价侧只负责测出"盘口有多偏"。
        /// </summary>
        public double LastAuctionHerd
        {
            get { return m_AuctionHerd; }
        }

        /// <summary>
        /// 本 tick 生效的集合竞价 panic 增量（0..0.35，挂单簿预期跌幅越大越高）。
        /// **只读信号位**，与 <see cref="LastAuctionHerd"/> 同一分工：情绪线统一消费。
        /// </summary>
        public double LastAuctionPanicBoost
        {
            get { return m_AuctionPanic; }
        }

        /// <summary>
        /// 挂单簿把本 tick 的 herd / panic 值喂进来（`ExchangeStore` 在推进行情**之前**调用）。
        ///
        /// 语义是**绝对值**（不是增量）：衰减由调用方算好（`× kAuctionFeedbackDecay` + 本拍增量），
        /// 本方法只做夹取 —— 这样"上限"只有 <see cref="AuctionRules.kAuctionFeedbackMax"/> 一处口径，
        /// 无论调用方传什么都不会把情绪推出上限。
        /// </summary>
        public void SetAuctionFeedback(double herd, double panic)
        {
            double limit = AuctionRules.kAuctionFeedbackMax;
            m_AuctionHerd = AuctionRules.Clamp(herd, -limit, limit);
            m_AuctionPanic = AuctionRules.Clamp(panic, 0d, limit);
        }

        /// <summary>
        /// 把**开盘价**落到行情上（集合竞价 09:30 开盘撮合的唯一价格写入口）。
        ///
        /// 为什么放在引擎里：价格 / 本日开盘 / 日高低 / 涨跌停夹取全部是引擎拥有的状态，
        /// 让调用方（`ExchangeStore`）直接改 `asset.Price` 会绕过涨跌停与 K 线的口径。
        /// </summary>
        public void ApplyOpeningPrice(MarketAsset asset, double openingPrice)
        {
            if (asset == null || double.IsNaN(openingPrice) || double.IsInfinity(openingPrice)
                || openingPrice <= 0.000001d)
            {
                return;
            }

            asset.Price = Math.Max(0.1d, openingPrice);
            // 设计 §四之二 D：开盘价仍受涨跌停约束（集合竞价不得把价格推到板外）。
            asset.ClampPriceToLimit(m_DefaultPriceLimit);
            asset.SessionOpen = asset.Price;
            UpdateSessionRange(asset);
        }

        // =====================================================================
        // 价格冻结（契约 §八 v1.2）
        // =====================================================================
        //
        // **语义：没有成交就不该有价格变动。** 休市/熔断期间真实市场是收盘的，
        // 价格必须停在最后一笔成交价上，K 线也不再生成（图表停在最后一根）。
        //
        // 为什么需要它：本引擎的价格由**自身的每 tick 随机游走**推进
        // （`asset.Price = Price * (1 + cityMood + meanReversion + noise + seasonal + fundamental)`），
        // 这条推进**不受**玩家下单闸门影响；市民资金流也只是通过 `cityMood` 间接参与。
        // 因此必须在**引擎内部**冻结 —— 只加下单闸门是不够的（这正是玩家看到的"休市仍在波动"）。

        /// <summary>全市场是否冻结价格（休市 或 熔断）。</summary>
        public bool MarketFrozen;

        /// <summary>需要单独冻结的标的 id（**停牌**：只冻结该标的，其他照常）。</summary>
        public List<string> FrozenAssetIds = new List<string>();

        /// <summary>
        /// 「自由市场模式」（契约 §三十三）：由 <c>ExchangeStore</c> 每 tick 推入
        /// （触发条件 = 设置里关闭交易时段限制）。
        ///
        /// 本引擎侧承载其中一条规则：**所有交易者 T+0** —— 市民冻结份额每 tick 直接清零，
        /// 结算滞后（T+1）在该模式下不成立。涨跌幅无限制由
        /// <see cref="DefaultPriceLimit"/> = 0 承载（同样由 ExchangeStore 下发）。
        /// </summary>
        public bool FreeMarketMode;

        /// <summary>
        /// **玩家在某只标的上的多头持仓（股）**查询钩子 —— 总股本硬约束用。
        ///
        /// 由 <c>ExchangeStore</c> 接到 `ShareSupplyRules.PlayerHeldShares(Σ Position, assetId)` 上。
        /// 为什么用委托而不是让行情引擎持有 `TradingEngine`：行情引擎既不被序列化、
        /// 也不该反向依赖交易引擎（那会形成循环依赖）；未接线（null）时按 0 处理 ⇒
        /// 市民目标上限退化为 `总股本 − 限售股`，**仍然受约束**，只是不知道玩家已经占了多少。
        /// </summary>
        public Func<string, double> PlayerHeldSharesProvider;

        /// <summary>该标的是否处于冻结（全市场冻结 或 被单独停牌）。</summary>
        public bool IsAssetFrozen(string assetId)
        {
            if (MarketFrozen)
            {
                return true;
            }

            if (FrozenAssetIds == null || string.IsNullOrEmpty(assetId))
            {
                return false;
            }

            for (int i = 0; i < FrozenAssetIds.Count; i++)
            {
                if (string.Equals(FrozenAssetIds[i], assetId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>当前是否**任一**标的被冻结（界面据此显示"价格已冻结"）。</summary>
        public bool AnyPriceFrozen
        {
            get { return MarketFrozen || (FrozenAssetIds != null && FrozenAssetIds.Count > 0); }
        }

        /// <summary>
        /// 证券交易所当前等级。雀币等股票的解锁条件需要读取该等级，
        /// 由 ExchangeStore 在推进等级后同步进来。
        /// </summary>
        public int ExchangeLevel
        {
            get { return m_ExchangeLevel; }
            set { m_ExchangeLevel = value < 1 ? 1 : value; }
        }

        /// <summary>
        /// 评估全部股票的解锁状态。与 CS1 一致，解锁一旦达成即永久保留。
        /// </summary>
        private void EvaluateUnlocks(CityMetrics metrics)
        {
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset.Kind == AssetKind.Futures || asset.Unlock == UnlockKind.None)
                {
                    asset.Unlocked = true;
                    asset.UnlockCurrent = asset.UnlockThreshold;
                    continue;
                }

                double current = UnlockRules.CurrentValue(asset.Unlock, metrics, m_ExchangeLevel);
                asset.UnlockCurrent = current;
                if (current + 0.0001d >= asset.UnlockThreshold)
                {
                    asset.Unlocked = true;
                }
            }
        }

        public MarketAsset FindAsset(string assetId)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return null;
            }

            for (int i = 0; i < m_Assets.Count; i++)
            {
                if (string.Equals(m_Assets[i].Id, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return m_Assets[i];
                }
            }

            return null;
        }

        public string ApplyCityTick(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return "No city metrics";
            }

            // 每拍重置诊断预算：逐标的明细超预算会被折叠成一行汇总，
            // 避免"一拍打 300 行"造成的同步文件写入停顿（玩家报的间歇性卡顿）。
            ModDiagnostics.BeginTick();

            // Contract 12 v2.13 diagnostic: prove WHICH metrics object reaches the factor path.
            // Throttled to once every 60 game days (it used to flood the log every tick).
            if (s_LastFactorInputDay < 0 || metrics.DayIndex - s_LastFactorInputDay >= 60)
            {
            ModDiagnostics.Info("Factor input: population=" + metrics.Population
                + " education=" + metrics.EducationCount.ToString("0")
                + " treasury=" + metrics.Treasury
                + " tourists=" + metrics.TouristCount.ToString("0")
                + " airPassengers=" + metrics.AirPassengers.ToString("0"));
                s_LastFactorInputDay = metrics.DayIndex;
            }

            bool firstTick = m_PreviousMetrics == null && !m_HasImportedState;
            bool dayChanged = m_PreviousMetrics != null && metrics.DayIndex > m_DayIndex;
            bool newDay = firstTick || dayChanged;
            m_TickIndex = metrics.TickIndex;
            m_DayIndex = metrics.DayIndex;

            // ===== 市民资金池：本拍流水清零 + 记录拍前现金 =====
            // 必须在**任何**现金变动（日结算 / 买卖）之前，否则 Δ现金 的分母就是错的。
            m_TickBuyValue = 0d;
            m_TickSellValue = 0d;
            m_TickFee = 0d;
            m_TickIncome = 0d;
            m_TickExpense = 0d;
            m_CashAtTickStart = m_RetailCash + m_AffluentCash + m_InstitutionCash;

            // 每游戏日结算一次「收入 − 支出」（含首次注资）。
            // 顺序硬要求：在 DistributeCitizenHoldings **之前** —— 新一天的钱必须当天就能用。
            SettleCitizenCash(metrics, newDay);

            // 机构实体化（改造 B）：每游戏日检查一次家数（生成 / 退出 / 破产清理）。
            // 必须在日结算**之后** —— 新机构要有真钱可分（"现金 > 0" 不变量）。
            EnsureInstitutions(metrics, newDay);

            Dictionary<MarketFactor, double> factors = CalculateFactorScores(metrics);

            // Contract 12 v2.16 diagnostic: the actual factor scores (throttled to 60 game days).
            // If the values here are non-zero but `fundamental` is 0 in the market line, the break
            // is in ScoreForAsset (weights / availability); if they are 0, it is in the formulas.
            if (s_LastFactorScoreDay < 0 || metrics.DayIndex - s_LastFactorScoreDay >= 60)
            {
                s_LastFactorScoreDay = metrics.DayIndex;
                double fEdu = factors[MarketFactor.EducationLevel];
                double fPop = factors[MarketFactor.PopulationGrowth];
                double fFiscal = factors[MarketFactor.FiscalBalance];
                double fTour = factors[MarketFactor.Tourism];
                double fAir = factors[MarketFactor.AirPassengers];
                MarketAsset probe = m_Assets.Count > 0 ? m_Assets[0] : null;
                bool probeDegraded = false;
                double probeImpact = probe == null ? 0d : ScoreForAsset(probe, factors, metrics, out probeDegraded);
                ModDiagnostics.Info("Factor score: edu=" + fEdu.ToString("0.000")
                    + " pop=" + fPop.ToString("0.000")
                    + " fiscal=" + fFiscal.ToString("0.000")
                    + " tourism=" + fTour.ToString("0.000")
                    + " air=" + fAir.ToString("0.000")
                    + " | probe=" + (probe == null ? "-" : probe.Id)
                    + " degraded=" + probeDegraded
                    + " impact=" + probeImpact.ToString("0.0000")
                    + " weights=" + (probe == null || probe.Factors == null ? 0 : probe.Factors.Count));
            }
            // 读档后的第一个 tick 不会触发 newDay（已导入存档状态），
            // 因此这里额外在首个 tick 输出一次财政诊断，否则要等到日期翻页才看得到。
            if (newDay || m_PreviousMetrics == null)
            {
                ModDiagnostics.LogFiscal(factors[MarketFactor.FiscalBalance], metrics);
            }

            // 契约 §十二 v2.19：先聚合「市场恐慌度」，再据此算 cityMood 的市民项。
            // 契约 §十二 v2.20：再聚合「市场从众度」，并推进未满足需求（挂账）。
            // 顺序固定：panic → herd → pending（挂账会读 herd，且必须在本拍的 DecayEventImpact 之前
            // 取值，与 panic 保持一致）。
            m_LastPanicMarket = ComputePanicMarket();
            m_LastHerdMarket = ComputeHerdMarket();
            m_LastTrendMarket = ComputeTrendMarket();
            AdvanceCitizenHerdDemand();

            // 城市影响因子（契约 §十二）：财政 / 人口 / 贸易三项整体上调约 15%，
            // 让城市景气对大盘的牵引更明显；不新增因子，避免刷新首拍就被水平型因子顶满。
            double cityMood = factors[MarketFactor.FiscalBalance] * 0.0028d
                + factors[MarketFactor.PopulationGrowth] * 0.0014d
                + factors[MarketFactor.Trade] * 0.0011d;

            if (m_CitizenFlow != null)
            {
                // 契约 §十二 v2.19：市民项不再只看「净流入」这个恒偏正的标量。
                // 利空冲击把 panicMarket 推高后，同一项会被扣成**负值**（市民恐慌撤离），
                // 这是玩家反馈「发起负面事件后行情依旧被市民资金往上推」的修复点。
                // 无市民流（CI 未桥接）时保持原行为：整个市民项为 0，不做恐慌扣减。
                //
                // 契约 §十二 v2.20：同一项再叠加三个市民行为项（设计文档 §三 的公式）
                //   + HerdMoodWeight × herdMarket   利好抢买 / 利空抢卖（双向）
                //   + PendingMoodWeight × pendingFlow  抢不到的量继续施压（直到成交为止）
                //   + FollowMoodWeight × followersFlow  玩家成交后的同向跟随（**全市场**那一份，v2.24 起只留 30%）
                // 三者在「无事件且玩家未成交」时**恰好为 0.0**，加法不改变任何位 ⇒ 逐位一致。
                // v2.25 的趋势项（见下）在无趋势时同样恰好为 0。
                //
                // ⚠️ v2.24：跟随的主通道已经搬到**该股级**（见 NotePlayerTrade / FollowPricePressure /
                // DistributeCitizenHoldings）—— 因为 cityMood 是**全市场标量**，100% 灌进来只会被
                // 其余标的稀释（玩家实测"市民没跟着我"）。这里保留 30% 的余味（可配：FollowMoodWeight）。
                //
                // 集合竞价线（AUCTION-OVERNIGHT-DESIGN §四之二）把「挂单簿 → 情绪」测成两个
                // 只读信号位并明确「由情绪线统一消费」，这里就是唯一的消费点：
                // LastAuctionHerd 并进从众项（权重用对方的 kAuctionMoodWeight），
                // LastAuctionPanicBoost 并进恐慌项。两者默认为 0 ⇒ 没有集合竞价时仍逐位一致。
                //
                // 契约 §十二 v2.25：再叠加**趋势项**（追涨杀跌）——
                // 近端 4 根 K 线累计涨跌越过死区后，市民顺着既有方向追加买卖压力。
                // 与事件 herd 的区别：herd 只认「消息冲击」，趋势项只认「价格自己走出来的方向」，
                // 两者同向时叠加（事件把价格推起来 ⇒ 市民追涨 ⇒ 价格继续走），
                // 无趋势时恒为 0 ⇒ 加减法不改变任何位。
                double citizenInflow = m_CitizenFlow.NetFlow * m_CitizenFlow.ParticipationRate;
                cityMood += (citizenInflow
                    + HerdMoodWeight * m_LastHerdMarket
                    + TrendMoodWeight * m_LastTrendMarket
                    + kAuctionMoodWeight * LastAuctionHerd
                    + PendingMoodWeight * m_LastPendingFlow
                    + FollowMoodWeight * m_FollowersFlow
                    - kPanicMoodWeight * (m_LastPanicMarket + LastAuctionPanicBoost)) * 0.0035d;
            }

            EvaluateUnlocks(metrics);

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];

                // 总股本兜底（旧存档缺失时按深度反推，不影响既有价格/持仓、且不会除零）。
                EnsureShares(asset, DepthFractionOfMarketCap);

                // 价格自愈（契约 §十二 v2.19）：价格一旦是 NaN / Infinity，后面所有算式都保持
                // 非有限（Math.Max(0.1, NaN) = NaN），存档**永不可用**。这里当场修回合法值。
                HealNonFinitePrice(asset);

                // ===== 已退市（被并购吸收）：价格冻结 + 不再产生成交量 =====
                // 事故（玩家实测「两家公司合并后仍在分开交易」）：v0.5.4 只做了三件事 ——
                // EnsureShares 跳过、指数成分过滤、PlaceOrder 拒新开仓 —— 被收购方**仍留在
                // m_Assets 里**，而本段循环是无条件遍历 m_Assets 的 ⇒ 它照常被算收益、写价、写量。
                // 探针实测（批准并购后连跑 5 拍，见 tests\DomainSmokeTests.TestDelistedAssetStopsTrading）：
                //   Price  10.102906729311 → 10.105785166582 → 10.126700560258 → 10.138564368441
                //          → 10.152665040326 → 10.127121379374（逐拍都在动，累计 +0.24%）
                //   Volume 168686.68 → 130812.88 → 178164.72 → 146519.36 → 147725.26 → 143651.27
                // 真 A 股吸收合并完成后它就是一张**已摘牌**的凭证：价格停在最后成交价、不再有
                // 任何撮合、也不再产生 K 线。这里直接 continue —— 与「休市 / 熔断 / 停牌」
                // 走同一条早退路径（跳过随机游走、冲击回归、公允值、成交量、会话高低与 K 线）。
                if (asset.Delisted)
                {
                    // 成交量归零（断言①）：留着旧值会让界面显示一个**永不更新却非零**的成交量，
                    // 玩家读起来就是"它还在交易"。
                    asset.Volume = 0d;
                    asset.ImpactOffset = 0d;
                    asset.EventImpact = 0d;
                    asset.LastReturn = 0d;
                    asset.LastFundamental = 0d;
                    asset.LastCityMood = 0d;
                    asset.LastNoise = 0d;
                    asset.LastMeanReversion = 0d;
                    // 新的一日：把「昨收 / 今开 / 最高 / 最低」全部对齐到冻结价。
                    // 否则昨收停在摘牌前那一天 ⇒ 界面会一直显示一个**不会变的涨跌幅**
                    // （既不是 0，也没有任何行情含义）。注意这里**只写这四个参考价**，
                    // 绝不写 asset.Price —— 价格必须逐位冻结（断言②）。
                    if (newDay)
                    {
                        asset.PreviousClose = asset.Price;
                        asset.SessionOpen = asset.Price;
                        asset.SessionHigh = asset.Price;
                        asset.SessionLow = asset.Price;
                    }

                    continue;
                }

                // 契约 §十 v1.4：事件影响每 tick 自然消退（休市/停牌时不改价，时长照常推进）。
                DecayEventImpact(asset, !IsAssetFrozen(asset.Id));

                // ===== 价格冻结（契约 §八 v1.2）=====
                // 休市 / 熔断 ⇒ 全市场冻结；停牌 ⇒ 只冻结该标的。
                // **必须在这里 continue**：下面的随机游走、冲击回归、公允价值、
                // 成交量、会话高低与 K 线生成全都写状态；跳过它们才能做到
                // "价格与 K 线完全不变"（图表停在最后一根）。
                // 注意：爆仓强平不依赖价格**变动**（它用冻结前的价格做维持保证金判定），
                // 因此冻结不会影响"休市期间强平仍放行"这条既有行为。
                if (IsAssetFrozen(asset.Id))
                {
                    // 新游戏日的「昨收」滚动**不能**被冻结路径跳过：
                    // 日界在 00:00（夜盘只放行期货，股票/基金逐个冻结），首拍永远走
                    // 这里 continue ⇒ 旧实现里股票的 PreviousClose 永不更新，涨跌停
                    // 一直按同一天昨收计算，连续涨停时板价不再抬升（玩家报障）。
                    // 冻结期间价格不变，把四个参考价对齐到冻结价即可，不产生任何行情。
                    if (newDay)
                    {
                        asset.PreviousClose = asset.Price;
                        asset.SessionOpen = asset.Price;
                        asset.SessionHigh = asset.Price;
                        asset.SessionLow = asset.Price;
                    }

                    continue;
                }

                // 本 tick 的市场深度：城市越活跃（流动性、全民金融参与度越高），
                // 越能吸收大额订单，同样的资金对行情的推动越小。
                double depthRetailBoost = m_CitizenFlow == null
                    ? 0d
                    : Math.Min(0.60d, m_CitizenFlow.ActiveTraders / Math.Max(20000d, metrics.Population * 2d));
                asset.EffectiveDepth = Math.Max(
                    1000d,
                    asset.Depth * (0.70d + metrics.Liquidity * 1.60d + depthRetailBoost));

                // 临时冲击随时间回归（永久部分在下单时已并入公允价值）。
                if (Math.Abs(asset.ImpactOffset) > 0.000001d)
                {
                    double revert = asset.ImpactOffset * kImpactDecayPerTick;
                    asset.Price = Math.Max(0.1d, asset.Price * (1d - revert));
                    asset.ImpactOffset -= revert;
                }
                else
                {
                    asset.ImpactOffset = 0d;
                }

                // 涨跌停必须在行情引擎自身的价格演化上生效（这是涨跌停的本质），
                // 因此每一处价格改动之后都要把现价夹回 [跌停, 涨停]。
                asset.ClampPriceToLimit(m_DefaultPriceLimit);

                if (newDay)
                {
                    asset.PreviousClose = asset.Price;
                    asset.SessionOpen = asset.Price;
                    asset.SessionHigh = asset.Price;
                    asset.SessionLow = asset.Price;
                    asset.OpenInterest = Math.Max(100d, asset.OpenInterest * (0.94d + StableUnit(asset.Id, m_DayIndex, 41) * 0.12d));
                }

                // ===== 标的 × 因子绑定（契约 §十一 v1.5）=====
                // 过去这里是**未归一化的加权和**：某标的的主因子（如 FarmingIndustry / OilIndustry）
                // 在城里没有对应产业时读数为 0，主因子贡献直接**消失**，该标的只剩
                // Trade / HouseholdWealth / PopulationGrowth 这些**公共**次因子 ⇒
                // 所有标的同涨同跌（玩家反馈的"区分度不足"）。
                // 现在：① 按**可用因子**归一化权重；② 主因子不可用时降级为"特异化"（少跟大盘走）。
                bool degraded;
                double fundamentalImpact = ScoreForAsset(asset, factors, metrics, out degraded);

                // Contract 12 v2.17 fix: a zero/invalid volatility silently froze the asset --
                // noise, fundamental and momentum all multiplied by 0, so the price never moved
                // and the diagnostics reported average fundamental=0.0000 forever.
                if (!(asset.Volatility > 0.0001d))
                {
                    asset.Volatility = 0.04d;
                    if (!s_VolatilityRepairedLogged)
                    {
                        s_VolatilityRepairedLogged = true;
                        ModDiagnostics.Info("Volatility repaired: asset=" + (asset.Id ?? string.Empty) + " was <= 0, reset to 0.04");
                    }
                }

                double meanReversion = 0d;
                if (asset.Price > 0.0001d)
                {
                    meanReversion = (asset.FairValue / asset.Price - 1d) * 0.018d;
                }

                // 大盘情绪与噪声按**该标的的因子可用性**缩放：
                // 主因子可用 ⇒ 全额跟随（moodScale = 1，与原行为一致）；
                // 主因子缺数据（degraded）⇒ 降到 0.35，让该标的**特异化**而不是跟着大盘暴走；
                // 因子全缺时 fundamentalImpact 为 0 ⇒ 只剩极低波动，价格被锚在 FairValue 附近。
                double moodScale = degraded ? DegradedMoodScale : 1d;
                double noise = (StableUnit(asset.Id, metrics.TickIndex, 73) - 0.5d)
                    * 2d
                    * asset.Volatility
                    * 0.085d
                    * moodScale;
                double seasonal = factors[MarketFactor.Seasonality] * asset.Volatility * 0.0015d;
                double fundamental = fundamentalImpact * asset.Volatility * 0.14d;
                double totalReturn = cityMood * moodScale + meanReversion + noise + seasonal + fundamental;

                // ===== 股价异动：每标的价压项（AbnormalMoveRules）=====
                // 必须放在"总收益夹取"**之前**，这样它受同一条 ±4%/拍 的上限保护。
                // 无冲击时它恒等于 0d ⇒ `x + 0d` 逐位不变（断言⑩：未异动标的回归一致）。
                double abnormalPressure = AbnormalPricePressure(asset);
                if (abnormalPressure != 0d)
                {
                    totalReturn += abnormalPressure * moodScale;
                }

                // ===== 该股级跟随（契约 §十二 v2.24）=====
                // 玩家在这只标的上**实际成交**过 ⇒ 市民同向跟进，直接压在这只标的的收益上。
                // 与 cityMood 那条通道的**关键区别**：cityMood 是全场标量（会被 15+ 只标的稀释），
                // 这里是**逐标的**的 ⇒ 玩家拉升哪只，就只有哪只明显跟着走。
                // 无成交 / 已衰减 ⇒ FollowPricePressure 恰好返回 0d ⇒ `totalReturn + 0d` 逐位不变。
                // 刻意**不乘** moodScale：跟随是"市民真的在这只票上买卖"，
                // 与该标的的主因子是否缺数据无关（因子缺数据不该让市民看不见大单）。
                double followPressure = FollowPricePressure(asset);
                if (followPressure != 0d)
                {
                    totalReturn += followPressure;
                }

                double cap = asset.Kind == AssetKind.Futures ? 0.05d : 0.04d;
                totalReturn = Clamp(totalReturn, -cap, cap);

                // 行情推进诊断（契约 §十二 v1.6）：记录分项，供每日一条日志回答"谁在推价"。
                asset.LastFundamental = fundamental;

                // Contract 12 v2.18 diagnostic: why is fundamental 0 for some assets? One line per
                // of the first three assets, every 60 game days.
                // Unconditional for the first three assets of the session (no dependency on `i`).
                if (s_FundDetailPrinted < 3)
                {
                    ModDiagnostics.Info("Fund detail: id=" + (asset.Id ?? string.Empty)
                        + " vol=" + asset.Volatility.ToString("0.0000")
                        + " impact=" + fundamentalImpact.ToString("0.0000")
                        + " fundamental=" + fundamental.ToString("0.000000")
                        + " lastFundamental=" + asset.LastFundamental.ToString("0.000000"));
                    s_FundDetailPrinted += 1;
                }
                asset.LastCityMood = cityMood * moodScale;
                asset.LastNoise = noise;
                asset.LastMeanReversion = meanReversion;
                asset.LastReturn = totalReturn;

                // 契约 §十二 v2.19：非有限的收益**绝不能写进价格**。
                // 旧实现在这里直接 `Price = Math.Max(0.1, Price * (1 + totalReturn))`：
                // 只要 totalReturn 是 NaN（某个城市指标非有限 ⇒ 因子评分 NaN ⇒ Clamp 旧实现原样放行），
                // 价格立刻变 NaN，且之后**永不恢复**（探针：注入一次后喂 60 拍干净数据仍 19/19 非有限）。
                double nextPrice = asset.Price * (1d + totalReturn);
                if (!IsFinite(nextPrice) || nextPrice <= 0d)
                {
                    ModDiagnostics.Info("Non-finite return dropped: asset=" + (asset.Id ?? string.Empty)
                        + " ret=" + totalReturn.ToString("R") + " price=" + asset.Price.ToString("R"));
                    totalReturn = 0d;
                    asset.LastReturn = 0d;
                    nextPrice = asset.Price;
                }

                asset.Price = Math.Max(0.1d, nextPrice);

                // 股价异动预告：用刚更新的现价重算"还需多少百分点触发"（纯代数，写三个镜像字段）。
                RefreshAbnormalForecast(asset);

                // ===== 绝对估值上界（契约 §九 v1.3）=====
                // 任何资金流下，价格都不得超过 BasePrice × MaxValuationMultiple。
                // 这是"市值有界"的**硬保证**（单测用强资金流持续输入验证不会指数发散）。
                ClampToValuationCeiling(asset);

                // ===== 公允价值锚定（契约 §九 v1.3）=====
                // 只由**基本面**驱动（undamental 来自城市经济规模等客观因子），
                // **不再叠加 cityMood** —— 后者与市民资金流/持仓市值正相关，
                // 会让"锚"跟着价格一起漂移，均值回归从而失效（正反馈的来源之一）。
                asset.FairValue = Math.Max(0.1d, asset.FairValue * (1d + fundamental * 0.45d));

                // 锚必须落在基期价格的合理带内（防止长期单向漂移把锚带走）。
                double anchorCeiling = asset.BasePrice * MaxValuationMultiple;
                double anchorFloor = asset.BasePrice * 0.2d;
                if (asset.FairValue > anchorCeiling)
                {
                    asset.FairValue = anchorCeiling;
                }
                else if (asset.FairValue < anchorFloor)
                {
                    asset.FairValue = anchorFloor;
                }
                // 自然演化同样受涨跌停约束。
                asset.ClampPriceToLimit(m_DefaultPriceLimit);

                double baseVolume = asset.Kind == AssetKind.Futures ? 8200d : 145000d;
                double retailBoost = m_CitizenFlow == null
                    ? 0d
                    : Math.Min(0.55d, m_CitizenFlow.ActiveTraders / Math.Max(20000d, metrics.Population * 2d));
                double liquidityBoost = 0.65d + metrics.Liquidity * 0.7d + retailBoost;
                // 风险警示的**流动性折价**：ST / *ST ⇒ 成交量系数 0.6（真实市场 ST 股换手显著低于主板）。
                // 正常标的因子恒为 1 ⇒ 逐位不变。整理期取 0.8（有成交但清淡）。
                double riskVolumeFactor = RiskWarningRules.VolumeFactor(asset.RiskState);
                // 事件存续期的**放量**（玩法建议书第一批 ①）：事件只推价不推量时，
                // 「利空放量下跌」在成交明细里看不出来 → 玩家没法用成交量分辨真恐慌与虚跌。
                // 系数按已计入价格的 EventImpact 算，且随它每 tick 消退自然回归 1；
                // 没有事件时恰好 1 ⇒ 逐位不变（不扰动任何既有基线）。
                double eventVolumeFactor = MarketEventRules.EventVolumeFactor(asset.EventImpact);
                asset.Volume = Math.Max(1d, baseVolume * liquidityBoost
                    * (0.45d + Math.Abs(totalReturn) * 85d + StableUnit(asset.Id, metrics.TickIndex, 97) * 0.3d)
                    * riskVolumeFactor
                    * eventVolumeFactor);

                UpdateSessionRange(asset);
                UpdateCandle(asset);

                if (asset.Kind == AssetKind.Futures && metrics.DayIndex >= asset.ExpiryDay)
                {
                    // 换月（roll）= **合约替换**，不是行情涨跌：在价格被改写**之前**把旧价格交给
                    // 期货指数，让它按除数修正法把这次人工价差吸收掉 —— 否则换月当日指数会凭空
                    // 跳几十个百分点（实测 300 → 120 的价格阶跃会让点位直接 −60%）✗。
                    m_FuturesIndex.NoteContractRoll(asset.Id, asset.Price);
                    asset.ExpiryDay = metrics.DayIndex + 30 + (i % 3) * 15;
                    asset.Price = asset.FairValue * (0.98d + StableUnit(asset.Id, metrics.DayIndex, 131) * 0.04d);
                    asset.ClampPriceToLimit(m_DefaultPriceLimit);
                    m_StatusMessage = asset.Symbol + " futures rolled to a new contract";
                }
            }

            if (newDay)
            {
                m_StatusMessage = "A new trading day opened";
            }
            else if (string.IsNullOrEmpty(m_StatusMessage))
            {
                m_StatusMessage = "Live market tick";
            }

            ComputeMarketIndex(newDay);
            // 期货指数：用**本拍已更新**的期货价格推进一拍。
            // newDay ⇒ 先把上一交易日收盘记成昨收 / 日收盘点，再用新价格落点位（与股票指数同一时序）。
            m_FuturesIndex.Tick(m_Assets, newDay);
            DistributeCitizenHoldings();
            DistributeCitizenTierWeights(metrics);

            // 机构桶现金 = Σ 各家现金（镜像同步，必须在本拍守恒核对之前）。
            SyncInstitutionCashPool();

            // 市民资金池守恒核对（断言③）：必须在本拍所有现金变动之后。
            VerifyCitizenCashConservation();

            // 契约 §十二 v2.20：跟随流在本拍**已参与过 cityMood** 之后才衰减，
            // 因此玩家一成交，下一拍就能拿到满强度的跟随（不用等两拍）。
            DecayFollowersFlow();

            m_PreviousMetrics = metrics.Clone();
            m_HasImportedState = false;
            return m_StatusMessage;
        }

        // ===== 市场冲击参数 =====
        /// <summary>名义金额恰好等于市场深度时推动的价格幅度（1.2%）。</summary>
        private const double kImpactPerDepth = 0.012d;
        /// <summary>单笔订单能造成的最大价格冲击，避免极端订单把价格打到离谱。</summary>
        private const double kMaxOrderImpact = 0.10d;
        /// <summary>冲击中永久并入公允价值的部分，其余为会随时间回归的临时冲击。</summary>
        private const double kPermanentImpactShare = 0.35d;
        /// <summary>每个 tick 回归掉的临时冲击比例（约 6 个 tick 回归一半）。</summary>
        private const double kImpactDecayPerTick = 0.12d;

        /// <summary>
        /// 施加市场冲击：大额买入推高价格，大额卖出（含开空）压低价格。
        ///
        /// 采用**平方根冲击律**（冲击 ∝ √(名义金额 / 市场深度)），与真实市场的经验
        /// 规律一致，也避免超大订单把价格直接打穿。其中 35% 永久进入公允价值，
        /// 形成持续的方向性影响；65% 作为临时冲击，会在后续 tick 逐步回归。
        ///
        /// 必须在成交之前调用，这样成交价（BestAsk / BestBid）本身就包含滑点，
        /// 大单会以更差的价格成交。
        /// </summary>
        public void ApplyOrderImpact(MarketAsset asset, double signedNotional)
        {
            // 契约 §二十四 v3.5：**已退市**标的的价格不得被任何资金流改写。
            // 这是所有价改路径（下单 / 平仓 / 交割 / 违约拍卖）的唯一收口 —— 在收口上拦一次，
            // 比在每个调用方各加一条 if 更难漏。退市后股本为 0、没有撮合，冲击律对它没有意义。
            //
            // A009 审查裁决（设计取舍，非缺陷）：本收口**不拦**夜盘/熔断冻结（IsPriceFrozenNow）——
            // 日结（SettleExchangeDaily，含城市托底基金买卖 / 除权 / 并购兑付）发生在日界 00:00 的
            // 冻结窗口内，而「日结 = 清算点」的语义本就允许清算价改（与除权直接写 asset.Price
            // 同一取舍）。玩家在夜盘看到的冻结标注仅约束**盘口成交**，不约束清算路径。
            // 若后续要把日结也搬出冻结窗口，需一并改除权/并购/托底三个价改点。
            if (asset == null || asset.Delisted || Math.Abs(signedNotional) < 1d)
            {
                return;
            }

            double rate = ComputeImpactRate(asset, signedNotional);

            // 永久部分：直接改变公允价值，形成持续的方向性影响。
            asset.FairValue = Math.Max(0.1d, asset.FairValue * (1d + rate * kPermanentImpactShare));

            // 临时部分：立即反映到现价，并记录待回归量。
            double temporary = rate * (1d - kPermanentImpactShare);
            asset.Price = Math.Max(0.1d, asset.Price * (1d + temporary));
            asset.ImpactOffset += temporary;

            // 大额订单同样不能把价格打到涨跌停之外，也不能突破绝对估值上界。
            asset.ClampPriceToLimit(m_DefaultPriceLimit);
            ClampToValuationCeiling(asset);
        }

        /// <summary>
        /// 绝对估值上界（契约 §九 v1.3）：价格不得超过 BasePrice × MaxValuationMultiple。
        /// 与涨跌停是两层不同的约束：涨跌停限制**单日**幅度，本上界限制**长期**水平。
        /// </summary>
        private void ClampToValuationCeiling(MarketAsset asset)
        {
            if (asset == null || asset.BasePrice <= 0.0001d)
            {
                return;
            }

            double ceiling = asset.BasePrice * (MaxValuationMultiple > 1d ? MaxValuationMultiple : 1d);

            // 契约 §十二 v1.8：护栏只**封顶**、不**追溯压低**。
            // 旧实现 `if (Price > ceiling) Price = ceiling;` 等于每 tick 把已经超限的价格强行拉回上界
            // （隐性强制回归）✗ —— 玩家要求"保持原样"：已超限的现价不得被追溯拉低 ✓。
            // 现在用**棘轮锚**：进入超限时记住当时价位，之后任何 tick 只允许 ≤ 锚（不涨、也不降）。
            if (asset.Price <= ceiling)
            {
                asset.CeilingAnchor = 0d;
                return;
            }

            if (asset.CeilingAnchor < ceiling)
            {
                asset.CeilingAnchor = Math.Max(asset.Price, ceiling);
                asset.CeilingAnchorDay = m_DayIndex;
            }

            // 契约 §十二 v1.9/v2.3：锚**有实效** —— 每过一天，允许上限向上放松。
            double allowed = asset.CeilingAnchor;
            if (asset.CeilingAnchorDay >= 0 && m_DayIndex > asset.CeilingAnchorDay)
            {
                int elapsedDays = m_DayIndex - asset.CeilingAnchorDay;
                allowed = asset.CeilingAnchor * Math.Pow(1d + AnchorRelaxPerDay, elapsedDays);
            }

            // 契约 §十二 v2.3（**事故修复**）：放松的**硬上限**（上界 × 倍数）**绝不能低于锚本身**。
            // 事故：旧存档缺 `AnchorMaxRelaxMultiple` ⇒ 反序列化为 0 ⇒ 被夹成 1 ⇒ 硬上限 = 上界；
            // 于是"锚 30 倍、硬上限 10 倍" ⇒ allowed=10 倍 < 现价 ⇒ 直接把价格拉到上界，实测 -99.98% ✗✗
            // 现在硬的只是"锚最多能长到多少"：`max(上界 × 倍数, 锚)` ⇒ 上限 ≥ 锚（= 进入超限时的现价）
            // ⇒ **任何情况下都不会低于现价** ✓，同时**仍然封住继续上涨** ✓（上限始终有限）。
            double hardCap = ceiling * AnchorMaxRelaxMultiple;
            if (hardCap < asset.CeilingAnchor)
            {
                hardCap = asset.CeilingAnchor;
            }

            if (allowed > hardCap)
            {
                allowed = hardCap;
            }

            if (asset.Price > allowed)
            {
                asset.Price = allowed;
            }
        }

        /// <summary>锚每天向上放松的比例**默认值**（契约 §十二 v1.9）：2%/日 ≈ 35 天翻倍。</summary>
        public const double kAnchorRelaxPerDay = 0.02d;

        /// <summary>锚最大放松倍数的**默认值**。</summary>
        public const double kAnchorMaxRelaxMultiple = 4d;

        /// <summary>
        /// 实际使用的锚放松速度（契约 §十二 v2.0，可由设置项覆盖）。
        /// **0 ⇒ 完全不放松**（等于旧行为）。
        /// </summary>
        public double AnchorRelaxPerDay = kAnchorRelaxPerDay;

        /// <summary>
        /// 实际使用的锚最大放松倍数（可由设置项覆盖）。
        /// **1 ⇒ 永久封顶**（等于最严行为，价格不能超过上界）。
        /// </summary>
        public double AnchorMaxRelaxMultiple = kAnchorMaxRelaxMultiple;

        /// <summary>某标的当前**实际生效**的上限（含锚放松）；诊断用。</summary>
        public double EffectiveCeiling(MarketAsset asset)
        {
            if (asset == null || asset.BasePrice <= 0.0001d)
            {
                return 0d;
            }

            double ceiling = asset.BasePrice * (MaxValuationMultiple > 1d ? MaxValuationMultiple : 1d);
            if (asset.CeilingAnchor <= ceiling)
            {
                return ceiling;
            }

            double allowed = asset.CeilingAnchor;
            if (asset.CeilingAnchorDay >= 0 && m_DayIndex > asset.CeilingAnchorDay)
            {
                allowed = asset.CeilingAnchor
                    * Math.Pow(1d + AnchorRelaxPerDay, m_DayIndex - asset.CeilingAnchorDay);
            }

            double maxAllowed = ceiling * AnchorMaxRelaxMultiple;
            return allowed > maxAllowed ? maxAllowed : allowed;
        }


        // =====================================================================
        // 突发事件冲击（契约 §十 v1.4）
        // =====================================================================

        /// <summary>
        /// 施加一次突发事件冲击：**复用玩家下单的冲击公式**（含市值归一的深度），
        /// 因此天然按市值归一、有界，且不可能绕过总股本机制的体量约束。
        ///
        /// 与玩家下单的区别：这里改的是**临时冲击**（EventImpact，每 tick 自然消退），
        /// **不动** FairValue —— 所以事件到期后价格会回到未受冲击的轨迹。
        ///
        /// 仍然受两道既有约束：**涨跌停** 与 **绝对估值上界**。
        /// </summary>
        public void ApplyEventShock(MarketAsset asset, double equivalentNotional)
        {
            // 契约 §二十四 v3.5：已退市标的不再被任何事件改写价格（冻结在最后成交价）。
            if (asset == null || asset.Delisted || Math.Abs(equivalentNotional) < 1d)
            {
                return;
            }

            double rate = ComputeImpactRate(asset, equivalentNotional);
            if (Math.Abs(rate) < 0.0000001d)
            {
                return;
            }

            asset.Price = Math.Max(0.1d, asset.Price * (1d + rate));
            asset.EventImpact += rate;

            asset.ClampPriceToLimit(m_DefaultPriceLimit);
            ClampToValuationCeiling(asset);
        }

        /// <summary>
        /// **按声明幅度直接改价**（契约 §十 v1.11）：突发事件**不是下单**，
        /// 不应被深度归一压成 0.0x% ✗。这里直接按百分比改价，
        /// **仍然保留两道护栏**：涨跌停夹取 + 棘轮上界 ✓。
        /// `percent` 为带有方向的百分比（例如 −3 表示跌 3%）；单次幅度下限 0.1%。
        /// </summary>
        public void ApplyEventPercent(MarketAsset asset, double percent)
        {
            // 契约 §二十四 v3.5：已退市标的的价格冻结，事件幅度一律不生效。
            if (asset == null || asset.Delisted || double.IsNaN(percent) || double.IsInfinity(percent))
            {
                return;
            }

            double applied = percent;
            if (Math.Abs(applied) < 0.1d)
            {
                // 太小的幅度在界面看不出 ⇒ 至少 0.1%。
                applied = percent < 0d ? -0.1d : 0.1d;
            }

            // 上限：±30%（与 NormalizeMagnitude 的口径一致，防止调用方传离谱值）。
            if (applied > 30d)
            {
                applied = 30d;
            }

            if (applied < -30d)
            {
                applied = -30d;
            }

            double rate = applied / 100d;
            double before = asset.Price;
            asset.Price = Math.Max(0.1d, asset.Price * (1d + rate));
            double afterRaw = asset.Price;

            asset.ClampPriceToLimit(m_DefaultPriceLimit);
            double afterLimit = asset.Price;
            ClampToValuationCeiling(asset);
            double afterCeiling = asset.Price;

            asset.EventImpact += afterCeiling / (before > 0.0001d ? before : 1d) - 1d;

            // Contract 10 v1.12 diagnostic: which guard swallowed the shock (a bullish event
            // blocked by the valuation ceiling shows up as an effective 0% move).
            string blocked = "none";
            if (Math.Abs(afterLimit - afterRaw) > 1e-12d) { blocked = "dailyLimit"; }
            if (Math.Abs(afterCeiling - afterLimit) > 1e-12d)
            {
                blocked = blocked == "none" ? "valuationCeiling" : blocked + "+valuationCeiling";
            }

            // 逐标的明细改为**按拍聚合**：这里只计数，汇总行由 ApplyEventToMarket 收尾时写一次。
            s_ShockDetailCount += 1;
            if (blocked != "none")
            {
                s_ShockDetailBlocked += 1;
            }

            s_ShockDetailWantSum += Math.Abs(applied);
        }


        /// <summary>
        /// 每 tick 推进事件影响：已计入价格的冲击按比例**自然消退**（到期回到原轨迹）。
        /// <paramref name="applyPrice"/> 为 false（休市 / 熔断 / 停牌）时**只累积不价改**。
        /// </summary>
        private void DecayEventImpact(MarketAsset asset, bool applyPrice)
        {
            if (asset == null || Math.Abs(asset.EventImpact) < 0.000001d)
            {
                if (asset != null)
                {
                    asset.EventImpact = 0d;
                }

                return;
            }

            if (!applyPrice)
            {
                // 休市 / 停牌：事件的**时长照常推进**，但不改价（与价格冻结一致）。
                return;
            }

            double revert = asset.EventImpact * MarketEventRules.kEventImpactDecayPerTick;
            asset.Price = Math.Max(0.1d, asset.Price * (1d - revert));
            asset.EventImpact -= revert;
            asset.ClampPriceToLimit(m_DefaultPriceLimit);
        }

        // =====================================================================
        // 标的 × 因子绑定：可用性判定 / 归一化评分 / 降级（契约 §十一 v1.5）
        // =====================================================================

        /// <summary>
        /// 该因子当前的**数据是否可用**（城市里有对应产业/活动）。
        ///
        /// 不可用的因子在评分时**不参与**（权重按比例摊到其余可用因子），
        /// 避免"主因子读数为 0 时该标的只剩公共因子、于是跟大盘同涨同跌"。
        /// </summary>
        public static bool IsFactorAvailable(MarketFactor factor, CityMetrics metrics)
        {
            if (metrics == null)
            {
                return false;
            }

            switch (factor)
            {
                case MarketFactor.FarmingIndustry:
                    return metrics.FarmingIndustryCount > 0d;

                case MarketFactor.ForestryIndustry:
                    return metrics.ForestryIndustryCount > 0d;

                case MarketFactor.OilIndustry:
                    return metrics.OilIndustryCount > 0d;

                case MarketFactor.OreIndustry:
                    return metrics.OreIndustryCount > 0d;

                case MarketFactor.Trade:
                    // 货运口径（RawTrade 现在等于 CargoTotal；两者任一非零即视为有数据）。
                    return metrics.CargoTotal > 0d || metrics.RawTrade > 0d || metrics.Trade > 0d;

                case MarketFactor.Tourism:
                case MarketFactor.CruisePassengers:
                    return metrics.TouristCount > 0d;

                case MarketFactor.AirPassengers:
                    return metrics.AirPassengers > 0d;

                case MarketFactor.TrafficFlow:
                case MarketFactor.CarCount:
                    return metrics.CargoTruckCount > 0d;

                case MarketFactor.HealthLevel:
                case MarketFactor.DeathcareLoad:
                    return metrics.HealthLevel != 0d;

                case MarketFactor.EducationLevel:
                    return metrics.EducationCount > 0d;

                case MarketFactor.Unemployment:
                    return metrics.Population > 0d;

                case MarketFactor.CrimeRate:
                    return metrics.CrimeRate > 0d;

                case MarketFactor.HouseholdWealth:
                    return metrics.HouseholdWealth > 0d;

                case MarketFactor.CommercialIncome:
                    return metrics.CommercialTaxableIncome > 0d;

                case MarketFactor.IndustrialIncome:
                    return metrics.IndustrialTaxableIncome > 0d;

                case MarketFactor.OfficeIncome:
                    return metrics.OfficeTaxableIncome > 0d;

                case MarketFactor.PopulationGrowth:
                    return metrics.Population > 0d;

                case MarketFactor.FiscalBalance:
                    return metrics.Income > 0d || metrics.Expense != 0d || metrics.Treasury != 0L;

                default:
                    // 季节等**不需要城市数据**的因子始终可用。
                    return true;
            }
        }

        /// <summary>
        /// 某标的的**归一化基本面评分**：Σ(评分×权重) / Σ(可用因子的权重)。
        ///
        /// * 全部因子可用时，权重和为 1（既有标的的权重本来就配成 1）⇒ **与原行为等价**；
        /// * 部分不可用时，权重按比例摊到可用因子上 ⇒ **不会因为缺数据而静默失去信号**；
        /// * **主因子不可用**（degraded = true）时，该标的被认为"没有自己的行情驱动"，
        ///   调用方会用 <see cref="CommonMoodScale"/> 把它对**大盘情绪**的敏感度降下来，
        ///   从而避免所有缺数据标的整齐跟大盘同向暴走。
        /// </summary>
        public static double ScoreForAsset(
            MarketAsset asset, Dictionary<MarketFactor, double> factors, CityMetrics metrics, out bool degraded)
        {
            degraded = true;
            if (asset == null || asset.Factors == null || asset.Factors.Count == 0 || factors == null)
            {
                return 0d;
            }

            // 主因子 = 绝对值最大的那个权重（各标的的"业务驱动"）。
            MarketFactor primary = asset.Factors[0].Factor;
            double primaryWeight = 0d;
            for (int i = 0; i < asset.Factors.Count; i++)
            {
                double magnitude = Math.Abs(asset.Factors[i].Weight);
                if (magnitude > primaryWeight)
                {
                    primaryWeight = magnitude;
                    primary = asset.Factors[i].Factor;
                }
            }

            bool primaryAvailable = IsFactorAvailable(primary, metrics);
            degraded = !primaryAvailable;

            double weighted = 0d;
            double weightSum = 0d;
            for (int i = 0; i < asset.Factors.Count; i++)
            {
                FactorWeight exposure = asset.Factors[i];
                if (!IsFactorAvailable(exposure.Factor, metrics))
                {
                    continue;
                }

                double score;
                if (!factors.TryGetValue(exposure.Factor, out score))
                {
                    continue;
                }

                weighted += score * exposure.Weight;
                weightSum += Math.Abs(exposure.Weight);
            }

            if (weightSum <= 0.0000001d)
            {
                // 全部因子都缺数据 ⇒ 不产生方向性评分（调用方退回 BasePrice 锚 + 极低波动）。
                return 0d;
            }

            return weighted / weightSum;
        }

        /// <summary>
        /// 大盘情绪（cityMood）对该标的的**缩放**：主因子可用时全额跟随（1.0），
        /// 不可用时降到 <see cref="kDegradedMoodScale"/>（默认 0.35）——
        /// 让"没有自己行情驱动"的标的**特异化**，而不是跟着大盘一起暴走。
        /// </summary>
        public static double CommonMoodScale(MarketAsset asset, CityMetrics metrics)
        {
            if (asset == null || asset.Factors == null || asset.Factors.Count == 0)
            {
                return kDegradedMoodScale;
            }

            MarketFactor primary = asset.Factors[0].Factor;
            double primaryWeight = 0d;
            for (int i = 0; i < asset.Factors.Count; i++)
            {
                double magnitude = Math.Abs(asset.Factors[i].Weight);
                if (magnitude > primaryWeight)
                {
                    primaryWeight = magnitude;
                    primary = asset.Factors[i].Factor;
                }
            }

            return IsFactorAvailable(primary, metrics) ? 1d : kDegradedMoodScale;
        }

        /// <summary>
        /// **所有因子评分的声明范围**（契约 §十二 v1.6）：出口统一夹在 [-1, 1]。
        /// 单一夹取点 = 单一事实来源，任何公式改动都不会再漏出超范围评分
        /// （修复 `FiscalBalance score=1.5` 长期单向推高公允价值的问题）。
        /// </summary>
        public const double kFactorScoreRange = 1d;

        /// <summary>主因子缺数据时，大盘情绪对该标的的缩放系数（可配置）。</summary>
        public double DegradedMoodScale = kDegradedMoodScale;

        /// <summary>降级缩放系数的默认值。</summary>
        public const double kDegradedMoodScale = 0.35d;

        /// <summary>
        /// 撤销一次**未成交**订单的冲击（下单被拒时调用），保证被拒订单不影响行情。
        /// 与 ApplyOrderImpact 使用完全相同的参数，因此可以精确抵消。
        /// </summary>
        public void ReverseOrderImpact(MarketAsset asset, double signedNotional)
        {
            // 与 ApplyOrderImpact 同口径：已退市标的不接受任何价改（否则"回滚"会把冻结价改回去）。
            if (asset == null || asset.Delisted || Math.Abs(signedNotional) < 1d)
            {
                return;
            }

            double rate = ComputeImpactRate(asset, signedNotional);
            asset.FairValue = Math.Max(0.1d, asset.FairValue / (1d + rate * kPermanentImpactShare));

            double temporary = rate * (1d - kPermanentImpactShare);
            asset.Price = Math.Max(0.1d, asset.Price / (1d + temporary));
            asset.ImpactOffset -= temporary;
        }

        private double ComputeImpactRate(MarketAsset asset, double signedNotional)
        {
            double depth = asset.EffectiveDepth > 1d
                ? asset.EffectiveDepth
                : (asset.Depth > 1d ? asset.Depth : 1000d);

            // ===== 市值归一（契约 §九 v1.3，**核心修复**）=====
            // 有效深度取 max(名义深度, 市值 × 系数)：市值越大，同样一笔钱推动的**百分比**越小。
            // 过去 depth 是固定名义量 ⇒ 与市值无关 ⇒ 价格越涨越容易被推 ⇒ 正反馈泡沫。
            double cap = asset.MarketCap;
            if (cap > 1d)
            {
                double capDepth = cap * DepthFractionOfMarketCap;
                if (capDepth > depth)
                {
                    depth = capDepth;
                }
            }

            double magnitude = kImpactPerDepth * Math.Sqrt(Math.Abs(signedNotional) / depth);
            if (magnitude > kMaxOrderImpact)
            {
                magnitude = kMaxOrderImpact;
            }

            return signedNotional > 0d ? magnitude : -magnitude;
        }

        /// <summary>市民持仓向目标分布逼近的速率（每 tick）。</summary>
        private const double kCitizenHoldingAdapt = 0.18d;

        // ===== 总股本 / 市值归一（契约 §九 v1.3，**可配置**）=====

        /// <summary>
        /// 冲击深度占市值的比例：有效深度 = max(Depth, 市值 × 该系数)。
        /// **默认 0.02**（2%）。它保证"同样一笔钱，对大盘股的推动按比例更小"，
        /// 从根上堵住"价格越涨越容易被推动"的正反馈。
        /// </summary>
        public double DepthFractionOfMarketCap = kDefaultDepthFraction;

        /// <summary>总股本缺省反推 / 估值上限使用的默认比例。</summary>
        public const double kDefaultDepthFraction = 0.02d;

        /// <summary>
        /// 估值上限倍数：任何标的的**价格**不得超过 BasePrice × 该倍数。
        /// **默认 50**。这是一条**绝对上界**，保证任何资金流下市值都是有界的
        /// （单测用强资金流持续输入 N 个 tick 验证不会指数发散）。
        /// </summary>
        public double MaxValuationMultiple = kDefaultMaxValuationMultiple;

        /// <summary>估值上限倍数的默认值。</summary>
        public const double kDefaultMaxValuationMultiple = 10d;

        /// <summary>
        /// 风险警示状态的存档归一：旧档缺失 ⇒ 存档值为 0 ⇒ 正常上市。
        /// 显式把越界整数夹回合法范围，避免直接 (RiskWarningState)raw 后靠 switch 的 default 兜底
        /// （那样调试时看不出"到底是正常还是坏档"）。
        /// </summary>
        private static RiskWarningState NormalizeRiskState(int raw)
        {
            switch (raw)
            {
                case 1:
                    return RiskWarningState.St;
                case 2:
                    return RiskWarningState.StarSt;
                case 3:
                    return RiskWarningState.Delisting;
                case 4:
                    return RiskWarningState.Delisted;
                default:
                    return RiskWarningState.Normal;
            }
        }

        /// <summary>
        /// 保证总股本可用：旧存档缺失（≤0 / NaN）时，按初始深度反推出一个
        /// **与既有初始经济学完全一致**的股本（Depth / (BasePrice × 系数)），
        /// 这样老存档的价格与持仓不受影响；且永远不会出现 0 股本导致的除零。
        ///
        /// ⚠️ **不要对"已并购退市"的标的反推**（<see cref="MarketAsset.Delisted"/>）：
        /// 并购用 `Shares = 0` 表示退市，若这里也无条件反推，退市会在下一 tick 被撤销
        /// （单测断言的"被收购方无可交易股本"仅在批准那一瞬成立），并且同一标的会被
        /// 反复收购、每次都给收购方永久叠加股本。
        /// </summary>
        public static void EnsureShares(MarketAsset asset, double depthFraction)
        {
            if (asset == null || asset.Delisted)
            {
                return;
            }

            if (!double.IsNaN(asset.Shares) && asset.Shares > 0d)
            {
                return;
            }

            double fraction = depthFraction > 0.0000001d ? depthFraction : kDefaultDepthFraction;
            double reference = asset.BasePrice > 0.0001d
                ? asset.BasePrice
                : (asset.Price > 0.0001d ? asset.Price : 1d);
            double depth = asset.Depth > 1d ? asset.Depth : 1000d;
            asset.Shares = Math.Max(1d, depth / (reference * fraction));
        }

        /// <summary>
        /// 把附加模组估算的「市民持仓总市值」分布到各标的，并计算两种口径的占比。
        ///
        /// 分布权重以市场深度为主（市民更愿意交易流动性好的标的），
        /// 再按成交量放大参与度（活跃标的更受青睐）；随后以 18%/tick 的速率缓慢逼近目标，
        /// 避免占比数值每 tick 剧烈跳动。数量按现价折算。
        /// </summary>
        /// <summary>
        /// Contract 32 v1.0: split the citizen pool into retail / affluent / institution buckets.
        /// Read-only bookkeeping for display and the next freeze pass; it never touches
        /// CitizenFrozenShares. Per-capita investable money = household wealth / population.
        /// </summary>
        private void DistributeCitizenTierWeights(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            double investablePerCitizen = CitizenTiers.InvestablePerCitizen(metrics.HouseholdWealth, metrics.Population);

            bool hasListedCompany = false;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                if (!string.IsNullOrEmpty(m_Assets[i].ListedCompanyId))
                {
                    hasListedCompany = true;
                    break;
                }
            }

            double retail;
            double affluent;
            double institution;
            CitizenTiers.BucketWeights(
                investablePerCitizen,
                hasListedCompany ? 50d : 0d,
                out retail,
                out affluent,
                out institution);

            // 机构实体化：机构份额的"30% 地板"只在**资金分配**那一层生效
            // （见 ApplyCitizenCashGateWithInstitutions），
            // 这里保持既有城市口径不变（asset.CitizenInstitutionWeight 被别的断言钉着）。
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                // ===== 板块准入门槛（真实 A 股 → 游戏映射）=====
                // 散户只能买主板（±10%）与风险警示板（±5%，ST）：成长板（科创创业板）对散户
                // **关闭** ⇒ 该标的的散户目标权重恒为 0。大户（≥ 500 万）与机构可买成长板。
                // 这里只把散户那一项清零，大户/机构保持原值 —— 归一化后它们会占满该标的的
                // 市民份额（真实市场里也是机构/大户承接成长板）。
                // ⚠️ 板块判定只看 Board 枚举（BoardAccessRules），绝不拿涨跌停百分比反推。
                double assetRetail = retail;
                double assetAffluent = affluent;
                double assetInstitution = institution;
                BoardAccessRules.FilterTierWeights(
                    asset.Board,
                    ref assetRetail,
                    ref assetAffluent,
                    ref assetInstitution);
                asset.CitizenRetailWeight = assetRetail;
                asset.CitizenAffluentWeight = assetAffluent;
                asset.CitizenInstitutionWeight = assetInstitution;
            }
        }

        /// <summary>
        /// 契约 §三十四 v1.0：把一只标的的三桶权重**现场归一**成和恰为 1（逐项 clamp ≥ 0）。
        ///
        /// 为什么需要归一：权重来自上一拍的城市快照，旧存档里可能三项全 0、或者被外部
        /// 模组写入异常值；冻结分摊必须建立在"和 = 1"上，否则三桶增量之和 ≠ 持仓增量。
        /// 全 0（旧档未补齐）时退化为「全部记散户」，与旧版单一池的行为一致。
        /// </summary>
        internal static void NormalizeTierWeights(
            MarketAsset asset,
            out double retail,
            out double affluent,
            out double institution)
        {
            retail = asset == null ? 0d : asset.CitizenRetailWeight;
            affluent = asset == null ? 0d : asset.CitizenAffluentWeight;
            institution = asset == null ? 0d : asset.CitizenInstitutionWeight;

            if (double.IsNaN(retail) || double.IsInfinity(retail) || retail < 0d)
            {
                retail = 0d;
            }

            if (double.IsNaN(affluent) || double.IsInfinity(affluent) || affluent < 0d)
            {
                affluent = 0d;
            }

            if (double.IsNaN(institution) || double.IsInfinity(institution) || institution < 0d)
            {
                institution = 0d;
            }

            // ===== 板块准入门槛（唯一口径）=====
            // 成长板对散户关闭 ⇒ 无论存档里留下什么权重（旧档 / 外部写入），这里一律把散户份额
            // 压成 0。快照三桶值、冻结分摊、三桶账本都经过本方法，因此三者永远同源
            //（不会出现"快照说散户还持有成长板、实际分配已经清零"的分叉）。
            if (asset != null)
            {
                BoardAccessRules.FilterTierWeights(asset.Board, ref retail, ref affluent, ref institution);
            }

            double sum = retail + affluent + institution;
            if (sum <= 0.0000001d)
            {
                // ===== 板块准入门槛 =====
                // 成长板 + 城市里**一个合格买家都没有**（全是散户）⇒ 三桶都不得持有该标的
                //（不是"散户不买"，而是"没人能买"）。目标持仓由
                // DistributeCitizenHoldings 一并归零，这里必须返回全 0，
                // 否则旧口径的"三项全 0 ⇒ 全部记散户"会把成长板持仓又算回散户头上。
                if (asset != null && BoardAccessRules.IsGrowthBoard(asset.Board))
                {
                    retail = 0d;
                    affluent = 0d;
                    institution = 0d;
                    return;
                }

                retail = 1d;
                affluent = 0d;
                institution = 0d;
                return;
            }

            retail /= sum;
            affluent /= sum;
            institution /= sum;
        }

        /// <summary>契约 §三十四 v1.0：三桶里**最晚**的可卖日（无冻结桶时为 -1），供旧口径诊断读取。</summary>
        private static int LatestTierSettleDay(MarketAsset asset)
        {
            int latest = -1;
            if (asset == null)
            {
                return latest;
            }

            if (asset.CitizenFrozenSharesRetail > 0.0000001d && asset.CitizenFrozenSettleDayRetail > latest)
            {
                latest = asset.CitizenFrozenSettleDayRetail;
            }

            if (asset.CitizenFrozenSharesAffluent > 0.0000001d && asset.CitizenFrozenSettleDayAffluent > latest)
            {
                latest = asset.CitizenFrozenSettleDayAffluent;
            }

            if (asset.CitizenFrozenSharesInstitution > 0.0000001d
                && asset.CitizenFrozenSettleDayInstitution > latest)
            {
                latest = asset.CitizenFrozenSettleDayInstitution;
            }

            return latest;
        }

        /// <summary>
        /// 契约 §三十四 v1.0：全市场八项聚合（三桶持仓市值 + 三桶冻结市值），**市值 = 股数 × 当前价**。
        ///
        /// 只做聚合、不逐标的暴露，因此快照只增加 8 个键（不会随标的数量膨胀）。
        /// 单标的明细由 <see cref="ExchangeStore.GetCitizenTierSnapshot"/> 提供（诊断 / 单测用）。
        /// </summary>
        public void BuildCitizenTierTotals(
            out double retailHoldingsValue,
            out double affluentHoldingsValue,
            out double institutionHoldingsValue,
            out double retailFrozenValue,
            out double affluentFrozenValue,
            out double institutionFrozenValue)
        {
            retailHoldingsValue = 0d;
            affluentHoldingsValue = 0d;
            institutionHoldingsValue = 0d;
            retailFrozenValue = 0d;
            affluentFrozenValue = 0d;
            institutionFrozenValue = 0d;

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null)
                {
                    continue;
                }

                double price = asset.Price > 0d ? asset.Price : 0d;
                if (price <= 0d)
                {
                    continue;
                }

                double retailWeight;
                double affluentWeight;
                double institutionWeight;
                NormalizeTierWeights(asset, out retailWeight, out affluentWeight, out institutionWeight);

                double heldShares = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
                retailHoldingsValue += heldShares * retailWeight * price;
                affluentHoldingsValue += heldShares * affluentWeight * price;
                institutionHoldingsValue += heldShares * institutionWeight * price;

                retailFrozenValue += asset.CitizenFrozenSharesRetail * price;
                affluentFrozenValue += asset.CitizenFrozenSharesAffluent * price;
                institutionFrozenValue += asset.CitizenFrozenSharesInstitution * price;
            }

            if (retailHoldingsValue < 0d)
            {
                retailHoldingsValue = 0d;
            }

            if (affluentHoldingsValue < 0d)
            {
                affluentHoldingsValue = 0d;
            }

            if (institutionHoldingsValue < 0d)
            {
                institutionHoldingsValue = 0d;
            }

            if (retailFrozenValue < 0d)
            {
                retailFrozenValue = 0d;
            }

            if (affluentFrozenValue < 0d)
            {
                affluentFrozenValue = 0d;
            }

            if (institutionFrozenValue < 0d)
            {
                institutionFrozenValue = 0d;
            }
        }

        /// <summary>
        /// 契约 §三十三 规则①（**所有交易者 T+0**）：把全市场三桶冻结量与三个可卖日**立刻**清零/复位。
        ///
        /// 与 <see cref="DistributeCitizenHoldings"/> 里的自由市场清零块**同源**：那一块每 tick 兜底，
        /// 本方法供「玩家刚关掉交易时段限制」的**立即生效**路径调用（设置一变就清零，不必等下一个
        /// 行情 tick，也不用等界面刷新）。旧口径汇总 <see cref="MarketAsset.CitizenFrozenShares"/> /
        /// <see cref="MarketAsset.CitizenFrozenSettleDay"/> 一并复位，否则读汇总的诊断会看到清零前的残值。
        /// </summary>
        internal void ClearCitizenFreezes()
        {
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null)
                {
                    continue;
                }

                asset.CitizenFrozenSharesRetail = 0d;
                asset.CitizenFrozenSharesAffluent = 0d;
                asset.CitizenFrozenSharesInstitution = 0d;
                asset.CitizenFrozenSettleDayRetail = -1;
                asset.CitizenFrozenSettleDayAffluent = -1;
                asset.CitizenFrozenSettleDayInstitution = -1;
                asset.CitizenFrozenShares = 0d;
                asset.CitizenFrozenSettleDay = -1;
            }
        }

        private void DistributeCitizenHoldings()
        {
            // 契约 §三十三「自由市场模式」：**所有交易者 T+0** ⇒ 三桶冻结当场清零、结算日复位。
            // 必须在**正常解冻**之前：T+1 的滞后在该模式下根本不生效，而正常解冻依赖 settleDay 到点，
            // 晚一拍就会多冻结一天。并且本方法里**唯一的冻结写入口**（下面的 delta > 0 分支）
            // 在该模式下必须彻底闭嘴，否则刚清零的桶会被本拍新买的份额按 T+1/T+3 重新填满 ——
            // 那正是玩家实测的"关掉交易时段限制后冻结数字完全没变化"。
            if (FreeMarketMode)
            {
                ClearCitizenFreezes();
            }

            double totalValue = m_CitizenFlow == null ? 0d : m_CitizenFlow.CitizenHoldingsValue;
            if (totalValue < 0d)
            {
                totalValue = 0d;
            }

            // ===== 需求侧锚定（资金池扩容的必要配套）=====
            // 事故（WB T-273 复核表抓出，dsh 复核成立）：
            // 只把**现金**做大不够 —— 三桶现金涨到 40 亿，但需求上限还是 CI 给的
            // `CitizenHoldingsValue`（= 成交额 × 6，10 万人口城市只有约 1125 万）。
            // 于是市民买到 1125 万就"目标达成"停手，99.7% 的现金永久闲置 ⇒
            // 玩家看到的仍然是"资金对市场没影响"。
            //
            // 修法：资金池启用时，把需求上限抬到「流通市值 × 参与率」，但**不超过**
            // 「现金 + 已持股市值」（不凭空造需求，也不许目标超过真能买到的量）。
            // 未启用资金池时逐位不变（旧路径）。
            if (m_CashEngaged)
            {
                double participation = FreeFloatCapitalization() * CitizenCashRules.kDemandParticipationRatio;
                double affordable = CitizenCashTotal + CitizenHoldingsTotal();
                double anchored = participation < affordable ? participation : affordable;
                if (anchored > totalValue)
                {
                    totalValue = anchored;
                }
            }

            double weightSum = 0d;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                // 契约 §二十四 v3.5：已退市标的**不再分到市民持仓**。
                // 它在收购那一刻就按 ExchangeRatio 换成了收购方的股数（见
                // ExchangeStore.ApproveMerger），这里若还给它权重，下一拍就会把市民持仓
                // 重新"分配"回一家已经不存在的公司 —— 换股效果被静默撤销。
                if (m_Assets[i] == null || m_Assets[i].Delisted)
                {
                    continue;
                }

                weightSum += EligibleCitizenWeight(m_Assets[i]);
            }

            double distributed = 0d;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null)
                {
                    continue;
                }

                if (asset.Delisted)
                {
                    // 持仓值/持仓量恒为 0（股本也是 0 ⇒ 占比与换手率都不会算出 NaN/Infinity）。
                    asset.CitizenHoldingValue = 0d;
                    asset.CitizenHoldingQuantity = 0d;
                    continue;
                }

                double target = weightSum <= 0d
                    ? 0d
                    : totalValue * (EligibleCitizenWeight(asset) / weightSum);

                // ===== 该股级跟随 → 该股市民**目标持仓**（契约 §十二 v2.24）=====
                // 事故（玩家反馈）：跟随只进 cityMood ⇒ 市民的**目标持仓**完全没变，
                // 界面上的"市民持仓"逐位不动 ⇒ 玩家看不到任何"市民在跟"的证据。
                // 修法：把该股 follow 直接乘在该股的目标值上：
                //
                //     target *= 1 + kFollowTargetBoost × clamp(follow, −1, +1)
                //
                // 三个"不越界"的要点：
                //   ① **乘在归一化之后**：Σw 与其它标的的目标值**逐位不变**（不外溢，断言④）；
                //      代价是 Σtarget 可能略大于 totalValue，但那点差额会在下面被
                //      "现金闸门 + 股本上限"吃掉（市民只能花真有的钱买真有的股），不会凭空造钱；
                //   ② follow 先夹到 [−1, +1] ⇒ 目标最多 ×1.55 / ×0.45（与 herd 的 0.55 同量纲）；
                //   ③ follow == 0（默认情形）⇒ 整个 `if` 跳过 ⇒ 逐位不变（回归保护）。
                double followForTarget = FollowOf(asset);
                if (followForTarget != 0d && FollowTargetBoost > 0d)
                {
                    if (followForTarget > 1d)
                    {
                        followForTarget = 1d;
                    }
                    else if (followForTarget < -1d)
                    {
                        followForTarget = -1d;
                    }

                    target *= 1d + FollowTargetBoost * followForTarget;
                    if (target < 0d)
                    {
                        target = 0d;
                    }
                }

                // ===== 股价异动：分桶处理（玩家裁定 v2）=====
                //   · **大户桶**：严重异动的锁定期内不得减仓（只准持有或买），且要求持仓市值 ≥ 500 万；
                //   · **散户桶**：复牌抛盘期间目标权重额外乘 (1 − retailSelloff)；
                //   · **机构桶**：不受异动影响（玩家没提 ⇒ 按不受影响处理）；
                //   · **玩家**：永远不经过这里。
                // 只在大户被锁或散户抛盘未归零时才做分桶重算 ⇒ 平时零额外计算、逐位一致。
                double tierSelloff = asset.AbnormalRetailSelloff;
                bool affluentLocked = IsAffluentSellLocked(asset);
                bool institutionLocked = IsInstitutionSellLocked(asset);
                // 板块准入门槛同样按桶重算目标：成长板 ⇒ 散户目标值必须归零、份额按
                // 大户:机构比例转给合格桶（钱不凭空消失）。只要该标的成长板**且有合格买家**
                // 就进入分桶路径，保证散户那一份逐拍被卖出（允许卖、禁止买）。
                bool boardAccessSplits = BoardAccessRules.IsGrowthBoard(asset.Board)
                    && BoardAccessRules.HasEligibleCitizenHolder(
                        asset.Board, asset.CitizenAffluentWeight, asset.CitizenInstitutionWeight);
                if (affluentLocked || institutionLocked || tierSelloff > 0d || boardAccessSplits)
                {
                    double retailWeight;
                    double affluentWeight;
                    double institutionWeight;
                    NormalizeTierWeights(asset, out retailWeight, out affluentWeight, out institutionWeight);
                    if (asset.CitizenHoldingValueRetail < 0d || asset.CitizenHoldingValueAffluent < 0d
                        || asset.CitizenHoldingValueInstitution < 0d)
                    {
                        // 账本首次启用：按当前聚合 × 权重初始化，保证三桶之和 == 聚合值。
                        asset.CitizenHoldingValueRetail = asset.CitizenHoldingValue * retailWeight;
                        asset.CitizenHoldingValueAffluent = asset.CitizenHoldingValue * affluentWeight;
                        asset.CitizenHoldingValueInstitution = asset.CitizenHoldingValue * institutionWeight;
                    }

                    double targetRetail;
                    double targetAffluent;
                    double targetInstitution;
                    AbnormalMoveLockRules.SplitTargets(
                        target,
                        asset.CitizenHoldingValueRetail,
                        asset.CitizenHoldingValueAffluent,
                        asset.CitizenHoldingValueInstitution,
                        retailWeight,
                        affluentWeight,
                        institutionWeight,
                        affluentLocked,
                        institutionLocked,
                        tierSelloff,
                        out targetRetail,
                        out targetAffluent,
                        out targetInstitution);
                    // 板块准入：成长板 ⇒ 散户目标值归零（其份额转给大户/机构；无合格桶则整体归零）。
                    // 对主板/ST 是**逐位不变**的空操作。
                    BoardAccessRules.FilterTierTargets(
                        asset.Board,
                        ref targetRetail,
                        ref targetAffluent,
                        ref targetInstitution);
                    asset.CitizenHoldingValueRetail +=
                        (targetRetail - asset.CitizenHoldingValueRetail) * kCitizenHoldingAdapt;
                    asset.CitizenHoldingValueAffluent +=
                        (targetAffluent - asset.CitizenHoldingValueAffluent) * kCitizenHoldingAdapt;
                    asset.CitizenHoldingValueInstitution +=
                        (targetInstitution - asset.CitizenHoldingValueInstitution) * kCitizenHoldingAdapt;
                    // 聚合值 = 三桶之和（唯一的聚合事实来源，保持既有字段含义不变）。
                    target = asset.CitizenHoldingValueRetail
                        + asset.CitizenHoldingValueAffluent
                        + asset.CitizenHoldingValueInstitution;
                }
                else
                {
                    // 未启用分桶（绝大多数标的、绝大多数时间）：账本失效，退回纯聚合路径 ⇒ 逐位一致。
                    asset.CitizenHoldingValueRetail = -1d;
                    asset.CitizenHoldingValueAffluent = -1d;
                    asset.CitizenHoldingValueInstitution = -1d;
                }

                // ===== 总股本硬约束：市民目标持仓也必须收敛到**共享可买池** =====
                // 事故（玩家实测）：市民持仓过去是 `市值 ÷ 价格` 直算，没有任何上限 ⇒
                // "限售股 + 市民持仓 + 玩家持仓 = 总股本" 这个恒等式从来没有人保证，
                // 于是总股本变成纯显示数字、限售股形同虚设。
                //
                // 口径：市民目标股数 ≤ max(0, 总股本 − 限售股 − 玩家多头持仓)。
                // · 只夹**目标**（target），不夹当前值 ⇒ 未触发的标的逐位不变（断言⑪）；
                //   旧存档里已经被写超的标的借 EMA 逐步收敛，不产生数值跳变。
                // · 玩家那部分**必须**减：池子是共享的，市民不能把玩家已经占掉的份额再分配一遍。
                // · 不受股本约束的标的（期货 / 股本未知）直接跳过 ⇒ 旧档行为逐位不变。
                if (ShareSupplyRules.AppliesTo(asset))
                {
                    double playerHeldShares = PlayerHeldSharesProvider == null
                        ? 0d
                        : PlayerHeldSharesProvider(asset.Id);
                    double maxCitizenShares = ShareSupplyRules.MaxCitizenShares(asset, playerHeldShares);
                    double maxCitizenValue = maxCitizenShares * asset.Price;
                    if (!IsFinite(maxCitizenValue) || maxCitizenValue < 0d)
                    {
                        maxCitizenValue = 0d;
                    }

                    if (target > maxCitizenValue)
                    {
                        target = maxCitizenValue;
                    }
                }

                // ===== 市民资金池（改造 A）：买入必须先有钱，卖出要产生现金 =====
                // 旧算式 `CitizenHoldingValue += (target - CitizenHoldingValue) * adapt` 现在是
                // **未启用资金池时的原样保留**（逐位一致，断言⑭）；启用时先把这个"期望变化量"
                // 过现金闸门：买不起就缩量，卖出则按成交额（扣手续费）给三桶现金记账。
                double citizenValueDelta = (target - asset.CitizenHoldingValue) * kCitizenHoldingAdapt;
                if (m_CashEngaged)
                {
                    if (m_Institutions.Count > 0)
                    {
                        // 机构实体化：机构那一份由**各家自己**花钱买入（逐家受板块/整手/股本/现金/锁约束），
                        // 这里返回的是"非机构部分 + 机构部分"合起来的 Δ，且已把机构账本写好。
                        citizenValueDelta = ApplyCitizenCashGateWithInstitutions(asset, target);
                    }
                    else
                    {
                        citizenValueDelta = ApplyCitizenCashGate(asset, citizenValueDelta);
                    }
                }

                asset.CitizenHoldingValue += citizenValueDelta;
                // 契约 §十二 v2.19：市民持仓聚合值**必须有限**。
                // 权重在极端输入下可能溢出（`CitizenBaseWeight` = 深度 × 成交量项），
                // `Inf/Inf` 会得到 NaN，随后 `totalValue × NaN` 把持仓值、持仓量、两个占比
                // 全部污染成 NaN 并写进快照。这里是这四个字段的唯一写入口，因此就地夹住。
                if (!IsFinite(asset.CitizenHoldingValue) || asset.CitizenHoldingValue < 0d)
                {
                    asset.CitizenHoldingValue = 0d;
                }

                distributed += asset.CitizenHoldingValue;
            }

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                asset.CitizenHoldingQuantity = asset.Price <= 0.0001d || !IsFinite(asset.CitizenHoldingValue)
                    ? 0d
                    : asset.CitizenHoldingValue / asset.Price;
                if (!IsFinite(asset.CitizenHoldingQuantity) || asset.CitizenHoldingQuantity < 0d)
                {
                    asset.CitizenHoldingQuantity = 0d;
                }

                // 契约 §三十四 v1.0：**三桶各自解冻**（散户 T+1 / 大户 T+3 / 机构 T+3）。
                // 判定收敛到纯规则 CitizenTiers.ShouldUnfreeze，逐日行为可被单测逐日钉死。
                if (CitizenTiers.ShouldUnfreeze(
                    asset.CitizenFrozenSharesRetail, asset.CitizenFrozenSettleDayRetail, m_DayIndex))
                {
                    asset.CitizenFrozenSharesRetail = 0d;
                    asset.CitizenFrozenSettleDayRetail = -1;
                }

                if (CitizenTiers.ShouldUnfreeze(
                    asset.CitizenFrozenSharesAffluent, asset.CitizenFrozenSettleDayAffluent, m_DayIndex))
                {
                    asset.CitizenFrozenSharesAffluent = 0d;
                    asset.CitizenFrozenSettleDayAffluent = -1;
                }

                if (CitizenTiers.ShouldUnfreeze(
                    asset.CitizenFrozenSharesInstitution, asset.CitizenFrozenSettleDayInstitution, m_DayIndex))
                {
                    asset.CitizenFrozenSharesInstitution = 0d;
                    asset.CitizenFrozenSettleDayInstitution = -1;
                }

                asset.CitizenHeldShares = asset.CitizenHoldingQuantity;

                double shareDelta = asset.CitizenHeldShares - asset.CitizenHeldSharesPrev;
                // 自由市场（T+0）：本拍买入的份额**当场可卖**，不产生冻结与可卖日
                // （否则上面刚清零的三个桶会被这一个分支重新填满）。
                if (shareDelta > 0.000001d && !FreeMarketMode)
                {
                    // 买入：按**已有三桶权重**分摊，可卖日 = DayIndex + SettleLagFor(tier)。
                    // 权重现场归一（旧档可能三项全 0 / 之和不为 1），保证三桶增量之和 == shareDelta。
                    double retailWeight;
                    double affluentWeight;
                    double institutionWeight;
                    NormalizeTierWeights(asset, out retailWeight, out affluentWeight, out institutionWeight);

                    double retailAdd = shareDelta * retailWeight;
                    double affluentAdd = shareDelta * affluentWeight;
                    double institutionAdd = shareDelta - retailAdd - affluentAdd;
                    if (institutionAdd < 0d)
                    {
                        institutionAdd = 0d;
                    }

                    if (retailAdd > 0d)
                    {
                        asset.CitizenFrozenSharesRetail += retailAdd;
                        asset.CitizenFrozenSettleDayRetail =
                            CitizenTiers.SettleDayFor(CitizenTier.Retail, m_DayIndex, retailAdd);
                    }

                    if (affluentAdd > 0d)
                    {
                        asset.CitizenFrozenSharesAffluent += affluentAdd;
                        asset.CitizenFrozenSettleDayAffluent =
                            CitizenTiers.SettleDayFor(CitizenTier.Affluent, m_DayIndex, affluentAdd);
                    }

                    if (institutionAdd > 0d)
                    {
                        asset.CitizenFrozenSharesInstitution += institutionAdd;
                        asset.CitizenFrozenSettleDayInstitution =
                            CitizenTiers.SettleDayFor(CitizenTier.Institution, m_DayIndex, institutionAdd);
                    }
                }
                else if (shareDelta < -0.000001d)
                {
                    // 卖出：按三桶**现有冻结量比例**先扣，逐桶 clamp ≥ 0（清空桶时结算日一起复位）。
                    double sellShares = -shareDelta;
                    double frozenTotal = asset.CitizenFrozenSharesRetail
                        + asset.CitizenFrozenSharesAffluent
                        + asset.CitizenFrozenSharesInstitution;
                    if (frozenTotal > 0d)
                    {
                        if (sellShares >= frozenTotal)
                        {
                            asset.CitizenFrozenSharesRetail = 0d;
                            asset.CitizenFrozenSharesAffluent = 0d;
                            asset.CitizenFrozenSharesInstitution = 0d;
                            asset.CitizenFrozenSettleDayRetail = -1;
                            asset.CitizenFrozenSettleDayAffluent = -1;
                            asset.CitizenFrozenSettleDayInstitution = -1;
                        }
                        else
                        {
                            double keep = (frozenTotal - sellShares) / frozenTotal;
                            asset.CitizenFrozenSharesRetail *= keep;
                            asset.CitizenFrozenSharesAffluent *= keep;
                            asset.CitizenFrozenSharesInstitution *= keep;
                        }
                    }
                }

                asset.CitizenHeldSharesPrev = asset.CitizenHeldShares;

                // 守恒：逐桶 clamp ≥ 0，且冻结总量永远不超过实际持仓。
                if (asset.CitizenFrozenSharesRetail < 0d)
                {
                    asset.CitizenFrozenSharesRetail = 0d;
                }

                if (asset.CitizenFrozenSharesAffluent < 0d)
                {
                    asset.CitizenFrozenSharesAffluent = 0d;
                }

                if (asset.CitizenFrozenSharesInstitution < 0d)
                {
                    asset.CitizenFrozenSharesInstitution = 0d;
                }

                double frozenSum = asset.CitizenFrozenSharesRetail
                    + asset.CitizenFrozenSharesAffluent
                    + asset.CitizenFrozenSharesInstitution;
                if (frozenSum > asset.CitizenHeldShares && frozenSum > 0.0000001d)
                {
                    double shrink = asset.CitizenHeldShares / frozenSum;
                    if (shrink < 0d)
                    {
                        shrink = 0d;
                    }

                    asset.CitizenFrozenSharesRetail *= shrink;
                    asset.CitizenFrozenSharesAffluent *= shrink;
                    asset.CitizenFrozenSharesInstitution *= shrink;
                    frozenSum = asset.CitizenFrozenSharesRetail
                        + asset.CitizenFrozenSharesAffluent
                        + asset.CitizenFrozenSharesInstitution;
                }

                // 旧口径汇总（只读）：三桶之和 + 三桶里最晚的可卖日。
                asset.CitizenFrozenShares = frozenSum;
                asset.CitizenFrozenSettleDay = LatestTierSettleDay(asset);

                // ===== 5% 持股锁定（"以桶代主体"）：本拍持仓定案之后推进状态机 =====
                // 位置：**股数已定**（上面 CitizenHeldShares 已写）、冻结已 clamp 完 ⇒
                // 只读持仓与权重，只写六个新字段，绝不改任何既有数值（未触发的标的逐位不变）。
                RefreshBlockHolderLocks(asset);

                // 口径一：该标的占「全部市民持仓」的百分比（所有标的合计 100%）。
                asset.CitizenSharePercent = distributed <= 0.0001d || !IsFinite(distributed)
                    ? 0d
                    : asset.CitizenHoldingValue / distributed * 100d;

                // 口径二：市民持仓占该标的「未平仓合约市值」的百分比。
                double openInterestValue = Math.Abs(asset.OpenInterest) * asset.Price * asset.Multiplier;
                asset.CitizenFloatPercent = openInterestValue <= 0.0001d || !IsFinite(openInterestValue)
                    ? 0d
                    : asset.CitizenHoldingValue / openInterestValue * 100d;
                if (!IsFinite(asset.CitizenSharePercent))
                {
                    asset.CitizenSharePercent = 0d;
                }

                if (!IsFinite(asset.CitizenFloatPercent))
                {
                    asset.CitizenFloatPercent = 0d;
                }
            }
        }

        /// <summary>
        /// **5% 持股锁定**的每拍推进（唯一写入口，见 <see cref="BlockHolderLockRules"/>）。
        ///
        /// 口径（重要，"以桶代主体"的简化）：本模组的市民持仓是**全城一个聚合股数**，
        /// 没有逐人账本 ⇒ 把三个桶（散户 / 大户 / 机构）当成三个"持有人"：
        ///   某桶股数 = 聚合股数 × 该桶归一化权重；占比 = 该桶股数 ÷ `asset.Shares`。
        ///   占比 &gt; 5% ⇒ 从**首次达成那一天**起算 10 个游戏日不得减持；期间继续增持**不重置**计时。
        ///
        /// 玩家不受影响：玩家的仓位在 `Position` / `TradingEngine` 里，永远不是这三个桶之一，
        /// 本方法也从不读玩家状态 —— 豁免是结构性的。
        ///
        /// 只写六个新增字段（三桶的 armed / lockUntilDay），不读改任何既有数值。
        /// </summary>
        private void RefreshBlockHolderLocks(MarketAsset asset)
        {
            if (asset == null)
            {
                return;
            }

            CitizenTier[] tiers = { CitizenTier.Retail, CitizenTier.Affluent, CitizenTier.Institution };
            for (int i = 0; i < tiers.Length; i++)
            {
                CitizenTier tier = tiers[i];
                double percent = BlockHolderLockRules.BucketSharePercent(asset, tier);

                bool armed;
                int lockUntilDay;
                BlockHolderLockRules.Advance(
                    BlockHolderLockRules.ArmedOf(asset, tier),
                    BlockHolderLockRules.LockUntilDayOf(asset, tier),
                    percent,
                    m_DayIndex,
                    out armed,
                    out lockUntilDay);

                BlockHolderLockRules.SetLockState(asset, tier, armed, lockUntilDay);
            }
        }

        /// <summary>
        /// 5% 持股锁定的**聚合**统计（供快照 / 诊断）。
        ///
        /// * `*LockedCount` = 该桶处于锁定期的标的数；
        /// * `*MinRemainingDays` = 该桶锁定里**剩余天数最少**的那个（无锁定 = 0）。
        ///
        /// 只做聚合（不逐标的），因此快照只增加 9 个键。
        /// </summary>
        public void BuildBlockHolderLockTotals(
            out int lockedAssetCount,
            out int retailLockedCount,
            out int affluentLockedCount,
            out int institutionLockedCount,
            out int retailMinRemainingDays,
            out int affluentMinRemainingDays,
            out int institutionMinRemainingDays)
        {
            lockedAssetCount = 0;
            retailLockedCount = 0;
            affluentLockedCount = 0;
            institutionLockedCount = 0;
            retailMinRemainingDays = 0;
            affluentMinRemainingDays = 0;
            institutionMinRemainingDays = 0;

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null || asset.Delisted)
                {
                    continue;
                }

                CitizenTier[] tiers = { CitizenTier.Retail, CitizenTier.Affluent, CitizenTier.Institution };
                bool any = false;
                for (int t = 0; t < tiers.Length; t++)
                {
                    int until = BlockHolderLockRules.LockUntilDayOf(asset, tiers[t]);
                    if (!BlockHolderLockRules.IsLocked(until, m_DayIndex))
                    {
                        continue;
                    }

                    any = true;
                    int remaining = BlockHolderLockRules.RemainingDays(until, m_DayIndex);
                    switch (tiers[t])
                    {
                        case CitizenTier.Retail:
                            retailLockedCount += 1;
                            if (retailMinRemainingDays == 0 || remaining < retailMinRemainingDays)
                            {
                                retailMinRemainingDays = remaining;
                            }

                            break;
                        case CitizenTier.Affluent:
                            affluentLockedCount += 1;
                            if (affluentMinRemainingDays == 0 || remaining < affluentMinRemainingDays)
                            {
                                affluentMinRemainingDays = remaining;
                            }

                            break;
                        default:
                            institutionLockedCount += 1;
                            if (institutionMinRemainingDays == 0 || remaining < institutionMinRemainingDays)
                            {
                                institutionMinRemainingDays = remaining;
                            }

                            break;
                    }
                }

                if (any)
                {
                    lockedAssetCount += 1;
                }
            }
        }

        /// <summary>
        /// **是否为指数成分股**（契约 §二十四 v3.2，本轮「僵尸成分股」修复的唯一判定口径）。
        ///
        /// 事故：并购批准后被收购方 `Shares = 0` 且 `Delisted = true`（0.5.4 已加），
        /// 但 <see cref="ComputeMarketIndex"/> 只看 `Kind == Stock` ⇒ 已退市标的**仍然是成分股**：
        /// 它的价格继续随机游走、继续按深度占据权重、继续出现在涨跌家数里 ✗。
        /// 界面上的表现就是"公司已经没了，指数还在被它拖着走"。
        ///
        /// 因此成分股 = **在市股票**：`Kind == Stock` ∧ `!Delisted` ∧ `Shares > 0`。
        /// `Shares > 0` 这一条既排除"并购后的空壳"（股本被置 0），也排除旧存档里
        /// 尚未由 <see cref="EnsureShares"/> 反推出股本的新标的（否则它会把 Σw 撑大、
        /// 而价格相对数恒为 1 ⇒ 指数被稀释）。`NaN > 0` 为 false，因此 NaN 股本同样被排除。
        /// </summary>
        public static bool IsIndexConstituent(MarketAsset asset)
        {
            if (asset == null || asset.Kind != AssetKind.Stock)
            {
                return false;
            }

            if (asset.Delisted)
            {
                return false;
            }

            return asset.Shares > 0d;
        }

        /// <summary>
        /// 计算大盘综合指数：**自由流通市值加权 + 除数修正法**（A 股口径）。
        ///
        ///     权重  wᵢ     = 自由流通市值ᵢ / Σ自由流通市值   （自由流通市值 = 现价 × 自由流通股本）
        ///     点位  Level(t) = Level(t-1) × Σ pᵢ(t)·Qᵢ(t-1) / Σ pᵢ(t-1)·Qᵢ(t-1)
        ///     除数  Divisor  = 基期点位 × Σ pᵢ(t)·Qᵢ(t) / Level(t)
        ///
        /// 口径要点（0.6.0 修正，**禁止**再退回 Depth）：
        /// ① 权重来源是**自由流通市值**（`Price × FreeFloatShares()`），不是市场深度 Depth。
        ///    旧口径 `Math.Max(1, Depth)` 之所以"看起来像市值加权"，只是因为 `EnsureShares`
        ///    把股本从 Depth 反推了出来（`Shares = Depth/(BasePrice × 0.02)`）——
        ///    那是我们自己造出来的巧合，不是谁真的按市值算了权重：增发 / 回购 / 并购 / 解禁
        ///    改股本时 Depth 口径**逐位不动**（实测 3 倍增发后权重 8.761905% → 8.761905%、
        ///    点位 1000 → 1000），自由流通口径才会跟着变 ✓。
        /// ② 单只上限 10%（<see cref="kMaxIndexConstituentWeight"/>）+ 迭代再分配。
        ///    ⚠️ 硬上限是**每拍连续生效**的：一只 +10% 再回到原价，点位不会逐位回到原值
        ///    （实测 1000 → 1000.035804，+0.00358%）。这是「硬上限 + 每拍再平衡」的方法论必然，
        ///    量级有界（≤0.04%/10% 往返），不是精度问题。
        /// ③ 成分 = **在市股票**（<see cref="IsIndexConstituent"/>）：期货、退市僵尸一律不计。
        /// ④ 连续性：点位只吃价格，其余（成分增删、股本变动、上限乘子重解）全部由除数吸收，
        ///    因此 新增 / 剔除 / 老档反推股本 三条路径都**不跳变**（实测 Δ = 0.000000%）。
        ///
        /// ⚠️ 两条被实测证明过的坑，**禁止**"简化"掉：
        ///  · 点位分子必须遍历**上一拍的数量表** <see cref="m_IndexPrevQuantity"/>，不能遍历本拍成分：
        ///    上一拍还在、这一拍退市/剔除的标的若从分子里消失而分母没少 ⇒ 剔除当期点位
        ///    凭空下跳（实测 −7.963639%）✗。
        ///  · 上限再分配系数**不是"≤1 的折减"**：被压到上限的成分 &lt; 1，承接超出部分的
        ///    其他成分必须 &gt; 1；若把它夹成 ≤1，Σ权重 会被压到 0.9555、上限根本夹不住 ✗。
        /// </summary>
        private void ComputeMarketIndex(bool newDay)
        {
            List<string> ids = new List<string>();
            List<double> prices = new List<double>();
            List<double> values = new List<double>();

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (!IsIndexConstituent(asset))
                {
                    continue;
                }

                double freeFloat = asset.FreeFloatShares();
                if (!(freeFloat > 0d) || !(asset.Price > 0d))
                {
                    continue;
                }

                ids.Add(asset.Id ?? string.Empty);
                prices.Add(asset.Price);
                values.Add(asset.Price * freeFloat);
            }

            // ---- ① 点位：上一拍的数量 × 本拍的价格（价格涨跌只在这里体现）----
            double numerator = 0d;
            foreach (KeyValuePair<string, double> pair in m_IndexPrevQuantity)
            {
                double price = PriceOfAssetId(pair.Key);
                if (price > 0d)
                {
                    numerator += price * pair.Value;
                }
            }

            double level;
            if (m_IndexPrevValueTotal > 0d && m_IndexValue > 0d)
            {
                // ⚠️ 必须先算比值再乘：写成 `m_IndexValue * numerator / PrevTotal` 时
                //    浮点会先乘后除、两次舍入，即使 numerator == PrevTotal 也可能给出
                //    ±2 ULP 的漂移（实测 1004.6024400891384 → …386），
                //    从而破坏"期货涨跌 ⇒ 股票指数逐位不变"这条结构性断言（断言②）。
                double ratio = numerator / m_IndexPrevValueTotal;
                level = m_IndexValue * ratio;
            }
            else
            {
                // 首拍 / 读档后首拍：没有"上一拍"可推进 ⇒ 保持当前点位（构造时 = 基期 1000）。
                level = m_IndexValue > 0d ? m_IndexValue : kIndexBaseValue;
            }

            // ---- ② 权重：自由流通市值 + 10% 上限 + 迭代再分配（唯一事实来源）----
            double[] multipliers;
            double[] weights;
            SolveIndexCapMultipliers(values, kMaxIndexConstituentWeight, out multipliers, out weights);

            // ---- ③ 本拍指数价值 → 反解除数（成分 / 股本 / 乘子的变化由除数吸收）----
            double valueTotal = 0d;
            m_IndexPrevQuantity.Clear();
            m_IndexWeights.Clear();
            m_IndexConstituentIds.Clear();
            for (int i = 0; i < ids.Count; i++)
            {
                double quantity = values[i] / prices[i] * multipliers[i];
                valueTotal += prices[i] * quantity;
                m_IndexPrevQuantity[ids[i]] = quantity;
                m_IndexWeights[ids[i]] = weights[i];
                m_IndexConstituentIds.Add(ids[i]);
            }

            if (newDay)
            {
                m_IndexPreviousClose = m_IndexValue;
                m_IndexSessionOpen = m_IndexValue;
                m_IndexSessionHigh = m_IndexValue;
                m_IndexSessionLow = m_IndexValue;
            }

            CommitIndexLevel(level, valueTotal);
        }

        /// <summary>某个标的 id 的当前价格（找不到 ⇒ 0）。只服务于点位分子（资产数 ≤ 20，线性扫描足够）。</summary>
        private double PriceOfAssetId(string assetId)
        {
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (string.Equals(asset.Id, assetId, StringComparison.Ordinal))
                {
                    return asset.Price;
                }
            }

            return 0d;
        }

        /// <summary>
        /// 新成分股加入后重算指数（<see cref="AddListedAsset"/> 的调用点保持不变）。
        ///
        /// 连续性现在**自动成立**，不需要再单独"调整基期"：新标的在上一拍的数量表
        /// <see cref="m_IndexPrevQuantity"/> 里没有条目（Q_prev = 0）⇒ 对点位分子的贡献为 0
        /// ⇒ 点位不变；它只出现在本拍的数量里 ⇒ 整块差异由除数吸收（实测 Δ = 0.000000%）。
        /// </summary>
        private void RebaseIndexForNewConstituent()
        {
            ComputeMarketIndex(false);
        }

        // ===== 已删除：AdjustIndexDivisorForRemovedConstituents / IndexConstituentSetChanged =====
        //
        // 0.6.0 起，成分增删的连续性由 ComputeMarketIndex 的第 ① 步自动保证：
        // 点位分子遍历的是**上一拍的数量表**，被剔除标的仍以它（已冻结）的现价留在分子里，
        // 而它的 Q 在本拍不再写入 ⇒ 差异整块进除数 ⇒ 剔除当期点位不跳变（实测 Δ = 0.000000%）。
        //
        // 旧实现（R_after / R_before 比值法）在"老档股本 0 → EnsureShares 反推为正"
        // 这条路径上把新标的**同时**算进了 ratioAfter 与 ratioBefore，比值相消、
        // 根本没修除数，实测跳 +1.028571% ✗ —— 这正是必须删掉它的原因。
        // 旧实现还额外维护 m_IndexConstituentIds 的"集合是否变化"判定；现在该列表只作诊断用途。

        // （IndexConstituentSetChanged / RememberIndexConstituents 已随 0.6.0 口径一并删除：
        //   成分列表 m_IndexConstituentIds 现在在 ComputeMarketIndex 第 ③ 步里一次写好，
        //   只作诊断用途，不再参与任何"集合是否变化"的判定。）

        /// <summary>
        /// 把点位 / 除数 / 上一拍价值落定，并刷新日内极值、走势历史与涨跌家数。
        ///
        /// 除数在这里**反解**：`除数 = 基期点位 × Σ(现价 × Q) / 点位`。
        /// 由于点位是"上一拍数量 × 本拍价格"推出来的，这一步等于把本拍的**非价格变化**
        /// （成分增删 / 股本变动 / 上限乘子重解）整块吸收进除数 —— 点位因此保持连续。
        /// </summary>
        private void CommitIndexLevel(double level, double valueTotal)
        {
            if (double.IsNaN(level) || double.IsInfinity(level) || level <= 0d)
            {
                level = m_IndexValue > 0d ? m_IndexValue : kIndexBaseValue;
            }

            m_IndexValue = level;
            m_IndexDivisor = valueTotal > 0d && level > 0d
                ? kIndexBaseValue * valueTotal / level
                : 1d;
            m_IndexPrevValueTotal = valueTotal;

            if (m_IndexValue > m_IndexSessionHigh)
            {
                m_IndexSessionHigh = m_IndexValue;
            }

            if (m_IndexSessionLow <= 0d || m_IndexValue < m_IndexSessionLow)
            {
                m_IndexSessionLow = m_IndexValue;
            }

            m_IndexHistory.Add(m_IndexValue);
            while (m_IndexHistory.Count > kIndexHistoryLength)
            {
                m_IndexHistory.RemoveAt(0);
            }

            int constituents = 0;
            int advancers = 0;
            int decliners = 0;
            int unchanged = 0;
            double turnover = 0d;

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                // 涨跌家数 / 换手额与成分股必须**同一口径**：已退市的僵尸标的既不计入
                // 家数，也不再往换手额里塞成交量（否则"成分数 13 家、涨跌家数加起来 14"）。
                if (!IsIndexConstituent(asset))
                {
                    continue;
                }

                constituents += 1;
                turnover += Math.Abs(asset.Volume) * asset.Price * asset.Multiplier;

                if (asset.Change > 0.0001d)
                {
                    advancers += 1;
                }
                else if (asset.Change < -0.0001d)
                {
                    decliners += 1;
                }
                else
                {
                    unchanged += 1;
                }
            }

            m_IndexConstituents = constituents;
            m_IndexAdvancers = advancers;
            m_IndexDecliners = decliners;
            m_IndexUnchanged = unchanged;
            m_IndexTurnover = turnover;
        }

        /// <summary>
        /// 权重计算的**唯一事实来源**：把各成分的自由流通市值解成
        /// 「归一权重 + 再分配调整系数」，并施加单只上限（A 股 10% 口径）。
        ///
        /// 算法（water-filling）：
        ///   · 先按自由流通市值算原始权重；
        ///   · 超过上限的成分**钉在上限**，让出的份额按其余成分的价值比例再分配；
        ///   · 再分配后若又有人越限，继续迭代（本市场 14 只时 1~2 轮即收敛；
        ///     循环上限 = 成分数，保证一定能退出）；
        ///   · 上限不可行时（成分数 × 上限 &lt; 1，例如只剩 5 只）退化为 1/n，保证 Σ = 1。
        ///
        /// 输出：
        ///   `weights[i]`     = 归一权重（Σ = 1，单只 ≤ 有效上限）；
        ///   `multipliers[i]` = 再分配调整系数（`Qᵢ = 自由流通股本ᵢ × multipliers[i]`）。
        ///
        /// ⚠️ 承接超出部分的成分 `multipliers &gt; 1`（**不是** ≤1 的折减）：
        ///    若把系数夹成 ≤1，Σ权重 会被压到 0.9555、上限也根本夹不住（第一版就踩了这个坑）。
        /// </summary>
        public static void SolveIndexCapMultipliers(
            IList<double> values,
            double cap,
            out double[] multipliers,
            out double[] weights)
        {
            int count = values == null ? 0 : values.Count;
            multipliers = new double[count];
            weights = new double[count];
            if (count == 0)
            {
                return;
            }

            double total = 0d;
            for (int i = 0; i < count; i++)
            {
                multipliers[i] = 1d;
                weights[i] = 0d;
                double value = values[i];
                if (value > 0d && !double.IsNaN(value) && !double.IsInfinity(value))
                {
                    total += value;
                }
            }

            if (total <= 0d)
            {
                return;
            }

            double effectiveCap = cap > 0d ? cap : 1d;
            double floorCap = 1d / count;
            if (effectiveCap < floorCap)
            {
                // 上限不可行（成分太少）⇒ 退化为等权：宁可放宽上限，也不能破坏 Σ = 1。
                effectiveCap = floorCap;
            }

            bool[] pinned = new bool[count];
            double budget = 1d;
            double freeTotal = total;
            for (int pass = 0; pass < count; pass++)
            {
                bool anyNew = false;
                for (int i = 0; i < count; i++)
                {
                    if (pinned[i] || freeTotal <= 0d)
                    {
                        continue;
                    }

                    if (values[i] / freeTotal * budget > effectiveCap + kIndexWeightEpsilon)
                    {
                        pinned[i] = true;
                        budget -= effectiveCap;
                        freeTotal -= values[i];
                        anyNew = true;
                    }
                }

                if (!anyNew)
                {
                    break;
                }
            }

            if (freeTotal <= 0d || budget <= 0d)
            {
                // 全部撞上限（理论上不可能，防御）：退回等权。
                double equal = 1d / count;
                for (int i = 0; i < count; i++)
                {
                    weights[i] = equal;
                    multipliers[i] = values[i] > 0d ? equal * total / values[i] : 0d;
                }

                return;
            }

            double sum = 0d;
            for (int i = 0; i < count; i++)
            {
                double weight = pinned[i] ? effectiveCap : budget * values[i] / freeTotal;
                if (!(weight > 0d) || double.IsNaN(weight) || double.IsInfinity(weight))
                {
                    weight = 0d;
                }

                weights[i] = weight;
                sum += weight;
            }

            if (sum <= 0d)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                weights[i] = weights[i] / sum;
                multipliers[i] = values[i] > 0d ? weights[i] * total / values[i] : 0d;
            }
        }

        /// <summary>
        /// 某标的**当前**的指数权重（0..1）—— 权重的唯一对外出口。
        /// 全部成分之和恒为 1，单只恒 ≤ <see cref="kMaxIndexConstituentWeight"/>；
        /// 非成分股（期货 / 退市 / 股本未知）恒为 0。
        /// </summary>
        public double IndexWeightOf(MarketAsset asset)
        {
            if (asset == null || string.IsNullOrEmpty(asset.Id))
            {
                return 0d;
            }

            double weight;
            return m_IndexWeights.TryGetValue(asset.Id, out weight) ? weight : 0d;
        }

        /// <summary>
        /// 清空「上一拍」状态（读档时用）：此后第一拍走 `m_IndexPrevValueTotal &lt;= 0` 分支，
        /// 点位保持存档值、除数按当前价值重解 ⇒ 读档瞬间**不跳变**。
        /// </summary>
        private void ResetIndexContinuity()
        {
            m_IndexPrevQuantity.Clear();
            m_IndexWeights.Clear();
            m_IndexPrevValueTotal = 0d;
        }

        /// <summary>
        /// 价格被**事件冲击**等外部路径直接改写后，立即按现价重算指数点位（契约 §十 v1.13）。
        ///
        /// 为什么需要它：指数原先只在 <see cref="ApplyCityTick"/> 里刷新，于是"事件把 6 个标的
        /// 打了 -4%"之后，快照里的**个股价格已经跌了、大盘点位却还是旧的** ⇒ 玩家看到
        /// "大盘和个股对不上" ✗。这里只重算点位/日内极值/涨跌家数，不动基期除数。
        /// </summary>
        public void RefreshMarketIndex()
        {
            ComputeMarketIndex(false);
            // 期货指数也随之外部路径刷新（事件冲击 / 成交推价都会走到这里）。
            // 它**只读期货**，所以"期货涨跌 ⇒ 股票指数逐位不变、股票涨跌 ⇒ 期货指数逐位不变"
            // 是结构性成立的（断言②/③），不是靠调用顺序保证的。
            m_FuturesIndex.Tick(m_Assets, false);
        }

        /// <summary>
        /// 构建**期货指数**快照（与 <see cref="BuildIndexView"/> 完全独立的一份状态）。
        /// 无期货成分（停牌 / 退市 / 市场上没有期货）时点位是哨兵 0，见
        /// <see cref="FuturesIndexRules.kSentinelValue"/>。
        /// </summary>
        public MarketIndexView BuildFuturesIndexView()
        {
            return m_FuturesIndex.BuildView();
        }

        /// <summary>构建大盘指数快照（每次调用返回独立副本，避免界面读到写一半的状态）。</summary>
        public MarketIndexView BuildIndexView()
        {
            MarketIndexView view = new MarketIndexView();
            view.Name = "天际线综合指数";
            view.Code = "SKY";
            view.BaseValue = kIndexBaseValue;
            view.Value = m_IndexValue;
            view.PreviousClose = m_IndexPreviousClose;
            view.Change = m_IndexValue - m_IndexPreviousClose;
            view.ChangePercent = m_IndexPreviousClose > 0.0001d
                ? view.Change / m_IndexPreviousClose * 100d
                : 0d;
            view.SessionOpen = m_IndexSessionOpen;
            view.SessionHigh = m_IndexSessionHigh;
            view.SessionLow = m_IndexSessionLow;
            view.ConstituentCount = m_IndexConstituents;
            view.Advancers = m_IndexAdvancers;
            view.Decliners = m_IndexDecliners;
            view.Unchanged = m_IndexUnchanged;
            view.Turnover = m_IndexTurnover;
            view.History = new List<double>(m_IndexHistory);
            return view;
        }

        // =====================================================================
        // 市民情绪 / 恐慌（契约 §十二 v2.19）
        // =====================================================================
        //
        // 事故原因（玩家反馈「市民不受情绪与突发事件影响」）：
        //   ① cityMood 的市民项只有 NetFlow×Participation —— CI 侧该值结构上恒偏正，
        //      且输入里**没有**事件、没有近期涨跌 ⇒ 负面事件后市民资金仍单向推高价格；
        //   ② CitizenWeight 只看深度/成交量，而成交量 ∝ |收益| ⇒ 暴跌让成交放大 ⇒
        //      目标权重**反而上升**（越跌越买）。
        // 修复：引入 per-asset 恐慌度 panic（近两根 K 线跌幅 + 未消退的事件冲击），
        // 带**死区**（正常波动不触发）⇒ 无事件时 panic 恒为 0、行为与改动前逐位一致。

        /// <summary>近端跌幅的权重（k1）。</summary>
        public const double kPanicRecentGain = 12d;

        /// <summary>未消退事件冲击的权重（k2）。</summary>
        public const double kPanicEventGain = 8d;

        /// <summary>
        /// 死区：压力低于该值 ⇒ 恐慌为 0。
        /// 0.45 × (1/k1) ⇒ 近端窗口累计跌 3.75% 才触发 ⇒ 正常噪声不触发，
        /// 这就是「无事件时 CitizenWeight 与改动前逐位一致」的保证。
        /// </summary>
        public const double kPanicDeadBand = 0.45d;

        /// <summary>压力越过死区后的斜率（≈4 ⇒ 压力 0.70 即满格恐慌）。</summary>
        public const double kPanicGain = 4d;

        /// <summary>近端收益回看的**已完成 K 线根数**（每根 3 tick ⇒ 4 根 ≈ 12 个 tick）。</summary>
        public const int kPanicRecentCandles = 4;

        /// <summary>「板块恐慌」对全市场的传染放大系数（校准：单板块 -15% 时 panicMarket &gt; 0.5）。</summary>
        public const double kPanicMarketBreadth = 1.8d;

        /// <summary>恐慌对 cityMood 市民项的扣减权重（kPanic）。</summary>
        public const double kPanicMoodWeight = 1.65d;

        /// <summary>恐慌对目标权重的削减比例（panic = 1 时目标权重 × 0.25）。</summary>
        public const double kPanicWeightCut = 0.75d;

        /// <summary>
        /// 恐慌记忆的每 tick 衰减（EMA）。为什么需要它：事件冲击按契约以
        /// 8%/tick 自然消退，而均值回归又快速把价格拉回锚 ⇒ 若恐慌只由「当前压力」决定，
        /// 它会在 4~5 个 tick 内归零，之后行情立刻恢复单边回升（玩家看到的正是这个）✗。
        /// 记忆让恐慌按 0.88/tick 缓慢退潮：覆盖整个冲击窗口，又不会永久锁死 ✓。
        /// </summary>
        public const double kPanicMemoryDecay = 0.88d;

        /// <summary>本 tick 每支标的的**有效恐慌度**（含记忆），供 <see cref="CitizenWeight"/> 使用。</summary>
        private readonly Dictionary<string, double> m_PanicEffective = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>上一 tick 的有效恐慌度（EMA 记忆本体；不存档 ⇒ 读档后约 10 tick 内自然重建）。</summary>
        private readonly Dictionary<string, double> m_PanicMemory = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>
        /// 全市场风险外溢 panic（0..<see cref="RiskWarningThresholds.SpilloverPanicMax"/>）。
        /// 只有"玩家手动强制退市且该标的市值占全市场 &gt; 5%"才会写入；
        /// ST / *ST / 摘帽 / 重组等个股级事件**一律不写**（玩家明确要求不外溢）。
        /// </summary>
        private double m_RiskMarketSpillover;

        /// <summary>当前生效的全市场风险外溢 panic（只读诊断 / 断言用）。</summary>
        public double RiskMarketSpillover
        {
            get { return m_RiskMarketSpillover; }
        }

        /// <summary>
        /// 给**单支标的**注入一次风险警示冲击（ST / *ST / 退市 / 摘帽 / 重组）。
        ///
        /// 语义：与"事件冲击"并列的一条**独立**情绪通道 ——
        ///   · 不写 EventImpact（否则价格会被一次性改掉，且 herd 会二次反推，口径混乱）；
        ///   · 每 tick 按 <see cref="kPanicMemoryDecay"/>（0.88）衰减 ⇒ 复用既有记忆机制，不另造衰减；
        ///   · 只影响该标的的市民目标权重与 herd，**不进入全市场 panic 聚合**。
        ///
        /// 参数：`panicImpulse` ∈ [0, 1]（与有效恐慌取大），`herdImpulse` ∈ [−1, 1]（叠加到 herd）。
        /// 传 0 表示该通道不动（幂等）。
        /// </summary>
        

        /// <summary>排队一笔市民现金分红（下一个日结算入账；≤0 直接忽略）。</summary>
        public void QueueCitizenDividend(double amount)
        {
            if (amount > 0d && !double.IsNaN(amount) && !double.IsInfinity(amount))
            {
                m_PendingDividendIncome += amount;
            }
        }

        /// <summary>排队一笔期权权利金（做市方收入；≤0 直接忽略）。</summary>
        /// <summary>排队一笔融资利息收入（做市方/市民侧，计入 income；≤0 直接忽略）。</summary>
        public void QueueCitizenFinanceIncome(double amount)
        {
            if (amount > 0d && !double.IsNaN(amount) && !double.IsInfinity(amount))
            {
                m_PendingDividendIncome += amount;
            }
        }

        public void QueueCitizenOptionPremium(double amount)
        {
            if (amount > 0d && !double.IsNaN(amount) && !double.IsInfinity(amount))
            {
                m_PendingOptionPremium += amount;
            }
        }

        /// <summary>排队一笔期权到期赔付（做市方支出；≤0 直接忽略）。</summary>
        public void QueueCitizenOptionPayout(double amount)
        {
            if (amount > 0d && !double.IsNaN(amount) && !double.IsInfinity(amount))
            {
                m_PendingOptionPayout += amount;
            }
        }
public void NoteRiskShock(string assetId, double panicImpulse, double herdImpulse)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return;
            }

            MarketAsset asset = FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            if (!double.IsNaN(panicImpulse) && !double.IsInfinity(panicImpulse) && panicImpulse > 0d)
            {
                double clamped = panicImpulse > 1d ? 1d : panicImpulse;
                // 取大：已经更恐慌的不被"降级式注入"抹平。
                if (clamped > asset.RiskPanicImpulse)
                {
                    asset.RiskPanicImpulse = clamped;
                }
            }

            if (!double.IsNaN(herdImpulse) && !double.IsInfinity(herdImpulse) && herdImpulse != 0d)
            {
                double clamped = herdImpulse > 1d ? 1d : (herdImpulse < -1d ? -1d : herdImpulse);
                double next = asset.RiskHerdImpulse + clamped;
                asset.RiskHerdImpulse = next > 1d ? 1d : (next < -1d ? -1d : next);
            }

            ModDiagnostics.Info(string.Format(
                "Risk shock asset={0} panic={1:0.###} herd={2:0.###} (effective panic={3:0.###} herd={4:0.###})",
                asset.Id,
                asset.RiskPanicImpulse,
                asset.RiskHerdImpulse,
                EffectivePanicOf(asset),
                HerdOf(asset)));
        }

        /// <summary>
        /// 清掉某标的的风险情绪残余（摘帽 / 重组上市用）：恐慌归零、从众冲击归零。
        /// 摘帽后再保留恐慌会让"撤销 ST 了市民还在跑"显得自相矛盾。
        /// </summary>
        public void ClearRiskShock(string assetId)
        {
            MarketAsset asset = string.IsNullOrEmpty(assetId) ? null : FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            asset.RiskPanicImpulse = 0d;
            asset.RiskHerdImpulse = 0d;
        }

        /// <summary>
        /// **异动预告（纯数据视图）**：把标的上镜像的三个字段装成
        /// <see cref="AbnormalMoveForecast"/>，供 CitizenWeight / 界面 / 断言读取。
        /// 已异动 ⇒ 两个距离都是 -2（<see cref="AbnormalMoveThresholds.ForecastAlreadyAbnormal"/>）；
        /// 窗口数据不足 ⇒ 两个距离都是 -1（<see cref="AbnormalMoveThresholds.ForecastNoData"/>）。
        /// </summary>
        public static AbnormalMoveForecast AbnormalForecastOf(MarketAsset asset)
        {
            AbnormalMoveForecast forecast = new AbnormalMoveForecast();
            if (asset == null)
            {
                return forecast;
            }

            if (asset.AbnormalMoveLevel != (int)AbnormalMoveLevel.None)
            {
                forecast.AlreadyAbnormal = true;
                forecast.TriggerKind = AbnormalMoveForecastKind.Triggered;
                forecast.PercentToUpTrigger = AbnormalMoveThresholds.ForecastAlreadyAbnormal;
                forecast.PercentToDownTrigger = AbnormalMoveThresholds.ForecastAlreadyAbnormal;
                return forecast;
            }

            forecast.PercentToUpTrigger = asset.AbnormalUpTriggerPercent;
            forecast.PercentToDownTrigger = asset.AbnormalDownTriggerPercent;
            forecast.TriggerKind = string.IsNullOrEmpty(asset.AbnormalForecastKind)
                ? AbnormalMoveForecastKind.None
                : asset.AbnormalForecastKind;
            return forecast;
        }

        /// <summary>
        /// 每拍用**实时价格**重算预告距离（纯代数，不碰序列）：
        /// `dev% = (Price ÷ 窗口起点收盘 − 1) × 100 − 指数窗口收益%`；
        /// `剩余上距 = 阈值 − dev`、`剩余下距 = 阈值 + dev`。
        /// 窗口基准由 ExchangeStore 在日结时写好（<see cref="MarketAsset.AbnormalWindowStartClose"/> 等）。
        /// </summary>
        public static void RefreshAbnormalForecast(MarketAsset asset)
        {
            if (asset == null)
            {
                return;
            }

            if (asset.AbnormalMoveLevel != (int)AbnormalMoveLevel.None)
            {
                asset.AbnormalUpTriggerPercent = AbnormalMoveThresholds.ForecastAlreadyAbnormal;
                asset.AbnormalDownTriggerPercent = AbnormalMoveThresholds.ForecastAlreadyAbnormal;
                asset.AbnormalForecastKind = AbnormalMoveForecastKind.Triggered;
                return;
            }

            double startClose = asset.AbnormalWindowStartClose;
            int window = asset.AbnormalWindowDays;
            if (!(startClose > 0.0001d) || window <= 0 || !(asset.Price > 0.0001d))
            {
                asset.AbnormalUpTriggerPercent = AbnormalMoveThresholds.ForecastNoData;
                asset.AbnormalDownTriggerPercent = AbnormalMoveThresholds.ForecastNoData;
                asset.AbnormalForecastKind = AbnormalMoveForecastKind.None;
                return;
            }

            double threshold = window >= AbnormalMoveThresholds.SevereWindowDays
                ? AbnormalMoveThresholds.SevereDeviationPercent
                : AbnormalMoveThresholds.NormalDeviationPercent;
            double deviation = (asset.Price / startClose - 1d) * 100d
                - asset.AbnormalWindowIndexReturnPercent;
            double up = threshold - deviation;
            double down = threshold + deviation;
            asset.AbnormalUpTriggerPercent = up < 0d ? 0d : up;
            asset.AbnormalDownTriggerPercent = down < 0d ? 0d : down;
            asset.AbnormalForecastKind = AbnormalMoveForecastKind.Deviation;
        }

        /// <summary>
        /// **大户桶**是否不得减仓（异动锁定，玩家裁定：只锁大户、且持仓市值 ≥ 500 万）。
        ///
        /// 判定三件套：
        ///   ① 锁定到期日有效（<see cref="MarketAsset.AbnormalLockUntilDay"/>）；
        ///   ② 该股此刻仍处于锁定期（`m_DayIndex &lt;= 到期日`）；
        ///   ③ **大户桶**持仓市值 ≥ <see cref="AbnormalMoveThresholds.AffluentLockThreshold"/>。
        /// ⚠️ 散户与机构**不受影响**（它们的目标值走自己的权重）；玩家永远不经过这里。
        /// ⚠️ "以桶代主体"：本模组没有逐人账本，这里判定的是**大户桶整体**是否达标。
        /// </summary>
        private bool IsAffluentSellLocked(MarketAsset asset)
        {
            if (!IsAbnormalLockWindowActive(asset))
            {
                return false;
            }

            return AbnormalMoveLockRules.AffluentLockApplies(AffluentHoldingValueOf(asset));
        }

        /// <summary>
        /// **机构桶**是否不得减仓：**无门槛，锁定窗口内恒锁**（玩家裁定）。
        /// 与大户的区别只在于"不看持仓规模"（大户要 ≥500 万）。
        /// </summary>
        private bool IsInstitutionSellLocked(MarketAsset asset)
        {
            return IsAbnormalLockWindowActive(asset);
        }

        /// <summary>该标的此刻是否处于「异动锁定期」（只判时间窗口，不判桶规模）。</summary>
        private bool IsAbnormalLockWindowActive(MarketAsset asset)
        {
            return asset != null && asset.AbnormalLockUntilDay >= 0 && m_DayIndex <= asset.AbnormalLockUntilDay;
        }

        /// <summary>
        /// 该股**大户桶**的持仓市值："以桶代主体"口径。
        /// 分桶账本已初始化（锁定 / 复牌抛盘期间）⇒ 直接读账本；否则退回"聚合 × 归一化权重"。
        /// </summary>
        public static double AffluentHoldingValueOf(MarketAsset asset)
        {
            return BucketHoldingValueOf(asset, 1);
        }

        /// <summary>该股**散户桶**的持仓市值（同上口径）。</summary>
        public static double RetailHoldingValueOf(MarketAsset asset)
        {
            return BucketHoldingValueOf(asset, 0);
        }

        /// <summary>该股**机构桶**的持仓市值（同上口径）。</summary>
        public static double InstitutionHoldingValueOf(MarketAsset asset)
        {
            return BucketHoldingValueOf(asset, 2);
        }

        /// <summary>
        /// 某桶的持仓市值（元）。**"某桶持有多少"的唯一口径**（第二轮审计 #17）：
        /// 分桶账本有效（&gt;= 0）⇒ 读账本；否则退回"聚合 × 归一化权重"。
        ///
        /// ⚠️ visibility = internal：`BlockHolderLockRules.BucketShares` 也走这里，
        /// 于是 **异动锁 / 500 万门槛 / 5% 举牌锁** 对"某桶持仓"只有一个答案
        /// （此前 5% 锁独立按"聚合 × 权重"算 ⇒ 同一标的两个答案）。
        /// </summary>
        internal static double BucketHoldingValueOf(MarketAsset asset, int tier)
        {
            if (asset == null)
            {
                return 0d;
            }

            double retail;
            double affluent;
            double institution;
            NormalizeTierWeights(asset, out retail, out affluent, out institution);
            double weight = tier == 0 ? retail : (tier == 1 ? affluent : institution);
            double ledger = tier == 0
                ? asset.CitizenHoldingValueRetail
                : (tier == 1 ? asset.CitizenHoldingValueAffluent : asset.CitizenHoldingValueInstitution);
            if (ledger >= 0d)
            {
                return ledger;
            }

            // 账本未初始化 ⇒ 退回"聚合持股 × 归一化权重"。
            // ⚠️ 必须用 **CitizenHeldShares × 现价**（而不是 CitizenHoldingValue）：前者是
            // 权威聚合股数（5% 举牌锁与总股本约束都用它），后者是"市值"口径，两者在
            // 旧存档 / 手工写入（单测 Pin）时可以不一致 ⇒ 用市值会让同一个桶算出两套股数。
            // 这样 `BucketShares(asset, tier) = 本方法 / 现价` 在账本未初始化时**逐位等于**
            // 旧算式 `CitizenHeldShares × 权重`（5% 锁的行为因此完全不变）。
            double held = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
            if (held > 0d && asset.Price > 0d)
            {
                return held * asset.Price * weight;
            }

            return asset.CitizenHoldingValue < 0d ? 0d : asset.CitizenHoldingValue * weight;
        }

        /// <summary>
        /// **严重异动停牌核查结束**的那一刻：散户负面情绪爆发（抛盘）。
        /// 只做两件事，都只作用于**散户桶**与该标的自己的情绪通道：
        ///   ① panic 抬升到 <see cref="AbnormalMoveThresholds.ResumePanicBurst"/>（取大，不降级已有恐慌）；
        ///   ② 散户目标权重下调（<see cref="MarketAsset.AbnormalRetailSelloff"/>），0.88/拍恢复。
        /// 上限与衰减由常量夹住 ⇒ 不会变成永久暴跌；大户/机构/玩家不受影响。
        /// </summary>
        public void NoteAbnormalResumeSelloff(string assetId)
        {
            MarketAsset asset = string.IsNullOrEmpty(assetId) ? null : FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            if (asset.AbnormalPanicImpulse < AbnormalMoveThresholds.ResumePanicBurst)
            {
                asset.AbnormalPanicImpulse = AbnormalMoveThresholds.ResumePanicBurst;
            }

            double selloff = asset.AbnormalRetailSelloff;
            if (selloff < AbnormalMoveThresholds.ResumeRetailSelloff)
            {
                selloff = AbnormalMoveThresholds.ResumeRetailSelloff;
            }

            asset.AbnormalRetailSelloff = selloff > AbnormalMoveThresholds.ResumeRetailSelloffMax
                ? AbnormalMoveThresholds.ResumeRetailSelloffMax
                : selloff;

            ModDiagnostics.Info(string.Format(
                "Abnormal resume selloff asset={0} panic={1:0.###} retailSelloff={2:0.###}",
                asset.Id, asset.AbnormalPanicImpulse, asset.AbnormalRetailSelloff));
        }

        /// <summary>
        /// 给**单支标的**注入一次「股价异动」情绪冲击（AbnormalMoveRules）。
        ///
        /// 与 <see cref="NoteRiskShock"/>（ST / 退市那条线）的关系：**并列的两条通道**，
        /// 字段、常量、消费点都各自独立，互不覆盖 —— 这是"别撞车"硬要求的实现方式：
        ///   · 字段：<see cref="MarketAsset.AbnormalPanicImpulse"/> / <see cref="MarketAsset.AbnormalHerdImpulse"/>；
        ///   · 常量：<see cref="AbnormalMoveThresholds"/>（不放进 RiskWarningThresholds）；
        ///   · 衰减：同一条 0.88/tick（在 <see cref="ComputePanicMarket"/> 里一起走，
        ///     但**聚合仍然只用 <see cref="PanicOfBase"/>** ⇒ 不外溢）；
        ///   · 消费：<see cref="EffectivePanicOf"/>（取大）/ <see cref="HerdOf"/>（叠加）/
        ///     以及新增的「每标的价压项」<see cref="AbnormalPricePressure"/>。
        ///
        /// 参数：`panicImpulse` ∈ [0,1]（取大，不会被更小的注入降级），
        /// `herdImpulse` ∈ [−1,1]（叠加后夹取，双向语义）。传 0 表示该通道不动（幂等）。
        /// </summary>
        public void NoteAbnormalShock(string assetId, double panicImpulse, double herdImpulse)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return;
            }

            MarketAsset asset = FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            if (!double.IsNaN(panicImpulse) && !double.IsInfinity(panicImpulse) && panicImpulse > 0d)
            {
                double clamped = panicImpulse > 1d ? 1d : panicImpulse;
                if (clamped > asset.AbnormalPanicImpulse)
                {
                    asset.AbnormalPanicImpulse = clamped;
                }
            }

            if (!double.IsNaN(herdImpulse) && !double.IsInfinity(herdImpulse) && herdImpulse != 0d)
            {
                double clamped = herdImpulse > 1d ? 1d : (herdImpulse < -1d ? -1d : herdImpulse);
                double next = asset.AbnormalHerdImpulse + clamped;
                asset.AbnormalHerdImpulse = next > 1d ? 1d : (next < -1d ? -1d : next);
            }

            ModDiagnostics.Info(string.Format(
                "Abnormal move shock asset={0} panic={1:0.###} herd={2:0.###} (effective panic={3:0.###} herd={4:0.###})",
                asset.Id,
                asset.AbnormalPanicImpulse,
                asset.AbnormalHerdImpulse,
                EffectivePanicOf(asset),
                HerdOf(asset)));
        }

        /// <summary>
        /// 清掉某标的的**异动**情绪残余（异动解除 / 停牌核查结束时用）。
        /// 只清异动自己的字段，不碰 ST 那条线（<see cref="ClearRiskShock"/>）。
        /// </summary>
        public void ClearAbnormalShock(string assetId)
        {
            MarketAsset asset = string.IsNullOrEmpty(assetId) ? null : FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            asset.AbnormalPanicImpulse = 0d;
            asset.AbnormalHerdImpulse = 0d;
        }

        /// <summary>
        /// **每标的价压项**（本拍要加进该标的收益里的额外推力）。
        ///
        /// 为什么需要它（关键）：本模组里 per-asset 情绪（herd / panic）只改
        /// `CitizenWeight`（市民**目标持仓占比**），**不会直接改价格** ——
        /// 因此"异动有情绪影响"如果只写那两个字段，玩家在行情上完全看不出来（字段游戏）。
        /// 这一项把情绪换算成一拍的额外收益：
        ///     pressure = PriceGain × (abnormalHerd − abnormalPanic)
        /// 向上异动（herd &gt; 0）⇒ 正压（继续推高）；向下异动（herd &lt; 0、panic &gt; 0）⇒ 负压。
        ///
        /// 三条硬约束：
        ///   ① **上限**：两个冲击都被夹在 [−1,1] / [0,1]，且总收益另有 ±4%/拍 的既有夹取；
        ///   ② **衰减**：冲击按 0.88/tick 退潮（<see cref="ComputePanicMarket"/>），
        ///      40 拍后只剩 ~0.6% ⇒ 不会永久抬升、不会单向累积；
        ///   ③ **不外溢**：该值只被**这一只标的**的收益消费，任何全市场聚合都不读它。
        /// 无冲击时恒等于 0d，加法不改任何位 ⇒ 既有标的逐位一致（断言⑩）。
        /// </summary>
        public static double AbnormalPricePressure(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double herd = asset.AbnormalHerdImpulse;
            double panic = asset.AbnormalPanicImpulse;
            if (herd == 0d && panic == 0d)
            {
                return 0d;
            }

            if (!IsFinite(herd) || !IsFinite(panic))
            {
                return 0d;
            }

            return AbnormalMoveThresholds.PriceGain * (herd - panic);
        }

        /// <summary>
        /// 写入**全市场**风险外溢 panic（只有玩家手动强退大市值标的时才调用）。
        /// 值会被夹到 <see cref="RiskWarningThresholds.SpilloverPanicMax"/>，并按 0.88/tick 衰减。
        /// 传 &lt;= 0 表示清除。
        /// </summary>
        public void NoteRiskMarketSpillover(double panic)
        {
            if (double.IsNaN(panic) || double.IsInfinity(panic) || panic <= 0d)
            {
                m_RiskMarketSpillover = 0d;
                return;
            }

            m_RiskMarketSpillover = panic > RiskWarningThresholds.SpilloverPanicMax
                ? RiskWarningThresholds.SpilloverPanicMax
                : panic;
            ModDiagnostics.Info("Market-wide risk spillover panic set to "
                + m_RiskMarketSpillover.ToString("0.####"));
        }

        /// <summary>
        /// 近端收益 = 现价 ÷ <see cref="kPanicRecentCandles"/> 根**已完成** K 线之前的收盘价 − 1
        /// （每根 K 线 3 个 tick ⇒ 4 根 ≈ 12 个 tick）。
        ///
        /// 为什么不用「最近 1 根」：事件冲击会在 8%/tick 的速度自然消退，
        /// 若只看最近 2~3 个 tick，panic 会在 4 个 tick 内归零 ⇒ 中段又变成单边回升 ✗。
        /// 回看 4 根 K 线时，只要价格**仍低于事件前水平**，近端收益就持续为负 ⇒ 恐慌有记忆。
        /// 历史不足（新标的 / 刚开局）时退回到最早一根，仍不足则返回 0（只由事件冲击驱动）。
        /// </summary>
        public static double RecentReturn(MarketAsset asset)
        {
            if (asset == null || asset.Price <= 0.0001d)
            {
                return 0d;
            }

            List<Candle> candles = asset.Candles;
            if (candles == null || candles.Count == 0)
            {
                return 0d;
            }

            int index = candles.Count - kPanicRecentCandles;
            if (index < 0)
            {
                index = 0;
            }

            Candle candle = candles[index];
            if (candle == null || candle.Close <= 0.0001d)
            {
                return 0d;
            }

            return asset.Price / candle.Close - 1d;
        }

        /// <summary>
        /// 单支标的的**瞬时恐慌度**（0..1）。纯函数：只读 Price / Candles / EventImpact，无副作用。
        ///
        /// 压力 = −(k1 × 近期收益 + k2 × 事件冲击)；压力不超过死区 ⇒ 0，
        /// 越过死区后按 kPanicGain 线性上升并夹到 1。
        ///
        /// = 基础恐慌（<see cref="PanicOfBase"/>）与**风险警示冲击**（`RiskPanicImpulse`）取大。
        /// "取大"而不是相加：相加会让 ST 叠加一次暴跌后直接顶格 1.0，恐慌就没有层次了；
        /// 取大则"风险事件给一个下限，真实暴跌仍然可以更强"。
        /// </summary>
        public static double PanicOf(MarketAsset asset)
        {
            double panic = PanicOfBase(asset);
            if (asset == null)
            {
                return panic;
            }

            double risk = asset.RiskPanicImpulse;
            if (risk > panic)
            {
                return risk > 1d ? 1d : risk;
            }

            return panic;
        }

        /// <summary>
        /// **基础**瞬时恐慌度（0..1）：只由近端跌幅与事件冲击决定，**不含风险警示冲击**。
        ///
        /// 为什么要把这一档单独拆出来（关键）：`ComputePanicMarket` 的全市场恐慌必须只用基础值，
        /// 否则"某一只票被 ST"会抬高全市场 panicMarket ⇒ 经 cityMood 传导到**所有**股票的
        /// 收益里 ⇒ 个股级事件外溢。玩家明确要求"个股事件不外溢"，因此聚合走本函数，
        /// 而每标的的（含风险冲击的）有效恐慌另走 <see cref="EffectivePanicOf"/>。
        /// </summary>
        public static double PanicOfBase(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double pressure = -(kPanicRecentGain * RecentReturn(asset) + kPanicEventGain * asset.EventImpact);
            if (pressure <= kPanicDeadBand)
            {
                return 0d;
            }

            double panic = (pressure - kPanicDeadBand) * kPanicGain;
            return panic > 1d ? 1d : panic;
        }

        /// <summary>
        /// 市民**基础**权重（契约 §十二 v2.19 之前的口径：只由深度与成交量决定）。
        /// 单独留出来给 panicMarket 聚合用，避免「恐慌 ⇒ 权重下降 ⇒ 恐慌度下降」的自反馈。
        /// </summary>
        private static double CitizenBaseWeight(MarketAsset asset)
        {
            return Math.Max(1d, asset.EffectiveDepth)
                * (0.75d + Math.Min(2.5d, asset.Volume / 400000d));
        }

        /// <summary>
        /// **有效**恐慌度 = max(瞬时恐慌, 上一 tick 有效恐慌 × <see cref="kPanicMemoryDecay"/>)。
        /// 由 <see cref="ComputePanicMarket"/> 每 tick 刷新；未刷新过的标的退回瞬时值。
        /// </summary>
        public double EffectivePanicOf(MarketAsset asset)
        {
            double panic;
            if (asset == null || string.IsNullOrEmpty(asset.Id))
            {
                panic = asset == null ? 0d : PanicOf(asset);
            }
            else if (!m_PanicEffective.TryGetValue(asset.Id, out panic))
            {
                panic = PanicOf(asset);
            }

            // 风险警示冲击：**只作用于这一只标的的市民权重**，不进全市场 panic 聚合
            //（聚合见 ComputePanicMarket，它读 PanicOfBase）。这样"ST 不外溢"是结构性保证，
            // 而不是靠调参侥幸。取大而非相加，理由见 PanicOf 注释。
            if (asset != null && asset.RiskPanicImpulse > panic)
            {
                panic = asset.RiskPanicImpulse > 1d ? 1d : asset.RiskPanicImpulse;
            }

            // 股价异动冲击（AbnormalMoveRules）：与 ST 那条线**并列**而不是相加 ——
            // 同一条"取大"语义（"风险/异动给一个下限，真实暴跌仍然可以更强"）。
            // 同样只影响该标的，不进聚合 ⇒ 不外溢。
            if (asset != null && asset.AbnormalPanicImpulse > panic)
            {
                panic = asset.AbnormalPanicImpulse > 1d ? 1d : asset.AbnormalPanicImpulse;
            }

            return panic;
        }

        /// <summary>
        /// 市民**目标权重** = 基础权重 × (1 − kPanicWeightCut × 有效恐慌)。
        ///
        /// 恐慌标的的目标占比因此下降，差额由 Σw 归一化自动分配给未受冲击的标的 ——
        /// 修正了「利空后权重反而上升（越跌越买）」✗。
        /// </summary>
        private double CitizenWeight(MarketAsset asset)
        {
            double weight = CitizenBaseWeight(asset);
            double panic = EffectivePanicOf(asset);
            double herd = HerdOf(asset);
            double trend = TrendOf(asset);
            // 风险警示的**持续**持有意愿削减（kStWeightCut / kStarStWeightCut）。
            // ⚠️ 必须在下面的"无恐慌无从众"早退**之前**乘：ST 的一次性恐慌冲击会按 0.88/tick
            // 衰减到 0，但"这只票是 ST"这件事还在 —— 若把它放进早退之后，摘帽前权重会自己恢复 ✗。
            // 正常标的因子恒为 1 ⇒ 不做乘法 ⇒ 既有口径逐位不变。
            double riskFactor = RiskWarningRules.CitizenWeightFactor(asset.RiskState);
            if (riskFactor < 1d)
            {
                weight *= riskFactor;
            }

            // 异动预告的「规避监管」系数（< 1 时生效，= 1 时乘法不改变任何位）。
            // 语义：再涨/再跌一点点就会触发异动 ⇒ 市民/机构收手（不加仓、并小幅减仓），
            // 因此净流入**明显低于**自由波动状态（断言⑳）。上限由常量夹住，
            // 保证它不会盖过 herd / panic（那是"真实情绪"，优先级更高）。
            double caution = AbnormalMoveForecastRules.CautionFactor(AbnormalForecastOf(asset));
            if (caution < 1d)
            {
                weight *= caution;
            }

            if (panic <= 0d && herd == 0d && trend == 0d)
            {
                // 契约 §十二 v2.20：无恐慌也无从众 ⇒ 与恐慌契约之前的公式**逐位一致**
                // （既有单测用 ±1e-9 钉死过这个口径，回归保护）。
                // v2.25 把趋势也纳入早退条件：没有趋势时同样不改变任何位。
                return weight;
            }

            // ① 恐慌削减。**利好消息落地后的正常回抽**会让近端收益转负 ⇒ panic > 0，
            //    若照旧全额削减权重就会「利好时反而减仓」✗。
            //    因此 herd > 0（抢买）时按 herd 线性让位：herd = 1 ⇒ 完全不削减，
            //    herd ≤ 0（无利好 / 利空）⇒ 照旧全额削减（与 panic 叠加）。
            double herdBoost = HerdWeightBoost;
            double panicCut = kPanicWeightCut * panic;
            if (herd > 0d)
            {
                panicCut *= 1d - herd;
            }

            weight *= 1d - panicCut;

            // ② 从众的双向调节：利好抢买（加权）／利空抢卖（减权）。
            //    与 ① 的削减同号叠加 ⇒ 利空时目标占比降得比「仅 panic」更多。
            if (herd != 0d)
            {
                weight *= 1d + herdBoost * herd;
            }

            // ③ 趋势（追涨杀跌）：价格自己走出来的方向。
            //    涨势 ⇒ 目标权重上调（追涨）；跌势 ⇒ 下调（杀跌）。
            //    与 ① 的 panic 削减同号叠加（跌势同时挨两刀），与 ② 的 herd 同向时继续放大。
            if (trend != 0d)
            {
                weight *= 1d + TrendWeightBoost * trend;
            }

            return weight;
        }

        /// <summary>
        /// 市民**可持有**的目标权重 = <see cref="CitizenWeight"/> × 板块准入过滤。
        ///
        /// 为什么单独一层而不是改 CitizenWeight：CitizenWeight 是"愿意买多少"（深度 / 成交量 /
        /// 恐慌 / 从众），板块准入是"**能不能**买"（真实 A 股投资者适当性）。
        /// 成长板标的：只要城市里存在合格买家（大户/机构），权重照旧（份额由三桶内部重分配）；
        /// **一个合格买家都没有**时权重直接归零 ⇒ 该标的的市民目标持仓为 0、Σw 归一化会把
        /// 这份资金分给散户买得到的标的（主板 / ST）。
        /// </summary>
        private double EligibleCitizenWeight(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            if (!BoardAccessRules.HasEligibleCitizenHolder(
                asset.Board,
                asset.CitizenAffluentWeight,
                asset.CitizenInstitutionWeight))
            {
                return 0d;
            }

            return CitizenWeight(asset);
        }

        /// <summary>
        /// 市场恐慌度（0..1）：按市民基础权重加权的平均**有效**恐慌，乘传染放大后夹取。
        /// 同时刷新每支标的的记忆（本方法每个 tick 在算 cityMood 之前调用一次）。
        /// 权重和为 0（没有标的）时返回 0。
        /// </summary>
        public double ComputePanicMarket()
        {
            double weightSum = 0d;
            double weighted = 0d;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null)
                {
                    continue;
                }

                // ⚠️ 聚合只用**基础**恐慌（不含风险警示冲击）：
                // 否则"某一只票被 ST"会抬高 panicMarket ⇒ 经 cityMood 传导到所有标的的收益，
                // 违反玩家"个股级事件不外溢"的硬要求。含风险冲击的有效恐慌另见 EffectivePanicOf
                // （它只被 CitizenWeight 消费 ⇒ 影响面严格限定在该标的的市民目标权重上）。
                double instant = PanicOfBase(asset);

                // 风险冲击的衰减（复用 panic 记忆同一条 0.88/tick）：
                // 放在每 tick 只执行一次的这里，而不是 PanicOf（那是纯函数，会被反复调用）。
                if (asset.RiskPanicImpulse > 0d)
                {
                    double decayedImpulse = asset.RiskPanicImpulse * kPanicMemoryDecay;
                    asset.RiskPanicImpulse = decayedImpulse < 0.0001d ? 0d : decayedImpulse;
                }

                if (asset.RiskHerdImpulse != 0d)
                {
                    double decayedHerd = asset.RiskHerdImpulse * kPanicMemoryDecay;
                    asset.RiskHerdImpulse = Math.Abs(decayedHerd) < 0.0001d ? 0d : decayedHerd;
                }

                // 股价异动冲击走**同一条** 0.88/tick 衰减（不另造曲线），
                // 但字段与聚合口径独立：下面聚合仍然只用 PanicOfBase ⇒ 异动不外溢。
                if (asset.AbnormalPanicImpulse > 0d)
                {
                    double decayedAbnormalPanic = asset.AbnormalPanicImpulse * kPanicMemoryDecay;
                    asset.AbnormalPanicImpulse = decayedAbnormalPanic < AbnormalMoveThresholds.ImpulseEpsilon
                        ? 0d
                        : decayedAbnormalPanic;
                }

                if (asset.AbnormalHerdImpulse != 0d)
                {
                    double decayedAbnormalHerd = asset.AbnormalHerdImpulse * kPanicMemoryDecay;
                    asset.AbnormalHerdImpulse = Math.Abs(decayedAbnormalHerd) < AbnormalMoveThresholds.ImpulseEpsilon
                        ? 0d
                        : decayedAbnormalHerd;
                }
                // 复牌抛盘（散户目标权重下调）按同一条 0.88/拍退潮：
                // 40 拍后只剩 0.6%，不会把散户永久挡在该股之外。
                if (asset.AbnormalRetailSelloff > 0d)
                {
                    double decayedSelloff = asset.AbnormalRetailSelloff * kPanicMemoryDecay;
                    asset.AbnormalRetailSelloff = decayedSelloff < AbnormalMoveThresholds.ImpulseEpsilon
                        ? 0d
                        : decayedSelloff;
                }

                double effective = instant;
                string id = asset.Id;
                if (!string.IsNullOrEmpty(id))
                {
                    double previous;
                    if (m_PanicMemory.TryGetValue(id, out previous))
                    {
                        double decayed = previous * kPanicMemoryDecay;
                        if (decayed < 0.0001d)
                        {
                            decayed = 0d;
                        }

                        if (decayed > effective)
                        {
                            effective = decayed;
                        }
                    }

                    m_PanicMemory[id] = effective;
                    m_PanicEffective[id] = effective;
                }

                double weight = CitizenBaseWeight(asset);
                if (weight <= 0d)
                {
                    continue;
                }

                weightSum += weight;
                weighted += weight * effective;
            }

            if (weightSum <= 0d)
            {
                return 0d;
            }

            // 全市场风险外溢（**只**由玩家手动强退市值占比 > 5% 的标的产生，见
            // ExchangeStore.NoteRiskMarketSpillover）。按同一 0.88/tick 衰减，
            // 硬上限 RiskWarningThresholds.SpilloverPanicMax（"轻微外溢"）。
            double spillover = m_RiskMarketSpillover;
            if (spillover > 0d)
            {
                double decayedSpillover = spillover * kPanicMemoryDecay;
                m_RiskMarketSpillover = decayedSpillover < 0.0001d ? 0d : decayedSpillover;
                spillover = m_RiskMarketSpillover;
            }

            double basePanic = weighted / weightSum * kPanicMarketBreadth + spillover;
            return basePanic > 1d ? 1d : basePanic;
        }

        // =====================================================================
        // 市民从众 / 跟随玩家 / 未满足需求（契约 §十二 v2.20）
        // =====================================================================
        //
        // 设计见 docs/CITIZEN-HERD-DESIGN.md。上面那段 panic 只作用于**利空**
        // （把「利空后越跌越买」压回去），本轮补齐三处缺口，三者都是它的镜像或延伸：
        //
        //   ① 从众 herd（**双向**）：利好抢买、利空抢卖；与 panic 同向时叠加放大，
        //      利好时不会被「利好落地后的正常回抽」误伤降权；
        //   ② 跟随玩家 followersFlow：玩家**实际成交**后市民同向跟进，
        //      强度按「玩家名义额 ÷ 该标的日均成交额」封顶到 1；
        //   ③ 未满足需求 pendingDemand：抢不到的量挂账，每 tick 继续试，**直到成交为止**
        //      （上限 5% 流通市值、超时 5 游戏日 ⇒ 不永久堆积）。
        //
        // **无事件且玩家未成交时这三项恒为 0**，因此 cityMood 与 CitizenWeight
        // 与改动前逐位一致（回归保护，见单测 ③）。

        /// <summary>从众强度系数（kHerd）：herd = clamp(kHerd × sign(ε) × |ε|^0.5, −1, +1)。</summary>
        public const double kHerd = 3.5d;

        /// <summary>从众对 cityMood 市民项的权重（kHerdMood）。</summary>
        public const double kHerdMood = 1.30d;

        /// <summary>「板块从众」对全市场的传染放大系数（与 <see cref="kPanicMarketBreadth"/> 同口径）。</summary>
        public const double kHerdMarketBreadth = 1.8d;

        /// <summary>从众对市民**目标权重**的加成（herd = 1 时目标权重 × (1 + 该值)）。</summary>
        public const double kHerdWeightBoost = 0.65d;

        // ===== 市民趋势 / 追涨杀跌（契约 §十二 v2.25）=====
        //
        // 与 herd 的分工：herd 只认**事件冲击**（EventImpact），趋势项只认**价格自己走出来的方向**
        // （近端 4 根已完成 K 线的累计收益）。两条通道同向时叠加，因此：
        //   利好事件 → 价格先动 → 趋势项接力 → 市民继续追买（追涨）；
        //   利空事件 → 价格下跌 → panic 与趋势项同时减仓（杀跌，比旧版更快、更狠）。
        // 趋势项在 ±kTrendDeadBand 以内恒为 0，保证正常噪声不触发、无趋势时逐位不变。

        /// <summary>趋势死区：近端 4 根 K 线累计涨跌绝对值不超过该值 ⇒ 不产生追涨杀跌。</summary>
        public const double kTrendDeadBand = 0.025d;

        /// <summary>趋势斜率：越过死区后每再涨/跌 1% 增加该值（约 8.75% 累计涨跌即满格）。</summary>
        public const double kTrendGain = 16d;

        /// <summary>「板块趋势」对全市场的传染放大系数（与 panic / herd 同口径）。</summary>
        public const double kTrendMarketBreadth = 1.5d;

        /// <summary>趋势对 cityMood 市民项的权重（kTrendMood）。</summary>
        public const double kTrendMoodWeight = 0.70d;

        /// <summary>趋势对市民**目标权重**的加成（trend = 1 时目标权重 × (1 + 该值)）。</summary>
        public const double kTrendWeightBoost = 0.35d;

        /// <summary>跟随强度（kFollow）：followersFlow += kFollow × sign × min(名义额 ÷ 日均成交额, 1)。</summary>
        public const double kFollow = 2.00d;

        /// <summary>跟随流的每 tick 衰减（kFollowDecay）：半衰期约 4.3 个 tick。</summary>
        public const double kFollowDecay = 0.85d;

        /// <summary>
        /// 跟随流的堆积上限（单位 = kFollow 的倍数）。
        ///
        /// 取 1.0 ⇒ 跟随项最多等于「一笔满额大单」，即 cityMood 里最多 +kFollow×0.0035 ≈ +0.7%/拍；
        /// 再大就会让玩家连点几单把市民情绪堆成单向趋势 ✗（与挂账项同理）。
        /// </summary>
        public const double kFollowCapMultiple = 1.0d;

        /// <summary>
        /// cityMood（**全市场**）里跟随项的权重（kFollowMoodWeight = **0**，v2.24 起全市场通道关闭）。
        ///
        /// ⚠️ 这是 v2.24 的根因修正点。v2.20 把 **100%** 的跟随信号灌进 cityMood，
        /// 而 cityMood 是一个**全市场标量**（见 tick 里的 `totalReturn = cityMood × moodScale + ...`）
        /// ⇒ 玩家拉升的那只股票只拿到"自己那一份"的一小部分，其余全被平摊到别的标的上。
        /// 玩家实测「市民对我拉升的股票跟随情绪不明显」+「砸盘也是同样情况」就是这条：
        /// 探针（13 拍预热 + 一笔 30% 日均额买单，A/B 对照，修正前）实测该股 5 拍额外涨幅只有
        /// **0.75%**，而同期**其它标的**也被抬了 0.31% —— 该股只比别的标的多 0.4pp，读起来就是"没跟随"。
        ///
        /// 现在跟随的**唯一**通道是**该股级**（<see cref="kFollowAsset"/> → 该股收益 + 该股目标持仓）。
        /// 这里的默认值取 **0** 而不是 0.30，理由是玩家把"不外溢"写成了硬要求（断言④）：
        /// 只要 cityMood 里残留任何一点跟随，全场每只标的的收益都会跟着变 ⇒
        /// 其它标的的价格 → 成交量 → <c>CitizenWeight</c>（baseWeight 含 Volume）→ 市民净流入，
        /// 一路传导下去，"其它标的逐位不变"就不可能成立（实测 30% 单：残留 0.30 时
        /// JELLY 的 CitizenWeight 仍会漂 +73473 ≈ 0.28%，价格 +0.0935%）。
        /// 因此把全市场通道**归零**，但保留这个可配字段：
        /// 谁以后想恢复"大单也带热大盘"，把它调回 0.30 即可，代价是放弃断言④的逐位不变。
        /// </summary>
        public const double kFollowMoodWeight = 0d;

        /// <summary>
        /// **该股级**跟随强度（kFollowAsset）：玩家成交后给**这一只标的**打一个 follow 系数，
        ///
        ///     follow(asset) += kFollowAsset × sign(方向) × min(|名义额| ÷ 该股日均成交额, 1)
        ///
        /// 与 <see cref="kFollow"/>（2.00）同量纲、同封顶口径，但**只作用于该股**：
        /// 不进 cityMood，因此不会被其余标的稀释（"不外溢"是结构性保证，不是靠调参）。
        /// 见 <see cref="FollowOf(MarketAsset)"/>。
        /// </summary>
        public const double kFollowAsset = 2.00d;

        /// <summary>
        /// 该股级 follow 的堆积上限（= <see cref="kFollowAsset"/> ⇒ 一笔满额大单即封顶，
        /// 连点也堆不上去）。与 <see cref="kFollowCapMultiple"/> 的语义一致：
        /// 单笔越大跟随越强，但封顶之后不再增（断言⑥）。
        /// </summary>
        public const double kFollowAssetCap = 2.00d;

        /// <summary>
        /// 该股级 follow 对**该股每拍收益**的系数：每拍贡献 `+ follow × 该值`。
        ///
        /// 标定（对着断言①②③"≥1.5%"这条线反解，5 拍累计因子 = 1+0.85+0.7225+0.614+0.522 = 3.7085，
        /// <see cref="kFollowDecay"/> = 0.85）：
        ///   30% 日均额 ⇒ follow = 0.6 ⇒ +0.54%/拍 ⇒ 实测 5 拍 **+1.71%**（拉升）/ **−1.69%**（砸盘）
        ///   60% 日均额 ⇒ follow = 1.2 ⇒ +1.08%/拍 ⇒ 实测 +3.45%
        ///   100% 日均额 ⇒ follow = 2.0 ⇒ 撞单拍上限 1.6%/拍 ⇒ 实测 +5.81%
        /// 取 0.0090 而不是刚好够 1.5% 的 0.0078：留 ~14% 余量给不同标的的
        /// 噪声 / 均值回归拖累（实测已经证实拉升与砸盘两边的拖累并不对称）。
        /// </summary>
        public const double kFollowPricePerTick = 0.0090d;

        /// <summary>
        /// 该股级 follow 单拍价格贡献的**硬上限**（1.6%/拍 = kFollowAssetCap × kFollowPricePerTick）。
        ///
        /// 为什么要一道显式闸门：单拍总收益在下面还有 ±4% 的硬夹取（期货 ±5%），
        /// 跟随项若不加自己的上限，极端场景（连点 + 大跌 + 事件）会把 4% 预算吃掉，
        /// 让"噪声 / 均值回归 / 基本面"全部失效 ⇒ 价格变成跟随项的独角戏 ✗。
        /// 1.6% 只占 4% 预算的 40%，留足余量。
        /// </summary>
        public const double kFollowPriceMaxPerTick = 0.0160d;

        /// <summary>
        /// 该股级 follow 对**该股市民目标持仓**的放大系数（follow = ±1 时目标 ×(1 ± 该值)）。
        ///
        /// follow 进这里之前先夹到 [−1, +1]，因此目标持仓最多 ×1.55 / ×0.45
        /// （与 <see cref="kHerdWeightBoost"/> 的 0.55 同量纲），不会把市民仓位一次性推到离谱。
        /// 作用点见 <c>DistributeCitizenHoldings</c>：在 **Σw 归一化之后**乘，只动这一只，
        /// 其它标的的目标值逐位不变（"不外溢"的结构性保证，断言④）。
        /// </summary>
        public const double kFollowTargetBoost = 0.55d;

        /// <summary>未满足需求的**上限**：该标的流通市值的比例（kPendingCapShare = 5%）。</summary>
        public const double kPendingCapShare = 0.05d;

        /// <summary>未满足需求的**超时**（kPendingMaxDays = 5 游戏日），到点强制清理。</summary>
        public const int kPendingMaxDays = 5;

        /// <summary>
        /// 每 tick 市民「抢单」的新增意图（占该标的日均成交额的比例）。
        ///
        /// 与 <see cref="kPendingFillShare"/>（0.55）几乎持平：正常盘口下本拍就能成交掉绝大部分意图，
        /// 只有**成交量真的不足**（盘口被压小、停牌、涨跌停封死）时差额才会累积成挂账。
        /// 若把它调到远大于成交能力，任何事件都会把挂账瞬间顶到上限并长期维持单向压力
        /// （实测会把「价格不得被顶在上界」那条回归用例拉红 —— 见 CITIZEN-HERD-DESIGN 数值标定）。
        /// </summary>
        public const double kPendingIntentShare = 0.60d;

        /// <summary>每 tick 能从挂账里**成交掉**的份额（占该标的日均成交额的比例）。</summary>
        public const double kPendingFillShare = 0.55d;

        /// <summary>
        /// 挂账残量折算出的市民流的**硬上限**（|pendingFlow| ≤ 该值）。
        ///
        /// 为什么必须有它：挂账的绝对值被 5% 流通市值封住，但不同标的的「日均成交额」差两个数量级，
        /// 折算成流以后仍可能顶满；而挂账会持续多拍 ⇒ 没有这道闸就是**持续单向压力** ✗。
        /// 有了它，挂账项对 cityMood 的贡献恒定 ≤ kPendingMoodWeight × 该值 = 0.07。
        /// </summary>
        public const double kPendingFlowMax = 0.35d;

        /// <summary>
        /// 挂账残量对 cityMood 市民项的权重（抢不到就持续施压，直到成交为止）。
        /// 刻意**远小于** <see cref="kHerdMood"/>：挂账是「从众的尾巴」，不应该比从众本身更响；
        /// 而且挂账会顶到 5% 流通市值上限并维持多拍，权重给大了就变成持续单向压力 ✗。
        /// </summary>
        public const double kPendingMoodWeight = 0.20d;

        /// <summary>从众对 cityMood 的**生效**权重（默认 <see cref="kHerdMood"/>；0 ⇒ 完全关闭从众）。</summary>
        public double HerdMoodWeight = kHerdMood;

        /// <summary>从众对目标权重的**生效**加成（默认 <see cref="kHerdWeightBoost"/>；0 ⇒ 关闭）。</summary>
        public double HerdWeightBoost = kHerdWeightBoost;

        /// <summary>趋势对 cityMood 的**生效**权重（默认 <see cref="kTrendMoodWeight"/>；0 ⇒ 关闭全市场趋势通道）。</summary>
        public double TrendMoodWeight = kTrendMoodWeight;

        /// <summary>
        /// 趋势进入「抢单 / 挂账」方向强度时的**生效**权重（默认 1；0 ⇒ 挂账只看 herd）。
        /// 与 <see cref="TrendWeightBoost"/> 分开，便于单测做通道隔离。
        /// </summary>
        public double TrendSentimentWeight = 1d;

        /// <summary>趋势对目标权重的**生效**加成（默认 <see cref="kTrendWeightBoost"/>；0 ⇒ 关闭追涨杀跌的持仓通道）。</summary>
        public double TrendWeightBoost = kTrendWeightBoost;

        /// <summary>
        /// cityMood 里跟随项的**生效**权重（默认 <see cref="kFollowMoodWeight"/> = 0 ⇒ 全市场通道关闭）。
        /// 调回 0.30 可恢复"大单也带热大盘"的余味，但会让其它标的的价格/成交量/
        /// <c>CitizenWeight</c>/净流入不再逐位不变（放弃断言④）。
        /// 该股级通道（<see cref="kFollowAsset"/>）与它无关，恒常生效。
        /// </summary>
        public double FollowMoodWeight = kFollowMoodWeight;

        /// <summary>该股级 follow 对**该股收益**的**生效**系数（默认 <see cref="kFollowPricePerTick"/>；0 ⇒ 关闭价格通道）。</summary>
        public double FollowPriceWeight = kFollowPricePerTick;

        /// <summary>该股级 follow 对**该股目标持仓**的**生效**系数（默认 <see cref="kFollowTargetBoost"/>；0 ⇒ 关闭持仓通道）。</summary>
        public double FollowTargetBoost = kFollowTargetBoost;

        /// <summary>每 tick 新增抢单意图的**生效**比例（默认 <see cref="kPendingIntentShare"/>）。</summary>
        public double PendingIntentShare = kPendingIntentShare;

        /// <summary>
        /// 每 tick 能成交掉的挂账比例（默认 <see cref="kPendingFillShare"/>）。
        /// 调小 ⇒ 构造「成交量不足」场景（挂账只增不减，供单测 ⑦ 使用）。
        /// </summary>
        public double PendingFillShare = kPendingFillShare;

        /// <summary>挂账残量的**生效** cityMood 权重（默认 <see cref="kPendingMoodWeight"/>）。</summary>
        public double PendingMoodWeight = kPendingMoodWeight;

        /// <summary>本 tick 的市场从众度（−1..+1），见 <see cref="ComputeHerdMarket"/>。</summary>
        private double m_LastHerdMarket;

        /// <summary>本 tick 的市场趋势度（−1..+1），见 <see cref="ComputeTrendMarket"/>。</summary>
        private double m_LastTrendMarket;

        /// <summary>跟随玩家的市民流（与 cityMood 市民项同量纲；正 = 净买入），见 <see cref="NotePlayerTrade"/>。</summary>
        private double m_FollowersFlow;

        /// <summary>
        /// **该股级**跟随流（正 = 市民在该股同向买入），键 = 标的 Id。
        ///
        /// 契约 §十二 v2.24：与 <see cref="m_FollowersFlow"/>（全市场标量）**并列**的第二条通道。
        /// 它只被两处消费，且两处都只碰**这一只标的**：
        ///   ① 该股的每拍收益（<see cref="FollowPricePressure"/>）；
        ///   ② 该股市民的目标持仓（<c>DistributeCitizenHoldings</c>）。
        /// 不进 cityMood、不进 panic/herd 聚合 ⇒ **不外溢**是结构性的。
        ///
        /// 生命期与 <see cref="m_PendingDemand"/> 同口径：不进存档、不进快照，
        /// 按 <see cref="kFollowDecay"/> 衰减到可忽略即**移出字典** ⇒ 读档后自然为 0。
        /// </summary>
        private readonly Dictionary<string, double> m_FollowByAsset =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>本 tick 由挂账残量折算出的市民流（−1..+1），见 <see cref="AdvanceCitizenHerdDemand"/>。</summary>
        private double m_LastPendingFlow;

        /// <summary>一笔**未满足的市民需求**（正 = 待买入，负 = 待卖出）。</summary>
        private sealed class PendingDemand
        {
            /// <summary>挂账名义金额（带方向）。</summary>
            public double Notional;

            /// <summary>本笔挂账的起始游戏日（超时判定用；方向翻转时重置）。</summary>
            public int SinceDay;
        }

        /// <summary>
        /// 每支标的的未满足需求（不进存档、不进快照；读档后由新事件自然重建）。
        /// 键 = 标的 Id。
        /// </summary>
        private readonly Dictionary<string, PendingDemand> m_PendingDemand =
            new Dictionary<string, PendingDemand>(StringComparer.Ordinal);

        /// <summary>本 tick 的**市场从众度**（−1..+1，契约 §十二 v2.20），由 <see cref="ComputeHerdMarket"/> 刷新。</summary>
        public double LastHerdMarket
        {
            get { return m_LastHerdMarket; }
        }

        /// <summary>
        /// 本 tick 的**市场趋势度**（−1..+1，契约 §十二 v2.25），由 <see cref="ComputeTrendMarket"/> 刷新。
        /// 正 = 市民整体在追涨，负 = 整体在杀跌；只被 cityMood 与 CitizenWeight 消费。
        /// </summary>
        public double LastTrendMarket
        {
            get { return m_LastTrendMarket; }
        }

        /// <summary>跟随玩家的市民流（正 = 市民同向买入、负 = 同向卖出）。每 tick 按 <see cref="kFollowDecay"/> 衰减。</summary>
        public double FollowersFlow
        {
            get { return m_FollowersFlow; }
        }

        /// <summary>
        /// **该股级**跟随流（键 = 标的 Id）：正 = 市民在该股同向买入，负 = 同向卖出，
        /// 范围 −<see cref="kFollowAssetCap"/>..+<see cref="kFollowAssetCap"/>。
        /// 玩家没在该股成交过 / 已衰减到可忽略 ⇒ 恰好 0（字典里没有条目）。
        ///
        /// 与 <see cref="FollowersFlow"/> 的区别：后者是**全市场**标量（只能进 cityMood），
        /// 本方法是**逐标的**的（驱动该股的收益与该股的市民目标持仓）。
        /// </summary>
        public double FollowOf(string assetId)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return 0d;
            }

            double value;
            return m_FollowByAsset.TryGetValue(assetId, out value) ? value : 0d;
        }

        /// <summary>该标的的**该股级**跟随流（<see cref="FollowOf(string)"/> 的便捷重载）。</summary>
        public double FollowOf(MarketAsset asset)
        {
            return asset == null ? 0d : FollowOf(asset.Id);
        }

        /// <summary>本 tick 由未满足需求（挂账残量）折算出的市民流（−1..+1）。</summary>
        public double LastPendingFlow
        {
            get { return m_LastPendingFlow; }
        }

        /// <summary>
        /// 单支标的的**从众强度**（−1..+1）。纯函数：只读 <see cref="MarketAsset.EventImpact"/>，无副作用。
        ///
        ///     herd = clamp(kHerd × sign(ε) × |ε|^0.5, −1, +1)      ε = EventImpact
        ///
        /// `ε > 0`（利好）⇒ herd &gt; 0 ⇒ 净流入放大（抢买）；
        /// `ε < 0`（利空）⇒ herd &lt; 0 ⇒ 与 panic 叠加（更强卖出）。
        /// 用平方根而不是线性：大事件强反应、小事件弱反应（与冲击的平方根律一致）。
        ///
        /// **衰减天然复用 <see cref="DecayEventImpact"/>**：ε 每 tick 消退 8%，
        /// 事件结束后 ε 归零 ⇒ herd 恒为 0，不会永久锁死。
        /// </summary>
        public static double HerdOf(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double herd = HerdOfEventImpact(asset);

            // 风险警示的从众冲击（ST 抛压 / 摘帽与重组的抢买预期）。
            // 叠加而不是取大：herd 本来就是**双向**的，正负相加才有"抛压抵消抢买"的语义。
            // 正常标的上该字段恒为 0 ⇒ 与改动前逐位一致。
            double risk = asset.RiskHerdImpulse;
            if (risk != 0d && IsFinite(risk))
            {
                herd += risk;
            }

            // 股价异动冲击（AbnormalMoveRules）：与风险冲击**叠加**（herd 是双向量，
            // 正负相加才有"抛压抵消抢买"的语义）；字段独立 ⇒ 两条通道互不覆盖。
            // 正常标的上该字段恒为 0 ⇒ 逐位一致。
            double abnormal = asset.AbnormalHerdImpulse;
            if (abnormal != 0d && IsFinite(abnormal))
            {
                herd += abnormal;
            }

            if (herd > 1d)
            {
                return 1d;
            }

            if (herd < -1d)
            {
                return -1d;
            }

            return herd;
        }

        /// <summary>
        /// 只由 <see cref="MarketAsset.EventImpact"/> 决定的从众强度（原 <c>HerdOf</c> 的全部逻辑）。
        /// 单独拆出来是为了让 <see cref="HerdOf"/> 能在其后叠加风险冲击，
        /// 同时保留"无事件 ⇒ 严格 0"这条被既有单测钉死的口径。
        /// </summary>
        public static double HerdOfEventImpact(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double impact = asset.EventImpact;
            if (!IsFinite(impact) || impact > -0.000000001d && impact < 0.000000001d)
            {
                return 0d;
            }

            double magnitude = kHerd * Math.Sqrt(Math.Abs(impact));
            double raw = impact > 0d ? magnitude : -magnitude;
            if (raw > 1d)
            {
                return 1d;
            }

            if (raw < -1d)
            {
                return -1d;
            }

            return raw;
        }

        /// <summary>
        /// **市民趋势（追涨杀跌）**：近端 <see cref="kPanicRecentCandles"/> 根已完成 K 线的累计收益，
        /// 越过 <see cref="kTrendDeadBand"/> 后线性映射到 −1..+1。
        ///
        /// 正 = 追涨，负 = 杀跌；死区内恒为 0（正常噪声不触发 ⇒ 无趋势时行为逐位不变）。
        /// 与 <see cref="HerdOf"/> 的分工见 <see cref="kTrendDeadBand"/> 上方注释：
        /// herd 只认事件冲击，本函数只认价格趋势，两者由市民同时消费。
        /// </summary>
        public static double TrendOf(MarketAsset asset)
        {
            if (asset == null || asset.Delisted)
            {
                return 0d;
            }

            double recent = RecentReturn(asset);
            if (!IsFinite(recent))
            {
                return 0d;
            }

            double magnitude = Math.Abs(recent);
            if (magnitude <= kTrendDeadBand)
            {
                return 0d;
            }

            double raw = (magnitude - kTrendDeadBand) * kTrendGain;
            if (raw > 1d)
            {
                raw = 1d;
            }

            return recent > 0d ? raw : -raw;
        }

        /// <summary>
        /// 市场趋势度（−1..+1）：按市民基础权重加权的平均 <see cref="TrendOf"/>，乘传染放大后夹取。
        /// 与 <see cref="ComputeHerdMarket"/> 同口径（分母含全部标的 ⇒ 单标的趋势按占比稀释），
        /// 只在算 cityMood 之前刷新一次；权重和为 0 时返回 0。
        /// </summary>
        public double ComputeTrendMarket()
        {
            double weightSum = 0d;
            double weighted = 0d;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null)
                {
                    continue;
                }

                double weight = CitizenBaseWeight(asset);
                if (weight <= 0d)
                {
                    continue;
                }

                weightSum += weight;
                weighted += weight * TrendOf(asset);
            }

            if (weightSum <= 0d)
            {
                return 0d;
            }

            double trend = weighted / weightSum * kTrendMarketBreadth;
            if (trend > 1d)
            {
                return 1d;
            }

            if (trend < -1d)
            {
                return -1d;
            }

            return trend;
        }

        /// <summary>
        /// 该标的的**日均成交额**基线 = 引擎每拍成交额（<see cref="MarketAsset.Volume"/> × 现价）。
        ///
        /// 口径说明：本模组的 `Volume` 是**每拍**成交量；按「一拍 = 一个报价间隔」的粒度假定，
        /// 它的名义值就是该标的的日均成交额量级（实测 INDUSTRY ≈ 4.6M，与设计文档
        /// 「日均 400 万」一致）。跟随强度与挂账上限都以它为分母，因此**天然按标的规模归一**。
        /// </summary>
        public static double DailyTurnoverNotional(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double volume = asset.Volume;
            double price = asset.Price;
            if (!IsFinite(volume) || !IsFinite(price) || volume <= 0d || price <= 0d)
            {
                return 0d;
            }

            return volume * price;
        }

        /// <summary>
        /// 市场从众度（−1..+1）：按市民基础权重加权的平均 <see cref="HerdOf"/>，乘传染放大后夹取。
        /// 与 <see cref="ComputePanicMarket"/> **同口径**（分母含全部标的 ⇒ 单标的/单板块事件按占比稀释），
        /// 但**没有记忆**：事件消退即归零，符合「事件结束后按 DecayEventImpact 同步衰减」。
        /// 权重和为 0（没有标的）时返回 0。
        /// </summary>
        public double ComputeHerdMarket()
        {
            double weightSum = 0d;
            double weighted = 0d;
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null)
                {
                    continue;
                }

                double weight = CitizenBaseWeight(asset);
                if (weight <= 0d)
                {
                    continue;
                }

                weightSum += weight;
                // 与 panic 聚合同理：全市场 herd **只用事件冲击**那一档，
                // 不含风险警示冲击 ⇒ "某只票 ST 抛压 / 摘帽抢买"不会污染全市场从众度
                //（个股级事件不外溢）。含风险冲击的 herd 见 HerdOf，只被该标的的权重消费。
                weighted += weight * HerdOfEventImpact(asset);
            }

            if (weightSum <= 0d)
            {
                return 0d;
            }

            double herd = weighted / weightSum * kHerdMarketBreadth;
            if (herd > 1d)
            {
                return 1d;
            }

            if (herd < -1d)
            {
                return -1d;
            }

            return herd;
        }

        /// <summary>
        /// 该标的当前**挂账的未满足需求**（名义金额，正 = 待买入，负 = 待卖出）。0 表示没有挂账。
        /// </summary>
        public double PendingDemandOf(string assetId)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return 0d;
            }

            PendingDemand demand;
            return m_PendingDemand.TryGetValue(assetId, out demand) ? demand.Notional : 0d;
        }

        /// <summary>该标的当前挂账的未满足需求（<see cref="PendingDemandOf(string)"/> 的便捷重载）。</summary>
        public double PendingDemandOf(MarketAsset asset)
        {
            return asset == null ? 0d : PendingDemandOf(asset.Id);
        }

        /// <summary>
        /// 玩家**实际成交**后调用（被拒单**不得**调用），契约 §十二 v2.20 ②。
        ///
        ///     followersFlow += kFollow × sign(方向) × min(|名义额| ÷ 日均成交额, 1)
        ///
        /// `signedNotional` 与 <see cref="ApplyOrderImpact"/> 同口径（买正卖负），
        /// 因此「平多 = 卖出」「平空 = 买回」自动正确。
        /// 按占日均成交额的比例封顶 ⇒ 大单跟随强、小单跟随弱，且不会因为单笔超大而爆表。
        ///
        /// ⚠️ 契约 §十二 v2.24：本方法现在同时喂**两条**通道，强度口径完全相同：
        ///   ① <see cref="FollowersFlow"/> —— 全市场标量，最终只进 cityMood（会被其它标的稀释）；
        ///   ② <see cref="FollowOf(MarketAsset)"/> —— **该股级**，驱动该股的收益与该股的市民目标持仓。
        /// 玩家反馈的「市民对我拉升的股票跟随情绪不明显」就是 ① 独木难支造成的；
        /// ② 是定标到"30% 日均额 ⇒ 5 拍内该股额外 ±1.5%" 的主通道。
        /// 砸盘（`signedNotional < 0`）走**同一条**通道的负方向，不是只做买入方向（断言③）。
        /// </summary>
        public void NotePlayerTrade(MarketAsset asset, double signedNotional)
        {
            if (asset == null || !IsFinite(signedNotional))
            {
                return;
            }

            double magnitude = Math.Abs(signedNotional);
            if (magnitude < 1d)
            {
                return;
            }

            double baseline = DailyTurnoverNotional(asset);
            if (baseline <= 0.0001d)
            {
                return;
            }

            double ratio = magnitude / baseline;
            if (ratio > 1d)
            {
                ratio = 1d;
            }

            m_FollowersFlow += (signedNotional > 0d ? kFollow * ratio : -kFollow * ratio);
            double cap = kFollow * kFollowCapMultiple;
            if (m_FollowersFlow > cap)
            {
                m_FollowersFlow = cap;
            }
            else if (m_FollowersFlow < -cap)
            {
                m_FollowersFlow = -cap;
            }

            // ===== **该股级**跟随（契约 §十二 v2.24）：同一笔成交给"这一只"打一个 follow 系数 =====
            // 与上面那条全市场标量并列：上面那条最终进 cityMood（会被其它标的稀释），
            // 这一条只被该股的收益与该股的市民目标持仓消费 ⇒ **不外溢**。
            // 强度口径完全相同（|名义额| ÷ 该股日均成交额、封顶 1、按方向带符号），
            // 因此"单笔越大跟随越强、封顶后不再增"对两条通道同时成立（断言⑥）。
            if (!string.IsNullOrEmpty(asset.Id))
            {
                double assetFollow = signedNotional > 0d ? kFollowAsset * ratio : -kFollowAsset * ratio;
                double previous;
                if (!m_FollowByAsset.TryGetValue(asset.Id, out previous))
                {
                    previous = 0d;
                }

                double updated = previous + assetFollow;
                if (updated > kFollowAssetCap)
                {
                    updated = kFollowAssetCap;
                }
                else if (updated < -kFollowAssetCap)
                {
                    updated = -kFollowAssetCap;
                }

                m_FollowByAsset[asset.Id] = updated;
            }
        }

        /// <summary>
        /// 该股级 follow 对**该股**本拍收益的贡献（0 以外的值只出现在玩家刚成交过的那只标的上）。
        ///
        ///     pressure = clamp(follow × <see cref="FollowPriceWeight"/>,
        ///                      −<see cref="kFollowPriceMaxPerTick"/>, +<see cref="kFollowPriceMaxPerTick"/>)
        ///
        /// follow == 0（绝大多数字标的、绝大多数时间）⇒ 恰好返回 0d ⇒
        /// `totalReturn + 0d` 逐位不变（回归保护：无成交时与改动前逐位一致）。
        /// </summary>
        private double FollowPricePressure(MarketAsset asset)
        {
            double follow = FollowOf(asset);
            if (follow == 0d)
            {
                return 0d;
            }

            double weight = FollowPriceWeight;
            if (weight <= 0d)
            {
                return 0d;
            }

            double pressure = follow * weight;
            if (pressure > kFollowPriceMaxPerTick)
            {
                return kFollowPriceMaxPerTick;
            }

            if (pressure < -kFollowPriceMaxPerTick)
            {
                return -kFollowPriceMaxPerTick;
            }

            return pressure;
        }

        /// <summary>
        /// 跟随流按 <see cref="kFollowDecay"/> 衰减一拍；衰减到可忽略时**归零**，
        /// 保证「玩家没成交」时该值逐位回到 0（回归保护）。
        /// </summary>
        private void DecayFollowersFlow()
        {
            m_FollowersFlow *= kFollowDecay;
            if (m_FollowersFlow > -0.000001d && m_FollowersFlow < 0.000001d)
            {
                m_FollowersFlow = 0d;
            }

            DecayFollowByAsset();
        }

        /// <summary>
        /// 该股级 follow 同样按 <see cref="kFollowDecay"/>（0.85/拍）衰减一拍；
        /// 衰减到可忽略即**把条目移出字典**，保证"玩家没再成交"时逐位回到 0（且不残留）。
        ///
        /// 40 拍后残量 = 0.85^40 = 0.150% ⇒ 跟随不会变成永久单向推力（断言⑦）。
        /// 用显式键快照而不是 `foreach + Remove`：字典很小（只含玩家近期成交过的标的），
        /// 但遍历中改容器在旧 .NET 上是未定义行为，这里不给它机会。
        /// </summary>
        private void DecayFollowByAsset()
        {
            if (m_FollowByAsset.Count == 0)
            {
                return;
            }

            List<string> keys = new List<string>(m_FollowByAsset.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                double value = m_FollowByAsset[keys[i]] * kFollowDecay;
                if (value > -0.000001d && value < 0.000001d)
                {
                    m_FollowByAsset.Remove(keys[i]);
                }
                else
                {
                    m_FollowByAsset[keys[i]] = value;
                }
            }
        }

        /// <summary>
        /// 推进 **pendingDemand（未满足需求）**，契约 §十二 v2.20 ③。每 tick 在算 cityMood **之前**调用：
        ///
        ///   ① 先尝试**满足上一拍留下的挂账**：本拍能成交的量 = 日均成交额 × <see cref="PendingFillShare"/>；
        ///   ② 超时清理：挂账满 <see cref="kPendingMaxDays"/> 游戏日仍未成交 ⇒ 直接丢弃；
        ///   ③ **再叠加本拍的新增抢单意图**：`herd × PendingIntentShare × 日均成交额`
        ///      （只由 herd 驱动 ⇒ 无事件时不产生任何挂账）；
        ///   ④ 上限：夹在 ±(<see cref="kPendingCapShare"/> × 流通市值)；
        ///   ⑤ 残量折算成本拍市民流 `m_LastPendingFlow`（抢不到 ⇒ 后续 tick 持续施压，直到成交为止）。
        ///
        /// 「先满足、再叠加」的顺序是设计文档明确要求的：同 tick 内旧账优先，新意图按剩余能力挂账。
        /// </summary>
        private void AdvanceCitizenHerdDemand()
        {
            double weightSum = 0d;
            double weighted = 0d;

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null || string.IsNullOrEmpty(asset.Id))
                {
                    continue;
                }

                double baseline = DailyTurnoverNotional(asset);
                PendingDemand demand;
                m_PendingDemand.TryGetValue(asset.Id, out demand);

                if (demand != null)
                {
                    // ① 先满足旧账（成交能力有限 ⇒ 满足不了的部分继续挂着）。
                    double fillShare = PendingFillShare;
                    double capacity = fillShare > 0d ? baseline * fillShare : 0d;
                    if (capacity > 0d)
                    {
                        double filled = demand.Notional;
                        if (filled > capacity)
                        {
                            filled = capacity;
                        }
                        else if (filled < -capacity)
                        {
                            filled = -capacity;
                        }

                        demand.Notional -= filled;
                    }

                    // ② 超时清理（不永久堆积）。
                    if (m_DayIndex - demand.SinceDay >= kPendingMaxDays)
                    {
                        demand.Notional = 0d;
                    }
                }

                // ③ 再叠加本拍的新增抢单意图。
                //    v2.25：方向强度 = herd + trend（事件抢买 + 趋势追涨 / 事件抢卖 + 趋势杀跌）。
                //    无事件且无趋势时严格为 0 ⇒ 不产生任何挂账（回归口径不变）。
                double herd = HerdOf(asset);
                if (TrendSentimentWeight > 0d)
                {
                    double trend = TrendOf(asset);
                    if (trend != 0d)
                    {
                        herd = Clamp(herd + trend * TrendSentimentWeight, -1d, 1d);
                    }
                }

                double intentShare = PendingIntentShare;
                if (herd != 0d && intentShare > 0d && baseline > 0.0001d)
                {
                    double intent = herd * intentShare * baseline;
                    double previous = demand == null || !IsFinite(demand.Notional) ? 0d : demand.Notional;
                    if (previous > 0d && intent < 0d || previous < 0d && intent > 0d)
                    {
                        // 方向翻转：这是一笔新需求，超时从今天重新计时。
                        previous = 0d;
                    }

                    if (demand == null)
                    {
                        demand = new PendingDemand();
                        m_PendingDemand[asset.Id] = demand;
                    }

                    if (previous == 0d)
                    {
                        demand.SinceDay = m_DayIndex;
                    }

                    demand.Notional = previous + intent;
                }

                if (demand == null)
                {
                    continue;
                }

                if (!IsFinite(demand.Notional))
                {
                    demand.Notional = 0d;
                }

                // ④ 上限：±5% 流通市值。总股本尚未反推（首拍）/ 已退市 ⇒ 本拍没有上限依据，
                //    保留挂账但**不放大**（下一拍 Shares 就绪后自然夹回上限；最坏由 5 天超时兜底）。
                double cap = asset.MarketCap * kPendingCapShare;
                if (cap > 0d)
                {
                    if (demand.Notional > cap)
                    {
                        demand.Notional = cap;
                    }
                    else if (demand.Notional < -cap)
                    {
                        demand.Notional = -cap;
                    }
                }

                if (demand.Notional == 0d)
                {
                    m_PendingDemand.Remove(asset.Id);
                    continue;
                }

                // ⑤ 残量 → 本拍市民流（按标的归一后加权平均）。
                if (baseline > 0.0001d)
                {
                    double ratio = demand.Notional / baseline;
                    if (ratio > 1d)
                    {
                        ratio = 1d;
                    }
                    else if (ratio < -1d)
                    {
                        ratio = -1d;
                    }

                    double weight = CitizenBaseWeight(asset);
                    if (weight > 0d && IsFinite(weight))
                    {
                        weightSum += weight;
                        weighted += weight * ratio;
                    }
                }
            }

            double pendingFlow = weightSum > 0d ? weighted / weightSum : 0d;
            // ⑥ **硬上限**：挂账项无论怎么累积，折算出的市民流都不超过 kPendingFlowMax。
            //    这是「未满足需求不得变成持续单向压力」的最后一道闸：即使 5% 流通市值的挂账
            //    被顶满并被反复刷新，本项对 cityMood 的贡献也恒定 ≤ kPendingMoodWeight × kPendingFlowMax
            //    （= 0.20 × 0.35 = 0.07，只占常态市民净流入的约 1/3，远小于从众项）。
            if (pendingFlow > kPendingFlowMax)
            {
                pendingFlow = kPendingFlowMax;
            }
            else if (pendingFlow < -kPendingFlowMax)
            {
                pendingFlow = -kPendingFlowMax;
            }

            m_LastPendingFlow = pendingFlow;
        }

        public List<FactorView> BuildFactorViews(CityMetrics metrics)
        {
            Dictionary<MarketFactor, double> scores = CalculateFactorScores(metrics);
            List<FactorView> result = new List<FactorView>();

            AddFactorView(result, scores, MarketFactor.PopulationGrowth, "Population growth");
            AddFactorView(result, scores, MarketFactor.Unemployment, "Unemployment");
            AddFactorView(result, scores, MarketFactor.HouseholdWealth, "Household wealth");
            AddFactorView(result, scores, MarketFactor.CommercialIncome, "Commercial income");
            AddFactorView(result, scores, MarketFactor.IndustrialIncome, "Industrial income");
            AddFactorView(result, scores, MarketFactor.OfficeIncome, "Office income");
            AddFactorView(result, scores, MarketFactor.Tourism, "Tourism");
            AddFactorView(result, scores, MarketFactor.Trade, "Trade balance");
            AddFactorView(result, scores, MarketFactor.FiscalBalance, "Fiscal balance");
            AddFactorView(result, scores, MarketFactor.Seasonality, "Seasonality");

            // CS1 移植新增的行情因子
            AddFactorView(result, scores, MarketFactor.AirPassengers, "Airport passengers");
            AddFactorView(result, scores, MarketFactor.CruisePassengers, "Cruise passengers");
            AddFactorView(result, scores, MarketFactor.CrimeRate, "Crime rate");
            AddFactorView(result, scores, MarketFactor.TrafficFlow, "Traffic flow");
            AddFactorView(result, scores, MarketFactor.HealthLevel, "Healthcare level");
            AddFactorView(result, scores, MarketFactor.CarCount, "Cars on the map");
            AddFactorView(result, scores, MarketFactor.FarmingIndustry, "Farming industry");
            AddFactorView(result, scores, MarketFactor.ForestryIndustry, "Forestry industry");
            AddFactorView(result, scores, MarketFactor.OilIndustry, "Oil industry");
            AddFactorView(result, scores, MarketFactor.OreIndustry, "Ore industry");
            AddFactorView(result, scores, MarketFactor.DeathcareLoad, "Deathcare facilities");
            AddFactorView(result, scores, MarketFactor.EducationLevel, "Education level");

            return result;
        }

        /// <summary>
        /// **行情诊断**（契约 §十二 v1.6）：一条日志回答"今天价格变动主要来自哪一项"。
        ///
        /// 输出：当日推进分项的全市场均值（fundamental / cityMood / noise / meanRev / ret）
        /// ＋ 涨跌最大的 top movers ＋ 有多少标的已触及估值上界（atCeiling）。
        /// 没有这条日志就只能靠猜（玩家"研究为什么一直涨"的前提就是这个）。
        /// </summary>
        /// </summary>
        public string DescribeMarketDiagnostics(CityMetrics current, bool paused, int maxMovers)
        {
            if (m_Assets.Count == 0)
            {
                return "Market diagnostics: no assets";
            }

            double sumFundamental = 0d;
            double sumMood = 0d;
            double sumNoise = 0d;
            double sumMeanRev = 0d;
            double sumReturn = 0d;
            int atCeiling = 0;
            // 契约 §十二 v2.0：atCeiling 语义改为"确实在 10x 之上"（合法），
            // 新增 anchoredLocked = 仍被锚**封住**的标的数（锚龄 0 且价格贴着锚）——这才是"冻住"。
            int anchoredLocked = 0;
            int degraded = 0;

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null)
                {
                    continue;
                }

                sumFundamental += asset.LastFundamental;
                sumMood += asset.LastCityMood;
                sumNoise += asset.LastNoise;
                sumMeanRev += asset.LastMeanReversion;
                sumReturn += asset.LastReturn;

                if (asset.BasePrice > 0.0001d
                    && asset.Price >= asset.BasePrice * (MaxValuationMultiple > 1d ? MaxValuationMultiple : 1d) - 0.0001d)
                {
                    atCeiling += 1;
                }

                // ⚠️ 必须用**当前** metrics 判定可用性：过去这里用 m_PreviousMetrics，
                // 而它在"本 tick 没有推进行情"时是 null（暂停、或读档后第一个 tick，
                // ImportState 会把 m_PreviousMetrics 置空）⇒ 所有主因子都被误判为"缺数据"
                // ⇒ 诊断打出 degradedPrimary=19/19、四项均值全 0（玩家日志那一行就是这个假象）。
                if (!IsFactorAvailable(PrimaryFactorOf(asset), current))
                {
                    degraded += 1;
                }
            }

            double count = Math.Max(1, m_Assets.Count);
            System.Text.StringBuilder movers = new System.Text.StringBuilder();
            int shown = 0;
            for (int i = 0; i < m_Assets.Count && shown < Math.Max(1, maxMovers); i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null)
                {
                    continue;
                }

                if (shown > 0)
                {
                    movers.Append(" | ");
                }

                movers.Append(asset.Symbol);
                movers.Append(" price=");
                movers.Append(asset.Price.ToString("0.##"));
                movers.Append(" fund=");
                movers.Append(asset.LastFundamental.ToString("0.0000"));
                movers.Append(" mood=");
                movers.Append(asset.LastCityMood.ToString("0.0000"));
                movers.Append(" ret=");
                movers.Append((asset.LastReturn * 100d).ToString("0.00"));
                movers.Append("% primary=");
                movers.Append(PrimaryFactorOf(asset).ToString());
                movers.Append(" primaryValue=");
                double primaryScore;
                Dictionary<MarketFactor, double> currentScores = CalculateFactorScores(current);
                movers.Append(currentScores != null && currentScores.TryGetValue(PrimaryFactorOf(asset), out primaryScore)
                    ? primaryScore.ToString("0.000")
                    : "n/a");
                shown += 1;
            }

            return string.Format(
                "Market day={0} tick={1} assets={2} paused={11} {12} | avg fundamental={3:0.0000} cityMood={4:0.0000} "
                + "noise={5:0.0000} meanRev={6:0.0000} ret={7:0.0000} | aboveCap={8} anchoredLocked={13} degradedPrimary={9} "
                + "| top: {10}",
                m_DayIndex,
                m_TickIndex,
                m_Assets.Count,
                sumFundamental / count,
                sumMood / count,
                sumNoise / count,
                sumMeanRev / count,
                sumReturn / count,
                atCeiling,
                degraded,
                movers.ToString(),
                paused,
                paused ? "(market did NOT tick this frame: 分项必然为 0)" : (HasCitizenFlowData ? "cityFlow=wired" : "cityFlow=NOT-WIRED (citizen flow not bridged => cityMood stays 0)"),
                anchoredLocked);
        }

        /// <summary>某标的的**主因子**（权重绝对值最大的那个）。</summary>
        public static MarketFactor PrimaryFactorOf(MarketAsset asset)
        {
            MarketFactor primary = MarketFactor.FiscalBalance;
            if (asset == null || asset.Factors == null || asset.Factors.Count == 0)
            {
                return primary;
            }

            primary = asset.Factors[0].Factor;
            double best = 0d;
            for (int i = 0; i < asset.Factors.Count; i++)
            {
                double magnitude = Math.Abs(asset.Factors[i].Weight);
                if (magnitude > best)
                {
                    best = magnitude;
                    primary = asset.Factors[i].Factor;
                }
            }

            return primary;
        }

        /// <summary>
        /// **一次性估值回归**（契约 §十二 v1.7）：把**已经超过新上界**的价格拉回上界。
        ///
        /// 为什么需要它：ClampToValuationCeiling 只阻止"继续涨"，不会把旧存档里
        /// 已经顶在上界（例如 50×）的价格降下来 ⇒ 调小上界后旧价仍然虚高。
        ///
        /// 幂等：只在 <c>repairVersion &lt; kRepairVersion</c> 时执行一次，并把版本写回状态；
        /// 因此**重复读档不会反复拉回**。
        ///
        /// 与持仓/爆仓的关系（**不得触发异常强平风暴**）：本方法只改价格，
        /// 不主动调用任何平仓；但价格下调会改变保证金占用比例，可能让原本刚好达线的持仓触发爆仓。
        /// 因此调用方必须使用 <see cref="ExchangeStore.RepairOvervaluedAssets"/> ——
        /// 它在拉回之后**给所有未平仓持仓一次性的追加保证金**（把维持保证金判定重置到新价），
        /// 从而不会因为"一次性回调"而连环强平。
        /// </summary>
        public int RepairOvervaluedAssets()
        {
            int repaired = 0;
            double worstRatio = 0d;

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null || asset.BasePrice <= 0.0001d || asset.Price <= 0d)
                {
                    continue;
                }

                double ceiling = asset.BasePrice * (MaxValuationMultiple > 1d ? MaxValuationMultiple : 1d);
                if (asset.Price <= ceiling + 0.0001d)
                {
                    continue;
                }

                double ratio = asset.Price / asset.BasePrice;
                if (ratio > worstRatio)
                {
                    worstRatio = ratio;
                }

                asset.Price = ceiling;
                // 公允价值同步夹回上界，避免均值回归继续把价格往上拽。
                if (asset.FairValue > ceiling)
                {
                    asset.FairValue = ceiling;
                }

                asset.PreviousClose = Math.Min(asset.PreviousClose, ceiling);
                asset.SessionOpen = Math.Min(asset.SessionOpen, ceiling);
                asset.SessionHigh = Math.Min(asset.SessionHigh, ceiling);
                asset.SessionLow = Math.Min(asset.SessionLow, ceiling);
                asset.LastReturn = 0d;
                repaired += 1;
            }

            m_LastRepairCount = repaired;
            m_LastRepairWorstRatio = worstRatio;

            // 契约 §三十七 v1.0：本方法**直接改写现价**（1983），但指数原先只在 ApplyCityTick 里刷新
            // ⇒ 拉回当天快照会出现"个股价格已经跌了、大盘点位还是旧的"（玩家反馈的"对不上"）✗。
            // 只有在真的拉回了才刷新，避免白白往走势历史里塞一个重复点。
            if (repaired > 0)
            {
                RefreshMarketIndex();
            }

            return repaired;
        }

        /// <summary>最近一次估值回归拉回的标的数（诊断用）。</summary>
        public int LastRepairCount
        {
            get { return m_LastRepairCount; }
        }

        /// <summary>最近一次估值回归前的最大价格倍数（诊断用）。</summary>
        public double LastRepairWorstRatio
        {
            get { return m_LastRepairWorstRatio; }
        }

        /// <summary>估值回归的幂等版本号：状态里小于它才执行一次。</summary>
        public const int kValuationRepairVersion = 1;

        private int m_LastRepairCount;
        private double m_LastRepairWorstRatio;

        public ExchangeStateData ExportState()
        {
            ExchangeStateData state = new ExchangeStateData();
            state.TickIndex = m_TickIndex;
            state.DayIndex = m_DayIndex;
            // 契约 §三十七 v1.0：指数点位 / 昨收 / 基期除数 / 走势历史随存档往返。
            // 少了这四行，读档后指数从基期 1000 重新起算，第一个 tick 会把"离基期的距离"
            // 当成当天涨跌幅（玩家反馈的"指数和个股对不上"）。
            state.IndexValue = m_IndexValue;
            state.IndexPreviousClose = m_IndexPreviousClose;
            state.IndexDivisor = m_IndexDivisor;
            state.IndexHistory = new List<double>(m_IndexHistory);

            // 期货指数（v0.6.0）：与股票指数**各自独立**的六件套（值 / 昨收 / 除数 / 历史 /
            // 日收盘 / 逐日收盘序列）。缺任何一项，读档后期货指数都会从 1000 重新起算 ——
            // 玩家看到的就是"关掉游戏再进来，期货指数凭空归位"（断言⑧）。
            state.FuturesIndexValue = m_FuturesIndex.Value;
            state.FuturesIndexPreviousClose = m_FuturesIndex.PreviousClose;
            state.FuturesIndexDivisor = m_FuturesIndex.Divisor;
            state.FuturesIndexHistory = m_FuturesIndex.CopyHistory();
            state.FuturesIndexDailyClose = m_FuturesIndex.DailyClose;
            state.FuturesIndexDailyCloses = m_FuturesIndex.CopyDailyCloses();

            // ===== 市民 / 机构真实资金池（改造 A）：三桶现金与累计流水随存档往返 =====
            // 现金是**存量**：不存的话读档后市民存款归零，买入会被立刻缩量到 0（再也不买）。
            state.CitizenCash = new CitizenCashStateData();
            state.CitizenCash.Engaged = m_CashEngaged;
            state.CitizenCash.RetailCash = m_RetailCash;
            state.CitizenCash.AffluentCash = m_AffluentCash;
            state.CitizenCash.InstitutionCash = m_InstitutionCash;
            state.CitizenCash.LastSettleDay = m_LastCashSettleDay;
            state.CitizenCash.DailyIncome = m_LastDailyIncome;
            state.CitizenCash.DailyExpense = m_LastDailyExpense;
            state.CitizenCash.CumulativeIncome = m_CumulativeIncome;
            state.CitizenCash.CumulativeExpense = m_CumulativeExpense;
            state.CitizenCash.CumulativeFees = m_CumulativeFees;
            // A009 审查（中1）：三个 pending 累计器（分红 / 期权权利金 / 期权赔付）
            // 是"已从玩家侧划出、下一个日结才入市民桶"的在途资金 —— 入队后到消费前
            // 有整整一个游戏日的窗口，此间退出 / 崩溃 / 读旧档都会把这笔钱静默蒸发
            // （玩家那份走 s_PendingWalletDelta 已当拍入档，市民这份却丢失）。
            // 必须随档往返；旧档缺失（null）读回落 0，行为与存量档一致。
            state.CitizenCash.PendingDividendIncome = m_PendingDividendIncome;
            state.CitizenCash.PendingOptionPremium = m_PendingOptionPremium;
            state.CitizenCash.PendingOptionPayout = m_PendingOptionPayout;
            // 机构实体（改造 B）：实体列表 + 名字序号 + 公告随存档往返。
            WriteInstitutions(state.CitizenCash);

            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                AssetStateData assetState = new AssetStateData();
                assetState.Id = asset.Id;
                assetState.Price = asset.Price;
                assetState.PreviousClose = asset.PreviousClose;
                assetState.SessionOpen = asset.SessionOpen;
                assetState.FairValue = asset.FairValue;
                assetState.Volume = asset.Volume;
                assetState.OpenInterest = asset.OpenInterest;
                assetState.ExpiryDay = asset.ExpiryDay;
                assetState.Unlocked = asset.Unlocked;
                assetState.SessionHigh = asset.SessionHigh;
                assetState.SessionLow = asset.SessionLow;
                // 金融监管执行状态（停牌 / 涨跌停倍率 / 本地上市）随行情一起存盘。
                assetState.Suspended = asset.Suspended;
                assetState.SuspendReason = asset.SuspendReason;
                assetState.PriceLimitRatio = asset.PriceLimitRatio;
                assetState.Shares = asset.Shares;
                // 契约 §二十四 v3.2：并购退市标记随行情存盘（旧档缺失 ⇒ false）。
                assetState.Delisted = asset.Delisted;

                // 风险警示与退市：状态 + 整理期进度随行情存盘（断言⑱）。
                assetState.RiskState = (int)asset.RiskState;
                assetState.RiskStateSinceDay = asset.RiskStateSinceDay;
                assetState.RiskReason = asset.RiskReason ?? string.Empty;
                assetState.RiskStreak = asset.RiskStreak;
                assetState.DelistingStartDay = asset.DelistingStartDay;
                assetState.DelistingDayIndex = asset.DelistingDayIndex;
                assetState.NoPriceLimit = asset.NoPriceLimit;
                // 新股上市（v0.5.5）：上市日 / 两档限售股 / 解除日 / 公告随行情存盘（断言⑨）。
                assetState.ListingDayIndex = asset.ListingDayIndex;
                assetState.RestrictedShares = asset.RestrictedShares;
                assetState.RestrictedSharesMajor = asset.RestrictedSharesMajor;
                assetState.RestrictedSharesMinor = asset.RestrictedSharesMinor;
                assetState.RestrictedReleaseDayMajor = asset.RestrictedReleaseDayMajor;
                assetState.RestrictedReleaseDayMinor = asset.RestrictedReleaseDayMinor;
                assetState.ListingNotice = asset.ListingNotice ?? string.Empty;
                // 股本事件（增发 / 回购注销）：增发限售 + 解除日 + 公告随行情存盘（断言⑬）。
                assetState.CapitalLockedShares = asset.CapitalLockedShares;
                assetState.CapitalLockUntilDay = asset.CapitalLockUntilDay;
                assetState.CapitalActionNotice = asset.CapitalActionNotice ?? string.Empty;
                assetState.EventImpact = asset.EventImpact;
                assetState.IsLocalListing = asset.IsLocalListing;
                assetState.CitizenHeldShares = asset.CitizenHeldShares;
                assetState.CitizenRetailWeight = asset.CitizenRetailWeight;
                assetState.CitizenAffluentWeight = asset.CitizenAffluentWeight;
                assetState.CitizenInstitutionWeight = asset.CitizenInstitutionWeight;
                // 契约 §三十四 v1.0：三桶冻结量与可卖日随行情一起存盘。
                assetState.CitizenFrozenSharesRetail = asset.CitizenFrozenSharesRetail;
                assetState.CitizenFrozenSharesAffluent = asset.CitizenFrozenSharesAffluent;
                assetState.CitizenFrozenSharesInstitution = asset.CitizenFrozenSharesInstitution;
                assetState.CitizenFrozenSettleDayRetail = asset.CitizenFrozenSettleDayRetail;
                assetState.CitizenFrozenSettleDayAffluent = asset.CitizenFrozenSettleDayAffluent;
                assetState.CitizenFrozenSettleDayInstitution = asset.CitizenFrozenSettleDayInstitution;
                // 5% 持股锁定：三桶的"是否举牌 + 锁定到期日"必须随行情一起存盘，
                // 否则读档后锁定消失（玩家重开存档就能立刻卖出手里的 >5% 持仓）。
                assetState.CitizenBlockHolderArmedRetail = asset.CitizenBlockHolderArmedRetail;
                assetState.CitizenBlockHolderArmedAffluent = asset.CitizenBlockHolderArmedAffluent;
                assetState.CitizenBlockHolderArmedInstitution = asset.CitizenBlockHolderArmedInstitution;
                assetState.CitizenBlockHolderLockUntilRetail = asset.CitizenBlockHolderLockUntilRetail;
                assetState.CitizenBlockHolderLockUntilAffluent = asset.CitizenBlockHolderLockUntilAffluent;
                assetState.CitizenBlockHolderLockUntilInstitution = asset.CitizenBlockHolderLockUntilInstitution;
                WriteCompletedCandles(asset, assetState.Candles);
                // K 线时间戳与日线必须一起存盘：只存 OHLC 的话，读档后时间轴归零，
                // 「日K/周K」会与分时重新变成同一串数据（本次修复的核心不变量）。
                WriteCompletedCandleTimes(asset, assetState.CandleTimes);
                WriteDailyCandles(asset, assetState.DailyCandles);
                WriteDailyCandleTimes(asset, assetState.DailyCandleTimes);
                state.Assets.Add(assetState);
            }

            return state;
        }

        /// <summary>读回一个可空的在途金额：null / NaN / 无穷 / 负数一律落 0（A009 中1）。</summary>
        private static double RestorePendingAmount(double? value)
        {
            return value.HasValue && value.Value > 0d
                && !double.IsNaN(value.Value) && !double.IsInfinity(value.Value)
                ? value.Value
                : 0d;
        }

        /// <summary>脏档防御：非有限值（NaN / ±∞）回退到回退值（与 TradingEngine.ImportState 同款口径）。</summary>
        private static double FiniteAtLeast(double value, double minimum)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return minimum;
            }

            return value < minimum ? minimum : value;
        }

        public void ImportState(ExchangeStateData state)
        {
            if (state == null)
            {
                return;
            }

            m_TickIndex = state.TickIndex;
            m_DayIndex = state.DayIndex;
            m_PreviousMetrics = null;
            m_HasImportedState = true;
            // 契约 §十二 v2.24：**该股级**跟随流是"玩家这几笔成交激起的余温"，
            // 绝不能跟着存档一起回来（读档后凭空多出一段市民追买 ⇒ 价格被一段不存在的历史推动 ✗）。
            // 它是瞬态（不进存档、不进快照）⇒ 读档即清零，之后由新的成交自然重建。
            m_FollowByAsset.Clear();
            // 契约 §三十七 v1.0：指数点位 / 昨收 / 除数 / 历史随存档恢复。
            // 以前这里无条件 `m_IndexDivisor = 1d;`（旧注释说"避免把上一局的除数带进来"），
            // 实际后果是：有本地上市（除数 ≠ 1）时读档指数会跳，且点位/昨收全丢 ⇒
            // 读档后第一个 tick 把"离基期的距离"当成当日涨跌幅 ✗。
            // 旧档（无这些字段，值恒为 0 / null）⇒ 保留构造时算出的基期点位、除数回落 1、历史留空。
            if (state.IndexValue > 0.0001d)
            {
                m_IndexValue = state.IndexValue;
            }

            if (state.IndexPreviousClose > 0.0001d)
            {
                m_IndexPreviousClose = state.IndexPreviousClose;
            }

            m_IndexDivisor = state.IndexDivisor > 0.0000001d ? state.IndexDivisor : 1d;

            // 期货指数（v0.6.0）：与股票指数同一套"先恢复、再用恢复后的价格重算一次"的口径。
            // 旧档没有这六个字段（值恒为 0 / null）⇒ Restore 视为"从未建立"，下一次 Tick
            // 会按当时价格重新建立基点 1000，既不抛异常也不影响股票指数（断言⑨）。
            m_FuturesIndex.Restore(
                state.FuturesIndexValue,
                state.FuturesIndexPreviousClose,
                state.FuturesIndexDivisor,
                state.FuturesIndexHistory,
                state.FuturesIndexDailyClose,
                state.FuturesIndexDailyCloses);
            // 存档里的除数**已经**包含过历次成分变动 / 合约换月的修正 ⇒ 读档后第一次重算
            // 绝不能把它当成"成分刚变了"再修一次（与股票指数的 m_IndexConstituentIds.Clear() 同款）。
            m_FuturesIndex.ClearConstituentBaseline();

            // ===== 市民 / 机构真实资金池（改造 A）：三桶现金与累计流水随存档恢复 =====
            // 旧档（本次新增之前）里 CitizenCash 为 null ⇒ 保持「未启用 + 现金 0」
            // ⇒ 加钱之前的旧行为逐位一致（断言⑭）。
            if (state.CitizenCash != null)
            {
                m_RetailCash = CitizenCashRules.ClampCash(state.CitizenCash.RetailCash);
                m_AffluentCash = CitizenCashRules.ClampCash(state.CitizenCash.AffluentCash);
                m_InstitutionCash = CitizenCashRules.ClampCash(state.CitizenCash.InstitutionCash);
                m_LastCashSettleDay = state.CitizenCash.LastSettleDay >= 0 ? state.CitizenCash.LastSettleDay : -1;
                m_LastDailyIncome = state.CitizenCash.DailyIncome > 0d ? state.CitizenCash.DailyIncome : 0d;
                m_LastDailyExpense = state.CitizenCash.DailyExpense > 0d ? state.CitizenCash.DailyExpense : 0d;
                m_CumulativeIncome = state.CitizenCash.CumulativeIncome > 0d ? state.CitizenCash.CumulativeIncome : 0d;
                m_CumulativeExpense = state.CitizenCash.CumulativeExpense > 0d ? state.CitizenCash.CumulativeExpense : 0d;
                m_CumulativeFees = state.CitizenCash.CumulativeFees > 0d ? state.CitizenCash.CumulativeFees : 0d;
                // A009 审查（中1）：在途 pending 累计器读回（见导出侧注释）；
                // 带脏档防御（NaN / 无穷 / 负数落 0），旧档缺字段（null）同样落 0。
                m_PendingDividendIncome = RestorePendingAmount(state.CitizenCash.PendingDividendIncome);
                m_PendingOptionPremium = RestorePendingAmount(state.CitizenCash.PendingOptionPremium);
                m_PendingOptionPayout = RestorePendingAmount(state.CitizenCash.PendingOptionPayout);
                // 存档里带着现金 ⇒ 即使本拍还没被设置选项打开，也必须继续按资金池口径跑，
                // 否则"读档后市民突然能凭空买"（资金池被静默关掉）比不启用更糟。
                m_CashEngaged = state.CitizenCash.Engaged
                    || (m_RetailCash + m_AffluentCash + m_InstitutionCash) > 0d;
                // 机构实体（改造 B）：逐家的现金 / 逐标的股数 / 逐家 5% 锁状态一起恢复。
                ReadInstitutions(state.CitizenCash);
            }

            m_IndexHistory.Clear();
            if (state.IndexHistory != null)
            {
                for (int i = 0; i < state.IndexHistory.Count; i++)
                {
                    m_IndexHistory.Add(state.IndexHistory[i]);
                }

                while (m_IndexHistory.Count > kIndexHistoryLength)
                {
                    m_IndexHistory.RemoveAt(0);
                }
            }

            if (state.Assets == null)
            {
                return;
            }

            for (int i = 0; i < state.Assets.Count; i++)
            {
                AssetStateData assetState = state.Assets[i];
                MarketAsset asset = FindAsset(assetState.Id);
                if (asset == null)
                {
                    continue;
                }

                // A009 审查（L1）：Math.Max(0.1d, NaN) 仍是 NaN —— 坏档的非有限价
                // 会让 LimitUpPrice/ChangePercent 全线 NaN、涨跌停夹取对 NaN 恒 false 而失效。
                // 照 TradingEngine.ImportState 的口径改为 FiniteAtLeast 消毒。
                asset.Price = FiniteAtLeast(assetState.Price, 0.1d);
                asset.PreviousClose = FiniteAtLeast(assetState.PreviousClose, 0.1d);
                asset.SessionOpen = FiniteAtLeast(assetState.SessionOpen, 0.1d);
                asset.FairValue = FiniteAtLeast(assetState.FairValue, 0.1d);
                asset.Volume = Math.Max(0d, assetState.Volume);
                asset.OpenInterest = Math.Max(0d, assetState.OpenInterest);
                asset.ExpiryDay = assetState.ExpiryDay;
                // 解锁状态是单向的，存档里已解锁的股票读档后保持解锁。
                if (assetState.Unlocked)
                {
                    asset.Unlocked = true;
                }

                // Contract 30 v1.0 / schema 2: the real share count. Missing in legacy saves (0) -- it is
            // rebuilt by the next valuation pass, so a zero here is a safe default.
            asset.CitizenHeldShares = assetState.CitizenHeldShares >= 0d ? assetState.CitizenHeldShares : 0d;

            // Contract 32 v1.0: legacy saves carry no tier weights (0); the next tick recomputes them.
            asset.CitizenRetailWeight = assetState.CitizenRetailWeight >= 0d ? assetState.CitizenRetailWeight : 0d;
            asset.CitizenAffluentWeight = assetState.CitizenAffluentWeight >= 0d ? assetState.CitizenAffluentWeight : 0d;
            asset.CitizenInstitutionWeight = assetState.CitizenInstitutionWeight >= 0d ? assetState.CitizenInstitutionWeight : 0d;

            // Contract 34 v1.0: per-bucket freeze (schema 2 saves carry none -> 0 / -1, i.e. nothing frozen).
            asset.CitizenFrozenSharesRetail =
                assetState.CitizenFrozenSharesRetail >= 0d ? assetState.CitizenFrozenSharesRetail : 0d;
            asset.CitizenFrozenSharesAffluent =
                assetState.CitizenFrozenSharesAffluent >= 0d ? assetState.CitizenFrozenSharesAffluent : 0d;
            asset.CitizenFrozenSharesInstitution =
                assetState.CitizenFrozenSharesInstitution >= 0d ? assetState.CitizenFrozenSharesInstitution : 0d;
            asset.CitizenFrozenSettleDayRetail =
                assetState.CitizenFrozenSettleDayRetail >= 0 ? assetState.CitizenFrozenSettleDayRetail : -1;
            asset.CitizenFrozenSettleDayAffluent =
                assetState.CitizenFrozenSettleDayAffluent >= 0 ? assetState.CitizenFrozenSettleDayAffluent : -1;
            asset.CitizenFrozenSettleDayInstitution =
                assetState.CitizenFrozenSettleDayInstitution >= 0 ? assetState.CitizenFrozenSettleDayInstitution : -1;
            // 旧口径汇总字段不存盘：读档后由三桶重算，避免出现"汇总 > 三桶之和"的僵尸冻结。
            asset.CitizenFrozenShares = asset.CitizenFrozenSharesRetail
                + asset.CitizenFrozenSharesAffluent
                + asset.CitizenFrozenSharesInstitution;
            asset.CitizenFrozenSettleDay = LatestTierSettleDay(asset);

            // 5% 持股锁定：锁定状态与到期日随存档往返（旧档缺失 ⇒ -1 / false ⇒ 不锁定）。
            asset.CitizenBlockHolderArmedRetail = assetState.CitizenBlockHolderArmedRetail;
            asset.CitizenBlockHolderArmedAffluent = assetState.CitizenBlockHolderArmedAffluent;
            asset.CitizenBlockHolderArmedInstitution = assetState.CitizenBlockHolderArmedInstitution;
            asset.CitizenBlockHolderLockUntilRetail =
                assetState.CitizenBlockHolderLockUntilRetail >= 0 ? assetState.CitizenBlockHolderLockUntilRetail : -1;
            asset.CitizenBlockHolderLockUntilAffluent =
                assetState.CitizenBlockHolderLockUntilAffluent >= 0 ? assetState.CitizenBlockHolderLockUntilAffluent : -1;
            asset.CitizenBlockHolderLockUntilInstitution =
                assetState.CitizenBlockHolderLockUntilInstitution >= 0 ? assetState.CitizenBlockHolderLockUntilInstitution : -1;

            // 恢复 K 线与日内高低，重载后图表可以接着画。
                asset.SessionHigh = Math.Max(0.1d, assetState.SessionHigh);
                asset.SessionLow = Math.Max(0.1d, assetState.SessionLow);
                asset.Candles.Clear();
                if (assetState.Candles != null)
                {
                    List<double> flat = assetState.Candles;
                    List<double> times = assetState.CandleTimes;
                    for (int bar = 0; bar + 4 < flat.Count; bar += 5)
                    {
                        Candle candle = new Candle();
                        // 旧存档没有时间戳（times 为空）⇒ 时间保持 0，
                        // 下一根新蜡烛会由 NextCandleTime 的单调保护接管，不会被并进旧蜡烛。
                        int barIndex = bar / 5;
                        candle.Time = times != null && barIndex < times.Count ? times[barIndex] : 0d;
                        candle.Open = flat[bar];
                        candle.High = flat[bar + 1];
                        candle.Low = flat[bar + 2];
                        candle.Close = flat[bar + 3];
                        candle.Volume = flat[bar + 4];
                        asset.Candles.Add(candle);
                    }
                }

                // 日线：与日内序列同一套扁平格式，单独恢复（日K / 周K 周期的数据源）。
                if (asset.DailyCandles == null)
                {
                    asset.DailyCandles = new List<Candle>();
                }
                else
                {
                    asset.DailyCandles.Clear();
                }

                if (assetState.DailyCandles != null)
                {
                    List<double> dailyFlat = assetState.DailyCandles;
                    List<double> dailyTimes = assetState.DailyCandleTimes;
                    for (int bar = 0; bar + 4 < dailyFlat.Count; bar += 5)
                    {
                        int barIndex = bar / 5;
                        Candle candle = new Candle();
                        candle.Time = dailyTimes != null && barIndex < dailyTimes.Count ? dailyTimes[barIndex] : 0d;
                        candle.Open = dailyFlat[bar];
                        candle.High = dailyFlat[bar + 1];
                        candle.Low = dailyFlat[bar + 2];
                        candle.Close = dailyFlat[bar + 3];
                        candle.Volume = dailyFlat[bar + 4];
                        asset.DailyCandles.Add(candle);
                    }
                }

                // 读档后时间戳的单调基线 = 最后一根已完成蜡烛（含日线），
                // 否则新蜡烛可能被判定为"时间没前进"而挤进上一根。
                asset.LastCandleTime = 0d;
                if (asset.Candles.Count > 0)
                {
                    asset.LastCandleTime = asset.Candles[asset.Candles.Count - 1].Time;
                }

                if (asset.DailyCandles.Count > 0
                    && asset.DailyCandles[asset.DailyCandles.Count - 1].Time > asset.LastCandleTime)
                {
                    asset.LastCandleTime = asset.DailyCandles[asset.DailyCandles.Count - 1].Time;
                }

                asset.FormingCandle = null;
                asset.CandleTicks = 0;

                // 恢复监管执行状态时把倍率夹回合法范围，并重新把现价夹进涨跌停区间。
                asset.PriceLimitRatio = assetState.PriceLimitRatio > 0d ? assetState.PriceLimitRatio : 1d;
                asset.Suspended = assetState.Suspended;
                asset.SuspendReason = assetState.SuspendReason == null ? string.Empty : assetState.SuspendReason;
                asset.Shares = assetState.Shares;
                // 契约 §二十四 v3.2：退市标记必须往返，否则读档后 `Shares = 0` 会被
                // EnsureShares 当成"旧档缺字段"重新反推 ⇒ 退市丢失。
                asset.Delisted = assetState.Delisted;

                // 风险警示与退市：状态 + 整理期进度往返（断言⑱）。
                // 旧档缺失 ⇒ RiskState = 0（Normal）、起始日 = 0 ⇒ 统一归一成 -1（"从未变更"）。
                asset.RiskState = NormalizeRiskState(assetState.RiskState);
                asset.RiskStateSinceDay = assetState.RiskStateSinceDay > 0 ? assetState.RiskStateSinceDay : -1;
                asset.RiskReason = assetState.RiskReason == null ? string.Empty : assetState.RiskReason;
                asset.RiskStreak = assetState.RiskStreak > 0 ? assetState.RiskStreak : 0;
                asset.DelistingStartDay = assetState.DelistingStartDay > 0 ? assetState.DelistingStartDay : -1;
                asset.DelistingDayIndex = assetState.DelistingDayIndex > 0 ? assetState.DelistingDayIndex : 0;
                asset.NoPriceLimit = assetState.NoPriceLimit;
                // ===== 新股上市（v0.5.5）：上市日 / 限售股 / 解除日往返（断言⑨）=====
                //
                // 旧档没有这些字段 ⇒ ListingDayIndex 保持声明的初始值 **-1**（= 非新股）
                // ⇒ 不会凭空获得 5 日无限制，也不会凭空多出限售股。
                // 限售股必须夹进 [0, 总股本]：坏档若写出"限售 > 总股本"，
                // 自由流通会被算成负数 ⇒ 换手率分母为 0（除零）。
                asset.ListingDayIndex = assetState.ListingDayIndex >= 0 ? assetState.ListingDayIndex : -1;
                if (asset.ListingDayIndex < 0)
                {
                    // 非新股：限售股一律归零（防止半截字段留下"幽灵限售"）。
                    asset.RestrictedShares = 0d;
                    asset.RestrictedSharesMajor = 0d;
                    asset.RestrictedSharesMinor = 0d;
                    asset.RestrictedReleaseDayMajor = -1;
                    asset.RestrictedReleaseDayMinor = -1;
                }
                else
                {
                    double major = assetState.RestrictedSharesMajor > 0d ? assetState.RestrictedSharesMajor : 0d;
                    double minor = assetState.RestrictedSharesMinor > 0d ? assetState.RestrictedSharesMinor : 0d;
                    double total = major + minor;
                    if (asset.Shares > 0d && total > asset.Shares)
                    {
                        double scale = asset.Shares / total;
                        major = Math.Floor(major * scale);
                        minor = Math.Floor(minor * scale);
                        total = major + minor;
                    }

                    asset.RestrictedSharesMajor = major;
                    asset.RestrictedSharesMinor = minor;
                    // 总量以两档之和为准（单一事实来源），避免"总量与分档对不上"的坏档。
                    asset.RestrictedShares = total;
                    // 解除日缺失（半截存档 / 手改）⇒ 按上市日重建，绝不留 -1 让"永远不解禁"。
                    asset.RestrictedReleaseDayMajor = assetState.RestrictedReleaseDayMajor >= 0
                        ? assetState.RestrictedReleaseDayMajor
                        : ListingRules.MajorReleaseDay(asset.ListingDayIndex);
                    asset.RestrictedReleaseDayMinor = assetState.RestrictedReleaseDayMinor >= 0
                        ? assetState.RestrictedReleaseDayMinor
                        : ListingRules.MinorReleaseDay(asset.ListingDayIndex);
                }

                asset.ListingNotice = assetState.ListingNotice == null
                    ? string.Empty
                    : assetState.ListingNotice;
                // ===== 股本事件（增发 / 回购注销）：增发限售 / 解除日 / 公告往返（断言⑬）=====
                //
                // ⚠️ 关键：增发限售是 `RestrictedShares` 的**组成部分**，而上面「非新股 ⇒ 限售归零」
                // 那一段只处理上市的两档（Major / Minor），因此这里必须把它**并回**总量，
                // 否则读档后增发限售凭空消失 ⇒ 自由流通变大、可买量变大（比"少一批股票"更严重：
                // 玩家会以为自己读档后突然多了购买力）。
                asset.CapitalLockedShares = assetState.CapitalLockedShares > 0d
                    ? assetState.CapitalLockedShares
                    : 0d;
                asset.CapitalLockUntilDay = assetState.CapitalLockUntilDay >= 0
                    ? assetState.CapitalLockUntilDay
                    : -1;
                asset.CapitalActionNotice = assetState.CapitalActionNotice == null
                    ? string.Empty
                    : assetState.CapitalActionNotice;
                if (asset.CapitalLockedShares > 0d)
                {
                    // 坏档夹取：限售总量不得超过总股本（否则自由流通会被算成负数）。
                    double restrictedWithCapital = asset.RestrictedShares + asset.CapitalLockedShares;
                    if (asset.Shares > 0d && restrictedWithCapital > asset.Shares)
                    {
                        asset.CapitalLockedShares = Math.Max(0d, asset.CapitalLockedShares - (restrictedWithCapital - asset.Shares));
                        restrictedWithCapital = asset.RestrictedShares + asset.CapitalLockedShares;
                    }

                    asset.RestrictedShares = restrictedWithCapital;
                }
                // 资金流 / 每拍平均成交量历史**不进存档** ⇒ 读档后从空重建（与 panic 记忆同口径）。
                asset.RiskDailyFlowRatios = new List<double>();
                asset.RiskDailyAvgVolumes = new List<double>();
                asset.RiskFlowTodayNotional = 0d;
                asset.RiskVolumeTodaySum = 0d;
                asset.RiskVolumeTodayTicks = 0;
                asset.RiskPanicImpulse = 0d;
                asset.RiskHerdImpulse = 0d;
                // 异动冲击同理不进存档（与上面两条 panic 记忆同口径）：读档后从 0 开始，
                // 规则状态（等级 / 停牌日 / 公告）另由 ExchangeStateData.AbnormalMoves 恢复。
                asset.AbnormalPanicImpulse = 0d;
                asset.AbnormalHerdImpulse = 0d;
                asset.AbnormalHaltActive = false;
                asset.AbnormalRetailSelloff = 0d;
                asset.CitizenHoldingValueRetail = -1d;
                asset.CitizenHoldingValueAffluent = -1d;
                asset.CitizenHoldingValueInstitution = -1d;
                asset.EventImpact = assetState.EventImpact;
                asset.IsLocalListing = assetState.IsLocalListing;
                asset.ClampPriceToLimit(m_DefaultPriceLimit);
            }

            // 契约 §三十七 v1.0：价格已全部恢复 ⇒ 用恢复后的价格重算一次点位 / 涨跌家数 / 成交额，
            // 让快照里的指数与个股报价**当场一致**（不必等下一个 tick）。
            // newDay = false ⇒ 绝不改写刚恢复的昨收 ✓。
            // 重算会往走势历史里追加一个采样点，而"读档"本身不是一个行情 tick ⇒ 结束后把它还原，
            // 保证"往返后历史长度不变"且最后一个采样点仍等于当前点位。
            List<double> restoredHistory = new List<double>(m_IndexHistory);
            bool legacyPreviousClose = state.IndexPreviousClose <= 0.0001d;
            // 指数权重口径 v0.6.0：读档后没有"上一拍的数量表"⇒ 先清空连续性状态，
            // 第一拍走 `m_IndexPrevValueTotal <= 0` 分支：**保持存档点位**，除数按当前
            // 自由流通市值反解 ⇒ 读档瞬间与之后每一拍都不会跳变（断言⑧）。
            // 这条路径同时覆盖"旧档里僵尸标的仍被算作成分股"与"旧档股本为 0、由 EnsureShares
            // 反推为正"两种历史遗留：前者点位按存档值重算后逐位一致，后者由除数吸收（Δ = 0）。
            ResetIndexContinuity();
            m_IndexConstituentIds.Clear();
            ComputeMarketIndex(false);
            if (legacyPreviousClose)
            {
                // 旧档没有昨收 ⇒ 用读档瞬间的点位对齐，避免把"离基期 1000 的距离"报成当日涨跌幅。
                m_IndexPreviousClose = m_IndexValue;
                m_IndexSessionOpen = m_IndexValue;
            }

            m_IndexHistory.Clear();
            for (int i = 0; i < restoredHistory.Count; i++)
            {
                m_IndexHistory.Add(restoredHistory[i]);
            }

            // 期货指数：价格已全部恢复 ⇒ 用恢复后的价格重算一次点位（newDay = false，绝不改昨收），
            // 并把"读档"这一次重算多出来的采样点还原，保证往返后历史长度不变（与股票指数同款）。
            List<double> restoredFuturesHistory = m_FuturesIndex.CopyHistory();
            m_FuturesIndex.Tick(m_Assets, false);
            m_FuturesIndex.ReplaceHistory(restoredFuturesHistory);
        }

        /// <summary>更新本交易日的最高/最低价。</summary>
        private static void UpdateSessionRange(MarketAsset asset)
        {
            if (asset.SessionHigh <= 0d || asset.Price > asset.SessionHigh)
            {
                asset.SessionHigh = asset.Price;
            }

            if (asset.SessionLow <= 0d || asset.Price < asset.SessionLow)
            {
                asset.SessionLow = asset.Price;
            }
        }

        /// <summary>
        /// 用当前报价推进**日内**蜡烛：**按游戏时间分桶** —— 同一时间桶（<see cref="kCandleMinutes"/> 分钟）
        /// 内的 tick 聚合成一根，跨桶立刻收成一根并开新桶；
        /// 正在形成中的那根会持续刷新收盘价与最高/最低，因此图表随每个 tick 刷新。
        ///
        /// 旧实现是"数够 3 个 tick 收一根"，与真实时间无关：跨日不收线、休市跳空看不出来、
        /// 也无法给界面提供时间戳（多周期重采样因此无从谈起）。
        /// </summary>
        private void UpdateCandle(MarketAsset asset)
        {
            if (asset.Candles == null)
            {
                asset.Candles = new List<Candle>();
            }

            double time = NextCandleTime(asset);
            double bucket = BucketStart(time);
            Candle candle = asset.FormingCandle;

            if (candle != null && candle.Time == bucket)
            {
                // 同一时间桶：并入已形成中的那根。
                candle.Close = asset.Price;
                if (asset.Price > candle.High)
                {
                    candle.High = asset.Price;
                }

                if (asset.Price < candle.Low)
                {
                    candle.Low = asset.Price;
                }

                candle.Volume += asset.Volume;
                asset.CandleTicks += 1;
                UpdateDailyCandle(asset, time);
                return;
            }

            if (candle != null)
            {
                asset.Candles.Add(candle);
                while (asset.Candles.Count > kMaxCandles)
                {
                    asset.Candles.RemoveAt(0);
                }
            }

            Candle fresh = new Candle();
            fresh.Time = bucket;
            fresh.Open = asset.Price;
            fresh.High = asset.Price;
            fresh.Low = asset.Price;
            fresh.Close = asset.Price;
            fresh.Volume = asset.Volume;
            asset.FormingCandle = fresh;
            asset.CandleTicks = 1;
            UpdateDailyCandle(asset, time);
        }

        /// <summary>
        /// 推进**日线**：跨游戏日就收一根新的日线蜡烛，同一天内只刷新收/高/低/量与最高/最低。
        ///
        /// 日线单独存一份而不是靠日内序列聚合：日内一根 = 5 游戏分钟，一天 288 根，
        /// 靠 240 根上限的日内序列永远聚不出第二根日线（这正是"日K/周K 和分时长得一样"的根源）。
        /// 日线时间戳取当日 00:00（DayIndex × 1440），界面因此能画出真实日期轴并按 7 日聚成周线。
        /// </summary>
        private static void UpdateDailyCandle(MarketAsset asset, double time)
        {
            if (asset.DailyCandles == null)
            {
                asset.DailyCandles = new List<Candle>();
            }

            double dayStart = DayStart(time);
            Candle today = asset.DailyCandles.Count > 0
                ? asset.DailyCandles[asset.DailyCandles.Count - 1]
                : null;

            if (today == null || today.Time != dayStart)
            {
                Candle fresh = new Candle();
                fresh.Time = dayStart;
                fresh.Open = asset.Price;
                fresh.High = asset.Price;
                fresh.Low = asset.Price;
                fresh.Close = asset.Price;
                fresh.Volume = asset.Volume;
                asset.DailyCandles.Add(fresh);
                while (asset.DailyCandles.Count > kMaxDailyCandles)
                {
                    asset.DailyCandles.RemoveAt(0);
                }

                return;
            }

            today.Close = asset.Price;
            if (asset.Price > today.High)
            {
                today.High = asset.Price;
            }

            if (asset.Price < today.Low)
            {
                today.Low = asset.Price;
            }

            today.Volume += asset.Volume;
        }

        /// <summary>
        /// 算出本 tick 蜡烛的时间戳（单位：游戏分钟，绝对时间 = DayIndex × 1440 + 当天分钟数）。
        ///
        /// 有游戏时钟时用它（<see cref="SetMinuteOfDay"/> 每 tick 推入）；
        /// 没有时钟（纯领域测试 / 时钟未就绪）时在上一根之后按兜底步长递推。
        /// 两种路径都保证时间戳**严格大于**上一根 —— 否则界面按时间分桶会把相邻两根并成一根，
        /// 出现"重复/空蜡烛"。
        /// </summary>
        private double NextCandleTime(MarketAsset asset)
        {
            double time = m_DayIndex * (double)kMinutesPerDay + (m_HasMinuteOfDay ? m_MinuteOfDay : 0);
            if (time <= asset.LastCandleTime)
            {
                time = asset.LastCandleTime + kFallbackCandleStepMinutes;
            }

            asset.LastCandleTime = time;
            return time;
        }

        /// <summary>把时刻向下取整到日内时间桶起点（kCandleMinutes 的整数倍）。</summary>
        private static double BucketStart(double time)
        {
            return Math.Floor(time / kCandleMinutes) * kCandleMinutes;
        }

        /// <summary>把时刻向下取整到当天 00:00。</summary>
        private static double DayStart(double time)
        {
            return Math.Floor(time / kMinutesPerDay) * kMinutesPerDay;
        }

        /// <summary>
        /// 把已完成蜡烛与正在形成中的蜡烛导出为扁平数组（每 5 个数字一根：开/高/低/收/量）。
        /// </summary>
        public static void WriteFlatCandles(MarketAsset asset, List<double> target)
        {
            target.Clear();
            if (asset == null)
            {
                return;
            }

            for (int i = 0; i < asset.Candles.Count; i++)
            {
                AppendCandle(asset.Candles[i], target);
            }

            if (asset.FormingCandle != null)
            {
                AppendCandle(asset.FormingCandle, target);
            }
        }

        /// <summary>
        /// 与 <see cref="WriteFlatCandles"/> **一一对应**的时刻数组（一根蜡烛一个数，游戏分钟）。
        /// 界面靠它做真实的多周期重采样与时间轴刻度。
        /// </summary>
        public static void WriteCandleTimes(MarketAsset asset, List<double> target)
        {
            target.Clear();
            if (asset == null)
            {
                return;
            }

            for (int i = 0; i < asset.Candles.Count; i++)
            {
                target.Add(asset.Candles[i].Time);
            }

            if (asset.FormingCandle != null)
            {
                target.Add(asset.FormingCandle.Time);
            }
        }

        /// <summary>日线（每游戏日一根，含"今天"这根正在形成的）导出为扁平数组。</summary>
        public static void WriteDailyCandles(MarketAsset asset, List<double> target)
        {
            target.Clear();
            if (asset == null || asset.DailyCandles == null)
            {
                return;
            }

            for (int i = 0; i < asset.DailyCandles.Count; i++)
            {
                AppendCandle(asset.DailyCandles[i], target);
            }
        }

        /// <summary>与 <see cref="WriteDailyCandles"/> 一一对应的时刻数组（当日 00:00，游戏分钟）。</summary>
        public void ReadCompletedDailyVolumes(MarketAsset asset, int maxDays, List<double> target)
        {
            if (target == null)
            {
                return;
            }

            target.Clear();
            if (asset == null || asset.DailyCandles == null || maxDays <= 0)
            {
                return;
            }

            // "已完成"的日线蜡烛 = 时间戳严格早于**当前游戏日**起点的那一根。
            // 日结在游戏日切换的第一拍运行，因此最后一根蜡烛是"今天刚开始"的半根，
            // 它的 Volume 只是 1 拍的量 —— 把它算进"3 日累计换手"会严重低估。
            double currentDayStart = m_DayIndex * (double)kMinutesPerDay;
            for (int i = asset.DailyCandles.Count - 1; i >= 0 && target.Count < maxDays; i--)
            {
                Candle candle = asset.DailyCandles[i];
                if (candle == null || candle.Time >= currentDayStart)
                {
                    continue;
                }

                target.Add(candle.Volume);
            }

            // 上面是"新 → 旧"，翻成与规则文件一致的"旧 → 新"。
            target.Reverse();
        }

        /// <summary>与 <see cref="WriteDailyCandles"/> 一一对应的时刻数组（当日 00:00，游戏分钟）。</summary>
        public static void WriteDailyCandleTimes(MarketAsset asset, List<double> target)
        {
            target.Clear();
            if (asset == null || asset.DailyCandles == null)
            {
                return;
            }

            for (int i = 0; i < asset.DailyCandles.Count; i++)
            {
                target.Add(asset.DailyCandles[i].Time);
            }
        }

        /// <summary>只导出已完成的蜡烛，用于存档（未完成的那根读档后重新累积）。</summary>
        public static void WriteCompletedCandles(MarketAsset asset, List<double> target)
        {
            target.Clear();
            if (asset == null)
            {
                return;
            }

            for (int i = 0; i < asset.Candles.Count; i++)
            {
                AppendCandle(asset.Candles[i], target);
            }
        }

        /// <summary>只导出已完成蜡烛的时刻，用于存档（与 <see cref="WriteCompletedCandles"/> 配对）。</summary>
        public static void WriteCompletedCandleTimes(MarketAsset asset, List<double> target)
        {
            target.Clear();
            if (asset == null)
            {
                return;
            }

            for (int i = 0; i < asset.Candles.Count; i++)
            {
                target.Add(asset.Candles[i].Time);
            }
        }

        private static void AppendCandle(Candle candle, List<double> target)
        {
            target.Add(candle.Open);
            target.Add(candle.High);
            target.Add(candle.Low);
            target.Add(candle.Close);
            target.Add(candle.Volume);
        }

        private void CreateDefaultMarket()
        {
            // ============================================================
            // 股票阵容完全对应《城市：天际线》Financial Districts 的
            // 证券交易所投资列表（13 支 CS1 具名股票 + 移植新增的「教育基金」），
            // 行情驱动与解锁条件均取自 CS1。
            // ============================================================

            // 雀航航空：解锁需机场每周客运量 ≥ 30，行情随机场运营状况波动。
            AddStock("CHIRPAIR", "CPA", "ChirpAir", "雀航航空", 46d, 0.052d,
                UnlockKind.AirPassengers, 30d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.AirPassengers, 1.00d),
                new FactorWeight(MarketFactor.Tourism, 0.35d),
                new FactorWeight(MarketFactor.FiscalBalance, 0.15d)
            });

            // 雀币：证券交易所 3 级解锁。CS1 原文“它到底做什么？没人知道……”。
            AddStock("CRYPTO", "CCP", "ChirperCrypto", "雀币", 12d, 0.115d,
                UnlockKind.ExchangeLevel, 3d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.Seasonality, 0.60d),
                new FactorWeight(MarketFactor.FiscalBalance, 0.25d),
                new FactorWeight(MarketFactor.HouseholdWealth, 0.20d)
            });

            // 雀悦邮轮：解锁需邮轮每周客运量 ≥ 50。
            AddStock("CRUISE", "CCR", "Chirpy Cruises", "雀悦邮轮", 58d, 0.055d,
                UnlockKind.CruisePassengers, 50d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.CruisePassengers, 1.00d),
                new FactorWeight(MarketFactor.Tourism, 0.40d),
                new FactorWeight(MarketFactor.CommercialIncome, 0.20d)
            });

            // 殡葬服务基金：解锁需 ≥ 3 座殡葬设施；医疗投入越高，基金越低迷。
            AddStock("DEATHCARE", "DCF", "Deathcare Service Fund", "殡葬服务基金", 33d, 0.038d,
                UnlockKind.DeathcareBuildings, 3d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.HealthLevel, -0.90d),
                new FactorWeight(MarketFactor.DeathcareLoad, 0.60d)
            });

            // 农业产业：随农业产业表现波动。
            AddStock("FARMING", "FRM", "Farming Industry", "农业产业", 27d, 0.048d,
                UnlockKind.None, 0d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.FarmingIndustry, 1.00d),
                new FactorWeight(MarketFactor.HouseholdWealth, 0.30d),
                new FactorWeight(MarketFactor.PopulationGrowth, 0.20d)
            });

            // 林业产业：CS1 解锁需 ≥ 200 格林业产业（此处等价为 12 座林业产业建筑）。
            AddStock("FORESTRY", "FOR", "Forestry Industry", "林业产业", 31d, 0.050d,
                UnlockKind.ForestryIndustry, UnlockRules.IndustryBuildingThreshold, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.ForestryIndustry, 1.00d),
                new FactorWeight(MarketFactor.Trade, 0.30d)
            });

            // 通用工业：随工业区规模波动。
            AddStock("INDUSTRY", "IND", "Generic Industry", "通用工业", 39d, 0.055d,
                UnlockKind.None, 0d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.IndustrialIncome, 1.00d),
                new FactorWeight(MarketFactor.Trade, 0.40d),
                new FactorWeight(MarketFactor.Unemployment, -0.40d)
            });

            // 油腻汽油公司：随地图上的汽车数量波动。
            AddStock("GASOLINE", "GSL", "Greasy Gasoline Inc.", "油腻汽油公司", 22d, 0.047d,
                UnlockKind.None, 0d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.CarCount, 1.00d),
                new FactorWeight(MarketFactor.HouseholdWealth, 0.30d)
            });

            // 医疗服务基金：医疗投入越高，基金越强劲（与殡葬服务基金方向相反）。
            AddStock("HEALTHCARE", "HCF", "Healthcare Service Fund", "医疗服务基金", 37d, 0.040d,
                UnlockKind.None, 0d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.HealthLevel, 0.90d),
                new FactorWeight(MarketFactor.PopulationGrowth, 0.30d)
            });

            // 教育基金：与医疗服务基金同属服务型基金，随城市教育投入上升。
            AddStock("EDUCATION", "EDF", "Education Service Fund", "教育基金", 41d, 0.036d,
                UnlockKind.None, 0d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.EducationLevel, 0.95d),
                new FactorWeight(MarketFactor.PopulationGrowth, 0.25d)
            });

            // 石油产业：CS1 解锁需 ≥ 200 格石油产业。
            AddStock("OILIND", "OIL", "Oil Industry", "石油产业", 64d, 0.070d,
                UnlockKind.OilIndustry, UnlockRules.IndustryBuildingThreshold, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.OilIndustry, 1.00d),
                new FactorWeight(MarketFactor.Trade, 0.35d)
            });

            // 矿石产业：CS1 解锁需 ≥ 200 格矿石产业。
            AddStock("OREIND", "ORE", "Ore Industry", "矿石产业", 53d, 0.066d,
                UnlockKind.OreIndustry, UnlockRules.IndustryBuildingThreshold, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.OreIndustry, 1.00d),
                new FactorWeight(MarketFactor.IndustrialIncome, 0.30d)
            });

            // 非常合法公司：随犯罪率波动。
            AddStock("LEGIT", "VLC", "The Very Legit Company", "非常合法公司", 18d, 0.080d,
                UnlockKind.None, 0d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.CrimeRate, 1.00d),
                new FactorWeight(MarketFactor.CommercialIncome, 0.20d)
            });

            // 交通果冻物流：随城市交通流量波动。
            AddStock("JELLY", "TJL", "Traffic Jelly Logistics", "交通果冻物流", 44d, 0.058d,
                UnlockKind.None, 0d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.TrafficFlow, 1.00d),
                new FactorWeight(MarketFactor.Trade, 0.50d)
            });

            AddFutures("OIL", "OIL", "Crude Oil Futures", "原油期货", 760d, 0.075d, 10d, 0.20d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.IndustrialIncome, 0.85d),
                new FactorWeight(MarketFactor.Trade, 0.40d),
                new FactorWeight(MarketFactor.FiscalBalance, -0.20d)
            });
            AddFutures("METAL", "METAL", "Industrial Metal Futures", "金属期货", 1040d, 0.071d, 10d, 0.22d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.IndustrialIncome, 0.95d),
                new FactorWeight(MarketFactor.Trade, 0.35d),
                new FactorWeight(MarketFactor.PopulationGrowth, 0.20d)
            });
            AddFutures("GRAIN", "GRAIN", "Grain Futures", "粮食期货", 320d, 0.058d, 10d, 0.17d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.PopulationGrowth, 0.70d),
                new FactorWeight(MarketFactor.HouseholdWealth, 0.30d),
                new FactorWeight(MarketFactor.Tourism, 0.12d)
            });
            AddFutures("TIMBER", "TIMBER", "Timber Futures", "木材期货", 410d, 0.063d, 10d, 0.18d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.PopulationGrowth, 0.80d),
                new FactorWeight(MarketFactor.HouseholdWealth, 0.25d),
                new FactorWeight(MarketFactor.CommercialIncome, 0.20d)
            });
            AddFutures("ELEC", "ELEC", "Electricity Futures", "电力期货", 92d, 0.066d, 10d, 0.19d, new FactorWeight[]
            {
                new FactorWeight(MarketFactor.PopulationGrowth, 0.55d),
                new FactorWeight(MarketFactor.IndustrialIncome, 0.65d),
                new FactorWeight(MarketFactor.FiscalBalance, -0.15d)
            });
            // 契约 §十 v1.4 修正：给股票标注**行业板块**（与"上市板"是两个维度）。
            AssignSectors();
        }

        /// <summary>
        /// 给每只**股票**标注**行业板块**（契约 §十 v1.4 修正）。只在新标的创建后调用一次；
        /// </summary>
        private void AssignSectors()
        {
            for (int i = 0; i < m_Assets.Count; i++)
            {
                MarketAsset asset = m_Assets[i];
                if (asset == null || asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                switch (asset.Id)
                {
                    // 上游/制造：原料与生产
                    case "FARMING":
                    case "FORESTRY":
                    case "INDUSTRY":
                    case "GASOLINE":
                    case "OILIND":
                    case "OREIND":
                        asset.Sector = "Industry";
                        break;

                    // 商业/旅游/物流：终端商业活动
                    case "CRUISE":
                    case "CHIRPAIR":
                    case "JELLY":
                        asset.Sector = "Commerce";
                        break;

                    // 公共服务：医疗/教育/殡葬/合规
                    case "HEALTHCARE":
                    case "EDUCATION":
                    case "DEATHCARE":
                    case "LEGIT":
                        asset.Sector = "Services";
                        break;

                    // 金融
                    case "CRYPTO":
                        asset.Sector = "Finance";
                        break;

                    default:
                        break;
                }
            }
        }

        private void AddStock(
            string id,
            string symbol,
            string englishName,
            string chineseName,
            double price,
            double volatility,
            UnlockKind unlock,
            double unlockThreshold,
            FactorWeight[] factors)
        {
            MarketAsset asset = new MarketAsset();
            asset.Id = id;
            asset.Symbol = symbol;
            asset.DisplayNameEn = englishName;
            asset.DisplayNameZh = chineseName;
            asset.Kind = AssetKind.Stock;
            asset.Price = price;
            asset.BasePrice = price;
            asset.PreviousClose = price;
            asset.SessionOpen = price;
            asset.FairValue = price;
            asset.Volume = 120000d;
            asset.OpenInterest = 0d;
            asset.Volatility = volatility;
            asset.Multiplier = 1d;
            asset.MarginRate = 1d;
            asset.Spread = 0.0028d;
            asset.ExpiryDay = 0;
            // 市场深度：股票按「价格 × 参考成交量 × 1.6」估算，
            // 约 900 万名义金额推动 1%，大额订单会明显推动行情。
            asset.Depth = Math.Max(100000d, price * 120000d * 1.6d);
            asset.Factors = new List<FactorWeight>(factors);
            asset.Unlock = unlock;
            asset.UnlockThreshold = unlockThreshold;
            asset.UnlockDescriptionZh = UnlockRules.Describe(unlock, unlockThreshold);
            asset.UnlockDescriptionEn = asset.UnlockDescriptionZh;
            // 无解锁条件的股票一开始就可以交易；有条件的等城市满足要求后开放。
            asset.Unlocked = unlock == UnlockKind.None;
            m_Assets.Add(asset);
        }

        private void AddFutures(string id, string symbol, string englishName, string chineseName, double price, double volatility, double multiplier, double marginRate, FactorWeight[] factors)
        {
            MarketAsset asset = new MarketAsset();
            asset.Id = id;
            asset.Symbol = symbol;
            asset.DisplayNameEn = englishName;
            asset.DisplayNameZh = chineseName;
            asset.Kind = AssetKind.Futures;
            asset.Price = price;
            asset.BasePrice = price;
            asset.PreviousClose = price;
            asset.SessionOpen = price;
            asset.FairValue = price;
            asset.Volume = 16000d;
            asset.OpenInterest = 9000d;
            asset.Volatility = volatility;
            asset.Multiplier = multiplier;
            asset.MarginRate = marginRate;
            asset.Spread = 0.0048d;
            asset.ExpiryDay = 30 + m_Assets.Count * 7;
            // 期货的深度按合约乘数计入，否则一手就动辄数万名义金额、
            // 会让期货几乎无法被玩家资金推动。
            asset.Depth = Math.Max(100000d, price * multiplier * 900d * 1.6d);
            asset.Factors = new List<FactorWeight>(factors);
            // 期货不属于 CS1 股票系统，始终保持可交易。
            asset.Unlock = UnlockKind.None;
            asset.UnlockDescriptionZh = "已开放交易";
            asset.UnlockDescriptionEn = "Trading open";
            asset.Unlocked = true;
            m_Assets.Add(asset);
        }

        // ===== 本地公司上市（由 ExchangeStore.RegisterListedCompany 调用）=====

        /// <summary>
        /// 本地上市标的的资产 id。用稳定的公司 id 推导，保证读档与重复申请都能命中同一标的。
        /// </summary>
        public static string BuildListedAssetId(string companyId)
        {
            return "LC_" + (companyId ?? string.Empty);
        }

        /// <summary>
        /// 把一家本地公司作为新股票加入市场。
        ///
        /// 新标的会**真正进入市场**：出现在快照 assets、可交易、按正常行情引擎滚动 K 线，
        /// 并且**按市场深度计入大盘指数成分股**（<see cref="RebaseIndexForNewConstituent"/>
        /// 会同时调整基期除数，确保加入当日指数不跳变）。
        /// 对已存在的 assetId 返回 false（幂等）。
        /// </summary>
        public bool AddListedAsset(
            string assetId,
            string symbol,
            string nameZh,
            string nameEn,
            string companyId,
            double price,
            double depth,
            double volatility)
        {
            if (string.IsNullOrEmpty(assetId) || FindAsset(assetId) != null)
            {
                return false;
            }

            double basePrice = price > 0.0001d ? price : 1d;
            double listingVolatility = volatility > 0.0001d ? volatility : 0.04d;
            // 市场深度未提供（<= 0）时按内置股票的估算口径兜底，避免新标的无法定价。
            double listingDepth = depth > 1000d ? depth : Math.Max(100000d, basePrice * 120000d * 1.6d);

            MarketAsset asset = new MarketAsset();
            asset.Id = assetId;
            asset.Symbol = string.IsNullOrEmpty(symbol) ? assetId : symbol;
            asset.DisplayNameEn = string.IsNullOrEmpty(nameEn) ? asset.Symbol : nameEn;
            asset.DisplayNameZh = string.IsNullOrEmpty(nameZh) ? asset.Symbol : nameZh;
            asset.Kind = AssetKind.Stock;
            asset.Price = basePrice;
            asset.BasePrice = basePrice;
            asset.PreviousClose = basePrice;
            asset.SessionOpen = basePrice;
            asset.SessionHigh = basePrice;
            asset.SessionLow = basePrice;
            asset.FairValue = basePrice;
            asset.Volume = 8000d;
            asset.OpenInterest = 0d;
            asset.Volatility = listingVolatility;
            asset.Multiplier = 1d;
            asset.MarginRate = 1d;
            asset.Spread = 0.0040d;
            asset.ExpiryDay = 0;
            asset.Depth = listingDepth;
            asset.EffectiveDepth = listingDepth;
            // 契约 §九 v1.3：**本地公司上市的总股本由公司规模派生** ——
            // 深度（listingDepth）已经按公司规模/建议发行价推导，因此
            // Depth / (BasePrice × 系数) 得到的股本天然随规模增长，
            // 保证新上市公司的市值不夸张、且与内置标的同一量纲。
            EnsureShares(asset, 0.02d);
            // ===== 新股上市（v0.5.5，参照 A 股）：记下上市日 + 切出限售股 =====
            //
            // ⚠️ 两件事必须在**加入市场之前**做完，否则上市首日的那一拍按"老标的"跑：
            //   ① 上市日 ⇒ 前 5 个游戏日不设涨跌幅（由 ExchangeStore.SyncRiskPriceLimit 落地）；
            //   ② 限售股 ⇒ 从可分配股本里扣掉 70%（不分配给市民 / 机构，玩家也买不到）。
            // 读档路径会由 ImportState 覆盖这两个值（RestoreListedAsset → ImportState），
            // 因此"重新上市"不会把上市日刷新成今天。
            ApplyListingState(asset, m_DayIndex);
            asset.Factors = new List<FactorWeight>
            {
                new FactorWeight(MarketFactor.HouseholdWealth, 0.55d),
                new FactorWeight(MarketFactor.CommercialIncome, 0.45d),
                new FactorWeight(MarketFactor.PopulationGrowth, 0.30d)
            };
            asset.Unlock = UnlockKind.None;
            asset.UnlockThreshold = 0d;
            asset.UnlockDescriptionZh = "已开放交易";
            asset.UnlockDescriptionEn = "Trading open";
            asset.Unlocked = true;
            asset.IsLocalListing = true;
            asset.ListedCompanyId = companyId ?? string.Empty;
            // 本地公司按科创创业板挂牌：涨跌停 ±20%。
            asset.Board = Board.GrowthBoard;
            asset.PriceLimitRatio = BoardRules.LimitRatio(Board.GrowthBoard);
            asset.ClampPriceToLimit(m_DefaultPriceLimit);
            m_Assets.Add(asset);

            // 计入指数成分股，并按新成分调整基期除数（加入当日指数不跳变）。
            RebaseIndexForNewConstituent();
            m_StatusMessage = asset.Symbol + " listed on the exchange";
            return true;
        }

        /// <summary>
        /// **落地"新股上市"状态**（上市日 + 两档限售股 + 解除日 + 首日公告）。
        ///
        /// 纯写入，不做判定、不碰价格：涨跌幅的落地在 <c>ExchangeStore.SyncRiskPriceLimit</c>，
        /// 解禁在 <c>ExchangeStore.SettleListings</c>。
        ///
        /// 为什么限售比例按**总股本**切（落地方案 B）：本模组没有"控股股东持仓"的概念
        ///（只有玩家的 Position 与市民/机构三桶聚合），所以把 70% 股本标成限售股、
        /// **不分配给任何人** —— 结构上谁也卖不掉，到期再释放为自由流通。
        /// </summary>
        public static void ApplyListingState(MarketAsset asset, int listingDay)
        {
            if (asset == null)
            {
                return;
            }

            int day = listingDay < 0 ? 0 : listingDay;
            asset.ListingDayIndex = day;
            double restrictedMajor;
            double restrictedMinor;
            ListingRules.SplitRestrictedShares(asset.Shares, out restrictedMajor, out restrictedMinor);
            asset.RestrictedSharesMajor = restrictedMajor;
            asset.RestrictedSharesMinor = restrictedMinor;
            asset.RestrictedShares = restrictedMajor + restrictedMinor;
            // 解除日显式存盘（不每次从上市日重算）：万一以后调整阈值常量，
            // 老存档的"第 D 天解禁"仍然按它上市时承诺的那一天执行。
            asset.RestrictedReleaseDayMajor = ListingRules.MajorReleaseDay(day);
            asset.RestrictedReleaseDayMinor = ListingRules.MinorReleaseDay(day);
            asset.ListingNotice = string.Format(
                "新股上市：前 {0} 个游戏日不设涨跌幅限制；限售股 {1:0.##} 万股（占总股本 {2:0.##}%），"
                    + "大额档第 {3} 天解禁、小额档第 {4} 天解禁",
                ListingRules.NoPriceLimitDays,
                asset.RestrictedShares / 10000d,
                asset.RestrictedPercent(),
                asset.RestrictedReleaseDayMajor,
                asset.RestrictedReleaseDayMinor);
        }

        /// <summary>读档时恢复本地上市标的。必须先于 <see cref="ImportState"/> 调用。</summary>
        public bool RestoreListedAsset(ListedCompanyStateData state)
        {
            if (state == null)
            {
                return false;
            }

            string assetId = string.IsNullOrEmpty(state.AssetId)
                ? BuildListedAssetId(state.CompanyId)
                : state.AssetId;
            return AddListedAsset(
                assetId,
                state.Symbol,
                state.NameZh,
                state.NameEn,
                state.CompanyId,
                state.Price,
                state.Depth,
                state.Volatility);
        }

        /// <summary>把城市数据折算成各因子评分（**纯函数**：只读 metrics，绝不读价格 ⇒ 不会形成正反馈）。</summary>
        /// <summary>**为测试/诊断暴露**（测试与领域层编译进同一程序集，故用 internal 最小暴露）。
        /// 纯函数：只读 CityMetrics，绝不读价格 ⇒ 不会形成正反馈。</summary>
        /// <summary>
        /// **水平（level）分量**（契约 §十二 v2.0）：把"绝对值/人均量"归一到 [-1,1]。
        /// 存在理由：纯变化率因子在城市平稳时恒 0 ⇒ 市场完全不随城市波动（玩家反馈"接通了但不生效"）。
        /// 参考值（referencePerCapita）是经验标定，写在调用处并附注释。
        /// </summary>
        private static double LevelScore(double numerator, double population, double referencePerCapita)
        {
            if (population <= 1d || referencePerCapita <= 0.0000001d)
            {
                return 0d;
            }

            double perCapita = Math.Max(0d, numerator) / population;
            return Clamp(perCapita / referencePerCapita * 2d - 1d, -1d, 1d);
        }

        /// <summary>变化率分量与水平分量对半混合（出口仍由统一 clamp 夹到 ±1）。</summary>
        private static double BlendLevel(double deltaScore, double levelScore)
        {
            return Clamp(deltaScore * 0.5d + levelScore * 0.5d, -1d, 1d);
        }

        internal Dictionary<MarketFactor, double> CalculateFactorScores(CityMetrics current)
        {
            Dictionary<MarketFactor, double> result = new Dictionary<MarketFactor, double>();
            CityMetrics previous = m_PreviousMetrics;

            result[MarketFactor.PopulationGrowth] = previous == null
                ? Clamp((current.Population - 1000d) / 50000d, -1d, 1d)
                : ChangeScore(current.Population, previous.Population, 1800d);
            result[MarketFactor.Unemployment] = previous == null
                ? Clamp((0.08d - current.UnemploymentRate) * 30d, -2d, 2d)
                : Clamp((previous.UnemploymentRate - current.UnemploymentRate) * 120d, -2d, 2d);
            result[MarketFactor.HouseholdWealth] = previous == null
                ? ChangeScore(current.HouseholdWealth, 12000d, 18d)
                : ChangeScore(current.HouseholdWealth, previous.HouseholdWealth, 18d);
            result[MarketFactor.CommercialIncome] = previous == null
                ? ChangeScore(current.CommercialTaxableIncome, 18000d, 22d)
                : ChangeScore(current.CommercialTaxableIncome, previous.CommercialTaxableIncome, 22d);
            result[MarketFactor.IndustrialIncome] = previous == null
                ? ChangeScore(current.IndustrialTaxableIncome, 18000d, 22d)
                : ChangeScore(current.IndustrialTaxableIncome, previous.IndustrialTaxableIncome, 22d);
            result[MarketFactor.OfficeIncome] = previous == null
                ? ChangeScore(current.OfficeTaxableIncome, 18000d, 22d)
                : ChangeScore(current.OfficeTaxableIncome, previous.OfficeTaxableIncome, 22d);
            // 旅游：有前值时用变化率，无前值时用**水平**（每千人游客 10 人视为满格）。
            result[MarketFactor.Tourism] = previous == null
                ? Clamp(current.TouristCount / 3000d, -1d, 1d)
                : BlendLevel(ChangeScore(current.TouristCount, previous.TouristCount, 12d),
                    LevelScore(current.TouristCount * 100d, current.Population, 10d));
            result[MarketFactor.Trade] = previous == null
                ? Clamp(current.Trade / 50000d, -1.5d, 1.5d)
                : ChangeScore(current.Trade, previous.Trade, 14d);
            // 财政状况优先使用预算系统的月度收支：CS2 的 StatisticType.Income/Expense
            // 在部分存档中恒为 0，若直接使用会把该因子恒定顶到上限，使市场长期单向偏多。
            // 注意：预算系统把支出记为负数，净额应使用“收入 - |支出|”。
            double fiscalBalance;
            if (current.BudgetMonthlyIncome > 0d || current.BudgetMonthlyExpense != 0d)
            {
                double expenseMagnitude = Math.Abs(current.BudgetMonthlyExpense);
                fiscalBalance = Clamp(
                    (current.BudgetMonthlyIncome - expenseMagnitude) / Math.Max(1000d, expenseMagnitude),
                    -1.5d,
                    1.5d);
            }
            else
            {
                fiscalBalance = Clamp(
                    (current.Income - Math.Abs(current.Expense))
                        / Math.Max(1000d, Math.Abs(current.Expense)),
                    -1.5d,
                    1.5d);
            }

            result[MarketFactor.FiscalBalance] = fiscalBalance;
            result[MarketFactor.Seasonality] = Math.Sin((current.DayIndex % 365) / 365d * Math.PI * 2d);

            // ============================================================
            // 以下因子服务 CS1 移植过来的 13 支股票，以及移植新增的「教育基金」。
            // 数量型指标能做有界归一化的直接按水平评分；
            // 量纲不确定的指标改用逐 tick 变化率评分，避免依赖绝对刻度。
            // ============================================================

            // 机场/邮轮客运量：以 CS1 解锁线（30 / 50）的三倍作为满格参考。
            // 契约 §十二 v2.0：airPax=0 但 tourists>0（机场统计项在部分存档恒 0）⇒ **取值**也回退到游客量。
            double airPax = current.AirPassengers > 0d ? current.AirPassengers : current.TouristCount;
            result[MarketFactor.AirPassengers] = Clamp(airPax / 90d, -1.5d, 1.5d);
            result[MarketFactor.CruisePassengers] = Clamp(current.CruisePassengers / 150d, -1.5d, 1.5d);

            // 犯罪率：CS2 的刻度不确定，用变化率保证方向正确。
            result[MarketFactor.CrimeRate] = previous == null
                ? 0d
                : ChangeScore(current.CrimeRate, previous.CrimeRate, 25d);

            // 交通流量：以货运卡车数量代表城市物流繁忙程度。
            // 物流：变化率 + 水平（人均卡车货运吞吐 400 视为满格；本局实测约 398 ⇒ level≈0）。
            double trafficDelta = previous == null
                ? 0d
                : ChangeScore(current.CargoTruckCount, previous.CargoTruckCount, 12d);
            result[MarketFactor.TrafficFlow] = BlendLevel(
                trafficDelta, LevelScore(current.CargoTruckCount, current.Population, 400d));

            // 健康水平：CS1 中医疗投入越高，医疗服务基金越好、殡葬服务基金越差。
            // 这里把健康水平相对中位值归一化，两支基金再取相反的权重。
            // 实测 CS2 的 HealthLevel 是以万分比表示的（例如 4516 = 45.16%），
            // 因此以 5000 为中位值归一到 -1.5 ~ 1.5。
            // ⚠️ 口径修正（契约 §十二 v1.6）：CS2 的 HealthLevel 统计项**刻度未公开**
            // （实测 4 万量级，不是 0..1 的等级、也不是 0..10000 的万分比）。
            // 原来按 /5000 做水平归一化 ⇒ 实测值恒被顶到上限 +1.5，等于**长期单向推价**。
            // 现在改用变化率口径（与犯罪率/私家车数一致），对未知刻度免疫。
            result[MarketFactor.HealthLevel] = previous == null
                ? 0d
                : ChangeScore(current.HealthLevel, previous.HealthLevel, 12d);

            // 私家车数量：油腻汽油公司的行情驱动。
            // 私家车：变化率 + 水平（人均 0.5 辆视为满格）。
            double carDelta = previous == null
                ? 0d
                : ChangeScore(current.PersonalCarCount, previous.PersonalCarCount, 8d);
            result[MarketFactor.CarCount] = BlendLevel(
                carDelta, LevelScore(current.PersonalCarCount, current.Population, 0.5d));

            // 各类产业建筑数量：石油与矿石沿用 CS1 的 200 格等价门槛（12 座）。
            result[MarketFactor.FarmingIndustry] = Clamp(current.FarmingIndustryCount / 8d, -1.5d, 1.5d);
            result[MarketFactor.ForestryIndustry] = Clamp(current.ForestryIndustryCount / 12d, -1.5d, 1.5d);
            result[MarketFactor.OilIndustry] = Clamp(current.OilIndustryCount / 12d, -1.5d, 1.5d);
            result[MarketFactor.OreIndustry] = Clamp(current.OreIndustryCount / 12d, -1.5d, 1.5d);

            // 殡葬设施数量：殡葬服务基金的第二个驱动。
            result[MarketFactor.DeathcareLoad] = Clamp(current.DeathcareBuildingCount / 6d, -1.5d, 1.5d);

            // 教育投入：CityMetrics.EducationCount 的量纲在 CS2 中未明确（可能是
            // 在读学生数或受教育市民数），因此采用变化率评分（与交通流量、私家车数
            // 一致），避免像 HealthLevel 那样把尺度猜错导致行情失真。
            // 教育：变化率 + 水平（在读/受教育人数占人口，参考 5% 视为"满格 +1"）。
            double educationDelta = previous == null
                ? 0d
                : ChangeScore(current.EducationCount, previous.EducationCount, 6d);
            result[MarketFactor.EducationLevel] = BlendLevel(
                educationDelta, LevelScore(current.EducationCount, current.Population, 0.05d));

            // ===== 因子评分的**统一声明范围 [-1, 1]**（契约 §十二 v1.6）=====
            // **唯一夹取点**：无论上面的公式内部怎么算（有的原本夹到 ±1.5、±2），
            // 出口一律夹到 [-1, 1]。修复的问题：FiscalBalance score=1.5 超出设计范围后
            // 会**长期单向**把公允价值推高（玩家实测"市场一直上涨"的成因之一）。
            // 各公式内部的除数保持不变（只改出口范围），因此"典型值达到 ±1"的标定仍然成立。
            List<MarketFactor> keys = new List<MarketFactor>(result.Keys);
            for (int keyIndex = 0; keyIndex < keys.Count; keyIndex++)
            {
                MarketFactor key = keys[keyIndex];
                result[key] = Clamp(result[key], -kFactorScoreRange, kFactorScoreRange);
            }

            return result;
        }

        private static void AddFactorView(List<FactorView> target, Dictionary<MarketFactor, double> scores, MarketFactor factor, string label)
        {
            FactorView view = new FactorView();
            view.Factor = factor;
            view.Label = label;
            view.Value = scores[factor];
            view.Impact = Math.Abs(view.Value);
            target.Add(view);
        }

        private static double ChangeScore(double current, double previous, double scale)
        {
            double denominator = Math.Max(1d, Math.Abs(previous));
            return Clamp((current - previous) / denominator * scale, -2.5d, 2.5d);
        }

        private static double StableUnit(string key, int saltA, int saltB)
        {
            unchecked
            {
                uint hash = 2166136261u;
                string value = (key ?? string.Empty) + ":" + saltA.ToString() + ":" + saltB.ToString();
                for (int i = 0; i < value.Length; i++)
                {
                    hash ^= value[i];
                    hash *= 16777619u;
                }

                return (hash & 0x00FFFFFFu) / 16777215d;
            }
        }

        /// <summary>
        /// 夹取到 [minimum, maximum]。
        ///
        /// ⚠️ **必须显式处理 NaN**：`NaN &lt; min` 与 `NaN &gt; max` 都是 false，
        /// 旧实现会让 NaN **原样穿过**所有夹取（事故：一次非有限的城市指标 ⇒
        /// 每个标的价格都变成 NaN，且此后永不自愈；探针复现：注入一次 NaN 后
        /// 再喂 60 拍干净数据，19/19 标的仍是非有限值）。
        /// 现在 NaN ⇒ 取区间内的 0（所有调用点的区间都跨 0），否则取下限。
        /// </summary>
        private static double Clamp(double value, double minimum, double maximum)
        {
            if (double.IsNaN(value))
            {
                return minimum <= 0d && maximum >= 0d ? 0d : minimum;
            }

            if (value < minimum)
            {
                return minimum;
            }

            if (value > maximum)
            {
                return maximum;
            }

            return value;
        }

        /// <summary>是否为有限数（NaN / ±Infinity 都算非法）。</summary>
        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        /// <summary>
        /// 把已经变成 NaN / Infinity 的价格**修回一个合法值**（自愈）。
        ///
        /// 为什么需要：价格一旦变 NaN，后面所有 `price * (1 + r)`、`Math.Max`、涨跌停夹取
        /// 都保持 NaN（`Math.Max(0.1, NaN)` 仍是 NaN），于是**存档永不可用** ——
        /// 玩家只能回退旧档。这里给它一条确定的回归路径：
        /// 昨收 → 基期价 → 公允价值 → 0.1，取第一个有限的正数。
        /// </summary>
        private static void HealNonFinitePrice(MarketAsset asset)
        {
            if (IsFinite(asset.Price) && asset.Price > 0d)
            {
                return;
            }

            double healed = 0d;
            if (IsFinite(asset.PreviousClose) && asset.PreviousClose > 0.0001d)
            {
                healed = asset.PreviousClose;
            }
            else if (IsFinite(asset.BasePrice) && asset.BasePrice > 0.0001d)
            {
                healed = asset.BasePrice;
            }
            else if (IsFinite(asset.FairValue) && asset.FairValue > 0.0001d)
            {
                healed = asset.FairValue;
            }
            else
            {
                healed = 0.1d;
            }

            ModDiagnostics.Info("Price healed: asset=" + (asset.Id ?? string.Empty)
                + " was " + asset.Price.ToString("R") + " -> " + healed.ToString("R"));
            asset.Price = healed;
            if (!IsFinite(asset.PreviousClose) || asset.PreviousClose <= 0.0001d)
            {
                asset.PreviousClose = healed;
            }

            if (!IsFinite(asset.SessionOpen) || asset.SessionOpen <= 0.0001d)
            {
                asset.SessionOpen = healed;
            }

            if (!IsFinite(asset.SessionHigh) || asset.SessionHigh <= 0.0001d)
            {
                asset.SessionHigh = healed;
            }

            if (!IsFinite(asset.SessionLow) || asset.SessionLow <= 0.0001d)
            {
                asset.SessionLow = healed;
            }

            if (!IsFinite(asset.FairValue) || asset.FairValue <= 0.0001d)
            {
                asset.FairValue = healed;
            }

            if (!IsFinite(asset.Volume) || asset.Volume < 0d)
            {
                asset.Volume = 0d;
            }
        }
    }
}
