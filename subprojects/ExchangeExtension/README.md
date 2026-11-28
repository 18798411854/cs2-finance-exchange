# ExchangeExtension —— 交易所关联子项目（金融监管 + 金融法规执法已落地）

> ## ⚠️ 源码位置警告（先读这一段）
>
> **本目录（`subprojects\ExchangeExtension\src\`）是一个独立子项目，产出独立程序集
> （`ExchangeExtension.dll`，命名空间 `ExchangeExtension.*`），它不进 `dist\FinanceExchange`。**
>
> **主模组实际使用的是仓库根目录的 `src\ExchangeExtension\`**（命名空间
> `FinanceExchange.ExchangeExtension.*`）—— 主模组的 `FinanceExchange.Mod.csproj` 用
> `<Compile Include="src\**\*.cs" />` 把它一起编进 `FinanceExchange.dll`，
> `src\Mod.cs` 里注册的也是 root 那份的系统与设置。
>
> **两份代码已经分叉**（`Game\ExchangeBridge.cs`：root 714 行 / 本目录 986 行；
> `Game\ExtensionRuntimeSystem.cs`：577 / 567；`Game\PlayerMoneyBridge.cs`：118 / 113。
> 其余文件只差命名空间前缀）。
> 因此**修改监管 / 法规逻辑时必须先确认改的是哪一份**：只改一边不会生效，
> 而且不会报错，只会**静默失效**。分叉证据与逐文件对照见
> `docs\SOURCE-DUPLICATION-NOTE.md`。
>
> **发布会是否需要合并这两份，尚未决定（当前明确：不合并）。**

> 这是一个与主项目「天际线金融交易所」（FinanceExchange）**关联**的 CS2 模组子项目。
> 当前已实现的完整功能：**金融监管（涨跌停 / 停牌 / 熔断 / 印花税 / 杠杆上限）、
> 政策发布与市场调控、通胀指数与资金回笼、本地公司上市审批、
> 金融法规与投机倒把执法（关监狱 / 没收财产入财政 / 公示名单）**，以及与主模组的反射桥接。
>
> 冻结契约见 `docs\REGULATION-CONTRACT.md` 与 `docs\FINANCIAL_LAW-CONTRACT.md`
> （字段名/方法名即公开契约），踩坑与约定见 `docs\PLAYBOOK.md`。

---

## 一、当前已验证的状态

| 项目 | 状态 |
|---|---|
| C# 编译 | ✅ 0 警告 0 错误（`ExchangeExtension.dll`） |
| 领域层单测 | ✅ **1400 项**断言全部通过（不加载游戏即可验证业务规则） |
| 契约交叉校验 | ✅ `tools\verify-contract.cmd` PASS（**13 个桥接项**（7 方法 + 6 属性）+ 66 个快照字段 + 21 个触发器逐条对齐） |
| cohtml 合规 | ✅ `tools\check-cohtml.cmd` PASS |
| 与主模组桥接 | ✅ 反射调用契约 §1 的 7 方法 + 6 属性，并按 §6 读取资金流/指数/标的/市场侧代理 |
| 落盘 | ✅ Newtonsoft + 每 tick 保存（避开 JsonUtility 与稀疏保存两个坑） |
| 公司扫描 | ✅ 每游戏日一次、限流采样、取不到名字时稳定降级 |
| 市民执法扫描 | ✅ 每游戏日一次、**轮转取样**、单次 ≤400 审查 / ≤20 判决 |
| 收监进监狱 | ✅ 补上游戏「抵达」时写的 `CurrentBuilding` + `Arrived`，由游戏自己写 `Occupant`；**有监狱且有空床位**才生效 |
| 设置页 | ✅ 中英双语 + 分组（启用 / 平滑系数 / 自动保存间隔 / 默认涨跌停 / IPO 门槛 / 判决后真的收监） |
| 界面 | ✅ 入口按钮「金融监管」+ 可 portal 到 body 的面板 + 错误边界 + 几何诊断日志 |

---

## 二、功能与规则

### 1. 金融监管（默认值可被政策与手动触发器覆盖）

| 机制 | 默认值 | 落地方式 |
|---|---|---|
| 涨跌停幅度 | **±10%**（本地上市公司由主模组按科创创业板 ±20% 挂牌） | `SetPriceLimitPercent` 全量下发 || 印花税 | **0.05% 双向** | `SetRegulatorStampDutyPercent` 全量下发 |
| 杠杆上限 | **20 倍** | `SetRegulatorLeverageCap` 全量下发 |
| 熔断 | 大盘当日跌幅达 **−5%** → 熔断至次日；政策可加宽/收紧该阈值（用游戏日模拟分钟档） | `SetMarketHalted` 执行，`IsMarketHalted` 只读回读对账 |
| 停牌 / 复牌 | 手动 + 监管决定 | `SuspendAsset` / `ResumeAsset` |
| 异常交易警示 | 单笔名义金额 > 市场深度 × 3（政策可收紧） | 计数进快照 |

* **涨跌停的撮合语义**（领域层单测覆盖）：涨停拒绝买入、允许卖出；跌停拒绝卖出、允许买入；
  行情演化被夹在 `[前收 × (1−limit), 前收 × (1+limit)]`。停牌期间买卖**都**被拒绝。
* **涨跌停的量纲（上架前核对过）**：`priceLimitPercent` 的单位是**百分数**
  （`10` = 10%，**不是** `0.10`）；默认 **10**、合法区间 **[0, 100]**，
  其中 **0 = 不限制**（界面另有该预设），**100 = 夹取上限**。
  政策 `widen_limit` 是**乘 2**、`tighten_limit` 是**乘 0.5**，同一政策不叠加。
  ⚠️ 因此**基准 50%（设置滑条上限）× 2 = 100%** 是合法结果 ——
  界面上看到 `100.00%` 属于"被上限夹住的有效值"，不是单位错乱。
  每分钟对账一次的诊断会打印来源：
  `Regulation params day=… effective.priceLimitPercent=… base=… setting.priceLimitPercent=… activePolicies=… max=100 default=10`
  （用它即可区分"玩家把基准调到 50 又被政策翻倍"与"误写了 100"）。
  单测已把 `10→20`、`50→100`、`80→100`（夹取）三种情况锁住。
* **熔断下发时机**：判定仍由子项目负责（不回读主模组改判），
  **状态变化时立即调用** `SetMarketHalted`，此外每 20 个 tick 对账重发一次
  （防止主模组中途重载后脱节）；下发失败时**不改动**已下发记录以便下一 tick 自动重试，
  本地熔断状态与快照字段都不清零。
* **政策叠加**：同一政策不可叠加，重复发布只刷新持续时间；到期**自动回滚**效果
  （实现上政策效果每个 tick 由生效清单重算，因此"移除条目"即等价于回滚，
  基础参数永远不被政策改写）。
* **冷却独立于生效清单**：政策到期后冷却仍然有效，防止立刻重复发布。

### 2. 政策目录（契约 §4 的 12 项）

`rrr_cut` 降准 · `rate_hike` 加息 · `stamp_cut` 下调印花税 · `stamp_hike` 上调印花税 ·
`widen_limit` 放宽涨跌停 · `tighten_limit` 收紧涨跌停 · `margin_tighten` 限制融资 ·
`margin_ease` 放宽融资 · `ipo_pause` 暂停 IPO · `ipo_resume` 恢复 IPO ·
`stabilization_fund` 平准基金入场 · `speculation_crackdown` 打击投机

每项含 id、中英文名、方向（loose/tight/neutral）、持续天数、冷却天数与一组**效果乘数**。

**主动发布**：界面触发 `issuePolicy`。
**自动发布**（监管按条件出手，每个游戏日最多一项）：

| 条件 | 自动出台 |
|---|---|
| 通胀指数 ≥ **220** | `stamp_hike`（治理通胀主力） |
| 通胀指数 ≥ **150**（且 < 220） | `rate_hike` |
| 通胀指数 ≤ **95** | `rrr_cut` |
| 指数当日跌幅 ≥ **7%** | `stabilization_fund`（平准基金入场，同时回笼资金） |

### 3. 通胀度量（**本模组自身注入资金**的口径，非游戏原生通胀）

> ⚠️ 界面必须如实标注这一点，避免误导。

```
injected = 主模组累计付给玩家的钱（行情盈亏结算 + 税率加成 + 市民服务费）
           —— 只累加**正向增量**，因为 RealizedPnl 是累计已实现盈亏、可能为负
drained  = 累计回笼（RegulatorCollectedTotal 的增量 + 政策回吐 + **法规罚没** LawDrain）
net      = injected − drained
base     = 城市月度预算收入（CityServiceBudgetSystem.GetTotalIncome()），保底取 1
index    = 100 × (1 + net / (base × 12))，夹在 [0, 500]
pressure = normalize(index, 100, 300) × 100
level    = <110 温和 / <150 偏高 / <220 严重 / 否则 恶性
```

三个数字在快照里**自洽**：`net = injected − drained`（单测断言）。
第一次采样只记基线，避免把"进入存档前的历史累计"整块当成新注入；
桥接丢失时**不清零**，只按已有口径重算指数。

### 4. 本地公司上市

* **数据来源（已用 Cecil 现场确认 Game.dll）**：
  * 规模代理 → `Game.Companies.WorkProvider.m_MaxWorkers`（员工容量）；
  * 实际员工数 → `Game.Companies.Employee` 动态缓冲区长度；
  * 行业 → 实体上的 `OfficeCompany` / `CommercialCompany` / `IndustrialCompany` /
    `ExtractorCompany` / `StorageCompany` / `TransportCompany` 等类型组件
    （这些正是 `Game.Prefabs.CompanyPrefab` 的 archetype 决定的，等价于区类型）；
  * 公司名 → `Game.UI.NameSystem.GetName(entity, false)`。其 IL 为
    `CompanyData.m_Brand` → `NameSystem.GetId(brand, true)` → 本地化 ID，
    再由 `Colossal.Localization.LocalizationManager.activeDictionary.TryGetValue` 翻成显示名。
* **真实公司名（股票名来源）**：CS2 的 `Formatted` 名用的是**具名占位符**，而且
  **`m_NameArgs` 是「占位符名 → 值」成对排列的**。实测样例：
  ```
  format = "{LAST_NAME}·{FIRST_NAME}"
  args   = [ "LAST_NAME", "皮尔森", "FIRST_NAME", "奥菲利亚" ]      // 偶数位是名字、奇数位是值
  ```
  所以必须**按名字查表**，不能按出现顺序（否则会拼成「奥菲利亚·皮尔森」）。
  而 .NET 的 `string.Format` 只认 `{0}`，对它一律抛
  *"Input string was not in a correct format"* —— 这正是过去每次公司扫描都刷
  `Formatted name skipped`、公司名一路回退成生成名、**股票名也就成了「本区第 N 家…企业」**的原因。
  现在改由纯函数 **`NameFormatRules`**（`src\Domain\NameFormatRules.cs`）做**三档降级**：
  1. 只有"全是位置型占位符"时才交给 .NET 的 `string.Format`（`{0}` 语法）；
  2. 否则自己解析：`{NAME}` / `{$NAME}` **按名字精确查表**（大小写不敏感），查不到再**按出现顺序**；
  3. 参数不足则**去掉占位符、清理多余空格**，给出可读文本。
  **只要格式串非空就一定返回非空文本**，因此**不会再因为格式化失败而回退成生成名**。
  链路：`LocalizationResolver` → `CompanyScanner` 的 `candidate.Name` → `ListingSystem` 的
  `candidate.Name` / `listed.Name` → `ExchangeBridge` 的 `nameZh`/`nameEn` → 主模组标的显示名。
* **取名诊断（三条，均节流）**：
  * 首次遇到 `Formatted` 名时打**一条**：
    `Formatted sample: format="…" placeholders=N args.Length=M | arg[0] raw="…" localized="…"`；
  * 解析出 `Formatted` 名时打 `Formatted name resolved: "<结果>" from format="…" pairs=True`，
    公司扫描侧再打 `Company name resolved: COMP000123 = 皮尔森·奥利维亚`；
  * **市民名**单独打 `Citizen name resolved: CIT001234 = 皮尔森·阿尔伯特`
    （**直接核对"姓·名"顺序就看这条**；原来的问题正是这条链路被拼成了 `FIRST_NAME·阿尔伯特`）。
* **旧存档里的错误姓名会自愈**：姓名是**判决那一刻**解析出来并存进存档的，
  所以早期版本（按出现顺序拼接）写下的 `FIRST_NAME·阿尔伯特` 不会因为升级模组而自动改掉。
  现在每个游戏日的在押对账会用**真名**覆盖一次
  （`FinancialLawRules.UpdateConvictionName` / `ExtensionStore.RefreshConvictName`，
  公示名单与在押登记表同步更新）；只有真的解析出名字时才覆盖，绝不会用降级名盖掉真名。
* **降级策略**：真名确实取不到时才退化为 `本区第 N 家<行业>企业`
  （N 为实体 Index，因此**同一家公司名字稳定**）；市民名取不到时退化为 `市民 #N`。
  **交易代码 `LCL1` 只作 symbol，绝不拿来当名字。**
  **直接链路**：`world.GetExistingSystemManaged<Game.UI.NameSystem>()` → `GetName(entity, false)`
  → `GameManager.instance.localizationManager.activeDictionary.TryGetValue`。
  （早期版本用 `Type.GetType("Game.UI.NameSystem")` 找类型，而它只搜索调用方程序集与 mscorlib，
  永远返回 null，日志里表现为 `getName=False nameType=False localize=False` —— 现已改为强类型直接调用，
  **市民名与公司名走同一条链路**；只有 `Name` 结构的三个 private 字段仍用 `typeof(...)` 反射读取。）
  所有调用都在 `try/catch` 内，**绝不抛异常进游戏循环**。
* **限流**：每个游戏日最多扫描一次；单次最多处理 400 家公司、最多解析 120 个名字。
* **门槛**：规模（员工容量）≥ **200**（设置项可调，默认 200）；
  申请进入**待审批队列**，审批通过后调用 `RegisterListedCompany` 注册，
  失败则留在待注册队列由运行时系统重试（主模组可能晚于本模组加载）。
  `companyId` 稳定（`COMP` + 实体序号），因此注册天然幂等。

### 5. 金融法规与投机倒把执法（契约 `docs\FINANCIAL_LAW-CONTRACT.md`）

> ⚠️ **诚实口径（界面必须如实标注）**：游戏**没有**"市民逐笔交易记录"，
> 因此投机嫌疑度是**基于可观测代理的模型**，不是真实的逐笔交易审计。

#### 5.1 法规条文目录（5 条，可单独开关；**逐字**冻结）

| articleId | 名称 | 判定重心（可观测代理） |
|---|---|---|
| `excessive_trading` | 禁止过度投机 | 市场成交量 × 家庭财产 |
| `excessive_leverage` | 禁止高杠杆投机 | 杠杆使用强度（**以市场波动率作代理**）× 家庭财产 |
| `market_manipulation` | 禁止操纵市场 | 异常交易警示 `alertCount` × 教育程度 |
| `hoarding` | 禁止囤积居奇 | 市民持仓集中度 × 家庭财产 |
| `insider_trading` | 禁止内幕交易 | 教育/财富**高于**社会均值 |

默认值（契约 §4）：法规**默认开启**、嫌疑阈值 **70**、基准刑期 **30 游戏日**、
没收比例 **100%**、5 条法规全部启用。

#### 5.2 嫌疑度模型与量纲

所有分量先归一化到 `0..1`，再按条文各自的权重线性加权，最后 `×100` 得到 `0..100`。
**每条条文的权重之和都恒等于 1**（单测会逐条校验），因此量纲稳定在 0..100。

| 分量 | 归一化区间 | 说明 |
|---|---|---|
| 财富分 | 家庭财产 **1000 → 1000 万**（log10 线性） | 用对数是因为财富跨好几个数量级，线性映射会让中产全挤在 0 附近 |
| 教育分 | 教育等级 **0 → 4** | 解码与游戏 `Citizen.GetEducationLevel()` 的 IL 一致 |
| 成交分 | 全市场成交量 **0 → 50000** | 所有标的 `AssetQuote.Volume` 之和 |
| 波动分 | 波动率 **0 → 0.5** | 所有标的 `AssetQuote.Volatility` 均值（**同时作为"杠杆使用强度"的代理**） |
| 集中分 | 最高单一标的占比 **0 → 100%** | 取自 `AssetQuote.CitizenSharePercent` 的最大值 |
| 警示分 | 异常交易警示 **0 → 20 次** | 监管侧累计 `alertCount` |
| 偏离分 | **高于**均值侧的对数财富偏离 + 教育偏离×0.25，累计 **0 → 2** | 只取单侧 |

条文本体（权重以具名常量写在 `FinancialLawRules` 里，可单测）：

```
excessive_trading    100 × (0.50·财富 + 0.50·成交)
excessive_leverage   100 × (0.45·财富 + 0.40·波动 + 0.15·成交)
market_manipulation  100 × (0.35·警示 + 0.30·成交 + 0.20·教育 + 0.15·集中)
hoarding             100 × (0.55·集中 + 0.25·财富 + 0.20·波动)
insider_trading      100 × (0.60·偏离 + 0.25·教育 + 0.15·财富)
```

**两条刻意保留的模型性质**（都有单测）：
* 全部代理为 0 → 每条条文都给出 **0 分**（否则最贫穷、未受教育的市民会被判"内幕交易"）；
* NaN / Infinity 一律当 0，绝不污染结果。

判定：在**所有启用条文**中取嫌疑度最高的一条，`嫌疑度 ≥ 阈值` 即判决；
并列时按目录顺序取靠前者（保证可复现）。

#### 5.3 判决与执行

* **刑期**（契约 §5.5 逐字）：`jailDays = round(基准刑期 × (0.5 + 嫌疑度 / 200))`，夹在 **[1, 720]**；
  基准刑期本身夹在 **[1, 360]**，720 是防御性上界（`Criminal.m_JailTime` 是 `UInt16`，上限 65535，不会溢出）。
* **没收金额** = `floor(家庭财产 × 没收比例%)`，**保底 0、不可为负**，也不会超过家庭财产本身。
* **关监狱的实际写入点**：`src\Game\SpeculationEnforcer.cs`
  → `TryConvict()`：`new Criminal(Entity.Null, Prisoner | Sentenced)` + `m_JailTime = 刑期`，
  然后 `EntityManager.AddComponentData(entity, criminal)`。
  **不走** `Game.Events.AddCriminal` 事件链路（那需要伪造 crime 事件实体）。
* **真的送进监狱（"监狱中囚犯人数"要上升）**——见 §5.4b。
* **没收的实际写入点**：同一个 `TryConvict()`：
  1. `Household.m_Resources -= 实际没收额` → `SetComponentData`（**真的扣市民的钱**）；
  2. 等额经 `PlayerMoneyBridge.ApplyDelta(...)` 加到城市实体 `CitySystem.City` 的 `PlayerMoney`；
  3. 金额（含沙盒模式下的金额）记进公示名单与累计值。
  `PlayerMoneyBridge` 的口径与主模组 `src\Game\PlayerMoneyBridge.cs` **逐行对齐**：
  金额是 `Int32`、小数部分用**累加余数**处理、`m_Unlimited`（沙盒无限资金）下
  `Add` 不改变余额 —— 因此**沙盒下只扣市民、不加财政，但照常记录金额**（契约 §5.4）。
* **罚没计入通胀「回笼」**：`FinancialLawState.LawDrain` 独立累计罚没回笼，
  并进 `snapshot.inflation.drained`（`REGULATION-CONTRACT §5`：`drained = 印花税 + 罚没 + 平准基金回吐`）。
  它和 `confiscatedTotal`（公示用的罚没总额）**语义不同、刻意分开**，只在**真的没收成功**时累加。
  只有 0 元没收的判决不影响 `drained`。

#### 5.3b 真的送进监狱（`Occupant` 口径，IL 级核对）

只有给市民加 `Criminal` 组件**不会**让玩家看到囚犯人数上升。逐条比对 Game.dll 后的结论：

| 事实 | 证据（IL） |
|---|---|
| 警察信息视图的"囚犯人数" = **监狱建筑实体上 `Occupant` 缓冲区的长度** | `PoliceInfoviewUISystem/PrisonJob`：结果槽 6 累加 `PrisonData.m_PrisonerCapacity`、槽 7 累加 `Occupant` 缓冲长度（`IL_00A9`/`IL_00E2`） |
| 全 Game.dll 里**唯一**向 `Occupant` 添加条目的是 `CitizenTravelPurposeSystem/ArriveJob` | `m_Occupants[arrive.m_Target].TryAddUniqueValue(new Occupant(citizen))`（`IL_0084-00B6`）。全库扫 `Occupant` + `Add/TryAdd/Insert` 只有这一处 |
| `Arrive.m_Target` 来自 **`CurrentBuilding.m_CurrentBuilding`**（不是行程目标） | `CitizenTravelPurposeSystem/CitizenArriveJob`：投递 `Arrive{ citizen, CurrentBuilding.m_CurrentBuilding, type }`（`IL_0121`、`IL_02B5`、`IL_0308`、`IL_04FE`…） |
| 分派按 `TravelPurpose.m_Purpose` 走一个 41 项的 switch | `IL_01B5`：`GoingToJail(18)→IL_044D`、**`GoingToPrison(19)→IL_04BE`**、`InJail(20)/InPrison(21)→IL_0603`（无操作） |
| **`GoingToPrison` 分支要求此刻 `CurrentBuilding` 已经是 `Prison`** | `IL_04BE-04E0`：`Prison` 不在 `CurrentBuilding` 上 → `IL_051C` 只移除 `TravelPurpose`，**什么都不发生**；满足才 `Purpose=InPrison(21)` + 投递 `Occupant`（`IL_04E2-0512`） |
| 这个检查是**实例组件直查**，不经 `PrefabRef` | `CitizenArriveJob::m_PrisonData` 的完整类型是 `ComponentLookup<Game.Buildings.Prison>`（**不是** `Game.Prefabs.PrisonData`）；`m_PoliceStationData` 同样是 `Game.Buildings.PoliceStation`。即"这人现在所在的楼是不是监狱"，与 `PrefabRef` 无关 |
| `CurrentBuilding` 为空的判断是**数组长度**，等于"组件存在" | `IL_04BE`：`NativeArray<CurrentBuilding>::get_Length() == 0`；`m_CurrentBuildingType` 是非可选 `ComponentTypeHandle`，所以有该组件的实体一定不为 0 |
| 投递的 `Arrive.m_Type` 是 **1 = `Occupant`** | `IL_050C: ldc.i4.1` → `new Arrive(citizen, CurrentBuilding, type)`；`ArriveJob` 的 switch 第 **2 个**分支（case index **1**）才写 `Occupant`（`IL_0084-00B6`）。枚举：`Patient=0, Occupant=1, Resident=2, Worker=3, WakeUp=4` |
| `Arrived` 是**闸门**：未置位的人根本不会走到 switch | `CitizenArriveJob`：`V_6 = IsComponentEnabled<Arrived>(i)`（`IL_004A-0058`）→ `IL_0194: if (!V_6) goto 0603`；走到 switch 前还会 **把 `Arrived` 关掉**（`IL_019B-01A5`） |
| **没有任何代码把 `CurrentBuilding` 写成监狱** | 全库 `stfld CurrentBuilding::m_CurrentBuilding` / `SetComponent` / `AddComponent` 只有 16 处：出生/生成/找工作/找学校/卡住回住宅/宠物/离开城市。`TripNeededSystem/CitizenJob` 的"抵达落位"（`IL_11CD-11FB`）只对 `GoingHome(3)`/`MovingAway(8)` 生效（其余用途 `V_98` 保持 `Entity.Null`），另一处 `IL_110E` 只对"离开城市"生效 |

**结论：只写 `TripNeeded{GoingToPrison}` 走不到 `Occupant`** —— 实测日志 `escorted == convicted`
但人数不涨，正是这条（`Arrived` 处理时 `CurrentBuilding` 还不是监狱，于是只被移除了 `TravelPurpose`）。

因此本模组补上**游戏自己在"抵达"那一步会写的两个组件**
（`TripNeededSystem/CitizenJob` 的 `IL_1115 / IL_1124` 就是这么写的）：

```
CurrentBuilding.m_CurrentBuilding = <监狱建筑>      // 游戏语义上的"人在监狱里"
TravelPurpose   .m_Purpose        = GoingToPrison(19)
Arrived（可启用组件）              = true            // 触发 CitizenArriveJob 处理这次"抵达"
- 移除该市民身上还在路上的 TripNeeded{GoingToPrison}
```

之后**仍然由游戏自己的** `CitizenArriveJob`（`GoingToPrison` 分支）
把用途改成 `InPrison(21)` 并投递 `Arrive{..., Occupant}`，再由 `ArriveJob`
把市民写进监狱的 `Occupant` ——
**我们绝不自己往 `Occupant` 里塞人，也不自己写 `InPrison(21)`**（那会绕过游戏的簿记）。

> **判读要点（重要）**：`CitizenArriveJob` 一旦处理过这次"抵达"，**一定**会把 `Arrived` 关掉，
> 并且要么把 purpose 改成 `InPrison(21)`、要么（失败时）移除 `TravelPurpose`。
> 所以第二天在诊断里看到 `before[... arrived=True purpose=GoingToPrison(19)]`
> ⇒ **游戏根本没有处理这个人**（问题在查询/调度）；看到 `arrived=False`
> 才说明游戏处理过、并且走了 `IL_051C` 的失败分支。

* **写入点**：`SpeculationEnforcer.TryImprison()`（判决时，`TryConvict` 内）与
  `EnforceCustody()`（每个游戏日的幂等补齐）。
* **选址**：`SpeculationEnforcer.PickPrison()` 按**与 PrisonJob 相同的口径**选第一所
  "容量 > 当前 `Occupant` 长度"、且**未停用**（`BuildingOption.Inactive`）的监狱；
  判定用纯函数 `FinancialLawRules.SelectPrisonWithSpace`（可单测）。
* **幂等**：`FinancialLawRules.NeedsArrivalFinalization` —— `CurrentBuilding` 已经是该监狱
  **且**已经是它的占用者时才跳过。
* **⚠️ 监狱人数取决于有没有监狱建筑与空床位**：
  **没有监狱、或全部满员时不做收监**，被判者只带罪犯标记
  （职业栏显示罪犯、幸福感下降、出行受限**仍然生效**），公示名单照常记录，只写一条节流日志。
  想要"看得见的效果"，请先建监狱。
* **设置开关**：设置页的 **「判决后真的收监」**（`Setting.EnablePrisonImprisonment`，**默认开启**）。
  关掉后只加 `Criminal` 组件，不写这两个组件，监狱人口不变。
* **局限（如实标注）**：这一步是"登记为已抵达"，**不会让他真的从家里走到监狱**
  （游戏自身的抵达落位对 `GoingToPrison` 不生效，见上表最后一行）。
  玩家看到的是监狱人数即时 +1。若将来要做"先走路再落位"，可以
  `FinancialLawRules.NeedsPrisonEscort` / `kPrisonTripPriority` 为入口补一条 `TripNeeded`。

##### 在押诊断日志（排查用）

每个游戏日对在押名单最多输出 **8 行**（`SpeculationEnforcer.kCustodyDiagnosticsPerDay`）：

```
Law custody day=741891 id=CIT001234 before[flags=Prisoner, Sentenced(66) jail=23 purpose=GoingToPrison(19)
  cb=389154:1 occupant=False arrived=True trips=0 target=none] native=True direct=False
  after[flags=Prisoner, Sentenced(66) jail=23 purpose=GoingToPrison(19) cb=389154:1 occupant=False arrived=True trips=0 target=none]

Law prison day=741891 [0] ent=389154:1 prisonComp=True directPrisonData=False prefab=222:1
  prefabPrisonData=True cap=200 occ=12 inactive=False picked=True
```

| 字段 | 含义 |
|---|---|
| `before[...]` | **我们介入之前**的状态（这是判断"游戏有没有处理过"的关键，见上面的判读要点） |
| `native=True/False` | 主机制（补 `CurrentBuilding`+`TravelPurpose`+`Arrived`）本次是否真的写了 |
| `direct=True/False` | 兜底"直接落位"本次是否真的写了（默认关，应为 False） |
| `after[...]` | 我们写完之后的状态 |
| `flags(位值)` / `jail` | `Criminal.m_Flags` / `m_JailTime`（每天对齐回剩余刑期） |
| `purpose` | `TravelPurpose.m_Purpose`：`GoingToPrison(19)` → 被游戏处理后变 `InPrison(21)` |
| `cb` | `CurrentBuilding.m_CurrentBuilding`（`idx:ver`） |
| `occupant` | **是否已在被选中监狱的 `Occupant` 里 —— `True` 才代表"监狱人数 +1"** |
| `arrived` | `Arrived` 是否置位（未置位时 `CitizenArriveJob` 直接跳过） |
| `trips` / `target` | `TripNeeded` 缓冲长度 / `Common.Target.m_Target` |
| `prison[N]` | 候选监狱结构（每天最多 4 所）：`prisonComp`=`Game.Buildings.Prison` 在实例上、`directPrisonData`=`Game.Prefabs.PrisonData` 是否在实例上（正常应为 False，它只在 prefab 上）、`prefab`/`prefabPrisonData`、`cap`/`occ`（容量/当前占用）、`inactive`、`picked`（本日是否被选中） |

另有一行**日内探针**（`ExtensionRuntimeSystem` 每 tick 调用、自身节流：每 8 个 tick 最多 1 行，
整个会话 24 行），用于在**同一个游戏日内**观察游戏有没有处理我们的"抵达"写入：

```
Law probe day=741894 tick=5931552 id=CIT049447 anyPrisonOccupant=False holding=none
  [flags=Prisoner, Sentenced(66) jail=26 purpose=GoingToPrison(19) cb=419158:1 occupant=False arrived=True trips=0 target=none]
```

判读：若 `anyPrisonOccupant` 一直为 `False` 且 `arrived` 一直为 `True`
⇒ 游戏**始终没有处理**这名市民（问题在调度/查询，不在 `IL_04C7`）。

> **已修的一个诊断 bug**：`Law prison` 之前一行都没输出，是因为 `LogPrisonCandidates`
> 被放在 `prisons.Dispose()` **之后**调用（`NativeArray` 释放后不能再读）。现在已移到 Dispose 之前。

#### 5.4 执法节奏与排除条件（契约 §5）

* **每游戏日一次**例行执法；**专项打击**（`launchCrackdown`）在下一个 tick 立即执行一次。
* **限流**：单次最多**审查 400 名**市民、最多**判决 20 人**；
  大地图上市民数远超 400，因此用持久化的 `ScanCursor` **轮转取样**
  （滚动整个市民集合），否则永远只审到同一批人。
* **排除**：游客 / 通勤者（`CitizenFlags.Tourist` / `Commuter`）、
  `ValidCitizen` 未置位、**已在押**（查询层直接 `Exclude<Criminal>`）、
  儿童（两个 `AgeBit*` 都未置位）。
* 扫描 / 组件读写 / 姓名解析全部 `try/catch`，**绝不把异常抛进游戏循环**。

#### 5.5 ⚠️ 刑期由**子项目自己**排期（重要）

`CriminalSystem` 的查询只要求 `Citizen + UpdateFrame + Criminal`，游戏自身的刑期处理依赖
`CurrentBuilding` / `TravelPurpose` 等上下文；而我们的用法（`m_Event = Entity.Null`）
并不保证走到游戏的每一条分支。因此**刑期的权威排期在子项目**：

* 市民**确实**被游戏当成囚犯（身份显示、幸福感扣减、出行限制、警察关注都生效）；
* 本模组自己按 `sentenceEndDay = 判决日 + 刑期` 释放，**不依赖**游戏是否递减了 `m_JailTime`；
* 每日对账会把 `m_JailTime` **重新对齐到剩余天数**，防止被任何路径提前放走。

本模组的做法（`SpeculationEnforcer`）：

1. 判决时记录 `sentenceEndDay = 判决日 + 刑期`；
2. **每个游戏日**检查在押登记表，`dayIndex ≥ sentenceEndDay` 即**自动释放**：
   去掉"前往监狱"的出行需求 → 清理已不该占用的监狱床位 → `RemoveComponent<Criminal>()`
   → 标记 `released = true`；
3. 界面的「释放」按钮（`releaseConvict`）**走同一条释放路径**：只入队，
   由模拟线程在下一个 tick 统一执行（结构性改动留在模拟线程）；
4. 实体已不存在 → **只标记录**（契约 §4）；
5. 释放后**不会在同一轮执法里被重新抓走**（tick 内顺序是"先执法 → 后释放 → 再对账"），
   之后重新判定用的是**当时的嫌疑度**（不复用旧记录）；
6. **每日在押对账**（`EnforceCustody`）：实体没了 → 标记已释放；
   `Criminal` 被别的系统清掉 → 补回来并把 `m_JailTime` 对齐到剩余天数；
   押送需求丢了 → 重新写一条（幂等）；
7. **释放流程与法规/模组开关无关**：即使玩家关掉法规或整个模组，刑满释放也照常运行，
   否则在押市民会永久卡在监狱里。

> **清理 vs 新增**：`Occupant` 的**新增**永远由游戏自己的抵达逻辑负责（我们不碰）；
> 只在**释放**时移除那一条已经不该再占用的记录 —— 游戏自身的 `CriminalJob`
> 在监狱停用时也是同样的移除写法（`IL_0165`），否则囚犯人数会只增不减。

> **两套账**：`FinancialLawState.Convictions` 是**公示名单**（倒序、最多 200 条，
> `clearConvictions` 清的就是它）；`FinancialLawState.ActiveSentences` 是**在押登记表**
> （刑期生命周期的权威来源）。分开的原因：契约要求"清空公示名单不影响在押状态" ——
> 如果只有一份名单，清空之后就再也找不到那些囚犯去释放了。

#### 5.6 ★ 已知限制：`citizenId` 的稳定性

`citizenId` 按契约由**实体 Index** 派生（`CIT` + 6 位序号，形如 `CIT001234`），
同一局内绝对稳定、可反解回 Index（单测覆盖）。
但**跨存档**时游戏可能重新分配实体 Index；此时在押对账会把找不到对应囚犯的记录标记为已释放
（宁可漏记，也不留下"永远不会被释放的囚犯"）。

---

## 三、目录结构

```
subprojects\ExchangeExtension\
├── ExchangeExtension.Mod.csproj   工程文件（游戏程序集引用集与主模组一致）
├── build-csharp.cmd / build-ui.cmd / build-all.cmd
├── src\
│   ├── Mod.cs                     模组入口（IMod）
│   ├── Settings\Setting.cs        设置页 + 中英语言包
│   ├── Domain\                    纯 C#，不依赖游戏程序集 → 可单测
│   │   ├── ExtensionState.cs      存档状态 + 合并后的界面快照（含契约 §2 字段）
│   │   ├── ExtensionRules.cs      通用数值规则（Clamp / Normalize / 平滑 …）
│   │   ├── ExtensionStore.cs      状态仓库（游戏层写、UI 层读，全程加锁）
│   │   ├── RegulationState.cs     监管状态：参数 / 停牌 / 政策 / 冷却 / 通胀 / 上市
│   │   ├── RegulationRules.cs     涨跌停·熔断判定 + 通胀口径 + 政策效果叠加（纯函数）
│   │   ├── RegulationEngine.cs    政策发布/叠加/到期、熔断、自动发布、通胀采样
│   │   ├── PolicyCatalog.cs       契约 §4 的 12 项政策目录
│   │   ├── ListingSystem.cs       公司登记表 / 门槛判定 / 审批队列 / 已上市清单
│   │   ├── FinancialLaw.cs        法规目录 + 条文开关 + 判决记录 + 公示名单/在押登记表
│   │   ├── FinancialLawRules.cs   嫌疑度模型（具名权重常量）+ 判决 / 没收 / 释放规则
│   │   ├── RegulationSnapshot.cs  契约 §2/§3 的界面快照类型（逐字字段名）
│   │   └── ModDiagnostics.cs      可插拔日志出口
│   ├── Game\
│   │   ├── ExtensionRuntimeSystem.cs   采集 → 计算 → 下发 → 落盘（每 tick）
│   │   ├── ExchangeBridge.cs           **与主模组的反射桥接**（契约 §1 + §6）
│   │   ├── CompanyScanner.cs           公司扫描（每游戏日一次，限流 + 降级）
│   │   ├── SpeculationEnforcer.cs      市民执法：扫描 / 关监狱 / 没收 / 刑期生命周期
│   │   ├── PlayerMoneyBridge.cs        财政写入（口径与主模组逐行对齐，含沙盒语义）
│   │   ├── LocalizationResolver.cs     市民名与公司名解析（**直接链路** + 优雅降级）
│   │   └── ExtensionPersistence.cs     Newtonsoft 落盘
│   └── UI\
│       ├── ExtensionUISystem.cs        ValueBinding + 21 个 RawTriggerBinding
│       └── ExtensionSnapshotWriter.cs  冻结的 JSON 契约（契约 §2/§3 逐字）
├── ui\                            React 界面（webpack，另有开发者维护）
├── tests\                         领域层单测（csc.exe，秒级）
├── tools\                         安装 / 契约校验（verify-contract.cmd）
├── docs\PLAYBOOK.md               **CS2 模组开发手册（踩坑与约定，强烈建议先读）**
└── dist\ExchangeExtension\        构建产物
```

> **新增领域文件必须同步加进 `tests\run-domain-tests.cmd` 的编译列表**，
> 否则单测会静默编译一个过期的子集。

---

## 四、快速开始

```cmd
REM 1) 首次：把依赖指向主模组的 ui\node_modules（免下载，需要主模组已构建过 UI）
tools\link-shared-node-modules.cmd

REM 2) 构建
build-all.cmd

REM 3) 领域层单测（秒级，不需要启动游戏）
tests\run-domain-tests.cmd

REM 4) 契约交叉校验（桥接成员 + 快照字段 vs 界面 types.ts）
tools\verify-contract.cmd

REM 5) 装进游戏（会备份 playset_config.json）
tools\install-to-cs2.cmd
```

> **重启游戏请用安全流程**（先确认没有正在进行的存档 → `CloseMainWindow()` 优雅退出 → 超时才强制结束）。
> 直接 `Stop-Process -Force` 会打断自动存档，留下半截 `.cok`，
> 之后每次启动都会报"数据包受损"。详见 `docs\PLAYBOOK.md` 第八节。

---

## 4.9 因债务违约死亡（契约 §7，v1.2）

**默认关闭**（`Setting.EnableDebtDeath = false`）。开启后走的是**游戏自身的死亡流程**，
子项目**只写一个组件、绝不删除实体**。

### 4.9.1 IL 证据（死亡链路）

| 类型 | 证据 |
|---|---|
| `Game.Citizens.HealthProblemFlags` | `None=0 Sick=1 **Dead=2** Injured=4 **RequireTransport=8** InDanger=16 Trapped=32 NoHealthcare=64` |
| `Game.Citizens.HealthProblem` | 字段 `Entity m_Event; Entity m_HealthcareRequest; HealthProblemFlags m_Flags; Byte m_Timer;`，构造器 `HealthProblem(Entity, HealthProblemFlags)`，有 `Serialize/Deserialize`（**进存档**） |
| `Game.Simulation.HealthProblemSystem::OnCreate IL_005D-00A4` | 查询 = `ReadOnly<Citizen>() + ReadOnly<UpdateFrame>() + ReadWrite<HealthProblem>()`，`Exclude<Deleted>() + Exclude<Temp>()` ⇒ **除组件本身外没有前置要求** |
| `Game.Simulation.HealthProblemSystem/HealthProblemJob::Execute` | `IL_0111` 读 `m_Flags`；`IL_0132/0140` 康复分支 `RemoveComponent<HealthProblem>/<TravelPurpose>`；`IL_0160 ldc.i4.2`（Dead）**死亡分支**；`IL_029E stfld m_Timer`；`IL_02CF AddJournalData`（**游戏死亡日志**）；`IL_0306 m_StatisticsEventQueue`（**死亡统计**）；字段 `m_HealthcareRequestArchetype`（**灵车请求**）、`m_HearseData` / `m_AmbulanceData` / `m_DeathcareFacilityData` / `m_IconCommandBuffer` |
| `Game.Events.AddHealthProblemSystem/FindCitizensInBuildingJob::Execute IL_00B3-00BD` | 游戏自己的致死写法：`ldflda AddHealthProblem::m_Flags; ldind.u1; ldc.i4.s 10; or; stind.i1` ⇒ **`Dead|RequireTransport` = 10 就是官方"待收尸"组合** |
| `Game.Simulation.DeathCheckSystem::OnUpdate IL_001B-001D` | 自然死亡链：`HasEnabledComponent<HealthcareParameterData>(m_HealthcareServicePrefab)` 为 false 就 **直接 return**；随后 `SimulationUtils.GetUpdateFrame(frameIndex, kUpdatesPerDay, 16)` 分桶调度 `DeathCheckJob`（内部同样 `ldc.i4.2` = Dead） |
| `Game.Events.AddHealthProblemSystem::OnCreate IL_005D-00A4` | 事件路径的查询要求 `Event + AddHealthProblem + Ignite + Destroy`，且从 `Ignite::m_Target` / `Destroy::m_Object` 取建筑 ⇒ **复用它必须让楼着火/被摧毁，已排除** |

### 4.9.2 组合判定链（聚合 → 归因 → 候选 → 写入）

1. **聚合侧（真实数据）**：`ExchangeBridge.TryReadLiquidationStats` 反射读取主模组的
   `LiquidationCount / LiquidationLoss / LastLiquidationDay`；**任一读不到 ⇒ `ready=false` ⇒ 直接返回**。
2. **归因侧（代理模型）**：把全市场累计爆仓亏损按 `归一化投机度 × 归一化财产规模`
   分摊给**已有投机判决记录**里的市民 ⇒ 归因亏损 `d_i`、债务比 `r_i = d_i / 家庭财产 × 100%`。
3. **候选 → 写入**：`r_i ≥ 阈值%`、嫌疑度 `≥ 40`、不在幂等键里 ⇒ 按每天上限挑出，
   写 `HealthProblem{Dead|RequireTransport}`（= 10）⇒ 游戏接管；**写成功后才登记公示名单**。

### 4.9.3 与自然死亡的前置条件差异（对玩家很重要）

* **自然死亡**（`DeathCheckSystem`）：城市**未启用医疗服务**时整条链 **return，不跑**。
* **本功能**（`HealthProblemSystem`）：查询只要求 `Citizen + UpdateFrame + HealthProblem`，
  **没有这条前置要求** —— 只要组件被写上，游戏一定会处理。

### 4.9.4 诊断日志

每次成功都会打一行（含归因与聚合两侧的数字，便于核对代理模型是否合理）：

```
Debt death day=812 id=CIT049447 name=皮尔森·阿尔伯特 attributedLoss=52310.5
  household=40000 ratio=130.8% suspicion=88.2 aggregate[liquidations=7 loss=214500 lastDay=810]
```

爆仓统计不可用时只提示一次：
`Debt death: liquidation statistics unavailable -> enforcement stays off`。

---

## 4.10 交易时段（契约 §八）

交易时段的**闸门在主模组**（`FinanceExchange.Domain.ExchangeStore` + `TradingSessionRules`），
子项目只做**快照同步与状态展示**：监管面板「关键指标」显示
`交易时段`（如 `交易中（至 11:30）` / `周末休市（周一 09:15 开盘）`）与 `下一次开盘`。

* 四层闸门顺序：**熔断 → 停牌 → 交易时段 → 涨跌停**，任一层拒绝即返回该层原因；
  **爆仓强平（`FillAction.Liquidation`）绕过全部四层**（与熔断/停牌的既有例外一致）。
* 快照新增字段（顶层 `regulator`）：`tradingSessionState`（0=不限时段 1=交易中 2=午间休市
  3=已收盘 4=周末休市 5=尚未开盘）、`tradingSessionLabel`、`tradingSessionNextOpen`；
  未连接主模组时为 0 / 空串（界面显示「不限时段」，不会误报休市）。
* **星期口径（如实标注，非游戏原生概念）**：由游戏日历映射导出
  （`GetCurrentDateTime().DayOfWeek`），游戏**不模拟"星期"这一社会概念**，周期固定 7 天，
  **与现实日历、节假日无关**；且 `CreateDateTime` 的 `AddYears` **闰年进位会让某年"第 1 天"的星期偏移** ——
  确定性行为，不是 bug。
* 时钟一律取自 `TimeSystem.GetCurrentDateTime()`（分钟精度）；
  **不得**用 `GetTimeOfDay()` 当小时（它返回累计天数）。

---

## 五、需求落地时改哪里

| 要加的东西 | 改哪里 |
|---|---|
| 新的监管规则 / 判定 | `src\Domain\RegulationRules.cs`（纯函数，写完立刻能在单测里验证） |
| 新的政策 | `src\Domain\PolicyCatalog.cs`（只加定义，引擎按效果乘数自动处理） |
| 新的状态字段 | `src\Domain\RegulationState.cs` + `ExtensionStore` 的入口方法 |
| 采集游戏数据（统计量、Entity 查询） | `src\Game\ExtensionRuntimeSystem.cs` / `CompanyScanner.cs` |
| 读取主模组的新数据 | `src\Game\ExchangeBridge.cs`（只依赖对方 **public static 成员/字段名**） |
| 界面要显示的新字段 | `ExtensionSnapshotWriter.cs`（C#）**与** `ui\src\extension\types.ts`（TS）**必须同时改** |
| 新的界面交互 | `ui\src\extension\ExtensionPanel.tsx`；触发按钮走 `bindings.ts` 的 `trigger(...)` |
| 新的设置项 | `src\Settings\Setting.cs`（属性 + 中英文案 + `SetDefaults`） |
| 新样式 | `ui\src\extension\styles.css` —— **务必先看文件头部的 cohtml 禁用清单** |
| 新的法规条文 | `src\Domain\FinancialLaw.cs`（目录）+ `FinancialLawRules.SuspicionOf` / `TotalWeight`（权重必须和为 1） |
| 执法节奏 / 排除条件 / 组件写入 | `src\Game\SpeculationEnforcer.cs` |

---

## 六、如果要改模组名

骨架用了占位名 `ExchangeExtension`（显示名「交易所扩展」）。改名需要同步这些地方：

1. 目录名 `subprojects\ExchangeExtension\`
2. `ExchangeExtension.Mod.csproj` 的 `AssemblyName` / `RootNamespace` / `OutputPath` / 文件名
3. C# 命名空间与 `using`（全局替换 `ExchangeExtension`）
4. `ui\mod.json` 的 `id`（**同时是 UI 模块 ID 与 binding group**）
5. `ui\src\extension\bindings.ts` 与 `src\UI\ExtensionUISystem.cs` 里的 group 字符串
6. `tools\install-to-cs2.ps1` 的 `$Mods` 默认值
7. 界面文案与 `README` / `PLAYBOOK` 中的名称

---

## 七、待办

- [ ] 在游戏内实测（日志 + 几何诊断双证据）：公司扫描命中率、政策效果的实际手感
- [ ] 与主模组联动验证熔断期间的全市场拒单文案
- [ ] **法规执法游戏内实测**：判决人数、`Mod.log` 里的 `Law sweep day=… escorted=… prisons=…`、
      以及**警察信息视图的囚犯人数是否真的上升**（前提：城市里至少有一所监狱且有空床位）
- [ ] 实测"押送失败"的降级路径：没有监狱时只记节流日志、囚犯人数不变
- [ ] 法规执法对存档体积的影响（在押登记表上界约 20 人/日 × 720 日）
- [ ] 补充 CS1 对照说明（如涉及）
---

## 4.11 货币标识（契约 §十三 v1.7）

**单一事实来源**：src\Domain\MoneyFormat.cs 的 MoneyFormat.Symbol = "$"
（界面侧镜像 ui\src\extension\format.ts 的 CURRENCY_SYMBOL，由 erify-contract **强制校验两侧一致**）。

* 格式：\,234.56（**前缀、无空格**）；负数 -\,234.56；带方向 +\,234.56 / -\,234.56。
  千分位与两位小数口径**不变**（手写分组，不依赖区域设置）。
* 覆盖：监管页（累计税收、已上市价）、政策页、通胀页（累计流入/回笼）、上市审批页（建议发行价、当前价）、
  法规页（累计没收、公示名单的债务/没收金额）＋ **C# 侧金额日志**（判决没收、债务违约死亡、爆仓统计）。
* **没有做全局字符串替换**：Cr 是常见词根（Criminal 54 处 / Crackdown 43 处 / Create 26 处 /
  scroll 20 处，全部保持原样），只收敛金额格式化链路；grep 证据显示**不存在**把 Cr 当货币前缀的写法。
* ⚠️ 术语澄清：历史上**根本没有** Cr 货币前缀（界面是把金额渲染成裸数字）；本项是**引入**统一前缀，
  不是"替换旧前缀"。