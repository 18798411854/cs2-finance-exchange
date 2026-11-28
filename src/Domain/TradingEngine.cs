using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    public sealed class TradingEngine
    {
        /// <summary>Contract 30 v1.0: bound the in-memory fill log. The save file already exports only
        /// the last 80 fills, so this cap only limits RAM in long sessions.</summary>
        private const int kMaxFills = 500;

        /// <summary>
        /// 维持保证金比例：按**已占用保证金**的 35% 计（<see cref="RecalculateAccount"/> 与
        /// <see cref="ExchangeStore"/> 的爆仓风险面板共用本常量，保证「判定」与「显示」同源）。
        ///
        /// ⚠️ 事故复盘（0.5.3「爆仓判读错误 / 不该爆却爆」）：旧实现把 35% 乘在**开仓名义**上
        /// （`|Entry × Qty × Mult| × 0.35`），与杠杆、与合约保证金率完全无关。满仓时
        /// 权益 ≈ 保证金 = 名义 / 杠杆，因此只要 `保证金率 / 杠杆 &lt; 0.35`（股票保证金率 1
        /// ⇒ 杠杆 &gt; 2.86x；期货保证金率 0.17~0.22 ⇒ **任意杠杆的满仓**）开仓当刻就
        /// `Equity &lt; maintenance`，下一个行情 tick（休市/熔断冻结期也照爆，因为强平是系统处置）
        /// 整户被强平，且浮亏为 0。
        ///
        /// 现在基数是保证金：达线条件 = **亏掉 65% 已占用保证金**（`Equity &lt; 0.35 × MarginUsed`），
        /// 与杠杆同比例缩放 ⇒ 1x/2x/3x/10x 满仓分别要 −65% / −32.5% / −21.7% / −6.5% 才达线。
        /// </summary>
        public const double kMaintenanceMarginRatio = 0.35d;

        private readonly List<Position> m_Positions;
        private readonly List<Fill> m_Fills;
        private readonly ExchangeAccount m_Account;
        private int m_NextPositionId;

        /// <summary>
        /// 本账户之外、但同样占用总股本可买池的股数（当前唯一使用者：城市托底基金的真实持仓）。
        ///
        /// 为什么需要它：<see cref="ShareSupplyRules.TryRejectBuy"/> 的第二个参数是"已占用股数"，
        /// 本引擎只能看到自己的 <see cref="m_Positions"/>；托底基金不在这份持仓里，
        /// 若不额外扣减，玩家就能把基金已经买走的股份再买一遍（总股本被超卖）。
        /// 默认 null ⇒ 既有测试 / 独立使用 TradingEngine 的路径逐位不变。
        /// </summary>
        public Func<string, double> ExternalHeldSharesProvider;

        /// <summary>
        /// 欠息真实现金结清时的一次性上报（金额 &gt; 0 才触发）。
        ///
        /// 背景（A009 审查 H1）：融资利息在日结 <c>ExchangeStore.SettleFinanceInterest</c> 里，
        /// 玩家现金不足时只把利息挂进 <see cref="Position.AccruedInterest"/>（玩家的钱并未被扣走）；
        /// 旧实现却把**全额**利息 Queue 给市民资金池 —— 挂账部分从未从玩家身上收到过，
        /// 市民却已入账，等于凭空印钱（且计入 income 通道后守恒探针完全测不出）。
        /// 修复口径：日结只对市民入账「实际扣现」部分；挂账部分延迟到平仓结清
        /// （releasedInterest 真正从钱包扣走）时经本回调入账。
        /// 默认 null ⇒ 域测试 / 独立使用 TradingEngine 的路径行为不变。
        /// </summary>
        public Action<double> AccruedInterestSettled;

        /// <summary>两融口径的股票上限（仅用于超限仓标记；真正的夹取在 ExchangeStore.LeverageCapFor）。</summary>
        private const double kStockLeverageCapForTag = LeverageMarginRules.kStockLeverageCap;
        private int m_NextFillId;

        /// <summary>
        /// 累计征收的**监管税收**（印花税等）。与玩家手续费 <see cref="ExchangeAccount.TotalFees"/>
        /// 严格分开：手续费是交易所的收入，监管税收是资金回笼，子项目要分别统计。
        /// </summary>
        private double m_RegulatorCollected;

        /// <summary>Contract 30 v1.0: keep the in-memory fill log bounded (the save file already caps at 80).</summary>
        private void TrimFills()
        {
            int overflow = m_Fills.Count - kMaxFills;
            if (overflow > 0)
            {
                m_Fills.RemoveRange(0, overflow);
            }
        }

        public TradingEngine(double startingCapital)
        {
            m_Positions = new List<Position>();
            m_Fills = new List<Fill>();
            m_Account = new ExchangeAccount();
            m_Account.StartingCapital = startingCapital;
            m_Account.Cash = startingCapital;
            m_Account.Equity = startingCapital;
            m_Account.AvailableMargin = startingCapital;
            m_NextPositionId = 1;
            m_NextFillId = 1;
            m_RegulatorCollected = 0d;
            RecalculateAccount();
        }

        /// <summary>累计征收的监管税收（印花税等）。</summary>
        public double RegulatorCollectedTotal
        {
            get { return m_RegulatorCollected; }
        }

        /// <summary>
        /// 按成交名义金额计算印花税。买卖双向都收（开仓与平仓各一次），
        /// 与玩家手续费**独立叠加**：手续费进 TotalFees，印花税进 RegulatorCollectedTotal。
        /// ratePercent &lt;= 0 表示不收取。
        /// </summary>
        public static double ComputeRegulatorTax(double notional, double ratePercent)
        {
            if (ratePercent <= 0d)
            {
                return 0d;
            }

            double tax = Math.Abs(notional) * ratePercent / 100d;
            return tax > 0d ? tax : 0d;
        }

        public ExchangeAccount Account
        {
            get { return m_Account; }
        }

        public IList<Position> Positions
        {
            get { return m_Positions.AsReadOnly(); }
        }

        public IList<Fill> Fills
        {
            get { return m_Fills.AsReadOnly(); }
        }

        public bool PlaceMarketOrder(
            OrderRequest request,
            MarketAsset asset,
            double maxLeverage,
            int tickIndex,
            int dayIndex,
            out double walletDelta,
            out string error)
        {
            return PlaceMarketOrder(
                request,
                asset,
                maxLeverage,
                tickIndex,
                dayIndex,
                TradeFeeOptions.None,
                out walletDelta,
                out error);
        }

        public bool PlaceMarketOrder(
            OrderRequest request,
            MarketAsset asset,
            double maxLeverage,
            int tickIndex,
            int dayIndex,
            TradeFeeOptions fees,
            out double walletDelta,
            out string error)
        {
            return PlaceMarketOrder(
                request,
                asset,
                maxLeverage,
                tickIndex,
                dayIndex,
                fees,
                0d,
                out walletDelta,
                out error);
        }

        /// <summary>
        /// 下单（开仓）。<paramref name="stampDutyPercent"/> 为监管印花税率（%），
        /// 按本次成交名义金额双向收取，与玩家手续费独立叠加并计入
        /// <see cref="RegulatorCollectedTotal"/>；它同样计入 <paramref name="walletDelta"/>，
        /// 因此是**真·资金回笼**（把货币从玩家手中移除），而不是只记账。
        /// </summary>
        public bool PlaceMarketOrder(
            OrderRequest request,
            MarketAsset asset,
            double maxLeverage,
            int tickIndex,
            int dayIndex,
            TradeFeeOptions fees,
            double stampDutyPercent,
            out double walletDelta,
            out string error)
        {
            // 市价单：成交价取盘口的卖一 / 买一（含点差），与原行为逐位一致。
            return PlaceMarketOrderAtPrice(
                request,
                asset,
                maxLeverage,
                tickIndex,
                dayIndex,
                fees,
                stampDutyPercent,
                0d,
                out walletDelta,
                out error);
        }

        /// <summary>
        /// 以**指定成交价**开仓（集合竞价开盘撮合专用，`AUCTION-OVERNIGHT-DESIGN.md`）。
        ///
        /// 为什么要单独一条通道，而不是"先把 asset.Price 改成开盘价再调市价单"：
        /// 市价单的成交价 = 盘口的卖一 / 买一（= 现价 × (1 ± 点差/2)），因此那样做出来的
        /// 成交价**不是**开盘价（会带半个点差），断言⑤「未撤订单按开盘价一次性成交」就不成立。
        ///
        /// <paramref name="executionPriceOverride"/> &lt;= 0 ⇒ 退回市价单口径（本方法内部不读取盘口，
        /// 由 <see cref="PlaceMarketOrder"/> 那条链路显式传 0）。
        /// 其余校验（停牌 / 杠杆 / 保证金 / 维持保证金 / 成交记录）与市价单**逐条相同**。
        /// </summary>
        public bool PlaceMarketOrderAtPrice(
            OrderRequest request,
            MarketAsset asset,
            double maxLeverage,
            int tickIndex,
            int dayIndex,
            TradeFeeOptions fees,
            double stampDutyPercent,
            double executionPriceOverride,
            out double walletDelta,
            out string error)
        {
            walletDelta = 0d;
            error = string.Empty;

            if (request == null || asset == null)
            {
                error = "Invalid order";
                return false;
            }

            // 停牌期间拒绝一切开仓与平仓，错误文案供界面直接显示。
            if (asset.Suspended)
            {
                error = "Asset is suspended: " + (asset.SuspendReason == null ? string.Empty : asset.SuspendReason);
                return false;
            }

            if (request.Quantity <= 0)
            {
                error = "Quantity must be positive";
                return false;
            }

            if (double.IsNaN(request.Leverage) || double.IsInfinity(request.Leverage)
                || double.IsNaN(maxLeverage) || double.IsInfinity(maxLeverage)
                || request.Leverage < 1d || request.Leverage > maxLeverage + 0.001d)
            {
                error = "Leverage is outside the allowed range";
                return false;
            }

            if (!asset.Unlocked)
            {
                error = "该股票尚未解锁：" + (asset.UnlockDescriptionZh ?? string.Empty);
                return false;
            }

            // ===== 总股本硬约束（撮合层二次校验）=====
            // 为什么入口已经拦过还要再拦一次：`ExchangeStore.PlaceOrder` 只覆盖"玩家直接下单"这一条路，
            // 集合竞价成交（FillPlayerAuctionOrder）、涨跌停封单成交（FillPlayerSealedOrder）
            // 以及将来任何新的内部通道最终都会走到本方法。在这里拦，等于**最后一道闸门**：
            // 成交后已占用 > 总股本 ⇒ 拒绝该笔。
            //
            // 位置刻意选在任何状态被改写之前（此时还没有动保证金 / 持仓 / 成交记录），
            // 因此"拒绝并回滚"天然成立 —— 本方法返回 false 时账户与持仓逐位未变。
            // 卖单 / 平仓 / 期货 / 股本未知（旧档 Shares = 0）一律放行，见 ShareSupplyRules 的注释。
            if (ShareSupplyRules.IsBuySide(request.Side))
            {
                int availableShares;
                string supplyError;
                double externalHeld = ExternalHeldSharesProvider == null
                    ? 0d
                    : ExternalHeldSharesProvider(asset.Id);
                if (double.IsNaN(externalHeld) || double.IsInfinity(externalHeld) || externalHeld < 0d)
                {
                    externalHeld = 0d;
                }

                if (ShareSupplyRules.TryRejectBuy(
                    asset,
                    ShareSupplyRules.PlayerHeldShares(m_Positions, asset.Id) + externalHeld,
                    request.Quantity,
                    out availableShares,
                    out supplyError))
                {
                    error = supplyError;
                    return false;
                }
            }

            double executionPrice = executionPriceOverride > 0.000001d
                ? executionPriceOverride
                : (request.Side == OrderSide.Long ? asset.BestAsk : asset.BestBid);
            if (!(executionPrice > 0d) || double.IsNaN(executionPrice) || double.IsInfinity(executionPrice)
                || !(asset.Multiplier > 0d) || double.IsNaN(asset.Multiplier) || double.IsInfinity(asset.Multiplier)
                || !(asset.MarginRate > 0d) || double.IsNaN(asset.MarginRate) || double.IsInfinity(asset.MarginRate))
            {
                error = "Invalid execution price or contract terms";
                return false;
            }

            double notional = executionPrice * request.Quantity * asset.Multiplier;
            double margin = notional * asset.MarginRate / request.Leverage;
            if (double.IsNaN(notional) || double.IsInfinity(notional)
                || double.IsNaN(margin) || double.IsInfinity(margin))
            {
                error = "Invalid order notional";
                return false;
            }
            // CS1 原版买卖股票不收手续费；这里是新增的可配置交易手续费。
            double fee = fees == null ? 0d : fees.Calculate(notional);
            // 印花税：与手续费独立叠加，单独记账。
            double regulatorTax = ComputeRegulatorTax(notional, stampDutyPercent);

            if (m_Account.AvailableMargin + 0.0001d < margin + fee)
            {
                error = "Insufficient available margin";
                return false;
            }

            // 两融口径的 130% 初始担保闸门**不在这里**：股票杠杆在上游 ExchangeStore.LeverageCapFor
            // 已被夹到 ≤2.8x（担保 1.556），永远满足 130%。把闸门放这里只会让"引擎级单测"
            // （直接调 PlaceMarketOrder、故意用 10x/20x 验证保证金数学）全部失败，而生产路径用不到它。
            // 规则本身仍在 LeverageMarginRules.MeetsInitialCollateral 里，有单测覆盖。

            // 成交后不变量：下单只把 现金→保证金（权益仅被 fee 减少），所以成交后必须仍满足
            //   Equity − fee ≥ 现有维持保证金 + **新仓自身的维持保证金**
            // 否则下一拍就会被强平（0.5.3 的「开仓即爆」）。
            // S1 修好基数之后上一条闸门已经蕴含本式（余量 = margin ≥ 0.35 × margin），
            // 这里把它显式写出来，防止以后再有人把 margin 打折、悄悄放宽成「开仓即达线」。
            double maintenanceOfNewPosition = margin * kMaintenanceMarginRatio;
            if (m_Account.Equity - fee + 0.0001d
                < m_Account.MaintenanceMargin + maintenanceOfNewPosition)
            {
                error = "Insufficient available margin (would breach maintenance)";
                return false;
            }

            Position position = FindMergeTarget(asset.Id, request.Side);
            if (position == null)
            {
                position = new Position();
                position.Id = "P" + m_NextPositionId.ToString();
                m_NextPositionId += 1;
                position.AssetId = asset.Id;
                position.Side = request.Side == OrderSide.Long ? PositionSide.Long : PositionSide.Short;
                position.Quantity = request.Quantity;
                position.EntryPrice = executionPrice;
                position.Multiplier = asset.Multiplier;
                position.Leverage = request.Leverage;
                position.Margin = margin;
                // 两融化（方案 A）：股票仓记融资额与品种标记；期货仓 Borrowed 恒 0（不计息、不进担保比例判定）。
                position.IsStock = asset.Kind == AssetKind.Stock;
                position.Borrowed = position.IsStock
                    ? LeverageMarginRules.Borrowed(notional, request.Leverage)
                    : 0d;
                position.AccruedInterest = 0d;
                position.OverCap = position.IsStock
                    && LeverageMarginRules.IsOverCap(request.Leverage, LeverageMarginRules.kStockLeverageCap);
                position.OpenedTick = tickIndex;
                position.OpenedDay = dayIndex;
                // 契约：**最新开出的仓位排在最前**（Positions[0] = 最新）。
                // 界面持仓表按该顺序渲染，单测也用它定位"刚刚开的这一笔"；
                // 尾部追加会让最早的仓位一直占住 index 0（旧实现的回归根因）。
                m_Positions.Insert(0, position);
            }
            else
            {
                double oldNotional = position.EntryPrice * position.Quantity * position.Multiplier;
                double totalQuantity = position.Quantity + request.Quantity;
                position.EntryPrice = (oldNotional + notional) / Math.Max(0.0001d, totalQuantity * position.Multiplier);
                position.Quantity = (int)totalQuantity;
                position.Margin += margin;
                if (position.IsStock)
                {
                    position.Borrowed += LeverageMarginRules.Borrowed(notional, request.Leverage);
                    position.OverCap = position.OverCap
                        || LeverageMarginRules.IsOverCap(request.Leverage, LeverageMarginRules.kStockLeverageCap);
                }
                position.Leverage = CalculateEffectiveLeverage(position, asset.Price);
            }

            m_Account.Cash -= margin + fee + regulatorTax;
            m_Account.MarginUsed += margin;
            m_Account.TotalFees += fee;
            // 监管税收单独累计，不混进 TotalFees。
            m_RegulatorCollected += regulatorTax;
            // 保证金、手续费与印花税都从玩家货币中扣除（印花税是真实的资金回笼）。
            walletDelta = -(margin + fee + regulatorTax);

            Fill fill = new Fill();
            fill.Id = "F" + m_NextFillId.ToString();
            m_NextFillId += 1;
            fill.AssetId = asset.Id;
            fill.Symbol = asset.Symbol;
            fill.Side = request.Side;
            fill.Action = FillAction.Open;
            fill.Quantity = request.Quantity;
            fill.Price = executionPrice;
            fill.Fee = fee;
            fill.RegulatorTax = regulatorTax;
            fill.RealizedPnl = 0d;
            fill.TickIndex = tickIndex;
            fill.DayIndex = dayIndex;
            fill.Message = request.Side == OrderSide.Long ? "Long opened" : "Short opened";
            m_Fills.Add(fill);
            TrimFills();

            MarkToMarket(asset);
            RecalculateAccount();
            return true;
        }

        public bool ClosePosition(
            string positionId,
            int quantity,
            MarketAsset asset,
            int tickIndex,
            int dayIndex,
            FillAction action,
            out double walletDelta,
            out string error)
        {
            return ClosePosition(
                positionId,
                quantity,
                asset,
                tickIndex,
                dayIndex,
                action,
                TradeFeeOptions.None,
                out walletDelta,
                out error);
        }

        public bool ClosePosition(
            string positionId,
            int quantity,
            MarketAsset asset,
            int tickIndex,
            int dayIndex,
            FillAction action,
            TradeFeeOptions fees,
            out double walletDelta,
            out string error)
        {
            return ClosePosition(
                positionId,
                quantity,
                asset,
                tickIndex,
                dayIndex,
                action,
                fees,
                0d,
                false,
                out walletDelta,
                out error);
        }

        /// <summary>
        /// 平仓。<paramref name="stampDutyPercent"/> 为监管印花税率（%），
        /// 按本次平仓成交名义金额收取，与手续费独立叠加并计入
        /// <see cref="RegulatorCollectedTotal"/>，同时计入 <paramref name="walletDelta"/>
        /// （玩家到手的钱真实减少）。
        /// <paramref name="ignoreSuspension"/> 仅供强制平仓使用：停牌期间玩家不得平仓，
        /// 但爆仓强平属于系统处置，必须能落地，否则停牌会把持仓永久锁死。
        /// </summary>
        public bool ClosePosition(
            string positionId,
            int quantity,
            MarketAsset asset,
            int tickIndex,
            int dayIndex,
            FillAction action,
            TradeFeeOptions fees,
            double stampDutyPercent,
            bool ignoreSuspension,
            out double walletDelta,
            out string error)
        {
            // 盘口价口径（与旧实现逐位一致）：平多 = 卖一，平空 = 买一。
            return ClosePositionAtPrice(
                positionId,
                quantity,
                asset,
                tickIndex,
                dayIndex,
                action,
                fees,
                stampDutyPercent,
                ignoreSuspension,
                0d,
                out walletDelta,
                out error);
        }

        /// <summary>
        /// 以**指定成交价**平仓（集合竞价 / 隔夜平仓单的开盘撮合专用）。
        ///
        /// 与 <see cref="PlaceMarketOrderAtPrice"/> 完全对称：盘口价是
        /// `现价 × (1 ∓ 点差/2)`，因此"先把 asset.Price 改成开盘价再调普通平仓"得到的
        /// 成交价**不是**开盘价（会带半个点差），断言「成交价 = 开盘价」就不成立。
        ///
        /// <paramref name="executionPriceOverride"/> &lt;= 0 ⇒ 退回盘口价口径（旧行为）。
        /// 其余校验（停牌 / 标的匹配 / 数量 / 保证金释放 / 手续费 / 印花税 / 成交记录）
        /// 与普通平仓**逐条相同**，因此盈亏、保证金释放、账户不变量都不会分叉。
        /// </summary>
        public bool ClosePositionAtPrice(
            string positionId,
            int quantity,
            MarketAsset asset,
            int tickIndex,
            int dayIndex,
            FillAction action,
            TradeFeeOptions fees,
            double stampDutyPercent,
            bool ignoreSuspension,
            double executionPriceOverride,
            out double walletDelta,
            out string error)
        {
            walletDelta = 0d;
            error = string.Empty;
            Position position = FindPosition(positionId);

            if (position == null || asset == null)
            {
                error = "Position not found";
                return false;
            }

            // 停牌期间拒绝一切开仓与平仓。
            if (asset.Suspended && !ignoreSuspension)
            {
                error = "Asset is suspended: " + (asset.SuspendReason == null ? string.Empty : asset.SuspendReason);
                return false;
            }

            // 成交标的必须与持仓标的完全一致：用错标的平仓会按错误价格结算、
            // 并把错误标的做重估（ExchangeStore 自己按 AssetId 查，这里只防外部/子项目直调）。
            if (!string.Equals(asset.Id, position.AssetId, StringComparison.OrdinalIgnoreCase))
            {
                error = "Asset does not match position";
                return false;
            }

            // Contract 29 v1.0: the PLAYER is always T+0. There is deliberately no OpenedDay check
            // here -- a position bought this very tick can be closed immediately. The settlement
            // freeze (T+1 / T+3) only applies to simulated citizens, never to this account.
            //
            // 数量判定：0 / 负数一律拒绝（旧实现用 Math.Max(1, quantity) 把它们悄悄变成 1 手）；
            // 持仓数量为 0 时也必须拒绝，否则 closeQuantity = 0 ⇒ ratio = 0/0 = NaN，
            // walletDelta 与 Account.Cash 会被写成 NaN，却仍然返回 true。
            if (quantity <= 0)
            {
                error = "Quantity must be positive";
                return false;
            }

            if (position.Quantity <= 0)
            {
                error = "Position has no quantity left";
                return false;
            }

            int closeQuantity = Math.Min(quantity, position.Quantity);
            int lockedQuantity = dayIndex <= position.LockUntilDay
                ? Math.Max(0, Math.Min(position.LockedQuantity, position.Quantity))
                : 0;
            if (action != FillAction.Liquidation && closeQuantity > position.Quantity - lockedQuantity)
            {
                error = "部分持仓仍处于锁定期";
                return false;
            }
            double ratio = closeQuantity / (double)position.Quantity;
            // 成交价：显式注入（集合竞价开盘价）优先，否则退回盘口价（旧行为）。
            double executionPrice = executionPriceOverride > 0.000001d
                ? executionPriceOverride
                : (position.Side == PositionSide.Long ? asset.BestBid : asset.BestAsk);
            if (!(executionPrice > 0d) || double.IsNaN(executionPrice) || double.IsInfinity(executionPrice)
                || !(position.Multiplier > 0d) || double.IsNaN(position.Multiplier) || double.IsInfinity(position.Multiplier))
            {
                error = "Invalid execution price or contract terms";
                return false;
            }
            double releasedMargin = position.Margin * ratio;
            double pnl = CalculatePnl(position, executionPrice) * ratio;
            // 平仓不再抵扣 position.SettledPnl：本版本没有任何路径把 PnL 提前打进玩家钱包
            // （CommitUnsettledPnl 全仓库无调用者），若这里再扣一次「已结算盈亏」，
            // 存档里带入的非零 SettledPnl 就会让玩家平仓时少拿这笔钱。
            // 欠息结算：现金不足时滚入 AccruedInterest 的融资利息此前从未从玩家身上扣走，
            // 平仓这里按比例一次性结清（全平 = 全部欠息），否则等于白送融资成本。
            // 结清的这部分是真实现金流出（walletDelta 扣减），经 AccruedInterestSettled
            // 上报给钱方（市民资金池的融出收益）——日结挂账时欠息并未对市民入账，
            // 只有这里真扣到钱才入账，否则欠息部分就成了凭空印钱。
            double releasedInterest = position.AccruedInterest * ratio;
            // 平仓同样收取交易手续费。
            double closingNotional = executionPrice * closeQuantity * position.Multiplier;
            double fee = fees == null ? 0d : fees.Calculate(closingNotional);
            // 印花税买卖双向收取：平仓这一侧同样按成交名义金额征收。
            double regulatorTax = ComputeRegulatorTax(closingNotional, stampDutyPercent);
            walletDelta = releasedMargin + pnl - releasedInterest - fee - regulatorTax;

            // M1 修复：锁定量只在「卖出量吃进锁定份额」时才按差额扣减。
            // 旧实现无条件 `LockedQuantity -= closeQuantity`：大宗锁仓（Locked=满仓）后
            // 同标的市价加仓合并成混合仓（Quantity=锁定+新买），卖出非锁定部分时
            // 锁定量被同步喍空，剩余锁定份额在限售期内全部可卖——限售规则被穿透。
            // 非强平卖出已被上方闸门限制在 Quantity-lockedQuantity 内（全卖非锁定股）；
            // 强平允许卖穿锁定份额，超出非锁定部分才消耗锁定。
            int lockedConsumed = Math.Max(0, closeQuantity - (position.Quantity - lockedQuantity));

            position.Quantity -= closeQuantity;
            position.Margin -= releasedMargin;
            position.Borrowed = Math.Max(0d, position.Borrowed * (1d - ratio));
            position.AccruedInterest = Math.Max(0d, position.AccruedInterest - releasedInterest);
            position.LockedQuantity = Math.Max(0, position.LockedQuantity - lockedConsumed);
            if (position.Quantity <= 0)
            {
                m_Positions.Remove(position);
            }

            if (releasedInterest > 0d && AccruedInterestSettled != null)
            {
                AccruedInterestSettled(releasedInterest);
            }

            m_Account.Cash += releasedMargin + pnl - releasedInterest - fee - regulatorTax;
            m_Account.MarginUsed = Math.Max(0d, m_Account.MarginUsed - releasedMargin);
            m_Account.RealizedPnl += pnl;
            m_Account.TotalFees += fee;
            m_RegulatorCollected += regulatorTax;

            Fill fill = new Fill();
            fill.Id = "F" + m_NextFillId.ToString();
            m_NextFillId += 1;
            fill.AssetId = asset.Id;
            fill.Symbol = asset.Symbol;
            fill.Side = position.Side == PositionSide.Long ? OrderSide.Long : OrderSide.Short;
            fill.Action = action;
            fill.Quantity = closeQuantity;
            fill.Price = executionPrice;
            fill.Fee = fee;
            fill.RegulatorTax = regulatorTax;
            fill.RealizedPnl = pnl;
            fill.TickIndex = tickIndex;
            fill.DayIndex = dayIndex;
            fill.Message = action == FillAction.Liquidation ? "Margin liquidation" : "Position closed";
            m_Fills.Add(fill);
            TrimFills();

            foreach (MarketAsset marketAsset in new MarketAsset[] { asset })
            {
                MarkToMarket(marketAsset);
            }

            RecalculateAccount();
            return true;
        }

        public double CloseAll(MarketEngine market, int tickIndex, int dayIndex, FillAction action)
        {
            return CloseAll(market, tickIndex, dayIndex, action, TradeFeeOptions.None);
        }

        public double CloseAll(
            MarketEngine market,
            int tickIndex,
            int dayIndex,
            FillAction action,
            TradeFeeOptions fees)
        {
            return CloseAll(market, tickIndex, dayIndex, action, fees, 0d);
        }

        /// <summary>
        /// 平掉全部持仓。<paramref name="stampDutyPercent"/> 为监管印花税率（%），
        /// 逐笔按成交名义金额收取并计入资金回笼。
        /// 强制平仓（<see cref="FillAction.Liquidation"/>）会绕过停牌限制，
        /// 保证停牌不会让爆仓持仓永久无法处置。
        /// </summary>
        public double CloseAll(
            MarketEngine market,
            int tickIndex,
            int dayIndex,
            FillAction action,
            TradeFeeOptions fees,
            double stampDutyPercent)
        {
            double walletDelta = 0d;
            bool force = action == FillAction.Liquidation;
            Position[] positions = m_Positions.ToArray();
            for (int i = 0; i < positions.Length; i++)
            {
                string error;
                double positionDelta;
                if (ClosePosition(
                    positions[i].Id,
                    positions[i].Quantity,
                    market.FindAsset(positions[i].AssetId),
                    tickIndex,
                    dayIndex,
                    action,
                    fees,
                    stampDutyPercent,
                    force,
                    out positionDelta,
                    out error))
                {
                    walletDelta += positionDelta;
                }
            }

            return walletDelta;
        }

        /// <summary>
        /// 打新交割（T-20261105-036）：把中签股份作为**已存在的 1x 无负债股票仓**加入。
        /// 只登记持仓，不产生成交、不扣保证金、不动现金 —— 钱在申购冻结与退款里已经结清；仓位保证金仍计入账户占用。
        /// 与市价开仓一致：最新仓位排在最前（Positions[0] = 最新）。
        /// </summary>
        public void AddPosition(Position position)
        {
            if (position == null)
            {
                return;
            }

            m_Positions.Insert(0, position);
            m_Account.MarginUsed += Math.Max(0d, position.Margin);
        }

        public void MarkToMarket(MarketEngine market)
        {
            for (int i = 0; i < m_Positions.Count; i++)
            {
                Position position = m_Positions[i];
                MarketAsset asset = market.FindAsset(position.AssetId);
                if (asset != null)
                {
                    MarkToMarket(asset);
                }
            }

            RecalculateAccount();
        }

        public void MarkToMarket(MarketAsset asset)
        {
            if (asset == null)
            {
                return;
            }

            for (int i = 0; i < m_Positions.Count; i++)
            {
                Position position = m_Positions[i];
                if (!string.Equals(position.AssetId, asset.Id, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                double markPrice = position.Side == PositionSide.Long ? asset.BestBid : asset.BestAsk;
                position.UnrealizedPnl = CalculatePnl(position, markPrice);
            }

            RecalculateAccount();
        }

        public void Reset(double startingCapital, int tickIndex, int dayIndex)
        {
            m_Positions.Clear();
            m_Fills.Clear();
            m_NextPositionId = 1;
            m_NextFillId = 1;
            m_Account.StartingCapital = startingCapital;
            m_Account.Cash = startingCapital;
            m_Account.MarginUsed = 0d;
            m_Account.RealizedPnl = 0d;
            m_Account.TotalFees = 0d;
            m_Account.SettledPnl = 0d;
            m_Account.ServiceFeeIncome = 0d;
            m_Account.CitizenServiceFees = 0d;
            m_Account.Equity = startingCapital;
            m_Account.AvailableMargin = startingCapital;
            m_Account.MaintenanceMargin = 0d;
            m_Account.MarginCall = false;
            m_RegulatorCollected = 0d;
            // 集合竞价挂单的冻结保证金不属于"账户资金"，随队列一起清理
            // （真正的来源是 AuctionBook，由 ExchangeStore 在成交 / 撤单 / 读档时重新下发）。
            m_Account.AuctionFrozenMargin = 0d;
            // 涨跌停封单的冻结同样不属于"账户资金"，由封单队列重新下发。
            m_Account.SealedFrozenMargin = 0d;

            Fill fill = new Fill();
            fill.Id = "F" + m_NextFillId.ToString();
            m_NextFillId += 1;
            fill.Action = FillAction.Reset;
            fill.Message = "Trading account reset";
            fill.TickIndex = tickIndex;
            fill.DayIndex = dayIndex;
            fill.Symbol = "ACCOUNT";
            m_Fills.Add(fill);
            TrimFills();
        }

        public double PreviewUnsettledPnl()
        {
            double total = 0d;
            for (int i = 0; i < m_Positions.Count; i++)
            {
                Position position = m_Positions[i];
                total += position.UnrealizedPnl - position.SettledPnl;
            }

            return total;
        }

        /// <summary>
        /// 【本版本无调用者 / 未使用】把各持仓的未结算盈亏一次性记入 <see cref="Position.SettledPnl"/>。
        ///
        /// 保留它只为兼容子项目按名字反射调用；**平仓结算已不再读取/抵扣 SettledPnl**
        /// （见 <c>ClosePosition</c> 的结算段）。
        /// 如果将来真的启用"先落袋、后平仓"，必须同时补一条**真实把 PnL 打进玩家钱包**的支付路径，
        /// 否则 SettledPnl 只会在账面上变成"已支付"，平仓时又把它扣掉 —— 玩家实际少拿钱。
        /// </summary>
        public void CommitUnsettledPnl()
        {
            double total = 0d;
            for (int i = 0; i < m_Positions.Count; i++)
            {
                Position position = m_Positions[i];
                double delta = position.UnrealizedPnl - position.SettledPnl;
                position.SettledPnl += delta;
                total += delta;
            }

            m_Account.SettledPnl += total;
            RecalculateAccount();
        }

        /// <summary>
        /// 由 `ExchangeStore` 把「集合竞价 / 隔夜挂单冻结的保证金合计」下发进来
        /// （`AuctionBook` 是唯一事实来源，账户字段只是它的缓存）。
        ///
        /// 为什么不让引擎自己累加：冻结量会因撤单 / 部分成交 / 收盘失效 / 读档而整体重算，
        /// 增量式记账在这种多入口下迟早对不上（同一笔钱被反复冻结或永远解不开）。
        /// 本方法每次都按**总额**重算，因此天然幂等。
        /// </summary>
        public void SetAuctionFrozenMargin(double amount)
        {
            double safe = double.IsNaN(amount) || double.IsInfinity(amount) ? 0d : amount;
            m_Account.AuctionFrozenMargin = safe > 0d ? safe : 0d;
            RecalculateAccount();
        }

        /// <summary>
        /// 由 `ExchangeStore` 把「涨跌停封单冻结的保证金合计」下发进来
        /// （`SealedOrder` 队列是唯一事实来源，账户字段只是它的缓存）。
        ///
        /// 与 <see cref="SetAuctionFrozenMargin"/> 逐字同构：每次都按**总额**重算，
        /// 因此撤单 / 部分成交 / 过期 / 切自由市场 / 读档等所有入口天然幂等。
        /// </summary>
        public void SetSealedFrozenMargin(double amount)
        {
            double safe = double.IsNaN(amount) || double.IsInfinity(amount) ? 0d : amount;
            m_Account.SealedFrozenMargin = safe > 0d ? safe : 0d;
            RecalculateAccount();
        }

        public void SyncExternalCash(double actualPlayerMoney)
        {
            m_Account.Cash = actualPlayerMoney - m_Account.SettledPnl;
            RecalculateAccount();
        }

        public void AddServiceFeeIncome(double amount, bool citizenFee)
        {
            if (amount <= 0d)
            {
                return;
            }

            m_Account.Cash += amount;
            m_Account.ServiceFeeIncome += amount;
            if (citizenFee)
            {
                m_Account.CitizenServiceFees += amount;
            }

            RecalculateAccount();
        }

        public ExchangeStateData ExportState()
        {
            ExchangeStateData state = new ExchangeStateData();
            state.StartingCapital = m_Account.StartingCapital;
            state.Cash = m_Account.Cash;
            state.MarginUsed = m_Account.MarginUsed;
            state.RealizedPnl = m_Account.RealizedPnl;
            state.TotalFees = m_Account.TotalFees;
            state.ServiceFeeIncome = m_Account.ServiceFeeIncome;
            state.SettledPnl = m_Account.SettledPnl;
            state.CitizenServiceFees = m_Account.CitizenServiceFees;
            state.RegulatorCollectedTotal = m_RegulatorCollected;

            for (int i = 0; i < m_Positions.Count; i++)
            {
                Position position = m_Positions[i];
                PositionStateData data = new PositionStateData();
                data.Id = position.Id;
                data.AssetId = position.AssetId;
                data.Side = position.Side;
                data.Quantity = position.Quantity;
                data.EntryPrice = position.EntryPrice;
                data.Multiplier = position.Multiplier;
                data.Leverage = position.Leverage;
                data.Margin = position.Margin;
                data.SettledPnl = position.SettledPnl;
                data.OpenedTick = position.OpenedTick;
                data.OpenedDay = position.OpenedDay;
                data.IsStock = position.IsStock;
                data.Borrowed = position.Borrowed;
                data.AccruedInterest = position.AccruedInterest;
                data.OverCap = position.OverCap;
                data.LockedQuantity = position.LockedQuantity;
                data.LockUntilDay = position.LockUntilDay;
                state.Positions.Add(data);
            }

            int start = Math.Max(0, m_Fills.Count - 80);
            for (int i = start; i < m_Fills.Count; i++)
            {
                Fill fill = m_Fills[i];
                FillStateData data = new FillStateData();
                data.Id = fill.Id;
                data.AssetId = fill.AssetId;
                data.Symbol = fill.Symbol;
                data.Side = fill.Side;
                data.Action = fill.Action;
                data.Quantity = fill.Quantity;
                data.Price = fill.Price;
                data.Fee = fill.Fee;
                data.RegulatorTax = fill.RegulatorTax;
                data.RealizedPnl = fill.RealizedPnl;
                data.TickIndex = fill.TickIndex;
                data.DayIndex = fill.DayIndex;
                data.Message = fill.Message;
                state.Fills.Add(data);
            }

            return state;
        }

        public void ImportState(ExchangeStateData state)
        {
            if (state == null)
            {
                return;
            }

            m_Positions.Clear();
            m_Fills.Clear();
            m_NextPositionId = 1;
            m_NextFillId = 1;
            // 契约 §十二 v2.19：存档里的账户标量**必须夹成有限数**。
            // `Math.Max(0d, double.NaN)` 仍然是 NaN，所以旧写法（只夹最小值）挡不住
            // 一个带 NaN 的存档：读档后 Equity / AvailableMargin 会永久是 NaN，
            // 而 `AvailableMargin < margin` 对 NaN 恒为 false ⇒ 下单校验会被**静默放行**。
            m_Account.StartingCapital = FiniteAtLeast(state.StartingCapital, 1d);
            m_Account.Cash = FiniteAtLeast(state.Cash, 0d);
            m_Account.MarginUsed = FiniteAtLeast(state.MarginUsed, 0d);
            m_Account.RealizedPnl = Finite(state.RealizedPnl);
            m_Account.TotalFees = FiniteAtLeast(state.TotalFees, 0d);
            m_Account.ServiceFeeIncome = FiniteAtLeast(state.ServiceFeeIncome, 0d);
            m_Account.SettledPnl = Finite(state.SettledPnl);
            m_Account.CitizenServiceFees = FiniteAtLeast(state.CitizenServiceFees, 0d);
            m_RegulatorCollected = FiniteAtLeast(state.RegulatorCollectedTotal, 0d);
            // 冻结的挂单保证金**不**从存档读：它必须由挂单队列重算
            // （存档里的账户标量与队列可能不同步，队列才是唯一事实来源）。
            m_Account.AuctionFrozenMargin = 0d;
            // 封单冻结同理：由封单队列（AssetStateData.SealedOrders）重算。
            m_Account.SealedFrozenMargin = 0d;

            if (state.Positions != null)
            {
                for (int i = 0; i < state.Positions.Count; i++)
                {
                    PositionStateData data = state.Positions[i];
                    Position position = new Position();
                    position.Id = data.Id;
                    position.AssetId = data.AssetId;
                    position.Side = data.Side;
                    position.Quantity = Math.Max(1, data.Quantity);
                    position.EntryPrice = FiniteAtLeast(data.EntryPrice, 0.01d);
                    position.Multiplier = FiniteAtLeast(data.Multiplier, 0.01d);
                    position.Leverage = FiniteAtLeast(data.Leverage, 1d);
                    position.Margin = FiniteAtLeast(data.Margin, 0d);
                    position.SettledPnl = Finite(data.SettledPnl);
                    position.OpenedTick = data.OpenedTick;
                    position.OpenedDay = data.OpenedDay;
                    position.IsStock = data.IsStock ?? data.Multiplier <= 1.0001d;
                    double importedNotional = position.EntryPrice * position.Quantity * position.Multiplier;
                    position.Borrowed = data.Borrowed.HasValue
                        ? FiniteAtLeast(data.Borrowed.Value, 0d)
                        : (position.IsStock ? LeverageMarginRules.Borrowed(importedNotional, position.Leverage) : 0d);
                    position.AccruedInterest = data.AccruedInterest.HasValue
                        ? FiniteAtLeast(data.AccruedInterest.Value, 0d) : 0d;
                    position.OverCap = data.OverCap ?? (position.IsStock
                        && LeverageMarginRules.IsOverCap(position.Leverage, LeverageMarginRules.kStockLeverageCap));
                    position.LockedQuantity = Math.Max(0, Math.Min(position.Quantity, data.LockedQuantity));
                    position.LockUntilDay = data.LockUntilDay;
                    m_Positions.Add(position);
                    m_NextPositionId = Math.Max(m_NextPositionId, ParseNumericId(data.Id) + 1);
                }
            }

            if (state.Fills != null)
            {
                for (int i = 0; i < state.Fills.Count; i++)
                {
                    FillStateData data = state.Fills[i];
                    Fill fill = new Fill();
                    fill.Id = data.Id;
                    fill.AssetId = data.AssetId;
                    fill.Symbol = data.Symbol;
                    fill.Side = data.Side;
                    fill.Action = data.Action;
                    fill.Quantity = data.Quantity;
                    fill.Price = data.Price;
                    fill.Fee = data.Fee;
                    fill.RegulatorTax = data.RegulatorTax;
                    fill.RealizedPnl = data.RealizedPnl;
                    fill.TickIndex = data.TickIndex;
                    fill.DayIndex = data.DayIndex;
                    fill.Message = data.Message;
                    m_Fills.Add(fill);
            TrimFills();
                    m_NextFillId = Math.Max(m_NextFillId, ParseNumericId(data.Id) + 1);
                }
            }

            RecalculateAccount();
        }

        private Position FindPosition(string positionId)
        {
            for (int i = 0; i < m_Positions.Count; i++)
            {
                if (string.Equals(m_Positions[i].Id, positionId, StringComparison.OrdinalIgnoreCase))
                {
                    return m_Positions[i];
                }
            }

            return null;
        }

        private Position FindMergeTarget(string assetId, OrderSide side)
        {
            PositionSide positionSide = side == OrderSide.Long ? PositionSide.Long : PositionSide.Short;
            for (int i = 0; i < m_Positions.Count; i++)
            {
                Position position = m_Positions[i];
                if (string.Equals(position.AssetId, assetId, StringComparison.OrdinalIgnoreCase) && position.Side == positionSide)
                {
                    return position;
                }
            }

            return null;
        }

        private void RecalculateAccount()
        {
            double unrealized = 0d;
            double maintenance = 0d;

            for (int i = 0; i < m_Positions.Count; i++)
            {
                Position position = m_Positions[i];
                unrealized += position.UnrealizedPnl - position.SettledPnl;
                // 维持保证金 = 已占用保证金 × kMaintenanceMarginRatio（**不是**开仓名义）。
                // 口径与事故复盘见 kMaintenanceMarginRatio 的注释。
                maintenance += Math.Abs(position.Margin) * kMaintenanceMarginRatio;
            }

            m_Account.Equity = m_Account.Cash + m_Account.SettledPnl + m_Account.MarginUsed + unrealized;
            m_Account.MaintenanceMargin = maintenance;
            // 集合竞价 / 隔夜挂单冻结的保证金**必须**从可用保证金里扣掉（口径见
            // ExchangeAccount.AuctionFrozenMargin）：它还没开仓、不进 MarginUsed，
            // 但同一笔钱不能被"再下一张挂单"或"再开一个仓位"重复使用。
            m_Account.AvailableMargin = Math.Max(
                0d,
                m_Account.Equity
                    - maintenance
                    - Math.Max(0d, m_Account.AuctionFrozenMargin)
                    - Math.Max(0d, m_Account.SealedFrozenMargin));
            m_Account.MarginCall = m_Positions.Count > 0 && m_Account.Equity < maintenance;
        }

        private static double CalculatePnl(Position position, double markPrice)
        {
            if (position.Side == PositionSide.Long)
            {
                return (markPrice - position.EntryPrice) * position.Quantity * position.Multiplier;
            }

            return (position.EntryPrice - markPrice) * position.Quantity * position.Multiplier;
        }

        private static double CalculateEffectiveLeverage(Position position, double price)
        {
            double notional = Math.Max(0.01d, price * position.Quantity * position.Multiplier);
            return notional / Math.Max(0.01d, position.Margin);
        }

        /// <summary>NaN / ±Infinity ⇒ 0，其余原样（存档标量消毒用，见 <see cref="ImportState"/>）。</summary>
        private static double Finite(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
        }

        /// <summary>先消毒再夹下限（`Math.Max` 对 NaN 无效，必须先用 <see cref="Finite"/>）。</summary>
        private static double FiniteAtLeast(double value, double minimum)
        {
            return Math.Max(minimum, Finite(value));
        }

        private static int ParseNumericId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 2)
            {
                return 0;
            }

            int value;
            if (int.TryParse(id.Substring(1), out value))
            {
                return value;
            }

            return 0;
        }
    }
}
