/*
 * 「挂单」页签里的**涨跌停封单**一栏（`docs/SEALED-ORDER-DESIGN.md` §四）。
 *
 * 为什么需要它（玩家反馈的缺陷）：盘口上方那一行只显示封单的**聚合量**
 * （X 万股 / Y 亿元 / 市民 a% · 玩家 b%），界面根本拿不到"我自己那几笔"的 orderId，
 * 于是玩家在涨停挂了买单之后找不到任何撤单入口 —— 而 A 股真实规则是
 * **封单随时可撤**（撤单只损失排队优先权，资金 / 持仓当场解冻），
 * 只有集合竞价的 09:20–09:30 不可撤。
 *
 * 口径纪律：
 *   · `cancelable` 由 C# 按当前时钟判定（09:20–09:30 为 false），界面**不得自算**；
 *   · 排队位置 `queuePosition` 含市民占位（市民也真实排队），即"我排在第几"；
 *   · 撤单成功 / 失败都由 C# 回传 statusMessage，界面只负责把按钮触发出去。
 *
 * 样式与 AuctionPanel 同一做法：**内联样式**、纯 flex，不新增 / 不改 styles.css 规则
 * （玩家明确要求 styles.css 保持原版排版），也天然避开 cohtml 禁令。
 */
import * as React from "react";
import { PlayerSealedOrderRowView } from "exchange/types";

const num = (value: number | undefined) =>
  typeof value === "number" && isFinite(value) ? value : 0;

const COLORS = {
  panel: "#0f1112",
  border: "#2a2d2f",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  faint: "#a09b91",
  up: "#e5726f",
  down: "#3f9e6a",
};

/** 千分位（cohtml 禁用 toLocaleString，这里手写）。 */
const group = (value: string) => value.replace(/\B(?=(\d{3})+(?!\d))/g, ",");

/** 股数 ⇒ 「X 万股」（不足 1 万股时按股数原样显示，与封单条同一口径）。 */
const shares = (value: number) => {
  const n = Math.max(0, num(value));
  const wan = n / 10000;
  if (wan < 1) {
    return group(Math.round(n).toString()) + " 股";
  }

  return group(wan.toFixed(wan >= 100 ? 0 : 1)) + " 万股";
};

const price = (value: number) => {
  const n = Math.max(0, num(value));
  return n > 0 ? n.toFixed(2) : "—";
};

export interface SealedOrdersPanelProps {
  /** 玩家自己的封单（全部标的）。 */
  rows?: PlayerSealedOrderRowView[];
  /** 当前集合竞价阶段文案（C# 算好，界面只显示）。 */
  phaseLabel?: string;
  /** 撤一笔自己的封单（orderId）。 */
  onCancel?: (orderId: string) => void;
}

const SealedOrderRow = ({
  row,
  onCancel,
}: {
  row: PlayerSealedOrderRowView;
  onCancel?: (orderId: string) => void;
}) => {
  const sell = row.side === "sell";
  const tone = sell ? COLORS.down : COLORS.up;
  const canCancel = row.cancelable === true && typeof onCancel === "function";
  return (
    <div
      style={{
        display: "flex",
        alignItems: "center",
        flexWrap: "wrap",
        flex: "0 0 auto",
        gap: 10,
        width: "100%",
        padding: "6px 10px",
        boxSizing: "border-box",
        border: "1px solid " + COLORS.border,
        borderRadius: 4,
        background: COLORS.panel,
      }}
    >
      <strong style={{ color: COLORS.text, fontSize: 16 }}>{row.symbol}</strong>
      <span style={{ color: tone, fontSize: 14, fontWeight: 600 }}>
        {sell ? "跌停卖" : "涨停买"}
      </span>
      <span style={{ color: COLORS.dim, fontSize: 14 }}>{"剩余 " + shares(row.quantity)}</span>
      <span style={{ color: COLORS.dim, fontSize: 14 }}>{"挂单价 " + price(row.price)}</span>
      {/* 排队位置含市民占位：1 = 队首（时间优先），撤单只会损失这个优先级。 */}
      <span style={{ color: COLORS.dim, fontSize: 14 }}>
        {"排队第 " + Math.max(1, Math.round(num(row.queuePosition))) + " 位"}
      </span>
      <span style={{ color: COLORS.faint, fontSize: 14 }}>
        {num(row.placedDay) >= 0 ? "第 " + Math.round(num(row.placedDay)) + " 日挂入" : ""}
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
      {canCancel ? (
        <button
          type="button"
          onClick={() => onCancel(row.orderId)}
          title="撤单（资金 / 持仓立即解冻）"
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

/**
 * 「挂单」页签：玩家自己的涨跌停封单 + 撤单入口（接在集合竞价 / 隔夜挂单之后）。
 * 没有自己的封单时保留一栏空态说明，玩家才知道"封单也在这里撤"。
 */
const SealedOrdersPanelImpl = ({ rows, phaseLabel, onCancel }: SealedOrdersPanelProps) => {
  const list = React.useMemo(() => (Array.isArray(rows) ? rows : []), [rows]);

  return (
    <section
      style={{
        display: "flex",
        flexDirection: "column",
        flex: "0 0 auto",
        gap: 8,
        width: "100%",
        padding: 12,
        boxSizing: "border-box",
      }}
    >
      <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
        <span style={{ color: COLORS.title, fontSize: 18, fontWeight: 600 }}>
          {"涨跌停封单（我的）"}
        </span>
        <span style={{ color: COLORS.dim, fontSize: 16 }}>{list.length + " 笔"}</span>
      </div>
      <div style={{ color: COLORS.faint, fontSize: 14 }}>
        {"涨停排队买 / 跌停排队卖随时可撤（资金 / 持仓立即解冻）；只有集合竞价 09:20–09:30 不可撤。"}
        {phaseLabel && phaseLabel.length > 0 ? " 当前阶段：" + phaseLabel : ""}
      </div>
      {list.length === 0 ? (
        <div style={{ color: COLORS.faint, fontSize: 14 }}>
          {"当前没有我的封单（涨停买入 / 跌停卖出排不上队时会进封单队列）"}
        </div>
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
          {list.map((row, index) => (
            <SealedOrderRow
              key={(row.orderId || "") + "-" + index}
              row={row}
              onCancel={onCancel}
            />
          ))}
        </div>
      )}
    </section>
  );
};

export const SealedOrdersPanel = React.memo(SealedOrdersPanelImpl);
