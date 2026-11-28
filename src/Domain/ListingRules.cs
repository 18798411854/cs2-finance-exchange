using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **新股上市**（上市初期无涨跌幅限制 + 限售股）的全部阈值与常量。
    ///
    /// 参照中国 A 股（创业板 / 科创板 / 主板注册制）真实规则，缩放到游戏节奏：
    /// <list type="bullet">
    /// <item><description>上市后 <b>前 5 个游戏日不设涨跌幅限制</b>（真实：前 5 个交易日）；</description></item>
    /// <item><description>控股股东 + 发行商（保荐人跟投）<b>30 个游戏日限售</b>（真实：36 个月）；</description></item>
    /// <item><description>其他原始股东（Pre-IPO 股东）<b>15 个游戏日限售</b>（真实：12 个月）。</description></item>
    /// </list>
    ///
    /// ⚠️ 为什么"缩放"而不是照抄真实月份：游戏 1 年只有 12 天（1 天 = 1 个月），
    /// 30 日 ≈ 2.5 个游戏年，已经足够让玩家感受到"大股东锁仓"；照抄 36 个月会把
    /// 限售期拉到 3 个现实小时以上，等于永远不解禁。
    ///
    /// ⚠️ 本文件只放**纯规则**（与 <see cref="RiskWarningRules"/> 同风格，可单测）：
    /// 不读行情、不写状态；落地（改字段 / 写公告 / 打冲击）全部在 ExchangeStore。
    /// **不要**在这里实现第二套涨跌幅限制 —— 上市初期无限制复用既有的
    /// <see cref="MarketAsset.NoPriceLimit"/>（与 ST 退市整理期同一机制）。
    /// </summary>
    public static class ListingRules
    {
        /// <summary>
        /// 上市初期（不设涨跌幅限制）的游戏日数 = **5**。
        /// 上市日算第 1 日（<c>ListingDayIndex</c> 当天），因此实际覆盖
        /// <c>currentDay - listingDay ∈ [0, 4]</c>，第 6 个游戏日起恢复正常涨跌幅。
        /// </summary>
        public const int NoPriceLimitDays = 5;

        /// <summary>
        /// 控股股东 + 发行商（大额限售）的限售日数 = **30**（真实 36 个月）。
        /// </summary>
        public const int RestrictedDaysMajor = 30;

        /// <summary>
        /// 其他原始股东（小额限售）的限售日数 = **15**（真实 12 个月）。
        /// </summary>
        public const int RestrictedDaysMinor = 15;

        /// <summary>控股股东限售比例（占总股本）= 45%。真实 A 股 IPO 后控股股东通常 40–50%。</summary>
        public const double RestrictedFractionControlling = 0.45d;

        /// <summary>发行商（保荐机构跟投 / 战略配售）限售比例 = 10%。与控股股东同档 30 日。</summary>
        public const double RestrictedFractionIssuer = 0.10d;

        /// <summary>其他原始股东限售比例 = 15%（15 日档）。</summary>
        public const double RestrictedFractionMinor = 0.15d;

        /// <summary>
        /// 上市首日**自由流通比例**（= 1 − 45% − 10% − 15% = 30%）。
        /// 真实 A 股新股上市首日流通比例通常 25%–35%，取 30% 作为游戏内口径。
        /// </summary>
        public const double InitialFreeFloatFraction =
            1d - RestrictedFractionControlling - RestrictedFractionIssuer - RestrictedFractionMinor;

        /// <summary>
        /// 小额限售股解禁时的**一次性供给冲击**（herd 脉冲，负 = 折价抛压）。
        /// 复用 <c>MarketEngine.NoteRiskShock</c> 的既有衰减机制，**不新造冲击系统**。
        /// 量级刻意小于大宗解禁：15% 股本解禁 ≈ 一次"温和的减持公告"。
        /// </summary>
        public const double ReleaseHerdMinor = -0.06d;

        /// <summary>大额限售股（控股股东 + 发行商）解禁时的供给冲击（herd 脉冲，负 = 折价抛压）。</summary>
        public const double ReleaseHerdMajor = -0.12d;

        /// <summary>
        /// 判定"这只标的是不是新股"：<c>ListingDayIndex &gt;= 0</c>。
        /// <b>-1 = 非新股</b>（内置标的 / 旧存档 / 并购重建），因此旧档读入后
        /// **不会**凭空获得 5 日无限制，也不会凭空多出限售股。
        /// </summary>
        public static bool IsNewListing(int listingDayIndex)
        {
            return listingDayIndex >= 0;
        }

        /// <summary>
        /// **上市初期是否无涨跌幅限制**（上市日 = 第 1 日，前 5 个游戏日）。
        ///
        /// 这是"新股"唯一的判定入口：调用方（ExchangeStore.SyncRiskPriceLimit）
        /// 把它与退市整理期的无限制条件**或**起来，最后统一写进
        /// <see cref="MarketAsset.NoPriceLimit"/> —— 全市场只有一份无限价表达。
        /// </summary>
        public static bool IsNoPriceLimitGrace(int listingDayIndex, int currentDayIndex)
        {
            if (listingDayIndex < 0 || currentDayIndex < 0)
            {
                return false;
            }

            int elapsed = currentDayIndex - listingDayIndex;
            return elapsed >= 0 && elapsed < ListingRules.NoPriceLimitDays;
        }

        /// <summary>上市初期还剩几个游戏日不设涨跌幅（0 = 已恢复限制 / 非新股）。</summary>
        public static int NoPriceLimitDaysRemaining(int listingDayIndex, int currentDayIndex)
        {
            if (!IsNoPriceLimitGrace(listingDayIndex, currentDayIndex))
            {
                return 0;
            }

            return ListingRules.NoPriceLimitDays - (currentDayIndex - listingDayIndex);
        }

        /// <summary>大额限售股（30 日档）的解除日；-1 = 非新股。</summary>
        public static int MajorReleaseDay(int listingDayIndex)
        {
            return listingDayIndex < 0 ? -1 : listingDayIndex + ListingRules.RestrictedDaysMajor;
        }

        /// <summary>小额限售股（15 日档）的解除日；-1 = 非新股。</summary>
        public static int MinorReleaseDay(int listingDayIndex)
        {
            return listingDayIndex < 0 ? -1 : listingDayIndex + ListingRules.RestrictedDaysMinor;
        }

        /// <summary>
        /// **下一个**解除日（界面"解除日：第 D 天"用它）：
        /// 还有小额限售 ⇒ 小额解除日；否则还有大额限售 ⇒ 大额解除日；全部解禁 ⇒ -1。
        /// </summary>
        public static int NextReleaseDay(int listingDayIndex, double restrictedMinor, double restrictedMajor)
        {
            if (listingDayIndex < 0)
            {
                return -1;
            }

            if (restrictedMinor > kShareEpsilon)
            {
                return MinorReleaseDay(listingDayIndex);
            }

            if (restrictedMajor > kShareEpsilon)
            {
                return MajorReleaseDay(listingDayIndex);
            }

            return -1;
        }

        /// <summary>小额限售股是否应在今天解禁（到期即解禁，不等玩家操作）。</summary>
        public static bool ShouldReleaseMinor(int listingDayIndex, int currentDayIndex, double remainingMinor)
        {
            if (listingDayIndex < 0 || currentDayIndex < 0 || remainingMinor <= kShareEpsilon)
            {
                return false;
            }

            return currentDayIndex >= MinorReleaseDay(listingDayIndex);
        }

        /// <summary>大额限售股是否应在今天解禁。</summary>
        public static bool ShouldReleaseMajor(int listingDayIndex, int currentDayIndex, double remainingMajor)
        {
            if (listingDayIndex < 0 || currentDayIndex < 0 || remainingMajor <= kShareEpsilon)
            {
                return false;
            }

            return currentDayIndex >= MajorReleaseDay(listingDayIndex);
        }

        /// <summary>
        /// 按总股本切分两档限售股（向下取整到整股，且**不超过总股本**）。
        ///
        /// 为什么限售股是"总股本的一部分"而不是"某个股东的持仓"（落地方案 B）：
        /// 本模组的持仓只有两本账 —— 玩家 <see cref="Position"/> 与市民/机构三桶聚合，
        /// **没有"控股股东持仓"这个概念**（盘查结论 ③）。因此限售股必须从
        /// 可分配股本里**扣掉**：它不属于任何人 ⇒ 谁也卖不掉，也不进自由流通。
        /// </summary>
        public static void SplitRestrictedShares(
            double totalShares,
            out double restrictedMajor,
            out double restrictedMinor)
        {
            restrictedMajor = 0d;
            restrictedMinor = 0d;
            if (!(totalShares > 0d) || double.IsNaN(totalShares) || double.IsInfinity(totalShares))
            {
                return;
            }

            double majorFraction = ListingRules.RestrictedFractionControlling
                + ListingRules.RestrictedFractionIssuer;
            double major = Math.Floor(totalShares * majorFraction);
            double minor = Math.Floor(totalShares * ListingRules.RestrictedFractionMinor);
            if (major < 0d)
            {
                major = 0d;
            }

            if (minor < 0d)
            {
                minor = 0d;
            }

            // 守恒：限售股之和永远不得超过总股本（否则自由流通会变成负数）。
            if (major + minor > totalShares)
            {
                double scale = totalShares / (major + minor);
                major = Math.Floor(major * scale);
                minor = Math.Floor(minor * scale);
            }

            restrictedMajor = major;
            restrictedMinor = minor;
        }

        /// <summary>自由流通股本 = 总股本 − 限售股（<b>换手率分母 / 可卖量上限</b>都用它）。</summary>
        public static double FreeFloatShares(double totalShares, double restrictedShares)
        {
            if (!(totalShares > 0d) || double.IsNaN(totalShares))
            {
                return 0d;
            }

            if (!(restrictedShares > 0d) || double.IsNaN(restrictedShares))
            {
                return totalShares;
            }

            double free = totalShares - restrictedShares;
            return free > 0d ? free : 0d;
        }

        /// <summary>限售股占总股本的百分比（0..100）。</summary>
        public static double RestrictedPercent(double totalShares, double restrictedShares)
        {
            if (!(totalShares > 0d) || !(restrictedShares > 0d))
            {
                return 0d;
            }

            double percent = restrictedShares / totalShares * 100d;
            if (percent < 0d)
            {
                return 0d;
            }

            return percent > 100d ? 100d : percent;
        }

        /// <summary>「剩余 N 日不限涨跌幅」的界面文案（中文，供领域层公告 / 界面兜底共用）。</summary>
        public static string DescribeNoLimitRemaining(int remainingDays)
        {
            if (remainingDays <= 0)
            {
                return string.Empty;
            }

            return "新股（剩余 " + remainingDays.ToString() + " 日不限涨跌幅）";
        }

        /// <summary>限售股文案：「限售股 X 万股 / 占比 Y%（解除日：第 D 天）」。</summary>
        public static string DescribeRestricted(double restrictedShares, double percent, int releaseDay)
        {
            if (!(restrictedShares > kShareEpsilon))
            {
                return string.Empty;
            }

            string releaseText = releaseDay < 0 ? "已全部解禁" : ("解除日：第 " + releaseDay.ToString() + " 天");
            return string.Format(
                "限售股 {0:0.##} 万股 / 占比 {1:0.##}%（{2}）",
                restrictedShares / 10000d,
                percent,
                releaseText);
        }

        /// <summary>
        /// 股数比较的 epsilon：限售股按整股切分，1 股以下的残值一律当 0
        /// （否则浮点残渣会让"已全部解禁"的标的永远显示还有限售股）。
        /// </summary>
        public const double kShareEpsilon = 0.5d;
    }

    /// <summary>
    /// **新股上市状态**（只读快照）：诊断 / 单测 / 界面兜底共用。
    ///
    /// 为什么要有它：快照里的 6 个键是给界面的，而单测需要看到"上市日 / 两档解除日 /
    /// 可卖上限"这些**不能在界面上重算**的量（断言⑤⑥⑦⑨）。领域层给出唯一事实来源，
    /// 测试与界面读同一份口径，避免"界面和断言各算一遍"。
    /// </summary>
    public sealed class ListingStatus
    {
        /// <summary>标的 id（本地标的是 LC_ + companyId）。</summary>
        public string AssetId;
        /// <summary>交易代码。</summary>
        public string Symbol;
        /// <summary>是否新股（上市日 &gt;= 0）。</summary>
        public bool IsNewListing;
        /// <summary>上市日（游戏日序号；-1 = 非新股）。</summary>
        public int ListingDayIndex = -1;
        /// <summary>上市初期还剩几个游戏日不设涨跌幅（0 = 已恢复 / 非新股）。</summary>
        public int NoLimitDaysRemaining;
        /// <summary>是否无涨跌幅限制（新股初期 **或** 退市整理期，两者已合并）。</summary>
        public bool NoPriceLimit;
        /// <summary>实际生效的涨跌幅幅度（%）；0 = 不限制。</summary>
        public double PriceLimitPercent;
        /// <summary>总股本（股）。</summary>
        public double TotalShares;
        /// <summary>限售股总量（股）。</summary>
        public double RestrictedShares;
        /// <summary>大额档限售股（30 日档）。</summary>
        public double RestrictedSharesMajor;
        /// <summary>小额档限售股（15 日档）。</summary>
        public double RestrictedSharesMinor;
        /// <summary>限售股占总股本比例（%）。</summary>
        public double RestrictedPercent;
        /// <summary>自由流通股本（股）。</summary>
        public double FreeFloatShares;
        /// <summary>大额档解除日（-1 = 无）。</summary>
        public int ReleaseDayMajor = -1;
        /// <summary>小额档解除日（-1 = 无）。</summary>
        public int ReleaseDayMinor = -1;
        /// <summary>下一个解除日（-1 = 已全部解禁 / 非新股）。</summary>
        public int NextReleaseDay = -1;
        /// <summary>市民 / 机构当前可卖股数上限（已被自由流通股本封顶）。</summary>
        public double SellableShares;
        /// <summary>最近一条上市相关公告（空串 = 无）。</summary>
        public string Notice;
    }
}
