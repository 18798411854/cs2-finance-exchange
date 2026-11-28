import { useEffect, useState } from "react";
import { createPortal } from "react-dom";

import { EmptyHint, MiniButton, Section } from "./Controls";
import {
  RegulationAbnormalForecastRow,
  RegulationAbnormalForecastView,
  RegulationAbnormalMove,
  RegulationAbnormalView,
  RegulationSnapshot,
} from "./types";
import {
  formatDay,
  formatInteger,
  formatMoney,
  formatPercent,
  formatPercentPlain,
  safeNumber,
} from "./format";

import styles from "./styles.css";

/**
 * ③「股价异动」标签页（监管面板第 3 个页签，紧跟在「风险警示」之后）。
 *
 * 内容只与本功能相关：
 *   1. 摘要行：**上涨异动 N 只 · 下跌异动 N 只 · 停牌核查 N 只**（由 rows[] 现算，
 *      不额外占用快照键）；
 *   2. 方向筛选：全部 / 上涨异动 / 下跌异动（三个切换按钮）；
 *   3. 异动名单：一行一只，列 = 代码 · 名称 · 现价 · 涨跌幅 · 方向 · 累计偏离 ·
 *      触发条件 · 进入异动 · 解除异动 · 停牌核查 · 公告；
 *      排序 = **未解除在前（严重异动优先）**，已解除的按解除时间倒序排在后面；
 *   4. 点击任意一行 ⇒ 弹出该股的「异动公告」（右上角 ✕ + 底部「关闭」+ Esc 均可关闭）。
 *
 * 硬约束：
 *   · 数据**全部**来自子项目快照的只读镜像（snapshot.abnormal），本组件不判定异动、
 *     不推算缺失字段；快照没带这一节时显示**诚实空态**（而不是「0 只异动」）；
 *   · 涨红跌绿只用既有色板（`styles.up` = #f7646a / `styles.down` = #2fa84f）；
 *   · 列宽 px 定宽、表格容器横向滚动，内容不换行挤压；
 *   · 只使用原有样式类 + 本页签**新增**的 `.abn*` 类，不改动任何既有类的几何属性。
 */

/** 方向筛选档位。 */
type DirectionFilter = "all" | "up" | "down";

/**
 * 触发条件代码 → 中文文案。
 *
 * 代码是**冻结常量**（主模组异动规则侧定义）：`deviation3` / `turnover3` / `severe5`。
 * 未知代码原样显示，绝不吞掉信息。
 */
const TRIGGER_LABEL: { [code: string]: string } = {
  deviation3: "3 日偏离",
  turnover3: "3 日换手",
  severe5: "5 日严重",
};

/** 未知代码原样显示（空串 ⇒ 由观察窗口 + 严重度推导，绝不编一个触发条件出来）。 */
const triggerLabel = (row: RegulationAbnormalMove) => {
  const code = (row.trigger || "").trim();
  const mapped = TRIGGER_LABEL[code];
  if (mapped && mapped.length > 0) {
    return mapped;
  }

  if (row.severity === "severe" || safeNumber(row.windowDays) >= 5) {
    return TRIGGER_LABEL.severe5;
  }

  const windowDays = Math.round(safeNumber(row.windowDays));
  if (windowDays > 0) {
    return `${formatInteger(windowDays)} 日偏离`;
  }

  return code.length > 0 ? code : "—";
};

const isUp = (row: RegulationAbnormalMove) => row.direction === "up";
const isDown = (row: RegulationAbnormalMove) => row.direction === "down";

const directionText = (row: RegulationAbnormalMove) => {
  if (isUp(row)) {
    return "↑ 上涨异动";
  }

  if (isDown(row)) {
    return "↓ 下跌异动";
  }

  return "—";
};

const directionTagClass = (row: RegulationAbnormalMove) => {
  if (isUp(row)) {
    return styles.abnTagUp;
  }

  if (isDown(row)) {
    return styles.abnTagDown;
  }

  return styles.abnTagUnknown;
};

/** 同组内按交易代码升序（代码为空时退回 assetId，保证顺序稳定）。 */
const codeOf = (row: RegulationAbnormalMove) => (row.symbol || row.assetId || "").toUpperCase();

/** 严重异动（severe）优先于一般异动（general）。 */
const severityRank = (row: RegulationAbnormalMove) => (row.severity === "severe" ? 0 : 1);

/**
 * 排序：**未解除的在前**（严重异动优先，同档按进入时间由新到旧），
 * 已解除的按解除时间**倒序**排在后面，最后统一按代码升序兜底。
 */
const compareRows = (a: RegulationAbnormalMove, b: RegulationAbnormalMove) => {
  if (a.released !== b.released) {
    return a.released ? 1 : -1;
  }

  if (!a.released) {
    const rankDiff = severityRank(a) - severityRank(b);
    if (rankDiff !== 0) {
      return rankDiff;
    }

    const detectedA = safeNumber(a.detectedDay);
    const detectedB = safeNumber(b.detectedDay);
    if (detectedA !== detectedB) {
      return detectedB - detectedA;
    }
  } else {
    const releaseA = safeNumber(a.releaseDay);
    const releaseB = safeNumber(b.releaseDay);
    if (releaseA !== releaseB) {
      return releaseB - releaseA;
    }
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

/** 解除异动时间：已解除 ⇒「已解除」；否则「预计 第 N 天」/「待定」。 */
const releaseText = (row: RegulationAbnormalMove) => {
  if (row.released) {
    return "已解除";
  }

  const day = safeNumber(row.releaseDay);
  if (row.releaseDay >= 0 && Number.isFinite(day)) {
    return `预计 ${formatDay(row.releaseDay)}`;
  }

  return "待定";
};

/** 摘要计数（**全部由 rows[] 现算**）。 */
interface AbnormalCounts {
  up: number;
  down: number;
  suspended: number;
  unreleased: number;
}

const countRows = (rows: RegulationAbnormalMove[]): AbnormalCounts => {
  const counts: AbnormalCounts = { up: 0, down: 0, suspended: 0, unreleased: 0 };
  for (let index = 0; index < rows.length; index++) {
    const row = rows[index];
    if (isUp(row)) {
      counts.up += 1;
    } else if (isDown(row)) {
      counts.down += 1;
    }

    if (row.suspended) {
      counts.suspended += 1;
    }

    if (!row.released) {
      counts.unreleased += 1;
    }
  }

  return counts;
};

/**
 * 公告正文：C# 侧给了 `announcementBody` 就**原样显示**（它是唯一事实来源）；
 * 没给才用真实字段拼一段可核对的说明（触发原因 / 累计偏离 / 换手率 / 处置措施），
 * 字段缺省的部分写「未提供」，不做任何推测。
 */
const announcementParagraphs = (row: RegulationAbnormalMove): string[] => {
  const given = (row.announcementBody || "").replace(/\r\n/g, "\n").trim();
  if (given.length > 0) {
    return given.split("\n").filter((line) => line.trim().length > 0);
  }

  const name = row.name || row.symbol || "本公司";
  const deviationText = formatPercentPlain(Math.abs(safeNumber(row.cumulativeDeviationPercent)));
  const direction = isUp(row)
    ? `连续上涨，收盘价累计高于大盘指数 ${deviationText}`
    : isDown(row)
      ? `连续下跌，收盘价累计低于大盘指数 ${deviationText}`
      : `累计相对指数偏离 ${formatPercent(row.cumulativeDeviationPercent)}`;

  const windowDays = Math.round(safeNumber(row.windowDays));
  const windowText = windowDays > 0 ? `最近 ${formatInteger(windowDays)} 个交易日` : "近期";

  const paragraphs: string[] = [];
  paragraphs.push(
    `${name}（${row.symbol || "—"}）股票${windowText}${direction}，` +
      `触及「${triggerLabel(row)}」异动标准，根据交易所《股票交易异常波动》相关规定，` +
      `现就本次股价异动情况公告如下。`,
  );

  paragraphs.push(
    `一、异动情况：进入异动时间 ${row.detectedDay >= 0 ? formatDay(row.detectedDay) : "未提供"}；` +
      `最新价 ${formatMoney(row.price)}，当日涨跌幅 ${formatPercent(row.changePercent)}；` +
      `最近 ${windowDays > 0 ? formatInteger(windowDays) : "数"} 个交易日累计换手率 ` +
      `${formatPercentPlain(row.turnoverPercent)}%。`,
  );

  paragraphs.push(
    `二、累计偏离：相对大盘指数累计偏离 ${formatPercent(row.cumulativeDeviationPercent)}（` +
      `${row.severity === "severe" ? "严重异动" : "一般异动"}口径）。`,
  );

  let measure = "";
  if (row.suspended) {
    measure = "股票已停牌核查，停牌期间暂停交易，待核查结果公告后申请复牌。";
  } else if (row.severity === "severe") {
    measure = "列入严重异动名单继续监控，并提示投资者注意交易风险。";
  } else {
    measure = "发布异动公告并提示交易风险，监控期结束后自动解除。";
  }

  paragraphs.push(`三、处置措施：${measure}`);

  paragraphs.push(
    `四、解除安排：${releaseText(row)}` +
      (row.released ? "。" : "（以监管机构最终解除公告为准）。"),
  );

  return paragraphs;
};

const announcementTitle = (row: RegulationAbnormalMove) => {
  const given = (row.announcementTitle || "").trim();
  if (given.length > 0) {
    return given;
  }

  return `${row.name || row.symbol || "本公司"} 股票交易异常波动公告`;
};

// =====================================================================
// 异动**预告**（页签顶部那块）——"再涨/再跌多少个百分点触发异动"
// =====================================================================
//
// 口径（与主模组 AbnormalMoveThresholds / ForecastKind 一致，界面**只做展示**）：
//   · percentToUpTrigger / percentToDownTrigger > 0 ⇒ 还差这么多百分点触发；
//   · 两者同为 -1 ⇒ 窗口样本不足（数据不足，**绝不显示成 0%**）；
//   · 两者同为 -2 ⇒ 已异动。
// 阈值判定（≤5pp 才显示、拥堵分档）属于**展示规则**，因此按需求写在界面这一侧，
// 主模组不用为它加任何快照键。

/** 离触发 ≤ 5 个百分点才进预告表（其余"太远没意义"）。 */
const kForecastMaxDistancePercent = 5;

/** 拥堵分档：< 1% ⇒「临近」；1–3% ⇒「接近」；其余「—」。 */
const kForecastNearPercent = 1;
const kForecastClosePercent = 3;

/** 预告触发类型代码 → 中文文案（未知代码原样显示，不吞信息）。 */
const FORECAST_KIND_LABEL: { [code: string]: string } = {
  // 主模组 AbnormalMoveForecastKind 的冻结值：
  none: "—",
  deviation: "3 日偏离",
  turnover: "3 日换手",
  triggered: "已触发",
  // 契约里还出现过这三个写法（ABNORMAL-TAB-CONTRACT §2.2 的 trigger 代码）：
  deviation3: "3 日偏离",
  turnover3: "3 日换手",
  severe5: "5 日严重",
};

const forecastKindLabel = (row: RegulationAbnormalForecastRow) => {
  const code = (row.forecastTriggerKind || "").trim();
  const mapped = FORECAST_KIND_LABEL[code];
  if (mapped && mapped.length > 0) {
    return mapped;
  }

  return code.length > 0 ? code : "—";
};

/**
 * 本组距离是**严重异动口径**（5 日累计偏离 ±60%）还是一般口径（3 日 ±20%）？
 *
 * 主模组算预告时在 3 日 / 5 日两个窗口里取"更近的那个"（ExchangeStore.RefreshAbnormalWindowLocked），
 * 所以同一个数字可能是两种口径 —— `windowDays` 是区分它们的**唯一**依据。
 * `windowDays < 0`（旧版主模组没下发）⇒ 返回 false（按一般口径显示，并在触发类型列写「口径未知」）。
 */
const forecastIsSevere = (row: RegulationAbnormalForecastRow) =>
  Math.round(safeNumber(row.windowDays)) >= 5;

/** 触发类型列：严重口径直接写「5 日严重」，一般口径沿用 kind 映射。 */
const forecastTriggerText = (row: RegulationAbnormalForecastRow) => {
  if (forecastIsSevere(row)) {
    return "5 日严重";
  }

  const label = forecastKindLabel(row);
  return label === "—" && safeNumber(row.windowDays) < 0 ? "口径未知" : label;
};

/** 预告行的三种状态（决定排序与文案）。 */
type ForecastState = "normal" | "abnormal" | "nodata";

const forecastStateOf = (row: RegulationAbnormalForecastRow): ForecastState => {
  const up = safeNumber(row.percentToUpTrigger);
  const down = safeNumber(row.percentToDownTrigger);

  if (up === -2 || down === -2 || safeNumber(row.moveLevel) >= 1) {
    return "abnormal";
  }

  if (up < 0 || down < 0) {
    return "nodata";
  }

  return "normal";
};

/** 离触发的距离 = 两个方向取较小者（越小越"临近"）。 */
const forecastDistanceOf = (row: RegulationAbnormalForecastRow) =>
  Math.min(safeNumber(row.percentToUpTrigger), safeNumber(row.percentToDownTrigger));

interface ForecastEntry {
  row: RegulationAbnormalForecastRow;
  state: ForecastState;
  distance: number;
}

const forecastCodeOf = (row: RegulationAbnormalForecastRow) =>
  (row.symbol || row.assetId || "").toUpperCase();

/**
 * 过滤 + 排序：
 *   · 只留「离触发 ≤ 5pp」的正常标的（太远的没有行动价值）；
 *   · **已异动**的始终保留（它们刚好处在触发点，是最强的信息），但**排在最后**；
 *   · 「数据不足」不进表（没有距离可判断），只在标题右侧报个数。
 */
const buildForecastEntries = (rows: RegulationAbnormalForecastRow[]) => {
  const entries: ForecastEntry[] = [];
  let noData = 0;

  for (let index = 0; index < rows.length; index++) {
    const row = rows[index];
    const state = forecastStateOf(row);
    if (state === "nodata") {
      noData += 1;
      continue;
    }

    const distance = forecastDistanceOf(row);
    if (state === "normal" && distance > kForecastMaxDistancePercent) {
      continue;
    }

    entries.push({ row: row, state: state, distance: distance });
  }

  entries.sort((a, b) => {
    if (a.state !== b.state) {
      // 已异动一律排最后。
      return a.state === "abnormal" ? 1 : -1;
    }

    if (a.distance !== b.distance) {
      return a.distance - b.distance;
    }

    const codeA = forecastCodeOf(a.row);
    const codeB = forecastCodeOf(b.row);
    if (codeA < codeB) {
      return -1;
    }

    return codeA > codeB ? 1 : 0;
  });

  return { entries: entries, noData: noData };
};

/** 拥堵程度文案：取两个方向里更近的那个。 */
const congestionLabel = (entry: ForecastEntry) => {
  if (entry.state !== "normal") {
    return "—";
  }

  if (entry.distance < kForecastNearPercent) {
    return "临近";
  }

  if (entry.distance <= kForecastClosePercent) {
    return "接近";
  }

  return "—";
};

/** 状态列文案。 */
const forecastStateLabel = (state: ForecastState) => {
  if (state === "abnormal") {
    return "已异动";
  }

  if (state === "nodata") {
    return "数据不足";
  }

  return "正常";
};

export const AbnormalTab = ({ snapshot }: { snapshot: RegulationSnapshot }) => {
  // readSnapshot 一定会补齐这一节；这里再兜一次底，避免旧快照/手写快照把整页炸掉。
  const view: RegulationAbnormalView =
    snapshot.abnormal || { ready: false, failureReason: "", rows: [] };
  const rows = view.rows || [];
  const ready = view.ready === true;

  // 异动预告（与已异动名单同一套兜底口径）。
  const forecastView: RegulationAbnormalForecastView =
    snapshot.abnormalForecast || { ready: false, failureReason: "", rows: [] };

  const [filter, setFilter] = useState<DirectionFilter>("all");
  // 弹层只存"哪一只"，行对象每帧从快照重取 ⇒ 不会显示过期数字。
  const [openKey, setOpenKey] = useState("");

  const keyOf = (row: RegulationAbnormalMove) => row.assetId || row.symbol || row.name;

  const selected =
    openKey.length > 0
      ? rows.filter((row) => keyOf(row) === openKey)[0] || null
      : null;

  // Esc 关闭（cohtml 的 key 事件没有 code 属性保证，keyCode 一起兜底）。
  useEffect(() => {
    if (!selected) {
      return undefined;
    }

    const onKeyDown = (event: any) => {
      const key = event && (event.key || event.keyCode);
      if (key === "Escape" || key === "Esc" || key === 27) {
        setOpenKey("");
      }
    };

    document.addEventListener("keydown", onKeyDown);
    return () => {
      document.removeEventListener("keydown", onKeyDown);
    };
  }, [selected]);

  const counts = countRows(rows);
  const visible = rows
    .filter((row) => {
      if (filter === "up") {
        return isUp(row);
      }

      if (filter === "down") {
        return isDown(row);
      }

      return true;
    })
    .sort(compareRows);

  const notReadyText = view.failureReason
    ? `异动监管数据读取失败：${view.failureReason}`
    : "异动监管数据尚未接入：主模组还未下发股价异动记录（本页签只做只读展示，不会自行推算）。";

  const summaryItems = [
    { key: "up", label: "上涨异动", value: counts.up, className: styles.abnSummaryUp },
    { key: "down", label: "下跌异动", value: counts.down, className: styles.abnSummaryDown },
    {
      key: "suspended",
      label: "停牌核查",
      value: counts.suspended,
      className: styles.abnSummarySuspend,
    },
  ];

  return (
    <>
      {/* ===== ⓪ 异动预告（"即将发生"，优先级高于已异动名单 ⇒ 放在页签最顶部）===== */}
      <AbnormalForecastSection view={forecastView} />

      {/* ===== ① 摘要 + 筛选 ===== */}
      <Section title="摘要" extra="口径：3 日偏离指数 / 3 日换手 / 5 日严重">
        {ready ? (
          <>
            <div className={styles.abnSummaryRow}>
              {summaryItems.map((item, index) => (
                <span className={styles.abnSummaryGroup} key={item.key}>
                  {index > 0 ? <span className={styles.abnSummaryDot}>·</span> : null}
                  <span className={styles.abnSummaryLabel}>{item.label}</span>
                  <span className={`${styles.abnSummaryValue} ${item.className}`}>
                    {formatInteger(item.value)}
                  </span>
                  <span className={styles.abnSummaryLabel}>只</span>
                </span>
              ))}
            </div>

            <div className={styles.abnControlRow}>
              <span className={styles.abnControlLabel}>方向筛选</span>
              <MiniButton
                label="全部"
                muted={filter !== "all"}
                onClick={() => setFilter("all")}
              />
              <MiniButton
                label="上涨异动"
                muted={filter !== "up"}
                onClick={() => setFilter("up")}
              />
              <MiniButton
                label="下跌异动"
                muted={filter !== "down"}
                onClick={() => setFilter("down")}
              />
              <span className={styles.abnControlLabel}>点击任意一行查看该股的异动公告</span>
            </div>
          </>
        ) : (
          <div className={styles.noteText}>{`${notReadyText}此处只显示界面骨架。`}</div>
        )}
      </Section>

      {/* ===== ② 异动名单 ===== */}
      <Section
        title="异动名单"
        extra={
          ready
            ? `共 ${formatInteger(rows.length)} 只 · 未解除 ${formatInteger(counts.unreleased)} 只`
            : "暂无数据"
        }
        fill
        center={!ready || visible.length === 0}
      >
        {!ready ? (
          <EmptyHint text={notReadyText} />
        ) : visible.length === 0 ? (
          <EmptyHint
            text={
              rows.length === 0
                ? "当前没有处于异动监管中的股票。"
                : "当前筛选下没有记录：点「全部」查看完整名单。"
            }
          />
        ) : (
          <div className={styles.abnTableWrap}>
            <div className={styles.abnTableInner}>
              <div className={styles.abnTableHead}>
                <span className={`${styles.abnSymbolCell} ${styles.abnHeadCell}`}>代码</span>
                <span className={`${styles.abnNameCell} ${styles.abnHeadCell}`}>名称</span>
                <span className={`${styles.abnPriceCell} ${styles.abnHeadCell}`}>现价</span>
                <span className={`${styles.abnChangeCell} ${styles.abnHeadCell}`}>涨跌幅</span>
                <span className={`${styles.abnDirectionCell} ${styles.abnHeadCell}`}>方向</span>
                <span className={`${styles.abnDeviationCell} ${styles.abnHeadCell}`}>
                  累计偏离
                </span>
                <span className={`${styles.abnTriggerCell} ${styles.abnHeadCell}`}>触发条件</span>
                <span className={`${styles.abnDetectCell} ${styles.abnHeadCell}`}>
                  进入异动时间
                </span>
                <span className={`${styles.abnReleaseCell} ${styles.abnHeadCell}`}>
                  解除异动时间
                </span>
                <span className={`${styles.abnSuspendCell} ${styles.abnHeadCell}`}>停牌核查</span>
                <span className={`${styles.abnActionCell} ${styles.abnHeadCell}`}>公告</span>
              </div>
              {visible.map((row, index) => (
                <AbnormalRow
                  key={`${keyOf(row)}-${index}`}
                  row={row}
                  onOpen={() => setOpenKey(keyOf(row))}
                />
              ))}
            </div>
          </div>
        )}
      </Section>

      {/* ===== ③ 异动公告弹层 ===== */}
      {selected ? (
        <AnnouncementLayer row={selected} onClose={() => setOpenKey("")} />
      ) : null}
    </>
  );
};

/**
 * 「异动预告」区块（页签**最顶部**：预告是"即将发生"的信息，优先级高于已异动名单）。
 *
 * 展示规则（需求原文）：
 *   · 只显示「离触发 ≤ 5 个百分点」的标的，**已异动**的保留但排在最后；
 *   · 排序 = 离触发由近到远（两个方向取较小者）；
 *   · 拥堵分档 = < 1% 「临近」/ 1–3% 「接近」/ 其余「—」；
 *   · 空态一行：「当前没有临近异动的股票」。
 *
 * 数据**全部**来自快照（`abnormalForecast`），本组件不推算任何距离；
 * 唯一"算"的东西是展示用的阈值分档与排序。
 */
const AbnormalForecastSection = ({ view }: { view: RegulationAbnormalForecastView }) => {
  const rows: RegulationAbnormalForecastRow[] = view.rows || [];
  const ready = view.ready === true;
  const built = buildForecastEntries(rows);

  let nearCount = 0;
  let abnormalCount = 0;
  for (let index = 0; index < built.entries.length; index++) {
    if (built.entries[index].state === "abnormal") {
      abnormalCount += 1;
    } else {
      nearCount += 1;
    }
  }

  let extra = "暂无数据";
  if (ready) {
    extra = `临近 ${formatInteger(nearCount)} 只 · 已异动 ${formatInteger(abnormalCount)} 只`;
    if (built.noData > 0) {
      extra = `${extra} · 数据不足 ${formatInteger(built.noData)} 只`;
    }
  }

  const notReadyText = view.failureReason
    ? `异动预告读取失败：${view.failureReason}`
    : "异动预告尚未接入：主模组还未下发「再涨 / 再跌多少触发」这组数据（本页签只做只读展示，不会自行推算）。";

  const empty = !ready || built.entries.length === 0;

  return (
    <Section
      title="异动预告（再涨/再跌多少将触发）"
      extra={extra}
      center={empty}
    >
      {!ready ? (
        <EmptyHint text={notReadyText} />
      ) : built.entries.length === 0 ? (
        <EmptyHint text="当前没有临近异动的股票" />
      ) : (
        <div className={styles.abnFcTableWrap}>
          <div className={styles.abnFcTableInner}>
            <div className={styles.abnTableHead}>
              <span className={`${styles.abnSymbolCell} ${styles.abnHeadCell}`}>代码</span>
              <span className={`${styles.abnNameCell} ${styles.abnHeadCell}`}>名称</span>
              <span className={`${styles.abnPriceCell} ${styles.abnHeadCell}`}>现价</span>
              <span className={`${styles.abnChangeCell} ${styles.abnHeadCell}`}>涨跌幅</span>
              <span className={`${styles.abnFcUpCell} ${styles.abnHeadCell}`}>
                再涨 ⇒ 上涨异动
              </span>
              <span className={`${styles.abnFcDownCell} ${styles.abnHeadCell}`}>
                再跌 ⇒ 下跌异动
              </span>
              <span className={`${styles.abnTriggerCell} ${styles.abnHeadCell}`}>触发类型</span>
              <span className={`${styles.abnFcNearCell} ${styles.abnHeadCell}`}>拥堵程度</span>
              <span className={`${styles.abnFcStateCell} ${styles.abnHeadCell}`}>状态</span>
            </div>
            {built.entries.map((entry, index) => (
              <ForecastRow key={`fc-${forecastCodeOf(entry.row)}-${index}`} entry={entry} />
            ))}
          </div>
        </div>
      )}

      {/* 与「控异动」的呼应：说明这是**可以利用**的机制，而不是纯展示。
          文案用既有 .noteText（小字 + 次文字色），不新增排版样式。 */}
      <div className={styles.noteText}>
        「市民与机构会在临近异动时避让：再涨/再跌不足 3% 时，它们的买卖意愿会明显下降。
        玩家可以用大单把股票顶到异动，触发后该股机构与市民将被锁定 10 日无法卖出。」
      </div>
    </Section>
  );
};

/** 一行预告（不可点：预告没有公告，点了会让人误以为坏了）。 */
const ForecastRow = ({ entry }: { entry: ForecastEntry }) => {
  const row = entry.row;
  const change = safeNumber(row.changePercent);
  const changeClass = change > 0 ? styles.up : change < 0 ? styles.down : "";

  const up = safeNumber(row.percentToUpTrigger);
  const down = safeNumber(row.percentToDownTrigger);
  const congestion = congestionLabel(entry);
  // 口径：5 日窗口 ⇒ 距离是"离**严重**异动（±60%）还差多少"，3 日 ⇒ 一般异动（±20%）。
  const severe = forecastIsSevere(row);

  let stateClass = styles.abnFcStateNormal;
  if (entry.state === "abnormal") {
    stateClass = styles.abnFcStateAbnormal;
  } else if (entry.state === "nodata") {
    stateClass = styles.abnFcStateNoData;
  }

  const distanceCell = (value: number, prefix: string, suffix: string) => {
    if (entry.state === "abnormal") {
      return <span className={styles.abnFcTriggered}>已触发</span>;
    }

    if (entry.state === "nodata") {
      return <span className={styles.abnFcStateNoData}>—</span>;
    }

    return (
      <>
        {prefix}
        <span className={styles.abnFcDistanceValue}>{formatPercentPlain(value)}</span>
        {` ⇒ ${suffix}`}
      </>
    );
  };

  return (
    <div className={styles.abnFcRow}>
      <span className={`${styles.abnSymbolCell} ${styles.cellStrong}`}>
        {row.symbol || row.assetId || "—"}
      </span>
      <span className={styles.abnNameCell}>{row.name || "—"}</span>
      <span className={styles.abnPriceCell}>{formatMoney(row.price)}</span>
      <span className={`${styles.abnChangeCell} ${changeClass}`}>
        {formatPercent(row.changePercent)}
      </span>
      <span className={styles.abnFcUpCell}>{distanceCell(up, "再涨 ", severe ? "严重异动" : "上涨异动")}</span>
      <span className={styles.abnFcDownCell}>{distanceCell(down, "再跌 ", severe ? "严重异动" : "下跌异动")}</span>
      <span className={styles.abnTriggerCell}>{forecastTriggerText(row)}</span>
      <span className={styles.abnFcNearCell}>
        {congestion === "—" ? (
          <span className={styles.abnFcCongestionNone}>—</span>
        ) : (
          <span
            className={`${styles.abnTag} ${
              congestion === "临近" ? styles.abnFcNear : styles.abnFcClose
            }`}
          >
            {congestion}
          </span>
        )}
      </span>
      <span className={styles.abnFcStateCell}>
        <span className={stateClass}>{forecastStateLabel(entry.state)}</span>
      </span>
    </div>
  );
};

/** 一行异动记录（整行可点 ⇒ 打开该股的异动公告）。 */
const AbnormalRow = ({ row, onOpen }: { row: RegulationAbnormalMove; onOpen: () => void }) => {  const change = safeNumber(row.changePercent);
  const changeClass = change > 0 ? styles.up : change < 0 ? styles.down : "";

  const deviation = safeNumber(row.cumulativeDeviationPercent);
  const deviationClass = deviation > 0 ? styles.up : deviation < 0 ? styles.down : "";

  return (
    <div
      className={
        row.released ? `${styles.abnTableRow} ${styles.abnTableRowDone}` : styles.abnTableRow
      }
      onClick={onOpen}
      title="点击查看异动公告"
    >
      <span className={`${styles.abnSymbolCell} ${styles.cellStrong}`}>
        {row.symbol || row.assetId || "—"}
      </span>
      <span className={styles.abnNameCell}>{row.name || "—"}</span>
      <span className={styles.abnPriceCell}>{formatMoney(row.price)}</span>
      <span className={`${styles.abnChangeCell} ${changeClass}`}>
        {formatPercent(row.changePercent)}
      </span>
      <span className={styles.abnDirectionCell}>
        <span className={`${styles.abnTag} ${directionTagClass(row)}`}>{directionText(row)}</span>
      </span>
      <span className={`${styles.abnDeviationCell} ${deviationClass}`}>
        {formatPercent(row.cumulativeDeviationPercent)}
      </span>
      <span className={styles.abnTriggerCell}>
        {row.severity === "severe" ? (
          <span className={`${styles.abnTag} ${styles.abnSevereTag}`}>
            {triggerLabel(row)}
          </span>
        ) : (
          triggerLabel(row)
        )}
      </span>
      <span className={styles.abnDetectCell}>
        {row.detectedDay >= 0 ? formatDay(row.detectedDay) : "—"}
      </span>
      <span className={styles.abnReleaseCell}>{releaseText(row)}</span>
      <span className={styles.abnSuspendCell}>
        <span
          className={`${styles.abnTag} ${
            row.suspended ? styles.abnSuspendOn : styles.abnSuspendOff
          }`}
        >
          {row.suspended ? "已停牌" : "否"}
        </span>
      </span>
      <span className={styles.abnActionCell}>
        <MiniButton label="异动公告" onClick={onOpen} />
      </span>
    </div>
  );
};

/**
 * 异动公告弹层。
 *
 * 为什么 portal 到 `document.body`：表格是 `overflow:auto` 的滚动容器，
 * 弹层若留在表格里会被裁剪。body 上只有本面板用过的 fixed 定位（已在游戏内验证），
 * 因此这里用 fixed + 居中，并且**关闭入口有四个**：右上角 ✕、底部「关闭」、`Esc`、
 * 点遮罩空白处 —— 不存在"遮住按钮点不到"的可能。
 */
const AnnouncementLayer = ({
  row,
  onClose,
}: {
  row: RegulationAbnormalMove;
  onClose: () => void;
}) => {
  const paragraphs = announcementParagraphs(row);
  const generatedTitle = (row.announcementTitle || "").trim().length === 0;

  const layer = (
    <div className={styles.abnModalOverlay} onClick={onClose}>
      <div className={styles.abnModalCard} onClick={(event) => event.stopPropagation()}>
        <div className={styles.abnModalHead}>
          <span className={styles.abnModalTitle}>{announcementTitle(row)}</span>
          <button className={styles.abnModalClose} onClick={onClose} title="关闭公告">
            ✕
          </button>
        </div>

        <div className={styles.abnModalMeta}>
          <span>{`代码 ${row.symbol || row.assetId || "—"}`}</span>
          <span>{`名称 ${row.name || "—"}`}</span>
          <span className={directionTagClass(row)}>{directionText(row)}</span>
          <span>{`触发条件 ${triggerLabel(row)}`}</span>
          <span className={row.suspended ? styles.abnSuspendOn : ""}>
            {row.suspended ? "停牌核查中" : "正常交易"}
          </span>
          <span>{`进入异动 ${row.detectedDay >= 0 ? formatDay(row.detectedDay) : "—"}`}</span>
        </div>

        <div className={styles.abnModalBody}>
          {paragraphs.map((paragraph, index) => (
            <div className={styles.abnModalParagraph} key={`abn-p-${index}`}>
              {paragraph}
            </div>
          ))}
          {generatedTitle ? (
            <div className={styles.abnModalFootNote}>
              本条公告由异动监管快照的真实字段即时生成（主模组未下发公告正文）。
            </div>
          ) : null}
        </div>

        <div className={styles.abnModalFoot}>
          <button className={styles.abnModalButton} onClick={onClose}>
            关闭
          </button>
        </div>
      </div>
    </div>
  );

  try {
    return createPortal(layer, document.body);
  } catch (error) {
    console.log("[ExchangeExtension] announcement portal failed: " + error);
    return layer;
  }
};
