using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **5% 持股锁定**（"单个市民或机构持股超过总股本 5% ⇒ 10 天内不得卖出"）。
    ///
    /// ===== 为什么是「以桶代主体」（重要，不要当成真实逐人持股）=====
    /// 本模组的市民持仓**不是逐人**的：`MarketAsset.CitizenHeldShares` 是全城一个聚合股数，
    /// 只按**三桶权重**（散户 / 大户 / 机构）拆成三份，见
    /// <see cref="MarketEngine.DistributeCitizenHoldings"/> 与
    /// <see cref="MarketEngine.NormalizeTierWeights"/>。代码里**没有** `Citizen#2175` 那样的
    /// 逐人持仓条目（逐人 ID 目前只存在于市民贷款 `s_LoanBook`）。
    ///
    /// 因此本规则把**三个桶当成三个"持有人"**：
    /// * 某桶的持股比例 = 该桶股数 ÷ 总股本 = (聚合股数 × 该桶权重) ÷ `MarketAsset.Shares`；
    /// * 该比例 &gt; 5% ⇒ 这一桶在 10 个游戏日内不得减持（增量买入仍然允许）；
    /// * **玩家完全不受影响**：玩家持仓走 `Position` / `TradingEngine`，从不进入这三个桶，
    ///   本文件也没有任何一条判定会读到玩家仓位（玩家豁免是**结构性**的，不是靠特判）。
    ///
    /// 这是**简化**，如实说明：真实规则针对的是"某一个真实主体"，而散户桶背后其实是成千上万个
    /// 小市民 —— 用桶当主体会**高估**单个主体的占比（散户桶动辄占总股本十几 %），
    /// 于是"锁定"会比真实世界更频繁地触发。要变成真实逐人判定，必须先给市民持仓引入
    /// 逐人账本（工作量远大于本规则），本次不做。
    ///
    /// 纯函数，不碰引擎状态：所有阈值 / 天数 / 相邻日的行为都能被单测逐位钉死。
    /// </summary>
    public static class BlockHolderLockRules
    {
        /// <summary>举牌阈值（**占总股本百分比**，单位 %）。严格大于它才算触发。</summary>
        public const double kBlockHolderThreshold = 5d;

        /// <summary>锁定期长度（游戏日）：从**首次达成** 5% 的那一天起算。</summary>
        public const int kBlockHolderDays = 10;

        /// <summary>浮点比较容差（只用于"严格大于"判定，避免 5.0000000001 抖动）。</summary>
        private const double kEpsilon = 1e-9d;

        /// <summary>总股本占比（单位 %）。总股本 ≤ 0（旧存档未补齐）时返回 0，绝不除零。</summary>
        public static double SharePercent(double shares, double totalShares)
        {
            if (double.IsNaN(shares) || double.IsInfinity(shares) || shares <= 0d)
            {
                return 0d;
            }

            if (double.IsNaN(totalShares) || double.IsInfinity(totalShares) || totalShares <= 0d)
            {
                return 0d;
            }

            double percent = shares / totalShares * 100d;
            if (double.IsNaN(percent) || double.IsInfinity(percent) || percent < 0d)
            {
                return 0d;
            }

            return percent;
        }

        /// <summary>该占比是否已**超过** 5%（恰好 5.0% 不算超过 —— 与"超过总股本 5%"的措辞一致）。</summary>
        public static bool IsBlockHolder(double sharePercent)
        {
            return !double.IsNaN(sharePercent)
                && sharePercent > kBlockHolderThreshold + kEpsilon;
        }

        /// <summary>达成日 ⇒ 锁到哪一天（不含）：`达成日 + kBlockHolderDays`。</summary>
        /// <remarks>
        /// 口径：达成日记为第 1 天。达成日 = 1 ⇒ 锁定日 1..10（第 10 日仍锁），第 11 日解锁 ——
        /// 与断言"第 10 日仍锁 / 第 11 日解锁"逐位一致。
        /// </remarks>
        public static int LockUntilDayFor(int achievedDayIndex)
        {
            return achievedDayIndex + kBlockHolderDays;
        }

        /// <summary>该桶此刻是否仍在锁定期内。</summary>
        public static bool IsLocked(int lockUntilDay, int dayIndex)
        {
            return lockUntilDay >= 0 && dayIndex < lockUntilDay;
        }

        /// <summary>锁定期剩余天数（未锁定 = 0）。</summary>
        public static int RemainingDays(int lockUntilDay, int dayIndex)
        {
            if (!IsLocked(lockUntilDay, dayIndex))
            {
                return 0;
            }

            int remaining = lockUntilDay - dayIndex;
            return remaining < 0 ? 0 : remaining;
        }

        /// <summary>
        /// 每拍推进一次"举牌 ⇒ 锁定"状态机（**唯一的写入口径**）。
        ///
        /// 规则：
        /// * 占比 ≤ 5% ⇒ 解除锁定并复位（下次再举牌重新起算）；
        /// * 占比 &gt; 5% 且此前没举牌过 ⇒ **当天起算** 10 天；
        /// * 占比 &gt; 5% 且已在锁定期内 ⇒ **不重置**计时（真实规则是"每次举牌才重置"，
        ///   游戏内简化为**首次达成起算**，因此继续增持也是第 11 日准时解锁）。
        /// </summary>
        public static void Advance(
            bool armed,
            int lockUntilDay,
            double sharePercent,
            int dayIndex,
            out bool newArmed,
            out int newLockUntilDay)
        {
            newArmed = armed;
            newLockUntilDay = lockUntilDay;

            if (!IsBlockHolder(sharePercent))
            {
                // 跌破阈值 ⇒ 这一桶重新变成"普通人"，锁与计时一起清零。
                newArmed = false;
                newLockUntilDay = -1;
                return;
            }

            if (!armed)
            {
                // 首次举牌：达成日 + 10。
                newArmed = true;
                newLockUntilDay = LockUntilDayFor(dayIndex);
                return;
            }

            if (newLockUntilDay < 0)
            {
                // 防御：armed 但到期日丢失（旧存档 / 手工写坏）⇒ 从今天重新起算，绝不出现"永久锁定"。
                newLockUntilDay = LockUntilDayFor(dayIndex);
            }
        }

        // ------------------------------------------------------------------
        // 三桶 ⇒ MarketAsset 字段的只读 / 唯一写入口径
        // ------------------------------------------------------------------

        /// <summary>桶的中文名（错误文案 / 界面共用一份，避免两处写法漂移）。</summary>
        public static string TierLabel(CitizenTier tier)
        {
            switch (tier)
            {
                case CitizenTier.Retail:
                    return "散户";
                case CitizenTier.Affluent:
                    return "大户";
                default:
                    return "机构";
            }
        }

        /// <summary>该桶的锁定到期日（-1 = 未锁定 / 从未举牌）。</summary>
        public static int LockUntilDayOf(MarketAsset asset, CitizenTier tier)
        {
            if (asset == null)
            {
                return -1;
            }

            switch (tier)
            {
                case CitizenTier.Retail:
                    return asset.CitizenBlockHolderLockUntilRetail;
                case CitizenTier.Affluent:
                    return asset.CitizenBlockHolderLockUntilAffluent;
                default:
                    return asset.CitizenBlockHolderLockUntilInstitution;
            }
        }

        /// <summary>该桶是否已"举牌过"（占比曾超过 5% 且尚未跌破）。</summary>
        public static bool ArmedOf(MarketAsset asset, CitizenTier tier)
        {
            if (asset == null)
            {
                return false;
            }

            switch (tier)
            {
                case CitizenTier.Retail:
                    return asset.CitizenBlockHolderArmedRetail;
                case CitizenTier.Affluent:
                    return asset.CitizenBlockHolderArmedAffluent;
                default:
                    return asset.CitizenBlockHolderArmedInstitution;
            }
        }

        /// <summary>唯一写入口：引擎每拍调用（见 <see cref="MarketEngine"/> 的持仓分摊）。</summary>
        public static void SetLockState(MarketAsset asset, CitizenTier tier, bool armed, int lockUntilDay)
        {
            if (asset == null)
            {
                return;
            }

            int until = lockUntilDay < 0 ? -1 : lockUntilDay;
            switch (tier)
            {
                case CitizenTier.Retail:
                    asset.CitizenBlockHolderArmedRetail = armed;
                    asset.CitizenBlockHolderLockUntilRetail = until;
                    break;
                case CitizenTier.Affluent:
                    asset.CitizenBlockHolderArmedAffluent = armed;
                    asset.CitizenBlockHolderLockUntilAffluent = until;
                    break;
                default:
                    asset.CitizenBlockHolderArmedInstitution = armed;
                    asset.CitizenBlockHolderLockUntilInstitution = until;
                    break;
            }
        }

        /// <summary>
        /// 该桶当前持有的股数（= 聚合持股 × 归一化权重）。
        ///
        /// ⚠️ **口径裁定（第二轮审计 #17，改 B 方案）**：本方法**刻意**不读分桶账本
        /// （`CitizenHoldingValueRetail/Affluent/Institution`），账本只服务**异动锁 / 500 万门槛**
        /// （`MarketEngine.BucketHoldingValueOf`）。理由（实测）：
        ///   · 改成读账本会让 5% 举牌锁的触发时点整体偏移，直接打破已钉死的
        ///     "第 10 日仍锁 / 第 11 日解锁"行为（域测试 ④ 立刻红）；
        ///   · 账本只在成长板 / 异动锁 / 复牌抛盘期间维护，其余时候是 -1，
        ///     "统一口径"必须先把账本变成**全路径恒维护**，那是一次独立改造。
        /// ⇒ 现状：5% 锁按"聚合 × 权重"（本方法），异动锁按账本；
        ///    两者分叉时以**本方法**为准（举牌锁是制度性闸门，异动锁是玩法闸门）。
        /// </summary>
        public static double BucketShares(MarketAsset asset, CitizenTier tier)
        {
            if (asset == null)
            {
                return 0d;
            }

            double held = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
            if (held <= 0d)
            {
                return 0d;
            }

            double retail;
            double affluent;
            double institution;
            MarketEngine.NormalizeTierWeights(asset, out retail, out affluent, out institution);

            switch (tier)
            {
                case CitizenTier.Retail:
                    return held * retail;
                case CitizenTier.Affluent:
                    return held * affluent;
                default:
                    return held * institution;
            }
        }

        /// <summary>该桶占**总股本**的百分比（0..100）。总股本缺失时返回 0。</summary>
        public static double BucketSharePercent(MarketAsset asset, CitizenTier tier)
        {
            if (asset == null)
            {
                return 0d;
            }

            return SharePercent(BucketShares(asset, tier), asset.Shares);
        }

        /// <summary>该桶的冻结股数（T+1 / T+3 口径，按桶分账）。</summary>
        public static double BucketFrozenShares(MarketAsset asset, CitizenTier tier)
        {
            if (asset == null)
            {
                return 0d;
            }

            switch (tier)
            {
                case CitizenTier.Retail:
                    return asset.CitizenFrozenSharesRetail;
                case CitizenTier.Affluent:
                    return asset.CitizenFrozenSharesAffluent;
                default:
                    return asset.CitizenFrozenSharesInstitution;
            }
        }

        /// <summary>该标的此刻是否有**任意**一桶处于锁定期。</summary>
        public static bool AnyLocked(MarketAsset asset, int dayIndex)
        {
            return IsLocked(LockUntilDayOf(asset, CitizenTier.Retail), dayIndex)
                || IsLocked(LockUntilDayOf(asset, CitizenTier.Affluent), dayIndex)
                || IsLocked(LockUntilDayOf(asset, CitizenTier.Institution), dayIndex);
        }

        /// <summary>锁定桶里"剩余天数最少"的那一个（用于错误文案；未锁定返回 null 语义的 -1）。</summary>
        public static CitizenTier? FirstLockedTier(MarketAsset asset, int dayIndex)
        {
            if (IsLocked(LockUntilDayOf(asset, CitizenTier.Retail), dayIndex))
            {
                return CitizenTier.Retail;
            }

            if (IsLocked(LockUntilDayOf(asset, CitizenTier.Affluent), dayIndex))
            {
                return CitizenTier.Affluent;
            }

            if (IsLocked(LockUntilDayOf(asset, CitizenTier.Institution), dayIndex))
            {
                return CitizenTier.Institution;
            }

            return null;
        }

        /// <summary>
        /// 明确的拒绝原因（**必含 "5%" 与剩余天数**）：锁定期内卖出被拒时用它，
        /// 不要另写一份文案（真实事故：两处文案漂移后玩家看不懂拒绝理由）。
        /// </summary>
        public static string LockedSellReason(MarketAsset asset, int dayIndex)
        {
            CitizenTier? tier = FirstLockedTier(asset, dayIndex);
            if (tier == null)
            {
                return string.Empty;
            }

            CitizenTier value = tier.Value;
            double percent = BucketSharePercent(asset, value);
            int remaining = RemainingDays(LockUntilDayOf(asset, value), dayIndex);
            return "「" + TierLabel(value) + "」持股 "
                + percent.ToString("0.##") + "% 超过 5%（占总股本）⇒ 5% 持股锁定，剩余 "
                + remaining.ToString() + " 天不得减持";
        }

        /// <summary>
        /// 把**外部已算好的可卖额度**（例如"持仓 − 冻结"再按自由流通股本封顶）削到"未锁定部分"。
        ///
        /// 这是四个卖出入口共用的收口（`ExchangeStore.CitizenSellableLocked` 的尾端）：
        /// 未触发锁定 ⇒ **逐位返回入参**（不做任何 clamp / 重排），因此未触发的标的与改动前完全一致。
        /// </summary>
        public static double ClampToUnlocked(MarketAsset asset, int dayIndex, double available)
        {
            if (asset == null)
            {
                return 0d;
            }

            if (!AnyLocked(asset, dayIndex))
            {
                return available;
            }

            double result = available;
            CitizenTier[] tiers = { CitizenTier.Retail, CitizenTier.Affluent, CitizenTier.Institution };
            for (int i = 0; i < tiers.Length; i++)
            {
                if (!IsLocked(LockUntilDayOf(asset, tiers[i]), dayIndex))
                {
                    continue;
                }

                double bucketSellable = BucketShares(asset, tiers[i]) - BucketFrozenShares(asset, tiers[i]);
                if (bucketSellable > 0d)
                {
                    result -= bucketSellable;
                }
            }

            return result > 0d ? result : 0d;
        }

        /// <summary>
        /// 该标的**可卖**的市民股数（纯函数版：`持仓 − 冻结 − 挂单占用` 再削掉锁定桶）。
        ///
        /// 未触发锁定（`AnyLocked == false`）时返回 `held - frozen - pending` **原样（不 clamp）**——
        /// 与改动前的算式逐位一致，未触发的标的完全不受本规则影响。
        ///
        /// 触发锁定时：把每个**锁定桶**的"可卖份额"（该桶股数 − 该桶冻结）整段扣掉，
        /// 即"锁定桶一股都不许卖，未锁定的桶照常卖"。
        /// </summary>
        public static double SellableShares(MarketAsset asset, int dayIndex, double pendingShares)
        {
            if (asset == null)
            {
                return 0d;
            }

            double held = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
            double frozen = asset.CitizenFrozenShares;
            double pending = pendingShares > 0d ? pendingShares : 0d;
            return ClampToUnlocked(asset, dayIndex, held - frozen - pending);
        }
    }
}
