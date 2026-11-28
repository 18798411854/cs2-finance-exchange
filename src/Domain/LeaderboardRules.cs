using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>龙虎榜上榜原因（契约 §二十一 v2.8）。</summary>
    public static class LeaderboardReason
    {
        /// <summary>当日涨跌幅达到阈值。</summary>
        public const string Change = "change";

        /// <summary>当日换手率达到阈值。</summary>
        public const string Turnover = "turnover";

        /// <summary>连续 3 日累计涨跌幅达到阈值。</summary>
        public const string Cumulative = "cumulative";
    }

    /// <summary>龙虎榜设置（契约 §二十一 v2.8）。</summary>
    [Serializable]
    public sealed class LeaderboardSettings
    {
        /// <summary>龙虎榜独立开关（默认开）。</summary>
        public bool Enabled = true;

        /// <summary>当日涨跌幅阈值（%，默认 7；**达到即上榜**，含恰好 7%）。</summary>
        public double ChangeThresholdPercent = 7d;

        /// <summary>
        /// 当日换手率阈值（%，默认 20；换手 = 当日成交量 / <b>自由流通股本</b>）。
        ///
        /// ⚠️ 分母是**自由流通股本**（总股本 − 限售股），不是总股本：
        /// 新股上市初期 70% 股本处于限售期，用总股本做分母会把换手率稀释成极小值，
        /// 龙虎榜永远上不去（玩家视角的"新股换手率异常低"）。
        /// 非新股 / 无限售股时两者相等 ⇒ 旧口径逐位不变。
        /// </summary>
        public double TurnoverThresholdPercent = 20d;

        /// <summary>连续 3 日累计涨跌幅阈值（%，默认 20）。</summary>
        public double CumulativeThresholdPercent = 20d;

        /// <summary>保留最近多少个交易日（默认 10）。</summary>
        public int KeepDays = 10;

        /// <summary>玩家单笔成交达到多少金额才上市民席位（默认 100000）。</summary>
        public double PlayerSeatAmountThreshold = 100000d;

        /// <summary>每日最多上榜条数（Top N，默认 10；1–50）。契约 §二十一 v2.9。</summary>
        public int MaxRows = 10;

        public void Normalize()
        {
            ChangeThresholdPercent = Clamp(ChangeThresholdPercent, 0.1d, 100d);
            TurnoverThresholdPercent = Clamp(TurnoverThresholdPercent, 0.1d, 100d);
            CumulativeThresholdPercent = Clamp(CumulativeThresholdPercent, 0.1d, 300d);
            PlayerSeatAmountThreshold = Clamp(PlayerSeatAmountThreshold, 0d, 1e12d);
            if (KeepDays < 1)
            {
                KeepDays = 1;
            }

            if (KeepDays > 120)
            {
                KeepDays = 120;
            }

            if (MaxRows < 1)
            {
                MaxRows = 1;
            }
            else if (MaxRows > 50)
            {
                MaxRows = 50;
            }
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value))
            {
                return min;
            }

            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }

    /// <summary>一个席位（契约 §二十一 v2.8）。</summary>
    [Serializable]
    public sealed class LeaderboardSeat
    {
        public string Name;
        public double Amount;
        /// <summary>是否是玩家自己的席位。</summary>
        public bool IsPlayer;

        public LeaderboardSeat()
        {
            Name = string.Empty;
        }
    }

    /// <summary>一条龙虎榜记录（契约 §二十一 v2.8）。</summary>
    [Serializable]
    public sealed class LeaderboardEntry
    {
        public int DayIndex;
        public string AssetId;
        public string Symbol;
        /// <summary>上榜原因（见 <see cref="LeaderboardReason"/>）。</summary>
        public string Reason;
        public double ChangePercent;
        public double TurnoverPercent;
        public double Cumulative3DayPercent;
        /// <summary>当日成交额（席位金额之和的上界）。</summary>
        public double TurnoverAmount;
        public List<LeaderboardSeat> BuySeats;
        public List<LeaderboardSeat> SellSeats;

        public LeaderboardEntry()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Reason = string.Empty;
            BuySeats = new List<LeaderboardSeat>();
            SellSeats = new List<LeaderboardSeat>();
        }
    }

    /// <summary>
    /// **龙虎榜规则**（契约 §二十一 v2.9）：纯函数 —— 门控、上榜判定、真实席位分摊、滚动保留。
    ///
    /// **门控（关键）**：只有 `EnableTradingHours == true` **且** 龙虎榜开关打开时才计算与记录；
    /// 关闭时段限制时**零计算、零记录**（快照里也不会出现内容）✓ —— 这是玩家明确要求 ✓
    ///
    /// **v2.9 席位口径（重要）**：席位**不再**来自硬编码券商名池与固定比例，
    /// 而是用**真实**市民三桶（散户 / 大户 / 机构）在该标的上的真实权重，
    /// 分摊该标的**当日真实净持股变动名义额**（`|ΔHeldShares| × Price`）。
    /// 因此不同标的的席位金额占比天然不同（权重是逐标的、逐日变化的真实值）。
    /// </summary>
    public static class LeaderboardRules
    {
        /// <summary>玩家自己的席位名（**固定文案**，界面直接显示）。</summary>
        public const string PlayerSeatName = "你的席位（个人）";

        /// <summary>散户桶席位名（真实资金桶，不是虚构营业部）。</summary>
        public const string RetailSeatName = "散户";

        /// <summary>大户桶席位名。</summary>
        public const string AffluentSeatName = "大户";

        /// <summary>机构桶席位名。</summary>
        public const string InstitutionSeatName = "机构";

        /// <summary>
        /// 对手盘席位名：某一侧的真实资金净额必然有**等量对手方**（交易所净额守恒），
        /// 差额由「市场其余持仓」（总股本 − 市民持股）承担，因此它是**可推导的真实量**，
        /// 而不是虚构席位。
        /// </summary>
        public const string CounterpartySeatName = "市场其余（对手盘）";

        /// <summary>真实资金桶席位名的集合（界面/断言用）；不含玩家与对手盘。</summary>
        public static readonly string[] BucketSeatNames = new string[]
        {
            RetailSeatName,
            AffluentSeatName,
            InstitutionSeatName,
        };

        /// <summary>
        /// 把一段真实名义额按**该标的的真实三桶权重**拆成三份（纯函数，便于单测）。
        /// 权重先做安全归一：负数/NaN 记 0；三者之和 ≤ 0（旧存档缺字段）⇒ 退化为等分。
        /// </summary>
        public static void SplitByBucketWeights(
            double total,
            double retailWeight,
            double affluentWeight,
            double institutionWeight,
            out double retail,
            out double affluent,
            out double institution)
        {
            retail = 0d;
            affluent = 0d;
            institution = 0d;
            if (double.IsNaN(total) || total <= 0d)
            {
                return;
            }

            double r = SafeWeight(retailWeight);
            double a = SafeWeight(affluentWeight);
            double i = SafeWeight(institutionWeight);
            double sum = r + a + i;
            if (sum <= 0.0000001d)
            {
                // 旧存档没有三桶权重 ⇒ 等分（而不是编造比例）
                retail = total / 3d;
                affluent = total / 3d;
                institution = total - retail - affluent;
                return;
            }

            retail = total * (r / sum);
            affluent = total * (a / sum);
            institution = total - retail - affluent;   // 尾差归最后一桶 ⇒ 三者之和恒等于 total
        }

        private static double SafeWeight(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d)
            {
                return 0d;
            }

            return value;
        }

        /// <summary>席位名是否属于「真实资金桶」（玩家 / 对手盘不算）。</summary>
        public static bool IsBucketSeatName(string name)
        {
            for (int i = 0; i < BucketSeatNames.Length; i++)
            {
                if (string.Equals(BucketSeatNames[i], name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>是否**应当计算/记录**龙虎榜（两个开关都必须开）。</summary>
        public static bool IsEnabled(bool tradingHoursEnabled, LeaderboardSettings settings)
        {
            if (!tradingHoursEnabled)
            {
                return false;   // 关闭时段限制 ⇒ 零计算、零记录
            }

            LeaderboardSettings effective = settings ?? new LeaderboardSettings();
            return effective.Enabled;
        }

        /// <summary>
        /// 判定上榜原因（达到阈值即上榜，**恰好等于阈值也算上榜** ✓）。
        /// 优先级：涨跌幅 → 换手率 → 3 日累计（便于界面显示单一原因）。
        /// 不上榜返回 null。
        /// </summary>
        public static string EvaluateReason(
            double changePercent,
            double turnoverPercent,
            double cumulative3DayPercent,
            LeaderboardSettings settings)
        {
            LeaderboardSettings effective = settings ?? new LeaderboardSettings();
            effective.Normalize();

            if (Math.Abs(changePercent) >= effective.ChangeThresholdPercent)
            {
                return LeaderboardReason.Change;
            }

            if (turnoverPercent >= effective.TurnoverThresholdPercent)
            {
                return LeaderboardReason.Turnover;
            }

            if (Math.Abs(cumulative3DayPercent) >= effective.CumulativeThresholdPercent)
            {
                return LeaderboardReason.Cumulative;
            }

            return null;
        }

        /// <summary>
        /// 3 日累计涨跌幅（%）：把最近 3 个交易日的日收益率按复利合成。
        /// 不足 3 日 ⇒ 用现有天数（不做无中生有）。
        /// </summary>
        public static double Cumulative3DayPercent(IList<double> dailyReturns)
        {
            if (dailyReturns == null || dailyReturns.Count == 0)
            {
                return 0d;
            }

            int start = dailyReturns.Count > 3 ? dailyReturns.Count - 3 : 0;
            double factor = 1d;
            for (int i = start; i < dailyReturns.Count; i++)
            {
                double value = dailyReturns[i];
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    return 0d;
                }

                factor *= (1d + value);
            }

            return (factor - 1d) * 100d;
        }

        /// <summary>玩家成交是否够大，能上市民席位（小额不上榜 ✓）。</summary>
        public static bool ShouldPlayerAppear(double notional, LeaderboardSettings settings)
        {
            LeaderboardSettings effective = settings ?? new LeaderboardSettings();
            effective.Normalize();
            if (double.IsNaN(notional) || notional <= 0d)
            {
                return false;
            }

            return notional >= effective.PlayerSeatAmountThreshold;
        }

        /// <summary>滚动保留：只留最近 <see cref="LeaderboardSettings.KeepDays"/> 个交易日，返回移除条数。</summary>
        public static int PruneToKeepDays(List<LeaderboardEntry> entries, LeaderboardSettings settings)
        {
            if (entries == null || entries.Count == 0)
            {
                return 0;
            }

            LeaderboardSettings effective = settings ?? new LeaderboardSettings();
            effective.Normalize();

            // 按日聚合成"有记录的唯一交易日"，保留最近 N 天。
            List<int> days = new List<int>();
            for (int i = 0; i < entries.Count; i++)
            {
                LeaderboardEntry entry = entries[i];
                if (entry == null)
                {
                    continue;
                }

                if (!days.Contains(entry.DayIndex))
                {
                    days.Add(entry.DayIndex);
                }
            }

            days.Sort();
            if (days.Count <= effective.KeepDays)
            {
                return 0;
            }

            int cutoff = days[days.Count - effective.KeepDays];
            int removed = 0;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (entries[i] == null || entries[i].DayIndex < cutoff)
                {
                    entries.RemoveAt(i);
                    removed += 1;
                }
            }

            return removed;
        }

        /// <summary>
        /// 席位守恒自检：买入总额与卖出总额之差应在一个容差内（同一批成交的两端）。
        /// 容差 = `max(1, 总额的 1%)`。
        /// </summary>
        public static bool SeatsBalance(List<LeaderboardSeat> buySeats, List<LeaderboardSeat> sellSeats)
        {
            double buy = Sum(buySeats);
            double sell = Sum(sellSeats);
            double tol = Math.Max(1d, Math.Max(buy, sell) * 0.01d);
            return Math.Abs(buy - sell) <= tol;
        }

        /// <summary>席位金额之和（用于断言"不超过当日成交额"）。</summary>
        public static double Sum(List<LeaderboardSeat> seats)
        {
            if (seats == null)
            {
                return 0d;
            }

            double total = 0d;
            for (int i = 0; i < seats.Count; i++)
            {
                if (seats[i] != null)
                {
                    total += seats[i].Amount;
                }
            }

            return total;
        }
    }
}
