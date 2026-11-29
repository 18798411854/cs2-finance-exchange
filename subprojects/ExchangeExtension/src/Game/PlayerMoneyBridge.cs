using Game.City;
using Game.Simulation;
using System;
using Unity.Entities;

namespace ExchangeExtension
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

            // （A011 二轮，与主模组 A009 P1 同款修法）先校验城市实体，再消化余数：
            // 此前余数先截断、后查实体 —— 实体缺失时 return false，但整数部分已经
            // 从余数链里被扣掉（既没入账也不再保留），反复调用会把整数额偷偷吞掉。
            // 现在实体不可用 ⇒ 整笔 delta 原样退回、余数不动，等下一次调用重试。
            Entity city = citySystem.City;
            if (city == Entity.Null || !entityManager.HasComponent<PlayerMoney>(city))
            {
                return false;
            }

            double accumulated = delta + s_Remainder;
            int whole = (int)Math.Truncate(accumulated);
            s_Remainder = accumulated - whole;

            if (whole == 0)
            {
                return true;
            }

            PlayerMoney money = entityManager.GetComponentData<PlayerMoney>(city);

            // 沙盒无限资金模式下 Add/Subtract 不会真正改变余额，
            // 但仍然返回 true —— 调用方必须自己用 IsUnlimited 判断是否算"已入账"。
            if (money.m_Unlimited)
            {
                return true;
            }

            if (whole > 0)
            {
                money.Add(whole);
            }
            else
            {
                money.Subtract(-whole);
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
