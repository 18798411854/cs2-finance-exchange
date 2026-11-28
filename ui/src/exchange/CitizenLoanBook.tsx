/*
 * 借款市民明细（个人贷款目录，单行紧凑式列表）。
 * 自包含组件：内联样式、本地格式化，不依赖 ExchangeApp。
 * 无数据 ⇒ 整块不渲染；最多显示前 MAX_ROWS 条。
 *
 * 布局约定（玩家实测：原来每笔是「两行式卡片」，5 条就吃掉半屏，
 * 把下方「市民贷款详情」整个挤出屏幕）：
 *   1) 每笔压成一行（标签 + 值同一行，窄窗才回退换行）；
 *   2) 列表容器 max-height 固定 + overflow-y auto 内部滚动
 *      ⇒ 无论 5 条还是 50 条，这一块占的高度恒定。
 */
import * as React from "react";

export interface CitizenLoanRow {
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

export interface CitizenLoanBookProps {
  rows?: CitizenLoanRow[] | null;
  count?: number;
}

const MAX_ROWS = 5;

/** 列表可见高度：约 4 条单行记录（30px 行 + 6px 间距 = 138），多出来的在列表内部滚动。 */
const LIST_MAX_HEIGHT = 138;

/** 单条记录高度下限（保证多行数据不会把行撑开）。 */
const ROW_MIN_HEIGHT = 30;

/** 行内固定行高：不写字号默认行高，否则不同引擎量出来的行高不同，138 就不再是"整 4 行"。 */
const ROW_LINE_HEIGHT = 22;

const money = (value: number | undefined) => {
  const n = typeof value === "number" && isFinite(value) ? value : 0;
  const parts = Math.abs(n).toFixed(2).split(".");
  const whole = parts[0].replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  return (n < 0 ? "-" : "") + "$" + whole + "." + parts[1];
};

const num = (value: number | undefined) => (typeof value === "number" && isFinite(value) ? value : 0);

const CitizenLoanBookImpl = ({ rows, count }: CitizenLoanBookProps) => {
  // 列表切片走 useMemo，且**放在条件 return 之前**（hook 顺序必须稳定）
  const shown = React.useMemo(
    () => (Array.isArray(rows) ? rows.slice(0, MAX_ROWS) : []),
    [rows],
  );
  const total = React.useMemo(
    () => (typeof count === "number" && count > 0 ? count : Array.isArray(rows) ? rows.length : 0),
    [count, rows],
  );
  if (!Array.isArray(rows) || rows.length === 0) {
    return null;
  }

  return (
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
        <span style={{ color: "#e9e6dd", fontSize: 18, fontWeight: 600 }}>{"借款市民明细"}</span>
        <span style={{ color: "#a09b91", fontSize: 16 }}>{total + " 笔"}</span>
      </div>

      {/* 固定高度 + 内部纵向滚动：条目再多也只占 LIST_MAX_HEIGHT，不挤压下方区块。
          不用 -webkit-scrollbar / scrollbar-width（cohtml 直接丢弃）。 */}
      <div
        style={{
          display: "flex",
          flexDirection: "column",
          flex: "0 0 auto",
          gap: 6,
          width: "100%",
          maxHeight: LIST_MAX_HEIGHT,
          overflowY: "auto",
          boxSizing: "border-box",
        }}
      >
        {shown.map((row, index) => (
          <div
            key={row.borrowerName + "-" + row.day + "-" + index}
            style={{
              display: "flex",
              flexDirection: "row",
              flexWrap: "wrap",
              alignItems: "center",
              flex: "0 0 auto",
              gap: "2px 14px",
              width: "100%",
              minHeight: ROW_MIN_HEIGHT,
              lineHeight: ROW_LINE_HEIGHT + "px",
              padding: "3px 10px",
              boxSizing: "border-box",
              border: "1px solid #2a2d2f",
              borderRadius: 4,
              background: "#0f1112",
            }}
          >
            <span style={{ color: "#e9e6dd", fontSize: 16, fontWeight: 600 }}>{row.borrowerName || "-"}</span>
            <span style={{ color: "#e9e6dd", fontSize: 16, fontWeight: 600 }}>{money(row.amount)}</span>
            <span style={{ color: "#a09b91", fontSize: 14 }}>{"期限 " + num(row.termDays) + " 天"}</span>
            <span style={{ color: "#a09b91", fontSize: 14 }}>
              {"已还 " + num(row.paidInstallments) + "/" + num(row.installmentTotal) + " 期"}
            </span>
            <span style={{ color: "#a09b91", fontSize: 14 }}>{"利率 " + num(row.ratePercent).toFixed(1) + "%"}</span>
            <span style={{ color: "#a09b91", fontSize: 14 }}>{"未偿本金 " + money(row.outstandingPrincipal)}</span>
            <span style={{ color: "#a09b91", fontSize: 14 }}>{"应收利息 " + money(row.interestReceivable)}</span>
            <span style={{ color: "#a09b91", fontSize: 14 }}>{"第 " + num(row.day) + " 天借出"}</span>
            <span
              style={{
                color: num(row.overdueDays) > 0 ? "#e5726f" : "#3f9e6a",
                fontSize: 14,
                fontWeight: 600,
              }}
            >
              {"逾期 " + num(row.overdueDays) + " 天"}
            </span>
          </div>
        ))}
      </div>

      <div style={{ color: "#928d83", fontSize: 14 }}>
        {total > MAX_ROWS
          ? "共 " + total + " 笔（最多显示 " + MAX_ROWS + " 条，列表内可滚动）"
          : "共 " + total + " 笔"}
      </div>
    </section>
  );
};

/** props 未变就不重渲染（银行窗口每次快照刷新都会重渲染父级）。 */
export const CitizenLoanBook = React.memo(CitizenLoanBookImpl);
