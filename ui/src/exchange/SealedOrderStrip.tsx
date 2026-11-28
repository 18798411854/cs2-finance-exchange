/*
 * 涨跌停封单（`docs/SEALED-ORDER-DESIGN.md` §四）。
 *
 * 盘口**顶部一行**（就在买一/卖一上方）：
 *   涨停：封单 1,234.5 万股 / 5.2 亿元（市民 78% · 玩家 22%）
 *   跌停：封单   876.2 万股 / 3.1 亿元（市民 91% · 玩家  9%）
 *
 * 口径纪律：
 *   · 「在不在板上」「限制开不开」全部由 C# 快照的 price / dailyLimitUp / dailyLimitDown /
 *     priceLimitPercent 判定，界面不另造开关（与领域层 ActivePriceLimit 同源）；
 *   · 封单不生效（自由市场 / 幅度 0）⇒ 显示「—」，**不显示 0**（0 会被误读成"有封单但为 0"）；
 *   · 玩家占比 = 100 − 市民占比（快照只给市民占比，少两个键）。
 *
 * 样式与 AuctionPanel 同一做法：**内联样式**、纯 flex，不新增 / 不改 styles.css 规则
 * （玩家明确要求 styles.css 恢复原版），且天然避开 cohtml 禁令。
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

/** 股数 ⇒ 「X 万股」（不足 1 万股时按股数原样显示，避免 0.0 万股）。 */
const wanShares = (shares: number) => {
  const n = Math.max(0, num(shares));
  const wan = n / 10000;
  if (wan < 1) {
    return group(Math.round(n).toString()) + " 股";
  }

  return group(wan.toFixed(wan >= 100 ? 0 : 1)) + " 万股";
};

/** 元 ⇒ 「X 亿元」（不足 1 亿元时退化成万元，避免 0.00 亿元）。 */
const money = (yuan: number) => {
  const n = Math.max(0, num(yuan));
  const yi = n / 1e8;
  if (yi >= 1) {
    return group(yi.toFixed(2)) + " 亿元";
  }

  return group((n / 1e4).toFixed(2)) + " 万元";
};

const pct = (value: number | undefined) => {
  const n = Math.max(0, Math.min(100, num(value)));
  return Math.round(n).toString() + "%";
};

export interface SealedOrderStripProps {
  /** 现价（判定在不在板上）。 */
  price?: number;
  /** 今日涨停价。 */
  limitUp?: number;
  /** 今日跌停价。 */
  limitDown?: number;
  /** 本标的实际生效的涨跌幅幅度（%，0 = 不限制 = 自由市场）。 */
  priceLimitPercent?: number;
  /** 涨停方向封单股数（市民 + 玩家合计）。 */
  sealedBuyVolume?: number;
  /** 跌停方向封单股数（市民 + 玩家合计）。 */
  sealedSellVolume?: number;
  /** 涨停封单里市民占的百分比（0..100）。 */
  sealedBuyCitizenPercent?: number;
  /** 跌停封单里市民占的百分比（0..100）。 */
  sealedSellCitizenPercent?: number;
  /**
   * **玩家自己的**封单（父组件已按当前选中标的过滤好；本组件再按方向过滤）。
   *
   * 没有它就没有 orderId ⇒ 撤单按钮无从下手（玩家反馈的"下了封单撤不掉"）。
   */
  playerSealedOrders?: PlayerSealedOrderRowView[];
  /** 撤一笔自己的封单（orderId）。 */
  onCancelSealed?: (orderId: string) => void;
}

const SealedOrderStripImpl = ({
  price,
  limitUp,
  limitDown,
  priceLimitPercent,
  sealedBuyVolume,
  sealedSellVolume,
  sealedBuyCitizenPercent,
  sealedSellCitizenPercent,
  playerSealedOrders,
  onCancelSealed,
}: SealedOrderStripProps) => {
  // 旧版 C# 快照没有封单字段 ⇒ 整行不渲染（优雅降级，不做假数据）。
  if (typeof sealedBuyVolume !== "number" && typeof sealedSellVolume !== "number") {
    return null;
  }

  const limitsActive = num(priceLimitPercent) > 0.0001;
  const up = num(limitUp);
  const down = num(limitDown);
  const current = num(price);
  const atLimitUp = limitsActive && up > 0.0001 && up < 1e12 && current >= up - 0.0001;
  const atLimitDown = limitsActive && down > 0.0001 && current <= down + 0.0001;

  /**
   * 我自己的封单 + 撤单入口（A 股：封单随时可撤，只有集合竞价 09:20–09:30 不可撤）。
   *
   * 没有这一块时玩家挂了封单就再也点不到它 —— 这正是"下了封单撤不掉"的根因。
   * 价格离开板之后封单仍留在队列里（次日按时间优先撮合），因此「不在板上」的分支
   * 也必须给出撤单入口，否则那几笔会变成界面上的幽灵单。
   */
  const myOrders = (playerSealedOrders || []).filter(
    (row) => row && num(row.quantity) > 0,
  );

  const renderMyOrders = (rows: PlayerSealedOrderRowView[], withSide: boolean) => (
    <span
      style={{
        display: "flex",
        alignItems: "center",
        flexWrap: "wrap",
        gap: 6,
        marginLeft: 2,
      }}
    >
      <span style={{ color: COLORS.title, fontSize: 14, fontWeight: 600 }}>
        {"我的封单 " + rows.length + " 笔"}
      </span>
      {rows.map((row) => {
        const sideText = row.side === "sell" ? "跌停卖 " : "涨停买 ";
        const prefix = withSide ? sideText : "";
        if (row.cancelable && onCancelSealed) {
          return (
            <button
              key={row.orderId}
              type="button"
              onClick={() => onCancelSealed(row.orderId)}
              title="撤单（资金 / 持仓立即解冻）"
              style={{
                padding: "2px 10px",
                fontSize: 14,
                fontWeight: 600,
                color: COLORS.text,
                background: "#1a1d1f",
                border: "1px solid " + COLORS.border,
                borderRadius: 4,
                cursor: "pointer",
              }}
            >
              {"撤 "
                + prefix
                + wanShares(row.quantity)
                + " · 第 " + row.queuePosition + " 位"}
            </button>
          );
        }

        return (
          <span key={row.orderId} style={{ color: COLORS.faint, fontSize: 14 }}>
            {prefix
              + wanShares(row.quantity)
              + " · 第 " + row.queuePosition + " 位 · 当前不可撤（集合竞价 09:20–09:30）"}
          </span>
        );
      })}
    </span>
  );

  if (!atLimitUp && !atLimitDown) {
    return (
      <div
        style={{
          display: "flex",
          alignItems: "center",
          flexWrap: "wrap",
          flex: "0 0 auto",
          gap: "2px 10px",
          width: "100%",
          minHeight: 28,
          lineHeight: "22px",
          padding: "3px 12px",
          marginBottom: 6,
          boxSizing: "border-box",
          border: "1px solid " + COLORS.border,
          borderRadius: 4,
          background: COLORS.panel,
        }}
      >
        <span style={{ color: COLORS.dim, fontSize: 14, fontWeight: 600 }}>{"封单"}</span>
        <strong style={{ color: COLORS.faint, fontSize: 16 }}>{"—"}</strong>
        <span style={{ color: COLORS.faint, fontSize: 14 }}>
          {limitsActive
            ? "现价不在涨跌停板上：没有排队成交不了的封单"
            : "涨跌幅限制已关闭：不存在涨跌停，封单恒为 —"}
        </span>
        {/* 价格离开板但封单还在队列里（跨日按时间优先撮合）⇒ 这里也要能撤。 */}
        {myOrders.length > 0 ? renderMyOrders(myOrders, true) : null}
      </div>
    );
  }

  const volume = atLimitUp ? num(sealedBuyVolume) : num(sealedSellVolume);
  const citizenPercent = atLimitUp
    ? num(sealedBuyCitizenPercent)
    : num(sealedSellCitizenPercent);
  const playerPercent = 100 - citizenPercent;
  const tone = atLimitUp ? COLORS.up : COLORS.down;
  // 金额：股数 × 板价（封单都挂在涨停价 / 跌停价上，见领域层 SealedOrder.Price）。
  const notional = volume * (atLimitUp ? up : down);
  // 我自己的封单（只取当前方向；排队位置由 C# 按时间优先算好，界面不自算）。
  const mySide = atLimitUp ? "buy" : "sell";
  const mySideOrders = myOrders.filter((row) => row.side === mySide);

  return (
    <div
      style={{
        display: "flex",
        alignItems: "center",
        flexWrap: "wrap",
        flex: "0 0 auto",
        gap: "2px 10px",
        width: "100%",
        minHeight: 30,
        lineHeight: "22px",
        padding: "4px 12px",
        marginBottom: 6,
        boxSizing: "border-box",
        border: "1px solid " + tone,
        borderRadius: 4,
        background: COLORS.panel,
      }}
    >
      <span style={{ color: tone, fontSize: 16, fontWeight: 600 }}>
        {atLimitUp ? "涨停" : "跌停"}
      </span>
      <span style={{ color: COLORS.text, fontSize: 16 }}>
        {"封单 "}
        <strong style={{ color: COLORS.text, fontSize: 16 }}>{wanShares(volume)}</strong>
        {" / "}
        <strong style={{ color: COLORS.text, fontSize: 16 }}>{money(notional)}</strong>
      </span>
      <span style={{ color: COLORS.dim, fontSize: 14 }}>
        {"（市民 "}
        <strong style={{ color: COLORS.title, fontSize: 16 }}>{pct(citizenPercent)}</strong>
        {" · 玩家 "}
        <strong style={{ color: COLORS.title, fontSize: 16 }}>{pct(playerPercent)}</strong>
        {"）"}
      </span>
      <span style={{ color: COLORS.faint, fontSize: 14 }}>
        {(atLimitUp
          ? "涨停买盘排队中：只有卖单能成交，价格离开涨停后按时间优先撮合"
          : "跌停卖盘排队中：只有买单能成交，价格离开跌停后按时间优先撮合")}
      </span>
      {/* 我自己的封单 + 撤单入口（A 股：封单随时可撤，只有集合竞价 09:20–09:30 不可撤）。
          没有这一块时玩家挂了封单就再也点不到它（就是"封单撤不掉"的根因）。 */}
      {mySideOrders.length > 0 ? renderMyOrders(mySideOrders, false) : null}
    </div>
  );
};

export const SealedOrderStrip = React.memo(SealedOrderStripImpl);
