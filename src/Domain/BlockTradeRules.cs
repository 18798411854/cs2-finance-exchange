using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **大宗折价接单**（玩法 C，口径定稿 2026-11-06）—— 纯计算，不碰任何引擎状态。
    ///
    /// 为什么必须有它：机构减持现在只在日结里默默发生，玩家看到的是"某天量特别大、价格被砸"。
    /// 现实里这一段恰恰有大额折价转让，玩家应该能主动接 —— 缺的就是"参与感 + 贪"。
    ///
    /// 口径（每条都能被单测钉死）：
    ///
    /// ① **筹码只能来自机构真实减持**（<see cref="CanOpen"/> 要求 offeredShares 不超过该机构当期减持量）。
    ///    凭空生股会直接打穿股份守恒，这个模组的整个经济模型就废了。
    /// ② **折价 8% ~ 12%**，按标的近 20 日**换手率**分档（<see cref="DiscountFor"/>）：
    ///    换手越低越难卖，折价越大 —— 这是现实里大宗折价的成因，不是随机数。
    /// ③ **成交后锁 5 个游戏日**（<see cref="LockDays"/>），与 5% 持股锁定同一族规则；
    ///    接线时**复用 blockHolderLockDays 的字段语义，不新建第二套锁定实现**。
    ///
    /// 守恒：股票 机构桶 → 玩家桶；现金 玩家桶 → 机构桶，**同日双向入账**
    /// （沿用分红那次"两台输入完全相同的 MarketEngine 互验"的做法验证）。
    /// </summary>
    public static class BlockTradeRules
    {
        /// <summary>折价下限（8%）：流动性最好的标的也只有这个折扣。</summary>
        public const double kMinDiscountPercent = 8.0d;

        /// <summary>折价上限（12%）：再高就等于送钱，玩家会无脑刷。</summary>
        public const double kMaxDiscountPercent = 12.0d;

        /// <summary>换手率分档（20 日累计换手，百分数）：低于它算"冷门"，取上限折价。</summary>
        public const double kThinTurnoverPercent = 1.5d;

        /// <summary>高于它算"热门"，取下限折价。</summary>
        public const double kLiquidTurnoverPercent = 6.0d;

        /// <summary>成交后锁定期（游戏日）：与机构侧 5% 锁定同族，故意取 5 而不是 10（大宗接的是流动性折扣，不是恶意减持）。</summary>
        public const int LockDays = 5;

        /// <summary>界面最多展示多少条大宗单（cap 理由：一次日结最多 8 家机构，每家最多 4 个标的，32 足够且面板放得下）。</summary>
        public const int kMaxRows = 32;

        /// <summary>单次大宗最少 1000 股：低于这个量就走普通盘口，没必要占用大宗通道。</summary>
        public const long kMinOfferShares = 1000L;

        /// <summary>折价按换手率线性插值（冷门→12%，热门→8%，中间线性）。换手率非正按冷门处理。</summary>
        public static double DiscountFor(double turnoverPercent20d)
        {
            if (!(turnoverPercent20d > 0d))
            {
                return kMaxDiscountPercent;
            }

            if (turnoverPercent20d <= kThinTurnoverPercent)
            {
                return kMaxDiscountPercent;
            }

            if (turnoverPercent20d >= kLiquidTurnoverPercent)
            {
                return kMinDiscountPercent;
            }

            double span = kLiquidTurnoverPercent - kThinTurnoverPercent;
            double ratio = (turnoverPercent20d - kThinTurnoverPercent) / span;

            return kMaxDiscountPercent - (kMaxDiscountPercent - kMinDiscountPercent) * ratio;
        }

        /// <summary>折价单价：向下取整到 0.01，绝不高于市价、绝不为负。</summary>
        public static double DiscountPrice(double referencePrice, double discountPercent)
        {
            if (referencePrice <= 0d)
            {
                return 0d;
            }

            double pct = discountPercent;

            if (pct < kMinDiscountPercent)
            {
                pct = kMinDiscountPercent;
            }

            if (pct > kMaxDiscountPercent)
            {
                pct = kMaxDiscountPercent;
            }

            double price = referencePrice * (1d - pct / 100d);

            if (price < 0.01d)
            {
                price = 0.01d;
            }

            return Math.Round(price, 2);
        }

        /// <summary>能不能开这一单：数量与来源都必须合法，reason 可直接显示给玩家。</summary>
        public static bool CanOpen(long offeredShares, long institutionReducedShares, double referencePrice, out string reason)
        {
            reason = string.Empty;

            if (offeredShares < kMinOfferShares)
            {
                reason = "减持量不足 " + kMinOfferShares + " 股，走普通盘口";
                return false;
            }

            if (institutionReducedShares < offeredShares)
            {
                reason = "机构实际减持不足（守恒约束）";
                return false;
            }

            if (referencePrice <= 0d)
            {
                reason = "参考价无效";
                return false;
            }

            return true;
        }

        /// <summary>
        /// 配额分配：多人意向总量超过供给时按意向比例分配，**每人至少给到 1 手的下限以内**（向下取整，
        /// 不四舍五入 —— 宁可少给也不凭空多给股）。返回实际分配股数。
        /// </summary>
        public static long Allocate(long requestedShares, long totalRequests, long offeredShares)
        {
            if (requestedShares <= 0L || offeredShares <= 0L)
            {
                return 0L;
            }

            if (totalRequests <= 0L)
            {
                totalRequests = requestedShares;
            }

            if (totalRequests <= offeredShares)
            {
                return requestedShares;
            }

            long share = (long)Math.Floor((double)offeredShares * (double)requestedShares / (double)totalRequests);

            return share < 0L ? 0L : share;
        }

        // ===== 口径 A（2026-11-06 用户拍板）：大宗单由「机构超配」驱动 =====
        //
        // 为什么不看「当日减持量」：机构是逐 tick 交易的，没有这个现成记录；
        // 自己存"日初持仓快照"再比对等于造第二套状态（刚清理完重复，不再造）。
        // 改成集中度上限驱动：单家机构在某标的上的持仓不得超过总股本的
        // <see cref="kConcentrationCapPercent"/>，超出的部分按 <see cref="kExcessOfferRatio"/>
        // 挂大宗 —— 这是现实里真实存在的减持动机（持仓集中度限制），且**不需要任何新状态**：
        // 每期现算，超配股数从该机构持仓里真实扣掉，守恒天然成立。

        /// <summary>单家机构对单一标的的持仓上限（占总股本 8%）。</summary>
        public const double kConcentrationCapPercent = 8.0d;

        /// <summary>超配部分里拿出来挂大宗的比例（30%）：其余仍走普通盘口，避免大宗挤走流动性。</summary>
        public const double kExcessOfferRatio = 0.30d;

        /// <summary>
        /// 超配股数 = 该机构持仓 − 总股本 × 上限。未超配返回 0（绝不返回负数）。
        /// </summary>
        public static double ExcessShares(double holdingShares, double totalShares)
        {
            if (holdingShares <= 0d || totalShares <= 0d)
            {
                return 0d;
            }

            double cap = totalShares * kConcentrationCapPercent / 100d;
            double excess = holdingShares - cap;

            return excess > 0d ? excess : 0d;
        }

        /// <summary>应挂大宗的股数 = 超配股数 × 30%，向下取整；不足最小单量返回 0。</summary>
        public static long OfferSharesFor(double holdingShares, double totalShares)
        {
            double excess = ExcessShares(holdingShares, totalShares);
            if (excess <= 0d)
            {
                return 0L;
            }

            long offer = (long)Math.Floor(excess * kExcessOfferRatio);

            return offer >= kMinOfferShares ? offer : 0L;
        }

        /// <summary>锁定到期日。</summary>
        public static int LockedUntilDay(int tradeDay)
        {
            return tradeDay + LockDays;
        }
    }

    /// <summary>单笔大宗交易（引擎侧持有；只增字段即向后兼容）。</summary>
    public class BlockTradeRow
    {
        public string AssetId = string.Empty;
        public string Symbol = string.Empty;
        public int OpenDay;
        public long OfferedShares;
        public long FilledShares;
        public double DiscountPercent;
        public double DealPrice;

        /// <summary>锁定到期日（快照镜像；规则层方法 LockedUntilDay 是算它的唯一来源）。</summary>
        public int LockUntilDay = -1;
        /// <summary>
        /// 锁定到期日。**取值来源是 InstitutionEntityRules 持仓上的 BlockHolderLockUntilDay**，
        /// 本字段只是当日快照的镜像（面板要显示），不是第二套状态。
        /// </summary>
        public string CounterpartyInstitution = string.Empty;
    }

    /// <summary>大宗状态集合。</summary>
    public class BlockTradeStateData
    {
        public List<BlockTradeRow> Rows = new List<BlockTradeRow>();

        public void EnsureInitialized()
        {
            if (Rows == null)
            {
                Rows = new List<BlockTradeRow>();
            }
        }

        public BlockTradeRow EnsureAsset(string assetId, string symbol)
        {
            EnsureInitialized();

            for (int i = 0; i < Rows.Count; i++)
            {
                if (string.Equals(Rows[i].AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return Rows[i];
                }
            }

            BlockTradeRow created = new BlockTradeRow();
            created.AssetId = assetId ?? string.Empty;
            created.Symbol = symbol ?? string.Empty;
            Rows.Add(created);

            return created;
        }
    }
}
