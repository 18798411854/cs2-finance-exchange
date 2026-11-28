using Game.City;
using Game.Simulation;
using System;
using Unity.Entities;

namespace FinanceExchange
{
    internal static class PlayerMoneyBridge
    {
        private static double s_Remainder;

        public static long GetMoney(EntityManager entityManager, CitySystem citySystem)
        {
            if (citySystem == null)
            {
                return 0L;
            }

            Entity city = citySystem.City;
            if (city == Entity.Null || !entityManager.HasComponent<PlayerMoney>(city))
            {
                return 0L;
            }

            return entityManager.GetComponentData<PlayerMoney>(city).money;
        }

        public static bool ApplyDelta(EntityManager entityManager, CitySystem citySystem, double delta)
        {
            if (citySystem == null || Math.Abs(delta) < 0.000001d)
            {
                return false;
            }

            // A009 审查（P1）：城市实体校验**必须先于**余数累计。
            // 旧实现先把整数额从 s_Remainder 里剥掉、再发现实体不可用 return false ——
            // whole 既没写给城市、也没滚回余数，读档刚进城 / 世界重载窗口的一笔回款
            // 就这样凭空蒸发。不可用就整笔拒绝（余数不动），下次调用仍带完整金额。
            Entity city = citySystem.City;
            if (city == Entity.Null || !entityManager.HasComponent<PlayerMoney>(city))
            {
                return false;
            }

            double accumulated = delta + s_Remainder;
            long whole = (long)Math.Truncate(accumulated);
            s_Remainder = accumulated - whole;

            if (whole == 0)
            {
                return true;
            }

            PlayerMoney money = entityManager.GetComponentData<PlayerMoney>(city);
            if (money.m_Unlimited)
            {
                return true;
            }

            // 拆账（契约「拆账」）：钱包只保留到软上限 190 亿，超出部分转入交易所账户；
            // 支出不足时自动从交易所账户赎回补足。交易所账户为 0 且钱包够付时
            // PlanPlayerWalletTransfer 恒等返回 whole ⇒ 既有行为完全不变。
            long reserveDelta = 0L;
            long walletDelta = FinanceExchange.Domain.ExchangeStore.PlanPlayerWalletTransfer(
                money.money,
                whole,
                out reserveDelta);
            WriteWalletDelta(ref money, walletDelta);
            entityManager.SetComponentData(city, money);
            FinanceExchange.Domain.ExchangeStore.CommitPlayerWalletTransfer(reserveDelta);
            return true;
        }

        /// <summary>
        /// 拆账兜底（每个行情 tick 调用一次，幂等）：
        /// - 钱包超过软上限 190 亿 ⇒ 把超出部分转入交易所账户（覆盖游戏本体的收入与旧档里已经顶到
        ///   200 亿的钱包，否则下一次入账仍会被游戏吃掉）；
        /// - 钱包为负（被游戏本体的维护费 / 预算扣穿）且交易所账户有钱 ⇒ 赎回补足到 0。
        /// 无限资金模式（沙盒）下不做任何搬运；没有城市实体时同样原样返回。
        /// </summary>
        /// <returns>实际搬运额：正 = 转入交易所账户，负 = 从交易所账户赎回；0 = 未搬运。</returns>
        public static long MaintainExchangeSplit(EntityManager entityManager, CitySystem citySystem)
        {
            if (citySystem == null)
            {
                return 0L;
            }

            Entity city = citySystem.City;
            if (city == Entity.Null || !entityManager.HasComponent<PlayerMoney>(city))
            {
                return 0L;
            }

            PlayerMoney money = entityManager.GetComponentData<PlayerMoney>(city);
            if (money.m_Unlimited)
            {
                return 0L;
            }

            long softCap = FinanceExchange.Domain.WalletLedger.SoftCap;
            long wallet = money.money;
            if (wallet > softCap)
            {
                long excess = wallet - softCap;
                WriteWalletDelta(ref money, -excess);
                entityManager.SetComponentData(city, money);
                FinanceExchange.Domain.ExchangeStore.CommitPlayerWalletTransfer(excess);
                return excess;
            }

            if (wallet < 0L)
            {
                long reserve = FinanceExchange.Domain.ExchangeStore.ExchangeAccountReserve;
                if (reserve <= 0L)
                {
                    return 0L;
                }

                long deficit = wallet == long.MinValue ? long.MaxValue : -wallet;
                long redeem = deficit < reserve ? deficit : reserve;
                WriteWalletDelta(ref money, redeem);
                entityManager.SetComponentData(city, money);
                FinanceExchange.Domain.ExchangeStore.CommitPlayerWalletTransfer(-redeem);
                return -redeem;
            }

            return 0L;
        }

        /// <summary>把增量按 int 分块写入 <paramref name="money"/>（不负责 SetComponentData）。</summary>
        private static void WriteWalletDelta(ref PlayerMoney money, long whole)
        {
            if (whole == 0L)
            {
                return;
            }

            // Contract 27 v1.2: PlayerMoney.money is READ-ONLY and Add/Subtract take an int, so apply the
            // delta through the shared, unit-tested chunking helper.
            foreach (long chunk in FinanceExchange.Domain.MoneyChunking.Chunks(whole))
            {
                if (chunk > 0L)
                {
                    money.Add((int)chunk);
                }
                else
                {
                    money.Subtract((int)(-chunk));
                }
            }
        }

        /// <summary>
        /// 是否处于沙盒/无限资金模式。
        /// 该模式下 Add/Subtract 不会真正改变余额，但 ApplyDelta 仍会返回 true，
        /// 因此调用方必须用它来避免"标记为已结算但钱没到账"从而永久丢失盈亏。
        /// </summary>
        public static bool IsUnlimited(EntityManager entityManager, CitySystem citySystem)
        {
            if (citySystem == null)
            {
                return false;
            }

            Entity city = citySystem.City;
            if (city == Entity.Null || !entityManager.HasComponent<PlayerMoney>(city))
            {
                return false;
            }

            return entityManager.GetComponentData<PlayerMoney>(city).m_Unlimited;
        }

        public static void ResetRemainder()
        {
            s_Remainder = 0d;
        }
    }
}
