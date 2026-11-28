# 分层交割（T+N）与交易时段 · 设计确认

> 状态：方案 ① 实施中；② ③ 待做。本文记录**已确认口径**，避免后续轮次走偏。

## 一、已确认的规则（玩家拍板）

| 对象 | 交割 | 交易时段 |
|---|---|---|
| **玩家** | **T+0**（不受任何限制）| 全部时段 |
| **期货** | **T+0** | **夜盘 + 早盘 + 日盘** |
| **普通市民 · 股票/基金** | **T+1** | 日盘 |
| **≥ 500 万市民（大户）** | **T+3** | 日盘 |
| **机构** | **T+3** | 日盘 |

### 「机构」定义（已确认 ✓）
```
本地上市公司（ListingSystem 已上市的本市公司）
+ 其大股东（持股 > 5%）
```

## 二、为什么不能一步到位（census 结论）

现有代码的硬约束：
```
市民持仓 = 单个标量 AssetQuote.CitizenSharePercent（全城市民只有一个比例）
没有个体结构：无 CitizenLot / CitizenPosition
没有财富分布：HouseholdWealth 是 CS2 统计项的聚合值
没有机构持仓实体：无 Institution / Shareholder / MajorHolder
```
⇒ 「按资金 500 万区分 T+1 / T+3」**必须先有按财富分层的主体** ✗

## 三、分三步实施

### ① 期货夜盘 + 玩家 T+0（进行中）
```
TradingSessionRules:
  kDefaultNightStart = 21*60      (21:00)
  kDefaultNightEnd   = 150        (02:30 跨日)
  新增 StateNight = 6
  Evaluate(...) 增加夜盘分支；夜盘仅对期货生效
  跨日归属：夜盘归「开始日」；周一 02:00 归上周五

玩家路径：显式不检查 Position.OpenedDay（恒 T+0）
ExchangeStore 的 12 处时段判定：期货走含夜盘的判定，股票/基金走日盘
```
断言：夜盘 21:30 / 02:00 / 股票夜盘不可交易 / 期货夜盘可交易 / 关闭交易时段后全时段可交易 / 周一凌晨归属

### ② 市民聚合冻结池 + T+1
```
市民买入 ⇒ 记录「待交割量」（金额 + 交割日）
过 1 个交易日 ⇒ 解冻为可卖
不区分个体（现状也没有个体）
无新增快照键（内部状态）
```
断言：当日不可卖、次日可卖、守恒

### ③ 三桶分层（替代真个体模拟）
不做数万个体，改为**三个聚合桶**：

| 桶 | 判定 | 交割 |
|---|---|---|
| 散户 | 可投资金 < 500 万 | T+1 |
| 大户 | ≥ 500 万 | T+3 |
| 机构 | 本地上市公司 + 大股东 | T+3 |

- 存档 `SchemaVersion` 1 → 2（P0 已加的版本号 + 迁移钩子正好接上）
- **快照 264 键保持不变**（分层状态只进存档，不暴露到快照）
- 每个桶各自持有「可卖 / 冻结」两份量

## 四、技术要点

### 交易日计数
```
DayIndex = now.Year*366 + now.DayOfYear   （RuntimeSystem.cs:138）
```
「第 N 日可卖」= `OpenedDay + N`。夜盘跨日需先按「归属日」归一化。

### 夜盘跨日陷阱
```
21:00 开始、02:30 结束 ⇒ 跨 DayIndex 边界
规则：夜盘归其「开始日」
⇒ minutes < nightEnd 时，dayOfWeek 取前一天；周一 02:00 归周五
```

### 若 UI 要显示「冻结数量」
⇒ 快照必增键（264 → 265+）⇒ 需要同步 `verify-snapshot` 与 `types.ts`。
方案 ③ 先不暴露，避免契约变动。

## 六、无限制交易时段 = 自由市场模式（玩家新增规则，待实施）

**触发条件**：`TradingSessionSettings.Enabled == false`（设置里关闭交易时段限制）

四条规则（全部生效）：

| # | 规则 | 说明 |
|---|---|---|
| 1 | **所有交易者 T+0** | 包括市民（散户 T+1 / 大户 T+3 / 机构 T+3 全部解冻为 T+0）|
| 2 | **涨跌幅无限制** | 涨跌停判定整体失效（等价于"0 = 不限制"的既有口径）|
| 3 | **不触发熔断** | 熔断评估整体跳过 |
| 4 | **突发事件 / 自然灾害的负面影响 ×2** | 仅**负面**方向加倍，正面冲击不变 |

### 实施要点
```
统一判定：bool freeMarket = !s_TradingSessions.Enabled;
```
- **规则 1**：市民交割冻结的推进逻辑在 `freeMarket` 时直接跳过 ⇒ 所有待交割量立即视为可卖
- **规则 2**：涨跌停百分比在 `freeMarket` 时按 0（不限制）参与归一化
- **规则 3**：熔断（`SetMarketHalted` 的自动触发路径）在 `freeMarket` 时提前返回
- **规则 4**：`TriggerMarketEvent` / `TriggerCustomMarketEvent` / 目录事件里
  对 `direction < 0`（利空）的 `magnitudePercent` **× 2** ✓；利好不变 ✓
  ⚠️ 加倍要在**归一化之前**做，且受单次幅度上限（如 ±30%）约束 ✓

### 断言（必须）
```
① freeMarket 时市民买入当日即可卖
② freeMarket 时价格突破 ±10% 不被夹取
③ freeMarket 时暴跌不触发熔断
④ freeMarket 时利空事件冲击 = 普通模式的 2 倍
⑤ freeMarket 时利好事件冲击 = 普通模式（不变）
⑥ 恢复交易时段后四条规则全部回到原行为
```

## 七、方案 ③ 三桶分层 —— 实施细则（下一轮用）

### 桶定义与判定
| 桶 | 判定 | SettleLag |
|---|---|---|
| 散户 Retail | 可投资金 < 500 万 | 1 |
| 大户 Affluent | ≥ 500 万 | 3 |
| 机构 Institution | 本市上市公司或其大股东（持股 > 5%）| 3 |

「可投资金」口径（按可信度取用，先实现前两项）：
```
① s_Ledger.CitizenHoldingsValue（市民持股总市值）  ÷ 参与市民数
② 平均家庭财富 HouseholdWealth ÷ 家庭数
③ 兜底：总市值 / 人口
```

### 状态结构（只进存档，不进快照）
```
CitizenBucketState[3]:
  double SharePercent;      // 该桶占全城市民持股的比例
  double FrozenValue;       // 待交割量
  int    SettleDay;         // 可卖日
  int    SettleLag;         // 1 或 3
```
约束：
- `Σ 各桶 SharePercent == AssetQuote.CitizenSharePercent`（守恒 ✓）
- 对外只暴露聚合值 ⇒ **264 键不变** ✓
- 存档 `SchemaVersion` 1 → 2，迁移钩子把旧档的 `CitizenSharePercent` 全额计入「散户」桶 ✓

### 机构识别
```
本地上市公司：ListedCompanyStateData 已存在 ✓
大股东：本轮不引入真实股东表 ✗
  ⇒ 以「该上市公司自身持股」作为一个机构桶的份额来源 ✓
  ⇒ 若无上市公司，机构桶份额为 0（合理降级 ✓）
```

### 断言
```
① 三桶 SharePercent 之和 == 聚合 CitizenSharePercent（±0.0001）
② 散户买入次日可卖；大户/机构买入第 3 日可卖
③ 大户/机构在第 1、2 日不可卖
④ 无上市公司时机构桶份额 == 0
⑤ schema 迁移：旧档读入后散户桶 = 原聚合值
```

## 八、方案 ④ 自由市场模式 —— 实施细则

统一判定：`bool freeMarket = !s_TradingSessions.Enabled;`

| 规则 | 落点 | 注意 |
|---|---|---|
| 1 全 T+0 | 冻结推进逻辑在 freeMarket 时**跳过**，待交割量立即视为可卖 | 不破坏守恒 |
| 2 涨跌幅无限制 | 涨跌停百分比按 0 参与归一化 | 与既有「0 = 不限制」口径一致 |
| 3 不熔断 | 熔断自动触发路径提前返回 | 手动 `SetMarketHalted` 仍可用（玩家主动）|
| 4 利空 ×2 | `TriggerMarketEvent` / `TriggerCustomMarketEvent` / 目录事件中 `direction < 0` 的幅度 ×2 | **在归一化之前**加倍，仍受单次 ±30% 上限约束；利好不变 |

断言见「六」节的 6 条。

## 九、爆仓公式复核结论（P1，已完成分析）

源码（`TradingEngine.RecalculateAccount` 与 `SyncExternalCash`）：
```csharp
unrealized += position.UnrealizedPnl - position.SettledPnl;          // 逐仓
maintenance += Math.Abs(position.EntryPrice * position.Quantity * position.Multiplier) * 0.35d;

m_Account.Equity = m_Account.Cash + m_Account.SettledPnl + m_Account.MarginUsed + unrealized;
m_Account.MaintenanceMargin = maintenance;
m_Account.AvailableMargin = Math.Max(0, Equity - maintenance);
m_Account.MarginCall = Positions.Count > 0 && Equity < maintenance;

// 每 tick 外部资金同步
m_Account.Cash = actualPlayerMoney - m_Account.SettledPnl;
```

### 结论：公式本身自洽 ✓，「不该爆仓却爆了」的根因是 20 亿溢出，公式无需修改 ✓

推导：
```
Equity = Cash + SettledPnl + MarginUsed + Σ(Unrealized - SettledPnl_i)
       = (actualWallet - SettledPnl) + SettledPnl + MarginUsed + ΣUnrealized - ΣSettledPnl_i
       = actualWallet + MarginUsed + ΣUnrealized          （当 SettledPnl == ΣSettledPnl_i）
```
即 **权益 = 钱包 + 已占用保证金 + 浮盈** —— 标准口径 ✓
（前提是开仓时保证金已从钱包扣除；`MarginUsed` 加回来正是"锁定资金仍属账户" ✓）

`maintenance` 用 `EntryPrice`（固定）而非现价：
- 对多单：价格下跌 ⇒ `unrealized` 下降 ⇒ `Equity` 下降 ⇒ 判定正确 ✓
- 对空单：价格上涨 ⇒ 同理 ✓
- **是保守但正确的做法** ✓ 不构成"误爆仓" ✓

### 真正导致误爆仓的链条（已在 P0/20 亿修复中解决 ✓）
```
PlayerMoneyBridge.ApplyDelta 的 (int) 截断（>21.5 亿）
  ⇒ 钱包金额错误（变小/变负）
  ⇒ Cash = actualWallet - SettledPnl 变小
  ⇒ Equity 变小 ⇒ Equity < maintenance ⇒ 误爆仓 ✗
修复：whole 改 long + 分批 Add ✓
```

### 遗留评估（可选优化，非 bug）
```
① maintenance 可用 max(EntryPrice, CurrentPrice) 双边取高，更严格 —— 会"更早"爆仓，与玩家诉求相反 ✗ 不建议
② MarginUsed 加回权益依赖"开仓扣钱包"这一前提；若将来改成不扣钱包 ⇒ 会重复计算 ⇒ 需同步调整
   ⇒ 已在代码注释里记录该前提
```

## 五、验收基线（每轮都要满足）
```
dotnet build            0 错误（3 条既有 warning 不算）
run-domain-tests        退出码 0（当前 3102）
verify-snapshot         PASS（264 键）
```
