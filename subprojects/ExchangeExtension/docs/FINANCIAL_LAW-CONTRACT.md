# 金融法规与投机倒把执法 —— 冻结契约（v1）

> 与 `REGULATION-CONTRACT.md` 并列的第二份契约，接口名同样是**冻结**的。
> 改动任何名字必须同步改另一侧（`tools\verify-contract.cmd` 会核对）。

---

## 零、功能定义

**金融法规**：一组可开关、可调阈值的市场法规；
**投机倒把执法**：按法规识别过度投机的市民，**关入监狱**、**没收其全部财产纳入财政**、并**公布名单**。

### 已经确认可用的游戏能力（实测 Cecil 核对，不要用别的方式实现）

| 目的 | 游戏 API | 说明 |
|---|---|---|
| 关监狱 | `Game.Citizens.Criminal` | 字段 `UInt16 m_JailTime`（刑期）、`CriminalFlags m_Flags`。旗标含 `Prisoner` / `Sentenced` / `Monitored` / `Arrested`。加上该组件后游戏的警察、监狱、囚车系统会接管 |
| 家庭财产 | `Game.Citizens.Household` | 字段 `Int32 m_Resources`（可**直接扣减**，实现真·没收）、`Int32 m_Income` |
| 市民状态 | `Game.Citizens.Citizen` | `CitizenFlags m_State`（含 `EducationBit1..3`、`AgeBit1..2`、`ValidCitizen` 等） |
| 归属家庭 | `Game.Citizens.HouseholdMember` | 字段 `Entity m_Household` |
| 姓名 | `Game.UI.NameSystem` | `public Name GetName(Entity, Boolean)`；失败降级为「市民 #N」 |
| 入财政 | `Game.City.PlayerMoney` | 城市实体 `CitySystem.City` 上；`Add(int)` / `Subtract(int)` / `m_Unlimited`。**与主模组 `PlayerMoneyBridge` 同口径**：沙盒无限资金模式下只扣市民、不加财政，且不要标记为已入账 |

**禁止**：不要用 `Game.Events.AddCriminal` 事件链路（需要构造 Crime 事件实体，复杂且易漏），
直接给市民实体加 `Criminal` 组件即可。

---

## 一、必须如实标注的模型口径（写在界面上）

**游戏没有"市民逐笔交易记录"**，因此投机嫌疑度是**基于可观测代理的模型**，
而不是真实的逐笔交易审计。代理量：

1. **家庭财产** `Household.m_Resources`（越富越可能是投机者）
2. **教育程度** `CitizenFlags.EducationBit*`（高教育 → 更可能参与金融投机）
3. **市场侧强度**（读自主模组快照）：成交量、波动、市民持仓集中度、异常交易警示次数（`alertCount`）
4. **法规条文各自的权重**

界面上必须写清楚这句意思，**不能**把它说成"审计了每个市民的交易"。
（与通胀指数同样的诚实原则。）

---

## 二、法规条文目录（B 实现，C 只展示 id/name/summary/enabled）

| articleId | 名称 | 判定重心 |
|---|---|---|
| `excessive_trading` | 禁止过度投机 | 市场成交量 × 家庭财产 |
| `excessive_leverage` | 禁止高杠杆投机 | 杠杆使用强度 × 家庭财产 |
| `market_manipulation` | 禁止操纵市场 | 异常交易警示 `alertCount` × 教育程度 |
| `hoarding` | 禁止囤积居奇 | 市民持仓集中度 × 家庭财产 |
| `insider_trading` | 禁止内幕交易 | 教育与财富显著偏离均值 |

每条条文可**单独开关**；全部关闭或法规总开关关闭时停止执法。

---

## 三、快照新增字段（B 写 → C 读）

绑定仍是同一个 `ExchangeExtension/snapshot`（`bindValue("ExchangeExtension","snapshot",…)`），
新增顶层字段 `law`：

```ts
export interface RegulationLawView {
  enabled: boolean;             // 金融法规总开关
  crackdownActive: boolean;     // 专项打击进行中
  suspicionThreshold: number;   // 投机嫌疑阈值 0..100
  jailDays: number;             // 基准刑期（游戏日）
  confiscationPercent: number;  // 没收比例 0..100（%）
  scannedToday: number;         // 本日已审查市民数
  convictedTotal: number;       // 累计判决人数
  jailedNow: number;            // 当前在押人数
  confiscatedTotal: number;     // 累计没收金额（入财政）
  lastSweepDay: number;         // 上次执法游戏日；从未执法为 -1
  articles: {
    id: string;
    name: string;
    summary: string;
    enabled: boolean;
  }[];
  /** v1.1 新增：三套参数预设（§4.1），界面按钮直接读这里的值。 */
  presets: {
    id: string;                    // loose / neutral / strict
    name: string;                  // 已本地化：宽松 / 中性 / 严格
    suspicionThreshold: number;
    jailDays: number;
    confiscationPercent: number;
  }[];
  convicted: {
    citizenId: string;          // 稳定 id（由实体 Index 派生，读档后不变）
    name: string;               // 真实姓名，取不到则「市民 #N」
    articleId: string;
    articleName: string;
    suspicion: number;          // 嫌疑度 0..100
    jailDays: number;           // 实际刑期
    confiscated: number;        // 实际没收金额
    householdResources: number; // 判决时家庭财产
    dayIndex: number;           // 判决游戏日
    released: boolean;          // 是否已释放
  }[];
}
```

`convicted` 按**判决游戏日倒序**（最新在前），最多保留**最近 200 条**用于公示与存档。

---

## 四、触发器（C 调 → B 实现）

全部 `trigger("ExchangeExtension", <name>, ...)`，**绝不用 `bindTriggerWithArgs`**。

| trigger | 参数 | 语义 |
|---|---|---|
| `setLawEnabled` | `enabled: boolean` | 法规总开关 |
| `setSuspicionThreshold` | `value: number` | 嫌疑阈值（0..100） |
| `setJailDays` | `value: number` | 基准刑期（游戏日，1..360） |
| `setConfiscationPercent` | `value: number` | 没收比例（0..100） |
| `launchCrackdown` | — | 发起专项打击：立即执行一次全量执法 |
| `releaseConvict` | `citizenId: string` | 释放/赦免（移除 `Criminal` 组件、标记 `released`） |
| `toggleArticle` | `articleId: string` | 启用/停用某条法规 |
| `clearConvictions` | — | 仅清空公示名单记录，**不影响**在押状态与已没收金额 |
| `applyLawPreset` | `presetId: string` | **v1.1 新增**：应用一套参数预设（`loose`/`neutral`/`strict`，见 §4.1）——**立即写入并生效**；只改阈值/基准刑期/没收比例 |

### 4.1 参数预设方案（v1.1 新增，冻结）

三套预设由 **C# 侧 `LawPresetCatalog` 作为唯一事实来源**，通过快照 `law.presets[]` 下发
（界面**不再自己写一份常量**，避免两端漂移）：

| presetId | 名称 | 嫌疑阈值 | 基准刑期（游戏日） | 没收比例（%） |
|---|---|---|---|---|
| `loose` | 宽松 | **85** | **10** | **50** |
| `neutral` | 中性 | **70** | **30** | **100** |
| `strict` | 严格 | **50** | **120** | **100** |

* 语义方向：**宽松 = 阈值更高 / 刑期更短 / 没收比例更低**；严格反之；中性等于本节默认值。
* 预设**只改这三项参数**，不动总开关与条文开关。
* 应用方式：`applyLawPreset(presetId)` **立即写入并生效**（界面按钮文案已说明）；
  其余参数控件走"暂存 →【保存设置】"（见 §6）。
* 领域单测逐字锁住上表三行（`TestPreRelease`）。


**默认值**：法规**默认开启**（与其它监管项一致）、嫌疑阈值 **70**、基准刑期 **30 游戏日**、
没收比例 **100%**（"没收全部财产"是本功能的字面要求）、全部 5 条法规默认启用。

---

## 五、关押机制的 IL 级结论（重要，已实测核对）

对 `Game.Simulation.CriminalSystem/CriminalJob::Execute`（917 条指令）逐条核对后确认：

1. **`m_Event = Entity.Null` 是安全的**：游戏自己在 7 处把 `m_Event` 设为 `Entity.Null`
   （`m_Flags = 0; m_Event = Entity.Null`），且**所有**读取都有保护
   —— `if (m_Event != Entity.Null)` 分支，或 `PrefabRefLookup.HasComponent(m_Event)` + `brfalse` 跳过。
   因此**不要**尝试伪造 crime 事件实体（需要复制游戏的犯罪事件链路，风险高、收益低）。
2. **标志位用 `Prisoner | Sentenced`**：`CriminalJob` 在送监路径上执行 `m_Flags |= 2`，
   第 2 位正是 `Prisoner`，与游戏自身口径一致。
3. **⚠️ 刑期不会自动倒计时，必须由子项目管理**：
   递减刑期、警车押送、进入监狱建筑都在 `m_Event != Null` 的分支内，
   而我们是 `Entity.Null`，所以这些**不会发生**。若不管，市民会**永久在押**。
   子项目必须自己记录 `sentenceEndDayIndex`，每游戏日检查并**自动释放**
   （移除 `Criminal` 组件 + 标记 `released`）；「释放」按钮走同一条路径。
4. **实际生效的效果**（即使跳过犯罪分支也真实发生）：
   - `CitizenUIUtils.GetOccupation` → 职业栏显示为罪犯/囚犯
   - `CitizenHappinessJob` → 幸福感下降
   - `TripNeededSystem` → 出行受限
   - `PoliceStationAISystem` → 警察系统会关注该市民
5. `m_JailTime` 是 `UInt16`（上限 65535）：刑期夹在 `[1, 720]`，**不要溢出**。

> **已知局限（必须如实告知玩家）**：因为没有构造完整的犯罪事件，
> 被判决的市民不会**被警车物理押送到监狱大楼**，但会被游戏正式标记为囚犯。
> 若将来需要完整押送链路，需要另行研究犯罪事件实体的构造方式。

---

## 五点五、执法节奏与安全边界（B 必须遵守）

1. **每游戏日一次**例行执法，**限流**：单次最多审查 `400` 名市民、最多判决 `20` 人，
   避免大城卡顿（与公司扫描同一套限流思路）。
2. **专项打击**（`launchCrackdown`）立即执行一次，但仍受限流上限约束。
3. 判决对象排除：游客/通勤者（`CitizenFlags.Tourist` / `Commuter`）、
   非法市民（`ValidCitizen` 未置位）、**已在押**（已有 `Criminal` 组件）、儿童（按 `AgeBit*` 判定）。
4. **没收要真的扣减** `Household.m_Resources`（按比例，保底留 0，不可为负）；
   同时把**等额**加到 `PlayerMoney`。沙盒无限资金模式下**只扣市民**、不加财政，并照常记录金额。
5. 刑期按嫌疑度缩放：`jailDays = round(基准刑期 × (0.5 + 嫌疑度/200))`，夹在 `[1, 720]`。
6. 全部市民扫描、属性读取、组件写入都要 try/catch，**绝不把异常抛进游戏循环**。
7. 状态随存档持久化（Newtonsoft，**不要用 JsonUtility**）；`citizenId` 必须稳定，读档后能重新定位到实体。

---

## 六、界面（C 实现）

在「金融监管」面板**新增第 5 个标签「法规」**（现有四页保持不变）：

| 区域 | 内容 |
|---|---|
| 顶部指标 | 总开关状态、当前在押人数、累计判决人数、累计没收金额（入财政）、上次执法游戏日 |
| 条文列表 | 5 条法规：名称、说明、开关按钮（`toggleArticle`） |
| 参数调节 | 嫌疑阈值 / 基准刑期 / 没收比例 —— **一律用 `−`/`+` 步进按钮与预设按钮**（禁用 `<input type="range">`）；**改为"暂存 →【保存设置】"**：改动只写本地暂存，未保存时在区块标题与按钮上显示「有未保存的改动」，点【保存设置】一次性下发；另提供【放弃改动】。**两个例外必须写明**：条文开关仍是即时生效；三套预设按钮（§4.1）是**立即应用并保存**的 |
| 操作 | 「发起专项打击」（`launchCrackdown`）、「启用/停用法规」（`setLawEnabled`）、「清空公示名单」（`clearConvictions`） |
| **公示名单** | 表格：市民姓名 / 罪名 / 嫌疑度 / 刑期 / 没收金额 / 判决游戏日 / 状态（在押·已释放）+「释放」按钮（`releaseConvict`）；空列表给提示文案 |
| 模型说明 | **如实标注**：嫌疑度基于家庭财产、教育程度与市场强度等可观测代理建模，游戏没有逐笔市民交易记录 |

**命名与样式沿用现有约束**：cohtml 禁用清单见 `PLAYBOOK.md`（**新增：禁用 `<select>`/`<option>`**）、
数字手写千分位 + `toFixed(2)`、涨红跌绿、`styles.X` 与 `styles.css` 必须一一对齐。

---

## 七、因债务违约死亡（v1.2 新增，冻结）

### 7.1 口径声明（**必须原样出现在界面上**）

游戏**没有**市民逐笔交易记录，也**没有**逐市民的爆仓记录。因此判定是
**"聚合侧确认真实爆仓发生过" + "用代理模型挑出承担后果的市民"** 的组合：

```
聚合侧（真实数据）  主模组 ExchangeStore.LiquidationCount / LiquidationLoss / LastLiquidationDay
                    任一不可读、或从未爆仓、或亏损低于下限 ⇒ ready=false ⇒ 整条链不触发
归因侧（代理模型）  把全市场累计爆仓亏损按「归一化投机度 × 归一化财产规模」分摊给
                    已有投机判决记录里的市民 → 归因亏损 d_i
                    债务比 r_i = d_i / 家庭财产 × 100%（财产 ≤ 0 时视为 100%）
候选 → 写入        r_i ≥ 阈值%、嫌疑度 ≥ 40、且不在幂等键里 ⇒
                    写 HealthProblem{Dead|RequireTransport}（= 10）→ 由游戏自身处理死亡
```

**任何一侧缺数据都不触发。** 界面上必须如实标注"这是代理模型"。

### 7.2 设置项（`Setting`，**默认全部关闭**）

| 设置 | 默认值 | 语义 |
|---|---|---|
| `EnableDebtDeath` | **false** | 总开关「因债务破产导致死亡」 |
| `DebtDeathThresholdPercent` | **100**（%） | 归因亏损 / 家庭财产 ≥ 该值（1000 = 要亏十倍财产） |
| `DebtDeathDailyLimit` | **3**（人/天） | 每天最多处理几人；0 = 不处理任何人；硬上限 50 |
| `DebtDeathMinLoss` | **0** | 归因亏损下限（金额），低于它不处理 |

### 7.3 死亡入口（**游戏自身的链路，绝不删实体**）

* 只写 **一个**组件：`Game.Citizens.HealthProblem`，
  `m_Flags = Dead(2) | RequireTransport(8) = 10`
  （与游戏自己在 `AddHealthProblemSystem/FindCitizensInBuildingJob IL_00B3-00BD` 的 `or 10` 逐位一致），
  `m_Event = Entity.Null`、`m_HealthcareRequest = Entity.Null`，用游戏自己的构造器
  `HealthProblem(Entity, HealthProblemFlags)`。
* 消费方 = 游戏自己的 `Game.Simulation.HealthProblemSystem/HealthProblemJob`：
  建 `HealthcareRequest`（灵车请求）、`AddJournalData`（死亡日志）、写 `StatisticsEventQueue`（死亡统计）、
  重置行程、刷新图标。**尸体/灵车/人口曲线全部由游戏负责，子项目不删除任何实体。**
* **时序无关**：`HealthProblem` 是**持久组件**，按 `UpdateFrame` 分桶调度，
  因此不存在"写入时机不对就被游戏忽略"的竞态（与监狱押送那种一次性抵达状态不同）。
* **前置条件差异（对玩家很重要）**：
  * **自然死亡**走 `DeathCheckSystem`，它在 `OnUpdate IL_001B-001D` 先检查
    `HasEnabledComponent<HealthcareParameterData>(HealthcareServicePrefab)`，
    **城市未启用医疗服务时整条自然死亡链直接 return（不跑）**；
  * **本功能**走的 `HealthProblemSystem` 查询是
    `Citizen + UpdateFrame + ReadWrite<HealthProblem>`（排除 `Deleted`/`Temp`），
    **没有这条前置要求** —— 只要写了组件，游戏就会处理。

### 7.4 幂等与限流

* `DebtDeathState.Processed` 是**幂等键**（同一市民只处理一次；上限 2000，超出丢最旧一半）；
* `DeathsToday` 每游戏日滚动清零，`DeathsTotal` 只增；
* **候选人实体不存在（已迁出/已删除）⇒ 安全跳过，但仍记入幂等键**，避免天天重试白耗上限；
* **先写死亡组件、写成功之后才登记公示名单**（顺序反了会"白死"）。

### 7.5 公示名单（复用 §3 的既有结构）

`ConvictionRecord` / `LawConvictionView` **追加**三个字段（既有字段一律未改）：

| 字段 | 类型 | 语义 |
|---|---|---|
| `cause` | string | 事由：空串 = 投机倒把；`"债务违约"` = 因债务破产死亡 |
| `debtAmount` | number | 归因亏损 / 债务金额（仅死亡记录非 0） |
| `deceased` | bool | 是否已死亡 |

死亡记录：`jailDays = 0`、`released = true`（无释放对象，界面显示"已死亡"与死因）、
**不进 `ActiveSentences`**（不是囚犯，否则每天的在押对账会反复处理一个死人）。

### 7.6 快照新增字段（顶层 `law`）

```
debtDeathEnabled: boolean     // 总开关（默认 false）
debtDeathsToday: number       // 今天已处理人数
debtDeathsTotal: number       // 累计处理人数
liquidationReady: boolean     // 聚合侧是否可读（false ⇒ 界面显示「未连接」且执法不触发）
liquidationCount: number      // 累计爆仓次数（全市场聚合量）
liquidationLoss: number       // 累计爆仓亏损（全市场聚合量）
```

### 7.7 领域单测锁住的边界

触发/不触发边界（阈值、最小亏损、参与门槛、聚合侧四项缺失）、每天上限、跨天滚动、
**幂等**（重复标记/重复记录/重复挑选）、**候选人实体不存在 ⇒ 安全跳过**、
**关闭开关 ⇒ 零动作**（`SelectToday` 返回空）、排序稳定性、公示名单字段与"不进在押登记表"。

## 七之二、交易时段一键切换（v1.3 新增，冻结）

监管页「关键指标」里的 时段切换 一键切换「规定时段 ↔ 不限时段」。

* **唯一事实来源仍是主模组设置** Setting.EnableTradingHours。子项目只做转发：
  触发器 setTradingHours(enabled: boolean) → ExtensionStore.SetTradingHoursEnabled
  → 桥接 ExchangeBridge.TrySetTradingHoursEnabled
  → 主模组 ExchangeStore.SetTradingHoursEnabled(bool)（写设置 + ApplyAndSave + 立即生效）。
  因此子项目面板与主模组设置页**不可能不一致**。
* **主模组缺失降级**：桥接取不到该入口时 	radingSessionToggleAvailable = false，
  界面**隐藏按钮**并显示「需要主模组（未连接）」，**绝不崩溃、绝不显示错误的态**。
* 快照新增字段（顶层 egulator）：
  	radingSessionEnabled（开关当前态）、closeOnWeekends（周末开关，**与时段限制相互独立**）、
  	radingSessionToggleAvailable（是否可切换；false ⇒ 隐藏按钮）。
* 四种组合的文案由**主模组**生成后经 	radingSessionLabel 转发（不在两端各写一份）：
  按规则/周末休市、按规则/周末不休市、不限时段/周末仍休市、不限时段/周末也交易。
* **强平例外不变**：任何组合、任何切换下，休市期间爆仓强平照旧放行。

## 八、核对方式

`tools\verify-contract.cmd` 会核对 §1 的桥接 API、§3 的新字段与 §4 的触发器在两端的落地情况
（脚本会同步加入本节新增项）。交付前必须让它 **PASS**。
