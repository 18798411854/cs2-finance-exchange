using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **季度财报**（0.7.0 之后的下一块玩法）—— 纯计算，不碰任何引擎状态。
    ///
    /// 为什么要有它：现在玩家看盘只能看技术面（K 线、成交量、异动）与事件面（并购、政策、ST），
    /// **没有任何"这家公司到底赚不赚钱"的信息线**。估值锚 <c>FairValue</c> 由城市因子推动，
    /// 玩家看不到它为什么动，也无法"赌业绩"。真实市场里最容易形成观点、也最容易被打脸的，
    /// 恰恰是业绩预告→财报落地这一段。
    ///
    /// 口径（每条都能被单测钉死）：
    ///
    /// ① **季度 = 30 游戏日**，与分红同一节奏；每只标的按 id 稳定哈希**错峰**到期
    ///   （否则 14 只股票同一天全发预告，界面会像过年）。
    /// ② **预告在前、财报在后**：财报前 <see cref="kGuidanceLeadDays"/> 天出业绩预告（区间 low~high），
    ///   预告带独立噪声 ⇒ 与最终实际值**不相等**，这正是可交易的信息差，不是 bug。
    /// ③ **实际 EPS 由基准 × 稳定噪声给出**：同一个 (assetId, 季度) 必须永远算出同一个数，
    ///   否则读档后业绩会变，玩家没法复盘。用 FNV-1a，不用 <c>string.GetHashCode()</c>
    ///   （.NET 的字符串哈希每进程随机化，读档会跳变 —— 分红那边已经踩过这个坑）。
    /// ④ **差异 → 估值重定标**：<see cref="ReRateFactor"/> 把 surprise 换成 FairValue 的乘数，
    ///   夹在 [0.75, 1.25]；surprise 为 0 时**恰好** 1.0（不许有小幅漂移，否则每次财报都在偷偷改估值）。
    /// ⑤ **不创造任何钱**：财报只改估值锚与情绪，不碰现金 —— 所以它对守恒零风险。
    /// </summary>
    public static class EarningsRules
    {
        /// <summary>季度长度（游戏日），与分红同节奏。</summary>
        public const int kQuarterDays = 30;

        /// <summary>财报前多少天出业绩预告。</summary>
        public const int kGuidanceLeadDays = 5;

        /// <summary>surprise → 估值重定标的强度（surprise 20% ⇒ 估值 +9%）。</summary>
        public const double kReRateStrength = 0.45d;

        /// <summary>单次财报对估值锚的最大改动（±25%），防止一次财报把价格打飞。</summary>
        public const double kMaxReRate = 0.25d;

        /// <summary>财报实际值的噪声幅度（±35%）：业绩本来就会超预期/暴雷。</summary>
        public const double kActualNoise = 0.35d;

        /// <summary>业绩预告的噪声幅度（±20%）：预告比实际准，但不会准到没有信息差。</summary>
        public const double kGuidanceNoise = 0.20d;

        /// <summary>基准净利率：用价格 × 这个比例估 EPS（不同板块同一量级，避免界面出现离谱 P/E）。</summary>
        public const double kNetMarginAnchor = 0.055d;

        /// <summary>财报日偏移：同一天最多几只标的扎堆（这里不硬限，靠错峰自然分散）。</summary>
        public static int ReportOffset(string assetId)
        {
            uint hash = Fnv1a(assetId == null ? string.Empty : assetId, 0x5EEDu);
            return (int)(hash % (uint)kQuarterDays);
        }

        /// <summary>财报日：day 与偏移同余。</summary>
        public static bool IsReportDay(string assetId, int day)
        {
            if (day < 0)
            {
                return false;
            }

            return day % kQuarterDays == ReportOffset(assetId);
        }

        /// <summary>业绩预告日：财报日前 <see cref="kGuidanceLeadDays"/> 天（含）。</summary>
        public static bool IsGuidanceDay(string assetId, int day)
        {
            int report = NextReportDay(assetId, day);
            if (report < 0)
            {
                return false;
            }

            return report - day == kGuidanceLeadDays;
        }

        /// <summary>从 day 起（含当天）的下一个财报日。</summary>
        public static int NextReportDay(string assetId, int day)
        {
            if (day < 0)
            {
                return -1;
            }

            int offset = ReportOffset(assetId);
            int delta = (offset - (day % kQuarterDays) + kQuarterDays) % kQuarterDays;
            return day + delta;
        }

        /// <summary>季度序号（用于"第几季报"，从 0 开始按绝对日数算）。</summary>
        public static int QuarterIndex(string assetId, int day)
        {
            if (day < 0)
            {
                return 0;
            }

            return day / kQuarterDays;
        }

        /// <summary>基准每股收益：价格 × 锚定净利率，价格 ≤0 返回 0。</summary>
        public static double BaselineEps(double price)
        {
            if (!(price > 0d) || double.IsNaN(price))
            {
                return 0d;
            }

            return price * kNetMarginAnchor;
        }

        /// <summary>实际 EPS：基准 × (1 + 稳定噪声)，同一 (assetId, 季度) 恒定。</summary>
        public static double ActualEps(string assetId, int day, double baselineEps)
        {
            if (!(baselineEps > 0d))
            {
                return 0d;
            }

            double noise = (StableUnit(assetId, QuarterIndex(assetId, day), 11) * 2d - 1d) * kActualNoise;
            double eps = baselineEps * (1d + noise);
            return eps > 0d ? eps : 0d;
        }

        /// <summary>预告区间下沿。</summary>
        public static double GuidanceLow(string assetId, int day, double baselineEps)
        {
            if (!(baselineEps > 0d))
            {
                return 0d;
            }

            double noise = (StableUnit(assetId, QuarterIndex(assetId, day), 23) * 2d - 1d) * kGuidanceNoise;
            double eps = baselineEps * (1d + noise) * (1d - kGuidanceNoise * 0.5d);
            return eps > 0d ? eps : 0d;
        }

        /// <summary>预告区间上沿。</summary>
        public static double GuidanceHigh(string assetId, int day, double baselineEps)
        {
            if (!(baselineEps > 0d))
            {
                return 0d;
            }

            double noise = (StableUnit(assetId, QuarterIndex(assetId, day), 23) * 2d - 1d) * kGuidanceNoise;
            double eps = baselineEps * (1d + noise) * (1d + kGuidanceNoise * 0.5d);
            return eps > 0d ? eps : 0d;
        }

        /// <summary>预告中值（界面显示"预计每股 X 元"）。</summary>
        public static double GuidanceMid(string assetId, int day, double baselineEps)
        {
            double low = GuidanceLow(assetId, day, baselineEps);
            double high = GuidanceHigh(assetId, day, baselineEps);
            return (low + high) * 0.5d;
        }

        /// <summary>surprise：实际相对预告中值的变化比例（预告中值为 0 时返回 0）。</summary>
        public static double SurprisePercent(double actualEps, double guidanceMid)
        {
            if (!(guidanceMid > 0d) || double.IsNaN(actualEps))
            {
                return 0d;
            }

            return (actualEps - guidanceMid) / guidanceMid;
        }

        /// <summary>surprise → 估值锚乘数：1 + clamp(0.45 × surprise, ±0.25)。surprise=0 时恰好 1。</summary>
        public static double ReRateFactor(double surprisePercent)
        {
            if (double.IsNaN(surprisePercent))
            {
                return 1d;
            }

            double raw = surprisePercent * kReRateStrength;
            if (raw > kMaxReRate)
            {
                raw = kMaxReRate;
            }
            else if (raw < -kMaxReRate)
            {
                raw = -kMaxReRate;
            }

            return 1d + raw;
        }

        /// <summary>市盈率：价格 / 年化每股收益（季度 × 4）；EPS ≤0 返回 0（表示无意义）。</summary>
        public static double PeRatio(double price, double quarterEps)
        {
            double annual = quarterEps * 4d;
            if (!(annual > 0d) || !(price > 0d))
            {
                return 0d;
            }

            return price / annual;
        }

        /// <summary>业绩定性标签（界面直接用中文，不在前端拼）。</summary>
        public static string SurpriseLabel(double surprisePercent)
        {
            if (surprisePercent >= 0.20d)
            {
                return "大幅预增";
            }

            if (surprisePercent >= 0.05d)
            {
                return "略超预期";
            }

            if (surprisePercent <= -0.20d)
            {
                return "业绩暴雷";
            }

            if (surprisePercent <= -0.05d)
            {
                return "不及预期";
            }

            return "符合预期";
        }

        /// <summary>FNV-1a 稳定哈希（同一输入跨进程、跨存档恒定）。</summary>
        public static uint Fnv1a(string text, uint salt)
        {
            uint hash = 2166136261u ^ salt;
            if (text == null)
            {
                return hash;
            }

            for (int i = 0; i < text.Length; i++)
            {
                hash ^= text[i];
                hash *= 16777619u;
            }

            return hash;
        }

        /// <summary>[0,1) 稳定单位值：同样的 (id, 季度, salt) 永远同一个数。</summary>
        public static double StableUnit(string assetId, int quarter, int salt)
        {
            uint hash = Fnv1a(assetId, (uint)(salt * 2654435761u));
            hash = Fnv1a(quarter.ToString(), hash);
            return (hash % 1000000u) / 1000000d;
        }
    }

    /// <summary>某只标的的财报滚动状态（随存档往返）。</summary>
    public sealed class EarningsAssetStateData
    {
        public string AssetId;
        public string Symbol;

        /// <summary>上一次真正披露的财报日（-1 = 还没披露过）。</summary>
        public int LastReportDay = -1;

        /// <summary>上一次实际 EPS 与 surprise（复盘用）。</summary>
        public double LastActualEps;
        public double LastSurprisePercent;

        /// <summary>已发出、尚未被财报兑现的业绩预告区间（0 = 没有在途预告）。</summary>
        public double GuidanceLow;
        public double GuidanceHigh;

        /// <summary>这份预告指向的财报日（-1 = 没有在途预告）。</summary>
        public int GuidanceForDay = -1;

        public EarningsAssetStateData()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>一次已披露的财报（界面「最近财报」直接显示）。</summary>
    public sealed class EarningsRecord
    {
        public int DayIndex;
        public string AssetId;
        public string Symbol;
        public double GuidanceLow;
        public double GuidanceHigh;
        public double GuidanceMid;
        public double ActualEps;
        public double SurprisePercent;
        public double FairValueFactor;
        public double PriceAtReport;

        public EarningsRecord()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }

    /// <summary>财报整块状态（随存档往返，见 ExchangeStateData.Earnings）。</summary>
    public sealed class EarningsStateData
    {
        public List<EarningsRecord> Records = new List<EarningsRecord>();
        public List<EarningsAssetStateData> Assets = new List<EarningsAssetStateData>();

        /// <summary>最多保留多少条披露记录（界面只看最近 12 条）。</summary>
        public const int kMaxRecords = 12;

        public void EnsureInitialized()
        {
            if (Records == null)
            {
                Records = new List<EarningsRecord>();
            }

            if (Assets == null)
            {
                Assets = new List<EarningsAssetStateData>();
            }
        }

        public EarningsAssetStateData EnsureAsset(string assetId, string symbol)
        {
            EnsureInitialized();
            for (int i = 0; i < Assets.Count; i++)
            {
                if (string.Equals(Assets[i].AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return Assets[i];
                }
            }

            EarningsAssetStateData created = new EarningsAssetStateData();
            created.AssetId = assetId ?? string.Empty;
            created.Symbol = symbol ?? string.Empty;
            Assets.Add(created);
            return created;
        }
    }

}
