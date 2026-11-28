export type AssetKind = "stock" | "futures";
export type TradeSide = "long" | "short";
export type FillAction = "open" | "close" | "liquidation" | "reset";

export interface ExchangeAccount {
  startingCapital: number;
  cash: number;
  marginUsed: number;
  realizedPnl: number;
  totalFees: number;
  serviceFeeIncome: number;
  equity: number;
  availableMargin: number;
  maintenanceMargin: number;
  marginCall: boolean;
  /** 当前交易所等级（账户视角的冗余字段）。 */
  exchangeLevel?: number;
  unrealizedPnl: number;
  /**
   * 股票杠杆上限（`LEVERAGE-MARGIN-DESIGN.md` §三 A，默认 2.8）。
   *
   * ⚠️ **兼容位**：当前 writer 把它写在 `ext.stockLeverageCap`（核心 account 冻结），
   * 界面必须优先读 ext、这里只作旧快照回退。老快照两个都没有 ⇒ 按 2.8 显示
   * （宁可保守，不给出一个做不到的档位）。
   */
  stockLeverageCap?: number;
  /** 融资年利率（%，默认 8）。兼容位，优先读 `ext.financeRatePercent`。 */
  financeRatePercent?: number;
  /** 融资负债合计。兼容位，优先读 `ext.financeDebt`。 */
  financeDebt?: number;
  /** 累计融资利息（与银行贷款分账）。兼容位，优先读 `ext.financeInterestPaid`。 */
  financeInterestPaid?: number;
  /** 今日已计的融资利息。兼容位，优先读 `ext.financeInterestToday`。 */
  financeInterestToday?: number;
}

export interface AssetQuote {
  id: string;
  symbol: string;
  displayName: string;
  kind: AssetKind;
  price: number;
  previousClose: number;
  change: number;
  changePercent: number;
  bid: number;
  ask: number;
  volume: number;
  openInterest: number;
  /** 基期价格（估值上界与相对涨跌参考）。契约 §九 v1.3。 */
  basePrice: number;
  /** 总股本（股）。⚠️ 本模组市值是游戏化近似，不对应真实财务口径。 */
  shares: number;
  /** 市值 = 现价 × 总股本。 */
  marketCap: number;
  volatility: number;
  multiplier: number;
  marginRate: number;
  /**
   * 是否两融标的（`LEVERAGE-MARGIN-DESIGN.md` §三 A）。
   * false ⇒ 只能 1x 全额买入、不能做空；旧快照没有这个键 ⇒ 视为 true（与加限制前一致）。
   */
  marginable?: boolean;
  expiryDay: number;
  daysToExpiry: number;
  positionQuantity: number;
  positionSide: TradeSide;
  hasPosition: boolean;
  /** 股价异动监管：当前等级（0 正常 / 1 一般异动 / 2 严重异动）。 */
  abnormalMoveLevel?: number;
  /** 异动预告：还需上涨多少百分点触发（-1 数据不足 / -2 已异动）。 */
  percentToUpTrigger?: number;
  /** 异动预告：还需下跌多少百分点触发（-1 数据不足 / -2 已异动）。 */
  percentToDownTrigger?: number;
  /**
   * 本组预告距离对应的观察窗口（游戏日）：3 = 一般异动（累计偏离 ±20%）
   * / 5 = 严重异动（±60%）/ 0 或 -1 = 尚未算出。
   * 两个距离取的是"3 日与 5 日里更近的那个"，所以必须靠它区分口径。
   */
  abnormalWindowDays?: number;
  /** 异动预告触发类型：none / deviation / turnover / triggered。 */
  forecastTriggerKind?: string;
  /** 异动触发后市民/机构卖出锁定到期日（-1 未锁定）。⚠️ 玩家不受影响。 */
  abnormalLockedUntilDay?: number;
  /** 是否停牌（金融监管执行状态）。 */
  suspended?: boolean;
  /** 停牌原因（suspended 为 true 时有效）。 */
  suspendReason?: string;
  /** 本板块涨跌停幅度（%，界面直接显示）。 */
  priceLimitPercent?: number;
  /** 今日涨停价。 */
  dailyLimitUp?: number;
  /** 今日跌停价。 */
  dailyLimitDown?: number;
  /** 是否为本地挂牌公司（动态上市）。 */
  isLocalListing?: boolean;
  /**
   * **已退市**（被并购吸收，契约 §二十四 v3.5）：价格冻结在最后成交价、成交量恒为 0、
   * 不再进指数成分 / 龙虎榜，界面据此灰显并禁用下单（只保留平仓离场通道）。
   * 与"旧存档还没反推出股本"（shares 暂时为 0 但仍在交易）**不是一回事**，不能只看 shares。
   */
  delisted?: boolean;
  /**
   * **风险警示与退市状态**（参照上交所/深交所《股票上市规则》第九章）。
   * 0 = 正常上市，1 = ST（其他风险警示），2 = *ST（退市风险警示），
   * 3 = 退市整理期，4 = 终止上市。
   *
   * ⚠️ 与 `delisted` 的分工：`delisted` 是"已停止交易"（含并购吸收），
   * 而 `riskState = 3`（整理期）**仍在交易**、只是只能卖出。两者不能互相替代。
   */
  riskState?: number;
  /** 风险状态中文名（"正常上市" / "其他风险警示（ST）" / …）。 */
  riskStateName?: string;
  /** 名称前缀（'' / 'ST' / '*ST'）。⚠️ displayName 已经带上了它，这里是给单独上色用的。 */
  riskPrefix?: string;
  /** 最近一次状态变更原因（空串 = 无）。 */
  riskReason?: string;
  /** 进入当前状态的游戏日（-1 = 从未变更）。 */
  riskStateSinceDay?: number;
  /** 退市整理期剩余交易日数（不在整理期 = 0）。 */
  riskDelistingDaysRemaining?: number;
  /** 退市整理期已走过的交易日数（不在整理期 = 0）。 */
  riskDelistingDayIndex?: number;
  /** 整理期是否已进入"±10% 限制"阶段（前 2 日无涨跌幅限制 ⇒ false）。 */
  riskDelistingLimited?: boolean;
  /** 是否禁止新开仓（整理期 / 终止上市；平仓仍放行）。 */
  riskBlocksOpening?: boolean;
  /**
   * 上市初期还剩几个游戏日**不设涨跌幅限制**（0 = 已恢复限制 / 非新股）。
   * 与 `riskDelistingLimited` 是两回事：那里的"不限价"属于退市整理期，这里的属于新股上市。
   * 领域层已经按优先级合并过，界面只需展示。
   */
  listingNoLimitDays?: number;
  /** 限售股总量（股）。0 = 无限售股（非新股 / 已全部解禁）。限售期内谁都不能卖。 */
  restrictedShares?: number;
  /** 限售股占总股本的比例（%，0..100）。 */
  restrictedPercent?: number;
  /** 下一个限售解除日（游戏日序号）；-1 = 已全部解禁 / 非新股。 */
  restrictedReleaseDay?: number;
  /**
   * 自由流通股本（股）= 总股本 − 限售股。
   * ⚠️ 换手率的分母是它（不是总股本）；新股上市初期 70% 股本限售，
   * 用总股本做分母会把换手率稀释成极小值。
   */
  freeFloatShares?: number;
  /** 最近一条上市相关公告（空串 = 无；例：第 16 天其他原始股东限售股解禁）。 */
  listingNotice?: string;
  /**
   * 最近一条**股本事件公告**（上市公司增发 / 回购注销；空串 = 无）。
   *
   * 例：「XX 公司增发 A 股 1234.5 万股，增发价 8.5 元，总股本由 10000 万股增至 11234.5 万股」。
   * ⚠️ 与 `listingNotice` **分两条**：那条是"上市 / 解禁"，这条是"增发 / 回购注销"。
   * 由领域层 `CapitalActionRules` 生成，界面**不加任何操作按钮**（系统随机触发）。
   */
  capitalActionNotice?: string;
  /**
   * **可买量**（股，向下取整）= max(0, `shares` − `restrictedShares` − `heldByCitizens` − `heldByPlayer`)。
   *
   * ⚠️ 与下单闸门**同一个整数口径**（同一份 `ShareSupplyRules`），界面**不许自己重算**：
   * 一旦前端重算，"界面说能买 100 万、下单被拒"就会重现。
   * 期货不受总股本约束 ⇒ 按 `kind === 'stock'` 判断后再显示。
   */
  availableShares?: number;
  /** 玩家在该标的上的多头持仓（股）—— 共享可买池里"我持有 P"的那一项。 */
  heldByPlayer?: number;
  /** 市民/机构持仓（股）—— 共享可买池里"市民持有 C"的那一项。 */
  heldByCitizens?: number;
  /**
   * 板块代码：`main`（主板 ±10%）/ `riskWarning`（风险警示板 / ST ±5%）/ `growth`（成长板 ±20%）。
   *
   * ⚠️ **不要**拿 `priceLimitPercent === 20` 反推板块：全市场默认幅度可被监管改写
   * （默认改成 20% 时主板标的也会显示 20%）。这里下发的是 `Board` 枚举本身。
   */
  board?: string;
  /** 1 手的股数（股票恒为 100；期货 0 = 手数规则不适用）。 */
  lotSizeShares?: number;
  /** 最低买入手数（主板/ST 1 手、成长板 2 手；期货 0 = 不适用）。 */
  minBuyLots?: number;
  /** 最低买入股数（= `minBuyLots × lotSizeShares`：100 / 200；期货 0 = 不适用）。与下单闸门同源。 */
  minBuyShares?: number;
  /**
   * 散户（市民散户桶）能否**买入**该板块：成长板为 false（真实 A 股投资者适当性）。
   * **玩家不受该门槛约束**，因此界面不得据此禁用玩家的下单按钮。
   */
  retailCanBuy?: boolean;
  /**
   * 涨停方向封单股数（市民 + 玩家合计；`docs/SEALED-ORDER-DESIGN.md` §四）。
   * 只在涨跌幅限制生效时才有值；自由市场 / 幅度 0 时恒为 0（界面显示「—」）。
   */
  sealedBuyVolume?: number;
  /** 跌停方向封单股数（市民 + 玩家合计）。 */
  sealedSellVolume?: number;
  /**
   * 涨停封单里市民占的百分比（0..100）。玩家占比 = 100 − 它（所以不需要额外的玩家键）。
   * 无封单时为 0。
   */
  sealedBuyCitizenPercent?: number;
  /** 跌停封单里市民占的百分比（0..100）。玩家占比 = 100 − 它。 */
  sealedSellCitizenPercent?: number;
  /** 本交易日开盘价。 */
  sessionOpen: number;
  /** 本交易日最高价。 */
  sessionHigh: number;
  /** 本交易日最低价。 */
  sessionLow: number;
  /**
   * 扁平蜡烛序列，长度 = 5 * N。
   * 每 5 个数字为一根蜡烛：[开, 高, 低, 收, 量]，按时间从旧到新。
   * 默认设置下每根 = 1 个行情 tick = 5 游戏分钟（最细粒度，"分时"直接用这一串）。
   */
  candles: number[];
  /**
   * 与 `candles` **一一对应**的时刻（游戏分钟，绝对时间 = 天序号 × 1440 + 当天分钟数）。
   * 多周期重采样（5/15/30/60 分钟）与时间轴刻度都基于它；没有它只能按根数截窗口。
   */
  candleTimes: number[];
  /**
   * 日线（每游戏日一根），扁平格式与 `candles` 相同：长度 = 5 * N。
   * 「日K / 周K」用它重采样 —— 日内序列一天有 288 根、上限 240 根，聚合不出日线。
   */
  dailyCandles: number[];
  /** 与 `dailyCandles` 一一对应的时刻（游戏分钟，取当日 00:00）。 */
  dailyCandleTimes: number[];
  /** 本 tick 生效的市场深度：推动价格 1% 所需的名义金额。 */
  depthNotional: number;
  /** 当前尚未回归的临时冲击（百分比，正 = 价格高于冲击前）。 */
  impactPercent: number;
  /** 市民持有的该标的市值。 */
  citizenHoldingValue: number;
  /** 市民持有的该标的数量。 */
  citizenHoldingQuantity: number;
  /** 该标的占「全部市民持仓市值」的百分比（所有标的合计恰好 100）。 */
  citizenSharePercent: number;
  /** 市民持仓占该标的「未平仓合约市值」的百分比。 */
  citizenFloatPercent: number;
  unlocked: boolean;
  unlockDescription: string;
  unlockCurrent: number;
  unlockRequired: number;
  unlockProgress: number;
}

export interface ExchangeProgress {
  level: number;
  label: string;
  investmentGains: number;
  gainsRequiredForNext: number;
  gainsProgress: number;
  upgradeCost: number;
  upkeep: number;
  taxBonusPercent: number;
  maxLevel: boolean;
  canUpgrade: boolean;
  serviceUnlock: string;
  uniqueUnlock: string;
  totalUpkeepPaid: number;
  totalTaxBonus: number;
}

export interface PositionView {
  id: string;
  assetId: string;
  symbol: string;
  side: TradeSide;
  quantity: number;
  entryPrice: number;
  markPrice: number;
  multiplier: number;
  leverage: number;
  margin: number;
  unrealizedPnl: number;
  returnOnMargin: number;
  /**
   * 已被「平仓竞价单 / 隔夜平仓单」冻结的股数（未成交剩余量之和）。
   * 可平仓量 = quantity − frozenQuantity。旧版快照没有这个键 ⇒ undefined 按 0 处理。
   */
  frozenQuantity?: number;
  /**
   * 担保比例（%，`docs/LEVERAGE-MARGIN-DESIGN.md` §三 B）。
   *
   * ⚠️ **兼容位**：writer 不往持仓行里写这个键（核心 `positions[]` 冻结），
   * 逐仓两融数据走 `ext.positionFinance[].positionCollateralRatio`，界面按 `id` 合并进来。
   * 无负债的仓给 9999，界面显示「无负债」而不是一个天文数字。
   */
  collateralRatioPercent?: number;
  /** 该仓融资额（开仓名义 × (1 − 1/杠杆)）。全款仓为 0。兼容位，见 `ext.positionFinance[].positionBorrowed`。 */
  borrowed?: number;
  /** 该仓累计欠息（现金不够付息时滚动到这里，计入负债参与强平判定）。兼容位。 */
  accruedInterest?: number;
  /** 超限仓：老存档里杠杆高于当前股票上限，**只许减不许增**。兼容位。 */
  overCap?: boolean;
}

export interface FillView {
  id: string;
  symbol: string;
  side: TradeSide;
  action: FillAction;
  quantity: number;
  price: number;
  fee: number;
  /** 该笔成交的监管税（金融监管执行）。 */
  regulatorTax?: number;
  realizedPnl: number;
  dayIndex: number;
  message: string;
}

export interface FactorView {
  factor: string;
  label: string;
  value: number;
  impact: number;
}

/** 爆仓统计与当前风险。口径：维持保证金 = Σ|开仓价 × 数量 × 乘数| × 0.35，权益 < 维持保证金即强平。 */
export interface LiquidationStats {
  count: number;
  totalNotional: number;
  totalLoss: number;
  lastDayIndex: number;
  lastSymbol: string;
  marginUsed: number;
  maintenanceMargin: number;
  equity: number;
  riskSymbol: string;
  riskPercent: number;
  atRiskCount: number;
}

export const EMPTY_LIQUIDATIONS: LiquidationStats = {
  count: 0,
  totalNotional: 0,
  totalLoss: 0,
  lastDayIndex: -1,
  lastSymbol: "",
  marginUsed: 0,
  maintenanceMargin: 0,
  equity: 0,
  riskSymbol: "",
  riskPercent: 0,
  atRiskCount: 0,
};

/**
 * 大盘指数（天际线综合指数）。
 * 编制：固定权重拉氏指数 Index(t) = 1000 × Σ(wᵢ × pᵢ(t) / pᵢ(基期)) / Σwᵢ，
 * 权重取各标的市场深度，仅股票成分（期货不参与），起始点位恰好 1000。
 */
export interface MarketIndex {
  name: string;
  code: string;
  baseValue: number;
  value: number;
  previousClose: number;
  change: number;
  changePercent: number;
  sessionOpen: number;
  sessionHigh: number;
  sessionLow: number;
  constituentCount: number;
  advancers: number;
  decliners: number;
  unchanged: number;
  turnover: number;
  /**
   * 日收盘点位（**只有期货指数会下发**，见 futuresIndex.dailyClose）。
   *
   * 股票指数的日收盘等价于 previousClose，写入器不为它输出这个键 ⇒ 这里必须是可选的，
   * 否则就变成"类型上要求一个永远 undefined 的字段"。
   */
  dailyClose?: number;
  /** 最近最多 90 个 tick 的点位，由旧到新（期货指数为最多 120 点）。 */
  history: number[];
}

export const EMPTY_MARKET_INDEX: MarketIndex = {
  name: "",
  code: "",
  baseValue: 1000,
  value: 0,
  previousClose: 0,
  change: 0,
  changePercent: 0,
  sessionOpen: 0,
  sessionHigh: 0,
  sessionLow: 0,
  constituentCount: 0,
  advancers: 0,
  decliners: 0,
  unchanged: 0,
  turnover: 0,
  history: [],
};

/**
 * **期货指数**（v0.6.0）：与大盘指数并列但**完全独立**的第二条指数。
 *
 * 编制口径：`Index = 1000 × Σ(wᵢ·pᵢ/pᵢ₀) / (Σwᵢ × D)`，wᵢ = **持仓量**（openInterest，
 * 为 0 时退化为等权 1），pᵢ₀ = 合约基期价，D = 独立除数（成分增减 / 合约换月时修正）。
 * 成分 = 全部**在市期货**（停牌 / 退市除外），与股票指数没有任何共享状态。
 *
 * 无期货成分时为**哨兵 0**（真实点位恒 > 0），此时界面显示"暂无"而不是 0.00 点。
 */
export type FuturesIndex = MarketIndex;

export const EMPTY_FUTURES_INDEX: FuturesIndex = {
  ...EMPTY_MARKET_INDEX,
  name: "期货指数",
  code: "FUT",
  baseValue: 1000,
};

/** 突发事件模式（契约 §十 v1.4，三态）。 */
export type MarketEventMode = "off" | "random" | "manual";

/** 突发事件作用域：全市场 / 单个标的 / 行业板块。 */
export type MarketEventScope = "market" | "asset" | "sector";

/** 正在生效的突发事件（界面「事件」页签的一行）。 */
export interface MarketEventView {
  id: string;
  name: string;
  scope: MarketEventScope;
  /** 目标（单标的 id / 板块名；全市场为空串）。 */
  target: string;
  /** 方向：+1 利好（涨），-1 利空（跌）。 */
  direction: number;
  /** 幅度（%）。 */
  magnitudePercent: number;
  /** 剩余时长（游戏日）。 */
  remainingDays: number;
  /** 当前累计影响（相对幅度，0.021 = 已计入 +2.1%）。 */
  appliedImpact: number;
}

/**
 * 可手动触发的突发事件目录项（C# 侧只读适配 `MarketEventCatalog.All()`）。
 * 规则只有领域层一份，界面只负责渲染成按钮列表。
 */
export interface MarketEventOptionView {
  id: string;
  name: string;
  scope: MarketEventScope;
  /** sector 作用域的目标板块（Industry / Commerce…）；其余为空串。 */
  sector: string;
  direction: number;
  magnitudePercent: number;
  durationDays: number;
  summary: string;
}

/**
 * 一笔交割（结算）记录。
 * 契约：每 30 游戏日触发一次交割，市值超阈值的**非玩家**持仓被强制结算；
 * 玩家持仓**永不**被结算（`playerAffected` 恒为 false，界面必须写明"不含你的持仓"）。
 */
export interface SettlementRecordView {
  /** 交割发生的游戏日。 */
  dayIndex: number;
  /** 被强制结算的标的数（单条 ≤ 3）。 */
  assetCount: number;
  /** 被结算的总名义金额。 */
  totalNotional: number;
  /** 对市场的净影响（%，负值 = 净卖出压价）。 */
  netImpactPercent: number;
  /** 玩家是否受影响（恒 false：玩家豁免）。 */
  playerAffected: boolean;
}

/**
 * 市银行账户（契约 §十八）。
 * 全部 camelCase，与写入器 ExchangeSnapshotWriter.WriteCityBank 的 PropertyName 一一对应。
 */
export interface CityBankView {
  /** 玩家存款余额。 */
  deposit: number;
  /** 玩家借款余额（欠款）。 */
  loan: number;
  /** 最近一次结息的游戏日（-1 = 还没结过）。 */
  lastAccrualDay: number;
  /** 累计收到的存款利息。 */
  totalInterestEarned: number;
  /** 累计支付的借款利息。 */
  totalInterestPaid: number;
  /** 逾期天数（>0 表示欠款逾期，借款利率含惩罚）。 */
  overdueDays: number;
}

/**
 * 城市债券状态（契约 §十九，引擎侧新增；本界面暂未展示，仅为契约对齐而声明）。
 * camelCase，与 ExchangeSnapshotWriter.WriteCityBond 的 PropertyName 一一对应。
 */
export interface CityBondView {
  /** 是否已发行且未到期。 */
  active: boolean;
  /** 发行总额。 */
  issueTotal: number;
  /** 玩家持有额。 */
  playerHolding: number;
  /** 票面利率（%）。 */
  couponPercent: number;
  /** 发行日。 */
  issueDay: number;
  /** 到期日。 */
  maturityDay: number;
  /** 发行价格（%）。 */
  issuePricePercent: number;
  /** 累计已付票息。 */
  totalCouponPaid: number;
  /** 累计买入额。 */
  totalBought: number;
  /** 累计卖出额。 */
  totalSold: number;
  /** 市民合计持有面值。 */
  citizenHolding?: number;
  /** 累计付给市民的票息。 */
  citizenCouponPaid?: number;
}

/** 龙虎榜席位（契约第二十；界面暂未展示，先声明以对齐契约）。 */
export interface LeaderboardSeatView {
  name: string;
  amount: number;
  isPlayer: boolean;
}

/** 龙虎榜记录（最新在前）。reason 只有 change / turnover / cumulative 三值。 */
/** 一条「异常波动公告」（AbnormalMoveRules）。level：0 正常 / 1 一般 / 2 严重。 */
export interface AbnormalMoveNoticeView {
  dayIndex: number;
  assetId: string;
  symbol: string;
  level: number;
  reason: string;
  suspended: boolean;
  message: string;
  changePercent: number;
  turnoverPercent: number;
}

/**
 * 一条「股本事件公告」（上市公司增发 / 回购注销，见领域层 `CapitalActionRules`）。
 *
 * `kind`：`'offering'` = 增发（股本增加）/ `'buyback'` = 回购注销（股本减少）。
 * `shares` = **事件之后**的总股本，`sharesBefore` = 事件之前的总股本；
 * `sharesBefore - shares` 就是"增发 / 注销了多少股"（增发为正、回购为负）。
 */
export interface CapitalActionView {
  dayIndex: number;
  assetId: string;
  symbol: string;
  kind: string;
  /** 事件前的总股本（股）。 */
  sharesBefore: number;
  /** 事件**之后**的总股本（股）。 */
  shares: number;
  /** 事件后的限售股（增发限售 20% / 15 个游戏日）。 */
  restrictedShares: number;
  /** 事件后的自由流通股本（换手率分母）。 */
  freeFloatShares: number;
  /** 增发价 / 回购价（元）。 */
  price: number;
  /** 公告正文（中文，含"总股本由 A 增至/减至 B"）。 */
  message: string;
}

/** 股价异动面板的一行（ABNORMAL-TAB-CONTRACT.md 契约；百分比都是百分数）。 */
export interface AbnormalMoveRowView {
  assetId: string;
  symbol: string;
  name: string;
  price: number;
  changePercent: number;
  direction: string;
  windowDays: number;
  cumulativeDeviationPercent: number;
  detectedDay: number;
  releaseDay: number;
  released: boolean;
  severity: string;
  trigger: string;
  turnoverPercent: number;
  suspended: boolean;
  announcementTitle: string;
  announcementBody: string;
}

/** 股价异动面板（顶层快照键 abnormal）。 */
export interface AbnormalMovePanelView {
  ready: boolean;
  failureReason: string;
  rows: AbnormalMoveRowView[];
}

export interface LeaderboardRowView {
  dayIndex: number;
  assetId: string;
  symbol: string;
  reason: string;
  changePercent: number;
  turnoverPercent: number;
  cumulative3DayPercent: number;
  turnoverAmount: number;
  buySeats: LeaderboardSeatView[];
  sellSeats: LeaderboardSeatView[];
}

/** 市民贷款概况（契约第廿一 / 第廿三）。 */
export interface CitizenLoansView {
  borrowerCount: number;
  principalOutstanding: number;
  interestReceivable: number;
  /** 已付利息（市民累计支付，与 interestReceivable 配对；旧版快照缺 key）。 */
  interestPaid?: number;
  penaltyReceivable: number;
  overdueCount: number;
  recovered: number;
  badDebt: number;
  totalLent: number;
  recoveryRatePercent: number;
}

/** 待处置市民（拍卖前置）。 */
export interface PendingDisposalView {
  citizenId: string;
  owedPrincipal: number;
  owedInterest: number;
  owedPenalty: number;
  totalOwed: number;
  auctionableHoldingsValue: number;
  overdueDays: number;
}

/** 已执行的拍卖记录。 */
export interface AuctionRecordView {
  dayIndex: number;
  citizenId: string;
  claimed: number;
  recovered: number;
  writeOff: number;
}

/** 待审并购提案（契约第廿二）。 */
export interface MergerProposalView {
  proposalId: string;
  acquirerId: string;
  acquirerName: string;
  targetId: string;
  targetName: string;
  premiumPercent: number;
  newGroupName: string;
  proposedDay: number;
  acquirerMarketCap: number;
  targetMarketCap: number;
}

/** 已裁决并购记录。 */
export interface MergerRecordView {
  dayIndex: number;
  acquirerId: string;
  targetId: string;
  newGroupName: string;
  approved: boolean;
}

/** 借款市民明细一行（契约第廿三）。 */
export interface CitizenLoanBookRow {
  borrowerName: string;
  amount: number;
  day: number;
  termDays: number;
  ratePercent: number;
  paidInstallments: number;
  installmentTotal: number;
  outstandingPrincipal: number;
  interestReceivable: number;
  overdueDays: number;
}

/** 一家机构在**一只标的**上的持仓明细（改造 B，**真实股数**，不是折算值）。 */
/**
 * **5% 大股东锁定**的聚合视图（由快照上 9 个 `blockHolder*` 顶层键组装，界面只读）。
 *
 * 为什么要有它：玩家买入一只票到某个比例后会发现「卖不掉」，而界面上完全看不出原因 ——
 * A 股口径是「单一持仓达到总股本 5% 即成为大股东，锁定期内不得卖出」。
 * 这张卡片就是把「谁被锁了、锁到哪天」讲清楚，避免玩家把锁定当成 bug。
 *
 * 全部数字由 C# 算好下发，界面只做展示与组装（不做任何判定）。
 */
export interface BlockHolderView {
  /** 触发锁定的持股比例阈值（%，默认 5）。 */
  thresholdPercent: number;
  /** 锁定期长度（游戏日，默认 10）。 */
  lockDays: number;
  /** 当前有锁定持仓的标的数。 */
  lockedAssetCount: number;
  /** 三桶里各自被锁的仓位数。 */
  retailLockedCount: number;
  affluentLockedCount: number;
  institutionLockedCount: number;
  /** 三桶里最短的剩余锁定天数（无锁定给 -1）。 */
  retailMinRemainingDays: number;
  affluentMinRemainingDays: number;
  institutionMinRemainingDays: number;
}

export interface InstitutionHoldingRow {
  assetId?: string;
  symbol?: string;
  name?: string;
  /** 真实持股数（内部账本原值）。 */
  shares?: number;
  /** 持仓市值 = 股数 × 现价。 */
  value?: number;
  /** 占该股**总股本**的百分比（0..100；总股本未知 ⇒ 0）。 */
  sharePercentOfCompany?: number;
}

/**
 * 一家机构实体（改造 B）。
 *
 * `holdings` 是**真实逐标的股数**，最多 20 行（按市值降序）。
 * `locked` / `lockedUntilDay` = 该家是否被"逐家 5% 限售"或"桶级异动锁定"锁住。
 */
export interface InstitutionRow {
  id?: string;
  name?: string;
  cash?: number;
  holdingsValue?: number;
  totalAssets?: number;
  riskAppetite?: number;
  /** any / mainOnly / growthOnly */
  preferredBoard?: string;
  locked?: boolean;
  lockedUntilDay?: number;
  sinceDay?: number;
  holdings?: InstitutionHoldingRow[];
}

export interface ExchangeSnapshot {
  revision: number;  cityName: string;
  isPaused: boolean;
  marketOpen: boolean;
  /**
   * **遗留字段（v0.5.5 起不再拦截任何功能）**：C# 侧仍按 `officeBuildingCount > 0` 写入，
   * 快照契约里保留该键（verify-snapshot 仍然校验它），但界面**不得**再用它禁用下单 /
   * 市银行 / 市民贷款 —— 建筑只是增益（手续费折扣、授信加成），不是门槛。
   */
  buildingReady: boolean;
  officeBuildingCount: number;
  liquidity: number;
  citizenParticipation: number;
  citizenNetFlow: number;
  activeCitizenTraders: number;
  citizenServiceFees: number;
  /**
   * 市民与机构总持仓 / 交易冻结额（契约 §三十四 v1.0，**全市场聚合 8 项**）。
   * 市值口径 = 股数 × 当前价；三桶 = 散户 / 大户 / 机构，合计 = 三者之和。
   * **全部可选**：旧版 C# 快照没有这些 key ⇒ 保持 undefined ⇒ 银行面板整块隐藏（优雅降级）。
   */
  citizenHoldingsValueRetail?: number;
  citizenHoldingsValueAffluent?: number;
  citizenHoldingsValueInstitution?: number;
  citizenHoldingsValueTotal?: number;
  citizenFrozenValueRetail?: number;
  citizenFrozenValueAffluent?: number;
  citizenFrozenValueInstitution?: number;
  citizenFrozenValueTotal?: number;
  /**
   * 市民 / 机构**真实资金池**（改造 A，**全市场聚合 13 项**）。
   *
   * 口径：三个桶各有真实现金，买入必须先有钱（不够就缩量），卖出所得（扣手续费后）打进现金；
   * 每个游戏日按城市经济指标结算「收入 − 支出」。
   * * 总资产 = 现金 + 持仓市值（持仓市值沿用上面的 `citizenHoldingsValue*`，不重复下发）；
   * * `citizenCashEngaged === false` ⇒ 资金池未启用（旧存档 / 旧版主模组）⇒ 界面**不要**
   *   把现金列渲染成 0，而是整组隐藏（避免把"没启用"伪装成"没钱"）；
   * * **全部可选**：旧版 C# 快照没有这些 key ⇒ undefined ⇒ 优雅降级。
   */
  citizenCashRetail?: number;
  citizenCashAffluent?: number;
  citizenCashInstitution?: number;
  citizenCashTotal?: number;
  citizenAssetsRetail?: number;
  citizenAssetsAffluent?: number;
  citizenAssetsInstitution?: number;
  citizenAssetsTotal?: number;
  citizenDailyIncome?: number;
  citizenDailyExpense?: number;
  citizenDailyNetInflow?: number;
  citizenFeePaidTotal?: number;
  citizenCashEngaged?: boolean;
  /**
   * **机构实体化**（改造 B）：每家机构一行 + **真实逐标的持仓**。
   *
   * 与上面的三桶聚合值不同：这里读到的是"具体某家机构持有了哪些标的、多少股"的**真实账本**
   * （不是"聚合市值 × 权重"折算出来的显示值）。`holdings` 只下发按市值降序的**前 20 大持仓**，
   * 因此键数随机构数量（≤ 8）增长，不随标的数量增长。
   *
   * * `preferredBoard` = any / mainOnly / growthOnly；
   * * `locked` 为真表示该机构被"逐家 5% 限售"或"桶级异动锁定"锁住，`lockedUntilDay` 是到期日；
   * * `citizenInstitutionEntityValue` = 各家持仓之和（与三桶口径的机构值分开，语义不同）。
   */
  institutions?: InstitutionRow[];
  citizenInstitutionEntityValue?: number;
  institutionNotice?: string;
  /**
   * **5% 持股锁定**（"单个市民或机构持股超过总股本 5% ⇒ 10 天内不得卖出"）的**聚合 9 项**。
   *
   * ⚠️ 这是**简化**：本模组的市民持仓是全城一个聚合股数，没有逐人账本，因此把三桶
   * （散户 / 大户 / 机构）当成三个"持有人"。某桶持股 ÷ **总股本** > 5% ⇒ 该桶 10 个游戏日内
   * 不得减持（增量买入仍允许）；**玩家完全不受影响**（玩家走 Position，从不进三桶）。
   *
   * * 阈值 5% / 锁定期 10 天由领域层常量下发（界面**不要**硬编码）；
   * * `*LockedCount` = 该桶正在锁定的标的数；`*MinRemainingDays` = 其中剩余天数最少的那个（无锁定 = 0）。
   * * **全部可选**：旧版 C# 快照没有这些 key ⇒ undefined ⇒ 卡片不显示锁定行（优雅降级）。
   */
  blockHolderThresholdPercent?: number;
  blockHolderLockDays?: number;
  blockHolderLockedAssetCount?: number;
  blockHolderRetailLockedCount?: number;
  blockHolderAffluentLockedCount?: number;
  blockHolderInstitutionLockedCount?: number;
  blockHolderRetailMinRemainingDays?: number;
  blockHolderAffluentMinRemainingDays?: number;
  blockHolderInstitutionMinRemainingDays?: number;
  tradingFeePercent: number;
  /** 当前市民交易手续费率，单位 %。 */
  citizenFeePercent: number;
  marketIndex: MarketIndex;
  /**
   * **期货指数**（v0.6.0）：与 marketIndex 并列、但成分（只含期货）/ 权重（持仓量）/
   * 除数 / 历史完全独立的第二条指数。
   *
   * **可选**：旧版 C# 快照（0.6.0 之前）没有这个键 ⇒ 界面回落到 EMPTY_FUTURES_INDEX，
   * 显示"暂无"而不是把 undefined 当 0 画出错误的走势。
   */
  futuresIndex?: FuturesIndex;
  liquidations: LiquidationStats;
  exchange: ExchangeProgress;
  account: ExchangeAccount;
  /**
   * 交易所账户余额（契约「拆账」）：钱包软上限 190 亿之外的钱，long 口径没有上限。
   * 总资产 = account.cash（钱包）+ exchangeReserve。
   * **可选**：旧版 C# 快照没有该 key ⇒ 界面按 0 处理（与拆分前完全一致）。
   */
  exchangeReserve?: number;
  assets: AssetQuote[];
  positions: PositionView[];
  fills: FillView[];
  factors: FactorView[];
  statusMessage: string;
  /**
   * 交易时段闸门状态（契约 §八：0=不限时段 1=交易中 2=午间休市 3=已收盘 5=尚未开盘）。
   *
   * **4 = 周末休市 是遗留值**：v0.5.5 起周末不再休市，C# 永远不会再下发 4；
   * 界面读到 4 时按「非交易时段」处理即可（老快照兼容），**不得**再据此显示"周末休市"。
   */
  tradingSessionState: number;
  /**
   * 时钟绑定状态（契约 §八 v1.3）。**界面不得再用 `auctionPhase === 0` 反推"时钟连上没连上"**：
   * 0 既代表"未连接时钟"也代表"非交易时段"，这正是玩家看到"非交易时段也显示未连接游戏时钟"的原因。
   *
   * 旧版 C# 快照没有这些 key ⇒ undefined ⇒ 界面按"旧行为"降级（优雅降级，不崩）。
   */
  clockReady?: boolean;
  /** 时钟是否为**推算值**（拿不到 GetCurrentDateTime 时的兜底；界面必须标注"推算值"）。 */
  clockInferred?: boolean;
  /** 时钟来源（`TimeSystem.GetCurrentDateTime` / `TimeSystem.normalizedTime` / `last-known`）。 */
  clockSource?: string;
  /** 时钟**不可用**的原因（可用时为空串；界面显示「时钟不可用：<原因>」）。 */
  clockUnavailableReason?: string;
  /** 状态条一行总汇：`游戏时钟已连接（…）· 周二 10:00 · 交易中（至 11:30）`。 */
  clockStatus?: string;
  /** 当前是否处于**期货夜盘**（21:00–02:30；股票/基金没有夜盘）。 */
  nightSession?: boolean;
  /** 当前游戏时钟的星期（0=周日 … 6=周六）。 */
  tradingSessionDayOfWeek?: number;
  /** 当前游戏时刻（一天内的分钟数 0..1439）。 */
  tradingSessionMinutes?: number;
  /** 状态文案，如「交易中：上午盘（至 11:30）」「非交易时段：已收盘（下次开盘 明日 09:15）」。 */
  tradingSessionLabel: string;
  /** 下一次开盘时间（已开盘为空串）。 */
  tradingSessionNextOpen: string;
  /** 当前是否允许下单。 */
  tradingSessionOpen: boolean;
  /** 时段限制开关的当前态（与设置页同源）。 */
  tradingSessionEnabled: boolean;
  /** **遗留键**：v0.5.5 起「周末休市」已取消，C# 恒写 false，界面不再据此显示任何"周末"文案。 */
  closeOnWeekends: boolean;
  /** 突发事件模式：off / random / manual（契约 §十 v1.4）。 */
  marketEventMode: MarketEventMode;
  /** 正在生效的突发事件列表。 */
  marketEvents: MarketEventView[];
  /** 可手动触发的突发事件目录（「玩家控制」模式下的可选按钮列表）。 */
  marketEventOptions: MarketEventOptionView[];
  /**
   * 交割日（结算）六个字段：**全部可选**。
   * 旧版 C# 快照没有这些 key ⇒ 保持 undefined ⇒ 界面整块隐藏（优雅降级，不崩）。
   * JSON key 与写入器的 `PropertyName("…")` 一致，统一 camelCase。
   */
  settlementEnabled?: boolean;
  /** 距下一个交割日还有几天；关闭时为 -1。 */
  settlementDaysUntilNext?: number;
  /** 预计被结算的标的数。 */
  settlementEstimateCount?: number;
  /** 预计被结算的总名义金额。 */
  settlementEstimateNotional?: number;
  /** 分批执行中的待结算项数（>0 = 结算进行中）。 */
  settlementPendingCount?: number;
  /** 最近交割记录（最多 12 条，**旧的在前**）。 */
  settlementRecords?: SettlementRecordView[];
  /**
   * 市银行（契约 §十八）：**全部可选**，旧版 C# 快照没有这些 key 时保持 undefined ⇒
   * 银行页签整块显示"暂不可用"，不崩。
   */
  cityBank?: CityBankView | null;
  /** 当前存款利率（% 年化）。 */
  bankDepositRatePercent?: number;
  /** 当前借款利率（% 年化，含逾期惩罚）。 */
  bankLoanRatePercent?: number;
  /** 剩余授信额度。 */
  bankAvailableCredit?: number;
  /** 城市信誉（0..1，界面显示为 0–100 分）。 */
  bankCreditScore?: number;
  /** 最近一次银行操作的结果码（ok / disabled / invalidAmount / …）；空 = 还没操作过。 */
  lastBankOperationStatus?: string;
  /** 最近一次银行操作的金额（0 = 还没操作过）。 */
  lastBankOperationAmount?: number;
  /** 金融监管累计回笼资金（契约：子项目「金融监管」统计用）。 */
  regulatorCollectedTotal?: number;
  /** 已上市（本地挂牌）公司数量。 */
  listedCompanyCount?: number;
  /** 全市场熔断状态：true 时界面显示「熔断中」并解释原因。 */
  marketHalted?: boolean;
  /** 熔断原因（marketHalted 为 true 时有效）。 */
  haltReason?: string;
  /** 城市债券状态（契约 §十九）。 */
  cityBond?: CityBondView | null;
  /** 当前债券价格（%）。 */
  bondPricePercent?: number;
  /** 当前债券到期收益率（%）。 */
  bondYieldPercent?: number;
  /** 距到期天数。 */
  bondDaysToMaturity?: number;
  /** 本期发行上限。 */
  bondIssueCap?: number;
  /** 最近一次债券操作结果码。 */
  lastBondOperationStatus?: string;
  /** 最近一次债券操作的金额。 */
  lastBondOperationAmount?: number;
  /** 市民最近一次债券净流入（正 = 净买入 / 负 = 净卖出）。 */
  bondCitizenFlow?: number;
  /** 审批方式：0 = 自动，1 = 玩家。 */
  loanApprovalMode?: number;
  /** 待审申请（≤20）。 */
  loanPendingApplications?: {
    applicationId: string;
    borrowerName: string;
    amount: number;
    termDays: number;
    ratePercent: number;
    day: number;
  }[];
  /** 待审笔数。 */
  loanPendingCount?: number;
  /** 审批历史（≤100）。 */
  loanApprovalHistory?: {
    day: number;
    borrowerName: string;
    amount: number;
    decision: string;
    reason: string;
  }[];
  /** 最近一次审批操作结果码。 */
  lastLoanApprovalStatus?: string;
  /** 借款市民明细（最多 50 条）。 */
  citizenLoanBook?: CitizenLoanBookRow[];
  /** 借款市民总数。 */
  citizenLoanBookCount?: number;
  /** 拍南标的数量（0 ⇒ 整节不显示）。 */
  loanAuctionAssetCount?: number;
  /** 拍卖标的市值。 */
  loanAuctionMarketValue?: number;
  /** 应收（债权本息）。 */
  loanAuctionClaim?: number;
  /** 预计回收。 */
  loanAuctionExpectedRecovery?: number;
  /** 折价（%）。 */
  loanAuctionHaircutPercent?: number;
  /** 覆盖度（%）。 */
  loanAuctionCoveragePercent?: number;
  /** 当前第几期（0 = 未开始）。 */
  loanInstallmentIndex?: number;
  /** 总期数。 */
  loanInstallmentTotal?: number;
  /** 下一期到期日（-1 = 无）。 */
  loanNextInstallmentDay?: number;
  /** 逾期天数。 */
  loanOverdueDays?: number;
  /** 本期应还。 */
  loanPeriodDue?: number;
  /** 提前还款违约金。 */
  loanPrepaymentPenalty?: number;
  /** 市民贷款年利率（%）。 */
  citizenLoanRatePercent?: number;
  /** 市民贷款期限（天）。 */
  citizenLoanTermDays?: number;
  /** 龙虎榜记录（最新在前；关闭时段限制时为空数组）。 */
  abnormalMoveNotices?: AbnormalMoveNoticeView[];
  /**
   * 上市公司增发 / 回购注销公告（旧 → 新）。
   * 系统随机触发（同股 20 游戏日 / 每日 1 次 / 每 12 游戏日 3 次），界面**没有**操作按钮。
   */
  capitalActions?: CapitalActionView[];
  abnormal?: AbnormalMovePanelView;
  leaderboard?: LeaderboardRowView[];
  /** 待审并购提案列表。 */
  mergerProposals?: MergerProposalView[];
  /** 已裁决并购记录。 */
  mergerRecords?: MergerRecordView[];
  /** 待审并购笔数。 */
  mergerPendingCount?: number;
  /** 是否"需批准"模式（false = 当前设置允许自动通过）。 */
  mergerApprovalRequired?: boolean;
  /** 最近一次并购操作结果码。 */
  lastMergerStatus?: string;
  /** 市民贷款概况（契约第廿一）。 */
  citizenLoans?: CitizenLoansView | null;
  /** 待处置市民列表。 */
  pendingDisposals?: PendingDisposalView[];
  /** 已执行的拍卖记录。 */
  auctionRecords?: AuctionRecordView[];
  /** 当前是否允许拍卖。 */
  auctionAvailable?: boolean;
  /** 是否处于"需批准"模式（false = 引擎自动处置）。 */
  auctionRequireApproval?: boolean;
  /** 待处置笔数。 */
  auctionPendingCount?: number;
  /** 最近一次拍卖结果码。 */
  lastAuctionStatus?: string;
  /** 最近一次拍卖回收金额。 */
  lastAuctionRecovered?: number;
  /** 最近一次拍卖核销（坏账）金额。 */
  lastAuctionWriteOff?: number;
  /** 龙虎榜当前是否生效（时段限制 + 独立开关都开才 true）。 */
  leaderboardEnabled?: boolean;
  /** 龙虎榜滚动保留交易日数。 */
  leaderboardKeepDays?: number;
  /** 当前生效的「涨跌幅」上榜阈值（%），空态文案用；缺失时由 UI 兜底。 */
  leaderboardChangePercent?: number;
  /** 当前生效的「换手率」上榜阈值（%），空态文案用；缺失时由 UI 兜底。 */
  leaderboardTurnoverPercent?: number;
  /**
   * 集合竞价 + 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md §五）。
   * **全部可选**：旧版 C# 快照没有这些 key ⇒ 界面整块隐藏（优雅降级，不崩）。
   */
  /** 当前集合竞价阶段：0 未启用 / 1 隔夜挂单 / 2 可撤单 / 3 不可撤 / 4 静默 / 5 连续竞价。 */
  auctionPhase?: number;
  /** 阶段文案（「集合竞价（可撤单）剩余 X 分钟」），由领域层算好，界面**不得自算**。 */
  auctionPhaseLabel?: string;
  /** 本阶段剩余分钟数。 */
  auctionRemainingMinutes?: number;
  /** 选中标的的虚拟撮合价（无挂单 = 昨收）。 */
  auctionVirtualPrice?: number;
  /** 选中标的的虚拟成交量。 */
  auctionVirtualVolume?: number;
  /** 选中标的的未匹配量。 */
  auctionUnmatchedVolume?: number;
  /** 选中标的的挂单簿不平衡度（−1..+1，正 = 偏买）。 */
  auctionImbalance?: number;
  /** 隔夜挂单笔数（「挂单」页签单独一栏）。 */
  overnightOrderCount?: number;
  /** 全部活动挂单（玩家在前）。 */
  auctionOrders?: AuctionOrderRowView[];
  /**
   * 涨跌停封单合计（`docs/SEALED-ORDER-DESIGN.md` §四）。
   * **单位万元**；界面要「亿元」时除以 10000。封单不生效时恒为 0，界面显示「—」。
   */
  sealedBuyValueTotal?: number;
  /** 全市场跌停方向封单市值合计（万元）。 */
  sealedSellValueTotal?: number;
  /**
   * **玩家自己的**封单（每笔一行，含 orderId ⇒ 可撤）。
   *
   * 以前只有每标的的聚合封单量 + 市民占比，界面拿不到 orderId ⇒ 撤单按钮无从下手
   * （玩家反馈"下了涨跌停封单之后没办法撤单"）。只出玩家那几笔，市民封单不在此列表。
   */
  playerSealedOrders?: PlayerSealedOrderRowView[];

  /**
   * **扩展区**（契约 B，见 `docs/SNAPSHOT-CONTRACT.md`）。
   *
   * 新功能的键都住在这里，键名登记在 `tools/snapshot-ext-keys.txt`：
   * · 老版本界面根本不读 `ext`，所以加键不会把老界面搞崩；
   * · 键不计入 401 核心键，加/删不用重跑基线；
   * · 每个可选字段都要 `?`，读的时候一律 `?.` + 兜底（这里可能整个不存在）。
   */
  ext?: ExchangeSnapshotExt;
}

/** 快照扩展区的内容（契约 B）。字段全部可选 —— 缺字段就当作"这个功能还没数据"。 */
export interface ExchangeSnapshotExt {
  /**
   * 全局「当前游戏日索引」（T-20261106-015）。
   *
   * 供前端算冷却/已持天数（如 `directorSeatNextReadyDay − currentDay`、大宗锁定期剩余）。
   * 取代过去散在各 Panel 里的 `currentDay={0}` 硬编码。
   * 缺字段（老存档 / 快照未接）⇒ undefined ⇒ 界面显示「—」而不是 0，
   * 免得把「还没到那天」误显示成「今天」。
   * **用的时候必须显式判断**：`currentDay > 0` 才算得出差值，否则退回绝对日
   * （`冷却至 D745110`）—— 拿 0 去减 745110 会得到天文数字，而这种错不会触发任何审计。
   */
  currentDay?: number;
  /**
   * **可转债**（玩法 E，`CONVERTIBLE-BOND-DESIGN.md` §十一）：每只正股最多一张转债。
   *
   * 玩法一句话：跌有债底（到期按面值兑付 + 票息）、涨可转股（转股价值 > 面值就划算）。
   * 票息只有同评级城投债的 60%，换来的是"正股涨过转股价可按面值换成股票"这条期权。
   *
   * 全部判断数字（转股价 / 转换比例 / 转股价值 / 剩余天数 / 两条连击）由 C# 算好下发，
   * 界面只做「转股价值 vs 面值」这一个比较。
   */
  convertibleBonds?: ConvertibleBondRowView[];
  /** 政策评估（第一批 ②）：每项政策变更的前后 20 日对比，新 → 旧。 */
  policyImpact?: PolicyImpactRowView[];
  /**
   * 最近一次「提议公司行动」的结果文案（第一批 ③ 收敛版）。
   * 空字符串 = 本次存档还没提过。界面直接显示，不做任何翻译/重排。
   */
  lastCapitalActionStatus?: string;
  /** 分红记录（第二批 ⑥）：最近 8 次派息，旧 → 新。 */
  dividends?: DividendRowView[];
  /**
   * **并购套利**（第二批 ⑦）每只标的的当前套利窗口，一行一只。
   *
   * 全部字段由 C# 的 `MergerArbitrageRules` 算好，界面**不得自算**（重算会与引擎口径分叉）。
   * 概率永远 < 100%，失败会跌回 `mergerStandalonePrice` —— 折价是承担失败风险的报酬。
   */
  mergerArbitrage?: MergerArbitrageRowView[];
  /**
   * **股票期权链**（0.6.9 之后的新玩法）：一份扁平合约数组，一行一张合约。
   *
   * 定价与判定全部由 C# 的 `OptionRules` 算好，界面**不得自算**
   * （前端复刻 Black-Scholes 会造成第二真相源，两边迟早分叉）。
   * 老存档 / 引擎尚未接入时整个键不存在 ⇒ 界面走空态，绝不显示 0 值假报价。
   */
  optionChain?: OptionChainRowView[];
  /**
   * **玩家手上的期权**（`ExchangeStore.ReadOptionPositions()` 的镜像），一行一张合约。
   *
   * 与 `optionChain` 的分工：`optionChain` 是"能买什么"（全市场报价），
   * `options` 是"我已经买了什么"（持仓 + 盯市 + 盈亏）。两者都由 C# 算好，界面不自算。
   */
  options?: OptionPositionRowView[];
  /** 累计权利金支出（玩家付给做市方，审计用）。 */
  optionTotalPremiumIn?: number;
  /** 累计到期赔付（做市方赔给玩家）。 */
  optionTotalPayoutOut?: number;
  /** 因做市方现金不足没赔出去的部分（正常存档应为 0）。 */
  optionShortfall?: number;
  /**
   * **最近财报**（季度披露，旧 → 新，最多 12 条）。
   *
   * 超预期 / P/E / 估值锚系数 / 定性标签全部由 C# 的 `EarningsRules` 算好，
   * 界面**不得自算**：前端按阈值重拼标签，等阈值一改就和引擎分叉。
   * 老存档 / 快照未接时整个键不存在 ⇒ 界面走空态，绝不显示 0 值假 EPS。
   */
  earnings?: EarningsRowView[];
  /**
   * **在途业绩预告**（披露前 5 个游戏日出现）。
   *
   * 与 `earnings` 的分工：这是"还没发生、可以埋伏"，`earnings` 是"已经发生、用于复盘"。
   * 披露当日该行会从本数组消失并落到 `earnings` 最后一条。
   */
  earningsGuidance?: EarningsGuidanceRowView[];
  /**
   * **打新**（一级市场）：一只新股一行，**同时承载"市场在卖什么"与"我申了多少"**。
   *
   * 为什么是一个数组而不是两个（与 2026-11-05 20:1x 的落地实现对齐）：
   * `ExchangeStore.ReadIpoRowsLocked` 遍历的是**全部** `IpoIssueStateData`，
   * 其中 `ipoSigns == 0` 的行就是"还没申购的招股"，`> 0` 的行就是"我的申购记录"。
   * 所以界面只需按这一个字段过滤出两张表，不需要第二份数组 —— 也就不会出现
   * "招股表说 32 倍超购、申购记录说 20 倍"这种两份数据打架的情况。
   *
   * 合计（冻结合计 / 待上市市值 / 未结算笔数）由界面 **求和** 得出，不再单独占键：
   * 求和是算术，不是规则推导，不会与引擎分叉。
   *
   * 老存档 / 快照未接时整个键不存在 ⇒ 界面走空态，绝不显示 0 值假发行价。
   */
  ipo?: IpoRowView[];
  ipoSubscriptions?: IpoSubscriptionRowView[];
  ipoFrozenTotal?: number;
  ipoAllottedTotal?: number;
  ipoPendingCount?: number;
  /**
   * **股票杠杆上限**（`LEVERAGE-MARGIN-DESIGN.md` §三 A，默认 2.8）。
   *
   * ⚠️ 这几个两融键只住在 `ext` 里，**不在核心 `account` 上** ——
   * `ExchangeSnapshotWriter.cs:408-419` 把它们写在 ext 区（401 核心键冻结）。
   * 界面若去读 `account.stockLeverageCap` / `account.financeDebt` 会永远是 undefined，
   * 表现就是「融资行不显示、担保比例列空白」，且不报任何错。
   */
  stockLeverageCap?: number;
  /** 融资年利率（%，默认 8）。 */
  financeRatePercent?: number;
  /** 融资负债合计（所有仓 borrowed 之和）。 */
  financeDebt?: number;
  /** 累计融资利息 —— 与银行贷款利息**分账**，否则审计分不清是哪一种。 */
  financeInterestPaid?: number;
  /** 今日已计的融资利息。 */
  financeInterestToday?: number;
  /**
   * **逐仓两融数据**（只含有负债 / 有欠息 / 超限的仓，避免每帧打一堆 0）。
   *
   * 按 `positionId` 与 `positions[]` 合并 —— 没出现在这里的仓就是**全款仓**（无负债），
   * 界面应保持"无负债"语义（担保比例 9999），而不是当成 0% 的危险仓。
   */
  positionFinance?: PositionFinanceRowView[];

  // ===== 第二批玩法（A 董事席位 / B 分批出货 / C 接大宗 / D 定投）=====
  // 四组键全部由 `ExchangeSnapshotWriter` 的 WriteDirectorSeats / WriteSellPlans /
  // WriteDip / WriteBlockTrades 下发（字段名逐字对齐，见各方法的注释）。
  /**
   * **董事席位**（玩法 A）：一行一个已占席位。空数组也发 ⇒ 前端显示「持股 5% 后可占席」引导。
   *
   * 与 `blockHolder*`（5% 举牌锁）**不是一回事**：举牌锁是「不能卖」，席位是「能否决」。
   * 两个阈值都挂在 5%，但一个限制你的操作、一个给你权力，界面上必须分开讲。
   */
  directorSeats?: DirectorSeatRowView[];
  /** **分批出货**（玩法 B）：一行一张在途卖单。 */
  sellPlans?: SellPlanRowView[];
  /**
   * **指数定投**（玩法 D）：**单对象**（不是数组 —— 一个人同时只跑一份定投）。
   * 未开启也发整块（`dipPlanEnabled = false` + 空标的），前端据此显示开启引导。
   */
  dip?: DipRowView;
  /** **大宗折价接单**（玩法 C）：一行一笔可接单。 */
  blockTrades?: BlockTradeRowView[];
  /**
   * **基金经理（轻量版）**：每只基金一行。
   *
   * 基金只持现金，NAV / 费用 / 盈亏全部由 C# FundRules 算好；前端不得自算。
   * 老快照缺失 ⇒ undefined ⇒ 空态引导，绝不显示 0 值假净值。
   */
  funds?: FundRowView[];
  /** 基金数量上限（固定 3）。 */
  fundLimit?: number;
  /** 基金解锁的交易所等级（固定 3）。 */
  fundUnlockLevel?: number;
  /** 市民资金池是否启用（0/1）；未启用时外部申购/赎回与盈亏对冲暂停。 */
  fundPoolAvailable?: number;
  /**
   * A010：本城市自动存档是否已暂停（0/1）。读档失败（损坏/空档/版本过高）时
   * 持久层 SuspendSaves 保护原文件不写穿，前端据此显示「进度不再写入」警告横幅。
   * 老快照缺失 ⇒ undefined ⇒ 不显示（与旧版行为一致）。
   */
  saveSuspended?: number;

  // ===== 城市托底基金（真实持仓，2026-11-29）=====
  // 与基金经理的模拟现金仓完全分开：这里持有真实股份，已占用总股本可买池。
  // 金额 / 百分比全部由 C# BackstopFundRules 算好，前端只展示与回填计划表单。
  /** 自动托底是否启用（0/1）。默认 0：额度已就位，需玩家保存计划并启用。 */
  backstopEnabled?: number;
  /** 托底额度（默认 1 万亿）。 */
  backstopCreditLimit?: number;
  /** 尚未买入的可用资金。 */
  backstopCash?: number;
  /** 当前持仓市值。 */
  backstopHoldingsValue?: number;
  /** 基金总资产 = 现金 + 持仓市值。 */
  backstopTotalAsset?: number;
  /** 累计盈亏 = 总资产 − 初始额度。 */
  backstopTotalPnl?: number;
  /** 当日盈亏（按日结时的总资产差）。 */
  backstopDayPnl?: number;
  /** 已实现盈亏（卖出 / 退市清算 / 并购折现累计）。 */
  backstopRealizedPnl?: number;
  /** 累计股息收入（真实持仓参与派息）。 */
  backstopDividendCash?: number;
  /** 累计印花税支出。 */
  backstopStampDutyPaid?: number;
  /** 触发买入的日内跌幅（%，相对昨收）。 */
  backstopBuyTriggerPercent?: number;
  /** 单日买入预算。 */
  backstopDailyBuyBudget?: number;
  /** 单只持仓上限（占总股本 %）。 */
  backstopMaxHoldingPercent?: number;
  /** 止盈线（%）。 */
  backstopTakeProfitPercent?: number;
  /** 单日卖出预算。 */
  backstopDailySellBudget?: number;
  /** 当前持仓只数（明细最多下发 40 行）。 */
  backstopHoldingCount?: number;
  /** 最近一次日结买入只数。 */
  backstopLastBuyCount?: number;
  /** 最近一次日结卖出只数。 */
  backstopLastSellCount?: number;
  /** 最近一次日结买入金额。 */
  backstopLastBuyNotional?: number;
  /** 最近一次日结卖出金额。 */
  backstopLastSellNotional?: number;
  /** 最近一次日结状态提示。 */
  backstopNotice?: string;
  /** 持仓明细：按市值降序，最多 40 行。 */
  backstopHoldings?: BackstopHoldingRowView[];
}

/** 城市托底基金的一笔真实持仓（`ext.backstopHoldings` 数组元素）。 */
export interface BackstopHoldingRowView {
  backstopAssetId: string;
  backstopSymbol: string;
  backstopName: string;
  backstopShares: number;
  backstopAvgCost: number;
  backstopPrice: number;
  backstopMarketValue: number;
  backstopPnl: number;
  backstopPnlPercent: number;
  /** 该标的占总股本的比例（%）。 */
  backstopHeldPercent: number;
  /** 该标的占托底基金持仓市值的比例（%）。 */
  backstopWeightPercent: number;
  backstopFirstBuyDay: number;
  backstopLastTradeDay: number;
}

/** 一个仓位的两融状态（`ext.positionFinance` 数组元素）。 */
export interface PositionFinanceRowView {
  /** 与 `PositionView.id` 对应的持仓 id（合并键）。 */
  positionId: string;
  /** 该仓融资额（开仓名义 × (1 − 1/杠杆)）。 */
  positionBorrowed: number;
  /** 该仓累计欠息（现金不够付息时滚动到这里，计入负债参与强平判定）。 */
  positionAccruedInterest: number;
  /** 担保比例（%）= 市值 ÷ (融资负债 + 欠息)；C# 对全款仓给 9999 ⇒ 界面显示「无负债」。 */
  positionCollateralRatio: number;
  /** 超限仓：老存档里杠杆高于当前股票上限，**只许减不许增**。 */
  positionOverCap?: boolean;
}

/**
 * 一个**董事席位**（`ext.directorSeats` 数组元素，玩法 A）。
 *
 * 规则侧：单一持仓达 `directorSeatThresholdPercent`（默认 5%）后可占席，每标的仅一席；
 * 拿到 `directorSeatVetoLeft` 次否决权，举旗（arm）后拦下该标的下一次资本动作。
 * 否决用掉后进 `directorSeatRefreshDays` 冷却，`directorSeatNextReadyDay` 是恢复日。
 *
 * 判断数字（剩余次数 / 冷却 / 阈值）全部由 C# 给，界面只显示；
 * 界面自己只做一件纯算术：`nextReadyDay > 0` 时把「还要几天」减给玩家看。
 */
export interface DirectorSeatRowView {
  directorSeatAssetId: string;
  directorSeatSymbol: string;
  /** 占席当天的游戏日索引。 */
  directorSeatDay: number;
  /** 占席时的持股比例（%，5.2 = 5.2%）。 */
  directorSeatPercent: number;
  /** 剩余否决次数（0 = 这届额度已用光）。 */
  directorSeatVetoLeft: number;
  /** 历史累计用掉几次否决。 */
  directorSeatVetoUsedCount: number;
  /** 否决冷却结束日（0 = 现在就能举旗）。 */
  directorSeatNextReadyDay: number;
  /** 是否已举旗（举旗 = 声明「该标的下一次资本动作我拦」）。 */
  directorSeatArmed: boolean;
  /** 举旗状态的**原文**（C# 给什么显示什么，前端不按 armed 布尔自己拼文案）。 */
  directorSeatArmedLabel: string;
  /** 被否掉的那次资本动作 id（空串 = 还没否过）。 */
  directorSeatBlockedActionId: string;
  directorSeatBlockedDay: number;
  /** 占席门槛（%，默认 5）—— 由 C# 下发，前端不写死 5。 */
  directorSeatThresholdPercent: number;
  /** 否决权恢复周期（游戏日）。 */
  directorSeatRefreshDays: number;
}

/**
 * 一张**在途分批卖单**（`ext.sellPlans` 数组元素，玩法 B）。
 *
 * 为什么需要它：一次性把大仓位砸出去会自己把价格打穿（滑点全落在自己身上）。
 * 分批出货按「当日成交量的 `sellPlanDayCapPercent`%」逐日拆单，把冲击摊到多天。
 *
 * ⚠️ 两条界面纪律：
 * 1. `sellPlanEstimatedDays = -1` 是**哨兵值**，含义是「当日无成交量，算不出天数」，
 *    必须显示「暂时无法成交」，**不得显示 -1 天**（玩家会以为数据坏了）；
 * 2. `sellPlanLockedExcludedShares` 是被 5% 举牌锁排除掉的股数 ——
 *    它**不计入可卖基数**，所以「剩余 4,000 股」可能永远卖不完。这一列不显示，玩家就会以为卡单。
 */
export interface SellPlanRowView {
  sellPlanAssetId: string;
  sellPlanSymbol: string;
  /** 目标卖出总股数。 */
  sellPlanTargetShares: number;
  /** 还没卖掉的股数（含被锁定的部分）。 */
  sellPlanRemainingShares: number;
  /** 已成交股数。 */
  sellPlanFilledShares: number;
  /** 每日成交量占比上限（%，5~25，默认 10）。 */
  sellPlanDayCapPercent: number;
  /** 预计清仓天数；**-1 = 当日无成交量，暂时无法成交**。 */
  sellPlanEstimatedDays: number;
  /** 最近一次成交的游戏日（0 = 还没成交过）。 */
  sellPlanLastFilledDay: number;
  /** 最近一次成交的股数（0 = 当日没成交）。 */
  sellPlanLastFilledShares: number;
  /** 被锁定、不计入可卖基数的股数（5% 举牌锁）。 */
  sellPlanLockedExcludedShares: number;
}

/**
 * 一笔**可接的大宗折价单**（`ext.blockTrades` 数组元素，玩法 C）。
 *
 * 来历：机构持仓超过集中度上限（`kConcentrationCapPercent = 8%`）时必须减仓，
 * 而公开市场吃不掉这么大的量，于是按 8%~12% 折价放出大宗。玩家接单买到的是**折价筹码**，
 * 代价是 `blockTradeLockedUntilDay` 之前不能卖（默认锁 5 个游戏日）。
 *
 * 折价率与成交价都由 C# 算好（折价按换手率线性：薄量 12% → 流动 8%），界面不得自算 ——
 * 前端自己按「流动性」推一遍折价，规则一改就和引擎分叉。
 */
export interface BlockTradeRowView {
  blockTradeAssetId: string;
  blockTradeSymbol: string;
  /** 这笔单子挂出的游戏日。 */
  blockTradeOpenDay: number;
  /** 可接的总股数。 */
  blockTradeOfferedShares: number;
  /** 已被接走的股数（多人抢，可接量 = 可接 − 已接）。 */
  blockTradeFilledShares: number;
  /** 折价率（%，8~12）。 */
  blockTradeDiscountPercent: number;
  /** 成交价（已含折价，元/股）—— 直接用它算成本，不要拿现价乘 (1−折价) 自己算。 */
  blockTradeDealPrice: number;
  /** 接单后锁到这一天（游戏日索引），之前不能卖。 */
  blockTradeLockedUntilDay: number;
  /** 对手方机构名（谁在减持）。 */
  blockTradeCounterparty: string;
}

/**
 * **指数定投**（`ext.dip`，玩法 D）—— 单对象，不是数组。
 *
 * 每 `dipPlanCycleDays`（默认 5）个游戏日自动按 `dipPlanAmountPerCycle` 买入一笔，
 * 摊薄均价 = `dipPlanTotalCost ÷ dipPlanShares`（C# 已算好，前端不重复累加 —— 那会与引擎分叉）。
 *
 * `dipPlanMode = "market"` 时是**全市场定投**：金额按大盘指数权重拆到全部成分股，
 * 每只按整手向下取整，不足一手的标的当期跳过；`dipPlanLastBoughtCount` / `dipPlanLastSpent`
 * 是上期实际覆盖数与实际花费（不是计划金额）。
 *
 * `dipPlanLastSkipReason` 非空时必须显示：现金不足 / 买不到 1 手 都会被跳过，
 * 不显示原因玩家会以为定投坏了（「我开了它怎么什么都没做」）。
 */
export interface DipRowView {
  /** 定投标的 id（空串 = 还没设置过）。 */
  dipPlanAssetId: string;
  dipPlanSymbol: string;
  /** 是否已开启。 */
  dipPlanEnabled: boolean;
  /** 每期投入金额（元）。 */
  dipPlanAmountPerCycle: number;
  /** 累计买入份额（股）。 */
  dipPlanShares: number;
  /** 累计投入成本（元）。 */
  dipPlanTotalCost: number;
  /** 摊薄均价（元/股）= TotalCost ÷ Shares；0 份额时为 0。 */
  dipPlanAvgCost: number;
  /** 上次成功买入的游戏日（0 = 还没买过）。 */
  dipPlanLastBuyDay: number;
  /** 累计跳过次数（现金不足 / 买不到 1 手）。 */
  dipPlanSkippedCount: number;
  /** 上次跳过的原因原文（空串 = 没跳过）。 */
  dipPlanLastSkipReason: string;
  /** 定投周期（游戏日，默认 5）。 */
  dipPlanCycleDays: number;
  /** 定投模式：`single` = 单只标的，`market` = 全市场（按指数权重）。 */
  dipPlanMode: string;
  /** 当前可买的指数成分股数量（全市场模式展示用）。 */
  dipPlanConstituentCount: number;
  /** 上期实际买入的标的数量（全市场模式）。 */
  dipPlanLastBoughtCount: number;
  /** 上期实际投入金额（全市场模式，整手取整后的真实花费）。 */
  dipPlanLastSpent: number;
}

/**
 * 一只**模拟基金**（`ext.funds` 数组元素，基金经理轻量版）。
 *
 * 字段全部来自 C# 的 `FundRowView`（writer 逐个同名下发，统一 `fund` 前缀）。
 * 口径：基金只持现金，`fundAum = fundCash`，`fundNav = fundCash / fundTotalShares`；
 * 界面**不得**用行情或费用率自行复算净值。
 */
export interface FundRowView {
  /** 基金 id（申购 / 赎回 / 开关 / 清盘都回传它）。 */
  fundId: string;
  fundName: string;
  /** 0=宽基 1=红利 2=成长 3=事件。 */
  fundStrategy: number;
  fundStrategyName: string;
  /** 1 = 接受外部申购。 */
  fundOpen: number;
  /** 单位净值（初始 1）。 */
  fundNav: number;
  fundTotalShares: number;
  fundPlayerShares: number;
  fundExternalShares: number;
  /** 基金规模（= 现金）。 */
  fundAum: number;
  fundCash: number;
  /** 最近一日模拟盈亏（已与市民池对冲后的实际入账）。 */
  fundDayPnl: number;
  fundTotalPnl: number;
  fundMgmtFeePaid: number;
  fundPerfFeePaid: number;
  /** 外部份额高水位金额（业绩报酬只对超过它的部分收）。 */
  fundExternalHighWaterValue: number;
  /** 累计市民交易费（费用沉淀，守恒审计用）。 */
  fundCitizenFeePaid: number;
  /** 年化管理费率（小数，0.01 = 1%）。 */
  fundMgmtFeeAnnual: number;
  fundHighWaterNav: number;
  fundCreatedDay: number;
  fundLastRebalanceDay: number;
  fundLowNavDays: number;
  /** 市民侧无法全额对冲的累计缺口（只读，不补钱）。 */
  fundSettlementShortfall: number;
  fundNotice: string;
  /** 1 = 已清盘（只保留当天一行）。 */
  fundClosed: number;
  /** 净值曲线（逗号分隔，最新在最后）。 */
  fundNavHistory: string;
  /** 净值序列最大回撤（0–1）。 */
  fundDrawdown: number;
  /** 策略权重（`SYM:35.0/SYM2:25.0`）。 */
  fundBasket: string;
  /** 当前调仓成本率（随规模上浮，0.001–0.003）。 */
  fundRebalanceCostRate: number;
  /** 近 3 日简报覆盖天数（0–3）。 */
  fundReportDays: number;
  /** 近 3 日净值收益（已扣费用）。 */
  fundReportReturn: number;
  /** 近 3 日策略盈亏合计。 */
  fundReportPnl: number;
  /** 近 3 日成本合计。 */
  fundReportFee: number;
  /** 近 3 日外部净流合计。 */
  fundReportFlow: number;
}

/**
 * 一期**已披露财报**（`ext.earnings` 数组元素）。
 *
 * 这里每个数字都是引擎的结论，不是原始输入：`earningsSurprisePercent` 已经除过预告中值，
 * `earningsFairValueFactor` 已经把超预期换算成估值倍数（含 ±25% 封顶），
 * `earningsPe` 已经把季度 EPS 年化过。界面只负责显示，不负责推导。
 */
export interface EarningsRowView {
  /** 披露日（游戏日索引）。 */
  earningsDay: number;
  /** 标的 id / 代码。 */
  earningsAssetId: string;
  earningsSymbol: string;
  /** 当初给出的预告区间（元/股）。 */
  earningsGuideLow: number;
  earningsGuideHigh: number;
  earningsGuideMid: number;
  /** 实际每股收益（季度）。 */
  earningsActualEps: number;
  /** 超预期 =（实际 − 预告中值）÷ 预告中值（小数，0.123 = 12.3%）。 */
  earningsSurprisePercent: number;
  /** 估值锚倍数 = 1 + clamp(0.45 × 超预期, ±0.25)；1 = 未重定标。 */
  earningsFairValueFactor: number;
  /** 市盈率（价格 ÷ 年化 EPS）；0 = EPS ≤ 0，无意义。 */
  earningsPe: number;
  /** 定性标签（大幅预增 / 略超预期 / 符合预期 / 不及预期 / 业绩暴雷），直接用原文。 */
  earningsLabel: string;
}

/** 一条**在途业绩预告**（`ext.earningsGuidance` 数组元素）。 */
export interface EarningsGuidanceRowView {
  guidanceAssetId: string;
  guidanceSymbol: string;
  /** 预告区间（元/股）与中值。 */
  guidanceLow: number;
  guidanceHigh: number;
  guidanceMid: number;
  /** 预定披露日（游戏日索引）。 */
  guidanceReportDay: number;
  /** 距披露还剩几个游戏日（0 = 今日披露）。 */
  guidanceDaysLeft: number;
}

/**
 * 一张**可转债**（`ext.convertibleBonds` 数组元素，玩法 E）。
 *
 * 字段全部来自 `ConvertibleBondRules.ConvertibleBondRow`（writer 逐个同名下发）。
 * 界面**不得**自己算转股价或转股价值：
 *   · 转股价 = 发行前 20 日收盘均价 ×(1 + 溢价率)，溢价率由标的 id 的稳定哈希给出
 *     —— 同一只票重进游戏必须同一个转股价，前端按现价推一遍必然分叉；
 *   · 转股价值 = 100 × 正股价 ÷ 转股价，是「每 100 元面值」的口径，不是每张。
 */
export interface ConvertibleBondRowView {
  /** 正股标的 id（= 转债挂靠的标的；买入/转股都回传它）。 */
  convertibleBondAssetId: string;
  convertibleBondSymbol: string;
  /** 转股价（元/股）。 */
  convertibleBondConversionPrice: number;
  /** 转换比例：每 100 元面值可换多少股（= 100 ÷ 转股价）。 */
  convertibleBondConversionRatio: number;
  /** 转股价值：每 100 元面值转股后值多少钱；> 100 ⇒ 转股比持债划算。 */
  convertibleBondConversionValue: number;
  /** **玩家持有的面值**（元）。0 = 没持有。 */
  convertibleBondFaceValue: number;
  /** 年票息（%，= 同评级城投债 × 60%）。 */
  convertibleBondCouponPercent: number;
  /** 发行日 / 到期日（游戏日索引）。 */
  convertibleBondIssueDay: number;
  convertibleBondMaturityDay: number;
  /** 距到期还剩几天（0 = 今天到期）。 */
  convertibleBondDaysToMaturity: number;
  /** 强赎连击：正股连续 ≥ 转股价×130% 的天数（满 30 触发强赎条款）。 */
  convertibleBondAbove130Streak: number;
  /** 回售连击：正股连续 < 转股价×70% 的天数（满 30 触发回售条款）。 */
  convertibleBondBelow70Streak: number;
  /** 强赎条款是否已触发（发行人可按 105% 赎回）。 */
  convertibleBondForcedRedeemed: boolean;
  /** 回售条款是否已触发（持有人可按 103% 卖回）。 */
  convertibleBondPutBack: boolean;
}

/**
 * 一只**新股**（`ext.ipo` 数组元素）—— 一行既是"市场上的招股"，也可能是"我的申购"。
 *
 * 判据只有一个：`ipoSigns > 0` ⇒ 这一行我申购过（冻结 / 中签 / 退款 / 结算都在这行上）；
 * `ipoSigns === 0` ⇒ 只是"能打但还没打"的招股。界面据此过滤出两张表，不需要第二个数组。
 *
 * 口径纪律：**招股侧的每个判断数字都由 C# 算好下发**。
 * 超购倍数 / 中签率 / 热度 / 破发风险 / 预计首日涨幅 / 状态一律直读，前端不得按阈值或公式重算
 * （前端按 `12% × ln(超购) − 2%` 推一遍，规则一改就和引擎分叉）。
 * 界面自己只做三件"算术"：剩余天数 = 截止日 − 当前日、冻结合计 = Σ冻结、盈亏 =（现价 − 发行价）× 中签股数。
 *
 * ⚠️ 招股侧 11 个键（`ipoName` 起的那些）是 2026-11-05 20:1x 后补的：
 * `IpoRow` 模型里已有、但 `ReadIpoRowsLocked` / `WriteIpo` 还没赋值输出（dsh T-20261105-036）。
 * 因此这里全部标 `?` —— 引擎没给时界面只显示能显示的列，不编造 0。
 */
export interface IpoSubscriptionRowView {
  ipoId: string;
  ipoSymbol: string;
  ipoName?: string;
  ipoSubscribedShares: number;
  ipoFrozenCash: number;
  ipoAllottedShares: number;
  ipoRefundCash: number;
  ipoLotteryRate: number;
  ipoIssuePrice: number;
  ipoStatus?: string;
  ipoProfit?: number;
  ipoProfitPercent?: number;
  ipoListingDay?: number;
}

export interface IpoRowView {
  /** 新股 id（= 标的 id；申购回传与盈亏查价都用它）。 */
  ipoAssetId: string;
  ipoSymbol: string;
  /** 公司名 / 所属板块（可能为空串，引擎从标的元数据带下来）。 */
  ipoName?: string;
  ipoSector?: string;
  /** 发行价（元/股）。上市前这是唯一价格，没有买卖盘。 */
  ipoIssuePrice: number;
  /** 网上发行股数。 */
  ipoIssueShares?: number;
  /** 最小申购单位（股，A 股口径 100 股 = 1 签），申购量必须是它的整数倍。 */
  ipoMinLot?: number;
  /** 公告日（开招） / 申购截止日 / 预计上市日（游戏日索引）。 */
  ipoAnnounceDay: number;
  ipoSubscribeEndDay?: number;
  ipoListingDay: number;
  /** 距上市还剩几个游戏日（0 = 今日上市）。 */
  ipoDaysToListing: number;
  /**
   * 距**申购截止**还剩几个游戏日（0 = 今日截止）。由 C# 算好下发。
   *
   * 为什么不让界面自己减：截止日与上市日之间隔着"交割延迟"（`IpoRules.kListingDelayDays`），
   * 前端拿 `ipoDaysToListing − 常数` 去凑，规则一改就少显示/多显示一天。
   */
  ipoDaysLeft?: number;
  /** 超购倍数 = 总申购量 ÷ 网上发行量；1.0 = 刚好认购完，< 1 = 认购不足（冷门）。 */
  ipoOversubscribeX?: number;
  /** 预计中签率（%，0~100）= min(100, 100 ÷ 超购倍数)。 */
  ipoWinRatePercent?: number;
  /** 热度定性（极热 / 热门 / 一般 / 冷清），直接用 C# 原文，前端不按阈值重拼。 */
  ipoHotLabel?: string;
  /** 破发风险定性（低 / 中 / 高），同样用原文。 */
  ipoBreakRiskLabel?: string;
  /**
   * 预计首日涨幅（小数，0.256 = +25.6%）= 12% × ln(超购倍数) − 2%，上下各封顶。
   * **是预期不是承诺**：首日开盘仍由市场决定，这个数只用来解释"为什么这只值得打"。
   */
  ipoExpectedOpenPremium?: number;
  /** 状态：`"open"` 申购中 / `"closed"` 已截止待上市 / `"listed"` 已上市。 */
  ipoStatus?: string;

  // ===== 我的申购（`ipoSigns === 0` 时以下全部为 0 / false）=====
  /** 申购签数（0 = 没申购）。1 签 = `ipoMinLot` 股。 */
  ipoSigns: number;
  /** 申购冻结的资金（未中签部分在上市日全额退回）。 */
  ipoFrozenCash: number;
  /** 已交割的中签股数（0 = 没中或还没到交割日）。 */
  ipoAllottedShares: number;
  /** 已退回的未中签资金。 */
  ipoRefunded: number;
  /** 这笔的实际中签率（%，按签计算）；0 = 还没抽签。 */
  ipoAllotmentRate: number;
  /** 是否已完成交割（中签股已入账、退款已退）。 */
  ipoSettled: boolean;
}

/**
 * 一张**在手期权**（`ext.options` 数组元素）。
 *
 * 与 `OptionChainRowView` 的区别：链是"现在买要多少钱"，这里是"我已经持有的那张"。
 * `optionPnl` = 盯市价值 − 实付权利金；`optionIntrinsic` 是"现在到期能拿多少"，
 * 两者之差就是尚未兑现的时间价值 —— 这正是期权最容易被玩家忽略的那部分钱。
 */
export interface OptionPositionRowView {
  /** 标的 id。 */
  optionAssetId: string;
  /** 标的代码。 */
  optionSymbol: string;
  /** true = 认购（看涨），false = 认沽（看跌）。 */
  optionIsCall: boolean;
  /** 行权价（开仓时锁定）。 */
  optionStrike: number;
  /** 张数（1 张 = 100 股）。 */
  optionContracts: number;
  /** 开仓日 / 到期日（游戏日索引）。 */
  optionOpenedDay: number;
  optionExpiryDay: number;
  /** 距到期还剩的游戏日。 */
  optionRemainingDays: number;
  /** 实付权利金总额。 */
  optionPremiumPaid: number;
  /** 今日盯市价值（按现价与剩余天数重新定价）。 */
  optionMarkValue: number;
  /** 浮动盈亏 = 盯市 − 权利金。 */
  optionPnl: number;
  /** 现在到期能拿到的现金（内在价值 × 张数 × 100）。 */
  optionIntrinsic: number;
  /**
   * 现在按做市方买回价（bid）平掉，每张能收回多少钱（`OptionRules.BidPrice`）。
   * C# 未下发时为 undefined ⇒ 界面不显示推算金额（前端不得拿 mid 自乘 0.98 编一个价）。
   */
  optionBidPrice?: number;
  /** 平掉**全部**在手张数能收回的现金 = `optionBidPrice × 张数 × 100`。 */
  optionCloseValue?: number;
  /**
   * 此刻是否允许平仓。到期日当天由 C# 置 false（只能等当日结算，避免与 `SettleOptions` 抢同一笔赔付）。
   * 缺省（undefined）按"可平"处理，与老存档一致。
   */
  optionCanClose?: boolean;
}

/**
 * 一张**期权合约**的报价与持仓（`ext.optionChain` 数组元素）。
 *
 * 口径（与 `src/Domain/OptionRules.cs` 一一对应，改那边必须同步这里）：
 * · 欧式、到期现金交割，期限 20 个游戏日，1 张 = 100 股标的；
 * · `optionMidPrice` = Black-Scholes（r=0），且**永不低于内在价值**；
 * · `optionAskPrice` / `optionBidPrice` = mid × (1 ± 2%) 的做市报价；
 * · `optionAnnualVolatility` 是**年化**值（小数，0.324 = 32.4%），由日频波动 × √252 换算。
 */
export interface OptionChainRowView {
  /** 标的 id（下单时回传给 C#，`BuyOption(assetId, …)` 的第一个参数）。 */
  optionUnderlyingId: string;
  /** 标的代码（同一标的的多张合约共享，界面按它分组）。 */
  optionUnderlyingSymbol: string;
  /** 标的现价。 */
  optionUnderlyingPrice: number;
  /** true = 看涨（call），false = 看跌（put）。 */
  optionIsCall: boolean;
  /** 行权价档位下标 0–4（下单时回传给 C#，C# 用它反查 `StrikeAt(spot, index)`）。 */
  optionStrikeIndex: number;
  /** 行权价（5 档网格：现价的 90% / 95% / 100% / 105% / 110%）。 */
  optionStrike: number;
  /** 距到期还剩的游戏日（到期日当天为 0）。 */
  optionRemainingDays: number;
  /** 年化波动率（小数）。 */
  optionAnnualVolatility: number;
  /** 理论价（中间价）。 */
  optionMidPrice: number;
  /** 买入价（做市商卖出，mid × 1.02）。 */
  optionAskPrice: number;
  /** 卖出价（做市商买入，mid × 0.98）。 */
  optionBidPrice: number;
  /** 内在价值（价内幅度，不含时间价值）。 */
  optionIntrinsic: number;
  /** 是否实值（现在行权就有钱拿）。 */
  optionInTheMoney: boolean;
  /** 玩家持有张数。 */
  optionContractsHeld?: number;
  /** 按当前现金最多能买几张（C# `AffordableContracts` 算好，界面不自算）。 */
  optionMaxContracts?: number;
}

/**
 * 一条**并购套利**记录（`ext.mergerArbitrage` 数组元素）。
 *
 * 口径：`mergerQuotePrice` 是目标股票当前报价，`mergerOfferPrice` 是要约价（到期按它兑付）。
 * 两者之差除以要约价就是 `mergerSpreadPercent`（折价），它不是无风险收益：
 * 要约可能失败，失败后价格跌回 `mergerStandalonePrice`（独立经营价），跌幅远大于这点折价。
 */
export interface MergerArbitrageRowView {
  /** 并购提案 id（与 mergerProposals 同源）。 */
  mergerProposalId: string;
  mergerTargetId: string;
  mergerTargetSymbol: string;
  /** 收购方名称（界面只展示，不参与任何判定）。 */
  mergerAcquirerName: string;
  /** 目标公司独立经营时的价格（要约失败后的回落位）。 */
  mergerStandalonePrice: number;
  /** 要约价（到期按这个价兑付）。 */
  mergerOfferPrice: number;
  /** 当前市场报价。 */
  mergerQuotePrice: number;
  /** 成交概率（0..1，恒 < 1）。 */
  mergerProbability: number;
  /** 折价（%）= (要约价 − 报价) / 要约价 × 100。 */
  mergerSpreadPercent: number;
  /** 要约期已走过的游戏日。 */
  mergerDaysElapsed: number;
  /** 距要约到期还剩的游戏日。 */
  mergerDaysRemaining: number;
}

/**
 * 一条**派息记录**（`ext.dividends` 数组元素）。
 *
 * 字段刻意做到"玩家能自己验算"：每股股息、除权前后的价格、你到账多少。
 * 除权前后价格是防"凭空印钱"的证据 —— 派 1.20 元、价格同步从 100 掉到 98.80，
 * 现金 + 持仓市值不变，这个功能才成立。
 */
export interface DividendRowView {
  /** 派息日（游戏日索引）。 */
  dividendDay: number;
  dividendAssetId: string;
  dividendSymbol: string;
  /** 每股股息（元/股，已取整到 0.01）。 */
  dividendPerShare: number;
  /** 这次你到账多少（元）。 */
  dividendPlayerCash: number;
  /** 这次市民 / 机构到账多少（元，合计）。 */
  dividendCitizenCash: number;
  /** 除权前价格。 */
  dividendPriceBefore: number;
  /** 除权后价格（= 除权前 − 每股股息）。 */
  dividendPriceAfter: number;
}

/**
 * 一项**政策变更**的前后对比（`ext.policyImpact` 数组元素）。
 *
 * 统计口径全部由 C# 的 `PolicyImpactRules` 算好，界面**不得自算**：
 * 成交量是「全市场日成交量之和」的日均值，波动是「大盘指数日收益率标准差」。
 */
export interface PolicyImpactRowView {
  /** 政策键：`priceLimit` / `stampDuty` / `leverageCap` / `tradingHours`。 */
  policyKey: string;
  /** 给人看的中文名（涨跌停幅度 / 印花税 / …）。 */
  policyLabel: string;
  /** 变更后的值（已格式化，如「10%」「5x」「关闭（自由市场）」）。 */
  policyValue: string;
  /** 生效日（游戏日索引）。 */
  policyDay: number;
  /** 生效前实际取到的完成日数（不足 3 天时界面显示「—」）。 */
  policyDaysBefore: number;
  /** 生效后实际取到的完成日数。 */
  policyDaysAfter: number;
  /** 生效前日均成交量（股）。 */
  policyVolumeBefore: number;
  /** 生效后日均成交量（股）。 */
  policyVolumeAfter: number;
  /** 生效前指数日收益波动（%）。 */
  policyVolatilityBefore: number;
  /** 生效后指数日收益波动（%）。 */
  policyVolatilityAfter: number;
  /** 成交量变化（%，正 = 放量）。 */
  policyVolumeChange: number;
  /** 波动变化（%，正 = 更颠）。 */
  policyVolatilityChange: number;
}

/**
 * 一笔**玩家自己的**涨跌停封单（快照数组元素）。
 *
 * `cancelable` 由 C# 按当前时钟判定（09:20–09:30 为 false），界面**不得自算**；
 * `queuePosition` 含市民占位，即"我排在第几位"（1 = 队首）。
 */
export interface PlayerSealedOrderRowView {
  /** 封单唯一 id（撤单入参）。 */
  orderId: string;
  assetId: string;
  symbol: string;
  /** `"buy"` = 涨停排队买 / `"sell"` = 跌停排队卖。 */
  side: "buy" | "sell" | string;
  /** 剩余未成交股数。 */
  quantity: number;
  /** 挂单价（= 挂单那一刻的涨停价 / 跌停价）。 */
  price: number;
  /** 本方向队列里的排队位置（1 = 队首）。 */
  queuePosition: number;
  /** 进队列的游戏日。 */
  placedDay: number;
  /** 当前是否可撤（09:20–09:30 为 false）。 */
  cancelable: boolean;
}

/**
 * 一笔集合竞价 / 隔夜挂单（快照数组元素）。
 * `owner` 区分玩家（可撤）与市民（只读）；`isOvernight` 决定它属于哪一栏；
 * `intent` 区分**开仓 / 平仓**（平仓单在行上加「平」标记）。旧版快照没有 intent ⇒ 按开仓处理。
 */
export interface AuctionOrderRowView {
  id: string;
  assetId: string;
  symbol: string;
  side: "buy" | "sell" | string;
  owner: "player" | "citizen" | string;
  price: number;
  quantity: number;
  filledQuantity: number;
  cancelable: boolean;
  isOvernight: boolean;
  /** "open" = 开仓（冻结资金）/ "close" = 平仓（冻结持仓）。 */
  intent?: "open" | "close" | string;
}

export const EMPTY_EXCHANGE_PROGRESS: ExchangeProgress = {
  level: 0,
  label: "",
  investmentGains: 0,
  gainsRequiredForNext: 0,
  gainsProgress: 0,
  upgradeCost: 0,
  upkeep: 0,
  taxBonusPercent: 0,
  maxLevel: false,
  canUpgrade: false,
  serviceUnlock: "",
  uniqueUnlock: "",
  totalUpkeepPaid: 0,
  totalTaxBonus: 0,
};

export const EMPTY_SNAPSHOT: ExchangeSnapshot = {
  revision: 0,
  cityName: "",
  isPaused: false,
  marketOpen: false,
  buildingReady: false,
  officeBuildingCount: 0,
  liquidity: 0,
  citizenParticipation: 0,
  citizenNetFlow: 0,
  activeCitizenTraders: 0,
  citizenServiceFees: 0,
  tradingFeePercent: 0,
  citizenFeePercent: 0,
  marketIndex: EMPTY_MARKET_INDEX,
  futuresIndex: EMPTY_FUTURES_INDEX,
  liquidations: EMPTY_LIQUIDATIONS,
  exchange: EMPTY_EXCHANGE_PROGRESS,
  account: {
    startingCapital: 0,
    cash: 0,
    marginUsed: 0,
    realizedPnl: 0,
    totalFees: 0,
    serviceFeeIncome: 0,
    equity: 0,
    availableMargin: 0,
    maintenanceMargin: 0,
    marginCall: false,
    unrealizedPnl: 0,
  },
  exchangeReserve: 0,
  assets: [],
  positions: [],
  fills: [],
  factors: [],
  statusMessage: "",
  tradingSessionState: 0,
  tradingSessionLabel: "",
  tradingSessionNextOpen: "",
  tradingSessionOpen: true,
  tradingSessionEnabled: true,
  // 遗留键：v0.5.5 起「周末休市」已取消，C# 恒写 false（键保留，快照键集合不变）。
  closeOnWeekends: false,
  // 时钟绑定的空态：**必须与 tradingSessionState:0 区分开** —— 空态就是"还没连上"，
  // 由界面显示「时钟不可用：尚未推入游戏时钟」，而不是谎报"不限时段"。
  clockReady: false,
  clockInferred: false,
  clockSource: "",
  clockUnavailableReason: "尚未推入游戏时钟（等待首个模拟拍）",
  clockStatus: "",
  nightSession: false,
  tradingSessionDayOfWeek: 1,
  tradingSessionMinutes: 0,
  // 快照里没有这两个新字段时（旧版 C#）默认按「随机发生 + 空列表」处理，
  // 界面不会因为 undefined 而崩：所有渲染路径都对空数组做了判断。
  marketEventMode: "random",
  marketEvents: [],
  marketEventOptions: [],
  // 集合竞价 + 隔夜挂单：空态（旧快照/新开局都用它，界面据此隐藏价位信息、显示"暂无挂单"）。
  auctionPhase: 0,
  auctionPhaseLabel: "",
  auctionRemainingMinutes: 0,
  auctionVirtualPrice: 0,
  auctionVirtualVolume: 0,
  auctionUnmatchedVolume: 0,
  auctionImbalance: 0,
  overnightOrderCount: 0,
  auctionOrders: [],
  // 涨跌停封单：空态（旧快照 / 新开局都用它，界面据此显示「—」）。
  sealedBuyValueTotal: 0,
  sealedSellValueTotal: 0,
  playerSealedOrders: [],
};
