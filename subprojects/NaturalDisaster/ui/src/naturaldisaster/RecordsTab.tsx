import { useEffect, useState } from "react";

import { clearRecords } from "naturaldisaster/bindings";
import { Badge, EmptyHint, MiniButton, Section } from "naturaldisaster/Controls";
import { DisasterRecordView, DisasterSnapshot } from "naturaldisaster/types";
import { formatInteger, formatNumber, formatPercent } from "naturaldisaster/format";
import styles from "naturaldisaster/styles.css";

/**
 * 记录页：灾害公示（新 → 旧）。
 *
 * **用分页而不是滚动条**：cohtml 不支持 `::-webkit-scrollbar` / `scrollbar-width`，
 * 自绘滚动条又需要一整套拖动逻辑；分页按钮在本环境反复验证可靠，
 * 而且不会出现"内容溢出但看不见"的问题。
 */
const PAGE_SIZE = 6;

const RecordCard = ({ record }: { record: DisasterRecordView }) => (
  <div className={styles.recordCard}>
    <div className={styles.recordHead}>
      <span className={styles.recordTitle}>
        #{formatInteger(record.seq)} {record.nameZh}
      </span>
      <Badge
        text={record.simulated ? "模拟" : "真实"}
        tone={record.simulated ? "simulated" : "good"}
      />
      <Badge text={record.severityLabelZh} tone="neutral" />
      <Badge text={record.modeLabelZh} tone="neutral" />
      {record.gameSideApplied ? (
        <Badge text="已在游戏内落地" tone="good" />
      ) : (
        <Badge text="仅市场层" tone="warn" />
      )}
      {record.bridgeConnected ? null : <Badge text="主模组未连接" tone="bad" />}
    </div>

    <div className={styles.recordBody}>
      {record.timeText} · 落点 {record.originText} · 半径{" "}
      {formatNumber(record.radiusCells, 1)} 格 · 目标{" "}
      {formatInteger(record.targetsSelected)}/{formatInteger(record.targetsRequested)}
      {record.prefabName ? " · prefab " + record.prefabName : ""}
    </div>

    <div className={styles.recordBody}>
      受灾产业：{record.industriesText} · 观测摧毁 {formatInteger(record.destroyedObserved)} 处 ·
      起火 {formatInteger(record.ignitedObserved)} 处
    </div>

    <div className={styles.recordBody}>
      市场：{record.marketChannelLabelZh} · 冲击 {formatInteger(record.marketPlanCount)} 次 ·
      幅度合计 {formatPercent(record.marketMagnitude, 1)} · 目标 {record.marketTarget || "—"} ·
      事件 {record.marketEventsText} · 标的 {record.assetsText}
    </div>

    {record.gameSideNoteZh ? (
      <div className={styles.recordNote}>游戏侧：{record.gameSideNoteZh}</div>
    ) : null}

    {record.marketNoteZh ? (
      <div className={styles.recordNote}>市场侧：{record.marketNoteZh}</div>
    ) : null}
  </div>
);

export const RecordsTab = ({ snapshot }: { snapshot: DisasterSnapshot }) => {
  const records = snapshot.records || [];
  const pageCount = Math.max(1, Math.ceil(records.length / PAGE_SIZE));
  const [page, setPage] = useState<number>(0);

  // 记录会不断从头部插入：页码越界时自动收敛到最后（最旧）一页。
  useEffect(() => {
    if (page > pageCount - 1) {
      setPage(pageCount - 1);
    }
  }, [page, pageCount]);

  const safePage = Math.min(Math.max(0, page), pageCount - 1);
  const start = safePage * PAGE_SIZE;
  const visible = records.slice(start, start + PAGE_SIZE);

  return (
    <Section
      title="灾害公示记录"
      extra={formatInteger(records.length) + " 条（最多保留 60 条）"}
    >
      {records.length === 0 ? (
        <EmptyHint text="还没有记录。触发一场灾害后，这里会显示名称、时间、范围、受灾产业与市场影响。" />
      ) : (
        <>
          <div className={styles.content}>
            {visible.map((record) => (
              <RecordCard key={record.seq} record={record} />
            ))}
          </div>

          <div className={styles.pager}>
            <MiniButton
              label="较新"
              muted={safePage === 0}
              onClick={() => setPage(Math.max(0, safePage - 1))}
            />
            <span className={styles.pagerText}>
              第 {formatInteger(safePage + 1)} / {formatInteger(pageCount)} 页
            </span>
            <MiniButton
              label="较旧"
              muted={safePage >= pageCount - 1}
              onClick={() => setPage(Math.min(pageCount - 1, safePage + 1))}
            />
            <span className={styles.headerSpacer} />
            <MiniButton label="清空记录" muted onClick={() => clearRecords()} />
          </div>
        </>
      )}
    </Section>
  );
};
