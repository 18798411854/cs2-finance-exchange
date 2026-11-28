# NaturalDisaster 阶段一：Game.dll IL 证据汇编

> 全部结论来自对 `D:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Managed\Game.dll`
> 的 `Colossal.Mono.Cecil` 反射（工具：`tools/il-probe.ps1`），以及
> `Cities2_Data\Content\Game\Locale.cok` 的字符串提取。
>
> 复现命令（工作目录：本子项目根）：
>
> ```
> powershell -NoProfile -ExecutionPolicy Bypass -File tools\il-probe.ps1 -Mode types -Pattern "Disaster"
> powershell -NoProfile -ExecutionPolicy Bypass -File tools\il-probe.ps1 -Mode type  -Pattern "^Game\.Events\.Ignite$"
> powershell -NoProfile -ExecutionPolicy Bypass -File tools\il-probe.ps1 -Mode il    -Pattern "WeatherHazardJob::CreateWeatherEvent"
> powershell -NoProfile -ExecutionPolicy Bypass -File tools\il-probe.ps1 -Mode callers -Pattern 'Game\.Events\.Ignite'
> powershell -NoProfile -ExecutionPolicy Bypass -File tools\il-probe.ps1 -Mode fields  -Pattern 'EventData::m_Archetype'
> ```
>
> 踩坑（已在工具里规避）：Cecil 的枚举比较必须用 `.ToString()` 字符串，
> 直接 `-eq` 会静默失效；PowerShell 变量不能叫 `$host`（自动变量）。

---

## 一、核心结论

**游戏自带一条完整的「事件（Event）」ECS 管线，自然灾害就是预制体驱动的 EventPrefab 实例。**
模组生成一场灾害 = 与游戏自己的生成器**完全相同的两步**：

```csharp
Entity e = ecb.CreateEntity(eventData.m_Archetype);          // Archetype 来自 prefab 上的 Game.Prefabs.EventData
ecb.SetComponent(e, new PrefabRef(prefabEntity));            // 指回 prefab 实体
```

证据：`Game.Simulation.WeatherHazardSystem/WeatherHazardJob::CreateWeatherEvent(int, Entity, Game.Prefabs.EventData)`
的完整 IL 只有这两条（`EntityCommandBuffer/ParallelWriter::CreateEntity` + `SetComponent<Game.Prefabs.PrefabRef>`）。
`Game.Debug.DebugSystem::StartEvent(Entity)` 是同一写法的非 Jobs 版本（`EntityCommandBuffer::CreateEntity` + `SetComponent<PrefabRef>`，
若 `ToolSystem.selected` 非空还会往 `Game.Events.TargetElement` buffer 里塞一个目标）。

其余所有簿记（初始化、时钟、日志、摧毁、通知、清理）都由游戏自己的系统完成，模组**不需要也不应该**代劳。

---

## 二、事件与破坏组件（精确字段）

| 类型 | 基类/接口 | 字段 | 语义 |
|---|---|---|---|
| `Game.Common.Event` | `IComponentData` + `IEmptySerializable` | — | 瞬态事件标记（所有子事件的必需组件） |
| `Game.Events.Event` | `IComponentData` + `IEmptySerializable` | — | 「这是一场事件」标记（EventPrefab 的 archetype 组件） |
| `Game.Prefabs.EventData` | `IComponentData` | `EntityArchetype m_Archetype`；`int m_ConcurrentLimit` | 事件的实例化模板与并发上限 |
| `Game.Events.Duration` | `ISerializable` | `uint m_StartFrame`；`uint m_EndFrame` | 事件时长（到点自动 `Deleted`） |
| `Game.Events.TargetElement` | `IBufferElementData` + `ISerializable` | `Entity m_Entity` | 事件的目标列表 |
| `Game.Events.Ignite` | `IComponentData`（**无序列化接口 ⇒ 瞬态**） | `Entity m_Event`；`float m_Intensity`；`uint m_RequestFrame`；`Entity m_Target` | 「点燃」子事件 |
| `Game.Events.OnFire` | `ISerializable` | `Entity m_Event`；`float m_Intensity`；`uint m_RequestFrame`；`Entity m_RescueRequest` | 目标「正在燃烧」状态 |
| `Game.Events.Fire` / `Game.Events.Flood` / `Game.Events.Destruction` | `IEmptySerializable` | — | 事件 prefab 上的「灾害种类」标记 |
| `Game.Objects.Damage` | `IComponentData`（瞬态） | `Entity m_Object`；`float3 m_Delta` | 结构损伤子事件 |
| `Game.Objects.Damaged` | `ISerializable` | `float3 m_Damage` | 累计损伤状态 |
| `Game.Objects.Destroy` | `IComponentData`（瞬态） | `Entity m_Event`；`Entity m_Object` | 摧毁子事件（`m_Event` = 来源事件，决定「摧毁原因」文案） |
| `Game.Common.Destroyed` | `IEmptySerializable` | `Entity m_Event`；`float m_Cleared` | 被摧毁登记（`m_Cleared` > 0 ⇒ 有倒塌动画） |
| `Game.Events.WeatherPhenomenon` | `ISerializable` | `float3 m_HotspotPosition`；`float m_HotspotRadius`；`float3 m_HotspotVelocity`；`float m_Intensity`；`float m_LightningTimer`；`float3 m_PhenomenonPosition`；`float m_PhenomenonRadius` | **真·气象灾害运行时状态**（漏斗 + 影响半径 + 闪电计时） |
| `Game.Prefabs.WeatherPhenomenonData` | `IComponentData` | `m_DamageSeverity`；`m_DangerFlags`；`m_DangerLevel`；`m_Duration`；`m_HotspotInstability`；`m_HotspotRadius`；`m_LightningInterval`；`m_OccurenceCloudiness/Rain/Temperature`；`m_OccurenceProbability`；`m_PhenomenonRadius` | 灾害预制体参数 |
| `Game.Prefabs.FireData` | `IComponentData` | `m_EscalationRate`；`m_RandomTargetType`；`m_SpreadProbability`；`m_SpreadRange`；`m_StartIntensity`；`m_StartProbability` | 火事件参数 |
| `Game.Prefabs.DestructionData` | `IComponentData` | `m_OccurenceProbability`；`m_RandomTargetType` | 摧毁事件参数 |
| `Game.Prefabs.WaterLevelChangeData` | `IComponentData` | `m_ChangeType`(`None`/`RainControlled`/`Sine`)；`m_DangerFlags`；`m_DangerLevel`；`m_EscalationDelay`；`m_TargetType` | 洪水 / 海啸参数 |
| `Game.Prefabs.DisasterConfigurationData` | `IComponentData` | `m_DestroyedNotificationPrefab`；`m_WaterDestroyedNotificationPrefab`；`m_WeatherDamageNotificationPrefab`；`m_FloodDamageRate`；`m_EmergencyShelterDangerLevelExitProbability` … | 灾害全局配置（单例） |
| `Game.Prefabs.Locked` | `IComponentData` + `IEnableableComponent` | — | 未解锁的 prefab（游戏的生成器会 `Exclude<Locked>`） |

---

## 三、烟的读点 / 火的应用链（`Ignite` → `OnFire` → 烧毁）

### 3.1 `Game.Events.IgniteSystem`

`OnCreate`（IL_0017…IL_007F）构造查询：

```
ReadOnly<Game.Events.Ignite> + ReadOnly<Game.Common.Event>       // m_IgniteQuery
ReadWrite<Game.Events.AddEventJournalData> + ReadWrite<Game.Common.Event>  // m_JournalDataArchetype
RequireForUpdate(m_IgniteQuery)
```

`IgniteSystem/IgniteFireJob::Execute` 关键指令：

| IL | 指令 | 含义 |
|---|---|---|
| IL_0076–0088 | `ComponentLookup<PrefabRef>::HasComponent(Ignite.m_Target)` | 目标必须是真实对象 |
| IL_008D–00A4 | `OnFire::.ctor(m_Event, m_Intensity, m_RequestFrame)` | 用 Ignite 的字段构造状态 |
| IL_0284–0293 | `EntityCommandBuffer::AddComponent<Game.Events.OnFire>(target, onFire)` | **火就是这么点起来的** |
| IL_0293–02A5 | `AddComponent<Game.Common.BatchesUpdated>(target)` | 渲染重建 |
| IL_02AF / IL_020C | `IgniteFireJob::AddJournalData(Entity, OnFire)` | 目标带 `Game.Buildings.Building` 时创建 `AddEventJournalData`（**游戏自己的灾害公示由此产生**） |
| IL_02B4–0305 | `BufferLookup<Game.Buildings.InstalledUpgrade>` 遍历 | 建筑的扩建也一起烧 |

### 3.2 游戏自己的三个 Ignite 生产者（照抄模板）

| 生产者 | IL 证据 |
|---|---|
| `Game.Simulation.AccidentVehicleSystem/AccidentVehicleJob::IgniteFire(int, Entity, Entity, FireData)` | IL_0035 `CreateEntity(m_EventIgniteArchetype)` → IL_0051 `SetComponent<Game.Events.Ignite>(jobIndex, e, ignite)` |
| `Game.Simulation.FireSimulationSystem/FireSpreadCheckJob/ObjectSpreadIterator::TrySpreadFire(Entity, float, float)` | IL_0078 `CreateEntity(m_IgniteEventArchetype)` → IL_008C `SetComponent<Ignite>` |
| `Game.Simulation.WeatherPhenomenonSystem/WeatherPhenomenonJob::LightningStrike(Random&, int, Entity, WeatherPhenomenon, PrefabRef)` | IL_0157 `SetComponent<Ignite>`（雷击点火） |
| `Game.Events.InitializeSystem::InitializeFire(Entity)` | IL_0079 `CreateEntity(m_IgniteEventArchetype)` → IL_00B1 `SetComponent<Ignite>`（地图自带火焰） |

**Ignite 事件实体的 archetype**（`Game.Simulation.FireSimulationSystem::OnCreate` IL_01C2–01E4，
`WeatherDamageSystem::OnCreate` / `InitializeSystem::OnCreate` 完全一致）：

```
ReadWrite<Game.Common.Event> + ReadWrite<Game.Events.Ignite>
```

> `Game.Common.Created` 不需要手写：`EventPrefab.GetArchetypeComponents` 经
> `PrefabBase.GetArchetypeComponents` 得到的 archetype 已经带上了它
> —— 证据是游戏的 `InitializeSystem` 用 `ReadOnly<Game.Common.Created> + ReadOnly<Game.Events.Event>`
> 就能查到 `WeatherHazardSystem` 刚造出来的事件。

---

## 四、摧毁链（废墟 / 簿记）——`Game.Objects.DestroySystem`

`OnCreate`：

```
m_EventQuery              = ReadOnly<Game.Common.Event> + ReadOnly<Game.Objects.Destroy>
m_BuildingConfigurationQuery = ReadOnly<Game.Prefabs.BuildingConfigurationData>   // 单例
m_DestroyedBuildingComponents = ComponentTypeSet(
        ReadOnly<ElectricityConsumer>, ReadOnly<WaterConsumer>,
        ReadOnly<GarbageProducer>,    ReadOnly<MailProducer>)
```

`DestroyObjectsJob::DestroyObject(Random&, Entity, Destroy)` 做的**全部簿记**：

| IL | 动作 |
|---|---|
| IL_006D–0072 | `ObjectGeometryData` + `BuildingUtils::GetCollapseTime(height)` ⇒ 倒塌时长（0 表示不倒塌） |
| IL_0193–0368 | 用 `BuildingConfigurationData.m_CollapsedSurface` + `PlaceholderObjectElement` 选一个 **废墟 Area prefab**，`CreateEntity(AreaData.m_Archetype)`、`SetComponent<PrefabRef>`、`AddComponent<Owner>`、`SetBuffer<Game.Areas.Node>`（32 点随机多边形）、`SetComponent<Game.Areas.Area>` |
| IL_0380–03F0 | 子区域 `SubArea` 若全部离地 ⇒ `AddComponent<Deleted>` |
| IL_0414–0449 | `new Destroyed(Destroy.m_Event)` ⇒ `AddComponent<Game.Common.Destroyed>(obj, destroyed)`；`m_Cleared = 1 - max(0.5, collapseTime)` |
| IL_0456–047E | 若会倒塌：`AddComponent<InterpolatedTransform>` + `AddComponent<Game.Common.Updated>` |
| IL_048F–049C | 是 `Building` ⇒ `RemoveComponent(obj, m_DestroyedBuildingComponents)`（撤掉电/水/垃圾/邮件消费） |
| IL_04A1–04F4 | 建筑带 `m_RoadEdge` ⇒ 往 `ElectricityRoadConnectionGraphSystem` / `WaterPipeRoadConnectionGraphSystem` 的更新队列入队 |
| IL_04F4–0541 | 递归 `DestroyObject` 所有 `Game.Objects.SubObject`（非 Building 的） |

**结论**：`Destroy` 事件是唯一「游戏认账」的摧毁入口。它**不会**删除 `IndustrialProperty` / `OfficeProperty` /
`Extractor`，但会挂 `Game.Common.Destroyed` —— 而主模组的产业查询正是
`IndustrialProperty + Exclude<Destroyed>()`（见 §六），所以**产业计数会立刻下降**。

---

## 五、真·自然灾害：气象现象（龙卷风 / 冰雹 / 雷暴）

### 5.1 生成器

`Game.Simulation.WeatherHazardSystem`

* `OnCreate`（IL_003C–0065）查询：`ReadOnly<Game.Prefabs.EventData>` + `ReadOnly<Game.Prefabs.WeatherPhenomenonData>` + `Exclude<Game.Prefabs.Locked>`
  ⇒ **遍历的是「灾害 prefab 实体」**（CS2 的 prefab 实体与世界实体在同一个 `EntityManager` 里，
  这也是 `InitializeSystem` 能用 `PrefabRef.m_Prefab` 反查 `GetComponentData<EventData>(prefab)` 的原因）。
* `OnUpdate`：读 `ClimateSystem` 的温度 / 降雨 / 云量，读
  **`Game.City.CityConfigurationSystem::get_naturalDisasters()`**（地图级总开关），
  然后 `ScheduleParallel<WeatherHazardJob>(m_PhenomenonQuery)`。
* `CreateWeatherEvent(jobIndex, prefabEntity, eventData)`：`CreateEntity(eventData.m_Archetype)` + `SetComponent(new PrefabRef(prefabEntity))`。

同类还有 `Game.Simulation.FireHazardSystem`（query = `EventData` + `FireData` + `Exclude<Locked>`，
`FireHazardJob::CreateFireEvent` 用同一个 `m_Archetype` 模式）、
`Game.Simulation.SoilWaterSystem/SoilWaterTickJob::StartFlood()`、
`Game.Simulation.CalendarEventLaunchSystem`、`Game.Simulation.CrimeCheckSystem`、
`Game.Simulation.SicknessCheckSystem`、`Game.Simulation.RoadSafetySystem`、
`Game.Simulation.TransportDepotAISystem`。

### 5.2 初始化（全自动）

`Game.Events.InitializeSystem::OnUpdate` 查询 = `ReadOnly<Game.Common.Created>` + `ReadOnly<Game.Events.Event>`，
按 prefab 上的组件分派：`Fire`→`InitializeFire`、`WeatherPhenomenon`→`InitializeWeatherEvent`、
`Destruction`→`InitializeDestruction`、`WaterLevelChange`→`InitializeWaterLevelChangeEvent`、`Crime`、`HealthEvent`…

`InitializeWeatherEvent(Entity)` 做的事：

| IL | 动作 |
|---|---|
| IL_006F–0083 | `RandomSeed::Next()` + `GetRandom(entity.Index)` ⇒ 确定性随机（存档读回后不会变） |
| IL_0085–00ED | `m_PhenomenonRadius` / `m_HotspotRadius` 从 `Bounds1` 随机 |
| IL_00F2–0148 | `Duration.m_StartFrame = frameIndex + ApplyModifier(3, CityModifierType...) * 60` |
| IL_014D–0188 | `Duration.m_EndFrame = start + random(m_Duration) * 60` |
| IL_018D–025E | 位置：先看 `TargetElement` buffer 里的目标 `Transform.m_Position`；否则 `FindRandomLocation(Random&)`；再算漏斗初始偏移 |
| IL_0263–02C9 | `m_LightningTimer = 5 + max(0, min(m_LightningInterval.min, 时长) - 10)` |
| IL_02CE–02F9 | `HotspotFrame` buffer 预填 4 帧 |
| IL_0303–0376 | prefab 带 `EarlyDisasterWarningEventData` ⇒ 给所有 `EarlyDisasterWarningSystem` 建筑 `AddComponentData<EarlyDisasterWarningDuration>{m_EndFrame}`（**预警系统自动联动**） |
| IL_0388–03BB | `SetComponentData<WeatherPhenomenon>` / `<Duration>` / `SetComponentData<InterpolatedTransform>` |

### 5.3 灾害应用（摧毁建筑）

`InitializeSystem::InitializeDestruction(Entity)`（IL 全文）：

| IL | 动作 |
|---|---|
| IL_0007–0024 | 读 `PrefabRef` → `Game.Prefabs.DestructionData`（`m_RandomTargetType`） |
| IL_0031–0054 | `TargetElement` buffer 为空时 `AddRandomTarget(...)` 自动选目标 |
| IL_0090–00EE | 每个目标：`CreateEntity(m_DamageEventArchetype)` + `SetComponent<Damage>{m_Object=目标, m_Delta=(1,0,0)}` |
| IL_00EE–0121 | 每个目标：`CreateEntity(m_DestroyEventArchetype)` + `SetComponent<Destroy>{m_Event=本事件实体, m_Object=目标}` |
| IL_0121–017C | 若 `DisasterConfigurationData.m_DestroyedNotificationPrefab != Null` ⇒ `IconCommandBuffer::Remove(50/250)` + `Add(250, ...)` 摧毁图标 |

目标候选（`m_TargetQuery`）：`Any{Building, Tree, Road, Citizen, Household}`，`None{Destroyed, Deleted, Temp}`。

### 5.4 收敛 / 清理（存档安全的关键）

`Game.Simulation.EventTickSystem/EventTickJob::Execute`：

* 对每个 `TargetElement`，若目标的 `OnFire` / `AccidentSite` / `FacingWeather` / `HealthProblem` /
  `Destroyed` / `SpectatorSite` / `Criminal` / `Flooded` / `AttendingMeeting` 的 `m_Event` **不再指向本事件**
  ⇒ 把该目标从 buffer 里移除（`RemoveAt`）。
* `TargetElement` 空 **且** `Duration.m_EndFrame <= 当前帧` ⇒ `AddComponent<Game.Common.Deleted>` ⇒ **事件实体自动消失**。

`InitializeSystem::OnUpdate` IL_0058–0088：实例数超过 `EventData.m_ConcurrentLimit` ⇒ 直接 `AddComponent<Game.Common.Deleted>`。
⇒ **模组刷太多灾害会自然被游戏削掉，不会堆死存档。**

---

## 六、洪水 / 海啸（较重，建议 v1 不做真水位）

* `Game.Events.WaterLevelChange`：`m_DangerHeight`、`float2 m_Direction`、`m_Intensity`、`m_MaxIntensity`。
* `Game.Prefabs.WaterLevelChangeData`：`m_ChangeType` ∈ {`None`, `RainControlled`, `Sine`}、`m_EscalationDelay`、`m_TargetType`、`m_DangerFlags`。
* `InitializeSystem::InitializeWaterLevelChangeEvent` 会 `SetDefaults()`，并在
  `m_ChangeType == 1`（Sine）时用 **`Game.Simulation.WaterLevelChangeSystem::get_TsunamiEndDelay()`**
  + `12000 * m_MaxIntensity` 算结束帧 ⇒ **海啸的代码路径确实存在**。
* 目标由 `WaterDangerSystem`（`WaterDangerJob/EndangeredStaticObjectIterator`）与 `FloodCheckSystem`
  （造 `Game.Events.Submerge{m_Depth, m_Event, m_Target}`）产生，依赖 `WaterSystem` + `TerrainSystem`。
* `Game.Prefabs.FloodData` / `Game.Events.Flood` / `Game.Events.Flooded` 是洪水标记。
* ⇒ 需要地图上真的有水域且水位真的变；**v1 建议只做「市场层 + 沿岸建筑 Damage/Destroy」，不做真水位**。

---

## 七、游戏里到底有哪些灾害（本地化字符串证据）

来源：`Cities2_Data\Content\Game\Locale.cok`（ASCII 段，`Assets.` / `EventJournal.` / `SelectedInfoPanel.` 键）。

出现的事件标题键（完整枚举）：

```
EventJournal.EVENT_TITLE[Building Fire]     EventJournal.EVENT_TITLE[Forest Fire]
EventJournal.EVENT_TITLE[Flood]             EventJournal.EVENT_TITLE[Hail Storm]
EventJournal.EVENT_TITLE[Lightning Strike]  EventJournal.EVENT_TITLE[Tornado]
EventJournal.EVENT_TITLE[Tsunami]           EventJournal.EVENT_TITLE[Lose Control Accident]
EventJournal.EVENT_TITLE[Rocket Launch]     EventJournal.EVENT_TITLE[Valentines Day]
```

摧毁原因键（`Game.Common.Destroyed.m_Event` → prefab 名 → 本地化）：

```
SelectedInfoPanel.DESTROYED_DESCRIPTION[Tornado]        SelectedInfoPanel.DESTROYED_DESCRIPTION[Tsunami]
SelectedInfoPanel.DESTROYED_DESCRIPTION[Lightning ...]  SelectedInfoPanel.DESTROYED_TREE_DESCRIPTION[Tornado/Tsunami]
```

相关资源名：

```
Assets.NAME[TornadoVFX]                    Assets.NAME[DisasterTornadoLoop]
Assets.NAME[DisasterHailStormLoop]         Assets.NAME[LightningSFX] / LightningSound01..03
Assets.NAME[FireSpot01..06] / FireSpotsMaster / FireLoopSFX
Assets.NAME[BuildingCollapseSFX]           Assets.NAME[EarlyDisasterWarningSystem01]
Assets.NAME[EarlyDisasterWarningLoopSFX]   Assets.NAME[FireStation01 Disaster Response Unit]
Assets.NAME[ServiceBuildingFireStationDisasterResposeUnitUpgrade]   Assets.NAME[Natural Disasters]
```

**存在**：建筑火灾、森林火灾、洪水、冰雹暴、雷击、龙卷风、海啸。
**不存在（Locale.cok 里没有对应键）**：`Earthquake`、`Meteor`、`Sinkhole`、`Wildfire`（独立于 Forest Fire）、`Tsunami` 之外的海洋灾害。
⇒ **地震 / 陨石 只能「模拟」**（用 `Damage` + `Destroy` 事件波 + 市场冲击，界面必须明确标注为模拟）。

> `WeatherPhenomenonData.m_OccurenceProbability` 与 `m_OccurenceCloudiness/Rain/Temperature`
> 说明这些现象平时由气候条件触发；模组显式创建不再依赖气候条件（但**会**被
> `CityConfigurationSystem.naturalDisasters` 之外的机制影响：`Locked` 状态必须检查）。

---

## 八、主模组（FinanceExchange）侧的接口与产业链路

### 8.1 已冻结的公开写入口（**无需改动主模组**）

`FinanceExchange.Domain.ExchangeStore`（`src\Domain\ExchangeStore.cs`）：

```csharp
public static bool TriggerMarketEvent(string definitionId, string targetId, int dayIndex)   // L2144
public static bool SuspendAsset(string assetId, string reason)                              // 契约 §1
public static bool ResumeAsset(string assetId)
public static bool SetMarketHalted(bool halted, string reason)
public static int  ListedCompanyCount { get; }
```

`MarketEventCatalog.All()`（`src\Domain\MarketEventRules.cs` L101）现有 8 个事件：

| id | 名称 | scope | 方向 | 幅度 | 天数 | sector |
|---|---|---|---|---|---|---|
| `financial_crisis` | 金融危机 | market | −1 | 8% | 3 | — |
| `rate_cut` | 央行降息 | market | +1 | 5% | 2 | — |
| `broad_rally` | 全面利好 | market | +1 | 4% | 2 | — |
| `company_scandal` | 公司丑闻 | asset | −1 | 12% | 2 | — |
| `order_surge` | 订单暴增 | asset | +1 | 12% | 2 | — |
| `mine_disaster` | 矿难事故 | asset | −1 | 18% | 3 | — |
| `raw_material_spike` | 原料涨价 | sector | −1 | 9% | 2 | `Industry` |
| `tourism_boom` | 旅游旺季 | sector | +1 | 7% | 2 | `Commerce` |

上限：`MarketEventState.kMaxActive = 6`（`MarketEventRules.cs` L279）。

### 8.2 产业链路：哪些自动、哪些要补

主模组 `src\Game\FinanceExchangeRuntimeSystem.cs` 每个 `Setting.TickMinutes`（默认 5 游戏分钟）采样：

| 城市量 | 来源 | 灾害是否会自然改变 |
|---|---|---|
| Population / WorkerCount | `CityStatisticsSystem.GetStatisticValueLong(StatisticType.*)` | 是（死亡 / 撤离 / 迁出），滞后 1 游戏日左右 |
| Commercial / Industrial / OfficeTaxableIncome | 同上 + `CityServiceBudgetSystem.GetIncome(...)` 兜底 | 是，滞后 |
| CargoCount{Truck,Train,Ship,Airplane} ⇒ `CargoTotal`/`Trade` | 同上 | 是，滞后 |
| Treasury | `CitySystem.moneyAmount` | 是（重建支出） |
| 预算收入 / 支出 | `CityServiceBudgetSystem` | 是 |
| 失业率 / 无家可归率 | `CountHouseholdDataSystem` | 是 |
| **产业建筑数（农业/林业/石油/矿石）** | `m_IndustrialQuery = IndustrialProperty + **Exclude<Destroyed>()**`（L65-67） | **立刻**（下一 tick） |
| 办公建筑数 | `m_OfficeQuery = OfficeProperty + Exclude<Destroyed>()`（L61-63） | 立刻 |
| 专业化产业区 | `m_ExtractorAreaQuery = Extractor + Exclude<Destroyed>()`（L70-72） | 立刻 |
| 私家车 / 殡葬设施 | `PersonalCar` / `DeathcareFacility`，均 `Exclude<Destroyed>()` | 立刻 |

对应 `MarketFactor`（`src\Domain\Models.cs`）：`PopulationGrowth`、`IndustrialIncome`、`CommercialIncome`、
`OfficeIncome`、`Trade`、`FiscalBalance`、`FarmingIndustry`、`ForestryIndustry`、`OilIndustry`、`OreIndustry`、
`CarCount`、`DeathcareLoad`、`HealthLevel`…

**⇒ 只要真的摧毁/烧毁建筑，市场的产业因子会在下一 tick 自动变化，无需任何桥接。**
「灾害 → 产业受损 → 对应标的下跌」这条链路的**物理半程是自动的**。

**需要我们显式补的**：
1. **即时冲击**：统计口径滞后（税收/货运是日累计），玩家期望「火起 → 市场当天就砸」；
   用 `TriggerMarketEvent` 打一发即时冲击。
2. **板块定位**：现有 sector 事件只能打 `Board`（见 8.3），无法表达「林业 / 石油 / 矿石 / 农业」板块。
3. **公示与记录**：谁烧了什么、影响哪些标的、市场反应多大。

### 8.3 发现的疑似缺陷（**我不改主模组，仅报告**）

`MarketEventRules.AppliesTo(active, assetId, board)` L503-506：

```csharp
if (string.Equals(active.Scope, MarketEventScope.Sector, StringComparison.Ordinal))
    return string.Equals(active.TargetId, board, StringComparison.OrdinalIgnoreCase);
```

调用方传的是 `asset.Board.ToString()`，而 `Board`（`Models.cs`）= `MainBoard` / `RiskWarning` / `GrowthBoard`。
目录里两个 sector 事件的 `Sector` 却是 `"Industry"` / `"Commerce"`
⇒ **`raw_material_spike` 与 `tourism_boom` 永远匹配不到任何标的**（仍会占用 `kMaxActive` 名额、仍会写进 `MarketEvents` 快照）。
这解释了为什么「板块事件」在界面上看得到却打不动价格。是否转给主模组会话修复，需要用户决策。

---

## 九、明确「不做」的高危写法（会污染存档）

| 想法 | 为什么不 | 正确做法 |
|---|---|---|
| 直接 `AddComponent<Game.Common.Destroyed>` 造废墟 | 绕过 `DestroySystem` 的废墟 Area 生成、电/水图更新、子对象递归、组件清理 ⇒ 存档里出现半摧毁建筑 | 发 `Destroy` 子事件 |
| 直接 `AddComponent<Game.Events.OnFire>` | 绕过 `IgniteSystem` 的 `TargetElement` / `AddEventJournalData` / 扩建传播 | 发 `Ignite` 子事件 |
| 手写「假废墟」建筑实体 | 与 `BuildingConfigurationData.m_CollapsedSurface` 的 prefab 约定不符 | 同上 |
| 往事件实体添加自定义组件 | 事件实体会进存档并由游戏系统接管，自定义组件可能没有序列化器 | 自己的状态放自己的 `Store`（照抄 `ExtensionStore`） |
| 直接改水体水位 | `WaterSystem` 是 Burst/浮点模拟，写入时机错误会留下不一致的水面 | v1 不做真水位 |

---

## 十、复现脚本与产物

| 文件 | 说明 |
|---|---|
| `tools\il-probe.ps1` | Cecil 探针（`types` / `type` / `il` / `callers` / `callees` / `fields` / `strings` / `implements`），已内建泛型实参展开、枚举字符串比较、**成员的 public/private 标记** |
| `docs\_all-types.txt` | Game.dll 全部 8980 个类型全名（生成物，供 grep） |
| `docs\_instantiate-callers.txt` | `::Instantiate` 全部调用点（证明游戏中**没有** `EntityManager.Instantiate`，实体一律 `CreateEntity(archetype)`） |

---

## 十一、阶段二追加的 IL 结论（落地时逐条用上）

### 11.1 事件实例的 archetype 到底含哪些组件

`Game.Prefabs.EventPrefab::RefreshArchetype(EntityManager, Entity)` 的完整逻辑：

| IL | 动作 |
|---|---|
| IL_0006–0030 | `ComponentBase::GetComponents<ComponentBase>(list)` 取出 prefab 上挂的**全部** ComponentBase，逐个调 `GetArchetypeComponents` 收集组件类型 |
| IL_0032–0047 | 再补 **`ReadWrite<Game.Common.Created>`** 与 **`ReadWrite<Game.Common.Updated>`** |
| IL_004A–0061 | `EntityManager::CreateArchetype(...)` ⇒ 写入 `EventData.m_Archetype` |
| IL_0066–0077 | `EventData.m_ConcurrentLimit = m_ConcurrentLimit`，`SetComponentData<EventData>(prefab)` |

`Game.Prefabs.PrefabBase::GetArchetypeComponents` 只加了 `ReadWrite<PrefabRef>()`。

**⇒ 实例 archetype = `PrefabRef` + `Created` + `Updated` + `Game.Events.Event` + 各 ComponentBase 的组件**
（`Created` 就是这么来的，模组不需要手写）。

### 11.2 `Duration` / `TargetElement` 是谁加进 archetype 的

搜 `ReadWrite<Game.Events.Duration>` / `ReadWrite<Game.Events.TargetElement>` 的全部调用点：

| ComponentBase | 加的东西 |
|---|---|
| `Game.Prefabs.WeatherPhenomenon` | `Game.Events.WeatherPhenomenon` + **`Duration`**（IL_0019） + **`TargetElement`**（IL_0031） |
| `Game.Prefabs.Destruction` | **`TargetElement`**（IL_000D）—— **没有** `Duration` |
| `Game.Prefabs.Fire` | `TargetElement`（IL_000D） |
| `Game.Prefabs.WaterLevelChangeComponent` | `Duration` + `TargetElement` |
| `Game.Prefabs.CalendarEvent` / `SpectatorEvent` | `Duration` + `TargetElement` |
| `Game.Prefabs.Crime` / `HealthEvent` / `TrafficAccident` / `VehicleLaunch` | `TargetElement` |

**⇒ 不能假设每个灾害 prefab 都带 `Duration`**（`Destruction`/`Fire` 就不带），
而 `Game.Simulation.EventTickSystem` 靠 `Duration` 到期回收事件实体。
因此落地器**显式补齐** `TargetElement` 与 `Duration`（缺了才加），
否则会留下永不回收的孤儿事件实体。

### 11.3 组件字段的可访问性（决定能不能直接构造）

全部 `[public]`，因此可以 `new` / 对象初始化器：
`Game.Events.Duration{m_StartFrame,m_EndFrame}`、`Game.Events.TargetElement(Entity)`、
`Game.Events.Ignite{m_Event,m_Intensity,m_RequestFrame,m_Target}`、
`Game.Objects.Damage(Entity,float3)`、`Game.Objects.Destroy(Entity,Entity)`、
`Game.Prefabs.PrefabRef(Entity)`、`Game.Prefabs.EventData{m_Archetype,m_ConcurrentLimit}`、
`Game.Common.Destroyed(Entity){m_Cleared,m_Event}`。

### 11.4 ⚠️ net48 编译坑：`EntityManager.CreateEntity(archetype)` 会报 CS0518

`Unity.Entities.EntityManager` 的重载集合里有

```
Entity CreateEntity(System.ReadOnlySpan<ComponentType> types)
```

即使调用的是单参数 `CreateEntity(EntityArchetype)`，重载解析也会碰到 `ReadOnlySpan`；
而本项目 `TargetFramework=net48` 没有 `ReadOnlySpan` ⇒

```
error CS0518: 预定义类型"System.ReadOnlySpan`1"未定义或导入
```

游戏目录里的 `System.Memory.dll` 只有 4.6KB（facade），引用它**不足以**解决。

**解决办法（本模组采用）**：改用**两参数**重载，按 arity 过滤掉那个 Span 重载：

```csharp
Entity eventEntity;
NativeArray<Entity> created = new NativeArray<Entity>(1, Allocator.Temp);
try { entityManager.CreateEntity(eventData.m_Archetype, created); eventEntity = created[0]; }
finally { created.Dispose(); }
```

语义完全等价；改成两参数后编译干净（0 警告 0 错误）。

### 11.5 运行时 prefab 枚举的形状（与游戏生成器逐字一致）

```csharp
EntityQuery q = entityManager.CreateEntityQuery(
    ComponentType.ReadOnly<Game.Prefabs.EventData>(),      // 只有 prefab 有，实例没有
    ComponentType.ReadOnly<Game.Prefabs.WeatherPhenomenonData>(),  // 按族替换
    ComponentType.Exclude<Game.Prefabs.Locked>());         // 与 WeatherHazardSystem 一致
```

* 各族对应的 `...Data`：气象 `WeatherPhenomenonData`、火灾 `FireData`、
  水患 `WaterLevelChangeData`、摧毁来源 `DestructionData`。
* 名字：`PrefabSystem::GetPrefabName(Entity)`（**public**，直接返回 prefab 名）。
* 归类：对 prefab 名做关键字包含匹配（`tornado` / `hail` / `thunder,lightning` / `forest,tree,wild` …）；
  同族未命中的候选会如实写进探测结论，方便换版本后对照。
* 未解锁内容（`Locked`）不会被选中 —— 与游戏自己的生成器行为一致。

### 11.6 阶段一报告里那条「疑似缺陷」已被主模组修复

`MarketEventRules.AppliesTo` 的 sector 匹配对象问题已由主模组会话修掉，
并新增了 `Sector` 维度（`Industry` / `Commerce` / `Services` / `Finance`）
与参数化入口 `TriggerCustomMarketEvent(scope, targetId, direction, magnitudePercent,
durationDays, nameZh, nameEn, dayIndex)`。
本模组的降级链第 ① 档就打在它上面（见 `src\Domain\MarketShockPlanner.cs`）。

### 11.7 ✅ 游戏内实测的 prefab 名单（阶段二装机后抓取，最终依据）

四模组全部加载、日志零错误下，`Logs\NaturalDisaster.Mod.log` 原文：

```
Prefab scan #1: 候选 prefab 10 个，归类成功 7 个；
气象：Hail Storm / Lightning Strike / Tornado；
火灾：Building Fire / Forest Fire / Lightning Strike / Lose Control Accident；
水患：Flood / Tsunami；
摧毁来源：Building Collapse；
未归类候选：Lose Control Accident
```

**结论（7 种真实灾害全部命中，无需再猜名字）**：

| 灾害 | 命中的 prefab |
|---|---|
| 龙卷风 | `Tornado` |
| 冰雹暴 | `Hail Storm` |
| 雷暴与雷击 | `Lightning Strike` |
| 建筑火灾 | `Building Fire` |
| 森林火灾 | `Forest Fire` |
| 洪水 / 内涝 | `Flood` |
| 海啸 | `Tsunami` |

* **水患族有候选**（`Flood` / `Tsunami`）⇒ 洪水与海啸可以作为**真实项**，不是长期不可用。
* **摧毁来源 = `Building Collapse`** ⇒ 模拟灾害（地震/陨石/天坑）用它作为 `Destroy.m_Event`，
  建筑的「摧毁原因」文案因此是语义正确的（`Game.Locale` 里就有 `BuildingCollapseSFX` 一类的配套资源）。
* `Lightning Strike` 同时出现在气象族与火灾族候选里（它两种 `...Data` 都有），
  被**气象族（雷暴）先认领**；`IsClaimed` 是按**名字**去重的，因此不会重复归类。
* `Lose Control Accident`（车辆失控事故）也带 `FireData`（撞车后起火），
  但它**不是**建筑/森林火灾 ⇒ 已加入 `kFireFamilyExclusions` 从火灾族**剔除**
  （见 `DisasterPrefabScanner.IsExcludedFromFamily`），
  并在探测结论里以「已排除（语义不符）」单列。**不**把它做成独立灾害
  （本模组的定位是自然灾害；车辆事故由游戏自身的 `AccidentVehicleSystem` 负责）。
* 顺带修掉一个潜在错配：`thunderstorm` 的关键字原本是 `"thunder,lightning,storm"`，
  裸 `storm` 会同时命中 `Hail Storm` 之类 ⇒ 已收窄为 `"thunder,lightning"`。


