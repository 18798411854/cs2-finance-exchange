/**
 * 与 C# 侧快照提供方一一对应的契约。
 *
 * 来源：docs\REGULATION-CONTRACT.md 第二节「子项目推送给界面的快照」，
 *      以及 docs\FINANCIAL_LAW-CONTRACT.md 第三节「快照新增字段」（顶层 `law`）。
 * ⚠️ 这里的**字段名是冻结契约**：改动必须同步改 C# 的 writer，
 *    否则界面会静默读到 undefined。
 *
 * 绑定：bindValue("ExchangeExtension", "snapshot", EMPTY_SNAPSHOT)
 * 数值一律以 double 原样下发，两位小数与千分位由界面负责
 * （`toFixed(2)` + 手写分组，**禁止 toLocaleString**）。
 */

export interface RegulationInflation {
  /** 通胀指数，100 = 基准，>100 表示通胀。 */
  index: number;
  /** 0..100 压力条。 */
  pressure: number;
  /** 累计流入（本模组付给玩家的钱）。 */
  injected: number;
  /** 累计回笼（税收等）。 */
  drained: number;
  /** 净流动性 = injected − drained。 */
  net: number;
  /** 已本地化的等级文案，如「温和」「偏高」「严重」。 */
  level: string;
}

export interface RegulationSuspendedAsset {
  assetId: string;
  symbol: string;
  reason: string;
  dayIndex: number;
}

export interface RegulationRegulator {
  priceLimitPercent: number;
  leverageCap: number;
  stampDutyPercent: number;
  /** 触发熔断的指数跌幅（%，正数表示跌幅）。 */
  circuitBreakerThreshold: number;
  circuitBroken: boolean;
  /** 熔断解除的游戏日；未熔断为 -1。 */
  circuitBrokenUntilDay: number;
  suspendedCount: number;
  suspended: RegulationSuspendedAsset[];
  /** 累计税收。 */
  collectedTotal: number;
  /**
   * 交易时段闸门状态（契约 §八：0=不限时段 1=交易中 2=午间休市 3=已收盘 5=尚未开盘）。
   *
   * **4 = 周末休市 是遗留值**：v0.5.5 起周末不再休市，主模组永远不会再下发 4（老存档兼容）。
   */
  tradingSessionState: number;
  /** 状态文案，如「交易中：上午盘（至 11:30）」「非交易时段：已收盘（下次开盘 明日 09:15）」。 */
  tradingSessionLabel: string;
  /** 下一次开盘时间（已开盘为空串）。 */
  tradingSessionNextOpen: string;
  /** 时段限制开关当前态（契约 §八 v1.1，用于渲染切换按钮）。 */
  tradingSessionEnabled: boolean;
  /** **遗留键**：v0.5.5 起「周末休市」已取消，主模组恒写 false，界面不再据此显示任何"周末"文案。 */
  closeOnWeekends: boolean;
  /** 桥接是否支持一键切换；false ⇒ 界面隐藏按钮（主模组缺失或版本过旧）。 */
  tradingSessionToggleAvailable: boolean;
  /** 异常交易警示次数。 */
  alertCount: number;
  /**
   * **主模组**的熔断态（`ExchangeStore.IsMarketHalted` 的只读镜像，契约 §5-R1）。
   * 与 `circuitBroken`（本子项目的指数跌幅熔断）是两套独立开关，且两套都真的会拦交易。
   */
  mainMarketHalted: boolean;
  /** 主模组熔断原因（主模组未熔断时为空串）。 */
  mainHaltReason: string;
  /**
   * 展示口径：**任一为真** ⇒ 面板显示"熔断中"并注明原因来源；两者都假 ⇒ 显示"正常"。
   * C# 侧用 `MarketHaltRules.IsHaltedForDisplay` 算好下发，界面只渲染。
   */
  haltActive: boolean;
}

export interface RegulationPolicy {
  id: string;
  name: string;
  summary: string;
  remainingDays: number;
  totalDays: number;
  /** 用于着色：loose(宽松) / tight(收紧) / neutral(中性)。 */
  direction: string;
}

export interface RegulationPendingListing {
  companyId: string;
  name: string;
  sector: string;
  /** 规模（员工容量）。 */
  scale: number;
  /** 实际员工数。 */
  employees: number;
  suggestedSymbol: string;
  suggestedPrice: number;
  /** 是否已达门槛。 */
  eligible: boolean;
  /** 未达门槛的原因文案。 */
  reason: string;
}

export interface RegulationListedCompany {
  companyId: string;
  symbol: string;
  name: string;
  dayIndex: number;
  price: number;
  changePercent: number;
}

export interface RegulationListings {
  /** 是否接受新股申请（政策可暂停 IPO）。 */
  ipoOpen: boolean;
  /** 规模门槛（员工数）。 */
  threshold: number;
  /** 「一键审批」是否正在进行（用于显示进度）。 */
  bulkActive: boolean;
  /** 最近一次「一键审批」已批准的家数。 */
  bulkApproved: number;
  /** 最近一次「一键审批」跳过的家数（未达门槛 / 已上市 / 已驳回）。 */
  bulkSkipped: number;
  /** 已批准但尚未注册到主模组的家数（进度显示）。 */
  bulkPending: number;
  pending: RegulationPendingListing[];
  listed: RegulationListedCompany[];
}

/** 一条金融法规条文（契约 §2 / §3：C 只展示 id/name/summary/enabled）。 */
export interface RegulationLawArticle {
  id: string;
  name: string;
  summary: string;
  enabled: boolean;
}

/** 公示名单上的一名已判决市民（契约 §3）。 */
export interface RegulationConvict {
  /** 稳定 id（由实体 Index 派生，读档后不变）。 */
  citizenId: string;
  /** 真实姓名，取不到则「市民 #N」。 */
  name: string;
  articleId: string;
  articleName: string;
  /** 嫌疑度 0..100。 */
  suspicion: number;
  /** 实际刑期（游戏日）。 */
  jailDays: number;
  /** 实际没收金额。 */
  confiscated: number;
  /** 判决时家庭财产。 */
  householdResources: number;
  /** 判决游戏日。 */
  dayIndex: number;
  released: boolean;
  /** 事由（契约 §7）：空串 = 投机倒把；「债务违约」= 因债务破产死亡。 */
  cause: string;
  /** 归因亏损 / 债务金额（仅「债务违约」记录非 0）。 */
  debtAmount: number;
  /** 是否已死亡（「债务违约」记录恒为 true）。 */
  deceased: boolean;
}

/** 一套法规参数预设（契约 §4.1 的 `law.presets[]`）。 */
export interface RegulationLawPreset {
  /** loose / neutral / strict。 */
  id: string;
  /** 已本地化的方案名（宽松 / 中性 / 严格）。 */
  name: string;
  suspicionThreshold: number;
  jailDays: number;
  confiscationPercent: number;
}

/**
 * 金融法规与投机倒把执法视图（契约 §3 顶层新增字段 `law`）。
 *
 * ⚠️ 口径：游戏**没有**市民逐笔交易记录，`suspicion` 是基于可观测代理
 *    （家庭财产 / 教育程度 / 市场侧强度 / 条文权重）建模出来的，界面上必须如实标注。
 */
export interface RegulationLawView {
  /** 金融法规总开关。 */
  enabled: boolean;
  /** 专项打击进行中。 */
  crackdownActive: boolean;
  /** 投机嫌疑阈值 0..100。 */
  suspicionThreshold: number;
  /** 基准刑期（游戏日，1..360）。 */
  jailDays: number;
  /** 没收比例 0..100（%）。 */
  confiscationPercent: number;
  /** 本日已审查市民数。 */
  scannedToday: number;
  /** 累计判决人数。 */
  convictedTotal: number;
  /** 当前在押人数。 */
  jailedNow: number;
  /** 累计没收金额（入财政）。 */
  confiscatedTotal: number;
  /** 上次执法游戏日；从未执法为 -1。 */
  lastSweepDay: number;
  /** 总开关「因债务破产导致死亡」（**默认关**）。 */
  debtDeathEnabled: boolean;
  /** 今天已因债务违约死亡的人数。 */
  debtDeathsToday: number;
  /** 累计因债务违约死亡的人数。 */
  debtDeathsTotal: number;
  /** 聚合侧（主模组爆仓统计）是否可读；false ⇒ 界面显示「未连接」且执法不触发。 */
  liquidationReady: boolean;
  /** 累计爆仓次数（**全市场聚合量**，非逐市民）。 */
  liquidationCount: number;
  /** 累计爆仓亏损（**全市场聚合量**，非逐市民）。 */
  liquidationLoss: number;
  articles: RegulationLawArticle[];
  convicted: RegulationConvict[];
  /** 三套参数预设（宽松 / 中性 / 严格）—— 由 C# 侧下发，界面不再自己写常量。 */
  presets: RegulationLawPreset[];
}

export interface RegulationSnapshot {
  revision: number;
  statusMessage: string;
  /** 监管面板小窗口模式（契约 §十六 v2.1）。 */
  panelCompact: boolean;
  inflation: RegulationInflation;
  regulator: RegulationRegulator;
  /** 当前生效中的政策。 */
  policies: RegulationPolicy[];
  listings: RegulationListings;
  /** 金融法规与投机倒把执法（FINANCIAL_LAW-CONTRACT.md §3）。 */
  law: RegulationLawView;
  /** 风险警示与退市（参照上交所/深交所《股票上市规则》第九章）。 */
  risk: RegulationRiskView;
  /**
   * 股价异动监管（上涨异动 + 下跌异动）。
   *
   * ⚠️ 本节是「**待就绪**」契约：异动判定规则由**另一条线**在主模组实现，
   *    本子项目只做只读展示。C# 侧 writer 尚未写出该键时，
   *    `readSnapshot` 会返回 `ready:false` 的空视图 ⇒ 页签显示诚实空态，
   *    绝不自己造数据。
   *    键名优先级：`abnormal`（**规范名**）→ `abnormalMoves` → `moveAlerts` → `priceMoves`
   *    （后三个只在 C# 侧最终选用了别名时才会命中）。
   */
  abnormal: RegulationAbnormalView;

  /**
   * 异动**预告**（「股价异动」页签顶部那块）。
   *
   * 数据来自主模组快照 `assets[]` 的 5 个**已有**字段（本子项目只做转发）。
   * 键名优先级：`abnormalForecast`（**规范名**）→ `abnormal.forecast`（若主模组将来
   * 把预告嵌进 abnormal 对象）—— 命中哪个都能用，一个都没命中 ⇒ ready=false。
   */
  abnormalForecast: RegulationAbnormalForecastView;
}

/**
 * 一条**股价异动**记录（只读镜像自主模组的异动监管状态）。
 *
 * 字段口径（**待另一条线确认**，见交付说明）：
 *   · `direction` 是**冻结字符串**：`"up"`（上涨异动）/ `"down"`（下跌异动）；
 *   · `severity` 是**冻结字符串**：`"general"`（一般异动）/ `"severe"`（严重异动）；
 *   · `trigger` 是**冻结代码**：`deviation3`（3 日偏离）/ `turnover3`（3 日换手）/
 *     `severe5`（5 日严重）；缺省时界面按 `windowDays` + `severity` 推导，绝不凭空造；
 *   · `cumulativeDeviationPercent` 是**相对指数**的累计偏离（正 = 跑赢指数）；
 *   · `detectedDay` / `releaseDay` 是游戏日；`releaseDay = -1` = 尚未给出预期解除日；
 *   · `announcementTitle` / `announcementBody` 若为空，界面用真实字段拼一段
 *     **可核对的**公告（触发原因 / 累计偏离 / 换手率 / 处置措施），不写无中生有的内容。
 */
export interface RegulationAbnormalMove {
  assetId: string;
  symbol: string;
  name: string;
  price: number;
  changePercent: number;
  /** `up` = 上涨异动，`down` = 下跌异动。 */
  direction: string;
  /** 观察窗口（交易日数）：3 = 3 日口径，5 = 5 日严重口径。 */
  windowDays: number;
  /** 相对指数的累计偏离（%，正 = 跑赢指数）。 */
  cumulativeDeviationPercent: number;
  /** 进入异动的游戏日（-1 = 未给出）。 */
  detectedDay: number;
  /** 预期解除 / 实际解除的游戏日（-1 = 未给出）。 */
  releaseDay: number;
  /** 是否已解除异动。 */
  released: boolean;
  /** `general` = 一般异动，`severe` = 严重异动。 */
  severity: string;
  /** 触发条件代码：`deviation3` / `turnover3` / `severe5`（空串 = 由窗口推导）。 */
  trigger: string;
  /** 3 日换手率（%，公告正文用）；负数 / 缺省按 0 处理。 */
  turnoverPercent: number;
  /** 是否停牌核查。 */
  suspended: boolean;
  /** 公告标题（空串 = 界面用「XX 股票交易异常波动公告」）。 */
  announcementTitle: string;
  /** 公告正文（空串 = 界面用真实字段拼）。 */
  announcementBody: string;
}

/**
 * 股价异动视图（顶层 `abnormal`）。
 *
 * `ready=false` ⇒ C# 侧尚未下发本节（异动监管仍在途）：
 * 界面只显示空态说明，**不显示任何编造的数字**。
 */
export interface RegulationAbnormalView {
  /** 数据链路是否就绪（快照里真的带了 abnormal 键）。 */
  ready: boolean;
  /** 未就绪 / 读取失败的具体原因（空串 = 无）。界面原样显示，别把问题藏起来。 */
  failureReason: string;
  rows: RegulationAbnormalMove[];
}

/**
 * 一行**异动预告**（顶层 `abnormalForecast` 的 `rows[]`）。
 *
 * 语义口径（与主模组 `AbnormalMoveThresholds` 一致，界面**不得**自己换算）：
 *   · `percentToUpTrigger`  = 「再涨多少个百分点触发上涨异动」；
 *   · `percentToDownTrigger` = 「再跌多少个百分点触发下跌异动」；
 *   · 两者同为 `-1` ⇒ 窗口样本不足（**不编造数字**）；同为 `-2` ⇒ 已异动。
 */
export interface RegulationAbnormalForecastRow {
  assetId: string;
  symbol: string;
  /** 显示名（已带 ST / *ST 前缀）。 */
  name: string;
  price: number;
  changePercent: number;
  /** 当前异动等级：0 正常 / 1 异常波动 / 2 严重异常波动。 */
  moveLevel: number;
  percentToUpTrigger: number;
  percentToDownTrigger: number;
  /**
   * 本组距离对应的观察窗口（游戏日）：3 = 一般异动（累计偏离 ±20%）/
   * 5 = 严重异动（±60%）/ -1 = 口径未知。
   *
   * 为什么必须读它：两个距离取的是"3 日与 5 日里**更近**的那个"，
   * 同一个 X% 可能在说"离一般还差 X"或"离严重还差 X"，后果差很多
   * （严重异动要停牌核查 1 天 + 1.8 倍情绪冲击）。
   */
  windowDays: number;
  /** 预告触发类型：`none` / `deviation` / `turnover` / `triggered`。 */
  forecastTriggerKind: string;
  /** 异动后的市民/机构卖出锁定到期日（-1 = 未锁定）。**玩家不受影响**。 */
  lockedUntilDay: number;
}

/**
 * 异动预告视图（顶层 `abnormalForecast`）。
 *
 * `ready=false` ⇒ 主模组未连接 / 尚未下发：界面只显示空态说明，
 * **不显示任何编造的数字**（尤其不能把"读不到"画成"再涨 0% 触发"）。
 */
export interface RegulationAbnormalForecastView {
  ready: boolean;
  /** 未就绪 / 读取失败的具体原因（空串 = 无）。界面原样显示，别把问题藏起来。 */
  failureReason: string;
  rows: RegulationAbnormalForecastRow[];
}

/**
 * 一行「风险警示与退市」标的（只读镜像自主模组快照的 assets[]）。
 *
 * `state`：0 正常上市 / 1 ST（其他风险警示）/ 2 *ST（退市风险警示）/
 *          3 退市整理期 / 4 终止上市。
 * `name` **已经带 ST / *ST 前缀**（主模组负责拼），界面不要再自己加。
 */
export interface RegulationRiskAsset {
  assetId: string;
  symbol: string;
  name: string;
  price: number;
  changePercent: number;
  /** 主模组 `AssetQuote.RiskState`（**原样转发**，不做任何推导）。 */
  state: number;
  /**
   * 主模组 `AssetQuote.Delisted` —— 底层的「已停止交易」标记。
   *
   * 与 `state` 是**两套**标记：并购退市（`ApproveMerger`）只置它，`RiskState` 仍是 0
   * （主模组的状态机会显式跳过这类标的）⇒ 不看这个字段就会把已退市的公司显示成「正常上市」。
   */
  delisted: boolean;
  /**
   * **展示用**状态 0..4：`delisted` 为 true 时折算成 4（已退市）。
   *
   * 由 C# 侧 `RiskMirrorRules.DisplayState` 算好下发，界面**不重算** ——
   * 这是「并购退市被统计进正常」那个 bug 的修法：摘要、排序、标签、按钮全部按它来。
   */
  displayState: number;
  /** true = 被并购退市（`delisted` 但 `state` 不是 4）⇒ 标签写「已退市（被并购）」。 */
  mergerDelisted: boolean;
  /**
   * 该行**真正打得动**的操作按钮代码（冻结字符串，顺序即渲染顺序）：
   * `st` / `starSt` / `delist` / `removeWarning` / `restructure`。
   *
   * 已退市 / 退市整理期只剩 `restructure`（其余都会被主模组拒绝 ⇒ 不给死按钮）。
   */
  visibleActions: string[];
  stateName: string;
  prefix: string;
  reason: string;
  sinceDay: number;
  delistingDaysRemaining: number;
  delistingDayIndex: number;
  blocksOpening: boolean;
}

/**
 * 一条风险执行日志（只读镜像自主模组的 `ExchangeStore.RiskActionLog()`）。
 *
 * `action` 是**冻结的操作代码串**（主模组 `RiskActionKind` 常量）：
 *   st / starSt / delist / removeWarning / restructuring / terminateListing / autoEscalate。
 * 中文文案由界面映射（见 RiskTab.tsx），不在快照里重复下发。
 */
export interface RegulationRiskAction {
  /** 执行时的游戏日。 */
  dayIndex: number;
  /** 执行时的市场 revision。 */
  revision: number;
  /** 标的 id（界面用它到 assets[] 里回查公司名）。 */
  assetId: string;
  /** 交易代码。 */
  symbol: string;
  /** 操作代码（见上）。 */
  action: string;
  /** 操作前状态。 */
  fromState: number;
  /** 操作后状态。 */
  toState: number;
  /** 原因说明（玩家可留空）。 */
  reason: string;
  /** 是否玩家手动操作（false = 每日结算自动判定）。 */
  manual: boolean;
}

export interface RegulationRiskView {
  /** 主模组是否已连接（false ⇒ 隐藏全部操作按钮并提示"需要主模组"）。 */
  bridgeReady: boolean;
  /**
   * **主模组已加载、但读取失败**（与 bridgeReady 组成三态，见 C# 侧 TryReadRiskWarning 注释）：
   *   bridgeReady=false && readFailed=false ⇒ 主模组没加载；
   *   readFailed=true                       ⇒ 装了但读不到（看 failureReason）；
   *   bridgeReady=true                      ⇒ 读取成功（assets 为空 = 暂无上市公司）。
   */
  readFailed: boolean;
  /** 读取失败的具体原因（空串 = 没失败）。界面必须原样显示，别把 bug 藏起来。 */
  failureReason: string;
  warningCount: number;
  delistingCount: number;
  delistedCount: number;
  /** 最近一次操作的结果文案。 */
  message: string;
  assets: RegulationRiskAsset[];
  /**
   * 最近的风险执行日志（**由新到旧**，桥接最多下发 40 条）。
   * 主模组保留 200 条；界面只展示前 20 条。
   */
  actions: RegulationRiskAction[];
}

export const EMPTY_SNAPSHOT: RegulationSnapshot = {
  panelCompact: false,
  revision: 0,
  statusMessage: "",
  inflation: {
    index: 0,
    pressure: 0,
    injected: 0,
    drained: 0,
    net: 0,
    level: "",
  },
  regulator: {
    priceLimitPercent: 0,
    leverageCap: 0,
    stampDutyPercent: 0,
    circuitBreakerThreshold: 0,
    circuitBroken: false,
    circuitBrokenUntilDay: -1,
    suspendedCount: 0,
    suspended: [],
    collectedTotal: 0,
    tradingSessionState: 0,
    tradingSessionLabel: "",
    tradingSessionNextOpen: "",
    tradingSessionEnabled: true,
    closeOnWeekends: true,
    tradingSessionToggleAvailable: false,
    alertCount: 0,
    mainMarketHalted: false,
    mainHaltReason: "",
    haltActive: false,
  },
  policies: [],
  listings: {
    ipoOpen: false,
    threshold: 0,
    bulkActive: false,
    bulkApproved: 0,
    bulkSkipped: 0,
    bulkPending: 0,
    pending: [],
    listed: [],
  },
  // 数值参数取契约 §4 的冻结默认值（阈值 70 / 刑期 30 / 没收 100），
  // 而不是 0 —— 刑期 0 越界（合法区间 1..360），没收 0 也表达不了「没收全部财产」。
  law: {
    enabled: false,
    crackdownActive: false,
    suspicionThreshold: 70,
    jailDays: 30,
    confiscationPercent: 100,
    scannedToday: 0,
    convictedTotal: 0,
    jailedNow: 0,
    confiscatedTotal: 0,
    lastSweepDay: -1,
    debtDeathEnabled: false,
    debtDeathsToday: 0,
    debtDeathsTotal: 0,
    liquidationReady: false,
    liquidationCount: 0,
    liquidationLoss: 0,
    articles: [],
    convicted: [],
    presets: [],
  },
  // 桥接未就绪时按"未连接 + 空列表"渲染：界面隐藏操作按钮而不是显示错误态。
  risk: {
    bridgeReady: false,
    readFailed: false,
    failureReason: "",
    warningCount: 0,
    delistingCount: 0,
    delistedCount: 0,
    message: "",
    assets: [],
    actions: [],
  },
  // 股价异动：C# 侧尚未下发 ⇒ ready=false，页签显示诚实空态（不是"0 只异动"）。
  abnormal: {
    ready: false,
    failureReason: "",
    rows: [],
  },
  // 异动预告：同上（读不到就空态，绝不显示"再涨 0% 触发"）。
  abnormalForecast: {
    ready: false,
    failureReason: "",
    rows: [],
  },
};

/**
 * 兜底读取：C# 侧尚未实现（或字段缺失）时返回默认值，
 * 而不是让 `snapshot.regulator.priceLimitPercent` 这种取值直接抛异常。
 * 面板被错误边界整体替换掉，比读到 0 更难排查。
 */
const safeNumberOr = (value: number | undefined, fallback: number): number =>
  Number.isFinite(value) ? (value as number) : fallback;

// ── 股价异动：键名容忍 + 逐行净化 ──────────────────────────────
//
// 异动监管由**另一条线**实现，C# 侧最终选用的快照键名可能与本文件约定的
// `abnormal` 不同（需求里出现过 abnormal* / moveAlert* 两种叫法）。
// 因此这里按**优先级**逐个探测，命中哪个都能用；一个都没命中 ⇒ ready=false。

const ABNORMAL_KEYS = ["abnormal", "abnormalMoves", "moveAlerts", "priceMoves"];

/** 从快照里取第一个「存在」的候选键（undefined / null 视为不存在）。 */
const firstPresent = (source: RegulationSnapshot | undefined, keys: string[]): any => {
  const bag = source as any;
  if (!bag) {
    return undefined;
  }

  for (let index = 0; index < keys.length; index++) {
    const candidate = bag[keys[index]];
    if (candidate !== undefined && candidate !== null) {
      return candidate;
    }
  }

  return undefined;
};

const normalizeDirection = (raw: any, cumulative: number): string => {
  const text = typeof raw === "string" ? raw.trim().toLowerCase() : "";
  if (text === "up" || text === "down") {
    return text;
  }

  // C# 侧没给 direction 时按累计偏离的符号兜底（− ⇒ 下跌异动 / + ⇒ 上涨异动）。
  // 这是**由真实字段推导**，不是编造；两者都取不到才返回空串（界面显示「—」）。
  if (cumulative < 0) {
    return "down";
  }

  if (cumulative > 0) {
    return "up";
  }

  return "";
};

const normalizeAbnormalRow = (row: any): RegulationAbnormalMove => {
  const cumulative = safeNumberOr(row?.cumulativeDeviationPercent, 0);
  const severity = typeof row?.severity === "string" ? row.severity.trim().toLowerCase() : "";

  return {
    assetId: typeof row?.assetId === "string" ? row.assetId : "",
    symbol: typeof row?.symbol === "string" ? row.symbol : "",
    name: typeof row?.name === "string" ? row.name : "",
    price: safeNumberOr(row?.price, 0),
    changePercent: safeNumberOr(row?.changePercent, 0),
    direction: normalizeDirection(row?.direction, cumulative),
    windowDays: safeNumberOr(row?.windowDays, 0),
    cumulativeDeviationPercent: cumulative,
    detectedDay: safeNumberOr(row?.detectedDay, -1),
    releaseDay: safeNumberOr(row?.releaseDay, -1),
    released: row?.released === true,
    severity: severity === "severe" ? "severe" : "general",
    trigger: typeof row?.trigger === "string" ? row.trigger.trim() : "",
    turnoverPercent: safeNumberOr(row?.turnoverPercent, 0),
    suspended: row?.suspended === true,
    announcementTitle: typeof row?.announcementTitle === "string" ? row.announcementTitle : "",
    announcementBody: typeof row?.announcementBody === "string" ? row.announcementBody : "",
  };
};

const readAbnormal = (source: RegulationSnapshot | undefined): RegulationAbnormalView => {
  const raw = firstPresent(source, ABNORMAL_KEYS);

  // 一个候选键都没出现 ⇒ C# 侧还没下发本节（异动监管在途）。
  if (raw === undefined) {
    return { ready: false, failureReason: "", rows: [] };
  }

  const list: any[] = Array.isArray(raw)
    ? raw
    : Array.isArray(raw && raw.rows)
      ? raw.rows
      : [];

  // ready 的判定：显式 boolean 优先；纯数组（C# 只下发列表）视为就绪；
  // 只有对象壳子时按"有没有行"判定（空壳 ⇒ 仍视为未就绪）。
  let ready = list.length > 0;
  if (Array.isArray(raw)) {
    ready = true;
  } else if (raw && typeof raw.ready === "boolean") {
    ready = raw.ready;
  }

  const failureReason =
    raw && !Array.isArray(raw) && typeof raw.failureReason === "string" ? raw.failureReason : "";

  const rows: RegulationAbnormalMove[] = [];
  for (let index = 0; index < list.length; index++) {
    rows.push(normalizeAbnormalRow(list[index]));
  }

  return { ready, failureReason, rows };
};

// ── 异动预告（abnormalForecast）：键名容忍 + 逐行净化 ──────────────
//
// 规范名是 `abnormalForecast`；同时兼容"嵌进 abnormal 对象里"的备选布局
// （`abnormal.forecast`）。一个都没命中 ⇒ ready=false（诚实空态，不显示 0%）。

const normalizeForecastRow = (row: any): RegulationAbnormalForecastRow => ({
  assetId: typeof row?.assetId === "string" ? row.assetId : "",
  symbol: typeof row?.symbol === "string" ? row.symbol : "",
  name: typeof row?.name === "string" ? row.name : "",
  price: safeNumberOr(row?.price, 0),
  changePercent: safeNumberOr(row?.changePercent, 0),
  moveLevel: safeNumberOr(row?.moveLevel, 0),
  // ⚠️ 哨兵值必须原样保留：-1 = 无数据 / -2 = 已异动。
  // 这里若兜底成 0，界面就会把"读不到"画成"再涨 0% 触发"（最严重的谎报）。
  percentToUpTrigger: safeNumberOr(row?.percentToUpTrigger, -1),
  percentToDownTrigger: safeNumberOr(row?.percentToDownTrigger, -1),
  // 窗口天数：-1 = 口径未知（旧版主模组没下发）⇒ 界面按"一般口径"之外的第三态处理。
  windowDays: safeNumberOr(row?.windowDays, -1),
  forecastTriggerKind:
    typeof row?.forecastTriggerKind === "string" ? row.forecastTriggerKind.trim() : "",
  lockedUntilDay: safeNumberOr(row?.lockedUntilDay, -1),
});

const readAbnormalForecast = (
  source: RegulationSnapshot | undefined,
): RegulationAbnormalForecastView => {
  const bag = source as any;
  let raw = bag ? bag.abnormalForecast : undefined;
  if (raw === undefined || raw === null) {
    const nested = bag ? bag.abnormal : undefined;
    if (nested && !Array.isArray(nested)) {
      raw = nested.forecast;
    }
  }

  if (raw === undefined || raw === null) {
    return { ready: false, failureReason: "", rows: [] };
  }

  const list: any[] = Array.isArray(raw) ? raw : Array.isArray(raw.rows) ? raw.rows : [];

  let ready = list.length > 0;
  if (Array.isArray(raw)) {
    ready = true;
  } else if (typeof raw.ready === "boolean") {
    ready = raw.ready;
  }

  const failureReason =
    raw && !Array.isArray(raw) && typeof raw.failureReason === "string" ? raw.failureReason : "";

  const rows: RegulationAbnormalForecastRow[] = [];
  for (let index = 0; index < list.length; index++) {
    rows.push(normalizeForecastRow(list[index]));
  }

  return { ready, failureReason, rows };
};

// ── 风险警示名单（risk.assets[]）：退市口径 + 按钮集合的净化 ──────────
//
// ⚠️ 这两栏（`delisted` / `displayState`）不是"界面自己推的 UI 状态"，而是主模组
// `AssetQuote.Delisted` 与 `RiskState` 的**只读镜像**（C# 侧 RiskMirrorRules 算 displayState）。
// 少了它们，并购退市（只置 Delisted、RiskState 仍 0）的公司会被统计进「正常」。

/** 操作按钮代码（冻结，逐字对应 C# 侧 `RiskMirrorRules.kAction*`）。 */
export const RISK_ACTION_ST = "st";
export const RISK_ACTION_STAR_ST = "starSt";
export const RISK_ACTION_DELIST = "delist";
export const RISK_ACTION_REMOVE_WARNING = "removeWarning";
export const RISK_ACTION_RESTRUCTURE = "restructure";

/** 风险状态码（与主模组 RiskWarningState 冻结取值一致）。 */
export const RISK_STATE_NORMAL = 0;
export const RISK_STATE_DELISTING = 3;
export const RISK_STATE_DELISTED = 4;

/**
 * C# 侧没有下发 `visibleActions` 时的兜底（旧版子项目 / 字段缺失）。
 *
 * 口径与 `RiskMirrorRules.VisibleActionCodes` **逐条一致**：已退市与退市整理期
 * 只剩「重组上市」，其余档位给全部按钮 —— 这样即使 C# 侧漏发，界面也不会冒出
 * 一堆点了必失败的按钮。
 */
export const defaultRiskVisibleActions = (displayState: number): string[] => {
  if (displayState === RISK_STATE_DELISTED || displayState === RISK_STATE_DELISTING) {
    return [RISK_ACTION_RESTRUCTURE];
  }

  return [
    RISK_ACTION_ST,
    RISK_ACTION_STAR_ST,
    RISK_ACTION_DELIST,
    RISK_ACTION_REMOVE_WARNING,
    RISK_ACTION_RESTRUCTURE,
  ];
};

/**
 * 逐行净化一条风险名单（旧版 C# 侧没有 `delisted` / `displayState` 时也不崩）。
 *
 * `displayState` 的兜底顺序：C# 下发的 `displayState` → `delisted ? 4 : state`。
 * 这条兜底不是"界面自己判风险"，而是**同一个折算规则的等价写法**
 * （C# 侧 `RiskMirrorRules.DisplayState` 就是 `delisted ? 4 : state`），
 * 用途仅仅是兼容"扩展先更新、主模组/子项目 C# 后更新"的中间态。
 */
const normalizeRiskAssetRow = (row: any): RegulationRiskAsset => {
  const rawState = safeNumberOr(row?.state, RISK_STATE_NORMAL);
  const delisted = row?.delisted === true;
  const displayState = safeNumberOr(row?.displayState, delisted ? RISK_STATE_DELISTED : rawState);
  const mergerDelisted =
    row?.mergerDelisted === true || (delisted && rawState !== RISK_STATE_DELISTED);
  const rawActions: any[] = Array.isArray(row?.visibleActions) ? row.visibleActions : [];
  const visibleActions: string[] = [];
  for (let i = 0; i < rawActions.length; i++) {
    const code = typeof rawActions[i] === "string" ? rawActions[i].trim() : "";
    if (code.length > 0) {
      visibleActions.push(code);
    }
  }

  return {
    assetId: typeof row?.assetId === "string" ? row.assetId : "",
    symbol: typeof row?.symbol === "string" ? row.symbol : "",
    name: typeof row?.name === "string" ? row.name : "",
    price: safeNumberOr(row?.price, 0),
    changePercent: safeNumberOr(row?.changePercent, 0),
    state: rawState,
    delisted,
    displayState,
    mergerDelisted,
    // 空数组 = C# 说"这一行没有可用按钮"（不是"没下发"）；只有完全没有该键时才兜底。
    visibleActions: Array.isArray(row?.visibleActions)
      ? visibleActions
      : defaultRiskVisibleActions(displayState),
    stateName: typeof row?.stateName === "string" ? row.stateName : "",
    prefix: typeof row?.prefix === "string" ? row.prefix : "",
    reason: typeof row?.reason === "string" ? row.reason : "",
    sinceDay: safeNumberOr(row?.sinceDay, -1),
    delistingDaysRemaining: safeNumberOr(row?.delistingDaysRemaining, 0),
    delistingDayIndex: safeNumberOr(row?.delistingDayIndex, 0),
    blocksOpening: row?.blocksOpening === true,
  };
};

export const readSnapshot = (value: RegulationSnapshot | undefined): RegulationSnapshot => {
  const snapshot = value as RegulationSnapshot | undefined;
  if (!snapshot) {
    return EMPTY_SNAPSHOT;
  }

  return {
    revision: safeNumberOr(snapshot.revision, 0),
    statusMessage: typeof snapshot.statusMessage === "string" ? snapshot.statusMessage : "",
    panelCompact: snapshot.panelCompact === true,
    inflation: {
      index: safeNumberOr(snapshot.inflation?.index, 0),
      pressure: safeNumberOr(snapshot.inflation?.pressure, 0),
      injected: safeNumberOr(snapshot.inflation?.injected, 0),
      drained: safeNumberOr(snapshot.inflation?.drained, 0),
      net: safeNumberOr(snapshot.inflation?.net, 0),
      level: typeof snapshot.inflation?.level === "string" ? snapshot.inflation.level : "",
    },
    regulator: {
      priceLimitPercent: safeNumberOr(snapshot.regulator?.priceLimitPercent, 0),
      leverageCap: safeNumberOr(snapshot.regulator?.leverageCap, 0),
      stampDutyPercent: safeNumberOr(snapshot.regulator?.stampDutyPercent, 0),
      circuitBreakerThreshold: safeNumberOr(snapshot.regulator?.circuitBreakerThreshold, 0),
      circuitBroken: snapshot.regulator?.circuitBroken === true,
      circuitBrokenUntilDay: safeNumberOr(snapshot.regulator?.circuitBrokenUntilDay, -1),
      suspendedCount: safeNumberOr(snapshot.regulator?.suspendedCount, 0),
      suspended: Array.isArray(snapshot.regulator?.suspended) ? snapshot.regulator.suspended : [],
      collectedTotal: safeNumberOr(snapshot.regulator?.collectedTotal, 0),
      tradingSessionState: safeNumberOr(snapshot.regulator?.tradingSessionState, 0),
      tradingSessionLabel: typeof snapshot.regulator?.tradingSessionLabel === "string"
        ? snapshot.regulator.tradingSessionLabel
        : "",
      tradingSessionEnabled: snapshot.regulator?.tradingSessionEnabled === true,
      closeOnWeekends: snapshot.regulator?.closeOnWeekends === true,
      tradingSessionToggleAvailable: snapshot.regulator?.tradingSessionToggleAvailable === true,
      tradingSessionNextOpen: typeof snapshot.regulator?.tradingSessionNextOpen === "string"
        ? snapshot.regulator.tradingSessionNextOpen
        : "",
      alertCount: safeNumberOr(snapshot.regulator?.alertCount, 0),
      mainMarketHalted: snapshot.regulator?.mainMarketHalted === true,
      mainHaltReason: typeof snapshot.regulator?.mainHaltReason === "string"
        ? snapshot.regulator.mainHaltReason
        : "",
      // C# 侧 `MarketHaltRules.IsHaltedForDisplay` 的结果是权威口径，这里**再按同一规则兜一次底**
      // （任一为真）：旧版主模组 / 旧存档缺 `haltActive` 时，也绝不会出现
      // "主模组已熔断、面板显示正常"的自相矛盾。
      haltActive: snapshot.regulator?.haltActive === true
        || snapshot.regulator?.mainMarketHalted === true
        || snapshot.regulator?.circuitBroken === true,
    },
    policies: Array.isArray(snapshot.policies) ? snapshot.policies : [],
    listings: {
      ipoOpen: snapshot.listings?.ipoOpen === true,
      threshold: safeNumberOr(snapshot.listings?.threshold, 0),
      bulkActive: snapshot.listings?.bulkActive === true,
      bulkApproved: safeNumberOr(snapshot.listings?.bulkApproved, 0),
      bulkSkipped: safeNumberOr(snapshot.listings?.bulkSkipped, 0),
      bulkPending: safeNumberOr(snapshot.listings?.bulkPending, 0),
      pending: Array.isArray(snapshot.listings?.pending) ? snapshot.listings.pending : [],
      listed: Array.isArray(snapshot.listings?.listed) ? snapshot.listings.listed : [],
    },
    // 与上面同样严格：布尔一律 `=== true`，数组一律 Array.isArray，数字一律 safeNumberOr。
    // 数字兜底用契约 §4 的默认值（C# 侧尚未推 law 时，步进器要站在合法档位上，
    // 而不是显示越界的 0 —— 例如基准刑期合法区间是 1..360）。
    law: {
      enabled: snapshot.law?.enabled === true,
      crackdownActive: snapshot.law?.crackdownActive === true,
      suspicionThreshold: safeNumberOr(snapshot.law?.suspicionThreshold, 70),
      jailDays: safeNumberOr(snapshot.law?.jailDays, 30),
      confiscationPercent: safeNumberOr(snapshot.law?.confiscationPercent, 100),
      scannedToday: safeNumberOr(snapshot.law?.scannedToday, 0),
      convictedTotal: safeNumberOr(snapshot.law?.convictedTotal, 0),
      jailedNow: safeNumberOr(snapshot.law?.jailedNow, 0),
      confiscatedTotal: safeNumberOr(snapshot.law?.confiscatedTotal, 0),
      lastSweepDay: safeNumberOr(snapshot.law?.lastSweepDay, -1),
      debtDeathEnabled: snapshot.law?.debtDeathEnabled === true,
      debtDeathsToday: safeNumberOr(snapshot.law?.debtDeathsToday, 0),
      debtDeathsTotal: safeNumberOr(snapshot.law?.debtDeathsTotal, 0),
      liquidationReady: snapshot.law?.liquidationReady === true,
      liquidationCount: safeNumberOr(snapshot.law?.liquidationCount, 0),
      liquidationLoss: safeNumberOr(snapshot.law?.liquidationLoss, 0),
      articles: Array.isArray(snapshot.law?.articles) ? snapshot.law.articles : [],
      convicted: Array.isArray(snapshot.law?.convicted) ? snapshot.law.convicted : [],
      presets: Array.isArray(snapshot.law?.presets) ? snapshot.law.presets : [],
    },
    // 风险警示与退市：布尔一律 `=== true`，数组一律 Array.isArray，数字一律 safeNumberOr。
    // 逐行净化：C# 侧旧版本没有这些字段时，行里也不会出现 undefined（否则渲染会崩）。
    risk: {
      bridgeReady: snapshot.risk?.bridgeReady === true,
      readFailed: snapshot.risk?.readFailed === true,
      failureReason:
        typeof snapshot.risk?.failureReason === "string" ? snapshot.risk.failureReason : "",
      warningCount: safeNumberOr(snapshot.risk?.warningCount, 0),
      delistingCount: safeNumberOr(snapshot.risk?.delistingCount, 0),
      delistedCount: safeNumberOr(snapshot.risk?.delistedCount, 0),
      message: typeof snapshot.risk?.message === "string" ? snapshot.risk.message : "",
      assets: Array.isArray(snapshot.risk?.assets)
        ? snapshot.risk.assets.map((row) => normalizeRiskAssetRow(row))
        : [],
      actions: Array.isArray(snapshot.risk?.actions)
        ? snapshot.risk.actions.map((row) => ({
            dayIndex: safeNumberOr(row?.dayIndex, 0),
            revision: safeNumberOr(row?.revision, 0),
            assetId: typeof row?.assetId === "string" ? row.assetId : "",
            symbol: typeof row?.symbol === "string" ? row.symbol : "",
            action: typeof row?.action === "string" ? row.action : "",
            fromState: safeNumberOr(row?.fromState, 0),
            toState: safeNumberOr(row?.toState, 0),
            reason: typeof row?.reason === "string" ? row.reason : "",
            manual: row?.manual === true,
          }))
        : [],
    },
    // 股价异动：键名容忍 + 逐行净化（见文件上方 ABNORMAL_KEYS 的说明）。
    abnormal: readAbnormal(snapshot),
    abnormalForecast: readAbnormalForecast(snapshot),
  };
};
