# 金融监管系统 —— 冻结契约（v1）

> 本文件是三块并行开发的**唯一对齐依据**。任何人改动这里的名字，必须同步改另外两侧。
> 反射桥接的**方法名/字段名即公开契约**，内部实现可以随便重构，名字不能改。

---

## 零、系统总览

| 部分 | 归属 | 说明 |
|---|---|---|
| 金融监管（涨跌停 / 停牌 / 熔断 / 印花税 / 杠杆上限） | 主模组提供**执行能力**，子项目做**决策** | 主模组管行情与撮合，监管规则要落到它身上才有效 |
| 政策发布与市场调控 | 子项目 | 政策 = 一组作用于主模组的参数 + 对通胀的影响 |
| 通胀指数与资金回笼 | 子项目 | 追踪本模组注入/回笼的资金，给出通胀压力 |
| 本地公司上市 | 子项目决策 + 主模组接收 | 审批通过后动态加入市场成为可交易标的 |
| 独立 UI 入口与面板 | 子项目 | 入口名「金融监管」 |

**模仿中国 A 股的具体机制**（默认值，政策可调）：

| 机制 | 取值 |
|---|---|
| 涨跌停板 | 主板 **±10%**；风险警示股（ST）**±5%**；科创/创业板块 **±20%** |
| 停牌 | 异常波动或监管决定；停牌期间禁止交易 |
| 熔断 | 大盘指数当日 **−5%** 熔断 15 分钟档、**−7%** 当日休市（用游戏日模拟） |
| 印花税 | 卖出单边 **0.05%**（可调，历史曾 0.1% 双边） |
| 杠杆上限 | 默认 20 倍，政策可收紧到 5 倍或放宽 |
| 异常交易警示 | 单笔名义金额超过市场深度一定倍数时记一次警示 |

---

## 一、主模组需新增的公开 API（A 实现 → B 反射调用）

全部为 `FinanceExchange.Domain.ExchangeStore` 的 **public static** 成员：

```csharp
// ── 停牌 / 复牌 ─────────────────────────────────────────────
public static bool SuspendAsset(string assetId, string reason);   // 成功返回 true；已停牌返回 false
public static bool ResumeAsset(string assetId);                   // 成功返回 true；未停牌返回 false

// ── 熔断：全市场停止交易（v1.1 新增，2026-10-09）──────────────
public static void SetMarketHalted(bool halted, string reason);   // halted=true 时全市场停止交易
public static bool IsMarketHalted { get; }                        // 只读回读，便于诊断

// ── 监管参数（每次都全量下发，子项目是唯一决策方）─────────────
public static void SetPriceLimitPercent(double percent);          // 涨跌停幅度（%）；<=0 表示不限制
public static void SetRegulatorStampDutyPercent(double percent);  // 印花税（%），买卖双向收取
public static void SetRegulatorLeverageCap(double maxLeverage);   // 杠杆上限（<1 视为 1）

// ── 本地公司上市 ─────────────────────────────────────────────
public static bool RegisterListedCompany(
    string companyId,        // 稳定唯一 id（同一公司重复申请必须幂等）
    string symbol,           // 交易代码，如 "LCL1"
    string nameZh,
    string nameEn,
    double price,            // 发行价（基准价）
    double depth,            // 市场深度（未平仓规模代理）
    double volatility,       // 波动率
    out string error);       // 失败原因

// ── 供子项目读取的监管相关量 ─────────────────────────────────
public static int ListedCompanyCount { get; }        // 已上市本地公司数
public static double RegulatorCollectedTotal { get; } // 累计监管税收（印花税等），供通胀指数

// ── 爆仓统计（v1.2 新增；只读回读，供"因债务违约死亡"执法）──
public static int LiquidationCount { get; }      // 累计爆仓（强制平仓）次数
public static double LiquidationLoss { get; }    // 累计爆仓已实现亏损（正数）
public static int LastLiquidationDay { get; }    // 最近一次爆仓的游戏日；从未爆仓为 -1
```

**v1.2 说明**：这三个访问器是**追加的只读属性**，既有成员签名一律未改（冻结接口只能追加）。
⚠️ 它们是**全市场聚合量**，**没有逐市民归因**；"由谁承担后果"由子项目的代理模型决定
（见 `FINANCIAL_LAW-CONTRACT.md` §7）。子项目用 `ExchangeBridge.TryReadLiquidationStats` 反射读取；
**任一项取不到 ⇒ `ready = false` ⇒ 整条执法链不触发**（杜绝无数据源的假触发）。

**桥接登记**：`tools\verify-contract.ps1` 的 §1 现在登记 **7 个方法 + 6 个属性 = 13 项**，
脚本每次运行都会打印这行计数，两侧口径以它为准。

**行为约束（A 必须实现）**：
1. **涨跌停必须在撮合前生效**：价格触及涨停时拒绝买入、允许卖出；跌停时拒绝卖出、允许买入；
   行情引擎自身的价格演化也必须被限制在 `[前收 × (1−limit), 前收 × (1+limit)]` 内。
2. **停牌期间拒绝一切开仓与平仓**，并给出明确错误文案（供界面显示）。
3. **印花税与玩家手续费独立叠加**，记账进 `RegulatorCollectedTotal`。
4. **杠杆上限对下单生效**（超过则拒绝或按上限夹取，二者选一并写进 README）。
5. **上市成功后**：新标的出现在快照 `assets` 中、可交易、**计入大盘指数成分股**，
   指数需要按新成分股**再平衡基期**（新增当日指数不跳变）。
6. `RegisterListedCompany` 对同一 `companyId` **幂等**：重复调用返回 false 且不清空已有标的。

---

## 二、子项目推送给界面的快照（B 写 → C 读）

绑定：`bindValue("ExchangeExtension", "snapshot", EMPTY)`；group 名固定 `ExchangeExtension`。

```ts
export interface RegulationSnapshot {
  revision: number;
  statusMessage: string;

  inflation: {
    index: number;      // 通胀指数，100 = 基准，>100 表示通胀
    pressure: number;   // 0..100 压力条
    injected: number;   // 累计流入（本模组付给玩家的钱）
    drained: number;    // 累计回笼（税收等）
    net: number;        // 净流动性 = injected − drained
    level: string;      // 已本地化的等级文案，如「温和」「偏高」「严重」
  };

  regulator: {
    priceLimitPercent: number;
    leverageCap: number;
    stampDutyPercent: number;
    circuitBreakerThreshold: number; // 触发熔断的指数跌幅（%，正数表示跌幅）
    circuitBroken: boolean;
    circuitBrokenUntilDay: number;   // 熔断解除的游戏日；未熔断为 -1
    suspendedCount: number;
    suspended: { assetId: string; symbol: string; reason: string; dayIndex: number }[];
    collectedTotal: number;          // 累计税收
    alertCount: number;              // 异常交易警示次数
  };

  // 当前生效中的政策；direction 用于着色：loose(宽松)/tight(收紧)/neutral
  policies: {
    id: string;
    name: string;
    summary: string;
    remainingDays: number;
    totalDays: number;
    direction: string;
  }[];

  listings: {
    ipoOpen: boolean;      // 是否接受新股申请（政策可暂停 IPO）
    threshold: number;     // 规模门槛（员工数）
    pending: {
      companyId: string;
      name: string;
      sector: string;
      scale: number;        // 规模（员工容量）
      employees: number;    // 实际员工数
      suggestedSymbol: string;
      suggestedPrice: number;
      eligible: boolean;    // 是否已达门槛
      reason: string;       // 未达门槛的原因文案
    }[];
    listed: {
      companyId: string;
      symbol: string;
      name: string;
      dayIndex: number;
      price: number;
      changePercent: number;
    }[];
    // v1.1 新增：「一键审批」进度（界面显示"批准 N 家 / 跳过 M 家"）
    bulkActive: boolean;    // 是否正在分批批准
    bulkApproved: number;   // 本轮已批准家数
    bulkSkipped: number;    // 本轮跳过家数（未达门槛 / 已上市 / 已驳回）
    bulkPending: number;    // 已批准但尚未注册到主模组的家数
  };
}
```

**v1.1 新增触发器**：

| trigger | 参数 | 语义 |
|---|---|---|
| `approveAllEligible` | — | **一键审批**：批准所有已达门槛且尚未上市的公司（幂等；未达门槛/已上市/已驳回自动跳过）。真正的批准由 C# 侧模拟线程**分批**执行（每 tick 最多 25 家），进度靠上面四个 `bulk*` 字段回读 |

数值一律以 double 原样输出，**两位小数由界面负责**（`toFixed(2)` + 手写千分位，
**禁止 `toLocaleString`**）。

---

## 三、界面到 C# 的触发器（C 调 → B 实现）

全部用 `trigger("ExchangeExtension", <name>, ...args)`（**绝不要用 `bindTriggerWithArgs`**）。

| 触发器 | 参数 | 语义 |
|---|---|---|
| `approveListing` | `companyId: string` | 批准上市 → 调用主模组注册 |
| `rejectListing` | `companyId: string` | 驳回首市申请 |
| `issuePolicy` | `policyId: string` | 主动发布一项政策 |
| `suspendAsset` | `assetId: string` | 手动停牌 |
| `resumeAsset` | `assetId: string` | 手动复牌 |
| `setPriceLimit` | `percent: number` | 手动调整涨跌停幅度 |
| `setStampDuty` | `percent: number` | 手动调整印花税 |
| `setLeverageCap` | `maxLeverage: number` | 手动调整杠杆上限 |
| `resetRegulation` | — | 恢复默认监管参数并清空政策 |
| （既有）`reset` | — | 清空子项目状态 |
| （既有）`setEnabled` | `enabled: boolean` | 启用/停用 |

### 三之一、玩家自设上市公司名称（v0.5.4 追加）

| 触发器 | 参数 | 语义 |
|---|---|---|
| `renameListedCompany` | `companyId: string`, `newName: string` | 给已上市公司**改名**；界面在已上市清单的每一行提供「改名」→ 行内输入框 → 确认/取消 |

链路：`ListingTab`（行内输入框）→ `trigger("ExchangeExtension","renameListedCompany", companyId, newName)`
→ `ExtensionUISystem.OnRenameListedCompany` → `ExtensionStore.RenameListedCompany`
→ 委托 `ExchangeBridge.TryRenameListedCompany`（子项目为反射、主模组为直调）
→ 主模组 `ExchangeStore.RenameListedCompany`（**唯一事实来源 + 唯一校验处 + 存档处**）。

校验（失败**不弹窗**，原因由主模组返回，界面在**行内**显示）：

1. `companyId` 必须是一家已上市公司；
2. 名字 `Trim()` 后非空；
3. 长度 1–24（按**字符数**，中文一个汉字算 1）；
4. 不含控制字符 / 换行 / 制表符 / 行分隔符（U+0085、U+2028、U+2029）；
5. 不与**其它**标的的显示名重名（忽略大小写与首尾空白，含内置标的）。

成功 ⇒ 写 `MarketAsset.DisplayNameZh`（快照 `assets[].displayName` 与存档 `ListedCompanyStateData.NameZh`
都读它）+ `s_Revision += 1` + 诊断日志「上市公司改名: 旧 → 新」；
子项目侧再同步 `ListingSystem.RenameListed`（让 `listings.listed[].name` 同一帧就变）。

**界面注意**：`<input type="text">` 在 cohtml 里是可用的（官方 PDX Mods 界面就在用），
禁区只有 `<input type="range">`；Enter/Escape 必须用**原生** `addEventListener("keydown")`，
聚焦用原生 `node.focus()`，不要依赖 React 合成事件。

---

## 四、政策目录（B 实现，C 只展示 id/name/summary/direction）

| policyId | 名称 | 方向 | 主要效果 |
|---|---|---|---|
| `rrr_cut` | 降准 | loose | 流动性↑、指数托底、通胀压力↑ |
| `rate_hike` | 加息 | tight | 指数承压、通胀压力↓、资金回笼↑ |
| `stamp_cut` | 下调印花税 | loose | 印花税减半、成交活跃 |
| `stamp_hike` | 上调印花税 | tight | 印花税上调、**资金回笼↑（治理通胀主力）** |
| `widen_limit` | 放宽涨跌停 | loose | 涨跌停 ×2、波动↑ |
| `tighten_limit` | 收紧涨跌停 | tight | 涨跌停 ÷2、波动↓ |
| `margin_tighten` | 限制融资 | tight | 杠杆上限降半 |
| `margin_ease` | 放宽融资 | loose | 杠杆上限提高 |
| `ipo_pause` | 暂停 IPO | tight | `ipoOpen = false` 一段时间 |
| `ipo_resume` | 恢复 IPO | loose | `ipoOpen = true` |
| `stabilization_fund` | 平准基金入场 | loose | 指数托底 + **回笼资金**（买入后回吐） |
| `speculation_crackdown` | 打击投机 | tight | 大额申报限制 + 异常交易警示增多 |

政策有**持续天数**（游戏日）与**冷却**；同一政策不可叠加，重复发布只刷新持续时间。

---

## 五、通胀治理口径（B 实现）

```
injected = 主模组累计付给玩家的钱（行情盈亏结算 + 税率加成 + 市民服务费）
drained  = 累计回笼（印花税 + 罚没 + 平准基金回吐）
net      = injected − drained
base     = 城市月度预算收入（取自主模组快照或统计量），保底取 1
index    = 100 × (1 + net / (base × 12))，夹在 [0, 500]
pressure = normalize(index, 100, 300) × 100
level    = <110 温和 / <150 偏高 / <220 严重 / 否则 恶性
```

> 说明：这是**本模组自身注入资金**的通胀度量，不是游戏原生通胀。
> 界面必须如实标注这一点，避免误导。

---

## 六、子项目读取主模组数据的精确路径（B 必读）

入口：反射调用 `FinanceExchange.Domain.ExchangeStore.BuildSnapshot()`（public static，无参），
返回 `FinanceExchange.Domain.ExchangeSnapshot`。**下面的字段名逐字照用**：

| 需要的量 | 反射路径 |
|---|---|
| 大盘指数点位 | `ExchangeSnapshot.MarketIndex` → `MarketIndexView.Value` |
| 大盘涨跌幅（%） | `MarketIndexView.ChangePercent` |
| 成分股数 / 涨 / 跌家数 | `MarketIndexView.ConstituentCount` / `.Advancers` / `.Decliners` |
| 指数当日最高/最低 | `MarketIndexView.SessionHigh` / `.SessionLow` |
| **行情盈亏累计（流入①）** | `ExchangeSnapshot.Account` → `ExchangeAccount.RealizedPnl` |
| **税率加成累计（流入②）** | `ExchangeSnapshot.Exchange` → `ExchangeProgressView.TotalTaxBonus` |
| **市民服务费累计（流入③）** | `ExchangeSnapshot.CitizenServiceFees`（顶层 double） |
| **监管税收累计（回笼）** | `ExchangeSnapshot.RegulatorCollectedTotal` |
| 已上市本地公司数 | `ExchangeSnapshot.ListedCompanyCount` |
| 交易所等级 | `ExchangeSnapshot.Exchange` → `ExchangeProgressView.Level` |
| 标的列表 | `ExchangeSnapshot.Assets`（`List<AssetQuote>`） |

`AssetQuote` 可用字段（逐字）：`Id`、`Symbol`、`DisplayName`、`Kind`、`Price`、`PreviousClose`、
`Change`、`ChangePercent`、`Volume`、`DepthNotional`、`Unlocked`、`Suspended`、`SuspendReason`、
`PriceLimitPercent`、`DailyLimitUp`、`DailyLimitDown`、`IsLocalListing`。

**通胀分母（城市月度预算收入）不要绕桥接**：由子项目自己读游戏系统
`Game.Simulation.CityServiceBudgetSystem.GetTotalIncome()`（参考主模组
`src\Game\FinanceExchangeRuntimeSystem.cs` 里的用法），取不到时保底为 1。

**流入口径提醒**：`RealizedPnl` 是**累计已实现盈亏**（可能为负），
因此 `injected` 应按"玩家实际收到的钱"累加——即只累加**正向增量**，或直接用
`max(0, RealizedPnl 的增量)`。请把最终口径写进 `README`，并保证界面上的三个数字自洽
（`net = injected − drained`）。

---

## 七、命名与文件约定

- 子项目 C# 命名空间：`ExchangeExtension`（Domain 层为 `ExchangeExtension.Domain`）
- 主模组桥接目标：程序集 `FinanceExchange`，类型 `FinanceExchange.Domain.ExchangeStore`
- UI group：`ExchangeExtension`
- 新 UI 入口名：**金融监管**（与主模组的「天际线金融交易所」区分）
- 所有 `.cmd` / `.ps1` 保持**纯 ASCII**
