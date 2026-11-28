/**
 * 数值格式化：**全部手写**，不使用 `toLocaleString` / `Intl`（四个模组 UI 共用）。
 *
 * 主模组实测：cohtml 的 JS 引擎不支持带 options 的 `toLocaleString`，
 * 会退化成 `toString()`，价格直接显示成 `45.97733997885384`。
 * 因此定长小数 + 千分位必须自己算。
 *
 * 收敛背景（v0.4.x UI 合并 T1）：
 * 这套格式化函数之前在四个工程里**各写了一遍**（主模组 / 市民金融内联，
 * 监管 / 灾害各一个 `format.ts`）。其中「千分位分组」的实现是逐字相同的四份，
 * `formatMoney` / 带符号金额 / 两位小数百分比也都一致，于是统一到这里。
 *
 * 行为约定（务必保持）：
 * - 所有入口都做 `Number.isFinite` 兜底，界面上**不允许出现 NaN**；
 * - 金额：前缀 `$`、符号在外、符号与数字之间**不留空格**：`$1,234.56` / `-$1,234.56`；
 * - 小数位一律 `toFixed`，不用本地化 API。
 */

/** 货币符号（**界面侧单一来源**；与 C# 侧 Currency.Symbol 保持一致）。换币种只改这一行。 */
export const CURRENCY_SYMBOL = "$";

/** 任何非有限值统一回退成 0（界面禁止 NaN）。 */
export const safeNumber = (value: number | undefined | null): number =>
  Number.isFinite(value as number) ? (value as number) : 0;

/** 手写千分位：输入必须是已经定长的小数字符串（如 "12345.60"）。 */
export const groupThousands = (fixed: string): string => {
  const negative = fixed.charAt(0) === "-";
  const body = negative ? fixed.slice(1) : fixed;
  const dot = body.indexOf(".");
  const intPart = dot >= 0 ? body.slice(0, dot) : body;
  const fracPart = dot >= 0 ? body.slice(dot) : "";

  let grouped = "";
  for (let i = 0; i < intPart.length; i++) {
    if (i > 0 && (intPart.length - i) % 3 === 0) {
      grouped += ",";
    }
    grouped += intPart.charAt(i);
  }

  return (negative ? "-" : "") + grouped + fracPart;
};

/** 金额：`$1,234.56`；负数 `-$1,234.56`（负号在货币符号之前、无空格）。 */
export const formatMoney = (value: number | undefined | null) => {
  const safe = safeNumber(value);
  return `${safe < 0 ? "-" : ""}${CURRENCY_SYMBOL}${groupThousands(Math.abs(safe).toFixed(2))}`;
};

/** 带方向的金额：`+$1,234.56` / `-$1,234.56`。 */
export const formatMoneySigned = (value: number | undefined | null) => {
  const safe = safeNumber(value);
  return `${safe >= 0 ? "+" : "-"}${CURRENCY_SYMBOL}${groupThousands(Math.abs(safe).toFixed(2))}`;
};

/**
 * **窄格金额**：≥ 1 亿 / ≥ 1 万走「亿 / 万」缩写，其余与 `formatMoney` 完全一致。
 *
 * 为什么需要它（实测，1920 档，24px 字号的 metricCell，可用宽约 130px）：
 *   · `$1,234,567,890.12` 宽 215px ⇒ 画出格子、压住右边一格（audit 报 spillText）；
 *   · `$12.35 亿`         宽 110px ⇒ 放得下。
 * 数值**没有变小**，只是换了读者习惯的计量单位（A 股看盘就是这个口径）。
 * 需要精确值的地方（下单预览、悬停提示）仍用 `formatMoney`，由 `title` 给出原值。
 */
export const formatMoneyCompact = (value: number | undefined | null) => {
  const safe = safeNumber(value);
  const magnitude = safe < 0 ? -safe : safe;
  const sign = safe < 0 ? "-" : "";

  if (magnitude >= 100000000) {
    return `${sign}${CURRENCY_SYMBOL}${(magnitude / 100000000).toFixed(2)} 亿`;
  }

  if (magnitude >= 10000) {
    return `${sign}${CURRENCY_SYMBOL}${(magnitude / 10000).toFixed(2)} 万`;
  }

  return formatMoney(safe);
};

/** 带方向的窄格金额：`+$12.35 亿` / `-$1,234.56`。 */
export const formatMoneyCompactSigned = (value: number | undefined | null) => {
  const safe = safeNumber(value);
  return `${safe >= 0 ? "+" : ""}${formatMoneyCompact(safe)}`;
};

/** 价格：恰好两位小数 + 千分位；非有限值给 `-`（不显示 NaN）。 */
export const formatPrice = (value: number | undefined | null) => {
  if (!Number.isFinite(value as number)) {
    return "-";
  }

  return groupThousands((value as number).toFixed(2));
};

/**
 * 带符号的两位小数（无单位）：`+1.50` / `-1.50`。
 * 负号由 `toFixed` 自带，因此只用 `>= 0 → "+"` 的写法（保持主模组既有输出）。
 */
export const formatSignedPlain = (value: number | undefined | null) => {
  const raw = value as number;
  return `${raw >= 0 ? "+" : ""}${safeNumber(raw).toFixed(2)}`;
};

/** 带符号百分比（两位小数）：`+1.50%` / `-1.50%`。 */
export const formatPercentSigned = (value: number | undefined | null) => {
  const raw = value as number;
  return `${raw >= 0 ? "+" : ""}${safeNumber(raw).toFixed(2)}%`;
};

/** 无符号百分比（两位小数）：`1.50%`（费率 / 税率 / 涨跌停幅度这类恒正量）。 */
export const formatPercentFixed = (value: number | undefined | null) =>
  `${safeNumber(value).toFixed(2)}%`;

/** 定长小数 + 千分位：`formatFixed(1234.5, 2)` → `1,234.50`。 */
export const formatFixed = (value: number | undefined | null, digits = 2) => {
  const safeDigits = Number.isFinite(digits) && digits > 0 ? Math.floor(digits) : 0;
  return groupThousands(safeNumber(value).toFixed(safeDigits));
};

/** 整数计数：先取整再分组，绝不出小数（`12.50` → `13`）。 */
export const formatInteger = (value: number | undefined | null) =>
  groupThousands(String(Math.round(safeNumber(value))));

/**
 * **总股本**（A 股习惯口径：`亿股` / `万股` / `股`）。
 *
 * 为什么不能复用 `formatVolume`（K / M 缩写）：玩家看盘时对股本的直觉是
 * "12.34 亿股"、"5,600 万股"，而不是 "1.23B"。口径按 A 股公告的写法：
 *   · ≥ 1 亿股（1e8）→ `X.XX 亿股`；
 *   · ≥ 1 万股（1e4）→ `X.XX 万股`；
 *   · 其余 → 整数股 + 千分位。
 * 非有限值（快照还没写出 shares 的旧版本 / 已退市标的被置 0 以外的异常）
 * 一律回退成 `-`，界面上绝不出现 NaN。
 */
export const formatShares = (value: number | undefined | null) => {
  if (!Number.isFinite(value as number)) {
    return "-";
  }

  const shares = value as number;
  const magnitude = shares < 0 ? -shares : shares;
  if (magnitude >= 100000000) {
    return `${(shares / 100000000).toFixed(2)} 亿股`;
  }

  if (magnitude >= 10000) {
    return `${(shares / 10000).toFixed(2)} 万股`;
  }

  return `${formatInteger(shares)} 股`;
};

/**
 * **窄列**版的持股数量：与 `formatShares` 同一套阈值与千分位，只是「万 / 亿」后
 * 不再带「股」字（1 万以下仍然输出 `N 股`）。
 *
 * 为什么必须区分（实测，Edge headless，1920 档，字号 19px，列宽固定 70px）：
 *   · `1.25 万股`   → 内容宽 79px ⇒ 画出格子、压到隔壁「开仓→标记」列（audit 报 spillText）；
 *   · `1.25 万`     → 70px，正好放下；
 *   · `123.46 万股` → 100px；
 *   · `8,500 股`    → 71px，仍在 70px 格子的容差内（< 1 万时必须带「股」，否则精度歧义）。
 * 所以「万 / 亿」只保留单位字、不带「股」；阈值判定**完全复用** formatShares，不另写一套。
 */
export const formatSharesCompact = (value: number | undefined | null) => {
  const text = formatShares(value);
  // 窄列里 `.00` 两个字符就是 15px（实测 19px 字号）：`125.00 万` 81px vs 列宽 70px。
  // 因此整万 / 整亿时把小数尾巴去掉（`125 万`、`99 亿`）；非整数仍保留两位，
  // 否则 `9,876.54 万` 会被显示成 `9,877 万`，精度损失比排版收益更大。
  const trimmed = text
    .replace(/(\.\d*?)0+ ?(万|亿)股$/, "$1 $2")
    .replace(/\. ?(万|亿)股$/, " $1");
  return trimmed.replace(/ (万|亿)股$/, " $1");
};
