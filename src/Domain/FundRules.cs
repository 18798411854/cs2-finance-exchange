using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>基金策略（四种篮子的唯一枚举）。</summary>
    [Serializable]
    public enum FundStrategy
    {
        /// <summary>宽基：按总市值加权。</summary>
        Broad = 0,
        /// <summary>红利：按股息率加权。</summary>
        Dividend = 1,
        /// <summary>成长：按 20 日动量加权。</summary>
        Growth = 2,
        /// <summary>事件：按事件冲击 + 动量加权。</summary>
        Event = 3
    }

    /// <summary>
    /// 基金篮子的**权重行**。只存权重，不存股数 —— 基金不进入真实股份账本
    /// （见 docs/fund-manager/spec.md §2）。
    /// </summary>
    [Serializable]
    public sealed class FundHoldingWeight
    {
        public string AssetId;
        public string Symbol;
        public double Weight;

        public FundHoldingWeight()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>
    /// 一只模拟基金的完整状态（进存档）。资产恒等式：AUM = Cash，NAV = Cash / TotalShares。
    ///
    /// 旧档缺失 ⇒ 列表为空 ⇒ 不升 schema；字段全部带安全默认值。
    /// </summary>
    [Serializable]
    public sealed class FundState
    {
        public string Id;
        public string Name;
        public FundStrategy Strategy;
        public int CreatedDay;
        public double SeedCapital;
        public double Cash;
        public double TotalShares;
        public double PlayerShares;
        public double ExternalShares;
        public double Nav;
        public double HighWaterNav;
        public double MgmtFeeAnnual;
        public bool Open;
        public int LastFeeDay;
        public int LastRebalanceDay;
        public int LowNavDays;
        public double DayPnl;
        public double TotalPnl;
        public double MgmtFeePaid;
        public double PerfFeePaid;
        /// <summary>
        /// 外部份额的高水位**金额**（不是第二个现金池）。
        /// 外部申购加实际入金、外部赎回减实际出金；业绩报酬只对"超过这个金额"的部分收，
        /// 避免下跌后新申购的资金被追收旧亏损恢复的报酬（Q012 复核口径）。
        /// </summary>
        public double ExternalHighWaterValue;
        /// <summary>累计由本基金结算触发的市民交易费（费用沉淀，守恒等式里单独计）。</summary>
        public double CitizenFeePaid;
        public double SettlementShortfall;
        public string Notice;
        public List<FundHoldingWeight> Basket;
        public List<double> ReturnHistory;
        /// <summary>近期单位净值序列（最多 kNavHistoryMax 条，供界面曲线与回撤）。</summary>
        public List<double> NavHistory;
        /// <summary>近期每日策略盈亏（最多 kHistoryMax 条，供近 3 日简报）。</summary>
        public List<double> PnlHistory;
        /// <summary>近期每日成本（管理费 + 业绩报酬 + 调仓，最多 kHistoryMax 条）。</summary>
        public List<double> FeeHistory;
        /// <summary>近期每日外部净流（申购为正、赎回为负，最多 kHistoryMax 条）。</summary>
        public List<double> FlowHistory;

        // ===== 清盘留痕（只保留当天一行，次日由 Ensure 清理）=====
        public bool Closed;
        public int ClosedDay;

        public FundState()
        {
            Id = string.Empty;
            Name = string.Empty;
            Strategy = FundStrategy.Broad;
            Nav = FundRules.kNavStart;
            HighWaterNav = FundRules.kNavStart;
            MgmtFeeAnnual = FundRules.kMgmtFeeDefault;
            Open = true;
            LastFeeDay = -1;
            LastRebalanceDay = -1;
            Notice = string.Empty;
            Basket = new List<FundHoldingWeight>();
            ReturnHistory = new List<double>();
            NavHistory = new List<double>();
            PnlHistory = new List<double>();
            FeeHistory = new List<double>();
            FlowHistory = new List<double>();
            ClosedDay = -1;
        }
    }

    /// <summary>
    /// 策略篮子的**纯输入行**：由 ExchangeStore 从现有行情 / 分红数据填充，
    /// FundRules 只做排序与归一，不反向依赖任何引擎类型。
    /// </summary>
    public sealed class FundCandidate
    {
        public string AssetId;
        public string Symbol;
        public double Price;
        public double PrevClose;
        public double MarketCap;
        public double DividendYield;
        public double Momentum20;
        public double EventShock;

        public FundCandidate()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>
    /// 基金经理（轻量版）的纯规则与集中常量。
    ///
    /// 三条铁律在本文件内体现：
    /// ① 不引用任何游戏程序集；
    /// ② 不持有真实股份 / 不复制 ShareSupply 账本；
    /// ③ 所有金额与比例都返回安全默认（NaN / 负值 / 除零一律不抛异常）。
    /// </summary>
    public static class FundRules
    {
        /// <summary>最多同时存在的基金数（清盘中的不算）。</summary>
        public const int kMaxFunds = 3;

        /// <summary>交易所等级解锁门槛。</summary>
        public const int kUnlockLevel = 3;

        /// <summary>单只基金种子资金下限。</summary>
        public const double kMinSeed = 1000000d;

        /// <summary>单只基金种子资金上限。</summary>
        public const double kMaxSeed = 1000000000d;

        /// <summary>玩家单次申购 / 赎回下限。</summary>
        public const double kMinPlayerFlow = 10000d;

        /// <summary>初始单位净值。</summary>
        public const double kNavStart = 1d;

        /// <summary>年化管理费率下限（0.5%）。</summary>
        public const double kMgmtFeeMin = 0.005d;

        /// <summary>年化管理费率上限（2%）。</summary>
        public const double kMgmtFeeMax = 0.02d;

        /// <summary>年化管理费率默认值（1%）。</summary>
        public const double kMgmtFeeDefault = 0.01d;

        /// <summary>业绩报酬比例（15%）。</summary>
        public const double kPerfFeeRate = 0.15d;

        /// <summary>一个季度 = 3 个游戏日（CS2 一年 12 个游戏日）。</summary>
        public const int kQuarterDays = 3;

        /// <summary>再平衡周期（游戏日）。</summary>
        public const int kRebalanceDays = 5;

        /// <summary>单只基金最多持有的权重行数。</summary>
        public const int kMaxBasket = 12;

        /// <summary>单日模拟收益率上下限（±5%）。</summary>
        public const double kMaxDailyReturn = 0.05d;

        /// <summary>参与策略收益的现金比例（留 5% 现金缓冲）。</summary>
        public const double kExposureRatio = 0.95d;

        /// <summary>调仓成本率（0.1% × AUM）。</summary>
        public const double kRebalanceCostRate = 0.001d;

        /// <summary>外部净流的基础比例（2% × AUM）。</summary>
        public const double kExternalFlowRate = 0.02d;

        /// <summary>单日外部净流上限（10% × AUM）。</summary>
        public const double kMaxDailyExternalRate = 0.10d;

        /// <summary>清盘净值线。</summary>
        public const double kLiquidationNav = 0.2d;

        /// <summary>连续低于清盘线的天数。</summary>
        public const int kLiquidationDays = 3;

        /// <summary>CS2 一年的游戏日数（管理费折算分母）。</summary>
        public const int kDaysPerYear = 12;

        /// <summary>基金名称最大长度。</summary>
        public const int kMaxNameLength = 16;

        /// <summary>净值曲线保留的最大采样数（30 个游戏日 ≈ 2.5 个游戏年）。</summary>
        public const int kNavHistoryMax = 30;

        /// <summary>每日历史（盈亏 / 成本 / 外部流）保留条数。</summary>
        public const int kHistoryMax = 5;

        /// <summary>近 N 日简报的窗口（一个季度 = 3 个游戏日）。</summary>
        public const int kReportDays = 3;

        /// <summary>规模成本的参考规模（2 亿）：达到它时调仓成本翻倍。</summary>
        public const double kSizeCostReference = 200000000d;

        /// <summary>规模成本倍数上限（3×基础费率）。</summary>
        public const double kSizeCostMaxMultiplier = 3d;

        /// <summary>策略的中文名（界面 / 日志唯一来源）。</summary>
        public static string Describe(FundStrategy strategy)
        {
            switch (strategy)
            {
                case FundStrategy.Dividend:
                    return "红利";
                case FundStrategy.Growth:
                    return "成长";
                case FundStrategy.Event:
                    return "事件";
                default:
                    return "宽基";
            }
        }

        /// <summary>把整数解析成策略；非法值回落宽基（不抛异常）。</summary>
        public static FundStrategy ParseStrategy(int value)
        {
            if (value == (int)FundStrategy.Dividend)
            {
                return FundStrategy.Dividend;
            }

            if (value == (int)FundStrategy.Growth)
            {
                return FundStrategy.Growth;
            }

            if (value == (int)FundStrategy.Event)
            {
                return FundStrategy.Event;
            }

            return FundStrategy.Broad;
        }

        /// <summary>种子资金夹取；NaN / 负数 → 0（调用方按"非法"处理）。</summary>
        public static double ClampSeed(double seed)
        {
            if (double.IsNaN(seed) || double.IsInfinity(seed) || seed <= 0d)
            {
                return 0d;
            }

            if (seed < kMinSeed)
            {
                return kMinSeed;
            }

            if (seed > kMaxSeed)
            {
                return kMaxSeed;
            }

            return seed;
        }

        /// <summary>种子资金是否落在允许区间内（创建时用于拒绝越界，而不是静默改数）。</summary>
        public static bool IsSeedValid(double seed)
        {
            return !double.IsNaN(seed)
                && !double.IsInfinity(seed)
                && seed >= kMinSeed
                && seed <= kMaxSeed;
        }

        /// <summary>把界面传来的"年化百分比"（如 1.0 = 1%）夹到 0.5%–2%，返回小数费率。</summary>
        public static double ClampMgmtFeePercent(double percent)
        {
            if (double.IsNaN(percent) || double.IsInfinity(percent))
            {
                return kMgmtFeeDefault;
            }

            double rate = percent / 100d;
            return ClampMgmtFeeRate(rate);
        }

        /// <summary>把小数费率夹到 0.5%–2%。</summary>
        public static double ClampMgmtFeeRate(double rate)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0d)
            {
                return kMgmtFeeDefault;
            }

            if (rate < kMgmtFeeMin)
            {
                return kMgmtFeeMin;
            }

            if (rate > kMgmtFeeMax)
            {
                return kMgmtFeeMax;
            }

            return rate;
        }

        /// <summary>基金名称校验（长度 1–16，禁止竖线与换行 —— 竖线是触发器参数分隔符）。</summary>
        public static bool ValidateName(string name, out string reason)
        {
            reason = string.Empty;
            if (string.IsNullOrEmpty(name))
            {
                reason = "基金名称不能为空。";
                return false;
            }

            string trimmed = name.Trim();
            if (trimmed.Length == 0)
            {
                reason = "基金名称不能为空。";
                return false;
            }

            if (trimmed.Length > kMaxNameLength)
            {
                reason = "基金名称最多 " + kMaxNameLength + " 个字符。";
                return false;
            }

            if (trimmed.IndexOf('|') >= 0 || trimmed.IndexOf('\n') >= 0 || trimmed.IndexOf('\r') >= 0)
            {
                reason = "基金名称不能包含竖线或换行。";
                return false;
            }

            return true;
        }

        /// <summary>单位净值；份额为 0 时回落 1（新基金 / 空基金的安全口径）。</summary>
        public static double NavOf(double cash, double totalShares)
        {
            if (double.IsNaN(cash) || double.IsInfinity(cash) || cash <= 0d)
            {
                return kNavStart;
            }

            if (double.IsNaN(totalShares) || double.IsInfinity(totalShares) || totalShares <= 0d)
            {
                return kNavStart;
            }

            double nav = cash / totalShares;
            if (double.IsNaN(nav) || double.IsInfinity(nav) || nav <= 0d)
            {
                return kNavStart;
            }

            return nav;
        }

        /// <summary>按净值把金额折成份额；净值非法 → 0。</summary>
        public static double SharesFor(double amount, double nav)
        {
            if (double.IsNaN(amount) || double.IsInfinity(amount) || amount <= 0d)
            {
                return 0d;
            }

            if (double.IsNaN(nav) || double.IsInfinity(nav) || nav <= 0d)
            {
                return 0d;
            }

            return amount / nav;
        }

        /// <summary>当日管理费 = Cash × 年化 / 12，且不超过现有现金。</summary>
        public static double MgmtFeeFor(double cash, double annualRate)
        {
            if (double.IsNaN(cash) || double.IsInfinity(cash) || cash <= 0d)
            {
                return 0d;
            }

            double rate = ClampMgmtFeeRate(annualRate);
            double fee = cash * rate / (double)kDaysPerYear;
            if (double.IsNaN(fee) || double.IsInfinity(fee) || fee <= 0d)
            {
                return 0d;
            }

            return fee < cash ? fee : cash;
        }

        /// <summary>外部份额当前市值（NAV × 外部份额）；非法输入 → 0。</summary>
        public static double ExternalValueOf(double nav, double externalShares)
        {
            if (double.IsNaN(nav) || double.IsInfinity(nav) || nav <= 0d
                || double.IsNaN(externalShares) || double.IsInfinity(externalShares) || externalShares <= 0d)
            {
                return 0d;
            }

            double value = nav * externalShares;
            return double.IsNaN(value) || double.IsInfinity(value) || value <= 0d ? 0d : value;
        }

        /// <summary>
        /// 业绩报酬（外部份额口径）：仅对"外部市值超过外部高水位金额"的部分收 15%。
        /// 新申购资金计入高水位，因此不会被当作旧业绩收费。
        /// </summary>
        public static double PerfFeeForExternal(double nav, double externalShares, double externalHighWaterValue)
        {
            double current = ExternalValueOf(nav, externalShares);
            if (double.IsNaN(externalHighWaterValue) || double.IsInfinity(externalHighWaterValue)
                || externalHighWaterValue < 0d)
            {
                externalHighWaterValue = 0d;
            }

            if (current <= externalHighWaterValue)
            {
                return 0d;
            }

            double fee = (current - externalHighWaterValue) * kPerfFeeRate;
            return double.IsNaN(fee) || double.IsInfinity(fee) || fee <= 0d ? 0d : fee;
        }

        /// <summary>外部申购后高水位金额上移：新本金全额计入。</summary>
        public static double AddExternalHighWater(double externalHighWaterValue, double subscriptionAmount)
        {
            double baseValue = double.IsNaN(externalHighWaterValue) || externalHighWaterValue < 0d
                ? 0d
                : externalHighWaterValue;
            if (double.IsNaN(subscriptionAmount) || double.IsInfinity(subscriptionAmount) || subscriptionAmount <= 0d)
            {
                return baseValue;
            }

            return baseValue + subscriptionAmount;
        }

        /// <summary>外部赎回后高水位金额下移：按实际兑付金额扣减，且不低于 0。</summary>
        public static double ReduceExternalHighWater(double externalHighWaterValue, double redemptionAmount)
        {
            double baseValue = double.IsNaN(externalHighWaterValue) || externalHighWaterValue < 0d
                ? 0d
                : externalHighWaterValue;
            if (double.IsNaN(redemptionAmount) || double.IsInfinity(redemptionAmount) || redemptionAmount <= 0d)
            {
                return baseValue;
            }

            double next = baseValue - redemptionAmount;
            return next > 0d ? next : 0d;
        }

        /// <summary>是否应当清盘：NAV 低于 0.2 且连续天数已满。</summary>
        public static bool ShouldLiquidate(double nav, int lowNavDays)
        {
            if (double.IsNaN(nav) || double.IsInfinity(nav) || nav <= 0d)
            {
                return false;
            }

            return nav < kLiquidationNav && lowNavDays >= kLiquidationDays;
        }

        /// <summary>清盘时的实际兑付比例（现金不足时按比例，绝不透支）。</summary>
        public static double PayoutRatio(double cash, double totalShares, double nav)
        {
            if (double.IsNaN(cash) || double.IsInfinity(cash) || cash <= 0d)
            {
                return 0d;
            }

            if (double.IsNaN(totalShares) || totalShares <= 0d
                || double.IsNaN(nav) || double.IsInfinity(nav) || nav <= 0d)
            {
                return 0d;
            }

            double total = totalShares * nav;
            if (double.IsNaN(total) || total <= 0d)
            {
                return 0d;
            }

            double ratio = cash / total;
            if (ratio > 1d)
            {
                return 1d;
            }

            return ratio > 0d ? ratio : 0d;
        }

        /// <summary>策略篮子：按策略指标降序取前 12 只，权重归一（合计 = 1）。</summary>
        public static List<FundHoldingWeight> BuildBasket(FundStrategy strategy, List<FundCandidate> candidates)
        {
            List<FundHoldingWeight> basket = new List<FundHoldingWeight>();
            if (candidates == null || candidates.Count == 0)
            {
                return basket;
            }

            List<FundCandidate> sorted = new List<FundCandidate>();
            for (int i = 0; i < candidates.Count; i++)
            {
                FundCandidate candidate = candidates[i];
                if (candidate == null || string.IsNullOrEmpty(candidate.AssetId))
                {
                    continue;
                }

                if (double.IsNaN(candidate.Price) || candidate.Price <= 0d)
                {
                    continue;
                }

                if (MetricOf(strategy, candidate) > 0d)
                {
                    sorted.Add(candidate);
                }
            }

            sorted.Sort(delegate(FundCandidate left, FundCandidate right)
            {
                double leftMetric = MetricOf(strategy, left);
                double rightMetric = MetricOf(strategy, right);
                int byMetric = rightMetric.CompareTo(leftMetric);
                if (byMetric != 0)
                {
                    return byMetric;
                }

                return string.CompareOrdinal(left.AssetId, right.AssetId);
            });

            int take = sorted.Count < kMaxBasket ? sorted.Count : kMaxBasket;
            double total = 0d;
            for (int i = 0; i < take; i++)
            {
                total += MetricOf(strategy, sorted[i]);
            }

            if (total <= 0d || double.IsNaN(total) || double.IsInfinity(total))
            {
                return basket;
            }

            for (int i = 0; i < take; i++)
            {
                FundCandidate candidate = sorted[i];
                FundHoldingWeight row = new FundHoldingWeight();
                row.AssetId = candidate.AssetId;
                row.Symbol = candidate.Symbol == null ? string.Empty : candidate.Symbol;
                row.Weight = MetricOf(strategy, candidate) / total;
                basket.Add(row);
            }

            return basket;
        }

        /// <summary>篮子当日收益率 = Σ 权重 × 个股涨跌幅，并夹在 ±5%。</summary>
        public static double BasketReturn(List<FundHoldingWeight> basket, List<FundCandidate> candidates)
        {
            if (basket == null || basket.Count == 0 || candidates == null || candidates.Count == 0)
            {
                return 0d;
            }

            double sum = 0d;
            for (int i = 0; i < basket.Count; i++)
            {
                FundHoldingWeight weight = basket[i];
                if (weight == null || weight.Weight <= 0d || string.IsNullOrEmpty(weight.AssetId))
                {
                    continue;
                }

                FundCandidate candidate = FindCandidate(candidates, weight.AssetId);
                if (candidate == null || candidate.PrevClose <= 0d || candidate.Price <= 0d)
                {
                    continue;
                }

                sum += weight.Weight * (candidate.Price / candidate.PrevClose - 1d);
            }

            if (double.IsNaN(sum) || double.IsInfinity(sum))
            {
                return 0d;
            }

            if (sum > kMaxDailyReturn)
            {
                return kMaxDailyReturn;
            }

            if (sum < -kMaxDailyReturn)
            {
                return -kMaxDailyReturn;
            }

            return sum;
        }

        /// <summary>基金当日模拟盈亏 = Cash × 95% × 篮子收益。</summary>
        public static double DailyPnl(double cash, double basketReturn)
        {
            if (double.IsNaN(cash) || double.IsInfinity(cash) || cash <= 0d)
            {
                return 0d;
            }

            if (double.IsNaN(basketReturn) || double.IsInfinity(basketReturn))
            {
                return 0d;
            }

            double pnl = cash * kExposureRatio * basketReturn;
            if (double.IsNaN(pnl) || double.IsInfinity(pnl))
            {
                return 0d;
            }

            return pnl;
        }

        /// <summary>最近 N 日平均收益（不足则按已有样本；空 → 0）。</summary>
        public static double AverageRecentReturn(List<double> history, int days)
        {
            if (history == null || history.Count == 0 || days <= 0)
            {
                return 0d;
            }

            int start = history.Count > days ? history.Count - days : 0;
            int count = 0;
            double sum = 0d;
            for (int i = start; i < history.Count; i++)
            {
                double value = history[i];
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    continue;
                }

                sum += value;
                count++;
            }

            if (count == 0)
            {
                return 0d;
            }

            return sum / (double)count;
        }

        /// <summary>把数值追加到有上限的历史列表（null 安全；超出后丢弃最旧一条）。</summary>
        public static void AppendCapped(List<double> history, double value, int cap)
        {
            if (history == null || cap <= 0)
            {
                return;
            }

            history.Add(SafeFinite(value));
            while (history.Count > cap)
            {
                history.RemoveAt(0);
            }
        }

        /// <summary>最近 N 项合计（不足按已有样本；空 → 0）。</summary>
        public static double RecentSum(List<double> values, int days)
        {
            if (values == null || values.Count == 0 || days <= 0)
            {
                return 0d;
            }

            int start = values.Count > days ? values.Count - days : 0;
            double sum = 0d;
            for (int i = start; i < values.Count; i++)
            {
                sum += SafeFinite(values[i]);
            }

            return double.IsNaN(sum) || double.IsInfinity(sum) ? 0d : sum;
        }

        /// <summary>最近 N 日的净值收益（含管理费 / 业绩报酬 / 调仓成本；不足 → 0）。</summary>
        public static double RecentNavReturn(List<double> navs, int days)
        {
            if (navs == null || navs.Count < 2 || days <= 0)
            {
                return 0d;
            }

            int last = navs.Count - 1;
            int start = last - days;
            if (start < 0)
            {
                start = 0;
            }

            double begin = SafeFinite(navs[start]);
            double end = SafeFinite(navs[last]);
            if (begin <= 0d || end <= 0d)
            {
                return 0d;
            }

            double result = end / begin - 1d;
            return double.IsNaN(result) || double.IsInfinity(result) ? 0d : result;
        }

        /// <summary>净值序列的最大回撤（0–1；不足两个点 → 0）。</summary>
        public static double MaxDrawdown(List<double> navs)
        {
            if (navs == null || navs.Count < 2)
            {
                return 0d;
            }

            double peak = 0d;
            double worst = 0d;
            for (int i = 0; i < navs.Count; i++)
            {
                double value = SafeFinite(navs[i]);
                if (value <= 0d)
                {
                    continue;
                }

                if (value > peak)
                {
                    peak = value;
                    continue;
                }

                if (peak > 0d)
                {
                    double drawdown = (peak - value) / peak;
                    if (drawdown > worst)
                    {
                        worst = drawdown;
                    }
                }
            }

            return worst > 1d ? 1d : worst;
        }

        /// <summary>
        /// 规模成本倍数：AUM 每达到 2 亿，调仓成本在基础费率上 +1 倍，封顶 3×。
        /// 规模越大，同样的调仓比例对市场的冲击越大。
        /// </summary>
        public static double RebalanceCostMultiplier(double cash)
        {
            if (double.IsNaN(cash) || double.IsInfinity(cash) || cash <= 0d)
            {
                return 1d;
            }

            double multiplier = 1d + cash / kSizeCostReference;
            return multiplier > kSizeCostMaxMultiplier ? kSizeCostMaxMultiplier : multiplier;
        }

        /// <summary>实际调仓成本率 = 基础 0.1% × 规模倍数。</summary>
        public static double RebalanceCostRateFor(double cash)
        {
            return kRebalanceCostRate * RebalanceCostMultiplier(cash);
        }

        /// <summary>
        /// 外部净流目标：评级 = clamp(1 + 近 3 日平均收益 × 20, 0.5, 1.5)，
        /// 目标 = AUM × 2% × (评级 − 1)，单日不超过 AUM 的 10%。
        /// 返回值 &gt; 0 = 外部申购，&lt; 0 = 外部赎回。
        /// </summary>
        public static double ExternalFlowTarget(double aum, List<double> history)
        {
            if (double.IsNaN(aum) || double.IsInfinity(aum) || aum <= 0d)
            {
                return 0d;
            }

            double avg = AverageRecentReturn(history, 3);
            double rating = 1d + avg * 20d;
            if (rating < 0.5d)
            {
                rating = 0.5d;
            }

            if (rating > 1.5d)
            {
                rating = 1.5d;
            }

            double target = aum * kExternalFlowRate * (rating - 1d);
            double cap = aum * kMaxDailyExternalRate;
            if (target > cap)
            {
                target = cap;
            }

            if (target < -cap)
            {
                target = -cap;
            }

            if (double.IsNaN(target) || double.IsInfinity(target))
            {
                return 0d;
            }

            return target;
        }

        /// <summary>
        /// 校验一条持久化基金记录是否自洽（读档后、落盘前）。
        /// 只拒绝“非零且非法”的状态：0 值可能是旧档缺字段，交给 Normalize 补默认值，
        /// 不能把旧档误判为损坏；反之，负现金、负份额、已清盘仍有资产、NAV 与现金/份额不一致
        /// 都是确定的坏账，必须在覆盖原文件之前拦下。
        /// </summary>
        public static bool TryValidatePersistedFund(FundState fund, out string reason)
        {
            reason = string.Empty;
            if (fund == null)
            {
                reason = "空记录";
                return false;
            }

            if (double.IsNaN(fund.Cash) || double.IsInfinity(fund.Cash))
            {
                reason = "现金不是有限数";
                return false;
            }

            if (fund.Cash < -0.01d)
            {
                reason = "现金为负（" + fund.Cash.ToString("0.##") + "）";
                return false;
            }

            if (double.IsNaN(fund.TotalShares) || double.IsInfinity(fund.TotalShares)
                || double.IsNaN(fund.PlayerShares) || double.IsInfinity(fund.PlayerShares)
                || double.IsNaN(fund.ExternalShares) || double.IsInfinity(fund.ExternalShares))
            {
                reason = "份额不是有限数";
                return false;
            }

            if (fund.TotalShares < -1e-9d || fund.PlayerShares < -1e-9d || fund.ExternalShares < -1e-9d)
            {
                reason = "份额为负";
                return false;
            }

            double shareSum = fund.PlayerShares + fund.ExternalShares;
            double shareTolerance = Math.Max(0.001d, fund.TotalShares * 1e-6d);
            if (Math.Abs(shareSum - fund.TotalShares) > shareTolerance)
            {
                reason = "总份额与玩家/外部份额之和不一致";
                return false;
            }

            if (fund.Closed)
            {
                if (fund.Cash > 0.01d || fund.TotalShares > 1e-6d
                    || fund.PlayerShares > 1e-6d || fund.ExternalShares > 1e-6d)
                {
                    reason = "已清盘但仍残留现金或份额";
                    return false;
                }

                if (fund.Open)
                {
                    reason = "已清盘但仍标记为开放";
                    return false;
                }
            }
            else
            {
                if (double.IsNaN(fund.Nav) || double.IsInfinity(fund.Nav) || fund.Nav < 0d)
                {
                    reason = "净值不是有限非负数";
                    return false;
                }

                // 现金或份额为 0 时 NavOf 会回落 1，属于规则允许的空基金，不做一致性校验。
                if (fund.Cash > 0d && fund.TotalShares > 0d)
                {
                    double nav = fund.Cash / fund.TotalShares;
                    double navTolerance = Math.Max(0.0001d, Math.Abs(nav) * 1e-4d);
                    if (Math.Abs(fund.Nav - nav) > navTolerance)
                    {
                        reason = "净值与现金/份额不一致（Nav=" + fund.Nav.ToString("0.####")
                            + "，应为 " + nav.ToString("0.####") + "）";
                        return false;
                    }
                }
            }

            int strategy = (int)fund.Strategy;
            if (strategy < 0 || strategy > 3)
            {
                reason = "策略编号越界";
                return false;
            }

            // 0 视为旧档缺字段；非零值必须落在允许区间。
            if (fund.MgmtFeeAnnual < 0d || fund.MgmtFeeAnnual > 0.0201d)
            {
                reason = "管理费率越界";
                return false;
            }

            if (string.IsNullOrEmpty(fund.Id)
                && (fund.Cash > 0.01d || fund.TotalShares > 1e-6d || fund.Closed))
            {
                reason = "有资产或已清盘但缺少基金 Id";
                return false;
            }

            return true;
        }

        /// <summary>批量校验；任一条损坏即返回 false，并给出条目序号与原因。</summary>
        public static bool TryValidatePersistedFunds(List<FundState> funds, out string reason)
        {
            reason = string.Empty;
            if (funds == null || funds.Count == 0)
            {
                return true;
            }

            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < funds.Count; i++)
            {
                string detail;
                if (!TryValidatePersistedFund(funds[i], out detail))
                {
                    reason = "第 " + (i + 1) + " 条：" + detail;
                    return false;
                }

                FundState fund = funds[i];
                if (!string.IsNullOrEmpty(fund.Id) && !ids.Add(fund.Id))
                {
                    reason = "第 " + (i + 1) + " 条：基金 Id 重复（" + fund.Id + "）";
                    return false;
                }
            }

            return true;
        }

        /// <summary>把一只基金归一化：负现金 / NaN / 份额不一致 / 权重越界全部收敛到安全值。</summary>
        public static void Normalize(FundState fund)
        {
            if (fund == null)
            {
                return;
            }

            fund.Cash = SafeNonNegative(fund.Cash);
            fund.SeedCapital = SafeNonNegative(fund.SeedCapital);
            fund.PlayerShares = SafeNonNegative(fund.PlayerShares);
            fund.ExternalShares = SafeNonNegative(fund.ExternalShares);
            fund.TotalShares = fund.PlayerShares + fund.ExternalShares;
            fund.Nav = NavOf(fund.Cash, fund.TotalShares);
            fund.HighWaterNav = SafeNonNegative(fund.HighWaterNav);
            if (fund.HighWaterNav <= 0d)
            {
                fund.HighWaterNav = kNavStart;
            }

            fund.MgmtFeeAnnual = ClampMgmtFeeRate(fund.MgmtFeeAnnual);
            fund.MgmtFeePaid = SafeNonNegative(fund.MgmtFeePaid);
            fund.PerfFeePaid = SafeNonNegative(fund.PerfFeePaid);
            fund.ExternalHighWaterValue = SafeNonNegative(fund.ExternalHighWaterValue);
            fund.CitizenFeePaid = SafeNonNegative(fund.CitizenFeePaid);
            fund.SettlementShortfall = SafeNonNegative(fund.SettlementShortfall);
            fund.DayPnl = SafeFinite(fund.DayPnl);
            fund.TotalPnl = SafeFinite(fund.TotalPnl);
            if (fund.LowNavDays < 0)
            {
                fund.LowNavDays = 0;
            }

            if (fund.Notice == null)
            {
                fund.Notice = string.Empty;
            }

            if (fund.Basket == null)
            {
                fund.Basket = new List<FundHoldingWeight>();
            }

            double weightTotal = 0d;
            for (int i = 0; i < fund.Basket.Count; i++)
            {
                FundHoldingWeight row = fund.Basket[i];
                if (row == null || string.IsNullOrEmpty(row.AssetId))
                {
                    continue;
                }

                row.Weight = SafeNonNegative(row.Weight);
                weightTotal += row.Weight;
            }

            if (weightTotal > 1d && weightTotal > 0d)
            {
                for (int i = 0; i < fund.Basket.Count; i++)
                {
                    FundHoldingWeight row = fund.Basket[i];
                    if (row != null)
                    {
                        row.Weight = row.Weight / weightTotal;
                    }
                }
            }

            while (fund.Basket.Count > kMaxBasket)
            {
                fund.Basket.RemoveAt(fund.Basket.Count - 1);
            }

            if (fund.ReturnHistory == null)
            {
                fund.ReturnHistory = new List<double>();
            }

            while (fund.ReturnHistory.Count > 5)
            {
                fund.ReturnHistory.RemoveAt(0);
            }

            for (int i = 0; i < fund.ReturnHistory.Count; i++)
            {
                fund.ReturnHistory[i] = SafeFinite(fund.ReturnHistory[i]);
            }

            if (fund.NavHistory == null)
            {
                fund.NavHistory = new List<double>();
            }

            if (fund.PnlHistory == null)
            {
                fund.PnlHistory = new List<double>();
            }

            if (fund.FeeHistory == null)
            {
                fund.FeeHistory = new List<double>();
            }

            if (fund.FlowHistory == null)
            {
                fund.FlowHistory = new List<double>();
            }

            TrimHistory(fund.NavHistory, kNavHistoryMax);
            TrimHistory(fund.PnlHistory, kHistoryMax);
            TrimHistory(fund.FeeHistory, kHistoryMax);
            TrimHistory(fund.FlowHistory, kHistoryMax);
        }

        /// <summary>历史列表归一：null → 空列表，超长截断，逐项清洗 NaN / Infinity。</summary>
        private static void TrimHistory(List<double> history, int cap)
        {
            if (history == null)
            {
                return;
            }

            while (history.Count > cap)
            {
                history.RemoveAt(0);
            }

            for (int i = 0; i < history.Count; i++)
            {
                history[i] = SafeFinite(history[i]);
            }
        }

        /// <summary>策略指标（BuildBasket 排序与归一都用它）。</summary>
        public static double MetricOf(FundStrategy strategy, FundCandidate candidate)
        {
            if (candidate == null)
            {
                return 0d;
            }

            switch (strategy)
            {
                case FundStrategy.Dividend:
                    return SafeNonNegative(candidate.DividendYield);
                case FundStrategy.Growth:
                    return SafeNonNegative(candidate.Momentum20);
                case FundStrategy.Event:
                    return Math.Abs(SafeFinite(candidate.EventShock)) + SafeNonNegative(candidate.Momentum20);
                default:
                    return SafeNonNegative(candidate.MarketCap);
            }
        }

        private static FundCandidate FindCandidate(List<FundCandidate> candidates, string assetId)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                FundCandidate candidate = candidates[i];
                if (candidate != null && string.Equals(candidate.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static double SafeFinite(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return 0d;
            }

            return value;
        }

        private static double SafeNonNegative(double value)
        {
            double finite = SafeFinite(value);
            return finite > 0d ? finite : 0d;
        }
    }
}
