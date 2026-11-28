# 把程序化生成的模型接进模组：Unity 步骤

> 适用前提：**本机目前没有 Unity**（无 `Unity.exe`、无 Unity Hub、无 `C:\ProgramData\Unity` 许可证）。
> 这份文档就是"将来装好 Unity 之后照着做"的清单，外加已经写好的网格生成脚本。

---

## 0. 已经准备好的东西

| 文件 | 作用 |
|---|---|
| `tools\gen-exchange-obj.ps1` | 生成 **圆柱主体 + 半球穹顶 + 方形基座 + 正面台阶** 的 `.obj` + `.mtl`（纯 .NET 算术，不联网、不进产品构建） |
| `tools\gen-exchange-obj.cmd` | 上面脚本的包装（参数：格数 6..8） |

跑一次（默认 8×8 格）：

```
tools\gen-exchange-obj.cmd 8
```

实测输出：

```
wrote …\dist\mesh\ExchangeTradingCenter.obj
wrote …\dist\mesh\ExchangeTradingCenter.mtl
lot 8x8 cells = 64 x 64 m | body 34 m | apex 56.84 m
vertices 658, triangles 1296 (limit 20000)
```

模型规格与文档 `APPEARANCE-FEASIBILITY.md` 的清单一致：米制、Y 朝上、**原点在底面中心**、正面朝 **+Z**、
三个材质槽（`Base` / `Body` / `Dome`）、三角面 1296 ≪ 20000。

---

## 1. 装 Unity（必须 2022.3.62f2）

1. 装 **Unity Hub**（官网个人版免费）。
2. 在 Hub 里装 **Unity 2022.3.62f2**。
   * 版本号来自游戏自带模板：`UnityModsProject.zip\ProjectSettings\ProjectVersion.txt` →
     `m_EditorVersion: 2022.3.62f2`。
   * **不要用别的版本**：资产包可能与游戏不兼容。
3. 用 Hub 登录激活个人许可证（免费）。激活后 `C:\ProgramData\Unity\Unity_lic.ulf` 会出现。

> 时间：下载约 5 GB，40–90 分钟。

---

## 2. 建 Unity 工程（用游戏自带模板）

1. 解压 `…\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\UnityModsProject.zip`
   到模组目录旁边，例如：
   `subprojects\ExchangeBuilding\unity\ExchangeBuildingUnity\`
2. 用 Unity Hub 以 **2022.3.62f2** 打开该目录。
   * 模板自带 `Packages\manifest.json` 与 `Packages\fi.colossal.core\`，不需要额外装包。
3. 首次打开会编译 `Colossal.Core` 相关程序集，等它跑完。

> 时间：10–20 分钟。

---

## 3. 导入网格并做 prefab

1. 把 `dist\mesh\ExchangeTradingCenter.obj`（+ `.mtl`）拖进 `Assets\`。
2. 选中导入的模型：`Scale Factor = 1`、`Convert Units = off`（我们已经是米制）。
3. 建一个空 GameObject 命名 **`ExchangeTradingCenter`**，把模型拖成子物体，位置归零。
   * 正面朝 +Z，底面在 y=0（脚本已保证）。
4. 材质：给三个槽位各建一个材质（`Base` 混凝土 / `Body` 玻璃幕墙 / `Dome` 金属穹顶）。
   * 用 Colossal 的标准着色器；**不要用第三方着色器**。
5. 需要更精细时再补 LOD（LOD1 ≈30% 面数、LOD2 ≈10%），第一版可以先不做。
6. 把 GameObject 拖成 **prefab**，放在 `Assets\Prefabs\ExchangeTradingCenter.prefab`。

> 时间：1–3 小时（含调比例与材质）。

---

## 4. 让 `ModPostProcessor` 把它打进资产库

`Mod.targets` 用的是（第 96 行）：

```
ModPostProcessor PostProcess <编译出的 dll> -u "<UnityModProjectPath>" -r <refs…> -p Windows -p macOS -p Linux -d -v
```

所以要在 csproj（或命令行）里给出 `UnityModProjectPath`：

```xml
<PropertyGroup>
  <UnityModProjectPath>$(MSBuildThisFileDirectory)..\..\unity\ExchangeBuildingUnity</UnityModProjectPath>
</PropertyGroup>
```

然后正常构建：

```
build-csharp.cmd
```

构建日志里应出现 `Run post processor:` 那一行；如果 `UnityModProjectPath` 指错，`Mod.targets:73-79`
会**直接 Error 中断**（这是最容易踩的坑）。

> 时间：30 分钟（第一次常卡在资产引用/打包路径）。

---

## 5. 让模组改用自家 prefab（代码改动很小）

现在选模板是"从游戏现成建筑里挑一个复制"。改用自家 prefab 时：

1. 在 `ExchangeBuildingPrefabs.Ensure()` 里，把"枚举 → 打分 → `DuplicatePrefab`"整段换成
   `prefabSystem.GetPrefab<PrefabBase>(自建 prefab)`；
2. 仍然**显式写** `BuildingData`（占地）与 `ObjectGeometryData`（尺寸）—— 这条是两轮实测的硬结论，别省；
3. prefab 名继续用冻结的 `ExchangeTradingCenter`（改名会变 PrefabID，存档会对不上）。

> 时间：1 小时。

---

## 6. 自检清单（改完必须全过）

```
tools\verify-all.cmd        # 构建 + 194+ 断言 + 脚本 ASCII
```

进游戏后确认：

| 检查 | 期望 |
|---|---|
| 建造菜单能找到「交易中心」 | 有，且能放下 |
| 模型外观 | 圆形主体 + 穹顶 + 台座，比例正常，不悬空 |
| 占地/高度 | 与日志 `BuildingData 成功(8x8)` / `ObjectGeometry 成功(高 …)` 一致 |
| 日志 | `当前使用模板 = ExchangeTradingCenter（来源：覆盖）` |
| 存档 → 读档 | 建筑还在，日志无 `obsolete` |

---

## 7. 时间合计

| 阶段 | 预计 |
|---|---|
| 装 Unity + 激活 | 40–90 分钟 |
| 建工程 | 10–20 分钟 |
| 导入网格 + prefab + 材质 | 1–3 小时 |
| 打通 ModPostProcessor | 30 分钟（首次） |
| 改代码用自家 prefab | 1 小时 |
| **合计** | **约 4–6 小时**（顺利）/ 1–2 个工作日（含返工） |

---

## 8. 常见坑

1. **Unity 版本不符** → 资产包可能加载不了；严格用 2022.3.62f2。
2. **`UnityModProjectPath` 没设** → 构建直接 Error；这是 `Mod.targets` 的硬校验。
3. **模型不是米制 / 原点不在底面中心** → 建筑会浮空或陷地；脚本已按规格生成，改脚本时别破坏这两条。
4. **忘了显式写 `BuildingData`/`ObjectGeometryData`** → 会得到 0×0 占地、0 m 高度（这个坑已经踩过一次，见 `docs/PROBE.md` 第二轮）。
5. **改了 prefab 名** → 存档里的建筑对不上；`ExchangeTradingCenter` 这个名字是冻结的。
6. **擅自用第三方着色器/自带灯光相机** → 打包能过但游戏里花屏或黑块。
