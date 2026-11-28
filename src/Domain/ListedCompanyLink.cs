using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 本地上市公司 ↔ **游戏公司实体** 的绑定判定（纯规则：无 Unity / 无实体 API，可单测）。
    ///
    /// <para>
    /// **为什么需要这个类**（玩家核查项）：
    /// 上市公司此前只有一个字符串 <c>ListedCompanyId</c>，它由扫描那一刻的 <c>entity.Index</c>
    /// 派生（`COMP000123`），之后**再没有任何东西确认那个实体还在**。
    /// 后果：游戏里那家公司被拆掉 / 倒闭 / 搬迁走了，标的仍会永远交易下去，
    /// 名字冻结在上市那一刻，价格只由城市因子推动 —— 面板上是一条"活着的鬼"。
    /// </para>
    ///
    /// <para>
    /// 本类把"还在不在"的判定集中到一处，让领域层（存档 / 快照 / 停牌）与游戏层
    /// （`ExchangeExtension` 的每日扫描）用**同一套口径**：
    /// </para>
    ///
    /// <list type="number">
    /// <item><description><b>未绑定</b>（Index = <see cref="kUnbound"/>）：旧存档 / 非本地标的 / 从未扫描到。
    /// ⇒ **不判定、不自动停牌**（旧档必须能安全导入，且绝不能被"过早停牌"误伤）；</description></item>
    /// <item><description><b>版本变了</b>：CS2 的 <c>Entity</c> 由 (Index, Version) 组成，
    /// 公司被拆除后 Index 会被**新公司复用** ⇒ 版本不同 = **另一个实体** = 老公司确定消失。
    /// 这是确定性事件（不是采样噪声）⇒ 立即停牌，不必等满 <see cref="kMissingDaysBeforeSuspend"/> 天；</description></item>
    /// <item><description><b>版本缺失</b>（只有 Index，旧口径）：退回"名字 + 行业"比对，
    /// 任一变化即视为不同实体（兜底，正常链路不会走到）；</description></item>
    /// <item><description><b>连续未见</b>：扫描是**限流**的（`CompanyScanner.kMaxPerScan = 400` 家/日），
    /// 大城市的公司数可能上千 ⇒ "今天没扫到"绝不等于"消失"，
    /// 必须连续 <see cref="kMissingDaysBeforeSuspend"/> 个游戏日都没扫到才停牌。</description></item>
    /// </list>
    ///
    /// <para>
    /// ⚠️ 本类**只产出"该不该停牌"的判定**，绝不碰风险警示 / 退市状态机
    /// （ST / *ST / 退市整理期那条线，<c>RiskWarningState</c> 另有主人）。
    /// 停牌（<c>MarketAsset.Suspended</c>）与退市是两层独立闸门：
    /// 公司消失后**只停牌，不自动退市**，退市与否由玩家在监管面板决定。
    /// </para>
    /// </summary>
    public static class ListedCompanyLink
    {
        /// <summary>未绑定哨兵值（旧存档 / 非本地标的）。</summary>
        public const int kUnbound = -1;

        /// <summary>
        /// **连续多少个游戏日没被扫描到**才判定"公司实体已消失"并停牌。
        ///
        /// <para>
        /// 为什么是 5：扫描限流 400 家/日（<c>CompanyScanner.kMaxPerScan</c>），
        /// 公司数上千的城市里 1~2 天没扫到极可能是排队，不是消失；5 天连续未见才足以排除排队。
        /// 比真实 A 股的停牌口径宽松，但这是游戏节奏下的合理折中（玩家裁定）。
        /// </para>
        /// </summary>
        public const int kMissingDaysBeforeSuspend = 5;

        /// <summary>
        /// 停牌判定窗口的**上限**（天数）。公司数异常巨大时窗口会自动变长，
        /// 但必须有天花板：否则一次数据异常（比如报告了天量公司数）会让
        /// "公司消失"永远判不出来，等于把这整道闸门关掉。
        /// </summary>
        public const int kMaxMissingDaysWindow = 30;

        /// <summary>
        /// **有效的"连续未见"停牌天数**（玩家裁定：自适应，防大城市误停牌）。
        ///
        /// 为什么要自适应：扫描是限流的（每天最多 <paramref name="perScanCapacity"/> 家），
        /// 公司数越多，扫完一轮需要的天数就越长。"5 天没扫到"在 3000 家公司的城市里
        /// 根本不能说明它消失了 —— 那只是轮转还没轮到它。
        ///
        /// 口径：<c>ceil(公司数 / 每次上限) + 1</c>，且不小于 <see cref="kMissingDaysBeforeSuspend"/>：
        /// <list type="bullet">
        /// <item><description>≤ 400 家 / 400 ⇒ max(5, 2) = **5 天**（与原口径一致，不回归）；</description></item>
        /// <item><description>3000 家 / 400 ⇒ max(5, ceil(7.5)+1 = 9) = **9 天**。</description></item>
        /// </list>
        /// 任一侧参数无效（&lt;= 0，含"还没报告过覆盖率"）⇒ 退回 5 天（安全默认）。
        /// </summary>
        public static int EffectiveMissingDaysBeforeSuspend(int companyCount, int perScanCapacity)
        {
            if (companyCount <= 0 || perScanCapacity <= 0)
            {
                return kMissingDaysBeforeSuspend;
            }

            // ceil(公司数 / 上限)，整数运算避免浮点误差。
            int rounds = (companyCount + perScanCapacity - 1) / perScanCapacity;
            int required = rounds + 1;
            if (required < kMissingDaysBeforeSuspend)
            {
                required = kMissingDaysBeforeSuspend;
            }

            if (required > kMaxMissingDaysWindow)
            {
                required = kMaxMissingDaysWindow;
            }

            return required;
        }

        /// <summary>
        /// **人工复牌宽限**（玩家裁定）：最近一次人工复牌日与最近一次命中日取**较大**的一方。
        ///
        /// 效果：玩家手动复牌后，停牌计时器从复牌日重新起算（观察期内不会再被自动停），
        /// 不会"第二天又被停牌"；观察期过后公司仍不在 ⇒ 再停（这是正确结果）。
        /// 任一侧为 -1 表示"没有"。
        /// </summary>
        public static int EffectiveLastSeenDay(int lastSeenDay, int resumedDay)
        {
            if (resumedDay < 0)
            {
                return lastSeenDay;
            }

            if (lastSeenDay < 0)
            {
                return resumedDay;
            }

            return resumedDay > lastSeenDay ? resumedDay : lastSeenDay;
        }

        /// <summary>是否已绑定到某个游戏公司实体。</summary>
        public static bool IsBound(int entityIndex)
        {
            return entityIndex >= 0;
        }

        /// <summary>是否记录了实体版本（旧口径只有 Index）。</summary>
        public static bool HasVersion(int entityVersion)
        {
            return entityVersion >= 0;
        }

        /// <summary>
        /// 两个 (Index, Version) 是否指向**同一个**实体。
        /// 版本任一侧缺失时退化为"Index 相同即视为同一实体"（由调用方再用名字 / 行业兜底）。
        /// </summary>
        public static bool IsSameEntity(int storedIndex, int storedVersion, int entityIndex, int entityVersion)
        {
            if (storedIndex != entityIndex)
            {
                return false;
            }

            if (!HasVersion(storedVersion) || !HasVersion(entityVersion))
            {
                return true;
            }

            return storedVersion == entityVersion;
        }

        /// <summary>
        /// **确定性的"实体已被替换"**（不是"没扫到"的采样噪声）：Index 相同但 Version 不同。
        /// 命中即可立刻停牌，不必等满 <see cref="kMissingDaysBeforeSuspend"/> 天。
        /// </summary>
        public static bool IsEntityReplaced(int storedIndex, int storedVersion, int entityIndex, int entityVersion)
        {
            if (!IsBound(storedIndex) || storedIndex != entityIndex)
            {
                return false;
            }

            if (!HasVersion(storedVersion) || !HasVersion(entityVersion))
            {
                return false;
            }

            return storedVersion != entityVersion;
        }

        /// <summary>
        /// 名字 + 行业兜底比对（**仅当版本缺失时**使用）：任一变化即视为不同实体。
        /// 行业为空串时视为"未知"，不参与比对（避免旧档缺字段造成误判）。
        /// </summary>
        public static bool SameEntityByName(string storedName, string storedSector, string entityName, string entitySector)
        {
            if (!SameText(storedName, entityName))
            {
                return false;
            }

            if (string.IsNullOrEmpty(storedSector) || string.IsNullOrEmpty(entitySector))
            {
                return true;
            }

            return SameText(storedSector, entitySector);
        }

        /// <summary>两个文本是否相同（忽略首尾空白与大小写；null 与空串等价）。</summary>
        public static bool SameText(string left, string right)
        {
            return string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);
        }

        private static string Normalize(string value)
        {
            return value == null ? string.Empty : value.Trim();
        }

        /// <summary>
        /// 从"最近一次命中日"到 <paramref name="dayIndex"/> 的间隔天数。
        /// 任一侧无效（&lt; 0）返回 -1；同一天或时钟倒退返回 0。
        /// </summary>
        public static int MissingDays(int lastSeenDay, int dayIndex)
        {
            if (lastSeenDay < 0 || dayIndex < 0)
            {
                return -1;
            }

            return dayIndex > lastSeenDay ? dayIndex - lastSeenDay : 0;
        }

        /// <summary>
        /// 连续未见是否已达停牌阈值。
        /// **未绑定 / 从未命中 ⇒ 恒 false**（旧存档安全：不会被"过早停牌"误伤）。
        /// </summary>
        public static bool ShouldSuspendForMissing(int entityIndex, int lastSeenDay, int dayIndex)
        {
            return ShouldSuspendForMissing(entityIndex, lastSeenDay, dayIndex, kMissingDaysBeforeSuspend);
        }

        /// <summary>
        /// 连续未见是否已达**给定窗口**（<paramref name="windowDays"/>，见
        /// <see cref="EffectiveMissingDaysBeforeSuspend"/>）。
        /// 未绑定 / 从未命中 ⇒ 恒 false；窗口 &lt; 1 ⇒ 退回默认 5 天。
        /// </summary>
        public static bool ShouldSuspendForMissing(int entityIndex, int lastSeenDay, int dayIndex, int windowDays)
        {
            if (!IsBound(entityIndex) || lastSeenDay < 0)
            {
                return false;
            }

            int window = windowDays < 1 ? kMissingDaysBeforeSuspend : windowDays;
            return MissingDays(lastSeenDay, dayIndex) >= window;
        }

        /// <summary>
        /// 是否应当把**游戏里的公司名**采纳为显示名。
        ///
        /// 三条否决：玩家自定义过（<paramref name="playerRenamed"/>，永不复盖）、
        /// 游戏名为空、与当前显示名相同（无需变更）。
        /// </summary>
        public static bool ShouldAdoptGameName(bool playerRenamed, string gameName, string displayName)
        {
            if (playerRenamed)
            {
                return false;
            }

            if (string.IsNullOrEmpty(Normalize(gameName)))
            {
                return false;
            }

            return !SameText(gameName, displayName);
        }
    }
}
