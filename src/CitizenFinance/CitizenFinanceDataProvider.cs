using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.Economy;
using Game.UI;
using Game.Vehicles;
using System;
using System.Collections.Generic;
using Unity.Entities;

namespace FinanceExchange.CitizenFinance
{
    internal static class CitizenFinanceDataProvider
    {
        public static CitizenFinanceSnapshot Build(
            EntityManager entityManager,
            NameSystem nameSystem,
            DateTime currentDate,
            Entity citizenEntity,
            int revision)
        {
            CitizenFinanceSnapshot snapshot = new CitizenFinanceSnapshot();
            snapshot.Revision = revision;

            if (citizenEntity == Entity.Null
                || !entityManager.Exists(citizenEntity)
                || !entityManager.HasComponent<Citizen>(citizenEntity))
            {
                snapshot.StatusMessage = "Selected entity is not a citizen";
                return snapshot;
            }

            Citizen citizen = entityManager.GetComponentData<Citizen>(citizenEntity);
            CitizenFlags citizenFlags = citizen.m_State;
            int seed = StableInt(citizenEntity.Index, citizenEntity.Version, currentDate.DayOfYear / 7);
            int dayIndex = currentDate.Year * 366 + currentDate.DayOfYear;

            snapshot.IsCitizen = true;
            snapshot.Identity.EntityIndex = citizenEntity.Index;
            snapshot.Identity.EntityVersion = citizenEntity.Version;
            snapshot.Identity.Name = SafeName(nameSystem, citizenEntity, "Citizen " + citizenEntity.Index.ToString());
            snapshot.Identity.AgeGroup = MapAge(citizen.GetAge());
            snapshot.Identity.Education = MapEducation(citizen.GetEducationLevel());
            snapshot.Identity.IsTourist = (citizenFlags & CitizenFlags.Tourist) != 0;
            snapshot.Identity.IsHomeless = (citizenFlags & CitizenFlags.Homeless) != 0;
            snapshot.Identity.HomeName = "No residence";
            snapshot.Identity.HouseholdSize = 1;

            Entity householdEntity = Entity.Null;
            Household household = new Household();
            double householdIncome = 0d;
            double consumptionPerDay = 0d;
            double rent = 0d;
            double liquidCash = 0d;
            int vehicleCount = 0;
            bool hasPropertyRenter = false;
            Entity homeEntity = Entity.Null;

            if (entityManager.HasComponent<HouseholdMember>(citizenEntity))
            {
                householdEntity = entityManager.GetComponentData<HouseholdMember>(citizenEntity).m_Household;
                if (householdEntity != Entity.Null && entityManager.Exists(householdEntity))
                {
                    if (entityManager.HasComponent<Household>(householdEntity))
                    {
                        household = entityManager.GetComponentData<Household>(householdEntity);
                        householdIncome = household.m_Income;
                        consumptionPerDay = household.m_ConsumptionPerDay;
                    }

                    if (entityManager.HasComponent<HouseholdCitizen>(householdEntity))
                    {
                        snapshot.Identity.HouseholdSize = Math.Max(1, entityManager.GetBuffer<HouseholdCitizen>(householdEntity).Length);
                    }

                    if (entityManager.HasComponent<Resources>(householdEntity))
                    {
                        liquidCash += GetResourceAmount(entityManager.GetBuffer<Resources>(householdEntity), Resource.Money);
                    }

                    if (entityManager.HasComponent<OwnedVehicle>(householdEntity))
                    {
                        vehicleCount = entityManager.GetBuffer<OwnedVehicle>(householdEntity).Length;
                    }

                    if (entityManager.HasComponent<PropertyRenter>(householdEntity))
                    {
                        PropertyRenter renter = entityManager.GetComponentData<PropertyRenter>(householdEntity);
                        hasPropertyRenter = true;
                        rent = Math.Max(0, renter.m_Rent);
                        homeEntity = renter.m_Property;
                        if (homeEntity != Entity.Null)
                        {
                            snapshot.Identity.HomeName = SafeName(nameSystem, homeEntity, "Residence");
                        }
                    }

                    if (entityManager.HasComponent<TouristHousehold>(householdEntity))
                    {
                        snapshot.Identity.IsTourist = true;
                    }

                    if (entityManager.HasComponent<HomelessHousehold>(householdEntity))
                    {
                        snapshot.Identity.IsHomeless = true;
                    }

                    snapshot.Identity.HouseholdName = SafeName(nameSystem, householdEntity, "Household " + householdEntity.Index.ToString());
                }
            }

            if (entityManager.HasComponent<Resources>(citizenEntity))
            {
                liquidCash += GetResourceAmount(entityManager.GetBuffer<Resources>(citizenEntity), Resource.Money);
            }

            double taxPaid = 0d;
            if (entityManager.HasComponent<TaxPayer>(citizenEntity))
            {
                taxPaid = Math.Max(0, entityManager.GetComponentData<TaxPayer>(citizenEntity).m_AverageTaxPaid);
            }

            bool hasWorker = entityManager.HasComponent<Worker>(citizenEntity);
            bool hasStudent = entityManager.HasComponent<Game.Citizens.Student>(citizenEntity);
            if (hasWorker)
            {
                Worker worker = entityManager.GetComponentData<Worker>(citizenEntity);
                snapshot.Identity.Occupation = MapWorker(worker.m_Level);
                snapshot.Identity.EmploymentStatus = "Employed";
            }
            else if (hasStudent)
            {
                snapshot.Identity.Occupation = "Student";
                snapshot.Identity.EmploymentStatus = "Studying";
            }
            else if (citizen.GetAge() == CitizenAge.Elderly)
            {
                snapshot.Identity.Occupation = "Retired";
                snapshot.Identity.EmploymentStatus = "Retired";
            }
            else if (citizen.m_UnemploymentCounter > 0)
            {
                snapshot.Identity.Occupation = "Unemployed";
                snapshot.Identity.EmploymentStatus = "Looking for work";
            }
            else
            {
                snapshot.Identity.Occupation = MapAge(citizen.GetAge());
                snapshot.Identity.EmploymentStatus = "Not employed";
            }

            double personalIncome = householdIncome / snapshot.Identity.HouseholdSize;
            if (personalIncome <= 0.01d)
            {
                if (hasWorker)
                {
                    personalIncome = 1800d + citizen.GetEducationLevel() * 1450d;
                }
                else if (hasStudent)
                {
                    personalIncome = 700d;
                }
                else if (citizen.m_UnemploymentCounter > 0)
                {
                    personalIncome = 1250d;
                }
                else if (citizen.GetAge() == CitizenAge.Elderly)
                {
                    personalIncome = 1600d;
                }
            }

            double rentShare = rent / snapshot.Identity.HouseholdSize;
            double consumption = consumptionPerDay * 30d / snapshot.Identity.HouseholdSize;
            double baseExpense = rentShare + consumption + taxPaid + personalIncome * 0.08d + 180d;
            double monthlyNet = personalIncome - baseExpense;

            double awareness = Clamp(
                0.12d
                + citizen.GetEducationLevel() / 4d * 0.28d
                + AgeScore(citizen.GetAge()) * 0.14d
                + Clamp(personalIncome / 12000d, 0d, 1d) * 0.18d
                + Clamp(liquidCash / 100000d, 0d, 1d) * 0.16d
                + Clamp(GetCityParticipation(), 0d, 1d) * 0.12d,
                0d,
                0.98d);
            double debtStress = Clamp(-monthlyNet / Math.Max(1d, personalIncome), 0d, 1d);
            double riskTolerance = Clamp(0.16d + awareness * 0.62d + AgeScore(citizen.GetAge()) * 0.08d - debtStress * 0.30d, 0.04d, 0.96d);
            snapshot.Identity.HasFinancialAccount = !snapshot.Identity.IsTourist
                && citizen.GetAge() != CitizenAge.Child
                && awareness >= 0.16d;

            double homeValue = 0d;
            double mortgage = 0d;
            if (!snapshot.Identity.IsHomeless && !hasPropertyRenter && citizen.GetAge() != CitizenAge.Child)
            {
                homeValue = Math.Max(85000d, personalIncome * 34d + liquidCash * 0.85d + seed % 45000);
                mortgage = homeValue * 0.43d;
            }

            double vehicleValue = vehicleCount * (24000d + seed % 16000);
            double otherAssets = Math.Max(0d, householdIncome * 2.2d + liquidCash * 0.8d + seed % 12000);
            double investable = Math.Max(0d, liquidCash * 0.55d + otherAssets * 0.25d);
            double securitiesAllocation = snapshot.Identity.HasFinancialAccount
                ? investable * (0.06d + awareness * 0.42d)
                : 0d;

            List<CitizenPositionView> positions = BuildPositions(
                snapshot,
                investable,
                securitiesAllocation,
                awareness,
                riskTolerance,
                seed,
                dayIndex);
            double securitiesValue = 0d;
            double marginDebt = 0d;
            double unrealizedPnl = 0d;
            for (int i = 0; i < positions.Count; i++)
            {
                securitiesValue += positions[i].MarketValue;
                marginDebt += positions[i].Margin * 0.35d;
                unrealizedPnl += positions[i].UnrealizedPnl;
            }

            double tradingFees = 0d;
            // 与主模组设置中的市民手续费率保持一致，面板显示才会与实际扣费相同。
            double citizenFeeFraction = ExchangeBridge.GetCitizenFeeFraction();
            for (int i = 0; i < positions.Count; i++)
            {
                tradingFees += positions[i].MarketValue * citizenFeeFraction;
            }

            baseExpense += tradingFees;
            monthlyNet = personalIncome - baseExpense;

            double consumerDebt = Math.Max(0d, -monthlyNet * (2d + seed % 7))
                + (liquidCash < 1500d ? 2500d + seed % 4200 : seed % 900);
            double homeEquity = Math.Max(0d, homeValue - mortgage);
            double totalAssets = liquidCash + securitiesValue + homeEquity + vehicleValue + otherAssets;
            double totalLiabilities = mortgage + consumerDebt + marginDebt;
            double netWorth = totalAssets - totalLiabilities;

            snapshot.Account.FinancialAwareness = awareness;
            snapshot.Account.RiskTolerance = riskTolerance;
            snapshot.Account.MonthlyIncome = personalIncome;
            snapshot.Account.MonthlyExpense = baseExpense;
            snapshot.Account.MonthlyNet = monthlyNet;
            snapshot.Account.SavingsRate = personalIncome <= 0.01d ? 0d : monthlyNet / personalIncome;
            snapshot.Account.ActivePositions = positions.Count;
            snapshot.Account.TradeCount30Days = 2 + seed % 11 + positions.Count * 2;

            snapshot.Balance.LiquidCash = liquidCash;
            snapshot.Balance.SecuritiesValue = securitiesValue;
            snapshot.Balance.HomeEquity = homeEquity;
            snapshot.Balance.VehicleValue = vehicleValue;
            snapshot.Balance.OtherAssets = otherAssets;
            snapshot.Balance.TotalAssets = totalAssets;
            snapshot.Balance.TotalLiabilities = totalLiabilities;
            snapshot.Balance.NetWorth = netWorth;
            snapshot.Balance.DebtToAssetRatio = totalAssets <= 0.01d ? 0d : totalLiabilities / totalAssets;

            snapshot.Positions = positions;
            snapshot.Assets.Add(Asset("Cash and deposits", "Liquid", liquidCash));
            snapshot.Assets.Add(Asset("Stocks and futures", "Investments", securitiesValue));
            snapshot.Assets.Add(Asset("Home equity", "Property", homeEquity));
            snapshot.Assets.Add(Asset("Vehicles", "Vehicles", vehicleValue));
            snapshot.Assets.Add(Asset("Pension and other assets", "Other", otherAssets));

            snapshot.Cashflow.Add(Cashflow("Household income share", "Income", personalIncome, true));
            snapshot.Cashflow.Add(Cashflow("Rent", "Housing", -rentShare, false));
            snapshot.Cashflow.Add(Cashflow("Consumption", "Living", -consumption, false));
            snapshot.Cashflow.Add(Cashflow("Taxes", "Tax", -taxPaid, false));
            snapshot.Cashflow.Add(Cashflow("Exchange service fee", "Trading", -tradingFees, false));
            snapshot.Cashflow.Add(Cashflow("Other spending", "Living", -(personalIncome * 0.08d + 180d), false));
            snapshot.Cashflow.Add(Cashflow("Trading gains", "Investments", unrealizedPnl * 0.25d, unrealizedPnl >= 0d));

            snapshot.Liabilities.Add(Liability("Mortgage", "Housing", mortgage, 0.045d));
            snapshot.Liabilities.Add(Liability("Consumer credit", "Consumer", consumerDebt, 0.112d));
            snapshot.Liabilities.Add(Liability("Margin borrowing", "Trading", marginDebt, 0.078d));

            BuildTrades(snapshot, positions, seed, dayIndex);
            snapshot.StatusMessage = snapshot.Identity.HasFinancialAccount
                ? "Citizen financial account active"
                : "No active securities account";
            return snapshot;
        }

        private static List<CitizenPositionView> BuildPositions(
            CitizenFinanceSnapshot snapshot,
            double investable,
            double allocation,
            double awareness,
            double riskTolerance,
            int seed,
            int dayIndex)
        {
            List<CitizenPositionView> positions = new List<CitizenPositionView>();
            if (allocation <= 1d || awareness < 0.16d)
            {
                return positions;
            }

            BridgeSnapshot market = ExchangeBridge.GetSnapshot();
            if (market.Assets.Count == 0)
            {
                return positions;
            }

            int positionCount = Math.Min(market.Assets.Count, 1 + PositiveModulo(seed, 4));
            HashSet<int> used = new HashSet<int>();
            double allocationPerPosition = allocation / positionCount;

            for (int attempt = 0; attempt < positionCount * 4 && positions.Count < positionCount; attempt++)
            {
                int index = PositiveModulo(seed / (attempt + 1) + attempt * 7, market.Assets.Count);
                if (used.Contains(index))
                {
                    continue;
                }

                used.Add(index);
                BridgeAsset asset = market.Assets[index];
                double lotValue = allocationPerPosition * (0.70d + StableUnit(seed, index, 17) * 0.60d);
                double unitValue = Math.Max(0.01d, asset.Price * asset.Multiplier);
                int quantity = Math.Max(1, (int)Math.Round(lotValue / unitValue));
                double offset = (StableUnit(seed, index, 31) - 0.5d) * (0.12d + asset.Volatility);
                double entryPrice = Math.Max(0.01d, asset.Price * (1d + offset));
                CitizenPositionSide side = StableUnit(seed, index, 47) < 0.68d
                    ? CitizenPositionSide.Long
                    : CitizenPositionSide.Short;
                double markPrice = side == CitizenPositionSide.Long ? asset.Bid : asset.Ask;
                double marketValue = markPrice * quantity * asset.Multiplier;
                double pnl = side == CitizenPositionSide.Long
                    ? (markPrice - entryPrice) * quantity * asset.Multiplier
                    : (entryPrice - markPrice) * quantity * asset.Multiplier;
                double leverage = asset.Kind == CitizenAssetKind.Futures
                    ? 2d + PositiveModulo(seed, 5)
                    : 1d + PositiveModulo(seed, 3);
                double margin = marketValue * asset.MarginRate / leverage;

                CitizenPositionView position = new CitizenPositionView();
                position.AssetId = asset.Id;
                position.Symbol = asset.Symbol;
                position.DisplayName = asset.DisplayName;
                position.Kind = asset.Kind;
                position.Side = side;
                position.Quantity = quantity;
                position.EntryPrice = entryPrice;
                position.MarkPrice = markPrice;
                position.Multiplier = asset.Multiplier;
                position.MarketValue = marketValue;
                position.UnrealizedPnl = pnl;
                position.Margin = margin;
                position.AllocationPercent = securitiesPercent(marketValue, allocation);
                positions.Add(position);
            }

            return positions;
        }

        private static double securitiesPercent(double marketValue, double allocation)
        {
            return allocation <= 0.01d ? 0d : marketValue / allocation * 100d;
        }

        private static void BuildTrades(
            CitizenFinanceSnapshot snapshot,
            List<CitizenPositionView> positions,
            int seed,
            int dayIndex)
        {
            for (int i = 0; i < positions.Count; i++)
            {
                CitizenPositionView position = positions[i];
                CitizenTradeView trade = new CitizenTradeView();
                trade.DayIndex = dayIndex - (3 + PositiveModulo(seed + i * 5, 35));
                trade.Symbol = position.Symbol;
                trade.Side = position.Side;
                trade.Quantity = position.Quantity;
                trade.Price = position.EntryPrice;
                trade.Amount = position.EntryPrice * position.Quantity * position.Multiplier;
                trade.Action = "Open";
                snapshot.Trades.Add(trade);
            }

            BridgeSnapshot market = ExchangeBridge.GetSnapshot();
            int closedCount = market.Assets.Count == 0 ? 0 : 1 + PositiveModulo(seed, 3);
            for (int i = 0; i < closedCount; i++)
            {
                BridgeAsset asset = market.Assets[PositiveModulo(seed + i * 11, market.Assets.Count)];
                CitizenTradeView trade = new CitizenTradeView();
                trade.DayIndex = dayIndex - (8 + PositiveModulo(seed + i * 13, 45));
                trade.Symbol = asset.Symbol;
                trade.Side = PositiveModulo(seed + i, 2) == 0
                    ? CitizenPositionSide.Long
                    : CitizenPositionSide.Short;
                trade.Quantity = Math.Max(1, 1 + PositiveModulo(seed + i * 3, 12));
                trade.Price = asset.Price * (0.98d + StableUnit(seed, i, 71) * 0.04d);
                trade.Amount = trade.Price * trade.Quantity * asset.Multiplier;
                trade.Action = "Close";
                snapshot.Trades.Add(trade);
            }
        }

        private static CitizenAssetItem Asset(string label, string category, double value)
        {
            CitizenAssetItem item = new CitizenAssetItem();
            item.Label = label;
            item.Category = category;
            item.Value = value;
            return item;
        }

        private static CitizenCashflowItem Cashflow(string label, string category, double amount, bool isIncome)
        {
            CitizenCashflowItem item = new CitizenCashflowItem();
            item.Label = label;
            item.Category = category;
            item.Amount = amount;
            item.IsIncome = isIncome;
            return item;
        }

        private static CitizenLiabilityItem Liability(string label, string category, double amount, double interestRate)
        {
            CitizenLiabilityItem item = new CitizenLiabilityItem();
            item.Label = label;
            item.Category = category;
            item.Amount = amount;
            item.InterestRate = interestRate;
            return item;
        }

        private static double GetResourceAmount(DynamicBuffer<Resources> resources, Resource resource)
        {
            double amount = 0d;
            for (int i = 0; i < resources.Length; i++)
            {
                if (resources[i].m_Resource == resource)
                {
                    amount += resources[i].m_Amount;
                }
            }

            return amount;
        }

        private static string SafeName(NameSystem nameSystem, Entity entity, string fallback)
        {
            try
            {
                string value = nameSystem.GetRenderedLabelName(entity);
                return string.IsNullOrEmpty(value) ? fallback : value;
            }
            catch
            {
                return fallback;
            }
        }

        private static double GetCityParticipation()
        {
            return ExchangeBridge.GetSnapshot().CitizenParticipation;
        }

        private static double AgeScore(CitizenAge age)
        {
            if (age == CitizenAge.Adult)
            {
                return 1d;
            }

            if (age == CitizenAge.Elderly)
            {
                return 0.82d;
            }

            if (age == CitizenAge.Teen)
            {
                return 0.48d;
            }

            return 0.12d;
        }

        private static string MapAge(CitizenAge age)
        {
            if (age == CitizenAge.Child)
            {
                return "Child";
            }

            if (age == CitizenAge.Teen)
            {
                return "Teen";
            }

            if (age == CitizenAge.Elderly)
            {
                return "Elderly";
            }

            return "Adult";
        }

        private static string MapEducation(int level)
        {
            if (level <= 0)
            {
                return "Uneducated";
            }

            if (level == 1)
            {
                return "Poorly educated";
            }

            if (level == 2)
            {
                return "Educated";
            }

            if (level == 3)
            {
                return "Well educated";
            }

            return "Highly educated";
        }

        private static string MapWorker(int level)
        {
            if (level <= 0)
            {
                return "Entry-level employee";
            }

            if (level == 1)
            {
                return "Skilled employee";
            }

            if (level == 2)
            {
                return "Professional";
            }

            return "Executive";
        }

        private static int StableInt(int index, int version, int salt)
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + index;
                hash = hash * 31 + version;
                hash = hash * 31 + salt;
                return hash & 0x7FFFFFFF;
            }
        }

        private static double StableUnit(int seed, int saltA, int saltB)
        {
            unchecked
            {
                uint value = (uint)seed;
                value ^= (uint)(saltA * 374761393);
                value = value * 668265263u + (uint)saltB * 2246822519u;
                value ^= value >> 13;
                value *= 1274126177u;
                value ^= value >> 16;
                return (value & 0x00FFFFFFu) / 16777215d;
            }
        }

        private static int PositiveModulo(int value, int modulus)
        {
            if (modulus <= 0)
            {
                return 0;
            }

            int result = value % modulus;
            return result < 0 ? result + modulus : result;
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
