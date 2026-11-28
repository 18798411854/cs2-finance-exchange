using System;

namespace FinanceExchange.Domain
{
    /// <summary>Contract 32 v1.0: the three simulated citizen buckets.
    /// Retail (T+1) / Affluent (T+3) / Institution (T+3).</summary>
    public enum CitizenTier
    {
        Retail = 0,
        Affluent = 1,
        Institution = 2
    }

    /// <summary>
    /// Pure rules for the three-bucket split. Deliberately free of any engine state so the
    /// domain smoke tests can pin every threshold without touching the ECS world.
    /// </summary>
    public static class CitizenTiers
    {
        /// <summary>人均可投资金达到该值即视为「大户」（500 万）。</summary>
        public const double kAffluentThreshold = 5000000d;

        /// <summary>机构占比的上限（防止一个权重吞掉全部份额）。</summary>
        public const double kMaxInstitutionShare = 0.95d;

        /// <summary>大户在扣除机构份额之后所占的比例。</summary>
        public const double kAffluentShareOfRest = 0.7d;

        /// <summary>交割滞后：散户 T+1，大户与机构 T+3。</summary>
        public static int SettleLagFor(CitizenTier tier)
        {
            return tier == CitizenTier.Retail ? 1 : 3;
        }

        /// <summary>
        /// 解冻判定（契约 §三十四 v1.0）：该桶在当前游戏日是否已经到了可卖日。
        ///
        /// 语义：`settleDay &lt; 0` = 该桶没有冻结；否则 `dayIndex &gt;= settleDay` 即当日解冻。
        /// 抽成**纯函数**是为了让「散户次日解冻 / 大户第 3 日解冻」能被逐日单测钉死，
        /// 而不是只能靠引擎跑很多天去间接观察（行情随机游走会让间接观察变得不可靠）。
        /// </summary>
        public static bool ShouldUnfreeze(double frozenShares, int settleDay, int dayIndex)
        {
            if (settleDay < 0 || frozenShares <= 0d)
            {
                return false;
            }

            return dayIndex >= settleDay;
        }

        /// <summary>
        /// 一次买入应写入的**可卖日** = 买入日 + <see cref="SettleLagFor"/>（散户 T+1、大户/机构 T+3）。
        /// `addedShares &lt;= 0` 时返回 -1（该桶这一拍没有新增冻结，可卖日保持不变）。
        /// </summary>
        public static int SettleDayFor(CitizenTier tier, int dayIndex, double addedShares)
        {
            if (addedShares <= 0d)
            {
                return -1;
            }

            return dayIndex + SettleLagFor(tier);
        }

        /// <summary>人均可投资金 = 家庭财富总额 / 人口。人口 ≤ 0 时返回 0。</summary>
        public static double InvestablePerCitizen(double householdWealth, long population)
        {
            if (householdWealth <= 0d || population <= 0L)
            {
                return 0d;
            }

            return householdWealth / population;
        }

        /// <summary>
        /// 把全体市民拆成三个桶，权重之和恒为 1（机构优先占位，其次按人均财富决定大户占比）。
        /// </summary>
        /// <param name="investablePerCitizen">人均可投资金</param>
        /// <param name="institutionSharePercent">机构占比（0–100），无上市主体时为 0</param>
        public static void BucketWeights(
            double investablePerCitizen,
            double institutionSharePercent,
            out double retail,
            out double affluent,
            out double institution)
        {
            double rawInstitution = institutionSharePercent / 100d;
            if (double.IsNaN(rawInstitution) || rawInstitution < 0d)
            {
                rawInstitution = 0d;
            }

            if (rawInstitution > kMaxInstitutionShare)
            {
                rawInstitution = kMaxInstitutionShare;
            }

            institution = rawInstitution;
            double rest = 1d - rawInstitution;
            if (rest < 0d)
            {
                rest = 0d;
            }

            if (investablePerCitizen >= kAffluentThreshold && rest > 0d)
            {
                affluent = rest * kAffluentShareOfRest;
                retail = rest - affluent;
            }
            else
            {
                affluent = 0d;
                retail = rest;
            }

            // Guard against NaN propagating into the asset state.
            if (double.IsNaN(retail))
            {
                retail = 0d;
            }

            if (double.IsNaN(affluent))
            {
                affluent = 0d;
            }

            if (double.IsNaN(institution))
            {
                institution = 0d;
            }
        }
    }
}
