# 全模组数据接入审计（v0.5.5）

> 目标：核查「每个数据字段是否真正接入」以及「相关设定之间是否互相接入」。
> 本轮**只读审计**为主；改动仅限"确认死链 + 不撞车"的项（结论：本轮无代码改动，理由见 §④）。

## 0. 审计基准（重要）

审计期间仓库正被 **3~4 条线实时改写**，因此本报告基于 **01:42:57 冻结的只读快照**：

| 文件 | mtime | SHA256（前 12 位） |
| --- | --- | --- |
| `src\Domain\Models.cs` | 01:42:32 | `F92FF98BD60C` |
| `src\Domain\ExchangeStore.cs` | 01:42:22 | `F2235BE0A57E` |
| `src\Domain\MarketEngine.cs` | 01:42:55 | `8308EA6001F6` |
| `src\UI\ExchangeSnapshotWriter.cs` | 01:35:46 | `A7AA024E4013` |
| `tests\DomainSmokeTests.cs` | 01:41:13 | `D5FCDF7A7BCB` |

- 快照键：**374 个唯一键**（`tools\verify-snapshot.ps1` → PASS；expected 数组 377 条里 `reason` / `overdueDays` / `day` 等重复名占 3 条）。
  任务书写的 366 是 0.5.5 早先的计数，期间别的线已加键（`board` / `lotSizeShares` / `minBuyLots` / `minBuyShares` / `retailCanBuy` / `availableShares` / `heldByPlayer` / `heldByCitizens` 等）。
- 测试基线：`tests\run-domain-tests.cmd` → **6632 通过**（01:40 实跑；收尾 01:52 复跑为 **6736**，期间别的线新增了 104 条）。
- **审计期间发生的实时变化（必须知道）**：01:56 复核时写入器已是 **387 键**（+13），新增的正是 §5-R7 里"预留未接"的 `citizenCash* / citizenAssets* / citizenDaily* / citizenFeePaidTotal / citizenCashEngaged` —— 资金池线在我审计过程中把它们接到了 `ExchangeStore.cs:9375-9384`（`verify-snapshot` 现在 PASS 387）。本报告 §1 的 374 行矩阵是**冻结快照**口径，这 13 个新键单独记在 §1.7。
- ⚠️ 审计过程中实测到 `MarketEngine.cs` 在一次读取间隙被**整体重写**（行数 5576 → 5299，同一行号内容漂移 ~67 行）。因此：
  - 本报告所有 `file:line` 均以**冻结快照**为准；
  - 结论性判断（有/无消费者）在收尾时用**实时文件重查**过一遍（见各条"实时复核"标注）。

## 1. 字段级矩阵（核心产出）

全量 374 行见同目录 **`field-matrix-0.5.5.csv`**（列：字段 / 组 / 写入点 / 数据来源 / 存档 / 消费点 / 断言数 / 断言 / 结论）。

### 1.1 统计

| 分类 | 数量 | 含义 |
| --- | --- | --- |
| ✅ 全链通 | **269** | 有写 → 有（存档）→ 有读/显示 → 有断言 |
| ⚠️ 部分通 | **66** | 缺 UI / 缺存档 / 缺断言（下面逐条列出） |
| ❌ 死字段 | **39** | 有写无读（或只读无写），玩家永远看不到 |
| 🔍 待定 | 0 | 未发现"既无写也无读"的悬空键 |

> 自动统计给的是 273 / 64 / 37；人工复核把 `buildingReady`、`closeOnWeekends` 从 ✅ 降为 ❌（只在注释/遗留代码里出现），把 `tradingSessionState`、`marketHalted` 从 ✅ 降为 ⚠️（主面板不读，只有扩展桥/注释）。
> "消费点"判定口径：主面板（`ui\src\exchange\*.tsx|ts`，排除 `types.ts`）+ 扩展面板（`subprojects\ExchangeExtension\ui\src\extension`、`citizen-ui\src\citizen`）+ 桥接（4 份 `ExchangeBridge.cs` 的属性/字段读取）。**只出现在 `types.ts` 声明里不算消费。**

### 1.2 ❌ 死字段（39 条，逐条）

见 §1.4 表格。分五类：

1. **遗留字段（2）**：`buildingReady`、`closeOnWeekends` —— 业务已取消，键还在写。
2. **旧口径重复字段（5）**：`citizenHoldingValue`、`citizenHoldingQuantity`、`hasPosition`、`positionQuantity`、`positionSide` —— 每标的持仓汇总，UI 已改用 `positions[]` 与 `heldByCitizens`。
3. **公告/事件数组（4）**：`abnormalMoveNotices`、`capitalActions`、`auctionRecords`、`auctionAvailable` —— 领域层已实现、写入器也写了，但界面改用 `abnormal.rows` / 逐标的 `listingNotice` / `audit` 面板，**数组没人读**。
4. **时钟/熔断明细（7）**：`nightSession`、`clockSource`、`tradingSessionOpen`、`tradingSessionMinutes`、`tradingSessionDayOfWeek`、`haltReason`、`citizenNetFlow` —— 主面板只用 `clockReady/clockStatus/tradingSessionLabel`，这些细项没接 UI。
5. **子对象行内字段（21）**：`startingCapital`、`interestPaid`、`lastAccrualDay`、`issuePricePercent`、`totalBought`、`totalSold`、`totalCouponPaid`、`regulatorTax`、`baseValue`、`owedPrincipal`、`owedInterest`、`owedPenalty`、`playerAffected`、`claimed`、`writeOff`、`sharesBefore`、`sealedBuyValueTotal`、`sealedSellValueTotal`、`lastLoanApprovalStatus`、`suspendReason`、`riskDelistingLimited`。

### 1.3 ⚠️ 部分通（66 条，按组）

见 §1.5 表格。最关键的三类：

- **每标的 11 条缺断言**：`unlockCurrent/unlockRequired/unlockProgress/unlockDescription`、`daysToExpiry/expiryDay`、`openInterest`、`listingNotice`、`restrictedReleaseDay`、`citizenFloatPercent`、`forecastTriggerKind` —— 界面在显示，测试从没断言过这些键的值（尤其 `unlockProgress` 与 `listingNotice`，是玩家可见文案）。
- **时钟/竞价 6 条缺断言**：`auctionPhaseLabel`、`auctionRemainingMinutes`、`auctionImbalance`、`auctionUnmatchedVolume`、`isPaused`、`cityBank` 容器。
- **主面板"无 UI"的 4 条**：`marketHalted`（主面板**没有熔断区**，写入器注释声称"面板据此显示熔断中"但全仓无 `熔断` 字样）、`tradingSessionState`（主面板只在注释里提到）。

### 1.4 ❌ 全表

（脚本注入，见文末）

### 1.5 ⚠️ 全表

（脚本注入，见文末）

### 1.6 "我查了但没有问题"的证据（抽查）

不是所有项都有问题，以下是本轮逐项核对过、**读写齐全**的代表：

| 字段 | 写 | 读 | 断言 |
| --- | --- | --- | --- |
| `shares` | `ExchangeStore.cs:9698`（quote.Shares=asset.Shares） | `ExchangeApp.tsx` 市值/可买量文案 | `TestSnapshotSharesAndDelistedTurnover`、`TestTotalSharesHardCap` |
| `availableShares` / `heldByPlayer` / `heldByCitizens` | `ExchangeStore.cs:9783-9785`（`ShareSupplyRules.ComputeFor` 同源） | 下单闸门 `ExchangeApp.tsx:772-780` | `TestTotalSharesHardCap` ⑨⑩⑪ |
| `restrictedShares` / `freeFloatShares` / `restrictedPercent` | `ExchangeStore.cs:9768-9772` | `ExchangeApp.tsx:745-748,1429` | `TestNewListingGraceAndRestrictedShares`、`TestCapitalActions` |
| `board` / `lotSizeShares` / `minBuyLots` / `minBuyShares` / `retailCanBuy` | `ExchangeStore.cs:9792-9806` | `ExchangeApp.tsx:634-651` | `TestBoardAccessAndLotRules` |
| 风险警示 9 键 | `ExchangeStore.cs:9750-9762` | 扩展面板 `RiskTab.tsx`（经 `ExchangeBridge` 14 栏镜像） | `TestRiskWarningAndDelisting` |
| 5% 锁定 9 键 | `ExchangeStore.cs:9328-9336` | 扩展面板 `CitizenTierCard` | `TestBlockHolderLockRules/Engine` |
| 封单 6 键 | `ExchangeStore.cs:9811-9818`、`9900-9901` | `SealedOrderStrip.tsx` | `TestSealedOrders` |
| 增发/回购公告 `capitalActionNotice` | `ExchangeStore.cs:9775` | `ExchangeApp.tsx` 公告条 | `TestCapitalActions` ⑪ |

### 1.7 审计期间新增的 13 个键（资金池线，01:56 复核）

| 字段 | 写入点（实时） | 消费点 | 结论 |
| --- | --- | --- | --- |
| `citizenCashRetail/Affluent/Institution/Total` | `ExchangeStore.cs:9375-9378`（`cashView`） | 无 | ❌ 写出但无人读 |
| `citizenAssetsRetail/Affluent/Institution/Total` | `ExchangeStore.cs:9379-9382` | 无 | ❌ 写出但无人读 |
| `citizenDailyIncome/Expense/NetInflow` | `ExchangeStore.cs:9383-9385` | 无 | ❌ 写出但无人读 |
| `citizenFeePaidTotal` / `citizenCashEngaged` | `ExchangeStore.cs:9386-9387` | 无 | ❌ 写出但无人读 |

> 状态说明：这 13 个键**本轮审计开始时**是"只声明、从不赋值/写出"（当时判 ❌）；审计过程中被资金池线接到写入端，**消费端（citizen-ui / 主面板）仍未接** —— 属于在飞工作，不要当成缺陷，但也别以为"写出去了玩家就看得见"。

## 2. 设定联动矩阵

九项设定两两核对。结论口径：**已接入** = 上游变化能在下游快照/行为里被观测且有断言；**部分** = 有联动但缺一环；**未接入** = 有写无读。

| 上游 → 下游 | 可买量 | 换手率 | 市值 | 限售 | 市民/机构 | 玩家 | 断言 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| **总股本 Shares** | ✅ 每次快照按 S−R−C−P 重算 | ✅ 分母 `FreeFloatShares()` | ✅ `Price×Shares` 派生 | ✅ 限售是 S 的子集 | ✅ 上限 `MaxCitizenShares` | ✅ 买单闸门 | ✅ `TestTotalSharesHardCap` |
| **限售股 RestrictedShares** | ✅ 从可买量里扣 | ✅ 从分母里扣 | —（不影响市值） | — | ✅ 市民吃不到限售 | ✅ 可买量扣减 | ✅ 新股/增发两套 |
| **可买量 ShareSupplyRules** | — | — | — | — | ✅ 目标持仓封顶 | ✅ 下单/竞价/撮合三处 | ✅ ⑨⑩⑪ |
| **5% 锁定 BlockHolder** | — | — | — | — | ✅ 四类卖出入口统一收口 | ✅ 玩家结构性豁免 | ✅ 规则+引擎 |
| **异动锁定 AbnormalMove** | — | — | — | — | ✅ 只锁大户桶 10 日 | ✅ 玩家豁免 | ✅ `TestAbnormalMoveStore` |
| **板块准入 + 手数** | — | — | — | — | ✅ 散户权重强制 0 | ✅ 下单/竞价两入口 | ⚠️ 竞价入口无断言 |
| **期货 ±30%** | ✅ 期货豁免股本 | ✅ 期货不参与换手率 | — | — | — | ✅ 恒 30% | ✅ `TestFuturesFixedPriceLimit` |
| **增发/回购** | ✅ 重算（③⑦） | ✅ 分母变（测量打印） | ✅ 派生 | ✅ 20% 计入增发限售 | ✅ 回购从市民池扣 | ✅ 玩家持仓不动 | ✅ `TestCapitalActions` |
| **市民/机构资金池** | ✅ 目标被 `MaxCitizenShares` 夹 | — | — | — | — | ✅ 共享池 | ✅ ⑤⑨ |

### 2.1 逐条核对（带证据）

**① 增发改 Shares 后：可买量 / 换手率 / 市值 / 限售 是否同步？→ 是（全同步）**

- 可买量：`ShareSupplyRules.Compute` 每次快照都用**当前** `asset.Shares` 重算（`ExchangeStore.cs:9782` → `ShareSupplyRules.cs:136`），不是缓存值。
- 换手率：唯一分母 `asset.FreeFloatShares() = Shares − RestrictedShares`（`AbnormalMoveRules.cs:509-537` 的 `CumulativeTurnoverPercent`，调用点 `ExchangeStore.cs:637,645`；龙虎榜 `ExchangeStore.cs:11587` 同一口径）。
- 市值：`MarketAsset.MarketCap => Price × Shares`（派生属性，`Models.cs:385`）。
- 限售：增发新股 20% 计入 `RestrictedShares` 且 15 日解禁（`ExchangeStore.cs:1530-1541`）。
- 断言：`TestCapitalActions` ①②③④⑥⑦ + 测量打印 `turnoverDenominator 3000000 -> 4157923`。

**② 回购注销后：市民/机构持仓是否按比例减少、恒等式是否成立？→ 减少，但"按比例"是按桶权重自动等比**

- 注销股数从**市民聚合池**扣：`asset.CitizenHeldShares -= cancelled`（`ExchangeStore.cs:1559-1566`），同时把 `CitizenHoldingQuantity/Value/Prev` 一起改（`:1569-1575`），并夹取三桶冻结量 `ClampCitizenFrozenToHeldLocked`（`:1568`）。
- **玩家持仓永不扣**（产品裁决，`:1557-1558` 注释 + 代码路径只有 citizenAfter）。
- "三桶按比例减少"不需要单独代码：三桶是**权重**（`CitizenRetailWeight` 等），持仓 = 聚合 × 权重，聚合变小三桶自动等比；快照的三桶市值由权重 × 聚合市值派生。
- 断言：`TestCapitalActions` ⑤⑥⑦⑧（比例 2%~10%、不超自由流通 30%、可用量不变、恒等式）。

**③ 恒等式 `总股本 = 限售 + 三桶 + 玩家 + 可买量`**

- 结论：**当前成立**。见 §3 专章。

**④ 板块准入门槛是否也约束"市民/机构"（不只玩家）？→ 是，而且是结构性的**

- 权重层：`BoardAccessRules.FilterTierWeights`（成长板 ⇒ 散户权重 0、大户/机构归一）调用点 `MarketEngine.cs:1966,2015`。
- 目标持仓层：`FilterTierTargets`（散户那份按大户:机构比例**转**给合格桶，不是丢掉）调用点 `MarketEngine.cs:2286`。
- "有没有合格买家"：`HasEligibleCitizenHolder`（人均可投资金 <500 万 ⇒ 全城无大户/机构 ⇒ 成长板对市民整体关闭）调用点 `MarketEngine.cs:2250,3646`。
- 玩家**豁免**（`BoardAccessRules.cs:20` 注释 + 只对 citizen 分配调用）。
- 断言：`TestBoardAccessAndLotRules` ⑦（`retailWeight == 0`、`affluent+institution <= 0`、`CitizenHoldingValue == 0`）。

**⑤ 手数规则是否在所有下单入口生效？→ 玩家两入口都生效；撮合层**刻意**不复判；竞价入口缺断言**

| 入口 | 位置 | 手数 | 股本 |
| --- | --- | --- | --- |
| 连续竞价 `PlaceOrder` | `ExchangeStore.cs:1960` | ✅ `BoardAccessRules.TryRejectBuy` | ✅ `:1984` |
| 封单（涨停买入排队） | 同一 `PlaceOrder` 分支 `:2003-2017` | ✅（闸门在封单分支之前） | ✅ |
| 集合竞价挂单 `PlaceAuctionOrder` | `ExchangeStore.cs:3409` | ✅ | ✅ `:3425` |
| 撮合层 `TradingEngine.PlaceMarketOrderAtPrice` | `TradingEngine.cs:245` | ❌ 刻意不复判（部分成交会拆出零股，见 `BoardAccessRules.cs:158-160` 注释） | ✅ 二次校验 |
| 市民封单/竞价内部下单一律经过上面的入口 | — | ✅ | ✅ |

- **缺口（P2）**：测试里所有 `PlaceAuctionOrder` 用例的数量都是整手，**没有一条断言"竞价挂单手数不合法被拒"**（`PlaceOrder` 有 `TestBoardAccessAndLotRules` 覆盖）。代码在，断言不在。

**⑥ 期货 ±30% 是否影响股票路径？→ 不影响，唯一裁决点隔离**

- `PriceLimitRules.Resolve`（`PriceLimitRules.cs:59-89`）：先判 `marketDefaultLimit<=0`（自由市场），再判 `kind==Futures → 0.30`，之后才是股票的 `noPriceLimit / ratio`。股票永远不会读到 30%，期货永远不读 ST/板块倍率/新股宽限。
- 唯一调用链：`MarketAsset.EffectivePriceLimit`（`Models.cs:890`）→ 下单闸门、撮合夹价、快照 `priceLimitPercent` 三处同源。
- 断言：`TestFuturesFixedPriceLimit` ①–⑩（涨停价逐位 = 昨收×1.30、推过 +31% 夹回、自由市场 0、退出自由市场立刻 30%、夜盘仍 30%、存档往返仍 30%）。

**⑦ 增发限售 × 新股限售（两套限售会不会互相踩）→ 已接入，读档时并回**

- 两者都加进同一个 `RestrictedShares`，但分别用 `ListingDayIndex`（两档 15/30 日）和 `CapitalLockUntilDay`（15 日）计时。
- 读档：先按上市两档重建 `RestrictedShares`，再把 `CapitalLockedShares` **并回**并夹进 `[0, Shares]`（`MarketEngine.cs:4895-4914`）。
- 断言：`TestCapitalActions` ⑬（存档往返）、`TestNewListingGraceAndRestrictedShares` ⑨。

**⑧ 5% 锁定 × 回购注销 → 已接入（间接）**

- 回购把市民池扣小 ⇒ 各桶占比下降 ⇒ `Advance` 判定跌破 5% ⇒ 自动解锁（`BlockHolderLockRules.cs:105-137`）。无需专门代码，但**无专门断言**。

**⑨ 异动锁 × 5% 锁 × T+N 冻结：三类"不许卖"的叠加 → 已接入**

- 市民可卖量 = 聚合持仓 − 三桶冻结 − 挂单占用，再被 `ClampToUnlocked` 削掉锁定桶（`BlockHolderLockRules.cs:336-387`，调用点 `ExchangeStore.cs:7458`），异动锁另有一层 `IsAbnormalLockActive`（`ExchangeStore.cs:520-532`）。
- 四个卖出入口（连续、竞价、封单、拍卖处置）共用同一收口。

**⑩ 板块准入 × 可买量：共享池的二次约束 → 已接入**
成长板散户权重 0 ⇒ 市民池只能由大户/机构吃，`MaxCitizenShares = S − R − P` 再封一次顶（`MarketEngine.cs:2320-2326`）。

**⑪ 并购 × 股本/限售/持仓 → 部分接入（见 §5 风险项 R3）**

**⑫ 重组上市（`ApproveRestructuringListing`）× 股本 → 部分接入（见 §5 风险项 R4）**

## 3. 恒等式核查结论

**问题：`总股本 = 限售 + 市民 + 机构 + 玩家 + 可买量` 现在成立吗？有断言吗？**

### 3.1 结论

**成立（在可交易的在市股票上），但它是"定义式成立"，且断言只覆盖了回购一个场景。**

- `可买量` 本身定义为 `max(0, S − R − C − P)`（`ShareSupplyRules.cs:136-142`），所以只要 `R + C + P ≤ S`，恒等式**按定义**成立。
- 真正需要守的不变量是 **`R + C + P ≤ S`**（不许超卖/超占）。当前三道闸门保证它：
  1. 玩家买单 ≤ 可买量（下单 + 竞价 + 撮合三次校验）；
  2. 市民目标持仓 ≤ `MaxCitizenShares = S − R − P`（`MarketEngine.cs:2325-2326`）；
  3. 回购注销 ≤ 市民持仓（`CapitalActionRules.BuybackSharesToCancel` 的 `cancellableShares` 夹取）。
- 例外（**刻意**）：期货（无股本）、退市空壳（`Shares=0`，由退市闸门接管）、旧档未反推股本（`Shares=0` 期间不拦，避免旧档无法交易）。

### 3.2 实测（探针，`%TEMP%\identity-probe`，编译自冻结快照，用完未留在仓库）

```
identity stage=after-30d    assetsChecked=16
identity stage=after-offering assetsChecked=16   (未触发：探针用的 id 未命中 LC_ 前缀)
identity stage=after-buyback  assetsChecked=16
identity stage=after-load   assetsChecked=16
identity stage=after-merger assetsChecked=15
merger approve=ok acquirer=LC_PB_A target=LC_PB_B
target after merge: shares=0 citizens=0 available=0 delisted=True
checks=240 failures=0
```

探针同时断言了两条更强的性质，全部通过：
- `|S − R − C − P − A| ≤ 2 股`（16 只股票 × 5 个阶段）；
- `C ≤ S − R`（市民不得吃穿自由流通）；
- 存档往返后 `heldByCitizens` 不漂移；
- 并购后目标标的 `shares=0 / citizens=0 / available=0 / delisted=true`（恒等式对退市空壳不适用，但也不会给出负数）。

### 3.3 现有断言覆盖

| 场景 | 断言 | 位置 |
| --- | --- | --- |
| 买满可买量 / 多买 1 股被拒 | `TestTotalSharesHardCap` ②③ | `TestTotalSharesHardCap` ②③ |
| 卖出释放可买量 | ④ | `TestTotalSharesHardCap` ④ |
| 市民吃满 ⇒ 玩家可买量下降 | ⑤ | `TestTotalSharesHardCap` ⑤ |
| 解禁 ⇒ 可买量增加 | ⑥ | `TestTotalSharesHardCap` ⑥ |
| 快照 `availableShares` 与四项同源 | ⑨ | `TestTotalSharesHardCap` ⑨ |
| 读档不漂移 | ⑩ | `TestTotalSharesHardCap` ⑩ |
| **回购后恒等式成立** | ⑦ | `TestCapitalActions` ⑦ |
| 增发后按新股本重算 | ③ | `TestCapitalActions` ③ |

**缺口**：恒等式没有覆盖 **重组扩股**、**并购换股**、**退市** 三个路径；也没有一条"任意随机操作 N 天后恒等式仍成立"的性质测试（本轮探针临时补了这一段，未入库）。

## 4. 修了什么

**本轮没有改任何代码/配置/版本号。** 逐条理由：

| 候选断链 | 所在文件 | 为什么没改 |
| --- | --- | --- |
| `marketCap` 有值不下发（UI 只能 `shares×price` 兜底） | `src\UI\ExchangeSnapshotWriter.cs` | **冲突文件**（别的线在用），且加 1 键会改变 374→375，需先与契约线对齐 |
| `AssetQuote.CitizenHeldShares` / `EventImpact` / `BasePrice` / `AbnormalMoveSinceDay` / `AbnormalHaltDay` 写了不读 | `src\Domain\Models.cs` + `ExchangeStore.cs` | **冲突文件**，删除会影响其他线的字段清单 |
| `buildingReady` / `closeOnWeekends` 遗留键 | Models + Writer + Setting | **冲突文件**；删键会 -2 键，按任务要求"先报告" |
| 主面板缺"熔断中"提示 / 两套熔断未互通 | `ui\src\exchange\ExchangeApp.tsx` + 扩展 `RegulationTab` | 非冲突文件，但属于**新增 UI 区 + 跨线口径统一**（要先定"哪套熔断是权威"），超出"修断链"边界 |
| 竞价挂单手数缺断言 | `tests\DomainSmokeTests.cs` | 测试文件正被另一条线改（mtime 01:41），写入会冲突 |

> 结论：本轮所有**确认的死链都落在冲突文件或需要产品决策的位置**，按"遇冲突只报告"的铁律，全部转入 §5 移交。

## 5. 没修但必须让玩家知道的

按风险从高到低。

**R1（P1，玩家可见 / 两条线未互通）存在**两套互不相通的"熔断"**。**
- 主模组：`s_MarketHalted` + `s_MarketHaltReason`（`ExchangeStore.cs:6891-6927`），**会拦所有下单**（`：6945` "Market is halted: …"），并以快照 `marketHalted` / `haltReason` 下发（`:9416-9417`）。
- 扩展面板：`RegulationTab.tsx` 的「熔断状态 / 熔断横幅」读的是**扩展自己的** `regulator.circuitBroken`（`ExtensionStore.cs:439` ← `RegulationEngine.CircuitBroken`），由指数跌幅触发。
⇒ **主模组熔断时，扩展面板照样显示"正常"**；而主模组快照的 `marketHalted/haltReason` 在主面板 0 消费者（实时复核：`ui\src` 排除 types.ts 后无属性读取、无"熔断"字样）。
风险：监管/人工熔断发生后，玩家在面板上看不到任何状态，只在下单时吃到英文拒单串；两套熔断同时触发时界面更是自相矛盾。

**R2（P1，玩家可见）市场时钟细项 6 个键没有 UI。**
`nightSession`、`clockSource`、`tradingSessionOpen`、`tradingSessionMinutes`、`tradingSessionDayOfWeek`、`tradingSessionState`（`ExchangeStore.cs:9596-9620`）。
风险：夜盘（21:00–02:30）期间玩家看到"已开市"但只有期货能成交，界面无法解释"这是夜盘"。

**R3（P1，口径风险）并购换股用的是旧字段 `CitizenHoldingQuantity`，不是权威的 `CitizenHeldShares`。**
`ExchangeStore.cs:13316-13319`：`acquirer.CitizenHoldingQuantity += converted; target.CitizenHoldingQuantity = 0`，**没有**同步 `CitizenHeldShares` / `CitizenHeldSharesPrev` / `CitizenHoldingValue`。
`MarketEngine.cs:2385` 每拍又用 `CitizenHeldShares = CitizenHoldingQuantity` 反推 ⇒ 换股结果**依赖下一拍之前的窗口**，且下一拍的市民分配会用外部资金流重算目标（`CitizenHoldingValue`），换股可能被抹掉。
风险：读档/下一拍后"被收购方市民股数凭空消失"或"换股价值没有落到收购方"，且**无断言**（`TestMergerEngine` 只查公司数/改名/股本，没查持仓）。

**R4（P2，经济口径）重组上市扩股不调整任何持有人。**
`ExchangeStore.cs:7874-7877`：`asset.Shares *= multiplier`（上限 10×），但 `RestrictedShares`、`CitizenHeldShares`、玩家 `Position.Quantity` 都不动 ⇒ 市值凭空 ×N、限售占比被稀释、玩家持股比例被摊薄。
可解释为"注入资产发行新股"，但**没有断言**证明这是有意为之（`TestRiskWarningAndDelisting` 只查改名/状态/herd）。

**R5（P2，隐性"看得到但没人验证"）64 个键有 UI 无断言。**
其中玩家可见且容易回归的：`unlockProgress`（解锁进度条）、`listingNotice`（新股公告）、`restrictedReleaseDay`（解除日）、`auctionRemainingMinutes`（竞价倒计时）、`leaderboardChangePercent/KeepDays/TurnoverPercent`（龙虎榜空态文案的实际阈值）。

**R6（P3，历史坑现状）`AssetQuote.CitizenHeldShares` 仍然是死字段。**
`quote.CitizenHeldShares` 全仓**没有赋值、没有写出、没有读取**（`Models.cs:1342` 声明）。真正生效的是 `MarketAsset.CitizenHeldShares`（进 `ShareSupplyRules` / 5% 锁定 / 回购）。
同类还有 `EventImpact`、`BasePrice`、`AbnormalMoveSinceDay`、`AbnormalHaltDay`（赋值了但没写 JSON、也没人读）。

**R7（P3，在飞）市民资金池 13 键：写入端已接、消费端还没接。**
审计开始时：`CitizenCash*` / `CitizenAssets*` / `CitizenDaily*` / `CitizenFeePaidTotal` / `CitizenCashEngaged` 只声明、从不赋值、从不写出（判 ❌）。
审计结束前（01:56 复核）：资金池线已把写入接到 `ExchangeStore.cs:9375-9387`，写入器也补齐了 13 个键（374 → **387**，`verify-snapshot` PASS 387）；但 **UI 消费端仍为 0**（`citizen-ui` 与主面板都没有读取任何 `citizenCash*` 键）。
⇒ 现在这 13 键是"写出去了但玩家看不见"，不要误以为已交付；本轮不动，留给该线继续接 UI。

## 6. 五项验收原文（本轮未改代码，仅记录基线）

```
1) build-csharp  :（本轮未改 C#）最后一次由并行的构建线产出 dist\FinanceExchange\FinanceExchange.dll @ 01:43:36
2) tests         : Domain smoke tests passed: 6632（01:40 基线）/ 6736（01:52 收尾复跑），两次 exit 0
3) verify-snapshot: 01:39 基线 writer keys 374 / expected 377 → PASS (374 keys)
                   01:56 复核 writer keys 387（+13 资金池键）→ PASS (387 keys)
                   注：01:56 更早一次瞬时读到 387/390 + exit 1，是资金池线写入中途的抖动，重跑即 PASS
4) 探针           : identity-probe checks=240 failures=0（16 标的 × 5 阶段 + 退市空壳）
5) 版本号         : 0.5.5 未改（FinanceExchange.Mod.csproj / ui\mod.json）
```

## 附：如何复核本报告

```powershell
# 1) 全量矩阵（374 行）
Import-Csv docs\data-wiring-audit-0.5.5\field-matrix-0.5.5.csv | Where-Object { $_.结论 -eq '❌' } | Format-Table

# 2) 某个键的读写点
Select-String -Path src\Domain\*.cs -Pattern 'AvailableShares'
Select-String -Path ui\src\exchange\*.tsx -Pattern 'availableShares'

# 3) 快照键数
tools\verify-snapshot.cmd
```

## 附录 A：❌ 死字段全表（39 条）

| # | 字段 | 组 | 写入点 | 消费点 | 存档 | 断言数 | 说明（为什么玩家看不到 / 该怎么处理） |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | `regulatorTax` | 成交行 | `组内构造` | 无 |  | 2 | 单笔成交印花税；UI 只显示 fee |
| 2 | `abnormalMoveNotices` | 顶层 | `ExchangeStore.cs:9536` | 无 | 派生 | 0 | 异动公告数组；扩展面板改用 abnormal.rows |
| 3 | `auctionAvailable` | 顶层 | `ExchangeStore.cs:9450` | 无 | 派生 | 0 | 拍卖可用性布尔；UI 只显示 pendingCount |
| 4 | `auctionRecords` | 顶层 | `ExchangeStore.cs:9449` | 无 | 派生 | 3 | 违约拍卖记录数组；UI 未展示 |
| 5 | `buildingReady` | 顶层 | `ExchangeStore.cs:9277` | 无（仅注释） | 派生 | 2 | 遗留：建筑门槛 v0.5.5 已取消；UI 只在注释里提到它 |
| 6 | `capitalActions` | 顶层 | `组内构造` | 无 | - | 0 | 增发/回购公告数组；UI 改用逐标的 capitalActionNotice |
| 7 | `citizenNetFlow` | 顶层 | `ExchangeStore.cs:9280` | 无 | 派生 | 0 | 市民净流入；主面板只显示 citizenParticipation |
| 8 | `clockSource` | 顶层 | `ExchangeStore.cs:9596` | 无 | N | 1 | 时钟来源；主面板只用 clockStatus 一句话 |
| 9 | `closeOnWeekends` | 顶层 | `ExchangeStore.cs:9615` | 无（遗留） | 派生 | 16 | 遗留：恒写 false；Setting 已 [SettingsUIHidden]；域层不读 |
| 10 | `haltReason` | 顶层 | `ExchangeStore.cs:9417` | 无 | Y | 2 | 熔断原因；主面板整个"熔断"区都不存在 |
| 11 | `lastLoanApprovalStatus` | 顶层 | `ExchangeStore.cs:9495` | 无 | N | 0 | 最近审批结果；UI 用 loanApprovalHistory 列表 |
| 12 | `nightSession` | 顶层 | `ExchangeStore.cs:9618` | 无 | 派生 | 2 | 夜盘标记；主面板未接（玩家无法知道"为什么只有期货能成交"） |
| 13 | `sealedBuyValueTotal` | 顶层 | `ExchangeStore.cs:9899` | 无 | 派生 | 1 | 封单总额；UI 用每标的 sealedBuyVolume |
| 14 | `sealedSellValueTotal` | 顶层 | `ExchangeStore.cs:9900` | 无 | 派生 | 1 | 封单总额；UI 用每标的 sealedSellVolume |
| 15 | `tradingSessionDayOfWeek` | 顶层 | `ExchangeStore.cs:9610` | 无 | N | 2 | 周几；主面板未接 |
| 16 | `tradingSessionMinutes` | 顶层 | `ExchangeStore.cs:9611` | 无 | N | 2 | 当日分钟数；主面板未接 |
| 17 | `tradingSessionOpen` | 顶层 | `ExchangeStore.cs:9608` | 无 | 派生 | 1 | 是否开市；主面板用 tradingSessionLabel |
| 18 | `citizenHoldingQuantity` | 每标的 | `ExchangeStore.cs:9703` | 无 | N | 4 | 旧口径（每标的持仓数量）；且不进存档 |
| 19 | `citizenHoldingValue` | 每标的 | `ExchangeStore.cs:9702` | 无 | N | 6 | 旧口径（每标的持仓市值）；UI 改用 positions / heldByCitizens |
| 20 | `hasPosition` | 每标的 | `ExchangeStore.cs:9708` | 无 | 派生 | 1 | 旧口径；UI 用 positions[].side 判断 |
| 21 | `positionQuantity` | 每标的 | `ExchangeStore.cs:9709` | 无 | 派生 | 2 | 旧口径；UI 用 positions[].quantity |
| 22 | `positionSide` | 每标的 | `ExchangeStore.cs:9872` | 无 | 派生 | 4 | 旧口径；UI 用 positions[].side |
| 23 | `riskDelistingLimited` | 每标的 | `ExchangeStore.cs:9760` | 无 | 派生 | 1 | 整理期 ±10% 阶段标记；扩展桥改按 riskDelistingDayIndex 自推 |
| 24 | `suspendReason` | 每标的 | `ExchangeStore.cs:9719` | 无 | 派生 | 2 | 停牌原因有下发，主面板只显示"停牌"不显示原因 |
| 25 | `baseValue` | 子对象行 | `组内构造` | 无 |  | 1 | 指数基期点位；UI 未展示 |
| 26 | `claimed` | 子对象行 | `组内构造` | 无 |  | 3 | 拍卖已收回金额；UI 读顶层 lastAuctionRecovered |
| 27 | `interestPaid` | 子对象行 | `组内构造` | 无 |  | 0 | 市民贷款累计已付利息（汇总）；UI 未展示 |
| 28 | `issuePricePercent` | 子对象行 | `组内构造` | 无 |  | 1 | 债券发行价百分位；UI 只读 pricePercent/yieldPercent |
| 29 | `lastAccrualDay` | 子对象行 | `组内构造` | 无 |  | 1 | 银行上次结息日；UI 未展示 |
| 30 | `owedInterest` | 子对象行 | `组内构造` | 无 |  | 1 | 处置标的欠息；UI 只显示 totalOwed |
| 31 | `owedPenalty` | 子对象行 | `组内构造` | 无 |  | 1 | 处置标的违约金；UI 只显示 totalOwed |
| 32 | `owedPrincipal` | 子对象行 | `组内构造` | 无 |  | 1 | 处置标的欠本金；UI 只显示 totalOwed |
| 33 | `playerAffected` | 子对象行 | `组内构造` | 无 |  | 1 | 交割记录"是否影响玩家"；UI 不读 |
| 34 | `sharesBefore` | 子对象行 | `组内构造` | 无 |  | 1 | 公告行内"事件前股本"；整个 capitalActions 数组无人读 |
| 35 | `startingCapital` | 子对象行 | `组内构造` | 无 |  | 0 | 账户期初资金；UI 未展示 |
| 36 | `totalBought` | 子对象行 | `组内构造` | 无 |  | 1 | 债券累计买入；UI 未展示 |
| 37 | `totalCouponPaid` | 子对象行 | `组内构造` | 无 |  | 3 | 债券累计付息；UI 用 citizenCouponPaid |
| 38 | `totalSold` | 子对象行 | `组内构造` | 无 |  | 1 | 债券累计卖出；UI 未展示 |
| 39 | `writeOff` | 子对象行 | `组内构造` | 无 |  | 5 | 拍卖核销金额；UI 读顶层 lastAuctionWriteOff |

## 附录 B：⚠️ 部分通全表（66 条）

| # | 字段 | 组 | 写入点 | 消费点 | 断言数 | 缺哪一环 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `returnOnMargin` | 持仓行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 2 | `activeCitizenTraders` | 顶层 | `ExchangeStore.cs:9281` | 桥接 | 0 | 缺断言 |
| 3 | `auctionImbalance` | 顶层 | `ExchangeStore.cs:9657` | 主面板 | 0 | 缺断言 |
| 4 | `auctionPendingCount` | 顶层 | `ExchangeStore.cs:9452` | 主面板 | 0 | 缺断言 |
| 5 | `auctionPhaseLabel` | 顶层 | `ExchangeStore.cs:9631` | 主面板 | 0 | 缺断言 |
| 6 | `auctionRemainingMinutes` | 顶层 | `ExchangeStore.cs:9632` | 主面板 | 0 | 缺断言 |
| 7 | `auctionRequireApproval` | 顶层 | `ExchangeStore.cs:9451` | 主面板 | 0 | 缺断言 |
| 8 | `auctionUnmatchedVolume` | 顶层 | `ExchangeStore.cs:9656` | 主面板 | 0 | 缺断言 |
| 9 | `bankDepositRatePercent` | 顶层 | `ExchangeStore.cs:9442` | 主面板 | 0 | 缺断言 |
| 10 | `blockHolderInstitutionMinRemainingDays` | 顶层 | `ExchangeStore.cs:9336` | 扩展面板 | 0 | 缺断言 |
| 11 | `blockHolderRetailMinRemainingDays` | 顶层 | `ExchangeStore.cs:9334` | 扩展面板 | 0 | 缺断言 |
| 12 | `bondCitizenFlow` | 顶层 | `ExchangeStore.cs:9433` | 主面板 | 0 | 缺断言 |
| 13 | `bondYieldPercent` | 顶层 | `ExchangeStore.cs:9430` | 主面板 | 0 | 缺断言 |
| 14 | `citizenParticipation` | 顶层 | `ExchangeStore.cs:9279` | 主面板/桥接 | 0 | 缺断言 |
| 15 | `citizenServiceFees` | 顶层 | `ExchangeStore.cs:9282` | 桥接 | 0 | 缺断言 |
| 16 | `cityBank` | 顶层 | `ExchangeStore.cs:9438` | 主面板 | 0 | 缺断言 |
| 17 | `isPaused` | 顶层 | `ExchangeStore.cs:9271` | 主面板 | 0 | 缺断言 |
| 18 | `lastMergerStatus` | 顶层 | `ExchangeStore.cs:9504` | 扩展面板 | 0 | 缺断言 |
| 19 | `leaderboardChangePercent` | 顶层 | `ExchangeStore.cs:9424` | 主面板 | 0 | 缺断言 |
| 20 | `leaderboardKeepDays` | 顶层 | `ExchangeStore.cs:9422` | 主面板 | 0 | 缺断言 |
| 21 | `leaderboardTurnoverPercent` | 顶层 | `ExchangeStore.cs:9425` | 主面板 | 0 | 缺断言 |
| 22 | `loanPendingApplications` | 顶层 | `ExchangeStore.cs:9492` | 主面板 | 0 | 缺断言 |
| 23 | `loanPendingCount` | 顶层 | `ExchangeStore.cs:9493` | 主面板 | 0 | 缺断言 |
| 24 | `marketHalted` | 顶层 | `ExchangeStore.cs:9416` | 桥接（扩展面板） | 2 | 缺 UI（主面板无熔断区） |
| 25 | `mergerProposals` | 顶层 | `ExchangeStore.cs:9500` | 扩展面板 | 0 | 缺断言 |
| 26 | `pendingDisposals` | 顶层 | `ExchangeStore.cs:9448` | 主面板 | 0 | 缺断言 |
| 27 | `settlementEnabled` | 顶层 | `ExchangeStore.cs:9508` | 主面板 | 0 | 缺断言 |
| 28 | `settlementEstimateCount` | 顶层 | `ExchangeStore.cs:9513` | 主面板 | 0 | 缺断言 |
| 29 | `settlementEstimateNotional` | 顶层 | `ExchangeStore.cs:9514` | 主面板 | 0 | 缺断言 |
| 30 | `tradingSessionState` | 顶层 | `ExchangeStore.cs:9599` | 主面板（仅注释）/桥接 | 3 | 缺 UI（主面板仅注释） |
| 31 | `citizenFloatPercent` | 每标的 | `ExchangeStore.cs:9705` | 主面板 | 0 | 缺断言 |
| 32 | `daysToExpiry` | 每标的 | `ExchangeStore.cs:9707` | 主面板 | 0 | 缺断言 |
| 33 | `expiryDay` | 每标的 | `ExchangeStore.cs:9706` | 主面板 | 0 | 缺断言 |
| 34 | `forecastTriggerKind` | 每标的 | `ExchangeStore.cs:9742` | 扩展面板/桥接 | 0 | 缺断言 |
| 35 | `listingNotice` | 每标的 | `ExchangeStore.cs:9773` | 主面板 | 0 | 缺断言 |
| 36 | `openInterest` | 每标的 | `ExchangeStore.cs:9689` | 主面板 | 0 | 缺断言 |
| 37 | `restrictedReleaseDay` | 每标的 | `ExchangeStore.cs:9770` | 主面板 | 0 | 缺断言 |
| 38 | `unlockCurrent` | 每标的 | `ExchangeStore.cs:9711` | 主面板 | 0 | 缺断言 |
| 39 | `unlockDescription` | 每标的 | `ExchangeStore.cs:9716` | 主面板 | 0 | 缺断言 |
| 40 | `unlockProgress` | 每标的 | `ExchangeStore.cs:9713` | 主面板 | 0 | 缺断言 |
| 41 | `unlockRequired` | 每标的 | `ExchangeStore.cs:9712` | 主面板 | 0 | 缺断言 |
| 42 | `acquirerName` | 子对象行 | `组内构造` | 扩展面板 | 0 | 缺断言 |
| 43 | `announcementBody` | 子对象行 | `组内构造` | 扩展面板/桥接 | 0 | 缺断言 |
| 44 | `announcementTitle` | 子对象行 | `组内构造` | 扩展面板/桥接 | 0 | 缺断言 |
| 45 | `appliedImpact` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 46 | `canUpgrade` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 47 | `cumulativeDeviationPercent` | 子对象行 | `组内构造` | 扩展面板/桥接 | 0 | 缺断言 |
| 48 | `detectedDay` | 子对象行 | `组内构造` | 扩展面板/桥接 | 0 | 缺断言 |
| 49 | `failureReason` | 子对象行 | `组内构造` | 扩展面板/桥接 | 0 | 缺断言 |
| 50 | `gainsProgress` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 51 | `gainsRequiredForNext` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 52 | `lastDayIndex` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 53 | `maxLevel` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 54 | `netImpactPercent` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 55 | `placedDay` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 56 | `proposedDay` | 子对象行 | `组内构造` | 扩展面板 | 0 | 缺断言 |
| 57 | `queuePosition` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 58 | `releaseDay` | 子对象行 | `组内构造` | 扩展面板/桥接 | 0 | 缺断言 |
| 59 | `riskSymbol` | 子对象行 | `组内构造` | 主面板/扩展面板 | 0 | 缺断言 |
| 60 | `serviceUnlock` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 61 | `severity` | 子对象行 | `组内构造` | 扩展面板/桥接 | 0 | 缺断言 |
| 62 | `targetName` | 子对象行 | `组内构造` | 扩展面板 | 0 | 缺断言 |
| 63 | `totalLoss` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 64 | `totalNotional` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 65 | `uniqueUnlock` | 子对象行 | `组内构造` | 主面板 | 0 | 缺断言 |
| 66 | `windowDays` | 子对象行 | `组内构造` | 扩展面板/桥接 | 0 | 缺断言 |

## 附录 C：✅ 分组计数（269 条，逐条明细见 ield-matrix-0.5.5.csv）

| 组 | ✅ 数量 |
| --- | --- |
| 成交行 | 2 |
| 持仓行 | 5 |
| 顶层 | 92 |
| 每标的 | 48 |
| 子对象行 | 122 |

---

审计人：数据接入审计线（只读） · 基准快照 2026-10-28 01:42:57 · 版本 0.5.5

