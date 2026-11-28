using System;
using System.Collections.Generic;

namespace FinanceExchange.CitizenFinance
{
    [Serializable]
    public enum CitizenAssetKind
    {
        Stock,
        Futures
    }

    [Serializable]
    public enum CitizenPositionSide
    {
        Long,
        Short
    }

    [Serializable]
    public sealed class CitizenIdentityView
    {
        public int EntityIndex;
        public int EntityVersion;
        public string Name;
        public string AgeGroup;
        public string Education;
        public string Occupation;
        public string EmploymentStatus;
        public string HouseholdName;
        public int HouseholdSize;
        public string HomeName;
        public bool IsTourist;
        public bool IsHomeless;
        public bool HasFinancialAccount;
    }

    [Serializable]
    public sealed class CitizenAccountView
    {
        public double FinancialAwareness;
        public double RiskTolerance;
        public double MonthlyIncome;
        public double MonthlyExpense;
        public double MonthlyNet;
        public double SavingsRate;
        public int ActivePositions;
        public int TradeCount30Days;
    }

    [Serializable]
    public sealed class CitizenBalanceSheetView
    {
        public double LiquidCash;
        public double SecuritiesValue;
        public double HomeEquity;
        public double VehicleValue;
        public double OtherAssets;
        public double TotalAssets;
        public double TotalLiabilities;
        public double NetWorth;
        public double DebtToAssetRatio;
    }

    [Serializable]
    public sealed class CitizenPositionView
    {
        public string AssetId;
        public string Symbol;
        public string DisplayName;
        public CitizenAssetKind Kind;
        public CitizenPositionSide Side;
        public int Quantity;
        public double EntryPrice;
        public double MarkPrice;
        public double Multiplier;
        public double MarketValue;
        public double UnrealizedPnl;
        public double Margin;
        public double AllocationPercent;
    }

    [Serializable]
    public sealed class CitizenAssetItem
    {
        public string Label;
        public string Category;
        public double Value;
    }

    [Serializable]
    public sealed class CitizenCashflowItem
    {
        public string Label;
        public string Category;
        public double Amount;
        public bool IsIncome;
    }

    [Serializable]
    public sealed class CitizenLiabilityItem
    {
        public string Label;
        public string Category;
        public double Amount;
        public double InterestRate;
    }

    [Serializable]
    public sealed class CitizenTradeView
    {
        public int DayIndex;
        public string Symbol;
        public CitizenPositionSide Side;
        public int Quantity;
        public double Price;
        public double Amount;
        public string Action;
    }

    [Serializable]
    public sealed class CitizenFinanceSnapshot
    {
        public int Revision;
        public bool IsCitizen;
        public string StatusMessage;
        public CitizenIdentityView Identity;
        public CitizenAccountView Account;
        public CitizenBalanceSheetView Balance;
        public List<CitizenPositionView> Positions;
        public List<CitizenAssetItem> Assets;
        public List<CitizenCashflowItem> Cashflow;
        public List<CitizenLiabilityItem> Liabilities;
        public List<CitizenTradeView> Trades;

        public CitizenFinanceSnapshot()
        {
            Identity = new CitizenIdentityView();
            Account = new CitizenAccountView();
            Balance = new CitizenBalanceSheetView();
            Positions = new List<CitizenPositionView>();
            Assets = new List<CitizenAssetItem>();
            Cashflow = new List<CitizenCashflowItem>();
            Liabilities = new List<CitizenLiabilityItem>();
            Trades = new List<CitizenTradeView>();
        }
    }
}
