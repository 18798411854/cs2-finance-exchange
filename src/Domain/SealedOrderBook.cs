using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 封单持有人（`SEALED-ORDER-DESIGN.md` §二）。
    ///
    /// 刻意**不复用** `AuctionOwner` / `AuctionSide`：集合竞价线与封单线是两条独立的
    /// 设计（前者管盘前排队与开盘撮合，后者管涨跌停板上的「排不上队的量」），
    /// 共用枚举会让两条线在序列化 / 语义上互相牵扯。两个三行枚举换来两条线解耦，划算。
    /// </summary>
    public enum SealedOwner
    {
        /// <summary>市民（聚合模拟，没有逐人账户）。</summary>
        Citizen = 0,

        /// <summary>玩家（真实资金，进队列时冻结保证金）。</summary>
        Player = 1
    }

    /// <summary>封单方向：买单（涨停排队）/ 卖单（跌停排队）。</summary>
    public enum SealedSide
    {
        /// <summary>涨停方向的封单（买一排队）。</summary>
        Buy = 0,

        /// <summary>跌停方向的封单（卖一排队）。</summary>
        Sell = 1
    }

    /// <summary>
    /// 一笔**真实存在**的封单条目（设计 §二「订单真实存在」）。
    ///
    /// 它不是计数器：队列里的每一条都有持有人、方向、剩余股数、挂单价、挂单日，
    /// 因此可以按**时间优先**逐笔成交、逐笔撤单、逐笔归还冻结资金 / 持仓。
    /// </summary>
    [Serializable]
    public sealed class SealedOrder
    {
        /// <summary>队列内唯一 id（`S1` / `S2` …；撤单入口与诊断用）。</summary>
        public string Id;

        /// <summary>标的 id。</summary>
        public string AssetId;

        /// <summary>标的代码（诊断 / 界面文案用，避免每处回查标的）。</summary>
        public string Symbol;

        /// <summary>持有人：市民 / 玩家。</summary>
        public SealedOwner Owner;

        /// <summary>方向：买 / 卖。</summary>
        public SealedSide Side;

        /// <summary>**剩余**未成交股数（成交 / 部分成交后递减，归零即出队）。</summary>
        public int Quantity;

        /// <summary>挂单价 = 进队列那一刻的涨停价 / 跌停价（设计 §二）。</summary>
        public double Price;

        /// <summary>进队列的游戏日（跨日清理 + 存档还原用）。</summary>
        public int PlacedDay;

        /// <summary>时间优先序号（全局单调递增，越小越先成交；读档时按数组顺序重编）。</summary>
        public int Seq;

        /// <summary>
        /// 玩家封单冻结的金额（= 保证金 + 手续费，与 `PlaceOrder` 同一算式）。
        /// 市民封单恒为 0（市民扣的是**额度**，不是真实资金）。
        /// </summary>
        public double FrozenAmount;

        /// <summary>挂单时的杠杆（成交复用同一条开仓通道，需要它）。</summary>
        public double Leverage = 1d;

        /// <summary>挂单时的合约乘数（成交名义额 / 估值口径）。</summary>
        public double Multiplier = 1d;

        public SealedOrder Clone()
        {
            return (SealedOrder)MemberwiseClone();
        }
    }

    /// <summary>
    /// 一笔**玩家自己的**封单（快照数组元素，供界面「撤单」按钮定位到具体一笔）。
    ///
    /// 为什么需要它（事故）：界面原本只有每标的的**聚合**封单量 + 市民占比，
    /// 根本没有 orderId ⇒ 玩家挂了封单之后界面不知道该撤哪一笔，
    /// 表现为"下了涨跌停封单就撤不掉"。
    ///
    /// 只暴露玩家（<see cref="SealedOwner.Player"/>）：市民封单是聚合模拟，
    /// 领域层不接受玩家撤单，列出来也只会得到一次拒绝。
    /// </summary>
    [Serializable]
    public sealed class SealedOrderView
    {
        /// <summary>队列内唯一 id（撤单入口的入参）。</summary>
        public string OrderId;

        public string AssetId;

        public string Symbol;

        /// <summary>`"buy"` = 涨停排队买 / `"sell"` = 跌停排队卖。</summary>
        public string Side;

        /// <summary>剩余未成交股数（== <see cref="SealedOrder.Quantity"/>）。</summary>
        public int Quantity;

        /// <summary>挂单价（= 挂单那一刻的涨停价 / 跌停价）。</summary>
        public double Price;

        /// <summary>在**本方向队列**里的排队位置（1 = 队首，时间优先；市民也占位）。</summary>
        public int QueuePosition;

        /// <summary>进队列的游戏日（跨日保留提示用）。</summary>
        public int PlacedDay;

        /// <summary>当前是否可撤（由本 tick 的时钟判定：09:20–09:30 为 false）。</summary>
        public bool Cancelable;

        public SealedOrderView()
        {
            OrderId = string.Empty;
            AssetId = string.Empty;
            Symbol = string.Empty;
            Side = "buy";
        }
    }

    /// <summary>
    /// 封单的**纯规则**（不碰任何资金 / 持仓 / 行情状态）。
    ///
    /// 分工与 `AuctionRules` + `AuctionBook` 一致：本类只回答「合计多少、限额多少、是否过期、
    /// 时间优先顺序」，真正的冻结 / 解冻 / 成交都在 `ExchangeStore`（那里才有钱包与引擎）。
    /// 保持无依赖 ⇒ 单测可以只测规则，不必造一整个市场。
    /// </summary>
    public static class SealedOrderRules
    {
        /// <summary>
        /// 封单最长挂单天数（设计 §三 ④：默认 3 天，超过自动撤单并归还资金 / 持仓）。
        /// 超过它的**含义**：`当天 - PlacedDay > MaxSealedDays` ⇒ 过期。
        /// </summary>
        public const int kDefaultMaxSealedDays = 3;

        /// <summary>
        /// 每日撮合上限占封单剩余量的比例（设计 §三 ③「每日限额，避免一次性放完」）。
        /// 25% 是产品口径：4 天左右自然消化完，且绝不会一次性把板上的量全放掉。
        /// </summary>
        public const double kDefaultDailyMatchFraction = 0.25d;

        /// <summary>剩余股数（负数 / null 一律按 0，避免脏存档把合计算成负数）。</summary>
        public static int Remaining(SealedOrder order)
        {
            if (order == null || order.Quantity <= 0)
            {
                return 0;
            }

            return order.Quantity;
        }

        /// <summary>
        /// 当天的撮合限额：`ceil(剩余量 × fraction)`，至少 1 股、绝不超过剩余量。
        /// 剩余量为 0 ⇒ 返回 0（不撮合）。
        /// </summary>
        public static int DailyMatchLimit(int sealedVolume)
        {
            return DailyMatchLimit(sealedVolume, kDefaultDailyMatchFraction);
        }

        /// <summary>同 <see cref="DailyMatchLimit(int)"/>，比例可覆盖（诊断 / 单测用）。</summary>
        public static int DailyMatchLimit(int sealedVolume, double fraction)
        {
            if (sealedVolume <= 0)
            {
                return 0;
            }

            double ratio = fraction > 0d && fraction <= 1d ? fraction : kDefaultDailyMatchFraction;
            int limit = (int)Math.Ceiling(sealedVolume * ratio);
            if (limit < 1)
            {
                limit = 1;
            }

            if (limit > sealedVolume)
            {
                limit = sealedVolume;
            }

            return limit;
        }

        /// <summary>是否已超过最长挂单天数（`当天 - PlacedDay &gt; maxDays`）。</summary>
        public static bool IsExpired(SealedOrder order, int dayIndex, int maxDays)
        {
            if (order == null)
            {
                return false;
            }

            int limit = maxDays < 1 ? 1 : maxDays;
            return dayIndex - order.PlacedDay > limit;
        }

        /// <summary>队列剩余股数合计。</summary>
        public static int TotalVolume(List<SealedOrder> orders)
        {
            int total = 0;
            if (orders == null)
            {
                return total;
            }

            for (int i = 0; i < orders.Count; i++)
            {
                total += Remaining(orders[i]);
            }

            return total;
        }

        /// <summary>某个持有人的剩余股数合计（守恒断言：市民 + 玩家 == 合计）。</summary>
        public static int OwnerVolume(List<SealedOrder> orders, SealedOwner owner)
        {
            int total = 0;
            if (orders == null)
            {
                return total;
            }

            for (int i = 0; i < orders.Count; i++)
            {
                SealedOrder order = orders[i];
                if (order == null || order.Owner != owner)
                {
                    continue;
                }

                total += Remaining(order);
            }

            return total;
        }

        /// <summary>队列**名义额**合计（按挂单价 × 乘数，即这块封单压住了多少市值）。</summary>
        public static double TotalNotional(List<SealedOrder> orders)
        {
            return Notional(orders, null);
        }

        /// <summary>
        /// **某个持有人**的封单名义额合计（市民额度校验专用：只算市民自己占的额度，
        /// 玩家封单不能挤占市民额度，否则"玩家挂得越多、市民越挂不进来"）。
        /// </summary>
        public static double OwnerNotional(List<SealedOrder> orders, SealedOwner owner)
        {
            return Notional(orders, (SealedOwner?)owner);
        }

        private static double Notional(List<SealedOrder> orders, SealedOwner? owner)
        {
            double total = 0d;
            if (orders == null)
            {
                return total;
            }

            for (int i = 0; i < orders.Count; i++)
            {
                SealedOrder order = orders[i];
                if (order == null)
                {
                    continue;
                }

                if (owner.HasValue && order.Owner != owner.Value)
                {
                    continue;
                }

                double price = order.Price > 0d ? order.Price : 0d;
                double multiplier = order.Multiplier > 0d ? order.Multiplier : 1d;
                total += price * Remaining(order) * multiplier;
            }

            return total;
        }

        /// <summary>玩家封单冻结金额合计（账户字段的唯一事实来源）。</summary>
        public static double PlayerFrozenTotal(IList<MarketAsset> assets)
        {
            double total = 0d;
            if (assets == null)
            {
                return total;
            }

            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null)
                {
                    continue;
                }

                total += PlayerFrozenTotal(asset.SealedBuyOrders);
                total += PlayerFrozenTotal(asset.SealedSellOrders);
            }

            return total;
        }

        /// <summary>单个队列里的玩家冻结金额合计。</summary>
        public static double PlayerFrozenTotal(List<SealedOrder> orders)
        {
            double total = 0d;
            if (orders == null)
            {
                return total;
            }

            for (int i = 0; i < orders.Count; i++)
            {
                SealedOrder order = orders[i];
                if (order == null || order.Owner != SealedOwner.Player)
                {
                    continue;
                }

                total += order.FrozenAmount > 0d ? order.FrozenAmount : 0d;
            }

            return total;
        }

        /// <summary>
        /// 把队列合计**回写**到标的上的 7 个缓存字段（设计 §二）。
        ///
        /// 为什么是"回写"而不是"入队时累加"：撤单 / 部分成交 / 过期 / 切自由市场 / 读档
        /// 都会整体改变队列，增量记账在这种多入口下迟早对不上（与集合竞价冻结同一教训）。
        /// 因此**队列永远是唯一事实来源**，这 7 个字段只是缓存（断言⑧核对的就是它们）。
        /// </summary>
        public static void Refresh(MarketAsset asset)
        {
            if (asset == null)
            {
                return;
            }

            if (asset.SealedBuyOrders == null)
            {
                asset.SealedBuyOrders = new List<SealedOrder>();
            }

            if (asset.SealedSellOrders == null)
            {
                asset.SealedSellOrders = new List<SealedOrder>();
            }

            int buyCitizen = OwnerVolume(asset.SealedBuyOrders, SealedOwner.Citizen);
            int buyPlayer = OwnerVolume(asset.SealedBuyOrders, SealedOwner.Player);
            int sellCitizen = OwnerVolume(asset.SealedSellOrders, SealedOwner.Citizen);
            int sellPlayer = OwnerVolume(asset.SealedSellOrders, SealedOwner.Player);
            asset.SealedBuyCitizen = buyCitizen;
            asset.SealedBuyPlayer = buyPlayer;
            asset.SealedSellCitizen = sellCitizen;
            asset.SealedSellPlayer = sellPlayer;
            asset.SealedBuyVolume = buyCitizen + buyPlayer;
            asset.SealedSellVolume = sellCitizen + sellPlayer;
            asset.SealedDay = EarliestPlacedDay(asset);
        }

        /// <summary>清空某标的的两个队列（切自由市场 / ResetAll 用）。</summary>
        public static void Clear(MarketAsset asset)
        {
            if (asset == null)
            {
                return;
            }

            if (asset.SealedBuyOrders != null)
            {
                asset.SealedBuyOrders.Clear();
            }

            if (asset.SealedSellOrders != null)
            {
                asset.SealedSellOrders.Clear();
            }

            Refresh(asset);
        }

        /// <summary>
        /// 时间优先副本：按 `Seq` 升序（读档 / 同一天内多次入队都保证顺序稳定）。
        /// 返回**引用副本**（元素仍是队列里那一笔），调用方按它逐笔成交即可。
        /// </summary>
        public static List<SealedOrder> TimeOrder(List<SealedOrder> orders)
        {
            List<SealedOrder> copy = new List<SealedOrder>();
            if (orders == null)
            {
                return copy;
            }

            for (int i = 0; i < orders.Count; i++)
            {
                if (orders[i] != null)
                {
                    copy.Add(orders[i]);
                }
            }

            copy.Sort(CompareBySeq);
            return copy;
        }

        /// <summary>深拷贝（导出存档用：存档对象与运行态不共享引用）。</summary>
        public static List<SealedOrder> Clone(List<SealedOrder> orders)
        {
            List<SealedOrder> copy = new List<SealedOrder>();
            if (orders == null)
            {
                return copy;
            }

            for (int i = 0; i < orders.Count; i++)
            {
                SealedOrder order = orders[i];
                if (order == null)
                {
                    continue;
                }

                copy.Add(order.Clone());
            }

            return copy;
        }

        private static int CompareBySeq(SealedOrder left, SealedOrder right)
        {
            if (left == null)
            {
                return right == null ? 0 : 1;
            }

            if (right == null)
            {
                return -1;
            }

            return left.Seq.CompareTo(right.Seq);
        }

        private static int EarliestPlacedDay(MarketAsset asset)
        {
            int earliest = -1;
            earliest = Earliest(earliest, asset.SealedBuyOrders);
            return Earliest(earliest, asset.SealedSellOrders);
        }

        private static int Earliest(int current, List<SealedOrder> orders)
        {
            if (orders == null)
            {
                return current;
            }

            for (int i = 0; i < orders.Count; i++)
            {
                SealedOrder order = orders[i];
                if (order == null || order.Quantity <= 0)
                {
                    continue;
                }

                if (current < 0 || order.PlacedDay < current)
                {
                    current = order.PlacedDay;
                }
            }

            return current;
        }
    }
}
