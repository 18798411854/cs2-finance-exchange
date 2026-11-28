# 交易所建筑（交易中心）可行性研究

> 目标：为「天际线金融交易所」增加一个**可放置的交易中心建筑**，支持**等级**，**每城只能有一个**。
> 本报告只做研究，**未写任何产品代码、未启动游戏、未装机**。
> 所有结论都标注了证据来源（文件路径 / 反编译 IL / 命令输出）；**未验证的部分明确标为"需游戏内验证"**。

---

## 一、结论速览

| 情形 | 能不能做 | 依据 |
|---|---|---|
| **复用现有游戏建筑模型做"变体"**（新名字、新等级、新规则，**不需要任何 `.fbx`/贴图**） | ✅ **可行**（纯代码模组即可） | `PrefabSystem.DuplicatePrefab` + `AddPrefab` 都是 **public** 运行时 API，见 §三 |
| **全新美术模型**（自己建模） | ✅ 可行，**但必须走 Unity 资产管线** | 官方工具链 `Mod.targets` 要求 `CSII_UNITYMODPROJECTPATH`，见 §二 |
| **等级升级** | ⚠️ **服侍/独特建筑没有原生升级** | 全库**没有** `BuildingLevel` 类型；`BuildingCondition` 只按**区划类型**涨，见 §五 |
| **每城一个** | ⚠️ **原生不强制**，必须我们自己做 | `Game.Objects.UniqueObject` 的 5 处消费者里**没有放置工具**，见 §四 |
| **图标/缩略图** | ✅ **不需要美术** | 缩略图是 `thumbnail://ThumbnailCamera/<PrefabID>` **运行时渲染**，见 §七 |
| **建筑效果**（容量/额外标的/降费） | ✅ 纯运行时即可，**不需要 `Service` 组件** | 见 §六 |

**推荐路线（v1）**：**运行时变体 prefab**（复用游戏现有一座建筑模型）+ **多 prefab 表示等级** + **自家系统强制"每城一个"** + **效果全在运行时**。
玩家日后准备了美术，再把"变体"替换成真模型，**游戏逻辑与面板完全不用改**。

---

## 二、证据一：CS2 自定义建筑的官方打包路径（实况）

### 2.1 工具链里到底有什么

`D:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\`

| 项目 | 说明 |
|---|---|
| `UnityModsProject.zip`（33 条目） | **Unity 工程模板**：`Assets\Empty.unity`、`Packages\manifest.json`、`ProjectSettings\*`、`Packages\fi.colossal.core\Colossal.Core.dll` ⇒ 资产授权**必须在 Unity 里做** |
| `ColossalOrder.ModTemplate.1.0.0.nupkg`（17 条目） | **代码模组**模板：`content\Mod.cs`、`Setting.cs`、`ModTemplate.csproj`、`Properties\PublishConfiguration.xml`、`Thumbnail.png` ⇒ **没有**任何 Unity 工程/资产 |
| `Mod.props` / `Mod.targets` | MSBuild 集成：**代码模组 + Unity 工程** 的构建/部署/发布胶水 |
| `ModPostProcessor\`（exe + 若干 dll） | 后处理器 |
| `ModPublisher\`（exe + PDX*.dll） | 发布器（PDX Mods） |
| `ExampleAssets\*`（18 组） | 官方示例资产：`.fbx` + `_BaseColor/_Normal/_MaskMap/_ControlMask.png` + `settings.json` |
| `shared_assets_fallback\` | 共享贴图兜底（`Default_InteriorAtlas.png`、`EmbossedGlass01_*` 等） |

### 2.2 资产是怎么进游戏的（决定性证据）

`Mod.targets` 第 96 行（`ModPostProcessorConfig` target）：

```
"$(ModPostProcessorFullPath)" PostProcess "$(TargetPath)" -u "$(UnityModProjectFullPath)" \
    @(ReferencePath->'-r "%(Identity)"', ' ') -p Windows -p macOS -p Linux -d -v
```

* `$(TargetPath)` = 模组 dll；`-u $(UnityModProjectFullPath)` = **Unity 工程路径**（`CSII_UNITYMODPROJECTPATH`）。
* 同文件第 73–75 行：`CheckUnityModProjectPath` —— **路径不存在直接 Error 终止构建**。

⇒ **只要涉及资产（模型/贴图/资产 prefab），构建就必须有 Unity 工程**；纯代码模组的 `build-csharp.cmd` 走的是我们自己的 csproj（不引用 `Mod.targets`），所以从来不需要。

### 2.3 资产导入器的配置形态（美术交付格式）

`ExampleAssets\ExampleColorMaskFirehouse\settings.json`：

```json
{
  "sharedAssets": { "ExampleColorMaskFirehouse_LOD1_BaseColor.png": "...", ... },
  "LOD1": { "mode": "Skip" },
  "LOD2": { "mode": "Skip" }
}
```

⇒ 每个资产目录 = `<Name>.fbx`（+ `_LOD1.fbx` / `_LOD2.fbx`）+ 同名前缀贴图 + `settings.json`。
贴图后缀在示例里出现过的有：`_BaseColor`、`_Normal`、`_MaskMap`、`_ControlMask`、`_Emissive0..3`、`_EmissiveID0..3`、`_WindFlutterMap`；子网格后缀出现过 `_Win`（窗）、`_Gls`（玻璃）、`_Gra`（草）。

---

## 三、证据二：运行时 prefab API —— "变体建筑"路线的核心

### 3.1 `Game.Prefabs.PrefabSystem` 的公开方法（节选，全部 `[public]`）

| 方法 | 作用 |
|---|---|
| **`PrefabBase DuplicatePrefab(PrefabBase template, string name)`** | **复制一个已有 prefab（含模型/材质组件），改名并注册** |
| `bool AddPrefab(PrefabBase prefab, string parentName, PrefabBase parentPrefab, ComponentBase parentComponent)` | 把一个 prefab 注册进世界 |
| `void AddOrUpdatePrefab(PrefabBase prefab)` | 注册或刷新 |
| `void AddComponentData<T>(PrefabBase prefab, T componentData)` | 给 prefab 加组件数据 |
| `bool RemovePrefab(PrefabBase prefab)` | 移除 |
| `ContentPrefab GetOrCreateContentPrefab(string modId)` / `GetAvailableContentPrefabs()` | **给模组建"内容包"身份**（模组自制 prefab 的归属） |
| `void AddUnlockRequirement(PrefabBase unlocker, PrefabBase unlocked)` | 解锁关系 |
| `Entity GetEntity(PrefabBase prefab)` / `TryGetPrefab(...)` / `GetPrefabName(Entity)` | 双向查询 |

### 3.2 `DuplicatePrefab` 的完整 IL（只有 6 步）

```
IL_0002 callvirt PrefabBase::Clone(string)          // 深拷贝（见 3.3）
IL_0009 callvirt PrefabBase::Remove<ObsoleteIdentifiers>()
IL_0013 call   PrefabSystem::AddPrefab(clone, null, null, null)
IL_001A ret    clone
```

### 3.3 `PrefabBase.Clone(string newName)` 拷贝了什么

```
ScriptableObject::CreateInstance(this.GetType())            // 同类型新实例（如 BuildingPrefab）
JsonUtility::ToJson(this) → Colossal.Json.JSON.Load         // 序列化成 Variant
ProxyObject::Remove("components"); ProxyObject::Remove("m_NameOverride")
JsonUtility::FromJsonOverwrite(json, clone)                 // 拷走所有可序列化字段
set_name(newName ?? (原名 + " (copy)"))
foreach (component in this.components) clone.AddComponentFrom(component)   // 组件逐个复制
```

⇒ **模型/材质/几何/占地等全部组件都被复制过去**（`AddComponentFrom`），名字可自定义。
⇒ 这就是"**不提供 `.fbx` 也能有新建筑**"的技术依据。

`PrefabBase` 还有一批 public 便利方法，正好够我们改造变体：
`AddComponent<T>()` / `AddOrGetComponent(Type)` / `ReplaceComponentWith(...)` / `Remove(Type)` /
`TryGet<T>(out T)` / `Set` 之外还有 **`set_asset(PrefabAsset)`**（public！）与 **`get_thumbnailUrl()`**。

### 3.4 `AddPrefab` 内部做了什么（说明变体是"一等公民"）

```
收集所有 ComponentBase 的 GetPrefabComponents → HashSet<ComponentType>
if (IsUnlockable(prefab)) → 追加 UnlockRequirement + **Locked**
追加 Created + Updated
Entity e = EntityManager.CreateEntity(types)
SetComponentData(e, new PrefabData { m_Index = m_Prefabs.Count })
m_PrefabIndices[prefab.GetPrefabID(Hash128.Empty)] = m_Prefabs.Count
m_Prefabs.Add(prefab); m_Entities[prefab] = e
```

⇒ 变体拥有**真实的 prefab 实体、PrefabID、PrefabData 索引**，与内置 prefab 完全同权。

⚠️ **注意 `Locked`**：`IsUnlockable(prefab)` 为真时 `AddPrefab` 会给它挂 `Locked`（未解锁=隐藏/不可建）。
`IsUnlockable` 的实现是：类型是 `UnlockRequirementPrefab` → 直接 true；否则走 `IsUnlockableImpl`（看依赖/组件）。
**对策**：复制后显式处理解锁（`AddUnlockRequirement` 指向一个已解锁的 prefab，或禁用其 `Locked`），
否则变体可能"存在但建造菜单里看不到"。→ **需游戏内验证。**

---

## 四、「每城一个」怎么实现

### 4.1 `Game.Objects.UniqueObject` 是**标记**，不是**限制**（关键发现）

`Game.Prefabs.UniqueObject`（ComponentBase，**无字段**）的 `GetArchetypeComponents` 只做一件事：
`ReadWrite<Game.Objects.UniqueObject>()`。

全库 `UniqueObject>` 的 36 处调用点里，**消费者只有这些**：

| 消费者 | 用途 |
|---|---|
| `Game.UI.InGame.UniqueAssetTrackingSystem` | UI 统计"独特资产" |
| `Game.Notifications.MarkerCreateSystem` | 地图标记的图标种类 |
| `Game.Rendering.ObjectColorSystem` | 建筑颜色/状态着色分支 |
| `Game.Serialization.RequiredComponentSystem` | 必需组件校验表 |
| `Game.Achievements.AchievementTriggerSystem` | 成就触发条件 |

生产者（把 `UniqueObject` 挂到 archetype 上的）是建筑 ComponentBase 自己：
`FireStation` / `PoliceStation` / `Hospital` / `School` / `Prison` / `EmergencyShelter` / `GarbageFacility` / `WelfareOffice` / `AdministrationBuilding` / **`SignatureBuilding`**。

⇒ **`Game.Tools` 里一次都没有**：`Game.Tools.ObjectToolSystem`（放置工具）**不检查** `UniqueObject`。
⇒ **"每城一个"原生不强制**。它只是让 UI/着色/成就知道"这是个独特建筑"。

### 4.2 三个可选方案

| 方案 | 做法 | 优点 | 风险 |
|---|---|---|---|
| **A. 原生标记 + 菜单遮蔽**（推荐 v1） | 变体 prefab 挂 `UniqueObject`；我们的系统每 tick 数"该 prefab 的实例数"：**≥1 时给 prefab 实体启用 `Locked`**（`IEnableable`），0 时移除 | 纯游戏原生机制；建造菜单直接消失，玩家点不到 | `Locked` 是否真的隐藏菜单项**需游戏内验证**（`Locked` 被 `DevTreeUISystem`/`PrefabUISystem`/`MilestoneUISystem` 大量读取，方向一致但未实测） |
| **B. 事后纠正** | 每 tick 数实例；发现 >1 就发 `Game.Objects.Destroy` 事件拆掉多余那座（我们已掌握这条管线）+ 通知 | 一定生效，实现简单 | 玩家会看到"刚建好就被拆"，体验差；需退款/提示 |
| **C. 预填 `m_ForbidMultiple`** | 若变体保留 `ServiceUpgrade` 组件，它自带 `m_ForbidMultiple` 字段 | 原生字段 | 该字段语义面向**升级建筑**（`ServiceUpgrade`），对普通建筑是否生效**不确定** |

**推荐**：**A 为主 + B 兜底**（A 遮蔽菜单、B 处理"已经建了两座"的存档），并在面板/通知里明确提示。

### 4.3 计数怎么做（已有同款代码可复用）

我们在自然灾害模组里已经用同一种查询统计过建筑/树木
（`DisasterTargetSelector.CollectQuery`，`ComponentType.ReadOnly<Building>() + Exclude<Destroyed, Deleted, Temp>`）。
"数某 prefab 的实例"只要在该查询上加 `ReadOnly<PrefabRef>()` 比 `m_Prefab` 即可。

---

## 五、等级与升级

### 5.1 全库**没有** `BuildingLevel` 这种组件

`grep Level` 的结果里与建筑等级相关的只有：
`Game.Prefabs.LevelInfo{m_Value}`、`LevelUpResource{m_Level, m_ResourceStack[]}`、`LevelUpResourceData`、
`LevelStatistic`、`ZoneBuiltLevelUpdate{m_FromLevel, m_Squares, m_ToLevel, m_Zone}`。

`ZoneBuiltLevelUpdate` 的字段里有 `m_Squares`（面积）→ 这是**区划统计/遥测**结构，不是升级驱动。

### 5.2 现状机制：等级 = **区划建筑**按 `BuildingCondition` 涨

* `Game.Buildings.BuildingCondition{ int m_Condition }`（每栋建筑一个）
* `Game.Buildings.BuildingUtils::GetBuildingConditionChange(AreaType, BuildingConfigurationData)`
  → 读 `BuildingConfigurationData.m_BuildingConditionIncrement`（`int3`，**按区划类型分三档**）
* `Game.Simulation.BuildingUpkeepSystem/BuildingUpkeepJob` → 读 `m_BuildingConditionDecrement`（维护费不缴就掉）
* `BuildingConfigurationData` 里还有 `m_LevelUpNotification` / `m_LevelingBuildingNotificationPrefab`（升级提示）

⇒ **条件值只对"有区划类型（AreaType）"的成长型建筑增长**。
玩家手动放置的服务/独特建筑**没有区划类型** ⇒ **不会原生涨级、也不会原生升级**。

### 5.3 三条可选方案

| 方案 | 做法 | 优点 | 风险 / 代价 |
|---|---|---|---|
| **① 多 prefab（推荐 v1）** | L1..L5 各一个变体 prefab（同模型、不同 `m_LotSize`/服务参数/名字） | 完全原生、建造菜单直接可选、无运行时替换 | 玩家要手动拆旧建新（或用我们的面板"升级"按钮做**受控替换**） |
| **② `ServiceUpgrade` 挂靠**（原生"扩建"） | L1 为主楼；L2/L3 做成 `ServiceUpgrade` 的升级建筑，贴在旁边（`m_MaxPlacementDistance`/`m_MaxPlacementOffset`/`m_UpgradeCost`/`m_ForbidMultiple`），由 `Game.Buildings.ServiceUpgradeSystem` 记进主楼的 `InstalledUpgrade` buffer | **100% 原生**（消防局扩建就是这套）；视觉上是"加建"，很自然 | 玩家要在旁边**另放**一座；等级不是一个数字而是"附件" |
| **③ 运行时等级** | 只有一座建筑；等级存在我们自己的存档里，面板显示"等级 N"，效果按 N 缩放 | 零风险、零美术、面板体验最好 | **视觉上不升级**（模型不变）；玩家会问"为什么等级变了楼没变" |

**推荐**：v1 用 **③ 运行时等级**（零风险、先把机制跑通）+ 面板里明确写"等级提升改变效果，模型变化待美术资源"；
若玩家更看重"看得见的升级"，改用 **② ServiceUpgrade 挂靠**（原生、可后续无缝换美术）。

### 5.4 若日后要给"看得见的升级"

`BuildingPrefab` 自带 `m_LotWidth` / `m_LotDepth`（占地格数），`BuildingData{m_LotSize(int2), m_Flags(BuildingFlags)}`。
`BuildingFlags` 里有 `RequireRoad` / `CanBeOnRoad` / `CanBeRoadSide` / `HasWaterNode` / `HasSewageNode` /
`HasLowVoltageNode` / `LeftAccess|RightAccess|BackAccess` 等 **22 个标志** —— 变体可以逐级改占地与朝向接入规则。

---

## 六、服务与效果：可以完全绕开 `Service` 组件

* `Game.Prefabs.ServiceObject{ ServicePrefab m_Service }` 只是**可选**的 ComponentBase（挂上才会有 `ServiceObjectData{m_Service}`）。
* 我们的效果（交易所容量 / 额外标的 / 降低交易费用）**不需要**服务覆盖：
  只要每 tick 查"城市里是否存在我们的 prefab 实例"，就能把效果喂给交易所领域层。
* **已有先例**：自然灾害模组已经这么干 —— `DisasterRuntimeSystem` 每 tick 查询世界实体并写领域层。

⇒ **建筑 = 一个"存在性标记"**，效果在我们的系统里算。**不需要 `Service`、不需要覆盖范围、不需要工人**（也可选加）。

---

## 七、图标 / 缩略图：不需要美术

`PrefabBase.get_thumbnailUrl()` 的完整 IL：

```
"thumbnail://ThumbnailCamera/" + GetPrefabID(Hash128.Empty).ToUrlSegment()
```

⇒ 缩略图是**游戏用缩略图相机实时渲染那个 prefab 的模型**，按 PrefabID 缓存
（`Game.UI.Thumbnails.ThumbnailCache` / `ThumbnailKey` / `GameUIResourceHandler/<TryThumbnailRequestAsync>`）。
**变体复用了原模型 ⇒ 缩略图自动就有了**，与美术无关。

另一个相关点：`PrefabBase` 有 `public set_asset(PrefabAsset)` 与 `get_uiTag()`；若某个 UI 走"资产图"而不是缩略图相机，
把 `asset` 指回模板的 `PrefabAsset` 即可复用同一张图。

---

## 八、存档风险（本方案最大的技术风险，必须说清）

`PrefabSystem.Serialize/Deserialize` 的 IL 显示：

* **Serialize**：只写 `m_Prefabs.Count` 与每项的 `PrefabID`（`IWriter::Write<PrefabID>` ×2），
  **不写 prefab 定义本身**；
* **Deserialize**：读进 `m_LoadedIndexData`（索引→PrefabID 的**重映射表**），并把匹配不上的记到
  `m_LoadedObsoleteIDs` / `AddObsoleteID(...)`。

⇒ 存档里的建筑引用的是 **PrefabID**。**运行时造的 prefab 必须在读存档之前就存在，且 PrefabID 相同**，
否则那座建筑在载入时会被当成"已废弃 prefab"处理（很可能消失或变成无效对象）。

**缓解措施（必须做）**：
1. prefab **在模组加载时就确定性创建**（`OnLoad` 里，早于任何存档读取），名字**固定不变**；
2. `PrefabID` 由 `GetPrefabID(Hash128)` 派生 ⇒ **不要改名、不要改派生逻辑**；
3. 变体的"等级"若用多 prefab，则**每一级都要在加载时按固定顺序建**（保证 ID 一致）；
4. 上线前必须做 **建 → 存档 → 读档** 的回归测试（→ **需游戏内验证**）。

---

## 九、最小实施步骤（v1：运行时变体，纯代码模组）

> **结论：这条路线不需要 Unity、不需要 `.fbx`、不需要 `ModPostProcessor`。**
> 它是"代码模组"能力的直接延伸，与现有四个模组同构。

### 9.1 文件清单（新建 `subprojects\ExchangeBuilding\`，照抄现有工程结构）

```
src\Domain\                     纯 C#（C#5，旧 csc.exe）—— 等级/容量/效果纯函数 + 单测
  BuildingLevelRules.cs           等级 → 容量/额外标的/费率折扣
  BuildingCatalog.cs              L1..L5 的名称/占地/成本/解锁里程碑
src\Game\
  ExchangeBuildingPrefabs.cs      【核心】模板挑选 + DuplicatePrefab + 改造 + AddPrefab
  BuildingPresenceSystem.cs       数实例、维护"是否存在"、强制每城一个（§4 方案 A+B）
  ExchangeBuildingRuntimeSystem.cs效果下发到交易所领域层
  MarketBridge.cs                 （复用现有反射桥接）
src\UI\ / src\Settings\           面板与设置（复用自然灾害模组的写法）
ui\src\exchangebuilding\          React 面板（Cohtml 约束同前）
tests\ tools\ docs\               同现有结构
```

### 9.2 核心代码骨架（约 30 行，全部用已证实的 public API）

```csharp
// 1) 挑一个游戏现成的建筑作模板（按 BuildingPrefab + 名称/服务筛）
PrefabBase template = /* 例如某座行政/办公类 BuildingPrefab */;

// 2) 复制 → 改名（这一步就把模型/材质/占地全带过来了）
PrefabBase variant = m_PrefabSystem.DuplicatePrefab(template, "ExchangeTradingCenter_L1");

// 3) 改造：占地、名称本地化、独特标记、解锁
BuildingPrefab building = variant as BuildingPrefab;
building.m_LotWidth  = 6;   // 6 格
building.m_LotDepth  = 4;   // 4 格
variant.AddOrGetComponent<Game.Prefabs.UniqueObject>();      // 每城一个的"标记"
variant.AddComponent<Game.Prefabs.ExchangeBuildingTag>()?    // ← 不可行：自定义组件必须有游戏侧实现
// 4) 注册
m_PrefabSystem.AddPrefab(variant, null, null, null);
// 5) 解锁（否则可能被挂 Locked 而看不见）
m_PrefabSystem.AddUnlockRequirement(/*某个已解锁的 prefab*/, variant);
```

⚠️ **重要限制**：**不能**凭空创建一个游戏不认识的 `ComponentBase` 子类来"打标签"
（类型必须在 Game.dll 里）。识别我们的建筑靠 **PrefabID / prefab 名字 / prefab 实体** 三者之一比对即可，
不需要自定义组件。（同理也不需要自定义 ECS 组件挂在建筑上——我们只读建筑，不写它。）

### 9.3 需要改哪些 JSON / 配置

| 文件 | 要不要改 | 说明 |
|---|---|---|
| `ui\mod.json` | 改 | 新模组 id / 名称 / 版本；**不加 dependencies**（保持独立） |
| `mod.json` 里的 `isCodeMod` | 保持 `true` | 纯代码模组 |
| `settings.json`（资产导入器侧车） | **不需要** | 只有做真模型时才需要（见 §10） |
| `Properties\PublishConfiguration.xml` | 发布时才需要 | 模板 nupkg 里有样例 |
| `Directory.Build.props`（仓库根） | 不需要 | 已有 `CSII_MANAGEDPATH` 探测 |

### 9.4 等级命名与本地化

等级名称走我们自己的语言包（`IDictionarySource`），**不要**去改游戏内置 prefab 的本地化键，
否则会影响所有城市。`PrefabBase.name` 用固定 ASCII 标识（如 `ExchangeTradingCenter_L3`），
显示名由我们的 UI/面板负责。

---

## 十、需要美术提供的资源清单（仅在"换真模型"时才需要）

| 项 | 规格 | 依据 |
|---|---|---|
| 模型 | `.fbx`，**含 LOD1/LOD2**（`_LOD1.fbx` / `_LOD2.fbx` 命名） | `ExampleAssets\*` 实况 |
| 贴图 | `_BaseColor`、`_Normal`、`_MaskMap`、`_ControlMask`（PNG，与 fbx 同名前缀） | 同上 |
| 可选贴图 | `_Emissive0..3` + `_EmissiveID0..3`（灯光窗）、`_WindFlutterMap`（植物） | `ExampleEmissiveUfoSign` / `ExampleAgingTree` |
| 可分子网格 | `_Win`（窗）、`_Gls`（玻璃）、`_Gra`（草） | `ExampleColorMaskFirehouse` |
| 占地 | **按格**：`m_LotWidth × m_LotDepth`（1 格 = 8m） | `BuildingData.m_LotSize` 是 `int2`，`BuildingPrefab.m_LotWidth/m_LotDepth` 是 `int` |
| 朝向/接入 | 是否需要道路、水电接入、左右/后门 | `BuildingFlags` 的 22 个标志 |
| 缩略图 | **不需要单独出图** | 缩略图是运行时渲染（§七） |
| 每级一个模型 | **建议**：L1/L2/L3 各一套（或 L1 一套 + 升级扩建件） | §5 |

**给美术的一句话需求**：`L1 交易中心：占地 6×4 格 ≈ 48m×32m，含 LOD1/LOD2，贴图按 _BaseColor/_Normal/_MaskMap/_ControlMask 命名；进阶 L2/L3 可做外立面/加建差异。`

---

## 十一、必须游戏内验证的 5 件事（我不能替你验证）

| # | 待验证 | 影响 |
|---|---|---|
| 1 | 运行时 `DuplicatePrefab`+`AddPrefab` 后，建筑**出现在建造菜单并可正常放置**（占地/道路接入正常） | 整条路线是否成立 |
| 2 | `PrefabSystem` 给变体挂的 `Locked` 是否导致菜单不可见；`AddUnlockRequirement` 是否解除 | 需不需要额外解锁处理 |
| 3 | **给 prefab 实体启用/禁用 `Locked`**（IEnableable）是否真的隐藏/恢复菜单项 | §4 方案 A 能否成立 |
| 4 | 建 → **存档 → 读档** 后建筑是否仍在（PrefabID 重映射） | 存档安全（§八） |
| 5 | 变体的**缩略图**是否正常渲染、`分配名/描述` 在 UI 里是否可读 | 观感 |

建议的验证顺序：先做 1（只建一座、不存档），通过后立刻做 4（存档安全），再做 2/3（每城一个的体验）。

---

## 十二、需要决策的点

1. **v1 走"运行时变体"**（零美术、立刻可做、但外观只是复用了某座现有建筑）—— 你确认吗？
2. 若走变体：**模板建筑选哪一座**？（影响外观与占地；`SignatureBuilding`/行政类比较像"地标"，办公类比较像"交易所"）
3. **等级表现**：`③ 运行时等级`（推荐 v1，模型不变）还是 `② ServiceUpgrade 挂靠`（原生可见升级）还是 `① 多 prefab 手动升级`？
4. **"每城一个"的强度**：A 只屏蔽菜单（玩家可能用旧存档带进来的第二座）／ B 发现多座就自动拆除（有提示）／ **A+B**（推荐）。
5. **建筑效果**具体要什么（容量 +?、额外标的 +?、费率折扣 ?%）—— 这决定 `BuildingLevelRules` 的参数表。
