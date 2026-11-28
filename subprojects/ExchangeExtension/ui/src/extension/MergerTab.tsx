/*
 * 并购页签（监管面板第 6 个页签）。
 * 只读主模组 FinanceExchange 的快照，三个触发器改由 bindings.ts 暴露。
 * 全部用内联样式，不引入 font-family（Cohtml 护栏）。
 */
import * as React from "react";

import { mergerApprove, mergerApproveAll, mergerBinding, mergerReject } from "./bindings";
import { useValue } from "cs2/api";

interface MergerProposal {
  proposalId: string;
  acquirerId: string;
  acquirerName: string;
  targetId: string;
  targetName: string;
  premiumPercent: number;
  newGroupName: string;
  proposedDay: number;
  acquirerMarketCap: number;
  targetMarketCap: number;
}

interface MergerRecord {
  dayIndex: number;
  acquirerId: string;
  targetId: string;
  newGroupName: string;
  approved: boolean;
}

const STATUS_TEXT: { [code: string]: string } = {
  ok: "\u64cd\u4f5c\u6210\u529f",
  disabled: "\u5e76\u8d2d\u5df2\u5173\u95ed",
  nonePending: "\u6ca1\u6709\u5f85\u5ba1\u5e76\u8d2d",
  notFound: "\u627e\u4e0d\u5230\u8be5\u63d0\u6848",
  alreadyResolved: "\u8be5\u63d0\u6848\u5df2\u88c1\u51b3",
  notEnoughCompanies: "\u516c\u53f8\u6570\u91cf\u4e0d\u8db3",
  cooldown: "\u51b7\u5374\u4e2d\uff08\u8ddd\u4e0a\u6b21\u5e76\u8d2d\u592a\u8fd1\uff09",
  queueFull: "\u5f85\u5ba1\u961f\u5217\u5df2\u6ee1",
};

const money = (value: number | undefined) => {
  const n = typeof value === "number" && isFinite(value) ? value : 0;
  const fixed = Math.abs(n).toFixed(2);
  const parts = fixed.split(".");
  const whole = parts[0].replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  return (n < 0 ? "-" : "") + "$" + whole + "." + parts[1];
};

const percent = (value: number | undefined) => {
  const n = typeof value === "number" && isFinite(value) ? value : 0;
  return n.toFixed(2) + "%";
};

const box: React.CSSProperties = {
  display: "flex",
  flexDirection: "column",
  gap: 10,
  width: "100%",
  boxSizing: "border-box",
  padding: 12,
};

const row: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  flexWrap: "wrap",
  gap: 12,
  width: "100%",
};

const titleStyle: React.CSSProperties = {
  color: "#e6e9ec",
  fontSize: 20,
  fontWeight: 800,
};

const metaStyle: React.CSSProperties = {
  color: "#8b949e",
  fontSize: 16,
};

const cardStyle: React.CSSProperties = {
  display: "flex",
  flexDirection: "column",
  gap: 6,
  width: "100%",
  boxSizing: "border-box",
  padding: 10,
  border: "1px solid #262c33",
  borderRadius: 4,
  background: "#14181c",
};

const buttonStyle: React.CSSProperties = {
  minWidth: 84,
  minHeight: 36,
  border: "1px solid #6b7480",
  borderRadius: 4,
  background: "#1a1f24",
  color: "#e6e9ec",
  fontSize: 17,
  fontWeight: 800,
  cursor: "pointer",
};

const badgeStyle: React.CSSProperties = {
  minWidth: 30,
  padding: "0 8px",
  borderRadius: 15,
  background: "#3d7eff",
  color: "#ffffff",
  fontSize: 16,
  fontWeight: 800,
  textAlign: "center",
};

const confirmTextStyle: React.CSSProperties = {
  color: "#8b949e",
  fontSize: 17,
  fontWeight: 700,
};

export const MergerTab = () => {
  const snapshot = useValue(mergerBinding) as any;
  const [confirming, setConfirming] = React.useState(false);

  // 缺字段降级：没有 mergerProposals 数组（旧版快照）⇒ 提示不可用
  const proposals: MergerProposal[] = snapshot && Array.isArray(snapshot.mergerProposals)
    ? snapshot.mergerProposals
    : null;
  if (!proposals) {
    return (
      <div style={box}>
        <div style={metaStyle}>{"\u5e76\u8d2d\u6570\u636e\u6682\u4e0d\u53ef\u7528\uff08\u65e7\u7248\u4e3b\u6a21\u7ec4\u5feb\u7167\uff09"}</div>
      </div>
    );
  }

  const records: MergerRecord[] = Array.isArray(snapshot.mergerRecords) ? snapshot.mergerRecords : [];
  const pending = typeof snapshot.mergerPendingCount === "number" ? snapshot.mergerPendingCount : 0;
  const approvalRequired = snapshot.mergerApprovalRequired !== false;
  const statusCode = typeof snapshot.lastMergerStatus === "string" ? snapshot.lastMergerStatus.trim() : "";
  const statusText = statusCode ? STATUS_TEXT[statusCode] || statusCode : "";

  return (
    <div style={box}>
      <div style={row}>
        <span style={titleStyle}>{"\u5f85\u5ba1\u5e76\u8d2d"}</span>
        {pending > 0 ? <span style={badgeStyle}>{pending}</span> : null}
        {!approvalRequired ? (
          <span style={metaStyle}>{"\u5f53\u524d\u8bbe\u7f6e\u5141\u8bb8\u81ea\u52a8\u901a\u8fc7\uff08\u5f15\u64ce\u4ecd\u53ea\u751f\u6210\u3001\u4e0d\u81ea\u52a8\u6279\uff09"}</span>
        ) : null}
        {pending > 0 ? (
          <button style={buttonStyle} onClick={() => setConfirming(true)}>
            {"\u4e00\u952e\u5ba1\u6279"}
          </button>
        ) : null}
      </div>

      {confirming ? (
        <div style={row}>
          <span style={confirmTextStyle}>{"\u786e\u8ba4\u6279\u51c6 " + pending + " \u7b14\u5e76\u8d2d\uff1f"}</span>
          <button
            style={buttonStyle}
            onClick={() => {
              setConfirming(false);
              mergerApproveAll();
            }}
          >
            {"\u786e\u8ba4\u6279\u51c6"}
          </button>
          <button style={buttonStyle} onClick={() => setConfirming(false)}>
            {"\u53d6\u6d88"}
          </button>
        </div>
      ) : null}

      {proposals.length === 0 ? (
        <div style={metaStyle}>
          {"\u6682\u65e0\u5f85\u5ba1\u63d0\u6848\uff08\u672c\u5730\u4e0a\u5e02\u516c\u53f8 \u2265 2 \u5bb6\u65f6\u4f1a\u5468\u671f\u6027\u751f\u6210\u63d0\u6848\uff09"}
        </div>
      ) : (
        <div style={{ display: "flex", flexDirection: "column", gap: 8, width: "100%" }}>
          {proposals.map((p) => (
            <div style={cardStyle} key={p.proposalId}>
              <div style={row}>
                <span style={{ color: "#e6e9ec", fontSize: 18, fontWeight: 800 }}>
                  {p.acquirerName + " \u2192 " + p.targetName}
                </span>
                <span style={{ color: "#8b949e", fontSize: 16, fontWeight: 700 }}>
                  {"\u6ea2\u4ef7 " + percent(p.premiumPercent)}
                </span>
                <span style={metaStyle}>{money(p.acquirerMarketCap)}</span>
                <span style={metaStyle}>{money(p.targetMarketCap)}</span>
                <span style={metaStyle}>{"\u7b2c " + p.proposedDay + " \u5929"}</span>
              </div>
              <div style={row}>
                <span style={metaStyle}>{"\u65b0\u96c6\u56e2\uff1a" + p.newGroupName}</span>
                <button style={buttonStyle} onClick={() => mergerApprove(p.proposalId)}>
                  {"\u6279\u51c6"}
                </button>
                <button style={buttonStyle} onClick={() => mergerReject(p.proposalId)}>
                  {"\u9a73\u56de"}
                </button>
              </div>
            </div>
          ))}
        </div>
      )}

      {records.length > 0 ? (
        <div style={{ display: "flex", flexDirection: "column", gap: 4, width: "100%" }}>
          {records.slice(0, 3).map((r, index) => (
            <div
              key={r.dayIndex + "-" + index}
              style={{
                padding: "5px 10px",
                borderRadius: 3,
                background: "#14181c",
                fontSize: 16,
                color: r.approved ? "#2fa84f" : "#f7646a",
              }}
            >
              {"\u7b2c " + r.dayIndex + " \u5929 \u00b7 " + r.acquirerId + " \u2192 " + r.targetId + " \u00b7 " + r.newGroupName + " \u00b7 " + (r.approved ? "\u5df2\u6279\u51c6" : "\u5df2\u9a73\u56de")}
            </div>
          ))}
        </div>
      ) : null}

      <div style={{ color: statusCode ? "#f7646a" : "#7d8794", fontSize: 16 }}>
        {statusCode ? statusText : "\u5c1a\u672a\u8fdb\u884c\u5e76\u8d2d\u64cd\u4f5c"}
      </div>
    </div>
  );
};
