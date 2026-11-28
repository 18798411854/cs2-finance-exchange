using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 集合竞价 / 隔夜挂单的**真实队列**（设计文档 §三 / §八「订单必须真实存在」）。
    ///
    /// 只负责「排队」这件事：入队、撤单、按标的分组、收盘失效、序号分配。
    /// **不做**任何资金 / 持仓 / 成交处理 —— 那些在 `ExchangeStore` 里，
    /// 因为冻结保证金要走 `TradingEngine`、市民额度要走行情表，本类刻意保持无依赖。
    /// </summary>
    public sealed class AuctionBook
    {
        private readonly List<AuctionOrder> m_Orders = new List<AuctionOrder>();
        private int m_NextId = 1;
        private int m_NextSeq = 1;

        /// <summary>全部订单（含已失效但尚未清理的，调用方用 <see cref="AuctionRules.IsActive"/> 过滤）。</summary>
        public IList<AuctionOrder> Orders
        {
            get { return m_Orders.AsReadOnly(); }
        }

        /// <summary>活动挂单笔数。</summary>
        public int ActiveCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < m_Orders.Count; i++)
                {
                    if (AuctionRules.IsActive(m_Orders[i]))
                    {
                        count += 1;
                    }
                }

                return count;
            }
        }

        /// <summary>活动挂单里的**隔夜挂单**笔数（快照键 `overnightOrderCount` 的数据源）。</summary>
        public int OvernightActiveCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < m_Orders.Count; i++)
                {
                    AuctionOrder order = m_Orders[i];
                    if (AuctionRules.IsActive(order) && order.IsOvernight)
                    {
                        count += 1;
                    }
                }

                return count;
            }
        }

        /// <summary>清空队列（换城 / ResetAll）。</summary>
        public void Reset()
        {
            m_Orders.Clear();
            m_NextId = 1;
            m_NextSeq = 1;
        }

        /// <summary>入队（返回分配好 id / 序号的那一笔，调用方持有引用即可读回成交结果）。</summary>
        public AuctionOrder Add(
            string assetId,
            string symbol,
            AuctionSide side,
            AuctionOwner owner,
            double price,
            int quantity,
            int placedMinute,
            int placedDay,
            int cancelableUntil,
            bool isOvernight,
            double frozenMargin,
            double leverage)
        {
            AuctionOrder order = new AuctionOrder();
            order.Id = "A" + m_NextId.ToString();
            m_NextId += 1;
            order.AssetId = assetId;
            order.Symbol = symbol;
            order.Side = side;
            order.Owner = owner;
            order.Price = price;
            order.Quantity = quantity;
            order.FilledQuantity = 0;
            order.PlacedMinute = placedMinute;
            order.PlacedDay = placedDay;
            order.CancelableUntil = cancelableUntil;
            order.IsOvernight = isOvernight;
            order.Active = true;
            order.FrozenMargin = frozenMargin;
            order.Leverage = leverage <= 0d ? 1d : leverage;
            order.Seq = m_NextSeq;
            m_NextSeq += 1;
            m_Orders.Add(order);
            return order;
        }

        /// <summary>按 id 找订单（找不到返回 null）。</summary>
        public AuctionOrder Find(string orderId)
        {
            if (string.IsNullOrEmpty(orderId))
            {
                return null;
            }

            for (int i = 0; i < m_Orders.Count; i++)
            {
                if (string.Equals(m_Orders[i].Id, orderId, StringComparison.OrdinalIgnoreCase))
                {
                    return m_Orders[i];
                }
            }

            return null;
        }

        /// <summary>把一笔订单标记为失效并从队列移除（撤单 / 全部成交 / 收盘失效共用）。</summary>
        public bool Remove(string orderId)
        {
            AuctionOrder order = Find(orderId);
            if (order == null)
            {
                return false;
            }

            order.Active = false;
            m_Orders.Remove(order);
            return true;
        }

        /// <summary>某标的的活动订单（新列表，调用方可自由排序）。</summary>
        public List<AuctionOrder> ActiveFor(string assetId)
        {
            return AuctionRules.OrdersFor(m_Orders, assetId);
        }

        /// <summary>活动订单涉及的全部标的 id（去重，按首次出现的顺序）。</summary>
        public List<string> ActiveAssetIds()
        {
            List<string> ids = new List<string>();
            for (int i = 0; i < m_Orders.Count; i++)
            {
                AuctionOrder order = m_Orders[i];
                if (!AuctionRules.IsActive(order) || string.IsNullOrEmpty(order.AssetId))
                {
                    continue;
                }

                bool seen = false;
                for (int j = 0; j < ids.Count; j++)
                {
                    if (string.Equals(ids[j], order.AssetId, StringComparison.OrdinalIgnoreCase))
                    {
                        seen = true;
                        break;
                    }
                }

                if (!seen)
                {
                    ids.Add(order.AssetId);
                }
            }

            return ids;
        }

        /// <summary>
        /// 收盘失效：清掉**非隔夜**的剩余挂单（A 股「限价单当日有效」，收盘未成交即失效）。
        /// 返回被清掉的笔数。
        /// </summary>
        public int ExpireDayOrders()
        {
            int expired = 0;
            for (int i = m_Orders.Count - 1; i >= 0; i--)
            {
                AuctionOrder order = m_Orders[i];
                if (order.IsOvernight)
                {
                    continue;
                }

                if (!AuctionRules.IsActive(order))
                {
                    m_Orders.RemoveAt(i);
                    continue;
                }

                order.Active = false;
                m_Orders.RemoveAt(i);
                expired += 1;
            }

            return expired;
        }

        /// <summary>删掉已失效 / 已全部成交的订单（开盘撮合结束后整理队列）。</summary>
        public int PruneInactive()
        {
            int removed = 0;
            for (int i = m_Orders.Count - 1; i >= 0; i--)
            {
                if (AuctionRules.IsActive(m_Orders[i]))
                {
                    continue;
                }

                m_Orders.RemoveAt(i);
                removed += 1;
            }

            return removed;
        }

        /// <summary>玩家买单已冻结的保证金合计（服务端权威值，用于与账户字段对账）。</summary>
        public double PlayerFrozenMarginTotal()
        {
            double total = 0d;
            for (int i = 0; i < m_Orders.Count; i++)
            {
                AuctionOrder order = m_Orders[i];
                if (!AuctionRules.IsActive(order) || order.Owner != AuctionOwner.Player)
                {
                    continue;
                }

                total += order.FrozenMargin;
            }

            return total;
        }

        /// <summary>
        /// 某笔持仓上**已被平仓竞价单冻结**的股数（= 这些单的未成交剩余量之和）。
        ///
        /// 唯一事实来源是队列本身（与 `PlayerFrozenMarginTotal` 同一做法）：
        /// 挂单 +1、成交 -N、撤单 / 失效 / 收盘过期自然归零，都不需要第二个计数器，
        /// 因此不可能出现"撤了单持仓还冻着"或"两份账对不上"。
        /// </summary>
        public int PendingCloseVolume(string positionId)
        {
            if (string.IsNullOrEmpty(positionId))
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < m_Orders.Count; i++)
            {
                AuctionOrder order = m_Orders[i];
                if (!AuctionRules.IsActive(order)
                    || order.Intent != AuctionIntent.Close
                    || !string.Equals(order.PositionId, positionId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                total += AuctionRules.Remaining(order);
            }

            return total;
        }

        /// <summary>某标的、某方向的**活动**剩余量（市民额度校验用）。</summary>
        public int RemainingVolume(string assetId, AuctionSide side)
        {
            int total = 0;
            for (int i = 0; i < m_Orders.Count; i++)
            {
                AuctionOrder order = m_Orders[i];
                if (!AuctionRules.IsActive(order)
                    || order.Side != side
                    || !string.Equals(order.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                total += AuctionRules.Remaining(order);
            }

            return total;
        }

        /// <summary>某标的、某方向的**活动**剩余名义额（按限价口径；市价单用参考价）。</summary>
        public double RemainingNotional(string assetId, AuctionSide side, double multiplier)
        {
            double scale = multiplier > 0d ? multiplier : 1d;
            double total = 0d;
            for (int i = 0; i < m_Orders.Count; i++)
            {
                AuctionOrder order = m_Orders[i];
                if (!AuctionRules.IsActive(order)
                    || order.Side != side
                    || !string.Equals(order.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                total += order.Price * AuctionRules.Remaining(order) * scale;
            }

            return total;
        }

        /// <summary>某标的、某方向、**某持有人**的活动剩余量（市民额度校验用：只算市民自己的挂单）。</summary>
        public int PendingOwnerVolume(string assetId, AuctionSide side, AuctionOwner owner)
        {
            int total = 0;
            for (int i = 0; i < m_Orders.Count; i++)
            {
                AuctionOrder order = m_Orders[i];
                if (!AuctionRules.IsActive(order)
                    || order.Side != side
                    || order.Owner != owner
                    || !string.Equals(order.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                total += AuctionRules.Remaining(order);
            }

            return total;
        }

        /// <summary>某标的、某方向、**某持有人**的活动剩余名义额（按限价口径）。</summary>
        public double PendingOwnerNotional(
            string assetId,
            AuctionSide side,
            AuctionOwner owner,
            double multiplier)
        {
            double scale = multiplier > 0d ? multiplier : 1d;
            double total = 0d;
            for (int i = 0; i < m_Orders.Count; i++)
            {
                AuctionOrder order = m_Orders[i];
                if (!AuctionRules.IsActive(order)
                    || order.Side != side
                    || order.Owner != owner
                    || !string.Equals(order.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                total += order.Price * AuctionRules.Remaining(order) * scale;
            }

            return total;
        }

        /// <summary>
        /// 存档往返：把订单原样灌回队列（读档路径，**不**重新校验额度 —— 那些额度在挂单当时
        /// 已经校验并冻结，重放校验会因价格变动而误删玩家的有效挂单）。
        /// </summary>
        public void Import(List<AuctionOrder> orders)
        {
            m_Orders.Clear();
            m_NextId = 1;
            m_NextSeq = 1;
            if (orders != null)
            {
                for (int i = 0; i < orders.Count; i++)
                {
                    AuctionOrder order = orders[i];
                    if (order == null || string.IsNullOrEmpty(order.AssetId))
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(order.Id))
                    {
                        order.Id = "A" + m_NextId.ToString();
                    }

                    order.Seq = m_NextSeq;
                    m_NextSeq += 1;
                    string numeric = order.Id.Length > 1 ? order.Id.Substring(1) : string.Empty;
                    int parsed;
                    if (int.TryParse(numeric, out parsed))
                    {
                        m_NextId = Math.Max(m_NextId, parsed + 1);
                    }
                    else
                    {
                        m_NextId += 1;
                    }

                    m_Orders.Add(order);
                }
            }
        }

        /// <summary>导出（深拷贝，存档对象与运行态不共享引用）。</summary>
        public List<AuctionOrder> Export()
        {
            List<AuctionOrder> copy = new List<AuctionOrder>();
            for (int i = 0; i < m_Orders.Count; i++)
            {
                AuctionOrder source = m_Orders[i];
                if (source == null)
                {
                    continue;
                }

                AuctionOrder clone = new AuctionOrder();
                clone.Id = source.Id;
                clone.AssetId = source.AssetId;
                clone.Symbol = source.Symbol;
                clone.Side = source.Side;
                clone.Owner = source.Owner;
                // 平仓单的意图与持仓引用必须一起存档：只存 Side 会把平仓单读成开仓单，
                // 读档后 09:30 撮合就会"平仓变开仓"（反向新开一笔仓）。
                clone.Intent = source.Intent;
                clone.PositionId = source.PositionId;
                clone.Price = source.Price;
                clone.Quantity = source.Quantity;
                clone.FilledQuantity = source.FilledQuantity;
                clone.PlacedMinute = source.PlacedMinute;
                clone.PlacedDay = source.PlacedDay;
                clone.CancelableUntil = source.CancelableUntil;
                clone.IsOvernight = source.IsOvernight;
                clone.Active = source.Active;
                clone.FrozenMargin = source.FrozenMargin;
                clone.Leverage = source.Leverage;
                clone.Seq = source.Seq;
                copy.Add(clone);
            }

            return copy;
        }
    }
}
