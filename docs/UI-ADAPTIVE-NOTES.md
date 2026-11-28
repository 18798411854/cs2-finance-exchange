# UI 自适应（运行时尺寸分档）实现说明

版本 0.5.5（**未改动**）· 快照契约未改 · 未改 C# 逻辑

本文记录「窗口尺寸驱动自适应」的实现、20 条 compact 规则、**已备好但暂不启用**的 3 组
standard 规则、测量结果与已知的测量噪声，以及本轮踩到的两个坑（含一处事故教训）。

---

## 0. 一句话

cohtml **不支持媒体查询**（也不支持 `word-break`），所以「窄了换行」不能写在 `@media` 里。
改为：**JS 在渲染期读 `window.innerWidth / innerHeight` → 给面板根容器挂
`data-fx-size` / `data-fx-density` → 自适应规则只写在 `[data-fx-size="compact"]` 作用域下**。
`standard` / `wide` 两档**一条规则都没有**，DOM 里连属性都不挂 ⇒ 排版与改动前逐字节一致。

---

## 1. 机制

| 文件 | 作用 |
| --- | --- |
| `ui\src\shared\fxSize.ts` | 四工程共用的分档纯函数：`fxSizeOf / fxDensityOf / readFxEnv / fxRootAttrs`，阈值集中在这一处 |
| `ui\src\exchange\ExchangeApp.tsx` | 面板根容器 `.overlay` 与**银行窗口**根容器 `.bankOverlay` 各挂一次 `{...fxAttrs}`；挂载日志新增 `fx=…/…` |
| `ui\src\exchange\styles.css` | 文件末尾 `8. 窗口自适应` 段：**20 条规则，全部带 `[data-fx-size="compact"]` 前缀**，无一条裸选择器 |

分档（改阈值只需改 `fxSize.ts` 一处）：

| 档 | 条件 | 规则数 |
| --- | --- | --- |
| `compact` | 宽 **< 1880** 或 高 **< 800** | 20 条 |
| `standard` | 宽 1880–1900 | 0 条 |
| `wide` | 宽 ≥ 1900 | 0 条 |
| `density` | 高 < 760 ⇒ `dense` | 0 条（预留；如启用，规则须写成 `[data-fx-size="compact"][data-fx-density="dense"]`，避免碰到 wide） |

**为什么 compact 的上界是 1880 而不是初稿的 1400**：原版三栏是「左 640 + 中间弹性 + 右 800」
固定分区 ⇒ 最小设计宽 = **1880px**。1400–1880 这一段原本就是**坏的**（1600×900 下中栏只剩
约 160px，价格/盘口/K 线逐字竖排）——把一个「原本就坏」的宽度段纳入 compact 是修坏的地方；
而 1890（1920×1080 的实际视口）仍 ≥ 1880 ⇒ 依旧走 standard，1920 档排版零改动。

**运行时开销为零**：不注册 `resize` 监听（cohtml 不保证派发）、不开定时器，只在渲染期读一次
（面板每收到一帧快照都会重渲染，窗口变化最多晚一帧生效）。第一版曾用 700ms 轮询，已删除——
定时器给面板引入的额外重渲染会让 `React.memo` 的子组件捕获到不同时机的 props，见 §6。

---

## 2. compact 档规则清单（20 条，只在前两档之外生效）

| # | 选择器（实际生效于 `[data-fx-size="compact"]` 下） | 原值 | compact 新值 | 为什么必须改 |
| --- | --- | --- | --- | --- |
| 1 | `.body` | 单行 flex（`flex:1 1 auto; min-width:0`） | `flex-direction:column; overflow-x:hidden; overflow-y:auto` | 原版内容宽 1440（左640+右800）> 1250 ⇒ 中栏被压成 50px，价格/盘口/K 线逐字竖排（40 处）+ 面板被裁 313px |
| 2 | `.colLeft` | `flex:0 0 640px` | `flex:0 0 auto; width:100%; height:42vh; min-height:240px; border-right:0; border-bottom:1px` | 堆叠后每栏独占整宽，内容不再被压 |
| 3 | `.colCenter` | `flex:1 1 auto; min-width:0` | `flex:0 0 auto; width:100%; height:52vh; min-height:300px` | 同上（栏内自滚动不变） |
| 4 | `.colRight` | `flex:0 0 800px` | `flex:0 0 auto; width:100%; height:56vh; min-height:320px; border-left:0; border-top:1px` | 同上 |
| 5 | `.topBar` | `gap:23px; height:75px; overflow:hidden; padding:0 25px` | `flex-wrap:wrap; height:auto; min-height:75px; overflow:visible; padding:8px 15px; gap:8px 15px` | 指数条需 1545px，1250 档只分到 92px ⇒ 被裁 1453px |
| 6 | `.topBarLeft` | `flex:1 1 auto; min-width:0` | **与原值相同**（显式重申） | 唯一一条冗余规则：换行时的收缩兜底；如认为多余可删 |
| 7 | `.indexBlock` | `flex:1 1 auto; gap:23px; overflow:hidden` | `flex:1 1 100%; flex-wrap:wrap; gap:6px 15px; overflow:visible` | 让指数条独占一行并自行换行 ⇒ 一个字段都不裁 |
| 8 | `.orderBar` | 单行 `gap:10px 30px; padding:12px 30px` | `flex-wrap:wrap; gap:8px 15px; padding:10px 15px` | 下单主行需 1533px，1250 只有 1220 ⇒ 大按钮被裁 |
| 9 | `.orderMain` | `flex:1 1 auto; width:100%; gap:30px` | `flex-wrap:wrap; justify-content:flex-start; gap:10px 15px` | 下单区两行化 |
| 10 | `.orderQty` | `min-width:520px` | `flex:1 1 380px; min-width:300px` | 拖动条下限 520 放不进一行 |
| 11 | `.orderPreview` | `flex:0 1 800px; width:800px; min-width:240px` | `flex:1 1 220px; width:auto; min-width:200px` | 800px 基准在紧凑档一行放不下 |
| 12 | `.orderAction` | `flex:none; width:425px` | `flex:0 0 300px; width:300px` | 给数量/预览让出宽度 |
| 13 | `.impactNote` | `flex:none` | `flex:1 1 200px` | 玩法提示落到第二行 |
| 14 | `.metricCell` | `width:25%` | `flex:1 1 45%; width:auto; min-width:0` | 每行 2 格（1250 下每格约 610px，`$25,000,000.00` 只需 186px） |
| 15 | `.tabPanel` | 无 `overflow-x` | `overflow-x:auto` | 页签内固定宽块的横向兜底 |
| 16 | `.colLeftInner` | `flex:none; width:100%` | `flex:1 1 auto; width:auto; min-width:0` | 自绘滚动条 15px+1px 叠上去 ⇒ 行内容 1236 > 1220（每场景 2 处 = 40 处） |
| 17 | `.exchangeMetrics` | 单行 `gap:30px` | `flex-wrap:wrap; gap:8px 30px` | 交易所页 5 个指标放不下 |
| 18 | `.exchangeMetrics .quoteStat` | `min-width:115px` | `min-width:165px` | `$1,234,567.89` 需 165px（实测 121/165，12 处） |
| 19 | `.accountGrid .smallStat` | `min-width:115px` | `min-width:190px` | `$5,000,000,000.00` 需 179px（实测 174/179，3 处） |
| 20 | `.factorGrid` | 无 `box-sizing` | `box-sizing:border-box` | `width:100% + padding 40px` = 1275 > 1235（被裁 6 处） |

**字号没有降**：面板已有「界面缩放」设置（`uiScalePercent`，等比缩放整块面板），再叠加字号
调整会得到无法预期的字重/行高；实测紧凑档违规全部来自**宽度分配**，不是字号过大。

---

## 3. standard 档的 3 组规则（**已写好、玩家暂不启用**）

玩家硬要求「任何改动不得改变原有界面排版」，1920×1080 是日常尺寸 ⇒ 该档必须逐项零改动。
因此下面 3 组规则**没有落盘**（styles.css 里不存在），仅存档备用。启用方式：整段复制进
`ui\src\exchange\styles.css` 末尾，**必须保留 `[data-fx-size="standard"]` 前缀**，
且 `ExchangeApp.tsx` 里的 `fxRootAttrs()` 要同步改成在 standard 档也返回属性。

```css
/* ===== standard 档（1920×1080 日常尺寸）：玩家暂不启用 =====
 * 作用：清掉 1920 档 228 处「原版排版自身」的溢出。
 * 代价：会改变 1920 档的顶栏高、下单区行数与网格列数 ⇒ 与「原版排版零改动」冲突。
 */

/* ① 顶栏换行 + 指数条整行（清 20 处 clipText：indexBlock 1545 → 593）
 *    代价：顶栏高度 75 → 约 120px。 */
[data-fx-size="standard"] .topBar {
  flex-wrap: wrap;
  height: auto;
  min-height: 75px;
  overflow: visible;
  padding: 8px 25px;
  gap: 8px 23px;
}
[data-fx-size="standard"] .indexBlock {
  flex: 1 1 100%;
  flex-wrap: wrap;
  gap: 6px 23px;
  overflow: visible;
}

/* ② 下单区两行化（清 20 处 spillText：orderMain 需 1533，只有 1148）
 *    代价：下单区高度约 100 → 200px，body 相应变矮。 */
[data-fx-size="standard"] .orderBar {
  flex-wrap: wrap;
}
[data-fx-size="standard"] .orderMain {
  flex-wrap: wrap;
  justify-content: flex-start;
  gap: 10px 20px;
}
[data-fx-size="standard"] .impactNote {
  flex: 1 1 100%;
}

/* ③ 关键数据网格 4 格一行 → 每行 3 格（清 118 处 spillText：cell 156 vs 金额 186）
 *    代价：网格列数 4 → 3（左栏变成 6 行），这是直接改「网格列数」。 */
[data-fx-size="standard"] .metricCell {
  flex: 1 1 30%;
  width: auto;
  min-width: 0;
}
```

> 另有一条与布局无关、可单独启用的（不动顶栏/下单区/网格列数，只消 16px 自绘滚动条溢出）：
> `[data-fx-size="standard"] .scrollBar { box-sizing: border-box; }`
> —— 它把 15px+1px 的 content-box 改成 border-box，滚动行 640 → 624。若只想「悄悄修掉
> 16px 溢出」而不动任何版面，可只上这一条。

---

## 4. 测量结果（`ui\tools\panel-measure\measure.cmd`，每档 20 场景）

场景 = 右栏 9 个页签 ×（满数据 / 稀疏数据）+ 市银行窗口（满 / 稀疏）。

| 档 | 视口 | 改动前 | 改动后 |
| --- | --- | --- | --- |
| 1280×800 | 1250×705 | **608** | **0** |
| **1600×900** | 1570×805 | （未测，中栏被压） | **0** |
| **1680×1050** | 1650×955 | （未测，中栏被压） | **0** |
| 1920×1080 | 1890×985 | 228 | **228**（逐场景逐 key 完全一致） |
| 2560×1600 | 2530×1505 | 190 | **168** |

- `standard` / `wide` 两档是「玩家接受的取舍」：228 / 168 处全部来自**原版排版本身**
  （`indexBlock` 被裁、`.metricCell` 长金额、`.orderMain` 溢出、自绘滚动条 16px、
  交易所/债券页固定宽块），修它们必然改版面 ⇒ 按玩家要求保持现状。
- 1920 档 228 → 228：`Compare-Object` 对「场景 + 违规 key」做集合比较，差异 **0 行**。
- 1280 档修掉的族：`distRow`(120) / `metricCell`+`strong`(118) / `bookRow`(60) /
  `orderMain`+`orderBar`(40) / `periodBar`(20) / `verticalText blockSub`(20) /
  `chartSection`(20) / `body`(20) / `indexBlock`(20) / `panel`(20) / `topBarLeft`(20) /
  `scrollRow`+`scrollHost`(40) / `smallStat`+`quoteStat`+`factorGrid`(19)。

其他三个工程（本轮**一行未改**，实测本来就在紧凑档 0 违规 ⇒ 「最小必要规则 = 0 条」）：

| 工程 | 1280 | 1920 | 2560 | 断言 |
| --- | --- | --- | --- | --- |
| 金融监管 ExchangeExtension | 0 | 0 | 0 | 15 全过，PASS |
| 市民金融 CitizenFinance | 0 | 0 | 0 | 12 全过，PASS |
| 自然灾害 NaturalDisaster | 0 | — | — | 217 全过，PASS |

截图（`ui\tools\panel-measure\_shot_<size>_<scene>.png`，`scene = main / bank`）：
1280×800、1600×900、1680×1050、1920×1080、2560×1600 各两张。

---

## 5. wide / 1920 一致性证据

1. **CSS**：20/20 选择器带 `[data-fx-size="compact"]` 前缀；构建产物
   `dist\FinanceExchange\FinanceExchange.css` 里实测形如
   `[data-fx-size=compact] .body_VmZ{...}`，追加段内**没有一条裸选择器**。
2. **DOM**：`fxRootAttrs()` 对非 compact 返回 `{}` ⇒ 1890 / 2530 档根容器**没有**
   `data-fx-*` 属性（`_dom_*.txt` 可查）。
3. **1920 档关键几何逐项对比**（`measure.cmd` 的 diag）：

| 名称 | 改动前 | 改动后 |
| --- | --- | --- |
| `.topBar` 高 | 75 | 75 |
| `.colLeft` / `.colCenter` / `.colRight` 宽 | 640 / 450 / 800 | 640 / 450 / 800 |
| `.metricsGrid` / `.metricCell` | 624 / 156（每行 4 格） | 624 / 156（每行 4 格） |
| `.orderBar` 高 / `.orderMain` 宽 | 304 / 1148 | 304 / 1148 |
| 违规条数 / key 集合 | 228 | 228（逐条一致） |

4. **2560 档**：`topBar 75`、`640 / 1090 / 800`、`metricCell 160`（4 格）、`orderBar 257`
   与改动前逐项相同；同口径 71 行 diag 对比曾得到 **0 行差异**。

---

## 6. 已知的测量噪声（**不是样式差异**）

`OffsetScroll` 的自绘滚动条是否挂载，由 `contentHeight` 的 **500ms 轮询**与审查采样点
（约 900ms）竞争决定 ⇒ 同一个视口在不同构建/不同次运行里会差出一族违规或几像素位移：

- **2560 档 190 → 168**：差的 22 处全是「左栏自绘滚动条 15px+1px」这一族
  （`scrollRow` / `scrollHost`）。2530 档左栏高 1173px，内容高正好在阈值附近。
- **1920 档中栏内层 +21px**（`quoteTop` y 153 → 174，`bookRow` 603 → 624，`distRow` 1640 → 1661，
  宽度全部不变）：集合竞价条多折一行所致，同样来自宽度 1–16px 的差异。

对照证据：① 2530 / 1890 档 DOM 无任何 `data-fx-*` 属性、20 条规则全部 compact 作用域；
② 把源码整文件回滚到改动前重测，1920 得 153（与最初基线一致）；③ 同一份最终构建连跑
3 次，2560 得 168/168/168（删掉 700ms 轮询之前是 190/190）。

> 结论：这两处差异属于**测量工具的时序竞争**，不随样式规则变化；但它们是审查工具的
> 已知缺陷，做逐像素对比时应当同一构建连跑两次取稳定值。

### 6.1 「2560 档中栏变宽到 ~1200」的排查结论（2026-10-27 复核）

有人报「2560 档 `colCenter` 从 1090 → ~1200」并怀疑 compact 段泄漏到 wide 档。复核结果：
**在当前构建上不复现，`colCenter` 恒为 1090。**

关键不变式（原版三栏是固定分区，`body` / `panel` 都没有内边距）：

```
colLeft(640) + colCenter(?) + colRight(800) = innerWidth
⇒ colCenter = innerWidth − 1440        （与 clamp/阈值无关，恒成立）
```

实测（同一构建、同一 harness）：

| 窗口 | 视口 innerWidth | colLeft | **colCenter** | colRight | 合计 |
| --- | --- | --- | --- | --- | --- |
| 2560×1600 | 2530 | 640 | **1090** | 800 | 2530 ✓ |
| 2680×1600 | 2650 | 640 | **1210** | 800 | 2650 ✓ |

⇒ 「~1200」对应的是**约 2650 宽的视口**（不同 Edge 版本/截图工具的实际视口不同，
或取的是 2680 那档），不是样式被改。K 线宽度 = `colCenter − 50(内边距) − 16(自绘滚动条)`
= **1024**，与开工前基线逐像素相同；`.chartSection { padding: 2px 25px 0 }` 与
`.candleSvg { width:100%; height:620px }` 也逐字未变（视觉线只换了颜色）。

**wide 档为什么不可能被命中**：① DOM 里 `data-fx-*` 命中 **0**（`fxRootAttrs()` 对非 compact
返回 `{}`）；② 20/20 选择器都要求 `[data-fx-size="compact"]`，属性不存在 ⇒ CSS 层不匹配；
③ 构建产物 `dist\FinanceExchange\FinanceExchange.css` 逐条核对过。

**同一档里唯一真实的变化**（与规则无关）：bank 场景下左栏内部 `colLeftInner` 624 → 639
（+15px）。原因是左栏内容高 1173 = 可用高 1173 ⇒ `OffsetScroll` 判定「无需滚动条」⇒ 那 15px
被内容吃掉（也就是 §6 说的「滚动条挂载」家族），顺带消掉了 22 处 `scrollRow`/`scrollHost`
违规 ⇒ 2560 档违规数 190 → 168。**连跑 3 次稳定为 168 / 1090 / 639**，是可复现的构建态，
不是随机抖动。

---

## 7. harness 变更与那个静默 bug

`ui\tools\panel-measure\entry.tsx`：

1. **修 bug**：`assert(…, count === 8, …)` 之后有 `if (count !== 8) return;`。
   右栏实际是 **9** 个页签（新增「挂单」/「债券」）⇒ 断言恒失败 ⇒ **每个场景都在第一屏
   就 `return`，后面 18 个场景（9 页签 × 2 数据集）从来没被测过**。
   历史文档里写的「18 场景/档」其实只有 **2 个**真跑了（旧口径的三档数字 58 / 20 / 18 就是
   这么来的）。现改为 `count >= 8` 且按**实际数量**遍历。
2. **新增截图模式**：`index.html?shot=main` / `?shot=bank` —— 只渲染面板就停，
   配合 `ui\tools\panel-measure\shots.ps1`（`shots.cmd`）用 `msedge --screenshot` 逐档出图。

---

## 8. 教训（本轮事故）

**不要用整文件 `Copy-Item` 做 A/B 回滚。** 为了证明「1920 档几何逐项相同」，本轮把
`styles.css` / `ExchangeApp.tsx` 临时换回开工备份、再换回自己的版本；这两次整文件覆盖之间，
视觉线写进 `styles.css` 的配色与另一条线写进 `ExchangeApp.tsx` 的页签改动被冲掉了
（`#3d7eff` 一度归零、`TABS` 回到 9 项）。

正确做法：
- 有 git 就用 `git stash` / `git worktree`；没有 git 时**只替换自己的段**（例如把 compact
  段单独放在一个可摘除的区块里，A/B 只 diff 那一段），绝不整文件覆盖；
- 本文件的 compact 段因此**必须是可独立摘除的**：从 `8. 窗口自适应` 注释头到文件末尾的
  「字号不降」说明为止，删掉后 `styles.css` 应回到原样（已核对：现有文件 = 3892 行原件 +
  追加段，被删行 0）。

> 遗留小事：`styles.css` 中该段首部注释仍写「宽 < 1400」，代码已是 **1880**。因视觉线正在
> 同一文件上作业，本轮没有再动那个文件；下次合入时把那一行注释改成 1880 即可。

---

## 9. 如何启用 / 摘除 / 调阈值

- **调阈值**：只改 `ui\src\shared\fxSize.ts` 的 `FX_COMPACT_MAX_WIDTH` / `FX_COMPACT_MAX_HEIGHT`
  / `FX_WIDE_MIN_WIDTH` / `FX_DENSE_MAX_HEIGHT`，样式表不用动。
- **摘除自适应**：删掉 `styles.css` 末尾 `8. 窗口自适应` 整段，并把 `ExchangeApp.tsx` 里两处
  `{...fxAttrs}` 删掉即可（`fxSize.ts` 可留可删）。
- **只在某些窗口生效**：把 `fxAttrs` 只挂到对应根容器（例如只给银行窗口）。
- **验证**：
  ```cmd
  ui\tools\panel-measure\measure.cmd                                rem 1280/1920/2560
  ui\tools\panel-measure\measure.cmd -Tiers 1600x900                rem 单档（cmd 下逗号不分档）
  ui\tools\panel-measure\shots.cmd                                  rem 逐档截图（main + bank）
  ```
