/*
 * 拍卖实时报价（市民贷款详情内的独立小节）。
 * 自包含组件：不依赖 ExchangeApp 的 styles / 工具函数，全部内联样式。
 * loanAuctionAssetCount 缺失或为 0 ⇒ 整节不渲染。
 */
import * as React from "react";

export interface AuctionQuoteProps {
  assetCount?: number;
  marketValue?: number;
  claim?: number;
  expectedRecovery?: number;
  haircutPercent?: number;
  coveragePercent?: number;
}

const money = (value: number | undefined) => {
  const n = typeof value === "number" && isFinite(value) ? value : 0;
  const parts = Math.abs(n).toFixed(2).split(".");
  const whole = parts[0].replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  return (n < 0 ? "-" : "") + "$" + whole + "." + parts[1];
};

const oneDecimal = (value: number | undefined) => {
  const n = typeof value === "number" && isFinite(value) ? value : 0;
  return n.toFixed(1) + "%";
};

const AuctionQuoteSectionImpl = ({
  assetCount,
  marketValue,
  claim,
  expectedRecovery,
  haircutPercent,
  coveragePercent,
}: AuctionQuoteProps) => {
  // 缺失或 0 ⇒ 整节不渲染（不占空白）
  if (typeof assetCount !== "number" || assetCount <= 0) {
    return null;
  }
  const coverage = typeof coveragePercent === "number" && isFinite(coveragePercent) ? coveragePercent : 0;
  const clamped = Math.max(0, Math.min(100, coverage));
  const barColor = clamped >= 85 ? "#3f9e6a" : clamped >= 50 ? "#c9964e" : "#e5726f";

  return (
    <div
      style={{
        display: "flex",
        flexDirection: "column",
        flex: "0 0 auto",
        gap: 6,
        width: "100%",
        boxSizing: "border-box",
      }}
    >
      <div
        style={{
          display: "flex",
          alignItems: "center",
          flexWrap: "wrap",
          gap: 12,
        }}
      >
        <span style={{ color: "#e9e6dd", fontSize: 18, fontWeight: 600 }}>{"\u62cd\u5356\u5b9e\u65f6\u62a5\u4ef7"}</span>
        <span style={{ color: "#a09b91", fontSize: 16 }}>
          {"\u6807\u7684 " + assetCount + " \u4e2a"}
        </span>
        <span style={{ color: "#a09b91", fontSize: 16 }}>{"\u5e94\u6536 " + money(claim)}</span>
        <span style={{ color: "#a09b91", fontSize: 16 }}>{"\u5e02\u503c " + money(marketValue)}</span>
        <span style={{ color: "#a09b91", fontSize: 16 }}>{"\u9884\u8ba1\u56de\u6536 " + money(expectedRecovery)}</span>
        <span style={{ color: "#a09b91", fontSize: 16 }}>{"\u6298\u4ef7 " + oneDecimal(haircutPercent)}</span>
        <span style={{ color: "#e9e6dd", fontSize: 16, fontWeight: 600 }}>{"\u8986\u76d6\u5ea6 " + oneDecimal(coverage)}</span>
      </div>
      <div
        style={{
          width: "100%",
          height: 8,
          borderRadius: 4,
          background: "#15181a",
          overflow: "hidden",
        }}
      >
        <div
          style={{
            width: Math.round(clamped) + "%",
            height: 8,
            borderRadius: 4,
            background: barColor,
          }}
        />
      </div>
    </div>
  );
};

/** props 未变就不重渲染（市民贷款详情每次快照刷新都会重渲染父级）。 */
export const AuctionQuoteSection = React.memo(AuctionQuoteSectionImpl);
