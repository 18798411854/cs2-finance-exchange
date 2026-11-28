# NaturalDisaster 阶段一简报（中文）

> 完整 IL 证据见 [`IL-EVIDENCE.md`](IL-EVIDENCE.md)。

## 0. 一句话结论

**可以安全触发真实灾害，而且不需要碰主模组。**
CS2 自带一条「事件（Event）」ECS 管线：自然灾害 = 预制体驱动的 `EventPrefab` 实例。
模组生成一场灾害与游戏自己的 `WeatherHazardSystem` **完全同一条路径**，只有两步：

```csharp
Entity e = commandBuffer.CreateEntity(eventData.m_Archetype);
commandBuffer.SetComponent(e, new PrefabRef(prefabEntity));
```

初始化、公示（EventJournal）、摧毁簿记（废墟/电网/水网）、预警系统联动、超量自动删除，全部由游戏自己的系统完成。

而金融市场侧，主模组已经有**冻结的 public static 契约**
`ExchangeStore.TriggerMarketEvent(string definitionId, string targetId, int dayIndex)`，
本模组通过反射桥接即可触发板块/全市场涨跌 —— 无需在主模组加任何东西。

---

## 1. 游戏里存在哪些灾害 / 破坏机制

### 1.1 三种基础「破坏事件」（提交组件即可，游戏负责一切）

| 机制 | 提交什么 | 游戏由谁消费 | IL 证据 |
|---|---|---|---|
| **点燃**（建筑火 / 森林火 / 雷击火） | 新事件实体 `{Game.Common.Event, Game.Events.Ignite}`，`Ignite.m_Target=目标`、`m_Event=来源事件`、`m_Intensity`、`m_RequestFrame` | `Game.Events.IgniteSystem`（查询 `Ignite + Event`）→ 给目标加 `OnFire` + `BatchesUpdated` + `AddEventJournalData` | `IgniteSystem/IgniteFireJob::Execute` IL_0284 `AddComponent<OnFire>`；archetype 见 `FireSimulationSystem::OnCreate` IL_01C2 |
| **摧毁**（留下废墟） | 新事件实体 `{Game.Common.Event, Game.Objects.Destroy}`，`m_Object=目标`、`m_Event=来源事件` | `Game.Objects.DestroySystem`（查询 `Destroy + Event`） | `DestroySystem/DestroyObjectsJob::DestroyObject`：造废墟 Area（IL_01D7/0368）、挂 `Destroyed(Destroy.m_Event)`（IL_0414）、撤电/水/垃圾/邮件消费（IL_048F）、递归摧毁子对象（IL_0528） |
| **结构损伤** | 新事件实体 `{Game.Common.Event, Game.Objects.Damage}`，`m_Object`、`float3 m_Delta` | `Game.Objects.DamageSystem` → 累计到 `Game.Objects.Damaged` | `DamageObjectsJob::Execute` IL_018D/01FB |

### 1.2 真正的「自然灾害」：气象现象（**基础游戏自带，不需要 DLC**）

`Game.Simulation.WeatherHazardSystem` 遍历「有 `Game.Prefabs.EventData` + `Game.Prefabs.WeatherPhenomenonData` 且没有 `Game.Prefabs.Locked`」的 prefab 实体，
按气候条件与 `m_OccurenceProbability` 掷骰，然后 `CreateWeatherEvent` 就做那两步。
`Game.Events.InitializeSystem::InitializeWeatherEvent` 接着自动决定：影响半径、漏斗半径、持续时长、
落点（随机或取 `TargetElement` 里目标的坐标）、闪电计时、**给所有预警建筑挂 `EarlyDisasterWarningDuration`**。

`Game.Events.WeatherPhenomenon` 的字段直接说明它是什么：
`m_HotspotPosition` / `m_HotspotRadius` / `m_HotspotVelocity`（移动的漏斗 ⇒ 龙卷风）+ `m_PhenomenonRadius`（影响范围）+ `m_LightningTimer`（雷击）。

**从 `Locale.cok` 提取到的灾害名称（说明基础游戏实际有哪些）：**

```
EventJournal.EVENT_TITLE[Building Fire]  [Forest Fire]  [Flood]  [Hail Storm]
EventJournal.EVENT_TITLE[Lightning Strike]  [Tornado]  [Tsunami]
SelectedInfoPanel.DESTROYED_DESCRIPTION[Tornado] / [Tsunami] / [Lightning ...]
Assets.NAME[TornadoVFX] [DisasterTornadoLoop] [DisasterHailStormLoop]
Assets.NAME[EarlyDisasterWarningSystem01] [FireStation01 Disaster Response Unit]
```

⇒ **存在**：建筑火灾、森林火灾、洪水、冰雹暴、雷击、龙卷风、海啸。
⇒ **不存在**（Locale.cok 里没有键）：**地震、陨石、天坑** —— 这三个只能「模拟」，不能凭空造真 prefab。

### 1.3 其它相关系统

`Game.Simulation.FireSimulationSystem`（火势升级 / 蔓延 / 烧穿结构 ⇒ 发 `Damage`/`Destroy` 子事件）、
`Game.Simulation.FireHazardSystem`（按干燥度随机起火）、`Game.Simulation.CollapsedBuildingSystem`（火后垮塌 ⇒ 救援请求）、
`Game.Simulation.WeatherDamageSystem`（气象现象命中 ⇒ `Damage`/`Destroy`）、
`Game.Simulation.WaterDamageSystem` + `Game.Simulation.FloodCheckSystem`（内涝 ⇒ `Submerge`/`Flooded`）、
`Game.Simulation.WaterLevelChangeSystem`（**海啸**：`WaterLevelChangeType.Sine` + `get_TsunamiEndDelay()`）、
`Game.Simulation.FireRescueDispatchSystem` / `FireEngineAISystem` / `FireAircraftAISystem`（消防响应）、
`Game.UI.InGame.DisasterInfoviewUISystem`（灾害信息视图）、`Game.Events.EventJournalSystem`（灾害公示）。

---

## 2. 能否由模组安全触发

| 候选 | 触发方式 | 前置依赖 | 存档安全 |
|---|---|---|---|
| **建筑火灾 / 森林火灾** | 发 `Ignite` 子事件（照抄 `AccidentVehicleJob::IgniteFire`） | 无（消防会来扑灭，这是期望行为） | ✅ 与游戏车祸点火 / 火势蔓延 / 雷击点火同路径。`Ignite` 自身无序列化接口（瞬态），火本体 `OnFire`/`Fire` 可序列化 ⇒ 存档中途保存/读回都正常 |
| **雷暴 / 冰雹 / 龙卷风（真气象灾害）** | 找到 prefab 实体 → `CreateEntity(EventData.m_Archetype)` + `SetComponent(PrefabRef)` | 无 DLC；建议检查目标 prefab 不带 `Locked` | ✅ 与游戏 `WeatherHazardSystem` 同路径；`WeatherPhenomenon`/`Duration`/`HotspotFrame`/`TargetElement` 全部 `ISerializable`，进入存档后由游戏系统接管（模组**不要**持有对这些实体的长期引用） |
| **摧毁建筑（废墟）** | 发 `Destroy` 子事件；`m_Event` 建议指向一个来源事件 prefab | 若 `m_Event = Null`，`SelectedInfoPanel.DESTROYED_DESCRIPTION[...]` 会查不到原因（显示未知） | ✅ `DestroySystem` 负责**全部**簿记（废墟 Area、`Destroyed`、电/水图、组件清理、子对象递归） |
| **结构损伤** | 发 `Damage` 子事件 | 无 | ✅ |
| **海啸 / 洪水** | 同上，用带 `WaterLevelChange` 的 prefab | **需要地图真有水域**，且会驱动 `WaterSystem`/`TerrainSystem` 真实水位 | ⚠️ 相对复杂，v1 建议不做真水位 |
| **地震 / 陨石** | ❌ 无 prefab、无本地化键 | — | ❌ 只能模拟（`Damage` + `Destroy` 事件波 + 市场冲击，UI 必须标注「模拟」） |
| ❌ 手工 `AddComponent<Destroyed>` / `AddComponent<OnFire>` | — | — | ❌ **会污染存档**：绕过废墟生成、电网/水网更新、公示、扩建传播。**明确不做** |

**模组必须自己把关的两点：**
1. `Game.Prefabs.Locked`（未解锁内容不要触发）；
2. `Game.City.CityConfigurationSystem.naturalDisasters`（地图级「自然灾害」总开关；游戏自己的 `WeatherHazardSystem` 会因它停摆）。

**不会破坏存档的兜底机制（游戏自带）：**
`InitializeSystem::OnUpdate` 对超过 `EventData.m_ConcurrentLimit` 的事件直接 `AddComponent<Deleted>`；
`EventTickSystem` 在 `Duration.m_EndFrame` 到期后自动 `Deleted`。⇒ 刷再多也不会堆死存档。

---

## 3. 产业 ↔ 市场链路：哪些自动、哪些要补

主模组 `FinanceExchangeRuntimeSystem` 每 `TickMinutes`（默认 **5 游戏分钟**）采样城市数据。
**关键**：它的产业/办公/采掘查询全都带 `Exclude<Destroyed>()`：

```csharp
m_IndustrialQuery   = IndustrialProperty + Exclude<Destroyed>();   // L65-67
m_OfficeQuery       = OfficeProperty     + Exclude<Destroyed>();   // L61-63
m_ExtractorAreaQuery= Extractor          + Exclude<Destroyed>();   // L70-72
```

| 环节 | 谁完成 | 时延 |
|---|---|---|
| 建筑进入「被摧毁」状态 | 游戏 `DestroySystem`（我们只发 `Destroy` 事件） | 立即 |
| 产业建筑数 / 办公建筑数 / 采掘区数下降 ⇒ `ForestryIndustry` / `OilIndustry` / `OreIndustry` / `FarmingIndustry` / `OfficeIncome` 等因子变化 | 主模组自己的采样 | **下一 tick（≤5 游戏分钟）** |
| 人口、税收、货运、失业率、无家可归率变化 ⇒ `PopulationGrowth` / `Trade` / `IndustrialIncome` / `FiscalBalance` 因子 | 游戏统计系统 + 主模组采样 | 滞后（税收/货运是日累计口径） |
| 对应标的与大盘涨跌 | 主模组 `MarketEngine` | 自动 |
| **即时板块冲击**（火起当天就砸） | ❌ 需要本模组显式调用 `TriggerMarketEvent` | 立即 |
| **灾害公示 / 记录** | ❌ 需要本模组自己写（游戏 EventJournal 会自然记录一部分） | — |

⇒ **「灾害 → 产业受损 → 金融市场下跌」的物理半程全自动**；模组要补的是「即时市场冲击」「板块定位」「公示记录」。

---

## 4. 需要用户决策的点

1. **市场冲击的粒度（最关键）**
   现状 `TriggerMarketEvent(definitionId, targetId, dayIndex)` 只能用目录里 **8 个写死的事件**
   （幅度/时长/板块都固定；`kMaxActive = 6`）。
   要按「灾害类型 × 严重度 × 受灾产业」精确打击（林业/石油/矿石/农业/办公/商业/物流），
   需要主模组新增一个 public static 入口，例如：

   ```csharp
   public static bool TriggerCustomMarketEvent(
       string scope, string targetId, int direction, double magnitudePercent,
       int durationDays, string nameZh, string nameEn, int dayIndex)
   ```

   **我不会自己改主模组。** 请选择：
   - **A（推荐 v1）**：只用现有 8 个事件（火灾→`mine_disaster` 或 `raw_material_spike`、全城大火→`financial_crisis`…），立刻可做；
   - **B**：请主模组会话加上述入口，本模组按契约反射调用（我会先写契约文档，拿到实现后再接线）；
   - **C**：A + B 混合（v1 用 A，入口就绪后自动升级到 B，桥接缺失时优雅降级）。

2. **顺带发现的疑似缺陷（我不改，仅报告）**
   `MarketEventRules.AppliesTo` 对 `sector` 作用域是拿 `TargetId` 跟 **`asset.Board.ToString()`**
   （只有 `MainBoard`/`RiskWarning`/`GrowthBoard`）比较，但目录里 sector 事件的 `Sector` 写的是
   `"Industry"` / `"Commerce"` ⇒ **`raw_material_spike`、`tourism_boom` 实际打不到任何标的**（仍占 `kMaxActive` 名额）。
   是否转给主模组会话修？

3. **地图 `naturalDisasters = false` 时**：本模组是否仍允许手动触发？（游戏自己的随机灾害系统在该地图上完全停摆）

4. **是否允许真的摧毁建筑**（默认建议允许）。若允许，`Destroy.m_Event` 应指向哪个来源事件 prefab
   才能让「摧毁原因」文案正确（例如借用游戏自带 `Destruction` 类事件 prefab）—— 我需要在阶段二做一次运行时 prefab 枚举来确认可用项。

5. **海啸 / 洪水**：v1 是否只做「市场层 + 沿岸建筑损伤」而不动真实水位？（推荐是）

6. **地震 / 陨石**：以「模拟灾害」形式提供（`Damage`+`Destroy` 波 + 市场冲击 + 界面明确标注），可以接受吗？

---

## 5. 阶段二推荐方案（等你确认）

1. 目录结构**完全照抄** `subprojects\ExchangeExtension`：
   `src\Domain\`（C#5，旧版 `csc.exe` 编译）/ `src\Game\` / `src\UI\` / `src\Settings\` /
   `ui\src\naturaldisaster\`（React）/ `tests\` / `tools\`。
2. **灾害目录分两类**，UI 上如实区分：
   - **真实灾害**（走游戏 prefab）：龙卷风、冰雹暴、雷暴/雷击、建筑火灾、森林火灾、洪水/海啸；
   - **模拟灾害**（模组自造事件波，UI 标注「模拟」）：地震、陨石、工业爆炸。
   真实项的可用性由**运行时 prefab 枚举**决定（按 `EventData` + `WeatherPhenomenonData`/`FireData`/`DestructionData`/`WaterLevelChangeData` 查询，跳过 `Locked`），DLC/版本变化时自动适配。
3. **应用层**：`DisasterApplierSystem`（`GameSystemBase`）在 `EndFrameBarrier` 的 `EntityCommandBuffer` 上
   `CreateEntity(archetype)` + `SetComponent(PrefabRef)`；地图内目标选择用 `SearchSystem` 的 quad tree
   （或把目标写进 `TargetElement` buffer 以控制落点）。
4. **市场层**：`MarketBridge`（反射桥接，照抄 `ExchangeBridge.cs` 的写法）→ `TriggerMarketEvent`；
   桥接失败时界面显示「主模组未连接」，**绝不把 0 当真实数据**。
5. **公示 / 记录**：领域层 `DisasterRecord`（名称、游戏日/时刻、严重度、影响半径/建筑数、
   受影响产业与标的、触发的事件 id、市场幅度、真实/模拟标记），面板可查询历史。
6. **设置**：总开关、随机模式开关 + 频率、严重度档位、是否允许摧毁建筑、
   是否允许真实气象灾害、是否推送市场冲击、是否受地图 `naturalDisasters` 开关约束。
7. **UI 硬约束**：无 `<select>`/`<option>`（按钮行）、无 `range`（自绘 `DragSlider`）、无 Grid/`1fr`/`minmax`/`repeat`/`inline-block`/`order`/`align-self`/`:disabled`/`min()|max()|clamp()`/`word-break`/`font-size:inherit`/`-webkit-scrollbar`；
   数字格式化手写千分位；货币 `$`；**字号比常规大 20~25%**（适配 2560×1600）；`.cmd`/`.ps1` 纯 ASCII。
8. **构建/自检**：`build-all.cmd`、`tests\run-domain-tests.cmd`（只增不减）、
   `tools\check-cohtml.cmd`、`tools\verify-contract.cmd` 全绿。
   领域层单测覆盖灾害目录映射、严重度换算、市场冲击幅度、随机调度确定性、记录裁剪。
9. **不装主模组时优雅降级**：灾害仍可真实触发，只是「市场冲击」一栏显示未连接。
