# UI 布局审查报告（发布前最后一轮）

> **⚠️ 2026-10-25 回退说明（玩家要求恢复原版排版）**
> 0.5.4 已把本报告 §3 主模组的第 **1–11** 条（全部「排版类」修复）逐条改回**改动前的原值**，
> `ExchangeApp.tsx` 里的 `IndexBar` 也移回「标题 → 指数条 → 右侧按钮」的原顺序。
> **第 12 条（零标的空状态早退）保留**：它不是排版改动，去掉会让新开局面板整块消失。
> 回退后 `ui\tools\panel-measure\measure.cmd -Tiers 1920x1080` 重新出现
> **20 处违规**（7 类：`.metricCell` 长金额溢出、顶栏 `.indexBlock` 被裁、下单区 `.orderMain` 溢出、
> 左栏自绘滚动条 16px 挤出），这是**玩家明确接受的取舍**，不要据此再改回去。
> 各条「原值 → 修复值 → 现恢复值」见 §3.1「回退清单」。

# 原审查正文（0.5.4 修复前 → 修复后）

版本：0.5.3（**未改动**）· 快照契约：277 键（**未改动**）· 结论：**四个 UI 在 1280 / 1920 / 2560 三档下
「文字重合 / 挤压 / 排版不合理」违规项 = 0**

审查方式：**不靠读 CSS 猜**。把真实组件 + 真实 CSS（同一份 css-loader 哈希配置）打进离线段，
用 `msedge.exe --headless=new --dump-dom` 在真实 Chromium 布局引擎里按三档窗口尺寸渲染，
再用 `getBoundingClientRect()` / `scrollWidth` / `clientWidth` 量真实像素后判定。

---

## 1. 判定规则（`ui\tools\panel-measure\audit.ts`，四个工程共用一份）

| 类别 | 判定 |
| --- | --- |
| `clipText` | `scrollWidth > clientWidth`（或 scrollHeight > clientHeight）且 `overflow` 是 hidden/clip ⇒ **内容真的被裁掉** |
| `spillText` | 宽度溢出但 `overflow: visible` ⇒ 内容画到盒外、**压住邻居** |
| `overlap` | 两个**普通流**兄弟元素矩形相交 > 4px²（绝对定位装饰件、SVG、transform 元素不计） |
| `verticalText` | 叶子文本 ≥3 行且每行 ≤4 字 ⇒ **逐字/逐词竖排** |
| `overflowViewport` | 元素 bottom 越过面板/视口，且沿途没有可滚动祖先（`overflow-y:auto/scroll` 或自绘滚动条契约 `.offsetViewport`） |
| `ellipsis`（信息项） | 带 `text-overflow: ellipsis` 的截断（资产名等**设计上就是省略号**，不计违规） |
| `zeroWidth`（信息项） | 宽 <4px 的可见文本盒（塌成 0 宽） |

## 2. 三档测量结果（修复前 → 修复后）

| UI | 1280×800（视口 1250×705） | 1920×1080（1890×985） | 2560×1600（2530×1505） |
| --- | --- | --- | --- |
| 主模组 FinanceExchange（18 场景/档） | **525 → 0** | **219 → 0** | **185 → 0** |
| 金融监管 ExchangeExtension（18 场景/档） | **90 → 0** | **54 → 0** | **54 → 0** |
| 市民金融 CitizenFinance（10 场景/档） | **26 → 0** | **12 → 0** | **12 → 0** |
| 自然灾害 NaturalDisaster（24 场景/档） | 0（初报 73 全为自绘滚动窗口的误报） | 0 | 0 |

主模组修复后：`243` 条断言全过（含"自绘滚动条契约：内容高就必须有滚动条"、四类违规为 0）；
监管 `15` 条、市民 `12` 条、灾害 `217` 条断言全过。

---

## 3. 主模组（`ui\src\exchange\styles.css` + `ExchangeApp.tsx`）

| # | 位置 / 真实类名 | 现象（实测数字） | 修复 |
| --- | --- | --- | --- |
| 1 | `.indexBlock`（顶栏大盘指数条） | 内容宽 **1545px**，顶栏只分到 **92 / 593 / 1094px**（1280/1920/2560）⇒ `overflow:hidden` 直接切掉 1453 / 952 / 451px：指数名+点位之后全丢 | 去掉硬裁，改成 `flex-wrap: wrap` 自己换行；`IndexBar` 移到 `topBarRight` **之后**（换行时独占第二行）；`.topBar` 改 `height:auto + min-height:75px + flex-wrap`，`.topBarLeft` 改 `flex: 0 1 auto`（原来 `1 1 auto` 会吃掉整行、导致顶栏 3 行 191px） |
| 2 | `.orderMain` / `.impactNote`（底部下单区） | 主行需要 **1533px**，1920 下只有 **1148px** ⇒ 溢出 **385px**，"买入"大按钮挂到面板外被切；1280 下更惨（508px） | `.orderBar` 两行化：`.orderMain { flex: 1 1 100% }`、`.impactNote { flex: 1 1 100%; min-width: 0 }`（那句玩法提示原本 `flex:none`，独占 652px） |
| 3 | `.orderQty` / `.orderAction` | 1280 档主行最小需求 1533 > 1220 ⇒ 仍溢出 | 拖动条下限 520 → 300px；大按钮列 `flex: 0 1 425px; min-width: 280px`（可收缩） |
| 4 | `.metricCell`（关键数据网格） | 4 列 × 25% ⇒ 格子可用宽 **126px**，而 `$25,000,000.00` 要 **186px**、`$1,234,567,890.12` 要 239px ⇒ 无空格可断的长数字**画到隔壁格子**（`strong` scrollW=186 / clientW=126） | 改 `flex: 1 1 250px; min-width: 250px`（左栏 640 下每行 2 格 ≈304px），`.metricsGrid` 原本就有 `flex-wrap` ⇒ 窄了自动退成 1 格一行 |
| 5 | `.scrollBar`（左栏自绘滚动条） | `width:15px + border-left:1px` 走 content-box ⇒ 实际占 16px，把行撑成 **640px** 而左栏只有 624px ⇒ 右边缘 16px（涨跌幅列）被 `.colLeft` 的 `overflow:hidden` 切 | 补 `box-sizing: border-box` |
| 6 | `.colLeftInner` | `flex:none; width:100%` + 15px 滚动条 ⇒ 行内容 **639/624** | 改 `flex: 1 1 auto; width: auto; min-width: 0` |
| 7 | `.tabBarButton` / `.tabBadge` | 角标 `display:flex` 是 `<button>` 里的块级子元素 ⇒ 被挤到第二行，按钮内容高 **57px** 而标签栏只有 55px（scrollH 57 / clientH 54）⇒ 角标下半截被裁 | 按钮改 `display:flex; align-items:center; justify-content:center`（文字与角标同行） |
| 8 | `.factorGrid`（城市因子页） | 缺 `box-sizing` ⇒ `width:100% + padding 40px` = **839px** 超出 799px 视口 ⇒ 右侧 40px 被裁 | 补 `box-sizing: border-box` |
| 9 | `.exchangeMetrics` / `.exchangeHeadline`（交易所页） | 5 个指标 `flex:none; min-width:115px` 而数值要 165px ⇒ headline **976px** 挤进 783px 视口，整块横向溢出被裁 | 指标 `flex-wrap` + `.exchangeMetrics .quoteStat { min-width: 175px }`；headline 允许换行（窄屏升级按钮落下一行） |
| 10 | `.accountGrid .smallStat` / `.bankOverview .smallStat` | `min-width:115/132px`，`$5,000,000,000.00` 要 **179px** ⇒ 溢出到隔壁 | `min-width: 190px`（超宽由 `flex-wrap` 换行承接） |
| 11 | `.colCenter`（三栏主体） | 1280 档：左 640 + 右 800 固定 ⇒ 中栏被挤成 **0 宽**，`quoteTop` 变成 0×970，价格/盘口/K 线**整块逐字竖排** | `.colCenter { min-width: 440px }` + `.body { overflow-x: auto; overflow-y: hidden }`：宽度不足时整块横向滚动，绝不把一列压成 0 宽 |
| 12 | `ExchangeApp.tsx`（零点快照） | `assets: []` 时 `selectedAsset === undefined`，渲染直接读 `selectedAsset.impactPercent / displayName` ⇒ TypeError ⇒ 错误边界把**整个面板**渲染成 null（"点了按钮但界面不出来"） | 在最后一个 hook 之后、主 return 之前加空状态早退分支（保留顶栏与关闭按钮）。**只加结构、不改业务逻辑** |

## 3.1 回退清单（0.5.4 → 0.5.4 之前的排版，玩家要求）

原值取自本报告各条「现象」列 + `release\publish.bak-0113\FinanceExchange\FinanceExchange.css`（改动前的构建产物）。

| # | 位置 | 原值（现恢复成） | 0.5.4 的修复值（已撤销） |
| --- | --- | --- | --- |
| 1 | `.indexBlock` | `display:flex; align-items:center; flex:1 1 auto; gap:23px; min-width:0; overflow:hidden` | `flex-wrap:wrap; gap:4px 23px; overflow:visible` |
| 1 | `.topBar` | `gap:23px; height:75px; overflow:hidden; padding:0 25px`（不加 `flex-wrap`） | `flex-wrap:wrap; gap:4px 23px; min-height:75px; padding:4px 25px` |
| 1 | `.topBarLeft` | `flex: 1 1 auto` | `flex: 0 1 auto` |
| 1 | `ExchangeApp.tsx` | `<IndexBar>` 在 `topBarLeft` 与 `topBarRight` **之间** | `<IndexBar>` 移到 `topBarRight` 之后 |
| 2 | `.orderMain` | `flex: 1 1 auto; width:100%; min-width:0; gap:30px`（无 `flex-wrap`） | `flex: 1 1 100%; flex-wrap:nowrap` |
| 2 | `.impactNote` | `flex: none` | `flex: 1 1 100%; min-width:0` |
| 2 | `.orderBar` | 单行（无 `flex-wrap`） | `flex-wrap: wrap`（两行化） |
| 3 | `.orderQty` | `min-width: 520px` | `min-width: 300px` |
| 3 | `.orderAction` | `flex: none; width:425px` | `flex: 0 1 425px; min-width:280px` |
| 4 | `.metricCell` | `width: 25%`（无 `flex` / `min-width`） | `flex: 1 1 250px; width:auto; min-width:250px` |
| 5 | `.scrollBar` | `width:15px`（content-box） | 加 `box-sizing: border-box` |
| 6 | `.colLeftInner` | `flex: none; width:100%; min-width:0` | `flex: 1 1 auto; width:auto` |
| 7 | `.tabBarButton` | `<button>` 默认（无 `display:flex`） | `display:flex; align-items:center; justify-content:center` |
| 8 | `.factorGrid` | `width:100%; padding:18px 20px`（无 `box-sizing`） | 加 `box-sizing: border-box` |
| 9 | `.exchangeHeadline` | `gap: 30px`（无 `flex-wrap`） | `flex-wrap:wrap; gap:10px 30px` |
| 9 | `.exchangeMetrics` | `gap: 30px`（无 `flex-wrap`） | `flex-wrap:wrap; gap:8px 14px` |
| 9 | `.exchangeMetrics .quoteStat` | 规则删除 | `min-width: 175px` |
| 10 | `.accountGrid .smallStat` | `min-width: 115px` | `min-width: 190px` |
| 10 | `.bankOverview .smallStat` | `min-width: 132px` | `min-width: 190px` |
| 11 | `.colCenter` | `min-width: 0`（无 440 下限） | `min-width: 440px` |
| 11 | `.body` | 无 `overflow-x/y` | `overflow-x:auto; overflow-y:hidden` |
| 12 | `ExchangeApp.tsx` 空状态早退 | **保留，未回退**（`if (!selectedAsset) { return … }`） | — |

## 4. 金融监管（`subprojects\ExchangeExtension\ui\src\extension\styles.css`）

| # | 位置 | 现象（实测） | 修复 |
| --- | --- | --- | --- |
| 1 | `.cellCode` / `.cellDay`（停牌/已上市清单、手动停牌列表） | 列宽全百分比（7% / 19%），卡片变窄后 `SKYH0` 只有 **43px**（需 65）、`第 742,652 天` 只有 **73px** ⇒ 压成 4 行逐字竖排（152 处） | 代码列 78px、日期列 132px、原因列 `flex:1 1 auto; min-width:160px`、操作列 110px；`.tableHead/.tableRow { min-width: 480px }` + `.tableScroll/.listScroll { overflow-x: auto }` 横向兜底 |
| 2 | `.panel.panelCompact`（小窗口模式） | 固定 1600×1000，实测在 1250×705 / 1890×985 视口下 right/bottom = 1600/1000 超出屏幕 ⇒ 右侧与底部被切 | 补 `max-width: 100vw; max-height: 100vh` |
| 3 | `.splitColSide`（法规页右栏） | 固定 `720px`，1280 档把左侧条文列压到 **192px** ⇒ `第 1 条 · 禁止场外配资与对倒交易` 一字一行（6 行 × 3 字）；`excessive_trading` 99px 挤进 81px | 改 `flex: 0 1 720px`（可收缩，宽屏仍是设计宽 720） |
| 4 | `.card` | 卡片比表格最小宽 480 窄时，表头（刻意留在卡片里）画到卡片外 ⇒ **504 / 448**，再被 `.splitCol` 的 `overflow-x:hidden` 裁掉 | `.card { overflow-x: auto }`：表头与行一起横向滚动（纵向滚动仍由 `.listScroll` 负责，表头依然常驻可见） |

## 5. 市民金融（`citizen-ui\src\citizen\styles.css`）

| # | 位置 | 现象（实测） | 修复 |
| --- | --- | --- | --- |
| 1 | `.positionRow > span:nth-child(6/7)`（市值/盈亏列） | `$1,234,567,890.12` 要 **158px**，列宽只有 155px ⇒ 溢出到隔壁列（三档都有） | 两列 155 → **170px** |
| 2 | `.table` / `.scroll`（持仓表） | 7 列固定宽合计需 **916px**，1280 档面板内宽只有 **735px** ⇒ 整行画到面板外、盈亏列不可见 | `.table { min-width: 920px }` + `.scroll { overflow-x: auto }`：窄面板横向滚动，不压扁不裁列 |

## 6. 自然灾害（`subprojects\NaturalDisaster\ui\src\naturaldisaster\styles.css`）

**无需改动**。初报的 73 条全部是 `overflowViewport`：它们都在 `.offsetContent`（自绘滚动窗口的位移
内容）里，越过面板下沿 1–3px —— 这是"固定窗口 + 自绘滚动条"契约的**正常表现**，
由 `assertCustomScroll`（内容高 ⇒ 必须有滚动条）单独断言。据此把检测器的"纵向可达"规则补上
`.offsetViewport` 一族后，违规项 = 0，且该工程 217 条断言（含原有的滚动/止位/重叠断言）全过。

---

## 7. 如实说明：cohtml / 设计的硬约束与替代方案

1. **不带 @media 的响应式**：cohtml 不支持（也没在项目里验证过）媒体查询，因此所有"窄了就换行/滚动"
   都用**内在可伸缩布局**表达（`flex-wrap` + `min-width` + `overflow-x: auto`），没有一处按视口写分支。
2. **1280 档是"降级档"**：三栏主体的设计最小宽 = 左 640 + 中 440 + 右 800 = **1880px**，
   1280（实际视口 1250）装不下 ⇒ 现在退化为 **body 横向滚动**（内容全部可达，一个字都不裁）。
   同一档下顶栏会变成 3 行（标题+按钮 / 指数条折行），body 只剩约 150px 高 —— 内容仍可滚动浏览，
   但体验明显不如 ≥1920。**替代方案**：把最低支持分辨率写成 ≥1920×1080；1280 用户可把
   「界面缩放」调到 85%（面板布局宽 = 100/k vw，等价于在更小视口下渲染，本报告 1280 档已覆盖该情形）。
3. **长数字不可断行**：`$1,234,567,890.12` 这类没有断行机会的串，cohtml 禁令下不能用 `word-break` /
   `overflow-wrap`，因此只能用"给足宽度 + 容器横向滚动"解决，不能用"折行显示完整"。
4. **信息项（不计违规）**：市民面板仍有 37–67 处 `text-overflow: ellipsis` 截断（长资产名/公司名），
   这是既有设计（省略号），不是裁字，故单列不修。

## 8. 复现方式（三档测量）

```cmd
rem 主模组
ui\tools\panel-measure\measure.cmd            rem 三档，PASS/FAIL
ui\tools\panel-measure\measure.cmd -Diag      rem 附带关键容器几何表

rem 金融监管
subprojects\ExchangeExtension\tools\panel-measure\measure.cmd

rem 市民金融
citizen-ui\tools\panel-measure\measure.cmd

rem 自然灾害（含原有的面板/滚动条断言）
subprojects\NaturalDisaster\tools\panel-measure\measure.cmd
```

每个 harness 都是"真实组件 + 真实 CSS 哈希 + 真正的 Edge 布局引擎"，不依赖游戏。
`audit.ts` 四个工程共用同一份（各目录下为副本，内容一致）。
