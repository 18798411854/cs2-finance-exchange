/*
 * 「可转债」面板（玩法 E）—— 挂在「债券」页签里，作为城投债下面的一块。
 *
 * 为什么不做新页签：页签栏已经 14 个（1280 档实测容器 1235px），而可转债与城投债是
 * **同一类资产的两端**（一个纯债、一个债+股），玩家看"我该持债还是持转债"时应该在同一页比较。
 * 设计文档 §七 的原话也是「在现有「债券」页签新增「可转债」子页签」。
 *
 * 玩法一句话：**跌有债底、涨可转股**。
 *   · 债底：到期按面值兑付 + 每年票息（票息 = 同评级城投债 × 60%），所以跌到面值附近就跌不动；
 *   · 期权：正股涨过转股价时，转股价值 > 面值，此时转股比持有到期更划算；
 *   · 强赎（发行人权利，105%）：正股连续 30 日 ≥ 转股价 ×130% ⇒ 发行人可按 105% 赎回，逼你转股；
 *   · 回售（持有人权利，103%）：正股连续 30 日 < 转股价 ×70% ⇒ 你可以按 103% 卖回给发行人。
 *
 * 口径纪律：
 *   · 转股价 / 转换比例 / 转股价值 / 剩余天数 / 两条连击进度**全部由 C# 算好下发**，
 *     界面不得自算 —— 尤其转股价是「发行前 20 日收盘均价 × (1+溢价率)」的稳定哈希结果，
 *     前端按现价推一遍必然与引擎分叉；
 *   · 界面只做**纯算术**：转股划算与否 = 转股价值 vs 面值（面值 100 是域常量 `kParValue`）；
 *   · 连击接近 30 时给警示色（≥24 天），但**不预测**会不会触发 —— 那取决于最后几天正股价。
 *
 * 样式走内联 / 纯 flex，不改 styles.css（cohtml 无伪类、无 toLocaleString）。
 */
import * as React from "react";
import { ConvertibleBondRowView } from "exchange/types";
import { formatFixed, formatMoneyCompact, formatPrice, safeNumber } from "shared/format";

const num = (value: number | undefined) => safeNumber(value);
const text = (value: string | undefined) => (typeof value === "string" ? value : "");

/**
 * 每张转债的面值（元）—— 域常量 `ConvertibleBondRules.kParValue`。
 *
 * 为什么前端要有一份：`convertibleBondConversionValue` 是「每 100 元面值转股后值多少钱」，
 * 判断"转股划不划算"必须拿它跟这个 100 比。它是**面值定义**而不是可调参数，
 * 引擎里是 `const`，若将来改成 1000 需同步这里（已在 C# 注释里互相指认）。
 */
const PAR_VALUE = 100;

/** 强赎/回售连击的警示阈值：连续 30 日触发，≥24 天开始给颜色。 */
const STREAK_WARN = 24;
const STREAK_TOTAL = 30;

const COLORS = {
  border: "#2a2d2f",
  head: "#15181a",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  faint: "#a09b91",
  /** 项目配色：涨 = 红、跌 = 绿（中国市场习惯）。 */
  up: "#e5726f",
  down: "#3f9e6a",
  button: "#1a1d1f",
  warn: "#c9964e",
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
  fontSize: 12,
  color: COLORS.faint,
  fontWeight: 600,
};

const rowStyle: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  gap: 8,
  padding: "5px 10px",
  borderTop: "1px solid #15181a",
  boxSizing: "border-box",
};

const buttonStyle = (clickable: boolean): React.CSSProperties => ({
  padding: "1px 6px",
  fontSize: 12,
  fontWeight: 600,
  borderRadius: 3,
  border: "1px solid " + COLORS.border,
  background: clickable ? COLORS.button : "transparent",
  color: clickable ? COLORS.text : COLORS.faint,
  cursor: clickable ? "pointer" : "default",
});

const inputStyle: React.CSSProperties = {
  padding: "2px 6px",
  fontSize: 14,
  color: COLORS.text,
  background: "#0f1112",
  border: "1px solid " + COLORS.border,
  borderRadius: 3,
  boxSizing: "border-box",
  outline: "none",
};

/** 一行连击进度：「强赎 12/30」；≥24 天转警示色。 */
const StreakLine = ({ label, value }: { label: string; value: number }) => {
  const n = Math.max(0, Math.round(value));
  const near = n >= STREAK_WARN && n < STREAK_TOTAL;
  const done = n >= STREAK_TOTAL;
  return (
    <span
      style={{
        ...cell,
        fontSize: 12,
        color: done ? COLORS.up : near ? COLORS.warn : COLORS.faint,
      }}
      title={
        done
          ? label + "条款已触发（连续 " + STREAK_TOTAL + " 个交易日满足条件）"
          : label + "进度：连续 " + n + " / " + STREAK_TOTAL + " 个交易日"
      }
    >
      {label + " " + n + "/" + STREAK_TOTAL}
    </span>
  );
};

export interface ConvertibleBondPanelProps {
  /** `ext.convertibleBonds`（每只正股最多一张转债）。 */
  rows?: ConvertibleBondRowView[];
  /** 可用现金（买入面值受它约束，界面只做提示，真正扣款由引擎判定）。 */
  availableCash?: number;
  /** 买入：`assetId` + 面值（元）。 */
  onBuy?: (assetId: string, faceValue: number) => void;
  /** 转股：`assetId` + 面值；**传 0 = 全部转股**。 */
  onConvert?: (assetId: string, faceValue: number) => void;
}

export const ConvertibleBondPanel = ({
  rows,
  availableCash,
  onBuy,
  onConvert,
}: ConvertibleBondPanelProps) => {
  const list = Array.isArray(rows) ? rows : [];
  // 共享的"买入面值"输入：与打新的申购股数同一手法（一个输入 + 每行按钮按它下单）。
  const [draft, setDraft] = React.useState("1000");
  const faceDraft = Math.round(num(Number(draft)));
  const draftOk = faceDraft > 0;
  const cash = num(availableCash);

  return (
    <section
      style={{
        display: "flex",
        flexDirection: "column",
        flex: "0 0 auto",
        width: "100%",
        border: "1px solid " + COLORS.border,
        borderRadius: 4,
        overflow: "hidden",
        boxSizing: "border-box",
      }}
    >
      <div
        style={{
          display: "flex",
          alignItems: "baseline",
          flexWrap: "wrap",
          gap: 8,
          padding: "5px 10px",
          background: COLORS.head,
          boxSizing: "border-box",
        }}
      >
        <span style={{ ...cell, fontSize: 14, fontWeight: 600, color: COLORS.title }}>{"可转债"}</span>
        <span style={{ ...cell, fontSize: 12, color: COLORS.faint, flex: "1 1 0" }}>
          {"跌有债底（到期按面值兑付 + 票息）、涨可转股 · 转股价值高过面值就划算 · 强赎 105% / 回售 103%"}
        </span>
      </div>

      {list.length === 0 ? (
        <div style={{ padding: "10px 10px", color: COLORS.faint, fontSize: 14, lineHeight: 1.5 }}>
          {"暂无可转债 · 正股有 20 日日 K 后可买入可转债，跌有债底、涨可转股。"}
          {"转债的票息只有同评级城投债的 60%，换来的是「正股涨过转股价就能按面值转成股票」这条期权。"}
        </div>
      ) : (
        <>
          <div style={{ ...rowStyle, borderTop: "none", background: "#0f1112" }}>
            {[
              { label: "标的", flex: "1 1 0", title: "标的代码，副行是到期日与剩余天数", align: "left" as const },
              { label: "持有面值", flex: "0 0 84px", title: "你持有的转债面值合计（元）", align: "right" as const },
              { label: "票息", flex: "0 0 54px", title: "年票息（= 同评级城投债 × 60%）", align: "right" as const },
              { label: "转股价", flex: "0 0 70px", title: "转股价（元/股）：发行前 20 日均价 ×(1+溢价率)", align: "right" as const },
              { label: "转股价值", flex: "0 0 84px", title: "每 100 元面值转股后值多少钱；高过 100 就比持有到期划算", align: "right" as const },
              { label: "连击 /30", flex: "0 0 92px", title: "强赎：正股连续 ≥ 转股价×130% 的天数；回售：连续 < 转股价×70% 的天数", align: "left" as const },
              { label: "操作", flex: "0 0 104px", title: "买入按下方面值；转股为全部转股", align: "right" as const },
            ].map((item) => (
              <span
                key={item.label}
                style={{ ...headCell, flex: item.flex, textAlign: item.align }}
                title={item.title}
              >
                {item.label}
              </span>
            ))}
          </div>

          {list.map((row, index) => {
            const assetId = text(row.convertibleBondAssetId);
            const conversionValue = num(row.convertibleBondConversionValue);
            // 划算与否 = 转股价值 vs 面值（PAR_VALUE）。转股价值为 0（还没正股报价）时不表态。
            const hasValue = conversionValue > 0;
            const worthConverting = hasValue && conversionValue > PAR_VALUE;
            const daysLeft = Math.round(num(row.convertibleBondDaysToMaturity));
            const holding = num(row.convertibleBondFaceValue);
            const canBuy = draftOk && (cash <= 0 || faceDraft <= cash);
            const canConvert = holding > 0;
            return (
              <div style={rowStyle} key={assetId + "-" + index}>
                <div style={{ display: "flex", flexDirection: "column", flex: "1 1 0", minWidth: 88, gap: 1 }}>
                  <span style={{ ...cell, fontWeight: 600 }}>{text(row.convertibleBondSymbol) || "—"}</span>
                  <span
                    style={{ ...cell, fontSize: 12, color: daysLeft <= 90 ? COLORS.warn : COLORS.faint }}
                    title={"到期日 D" + Math.round(num(row.convertibleBondMaturityDay))}
                  >
                    {daysLeft >= 0
                      ? "剩 " + daysLeft + " 天到期" + (row.convertibleBondForcedRedeemed === true ? " · 已触发强赎" : "") +
                        (row.convertibleBondPutBack === true ? " · 可回售" : "")
                      : "已到期"}
                  </span>
                </div>
                <span style={{ ...cell, flex: "0 0 84px", textAlign: "right" }}>
                  {holding > 0 ? formatMoneyCompact(holding) : "—"}
                </span>
                <span style={{ ...cell, flex: "0 0 54px", textAlign: "right", color: COLORS.dim }}>
                  {formatFixed(num(row.convertibleBondCouponPercent), 2) + "%"}
                </span>
                <span style={{ ...cell, flex: "0 0 70px", textAlign: "right" }}>
                  {num(row.convertibleBondConversionPrice) > 0
                    ? formatPrice(num(row.convertibleBondConversionPrice))
                    : "—"}
                </span>
                <div style={{ display: "flex", flexDirection: "column", flex: "0 0 84px", gap: 1, textAlign: "right" }}>
                  <span
                    style={{ ...cell, textAlign: "right", color: hasValue ? (worthConverting ? COLORS.up : COLORS.down) : COLORS.faint }}
                    title={"每 100 元面值可换 " + formatFixed(num(row.convertibleBondConversionRatio), 4) + " 股正股"}
                  >
                    {hasValue ? formatPrice(conversionValue) : "—"}
                  </span>
                  <span
                    style={{ ...cell, fontSize: 12, textAlign: "right", color: worthConverting ? COLORS.up : COLORS.faint }}
                  >
                    {hasValue ? (worthConverting ? "转股划算" : "不如持债") : "无正股报价"}
                  </span>
                </div>
                <div style={{ display: "flex", flexDirection: "column", flex: "0 0 92px", gap: 1 }}>
                  <StreakLine label="强赎" value={num(row.convertibleBondAbove130Streak)} />
                  <StreakLine label="回售" value={num(row.convertibleBondBelow70Streak)} />
                </div>
                <span style={{ ...cell, flex: "0 0 104px", textAlign: "right", display: "flex", gap: 4, justifyContent: "flex-end" }}>
                  <button
                    type="button"
                    disabled={!canBuy}
                    onClick={() => {
                      if (canBuy && onBuy) {
                        onBuy(assetId, faceDraft);
                      }
                    }}
                    title={
                      canBuy
                        ? "按下方面值买入 " + formatMoneyCompact(faceDraft) + " 转债"
                        : !draftOk
                          ? "先在下方填写买入面值（> 0）"
                          : "可用现金不足"
                    }
                    style={buttonStyle(canBuy)}
                  >
                    {"买入"}
                  </button>
                  <button
                    type="button"
                    disabled={!canConvert}
                    onClick={() => {
                      // 传 0 = 全部转股（契约：`ConvertBondToShares` 的 faceValue <= 0 即全部）。
                      if (canConvert && onConvert) {
                        onConvert(assetId, 0);
                      }
                    }}
                    title={
                      canConvert
                        ? "把持有的 " + formatMoneyCompact(holding) + " 面值全部转成正股（零头以现金退还）"
                        : "还没有持有这只转债"
                    }
                    style={buttonStyle(canConvert)}
                  >
                    {"全转"}
                  </button>
                </span>
              </div>
            );
          })}
        </>
      )}

      <div style={{ ...rowStyle, flexWrap: "wrap", gap: 8, background: "#0f1112" }}>
        <span style={{ ...cell, fontSize: 12, color: COLORS.faint }}>{"买入面值"}</span>
        <input
          type="text"
          value={draft}
          onChange={(event: any) => setDraft(event && event.target ? event.target.value : "")}
          style={{
            ...inputStyle,
            width: 96,
            border: "1px solid " + (draft.length > 0 && !draftOk ? COLORS.up : COLORS.border),
          }}
          title="买入面值（元）；一张转债面值 100 元，填 1000 = 买 10 张"
        />
        <span style={{ ...cell, fontSize: 12, color: COLORS.faint }}>
          {"元（1 张 = 100 元面值）"}
        </span>
        {cash > 0 ? (
          <span style={{ ...cell, fontSize: 12, color: COLORS.faint }}>
            {"可用现金 " + formatMoneyCompact(cash)}
          </span>
        ) : null}
        {!draftOk && draft.length > 0 ? (
          <span style={{ ...cell, fontSize: 12, color: COLORS.up }}>{"面值必须大于 0"}</span>
        ) : null}
      </div>
    </section>
  );
};
