export type AssetKind = "stock" | "futures";
export type PositionSide = "long" | "short";

export interface CitizenIdentityView {
  entityIndex: number;
  entityVersion: number;
  name: string;
  ageGroup: string;
  education: string;
  occupation: string;
  employmentStatus: string;
  householdName: string;
  householdSize: number;
  homeName: string;
  isTourist: boolean;
  isHomeless: boolean;
  hasFinancialAccount: boolean;
}

export interface CitizenAccountView {
  financialAwareness: number;
  riskTolerance: number;
  monthlyIncome: number;
  monthlyExpense: number;
  monthlyNet: number;
  savingsRate: number;
  activePositions: number;
  tradeCount30Days: number;
}

export interface CitizenBalanceSheetView {
  liquidCash: number;
  securitiesValue: number;
  homeEquity: number;
  vehicleValue: number;
  otherAssets: number;
  totalAssets: number;
  totalLiabilities: number;
  netWorth: number;
  debtToAssetRatio: number;
}

export interface CitizenPositionView {
  assetId: string;
  symbol: string;
  displayName: string;
  kind: AssetKind;
  side: PositionSide;
  quantity: number;
  entryPrice: number;
  markPrice: number;
  multiplier: number;
  marketValue: number;
  unrealizedPnl: number;
  margin: number;
  allocationPercent: number;
}

export interface CitizenAssetItem {
  label: string;
  category: string;
  value: number;
}

export interface CitizenCashflowItem {
  label: string;
  category: string;
  amount: number;
  isIncome: boolean;
}

export interface CitizenLiabilityItem {
  label: string;
  category: string;
  amount: number;
  interestRate: number;
}

export interface CitizenTradeView {
  dayIndex: number;
  symbol: string;
  side: PositionSide;
  quantity: number;
  price: number;
  amount: number;
  action: string;
}

export interface CitizenFinanceSnapshot {
  revision: number;
  isCitizen: boolean;
  statusMessage: string;
  identity: CitizenIdentityView;
  account: CitizenAccountView;
  balance: CitizenBalanceSheetView;
  positions: CitizenPositionView[];
  assets: CitizenAssetItem[];
  cashflow: CitizenCashflowItem[];
  liabilities: CitizenLiabilityItem[];
  trades: CitizenTradeView[];
}

export const EMPTY_CITIZEN: CitizenFinanceSnapshot = {
  revision: 0,
  isCitizen: false,
  statusMessage: "",
  identity: {
    entityIndex: -1,
    entityVersion: -1,
    name: "",
    ageGroup: "",
    education: "",
    occupation: "",
    employmentStatus: "",
    householdName: "",
    householdSize: 0,
    homeName: "",
    isTourist: false,
    isHomeless: false,
    hasFinancialAccount: false,
  },
  account: {
    financialAwareness: 0,
    riskTolerance: 0,
    monthlyIncome: 0,
    monthlyExpense: 0,
    monthlyNet: 0,
    savingsRate: 0,
    activePositions: 0,
    tradeCount30Days: 0,
  },
  balance: {
    liquidCash: 0,
    securitiesValue: 0,
    homeEquity: 0,
    vehicleValue: 0,
    otherAssets: 0,
    totalAssets: 0,
    totalLiabilities: 0,
    netWorth: 0,
    debtToAssetRatio: 0,
  },
  positions: [],
  assets: [],
  cashflow: [],
  liabilities: [],
  trades: [],
};
