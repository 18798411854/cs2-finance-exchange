# CS2 模组开发手册（踩坑与约定）

> 本手册是主项目「天际线金融交易所」开发过程中**实测得出**的结论汇总，不是推测。
> 每条都标了证据来源（游戏日志原文 / 抓图 / 报错），后续开发可直接照着避开。

---

## 一、日常命令速查

| 目的 | 命令（在子项目根目录） |
|---|---|
| 编译 C# | `build-csharp.cmd` |
| 打包 UI | `build-ui.cmd` |
| 全部构建 | `build-all.cmd` |
| 领域层单测 | `tests\run-domain-tests.cmd` |
| 安装进游戏 | `tools\install-to-cs2.cmd` |
| 建立共享依赖联接 | `tools\link-shared-node-modules.cmd`（仅首次） |

**编码约定（重要）**：`.cmd` / `.ps1` **必须保持纯 ASCII**。
实测：`.cmd` 里写中文注释会让 `cmd.exe` 在 OEM 码页下误解析，
严重时会把一行引号内容**切断**（表现为 `'xe"' is not recognized` 这种莫名报错）。
中文请写进 `.md` / `.cs` / `.tsx`（这些由 UTF-8 解释器读取）。

---

## 二、cohtml 禁用清单（游戏 UI 引擎）

启动日志会把这些"不支持"逐条打出来，出现即说明用错了：

| 用了什么 | 日志原文 | 后果 |
|---|---|---|
| `display: grid` 及 `grid-template` / `1fr` / `minmax()` / `repeat()` | 布局直接失效 | 必须全改 Flexbox |
| `<input type="range">` | 不报错，但**拖不动** | 触发器根本不会被调用 |
| **`<select>` / `<option>`** | `TypeError: Cannot read properties of undefined (reading 'length')` | **整个面板被错误边界替换成"渲染失败"**（详见第三节第 4 条） |
| `display: inline-block` | `Unable to parse declaration: display - inline-block` | 该声明被丢弃 |
| `order` | `Unsupported CSS property detected: order` | 丢失排序 |
| `align-items: baseline` | `Unable to parse declaration: align-items - baseline` | 回退默认 |
| `::-webkit-scrollbar` / `-track` / `-thumb` | `Unsupported CSS pseudo element` | 滚动条不显示（用自绘） |
| `scrollbar-width` / `scrollbar-color` | `Unsupported CSS property` | 无效 |
| `word-break` | `Unsupported CSS property` | 换行行为不生效 |
| `font-variant-numeric` | `Unsupported CSS property` | 无效 |
| `font-size: inherit` | `Unable to parse declaration: font-size - inherit` | 需写明确数值 |
| `align-self` / `:disabled` / `font:` 简写 / `min()` / `max()` / `clamp()` | — | 一律避免 |

**结论**：给 cohtml 写样式时，只用 `display: block / flex / none`，
`align-items: center / flex-end / flex-start / stretch`，尺寸写明确 px 或 %。

---

## 三、四个致命坑（各花了很久才定位）

### 4. 原生 `<select>` 会让整个面板渲染崩溃（且离线和静态检查都抓不到）

- 现象：打开面板 → 出现「金融监管界面渲染失败」错误边界，UI.log 里只有一行：
  ```
  [ERROR] TypeError: Cannot read properties of undefined (reading 'length')
  While executing JS :15:23
  ```
  注意 `:15:23` 是**无效坐标**（打包产物只有 9 行），照着它永远找不到位置。
- 根因：react-dom 在**客户端**挂载 `<select>` 时会走宿主逻辑读取 DOM 的 `options` 集合：
  ```js
  // react-dom 的 ReactDOMSelect -> updateOptions
  var options = node.options;
  for (var i = 0; i < options.length; i++) { ... }
  ```
  **cohtml 的 DOM 没有 `options` 集合** → `undefined.length` → 抛异常。
- 为什么难查：
  1. **服务端渲染（`renderToStaticMarkup`）不会走这段宿主逻辑** —— 离线单测/复现工具全绿；
  2. 静态扫描扫不到 —— 报错在 react-dom 内部，你自己的代码里根本没有不安全的 `.length`；
  3. 报错发生在**鼠标事件派发**期间（`View:MouseEvent` → `DispatchInputEvents`），
     因为点击入口按钮才触发这次客户端渲染；
  4. 用**数据形状**去复现也没用（undefined / null / 错类型 / 部分缺失全试过都正常）。
- 解法：**凡是"多选一"都用按钮行**（`.pickList` + `.pickRow`），
  绝不用 `<select>`/`<option>`。已加入 `tools\check-cohtml.cmd` 作为永久检查项。
- 顺带教训：**错误边界一定要实现 `componentDidCatch` 把 `error.stack` 与
  `info.componentStack` 写进日志**，并且**每个标签页各包一层边界**。
  本模组最初只有一个顶层边界、且没记堆栈，导致"面板坏了但完全不知道坏在哪"。

### 1. `<input type="range">` 完全不可交互 → 输入一律用按钮或自绘拖动条

- 现象：面板里的滑条怎么拖都没反应。
- 证据：日志里 `setCitizenFee` / `setTradingFee` 触发器**从未被调用**，设置文件也没生成。
- 解法：
  - 简单输入 → `−` / `重置` / `+` 按钮 + 快捷预设按钮（按钮在本环境反复验证可靠）；
  - 需要连续调节 → **自绘拖动条**：普通 `div` 轨道 + 填充 + 滑块，
    `onMouseDown` 取 `getBoundingClientRect()` 算比例，拖动期间在 window 上挂
    `mousemove` / `mouseup`（`useEffect` 里解绑），并额外在轨道上挂 `onMouseMove` 兜底；
  - 量程很宽时用**对数映射**（`q = round(max^t)`），否则 1~1000 会挤在一个像素里。

### 2. `toLocaleString` 带 options 会退化成 `toString()`

- 现象：价格显示成 `45.97733997885384`，而百分比却是正常的两位小数。
- 原因：百分比走 `toFixed(2)`（正常），价格/金额走
  `value.toLocaleString(undefined, { minimumFractionDigits: 2 })` ——
  **cohtml 的 JS 引擎不支持带 options 的调用**，直接吐出原始浮点。
- 解法：手写千分位分组 + `toFixed(2)`：

```ts
const groupThousands = (fixed: string) => {
  const negative = fixed.charAt(0) === "-";
  const body = negative ? fixed.slice(1) : fixed;
  const dot = body.indexOf(".");
  const intPart = dot >= 0 ? body.slice(0, dot) : body;
  const fracPart = dot >= 0 ? body.slice(dot) : "";
  let grouped = "";
  for (let i = 0; i < intPart.length; i++) {
    if (i > 0 && (intPart.length - i) % 3 === 0) grouped += ",";
    grouped += intPart.charAt(i);
  }
  return (negative ? "-" : "") + grouped + fracPart;
};
```

### 3. `overflow: hidden` 只裁视觉，不裁布局宽度

- 现象：面板整体向右偏出屏幕约 600px，右侧内容被切掉；
  反推发现它是在**一个约 3165px 宽的容器**里做右对齐（视口只有 2560）。
- 原因链：
  1. 一个单行 `flex-wrap: nowrap` 的横向列表（18 项 × 132px ≈ 2495px）
     挂在 `flex: 1 1 auto` 的父级里 —— flex 基准取 **max-content**，
     即使写了 `overflow-x: hidden`，**父级内容宽度依然被撑开**；
  2. `body` 因此变宽；
  3. cohtml 里 `position: fixed` **退化为相对最近的定位祖先**，
     于是 `justify-content: flex-end` / `right: 24px` 全部基于错误的宽度。
- 解法（两条都要）：
  - **面板改为左上角锚定**（`top: 0; left: 0`）—— `left` 锚点不会被 body 宽度带偏；
  - 给所有可能超宽的容器加**宽度护栏**：`max-width: 100%; box-sizing: border-box`，
    并把横向长列表改成换行排布或纵向列表。

---

## 四、绑定与挂载点约定

### 绑定配对（错配会静默失效）

| C# 侧 | JS 侧 | 说明 |
|---|---|---|
| `ValueBinding<T>` | `bindValue(group, name, default)` | 只读推送 |
| **`RawTriggerBinding`** | **`trigger(group, name, ...args)`** | 任意参数个数 |
| `TriggerBinding<T1..T3>` | `bindTriggerWithArgs(...)` | **最多 3 个参数** |

**踩坑**：JS 用 `bindTriggerWithArgs` 配 C# 的 `RawTriggerBinding` 时，
调用会被**静默丢弃**，游戏内表现为"按钮点了没反应"。
主模组因此出现过"所有下单按钮全部失效"。
另外下单需要 5 个参数，类型化 TriggerBinding 根本装不下 —— **统一用 `trigger`**。

### 挂载点

| 目标 | 性质 | 适合放什么 |
|---|---|---|
| `Game` | 全屏根节点 | **面板**（或自己 `createPortal(panel, document.body)`） |
| `GameTopRight` | 右上信息条，**很窄且会裁切** | 只放**入口按钮** |
| `UniversalModMenu` | 官方模组菜单面板 | 只放入口按钮 |

面板与按钮**必须分开挂载**，通过一个轻量 store（如 `panelStore.ts`）联动；
两者挂同一个窄容器会出现"点了按钮但看不到界面"。

### React 侧必备

- **错误边界**：面板渲染异常时给出可见提示，否则整个 UI 可能静默消失（很难排查）。
- **Portal + 回退**：`createPortal` 放在 `try/catch` 里，失败时退回直接渲染。

---

## 五、跨模组桥接（子项目 ↔ 主模组）

**不要直接引用**另一个模组的程序集：加载顺序与版本会耦合，
对方缺失时直接 `TypeLoadException` 让本模组整块失效。

用**反射桥接**，并且只依赖对方的 **public static 成员 / public 字段名**：

```csharp
Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
// 找到目标程序集 → GetType(全名, false) → GetMethod / GetField
// 任何一步失败都安全降级（界面显示"未连接"，而不是把 0 当真实数据）
```

约定：
- 桥接目标一旦发布，**公开成员名视为冻结契约**，重构内部实现可以，改名不行；
- 桥接失败必须能被界面区分出来（本手册用 `bridgeReady` 布尔量），
  否则 0 会被误当成真实数据。

---

## 六、落盘约定

1. **不要用 `UnityEngine.JsonUtility`**。
   实测它**不会序列化** `[Serializable]` 类里的 `List<T>` 字段，
   而且是**静默跳过、不报错** —— 主模组曾因此让整个持仓/成交/K 线数组永远存不下来
   （存档只有几百字节，只有标量字段）。
   **统一改用游戏自带的 `Newtonsoft.Json`**（`Managed\Newtonsoft.Json.dll`）。
2. **每个行情 tick 都落盘**，不要只在"游戏日切换"时保存。
   实测一个游戏日约 **72 分钟**（每 15 秒一个 tick），只按日保存等于几乎从不保存；
   此时强制结束游戏会丢掉全部进度。
3. 存档根目录：`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\<ModName>\`。
4. 顺手修复的一点：`<None Update="Properties\Thumbnail.png">` 要加 `<Link>Thumbnail.png</Link>`，
   否则缩略图会落到 `dist\<Mod>\Properties\` 子目录，而 CS2 只在模组**根目录**找它。

---

## 七、调试手段

| 手段 | 用法 |
|---|---|
| 游戏日志 | `…\Cities Skylines II\Logs\`：`SceneFlow.log`、`UI.log`（UI 警告/`console.log`）、`Modding.log`（模组加载）、`FileSystem.log`（数据包/存档）、`<Mod>.Mod.log`（自己写的） |
| 主日志 | `Player.log`（Unity），崩溃与网络错误在这里 |
| 几何诊断 | 面板挂载后延时打印 `getBoundingClientRect()` + `body.scrollWidth` + `window.innerWidth`；**这是判断"是否真的溢出/偏移"的唯一可靠方式** |
| 截图 | `PrintWindow`（不抢焦点）—— 但 **cohtml 覆盖层可能抓不到或抓到陈旧帧**，结论要以玩家观察为准 |
| 元数据 | `Colossal.Mono.Cecil.dll` + `AssemblyDefinition.ReadAssembly` 反查类型/字段/方法签名 |
| 启动器数据 | `<user data>\.cache\Mods\playset_config.json`、`content_load.json`；启动器数据库 `%LOCALAPPDATA%\Paradox Interactive\launcher-v2\*.sqlite` |

**注意**：PowerShell 5.1 的 `Get-Content -Raw` 默认按 GBK 解码，
读 UTF-8 的中文会变乱码，导致"文件里明明有却检测不到"。
校验文本请用 `[System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)`。

---

## 八、安全重启流程（血泪教训）

**事故**：为了装机，用 `Stop-Process -Force` 强杀游戏，正好打断了一次自动存档，
留下一个 30MB 的半截 `.cok`（同一城市正常是 52~55MB）。
之后每次启动游戏都报"数据包受损"：

```
Failed to add '…\Saves\…\<name>.cok' to 'FileSystemDataSource' data source
Rethrow as CorruptedCokException
```

**正确流程**：

1. **先看是否刚存过档** —— 检查 `Saves` 下最新 `.cok` 的修改时间，
   若距今 < 30 秒则先等它写完；
2. **优先优雅退出** —— `CloseMainWindow()`，最多等 40 秒让它自行落盘；
3. **只有超时才强制结束**。

**善后**：损坏的 `.cok` 必须移出**整个** Colossal Order 用户目录 ——
实测游戏扫描范围大于 `Saves\`：放在同目录下的其它子文件夹里**仍然会报错**。
另外游戏自己也有隔离目录 `~CorruptedPackages\`。

---

## 九、环境事实

- 游戏：Cities: Skylines II，安装于 `D:\SteamLibrary\steamapps\common\Cities Skylines II`，
  程序集在 `Cities2_Data\Managed`。
- 用户数据：`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II`。
- 本地模组安装位置：`<user data>\.cache\Mods\local\<ModId>\`。
- **cohtml 视口实测为 2560×1600、dpr=1**（窗口在系统 150% 缩放下显示为 1707×1067）。
- 工具链：便携式 .NET SDK 与 Node 放在仓库根 `.tools\`，**不要依赖系统安装**。
- 启动游戏必须走 Steam（`steam.exe -applaunch 949230`）；
  直接启动 `Cities2.exe` 会绕过 Steam，导致平台服务初始化失败与日志暴涨。
- 若从 Electron 环境启动 Steam，注意 `ELECTRON_RUN_AS_NODE=1` 会被继承，
  使 Paradox Launcher 以纯 Node 运行并静默退出 —— 启动前先 `Remove-Item Env:\ELECTRON_RUN_AS_NODE`。

---

## 十、已知编译坑（net48 / 游戏 DLL）

### EntityManager.CreateEntity 触发 `CS0518: 预定义类型 System.ReadOnlySpan 未定义`

**现象**：目标框架 net48，调用单参数的 `EntityManager.CreateEntity(EntityArchetype)` 也会报
`error CS0518: 预定义类型 System.ReadOnlySpan<T> 未定义`。

**原因**：`Unity.Entities.EntityManager` 有 `CreateEntity(ReadOnlySpan<ComponentType>)` 重载；
C# 编译器**按重载集**解析，即使你只写一个参数，只要提到该方法名就会把 Span 重载纳入候选，
于是要求 `System.ReadOnlySpan`（net48 里没有）。
**游戏自带的 `System.Memory.dll` 只是 4.6KB 的 facade，引用它无效**。

**解法**：改用**两参数**重载 `CreateEntity(archetype, NativeArray<Entity>)` ——
按 **arity** 过滤掉 Span 重载，语义等价（一次建 N 个实体）。

```csharp
// 不行（会触发 CS0518）
Entity e = EntityManager.CreateEntity(archetype);

// 可以：两参数重载，按 arity 避开 Span 版本
NativeArray<Entity> buffer = new NativeArray<Entity>(count, Allocator.Temp);
EntityManager.CreateEntity(archetype, buffer);
buffer.Dispose();
```

**来源**：新模组 **NaturalDisaster 阶段二**实测（2026-07 记录）✓。
一般规律：**在 net48 下调用游戏 DLL 里带 Span 重载的 API 时，优先换 arity 避开**，
而不是试图引 `System.Memory`。
