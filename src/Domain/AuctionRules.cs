using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>集合竞价订单的方向（买 / 卖）。</summary>
    [Serializable]
    public enum AuctionSide
    {
        Buy = 0,
        Sell = 1
    }

    /// <summary>集合竞价订单的持有人。</summary>
    [Serializable]
    public enum AuctionOwner
    {
        Player = 0,
        Citizen = 1
    }

    /// <summary>
    /// 集合竞价 / 隔夜挂单的**意图**：开仓还是平仓。
    ///
    /// 为什么要这个字段：<see cref="AuctionSide"/> 只说明"买还是卖"，
    /// 而"卖"既可以**开空**（冻结保证金）也可以**平多**（冻结持仓），两者的
    /// 冻结对象、成交结算通道、撤单释放的东西完全不同。旧实现两种语义挤在一个
    /// Side 里，因此任何 Side 都被 `FillPlayerAuctionOrder` 当成开仓处理。
    ///
    /// 口径：
    /// * `Open` = 开仓（与旧行为逐位一致：冻结保证金、成交走开仓通道）；
    /// * `Close` = 平仓（冻结**持仓数量**、成交走平仓通道、释放保证金并结算盈亏）。
    ///   `Close` 单的 <see cref="AuctionOrder.PositionId"/> 必填，否则无法定位要平哪一笔。
    /// 市民挂单一律 <see cref="Open"/>（聚合模拟没有逐笔持仓，市民卖出本来就是"减持股"）。
    /// </summary>
    [Serializable]
    public enum AuctionIntent
    {
        Open = 0,
        Close = 1
    }

    /// <summary>
    /// 集合竞价 / 隔夜挂单（`docs/AUCTION-OVERNIGHT-DESIGN.md`）。
    ///
    /// 本文件是**纯规则层**：只有静态纯函数与纯数据类，不引用任何游戏类型，
    /// 因此单测可以逐条钉死「开盘价算法 / 时段边界 / 可撤窗口 / 情绪反馈」。
    /// 有状态的部分（真排队、真冻结、真成交）在 <see cref="AuctionBook"/> 与
    /// `ExchangeStore` 里。
    /// </summary>
    public static class AuctionRules
    {
        // =====================================================================
        // 时段常量（设计文档 §一）
        // =====================================================================
        //
        // ⚠️ 文档 §三 写作「CancelableUntil（09:20 对应分钟 = 555）」—— 555 其实是 **09:15**。
        // 这里按**语义**取 09:20 = 560：文档同一处明确要求「9:20 后不可撤」，
        // 若按 555 落地，则 09:16 挂的单当刻就不可撤，与断言②（09:19 可撤）直接矛盾。

        /// <summary>09:15 = 555 —— 集合竞价开始（可撤单阶段的第一分钟）。</summary>
        public const int kAuctionOpenMinute = 9 * 60 + 15;

        /// <summary>09:20 = 560 —— 撤单截止；此后直到撮合都不可撤。</summary>
        public const int kCancelDeadlineMinute = 9 * 60 + 20;

        /// <summary>09:25 = 565 —— 静默期开始（不再接受新单、不可撤单）。</summary>
        public const int kSilentStartMinute = 9 * 60 + 25;

        /// <summary>09:30 = 570 —— 开盘撮合时点，之后进入连续竞价。</summary>
        public const int kOpenMatchMinute = 9 * 60 + 30;

        /// <summary>
        /// 15:00 = 900 —— **收盘**，隔夜挂单窗口从这一刻开始。
        ///
        /// 为什么是 15:00 而不是旧实现的 15:30（930）：A 股 15:00 收盘，收盘即进入
        /// 「次日预约」的隔夜窗口。窗口起点留在 15:30 时，玩家在 15:00–15:30 点「平仓」
        /// 会被时段闸门拒掉（玩家实测 bug：**收盘那一刻平仓挂不上单**），而这段时间
        /// 既不是连续竞价的有效挂单时段、也不是隔夜窗口 ⇒ 变成半小时死区。
        ///
        /// ⚠️ 这个常量**只管集合竞价 / 隔夜挂单**这一套口径；日内下单闸门
        /// （`TradingSessionRules.AfternoonEnd` = 15:30）是**另一套**独立边界，
        /// 本常量变化不会、也不应该去动它。
        /// </summary>
        public const int kDaySessionCloseMinute = 15 * 60;

        // =====================================================================
        // 情绪联动参数（设计文档 §四之二）
        // =====================================================================
        //
        // **必须有上限**（D 禁止的设计：反馈系数不设上限 ⇒ 不可恢复的塌陷）：
        // 三处系数叠加后统一夹在 ±kAuctionFeedbackMax，且 MarketEngine 每 tick 按
        // kAuctionFeedbackDecay 衰减 ⇒ 挂单簿撤空后反馈会自然退潮，不会永久锁死。

        /// <summary>挂单簿不平衡对 herd 的权重。</summary>
        public const double kAuctionImbalanceGain = 0.90d;

        /// <summary>虚拟撮合价的「预期涨跌%」对 herd 的权重（每 1% 记 0.05）。</summary>
        public const double kAuctionGapGain = 0.05d;

        /// <summary>「预期跌得越多，恐慌越强」的权重（每 1% 记 0.06）。</summary>
        public const double kAuctionPanicGain = 0.06d;

        /// <summary>反馈上限（正负同值）—— 超过它的 herd/panic 增量一律夹取。</summary>
        public const double kAuctionFeedbackMax = 0.35d;

        /// <summary>隔夜单买卖比对**次日** herd 的权重。</summary>
        public const double kOvernightHerdGain = 0.30d;

        /// <summary>隔夜单买卖比对**次日** panic 的权重。</summary>
        public const double kOvernightPanicGain = 0.30d;

        /// <summary>撮合价比较用的极小容差（浮点价格相等判定）。</summary>
        public const double kPriceEpsilon = 1e-9d;

        // =====================================================================
        // 时段判定
        // =====================================================================

        /// <summary>
        /// 当前所处的集合竞价阶段（见 <see cref="AuctionPhase"/>）。
        ///
        /// 口径（一天内的分钟数）：
        /// <code>
        /// 00:00–09:14 隔夜挂单 / 09:15–09:19 可撤 / 09:20–09:24 不可撤 /
        /// 09:25–09:29 静默 / 09:30–14:59 连续竞价 / 15:00–23:59 隔夜挂单
        /// </code>
        /// ⚠️ 「是否真的启用」由调用方判定（未连接时钟 ⇒ <see cref="AuctionPhase.None"/>）；
        /// v0.5.5 起**星期不参与** —— 周末与工作日走完全相同的这套时序。
        /// </summary>
        public static int PhaseFor(int minutes)
        {
            int safe = TradingSessionRules.ClampMinutes(minutes);
            if (safe >= kDaySessionCloseMinute || safe < kAuctionOpenMinute)
            {
                return AuctionPhase.Overnight;
            }

            if (safe < kCancelDeadlineMinute)
            {
                return AuctionPhase.Cancelable;
            }

            if (safe < kSilentStartMinute)
            {
                return AuctionPhase.Frozen;
            }

            if (safe < kOpenMatchMinute)
            {
                return AuctionPhase.Silent;
            }

            return AuctionPhase.Continuous;
        }

        /// <summary>该阶段是否还在集合竞价窗口内（可撤 / 不可撤 / 静默）。</summary>
        public static bool IsAuctionWindow(int phase)
        {
            return phase == AuctionPhase.Cancelable
                || phase == AuctionPhase.Frozen
                || phase == AuctionPhase.Silent;
        }

        /// <summary>该阶段是否接受**新的**集合竞价挂单。</summary>
        public static bool AcceptsNewOrders(int phase)
        {
            return phase == AuctionPhase.Cancelable
                || phase == AuctionPhase.Frozen
                || phase == AuctionPhase.Overnight;
        }

        /// <summary>
        /// 下一次可以挂**新**竞价单的时点（一天内的分钟数）。
        ///
        /// 静默期（09:25–09:30）与连续竞价（09:30–15:00）的下一个窗口都是**当天的收盘**
        /// （<see cref="kDaySessionCloseMinute"/> = 15:00 的隔夜窗口）；集合竞价内部的两个
        /// 可挂阶段本身就是"现在"。
        /// </summary>
        public static int NextNewOrderMinute(int phase)
        {
            if (phase == AuctionPhase.Cancelable || phase == AuctionPhase.Frozen)
            {
                // 已经在可挂窗口里 —— 调用方不该走到拒绝分支，这里返回当前起点保持一致。
                return kAuctionOpenMinute;
            }

            return kDaySessionCloseMinute;
        }

        /// <summary>
        /// 拒绝「挂新竞价单」的原因文案 —— **开仓 / 平仓 / 市民挂单三条入口共用这一份**
        /// （曾经两条路径各写一段 if/else：闸门相同、文案却各自维护，收盘时刻的文案里
        /// 还写着旧的 15:30）。
        ///
        /// 文案必须同时给出：① 当前时段名（<see cref="PhaseLabel"/>）② 下一次可挂时点，
        /// 玩家不该靠猜（「不静默失败」）。
        /// </summary>
        public static string RejectNewOrderReason(int phase, int minutes)
        {
            if (phase == AuctionPhase.None)
            {
                return "auction is not available: the game clock is not connected";
            }

            string label = PhaseLabel(phase, minutes);
            string next = TradingSessionRules.FormatMinutes(NextNewOrderMinute(phase));
            if (phase == AuctionPhase.Silent)
            {
                return "auction is in the silent phase (09:25-09:30): new orders are rejected"
                    + " [current: " + label + "; next order window: " + next + "]";
            }

            return "auction orders are accepted only during 09:15-09:25 or after the close ("
                + next + "-09:15): new orders are rejected"
                + " [current: " + label + "; next order window: " + next + "]";
        }

        /// <summary>该阶段是否允许撤单（只有 09:15–09:20 与隔夜窗口）。</summary>
        public static bool IsCancelable(int phase)
        {
            return phase == AuctionPhase.Cancelable || phase == AuctionPhase.Overnight;
        }

        /// <summary>该阶段是否允许**市价单**（设计：市价单只在 09:20 前允许）。</summary>
        public static bool AcceptsMarketOrders(int phase)
        {
            return phase == AuctionPhase.Cancelable || phase == AuctionPhase.Overnight;
        }

        /// <summary>该阶段是否仍是「收盘后挂入的隔夜单」（用于打 IsOvernight 标记）。</summary>
        public static bool IsOvernightPhase(int phase)
        {
            return phase == AuctionPhase.Overnight;
        }

        /// <summary>当前阶段还要走多少分钟（已过阶段 / 不适用时为 0）。</summary>
        public static int RemainingMinutes(int phase, int minutes)
        {
            int safe = TradingSessionRules.ClampMinutes(minutes);
            switch (phase)
            {
                case AuctionPhase.Cancelable:
                    return Math.Max(0, kCancelDeadlineMinute - safe);
                case AuctionPhase.Frozen:
                    return Math.Max(0, kSilentStartMinute - safe);
                case AuctionPhase.Silent:
                    return Math.Max(0, kOpenMatchMinute - safe);
                default:
                    return 0;
            }
        }

        /// <summary>
        /// 阶段文案（设计文档 §五 ①：「盘口上方显示当前时段 + 剩余 X 分钟」）。
        /// 阶段与剩余分钟必须由**同一个** clock 计算，界面不得自算。
        /// </summary>
        public static string PhaseLabel(int phase, int minutes)
        {
            int remaining = RemainingMinutes(phase, minutes);
            switch (phase)
            {
                case AuctionPhase.Cancelable:
                    return "集合竞价（可撤单）剩余 " + remaining.ToString() + " 分钟";
                case AuctionPhase.Frozen:
                    return "集合竞价（不可撤单）剩余 " + remaining.ToString() + " 分钟";
                case AuctionPhase.Silent:
                    return "集合竞价（静默）剩余 " + remaining.ToString() + " 分钟";
                case AuctionPhase.Overnight:
                    return "隔夜挂单中（次日 09:20 前可撤）";
                case AuctionPhase.Continuous:
                    return "连续竞价";
                default:
                    // ⚠️ 这里**不能**写"（未连接游戏时钟）"：`AuctionPhase.None` 由界面按
                    // 快照的 clockReady / tradingSessionState 解释真正原因。
                    // （v0.5.5 起 None **只**表示"时钟缺失"—— "周末休市"这条分支已删除。）
                    return "集合竞价未启用";
            }
        }

        // =====================================================================
        // 订单价格口径
        // =====================================================================

        /// <summary>
        /// 订单的**有效限价**：市价单（<see cref="AuctionOrder.Price"/> &lt;= 0）没有限价，
        /// 返回 0；限价单夹进当日涨跌停区间（不设涨跌停时原样返回）。
        /// </summary>
        public static double EffectivePrice(AuctionOrder order, double limitUp, double limitDown)
        {
            if (order == null)
            {
                return 0d;
            }

            double price = order.Price;
            if (price <= 0.000001d)
            {
                return 0d;
            }

            if (limitUp < double.MaxValue && price > limitUp)
            {
                price = limitUp;
            }

            if (limitDown > 0.000001d && price < limitDown)
            {
                price = limitDown;
            }

            return price;
        }

        /// <summary>订单是否还留在簿上（未撤、仍有剩余量）。</summary>
        public static bool IsActive(AuctionOrder order)
        {
            return order != null
                && order.Active
                && order.Quantity > 0
                && order.FilledQuantity < order.Quantity;
        }

        /// <summary>订单剩余未成交量。</summary>
        public static int Remaining(AuctionOrder order)
        {
            if (order == null || order.Quantity <= order.FilledQuantity)
            {
                return 0;
            }

            return order.Quantity - order.FilledQuantity;
        }

        // =====================================================================
        // 开盘价算法（设计文档 §二）
        //
        //   开盘价 = 使成交量最大的价格
        //            并列 ⇒ 取最接近昨收的
        //            仍并列 ⇒ 取较高价
        //   限制：必须落在涨跌停内
        //   无任何可成交订单 ⇒ 开盘价 = 昨收
        // =====================================================================

        /// <summary>取某标的在 `assetId` 上的**活动**订单（不修改任何状态）。</summary>
        public static List<AuctionOrder> OrdersFor(IList<AuctionOrder> orders, string assetId)
        {
            List<AuctionOrder> result = new List<AuctionOrder>();
            if (orders == null)
            {
                return result;
            }

            for (int i = 0; i < orders.Count; i++)
            {
                AuctionOrder order = orders[i];
                if (!IsActive(order))
                {
                    continue;
                }

                if (!string.Equals(order.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                result.Add(order);
            }

            return result;
        }

        /// <summary>某价位的需求量（买）：限价 ≥ price 的买单（市价单永远算在内）。</summary>
        public static int DemandAt(List<AuctionOrder> orders, double price, double limitUp, double limitDown)
        {
            int total = 0;
            for (int i = 0; i < orders.Count; i++)
            {
                AuctionOrder order = orders[i];
                if (order.Side != AuctionSide.Buy)
                {
                    continue;
                }

                double effective = EffectivePrice(order, limitUp, limitDown);
                if (effective <= 0d || effective >= price - kPriceEpsilon)
                {
                    total += Remaining(order);
                }
            }

            return total;
        }

        /// <summary>某价位的供给量（卖）：限价 ≤ price 的卖单（市价单永远算在内）。</summary>
        public static int SupplyAt(List<AuctionOrder> orders, double price, double limitUp, double limitDown)
        {
            int total = 0;
            for (int i = 0; i < orders.Count; i++)
            {
                AuctionOrder order = orders[i];
                if (order.Side != AuctionSide.Sell)
                {
                    continue;
                }

                double effective = EffectivePrice(order, limitUp, limitDown);
                if (effective <= 0d || effective <= price + kPriceEpsilon)
                {
                    total += Remaining(order);
                }
            }

            return total;
        }

        /// <summary>开盘价：使成交量最大的价格（并列规则见 §二）。</summary>
        public static double ComputeOpeningPrice(
            List<AuctionOrder> orders,
            double previousClose,
            double limitUp,
            double limitDown,
            out int matchedVolume)
        {
            matchedVolume = 0;
            double fallback = previousClose > 0.000001d ? previousClose : 0.01d;
            if (orders == null || orders.Count == 0)
            {
                // 设计 §二：若集合竞价无任何可成交订单 ⇒ 开盘价 = 昨日收盘价。
                return fallback;
            }

            // 候选价 = 各限价单的**有效限价**（市场单不提供候选，但在每个候选上都参与）。
            List<double> candidates = new List<double>();
            bool hasLimit = limitUp < double.MaxValue || limitDown > 0.000001d;
            for (int i = 0; i < orders.Count; i++)
            {
                double effective = EffectivePrice(orders[i], limitUp, limitDown);
                if (effective <= 0.000001d)
                {
                    continue;
                }

                if (hasLimit)
                {
                    if (limitUp < double.MaxValue && effective > limitUp + kPriceEpsilon)
                    {
                        effective = limitUp;
                    }

                    if (limitDown > 0.000001d && effective < limitDown - kPriceEpsilon)
                    {
                        effective = limitDown;
                    }
                }

                bool seen = false;
                for (int c = 0; c < candidates.Count; c++)
                {
                    if (Math.Abs(candidates[c] - effective) <= kPriceEpsilon)
                    {
                        seen = true;
                        break;
                    }
                }

                if (!seen)
                {
                    candidates.Add(effective);
                }
            }

            if (candidates.Count == 0)
            {
                // 全是市价单：没有价格锚，开盘价回到昨收（成交量按最小边）。
                int marketBuy = 0;
                int marketSell = 0;
                for (int i = 0; i < orders.Count; i++)
                {
                    if (orders[i].Side == AuctionSide.Buy)
                    {
                        marketBuy += Remaining(orders[i]);
                    }
                    else
                    {
                        marketSell += Remaining(orders[i]);
                    }
                }

                matchedVolume = Math.Min(marketBuy, marketSell);
                return fallback;
            }

            double bestPrice = fallback;
            double bestDistance = double.MaxValue;
            int bestVolume = -1;
            bool found = false;

            for (int c = 0; c < candidates.Count; c++)
            {
                double price = candidates[c];
                int demand = DemandAt(orders, price, limitUp, limitDown);
                int supply = SupplyAt(orders, price, limitUp, limitDown);
                int volume = Math.Min(demand, supply);
                if (volume <= 0)
                {
                    continue;
                }

                double distance = previousClose > 0.000001d
                    ? Math.Abs(price - previousClose)
                    : 0d;

                // ① 成交量更大者胜；② 并列取最接近昨收；③ 仍并列取较高价。
                bool better = false;
                if (!found)
                {
                    better = true;
                }
                else if (volume > bestVolume)
                {
                    better = true;
                }
                else if (volume == bestVolume)
                {
                    if (distance < bestDistance - kPriceEpsilon)
                    {
                        better = true;
                    }
                    else if (Math.Abs(distance - bestDistance) <= kPriceEpsilon
                        && price > bestPrice + kPriceEpsilon)
                    {
                        better = true;
                    }
                }

                if (better)
                {
                    found = true;
                    bestPrice = price;
                    bestDistance = distance;
                    bestVolume = volume;
                }
            }

            if (!found)
            {
                // 有订单但没有任何价位能撮合（买限价全部低于卖限价）⇒ 开盘价 = 昨收。
                return fallback;
            }

            matchedVolume = bestVolume;
            return bestPrice;
        }

        // =====================================================================
        // 虚拟盘口（设计文档 §五 ②：虚拟撮合价 / 虚拟成交量 / 未匹配量）
        // =====================================================================

        /// <summary>
        /// 按当前挂单簿算出「虚拟撮合价 / 虚拟成交量 / 未匹配量」。
        ///
        /// 未匹配量口径 = 虚拟价上**较重一侧**的剩余量（|需求 − 供给|），
        /// 与券商集合竞价界面的「未匹配量」一致。
        /// </summary>
        public static AuctionQuoteView BuildQuote(
            IList<AuctionOrder> allOrders,
            string assetId,
            double previousClose,
            double limitUp,
            double limitDown)
        {
            AuctionQuoteView quote = new AuctionQuoteView();
            quote.AssetId = assetId;
            quote.PreviousClose = previousClose;

            List<AuctionOrder> orders = OrdersFor(allOrders, assetId);
            quote.OrderCount = orders.Count;

            int buyVolume = 0;
            int sellVolume = 0;
            for (int i = 0; i < orders.Count; i++)
            {
                if (orders[i].Side == AuctionSide.Buy)
                {
                    buyVolume += Remaining(orders[i]);
                }
                else
                {
                    sellVolume += Remaining(orders[i]);
                }
            }

            quote.BuyVolume = buyVolume;
            quote.SellVolume = sellVolume;
            quote.Imbalance = Imbalance(buyVolume, sellVolume);

            int matched;
            double price = ComputeOpeningPrice(orders, previousClose, limitUp, limitDown, out matched);
            quote.VirtualPrice = price;
            quote.VirtualVolume = matched;

            int demand = DemandAt(orders, price, limitUp, limitDown);
            int supply = SupplyAt(orders, price, limitUp, limitDown);
            quote.UnmatchedVolume = Math.Abs(demand - supply);
            return quote;
        }

        /// <summary>挂单簿不平衡度：(买 − 卖) / (买 + 卖)，范围 −1..+1；无挂单时为 0。</summary>
        public static double Imbalance(double buyVolume, double sellVolume)
        {
            double total = buyVolume + sellVolume;
            if (total <= 0.000001d)
            {
                return 0d;
            }

            double value = (buyVolume - sellVolume) / total;
            if (value > 1d)
            {
                value = 1d;
            }
            else if (value < -1d)
            {
                value = -1d;
            }

            return value;
        }

        /// <summary>虚拟价的预期涨跌（相对昨收的百分比）。</summary>
        public static double GapPercent(double virtualPrice, double previousClose)
        {
            if (previousClose <= 0.000001d || virtualPrice <= 0.000001d)
            {
                return 0d;
            }

            return (virtualPrice / previousClose - 1d) * 100d;
        }

        // =====================================================================
        // 情绪双向反馈（设计文档 §四之二 B / C）
        // =====================================================================

        /// <summary>
        /// 挂单簿 → herd（设计 §四之二 B）：
        /// `clamp(kImbalance × 不平衡 + kGap × 预期涨跌%, ±kAuctionFeedbackMax)`。
        /// 挂单簿偏买 ⇒ herd &gt; 0 ⇒ 市民追买（正反馈）；偏卖 ⇒ herd &lt; 0。
        /// </summary>
        public static double HerdBoost(double imbalance, double gapPercent)
        {
            double boost = kAuctionImbalanceGain * imbalance + kAuctionGapGain * gapPercent;
            return Clamp(boost, -kAuctionFeedbackMax, kAuctionFeedbackMax);
        }

        /// <summary>
        /// 挂单簿 → panic（设计 §四之二 B）：
        /// `kAuctionPanic × max(0, −预期涨跌%)`，夹在 [0, kAuctionFeedbackMax]。
        /// 只升不降是**故意的**：恐慌由「预期跌幅」驱动、由 MarketEngine 统一衰减。
        /// </summary>
        public static double PanicBoost(double gapPercent)
        {
            if (gapPercent >= 0d)
            {
                return 0d;
            }

            return Clamp(kAuctionPanicGain * (-gapPercent), 0d, kAuctionFeedbackMax);
        }

        /// <summary>
        /// 隔夜单买卖比 → **次日**情绪（设计 §四之二 C）。
        ///
        /// 买多卖少 ⇒ 次日 herd 正偏；卖多买少 ⇒ 次日 panic 抬升。
        /// **一次性**：结果只作用于次日开盘，由调用方在结算后清零，绝不累积到第 3 天。
        /// </summary>
        public static void OvernightSentiment(
            double buyVolume,
            double sellVolume,
            out double herd,
            out double panic)
        {
            herd = 0d;
            panic = 0d;

            double total = buyVolume + sellVolume;
            if (total <= 0.000001d)
            {
                return;
            }

            double imbalance = (buyVolume - sellVolume) / total;
            if (imbalance > 0d)
            {
                herd = Clamp(kOvernightHerdGain * imbalance, 0d, kAuctionFeedbackMax);
            }
            else if (imbalance < 0d)
            {
                panic = Clamp(kOvernightPanicGain * (-imbalance), 0d, kAuctionFeedbackMax);
            }
        }

        // =====================================================================
        // 开盘一次性撮合
        // =====================================================================

        /// <summary>
        /// 以开盘价一次性撮合（设计 §一 / §六 ⑤，并落实 §七 的「A. 保留到连续竞价」）。
        ///
        /// 撮合口径（A 股口径）：
        /// * 买：限价 ≥ 开盘价（或市价）才参与，价格优先（高者先）→ 时间优先；
        /// * 卖：限价 ≤ 开盘价（或市价）才参与，价格优先（低者先）→ 时间优先；
        /// * 可成交总量 = min(买方合计, 卖方合计)，两边的**分配量相等** ⇒ 成交量守恒。
        /// </summary>
        public static AuctionMatch MatchAtOpen(
            List<AuctionOrder> orders,
            double openingPrice,
            double limitUp,
            double limitDown)
        {
            AuctionMatch match = new AuctionMatch();
            match.OpeningPrice = openingPrice;
            if (orders == null || orders.Count == 0)
            {
                return match;
            }

            List<AuctionOrder> buys = new List<AuctionOrder>();
            List<AuctionOrder> sells = new List<AuctionOrder>();
            for (int i = 0; i < orders.Count; i++)
            {
                AuctionOrder order = orders[i];
                if (!IsActive(order))
                {
                    continue;
                }

                double effective = EffectivePrice(order, limitUp, limitDown);
                if (order.Side == AuctionSide.Buy)
                {
                    if (effective <= 0d || effective >= openingPrice - kPriceEpsilon)
                    {
                        buys.Add(order);
                    }
                }
                else
                {
                    if (effective <= 0d || effective <= openingPrice + kPriceEpsilon)
                    {
                        sells.Add(order);
                    }
                }
            }

            SortBuys(buys);
            SortSells(sells);

            int buyTotal = 0;
            for (int i = 0; i < buys.Count; i++)
            {
                buyTotal += Remaining(buys[i]);
            }

            int sellTotal = 0;
            for (int i = 0; i < sells.Count; i++)
            {
                sellTotal += Remaining(sells[i]);
            }

            int matched = Math.Min(buyTotal, sellTotal);
            match.MatchedVolume = matched;

            Allocate(buys, matched, openingPrice, match);
            Allocate(sells, matched, openingPrice, match);

            // 未匹配量（供封单交接 / 界面显示）：可成交总量 − 已成交量。
            // ⚠️ 这里**不能**用 Allocate 之后的 Remaining()：成交落地（写 FilledQuantity）在
            // ExchangeStore 里、此时还没发生，读 Remaining() 会得到"未扣减"的全量 ⇒ 未匹配量偏大。
            match.UnmatchedBuyVolume = buyTotal - matched;
            match.UnmatchedSellVolume = sellTotal - matched;
            return match;
        }

        private static void Allocate(
            List<AuctionOrder> orders,
            int matched,
            double price,
            AuctionMatch match)
        {
            int left = matched;
            for (int i = 0; i < orders.Count && left > 0; i++)
            {
                int take = Math.Min(left, Remaining(orders[i]));
                if (take <= 0)
                {
                    continue;
                }

                AuctionAllocation allocation = new AuctionAllocation();
                allocation.Order = orders[i];
                allocation.Quantity = take;
                allocation.Price = price;
                match.Allocations.Add(allocation);
                left -= take;
            }
        }

        private static void SortBuys(List<AuctionOrder> orders)
        {
            // 价格优先（买：高者先）→ 时间优先（先挂先成）。插入排序：挂单簿规模很小。
            for (int i = 1; i < orders.Count; i++)
            {
                AuctionOrder current = orders[i];
                int j = i - 1;
                while (j >= 0 && CompareBuy(orders[j], current) > 0)
                {
                    orders[j + 1] = orders[j];
                    j -= 1;
                }

                orders[j + 1] = current;
            }
        }

        private static int CompareBuy(AuctionOrder left, AuctionOrder right)
        {
            if (left.Price > right.Price + kPriceEpsilon)
            {
                return -1;
            }

            if (left.Price < right.Price - kPriceEpsilon)
            {
                return 1;
            }

            return left.Seq.CompareTo(right.Seq);
        }

        private static void SortSells(List<AuctionOrder> orders)
        {
            for (int i = 1; i < orders.Count; i++)
            {
                AuctionOrder current = orders[i];
                int j = i - 1;
                while (j >= 0 && CompareSell(orders[j], current) > 0)
                {
                    orders[j + 1] = orders[j];
                    j -= 1;
                }

                orders[j + 1] = current;
            }
        }

        private static int CompareSell(AuctionOrder left, AuctionOrder right)
        {
            if (left.Price < right.Price - kPriceEpsilon)
            {
                return -1;
            }

            if (left.Price > right.Price + kPriceEpsilon)
            {
                return 1;
            }

            return left.Seq.CompareTo(right.Seq);
        }

        /// <summary>夹取工具（NaN 走下限，避免把 NaN 写进价格）。</summary>
        public static double Clamp(double value, double minimum, double maximum)
        {
            if (double.IsNaN(value))
            {
                return minimum;
            }

            if (value < minimum)
            {
                return minimum;
            }

            if (value > maximum)
            {
                return maximum;
            }

            return value;
        }
    }

    /// <summary>
    /// 集合竞价阶段（每游戏日的时序，设计 §一）。
    /// ⚠️ 与 <see cref="TradingSessionRules.StateTrading"/> 等**下单闸门状态**是两套口径：
    /// 闸门说的是"能不能交易"，本枚举说的是"处在集合竞价的哪一段"。
    /// </summary>
    public static class AuctionPhase
    {
        /// <summary>未启用（**只表示"未连接时钟"**；v0.5.5 起"周末休市"不再产生 None）。</summary>
        public const int None = 0;

        /// <summary>隔夜挂单（15:00–次日 09:15）。</summary>
        public const int Overnight = 1;

        /// <summary>集合竞价 · 可撤单（09:15–09:20）。</summary>
        public const int Cancelable = 2;

        /// <summary>集合竞价 · 不可撤单（09:20–09:25）。</summary>
        public const int Frozen = 3;

        /// <summary>集合竞价 · 静默（09:25–09:30）。</summary>
        public const int Silent = 4;

        /// <summary>连续竞价（09:30–15:00）。</summary>
        public const int Continuous = 5;
    }

    /// <summary>
    /// 一笔集合竞价订单 / 隔夜挂单（设计文档 §三）。
    ///
    /// **两者同一个结构**：隔夜挂单只是 <see cref="IsOvernight"/> = true 的集合竞价订单，
    /// 次日 09:15 起自动进入集合竞价队列，09:20 前可撤，09:30 参与开盘撮合。
    ///
    /// 真实队列，不是 UI 装饰：玩家挂单会冻结保证金（<see cref="FrozenMargin"/>，
    /// 与 `PlaceOrder` 冻结资金同一口径）；市民挂单从市民可用额度扣，不足即拒。
    /// </summary>
    [Serializable]
    public sealed class AuctionOrder
    {
        /// <summary>订单 id（玩家可凭它撤单）。</summary>
        public string Id;

        /// <summary>标的 id。</summary>
        public string AssetId;

        /// <summary>标的代码（界面显示用，避免每帧回查行情表）。</summary>
        public string Symbol;

        public AuctionSide Side;

        public AuctionOwner Owner;

        /// <summary>
        /// 本单的**意图**（开仓 / 平仓），见 <see cref="AuctionIntent"/>。
        ///
        /// 旧存档没有这个字段 ⇒ 反序列化得 0 = <see cref="AuctionIntent.Open"/>，
        /// 与旧行为逐位一致（旧单全部是开仓单），因此读旧档不需要任何迁移。
        /// </summary>
        public AuctionIntent Intent;

        /// <summary>
        /// 平仓单指向的**持仓 id**（`Position.Id`）。开仓单恒为空串。
        ///
        /// 为什么要 PositionId 而不是 "按 AssetId + Side 找仓"：同一标的同时可能有多、空
        /// 两笔持仓，且同方向也可能因为分批开仓而存在多笔；只有 id 能唯一确定
        /// "这一单平的是哪一笔"，冻结数量也才能算准（`AuctionBook.PendingCloseVolume`）。
        /// </summary>
        public string PositionId;

        /// <summary>
        /// 限价。**&lt;= 0 表示市价单**（只在 09:20 前允许，按 09:30 开盘价成交）。
        /// </summary>
        public double Price;

        /// <summary>委托数量。</summary>
        public int Quantity;

        /// <summary>已成交数量（开盘撮合 + 连续竞价期间逐笔累加）。</summary>
        public int FilledQuantity;

        /// <summary>挂单时刻（一天内的分钟数）。</summary>
        public int PlacedMinute;

        /// <summary>挂单所在的游戏日。</summary>
        public int PlacedDay;

        /// <summary>
        /// 可撤截止时刻（一天内的分钟数）—— **09:20 = 560**。
        /// 隔夜单的截止时刻落在**次日**的 09:20（同一个分钟数，跨日由阶段判定天然处理）。
        /// </summary>
        public int CancelableUntil;

        /// <summary>是否收盘后挂入的隔夜单（15:00 之后挂入 ⇒ true）。</summary>
        public bool IsOvernight;

        /// <summary>是否仍有效（撤单 / 全部成交 / 收盘失效后置 false）。</summary>
        public bool Active;

        /// <summary>
        /// 下单时**冻结**的保证金（玩家单）。与 `PlaceOrder` 同口径：
        /// 开仓名义 × 保证金率 ÷ 杠杆（+ 手续费），成交时解冻并按开盘价重新结算。
        /// </summary>
        public double FrozenMargin;

        /// <summary>下单价杠杆（玩家单；市民单恒为 1）。</summary>
        public double Leverage;

        /// <summary>撮合优先级的时间序号（越小越早，价格相同时先挂先成）。</summary>
        public int Seq;

        public AuctionOrder()
        {
            Id = string.Empty;
            AssetId = string.Empty;
            Symbol = string.Empty;
            Intent = AuctionIntent.Open;
            PositionId = string.Empty;
            Leverage = 1d;
            Active = true;
        }

        /// <summary>本单是不是**平仓单**（冻结持仓、成交走平仓通道）。</summary>
        public bool IsClose
        {
            get { return Intent == AuctionIntent.Close; }
        }

        public int RemainingQuantity
        {
            get { return AuctionRules.Remaining(this); }
        }
    }

    /// <summary>一次撮合里某笔订单的成交分配。</summary>
    public sealed class AuctionAllocation
    {
        public AuctionOrder Order;

        /// <summary>本次成交数量。</summary>
        public int Quantity;

        /// <summary>成交价（开盘撮合恒为开盘价）。</summary>
        public double Price;
    }

    /// <summary>开盘一次性撮合的结果（纯数据，供 `ExchangeStore` 落地成交）。</summary>
    public sealed class AuctionMatch
    {
        public double OpeningPrice;

        /// <summary>成交量（两边的分配量之和相等）。</summary>
        public int MatchedVolume;

        /// <summary>开盘价上未成交的买量（涨跌停时并入封单队列）。</summary>
        public int UnmatchedBuyVolume;

        /// <summary>开盘价上未成交的卖量。</summary>
        public int UnmatchedSellVolume;

        /// <summary>逐笔成交分配（买卖混合）。</summary>
        public List<AuctionAllocation> Allocations;

        public AuctionMatch()
        {
            Allocations = new List<AuctionAllocation>();
        }
    }

    /// <summary>
    /// 某标的的**虚拟盘口**（设计 §五 ②）。只给领域层与单测用，不进快照
    /// （快照用 4 个聚合键表达：虚拟价 / 虚拟量 / 未匹配量 / 不平衡度）。
    /// </summary>
    [Serializable]
    public sealed class AuctionQuoteView
    {
        public string AssetId;

        /// <summary>虚拟撮合价 = 若此刻开盘的成交价（<see cref="AuctionRules.ComputeOpeningPrice"/>）。</summary>
        public double VirtualPrice;

        /// <summary>虚拟成交量 = 该价位可撮合的数量。</summary>
        public double VirtualVolume;

        /// <summary>未匹配量 = 虚拟价上较重一侧的剩余量。</summary>
        public double UnmatchedVolume;

        /// <summary>买单总量（所有未撤买单）。</summary>
        public double BuyVolume;

        /// <summary>卖单总量（所有未撤卖单）。</summary>
        public double SellVolume;

        /// <summary>挂单簿不平衡度（−1..+1）。</summary>
        public double Imbalance;

        /// <summary>昨收（预期涨跌的分母）。</summary>
        public double PreviousClose;

        /// <summary>该标的的活动挂单笔数。</summary>
        public int OrderCount;

        public AuctionQuoteView()
        {
            AssetId = string.Empty;
        }
    }

    /// <summary>
    /// 挂单列表的一行（进快照，供界面渲染「挂单」页签与撤单按钮）。
    /// </summary>
    [Serializable]
    public sealed class AuctionOrderView
    {
        public string Id;
        public string AssetId;
        public string Symbol;

        /// <summary>`"buy"` / `"sell"`。</summary>
        public string Side;

        /// <summary>`"player"` / `"citizen"`。</summary>
        public string Owner;

        /// <summary>
        /// `"open"` / `"close"`（开仓 / 平仓意图）。旧版 C# 快照没有这个键 ⇒ 界面按 `"open"` 处理。
        /// </summary>
        public string Intent;

        public double Price;
        public int Quantity;
        public int FilledQuantity;

        /// <summary>当前是否可撤（由**本 tick 的时钟**判定，界面不得自算）。</summary>
        public bool Cancelable;

        /// <summary>是否隔夜挂单（界面单独一栏）。</summary>
        public bool IsOvernight;

        public AuctionOrderView()
        {
            Id = string.Empty;
            AssetId = string.Empty;
            Symbol = string.Empty;
            Side = "buy";
            Owner = "player";
            Intent = "open";
        }
    }
}
