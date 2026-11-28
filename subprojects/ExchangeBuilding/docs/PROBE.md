# 交易所建筑「只读探针」说明（ExchangeBuilding）

> **这不是产品模组。** 它只验证可行性报告 §十一 里的 5 个待验证项，**从不放置建筑**。
> 正式实现（变体 + 等级 + 每城一个 + 两条效果）要等这份探针报告确认通过后才开始。

---

## 一、它到底做什么（4 步，每步都写日志）

| 步 | 动作 | 回答哪个问题 |
|---|---|---|
| ① | 用 `<BuildingData>` + `<PrefabData>` 查询枚举**全部建筑 prefab**，记录名字 / 占地格数 / 模型高度 / 是否服务建筑 / 独特建筑 / 升级件 / 签名建筑 | 有没有合适模板？游戏里到底有哪些建筑 prefab？ |
| ② | 按 `src\Domain\ProbeRules.cs` 的**纯函数**规则打分挑一个模板（占地为主、办公气质与高等级加分、排除服务/独特/签名/升级件） | 模板是谁？多大？多高？ |
| ③ | `PrefabSystem.DuplicatePrefab(template, "ExchangeTradingCenter_Probe")` → 内部完成 `AddPrefab`；然后回读 `Entity` / `PrefabData.Index` / 占地 / 高度 / `IsAvailable` / `thumbnailUrl` / `Locked` | 运行时能不能造出新 prefab？菜单可见吗？缩略图有吗？ |
| ④ | `Locked` 开关实验：手动 `AddComponent<Locked>`（若不存在）→ 启用 **10 秒** → 恢复 | 「有 1 座就遮蔽菜单」方案能不能成立？ |

**安全边界**：
* 绝不创建建筑实体 ⇒ **不往存档里写建筑**；
* 不修改任何已有 prefab；
* 只新增 **1 个** prefab（`ExchangeTradingCenter_Probe`），且不放置。

---

## 二、怎么跑（作者执行）

1. `subprojects\ExchangeBuilding\build-csharp.cmd` 构建（已通过，0 警告 0 错误）。
2. 把 `dist\ExchangeBuilding\` 装成第 5 个本地模组并启用（**建议在一份可丢弃的存档上测**）。
3. 进城市，**先把建造菜单打开**（停在"服务/办公"任意页都行），再观察日志。
4. 日志文件：`<用户目录>\Logs\ExchangeBuilding.Mod.log`。

可调设置（游戏设置页 → 模组 → 交易所建筑（探针））：

| 设置 | 默认 | 说明 |
|---|---|---|
| 启用探针 | 开 | 关掉则完全不运行 |
| 执行 prefab 复制与注册 | 开 | 关掉只做枚举（不新增 prefab） |
| 执行 Locked 开关实验 | 开 | 关掉则不做第 ④ 步 |
| 日志列出候选数 | 40 | 按分数从高到低列多少个候选（0 = 不列） |

---

## 三、日志应该长什么样（**这是预测，不是实测**）

以下是**预期**结构，用来和真实日志对照；真实日志以你跑出来的为准。
（预测依据：`DuplicatePrefab` = `Clone` + `AddPrefab` 的 IL，见 `docs\FEASIBILITY.md` §三。）

```
==================== ① 建筑 prefab 枚举 ====================
枚举到建筑 prefab 共 N 个（可参与挑选的候选 M 个）
==================== 候选明细（按分数从高到低，前 40 个；* = 可用） ====================
* OfficeHigh01_L5_6x6 | 占地 6x6 (36 格²) | 高 ??.? m | service=0 unique=0 upgrade=0 signature=0 | score=...
  ...
可用候选合计 M 个（已列 40 个）
==================== ② 模板挑选结论 ====================
模板 prefab 名 : OfficeHigh01_L5_6x6
占地           : 6 x 6 格 (36 格² ≈ 48m x 32m)
模型高度       : ??.? m
...
==================== ③ 复制 prefab + 注册 ====================
模板类型       : Game.Prefabs.BuildingPrefab
DuplicatePrefab 成功，耗时 ? ms
新 prefab 名字 : ExchangeTradingCenter_Probe（改名成功 = 是）
新 prefab 实体 : Entity(Index=?, Version=?)
IsAvailable    : True/False
thumbnailUrl   : thumbnail://ThumbnailCamera/<PrefabID>
Locked 组件存在: True/False
==================== ④ Locked 开关实验（请同时打开建造菜单观察） ====================
t+0s  已把 Locked 设为 **启用**（成功=True）。若「遮蔽菜单」方案成立，此刻建造菜单里该项应**消失**。
t+10s 已把 Locked 恢复为 **禁用**（成功=True）。此刻建造菜单里该项应**重新出现**。
```

---

## 四、5 个待验证项在这份日志里怎么判读

| # | 待验证 | 判读依据（看日志 + 菜单） |
|---|---|---|
| 1 | 运行时 prefab 能否造出来 | 第 ③ 步 `DuplicatePrefab 成功` 且 `新 prefab 实体 = Entity(...)` 非空；菜单里能看到 `ExchangeTradingCenter_Probe` |
| 2 | `Locked` 是否导致菜单不可见；能否解除 | 看 `Locked 组件存在` / `Locked 当前启用`；**关键看菜单**：t+0s 消失、t+10s 出现 ⇒ 方案 A 成立 |
| 3 | 给 prefab 实体启用/禁用 `Locked` 能否真的控制可见性 | 同 #2；日志里 `成功=True` 证明 ECS 层面确实切换了 |
| 4 | 存档安全（PrefabID 重映射） | 探针本身不放置，所以这轮**不测**；正式实现阶段单独做「建→存档→读档」回归 |
| 5 | 缩略图是否正常 | `thumbnailUrl` 非空 = 游戏会用缩略图相机渲染该模型；是否真出图要看菜单里的图标 |

---

## 五、已知风险 / 注意事项

* **新增的 prefab 会出现在建造菜单里**（除非 `Locked` 生效）。验证完请关掉本模组；
  它不放置建筑，所以不会在城市里留下任何东西。
* 若在**有该 prefab 的会话里存档**，存档会记录一个多出来的 PrefabID。
  游戏的 `PrefabSystem.Deserialize` 对未知 ID 有 `m_LoadedObsoleteIDs` 兜底，
  预期无害，但**建议在可丢弃的存档上测**（这条也是正式实现阶段必须压测的点）。
* 本探针**不会**做：放置、升级、拆除、修改任何已有 prefab、读写玩家资产。
* 平台差异：Windows/macOS/Linux 都有 `PrefabSystem.DuplicatePrefab`，本探针只在 Windows 侧验证。

---

## 六、模板选择的离线依据（不需要跑游戏就能确认的部分）

`Locale.cok` 的 `Assets.NAME[...]` 实测清单里：

* `OfficeHigh01_L{1..5}_{2x2,2x4,3x2,3x4,3x5,3x6,4x4,4x6,5x3,5x5,6x4,6x6}` —— **60 个可成长办公楼变体**；
  最大占地 `6x6 = 36 格²`，等级越高越稀有 ⇒ 符合"占地大 + 城里通常只有少量"。
* 机构类建筑存在但**都带独特功能/任务依赖**，因此被 `ProbeRules` 主动排除：
  `ServiceBuildingCentralBank` / `CentralBank01` / `ServiceBuildingCityHall` / `CityHall01`
  / `University01 Extension Wing` / `TechnicalUniversity01 Workshop Upgrade` / `CentralInvestigationBureau01` ……

⇒ 预期模板 = **`OfficeHigh01_L5_6x6`**（占地 6×6 = 36 格² ≈ 48m×32m）。
**模型高度无法离线取得**（在资产包里），由探针第 ① 步从 `ObjectGeometryData.m_Size.y` 读出并写日志。
若枚举结果里它不是最优（例如根本没有 `PrefabData` 组合），探针会按分数自动改选并在日志里写明"与预期一致: 否"。

---

# 第二轮（第一轮实测后的修正）

## 第一轮暴露的两个问题

| 问题 | 实测现象 | 根因 | 本轮修法 |
|---|---|---|---|
| **几何丢失** | 克隆体 `占地 0 x 0`、`高度 0.0 m` | `AddPrefab` 只用 `ComponentType[]` **建实体**并写 `PrefabData`，**不把组件数据从模板拷过来**；`Clone` 拷的是 prefab 上的 `ComponentBase` 对象，其 `LateInitialize/Initialize` 属于资产加载路径，运行时不跑 | ③b 三层修复（见下） |
| **模板选错** | 选中了 **26860 格² 的轮斗挖掘机** | ① `Locale.cok` 的 `Assets.NAME[...]` 是**显示名**，不是 ECS prefab 名；② 打分 "占地×100" 让巨型工业压倒办公楼 | ② 占地上限 96 格² + 目标区间 + **名字必须有办公气质** |

## ③b 几何 / 资产修复：三层，逐层写日志

| 层 | 调用 | 说明 |
|---|---|---|
| 1 | `clone.asset = template.asset` | `PrefabBase.set_asset` 是 public。让渲染/缩略图有资产可依（`CopyAsset` 可关） |
| 2 | `EntityManager.CopyEntities([模板], [克隆])` | 一次拷全部组件数据（含 buffer）。**archetype 不一致会抛**（`AddPrefab` 额外加了 `Created/Updated`），所以 try/catch；该方法在本版标了 `[Obsolete]`（提示改用 `Instantiate`），但实体必须由 `AddPrefab` 创建（只有它会注册进 `m_Entities`/`m_PrefabIndices`），所以仍用它 |
| 3 | 显式写 `BuildingData` + `ObjectGeometryData` | 兜底，保证**占地与高度一定非 0** |

日志里会出现三段回读，正好区分「回读太早」与「根本没拷」：

```
回读（注册后立即）  : 占地 ... 高 ...      ← 第一轮这里就是 0x0 / 0.0
回读（CopyEntities 后）: 占地 ... 高 ...
回读（修复后立即）  : 占地 ... 高 ...
==================== ③c 下一帧回读（确认不是「回读太早」） ====================
回读（+2 帧）       : 占地 ... 高 ...
占地是否为 0        : 否 ✓ / 是 ✗
高度是否为 0        : 否 ✓ / 是 ✗
```

## 模板挑选规则（改后）

| 规则 | 值 |
|---|---|
| 占地 | **20 ~ 96 格²**（≈5×4 ~ 10×10），越接近 **48** 越好（每差 1 格² 扣 10 分） |
| 高度 | 优先 **30 ~ 80 m**（区间加分，**不是越高越好** —— 第一轮就是"越大越好"带偏的） |
| 名字 | 必须含 `Office / Commercial / Finance / Financial / Bank / Trade / Corporate / Headquarter / Tower / Exchange`；一个都没有才退化为任意可用候选（日志写明） |
| 排除 | 服务/独特/签名/升级件 + **重工业与交通设施**（`Excavator/Mine/Oil/Farm/Forest/Industry/Warehouse/Factory/Airport/Port/Station/Water/Power…`） |

日志新增一节 **「真实 prefab 名清单（按占地降序）」**，直接把游戏里真实的 prefab 名打出来，供人工核对
（第一轮就是被"显示名 ≠ prefab 名"坑的）。

## 第二轮要看的四条

1. `③c` 的 `占地是否为 0` / `高度是否为 0` 是否都变成 **否 ✓**；
2. `②` 里的模板名是否**不含** Excavator/Mine/Airport 这类，且占地落在 20~96；
3. `真实 prefab 名清单` 里有没有理想的办公楼 prefab（名字带 Office/Commercial）；
4. `thumbnailUrl` 是否随新模板仍然非空。