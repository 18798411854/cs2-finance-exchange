using Colossal.UI.Binding;

namespace FinanceExchange.CitizenFinance
{
    internal sealed class CitizenFinanceSnapshotWriter : IWriter<CitizenFinanceSnapshot>
    {
        public void Write(IJsonWriter writer, CitizenFinanceSnapshot snapshot)
        {
            if (snapshot == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("CitizenFinance.CitizenFinanceSnapshot");
            writer.PropertyName("revision");
            writer.Write(snapshot.Revision);
            writer.PropertyName("isCitizen");
            writer.Write(snapshot.IsCitizen);
            writer.PropertyName("statusMessage");
            writer.Write(snapshot.StatusMessage);
            writer.PropertyName("identity");
            WriteIdentity(writer, snapshot.Identity);
            writer.PropertyName("account");
            WriteAccount(writer, snapshot.Account);
            writer.PropertyName("balance");
            WriteBalance(writer, snapshot.Balance);
            writer.PropertyName("positions");
            WritePositions(writer, snapshot);
            writer.PropertyName("assets");
            WriteAssets(writer, snapshot);
            writer.PropertyName("cashflow");
            WriteCashflow(writer, snapshot);
            writer.PropertyName("liabilities");
            WriteLiabilities(writer, snapshot);
            writer.PropertyName("trades");
            WriteTrades(writer, snapshot);
            writer.TypeEnd();
        }

        private static void WriteIdentity(IJsonWriter writer, CitizenIdentityView identity)
        {
            writer.TypeBegin("CitizenFinance.CitizenIdentityView");
            writer.PropertyName("entityIndex");
            writer.Write(identity.EntityIndex);
            writer.PropertyName("entityVersion");
            writer.Write(identity.EntityVersion);
            writer.PropertyName("name");
            writer.Write(identity.Name);
            writer.PropertyName("ageGroup");
            writer.Write(identity.AgeGroup);
            writer.PropertyName("education");
            writer.Write(identity.Education);
            writer.PropertyName("occupation");
            writer.Write(identity.Occupation);
            writer.PropertyName("employmentStatus");
            writer.Write(identity.EmploymentStatus);
            writer.PropertyName("householdName");
            writer.Write(identity.HouseholdName);
            writer.PropertyName("householdSize");
            writer.Write(identity.HouseholdSize);
            writer.PropertyName("homeName");
            writer.Write(identity.HomeName);
            writer.PropertyName("isTourist");
            writer.Write(identity.IsTourist);
            writer.PropertyName("isHomeless");
            writer.Write(identity.IsHomeless);
            writer.PropertyName("hasFinancialAccount");
            writer.Write(identity.HasFinancialAccount);
            writer.TypeEnd();
        }

        private static void WriteAccount(IJsonWriter writer, CitizenAccountView account)
        {
            writer.TypeBegin("CitizenFinance.CitizenAccountView");
            writer.PropertyName("financialAwareness");
            writer.Write(account.FinancialAwareness);
            writer.PropertyName("riskTolerance");
            writer.Write(account.RiskTolerance);
            writer.PropertyName("monthlyIncome");
            writer.Write(account.MonthlyIncome);
            writer.PropertyName("monthlyExpense");
            writer.Write(account.MonthlyExpense);
            writer.PropertyName("monthlyNet");
            writer.Write(account.MonthlyNet);
            writer.PropertyName("savingsRate");
            writer.Write(account.SavingsRate);
            writer.PropertyName("activePositions");
            writer.Write(account.ActivePositions);
            writer.PropertyName("tradeCount30Days");
            writer.Write(account.TradeCount30Days);
            writer.TypeEnd();
        }

        private static void WriteBalance(IJsonWriter writer, CitizenBalanceSheetView balance)
        {
            writer.TypeBegin("CitizenFinance.CitizenBalanceSheetView");
            writer.PropertyName("liquidCash");
            writer.Write(balance.LiquidCash);
            writer.PropertyName("securitiesValue");
            writer.Write(balance.SecuritiesValue);
            writer.PropertyName("homeEquity");
            writer.Write(balance.HomeEquity);
            writer.PropertyName("vehicleValue");
            writer.Write(balance.VehicleValue);
            writer.PropertyName("otherAssets");
            writer.Write(balance.OtherAssets);
            writer.PropertyName("totalAssets");
            writer.Write(balance.TotalAssets);
            writer.PropertyName("totalLiabilities");
            writer.Write(balance.TotalLiabilities);
            writer.PropertyName("netWorth");
            writer.Write(balance.NetWorth);
            writer.PropertyName("debtToAssetRatio");
            writer.Write(balance.DebtToAssetRatio);
            writer.TypeEnd();
        }

        private static void WritePositions(IJsonWriter writer, CitizenFinanceSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Positions.Count);
            for (int i = 0; i < snapshot.Positions.Count; i++)
            {
                CitizenPositionView position = snapshot.Positions[i];
                writer.TypeBegin("CitizenFinance.CitizenPositionView");
                writer.PropertyName("assetId");
                writer.Write(position.AssetId);
                writer.PropertyName("symbol");
                writer.Write(position.Symbol);
                writer.PropertyName("displayName");
                writer.Write(position.DisplayName);
                writer.PropertyName("kind");
                writer.Write(position.Kind == CitizenAssetKind.Futures ? "futures" : "stock");
                writer.PropertyName("side");
                writer.Write(position.Side == CitizenPositionSide.Short ? "short" : "long");
                writer.PropertyName("quantity");
                writer.Write(position.Quantity);
                writer.PropertyName("entryPrice");
                writer.Write(position.EntryPrice);
                writer.PropertyName("markPrice");
                writer.Write(position.MarkPrice);
                writer.PropertyName("multiplier");
                writer.Write(position.Multiplier);
                writer.PropertyName("marketValue");
                writer.Write(position.MarketValue);
                writer.PropertyName("unrealizedPnl");
                writer.Write(position.UnrealizedPnl);
                writer.PropertyName("margin");
                writer.Write(position.Margin);
                writer.PropertyName("allocationPercent");
                writer.Write(position.AllocationPercent);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static void WriteAssets(IJsonWriter writer, CitizenFinanceSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Assets.Count);
            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                CitizenAssetItem item = snapshot.Assets[i];
                writer.TypeBegin("CitizenFinance.CitizenAssetItem");
                writer.PropertyName("label");
                writer.Write(item.Label);
                writer.PropertyName("category");
                writer.Write(item.Category);
                writer.PropertyName("value");
                writer.Write(item.Value);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static void WriteCashflow(IJsonWriter writer, CitizenFinanceSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Cashflow.Count);
            for (int i = 0; i < snapshot.Cashflow.Count; i++)
            {
                CitizenCashflowItem item = snapshot.Cashflow[i];
                writer.TypeBegin("CitizenFinance.CitizenCashflowItem");
                writer.PropertyName("label");
                writer.Write(item.Label);
                writer.PropertyName("category");
                writer.Write(item.Category);
                writer.PropertyName("amount");
                writer.Write(item.Amount);
                writer.PropertyName("isIncome");
                writer.Write(item.IsIncome);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static void WriteLiabilities(IJsonWriter writer, CitizenFinanceSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Liabilities.Count);
            for (int i = 0; i < snapshot.Liabilities.Count; i++)
            {
                CitizenLiabilityItem item = snapshot.Liabilities[i];
                writer.TypeBegin("CitizenFinance.CitizenLiabilityItem");
                writer.PropertyName("label");
                writer.Write(item.Label);
                writer.PropertyName("category");
                writer.Write(item.Category);
                writer.PropertyName("amount");
                writer.Write(item.Amount);
                writer.PropertyName("interestRate");
                writer.Write(item.InterestRate);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static void WriteTrades(IJsonWriter writer, CitizenFinanceSnapshot snapshot)
        {
            writer.ArrayBegin((uint)snapshot.Trades.Count);
            for (int i = 0; i < snapshot.Trades.Count; i++)
            {
                CitizenTradeView trade = snapshot.Trades[i];
                writer.TypeBegin("CitizenFinance.CitizenTradeView");
                writer.PropertyName("dayIndex");
                writer.Write(trade.DayIndex);
                writer.PropertyName("symbol");
                writer.Write(trade.Symbol);
                writer.PropertyName("side");
                writer.Write(trade.Side == CitizenPositionSide.Short ? "short" : "long");
                writer.PropertyName("quantity");
                writer.Write(trade.Quantity);
                writer.PropertyName("price");
                writer.Write(trade.Price);
                writer.PropertyName("amount");
                writer.Write(trade.Amount);
                writer.PropertyName("action");
                writer.Write(trade.Action);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }
    }
}
