/*
 * 集合竞价 + 隔夜挂单（`docs/AUCTION-OVERNIGHT-DESIGN.md` §五）。
 *
 * 两个自包含组件，都用内联样式（与 CitizenLoanBook / LoanApprovalSection 同一套做法，
 * 不新增 styles.css 规则 —— cohtml 对内联样式的支持最稳）：
 *
 *   ① <AuctionStrip>        —— 盘口**上方**的竞价条：
 *                              「集合竞价（可撤单）剩余 X 分钟」+ 虚拟撮合价 / 虚拟成交量 / 未匹配量；
 *   ② <AuctionOrdersPanel>  —— 「挂单」页签：
 *                              集合竞价挂单 与 **隔夜挂单单独一栏**（设计 §五 ④），每笔显示可否撤。
 *
 * 口径纪律：阶段 / 剩余分钟 / 可否撤**全部来自 C# 快照**，界面不自己按时间推算
 * （否则界面时钟与领域层时钟一有偏差，就会出现"界面说还能撤、点了却被拒"）。
 */
import * as React from "react";
import { AuctionOrderRowView } from "exchange/types";

/** 阶段常量（与 C# AuctionPhase 一一对应）。 */
export const AUCTION_PHASE = {
  none: 0,
  overnight: 1,
  cancelable: 2,
  frozen: 3,
  silent: 4,
  continuous: 5,
};

const num = (value: number | undefined) =>
  typeof value === "number" && isFinite(value) ? value : 0;

const price = (value: number | undefined) => num(value).toFixed(2);

/** 成交量 / 未匹配量：整数股，千分位（这些数字是"股数"，不是金额）。 */
const volume = (value: number | undefined) => {
  const n = Math.round(num(value));
  return n.toString().replace(/\B(?=(\d{3})+(?!\d))/g, ",");
};

const pct = (value: number | undefined) => {
  const n = num(value);
  return (n > 0 ? "+" : "") + n.toFixed(1) + "%";
};

const COLORS = {
  panel: "#0f1112",
  border: "#2a2d2f",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  faint: "#a09b91",
  up: "#e5726f",
  down: "#3f9e6a",
  warn: "#c9964e",
};

export interface AuctionStripProps {
  phase?: number;
  phaseLabel?: string;
  remainingMinutes?: number;
  virtualPrice?: number;
  virtualVolume?: number;
  unmatchedVolume?: number;
  imbalance?: number;
  overnightCount?: number;
  /** 选中标的的昨收：虚拟价的预期涨跌以它为分母（0 ⇒ 不显示涨跌）。 */
  previousClose?: number;
  /** 选中标的的代码，仅用于文案。 */
  symbol?: string;
  /**
   * 时钟是否已连接（契约 §八 v1.3）。
   *
   * **undefined = 旧版 C# 快照没有这个 key** ⇒ 沿用旧行为（靠 phase===0 判断），
   * 保证老存档/老 DLL 下不会因为新增字段而变成空白条。
   */
  clockReady?: boolean;
  /** 时钟是否为**推算值**（界面必须标注，不允许静默）。 */
  clockInferred?: boolean;
  /** 时钟不可用的**原因**（clockReady === false 时直接显示，替代"暂不生效"）。 */
  clockUnavailableReason?: string;
  /** 下一次开盘（已开盘为空串）；竞价暂停时告诉玩家什么时候恢复。 */
  nextOpen?: string;
}

/**
 * 盘口上方的竞价条。
 *
 * * 旧版 C# 快照没有 auctionPhase ⇒ `phase === undefined` ⇒ 整块**不渲染**（优雅降级）；
 * * phase === null(0) ⇒ 显示「集合竞价未启用」一行灰字（不显示价位，避免瞎猜）。
 */
const AuctionStripImpl = ({
  phase,
  phaseLabel,
  remainingMinutes,
  virtualPrice,
  virtualVolume,
  unmatchedVolume,
  imbalance,
  overnightCount,
  previousClose,
  symbol,
  clockReady,
  clockInferred,
  clockUnavailableReason,
  nextOpen,
}: AuctionStripProps) => {
  if (typeof phase !== "number") {
    return null;
  }

  /*
   * 契约 §八 v1.3：**"时钟没连上"与"当前非交易时段"必须分开**。
   *
   * 事故（玩家反馈「交易无法连接游戏时钟」）：旧逻辑把 `phase === 0` 一律当成
   * "未连接时钟"，而 C# 的 PhaseFor 其实**只有**在「时钟缺失」时才返回 0 ——
   * 这块就谎报"未连接游戏时钟"，玩家以为整套时钟坏了。
   * 现在：只要快照给了 clockReady，就用它判断；phase===0 但时钟正常 ⇒ 说"非交易时段"。
   *
   * v0.5.5：**「周末休市」这一支已彻底删除** —— 周末的每一天都走与工作日完全相同的
   * 日内时段（09:15–09:30 集合竞价 / 09:30–11:30 连续 …），因此这里不再读
   * `tradingSessionState`，也不再有"周末"这一种说法。
   */
  const clockKnown = typeof clockReady === "boolean" ? clockReady : undefined;
  const clockMissing = clockKnown === false;
  const inferred = clockInferred === true;

  // 竞价条的三态（**互斥**）：
  //  clockMissing  = 时钟确实不可用（显示原因，不再只说"暂不生效"）；
  //  sessionClosed = 时钟正常但此刻没有集合竞价（午休 / 已收盘 / 开盘前）；
  //  其余          = 正常显示虚拟撮合价等盘口数字。
  //  `inactive` 只剩"旧版快照（没有 clockReady 字段）"的兜底语义。
  const inactive = phase === AUCTION_PHASE.none && clockKnown !== true;
  const sessionClosed = phase === AUCTION_PHASE.none && clockKnown === true;
  const inAuction =
    phase === AUCTION_PHASE.cancelable ||
    phase === AUCTION_PHASE.frozen ||
    phase === AUCTION_PHASE.silent;
  const overnight = phase === AUCTION_PHASE.overnight;

  // 标题：phase===0 时不能再用 C# 的 phaseLabel（那句写死了"未连接游戏时钟"）。
  const title =
    phase === AUCTION_PHASE.none && clockKnown === true
      ? "非交易时段（集合竞价暂停）"
      : phaseLabel && phaseLabel.length > 0
        ? phaseLabel
        : "集合竞价";

  // 预期涨跌：虚拟价 vs 昨收（设计 §四之二 B 的「预期涨跌%」）。
  const gapPercent =
    num(previousClose) > 0.0001 && num(virtualPrice) > 0.0001
      ? (num(virtualPrice) / num(previousClose) - 1) * 100
      : 0;
  const gapColor = gapPercent > 0.01 ? COLORS.up : gapPercent < -0.01 ? COLORS.down : COLORS.dim;

  // 买盘占比 = (1 + 不平衡度) / 2，比裸的 −1..+1 更好读。
  const buyShare = ((1 + num(imbalance)) / 2) * 100;

  return (
    <div
      style={{
        display: "flex",
        flexDirection: "column",
        flex: "0 0 auto",
        gap: 6,
        width: "100%",
        padding: "6px 12px",
        marginBottom: 6,
        boxSizing: "border-box",
        border: "1px solid " + (inAuction ? COLORS.warn : COLORS.border),
        borderRadius: 4,
        background: COLORS.panel,
      }}
    >
      <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 12 }}>
        <span
          style={{
            color: inAuction ? COLORS.warn : COLORS.title,
            fontSize: 16,
            fontWeight: 600,
          }}
        >
          {title}
        </span>
        {inferred ? (
          // 推算值必须自报家门（契约 §八 v1.3）：否则玩家会把推算时刻当成游戏真实时刻。
          <span style={{ color: COLORS.faint, fontSize: 14 }}>
            {"时钟为推算值"}
          </span>
        ) : null}
        {typeof remainingMinutes === "number" && remainingMinutes > 0 ? (
          <span style={{ color: COLORS.dim, fontSize: 14 }}>
            {"剩余 " + remainingMinutes + " 分钟"}
          </span>
        ) : null}
        {overnight && num(overnightCount) > 0 ? (
          <span style={{ color: COLORS.dim, fontSize: 14 }}>
            {"隔夜挂单 " + Math.round(num(overnightCount)) + " 笔"}
          </span>
        ) : null}
        {symbol && symbol.length > 0 ? (
          <span style={{ color: COLORS.faint, fontSize: 14 }}>{symbol}</span>
        ) : null}
      </div>

      {clockMissing || inactive || sessionClosed ? (
        <div style={{ color: clockMissing ? COLORS.warn : COLORS.faint, fontSize: 14 }}>
          {clockMissing
            ? "时钟不可用："
              + (clockUnavailableReason && clockUnavailableReason.length > 0
                ? clockUnavailableReason
                : "尚未推入游戏时钟")
              + "（集合竞价与隔夜挂单已暂停）"
            : "当前非交易时段"
              + "：集合竞价与隔夜挂单暂停"
              + (nextOpen && nextOpen.length > 0 ? "（下一次开盘 " + nextOpen + "）" : "")}
        </div>
      ) : (
        <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: "2px 18px" }}>
          <span style={{ color: COLORS.dim, fontSize: 14 }}>
            {"虚拟撮合价 "}
            <strong style={{ color: COLORS.text, fontSize: 16 }}>{price(virtualPrice)}</strong>
          </span>
          <span style={{ color: gapColor, fontSize: 14, fontWeight: 600 }}>
            {previousClose && previousClose > 0.0001 ? pct(gapPercent) : ""}
          </span>
          <span style={{ color: COLORS.dim, fontSize: 14 }}>
            {"虚拟成交量 "}
            <strong style={{ color: COLORS.text, fontSize: 16 }}>{volume(virtualVolume)}</strong>
          </span>
          <span style={{ color: COLORS.dim, fontSize: 14 }}>
            {"未匹配量 "}
            <strong style={{ color: COLORS.text, fontSize: 16 }}>{volume(unmatchedVolume)}</strong>
          </span>
          <span style={{ color: COLORS.dim, fontSize: 14 }}>
            {"买盘占比 "}
            <strong
              style={{
                color: buyShare >= 50 ? COLORS.up : COLORS.down,
                fontSize: 16,
              }}
            >
              {buyShare.toFixed(1) + "%"}
            </strong>
          </span>
        </div>
      )}

      {inAuction ? (
        <div style={{ color: COLORS.faint, fontSize: 14 }}>
          {phase === AUCTION_PHASE.cancelable
            ? "集合竞价只接受挂单、不成交；09:20 之前可撤单，09:30 一次性撮合。"
            : phase === AUCTION_PHASE.frozen
              ? "已过 09:20：不可撤单，等待 09:30 开盘撮合。"
              : "静默期：不再接受新单、不可撤单，正在撮合。"}
        </div>
      ) : null}
      {overnight ? (
        <div style={{ color: COLORS.faint, fontSize: 14 }}>
          {"收盘后挂单会冻结资金/持仓，次日 09:20 前可撤，09:30 参与开盘撮合。"}
        </div>
      ) : null}
    </div>
  );
};

export const AuctionStrip = React.memo(AuctionStripImpl);

export interface AuctionOrdersPanelProps {
  rows?: AuctionOrderRowView[] | null;
  /** 当前是否处于可撤阶段（C# 快照为准）；false ⇒ 撤单按钮灰化。 */
  phaseLabel?: string;
  onCancel?: (orderId: string) => void;
}

const OrderRow = ({
  row,
  onCancel,
}: {
  row: AuctionOrderRowView;
  onCancel?: (orderId: string) => void;
}) => {
  const buy = row.side === "buy";
  const canCancel = row.cancelable === true && row.owner === "player";
  const remaining = Math.max(0, num(row.quantity) - num(row.filledQuantity));
  /*
   * 开仓 / 平仓：平仓单在方向标签后追加「·平」，**不新增 DOM 节点**。
   *
   * 为什么不做成独立的小徽标：这一行是 `flexWrap` 的几何布局，玩家明确要求
   * 不改任何 width / height / flex / padding；把标记并进已有的方向 <span> 文本
   * 既能把两类单区分开，又完全不动几何。
   */
  const closeIntent = row.intent === "close";
  return (
    <div
      style={{
        display: "flex",
        flexDirection: "row",
        flexWrap: "wrap",
        alignItems: "center",
        flex: "0 0 auto",
        gap: "2px 14px",
        width: "100%",
        minHeight: 30,
        lineHeight: "22px",
        padding: "3px 10px",
        boxSizing: "border-box",
        border: "1px solid " + COLORS.border,
        borderRadius: 4,
        background: COLORS.panel,
      }}
    >
      <span style={{ color: COLORS.text, fontSize: 16, fontWeight: 600 }}>
        {row.symbol || row.assetId}
      </span>
      <span style={{ color: buy ? COLORS.up : COLORS.down, fontSize: 16, fontWeight: 600 }}>
        {buy ? "买入" : "卖出"}
        {closeIntent ? "·平" : ""}
      </span>
      <span style={{ color: COLORS.text, fontSize: 16 }}>
        {num(row.price) > 0.0001 ? "@" + price(row.price) : "市价"}
      </span>
      <span style={{ color: COLORS.dim, fontSize: 14 }}>{"委托 " + volume(row.quantity)}</span>
      <span style={{ color: COLORS.dim, fontSize: 14 }}>{"已成交 " + volume(row.filledQuantity)}</span>
      <span style={{ color: COLORS.faint, fontSize: 14 }}>{"剩余 " + volume(remaining)}</span>
      <span style={{ color: COLORS.faint, fontSize: 14 }}>
        {row.owner === "player" ? "我的" : "市民"}
      </span>
      <span
        style={{
          color: canCancel ? COLORS.down : COLORS.faint,
          fontSize: 14,
          fontWeight: 600,
        }}
      >
        {canCancel ? "可撤单" : "不可撤"}
      </span>
      {canCancel && onCancel ? (
        <button
          type="button"
          onClick={() => onCancel(row.id)}
          style={{
            marginLeft: "auto",
            padding: "2px 12px",
            fontSize: 14,
            fontWeight: 600,
            color: COLORS.text,
            background: "#1a1d1f",
            border: "1px solid " + COLORS.border,
            borderRadius: 4,
            cursor: "pointer",
          }}
        >
          {"撤单"}
        </button>
      ) : null}
    </div>
  );
};

const Section = ({
  title,
  rows,
  emptyText,
  onCancel,
}: {
  title: string;
  rows: AuctionOrderRowView[];
  emptyText: string;
  onCancel?: (orderId: string) => void;
}) => (
  <section
    style={{
      display: "flex",
      flexDirection: "column",
      flex: "0 0 auto",
      gap: 8,
      width: "100%",
      boxSizing: "border-box",
    }}
  >
    <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
      <span style={{ color: COLORS.title, fontSize: 18, fontWeight: 600 }}>{title}</span>
      <span style={{ color: COLORS.dim, fontSize: 16 }}>{rows.length + " 笔"}</span>
    </div>
    {rows.length === 0 ? (
      <div style={{ color: COLORS.faint, fontSize: 14 }}>{emptyText}</div>
    ) : (
      <div
        style={{
          display: "flex",
          flexDirection: "column",
          flex: "0 0 auto",
          gap: 6,
          width: "100%",
          maxHeight: 226,
          overflowY: "auto",
          boxSizing: "border-box",
        }}
      >
        {rows.map((row, index) => (
          <OrderRow key={(row.id || "") + "-" + index} row={row} onCancel={onCancel} />
        ))}
      </div>
    )}
  </section>
);

/**
 * 「挂单」页签：集合竞价挂单 + **隔夜挂单单独一栏**（设计 §五 ③ / ④）。
 * 市民挂单只读（领域层不接受市民撤单），因此按钮只出现在玩家挂单上。
 */
const AuctionOrdersPanelImpl = ({ rows, phaseLabel, onCancel }: AuctionOrdersPanelProps) => {
  const list = React.useMemo(() => (Array.isArray(rows) ? rows : []), [rows]);
  const overnightRows = React.useMemo(
    () => list.filter((row) => row.isOvernight === true),
    [list],
  );
  const auctionRows = React.useMemo(
    () => list.filter((row) => row.isOvernight !== true),
    [list],
  );

  return (
    <div
      style={{
        display: "flex",
        flexDirection: "column",
        flex: "0 0 auto",
        gap: 14,
        width: "100%",
        padding: 12,
        boxSizing: "border-box",
      }}
    >
      {phaseLabel && phaseLabel.length > 0 ? (
        <div style={{ color: COLORS.faint, fontSize: 14 }}>{"当前阶段：" + phaseLabel}</div>
      ) : null}
      <Section
        title="集合竞价挂单"
        rows={auctionRows}
        emptyText="当前没有集合竞价挂单（09:15–09:25 或收盘 15:00 之后可挂单）"
        onCancel={onCancel}
      />
      <Section
        title="隔夜挂单"
        rows={overnightRows}
        emptyText="当前没有隔夜挂单（15:00 收盘起可挂，次日 09:30 开盘撮合，09:20 前可撤）"
        onCancel={onCancel}
      />
    </div>
  );
};

export const AuctionOrdersPanel = React.memo(AuctionOrdersPanelImpl);
