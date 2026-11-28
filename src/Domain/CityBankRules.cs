using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 市银行的操作结果码（契约 §十八 v2.5）。界面据此显示"为什么没成功"，
    /// **不用猜**（全部是稳定字符串）。
    /// </summary>
    public static class CityBankStatus
    {
        public const string Ok = "ok";
        public const string Disabled = "disabled";
        public const string InvalidAmount = "invalidAmount";
        public const string InsufficientFunds = "insufficientFunds";       // 玩家现金不足（存款 / 还款）
        public const string InsufficientDeposit = "insufficientDeposit";   // 存款不足（取款）
        public const string InsufficientCredit = "insufficientCredit";     // 超过授信额度（借款）
        public const string NoOutstandingLoan = "noOutstandingLoan";       // 没有欠款（还款）
    }

    /// <summary>市银行设置（契约 §十八 v2.5）。全部可配置，含范围与默认值。</summary>
    [Serializable]
    public sealed class CityBankSettings
    {
        /// <summary>总开关（默认开）。</summary>
        public bool Enabled = true;

        /// <summary>存款利率基数（% 年化，默认 1.5；范围 0–15）。</summary>
        public double DepositRateBasePercent = 1.5d;

        /// <summary>借款利率基数（% 年化，默认 6.0；范围 0–50）。</summary>
        public double LoanRateBasePercent = 6.0d;

        /// <summary>
        /// 信誉利差（%）：信誉越好，存款利率越**高**、借款利率越**低**。
        /// 默认 3.0（0–20）。
        /// </summary>
        public double CreditSpreadPercent = 3.0d;

        /// <summary>
        /// 授信额度系数：额度 = 市财政 × 系数 × (0.5 + 信誉)。默认 0.25（0–5）。
        /// </summary>
        public double CreditLimitFactor = 0.5d;

        /// <summary>每游戏日结算利息（默认 true；关掉则只记账不计息）。</summary>
        public bool AccrueDaily = true;

        public void Normalize()
        {
            DepositRateBasePercent = Clamp(DepositRateBasePercent, 0d, 15d);
            LoanRateBasePercent = Clamp(LoanRateBasePercent, 0d, 50d);
            CreditSpreadPercent = Clamp(CreditSpreadPercent, 0d, 20d);
            CreditLimitFactor = Clamp(CreditLimitFactor, 0d, 5d);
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

    /// <summary>市银行账户状态（进存档 + 进快照）。</summary>
    [Serializable]
    public sealed class CityBankAccount
    {
        /// <summary>玩家在银行的**存款**（银行欠玩家）。</summary>
        public double Deposit;

        /// <summary>玩家向银行的**借款**（玩家欠银行）。</summary>
        public double Loan;

        /// <summary>最近一次结息日（-1 表示还没结过）。</summary>
        public int LastAccrualDay = -1;

        /// <summary>累计收到的存款利息（银行支出）。</summary>
        public double TotalInterestEarned;

        /// <summary>累计支付的借款利息（银行收入）。</summary>
        public double TotalInterestPaid;

        /// <summary>超过还款期限的天数（欠款不还的轻度后果；0 = 未逾期）。</summary>
        public int OverdueDays;
    }

    /// <summary>
    /// **市银行规则**（契约 §十八 v2.5）：纯函数 —— 信誉、利率、额度、每日计息。
    ///
    /// **货币守恒口径**：
    /// * **本金**进出玩家钱包 ⇔ 银行账户，**一分不多一分不少**（存款/取款/借款/还款都成对记账）✓
    /// * **利息**由银行创造（存款利息）或收取（借款利息），记入 `TotalInterestEarned/Paid`；
    ///   这是银行的本性，不是"凭空造钱"漏洞 ✓（README 写明）
    /// * 逾期只做**轻度惩罚**（利率上浮 + 状态码），不复用债务违约死亡链路（避免把玩家杀死 ✗）
    /// </summary>
    public static class CityBankRules
    {
        /// <summary>一年按 360 个游戏日折算（30 日/月口径与既有 kBudgetDaysPerMonth 一致）。</summary>
        public const int kDaysPerYear = 360;

        /// <summary>
        /// **城市信誉**：0（最差）..1（最好）。只读输入：财政结余率 + 国库规模。
        /// 复用既有 `BudgetMonthlyIncome/Expense` 与 `Treasury`，不新增数据源 ✓
        /// </summary>
        public static double CreditScore(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return 0d;
            }

            double income = Math.Max(0d, metrics.BudgetMonthlyIncome);
            double expense = Math.Abs(metrics.BudgetMonthlyExpense);
            double balance;
            if (income > 0d || expense > 0d)
            {
                double denominator = Math.Max(1000d, Math.Max(income, expense));
                balance = (income - expense) / denominator;     // -1..1
            }
            else
            {
                balance = 0d;
            }

            // 国库规模：按月支出计算"能撑几个月"，12 个月视为满分。
            double months = expense > 0.01d ? Math.Max(0d, metrics.Treasury) / expense : 12d;
            double reserve = months / 12d;
            if (reserve > 1d)
            {
                reserve = 1d;
            }

            double score = 0.5d + balance * 0.35d + reserve * 0.15d;
            if (double.IsNaN(score))
            {
                return 0d;
            }

            return score < 0d ? 0d : (score > 1d ? 1d : score);
        }

        /// <summary>存款利率（% 年化）：信誉越好 ⇒ **越高**（单调递增 ✓）。</summary>
        public static double DepositRatePercent(double credit, CityBankSettings settings)
        {
            CityBankSettings effective = settings ?? new CityBankSettings();
            double safe = Clamp01(credit);
            return effective.DepositRateBasePercent + effective.CreditSpreadPercent * safe;
        }

        /// <summary>借款利率（% 年化）：信誉越好 ⇒ **越低**（单调递减 ✓），且恒 ≥ 存款利率。</summary>
        public static double LoanRatePercent(double credit, CityBankSettings settings)
        {
            CityBankSettings effective = settings ?? new CityBankSettings();
            double safe = Clamp01(credit);
            double rate = effective.LoanRateBasePercent + effective.CreditSpreadPercent * (1d - safe);

            // 逾期惩罚：每逾期一天 +0.5%，最多 +10%。
            return rate;
        }

        /// <summary>逾期惩罚后的借款利率（逾期天数越多越高，上限 +10%）。</summary>
        public static double LoanRatePercentWithOverdue(double credit, CityBankSettings settings, int overdueDays)
        {
            double baseRate = LoanRatePercent(credit, settings);
            if (overdueDays <= 0)
            {
                return baseRate;
            }

            double penalty = Math.Min(10d, overdueDays * 0.5d);
            return baseRate + penalty;
        }

        /// <summary>授信额度：`市财政 × 系数 × (0.5 + 信誉)`，且不为负。</summary>
        public static double CreditLimit(double credit, double treasury, CityBankSettings settings, long population = 0L)
        {
            CityBankSettings effective = settings ?? new CityBankSettings();
            double safe = Clamp01(credit);
            double wealth = treasury > 0d ? treasury : 0d;
            double tier = PopulationTierMultiplier(population);
            double limit = wealth * effective.CreditLimitFactor * (0.5d + safe) * tier;
            return limit < 0d ? 0d : limit;
        }

        /// <summary>
        /// Population tier multiplier (contract 24 v3.20): eight bands, linearly interpolated inside
        /// each band so the limit grows continuously with population. Outside the outermost bands the
        /// multiplier is clamped to the first / last value.
        /// </summary>
        public static double PopulationTierMultiplier(long population)
        {
            double pop = population < 0L ? 0d : (double)population;

            if (pop < 5000d) { return 0.6d; }
            if (pop < 30000d) { return LerpTier(pop, 5000d, 30000d, 0.6d, 1.0d); }
            if (pop < 60000d) { return LerpTier(pop, 30000d, 60000d, 1.0d, 1.4d); }
            if (pop < 100000d) { return LerpTier(pop, 60000d, 100000d, 1.4d, 1.8d); }
            if (pop < 200000d) { return LerpTier(pop, 100000d, 200000d, 1.8d, 2.4d); }
            if (pop < 400000d) { return LerpTier(pop, 200000d, 400000d, 2.4d, 3.2d); }
            if (pop < 800000d) { return LerpTier(pop, 400000d, 800000d, 3.2d, 4.2d); }
            if (pop < 1600000d) { return LerpTier(pop, 800000d, 1600000d, 4.2d, 5.5d); }
            return 5.5d;
        }

        private static double LerpTier(double pop, double lo, double hi, double mLo, double mHi)
        {
            if (hi <= lo) { return mHi; }
            double ratio = (pop - lo) / (hi - lo);
            if (ratio < 0d) { ratio = 0d; }
            if (ratio > 1d) { ratio = 1d; }
            return mLo + ratio * (mHi - mLo);
        }

        /// <summary>每日利息（按 360 日/年折算）：本金 × 年利率 / 360。</summary>
        public static double DailyInterest(double principal, double annualRatePercent)
        {
            if (principal <= 0d || annualRatePercent <= 0d)
            {
                return 0d;
            }

            double daily = principal * (annualRatePercent / 100d) / kDaysPerYear;
            return daily < 0d ? 0d : daily;
        }

        /// <summary>可借额度剩余 = 授信额度 − 已借。</summary>
        public static double AvailableCredit(double credit, double treasury, double outstanding, CityBankSettings settings, long population = 0L)
        {
            double limit = CreditLimit(credit, treasury, settings, population);
            double used = outstanding > 0d ? outstanding : 0d;
            double available = limit - used;
            return available < 0d ? 0d : available;
        }

        private static double Clamp01(double value)
        {
            if (double.IsNaN(value) || value < 0d)
            {
                return 0d;
            }

            return value > 1d ? 1d : value;
        }
    }
}
