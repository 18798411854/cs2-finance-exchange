using Game.City;
using Game.Simulation;
using System;
using Unity.Entities;

namespace FinanceExchange.ExchangeExtension
{
    /// <summary>
    /// 城市财政（<c>Game.City.PlayerMoney</c>）写入桥。
    ///
    /// **口径与主模组 <c>src\Game\PlayerMoneyBridge.cs</c> 完全一致**（逐行对齐）：
    /// <list type="number">
    /// <item><description>金额是 <c>Int32</c>，小数部分用**累加余数**处理，
    /// 反复调用不会因为逐次截断而丢钱；</description></item>
    /// <item><description>沙盒/无限资金模式（<c>m_Unlimited</c>）下 <c>Add</c> 不会真正改变余额，
    /// 因此调用方必须用它来判断"要不要标记为已入账"；本模组的口径是
    /// **沙盒下只扣市民、不加财政，但照常记录没收金额**（契约 §5.4）。</description></item>
    /// </list>
    /// </summary>
    internal static class PlayerMoneyBridge
    {
        /// <summary>小数部分的累加余数（跨调用保留）。</summary>
        private static double s_Remainder;

        /// <summary>读当前财政余额；城市实体缺失时返回 0。</summary>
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

        /// <summary>
        /// 把 <paramref name="delta"/> 加到财政上（可为负）。
        /// 返回 false 表示城市实体缺失或组件不存在（调用方据此提示"未入账"）。
        /// </summary>
        public static bool ApplyDelta(EntityManager entityManager, CitySystem citySystem, double delta)
        {
            if (citySystem == null || Math.Abs(delta) < 0.000001d)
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

            Entity city = citySystem.City;
            if (city == Entity.Null || !entityManager.HasComponent<PlayerMoney>(city))
            {
                return false;
            }

            PlayerMoney money = entityManager.GetComponentData<PlayerMoney>(city);

            // 沙盒无限资金模式下 Add/Subtract 不会真正改变余额，
            // 但仍然返回 true —— 调用方必须自己用 IsUnlimited 判断是否算"已入账"。
            if (money.m_Unlimited)
            {
                return true;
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

            entityManager.SetComponentData(city, money);
            return true;
        }

        /// <summary>是否处于沙盒/无限资金模式。</summary>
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

        /// <summary>清空余数（新建城市时调用，避免上一个城市的零头泄漏过来）。</summary>
        public static void ResetRemainder()
        {
            s_Remainder = 0d;
        }
    }
}
