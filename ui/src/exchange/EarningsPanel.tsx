/*
 * 「财报」页签 —— 季度业绩预告 + 已披露财报（含估值重定标结果）。
 *
 * 为什么需要它：在财报上线之前，这个模组里所有标的的价格只由**资金流**决定，
 * 玩家找不到"这家公司到底赚不赚钱"的锚 —— 只能看图猜。财报给每只标的补上了
 * 一条与行情无关的基本面线索：预告区间 → 实际 EPS → 超预期幅度 → 估值锚重定标。
 * 这也让「低估值 + 高增长」这类选股逻辑第一次有了落点。
 *
 * 口径纪律（与 C# `EarningsRules.cs` 的分工）：
 *   · 超预期百分比、P/E、估值锚系数、定性标签（大幅预增 / 略超预期 / 符合预期 /
 *     不及预期 / 业绩暴雷）**全部由 C# 算好下发**，界面一律不得自算 ——
 *     前端再算一遍就会出现"界面说超预期 12%、引擎按 9% 重定标"的第二真相源；
 *   · 标签文案直接用 `earningsLabel` 原文，不在前端按阈值重拼（阈值改了前端不会跟着改）；
 *   · 缺数据（老存档 / 快照还没接）⇒ 走空态文案，**不显示 0 值的假 EPS**；
 *   · 样式走**内联**、纯 flex，不改 styles.css（cohtml 不支持伪类 / toLocaleString）。
 */
import * as React from "react";
import { EarningsGuidanceRowView, EarningsRowView } from "exchange/types";

const num = (value: number | undefined) =>
  typeof value === "number" && isFinite(value) ? value : 0;

/** 千分位（cohtml 禁用 toLocaleString，手写）。 */
const group = (value: string) => value.replace(/\B(?=(\d{3})+(?!\d))/g, ",");

/** 每股收益：两位小数（财报口径就是元/股，不做万/亿缩写，缩写会丢掉量级差）。 */
const eps = (value: number) => {
  const n = num(value);
  if (n === 0) {
    return "0.00";
  }

  return (n > 0 ? "" : "-") + group(Math.abs(n).toFixed(2));
};

/** 带符号百分比：C# 下发的是小数（0.123 = 12.3%）。 */
const signedPercent = (value: number, digits: number) => {
  const n = num(value) * 100;
  const text = Math.abs(n).toFixed(digits) + "%";
  if (n > 0) {
    return "+" + text;
  }

  if (n < 0) {
    return "-" + text;
  }

  return text;
};

const COLORS = {
  border: "#2a2d2f",
  head: "#15181a",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  faint: "#a09b91",
  /** 项目配色约定：涨 = 红、跌 = 绿（中国市场习惯），见 styles.css 的 .up / .down。 */
  up: "#e5726f",
  down: "#3f9e6a",
};

/** 超预期 → 颜色：正 = 红、负 = 绿、零 = 常规文字色。 */
const surpriseColor = (surprise: number) => {
  const n = num(surprise);
  if (n > 0) {
    return COLORS.up;
  }

  if (n < 0) {
    return COLORS.down;
  }

  return COLORS.text;
};

const cell: React.CSSProperties = {
  fontSize: 14,
  color: COLORS.text,
  overflow: "hidden",
  textOverflow: "ellipsis",
  whiteSpace: "nowrap",
  minWidth: 0,
};

const headCell: React.CSSProperties = {
  ...cell,
  color: COLORS.faint,
  fontWeight: 600,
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
  padding: "8px 10px",
  borderTop: "1px solid " + COLORS.border,
  boxSizing: "border-box",
};

const emptyStyle: React.CSSProperties = {
  padding: "14px 12px",
  border: "1px dashed " + COLORS.border,
  borderRadius: 4,
  color: COLORS.faint,
  fontSize: 14,
  lineHeight: 1.5,
  boxSizing: "border-box",
};

/** 在途预告：披露前 5 天才出现，所以这张表大部分时间只有 0~2 行，属于正常。 */
const GuidanceTable = ({ rows }: { rows: EarningsGuidanceRowView[] }) => (
  <div style={cardStyle}>
    <div
      style={{
        ...rowStyle,
        borderTop: 0,
        background: COLORS.head,
      }}
    >
      <span style={{ ...headCell, flex: "0 0 70px" }}>{"标的"}</span>
      <span style={{ ...headCell, flex: "0 0 118px" }}>{"预告区间"}</span>
      <span style={{ ...headCell, flex: "0 0 74px", textAlign: "right" }}>{"中值"}</span>
      <span style={{ ...headCell, flex: "0 0 74px", textAlign: "right" }}>{"披露日"}</span>
      <span style={{ ...headCell, flex: "1 1 auto", textAlign: "right" }}>{"剩余"}</span>
    </div>
    {rows.map((row, index) => {
      const daysLeft = Math.max(0, Math.round(num(row.guidanceDaysLeft)));
      return (
        <div key={(row.guidanceAssetId || "") + "-" + index} style={rowStyle}>
          <span style={{ ...cell, flex: "0 0 70px", fontWeight: 600 }}>
            {row.guidanceSymbol || "—"}
          </span>
          <span style={{ ...cell, flex: "0 0 118px", color: COLORS.dim }}>
            {eps(row.guidanceLow) + " ~ " + eps(row.guidanceHigh)}
          </span>
          <span style={{ ...cell, flex: "0 0 74px", textAlign: "right" }}>
            {eps(row.guidanceMid)}
          </span>
          <span style={{ ...cell, flex: "0 0 74px", textAlign: "right", color: COLORS.dim }}>
            {"D" + group(String(Math.round(num(row.guidanceReportDay))))}
          </span>
          <span
            style={{
              ...cell,
              flex: "1 1 auto",
              textAlign: "right",
              color: daysLeft <= 1 ? COLORS.title : COLORS.dim,
              fontWeight: daysLeft <= 1 ? 800 : 600,
            }}
            title="距离披露还剩几个游戏日；当天收盘后重定标估值锚"
          >
            {daysLeft === 0 ? "今日披露" : daysLeft + " 天"}
          </span>
        </div>
      );
    })}
  </div>
);

/** 已披露财报：一行一期，**新 → 旧**（玩家最先想看的是刚出的这份）。 */
const RecordsTable = ({ rows }: { rows: EarningsRowView[] }) => (
  <div style={cardStyle}>
    <div style={{ ...rowStyle, borderTop: 0, background: COLORS.head }}>
      <span style={{ ...headCell, flex: "0 0 64px" }}>{"披露日"}</span>
      <span style={{ ...headCell, flex: "0 0 66px" }}>{"标的"}</span>
      <span style={{ ...headCell, flex: "0 0 112px" }}>{"预告区间"}</span>
      <span style={{ ...headCell, flex: "0 0 78px", textAlign: "right" }}>{"实际 EPS"}</span>
      <span style={{ ...headCell, flex: "0 0 78px", textAlign: "right" }}>{"超预期"}</span>
      <span style={{ ...headCell, flex: "0 0 84px", textAlign: "right" }}>{"定性"}</span>
      <span style={{ ...headCell, flex: "0 0 62px", textAlign: "right" }}>{"P/E"}</span>
      <span style={{ ...headCell, flex: "1 1 auto", textAlign: "right" }}>{"估值锚"}</span>
    </div>
    {rows.map((row, index) => {
      const surprise = num(row.earningsSurprisePercent);
      const factor = num(row.earningsFairValueFactor);
      const pe = num(row.earningsPe);
      return (
        <div key={(row.earningsAssetId || "") + "-" + num(row.earningsDay) + "-" + index} style={rowStyle}>
          <span style={{ ...cell, flex: "0 0 64px", color: COLORS.dim }}>
            {"D" + group(String(Math.round(num(row.earningsDay))))}
          </span>
          <span style={{ ...cell, flex: "0 0 66px", fontWeight: 600 }}>
            {row.earningsSymbol || "—"}
          </span>
          <span style={{ ...cell, flex: "0 0 112px", color: COLORS.faint }}>
            {eps(row.earningsGuideLow) + " ~ " + eps(row.earningsGuideHigh)}
          </span>
          <span style={{ ...cell, flex: "0 0 78px", textAlign: "right", fontWeight: 600 }}>
            {eps(row.earningsActualEps)}
          </span>
          <span
            style={{ ...cell, flex: "0 0 78px", textAlign: "right", color: surpriseColor(surprise) }}
            title="实际 EPS 相对预告中值的偏离；C# 算好下发，界面不复算"
          >
            {signedPercent(surprise, 1)}
          </span>
          <span
            style={{
              ...cell,
              flex: "0 0 84px",
              textAlign: "right",
              color: surpriseColor(surprise),
              fontWeight: 600,
            }}
          >
            {row.earningsLabel || "—"}
          </span>
          <span
            style={{ ...cell, flex: "0 0 62px", textAlign: "right", color: COLORS.dim }}
            title={pe > 0 ? "价格 ÷ 年化每股收益（季度 EPS × 4）" : "EPS ≤ 0，P/E 无意义"}
          >
            {pe > 0 ? pe.toFixed(1) : "—"}
          </span>
          <span
            style={{
              ...cell,
              flex: "1 1 auto",
              textAlign: "right",
              color: factor >= 1.0001 ? COLORS.up : factor <= 0.9999 ? COLORS.down : COLORS.dim,
            }}
            title="超预期幅度换算出的估值锚倍数：1 + 0.45 × 超预期，上下各封顶 25%"
          >
            {"×" + factor.toFixed(2)}
          </span>
        </div>
      );
    })}
  </div>
);

export interface EarningsPanelProps {
  /** 已披露财报（`ext.earnings`，旧 → 新）。 */
  records?: EarningsRowView[];
  /** 在途业绩预告（`ext.earningsGuidance`）。 */
  guidance?: EarningsGuidanceRowView[];
  /** 当前游戏日（用于说明"下一期什么时候"，可选）。 */
  currentDay?: number;
}

/**
 * 「财报」页签：先看在途预告（能埋伏什么），再看已披露记录（错过的和刚出的）。
 *
 * 空态必须**说清楚为什么是空的**：财报规则层已就绪，但老存档 / 快照还没接时
 * 玩家看到"没有数据"不该以为是 bug，而应知道"本季度还没到披露日"。
 */
const EarningsPanelImpl = ({ records, guidance, currentDay }: EarningsPanelProps) => {
  const list = React.useMemo(() => (Array.isArray(records) ? records : []), [records]);
  const upcoming = React.useMemo(() => (Array.isArray(guidance) ? guidance : []), [guidance]);

  // 数据是「旧 → 新」，界面要「新 → 旧」：反转一次，不改原数组。
  const ordered = React.useMemo(() => {
    const copy = list.slice();
    copy.reverse();
    return copy;
  }, [list]);

  const latest = ordered.length > 0 ? ordered[0] : undefined;
  const day = num(currentDay);
  const today = React.useMemo(
    () =>
      typeof currentDay === "number" && isFinite(currentDay) ? "D" + group(String(Math.round(day))) : "",
    [currentDay, day],
  );

  return (
    <section
      style={{
        display: "flex",
        flexDirection: "column",
        flex: "0 0 auto",
        gap: 10,
        width: "100%",
        padding: 12,
        boxSizing: "border-box",
      }}
    >
      <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
        <span style={{ color: COLORS.title, fontSize: 18, fontWeight: 600 }}>{"季度财报"}</span>
        <span style={{ color: COLORS.dim, fontSize: 16 }}>
          {list.length > 0 ? "已披露 " + list.length + " 期" : ""}
        </span>
        <span style={{ color: COLORS.dim, fontSize: 16 }}>
          {upcoming.length > 0 ? "在途预告 " + upcoming.length + " 只" : ""}
        </span>
        {today.length > 0 ? (
          <span style={{ color: COLORS.faint, fontSize: 14 }}>{"当前 " + today}</span>
        ) : null}
        {latest && (latest.earningsSymbol || "").length > 0 ? (
          <span style={{ color: COLORS.faint, fontSize: 14 }}>
            {"最新一期 " + latest.earningsSymbol + " " + (latest.earningsLabel || "")}
          </span>
        ) : null}
      </div>

      {/* 口径说明：一屏说清"多久一次、谁先谁后、超预期有什么用"，
          避免玩家把财报当成纯数字看，而不知道它会改动估值锚。 */}
      <div style={{ color: COLORS.faint, fontSize: 14, lineHeight: 1.5 }}>
        {"每只标的每 30 个游戏日披露一次，按标的错峰落在季度内不同位置，所以披露是滚动发生的；"}
        {"披露前 5 天出现业绩预告（每股 X~Y 元），披露后给出实际 EPS 与超预期幅度。"}
        {"超预期不只影响情绪 —— 它按 1 + 0.45 × 超预期重定标估值锚（上下各封顶 25%），"}
        {"也就是「业绩暴雷」会真的把这家公司的合理估值打下来。"}
      </div>

      <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
        <span style={{ color: COLORS.title, fontSize: 16, fontWeight: 600 }}>{"在途业绩预告"}</span>
        <span style={{ color: COLORS.faint, fontSize: 14 }}>{"披露前 5 天出现，可提前埋伏"}</span>
      </div>

      {upcoming.length === 0 ? (
        <div style={emptyStyle}>
          {"本季度暂无在途预告 —— 每期披露前 5 个游戏日才会给出预告区间，披露后自动转为下方记录。"}
        </div>
      ) : (
        <GuidanceTable rows={upcoming} />
      )}

      <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
        <span style={{ color: COLORS.title, fontSize: 16, fontWeight: 600 }}>{"最近财报"}</span>
        <span style={{ color: COLORS.faint, fontSize: 14 }}>{"新 → 旧，最多保留 12 期"}</span>
      </div>

      {ordered.length === 0 ? (
        <div style={emptyStyle}>
          {"本季度尚未披露 —— 财报按标的错峰发生，等第一只标的到达披露日（预告 → 披露 → 重定标估值锚）后，"}
          {"这里会按「披露日 / 标的 / 预告区间 / 实际 EPS / 超预期 / P/E / 估值锚」逐行列出。"}
        </div>
      ) : (
        <RecordsTable rows={ordered} />
      )}

      <div style={{ color: COLORS.faint, fontSize: 14, lineHeight: 1.5 }}>
        {"读法：超预期 = 实际 EPS 相对预告中值的偏离，红色为超、绿色为不及；"}
        {"P/E 按季度 EPS × 4 年化，EPS ≤ 0 时显示「—」（亏损公司的市盈率没有意义）；"}
        {"估值锚 ×1.00 表示未被重定标，×1.25 / ×0.75 是规则允许的上下限。"}
      </div>
    </section>
  );
};

export const EarningsPanel = React.memo(EarningsPanelImpl);
