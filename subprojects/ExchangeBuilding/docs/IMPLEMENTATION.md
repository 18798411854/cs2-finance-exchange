# 交易所建筑（交易中心）实现说明

> 产品代码。**不修改主模组源码**：两条效果通过反射读写 `FinanceExchange.Setting` 的公开属性 +
> 调用它公开的 `ExchangeStore.SetCityBankSettings(...)`。
> 界面由别处实现 —— 本文末尾给出**快照字段清单**。

---

## 一、做了什么

| 能力 | 实现方式 | 依据 |
|---|---|---|
| **变体建筑**（零美术） | `PrefabSystem.DuplicatePrefab(模板, "ExchangeTradingCenter")`，固定名**永不改名** | 探针两轮实测 |
| **几何正确** | **显式写** `BuildingData`（占地）+ `ObjectGeometryData`（尺寸/包围盒） | 探针第二轮证明：`CopyEntities` 拷了也不生效，只有显式写入有效 |
| **等级 0–5** | 交易所等级（`ExchangeStore.BuildSnapshot().Account.ExchangeLevel`）→ `LevelFor()` 映射 | 主模组 `ExchangeStore.cs:1916` |
| **两条效果** | 手续费折扣 `3%×等级`、授信加成 `10%×等级`，写回主模组设置 | 见 §三 |
| **每城一个** | **A**：已有 ≥1 座 ⇒ prefab 启用 `Locked` 遮蔽菜单；**B**：多座 ⇒ 发 `Destroy` 事件拆多余、**保留最早一座** | `Locked` 可加可切（探针④）；`Destroy` 走游戏自身摧毁管线 |
| **存档安全** | 建筑本身是游戏存档里的实体；本模组只额外存"改过主模组设置的基线"（按城市名分文件） | `PrefabID` 稳定性见 `docs/FEASIBILITY.md §八` |
| **读档后重建** | `OnLoad` 后由运行时系统幂等 `Ensure()`：先按名字找已有 prefab，找不到才建 ⇒ **不会**重复创建 | `ExchangeBuildingPrefabs.Ensure` |

**从不放置建筑**（只登记 prefab），也从不改任何已有 prefab。

---

## 二、模板挑选（沿用探针定稿规则）

* 占地 **20 ~ 96 格²**，越接近 **48** 越好（每差 1 格² 扣 10 分）；
* 高度优先 **30 ~ 80 m**（区间加分，**不是越高越好**）；
* 名字必须含 `CommercialHigh / Commercial / Office / Finance / Financial / Bank / Trade / Corporate / Headquarter / Tower / Exchange`
  （实测命名规律：`EU_CommercialHigh01_L5_6x6` / `NA_...`，**没有 Office 前缀**）；
* 排除：服务/独特/签名/升级件 + 重工业/采掘 + 交通设施 + **住宅**；
* 探针实测选中的模板为 **`EU_CommercialHigh01_L5_6x6`**（6×6 = 36 格²，高 48.4 m）。
  运行时按同一套规则择优，实际名字写进日志与快照 `templateName`。

---

## 三、两条效果怎么接线（**不改主模组源码**）

证据（主模组源码实测）：

| 项 | 主模组位置 | 用法 |
|---|---|---|
| 设置类型 | `src\Settings\Setting.cs:15` `public sealed class Setting : ModSetting`，`22` 行 `public static Setting Current;` | 反射拿实例 |
| 手续费率 | 同上 `:47` `public float TradingFeePercent`（`[SettingsUIHidden]`，默认 0） | 读 / 写 |
| 授信系数 | 同上 `:187` `public float BankCreditLimitFactor`（默认 0.25） | 读 / 写 |
| 银行参数 | 同上 `:167..191`（`CityBankEnabled` / `BankDepositRateBasePercent` / `BankLoanRateBasePercent` / `BankCreditSpreadPercent` / `BankAccrueDaily`） | 读（喂给 setter） |
| 立即生效 | `src\Domain\ExchangeStore.cs:2822` `public static void SetCityBankSettings(bool,double,double,double,double,bool)` | 调用 |
| 交易所等级 | `ExchangeStore.cs:1916` `snapshot.Account.ExchangeLevel` | 读 |

### 基线采用（关键设计）

我们改的是**主模组自己的设置项**，所以必须：
1. 记住**原始基础值**，才能在建筑被拆/等级降到 0/模组关闭时**还原**；
2. 区分"玩家手动改了设置"与"我们自己写的"。

规则（`BuildingRules.AdoptBase`）：
> 当前值 ≠ 上次我们写入的值 ⇒ 视为玩家改过 ⇒ **采用当前值作为新基础**；否则沿用已存基础。

⇒ 玩家随时可以自己改费率/系数，我们不会把它覆盖回去；建筑没了也能自动还原。
每次写入都会 `ApplyAndSave()` 持久化，并立即 `SetCityBankSettings(...)` 让银行生效。

### 已实现的效果公式

* 手续费：`新费率 = 基础费率 × (1 − 折扣%)`，折扣 = `3 × 等级`（0→15%）
* 授信：`新系数 = 基础系数 × (1 + 加成%)`，加成 = `10 × 等级`（0→50%）
* 等级 = `min(交易所等级, 5)`；**城里没有建筑 ⇒ 等级强制 0 ⇒ 两项效果都是 0**
* 设置里 `EffectsEnabled = false` ⇒ 两项效果都按 0 下发（但等级照常显示）

---

## 四、设置项

| 设置 | 默认 | 说明 |
|---|---|---|
| 启用交易所建筑 | 开 | 关闭时还原效果、不建 prefab |
| 启用两条效果 | 开 | 关掉后等级仍显示，效果为 0 |
| 已有交易中心时遮蔽建造菜单 | 开 | 方案 A（`Locked`） |
| 自动拆除多余交易中心（保留最早一座） | 开 | 方案 B；关掉只提醒 |
| 启用只读探针（诊断） | **关** | 探针仍在工程里，产品默认关闭 |

---

## 五、面板接口（供界面侧对接）

**绑定**：group = `ExchangeBuilding`
* 值绑定：`bindValue<BuildingSnapshot>("ExchangeBuilding", "snapshot", …)`
* 触发器：`trigger("ExchangeBuilding", "rescan")` —— 重新探测/重建 prefab（无参数）

### 快照字段清单（26 个，全部为只读）

| 字段 | 类型 | 含义 |
|---|---|---|
| `revision` | int | 版本号（变化即需重渲染） |
| `statusMessage` | string | 状态栏一句话 |
| `cityName` | string | 城市名 |
| `prefabReady` | bool | prefab 是否登记成功 |
| `prefabName` | string | **固定** `ExchangeTradingCenter` |
| `templateName` | string | 实际选中的模板 prefab 名 |
| `templateLotText` | string | 模板占地（已格式化，如 `6x6 (36 格²)`） |
| `templateHeight` | double | 模板高度（米） |
| `buildingCount` | int | 城里现有交易中心数量 |
| `hasBuilding` | bool | 是否 ≥1 座 |
| `menuLocked` | bool | 菜单当前是否被遮蔽 |
| `extrasRemovedTotal` | int | 累计拆掉的多余座数 |
| `exchangeLevel` | int | 主模组的交易所等级 |
| `buildingLevel` | int | 交易中心等级 0–5（无建筑时恒 0） |
| `levelNameZh` / `levelNameEn` | string | 等级名（如 `四级交易中心`） |
| `feeDiscountPercent` | double | 手续费折扣（%），等级×3 |
| `creditBonusPercent` | double | 授信加成（%），等级×10 |
| **`levelSourceText`** | string | **给面板直接显示**：`由交易中心 Lv.N 提供：手续费折扣 X%，市银行授信 +Y%`（等级 0 时为空串） |
| `bridgeReady` | bool | 主模组是否已连接 |
| `tradingFeePercent` | double | 主模组当前生效的手续费率 |
| `feeBasePercent` | double | 我们记下的基础费率 |
| `bankCreditLimitFactor` | double | 主模组当前生效的授信系数 |
| `creditBaseFactor` | double | 我们记下的基础系数 |
| `effectNoteZh` / `effectNoteEn` | string | 效果为何为 0 的解释（无建筑/等级 0/主模组未连接/基础费率为 0） |

> 界面侧注意（Cohtml 约束同主模组）：`toLocaleString` 带 options 会退化 ⇒ 用 `toFixed`；
> 不要用 `<select>` / `<input type=range>` / CSS Grid。

---

## 六、日志

`Logs\ExchangeBuilding.Mod.log` 关键行：

```
Bridge: main mod resolved (fee=True, credit=True, bankSetter=True, level=True)
交易中心 prefab 就绪: ExchangeTradingCenter | 模板 EU_CommercialHigh01_L5_6x6 (6x6 (36 格²), 高 48.4 m) | BuildingData 成功(6x6) | ObjectGeometry 成功(高 48.4 m) | Locked 已添加并禁用
拆除多余交易中心: Entity(Index=…)
基线已载入: <user data>\…\ExchangeBuilding\<city>.json
```

---

## 七、自检

```
build-csharp    0 警告 0 错误 → dist\ExchangeBuilding\ExchangeBuilding.dll
domain tests    Domain smoke tests passed: 176（16 个用例）
verify-all      PASS（含 .cmd/.ps1 纯 ASCII 检查）
```

**176 条断言覆盖**：冻结常量（prefab 固定名 / 3% / 10% / 等级上限 5）· 等级表（0–5 的名称与两项数值）·
`LevelFor` 映射与截断 · 效果闸门 · 折扣与加成数学（含 0 基线与异常值夹取）· **基线采用四种情形** ·
模板区间/命名/打分/择优（含真模板 `EU_CommercialHigh01_L5_6x6` 与挖掘机被拒）· **每城一个**（0/1/3 座、保留最早、
拆除顺序）· 菜单遮蔽判定 · 快照默认值（**0 座 ⇒ 两项效果为 0**）· 等级驱动（交易所等级 4 ⇒ 12%/40%）·
`levelSourceText` 文案 · 基线往返与防御性拷贝 · rescan 一次性。

---

## 八、已知限制

* **手续费折扣在基础费率为 0 时看不出差别**（主模组该项默认 0）。快照会给出
  `effectNoteZh = "主模组的交易手续费率为 0，折扣暂时看不出差别…"`，面板应原样显示。
* **菜单遮蔽（方案 A）依赖 `Locked` 被建造菜单读取** —— 探针证明了组件可加可切，
  但"菜单里真的消失"仍需游戏内人工确认（作者会看）。
* **多座拆除**用的是 `Destroy` 事件（走游戏摧毁管线，**会留下废墟**）。已查过"静默删除"入口：`Game.Common.CleanUpSystem` 只公开 `AddDeleted(NativeList<Entity>, JobHandle)` 与 `AddUpdated(...)` 两个方法 —— 清理队列由各系统**自行推入**，直接给实体加 `Deleted` 标记**不保证**会被回收；贸然强删有毁存档风险，因此**保持 `Destroy`**，并在 [PLAYER-CHECKLIST.md](PLAYER-CHECKLIST.md) 第 2 步如实提示废墟。
* **模板外观**是复用现有商业高层；换真模型时只需替换 §二的择优规则或直接指定模板名，**其余逻辑不变**。
* 本模组会**写主模组的设置项**（手续费率 / 授信系数）。这是设计的一部分（并在建筑消失时还原），
  但它确实会改到同机另一个模组的设置文件。


---

## 九、第二轮故障：派生的 prefab 不进建造菜单（已修）

### 现象
玩家实测：日志显示 `交易中心 prefab 就绪 … IsAvailable=True … 缩略图非空`，但**建造菜单里找不到**。

### 根因（IL 已证）
模板 `EU_CommercialHigh01_L5_6x6` 是**区划建筑（zoned growable）**。三个组件的语义（`Game.dll` 实测）：

| 组件 | 字段 | 含义 |
|---|---|---|
| `Game.Prefabs.SpawnableBuildingData` | `byte m_Level` / `Entity m_ZonePrefab` | **区划建筑标记**：只会随区划自动生成 |
| `Game.Prefabs.PlaceableObjectData` | `uint m_ConstructionCost` / `PlacementFlags m_Flags` / `int m_XPReward` … | **可手动放置标记**（含建造费），建造工具与菜单认它 |
| `Game.Prefabs.UIObjectData` | `Entity m_Group` / `int m_Priority` | **菜单归属**：`m_Group == Entity.Null` ⇒ 菜单里没有位置 |

`DuplicatePrefab` 拷的是模板的组件集合 ⇒ 克隆体**继承 `SpawnableBuildingData`、没有 `PlaceableObjectData`**，
`UIObjectData.m_Group` 也是空的 ⇒ 它既不可手动放置、也没有菜单归处。**派生成功 ≠ 玩家能放。**

### 修法（走方案 a：换可放置模板）
1. **新增硬性筛选**（`BuildingRules.IsUsable`）：
   * 有 `SpawnableBuildingData` ⇒ 直接排除（理由："区划建筑…不会出现在建造菜单"）；
   * 没有 `PlaceableObjectData` ⇒ 排除；
   * `UIObjectData.m_Group == Entity.Null` ⇒ 排除。
2. **首选关键字加入公园/广场**：`Park / Plaza / Promenade / Square / Garden / Leisure`
   （它们是可手动放置、无独特功能、无解锁任务的通用建筑）；`Park` 同时从排除名单移除。
3. **`ServiceObjectData` 不再否决**：公园/广场也带服务属性 ⇒ 改为**只降权 200 分**；
   真正的服务机构仍由名字排除名单（`FireStation / Police / Hospital / School / Prison / Water / Power …`）挡住。
4. **日志新增判据行**（玩家/作者一眼可判）：
   ```
   prefab 可放置 = true | zoned(区划)=False | placeableObject=True | 菜单分组=Parks
   ```
   若为 `false`，日志会追加一条 **WARN** 并让面板显示"不可手动放置"。
5. **快照新增两个字段**（27/28）：`prefabPlaceable`、`menuGroupName` —— 后者就是告诉玩家"去哪个分类找"。

### 为什么不用方案 b（改造区划建筑）
给克隆体加 `PlaceableObjectData` 只是改 ECS 数据；但 prefab 的**组件清单**由 `ComponentBase` 决定，
`PrefabSystem` 序列化/prefab 重建时会把没有对应 `ComponentBase` 的组件丢掉 —— 这条路**无法在不跑游戏的情况下验证**，
且一旦被丢就会得到"菜单里有、放下去崩"的更糟结果。方案 c（模组自动放置）工程量与风险都大得多。
因此**先走 a**；如果作者的实测日志显示 `可放置 = false`（即一个可放置模板都找不到），再启用 b/c。