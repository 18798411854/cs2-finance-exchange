import { setSeverity, triggerDisaster } from "naturaldisaster/bindings";
import { Badge, ChoiceRow, Section, MiniButton, EmptyHint } from "naturaldisaster/Controls";
import { DisasterKindView, DisasterSnapshot, SEVERITY_LABELS } from "naturaldisaster/types";
import { formatDay, formatNumber } from "naturaldisaster/format";
import styles from "naturaldisaster/styles.css";

/**
 * 灾害页：顶上选严重度，下面按族列出全部灾害，逐个可触发。
 *
 * **真实 / 模拟必须一眼可分**：真实灾害带绿色「真实」徽章，
 * 模拟灾害带紫色「模拟」徽章 + 行内说明 —— 玩家必须知道哪些效果是游戏原生的、
 * 哪些是本模组按档位"演"出来的。
 */
const FAMILY_ORDER: { id: string; label: string }[] = [
  { id: "weather", label: "气象灾害（真实 prefab）" },
  { id: "fire", label: "火灾（真实 prefab）" },
  { id: "water", label: "水患（真实 prefab，水位未模拟）" },
  { id: "ground", label: "地质灾害（模拟）" },
];

const KindCard = ({
  kind,
  severity,
  disabled,
}: {
  kind: DisasterKindView;
  severity: number;
  disabled: boolean;
}) => (
  <div className={`${styles.kindCard} ${kind.available ? "" : styles.kindUnavailable}`}>
    <div className={styles.kindHead}>
      <span className={styles.kindName}>{kind.nameZh}</span>
      <Badge
        text={kind.simulated ? "模拟" : "真实"}
        tone={kind.simulated ? "simulated" : "good"}
      />
      <Badge text={kind.familyLabelZh} tone="neutral" />
      {kind.available ? (
        <Badge text="可用" tone="good" />
      ) : (
        <Badge text="不可用" tone="bad" />
      )}
      {kind.notesWaterNotSimulated ? (
        <Badge text="水位未模拟" tone="warn" />
      ) : null}
    </div>

    <div className={styles.kindSummary}>{kind.summaryZh}</div>

    <div className={styles.kindMeta}>
      受影响产业：{kind.industriesText} · 首选板块：{kind.preferredSector} ·
      当前档位半径 {formatNumber(kind.radiusCells, 1)} 格 · 目标 {kind.targets} ·
      上次触发：{formatDay(kind.lastTriggeredDay)}
      {kind.prefabName ? " · prefab：" + kind.prefabName : ""}
    </div>

    {kind.available ? null : (
      <div className={styles.kindNote}>无法触发：{kind.unavailableReasonZh}</div>
    )}

    {kind.simulated ? (
      <div className={styles.kindNote}>
        「模拟」灾害：基础游戏没有对应 prefab，效果 = 落点半径内的建筑损伤/摧毁波 + 市场冲击。
        界面与公示记录都会标注「模拟」，不会伪造任何灾害 prefab。
      </div>
    ) : null}

    <div className={styles.kindActions}>
      {kind.available ? (
        <MiniButton
          label={
            "触发（" + severityLabel(severity) + " · 约 " + formatNumber(kind.radiusCells, 1) + " 格）"
          }
          muted={disabled}
          onClick={() => triggerDisaster(kind.id, severity)}
        />
      ) : (
        <span className={styles.kindMeta}>该灾害在当前游戏内容里不存在，按钮已隐藏。</span>
      )}
    </div>
  </div>
);

const severityLabel = (value: number): string => {
  for (let i = 0; i < SEVERITY_LABELS.length; i++) {
    if (SEVERITY_LABELS[i].value === value) {
      return SEVERITY_LABELS[i].label;
    }
  }
  return "中等";
};

export const KindsTab = ({ snapshot }: { snapshot: DisasterSnapshot }) => {
  const severity = snapshot.settings ? snapshot.settings.defaultSeverity : 2;
  const disabled = !snapshot.effectiveAllowed;

  return (
    <>
      <Section
        title="严重程度"
        extra={
          snapshot.cooldownDaysRemaining > 0
            ? "冷却中：还需 " + snapshot.cooldownDaysRemaining + " 游戏日"
            : ""
        }
      >
        <ChoiceRow
          label="默认严重度"
          hint="影响半径、波及建筑数、市场冲击幅度与持续时长都从这一档派生。改动会写入模组设置。"
          value={severity}
          options={SEVERITY_LABELS}
          onChange={(next) => setSeverity(next)}
        />
        {disabled ? (
          <EmptyHint
            text={
              snapshot.blockedReasonZh
                ? "当前不能触发：" + snapshot.blockedReasonZh
                : "当前不能触发（请检查总开关与地图设置）。"
            }
          />
        ) : null}
      </Section>

      {FAMILY_ORDER.map((family) => {
        const kinds = (snapshot.kinds || []).filter((kind) => kind.family === family.id);
        if (kinds.length === 0) {
          return null;
        }

        return (
          <Section key={family.id} title={family.label} extra={kinds.length + " 项"}>
            <div className={styles.content}>
              {kinds.map((kind) => (
                <KindCard key={kind.id} kind={kind} severity={severity} disabled={disabled} />
              ))}
            </div>
          </Section>
        );
      })}

      {snapshot.kinds && snapshot.kinds.length === 0 ? (
        <EmptyHint text="尚未载入灾害目录（进入城市后自动探测）。" />
      ) : null}
    </>
  );
};
