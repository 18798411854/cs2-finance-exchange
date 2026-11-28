# 自然灾害 / Natural Disasters（CS2 独立模组）

> ## ⚠️ 源码位置警告（先读这一段）
>
> **本目录（`subprojects\NaturalDisaster\src\`）是一个独立子项目，产出独立程序集
> （`NaturalDisaster.dll`，命名空间 `NaturalDisaster.*`），它不进 `dist\FinanceExchange`。**
>
> **主模组实际使用的是仓库根目录的 `src\NaturalDisaster\`**（命名空间
> `FinanceExchange.NaturalDisaster.*`）—— 主模组的 `FinanceExchange.Mod.csproj` 用
> `<Compile Include="src\**\*.cs" />` 把它一起编进 `FinanceExchange.dll`，
> `src\Mod.cs` 里注册的也是 root 那份的系统与设置。
>
> **两份代码已经分叉**（`Game\MarketBridge.cs`：root 302 行 / 本目录 512 行；
> `Game\DisasterRuntimeSystem.cs`：765 / 765 行但有 1~2 行实质差异。
> 其余文件只差命名空间前缀）。
> 因此**修改灾害逻辑时必须先确认改的是哪一份**：只改一边不会生效，
> 而且不会报错，只会**静默失效**。分叉证据与逐文件对照见
> `docs\SOURCE-DUPLICATION-NOTE.md`。
>
> **发布会是否需要合并这两份，尚未决定（当前明确：不合并）。**

玩家可以**主动选择并触发自然灾害**。灾害会通过**游戏自己的事件管线**真实地损伤城市
（火灾会烧、龙卷风会卷、建筑会被摧毁并留下废墟），并把这套冲击推送到
「天际线金融交易所」的**突发事件**里，影响对应板块的涨跌；同时留一份灾害公示记录。

> **本模组可以独立安装运行**。它不声明对主模组的依赖：主模组缺失时
> 「市场冲击」一栏显示未连接，灾害本身照常工作，**不会崩溃**。

---

## 一、灾害清单

### 真实灾害（走游戏自带的 prefab + 事件管线）

| 灾害 | 族 | 首选板块 | 说明 |
|---|---|---|---|
| 龙卷风 | 气象 | Industry | 真实移动漏斗：沿路径卷入并摧毁建筑与树木，附带雷击起火 |
| 冰雹暴 | 气象 | Industry | 大范围冰雹，区域损伤为主 |
| 雷暴与雷击 | 气象 | Services | 随机雷击点燃建筑，可能演变为城区大火 |
| 建筑火灾 | 火灾 | Commerce | 从单栋建筑起火，火势自行蔓延、烧穿结构并留下废墟 |
| 森林火灾 | 火灾 | Industry | 林地起火，烧毁树木 |
| 洪水 / 内涝 | 水患 | Commerce | **v1 不改真实水位**，只做沿岸建筑损伤 + 市场冲击 |
| 海啸 | 水患 | Commerce | **v1 不改真实水位**，只做沿岸建筑损伤 + 市场冲击 |

「真实」的含义：灾害是**游戏自己的 prefab 实例**，初始化、公示（EventJournal）、
摧毁簿记（废墟 / 电网 / 水网）、预警建筑联动、超量自动回收，全部由游戏系统完成。
本模组只做两件事：挑目标、`CreateEntity(EventData.m_Archetype)` + `SetComponent(PrefabRef)`。

可用性由**运行时 prefab 枚举**决定（见 §五）：换游戏版本或装 DLC 后会自动适配；
找不到 prefab 的灾害会显示「不可用」并**隐藏触发按钮**，绝不伪造 prefab。

### 模拟灾害（界面与记录都明确标注「模拟」）

| 灾害 | 族 | 首选板块 | 说明 |
|---|---|---|---|
| 地震 | 地质 | Industry | 震中半径内的建筑损伤/摧毁波 + 板块冲击 |
| 陨石 | 地质 | Industry | 小半径高密度摧毁 + 强板块冲击 |
| 天坑 | 地质 | Commerce | 小半径定点摧毁，主要打击制造业与商业 |

**为什么是模拟**：基础游戏的本地化表里没有 `Earthquake` / `Meteor` / `Sinkhole`
的事件标题与摧毁原因键（`Locale.cok` 实测），也没有对应的 prefab。
因此本模组**不会**凭空造 prefab，而是实例化游戏自带的「摧毁」类事件 prefab
（`Game.Events.Destruction`）并把目标写进它的 `TargetElement`，
由游戏自己产出损伤/摧毁子事件 —— 废墟、电网、水网、摧毁原因文案仍是游戏原生的那一套。

---

## 二、触发与随机调度（含节流）

* **逐个手动触发**：灾害页列出全部灾害，按当前严重度触发（有冷却与每日上限）。
* **随机模式**（默认关）：按「每游戏日概率」掷骰。
  * 掷骰由**存档内的固定种子**驱动 ⇒ 读档不会刷新结果（不能靠读档刷灾害）。
  * **真实灾害优先**：随机池里约 75% 落在真实灾害上，模拟灾害兜底。
* **节流（三层上限 + 两个间隔）**：

| 设置项 | 默认 | 作用 |
|---|---|---|
| 每日总上限 | 3 | 手动 + 随机合计 |
| 每日手动上限 | 2 | 只约束手动 |
| 每日随机上限 | 1 | 只约束随机 |
| 随机最小间隔 | 2 游戏日 | 只约束随机 |
| 手动触发冷却 | 5 秒 | 防止连点 |

* **与游戏自身的灾害叠加**：游戏自己也会按气候随机生成灾害（`WeatherHazardSystem`）。
  检测到游戏已有气象现象 / 燃烧 / 淹没在生效时，本模组**跳过随机掷骰**，
  避免把城市打成灾荒；手动触发不受此限制（但受每日上限与冷却约束）。
* 严重度四档（轻微 / 中等 / 严重 / 灾难）统一派生：影响半径、目标数、
  市场冲击幅度（6% / 11% / 17% / 25%）、持续时长（2 / 3 / 4 / 6 游戏日）、
  真实事件时长（20 / 35 / 55 / 80 游戏秒）。
* 硬上界：单次灾害半径 ≤ 32 格、目标 ≤ 160 个。

---

## 三、产业与市场的连接方式

### 3.1 物理链路（**游戏自己完成**，本模组不介入）

建筑被摧毁 ⇒ 挂上 `Game.Common.Destroyed`。主模组的产业采样查询是

```
IndustrialProperty + Exclude<Destroyed>()      // 农业/林业/石油/矿石产业建筑
OfficeProperty     + Exclude<Destroyed>()      // 办公建筑
Extractor          + Exclude<Destroyed>()      // 专业化产业区
```

⇒ **下一个 tick（默认 5 游戏分钟）产业结构就自动下滑**，对应 `MarketFactor`
（`ForestryIndustry` / `OilIndustry` / `OreIndustry` / `FarmingIndustry` /
`OfficeIncome` / `Trade` / `PopulationGrowth` …）与标的随之走弱。
这一段**完全不需要本模组参与**。

### 3.2 市场冲击（**本模组显式补的那一次**）

灾害落地后额外下发**一次**突发事件冲击，降级链：

| 优先级 | 条件 | 行为 | 幅度/时长 |
|---|---|---|---|
| ① | 主模组提供 `TriggerCustomMarketEvent` | 一条精确冲击：`scope=sector`（板块取灾害的首选板块）+ 严重度幅度 | 按严重度精确计算 |
| ② | 探测不到该入口 | 按严重度挑 1~2 个**目录**事件（`raw_material_spike` / `financial_crisis` / `mine_disaster`） | **取自目录本身**（公示记录如实写实际值） |
| ③ | 主模组未连接 / 关闭了推送 | 本次不下发 | — |

* 板块取值只能是 `Industry` / `Commerce` / `Services` / `Finance`（主模组的行业板块维度，
  **不是**上市板）。
* **同一场灾害只下发一次冲击**，同一板块绝不会被打两次（与 §3.1 的物理下滑叠加是**有意的**）。
* 探测到入口但返回 `false` ⇒ 视为「本次冲击无效」，**不**退化成别的行为
  （否则同一场灾害会被计两次冲击）；原因会写进公示记录的「市场侧」。
* 单次幅度上界 25% < 主模组的 ±30 夹取，因此不需要本模组再夹一次。

---

## 四、公示记录字段

每条记录包含（界面「记录」页，最多保留 60 条，分页显示）：

名称 · 真实/模拟 · 严重度 · 手动/随机 · 游戏日与时刻（`第 N 年 第 D 天 HH:MM`）·
落点坐标 · 影响半径（格）· 目标数（选中/请求）· **观测摧毁数** · **观测起火数** ·
是否在游戏内落地 + 原因 · 命中的 prefab 名 · 受灾产业 · 市场通道（自定义/目录/未下发）·
冲击次数 · 幅度合计 · 市场目标（板块/标的/全市场）· 目录事件名 · 标的 · 桥接状态 · 市场侧备注。

「观测摧毁/起火」是触发后延迟约 1.5 秒对 `Destroyed` / `OnFire` 计数做的**差值回填**，
不是估算。

---

## 五、游戏内灾害探测（prefab 枚举）

灾害 prefab 属于美术资产（在 `.cok` 资源包里），静态反编译看不到 ⇒ **只能运行时枚举**。

* 查询形状逐字照抄游戏自己的生成器
  （`ReadOnly<EventData>` + 族的 `...Data` + `Exclude<Locked>`）。
* 只要带 `Game.Prefabs.EventData` 的就是「事件 prefab」（运行中的事件实例没有它）。
* 命中关键字（`tornado` / `hail` / `thunder,lightning` / `forest,tree,wild` …）
  即归类；未命中的同族候选会**如实列在探测结论里**，方便核对版本差异。
* 未解锁（`Game.Prefabs.Locked`）的 prefab **不会被选中**，与游戏行为一致。
* 语义不符的候选会被**显式剔除**并在结论里单列（目前只有一项：
  车辆失控事故 `Lose Control Accident` —— 它带 `FireData` 是因为撞车会起火，
  但它不是建筑/森林火灾；本模组只做自然灾害，事故由游戏自身的车辆系统负责）。
* 设置页有「重新探测 prefab」按钮；探测结论同时写进 `NaturalDisaster.Mod.log`。

### ✅ 实测结果（游戏内跑出来的，最终依据）

```
Prefab scan #1: 候选 prefab 10 个，归类成功 7 个；
气象：Hail Storm / Lightning Strike / Tornado；
火灾：Building Fire / Forest Fire / Lightning Strike / Lose Control Accident；
水患：Flood / Tsunami；
摧毁来源：Building Collapse；
未归类候选：Lose Control Accident
```

⇒ 七种真实灾害**全部命中**：`Tornado` / `Hail Storm` / `Lightning Strike` /
`Building Fire` / `Forest Fire` / `Flood` / `Tsunami`。
水患有真实 prefab（洪水与海啸不是长期不可用项）；
模拟灾害的摧毁来源是 `Building Collapse`，因此「摧毁原因」文案语义正确。
`Lightning Strike` 同时满足气象与火灾两种组件，由气象族（雷暴）先认领，不会重复归类。

---

## 六、设置项

| 设置 | 默认 | 说明 |
|---|---|---|
| 启用自然灾害 | 开 | 总开关（含手动触发） |
| 允许摧毁建筑 | 开 | 关闭后模拟灾害不再摧毁任何建筑 |
| 允许真实气象灾害 | 开 | 关闭后只保留火灾与模拟地质灾害 |
| 把灾害推送给金融市场 | 开 | 关闭则只做游戏侧效果 |
| 即使地图禁用灾害也允许手动触发 | 关 | 打开后面板显示「覆盖地图设置」；随机模式**始终**尊重地图设置 |
| 默认严重度 | 中等 | 四档 |
| 随机模式 / 频率 / 间隔 / 三个每日上限 / 手动冷却 | 关 / 12% / 2 天 / 3·2·1 / 5 秒 | 见 §二 |

面板与游戏设置页写的是**同一个 `Setting.Current` 对象**，结构上不可能不一致。

---

## 七、构建与自检

在**本子项目根目录**：

| 目的 | 命令 |
|---|---|
| 编译 C# | `build-csharp.cmd` |
| 打包 UI | `build-ui.cmd`（首次先跑 `tools\link-shared-node-modules.cmd`） |
| 全部构建 | `build-all.cmd` |
| 领域层单测 | `tests\run-domain-tests.cmd` |
| cohtml 合规 | `tools\check-cohtml.cmd` |
| **产物 CSS 不得含 `font-family`** | `tools\check-no-font-family.cmd`（已并入 `verify-all`） |
| 契约交叉校验 | `tools\verify-contract.cmd` |
| **面板溢出真渲染测量** | `tools\panel-measure\measure.cmd` |
| 全量自检 | `tools\verify-all.cmd`（**默认不安装**；加 `-WithInstall` 才装机） |
| 装进游戏 | `tools\install-to-cs2.cmd`（**作者自行执行**） |

输出目录：`subprojects\NaturalDisaster\dist\NaturalDisaster\`
（`NaturalDisaster.dll` / `.mjs` / `.css` / `mod.json` / `Thumbnail.png`）。

**面板溢出测量**（`tools\panel-measure\`）不是"另写一份面板"：它 bundle 的是**真实组件**，
只把 `cs2/api` 换成极小替身，然后用本机自带的 Microsoft Edge headless（真实 Chromium 布局引擎）
渲染并断言「装得下 ⇒ 无滚动条 / 装不下 ⇒ 有滚动条且拖动有效 / 任何页签都不被裁」。
结果与前后对比见 [`docs/PANEL-SCROLL.md`](docs/PANEL-SCROLL.md)。
没装 Edge 时 `verify-all` 里该步以 SKIP 收尾，不算失败。

`.cmd` / `.ps1` **保持纯 ASCII**（非 ASCII 会让 cmd 在 OEM 码页下误解析；
PS 5.1 按系统码页读 `.ps1`）。`verify-all` 里有一道专门的编码检查。

---

## 八、游戏内验证步骤（作者执行）

1. `tools\install-to-cs2.cmd` 安装，`tools\restart-game-safely.cmd` 重启游戏。
2. 看 `Logs\Modding.log` 是否有 `Natural Disaster` 加载行；
   看 `Logs\NaturalDisaster.Mod.log` 里的 **`Prefab scan #1: ...`** ——
   这一行会列出「候选 prefab N 个 / 归类成功 M 个」以及气象 / 火灾 / 水患 / 摧毁来源的
   实际 prefab 名单。**这是验证 §五 的关键**：
   * 若「水患：无候选」，说明本版本没有海啸/洪水 prefab ⇒ 那两个灾害会显示不可用（属预期）；
   * 若某个灾害显示「同族候选未命中关键字」，把该行里的候选名记下来即可调整关键字。
3. 进城市 → 右上角「自然灾害」按钮 → 打开面板。
4. **火灾**：灾害页点「建筑火灾 → 触发」。观察：建筑起火、消防车出动、
   烧毁后留下废墟；「记录」页出现一条记录，且 1.5 秒后「观测摧毁/起火」由 0 变成实际数字。
5. **龙卷风**：若可用，点触发。观察漏斗出现并移动、路径上的建筑/树木被破坏。
6. **地震（模拟）**：点触发。观察落点半径内一批建筑变为废墟；记录里标注「模拟」。
7. **市场**：装主模组时，触发后打开交易所面板，应看到一条突发事件
   （名称形如「地震（严重）」，板块冲击）；未装主模组时本模组面板显示「主模组未连接」，
   且记录里「市场侧」写明原因。
8. **节流**：连续点同一按钮，第二次会提示冷却中；把「每日手动上限」设为 1 后第二天前无法再触发。
9. **随机模式**：开启随机、把频率调到 50%、间隔 0，等待若干游戏日；
   当游戏自身有灾害在生效时，面板「游戏自身灾害」会显示计数且随机掷骰被跳过。
10. **设置一致性**：在面板改「默认严重度」，再到游戏设置页（模组设置）确认是同一个值。

---

## 九、已知限制（如实说明）

* **洪水 / 海啸不改真实水位**：v1 只做沿岸建筑损伤 + 市场冲击，不做水位模拟。
  界面与本文都标注「水位未模拟」。
* **地震 / 陨石 / 天坑是模拟**：基础游戏没有这些 prefab，界面与记录都标注「模拟」。
  本模组**绝不**凭空造 prefab，也**绝不**手工写 `Destroyed` / `OnFire`
  （那会绕过游戏的废墟生成与电网水网簿记，污染存档）。
* **摧毁来源**：模拟灾害优先用游戏的「摧毁」类事件 prefab 作为来源；
  若本版本没有该类 prefab，则降级为无来源摧毁（建筑的「摧毁原因」文案可能显示未知），
  功能不受影响，面板会提示。
* **落点**：手动触发不提供地图点选；落点从城市中随机取一处建筑/树木
  （确定性随机，半径内的最近目标被选中）。半径 0 的灾害（单栋火灾）只烧落点那一栋。
* **市场冲击的幅度**在降级到目录事件时**由目录固定**，无法按严重度缩放 ——
  公示记录写的是**实际下发**的幅度，不是期望值。

---

## 十、面板布局与滚动（玩家报过"内容显示不全"）

面板**宽度与外距不变**（940px / top 56 / left 24），但：

* **高度按宿主实测**：`min(1400, 宿主高 − 56 − 24)` ⇒ 1600 高时 1400px、1080 高时 1000px；
  窗口再高也不超过 1400。旧版**没有任何高度上限**，内容一长就伸出视口下沿被裁掉。
* **内容区可滚动**：复用主模组已验证的 `OffsetScroll`
  （`ui\src\naturaldisaster\OffsetScroll.tsx`，与 `ui\src\exchange\ExchangeApp.tsx` 同一套实现）——
  自绘轨道 + 滑块（拖动是主路径）/ 点击轨道定位 / ▲▼ 翻页 / 滚轮是附加，
  位移走 `transform: translateY()` 而**不依赖 `scrollTop`**，因此内容不可能撑高面板。
* **滚动条是内容区的兄弟节点** ⇒ 拖动滑块时指针根本不在行上，
  「拖动期间误触发行点击」在结构上不可能发生。
* 内容装得下 ⇒ **滚动条整条不渲染**、高度=内容高；内容变短 ⇒ 偏移自动夹回 0。
* **每个页签独立测量**：切页签用 `key={tab}` 强制重挂 `OffsetScroll`，
  立刻重新量新内容高度（避免沿用上一页签高度而被裁且不出滚动条）。

真渲染实测数字（2560×1600 / 1920×1080，逐页签的前后对比）见
[`docs/PANEL-SCROLL.md`](docs/PANEL-SCROLL.md)。

---

## 十一、代码结构

```
subprojects\NaturalDisaster\
  src\Domain\           纯 C#（C# 5，旧版 csc.exe 编译，无 Unity/游戏依赖）
    DisasterCatalog.cs      10 个灾害定义（7 真实 + 3 模拟）
    DisasterRules.cs        严重度派生规则 + 确定性随机
    DisasterScheduler.cs    随机调度与节流（纯函数）
    MarketShockPlanner.cs   市场冲击与**降级链**（含目录镜像）
    DisasterState.cs        存档数据（调度器状态 + 公示记录）
    DisasterViews.cs        快照视图 + 所有格式化
    DisasterStore.cs        状态容器（界面线程 ↔ 模拟线程的唯一交界）
    ModDiagnostics.cs       领域层日志出口
  src\Game\
    DisasterRuntimeSystem.cs  运行时系统（观测、调度、落地、市场、落盘）
    DisasterApplier.cs        唯一的实体创建点 + 目标选择
    DisasterPrefabScanner.cs  运行时 prefab 枚举（含火灾族语义排除）
    MarketBridge.cs           主模组反射桥接（失败可重试、按参数个数选重载）
    DisasterPersistence.cs    Newtonsoft 落盘（按城市名分文件）
  src\UI\                 快照写入 + RawTriggerBinding
  src\Settings\           ModSetting + 中英文语言包
  ui\src\naturaldisaster\ React 面板（4 个标签页 + OffsetScroll 自绘滚动区）
  tests\                  领域层单测（run-domain-tests.cmd）
  tools\                  构建/校验/安装/重启/IL 探针
    panel-measure\        面板溢出**真渲染**测量（headless Chromium + 断言）
  docs\                   IL-EVIDENCE.md（IL 证据）、PHASE1-BRIEF.md（阶段一简报）、
                          PANEL-SCROLL.md（面板溢出实测记录）
```
