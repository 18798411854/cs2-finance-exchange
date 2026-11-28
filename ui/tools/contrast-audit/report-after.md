# 对比度审计（WCAG 2.1 AA） · after

生成时间：2026-10-27T15:53:03.068Z

判据：正文（<18pt / <14pt 粗体）≥ 4.5:1；大字号（≥18pt 或 ≥14pt 粗体）≥ 3:1；非文本（边框/图标/滑轨/图表线）≥ 3:1。
数据来源：四个工程各自构建产物在无头 Chromium（1920×1080）中的 **计算样式**，背景为**所有祖先背景层逐层合成**后的实际色（rgba 叠加已还原）。

| 工程 | 场景数 | 采样元素 | 文字配对 | 不达标配对 | 未渲染声明 | 未渲染不达标 | 非文本不达标 |
|---|---|---|---|---|---|---|---|
| 主模组 FinanceExchange | 11 | 6191 | 142 | 0 | 1 | 0 | 22 |
| 监管 ExchangeExtension | 1 | 260 | 46 | 0 | 6 | 0 | 6 |
| 灾害 NaturalDisaster | 1 | 133 | 23 | 0 | 2 | 0 | 10 |
| 市民 CitizenFinance | 1 | 91 | 9 | 0 | 0 | 0 | 3 |

## 主模组 FinanceExchange — ui\src\exchange\styles.css

大面积面板底色（实测，非文本判定基准）：#14181c · #1a1f24 · #262c33 · #20272b · #20262c

**文字配对：全部达标。**

**非文本不达标（22 组，按对比度升序）**

| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |
|---|---|---|---|---|---|---|---|
| 1 | 1.04 | border | 装饰 | `assetItem assetItemActive` | #262c33 | #1e293a | 11 |
| 2 | 1.06 | surface | 装饰 | `` | #0d1215 | #14181c | 11 |
| 3 | 1.07 | surface | 功能 | `topBar` | #1a1f24 | #14181c | 89 |
| 4 | 1.07 | surface | 功能 | `kindSwitch` | #14181c | #1a1f24 | 55 |
| 5 | 1.11 | surface | 装饰 | `panel` | #14181c | #090b0d | 12 |
| 6 | 1.17 | surface | 功能 | `scrollTrack` | #20262c | #14181c | 44 |
| 7 | 1.18 | border | 功能 | `topBar` | #262c33 | #1a1f24 | 145 |
| 8 | 1.18 | surface | 功能 | `metricsGrid` | #262c33 | #1a1f24 | 23 |
| 9 | 1.18 | surface | 装饰 | `metricCell` | #1a1f24 | #262c33 | 198 |
| 10 | 1.19 | border | 装饰 | `submitButton submitButtonDisabled` | #2b3439 | #20272b | 11 |
| 11 | 1.2 | border | 功能 | `dragTrack` | #4a5663 | #3f4a57 | 26 |
| 12 | 1.27 | border | 功能 | `scrollBar` | #262c33 | #14181c | 242 |
| 13 | 1.27 | surface | 功能 | `distTrack` | #262c33 | #14181c | 138 |
| 14 | 1.32 | border | 装饰 | `closeButton` | #4a2b2b | #1a1f24 | 12 |
| 15 | 1.42 | border | 装饰 | `closeRow closeCell` | #4a2b2b | #14181c | 25 |
| 16 | 1.48 | border | 装饰 | `` | #2b3439 | #0d1215 | 11 |
| 17 | 1.52 | border | 装饰 | `settlementCountdown settlementCountdownWarn` | #4a3a22 | #1a1f24 | 1 |
| 18 | 1.84 | surface | 功能 | `dragTrack` | #3f4a57 | #1a1f24 | 22 |
| 19 | 1.98 | surface | 功能 | `dragTrack` | #3f4a57 | #14181c | 4 |
| 20 | 2.01 | surface | 功能 | `scrollThumb` | #4a5560 | #20262c | 44 |
| 21 | 2.26 | border | 装饰 | `bankStatus bankStatusOk` | #2f5a3f | #14181c | 2 |
| 22 | 2.42 | surface | 功能 | `dragFill` | #3d7eff | #3f4a57 | 26 |

最接近阈值的达标配对（余量最小）：

| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |
|---|---|---|---|---|
| 3.73 | 3 | `topBarMark` | #ffffff | #3d7eff |
| 3.73 | 3 | `upgradeButton` | #ffffff | #3d7eff |
| 3.73 | 3 | `eventTrigger eventTriggerDisabled` | #ffffff | #3d7eff |
| 4.56 | 4.5 | `indexNote` | #7d8794 | #1a1f24 |
| 4.56 | 4.5 | `liqNote` | #7d8794 | #1a1f24 |
| 4.56 | 4.5 | `periodNote` | #7d8794 | #1a1f24 |
| 4.56 | 4.5 | `previewHint` | #7d8794 | #1a1f24 |
| 4.56 | 4.5 | `impactNote` | #7d8794 | #1a1f24 |

## 监管 ExchangeExtension — subprojects\ExchangeExtension\ui\src\extension\styles.css

大面积面板底色（实测，非文本判定基准）：#14181c · #1a1f24

**文字配对：全部达标。**

**非文本不达标（6 组，按对比度升序）**

| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |
|---|---|---|---|---|---|---|---|
| 1 | 1.07 | surface | 功能 | `topBar` | #1a1f24 | #14181c | 12 |
| 2 | 1.07 | surface | 功能 | `circuitBar` | #14181c | #1a1f24 | 1 |
| 3 | 1.18 | border | 功能 | `topBar` | #262c33 | #1a1f24 | 30 |
| 4 | 1.27 | border | 装饰 | `bankTierRow bankTierHead` | #262c33 | #14181c | 5 |
| 5 | 1.32 | border | 装饰 | `circuitBanner` | #4a2b2b | #1a1f24 | 1 |
| 6 | 1.42 | border | 功能 | `circuitBar` | #4a2b2b | #14181c | 1 |

最接近阈值的达标配对（余量最小）：

| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |
|---|---|---|---|---|
| 3.73 | 3 | `badge` | #ffffff | #3d7eff |
| 4.56 | 4.5 | `cardExtra` | #7d8794 | #1a1f24 |
| 4.56 | 4.5 | `cellAction th` | #7d8794 | #1a1f24 |
| 4.56 | 4.5 | `stepperHint` | #7d8794 | #1a1f24 |
| 4.56 | 4.5 | `actionButton actionButtonMuted` | #7d8794 | #1a1f24 |
| 4.56 | 4.5 | `emptyHint` | #7d8794 | #1a1f24 |
| 4.9 | 4.5 | `blockSub` | #7d8794 | #14181c |
| 4.9 | 4.5 | `bankTierName` | #7d8794 | #14181c |

## 灾害 NaturalDisaster — subprojects\NaturalDisaster\ui\src\naturaldisaster\styles.css

大面积面板底色（实测，非文本判定基准）：#14181c · #1a1f24 · #262c33

**文字配对：全部达标。**

**非文本不达标（10 组，按对比度升序）**

| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |
|---|---|---|---|---|---|---|---|
| 1 | 1.02 | border | 装饰 | `tabButton tabButtonActive` | #6b7480 | #366fe0 | 2 |
| 2 | 1.07 | surface | 装饰 | `card` | #1a1f24 | #14181c | 5 |
| 3 | 1.18 | border | 装饰 | `row` | #262c33 | #1a1f24 | 1 |
| 4 | 1.27 | border | 装饰 | `panel` | #262c33 | #14181c | 4 |
| 5 | 1.27 | surface | 功能 | `scrollTrack` | #262c33 | #14181c | 1 |
| 6 | 1.34 | surface | 装饰 | `` | #2a3038 | #14181c | 1 |
| 7 | 1.34 | surface | 装饰 | `panel` | #14181c | #2a3038 | 1 |
| 8 | 1.52 | border | 装饰 | `badge badgeWarn` | #4a3a22 | #1a1f24 | 2 |
| 9 | 1.85 | surface | 功能 | `scrollThumb` | #4a5560 | #262c33 | 1 |
| 10 | 2.1 | border | 装饰 | `badge badgeGood` | #2f5a3f | #1a1f24 | 18 |

最接近阈值的达标配对（余量最小）：

| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |
|---|---|---|---|---|
| 4.66 | 4.5 | `tabButton tabButtonActive` | #ffffff | #366fe0 |
| 4.66 | 4.5 | `choiceButton choiceButtonActive` | #ffffff | #366fe0 |
| 4.66 | 4.5 | `miniButton` | #ffffff | #366fe0 |
| 4.9 | 4.5 | `scrollArrow` | #7d8794 | #14181c |
| 5.4 | 4.5 | `badge badgeNeutral` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `cardExtra` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `rowHint` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `kindMeta` | #8b949e | #1a1f24 |

## 市民 CitizenFinance — citizen-ui\src\citizen\styles.css

大面积面板底色（实测，非文本判定基准）：#14181c · #262c33 · #1a1f24

**文字配对：全部达标。**

**非文本不达标（3 组，按对比度升序）**

| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |
|---|---|---|---|---|---|---|---|
| 1 | 1.18 | surface | 装饰 | `balanceStat` | #1a1f24 | #262c33 | 6 |
| 2 | 1.27 | border | 装饰 | `panel` | #262c33 | #14181c | 15 |
| 3 | 1.27 | surface | 功能 | `awarenessTrack` | #262c33 | #14181c | 2 |

最接近阈值的达标配对（余量最小）：

| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |
|---|---|---|---|---|
| 3.73 | 3 | `avatar` | #ffffff | #3d7eff |
| 4.9 | 4.5 | `` | #7d8794 | #14181c |
| 5.4 | 4.5 | `` | #8b949e | #1a1f24 |
| 5.4 | 3 | `negative` | #2fa84f | #1a1f24 |
| 5.52 | 3 | `positive` | #f7646a | #1a1f24 |
| 5.8 | 4.5 | `` | #8b949e | #14181c |
| 5.93 | 3 | `positive` | #f7646a | #14181c |
| 14.64 | 4.5 | `` | #e6e9ec | #14181c |

## 汇总

- 文字配对不达标合计：**0** 组

- 非文本不达标合计：**41** 组
