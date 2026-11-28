# 一键生成交易中心资产（obj → prefab → 打包）

> **玩家只需要做一件事**：在 Unity Hub 里登录并领取**免费个人许可证**（1 分钟）。
> 之后跑一条命令：`subprojects\ExchangeBuilding\tools\build-unity-asset.cmd`
> **不需要**打开 Unity 界面、不需要手动导入模型、不需要手动打包。

---

## 0. 现在的前置状态（已实测）

| 项 | 状态 |
|---|---|
| Unity **2022.3.62f2** | ✓ 已装（`C:\Program Files\Unity\Hub\Editor\2022.3.62f2\Editor\Unity.exe`） |
| 游戏目录 | ✓ `D:\SteamLibrary\steamapps\common\Cities Skylines II` |
| 工具链 | ✓ `…\.ModdingToolchain\`（`Mod.targets` / `UnityModsProject.zip` / `ModPostProcessor\ModPostProcessor.exe`） |
| Unity 工程（已解压模板） | ✓ `subprojects\ExchangeBuilding\unity\`，`ProjectVersion.txt` = **2022.3.62f2** |
| 生成的网格 | ✓ `unity\Assets\Mesh\ExchangeTradingCenter.obj`（圆柱主体 + 半球穹顶 + 方基座 + 正面台阶，1296 三角面） |
| **Unity 许可证** | ✗ `C:\ProgramData\Unity\Unity_lic.ulf` 不存在 ⇒ **唯一缺口** |

---

## 1. 玩家要做什么（两条）

1. **打开 Unity Hub → 登录 → 领免费个人许可证**（Preferences → Licenses → Add → Get a free personal license）。
   成功标志：`C:\ProgramData\Unity\Unity_lic.ulf` 出现。
2. **双击 `tools\build-unity-asset.cmd`**（或命令行运行）。

就这样。完事后 `dist\ExchangeBuilding\` 里会多出打包好的资产。

---

## 2. 这条命令内部做了什么

```
tools\build-unity-asset.cmd
   └─ tools\build-unity-asset.ps1
        ├─ 预检：Unity.exe / 许可证 / 模组 dll / ModPostProcessor.exe
        ├─ 重新生成网格（tools\gen-exchange-obj.ps1 -Cells 8）并复制进工程 Assets\Mesh\
        ├─ 1/2  Unity 批处理：Unity.exe -batchmode -quit -nographics
        │         -projectPath <unity>  -executeMethod BuildExchangePrefab.Build  -logFile -
        │      → 导入 obj（米制、Y 朝上、原点在底面中心）
        │      → 建三个材质槽（Base 基座 / Body 幕墙 / Dome 穹顶）
        │      → 存成 Assets\Prefabs\ExchangeTradingCenter.prefab
        └─ 2/2  ModPostProcessor.exe PostProcess <模组 dll> -u <unity 工程>
                  -r <每个 csproj 引用> -p Windows -p macOS -p Linux -d -v
               → 把 prefab 打进模组的资产包
```

参数与游戏自带的 `Mod.targets` 第 96 行**完全一致**（`-u` 指向 Unity 工程，`-r` 用 csproj 里的 `HintPath` 还原 `ReferencePath`）。

**日志**：Unity 侧 `dist\unity-build.log`，打包侧 `dist\modpostprocessor.log`。

---

## 3. 成功长什么样

Unity 段落里应出现（关键字 `[EXCHANGE]`）：

```
[EXCHANGE] bounds size  : 60.16 x 56.84 x 60.16 m
[EXCHANGE] bounds centre: (0.00, 28.42, 0.00)
[EXCHANGE] PREFAB_OK Assets/Prefabs/ExchangeTradingCenter.prefab
[EXCHANGE] === BuildExchangePrefab done ===
```

脚本最后会打印：

```
prefab ok: …\unity\Assets\Prefabs\ExchangeTradingCenter.prefab (nnnn bytes)
postprocessor exit code: 0
=== outputs ===
  … 最近的 dist\ExchangeBuilding 文件（含新打的资产包）
```

---

## 4. 退出码与常见失败

| 退出码 | 含义 | 怎么办 |
|---|---|---|
| 0 | 成功 | — |
| 2 | 找不到 `Unity.exe` | 装 2022.3.62f2，或设环境变量 `UNITY_EXE` 指向自己的 `Unity.exe` |
| 3 | **没有许可证** | Unity Hub 登录并领取免费个人许可证（当前就是这个） |
| 4 | 没有模组 dll | 先跑 `build-csharp.cmd` |
| 5 | 找不到 `ModPostProcessor.exe` | 游戏路径不同 ⇒ 改脚本顶部的 `$toolchain` |
| 6 | Unity 批处理失败 | 看 `dist\unity-build.log`；常见：许可证没生效、工程版本不匹配、`Assets\Editor` 编译错误 |
| 7 | prefab 没生成 | 日志里搜 `[EXCHANGE] FAIL`（模型没导入 / 没有 Renderer / 没写出来） |
| 8 | ModPostProcessor 失败 | 看 `dist\modpostprocessor.log`；常见：`-u` 路径错、引用不全 |

**其它已知坑**

* **Unity 版本必须 2022.3.62f2**：用了别的版本可能打不出游戏能加载的资产包。
* **`bounds centre` 的 y 若不是 ≈ 高度一半** ⇒ 模型不在原点，会浮空/陷地（生成脚本本身保证底面在 y=0）。
* **材质是占位的**：脚本用 Standard 着色器。如果游戏里看着不对，在 Unity 界面里换成 Colossal 标准着色器再跑一次打包。
* **第一次跑会慢**（Unity 要导入整个工程，1–3 分钟）；之后快很多。

---

## 5. 本次**没有**做的事（故意的）

mod 的 C# **产品代码一行没改**（守住"先只准备资产管线"的要求）。
所以现在跑完打包，游戏里**仍然是复用游戏自带建筑当外观**，不会自动换成这个 prefab。

**下一步（等 prefab 确认能出来再做）**：把 `ExchangeBuildingPrefabs.Ensure()` 里
"枚举 → 打分 → `DuplicatePrefab`" 换成直接取自家 prefab，并且**仍然显式写**
`BuildingData`（占地）与 `ObjectGeometryData`（尺寸/包围盒）—— 这两条是两轮实测的硬结论，不能省。
详见 `docs\UNITY-STEPS.md` 第 5 节。

---

## 6. 工程目录结构

```
subprojects\ExchangeBuilding\
├─ unity\                                  ← 从 ModdingToolchain 的 UnityModsProject.zip 解压
│  ├─ Assets\
│  │  ├─ Editor\BuildExchangePrefab.cs     ← 批处理入口（^-executeMethod BuildExchangePrefab.Build）
│  │  ├─ Mesh\ExchangeTradingCenter.obj    ← tools\gen-exchange-obj.ps1 生成
│  │  ├─ Mesh\ExchangeTradingCenter.mtl
│  │  └─ Empty.unity                       ← 模板自带场景
│  ├─ Packages\                            ← 模板自带（含 fi.colossal.core）
│  └─ ProjectSettings\                     ← ProjectVersion.txt = 2022.3.62f2
├─ tools\
│  ├─ gen-exchange-obj.ps1 / .cmd          ← 生成网格
│  └─ build-unity-asset.ps1 / .cmd         ← 一键：网格 → prefab → 打包
└─ dist\mesh\ExchangeTradingCenter.obj     ← 生成产物（也会被复制进 unity\Assets\Mesh）
```


---

# 二、实测排查记录（2026-10，四个真坑）

> 这一段是"跑通第一步"时踩出来的真实结论，**每条都有现场证据**。
> 现状：**Unity 段已通**（prefab 11,588 B 已产出并回拷仓库）；**打包段仍卡在最后一步**（见 §2.4）。

## 2.1 坑①：工程路径不能含中文（已修）

* 现象：工程放在 `…\蔡杨坤\Documents\ChatGPT\天际线2交易所模组\unity` 时，
  `Unity.exe -batchmode` **退出码 0 但什么都不产出**（没有 prefab、日志里也没有 `[EXCHANGE] FAIL`）。
* 修法：脚本自动把工程镜像到 **纯 ASCII 路径** `%TEMP%\exchange-unity-mirror`，在镜像里跑 Unity，
  成功后把 `Assets\Prefabs\ExchangeTradingCenter.prefab`（含 `.meta`）**回拷**到仓库。
* 证据（我实跑）：镜像里一次成功 ——
  ```
  unity exit code: 0
  prefab ok: …\exchange-unity-mirror\Assets\Prefabs\ExchangeTradingCenter.prefab (11588 bytes)
  copied back to: …\subprojects\ExchangeBuilding\unity\Assets\Prefabs
  ```

## 2.2 坑②：ModPostProcessor 是 .NET **6** 应用，本机只有 7（已绕过）

* 现象：直接调用报
  `You must install or update .NET to run this application.` / `Framework: 'Microsoft.NETCore.App', version '6.0.0'`
* 本机运行时：`Microsoft.NETCore.App 7.0.20`（无 6.x）。
* 修法：**`DOTNET_ROLL_FORWARD=Major`** ⇒ 用 7 宿主运行 6 应用。脚本已内置。
* 证据：设置后错误从"You must install .NET"变成 `PathSet` 的报错 ⇒ 工具**跑起来了**。

## 2.3 坑③：`PathSet` 读的是 **User 级（注册表）** 环境变量，不是进程环境（已修）

* `Mod.props` 与 `ModPostProcessor.PathSet` 都用
  `GetEnvironmentVariable(name, EnvironmentVariableTarget.User)` ⇒ **只设 `$env:` 无效**。
* 本机实测：**一个 `CSII_*` 都没有**（进程/User/Machine 三处全空）。
* 修法：脚本写入 User 级 10 个变量（游戏里的"模组工具链"向导本来也会写这些）：
  `CSII_TOOLPATH / CSII_UNITYVERSION / CSII_UNITYMODPROJECTPATH / CSII_MANAGEDPATH /
   CSII_USERDATAPATH / CSII_LOCALMODSPATH / CSII_MODPOSTPROCESSORPATH /
   CSII_MODPUBLISHERPATH / CSII_ASSEMBLYSEARCHPATH / CSII_ENTITIESVERSION`
  同时镜像到进程环境，便于子进程继承。
* 证据：写入 User 级后错误**从** `Modding toolchain is incomplete, please reinstall it`
  **变成** `Error while initializing paths` ⇒ 又前进了一步。

## 2.4 坑④（**已定位并给出修复命令**）：`PathSet` 读不到 HKLM 的 Unity 注册表键

`PathSet` 会解析 7 组路径（IL 实测字段）：
`Unity_Dir` / `Unity_CoreEnginePath` / `UMP_ResourceDir` / `COrePackageDir` /
`EntitiesPackageDir` / `CollectionsPackageDir` / `BurstPackageDir` / `MonoCecilPackageDir`。

排查结果（镜像里 Unity 跑过一次之后）：

| 项 | 状态 |
|---|---|
| `Unity.exe` / 许可证 / 工程 / `Packages\fi.colossal.core` | ✓ |
| `Library\PackageCache` 里 `entities@1.3.10`、`collections@2.5.7`、`burst@1.8.23`、`nuget.mono-cecil@1.11.5` | ✓ 都在 |
| `Unity_CoreEnginePath`（`…\Editor\Data\Managed\UnityEngine\UnityEngine.CoreModule.dll`） | ✓ |
| `MonoCecil` 具体 dll 路径 / entities 代码生成器 dll 路径 | **我按常规包布局猜的路径都不存在** ⇒ 需要看 IL 才能确定它到底找哪个文件 |

**下一步（一条命令就能定位）**：用 `il-probe -Mode il` 反编译 `ModPostProcessor.PathSet::.ctor`，
把里面的 `Path.Combine`/`File.Exists` 常量按顺序读出来，就能知道缺哪个文件。
（我这一轮的 `-Mode il -Pattern "^ModPostProcessor\.PathSet$" -Pattern2 "\.ctor"` 没匹配到方法，
需要换成按方法全名匹配的方式再试。）

> 结论：**Unity 段已完全打通**；打包段只差"`PathSet` 要的那几个文件里有一个对不上"。
> 这不影响现在游戏里可用（模组仍用游戏自带建筑当外观）。

## 三、诊断模式

```
tools\build-unity-asset.cmd -Diagnose
```
逐项打印：Unity / 许可证 / 模组 dll / ModPostProcessor / 工程 / manifest / fi.colossal.core /
四个必需包 / .NET 运行时 / CSII_* 变量。**任何一项 MISSING 就是下一步要补的东西**。
## 2.5 坑④的**最终结论**（用反射拿到被吞掉的异常）

`ModPostProcessor` 把所有非预期异常包成 `new ModPostProcessorException("Error while initializing paths", inner)`
并且**只打印外层 Message**，所以控制台上永远看不到真正原因。

我写了 `tools\diag\PathSetDiag\`（一个 .NET 控制台小程序，**不参与模组构建**）：
反射加载 `ModPostProcessor.dll` → 构造 `PostProcessOptions`（只填 `UnityProjectPath`）→
**直接调用 `PathSet` 的构造函数** → 打印完整异常链（含 `InnerException`）。

实测输出（决定性证据）：

```
=== registry probe (exactly what PathSet reads) ===
  version       = 2022.3.62f2
  HKEY_LOCAL_MACHINE\SOFTWARE\Unity Technologies\Installer\Unity 2022.3.62f2
      -> <NULL -> NRE when .ToString()>
  HKEY_CURRENT_USER\SOFTWARE\Unity Technologies\Installer\Unity 2022.3.62f2
      -> C:\Program Files\Unity\Hub\Editor\2022.3.62f2

RESULT: PathSet threw. Full chain below.
ModPostProcessor.ModPostProcessorException: Error while initializing paths
 ---> System.NullReferenceException: Object reference not set to an instance of an object.
   at ModPostProcessor.PathSet..ctor(PostProcessOptions options)
```

**根因**：`PathSet..ctor` 的第一段就是

```csharp
Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Unity Technologies\Installer\Unity " + version,
                  "Location x64", @"C:\Program Files\Unity\Hub\Editor\" + version)
          .ToString()
```

* **HKLM 那个键不存在时，.NET 返回 `null`（并不返回我们传的默认值）** ⇒ `.ToString()` ⇒ `NullReferenceException`；
* 抛异常发生在**读 HKLM 的那一行**，所以代码里后面的 **HKCU 回退根本执行不到**
  ⇒ **只写 HKCU 无效**（这正是之前写 HKCU 后仍失败的原因）。

## 2.6 一条命令修复（需要管理员）

```bat
reg add "HKLM\SOFTWARE\Unity Technologies\Installer\Unity 2022.3.62f2" /v "Location x64" /t REG_SZ /d "C:\Program Files\Unity\Hub\Editor\2022.3.62f2" /f
```

在**管理员**命令提示符里跑一次即可（`HKLM` 必须提权；我这边实测 `Access is denied`）。
跑完后再执行 `tools\build-unity-asset.cmd`，脚本会先校验这个键（缺失会以退出码 **10** 直接告诉你，
并把这行命令打印出来）。

> 为什么正常玩家不会遇到：用 Unity Hub 正常安装 Unity 时，Hub 会**自动写入这个 HKLM 键**。
> 这台机器上 Hub 没写（可能装的时候用了别的账号/方式），所以补一次就好。

## 2.7 现在能不能打包？——**能，但差这一步**
| 环节 | 状态 |
|---|---|
| 网格生成 | ✓ |
| Unity 批处理产出 prefab | ✓（ASCII 镜像方案，已实跑成功） |
| 打包（ModPostProcessor） | ✗ 卡在上面那个 HKLM 键；**补键后即可重试** |
| 若暂不补键 | 模组仍可用（外观来自游戏自带建筑，体育/球场类已 −5000 排除） |

## 2.8 诊断工具（保留）
```
tools\diag\PathSetDiag> dotnet run -- "C:\exch-unity" "<...>\ModPostProcessor.dll"
```
它会打印：CSII_UNITYVERSION、HKLM/HKCU 两个键的返回值、以及 `PathSet` 构造失败的完整异常链。
以后遇到同类"只说一句话"的工具错误，直接用这个套路挖 inner exception。
---

# 三、`.cok` 到底由谁生成（结论 + 证据）

## 3.1 结论：**工具链里没有这一步**，`PostProcess` 只做代码

| 证据 | 结果 |
|---|---|
| `ModPostProcessor --help` | 只有 `PostProcess` 与 `GenerateModProject` 两个子命令，**没有** `BuildAssets`/`Pack` 之类 |
| 对 `ModPostProcessor.dll` 做字符串扫描（`cok\|AssetPack\|AssetBundle\|Content`） | **命中 0 条** ⇒ 它根本没有资产打包代码 |
| `PostProcess` 实际产物（作者实测） | `ExchangeBuilding.dll`(74,752B 处理后) + `_win_x86_64.dll` / `.pdb` / `_linux_x86_64.so` / `_mac_x86_64.bundle` ⇒ **纯 ILPP + 原生 stub** |
| `Mod.targets` 的 target 列表 | `ModPostProcessorConfig` / `ModPublisherConfig` / `CheckModPostProcessorPath` … **没有任何 asset 目标** |
| `Mod.props` | 只读 `CSII_MODPOSTPROCESSORPATH` / `CSII_MODPUBLISHERPATH` 两个路径 |
| `UnityModsProject.zip` 重新解压对比 | `Assets\Editor\` 里**原本什么都没有**（只有一个空场景 + README），模板不带资产构建脚本 |
| 工具链目录里的 `.cok` / `.unitypackage` / `.asset` | **0 个** |
| 游戏的 `.cok` | 存在，但都是**官方资产包**：`Blob.cok`(1.2 GB)、`MidMips.cok`、`VT.cok`(5.5 GB)、`Locale.cok`，以及地图包 `Driftwood Reach.cok` 等 |

## 3.2 `.cok` 是从哪来的（资产管线的形态）

工具链里的 `ExampleAssets\ExampleAgingTree\` 泄露了答案：**资产是"源文件 + `settings.json` 描述"** 的形态：

```
ExampleAgingTreeAdult01\
  ExampleAgingTreeAdult01.fbx
  ExampleAgingTreeAdult01_BaseColor.png / _Normal.png / _MaskMap.png / _ControlMask.png / _WindFlutterMap.png
  settings.json      -> { "Surface": {...}, "sharedAssets": {...}, "LOD1": {"mode":"Skip"}, "LOD2": {...} }
```

⇒ 这是交给 **Colossal 资产管线**（游戏/Unity 侧的导入与打包器）的**输入**，
由它把多个源资产 + 描述烘焙成 `.cok`。

**结论：`.cok` 不是由命令行工具生成的，而是由资产管线（游戏内资产编辑器 / Unity 内的 Colossal 打包流程）生成的。**
模组工具链（`ModPostProcessor`）只负责**代码侧**（ILPP + 跨平台原生 stub）。

## 3.3 所以"真·上交所穹顶"的可执行路线

按代价从低到高：

1. **游戏内资产编辑器**（最现实）
   用 CS2 自带的地图/资产编辑器把自建模型导入，编辑到满意后"保存为资产"，
   它会把资产写进 `<UserData>\Mods\local\` 下的资源目录（`.cok` 及描述）。
   然后本模组用设置里的「指定模板 prefab 名」指向它的 prefab 名即可 —— **代码侧已经支持，不需要改代码**。
2. **Unity 内的 Colossal 打包流程**
   需要模板工程里额外的 Editor 脚本/菜单（当前 `UnityModsProject.zip` **不含**），
   属于"官方未公开"的区域，不建议反推。
3. **不做外观替换**（现状）
   继续用游戏自带建筑，选型已经能挑到"机构感"建筑（体育/球场类 −5000 已生效）。

> 因此：`dist\ExchangeBuilding\` 里**永远不会有 `.cok`**，这不是我们漏了一步，而是这条路在命令行工具链里不存在。

## 3.4 那为什么还要保留 Unity 那一步？

因为**将来一旦有 `.cok`**（任何人用官方资产流程做出来），本模组只需要**一个 prefab 名**：

* 设置里「指定模板 prefab 名」填进去 ⇒ 直接用它（已实现，含大小写容错与回退）；
* 或者等资产进包后，把 `Ensure()` 的"复制现有建筑"分支替换成"直接取自家 prefab"（**已预留开关**，见下）。

## 3.5 `Ensure()` 为什么**这一轮没有**切到自家 prefab

**因为现在切了会直接把功能弄坏**：prefab 只存在于 Unity 工程里，
游戏运行时**没有任何资产包可供加载**（无 `.cok`）⇒ `GetPrefab` 一定拿不到 ⇒ 建筑彻底消失。

所以代码保持现状（仍复制游戏自带建筑），并把切换点做成**开关**：
```
设置 → 使用自家 prefab（需要先有 .cok 资产包）  ← 默认关闭
```
打开后 `Ensure()` 走"取自家 prefab"分支；取不到则**回退**到复制现有建筑（并在日志里说明），
保证任何情况下玩家都能放下建筑。