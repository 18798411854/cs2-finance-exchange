using System;
using System.Collections.Generic;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// **因债务违约导致的死亡**（FINANCIAL_LAW-CONTRACT §7）。
    ///
    /// ==== 诚实的口径声明（必须原样出现在界面上）====
    /// 游戏**没有**市民逐笔交易记录，也**没有**逐市民的爆仓记录。
    /// 因此判定链是 **"聚合侧确认真实爆仓发生过" + "用代理模型挑出承担后果的市民"**：
    /// <list type="number">
    /// <item><description>**聚合侧（真实数据）**：主模组的爆仓统计
    /// （<c>LiquidationCount / LiquidationLoss / LastLiquidationDay</c>）确认
    /// 确实发生过强制平仓；**没有这一步一律不触发**（杜绝无数据源的假触发）。</description></item>
    /// <item><description>**归因侧（代理模型）**：按"投机度 × 财产规模"把全市场累计爆仓亏损
    /// **分摊**到嫌疑人身上，得到"归因亏损"；再算"债务比 = 归因亏损 / 家庭财产"。</description></item>
    /// <item><description>债务比 ≥ 阈值（默认 100%）⇒ 该市民被认为"债务无力偿还"，
    /// 由游戏自身的死亡链路（<c>HealthProblem{Dead|RequireTransport}</c>）结束其生命。</description></item>
    /// </list>
    /// 本文件是**纯函数**：只做判定与挑选，不碰 ECS、不碰存档写入。
    /// </summary>
    public static class DebtDeathRules
    {
        /// <summary>死因文案（进公示名单的 <c>cause</c> 字段）。</summary>
        public const string kCause = "债务违约";

        /// <summary>触发阈值下限（%）。</summary>
        public const double kMinThresholdPercent = 0d;

        /// <summary>触发阈值上限（%）。允许超过 100（"要亏掉好几倍财产才算"）。</summary>
        public const double kMaxThresholdPercent = 1000d;

        /// <summary>每天处决人数上限的硬上限（防止一次死一片）。</summary>
        public const int kMaxDailyLimit = 50;

        /// <summary>财产归一化的参考规模（超过它就按 1 计）。</summary>
        public const double kWealthReference = 100000d;

        /// <summary>参与度门槛：嫌疑度低于此值的人不进入归因（不是投机参与者，不背这个锅）。</summary>
        public const double kMinSuspicion = 40d;

        // ===== 聚合侧（真实数据）=====

        /// <summary>
        /// 聚合侧是否确认"真实爆仓/严重亏损确实发生过"。
        /// 任何一项缺失（未连接、从未爆仓、亏损低于下限）都返回 false ⇒ 整条链不触发。
        /// </summary>
        public static bool AggregateConfirms(
            bool ready, int liquidationCount, double liquidationLoss, int lastLiquidationDay, double minLoss)
        {
            if (!ready)
            {
                return false;
            }

            if (liquidationCount <= 0)
            {
                return false;
            }

            if (lastLiquidationDay < 0)
            {
                return false;
            }

            double floor = minLoss < 0d ? 0d : minLoss;
            return liquidationLoss >= floor;
        }

        // ===== 归因侧（代理模型）=====

        /// <summary>
        /// 归因权重 = 归一化投机度 × 归一化财产规模（都在 0..1）。
        /// 直觉：既投机、又有钱的人，才是真正"下重注"的人。
        /// </summary>
        public static double AttributionWeight(double suspicion, double householdResources)
        {
            double spec = Clamp01(suspicion / 100d);
            double wealth = Clamp01(householdResources / kWealthReference);
            return spec * wealth;
        }

        /// <summary>
        /// 把全市场累计爆仓亏损按权重**分摊**给候选人，返回该候选人分担到的亏损（"归因亏损"）。
        /// <paramref name="totalWeight"/> 为全体候选人权重之和；为 0 时不归因。
        /// </summary>
        public static double AttributedLoss(double aggregateLoss, double weight, double totalWeight)
        {
            if (aggregateLoss <= 0d || weight <= 0d || totalWeight <= 0d)
            {
                return 0d;
            }

            return aggregateLoss * (weight / totalWeight);
        }

        /// <summary>
        /// 债务比（%）= 归因亏损 / 家庭财产 × 100。
        /// 家庭财产 ≤ 0 时直接判为 100%（**已无力偿还**）。
        /// </summary>
        public static double DebtRatioPercent(double attributedLoss, double householdResources)
        {
            if (attributedLoss <= 0d)
            {
                return 0d;
            }

            if (householdResources <= 0d)
            {
                return 100d;
            }

            return attributedLoss / householdResources * 100d;
        }

        /// <summary>
        /// 单名市民是否应当承担"债务违约"后果。
        /// 四个条件**同时**成立：总开关开、归因亏损 ≥ 最小亏损、债务比 ≥ 阈值、嫌疑度 ≥ 参与门槛。
        /// **关闭开关时本函数恒为 false ⇒ 全链零动作。**
        /// </summary>
        public static bool ShouldTrigger(
            bool enabled,
            double minLoss,
            double thresholdPercent,
            double suspicion,
            double attributedLoss,
            double debtRatioPercent)
        {
            if (!enabled)
            {
                return false;
            }

            double floor = minLoss < 0d ? 0d : minLoss;
            if (attributedLoss < floor)
            {
                return false;
            }

            double threshold = NormalizeThreshold(thresholdPercent);
            if (debtRatioPercent < threshold)
            {
                return false;
            }

            return suspicion >= kMinSuspicion;
        }

        /// <summary>阈值归一化：夹在 [0, 1000]，NaN 回落 100（= 全部财产）。</summary>
        public static double NormalizeThreshold(double percent)
        {
            if (double.IsNaN(percent))
            {
                return 100d;
            }

            if (percent < kMinThresholdPercent)
            {
                return kMinThresholdPercent;
            }

            if (percent > kMaxThresholdPercent)
            {
                return kMaxThresholdPercent;
            }

            return percent;
        }

        /// <summary>每天上限归一化：夹在 [0, 50]；≤0 视为"不处决任何人"。</summary>
        public static int NormalizeDailyLimit(int limit)
        {
            if (limit < 0)
            {
                return 0;
            }

            return limit > kMaxDailyLimit ? kMaxDailyLimit : limit;
        }

        /// <summary>最小亏损归一化：负数按 0 计。</summary>
        public static double NormalizeMinLoss(double minLoss)
        {
            if (double.IsNaN(minLoss) || minLoss < 0d)
            {
                return 0d;
            }

            return minLoss;
        }

        /// <summary>
        /// 挑出今天要承担后果的市民（按"债务比降序 → 嫌疑度降序 → id 升序"稳定排序）。
        ///
        /// 幂等与上限都在这里落实：
        /// <list type="bullet">
        /// <item><description><paramref name="alreadyProcessed"/> 里的 id 直接跳过（**同一市民只死一次**）；</description></item>
        /// <item><description>最多返回 <c>limit - deathsToday</c> 个（**每天上限**）；</description></item>
        /// <item><description>只有 <see cref="ShouldTrigger"/> 为 true 的才入选（**关闭开关 ⇒ 空列表**）。</description></item>
        /// </list>
        /// 入参 <paramref name="weights"/> 与 <paramref name="candidates"/> 一一对应，
        /// 其和用于分摊全市场亏损（由调用方算好，便于单测）。
        /// </summary>
        public static List<string> SelectToday(
            DebtDeathSettingsSnapshot settings,
            int deathsToday,
            List<DebtDeathCandidate> candidates,
            double totalWeight,
            List<string> alreadyProcessed)
        {
            List<string> selected = new List<string>();

            if (settings == null || !settings.Enabled || candidates == null || candidates.Count == 0)
            {
                return selected;
            }

            int limit = NormalizeDailyLimit(settings.DailyLimit);
            int budget = limit - (deathsToday < 0 ? 0 : deathsToday);
            if (budget <= 0)
            {
                return selected;
            }

            double minLoss = NormalizeMinLoss(settings.MinLoss);
            double threshold = NormalizeThreshold(settings.ThresholdPercent);

            List<DebtDeathCandidate> pool = new List<DebtDeathCandidate>();
            for (int i = 0; i < candidates.Count; i++)
            {
                DebtDeathCandidate candidate = candidates[i];
                if (candidate == null || string.IsNullOrEmpty(candidate.CitizenId))
                {
                    continue;
                }

                if (Contains(alreadyProcessed, candidate.CitizenId))
                {
                    continue;
                }

                if (candidate.AttributedLoss < minLoss)
                {
                    continue;
                }

                if (candidate.DebtRatioPercent < threshold)
                {
                    continue;
                }

                if (candidate.Suspicion < kMinSuspicion)
                {
                    continue;
                }

                pool.Add(candidate);
            }

            pool.Sort(CompareBySeverity);

            int take = pool.Count < budget ? pool.Count : budget;
            for (int i = 0; i < take; i++)
            {
                selected.Add(pool[i].CitizenId);
            }

            return selected;
        }

        /// <summary>
        /// 候选人实体已不存在（已迁出 / 已删除 / 索引失效）⇒ **安全跳过**。
        ///
        /// 语义：跳过不等于"不处理"——调用方仍应把它记进幂等键，
        /// 否则这个失效 id 每天都会重新进入候选集，白耗每天上限。
        /// </summary>
        public static bool ShouldSkipCandidate(bool entityExists)
        {
            return !entityExists;
        }

        /// <summary>严重程度排序：债务比降序 → 嫌疑度降序 → id 升序（保证结果可复现）。</summary>
        private static int CompareBySeverity(DebtDeathCandidate left, DebtDeathCandidate right)
        {
            if (left == null || right == null)
            {
                return 0;
            }

            int byRatio = right.DebtRatioPercent.CompareTo(left.DebtRatioPercent);
            if (byRatio != 0)
            {
                return byRatio;
            }

            int bySuspicion = right.Suspicion.CompareTo(left.Suspicion);
            if (bySuspicion != 0)
            {
                return bySuspicion;
            }

            return string.CompareOrdinal(left.CitizenId, right.CitizenId);
        }

        private static bool Contains(List<string> ids, string citizenId)
        {
            if (ids == null)
            {
                return false;
            }

            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], citizenId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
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

    /// <summary>
    /// 判定所需的设置快照（由 <c>Setting</c> 组装，纯数据，便于单测）。
    /// **默认全部关闭**：<c>Enabled = false</c>。
    /// </summary>
    [Serializable]
    public sealed class DebtDeathSettingsSnapshot
    {
        /// <summary>总开关「因债务破产导致死亡」。**默认 false**（与"直接登记进入监狱"同样默认关）。</summary>
        public bool Enabled;

        /// <summary>触发阈值（%）：归因亏损 / 家庭财产 ≥ 该值。默认 100（亏光全部财产）。</summary>
        public double ThresholdPercent;

        /// <summary>每天最多处决人数。默认 3。</summary>
        public int DailyLimit;

        /// <summary>归因亏损下限（金额）。默认 0（不做金额门槛）。</summary>
        public double MinLoss;

        public DebtDeathSettingsSnapshot()
        {
            Enabled = false;
            ThresholdPercent = kDefaultThresholdPercent;
            DailyLimit = kDefaultDailyLimit;
            MinLoss = 0d;
        }

        /// <summary>契约 §7 的默认阈值（%）。</summary>
        public const double kDefaultThresholdPercent = 100d;

        /// <summary>契约 §7 的默认每天上限。</summary>
        public const int kDefaultDailyLimit = 3;

        public DebtDeathSettingsSnapshot Clone()
        {
            return (DebtDeathSettingsSnapshot)MemberwiseClone();
        }
    }

    /// <summary>一名进入归因的候选人（由游戏层用代理信号填好）。</summary>
    [Serializable]
    public sealed class DebtDeathCandidate
    {
        /// <summary>稳定 id（与公示名单同一口径）。</summary>
        public string CitizenId;

        /// <summary>显示名（取不到则「市民 #N」）。</summary>
        public string Name;

        /// <summary>嫌疑度 0..100（复用投机嫌疑模型）。</summary>
        public double Suspicion;

        /// <summary>家庭财产（判决时的可观测代理）。</summary>
        public double HouseholdResources;

        /// <summary>归因亏损 = 全市场累计爆仓亏损 × 该市民权重占比。</summary>
        public double AttributedLoss;

        /// <summary>债务比（%）= 归因亏损 / 家庭财产 × 100。</summary>
        public double DebtRatioPercent;

        public DebtDeathCandidate()
        {
            CitizenId = string.Empty;
            Name = string.Empty;
        }
    }

    /// <summary>
    /// 「债务违约死亡」的持久状态（进存档，保证**幂等**：同一市民只死一次）。
    /// </summary>
    [Serializable]
    public sealed class DebtDeathState
    {
        /// <summary>累计因此死亡的人数。</summary>
        public int DeathsTotal;

        /// <summary>最近一次执法的游戏日。</summary>
        public int LastDay;

        /// <summary>当天的处决计数（跨天自动清零）。</summary>
        public int DeathsToday;

        /// <summary>已处理过的市民 id（**幂等键**：同一市民永远不会被处理第二次）。</summary>
        public List<string> Processed;

        /// <summary>累计归因亏损（用于界面显示总量）。</summary>
        public double AttributedLossTotal;

        /// <summary>已处理 id 的上限（防止存档无限增长）。</summary>
        public const int kMaxProcessed = 2000;

        public DebtDeathState()
        {
            Processed = new List<string>();
        }

        public void EnsureInitialized()
        {
            if (Processed == null)
            {
                Processed = new List<string>();
            }

            if (DeathsToday < 0)
            {
                DeathsToday = 0;
            }

            if (DeathsTotal < 0)
            {
                DeathsTotal = 0;
            }

            if (LastDay < -1)
            {
                LastDay = -1;
            }

            if (double.IsNaN(AttributedLossTotal) || AttributedLossTotal < 0d)
            {
                AttributedLossTotal = 0d;
            }
        }

        /// <summary>跨天时把当天计数清零（在每次执法前调用）。</summary>
        public void RollDay(int dayIndex)
        {
            EnsureInitialized();
            if (LastDay != dayIndex)
            {
                LastDay = dayIndex;
                DeathsToday = 0;
            }
        }

        public bool HasProcessed(string citizenId)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(citizenId))
            {
                return false;
            }

            for (int i = 0; i < Processed.Count; i++)
            {
                if (string.Equals(Processed[i], citizenId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>登记一名已处理的市民（幂等键 + 计数）。</summary>
        public bool MarkProcessed(string citizenId, double attributedLoss)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(citizenId) || HasProcessed(citizenId))
            {
                return false;
            }

            if (Processed.Count >= kMaxProcessed)
            {
                // 超出上限：丢掉最旧的一半，保证新记录仍能写入（且不影响正确性）。
                Processed.RemoveRange(0, kMaxProcessed / 2);
            }

            Processed.Add(citizenId);
            DeathsToday += 1;
            DeathsTotal += 1;
            if (attributedLoss > 0d)
            {
                AttributedLossTotal += attributedLoss;
            }

            return true;
        }
    }
}
