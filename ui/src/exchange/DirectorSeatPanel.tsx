/*
 * 「董事席位」页签 —— 玩法 A：达 5% 占一席、对资本动作一票否决。
 *
 * 为什么需要它：这是模组里第一条"权力"玩法 —— 不再是被动看新闻，而是玩家能主动拦下
 * 公司的分红/增发/并购。但权力有代价：否决配额用完要冷却 30 游戏日。
 *
 * 口径纪律（与 C# `DirectorSeatRules.cs` 的分工）：
 *   · 阈值（5%）/ 配额（1 次/标的/30 日）/ 冷却天数 **全部由 C# 算好下发**，界面直读；
 *   · 界面只做两件纯算术：已持天数 = `ext.currentDay` − 占席日、冷却剩余 = 恢复日 − `ext.currentDay`；
 *     这两个数**只在 currentDay 真的下发时才算**，未下发则降级显示绝对日（绝不拿 0 去减）；
 *   · 缺数据（老存档 / 快照还没接席位）⇒ 走空态引导文案，**不显示 0 值的假配额**。
 *
 * 与「举牌锁」的区分（types.ts:1205-1207 注释）：
 *   · 举牌锁（blockHolder*）= "不能卖"（被动限制）；
 *   · 董事席位（directorSeat*）= "能否决"（主动权力）；
 *   · 两个阈值都挂在 5%，但一个限制操作、一个给你权力，界面上必须分开讲。
 */
import * as React from "react";
import { AssetQuote, DirectorSeatRowView } from "exchange/types";
import { claimDirectorSeat, armDirectorVeto } from "exchange/bindings";

const num = (value: number | undefined) =>
  typeof value === "number" && isFinite(value) ? value : 0;

const text = (value: string | undefined) => (typeof value === "string" ? value : "");

/** 千分位（cohtml 禁用 toLocaleString，手写）。 */
const group = (value: string) => value.replace(/\B(?=(\d{3})+(?!\d))/g, ",");

/** 百分比（C# 下发百分数 5.2 = 5.2%）。 */
const percent = (value: number) => num(value).toFixed(1) + "%";

/** 天数：负数一律显示「—」（还没到那天）。 */
const days = (value: number) => {
  const n = num(value);
  return n >= 0 ? String(n) : "—";
};

const COLORS = {
  border: "#2a2d2f",
  head: "#15181a",
  title: "#c9964e",
  text: "#e9e6dd",
  dim: "#a09b91",
  faint: "#a09b91",
  up: "#e5726f",
  down: "#3f9e6a",
  button: "#1a1d1f",
  buttonHover: "#2a2d2f",
  armed: "#c9964e",
};

const cell: React.CSSProperties = {
  fontSize: 14,
  color: COLORS.text,
  overflow: "hidden",
  textOverflow: "ellipsis",
  whiteSpace: "nowrap",
  minWidth: 0,
  padding: "8px 12px",
};

const headCell: React.CSSProperties = {
  ...cell,
  color: COLORS.faint,
  fontWeight: 600,
  backgroundColor: COLORS.head,
};

const cardStyle: React.CSSProperties = {
  display: "flex",
  flexDirection: "column",
  flex: "0 0 auto",
  width: "100%",
  // ⚠️ 必须带 border-box：`width:100%` + 左右各 1px 边框 = 比容器宽 2px，
  // 1280 档实测 scrollW 1237 > clientW 1235，整页横向溢出（几何审计报 clipText + spillText）。
  boxSizing: "border-box",
  border: "1px solid " + COLORS.border,
  borderRadius: 6,
  backgroundColor: "#0f1112",
  overflow: "hidden",
};

const buttonStyle: React.CSSProperties = {
  fontSize: 12,
  fontWeight: 600,
  color: COLORS.text,
  backgroundColor: COLORS.button,
  border: "1px solid " + COLORS.border,
  borderRadius: 4,
  padding: "6px 12px",
  cursor: "pointer",
  whiteSpace: "nowrap",
};

const buttonDisabledStyle: React.CSSProperties = {
  ...buttonStyle,
  color: COLORS.faint,
  cursor: "not-allowed",
  opacity: 0.5,
};

interface DirectorSeatPanelProps {
  seats?: DirectorSeatRowView[];
  assets?: AssetQuote[];
  thresholdPercent?: number;
  currentDay?: number;
}

export const DirectorSeatPanel: React.FC<DirectorSeatPanelProps> = ({
  seats,
  assets,
  thresholdPercent,
  currentDay = 0,
}) => {
  const rows = Array.isArray(seats) ? seats : [];
  const threshold = num(thresholdPercent) > 0 ? num(thresholdPercent) : num(rows[0]?.directorSeatThresholdPercent) || 5;
  const occupied = new Set(rows.map((row) => row.directorSeatAssetId));
  const candidates = (Array.isArray(assets) ? assets : []).filter((asset) => {
    if (asset.kind !== "stock" || asset.delisted || occupied.has(asset.id)) {
      return false;
    }
    const floatShares = num(asset.shares) - num(asset.restrictedShares);
    return floatShares > 0 && num(asset.heldByPlayer) / floatShares * 100 >= threshold;
  });

  const candidateList = candidates.length > 0 ? (
    <div style={cardStyle}>
      <div style={{ padding: "12px 16px", color: COLORS.title, fontWeight: 600 }}>
        可占席标的
      </div>
      {candidates.map((asset) => {
        const floatShares = num(asset.shares) - num(asset.restrictedShares);
        return (
          <div key={asset.id} style={{ display: "flex", alignItems: "center", gap: 12, padding: "8px 16px", borderTop: "1px solid " + COLORS.border }}>
            <strong style={{ color: COLORS.title, flex: 1 }}>{asset.symbol}</strong>
            <span style={{ color: COLORS.dim }}>{percent(num(asset.heldByPlayer) / floatShares * 100)}</span>
            <button style={buttonStyle} onClick={() => claimDirectorSeat(asset.id)}>占席</button>
          </div>
        );
      })}
    </div>
  ) : null;

  if (rows.length === 0) {
    return (
      <>
        {candidateList}
        <div style={cardStyle}>
          <div style={{ padding: "24px 16px", textAlign: "center" }}>
            <div style={{ fontSize: 16, color: COLORS.title, marginBottom: 12 }}>
              尚未占据任何董事席位
            </div>
            <div style={{ fontSize: 14, color: COLORS.dim, lineHeight: 1.6 }}>
              单一持仓达 <strong style={{ color: COLORS.text }}>{percent(threshold)}</strong> 自由流通股本后可占一席，
              <br />
              获得对该标的下一次资本动作的
              <strong style={{ color: COLORS.armed }}> 一票否决权</strong>。
              <br />
              否决配额用完后进 30 游戏日冷却。
            </div>
          </div>
        </div>
      </>
    );
  }

  return (
    <>
      {candidateList}
      <div style={{ display: "flex", flexDirection: "column", gap: 10 }}>
      <div style={cardStyle}>
      <table style={{ width: "100%", borderCollapse: "collapse" }}>
        <thead>
          <tr>
            <th style={headCell}>标的</th>
            <th style={headCell}>占席日</th>
            <th style={headCell}>已持天数</th>
            <th style={headCell}>持仓占比</th>
            <th style={headCell}>否决剩余</th>
            <th style={headCell}>状态</th>
            <th style={headCell}>冷却</th>
            <th style={headCell}>操作</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row, idx) => {
            const assetId = text(row.directorSeatAssetId);
            const symbol = text(row.directorSeatSymbol);
            const seatDay = num(row.directorSeatDay);
            // currentDay 来自 ext.currentDay（C# 的 CurrentDayIndex 镜像）。
            // 未下发时传 0 ⇒ 这里算不出「已持 / 剩余」，一律返回 -1，渲染层降级成绝对日或「—」，
            // 绝不拿 0 去减日期（那会得到 745110 这种天文数字）。
            const hasToday = currentDay > 0;
            const heldDays = hasToday && seatDay > 0 ? currentDay - seatDay : -1;
            const percentAtClaim = num(row.directorSeatPercent);
            const vetoLeft = num(row.directorSeatVetoLeft);
            const vetoUsedCount = num(row.directorSeatVetoUsedCount);
            const nextReadyDay = num(row.directorSeatNextReadyDay);
            const armed = !!row.directorSeatArmed;
            const armedLabel = text(row.directorSeatArmedLabel);
            const blockedActionId = text(row.directorSeatBlockedActionId);
            const blockedDay = num(row.directorSeatBlockedDay);
            const cooldownDays =
              hasToday && nextReadyDay > currentDay ? nextReadyDay - currentDay : -1;

            return (
              <tr
                key={assetId || idx}
                style={{
                  borderBottom: `1px solid ${COLORS.border}`,
                }}
              >
                <td style={cell}>
                  <strong style={{ color: COLORS.title }}>{symbol}</strong>
                </td>
                <td style={cell}>{days(seatDay)}</td>
                <td style={cell}>
                  {heldDays >= 0 ? (
                    <span style={{ color: COLORS.dim }}>{heldDays + " 天"}</span>
                  ) : (
                    <span style={{ color: COLORS.faint }}>—</span>
                  )}
                </td>
                <td style={cell}>{percent(percentAtClaim)}</td>
                <td
                  style={{
                    ...cell,
                    color: vetoLeft > 0 ? COLORS.armed : COLORS.dim,
                    fontWeight: vetoLeft > 0 ? 700 : 400,
                  }}
                >
                  {vetoLeft} / {vetoLeft + vetoUsedCount}
                </td>
                <td style={cell}>
                  {armed ? (
                    <span
                      style={{
                        color: COLORS.armed,
                        fontWeight: 600,
                      }}
                      title={armedLabel}
                    >
                      已举旗
                    </span>
                  ) : blockedActionId ? (
                    <span style={{ color: COLORS.down }} title={`拦截了 ${blockedActionId}（第 ${blockedDay} 日）`}>
                      已拦截
                    </span>
                  ) : (
                    <span style={{ color: COLORS.dim }}>待命</span>
                  )}
                </td>
                <td style={cell}>
                  {/*
                    这里**不能**用 `nextReadyDay − currentDay`：快照里没有"当前游戏日"这个键，
                    `currentDay` 一直是 0，减出来就是 745110 这种天文数字（玩家会当成 bug）。
                    显示绝对日既准确又与其它面板（打新「交割日」/ 大宗「锁定至 D…」）口径一致。
                  */}
                  {nextReadyDay <= 0 ? (
                    <span style={{ color: COLORS.faint }}>可举旗</span>
                  ) : cooldownDays > 0 ? (
                    <span
                      style={{ color: COLORS.dim }}
                      title={"冷却至 D" + Math.round(nextReadyDay) + "（还剩 " + cooldownDays + " 游戏日）"}
                    >
                      {cooldownDays + " 天"}
                    </span>
                  ) : (
                    <span style={{ color: COLORS.dim }}>{"D" + Math.round(nextReadyDay)}</span>
                  )}
                </td>
                <td style={cell}>
                  <div style={{ display: "flex", gap: 8 }}>
                    <button
                      style={armed || vetoLeft === 0 ? buttonDisabledStyle : buttonStyle}
                      onClick={() => armDirectorVeto(assetId)}
                      disabled={armed || vetoLeft === 0}
                      title={
                        armed
                          ? "已举旗，等待资本动作"
                          : vetoLeft === 0
                            ? "否决配额已用完，等待冷却"
                            : "举旗：拦下该标的下一次资本动作"
                      }
                    >
                      举旗
                    </button>
                  </div>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      </div>
      </div>
    </>
  );
};
