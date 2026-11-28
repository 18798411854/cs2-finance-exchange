# 基金经理（轻量版）任务拆解

- 依据：`docs/fund-manager/spec.md`（待批准）
- 台账：T004（分工）/ T005（Trae 先行落规格）
- 原则：一次只做一个主题；同文件同一时间只允许一个 Agent；不为变绿改断言或白名单

## 任务列表

### P1 领域规则（Trae）

- [x] 新建 `src/Domain/FundRules.cs`
  - `FundStrategy`、`FundHoldingWeight`、`FundState`、`FundCandidate`
  - 常量：3 只上限、等级 3、种子 100 万–10 亿、管理费 0.5%–2%、业绩报酬 15%、季度 3 日、调仓 5 日、单日收益 ±5%、调仓费 0.1%、外部流 2%、清盘线 0.2、连续 3 日、一年 12 日
  - 纯函数：`BuildBasket`、`BasketReturn`、`DailyPnl`、`MgmtFeeFor`、`PerfFeeFor`、`NavOf`、`SharesFor`、`ClampSeed`、`ClampMgmtFee`、`ShouldLiquidate`、`ParseStrategy`、`ValidateName`
- 验收：Domain 无游戏程序集引用；规则可在无游戏数据时返回安全默认。

### P2 状态与日结（Trae）

- [x] `src/Domain/Models.cs`
  - `ExchangeStateData.Funds` 新字段 + 构造函数初始化
  - `FundRowView` 快照行
- [x] `src/Domain/ExchangeStore.cs`
  - `s_Funds`、`EnsureFundsLocked`、`CopyFunds`
  - 操作入口：`CreateFund`、`SubscribeFundPlayer`、`RedeemFundPlayer`、`SetFundOpen`、`CloseFund`
  - `SettleFunds(dayIndex)`，由 `SettleExchangeDaily` 在 `SettleDividends` 之后调用
  - 外部资金全部走 `s_Market.SettleCitizenTradeNotional`
  - `ExportState` / `ImportState` 接入 `state.Funds`
  - `BuildSnapshot` 填 `Funds` / `FundLimit` / `FundUnlockLevel` / `FundPoolAvailable`
- 验收：玩家+基金守恒；市民池启用时基金+市民守恒；未启用时外部流冻结；旧档空列表。

### P3 快照扩展（Trae）

- [x] `src/UI/ExchangeSnapshotWriter.cs`
  - ext 块新增 `funds`、`fundLimit`、`fundUnlockLevel`、`fundPoolAvailable`
  - 行内布尔写 `1/0`
- [x] `tools/snapshot-ext-keys.txt`
  - 登记上述 4 个键
- 验收：契约 401 核心不变；扩展键 194 → 223（4 个容器/元信息键 + 25 个 `fund*` 行键）；`verify-snapshot` PASS。

### P4 UI 后端触发器（Trae）

- [x] `src/UI/FinanceExchangeUISystem.cs`
  - 注册 `createFund`、`subscribeFund`、`redeemFund`、`setFundOpen`、`closeFund`
  - 全部单字符串打包解析；非法输入返回文案，不抛异常
- 验收：触发器与 `bindings.ts` 逐字一致；布尔不裸传。

### P5 前端（Trae 先行实现，TeleAgent 复核；契约见 spec §8–§9）

- [x] `ui/src/exchange/types.ts`：`FundRow` 与快照可选字段
- [x] `ui/src/exchange/bindings.ts`：5 个触发器封装
- [x] `ui/src/exchange/FundPanel.tsx`：创建、基金卡片、申购/赎回、开关、清盘
- [x] `ui/src/exchange/ExchangeApp.tsx`：新增「资管」页签
- [x] `ui/src/exchange/styles.css`：使用内联纯 flex，未新增全局样式
- 验收：不自算净值/费用；未解锁提示；空状态引导；不读未登记键。

### P6 测试（Trae 先行实现，Qoder 复核）

- [x] `tests/FundProbe.cs`：纯规则 + 市民三桶通道 79 条断言
- [x] `tests/DomainSmokeTests.cs`：接线并输出新增断言数
- [x] `docs/FEATURE-MAP.md`：登记基金经理为基金规则的唯一实现
- 验收：`Domain smoke tests passed: 8105 + 新增`；不改历史断言。

### P7 全量验证（Trae）

- [x] `.\build-all.cmd`：0 Error，契约 PASS（401 core + 223 ext），types.ts 未声明键 0
- [x] `.\tests\run-domain-tests.cmd`：8184 条全绿（8105 + 79）
- [x] `.\tools\verify-snapshot.cmd`：PASS
- [x] 前端 UI 构建 / 类型检查：webpack 0 error
- [x] 台账回填（T006 已完成），写清验证结果
- 不做：装机、发布、启动游戏。

### P8 A003 复核回填（Trae）

- [x] R1 恒等式：`TotalShares × Nav = Cash` 探针（FundProbe §14）。
- [x] R2 守恒失明：市民三桶通道探针，覆盖买入 / 卖出 / 含费 / 未启用四分支；基金侧改用三桶现金前后差校准实际入账（`FundSettleCitizenNotional`），避免桶内 ClampCash 造成印钱。
- [x] R8 第 6 个页签几何：`panel-measure` 在 800x600 / 1280x800 / 1920x1080 三档、32 场景、842 断言、0 违规；mock 覆盖 3 只基金 + 1 条清盘留痕 + 16 字名称。
- [x] R3/R4/R5/R6/R9/R10 复核：ext 223 三处同步、5 个单字符串触发器、每基金最多 4 行、行内布尔 1/0、PropertyName 写入、复用市民三桶权重。

## 依赖与并行

- P1 → P2 → P3 → P4 顺序执行（同一 Agent 独占）。
- P5 可在 P3 契约冻结后并行，只碰 `ui/`。
- P6 可在 P1 完成后并行写探针，但接线需等 P2 完成。
- Q012 / A003 文档到位后只做复核；如发现冲突，以本 spec 的硬约束为准并在台账立新条目。

## 完成定义

- 全部 P1–P7 勾选；
- 台账有对应【已完成】条目；
- 无未登记扩展键、无新增编译警告、无领域规则破坏；
- 未执行任何发布/装机/启动游戏操作。
