using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **可转债**（玩法 E，口径定稿 2026-11-06 用户「按推荐生成」）—— 纯计算，不碰任何引擎状态。
    ///
    /// 它是模组里**第一条可以把「债」变成「股」的资产**：向下有债底（最差当债券持到期），
    /// 向上有转股期权（正股越过转股价就跟着涨），中间还有强赎/回售两个提前结束的按钮。
    ///
    /// 口径（每条都能被单测钉死）：
    ///
    /// ① **债底与城投债对齐**：发行价直接用 <c>CityBondRules.PricePercent</c>，
    ///    票息 = 城投票息 × <see cref="kCouponDiscount"/>（0.6，期权价值补偿）。
    ///    玩家因此可以拿「转债 vs 纯债」直接比：少拿的那部分票息就是他为转股权付的钱。
    /// ② **期限 5 年（1825 日）**，**不复用城投的 settings** ——
    ///    <c>CityBondSettings.Normalize</c> 把 TermDays 夹在 30~1080，共用了会被静默截成 3 年。
    /// ③ **强赎 105% / 回售 103%（刻意让强赎价更高）**：
    ///    反过来（回售 > 强赎）会构成无风险套利 —— 涨了被强赎、跌了去回售，两头都赚还白拿票息。
    ///
    /// ⚠️ v1 明确不做：转股价的除权调整、二级市场交易、市民参与。
    /// </summary>
    public static class ConvertibleBondRules
    {
        /// <summary>面值（元/张）。</summary>
        public const double kParValue = 100d;

        /// <summary>期限（游戏日）：5 年。**故意不用 CityBondSettings 的 1080 上限**。</summary>
        public const int kTermDays = 1825;

        /// <summary>票息折扣：可转债票息 = 同评级城投票息 × 0.6（A 股实测 50%~70%）。</summary>
        public const double kCouponDiscount = 0.6d;

        /// <summary>转股价溢价率下限（5%）。</summary>
        public const double kPremiumMin = 0.05d;

        /// <summary>转股价溢价率上限（15%）。</summary>
        public const double kPremiumMax = 0.15d;

        /// <summary>强赎触发倍数：连续 30 日收盘 ≥ 转股价 × 130%。</summary>
        public const double kForcedTriggerRatio = 1.30d;

        /// <summary>回售触发倍数：连续 30 日收盘 &lt; 转股价 × 70%。</summary>
        public const double kPutTriggerRatio = 0.70d;

        /// <summary>触发所需的连续天数。</summary>
        public const int kStreakDays = 30;

        /// <summary>强赎价（面值的 105%）。高于回售价是**故意的**，见类注释 ③。</summary>
        public const double kForcedRedeemPercent = 105d;

        /// <summary>回售价（面值的 103%）。</summary>
        public const double kPutBackPercent = 103d;

        /// <summary>每只正股最多一张转债（口径 ④：按标的各一张）。</summary>
        public const int kBondsPerAsset = 1;

        /// <summary>界面最多展示多少张（cap 理由：每标的最多一张，20 条覆盖全部可交易标的仍有富余）。</summary>
        public const int kMaxRows = 20;

        /// <summary>票息 = 同评级城投票息 × 0.6（下限 0，不允许负票息）。</summary>
        public static double CouponPercent(double cityBondCouponPercent)
        {
            if (cityBondCouponPercent <= 0d)
            {
                return 0d;
            }

            return cityBondCouponPercent * kCouponDiscount;
        }

        /// <summary>转股价 = 20 日均价 × (1 + 溢价率)。均价非正时返回 0（表示无法定价）。</summary>
        public static double ConversionPrice(double averagePrice20d, double premium)
        {
            if (averagePrice20d <= 0d)
            {
                return 0d;
            }

            double p = premium;
            if (p < kPremiumMin)
            {
                p = kPremiumMin;
            }

            if (p > kPremiumMax)
            {
                p = kPremiumMax;
            }

            return Math.Round(averagePrice20d * (1d + p), 2);
        }

        /// <summary>
        /// 转股价溢价率：由标的 id 的 **FNV-1a 稳定哈希**给出 5%~15%。
        /// 不能用 Random / string.GetHashCode()：同一只票重进游戏必须是同一个转股价，
        /// 否则玩家算出来的转股价值每天都不一样，等于没法判断该不该买。
        /// </summary>
        public static double PremiumFor(string assetId)
        {
            return kPremiumMin + (kPremiumMax - kPremiumMin) * StableHash01(assetId);
        }

        /// <summary>转换比例：每张（面值 100）能换几股。转股价非正返回 0。</summary>
        public static double ConversionRatio(double conversionPrice)
        {
            if (conversionPrice <= 0d)
            {
                return 0d;
            }

            return kParValue / conversionPrice;
        }

        /// <summary>转股能拿到的股数（向下取整：宁可少给一股，也不凭空多给）。</summary>
        public static long SharesFor(double faceValue, double conversionPrice)
        {
            if (faceValue <= 0d || conversionPrice <= 0d)
            {
                return 0L;
            }

            long shares = (long)Math.Floor(faceValue / conversionPrice);

            return shares > 0L ? shares : 0L;
        }

        /// <summary>
        /// 转股的**零头退还**：面值 − 股数 × 转股价。
        /// 这一项是守恒等式的关键 —— 不退还就是吞掉玩家零头（实测小数面值必然出现）。
        /// </summary>
        public static double OddCash(double faceValue, long shares, double conversionPrice)
        {
            double used = (double)shares * conversionPrice;
            double odd = faceValue - used;

            if (odd < 0d)
            {
                return 0d;
            }

            return Math.Round(odd, 2);
        }

        /// <summary>转股价值（每股）：正股价 ÷ 转股价 × 面值。用于界面显示"转股划不划算"。</summary>
        public static double ConversionValue(double price, double conversionPrice)
        {
            if (price <= 0d || conversionPrice <= 0d)
            {
                return 0d;
            }

            return Math.Round(kParValue * price / conversionPrice, 2);
        }

        /// <summary>
        /// 推进一天的两个连击计数（强赎 / 回售共用一次遍历）。
        /// **不满足条件立刻归零**：跨过一次回调还能凑够 30 天就不是"连续"了。
        /// </summary>
        public static void AdvanceStreaks(ConvertibleBondAsset bond, double price)
        {
            if (bond == null || bond.ConversionPrice <= 0d || price <= 0d)
            {
                return;
            }

            double ratio = price / bond.ConversionPrice;

            if (ratio >= kForcedTriggerRatio)
            {
                bond.Above130Streak += 1;
            }
            else
            {
                bond.Above130Streak = 0;
            }

            if (ratio < kPutTriggerRatio)
            {
                bond.Below70Streak += 1;
            }
            else
            {
                bond.Below70Streak = 0;
            }
        }

        /// <summary>是否满足强赎（连续 30 日 ≥ 130%）。</summary>
        public static bool ShouldForceRedeem(ConvertibleBondAsset bond)
        {
            return bond != null && !bond.ForcedRedeemed && bond.Above130Streak >= kStreakDays;
        }

        /// <summary>是否满足回售（连续 30 日 &lt; 70%）。</summary>
        public static bool ShouldPutBack(ConvertibleBondAsset bond)
        {
            return bond != null && !bond.PutBack && bond.Below70Streak >= kStreakDays;
        }

        /// <summary>强赎兑付金额（面值的 105%）。</summary>
        public static double ForcedRedeemAmount(double faceValue)
        {
            if (faceValue <= 0d)
            {
                return 0d;
            }

            return Math.Round(faceValue * kForcedRedeemPercent / 100d, 2);
        }

        /// <summary>回售兑付金额（面值的 103%）。</summary>
        public static double PutBackAmount(double faceValue)
        {
            if (faceValue <= 0d)
            {
                return 0d;
            }

            return Math.Round(faceValue * kPutBackPercent / 100d, 2);
        }

        /// <summary>FNV-1a → [0,1)。与 DividendRules 同一手法，保证跨进程稳定。</summary>
        private static double StableHash01(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return 0d;
            }

            uint hash = 2166136261u;
            for (int i = 0; i < key.Length; i++)
            {
                hash ^= key[i];
                hash *= 16777619u;
            }

            return (hash % 10000u) / 10000d;
        }
    }

    /// <summary>
    /// 单张可转债的引擎状态（存盘）。
    /// 口径 ④「按标的各一张」：AssetId 就是主键，同一只正股不会出现第二条。
    /// </summary>
    public class ConvertibleBondAsset
    {
        public string AssetId = string.Empty;
        public string Symbol = string.Empty;

        /// <summary>转股价（元/股）。</summary>
        public double ConversionPrice;

        /// <summary>玩家持有的面值合计（元）。</summary>
        public double PlayerFaceValue;

        /// <summary>票息（%）。</summary>
        public double CouponPercent;

        public int IssueDay;
        public int MaturityDay;

        /// <summary>连续 ≥ 转股价×130% 的天数（强赎判定）。</summary>
        public int Above130Streak;

        /// <summary>连续 &lt; 转股价×70% 的天数（回售判定）。</summary>
        public int Below70Streak;

        public bool ForcedRedeemed;
        public bool PutBack;
    }

    /// <summary>可转债集合（只增字段即向后兼容，不升 kSchemaVersion）。</summary>
    public class ConvertibleBondBook
    {
        public List<ConvertibleBondAsset> Bonds = new List<ConvertibleBondAsset>();

        public void EnsureInitialized()
        {
            if (Bonds == null)
            {
                Bonds = new List<ConvertibleBondAsset>();
            }
        }

        public ConvertibleBondAsset Find(string assetId)
        {
            EnsureInitialized();

            for (int i = 0; i < Bonds.Count; i++)
            {
                if (string.Equals(Bonds[i].AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return Bonds[i];
                }
            }

            return null;
        }

        public ConvertibleBondAsset Ensure(string assetId, string symbol)
        {
            ConvertibleBondAsset existing = Find(assetId);
            if (existing != null)
            {
                return existing;
            }

            EnsureInitialized();

            ConvertibleBondAsset created = new ConvertibleBondAsset();
            created.AssetId = assetId ?? string.Empty;
            created.Symbol = symbol ?? string.Empty;
            Bonds.Add(created);

            return created;
        }
    }

    /// <summary>可转债的只读视图行（写快照用，字段名对齐 types.ts 的 ConvertibleBondRowView）。</summary>
    public sealed class ConvertibleBondRow
    {
        public string AssetId;
        public string Symbol;
        public double ConversionPrice;
        public double ConversionRatio;
        public double ConversionValue;
        public double PlayerFaceValue;
        public double CouponPercent;
        public int IssueDay;
        public int MaturityDay;
        public int DaysToMaturity;
        public int Above130Streak;
        public int Below70Streak;
        public bool ForcedRedeemed;
        public bool PutBack;

        public ConvertibleBondRow()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
        }
    }
}
