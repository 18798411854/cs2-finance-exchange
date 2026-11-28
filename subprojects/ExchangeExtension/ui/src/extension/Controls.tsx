import { ReactNode } from "react";

import styles from "./styles.css";

/**
 * 共享小控件。
 *
 * 硬性约束（docs\PLAYBOOK.md 第二节）：
 *  - **绝不使用 `<input type="range">`**：cohtml 下拖不动且不报错，触发器根本不会被调用。
 *    所有数值调节一律用 `−` / `+` 步进按钮 + 快捷预设按钮。
 *  - 不使用 CSS Grid / inline-block / order / align-self / :disabled / font: 简写。
 *    全部 Flexbox + 明确 px 或 %，尺寸只用 width / height / min-width / max-width。
 */

/**
 * 卡片区块。
 *
 * `fill`：**全屏版式专用**。让这张卡片吃掉内容区的剩余高度，配合内部的滚动容器
 * （`.listScroll`）使长列表在"剩余高度"里滚动，而不是固定在某个 px 高度 —— 这是
 * 消除面板底部大片空白的关键。不传 `fill` 的卡片保持 `flex: none`，永远按内容高度排版，
 * 于是同一页里"列表吃掉剩余空间"与"页脚贴底"可以共存。
 *
 * `center`：卡片内容在纵向居中（通胀页在全屏下把大号指数居中，避免顶在上沿留白）。
 */
export const Section = ({
  title,
  extra,
  fill,
  center,
  children,
}: {
  title: string;
  extra?: ReactNode;
  fill?: boolean;
  center?: boolean;
  children: ReactNode;
}) => (
  <section className={fill ? `${styles.card} ${styles.cardFill}` : styles.card}>
    <div className={styles.cardHead}>
      <span className={styles.cardTitle}>{title}</span>
      {extra ? <span className={styles.cardExtra}>{extra}</span> : null}
    </div>
    {center ? <div className={styles.cardCenter}>{children}</div> : children}
  </section>
);

/** 进度条 / 压力条：div 轨道 + div 填充，宽度用百分比。 */
export const ProgressBar = ({
  percent,
  barClassName,
}: {
  percent: number;
  barClassName?: string;
}) => (
  <div className={styles.progressTrack}>
    <div
      className={`${styles.progressFill} ${barClassName ?? ""}`}
      style={{ width: `${percent}%` }}
    />
  </div>
);

/** 一行紧凑按钮（用于表格行内的操作）。 */
export const MiniButton = ({
  label,
  muted,
  disabled,
  onClick,
}: {
  label: string;
  muted?: boolean;
  /**
   * 置灰且**不再触发**（用于"这个操作现在一定失败"的场合，例如已退市标的的借壳复活）。
   *
   * 刻意不新增 `:disabled` 样式（PLAYBOOK 禁止在 cohtml 下依赖它）：灰化复用既有的
   * `.miniButtonMuted` 色值，行为靠 `disabled` 属性保证 —— 点了不会有任何请求下发，
   * 玩家不会遇到"点了没反应"或"点了报错"。
   */
  disabled?: boolean;
  onClick: () => void;
}) => (
  <button
    className={`${styles.miniButton} ${muted || disabled ? styles.miniButtonMuted : ""}`}
    disabled={disabled === true}
    onClick={disabled === true ? undefined : onClick}
  >
    {label}
  </button>
);

/**
 * 数值步进器。
 *
 * 这里刻意**没有**滑条：cohtml 下 `<input type="range">` 拖不动，会静默失效
 * （主模组实测滑条触发器从未被调用）。所以只有：
 *   1. `−` / `+` 步进按钮（点击即下发一次触发器）
 *   2. 快捷预设按钮（一步到常用档位）
 * 所有下发值都先过一遍 clamp，避免出现负数税率或 0 倍杠杆。
 */
export const Stepper = ({
  label,
  valueText,
  hint,
  presets,
  activeValue,
  onStep,
  onSet,
}: {
  label: string;
  valueText: string;
  hint: string;
  presets: { label: string; value: number }[];
  /** 当前值：与某个预设相等时高亮该预设（让"点了没反应"这类问题一眼可见）。 */
  activeValue?: number;
  onStep: (delta: number) => void;
  onSet: (value: number) => void;
}) => (
  <div className={styles.stepper}>
    <div className={styles.stepperHead}>
      <span className={styles.stepperLabel}>{label}</span>
      <span className={styles.stepperValue}>{valueText}</span>
    </div>
    <div className={styles.stepperRow}>
      <button className={styles.stepButton} onClick={() => onStep(-1)}>
        −
      </button>
      <button className={styles.stepButton} onClick={() => onStep(1)}>
        +
      </button>
      <span className={styles.stepperHint}>{hint}</span>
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
            className={`${styles.presetButton} ${active ? styles.presetButtonActive : ""}`}
            onClick={() => onSet(preset.value)}
          >
            {preset.label}
          </button>
        );
      })}
    </div>
  </div>
);

/** 空态提示。 */
export const EmptyHint = ({ text }: { text: string }) => (
  <div className={styles.emptyHint}>{text}</div>
);
