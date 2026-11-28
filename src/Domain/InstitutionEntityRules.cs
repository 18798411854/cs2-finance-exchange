using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>机构偏好的板块（真实 A 股的"投资者适当性"在机构侧的映射）。</summary>
    public enum InstitutionBoardPreference
    {
        /// <summary>不限（主板 / 风险警示板 / 成长板都能买）。</summary>
        Any = 0,

        /// <summary>只买主板 + 风险警示板（不买成长板）。</summary>
        MainBoard = 1,

        /// <summary>只买成长板（科创 / 创业板）。</summary>
        GrowthBoard = 2
    }

    /// <summary>
    /// 一家机构在**一只标的**上的持仓（含 5% 举牌锁状态）。
    ///
    /// "逐标的股数"是 B 的核心数据结构：机构桶的聚合值不再按权重折算，而是
    /// **各家 × 各标的之和**（断言 B⑨ 的恒等式）。
    /// </summary>
    [Serializable]
    public sealed class InstitutionHoldingData
    {
        /// <summary>标的 id。</summary>
        public string AssetId;

        /// <summary>持有股数（买入整手、卖出可零股，见 <see cref="BoardAccessRules"/>）。</summary>
        public double Shares;

        /// <summary>是否已"举牌过"（自家持股 ÷ 总股本 &gt; 5% 且尚未跌破）。</summary>
        public bool BlockHolderArmed;

        /// <summary>5% 锁定到期日（-1 = 未锁定）。**逐家**判定，见断言 B⑯。</summary>
        public int BlockHolderLockUntilDay = -1;

        public InstitutionHoldingData()
        {
            AssetId = string.Empty;
            BlockHolderLockUntilDay = -1;
        }
    }

    /// <summary>
    /// **一家机构实体**（改造 B）。
    ///
    /// 为什么需要真实体：改造前"机构"只是三桶里的一个权重（`CitizenInstitutionWeight`），
    /// 持仓按权重折算、5% 限售与异动锁定都只能"锁整个桶"。实体化之后：
    /// <list type="bullet">
    /// <item><description>每家有自己的现金 / 逐标的股数 / 风险偏好 / 板块偏好；</description></item>
    /// <item><description>5% 限售、板块准入、整手、总股本可买量**逐家**判定；</description></item>
    /// <item><description>机构桶 = 各家之和（聚合恒等式），桶接口保持不变。</description></item>
    /// </list>
    /// </summary>
    [Serializable]
    public sealed class InstitutionEntity
    {
        /// <summary>稳定 id（"INST-1" …），随存档往返。</summary>
        public string Id;

        /// <summary>生成序号（决定中文名 / 风险偏好 / 板块偏好，保证确定性）。</summary>
        public int Serial;

        /// <summary>中文名（城市名 + 字号 + 行业，例："新城鼎盛资本"）。绝不允许英文占位名。</summary>
        public string Name;

        /// <summary>资产规模（初始可投资金，决定它分到多少目标份额；也决定"规模过小退出"）。</summary>
        public double Size;

        /// <summary>现金（= 机构桶现金的一部分；Σ 各家现金 ≡ 桶现金）。</summary>
        public double Cash;

        /// <summary>风险偏好 0..1（越高越敢追高 / 越晚止盈）。</summary>
        public double RiskAppetite;

        /// <summary>允许买入的板块，见 <see cref="InstitutionBoardPreference"/>。</summary>
        public int PreferredBoard;

        /// <summary>进入市场的游戏日。</summary>
        public int SinceDay;

        /// <summary>逐标的持仓（只保留 &gt; 0 的，卖出后清零即移除）。</summary>
        public List<InstitutionHoldingData> Holdings;

        public InstitutionEntity()
        {
            Id = string.Empty;
            Name = string.Empty;
            Holdings = new List<InstitutionHoldingData>();
        }

        /// <summary>该机构在某只标的上的持仓记录（没有则 null）。</summary>
        public InstitutionHoldingData FindHolding(string assetId)
        {
            if (Holdings == null || string.IsNullOrEmpty(assetId))
            {
                return null;
            }

            for (int i = 0; i < Holdings.Count; i++)
            {
                InstitutionHoldingData holding = Holdings[i];
                if (holding != null && string.Equals(holding.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return holding;
                }
            }

            return null;
        }

        /// <summary>取（必要时新建）该标的的持仓记录。</summary>
        public InstitutionHoldingData EnsureHolding(string assetId)
        {
            if (Holdings == null)
            {
                Holdings = new List<InstitutionHoldingData>();
            }

            InstitutionHoldingData holding = FindHolding(assetId);
            if (holding == null)
            {
                holding = new InstitutionHoldingData();
                holding.AssetId = assetId ?? string.Empty;
                Holdings.Add(holding);
            }

            return holding;
        }

        /// <summary>该机构的持仓市值合计（按给定价格表；调用方保证价格有效）。</summary>
        public double HoldingsValue(Func<string, double> priceOf)
        {
            if (Holdings == null || priceOf == null)
            {
                return 0d;
            }

            double total = 0d;
            for (int i = 0; i < Holdings.Count; i++)
            {
                InstitutionHoldingData holding = Holdings[i];
                if (holding == null || holding.Shares <= 0d)
                {
                    continue;
                }

                double price = priceOf(holding.AssetId);
                if (price > 0d)
                {
                    total += holding.Shares * price;
                }
            }

            return total;
        }
    }

    /// <summary>
    /// 快照里的一家机构（界面的明细行）。
    ///
    /// 行字段复用既有快照键名（<c>id</c> / <c>name</c> / <c>cash</c> / <c>symbol</c> /
    /// <c>shares</c> / <c>value</c>），新增的唯一键只有 `institutions` / `holdings` /
    /// `holdingsValue` / `totalAssets` / `riskAppetite` / `preferredBoard` / `locked` /
    /// `lockedUntilDay` / `sinceDay` / `sharePercentOfCompany`。
    ///
    /// ⚠️ `holdings` 是**该家的真实逐标的股数**（不是"聚合值 × 权重"折算出来的显示值），
    /// 只下发按市值降序的**前 20 大持仓**（避免快照随标的数量膨胀）。
    /// </summary>
    public sealed class InstitutionRowView
    {
        public string Id;
        public string Name;
        public double Cash;
        public double HoldingsValue;
        public double TotalAssets;
        public double RiskAppetite;
        /// <summary>准入板块代码：any / mainOnly / growthOnly。</summary>
        public string PreferredBoard;
        /// <summary>该机构此刻是否被锁（逐家 5% 锁 或 桶级异动锁）。</summary>
        public bool Locked;
        /// <summary>锁定到期日（-1 = 未锁定；&lt; 当前日表示已解锁）。</summary>
        public int LockedUntilDay;
        public int SinceDay;
        /// <summary>逐标的持仓明细（真实股数，按市值降序，最多 20 行）。</summary>
        public List<InstitutionHoldingRowView> Holdings;

        public InstitutionRowView()
        {
            Id = string.Empty;
            Name = string.Empty;
            PreferredBoard = string.Empty;
            SinceDay = -1;
            LockedUntilDay = -1;
            Holdings = new List<InstitutionHoldingRowView>();
        }
    }

    /// <summary>一家机构在**一只标的**上的持仓明细行（快照 / 界面用）。</summary>
    public sealed class InstitutionHoldingRowView
    {
        public string AssetId;
        public string Symbol;
        public string Name;
        /// <summary>真实持股数（内部账本的股数，不是折算值）。</summary>
        public double Shares;
        /// <summary>持仓市值 = 股数 × 现价。</summary>
        public double Value;
        /// <summary>该股**总股本**占比（0..100；总股本未知 ⇒ 0）。</summary>
        public double SharePercentOfCompany;

        public InstitutionHoldingRowView()
        {
            AssetId = string.Empty;
            Symbol = string.Empty;
            Name = string.Empty;
        }
    }

    /// <summary>
    /// **机构实体化规则**（改造 B 的唯一事实来源，纯函数）。
    ///
    /// ===== 生成 / 退出 =====
    /// <code>
    /// 目标家数 N = clamp(1 + 人口 / 25000, 1, 8)
    /// 每个游戏日检查一次：N 变大 ⇒ 逐个出现（每天最多 1 家）；N 变小 / 破产 ⇒ 退出
    /// 破产判据：现金 &lt; kMinCashForExit **且** 持仓市值 &lt; kMinHoldingsForExit
    /// </code>
    /// 退出时**持仓不凭空消失**：它只是不再是"机构持仓"，价值原样留在市民池里
    /// （聚合口径 `CitizenHoldingValue = 非机构部分 + 机构部分`，实体一删即并入非机构部分），
    /// 现金回到机构桶现金池再分给留下的机构 ⇒ 断言 B⑰ 逐位守恒。
    ///
    /// ===== 交易约束（每家都必须同时满足，见断言 B⑦ / B⑧ / B⑩ / B⑪ / B⑮ / B⑯）=====
    /// <list type="bullet">
    /// <item><description>板块准入：<see cref="CanBuyBoard"/>（偏好 + <see cref="BoardAccessRules"/>）；</description></item>
    /// <item><description>整手：<see cref="LotSharesFor"/>（买入必须是板块最低手数的整数倍）；</description></item>
    /// <item><description>总股本可买量：调用方用 <see cref="ShareSupplyRules"/> 夹；</description></item>
    /// <item><description>现金：调用方按自家现金夹（含手续费）；</description></item>
    /// <item><description>5% 限售：**逐家**用 <see cref="BlockHolderLockRules"/> 的纯函数判定；</description></item>
    /// <item><description>异动锁定：桶级判定为真 ⇒ **每家**都不能减仓（兼容口径，见 B⑮）；</description></item>
    /// <item><description>情绪：<see cref="AppetiteFactor"/> 调制本拍的买入力度（herd 追买 / panic 收手）。</description></item>
    /// </list>
    /// </summary>
    public static class InstitutionEntityRules
    {
        // ===== 生成 / 退出 =====

        /// <summary>机构家数上限（玩家要求 ≤ 8）。</summary>
        public const int kMaxInstitutions = 8;

        /// <summary>每多少人口多一家机构（25000 人 ⇒ 1 家）。</summary>
        public const long kPopulationPerInstitution = 25000L;

        /// <summary>基础家数（人口再少也至少有 1 家，否则"机构"这个概念不存在）。</summary>
        public const int kBaseInstitutions = 1;

        /// <summary>破产判据①：现金低于该值。</summary>
        public const double kMinCashForExit = 1000d;

        /// <summary>破产判据②：持仓市值低于该值（两条**同时**成立才退出）。</summary>
        public const double kMinHoldingsForExit = 1000d;

        /// <summary>每个游戏日最多新增几家（"逐个出现"）。</summary>
        public const int kMaxSpawnsPerDay = 1;

        /// <summary>
        /// 有机构实体时，机构桶占市民总持仓的**下限**（30%）。
        ///
        /// 为什么必须有这条下限（P0 级产品缺陷）：城市还没有本地上市公司时，
        /// <see cref="CitizenTiers.BucketWeights"/> 给出的机构份额是 **0** ⇒
        /// ① 日结算不会给机构桶注资（机构桶现金恒 0）；② 机构目标持仓恒 0 ⇒
        /// 机构实体即使建出来也永远买不到东西（实测：一家都建不出来）。
        /// 真实市场里机构占比不会因为"有没有本地上市公司"变成 0，因此只要场内有机构实体，
        /// 就把机构份额托到 30%。
        ///
        /// ⚠️ 只在 `m_Institutions.Count &gt; 0` 时生效 ⇒ 没有机构的旧场景逐位不变。
        /// </summary>
        public const double kInstitutionFloorShare = 0.30d;

        /// <summary>
        /// 给三桶权重加"机构地板"：机构 &lt; 30% 时托到 30%，其余按 散户:大户 原比例重分。
        /// 权重之和仍恰为 1（调用方可以直接用）。
        /// </summary>
        public static void ApplyInstitutionFloor(ref double retail, ref double affluent, ref double institution)
        {
            if (institution >= kInstitutionFloorShare)
            {
                return;
            }

            double floor = kInstitutionFloorShare;
            double rest = 1d - floor;
            double otherSum = retail + affluent;
            if (otherSum > 0d)
            {
                retail = rest * (retail / otherSum);
                affluent = rest * (affluent / otherSum);
            }
            else
            {
                retail = rest;
                affluent = 0d;
            }

            institution = floor;
        }

        /// <summary>目标家数 = clamp(1 + 人口 / 25000, 1, ≤8)。人口 ≤ 0 ⇒ 1 家。</summary>
        public static int TargetCount(long population)
        {
            if (population <= 0L)
            {
                return kBaseInstitutions;
            }

            long extra = population / kPopulationPerInstitution;
            long count = kBaseInstitutions + extra;
            if (count < kBaseInstitutions)
            {
                count = kBaseInstitutions;
            }

            if (count > kMaxInstitutions)
            {
                count = kMaxInstitutions;
            }

            return (int)count;
        }

        /// <summary>是否应当退出（现金与持仓**同时**低于阈值 ⇒ 破产 / 规模过小）。</summary>
        public static bool ShouldExit(double cash, double holdingsValue)
        {
            double c = double.IsNaN(cash) || double.IsInfinity(cash) ? 0d : Math.Max(0d, cash);
            double h = double.IsNaN(holdingsValue) || double.IsInfinity(holdingsValue) ? 0d : Math.Max(0d, holdingsValue);
            return c < kMinCashForExit && h < kMinHoldingsForExit;
        }

        // ===== 名字 / 偏好（全部确定性：同一个 serial 永远得到同一个名字）=====

        private static readonly string[] kNameStems =
        {
            "鼎盛", "华信", "恒昌", "中泰", "瑞和", "嘉源", "博远", "扬子",
            "东方", "南方", "长风", "金石"
        };

        private static readonly string[] kNameIndustries =
        {
            "资本", "证券", "基金", "投资", "信托", "资产管理", "产投", "金控"
        };

        /// <summary>城市名（去掉首尾空白；空则用"本城"）——机构名必须是中文，不许"Inst1"。</summary>
        public static string CityPrefix(string cityName)
        {
            if (string.IsNullOrEmpty(cityName))
            {
                return "本城";
            }

            string trimmed = cityName.Trim();
            if (trimmed.Length == 0)
            {
                return "本城";
            }

            // 城市名太长会把名字撑爆：只保留前 6 个字（中文城市名一般 2-4 字）。
            return trimmed.Length <= 6 ? trimmed : trimmed.Substring(0, 6);
        }

        /// <summary>
        /// 中文名 = 城市名 + 字号 + 行业，例："新城鼎盛资本"。
        /// 序号 0..11 的字号互不相同 ⇒ 上限 8 家之内保证不重名。
        /// </summary>
        public static string NameFor(string cityName, int serial)
        {
            int index = serial < 0 ? 0 : serial;
            string stem = kNameStems[index % kNameStems.Length];
            string industry = kNameIndustries[(index / kNameStems.Length) % kNameIndustries.Length];
            return CityPrefix(cityName) + stem + industry;
        }

        /// <summary>
        /// 风险偏好 0.2..0.9（确定性伪随机，同一个序号永远一样）。
        /// 越高的机构越敢在上涨中加仓、越晚减仓。
        /// </summary>
        public static double RiskAppetiteFor(int serial)
        {
            double unit = CitizenCashRules.StableUnit(serial + 1, 0x1A5);
            return 0.2d + 0.7d * unit;
        }

        /// <summary>
        /// 板块偏好（确定性）。⚠️ 城市里**没有成长板标的**时永远不会分配"只买成长板"，
        /// 否则会出现"某家机构永远买不到东西"的假死状态。
        /// </summary>
        public static int PreferredBoardFor(int serial, bool hasGrowthBoard)
        {
            int slot = serial < 0 ? 0 : serial % 3;
            if (slot == 1)
            {
                return (int)InstitutionBoardPreference.MainBoard;
            }

            if (slot == 2 && hasGrowthBoard)
            {
                return (int)InstitutionBoardPreference.GrowthBoard;
            }

            return (int)InstitutionBoardPreference.Any;
        }

        /// <summary>板块偏好的快照代码（复用既有的 main / riskWarning / growth 文案体系）。</summary>
        public static string BoardCode(int preference)
        {
            switch ((InstitutionBoardPreference)preference)
            {
                case InstitutionBoardPreference.MainBoard:
                    return "mainOnly";
                case InstitutionBoardPreference.GrowthBoard:
                    return "growthOnly";
                default:
                    return "any";
            }
        }

        /// <summary>
        /// **板块准入**：偏好允许 + 机构作为投资者本身合格（<see cref="BoardAccessRules.CitizenCanBuy"/>）。
        ///
        /// 两道门缺一不可：偏好是"这家机构想不想买这类板"，适当性是"能不能买"。
        /// </summary>
        public static bool CanBuyBoard(int preference, Board board)
        {
            if (!BoardAccessRules.CitizenCanBuy(board, CitizenTier.Institution))
            {
                return false;
            }

            switch ((InstitutionBoardPreference)preference)
            {
                case InstitutionBoardPreference.MainBoard:
                    return !BoardAccessRules.IsGrowthBoard(board);
                case InstitutionBoardPreference.GrowthBoard:
                    return BoardAccessRules.IsGrowthBoard(board);
                default:
                    return true;
            }
        }

        /// <summary>买入的最低股数（主板/ST = 100，成长板 = 200）——整手规则的唯一来源。</summary>
        public static int LotSharesFor(Board board)
        {
            return BoardAccessRules.MinBuyShares(board);
        }

        /// <summary>
        /// 把"想买的股数"向下取整到**整手**（不足一手 ⇒ 0）。
        ///
        /// 只约束买入：真实 A 股允许零股卖出，锁死卖出通道是产品事故（见
        /// <see cref="BoardAccessRules.LotRuleApplies"/>）。
        /// </summary>
        public static double LotFloor(double desiredShares, Board board)
        {
            if (double.IsNaN(desiredShares) || double.IsInfinity(desiredShares) || desiredShares <= 0d)
            {
                return 0d;
            }

            int lot = BoardAccessRules.LotShares;
            int minShares = LotSharesFor(board);
            double lots = Math.Floor(desiredShares / lot + 1e-9d);
            double shares = lots * lot;
            if (shares + 1e-9d < minShares)
            {
                return 0d;
            }

            return shares;
        }

        /// <summary>
        /// 情绪对本拍买入力度的调制：`1 + 0.6×herd − 0.5×panic`，夹到 0.2..1.8。
        ///
        /// 与市民侧的 `CitizenWeight` 同源（读同样的 herd / panic），但**不共用字段**：
        /// 这里只作用于机构的"本拍买入速度"，不改市民目标权重（避免与情绪线撞车）。
        /// </summary>
        public static double AppetiteFactor(double herd, double panic)
        {
            double h = double.IsNaN(herd) || double.IsInfinity(herd) ? 0d : herd;
            double p = double.IsNaN(panic) || double.IsInfinity(panic) ? 0d : panic;
            double factor = 1d + 0.6d * h - 0.5d * p;
            if (factor < 0.2d)
            {
                return 0.2d;
            }

            if (factor > 1.8d)
            {
                return 1.8d;
            }

            return factor;
        }

        /// <summary>
        /// 逐家 5% 判定（**复用** <see cref="BlockHolderLockRules"/> 的纯函数，不改它的实现）：
        /// 该机构持有股数 ÷ 总股本 &gt; 5% ⇒ 10 个游戏日内不得减持。
        /// </summary>
        public static bool IsBlockHolderInstitution(double shares, double totalShares)
        {
            return BlockHolderLockRules.IsBlockHolder(BlockHolderLockRules.SharePercent(shares, totalShares));
        }

        /// <summary>逐家锁定期状态推进（唯一写入口径，与桶级同一条状态机）。</summary>
        public static void AdvanceInstitutionLock(
            InstitutionHoldingData holding,
            double totalShares,
            int dayIndex)
        {
            if (holding == null)
            {
                return;
            }

            double percent = BlockHolderLockRules.SharePercent(holding.Shares, totalShares);
            bool armed;
            int lockUntil;
            BlockHolderLockRules.Advance(
                holding.BlockHolderArmed,
                holding.BlockHolderLockUntilDay,
                percent,
                dayIndex,
                out armed,
                out lockUntil);
            holding.BlockHolderArmed = armed;
            holding.BlockHolderLockUntilDay = lockUntil;
        }
    }
}
