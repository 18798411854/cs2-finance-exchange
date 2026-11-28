import { useState } from "react";

import { EmptyHint, MiniButton, Section } from "./Controls";
import {
  RISK_ACTION_DELIST,
  RISK_ACTION_REMOVE_WARNING,
  RISK_ACTION_RESTRUCTURE,
  RISK_ACTION_ST,
  RISK_ACTION_STAR_ST,
  RegulationRiskAction,
  RegulationRiskAsset,
  RegulationRiskView,
  RegulationSnapshot,
} from "./types";
import { formatDay, formatInteger, formatMoney, formatPercentPlain, safeNumber } from "./format";
import {
  riskApproveRestructuring,
  riskForceDelist,
  riskImplementStarSt,
  riskImplementSt,
  riskRemoveWarning,
} from "./bindings";

import styles from "./styles.css";

/**
 * ②「风险警示」标签页（从「监管」页里拆出来的独立页签）。
 *
 * 内容只与本功能相关：
 *   1. 摘要行：正常 / ST / *ST / 退市整理 / 已退市 各自的**家数**（由 assets[].displayState 现算，
 *      不额外占用快照键）；
 *   2. 公司名单：**所有上市公司**一行一只，风险状态用彩色标签；有风险的排前面
 *      （ST → *ST → 退市整理 → 已退市 → 正常），同状态内按代码升序；
 *   3. 操作日志：最近 N 条执行记录（时间 / 公司 / 操作类型 / 是否玩家手动 / 原因）。
 *
 * 退市口径（本轮修复「退市后界面不更新」）：
 *   · `state` = 主模组的监管状态机（0..4），`delisted` = 底层"已停止交易"标记；
 *     并购退市**只有** `delisted` 会置位（`state` 仍是 0）⇒ 界面一律按
 *     `displayState`（已退市折算成 4）排序 / 打标签 / 计数，绝不能只看 `state`；
 *   · 已退市行的操作按钮由 C# 下发的 `visibleActions` 决定（只剩「重组上市」）。
 *
 * 硬约束：
 *   · 数据**全部**来自子项目快照的只读镜像（snapshot.risk），本组件不推导风险状态、
 *     不自己拼 ST 前缀（name 已带前缀）、不落盘任何东西；
 *   · 主模组未连接（bridgeReady = false）时**隐藏全部操作按钮**并给说明，绝不显示错误态；
 *   · 列宽一律 px 定宽（原因列弹性但带 min-width），表格容器横向滚动，内容不挤压换行；
 *   · 只使用原有样式类 + 本页签**新增**的样式类，不改动任何既有类的几何属性。
 */

/** 风险状态的中文短标签（**展示状态**，见下方 displayState 的说明）。 */
const STATE_LABEL: { [state: number]: string } = {
  0: "正常",
  1: "ST",
  2: "*ST",
  3: "退市整理",
  // 第 4 档是"终止上市"（主模组 RiskStateName 同口径）；摘要里的桶名仍叫「已退市」，
  // 因为那个桶同时包含"整理期届满"与"被并购退市"两种来源。
  4: "终止上市",
};

/**
 * 展示状态：`row.displayState`（C# 侧 `RiskMirrorRules.DisplayState` 算好）。
 *
 * ⚠️ 为什么不再直接用 `row.state`：主模组有**两套**退市标记 ——
 * `RiskState`（监管状态机）与 `Delisted`（底层"已停止交易"）。并购退市只置后者，
 * `RiskState` 仍是 0，于是"已退市"的公司在页签里显示成「正常」、摘要也不 +1。
 * 现在一律走 displayState（已退市折算成 4），排序 / 标签 / 计数 / 按钮全部同源。
 */
const displayStateOf = (row: RegulationRiskAsset) => row.displayState;

/** 风险状态的排序权重：有风险的一律排在正常上市之前。 */
const stateRank = (state: number) => {
  if (state === 1) {
    return 0; // ST
  }

  if (state === 2) {
    return 1; // *ST
  }

  if (state === 3) {
    return 2; // 退市整理期
  }

  if (state === 4) {
    return 3; // 已退市（终止上市 / 被并购退市）
  }

  return 4; // 正常上市
};

/** 同状态内按交易代码升序（代码为空时退回 assetId，保证顺序稳定）。 */
const codeOf = (row: RegulationRiskAsset) => (row.symbol || row.assetId || "").toUpperCase();

const compareRows = (a: RegulationRiskAsset, b: RegulationRiskAsset) => {
  const rankDiff = stateRank(displayStateOf(a)) - stateRank(displayStateOf(b));
  if (rankDiff !== 0) {
    return rankDiff;
  }

  const codeA = codeOf(a);
  const codeB = codeOf(b);
  if (codeA < codeB) {
    return -1;
  }

  if (codeA > codeB) {
    return 1;
  }

  return 0;
};

/** 风险状态 → 标签颜色类（新页签新增类；颜色全部取自既有色板）。 */
const stateTagClass = (state: number) => {
  if (state === 0) {
    return styles.riskTagNormal;
  }

  if (state === 1) {
    return styles.riskTagSt;
  }

  if (state === 2) {
    return styles.riskTagStar;
  }

  if (state === 3) {
    return styles.riskTagDelisting;
  }

  if (state === 4) {
    return styles.riskTagDelisted;
  }

  return styles.riskTagNormal;
};

/** 摘要行里数字的着色类（与标签同色，保证一眼对应）。 */
const summaryValueClass = (state: number) => {
  if (state === 0) {
    return styles.riskSummaryNormal;
  }

  if (state === 1) {
    return styles.riskSummarySt;
  }

  if (state === 2) {
    return styles.riskSummaryStar;
  }

  if (state === 3) {
    return styles.riskSummaryDelisting;
  }

  return styles.riskSummaryDelisted;
};

/**
 * 操作代码 → 中文文案（`action` 是主模组 `RiskActionKind` 的冻结常量）。
 * 未知代码原样显示，绝不吞掉信息。
 */
const ACTION_LABEL: { [action: string]: string } = {
  st: "实施 ST",
  starSt: "实施 *ST",
  delist: "强制退市（进入整理期）",
  removeWarning: "摘帽",
  restructuring: "批准重组上市",
  terminateListing: "终止上市（整理期满）",
  autoEscalate: "自动升级（规则判定）",
};

const actionLabel = (action: string) => {
  const label = ACTION_LABEL[action];
  return label && label.length > 0 ? label : action || "—";
};

/** 状态标签文案：展示状态优先，未知状态回退到主模组下发的 stateName。 */
const stateLabel = (row: RegulationRiskAsset) => {
  const displayState = displayStateOf(row);
  if (displayState === 4) {
    // 被并购退市（只置 Delisted、RiskState 仍 0）单独标出来：原因与"整理期届满"完全不同。
    return row.mergerDelisted ? "已退市（被并购）" : STATE_LABEL[4] || row.stateName || "已退市";
  }

  return STATE_LABEL[displayState] || row.stateName || "未知";
};

/** 该行是否允许显示某个操作按钮（集合由 C# 侧 RiskMirrorRules 下发，界面不自己推）。 */
const allowsAction = (row: RegulationRiskAsset, code: string) =>
  row.visibleActions.indexOf(code) >= 0;

/** 摘要区的五个计数（**全部由 assets[].displayState 现算**，不额外占快照键）。 */
interface RiskCounts {
  normal: number;
  st: number;
  starSt: number;
  delisting: number;
  delisted: number;
}

const countStates = (rows: RegulationRiskAsset[]): RiskCounts => {
  const counts: RiskCounts = { normal: 0, st: 0, starSt: 0, delisting: 0, delisted: 0 };
  for (let i = 0; i < rows.length; i++) {
    const state = displayStateOf(rows[i]);
    if (state === 1) {
      counts.st += 1;
    } else if (state === 2) {
      counts.starSt += 1;
    } else if (state === 3) {
      counts.delisting += 1;
    } else if (state === 4) {
      counts.delisted += 1;
    } else {
      counts.normal += 1;
    }
  }

  return counts;
};

export const RiskTab = ({ snapshot }: { snapshot: RegulationSnapshot }) => {
  const risk: RegulationRiskView = snapshot.risk;
  const rows = risk.assets || [];
  const actions = risk.actions || [];

  // ===== 界面暂存值（不落盘；风险状态的唯一事实来源是主模组）=====
  const [riskOnly, setRiskOnly] = useState(false);
  const [reason, setReason] = useState("");
  const [newName, setNewName] = useState("");
  const [multiplier, setMultiplier] = useState(1);

  const bridgeReady = risk.bridgeReady === true;
  const counts = countStates(rows);
  const riskyCount = rows.length - counts.normal;

  /**
   * 三态提示（与 C# 侧 TryReadRiskWarning 的三态一一对应）：
   *   · 主模组没加载      ⇒ 让玩家去装；
   *   · 装了但读取失败    ⇒ **原样显示失败原因**（把 bug 亮出来，不藏在我方文案里）；
   *   · 读取成功          ⇒ 无提示。
   */
  const bridgeHint = risk.readFailed
    ? `主模组已加载，但读取风险状态失败：${risk.failureReason || "原因未知"}`
    : "需要主模组（FinanceExchange）才能读取风险状态与执行操作。";

  const visible = rows
    .filter((row) => (riskOnly ? row.state !== 0 : true))
    .sort(compareRows);

  const reasonOr = (fallback: string) => (reason || "").trim() || fallback;

  // 操作日志里的「公司」列：用 assetId 到 assets[] 里回查公司名（日志本身只带代码）。
  const nameByAsset: { [assetId: string]: string } = {};
  for (let i = 0; i < rows.length; i++) {
    if (rows[i].assetId) {
      nameByAsset[rows[i].assetId] = rows[i].name || "";
    }
  }

  const logRows = actions.slice(0, 20);
  const summaryItems = [
    { key: "normal", label: "正常", value: counts.normal, state: 0 },
    { key: "st", label: "ST", value: counts.st, state: 1 },
    { key: "starSt", label: "*ST", value: counts.starSt, state: 2 },
    { key: "delisting", label: "退市整理", value: counts.delisting, state: 3 },
    { key: "delisted", label: "已退市", value: counts.delisted, state: 4 },
  ];

  return (
    <>
      {/* ===== ③ 摘要区（页签顶部一行）===== */}
      <Section title="摘要" extra="参照上交所 / 深交所《股票上市规则》第九章">
        <div className={styles.riskSummaryRow}>
          {summaryItems.map((item, index) => (
            <span className={styles.riskSummaryGroup} key={item.key}>
              {index > 0 ? <span className={styles.riskSummaryDot}>·</span> : null}
              <span className={styles.riskSummaryLabel}>{item.label}</span>
              <span className={`${styles.riskSummaryValue} ${summaryValueClass(item.state)}`}>
                {formatInteger(item.value)}
              </span>
              <span className={styles.riskSummaryLabel}>家</span>
            </span>
          ))}
        </div>

        {!bridgeReady ? (
          <div className={styles.noteText}>{`${bridgeHint}此处只显示界面骨架。`}</div>
        ) : (
          <div className={styles.riskControlRow}>
            <input
              className={styles.nameInput}
              value={reason}
              placeholder="操作原因（可选，留空用默认原因）"
              onChange={(event) => setReason(event.target.value)}
            />
            <input
              className={styles.nameInput}
              value={newName}
              placeholder="重组后名称（留空 = 不变）"
              onChange={(event) => setNewName(event.target.value)}
            />
            <span className={styles.riskControlLabel}>重组扩股倍数</span>
            {[1, 2, 3].map((value) => (
              <button
                key={value}
                className={`${styles.presetButton} ${
                  multiplier === value ? styles.presetButtonActive : ""
                }`}
                onClick={() => setMultiplier(value)}
              >
                ×{value}
              </button>
            ))}
            <span className={styles.riskControlLabel}>名单筛选</span>
            <MiniButton label="显示全部" muted={riskOnly} onClick={() => setRiskOnly(false)} />
            <MiniButton
              label="只显示有风险状态"
              muted={!riskOnly}
              onClick={() => setRiskOnly(true)}
            />
          </div>
        )}

        {risk.message && risk.message.length > 0 ? (
          <div className={styles.noteText}>{`最近一次操作结果：${risk.message}`}</div>
        ) : null}
      </Section>

      {/* ===== ② 公司名单：所有上市公司一行一只 ===== */}
      <Section
        title="公司名单"
        extra={`共 ${formatInteger(rows.length)} 家 · 有风险状态 ${formatInteger(riskyCount)} 家`}
        fill
        center={!bridgeReady || visible.length === 0}
      >
        {!bridgeReady ? (
          <EmptyHint text={bridgeHint} />
        ) : visible.length === 0 ? (
          <EmptyHint
            text={
              riskOnly
                ? "当前没有处于风险警示 / 退市流程中的公司。"
                : "当前没有上市公司：先在「上市审批」页批准一家本地公司。"
            }
          />
        ) : (
          /* 表头与数据行都在**同一个滚动容器**里：横向滚动时列永远对齐，
             纵向滚动时表头 sticky 不离开视野（样式见 .riskTableWrap / .riskTableHead）。
             列宽用 px 定宽、超宽由容器横向滚动，内容绝不换行挤压。 */
          <div className={styles.riskTableWrap}>
            <div className={styles.riskTableInner}>
              <div className={styles.riskTableHead}>
                <span className={`${styles.riskSymbolCell} ${styles.riskHeadCell}`}>代码</span>
                <span className={`${styles.riskNameCell} ${styles.riskHeadCell}`}>名称</span>
                <span className={`${styles.riskPriceCell} ${styles.riskHeadCell}`}>现价</span>
                <span className={`${styles.riskChangeCell} ${styles.riskHeadCell}`}>涨跌幅</span>
                <span className={`${styles.riskStateCell} ${styles.riskHeadCell}`}>风险状态</span>
                <span className={`${styles.riskSinceCell} ${styles.riskHeadCell}`}>状态起始日</span>
                <span className={`${styles.riskReasonCell} ${styles.riskHeadCell}`}>原因</span>
                <span className={`${styles.riskRemainCell} ${styles.riskHeadCell}`}>整理期剩余</span>
                <span className={`${styles.riskActionCell} ${styles.riskHeadCell}`}>操作</span>
              </div>
              {visible.map((row) => (
                <RiskRow
                  key={row.assetId || codeOf(row)}
                  row={row}
                  bridgeReady={bridgeReady}
                  reasonOr={reasonOr}
                  newName={newName}
                  multiplier={multiplier}
                />
              ))}
            </div>
          </div>
        )}
      </Section>

      {/* ===== ④ 操作日志（页签底部）===== */}
      <Section
        title="操作日志"
        extra={
          actions.length > 0
            ? `最近 ${formatInteger(logRows.length)} 条（最新在上）· 主模组保留最近 ${formatInteger(actions.length)} 条`
            : "暂无记录"
        }
      >
        {!bridgeReady ? (
          <EmptyHint text={`${bridgeHint}操作日志不可读。`} />
        ) : logRows.length === 0 ? (
          <EmptyHint text="还没有操作记录：实施 ST / 摘帽 / 强制退市 / 批准重组后会在主模组留痕，这里按时间倒序显示。" />
        ) : (
          <div className={styles.riskLogWrap}>
            <div className={styles.riskLogInner}>
              <div className={styles.riskLogHead}>
                <span className={`${styles.riskLogTimeCell} ${styles.riskHeadCell}`}>时间</span>
                <span className={`${styles.riskLogCompanyCell} ${styles.riskHeadCell}`}>公司</span>
                <span className={`${styles.riskLogActionCell} ${styles.riskHeadCell}`}>操作类型</span>
                <span className={`${styles.riskLogManualCell} ${styles.riskHeadCell}`}>是否玩家手动</span>
                <span className={`${styles.riskLogReasonCell} ${styles.riskHeadCell}`}>原因</span>
              </div>
              {logRows.map((action, index) => (
                <RiskLogRow
                  key={`${action.dayIndex}-${action.revision}-${action.assetId}-${index}`}
                  action={action}
                  companyName={nameByAsset[action.assetId] || ""}
                />
              ))}
            </div>
          </div>
        )}
      </Section>
    </>
  );
};

/** 一行公司（所有列都是**只读镜像**；操作按钮只负责把请求转发给主模组）。 */
const RiskRow = ({
  row,
  bridgeReady,
  reasonOr,
  newName,
  multiplier,
}: {
  row: RegulationRiskAsset;
  bridgeReady: boolean;
  reasonOr: (fallback: string) => string;
  newName: string;
  multiplier: number;
}) => {
  const assetId = row.assetId;
  const change = safeNumber(row.changePercent);
  const changeClass = change > 0 ? styles.up : change < 0 ? styles.down : "";
  const displayState = displayStateOf(row);
  // 已退市（终止上市 / 被并购退市）唯一保留的按钮是「重组上市」，而主模组当前对
  // Delisted||state==4 的标的会直接拒绝（"该标的已终止上市，不能再重组上市"）
  // ⇒ 先**置灰 + 写明原因**，绝不给一个点了必报错的死按钮。
  // 待主模组的借壳复活入口开放后，把这里的 disabled 去掉即可（界面其余部分不用动）。
  const restructureLocked = displayState === 4;

  return (
    <div className={styles.riskTableRow}>
      <span className={`${styles.riskSymbolCell} ${styles.cellStrong}`}>
        {row.symbol || assetId || "—"}
      </span>
      <span className={styles.riskNameCell}>{row.name || "—"}</span>
      <span className={styles.riskPriceCell}>{formatMoney(row.price)}</span>
      <span className={`${styles.riskChangeCell} ${changeClass}`}>
        {formatPercentPlain(row.changePercent)}
      </span>
      <span className={styles.riskStateCell}>
        <span className={`${styles.riskTag} ${stateTagClass(displayState)}`}>{stateLabel(row)}</span>
      </span>
      <span className={styles.riskSinceCell}>
        {row.sinceDay >= 0 ? formatDay(row.sinceDay) : "—"}
      </span>
      <span className={styles.riskReasonCell}>{row.reason || "—"}</span>
      <span className={styles.riskRemainCell}>
        {displayState === 3 ? `${formatInteger(row.delistingDaysRemaining)} 日` : "—"}
      </span>
      <span className={styles.riskActionCell}>
        {bridgeReady ? (
          <>
            {allowsAction(row, RISK_ACTION_ST) ? (
              <MiniButton
                label="实施 ST"
                onClick={() => riskImplementSt(assetId, reasonOr("实施其他风险警示"))}
              />
            ) : null}
            {allowsAction(row, RISK_ACTION_STAR_ST) ? (
              <MiniButton
                label="实施 *ST"
                onClick={() => riskImplementStarSt(assetId, reasonOr("实施退市风险警示"))}
              />
            ) : null}
            {allowsAction(row, RISK_ACTION_DELIST) ? (
              <MiniButton
                label="强制退市"
                onClick={() => riskForceDelist(assetId, reasonOr("监管强制退市"))}
              />
            ) : null}
            {allowsAction(row, RISK_ACTION_REMOVE_WARNING) ? (
              <>
                <MiniButton
                  label="摘帽"
                  onClick={() => riskRemoveWarning(assetId, reasonOr("撤销风险警示"), false)}
                />
                <MiniButton
                  label="强制摘帽"
                  onClick={() =>
                    riskRemoveWarning(assetId, reasonOr("完成重大资产重组，撤销风险警示"), true)
                  }
                />
              </>
            ) : null}
            {allowsAction(row, RISK_ACTION_RESTRUCTURE) ? (
              <MiniButton
                label="重组上市"
                muted={restructureLocked}
                disabled={restructureLocked}
                onClick={() =>
                  riskApproveRestructuring(
                    assetId,
                    newName,
                    multiplier,
                    reasonOr(`完成重大资产重组，重组上市 ×${multiplier}`),
                  )
                }
              />
            ) : null}
            {restructureLocked ? (
              <span className={styles.hint}>
                需先完成退市整理期 / 待后续版本开放借壳复活
              </span>
            ) : null}
          </>
        ) : (
          <span className={styles.hint}>需要主模组</span>
        )}
      </span>
    </div>
  );
};

/** 一行操作日志（时间 / 公司 / 操作类型 / 是否玩家手动 / 原因）。 */
const RiskLogRow = ({
  action,
  companyName,
}: {
  action: RegulationRiskAction;
  companyName: string;
}) => (
  <div className={styles.riskLogRow}>
    <span className={styles.riskLogTimeCell}>{formatDay(action.dayIndex)}</span>
    <span className={styles.riskLogCompanyCell}>
      {`${action.symbol || action.assetId || "—"}${companyName ? " " + companyName : ""}`}
    </span>
    <span className={styles.riskLogActionCell}>{actionLabel(action.action)}</span>
    <span className={styles.riskLogManualCell}>
      <span
        className={`${styles.riskManualTag} ${
          action.manual ? styles.riskManualOn : styles.riskManualOff
        }`}
      >
        {action.manual ? "玩家手动" : "系统自动"}
      </span>
    </span>
    <span className={styles.riskLogReasonCell}>{action.reason || "—"}</span>
  </div>
);
