/*
 * 「资管」页签 —— 基金经理（轻量版）。
 *
 * 口径（docs/fund-manager/spec.md + 任务卡 A005）：
 *   · 基金只持现金，NAV / 费用 / 盈亏全部由 C# FundRules 算好，界面**不得自算**；
 *   · 行内 open / closed 是 0/1（C# writer 不写裸布尔，绕开 Cohtml 吞参）；
 *   · 操作全部走单字符串触发器：createFund / subscribeFund / redeemFund / setFundOpen / closeFund；
 *   · 老快照没有 ext.funds ⇒ 空态引导，不显示 0 值的假净值；
 *   · 布局主体仍走内联纯 flex；A005 起在 styles.css 末尾新增少量 fund* 类
 *     （:focus 高对比描边 / .fundHint 提示文字 / .fundConfirmLayer 清盘确认层）：
 *     伪类选择器与覆盖层无法内联表达，任务卡 A005 允许改 styles.css；
 *   · A005 ①净值解释卡：只用引擎下发字段 —— 调仓费**无累计快照键**
 *     （仅有近 3 日口径 fundReportFee），如实标「未单独下发」不臆造拆分，
 *     费用合计只含管理费与业绩报酬两个严格累计键之和；
 *   · A005 ②清盘确认框：份额与预计兑付（份额 × 引擎下发的单位净值，
 *     与「外部份额市值」同款乘法展示，不新增口径）；Esc 可取消、确认才发 closeFund；
 *   · A005 ③可访问性：禁用原因 aria-live 内联播报、表单有 aria-label、
 *     焦点高对比描边（.fundFocusAid）；确认框挂 document.body（面板本体同款 Portal 先例）。
 */
import * as React from "react";
import { createPortal } from "react-dom";
import { FundRowView } from "exchange/types";
import styles from "exchange/styles.css";

const num = (value: number | undefined) =>
  typeof value === "number" && isFinite(value) ? value : 0;

const text = (value: string | undefined) => (typeof value === "string" ? value : "");

const group = (value: string) => value.replace(/\B(?=(\d{3})+(?!\d))/g, ",");

/** 金额自适应万 / 亿（cohtml 禁用 toLocaleString）。 */
const money = (value: number) => {
  const n = num(value);
  const abs = Math.abs(n);
  if (abs >= 1e8) {
    return group((n / 1e8).toFixed(2)) + "亿";
  }

  if (abs >= 1e4) {
    return group((n / 1e4).toFixed(1)) + "万";
  }

  return group(n.toFixed(0)) + "元";
};

const signedMoney = (value: number) => {
  const n = num(value);
  return (n > 0 ? "+" : "") + money(n);
};

const shares = (value: number) => group(String(Math.max(0, Math.round(num(value)))));

const nav = (value: number) => {
  const n = num(value);
  return n > 0 ? n.toFixed(4) : "—";
};

const feePercent = (value: number) => {
  const n = num(value) * 100;
  return n.toFixed(2) + "%";
};

const signedPercent = (value: number) => {
  const n = num(value) * 100;
  return (n > 0 ? "+" : "") + n.toFixed(2) + "%";
};

/** 净值曲线：C# 下发逗号分隔字符串，这里只做解析与展示。 */
const parseSeries = (value: string) => {
  const result: number[] = [];
  text(value)
    .split(",")
    .forEach((item) => {
      const parsed = Number(item);
      if (isFinite(parsed)) {
        result.push(parsed);
      }
    });
  return result;
};

interface BasketSlice {
  symbol: string;
  weight: number;
}

/** 策略权重：C# 下发 `SYM:35.0/SYM2:25.0`。 */
const parseBasket = (value: string) => {
  const result: BasketSlice[] = [];
  text(value)
    .split("/")
    .forEach((item) => {
      const sep = item.lastIndexOf(":");
      if (sep <= 0) {
        return;
      }
      const symbol = item.slice(0, sep);
      const weight = Number(item.slice(sep + 1));
      if (symbol && isFinite(weight)) {
        result.push({ symbol, weight });
      }
    });
  return result;
};

const COLORS = {
  border: "#2a2d2f",
  head: "#15181a",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  faint: "#a09b91",
  up: "#e5726f",
  down: "#3f9e6a",
  button: "#1a1d1f",
  buttonDisabled: "#15181a",
};

const cardStyle: React.CSSProperties = {
  display: "flex",
  flexDirection: "column",
  flex: "0 0 auto",
  width: "100%",
  border: "1px solid " + COLORS.border,
  borderRadius: 4,
  overflow: "hidden",
  boxSizing: "border-box",
};

const rowStyle: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  gap: 8,
  padding: "6px 10px",
  borderTop: "1px solid #15181a",
  boxSizing: "border-box",
};

const titleStyle: React.CSSProperties = {
  color: COLORS.title,
  fontSize: 16,
  fontWeight: 600,
};

const textStyle: React.CSSProperties = {
  fontSize: 14,
  color: COLORS.text,
  overflow: "hidden",
  textOverflow: "ellipsis",
  whiteSpace: "nowrap",
  minWidth: 0,
};

const dimStyle: React.CSSProperties = {
  ...textStyle,
  color: COLORS.dim,
};

const inputStyle: React.CSSProperties = {
  background: "#0f1112",
  color: COLORS.text,
  border: "1px solid " + COLORS.border,
  borderRadius: 3,
  padding: "5px 8px",
  fontSize: 14,
  minWidth: 0,
  boxSizing: "border-box",
};

const buttonStyle = (enabled: boolean): React.CSSProperties => ({
  background: enabled ? COLORS.button : COLORS.buttonDisabled,
  color: enabled ? COLORS.text : COLORS.faint,
  border: "1px solid " + COLORS.border,
  borderRadius: 3,
  padding: "5px 12px",
  fontSize: 14,
  cursor: enabled ? "pointer" : "default",
  pointerEvents: "auto",
});

const STRATEGIES = [
  { id: 0, label: "宽基" },
  { id: 1, label: "红利" },
  { id: 2, label: "成长" },
  { id: 3, label: "事件" },
];

/** 迷你净值走势：用等宽竖条近似曲线（Cohtml 不支持 canvas / SVG 的稳定绘制）。 */
const NavSpark = ({ series }: { series: number[] }) => {
  if (series.length < 2) {
    return null;
  }

  let min = series[0];
  let max = series[0];
  for (let i = 1; i < series.length; i++) {
    if (series[i] < min) {
      min = series[i];
    }
    if (series[i] > max) {
      max = series[i];
    }
  }

  const span = max - min > 1e-9 ? max - min : 1;
  const rising = series[series.length - 1] >= series[0];
  return (
    <div
      style={{ display: "flex", alignItems: "flex-end", gap: 1, height: 26, width: 132, flex: "0 0 auto" }}
      title={"区间 " + signedPercent(series[series.length - 1] / series[0] - 1)}
    >
      {series.map((value, index) => (
        <div
          key={index}
          style={{
            flex: "1 1 0",
            minWidth: 1,
            height: 4 + ((value - min) / span) * 22 + "px",
            background: rising ? COLORS.up : COLORS.down,
            opacity: 0.85,
          }}
        />
      ))}
    </div>
  );
};

const Stat = ({ label, value, color }: { label: string; value: string; color?: string }) => (
  <div style={{ display: "flex", flexDirection: "column", gap: 2, flex: "1 1 0", minWidth: 0 }}>
    <span style={{ fontSize: 12, color: COLORS.faint }}>{label}</span>
    <span style={{ ...textStyle, color: color || COLORS.text, fontWeight: 600 }} title={value}>
      {value}
    </span>
  </div>
);

/** 覆盖层挂到 document.body（ExchangeApp 面板本体同款先例）：跳出 OffsetScroll 的 transform
 * 位移与 overflow 裁剪，确认框不随右栏内容滚动；Portal 失败则原地降级，至少可见。 */
const PortalOrInline = ({ children }: { children: React.ReactNode }) => {
  const body = typeof document !== "undefined" ? document.body : null;
  if (!body) {
    return <div>{children}</div>;
  }
  try {
    return createPortal(children, body);
  } catch {
    return <div>{children}</div>;
  }
};

/**
 * A005 ②清盘确认框：份额与预计兑付给足再看一眼，取消（含 Esc）随时反悔，
 * 点「确认清盘」才回传 closeFund。兑付 = 份额 × 引擎下发的单位净值，
 * 与卡片头部「外部份额市值」同一乘法展示口径，前端不新增任何费率推导。
 * 市民池未启用且仍有外部份额时，提示引擎将拒绝清盘并保留权益（spec 既有规则）。
 */
const FundCloseConfirm = ({
  row,
  poolEnabled,
  cancelRef,
  onCancel,
  onConfirm,
}: {
  row: FundRowView;
  poolEnabled: boolean;
  cancelRef: { current: HTMLButtonElement | null };
  onCancel: () => void;
  onConfirm: () => void;
}) => {
  const navValue = num(row.fundNav);
  const playerPayout = num(row.fundPlayerShares) * navValue;
  const externalPayout = num(row.fundExternalShares) * navValue;
  const totalPayout = playerPayout + externalPayout;
  const externalShares = num(row.fundExternalShares);
  return (
    <div className={styles.fundConfirmLayer} role="dialog" aria-modal="true" aria-label="基金清盘确认">
      <div className={styles.closeCard}>
        <div className={styles.closeCardHead}>{"清盘确认"}</div>
        <div className={styles.closeCardNote}>
          {text(row.fundName) + " 将按当前单位净值兑付全部份额后关闭，份额注销，操作不可撤销。"}
        </div>
        <div className={styles.fundConfirmRows}>
          <div className={styles.fundConfirmRow}>
            <span className={styles.fundConfirmRowLabel}>{"玩家份额"}</span>
            <span className={styles.fundConfirmRowValue}>
              {shares(row.fundPlayerShares) + " 份 · 预计兑付 " + money(playerPayout)}
            </span>
          </div>
          <div className={styles.fundConfirmRow}>
            <span className={styles.fundConfirmRowLabel}>{"外部份额"}</span>
            <span className={styles.fundConfirmRowValue}>
              {shares(externalShares) + " 份 · 预计兑付 " + money(externalPayout)}
            </span>
          </div>
          <div className={styles.fundConfirmRow}>
            <span className={styles.fundConfirmRowLabel}>{"合计兑付"}</span>
            <span className={styles.fundConfirmRowValue}>{money(totalPayout)}</span>
          </div>
          <div className={styles.fundConfirmRow}>
            <span className={styles.fundConfirmRowLabel}>{"基金现金 / 单位净值"}</span>
            <span className={styles.fundConfirmRowValue}>{money(row.fundCash) + " / " + nav(navValue)}</span>
          </div>
        </div>
        {!poolEnabled && externalShares > 0 ? (
          <div className={styles.closeCardWarn}>
            {"市民资金池未启用且仍有外部份额：引擎将拒绝清盘并保留权益（需先开通市民资金池或等外部份额清零）。"}
          </div>
        ) : null}
        <div className={styles.fundFocusAid + " " + styles.closeCardActions}>
          <button className={styles.focusClear} ref={cancelRef} onClick={onCancel} autoFocus={true}>
            {"取消（Esc）"}
          </button>
          <button className={styles.closeRow} onClick={onConfirm} title="按份额比例兑付后清盘">
            {"确认清盘"}
          </button>
        </div>
      </div>
    </div>
  );
};

const FundCard = ({
  row,
  availableCash,
  poolAvailable,
  onSubscribe,
  onRedeem,
  onToggleOpen,
  onClose,
}: {
  row: FundRowView;
  availableCash: number;
  poolAvailable: boolean;
  onSubscribe: (fundId: string, amount: number) => void;
  onRedeem: (fundId: string, amount: number) => void;
  onToggleOpen: (fundId: string, open: boolean) => void;
  onClose: (fundId: string) => void;
}) => {
  const [flow, setFlow] = React.useState("10000");
  const [closing, setClosing] = React.useState(false);
  const cancelRef = React.useRef<HTMLButtonElement | null>(null);
  // A009 审查（F3）：申购 / 赎回双击闸门 —— 快照刷新周期内双击会真实双发
  //（两笔都付得起时 C# 只能照单全收），500ms 静默窗与主下单票 orderPendingRef 同源。
  const submitGuardRef = React.useRef(0);
  const fundId = text(row.fundId);
  const closed = num(row.fundClosed) !== 0;
  const open = num(row.fundOpen) !== 0;
  const amount = Math.max(0, Math.round(num(Number(flow))));
  const playerValue = num(row.fundPlayerShares) * num(row.fundNav);
  const canSubscribe = !closed && amount >= 10000 && amount <= availableCash;
  const canRedeem = !closed && amount >= 10000 && amount <= playerValue && amount <= num(row.fundCash);
  const hasShortfall = num(row.fundSettlementShortfall) > 0.0001;
  const dayPnl = num(row.fundDayPnl);
  const navSeries = parseSeries(row.fundNavHistory);
  const basket = parseBasket(row.fundBasket);
  const highWaterNav = num(row.fundHighWaterNav);
  const highWaterProgress = highWaterNav > 0 ? num(row.fundNav) / highWaterNav - 1 : 0;
  const drawdown = num(row.fundDrawdown);

  // A005 ③：禁用原因内联（aria-live 播报）——按钮为什么不可点，不用鼠标悬停也看得到。
  const belowMinimum = amount < 10000;
  const subscribeReason = closed
    ? ""
    : belowMinimum
      ? "申购不可用：金额低于 1 万"
      : amount > availableCash
        ? "申购不可用：账户现金不足（可用 " + money(availableCash) + "）"
        : "";
  const redeemReason = closed
    ? ""
    : belowMinimum
      ? "赎回不可用：金额低于 1 万"
      : amount > playerValue
        ? "赎回不可用：超过持仓市值（约 " + money(playerValue) + "）"
        : amount > num(row.fundCash)
          ? "赎回不可用：基金现金不足（" + money(row.fundCash) + "）"
          : "";
  const flowHints = [subscribeReason, redeemReason].filter((item) => item.length > 0);

  // A005 ②：确认框可 Esc 取消；打开时把焦点交给「取消」——危险操作的默认出口是反悔。
  React.useEffect(() => {
    if (!closing) {
      return;
    }
    const onKey = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        // 确认框优先消费 Esc：不要把同一个按键继续传给面板 / 游戏，避免连面板一起关掉。
        event.preventDefault();
        event.stopPropagation();
        setClosing(false);
      }
    };
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("keydown", onKey);
    };
  }, [closing]);

  React.useEffect(() => {
    if (closing) {
      cancelRef.current?.focus();
    }
  }, [closing]);

  return (
    <div style={cardStyle}>
      <div style={{ ...rowStyle, borderTop: 0, background: COLORS.head, gap: 10 }}>
        <span style={{ ...titleStyle, flex: "1 1 0", minWidth: 0 }} title={text(row.fundName)}>
          {text(row.fundName) || "未命名基金"}
        </span>
        <span style={{ ...dimStyle, flex: "0 0 auto" }}>{text(row.fundStrategyName) || "宽基"}</span>
        <span
          style={{
            ...textStyle,
            flex: "0 0 auto",
            color: closed ? COLORS.faint : open ? COLORS.up : COLORS.dim,
          }}
        >
          {closed ? "已清盘" : open ? "开放申购" : "暂停申购"}
        </span>
      </div>

      <div style={{ ...rowStyle, gap: 12, flexWrap: "wrap" }}>
        <Stat label="单位净值" value={nav(row.fundNav)} />
        <Stat label="基金规模" value={money(row.fundAum)} />
        <Stat label="总份额" value={shares(row.fundTotalShares)} />
        <Stat label="玩家份额" value={shares(row.fundPlayerShares)} />
        <Stat label="外部份额" value={shares(row.fundExternalShares)} />
        <Stat label="高水位" value={nav(row.fundHighWaterNav)} />
        <Stat label="最大回撤" value={drawdown > 0 ? "-" + (drawdown * 100).toFixed(2) + "%" : "—"} />
      </div>

      <div style={{ ...rowStyle, gap: 12, flexWrap: "wrap" }}>
        <Stat
          label="当日盈亏"
          value={signedMoney(dayPnl)}
          color={dayPnl > 0 ? COLORS.up : dayPnl < 0 ? COLORS.down : COLORS.text}
        />
        <Stat
          label="累计盈亏"
          value={signedMoney(row.fundTotalPnl)}
          color={num(row.fundTotalPnl) > 0 ? COLORS.up : num(row.fundTotalPnl) < 0 ? COLORS.down : COLORS.text}
        />
        <Stat label="管理费累计" value={money(row.fundMgmtFeePaid)} />
        <Stat label="业绩报酬累计" value={money(row.fundPerfFeePaid)} />
        <Stat label="年化管理费" value={feePercent(row.fundMgmtFeeAnnual)} />
        <Stat label="结算缺口" value={hasShortfall ? money(row.fundSettlementShortfall) : "—"} />
      </div>

      <div style={{ ...rowStyle, gap: 12, flexWrap: "wrap" }}>
        <Stat label="外部高水位金额" value={money(row.fundExternalHighWaterValue)} />
        <Stat label="市民交易费" value={money(row.fundCitizenFeePaid)} />
        <Stat
          label="外部份额市值"
          value={money(num(row.fundExternalShares) * num(row.fundNav))}
        />
      </div>

      {navSeries.length >= 2 ? (
        <div style={{ ...rowStyle, gap: 10, alignItems: "center" }}>
          <span style={{ ...dimStyle, flex: "0 0 auto" }}>{"近期净值"}</span>
          <NavSpark series={navSeries} />
          <span
            style={{
              ...textStyle,
              flex: "1 1 0",
              color: navSeries[navSeries.length - 1] >= navSeries[0] ? COLORS.up : COLORS.down,
            }}
          >
            {"区间 " + signedPercent(navSeries[navSeries.length - 1] / navSeries[0] - 1)}
          </span>
        </div>
      ) : null}

      {num(row.fundReportDays) > 0 ? (
        <div style={{ ...rowStyle, gap: 12, flexWrap: "wrap" }}>
          <Stat
            label="近 3 日净值"
            value={signedPercent(row.fundReportReturn)}
            color={num(row.fundReportReturn) > 0 ? COLORS.up : num(row.fundReportReturn) < 0 ? COLORS.down : COLORS.text}
          />
          <Stat
            label="近 3 日策略盈亏"
            value={signedMoney(row.fundReportPnl)}
            color={num(row.fundReportPnl) > 0 ? COLORS.up : num(row.fundReportPnl) < 0 ? COLORS.down : COLORS.text}
          />
          <Stat label="近 3 日成本" value={money(row.fundReportFee)} />
          <Stat
            label="近 3 日外部净流"
            value={signedMoney(row.fundReportFlow)}
            color={num(row.fundReportFlow) > 0 ? COLORS.up : num(row.fundReportFlow) < 0 ? COLORS.down : COLORS.text}
          />
          <Stat
            label="高水位进度"
            value={signedPercent(highWaterProgress)}
            color={highWaterProgress > 0 ? COLORS.up : highWaterProgress < 0 ? COLORS.down : COLORS.text}
          />
        </div>
      ) : null}

      {/* A005 ①净值解释卡：期初/期末、策略日盈亏、费用拆分（调仓费无累计键 → 如实标“未单独下发”，
          不臆造拆分值）、外部净流与市民结算缺口，附口径说明。数据全部为引擎下发字段。 */}
      <details style={{ ...rowStyle, display: "block" }}>
        <summary style={{ cursor: "pointer", color: COLORS.dim, fontSize: 14 }}>
          {"净值解释 · 期初 / 期末与费用口径"}
        </summary>
        <div style={{ paddingTop: 8, display: "block" }}>
          <div style={{ display: "flex", flexWrap: "wrap", gap: 12 }}>
            <Stat label="期初净值" value={navSeries.length >= 1 ? nav(navSeries[0]) : "—"} />
            <Stat label="期末净值" value={nav(row.fundNav)} />
            <Stat
              label="区间涨跌"
              value={navSeries.length >= 2 ? signedPercent(navSeries[navSeries.length - 1] / navSeries[0] - 1) : "—"}
              color={
                navSeries.length >= 2 && navSeries[navSeries.length - 1] >= navSeries[0]
                  ? COLORS.up
                  : navSeries.length >= 2
                    ? COLORS.down
                    : undefined
              }
            />
            <Stat
              label="当日策略盈亏"
              value={signedMoney(dayPnl)}
              color={dayPnl > 0 ? COLORS.up : dayPnl < 0 ? COLORS.down : COLORS.text}
            />
          </div>
          <div style={{ display: "flex", flexWrap: "wrap", gap: 12, paddingTop: 6 }}>
            <Stat label="管理费累计" value={money(row.fundMgmtFeePaid)} />
            <Stat label="业绩报酬累计" value={money(row.fundPerfFeePaid)} />
            <Stat label="调仓费累计" value="未单独下发" color={COLORS.faint} />
            <Stat
              label="费用合计（管理+业绩）"
              value={money(num(row.fundMgmtFeePaid) + num(row.fundPerfFeePaid))}
            />
          </div>
          <div style={{ display: "flex", flexWrap: "wrap", gap: 12, paddingTop: 6 }}>
            <Stat
              label="外部净流（近 3 日）"
              value={signedMoney(row.fundReportFlow)}
              color={
                num(row.fundReportFlow) > 0
                  ? COLORS.up
                  : num(row.fundReportFlow) < 0
                    ? COLORS.down
                    : COLORS.text
              }
            />
            <Stat
              label="市民结算缺口"
              value={hasShortfall ? money(row.fundSettlementShortfall) : "—"}
              color={hasShortfall ? COLORS.up : undefined}
            />
          </div>
          <div className={styles.fundHint} style={{ paddingTop: 6, display: "block" }}>
            {"口径：期初 / 期末净值与区间涨跌取自引擎下发的净值曲线（fundNavHistory）；管理费、业绩报酬有累计键，可严格拆分；调仓费无累计快照键（仅有近 3 日口径 fundReportFee），为避免臆造，费用合计只含管理费与业绩报酬；外部净流为近 3 日口径；市民结算缺口是市民侧未对冲的累计缺口，只读不补钱。"}
          </div>
        </div>
      </details>

      <details style={{ ...rowStyle, display: "block" }}>
        <summary style={{ cursor: "pointer", color: COLORS.dim, fontSize: 14 }}>
          {"策略权重 · 调仓成本 " + feePercent(row.fundRebalanceCostRate) + " / 次"}
        </summary>
        <div style={{ display: "flex", flexWrap: "wrap", gap: 6, paddingTop: 8 }}>
          {basket.map((slice) => (
            <span
              key={slice.symbol}
              style={{
                ...textStyle,
                flex: "0 0 auto",
                padding: "2px 8px",
                borderRadius: 4,
                background: COLORS.head,
                color: COLORS.dim,
              }}
            >
              {slice.symbol + " " + slice.weight.toFixed(1) + "%"}
            </span>
          ))}
          {basket.length === 0 ? (
            <span style={{ ...dimStyle, flex: "0 0 auto" }}>{"首次结算后生成策略权重。"}</span>
          ) : null}
        </div>
        <div style={{ ...dimStyle, paddingTop: 6, display: "block" }}>
          {"规模越大，调仓冲击成本越高：基础 0.1%，最高 0.3% / 次。"}
        </div>
      </details>

      {text(row.fundNotice) ? (
        <div style={{ ...rowStyle, color: COLORS.faint, fontSize: 14 }} title={text(row.fundNotice)}>
          {text(row.fundNotice)}
        </div>
      ) : null}

      {!closed ? (
        <div style={{ ...rowStyle, gap: 8, flexWrap: "wrap" }}>
          <input
            style={{ ...inputStyle, flex: "1 1 120px" }}
            value={flow}
            onChange={(event) => setFlow(event.target.value)}
            title="申购 / 赎回金额（元），单次不低于 1 万"
            aria-label="申购 / 赎回金额（元）"
          />
          <button
            style={buttonStyle(canSubscribe)}
            disabled={!canSubscribe}
            onClick={() => {
              if (!canSubscribe) {
                return;
              }
              const now = Date.now();
              if (now - submitGuardRef.current < 500) {
                return;
              }
              submitGuardRef.current = now;
              onSubscribe(fundId, amount);
            }}
            title={canSubscribe ? "从账户现金申购该基金" : "账户现金不足或金额低于 1 万"}
          >
            {"申购"}
          </button>
          <button
            style={buttonStyle(canRedeem)}
            disabled={!canRedeem}
            onClick={() => {
              if (!canRedeem) {
                return;
              }
              const now = Date.now();
              if (now - submitGuardRef.current < 500) {
                return;
              }
              submitGuardRef.current = now;
              onRedeem(fundId, amount);
            }}
            title={canRedeem ? "按当前净值赎回到账户现金" : "超过你的持仓市值 / 基金现金，或金额低于 1 万"}
          >
            {"赎回"}
          </button>
          <button style={buttonStyle(true)} onClick={() => onToggleOpen(fundId, !open)}>
            {open ? "暂停外部申购" : "开放外部申购"}
          </button>
          <button
            style={buttonStyle(true)}
            onClick={() => setClosing(true)}
            title="按份额比例兑付后清盘（先弹确认框）"
            aria-label="清盘（弹确认框）"
          >
            {"清盘"}
          </button>
        </div>
      ) : null}

      {/* A005 ③：申赎禁用原因内联展示，aria-live 播报状态变化。 */}
      {flowHints.length > 0 ? (
        <div className={styles.fundHint} style={{ ...rowStyle, display: "block" }} aria-live="polite">
          {flowHints.join("；")}
        </div>
      ) : null}

      {/* A005 ②：清盘确认框——份额 / 预计兑付 / 市民池拒清盘告警；Esc 可取消。 */}
      {closing ? (
        <PortalOrInline>
          <FundCloseConfirm
            row={row}
            poolEnabled={poolAvailable}
            cancelRef={cancelRef}
            onCancel={() => setClosing(false)}
            onConfirm={() => {
              setClosing(false);
              onClose(fundId);
            }}
          />
        </PortalOrInline>
      ) : null}
    </div>
  );
};

export const FundPanel = ({
  rows,
  level,
  unlocked,
  unlockLevel,
  limit,
  poolAvailable,
  availableCash,
  onCreate,
  onSubscribe,
  onRedeem,
  onToggleOpen,
  onClose,
  onReplayGuide,
}: {
  rows?: FundRowView[];
  level: number;
  unlocked: boolean;
  unlockLevel: number;
  limit: number;
  poolAvailable: boolean;
  availableCash: number;
  onCreate: (name: string, strategy: number, seed: number, mgmtPercent: number) => void;
  onSubscribe: (fundId: string, amount: number) => void;
  onRedeem: (fundId: string, amount: number) => void;
  onToggleOpen: (fundId: string, open: boolean) => void;
  onClose: (fundId: string) => void;
  onReplayGuide: () => void;
}) => {
  const [name, setName] = React.useState("");
  const [strategy, setStrategy] = React.useState(0);
  const [seed, setSeed] = React.useState("1000000");
  const [mgmt, setMgmt] = React.useState("1");

  const list = Array.isArray(rows) ? rows : [];
  const activeCount = list.filter((row) => num(row.fundClosed) === 0).length;
  const seedValue = Math.round(num(Number(seed)));
  const mgmtValue = num(Number(mgmt));
  const canCreate =
    unlocked &&
    activeCount < limit &&
    text(name).trim().length > 0 &&
    seedValue >= 1000000 &&
    seedValue <= 1000000000 &&
    seedValue <= availableCash;

  // A005 ③：成立基金不可点的原因与 canCreate 同源同序（上限 → 名称 → 种子金范围 → 现金），
  // 内联展示 + aria-live 播报，不引入 canCreate 之外的新规则。
  const createReasons: string[] = [];
  if (activeCount >= limit) {
    createReasons.push("已达基金数量上限（" + activeCount + " / " + Math.max(1, Math.round(num(limit))) + " 只）");
  }
  if (text(name).trim().length === 0) {
    createReasons.push("请输入基金名称");
  }
  if (seedValue < 1000000) {
    createReasons.push("种子资金低于 100 万");
  } else if (seedValue > 1000000000) {
    createReasons.push("种子资金超过 10 亿");
  }
  if (
    seedValue >= 1000000 &&
    seedValue <= 1000000000 &&
    seedValue > availableCash
  ) {
    createReasons.push("账户现金不足（可用 " + money(availableCash) + "）");
  }

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 10 }} className={styles.fundFocusAid}>
      <div style={cardStyle}>
        <div style={{ ...rowStyle, borderTop: 0, background: COLORS.head }}>
          <span style={{ ...titleStyle, flex: "1 1 0" }}>{"基金经理（轻量版）"}</span>
          <span style={{ ...dimStyle, flex: "0 0 auto" }}>
            {"Lv." + Math.max(0, Math.round(num(level))) + " / 解锁 Lv." + Math.max(1, Math.round(num(unlockLevel)))}
          </span>
          <span style={{ ...dimStyle, flex: "0 0 auto" }}>
            {activeCount + " / " + Math.max(1, Math.round(num(limit))) + " 只"}
          </span>
          <button style={{ ...buttonStyle(true), flex: "0 0 auto" }} onClick={onReplayGuide} title="重播基金引导">
            {"引导"}
          </button>
        </div>

        {!unlocked ? (
          <div style={{ ...rowStyle, color: COLORS.faint }}>
            {"交易所等级不足：达到 Lv." + Math.max(1, Math.round(num(unlockLevel))) + " 后可开设基金。"}
          </div>
        ) : null}

        {!poolAvailable ? (
          <div style={{ ...rowStyle, color: COLORS.faint }}>
            {"市民资金池未启用：外部申购 / 赎回与策略盈亏暂停；玩家自有资金的创建、申购、赎回仍可用。"}
          </div>
        ) : null}

        {unlocked ? (
          <div style={{ ...rowStyle, gap: 8, flexWrap: "wrap" }}>
            <input
              style={{ ...inputStyle, flex: "2 1 160px" }}
              value={name}
              onChange={(event) => setName(event.target.value.replace(/\|/g, ""))}
              placeholder="基金名称（1–16 字）"
              title="基金名称不能包含竖线"
              aria-label="基金名称（1 到 16 字，不能包含竖线）"
            />
            <span role="group" aria-label="基金策略" style={{ display: "flex", flexWrap: "wrap", gap: 6, flex: "1 1 auto", minWidth: 0 }}>
              {STRATEGIES.map((item) => (
                <button
                  key={item.id}
                  style={buttonStyle(strategy === item.id)}
                  onClick={() => setStrategy(item.id)}
                  title={"策略：" + item.label}
                  aria-pressed={strategy === item.id}
                >
                  {item.label}
                </button>
              ))}
            </span>
            <input
              style={{ ...inputStyle, flex: "1 1 110px" }}
              value={seed}
              onChange={(event) => setSeed(event.target.value)}
              title="种子资金：100 万 – 10 亿"
              aria-label="种子资金（100 万到 10 亿，元）"
            />
            <input
              style={{ ...inputStyle, flex: "0 0 74px" }}
              value={mgmt}
              onChange={(event) => setMgmt(event.target.value)}
              title="年化管理费（%）：0.5 – 2"
              aria-label="年化管理费百分比（0.5 到 2）"
            />
            <button
              style={buttonStyle(canCreate)}
              disabled={!canCreate}
              onClick={() => {
                if (canCreate) {
                  onCreate(text(name), strategy, seedValue, mgmtValue);
                }
              }}
              title={canCreate ? "从账户现金出资成立基金" : "需名称、100 万–10 亿种子资金且现金足够"}
            >
              {"成立基金"}
            </button>
          </div>
        ) : null}

        {/* A005 ③：成立基金禁用原因内联展示，aria-live 播报。 */}
        {unlocked && !canCreate && createReasons.length > 0 ? (
          <div className={styles.fundHint} style={{ ...rowStyle, display: "block" }} aria-live="polite">
            {createReasons.join("；")}
          </div>
        ) : null}
      </div>

      {list.length === 0 ? (
        <div
          style={{
            padding: "14px 12px",
            border: "1px dashed " + COLORS.border,
            borderRadius: 4,
            color: COLORS.faint,
            fontSize: 14,
          }}
        >
          {"还没有基金。成立一只基金后，它会按所选策略每日结算净值；外部资金来自市民资金池。"}
        </div>
      ) : (
        list.map((row, index) => (
          <FundCard
            key={text(row.fundId) || "fund-" + index}
            row={row}
            availableCash={availableCash}
            poolAvailable={poolAvailable}
            onSubscribe={onSubscribe}
            onRedeem={onRedeem}
            onToggleOpen={onToggleOpen}
            onClose={onClose}
          />
        ))
      )}
    </div>
  );
};
