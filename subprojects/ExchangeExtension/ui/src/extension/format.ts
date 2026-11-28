/**
 * 数值格式化：**全部手写**，不使用 toLocaleString / Intl。
 *
 * 主模组实测：cohtml 的 JS 引擎不支持带 options 的 toLocaleString，
 * 会退化成 toString()，价格直接显示成 45.97733997885384。
 * 因此定长小数 + 千分位必须自己算。
 *
 * 另外所有入口都做 Number.isFinite 兜底，界面上**不允许出现 NaN**。
 *
 * 收敛说明（v0.4.x UI 合并 T1）：纯数值部分（货币符号 / 千分位 / 金额 / 带符号数 /
 * 百分比 / 整数）已统一到 `shared/format`，本文件只保留**监管专属**的展示逻辑
 * （着色类名、政策方向、通胀等级、进度条百分比）。对外导出名保持不变，
 * 因此各页签的调用点无需改动。
 */

import {
  CURRENCY_SYMBOL as SHARED_CURRENCY_SYMBOL,
  formatFixed,
  formatInteger as sharedFormatInteger,
  formatMoney as sharedFormatMoney,
  formatMoneySigned as sharedFormatMoneySigned,
  formatPercentFixed as sharedFormatPercentFixed,
  groupThousands as sharedGroupThousands,
  safeNumber as sharedSafeNumber,
} from "shared/format";
import styles from "./styles.css";

/**
 * 公共层的再导出（**保持本文件原有的导出名与签名**，各页签调用点零改动）：
 * `groupThousands` / `safeNumber` / `CURRENCY_SYMBOL` 纯工具；
 * `formatMoney` = `$1,234.56`（负数 `-$1,234.56`）；
 * `formatMoneySigned` = `+$1,234.56` / `-$1,234.56`；
 * `formatNumber` / `formatSigned` / `formatPercent` / `formatPercentPlain` / `formatInteger`。
 */

/**
 * **货币标识的单一事实来源（界面侧）**（契约 §十三 v1.7）。
 *
 * ⚠️ 该常量必须与 C# 侧 `ExchangeExtension.Domain.Currency.Symbol` **完全一致**，
 * 由 `tools\verify-contract.cmd` 强制校验（不一致直接 FAIL）—— 这就是"收敛到单一来源"。
 * 定义在 `shared/format`，这里只是再次导出。
 */
export const CURRENCY_SYMBOL = SHARED_CURRENCY_SYMBOL;

/** 手写千分位（公共层再导出）。 */
export const groupThousands = sharedGroupThousands;

/** 非有限值回退成 0（公共层再导出）。 */
export const safeNumber = sharedSafeNumber;

/** 金额：`$1,234.56`；负数 `-$1,234.56`（前缀、无空格）。 */
export const formatMoney = sharedFormatMoney;

/** 带方向的金额：`+$1,234.56` / `-$1,234.56`。 */
export const formatMoneySigned = sharedFormatMoneySigned;

/** 恰好两位小数 + 千分位。 */
export const formatNumber = (value: number | undefined | null) => formatFixed(value, 2);

/**
 * 带符号的两位小数 + 千分位（**监管的既有输出**：强制给符号 + 有千分位）。
 * 与公共层的 `formatSignedPlain` 不同：后者不带千分位（主模组 / 市民金融的既有输出），
 * 因此这里用共享原语拼装、保持监管面板的文案不变。
 */
export const formatSigned = (value: number | undefined | null) => {
  const safe = sharedSafeNumber(value);
  return `${safe >= 0 ? "+" : "-"}${formatFixed(Math.abs(safe), 2)}`;
};

/**
 * 带符号百分比（两位小数）。同理：监管版对非有限值也带符号
 * （`safeNumber` 之后 `>= 0` ⇒ 正号），保持既有输出。
 */
export const formatPercent = (value: number | undefined | null) => {
  const safe = sharedSafeNumber(value);
  return `${safe >= 0 ? "+" : "-"}${Math.abs(safe).toFixed(2)}%`;
};

/** 无符号百分比（两位小数），用于税率 / 涨跌停幅度这类恒正量。 */
export const formatPercentPlain = (value: number | undefined | null) =>
  sharedFormatPercentFixed(value);

/** 整数计数：保持整数，绝不出小数。 */
export const formatInteger = sharedFormatInteger;

/** 倍数（杠杆上限）。 */
export const formatMultiple = (value: number | undefined | null) =>
  `${safeNumber(value).toFixed(2)}x`;

/**
 * 游戏日。契约里 dayIndex 是 double，但语义是整数天：
 * 先取整再分组，保证界面上不出现「第 12.00 天」。
 */
export const formatDay = (value: number | undefined | null) =>
  dayText(safeNumber(value));

const dayText = (day: number) => `第 ${formatInteger(day)} 天`;

/** 进度的百分比（用于剩余天数进度条宽度）。 */
export const progressPercent = (remaining: number, total: number) => {
  const safeTotal = safeNumber(total);
  if (safeTotal <= 0) {
    return 0;
  }

  const ratio = safeNumber(remaining) / safeTotal;
  if (ratio <= 0) {
    return 0;
  }

  if (ratio >= 1) {
    return 100;
  }

  return Math.round(ratio * 100);
};

/** 0..100 的压力条宽度。 */
export const clampPercent = (value: number | undefined | null) => {
  const safe = safeNumber(value);
  if (safe <= 0) {
    return 0;
  }

  if (safe >= 100) {
    return 100;
  }

  return Math.round(safe);
};

/** 涨红跌绿：与全局约定一致（中国市场习惯）。 */
export const toneClass = (value: number | undefined | null) => {
  const safe = safeNumber(value);
  if (Math.abs(safe) < 0.0001) {
    return "";
  }

  return safe > 0 ? styles.up : styles.down;
};

/**
 * 政策方向着色：宽松 = 红、收紧 = 绿（与涨跌语义一致：宽松推涨、收紧压跌）。
 */
export const directionClass = (direction: string | undefined) => {
  const safe = typeof direction === "string" ? direction : "";
  if (safe === "loose" || safe === "宽松") {
    return styles.directionLoose;
  }

  if (safe === "tight" || safe === "收紧") {
    return styles.directionTight;
  }

  return styles.directionNeutral;
};

export const directionLabel = (direction: string | undefined) => {
  const safe = typeof direction === "string" ? direction : "";
  if (safe === "loose" || safe === "宽松") {
    return "宽松";
  }

  if (safe === "tight" || safe === "收紧") {
    return "收紧";
  }

  return "中性";
};

/**
 * 通胀等级着色。阈值取自契约 §5：<110 温和 / <150 偏高 / <220 严重 / 否则 恶性。
 * 优先用快照给的已本地化 level 文案，拿不到再按 index 推导，保证永远有字。
 */
export const levelText = (level: string | undefined, index: number) => {
  if (typeof level === "string" && level.length > 0) {
    return level;
  }

  const safeIndex = safeNumber(index);
  if (safeIndex < 110) {
    return "温和";
  }

  if (safeIndex < 150) {
    return "偏高";
  }

  if (safeIndex < 220) {
    return "严重";
  }

  return "恶性";
};

export const levelClass = (index: number | undefined) => {
  const safeIndex = safeNumber(index);
  if (safeIndex < 110) {
    return styles.levelMild;
  }

  if (safeIndex < 150) {
    return styles.levelHigh;
  }

  if (safeIndex < 220) {
    return styles.levelSevere;
  }

  return styles.levelMalignant;
};
