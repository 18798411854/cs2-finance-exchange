/*
 * 「期权」页签 —— 股票期权链（T 型报价）+ 买入入口。
 *
 * 为什么需要它：这个模组能赌**方向**（做多做空 / 期货），但没有一条玩法围绕**波动率**。
 * 期权把「时间价值」和「隐含波动」变成可交易的东西：标的横着走，买期权的人照样亏（时间价值衰减），
 * 波动放大时同样的标的能赚 —— 这是现有玩法里唯一缺失的定价语言。
 *
 * 口径纪律（与 C# `OptionRules.cs` 的分工）：
 *   · 理论价 / 买价 / 卖价 / 内在价值 / 实值虚值 / 可买张数 **全部由 C# 算好下发**，
 *     界面一律**不得自算**（前端复刻 Black-Scholes 会形成第二真相源，两边必然分叉）；
 *   · 下单只回传「标的 id + 行权价档位 + 方向 + 张数」，价格与拒绝理由都由 C# 决定，
 *     界面显示 C# 回传的 statusMessage 原文；
 *   · 缺数据（老存档 / 快照还没接期权）⇒ 走空态文案，不显示 0 值的假报价；
 *   · 样式走**内联**、纯 flex，不改 styles.css（cohtml 不支持伪类 / toLocaleString）。
 */
import * as React from "react";
import { OptionChainRowView, OptionPositionRowView } from "exchange/types";

const num = (value: number | undefined) =>
  typeof value === "number" && isFinite(value) ? value : 0;

/** 千分位（cohtml 禁用 toLocaleString，手写）。 */
const group = (value: string) => value.replace(/\B(?=(\d{3})+(?!\d))/g, ",");

const price = (value: number) => {
  const n = num(value);
  return n > 0 ? group(n.toFixed(2)) : "—";
};

/** 年化波动率：C# 下发的是小数（0.324 = 32.4%）。 */
const percent = (value: number) => {
  const n = num(value);
  if (!(n > 0)) {
    return "—";
  }

  return (n * 100).toFixed(1) + "%";
};

const COLORS = {
  panel: "#0f1112",
  border: "#2a2d2f",
  head: "#15181a",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  faint: "#a09b91",
  call: "#e5726f",
  put: "#3f9e6a",
  button: "#1a1d1f",
};

/** 一行 = 一个行权价，左右两侧分别放看涨 / 看跌。 */
interface ChainRow {
  strike: number;
  strikeIndex: number;
  call?: OptionChainRowView;
  put?: OptionChainRowView;
}

/** 一个标的的整条链。 */
interface ChainGroup {
  underlyingId: string;
  symbol: string;
  spot: number;
  annualVolatility: number;
  remainingDays: number;
  rows: ChainRow[];
  held: number;
}

/**
 * 把 C# 下发的扁平数组聚成「标的 → 行权价 → call/put」。
 *
 * 顺序全部**由数据决定**：标的按首次出现顺序，行权价按升序（玩家看盘习惯：低价在上）。
 * 缺一侧（只有 call 或只有 put）时另一侧留空，不伪造报价。
 */
const groupChains = (rows: OptionChainRowView[]): ChainGroup[] => {
  const groups: ChainGroup[] = [];
  const index: Record<string, number> = {};
  for (let i = 0; i < rows.length; i++) {
    const row = rows[i];
    const symbol = row.optionUnderlyingSymbol || "";
    if (symbol.length === 0) {
      continue;
    }

    let at = index[symbol];
    if (at === undefined) {
      at = groups.length;
      index[symbol] = at;
      groups.push({
        underlyingId: row.optionUnderlyingId || "",
        symbol,
        spot: num(row.optionUnderlyingPrice),
        annualVolatility: num(row.optionAnnualVolatility),
        remainingDays: num(row.optionRemainingDays),
        rows: [],
        held: 0,
      });
    }

    const group = groups[at];
    // 现价 / 波动率 / 剩余天数取同组任一行的值（C# 对同一标的的所有合约写同一份）。
    if (!(group.spot > 0)) {
      group.spot = num(row.optionUnderlyingPrice);
    }
    if (!(group.annualVolatility > 0)) {
      group.annualVolatility = num(row.optionAnnualVolatility);
    }
    if (!(group.remainingDays > 0)) {
      group.remainingDays = num(row.optionRemainingDays);
    }
    if (group.underlyingId.length === 0 && (row.optionUnderlyingId || "").length > 0) {
      group.underlyingId = row.optionUnderlyingId || "";
    }
    group.held += Math.max(0, Math.round(num(row.optionContractsHeld)));

    const strike = num(row.optionStrike);
    let chainRow = group.rows.filter((r) => Math.abs(r.strike - strike) < 0.005)[0];
    if (!chainRow) {
      chainRow = { strike, strikeIndex: Math.max(0, Math.round(num(row.optionStrikeIndex))) };
      group.rows.push(chainRow);
    }
    if (row.optionIsCall === true) {
      chainRow.call = row;
    } else {
      chainRow.put = row;
    }
  }

  for (let i = 0; i < groups.length; i++) {
    groups[i].rows.sort((a, b) => a.strike - b.strike);
  }

  return groups;
};

const cellStyle: React.CSSProperties = {
  fontSize: 14,
  color: COLORS.text,
  overflow: "hidden",
  textOverflow: "ellipsis",
  whiteSpace: "nowrap",
};

/** 买入按钮（买价就是按钮：点一下按当前张数买这一张合约）。 */
const BuyButton = ({
  row,
  lots,
  onBuy,
}: {
  row?: OptionChainRowView;
  lots: number;
  onBuy?: (assetId: string, strikeIndex: number, isCall: boolean, contracts: number) => void;
}) => {
  const maxContracts = Math.max(0, Math.round(num(row?.optionMaxContracts)));
  const enabled =
    !!row &&
    typeof onBuy === "function" &&
    typeof row.optionStrikeIndex === "number" &&
    (row.optionUnderlyingId || "").length > 0 &&
    lots > 0 &&
    lots <= maxContracts;
  if (!row) {
    return null;
  }

  return (
    <button
      type="button"
      disabled={!enabled}
      onClick={() => {
        if (enabled && onBuy) {
          onBuy(row.optionUnderlyingId || "", Math.round(num(row.optionStrikeIndex)), (row.optionIsCall === true ? 1 : 0) as unknown as boolean, 1);
        }
      }}
      title={enabled ? "按上方张数买入（价格由 C# 计算，结果见状态栏）" : lots > maxContracts ? "当前张数超过本合约上限 " + maxContracts + " 张" : "暂不可下单（快照未接入、缺少标的 id 或可买张数为 0）"}
      style={{
        padding: "1px 8px",
        fontSize: 14,
        fontWeight: 600,
        borderRadius: 3,
        border: "1px solid " + COLORS.border,
        background: enabled ? COLORS.button : "transparent",
        color: enabled ? COLORS.text : COLORS.faint,
        cursor: enabled ? "pointer" : "default",
      }}
    >
      {"买"}
    </button>
  );
};

/** 一侧（call 或 put）的列：理论价 / 买·卖 / 内在价值 + 买按钮。 */
const SideCells = ({
  row,
  side,
  lots,
  onBuy,
}: {
  row?: OptionChainRowView;
  side: "call" | "put";
  lots: number;
  onBuy?: (assetId: string, strikeIndex: number, isCall: boolean, contracts: number) => void;
}) => {
  const tone = side === "call" ? COLORS.call : COLORS.put;
  if (!row) {
    return (
      <>
        <span style={{ ...cellStyle, color: COLORS.faint, textAlign: "right" }}>{"—"}</span>
        <span style={{ ...cellStyle, color: COLORS.faint, textAlign: "right" }}>{"—"}</span>
        <span style={{ ...cellStyle, color: COLORS.faint, textAlign: "right" }}>{"—"}</span>
        <span style={{ flex: "0 0 34px" }} />
      </>
    );
  }

  const inTheMoney = row.optionInTheMoney === true;
  const held = Math.round(num(row.optionContractsHeld));

  return (
    <>
      <span
        style={{
          ...cellStyle,
          textAlign: "right",
          fontWeight: inTheMoney ? 700 : 400,
          color: inTheMoney ? tone : COLORS.text,
        }}
        title={"理论价（Black-Scholes，r=0）" + (inTheMoney ? " · 实值" : " · 虚值")}
      >
        {price(row.optionMidPrice)}
        {held > 0 ? " (" + held + ")" : ""}
      </span>
      <span style={{ ...cellStyle, textAlign: "right", color: COLORS.dim }}>
        {price(row.optionAskPrice) + " / " + price(row.optionBidPrice)}
      </span>
      <span style={{ ...cellStyle, textAlign: "right", color: COLORS.faint }}>
        {price(row.optionIntrinsic)}
      </span>
      <BuyButton row={row} lots={lots} onBuy={onBuy} />
    </>
  );
};

const ChainTable = ({
  group,
  lots,
  onBuy,
}: {
  group: ChainGroup;
  lots: number;
  onBuy?: (assetId: string, strikeIndex: number, isCall: boolean, contracts: number) => void;
}) => (
  <div
    style={{
      display: "flex",
      flexDirection: "column",
      flex: "0 0 auto",
      width: "100%",
      border: "1px solid " + COLORS.border,
      borderRadius: 4,
      boxSizing: "border-box",
      overflow: "hidden",
    }}
  >
    {/* 组头：标的 / 现价 / 年化波动 / 剩余天数 / 我的持仓张数 */}
    <div
      style={{
        display: "flex",
        alignItems: "center",
        flexWrap: "wrap",
        gap: 12,
        padding: "8px 12px",
        background: COLORS.head,
        borderBottom: "1px solid " + COLORS.border,
        boxSizing: "border-box",
      }}
    >
      <strong style={{ fontSize: 18, color: COLORS.text }}>{group.symbol}</strong>
      <span style={{ fontSize: 16, color: COLORS.dim }}>
        {"现价 " + (group.spot > 0 ? price(group.spot) : "—")}
      </span>
      <span style={{ fontSize: 16, color: COLORS.dim }}>
        {"年化波动 " + percent(group.annualVolatility)}
      </span>
      <span style={{ fontSize: 16, color: COLORS.dim }}>
        {"剩余 " + Math.max(0, Math.round(group.remainingDays)) + " 天"}
      </span>
      {group.held > 0 ? (
        <span style={{ fontSize: 16, color: COLORS.title, fontWeight: 600 }}>
          {"持有 " + group.held + " 张"}
        </span>
      ) : null}
    </div>

    {/* 列头：看涨四列 | 行权价 | 看跌四列 */}
    <div
      style={{
        display: "flex",
        alignItems: "center",
        gap: 8,
        padding: "4px 12px",
        boxSizing: "border-box",
        borderBottom: "1px solid " + COLORS.border,
      }}
    >
      <span style={{ ...cellStyle, flex: "1 1 0", minWidth: 0, color: COLORS.call, fontWeight: 600 }}>
        {"看涨 理论 / 买·卖 / 内在"}
      </span>
      <span
        style={{
          ...cellStyle,
          flex: "0 0 92px",
          textAlign: "center",
          color: COLORS.title,
          fontWeight: 600,
        }}
      >
        {"行权价"}
      </span>
      <span
        style={{
          ...cellStyle,
          flex: "1 1 0",
          minWidth: 0,
          color: COLORS.put,
          fontWeight: 600,
          textAlign: "right",
        }}
      >
        {"看跌 内在 / 买·卖 / 理论"}
      </span>
    </div>

    {group.rows.map((row, index) => (
      <div
        key={row.strike + "-" + index}
        style={{
          display: "flex",
          alignItems: "center",
          gap: 8,
          padding: "3px 12px",
          boxSizing: "border-box",
          borderBottom: index === group.rows.length - 1 ? "0" : "1px solid #15181a",
        }}
      >
        <div style={{ display: "flex", flex: "1 1 0", minWidth: 0, gap: 8 }}>
          <SideCells row={row.call} side="call" lots={lots} onBuy={onBuy} />
        </div>
        <span
          style={{
            ...cellStyle,
            flex: "0 0 92px",
            textAlign: "center",
            color: COLORS.text,
            fontWeight: 600,
          }}
        >
          {row.strike > 0 ? price(row.strike) : "—"}
        </span>
        <div style={{ display: "flex", flex: "1 1 0", minWidth: 0, gap: 8 }}>
          <SideCells row={row.put} side="put" lots={lots} onBuy={onBuy} />
        </div>
      </div>
    ))}
  </div>
);

/**
 * 「我的期权」——在手持仓表。
 *
 * 为什么单独一段而不是塞进链里：链是"能买什么"（会随行情每次重算 5×2×标的数 行），
 * 持仓是"我已经买了什么"（行数少、要显示盈亏）。混在一起玩家找不到自己的仓位。
 *
 * 盈亏配色遵守 A 股习惯：盈利红、亏损绿（与主面板一致）。
 */
const OptionPositionsTable = ({
  positions,
  premiumIn,
  payoutOut,
  shortfall,
  onClose,
}: {
  positions: OptionPositionRowView[];
  premiumIn: number;
  payoutOut: number;
  shortfall: number;
  onClose?: (assetId: string, strikeIndex: number, isCall: boolean, contracts: number) => void;
}) => {
  // 可平仓汇总：只在 C# 下发了 buy-back 价（optionCloseValue）时才有数字，
  // 前端**绝不用 mid × 0.98 自己凑一个价**（那会变成第二真相源）。
  const closeable = positions.filter(
    (row) => row.optionCanClose !== false && typeof row.optionCloseValue === "number",
  );
  const closeTotal = closeable.reduce((sum, row) => sum + num(row.optionCloseValue), 0);
  const closePremium = closeable.reduce((sum, row) => sum + num(row.optionPremiumPaid), 0);
  const closePnl = closeTotal - closePremium;
  const closeCount = closeable.reduce((sum, row) => sum + Math.max(0, Math.round(num(row.optionContracts))), 0);
  return (
  <div style={{ display: "flex", flexDirection: "column", flex: "0 0 auto", gap: 6, width: "100%" }}>
    <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
      <span style={{ color: COLORS.title, fontSize: 18, fontWeight: 600 }}>{"我的期权"}</span>
      <span style={{ color: COLORS.dim, fontSize: 16 }}>{positions.length + " 张合约"}</span>
      {closeable.length > 0 ? (
        // 平仓能拿回多少钱 —— 玩家最想知道的那个数（不是盯市价值，是扣了买回价差后真能到手的）。
        <span
          style={{ color: closePnl >= 0 ? COLORS.call : COLORS.put, fontSize: 14 }}
          title="按做市方买回价（bid）平掉手上全部张数能收回的现金，括号内是相对已付权利金的即时盈亏"
        >
          {"全平可收回 " +
            group(closeTotal.toFixed(0)) +
            "（即时 " +
            (closePnl >= 0 ? "+" : "−") +
            group(Math.abs(closePnl).toFixed(0)) +
            "）"}
        </span>
      ) : null}
      {closeable.length > 0 && closeCount > 0 ? (
        <span style={{ color: COLORS.faint, fontSize: 14 }}>{"可平 " + closeCount + " 张"}</span>
      ) : null}
      {payoutOut > 0 ? (
        <span style={{ color: COLORS.faint, fontSize: 14 }}>
          {"累计权利金 " + group(premiumIn.toFixed(0)) + " · 累计赔付 " + group(payoutOut.toFixed(0))}
        </span>
      ) : null}
      {shortfall > 0 ? (
        // 做市方池子不足：只应在市民池极小的存档里出现，如实显示，不藏。
        <span style={{ color: COLORS.call, fontSize: 14 }}>
          {"做市方赔付缺口 " + group(shortfall.toFixed(0))}
        </span>
      ) : null}
    </div>

    {positions.length === 0 ? (
      <div style={{ color: COLORS.faint, fontSize: 14 }}>
        {"当前没有期权持仓（在上方期权链点「买」买入，到期自动现金交割）"}
      </div>
    ) : (
      <div
        style={{
          display: "flex",
          flexDirection: "column",
          flex: "0 0 auto",
          width: "100%",
          border: "1px solid " + COLORS.border,
          borderRadius: 4,
          boxSizing: "border-box",
          overflow: "hidden",
        }}
      >
        <div
          style={{
            display: "flex",
            alignItems: "center",
            gap: 8,
            padding: "4px 12px",
            background: COLORS.head,
            borderBottom: "1px solid " + COLORS.border,
            boxSizing: "border-box",
          }}
        >
          <span style={{ ...cellStyle, flex: "0 0 84px", color: COLORS.dim, fontWeight: 600 }}>{"标的"}</span>
          <span style={{ ...cellStyle, flex: "0 0 96px", color: COLORS.dim, fontWeight: 600 }}>{"方向 / 行权价"}</span>
          <span style={{ ...cellStyle, flex: "0 0 62px", color: COLORS.dim, fontWeight: 600, textAlign: "right" }}>{"张数"}</span>
          <span style={{ ...cellStyle, flex: "0 0 92px", color: COLORS.dim, fontWeight: 600, textAlign: "right" }}>{"剩余天数"}</span>
          <span style={{ ...cellStyle, flex: "1 1 0", minWidth: 0, color: COLORS.dim, fontWeight: 600, textAlign: "right" }}>{"权利金"}</span>
          <span style={{ ...cellStyle, flex: "1 1 0", minWidth: 0, color: COLORS.dim, fontWeight: 600, textAlign: "right" }}>{"盯市价值"}</span>
          <span style={{ ...cellStyle, flex: "1 1 0", minWidth: 0, color: COLORS.dim, fontWeight: 600, textAlign: "right" }}>{"浮动盈亏"}</span>
          <span style={{ ...cellStyle, flex: "1 1 0", minWidth: 0, color: COLORS.dim, fontWeight: 600, textAlign: "right" }}>{"现在到期"}</span>
          <span style={{ ...cellStyle, flex: "0 0 76px", color: COLORS.dim, fontWeight: 600, textAlign: "right" }}>{"平仓"}</span>
        </div>
        {positions.map((row, index) => {
          const pnl = num(row.optionPnl);
          const tone = pnl > 0 ? COLORS.call : pnl < 0 ? COLORS.put : COLORS.text;
          return (
            <div
              key={(row.optionSymbol || "") + "-" + index}
              style={{
                display: "flex",
                alignItems: "center",
                gap: 8,
                padding: "3px 12px",
                boxSizing: "border-box",
                borderBottom: index === positions.length - 1 ? "0" : "1px solid #15181a",
              }}
            >
              <strong style={{ ...cellStyle, flex: "0 0 84px" }}>{row.optionSymbol || "—"}</strong>
              <span
                style={{
                  ...cellStyle,
                  flex: "0 0 96px",
                  color: row.optionIsCall === true ? COLORS.call : COLORS.put,
                }}
              >
                {(row.optionIsCall === true ? "认购 " : "认沽 ") + price(row.optionStrike)}
              </span>
              <span style={{ ...cellStyle, flex: "0 0 62px", textAlign: "right" }}>
                {Math.max(0, Math.round(num(row.optionContracts)))}
              </span>
              <span
                style={{
                  ...cellStyle,
                  flex: "0 0 92px",
                  textAlign: "right",
                  color: num(row.optionRemainingDays) <= 3 ? COLORS.title : COLORS.dim,
                }}
                title={"到期日：第 " + Math.round(num(row.optionExpiryDay)) + " 天"}
              >
                {Math.max(0, Math.round(num(row.optionRemainingDays))) + " 天"}
              </span>
              <span style={{ ...cellStyle, flex: "1 1 0", minWidth: 0, textAlign: "right", color: COLORS.dim }}>
                {price(row.optionPremiumPaid)}
              </span>
              <span style={{ ...cellStyle, flex: "1 1 0", minWidth: 0, textAlign: "right" }}>
                {price(row.optionMarkValue)}
              </span>
              <span
                style={{
                  ...cellStyle,
                  flex: "1 1 0",
                  minWidth: 0,
                  textAlign: "right",
                  color: tone,
                  fontWeight: 600,
                }}
              >
                {(pnl > 0 ? "+" : "") + price(Math.abs(pnl))}
              </span>
              <span
                style={{ ...cellStyle, flex: "1 1 0", minWidth: 0, textAlign: "right", color: COLORS.faint }}
                title="现在到期能拿到的现金（内在价值 × 张数 × 100）"
              >
                {price(row.optionIntrinsic)}
              </span>
              {(() => {
                const lots = Math.max(0, Math.round(num(row.optionContracts)));
                // 「有没有买回价」是"平仓链路通没通"的唯一判据：C# 没下发 optionBidPrice 就不给可点的
                // 假按钮（点了必然静默无反应，玩家会当成 bug）。
                const canClose =
                  !!onClose &&
                  row.optionCanClose !== false &&
                  typeof row.optionBidPrice === "number" &&
                  lots > 0 &&
                  (row.optionAssetId || "").length > 0;
                const take = row.optionCloseValue;
                const bid = row.optionBidPrice;
                const hint = canClose
                  ? typeof take === "number"
                    ? "按买回价 " +
                      price(num(bid)) +
                      " 平掉 " +
                      lots +
                      " 张，可收回 " +
                      price(take) +
                      "（即时" +
                      (num(take) - num(row.optionPremiumPaid) >= 0 ? "盈 " : "亏 ") +
                      price(Math.abs(num(take) - num(row.optionPremiumPaid))) +
                      "）"
                    : "按做市方买回价平仓（价格由 C# 计算，结果见状态栏）"
                  : row.optionCanClose === false
                    ? "到期日当天不能平仓，只能等当日现金交割"
                    : "暂不可平仓（快照未接入或缺标的 id）";
                return (
                  <span style={{ ...cellStyle, flex: "0 0 76px", textAlign: "right" }}>
                    <button
                      type="button"
                      disabled={!canClose}
                      onClick={() => {
                        if (canClose && onClose) {
                          onClose(row.optionAssetId || "", num(row.optionStrike), (row.optionIsCall === true ? 1 : 0) as unknown as boolean, lots);
                        }
                      }}
                      title={hint}
                      style={{
                        padding: "1px 6px",
                        fontSize: 14,
                        fontWeight: 600,
                        borderRadius: 3,
                        border: "1px solid " + COLORS.border,
                        background: canClose ? COLORS.button : "transparent",
                        color: canClose ? COLORS.text : COLORS.faint,
                        cursor: canClose ? "pointer" : "default",
                      }}
                    >
                      {"平"}
                    </button>
                  </span>
                );
              })()}
            </div>
          );
        })}
      </div>
    )}
  </div>
  );
};

export interface OptionChainPanelProps {
  /** 期权链（`ext.optionChain`）；老存档 / 未接入时为空 → 显示空态。 */
  chains?: OptionChainRowView[];
  /** 当前可用现金（只用于说明文案，可买张数以 C# 下发的 `optionMaxContracts` 为准）。 */
  availableCash?: number;
  /** 买入一张合约（标的 id / 行权价档位 / 是否认购 / 张数）。不传则按钮为不可点。 */
  onBuy?: (assetId: string, strikeIndex: number, isCall: boolean, contracts: number) => void;
  /**
   * 平仓（标的 id / **行权价数值** / 是否认购 / 张数）。
   * 与 `onBuy` 的区别：买入按档位下标下单（链是固定 5 档网格），平仓按持仓里锁定的行权价，
   * 因为持仓可能来自旧网格，用下标反查会平错行。不传则「平」按钮为不可点。
   */
  onClose?: (assetId: string, strike: number, isCall: boolean, contracts: number) => void;
  /** 在手持仓（`ext.options`）。 */
  positions?: OptionPositionRowView[];
  /** 累计权利金支出（`ext.optionTotalPremiumIn`）。 */
  premiumIn?: number;
  /** 累计到期赔付（`ext.optionTotalPayoutOut`）。 */
  payoutOut?: number;
  /** 做市方赔付缺口（`ext.optionShortfall`，正常为 0）。 */
  shortfall?: number;
}

/**
 * 「期权」页签：期权链 + 玩法说明。
 *
 * 空态必须**说清楚为什么是空的**：规则层（`OptionRules.cs`）已就绪、快照接入在排期，
 * 玩家看到"没有数据"时不该以为是 bug。
 */
const OptionChainPanelImpl = ({
  chains,
  availableCash,
  onBuy,
  onClose,
  positions,
  premiumIn,
  payoutOut,
  shortfall,
}: OptionChainPanelProps) => {
  const list = React.useMemo(() => (Array.isArray(chains) ? chains : []), [chains]);
  const groups = React.useMemo(() => groupChains(list), [list]);
  const held = React.useMemo(() => (Array.isArray(positions) ? positions : []), [positions]);
  const cash = num(availableCash);

  // 每次买多少张：默认 1，玩家可在链头调整（上限由 C# 的 optionMaxContracts 兜住）。
  const [lots, setLots] = React.useState(1);
  const changeLots = (delta: number) => {
    setLots((current) => Math.max(1, Math.min(99, current + delta)));
  };
  // 把玩家选的张数注入 onBuy：链里的按钮只负责"买哪个合约"，张数由这一层决定。
  const handleBuy = React.useCallback(
    (assetId: string, strikeIndex: number, isCall: boolean, _ignored: number) => {
      if (onBuy) {
        onBuy(assetId, strikeIndex, isCall, lots);
      }
    },
    [onBuy, lots],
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
      {/* 先看自己的仓位，再看能买什么：玩家的第一诉求是"我这单赚了没"。 */}
      <OptionPositionsTable
        positions={held}
        premiumIn={num(premiumIn)}
        payoutOut={num(payoutOut)}
        shortfall={num(shortfall)}
        onClose={onClose}
      />

      <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
        <span style={{ color: COLORS.title, fontSize: 18, fontWeight: 600 }}>{"期权链"}</span>
        <span style={{ display: "flex", alignItems: "center", gap: 6, color: COLORS.dim, fontSize: 16 }}>
          <span>{"张数"}</span>
          <button
            type="button"
            onClick={() => changeLots(-1)}
            style={{ width: 26, height: 24, lineHeight: "20px", cursor: "pointer" }}
          >
            {"-"}
          </button>
          <span style={{ minWidth: 22, textAlign: "center", color: COLORS.title, fontWeight: 600 }}>{lots}</span>
          <button
            type="button"
            onClick={() => changeLots(1)}
            style={{ width: 26, height: 24, lineHeight: "20px", cursor: "pointer" }}
          >
            {"+"}
          </button>
        </span>
        <span style={{ color: COLORS.dim, fontSize: 16 }}>
          {groups.length > 0 ? groups.length + " 个标的 · " + list.length + " 张合约" : ""}
        </span>
        {cash > 0 ? (
          <span style={{ color: COLORS.faint, fontSize: 14 }}>{"可用现金 " + group(cash.toFixed(0))}</span>
        ) : null}
      </div>

      {/* 玩法说明：一屏说清"这是欧式、现金交割、1 张 100 股、20 天、2% 价差"，
          避免玩家把它当成美股美式期权去提前行权。 */}
      <div style={{ color: COLORS.faint, fontSize: 14, lineHeight: 1.5 }}>
        {"欧式期权 · 到期现金交割（不交割股票）· 1 张 = 100 股标的 · 期限 20 个游戏日 · 买卖价差 2%。"}
        {"理论价按 Black-Scholes（无风险利率 0）计算，剩余天数越少时间价值越薄；"}
        {"标的横盘不动时买方会亏时间价值，波动放大才赚 —— 这是本模组里唯一做「波动率」的玩法。"}
      </div>

      {groups.length === 0 ? (
        <div
          style={{
            padding: "14px 12px",
            border: "1px dashed " + COLORS.border,
            borderRadius: 4,
            color: COLORS.faint,
            fontSize: 14,
            lineHeight: 1.5,
            boxSizing: "border-box",
          }}
        >
          {"暂无期权链数据（本版期权规则层已就绪，行情快照尚未接入）。"}
          {"接入后这里会按标的列出 5 档行权价的看涨 / 看跌报价。"}
        </div>
      ) : (
        <div style={{ display: "flex", flexDirection: "column", flex: "0 0 auto", gap: 10, width: "100%" }}>
          {groups.map((group, index) => (
            <ChainTable key={group.symbol + "-" + index} group={group} lots={lots} onBuy={handleBuy} />
          ))}
        </div>
      )}

      <div style={{ color: COLORS.faint, fontSize: 14, lineHeight: 1.5 }}>
        {"读法：中间是行权价，左边看涨、右边看跌；加粗 = 实值（现在行权有钱拿），括号里的数字是你持有的张数。"}
        {"「买 / 卖」是做市商的报价：买入按前者付，卖出按后者收，中间那 2% 就是做市的成本。"}
        {"点右侧「买」= 按上方张数买入该合约，成交价与拒单理由以状态栏回报为准。"}
      </div>
    </section>
  );
};

export const OptionChainPanel = React.memo(OptionChainPanelImpl);
