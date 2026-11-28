# 基金经理（轻量版）接入审计 · FUND-MANAGER-INTEGRATION-AUDIT

> 版本 v1 · 2026-11-27 · 作者 TeleAgent（台账 A003）
> 性质：**第一阶段纯文档**，本轮零源码改动。本文只核对「现状代码怎么接」并给出接入点、
> 风险与实施顺序；**玩法口径（份额模型 / 策略 / 费率）不在本文**，那归
> `FUND-MANAGER-DESIGN.md`（Qoder，台账 Q012）。
> 阅读对象：Qoder（设计）、Trae（后端接入 + 复核）、TeleAgent（前端实现）。
> 上游分工依据：台账 T004（2026-11-27 18:28）。
>
> 配套阅读：`docs/CITIZEN-CASH-POOL.md`（三桶资金池规则表）、
> `docs/SNAPSHOT-CONTRACT.md`（快照契约 B 方案）、`docs/UI-TRIGGER-PITFALL.md`（触发器铁律）。

## 0. 结论速览（三句话）

1. **市民资金只有三桶现金这一个池子**（`MarketEngine` 的
   `m_RetailCash / m_AffluentCash / m_InstitutionCash`），任何基金申购/赎回的钱
   **必须**走既有两条通道（§1.2 的交易收口或 pending 入账队列）并**进 tick 流水**，
   否则守恒断言失明（§7 R2，有 `FillCitizenAuctionOrder` 事故先例）。
2. **基金是纯新增玩法**：快照键全走 `ext` 扩展区（白名单三处同步，§5），
   存档走新增 `[Serializable]` 块且 `kSchemaVersion` 不升（§6），页签落位与触发器按 §3/§4 铁律。
3. 三个 Agent 的文件所有权已在 T004 定案；本文 §8 细化实施顺序与依赖链——
   **键名（writer ↔ txt ↔ types.ts）是前后端的对齐锚，必须最先定稿**。

## 1. 市民三桶资金 API（ExchangeStore / MarketEngine）

### 1.1 状态与门面（权威数据都在 MarketEngine，ExchangeStore 是加锁门面）

`src/Domain/MarketEngine.cs`（三桶现金是私有字段，不直接暴露）：

| 成员 | 行号 | 说明 |
|---|---|---|
| `m_RetailCash / m_AffluentCash / m_InstitutionCash` | — | 三桶现金本体（private） |
| `CitizenCashEnabled`（属性） | 511 | 资金池是否启用（`m_CashEngaged`）；由运行时设置打开，**不是界面按钮** |
| `CitizenFeePercent`（字段） | 524 | 市民交易费率（%，0..2），每 tick 由 ExchangeStore 从设置推入 |
| `CitizenCashTotal`（只读） | 527 | 三桶合计 |
| `LastCitizenCashDrift / LastCitizenCashCheckOk` | 533 / 539 | 上一拍守恒漂移 / 是否通过 |
| `SeedCitizenCash(retail, affluent, institution)` | 555 | **注资**（正向累加 + 置 engaged）；用途注释明确：单测夹具 / 政策事件入口 |
| `SeedCitizenCashByWeight(total)` | 565 | 按当前三桶权重摊一笔总注资 |
| `BuildCitizenCashView()` | 626 | 只读视图（快照 + 断言共用）：三桶现金 / 持仓 / 冻结 / 日流水 / tick 流水 / drift |
| `SettleCitizenTradeNotional(signedNotional)` | 1026 | **唯一交易收口**（见 §1.2 a） |

`src/Domain/ExchangeStore.cs` 门面（全部 `lock (s_Lock)`）：
`BuildCitizenCashView()`（12444）、`SeedCitizenCash / SeedCitizenCashByWeight`（12458 / 12468）、
`CitizenCashTotal`（12478）。快照填充在 12887-12900（`cashView = s_Market.BuildCitizenCashView()`
→ `snapshot.CitizenCashRetail / Affluent / Institution / Total / Assets* / CashEngaged`）。

内部私有（基金接入**不要**绕过它们自己扣桶）：`SettleCitizenCash(metrics, newDay)`（680，
日结算：收入−支出、首次注资、每日补足）、`ApplyCitizenCashGate` 系列（875 / 896 / 1415，
分配持仓路径的现金闸门）、`ApplyBucketCash`（1103，唯一动桶函数）、
`VerifyCitizenCashConservation()`（1148）。

### 1.2 市民现金的既有三条通道（基金的钱只能从这里过）

**(a) 交易收口 `SettleCitizenTradeNotional(signedNotional)`**（MarketEngine.cs:1026）

- `> 0` = 买入：按三桶权重各自出钱、**现金不足自动缩量**（`现金 ÷ (1+费率)`），
  返回实际入账买入额（不含手续费）；`< 0` = 卖出：成交额扣手续费后按权重打进三桶。
- 未启用（`m_CashEngaged == false`）⇒ 原样返回、不动现金（旧档逐位一致，断言⑭）。
- 现有调用方：市民市价单（ExchangeStore.cs:9251-9260）、集合竞价成交（7693-7707）、
  分批卖单成交（1732）。**基金若走「真实持股」路径，买股/卖股应复用本收口**。

**(b) pending 入账队列（下一**日结算**才进桶，走 income 流水）**（MarketEngine.cs:4832-4866）

| 方法 | 去 向 |
|---|---|
| `QueueCitizenDividend(amount)` | `m_PendingDividendIncome` |
| `QueueCitizenFinanceIncome(amount)` | 同上（两融利息等也共用） |
| `QueueCitizenOptionPremium(amount)` | `m_PendingOptionPremium` |
| `QueueCitizenOptionPayout(amount)` | `m_PendingOptionPayout` |

先例：分红结算（ExchangeStore.cs:2544-2547 `QueueCitizenDividend(citizenCash)`）。
**基金赎回付款、管理费扣减若不即时入桶，就走同款队列模式**（是否新开一个
`m_PendingFundXxx` 由设计拍板，见 §9）。

**(c) 日结算内部注资/补足**（`SettleCitizenCash`，680）：首次注资 55%、每日补缺口 8%
——基金**不碰**这条，它属于资金池自标定（`docs/CITIZEN-CASH-POOL.md` §2）。

### 1.3 守恒等式与它的盲区（本项目最高频的资金事故形态）

```
Δ现金 == 卖出 − 买入 − 手续费 + 收入 − 支出      （容差 1e-6 + 1e-9×规模）
```

`VerifyCitizenCashConservation()`（MarketEngine.cs:1148-1165）每拍核对
`m_TickSellValue − m_TickBuyValue − m_TickFee + m_TickIncome − m_TickExpense`。

⚠️ **盲区**：核对用的是**tick 流水字段**，不是桶余额。任何新的市民资金变动如果不调
`SettleCitizenTradeNotional` / 不把金额记进对应 tick 流水项，桶变了但流水没记 ⇒
`drift` 恒为 0，**断言完全失明**。事故先例：`FillCitizenAuctionOrder`
（ExchangeStore.cs:7689-7694 注释留档，「第二轮审计 P0-2①」——集合竞价只改
`CitizenHoldingValue` 不扣现金，探针实测才发现）。**基金申购/赎回必须对称地
「动桶 + 记流水」**，且必须配探针断言（§7 R2）。

### 1.4 三桶权重口径（分摊依据）

`SeedTierWeights`（MarketEngine.cs:585-620）：`CitizenTiers.BucketWeights`（按
可投资金/人口）+ 机构实体下限（`InstitutionEntityRules.ApplyInstitutionFloor`）+
`NormalizeWeights` 归一。日结算注资与交易收口共用同一份。基金的申购出资若按桶分摊，
**用同一份口径**，别另写一套权重（第二套口径 = 两边数字对不上的根源）。

### 1.5 相关先例：机构实体（「真实持股 + 真实现金」的市民侧实体）

`CitizenCashStateData.Institutions`（Models.cs:3060）：机构是已实体化的市民资金账户
（每家含现金 / 逐标的股数 / 逐家 5% 锁）。**基金经理本质上与「机构实体」同构**
（一个市民侧投资实体，有现金、买股票、受规则约束）——设计文档（Q012）的
「真实持股 vs 净值跟踪」决策可直接参考机构实体的实现复杂度
（`InstitutionEntityRules` / `InstitutionSmokeTests.cs`）。

## 2. 快照 ext 写法（ExchangeSnapshotWriter + ExchangeSnapshot）

### 2.1 C# 侧快照字段（先加内存字段，再 writer 下发）

`src/Domain/Models.cs:1618` `ExchangeSnapshot` 类内，ext 通道字段的既有模式：

```csharp
/// <summary>基金经理（轻量版）：xxx，走 ext 通道下发（ext.fund*）。</summary>
public List<FundRow> Funds;          // 数组玩法照 DirectorSeats（1692 行）
public FundTotalsRow FundTotals;     // 单对象玩法照 Dip（1698 行）
```

（可选字段；旧档/未启用 ⇒ null ⇒ writer 输出空数组或跳过，前端走空态。）

### 2.2 writer 的 ext 块（ExchangeSnapshotWriter.cs:380-453，已验证的写法）

```csharp
writer.PropertyName("ext");
writer.TypeBegin("FinanceExchange.ExchangeExt");
// …… 既有 40+ 键 ……
writer.PropertyName("funds");                 // ← 新容器键：先 PropertyName！
WriteFunds(writer, snapshot.Funds);           // ← 复杂块抽成子方法（照 WriteDip/WriteIpo）
writer.TypeEnd();
writer.TypeEnd();                              // 两个 TypeEnd：关 ext + 关整快照
```

铁律（含历史事故）：

1. **Colossal `IJsonWriter` 不是 Newtonsoft**：可用方法只有
   `PropertyName(string) / Write(value) / WriteNull() / TypeBegin(string) / TypeEnd() /
   ArrayBegin(n) / ArrayEnd()`。没有 `WritePropertyName / WriteStartObject / WriteNumber`
   ——照抄 Newtonsoft 写法会编译失败。
2. **每个 ext 块必须先 `PropertyName` 再写值**（433-434 行注释留档：五块曾全部挂在
   `"ipo"` 键下、键名缺失，前端 `ext.directorSeats` 永远 undefined）。
3. 数组用 `ArrayBegin(count)` + 每元素 `TypeBegin/TypeEnd` + `ArrayEnd()`；
   嵌套对象用 `TypeBegin("FinanceExchange.XxxRow")`。
4. 写 `null` 兜底：字符串 `writer.Write(x == null ? string.Empty : x)`（见 147 行先例）。

### 2.3 写入位置

ext 块在核心 401 键写完之后、`TypeEnd()` 之前（380-453 行区间内追加）。
**核心区一个键都不动**（401 冻结，`tools/verify-snapshot.ps1` 判定，见 §5）。

## 3. 触发器注册（FinanceExchangeUISystem ↔ bindings.ts）

### 3.1 注册形态（FinanceExchangeUISystem.cs:67-156，`kGroup = "FinanceExchange"`，12 行）

```csharp
AddBinding(new RawTriggerBinding(kGroup, "fundSubscribe", OnFundSubscribe));
```

配套 handler 照 `OnBuyOption`（485-549 行）的完整防御形态：

- `reader.GetArgumentsCount()` 判断参数个数；
- **参数 > 2 个或含布尔 ⇒ 前端打包成单字符串**（`a|b|0|c`），C# 侧
  `TryParsePackedXxx` 按段数容错解析（`OnBuyOption` 498-528 行是完整样例）；
- **必打 `count=N` 日志**（535-537 行：args + 个数一行进 ModDiagnostics）——
  这是「没送到」和「解析错了」唯一的一眼分辨手段（UI-TRIGGER-PITFALL 教训 1）；
- 缺参兜底默认值（541-545 行：contracts≤0 → 1）；
- 领域调用集中在 handler 尾部，返回状态串进日志（547-548 行）。

### 3.2 触发器铁律（docs/UI-TRIGGER-PITFALL.md，2026-11-14 实证修订）

1. 参数类型只允许 `string` / `number`；**布尔一律编码 0/1**（Cohtml 遇布尔会把
   它及其后参数静默丢弃——`buyOption` 4 参只到 2 的实证）。
2. 参数多于 2 个或含布尔 → 打包单字符串 `主键|参数1|…`，分隔符 `|`
   （资产 id / 公司 id 不含 `|`）。
3. handler 必打 `count=N` 日志；C# 侧按段数容错，不写死 `parts[3]`。
4. `ReadBoolArg`（423-457 行）/ `ReadIntArg`（460-483 行）容错读法直接复用。
5. **名字两边逐字一致**，否则 `RawTriggerBinding` 被静默丢弃（表现为「点了没反应」）；
   **绝不能配 `bindTriggerWithArgs`**（那是类型化 TriggerBinding 的 API）。
6. 每拍 16 行日志预算：新 handler 的日志一行打完（info 级），别按标的循环打。

基金触发器预估：`fundSubscribe`（策略 id + 金额）、`fundRedeem`（策略 id + 份额）、
`fundSwitch`（可选，策略切换）——全部打包形态。**「无操作纯展示」方案则零触发器**
（DipPlan 之外的 IpoPanel/EarningsPanel 都是纯展示：无 handler、无注册）。

## 4. 前端页签与绑定（types.ts / bindings.ts / ExchangeApp.tsx）

### 4.1 页签三步（ExchangeApp.tsx）

1. `type MarketTab`（143 行）联合类型追加 `"fund"`；
2. `TAB_GROUPS`（239-248 行）追加——现 4 组 14 页签：
   `trade[positions/orders/fills] · assets[account/exchange/bond/options/ipo] ·
   strategy[toolbox/director/leaderboard] · insights[events/earnings/factors]`。
   **落位建议（设计拍板）**：`assets` 组（基金=资产类，与 account 相邻自然）或
   `strategy` 组（基金经理=策略玩法）。注意 `directorSeats` 白名单 180-182 行的教训：
   「再多界面区块放不下（几何审计 1280x800 会先炸）」——`assets` 组已有 5 页签，
   再加第 6 个前必须跑 `ui/tools/panel-measure`（§8 顺序 6）。
3. 渲染块（2512+ 行区域，照 `ipo`/`toolbox` 样式）：

```tsx
{tab === "fund" && (
  <FundPanel
    rows={snapshot.ext?.funds}
    currentDay={numberOf(snapshot.ext?.currentDay, 0)}
    onSubscribe={fundSubscribe}
    onRedeem={fundRedeem}
  />
)}
```

（`snapshot.ext?.funds`——ext 整个可能不存在，一律 `?.` + `numberOf` 兜底；
`FundPanel.tsx` 新文件、从 `./FundPanel` import。）

### 4.2 types.ts（ExchangeSnapshotExt，1103 行起）

```ts
export interface ExchangeSnapshotExt {
  // …… 既有字段 ……
  funds?: FundRowView[];
  fundNav?: number;            // 单对象 / 标量键照 stockLeverageCap 模式（1204 行）
}
```

**全部可选 + 注释说明口径 + 「数字全部由 C# 算好，界面不得自算」**（照 1142-1147 行
optionChain 的注释先例——前端复刻公式 = 第二真相源）。`EMPTY_SNAPSHOT`（1792 行）
**不需要动**：它本就不含 `ext`，缺省 undefined 是正确的空态语义。

### 4.3 bindings.ts

```ts
export const fundSubscribe = (strategyId: number, amount: number) =>
  trigger("FinanceExchange", "fundSubscribe", strategyId + "|" + amount);
```

（数值型两参其实可直传，但按项目现行约定**新触发器一律打包**；
`fundRedeem` 同款。）触发器名与 C# `RawTriggerBinding` 逐字一致（§3.2）。

### 4.4 双副本坑（改 UI 前必看）

- 主模组前端在 `ui/src/exchange/**`；**`subprojects/ExchangeExtension` 与
  `subprojects/NaturalDisaster` 各有自己的 bindings.ts / types 结构**——基金不涉及，
  但别把基金键误加进那两套（UI-TRIGGER-PITFALL §九列过全部三份 bindings）。
- `src\ExchangeExtension\**` 是 `FinanceExchange.Mod.csproj`
  `<Compile Include="src\**\*.cs" />` 吞进来的**旧副本**（Mod.cs:74-90 注释留档的
  影子副本事故）——**改 C# 时确认改的是生效副本**（grep 全仓库同名类，看注册的
  是哪份）。
- `DisasterUISystem` 有双副本须同步（若本轮完全不动 NaturalDisaster 则无此风险）。

## 5. 快照白名单流程（tools/snapshot-ext-keys.txt ↔ verify-snapshot）

加一个基金 ext 键 = **三处同步 + 一次验证**：

1. `src/UI/ExchangeSnapshotWriter.cs`：往顶层 `ext` 块写（§2.2）；
2. `tools/snapshot-ext-keys.txt`：登记键名。**容器键 + 全部叶子键都要登记**
   （273-284 行 wb 补登先例：只登叶子键不登容器键 ⇒ verify 一直 FAIL）。
   格式：一行一键、行尾 `# 说明` 可选；**文件按 PS 5.1 约定保持 ASCII 注释**
   （无 BOM UTF-8 被当 GBK 读会乱码——中文注释必须整行 `#` 开头才不伤键提取）；
3. `ui/src/exchange/types.ts`：`ExchangeSnapshotExt` 声明（漏了只是 warning，
   但漏了 UI 读不到，表现是「面板空白无报错」）。

然后跑 `tools/verify-snapshot.cmd`，期望：

```
writer keys   : 401+N (core 401 + ext N)
snapshot contract: PASS (401 core keys + N ext)
```

**不**改 401、**不**重跑全基线（`docs/SNAPSHOT-CONTRACT.md` 三步法全文）。
数组必须封顶（照 `institutions[]` / `directorSeats` kMaxRows=16 的做法）——
每标的扩展键数固定，不随标的数增长。

## 6. 存档模式（Models.cs + ExchangeStore 导入导出）

基金份额账本照 `CitizenCashStateData`（Models.cs:3019-3074）模式建新块：

```csharp
[Serializable]
public sealed class FundStateData
{
    // 份额 / 净值 / 累计管理费 / 在途申购赎回 / 各策略状态…… 全 public 字段
    public List<FundAccountStateData> Accounts;   // 构造函数里 new List<>() 兜底
    public int LastSettleDay = -1;                // 「-1 = 从未结算」先例（3034 行）
}
```

- **`kSchemaVersion` / `kCurrentSchemaVersion` 不升**（T004 硬约束 +
  `AuctionStateData` 3076-3081 行先例：纯新增字段，Newtonsoft 对缺失字段走
  构造函数默认值，旧档读入即空账本 ⇒ 基金功能对旧档静默关闭）。
- 导出/导入挂进 `ExchangeStore` 的存档读写（`state.CitizenCash = …` 于 17936 行、
  `state.CitizenLoans = ExportCitizenLoanState()` 于 18064 行的同一区域追加；
  导出做深拷贝，`ExportCitizenLoanState` 18133 行是样例）。
- ⚠️ T004 硬约束「禁止第二套股份账本 / 第二套市民资金池 / 禁止印钱」的判定标准：
  基金份额账本合法的前提是**每 1 份额都有三桶现金对价**（申购时现金真实扣走、赎回真实
  回来，走 §1.2 通道并记流水）；如果份额凭空增发 / 赎回付的钱不来自基金资产，
  就是印钱。`FundProbe`（Qoder）应直测这条。

## 7. 风险清单（按严重度，给 Trae 复核的对照表）

| # | 级别 | 风险 | 判定/防呆 |
|---|---|---|---|
| R1 | P0 | 第二套资金池 / 印钱：份额账本与三桶现金脱钩 | 探针断言「份额×NAV == 基金资产」逐拍成立；申购走 §1.2 通道扣桶 |
| R2 | P0 | 守恒失明：新资金路径动了桶、没记 tick 流水 ⇒ `VerifyCitizenCashConservation` drift 恒 0 | `FillCitizenAuctionOrder` P0-2① 事故先例（7690-7694 行注释）；基金收口必须复用 `SettleCitizenTradeNotional` 或 pending 队列 + 配 `FundProbe` 断言 |
| R3 | P1 | ext 键漏登容器键 ⇒ verify FAIL；漏 types.ts ⇒ 前端读不到且无报错 | 三处同步清单（§5）+ verify-snapshot PASS 截图入台账 |
| R4 | P1 | 触发器布尔/多参截断、名字不一致 ⇒ 静默失效 | §3.2 铁律 + `count=N` 日志 + 段数容错 |
| R5 | P1 | 每拍 payload 膨胀 | 数组封顶（kMaxRows 先例 16/12/32/20）；每标的键数固定 |
| R6 | P2 | 影子副本：改了不生效的旧副本 | `src\ExchangeExtension\**` 教训（Mod.cs:74-90）；改前 grep 同名类确认生效副本 |
| R7 | P2 | 动了 401 核心键 / schema 版本 | 均为 T004 硬约束，违反直接返工 |
| R8 | P2 | 页签塞不下（1280x800 几何审计） | `assets` 组第 6 页签前跑 `ui/tools/panel-measure`（白名单 180-182 行教训） |
| R9 | P2 | writer 忘 `PropertyName`（键挂到上一个键下） | §2.2 铁律 2；每块写完对照 types.ts 字段名 |
| R10 | P2 | 三桶权重另写一套 ⇒ 申赎分摊与引擎口径分叉 | 用 `SeedTierWeights` 同一份（§1.4） |

## 8. 推荐文件所有权与实施顺序

### 8.1 文件所有权（T004 已定，此处列出以对照审计结论——无修改，仅引用）

| Agent | 独占文件 |
|---|---|
| **Trae**（第二阶段） | `src/Domain/Models.cs`、`src/Domain/ExchangeStore.cs`、`src/UI/ExchangeSnapshotWriter.cs`、`src/UI/FinanceExchangeUISystem.cs`、`tools/snapshot-ext-keys.txt` |
| **Qoder**（第二阶段） | `src/Domain/FundRules.cs`、`tests/FundProbe.cs`、`tests/DomainSmokeTests.cs`、`docs/FEATURE-MAP.md` |
| **TeleAgent**（第二阶段） | `ui/src/exchange/FundPanel.tsx`、`types.ts`、`bindings.ts`、`ExchangeApp.tsx`、`styles.css`、`ui/tools/panel-*` |
| 第一阶段（当前） | Qoder：`docs/FUND-MANAGER-DESIGN.md`；TeleAgent：本文件；Trae：复核 |

（T004 同时约束：同一文件同一时间只一个 Agent 改；不为变绿改白名单或断言；
不发布/装机/启动游戏；dsh 只在最终整合阶段按 D003 介入。）

### 8.2 实施顺序（依赖链，第二阶段开工时的建议序列）

1. **键名与契约先行**（Trae 或三方在 DESIGN 定稿后立即冻结）：
   基金 ext 键全表（容器 + 叶子 + totals）写进 DESIGN 文档附录——
   这是 writer / txt / types.ts 三处同步的对齐锚，前后端并行开发的唯一共享物。
2. `src/Domain/FundRules.cs`（Qoder）：纯规则、零游戏依赖、零文件冲突，可最先动。
3. `src/Domain/ExchangeStore.cs` + `src/Domain/Models.cs`（Trae）：
   基金账本状态、申赎收口（接 `SettleCitizenTradeNotional` / pending 队列）、
   存档块、`ExchangeSnapshot` 内存字段。
4. `src/UI/ExchangeSnapshotWriter.cs` + `tools/snapshot-ext-keys.txt`（Trae）：
   ext 块下发 + 白名单登记 + `verify-snapshot` 跑 PASS（依赖 3 的字段）。
5. `tests/FundProbe.cs` / `tests/DomainSmokeTests.cs`（Qoder）：
   份额/NAV/守恒/旧档四类断言（依赖 3/4；**先写复现断言**，改数值前断言必须红）。
6. 前端五件套（TeleAgent，依赖 4 的键名定稿）：
   `types.ts` → `bindings.ts` → `FundPanel.tsx` → `ExchangeApp.tsx`（页签 + 渲染块）→
   `styles.css`。
7. `ui/tools/panel-measure` 几何审计（TeleAgent，1280x800；页签落位最终检查）。
8. `docs/FEATURE-MAP.md` 新增行 + 台账回填（Qoder / 各自收尾）。

### 8.3 本轮（A003）改动声明

仅新建本文档 `docs/FUND-MANAGER-INTEGRATION-AUDIT.md`；全部源码 / 前端 / 工具 /
白名单 **零改动**（引用的行号均为只读核对所得）。与 Qoder 的 DESIGN 文档无文件交集。

## 9. 留给设计文档（Q012）拍板的接口问题（本文只列候选与代价）

1. **申购资金源**：三桶现金按 `SeedTierWeights` 权重出资（唯一不违反 T004 硬约束的
   路径）。需要决定：从哪个桶优先扣（等比 vs 机构桶优先）、现金不足时缩量申购还是
   拒单（交易收口是缩量先例、A① 断言同款）。
2. **赎回付款通道**：(a) 走 pending 队列（`QueueCitizenXxx` 模式，下一日结算入桶，
   分红先例）；(b) 即时入桶（需新增即时入桶 API 并同步记 tick 流水）。
   (a) 改动小、口径与分红一致；(b) 玩家即时反馈但触碰守恒等式的流水项定义。
3. **持仓模式**：真实持股（基金买股改 `CitizenHeldShares`，触碰价格路径
   `DistributeCitizenHoldings` / `ApplyCitizenCashGate`，影响面大，机构实体是先例）
   vs 净值跟踪（基金不真买股，NAV 由规则推演，**必须**配 R1 的份额↔资产对价断言，
   否则就是影子账本）。
4. **管理费 / 业绩报酬的守恒口径**：从基金资产扣走后去哪——沉没项（照
   `citizenFeePaidTotal` 只累计不给任何一方的先例，CITIZEN-CASH-POOL.md §6.1）
   还是入城市金库（那属于「手续费实现」另一条线，本轮明确不动）。
5. **快照键规模**：四种策略 × 每策略一行 vs 单行 totals——影响 `kMaxRows` 封顶数与
   页签落位（R5/R8），建议 DESIGN 附录直接给出键全表（§8.2 顺序 1 的要求）。

---

*本文行号以 2026-11-27 18:33 的磁盘内容为准（A003 进行中时刻）；后续大改动请随条目
更新行号引用。审计方法：只读 grep + 局部读原文核对，未运行游戏、未运行构建。*

> AI生成
