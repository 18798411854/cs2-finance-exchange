# 视觉收敛（去 AI 味）· v0.5.5

纯视觉改造：**颜色 / 字重 / 行距 / 圆角 / 阴影 / 透明边框**。
没有新增任何 `width / height / padding / margin / flex / display / position` 声明；
内层边框宽度仍是 1px，只把颜色转透明。**1920 / 2560 两档关键几何逐项一致（±0px）**。

## 1. 配色表（唯一强调色 = 蓝）

| 用途 | 改造前 | 改造后 |
| --- | --- | --- |
| 主背景 | `#12171a` / `#151b1f` | `#14181c` |
| 次级面板 | `#171d21` / `#1b2328` / `#101619` | `#1a1f24` |
| 分隔线 | `#2b3439` / `#2f3a40` / `#232d33` | `#262c33` |
| 表单 / 按钮描边 | `#3a464d` / `#46555e` | `#303740` |
| 主文字 | `#eef3f4` / `#d5dde0` / `#c8d2d6` | `#e6e9ec` |
| 次文字 | `#8fa0a8` / `#9fadb3` / `#a8b5ba` | `#8b949e` |
| 弱化 | `#71828b` / `#66767e` / `#7d8d95` | `#5c6773` |
| **强调（唯一）** | 金 `#f0b44c` `#f3c873` `#b8862f` + 红 `#e2453c` + 青 `#7cc4ff` | **蓝 `#3d7eff`** |
| 上涨（A 股：红） | `#ff5b5b` | `#e5484d` |
| 下跌（A 股：绿） | `#26c281` | `#2fa84f` |
| 危险（平仓 / 关闭 / 校验失败） | 红底 `#e2453c` / `#2a1f1f` | 红字 `#e5484d` + 红边 `#4a2b2b`（无红底） |
| 警示（低饱和，仅灾害 / 交割 / 风险档） | `#ffc857` / `#d9a34a` | `#c08a3e` |
| 数据进度条 | 红渐变 / 金渐变 | 中性 `#3a4552`；滑条填充 `#2b333c`、滑块 `#3d7eff` |

强调色引用计数（旧金/旧品牌红/青色 vs 新蓝）：

| 文件 | 旧强调色引用 | 新蓝引用 | 旧金/青 rgba |
| --- | --- | --- | --- |
| `exchange/styles.css` | 65 → **0** | 0 → 47 | 15 → 0 |
| `extension/styles.css` | 22 → **0** | 0 → 15 | 0 → 0 |
| `naturaldisaster/styles.css` | 4 → **0** | 0 → 14 | 22 → 0 |
| `citizen/styles.css` | 4 → **0** | 0 → 3 | 0 → 0 |

1920 截图里"金色连通块" 8 → 1（残留 140px 是文字边缘抗锯齿，不是设计色）。

## 2. 字号 / 字重 / 行距

* **字号一律未改（±0px）**：本 UI 的设计基准是 2560 画布（正文 16–19px、标题 21–28px、大数字 30–65px），
  按 1920 的 CSS 像素看已相当于常规 12–13px 正文，再往下调会与"布局零改动"冲突。
* 字重收敛（去"仪表盘截图"感）：大数字 900→800；标题 800→700；表头 / 页签 / 按钮 / 标签 800→600。
* 行距：表格行 `.tableRow / .tableHead / .fillGrid` = 1.35；说明段落 = 1.5；
  `.previewHint` **保持 1.3**（改成 1.5 会把下单区撑高 6px ⇒ 回退）。
* 字距：四份文件原本就没有 `letter-spacing`，本次**未新增**（= 0）。
* 字体族：**未新增任何 `font-family`**（cohtml 会让中文变方框）。

## 3. 去掉的效果

* `.orderBar` 阴影 `0 -6px 18px rgba(0,0,0,.4)` → 无（只留 1px 分隔线）。
* `.live` 发光 `box-shadow: 0 0 0 3px rgba(38,194,129,.15)` → 无。
* 三处 `linear-gradient`（交易所收益 / 市民持仓 / 数量条）→ 纯色。
* 银行窗口顶栏按钮 `outline: 2px solid #ffd777`（霓虹描边）→ `1px solid #303740`。
* 圆角 3 / 5 / 6px → 统一 4px。
* 内层"框套框"（盘口行 / 费用行 / 事件卡 / 待审行 / 交割行 / 成对格子 / 龙虎榜卡 / 交易中心块 / 银行状态行）
  边框转透明，改用底色差 + 分隔线。
* `.assetItemActive` 金色左侧标 → 蓝色 2px 标（`inset 3px 0 #3d7eff`）。

## 4. 三档测量（panel-measure，真实渲染）

| 档位 | 改前 | 改后 | 结论 |
| --- | --- | --- | --- |
| 1280×800（视口 1250×705） | 608 | **0** | 不作为本线功劳：自适应线在本轮把 compact 档接到面板根节点，自带单栏堆叠 |
| 1920×1080（视口 1890×985） | 228 | **228** | 违规**类型集合完全相同**（15 类，无新增） |
| 2560×1600（视口 2530×1505） | 190 | **168** | 少 2 类（数字字重 800→700 后 `$1,234,567,890.12` 变窄，不再溢出），无新增 |

违规项数量 **没有增加**；1920 档为同一批既有问题（原版排版固有：4 列关键数据格长金额溢出等）。
页签断言 8/8 通过（改前基线也是在通过状态下取的，全部页签都审到）。

## 5. 1920 关键几何对照（改前 → 改后，±0px）

| 容器 | 改前 w×h | 改后 w×h |
| --- | --- | --- |
| PANEL | 1890×985 | 1890×985 |
| topBar（顶栏高） | 1890×75 | 1890×75 |
| colLeft / colCenter / colRight（三栏宽） | 640 / 450 / 800 | 640 / 450 / 800 |
| metricsGrid / metricCell（4 列网格） | 624×320 / 156×79 | 624×320 / 156×79 |
| orderBar（下单区宽） | 1890×304 | 1890×304 |
| orderMain / orderQty / orderAction | 1148 / 520 / 425 | 1148 / 520 / 425 |
| tableRow / bookRow / assetItem | 783×51 / 384×38 / 624×48 | 783×51 / 384×38 / 624×48 |
| tabBar / tabBarButton / tabBadge | 799×55 / 89×54 / 68×25 | 799×55 / 89×54 / 68×25 |

2560 档同样逐项一致（2530×1505、顶栏 75、三栏 640/1090/800、下单区 2530×257 等）。

## 6. 验收

| 项 | 结果 |
| --- | --- |
| `build-all.cmd` | 0 error（C# 0 warning/0 error；主 UI + 市民 UI webpack compiled；两个子工程 build-all 也是 0 error + webpack compiled ⇒ 四个 UI compiled） |
| `check-cohtml`（四工程） | PASS ×4 |
| `verify-snapshot` | PASS（**316 keys**，exit 0；任务书写的是 298，本轮别线新增了快照字段） |
| `run-domain-tests` | exit 0（主 5599、监管 1430、灾害 973、建筑 289；任务书写的是 5489，本轮别线新增了用例） |

## 7. 文件

* `ui/src/exchange/styles.css`（末尾追加"0.5.5 · 视觉收敛"段，位于自适应线 `[data-fx-size=...]` 段之后）
* `subprojects/ExchangeExtension/ui/src/extension/styles.css`
* `subprojects/NaturalDisaster/ui/src/naturaldisaster/styles.css`
* `citizen-ui/src/citizen/styles.css`
* 内联颜色（仅颜色字面量，共 61 处）：`LoanApprovalSection.tsx`、`CitizenLoanBook.tsx`、
  `AuctionQuoteSection.tsx`、`MergerTab.tsx`。**未动** `ExchangeApp.tsx` / `AuctionPanel.tsx` / `SealedOrder*`（别线在改）。
* 截图：本目录 `before-*` / `after-*` / `compare-*` / `evidence-up-down.png`
