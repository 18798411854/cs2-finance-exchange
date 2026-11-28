using System;
using System.Collections.Generic;
using System.Globalization;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 一只标的的**可买量**快照（契约：总股本硬约束，0.5.5 缺陷修复）。
    ///
    /// 为什么需要它（事故）：总股本 `MarketAsset.Shares` 过去**只是一个显示数字** ——
    /// 下单、撮合、市民分配三处都没有拿它做上限校验，于是玩家持仓可以无限超过总股本，
    /// 自由流通股本/限售股算得再准也没有任何约束力（限售股形同虚设）。
    /// </summary>
    public sealed class ShareSupplyView
    {
        /// <summary>该标的是否受总股本约束（股票 + 股本已知）。期货 / 退市空壳 / 旧档未反推股本时为 false。</summary>
        public bool Applies;

        /// <summary>总股本（股）。</summary>
        public double TotalShares;

        /// <summary>限售股（股，永远是总股本的一部分，不是额外增发）。</summary>
        public double RestrictedShares;

        /// <summary>市民/机构持仓（股，聚合值）。</summary>
        public double CitizenHeldShares;

        /// <summary>玩家**多头**持仓（股）。空头是卖出方向、不占股本，因此不计入。</summary>
        public double PlayerHeldShares;

        /// <summary>可买量（股，double 原值，已 clamp ≥ 0）。</summary>
        public double AvailableShares;

        /// <summary>可买量（股，**向下取整**的整数口径）—— 下单闸门与界面显示都用它，保证"显示多少就能买多少"。</summary>
        public int AvailableWholeShares;
    }

    /// <summary>
    /// **总股本硬约束规则**（唯一事实来源）。
    ///
    /// 口径（玩家裁定，不许各算各的）：
    /// <code>
    /// 已占用 = 限售股(RestrictedShares) + 市民/机构持仓(CitizenHeldShares) + 玩家多头持仓(Σ Position.Quantity)
    /// 可买量 = max(0, 总股本(Shares) − 已占用)
    /// </code>
    ///
    /// ⚠️ **玩家与市民共享同一个可买池**：总股本只有那么多，谁买了就占掉谁的可买量。
    /// 因此本规则被三处共同调用（同一份算式，不许复制粘贴出第二份）：
    /// * 下单入口 `ExchangeStore.PlaceOrder` / `PlaceAuctionOrder`（买单硬拦）；
    /// * 撮合层 `TradingEngine.PlaceMarketOrderAtPrice`（二次校验，防并发/防绕过 ——
    ///   集合竞价成交、封单成交、任何内部通道最终都要经过它）；
    /// * 市民分配 `MarketEngine.DistributeCitizenHoldings`（目标持仓收敛到可买池）。
    ///
    /// ⚠️ **不受限**的四类（刻意放行）：
    /// * 卖单 / 平仓 —— 减持仓永远允许（否则玩家会被锁死在已经买到的股票里）；
    /// * 期货 —— 期货不是股本，没有"总股本"概念；
    /// * 退市空壳（`Shares = 0`）—— 由退市闸门负责拒单，这里不重复拦；
    /// * 旧存档尚未由 `MarketEngine.EnsureShares` 反推股本（`Shares = 0`）—— 股本未知时不可拦，
    ///   否则旧档读入后整场都无法交易（那是比超股本更严重的回归）。
    /// </summary>
    public static class ShareSupplyRules
    {
        /// <summary>
        /// 浮点容差（股）。股本与持仓都是 double 累加量（市民持仓 = 市值 ÷ 价格），
        /// 在整数边界上会带 ~1e-9 的误差；没有容差时"恰好买满 100 万股"会被误判成超出。
        /// </summary>
        public const double kShareTolerance = 0.000001d;

        /// <summary>
        /// 该标的是否受总股本约束。
        /// 只对**在市股票**且**股本已知**成立：期货不是股本；退市空壳由退市闸门拦。
        /// </summary>
        public static bool AppliesTo(MarketAsset asset)
        {
            if (asset == null)
            {
                return false;
            }

            if (asset.Kind != AssetKind.Stock)
            {
                // 期货不受此限（不是股本，没有总股本概念）。
                return false;
            }

            // Shares <= 0 ⇒ 要么是并购退市空壳、要么是旧存档还没反推股本 ⇒ 股本未知，不可拦。
            return asset.Shares > 0d;
        }

        /// <summary>
        /// 玩家在**该标的**上的多头持仓合计（股）。
        ///
        /// 只统计 `PositionSide.Long`：多头才是"真的占用了股本"。空头是卖出方向
        /// （`OrderSide.Short` ⇒ 以买一价卖出建仓），不占用股本池，也不该因为玩家做了空
        /// 就把他后续的买入额度吃掉（那会让"卖单不受限"这条铁律自相矛盾）。
        /// </summary>
        public static double PlayerHeldShares(IEnumerable<Position> positions, string assetId)
        {
            if (positions == null || string.IsNullOrEmpty(assetId))
            {
                return 0d;
            }

            double total = 0d;
            foreach (Position position in positions)
            {
                if (position == null || position.Side != PositionSide.Long)
                {
                    continue;
                }

                if (!string.Equals(position.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (position.Quantity > 0)
                {
                    total += position.Quantity;
                }
            }

            return total;
        }

        /// <summary>按"玩家多头持仓"直接算可买量（下单入口 / 撮合层用）。</summary>
        public static ShareSupplyView Compute(MarketAsset asset, double playerHeldShares)
        {
            ShareSupplyView view = new ShareSupplyView();
            view.TotalShares = asset == null || asset.Shares > 0d ? (asset == null ? 0d : asset.Shares) : 0d;
            view.RestrictedShares = asset != null && asset.RestrictedShares > 0d ? asset.RestrictedShares : 0d;
            view.CitizenHeldShares = asset != null && asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
            view.PlayerHeldShares = playerHeldShares > 0d ? playerHeldShares : 0d;
            view.Applies = AppliesTo(asset);

            double available = view.TotalShares - view.RestrictedShares - view.CitizenHeldShares - view.PlayerHeldShares;
            if (!IsFinite(available) || available < 0d)
            {
                available = 0d;
            }

            view.AvailableShares = available;
            view.AvailableWholeShares = WholeShares(available);
            return view;
        }

        /// <summary>按持仓列表算可买量（快照 / 界面用）。</summary>
        public static ShareSupplyView ComputeFor(MarketAsset asset, IEnumerable<Position> positions)
        {
            return Compute(asset, PlayerHeldShares(positions, asset == null ? null : asset.Id));
        }

        /// <summary>
        /// 市民/机构**目标持仓**的上限（股）= max(0, 总股本 − 限售股 − 玩家多头持仓)。
        ///
        /// 为什么这里不减市民自己：市民的目标持仓正在被本方法重算，若再减一次现有持仓
        /// 会算出"负的可买量"并把全体市民的持仓压成 0。玩家那部分必须减 ——
        /// 池子是共享的，市民不能把玩家已经占掉的份额再分配一遍。
        /// </summary>
        public static double MaxCitizenShares(MarketAsset asset, double playerHeldShares)
        {
            if (asset == null)
            {
                return 0d;
            }

            double total = asset.Shares > 0d ? asset.Shares : 0d;
            double restricted = asset.RestrictedShares > 0d ? asset.RestrictedShares : 0d;
            double player = playerHeldShares > 0d ? playerHeldShares : 0d;
            double max = total - restricted - player;
            if (!IsFinite(max) || max < 0d)
            {
                return 0d;
            }

            return max;
        }

        /// <summary>买单方向判定：本模组 `OrderSide.Long` = 买入，`OrderSide.Short` = 卖出（建空）。</summary>
        public static bool IsBuySide(OrderSide side)
        {
            return side == OrderSide.Long;
        }

        /// <summary>
        /// 买单闸门：`quantity &gt; 可买量` 时返回 true 并给出拒单文案。
        ///
        /// 放行条件（返回 false）：不受股本约束 / 数量非正 / 数量 ≤ 可买量。
        /// </summary>
        public static bool TryRejectBuy(
            MarketAsset asset,
            double playerHeldShares,
            int quantity,
            out int availableShares,
            out string error)
        {
            availableShares = 0;
            error = string.Empty;

            if (quantity <= 0 || !AppliesTo(asset))
            {
                return false;
            }

            ShareSupplyView view = Compute(asset, playerHeldShares);
            availableShares = view.AvailableWholeShares;
            if (quantity <= availableShares)
            {
                return false;
            }

            error = BuildExceededMessage(view);
            return true;
        }

        /// <summary>
        /// 拒单文案（契约原文）：**「超出可买数量（可买 X 股，已持有 Y 股，总股本 Z 股）」**。
        /// X = 可买量 / Y = 玩家已持有（多头） / Z = 总股本。
        /// </summary>
        public static string BuildExceededMessage(ShareSupplyView view)
        {
            if (view == null)
            {
                return "超出可买数量（可买 0 股，已持有 0 股，总股本 0 股）";
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "超出可买数量（可买 {0} 股，已持有 {1} 股，总股本 {2} 股）",
                view.AvailableWholeShares,
                (long)Math.Floor(view.PlayerHeldShares + kShareTolerance),
                (long)Math.Floor(view.TotalShares + kShareTolerance));
        }

        /// <summary>可买量向下取整（带容差）；并把超出 int 范围的极端值夹住，避免溢出成负数。</summary>
        public static int WholeShares(double available)
        {
            if (!IsFinite(available) || available <= 0d)
            {
                return 0;
            }

            double floored = Math.Floor(available + kShareTolerance);
            if (floored >= 2147483647d)
            {
                return 2147483647;
            }

            return (int)floored;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
