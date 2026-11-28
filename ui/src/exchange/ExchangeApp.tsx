import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { AuctionQuoteSection } from "./AuctionQuoteSection";
import { LoanApprovalSection } from "./LoanApprovalSection";
import { CitizenLoanBook } from "./CitizenLoanBook";
import { EarningsPanel } from "./EarningsPanel";
import { IpoPanel } from "./IpoPanel";
import { FundPanel } from "./FundPanel";
import { BackstopPanel } from "./BackstopPanel";
import { DirectorSeatPanel } from "./DirectorSeatPanel";
import { createPortal } from "react-dom";
import { useValue } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { Panel } from "cs2/ui";
import {
  closeAll,
  closePosition,
  placeOrder,
  cancelAuctionOrder,
  cancelSealedOrder,
  placeAuctionOrder,
  placeCloseAuctionOrder,
  selectAsset,
  auctionAll,
  auctionOne,
  bankBorrow,
  bankDeposit,
  bankRepay,
  bankWithdraw,
  bondBuy,
  subscribeIpo,
  setPanelVisible,
  setLoanRate,
  setLoanApprovalMode,
  loanApprove,
  loanApproveAll,
  loanReject,
  setLoanTerm,
  buildingCenterBinding,
  buildingCenterRescan,
  bondIssue,
  bondSell,
  setCitizenFee,
  setMarketEventMode,
  setPaused,
  setSmallWindowMode,
  smallWindowModeBinding,
  snapshotBinding,
  uiScalePercentBinding,
  onboardingCompletedBinding,
  setOnboardingCompleted,
  fundOnboardingCompletedBinding,
  setFundOnboardingCompleted,
  triggerMarketEvent,
  requestCapitalAction,
  triggerMarketWideEvent,
  upgradeExchange,
  acceptBlockTrade,
  armDirectorVeto,
  buyConvertibleBond,
  convertBond,
  cancelSellPlan,
  claimDirectorSeat,
  setDipPlan,
  setSellPlan,
  createFund,
  subscribeFund,
  redeemFund,
  setFundOpen,
  closeFund,
  setBackstopPlan,
} from "exchange/bindings";
import {
  AssetKind,
  AssetQuote,
  CityBankView,
  CitizenLoansView,
  CityBondView,
  ExchangeProgress,
  ExchangeSnapshot,
  FactorView,
  FillView,
  LeaderboardRowView,
  LeaderboardSeatView,
  LiquidationStats,
  MarketEventOptionView,
  MarketEventView,
  MarketIndex,
  EMPTY_FUTURES_INDEX,
  PositionView,
  PositionFinanceRowView,
  InstitutionRow,
  BlockHolderView,
  DividendRowView,
  MergerArbitrageRowView,
  PolicyImpactRowView,
  SettlementRecordView,
  TradeSide,
} from "exchange/types";
import { bankPanel } from "exchange/bankPanel";
// 集合竞价 + 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md §五）：
// 盘口上方的竞价条 + 「挂单」页签（隔夜挂单单独一栏）。自包含组件，内联样式。
import { AuctionOrdersPanel, AuctionStrip, AUCTION_PHASE } from "exchange/AuctionPanel";
// 涨跌停封单的一行显示（`docs/SEALED-ORDER-DESIGN.md` §四）。自包含组件，内联样式，
// 不改 styles.css 的任何既有规则。
import { SealedOrderStrip } from "exchange/SealedOrderStrip";
import { BlockTradesPanel, DipPlanPanel, SellPlansPanel } from "exchange/AdvancedPanels";
import { ConvertibleBondPanel } from "exchange/ConvertibleBondPanel";
// 「挂单」页签里的封单一栏（玩家自己的封单 + 撤单按钮）。同样是自包含组件 + 内联样式。
import { SealedOrdersPanel } from "exchange/SealedOrdersPanel";
import { exchangePanel } from "exchange/panelStore";
import styles from "exchange/styles.css";
import { ErrorBoundary } from "shared/ErrorBoundary";
// 运行时尺寸分档（cohtml 不支持媒体查询）：读 window.innerWidth/innerHeight ⇒
// 给面板根容器挂 data-fx-size / data-fx-density，自适应规则只写在对应档位作用域下。
import { fxRootAttrs, readFxEnv, useFxEnv } from "shared/fxSize";
// 数值格式化统一走公共层（四个模组 UI 共用一份；此处按本文件的既有名字取别名）。
import {
  formatInteger,
  // ⚠️ 名字约定（T-20261105-002）：本文件里的 `formatMoney` **默认是窄格版**
  // （≥1 万 / ≥1 亿走「万 / 亿」缩写），见下面 `const formatMoney = formatMoneyCompact`。
  // 需要精确到分的场合（下单确认、悬停原值）显式用 `formatMoneyExact`。
  formatMoney as formatMoneyExact,
  formatMoneyCompact,
  formatMoneyCompactSigned as formatSignedMoneyCompact,
  formatMoneySigned as formatSignedMoneyExact,
  formatPercentFixed as formatPercent2,
  formatPercentSigned as formatPercent,
  formatPrice,
  formatShares,
  formatSharesCompact,
  formatSignedPlain as formatSigned,
} from "shared/format";

/**
 * 面板内的默认金额格式：**窄格版**。
 *
 * 为什么默认换成它（实测 1920 档）：`$123,456,789,012.34` 在 24px 字号的 metricCell
 * 里宽约 380px，而格子只有约 156px —— 结果不是"换行"，是直接画到右边一格里
 * （几何审计报 spillText，玩家看到两个数字叠在一起）。换「万 / 亿」后是 `$1,234.57 亿`，
 * 数值一个字都没少，只是换了计量单位（A 股看盘本来就是这么读的）。
 * 需要精确值时由调用方补 `title`，不用改布局、不用缩字号、更不许改小 mock。
 */
const formatMoney = formatMoneyCompact;
/** 带符号的窄格金额：`+$1,234.56` / `-$12.34 亿`（未结算 / 已实现盈亏用）。 */
const formatSignedMoney = formatSignedMoneyCompact;

/**
 * 底部标签栏。行情区常驻在信息流上方，这里只切换「个人/交易所」维度的内容。
 */
type MarketTab = "positions" | "orders" | "fills" | "account" | "exchange" | "bond" | "ipo" | "fund" | "backstop" | "toolbox" | "director" | "earnings" | "leaderboard" | "events" | "factors";


/** 市民手续费范围（单位 %）。与 C# 的 `ExchangeStore.Min/MaxCitizenFeePercent` 同一个区间。 */
const FEE_MIN = 0;
const FEE_MAX = 2;

/**
 * 货币符号（**单一来源**）。
 *
 * 界面里所有金额都必须经由 formatMoney / formatSignedMoney 输出，而这两处只引用本常量，
 * 因此以后换币种只改这一行。
 * 输出格式：前缀、符号与数字之间**不留空格** —— $1,234.56 / -$1,234.56 / +$1,234.56。
 * 禁止在任何地方再写死货币字面量（例如旧版的 "Cr"）；C# 侧对应
 * ExchangeStore.CurrencySymbol（状态栏 / 日志里的金额文案），两边保持一致。
 *
 * 定义已收敛到 `shared/format`（四个模组 UI 共用一份）。
 */

/**
 * 杠杆范围与步进：与改造前的「- / +」按钮语义**完全一致**（1x ~ 20x，整数步进）。
 * 20 既是 C# 侧 Setting.MaxLeverage 的默认值，也是 ExchangeStore.s_LeverageCap
 * 的默认杠杆上限（TradingEngine 会拒绝超出 maxLeverage 的委托）。
 * 快照里没有输出该上限，因此沿用界面既有逻辑的硬上限，不新增快照字段。
 */
const LEVERAGE_MIN = 1;
const LEVERAGE_MAX = 20;
const LEVERAGE_STEP = 1;

/** 下单反馈：idle 中性 / info 提交中 / ok 成功 / bad 失败。 */
type StatusTone = "idle" | "info" | "ok" | "bad";

/** 反馈文字与圆点颜色（内联样式，避免依赖 cohtml 不支持的 :disabled 等伪类）。 */
const FEEDBACK_COLORS: Record<StatusTone, string> = {
  idle: "#a09b91",
  info: "#b9b3a5",
  ok: "#3f9e6a",
  bad: "#e5726f",
};

/**
 * 按 C# 回传的 statusMessage 判断最近一次动作是成功还是失败。
 * 成功形如 "DCF long position opened" / "position closed"，
 * 失败形如 "order rejected: ..." / "insufficient margin"。
 */
const statusMessageTone = (message: string): StatusTone => {
  const text = (message || "").toLowerCase();
  if (!text) {
    return "idle";
  }
  if (
    text.indexOf("reject") >= 0 ||
    text.indexOf("fail") >= 0 ||
    text.indexOf("error") >= 0 ||
    text.indexOf("insufficient") >= 0 ||
    text.indexOf("denied") >= 0 ||
    text.indexOf("not enough") >= 0 ||
    text.indexOf("cannot") >= 0 ||
    text.indexOf("invalid") >= 0 ||
    message.indexOf("失败") >= 0 ||
    message.indexOf("驳回") >= 0 ||
    message.indexOf("拒绝") >= 0 ||
    message.indexOf("不足") >= 0 ||
    message.indexOf("无法") >= 0 ||
    message.indexOf("不可") >= 0 ||
    message.indexOf("超出") >= 0
  ) {
    return "bad";
  }
  if (
    text.indexOf("open") >= 0 ||
    text.indexOf("clos") >= 0 ||
    text.indexOf("filled") >= 0 ||
    text.indexOf("success") >= 0 ||
    // 撤单成功（封单 / 集合竞价挂单）：C# 回传 "Sealed order cancelled: ..." /
    // "Auction order cancelled: ..."。放在 bad 判定**之后**，因此
    // "Cancel rejected: cannot cancel ..." 仍会先命中 bad（红色）。
    text.indexOf("cancel") >= 0 ||
    text.indexOf("settled") >= 0 ||
    text.indexOf("frozen") >= 0 ||
    text.indexOf("queued") >= 0 ||
    text.indexOf("placed") >= 0 ||
    text.indexOf("saved") >= 0 ||
    text.indexOf("updated") >= 0 ||
    text.indexOf("resumed") >= 0 ||
    message.indexOf("成功") >= 0 ||
    message.indexOf("已") >= 0 ||
    message.indexOf("成交") >= 0
  ) {
    return "ok";
  }
  return "idle";
};

/**
 * C# 的 statusMessage 是英文契约字符串，界面直接展示前先做**显示层**翻译。
 * 只改展示，不参与 statusMessageTone 判定，也不回写快照。
 */
const displayStatusMessage = (message: string): string => {
  if (!message) {
    return message;
  }
  return message
    .replace(/^order rejected:\s*/i, "订单被拒：")
    .replace(/^cancel rejected:\s*/i, "撤单被拒：")
    .replace(/^sealed order cancelled:\s*/i, "封单已撤：")
    .replace(/^auction order cancelled:\s*/i, "集合竞价单已撤：")
    .replace(/^insufficient margin$/i, "可用保证金不足")
    .replace(/^position closed$/i, "仓位已平")
    .replace(/^dcf long position opened$/i, "开多成功")
    .replace(/^dcf short position opened$/i, "开空成功")
    .replace(/^market initiali[sz]ed$/i, "市场已初始化");
};

type MarketTabGroupId = "trade" | "assets" | "strategy" | "insights";

const TAB_GROUPS: {
  id: MarketTabGroupId;
  label: string;
  tabs: MarketTab[];
}[] = [
  { id: "trade", label: "交易", tabs: ["positions", "orders", "fills"] },
  { id: "assets", label: "资产", tabs: ["account", "exchange", "bond", "ipo", "fund", "backstop"] },
  { id: "strategy", label: "策略", tabs: ["toolbox", "director", "leaderboard"] },
  { id: "insights", label: "资讯", tabs: ["events", "earnings", "factors"] },
];

/**
 * 周期标签。
 *
 * 说明（v0.5.3 修复）：C# 现在提供两份**带时间戳**的序列 ——
 * 日内（每根 = 1 个行情 tick = 5 游戏分钟，时刻见 `candleTimes`）与
 * 日线（每根 = 1 游戏日，时刻见 `dailyCandleTimes`）。
 * 这里的周期切换是**真实重采样**：把同一时间桶内的原始点按 OHLCV 规则合并成一根，
 * 因此「分时 / 5分 / 15分 / 日K / 周K」看到的是不同粒度的数据，
 * 而不是过去那种"只改显示窗口根数、内容照旧"的假切换。
 */
type BarPeriod = "tick" | "m5" | "m15" | "m30" | "m60" | "d1" | "w1";

/** 一根 K 线覆盖的游戏分钟数；0 = 直接用领域层最细粒度的原始点（分时）。 */
const PERIODS: { id: BarPeriod; label: string; minutes: number; window: number }[] = [
  { id: "tick", label: "分时", minutes: 0, window: 120 },
  { id: "m5", label: "5分", minutes: 5, window: 120 },
  { id: "m15", label: "15分", minutes: 15, window: 96 },
  { id: "m30", label: "30分", minutes: 30, window: 72 },
  { id: "m60", label: "60分", minutes: 60, window: 48 },
  { id: "d1", label: "日K", minutes: 1440, window: 40 },
  { id: "w1", label: "周K", minutes: 10080, window: 26 },
];

/** 一个游戏日的分钟数（与领域层 kMinutesPerDay 一致）。 */
const MINUTES_PER_DAY = 1440;

/** 渲染期日志只打一次，避免每帧刷屏。 */
const hasLoggedRender = { current: false };
const hasLoggedHostRender = { current: false };

export const ExchangeFailure = ({ message, retry }: { message: string; retry: () => void }) => (
  <div className={styles.errorRecoveryOverlay} role="alert">
    <div className={styles.errorRecoveryCard}>
      <div className={styles.closeCardHead}>交易所界面暂时无法显示</div>
      <div className={styles.closeCardNote}>
        你的城市与交易数据未被清除。可以先重试加载；若反复出现，请关闭面板后查看 UI.log。
      </div>
      <div className={styles.closeCardWarn}>{message || "未知渲染错误"}</div>
      <details className={styles.errorRecoveryDetails}>
        <summary>诊断信息</summary>
        <div>日志标签：FinanceExchange · panel</div>
        <div>请保留 UI.log 中最近的 render error、error stack 与 component stack。</div>
      </details>
      <div className={styles.closeCardActions}>
        <button className={styles.pauseButton} onClick={() => exchangePanel.close()}>关闭面板</button>
        <button className={styles.pauseButton} onClick={retry}>重试加载</button>
      </div>
    </div>
  </div>
);

const ExchangeErrorBoundary = ({ children }: { children?: React.ReactNode }) => (
  <ErrorBoundary
    tag="FinanceExchange"
    label="panel"
    fallback={(message, retry) => <ExchangeFailure message={message} retry={retry} />}
  >
    {children}
  </ErrorBoundary>
);

interface GuideStep {
  title: string;
  body: string;
  cue: string;
}

const ONBOARDING_STEPS: GuideStep[] = [
  {
    title: "先选一只股票",
    body: "在左侧搜索公司名称或代码，点击标的查看价格、走势和盘口。第一次交易建议选择已解锁、流动性较好的主板股票。",
    cue: "左栏：搜索 → 选择标的",
  },
  {
    title: "看懂买入与卖出",
    body: "「买入·开多」是看好上涨；「卖出·开空」是看跌。它们开的都是新仓，已有持仓的平仓按钮在右侧「持仓」页。",
    cue: "底部：红买绿卖 · 开多/开空",
  },
  {
    title: "先看风险，再确认下单",
    body: "设置数量与杠杆后，核对预计保证金、下单后可用、冲击和成交价。新手建议从 1x 杠杆与较小数量开始。",
    cue: "底部预览：保证金 · 冲击 · 成交价",
  },
  {
    title: "下单后去哪里看结果",
    body: "等待委托回执后，在「持仓」查看盈亏，在「挂单」管理未成交委托，在「成交」核对记录。可随时点顶栏「引导」重播。",
    cue: "交易组：持仓 · 挂单 · 成交",
  },
];

/** 基金专属引导：首次进入「资管」页时自动出现，设置里可重置。 */
const FUND_ONBOARDING_STEPS: GuideStep[] = [
  {
    title: "资管是什么",
    body: "成立基金后，你用账户现金出资，基金按宽基 / 红利 / 成长 / 事件策略每日结算净值；它只持现金，不占用你的股票持仓。",
    cue: "资产组第 6 个页签：资管",
  },
  {
    title: "成立第一只基金",
    body: "交易所等级达到 Lv.3 后可成立，最多同时 3 只；种子资金 100 万–10 亿，年化管理费 0.5%–2%。",
    cue: "资管页顶部：名称 · 策略 · 种子 · 费率",
  },
  {
    title: "申购与赎回",
    body: "申购从账户现金扣款、按当前净值折份额；赎回按净值兑付回账户。单次金额不低于 1 万。",
    cue: "基金卡片：金额 → 申购 / 赎回",
  },
  {
    title: "看净值、费用与近 3 日简报",
    body: "卡片显示净值曲线、最大回撤、当日 / 累计盈亏与近 3 日简报；外部资金按近期收益进出，业绩报酬只对超过外部高水位的部分收。",
    cue: "卡片：净值曲线 · 最大回撤 · 近 3 日",
  },
];

const OnboardingGuide = ({
  step,
  onStep,
  onDismiss,
  steps = ONBOARDING_STEPS,
  eyebrow = "新手引导",
  finishLabel = "开始交易",
  ariaLabel = "新手引导",
}: {
  step: number;
  onStep: (step: number) => void;
  onDismiss: () => void;
  steps?: GuideStep[];
  eyebrow?: string;
  finishLabel?: string;
  ariaLabel?: string;
}) => {
  const item = steps[step];
  return (
    <div className={styles.guideOverlay} role="dialog" aria-modal="true" aria-label={ariaLabel}>
      <div className={styles.guideCard}>
        <div className={styles.guideHead}>
          <div>
            <div className={styles.guideEyebrow}>{eyebrow} · {step + 1}/{steps.length}</div>
            <div className={styles.closeCardHead}>{item.title}</div>
          </div>
          <button className={styles.closeButton} onClick={onDismiss} aria-label={"关闭" + eyebrow}>关闭</button>
        </div>
        <div className={styles.guideProgress}>
          {steps.map((entry, index) => (
            <span key={entry.title} className={index <= step ? styles.guideProgressActive : ""} />
          ))}
        </div>
        <div className={styles.guideBody}>{item.body}</div>
        <div className={styles.guideCue}>{item.cue}</div>
        <div className={styles.guideActions}>
          <button className={styles.pauseButton} onClick={onDismiss}>跳过</button>
          <button
            className={styles.pauseButton}
            disabled={step === 0}
            onClick={() => onStep(Math.max(0, step - 1))}
          >
            上一步
          </button>
          <button
            className={styles.pauseButton}
            onClick={() => step === steps.length - 1 ? onDismiss() : onStep(step + 1)}
          >
            {step === steps.length - 1 ? finishLabel : "下一步"}
          </button>
        </div>
      </div>
    </div>
  );
};

interface FeatureGuideContent {
  title: string;
  summary: string;
  unlock: string;
}

const featureGuideFor = (
  tab: MarketTab,
  snapshot: ExchangeSnapshot,
  selectedAsset: AssetQuote,
): FeatureGuideContent | null => {
  const dailyCount = Array.isArray(selectedAsset.dailyCandles) ? selectedAsset.dailyCandles.length : 0;
  if (tab === "bond") {
    return {
      title: "债券与可转债",
      summary: "城投债赚取固定票息，可转债兼具债底与转股价值，适合在稳健收息和股价上涨之间做取舍。",
      unlock: `可转债需要有效日 K 与现金；当前 ${selectedAsset.symbol} 有 ${dailyCount} 根日 K。`,
    };
  }
  if (tab === "ipo") {
    const issues = snapshot.ext?.ipo;
    const hasIssue = Array.isArray(issues) && issues.length > 0;
    return {
      title: "打新",
      summary: "打新赚的是一二级市场价差，申购后资金冻结到交割日，未中签部分会退回。",
      unlock: hasIssue ? "当前有在途招股或申购记录，可按每只新股剩余时间与中签率决策。" : "暂无在招新股；企业达到上市规模并开放 IPO 后会陆续出现。",
    };
  }
  if (tab === "fund") {
    const funds = snapshot.ext?.funds;
    const hasFund =
      Array.isArray(funds) && funds.some((row) => numberOf(row.fundClosed, 0) === 0);
    return {
      title: "基金经理",
      summary: "成立只持现金的模拟基金，按宽基 / 红利 / 成长 / 事件策略每日结算净值；外部资金来自市民资金池。",
      unlock: hasFund
        ? "可申购、赎回、开关外部申购或清盘；净值与费用全部由引擎结算。"
        : "需交易所等级达到解锁线；成立时从账户现金出资 100 万–10 亿。",
    };
  }
  if (tab === "backstop") {
    const enabled = numberOf(snapshot.ext?.backstopEnabled, 0) !== 0;
    return {
      title: "城市托底基金",
      summary: "以城市专项额度在二级市场真实买入股票托底：持仓占用总股本可买池，参与派息与并购换股；卖出回款回到可用资金。",
      unlock: enabled
        ? "自动托底已启用：每日日结按回撤阈值买入、按止盈线分批卖出；可在本页随时调整计划。"
        : "额度已就位（默认 10000 亿）。设定触发跌幅与预算后保存并启用，下一游戏日收盘开始自动执行。",
    };
  }
  if (tab === "toolbox") {
    return {
      title: "进阶仓位工具",
      summary: "分批出货降低大额卖出冲击，接大宗获取折价，指数定投则自动分散买入成本。",
      unlock: "分批需要持仓，接大宗需要可用现金，定投需要现金；锁定股数与跳过原因会显示在对应卡片。",
    };
  }
  if (tab === "director") {
    return {
      title: "董事席位",
      summary: "单一持仓达到自由流通股本门槛后可占席，并对公司资本动作使用有限次数的否决权。",
      unlock: `当前门槛 ${numberOf(snapshot.blockHolderThresholdPercent, 5).toFixed(1)}%；还需满足持仓比例、席位空缺与冷却条件。`,
    };
  }
  if (tab === "earnings") {
    return {
      title: "季度财报",
      summary: "财报会披露实际 EPS 并影响估值锚，重点看是否超预期以及重定标幅度，而不是只看股价涨跌。",
      unlock: "财报按游戏日自动披露，无需手动解锁；在途预告与历史记录均在本页。",
    };
  }
  return null;
};

const AdvancedFeatureGuide = ({ content }: { content: FeatureGuideContent }) => (
  <details className={styles.featureGuide}>
    <summary>玩法说明与解锁条件 · {content.title}</summary>
    <div className={styles.featureGuideBody}>
      <div>{content.summary}</div>
      <div className={styles.featureGuideUnlock}>解锁 / 当前状态：{content.unlock}</div>
    </div>
  </details>
);

/** 入口按钮（右上角信息条 / 官方模组菜单）的关键可见性样式。 */
const inlineEntryStyle: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  minWidth: "210px",
  minHeight: "52px",
  pointerEvents: "auto",
};

/** 订阅面板开关状态。 */
const useExchangePanelOpen = () => {
  const [open, setOpen] = useState(exchangePanel.isOpen());
  useEffect(() => exchangePanel.subscribe(setOpen), []);
  return open;
};

/**
 * 界面缩放百分比 → 缩放系数（0.85 ~ 1.5）。
 *
 * 为什么用 `transform: scale()` 而不是改字号：面板里字号/间距/列宽共 300+ 处固定 px，
 * 逐个放大既做不完也会把布局撑坏；整块等比缩放能让**字号与排布一起**变大，
 * 视觉上等价于系统 DPI 缩放，而且这套机制「小窗口模式」已经在游戏内上线验证过。
 * cohtml 没有可用的 view/scale API（cs2/modding 与 cohtml Engine 都没有），
 * 项目里也从未用过 rem / var() / calc()，所以这里只依赖已证明可用的 transform。
 */
const UI_SCALE_MIN = 0.85;
const UI_SCALE_MAX = 1.5;

const uiScaleOf = (percent: number | undefined) => {
  const safe = typeof percent === "number" && Number.isFinite(percent) ? percent : 100;
  return Math.max(UI_SCALE_MIN, Math.min(UI_SCALE_MAX, safe / 100));
};

/**
 * 缩放时给面板锚点用的样式：把锚点缩成 `100/k` 个视口单位，再整体放大 k 倍
 * ⇒ 缩放后的内容**正好铺满屏幕**（不多不少），不会被裁切。
 * 只在 k≠1 时使用；`vw/vh` 是项目里已验证的单位（不依赖 calc/var）。
 */
const scaledAnchorStyle = (scale: number): React.CSSProperties => ({
  width: `${(100 / scale).toFixed(4)}vw`,
  height: `${(100 / scale).toFixed(4)}vh`,
  transform: `scale(${scale})`,
  transformOrigin: "top left",
});

/**
 * 入口按钮：挂到 GameTopRight 与 UniversalModMenu。
 *
 * ⚠️ 这里**只放一个**按钮。`GameTopRight` 是右上信息条，很窄且会裁切
 * （见 docs PLAYBOOK「只放入口按钮」）；曾把「银行」入口作为第 2 个按钮塞在这里，
 * 表现为“面板能打开、但找不到市银行入口”。市银行入口已前移到交易面板顶栏
 * （`topBarRight` 内，恒渲染），宽容器里不会被裁；本入口与 Ctrl+B 热键保持不动。
 */
export const ExchangeMenuEntry = () => {
  const snapshot = useValue(snapshotBinding);

  // 渲染期日志：用于在 UI.log 中确认组件确实被游戏渲染，而不仅仅是模块被注册。
  if (!hasLoggedRender.current) {
    hasLoggedRender.current = true;
    console.log("[FinanceExchange] entry button rendered");
  }

  return (
    <ExchangeErrorBoundary>
      <>
      <button
        className={styles.menuEntry}
        style={inlineEntryStyle}
        onClick={() => exchangePanel.open()}
        aria-label="Open finance exchange"
      >
        <span className={styles.launcherMark}>FX</span>
        <span className={styles.launcherText}>天际线金融交易所</span>
        <span
          className={`${styles.liveDot} ${snapshot.marketOpen ? styles.live : styles.offline}`}
        />
      </button>
      </>
    </ExchangeErrorBoundary>
  );
};

/**
 * 面板宿主：挂到全屏根节点 Game。
 * 与入口按钮分开挂载，避免面板被顶部信息条的窄容器裁切而“点了看不到”。
 */
/** 把面板可见性同步给 C#（挂载/卸载、开关切换都会走到）。 */
const PanelVisibilityReporter = ({ visible }: { visible: boolean }) => {
  React.useEffect(() => {
    setPanelVisible(visible);
  }, [visible]);

  React.useEffect(() => {
    // 卸载时显式置为不可见，避免面板关掉后 C# 还在重建快照。
    return () => {
      setPanelVisible(false);
    };
  }, []);

  return null;
};

export const ExchangePanelHost = () => {
  const isOpen = useExchangePanelOpen();

  // 面板宿主挂在全屏根节点 Game 上，必须确认该挂载点确实会渲染，
  // 否则面板永远不会显示。这行日志用于在 UI.log 中验证。
  if (!hasLoggedHostRender.current) {
    hasLoggedHostRender.current = true;
    console.log("[FinanceExchange] panel host rendered (mount point Game works)");
  }

  // 根组件必须**常驻**：银行窗口也渲染在这里；提前 return null 会让银行永远不显示。
  useBankHotkey();

  const panel = (
    <ExchangeErrorBoundary>
      <>{isOpen ? <ExchangePanel onClose={() => exchangePanel.close()} /> : null}</>
      {/* 面板可见性上报：C# 侧据此决定要不要重建快照（不可见时跳过，省下每次 ~69 KB 的分配与编组）。 */}
      <PanelVisibilityReporter visible={isOpen} />
      <BankWindowHost />
    </ExchangeErrorBoundary>
  );

  // 用 Portal 挂到 document.body。
  // 所有 append 目标（Game / GameTopRight 等）实际都是游戏主界面布局里的一个个槽位，
  // 面板若作为这些槽位的子节点渲染，会被外层布局约束并裁切 ——
  // 表现为“交易界面显示不全、找不到下单按钮”。
  // 通过 Portal 直接挂到文档根节点可以彻底跳出所有容器层级。
  const body = typeof document !== "undefined" ? document.body : null;
  if (!body) {
    return panel;
  }

  try {
    return createPortal(panel, body);
  } catch (error) {
    // Portal 失败时退回到原地渲染，至少保证面板还能显示出来。
    console.log("[FinanceExchange] portal to document.body failed, fallback inline: " + error);
    return panel;
  }
};

interface ExchangePanelProps {
  onClose: () => void;
}

/**
 * 主面板：仿东方财富手机版的纵向信息流。
 *
 * 层级（从上到下）：
 *   顶部标题栏 → 标的选择（股票/期货 + 横向滚动列表）→ 大字价格区 → 五档盘口（买一/卖一）
 *   → 周期标签 → 蜡烛图 + 量柱 → 关键数据网格 → 标的解锁提示 → 底部标签栏与内容区
 *   → 固定底部下单区。
 * 面板内只有一个纵向滚动容器（.flow），底部下单区 flex:none 常驻可见。
 */
const ExchangePanel = ({ onClose }: ExchangePanelProps) => {
  const snapshot = useValue(snapshotBinding);
  const onboardingCompleted = useValue(onboardingCompletedBinding) === true;
  const fundOnboardingCompleted = useValue(fundOnboardingCompletedBinding) === true;
  const [guideOpen, setGuideOpen] = useState(!onboardingCompleted);
  const [guideStep, setGuideStep] = useState(0);
  const [fundGuideOpen, setFundGuideOpen] = useState(false);
  const [fundGuideStep, setFundGuideStep] = useState(0);

  // 引导显隐以持久化设置为准：面板挂载时绑定可能还是默认 false（C# 的初始值稍后才到），
  // 只靠 useState 初值会让「已完成引导」的玩家每次打开面板都再次看到引导。
  useEffect(() => {
    if (onboardingCompleted) {
      setGuideOpen(false);
    }
  }, [onboardingCompleted]);
  const [orderPending, setOrderPending] = useState(false);
  const [orderFeedback, setOrderFeedback] = useState<{ text: string; tone: StatusTone } | null>(null);
  const orderPendingRef = useRef(false);
  // A009 审查（F3）：挂平仓竞价单的双击闸门（时间戳静默窗，见 submitCloseAuction）。
  const closeAuctionGuardRef = useRef(0);
  const orderStatusBaselineRef = useRef(snapshot.statusMessage);

  useEffect(() => {
    if (!orderPending || snapshot.statusMessage === orderStatusBaselineRef.current) {
      return;
    }

    orderPendingRef.current = false;
    setOrderPending(false);
    setOrderFeedback({
      text: displayStatusMessage(snapshot.statusMessage),
      tone: statusMessageTone(snapshot.statusMessage),
    });
  }, [snapshot.statusMessage, orderPending]);

  useEffect(() => {
    if (!orderPending) {
      return;
    }

    const timer = setTimeout(() => {
      if (!orderPendingRef.current) {
        return;
      }
      orderPendingRef.current = false;
      setOrderPending(false);
      setOrderFeedback({ text: "未收到交易所回执，请检查持仓或挂单记录", tone: "bad" });
    }, 5000);
    return () => clearTimeout(timer);
  }, [orderPending]);

  const clearOrderFeedback = () => setOrderFeedback(null);
  const dismissOnboarding = () => {
    setOnboardingCompleted(true);
    setGuideOpen(false);
  };
  const replayOnboarding = () => {
    setGuideStep(0);
    setOnboardingCompleted(false);
    setGuideOpen(true);
  };
  const dismissFundGuide = () => {
    setFundOnboardingCompleted(true);
    setFundGuideOpen(false);
  };
  const replayFundGuide = () => {
    setFundGuideStep(0);
    setFundOnboardingCompleted(false);
    setFundGuideOpen(true);
  };

  const beginOrderSubmission = () => {
    orderStatusBaselineRef.current = snapshot.statusMessage;
    orderPendingRef.current = true;
    setOrderFeedback(null);
    setOrderPending(true);
  };
  /**
   * 两融（方案 A）的**数据位置修正**（T-20261105-033）。
   *
   * 401 核心键冻结 ⇒ 两融全部住进契约 B 的 ext 区：账户级 5 个标量在 `ext.*`，
   * 逐仓负债/担保比例在 `ext.positionFinance[]`（`ExchangeSnapshotWriter.cs:408-419`）。
   * 而界面此前读的是核心 `account.financeDebt` 与 `positions[].collateralRatioPercent` ——
   * writer 从来没写过这两个键，所以两融默认开启后「融资」行与「担保比例」列**永远是空的**，
   * 且不报任何错（`?.` 兜底把 undefined 吞掉了）。这就是本块存在的原因。
   *
   * 合并规则：按 `positionId` 命中就覆盖，没命中就保持原值（= 全款仓，无负债）。
   */
  const extFinance = snapshot.ext;
  const positionsWithFinance = useMemo(() => {
    const list = Array.isArray(snapshot.positions) ? snapshot.positions : [];
    const rows =
      extFinance && Array.isArray(extFinance.positionFinance) ? extFinance.positionFinance : [];
    if (rows.length === 0) {
      return list;
    }

    const byPosition: Record<string, PositionFinanceRowView> = {};
    for (let i = 0; i < rows.length; i++) {
      const row = rows[i];
      if (row && typeof row.positionId === "string" && row.positionId.length > 0) {
        byPosition[row.positionId] = row;
      }
    }

    return list.map((position) => {
      const finance = byPosition[position.id];
      if (!finance) {
        return position;
      }

      const merged: PositionView = { ...position };
      if (typeof finance.positionBorrowed === "number") {
        merged.borrowed = finance.positionBorrowed;
      }
      if (typeof finance.positionAccruedInterest === "number") {
        merged.accruedInterest = finance.positionAccruedInterest;
      }
      if (typeof finance.positionCollateralRatio === "number") {
        merged.collateralRatioPercent = finance.positionCollateralRatio;
      }
      if (finance.positionOverCap === true) {
        merged.overCap = true;
      }
      return merged;
    });
  }, [snapshot.positions, extFinance]);

  /** 账户级两融：优先 ext，旧快照回退核心键（两个都没有 ⇒ undefined，界面自己兜 8% / 0）。 */
  const accountWithFinance = useMemo(() => {
    const base: any = snapshot.account ? snapshot.account : {};
    const ext: any = extFinance ? extFinance : {};
    const pick = (extValue: number | undefined, coreValue: number | undefined) =>
      typeof extValue === "number" ? extValue : coreValue;
    return {
      ...base,
      stockLeverageCap: pick(ext.stockLeverageCap, base.stockLeverageCap),
      financeRatePercent: pick(ext.financeRatePercent, base.financeRatePercent),
      financeDebt: pick(ext.financeDebt, base.financeDebt),
      financeInterestPaid: pick(ext.financeInterestPaid, base.financeInterestPaid),
      financeInterestToday: pick(ext.financeInterestToday, base.financeInterestToday),
    };
  }, [snapshot.account, extFinance]);

  /**
   * 打新盈亏要用的「现价」查询：只读 assets 快照，不做任何推导。
   *
   * 为什么放在这里有讲究：`IpoPanel` 是 `React.memo` 的，如果每次渲染都传一个新建的
   * 匿名函数，memo 会失效、每次快照推送都整页重挂（8 只新股 + 申购表的 DOM 全重建）。
   * 用 `useCallback` 固定引用，只有 assets 变了才换新函数。
   */
  const ipoPriceOf = useCallback(
    (assetId: string) => {
      const list = snapshot.assets;
      if (!Array.isArray(list) || assetId.length === 0) {
        return 0;
      }

      for (let i = 0; i < list.length; i++) {
        const item = list[i];
        if (item && item.id === assetId) {
          return typeof item.price === "number" ? item.price : 0;
        }
      }

      return 0;
    },
    [snapshot.assets],
  );

  /**
   * 大盘基准收益率（资金页「战绩」行的对比项）：指数现值相对**基期值**的涨幅。
   *
   * 用基期值（`baseValue`）而不是昨收：玩家关心的是"我入市以来跑赢没有"，
   * 不是"今天谁涨得多"。基期值异常（0 / 缺失）⇒ undefined ⇒ 界面只显示我的收益。
   */
  const benchmarkReturn = useMemo(() => {
    const index = snapshot.marketIndex;
    if (!index || typeof index.value !== "number" || !(index.baseValue > 0)) {
      return undefined;
    }

    return (index.value - index.baseValue) / index.baseValue;
  }, [snapshot.marketIndex]);

  /**
   * 5% 大股东锁定的聚合视图（T-20261106-006）：把 9 个 `blockHolder*` 顶层键组装成一个对象。
   *
   * 用阈值键判存在（`typeof === "number"`）：旧快照没有这 9 个键 ⇒ undefined ⇒ 整张卡不渲染，
   * 而不是显示一张「锁定 0 仓」的假卡。
   */
  const blockHolderView = React.useMemo<BlockHolderView | undefined>(() => {
    if (typeof snapshot.blockHolderThresholdPercent !== "number") {
      return undefined;
    }

    return {
      thresholdPercent: snapshot.blockHolderThresholdPercent,
      lockDays: numberOf(snapshot.blockHolderLockDays, 10),
      lockedAssetCount: numberOf(snapshot.blockHolderLockedAssetCount, 0),
      retailLockedCount: numberOf(snapshot.blockHolderRetailLockedCount, 0),
      affluentLockedCount: numberOf(snapshot.blockHolderAffluentLockedCount, 0),
      institutionLockedCount: numberOf(snapshot.blockHolderInstitutionLockedCount, 0),
      retailMinRemainingDays: numberOf(snapshot.blockHolderRetailMinRemainingDays, -1),
      affluentMinRemainingDays: numberOf(snapshot.blockHolderAffluentMinRemainingDays, -1),
      institutionMinRemainingDays: numberOf(snapshot.blockHolderInstitutionMinRemainingDays, -1),
    };
  }, [
    snapshot.blockHolderThresholdPercent,
    snapshot.blockHolderLockDays,
    snapshot.blockHolderLockedAssetCount,
    snapshot.blockHolderRetailLockedCount,
    snapshot.blockHolderAffluentLockedCount,
    snapshot.blockHolderInstitutionLockedCount,
    snapshot.blockHolderRetailMinRemainingDays,
    snapshot.blockHolderAffluentMinRemainingDays,
    snapshot.blockHolderInstitutionMinRemainingDays,
  ]);
  const localization = useLocalization();
  /**
   * 面板显示模式（小窗口）：独立绑定直读设置，**不进快照**。
   * 严格判 `=== true`：桩/旧版绑定返回非布尔值时按全屏处理（安全方向）。
   */
  const smallWindow = useValue(smallWindowModeBinding) === true;
  /**
   * 界面缩放（4K 屏幕字号太小）：设置页给百分比，这里换算成整块面板的等比缩放。
   * **小窗口优先**：小窗口自己已经缩到 0.625，两套叠加会得到无法预期的尺寸，故互斥。
   */
  const uiScalePercent = useValue(uiScalePercentBinding);
  const uiScale = uiScaleOf(uiScalePercent);
  const scaled = !smallWindow && Math.abs(uiScale - 1) > 0.001;
  // 交易中心（只读别人的快照 group）
  const buildingCenter = useValue(buildingCenterBinding);
  /**
   * 窗口尺寸档位：resize 事件加 500ms 轮询兜底，暂停行情时也能随窗口变化更新。
   * standard / wide 档返回空属性，保持原有三栏排版。
   */
  const fxEnv = useFxEnv();
  const fxAttrs = fxRootAttrs(fxEnv);

  // 面板每次打开记录一次（挂载时触发），避免随行情刷新重复刷屏。
  useEffect(() => {
    console.log("[FinanceExchange] order panel opened");
    // 窗口尺寸能力确认：cohtml 里 innerWidth/innerHeight 可读 ⇒ 分档可用。
    // 同一行日志也报告当前档位，游戏 UI.log 里可直接核对自适应是否按预期生效。
    const fx = readFxEnv();
    console.log(
      "[FinanceExchange] viewport " +
        window.innerWidth +
        "x" +
        window.innerHeight +
        " dpr=" +
        window.devicePixelRatio +
        " fx=" +
        fx.size +
        "/" +
        fx.density,
    );

    // 几何诊断：延迟 800ms 等布局稳定，用来定位「面板整体右移、右侧被切」的问题。
    // cohtml 下 position:fixed 疑似退化为相对 body 定位，因此必须拿到
    // panel/overlay 的实际矩形与 body 的滚动宽度做对比。
    const timer = setTimeout(() => {
      const readRect = (element: any) => {
        if (!element || typeof element.getBoundingClientRect !== "function") {
          return null;
        }
        return element.getBoundingClientRect();
      };
      const pr = readRect(panelRef.current);
      const or = readRect(overlayRef.current);
      if (!pr || !or) {
        console.log("[FinanceExchange] panelRect unavailable");
        return;
      }
      console.log(
        "[FinanceExchange] panelRect left=" +
          Math.round(pr.left) +
          " top=" +
          Math.round(pr.top) +
          " w=" +
          Math.round(pr.width) +
          " h=" +
          Math.round(pr.height) +
          " | overlayL=" +
          Math.round(or.left) +
          " overlayW=" +
          Math.round(or.width) +
          " | bodyScrollW=" +
          document.body.scrollWidth +
          " bodyClientW=" +
          document.body.clientWidth +
          " docClientW=" +
          document.documentElement.clientWidth +
          " innerW=" +
          window.innerWidth,
      );

      // 左栏几何：listScrollH = 列表内容总高，viewH = 列表可视窗口高（上限 722px）。
      // viewH < listScrollH 说明标的已超出上限、需要拖动滚动条查看（判据 listScrollH <= viewH + 2 即全部可见）。
      const lc = readRect(leftColRef.current);
      const list = readRect(assetListRef.current) ? assetListRef.current : leftColRef.current;
      const viewport: any = assetViewportRef.current;
      if (lc && list) {
        console.log(
          "[FinanceExchange] leftCol left=" +
            Math.round(lc.left) +
            " w=" +
            Math.round(lc.width) +
            " h=" +
            Math.round(lc.height) +
            " | listScrollH=" +
            (list.scrollHeight || 0) +
            " viewH=" +
            (viewport ? viewport.clientHeight || 0 : 0) +
            " | items=" +
            snapshot.assets.filter((asset) => asset.kind === kind).length,
        );
      }
    }, 800);

    return () => clearTimeout(timer);
  }, []);

  const [kind, setKind] = useState<AssetKind>("stock");
  const [assetQuery, setAssetQuery] = useState("");
  const [selectedId, setSelectedId] = useState("");
  const [side, setSide] = useState<TradeSide>("long");
  const [quantity, setQuantity] = useState(10);
  const [leverage, setLeverage] = useState(2);
  const [tab, setTab] = useState<MarketTab>("positions");
  const [period, setPeriod] = useState<BarPeriod>("tick");
  /**
   * 「持仓聚焦」的标的 id：非空时右侧「持仓」页只显示该标的的持仓汇总。
   * 数据全部来自快照已有的 positions（含 assetId），没有新增任何快照字段。
   */
  const [focusAssetId, setFocusAssetId] = useState("");

  // 首次进入「资管」页自动弹出基金引导；跳过 / 完成后写设置，不再自动出现。
  // 与主引导同口径：已完成时跟随设置立即收起，避免绑定初始值晚到导致常驻。
  useEffect(() => {
    if (tab !== "fund") {
      return;
    }
    if (fundOnboardingCompleted) {
      setFundGuideOpen(false);
      return;
    }
    setFundGuideStep(0);
    setFundGuideOpen(true);
  }, [tab, fundOnboardingCompleted]);
  /**
   * 平仓**两步确认**（玩家要求：不再一点平仓就清仓）。
   *
   * `closeTargetId` 非空 ⇒ 渲染覆盖层 `ClosePositionDialog`（拖动条选数量）；
   * `closeQuantity` 是拖动条上的股数，打开时默认拖到「可平上限」（多数人的意图是清仓），
   * 但**必须再点一次「确认平仓 X 股」**才会调用 C# 的 `closePosition`。
   */
  const [closeTargetId, setCloseTargetId] = useState("");
  const [closeQuantity, setCloseQuantity] = useState(0);
  /** 「全部平仓」的确认覆盖层：保留一键全平入口，但把「将平掉全部持仓」写在确认里。 */
  const [closeAllConfirm, setCloseAllConfirm] = useState(false);
  // 几何诊断用：overlay / 面板 / 左栏滚动层 / 左栏列表（内容）/ 列表可视窗口的 ref
  const overlayRef = useRef<any>(null);
  const panelRef = useRef<any>(null);
  const leftColRef = useRef<any>(null);
  const assetListRef = useRef<any>(null);
  const assetViewportRef = useRef<any>(null);
  // 右栏标签内容滚动：宿主（铺满右栏）+ 可视窗口
  const tabBodyHostRef = useRef<any>(null);
  const tabBodyViewportRef = useRef<any>(null);
  const [tabBodyHeight, setTabBodyHeight] = useState(0);
  // 中栏整列滚动（K 线 + 市民分布保持固定高度，不够高时整列可拖）
  const centerHostRef = useRef<any>(null);
  const centerViewportRef = useRef<any>(null);
  const [centerHeight, setCenterHeight] = useState(0);

  /**
   * 中栏可用高度 = **实测**（`.colCenter` 的 clientHeight），不写死常量。
   * 与右栏标签内容同一套 500ms 轮询（cohtml 不保证派发 resize）。
   */
  useEffect(() => {
    const read = () => {
      const host: any = centerHostRef.current;
      if (!host) {
        return;
      }
      const next = host.clientHeight || 0;
      setCenterHeight((current) => (current === next ? current : next));
    };
    const timer = setInterval(read, 500);
    const first = setTimeout(read, 0);
    return () => {
      clearTimeout(first);
      clearInterval(timer);
    };
  }, []);

  /**
   * 右栏标签内容的可视高度 = **实测**（宿主 `.tabBody` 的可用高度），不写死常量：
   * `.colRight` = 标签行 + 内容区，宿主是 `flex: 1 1 auto` 铺满剩余空间，
   * 因此高度完全由布局决定 —— 字体放大、标签行变高时它自动跟着变。
   * 与市民持仓分布用同一套 500ms 轮询（cohtml 不保证派发 resize 事件）。
   */
  useEffect(() => {
    const read = () => {
      const host: any = tabBodyHostRef.current;
      if (!host) {
        return;
      }
      const next = host.clientHeight || 0;
      setTabBodyHeight((current) => (current === next ? current : next));
    };
    const timer = setInterval(read, 500);
    const first = setTimeout(read, 0);
    return () => {
      clearTimeout(first);
      clearInterval(timer);
    };
  }, []);

  const translate = (id: string, fallback: string) =>
    localization.translate(id, fallback) ?? fallback;

  const normalizedAssetQuery = assetQuery.trim().toLowerCase();
  const filteredAssets = useMemo(() => {
    const assets = snapshot.assets.filter((asset) => asset.kind === kind);
    if (!normalizedAssetQuery) {
      return assets;
    }

    return assets.filter((asset) =>
      `${asset.displayName} ${asset.symbol} ${asset.id}`.toLowerCase().includes(normalizedAssetQuery),
    );
  }, [snapshot.assets, kind, normalizedAssetQuery]);

  // 标的条计数提示：区分股票与期货。
  const stockCount = useMemo(
    () => snapshot.assets.filter((asset) => asset.kind === "stock").length,
    [snapshot.assets],
  );
  const futuresCount = snapshot.assets.length - stockCount;

  /*
   * 期货指数（v0.6.0）：与大盘指数**并列但完全独立**的第二条指数。
   * 旧版 C# 快照没有 futuresIndex 键 ⇒ 回落到 EMPTY_FUTURES_INDEX（点位 0 = 哨兵），
   * 界面显示「暂无」而不是把 undefined 当 0 画成"跌到 0 点"。
   */
  const futuresIndexView: MarketIndex =
    snapshot.futuresIndex && typeof snapshot.futuresIndex === "object"
      ? snapshot.futuresIndex
      : EMPTY_FUTURES_INDEX;
  const futuresIndexValue = Number.isFinite(futuresIndexView.value)
    ? futuresIndexView.value
    : 0;
  const futuresIndexHasValue = futuresIndexValue > 0;
  const futuresIndexChange = Number.isFinite(futuresIndexView.change)
    ? futuresIndexView.change
    : 0;
  const futuresIndexChangePercent = Number.isFinite(futuresIndexView.changePercent)
    ? futuresIndexView.changePercent
    : 0;

  const selectedAsset = useMemo(
    () =>
      snapshot.assets.find((asset) => asset.id === selectedId) ??
      firstTradeable(filteredAssets) ??
      filteredAssets[0] ??
      snapshot.assets[0],
    [snapshot.assets, selectedId, filteredAssets],
  );

  useEffect(() => {
    if (filteredAssets.length === 0) {
      return;
    }

    // 默认选中第一支「已解锁」的标的。若直接选列表首项，而首项恰好是需要解锁条件的
    // 股票（例如雀航航空需要机场客流量），下单按钮会一直是禁用态，看起来像交易失效。
    // 只在当前选中项不属于本列表时（首次打开或切换股票/期货）才自动改选，
    // 以免用户主动点选锁定股票查看解锁条件时被强行切走。
    if (!filteredAssets.some((asset) => asset.id === selectedId)) {
      const next = firstTradeable(filteredAssets) ?? filteredAssets[0];
      setSelectedId(next.id);
    }
  }, [filteredAssets, selectedId]);

  // 把当前选中的标的告知 C#：K 线数据量较大，C# 只对选中的标的输出蜡烛数组。
  // 不做这次通知的话，图表会一直停留在初始那支标的的 K 线上。
  useEffect(() => {
    if (selectedAsset && selectedAsset.id) {
      selectAsset(selectedAsset.id);
    }
  }, [selectedAsset ? selectedAsset.id : ""]);

  useEffect(() => {
    if (!selectedAsset) {
      return;
    }

    setLeverage(selectedAsset.kind === "futures" ? 3 : 2);
  }, [selectedAsset?.id]);

  // 单手（1 手）所需保证金 = 价格 × 乘数 × 保证金率 ÷ 杠杆；最大可买数量由可用保证金推导。
  // 必须在下面的 clamp effect 之前计算，否则会出现“变量在声明前使用”。
  //
  // 两融化（`docs/LEVERAGE-MARGIN-DESIGN.md` §三 A）：**股票**杠杆按快照上限夹取（默认 2.8x，
  // 上限由 C# 下发、监管可调），**期货**仍是 20x。界面用 activeLeverage 参与所有计算，
  // 这样"滑块停在旧值 10x、切到股票"时不会算出一个做不到的保证金额度。
  const isStockKind = selectedAsset?.kind === "stock";
  // 非两融标的：只能 1x 全额买入（旧快照没有 marginable 键 ⇒ 视为可两融，与加限制前一致）。
  // ⚠️ 现状：writer 还没下发 marginable（`src/UI/ExchangeSnapshotWriter.cs` 零命中），
  // 所以这条分支目前恒不触发；保留它是因为 C# 一旦补上字段就该立刻生效，不用再改界面。
  const nonMarginable = isStockKind && selectedAsset?.marginable === false;
  // 杠杆上限走 ext（T-20261105-033）：核心 account 上没有这个键，读它永远是 undefined。
  const stockLeverageCap =
    typeof accountWithFinance.stockLeverageCap === "number" && accountWithFinance.stockLeverageCap >= 1
      ? accountWithFinance.stockLeverageCap
      : 2.8;
  const leverageMax = nonMarginable ? 1 : isStockKind ? stockLeverageCap : LEVERAGE_MAX;
  const leverageStep = isStockKind && !nonMarginable ? 0.1 : LEVERAGE_STEP;
  const activeLeverage = Math.min(Math.max(leverage, LEVERAGE_MIN), leverageMax);
  const perUnitMargin = selectedAsset
    ? (selectedAsset.price * selectedAsset.multiplier * selectedAsset.marginRate) /
      Math.max(1, activeLeverage)
    : 0;
  const maxQuantity = (() => {
    if (perUnitMargin <= 0) {
      return 1;
    }

    const affordable = Math.max(1, Math.floor(snapshot.account.availableMargin / perUnitMargin));
    if (selectedAsset?.kind !== "stock" || side !== "long" || numberOf(selectedAsset.shares, 0) <= 0) {
      return affordable;
    }

    const supplyLimited = Math.max(1, Math.floor(numberOf(selectedAsset.availableShares, 0)));
    return Math.max(1, Math.min(affordable, supplyLimited));
  })();

  /*
   * 下单单位（手）+ 板块准入门槛（真实 A 股 → 游戏映射）。
   *
   * 数据**全部来自快照**（board / lotSizeShares / minBuyLots / minBuyShares / retailCanBuy），
   * 界面绝不自己推：
   *   · 不用 `priceLimitPercent === 20` 反推板块（默认幅度可被监管改写，主板也会是 20%）；
   *   · 不自己算"最低买多少股"（与 C# 的 BoardAccessRules 必须同一份算式）。
   * 最终裁决永远在 C#：这里只是把同一个门槛提前体现在拖动条与按钮上，
   * 否则玩家会"点了才被拒"。
   */
  const boardCode = selectedAsset?.board ?? "";
  const isStock = selectedAsset?.kind === "stock";
  const lotSize = Math.max(0, numberOf(selectedAsset?.lotSizeShares, 0));
  const minBuyLots = Math.max(0, numberOf(selectedAsset?.minBuyLots, 0));
  const minBuyShares = Math.max(0, numberOf(selectedAsset?.minBuyShares, 0));
  const retailCanBuy = selectedAsset?.retailCanBuy !== false;
  // 手数规则只约束**股票买入**：卖出 / 平仓允许零股（真实 A 股），期货按"张"走不适用。
  const lotApplies = isStock && side === "long" && lotSize > 0;
  // 买入的最小股数：主板/ST 1 手（100 股），成长板 2 手（200 股），全部来自快照。
  const buyMinQuantity = lotApplies ? Math.max(lotSize, minBuyShares) : 1;
  const quantityIsWholeLot = !lotApplies || (quantity > 0 && quantity % lotSize === 0);
  const quantityMeetsMinLot = !lotApplies || quantity >= buyMinQuantity;
  const boardLabel =
    boardCode === "growth"
      ? "成长板（科创/创业，±20%）"
      : boardCode === "riskWarning"
        ? "风险警示板（ST，±5%）"
        : "主板（±10%）";
  const lotSummary = lotApplies
    ? `1 手 = ${lotSize} 股 · 最低买入 ${minBuyLots} 手（${buyMinQuantity} 股）· ${boardLabel}`
    : isStock
      ? `${boardLabel} · 卖出允许零股（不受整手限制）`
      : "";

  /** 把任意数值吸附到"手数网格"上（买入）或整数（卖出）。 */
  const snapToLot = (next: number) => {
    const rounded = Math.round(Number.isFinite(next) ? next : 0);
    if (!lotApplies) {
      return Math.round(clampNumber(rounded, 1, maxQuantity));
    }

    const snapped = Math.floor(rounded / lotSize) * lotSize;
    const upper = Math.max(maxQuantity, buyMinQuantity);
    return Math.round(clampNumber(snapped, buyMinQuantity, upper));
  };

  // 切换标的 / 买卖方向时只做一次吸附（不重置），避免把用户拖好的数量弄丢。
  // 买入必须落在整手网格上、且不低于板块最低手数；卖出保持原来的整数口径（允许零股）。
  useEffect(() => {
    setQuantity((current) =>
      lotApplies
        ? Math.round(
            clampNumber(
              Math.max(buyMinQuantity, Math.floor(current / lotSize) * lotSize),
              1,
              Math.max(maxQuantity, buyMinQuantity),
            ),
          )
        : Math.round(clampNumber(current, 1, maxQuantity)),
    );
  }, [selectedAsset ? selectedAsset.id : "", maxQuantity, side, lotApplies, lotSize, buyMinQuantity]);

  const orderNotional = selectedAsset
    ? selectedAsset.price * quantity * selectedAsset.multiplier
    : 0;
  const requiredMargin = selectedAsset
    ? (orderNotional * selectedAsset.marginRate) / Math.max(1, activeLeverage)
    : 0;
  const tradingFeePercent = snapshot.tradingFeePercent ?? 0;
  const citizenFeePercent = snapshot.citizenFeePercent ?? 0;
  const estimatedFee = (orderNotional * tradingFeePercent) / 100;

  // ---------- 市场冲击（与 C# 同一公式，务必保持一致） ----------
  // 冲击幅度 = 0.012 × √(|名义金额| ÷ depthNotional)，单笔最大 10%；
  // 其中 35% 永久并入公允价值，其余 65% 为临时冲击、每 tick 回归 12%。
  // 买入 / 平空 → 推高价格（正）；卖出 / 开空 / 平多 → 压低价格（负）。
  const impactDirection = side === "long" ? 1 : -1;
  const depthNotional = Number.isFinite(selectedAsset?.depthNotional)
    ? Math.max(0, selectedAsset?.depthNotional ?? 0)
    : 0;
  const rawImpact =
    depthNotional > 0 && orderNotional > 0
      ? 0.012 * Math.sqrt(Math.abs(orderNotional) / depthNotional)
      : 0;
  const estimatedImpactPercent =
    impactDirection * Math.min(0.1, rawImpact) * 100 * (quantity > 0 ? 1 : 0);

  // 预计成交价：买入用卖一、卖出用买一，再叠加本次冲击（成交前施加，因此含滑点）。
  const baseQuote = selectedAsset
    ? side === "long"
      ? selectedAsset.ask
      : selectedAsset.bid
    : 0;
  const estimatedFillPrice =
    selectedAsset && quantity > 0 && baseQuote > 0
      ? baseQuote * (1 + estimatedImpactPercent / 100)
      : 0;
  const slippagePercent =
    selectedAsset && estimatedFillPrice > 0 && selectedAsset.price > 0
      ? ((estimatedFillPrice - selectedAsset.price) / selectedAsset.price) * 100
      : 0;

  // 未解锁股票一律禁止下单；期货不受解锁限制。
  const assetLocked = selectedAsset !== undefined && !isAssetUnlocked(selectedAsset);

  /*
   * 已退市（被并购吸收，契约 §二十四 v3.5）：**禁止开新仓**，只保留平仓通道。
   * 最终裁决在 C#（PlaceOrder 的 "已退市" 闸门）—— 这里同步成按钮禁用 + 明确原因，
   * 否则玩家点了才被拒，看起来像"按钮坏了"。注意不要用 assetLocked 表达这件事：
   * 退市的票并不需要"解锁"，用解锁文案会把原因说错。
   */
  const assetDelisted = selectedAsset !== undefined && selectedAsset.delisted === true;

  /*
   * 新股上市（v0.5.5）：上市初期前 5 个游戏日不设涨跌幅 + 限售股。
   *
   * 这四个数**全部来自快照**（listingNoLimitDays / restrictedShares / restrictedPercent /
   * restrictedReleaseDay / freeFloatShares），界面绝不自己按"上市日 + 常量"重推 ——
   * 否则领域层改阈值（比如 5 日改 3 日）时界面会显示另一套天数。
   * 领域层已经把"新股不限价"与"退市整理期不限价"合并进同一条 NoPriceLimit，
   * 因此这里只需要看剩余天数，不需要判断 riskState。
   */
  const listingNoLimitDays = Math.max(0, numberOf(selectedAsset?.listingNoLimitDays, 0));
  const restrictedShares = Math.max(0, numberOf(selectedAsset?.restrictedShares, 0));
  const restrictedPercent = Math.max(0, numberOf(selectedAsset?.restrictedPercent, 0));
  const restrictedReleaseDay = numberOf(selectedAsset?.restrictedReleaseDay, -1);
  const freeFloatShares = Math.max(0, numberOf(selectedAsset?.freeFloatShares, 0));
  const listingNotice = selectedAsset?.listingNotice ?? "";
  /*
   * 股本事件公告（上市公司增发 / 回购注销，`CapitalActionRules`）。
   *
   * ⚠️ 界面**没有任何操作按钮**：这两个事件由领域层在每个游戏日结算时**随机触发**，
   * 这里只负责把已经发生的事显示出来（文案含「总股本由 A 增至 / 减至 B」）。
   * 总股本本身来自快照的 `shares`（同一份数据），因此增发 / 回购后这一格数字会立刻变化。
   */
  const capitalActionNotice = selectedAsset?.capitalActionNotice ?? "";

  /*
   * 总股本硬约束（0.5.5 最高优先级缺陷修复）：可买量 = 总股本 − 限售股 − 市民持仓 − 玩家多头持仓。
   *
   * 三个数**全部来自快照**（availableShares / heldByCitizens / heldByPlayer），界面绝不重算 ——
   * 前端一旦自己按 `shares - restrictedShares` 推，就会漏掉市民已经占掉的那部分，重新出现
   * "界面说还能买 100 万、下单却被拒"。领域层与这里必须同一个整数口径（同一份 ShareSupplyRules）。
   *
   * 期货不是股本 ⇒ 既不显示也不拦（领域层同样按 kind 放行）；卖单/平仓是减持仓 ⇒ 永远放行。
   */
  const shareSupplyApplies =
    selectedAsset !== undefined &&
    selectedAsset.kind === "stock" &&
    numberOf(selectedAsset.shares, 0) > 0;
  const availableShares = Math.max(0, numberOf(selectedAsset?.availableShares, 0));
  const heldByCitizens = Math.max(0, numberOf(selectedAsset?.heldByCitizens, 0));
  const heldByPlayer = Math.max(0, numberOf(selectedAsset?.heldByPlayer, 0));
  const buyExceedsSupply =
    shareSupplyApplies && side === "long" && quantity > availableShares;
  const supplyText = shareSupplyApplies
    ? `可买 ${formatShares(availableShares)} 股（总股本 ${formatShares(
        numberOf(selectedAsset?.shares, 0),
      )} · 限售 ${formatShares(restrictedShares)} · 市民持有 ${formatShares(
        heldByCitizens,
      )} · 我持有 ${formatShares(heldByPlayer)}）`
    : "";
  // 下单区底部那一行：**下单单位（手）+ 板块** 与 **可买量** 拼在同一行里
  //（不新开一行 ⇒ 不改下单栏的几何；两者都来自快照，界面不重算）。
  const orderNote = [lotSummary, supplyText].filter((part) => part.length > 0).join(" ｜ ");
  const noMatchingAsset = filteredAssets.length === 0;

  // 口径（v0.5.5 玩家要求）：**建筑不再是下单前置条件** —— canSubmit 不再读 buildingReady
  //（C# 侧已同步移除 PlaceOrder 的办公楼闸门）。建筑的价值改为纯增益：交易中心手续费折扣 /
  //  市银行授信加成；「没建筑」只意味着没有加成，绝不意味着不能交易。
  const canSubmit =
    !orderPending &&
    !snapshot.isPaused &&
    !assetLocked &&
    !assetDelisted &&
    !noMatchingAsset &&
    selectedAsset !== undefined &&
    quantity > 0 &&
    quantityIsWholeLot &&
    quantityMeetsMinLot &&
    !buyExceedsSupply &&
    requiredMargin + estimatedFee <= snapshot.account.availableMargin;

  let submitBlockReason = "";
  if (orderPending) {
    submitBlockReason = "委托已提交，等待交易所回执";
  } else if (noMatchingAsset) {
    submitBlockReason = "未找到匹配标的，请清除搜索或更换关键词后再下单。";
  } else if (assetDelisted && selectedAsset) {
    submitBlockReason = translate(
      "FinanceExchange.UI.BlockedDelisted",
      "该标的已退市（被并购吸收）：价格已冻结、不能再开新仓，已有持仓仍可平仓。",
    );
  } else if (assetLocked && selectedAsset) {
    submitBlockReason = `暂不可交易：${unlockText(selectedAsset)}`;
  } else if (snapshot.isPaused) {
    submitBlockReason = translate(
      "FinanceExchange.UI.BlockedPaused",
      "交易所已暂停，恢复后方可下单。",
    );
  } else if (!selectedAsset) {
    submitBlockReason = translate("FinanceExchange.UI.Waiting", "等待市场数据");
  } else if (lotApplies && !quantityIsWholeLot) {
    // 下单单位（手）：真实 A 股买入必须是 100 股的整数倍（C# 的 BoardAccessRules 同一句口径）。
    submitBlockReason = `买入数量必须是 ${lotSize} 股的整数倍（1 手 = ${lotSize} 股），当前 ${quantity} 股`;
  } else if (lotApplies && !quantityMeetsMinLot) {
    submitBlockReason = `${boardLabel}最低买入 ${minBuyLots} 手（${buyMinQuantity} 股），当前 ${quantity} 股`;
  } else if (buyExceedsSupply) {
    // 总股本硬约束：先于"保证金不足"提示，否则玩家会以为"钱够了就能买"。
    submitBlockReason = `超出可买数量（可买 ${formatShares(availableShares)} 股，已持有 ${formatShares(
      heldByPlayer,
    )} 股，总股本 ${formatShares(numberOf(selectedAsset?.shares, 0))} 股）`;
  } else if (requiredMargin + estimatedFee > snapshot.account.availableMargin) {
    submitBlockReason = translate(
      "FinanceExchange.UI.BlockedMargin",
      "可用保证金不足，无法提交该委托。",
    );
  }

  const requiredCash = requiredMargin + estimatedFee;
  const remainingMargin = snapshot.account.availableMargin - requiredCash;
  const marginUsagePercent =
    snapshot.account.availableMargin > 0
      ? (requiredCash / snapshot.account.availableMargin) * 100
      : requiredCash > 0
        ? 100
        : 0;
  const absoluteImpactPercent = Math.abs(estimatedImpactPercent);
  const highRisk =
    marginUsagePercent >= 90 ||
    absoluteImpactPercent >= 5 ||
    activeLeverage >= 10 ||
    remainingMargin < 0;
  const elevatedRisk = highRisk || marginUsagePercent >= 70 || absoluteImpactPercent >= 2 || activeLeverage >= 5;
  const riskMessage = highRisk
    ? "高风险：本单预计占用大部分保证金，并伴随较高杠杆或价格冲击，请确认风险承受能力。"
    : elevatedRisk
      ? "风险提示：本单保证金占用、杠杆或价格冲击较高，建议分批下单。"
      : "风险可控：请留意行情变化，及时管理仓位。";

  const submitOrder = () => {
    if (!selectedAsset || !canSubmit || orderPendingRef.current) {
      return;
    }

    beginOrderSubmission();
    placeOrder(
      selectedAsset.id,
      side,
      snapToLot(quantity),
      activeLeverage,
      selectedAsset.price,
    );
  };

  /*
   * 集合竞价 / 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md §三 / §五）。
   *
   * 与 submitOrder 的差别：
   *  · 出口是 placeAuctionOrder（C# 会**冻结**保证金，而不是立刻开仓）；
   *  · 限价 = 当前显示价（本面板没有独立的限价输入框，与主下单票口径一致）；
   *  · 只在「阶段接受新单」时可点（09:15–09:25 或**收盘 15:00** 之后）。
   *    最终裁决仍在 C#（静默期 / 09:20 后的市价单都会被拒，界面如实显示拒绝原因）。
   */
  const auctionPhase = typeof snapshot.auctionPhase === "number" ? snapshot.auctionPhase : undefined;
  const auctionAcceptsOrders =
    auctionPhase === AUCTION_PHASE.cancelable ||
    auctionPhase === AUCTION_PHASE.frozen ||
    auctionPhase === AUCTION_PHASE.overnight;
  const canSubmitAuction = canSubmit && auctionAcceptsOrders;

  let auctionBlockReason = "";
  if (noMatchingAsset) {
    auctionBlockReason = submitBlockReason;
  } else if (snapshot.clockReady === false) {
    // 契约 §八 v1.3：**先判时钟**，并且把原因写出来（不再只写"未连接游戏时钟"）。
    auctionBlockReason =
      "时钟不可用："
      + ((snapshot.clockUnavailableReason || "").length > 0
        ? snapshot.clockUnavailableReason
        : "尚未推入游戏时钟")
      + "（集合竞价与隔夜挂单已暂停）";
  } else if (auctionPhase === undefined || auctionPhase === AUCTION_PHASE.none) {
    // 时钟正常但 phase===0 ⇒ 是当前非交易时段（午休 / 已收盘 / 开盘前），**不是**时钟问题。
    // v0.5.5：**没有"周末休市"这一支了** —— 周末照常走与工作日完全相同的日内时段。
    auctionBlockReason =
      "当前非交易时段"
      + "：集合竞价与隔夜挂单暂停"
      + ((snapshot.tradingSessionNextOpen || "").length > 0
        ? "（下一次开盘 " + snapshot.tradingSessionNextOpen + "）"
        : "");
  } else if (!auctionAcceptsOrders) {
    // 收盘时间基准是 **15:00**（不是 15:30）：15:00–15:30 属于隔夜挂单窗口，不在这一支里。
    auctionBlockReason =
      "当前不在集合竞价挂单时段（09:15–09:25 或收盘 15:00 之后可挂单）";
  } else if (!canSubmit) {
    auctionBlockReason = submitBlockReason;
  }

  /**
   * 「挂平仓竞价单 / 隔夜单」的时段口径（持仓卡片上的那个按钮）。
   *
   * 闸门与主下单票**同一套**（`auctionAcceptsOrders`），拒绝原因也复用 `auctionBlockReason`，
   * 否则会出现"主下单票灰了、持仓卡的平仓按钮还亮着"的分裂。
   * 收盘后（`overnight`）文案改成「挂平仓隔夜单」，让玩家知道它不在盘口立刻成交。
   */
  const auctionOvernightNow = auctionPhase === AUCTION_PHASE.overnight;

  const submitAuctionOrder = () => {
    if (!selectedAsset || !canSubmitAuction || orderPendingRef.current) {
      return;
    }

    beginOrderSubmission();
    placeAuctionOrder(
      selectedAsset.id,
      side,
      snapToLot(quantity),
      activeLeverage,
      selectedAsset.price,
    );
  };

  /** 撤单：只有玩家自己的挂单会带按钮（市民挂单领域层不接受撤单）。 */
  const cancelAuction = useCallback((orderId: string) => {
    if (orderId && orderId.length > 0) {
      cancelAuctionOrder(orderId);
    }
  }, []);

  /*
   * 挂**平仓竞价单 / 隔夜平仓单**（持仓卡片上的「挂平仓竞价单」入口）。
   *
   * 口径：
   *  · 数量 = **可平仓量**（持仓 − 已被其它平仓单冻结的量），避免超过可平仓量被拒；
   *  · 限价 = 该持仓的**标记价**（与主下单票用当前显示价当限价同一套做法）；
   *  · 时段 / 可撤 / 开盘价成交全部由 C# 裁决，界面只显示 C# 回传的拒绝原因。
   */
  const submitCloseAuction = useCallback((position: PositionView) => {
    if (!position || !position.id) {
      return;
    }

    const frozen = typeof position.frozenQuantity === "number" ? position.frozenQuantity : 0;
    const closable = Math.floor(Math.max(0, position.quantity - frozen));
    if (closable <= 0) {
      return;
    }

    // A009 审查（F3）：双击防护（与 submitOrder 的 orderPendingRef 同源）。
    // 快照刷新周期内双击会连发两张平仓竞价单：第二张靠 C# 冻结量重校验拒掉，
    // 但会多刷一条拒绝文案；500ms 静默窗 + C# 侧校验双保险。
    const now = Date.now();
    if (now - closeAuctionGuardRef.current < 500) {
      return;
    }
    closeAuctionGuardRef.current = now;

    const limitPrice = position.markPrice > 0 ? position.markPrice : 0;
    placeCloseAuctionOrder(position.id, closable, limitPrice);
  }, []);

  /*
   * 撤自己的**涨跌停封单**（玩家反馈的"下了封单撤不掉"）。
   *
   * A 股口径：涨停排队买 / 跌停排队卖随时可撤（只损失排队优先权，资金 / 持仓立即解冻）；
   * 只有集合竞价 09:20–09:30 不可撤 —— 时间判定全在 C#（`ExchangeStore.CancelSealedOrder`），
   * 界面只负责把按钮的 orderId 触发出去，拒绝原因由 C# 的 statusMessage 如实显示。
   */
  const cancelSealed = useCallback((orderId: string) => {
    if (orderId && orderId.length > 0) {
      cancelSealedOrder(orderId);
    }
  }, []);

  /** 我的封单（快照数组；旧版 C# 没有这个键 ⇒ 空数组，撤单按钮整块不渲染）。 */
  const playerSealedRows = Array.isArray(snapshot.playerSealedOrders)
    ? snapshot.playerSealedOrders
    : [];
  /** 当前选中标的的封单（封单条只在它的盘口上方显示）。 */
  const selectedSealedRows = useMemo(
    () =>
      selectedAsset
        ? playerSealedRows.filter((row) => row && row.assetId === selectedAsset.id)
        : [],
    [snapshot.playerSealedOrders, selectedAsset],
  );

  const activePeriod = PERIODS.find((item) => item.id === period) ?? PERIODS[0];

  /**
   * 当前周期的蜡烛序列 = 取对应粒度的带时间戳序列 → **按时间桶重采样** → 截显示窗口。
   *
   * 日/周周期必须用日线序列：日内序列一天有 288 根、上限 240 根，聚合不出日线；
   * 5/15/30/60 分钟用日内序列（每根 = 1 个行情 tick = 5 游戏分钟）。
   * 因此切换周期看到的是**不同数据**，而不只是换了坐标轴标签。
   */
  const chartBars = useMemo(() => {
    if (!selectedAsset) {
      return [] as Candle[];
    }

    const daily = activePeriod.minutes >= MINUTES_PER_DAY;
    const source = daily
      ? decodeCandles(selectedAsset.dailyCandles, selectedAsset.dailyCandleTimes)
      : decodeCandles(selectedAsset.candles, selectedAsset.candleTimes);
    const resampled = aggregateCandles(source, activePeriod.minutes);
    const windowSize = Math.max(2, activePeriod.window || resampled.length);
    return resampled.slice(Math.max(0, resampled.length - windowSize));
  }, [selectedAsset, activePeriod.minutes, activePeriod.window]);

  /** 当前周期一根 K 线覆盖多久（用于周期条右侧的说明文案）。 */
  const periodSpanText = useMemo(() => {
    if (activePeriod.minutes <= 0) {
      return "每根 = 1 个行情 tick（最细粒度）";
    }

    if (activePeriod.minutes >= MINUTES_PER_DAY) {
      const days = activePeriod.minutes / MINUTES_PER_DAY;
      return days >= 7 ? `每根 = ${days / 7} 游戏周` : `每根 = ${days} 游戏日`;
    }

    return `每根 = ${activePeriod.minutes} 游戏分钟`;
  }, [activePeriod.minutes]);

  /**
   * 点击标的名称：右侧面板切到「持仓」页并聚焦该标的。
   *
   * 再次点击同一个名称 = 取消聚焦（回到全部持仓）；
   * 另外在聚焦卡片里常驻「显示全部」按钮，保证取消入口始终可见可发现。
   * 同时把该标的设为当前选中项，使左栏高亮 / 中栏走势与右侧持仓保持一致。
   */
  const toggleAssetFocus = (assetId: string) => {
    setTab("positions");
    setSelectedId(assetId);
    setFocusAssetId((current) => (current === assetId ? "" : assetId));
  };

  /** 聚焦标的的行情对象（用于展示名称 / 代码）；快照里找不到时由持仓行兜底。 */
  const focusAsset = focusAssetId
    ? snapshot.assets.find((asset) => asset.id === focusAssetId)
    : undefined;

  /**
   * 成交记录（FillView）只有 symbol 没有 assetId，用快照标的表反查 id。
   * 查不到（历史成交里的老标的）时不做任何事，不影响表格渲染。
   */
  const focusAssetBySymbol = (symbol: string) => {
    const asset = snapshot.assets.find((item) => item.symbol === symbol);
    if (asset) {
      toggleAssetFocus(asset.id);
    }
  };


  // 手续费都以 snapshot 为准（C# 写回设置 + ApplyAndSave() 持久化 + 递增 Revision，
  // 然后立即回传），因此市民费率输入框里显示的值永远是**设置里真正生效**的那个值。
  // 市民费率：手动输入 + 校验在 FeeManualInput 里（文本框 + 确定按钮），
  // 旧版的步进按钮 / 快捷预设已删除；玩家下单费率按玩家要求**固定为 0**，只读展示。

  // 下单即时反馈：常驻在下单大按钮正下方。
  // 优先显示"为什么下不了单"，否则显示 C# 回传的最近一次动作结果
  // （成功形如 "DCF long position opened"，失败形如 "order rejected: ..."）。
  const statusTone = statusMessageTone(snapshot.statusMessage);
  const feedback = orderPending
    ? { text: "委托提交中，等待交易所回执…", tone: "info" as StatusTone }
    : orderFeedback
      ? orderFeedback
      : noMatchingAsset
        ? { text: submitBlockReason, tone: "bad" as StatusTone }
        : snapshot.statusMessage
          ? { text: displayStatusMessage(snapshot.statusMessage), tone: statusTone }
          : submitBlockReason
            ? { text: submitBlockReason, tone: "bad" as StatusTone }
            : { text: "等待委托反馈", tone: "idle" as StatusTone };

  const advancedGuide = selectedAsset ? featureGuideFor(tab, snapshot, selectedAsset) : null;

  /*
   * 标的表为空（新开局 / C# 尚未写出 assets / 本城还没有可挂牌公司）时的兜底。
   *
   * 为什么必须有：下面所有渲染都直接读 `selectedAsset.xxx`，assets 为空时
   * selectedAsset === undefined ⇒ 渲染期 TypeError ⇒ 错误边界把**整个面板**渲染成
   * null，玩家看到的是「点了入口按钮但界面不出来」（实测：零点快照下面板不渲染）。
   * 这里给出明确的空状态并保留关闭按钮，不让界面整块消失。
   * 该 return 在所有 hook 之后（本组件最后一个 hook 在 chartBars/periodSpanText 之后），
   * 因此不会破坏 hooks 顺序。
   */
  if (!selectedAsset) {
    return (
      <div
        className={smallWindow ? `${styles.overlay} ${styles.overlaySmall}` : styles.overlay}
        {...fxAttrs}
        ref={overlayRef}
      >
        <div
          className={
            scaled ? `${styles.panelAnchor} ${styles.panelAnchorScaled}` : styles.panelAnchor
          }
          style={scaled ? scaledAnchorStyle(uiScale) : undefined}
          ref={panelRef}
        >
          <Panel className={styles.panel} onClose={onClose}>
            <div className={styles.topBar}>
              <div className={styles.topBarLeft}>
                <span className={styles.topBarMark}>FX</span>
                <div className={styles.topBarTitles}>
                  <div className={styles.topBarTitle}>
                    {translate("FinanceExchange.UI.Title", "天际线金融交易所")}
                  </div>
                  <div className={styles.topBarSub}>
                    {translate("FinanceExchange.UI.Waiting", "等待市场数据")}
                  </div>
                </div>
              </div>
              <div className={styles.topBarRight}>
                <button className={styles.pauseButton} onClick={replayOnboarding}>引导</button>
                <button className={styles.closeButton} onClick={onClose}>
                  {translate("FinanceExchange.UI.Close", "关闭")}
                </button>
              </div>
            </div>
            <div className={styles.emptyState}>
              暂无可交易标的：等待下一个行情 tick 生成第一批挂牌标的。
            </div>
            {guideOpen ? (
              <OnboardingGuide step={guideStep} onStep={setGuideStep} onDismiss={dismissOnboarding} />
            ) : null}
          </Panel>
        </div>
      </div>
    );
  }

  // ---------- 平仓两步确认（覆盖层） ----------
  // 目标持仓**每次都从最新快照里按 id 取**：持仓已消失（刚被平掉 / 强平）⇒ 覆盖层自动收起，
  // 不会出现"对着一条已经不存在的持仓点确认"。
  const closeTarget = closeTargetId
    ? (snapshot.positions.find((position) => position.id === closeTargetId) ?? null)
    : null;

  /**
   * 点「平仓」只**打开**覆盖层：初值 = 该持仓的可平量（持仓 − 已冻结），
   * 玩家可以拖小，但必须再点「确认平仓 X 股」才会提交 —— 这就是两步确认。
   */
  const openCloseDialog = (position: PositionView) => {
    const frozen =
      typeof position.frozenQuantity === "number"
        ? Math.max(0, Math.round(position.frozenQuantity))
        : 0;
    setCloseTargetId(position.id);
    setCloseQuantity(Math.max(0, Math.round(position.quantity) - frozen));
  };

  /** 第二步：把拖动条上的股数交给 C#（领域层仍会拒绝 0 / 负 / 超可平量）。 */
  const confirmClosePosition = (closeQty: number) => {
    if (closeTarget) {
      closePosition(closeTarget.id, closeQty);
    }
    setCloseTargetId("");
  };

  return (
    <div
      className={smallWindow ? `${styles.overlay} ${styles.overlaySmall}` : styles.overlay}
      {...fxAttrs}
      ref={overlayRef}
    >
      <div
        className={scaled ? `${styles.panelAnchor} ${styles.panelAnchorScaled}` : styles.panelAnchor}
        style={scaled ? scaledAnchorStyle(uiScale) : undefined}
        ref={panelRef}
      >
        <Panel className={styles.panel} onClose={onClose}>
          {/* 1. 顶部标题栏（横跨全屏） */}
          <div className={`${styles.topBar} ${styles.topBarStacked}`}>
            <div className={styles.topBarRow}>
            <div className={styles.topBarLeft}>
              <span className={styles.topBarMark}>FX</span>
              <div className={styles.topBarTitles}>
                <div className={styles.topBarTitle}>
                  {translate("FinanceExchange.UI.Title", "天际线金融交易所")}
                </div>
                <div className={styles.topBarSub}>
                  {snapshot.cityName || "-"} ·{" "}
                  {translate("FinanceExchange.UI.Market", "城市联动市场")}
                </div>
              </div>
            </div>

            <div className={styles.topBarRight}>
              <QuoteStat
                label={translate("FinanceExchange.UI.Liquidity", "流动性")}
                value={formatPercent2(snapshot.liquidity * 100)}
              />
              <QuoteStat
                label={translate("FinanceExchange.UI.CitizenFinance", "全民金融")}
                value={formatPercent2(snapshot.citizenParticipation * 100)}
              />
              <QuoteStat
                label={translate("FinanceExchange.UI.Buildings", "交易中心")}
                value={snapshot.officeBuildingCount.toString()}
              />
              <QuoteStat
                label={translate("FinanceExchange.UI.CurrentImpact", "当前冲击")}
                value={formatPercent2(
                  Number.isFinite(selectedAsset.impactPercent)
                    ? selectedAsset.impactPercent
                    : 0,
                )}
                toneClass={impactToneClass(
                  Number.isFinite(selectedAsset.impactPercent)
                    ? selectedAsset.impactPercent
                    : 0,
                  styles,
                )}
              />
              <span className={styles.topBarStatus}>
                {snapshot.marketOpen
                  ? translate("FinanceExchange.UI.Open", "交易中")
                  : translate("FinanceExchange.UI.Closed", "休市")}
                {snapshot.isPaused
                  ? ` · ${translate("FinanceExchange.UI.Paused", "已暂停")}`
                  : ""}
              </span>
              {/* 「市银行」入口：**恒渲染**，不判任何快照字段（旧版/缺字段也照样在）。
                  为什么放这里：原来它是 `GameTopRight` 窄槽里紧跟 FX 按钮的第 2 个按钮，
                  那个容器很窄且会裁切（PLAYBOOK：只放入口按钮）⇒ 玩家"面板能开但找不到市银行"。
                  面板顶栏是宽容器，不会被裁；点开后窗口自身处理数据缺失（见 hasBankFields 兜底）。 */}
              <button
                className={styles.pauseButton}
                onClick={replayOnboarding}
                title="重播新手引导：选标的、买卖方向、风险预览与下单结果"
              >
                引导
              </button>
              <button
                className={styles.pauseButton}
                onClick={() => bankPanel.toggle()}
                title={translate(
                  "FinanceExchange.UI.BankEntryTitle",
                  "市银行：存款 / 借款 / 违约拍卖",
                )}
              >
                {translate("FinanceExchange.UI.BankEntry", "市银行")}
              </button>
              <button
                className={styles.pauseButton}
                onClick={() => setSmallWindowMode(!smallWindow)}
                title={
                  smallWindow
                    ? translate("FinanceExchange.UI.FullScreen", "全屏显示")
                    : translate("FinanceExchange.UI.SmallWindow", "小窗口（边看城市边看面板）")
                }
              >
                {smallWindow
                  ? translate("FinanceExchange.UI.FullScreen", "全屏")
                  : translate("FinanceExchange.UI.SmallWindowButton", "小窗")}
              </button>
              <button
                className={`${styles.pauseButton} ${snapshot.isPaused ? styles.paused : ""}`}
                onClick={() => setPaused(!snapshot.isPaused)}
              >
                {snapshot.isPaused
                  ? translate("FinanceExchange.UI.Resume", "恢复")
                  : translate("FinanceExchange.UI.Pause", "暂停")}
              </button>
              <button className={styles.closeButton} onClick={onClose}>
                {translate("FinanceExchange.UI.Close", "关闭")}
              </button>
            </div>
            </div>

            {/* 第二行：综合指数 + 期货指数。固定成独立一行，避免 cohtml 把指数条压成竖排。 */}
            <div className={styles.topBarRow}>
              <IndexBar index={snapshot.marketIndex} />
              <FuturesIndexInline index={snapshot.futuresIndex} />
            </div>
          </div>

          {/* 建筑门槛已取消（v0.5.5 玩家要求）：不再有"请先建设金融办公楼"的阻塞提示条。
              没有交易中心 ⇒ 只是没有手续费折扣 / 授信加成（增益），交易与市银行照常可用；
              这些增益在「交易所」页签的「交易中心」区块里如实显示，不占顶部告警位。
              styles.buildingWarning 保留在 styles.css 里（另一条线在改 CSS，本线不改它）。 */}

          {/* A010：存档暂停警告（读档失败时持久层停写下发的保护状态极难被玩家发现：
              进度其实不再写入，直到修复/删除损坏档并重新进城。复用 buildingWarning
              既有视觉（红字告警条），不新增 CSS 类。老快照无此键 ⇒ undefined ⇒ 不显示。 */}
          {numberOf(snapshot.ext?.saveSuspended, 0) !== 0 ? (
            <div className={styles.buildingWarning} role="alert">
              本城市自动存档已暂停：上次读取存档失败，为保护原文件已停止写入。
              当前进度不会被保存，请修复或移除损坏的存档后重新进入本城市恢复。
            </div>
          ) : null}

          {/* 2. 三栏主体：左=标的纵向列表 + 关键数据，中=价格 + 周期 + 蜡烛图，右=标签内容 */}
          <div className={styles.body}>
            {/* ---------- 左栏（640px）：标的纵向列表 + 关键数据网格 ---------- */}
            <div className={styles.colLeft}>
              <div className={styles.colLeftScroll} ref={leftColRef}>
              <ScrollArea contentClass={styles.colLeftInner}>
                <div className={styles.selectorHead}>
                  <div className={styles.kindSwitch}>
                    <button
                      className={kind === "stock" ? styles.kindActive : ""}
                      onClick={() => setKind("stock")}
                    >
                      {translate("FinanceExchange.UI.Stocks", "股票")}
                    </button>
                    <button
                      className={kind === "futures" ? styles.kindActive : ""}
                      onClick={() => setKind("futures")}
                    >
                      {translate("FinanceExchange.UI.Futures", "期货")}
                    </button>
                  </div>
                  <span className={styles.selectorCount}>
                    共 {snapshot.assets.length} 个 · 股票 {stockCount} · 期货{" "}
                    {futuresCount}
                  </span>
                </div>

                <div className={styles.assetSearch}>
                  <span className={styles.assetSearchIcon} aria-hidden="true">
                    <svg width="14" height="14" viewBox="0 0 16 16" fill="none">
                      <circle cx="7" cy="7" r="4.5" stroke="currentColor" strokeWidth="1.5" />
                      <path d="M10.4 10.4 L14 14" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
                    </svg>
                  </span>
                  <input
                    className={styles.assetSearchInput}
                    type="text"
                    value={assetQuery}
                    placeholder="搜索名称 / 代码 / ID"
                    aria-label="搜索标的"
                    onChange={(event) => {
            setAssetQuery(event.target.value);
            clearOrderFeedback();
          }}
                  />
                  {assetQuery.length > 0 ? (
                    <button className={styles.assetSearchClear} onClick={() => setAssetQuery("")}>
                      清除
                    </button>
                  ) : null}
                </div>
                <div className={styles.assetResultCount}>
                  {normalizedAssetQuery
                    ? `找到 ${filteredAssets.length} 个标的`
                    : `当前 ${filteredAssets.length} 个标的`}
                </div>

                {/* 期货页签内的「期货指数」（v0.6.0 需求④）。
                    只在「期货」页签出现：这里不新增任何 CSS，只复用「关键数据网格」同款
                    section + MetricCell（3 格），因此**不改任何布局几何**——它只是左栏
                    可滚动内容里多出的一行信息，面板尺寸 / 三栏宽度 / 行高都不变。 */}
                {kind === "futures" ? (
                  <section className={styles.metricsGrid}>
                    <MetricCell
                      label="期货指数"
                      value={futuresIndexHasValue ? formatPrice(futuresIndexValue) : "暂无"}
                      title="成分仅含在市期货，按持仓量加权，基点 1000；与大盘指数（仅股票）独立编制，互不影响"
                    />
                    <MetricCell
                      label="涨跌幅"
                      value={
                        futuresIndexHasValue ? formatPercent(futuresIndexChangePercent) : "—"
                      }
                      tone={
                        futuresIndexHasValue
                          ? toneClass(futuresIndexChange, styles)
                          : undefined
                      }
                    />
                    <MetricCell
                      label="成分"
                      value={
                        futuresIndexHasValue
                          ? `${Math.round(
                              Number.isFinite(futuresIndexView.constituentCount)
                                ? futuresIndexView.constituentCount
                                : 0,
                            )} 个`
                          : "0 个"
                      }
                    />
                  </section>
                ) : null}

                {/* 标的纵向列表：可视高度上限 722px（= 19 个默认标的 × 38px 行高）。
                    超过上限的部分（动态上市的本地公司）用右侧自绘滚动条拖动查看，
                    列表因此不会把左栏/面板撑高，三栏宽度与面板尺寸保持不变。
                    点击整行 = 选中；点击行内**名称** = 选中 + 右侧持仓页聚焦该标的；
                    滚动条是列表的兄弟节点，拖动它不会触发行点击。 */}
                <OffsetScroll
                  maxHeight={ASSET_LIST_MAX_HEIGHT}
                  viewportRef={assetViewportRef}
                >
                  <div className={styles.assetList} ref={assetListRef}>
                    {filteredAssets.map((asset) => (
                      <AssetRow
                        key={asset.id}
                        asset={asset}
                        selected={asset.id === selectedAsset?.id}
                        focused={asset.id === focusAssetId}
                        onClick={() => {
                          clearOrderFeedback();
                          setSelectedId(asset.id);
                        }}
                        onFocusName={() => toggleAssetFocus(asset.id)}
                      />
                    ))}
                    {filteredAssets.length === 0 ? (
                      <div className={styles.assetEmpty}>
                        <strong>未找到匹配标的</strong>
                        <span>试试更短的关键词，或切换股票 / 期货。</span>
                        <button onClick={() => setAssetQuery("")}>清除搜索</button>
                      </div>
                    ) : null}
                  </div>
                </OffsetScroll>

                {/* 关键数据网格 */}
                <section className={styles.metricsGrid}>
                  <MetricCell
                    label="今开"
                    value={formatPrice(
                      pickNumber(selectedAsset.sessionOpen, selectedAsset.previousClose),
                    )}
                    tone={toneClass(
                      pickNumber(selectedAsset.sessionOpen, selectedAsset.previousClose) -
                        selectedAsset.previousClose,
                      styles,
                    )}
                  />
                  <MetricCell
                    label="最高"
                    value={formatPrice(
                      pickNumber(selectedAsset.sessionHigh, selectedAsset.price),
                    )}
                    tone={styles.up}
                  />
                  <MetricCell
                    label="最低"
                    value={formatPrice(
                      pickNumber(selectedAsset.sessionLow, selectedAsset.price),
                    )}
                    tone={styles.down}
                  />
                  <MetricCell
                    label="昨收"
                    value={formatPrice(selectedAsset.previousClose)}
                  />
                  <MetricCell
                    label="市场深度"
                    value={formatMoney(
                      Number.isFinite(selectedAsset.depthNotional)
                        ? selectedAsset.depthNotional
                        : 0,
                    )}
                  />
                  <MetricCell label="成交量" value={formatVolume(selectedAsset.volume)} />
                  {/* 契约 §九 v1.3：总股本与市值（游戏化近似口径，不对应真实财务）。
                      v0.5.4 缺陷①：`shares` 以前**从没写进快照**（ExchangeSnapshotWriter 里
                      0 命中）⇒ 这里一直显示 "-"（玩家反馈"看不到总股本"）。现在由快照下发，
                      并按 A 股习惯用「亿股 / 万股」显示（>1e8 用亿）。 */}
                  <MetricCell
                    label="总股本"
                    value={formatShares(selectedAsset.shares)}
                    /* 悬停提示：最近一条股本事件公告（增发 / 回购注销）+ 精确股数。
                       只加 title 属性，**不动任何几何 / 配色**，也不加任何按钮。 */
                    title={
                      [
                        capitalActionNotice,
                        // ⚠️ cohtml 不支持 `toLocaleString`（会进 check-cohtml 违规清单），
                        // 因此精确值用整数直接拼接，不做千分位分组。
                        `精确值：${Math.round(numberOf(selectedAsset.shares, 0))} 股`,
                      ]
                        .filter(Boolean)
                        .join(" · ")
                    }
                  />
                  <MetricCell
                    label="总市值"
                    value={formatMoney(assetMarketCap(selectedAsset))}
                  />
                  <MetricCell
                    label="持仓量"
                    value={formatVolume(selectedAsset.openInterest)}
                  />
                  <MetricCell
                    label="波动率"
                    value={formatPercent2(selectedAsset.volatility)}
                  />
                  <MetricCell
                    label={selectedAsset.kind === "futures" ? "到期日" : "乘数"}
                    value={
                      selectedAsset.kind === "futures"
                        ? `第 ${selectedAsset.expiryDay} 天（${selectedAsset.daysToExpiry}D）`
                        : formatDecimal(selectedAsset.multiplier)
                    }
                  />
                </section>

                {/* 关键数据网格下方空白：爆仓数据 */}
                <LiquidationPanel stats={snapshot.liquidations} />

                <UnlockNotice asset={selectedAsset} />
              </ScrollArea>
              </div>
            </div>

            {/* ---------- 中栏（弹性，约 1120px）：大字价格 + 盘口 + 周期 + 蜡烛图 ----------
                整列用 OffsetScroll 包裹：K 线保持 620px、市民持仓分布保持 340px，
                两者都**不再被挤压**；当屏幕高度不够（1920×1080 / 1600×900）时整列可拖动滚动，
                而不是把这两块压扁（玩家反馈的正是这个）。滚动条是同一套 OffsetScroll（可拖、可点轨道）。 */}
            <div className={styles.colCenter} ref={centerHostRef}>
              <OffsetScroll
                maxHeight={centerHeight > 0 ? centerHeight : MEASURED_VIEW_FALLBACK_HEIGHT}
                viewportRef={centerViewportRef}
              >
                <div className={styles.centerStack}>
              {/* 集合竞价条（设计 §五 ① / ②）：在**盘口上方**显示
                  「集合竞价（可撤单）剩余 X 分钟」+ 虚拟撮合价 / 虚拟成交量 / 未匹配量。
                  阶段与剩余分钟全部来自 C# 快照，界面不自己按时间推算。 */}
              <AuctionStrip
                phase={snapshot.auctionPhase}
                phaseLabel={snapshot.auctionPhaseLabel}
                remainingMinutes={snapshot.auctionRemainingMinutes}
                virtualPrice={snapshot.auctionVirtualPrice}
                virtualVolume={snapshot.auctionVirtualVolume}
                unmatchedVolume={snapshot.auctionUnmatchedVolume}
                imbalance={snapshot.auctionImbalance}
                overnightCount={snapshot.overnightOrderCount}
                previousClose={selectedAsset?.previousClose}
                symbol={selectedAsset?.symbol}
                // 契约 §八 v1.3：时钟三态直接下发，竞价条不再靠 auctionPhase===0 猜。
                clockReady={snapshot.clockReady}
                clockInferred={snapshot.clockInferred}
                clockUnavailableReason={snapshot.clockUnavailableReason}
                // v0.5.5：`tradingSessionState` 不再传 —— 周末休市分支已删除，
                // 竞价条只按 clockReady + phase 判三态（时钟不可用 / 非交易时段 / 竞价中）。
                nextOpen={snapshot.tradingSessionNextOpen}
              />
              <section className={styles.quoteBlock}>
                <div className={styles.quoteTop}>
                  <div className={styles.quoteIdentity}>
                    <span className={styles.quoteName}>{selectedAsset.displayName}</span>
                    <span className={styles.quoteSymbol}>{selectedAsset.symbol}</span>
                    {selectedAsset.kind === "futures" && (
                      <span className={styles.quoteTag}>
                        {translate("FinanceExchange.UI.Expiry", "到期")}{" "}
                        {selectedAsset.daysToExpiry}D
                      </span>
                    )}
                    {assetDelisted && (
                      <span className={styles.quoteTag}>
                        {translate("FinanceExchange.UI.Delisted", "已退市")}
                      </span>
                    )}
                    {assetLocked && <span className={styles.quoteTag}>未解锁</span>}
                    {/* 新股上市（v0.5.5）：上市初期前 5 个游戏日不设涨跌幅。
                        文案只读快照下发的剩余天数，界面不自己推"第几天"。 */}
                    {listingNoLimitDays > 0 && (
                      <span
                        className={styles.quoteTagNew}
                        title={translate(
                          "FinanceExchange.UI.NewListingNoLimitHint",
                          "新股上市初期不设涨跌幅限制（参照 A 股创业板/科创板：上市后前 5 个交易日）。到期后恢复正常涨跌幅（ST 则 ±5%）。",
                        )}
                      >
                        {`新股（剩余 ${listingNoLimitDays} 日不限涨跌幅）`}
                      </span>
                    )}
                    {/* 限售股（股权冻结）：控股股东/发行商 30 日、其他原始股东 15 日，
                        限售期内**任何人**都卖不掉这部分股本（它不在任何人的持仓里）。 */}
                    {restrictedShares > 0 && (
                      <span
                        className={styles.quoteTagNew}
                        title={[
                          `自由流通 ${formatShares(freeFloatShares)}（换手率分母）`,
                          listingNotice,
                          capitalActionNotice,
                        ]
                          .filter(Boolean)
                          .join(" · ")}
                      >
                        {`限售股 ${formatShares(restrictedShares)} / 占比 ${formatPercent2(
                          restrictedPercent,
                        )}（${
                          restrictedReleaseDay >= 0
                            ? `解除日：第 ${restrictedReleaseDay} 天`
                            : "已全部解禁"
                        }）`}
                      </span>
                    )}
                  </div>
                  <div className={styles.quoteStats}>
                    <QuoteStat
                      label={translate("FinanceExchange.UI.Liquidity", "流动性")}
                      value={formatPercent2(snapshot.liquidity * 100)}
                    />
                    <QuoteStat
                      label={translate("FinanceExchange.UI.CitizenFinance", "全民金融")}
                      value={formatPercent2(snapshot.citizenParticipation * 100)}
                    />
                    <QuoteStat
                      label={translate("FinanceExchange.UI.CurrentImpact", "当前冲击")}
                      value={formatPercent2(
                        Number.isFinite(selectedAsset.impactPercent)
                          ? selectedAsset.impactPercent
                          : 0,
                      )}
                      toneClass={impactToneClass(
                        Number.isFinite(selectedAsset.impactPercent)
                          ? selectedAsset.impactPercent
                          : 0,
                        styles,
                      )}
                    />
                    <QuoteStat
                      label={translate("FinanceExchange.UI.Buildings", "交易中心")}
                      value={snapshot.officeBuildingCount.toString()}
                    />
                  </div>
                </div>

                <div className={styles.bigPriceRow}>
                  <div
                    className={`${styles.bigPrice} ${toneClass(selectedAsset.change, styles)}`}
                  >
                    {formatPrice(selectedAsset.price)}
                  </div>
                  <div
                    className={`${styles.bigChange} ${toneClass(selectedAsset.change, styles)}`}
                  >
                    {formatSigned(selectedAsset.change)}
                    <span className={styles.bigChangePct}>
                      {formatPercent(selectedAsset.changePercent)}
                    </span>
                  </div>
                </div>

                {/* 涨跌停封单（`docs/SEALED-ORDER-DESIGN.md` §四）：盘口**顶部一行**，
                    只在涨停 / 跌停时给出「封单 X 万股 / Y 亿元（市民 a% · 玩家 b%）」，
                    其余情况显示「—」（设计明确要求不显示 0，避免误读）。 */}
                <SealedOrderStrip
                  price={selectedAsset.price}
                  limitUp={selectedAsset.dailyLimitUp}
                  limitDown={selectedAsset.dailyLimitDown}
                  priceLimitPercent={selectedAsset.priceLimitPercent}
                  sealedBuyVolume={selectedAsset.sealedBuyVolume}
                  sealedSellVolume={selectedAsset.sealedSellVolume}
                  sealedBuyCitizenPercent={selectedAsset.sealedBuyCitizenPercent}
                  sealedSellCitizenPercent={selectedAsset.sealedSellCitizenPercent}
                  playerSealedOrders={selectedSealedRows}
                  onCancelSealed={cancelSealed}
                />

                {/* 买一 / 卖一盘口（只有一档真实数据，不编造档位） */}
                <div className={styles.bookPanel}>
                  <div className={`${styles.bookRow} ${styles.bookAsk}`}>
                    <span className={styles.bookLevel}>卖一</span>
                    <strong className={styles.bookPrice}>
                      {formatPrice(selectedAsset.ask)}
                    </strong>
                  </div>
                  <div className={`${styles.bookRow} ${styles.bookBid}`}>
                    <span className={styles.bookLevel}>买一</span>
                    <strong className={styles.bookPrice}>
                      {formatPrice(selectedAsset.bid)}
                    </strong>
                  </div>
                  {/* 盘口下方补一行「总股本」（v0.5.4 缺陷①）：买一/卖一只有价格，
                      "这只票一共有多少股"必须能在盘口旁边直接看到。 */}
                  <div className={styles.bookRow}>
                    <span className={styles.bookLevel}>总股本</span>
                    <strong className={styles.bookPrice}>
                      {formatShares(selectedAsset.shares)}
                    </strong>
                  </div>
                </div>
              </section>

              <div className={styles.periodBar}>
                {PERIODS.map((item) => (
                  <button
                    key={item.id}
                    className={`${styles.periodButton} ${
                      item.id === period ? styles.periodActive : ""
                    }`}
                    onClick={() => setPeriod(item.id)}
                  >
                    {item.label}
                  </button>
                ))}
                <span className={styles.periodNote}>
                  {periodSpanText} · 显示最近 {chartBars.length} 根
                </span>
              </div>

              <section className={styles.chartSection}>
                <CandleChart
                  bars={chartBars}
                  daily={activePeriod.minutes >= MINUTES_PER_DAY}
                  lineMode={activePeriod.minutes === 0}
                  periodLabel={activePeriod.label}
                  // 当日涨跌（现价 vs 昨收）直接取快照已有的 change / price /
                  // previousClose / changePercent，不新增任何快照键。
                  direction={dayTrend(selectedAsset)}
                />
              </section>

              {/* 蜡烛图下方空白：市民持仓分布（降序、两列、条形图）。
                  点击分布里的**标的名**同样切到持仓页并聚焦该标的。 */}
              <CitizenDistribution
                assets={snapshot.assets}
                focusAssetId={focusAssetId}
                onFocusAsset={toggleAssetFocus}
              />
                </div>
              </OffsetScroll>
            </div>

            {/* ---------- 右栏（800px）：标签栏 + 标签内容 ---------- */}
            <div className={styles.colRight}>
              <nav className={styles.tabNavigator}>
                <div className={styles.tabGroups}>
                  {TAB_GROUPS.map((group) => {
                    const active = group.tabs.indexOf(tab) >= 0;
                    return (
                      <button
                        key={group.id}
                        className={`${styles.tabGroupButton} ${active ? styles.tabGroupActive : ""}`}
                        onClick={() => {
                          if (!active) {
                            setTab(group.tabs[0]);
                          }
                        }}
                      >
                        {group.label}
                      </button>
                    );
                  })}
                </div>
                <div className={styles.tabBar}>
                  {TAB_GROUPS.find((group) => group.tabs.indexOf(tab) >= 0)?.tabs.map((tabId) => {
                    const badge = tabBadge(
                      tabId,
                      safeLength(snapshot.positions),
                      safeLength(snapshot.fills),
                      safeMarketEvents(snapshot.marketEvents).length,
                      numberOf(snapshot.mergerPendingCount, 0),
                    );
                    return (
                      <button
                        key={tabId}
                        className={`${styles.tabBarButton} ${tabId === tab ? styles.tabBarActive : ""}`}
                        onClick={() => setTab(tabId)}
                      >
                        {tabLabel(tabId, translate)}
                        {badge !== null && <span className={styles.tabBadge}>{badge}</span>}
                      </button>
                    );
                  })}
                </div>
              </nav>

              {/*
                右栏标签内容：与左侧标的栏、市民持仓分布**同一个** OffsetScroll
                （拖动滑块为主路径 / 点击轨道定位 / ▲▼ 翻页 / 滚轮附加；止位与自适应统一）。
                旧实现用的 ScrollArea 的轨道与滑块同样是**纯装饰**（没有任何拖动处理器），
                只能靠原生 overflow-y 的滚轮与两个小箭头 —— 与「市民持仓分布拖不动」是同一类缺陷。
                外层 .tabBody 继续负责铺满右栏（保持原来的底色与观感），
                内层 OffsetScroll 的可视高度由右栏实测可用高度给出（不写死常量）。
              */}
              <div className={styles.tabBody} ref={tabBodyHostRef}>
                {/* key={tab}：切页签时让 OffsetScroll 重新挂载 → 立刻量一次新内容高度，
                    否则 500ms 轮询前会沿用上一个页签的内容高度（表现为新页签内容被裁、且暂时不出滚动条）。 */}
                <OffsetScroll
                  key={tab}
                  maxHeight={tabBodyHeight > 0 ? tabBodyHeight : MEASURED_VIEW_FALLBACK_HEIGHT}
                  viewportRef={tabBodyViewportRef}
                >
                  {advancedGuide ? <AdvancedFeatureGuide content={advancedGuide} /> : null}
                  {tab === "positions" && (
                    <PositionsTable
                      positions={positionsWithFinance}
                      focusAssetId={focusAssetId}
                      focusAsset={focusAsset}
                      onFocusAsset={toggleAssetFocus}
                      onClearFocus={() => setFocusAssetId("")}
                      onClose={openCloseDialog}
                      onCloseAuction={submitCloseAuction}
                      auctionAcceptsOrders={auctionAcceptsOrders}
                      auctionBlockReason={auctionBlockReason}
                      auctionOvernight={auctionOvernightNow}
                      blockHolder={blockHolderView}
                    />
                  )}
                {tab === "orders" && (
                  // 挂单（AUCTION-OVERNIGHT-DESIGN.md §五 ③ / ④）：
                  // 集合竞价挂单 + 隔夜挂单**单独一栏**；每笔显示可否撤，玩家的单带撤单按钮。
                  // 其后接**涨跌停封单（我的）**一栏（A 股：封单随时可撤，09:20–09:30 除外）。
                  <div
                    style={{
                      display: "flex",
                      flexDirection: "column",
                      flex: "0 0 auto",
                      gap: 14,
                      width: "100%",
                      boxSizing: "border-box",
                    }}
                  >
                    <AuctionOrdersPanel
                      rows={snapshot.auctionOrders}
                      phaseLabel={snapshot.auctionPhaseLabel}
                      onCancel={cancelAuction}
                    />
                    <SealedOrdersPanel
                      rows={playerSealedRows}
                      phaseLabel={snapshot.auctionPhaseLabel}
                      onCancel={cancelSealed}
                    />
                  </div>
                )}
                {tab === "fills" && (
                  <FillsTable
                    fills={snapshot.fills}
                    focusSymbol={focusAsset ? focusAsset.symbol : ""}
                    onFocusSymbol={focusAssetBySymbol}
                  />
                )}
                {tab === "account" && (
                  <div className={styles.tabPanel}>
                    <AccountSummary
                      account={accountWithFinance}
                      benchmarkReturn={benchmarkReturn}
                      exchangeReserve={snapshot.exchangeReserve ?? 0}
                      tradingFeePercent={tradingFeePercent}
                      translate={translate}
                      onCloseAll={() => setCloseAllConfirm(true)}
                    />
                    <FeeSettings
                      citizenFeePercent={citizenFeePercent}
                      translate={translate}
                      onSetCitizenFee={(percent) => setCitizenFee(percent)}
                    />
                    <section className={styles.tabSection}>
                      <div className={styles.sectionTitle}>
                        {translate("FinanceExchange.UI.MarketStatus", "市场状态")}
                      </div>
                      {/* 交易时段状态条（契约 §八）。
                          ⚠️ 如实口径：这里的"星期"由游戏日历映射导出（游戏本身不模拟"星期"
                          这个社会概念），周期固定 7 天，与现实日历、节假日无关；
                          且年月进位（闰年）会让某年"第 1 天"的星期偏移 —— 确定性行为，不是 bug。 */}
                      {/* 时钟绑定状态（契约 §八 v1.3）：**可诊断**，不再只写"暂不生效"。
                          · 已连接 ⇒ `游戏时钟已连接（来源）· 周一 10:00 · 交易中（至 11:30）`
                          · 推算值 ⇒ 同一行里写明「时钟为推算值」（不允许静默）
                          · 不可用 ⇒ `时钟不可用：<原因>`（原因来自 C# 快照，不是界面编的） */}
                      {(snapshot.clockStatus || "").length > 0 ? (
                        <div className={styles.statusText}>{snapshot.clockStatus}</div>
                      ) : snapshot.clockReady === false ? (
                        <div className={styles.statusText}>
                          {"时钟不可用：" +
                            ((snapshot.clockUnavailableReason || "").length > 0
                              ? snapshot.clockUnavailableReason
                              : "尚未推入游戏时钟")}
                        </div>
                      ) : null}
                      {(snapshot.tradingSessionLabel || "").length > 0 ? (
                        <div className={styles.statusText}>
                          {`${snapshot.tradingSessionLabel}${
                            (snapshot.tradingSessionNextOpen || "").length > 0
                              ? translate("FinanceExchange.UI.NextOpen", "，下一次开盘 ")
                                + snapshot.tradingSessionNextOpen
                              : ""
                          }`}
                        </div>
                      ) : null}
                      {/* 熔断（数据接入审计 0.5.5 §5-R1）：主模组熔断会拦**所有**下单，
                          但过去主面板一个消费者都没有（玩家只在下单时吃到英文拒单串）。
                          这里把主模组自己的 `marketHalted / haltReason` 显示出来；
                          附加模组的面板另按"主模组 / 监管任一为真"显示（两套熔断互通）。
                          未熔断 ⇒ 整行不渲染，不新增任何样式类。 */}
                      {snapshot.marketHalted === true ? (
                        <div className={styles.statusText}>
                          {translate("FinanceExchange.UI.MarketHalted", "熔断中（主模组）：")
                            + ((snapshot.haltReason || "").length > 0
                              ? snapshot.haltReason
                              : translate("FinanceExchange.UI.HaltNoReason", "未给出原因"))}
                        </div>
                      ) : null}
                      {/* 夜盘（21:00–02:30）：**只有期货能成交**。不解释的话，玩家会看到
                          "已开市"却怎么都下不进股票单，只能当成 bug。文案复用本区块既有的
                          statusText 行，不新增样式类、不动布局几何。 */}
                      {snapshot.nightSession === true ? (
                        <div className={styles.statusText}>
                          {translate("FinanceExchange.UI.NightSession", "夜盘（仅期货可交易）")}
                        </div>
                      ) : null}
                      {/* 市民 / 机构资金池（真实资金池改造 A 的 13 个 citizenCash* /
                          citizenAssets* 键）：**只有真的启用时才显示** ——
                          `citizenCashEngaged !== true`（旧存档 / 未注资）⇒ 整行不渲染，
                          绝不把"未启用"显示成 0/0/0 的假数据。
                          三者同源不重算：现金 = citizenCashTotal，持仓 = citizenHoldingsValueTotal，
                          总资产 = citizenAssetsTotal（= 现金 + 持仓，C# 侧已算好）。 */}
                      {snapshot.citizenCashEngaged === true ? (
                        <div className={styles.statusText}>
                          {translate("FinanceExchange.UI.CitizenCashPool", "市民/机构资金池：现金 ")
                            + formatMoney(numberOf(snapshot.citizenCashTotal, 0))
                            + translate("FinanceExchange.UI.CitizenCashHoldings", " · 持仓 ")
                            + formatMoney(numberOf(snapshot.citizenHoldingsValueTotal, 0))
                            + translate("FinanceExchange.UI.CitizenCashAssets", " · 总资产 ")
                            + formatMoney(numberOf(snapshot.citizenAssetsTotal, 0))}
                        </div>
                      ) : null}
                      {/* 切换按钮已按要求移到**附加模组**的「金融监管 → 监管」页
                          （唯一事实来源仍是主模组设置；附加模组经桥接调用同一个写入口）。
                          这里只保留只读状态行，玩家仍能一眼看到当前是否可交易。 */}
                      <div className={styles.statusText}>
                        {displayStatusMessage(snapshot.statusMessage) ||
                          translate("FinanceExchange.UI.Waiting", "等待市场数据")}
                      </div>
                    </section>
                  </div>
                )}
                {tab === "exchange" && (
                  <div className={styles.tabPanel}>

                    {/* 并购审批已挪到「金融监管」面板：这里不再渲染 */}

                    <BuildingCenterBlock
                      data={buildingCenter as BuildingCenterView | null}
                      onRescan={() => buildingCenterRescan()}
                    />
                    {/* 交割日区块放在页首：倒计时/预警是玩家要留意的常态信息，首屏可见。
                        旧版快照没有这 6 个字段时 hasSettlementFields=false ⇒ 整块不渲染（优雅降级）。 */}
                    {hasSettlementFields(snapshot) && (
                      <SettlementPanel
                        enabled={snapshot.settlementEnabled === true}
                        daysUntilNext={numberOf(snapshot.settlementDaysUntilNext, -1)}
                        estimateCount={numberOf(snapshot.settlementEstimateCount, 0)}
                        estimateNotional={numberOf(snapshot.settlementEstimateNotional, 0)}
                        pendingCount={numberOf(snapshot.settlementPendingCount, 0)}
                        records={safeSettlementRecords(snapshot.settlementRecords)}
                      />
                    )}
                    <ExchangeProgressPanel
                      exchange={snapshot.exchange}
                      translate={translate}
                    />
                    {/* 政策评估（第一批 ②）：契约 B 的 ext 区，老版本快照没有 ext ⇒ 空数组 ⇒ 显示引导文案。 */}
                    <PolicyImpactPanel rows={snapshot.ext?.policyImpact} />
                    {/* 持仓集中度（第一批 ④）：数据早就在 assets[] 里，界面只是排序展示前 N。 */}
                    <ConcentrationPanel assets={snapshot.assets} />
                    {/* 机构账本（T-20261106-006）：institutions[] 一直有下发，界面此前零渲染。 */}
                    <InstitutionsPanel rows={snapshot.institutions} />
                    {/* 公司行动提议（第一批 ③ 收敛版）：只对自己持有的股票，闸门全在 C# 里。 */}
                    <CapitalActionPanel
                      positions={positionsWithFinance}
                      assets={snapshot.assets}
                      status={snapshot.ext?.lastCapitalActionStatus}
                    />
                    {/* 最近分红（第二批 ⑥）：每股股息 + 除权前后价 + 我到账，玩家能自己验算。 */}
                    <DividendPanel rows={snapshot.ext?.dividends} />
                    {/* 并购套利（第二批 ⑦）：要约价 → 报价的折价，必须写明这是风险报酬而非白捡。 */}
                    <MergerArbitragePanel rows={snapshot.ext?.mergerArbitrage} />
                  </div>
                )}
                {tab === "bond" && (
                  // 城投债（纯债）在上、可转债（债+股）在下：同一页签里比较"持债还是持转债"，
                  // 这也是 CONVERTIBLE-BOND-DESIGN.md §七 的口径（做子页签，不新开页签）。
                  <div style={{ display: "flex", flexDirection: "column", gap: 10 }}>
                  {hasBondFields(snapshot) ? (
                    <BondPanel
                      active={(snapshot.cityBond as CityBondView).active === true}
                      issueTotal={numberOf((snapshot.cityBond as CityBondView).issueTotal, 0)}
                      playerHolding={numberOf((snapshot.cityBond as CityBondView).playerHolding, 0)}
                      couponPercent={numberOf((snapshot.cityBond as CityBondView).couponPercent, 0)}
                      issueDay={numberOf((snapshot.cityBond as CityBondView).issueDay, -1)}
                      maturityDay={numberOf((snapshot.cityBond as CityBondView).maturityDay, -1)}
                      pricePercent={numberOf(snapshot.bondPricePercent, 0)}
                      yieldPercent={numberOf(snapshot.bondYieldPercent, 0)}
                      daysToMaturity={numberOf(snapshot.bondDaysToMaturity, -1)}
                      issueCap={numberOf(snapshot.bondIssueCap, 0)}
                      citizenHolding={(snapshot.cityBond as CityBondView).citizenHolding ?? 0}
                      citizenCouponPaid={(snapshot.cityBond as CityBondView).citizenCouponPaid ?? 0}
                      citizenFlow={snapshot.bondCitizenFlow ?? 0}
                      revision={snapshot.revision}
                      lastStatus={snapshot.lastBondOperationStatus}
                      lastAmount={snapshot.lastBondOperationAmount}
                      onIssue={(amount) => bondIssue(amount)}
                      onBuy={(amount) => bondBuy(amount)}
                      onSell={(amount) => bondSell(amount)}
                    />
                  ) : (
                    <div className={styles.tabPanel}>
                      <div className={styles.emptyState}>债券数据暂不可用（旧版数据）</div>
                    </div>
                  )}
                  {/* 可转债（玩法 E）：数据走 ext.convertibleBonds；空数组时给"正股有 20 日 K 后可买入"引导。 */}
                  <ConvertibleBondPanel
                    rows={snapshot.ext?.convertibleBonds}
                    availableCash={numberOf(snapshot.account?.cash, 0)}
                    onBuy={(assetId, faceValue) => buyConvertibleBond(assetId, faceValue)}
                    onConvert={(assetId, faceValue) => convertBond(assetId, faceValue)}
                  />
                  </div>
                )}
                {tab === "ipo" && (
                  // 打新（一级市场）：数据在契约 B 的 ext.ipo（**一个数组两种行**：
                  // ipoSigns === 0 是招股、> 0 是我的申购，界面自己过滤成两张表）。
                  // 超购倍数 / 中签率 / 破发风险 / 预计首日 / 剩余天数全部由 C# IpoRules 算好，界面只显示。
                  // 盈亏是纯算术（现价 − 发行价）× 中签股数，现价从 assets 里查（查不到就不显示）。
                  <IpoPanel
                    rows={snapshot.ext?.ipo}
                    availableCash={numberOf(snapshot.account?.cash, 0)}
                    priceOf={ipoPriceOf}
                    onSubscribe={(assetId, shareCount) => subscribeIpo(assetId, shareCount)}
                  />
                )}
                {tab === "fund" && (
                  // 基金经理（轻量版）：数据在契约 B 的 ext.funds（4 个元信息键 + 每只基金一行）。
                  // 净值 / 费用 / 盈亏全部由 C# FundRules 算好，界面只显示不复算；
                  // 所有操作走单字符串打包触发器（布尔写 0/1），不向 Cohtml 传裸布尔。
                  <FundPanel
                    rows={snapshot.ext?.funds}
                    level={numberOf(snapshot.exchange?.level, 0)}
                    unlocked={
                      numberOf(snapshot.exchange?.level, 0) >=
                      numberOf(snapshot.ext?.fundUnlockLevel, 3)
                    }
                    unlockLevel={numberOf(snapshot.ext?.fundUnlockLevel, 3)}
                    limit={numberOf(snapshot.ext?.fundLimit, 3)}
                    poolAvailable={numberOf(snapshot.ext?.fundPoolAvailable, 0) !== 0}
                    availableCash={numberOf(snapshot.account?.cash, 0)}
                    onCreate={(name, strategy, seed, mgmtPercent) =>
                      createFund(name, strategy, seed, mgmtPercent)
                    }
                    onSubscribe={(fundId, amount) => subscribeFund(fundId, amount)}
                    onRedeem={(fundId, amount) => redeemFund(fundId, amount)}
                    onToggleOpen={(fundId, open) => setFundOpen(fundId, open)}
                    onClose={(fundId) => closeFund(fundId)}
                    onReplayGuide={replayFundGuide}
                  />
                )}
                {tab === "backstop" && (
                  // 城市托底基金（真实持仓）：数据在 ext.backstop*。
                  // 金额 / 盈亏 / 持仓占比全部由 C# 算好；保存计划走单字符串触发器，
                  // 参数含义与 C# BackstopFundRules 的区间校验逐项一致。
                  <BackstopPanel
                    ext={snapshot.ext}
                    onSavePlan={(enabled, triggerPercent, dailyBuyBudget, maxHoldingPercent, takeProfitPercent, dailySellBudget) =>
                      setBackstopPlan(
                        enabled,
                        triggerPercent,
                        dailyBuyBudget,
                        maxHoldingPercent,
                        takeProfitPercent,
                        dailySellBudget,
                      )
                    }
                  />
                )}
                {tab === "toolbox" && (
                  // 进阶（第二批玩法 B/C/D，A 见「席位」页签）：四件事都是"仓位大了以后怎么办"。
                  // 全部数据走契约 B 的 ext.sellPlans / ext.blockTrades / ext.dip，
                  // 折价率 / 预计天数 / 均价 / 跳过原因一律直读 C#，界面只做纯算术与展示。
                  <div style={{ display: "flex", flexDirection: "column", gap: 10 }}>
                    <SellPlansPanel
                      plans={snapshot.ext?.sellPlans}
                      onSet={(assetId, targetShares, dayCapPercent) =>
                        setSellPlan(assetId, targetShares, dayCapPercent)
                      }
                      onCancel={(assetId) => cancelSellPlan(assetId)}
                    />
                    <BlockTradesPanel
                      rows={snapshot.ext?.blockTrades}
                      onAccept={(assetId) => acceptBlockTrade(assetId)}
                    />
                    <DipPlanPanel
                      dip={snapshot.ext?.dip}
                      onSet={(assetId, amountPerCycle, mode) => setDipPlan(assetId, amountPerCycle, mode)}
                    />
                  </div>
                )}
                {tab === "director" && (
                  // 董事席位（玩法 A）：数据在契约 B 的 ext.directorSeats。
                  // 阈值 / 配额 / 冷却全部由 C# DirectorSeatRules 算好，界面只显示。
                  // 已持天数 = currentDay − seatDay（纯算术，不新增快照键）。
                  <DirectorSeatPanel
                    seats={snapshot.ext?.directorSeats}
                    assets={snapshot.assets}
                    thresholdPercent={numberOf(snapshot.blockHolderThresholdPercent, 5)}
                    // 「今天」只认 ext.currentDay（C# 的 CurrentDayIndex 镜像）。
                    // 旧快照没有这个键 ⇒ 0 ⇒ 面板降级成绝对日，绝不拿 0 去减日期。
                    currentDay={numberOf(snapshot.ext?.currentDay, 0)}
                  />
                )}
                {tab === "earnings" && (
                  // 季度财报（0.7.0 之后的新玩法）：数据在契约 B 的 ext.earnings / ext.earningsGuidance。
                  // 超预期 / P/E / 估值锚全部由 C# EarningsRules 算好，界面只显示不复算。
                  <EarningsPanel
                    records={snapshot.ext?.earnings}
                    guidance={snapshot.ext?.earningsGuidance}
                  />
                )}
                {tab === "leaderboard" && (
                  <LeaderboardPanel
                    enabled={snapshot.leaderboardEnabled === true}
                    keepDays={numberOf(snapshot.leaderboardKeepDays, 10)}
                    changePercent={numberOf(snapshot.leaderboardChangePercent, 7)}
                    turnoverPercent={numberOf(snapshot.leaderboardTurnoverPercent, 20)}
                    rows={Array.isArray(snapshot.leaderboard) ? snapshot.leaderboard : []}
                  />
                )}
                {tab === "events" && (
                  <MarketEventPanel
                    mode={snapshot.marketEventMode}
                    events={safeMarketEvents(snapshot.marketEvents)}
                    options={safeMarketEventOptions(snapshot.marketEventOptions)}
                    assets={snapshot.assets}
                    onSetMode={(mode) => setMarketEventMode(mode)}
                    onTrigger={(eventId, targetAssetId) =>
                      triggerMarketEvent(eventId, targetAssetId)
                    }
                    onTriggerMarketWide={() => triggerMarketWideEvent()}
                  />
                )}
                {tab === "factors" && <FactorsGrid factors={snapshot.factors} />}
                </OffsetScroll>
              </div>
            </div>
          </div>
          {/* 3. 下单区：横跨全宽的单行紧凑排布，flex:none 永远可见 */}
          <div className={styles.orderBar}>
            <div className={styles.orderMain}>
            <div className={styles.orderControls}>
              <div className={styles.sideSwitch}>
                <button
                  className={side === "long" ? styles.buyActive : ""}
                  onClick={() => {
                    clearOrderFeedback();
                    setSide("long");
                  }}
                >
                  买入·开多
                </button>
                <button
                  className={side === "short" ? styles.sellActive : ""}
                  onClick={() => {
                    clearOrderFeedback();
                    setSide("short");
                  }}
                >
                  卖出·开空
                </button>
              </div>
            </div>

            {/* 数量拖动条：占据下单区中段（原来挤在左侧 124px 字段里，底栏中部留下大片空白）。
                自绘拖动条实现与事件绑定完全不变，只是换了容器位置。
                杠杆条紧随其后（同一列、同一宽度基准），见下方 DragSlider。 */}
            <div className={styles.orderQty}>
              <DragSlider
                value={quantity}
                maximum={maxQuantity}
                /* 下单单位（手）：股票**买入**的步进 = 1 手（100 股），成长板最低 2 手
                   ⇒ 拖动条只能落在整手上（与 C# 闸门同一口径）；卖出允许零股 ⇒ 步进 1。 */
                step={lotApplies ? lotSize : 1}
                valueClass={styles.dragValue}
                /* 滑块/输入仍以**原始股数**为单位（手输「万股」会有歧义），
                   仅在标签里给出「≈ X.XX 万」的换算；标签是左对齐的普通文本，
                   只在 .dragHead 的空白里往右长，不动任何尺寸。 */
                label={
                  isStock && lotSize > 0
                    ? `数量（≈ ${formatSharesCompact(quantity)} · 1 手 = ${lotSize} 股）`
                    : `数量（≈ ${formatSharesCompact(quantity)}）`
                }
                onChange={(next) => {
                  clearOrderFeedback();
                  setQuantity(snapToLot(next));
                }}
              />
              {/* 杠杆拖动条：复用同一个自绘 DragSlider（原生 range 在 cohtml 下无效），
                  位置就在数量条正下方：同一列（.orderQty）、同一宽度基准（轨道都是 flex:1），
                  范围 1x ~ 20x、步进 1x，显示成 2.00x。 */}
              <DragSlider
                label={translate("FinanceExchange.UI.Leverage", "杠杆")}
                value={activeLeverage}
                maximum={leverageMax}
                step={leverageStep}
                valueClass={styles.dragValue}
                formatValue={formatLeverage}
                onChange={(next) => {
                  clearOrderFeedback();
                  // 股票按 0.1 步进（2.8x 这类档位用整数会取不到），期货仍是 1x 步进。
                  const raw = clampNumber(next, LEVERAGE_MIN, leverageMax);
                  setLeverage(
                    leverageStep < 1 ? Math.round(raw * 10) / 10 : Math.round(raw),
                  );
                }}
              />
              {/* 上限说明：区间被收窄时必须说清"为什么拖不过去"，否则玩家以为滑块坏了。 */}
              {isStockKind && leverageMax < LEVERAGE_MAX ? (
                <div className={styles.leverageNote}>
                  {nonMarginable
                    ? "非两融标的，只能 1x 全额买入"
                    : `股票最高 ${leverageMax.toFixed(1)}x（两融口径）· 期货仍可到 ${LEVERAGE_MAX}x`}
                </div>
              ) : null}
              {/* 快捷比例按钮：按最大可买量取整设置。带「数量快捷」前缀，
                  避免和上方的杠杆条混淆。 */}
              <div className={styles.ratioRow}>
                <span className={styles.ratioLabel}>数量快捷</span>
                {[0.25, 0.5, 0.75, 1].map((share) => (
                  <button
                    key={share}
                    className={styles.ratioButton}
                    onClick={() => {
                      clearOrderFeedback();
                      setQuantity(
                        snapToLot(Math.floor(maxQuantity * share)),
                      );
                    }}
                  >
                    {share === 1 ? "最大" : `${Math.round(share * 100)}%`}
                  </button>
                ))}
              </div>
            </div>

            {/* 下单预览用**精确到分**的金额（formatMoneyExact）：这里是玩家按"分"核对的
                地方，缩写会把 `$1,234,567.89` 变成 `$123.46 万`，差 4 位就说不清了。
                预览行允许换行（.previewRow flex-wrap），长数字不会压到邻居。 */}
            <div className={styles.orderConfirm}>
            <div className={styles.orderPreview}>
              <PreviewRow
                label={translate("FinanceExchange.UI.Notional", "合约价值")}
                value={formatMoneyExact(orderNotional)}
              />
              <PreviewRow
                label={translate("FinanceExchange.UI.Margin", "预计保证金")}
                value={formatMoneyExact(requiredMargin)}
              />
              <PreviewRow
                label={translate("FinanceExchange.UI.Fee", "预计费用")}
                value={`${formatMoneyExact(estimatedFee)} · ${formatFeePercent(
                  tradingFeePercent,
                )}`}
              />
              <PreviewRow
                label={translate("FinanceExchange.UI.CitizenFeeRate", "市民费率")}
                value={formatFeePercent(citizenFeePercent)}
              />
              <PreviewRow
                label={translate("FinanceExchange.UI.Available", "可用保证金")}
                value={formatMoneyExact(snapshot.account.availableMargin)}
              />
              <PreviewRow
                label="下单后可用"
                value={formatMoneyExact(remainingMargin)}
                toneClass={remainingMargin < 0 ? styles.supplyExceeded : undefined}
              />
              <PreviewRow
                label="保证金占用"
                value={`${marginUsagePercent.toFixed(1)}%`}
                toneClass={marginUsagePercent >= 90 ? styles.supplyExceeded : undefined}
              />
              <div
                className={`${styles.orderRisk} ${highRisk ? styles.orderRiskHigh : ""}`}
                title="按当前数量、价格、保证金和费用估算，仅供参考"
              >
                {riskMessage}
              </div>
              {/* 预计冲击 + 预计成交价：与 C# 同一平方根冲击律，含 10% 截断 */}
              <PreviewRow
                label={translate("FinanceExchange.UI.EstImpact", "预计冲击")}
                value={
                  selectedAsset && quantity > 0
                    ? `${estimatedImpactPercent >= 0 ? "+" : ""}${estimatedImpactPercent.toFixed(2)}%`
                    : "—"
                }
                toneClass={impactToneClass(estimatedImpactPercent, styles)}
                hint="其中约 35% 为永久影响，大额订单会推动行情"
              />
              <PreviewRow
                label={translate("FinanceExchange.UI.EstFill", "预计成交价")}
                value={
                  selectedAsset && quantity > 0 && estimatedFillPrice > 0
                    ? `${formatPrice(estimatedFillPrice)}（滑点 ${
                        slippagePercent >= 0 ? "+" : ""
                      }${slippagePercent.toFixed(2)}%）`
                    : "—"
                }
                toneClass={impactToneClass(estimatedImpactPercent, styles)}
              />
            </div>

            <div className={styles.orderAction}>
              {/* 总股本硬约束（0.5.5 修复）：下单区常驻「可买 X 股」。
                  文字全部来自快照（availableShares / heldByCitizens / heldByPlayer / shares /
                  restrictedShares），界面不重算；超出可买量时变红，并且提交按钮同步禁用。
                  位置刻意放在按钮列内部（该列本来就是竖排、有剩余高度）⇒ 不会把下单栏撑宽。 */}
              {(shareSupplyApplies || lotSummary.length > 0) && (
                <div
                  className={`${styles.supplyNote} ${
                    buyExceedsSupply || (lotApplies && (!quantityIsWholeLot || !quantityMeetsMinLot))
                      ? styles.supplyExceeded
                      : ""
                  }`}
                  title={submitBlockReason.length > 0 ? submitBlockReason : orderNote}
                >
                  {orderNote}
                </div>
              )}
              <button
                className={`${styles.submitButton} ${
                  side === "long" ? styles.submitBuy : styles.submitSell
                } ${canSubmit ? "" : styles.submitButtonDisabled}`}
                disabled={!canSubmit}
                onClick={submitOrder}
                title={submitBlockReason.length > 0 ? submitBlockReason : lotSummary}
              >
                {side === "long"
                  ? translate("FinanceExchange.UI.OpenLongPosition", "确认开多")
                  : translate("FinanceExchange.UI.OpenShortPosition", "确认开空")}
              </button>

              {/* 集合竞价 / 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md §五）：同一张下单票的第二个出口。
                  点击后**冻结保证金**、不立刻成交；09:30 按开盘价一次性撮合。
                  阶段不接受新单（连续竞价 / 静默 / 未连接时钟）时禁用并在 title 里说明原因。 */}
              <button
                className={`${styles.submitButton} ${
                  canSubmitAuction ? "" : styles.submitButtonDisabled
                }`}
                style={{
                  minHeight: 34,
                  fontSize: 16,
                  fontWeight: 600,
                  background: canSubmitAuction ? "#1a1d1f" : "#15181a",
                  color: canSubmitAuction ? "#e9e6dd" : "#a09b91",
                  border: "1px solid #2a2d2f",
                }}
                disabled={!canSubmitAuction}
                onClick={submitAuctionOrder}
                title={
                  canSubmitAuction
                    ? "以当前价挂入集合竞价队列（冻结保证金，09:30 开盘撮合，09:20 前可撤）"
                    : auctionBlockReason
                }
              >
                {"集合竞价挂单"}
              </button>

              {/* 下单即时反馈：常驻在大按钮正下方 */}
              <div className={styles.orderFeedback}>
                <span
                  className={styles.orderFeedbackDot}
                  style={{ background: FEEDBACK_COLORS[feedback.tone] }}
                />
                <span
                  className={styles.orderFeedbackText}
                  style={{ color: FEEDBACK_COLORS[feedback.tone] }}
                >
                  {feedback.text}
                </span>
              </div>
            </div>
            </div>
            </div>

            {/* 玩法提示：市场冲击说明 */}
            <div className={styles.impactNote}>
              大额买卖会推动行情：冲击与名义金额的平方根成正比，其中 35% 为永久影响，其余随时间回归。
            </div>
          </div>

          {/* ------------------------------------------------------------------
              平仓覆盖层（**绝对定位、不占布局空间**，挂在 `.panel` 这个 fixed 定位包含块内）：
              · 持仓行「平仓」⇒ 拖动条选数量 + 「确认平仓 X 股」/「取消」两步确认；
              · 「资金」页签的「全部平仓」⇒ 先弹确认（写明「将平掉全部持仓」）。
              两者都不改任何既有元素的宽高，表格与聚焦卡片的几何与改动前逐位相同。
              ------------------------------------------------------------------ */}
          {closeTarget ? (
            <ClosePositionDialog
              position={closeTarget}
              quantity={closeQuantity}
              onChange={setCloseQuantity}
              onCancel={() => setCloseTargetId("")}
              onConfirm={confirmClosePosition}
            />
          ) : null}
          {closeAllConfirm ? (
            <CloseAllDialog
              count={snapshot.positions.length}
              onCancel={() => setCloseAllConfirm(false)}
              onConfirm={() => {
                closeAll();
                setCloseAllConfirm(false);
              }}
            />
          ) : null}
          {guideOpen ? (
            <OnboardingGuide step={guideStep} onStep={setGuideStep} onDismiss={dismissOnboarding} />
          ) : null}
          {fundGuideOpen ? (
            <OnboardingGuide
              steps={FUND_ONBOARDING_STEPS}
              step={fundGuideStep}
              onStep={setFundGuideStep}
              onDismiss={dismissFundGuide}
              eyebrow="基金引导"
              finishLabel="去成立基金"
              ariaLabel="基金引导"
            />
          ) : null}
        </Panel>
      </div>
    </div>
  );
};

const PAGE_SCROLL_STEP = 0.8;

const clampRatio = (value: number) => {
  if (!Number.isFinite(value)) {
    return 0;
  }
  return Math.max(0, Math.min(1, value));
};

/**
 * 自绘滚动条容器（cohtml 不支持浏览器原生的滚动条伪元素，因此完全自绘）。
 *
 * 结构：外层 flex 列 → [flex 行: 可滚动内容 flex:1 1 auto + 自绘轨道 flex:none 12px]
 * → [可选提示条 flex:none]。
 * 轨道自带 ▲/▼ 按钮，点击滚动约一屏；滑块高度与位置按
 * clientHeight / scrollHeight、scrollTop / (scrollHeight - clientHeight) 实时计算。
 * **内容未溢出（scrollHeight <= clientHeight）时不渲染整条轨道。**
 * 另外用 600ms 的轮询兜底：cohtml 下 scroll/resize 事件不保证触发。
 */
interface ScrollAreaProps {
  children?: React.ReactNode;
  contentClass?: string;
  hint?: string;
  scrollStep?: number;
}

const ScrollArea = ({ children, contentClass, hint, scrollStep }: ScrollAreaProps) => {
  const hostRef = useRef<any>(null);
  const [view, setView] = useState({ top: 0, client: 0, total: 0 });

  const readScroll = () => {
    const element: any = hostRef.current;
    if (!element) {
      return;
    }
    setView({
      top: element.scrollTop || 0,
      client: element.clientHeight || 0,
      total: element.scrollHeight || 0,
    });
  };

  useEffect(() => {
    let cancelled = false;
    let tries = 0;
    let timer: any = null;

    const attach = () => {
      if (cancelled) {
        return;
      }
      const element: any = hostRef.current;
      if (!element) {
        // ref 可能稍后才挂上（Portal 首帧），重试几次
        tries += 1;
        if (tries < 40) {
          timer = setTimeout(attach, 50);
        }
        return;
      }
      element.addEventListener("scroll", readScroll);
      readScroll();
      timer = setInterval(readScroll, 600);
    };

    attach();
    return () => {
      cancelled = true;
      if (timer) {
        clearTimeout(timer);
        clearInterval(timer);
      }
      const element: any = hostRef.current;
      if (element) {
        element.removeEventListener("scroll", readScroll);
      }
    };
  }, []);

  const overflow = view.total - view.client;
  const scrollable = view.client > 0 && overflow > 4;
  const thumbRatio = scrollable ? view.client / view.total : 1;
  const partial = scrollable ? overflow / view.total : 0;
  const offset = scrollable ? view.top / overflow : 0;

  const step = () => {
    const height = view.client || 320;
    return scrollStep !== undefined ? scrollStep : Math.round(height * PAGE_SCROLL_STEP);
  };

  const scrollBy = (delta: number) => {
    const element: any = hostRef.current;
    if (element) {
      if (typeof element.scrollBy === "function") {
        element.scrollBy(0, delta);
      } else {
        element.scrollTop = (element.scrollTop || 0) + delta;
      }
      readScroll();
    }
  };

  return (
    <div className={styles.scrollHost}>
      <div className={styles.scrollRow}>
        <div className={contentClass || styles.scrollContent} ref={hostRef}>
          {children}
        </div>
        {scrollable && (
          <div className={styles.scrollBar}>
            <button
              className={styles.scrollArrow}
              onClick={() => scrollBy(-step())}
              title="向上滚动"
            >
              ▲
            </button>
            <div className={styles.scrollTrack}>
              <span
                className={styles.scrollThumb}
                style={{
                  height: `${clampRatio(thumbRatio) * (1 - partial) * 100}%`,
                  top: `${clampRatio(offset) * (1 - partial) * 100}%`,
                }}
              />
            </div>
            <button
              className={styles.scrollArrow}
              onClick={() => scrollBy(step())}
              title="向下滚动"
            >
              ▼
            </button>
          </div>
        )}
      </div>
      {hint && scrollable && <div className={styles.scrollHint}>{hint}</div>}
    </div>
  );
};

/* ---------- 标的列表：固定上限高度 + 内部偏移滚动（自绘滚动条） ---------- */

/**
 * 标的列表行高（px）：与 CSS `.assetItem { min-height }` **必须一致**
 * （字体缩放时两处一起改 —— 行高是列表可视高度上限的基准）。
 * 2026-10 字体放大 +25%：38 → 48。
 */
const ASSET_ROW_HEIGHT = 48;

/**
 * 一屏完整显示的标的行数。
 *
 * 缩放前是 19 行（= 14 股票 + 5 期货，一屏全见）。字号 +25% 后行高 48px，
 * 设计视口（2560×1600，左栏可用高度实测 1262px）里还要放下
 * 「标题行 ≈ 95px + 关键数据网格 ≈ 224px + 爆仓数据 ≈ 263px + 说明 ≈ 200px ≈ 782px」，
 * 因此按「左栏不出现外层滚动」重算：
 *     (1262 − 782) ÷ 48 ≈ 10 行  ⇒  10 × 48 = 480px
 * 取 10 行是为了**不把左栏新推到滚动状态**（缩放前左栏在 1600 下不需要滚动）。
 * 需要看的标的更多时，列表自身的滚动条（同一套 OffsetScroll）负责。
 */
const ASSET_VISIBLE_ROWS = 10;

/**
 * 标的列表可视窗口的高度上限（px）= 行高 × 行数 = 48 × 10 = 480px。
 * 这是「现有布局下一屏能完整显示的标的量」：
 *  - 内容不超过它 → 窗口高度 = 内容高度，不留空白、不出滚动条；
 *  - 内容超过它（动态上市的本地公司）→ 窗口高度锁死在这个上限，改为内部偏移滚动。
 * 因此列表永远不会把左栏、进而把面板撑高。
 */
const ASSET_LIST_MAX_HEIGHT = ASSET_ROW_HEIGHT * ASSET_VISIBLE_ROWS;

/**
 * 「量不到布局高度」时的兜底可视高度（px）：市民持仓分布与右栏标签内容**共用这一处**。
 * 正常路径都是轮询量出真实可用高度（见 CitizenDistribution 与 ExchangePanel 里的测量），
 * 兜底只在首帧用一下，所以字体缩放后不需要改它。
 */
const MEASURED_VIEW_FALLBACK_HEIGHT = 285;

/** 滑块最小高度占比：标的极多时也保证滑块能抓住。 */
const SCROLL_MIN_THUMB_RATIO = 0.08;

/** 滚动几何（全部由「内容高度 / 高度上限 / 当前偏移」推导，纯函数，便于离线断言）。 */
interface ScrollGeometry {
  /** 内容总高（px）。 */
  content: number;
  /** 可视窗口高（px）= min(内容, 上限)；内容为 0（尚未测量）时也是 0。 */
  view: number;
  /** 最大偏移 = max(0, 内容 − 可视窗口)。 */
  maxOffset: number;
  /** 是否需要滚动（内容明显超出）。 */
  scrollable: boolean;
  /** **已夹回边界**的偏移（0 ~ maxOffset）：内容变短后不可能留出空白。 */
  offset: number;
  /** 滑块高度占轨道的比例（含最小高度保护）。 */
  thumbRatio: number;
  /** 滑块顶部占轨道的比例；与 thumbRatio 配套，滑块贴底时 top+height 恰好 100%。 */
  thumbTopRatio: number;
}

const buildScrollGeometry = (
  content: number,
  maxHeight: number,
  offset: number,
): ScrollGeometry => {
  const safeContent = Number.isFinite(content) && content > 0 ? content : 0;
  const limit = Number.isFinite(maxHeight) && maxHeight > 0 ? maxHeight : 0;
  const view = limit > 0 ? Math.min(safeContent, limit) : safeContent;
  const maxOffset = Math.max(0, safeContent - view);
  const safeOffset = clampNumber(offset, 0, maxOffset);
  const thumbRatio =
    safeContent > 0 ? clampNumber(view / safeContent, SCROLL_MIN_THUMB_RATIO, 1) : 1;
  const thumbTopRatio = maxOffset > 0 ? (safeOffset / maxOffset) * (1 - thumbRatio) : 0;

  return {
    content: safeContent,
    view,
    maxOffset,
    scrollable: maxOffset > 4,
    offset: safeOffset,
    thumbRatio,
    thumbTopRatio,
  };
};

interface OffsetScrollProps {
  children?: React.ReactNode;
  /** 可视高度上限（px）。低于它时不滚动、高度=内容高度。 */
  maxHeight: number;
  /** 外部 ref：把「可视窗口」元素挂出去，供几何诊断读取真实高度。 */
  viewportRef?: React.MutableRefObject<any>;
}

/**
 * 「固定上限高度 + 内部偏移滚动」的自绘滚动区（标的列表专用）。
 *
 * 为什么这样实现（cohtml 的三个坑）：
 *  1. `-webkit-scrollbar` / `scrollbar-width` / `scrollbar-color` 在本框架一律无效，
 *     所以轨道与滑块完全自绘（复用既有的 .scrollBar / .scrollTrack / .scrollThumb /
 *     .scrollArrow，与右栏、市民分布用的是同一套视觉，不新增风格）；
 *  2. `overflow:hidden` 只做视觉裁剪、**不参与布局**（flex 的 max-content 仍会撑宽祖先），
 *     所以窗口高度用「显式 height = min(内容高度, 上限)」锁死，
 *     内容位移用 `transform: translateY(-offset)`（transform 不影响布局尺寸），
 *     **不依赖 scrollTop**，列表因此不可能撑高/撑宽左栏；
 *  3. 滚动条是列表的**兄弟节点**（不是覆盖层），拖动滑块时指针根本不在行上，
 *     所以滚动与「点击标的名/整行」天然互不干扰。
 *
 * 交互路径（按可靠性排序）：
 *  主路径 = 拖动滑块 / 点击轨道（与已验收的 DragSlider 同一套写法：轨道 onMouseDown 立即
 *  按指针比例定位 → window mousemove 持续跟随 → 轨道 onMouseMove 作为 cohtml 不派发
 *  window 事件时的兜底）；
 *  次路径 = ▲ / ▼ 按钮（点击翻一页）；
 *  附加 = onWheel（只有引擎真的派发 wheel 才生效，不作为唯一交互，也不调用 preventDefault）。
 */
const OffsetScroll = ({ children, maxHeight, viewportRef }: OffsetScrollProps) => {
  const hostRef = useRef<any>(null);
  const contentRef = useRef<any>(null);
  const trackRef = useRef<any>(null);
  const [contentHeight, setContentHeight] = useState(0);
  const [offset, setOffset] = useState(0);
  const [dragging, setDragging] = useState(false);

  const geometry = buildScrollGeometry(contentHeight, maxHeight, offset);

  const attachViewport = (element: any) => {
    hostRef.current = element;
    if (viewportRef) {
      viewportRef.current = element;
    }
  };

  // 内容高度轮询：cohtml 不保证派发 resize/scroll 事件，每 500ms 读一次兜底。
  // 动态上市新增标的（变高）与切换股票/期货（变短）都会被这里发现，随后
  // buildScrollGeometry 自动给出新的滑块比例与夹回后的偏移。
  useEffect(() => {
    let cancelled = false;
    let tries = 0;
    let timer: any = null;

    const read = () => {
      const host: any = hostRef.current;
      // 兜底：万一引擎把 overflow:hidden 当成可编程滚动容器挪走了内容，这里按回 0，
      // 可视段完全由 transform 偏移决定（正常实现下 host.scrollTop 恒为 0）。
      if (host && host.scrollTop) {
        host.scrollTop = 0;
      }
      const content: any = contentRef.current;
      if (!content) {
        return;
      }
      const next = content.offsetHeight || content.scrollHeight || 0;
      setContentHeight((current) => (current === next ? current : next));
    };

    const attach = () => {
      if (cancelled) {
        return;
      }
      if (!contentRef.current) {
        // ref 可能稍后才挂上（Portal 首帧），重试几次
        tries += 1;
        if (tries < 40) {
          timer = setTimeout(attach, 50);
        }
        return;
      }
      read();
      timer = setInterval(read, 500);
    };

    attach();
    return () => {
      cancelled = true;
      if (timer) {
        clearTimeout(timer);
        clearInterval(timer);
      }
    };
  }, []);

  // 内容变短 / 上限变化后，把 state 里的偏移也夹回边界（渲染期已用 geometry.offset 兜底）
  useEffect(() => {
    setOffset((current) => (current === geometry.offset ? current : geometry.offset));
  }, [geometry.offset]);

  const stopDrag = () => setDragging(false);

  /** 指针位置 → 偏移：滑块中心对齐指针，轨道两端恰好对应 0 / 最大偏移（不会拖出界）。 */
  const pickByPointer = (clientY: number) => {
    const track: any = trackRef.current;
    if (!track || typeof track.getBoundingClientRect !== "function") {
      return;
    }
    const rect = track.getBoundingClientRect();
    if (!rect || !rect.height) {
      return;
    }
    const ratio = clampNumber((clientY - rect.top) / rect.height, 0, 1);
    const travel = 1 - geometry.thumbRatio;
    const next =
      travel > 0 ? ((ratio - geometry.thumbRatio / 2) / travel) * geometry.maxOffset : 0;
    setOffset(clampNumber(next, 0, geometry.maxOffset));
  };

  useEffect(() => {
    if (!dragging) {
      return;
    }
    const onMove = (event: any) => {
      if (event && Number.isFinite(event.clientY)) {
        pickByPointer(event.clientY);
      }
    };
    window.addEventListener("mousemove", onMove);
    window.addEventListener("mouseup", stopDrag);
    return () => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", stopDrag);
    };
  }, [dragging, geometry.thumbRatio, geometry.maxOffset]);

  const scrollByPixels = (delta: number) => {
    setOffset(clampNumber(geometry.offset + delta, 0, geometry.maxOffset));
  };

  /** 箭头翻页步长：按可视高度取一页，最小 38px（一行）。 */
  const page = Math.max(38, Math.round((geometry.view || 360) * PAGE_SCROLL_STEP));

  return (
    <div className={styles.offsetHost}>
      <div className={styles.offsetRow}>
        <div
          className={styles.offsetViewport}
          ref={attachViewport}
          style={
            geometry.content > 0
              ? { maxHeight: `${maxHeight}px`, height: `${geometry.view}px` }
              : { maxHeight: `${maxHeight}px` }
          }
          onWheel={(event) => {
            // 附加路径：react-dom 对 wheel 是被动监听，preventDefault 无效也不该调用；
            // 引擎不派发 wheel 时这里静默无事，拖动滑块仍是唯一必需的主路径。
            const delta = event ? event.deltaY : 0;
            if (Number.isFinite(delta) && delta !== 0) {
              scrollByPixels(delta);
            }
          }}
        >
          <div
            className={styles.offsetContent}
            ref={contentRef}
            style={{ transform: `translateY(${-geometry.offset}px)` }}
          >
            {children}
          </div>
        </div>

        {geometry.scrollable && (
          <div className={styles.scrollBar}>
            <button
              className={styles.scrollArrow}
              onClick={() => scrollByPixels(-page)}
              title="向上滚动"
            >
              ▲
            </button>
            <div
              className={styles.scrollTrack}
              ref={trackRef}
              onMouseDown={(event) => {
                setDragging(true);
                pickByPointer(event.clientY);
              }}
              onMouseMove={(event) => {
                if (dragging) {
                  pickByPointer(event.clientY);
                }
              }}
              onMouseUp={stopDrag}
              onMouseLeave={stopDrag}
            >
              <span
                className={styles.scrollThumb}
                style={{
                  height: `${geometry.thumbRatio * 100}%`,
                  top: `${geometry.thumbTopRatio * 100}%`,
                }}
              />
            </div>
            <button
              className={styles.scrollArrow}
              onClick={() => scrollByPixels(page)}
              title="向下滚动"
            >
              ▼
            </button>
          </div>
        )}
      </div>
    </div>
  );
};

interface Candle {
  /** 这根 K 线的起始时刻（游戏分钟）；缺失时为 NaN（旧快照），坐标轴退化为序号。 */
  time: number;
  open: number;
  high: number;
  low: number;
  close: number;
  volume: number;
}

/**
 * 把 C# 的扁平数组解码成蜡烛对象。
 *
 * 一份数据由两个等长数组组成：OHLCV（每根 5 个数）与时刻（每根 1 个数）。
 * 时刻缺失（旧快照 / 其他模组模拟的快照）时用下标兜底，保证图表不崩。
 */
const decodeCandles = (flat: number[] | undefined, times: number[] | undefined): Candle[] => {
  const barCount = Math.floor((flat?.length ?? 0) / 5);
  const bars: Candle[] = [];
  for (let index = 0; index < barCount; index += 1) {
    const base = index * 5;
    const time = times && index < times.length ? times[index] : NaN;
    bars.push({
      time,
      open: flat![base],
      high: flat![base + 1],
      low: flat![base + 2],
      close: flat![base + 3],
      volume: flat![base + 4],
    });
  }

  return bars;
};

/**
 * 按时间桶重采样（真实聚合，不是只截窗口）。
 *
 * 规则与真实行情软件一致：同一时间桶 [k×minutes, (k+1)×minutes) 内的所有原始点
 * 合并成一根 —— 开 = 第一根的开、高 = 最高、低 = 最低、收 = 最后一根的收、量 = 求和。
 * `minutes <= 0`（分时）时原样返回最细粒度的原始点。
 */
const aggregateCandles = (bars: Candle[], minutes: number): Candle[] => {
  if (minutes <= 0 || bars.length === 0) {
    return bars;
  }

  const merged: Candle[] = [];
  let bucket = Number.NaN;
  for (const bar of bars) {
    // 没有时间戳（旧快照）时无法分桶：退回"每个原始点一根"，至少不会把数据画错。
    const index = Number.isFinite(bar.time) ? Math.floor(bar.time / minutes) : Number.NaN;
    const current = merged.length > 0 ? merged[merged.length - 1] : null;
    if (!current || Number.isNaN(index) || index !== bucket) {
      bucket = index;
      merged.push({
        time: Number.isFinite(bar.time) ? (Number.isNaN(index) ? bar.time : index * minutes) : bar.time,
        open: bar.open,
        high: bar.high,
        low: bar.low,
        close: bar.close,
        volume: bar.volume,
      });
      continue;
    }

    current.high = Math.max(current.high, bar.high);
    current.low = Math.min(current.low, bar.low);
    current.close = bar.close;
    current.volume += bar.volume;
  }

  return merged;
};

/** 坐标轴时刻标签：日内显示 HH:MM，日线/周线显示"第 N 日"（相对本窗口首日）。 */
const formatBarTime = (time: number, daily: boolean, firstDay: number): string => {
  if (!Number.isFinite(time)) {
    return "";
  }

  if (daily) {
    const day = Math.floor(time / MINUTES_PER_DAY);
    return `第${Math.max(1, day - firstDay + 1)}日`;
  }

  const minutes = ((time % MINUTES_PER_DAY) + MINUTES_PER_DAY) % MINUTES_PER_DAY;
  const hour = Math.floor(minutes / 60);
  const minute = Math.floor(minutes % 60);
  return `${hour}:${minute < 10 ? "0" : ""}${minute}`;
};

/**
 * 「当日涨跌」方向：+1 涨 / -1 跌 / 0 平。
 *
 * 判定基准 = 现价 vs 昨收（就是 K 线上方显示的涨跌幅正负）。
 * 只用快照**已有**字段，不新增任何快照键：
 *  1) change（= 现价 − 昨收）非 0 ⇒ 直接用它的符号；
 *  2) change 缺失/为 0 时退回 price 与 previousClose 比较；
 *  3) 再退回 changePercent 的符号；
 *  4) 全部无效 / 完全相等 ⇒ 0（横盘）。
 *
 * 注意：这是「整天一个方向」，**不是**逐段按斜率着色 —— 分时线整条线只取一个颜色。
 */
const dayTrend = (asset: {
  price?: number;
  previousClose?: number;
  change?: number;
  changePercent?: number;
}): number => {
  const change = Number(asset.change);
  if (Number.isFinite(change) && change !== 0) {
    return change > 0 ? 1 : -1;
  }
  const price = Number(asset.price);
  const previousClose = Number(asset.previousClose);
  if (
    Number.isFinite(price) &&
    Number.isFinite(previousClose) &&
    previousClose !== 0 &&
    price !== previousClose
  ) {
    return price > previousClose ? 1 : -1;
  }
  const percent = Number(asset.changePercent);
  if (Number.isFinite(percent) && percent !== 0) {
    return percent > 0 ? 1 : -1;
  }
  return 0;
};

/**
 * 蜡烛图（SVG 手绘）。
 *
 * 颜色约定（东方财富 / 中国市场习惯）：**涨 = 红，跌 = 绿**。
 * 每根蜡烛画一个实体矩形（开→收）+ 上下影线，下方是同一窗口的成交量柱。
 * 早期蜡烛可能只有 0~1 根，此时显示占位而不渲染图表。
 *
 * 传入的 `bars` 已由调用方按所选周期**重采样并截窗口**，
 * 因此切换「分时 / 5分 / 日K / 周K」看到的是不同数据，坐标轴时刻也跟着变。
 */
const CandleChart = ({
  bars,
  daily,
  lineMode,
  periodLabel,
  direction,
}: {
  bars: Candle[];
  daily: boolean;
  /** 「分时」用收盘价折线，其余周期用蜡烛。 */
  lineMode: boolean;
  periodLabel: string;
  /**
   * 当日涨跌方向（+1 涨 / -1 跌 / 0 平，见 dayTrend）。
   * 「分时」折线 + 面积用它整体着色：**整条线一个颜色**，不逐段按斜率。
   * 蜡烛图不用它（每根蜡烛本来就按自身 开 vs 收 着色）。
   */
  direction: number;
}) => {
  const barCount = bars.length;

  if (barCount < 2) {
    return (
      <div className={styles.chartPlaceholder}>
        数据积累中：{periodLabel} 至少需要 2 根 K 线（当前 {barCount} 根）
      </div>
    );
  }

  const firstDay = Number.isFinite(bars[0].time) ? Math.floor(bars[0].time / MINUTES_PER_DAY) : 0;

  // 视口尺寸：按容器百分比自适应（preserveAspectRatio="none" 拉伸到护栏大小）。
  const viewWidth = 1000;
  const viewHeight = 400;
  const padLeft = 10;
  const padRight = 84;
  const padTop = 16;
  const axisHeight = 72;
  const priceBottom = viewHeight - padTop - axisHeight;

  /**
   * 底部时间轴标签独占的"底带"。
   *
   * 改前：量柱底边 = viewHeight - padTop = 384，标签基线 = viewHeight - 10 = 390，
   * 19px 字号向上占 16~17 个单位 ⇒ 标签**压在量柱下端**（2560 档最明显）。
   * 改后：把最下面 26 个单位留给标签，量柱整体上移 10 个单位、
   * 最高柱从 58 收到 56（顶边与价格基线留 6 个单位），标签基线落到 394。
   * **只改 SVG 内部的绘制坐标**：viewBox 仍是 0 0 1000 400，
   * .candleSvg 的 620px 高度、.chartSection 尺寸都不变 ⇒ 面板布局几何零改动。
   */
  const axisLabelBand = 26;
  const volumeBottom = viewHeight - axisLabelBand;
  const volumeTopGap = 6;
  const maxVolumeHeight = volumeBottom - priceBottom - volumeTopGap;
  const axisLabelY = viewHeight - 6;

  let lowest = bars[0].low;
  let highest = bars[0].high;
  let peakVolume = 0;
  for (const bar of bars) {
    lowest = Math.min(lowest, bar.low);
    highest = Math.max(highest, bar.high);
    peakVolume = Math.max(peakVolume, bar.volume);
  }
  if (!Number.isFinite(lowest) || !Number.isFinite(highest)) {
    return <div className={styles.chartPlaceholder}>数据积累中</div>;
  }
  // 兜底：全部价格相同（横盘）时给一个最小可视区间，避免除零。
  const span = Math.max(highest - lowest, Math.abs(highest) * 0.002, 0.01);
  const lowBound = lowest - span * 0.06;
  const highBound = highest + span * 0.06;
  const range = highBound - lowBound;

  const slot = (viewWidth - padLeft - padRight) / bars.length;
  const bodyWidth = Math.max(2.2, slot * 0.62);

  const priceToY = (price: number) =>
    padTop + ((highBound - price) / range) * (priceBottom - padTop);

  const renderedBars = bars.map((bar, index) => {
    const centerX = padLeft + slot * (index + 0.5);
    const openY = priceToY(bar.open);
    const closeY = priceToY(bar.close);
    const highY = priceToY(bar.high);
    const lowY = priceToY(bar.low);
    const top = Math.min(openY, closeY);
    const bodyHeight = Math.max(1.4, Math.abs(closeY - openY));
    const volumeHeight =
      peakVolume > 0 ? (bar.volume / peakVolume) * maxVolumeHeight : 0;
    return {
      key: index,
      centerX,
      top,
      bodyHeight,
      highY,
      lowY,
      closeY,
      volumeY: volumeBottom - volumeHeight,
      volumeHeight,
      up: bar.close >= bar.open,
    };
  });

  const gridPrices = [highBound, (highBound + lowBound) / 2, lowBound];

  /**
   * 「分时」整套颜色：**按当日涨跌取一次**，折线与面积共用同一个方向。
   * 涨 = 红 / 跌 = 绿 / 平 = 中性灰（.closeLineUp / Down / Flat 与
   * .closeAreaUp / Down / Flat 各只声明 stroke / fill）。线宽与折线几何不变。
   */
  const closeLineClass =
    direction > 0
      ? `${styles.closeLine} ${styles.closeLineUp}`
      : direction < 0
        ? `${styles.closeLine} ${styles.closeLineDown}`
        : `${styles.closeLine} ${styles.closeLineFlat}`;
  const closeAreaClass =
    direction > 0
      ? `${styles.closeArea} ${styles.closeAreaUp}`
      : direction < 0
        ? `${styles.closeArea} ${styles.closeAreaDown}`
        : `${styles.closeArea} ${styles.closeAreaFlat}`;

  /** 面积多边形：折线各收盘点 → 右下角 → 左下角 → 回到起点（底边 = 价格轴基线）。 */
  const closeAreaPoints = (() => {
    const first = renderedBars[0];
    const last = renderedBars[renderedBars.length - 1];
    const upper = renderedBars
      .map((bar) => `${bar.centerX.toFixed(2)},${bar.closeY.toFixed(2)}`)
      .join(" ");
    return `${upper} ${last.centerX.toFixed(2)},${priceBottom} ${first.centerX.toFixed(2)},${priceBottom}`;
  })();

  return (
    <div className={styles.candleWrap}>
      <svg
        className={styles.candleSvg}
        viewBox={`0 0 ${viewWidth} ${viewHeight}`}
        preserveAspectRatio="none"
      >
        {[0.25, 0.5, 0.75].map((ratio) => (
          <line
            key={ratio}
            x1={padLeft}
            y1={padTop + (priceBottom - padTop) * ratio}
            x2={viewWidth - padRight}
            y2={padTop + (priceBottom - padTop) * ratio}
            className={styles.chartGrid}
          />
        ))}

        {/* 量柱 */}
        {peakVolume > 0 &&
          renderedBars.map((bar) => (
            <rect
              key={`v-${bar.key}`}
              x={bar.centerX - bodyWidth / 2}
              y={bar.volumeY}
              width={bodyWidth}
              height={bar.volumeHeight}
              className={bar.up ? styles.volumeUp : styles.volumeDown}
            />
          ))}

        {/* 蜡烛：影线 + 实体 */}
        {!lineMode &&
          renderedBars.map((bar) => (
            <g key={`c-${bar.key}`}>
              <line
                x1={bar.centerX}
                y1={bar.highY}
                x2={bar.centerX}
                y2={bar.lowY}
                className={bar.up ? styles.wickUp : styles.wickDown}
              />
              <rect
                x={bar.centerX - bodyWidth / 2}
                y={bar.top}
                width={bodyWidth}
                height={bar.bodyHeight}
                className={bar.up ? styles.candleUp : styles.candleDown}
              />
            </g>
          ))}

        {/* 分时线：「分时」周期按真实分时图画**收盘价折线**（而不是蜡烛）。
            它与「5分」用的是同一串最细粒度数据，但图表语义不同 ——
            分时看走势，5分看单根开收；这也让最细的两个周期不再"长得一模一样"。
            颜色：整条线按**当日涨跌**取一个颜色（涨红 / 跌绿 / 平灰），
            下面的面积同色 12% 透明。线宽、折点坐标、viewBox 全部与改前一致，
            因此这只是换色，不改变任何布局几何。 */}
        {lineMode && (
          <polygon points={closeAreaPoints} className={closeAreaClass} />
        )}
        {lineMode &&
          renderedBars.slice(1).map((bar, index) => {
            const previous = renderedBars[index];
            return (
              <line
                key={`l-${bar.key}`}
                x1={previous.centerX}
                y1={previous.closeY}
                x2={bar.centerX}
                y2={bar.closeY}
                className={closeLineClass}
              />
            );
          })}

        {/* 右侧价格刻度 */}
        {gridPrices.map((price, index) => (
          <text
            key={`p-${index}`}
            x={viewWidth - padRight + 8}
            y={padTop + ((priceBottom - padTop) / (gridPrices.length - 1)) * index + 5}
            className={styles.axisLabel}
          >
            {formatPrice(price)}
          </text>
        ))}

        {/* 底部时间轴：真实时刻（日内 = HH:MM；日/周线 = 第 N 日）。
            旧实现只能印 1..N 的索引，玩家因此看不出"这根 K 线是哪一刻的"。
            y 用 axisLabelY（= viewHeight - 6）：改前是 viewHeight - 10，
            会压在量柱下端；量柱已整体上移到 volumeBottom，这里只是把标签放进预留带。 */}
        <text x={padLeft} y={axisLabelY} className={styles.axisLabel}>
          {formatBarTime(bars[0].time, daily, firstDay)}
        </text>
        <text
          x={(viewWidth - padRight + padLeft) / 2}
          y={axisLabelY}
          className={styles.axisLabel}
        >
          {formatBarTime(bars[Math.floor(bars.length / 2)].time, daily, firstDay)}
        </text>
        <text
          x={viewWidth - padRight}
          y={axisLabelY}
          className={styles.axisLabelEnd}
        >
          {formatBarTime(bars[barCount - 1].time, daily, firstDay)}
        </text>
      </svg>

      <div className={styles.chartLegend}>
        <span>
          涨
          <i className={styles.legendUp} />
        </span>
        <span>
          跌
          <i className={styles.legendDown} />
        </span>
        <span className={styles.chartLegendNote}>
          共 {barCount} 根 · {periodLabel}（按时间桶真实重采样）
        </span>
      </div>
    </div>
  );
};

/** 涨跌方向指示符。 */
const directionMark = (change: number) => {
  if (!Number.isFinite(change) || change === 0) {
    return "—";
  }
  return change > 0 ? "▲" : "▼";
};

/**
 * 顶栏「期货指数」并列显示（v0.6.0「期货独立大盘指数」）。
 *
 * 与股票指数**并列**在顶栏第二行：复用 .indexIdentity / .indexName / .indexCode /
 * .indexValue / .indexChange，宽度不足时整块换行，不逐字竖排。
 *
 * 无期货成分（领域层哨兵 0，见 FuturesIndexRules.kSentinelValue）时不显示数字，
 * 只显示「暂无」—— 避免把哨兵 0 渲染成"跌到 0 点"。
 */
const FuturesIndexInline = ({ index }: { index?: MarketIndex }) => {
  const safe = index || null;
  const value = safe && Number.isFinite(safe.value) ? safe.value : 0;
  const change = safe && Number.isFinite(safe.change) ? safe.change : 0;
  const changePercent =
    safe && Number.isFinite(safe.changePercent) ? safe.changePercent : 0;
  const hasIndex = value > 0;

  return (
    <div
      className={styles.indexIdentity}
      title="期货指数：成分仅含期货，按持仓量加权，基点 1000；与大盘指数的成分 / 权重 / 除数完全独立"
    >
      <span className={styles.indexName}>{safe && safe.name ? safe.name : "期货指数"}</span>
      <span className={styles.indexCode}>{safe && safe.code ? safe.code : "FUT"}</span>
      {hasIndex ? (
        <>
          <span className={`${styles.indexValue} ${toneClass(change, styles)}`}>
            {formatPrice(value)}
          </span>
          <span className={`${styles.indexChange} ${toneClass(change, styles)}`}>
            {directionMark(change)} {formatPercent(changePercent)}
          </span>
        </>
      ) : (
        <span className={styles.indexBreadth}>暂无</span>
      )}
    </div>
  );
};

/**
 * 大盘指数条：固定在面板顶部（顶栏第二行），不随滚动移动。
 *
 * 只保留名称 / 代码 / 点位 / 涨跌 / 成交额。
 * 涨跌家数、迷你走势线、口径说明在 cohtml 真机上会把这一行压成逐字竖排、
 * 并把顶栏撑高到 330px（已实测），因此移除；口径写在 title 里，悬停仍可查看。
 */
const IndexBar = ({ index }: { index: MarketIndex }) => {
  const safe = index || null;
  const value = safe && Number.isFinite(safe.value) ? safe.value : 0;
  const change = safe && Number.isFinite(safe.change) ? safe.change : 0;
  const changePercent =
    safe && Number.isFinite(safe.changePercent) ? safe.changePercent : 0;

  return (
    <div
      className={styles.indexBlock}
      title="固定权重拉氏指数 · 基期 1000 · 仅股票成分"
    >
      <div className={styles.indexIdentity}>
        <span className={styles.indexName}>{safe && safe.name ? safe.name : "天际线综合指数"}</span>
        <span className={styles.indexCode}>{safe && safe.code ? safe.code : "SKY"}</span>
      </div>

      <div className={styles.indexQuote}>
        <span className={`${styles.indexValue} ${toneClass(change, styles)}`}>
          {formatPrice(value)}
        </span>
        <span className={`${styles.indexChange} ${toneClass(change, styles)}`}>
          {directionMark(change)} {formatSigned(change)}
          <span className={styles.indexChangePct}>{formatPercent(changePercent)}</span>
        </span>
      </div>

      <div className={styles.indexTurnover}>
        <span>成交额</span>
        <strong>{formatMoney(Number.isFinite(safe?.turnover) ? safe!.turnover : 0)}</strong>
      </div>
    </div>
  );
};

interface AssetRowProps {
  asset: AssetQuote;
  selected: boolean;
  /** 该标的当前是否处于「持仓聚焦」状态。 */
  focused: boolean;
  onClick: () => void;
  /** 点击行内名称：切到持仓页并聚焦该标的（再次点击取消聚焦）。 */
  onFocusName: () => void;
}

/**
 * 标的纵向列表项（全屏三栏布局的左栏）：
 * 名称 / 代码 / 最新价 / 涨跌幅（涨红绿跌）；未解锁置灰并显示角标。
 * 18 行、行高 46px，一屏全部可见，不需要横向滚动。
 *
 * 交互：整行点击 = 选中该标的；行内**名称**额外触发「持仓聚焦」。
 * 名称用带 onClick 的 <span> 实现（不是嵌套 <button>，避免出现非法嵌套交互元素），
 * 外层 <button> 的选中逻辑保持不变。
 */
const AssetRow = ({ asset, selected, focused, onClick, onFocusName }: AssetRowProps) => {
  /*
   * 已退市（被并购吸收，契约 §二十四 v3.5）：
   * 领域层已经把它的价格冻结、成交量归零、退出指数成分，并拒绝任何新开仓。
   * 界面这一行必须**看得出"它已经没了"**，否则玩家看到的就是"这家公司还在行情列表里、
   * 还能点、价格还在那儿"—— 正是玩家反馈的"合并后两家公司还在分开交易"。
   * 这里复用既有的 .assetItemLocked（opacity 0.55）灰显 + .assetLock 角标，
   * 不改 styles.css（另一条线在改颜色）。
   */
  const delisted = asset.delisted === true;
  // 已退市的票不再谈"解锁条件"：它的不可交易原因是退市，而不是解锁进度。
  const locked = !delisted && !isAssetUnlocked(asset);
  const rowClass = [
    styles.assetItem,
    selected ? styles.assetItemActive : "",
    locked || delisted ? styles.assetItemLocked : "",
  ]
    .filter(Boolean)
    .join(" ");
  const nameClass = [
    styles.assetNameCell,
    styles.clickableName,
    focused ? styles.clickableNameActive : "",
  ]
    .filter(Boolean)
    .join(" ");
  const rowTitle = delisted
    ? "该标的已退市（被并购吸收）：价格冻结在最后成交价、无成交、不可开新仓，已有持仓仅可平仓"
    : unlockText(asset);

  return (
    <button className={rowClass} onClick={onClick} title={rowTitle}>
      <span
        className={nameClass}
        onClick={onFocusName}
        title="点击查看该标的的持仓（再次点击取消聚焦）"
      >
        <strong>{asset.displayName}</strong>
        <small>{asset.symbol}</small>
      </span>
      <span className={styles.assetPriceCell}>{formatPrice(asset.price)}</span>
      <span className={`${styles.assetChangeCell} ${toneClass(asset.change, styles)}`}>
        {formatPercent(asset.changePercent)}
      </span>
      {delisted && <span className={styles.assetLock}>已退市</span>}
      {locked && <span className={styles.assetLock}>未解锁</span>}
    </button>
  );
};

const clampNumber = (value: number, minimum: number, maximum: number) => {
  if (!Number.isFinite(value)) {
    return minimum;
  }
  return Math.max(minimum, Math.min(maximum, value));
};

/**
 * 非线性（对数）映射：把 min ~ max 的数量压缩到 0 ~ 1 的滑块位置。
 * 量程可能到数十万，线性映射会导致 1~1000 这一段完全拖不到，故用对数。
 * 位置 → 数量：round(exp(ln(1) + t * (ln(max) - ln(1)))) = round(max^t)
 * 数量 → 位置：ln(q) / ln(max)
 *
 * `minimum` 默认 1 —— 下单区（数量 / 杠杆）全部走默认值，映射与改动前**逐位相同**。
 * 只有「平仓」流程传 `minimum = 0`：玩家要能把拖动条拖到最左端表示 0 股
 * （此时确认按钮禁用，领域层也会拒绝 0）。
 *
 * `linear = true` 是**平仓专用**的另一条刻度（默认 false ⇒ 下单区逐位不变）：
 * 平仓的上限就是玩家自己的持仓（几千~几十万股，跨度不大），若沿用对数刻度，
 * 25% / 50% / 75% 会被挤进轨道最右侧约 10%，实测「拖到中点」只得到 112 / 12,500 股
 * （0.90%），玩家会认为滑块坏了。线性刻度让「拖到中点 ≈ 平一半」符合直觉，
 * 精确到股仍然靠 ± 步进按钮（step = 1）。**步长 / 吸附 / 样式类全部复用下单区那一套**，
 * 变的只有刻度曲线本身。
 */
const quantityToRatio = (value: number, maximum: number, minimum = 1, linear = false) => {
  if (linear) {
    if (maximum <= minimum) {
      return 1;
    }
    const safe = clampNumber(value, minimum, maximum);
    return clampNumber((safe - minimum) / (maximum - minimum), 0, 1);
  }
  if (maximum <= 1) {
    return maximum <= minimum ? 1 : value <= minimum ? 0 : 1;
  }
  const safe = clampNumber(value, minimum, maximum);
  if (safe <= 0) {
    return 0;
  }
  return clampNumber(Math.log(safe) / Math.log(maximum), 0, 1);
};

const ratioToQuantity = (ratio: number, maximum: number, minimum = 1, linear = false) => {
  const t = clampNumber(ratio, 0, 1);
  if (linear) {
    if (maximum <= minimum) {
      return Math.round(clampNumber(maximum, minimum, maximum));
    }
    // min = 0 时只有"正左端点"是 0（与对数刻度同一条口径：0 股 = 确认按钮禁用）。
    if (minimum <= 0 && t <= 0) {
      return 0;
    }
    return Math.round(clampNumber(minimum + t * (maximum - minimum), minimum, maximum));
  }
  if (maximum <= 1) {
    return Math.round(clampNumber(maximum, minimum, Math.max(minimum, maximum)));
  }
  // min = 0 时只有"正左端点"是 0；再往右一个像素就落回 1 股起（对数刻度无法在 0~1 之间取点）。
  if (minimum <= 0 && t <= 0) {
    return 0;
  }
  const span = Math.log(maximum);
  const raw = Math.exp(span * t);
  return Math.round(clampNumber(raw, Math.max(1, minimum), maximum));
};

interface DragSliderProps {
  value: number;
  maximum: number;
  step: number;
  /**
   * 可拖到的最小值，默认 1（下单区的数量 / 杠杆条全部沿用默认值 ⇒ 行为不变）。
   * 平仓流程传 0：玩家能拖到最左端表示「0 股」，确认按钮此时禁用（两步确认）。
   */
  minimum?: number;
  /**
   * 刻度曲线，默认 "log"（下单区 / 杠杆条逐位不变）。
   * 平仓传 "linear"（理由见 quantityToRatio 的注释）；**步长与吸附规则不受影响**。
   */
  scale?: "log" | "linear";
  onChange: (next: number) => void;
  /** 松手（mouseup）时提交最终值；不传则行为与以前完全一致。 */
  onCommit?: (value: number) => void;
  valueClass?: string;
  /** 头部标签文案，默认「数量」。杠杆条传「杠杆」。 */
  label?: string;
  /** 当前值的显示格式，默认整数原样输出、非整数保留两位小数。 */
  formatValue?: (value: number) => string;
}

/**
 * 自绘可拖动进度条（数量 / 杠杆共用）。
 *
 * 为什么不用浏览器原生滑条控件（range 输入）：游戏内日志已证实 cohtml 下它拖不动，
 * 绑定的触发器从未被调用。这里用普通 DOM + 鼠标事件实现，结构只有三层：
 * 轨道 div → 已填充 div + 滑块 div（全部用 px / % 定位，不用 Grid）。
 *
 * 事件绑定：
 *  - 轨道/滑块 onMouseDown：按 clientX 相对轨道矩形立即设值，并进入拖动状态；
 *  - useEffect 在拖动中于 window 上挂 mousemove / mouseup（卸载与结束都会解绑）；
 *  - 轨道 onMouseMove 作为兜底：若 cohtml 不派发 window 级事件，
 *    鼠标停留在轨道上拖动时依然能更新数值。
 */
const DragSlider = ({
  value,
  maximum,
  step,
  minimum,
  scale,
  onChange,
  valueClass,
  label,
  formatValue,
  onCommit,
}: DragSliderProps) => {
  const trackRef = useRef<any>(null);
  const [dragging, setDragging] = useState(false);
  // A009 审查（F1）：stopDrag 挂在 window 上，其闭包捕获的是 effect 建立那帧的
  // value（mousedown 位置）——拖动中 mousemove 更新的值不会进闭包，旧实现
  // 松手提交的是按下点的值而非终点值（显示 A、生效 B）。
  // latest ref：监听器零重挂，mouseup 时读最新值（事件必然在下一次渲染的
  // effect 同步之后，读到的一定是终点值）。
  const latestValueRef = useRef(value);
  useEffect(() => {
    latestValueRef.current = value;
  }, [value]);

  // 下限默认 1（与旧实现一致）；平仓传入 0。刻度默认对数（与旧实现一致）。
  const minValue = clampNumber(minimum ?? 1, 0, maximum);
  const linear = scale === "linear";
  const ratio = quantityToRatio(value, maximum, minValue, linear);

  const pickFromClientX = (clientX: number) => {
    const element: any = trackRef.current;
    if (!element || typeof element.getBoundingClientRect !== "function") {
      return;
    }
    const rect = element.getBoundingClientRect();
    if (!rect || !rect.width) {
      return;
    }
    const local = clampNumber((clientX - rect.left) / rect.width, 0, 1);
    const snapped =
      Math.round(ratioToQuantity(local, maximum, minValue, linear) / step) * step;
    onChange(Math.round(clampNumber(snapped, minValue, maximum)));
  };

  const stopDrag = () => {
    setDragging(false);
    // 只在松手时提交一次（未传 onCommit 时行为与以前完全一致）；
    // 值读 latest ref（见组件头注释 F1：旧闭包会提交按下点值）。
    if (onCommit) {
      onCommit(latestValueRef.current);
    }
  };

  useEffect(() => {
    if (!dragging) {
      return;
    }
    const onMove = (event: any) => {
      if (event && Number.isFinite(event.clientX)) {
        pickFromClientX(event.clientX);
      }
    };
    window.addEventListener("mousemove", onMove);
    window.addEventListener("mouseup", stopDrag);
    return () => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", stopDrag);
    };
  }, [dragging, maximum, step, minValue, linear]);

  const trackClass = dragging ? `${styles.dragTrack} ${styles.dragTrackActive}` : styles.dragTrack;
  const valueText = formatValue
    ? formatValue(value)
    : Number.isInteger(value)
      ? value.toString()
      : value.toFixed(2);

  return (
    <div className={styles.dragWrap}>
      <div className={styles.dragHead}>
        <span>{label ?? "数量"}</span>
        <strong className={valueClass}>{valueText}</strong>
      </div>
      <div className={styles.dragRow}>
        <button
          className={styles.dragStep}
          onClick={() => onChange(Math.round(clampNumber(value - step, minValue, maximum)))}
        >
          −
        </button>
        <div
          className={trackClass}
          ref={trackRef}
          onMouseDown={(event) => {
            setDragging(true);
            pickFromClientX(event.clientX);
          }}
          onMouseMove={(event) => {
            if (dragging) {
              pickFromClientX(event.clientX);
            }
          }}
          onMouseUp={stopDrag}
          onMouseLeave={stopDrag}
        >
          <div className={styles.dragFill} style={{ width: `${ratio * 100}%` }} />
          <div className={styles.dragThumb} style={{ left: `${ratio * 100}%` }} />
        </div>
        <button
          className={styles.dragStep}
          onClick={() => onChange(Math.round(clampNumber(value + step, minValue, maximum)))}
        >
          +
        </button>
      </div>
    </div>
  );
};

/**
 * 手续费输入框的取值格式化：最多 4 位小数，去掉无意义的尾零。
 * 0.02 → "0.02"、0.025 → "0.025"、5 → "5"、0 → "0"。
 */
const formatFeeInput = (value: number): string => {
  const safe = Number.isFinite(value) ? value : 0;
  const fixed = safe.toFixed(4);
  const trimmed = fixed.replace(/0+$/, "").replace(/\.$/, "");
  return trimmed === "" ? "0" : trimmed;
};

/**
 * 手续费输入框的校验：返回空串 = 可以提交；返回文案 = 行内红字，**不提交**。
 *
 * 只接受数字与小数点（正则白名单，负号 / 字母 / 空白 / 第二个小数点全被挡在外面），
 * 并做范围判断。边界（min / max 本身）算合法。
 */
const validateFeeText = (text: string, min: number, max: number): string => {
  if (!text) {
    return `请输入费率（${min} ~ ${max}%，单位 %）`;
  }

  if (!/^(\d+(\.\d*)?|\.\d+)$/.test(text)) {
    return "只接受数字与小数点，例如 0.02";
  }

  const parsed = Number(text);
  if (!isFinite(parsed)) {
    return "只接受数字与小数点，例如 0.02";
  }

  if (parsed < min || parsed > max) {
    return `超出范围：${min} ~ ${max}%（当前 ${text}）`;
  }

  return "";
};

interface FeeManualInputProps {
  /** 行标题（玩家看得懂的名字）。 */
  label: string;
  /** 当前**生效**的费率（单位 %，以 C# 回传的快照为准）。 */
  value: number;
  /** 允许范围（单位 %）。 */
  min: number;
  max: number;
  /** 常态下显示的一行说明（有报错 / 刚保存时被替代）。 */
  hint: string;
  translate: (id: string, fallback: string) => string;
  /** 校验通过后提交（单位 %）。 */
  onCommit: (percent: number) => void;
}

/**
 * 手续费「文本框 + 确定」输入行（玩家要求：改手动输入，删除预设档位）。
 *
 * cohtml 口径（与 ListingTab 的行内改名同一套已验证写法）：
 *   · `<input type="text">` 在 cohtml 里**可用**（禁区只有 `<input type="range">`）；
 *   · Enter 提交 / Esc 取消走**原生 addEventListener("keydown")** ——
 *     React 的合成 onKeyDown 在 cohtml 下不保证能收到（官方 ModsUI 也用原生监听）；
 *   · **失焦不自动提交**：没有 onBlur 提交逻辑，避免玩家切页签时误改费率；
 *   · 校验失败 ⇒ 输入框下方**行内红字**，绝不 alert / 弹窗，且**不下发触发器**。
 *
 * 值来源：`value` 是快照里的真实值；本地 `draft` 只用于输入过程。
 * 没有报错时快照一更新就把 draft 对齐（C# 立即回传 ⇒ 提交后看到的就是真正生效的值）。
 */
const FeeManualInput = ({
  label,
  value,
  min,
  max,
  hint,
  translate,
  onCommit,
}: FeeManualInputProps) => {
  const [draft, setDraft] = useState(() => formatFeeInput(value));
  const [error, setError] = useState("");
  const [saved, setSaved] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);

  // 快照回传 ⇒ 输入框对齐真实值。有红字时不覆盖：玩家正在改的那一版不能被后台刷新冲掉。
  useEffect(() => {
    if (!error) {
      setDraft(formatFeeInput(value));
    }
  }, [value, error]);

  const commit = () => {
    const text = (draft || "").trim();
    const problem = validateFeeText(text, min, max);
    if (problem) {
      setError(problem);
      setSaved(false);
      return;
    }

    const percent = Number(text);
    setError("");
    setDraft(formatFeeInput(percent));
    setSaved(true);
    // 与当前生效值相同 ⇒ 不必打扰 C#（也避免白刷一次 Revision）。
    if (Math.abs(percent - value) > 1e-9) {
      onCommit(percent);
    }
  };

  const cancelEdit = () => {
    setError("");
    setSaved(false);
    setDraft(formatFeeInput(value));
  };

  // Enter / Esc：原生监听（每次渲染重挂，闭包始终拿到最新的 draft）。
  useEffect(() => {
    const node = inputRef.current;
    if (!node) {
      return;
    }

    const onKeyDown = (event: any) => {
      const code = event && (event.key || event.keyCode);
      if (code === "Enter" || code === 13) {
        event.preventDefault();
        commit();
      } else if (code === "Escape" || code === "Esc" || code === 27) {
        event.preventDefault();
        cancelEdit();
      }
    };

    node.addEventListener("keydown", onKeyDown);
    return () => node.removeEventListener("keydown", onKeyDown);
  });

  return (
    <div className={styles.feeControl}>
      <div className={styles.feeControlHead}>
        <span>{label}</span>
        <strong className={styles.feeValue}>{formatFeeInput(value)}%</strong>
      </div>

      <div className={styles.feeInputRow}>
        <input
          ref={inputRef}
          className={error ? `${styles.feeInput} ${styles.feeInputError}` : styles.feeInput}
          type="text"
          value={draft}
          placeholder={`${min} ~ ${max}`}
          onChange={(event: any) => {
            setDraft(event && event.target ? event.target.value : "");
            if (error) {
              setError("");
            }
            if (saved) {
              setSaved(false);
            }
          }}
        />
        <span className={styles.feeUnit}>%</span>
        <button className={styles.feeConfirm} onClick={commit}>
          {translate("FinanceExchange.UI.FeeConfirm", "确定")}
        </button>
      </div>

      {error ? (
        <div className={styles.feeError}>{error}</div>
      ) : saved ? (
        <div className={styles.feeSaved}>已保存</div>
      ) : (
        <div className={styles.feeHint}>{hint}</div>
      )}
    </div>
  );
};

interface FeeSettingsProps {
  citizenFeePercent: number;
  translate: (id: string, fallback: string) => string;
  onSetCitizenFee: (percent: number) => void;
}

/**
 * 手续费设置区块。
 *
 * v0.5.5（玩家要求，两轮口径）：
 *   · **玩家下单手续费固定为 0**（等同 CS1 原版体验）⇒ 那一行是**只读展示**，
 *     文案直接写「固定为 0%」，**不再显示任何可变数值**（旧版"0.02%（已固定为 0）"
 *     那种自相矛盾的过期文案已删除），也没有输入框 / 触发器 —— 免得出现
 *     "面板能改、成交却不收"的假开关；
 *   · **市民费率保留「文本框 + 确定」手动输入**（单位 %，范围 0 ~ 2%），回车提交 / Esc 取消；
 *   · **删除**了旧版的全部快捷档位 —— `− / 重置 0.05% / +` 步进按钮与
 *     `0.00% / 0.05% / 0.10% / 0.20%` 四个预设按钮。
 *
 * 这里**不使用 cohtml 的原生 range 输入**：实测拖不动（触发器从未被调用），
 * `<input type="text">` 才是可靠输入方式（官方 ModsUI 就是 React input）。
 * 印花税 / 过户费不在本区块，本区块的改动完全没碰它们。
 */
const FeeSettings = ({ citizenFeePercent, translate, onSetCitizenFee }: FeeSettingsProps) => (
  <section className={styles.feeSection}>
    <div className={styles.sectionTitle}>
      {translate("FinanceExchange.UI.FeeSettings", "手续费设置")}
    </div>
    <div className={styles.feeNote}>
      市民费率可手动输入百分比（单位 %），按回车或点「确定」提交并立即保存；Esc 取消。
    </div>

    {/* 玩家下单手续费：按玩家要求固定为 0 ⇒ 只读展示，没有输入控件 */}
    <div className={styles.feeControl}>
      <div className={styles.feeControlHead}>
        <span>玩家下单交易手续费率</span>
        <strong className={styles.feeValue}>固定为 0%</strong>
      </div>
      <div className={styles.feeHint}>
        玩家自己的买卖不收取任何手续费（等同 CS1 原版体验），此项不可调整。
      </div>
    </div>

    {/* 市民费率：文本框 + 确定（唯一的可调手续费项） */}
    <FeeManualInput
      label="市民交易手续费率"
      value={citizenFeePercent}
      min={FEE_MIN}
      max={FEE_MAX}
      hint="向游戏内市民的自动交易收取，费用计入城市资金。需要启用「全民金融」附加模组。"
      translate={translate}
      onCommit={onSetCitizenFee}
    />
  </section>
);

interface PositionsTableProps {
  positions: PositionView[];
  /** 非空 = 处于「持仓聚焦」状态：只显示该标的（assetId）的持仓。 */
  focusAssetId: string;
  /** 聚焦标的的行情对象，用来取名称 / 代码；快照里找不到时用持仓行兜底。 */
  focusAsset?: AssetQuote;
  /** 点击合约名：聚焦该标的（再次点击取消），与左栏标的名点击同一套行为。 */
  onFocusAsset: (assetId: string) => void;
  /** 取消聚焦（回到全部持仓），由聚焦卡片里的「显示全部」按钮触发。 */
  onClearFocus: () => void;
  /**
   * 点某一行的「平仓」：**不再**立刻按整笔持仓清仓，只把这一行交给覆盖层里的
   * 「拖动条选数量 + 两步确认」（`ClosePositionDialog`）。参数只有持仓，没有数量 ——
   * 数量必须由玩家在拖动条上选、再点「确认平仓 X 股」才会提交给 C#。
   */
  onClose: (position: PositionView) => void;
  /**
   * 「挂平仓竞价单」入口（持仓聚焦卡片上）：把可平仓量挂成集合竞价 / 隔夜平仓单。
   * 不传 ⇒ 入口不渲染（与旧版快照 / 旧 DLL 兼容）。
   */
  onCloseAuction?: (position: PositionView) => void;
  /**
   * 5% 大股东锁定的聚合视图（`blockHolder*` 9 键组装）。
   * 不传 ⇒ 整张卡不渲染（旧快照兼容）；传了但没锁定 ⇒ 显示"当前没有触发锁定"的引导文案。
   */
  blockHolder?: BlockHolderView;
  /**
   * 时段闸门（与主下单票的「集合竞价挂单」按钮**同一套**）：
   * `false` ⇒ 持仓卡片上的「挂平仓竞价单 / 隔夜单」置灰并显示 `auctionBlockReason`。
   * 不传（旧快照没有 `auctionPhase`）⇒ 不置灰，最终由 C# 裁决。
   */
  auctionAcceptsOrders?: boolean;
  /** 置灰时显示的原因（含当前时段名与下一次可挂时点）。 */
  auctionBlockReason?: string;
  /** 现在是隔夜挂单窗口（收盘后 15:00 起）⇒ 按钮文案改成「挂平仓隔夜单」。 */
  auctionOvernight?: boolean;
}

/** 聚焦标的的持仓汇总。 */
interface PositionSummary {
  /** 持仓数量合计。 */
  quantity: number;
  /** 按名义金额（数量 × 乘数）加权的持仓均价。 */
  averageEntry: number;
  /** 当前市值（Σ 标记价 × 数量 × 乘数）。 */
  marketValue: number;
  /** 浮动盈亏合计。 */
  unrealizedPnl: number;
  /** 占用保证金合计。 */
  margin: number;
  /** 浮动盈亏百分比（占保证金），与表格里每行的 returnOnMargin 同口径。 */
  pnlPercent: number;
}

/**
 * 把同一个标的的持仓行汇总成「持仓数量 / 持仓均价 / 当前市值 / 浮动盈亏」。
 *
 * 数据**全部取自快照里已有的 PositionView 字段**（quantity / entryPrice / markPrice /
 * multiplier / margin / unrealizedPnl），没有新增任何快照字段。
 * TradingEngine 按「标的 + 方向」合并持仓，所以同一标的可能同时存在多、空两笔：
 * 数量与市值直接求和，均价按名义金额加权；
 * 百分比口径与 C# 的 PositionView.ReturnOnMargin 一致（浮动盈亏 ÷ 占用保证金 × 100）。
 */
const summarizePositions = (rows: PositionView[]): PositionSummary => {
  let quantity = 0;
  let entryNotional = 0;
  let weight = 0;
  let marketValue = 0;
  let unrealizedPnl = 0;
  let margin = 0;

  for (const row of rows) {
    const rowQuantity = Number.isFinite(row.quantity) ? row.quantity : 0;
    const multiplier =
      Number.isFinite(row.multiplier) && row.multiplier > 0 ? row.multiplier : 1;
    const entryPrice = Number.isFinite(row.entryPrice) ? row.entryPrice : 0;
    const markPrice = Number.isFinite(row.markPrice) ? row.markPrice : entryPrice;

    quantity += rowQuantity;
    weight += rowQuantity * multiplier;
    entryNotional += entryPrice * rowQuantity * multiplier;
    marketValue += markPrice * rowQuantity * multiplier;
    unrealizedPnl += Number.isFinite(row.unrealizedPnl) ? row.unrealizedPnl : 0;
    margin += Number.isFinite(row.margin) ? row.margin : 0;
  }

  return {
    quantity,
    averageEntry: weight > 0 ? entryNotional / weight : 0,
    marketValue,
    unrealizedPnl,
    margin,
    pnlPercent: margin > 0 ? (unrealizedPnl / margin) * 100 : 0,
  };
};

interface PositionFocusProps {
  displayName: string;
  symbol: string;
  rows: PositionView[];
  /** 当前聚焦标的的总股本（v0.5.4 缺陷①：持仓页也要看得见「这只票一共多少股」）。 */
  shares?: number;
  onClear: () => void;
  /**
   * 「挂平仓竞价单」入口（可选）：把该标的的**可平仓量**挂成集合竞价 / 隔夜平仓单。
   *
   * 为什么放在这张卡片上而不是持仓表格行里：表格是 6 列固定宽度的几何布局
   * （`.tableRow` 的列宽 + 操作列 85px 已占满），玩家硬要求不改任何
   * width / height / flex / padding —— 在行里再塞一个按钮必然要动几何。
   */
  onCloseAuction?: (position: PositionView) => void;
  /**
   * 时段闸门：当前阶段是否**接受新的竞价 / 隔夜单**（由 C# 的 `auctionPhase` 推导，界面不自算时段）。
   *
   * 旧快照没有 `auctionPhase` ⇒ 传 `undefined` ⇒ **不置灰**（优雅降级，最终仍由 C# 裁决）。
   * 这正是玩家实测 bug 的界面侧：15:00–15:30 收盘后本应可挂，所以修好之后这里是"可挂"。
   */
  auctionAcceptsOrders?: boolean;
  /** 不可挂时显示的原因（含当前时段与下次可挂时点，来自 C# / 本页 auctionBlockReason）。 */
  auctionBlockReason?: string;
  /** 现在是隔夜挂单窗口（收盘后）⇒ 按钮文案改成「挂平仓隔夜单」。 */
  auctionOvernight?: boolean;
  /**
   * 聚焦标的是否**已退市**（被并购吸收）。
   *
   * 退市语义（并购线交付）：价格冻结、Volume 0、不可开仓、**不参与集合竞价** ——
   * 因此这里不渲染「挂平仓竞价单」入口（C# 侧 `PlaceCloseAuctionOrder` 同样会拒，
   * 界面只是不给出一个注定被拒的按钮）。普通「平仓」通道仍然保留。
   */
  delisted?: boolean;
}

/**
 * 持仓聚焦卡片：头部显示聚焦标的与「显示全部」入口，下面是四项持仓汇总。
 *
 * 没有持仓时显示明确的空状态文案「当前未持有 XX」，而不是留白。
 */
const PositionFocus = ({
  displayName,
  symbol,
  shares,
  rows,
  onClear,
  onCloseAuction,
  auctionAcceptsOrders,
  auctionBlockReason,
  auctionOvernight,
  delisted,
}: PositionFocusProps) => {
  const summary = summarizePositions(rows);
  const label = symbol ? `${displayName}（${symbol}）` : displayName;
  const auctionTarget = rows.length > 0 ? rows[0] : null;
  const frozenTotal = rows.reduce(
    (total, row) => total + (typeof row.frozenQuantity === "number" ? row.frozenQuantity : 0),
    0,
  );
  const closableTotal = Math.max(0, Math.round(summary.quantity - frozenTotal));
  const canPlaceCloseAuction = delisted !== true;
  // 时段闸门：快照没给 phase（旧 C# / 时钟缺失）时不拦，交给 C# 裁决（优雅降级）。
  const auctionWindowOpen = auctionAcceptsOrders !== false;
  const closeAuctionEnabled = canPlaceCloseAuction && auctionWindowOpen;

  return (
    <section className={styles.focusSection}>
      <div className={styles.focusHead}>
        <span className={styles.focusTitle}>
          持仓聚焦 · <strong>{label}</strong>
        </span>
        {/* 挂平仓竞价单 / 隔夜单：数量 = 可平仓量（持仓 − 已被其它平仓单冻结的量）；限价由 C# 结算。
            冻结量 / 时段 / 可撤窗口全部来自 C# 快照，界面不自算。
            已退市标的**不显示**这个入口（它不参与集合竞价，C# 也会拒）。
            **时段不接受新单时置灰并给出原因**（不再让玩家点了才被拒）；
            收盘后（隔夜窗口）文案换成「挂平仓隔夜单」—— 同样的字数，不动任何几何。 */}
        {onCloseAuction && auctionTarget && closableTotal > 0 && canPlaceCloseAuction ? (
          <button
            className={styles.focusClear}
            disabled={!closeAuctionEnabled}
            onClick={() => {
              if (closeAuctionEnabled) {
                onCloseAuction(auctionTarget);
              }
            }}
            style={
              closeAuctionEnabled
                ? undefined
                : { color: "#a09b91", cursor: "default", opacity: 0.75 }
            }
            title={
              closeAuctionEnabled
                ? auctionOvernight
                  ? "以隔夜单挂入：次日 09:30 开盘撮合，09:20 前可撤"
                  : "把可平仓量挂成集合竞价单（09:30 按开盘价成交，09:20 前可撤）"
                : auctionBlockReason && auctionBlockReason.length > 0
                  ? auctionBlockReason
                  : "当前不在集合竞价 / 隔夜挂单时段"
            }
          >
            {auctionOvernight ? "挂平仓隔夜单" : "挂平仓竞价单"}
          </button>
        ) : null}
        {/* 取消聚焦的常驻入口：再次点击标的名也可取消，两条路都可发现。
            文案用「显示全部持仓」以免与中栏周期条的「显示全部」混淆。 */}
        <button className={styles.focusClear} onClick={onClear}>
          显示全部持仓
        </button>
      </div>

      {rows.length === 0 ? (
        <div className={styles.focusEmpty}>当前未持有 {label}</div>
      ) : (
        <div className={styles.focusBody}>
          <div className={styles.metricsGrid}>
            {/* 持仓数量：直接复用 formatShares（与同一格里的「总股本」完全同口径：
                万股 / 亿股 / 股），精确股数放进 title。24px 粗体、格子 126px 宽，放得下。 */}
            <MetricCell
              label="持仓数量"
              title={
                frozenTotal > 0
                  ? `精确股数：${formatInteger(summary.quantity)} 股（其中冻结 ${formatInteger(
                      frozenTotal,
                    )} 股，可平 ${formatInteger(closableTotal)} 股）`
                  : `精确股数：${formatInteger(summary.quantity)} 股`
              }
              value={
                frozenTotal > 0
                  ? `${formatShares(summary.quantity)}（可平 ${formatShares(closableTotal)}）`
                  : formatShares(summary.quantity)
              }
            />
            <MetricCell label="持仓均价" value={formatPrice(summary.averageEntry)} />
            <MetricCell label="当前市值" value={formatMoney(summary.marketValue)} />
            <MetricCell
              label="浮动盈亏"
              value={`${formatSignedMoney(summary.unrealizedPnl)} · ${formatPercent(
                summary.pnlPercent,
              )}`}
              tone={toneClass(summary.unrealizedPnl, styles)}
            />
            {/* 总股本：持仓只占其中一部分，这一格给出「盘子有多大」的口径。 */}
            <MetricCell label="总股本" value={formatShares(shares)} />
          </div>
          <div className={styles.focusNote}>
            {`持仓均价按名义金额（数量 × 乘数）加权；浮动盈亏 % = 浮动盈亏 ÷ 占用保证金（${formatMoney(
              summary.margin,
            )}）。`}
            {rows.length > 1
              ? ` 该标的有 ${rows.length} 笔持仓（多 / 空分开计，数量与市值合计）。`
              : ""}
            {/* 按钮置灰时把原因**写出来**（不靠悬停提示）：当前时段 + 下一次可挂时点。 */}
            {onCloseAuction && closableTotal > 0 && !closeAuctionEnabled
              ? ` 「挂平仓${auctionOvernight ? "隔夜" : "竞价"}单」当前不可用：${
                  auctionBlockReason && auctionBlockReason.length > 0
                    ? auctionBlockReason
                    : "不在集合竞价 / 隔夜挂单时段"
                }。`
              : ""}
          </div>
        </div>
      )}
    </section>
  );
};

/**
 * 「≈ X.XX 万」口径（平仓名义金额）：≥ 1 亿转「亿」，否则一律「万」并保留两位小数。
 *
 * 不复用 `formatSharesCompact`：它对 < 1 万的值会输出「N 股」，而这里量的是**钱**，
 * 写出「8,500 股」会把金额说成股数（玩家一眼就看出对不上）。
 */
const formatWanAmount = (value: number) => {
  const safe = Number.isFinite(value) ? Math.max(0, value) : 0;
  if (safe >= 100000000) {
    return `${(safe / 100000000).toFixed(2)} 亿`;
  }
  return `${(safe / 10000).toFixed(2)} 万`;
};

interface ClosePositionDialogProps {
  position: PositionView;
  /** 拖动条当前值（股）。父组件只在打开时给初值，之后由本组件的滑块改写。 */
  quantity: number;
  onChange: (next: number) => void;
  onCancel: () => void;
  /** 参数是**已按最新可平量夹过**的股数，父组件直接把它交给 C#。 */
  onConfirm: (quantity: number) => void;
}

/**
 * 持仓平仓确认（两步确认的第一步 = 拖数量，第二步 = 点「确认平仓 X 股」）。
 *
 * 为什么用**覆盖层**而不是在表格行内展开：持仓表是 6 列固定宽度的几何布局
 * （`.tableRow` 列宽 + 操作列 85px），行内展开必然改变行高、把下面的行挤走
 * ⇒ 违反「不改既有布局几何」。覆盖层挂在 `.panel`（`position:fixed`，本身是定位包含块）
 * 内部、`position:absolute` 满铺，**不占任何布局空间**：表格 / 聚焦卡片的宽高与改动前逐位相同。
 *
 * 滑块复用下单区的 `DragSlider`（自绘、cohtml 下可拖）与**同一套**步长 / 吸附 / 样式类：
 *  · 步长 = 1 股。平仓属于**卖出方向**，`lotApplies` 为假 —— 与 ExchangeApp.tsx 里
 *    「手数规则只约束股票买入：卖出 / 平仓允许零股」的口径一致，因此这里走 `snapToLot`
 *    的非整手分支：整数吸附、允许零股，最后能拖到精确股数（不会被整手网格卡住）；
 *  · 上限 = **可平量** = 持仓 − 已被平仓竞价单冻结的量（与 C# 的 `ClosableQuantity` 同一口径）；
 *  · 下限 = 0（`minimum={0}`）：拖到最左端表示 0 股，此时确认按钮禁用；
 *  · 刻度 = 线性（`scale="linear"`）。量程是玩家自己的持仓、跨度不大，
 *    对数刻度会把 25%/50%/75% 挤进最右侧 10%（实测拖到中点只有 112/12,500 = 0.9%），
 *    玩家会认为滑块坏了。下单区的数量/杠杆条仍是原来的对数刻度，不受影响。
 */
const ClosePositionDialog = ({
  position,
  quantity,
  onChange,
  onCancel,
  onConfirm,
}: ClosePositionDialogProps) => {
  const frozen =
    typeof position.frozenQuantity === "number" ? Math.max(0, Math.round(position.frozenQuantity)) : 0;
  const held = Math.max(0, Math.round(position.quantity));
  const closable = Math.max(0, held - frozen);
  // 快照可能在拖动期间变化（竞价单成交 / 撤单）⇒ 渲染前按**最新**可平量再夹一次，
  // 保证滑块、文案与真正提交的股数三者永远一致。
  const qty = Math.max(0, Math.min(Math.round(Number.isFinite(quantity) ? quantity : 0), closable));
  const notional = qty * position.markPrice * position.multiplier;
  const percentOfPosition = held > 0 ? (qty / held) * 100 : 0;
  const canConfirm = qty > 0;

  return (
    <div className={styles.closeOverlay}>
      <div className={styles.closeCard}>
        <div className={styles.closeCardHead}>
          {`平仓 · ${position.symbol} · ${position.side === "long" ? "多" : "空"}`}
        </div>
        <div className={styles.closeCardNote}>
          {`持仓 ${formatInteger(held)} 股 · 可平 ${formatInteger(closable)} 股`}
          {frozen > 0 ? `（其中 ${formatInteger(frozen)} 股已被平仓竞价单冻结）` : ""}
        </div>

        {closable > 0 ? (
          <DragSlider
            value={qty}
            maximum={closable}
            minimum={0}
            step={1}
            scale="linear"
            label="平仓数量（股）"
            valueClass={styles.dragValue}
            onChange={(next) => onChange(Math.round(clampNumber(next, 0, closable)))}
          />
        ) : (
          <div className={styles.closeCardWarn}>
            当前没有可平数量：持仓已全部被平仓竞价单冻结
          </div>
        )}

        <div className={styles.closeCardNote}>
          {`平 ${formatInteger(qty)} 股（≈ ${formatWanAmount(notional)}，占持仓 ${formatPercent2(
            percentOfPosition,
          )}）`}
        </div>

        <div className={styles.closeCardActions}>
          <button
            className={styles.ratioButton}
            disabled={closable <= 0}
            onClick={() => onChange(closable)}
          >
            {closable > 0 && qty >= closable ? "全平（已拖到底）" : "全平"}
          </button>
          <button className={styles.focusClear} onClick={onCancel}>
            取消
          </button>
          <button
            className={styles.closeRow}
            disabled={!canConfirm}
            onClick={() => {
              if (canConfirm) {
                onConfirm(qty);
              }
            }}
          >
            {`确认平仓 ${formatInteger(qty)} 股`}
          </button>
        </div>
      </div>
    </div>
  );
};

interface CloseAllDialogProps {
  /** 当前持仓笔数（只用于文案，最终由 C# CloseAll 裁决）。 */
  count: number;
  onCancel: () => void;
  onConfirm: () => void;
}

/**
 * 「一键全平」的确认提示：保留原来的 `CloseAll` 通道，但玩家要求把
 * **「将平掉全部持仓」** 写在确认里，避免误点一次就清仓。
 * 同样是覆盖层（不改任何既有布局几何），只有「取消 / 确认全部平仓」两个出口。
 */
const CloseAllDialog = ({ count, onCancel, onConfirm }: CloseAllDialogProps) => {
  return (
    <div className={styles.closeOverlay}>
      <div className={styles.closeCard}>
        <div className={styles.closeCardHead}>全部平仓</div>
        <div className={styles.closeCardNote}>
          {`将平掉全部持仓（共 ${count} 笔），按各标的当前盘口价立即成交，确认后不可撤销。`}
        </div>
        <div className={styles.closeCardActions}>
          <button className={styles.focusClear} onClick={onCancel}>
            取消
          </button>
          <button className={styles.closeRow} onClick={onConfirm}>
            确认全部平仓
          </button>
        </div>
      </div>
    </div>
  );
};

const PositionsTable = ({
  positions,
  focusAssetId,
  focusAsset,
  onFocusAsset,
  onClearFocus,
  onClose,
  onCloseAuction,
  auctionAcceptsOrders,
  auctionBlockReason,
  auctionOvernight,
  blockHolder,
}: PositionsTableProps) => {
  const focusRows = focusAssetId
    ? positions.filter((position) => position.assetId === focusAssetId)
    : [];
  const fallback = focusRows.length > 0 ? focusRows[0].symbol : focusAssetId;
  const focusName = (focusAsset && focusAsset.displayName) || fallback;
  const focusSymbol = (focusAsset && focusAsset.symbol) || fallback;

  // 聚焦时空状态文案由聚焦卡片负责，不再重复一条「暂无持仓」。
  if (focusAssetId && focusRows.length === 0) {
    return (
      <PositionFocus
        displayName={focusName}
        symbol={focusSymbol}
        shares={focusAsset ? focusAsset.shares : undefined}
        rows={focusRows}
        onClear={onClearFocus}
        onCloseAuction={onCloseAuction}
        auctionAcceptsOrders={auctionAcceptsOrders}
        auctionBlockReason={auctionBlockReason}
        auctionOvernight={auctionOvernight}
        delisted={focusAsset ? focusAsset.delisted === true : undefined}
      />
    );
  }

  if (!focusAssetId && positions.length === 0) {
    return <div className={styles.emptyState}>暂无持仓</div>;
  }

  const rows = focusAssetId ? focusRows : positions;

  return (
    <>
      {focusAssetId ? (
        <PositionFocus
          displayName={focusName}
          symbol={focusSymbol}
          shares={focusAsset ? focusAsset.shares : undefined}
          rows={focusRows}
          onClear={onClearFocus}
          onCloseAuction={onCloseAuction}
          auctionAcceptsOrders={auctionAcceptsOrders}
          auctionBlockReason={auctionBlockReason}
          auctionOvernight={auctionOvernight}
          delisted={focusAsset ? focusAsset.delisted === true : undefined}
        />
      ) : null}
      {/* 两融汇总（`LEVERAGE-MARGIN-DESIGN.md` §六）：担保比例整串塞不进数量列，
          统一放这里。没有负债（全是 9999）时整行不渲染，不显示"担保 9999%"。 */}
      {(() => {
        const withRatio = rows.filter(
          (row) =>
            typeof row.collateralRatioPercent === "number" && row.collateralRatioPercent < 9999,
        );
        if (withRatio.length === 0) {
          return null;
        }
        const ratios = withRatio.map((row) => row.collateralRatioPercent as number);
        const minRatio = Math.min(...ratios);
        const dangerCount = ratios.filter((ratio) => ratio < 130).length;
        const overCount = rows.filter((row) => row.overCap === true).length;
        const tone = dangerCount > 0 ? "#e5726f" : minRatio < 150 ? "#c9964e" : "#a09b91";
        const parts = [`担保最低 ${Math.round(minRatio)}%`];
        if (dangerCount > 0) {
          parts.push(`${dangerCount} 仓低于 130%（下一交易日强平）`);
        }
        if (overCount > 0) {
          parts.push(`超限仓 ${overCount}（只减不增）`);
        }
        return (
          <div
            style={{ fontSize: 12, color: tone, padding: "2px 2px 4px" }}
            title="担保比例 = 持仓市值 ÷（融资负债 + 欠息），低于 130% 触发强制平仓；带 ! 或 * 的持仓见行内标记"
          >
            {parts.join(" · ")}
          </div>
        );
      })()}
      {/* 5% 大股东锁定（T-20261106-006）：玩家"点了平仓没反应"时，答案通常在这里。 */}
      <BlockHolderNote view={blockHolder} />
      <div className={styles.table}>
        {/* 6 列，固定列合计 44+56+124+138+68=430px，去掉列间距后合约列仍可占 ~160px，
            整体 ≤600px：平仓按钮永远在右列可见范围内。 */}
        <div className={`${styles.tableRow} ${styles.tableHead}`}>
          <span>合约</span>
          <span>方向</span>
          <span>数量</span>
          <span className={styles.numCell}>开仓→标记</span>
          <span className={styles.numCell}>浮动盈亏</span>
          {/* 占位列：与行尾「平仓」按钮同宽，否则表头会整体右移一个按钮宽 */}
          <span className={styles.closeCell} />
        </div>
        {rows.map((position) => (
          <div className={styles.tableRow} key={position.id}>
            <strong>
              <span
                className={`${styles.clickableName} ${
                  position.assetId === focusAssetId ? styles.clickableNameActive : ""
                }`}
                onClick={() => onFocusAsset(position.assetId)}
                title="点击查看该标的的持仓（再次点击取消聚焦）"
              >
                {position.symbol}
              </span>
            </strong>
            <span className={position.side === "long" ? styles.up : styles.down}>
              {position.side === "long" ? "多" : "空"}
            </span>
            {/* 数量按「万 / 亿」显示（formatSharesCompact，与总股本同一套阈值），
                精确股数放进 title（悬停可见）。
                杠杆仍并入小字；有平仓竞价单冻结时在同一行小字后追加「· 冻N」——
                冻结量用同一个单位；不新增 DOM 节点、不改变行高。 */}
            <span
              className={styles.qtyCell}
              title={
                typeof position.frozenQuantity === "number" && position.frozenQuantity > 0
                  ? `精确股数：${formatInteger(position.quantity)} 股（其中冻结 ${formatInteger(
                      position.frozenQuantity,
                    )} 股）`
                  : `精确股数：${formatInteger(position.quantity)} 股`
              }
            >
              {formatSharesCompact(position.quantity)}
              <small>
                {position.leverage.toFixed(2)}x
                {/*
                 * 担保比例：**整串放不进数量列**。
                 * 1280×800 实测 "3.00x · 担保 128% · 超限" 宽 182px、格子只有 70px，
                 * 直接溢出 8 条 spillText。所以行内只留一个标记，完整数字进表格上方汇总行。
                 */}
                {typeof position.collateralRatioPercent === "number" &&
                position.collateralRatioPercent < 130 ? (
                  <span
                    style={{ color: "#e5726f" }}
                    title={`担保 ${Math.round(position.collateralRatioPercent)}%，低于 130% 会被强制平仓`}
                  >
                    {" !"}
                  </span>
                ) : null}
                {position.overCap === true ? (
                  <span style={{ color: "#c9964e" }} title="杠杆高于当前上限的老仓：只能减不能增">
                    {" *"}
                  </span>
                ) : null}
                {typeof position.frozenQuantity === "number" && position.frozenQuantity > 0
                  ? ` · 冻${formatSharesCompact(position.frozenQuantity)}`
                  : ""}
              </small>
            </span>
            {/* 开仓价与标记价合并为一格，用箭头连接 */}
            <span className={styles.priceCell}>
              <em className={styles.priceEntry}>{formatPrice(position.entryPrice)}</em>
              <i className={styles.priceArrow}>→</i>
              <em className={styles.priceMark}>{formatPrice(position.markPrice)}</em>
            </span>
            <span
              className={`${styles.pnlCell} ${
                position.unrealizedPnl >= 0 ? styles.up : styles.down
              }`}
            >
              {formatSignedMoney(position.unrealizedPnl)}
              <small>{formatPercent(position.returnOnMargin)}</small>
            </span>
            <button
              className={`${styles.closeRow} ${styles.closeCell}`}
              onClick={() => onClose(position)}
              title="先拖动选择平仓数量，再点「确认平仓」才真正下单（不会再一点就清仓）"
            >
              平仓
            </button>
          </div>
        ))}
      </div>
    </>
  );
};

const FillsTable = ({
  fills,
  focusSymbol,
  onFocusSymbol,
}: {
  fills: FillView[];
  /** 当前聚焦标的的代码，用于高亮。 */
  focusSymbol: string;
  /** 点击成交记录里的合约名：聚焦该标的的持仓。 */
  onFocusSymbol: (symbol: string) => void;
}) => {
  if (fills.length === 0) {
    return <div className={styles.emptyState}>暂无成交记录</div>;
  }

  return (
    <div className={styles.table}>
      {/* 紧凑成交表：合约 96 + 方向 44 + 数量 56 + 价格 106 + 费用 90 + 盈亏 130 + 日 46 = 568px */}
      <div className={`${styles.tableRow} ${styles.fillGrid} ${styles.tableHead}`}>
        <span>合约</span>
        <span>方向</span>
        <span className={styles.numCell}>数量</span>
        <span className={styles.numCell}>价格</span>
        <span className={styles.numCell}>费用</span>
        <span className={styles.numCell}>已实现盈亏</span>
        <span className={styles.numCell}>日</span>
      </div>
      {fills.map((fill) => (
        <div className={`${styles.tableRow} ${styles.fillGrid}`} key={fill.id}>
          <strong>
            <span
              className={`${styles.clickableName} ${
                fill.symbol === focusSymbol ? styles.clickableNameActive : ""
              }`}
              onClick={() => onFocusSymbol(fill.symbol)}
              title="点击查看该标的的持仓（再次点击取消聚焦）"
            >
              {fill.symbol}
            </span>
            <small>{fill.action}</small>
          </strong>
          <span className={fill.side === "long" ? styles.up : styles.down}>
            {fill.side === "long" ? "多" : "空"}
          </span>
          {/* 数量列只有 70px（19px 字号实测）：原始股数 `12500000` 宽 84px 会压到右边
              「价格」列（audit 报 spillText ×40）。改「万 / 亿」后 `1,250 万` 63px；
              精确股数进 title，不缩字号、不改列宽。 */}
          <span
            className={styles.numCell}
            title={`精确股数：${formatInteger(fill.quantity)} 股`}
          >
            {formatSharesCompact(fill.quantity)}
          </span>
          <span className={styles.numCell}>{formatPrice(fill.price)}</span>
          <span className={styles.numCell}>{formatMoney(fill.fee)}</span>
          <span
            className={`${styles.pnlCell} ${
              fill.realizedPnl >= 0 ? styles.up : styles.down
            }`}
          >
            {formatSignedMoney(fill.realizedPnl)}
          </span>
          <span className={styles.dayCell}>{fill.dayIndex}</span>
        </div>
      ))}
    </div>
  );
};

const FactorsGrid = ({ factors }: { factors: FactorView[] }) => (
  <div className={styles.factorGrid}>
    {factors.map((factor) => (
      <div className={styles.factorRow} key={factor.factor}>
        <div className={styles.factorHeader}>
          <span>{factor.label}</span>
          <strong className={factor.value >= 0 ? styles.up : styles.down}>
            {factor.value.toFixed(2)}
          </strong>
        </div>
        <div className={styles.factorTrack}>
          <span
            className={factor.value >= 0 ? styles.factorUp : styles.factorDown}
            style={{ width: `${Math.min(100, factor.impact * 40)}%` }}
          />
        </div>
      </div>
    ))}
  </div>
);

/* ---------- 突发事件（契约 §十 v1.4）---------- */

/**
 * 模式按钮行（**按钮列表**；严禁 `<select>`/`<option>` —— cohtml 的 DOM 没有
 * `options` 集合，react-dom 客户端挂载时会读它，整个面板会崩）。
 */
const EVENT_MODES: { id: string; label: string }[] = [
  { id: "off", label: "关闭" },
  { id: "random", label: "随机发生" },
  { id: "manual", label: "玩家控制" },
];

const EVENT_MODE_HINTS: Record<string, string> = {
  off: "不自动产生突发事件：行情只受城市因子与买卖冲击影响（大盘事件仍可用上方按钮手动触发）。",
  random: "个股 / 板块按概率自动发生（当日 15%、间隔至少 2 日、每日最多 1 个）；大盘级只由玩家手动触发。",
  manual: "只由玩家手动触发：在下方选事件与目标点「触发事件」；大盘级用上方「触发大盘事件」。",
};

/** 事件目录行高 / 目标行高（与 CSS 里的 min-height 一致；字体缩放时两处一起改）。
 *  2026-10 字体放大 +25%：34 → 43。 */
const EVENT_OPTION_ROW_HEIGHT = 43;
const EVENT_OPTION_VISIBLE_ROWS = 8;
const EVENT_OPTION_MAX_HEIGHT = EVENT_OPTION_ROW_HEIGHT * EVENT_OPTION_VISIBLE_ROWS;
const EVENT_TARGET_ROW_HEIGHT = 43;
const EVENT_TARGET_VISIBLE_ROWS = 10;
const EVENT_TARGET_MAX_HEIGHT = EVENT_TARGET_ROW_HEIGHT * EVENT_TARGET_VISIBLE_ROWS;

/** 快照里没有突发事件字段时（旧版 C#）当作空列表，界面不会因为 undefined 崩。 */
const safeMarketEvents = (events: MarketEventView[] | undefined): MarketEventView[] =>
  Array.isArray(events) ? events : [];

const safeMarketEventOptions = (
  options: MarketEventOptionView[] | undefined,
): MarketEventOptionView[] => (Array.isArray(options) ? options : []);

/** 模式文案归一：任何意外值都按 random（与领域层 MarketEventMode.Normalize 同口径）。 */
const normalizeEventMode = (mode: string) =>
  mode === "off" || mode === "manual" ? mode : "random";

const eventScopeLabel = (scope: string) =>
  scope === "asset" ? "单标的" : scope === "sector" ? "行业板块" : "全市场";

const eventDirectionLabel = (direction: number) => (direction >= 0 ? "利好" : "利空");

const eventModeLabel = (mode: string) => {
  const found = EVENT_MODES.find((item) => item.id === normalizeEventMode(mode));
  return found ? found.label : "随机发生";
};

/** 突发事件行：名称 · 作用域 · 目标 · 方向 · 剩余时长 · 当前累计影响。 */
const MarketEventRow = ({
  event,
  assets,
}: {
  event: MarketEventView;
  assets: AssetQuote[];
}) => {
  const targetAsset = event.target
    ? assets.find((asset) => asset.id === event.target)
    : undefined;
  const targetLabel = event.target ? (targetAsset ? targetAsset.displayName : event.target) : "全市场";
  const impactPercent = (Number.isFinite(event.appliedImpact) ? event.appliedImpact : 0) * 100;
  // 单标的事件：用「累计影响 × 该标的市值」给出等值金额（数量级参考，故带「≈」）。
  const equivalentAmount =
    targetAsset && Number.isFinite(targetAsset.marketCap)
      ? Math.abs(Number.isFinite(event.appliedImpact) ? event.appliedImpact : 0) *
        targetAsset.marketCap
      : 0;

  return (
    <div className={styles.eventRow}>
      <div className={styles.eventRowTop}>
        <span className={`${styles.eventName} ${toneClass(event.direction, styles)}`}>
          {event.name}
        </span>
        <span className={`${styles.eventDir} ${toneClass(event.direction, styles)}`}>
          {eventDirectionLabel(event.direction)} {formatPercent2(event.magnitudePercent)}
        </span>
      </div>
      <div className={styles.eventMeta}>
        <span className={styles.eventTag}>{eventScopeLabel(event.scope)}</span>
        <span className={styles.eventTag}>目标 {targetLabel}</span>
        <span className={styles.eventTag}>剩余 {Math.max(0, Math.round(event.remainingDays))} 日</span>
        <span className={styles.eventTag}>
          累计影响 {formatPercent(impactPercent)}
        </span>
        {equivalentAmount > 0 && (
          <span className={styles.eventTag}>≈ {formatMoney(equivalentAmount)}</span>
        )}
      </div>
    </div>
  );
};

interface MarketEventPanelProps {
  mode: string;
  events: MarketEventView[];
  options: MarketEventOptionView[];
  assets: AssetQuote[];
  onSetMode: (mode: string) => void;
  onTrigger: (eventId: string, targetAssetId: string) => void;
  /** 玩家手动触发一个**大盘级**事件（v0.6.3：大盘事件只由玩家触发，不再自动发生）。 */
  onTriggerMarketWide: () => void;
}

/**
 * 「事件」页签：突发事件模式三态 + 生效中列表 + （玩家控制模式下）手动触发。
 *
 * 放在右栏与「持仓 / 成交 / 资金 / 交易所 / 城市因子」同级：
 *  1. 它和「交易所」一样是**控制面板**（会改市场状态），塞进只读的「城市因子」页会被埋没；
 *  2. 左栏（标的列表 + 关键数据 + 爆仓数据）与中栏（行情 + K 线 + 市民分布）宽度固定，
 *     新增页签只占右栏内部空间，不动三栏骨架；
 *  3. 页签行本就是 `flex: 1 1 0` 均分，多一个「事件」在 800px 下仍有余量（不需要换行）。
 * 两个长列表（事件目录 8 项、目标标的 30+ 项）复用与标的栏同一个 `OffsetScroll`
 * （同一套拖动/止位/自适应实现），不再写第二套滚动。
 */
const MarketEventPanel = ({
  mode,
  events,
  options,
  assets,
  onSetMode,
  onTrigger,
  onTriggerMarketWide,
}: MarketEventPanelProps) => {
  const [pickedEventId, setPickedEventId] = useState("");
  const [pickedTargetId, setPickedTargetId] = useState("");
  const safeMode = normalizeEventMode(mode);
  const picked = options.find((option) => option.id === pickedEventId) || null;
  const needsTarget = picked !== null && picked.scope === "asset";
  const targetLabel = picked
    ? picked.scope === "asset"
      ? "单标的（请在下方选择目标）"
      : picked.scope === "sector"
        ? `板块 ${picked.sector}（由事件定义固定）`
        : "全市场（由事件定义固定）"
    : "—";
  const canTrigger = picked !== null && (!needsTarget || pickedTargetId.length > 0);

  return (
    <section className={styles.eventSection}>
      <div className={styles.sectionTitle}>突发事件</div>

      {/* 模式三态：按钮列表（禁用 <select>） */}
      <div className={styles.eventModeRow}>
        <span className={styles.eventModeLabel}>模式</span>
        <div className={styles.kindSwitch}>
          {EVENT_MODES.map((item) => (
            <button
              key={item.id}
              className={safeMode === item.id ? styles.kindActive : ""}
              onClick={() => onSetMode(item.id)}
            >
              {item.label}
            </button>
          ))}
        </div>
        <span className={styles.eventModeValue}>{eventModeLabel(safeMode)}</span>
      </div>
      <div className={styles.eventModeHint}>{EVENT_MODE_HINTS[safeMode]}</div>

      {/* 玩家手动触发「大盘级」事件（v0.6.3 玩家要求：大盘事件**只由玩家触发**）。
          位置：事件页签顶部（模式行下方、生效中列表上方）。
          样式**全部复用**既有类（.eventActionRow / .eventTrigger / .eventHintText），
          不新增任何宽度、高度或配色 ⇒ 布局几何不变（只是列表上方多一行既有尺寸的按钮行）。
          点击 ⇒ 领域层从大盘目录 8 条里按权重抽一条并立即施加到全市场，
          事件名 + 方向 + 幅度由 C# 写进 statusMessage（状态条显示）。 */}
      <div className={styles.eventActionRow}>
        <button className={styles.eventTrigger} onClick={onTriggerMarketWide}>
          触发大盘事件
        </button>
        <span className={styles.eventHintText}>
          从大盘级目录 8 条（4 利好 / 4 利空）按权重抽一条，立即施加到全市场；
          受同时生效上限 64 个约束
        </span>
      </div>

      {/* 生效中列表 */}
      <div className={styles.blockHead}>
        <span className={styles.blockTitle}>生效中</span>
        <span className={styles.blockSub}>
          共 {events.length} 个 · 同时生效上限 64 个
        </span>
      </div>
      {events.length === 0 ? (
        <div className={styles.emptyState}>当前没有生效中的突发事件</div>
      ) : (
        <div className={styles.eventList}>
          {events.map((event, index) => (
            <MarketEventRow
              key={`${event.id}-${event.target}-${index}`}
              event={event}
              assets={assets}
            />
          ))}
        </div>
      )}

      {/* 手动触发：只在「玩家控制」模式出现 */}
      {safeMode === "manual" && (
        <div className={styles.eventManual}>
          <div className={styles.blockHead}>
            <span className={styles.blockTitle}>手动触发</span>
            <span className={styles.blockSub}>选事件 → 选目标 → 触发</span>
          </div>

          {options.length === 0 ? (
            <div className={styles.eventHintText}>
              事件目录暂不可用（快照里没有 marketEventOptions）。
            </div>
          ) : (
            <OffsetScroll maxHeight={EVENT_OPTION_MAX_HEIGHT}>
              <div className={styles.pickList}>
                {options.map((option) => (
                  <button
                    key={option.id}
                    className={`${styles.pickRow} ${
                      option.id === pickedEventId ? styles.pickRowActive : ""
                    }`}
                    onClick={() => {
                      setPickedEventId(option.id);
                      if (option.scope !== "asset") {
                        setPickedTargetId("");
                      }
                    }}
                  >
                    <span className={styles.pickName}>
                      {option.name}
                      <small className={styles.pickMeta}>
                        {eventScopeLabel(option.scope)}
                        {option.scope === "sector" && option.sector ? ` · ${option.sector}` : ""}
                      </small>
                    </span>
                    <span className={`${styles.pickValue} ${toneClass(option.direction, styles)}`}>
                      {eventDirectionLabel(option.direction)} {formatPercent2(option.magnitudePercent)}
                      <small className={styles.pickMeta}> · {option.durationDays} 日</small>
                    </span>
                  </button>
                ))}
              </div>
            </OffsetScroll>
          )}

          <div className={styles.eventTargetLine}>
            <span className={styles.eventModeLabel}>目标</span>
            <span className={styles.eventTargetValue}>{targetLabel}</span>
          </div>

          {needsTarget && (
            <OffsetScroll maxHeight={EVENT_TARGET_MAX_HEIGHT}>
              <div className={styles.pickList}>
                {assets.map((asset) => (
                  <button
                    key={asset.id}
                    className={`${styles.pickRow} ${
                      asset.id === pickedTargetId ? styles.pickRowActive : ""
                    }`}
                    onClick={() => setPickedTargetId(asset.id)}
                  >
                    <span className={styles.pickName}>
                      {asset.displayName}
                      <small className={styles.pickMeta}> {asset.symbol}</small>
                    </span>
                    <span className={`${styles.pickValue} ${toneClass(asset.change, styles)}`}>
                      {formatPrice(asset.price)}
                    </span>
                  </button>
                ))}
              </div>
            </OffsetScroll>
          )}

          <div className={styles.eventActionRow}>
            <button
              className={`${styles.eventTrigger} ${
                canTrigger ? "" : styles.eventTriggerDisabled
              }`}
              disabled={!canTrigger}
              onClick={() => {
                if (picked && canTrigger) {
                  onTrigger(picked.id, needsTarget ? pickedTargetId : "");
                }
              }}
            >
              触发事件
            </button>
            <span className={styles.eventHintText}>
              {picked
                ? `已选：${picked.name}${needsTarget && pickedTargetId ? " → " + pickedTargetId : ""}`
                : "尚未选择事件"}
            </span>
          </div>

          <div className={styles.eventNote}>
            冲击按市值归一：幅度先换算成等值名义订单，再走与玩家下单**同一条**冲击公式，
            因此天然有界并受涨跌停约束；影响记在独立通道上，每 tick 自然消退。
          </div>
        </div>
      )}
    </section>
  );
};

/** 爆仓风险着色：≥100 红、≥70 黄、否则绿。 */const riskToneClass = (percent: number, classes: Record<string, string>) => {
  if (!Number.isFinite(percent)) {
    return classes.riskLow;
  }
  if (percent >= 100) {
    return classes.riskHigh;
  }
  if (percent >= 70) {
    return classes.riskWarn;
  }
  return classes.riskLow;
};

/**
 * 市民持仓分布：按 citizenSharePercent 降序，两列排布。
 * 条形用 div + width:%（无 Grid、无 min()/max()），填充宽度 = share / maxShare × 100%。
 *
 * 交互：点击每行的**标的名** → 右侧面板切到「持仓」页并聚焦该标的
 * （与左栏标的列表里的名称点击行为一致）。
 */
const CitizenDistribution = ({
  assets,
  focusAssetId,
  onFocusAsset,
}: {
  assets: AssetQuote[];
  focusAssetId: string;
  onFocusAsset: (assetId: string) => void;
}) => {
  const sectionRef = useRef<any>(null);
  const viewportRef = useRef<any>(null);
  const gridRef = useRef<any>(null);
  const [available, setAvailable] = useState(0);

  const rows = assets
    .filter((asset) => Number.isFinite(asset.citizenSharePercent))
    .slice()
    .sort((a, b) => b.citizenSharePercent - a.citizenSharePercent);
  const maxShare = rows.reduce(
    (peak, asset) => Math.max(peak, asset.citizenSharePercent || 0),
    0,
  );
  const totalShare = rows.reduce((sum, asset) => sum + (asset.citizenSharePercent || 0), 0);

  /**
   * 可视高度 = **由现有布局决定**（本区块剩余空间），不由内容撑开：
   * `.distSection` 是 `flex: 1 1 auto; min-height: 0; overflow: hidden`，
   * 高度由中栏剩余空间给出；这里量出「区块高 − 标题行高」交给 OffsetScroll 当上限。
   * 因此字体/行高一变（例如整体放大字号），上限自动跟着变，不需要再维护一个 19×38 那样的常量。
   */
  useEffect(() => {
    const read = () => {
      const section: any = sectionRef.current;
      if (!section) {
        return;
      }
      const head = section.firstElementChild;
      const headHeight = head && head.className && String(head.className).indexOf("blockHead") >= 0
        ? head.offsetHeight || 0
        : 0;
      // clientHeight 含 padding，因此还要减掉区块自身的上内边距（否则列表会比可视高度多出这一截）
      const paddingTop =
        typeof getComputedStyle === "function"
          ? parseFloat(getComputedStyle(section).paddingTop) || 0
          : 0;
      const next = Math.max(0, (section.clientHeight || 0) - headHeight - paddingTop);
      setAvailable((current) => (current === next ? current : next));
    };
    const timer = setInterval(read, 500);
    const first = setTimeout(read, 0);
    return () => {
      clearTimeout(first);
      clearInterval(timer);
    };
  }, []);

  // 几何诊断（一次性，800ms 后布局稳定）：给"这条滚动条到底能不能滚"留下可核对的数据。
  useEffect(() => {
    const timer = setTimeout(() => {
      const grid: any = gridRef.current;
      const view: any = viewportRef.current;
      if (!grid) {
        return;
      }
      const contentHeight = grid.offsetHeight || grid.scrollHeight || 0;
      const viewHeight = view ? view.clientHeight || 0 : 0;
      console.log(
        "[FinanceExchange] citizenDist contentH=" +
          contentHeight +
          " viewH=" +
          viewHeight +
          " maxOffset=" +
          Math.max(0, contentHeight - viewHeight) +
          " rows=" +
          rows.length,
      );
    }, 800);
    return () => clearTimeout(timer);
  }, [rows.length]);

  const listHeight = available > 0 ? available : MEASURED_VIEW_FALLBACK_HEIGHT;

  return (
    <section className={styles.distSection} ref={sectionRef}>
      <div className={styles.blockHead}>
        <span className={styles.blockTitle}>市民持仓分布</span>
        <span className={styles.blockSub}>
          市民持仓量占全部市民持仓的比例 · 合计 100% · 点击标的名可查看自己的持仓
        </span>
      </div>
      {rows.length === 0 || totalShare <= 0 ? (
        <div className={styles.distEmpty}>暂无市民持仓数据</div>
      ) : (
        /* 与左侧标的栏**同一个** OffsetScroll：拖动滑块（主路径）/ 点击轨道定位 /
           ▲▼ 翻页 / 滚轮作为附加路径；止位与内容增减自适应都由它统一处理。
           旧实现用的 ScrollArea 的轨道与滑块**没有绑定任何拖动处理器**（纯装饰），
           只能靠原生 overflow-y 的滚轮与两个 11×15px 的小箭头 ⇒ 玩家"
           拖不动/点了没反应"。 */
        <OffsetScroll maxHeight={listHeight} viewportRef={viewportRef}>
          <div className={styles.distGrid} ref={gridRef}>
            {rows.map((asset) => {
              const share = Number.isFinite(asset.citizenSharePercent)
                ? asset.citizenSharePercent
                : 0;
              const barWidth = maxShare > 0 ? (share / maxShare) * 100 : 0;
              const nameClass = [
                styles.distName,
                styles.clickableName,
                asset.id === focusAssetId ? styles.clickableNameActive : "",
              ]
                .filter(Boolean)
                .join(" ");
              return (
                <div className={styles.distRow} key={asset.id}>
                  <div className={styles.distTop}>
                    <span
                      className={nameClass}
                      onClick={() => onFocusAsset(asset.id)}
                      title="点击查看该标的的持仓（再次点击取消聚焦）"
                    >
                      {asset.displayName}
                      <small>{asset.symbol}</small>
                    </span>
                    <strong className={styles.distValue}>{formatPercent2(share)}</strong>
                  </div>
                  <div className={styles.distTrack}>
                    <span className={styles.distFill} style={{ width: `${barWidth}%` }} />
                  </div>
                  <div className={styles.distSub}>
                    占未平仓 {formatPercent2(asset.citizenFloatPercent)}
                  </div>
                </div>
              );
            })}
          </div>
        </OffsetScroll>
      )}
    </section>
  );
};

/**
 * 爆仓数据：与关键数据网格同风格的小格统计（2 列）。
 * 口径：维持保证金 = Σ|开仓价 × 数量 × 乘数| × 0.35，权益 < 维持保证金即强平。
 */
const LiquidationPanel = ({ stats }: { stats: LiquidationStats }) => {
  const safe = stats || {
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

  return (
    <section className={styles.liqSection}>
      <div className={styles.blockHead}>
        <span className={styles.blockTitle}>爆仓数据</span>
      </div>
      <div className={styles.metricsGrid}>
        <MetricCell
          label="累计爆仓次数"
          value={Math.round(safe.count).toString()}
        />
        <MetricCell
          label="累计爆仓金额"
          value={formatMoney(safe.totalNotional)}
        />
        <MetricCell
          label="累计爆仓亏损"
          value={formatMoney(safe.totalLoss)}
          tone={styles.down}
        />
        <MetricCell
          label="最近爆仓"
          value={
            safe.lastDayIndex < 0
              ? "—"
              : `${safe.lastSymbol || "—"} · 第 ${safe.lastDayIndex} 日`
          }
        />
        <MetricCell
          label="爆仓风险"
          value={formatPercent2(safe.riskPercent)}
          tone={riskToneClass(safe.riskPercent, styles)}
        />
        <MetricCell label="风险标的" value={safe.riskSymbol || "—"} />
        <MetricCell
          label="已达强平"
          value={`${Math.round(safe.atRiskCount)} 个持仓`}
        />
      </div>
      <div className={styles.liqNote}>
        维持保证金 = Σ|开仓价×数量×乘数|×35%，权益低于它即强制平仓
      </div>
    </section>
  );
};

interface AccountSummaryProps {
  account: {
    equity: number;
    cash: number;
    marginUsed: number;
    availableMargin: number;
    realizedPnl: number;
    unrealizedPnl: number;
    totalFees: number;
    serviceFeeIncome: number;
    marginCall: boolean;
    /** 融资口径（`LEVERAGE-MARGIN-DESIGN.md`）：旧快照没有 ⇒ 不显示融资行。 */
    financeRatePercent?: number;
    financeDebt?: number;
    financeInterestPaid?: number;
    financeInterestToday?: number;
    /** 期初本金（`account.startingCapital`）：战绩行的分母。旧快照可能没有 ⇒ 0 ⇒ 整行不显示。 */
    startingCapital?: number;
  };
  /**
   * 大盘基准收益率（小数，0.051 = +5.1%）=（指数现值 − 基期值）÷ 基期值。
   * 传 `undefined` 表示拿不到指数 ⇒ 只显示我的收益、不显示对比（不是显示 0%）。
   */
  benchmarkReturn?: number;
  /**
   * 交易所账户余额（契约「拆账」）：钱包软上限 190 亿之外的钱。
   * 旧版 C# 快照没有这个字段 ⇒ 传 0（界面与拆分前完全一致）。
   */
  exchangeReserve: number;
  tradingFeePercent: number;
  translate: (id: string, fallback: string) => string;
  onCloseAll: () => void;
}

const AccountSummary = ({
  account,
  exchangeReserve,
  tradingFeePercent,
  benchmarkReturn,
  translate,
  onCloseAll,
}: AccountSummaryProps) => {
  // 拆账口径：现金 = 游戏内钱包（上限约 200 亿），交易所账户 = 超出软上限的部分。
  const reserve = Math.max(0, exchangeReserve || 0);
  const totalAssets = account.cash + reserve;
  // 融资口径兜底：旧快照没有这两个键时按「8% / 今日 0」显示，但**只有负债 > 0 才渲染这一行**。
  const financeRate =
    typeof account.financeRatePercent === "number" ? account.financeRatePercent : 8;
  const financeToday =
    typeof account.financeInterestToday === "number" ? account.financeInterestToday : 0;

  /**
   * 战绩对比（玩法反馈闭环）：这个模组有 17 种玩法，但账户区只给绝对金额 ——
   * 「赚了 12 亿」在 345 亿的账户上到底算好还是差？**没有基准就没有答案**。
   *
   * 口径：我的收益用**盈亏**（已实现 + 未结算）÷ 期初本金，而不是 equity 的增长 ——
   * equity 会被银行存取款、交易所账户拆账污染，那不是"投资成绩"。
   * 大盘用指数相对基期价的涨幅（与「因子」页读同一个数）。
   * 任一侧缺失（老存档没有 startingCapital / 没有指数）就降级，绝不显示 NaN%。
   */
  const startingCapital = typeof account.startingCapital === "number" ? account.startingCapital : 0;
  const hasPerformance = startingCapital > 0;
  const myReturn = hasPerformance
    ? (account.realizedPnl + account.unrealizedPnl) / startingCapital
    : 0;
  const hasBenchmark = typeof benchmarkReturn === "number" && isFinite(benchmarkReturn);
  const excessReturn = myReturn - (hasBenchmark ? (benchmarkReturn as number) : 0);
  // A 股习惯：正 = 红、负 = 绿（与持仓表一致）。
  const returnTone = (value: number) => (value > 0 ? "#e5726f" : value < 0 ? "#3f9e6a" : "#a09b91");
  const signedPct = (value: number) =>
    (value > 0 ? "+" : value < 0 ? "−" : "") + Math.abs(value * 100).toFixed(1) + "%";

  return (
    <section className={styles.accountSection}>
      <div className={styles.sectionTitle}>交易账户</div>
      <div className={styles.equityValue}>{formatMoney(account.equity)}</div>
      {hasPerformance ? (
        <div
          style={{
            display: "flex",
            alignItems: "center",
            flexWrap: "wrap",
            gap: 10,
            fontSize: 12,
            color: "#a09b91",
            marginTop: -2,
            marginBottom: 6,
          }}
          title="我的收益 =（已实现 + 未结算）÷ 期初本金；大盘 = 综合指数相对基期价的涨幅；两者之差就是超额收益"
        >
          <span style={{ color: returnTone(myReturn) }}>{"我的收益 " + signedPct(myReturn)}</span>
          {hasBenchmark ? (
            <span>{"大盘 " + signedPct(benchmarkReturn as number)}</span>
          ) : null}
          {hasBenchmark ? (
            <span style={{ color: returnTone(excessReturn), fontWeight: 600 }}>
              {(excessReturn >= 0 ? "跑赢 " : "跑输 ") + Math.abs(excessReturn * 100).toFixed(1) + " 个点"}
            </span>
          ) : null}
        </div>
      ) : null}
      <div className={styles.accountGrid}>
        <SmallStat label="可用" value={formatMoney(account.availableMargin)} />
        <SmallStat label="保证金" value={formatMoney(account.marginUsed)} />
        <SmallStat
          label="未结算"
          value={formatSignedMoney(account.unrealizedPnl)}
          tone={account.unrealizedPnl >= 0 ? "up" : "down"}
        />
        <SmallStat
          label="已实现"
          value={formatSignedMoney(account.realizedPnl)}
          tone={account.realizedPnl >= 0 ? "up" : "down"}
        />
        <SmallStat label="服务费收入" value={formatMoney(account.serviceFeeIncome)} />
        <SmallStat label="现金" value={formatMoney(account.cash)} />
        <SmallStat label="交易所账户" value={formatMoney(reserve)} />
        <SmallStat label="总资产" value={formatMoney(totalAssets)} />
      </div>
      {reserve > 0 && (
        <div className={styles.liqNote}>
          超出游戏上限的部分存于交易所账户 · 总资产 = 现金 + 交易所账户
        </div>
      )}
      <div className={styles.feeLine}>
        <span>{translate("FinanceExchange.UI.FeeRate", "交易手续费率")}</span>
        <strong>{formatFeePercent(tradingFeePercent)}</strong>
      </div>
      {/* 融资行：**只有真有负债才显示**。显示 0 会被误读成"借了钱但利息为零"。 */}
      {typeof account.financeDebt === "number" && account.financeDebt > 0 ? (
        <div className={styles.feeLine}>
          <span>
            {`融资 ${formatFeePercent(financeRate)} · 负债 ${formatMoney(account.financeDebt)}`}
          </span>
          <strong>{`今日利息 ${formatMoney(financeToday)}`}</strong>
        </div>
      ) : null}
      {account.marginCall && <div className={styles.marginAlert}>保证金不足</div>}
      <div className={styles.accountActions}>
        <button onClick={onCloseAll}>全部平仓</button>
      </div>
    </section>
  );
};
  
  /**
   * 「交割日」区块用到的行高常量（与 CSS 里的 min-height / gap 一致；字体缩放时两处一起改）。
   * 记录行沿用 `.pickRow` 的 43px（34 × 1.25 取整），行间距 8px。
   * 上限 = 5 行 + 4 个行间距 = 5×43 + 4×8 = 247px（正好完整显示 5 条，超出改用内部滚动）。
   */
  const SETTLEMENT_RECORD_ROW_HEIGHT = 43;
  const SETTLEMENT_RECORD_GAP = 8;
  const SETTLEMENT_VISIBLE_RECORDS = 5;
  const SETTLEMENT_RECORDS_MAX_HEIGHT =
    SETTLEMENT_RECORD_ROW_HEIGHT * SETTLEMENT_VISIBLE_RECORDS +
    SETTLEMENT_RECORD_GAP * (SETTLEMENT_VISIBLE_RECORDS - 1);
  /** 进入预警的天数阈值（N ≤ 3）。 */
  const SETTLEMENT_WARNING_DAYS = 3;
  
  /**
   * 交割日字段是否可用。
   * 旧版 C# 快照没有这几个 key ⇒ 保持 undefined ⇒ **整块隐藏**（优雅降级，不崩）。
   * 用 typeof 判存在（不用真值判断：`settlementEnabled: false` 是合法状态，不能当缺失）。
   */
  const hasSettlementFields = (snapshot: ExchangeSnapshot): boolean =>
    typeof snapshot.settlementEnabled === "boolean" &&
    typeof snapshot.settlementDaysUntilNext === "number" &&
    typeof snapshot.settlementEstimateCount === "number" &&
    typeof snapshot.settlementEstimateNotional === "number" &&
    typeof snapshot.settlementPendingCount === "number" &&
    Array.isArray(snapshot.settlementRecords);
  
  const safeSettlementRecords = (
    records: SettlementRecordView[] | undefined,
  ): SettlementRecordView[] => (Array.isArray(records) ? records : []);
  
  const numberOf = (value: number | undefined, fallback: number): number =>
    typeof value === "number" && Number.isFinite(value) ? value : fallback;
  
  interface SettlementPanelProps {
    enabled: boolean;
    daysUntilNext: number;
    estimateCount: number;
    estimateNotional: number;
    pendingCount: number;
    records: SettlementRecordView[];
  }

  /** 政策评估卡片（第一批 ②）：只接一个数组，缺数据就是空数组。 */
  interface PolicyImpactPanelProps {
    rows: PolicyImpactRowView[] | undefined;
  }

  /** 持仓集中度卡片（第一批 ④）：接标的数组，自己排序取前 N。 */
  interface ConcentrationPanelProps {
    assets: AssetQuote[] | undefined;
  }

  /** 分红卡片（第二批 ⑥）：只要一串派息记录，缺数据就是空数组。 */
  interface DividendPanelProps {
    rows: DividendRowView[] | undefined;
  }

  /** 并购套利卡片（第二批 ⑦）：只要一串套利窗口记录，缺数据就是空数组。 */
  interface MergerArbitragePanelProps {
    rows: MergerArbitrageRowView[] | undefined;
  }

  /** 公司行动提议卡片（第一批 ③ 收敛版）：只要持仓 + 标的表 + 结果文案。 */
  interface CapitalActionPanelProps {
    positions: PositionView[] | undefined;
    assets: AssetQuote[] | undefined;
    status: string | undefined;
  }
  
  /**
   * 交割日（结算）区块：
   *  - 倒计时 `距交割日 N 天`；**N ≤ 3** 时醒目预警，且文案必须写明**「不含你的持仓」**
   *    （玩家持仓永不被结算，不写清会被误以为自己的仓位要被动）；
   *  - `settlementPendingCount > 0` 时给「结算进行中」状态；
   *  - 最近交割记录：日期 / 标的数 / 总金额 / 净影响（负值 = 净卖出压价，用下跌样式）；
   *    数组本身**旧的在前**，直接按顺序渲染；列表复用 OffsetScroll（高度按行高 × 可见行数）；
   *  - 没有记录 ⇒ 「暂无交割记录」；`settlementEnabled=false` 或倒计时 -1 ⇒ 「交割日已关闭」。
   */
  const SettlementPanel = ({
    enabled,
    daysUntilNext,
    estimateCount,
    estimateNotional,
    pendingCount,
    records,
  }: SettlementPanelProps) => {
    const closed = !enabled || daysUntilNext < 0;
    const warning = !closed && daysUntilNext <= SETTLEMENT_WARNING_DAYS;
    const pending = pendingCount > 0;
  
    return (
      <section className={styles.settlementSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>交割日</span>
          <span className={styles.blockSub}>每 30 游戏日结算一次 · 玩家持仓豁免</span>
        </div>
        {closed ? (
          <div className={styles.settlementClosed}>交割日已关闭（可在设置中重新开启）</div>
        ) : (
          <>
            <div
              className={
                warning
                  ? `${styles.settlementCountdown} ${styles.settlementCountdownWarn}`
                  : styles.settlementCountdown
              }
            >
              <span className={styles.settlementDays}>距交割日 {daysUntilNext} 天</span>
              {warning && <span className={styles.settlementFlag}>即将交割</span>}
            </div>
            <div
              className={warning ? styles.settlementWarning : styles.settlementEstimate}
            >
              {warning ? `${daysUntilNext} 天后为交割日：` : ""}
              预计结算 {estimateCount} 个标的 / 共 {formatMoney(estimateNotional)}
              （不含你的持仓）
            </div>
            {pending && (
              <div className={styles.settlementPending}>
                结算进行中：剩余 {pendingCount} 项
              </div>
            )}
          </>
        )}
  
        {records.length === 0 ? (
          <div className={styles.emptyState}>暂无交割记录</div>
        ) : (
          <OffsetScroll maxHeight={SETTLEMENT_RECORDS_MAX_HEIGHT}>
            <div className={styles.settlementList}>
              {records.map((record, index) => (
                <div className={styles.settlementRow} key={`${record.dayIndex}-${index}`}>
                  <span className={styles.settlementDay}>第 {record.dayIndex} 天</span>
                  <span className={styles.settlementMeta}>{record.assetCount} 个标的</span>
                  <span className={styles.settlementNotional}>
                    {formatMoney(record.totalNotional)}
                  </span>
                  <span
                    className={
                      record.netImpactPercent < 0
                        ? `${styles.settlementImpact} ${styles.down}`
                        : `${styles.settlementImpact} ${styles.up}`
                    }
                  >
                    {formatPercent(record.netImpactPercent)}
                  </span>
                </div>
              ))}
            </div>
          </OffsetScroll>
        )}
      </section>
    );
  };
  
  /**
   * **政策评估**（玩法建议书第一批 ②）。
   *
   * 事故：监管页改涨跌停 / 印花税之后，界面只在「当下」跳一下数字，
   * 玩家不知道改完市场到底怎么了 ⇒ 所有政策调整都是盲调。
   *
   * 数据全部由 C# 的 `PolicyImpactRules` 算好（`ext.policyImpact`，契约 B）：
   * 生效前 20 日 vs 生效后 20 日的**全市场日均成交量**与**指数日收益波动**。
   * 界面只做展示、不做任何统计 —— 也**不新增任何 CSS 类**（复用交割日区块的样式），
   * 因此不会动到既有布局几何。
   */
  const POLICY_ROWS_MAX_HEIGHT = 108;

  const PolicyImpactPanel = ({ rows }: PolicyImpactPanelProps) => {
    const list = rows ?? [];
    return (
      <section className={styles.settlementSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>政策评估</span>
          <span className={styles.blockSub}>生效前 20 日 vs 生效后 20 日 · 全市场量能 / 指数波动</span>
        </div>
        {list.length === 0 ? (
          <div className={styles.emptyState}>
            还没有改过政策 · 改一次涨跌停 / 印花税 / 杠杆，这里会给出前后对比
          </div>
        ) : (
          <OffsetScroll maxHeight={POLICY_ROWS_MAX_HEIGHT}>
            <div className={styles.settlementList}>
              {list.map((row, index) => {
                const enough =
                  numberOf(row.policyDaysBefore, 0) >= 3 && numberOf(row.policyDaysAfter, 0) >= 3;
                const volumeChange = numberOf(row.policyVolumeChange, 0);
                const volatilityChange = numberOf(row.policyVolatilityChange, 0);
                return (
                  <div className={styles.settlementRow} key={`${row.policyKey}-${row.policyDay}-${index}`}>
                    <span className={styles.settlementDay}>第 {numberOf(row.policyDay, 0)} 天</span>
                    <span className={styles.settlementMeta}>
                      {row.policyLabel} → {row.policyValue}
                    </span>
                    <span className={styles.settlementNotional}>
                      {enough ? `量 ${formatPercent(volumeChange)}` : "量 —"}
                    </span>
                    <span
                      className={
                        !enough
                          ? styles.settlementImpact
                          : volatilityChange < 0
                            ? `${styles.settlementImpact} ${styles.down}`
                            : `${styles.settlementImpact} ${styles.up}`
                      }
                    >
                      {enough ? `波 ${formatPercent(volatilityChange)}` : "波 —"}
                    </span>
                  </div>
                );
              })}
            </div>
          </OffsetScroll>
        )}
      </section>
    );
  };

  /**
   * **持仓集中度**（玩法建议书第一批 ④）。
   *
   * 事故：`citizenFloatPercent`（市民持仓占该标的流通市值）和 `citizenSharePercent`
   * （占全市场市民持仓比）**早就下发了**，但界面从来没展示过 ——
   * 玩家看不到自己城市的散户到底压在哪些票上，也就无从判断"这票会不会被散户情绪带崩"。
   *
   * 这里只做**排序 + 展示**（取前 6），不做任何统计：
   * 口径由 C# 算好，界面重算会与引擎不一致（换手率/封单吃过这个亏）。
   * 不新增 CSS 类，复用交割日区块样式 ⇒ 不动既有布局几何。
   */
  const CONCENTRATION_TOP_N = 6;

  const ConcentrationPanel = ({ assets }: ConcentrationPanelProps) => {
    const ranked = (assets ?? [])
      .filter((asset) => numberOf(asset.citizenFloatPercent, 0) > 0)
      .slice()
      .sort((left, right) => numberOf(right.citizenFloatPercent, 0) - numberOf(left.citizenFloatPercent, 0))
      .slice(0, CONCENTRATION_TOP_N);

    return (
      <section className={styles.settlementSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>持仓集中度</span>
          <span className={styles.blockSub}>市民持仓占流通市值最高的 {CONCENTRATION_TOP_N} 只</span>
        </div>
        {ranked.length === 0 ? (
          <div className={styles.emptyStateCompact}>市民还没有持仓 · 有成交后这里会排出来</div>
        ) : (
          <div className={styles.settlementList}>
            {ranked.map((asset, index) => (
              <div className={styles.settlementRow} key={`${asset.id}-${index}`}>
                <span className={styles.settlementDay}>{asset.symbol || asset.displayName}</span>
                <span className={styles.settlementMeta}>{asset.displayName}</span>
                <span className={styles.settlementNotional}>
                  {formatPercent(numberOf(asset.citizenFloatPercent, 0))}
                </span>
                <span className={styles.settlementImpact}>{formatMoney(numberOf(asset.citizenHoldingValue, 0))}</span>
              </div>
            ))}
          </div>
        )}
      </section>
    );
  };

  /**
   * **机构账本**（T-20261106-006）。
   *
   * 为什么要有它：`institutions[]` 早就由 writer 下发（8 家 × 各家前 20 大持仓 + 板块偏好 + 锁定），
   * 但界面**从来没有渲染过** —— 玩家看不到「这只票谁在拿着」，也就理解不了机构砸盘 / 护盘。
   *
   * 交互：默认一家一行；点一行展开它自己的持仓（最多 20 行）。展开状态是组件内视图状态，
   * 不进快照、不触发 C#。
   */
  const INSTITUTION_HOLDINGS_MAX = 20;

  const boardLabel = (board?: string) => {
    if (board === "mainOnly") {
      return "只做主板";
    }

    if (board === "growthOnly") {
      return "只做成长板";
    }

    return "不限板块";
  };

  const InstitutionsPanel = ({ rows }: { rows?: InstitutionRow[] }) => {
    const list = React.useMemo(() => (Array.isArray(rows) ? rows : []), [rows]);
    const [openId, setOpenId] = React.useState("");
    const total = list.reduce((sum, row) => sum + numberOf(row.holdingsValue, 0), 0);

    return (
      <section className={styles.settlementSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>机构账本</span>
          <span className={styles.blockSub}>
            {list.length > 0
              ? `${list.length} 家 · 合计持仓 ${formatMoney(total)} · 点一行看它拿着什么`
              : "机构资金池入场后，这里会列出每一家的持仓与风格"}
          </span>
        </div>
        {list.length === 0 ? (
          <div className={styles.emptyStateCompact}>
            还没有机构入场 · 机构资金池注入并开始建仓后，这里会按「板块偏好 / 持仓市值 / 锁定状态」逐家列出，
            点一行还能看它具体拿着哪几只票、各占多少股本
          </div>
        ) : (
          <div className={styles.settlementList}>
            {list.map((inst, index) => {
              const key = (inst.id || "inst") + "-" + index;
              const open = openId === key;
              const holdings = Array.isArray(inst.holdings) ? inst.holdings : [];
              const locked = inst.locked === true;
              return (
                <React.Fragment key={key}>
                  <div
                    className={styles.settlementRow}
                    style={{ cursor: "pointer" }}
                    onClick={() => setOpenId(open ? "" : key)}
                    title={locked ? "该机构处于锁定期（锁定期内不能卖出）" : "点一下展开它拿着哪几只票"}
                  >
                    <span className={styles.settlementDay}>{inst.name || "机构"}</span>
                    <span className={styles.settlementMeta}>{boardLabel(inst.preferredBoard)}</span>
                    <span className={styles.settlementNotional}>
                      {formatMoney(numberOf(inst.holdingsValue, 0))}
                    </span>
                    <span
                      className={styles.settlementImpact}
                      style={locked ? { color: "#c9964e" } : undefined}
                    >
                      {locked
                        ? "锁定至 D" + Math.round(numberOf(inst.lockedUntilDay, 0))
                        : holdings.length + " 只"}
                    </span>
                  </div>
                  {open
                    ? holdings.slice(0, INSTITUTION_HOLDINGS_MAX).map((holding, hi) => (
                        <div
                          className={styles.settlementRow}
                          key={key + "-h" + hi}
                          style={{ paddingLeft: 18 }}
                        >
                          <span className={styles.settlementDay}>{holding.symbol || "—"}</span>
                          <span className={styles.settlementMeta}>{holding.name || ""}</span>
                          <span className={styles.settlementNotional}>
                            {formatPercent(numberOf(holding.sharePercentOfCompany, 0))}
                          </span>
                          <span className={styles.settlementImpact}>
                            {formatMoney(numberOf(holding.value, 0))}
                          </span>
                        </div>
                      ))
                    : null}
                </React.Fragment>
              );
            })}
          </div>
        )}
      </section>
    );
  };

  /**
   * **5% 大股东锁定**（T-20261106-006）：玩家「想卖却卖不动」的答案。
   *
   * A 股口径：单一持仓达到总股本 5% 即成为大股东，锁定期内不得卖出。
   * `blockHolder*` 9 个键一直在下发（`SevereLockDays=10` 真在跑），但界面从没显示过 ——
   * 玩家只会觉得"点了平仓没反应"。这张卡把「谁被锁了、锁到哪天」讲清楚。
   */
  const BlockHolderNote = ({ view }: { view?: BlockHolderView }) => {
    if (!view) {
      return null;
    }

    const buckets = [
      { label: "散户", count: view.retailLockedCount, days: view.retailMinRemainingDays },
      { label: "大户", count: view.affluentLockedCount, days: view.affluentMinRemainingDays },
      { label: "机构", count: view.institutionLockedCount, days: view.institutionMinRemainingDays },
    ];
    const totalLocks = buckets.reduce((sum, row) => sum + Math.max(0, Math.round(row.count)), 0);

    return (
      <section className={styles.settlementSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>大股东锁定</span>
          <span className={styles.blockSub}>
            {`单一持仓 ≥${view.thresholdPercent}% 总股本 · 锁定 ${view.lockDays} 个游戏日不可卖` +
              (totalLocks > 0 ? ` · 当前 ${Math.max(0, Math.round(view.lockedAssetCount))} 只标的被锁` : "")}
          </span>
        </div>
        {totalLocks === 0 ? (
          <div className={styles.emptyStateCompact}>
            {`当前没有触发锁定的持仓 · 单只买到占总股本 ${view.thresholdPercent}% 时会自动锁定 ${view.lockDays} 天，` +
              "锁定期内不能卖出（卖出按钮会拒单，不是 bug）"}
          </div>
        ) : (
          <div className={styles.settlementList}>
            {buckets.map((row) => (
              <div className={styles.settlementRow} key={row.label}>
                <span className={styles.settlementDay}>{row.label}</span>
                <span className={styles.settlementMeta}>
                  {Math.max(0, Math.round(row.count)) + " 仓被锁"}
                </span>
                <span className={styles.settlementNotional}>
                  {row.days >= 0 ? "最短剩 " + Math.round(row.days) + " 天" : "—"}
                </span>
                <span className={styles.settlementImpact}>{row.count > 0 ? "不可卖" : "正常"}</span>
              </div>
            ))}
          </div>
        )}
      </section>
    );
  };

  /**
   * **最近分红**（玩法建议书第二批 ⑥）。
   *
   * 为什么要有这张卡：在这个功能之前，玩家**长期持股唯一的收益是价差**，
   * "长线"根本不是一个策略。现在每 30 个游戏日派一次股息，但玩家必须能看见
   * 「派了多少 / 除权到多少 / 我到账多少」这三件事 —— 只看现金变多，玩家会以为在印钱。
   *
   * 派息频率、每股股息、除权价全部由 C# 的 DividendRules 算好，界面**不重算**
   * （重算就会和引擎口径分叉，换手率 / 封单都吃过这个亏）。
   */
  const DIVIDEND_ROWS_MAX = 4;

  const DividendPanel = ({ rows }: DividendPanelProps) => {
    const list = (rows ?? []).slice(-DIVIDEND_ROWS_MAX).reverse();

    return (
      <section className={styles.settlementSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>最近分红</span>
          <span className={styles.blockSub}>每 30 游戏日派一次 · 派息当天价格同步下调（除权）</span>
        </div>
        {list.length === 0 ? (
          <div className={styles.emptyStateCompact}>还没有派息 · 持股满 30 游戏日后开始派</div>
        ) : (
          <div className={styles.settlementList}>
            {list.map((row, index) => (
              <div className={styles.settlementRow} key={`${row.dividendAssetId}-${row.dividendDay}-${index}`}>
                <span className={styles.settlementDay}>{row.dividendSymbol}</span>
                <span className={styles.settlementMeta}>每股 {numberOf(row.dividendPerShare, 0).toFixed(2)} 元</span>
                <span className={styles.settlementImpact}>
                  {numberOf(row.dividendPriceBefore, 0).toFixed(2)} → {numberOf(row.dividendPriceAfter, 0).toFixed(2)}
                </span>
                <span className={styles.settlementNotional}>{formatMoney(numberOf(row.dividendPlayerCash, 0))}</span>
              </div>
            ))}
          </div>
        )}
      </section>
    );
  };

  /**
   * **公司行动提议**（玩法建议书第一批 ③ 收敛版）：回购 / 增发。
   *
   * 原版是 AI 公司按行情自发触发，玩家完全插不上手；但代码里有一条既有裁决
   * 「资本动作没有操作入口（玩家明确要求）」。这里取中间路线：
   * · 只对**自己持有**的股票显示按钮（立场门槛由 C# 再校验一次，界面只是不给你看无效选项）；
   * · 点了**不是**立刻改股本，而是"提议"——走与 AI 完全相同的落地路径与频率闸门
   *   （同股 20 游戏日 / 每日 1 次 / 每 12 日 3 次），被拒原因由 C# 写回 `ext.lastCapitalActionStatus`；
   * · 界面不做任何预判、不自算闸门（预判错了就会变成"按钮点了没反应"）。
   */
  // 与 C# `CapitalActionKind` 一一对应：None=0 / 增发=1 / 回购=2。
  // ⚠️ 别凭直觉写"0=增发"—— 这里错了就是"点了回购变成增发"，而且只在股本数字上体现。
  const CAPITAL_ACTION_OFFERING = 1;
  const CAPITAL_ACTION_BUYBACK = 2;

  /**
   * 点一次动总股本的百分比。
   *
   * 写成常量而不是滑杆：加滑杆要动布局（几何审计会变），而这里省下来的只是"调比例"的便利 ——
   * 领域层只收 5~10，5% 同时满足增发 5% 下限与回购 2% 下限，是唯一"两边都必过"的取值。
   */
  const PLAYER_CAPITAL_ACTION_PERCENT = 5;

  const CapitalActionPanel = ({ positions, assets, status }: CapitalActionPanelProps) => {
    const stockIds = new Set(
      (assets ?? []).filter((asset) => asset.kind === "stock").map((asset) => asset.id),
    );
    const held = (positions ?? []).filter(
      (position) =>
        stockIds.has(position.assetId) &&
        String(position.side).toLowerCase() === "long" &&
        numberOf(position.quantity, 0) > 0,
    );

    return (
      <section className={styles.settlementSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>公司行动提议</span>
          <span className={styles.blockSub}>只对自己持有的股票提议 · 与公司自发行动共用同一套频率闸门</span>
        </div>
        {held.length === 0 ? (
          <div className={styles.emptyStateCompact}>没有多头持仓 · 买入后即可提议</div>
        ) : (
          <div className={styles.settlementList}>
            {held.map((position, index) => (
              <div className={styles.settlementRow} key={`${position.assetId}-${index}`}>
                <span className={styles.settlementDay}>{position.symbol}</span>
                <span className={styles.settlementMeta}>持有 {numberOf(position.quantity, 0)} 股</span>
                <button
                  className={styles.buildingRescan}
                  onClick={() => requestCapitalAction(position.assetId, CAPITAL_ACTION_BUYBACK, PLAYER_CAPITAL_ACTION_PERCENT)}
                >
                  提议回购 {PLAYER_CAPITAL_ACTION_PERCENT}%
                </button>
                <button
                  className={styles.buildingRescan}
                  onClick={() => requestCapitalAction(position.assetId, CAPITAL_ACTION_OFFERING, PLAYER_CAPITAL_ACTION_PERCENT)}
                >
                  提议增发 {PLAYER_CAPITAL_ACTION_PERCENT}%
                </button>
              </div>
            ))}
          </div>
        )}
        {status ? <div className={styles.settlementEstimate}>{status}</div> : null}
      </section>
    );
  };

  /**
   * **并购套利**（玩法建议书第二批 ⑦）。
   *
   * 事故：并购提案一直被当成"审批弹窗"，玩家只看到"通过 / 驳回"，看不到
   * 提案落地之后市场上真实存在的那个价差 —— 要约价高于报价，谁都能买进等兑付。
   *
   * ⚠️ 这张卡最要紧的不是数字，是**别让玩家以为这是无风险捡钱**：
   * 概率永远 < 100%，一旦要约失败，价格会跌回 `mergerStandalonePrice`（独立经营价），
   * 那个跌幅远大于这点折价。所以折价的正确读法是"承担失败风险的报酬"。
   *
   * 所有数字（概率 / 折价 / 剩余天数）都由 C# 的 `MergerArbitrageRules` 算好，界面不重算。
   * 不新增 CSS 类，复用交割日区块样式 ⇒ 不动既有布局几何。
   */
  /**
   * 每行收购方名称的显示上限（字符数）。
   *
   * 这一行已经有 5 段（目标代码 / 收购方 / 要约价→现价 / 概率 / 折价·天数），
   * 实测 783px 容器里全名（14 字 ≈ 224px）会把整块撑到 931px。
   * 截断只影响**显示**：全名在行 title 里，C# 下发的值一个字都没改。
   * 12 字 ≈ 192px，正好让五段回到 783px 以内且不影响"天际线重工…"这类真实长名。
   */
  const MERGER_ACQUIRER_MAX_CHARS = 12;

  const MergerArbitragePanel = ({ rows }: MergerArbitragePanelProps) => {
    const list = rows ?? [];

    return (
      <section className={styles.settlementSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>并购套利</span>
          <span className={styles.blockSub}>
            要约价 → 现价 · 折价是承担失败风险的报酬，不是无风险收益
          </span>
        </div>
        {list.length === 0 ? (
          <div className={styles.emptyStateCompact}>
            暂无进行中的要约 · 有并购提案通过后这里会出现套利窗口
          </div>
        ) : (
          <>
            <div className={styles.settlementList}>
              {list.map((row, index) => {
                // 概率恒 < 1（C# 侧保证），这里只做显示，不夹取 —— 夹取会把引擎口径盖住。
                const probability = numberOf(row.mergerProbability, 0) * 100;
                const daysRemaining = numberOf(row.mergerDaysRemaining, 0);
                // 收货方名可以很长（"天际线重工与城市建设联合集团"14 字 ≈ 224px），
                // 而这一行已经有 5 段；不截就会把整块内容撑到 931px（容器 783px）。
                // 截断只影响**显示**：全名在 title 里，C# 下发的值一个字都没改。
                const acquirer = row.mergerAcquirerName || "";
                const acquirerShort =
                  acquirer.length > MERGER_ACQUIRER_MAX_CHARS
                    ? `${acquirer.slice(0, MERGER_ACQUIRER_MAX_CHARS)}…`
                    : acquirer;
                return (
                  <div
                    className={styles.settlementRow}
                    key={`${row.mergerProposalId}-${row.mergerTargetId}-${index}`}
                    title={
                      `${row.mergerTargetSymbol} 由 ${acquirer} 收购：` +
                      `要约价 ${formatPrice(row.mergerOfferPrice)} / 现价 ${formatPrice(
                        row.mergerQuotePrice,
                      )} / 独立经营价 ${formatPrice(row.mergerStandalonePrice)}`
                    }
                  >
                    <span className={styles.settlementDay}>{row.mergerTargetSymbol}</span>
                    <span className={styles.settlementMeta}>{acquirerShort}</span>
                    <span className={styles.settlementMeta}>
                      {formatPrice(row.mergerOfferPrice)} → {formatPrice(row.mergerQuotePrice)}
                    </span>
                    <span className={styles.settlementNotional}>{probability.toFixed(1)}%</span>
                    <span className={styles.settlementImpact}>
                      折价 {formatPercent(numberOf(row.mergerSpreadPercent, 0))} · {daysRemaining} 天
                    </span>
                  </div>
                );
              })}
            </div>
            <div className={styles.settlementEstimate}>
              要约可能失败（概率恒 &lt; 100%）：失败后价格会跌回独立经营价
              {list.length > 0
                ? `（如 ${list[0].mergerTargetSymbol} 为 ${formatPrice(list[0].mergerStandalonePrice)}）`
                : ""}
              ，跌幅远大于这点折价。
            </div>
          </>
        )}
      </section>
    );
  };

  /**
   * 银行操作金额的取值域（纯界面参数）：
   * 1 千起、1 千万封顶、1 千一档 —— 四个快捷额与拖动条共用同一套。
   */
  const BANK_AMOUNT_MIN = 1000;
  const BANK_AMOUNT_MAX = 10000000;
  const BANK_AMOUNT_STEP = 1000;
  const BANK_AMOUNT_DEFAULT = 10000;
  const BANK_QUICK_AMOUNTS: { label: string; value: number }[] = [
    { label: "1 千", value: 1000 },
    { label: "1 万", value: 10000 },
    { label: "10 万", value: 100000 },
    { label: "100 万", value: 1000000 },
  ];
  
  /**
   * 银行操作结果码 → 中文文案（与 C# CityBankRules.CityBankStatus 的常量逐字对应）。
   * 未知码原样回显，避免引擎新增码时界面空白。
   */
  const BANK_STATUS_TEXT: { [code: string]: string } = {
    ok: "操作成功",
    disabled: "市银行未开启（可在设置中开启）",
    invalidAmount: "金额无效（必须大于 0）",
    insufficientFunds: "现金不足",
    insufficientDeposit: "存款不足",
    insufficientCredit: "超过剩余授信额度",
    noOutstandingLoan: "没有未偿借款",
  };
  
  /** 结果码 → 语气（成功绿 / 失败红），复用面板已有的 .ok/.bad 语义。 */
  const bankStatusTone = (code: string) => (code === "ok" ? "ok" : "bad");
  
  /** 银行字段是否可用：旧版 C# 快照缺 key ⇒ 显示「暂不可用」而不是空白页签。 */
  const hasBankFields = (snapshot: ExchangeSnapshot): boolean =>
    !!snapshot.cityBank &&
    typeof snapshot.cityBank === "object" &&
    typeof snapshot.bankDepositRatePercent === "number" &&
    typeof snapshot.bankLoanRatePercent === "number" &&
    typeof snapshot.bankAvailableCredit === "number" &&
    typeof snapshot.bankCreditScore === "number";
  
  /*
   * 「市民与机构持仓」卡片 + `citizenTierHoldings` 映射已整体**移动**（不是复制）到
   *   subprojects\ExchangeExtension\ui\src\extension\CitizenTierCard.tsx
   * 纯 UI 位置调整：数据仍来自主模组快照的 8 个 citizen* 字段（快照未改）。
   */

  interface BankPanelProps {
    /** 快照 revision：用于让"连续两次相同失败"也能看到提示刷新（操作序号会 +1）。 */
    /** 市民贷款年利率（%）。 */
  citizenLoanRatePercent?: number;
  /** 市民贷款期限（天）。 */
  citizenLoanTermDays?: number;
  revision: number;
    bank: CityBankView;
    depositRatePercent: number;
    loanRatePercent: number;
    availableCredit: number;
    creditScore: number;
    lastStatus?: string;
    lastAmount?: number;
    onDeposit: (amount: number) => void;
    onWithdraw: (amount: number) => void;
    onBorrow: (amount: number) => void;
    onRepay: (amount: number) => void;
  }
  
  /**
   * 「银行」页签（契约 §十八 市银行）：
   *  账户区（存款 / 借款 / 剩余授信 / 逾期天数）
   *  利率区（存款利率 / 借款利率 / 信誉 0–100 分，一位小数）
   *  操作区（金额拖动条 + 四个快捷额 + 存款 / 取款 / 借款 / 还款 四个按钮）
   *  反馈（lastBankOperationStatus 存在才显示，按映射表转中文）
   * 全部按钮式，无 select / range；金额用已有的 DragSlider（自绘、可拖）。
   */
  const BankPanel = (allProps: BankPanelProps) => {
  const propsRate = allProps.citizenLoanRatePercent;
  const propsTerm = allProps.citizenLoanTermDays;
  const {
    revision,
    bank,
    depositRatePercent,
    loanRatePercent,
    availableCredit,
    creditScore,
    lastStatus,
    lastAmount,
    onDeposit,
    onWithdraw,
    onBorrow,
    onRepay,
    } = allProps;
  // 从 props 取出（缺失时为 undefined ⇒ 两行不渲染）
  const citizenLoanRatePercent = propsRate;
  const citizenLoanTermDays = propsTerm;
  // 市民贷款利率/期限：拖动只更新显示，松手（onCommit）才提交
  const [rateDraft, setRateDraft] = useState<number | null>(null);
  const [termDraft, setTermDraft] = useState<number | null>(null);
    const [amount, setAmount] = useState(BANK_AMOUNT_DEFAULT);
    const safeAmount = Math.max(
      BANK_AMOUNT_MIN,
      Math.min(BANK_AMOUNT_MAX, Math.round(amount / BANK_AMOUNT_STEP) * BANK_AMOUNT_STEP),
    );
    // 信誉 0..1 → 0–100 分，保留一位小数
    const creditPoints = Math.max(0, Math.min(1, creditScore)) * 100;
    // 剩余授信 <= 0 ⇒ 借款按钮置灰（不给玩家"点了没反应"）
    const noCredit = availableCredit <= 0;
    // 操作序号：快照每变一次就 +1，让"连续两次同样的失败"也能看出提示刷新了
    const [opSeq, setOpSeq] = useState(0);
    useEffect(() => {
      setOpSeq((current) => current + 1);
    }, [revision]);
    const statusCode = typeof lastStatus === "string" ? lastStatus.trim() : "";
    const statusText = statusCode
      ? BANK_STATUS_TEXT[statusCode] || statusCode
      : "";
    const statusAmount =
      statusText && typeof lastAmount === "number" && Number.isFinite(lastAmount) && lastAmount > 0
        ? `：${formatMoney(lastAmount)}`
        : "";
  
    return (
      <div className={styles.tabPanel}>
        <section className={styles.bankSection}>
          <div className={styles.blockHead}>
            <span className={styles.blockTitle}>市银行</span>
            <span className={styles.blockSub}>存款有息 · 借款计息 · 额度随信誉增长</span>
          </div>
  
          {/* 概况 8 项：单条 flex-wrap 流（宽窗 1 行、窄窗 2 行），不再左右两栏堆高 */}
          <div className={`${styles.accountGrid} ${styles.bankOverview}`}>
            <div className={styles.smallStat}>
              <span>存款</span>
              <strong>{formatMoney(bank.deposit)}</strong>
            </div>
            <div className={styles.smallStat}>
              <span>借款</span>
              <strong className={bank.loan > 0 ? styles.down : ""}>{formatMoney(bank.loan)}</strong>
            </div>
            <div className={styles.smallStat}>
              <span>剩余授信</span>
              <strong>{formatMoney(availableCredit)}</strong>
            </div>
            <div className={styles.smallStat}>
              <span>逾期天数</span>
              <strong className={bank.overdueDays > 0 ? styles.riskWarn : ""}>
                {bank.overdueDays} 天
              </strong>
            </div>
            <div className={styles.smallStat}>
              <span>存款利率（年化）</span>
              <strong>{formatPercent2(depositRatePercent)}</strong>
            </div>
            <div className={styles.smallStat}>
              <span>借款利率（年化）</span>
              <strong>{formatPercent2(loanRatePercent)}</strong>
            </div>
            <div className={styles.smallStat}>
              <span>城市信誉</span>
              <strong>{creditPoints.toFixed(1)} 分</strong>
            </div>
            <div className={styles.smallStat}>
              <span>累计利息（收/付）</span>
              <strong>
                {formatMoney(bank.totalInterestEarned)} / {formatMoney(bank.totalInterestPaid)}
              </strong>
            </div>
          </div>

  {/* 市民贷款利率 / 期限：拖动只更新显示，松手（onCommit）才提交 */}
  {typeof citizenLoanRatePercent === "number" && typeof citizenLoanTermDays === "number" && (
    <div className={styles.bankRateRows}>
      <div className={styles.bankRateRow}>
           <DragSlider
           value={rateDraft ?? citizenLoanRatePercent}
           maximum={50}
           step={0.5}
        label="市民贷款利率"
           onChange={(next) => setRateDraft(clampNumber(next, 0, 50))}
           onCommit={(next) => {
             setLoanRate(clampNumber(next, 0, 50));
             // A009 审查（F2）：提交后清除 draft，显示交还快照真值 ——
             // 旧实现 draft 一旦设置永不清除，引擎夹取后的真实值再也不会上屏。
             setRateDraft(null);
           }}
         />
        <span className={styles.bankRateValue}>{(rateDraft ?? citizenLoanRatePercent).toFixed(1)}%</span>
      </div>
      <div className={styles.bankRateRow}>
        {/* 表头文案：不传 label 时 DragSlider 的默认值就是「数量」，
            这里原本漏传 ⇒ 期限条表头显示成「数量」。只补文案，不动几何。 */}
           <DragSlider
           value={termDraft ?? citizenLoanTermDays}
           maximum={720}
           step={1}
           label="期限"
           onChange={(next) => setTermDraft(Math.round(clampNumber(next, 7, 720)))}
           onCommit={(next) => {
             setLoanTerm(Math.round(clampNumber(next, 7, 720)));
             setTermDraft(null);
           }}
         />
        <span className={styles.bankRateValue}>{termDraft ?? citizenLoanTermDays} 天</span>
      </div>
    </div>
  )}

  <div className={styles.bankOpsRow}>
          <div className={styles.bankAmountRow}>
            <DragSlider
              value={safeAmount}
              maximum={BANK_AMOUNT_MAX}
              step={BANK_AMOUNT_STEP}
              onChange={setAmount}
              label="金额"
              formatValue={(value) => formatMoney(value)}
            />
            <div className={styles.bankLimitHint}>
              最多可借 {formatMoney(Math.max(0, availableCredit))}
              {noCredit ? " · 当前无可用授信额度（额度 = 市财政 × 系数 × 信誉）" : ""}
            </div>
          </div>
          <div className={styles.bankQuickRow}>
            {BANK_QUICK_AMOUNTS.map((quick) => (
              <button
                key={quick.value}
                className={styles.ratioButton}
                onClick={() => setAmount(quick.value)}
              >
                {quick.label}
              </button>
            ))}
            <button
              className={styles.ratioButton}
              onClick={() => setAmount(BANK_AMOUNT_DEFAULT)}
            >
              重置
            </button>
          </div>
          </div>

        {/* 四个操作按钮：**直接复用「资金」页签里已在游戏内验证可见的 .accountActions + 原生 button**
            （不再自定义 button 样式 —— 自定义样式那次导致游戏内按钮有框无字）。 */}
        <div className={styles.accountActions}>
          <button onClick={() => onDeposit(safeAmount)}>存款</button>
          <button onClick={() => onWithdraw(safeAmount)}>取款</button>
          <button
            className={noCredit ? styles.bankActionBlocked : ""}
            onClick={() => {
              if (noCredit) {
                return;
              }
              onBorrow(safeAmount);
            }}
          >
            借款
          </button>
          <button onClick={() => onRepay(safeAmount)}>还款</button>
        </div>

        {/* 操作结果：**固定在四个按钮正下方**，成功绿、失败红；带操作序号便于看出刷新 */}
        <div
          className={
            statusCode
              ? bankStatusTone(statusCode) === "ok"
                ? `${styles.bankStatus} ${styles.bankStatusOk}`
                : `${styles.bankStatus} ${styles.bankStatusBad}`
              : `${styles.bankStatus} ${styles.bankStatusIdle}`
          }
        >
          {statusCode
            ? `${statusText}${statusAmount}`
            : noCredit
              ? "当前无可用授信额度：借款按钮已置灰（额度 = 市财政 × 系数 × 信誉）"
              : "尚未进行银行操作"}
          {statusCode ? ` · 第 ${opSeq} 次更新` : ""}
        </div>
      </section>

      {/* 市民与机构持仓 / 交易冻结额（契约 §三十四 v1.0）：
          纯 UI 位置调整 —— 整块卡片已**移动**到「金融监管」面板的「监管」页下方
          （subprojects\ExchangeExtension\ui\src\extension\CitizenTierCard.tsx），
          这里**不再渲染、也不再接收 tiers 参数**（不是复制，是搬走）。 */}
    </div>
  );
};

interface ExchangeProgressPanelProps {
  exchange: ExchangeProgress;
  translate: (id: string, fallback: string) => string;
}
/** 证券交易所等级面板：投资收益进度、升级费用、维护费、税率加成与下一级解锁。 */
const ExchangeProgressPanel = ({
  exchange,
  translate,
}: ExchangeProgressPanelProps) => {
  if (!exchange || (!exchange.label && exchange.level <= 0)) {
    return (
      <section className={styles.tabSection}>
        <div className={styles.sectionTitle}>
          {translate("FinanceExchange.UI.ExchangeLevel", "证券交易所")}
        </div>
        <div className={styles.statusText}>
          {translate("FinanceExchange.UI.Waiting", "等待市场数据")}
        </div>
      </section>
    );
  }

  // 满级：以 maxLevel 为准；下一级所需收益为 0 且已达 5 级时同样视为满级。
  const maxLevel =
    exchange.maxLevel ||
    (exchange.level >= 5 && exchange.gainsRequiredForNext <= 0);
  const progress = clampPercent(exchange.gainsProgress);

  let blockedReason = "";
  if (!exchange.canUpgrade) {
    if (maxLevel) {
      blockedReason = translate(
        "FinanceExchange.UI.ExchangeMaxed",
        "交易所已达最高等级。",
      );
    } else if (exchange.investmentGains < exchange.gainsRequiredForNext) {
      blockedReason = translate(
        "FinanceExchange.UI.BlockedGains",
        "投资收益未达标，暂不可升级。",
      );
    } else {
      blockedReason = translate(
        "FinanceExchange.UI.BlockedFunds",
        "资金不足，暂不可升级。",
      );
    }
  }

  return (
    <section className={styles.exchangePanel}>
      <div className={styles.exchangeHeadline}>
        <div className={styles.exchangeTitleBlock}>
          <span className={styles.sectionTitle}>
            {translate("FinanceExchange.UI.ExchangeLevel", "证券交易所")}
          </span>
          <strong className={styles.exchangeLabel}>
            {exchange.label || `证券交易所 · ${exchange.level} 级`}
          </strong>
        </div>

        <div className={styles.exchangeMetrics}>
          <QuoteStat
            label={translate("FinanceExchange.UI.Upkeep", "每周维护费")}
            value={formatMoney(exchange.upkeep)}
          />
          <QuoteStat
            label={translate("FinanceExchange.UI.TaxBonus", "税率加成")}
            value={`+${formatPercent2(exchange.taxBonusPercent)}`}
          />
          <QuoteStat
            label={translate("FinanceExchange.UI.UpgradeCost", "升级费用")}
            value={maxLevel ? "-" : formatMoney(exchange.upgradeCost)}
          />
          <QuoteStat
            label={translate("FinanceExchange.UI.TotalUpkeep", "累计维护费")}
            value={formatMoney(exchange.totalUpkeepPaid)}
          />
          <QuoteStat
            label={translate("FinanceExchange.UI.TotalTaxBonus", "累计税收加成")}
            value={formatMoney(exchange.totalTaxBonus)}
          />
        </div>

        <button
          className={`${styles.upgradeButton} ${
            exchange.canUpgrade ? "" : styles.upgradeButtonDisabled
          }`}
          disabled={!exchange.canUpgrade}
          onClick={() => upgradeExchange()}
        >
          {maxLevel
            ? translate("FinanceExchange.UI.MaxLevel", "已满级")
            : translate("FinanceExchange.UI.Upgrade", "升级交易所")}
        </button>
      </div>

      <div className={styles.exchangeGains}>
        <div className={styles.exchangeGainsHead}>
          <span>
            {translate("FinanceExchange.UI.InvestmentGains", "累计投资收益")}{" "}
            <strong className={styles.gainsValue}>
              {formatMoney(exchange.investmentGains)}
              {maxLevel ? "" : ` / ${formatMoney(exchange.gainsRequiredForNext)}`}
            </strong>
          </span>
          <span>{formatPercent2(progress * 100)}</span>
        </div>
        <div className={styles.gainsTrack}>
          <span className={styles.gainsFill} style={{ width: `${progress}%` }} />
        </div>
      </div>

      <div className={styles.exchangeUnlocks}>
        {exchange.serviceUnlock && (
          <span className={styles.unlockItem}>
            {translate("FinanceExchange.UI.NextService", "下一级解锁")} · 服务建筑：
            <strong>{exchange.serviceUnlock}</strong>
          </span>
        )}
        {exchange.uniqueUnlock && (
          <span className={styles.unlockItem}>
            {translate("FinanceExchange.UI.NextUnique", "下一级解锁")} · 独特建筑：
            <strong>{exchange.uniqueUnlock}</strong>
          </span>
        )}
        {maxLevel && (
          <span className={styles.maxLevelNote}>
            {translate("FinanceExchange.UI.MaxLevel", "已满级")}
          </span>
        )}
        {blockedReason && (
          <span className={styles.upgradeHint}>{blockedReason}</span>
        )}
      </div>
    </section>
  );
};

/** 股票解锁条件与进度提示；已解锁或期货不显示。 */
const UnlockNotice = ({ asset }: { asset: AssetQuote }) => {
  if (isAssetUnlocked(asset)) {
    return null;
  }

  return (
    <section className={styles.unlockBanner}>
      <div className={styles.unlockHeader}>
        <span className={styles.lockTag}>未解锁</span>
        <span className={styles.unlockText}>{unlockText(asset)}</span>
      </div>
      <div className={styles.unlockTrack}>
        <span
          className={styles.unlockFill}
          style={{ width: `${Math.round(unlockRatio(asset) * 100)}%` }}
        />
      </div>
    </section>
  );
};

const QuoteStat = ({
  label,
  value,
  toneClass,
}: {
  label: string;
  value: string;
  toneClass?: string;
}) => (
  <div className={styles.quoteStat}>
    <span>{label}</span>
    <strong className={toneClass || undefined}>{value}</strong>
  </div>
);

const MetricCell = ({
  label,
  value,
  tone,
  title,
}: {
  label: string;
  value: string;
  tone?: string;
  /** 可选的悬停提示：给「万 / 亿」缩写的数值补上**精确值**。只加 title 属性，不动几何。 */
  title?: string;
}) => (
  <div className={styles.metricCell} title={title}>
    <span>{label}</span>
    <strong className={tone}>{value}</strong>
  </div>
);

const SmallStat = ({
  label,
  value,
  tone,
}: {
  label: string;
  value: string;
  tone?: "up" | "down";
}) => (
  <div className={styles.smallStat}>
    <span>{label}</span>
    <strong className={tone ? styles[tone] : undefined}>{value}</strong>
  </div>
);

const PreviewRow = ({
  label,
  value,
  toneClass,
  hint,
}: {
  label: string;
  value: string;
  toneClass?: string;
  hint?: string;
}) => (
  <div className={styles.previewRowStack}>
    <div className={styles.previewRow}>
      <span>{label}</span>
      <span className={styles.previewLeader} aria-hidden="true" />
      <strong className={toneClass || undefined}>{value}</strong>
    </div>
    {hint && <div className={styles.previewHint}>{hint}</div>}
  </div>
);

const tabLabel = (
  tab: MarketTab,
  translate: (id: string, fallback: string) => string,
) => {
  switch (tab) {
    case "positions":
      return translate("FinanceExchange.UI.Positions", "持仓");
    case "orders":
      return translate("FinanceExchange.UI.Orders", "挂单");
    case "fills":
      return translate("FinanceExchange.UI.Fills", "成交");
    case "account":
      return translate("FinanceExchange.UI.Account", "资金");
    case "exchange":
      return translate("FinanceExchange.UI.ExchangeLevel", "交易所");
    case "bond":
      return translate("FinanceExchange.UI.Bond", "债券");
    case "ipo":
      return translate("FinanceExchange.UI.Ipo", "打新");
    case "earnings":
      return translate("FinanceExchange.UI.Earnings", "财报");
    case "director":
      return translate("FinanceExchange.UI.Director", "席位");
    case "leaderboard":
      return translate("FinanceExchange.UI.Leaderboard", "龙虎榜");
    case "toolbox":
      return translate("FinanceExchange.UI.Tools", "进阶");
    case "events":
      return translate("FinanceExchange.UI.Events", "事件");
    case "fund":
      return translate("FinanceExchange.UI.Fund", "资管");
    case "backstop":
      return translate("FinanceExchange.UI.Backstop", "托底");
    case "factors":
      return translate("FinanceExchange.UI.Factors", "城市因子");
    default:
      return "";
  }
};

/**
 * 页签角标用的数组长度：**非数组一律按 0**。
 *
 * 为什么不在调用处直接 `.length`：页签栏是「入口」，它的渲染不能依赖快照字段是否齐全。
 * 旧版 C# 快照（或部分反序列化失败）缺 `positions` / `fills` 时，直接读 `.length` 会抛错，
 * 抛错会被 ErrorBoundary 捕获 ⇒ **整条页签栏（含龙虎榜）连同面板一起消失**，
 * 表现成"入口不见了"。这里做兜底，让页签栏永远画得出来，数据缺失只影响角标数字。
 */
const safeLength = (rows: unknown): number => (Array.isArray(rows) ? rows.length : 0);

/** 标签栏数量角标文案；不适用时返回 null。 */
const tabBadge = (
  tab: MarketTab,
  positions: number,
  fills: number,
  events: number,
  mergerPending: number,
) => {
  if (tab === "positions") {
    return positions.toString();
  }
  if (tab === "fills") {
    return fills.toString();
  }
  if (tab === "events") {
    // 只在真的有事件生效时给角标，避免平时多一个干扰数字。
    return events > 0 ? events.toString() : null;
  }
  return null;
};

const pickNumber = (value: number, fallback: number) =>
  Number.isFinite(value) && value > 0 ? value : fallback;

/**
 * 市场冲击着色（红涨绿跌）：正值推高为红、负值压低为绿。
 * |值| < 0.01 视为中性，返回空串走默认灰色。
 */
const impactToneClass = (value: number, classes: Record<string, string>) => {
  if (!Number.isFinite(value) || Math.abs(value) < 0.01) {
    return "";
  }
  return value > 0 ? classes.up : classes.down;
};

/** 红涨绿跌：正为红、负为绿、零为中性（不返回类名）。 */
const toneClass = (value: number, classes: Record<string, string>) => {
  if (!Number.isFinite(value) || value === 0) {
    return "";
  }
  return value > 0 ? classes.up : classes.down;
};

/**
 * 千分位分组 / 金额 / 价格 / 百分比等格式化函数已收敛到 `shared/format`（四个模组 UI
 * 共用一份实现）。**不要用带 options 的本地化数字格式化 API**：cohtml 的 JS 引擎
 * 不支持它，会退化成 toString() 直接输出原始浮点
 * （游戏内实测价格显示成 45.97733997885384 就是这样来的）。
 * 本文件在顶部 import 时按既有名字取了别名（formatMoney / formatSignedMoney /
 * formatPrice / formatSigned / formatPercent / formatPercent2），调用点无需改动。
 */

/** 成交量 / 持仓量：恰好两位小数并保留千分位（大数退化为 K / M 缩写）。 */
const formatVolume = (value: number) => {
  if (!Number.isFinite(value)) {
    return "-";
  }
  if (Math.abs(value) >= 1000000) {
    return `${(value / 1000000).toFixed(2)}M`;
  }
  if (Math.abs(value) >= 1000) {
    return `${(value / 1000).toFixed(2)}K`;
  }
  return value.toFixed(2);
};

/**
 * 总市值（= 现价 × 总股本）。
 *
 * 快照里的 `marketCap` 键目前**仍未写出**（本轮只按契约加 `shares`，键数锁定 278），
 * 因此这里做一次口径一致的兜底：`marketCap` 缺失 / 为 0 时用刚下发的 `shares` 现算，
 * 免得「总股本」显示 12.34 亿股、同一格的「总市值」却是 $0.00。
 * `shares` 为 0（已退市）⇒ 市值如实为 0（不编造）。
 */
const assetMarketCap = (asset: AssetQuote) => {
  const reported = Number.isFinite(asset.marketCap) ? asset.marketCap : 0;
  if (reported > 0) {
    return reported;
  }

  const shares = Number.isFinite(asset.shares) ? asset.shares : 0;
  const price = Number.isFinite(asset.price) ? asset.price : 0;
  return shares > 0 && price > 0 ? shares * price : 0;
};


/** 非计数的一般数值：恰好两位小数（例如合约乘数）。 */
const formatDecimal = (value: number) =>
  (Number.isFinite(value) ? value : 0).toFixed(2);

/**
 * 杠杆显示：恰好两位小数 + x 后缀（例如 2.00x / 12.00x）。
 * 与数量共用 DragSlider，只是换一套文本格式，不使用 toLocaleString（cohtml 下会退化）。
 */
const formatLeverage = (value: number) =>
  `${(Number.isFinite(value) ? value : LEVERAGE_MIN).toFixed(2)}x`;

/** 费率百分比：恰好两位小数，例如 0.10%。 */
const formatFeePercent = (value: number) => formatPercent2(value);

const clampPercent = (value: number) => {
  if (!Number.isFinite(value)) {
    return 0;
  }
  return Math.max(0, Math.min(1, value));
};

/** C# 尚未输出 unlocked 字段时默认视为已开放，避免旧版本数据被锁死。 */
const isAssetUnlocked = (asset: AssetQuote) => asset.unlocked !== false;

/** 列表里的第一支可交易标的（期货恒可交易，股票需已解锁）。 */
const firstTradeable = (assets: AssetQuote[]) =>
  assets.find((asset) => isAssetUnlocked(asset)) ?? assets[0];

const unlockRatio = (asset: AssetQuote) => {
  if (Number.isFinite(asset.unlockProgress) && asset.unlockProgress > 0) {
    return clampPercent(asset.unlockProgress);
  }
  if (asset.unlockRequired > 0) {
    return clampPercent(asset.unlockCurrent / asset.unlockRequired);
  }
  return 0;
};

const unlockText = (asset: AssetQuote) =>
  asset.unlockDescription && asset.unlockDescription.length > 0
    ? asset.unlockDescription
    : "已开放交易";



/* =====================================================================
   违约拍卖（契约第十九）+ 银行**独立窗口**
   ⚠️ 关键实现约束（上一次整屏白的根因）：
   CS2 的 moduleRegistry.append(挂载点, 组件) 是**每个挂载点一个槽位**，
   第二次 append 到同一个 "Game" 会**覆盖**掉交易所面板宿主 ⇒ 面板不渲染、
   整屏只剩深色背景（玩家报的"整屏没字"）。
   因此这里**不再新增挂载点**：银行窗口渲染在既有的 ExchangePanelHost 内部，
   银行入口按钮渲染在既有的 ExchangeMenuEntry 内部（同一个根组件里的兄弟节点）。
   ===================================================================== */
/** 拍卖结果码 → 中文（与引擎约定的 6 码） */
const LOAN_AUCTION_STATUS_TEXT: { [code: string]: string } = {
  ok: "拍卖完成",
  nonePending: "没有可拍卖的项",
  notApprovalMode: "当前不是需批准模式（引擎会自动处置）",
  alreadyAuctioned: "该市民已被拍卖过",
  insufficientHoldings: "该市民可拍卖持仓不足",
  disabled: "拍卖已关闭",
  invalidAmount: "金额无效（必须大于 0）",
};

/** 待处置市民（界面视图模型；由适配器从快照映射，界面不直连快照字段名） */
interface AuctionItemView {
  id: string;
  label: string;
  debt: number;
  holdingsValue: number;
  overdueDays: number;
}

const AUCTION_ROW_HEIGHT = 43;
const AUCTION_VISIBLE_ROWS = 5;
const AUCTION_LIST_MAX_HEIGHT = AUCTION_ROW_HEIGHT * AUCTION_VISIBLE_ROWS;

interface AuctionPanelProps {
  pendingCount: number;
  items: AuctionItemView[];
  autoMode: boolean;
  lastStatus?: string;
  /** 贷款概况（字段未到可为空）。 */
  loans?: CitizenLoansView | null;
  /** 最近一次拍卖的回收 / 核销金额。 */
  lastRecovered?: number;
  lastWriteOff?: number;
  onAuctionAll: () => void;
  onAuctionOne: (id: string) => void;
}

/**
 * 违约拍卖区：**一个独立醒目按钮**（不藏在列表里）+ 待处置列表（逐行可单独拍卖）。
 * 按钮三态：自动处置中（禁用）/ 暂无可拍卖（禁用置灰）/ 拍卖 (N)（高亮）。
 * 点击先出二次确认（全按钮式，无 select/range）；确认后调 auctionAll。
 */
const AuctionPanel = ({
  pendingCount,
  items,
  autoMode,
  lastStatus,
  loans,
  lastRecovered,
  lastWriteOff,
  onAuctionAll,
  onAuctionOne,
}: AuctionPanelProps) => {
  const [confirming, setConfirming] = useState(false);
  // 默认折叠：折叠时只渲染 ⚖ 按钮 ⇒ 零额外高度（短视口一屏放下的关键）
  const [expanded, setExpanded] = useState(false);
  const blocked = autoMode || pendingCount <= 0;
  const buttonLabel = autoMode
    ? "自动处置中"
    : pendingCount > 0
      ? `拍卖 (${pendingCount})`
      : "暂无可拍卖";
  const statusCode = typeof lastStatus === "string" ? lastStatus.trim() : "";
  const statusText = statusCode ? AUCTION_STATUS_TEXT[statusCode] || statusCode : "";
  // 待处置合计只算一次（原来在 JSX 里内联 reduce 两次，且拼成一句长中文，
  // 空格一多就在游戏里被断成 4 行 —— 见下方成对格子的注释）。
  const pendingDebt = items.reduce((sum, item) => sum + item.debt, 0);
  const pendingHoldings = items.reduce((sum, item) => sum + item.holdingsValue, 0);

  return (
    <section className={styles.auctionSection}>
      <div className={styles.blockHead}>
        <span className={styles.blockTitle}>违约拍卖</span>
        <span className={styles.blockSub}>逾期市民的持仓将被强制拍卖用于偿债</span>
      </div>
      {/* 违约拍卖区的所有「标签 / 数值」都走同一个 .pairItem（49% 两列 + nowrap，
          定义在 styles.css 末尾的 .pairFlow 段），**不再复用 .smallStat** ——
          基础规则 `.smallStat { flex-direction: column }` 因此落不到这些格子上。
          原来的 summary 长句 `0 名市民 · 欠款 $0.00 · 可拍卖 $0.00` 会被空格断成 4 行
          （玩家第三次截图），已拆成「待处置 / 欠款总额 / 可拍卖」三对格子。 */}
      <div className={styles.pairFlow}>
        {loans ? (
          <>
            <div className={styles.pairItem}>
              <span>违约人数</span>
              <strong>{loans.overdueCount}</strong>
            </div>
            <div className={styles.pairItem}>
              <span>贷出总额</span>
              <strong>{formatMoney(loans.totalLent)}</strong>
            </div>
            <div className={styles.pairItem}>
              <span>应收利息</span>
              <strong>{formatMoney(loans.interestReceivable)}</strong>
            </div>
            <div className={styles.pairItem}>
              <span>已回收</span>
              <strong>{formatMoney(loans.recovered)}</strong>
            </div>
            <div className={styles.pairItem}>
              <span>坏账</span>
              <strong className={loans.badDebt > 0 ? styles.down : ""}>
                {formatMoney(loans.badDebt)}
              </strong>
            </div>
            <div className={styles.pairItem}>
              <span>回收率</span>
              <strong>{formatPercent2(loans.recoveryRatePercent)}</strong>
            </div>
          </>
        ) : null}
        <div className={styles.pairItem}>
          <span>待处置</span>
          <strong>{pendingCount} 名市民</strong>
        </div>
        <div className={styles.pairItem}>
          <span>欠款总额</span>
          <strong>{formatMoney(pendingDebt)}</strong>
        </div>
        <div className={styles.pairItem}>
          <span>可拍卖</span>
          <strong>{formatMoney(pendingHoldings)}</strong>
        </div>
      </div>
      <button
        className={
          blocked
            ? `${styles.auctionButton} ${styles.auctionButtonBlocked}`
            : styles.auctionButton
        }
        onClick={() => {
          if (blocked) {
            return;
          }
          setExpanded(true);
          setConfirming(true);
        }}
      >
        {buttonLabel}
      </button>
      {expanded && confirming && (
        <div className={styles.auctionConfirm}>
          <span>确认拍卖 {pendingCount} 笔？</span>
          <div className={styles.accountActions}>
            <button
              onClick={() => {
                setConfirming(false);
                onAuctionAll();
              }}
            >
              确认拍卖
            </button>
            <button onClick={() => setConfirming(false)}>取消</button>
          </div>
        </div>
      )}
      {statusText && (
        <div
          className={
            statusCode === "ok"
              ? `${styles.bankStatus} ${styles.bankStatusOk}`
              : `${styles.bankStatus} ${styles.bankStatusBad}`
          }
        >
          {statusText}
          {typeof lastRecovered === "number" && lastRecovered > 0
            ? `（回收 ${formatMoney(lastRecovered)}`
            : ""}
          {typeof lastRecovered === "number" && lastRecovered > 0 ? "）" : ""}
          {typeof lastWriteOff === "number" && lastWriteOff > 0
            ? `（核销 ${formatMoney(lastWriteOff)}）`
            : ""}
        </div>
      )}
      {expanded ? (
        items.length === 0 ? (
          <div className={styles.emptyState}>暂无需处置的市民</div>
        ) : (
          <OffsetScroll maxHeight={AUCTION_LIST_MAX_HEIGHT}>
            <div className={styles.auctionList}>
              {items.map((item) => (
                <div className={styles.auctionRow} key={item.id}>
                  <span className={styles.auctionName}>{item.label}</span>
                  <span className={styles.auctionMeta}>欠款 {formatMoney(item.debt)}</span>
                  <span className={styles.auctionMeta}>
                    可拍卖 {formatMoney(item.holdingsValue)}
                  </span>
                  <span className={styles.auctionMeta}>逾期 {item.overdueDays} 天</span>
                  <button
                    className={styles.ratioButton}
                    onClick={() => onAuctionOne(item.id)}
                  >
                    拍卖
                  </button>
                </div>
              ))}
            </div>
          </OffsetScroll>
        )
      ) : null}
    </section>
  );
};

/**
 * 「市银行」独立窗口（契约 §十八）。
 * 结构（**单列**）：总览条（BK / 市银行 / 城市名 + 关闭）
 *   → 银行账户（账户授信概况 / 利率 / 金额 / 存·取·借·还 / 状态行）
 *   → 市民贷款明细块（贷款审批 → 借款市民明细 → 市民贷款详情）
 *   → 违约拍卖区。
 * 全部按钮式；`.bankWindowBody` 自己滚动（overflow-y:auto），不加自绘滚动条。
 */
const BankWindow = () => {
  const snapshot = useValue(snapshotBinding);
  const localization = useLocalization();
  // 小窗口偏好变化时跟着重渲染（本窗口不参与主面板的排版计算）。
  useValue(smallWindowModeBinding);
  // 银行窗口是独立的一棵树，需要自己的尺寸状态。
  const fxEnv = useFxEnv();
  const fxAttrs = fxRootAttrs(fxEnv);
  const translate = (id: string, fallback: string) =>
    localization && typeof localization.translate === "function"
      ? localization.translate(id, fallback)
      : fallback;
  const bodyRef = useRef<any>(null);
  // 诊断用：body 的实际高度（cohtml 布局异步，只做回读，不参与排版）。
  const [bodyHeight, setBodyHeight] = useState(0);

  useEffect(() => {
    const read = () => {
      const host = bodyRef.current;
      if (!host) {
        return;
      }
      const next = host.clientHeight || 0;
      setBodyHeight((current) => (current === next ? current : next));
    };
    const timer = setInterval(read, 500);
    const first = setTimeout(read, 0);
    return () => {
      clearTimeout(first);
      clearInterval(timer);
    };
  }, []);

  /**
   * 快照 → 拍卖视图模型；字段缺失（旧版 C#）⇒ 整块不渲染。
   * useMemo：快照高频刷新时不必每次重算 / 重建数组（配合子组件的 React.memo）。
   */
  const auction = useMemo(() => {
    if (
      !Array.isArray(snapshot.pendingDisposals) ||
      typeof snapshot.auctionPendingCount !== "number"
    ) {
      return null;
    }
    const items: AuctionItemView[] = snapshot.pendingDisposals.slice(0, 20).map((item) => ({
      id: item.citizenId,
      label: item.citizenId === "all-defaulters" ? "全体违约市民" : `市民 ${item.citizenId}`,
      debt: item.totalOwed,
      holdingsValue: item.auctionableHoldingsValue,
      overdueDays: item.overdueDays,
    }));
    return {
      pendingCount: snapshot.auctionPendingCount,
      items,
      autoMode: snapshot.auctionRequireApproval === false,
      lastStatus: snapshot.lastAuctionStatus,
    };
  }, [
    snapshot.pendingDisposals,
    snapshot.auctionPendingCount,
    snapshot.auctionRequireApproval,
    snapshot.lastAuctionStatus,
  ]);

  /* 贷款审批四个回调：useCallback 固定引用 ⇒ LoanApprovalSection 的 React.memo 才生效。 */
  const handleToggleApprovalMode = useCallback(() => {
    const next = snapshot.loanApprovalMode === 1 ? 0 : 1;
    setLoanApprovalMode(next);
  }, [snapshot.loanApprovalMode]);
  const handleLoanApprove = useCallback((id: string) => loanApprove(id), []);
  const handleLoanReject = useCallback((id: string) => loanReject(id), []);
  const handleLoanApproveAll = useCallback(() => loanApproveAll(), []);

  const hostStyle: React.CSSProperties = {
    position: "fixed",
    left: 0,
    top: 0,
    width: "100%",
    height: "100%",
    background: undefined,
    pointerEvents: undefined,
  };

  /** 银行窗口与交易所面板共用同一个界面缩放设置（同一套锚点缩放写法）。 */
  const bankUiScalePercent = useValue(uiScalePercentBinding);
  const bankUiScale = uiScaleOf(bankUiScalePercent);
  const bankScaled = Math.abs(bankUiScale - 1) > 0.001;
  const bankAnchorStyle: React.CSSProperties = {
    position: "relative",
    width: "100%",
    height: "100%",
    transformOrigin: "top left",
    pointerEvents: "auto",
    ...(bankScaled ? scaledAnchorStyle(bankUiScale) : {}),
  };

  return (
    <div
      className={`${styles.overlay} ${styles.bankOverlay}`}
      {...fxAttrs}
      style={hostStyle}
    >
      <div
        className={
          bankScaled
            ? `${styles.panelAnchor} ${styles.bankPanelAnchor} ${styles.panelAnchorScaled}`
            : `${styles.panelAnchor} ${styles.bankPanelAnchor}`
        }
        style={bankAnchorStyle}
      >
        <Panel
          className={`${styles.panel} ${styles.bankPanel}`}
          onClose={() => bankPanel.close()}
        >
          {/* 1. 顶部总览条：与主面板同一套 .topBar 视觉，标识换成 BK */}
          <div
            className={styles.topBar}
            style={{
              position: "relative",
              zIndex: 5,
              pointerEvents: "auto",
              flex: "0 0 auto",
              width: "100%",
              boxSizing: "border-box",
            }}
          >
            <div className={styles.topBarLeft}>
              <span className={styles.topBarMark}>BK</span>
              <div className={styles.topBarTitles}>
                <div className={styles.topBarTitle}>
                  {translate("FinanceExchange.UI.BankTitle", "市银行")}
                </div>
                <div className={styles.topBarSub}>
                  {snapshot.cityName || "-"} · 存款 / 借款 / 违约拍卖
                </div>
              </div>
            </div>
            <div className={styles.topBarRight}>
              <button className={styles.closeButton} onClick={() => bankPanel.close()}>
                {translate("FinanceExchange.UI.Close", "关闭")}
              </button>
            </div>
          </div>
          <div className={styles.bankWindowBody} ref={bodyRef}>
            <div className={styles.centerStack}>
              {/* 单列：银行账户 → 市民贷款明细块 → 违约拍卖（不再左右两栏） */}
              {hasBankFields(snapshot) ? (
                <BankPanel
                  citizenLoanRatePercent={snapshot.citizenLoanRatePercent}
                  citizenLoanTermDays={snapshot.citizenLoanTermDays}
                  revision={snapshot.revision}
                  bank={snapshot.cityBank as CityBankView}
                  depositRatePercent={numberOf(snapshot.bankDepositRatePercent, 0)}
                  loanRatePercent={numberOf(snapshot.bankLoanRatePercent, 0)}
                  availableCredit={numberOf(snapshot.bankAvailableCredit, 0)}
                  creditScore={numberOf(snapshot.bankCreditScore, 0)}
                  lastStatus={snapshot.lastBankOperationStatus}
                  lastAmount={snapshot.lastBankOperationAmount}
                  onDeposit={(amount) => bankDeposit(amount)}
                  onWithdraw={(amount) => bankWithdraw(amount)}
                  onBorrow={(amount) => bankBorrow(amount)}
                  onRepay={(amount) => bankRepay(amount)}
                />
              ) : (
                <div className={styles.tabPanel}>
                  <div className={styles.emptyState}>
                    市银行暂不可用（旧版数据或银行未启用）
                  </div>
                </div>
              )}
              {/* 市民贷款明细块（玩家点名：放在「违约拍卖」上方）
                  贷款审批 → 借款市民明细 → 市民贷款详情 */}
              <div className={styles.bankLoanBlock}>
                <LoanApprovalSection
                  mode={snapshot.loanApprovalMode}
                  applications={snapshot.loanPendingApplications}
                  pendingCount={snapshot.loanPendingCount}
                  history={snapshot.loanApprovalHistory}
                  onToggleMode={handleToggleApprovalMode}
                  onApprove={handleLoanApprove}
                  onReject={handleLoanReject}
                  onApproveAll={handleLoanApproveAll}
                />
                <CitizenLoanBook
                  rows={snapshot.citizenLoanBook}
                  count={snapshot.citizenLoanBookCount}
                />
                <CitizenLoanDetail
                  loans={snapshot.citizenLoans}
                  installmentIndex={snapshot.loanInstallmentIndex}
                  installmentTotal={snapshot.loanInstallmentTotal}
                  nextInstallmentDay={snapshot.loanNextInstallmentDay}
                  overdueDays={snapshot.loanOverdueDays}
                  pendingCount={snapshot.auctionPendingCount}
                  lastAuctionStatus={snapshot.lastAuctionStatus}
                  lastRecovered={snapshot.lastAuctionRecovered}
                  lastWriteOff={snapshot.lastAuctionWriteOff}
                  prepaymentPenalty={snapshot.loanPrepaymentPenalty}
                  periodDue={snapshot.loanPeriodDue}
                  auctionAssetCount={snapshot.loanAuctionAssetCount}
                  auctionMarketValue={snapshot.loanAuctionMarketValue}
                  auctionClaim={snapshot.loanAuctionClaim}
                  auctionExpectedRecovery={snapshot.loanAuctionExpectedRecovery}
                  auctionHaircutPercent={snapshot.loanAuctionHaircutPercent}
                  auctionCoveragePercent={snapshot.loanAuctionCoveragePercent}
                />
              </div>
              {auction && (
                <AuctionPanel
                  pendingCount={auction.pendingCount}
                  items={auction.items}
                  autoMode={auction.autoMode}
                  lastStatus={auction.lastStatus}
                  loans={snapshot.citizenLoans}
                  lastRecovered={snapshot.lastAuctionRecovered}
                  lastWriteOff={snapshot.lastAuctionWriteOff}
                  onAuctionAll={() => auctionAll()}
                  onAuctionOne={(id) => auctionOne(id)}
                />
              )}
            </div>
          </div>
        </Panel>
      </div>
    </div>
  );
};

/** 银行窗口宿主（订阅 bankPanel 状态）。 */
const BankWindowHost = () => {
  const [open, setOpen] = useState(bankPanel.isOpen());
  // 小窗口开关放在宿主（UI 侧内存持久化：关面板再开仍在，重启游戏不保持）
  useEffect(() => bankPanel.subscribe(setOpen), []);
  return open ? <BankWindow /> : null;
};

/*
 * 「银行」入口按钮已删除：它原来是 `GameTopRight` 窄槽里的第 2 个按钮，会被裁掉
 * （玩家反馈"找不到市银行入口"）。现在入口只有一个，位于交易面板顶栏 `topBarRight`
 * （恒渲染，不依赖任何快照字段），见 `ExchangePanel` 的「市银行」按钮。
 * 状态通道 `bankPanel` 与 Ctrl+B 热键均未改动。
 */

/**
 * 全局热键（Ctrl+B）：挂在**已有的** Game 根组件里。
 * 本仓库没有任何既有热键机制（grep hotkey/keydown/KeyBind 全 0 命中），
 * 因此这是"UI 侧能收到按键时"的备选；正式热键需引擎侧注册后调用 bankPanel.toggle()。
 */
const useBankHotkey = () => {
  useEffect(() => {
    const onKeyDown = (event: any) => {
      if (!event || !event.ctrlKey || event.altKey || event.metaKey) {
        return;
      }
      if (String(event.key || "").toLowerCase() === "b") {
        bankPanel.toggle();
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, []);
};

/* =====================================================================
   城市债券页签（契约第十九）
   ===================================================================== */
/** 债券操作结果码 → 中文（与引擎约定的 6 码）。 */
const BOND_STATUS_TEXT: { [code: string]: string } = {
  ok: "操作成功",
  disabled: "债券市场已关闭",
  invalidAmount: "金额无效（必须大于 0）",
  insufficientFunds: "现金不足",
  insufficientHolding: "持有份额不足",
  noActiveBond: "当前没有在发债券",
};

/** 债券字段是否可用（旧版快照缺 key ⇒ 整块不渲染）。 */
const hasBondFields = (snapshot: ExchangeSnapshot): boolean =>
  !!snapshot.cityBond &&
  typeof snapshot.cityBond === "object" &&
  typeof snapshot.bondPricePercent === "number" &&
  typeof snapshot.bondDaysToMaturity === "number" &&
  typeof snapshot.bondIssueCap === "number";

interface BondPanelProps {
  active: boolean;
  issueTotal: number;
  playerHolding: number;
  couponPercent: number;
  issueDay: number;
  maturityDay: number;
  pricePercent: number;
  yieldPercent: number;
  daysToMaturity: number;
  issueCap: number;
  /** 市民合计持有面值。 */
  /** 市民贷款年利率（%）。 */
  citizenLoanRatePercent?: number;
  /** 市民贷款期限（天）。 */
  citizenLoanTermDays?: number;
  citizenHolding?: number;
  /** 累计付给市民的票息。 */
  citizenCouponPaid?: number;
  /** 市民最近净流入（正=净买入，负=净卖出）。 */
  citizenFlow?: number;
  revision: number;
  lastStatus?: string;
  lastAmount?: number;
  onIssue: (amount: number) => void;
  onBuy: (amount: number) => void;
  onSell: (amount: number) => void;
}

/**
 * 债券面板：
 *  - 有在发债券：面值总额 / 我的持有 / 票息 / 价格 / 收益率 / 距到期 / 发行日·到期日 / 最多可买
 *  - 无在发（`active=false` 或 `bondDaysToMaturity = -1`）：显示「暂无在发债券」+「发行」+「最多可发行 $issueCap」
 *    （**绝不显示 "-1 天"**）
 *  - 状态行固定：成功绿含金额 / 失败红含中文原因 / 带「第 N 次更新」
 */
const BondPanel = ({
  active,
  issueTotal,
  playerHolding,
  couponPercent,
  issueDay,
  maturityDay,
  pricePercent,
  yieldPercent,
  daysToMaturity,
  issueCap,
  citizenLoanRatePercent,
  citizenLoanTermDays,
  citizenHolding,
  citizenCouponPaid,
  citizenFlow,
  revision,
  lastStatus,
  lastAmount,
  onIssue,
  onBuy,
  onSell,
}: BondPanelProps) => {
  // 全仓卖出的二次确认
  const [confirmFull, setConfirmFull] = useState(false);
  const [amount, setAmount] = useState(BANK_AMOUNT_DEFAULT);
  const [opSeq, setOpSeq] = useState(0);

  useEffect(() => {
    setOpSeq((current) => current + 1);
  }, [revision]);

  // -1（或未在发）一律视为「没有在发债券」，不把它当天数显示
  const noActiveBond = !active || daysToMaturity < 0;
  const maxBuy = Math.max(0, issueTotal - playerHolding);
  const statusCode = typeof lastStatus === "string" ? lastStatus.trim() : "";
  const statusText = statusCode ? BOND_STATUS_TEXT[statusCode] || statusCode : "";
  const statusAmount =
    statusText && typeof lastAmount === "number" && Number.isFinite(lastAmount) && lastAmount > 0
      ? `：${formatMoney(lastAmount)}`
      : "";

  return (
    <div className={styles.tabPanel}>
      <section className={styles.bankSection}>
        <div className={styles.blockHead}>
          <span className={styles.blockTitle}>城市债券</span>
          <span className={styles.blockSub}>
            市财政发行 · 按面值百分比交易 · 到期还本付息
          </span>
        </div>

        <div className={styles.bankTwoCol}>
          <div className={styles.accountGrid}>
            {noActiveBond ? (
              <div className={styles.smallStat}>
                <span>状态</span>
                <strong>暂无在发债券</strong>
              </div>
            ) : (
              <>
                <div className={styles.smallStat}>
                  <span>面值总额</span>
                  <strong>{formatMoney(issueTotal)}</strong>
                </div>
                <div className={styles.smallStat}>
                  <span>我的持有</span>
                  <strong>{formatMoney(playerHolding)}</strong>
                </div>
                <div className={styles.smallStat}>
                  <span>市民持有</span>
                  <strong>{formatMoney(citizenHolding ?? 0)}</strong>
                </div>
                <div className={styles.smallStat}>
                  <span>票息</span>
                  <strong>{formatPercent2(couponPercent)}</strong>
                </div>
                <div className={styles.smallStat}>
                  <span>价格（面值 100）</span>
                  <strong>{formatPercent2(pricePercent)}</strong>
                </div>
              </>
            )}
          </div>
          <div className={styles.accountGrid}>
            {noActiveBond ? (
              <div className={styles.smallStat}>
                <span>最多可发行</span>
                <strong>{formatMoney(issueCap)}</strong>
              </div>
            ) : (
              <>
                <div className={styles.smallStat}>
                  <span>收益率</span>
                  <strong>{formatPercent2(yieldPercent)}</strong>
                </div>
                <div className={styles.smallStat}>
                  <span>距到期</span>
                  <strong>{daysToMaturity} 天</strong>
                </div>
                <div className={styles.smallStat}>
                  <span>发行日 → 到期日</span>
                  <strong>
                    {issueDay} → {maturityDay}
                  </strong>
                </div>
                <div className={styles.smallStat}>
                  <span>最多可买</span>
                  <strong>{formatMoney(maxBuy)}</strong>
                </div>
              </>
            )}
          </div>
        </div>

        <div className={styles.bankOpsRow}>
          <div className={styles.bankAmountRow}>
            <DragSlider
              value={Math.max(BANK_AMOUNT_MIN, Math.min(BANK_AMOUNT_MAX, amount))}
              maximum={BANK_AMOUNT_MAX}
              step={BANK_AMOUNT_STEP}
              onChange={setAmount}
              label={noActiveBond ? "发行面值" : "交易面值"}
              formatValue={(value) => formatMoney(value)}
            />
            <div className={styles.bankLimitHint}>
              {noActiveBond
                ? `最多可发行 ${formatMoney(issueCap)}`
                : `最多可买 ${formatMoney(maxBuy)}`}
              {typeof citizenCouponPaid === "number" && citizenCouponPaid > 0
                ? ` · 市民票息 ${formatMoney(citizenCouponPaid)}`
                : ""}
              {typeof citizenFlow === "number" && citizenFlow !== 0
                ? ` · 市民${citizenFlow > 0 ? "净买入" : "净卖出"} ${formatMoney(Math.abs(citizenFlow))}`
                : ""}
            </div>
          </div>
          <div className={styles.bankQuickRow}>
            {BANK_QUICK_AMOUNTS.map((quick) => (
              <button
                key={quick.value}
                className={styles.ratioButton}
                onClick={() => setAmount(quick.value)}
              >
                {quick.label}
              </button>
            ))}
            <button className={styles.ratioButton} onClick={() => setAmount(BANK_AMOUNT_DEFAULT)}>
              重置
            </button>
          </div>
        </div>

        <div className={styles.accountActions}>
          <button onClick={() => onIssue(amount)}>发行</button>
          <button
            className={noActiveBond ? styles.bankActionBlocked : ""}
            onClick={() => {
              if (noActiveBond) {
                return;
              }
              onBuy(amount);
            }}
          >
            买入
          </button>
          <button
            className={noActiveBond ? styles.bankActionBlocked : ""}
            onClick={() => {
              if (noActiveBond) {
                return;
              }
              onSell(amount);
            }}
          >
            卖出
          </button>
          <button
            className={playerHolding > 0 ? "" : styles.bankActionBlocked}
            onClick={() => {
              if (playerHolding <= 0) {
                return;
              }
              if (!confirmFull) {
                setConfirmFull(true);
                return;
              }
              setConfirmFull(false);
              onSell(playerHolding);
            }}
          >
            {confirmFull ? `确认全仓卖出 ${formatMoney(playerHolding)}？` : "全仓卖出"}
          </button>
        </div>

        <div
          className={
            statusCode
              ? BOND_STATUS_TEXT[statusCode] === BOND_STATUS_TEXT.ok
                ? `${styles.bankStatus} ${styles.bankStatusOk}`
                : `${styles.bankStatus} ${styles.bankStatusBad}`
              : `${styles.bankStatus} ${styles.bankStatusIdle}`
          }
        >
          {statusCode ? `${statusText}${statusAmount}` : "尚未进行债券操作"}
          {statusCode ? ` · 第 ${opSeq} 次更新` : ""}
        </div>
      </section>
    </div>
  );
};

/* =====================================================================
   龙虎榜页签（契约第二十）
   ===================================================================== */
const LEADERBOARD_ROW_HEIGHT = 132;
const LEADERBOARD_VISIBLE_ROWS = 3;
const LEADERBOARD_LIST_MAX_HEIGHT = LEADERBOARD_ROW_HEIGHT * LEADERBOARD_VISIBLE_ROWS;

/** 上榜原因三值 → 中文（只会有这三种）。 */
const LEADERBOARD_REASON_TEXT: { [key: string]: string } = {
  change: "涨跌幅",
  turnover: "换手率",
  cumulative: "连续3日累计",
};

const leaderboardReasonText = (reason: string) => LEADERBOARD_REASON_TEXT[reason] || reason;

/** 席位列表（买家五席 / 卖家五席）：玩家席位高亮。空侧给占位，避免看起来像丢数据。 */
const LeaderboardSeats = ({ title, seats }: { title: string; seats: LeaderboardSeatView[] }) => (
  <div className={styles.leaderSeatCol}>
    <div className={styles.leaderSeatTitle}>{title}</div>
    {(seats || []).length === 0 && (
      <div className={styles.leaderSeatRow}>
        <span className={styles.leaderSeatName}>—</span>
      </div>
    )}
    {(seats || []).slice(0, 5).map((seat, index) => (
      <div
        className={
          seat.isPlayer
            ? `${styles.leaderSeatRow} ${styles.leaderSeatPlayer}`
            : styles.leaderSeatRow
        }
        key={`${seat.name}-${index}`}
      >
        <span className={styles.leaderSeatName}>{seat.name}</span>
        <span className={styles.leaderSeatAmount}>{formatMoney(seat.amount)}</span>
      </div>
    ))}
  </div>
);

interface LeaderboardPanelProps {
  enabled: boolean;
  keepDays: number;
  /** 当前生效的上榜阈值（%），由快照 `leaderboardChangePercent` 下发。 */
  changePercent: number;
  /** 当前生效的换手率阈值（%），由快照 `leaderboardTurnoverPercent` 下发。 */
  turnoverPercent: number;
  rows: LeaderboardRowView[];
}

/**
 * 龙虎榜：**最新在前**（按快照数组顺序渲染，快照已按 |涨跌幅| 降序取 Top N，UI 不再排序）。
 * 每条显示 日期 / 标的 / 上榜原因（三值中文）/ 涨跌幅 / 换手 / 3日累计 / 成交额，
 * 下面买家五席 · 卖家五席两列（金额走唯一 formatMoney，玩家席位高亮）。
 * enabled=false ⇒ 明确提示「需开启交易时段限制」；
 * enabled=true 但无记录 ⇒ 说明「当日无标的达到上榜阈值（涨跌幅 ≥X% / 换手率 ≥Y%）」，
 * X/Y 取**实际生效**的阈值（不再让玩家以为没接数据）。
 */
const LeaderboardPanel = ({
  enabled,
  keepDays,
  changePercent,
  turnoverPercent,
  rows,
}: LeaderboardPanelProps) => (
  <div className={styles.tabPanel}>
    <section className={styles.bankSection}>
      <div className={styles.blockHead}>
        <span className={styles.blockTitle}>龙虎榜</span>
        <span className={styles.blockSub}>保留最近 {keepDays} 个交易日 · 最新在前</span>
      </div>
      {!enabled && (
        <div className={`${styles.bankStatus} ${styles.bankStatusBad}`}>
          龙虎榜未生效：需开启交易时段限制（并打开龙虎榜开关）
        </div>
      )}
      {rows.length === 0 ? (
        <div className={styles.emptyState}>
          {enabled
            ? `暂无上榜记录：当日无标的达到上榜阈值（涨跌幅 ≥${formatPercent2(
                changePercent,
              )} / 换手率 ≥${formatPercent2(turnoverPercent)}）`
            : "暂无上榜记录（当前未启用）"}
        </div>
      ) : (
        <OffsetScroll maxHeight={LEADERBOARD_LIST_MAX_HEIGHT}>
          <div className={styles.leaderList}>
            {rows.map((row, index) => (
              <div className={styles.leaderCard} key={`${row.assetId}-${row.dayIndex}-${index}`}>
                <div className={styles.leaderHead}>
                  <span className={styles.leaderDay}>第 {row.dayIndex} 天</span>
                  <span className={styles.leaderSymbol}>{row.symbol}</span>
                  <span className={styles.leaderReason}>{leaderboardReasonText(row.reason)}</span>
                  <span className={styles.leaderStat}>涨跌 {formatPercent2(row.changePercent)}</span>
                  <span className={styles.leaderStat}>换手 {formatPercent2(row.turnoverPercent)}</span>
                  <span className={styles.leaderStat}>
                    3日 {formatPercent2(row.cumulative3DayPercent)}
                  </span>
                  <span className={styles.leaderTurnover}>
                    成交额 {formatMoney(row.turnoverAmount)}
                  </span>
                </div>
                <div className={styles.leaderSeats}>
                  <LeaderboardSeats title="买家五席" seats={row.buySeats} />
                  <LeaderboardSeats title="卖家五席" seats={row.sellSeats} />
                </div>
              </div>
            ))}
          </div>
        </OffsetScroll>
      )}
    </section>
  </div>
);

/* =====================================================================
   交易中心区块（独立模组 ExchangeBuilding 的只读快照）
   ===================================================================== */
interface BuildingCenterView {
  revision?: number;
  statusMessage?: string;
  cityName?: string;
  prefabReady?: boolean;
  prefabName?: string;
  templateName?: string;
  templateLotText?: string;
  templateHeight?: number;
  buildingCount?: number;
  hasBuilding?: boolean;
  menuLocked?: boolean;
  extrasRemovedTotal?: number;
  exchangeLevel?: number;
  buildingLevel?: number;
  levelNameZh?: string;
  levelNameEn?: string;
  feeDiscountPercent?: number;
  creditBonusPercent?: number;
  levelSourceText?: string;
  bridgeReady?: boolean;
  tradingFeePercent?: number;
  feeBasePercent?: number;
  bankCreditLimitFactor?: number;
  creditBaseFactor?: number;
  effectNoteZh?: string;
  effectNoteEn?: string;
  /** 该 prefab 是否可手动放置（false ⇒ 区划建筑，面板要警告）。 */
  prefabPlaceable?: boolean;
  /** 建造菜单分类名。 */
  menuGroupName?: string;
}

/**
 * 交易中心：放在「交易所」页签里的**紧凑区块**（不加第 9 个页签）。
 * 核心是 levelSourceText（等级 0 时为空串 ⇒ 回退 effectNoteZh）；
 * bridgeReady=false 显示警告；字段缺失整块不渲染；rescan 只由用户点「重新探测」触发。
 */
const BuildingCenterBlock = ({
  data,
  onRescan,
}: {
  data: BuildingCenterView | null;
  onRescan: () => void;
}) => {
  if (!data || typeof data.buildingLevel !== "number") {
    return null;
  }
  const level = data.buildingLevel;
  const bridgeOk = data.bridgeReady !== false;
  const sourceText =
    level > 0 && data.levelSourceText ? data.levelSourceText : data.effectNoteZh || "";
  const feeText =
    typeof data.tradingFeePercent === "number" && typeof data.feeBasePercent === "number"
      ? `原 ${formatPercent2(data.feeBasePercent)} → 现 ${formatPercent2(data.tradingFeePercent)}`
      : "";

  return (
    <section className={styles.buildingBlock}>
      <div className={styles.buildingHead}>
        <span className={styles.buildingTitle}>交易中心</span>
        {!bridgeOk && <span className={styles.buildingWarn}>桥未连通</span>}
        <span className={styles.buildingMeta}>
          {data.buildingCount ?? 0} 座 · {data.levelNameZh || `等级 ${level}`}
        </span>
        <button className={styles.buildingRescan} onClick={() => onRescan()}>
          重新探测
        </button>
      </div>
      {sourceText && <div className={styles.buildingSource}>{sourceText}</div>}
      {data.prefabPlaceable === false && (
        <div className={styles.buildingWarn}>
          当前模板不可手动放置（区划建筑），请在设置里重新探测
        </div>
      )}
      {data.menuGroupName ? (
        <div className={styles.buildingMeta}>建造菜单分类：{data.menuGroupName}</div>
      ) : null}
      <div className={styles.buildingStats}>
        <span>手续费折扣 {formatPercent2(data.feeDiscountPercent ?? 0)}</span>
        <span>授信加成 {formatPercent2(data.creditBonusPercent ?? 0)}</span>
        {feeText && <span>{feeText}</span>}
      </div>
    </section>
  );
};

/* =====================================================================
   市民贷款详情（银行窗口底部；利用去掉滚动条后的空白区）
   ===================================================================== */
interface LoanDetailProps {
  loans?: CitizenLoansView | null;
  installmentIndex?: number;
  installmentTotal?: number;
  nextInstallmentDay?: number;
  overdueDays?: number;
  pendingCount?: number;
  lastAuctionStatus?: string;
  lastRecovered?: number;
  lastWriteOff?: number;
  prepaymentPenalty?: number;
  auctionAssetCount?: number;
  auctionMarketValue?: number;
  auctionClaim?: number;
  auctionExpectedRecovery?: number;
  auctionHaircutPercent?: number;
  auctionCoveragePercent?: number;
  periodDue?: number;
}

/** lastAuctionStatus 8 码中文（与拍卖区同一套）。 */
const AUCTION_STATUS_TEXT: { [code: string]: string } = {
  ok: "拍卖完成",
  disabled: "拍卖已关闭",
  nonePending: "没有待拍卖的项",
  notApprovalMode: "当前不是需批准模式",
  alreadyAuctioned: "该笔已被拍卖",
  insufficientHoldings: "可拍卖持仓不足",
  invalidAmount: "金额无效",
};

/**
 * 单条 flex 行流：每对「标签 / 数值」横排（标签左、数值右），成对换行铺满整行；
 * 回收率色条独占一行。贷出总额为 0 ⇒ 空态。全部 flex: 0 0 auto，不引入滚动条。
 * （曾用左右两列竖排，玩家截图：cohtml 把嵌套列的 auto basis 量成 0 ⇒ 一字一行。）
 */
const CitizenLoanDetailImpl = ({
  loans,
  installmentIndex,
  installmentTotal,
  nextInstallmentDay,
  overdueDays,
  pendingCount,
  lastAuctionStatus,
  lastRecovered,
  lastWriteOff,
  prepaymentPenalty,
  periodDue,
  auctionAssetCount,
  auctionMarketValue,
  auctionClaim,
  auctionExpectedRecovery,
  auctionHaircutPercent,
  auctionCoveragePercent,
}: LoanDetailProps) => {
  // 无数据也要有可见说明（不能整块不渲染 ⇒ 玩家以为"打不开"）
  const totalLent = loans ? numberOf(loans.totalLent, 0) : 0;
  const rate = clampNumber(numberOf(loans ? loans.recoveryRatePercent : 0, 0), 0, 100);

  return (
    <section className={styles.loanDetailSection}>
      <div className={styles.blockHead}>
        <span className={styles.blockTitle}>市民贷款详情</span>
      </div>
      <AuctionQuoteSection
        assetCount={auctionAssetCount}
        marketValue={auctionMarketValue}
        claim={auctionClaim}
        expectedRecovery={auctionExpectedRecovery}
        haircutPercent={auctionHaircutPercent}
        coveragePercent={auctionCoveragePercent}
      />

      {totalLent <= 0 ? (
        <div className={styles.emptyState}>暂无市民贷款（银行放贷后此处显示明细）</div>
      ) : (
        /* 一行流：每对「标签 / 数值」是一个 49% 宽的格子（.pairItem），标签左、数值右，
           成对换行。**所有格子的 className 逐字相同**，不再有 .smallStat /
           .loanStatNowrap / .loanStatWide 之类的差异化类名 —— 玩家第三次截图里
           「分期进度」「下一期到期」竖排、而「本期应还」「逾期天数」横排，
           两者 className 本来就一样，差别只在值里有没有空格可断；
           现在宽度是百分比 49%（不依赖引擎量宽）、内层三层 nowrap，
           值太长的「最近拍卖」用 .pairItemWide 独占一行。 */
        <div className={styles.pairFlow}>
          <div className={styles.pairItem}>
            <span>借款人数</span>
            <strong>{numberOf(loans ? loans.borrowerCount : 0, 0)}</strong>
          </div>
          <div className={styles.pairItem}>
            <span>贷出总额</span>
            <strong>{formatMoney(totalLent)}</strong>
          </div>
          <div className={styles.pairItem}>
            <span>未偿本金</span>
            <strong>{formatMoney(numberOf(loans ? loans.principalOutstanding : 0, 0))}</strong>
          </div>
          <div className={styles.pairItem}>
            <span>应收利息</span>
            <strong>{formatMoney(numberOf(loans ? loans.interestReceivable : 0, 0))}</strong>
          </div>
          <div className={styles.pairItem}>
            <span>应收违约金</span>
            <strong>{formatMoney(numberOf(loans ? loans.penaltyReceivable : 0, 0))}</strong>
          </div>
          <div className={styles.pairItem}>
            <span>已回收</span>
            <strong>{formatMoney(numberOf(loans ? loans.recovered : 0, 0))}</strong>
          </div>
          <div className={styles.pairItem}>
            <span>坏账</span>
            <strong className={numberOf(loans ? loans.badDebt : 0, 0) > 0 ? styles.down : ""}>
              {formatMoney(numberOf(loans ? loans.badDebt : 0, 0))}
            </strong>
          </div>
          <div className={styles.pairItem}>
            <span>回收率</span>
            <strong>{formatPercent2(rate)}</strong>
          </div>
          <div className={`${styles.pairItemWide} ${styles.loanRateBar}`}>
            <div className={styles.loanRateFill} style={{ width: `${Math.round(rate)}%` }} />
          </div>

          {/* 分期与逾期（缺字段就少显示几行） */}
          {typeof installmentTotal === "number" && installmentTotal > 0 ? (
            <div className={styles.pairItem}>
              <span>分期进度</span>
              <strong>
                第 {numberOf(installmentIndex, 0)} / {installmentTotal} 期
              </strong>
            </div>
          ) : null}
          {typeof periodDue === "number" && periodDue > 0 ? (
            <div className={styles.pairItem}>
              <span>本期应还</span>
              <strong>{formatMoney(periodDue)}</strong>
            </div>
          ) : null}
          {typeof nextInstallmentDay === "number" && nextInstallmentDay >= 0 ? (
            <div className={styles.pairItem}>
              <span>下一期到期</span>
              <strong>第 {nextInstallmentDay} 天</strong>
            </div>
          ) : null}
          {typeof overdueDays === "number" ? (
            <div className={styles.pairItem}>
              <span>逾期天数</span>
              <strong className={overdueDays > 0 ? styles.down : ""}>{overdueDays} 天</strong>
            </div>
          ) : null}
          <div className={styles.pairItem}>
            <span>逾期人数</span>
            <strong className={numberOf(loans ? loans.overdueCount : 0, 0) > 0 ? styles.down : ""}>
              {numberOf(loans ? loans.overdueCount : 0, 0)}
            </strong>
          </div>
          <div className={styles.pairItem}>
            <span>待处置笔数</span>
            <strong>{numberOf(pendingCount, 0)}</strong>
          </div>
          {typeof prepaymentPenalty === "number" && prepaymentPenalty > 0 ? (
            <div className={styles.pairItem}>
              <span>提前还款违约金</span>
              <strong>{formatMoney(prepaymentPenalty)}</strong>
            </div>
          ) : null}
          {lastAuctionStatus ? (
            <div className={`${styles.pairItem} ${styles.pairItemWide}`}>
              <span>最近拍卖</span>
              <strong>
                {LOAN_AUCTION_STATUS_TEXT[lastAuctionStatus] || lastAuctionStatus}
                {typeof lastRecovered === "number" && lastRecovered > 0
                  ? ` · 回收 ${formatMoney(lastRecovered)}`
                  : ""}
                {typeof lastWriteOff === "number" && lastWriteOff > 0
                  ? ` · 核销 ${formatMoney(lastWriteOff)}`
                  : ""}
              </strong>
            </div>
          ) : null}
        </div>
      )}
    </section>
  );
};

/** 数据未变就不重渲染（银行窗口每次快照刷新都会重渲染父级）。 */
const CitizenLoanDetail = React.memo(CitizenLoanDetailImpl);
