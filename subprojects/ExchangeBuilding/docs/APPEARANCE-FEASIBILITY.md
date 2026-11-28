# 外观改造可行性调查：把交易中心做成「上海证券交易所」的样子

> 调查结论（先说答案）：
> **路线 A 现在走不了**（本机没有 Unity，也没有许可证；且外观必须经 Unity 打资产包）；
> **路线 B 可以立刻做**（复用游戏里"圆形/穹顶/大体量"的可放置建筑，零美术、当天可测）；
> **路线 C 是保底**（保持现状 + 你给模型，我按规格接）。
>
> **推荐：先 B，玩家在游戏里挑外观 → 满意就收工；只有确实要"一眼就是上交所"，再走 A（需要装 Unity）。**

---

## 路线 A：程序化生成模型（不依赖美术，但依赖 Unity）

### A1. 本机 Unity 现状 —— **未安装**

实测（`C:\Program Files\Unity*`、`C:\Program Files (x86)\Unity`、`%LOCALAPPDATA%\Unity`、
`%LOCALAPPDATA%\Programs\Unity Hub`、`%APPDATA%\UnityHub`、`D:\Unity`、`D:\Program Files\Unity`，
以及 `C:\Program Files` / `C:\Program Files (x86)` / `D:\` 下三层递归找 `Unity.exe` 与 `Unity Hub.exe`）：

| 检查项 | 结果 |
|---|---|
| `Unity.exe` | **未找到** |
| `Unity Hub.exe` | **未找到** |
| `C:\ProgramData\Unity`（许可证目录） | **不存在** |
| `UNITY_*` 环境变量 | **无** |

⇒ **硬障碍 #1：没有编辑器，也没有激活的许可证。**

### A2. 工具链要求（游戏自带，已确认存在）

| 项 | 实测 |
|---|---|
| 工具链目录 | `…\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\` |
| `Mod.targets` | 存在（37 KB） |
| `UnityModsProject.zip` | 存在（67 KB，内含 `ProjectSettings\`、`Packages\manifest.json`、`Packages\fi.colossal.core\`） |
| **所需 Unity 版本** | **2022.3.62f2**（`ProjectSettings\ProjectVersion.txt`：`m_EditorVersion: 2022.3.62f2`） |
| 后处理命令（`Mod.targets` 第 96 行） | `ModPostProcessor PostProcess <TargetPath> -u <UnityModProjectPath> -r <refs…> -p Windows -p macOS -p Linux -d -v` |
| 构建前置校验（第 73–79 行） | 若 `UnityModProjectPath` 不存在 ⇒ **直接 Error 中断构建** |

**关键结论**：`-u "$(UnityModProjectPath)"` 传的是**一个 Unity 工程目录**。也就是说，
外观（网格/材质/prefab）必须在 Unity 里做成资产，再由 `ModPostProcessor` 打包进模组资产库（`.cok`），
**游戏不会在运行时读 `.obj/.fbx`**。

⇒ **硬障碍 #2：哪怕用代码生成网格，也必须在 Unity 里导入 + 打 AssetBundle，绕不开编辑器。**

### A3. 若安装 Unity，最小步骤（估算）

| 步 | 做什么 | 预计 |
|---|---|---|
| 1 | 装 Unity Hub + **Unity 2022.3.62f2**（必须这个版本，别的版本打出的包可能不被识别） | 下载 ~5 GB，约 40–90 分钟 |
| 2 | 用 `UnityModsProject.zip` 解出的模板建工程（自带 `fi.colossal.core` 依赖） | 10 分钟 |
| 3 | 生成网格：代码里用圆柱 + 半球 + 方块拼（`GameObject.CreatePrimitive` 或写 `Mesh` 顶点）→ 存成 prefab；**代码生成完全可行**，不需要 Blender | 1–3 小时（含调比例、UV） |
| 4 | 配材质/贴图（可先用纯色 + 简单玻璃材质，"像上交所"主要靠**圆形主体 + 穹顶 + 基座**的轮廓） | 1–2 小时 |
| 5 | 在 `Mod.targets` 里指好 `UnityModProjectPath`，跑 `build-csharp.cmd` 让 `ModPostProcessor` 打进资产库 | 30 分钟（第一次容易卡在资产引用/打包路径） |
| 6 | 把模组的模板挑选从"复用现成建筑"改成"用我们自己的 prefab" | 1 小时 |
| **合计** | | **约 1–2 个工作日**（顺利的话 4–6 小时能出第一个能放的版本） |

### A4. 硬障碍汇总

1. **没有 Unity，也没有许可证**（免费 Personal 许可需要登录 Unity 账号 + Hub 激活）。
2. **必须用 2022.3.62f2**（版本不符可能打不出可加载的资产包）。
3. **必须走 Unity 打资产包**，不能用运行时加载 `.obj`。
4. 需要有人**在 Unity 里**完成第 3–5 步（我可以写生成网格的 C# 脚本，但跑它的必须是 Unity 编辑器）。

---

## 路线 B：找游戏自带"像上交所"的建筑当模板（零美术，立刻可做）

### B1. 已确认的可用性判据（前一轮实测）

| 必须满足 | 判据 |
|---|---|
| 能手动放置 | 有 `PlaceableObjectData`，且**没有** `SpawnableBuildingData` |
| 菜单里有位置 | `UIObjectData.m_Group != Entity.Null` |
| 不带解锁任务 | 不带 `SignatureBuildingData`（带了要额外解锁流程，玩家可能放不出来） |
| 无独特功能 | 不带 `UniqueObject` / `ServiceUpgradeData` |

### B2. 前 5 个候选（**按名字语义挑的，外观需在游戏里目视确认**）

> ⚠️ 诚实说明：网格在游戏的资产包（`.cok`）里，**离线无法判断哪个模型是圆形/穹顶**。
> 下表的"外观描述"是**按名字推断**的，不是看过模型。要确认必须进游戏看（或用下面的探针清单逐个看）。

| # | 名字线索（Locale 实测存在） | 为什么像 | 需现场确认 |
|---|---|---|---|
| 1 | **天文台类**（Locale 中出现 2 次"天文台"） | 天文台几乎必然是**穹顶**（观测圆顶），轮廓最接近"圆顶 + 基座" | 是否 signature/unique（天文台常是独特建筑 ⇒ 可能不可用） |
| 2 | **体育馆 / 竞技场类**（"体育馆" 5 次；另实测存在 `IceflakeArena01` 这类场馆 prefab 名） | 场馆是**大跨度圆形/椭圆**体量，穹顶感强 | 多半带 `ServiceObjectData`（体育服务）与 signature |
| 3 | **体育场类**（"体育场" 10 次） | 同上，体量更大、更"标志性" | 占地可能超过 96 格²（超了要放宽上限） |
| 4 | **剧院/歌剧院类**（"剧院" 3 次） | 歌剧院常见**穹顶 + 柱廊**，气质比体育馆更"金融交易所" | 是否 signature（多为地标） |
| 5 | **环形/圆形广场类**（"环形" 14 次、"圆形" 10 次；这组多数是**环岛**，需筛出"广场/园地"而非道路环岛） | 圆形基座直接可用 | 环岛是网络（net）不是建筑，必须筛掉 |

**备选第 6**：`博物馆/展览类`（"展览" 1 次）—— 常有穹顶中庭。

### B3. 怎么把"名字线索"变成"确定答案"（本轮已加工具）

探针新增一节日志，**只列可手动放置的建筑**，让作者/玩家在游戏里逐个看：

```
==================== 外观候选（可手动放置的建筑，按占地降序，前 40 个） ====================
口径：有 PlaceableObjectData 且无 SpawnableBuildingData（不是区划建筑）
  1. <prefab 名> | 占地 8x8 (64 格²) | 高 42.0 m | signature | service
  2. …
可手动放置的建筑合计 N 个
```

挑中心仪的之后，把 **prefab 名**发我，我改一处常量即可：
* 现在选模板是"按规则打分择优"；要**指定**模板，只需在 `BuildingRules.PickBest` 前加一个"优先精确匹配名"的分支
  （或加一个设置项 `PreferredTemplateName`）——**改动 < 30 行，当天可交付**。

### B4. 如果最像的那个带 `Signature`：能否"派生后剥掉"？

* **可以派生**（`DuplicatePrefab` 不看 signature），克隆体会继承 `SignatureBuildingData`
  ⇒ 它仍被当作签名建筑，可能出现在"标志性建筑"菜单里并需要解锁。
* **能不能剥掉**：风险高、不建议。
  1. `SignatureBuildingData` 在 prefab 上既有 **ECS 组件**，也有对应的 **`ComponentBase`（`SignatureBuilding`）**；
     `PrefabSystem` 重建 prefab 时以 `ComponentBase` 清单为准 ⇒ 只删 ECS 组件**不保证**生效；
  2. `PrefabBase` 没有公开的"移除组件"API（只有 `AddComponentData<T>` / `AddUnlockRequirement`），
     要用反射去动 `m_Components` 列表 ⇒ 一旦格式不合会**破坏 prefab 序列化**；
  3. 即使剥掉，signature 往往还牵着**解锁条件与成就**（`UnlockRequirement`/成就触发器），漏一个就会出现"能放但解锁条件永远不满足"。
* **结论**：带 signature 的候选**默认排除**；若玩家坚持要那个外形，我宁可走路线 A 也不剥 signature。

---

## 路线 C：保持现状 + 你给模型（保底）

如果 B 挑不到满意外观、A 又不装 Unity：

1. README 写明"要真上交所外观需要玩家提供模型"。
2. 给出**模型规格清单**（我们已有现成模板可参照）：

| 项 | 要求 |
|---|---|
| 格式 | `.fbx`（首选）或 `.obj`；单位 **米**，Y 轴朝上 |
| 尺寸 | 占地 **6×6 ~ 8×8 格**（1 格 ≈ 8 m ⇒ **48×48 m ~ 64×64 m**），主体高度 **35–60 m**，穹顶不要超过 80 m |
| 原点/朝向 | 原点在**底面中心**，正面朝 **+Z** |
| 三角面 | 主体 ≤ 20k tris（CS2 单栋建筑量级）；穹顶可用半球 16–24 段 |
| LOD | 建议 3 级：LOD0（近）/ LOD1（中，≤30%）/ LOD2（远，≤10%） |
| 贴图 | 1–2 张 2048×2048 PBR（Albedo + 可选 Normal/Mask），PNG/TGA |
| 材质 | 玻璃幕墙 + 金属穹顶各一个材质槽即可 |
| 不要包含 | 不要自带场景相机/灯光/动画；不要用第三方着色器（游戏只认 Colossal 的标准着色器） |

给我模型后，我仍需要**一次 Unity 打包**（路线 A 的第 5 步）才能进游戏 —— 所以"你出模型"能省掉建模时间，但**省不掉 Unity**。

---

## 三条路线对比（能不能 / 要多久 / 要什么）

| 路线 | 能不能 | 要多久 | 要什么 | 风险 |
|---|---|---|---|---|
| **A 程序化生成** | **能**，但本机现在不能 | 装 Unity 后 **4–6 小时**出首版，1–2 天完善 | Unity Hub + **2022.3.62f2** + 免费许可证 + 我写的生成脚本 | 中：资产打包第一次容易卡；外观是"几何像"不是"真上交所" |
| **B 复用现成建筑** | **能，立刻** | **当天**（挑完 → 改 30 行 → 你测） | 玩家在游戏里看一圈，报一个 prefab 名 | 低：外观只"神似"；最像的可能是 signature（要排除） |
| **C 保底** | **能** | 拿到模型后 1 天（+Unity 打包） | 玩家提供 `.fbx`（规格见上）+ 一次 Unity 打包 | 低，但依赖美术交付 |

---

## 我的推荐

1. **先做 B**：让玩家用探针新日志里的「外观候选」表在游戏里看一圈，
   把最像"圆形 + 穹顶"的 **prefab 名**发我；我当天改成指定模板（并放宽占地/高度上限以免把它筛掉）。
2. **如果 B 挑不出满意的**：再决定是否装 Unity 走 A —— 我可以先写好"圆柱 + 半球 + 基座"的生成脚本与打包步骤，
   等编辑器到位即可跑，不浪费装 Unity 的时间。
3. **C 只作为最后保底**，并且要明确告知玩家："给模型也仍然需要 Unity 打包一次。"
