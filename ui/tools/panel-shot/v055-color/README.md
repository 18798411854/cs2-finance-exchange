# 0.5.5 · 颜色补丁 ② + 收尾补丁 ③④

**②** 分时 K 线整条按涨跌变色 + 滑块提亮（只改颜色 / 描边）。
**③** 市银行「期限」滑块表头 `数量` → `期限`（只补 `label` 文案）。
**④** 分时/蜡烛图时间轴标签不再压量柱（只改 SVG 内部绘制坐标）。

版本号保持 0.5.5，零面板布局几何改动。

| 项 | 值 |
| --- | --- |
| 涉及文件 | `ui/src/exchange/styles.css`（5 处）、`ui/src/exchange/ExchangeApp.tsx`（7 处） |
| 新增文件 | `ui/tools/panel-shot/shot-color.ps1`、本目录（截图工具 + 证据） |
| 未碰 | C# 任何文件、快照键、`ExchangeApp.tsx` 之外的组件、其它三份 `styles.css`、`docs/`、版本号 |
| 几何证据 | panel-measure 1920×1080 全量 71 行 × 8 字段 **0 处不同**；像素 diff 只落在「K 线区 + 三个滑块」 |

---

## 1. 分时 K 线整条按涨跌变色

### 现状（改前）
`分时` 折线的颜色由 **SVG 的 `stroke` 决定**（不是 CSS 变量/父级 color 继承），
原 `.closeLine { stroke: #3d7eff }` 是固定蓝 ⇒ +10.00% 时线也是蓝的；
而且分时图**本来没有任何面积填充**（只有 `<line>` 拼的折线 + 下方量柱）。

### 改法（stroke 由内联元素上的类名决定）
```
ExchangeApp.tsx
  ├─ 新增 dayTrend(asset)  → +1 / 0 / -1
  ├─ CandleChart 新增 direction 入参
  ├─ 整条折线统一用 closeLineClass（= .closeLine + .closeLineUp / Down / Flat）
  └─ 分时模式新增 <polygon className={closeAreaClass} points={closeAreaPoints}/>
调用点：<CandleChart ... direction={dayTrend(selectedAsset)} />
```
* **判定基准**：当日涨跌 = 现价 vs 昨收，即 K 线上方那个涨跌幅的正负。
  取值顺序 `change` → `price` vs `previousClose` → `changePercent`，全部是**快照原有字段**，
  **没有新增任何快照键**（316/319 键数与本次改动无关）。
* **整条一个颜色**，不是逐段按斜率：`direction` 在组件里算一次，所有 `<line>` 共用同一个类。
* **面积**：`<polygon>` 的底边固定在价格轴基线（`priceBottom`），与折线同色、12% 透明度。
  这是**新增的一层填充**（改前没有面积）；`viewBox` / `candleSvg` 的 620px 高度 /
  线宽 `stroke-width: 1.6` / 折点坐标全部不变 ⇒ 布局几何零改动。若玩家不想要面积，
  删掉 `<polygon ... />` 这一行即可回到"只有线"。

| 状态 | 折线 `stroke` | 面积 `fill` |
| --- | --- | --- |
| 涨（`change > 0`） | `#e5484d` | `rgba(229, 72, 77, 0.12)` |
| 跌（`change < 0`） | `#2fa84f` | `rgba(47, 168, 79, 0.12)` |
| 平（`= 0`，含全部字段无效） | `#8b949e` | `rgba(139, 148, 158, 0.12)` |

**为什么 0% 用中性灰而不是蓝**：蓝 `#3d7eff` 在整套 UI 里是「强调 / 可操作」色
（主按钮、选中框、已填充滑块都用它）。横盘时用蓝会让"没有方向"看着像"处于强调态"，
灰色（次文字色）语义上就是"无方向"。灰也不与红/绿撞色。

### 蜡烛图 / 量柱（要求里的"确认"项）
* 日K / 周K / 5–60 分：`.candleUp { fill:#e5484d }`、`.candleDown { fill:#2fa84f }`，
  影线同色 ⇒ **本来就是涨红跌绿，未改**（见 `evidence-4-dayk-flat.png` 左图）。
* 量柱：`.volumeUp rgba(229,72,77,.70)` / `.volumeDown rgba(47,168,79,.70)`
  ⇒ **同色规则，本来就对，未改**（分时模式下也是逐根按自身涨跌着色）。

## 2. 拖动条（滑块）提亮

所有滑块（数量 / 杠杆 / 金额 / 市民贷款利率 / 期限 / 债券面值）都是同一个
`DragSlider` 组件 → 同一套类名，改一处覆盖全部。

| 部件 | 改前 | 改后 | 几何 |
| --- | --- | --- | --- |
| 滑轨 `.dragTrack` 底 | `#14181c` | `#3f4a57` | `height:38px` / `border-radius:4px` 不变 |
| 滑轨描边 | `1px #303740` | `1px #4a5663` | 边框宽度仍 1px |
| 已填充 `.dragFill` | `#2b333c` | `#3d7eff` | `top/bottom/left/圆角` 不变 |
| 滑块 `.dragThumb` | `#3d7eff` + `2px #1a1f24` | `#ffffff` + `1px #0d1116` | 外框 18×43、`top:-3px`、`margin-left:-9px` 不变 |
| 滑块刻度文字 `.ratioLabel` | `#5c6773` | `#8b949e` | `font-size:15px` / `font-weight:700` 不变 |

* `25% / 50% / 75% / 最大`、`1 千 / 1 万 / 10 万 / 100 万`、`重置` 这些 `<button>`
  **早就是 `#8b949e`**（0.5.5 视觉收敛的"次级按钮统一"段），所以本轮不必动；
  滑块块里唯一的 `#5c6773` 是前缀 `数量快捷`，按要求提到 `#8b949e`。
* 一个 QoL 副作用：`#ffffff` 滑块放在蓝色填充上，填充到 0% / 100% 两端时
  也能看清滑块边界（原来蓝滑块压在蓝填充上会糊成一片）。

## 3. 证据（本目录）

| 文件 | 内容 |
| --- | --- |
| `evidence-1-chart-up.png` | 分时 +10.00%：改前蓝线 → 改后红线 + 红面积 |
| `evidence-2-chart-down.png` | 分时 -3.00%：改前蓝线 → 改后绿线 + 绿面积 |
| `evidence-3-sliders.png` | 下单区 数量 / 杠杆：改前 → 改后（上下对照） |
| `evidence-4-dayk-flat.png` | 日K 蜡烛涨红跌绿（未改）+ 分时 0% 中性灰 |
| `evidence-5-bank-sliders.png` | 市银行窗口 利率 / 期限 / 金额 三个滑块 |
| `evidence-6-axis-label.png` | 补丁④：2560 档时间轴不再压量柱（改前 / 改后） |
| `evidence-7-bank-term-label.png` | 补丁③：期限条表头「数量」→「期限」（改前 / 改后） |
| `geo-1920-report.md` | 1920×1080 关键几何改前 == 改后（全量 71 行 × 8 字段，0 不同） |
| `build-all-final.log` | `build-all.cmd` 原始输出（exit 0） |

机读颜色证据（`msedge --dump-dom` 读 `#shot-state`，computed style）：

```
dir=up    line stroke rgb(229, 72, 77)  stroke-width 1.6px  area rgba(229, 72, 77, 0.12)
dir=down  line stroke rgb(47, 168, 79)  stroke-width 1.6px  area rgba(47, 168, 79, 0.12)
dir=flat  line stroke rgb(139, 148, 158)                   area rgba(139, 148, 158, 0.12)
track  bg rgb(63, 74, 87)  border 1px rgb(74, 86, 99)  rect 384×38   (与改前同尺寸)
fill   bg rgb(61, 126, 255)
thumb  bg rgb(255, 255, 255)  border 1px rgb(13, 17, 22)  rect 18×43  (与改前同尺寸)
```

像素级"只改了这些地方"（`before/` vs `after/` 同机同尺寸）：

```
1920×1080 主面板   差异像素 30075 / 2073600 = 1.45%，bbox = (318,859)-(770,1034)  ← 只有滑块块
2560×1600 分时图   差异区域：K 线绘图区 + 数量滑轨 + 杠杆滑轨 + 「数量快捷」文字
                   其余像素完全相同（无任何位移 / 重排）
```

## 4. 截图怎么复现

```powershell
# 中栏滚到 K 线 + 造 +10% 场景
ui\tools\panel-shot\shot-color.ps1 -Query "scene=main&dir=up&scroll=chart" `
    -Out ui\tools\panel-shot\v055-color\after\chart-up-2560x1600.png -Width 2560 -Height 1600
# 造 -3% 场景（绿色）
... -Query "scene=main&dir=down&scroll=chart" ...
# 日K（验证蜡烛配色）
... -Query "scene=main&dir=up&period=%E6%97%A5K&scroll=chart" ...
# 计算色机读证据
ui\tools\panel-shot\shot-color.ps1 -Query "scene=main&dir=up" -DumpDom
```
`shot-color.ps1` 只扩展了截图页（`shot.tsx`）的 query：`dir=up|down|flat`、`period=…`、
`scroll=chart`，**没有改任何 UI 组件**，默认 `?scene=main` 的行为与原 `shot.ps1` 一致。

## 5. 验收（原文数字，本机实测）

| 项 | 结果 |
| --- | --- |
| `build-all.cmd` | **exit 0**：C# 两个工程 `0 Warning(s) / 0 Error(s)`；`cs2-finance-exchange-ui` + `cs2-citizen-finance-ui` 均 `webpack compiled successfully` ⇒ 四个 UI compiled |
| `check-cohtml`（四工程） | **PASS ×4**（root ui / ExchangeExtension / NaturalDisaster / citizen-ui，全部 exit 0） |
| `verify-snapshot` | **PASS（319 keys，exit 0，0 warning）** |
| `tests\run-domain-tests` | **exit 0**，`Domain smoke tests passed: 5871` |

> 键数/用例数说明：任务书写的是 **316 keys / 5599 用例**，但这棵树在我这一轮工作期间有**其它线在并行改 C#**
> （`ExchangeSnapshotWriter.cs` / `ExchangeStore.cs` / `Models.cs` / `DomainSmokeTests.cs` 的 mtime 都落在我这轮之内），
> 快照键 316 → 319、用例 5599 → 5871。**本轮 UI 改动没有碰任何 C#，也没有新增快照键**
> （`dayTrend` 只读 `change / price / previousClose / changePercent` 四个既有字段）。

### 时间线（并行线一直在改同一棵树，这里记清楚哪个数字来自哪一刻）

| 时刻 | 事件 |
| --- | --- |
| ~23:10 | ② 颜色补丁落盘（`styles.css` / `ExchangeApp.tsx`） |
| ~23:14 | 第一次 `build-all` 被**并行线的中间态**卡住（`delisted` 未登记）→ 等它落盘后重跑 PASS |
| 23:12 / 23:22 | panel-measure **改前 / 改后** 基线（这就是 `geo-*.json`，0 差） |
| ~23:23 | 全部证据截图（`before/` `after/`） |
| 23:24 / 23:31 | **并行线又改了** `styles.css` 与 `ExchangeApp.tsx`（2560 档中栏被它加宽 1090 → ~1200） |
| 23:30–23:31 | 最终四项验收：`build-all` exit 0、check-cohtml PASS ×4、verify-snapshot PASS(319)、domain 5871 |
| ~23:35 | 用**当前树**重新测量 1920：与改前基线 **71 行 × 8 字段仍 0 差**（`geo-current-1920x1080.json`） |

> 因此：`before/` `after/` 是**在同一棵树上只差本补丁**拍的 A/B 对照（这是最干净的证明）；
> 当前树在 2560 档因为并行线加宽了中栏，K 线更宽 —— 已补拍一张
> `after/chart-up-2560x1600-current-tree.png` 证明"标签仍不压量柱"，结论不变。
> **1920 验收档不受影响**：当前树实测仍是 顶栏 75 / 三栏 640-450-800 / 网格 156×79 / 下单区 304。

## 6. 补丁 ③ / ④（收尾，玩家批准后追加）

### ③ 期限条表头 `数量` → `期限`
`<DragSlider>` 的 `label` 不传时默认就是 `"数量"`（组件里 `label ?? "数量"`）。
期限滑块（`ExchangeApp.tsx` 里 `termDraft` 那一条）漏传 ⇒ 表头显示成「数量」。补 `label="期限"`。

**顺带全量核对 6 个 `<DragSlider>` 调用点**（grep 全仓，只有 `ExchangeApp.tsx` 用这个组件）：

| # | 位置 | 传入 label | 表头实际显示 | 结论 |
| --- | --- | --- | --- | --- |
| 1 | 下单区数量 | 未传（默认） | 数量 | ✓ 正确 |
| 2 | 下单区杠杆 | `"杠杆"` | 杠杆 | ✓ |
| 3 | 市民贷款利率 | `"市民贷款利率"` | 市民贷款利率 | ✓ |
| 4 | **期限** | **漏传 → 默认「数量」** | **数量 ✗** | **本轮已修 → 期限** |
| 5 | 金额 | `"金额"` | 金额 | ✓ |
| 6 | 债券面值 | `"发行面值" / "交易面值"` | 同左 | ✓ |

只改文案：「数量」与「期限」都是 2 个汉字，`bankRateRow` 的宽度/行高不变
（panel-measure 的 `bankRateRow` 行 0 差可证）。

### ④ 时间轴标签不再压量柱
改前：量柱底边 `viewHeight - padTop = 384`，标签基线 `viewHeight - 10 = 390`，
19px 字号向上占 ~16 单位 ⇒ 标签压在量柱下端（2560 档最明显）。

改后（**只改 SVG 内部绘制坐标**）：
```
axisLabelBand  = 26                 // 底部留给标签的带
volumeBottom   = viewHeight - 26    // 374  ← 量柱底边整体上移 10
maxVolumeHeight= volumeBottom - priceBottom - 6 = 56   // 原 58，最高柱不再顶到价格区
axisLabelY     = viewHeight - 6     // 394  ← 标签基线下移 4
```
`viewBox` 仍是 `0 0 1000 400`，`.candleSvg` 的 **620px 高度**、`.chartSection` 尺寸、
折线折点坐标全部不变 ⇒ 面板布局几何零改动（1920 档 panel-measure 仍 0 差，
`candleSvg` rect 机读仍是 `384×620`）。该修正对分时/5–60 分/日K/周K 同时生效。

## 7. 已知但**未改**

1. ~~市银行「期限」滑块表头显示成「数量」~~ → 已在补丁 ③ 修掉。
2. ~~分时图时间轴标签压量柱~~ → 已在补丁 ④ 修掉。
3. 分时图底部右侧「共 N 根 · 周期（按时间桶真实重采样）」图例文字与量柱所在高度接近，
   但那是 HTML 图例行（在 SVG 外），不重叠，未动。
