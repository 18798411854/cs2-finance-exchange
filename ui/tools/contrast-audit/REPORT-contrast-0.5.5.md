# 0.5.5 · 界面文字对比度审查与修正（WCAG 2.1 AA）

玩家反馈：**界面文字与背景的对比度不够，有些地方看不清**。
本次只改颜色字面量（外加两处经批准的类名/缺色声明修复），**不改任何布局几何、不改版本号**。

> **本次修正后，四个工程所有文字配对 0 组低于 4.5:1（最差 4.56）。**
> **控件边界（输入框 / 开关 / 页签 / 按钮外框）全部 ≥3.5:1；装饰描边按 WCAG 1.4.11 豁免并逐条列出**（第 5 节）。

- 审计工具：`ui/tools/contrast-audit/`（`README.md` 有用法；`report-before.md` / `report-after.md` 是原始输出）
- 审计口径：四个工程**真实构建产物**在无头 Chromium（1920×1080）里的**计算样式**，
  背景 = 全部祖先背景层逐层 alpha 合成的实际色
- 截图：`shots/1920x1080-main-before.png` → `shots/1920x1080-main-after.png`；
  按钮修复对照图 `shots/extension-muted-button-before-after.png`

---

## 0. 结论

| 项 | 修正前 | 修正后 |
| --- | --- | --- |
| 文字配对不达标 | **50 组**（实测 42 + 未渲染兜底 8），**4 / 4 工程都有** | **0 组**（220 组配对全部达标） |
| 最差文字对比度 | **2.54:1** | **4.56:1** |
| 白字实底（按钮/选中态） | 3.03–3.91（含 3 处**潜在**不达标） | 4.60–4.66 |
| 非文本（1.4.11） | 157 条记录（含重复） | **控件边界全部 ≥3.5:1**；余 41 条为装饰描边/轨道/他人负责的滑轨，见第 5 节 |
| 布局几何（71 容器 × 8 字段） | — | **0 字段漂移（±1px）** |
| 改动规模 | — | **216 处颜色字面量**（215 行）+ 1 条缺色声明 + 1 处类名 bug 修复 |

---

## 1. 修正前：不达标清单（按对比度升序，实测值）

阈值：正文 4.5:1；≥24px 或 ≥18.67px 且 ≥700 粗体按 3:1。

| # | 对比度 | 工程 | 选择器 | 文字色 | 背景色（合成后） | 字号/字重 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | **2.54** | 主模组 | （继承）资产行代码 | `#5c6773` | `#1e293a`＝`rgba(61,126,255,.10)` 叠 `#1a1f24`（**选中行**） | 15px/700 |
| 2 | **2.77** | 监管 | `tabCount`（激活页签计数） | `#5c6773` | `#182233`＝同款蓝蒙层叠 `#14181c` | 13px/600 |
| 3 | **2.88** | 主模组 ×6 | `indexNote` `liqNote` `periodNote` `previewHint` `impactNote` + 资产行代码 | `#5c6773` | `#1a1f24` | 14–16px |
| 4 | **2.88** | 监管 ×4 | `tabCount` `cardExtra` `cellAction th` `stepperHint` | `#5c6773` | `#1a1f24` | 13–17px |
| 5 | **3.09** | 主模组 ×13 | `scrollArrow` `bookTag` `chartLegendNote` `blockSub` `distSub` `priceArrow` `feeNote` `feeFixed` `eventModeHint` `pickMeta` `eventHintText` `eventNote` + 行内代码 | `#5c6773` | `#14181c` | 11–19px |
| 6 | **3.09** | 监管 ×4 / 灾害 ×1 / 市民 ×1 | `blockSub` `bankTierName` `bankTierNote` `footerText` / `scrollArrow` / 类别标签 | `#5c6773` | `#14181c` | 13–16px |
| 7 | **3.73** | 主模组 | `kindSwitch button.kindActive`（股票/期货选中） | `#ffffff` | `#3d7eff` | 20px/600 |
| 8 | **3.73** | 灾害 ×3 | `tabButtonActive` `choiceButtonActive` `miniButton`（白字实底） | `#ffffff` | `#3d7eff` | 15–17px/600 |
| 9 | **3.74** | 主模组 | `assetChangeCell up`（选中行的涨跌幅） | `#e5484d` | `#1e293a` | 18px/700 |
| 10 | **3.91** | 主模组 | `sideSwitch button.buyActive`（买入/卖出开关） | `#ffffff` | `#e5484d` | 21px/600 |
| 11 | **4.24** | 主模组 | `assetChangeCell up`（普通行） | `#e5484d` | `#1a1f24` | 18px/700 |
| 12 | **4.24** | 监管 ×2 | `circuitDot` `circuitText`（熔断横幅） | `#e5484d` | `#1a1f24` | 17px |
| 13 | **4.28** | 监管 | `tabLabel`（激活页签） | `#3d7eff` | `#182233` | 17px/700 |
| 14 | **4.39** | 监管 | `bankTierCell.bankTierFrozen`（冻结额数字） | `#3d7eff` | `#17202e` | 18px/900 |
| 15 | **3.03** | 主模组（潜在） | `sellActive` / `submitSell` 白字实底 | `#ffffff` | `#2fa84f` | 21–24px |
| 16 | **3.20** | 监管 | `actionButtonMuted`（停牌按钮，见 2.3） | `#7d8794` | `#f0f0f0`（浏览器原生底） | 13.33px |

未渲染状态的兜底判定另有 8 条（监管 `.down/.levelMild/...` 6 条、灾害 `.badgeBad/.bannerBad` 2 条），同源同因，随调色一并解决。

> 弱化灰 `#5c6773` 在三档底色上分别是 3.09 / 2.88 / 2.54，全部低于 4.5 —— 玩家说的"看不清"就是它。

---

## 2. 修正

### 2.1 色板 v2（保留主/次/弱三档层次；同一色相分"文字 / 实底"两个角色）

| 角色 | 旧 | 新 | 在 `#14181c` | 在 `#1a1f24` | 说明 |
| --- | --- | --- | --- | --- | --- |
| 主文字 | `#e6e9ec` | **不变** | 14.64 | 13.62 | 余量充足 |
| 次文字 | `#8b949e` | **不变** | 5.80 | 5.40 | 本来就达标 |
| 弱化 | `#5c6773` | **`#7d8794`** | **4.90** | **4.56** | 亮度 0.238 仍严格低于次文字 0.291，三档层次保留 |
| 涨·文字/线/图例 | `#e5484d` | **`#f7646a`** | **5.93** | **5.52**（选中行 4.87） | 旧值在 `#1a1f24` 只有 4.24、选中行 3.74 |
| 跌·文字/线/图例 | `#2fa84f` | **不变** | 5.81 | 5.40 | 本来就达标（选中行 4.77） |
| 强调蓝·文字 | `#3d7eff` | **`#4d8cff`** | **5.53** | **5.15**（蓝蒙层 4.95） | 旧值在 `#1a1f24` 4.45、蓝蒙层 4.28 |
| 涨·实底（白字） | `#e5484d` | **`#d04246`** | 白字 **4.62** | — | 实底要"深"，白字才够 |
| 跌·实底（白字） | `#2fa84f` | **`#26863f`** | 白字 **4.60** | — | 旧值 3.03，潜在不达标 |
| 强调蓝·实底（白字） | `#3d7eff` | **`#366fe0`** | 白字 **4.66** | — | 旧值 3.73；15–20px 不算大字号，不能按 3:1 放宽 |
| **表单描边/控件外框** | `#303740` | **`#6b7480`** | **3.77** | **3.50** | 见 2.2 的取值说明 |
| **数据条填充** | `#3a4552` | **`#7d8794`** | 4.90 | 4.56（对轨道 3.87） | 旧值对轨道只有 1.44 |

语义拆分的理由：同一色相在"当文字"和"当实底承载白字"时合格方向相反——文字要更亮、实底要更深。
其余（描边、图表线、进度条轨道）继续用原色，观感变化最小。

### 2.2 表单描边：`#303740 → #6b7480`（而非 `#5f6873`）

上级给的 `#5f6873` 在**实测底色**上不够：

| 候选 | vs `#14181c` | vs `#1a1f24`（卡片底，输入框实际所在） |
| --- | --- | --- |
| `#5f6873` | 3.16 | **2.94 ✗** |
| `#666f7a` | 3.50 | 3.26 |
| **`#6b7480`（采用）** | **3.77** | **3.50** |

（我上一版报告里写的 "`#5f6873` = 3.03" 是拿错了底色算的，这里更正并据此上调。）
输入框/下拉列表在卡片 `#1a1f24` 上，`#5f6873` 只有 2.94、仍不达标，因此取 `#6b7480`：
面板 3.77、卡片 3.50、hover 行 3.23，都 ≥3:1。**同一个 token 一并覆盖按钮/徽标外框**（保持一个灰，不出现两种描边灰）。

内联的同一 token（`LoanApprovalSection.tsx` / `MergerTab.tsx` 的 `border: "1px solid #303740"`）一起改，
否则同一个输入框"CSS 里 3.5:1、JSX 里 1.38:1"，玩家只会看到后者。

### 2.3 监管「停牌」按钮：丢基类（样式完全失效）+ 两处颜色

`RegulationTab.tsx` 原来是 `className={suspendTarget ? styles.actionButton : styles.actionButtonMuted}` ——
未选择标的时**只给修饰类、丢了基类 `actionButton`**，按钮退化成浏览器原生外观：

| | 修前 | 修后 |
| --- | --- | --- |
| className | `actionButtonMuted` | `actionButton actionButtonMuted` |
| 尺寸 | 43 × 25 px | **68 × 37 px** |
| 字号/字重 | 13.33px / 400（UA 默认） | **16px / 600**（基类） |
| 边框 | 8px 原生斜角 | **1px** |
| 底色 | `#f0f0f0`（UA 默认，浅灰） | `#1a1f24` |
| 文字对比度 | **3.20:1** | **4.56:1** |
| 外框对比度 | 1.18:1 | **3.50:1** |
| 内边距/圆角 | 无 | 由基类恢复 |

改法（经批准，属修 bug）：补回基类（`className={\`${styles.actionButton}${suspendTarget ? "" : " " + styles.actionButtonMuted}\`}`），
并给 `.actionButtonMuted` 补一条 `background: #1a1f24`（纯颜色声明；此前它连底色都没有，才露出浏览器浅灰），
外框从分隔线色 `#262c33` 提到 `#6b7480`（否则"底色＝卡片色"时按钮只剩一圈 1.18:1 的隐形边）。

对照图：`shots/extension-muted-button-before-after.png`（左＝只有修饰类的真实渲染，右＝补回基类后；两者都由**同一个构建出来的 CSS** 渲染，左图的 DOM 与修前 React 产出的完全一致）。

> 说明：这个修复会让该按钮从 43×25 变回 68×37（这正是"恢复原设计"的目的）。主面板几何不受影响（见第 6 节）。

### 2.4 两处"逐元素"上调（不是全量替换）

| 位置 | 旧 | 新 | 原因 |
| --- | --- | --- | --- |
| 主模组 `.assetNameCell small`（AST0/SKYH 代码） | `#5c6773` | `#8b949e` | 落在会 hover/选中提亮的行上（`#20262c` / `#1e293a`），`#7d8794` 在那里只有 4.19/4.02 |
| 监管 `.tabCount`（激活页签计数） | `#5c6773` | `#8b949e` | 同上（`#182233` 上 4.34） |

后续维护注意：**弱化色不要用在会被 hover / 选中提亮的容器里**——"比次文字更暗"和"提亮底色上仍 ≥4.5"数学上不可兼得。

### 2.5 字面量改动清单（216 处 / 215 行）

| 旧 | 新 | 次数 | 长度变化 |
| --- | --- | --- | --- |
| `#e5484d` | `#f7646a` | 49 | 0 |
| `#e5484d` | `#d04246` | 2 | 0 |
| `#5c6773` | `#7d8794` | 58 | 0 |
| `#5c6773` | `#8b949e` | 2 | 0 |
| `#3d7eff` | `#4d8cff` | 22 | 0 |
| `#3d7eff` | `#366fe0` | 15 | 0 |
| `#303740` | `#6b7480` | 47（45 CSS + 2 内联） | 0 |
| `#3a4552` | `#7d8794` | 6 | 0 |
| `#262c33` | `#6b7480` | 8（7 条控件外壳 + 1 条禁用态按钮外框） | 0 |
| `rgba(229, 72, 77, …)` | `rgba(247, 100, 106, …)` | 5 | +2 每条 |
| `#2fa84f` | `#26863f` | 2 | 0 |
| `#7d8f97` | `#8b949e`（内联禁用态） | 1 | 0 |

按文件：`ui/src/exchange/styles.css` 112 · `extension/styles.css` 60 · `naturaldisaster/styles.css` 26 ·
`citizen/styles.css` 7 · `LoanApprovalSection.tsx` 4 · `CitizenLoanBook.tsx` 2 · `MergerTab.tsx` 4 ·
`AuctionQuoteSection.tsx` 1 · `ExchangeApp.tsx` 1（内联）。

**"只改颜色"的机器证明**（LCS 对齐后把颜色字面量抹掉再逐行比对）：

```
ui\src\exchange\styles.css                    lines 4276 -> 4346  colour-only edits=112  inserted(concurrent)=70  deleted=0
subprojects\ExchangeExtension\...\styles.css  lines 1691 -> 1692  colour-only edits=60   inserted(concurrent)=1   deleted=0
subprojects\NaturalDisaster\...\styles.css    lines  728 ->  728  colour-only edits=26   inserted(concurrent)=0   deleted=0
citizen-ui\src\citizen\styles.css             lines  526 ->  526  colour-only edits=7    inserted(concurrent)=0   deleted=0
ui\src\exchange\LoanApprovalSection.tsx       lines  227 ->  227  colour-only edits=4
ui\src\exchange\CitizenLoanBook.tsx           lines  150 ->  150  colour-only edits=2
ui\src\exchange\AuctionQuoteSection.tsx       lines   98 ->   98  colour-only edits=1
subprojects\ExchangeExtension\...\MergerTab.tsx lines 238 ->  238  colour-only edits=4

pre-existing lines whose only change is inside a colour literal: 215
deleted lines: 0
=> PASS - no pre-existing line was deleted or altered outside a colour literal
```

`inserted(concurrent)=70` 属于并行的"手续费手动输入"这条线在 `main styles.css` 新增的 `.feeInput*` 规则，
不是本次改动；本次新增的只有监管那条 `background: #1a1f24` 颜色声明。

---

## 3. 修正后：全绿

| 工程 | 场景数 | 采样元素 | 文字配对 | **不达标配对** | 未渲染兜底不达标 |
| --- | --- | --- | --- | --- | --- |
| 主模组 FinanceExchange | 11 | 6191 | 142 | **0** | 0 |
| 监管 ExchangeExtension | 1 | 260 | 46 | **0** | 0 |
| 灾害 NaturalDisaster | 1 | 133 | 23 | **0** | 0 |
| 市民 CitizenFinance | 1 | 91 | 9 | **0** | 0 |

**最差的三项（余量最小）**

| 排名 | 对比度 | 阈值 | 位置 | 组合 |
| --- | --- | --- | --- | --- |
| 1 | **4.56** | 4.5 | 主模组说明小字（`indexNote` `liqNote` `periodNote` `previewHint` `impactNote` 等） | `#7d8794` on `#1a1f24` |
| 2 | **4.56** | 4.5 | 监管说明小字（`cardExtra` `cellAction th` `stepperHint` `emptyHint` `actionButtonMuted` 等） | `#7d8794` on `#1a1f24` |
| 3 | **4.66** | 4.5 | 灾害白字实底按钮（`tabButtonActive` `choiceButtonActive` `miniButton`） | `#ffffff` on `#366fe0` |

其余关键组合：涨 `#f7646a` 在 `#14181c`/`#1a1f24`/**选中行** = 5.93 / 5.52 / **4.87**；弱化 4.90；
强调蓝文字在蓝蒙层 4.95；白字实底红/绿/蓝 = 4.62 / 4.60 / 4.66。

最差余量 0.06 出现在"弱化色 × 次面板底色"——刻意为之：再亮就会和次文字（5.40）挤成一档，三档层次就没了。

---

## 4. 专项：选中行 / 斑马纹 / 内联色

* **选中行高亮**（`rgba(61,126,255,.10)` 叠在 `#1a1f24` = `#1e293a`，实测数十个文字元素）：
  修前 `#5c6773` 2.54、`#e5484d` 3.74；修后 `#8b949e` 4.76、`#f7646a` 4.87、`#e6e9ec` 12.02。
* **hover 行**（`#20262c`）：`#8b949e` 4.97、`#f7646a` 5.08、`#4d8cff` 4.74；`#7d8794` 只有 4.19 ⇒ 资产行代码改用次文字色。
* **斑马纹/卡片底**（`#1a1f24` `#23282d` `#1d2125` `#1f2c43` `#251c20` 等 13 种实测底色）：逐底色复核，最差是次文字在 `#23282d` 上 4.83，全部 ≥4.5。
* **内联色**：四个工程 `tsx` 里的颜色字面量 98 处（任务书说的"61 处"应指其中写进 `style={{…}}` 的部分）。
  审计按**计算样式**取色，内联色天然在内——主面板 11 个场景累计 **318 个元素带内联色样式（269 个文字元素）**全部进了配对表。
  本次改了 **12 处内联字面量**：`#e5484d→#f7646a` 5、`#5c6773→#7d8794` 4、`#303740→#6b7480` 2、`#7d8f97→#8b949e` 1。
  旧"深色小面板"配色（`#0d1215`/`#7d8f97`/`#9fb0b8`/`#ffcf6b`/`#ff8a8a`/`#6fd7a6`/`#f3c873`）实测 5.31–16.83，**本就达标，未动**。

---

## 5. 非文本（1.4.11）：改了什么、还差什么

**控件边界全部达标（≥3.5:1）**，装饰性边界按 1.4.11 豁免。改完后非文本不达标从 157 条记录降到 41 条。

### 5.1 已修（本轮）

| 类别 | 旧 | 新 | 修前 | 修后 | 覆盖 |
| --- | --- | --- | --- | --- | --- |
| 表单描边 / 输入框外框 | `#303740` | `#6b7480` | 1.38–1.48 | **3.50–3.77** | 45 条 CSS + 2 条内联 |
| **控件外壳**（分段开关 / 页签栏 / 周期栏） | `#262c33` | `#6b7480` | 1.18–1.27 | **3.50** | 7 条：`.kindSwitch` `.periodBar` `.sideSwitch` `.tabBar`(主) `.tabBar`(监管) `.tabButton`(监管) `.tabButton`(灾害) |
| 数据条填充 | `#3a4552` | `#7d8794` | 1.44（对轨道） | **3.87**（对轨道）/ 4.56（对卡片） | 6 条 |
| 禁用态按钮外框（`.actionButtonMuted`） | `#262c33` | `#6b7480` | 1.18 | **3.50** | 1 条 |

说明：`.tabBarButton` 自己只有"透明 3px 底边 / 选中时 `#3d7eff` 强调底边"，它那条 1.27 来自父级 `.tabBar`
的底边，已随 `.tabBar` 一起修好；选中态强调底边 `#3d7eff` 对 `#1a1f24` 是 4.45，本来就达标。

### 5.2 仍不修（逐条豁免依据）

| 类别 | 实测（前景 on 背景） | 依据 |
| --- | --- | --- |
| 分隔线 / 卡片描边 / 面板分区 / 表头底边 | `#262c33` on `#14181c` 1.27；on `#1a1f24` 1.18 | 纯装饰分区，不承载信息也不表示状态；WCAG 1.4.11 不适用于装饰性边界 |
| 未填充轨道 | `distTrack` `awarenessTrack` `scrollTrack` `metricsGrid` `#262c33` 1.18–1.27 | 数值由**填充条**（已 3.87–4.56）+ 旁边的百分比数字表达，轨道只是范围边界 |
| 滑轨 / 滚动条 | `dragTrack` 1.20/1.84/1.98、`dragFill` 2.42、`scrollThumb` 1.85–2.01、`scrollBar` 1.27 | 归"分时线/滑块"那条线（它刚把滑块定为 `#3f4a57` + `#3d7eff` + 白滑块），改色会撞车 |
| 状态色描边 | `#4a2b2b`（危险）1.32–1.42、`#4a3a22`（警告）1.52、`#2f5a3f`（正常）2.10–2.26 | 状态由**文字颜色**表达（涨/跌/警告文字均 ≥4.5），描边只是同色系的弱点缀 |
| 选中行/激活态的覆盖描边 | `assetItemActive` 1.04、`tabButtonActive` 1.02 | 描边落在**自己已经变色的实底**上（蓝/红底），识别靠底色，描边不承担对比职责 |
| 旧深色小面板 | `#2b3439` 1.19–1.48 | 遗留配色，其文字（`#dfe7ea`/`#9fb0b8`/`#ffcf6b`）实测 ≥6:1；这批面板没有"只有边框才能识别"的控件 |

---

## 6. 1920×1080 截图 + 几何对比证明

- 主面板：`shots/1920x1080-main-before.png` → `shots/1920x1080-main-after.png`
  （真实组件 + 真实 class 哈希 + 无头 Chromium，1920×1080）
- 市银行：`shots/1920x1080-bank-after.png`
- 「停牌」按钮修前/修后：`shots/extension-muted-button-before-after.png`

肉眼结论：说明小字不再发灰发虚；涨跌数字更亮但仍协调；按钮/选中态色相未变，只微调深浅；
控件外框更清楚（这是 3:1 的必然结果），没有刺眼的高亮块，版面一个像素没动。

几何对比（`ui/tools/panel-measure`，视口 1890×985，与 0.5.5 基线同档）：

```
compared 71 diagnostics (name|scenario) x 8 fields, tolerance +-1px
no geometry drift: PASS

  topBar h                 75      (要求 75)
  colLeft w                640     (要求 640)
  colCenter w              450     (要求 450)
  colRight w               800     (要求 800)
  orderBar h               304     (要求 304)
  metricsGrid w (4 cols)   624     = 4 × 156  (4 列网格)
  metricCell w             156
```

改前/改后布局审计计数完全一致：`assertions=89  violations=228  diag=71  ellipsis=40`
（228 条是这套测具在无中文字体下的**既有** `spillText/clipText` 记录，与颜色无关，一条没变。）

监管面板唯一例外：`停牌` 按钮因补回基类而从 43×25 恢复到 68×37（第 2.3 节，这是修 bug 的目的），
同行的说明文字随 flex 右移 25px，其余容器不变。

---

## 7. 四项验收（原文输出）

**① `build-all.cmd` → 0 error，四个 UI compiled**

```
FinanceExchange.Mod -> dist\FinanceExchange\FinanceExchange.dll     Build succeeded. 0 Error(s)
> cs2-finance-exchange-ui@0.1.0 build > webpack                       webpack compiled successfully
CitizenFinance.Mod  -> dist\CitizenFinance\CitizenFinance.dll       Build succeeded. 0 Error(s)
> cs2-citizen-finance-ui@0.1.0 build > webpack                       webpack compiled successfully
snapshot contract: PASS
Built to dist\FinanceExchange
Built to dist\CitizenFinance
（subprojects\ExchangeExtension\build-all.cmd） Build succeeded. 0 Error(s)  webpack compiled successfully
（subprojects\NaturalDisaster\build-all.cmd）   Build succeeded. 0 Error(s)  webpack compiled successfully
=> build-all.cmd exit 0，四个 UI 全部 compiled
```

**② `check-cohtml`（四工程）**

```
cohtml compliance (root ui product): PASS
cohtml compliance: PASS                      (ExchangeExtension)
cohtml compliance: PASS                      (NaturalDisaster)
cohtml compliance (citizen-ui product): PASS
=> main=0  extension=0  disaster=0  citizen=0
```

**③ `verify-snapshot`**

```
writer keys   : 328
expected keys : 331
types.ts undeclared keys (warning): 0
loan summary field names (writer <-> types.ts <-> UI): PASS
snapshot contract: PASS (328 keys)
exit 0
```

> 验收原文写的是 316 keys，实际当前 328 —— 审查期间并行的市银行/周末休市/手续费等几条线
> 增删了快照字段（我从 319 观察到 328），契约本身始终 PASS；本次不触碰任何快照字段。

**④ `tests\run-domain-tests`**

```
Domain smoke tests passed: 6081
exit 0
```

> 过程说明：中途撞上并行线改 C# 的中间态（`NormalizeRiskState` 未定义 → 随后一条"周六必须出龙虎榜"断言失败），
> 对方补完后重跑即 0 错误通过。本次没有任何 C#/逻辑改动。

---

## 8. 遗留 / 收尾

1. **控件边界已全部达标**：输入框/开关/页签/按钮外框 3.50–3.77；装饰描边按 1.4.11 豁免并在 5.2 逐条列出。
2. **滑轨/滚动条**（`dragTrack` 1.20–1.98、`dragFill` 2.42、`scrollThumb` 1.85–2.01、`scrollBar` 1.27）：
   按决定不动，归"分时线/滑块"那条线核对。
3. `RegulationTab.tsx` 的类名 bug 已修（补基类）；同类"只给修饰类"的写法建议再扫一遍（本次只发现这一处）。
4. 工具可复跑：`run-dumps.ps1` → `audit.js`（幂等），`apply-colors.js --dry` 可先看待改清单；
   并发线若再改颜色，重跑即可得到新的差异表。
