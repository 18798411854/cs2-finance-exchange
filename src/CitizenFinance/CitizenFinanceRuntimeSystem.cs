using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Simulation;
using System;
using Unity.Entities;

namespace FinanceExchange.CitizenFinance
{
    public sealed class CitizenFinanceRuntimeSystem : GameSystemBase
    {
        private CityStatisticsSystem m_CityStatisticsSystem;
        private CountHouseholdDataSystem m_HouseholdDataSystem;
        private TimeSystem m_TimeSystem;
        private CitySystem m_CitySystem;
        private EntityQuery m_OfficeQuery;
        private int m_LastDay = -1;
        private int m_Revision;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_CityStatisticsSystem = World.GetOrCreateSystemManaged<CityStatisticsSystem>();
            m_HouseholdDataSystem = World.GetOrCreateSystemManaged<CountHouseholdDataSystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_OfficeQuery = GetEntityQuery(
                ComponentType.ReadOnly<OfficeProperty>(),
                ComponentType.Exclude<Destroyed>());
        }

        protected override void OnUpdate()
        {
            DateTime now;
            try
            {
                now = m_TimeSystem.GetCurrentDateTime();
            }
            catch
            {
                return;
            }

            int dayIndex = now.Year * 366 + now.DayOfYear;
            if (dayIndex == m_LastDay)
            {
                return;
            }

            m_LastDay = dayIndex;

            long population = Math.Max(1L, StatisticLong(StatisticType.Population));
            double unemployment = SafeRate(m_HouseholdDataSystem != null ? m_HouseholdDataSystem.UnemploymentRate : 0d);
            double homelessness = SafeRate(m_HouseholdDataSystem != null ? m_HouseholdDataSystem.HomelessnessRate : 0d);
            double householdWealth = Math.Max(0L, StatisticLong(StatisticType.HouseholdWealth));
            double income = Math.Max(0L, StatisticLong(StatisticType.Income));
            double expense = Math.Max(0L, StatisticLong(StatisticType.Expense));
            double officeCount = 0d;

            try
            {
                officeCount = m_OfficeQuery.CalculateEntityCount();
            }
            catch
            {
                officeCount = 0d;
            }

            int educatedPopulation = 0;
            if (m_HouseholdDataSystem != null)
            {
                educatedPopulation = Math.Max(0, m_HouseholdDataSystem.EducatedCount)
                    + Math.Max(0, m_HouseholdDataSystem.WellEducatedCount)
                    + Math.Max(0, m_HouseholdDataSystem.HighlyEducatedCount);
            }

            double educationRatio = Clamp(educatedPopulation / (double)population, 0d, 1d);
            double wealthScore = Clamp(householdWealth / Math.Max(50000d, population * 1.5d), 0d, 1d);
            double officeScore = Clamp(officeCount / Math.Max(2d, population / 6000d), 0d, 1d);
            double fiscalScore = Clamp((income - expense) / Math.Max(1000d, expense), -1d, 1d);

            double participation = Clamp(
                0.18d
                + educationRatio * 0.34d
                + wealthScore * 0.22d
                + officeScore * 0.16d
                - unemployment * 0.42d
                - homelessness * 0.35d,
                0.05d,
                0.94d);

            double awareness = Clamp(
                0.22d
                + educationRatio * 0.38d
                + wealthScore * 0.18d
                + officeScore * 0.12d
                - unemployment * 0.24d,
                0.05d,
                0.99d);

            double netFlow = Clamp(
                0.18d
                + awareness * 0.48d
                + fiscalScore * 0.25d
                - unemployment * 0.95d
                - homelessness * 0.70d,
                -1d,
                1d);

            double averageInvestableWealth = householdWealth / population;
            double dailyCapacity = Math.Max(40d, averageInvestableWealth * 0.0015d + 60d) * participation;
            int activeTraders = (int)Math.Round(population * participation);
            double tradingVolume = activeTraders * dailyCapacity;
            // 费率来自主模组设置（ExchangeStore.CitizenFeePercent），由玩家在模组设置里调整。
            double citizenFeeFraction = ExchangeBridge.GetCitizenFeeFraction();
            double serviceFees = tradingVolume * citizenFeeFraction;
            bool feeApplied = CitizenPlayerMoneyBridge.ApplyDelta(EntityManager, m_CitySystem, serviceFees);
            if (feeApplied)
            {
                ExchangeBridge.AddCitizenServiceFee(serviceFees);
            }

            ExchangeBridge.SetCitizenFlow(
                participation,
                netFlow,
                activeTraders,
                tradingVolume,
                awareness,
                feeApplied ? serviceFees : 0d,
                // 市民持有的持仓总市值：以约 6 个交易日的成交容量折算。
                // 主模组负责把它分布到各标的，并计算「每只股票的市民持仓占比」。
                tradingVolume * 6d,
                ++m_Revision);

            // 契约 §十二 v2.2：**首次成功推送**后写一条日志（之后每 20 次一条），
            // 只加日志、不动行为 —— 用于一次性回答"CI 到底有没有在跑、推的值是不是 0"。
            m_PushCount += 1;
            if (m_PushCount == 1 || m_PushCount % 20 == 0)
            {
                Mod.log.Info(string.Format(
                    "CitizenFlow pushed: participation={0:0.####} netFlow={1:0.##} traders={2} "
                    + "volume={3:0.##} holdings={4:0.##} revision={5} applied={6}",
                    participation,
                    netFlow,
                    activeTraders,
                    tradingVolume,
                    tradingVolume * 6d,
                    m_Revision,
                    m_PushCount));
            }
        }

        /// <summary>已成功推送的次数（首次与每 20 次打一条日志）。</summary>
        private int m_PushCount;

        private long StatisticLong(StatisticType type)
        {
            try
            {
                return m_CityStatisticsSystem.GetStatisticValueLong(type, 0);
            }
            catch
            {
                try
                {
                    return m_CityStatisticsSystem.GetStatisticValue(type, 0);
                }
                catch
                {
                    return 0L;
                }
            }
        }

        private static double SafeRate(double value)
        {
            if (value > 1d)
            {
                value *= 0.01d;
            }

            return Clamp(value, 0d, 1d);
        }

        private static double Clamp(double value, double minimum, double maximum)
        {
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
}
