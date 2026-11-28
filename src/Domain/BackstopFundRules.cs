using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 城市托底基金的一笔**真实持仓**。
    ///
    /// 与基金经理（轻量版）不同：托底基金买入的是市场上的真实股份，持仓必须计入
    /// <see cref="ShareSupplyRules"/> 的共享可买池、参与派息与并购换股，卖出时回归市场。
    /// 本类只存"股数 + 均价"，不参与玩家账户的保证金 / 杠杆体系（政府专项资金全额买入）。
    /// </summary>
    [Serializable]
    public sealed class BackstopHoldingState
    {
        public string AssetId;
        public string Symbol;
        public int Shares;
        public double AvgCost;
        public int FirstBuyDay;
        public int LastTradeDay;

        public BackstopHoldingState()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            FirstBuyDay = -1;
            LastTradeDay = -1;
        }
    }

    /// <summary>
    /// 城市托底基金整块状态（进存档）。
    ///
    /// 资金口径：
    /// <code>
    /// CreditLimit      城市专项托底额度（默认 1 万亿，只作为初始资金与盈亏基准）
    /// Cash             尚未买入的可用资金（卖出回款、股息、已实现盈亏都回到这里）
    /// HoldingsValue    持仓市值（按当前价）
    /// TotalAsset       Cash + HoldingsValue
    /// TotalPnl         TotalAsset − CreditLimit（累计盈亏，含已实现与浮动）
    /// </code>
    ///
    /// 托底基金的资金**不进入**玩家钱包、市民三桶或模拟基金现金，避免与既有玩法互相串账。
    /// </summary>
    [Serializable]
    public sealed class BackstopFundState
    {
        /// <summary>自动托底开关。默认关闭：额度已就位，但需要玩家在面板里启用计划。</summary>
        public bool Enabled;
        public double CreditLimit;
        public double Cash;
        public double HoldingsValue;
        public double TotalAsset;
        public double LastTotalAsset;

        /// <summary>触发买入的回撤（%，相对近 20 日最高收盘）。</summary>
        public double BuyTriggerPercent;
        /// <summary>单个游戏日最多投入的买入金额。</summary>
        public double DailyBuyBudget;
        /// <summary>单只标的持仓上限（占总股本 %）。</summary>
        public double MaxHoldingPercent;
        /// <summary>浮盈达到该比例后自动卖出（%）。</summary>
        public double TakeProfitPercent;
        /// <summary>单个游戏日最多卖出的金额。</summary>
        public double DailySellBudget;

        public double DividendCash;
        public double StampDutyPaid;
        public double RealizedPnl;
        public double DayPnl;
        public double TotalPnl;

        public int CreatedDay;
        public int LastSettledDay;
        public int LastTradeDay;
        public int LastBuyCount;
        public int LastSellCount;
        public double LastBuyNotional;
        public double LastSellNotional;
        public int TotalBuyCount;
        public int TotalSellCount;

        public string Notice;
        public List<BackstopHoldingState> Holdings;

        public BackstopFundState()
        {
            CreditLimit = BackstopFundRules.kDefaultCreditLimit;
            Cash = BackstopFundRules.kDefaultCreditLimit;
            BuyTriggerPercent = BackstopFundRules.kDefaultTriggerPercent;
            DailyBuyBudget = BackstopFundRules.kDefaultDailyBuyBudget;
            MaxHoldingPercent = BackstopFundRules.kDefaultMaxHoldingPercent;
            TakeProfitPercent = BackstopFundRules.kDefaultTakeProfitPercent;
            DailySellBudget = BackstopFundRules.kDefaultDailySellBudget;
            CreatedDay = -1;
            LastSettledDay = -1;
            LastTradeDay = -1;
            Notice = string.Empty;
            Holdings = new List<BackstopHoldingState>();
        }
    }

    /// <summary>托底基金持仓的只读快照行（写 ext.backstopHoldings）。</summary>
    public sealed class BackstopHoldingRowView
    {
        public string AssetId;
        public string Symbol;
        public string Name;
        public int Shares;
        public double AvgCost;
        public double Price;
        public double MarketValue;
        public double Pnl;
        public double PnlPercent;
        /// <summary>该标的占总股本的比例（%）。</summary>
        public double HeldPercent;
        /// <summary>该标的市值占托底基金持仓市值的比例（%）。</summary>
        public double WeightPercent;
        public int FirstBuyDay;
        public int LastTradeDay;

        public BackstopHoldingRowView()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Name = string.Empty;
        }
    }

    /// <summary>托底基金顶层快照（写 ext.backstop*，金额由 C# 算好，前端不得自算）。</summary>
    public sealed class BackstopRowView
    {
        public int Enabled;
        public double CreditLimit;
        public double Cash;
        public double HoldingsValue;
        public double TotalAsset;
        public double TotalPnl;
        public double DayPnl;
        public double RealizedPnl;
        public double DividendCash;
        public double StampDutyPaid;
        public double BuyTriggerPercent;
        public double DailyBuyBudget;
        public double MaxHoldingPercent;
        public double TakeProfitPercent;
        public double DailySellBudget;
        public int HoldingCount;
        public int LastBuyCount;
        public int LastSellCount;
        public double LastBuyNotional;
        public double LastSellNotional;
        public string Notice;
        /// <summary>按市值降序、最多 kMaxSnapshotHoldings 行。</summary>
        public List<BackstopHoldingRowView> Holdings;

        public BackstopRowView()
        {
            Notice = string.Empty;
            Holdings = new List<BackstopHoldingRowView>();
        }
    }

    /// <summary>
    /// 城市托底基金的纯规则与集中常量（不引用任何游戏程序集）。
    ///
    /// 三条硬约束：
    /// ① 只做真实多头，不做空、不加杠杆、不碰玩家保证金；
    /// ② 买入必须消耗真实可买池（总股本 − 限售 − 市民 − 玩家 − 托底已持有）；
    /// ③ 单只单日成交额受"有效深度"约束，避免 1 万亿额度把价格一次性打到涨停。
    /// </summary>
    public static class BackstopFundRules
    {
        /// <summary>默认托底额度：10000 亿。</summary>
        public const double kDefaultCreditLimit = 1000000000000d;

        /// <summary>额度下限（避免手改成 0 后基金永远无法运作）。</summary>
        public const double kMinCreditLimit = 10000000000d;

        /// <summary>额度上限（默认就是 1 万亿，不允许存档把额度改得更大）。</summary>
        public const double kMaxCreditLimit = kDefaultCreditLimit;

        /// <summary>默认触发跌幅（%）。</summary>
        public const double kDefaultTriggerPercent = 3d;

        public const double kMinTriggerPercent = 1d;
        public const double kMaxTriggerPercent = 20d;

        /// <summary>默认单日买入预算：50 亿（受单只有效深度二次约束）。</summary>
        public const double kDefaultDailyBuyBudget = 5000000000d;

        public const double kMinDailyBuyBudget = 1000000d;
        public const double kMaxDailyBuyBudget = 200000000000d;

        /// <summary>默认单只持仓上限：5%（与举牌线同量级，托底而不控股）。</summary>
        public const double kDefaultMaxHoldingPercent = 5d;

        public const double kMinMaxHoldingPercent = 0.5d;
        public const double kMaxMaxHoldingPercent = 10d;

        /// <summary>默认止盈线：10%。</summary>
        public const double kDefaultTakeProfitPercent = 10d;

        public const double kMinTakeProfitPercent = 2d;
        public const double kMaxTakeProfitPercent = 100d;

        /// <summary>默认单日卖出预算：20 亿。</summary>
        public const double kDefaultDailySellBudget = 2000000000d;

        public const double kMinDailySellBudget = 1000000d;
        public const double kMaxDailySellBudget = 200000000000d;

        /// <summary>触发止盈时一次卖出持仓的比例（剩余部分继续持有）。</summary>
        public const double kSellFraction = 0.25d;

        /// <summary>单只单日成交名义额 ≤ 有效深度 × 该系数（约 0.85% 价格冲击）。</summary>
        public const double kDailyDepthFactor = 0.5d;

        /// <summary>存档中最多保留的持仓行数（防止手改存档撑爆内存）。</summary>
        public const int kMaxHoldings = 200;

        /// <summary>快照最多下发的持仓行数（按市值降序）。</summary>
        public const int kMaxSnapshotHoldings = 40;

        /// <summary>行情缺失时的最小深度兜底（与 MarketEngine 的深度兜底同量级）。</summary>
        public const double kFallbackDepth = 1000000d;

        public static BackstopFundState CreateDefault(int dayIndex)
        {
            BackstopFundState fund = new BackstopFundState();
            fund.Enabled = false;
            fund.CreditLimit = kDefaultCreditLimit;
            fund.Cash = kDefaultCreditLimit;
            fund.BuyTriggerPercent = kDefaultTriggerPercent;
            fund.DailyBuyBudget = kDefaultDailyBuyBudget;
            fund.MaxHoldingPercent = kDefaultMaxHoldingPercent;
            fund.TakeProfitPercent = kDefaultTakeProfitPercent;
            fund.DailySellBudget = kDefaultDailySellBudget;
            fund.CreatedDay = dayIndex;
            fund.LastSettledDay = -1;
            fund.LastTotalAsset = kDefaultCreditLimit;
            fund.Notice = "托底基金已就位，额度 10000 亿；启用计划后每日日结自动执行。";
            return fund;
        }

        /// <summary>深拷贝（导出存档 / 读档复位用，避免运行态与存档共享引用）。</summary>
        public static BackstopFundState Copy(BackstopFundState source)
        {
            if (source == null)
            {
                return null;
            }

            BackstopFundState copy = new BackstopFundState();
            copy.Enabled = source.Enabled;
            copy.CreditLimit = source.CreditLimit;
            copy.Cash = source.Cash;
            copy.HoldingsValue = source.HoldingsValue;
            copy.TotalAsset = source.TotalAsset;
            copy.LastTotalAsset = source.LastTotalAsset;
            copy.BuyTriggerPercent = source.BuyTriggerPercent;
            copy.DailyBuyBudget = source.DailyBuyBudget;
            copy.MaxHoldingPercent = source.MaxHoldingPercent;
            copy.TakeProfitPercent = source.TakeProfitPercent;
            copy.DailySellBudget = source.DailySellBudget;
            copy.DividendCash = source.DividendCash;
            copy.StampDutyPaid = source.StampDutyPaid;
            copy.RealizedPnl = source.RealizedPnl;
            copy.DayPnl = source.DayPnl;
            copy.TotalPnl = source.TotalPnl;
            copy.CreatedDay = source.CreatedDay;
            copy.LastSettledDay = source.LastSettledDay;
            copy.LastTradeDay = source.LastTradeDay;
            copy.LastBuyCount = source.LastBuyCount;
            copy.LastSellCount = source.LastSellCount;
            copy.LastBuyNotional = source.LastBuyNotional;
            copy.LastSellNotional = source.LastSellNotional;
            copy.TotalBuyCount = source.TotalBuyCount;
            copy.TotalSellCount = source.TotalSellCount;
            copy.Notice = source.Notice == null ? string.Empty : source.Notice;
            copy.Holdings = new List<BackstopHoldingState>();
            if (source.Holdings != null)
            {
                for (int i = 0; i < source.Holdings.Count; i++)
                {
                    BackstopHoldingState holding = source.Holdings[i];
                    if (holding == null)
                    {
                        continue;
                    }

                    BackstopHoldingState row = new BackstopHoldingState();
                    row.AssetId = holding.AssetId;
                    row.Symbol = holding.Symbol;
                    row.Shares = holding.Shares;
                    row.AvgCost = holding.AvgCost;
                    row.FirstBuyDay = holding.FirstBuyDay;
                    row.LastTradeDay = holding.LastTradeDay;
                    copy.Holdings.Add(row);
                }
            }

            return copy;
        }

        /// <summary>
        /// 归一化：所有数值夹到有限区间、持仓去重去脏。任何损坏存档都不会把 NaN 带进交易路径。
        /// </summary>
        public static void Normalize(BackstopFundState fund)
        {
            if (fund == null)
            {
                return;
            }

            fund.CreditLimit = ClampFinite(fund.CreditLimit, kMinCreditLimit, kMaxCreditLimit, kDefaultCreditLimit);
            fund.Cash = FiniteAtLeast(fund.Cash, 0d);
            fund.HoldingsValue = FiniteAtLeast(fund.HoldingsValue, 0d);
            fund.TotalAsset = FiniteAtLeast(fund.TotalAsset, 0d);
            fund.LastTotalAsset = ClampFinite(fund.LastTotalAsset, 0d, double.MaxValue, fund.CreditLimit);
            if (fund.LastTotalAsset <= 0d)
            {
                fund.LastTotalAsset = fund.Cash > 0d ? fund.Cash : fund.CreditLimit;
            }

            fund.BuyTriggerPercent = ClampFinite(
                fund.BuyTriggerPercent, kMinTriggerPercent, kMaxTriggerPercent, kDefaultTriggerPercent);
            fund.DailyBuyBudget = ClampFinite(
                fund.DailyBuyBudget, kMinDailyBuyBudget, kMaxDailyBuyBudget, kDefaultDailyBuyBudget);
            fund.MaxHoldingPercent = ClampFinite(
                fund.MaxHoldingPercent, kMinMaxHoldingPercent, kMaxMaxHoldingPercent, kDefaultMaxHoldingPercent);
            fund.TakeProfitPercent = ClampFinite(
                fund.TakeProfitPercent, kMinTakeProfitPercent, kMaxTakeProfitPercent, kDefaultTakeProfitPercent);
            fund.DailySellBudget = ClampFinite(
                fund.DailySellBudget, kMinDailySellBudget, kMaxDailySellBudget, kDefaultDailySellBudget);

            fund.DividendCash = FiniteAtLeast(fund.DividendCash, 0d);
            fund.StampDutyPaid = FiniteAtLeast(fund.StampDutyPaid, 0d);
            fund.RealizedPnl = Finite(fund.RealizedPnl);
            fund.DayPnl = Finite(fund.DayPnl);
            fund.TotalPnl = Finite(fund.TotalPnl);
            fund.LastBuyCount = Math.Max(0, fund.LastBuyCount);
            fund.LastSellCount = Math.Max(0, fund.LastSellCount);
            fund.LastBuyNotional = FiniteAtLeast(fund.LastBuyNotional, 0d);
            fund.LastSellNotional = FiniteAtLeast(fund.LastSellNotional, 0d);
            fund.TotalBuyCount = Math.Max(0, fund.TotalBuyCount);
            fund.TotalSellCount = Math.Max(0, fund.TotalSellCount);
            if (fund.Notice == null)
            {
                fund.Notice = string.Empty;
            }

            List<BackstopHoldingState> cleaned = new List<BackstopHoldingState>();
            if (fund.Holdings != null)
            {
                for (int i = 0; i < fund.Holdings.Count; i++)
                {
                    BackstopHoldingState holding = fund.Holdings[i];
                    if (holding == null || string.IsNullOrEmpty(holding.AssetId))
                    {
                        continue;
                    }

                    if (holding.Shares <= 0 || !(holding.AvgCost > 0d)
                        || double.IsNaN(holding.AvgCost) || double.IsInfinity(holding.AvgCost))
                    {
                        continue;
                    }

                    bool duplicate = false;
                    for (int k = 0; k < cleaned.Count; k++)
                    {
                        if (string.Equals(cleaned[k].AssetId, holding.AssetId, StringComparison.OrdinalIgnoreCase))
                        {
                            duplicate = true;
                            break;
                        }
                    }

                    if (duplicate)
                    {
                        continue;
                    }

                    holding.Symbol = holding.Symbol == null ? string.Empty : holding.Symbol;
                    holding.FirstBuyDay = holding.FirstBuyDay < 0 ? -1 : holding.FirstBuyDay;
                    holding.LastTradeDay = holding.LastTradeDay < 0 ? -1 : holding.LastTradeDay;
                    cleaned.Add(holding);
                    if (cleaned.Count >= kMaxHoldings)
                    {
                        break;
                    }
                }
            }

            fund.Holdings = cleaned;
        }

        /// <summary>
        /// 存档校验（读档 / 探针用）：只拒绝"会把 NaN / 负股数带进交易路径"的状态。
        /// 空余额、现金大于额度都合法（卖出回款后现金可以超过初始额度）。
        /// </summary>
        public static bool TryValidatePersistedState(BackstopFundState fund, out string reason)
        {
            reason = string.Empty;
            if (fund == null)
            {
                reason = "托底基金状态缺失";
                return false;
            }

            if (!IsFinite(fund.CreditLimit) || fund.CreditLimit <= 0d)
            {
                reason = "托底额度非法";
                return false;
            }

            if (!IsFinite(fund.Cash) || fund.Cash < 0d)
            {
                reason = "托底现金非法";
                return false;
            }

            if (!IsFinite(fund.BuyTriggerPercent) || !IsFinite(fund.DailyBuyBudget)
                || !IsFinite(fund.MaxHoldingPercent) || !IsFinite(fund.TakeProfitPercent)
                || !IsFinite(fund.DailySellBudget))
            {
                reason = "托底计划参数非法";
                return false;
            }

            if (fund.Holdings == null || fund.Holdings.Count == 0)
            {
                return true;
            }

            List<string> seen = new List<string>();
            for (int i = 0; i < fund.Holdings.Count; i++)
            {
                BackstopHoldingState holding = fund.Holdings[i];
                if (holding == null || string.IsNullOrEmpty(holding.AssetId))
                {
                    reason = "托底持仓缺少标的";
                    return false;
                }

                if (holding.Shares <= 0 || !IsFinite(holding.AvgCost) || holding.AvgCost <= 0d)
                {
                    reason = "托底持仓股数 / 成本非法";
                    return false;
                }

                for (int k = 0; k < seen.Count; k++)
                {
                    if (string.Equals(seen[k], holding.AssetId, StringComparison.OrdinalIgnoreCase))
                    {
                        reason = "托底持仓标的重复";
                        return false;
                    }
                }

                seen.Add(holding.AssetId);
            }

            return true;
        }

        /// <summary>相对参照价的跌幅（%）；数据缺失返回 0。</summary>
        public static double DropPercent(double price, double previousClose)
        {
            if (!(price > 0d) || !(previousClose > 0d)
                || double.IsNaN(price) || double.IsInfinity(price)
                || double.IsNaN(previousClose) || double.IsInfinity(previousClose))
            {
                return 0d;
            }

            return (previousClose - price) / previousClose * 100d;
        }

        /// <summary>
        /// 买入股数：预算 / 整手 / 单只上限三者取小，再向下取整到整手。
        /// 返回 0 表示不足一手，调用方应跳过。
        /// </summary>
        public static int BuyQuantity(double budget, double price, int lotSize, int maxShares)
        {
            if (!(budget > 0d) || !(price > 0d) || maxShares <= 0
                || double.IsNaN(budget) || double.IsInfinity(budget)
                || double.IsNaN(price) || double.IsInfinity(price))
            {
                return 0;
            }

            int lot = lotSize > 0 ? lotSize : BoardAccessRules.MinBuyShares(Board.MainBoard);
            double sharesByBudget = budget / price;
            double cap = Math.Min(sharesByBudget, maxShares);
            if (!(cap >= lot))
            {
                return 0;
            }

            double lots = Math.Floor(cap / lot);
            if (lots <= 0d)
            {
                return 0;
            }

            double quantity = lots * lot;
            if (quantity >= int.MaxValue)
            {
                return int.MaxValue - (int.MaxValue % lot);
            }

            return (int)quantity;
        }

        /// <summary>
        /// 止盈卖出股数：持仓 × kSellFraction，再受单日预算与持仓量约束。
        /// 持仓很小（不足 1 股可卖份额）时一次性清掉。
        /// </summary>
        public static int SellQuantity(int shares, double budget, double price)
        {
            if (shares <= 0 || !(price > 0d) || !(budget > 0d)
                || double.IsNaN(price) || double.IsInfinity(price)
                || double.IsNaN(budget) || double.IsInfinity(budget))
            {
                return 0;
            }

            int byFraction = (int)Math.Floor(shares * kSellFraction);
            if (byFraction <= 0)
            {
                byFraction = shares;
            }

            int byBudget = (int)Math.Floor(budget / price);
            if (byBudget <= 0)
            {
                return 0;
            }

            return Math.Min(shares, Math.Min(byFraction, byBudget));
        }

        /// <summary>单只单日成交名义额上限（按有效深度，避免 1 万亿额度瞬间打穿价格）。</summary>
        public static double DailyNotionalCap(double effectiveDepth, double marketCap)
        {
            double depth = effectiveDepth;
            if (!(depth > 1d) || double.IsNaN(depth) || double.IsInfinity(depth))
            {
                depth = marketCap > 1d ? marketCap * 0.02d : kFallbackDepth;
            }

            if (!(depth > 1d) || double.IsNaN(depth) || double.IsInfinity(depth))
            {
                depth = kFallbackDepth;
            }

            return depth * kDailyDepthFactor;
        }

        public static BackstopHoldingState FindHolding(BackstopFundState fund, string assetId)
        {
            if (fund == null || fund.Holdings == null || string.IsNullOrEmpty(assetId))
            {
                return null;
            }

            for (int i = 0; i < fund.Holdings.Count; i++)
            {
                BackstopHoldingState holding = fund.Holdings[i];
                if (holding != null
                    && string.Equals(holding.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return holding;
                }
            }

            return null;
        }

        private static double ClampFinite(double value, double min, double max, double fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                value = fallback;
            }

            if (value < min)
            {
                value = min;
            }

            if (value > max)
            {
                value = max;
            }

            return value;
        }

        private static double Finite(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
        }

        private static double FiniteAtLeast(double value, double minimum)
        {
            return Math.Max(minimum, Finite(value));
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
