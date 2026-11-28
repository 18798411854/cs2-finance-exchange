import { bindValue, trigger } from "cs2/api";
import { EMPTY_SNAPSHOT, ExchangeSnapshot } from "exchange/types";

/**
 * 绑定约定（重要）：
 * C# 侧的触发器全部注册为 Colossal.UI.Binding.RawTriggerBinding，
 * 其回调签名是 Action<IJsonReader>，对应的 JS API 是 trigger(group, name, ...args)。
 *
 * 不能用 bindTriggerWithArgs：那是配对类型化 TriggerBinding<T1..T3> 的，
 * 与 RawTriggerBinding 错配时调用会被静默丢弃，游戏内表现为“按钮点了没反应”。
 * 另外类型化 TriggerBinding 最多只支持 3 个参数，而下单需要 5 个，
 * 因此这里统一使用 trigger。
 */

export const snapshotBinding = bindValue<ExchangeSnapshot>(
  "FinanceExchange",
  "snapshot",
  EMPTY_SNAPSHOT,
);

/**
 * 面板显示模式（false = 全屏，true = 小窗口）。
 * **独立绑定**，不塞进 ExchangeSnapshot：它是纯界面偏好，直读设置页的
 * `Setting.SmallWindowMode`，因此快照结构与契约字段清单都不受影响。
 */
export const smallWindowModeBinding = bindValue<boolean>(
  "FinanceExchange",
  "smallWindowMode",
  false,
);

/** 切换显示模式（C# 侧写 Setting + ApplyAndSave 持久化，重进游戏保持）。 */
export const setSmallWindowMode = (enabled: boolean) =>
  // 布尔必须转 1/0：Cohtml 的 trigger 遇到布尔参数会把它**及其后的参数**静默丢弃（2026-11-14 实测）。
  trigger("FinanceExchange", "setSmallWindowMode", enabled ? 1 : 0);

/**
 * **界面缩放百分比**（85–150，默认 100）：整个面板等比放大，字号/间距/列宽一起放大，
 * 用于 4K / 高 DPI 屏幕（默认 100% 时文字偏小）。
 *
 * 与 `smallWindowMode` 完全同一套：**独立绑定**直读设置页的
 * `Setting.UiScalePercent`，不塞进 ExchangeSnapshot ⇒ 快照结构与契约字段清单不变。
 */
export const uiScalePercentBinding = bindValue<number>(
  "FinanceExchange",
  "uiScalePercent",
  100,
);

/** 新手引导完成状态：独立设置绑定，不进入行情快照。 */
export const onboardingCompletedBinding = bindValue<boolean>(
  "FinanceExchange",
  "onboardingCompleted",
  false,
);

/** 完成引导或从顶栏重播时写入设置并持久化。 */
export const setOnboardingCompleted = (completed: boolean) =>
  trigger("FinanceExchange", "setOnboardingCompleted", completed ? 1 : 0);

/** 基金引导完成状态：独立设置绑定，不进入行情快照。 */
export const fundOnboardingCompletedBinding = bindValue<boolean>(
  "FinanceExchange",
  "fundOnboardingCompleted",
  false,
);

/** 完成或重播基金引导时写入设置并持久化。 */
export const setFundOnboardingCompleted = (completed: boolean) =>
  trigger("FinanceExchange", "setFundOnboardingCompleted", completed ? 1 : 0);

/*
 * 市银行四个操作（契约 §十八）。
 * 参数只有一个金额（double）；C# 侧对应 ExchangeStore.BankDeposit / BankWithdraw /
 * BankBorrow / BankRepay（都返回状态码字符串）。
 * 触发器名字**必须逐字一致**：bankDeposit / bankWithdraw / bankBorrow / bankRepay
 * （与 C# 的 RawTriggerBinding 配对；改名要两边一起改，否则调用会被静默丢弃。）
 */
export const bankDeposit = (amount: number) =>
  trigger("FinanceExchange", "bankDeposit", amount);

export const bankWithdraw = (amount: number) =>
  trigger("FinanceExchange", "bankWithdraw", amount);

export const bankBorrow = (amount: number) =>
  trigger("FinanceExchange", "bankBorrow", amount);

export const bankRepay = (amount: number) =>
  trigger("FinanceExchange", "bankRepay", amount);

/* 城市债券（契约第十九）：bondIssue / bondBuy / bondSell，各 1 个 double 面值。 */
export const bondIssue = (amount: number) => trigger("FinanceExchange", "bondIssue", amount);
export const bondBuy = (amount: number) => trigger("FinanceExchange", "bondBuy", amount);
export const bondSell = (amount: number) => trigger("FinanceExchange", "bondSell", amount);

/*
 * 期权买入（0.6.9 之后的新玩法）：`buyOption(assetId, strikeIndex, isCall, contracts)`。
 * C# 侧对应 `ExchangeStore.BuyOption`（返回状态串，成功/失败都由它决定），
 * 触发器名**必须逐字一致**，否则调用会被静默丢弃（表现为"点了没反应"）。
 * 价格不由界面算：传进去的只有标的、行权价档位、方向、张数。
 */
export const buyOption = (
  assetId: string,
  strikeIndex: number,
  isCall: boolean,
  contracts: number,
  ) => trigger("FinanceExchange", "buyOption", assetId + "|" + strikeIndex + "|" + (isCall ? 1 : 0) + "|" + contracts);

/*
 * 期权平仓：`closeOption(assetId, strike, isCall, contracts)`。
 * C# 侧对应 `ExchangeStore.SellOption`（按做市方买回价 `OptionRules.BidPrice` 成交）。
 *
 * 为什么第二个参数是**行权价数值**而不是档位下标（与买入不同）：
 * 持仓是开仓时锁定的行权价，可能来自旧网格；用下标反查会平错行。
 * 触发器名同样必须逐字一致，错了就是"点了没反应"。
 */
export const closeOption = (
  assetId: string,
  strike: number,
  isCall: boolean,
  contracts: number,
  ) => trigger("FinanceExchange", "closeOption", assetId + "|" + strike + "|" + (isCall ? 1 : 0) + "|" + contracts);

/*
 * 打新申购：`subscribeIpo(ipoId, shareCount)`。
 *
 * C# 侧对应 `ExchangeStore.SubscribeIpo`（一级市场：立即冻结 shareCount × 发行价，
 * 上市日结算中签与退款）。触发**不可撤单** —— 与 A 股口径一致，所以这里没有 cancel。
 * 触发器名必须逐字一致，否则调用会被静默丢弃（表现为"点了没反应"）。
 * 发行价与拒绝理由都由 C# 决定：界面只传要申多少股。
 */
export const subscribeIpo = (ipoId: string, shareCount: number) =>
  trigger("FinanceExchange", "subscribeIpo", ipoId, shareCount);

/*
 * 交易中心（独立模组 ExchangeBuilding）：只读它的快照 group，**不写它的任何状态**。
 * rescan 只在用户主动点「重新探测」时调用（平时绝不自动调）。
 */
export const buildingCenterBinding = bindValue<any>("ExchangeBuilding", "snapshot", null);

export const buildingCenterRescan = () => trigger("ExchangeBuilding", "rescan");

/*
 * 并购（契约第廿二）：mergerApprove / mergerReject 各收 1 个 string（proposalId）；
 * mergerApproveAll 无参。
 */
export const mergerApprove = (proposalId: string) =>
  trigger("FinanceExchange", "mergerApprove", proposalId);

export const mergerReject = (proposalId: string) =>
  trigger("FinanceExchange", "mergerReject", proposalId);

export const mergerApproveAll = () => trigger("FinanceExchange", "mergerApproveAll");

/** 市民贷款利率（%）/ 期限（天）：各 1 个 double。 */
export const setLoanRate = (percent: number) => trigger("FinanceExchange", "setLoanRate", percent);

export const setLoanTerm = (days: number) => trigger("FinanceExchange", "setLoanTerm", days);

/** 贷款审批：批准/驳回各 1 个 string（applicationId）；全部批准无参。 */
export const loanApprove = (id: string) => trigger("FinanceExchange", "loanApprove", id);

export const loanReject = (id: string) => trigger("FinanceExchange", "loanReject", id);

export const loanApproveAll = () => trigger("FinanceExchange", "loanApproveAll");

/** 审批方式：0 = 自动，1 = 玩家。 */
export const setLoanApprovalMode = (mode: number) =>
  trigger("FinanceExchange", "setLoanApprovalMode", mode);

/*
 * 违约拍卖（契约第十九）：auctionAll 无参；auctionOne 收 1 个 string（市民标识）。
 * 引擎侧触发器尚未交付 ⇒ 现在调用会被静默丢弃（不崩），字段到位后自动生效。
 */
export const auctionAll = () => trigger("FinanceExchange", "auctionAll");

export const auctionOne = (citizenId: string) =>
  trigger("FinanceExchange", "auctionOne", citizenId);

export const placeOrder = (
  assetId: string,
  side: "long" | "short",
  quantity: number,
  leverage: number,
  limitPrice: number,
) => trigger("FinanceExchange", "placeOrder", assetId, side, quantity, leverage, limitPrice);

/**
 * 集合竞价 / 隔夜挂单（`AUCTION-OVERNIGHT-DESIGN.md` §三 / §五）。
 *
 * 参数与 `placeOrder` 完全一致（主仓与期货共用）：`limitPrice` = 0 表示市价单。
 * C# 侧对应 `ExchangeStore.PlaceAuctionOrder`，下单成功会**冻结**保证金（可用保证金立即减少）。
 * 触发器名字必须与 C# 的 RawTriggerBinding 逐字一致，否则调用会被静默丢弃。
 */
export const placeAuctionOrder = (
  assetId: string,
  side: "long" | "short",
  quantity: number,
  leverage: number,
  limitPrice: number,
) =>
  trigger("FinanceExchange", "placeAuctionOrder", assetId, side, quantity, leverage, limitPrice);

/** 撤单：只接受**玩家自己的**挂单，且只有 09:15–09:20 / 隔夜窗口可撤（09:20 后 C# 会拒）。 */
export const cancelAuctionOrder = (orderId: string) =>
  trigger("FinanceExchange", "cancelAuctionOrder", orderId);

/**
 * 挂一笔**平仓**集合竞价 / 隔夜平仓单（3 个参数：持仓 id / 数量 / 限价）。
 *
 * 与 `placeAuctionOrder` 的差别：冻结的是**持仓数量**而不是资金；
 * `limitPrice` = 0 表示市价平仓单（只在 09:20 前允许）。
 * C# 侧对应 `ExchangeStore.PlaceCloseAuctionOrder`；撮合发生在次日 09:30 开盘
 * （成交价 = 开盘价，A 股语义：卖单限价 ≤ 开盘价、买单限价 ≥ 开盘价才成交）。
 * 撤单沿用 `cancelAuctionOrder`（同一个队列、同一个 09:20 撤单窗口）。
 */
export const placeCloseAuctionOrder = (
  positionId: string,
  quantity: number,
  limitPrice: number,
) => trigger("FinanceExchange", "placeCloseAuctionOrder", positionId, quantity, limitPrice);

/**
 * 撤自己的**涨跌停封单**（`docs/SEALED-ORDER-DESIGN.md`）。
 *
 * A 股口径：涨停排队买 / 跌停排队卖**随时可撤**，只有集合竞价 09:20–09:30 不可撤。
 * 时间判定全在 C#（`ExchangeStore.CancelSealedOrder`），界面不自算；
 * 拒绝原因会经 `Cancel rejected: ...` 回传到状态栏（含 "cannot cancel"）。
 */
export const cancelSealedOrder = (orderId: string) =>
  trigger("FinanceExchange", "cancelSealedOrder", orderId);

export const closePosition = (positionId: string, quantity: number) =>
  trigger("FinanceExchange", "closePosition", positionId, quantity);

export const closeAll = () => trigger("FinanceExchange", "closeAll");

/** 面板可见性：C# 侧不可见时跳过快照重建（省下每次 ~69 KB 分配 + 532 键编组）。 */
export const setPanelVisible = (visible: boolean) =>
  trigger("FinanceExchange", "setPanelVisible", visible ? 1 : 0);

export const setPaused = (paused: boolean) =>
  trigger("FinanceExchange", "setPaused", paused ? 1 : 0);

export const upgradeExchange = () => trigger("FinanceExchange", "upgradeExchange");

/**
 * 面板内一键切换「规定时段 ↔ 不限时段」。
 * C# 侧改的是与设置页**同一个** `Setting.EnableTradingHours`（同源），
 * 并走 `ApplyAndSave()` 持久化（重进游戏保持），同时立即生效。
 */
export const setTradingHours = (enabled: boolean) =>
  trigger("FinanceExchange", "setTradingHours", enabled ? 1 : 0);

/**
 * 告知 C# 当前选中的标的。
 * K 线数据量较大，C# 只对选中的标的输出蜡烛数组，
 * 因此界面每次切换标的都必须调用一次，否则图表会一直显示旧标的的 K 线。
 */
export const selectAsset = (assetId: string) =>
  trigger("FinanceExchange", "selectAsset", assetId);

/**
 * 调整**市民**交易手续费率（单位 %）：面板「资金」页签的「文本框 + 确定」提交。
 *
 * C# 侧是 `RawTriggerBinding(kGroup, "setCitizenFee", OnSetCitizenFee)`，配对 `trigger(...)`。
 * 校验分工：**范围（0 ~ 2%）与非法值只由 C# 判**（`ExchangeStore.TrySetCitizenFeePercent`），
 * 被拒时不会写设置、也不会推高 Revision ⇒ 输入框保持原值；
 * 界面侧的红字只负责"提交前的快速反馈"，不是最终裁判。
 *
 * 注：**玩家自己的下单手续费固定为 0**（玩家要求），界面上那一行是只读展示，
 * 因此这里**没有** setTradingFee 触发器 —— 不存在能改它的界面入口。
 */
export const setCitizenFee = (percent: number) =>
  trigger("FinanceExchange", "setCitizenFee", percent);

/**
 * 突发事件模式三态（契约 §十 v1.4）：`off` / `random` / `manual`。
 *
 * C# 侧是 `RawTriggerBinding(kGroup, "setMarketEventMode", …)`，
 * 因此这里必须用 `trigger(group, name, …)` 配对（**不是** bindTriggerWithArgs）。
 * C# 会写回 `Setting.MarketEventMode` 并 `ApplyAndSave()`：
 * 只改领域层会被运行时的设置推送覆盖回去（表现为"点了又弹回原值"）。
 */
export const setMarketEventMode = (mode: string) =>
  trigger("FinanceExchange", "setMarketEventMode", mode);

/**
 * 手动触发一个突发事件（仅「玩家控制」模式下的界面入口）。
 * `targetAssetId` 传空串表示全市场 / 板块事件（目标由事件定义决定）。
 * 规则与拒绝逻辑全部在领域层 `ExchangeStore.TriggerMarketEvent`。
 */
export const triggerMarketEvent = (eventId: string, targetAssetId: string) =>
  trigger("FinanceExchange", "triggerMarketEvent", eventId, targetAssetId);

/**
 * 手动触发一个**大盘级（全市场）**突发事件（v0.6.3 玩家要求：大盘事件只由玩家触发）。
 *
 * 无参数：领域层 `ExchangeStore.TriggerMarketWideEvent` 从**大盘目录 8 条**里按权重抽一条，
 * 立即施加到全市场，并把「事件名 + 方向 + 幅度」写进 `statusMessage`（界面状态条直接显示）。
 * 拒绝逻辑（64 上限 / 没有可交易标的）同样由领域层给出原因。
 * C# 侧配对的是 `RawTriggerBinding(kGroup, "triggerMarketWideEvent", …)` ⇒ 用 `trigger(...)`。
 */
export const triggerMarketWideEvent = () =>
  trigger("FinanceExchange", "triggerMarketWideEvent");

/**
 * **提议公司行动**（第一批 ③ 收敛版）：回购 / 增发。
 *
 * 三个参数：`assetId`（标的 id）+ `kind`（1 = 增发、2 = 回购，与 C# `CapitalActionKind` 一致）
 * + `percent`（要动总股本的百分比，领域层只收 5 ~ 10）。
 * 领域层只接受**自己持有**的标的，且所有频率闸门（同股 20 日 / 每日 1 次 / 每 12 日 3 次）照旧生效 ——
 * 界面不做任何预判，被拒原因由领域层写进 `ext.lastCapitalActionStatus`，下一帧就能看到。
 * C# 侧配对 `RawTriggerBinding(kGroup, "requestCapitalAction", …)` ⇒ 用 `trigger(...)`。
 */
export const requestCapitalAction = (assetId: string, kind: number, percent: number) =>
  trigger("FinanceExchange", "requestCapitalAction", assetId, kind, percent);

/**
 * **占董事席位**（玩法 A）：`assetId` 一个参数。
 *
 * 前置由领域层判定（单一持仓 ≥5% 总股本、每标的仅一席、同一账户的席位上限），
 * 界面不预判 —— 被拒原因由 `ExchangeStore.ClaimDirectorSeat` 写进 `statusMessage` 原文。
 * C# 侧配对 `RawTriggerBinding(kGroup, "claimDirectorSeat", OnClaimDirectorSeat)`。
 */
export const claimDirectorSeat = (assetId: string) =>
  trigger("FinanceExchange", "claimDirectorSeat", assetId);

/**
 * **举旗否决**（玩法 A）：消耗一次否决配额，声明「该标的下一次资本动作我拦」。
 *
 * 配额与冷却（`directorSeatVetoLeft` / `directorSeatNextReadyDay`）全部由领域层维护，
 * 界面只读这两个数决定按钮是否置灰 —— 但也**不拦点击**：拦了玩家看不到拒绝原因。
 */
export const armDirectorVeto = (assetId: string) =>
  trigger("FinanceExchange", "armDirectorVeto", assetId);

/**
 * **设分批卖单**（玩法 B）：`assetId` + 目标股数 + 每日成交量占比（5~25，传 0 走默认 10）。
 *
 * 领域层会夹取百分比（`SellPlanRules.ClampDayCapPercent`）、校验是否持有该标的，
 * 并把「当日无成交量」标成 `estimatedDays = -1`。界面不做任何预判。
 */
export const setSellPlan = (assetId: string, targetShares: number, dayCapPercent: number) =>
  trigger("FinanceExchange", "setSellPlan", assetId, targetShares, dayCapPercent);

/** **撤分批卖单**（玩法 B）：`assetId` 一个参数（同一标的只允许一张在途单）。 */
export const cancelSellPlan = (assetId: string) =>
  trigger("FinanceExchange", "cancelSellPlan", assetId);

/**
 * **设定投**（玩法 D）：`assetId` + 每期金额 + 可选模式；**金额传 0 = 关闭定投**。
 *
 * `mode = "market"` 时 `assetId` 忽略：按大盘指数权重买入全部可买成分股（全市场定投）。
 * 金额区间（1 万 ~ 5,000 万）与周期（5 个游戏日）由 `DipRules` 夹取，
 * 界面只把玩家输入原样透传 —— 夹取后的真实值下一帧从 `ext.dip` 读回来显示。
 */
export const setDipPlan = (
  assetId: string,
  amountPerCycle: number,
  mode: "single" | "market" = "single",
) => trigger("FinanceExchange", "setDipPlan", assetId, amountPerCycle, mode);

/**
 * **接大宗**（玩法 C）：`assetId` 一个参数。
 *
 * 接多少**不由界面决定**：领域层按「剩余可接量 ∩ 现金能买多少手」自动定量，
 * 并把成交价、锁定日写进快照。界面传股数只会造成"显示一个数、成交另一个数"。
 */
export const acceptBlockTrade = (assetId: string) =>
  trigger("FinanceExchange", "acceptBlockTrade", assetId);

/**
 * **买入可转债**（玩法 E）：`assetId`（正股标的 id）+ 面值（元）。
 *
 * 一张转债面值 100 元，填 1000 = 买 10 张。面值区间与"够不够现金"由领域层判定
 * （`ExchangeStore.BuyConvertibleBond`），界面只把玩家输入原样透传 ——
 * 夹取后的真实成交面值下一帧从 `ext.convertibleBonds[].convertibleBondFaceValue` 读回来。
 */
export const buyConvertibleBond = (assetId: string, faceValue: number) =>
  trigger("FinanceExchange", "buyConvertibleBond", assetId, faceValue);

/**
 * **转股**（玩法 E）：`assetId` + 面值；**面值传 0 = 全部转股**。
 *
 * 守恒等式（文档 §11.1 ③）：转股前持有 F 元面值 ⇒ 股数 `floor(F ÷ 转股价)`、
 * 零头以现金退还，债仓减少 F = 股票仓增加 + 现金退还，三处之和恒等于 F。
 * 界面不做这个计算，也不允许玩家自己填「转多少股」—— 只有面值是输入，股数由引擎给出。
 */
export const convertBond = (assetId: string, faceValue: number) =>
  trigger("FinanceExchange", "convertBond", assetId, faceValue);

/*
 * ===== 基金经理（轻量版）=====
 *
 * 5 个入口全部走**单字符串打包**（绕开 Cohtml 对布尔 / 多参数的截断）：
 *   createFund   = name|strategy|seed|mgmtPercent
 *   subscribeFund= fundId|amount
 *   redeemFund   = fundId|amount
 *   setFundOpen  = fundId|0/1   ← 布尔只以字符串 "0"/"1" 出现
 *   closeFund    = fundId
 * C# 侧逐字配对 RawTriggerBinding，参数顺序不得改动。
 */

/** 成立基金：策略 0=宽基 1=红利 2=成长 3=事件；管理费传年化百分比（0.5–2）。 */
export const createFund = (
  name: string,
  strategy: number,
  seed: number,
  mgmtPercent: number,
) =>
  trigger(
    "FinanceExchange",
    "createFund",
    name + "|" + strategy + "|" + seed + "|" + mgmtPercent,
  );

/** 玩家申购：从账户现金出资，按当前 NAV 折份额。 */
export const subscribeFund = (fundId: string, amount: number) =>
  trigger("FinanceExchange", "subscribeFund", fundId + "|" + amount);

/** 玩家赎回：按当前 NAV 销毁份额，现金回账户。 */
export const redeemFund = (fundId: string, amount: number) =>
  trigger("FinanceExchange", "redeemFund", fundId + "|" + amount);

/** 开关外部申购：布尔打包成 "0"/"1"，绝不裸传。 */
export const setFundOpen = (fundId: string, open: boolean) =>
  trigger("FinanceExchange", "setFundOpen", fundId + "|" + (open ? "1" : "0"));

/** 清盘：按份额比例兑付，外部份额经市民资金池支付。 */
export const closeFund = (fundId: string) =>
  trigger("FinanceExchange", "closeFund", fundId);

/*
 * ===== 城市托底基金（真实持仓）=====
 * setBackstopPlan = 0/1|triggerPercent|dailyBuyBudget|maxHoldingPercent|takeProfitPercent|dailySellBudget
 * 布尔只以字符串 "0"/"1" 出现；其余 5 个数字由 C# 再做区间校验。
 * 保存只改计划，不立即下单 —— 自动买卖在下一游戏日收盘执行。
 */
export const setBackstopPlan = (
  enabled: boolean,
  triggerPercent: number,
  dailyBuyBudget: number,
  maxHoldingPercent: number,
  takeProfitPercent: number,
  dailySellBudget: number,
) =>
  trigger(
    "FinanceExchange",
    "setBackstopPlan",
    (enabled ? "1" : "0") +
      "|" +
      triggerPercent +
      "|" +
      dailyBuyBudget +
      "|" +
      maxHoldingPercent +
      "|" +
      takeProfitPercent +
      "|" +
      dailySellBudget,
  );
