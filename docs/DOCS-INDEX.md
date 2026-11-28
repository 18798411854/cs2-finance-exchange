# docs/ 文档索引与状态表

> 维护方：wb（WorkBuddy）· 建立日期 2026-11-04 · 对应基线 **v0.7.0**（2026-11-05 已发布，4/4 模组上线 · 股票期权）
> 本文件只做**索引与状态标注**，不改动任何既有文档内容。凡标「状态过期」者，正文仍然有效，只是标题里的「待实施 / 未完成」字样已不符合代码事实。

---

## 一、先看哪几份

| 目的 | 文件 |
|---|---|
| 这一版改了什么 | **`release/publish/CHANGELOG.md`** —— 对外唯一现行口径（最新到 **v0.7.0**）。仓库根 `CHANGELOG.md` 已**降级为 v0.6.7 历史快照**，不再维护同源副本；查当前口径只看 publish 侧（2026-11-05 DSH 决定，见 §五#9） |
| 给玩家看的完整介绍（新手） | **`推广介绍-v0.6.8-新手版.md`** — 覆盖 v0.1→v0.6.8 全部迭代 + **v0.6.9 两笔增补**（事件放量新口径、点击定位修复）+ **v0.7.0 股票期权一节**；配套 `.pdf` 仍是 0.6.8 定稿、**已决定不重出**（2026-11-05 DSH） |
| 给玩家看的完整介绍（上一版） | `推广介绍-v0.6.0.md`（+ `.docx` / `.pdf`） |
| 给老玩家看的增量说明 | `0.6.0-新增内容说明.md`（+ `.docx` / `.pdf`）；0.6.1→0.6.9 增量见 `release/publish/更新说明-v0.6.x.txt`，**0.7.0 见 `release/publish/更新说明-v0.7.0.txt`** |
| 发布页正文（对外） | `release/publish/README.md` — **⚠️ 内容停留在 v0.4.0 口径，见 §五** |
| 接手工程先读 | `_shared/context/_skyline-mod-handbook.md`（不在本目录） |

---

## 二、对外文档（面向玩家）

| 文件 | 版本 | 状态 | 说明 |
|---|---|---|---|
| `推广介绍-v0.6.8-新手版.md` | 0.6.8 + 0.6.9 + 0.7.0 | **现行（最新，md 已并入 0.6.9 两项与 0.7.0 期权）** | v0.1→v0.6.8 全量迭代史 + 十分钟上手 + 新手 FAQ + 如实边界；2026-11-05 先后新增「v0.6.9」一节（事件放量新口径 2.79/4.29/4.98、一拍 143,786→393,838 股、Renter 主链定位修复）与「v0.7.0（当前）· 第一次能赌波动」一节（期权链 60 行 / 买入真扣现金 / 持仓可平仓含部分平、到期日当天禁用 / 到期现金交割；BS 利率取 0、反免费午餐 4% 双向价差），标题与页脚同步标注 |
| `推广介绍-v0.6.8-新手版.pdf` | 0.6.8 | **现行定稿，确定不重出（2026-11-05 DSH 决定）** | 7 页打印版，md2html + Edge headless 管线生成；0.6.9 两笔增补只在 md 里，**引 0.6.9 数字一律以 md 为准**。等下次大版本或玩家反馈再出 |
| `推广介绍-v0.6.0.md` | 0.6.0 | 归档（被 0.6.8 新手版取代） | 0.6.1–0.6.7 的增量没有并入 |
| `推广介绍-v0.6.0.docx` / `.pdf` | 0.6.0 | 归档 | 由 `make-docx-v060.py promo` 生成 |
| `0.6.0-新增内容说明.md` | 0.6.0 | 现行 | 只讲变化，不复述基础操作 |
| `0.6.0-新增内容说明.docx` / `.pdf` | 0.6.0 | 现行 | 由 `make-docx-v060.py changes` 生成 |
| `推广介绍-v0.5.5.md` | 0.5.5 | 归档 | 被 v0.6.0 取代 |
| `天际线金融交易所-推广介绍-v0.4.0.docx` | 0.4.0 | 归档 | — |
| `天际线金融交易所-推广介绍-v0.5.5.docx` | 0.5.5 | 归档 | — |
| `推广介绍.md` | 0.4.0 | **已过期** | 标题即写「版本：0.4.0」，内容为 CS1 对比口径，勿再引用 |
| `宣传海报-v0.4.0.png` | 0.4.0 | 归档 | 由 `make-poster.py` 生成 |

**0.6.9 已发布（2026-11-05 18:53，4/4 模组上线，改文档前必读）**：事件放量饱和曲线已改，
旧口径 `1 + m×6` 在 m≈0.27 顶到 3 倍、−30%/−50% 同档；新口径 `1 + 5×m/(m+0.25)` 双曲饱和，
−10%/−30%/−50% = 2.79/4.29/4.98，利好侧 2.43/3.73/4.33，无事件仍恰为 1；实测一拍
143,786 → 393,838 股（2.739 倍，旧口径 260,652 股 / 1.813 倍）。同版修复「监管面板点公司名无法定位」：
根因是公司属建筑 `Renter` 成员而旧代码只查 `Owner` 业权，改为 **Renter 主链 + Owner 兜底**，
坐标取 `Transform.m_Position`，定位后视野收到 260 米。
**改版边界**：`CHANGELOG.md` 与 `更新说明-v0.6.8.txt` 里的「1.813 倍 / 260,652 股」是 0.6.8 的
已发布实测事实，**保持原样不要改**；0.6.9 口径已在 `release/publish/CHANGELOG.md`（v0.6.9 段）与
`release/publish/更新说明-v0.6.9.txt` 落定，新文或改版处引用新数并注明「0.6.9 调整」。

**0.7.0 已发布（2026-11-05 19:43，4/4 模组上线，改文档前必读）**：新增**股票期权**整套玩法——
欧式、到期现金交割，定价 Black-Scholes（无风险利率取 0，平价关系退化为 `C − P = S − K`）；
做市半价差 2%（ask = mid×1.02、bid = mid×0.98）；行权价 5 档（90%~110%）、期限 20 游戏日、
1 张 = 100 股、单只标的限 100 张；可买入、可提前平仓（含部分平，**到期日当天不可平**）、
到期按当日现价结算。实测：ATM 40 元 / 20 天 / 日波动 2% ⇒ 认购与认沽各 1.427、平价差 0；
买 5 张 0.90 档付 2,995.00 → 到期价 41.9525、赔付 3,496.23、净盈亏 +501.23；
买 5 张付 1,940.00 后立刻全平收回 1,865.00（亏 3.87%，即双向价差，反免费午餐）。
资金流：权利金玩家 − / 做市方 +，赔付与平仓反向，全局守恒；池不足按余额封顶、缺口记 `optionShortfall`。
质量门：域断言 7,894、契约 401 核心 + 65 ext、四模组 0.7.0 装机（dll FileVersion 0.7.0.0）。
**改版边界**：0.6.9 / 0.6.8 段落里的旧数字是各版已发布事实，**保持原样不要改**；
0.7.0 口径以 `release/publish/CHANGELOG.md`（v0.7.0 段）与 `更新说明-v0.7.0.txt` 为准。

---

**缺档（已收口，2026-11-05 19:2x 补 0.6.9、19:5x 补 0.7.0）**：v0.6.0 之后的对外文档缺口已由
`docs/推广介绍-v0.6.8-新手版.md` 补齐 —— 该文按版本迭代讲全 v0.1→v0.6.8，
含 v0.6.8 新系统（事件放量 / 分红除权 / 并购套利 / 回购增发提议 / 政策评估 /
持仓集中度 / 公司定位 / 新股换手率分档 / 窄屏自适应），并已追加「v0.6.9」
（放量口径重定标 + 点击定位修复）与「v0.7.0」（股票期权）两节。`.pdf` 保留 0.6.8 定稿、已决定不重出。逐版增量仍可在
`CHANGELOG.md` 与 `release/publish/更新说明-v0.6.1.txt … -v0.7.0.txt` 查到。
v0.6.1–v0.6.7 的汇总留档 `_shared/artifacts/skyline-v0.6.1-0.6.7-变更说明.md/.docx/.pdf` 三者已同步。
旧版 `skyline-v0.6.1-0.6.6-变更说明.*` 已改名归档为 `.bak-pre-0.6.7`。

---

## 三、设计文档（工程内部）

### 已落地，正文可作权威依据

| 文件 | 落地版本 | 佐证 |
|---|---|---|
| `RISK-WARNING-DESIGN.md` | 0.6.0 | `src/Domain/RiskWarningRules.cs`（54 KB）+ `MarketEngine` 三处调用 |
| `OPTION-PLAY-DESIGN.md` | 0.7.0 | `src/Domain/OptionRules.cs`（BS r=0 / 5 档网格 / 到期现金流）+ `ExchangeStore.BuyOption` / `SellOption`（`ExchangeStore.cs:2544`，按 `OptionRules.BidPrice` = mid×0.98 成交、全平删行）/ `SettleOptions`；界面「期权」页签（`ui/src/exchange/OptionChainPanel.tsx`）。**状态：已随 v0.7.0 发布上线（2026-11-05 19:43，四模组 4/4）**：`ext.optionChain` 60 行进快照、`buyOption`/`closeOption` 触发器注册（`FinanceExchangeUISystem.cs:108`，签名 `(assetId, strike, isCall, contracts)`）、持仓 `ext.options` 三键 `optionBidPrice`/`optionCloseValue`/`optionCanClose` 在 `ExchangeSnapshotWriter.cs:509-513` 下发并登记 `snapshot-ext-keys.txt:99/104/105`；质量门 域断言 7,894、契约 401 核心 + 65 ext |
| `EARNINGS-PLAY-DESIGN.md` | 0.7.1（未发布） | 季度财报：`src/Domain/EarningsRules.cs`（30 日季度 / FNV-1a 错峰 / 5 天预告 / 基准 EPS=价格×5.5% / 锚 = 1+0.45×超预期且 ±25% 封顶）+ `ExchangeStore.SettleEarnings`（只改 `FairValue`、**不碰现金**）+ `ExchangeSnapshotWriter` 的 `ext.earnings`/`ext.earningsGuidance`（19 键，登记于 `snapshot-ext-keys.txt:106-124`）；界面「财报」页签（`ui/src/exchange/EarningsPanel.tsx`）。**状态：源码已落地、未进 `release/publish` 的 0.7.0 包**（发布 dll 707,072 B 不含任何 `earnings*`）⇒ 对外口径属 0.7.1。已记录一条待议口径：EPS 锚在**现价**上 ⇒ `P/E ≈ 4.5÷(1+噪声)`，全市场恒在 3.3~7.0、不携带横截面估值信息（建议锚 `BasePrice`，归 dsh） |
| `LEVERAGE-MARGIN-DESIGN.md` | 0.7.1（未发布） | 股票两融「方案 A」（把现有杠杆两融化，不新增模块）：`src/Domain/LeverageMarginRules.cs`（股票上限 2.8x / 130% 担保强平 / 融资年利率 8%）+ `ExchangeStore` 的 `s_StockLeverageCap` / `SettleFinanceInterest`（日结计息钩子，`ExchangeStore.cs:484`）+ 按仓强平；界面「资金」页融资行与「持仓」页担保比例列（`ui/src/exchange/ExchangeApp.tsx`）。**快照数据全部在契约 B 的 `ext` 区**（`ExchangeSnapshotWriter.cs:408-419`：5 个标量 + `positionFinance[]`），核心 `account` / `positions[]` 上**没有**这些键 —— T-20261105-033 修的就是界面误读核心键导致「融资行/担保列永远空」的缺陷 |
| `CITIZEN-CASH-POOL.md` | 0.5.5 | `src/Domain/CitizenCashRules.cs`；文件自身声明「只记录已落地的口径」 |
| `MERGER-DELISTING.md` | 0.5.5 | 缺陷留档 + 语义定义，`Delisted` 持久标记已存在 |
| `SOURCE-DUPLICATION-NOTE.md` | — | **决策留档**：两份副本已分叉但发布会不合并（2026-10-25）。改监管逻辑前必读 |
| `UI-TRIGGER-PITFALL.md` | — | **踩坑留档**：Cohtml 的 trigger 只送前 2 个参数，多参数触发器必须打包成 `assetId|a|b|c` 单字符串（2026-11-05 期权买入三轮排查）。新触发器必读 |
| `MARKET_MODEL.md` | — | 英文，行情模型的确定性前提（不读墙钟、不联网） |
| `REGULATION_SYSTEM.md` | — | 子项目 ExchangeExtension 的监管系统说明；契约在同目录 `REGULATION-CONTRACT.md` |
| `FINANCIAL_LAW.md` | — | 同上，第 5 页签「法规」；契约在 `FINANCIAL_LAW-CONTRACT.md` |
| `UI-ADAPTIVE-NOTES.md` | 0.5.5 | 20 条 compact 规则 + 测量噪声；标注「版本 0.5.5 未改动」属如实记录 |

### 设计已定、规则层未落地（前端与契约已交付）

| 文件 | 计划版本 | 现状 |
|---|---|---|
| `IPO-PLAY-DESIGN.md` | 0.7.1（未发布） | 打新（一级市场申购）。**已交付**：界面「新股」页签（`ui/src/exchange/IpoPanel.tsx`，页签栏第 8 位 / 共 12 个）、**`ext.ipo` 单数组 24 键契约**（`types.ts` 的 `IpoRowView`；`ipoSigns === 0` 是招股行、`> 0` 是我的申购行，两张表同源）、`subscribeIpo(assetId, shareCount)` 触发器声明、mock（5 行覆盖极热 / 冷清 / 冻结中 / 已中签 / 未中签）、11 条离线断言、三档几何审计（**477 断言**，1280×800 = 0 违规；1920/2560 的 52/26 条全是 `indexBlock`(clipText) 与 `orderMain`(spillText) 两个**既有例外**，无新类型）。**引擎侧已落地**（`IpoRules.cs` / `SubscribeIpo` / `SettleIpo` / `WriteIpo` 已发 23 键）；**仍未通到玩家**：`subscribeIpo` 触发器未注册、招股表无 seed（`ext.ipo` 恒空）、`AllotmentRate`(0.1~5%) 与 `WinRate`(1~100%) 两套中签率 —— 三件归 dsh T-20261105-036。核心口径：中签率 = 100÷超购（夹 1~100%）、预计首日 = `clamp(0.12×ln(超购)−0.02, −20%, +44%)` ⇒ **单位冻结资金期望收益 = 涨幅÷超购倍数**，最优超购 3.21 倍（+3.74%/轮，年化约 9%，低于两融 8% 套利空间）；超购值域 1.0~40x（无「认购不足」档），最冷档 1.0x 必中但 −2%，免费午餐在最低档就不成立。一签 = `kLotteryUnit` = 1,000 股。 |

### 已落地，但标题状态标记过期（正文有效，勿据标题判断）

| 文件 | 标题现写 | 实际情况 |
|---|---|---|
| `AUCTION-OVERNIGHT-DESIGN.md` | 设计（待实施） | **0.5.5 已上线**：`AuctionBook.cs` / `AuctionRules.cs`，`MarketEngine` 2020+ 行有接入 |
| `SEALED-ORDER-DESIGN.md` | 设计（待实施） | **0.5.5 已上线**：`SealedOrderBook.cs`，`MarketEngine:821` 接入 |
| `CITIZEN-CASH-POOL.md` | **0.6.6 已改口径** | 资金池由「人口 × 收入」改为**按自由流通市值标定**（目标 80% / 日补足 8% / 首注 55%）。§2.1 为新增小节，§6.5–6.9 为新增边界说明。**§2.2 记需求侧约束**：`CitizenHoldingsValue` 仍按人口估算，池子会闲置 99.7%，调参在需求侧修好前无效 |
| `CITIZEN-HERD-DESIGN.md` | 设计（待实施） | **0.5.5 已上线**：`panic` / `herd` / `pendingDemand` 三线在 `MarketEngine:2285+` |
| `MARKET-EVENT-EXPANSION.md` | 计划（待实施） | **0.5.5 已扩到 29 条**，0.6.3 起上限 64、去重解除 |
| `TRADING-TN-DESIGN.md` | 方案①实施中；②③待做 | ①②已落地；**③ 按桶冻结也已落地**（`CitizenFrozenSharesRetail/Affluent/Institution`），标题的「待做」已不准确 |
| `FREE-MARKET-HANDOFF.md` | 交接说明（未完成） | **已实现**：`FreeMarketMode` 在 `ExchangeStore` 21 处 + `MarketEngine` 3 处；文档末尾「③ 按桶各自冻结」也已补齐 |

> 这几份不要直接改标题再提交——它们同时是历史设计记录。若要归档，建议新增「已实施说明」小节或把状态行改为「已实施（vX.Y）」，由 DSH 决定口径。

### 待决策 / 待挑选

| 文件 | 状态 | 说明 |
|---|---|---|
| `A股真实化改造方案.md` | 待玩家挑选 | 条目清单，勾选后执行；**不是**已实施记录 |

### 留档（含回退说明，引用前先读开头警告）

| 文件 | 说明 |
|---|---|
| `UI-LAYOUT-AUDIT.md` | 0.5.4 的 1–11 条排版修复已于 2026-10-25 **按要求回退**；仅第 12 条（零标的空状态早退）保留。回退后 1920 档重现 20 处违规 |
| `UI-ADAPTIVE-NOTES.md` | 见上表；注意「已备好但暂不启用」的 3 组 standard 规则 |

---

## 四、证据与中间产物（非文档，勿当结论引用）

| 目录 | 内容 |
|---|---|
| `close-slider-0.6.4/` | 平仓拖动条 5 张实机截图 + `EVIDENCE.md` |
| `data-wiring-audit-0.5.5/` | 字段接线审计 + `field-matrix-0.5.5.csv` |
| `data-wiring-fixes-0.5.5/` | 4 张截图 + `cash-snapshot.json` + `REPORT.md` |
| `visual-audit-0.5.5/` | 三档分辨率 before/after/compare 截图 |
| `qa/` | 目录页码 JSON、PDF 抽样、`preview-final/` 10 页 PNG |
| `__pycache__/` | 生成脚本的字节码缓存，可删 |

生成脚本：`gen-v060.py`（由 v055 派生 v060 生成器）、`make-docx-v055.py`、`make-docx-v060.py`
（`promo` / `changes` 两档）、`make-promo-docx.py`、`make-poster.py`、`toc-from-pdf.py`、
`toc-from-pdf-v060.py`、`verify-docx-v055.py`、`verify-v060.py`。
依赖：`python-docx` + `Pillow`；脚本内路径为绝对路径（`C:\Users\蔡杨坤\...`），换机需改。

---

## 五、已知文档问题（需 DSH 决策，wb 不动）

| # | 问题 | 影响 | 建议 |
|---|---|---|---|
| 1 | `release/publish/README.md`（76.9 KB，2026-10-24）仍写「面板设计下限 ≥ 1440 宽，1200–1440 会被挤压」 | 0.6.0 起已做运行时自适应（宽 <1880 或高 <800 切单栏），该段属**错误说明**，且这是发布页正文 | 按 v0.6.0「界面自适应」重写该节 |
| 2 | 同一 README 第 15 行仍写「银行窗口另有『小窗口 / 全屏』切换（1280×800）」 | v0.4.0 已**整体删除**银行小窗口，改为恒全屏 | 删除该行 |
| 3 | `release/publish/docs/docs/` 与 `release/publish/docs-ExchangeExtension/docs/` 各有一份嵌套副本 | 与父级同名文件 SHA256 相同，纯重复 | 确认打包脚本是否必须保留；否则删嵌套层 |
| 4 | 五份设计文档标题写「待实施 / 未完成」，实际早已上线 | 新人接手易误判为未做，重复实现 | 状态行改「已实施（版本）」，正文保留 |
| 5 | v0.6.1–v0.6.9 无对外推广文档 | 玩家侧只有 Release notes 可看 | **已处理（2026-11-05 19:17）**：`docs/推广介绍-v0.6.8-新手版.md` 覆盖 v0.1→v0.6.8，并新增「v0.6.9（当前）」一节把两项改动并入。**`.pdf` 已决定不重出**（2026-11-05 19:21 DSH 决定：v0.6.9 仅两笔增补，保留 0.6.8 定稿，等下次大版本或玩家反馈再出） |
| 6 | `推广介绍.md` 停留在 0.4.0 且无版本后缀 | 与 `推广介绍-v0.6.0.md` 并存易误用 | 改名 `推广介绍-v0.4.0.md` 或删除 |
| 7 | ~~变更说明 PDF 与 docx 不同步~~ | **已解决（11-04 03:57）**：本机无 pandoc/libreoffice，用 Word COM（`ExportAsFixedFormat` 格式 17）导出 PDF。docx 由 md 源经 `_shared/artifacts/build-变更说明-0.6.6.js` 重建（与原排版同一内核），补 v0.6.6 后重出 PDF，7 页；页眉、正文逐段核对 0 处缺失。**11-04 21:0x 补 v0.6.7 后为 8 页，页眉 8/8 页** | 后续升级走同一路径：改 md → 跑 build 脚本出 docx → Word 导出 PDF → 抽文本回核 |
| 8 | ~~`kSeedDays = 30` 成死代码~~ | **已解决（v0.6.7）**：死代码已从生产代码删除，测试改用本地历史基准 30 天 | — |
| 9 | ~~仓库根 `CHANGELOG.md` 停在 v0.6.7，`release/publish/CHANGELOG.md` 已到 v0.6.8~~ | **已决策（2026-11-05 DSH）**：仓库根不再维护同源副本，`release/publish/CHANGELOG.md` 为**对外唯一现行口径**；根目录那份**保留为 v0.6.7 历史快照**。两份正文均不再改动 | **落点即本索引**：§一 与 §五#9 的标注即最终处理，无后续动手项。0.6.9 已于 18:53 发布（4/4），publish 侧已写到 v0.6.9 段，口径即以此为准 |

---

## 六、目录一句话

`docs/` = 33 个 md（本索引 + 设计 + 审计留档 + 推广介绍，含子目录）+ 4 docx + 6 pdf + 9 py + 6 证据目录，
共 96 文件 / 12.33 MB（2026-11-05 20:1x 实测，打新设计文档落盘后；较 0.6.9 时 +3 md = `LEVERAGE-MARGIN-DESIGN.md`、`EARNINGS-PLAY-DESIGN.md`、`IPO-PLAY-DESIGN.md`，+4 文件）。**除本索引与 `推广介绍-v0.6.8-新手版.md`（wb 新增/维护）外，wb 未改动本目录任何文件。**