using Game.City;
using Game.Simulation;
using System;
using Unity.Entities;

namespace FinanceExchange.CitizenFinance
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
    }
}
