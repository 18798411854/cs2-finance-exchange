import { ReactNode } from "react";

import styles from "naturaldisaster/styles.css";

/**
 * 共享小控件。
 *
 * 硬性约束（docs\PLAYBOOK.md 第二节）：
 *  - **绝不使用 `<input type="range">`**：cohtml 下拖不动且不报错，触发器根本不会被调用。
 *    所有数值调节一律用 `−` / `+` 步进按钮 + 快捷预设按钮。
 *  - **绝不使用 `<select>` / `<option>`**：react-dom 会读 DOM 的 options 集合，
 *    cohtml 没有该集合 ⇒ `undefined.length` ⇒ **整个面板渲染崩溃**。
 *    "多选一"一律用按钮行（`.pickList` + `.pickRow`）。
 *  - 不使用 CSS Grid / inline-block / order / align-self / :disabled / font: 简写 /
 *    min()|max()|clamp() / word-break / font-size:inherit。
 *    全部 Flexbox + 明确 px 或 %。
 */

/** 卡片区块。 */
export const Section = ({
  title,
  extra,
  children,
}: {
  title: string;
  extra?: ReactNode;
  children: ReactNode;
}) => (
  <section className={styles.card}>
    <div className={styles.cardHead}>
      <span className={styles.cardTitle}>{title}</span>
      {extra ? <span className={styles.cardExtra}>{extra}</span> : null}
    </div>
    {children}
  </section>
);

/** 徽章（真实 / 模拟 / 可用 / 未探测 …）。 */
export const Badge = ({
  text,
  tone,
}: {
  text: string;
  tone?: "good" | "warn" | "bad" | "neutral" | "simulated";
}) => {
  const toneClass =
    tone === "good"
      ? styles.badgeGood
      : tone === "warn"
        ? styles.badgeWarn
        : tone === "bad"
          ? styles.badgeBad
          : tone === "simulated"
            ? styles.badgeSimulated
            : styles.badgeNeutral;
  return <span className={`${styles.badge} ${toneClass}`}>{text}</span>;
};

/** 一行紧凑按钮（表格行内的操作）。 */
export const MiniButton = ({
  label,
  muted,
  onClick,
}: {
  label: string;
  muted?: boolean;
  onClick: () => void;
}) => (
  <button
    className={`${styles.miniButton} ${muted ? styles.miniButtonMuted : ""}`}
    onClick={onClick}
  >
    {label}
  </button>
);

/**
 * 布尔开关：两个按钮（**不用 checkbox / :disabled**，cohtml 下更可靠、状态更可见）。
 */
export const ToggleRow = ({
  label,
  hint,
  value,
  onLabel,
  offLabel,
  onChange,
}: {
  label: string;
  hint?: string;
  value: boolean;
  onLabel: string;
  offLabel: string;
  onChange: (next: boolean) => void;
}) => (
  <div className={styles.row}>
    <div className={styles.rowMain}>
      <span className={styles.rowLabel}>{label}</span>
      {hint ? <span className={styles.rowHint}>{hint}</span> : null}
    </div>
    <div className={styles.binaryRow}>
      <button
        className={`${styles.binaryButton} ${value ? styles.binaryButtonOn : ""}`}
        onClick={() => onChange(true)}
      >
        {onLabel}
      </button>
      <button
        className={`${styles.binaryButton} ${!value ? styles.binaryButtonOn : ""}`}
        onClick={() => onChange(false)}
      >
        {offLabel}
      </button>
    </div>
  </div>
);

/** 多选一（按钮行，替代 `<select>`）。 */
export const ChoiceRow = <T extends number | string>({
  label,
  hint,
  value,
  options,
  onChange,
}: {
  label: string;
  hint?: string;
  value: T;
  options: { value: T; label: string }[];
  onChange: (next: T) => void;
}) => (
  <div className={styles.row}>
    <div className={styles.rowMain}>
      <span className={styles.rowLabel}>{label}</span>
      {hint ? <span className={styles.rowHint}>{hint}</span> : null}
    </div>
    <div className={styles.choiceRow}>
      {options.map((option) => (
        <button
          key={String(option.value)}
          className={`${styles.choiceButton} ${
            option.value === value ? styles.choiceButtonActive : ""
          }`}
          onClick={() => onChange(option.value)}
        >
          {option.label}
        </button>
      ))}
    </div>
  </div>
);

/**
 * 数值步进器：`−` / `+` 按钮 + 快捷预设行。
 *
 * 刻意**没有**滑条：cohtml 下 `<input type="range">` 拖不动且不报错，
 * 滑条触发器从未被调用（主模组实测）。
 */
export const Stepper = ({
  label,
  hint,
  valueText,
  presets,
  activeValue,
  onStep,
  onSet,
}: {
  label: string;
  hint?: string;
  valueText: string;
  presets: { label: string; value: number }[];
  activeValue?: number;
  onStep: (delta: number) => void;
  onSet: (value: number) => void;
}) => (
  <div className={styles.row}>
    <div className={styles.rowMain}>
      <span className={styles.rowLabel}>{label}</span>
      {hint ? <span className={styles.rowHint}>{hint}</span> : null}
    </div>
    <div className={styles.stepperBox}>
      <div className={styles.stepperRow}>
        <button className={styles.stepButton} onClick={() => onStep(-1)}>
          −
        </button>
        <span className={styles.stepperValue}>{valueText}</span>
        <button className={styles.stepButton} onClick={() => onStep(1)}>
          +
        </button>
      </div>
      <div className={styles.presetRow}>
        {presets.map((preset) => {
          const active =
            activeValue !== undefined &&
            Number.isFinite(activeValue) &&
            Math.abs(activeValue - preset.value) < 0.0001;
          return (
            <button
              key={`${label}-${preset.label}`}
              className={`${styles.presetButton} ${
                active ? styles.presetButtonActive : ""
              }`}
              onClick={() => onSet(preset.value)}
            >
              {preset.label}
            </button>
          );
        })}
      </div>
    </div>
  </div>
);

/** 只读的键值行。 */
export const KeyValue = ({ name, value }: { name: string; value: string }) => (
  <div className={styles.kvRow}>
    <span className={styles.kvName}>{name}</span>
    <span className={styles.kvValue}>{value}</span>
  </div>
);

/** 空态提示。 */
export const EmptyHint = ({ text }: { text: string }) => (
  <div className={styles.emptyHint}>{text}</div>
);

/** 提示条（阻塞原因 / 覆盖地图设置 / 主模组未连接）。 */
export const Banner = ({
  text,
  tone,
}: {
  text: string;
  tone: "warn" | "bad" | "info";
}) => {
  const toneClass =
    tone === "bad" ? styles.bannerBad : tone === "warn" ? styles.bannerWarn : styles.bannerInfo;
  return <div className={`${styles.banner} ${toneClass}`}>{text}</div>;
};
