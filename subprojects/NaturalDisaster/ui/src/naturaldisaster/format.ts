/**
 * 数值格式化。
 *
 * 硬性约束（docs\PLAYBOOK.md 第三节第 2 条）：
 * `toLocaleString(undefined, { ... })` 在 cohtml 的 JS 引擎里**不支持带 options 的调用**，
 * 会静默退化成 `toString()`，于是价格显示成 `45.97733997885384`。
 * 因此千分位一律手写，小数位一律 `toFixed`。
 *
 * 收敛说明（v0.4.x UI 合并 T1）：货币符号与千分位分组已统一到 `shared/format`。
 * 本文件保留灾害专属的**宽松签名与降级策略**（`formatNumber(value, digits)`、
 * 非法值显示 `—`、`formatDay` 用「从未」表示 -1），因此不直接换用公共层的
 * `formatFixed`，避免改变既有输出。
 */

import {
  CURRENCY_SYMBOL as SHARED_CURRENCY_SYMBOL,
  groupThousands as sharedGroupThousands,
} from "shared/format";

/**
 * 货币符号（**唯一来源**，定义在 `shared/format`）。
 *
 * 本项目所有金额都用美元符号 `$` 显示。本面板目前没有金额字段
 * （灾害只涉及百分比与计数），但常量保留并由 `tools\verify-contract.cmd`
 * 校验必须是 `$`，避免以后加金额时两处不一致。
 */
export const CURRENCY_SYMBOL = SHARED_CURRENCY_SYMBOL;

/** 把 `toFixed` 的结果加上千分位分隔符（保留原有小数部分；实现见 `shared/format`）。 */
export const groupThousands = sharedGroupThousands;

/** 数字 → 千分位字符串；非法值显示为 `—`（不显示 NaN，避免看起来像真实数据）。 */
export const formatNumber = (value: number, digits: number): string => {
  if (typeof value !== "number" || !isFinite(value)) {
    return "—";
  }
  const fixed = value.toFixed(digits < 0 ? 0 : digits);
  return groupThousands(fixed);
};

/** 整数（计数类）。 */
export const formatInteger = (value: number): string => formatNumber(value, 0);

/** 百分比（已经是百分数，不再乘 100）。 */
export const formatPercent = (value: number, digits: number): string => {
  if (typeof value !== "number" || !isFinite(value)) {
    return "—";
  }
  return value.toFixed(digits < 0 ? 0 : digits) + "%";
};

/** 金额（统一 `$`）。 */
export const formatMoney = (value: number, digits: number): string =>
  CURRENCY_SYMBOL + formatNumber(value, digits);

/** 带符号的百分比（涨跌/冲击幅度用）。 */
export const formatSignedPercent = (value: number, digits: number): string => {
  if (typeof value !== "number" || !isFinite(value)) {
    return "—";
  }
  const sign = value > 0 ? "+" : "";
  return sign + value.toFixed(digits < 0 ? 0 : digits) + "%";
};

/** 游戏日序号 → 可读文本（-1 表示从未触发）。 */
export const formatDay = (dayIndex: number): string => {
  if (typeof dayIndex !== "number" || !isFinite(dayIndex) || dayIndex < 0) {
    return "从未";
  }
  return "第 " + formatInteger(dayIndex) + " 天";
};

/** 帧数 → 秒（60 帧 ≈ 1 游戏秒）。 */
export const formatFramesAsSeconds = (frames: number): string => {
  if (typeof frames !== "number" || !isFinite(frames) || frames <= 0) {
    return "0 秒";
  }
  return formatNumber(frames / 60, 1) + " 秒";
};
