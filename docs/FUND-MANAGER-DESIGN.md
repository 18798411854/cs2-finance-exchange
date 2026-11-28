# 基金经理（轻量版）设计

- 状态：Q012 设计原文；2026-11-28 已进入实现与验证阶段，当前实现口径与验收结果见第 14 节。
- 日期：2026-11-27
- 台账：Q012；上游为 T004，并行输入为 A003 接入审计与 T005 规格。
- 本轮范围：只新增本文，不改源码、前端、测试、白名单、schema、版本号或 `Mod.cs` 注册顺序。

## 1. 结论与边界

v1 推荐**只持现金的模拟基金**：玩家最多持有 3 只基金，基金用策略篮子计算每日模拟收益，但不买真实股票，不改变任何股票的持仓、股本、限售股、市民持仓或可买池。

选择理由：

1. 同时满足“轻量版”和“禁止第二套股份账本”的硬约束。
2. 不触碰 `Position`、`TradingEngine.FindMergeTarget`、`ShareSupplyRules` 与市民持仓收敛路径，避免玩家仓、基金仓、市民仓互相合并。
3. 盈亏、申赎和费用都有明确现金对手方，可以用守恒探针验证，不产生影子资产。

明确不做：

- 不在 `Position` 上加 `FundId`，不建立基金逐标的股数账本。
- 不把基金净值伪装成可交易持仓，不向 `ShareSupplyRules` 提供基金份额。
- 不新建市民储蓄桶或机构资金池；外部投资者只以既有市民三桶现金的**聚合对手方**出现。
- 不让基金现金变成玩家可自由花费的现金；只有申赎和费用按明确路径在玩家钱包与基金现金之间搬运。
- 不改 `kCurrentSchemaVersion = 3`、`ExchangeStore.kSchemaVersion`、核心 401 键或 `Mod.cs` 注册顺序。

> 与 T005 的关系：本文接受其“只持现金”方向，但对其中的市民费用守恒、业绩报酬高水位、年化日数、清盘失败处理和扩展键数量提出修正。实现前应先把这些差异收回一份规格，不能后端与探针各用一套口径。

## 2. 唯一资产模型

### 2.1 状态

每只基金只有一份 `FundState`，核心字段如下：

| 字段 | 含义 |
|---|---|
| `Id` / `Name` | 存档内唯一 id；名称为 1–16 字符，禁止 `|` 和换行 |
| `Strategy` | Broad / Dividend / Growth / Event |
| `CreatedDay` / `LastSettledDay` | 创建日与最近结算日 |
| `Cash` | **唯一基金资产** |
| `TotalShares` / `PlayerShares` / `ExternalShares` | 总份额、玩家经理份额、外部投资者份额 |
| `Nav` | 最新单位净值，缓存值；权威公式始终是 `Cash / TotalShares` |
| `ExternalHighWaterAmount` | 外部份额的高水位**金额**，不是第二个现金池 |
| `MgmtFeeAnnual` | 年化管理费率 |
| `Open` | 是否接受外部申购 |
| `LastFeeDay` / `LastRebalanceDay` | 上次收费与再平衡日 |
| `LowNavDays` | 连续低于清盘线的天数 |
| `DayPnl` / `TotalPnl` | 最近一日实际结算盈亏 / 累计实际策略盈亏 |
| `MgmtFeePaid` / `PerfFeePaid` | 累计支付给玩家的费用 |
| `SettlementShortfall` | 市民侧未全额承接的累计目标盈亏绝对值，只记录、不补钱 |
| `Basket` | 最多 12 行的标的权重；没有股数 |
| `ReturnHistory` | 最近 5 个已结算日的实际 NAV 收益率 |
| `Notice` | 最近一次用户可见状态 |

不变量：

```text
TotalShares = PlayerShares + ExternalShares
AUM = Cash
NAV = Cash / TotalShares
PlayerShares × NAV + ExternalShares × NAV = Cash
```

`Nav` 是派生缓存，不允许成为独立真相源。任何现金变动后必须重算，显示和下单均读取同一结果。

### 2.2 为什么不是真实持股

真实持股会要求基金仓位进入既有唯一持仓账本，并修改按“标的＋方向”合并仓位的 `TradingEngine.FindMergeTarget`、账户权益汇总、保证金、派息和总股本占用。它会把一个轻量玩法扩展成交易引擎改造，并显著增加串账风险。v1 因此明确选择净值跟踪；篮子只是收益计算输入，不是资产。

## 3. 份额、申购、赎回与资金来源

### 3.1 玩家资金

玩家资金只走既有 `TradingEngine.Account.Cash`：

- 创建：`Cash -= Seed`，`Fund.Cash += Seed`，`PlayerShares += Seed / 1.0`。
- 玩家申购：按当前 NAV 增发玩家份额；`Cash -= Amount`，`Fund.Cash += Amount`。
- 玩家赎回：按当前 NAV 销毁玩家份额；`Fund.Cash -= Amount`，`Cash += Amount`。
- 费用：`Fund.Cash -= Fee`，`Cash += Fee`。

以上路径都不经过市民池，不新增钱包字段。申购与赎回在现金和份额上必须使用同一个 NAV 精度；先算份额、后结算现金，失败时整体回滚，不能只改一侧。

### 3.2 外部资金

外部投资者是既有市民三桶现金的聚合代表，不新增账户。所有外部现金流必须经 `MarketEngine.SettleCitizenTradeNotional`，不得直接改三桶余额。

该接口现行语义必须原样复用：

- 正数：市民买入，市民现金减少，返回基金实际收到的金额。
- 负数：市民卖出，市民现金增加，返回基金实际支付的净额绝对值。
- 市民现金不足时，正数端会缩量；基金只能按**实际返回值**记现金和份额。
- 未启用市民资金池时不返回资金；外部申购、赎回、策略盈亏和调仓成本全部冻结。

具体口径：

```text
外部申购目标 X > 0：
received = SettleCitizenTradeNotional(X)
Fund.Cash += received
ExternalShares += received / preNAV
ExternalHighWaterAmount += received

外部赎回目标 Y > 0：
Y = min(Y, ExternalShares × preNAV, Fund.Cash)
paid = SettleCitizenTradeNotional(-Y)
redeemedShares = paid / preNAV
Fund.Cash -= paid
ExternalShares -= redeemedShares
ExternalHighWaterAmount -= redeemedShares / oldExternalShares × oldExternalHighWaterAmount
```

再平衡和策略盈亏也复用同一收口。若实际结算额小于目标金额，只按实际现金变动更新 NAV，并把未承接部分累加进 `SettlementShortfall`；**不能先记完整目标盈亏再靠 Notice 补解释**。

### 3.3 费用与守恒的关系

`SettleCitizenTradeNotional` 含既有市民交易费，因此“基金现金变化＋市民现金变化＝0”在含费路径上并不严格成立。正确探针口径是：

```text
Δ玩家现金 + ΣΔ基金现金 + Δ市民现金 + Δ既有费用沉淀 = 0
```

例如市民申购 100、费率 0.1%：基金 +100，市民 -100.1，费用沉淀 +0.1。费用沉淀不是本玩法新造的现金，也不转给玩家。只有基金管理费和业绩报酬是从基金转给玩家的费用。

## 4. 管理费与业绩报酬

### 4.1 管理费

建议默认 1.5%/年，允许 0.5%–2.0%。创建时 `LastFeeDay = CreatedDay`、`LastRebalanceDay = CreatedDay`，避免首次日结把 `-1` 当成已过去的天数。日结时：

```text
elapsedDays = max(0, day - LastFeeDay)
fee = min(Fund.Cash, Fund.Cash × MgmtFeeAnnual × elapsedDays / kDaysPerYear)
Fund.Cash -= fee
玩家现金 += fee
LastFeeDay = day
```

`kDaysPerYear` 应复用 `CityBankRules.kDaysPerYear = 360`，不要在新玩法里另写 365 或 12。若产品坚持按 12 个游戏日为一年，需要用户明确拍板并一次性统一常量、界面文案和探针；不能两套口径并存。

### 4.2 业绩报酬

建议 15%，每 3 个游戏日结晶一次，只向外部投资者份额收取；玩家经理种子份额不参与业绩报酬。

不能直接使用“全局 NAV 高水位 × 总份额”而不处理申赎：净值下跌后新申购的资金会被错误地收取旧亏损恢复部分的报酬。轻量方案是维护聚合高水位金额：

```text
externalValue = ExternalShares × preFeeNAV
feeTarget = max(0, externalValue - ExternalHighWaterAmount) × 15%
fee = min(feeTarget, Fund.Cash)
Fund.Cash -= fee
玩家现金 += fee
postFeeNAV = Fund.Cash / TotalShares
ExternalHighWaterAmount = ExternalShares × postFeeNAV
```

外部申购时把实际申购金额加入高水位金额；外部赎回时按销毁份额比例扣减高水位金额。这样新本金不被算作业绩，亏损恢复超过对应高水位时才收费。

若现金不足以支付目标报酬，只支付实际现金能承担的部分，并把高水位重置为收费后的实际值；不挂一个无人结算的应付款，也不把未收金额留到下次重复追收。现金不足本身写入 `Notice`。

费用顺序固定为：管理费 → 再平衡 → 策略盈亏 → 外部自动流 → 业绩报酬 → 重算 NAV → 清盘检查。

## 5. 四种策略与再平衡

### 5.1 候选数据

`FundRules` 只接收纯 `FundCandidate`，由 `ExchangeStore` 从现有领域数据装配。候选字段：

- `AssetId` / `Symbol`
- `Price` / `PrevClose`
- `MarketCap = Shares × Price`
- `DividendYield = DividendRules.AnnualYield(assetId)`
- `DividendCashYieldToday`：仅在实际派息日取 `DividendRules.PayoutYieldFor(assetId)`，否则 0
- `Momentum20`
- `EventMagnitude`

边界：

- 只收在市股票，排除期货、退市空壳、停牌和非法价格。
- `MarketAsset` 没有 `DividendRate` 字段，不能臆造；股息率唯一来源是 `DividendRules.AnnualYield`。
- 20 日动量从 `DailyCandles` 的已完成日线计算，至少需要 22 根；样本不足时不入选 Growth。
- 事件强度优先从现有 `ActiveMarketEvent.MagnitudePercent` 与 `MarketEventRules.AppliesTo` 适配；无事件时为 0。若接入成本过高，v1 可退化为“绝对日涨跌幅＋动量”，但 UI 必须称“事件/波动”，不能伪称读取了事件表。

### 5.2 篮子

| 策略 | 选择 | 权重 |
|---|---|---|
| Broad 宽基 | 总市值前 12 | 市值占比 |
| Dividend 红利 | 年化股息率前 12 | 股息率占比 |
| Growth 成长 | 20 日正动量前 12 | 正动量占比 |
| Event 事件 | 事件强度前 12，不足时用正动量补齐 | `事件强度 + 动量` 归一 |

最多 12 只；至少一只有效候选时权重归一为 1，无有效候选时为空篮子。重复标的去重。权重、标的数和归一化都由 `FundRules` 一次算好，前端不复算。

### 5.3 日收益

```text
assetTotalReturn = Price / PrevClose - 1 + DividendCashYieldToday
basketReturn = Σ(weight × assetTotalReturn)
basketReturn = clamp(basketReturn, -5%, +5%)
targetPnl = prePnlCash × 95% × basketReturn
actualPnl = 市民收口实际结算的基金现金变化
```

派息日加入现金股息回报，避免“红利策略”在除权日被无理由惩罚。5% 现金不参与模拟收益；单日 ±5% 夹子限制尾部损失。

每 5 个游戏日再平衡一次；调仓成本为目标 AUM 的 0.1%，从基金现金转向市民。市民池未启用时允许更新篮子元数据，但不扣成本、不结算策略盈亏，NAV 保持不变并显示原因。

### 5.4 外部自动流

基金创建满 3 日后，且 `Open=true`、市民池启用时：

```text
rating = clamp(1 + 最近3个实际NAV收益率均值 × 20, 0.5, 1.5)
targetFlow = AUM × 2% × (rating - 1)
targetFlow = clamp(targetFlow, -AUM × 10%, +AUM × 10%)
```

正数为申购，负数为赎回；实际金额仍受市民现金与份额约束。自动流不得绕过最小单位精度、现金充足和份额上限校验。

## 6. 日结、清盘与失败处理

日结必须由现有 `LastSettledDay == DayIndex` 幂等闸门保护，建议挂在 `SettleDividends` 之后、融资利息结算之前：

1. 校验基金状态；空列表直接返回。
2. 对当日已结算基金直接返回。
3. 收管理费。
4. 判断是否再平衡并扣成本。
5. 计算篮子收益，经市民收口结算实际盈亏。
6. 更新实际日收益、累计盈亏和 5 日历史。
7. 处理外部自动流。
8. 判断业绩报酬结晶日并收费。
9. 重算 NAV。
10. 更新连续低净值天数；设置 `LastSettledDay` 和 `s_Revision`。

清盘线建议 NAV < 0.2 连续 3 个游戏日。手动清盘和自动清盘走同一路径：

- 正常现金足额时，玩家份额与外部份额分别按 NAV 兑付。
- 外部份额存在但市民池未启用时，**拒绝清盘并保留基金与全部份额**，提示“市民资金池未启用，无法清盘”。不能一边删除基金一边只把欠款记成展示字段，那会消灭外部投资者权益。
- 任何一步失败都整体回滚；已经完成玩家兑付时，剩余现金必须仍足以覆盖外部份额，否则不允许提交。
- 清盘成功后从活动列表移除，并保留一条当日结果 Notice 供前端显示。

## 7. 快照扩展契约

所有新键只进入现有顶层 `ext`。`funds` 数组最多 3 行，禁止无界数组。

### 7.1 顶层键

| 键 | 类型 | 说明 |
|---|---|---|
| `funds` | array | 活动基金列表 |
| `fundLimit` | number | 3 |
| `fundUnlockLevel` | number | 3 |
| `fundPoolAvailable` | number | 市民池是否可用，写 0/1 |

### 7.2 `funds[]` 行键

以下 22 个键全部需要登记白名单：

```text
fundId
fundName
fundStrategy
fundStrategyName
fundOpen
fundNav
fundTotalShares
fundPlayerShares
fundExternalShares
fundAum
fundCash
fundDayPnl
fundTotalPnl
fundMgmtFeePaid
fundPerfFeePaid
fundMgmtFeeAnnual
fundHighWaterNav
fundCreatedDay
fundLastRebalanceDay
fundLowNavDays
fundSettlementShortfall
fundNotice
```

`fundOpen` 写数字 0/1，不写裸布尔。`fundHighWaterNav` 是 `ExternalHighWaterAmount / ExternalShares` 的显示值；外部份额为 0 时写 0。

**计数修正**：白名单按实际 `PropertyName` 叶子键计数，不是只数 4 个顶层键。当前 194 个扩展键加上上述 26 个唯一键，契约应变为 **401 core + 220 ext**。T005 的“194 → 198”漏算了 22 个行键，不能为了凑 198 而漏登白名单。若以后展示篮子，再单独增加 `fundBasket` 及 `fundHoldingAssetId`、`fundHoldingSymbol`、`fundHoldingWeight` 四个键。

### 7.3 写入与前端

- 使用 Colossal `IJsonWriter` 的 `PropertyName / TypeBegin / TypeEnd / ArrayBegin / ArrayEnd / Write`，不照搬 Newtonsoft API。
- 每个对象块先写 `PropertyName`；数组先 `ArrayBegin(count)`。
- `ui/src/exchange/types.ts` 中所有新字段可选；`ext` 缺失就是空态。
- 前端只展示 C# 算好的 NAV、费用、盈亏和状态，不自行计算。

## 8. 触发器契约

全部使用单字符串打包参数，前端封装与 C# `RawTriggerBinding` 名称逐字一致：

| 触发器 | 参数 | 行为 |
|---|---|---|
| `createFund` | `name|strategy|seed|mgmtPercent` | 创建 |
| `subscribeFund` | `fundId|amount` | 玩家申购 |
| `redeemFund` | `fundId|amount` | 玩家赎回 |
| `setFundOpen` | `fundId|0/1` | 开关外部申购 |
| `closeFund` | `fundId` | 清盘 |

`strategy`：0=Broad、1=Dividend、2=Growth、3=Event。C# 使用 `CultureInfo.InvariantCulture` 解析，校验段数、有限数、id 和名称；非法输入返回明确文案，不抛异常。每个 handler 只打一行 `count=N` 诊断日志，不循环刷屏。

创建门槛：交易所等级 ≥3、活动基金少于 3 只、种子 100 万–10 亿、玩家现金充足。玩家申赎单笔下限 1 万；赎回不得超过玩家份额价值与基金现金。所有金额先校验后结算。

## 9. 存档与旧档降级

- 在 `ExchangeStateData` 增加可空 `FundStateData`，不升 schema。
- `FundStateData` 包含基金列表与幂等结算标记；导出深拷贝，导入重新校验。
- 旧档没有该字段：视为“从未创建基金”，显示空态，不自动建基金、不发种子、不迁移玩家现金。
- 新档合法字段往返必须保留现金、份额、高水位金额、费用、篮子、历史与结算日。
- 非法 id、NaN、Infinity、负现金、份额不等于现金/NAV、负数权重都不得进入交易路径。
- 含非零现金的损坏基金块不能静默丢弃后覆盖原存档；应保留原文件并暂停落盘，或进入只读修复状态。普通旧档缺字段仍必须无感降级，不能误触发保护。

现有 `File.WriteAllText` 不是原子替换；第一阶段不要求顺手重构存档，但任何新增导入失败路径都必须遵守“不覆盖原档”原则。

## 10. 测试清单

`FundProbe` 至少覆盖：

1. 创建门槛：等级不足、已有 3 只、非法名称、种子越界、现金不足全部拒绝且零变动。
2. 创建成功：NAV=1，玩家份额=种子，玩家现金与基金现金守恒。
3. 玩家申购：按当前 NAV 增发份额，现金与份额同步，NAV 不变。
4. 玩家赎回：边界值、超额、现金不足、非有限金额；失败整体回滚。
5. 份额恒等式：每次操作后 `PlayerShares×NAV + ExternalShares×NAV == Cash`。
6. 管理费：跨多日补收、现金封顶、基金与玩家现金守恒。
7. 业绩报酬：仅外部份额收费、无新高不收费、季度结晶、现金不足只收可支付部分。
8. 高水位：下跌后申购不被收取旧亏损恢复报酬；赎回按比例减少高水位金额。
9. 四策略：去重、最多 12 只、权重归一、无候选空篮子、Growth 样本不足剔除。
10. 派息日：红利策略使用现金股息回报，不把除权误判为普通下跌。
11. 日收益：±5% 夹子、95% 敞口、无候选时不结算虚构盈亏。
12. 市民收口：申购缩量只按实际到账增份额；赎回不超外部价值与现金。
13. 费用守恒：`Δ玩家 + ΣΔ基金 + Δ市民 + Δ费用沉淀 = 0`，含正负结算和调仓成本。
14. 池禁用：外部流、策略盈亏、调仓成本全部冻结，NAV 不变，玩家内部申赎仍可用。
15. 结算缺口：市民现金不足时不补钱，`SettlementShortfall` 与实际现金一致。
16. 外部自动流：评级方向、单日 10% 上限、Open 与创建满 3 日门槛。
17. 日结幂等：同一天重复调用不重复收费、不重复盈亏、不重复调仓。
18. 清盘：连续 3 日低于 0.2 触发；池禁用时拒绝且保留权益；成功按份额兑付。
19. 旧档：缺 `FundStateData` 为空态；损坏非零块不覆盖原档。
20. 存档往返：现金、份额、高水位、费用、篮子、历史和 `LastSettledDay` 保留。
21. 快照：字段齐全、数组上限 3、布尔为 0/1、核心仍 401、扩展为 220。
22. 触发器：五种打包格式、缺失段、非法数字、`0/1` 开关与未知 id 均不抛异常。

历史断言、白名单和测试期望不得为变绿而修改。新增断言数单独接线并输出。

## 11. 分阶段实施

| 阶段 | 内容 | 依赖 |
|---|---|---|
| P0 | Trae 复核本文与 T005，冻结净值、费用、年化日数、清盘和 26 个扩展键 | 用户拍板 |
| P1 | `FundRules.cs` 纯规则：模型、篮子、NAV、费用、解析 | P0；Domain 零游戏依赖 |
| P2 | `Models.cs` / `ExchangeStore.cs`：状态、玩家操作、日结、市民收口、存档 | P1 |
| P3 | `ExchangeSnapshotWriter.cs` 与白名单：26 键，401+220 | P2 |
| P4 | `FinanceExchangeUISystem.cs`：5 个打包触发器 | P2 |
| P5 | `FundPanel.tsx`、types、bindings、页签、样式与几何审计 | P3 契约冻结 |
| P6 | `FundProbe.cs`、`DomainSmokeTests.cs`、`FEATURE-MAP.md` | P1 可先写，P2 后接线 |
| P7 | 全量构建、域测试、快照、前端类型与 UI 审计，台账回填 | 全部完成 |

T004 与 T005 对 `FundRules.cs` 的阶段所有者表述不同。开工前必须在台账新增明确所有权条目；同一文件同一时间只能一个 Agent 修改。文档、复核、实现和发布是不同授权边界，本文完成不代表获准装机、发布或启动游戏。

## 12. 对 T005 规格的复核意见

1. **市民交易费不能从守恒等式中消失**：正负 `SettleCitizenTradeNotional` 都涉及费用沉淀，探针必须把费用变化计入。
2. **业绩报酬不能只存全局 NAV 高水位**：需用外部份额高水位金额处理申赎，否则下跌后新申购资金会被追收旧业绩。
3. **年化日数不能混用**：建议复用 360；若采用 12，需用户明确批准并全链路统一。
4. **清盘失败不能删除基金**：市民池关闭时保留基金和份额，拒绝清盘，避免消灭外部权益。
5. **扩展键不是 4 个而是 26 个**：194 应增至 220，行键必须逐一登记。
6. **`EventShock` 不是现成行情字段**：应由既有事件状态适配，或明确降级为绝对波动代理。

## 13. 需用户拍板

1. **玩法定位**：是否确认 v1 只持现金、仅模拟收益，不持有真实股票？
2. **收费口径**：是否接受管理费默认 1.5%/年、业绩报酬 15%、按 360 日年化、业绩报酬只向外部份额收取？
3. **产品参数**：是否接受最多 3 只、交易所等级 3 解锁、种子 100 万–10 亿、清盘线 0.2 连续 3 日，以及市民池关闭时拒绝清盘？

## 14. 2026-11-28 实现回填与验证

以下为当前代码与测试的事实记录，不回写前文的设计估算；第 4、7、12、13 节中关于 360 日年化和 220 个扩展键的数字保留为原始提案历史。

### 14.1 已落地口径

- 基金仍是只持现金的模拟基金：`AUM = Cash`，`NAV = Cash / TotalShares`，`TotalShares = PlayerShares + ExternalShares`。
- 玩家申赎与费用走既有钱包待结算通道；外部申赎、策略盈亏和清盘外部兑付走既有市民现金池，不增加第二套股份账本。
- 管理费默认 1%，允许范围 0.5%–2%；业绩费率 15%，业绩高水位使用 `ExternalHighWaterValue` 金额。当前 `FundRules.kDaysPerYear = 12`，即按 12 个游戏日年化，不是原始提案中的 360 日。
- 创建门槛为交易所等级 3、最多 3 只活动基金、种子 100 万–10 亿；玩家申赎单笔下限 1 万。
- 快照实际为 **401 core + 232 ext**，不是原始设计估算的 401+220；白名单未为测试通过而修改。
- T016 已接入持久化基金校验、损坏存档暂停落盘、同目录临时文件与原子替换备份；Q014 的 Domain 探针覆盖导入校验，但不直接执行 Game 层文件写入。

### 14.2 引擎级集成探针

`tests/FundIntegrationProbe.cs` 通过真实 `ExchangeStore` 路径覆盖七组场景：解锁与玩家申赎、外部自动申赎、市民现金不足、费用与外部高水位、清盘失败回滚、存档往返与换城 Reset、损坏持久化状态校验。

守恒测量把钱包待结算增量纳入玩家现金，并把 `CitizenFeePaid` 作为独立费用沉淀：

```text
Δ玩家 + ΣΔ基金 + Δ市民 + Δ费用沉淀 = 0
```

测试夹具冻结普通市民股票买卖，避免把合法的现金转股票误判为基金资金流失；同一天重复结算、旧档缺基金状态、导出深拷贝和 Reset 均有独立断言。

### 14.3 验证结果

- `FundIntegrationProbe`：**110 passed / 0 failed**。
- 领域测试：**8312 passed**，其中历史断言 **8202** 保持不变，新增 **110**。
- `build-all.cmd`：C# 各项目 **0 Error**；前端 webpack 有 2 条既存包体积提示，不影响构建成功。
- `tools/verify-snapshot.cmd`：**PASS，401 core keys + 232 ext**。
- T016 在首次可执行集成基线前已经落地，因此没有捕获稳定的“修复前业务红灯”；不得把探针早期夹具错误表述为原业务缺陷基线。
- 未装机、未启动游戏、未发布。市民侧部分兑付的故障分支无法由当前公开 Domain API 构造，仍需 T016 的故障路径静态检查及后续获授权的游戏验收。
