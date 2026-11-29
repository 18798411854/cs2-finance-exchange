using System;

namespace FinanceExchange.Domain
{
    /// <summary>市债券（契约 §二十 v2.7）：玩家的买卖/兑付结果码。</summary>
    public static class CityBondStatus
    {
        public const string Ok = "ok";
        public const string Disabled = "disabled";
        public const string InvalidAmount = "invalidAmount";
        public const string InsufficientFunds = "insufficientFunds";     // 买不起
        public const string InsufficientHolding = "insufficientHolding"; // 卖超过持有
        public const string NoActiveBond = "noActiveBond";               // 当前没有在发的债券
        /// <summary>上一期债券仍未了结（在发或还有未兑付持仓）—— A011 二轮新增。</summary>
        public const string BondNotSettled = "bondNotSettled";
    }

    /// <summary>市债券设置（契约 §二十 v2.7）。</summary>
    [Serializable]
    public sealed class CityBondSettings
    {
        /// <summary>总开关（默认开）。</summary>
        public bool Enabled = true;

        /// <summary>票息基数（% 年化，默认 4.0；范围 0–20）。</summary>
        public double CouponBasePercent = 4.0d;

        /// <summary>票息随信誉的浮动（%）：信誉差 ⇒ 票息高（城投风险溢价）。范围 0–20，默认 4。</summary>
        public double CouponCreditSpreadPercent = 4.0d;

        /// <summary>债券期限（游戏日，默认 360；范围 30–1080）。</summary>
        public int TermDays = 360;

        /// <summary>每期发行面值上限（= 市财政 × 系数；0–2，默认 0.5）。</summary>
        public double IssueCapFactor = 0.5d;

        /// <summary>到期是否自动续发（默认 false：到期兑付后需要重新发行）。</summary>
        public bool AutoRenew = false;

        /// <summary>
        /// **城市自动发行债券**（默认 **开**，契约 §二十 v2.11）：没有在发债券且有额度时
        /// 自动发行一笔（发行上限的 50%）—— 否则新开局/存档里**根本没有债券可买** ✗（玩家实测反馈）。
        /// </summary>
        public bool AutoIssue = true;

        /// <summary>市民参与债券交易的参与度（0–1，默认 0.5）。设 0 ⇒ 市民完全不参与。</summary>
        public double CitizenParticipation = 0.5d;

        /// <summary>市民每日净流入的上限系数（占发行总量的比例，默认 0.05）。</summary>
        public double CitizenFlowFactor = 0.05d;

        public void Normalize()
        {
            CouponBasePercent = Clamp(CouponBasePercent, 0d, 20d);
            CouponCreditSpreadPercent = Clamp(CouponCreditSpreadPercent, 0d, 20d);
            IssueCapFactor = Clamp(IssueCapFactor, 0d, 2d);
            if (TermDays < 30)
            {
                TermDays = 30;
            }

            if (TermDays > 1080)
            {
                TermDays = 1080;
            }
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value) || value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }

    /// <summary>一支在发的市债券（进存档 + 进快照，契约 §二十 v2.7）。</summary>
    [Serializable]
    public sealed class CityBondState
    {
        /// <summary>是否在发（false = 已兑付/未发行）。</summary>
        public bool Active;

        /// <summary>发行总量（面值合计）。</summary>
        public double IssueTotal;

        /// <summary>玩家持有的面值。</summary>
        public double PlayerHolding;

        /// <summary>持仓面值 × 买入日的加权和；-1 表示旧档未记录，回落到发行日。</summary>
        public double PlayerHoldingDayWeight = -1d;
        public double CitizenHoldingDayWeight = -1d;

        /// <summary>票息（% 年化）。</summary>
        public double CouponPercent;

        /// <summary>发行日 / 到期日（游戏日）。</summary>
        public int IssueDay = -1;
        public int MaturityDay = -1;

        /// <summary>发行价（面值 100 元的百分比定价，100 = 平价）。</summary>
        public double IssuePricePercent = 100d;

        /// <summary>累计兑付给玩家的票息（记账用）。</summary>
        public double TotalCouponPaid;

        /// <summary>玩家累计买入/卖出面值（诊断用）。</summary>
        public double TotalBought;
        public double TotalSold;

        /// <summary>
        /// **市民合计持有的面值**（契约 §二十 v2.12，聚合模拟）。
        /// 玩家可买量 = `发行总量 − 玩家持有 − 市民持有` ⇒ 市民买了玩家就买不到 ✓（不超发）。
        /// </summary>
        public double CitizenHolding;

        /// <summary>市民侧最近一次结算的游戏日（同一天只结算一次）。</summary>
        public int CitizenLastFlowDay = -1;

        /// <summary>累计付给市民的票息（与玩家的分开记账，便于解释成本）。</summary>
        public double CitizenCouponPaid;

        /// <summary>最近一次市民净流入（+ = 市民净买入，− = 净卖出）。</summary>
        public double CitizenNetFlow;
    }

    /// <summary>
    /// **市债券规则**（契约 §二十 v2.7）：纯函数 —— 定价、收益率、票息、兑付。
    ///
    /// **口径**：
    /// * 债券以**面值 100** 为基准，价格用"面值百分比"表示（90 = 折价发行）；
    /// * 价格随**财政恶化/信誉下降**而下跌（收益率上升）✓；
    /// * 票息按 360 日折算，逐日计提；到期一次性**兑付本金 + 已计提票息**；
    /// * 玩家持有的债券**豁免交割日**（交割只作用于市民侧，本就不涉及债券 ✓）。
    /// </summary>
    public static class CityBondRules
    {
        /// <summary>面值基准。</summary>
        public const double kParValue = 100d;

        /// <summary>票息（% 年化）：信誉越差 ⇒ 票息越高（城投风险溢价）。</summary>
        public static double CouponPercent(double credit, CityBondSettings settings)
        {
            CityBondSettings effective = settings ?? new CityBondSettings();
            effective.Normalize();
            double safe = Clamp01(credit);
            return effective.CouponBasePercent + effective.CouponCreditSpreadPercent * (1d - safe);
        }

        /// <summary>
        /// **定价**：以"票息相对基准"折价/溢价 + 财政健康度修正，夹在 [50, 120]。
        /// 信誉差 ⇒ 价格低（收益率高）✓ 单调。
        /// </summary>
        public static double PricePercent(double credit, double remainingDays, int termDays, CityBondSettings settings)
        {
            CityBondSettings effective = settings ?? new CityBondSettings();
            effective.Normalize();
            double safe = Clamp01(credit);
            int term = termDays < 1 ? effective.TermDays : termDays;
            double remaining = remainingDays < 0d ? 0d : remainingDays;
            if (remaining > term)
            {
                remaining = term;
            }

            // 折价随信誉下降：信誉 1 ⇒ 平价（100）；信誉 0 ⇒ 约 80。
            double price = 80d + 20d * safe;

            // 临近到期 ⇒ 向面值收敛（剩余越少越接近 100）。
            double convergence = 1d - (remaining / term);
            price = price + (kParValue - price) * convergence;

            return Clamp(price, 50d, 120d);
        }

        /// <summary>到期收益率（% 年化，简化口径）：`票息 / 价格 × 100`，价格越低收益率越高。</summary>
        public static double YieldPercent(double couponPercent, double pricePercent)
        {
            if (pricePercent <= 0.0001d)
            {
                return 0d;
            }

            double yield = couponPercent * 100d / pricePercent;
            return yield < 0d ? 0d : yield;
        }

        /// <summary>每日计提票息（面值 × 年票息 / 360）。</summary>
        public static double DailyCoupon(double parHolding, double couponPercent)
        {
            if (parHolding <= 0d || couponPercent <= 0d)
            {
                return 0d;
            }

            return parHolding * (couponPercent / 100d) / 360d;
        }

        /// <summary>到期兑付金额：本金（面值）+ 累计票息。</summary>
        public static double RedemptionAmount(double parHolding, double accruedCoupon)
        {
            double principal = parHolding <= 0d ? 0d : parHolding;
            double accrued = accruedCoupon <= 0d ? 0d : accruedCoupon;
            return principal + accrued;
        }

        /// <summary>按面值百分比买入时，`faceValue` 面值需要付的现金。</summary>
        public static double PurchaseCost(double faceValue, double pricePercent)
        {
            if (faceValue <= 0d || pricePercent <= 0d)
            {
                return 0d;
            }

            return faceValue * pricePercent / 100d;
        }

        /// <summary>发行上限（面值）：市财政 × 系数。</summary>
        public static double IssueCap(double treasury, CityBondSettings settings)
        {
            CityBondSettings effective = settings ?? new CityBondSettings();
            effective.Normalize();
            double wealth = treasury > 0d ? treasury : 0d;
            return wealth * effective.IssueCapFactor;
        }

        private static double Clamp01(double value)
        {
            if (double.IsNaN(value) || value < 0d)
            {
                return 0d;
            }

            return value > 1d ? 1d : value;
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
}
