/*
 * 贷款审批（银行右列「市民贷款详情」上方）。
 * 自包含：内联样式 + 本地格式化。审批方式只做只读回显（setLoanApprovalMode 尚未注册）。
 */
import * as React from "react";

export interface LoanApplication {
  applicationId: string;
  borrowerName: string;
  amount: number;
  termDays: number;
  ratePercent: number;
  day: number;
}

export interface LoanApprovalRecord {
  day: number;
  borrowerName: string;
  amount: number;
  decision: string;
  reason: string;
}

export interface LoanApprovalProps {
  /** 0 = 自动，1 = 玩家（只读回显）。 */
  mode?: number;
  applications?: LoanApplication[] | null;
  pendingCount?: number;
  history?: LoanApprovalRecord[] | null;
  onToggleMode: () => void;
  onApprove: (id: string) => void;
  onReject: (id: string) => void;
  onApproveAll: () => void;
}

const MAX_HISTORY = 5;

const money = (value: number | undefined) => {
  const n = typeof value === "number" && isFinite(value) ? value : 0;
  const parts = Math.abs(n).toFixed(2).split(".");
  const whole = parts[0].replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  return (n < 0 ? "-" : "") + "$" + whole + "." + parts[1];
};

const decisionText = (decision: string) => {
  if (decision === "AutoApproved") return "自动通过";
  if (decision === "PlayerApproved") return "玩家批准";
  if (decision === "PlayerRejected") return "玩家驳回";
  return decision || "-";
};

const section: React.CSSProperties = {
  display: "flex",
  flexDirection: "column",
  flex: "0 0 auto",
  gap: 8,
  width: "100%",
  boxSizing: "border-box",
};

const card: React.CSSProperties = {
  display: "flex",
  flexDirection: "column",
  gap: 6,
  width: "100%",
  boxSizing: "border-box",
  padding: "8px 10px",
  border: "1px solid #2a2d2f",
  borderRadius: 4,
  background: "#0f1112",
};

const button: React.CSSProperties = {
  minWidth: 74,
  minHeight: 34,
  border: "1px solid #5f5c55",
  borderRadius: 4,
  background: "#15181a",
  color: "#e9e6dd",
  fontSize: 16,
  fontWeight: 600,
  cursor: "pointer",
};

const LoanApprovalSectionImpl = ({
  mode,
  applications,
  pendingCount,
  history,
  onToggleMode,
  onApprove,
  onReject,
  onApproveAll,
}: LoanApprovalProps) => {
  const [confirmAll, setConfirmAll] = React.useState(false);
  // 乐观更新：点一下先本地翻转显示，等快照回来再对齐
  const [optimisticMode, setOptimisticMode] = React.useState<number | null>(null);
  // 诊断：点击计数器（确认 onClick 到底有没有被触发）
  const [clickCount, setClickCount] = React.useState(0);
  const effectiveMode = optimisticMode === null ? mode : optimisticMode;
  React.useEffect(() => {
    setOptimisticMode(null);
  }, [mode]);
  // 缺字段降级：没有申请数组也没有历史 ⇒ 整块不渲染
  const hasApplications = Array.isArray(applications);
  const hasHistory = Array.isArray(history);
  // 列表切片走 useMemo，且**放在条件 return 之前**（hook 顺序必须稳定）
  const list = React.useMemo(
    () => (hasApplications ? (applications as LoanApplication[]).slice(0, 20) : []),
    [applications, hasApplications],
  );
  const records = React.useMemo(
    () => (hasHistory ? (history as LoanApprovalRecord[]).slice(0, MAX_HISTORY) : []),
    [history, hasHistory],
  );
  if (!hasApplications && !hasHistory && typeof mode !== "number") {
    return null;
  }
  const pending = typeof pendingCount === "number" ? pendingCount : list.length;

  return (
    <section style={section}>
      <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
        <span style={{ color: "#e9e6dd", fontSize: 18, fontWeight: 600 }}>{"\u5f85\u5ba1\u8d37\u6b3e\u7533\u8bf7\uff08" + pending + "\uff09"}</span>
        <button style={button} onClick={() => { setClickCount((n) => n + 1); setOptimisticMode(effectiveMode === 1 ? 0 : 1); onToggleMode(); }}>
          {"\u5ba1\u6279\u65b9\u5f0f\uff1a" + (mode === 1 ? "\u73a9\u5bb6" : "\u81ea\u52a8") + " \u21c4"}
        </button>
        {pending > 0 ? (
          <span style={{ color: "#a09b91", fontSize: 16, fontWeight: 600 }}>{pending + " \u7b14\u5f85\u5ba1"}</span>
        ) : null}
        {pending > 0 ? (
          <button style={button} onClick={() => setConfirmAll(true)}>
            {"\u5168\u90e8\u6279\u51c6"}
          </button>
        ) : null}
      </div>

      {/*
        契约 §二十三 v3.21（**本轮修复 C：只加文案，不动交互**）：
        Auto（mode = 0）时引擎**直接放贷、根本不产生申请单**，所以「暂无待审申请」不是 bug 而是
        当前模式的正常结果。玩家实测反复反馈"没有市民申请贷款"就是被这一点困住的
        （运行时证据：存档 ApprovalMode=0 + 日志里只有 `Loan issued`、申请计数器整档只有 2）。
        因此这里把"为什么没有申请"直接写在区块里，不把翻转按钮重构成单选（那是 UI 重构，另开一轮）。
      */}
      {effectiveMode === 0 ? (
        <div style={{ color: "#a09b91", fontSize: 16, fontWeight: 600 }}>
          {"\u5f53\u524d\u4e3a\u81ea\u52a8\u653e\u8d37\uff0c\u4e0d\u4f1a\u4ea7\u751f\u7533\u8bf7\u5355\uff08\u70b9\u4e0a\u65b9\u300c\u5ba1\u6279\u65b9\u5f0f\u300d\u5207\u5230\u73a9\u5bb6\u5ba1\u6279\u624d\u4f1a\u6709\u5f85\u5ba1\u7533\u8bf7\uff09"}
        </div>
      ) : null}

      {confirmAll ? (
        <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 10 }}>
          <span style={{ color: "#a09b91", fontSize: 16, fontWeight: 600 }}>
            {"\u786e\u8ba4\u6279\u51c6 " + pending + " \u7b14\u8d37\u6b3e\u7533\u8bf7\uff1f"}
          </span>
          <button
            style={button}
            onClick={() => {
              setConfirmAll(false);
              onApproveAll();
            }}
          >
            {"\u786e\u8ba4\u6279\u51c6"}
          </button>
          <button style={button} onClick={() => setConfirmAll(false)}>
            {"\u53d6\u6d88"}
          </button>
        </div>
      ) : null}

      {list.length === 0 ? (
        <div style={{ color: "#928d83", fontSize: 16 }}>{"\u6682\u65e0\u5f85\u5ba1\u7533\u8bf7"}</div>
      ) : (
        list.map((item) => (
          <div style={card} key={item.applicationId}>
            <div style={{ display: "flex", alignItems: "center", flexWrap: "wrap", gap: 12 }}>
              <span style={{ color: "#e9e6dd", fontSize: 16, fontWeight: 600 }}>
                {"\u5e02\u6c11 " + (item.borrowerName || item.applicationId)}
              </span>
              <span style={{ color: "#e9e6dd", fontSize: 16, fontWeight: 600 }}>{money(item.amount)}</span>
              <span style={{ color: "#a09b91", fontSize: 14 }}>{item.termDays + " \u5929"}</span>
              <span style={{ color: "#a09b91", fontSize: 14 }}>
                {(typeof item.ratePercent === "number" ? item.ratePercent : 0).toFixed(1) + "%"}
              </span>
              <span style={{ color: "#a09b91", fontSize: 14 }}>{"\u7b2c " + item.day + " \u5929"}</span>
            </div>
            <div style={{ display: "flex", gap: 8 }}>
              <button style={button} onClick={() => onApprove(item.applicationId)}>
                {"\u6279\u51c6"}
              </button>
              <button style={button} onClick={() => onReject(item.applicationId)}>
                {"\u9a73\u56de"}
              </button>
            </div>
          </div>
        ))
      )}

      {hasHistory ? (
        <div style={{ display: "flex", flexDirection: "column", gap: 4 }}>
          {records.length === 0 ? (
            <div style={{ color: "#928d83", fontSize: 16 }}>{"\u6682\u65e0\u5ba1\u6279\u8bb0\u5f55"}</div>
          ) : (
            records.map((record, index) => (
              <div
                key={record.day + "-" + index}
                style={{
                  padding: "5px 10px",
                  borderRadius: 3,
                  background: "#0f1112",
                  fontSize: 14,
                  color: record.decision === "PlayerRejected" ? "#e5726f" : "#3f9e6a",
                }}
              >
                {"\u7b2c " + record.day + " \u5929 \u00b7 " + (record.borrowerName || "-") + " \u00b7 " + money(record.amount) + " \u00b7 " + decisionText(record.decision)}
              </div>
            ))
          )}
        </div>
      ) : null}
    </section>
  );
};

/** props 未变就不重渲染（银行窗口每次快照刷新都会重渲染父级）。 */
export const LoanApprovalSection = React.memo(LoanApprovalSectionImpl);
