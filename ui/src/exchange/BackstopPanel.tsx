/*
 * 「托底」页签 —— 城市托底基金（真实持仓版）。
 *
 * 与「资管」页签的基金经理（只持现金的模拟仓）完全分开：
 *   · 这里买入的是真实股份：占用总股本可买池、参与派息与并购换股；
 *   · 额度默认 1 万亿，是循环额度 —— 卖出回款 / 股息 / 已实现盈亏都会回到可用资金；
 *   · 保存计划只改参数，不立即下单；自动买入 / 止盈卖出在**下一游戏日日结**执行；
 *   · 金额 / 百分比全部由 C# BackstopFundRules 算好，前端不得自算；
 *   · 老快照没有 ext.backstop* ⇒ 空态引导，不显示 0 值假数据。
 */
import * as React from "react";
import { ExchangeSnapshotExt, BackstopHoldingRowView } from "exchange/types";

const num = (value: number | undefined) =>
  typeof value === "number" && isFinite(value) ? value : 0;

const text = (value: string | undefined) => (typeof value === "string" ? value : "");

const group = (value: string) => value.replace(/\B(?=(\d{3})+(?!\d))/g, ",");

/** 金额自适应万 / 亿（Cohtml 禁用 toLocaleString）。 */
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

const price = (value: number) => {
  const n = num(value);
  return n > 0 ? n.toFixed(2) : "—";
};

const percent = (value: number) => {
  const n = num(value);
  return (n > 0 ? "+" : "") + n.toFixed(2) + "%";
};

const plainPercent = (value: number) => num(value).toFixed(2) + "%";

const COLORS = {
  border: "#2a2d2f",
  head: "#15181a",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  up: "#e5726f",
  down: "#3f9e6a",
  button: "#1a1d1f",
  buttonDisabled: "#15181a",
  panel: "#101315",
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
  background: COLORS.head,
};

const titleStyle: React.CSSProperties = {
  color: COLORS.title,
  fontSize: 15,
  fontWeight: 600,
};

const dimStyle: React.CSSProperties = {
  color: COLORS.dim,
  fontSize: 12,
  lineHeight: 1.6,
};

const inputStyle: React.CSSProperties = {
  width: 116,
  padding: "4px 6px",
  background: COLORS.panel,
  color: COLORS.text,
  border: "1px solid " + COLORS.border,
  borderRadius: 3,
  fontSize: 13,
  boxSizing: "border-box",
};

const labelBoxStyle: React.CSSProperties = {
  display: "flex",
  flexDirection: "column",
  gap: 4,
  minWidth: 128,
  marginRight: 14,
  marginBottom: 10,
};

const numberField = (
  label: string,
  hint: string,
  value: number,
  onChange: (value: number) => void,
  disabled?: boolean,
) => (
  <label style={labelBoxStyle} aria-label={label}>
    <span style={{ color: COLORS.dim, fontSize: 12 }}>{label}</span>
    <input
      type="number"
      step="any"
      style={inputStyle}
      value={String(value)}
      disabled={disabled}
      onChange={(event) => {
        const next = Number(event.target.value);
        // Cohtml 的数字输入在清空 / 只输入负号时会给出 NaN：先落成 0，避免把 NaN 写进计划。
        onChange(isFinite(next) ? next : 0);
      }}
    />
    <span style={{ color: COLORS.dim, fontSize: 11 }}>{hint}</span>
  </label>
);

const summaryCell = (label: string, value: string, tone?: string) => (
  <div
    key={label}
    style={{
      display: "flex",
      flexDirection: "column",
      gap: 3,
      minWidth: 128,
      marginRight: 18,
      marginBottom: 8,
    }}
  >
    <span style={{ color: COLORS.dim, fontSize: 12 }}>{label}</span>
    <span style={{ color: tone || COLORS.text, fontSize: 15, fontWeight: 600 }}>{value}</span>
  </div>
);

interface BackstopPanelProps {
  ext?: ExchangeSnapshotExt;
  onSavePlan: (
    enabled: boolean,
    triggerPercent: number,
    dailyBuyBudget: number,
    maxHoldingPercent: number,
    takeProfitPercent: number,
    dailySellBudget: number,
  ) => void;
}

export const BackstopPanel = ({ ext, onSavePlan }: BackstopPanelProps) => {
  const enabled = num(ext?.backstopEnabled) > 0;
  const [draftEnabled, setDraftEnabled] = React.useState(enabled);
  const [trigger, setTrigger] = React.useState(
    ext?.backstopBuyTriggerPercent !== undefined ? num(ext.backstopBuyTriggerPercent) : 3,
  );
  const [dailyBuy, setDailyBuy] = React.useState(
    ext?.backstopDailyBuyBudget !== undefined ? num(ext.backstopDailyBuyBudget) : 5000000000,
  );
  const [maxHolding, setMaxHolding] = React.useState(
    ext?.backstopMaxHoldingPercent !== undefined ? num(ext.backstopMaxHoldingPercent) : 5,
  );
  const [takeProfit, setTakeProfit] = React.useState(
    ext?.backstopTakeProfitPercent !== undefined ? num(ext.backstopTakeProfitPercent) : 10,
  );
  const [dailySell, setDailySell] = React.useState(
    ext?.backstopDailySellBudget !== undefined ? num(ext.backstopDailySellBudget) : 2000000000,
  );

  // 引擎保存后会把新参数推回来：只在"已保存值"变化时回填，避免每个快照 tick 覆盖玩家正在编辑的输入。
  React.useEffect(() => {
    setDraftEnabled(num(ext?.backstopEnabled) > 0);
    setTrigger(ext?.backstopBuyTriggerPercent !== undefined ? num(ext.backstopBuyTriggerPercent) : 3);
    setDailyBuy(ext?.backstopDailyBuyBudget !== undefined ? num(ext.backstopDailyBuyBudget) : 5000000000);
    setMaxHolding(ext?.backstopMaxHoldingPercent !== undefined ? num(ext.backstopMaxHoldingPercent) : 5);
    setTakeProfit(ext?.backstopTakeProfitPercent !== undefined ? num(ext.backstopTakeProfitPercent) : 10);
    setDailySell(ext?.backstopDailySellBudget !== undefined ? num(ext.backstopDailySellBudget) : 2000000000);
  }, [
    ext?.backstopEnabled,
    ext?.backstopBuyTriggerPercent,
    ext?.backstopDailyBuyBudget,
    ext?.backstopMaxHoldingPercent,
    ext?.backstopTakeProfitPercent,
    ext?.backstopDailySellBudget,
  ]);

  const missing = !ext || !(num(ext.backstopCreditLimit) > 0);
  const totalPnl = num(ext?.backstopTotalPnl);
  const dayPnl = num(ext?.backstopDayPnl);
  const holdings = ext?.backstopHoldings || [];
  const holdingCount = num(ext?.backstopHoldingCount);
  const notice = text(ext?.backstopNotice);

  if (missing) {
    return (
      <div style={{ display: "flex", flexDirection: "column", gap: 10, padding: 14 }}>
        <div style={titleStyle}>城市托底基金</div>
        <div style={dimStyle}>
          当前存档还没有托底基金数据。读取最新存档后，城市会获得 10000 亿专项额度，
          届时可在这里查看真实持仓并制定买卖计划。
        </div>
      </div>
    );
  }

  const statusColor = enabled ? COLORS.title : COLORS.dim;
  const pnlColor = totalPnl > 0 ? COLORS.up : totalPnl < 0 ? COLORS.down : COLORS.text;
  const dayColor = dayPnl > 0 ? COLORS.up : dayPnl < 0 ? COLORS.down : COLORS.text;

  // 与 C# BackstopFundRules 的区间完全一致：先在界面挡住，避免"点了保存但没反应"。
  let validationError = "";
  if (!isFinite(trigger) || trigger < 1 || trigger > 20) {
    validationError = "触发跌幅需在 1% ~ 20% 之间。";
  } else if (!isFinite(dailyBuy) || dailyBuy < 1000000 || dailyBuy > 200000000000) {
    validationError = "单日买入预算需在 100 万 ~ 2000 亿之间。";
  } else if (!isFinite(maxHolding) || maxHolding < 0.5 || maxHolding > 10) {
    validationError = "单只持仓上限需在 0.5% ~ 10% 之间。";
  } else if (!isFinite(takeProfit) || takeProfit < 2 || takeProfit > 100) {
    validationError = "止盈线需在 2% ~ 100% 之间。";
  } else if (!isFinite(dailySell) || dailySell < 1000000 || dailySell > 200000000000) {
    validationError = "单日卖出预算需在 100 万 ~ 2000 亿之间。";
  }

  return (
    <div
      style={{
        display: "flex",
        flexDirection: "column",
        gap: 10,
        padding: 12,
        width: "100%",
        boxSizing: "border-box",
        color: COLORS.text,
      }}
    >
      <div style={{ ...cardStyle }}>
        <div
          style={{
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            padding: "8px 12px",
            boxSizing: "border-box",
          }}
        >
          <div style={{ display: "flex", alignItems: "baseline", gap: 10 }}>
            <span style={titleStyle}>城市托底基金</span>
            <span style={{ color: statusColor, fontSize: 12 }}>
              {enabled
                ? "自动托底运行中"
                : holdingCount > 0
                  ? "已暂停（持仓保留）"
                  : "待命（额度已就位）"}
            </span>
          </div>
          <span style={{ color: COLORS.dim, fontSize: 12 }}>
            真实持仓 · 每日日结自动执行
          </span>
        </div>
        <div
          style={{
            display: "flex",
            flexWrap: "wrap",
            padding: "8px 12px",
            borderTop: "1px solid #15181a",
            boxSizing: "border-box",
          }}
        >
          {summaryCell("托底额度", money(num(ext?.backstopCreditLimit)))}
          {summaryCell("可用资金", money(num(ext?.backstopCash)))}
          {summaryCell("持仓市值", money(num(ext?.backstopHoldingsValue)))}
          {summaryCell("总资产", money(num(ext?.backstopTotalAsset)))}
          {summaryCell("累计盈亏", signedMoney(totalPnl), pnlColor)}
          {summaryCell("当日盈亏", signedMoney(dayPnl), dayColor)}
          {summaryCell("股息收入", money(num(ext?.backstopDividendCash)))}
          {summaryCell("印花税支出", money(num(ext?.backstopStampDutyPaid)))}
        </div>
        <div
          style={{
            padding: "6px 12px",
            borderTop: "1px solid #15181a",
            color: COLORS.dim,
            fontSize: 12,
            lineHeight: 1.6,
          }}
        >
          额度为循环使用：卖出回款、股息与已实现盈亏都会回到可用资金。托底只买真实股份，
          买入会占用总股本可买池，也会推进行情；单只成交额受有效深度约束，不会一次性打穿价格。
        </div>
      </div>

      <div style={{ ...cardStyle }}>
        <div style={{ padding: "8px 12px", display: "flex", alignItems: "center", gap: 12 }}>
          <span style={titleStyle}>托底计划</span>
          <button
            type="button"
            onClick={() => setDraftEnabled(!draftEnabled)}
            style={{
              padding: "3px 10px",
              background: draftEnabled ? "#2a2118" : COLORS.button,
              color: draftEnabled ? COLORS.title : COLORS.dim,
              border: "1px solid " + (draftEnabled ? COLORS.title : COLORS.border),
              borderRadius: 3,
              fontSize: 12,
              cursor: "pointer",
            }}
          >
            {draftEnabled ? "已启用自动托底" : "已暂停自动托底"}
          </button>
          <span style={{ color: COLORS.dim, fontSize: 12 }}>
            保存后在下一游戏日日结执行
          </span>
        </div>
        <div
          style={{
            display: "flex",
            flexWrap: "wrap",
            padding: "10px 12px 2px",
            borderTop: "1px solid #15181a",
            boxSizing: "border-box",
          }}
        >
          {numberField(
            "触发跌幅（%）",
            "相对近 20 日最高收盘；达到才买入",
            trigger,
            setTrigger,
          )}
          {numberField(
            "单日买入预算（亿）",
            "全市场合计上限",
            Number((dailyBuy / 1e8).toFixed(4)),
            (value) => setDailyBuy(value * 1e8),
          )}
          {numberField("单只持仓上限（%）", "占总股本；托底不控股", maxHolding, setMaxHolding)}
          {numberField("止盈线（%）", "浮盈达到后分批卖出", takeProfit, setTakeProfit)}
          {numberField(
            "单日卖出预算（亿）",
            "全市场合计上限",
            Number((dailySell / 1e8).toFixed(4)),
            (value) => setDailySell(value * 1e8),
          )}
        </div>
        <div
          style={{
            display: "flex",
            alignItems: "center",
            gap: 12,
            padding: "4px 12px 12px",
            boxSizing: "border-box",
          }}
        >
          <button
            type="button"
            disabled={validationError !== ""}
            onClick={() => {
              if (validationError !== "") {
                return;
              }
              onSavePlan(
                draftEnabled,
                trigger,
                dailyBuy,
                maxHolding,
                takeProfit,
                dailySell,
              );
            }}
            style={{
              padding: "5px 16px",
              background: validationError === "" ? COLORS.button : COLORS.buttonDisabled,
              color: validationError === "" ? COLORS.title : COLORS.dim,
              border: "1px solid " + (validationError === "" ? COLORS.title : COLORS.border),
              borderRadius: 3,
              fontSize: 13,
              cursor: validationError === "" ? "pointer" : "default",
            }}
          >
            保存托底计划
          </button>
          <span style={{ color: validationError !== "" ? COLORS.up : COLORS.dim, fontSize: 12 }}>
            {validationError !== ""
              ? validationError
              : "触发：全市场回撤达阈值时，优先接回撤最大的标的；止盈：单只浮盈达阈值后每次卖出 25%。"}
          </span>
        </div>
        {notice ? (
          <div
            style={{
              padding: "6px 12px",
              borderTop: "1px solid #15181a",
              color: COLORS.dim,
              fontSize: 12,
            }}
          >
            {notice}
          </div>
        ) : null}
      </div>

      <div style={{ ...cardStyle }}>
        <div
          style={{
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            padding: "8px 12px",
          }}
        >
          <span style={titleStyle}>持有股票</span>
          <span style={{ color: COLORS.dim, fontSize: 12 }}>
            {holdingCount > holdings.length
              ? "共 " + holdingCount + " 只，按市值仅显示前 " + holdings.length + " 只"
              : "共 " + holdingCount + " 只"}
          </span>
        </div>
        {holdings.length === 0 ? (
          <div
            style={{
              padding: "10px 12px",
              borderTop: "1px solid #15181a",
              color: COLORS.dim,
              fontSize: 13,
              lineHeight: 1.7,
            }}
          >
            暂无持仓。启用计划后，若个股回撤达到触发线，基金会用专项额度在日结时真实买入；
            买入的股份会出现在这里，并计入总股本可买池。
          </div>
        ) : (
          <div style={{ borderTop: "1px solid #15181a", overflowX: "auto" }}>
            <div
              style={{
                display: "flex",
                minWidth: 900,
                padding: "5px 12px",
                color: COLORS.dim,
                fontSize: 12,
                background: "#121517",
              }}
            >
              <span style={{ width: 170 }}>股票</span>
              <span style={{ width: 100, textAlign: "right" }}>持股</span>
              <span style={{ width: 78, textAlign: "right" }}>成本</span>
              <span style={{ width: 78, textAlign: "right" }}>现价</span>
              <span style={{ width: 110, textAlign: "right" }}>市值</span>
              <span style={{ width: 140, textAlign: "right" }}>盈亏</span>
              <span style={{ width: 90, textAlign: "right" }}>占总股本</span>
              <span style={{ width: 90, textAlign: "right" }}>仓位</span>
              <span style={{ width: 80, textAlign: "right" }}>首买日</span>
            </div>
            {holdings.map((row: BackstopHoldingRowView) => {
              const pnl = num(row.backstopPnl);
              const rowColor = pnl > 0 ? COLORS.up : pnl < 0 ? COLORS.down : COLORS.text;
              return (
                <div
                  key={row.backstopAssetId}
                  style={{
                    display: "flex",
                    minWidth: 900,
                    padding: "6px 12px",
                    borderTop: "1px solid #15181a",
                    fontSize: 13,
                    boxSizing: "border-box",
                  }}
                >
                  <span style={{ width: 170, overflow: "hidden", textOverflow: "ellipsis" }}>
                    <span style={{ color: COLORS.title }}>{text(row.backstopSymbol)}</span>
                    <span style={{ color: COLORS.dim, marginLeft: 6, fontSize: 12 }}>
                      {text(row.backstopName)}
                    </span>
                  </span>
                  <span style={{ width: 100, textAlign: "right" }}>{shares(row.backstopShares)}</span>
                  <span style={{ width: 78, textAlign: "right" }}>{price(row.backstopAvgCost)}</span>
                  <span style={{ width: 78, textAlign: "right" }}>{price(row.backstopPrice)}</span>
                  <span style={{ width: 110, textAlign: "right" }}>{money(row.backstopMarketValue)}</span>
                  <span style={{ width: 140, textAlign: "right", color: rowColor }}>
                    {signedMoney(pnl)} / {percent(row.backstopPnlPercent)}
                  </span>
                  <span style={{ width: 90, textAlign: "right" }}>
                    {plainPercent(row.backstopHeldPercent)}
                  </span>
                  <span style={{ width: 90, textAlign: "right" }}>
                    {plainPercent(row.backstopWeightPercent)}
                  </span>
                  <span style={{ width: 80, textAlign: "right", color: COLORS.dim }}>
                    D{Math.max(0, Math.round(num(row.backstopFirstBuyDay)))}
                  </span>
                </div>
              );
            })}
          </div>
        )}
      </div>
    </div>
  );
};
