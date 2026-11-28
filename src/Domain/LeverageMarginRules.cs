using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **杠杆两融化**（方案 A：不新增两融模块，把股票杠杆按 A 股两融口径改造）—— 纯计算，不碰引擎状态。
    ///
    /// 为什么改：现有杠杆是一个"账户级一条线 + 一次清空"的模型，它有三个真实缺陷：
    ///   ① 1x 全款仓也会被强平（跌 65% 就爆，明明没有负债）；
    ///   ② 强平 \`CloseAll\` 不分品种、不分盈亏，把健康仓位一起清掉；
    ///   ③ 杠杆持仓**不计息** ⇒ 长期满杠杆是免费午餐。
    ///
    /// 新口径（股票走两融、期货维持原合约保证金，双轨互不清扫）：
    ///   · 融资额 <c>Borrowed</c> = 开仓名义 × (1 − 1/杠杆)，开仓时锁定；
    ///   · 担保比例 = 市值 ÷ 负债，**130% 强平**（A 股两融口径）；
    ///   · 强平跌幅 = 1 − 1.3 × (1 − 1/L) ⇒ 股票杠杆的数学上限是 3.33x，本版取 <see cref="kStockLeverageCap"/> = 2.8x；
    ///   · 融资年利率 <see cref="kFinanceRatePercent"/> = 8%，按日计息、现金不足则滚入欠息；
    ///   · 1x 全款仓 <c>Borrowed = 0</c> ⇒ 担保比例无穷 ⇒ **不再被强平**（修掉缺陷 ①）。
    ///
    /// 与期货的分界：期货仓仍按账户级 35% 维持保证金口径，不进本文件的担保比例判定 ——
    /// 两条线并行、互不清扫。这不是偷懒，是设计文档 §二 的实测结论：130% 口径会让期货 20x 玩法直接消失。
    /// </summary>
    public static class LeverageMarginRules
    {
        /// <summary>股票杠杆上限（两融口径的数学上限 3.33x，留余量取 2.8x）。</summary>
        public const double kStockLeverageCap = 2.8d;

        /// <summary>股票杠杆下限（1x = 全额买入，不产生负债）。</summary>
        public const double kStockLeverageMin = 1.0d;

        /// <summary>开仓担保比例下限（A 股两融 130%）。低于它就拒单，而不是开了马上爆。</summary>
        public const double kInitialCollateralRatio = 1.30d;

        /// <summary>强平担保比例（维持担保比例 130%）。</summary>
        public const double kLiquidationCollateralRatio = 1.30d;

        /// <summary>融资年利率（%），可被监管调整，默认 8%。</summary>
        public const double kFinanceRatePercent = 8d;

        /// <summary>融资年利率的可调区间。</summary>
        public const double kFinanceRateMin = 0d;
        public const double kFinanceRateMax = 30d;

        /// <summary>计息天数口径：与城投债一致用 360 天，避免两套日历。</summary>
        public const int kDaysPerYear = 360;

        /// <summary>超限仓的宽限天数（老存档里杠杆 > 上限的仓位，只减不增）。</summary>
        public const int kOverCapGraceDays = 5;

        /// <summary>担保比例无穷大时下发的哨兵值（界面显示「无负债」，不显示 9999）。</summary>
        public const double kInfiniteRatioSentinel = 9999d;

        /// <summary>融资额 = 名义 × (1 − 1/杠杆)；1x 或非法杠杆返回 0。</summary>
        public static double Borrowed(double notional, double leverage)
        {
            if (!(notional > 0d) || !(leverage > 1d) || double.IsNaN(leverage))
            {
                return 0d;
            }

            double borrowed = notional * (1d - 1d / leverage);
            return borrowed > 0d ? borrowed : 0d;
        }

        /// <summary>单日融资利息 = 融资额 × 年利率 / 360（年利率是百分数，如 8 表示 8%）。</summary>
        public static double DailyInterest(double borrowed, double annualRatePercent)
        {
            if (!(borrowed > 0d) || !(annualRatePercent > 0d))
            {
                return 0d;
            }

            return borrowed * (annualRatePercent / 100d) / kDaysPerYear;
        }

        /// <summary>
        /// 担保比例 = 市值 ÷ 负债；负债 ≤ 0（无融资）时返回 <see cref="kInfiniteRatioSentinel"/>。
        /// </summary>
        public static double CollateralRatio(double marketValue, double debt)
        {
            if (!(debt > 0d))
            {
                return kInfiniteRatioSentinel;
            }

            if (!(marketValue > 0d) || double.IsNaN(marketValue))
            {
                return 0d;
            }

            return marketValue / debt;
        }

        /// <summary>
        /// 单仓担保比例（两融口径，多空分治，**强平判定与界面显示的唯一口径**）：
        ///   Long : 市值 ÷（融资额 + 欠息）
        ///   Short:（保证金 + 开仓名义）÷（当前补券成本 + 欠息）
        ///
        /// 空头不能套多头公式：空头的"市值"是**负债**（补券成本），价格上涨才是亏损。
        /// 旧写法把 |市值| 放在分子、固定融资额放在分母 ⇒ 空头跌了算"担保不足"被强平、
        /// 涨了担保比例反而上升永远不爆 —— 方向完全相反。
        /// 这里与平仓结算同源：空头平仓回款 = 保证金 + (开仓价 − 现价) × 数量 × 乘数
        /// =（保证金 + 开仓名义）− 当前补券成本，分子分母正是这两项。
        /// 期货仓不适用（<see cref="Position.IsStock"/> = false 时退回固定融资额口径，
        /// 其 Borrowed 恒 0 ⇒ 哨兵值「无负债」，永不参与本判定）。
        /// </summary>
        public static double PositionCollateralRatio(Position position, double markPrice)
        {
            if (position == null || !(position.Quantity > 0) || !(markPrice > 0d) || double.IsNaN(markPrice))
            {
                return kInfiniteRatioSentinel;
            }

            double currentValue = Math.Abs(markPrice * position.Quantity * position.Multiplier);
            if (position.IsStock && position.Side == PositionSide.Short)
            {
                double proceeds = Math.Abs(position.EntryPrice * position.Quantity * position.Multiplier);
                double collateral = position.Margin + proceeds;
                double repurchaseCost = currentValue + position.AccruedInterest;
                return CollateralRatio(collateral, repurchaseCost);
            }

            return CollateralRatio(currentValue, position.Borrowed + position.AccruedInterest);
        }

        /// <summary>该仓是否应当强平（担保比例跌破 130%）。无负债仓恒为 false。</summary>
        public static bool ShouldLiquidate(double collateralRatio)
        {
            if (double.IsNaN(collateralRatio))
            {
                return false;
            }

            if (collateralRatio >= kInfiniteRatioSentinel - 0.001d)
            {
                return false;
            }

            return collateralRatio < kLiquidationCollateralRatio;
        }

        /// <summary>把请求杠杆夹到品种上限（股票 2.8x；期货由调用方传自己的上限）。</summary>
        public static double ClampLeverage(double requested, double cap)
        {
            if (!(requested > 0d) || double.IsNaN(requested))
            {
                return kStockLeverageMin;
            }

            double upper = cap > kStockLeverageMin ? cap : kStockLeverageMin;
            if (requested > upper)
            {
                return upper;
            }

            return requested < kStockLeverageMin ? kStockLeverageMin : requested;
        }

        /// <summary>开仓担保比例（用开仓名义与融资额算，与维持口径同一个公式）。</summary>
        public static double InitialCollateralRatio(double leverage)
        {
            double borrowed = Borrowed(1d, leverage);
            if (!(borrowed > 0d))
            {
                return kInfiniteRatioSentinel;
            }

            return 1d / borrowed;
        }

        /// <summary>开仓是否满足 130% 担保（1x 全额买入恒满足）。</summary>
        public static bool MeetsInitialCollateral(double leverage)
        {
            double ratio = InitialCollateralRatio(leverage);
            return ratio >= kInitialCollateralRatio - 1e-9d;
        }

        /// <summary>
        /// 给定的杠杆对应多深的跌幅会触发强平：1 − 1.3 × (1 − 1/L)。
        /// 1x 返回 1（永不触发），L &lt; 1.3 返回 0（开仓即不达标）。
        /// </summary>
        public static double LiquidationDropPercent(double leverage)
        {
            if (!(leverage > 1d))
            {
                return 1d;
            }

            double drop = 1d - kLiquidationCollateralRatio * (1d - 1d / leverage);
            if (drop < 0d)
            {
                return 0d;
            }

            return drop > 1d ? 1d : drop;
        }

        /// <summary>该仓是否超限（老存档里杠杆高于当前上限）。</summary>
        public static bool IsOverCap(double leverage, double cap)
        {
            return leverage > cap + 1e-9d;
        }

        /// <summary>年利率夹取（监管设置用）。</summary>
        public static double ClampFinanceRate(double ratePercent)
        {
            if (double.IsNaN(ratePercent) || ratePercent < kFinanceRateMin)
            {
                return kFinanceRateMin;
            }

            return ratePercent > kFinanceRateMax ? kFinanceRateMax : ratePercent;
        }
    }
}
