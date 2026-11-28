using Game.City;
using Game.Simulation;
using System;
using Unity.Entities;

namespace CitizenFinance
{
    internal static class CitizenPlayerMoneyBridge
    {
        private static double s_Remainder;

        public static bool ApplyDelta(EntityManager entityManager, CitySystem citySystem, double delta)
        {
            if (citySystem == null || Math.Abs(delta) < 0.000001d)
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

            Entity city = citySystem.City;
            if (city == Entity.Null || !entityManager.HasComponent<PlayerMoney>(city))
            {
                return false;
            }

            PlayerMoney money = entityManager.GetComponentData<PlayerMoney>(city);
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
    }
}
