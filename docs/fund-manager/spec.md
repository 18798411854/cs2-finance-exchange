# 基金经理（轻量版）规格说明

- 状态：已批准并实施（2026-11-27）
- 版本：v1（2026-11-27）
- 上游：T004 分工、T005 执行条目
- 并行输入：Q012 `docs/FUND-MANAGER-DESIGN.md`、A003 `docs/FUND-MANAGER-INTEGRATION-AUDIT.md`（截至本文件落盘仍为【进行中】，到位后只做复核/补缺，不推翻本规格的硬约束）
- 范围：主模组 FinanceExchange（`src/Domain`、`src/UI`、`ui/`、`tools/`、`tests/`）；不动两个子项目

## 0. 一句话

玩家可开设最多 3 只“只持现金”的模拟基金；基金按四种策略篮子获得/承担每日盈亏，市民资金池是唯一外部对手方；玩家可申购、赎回、开关外部申购、清盘。全程资金守恒，不新增第二套股份账本。

## 1. 硬约束（违反即回退）

1. `src/Domain/**` 禁止 `using Game.*` / `Colossal.*` / `Unity.*`；基金规则必须能脱离游戏跑断言。
2. 快照核心 401 键不动；只新增 `ext.*` 键，并登记到 `tools/snapshot-ext-keys.txt`。
3. 前端触发器布尔实参一律打包进字符串（`0/1`），C# 侧用容错解析；绝不向 Cohtml 传裸布尔。
4. 不改 `ExchangeStore.kSchemaVersion`、`ExchangePersistence.kCurrentSchemaVersion`、`src/Mod.cs` 注册顺序、版本号。
5. 不发布、不装机、不启动游戏；不修改历史发布包。
6. 同一文件同一时间只允许一个 Agent 修改；所有权以台账 T005 及后续条目为准。

## 2. 核心设计：基金只持现金

- 基金不进入 `ShareSupplyRules`、不持有真实股票、不产生第二套总股本或可买池。
- 基金资产恒等式：`AUM = Fund.Cash`，`NAV = Fund.Cash / Fund.TotalShares`。
- 策略只决定“当日模拟收益率”，不改变任何标的的持仓、股本、限售股或市民持仓。
- 外部盈亏与申购赎回全部通过 `MarketEngine.SettleCitizenTradeNotional` 与市民/机构三桶现金对冲，保证 `Δ基金现金 + Δ市民现金 = 0`（手续费按既有流水口径单独记录，不由本玩法新增）。

## 3. 数据模型

### 3.1 `FundState`（新增 `src/Domain/FundRules.cs`，`[Serializable]`）

| 字段 | 类型 | 含义 |
|---|---|---|
| `Id` | string | `fund-<序号>-<创建日>`，存档内唯一 |
| `Name` | string | 1–16 字符，禁止 `\|`、换行 |
| `Strategy` | FundStrategy | Broad / Dividend / Growth / Event |
| `CreatedDay` | int | 创建游戏日 |
| `SeedCapital` | double | 创建时玩家种子资金 |
| `Cash` | double | 基金现金（唯一资产） |
| `TotalShares` | double | 总份额 = PlayerShares + ExternalShares |
| `PlayerShares` | double | 玩家持有份额 |
| `ExternalShares` | double | 外部投资者持有份额 |
| `Nav` | double | 最新单位净值（初始 1.0） |
| `HighWaterNav` | double | 业绩报酬高水位（初始 1.0） |
| `MgmtFeeAnnual` | double | 年化管理费率（0.005–0.02） |
| `Open` | bool | 是否接受外部申购 |
| `LastFeeDay` | int | 上次管理费日（-1 = 未收） |
| `LastRebalanceDay` | int | 上次调仓日（-1 = 未调） |
| `LowNavDays` | int | NAV 连续低于清盘线的天数 |
| `DayPnl` | double | 最近一日盈亏 |
| `TotalPnl` | double | 累计策略盈亏（不含费用） |
| `MgmtFeePaid` | double | 累计管理费 |
| `PerfFeePaid` | double | 累计业绩报酬 |
| `ExternalHighWaterValue` | double | 外部份额高水位**金额**；申购加、赎回减，业绩报酬只对超过它的部分收 |
| `CitizenFeePaid` | double | 累计市民交易费（费用沉淀，守恒等式单独计，不重复扣钱） |
| `SettlementShortfall` | double | 市民侧无法全额对冲的累计缺口（只读展示，不补钱） |
| `Notice` | string | 最近一次状态文案 |
| `Basket` | `List<FundHoldingWeight>` | 当前策略权重（仅权重，无股数） |
| `ReturnHistory` | `List<double>` | 最近 5 个交易日收益率（旧 → 新） |

### 3.2 `FundHoldingWeight`（`[Serializable]`）

`AssetId`、`Symbol`、`Weight`（0–1，合计 ≤ 1）。

### 3.3 存档挂载

- `src/Domain/Models.cs` 的 `ExchangeStateData` 新增 `public List<FundState> Funds;`，构造函数初始化为空列表。
- 旧档缺失 = `null` ⇒ 读档回落空列表；**不升 schema**（与 Merger / DirectorSeats 同口径）。
- `ExchangeStore.ExportState()` 写 `state.Funds = ExportFundsLocked();`
- `ExchangeStore.ImportState()` 读 `s_Funds = CopyFunds(state.Funds);`，做空值、数量、NaN、负值清洗。

### 3.4 快照行 `FundRowView`（`src/Domain/Models.cs`）

`Id`、`Name`、`Strategy`（int）、`StrategyName`、`Open`（bool 仅存于 C# 快照对象，写 JSON 时写 1/0 或不写布尔）、`Nav`、`TotalShares`、`PlayerShares`、`ExternalShares`、`Aum`、`Cash`、`DayPnl`、`TotalPnl`、`MgmtFeePaid`、`PerfFeePaid`、`MgmtFeeAnnual`、`HighWaterNav`、`CreatedDay`、`LastRebalanceDay`、`LowNavDays`、`SettlementShortfall`、`Notice`。

## 4. 数值规则（`FundRules` 常量，唯一来源）

| 常量 | 值 | 说明 |
|---|---:|---|
| `kMaxFunds` | 3 | 最多同时 3 只 |
| `kUnlockLevel` | 3 | 交易所等级 ≥3 解锁 |
| `kMinSeed` / `kMaxSeed` | 1,000,000 / 1,000,000,000 | 单只种子资金区间 |
| `kMinPlayerFlow` | 10,000 | 单次玩家申购/赎回下限 |
| `kNavStart` | 1.0 | 初始净值 |
| `kMgmtFeeMin` / `kMaxFee` / `kDefaultFee` | 0.005 / 0.02 / 0.01 | 年化管理费 |
| `kPerfFeeRate` | 0.15 | 业绩报酬比例 |
| `kQuarterDays` | 3 | 每 3 个游戏日 = 一个季度 |
| `kRebalanceDays` | 5 | 每 5 个游戏日再平衡 |
| `kMaxBasket` | 12 | 单只基金最多 12 个权重 |
| `kMaxDailyReturn` | 0.05 | 单日模拟收益率上下限 ±5% |
| `kExposureRatio` | 0.95 | 参与策略收益的现金比例 |
| `kRebalanceCostRate` | 0.001 | 调仓成本 0.1% × AUM |
| `kExternalFlowRate` | 0.02 | 外部净流基础比例 2% × AUM |
| `kLiquidationNav` | 0.2 | 清盘净值线 |
| `kLiquidationDays` | 3 | 连续 3 日低于清盘线则清盘 |
| `kDaysPerYear` | 12 | CS2 一年 12 个游戏日，管理费按此折算。Q012 建议复用 `CityBankRules.kDaysPerYear=360`（利息口径）；本玩法是**年费**，按 12 才能在一个游戏年内真实收满 0.5%–2%，故保留 12 并只在本文件定义，不混用 360 |

### 4.1 策略篮子（纯函数）

`FundRules.BuildBasket(strategy, List<FundCandidate>)`：

- `Broad`：按总市值排序取前 12，权重 = 市值占比。
- `Dividend`：按股息率排序取前 12，权重 = 股息率占比。
- `Growth`：按 20 日动量排序取前 12，权重 = 正动量占比。
- `Event`：优先取有事件冲击的标的（`EventShock` 绝对值大者），不足 12 只时用动量补齐；权重按 `|EventShock| + 动量` 归一。

`FundCandidate`（纯结构，由 ExchangeStore 从现有行情/分红数据填充）：`AssetId`、`Symbol`、`Price`、`PrevClose`、`MarketCap`、`DividendYield`、`Momentum20`、`EventShock`。

### 4.2 篮子日收益

`FundRules.BasketReturn(basket, candidates)`：

```
r = Σ weight_i × (price_i / prevClose_i − 1)
r = clamp(r, −kMaxDailyReturn, +kMaxDailyReturn)
```

`Pnl = Fund.Cash × kExposureRatio × r`。

## 5. 资金流与守恒（唯一口径）

### 5.1 玩家 ↔ 基金

- 创建：`玩家现金 −Seed`，`基金现金 +Seed`，`份额 = Seed / 1.0`。
- 玩家申购：`玩家现金 −Amount`，`基金现金 +Amount`，`新份额 = Amount / 当前 NAV`。
- 玩家赎回：`基金现金 −Amount`（不足则拒绝），`玩家现金 +Amount`，`销毁份额 = Amount / 当前 NAV`。
- 费用支付：`基金现金 −Fee`，`玩家现金 +Fee`。
- 以上均沿用 `BankDeposit` / `BankWithdraw` 的玩家钱包搬运路径（`s_Trading.Account.Cash` 与既有待入账口径），不新开钱包字段。

### 5.2 市民 ↔ 基金（外部资金）

设基金侧现金流 `X`：

- 外部申购 `X > 0`：`settled = s_Market.SettleCitizenTradeNotional(X)`，`基金现金 += settled`，`新外部份额 = settled / NAV`。
- 外部赎回 `X < 0`：先按 `min(|X|, 基金现金, 外部份额×NAV)` 夹取，再 `settled = s_Market.SettleCitizenTradeNotional(X)`，`基金现金 −= settled`，销毁对应外部份额。
- 策略盈亏 `Pnl`：
  - `Pnl > 0`：`settled = SettleCitizenTradeNotional(Pnl)`，`基金现金 += settled`；
  - `Pnl < 0`：`settled = SettleCitizenTradeNotional(Pnl)`，`基金现金 −= settled`；
  - 若 `settled < |Pnl|`，差额累加进 `SettlementShortfall`，**不补钱、不臆造现金**。
- 调仓成本 `Cost = AUM × 0.1%`：`基金现金 −Cost`，`SettleCitizenTradeNotional(−Cost)` 付给市民。
- **市民交易费**：`SettleCitizenTradeNotional` 内部按现有市民费率收取，买卖双向都会发生；费用不是基金的钱，也不是新钱，而是既有费用沉淀。基金侧用 `CitizenFeePaid` 逐笔累计（`CitizenCashRules.FeeOn(·, s_Options.CitizenFeePercent)`），只用于守恒审计，不重复扣款。

### 5.3 市民资金池未启用

- 以 `s_Options.CitizenCashEnabled` 为开关（与推入 `s_Market.CitizenCashEnabled` 同源）。
- 未启用时：外部申购/赎回、策略盈亏对冲、调仓成本全部暂停；基金 NAV 保持不变，`Notice = "市民资金池未启用，外部结算暂停"`。
- 玩家自有资金的创建/申购/赎回/清盘仍可用（纯玩家内部搬运，守恒）。

### 5.4 守恒等式（探针必须逐项验证）

- 总式：`Δ玩家现金 + ΣΔ基金现金 + Δ市民现金 + Δ费用沉淀 = 0`；`Δ费用沉淀` 即 `CitizenFeePaid` 的增量。
- 转账类（不含市民费）：`Δ基金现金 + Δ对手方现金 = 0`。
- 盈亏类：`Δ基金现金 + Δ市民现金 + Δ市民交易费 = 0`，未对冲部分只记 `SettlementShortfall`。
- 费用类（管理费 / 业绩报酬）：`Δ基金现金 + Δ玩家现金 = 0`。
- 任何路径不得出现 `ΔSystemCash > 0`；市民交易费只能作为既有费用沉淀，不得回流基金。

## 6. 日结顺序（`ExchangeStore.SettleFunds(dayIndex)`）

由 `SettleExchangeDaily` 调用，位置排在 `SettleDividends` 之后、`SettleFinanceInterest` 之前。

1. 归一化（空列表、非法份额、NaN、负现金 → 安全值）。
2. 当日创建/清盘的基金跳过。
3. 管理费：`Fee = Cash × MgmtFeeAnnual / 12`，`min(Fee, Cash)`，转玩家；`LastFeeDay = day`。
4. 再平衡（`day − LastRebalanceDay ≥ 5` 或从未调仓）：重算篮子；扣 0.1% 调仓成本（市民池启用时）。
5. 策略盈亏：按第 4.2 节算 `Pnl`，按第 5.2 节对冲；更新 `DayPnl`、`TotalPnl`、`ReturnHistory`。
6. 重算 `NAV = Cash / TotalShares`。
7. 外部净流（仅 `Open` 且 `day − CreatedDay ≥ 3`）：
   - `rating = clamp(1 + 最近 3 日平均收益 × 20, 0.5, 1.5)`；
   - `target = AUM × 2% × (rating − 1)`；
   - `target > 0` → 外部申购；`target < 0` → 外部赎回；
   - 单日外部流上限 = `AUM × 10%`。
8. 业绩报酬（`day % 3 == 0`，只对外部份额）：
   - `ExternalValue = NAV × ExternalShares`；
   - `Fee = max(0, ExternalValue − ExternalHighWaterValue) × 15%`；
   - `min(Fee, Cash)` 转玩家；`ExternalHighWaterValue = ExternalValue`；
   - 现金不足时只付可用部分，高水位仍推进到当前值（不挂应付款、不重复追收），并写 `Notice`。
9. 再次重算 `NAV`。
10. 清盘检查：`NAV < 0.2` ⇒ `LowNavDays += 1`，否则清零；连续 3 日 ⇒ 按第 7.5 节清盘。
11. `s_Revision += 1`。

## 7. 操作规则与触发器

### 7.1 创建

`createFund`：等级 ≥3、当前基金数 <3、名称合法、种子在区间、管理费夹取 0.5%–2%、玩家现金足够。成功返回文案并落一只 `FundState`。

### 7.2 玩家申购 / 赎回

`subscribeFund`：金额 ≥10,000；按当前 NAV 折份额。
`redeemFund`：金额 ≥10,000 且 ≤ 玩家份额 × NAV、≤ 基金现金。

### 7.3 开关外部申购

`setFundOpen`：参数 `fundId|0` 或 `fundId|1`；只改 `Open`，不动钱。

### 7.4 清盘

`closeFund`：

- 计算 `AUM = Cash`、`NAV`、`payoutRatio = min(1, Cash / (TotalShares × NAV))`（正常为 1）。
- 玩家应得 `PlayerShares × NAV × payoutRatio`，从基金现金转入玩家。
- 外部应得 `ExternalShares × NAV × payoutRatio`，市民池启用时 `SettleCitizenTradeNotional(−externalPay)` 支付；未启用则记 `SettlementShortfall`。
- 基金现金清零、状态置清盘、从 `s_Funds` 移除；保留当日 `Notice` 到快照。
- `NAV < 0.2` 连续 3 日自动走同一路径。

### 7.5 触发器清单（全部单字符串参数）

| 触发器 | 参数格式 | C# 入口 |
|---|---|---|
| `createFund` | `name\|strategy\|seed\|mgmtPercent` | `OnCreateFund` |
| `subscribeFund` | `fundId\|amount` | `OnSubscribeFund` |
| `redeemFund` | `fundId\|amount` | `OnRedeemFund` |
| `setFundOpen` | `fundId\|0/1` | `OnSetFundOpen` |
| `closeFund` | `fundId` | `OnCloseFund` |

- `strategy`：0=Broad、1=Dividend、2=Growth、3=Event。
- 解析用 `CultureInfo.InvariantCulture`；缺失/非法 → 返回错误文案，不抛异常。
- 布尔不裸传，`setFundOpen` 的第二段是字符串 `"0"`/`"1"`。

## 8. 快照契约（ext，只增）

| 键 | 类型 | 说明 |
|---|---|---|
| `ext.funds` | array | 每只基金一行 `FundRowView` |
| `ext.fundLimit` | int | 固定 3 |
| `ext.fundUnlockLevel` | int | 固定 3 |
| `ext.fundPoolAvailable` | int(0/1) | 市民资金池是否启用 |

以上 4 个容器/元信息键 + 25 个 `fund*` 行键（共 29 个）必须登记 `tools/snapshot-ext-keys.txt`。核心 401 键不动；扩展键 194 → 223。
`Open` 在 JSON 中写 `1/0`（或用两段字符串），不写裸布尔。

## 9. 前端

- `ui/src/exchange/types.ts`：新增 `FundRow`、`FundSnapshot` 字段；`ExchangeSnapshot` 增加 `funds?: FundRow[]`、`fundLimit?`、`fundUnlockLevel?`、`fundPoolAvailable?`（全部可选，兼容旧快照）。
- `ui/src/exchange/bindings.ts`：新增 5 个触发器封装，统一 `trigger("FinanceExchange", name, packed)`；禁止 `bindTriggerWithArgs`。
- `ui/src/exchange/ExchangeApp.tsx`：新增「资管」页签，渲染 `FundPanel`。
- `ui/src/exchange/FundPanel.tsx`：创建表单（名称/策略/种子/管理费）、基金卡片（NAV、AUM、份额、当日/累计盈亏、费用、状态）、申购/赎回输入、开关外部申购、清盘按钮；未解锁显示等级提示；`funds` 为空显示引导。
- `ui/src/exchange/styles.css`：复用现有卡片/表单类名，仅补必要样式。
- 前端不得自算 NAV、费用、盈亏；全部显示快照值。

## 10. 存档与旧档

- `ExchangeStateData.Funds` 为新增可空块，不升 schema；旧档读入空列表。
- 读档清洗：最多 3 只；`TotalShares <= 0` 或 `Cash < 0` 的基金丢弃或归零；`Nav <= 0` 回 1；`HighWaterNav <= 0` 回 1；`Basket` 权重归一。
- 已清盘基金不复活。

## 11. 测试清单（Qoder 在 `tests/FundProbe.cs` + `DomainSmokeTests` 接线）

至少覆盖：

1. 创建：等级不足 / 超过 3 只 / 名称含 `|` / 种子越界 / 现金不足全部拒绝。
2. 创建成功：`NAV=1`、`TotalShares=Seed`、`PlayerShares=Seed`。
3. 玩家申购/赎回：份额与现金按 NAV 换算，玩家+基金守恒。
4. 管理费：日费率 = 年化/12，现金不足时封顶，基金+玩家守恒。
5. 业绩报酬：仅在 NAV > 高水位且季度日收取，收取后高水位更新。
6. 策略篮子：四种策略权重合计 ≤1、最多 12 只、无候选时返回空篮子。
7. 盈亏对冲：市民池启用时 `Δ基金 + Δ市民 = 0`；禁用时基金 NAV 不变且提示。
8. 外部净流：正/负评级方向正确，单日上限 10% AUM。
9. 清盘：`NAV<0.2` 连续 3 日触发；清盘后玩家/外部按份额比例分钱。
10. 存档往返：基金数量、NAV、份额、高水位、费用、篮子、返回历史保留。
11. 快照：`ext.funds` 行字段齐全，核心键数不变。
12. 市民费守恒：正负结算 / 调仓 / 申赎后，`Δ玩家 + ΣΔ基金 + Δ市民 + Δ费用沉淀 = 0`。
13. 外部高水位：下跌后新申购不被收旧业绩；赎回按实际兑付下移且不为负。
14. 市民三桶通道：买入 / 卖出 / 含费 / 未启用四分支守恒（FundProbe §13）；基金侧按三桶现金前后差校准实际入账，桶内 ClampCash 截断不得变成基金收入。
15. 页签几何：资产组第 6 个页签在 800x600 / 1280x800 / 1920x1080 三档 `panel-measure` 0 违规。
12. 触发器打包解析：`name|strategy|seed|mgmt`、`fundId|0/1` 及非法输入不抛异常。

## 12. 验证闭环

```powershell
cd F:\deepseekharness\workspace\_shared\projects\skyline-mod
cmd /c build-all.cmd
cmd /c tests\run-domain-tests.cmd
cmd /c tools\verify-snapshot.cmd
```

- `build-all.cmd`：0 Error，`snapshot contract: PASS (401 core keys + 223 ext)`。
- `run-domain-tests.cmd`：`Domain smoke tests passed: 8105` + 新增探针数。
- `verify-snapshot.cmd`：PASS，无未登记扩展键。
- 前端：跑现有 UI 构建/类型检查；不新增工具链。
- 不装机、不发布、不启动游戏。

## 13. 分阶段

| 阶段 | 内容 | 负责 |
|---|---|---|
| P1 | `FundRules.cs` 纯规则与数据模型 | Trae |
| P2 | `Models.cs` / `ExchangeStore.cs` 状态、操作、日结、存档 | Trae |
| P3 | `ExchangeSnapshotWriter.cs` + `snapshot-ext-keys.txt` | Trae |
| P4 | `FinanceExchangeUISystem.cs` 5 个触发器 | Trae |
| P5 | 前端 `FundPanel` 与页签 | TeleAgent（契约固定，可并行） |
| P6 | `FundProbe.cs` + `DomainSmokeTests` 接线 + FEATURE-MAP | Qoder |
| P7 | 全量验证与最终整合 | Trae 验证，dsh 只在用户下令时发布 |

## 14. 风险与缓解

| 风险 | 缓解 |
|---|---|
| 基金盈亏凭空造钱 | 盈亏一律走市民池对冲，差额只记 `SettlementShortfall` |
| 市民池未启用仍发钱 | `kPoolDisabled` 分支冻结外部流与盈亏 |
| 费用把基金抽干 | 所有费用 `min(Fee, Cash)` 封顶 |
| 快照键漂移 | 只加 4 个 `ext.*` 并登记白名单；核心 401 不动 |
| 旧档缺字段崩溃 | `Funds == null` 回落空列表；读档清洗 |
| 多 Agent 撞文件 | P1–P4 由 Trae 独占；P5 只碰 `ui/`；P6 只碰 `tests/` 与 FEATURE-MAP |
| Cohtml 吞布尔 | 全部单字符串打包，不传裸布尔 |

## 15. 批准口径

批准本文件 = 批准按 P1–P7 实施，但**不包含**发布、装机、启动游戏。若需调整费率区间、基金数量上限或清盘线，请在批准前提出；否则按上表默认值执行。
