using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **下单单位（手）+ 板块准入门槛**（真实 A 股 → 游戏映射）的**唯一事实来源**。
    ///
    /// 真实规则（上交所 / 深交所 / 北交所现行）：
    /// <list type="bullet">
    /// <item><description><b>1 手 = 100 股</b>。A 股买入委托必须是 100 股的整数倍；
    /// 卖出（平仓 / 减仓）**允许零股**（持仓 350 股可以卖 150 股），
    /// 所以"整手"只约束**买入**，绝不拿它锁死卖出通道。</description></item>
    /// <item><description><b>创业板 / 科创板：最低 2 手（200 股）</b>，主板与 ST 股仍是 1 手（100 股）。
    /// 真实规则里创业板/科创板的**申报数量**就是 100 股起、以 1 股递增 —— 本模组简化为
    /// "1 手 = 100 股、成长板最低 2 手"，即 200 股起、以 100 股递增（与主板同一套整数倍口径）。</description></item>
    /// <item><description><b>投资者适当性</b>：科创板需 50 万元资产 + 2 年交易经验；
    /// 创业板需 10 万元资产 + 2 年经验；北交所需 50 万元资产。</description></item>
    /// </list>
    ///
    /// 游戏映射（对**市民三桶**有效，玩家不受限制 —— 玩家是玩家，不是市民）：
    /// <list type="bullet">
    /// <item><description>散户（<see cref="CitizenTier.Retail"/>）：**只能买主板**（±10%）
    /// 与风险警示板（±5%，ST）⇒ 成长板标的的散户目标权重恒为 0；</description></item>
    /// <item><description>大户（<see cref="CitizenTier.Affluent"/>，人均可投资金 ≥
    /// <see cref="CitizenTiers.kAffluentThreshold"/> = 500 万）：可买成长板；</description></item>
    /// <item><description>机构（<see cref="CitizenTier.Institution"/>）：可买成长板；</description></item>
    /// <item><description>玩家：**豁免**（不设板块门槛，只受手数规则约束）。</description></item>
    /// </list>
    ///
    /// ⚠️ 板块判定**只认 <see cref="Board"/> 枚举**，绝不拿 <c>PriceLimitPercent == 20 / 10</c>
    /// 去反推板块：全市场默认幅度是可被监管改写的（<c>ExchangeStore.SetPriceLimitPercent</c>），
    /// 监管把默认幅度调成 20% 时主板标的也会显示 20%，硬比较就会把主板误判成成长板。
    ///
    /// ⚠️ 本类只放**纯规则**（阈值 + 判定 + 文案），不读写任何引擎状态：
    /// 落地分别在 <c>ExchangeStore.PlaceOrder / PlaceAuctionOrder</c>（下单入口）与
    /// <c>MarketEngine.DistributeCitizenHoldings / DistributeCitizenTierWeights</c>（市民分配）。
    /// </summary>
    public static class BoardAccessRules
    {
        // ===== ① 下单单位：手 =====

        /// <summary>1 手 = 100 股（A 股统一口径）。</summary>
        public const int LotShares = 100;

        /// <summary>主板 / 风险警示板（ST）最低买入手数 = 1 手（100 股）。</summary>
        public const int MainBoardMinLots = 1;

        /// <summary>成长板（科创 / 创业板）最低买入手数 = 2 手（200 股）。</summary>
        public const int GrowthBoardMinLots = 2;

        // ===== ② 板块准入门槛：真实数值 =====

        /// <summary>真实科创板资产门槛 = 50 万元。</summary>
        public const double RealStarMarketAssetThreshold = 500000d;

        /// <summary>真实创业板资产门槛 = 10 万元。</summary>
        public const double RealChiNextAssetThreshold = 100000d;

        /// <summary>真实科创板/创业板共同要求的交易经验 = 2 年。</summary>
        public const int RealExperienceYears = 2;

        /// <summary>
        /// 游戏内生效的**成长板资产门槛**。
        ///
        /// 真实门槛（50 万）与游戏货币的缩放比沿用本模组既有口径 —— 市民「大户」门槛
        /// <see cref="CitizenTiers.kAffluentThreshold"/>（500 万）就是"真实 50 万 × 10"。
        /// 因此这里**直接复用同一个门槛**，不另造第二套数值：
        /// 人均可投资金 &lt; 500 万 ⇒ 该城市没有大户桶 ⇒ 成长板对市民整体关闭（只剩机构可买）。
        /// 这样"资产门槛"是真的在生效，而不是一个写在注释里的数字。
        /// </summary>
        public static double GrowthBoardAssetThreshold
        {
            get { return CitizenTiers.kAffluentThreshold; }
        }

        /// <summary>
        /// 真实"2 年交易经验"在游戏里的映射：本模组没有逐人开户年限，**以桶的属性代替** ——
        /// 机构桶天然视为"有经验的专业投资者"，大户桶代表高净值老手，散户桶按"新手"处理。
        /// 门槛叠加后取**最严的一条**：成长板 = 资产（≥ 500 万 ⇒ 大户/机构）+ 经验（⇒ 非散户）。
        /// </summary>
        public const int ExperienceYearsMapping = RealExperienceYears;

        // ===== 板块代码（快照字符串，界面不解析中文） =====

        /// <summary>板块代码：主板（±10%）。</summary>
        public const string CodeMain = "main";

        /// <summary>板块代码：风险警示板 / ST（±5%）。</summary>
        public const string CodeRiskWarning = "riskWarning";

        /// <summary>板块代码：成长板 / 科创创业板（±20%）。</summary>
        public const string CodeGrowth = "growth";

        /// <summary>板块代码（快照 <c>board</c> 键；界面按它判断，不拿涨跌停百分比反推）。</summary>
        public static string BoardCode(Board board)
        {
            switch (board)
            {
                case Board.RiskWarning:
                    return CodeRiskWarning;
                case Board.GrowthBoard:
                    return CodeGrowth;
                default:
                    return CodeMain;
            }
        }

        /// <summary>是否成长板（科创 / 创业板）。**唯一**的板块判定入口。</summary>
        public static bool IsGrowthBoard(Board board)
        {
            return board == Board.GrowthBoard;
        }

        // ===== ①用于下单入口的校验 =====

        /// <summary>该板块的最低买入手数（主板/ST = 1 手，成长板 = 2 手）。</summary>
        public static int MinBuyLots(Board board)
        {
            return IsGrowthBoard(board) ? GrowthBoardMinLots : MainBoardMinLots;
        }

        /// <summary>该板块的最低买入股数（主板/ST = 100 股，成长板 = 200 股）。</summary>
        public static int MinBuyShares(Board board)
        {
            return MinBuyLots(board) * LotShares;
        }

        /// <summary>是否整手（100 股的整数倍）。<c>&lt;= 0</c> 一律不是整手。</summary>
        public static bool IsWholeLot(int shares)
        {
            return shares > 0 && (shares % LotShares) == 0;
        }

        /// <summary>
        /// 手数规则**是否作用于本笔委托**：只对**股票的买入方向**生效
        /// （<see cref="AssetKind.Stock"/> + <c>OrderSide.Long</c>）。
        ///
        /// 刻意放行：
        /// * **卖出 / 平仓 / 减仓（含开空）** —— 真实 A 股允许零股卖出，锁死卖出通道是产品事故；
        /// * **期货** —— 期货不是股份，按"张/手"的既有口径走，不受 100 股整除约束（断言⑥）。
        /// </summary>
        public static bool LotRuleApplies(MarketAsset asset, OrderSide side)
        {
            if (asset == null || asset.Kind != AssetKind.Stock)
            {
                return false;
            }

            return side == OrderSide.Long;
        }

        /// <summary>
        /// 下单入口的**买单闸门**：返回 true = 拒单（并把中文原因写进 <paramref name="error"/>）。
        ///
        /// 调用点（同一份判定，不许复制粘贴出第二份）：
        /// <c>ExchangeStore.PlaceOrder</c>、<c>ExchangeStore.PlaceAuctionOrder</c>。
        ///
        /// ⚠️ 刻意**不**在撮合层（<c>TradingEngine.PlaceMarketOrderAtPrice</c>）再拦一次：
        /// 集合竞价撮合会按比例**部分成交**（一笔 200 股的买单可能分成 100 + 100 甚至 63 + 137），
        /// 那不是新下单、而是已通过闸门的委托在成交，若在撮合层按整手判就会把合法成交判死。
        /// </summary>
        public static bool TryRejectBuy(MarketAsset asset, OrderSide side, int quantity, out string error)
        {
            error = string.Empty;
            if (!LotRuleApplies(asset, side))
            {
                return false;
            }

            // 数量非正由既有闸门负责（"Quantity must be positive"），这里不抢它的文案。
            if (quantity <= 0)
            {
                return false;
            }

            Board board = asset.Board;
            if (!IsWholeLot(quantity))
            {
                error = BuildWholeLotMessage(quantity);
                return true;
            }

            int minShares = MinBuyShares(board);
            if (quantity < minShares)
            {
                error = BuildMinLotMessage(board, quantity);
                return true;
            }

            return false;
        }

        /// <summary>非整手拒单文案（契约要求**必须**包含"必须是 100 股的整数倍"）。</summary>
        public static string BuildWholeLotMessage(int quantity)
        {
            return "买入数量必须是 100 股的整数倍（1 手 = 100 股，收到 "
                + quantity.ToString() + " 股）";
        }

        /// <summary>低于板块最低手数的拒单文案（例：成长板买 100 股 ⇒ 最低 2 手）。</summary>
        public static string BuildMinLotMessage(Board board, int quantity)
        {
            return BoardRules.Describe(board)
                + "最低买入 " + MinBuyLots(board).ToString()
                + " 手（" + MinBuyShares(board).ToString() + " 股），收到 "
                + quantity.ToString() + " 股";
        }

        // ===== ②用于市民分配的准入判定 =====

        /// <summary>散户能否**买入**该板块：只能买主板 / 风险警示板（ST），不能买成长板。</summary>
        public static bool RetailCanBuy(Board board)
        {
            return !IsGrowthBoard(board);
        }

        /// <summary>某个市民桶能否**买入**该板块（玩家不经过这里：玩家豁免）。</summary>
        public static bool CitizenCanBuy(Board board, CitizenTier tier)
        {
            if (!IsGrowthBoard(board))
            {
                return true;
            }

            switch (tier)
            {
                case CitizenTier.Affluent:
                case CitizenTier.Institution:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 该标的**是否存在合格的市民买家**（成长板只有大户/机构有资格；主板/ST 三桶都行）。
        ///
        /// 用途：城市里**一个合格买家都没有**时（例如人均可投资金 &lt; 500 万 ⇒ 全是散户），
        /// 成长板标的的市民目标持仓必须整体归零 —— 不是"散户不买"而是"没人能买"。
        /// </summary>
        public static bool HasEligibleCitizenHolder(Board board, double affluentWeight, double institutionWeight)
        {
            if (!IsGrowthBoard(board))
            {
                return true;
            }

            double eligible = SafeWeight(affluentWeight) + SafeWeight(institutionWeight);
            return eligible > 0d;
        }

        /// <summary>
        /// 三桶**目标权重**的板块过滤：成长板 ⇒ 散户权重强制 0（大户/机构保持原样，由调用方归一）。
        ///
        /// 只改 <paramref name="retail"/>：散户"不能买入"的资金**不会凭空消失**，而是让大户/机构
        /// 在归一化后占满该标的的市民份额（真实市场里也是机构/大户承接成长板）。
        /// </summary>
        public static void FilterTierWeights(
            Board board,
            ref double retail,
            ref double affluent,
            ref double institution)
        {
            if (!IsGrowthBoard(board))
            {
                return;
            }

            retail = 0d;
            affluent = SafeWeight(affluent);
            institution = SafeWeight(institution);
        }

        /// <summary>
        /// 三桶**目标持仓值**的板块过滤：成长板 ⇒ 散户目标值归零，其份额按大户:机构比例转给合格桶。
        ///
        /// 为什么必须"转"而不是"扔"：市民总持仓市值来自附加模组的外部资金流，
        /// 扔掉散户那一份等于让钱凭空消失（总持仓会无故缩水）。转给合格桶则守恒。
        /// 无任何合格桶时三桶一起归零（该标的对市民整体关闭）。
        /// </summary>
        public static void FilterTierTargets(
            Board board,
            ref double targetRetail,
            ref double targetAffluent,
            ref double targetInstitution)
        {
            if (!IsGrowthBoard(board))
            {
                return;
            }

            double retailPart = SafeValue(targetRetail);
            targetRetail = 0d;
            targetAffluent = SafeValue(targetAffluent);
            targetInstitution = SafeValue(targetInstitution);
            double eligible = targetAffluent + targetInstitution;
            if (retailPart <= 0d)
            {
                return;
            }

            if (eligible <= 0d)
            {
                // 没有合格桶 ⇒ 散户那一份也无处安放（成长板对市民整体关闭）。
                targetAffluent = 0d;
                targetInstitution = 0d;
                return;
            }

            // 按 大户:机构 的现有比例把散户那一份分掉（写成增量形式，不重算既有目标值）。
            targetAffluent += retailPart * (targetAffluent / eligible);
            targetInstitution += retailPart * (targetInstitution / eligible);
        }

        private static double SafeWeight(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d)
            {
                return 0d;
            }

            return value;
        }

        private static double SafeValue(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d)
            {
                return 0d;
            }

            return value;
        }
    }
}
