# 对比度审计（WCAG 2.1 AA） · before

生成时间：2026-10-27T15:19:13.563Z

判据：正文（<18pt / <14pt 粗体）≥ 4.5:1；大字号（≥18pt 或 ≥14pt 粗体）≥ 3:1；非文本（边框/图标/滑轨/图表线）≥ 3:1。
数据来源：四个工程各自构建产物在无头 Chromium（1920×1080）中的 **计算样式**，背景为**所有祖先背景层逐层合成**后的实际色（rgba 叠加已还原）。

| 工程 | 场景数 | 采样元素 | 文字配对 | 不达标配对 | 未渲染声明 | 未渲染不达标 | 非文本不达标 |
|---|---|---|---|---|---|---|---|
| 主模组 FinanceExchange | 11 | 6214 | 145 | 24 | 0 | 0 | 100 |
| 监管 ExchangeExtension | 1 | 258 | 45 | 13 | 6 | 6 | 29 |
| 灾害 NaturalDisaster | 1 | 133 | 23 | 4 | 2 | 2 | 21 |
| 市民 CitizenFinance | 1 | 91 | 9 | 1 | 0 | 0 | 7 |

## 主模组 FinanceExchange — ui\src\exchange\styles.css

大面积面板底色（实测，非文本判定基准）：#14181c · #1a1f24 · #262c33 · #3f4a57 · #3d7eff · #0d1215

**不达标文字配对（24 组，按对比度升序）**

| # | 对比度 | 阈值 | 选择器（本地类名） | 文字色 | 背景色 | 字号/字重 | 内联 | 示例 |
|---|---|---|---|---|---|---|---|---|
| 1 | **2.54** | 4.5 | `(inherited)` | #5c6773 | #1e293a | 15px/700 |  | SKYH |
| 2 | **2.88** | 4.5 | `indexNote` | #5c6773 | #1a1f24 | 14px/400 |  | 拉氏指数 · 基期 1000 · 仅股票 |
| 3 | **2.88** | 4.5 | `(inherited)` | #5c6773 | #1a1f24 | 15px/700 |  | AST0 |
| 4 | **2.88** | 4.5 | `liqNote` | #5c6773 | #1a1f24 | 15px/400 |  | 维持保证金 = Σ\|开仓价×数量×乘数\|×35%，权 |
| 5 | **2.88** | 4.5 | `periodNote` | #5c6773 | #1a1f24 | 16px/400 |  | 每根 = 1 个行情 tick（最细粒度） · 显示最近 |
| 6 | **2.88** | 4.5 | `previewHint` | #5c6773 | #1a1f24 | 14px/400 |  | 其中约 35% 为永久影响，大额订单会推动行情 |
| 7 | **2.88** | 4.5 | `impactNote` | #5c6773 | #1a1f24 | 15px/400 |  | 大额买卖会推动行情：冲击与名义金额的平方根成正比，其中  |
| 8 | **3.09** | 4.5 | `scrollArrow` | #5c6773 | #14181c | 11px/400 |  | ▲ |
| 9 | **3.09** | 4.5 | `bookTag` | #5c6773 | #14181c | 16px/800 |  | ASK |
| 10 | **3.09** | 4.5 | `chartLegendNote` | #5c6773 | #14181c | 16px/400 |  | 共 40 根 · 分时（按时间桶真实重采样） |
| 11 | **3.09** | 4.5 | `blockSub` | #5c6773 | #14181c | 16px/400 |  | 市民持仓量占全部市民持仓的比例 · 合计 100% ·  |
| 12 | **3.09** | 4.5 | `(inherited)` | #5c6773 | #14181c | 15px/700 | 是 | AST0 |
| 13 | **3.09** | 4.5 | `distSub` | #5c6773 | #14181c | 15px/400 |  | 占未平仓 8.75% |
| 14 | **3.09** | 4.5 | `priceArrow` | #5c6773 | #14181c | 19px/400 |  | → |
| 15 | **3.09** | 4.5 | `feeNote` | #5c6773 | #14181c | 15px/400 |  | 与模组设置页中的数值相同，调整后立即生效并保存。 |
| 16 | **3.09** | 4.5 | `feeFixed` | #5c6773 | #14181c | 16px/700 |  | （已固定为 0） |
| 17 | **3.09** | 4.5 | `eventModeHint` | #5c6773 | #14181c | 16px/400 |  | 只由玩家手动触发：在下方选事件与目标，然后点「触发事件」 |
| 18 | **3.09** | 4.5 | `pickMeta` | #5c6773 | #14181c | 15px/700 |  | 全市场 |
| 19 | **3.09** | 4.5 | `eventHintText` | #5c6773 | #14181c | 16px/400 |  | 尚未选择事件 |
| 20 | **3.09** | 4.5 | `eventNote` | #5c6773 | #14181c | 15px/400 |  | 冲击按市值归一：幅度先换算成等值名义订单，再走与玩家下单 |
| 21 | **3.73** | 4.5 | `kindActive` | #ffffff | #3d7eff | 20px/600 |  | 股票 |
| 22 | **3.74** | 4.5 | `assetChangeCell up` | #e5484d | #1e293a | 18px/700 |  | +2.34% |
| 23 | **3.91** | 4.5 | `buyActive` | #ffffff | #e5484d | 21px/600 |  | 买入 |
| 24 | **4.24** | 4.5 | `assetChangeCell up` | #e5484d | #1a1f24 | 18px/700 |  | +2.34% |

**非文本不达标（100 组，按对比度升序）**

| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |
|---|---|---|---|---|---|---|---|
| 1 | 1 | surface | 装饰 | `panel` | #14181c | #14181c | 11 |
| 2 | 1 | surface | 功能 | `topBar` | #1a1f24 | #1a1f24 | 12 |
| 3 | 1 | surface | 装饰 | `colLeft` | #1a1f24 | #1a1f24 | 11 |
| 4 | 1 | surface | 装饰 | `selectorHead` | #1a1f24 | #1a1f24 | 11 |
| 5 | 1 | surface | 功能 | `kindSwitch` | #14181c | #14181c | 12 |
| 6 | 1 | surface | 功能 | `metricsGrid` | #262c33 | #262c33 | 22 |
| 7 | 1 | surface | 装饰 | `metricCell` | #1a1f24 | #1a1f24 | 198 |
| 8 | 1 | surface | 装饰 | `liqSection` | #1a1f24 | #1a1f24 | 11 |
| 9 | 1 | surface | 功能 | `scrollBar` | #14181c | #14181c | 44 |
| 10 | 1 | surface | 功能 | `scrollTrack` | #20262c | #20262c | 44 |
| 11 | 1 | surface | 功能 | `scrollThumb` | #4a5560 | #4a5560 | 44 |
| 12 | 1 | surface | 装饰 | `colCenter` | #14181c | #14181c | 11 |
| 13 | 1 | surface | 装饰 | `` | #0d1215 | #0d1215 | 11 |
| 14 | 1 | surface | 装饰 | `quoteBlock` | #14181c | #14181c | 11 |
| 15 | 1 | surface | 装饰 | `bookRow bookAsk` | #14181c | #14181c | 11 |
| 16 | 1 | surface | 装饰 | `bookRow bookBid` | #14181c | #14181c | 11 |
| 17 | 1 | surface | 装饰 | `bookRow` | #14181c | #14181c | 11 |
| 18 | 1 | surface | 功能 | `periodBar` | #1a1f24 | #1a1f24 | 11 |
| 19 | 1 | surface | 功能 | `legendUp` | #e5484d | #e5484d | 11 |
| 20 | 1 | surface | 功能 | `legendDown` | #2fa84f | #2fa84f | 11 |
| 21 | 1 | surface | 装饰 | `distSection` | #14181c | #14181c | 11 |
| 22 | 1 | surface | 功能 | `distTrack` | #262c33 | #262c33 | 132 |
| 23 | 1 | surface | 功能 | `distFill` | #3a4552 | #3a4552 | 132 |
| 24 | 1 | surface | 装饰 | `colRight` | #1a1f24 | #1a1f24 | 11 |
| 25 | 1 | surface | 功能 | `tabBar` | #1a1f24 | #1a1f24 | 11 |
| 26 | 1 | surface | 装饰 | `tabBody` | #14181c | #14181c | 11 |
| 27 | 1 | surface | 装饰 | `tableRow tableHead` | #1a1f24 | #1a1f24 | 3 |
| 28 | 1 | surface | 功能 | `orderBar` | #1a1f24 | #1a1f24 | 11 |
| 29 | 1 | surface | 功能 | `sideSwitch` | #14181c | #14181c | 11 |
| 30 | 1 | surface | 功能 | `dragTrack` | #3f4a57 | #3f4a57 | 26 |
| 31 | 1 | surface | 功能 | `dragFill` | #3d7eff | #3d7eff | 26 |
| 32 | 1 | surface | 功能 | `dragThumb` | #ffffff | #ffffff | 26 |
| 33 | 1 | surface | 装饰 | `orderFeedback` | #14181c | #14181c | 11 |
| 34 | 1 | surface | 功能 | `orderFeedbackDot` | #ff8b86 | #ff8b86 | 11 |
| 35 | 1 | surface | 功能 | `tableRow fillGrid tableHead` | #1a1f24 | #1a1f24 | 1 |
| 36 | 1 | surface | 功能 | `feeLine` | #14181c | #14181c | 1 |
| 37 | 1 | surface | 装饰 | `feeControl` | #14181c | #14181c | 2 |
| 38 | 1 | surface | 装饰 | `settlementCountdown settlementCountdownWarn` | #1a1f24 | #1a1f24 | 1 |
| 39 | 1 | surface | 装饰 | `settlementRow` | #14181c | #14181c | 12 |
| 40 | 1 | surface | 装饰 | `exchangePanel` | #1a1f24 | #1a1f24 | 1 |
| 41 | 1 | border | 装饰 | `upgradeButton` | #3d7eff | #3d7eff | 1 |
| 42 | 1 | surface | 功能 | `gainsTrack` | #262c33 | #262c33 | 1 |
| 43 | 1 | surface | 功能 | `gainsFill` | #3a4552 | #3a4552 | 1 |
| 44 | 1 | surface | 装饰 | `leaderCard` | #14181c | #14181c | 6 |
| 45 | 1 | surface | 装饰 | `leaderSeatRow` | #14181c | #14181c | 54 |
| 46 | 1 | surface | 装饰 | `eventRow` | #14181c | #14181c | 2 |
| 47 | 1 | surface | 装饰 | `pickRow` | #14181c | #14181c | 10 |
| 48 | 1 | border | 装饰 | `eventTrigger eventTriggerDisabled` | #3d7eff | #3d7eff | 1 |
| 49 | 1 | surface | 功能 | `factorTrack` | #262c33 | #262c33 | 6 |
| 50 | 1 | surface | 装饰 | `factorUp` | #e5484d | #e5484d | 6 |
| 51 | 1 | surface | 装饰 | `panel bankPanel` | #14181c | #14181c | 1 |
| 52 | 1 | surface | 装饰 | `` | #14181c | #14181c | 25 |
| 53 | 1 | surface | 装饰 | `` | #1a1f24 | #1a1f24 | 1 |
| 54 | 1 | surface | 装饰 | `` | #2fa84f | #2fa84f | 1 |
| 55 | 1 | surface | 装饰 | `pairItem` | #1a1f24 | #1a1f24 | 24 |
| 56 | 1 | surface | 功能 | `pairItemWide loanRateBar` | #1a1f24 | #1a1f24 | 1 |
| 57 | 1 | surface | 功能 | `loanRateFill` | #3a4552 | #3a4552 | 1 |
| 58 | 1 | surface | 装饰 | `pairItem pairItemWide` | #1a1f24 | #1a1f24 | 1 |
| 59 | 1.18 | border | 装饰 | `bookRow bookAsk` | #000000 | #14181c | 11 |
| 60 | 1.18 | border | 装饰 | `bookRow bookBid` | #000000 | #14181c | 11 |
| 61 | 1.18 | border | 装饰 | `bookRow` | #000000 | #14181c | 11 |
| 62 | 1.18 | svg-fill | 功能 | `candleSvg` | #000000 | #14181c | 11 |
| 63 | 1.18 | border | 装饰 | `orderFeedback` | #000000 | #14181c | 11 |
| 64 | 1.18 | border | 功能 | `feeLine` | #000000 | #14181c | 1 |
| 65 | 1.18 | border | 装饰 | `feeControl` | #000000 | #14181c | 2 |
| 66 | 1.18 | border | 装饰 | `settlementRow` | #000000 | #14181c | 12 |
| 67 | 1.18 | border | 装饰 | `leaderCard` | #000000 | #14181c | 6 |
| 68 | 1.18 | border | 装饰 | `eventRow` | #000000 | #14181c | 2 |
| 69 | 1.18 | border | 装饰 | `pickRow` | #000000 | #14181c | 10 |
| 70 | 1.18 | border | 功能 | `orderBar` | #262c33 | #1a1f24 | 11 |
| 71 | 1.19 | border | 装饰 | `submitButton submitButtonDisabled` | #2b3439 | #20272b | 11 |
| 72 | 1.2 | border | 功能 | `dragTrack` | #4a5663 | #3f4a57 | 26 |
| 73 | 1.24 | border | 装饰 | `assetLock` | #303740 | #23282d | 11 |
| 74 | 1.27 | svg-fill | 功能 | `indexSparkSvg` | #000000 | #1a1f24 | 11 |
| 75 | 1.27 | border | 装饰 | `pairItem` | #000000 | #1a1f24 | 24 |
| 76 | 1.27 | border | 装饰 | `pairItem pairItemWide` | #000000 | #1a1f24 | 1 |
| 77 | 1.27 | border | 功能 | `kindSwitch` | #262c33 | #14181c | 12 |
| 78 | 1.27 | border | 装饰 | `periodButton` | #262c33 | #14181c | 66 |
| 79 | 1.27 | border | 功能 | `sideSwitch` | #262c33 | #14181c | 11 |
| 80 | 1.27 | border | 装饰 | `eventManual` | #262c33 | #14181c | 1 |
| 81 | 1.27 | border | 装饰 | `` | #262c33 | #14181c | 25 |
| 82 | 1.32 | border | 装饰 | `closeButton` | #4a2b2b | #1a1f24 | 12 |
| 83 | 1.35 | border | 装饰 | `eventTag` | #303740 | #1d2125 | 8 |
| 84 | 1.38 | border | 装饰 | `indexCode` | #303740 | #1a1f24 | 11 |
| 85 | 1.38 | border | 装饰 | `pauseButton` | #303740 | #1a1f24 | 33 |
| 86 | 1.38 | border | 装饰 | `dragStep` | #303740 | #1a1f24 | 44 |
| 87 | 1.38 | border | 装饰 | `ratioButton` | #303740 | #1a1f24 | 44 |
| 88 | 1.38 | border | 装饰 | `` | #303740 | #1a1f24 | 42 |
| 89 | 1.42 | border | 装饰 | `closeRow closeCell` | #4a2b2b | #14181c | 24 |
| 90 | 1.42 | border | 装饰 | `bankStatus bankStatusBad` | #4a2b2b | #14181c | 1 |
| 91 | 1.48 | border | 装饰 | `` | #2b3439 | #0d1215 | 11 |
| 92 | 1.48 | border | 装饰 | `` | #303740 | #14181c | 9 |
| 93 | 1.48 | border | 装饰 | `feeButton` | #303740 | #14181c | 2 |
| 94 | 1.48 | border | 装饰 | `feeButtonWide` | #303740 | #14181c | 1 |
| 95 | 1.48 | border | 装饰 | `feePreset` | #303740 | #14181c | 4 |
| 96 | 1.48 | border | 装饰 | `dragStep` | #303740 | #14181c | 8 |
| 97 | 1.48 | border | 装饰 | `ratioButton` | #303740 | #14181c | 10 |
| 98 | 1.48 | border | 装饰 | `leaderReason` | #303740 | #14181c | 6 |
| 99 | 1.52 | border | 装饰 | `settlementCountdown settlementCountdownWarn` | #4a3a22 | #1a1f24 | 1 |
| 100 | 2.26 | border | 装饰 | `bankStatus bankStatusOk` | #2f5a3f | #14181c | 2 |

最接近阈值的达标配对（余量最小）：

| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |
|---|---|---|---|---|
| 3.73 | 3 | `topBarMark` | #ffffff | #3d7eff |
| 3.73 | 3 | `upgradeButton` | #ffffff | #3d7eff |
| 3.73 | 3 | `eventTrigger eventTriggerDisabled` | #ffffff | #3d7eff |
| 3.91 | 3 | `submitButton submitBuy` | #ffffff | #e5484d |
| 4.24 | 3 | `indexValue up` | #e5484d | #1a1f24 |
| 4.24 | 3 | `indexChange up` | #e5484d | #1a1f24 |
| 4.24 | 3 | `indexChangePct` | #e5484d | #1a1f24 |
| 4.24 | 3 | `closeButton` | #e5484d | #1a1f24 |

## 监管 ExchangeExtension — subprojects\ExchangeExtension\ui\src\extension\styles.css

大面积面板底色（实测，非文本判定基准）：#14181c · #1a1f24 · #e5484d

**不达标文字配对（13 组，按对比度升序）**

| # | 对比度 | 阈值 | 选择器（本地类名） | 文字色 | 背景色 | 字号/字重 | 内联 | 示例 |
|---|---|---|---|---|---|---|---|---|
| 1 | **2.77** | 4.5 | `tabCount` | #5c6773 | #182233 | 13px/600 |  | 熔断 · 12 停牌 |
| 2 | **2.88** | 4.5 | `tabCount` | #5c6773 | #1a1f24 | 13px/600 |  | 10 生效 |
| 3 | **2.88** | 4.5 | `cardExtra` | #5c6773 | #1a1f24 | 15px/400 |  | 共 12 只 |
| 4 | **2.88** | 4.5 | `cellAction th` | #5c6773 | #1a1f24 | 17px/700 |  | 操作 |
| 5 | **2.88** | 4.5 | `stepperHint` | #5c6773 | #1a1f24 | 13px/400 |  | 每步 ±1.00%；0 = 不限制（价格不再被涨跌停夹住 |
| 6 | **3.09** | 4.5 | `blockSub` | #5c6773 | #14181c | 16px/400 |  | 持仓市值 · 交易冻结额（随行情实时刷新） |
| 7 | **3.09** | 4.5 | `bankTierName` | #5c6773 | #14181c | 16px/400 |  | 类别 |
| 8 | **3.09** | 4.5 | `bankTierNote` | #5c6773 | #14181c | 14px/400 |  | T+1 |
| 9 | **3.09** | 4.5 | `footerText` | #5c6773 | #14181c | 13px/400 |  | 金融监管子项目 · 执行能力由主模组「天际线金融交易所」 |
| 10 | **4.24** | 4.5 | `circuitDot` | #e5484d | #1a1f24 | 17px/400 |  | ● |
| 11 | **4.24** | 4.5 | `circuitText` | #e5484d | #1a1f24 | 17px/800 |  | 全市场熔断中：指数跌幅触及 7.00%，禁止开仓 |
| 12 | **4.28** | 4.5 | `tabLabel` | #3d7eff | #182233 | 17px/700 |  | 监管 |
| 13 | **4.39** | 4.5 | `bankTierCell bankTierFrozen` | #3d7eff | #17202e | 18px/900 |  | $70,370,358.03 |

**未渲染声明的兜底判定（6 条不达标）** — 这些颜色在本轮场景里没出现，按实测面板底色取最不利值：

| 对比度 | 选择器 | 文字色 | 对照底色 | 语言 | 行号 |
|---|---|---|---|---|---|
| 1.27 | `.down` | #2fa84f | #e5484d | subprojects\ExchangeExtension\ui\src\extension\styles.css | 428 |
| 1.27 | `.levelMild` | #2fa84f | #e5484d | subprojects\ExchangeExtension\ui\src\extension\styles.css | 432 |
| 1.27 | `.circuitBannerOff` | #2fa84f | #e5484d | subprojects\ExchangeExtension\ui\src\extension\styles.css | 512 |
| 1.27 | `.auditGateOk` | #2fa84f | #e5484d | subprojects\ExchangeExtension\ui\src\extension\styles.css | 777 |
| 1.27 | `.directionTight` | #2fa84f | #e5484d | subprojects\ExchangeExtension\ui\src\extension\styles.css | 844 |
| 1.27 | `.lawOn` | #2fa84f | #e5484d | subprojects\ExchangeExtension\ui\src\extension\styles.css | 1273 |

**非文本不达标（29 组，按对比度升序）**

| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |
|---|---|---|---|---|---|---|---|
| 1 | 1 | surface | 装饰 | `panel` | #14181c | #14181c | 1 |
| 2 | 1 | surface | 功能 | `topBar` | #1a1f24 | #1a1f24 | 1 |
| 3 | 1 | surface | 功能 | `tabBar` | #14181c | #14181c | 1 |
| 4 | 1 | surface | 装饰 | `tabButton` | #1a1f24 | #1a1f24 | 5 |
| 5 | 1 | surface | 装饰 | `card` | #1a1f24 | #1a1f24 | 2 |
| 6 | 1 | surface | 装饰 | `circuitBanner` | #1a1f24 | #1a1f24 | 1 |
| 7 | 1 | surface | 功能 | `circuitBar` | #14181c | #14181c | 1 |
| 8 | 1 | surface | 功能 | `circuitBarFill` | #e5484d | #e5484d | 1 |
| 9 | 1 | surface | 功能 | `card cardFill` | #1a1f24 | #1a1f24 | 2 |
| 10 | 1 | surface | 装饰 | `stepper` | #1a1f24 | #1a1f24 | 3 |
| 11 | 1 | surface | 装饰 | `pickRow` | #1a1f24 | #1a1f24 | 20 |
| 12 | 1 | surface | 装饰 | `bankTierSection` | #14181c | #14181c | 1 |
| 13 | 1 | surface | 装饰 | `footer` | #14181c | #14181c | 1 |
| 14 | 1.18 | border | 装饰 | `bankTierSection` | #000000 | #14181c | 1 |
| 15 | 1.18 | border | 装饰 | `note` | #000000 | #14181c | 1 |
| 16 | 1.18 | border | 装饰 | `tabButton` | #262c33 | #1a1f24 | 5 |
| 17 | 1.27 | border | 装饰 | `card` | #000000 | #1a1f24 | 2 |
| 18 | 1.27 | border | 功能 | `card cardFill` | #000000 | #1a1f24 | 2 |
| 19 | 1.27 | border | 装饰 | `tableScroll listScroll` | #000000 | #1a1f24 | 1 |
| 20 | 1.27 | border | 装饰 | `stepper` | #000000 | #1a1f24 | 3 |
| 21 | 1.27 | border | 装饰 | `pickList listScroll` | #000000 | #1a1f24 | 1 |
| 22 | 1.27 | border | 装饰 | `footer` | #262c33 | #14181c | 1 |
| 23 | 1.32 | border | 装饰 | `circuitBanner` | #4a2b2b | #1a1f24 | 1 |
| 24 | 1.38 | border | 装饰 | `actionButton` | #303740 | #1a1f24 | 3 |
| 25 | 1.38 | border | 装饰 | `closeButton` | #303740 | #1a1f24 | 1 |
| 26 | 1.38 | border | 装饰 | `miniButton` | #303740 | #1a1f24 | 9 |
| 27 | 1.38 | border | 装饰 | `stepButton` | #303740 | #1a1f24 | 6 |
| 28 | 1.38 | border | 装饰 | `presetButton` | #303740 | #1a1f24 | 12 |
| 29 | 1.42 | border | 功能 | `circuitBar` | #4a2b2b | #14181c | 1 |

最接近阈值的达标配对（余量最小）：

| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |
|---|---|---|---|---|
| 3.73 | 3 | `badge` | #ffffff | #3d7eff |
| 4.45 | 3 | `stepperValue` | #3d7eff | #1a1f24 |
| 4.78 | 4.5 | `bankTierCell bankTierFrozen` | #3d7eff | #14181c |
| 5.06 | 4.5 | `actionButtonMuted` | #5c6773 | #f0f0f0 |
| 5.4 | 4.5 | `subtitle` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `tabLabel` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `cardTitle` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `cellLabel` | #8b949e | #1a1f24 |

## 灾害 NaturalDisaster — subprojects\NaturalDisaster\ui\src\naturaldisaster\styles.css

大面积面板底色（实测，非文本判定基准）：#2a3038 · #14181c · #1a1f24 · #262c33 · #4a5560 · #3d7eff

**不达标文字配对（4 组，按对比度升序）**

| # | 对比度 | 阈值 | 选择器（本地类名） | 文字色 | 背景色 | 字号/字重 | 内联 | 示例 |
|---|---|---|---|---|---|---|---|---|
| 1 | **3.09** | 4.5 | `scrollArrow` | #5c6773 | #14181c | 13px/400 |  | ▲ |
| 2 | **3.73** | 4.5 | `tabButton tabButtonActive` | #ffffff | #3d7eff | 17px/600 |  | 灾害 |
| 3 | **3.73** | 4.5 | `choiceButton choiceButtonActive` | #ffffff | #3d7eff | 16px/600 |  | 严重 |
| 4 | **3.73** | 4.5 | `miniButton` | #ffffff | #3d7eff | 15px/600 |  | 触发（严重 · 约 23.8 格） |

**未渲染声明的兜底判定（2 条不达标）** — 这些颜色在本轮场景里没出现，按实测面板底色取最不利值：

| 对比度 | 选择器 | 文字色 | 对照底色 | 语言 | 行号 |
|---|---|---|---|---|---|
| 1.05 | `.badgeBad` | #e5484d | #3d7eff | subprojects\NaturalDisaster\ui\src\naturaldisaster\styles.css | 333 |
| 1.05 | `.bannerBad` | #e5484d | #3d7eff | subprojects\NaturalDisaster\ui\src\naturaldisaster\styles.css | 506 |

**非文本不达标（21 组，按对比度升序）**

| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |
|---|---|---|---|---|---|---|---|
| 1 | 1 | surface | 装饰 | `` | #14181c | #14181c | 2 |
| 2 | 1 | surface | 装饰 | `` | #2a3038 | #2a3038 | 1 |
| 3 | 1 | surface | 装饰 | `panel` | #14181c | #14181c | 1 |
| 4 | 1 | surface | 装饰 | `card` | #1a1f24 | #1a1f24 | 5 |
| 5 | 1 | surface | 装饰 | `kindCard` | #1a1f24 | #1a1f24 | 10 |
| 6 | 1 | border | 装饰 | `miniButton` | #3d7eff | #3d7eff | 10 |
| 7 | 1 | surface | 功能 | `scrollBar` | #14181c | #14181c | 1 |
| 8 | 1 | surface | 功能 | `scrollTrack` | #262c33 | #262c33 | 1 |
| 9 | 1 | surface | 功能 | `scrollThumb` | #4a5560 | #4a5560 | 1 |
| 10 | 1.18 | border | 装饰 | `row` | #262c33 | #1a1f24 | 1 |
| 11 | 1.21 | border | 装饰 | `closeButton` | #303740 | #232a31 | 1 |
| 12 | 1.27 | border | 装饰 | `card` | #000000 | #1a1f24 | 5 |
| 13 | 1.27 | border | 装饰 | `kindCard` | #000000 | #1a1f24 | 10 |
| 14 | 1.27 | border | 装饰 | `panel` | #262c33 | #14181c | 1 |
| 15 | 1.27 | border | 装饰 | `footer` | #262c33 | #14181c | 1 |
| 16 | 1.29 | border | 装饰 | `tabButton` | #303740 | #1f252b | 3 |
| 17 | 1.29 | border | 装饰 | `choiceButton` | #303740 | #1f252b | 3 |
| 18 | 1.38 | border | 装饰 | `badge badgeNeutral` | #303740 | #1a1f24 | 11 |
| 19 | 1.38 | border | 装饰 | `badge badgeSimulated` | #303740 | #1a1f24 | 3 |
| 20 | 1.52 | border | 装饰 | `badge badgeWarn` | #4a3a22 | #1a1f24 | 2 |
| 21 | 2.1 | border | 装饰 | `badge badgeGood` | #2f5a3f | #1a1f24 | 18 |

最接近阈值的达标配对（余量最小）：

| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |
|---|---|---|---|---|
| 5.4 | 4.5 | `badge badgeNeutral` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `cardExtra` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `rowHint` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `kindMeta` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `badge badgeSimulated` | #8b949e | #1a1f24 |
| 5.4 | 4.5 | `badge badgeGood` | #2fa84f | #1a1f24 |
| 5.49 | 4.5 | `badge badgeWarn` | #c08a3e | #1a1f24 |
| 5.49 | 4.5 | `kindNote` | #c08a3e | #1a1f24 |

## 市民 CitizenFinance — citizen-ui\src\citizen\styles.css

大面积面板底色（实测，非文本判定基准）：#14181c · #262c33 · #1a1f24 · #3a4552

**不达标文字配对（1 组，按对比度升序）**

| # | 对比度 | 阈值 | 选择器（本地类名） | 文字色 | 背景色 | 字号/字重 | 内联 | 示例 |
|---|---|---|---|---|---|---|---|---|
| 1 | **3.09** | 4.5 | `(inherited)` | #5c6773 | #14181c | 15px/400 |  | 类别 0 |

**非文本不达标（7 组，按对比度升序）**

| # | 对比度 | 类型 | 功能/装饰 | 选择器 | 前景 | 背景 | 出现次数 |
|---|---|---|---|---|---|---|---|
| 1 | 1 | surface | 装饰 | `panel` | #14181c | #14181c | 1 |
| 2 | 1 | surface | 功能 | `awarenessTrack` | #262c33 | #262c33 | 1 |
| 3 | 1 | surface | 功能 | `awarenessFill` | #3a4552 | #3a4552 | 1 |
| 4 | 1 | surface | 功能 | `balanceGrid` | #262c33 | #262c33 | 1 |
| 5 | 1 | surface | 装饰 | `balanceStat` | #1a1f24 | #1a1f24 | 6 |
| 6 | 1.27 | border | 装饰 | `panel` | #262c33 | #14181c | 1 |
| 7 | 1.27 | border | 装饰 | `footer` | #262c33 | #14181c | 1 |

最接近阈值的达标配对（余量最小）：

| 对比度 | 阈值 | 选择器 | 文字色 | 背景色 |
|---|---|---|---|---|
| 3.73 | 3 | `avatar` | #ffffff | #3d7eff |
| 4.24 | 3 | `positive` | #e5484d | #1a1f24 |
| 4.56 | 3 | `positive` | #e5484d | #14181c |
| 5.4 | 4.5 | `` | #8b949e | #1a1f24 |
| 5.4 | 3 | `negative` | #2fa84f | #1a1f24 |
| 5.8 | 4.5 | `` | #8b949e | #14181c |
| 14.64 | 4.5 | `` | #e6e9ec | #14181c |
| 14.64 | 4.5 | `tabActive` | #e6e9ec | #14181c |

## 汇总

- 文字配对不达标合计：**50** 组

- 非文本不达标合计：**157** 组
