import type { CitizenFinanceSnapshot } from "citizen/types";
import { EMPTY_CITIZEN } from "citizen/types";

/**
 * 市民金融面板的**最坏情况**快照：长中文姓名/职业、大金额、最大行数。
 * 布局问题几乎只在长数字 + 长中文 + 最大行数下出现。
 */

const LONG_NAME = "欧阳·冯·德·拉·克鲁斯·阿卜杜勒·拉赫曼";

export const makeFullCitizen = (): CitizenFinanceSnapshot => ({
  ...EMPTY_CITIZEN,
  revision: 42,
  isCitizen: true,
  statusMessage: "已成交：买入 12,500 手（滑点 +0.42%）",
  identity: {
    entityIndex: 7231,
    entityVersion: 2,
    name: LONG_NAME,
    ageGroup: "35-44 岁",
    education: "高等教育（硕士）",
    occupation: "金融与保险业高级分析师",
    employmentStatus: "全职",
    householdName: "欧阳家族联合大家庭（三代同堂）",
    householdSize: 7,
    homeName: "北岸高层公寓 12 栋 3 单元 2801 室",
    isTourist: false,
    isHomeless: false,
    hasFinancialAccount: true,
  },
  account: {
    financialAwareness: 0.8765,
    riskTolerance: 0.6234,
    monthlyIncome: 1234567.89,
    monthlyExpense: 987654.32,
    monthlyNet: 246913.57,
    savingsRate: 0.2,
    activePositions: 8,
    tradeCount30Days: 12345,
  },
  balance: {
    liquidCash: 1234567890.12,
    securitiesValue: 2345678901.23,
    homeEquity: 3456789012.34,
    vehicleValue: 45678901.23,
    otherAssets: 5678901.23,
    totalAssets: 7097537806.15,
    totalLiabilities: 987654321.09,
    netWorth: 6109883485.06,
    debtToAssetRatio: 0.1391,
  },
  positions: Array.from({ length: 12 }, (_, index) => ({
    assetId: "asset-" + index,
    symbol: "SKYH" + index,
    displayName: "天际线重工与城市建设联合集团" + index,
    kind: index % 4 === 3 ? "futures" : "stock",
    side: index % 2 === 0 ? "long" : "short",
    quantity: 12500 + index,
    entryPrice: 45.67 + index,
    markPrice: 46.89 + index,
    multiplier: 10,
    marketValue: 1234567890.12,
    unrealizedPnl: -123456.78,
    margin: 987654.32,
    allocationPercent: 12.34,
  })),
  assets: Array.from({ length: 10 }, (_, index) => ({
    label: "资产项目 " + index + "（含附属设施与土地）",
    category: "类别 " + index,
    value: 1234567890.12,
  })),
  cashflow: Array.from({ length: 10 }, (_, index) => ({
    label: "收支项目 " + index,
    category: "类别 " + index,
    amount: index % 2 === 0 ? 12345678.9 : -9876543.21,
    isIncome: index % 2 === 0,
  })),
  liabilities: Array.from({ length: 10 }, (_, index) => ({
    label: "负债项目 " + index + "（含抵押与担保）",
    category: "类别 " + index,
    amount: 123456789.01,
    interestRate: 0.0375,
  })),
  trades: Array.from({ length: 30 }, (_, index) => ({
    dayIndex: 742652 - index,
    symbol: "SKYH" + (index % 12),
    side: index % 2 === 0 ? "long" : "short",
    quantity: 12500,
    price: 45.67,
    amount: 12345678.9,
    action: index % 3 === 0 ? "开仓" : "平仓",
  })),
});

/** 稀疏快照：持仓/资产等全部为空（空状态排版同样必须合理）。 */
export const makeSparseCitizen = (): CitizenFinanceSnapshot => ({
  ...makeFullCitizen(),
  revision: 1,
  statusMessage: "",
  positions: [],
  assets: [],
  cashflow: [],
  liabilities: [],
  trades: [],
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
});
