# 源码重复（分叉）说明 —— 监管 / 灾害两套代码各存两份

> **当前状态修正（2026-11-27）：以下第三节以前的内容是 2026-10-25 的历史快照。**
> 当前 `src/Mod.cs:70-90` 注册 root 的 NaturalDisaster 运行时与 UI，但 ExchangeExtension 的两行运行时注册保持注释；ExchangeExtension 的生产运行时来自独立模组 `subprojects/ExchangeExtension/`。
> root ExchangeExtension 仍因 `<Compile Include="src\**\*.cs" />` 编入主程序集，其 Setting 也在 `src/Mod.cs:52-61` 注册；因此“编进主程序集”不等于“运行时生效”。
> 改 NaturalDisaster UI 时仍须同步 `src/NaturalDisaster/DisasterUISystem.cs` 与 `subprojects/NaturalDisaster/src/UI/DisasterUISystem.cs`；改 ExchangeExtension 业务逻辑时应以独立子项目为准，root 仅在做同步善后时修改。

> **状态：两份副本已确认分叉，但发布会「不合并」（2026-10-25 决策）。**
> 本文件只做**记录与防后患**，不改变任何构建行为。
> 若将来决定合并，请以本文件的对照表为起点。

---

## 一、结论（一句话）

仓库里 **监管（ExchangeExtension）** 与 **灾害（NaturalDisaster）** 各存在**两份源码**：

| 副本 | 路径 | 命名空间 | 是否进 `dist` |
|---|---|---|---|
| **root 副本（生产）** | `src\ExchangeExtension\` · `src\NaturalDisaster\` | `FinanceExchange.ExchangeExtension.*`<br>`FinanceExchange.NaturalDisaster.*` | ✅ **进** `dist\FinanceExchange\FinanceExchange.dll` |
| **子项目副本（独立）** | `subprojects\ExchangeExtension\src\` · `subprojects\NaturalDisaster\src\` | `ExchangeExtension.*`<br>`NaturalDisaster.*` | ❌ 不进（各自产出独立程序集） |

**证据（生产方是 root 副本）**：

1. `FinanceExchange.Mod.csproj` 使用 `<Compile Include="src\**\*.cs" />`
   ⇒ 根目录 `src\` 下的**所有** `.cs`（含 `src\ExchangeExtension`、`src\NaturalDisaster`）都编进主程序集。
2. `src\Mod.cs` 注册的是 **root 副本**的类型：
   ```
   FinanceExchange.NaturalDisaster.Setting / DisasterRuntimeSystem / DisasterUISystem / DisasterStore
   FinanceExchange.ExchangeExtension.Setting / ExtensionRuntimeSystem / ExtensionUISystem / ExtensionStore
   ```
3. 构建产物 `dist\FinanceExchange\FinanceExchange.dll` 的字符串表里存在
   `FinanceExchange.NaturalDisaster` 与 `FinanceExchange.ExchangeExtension`，**不存在**
   `NaturalDisaster.MarketBridge`。
4. `dist\` 目录只有 `FinanceExchange\` 与 `CitizenFinance\` 两个子目录；
   `subprojects\*\dist\` 不存在 ⇒ 子项目副本**不参与发布**。
5. `build-all.cmd` 只调用 `build-csharp` / `build-ui` / `build-citizen` / `build-citizen-ui` / `verify-snapshot`，
   **不构建** `subprojects\*.csproj`。

---

## 二、分叉证据（逐文件对照）

行数用 `File.ReadAllLines(...).Length` 统计（含空行与注释）：
`root` = 根目录副本，`sub` = 子项目副本，`差异行` = `Compare-Object` 的对称差行数
（**只差命名空间前缀的文件 ≈ 2 行**：`namespace X.Y` ↔ `namespace FinanceExchange.X.Y`）。

### 2.1 监管 ExchangeExtension（26 个同名文件 + 1 个只在子项目里）

| 文件 | root | sub | 差异行 | 判定 |
|---|---:|---:|---:|---|
| `Game\ExchangeBridge.cs` | 714 | 986 | **1378** | 🔴 **实质分叉（+272 行）** |
| `Game\ExtensionRuntimeSystem.cs` | 577 | 567 | **292** | 🔴 **实质分叉（−10 行）** |
| `Game\PlayerMoneyBridge.cs` | 118 | 113 | **21** | 🟠 实质分叉（−5 行） |
| `Mod.cs` | — | 56 | n/a | ⚪ 只在子项目（主模组用 `src\Mod.cs`） |
| 其余 21 个文件 | 同 | 同 | 2 | ⚪ 仅命名空间/using 前缀 |

> 逐文件字节比对：**26/26 个同名文件 hash 均不相同**（因为每份都带自己的命名空间前缀），
> 因此**不能**用 hash 判断"是否分叉"，必须看上面这 4 个文件。

### 2.2 灾害 NaturalDisaster（17 个同名文件 + 1 个只在子项目里）

| 文件 | root | sub | 差异行 | 判定 |
|---|---:|---:|---:|---|
| `Game\MarketBridge.cs` | 302 | 512 | **642** | 🔴 **实质分叉（+210 行）** |
| `Game\DisasterRuntimeSystem.cs` | 765 | 765 | **4** | 🟠 行数相同但内容不同 |
| `Mod.cs` | — | 60 | n/a | ⚪ 只在子项目（主模组用 `src\Mod.cs`） |
| 其余 14 个文件 | 同 | 同 | 2 | ⚪ 仅命名空间/using 前缀 |

> 目录布局也不同：root 副本**扁平**（`src\NaturalDisaster\DisasterStore.cs`），
> 子项目副本带 `Domain\` `Game\` `UI\` `Settings\` 分层 ⇒ 按路径比对会全部"缺失"，
> 只能按**文件名**比对。

---

## 三、为什么本轮不合并（决策依据）

1. 发布会改动**构建结构**（`csproj` / 目录布局），风险大于收益；
2. 与"发布前只做最小修复"原则冲突；
3. 功能上**当前没有坏**：只有 root 副本进 `dist`，玩家装的永远是 root 那份。

---

## 四、后患与纪律（必读）

* ❗ **改监管 / 灾害逻辑前，先确认改哪一份**。
  * 想让**玩家**看到效果 ⇒ 改 **root**（`src\ExchangeExtension\` / `src\NaturalDisaster\`）。
  * 想让**独立子项目**也能用 ⇒ 必须**两份都改**。
* ❗ 只改一边**不会报错、不会编译失败**，只会**静默失效** —— 这是本文件存在的唯一理由。
* ❗ 两个 README 顶部已加醒目警告：
  `subprojects\ExchangeExtension\README.md` · `subprojects\NaturalDisaster\README.md`。
* ⚠️ `src\ExchangeExtension` 与 `src\NaturalDisaster` 里**没有** `Mod.cs`
  （主模组统一用 `src\Mod.cs` 注册两套系统），因此不要在 root 副本里另加 `Mod.cs`，
  否则会与主模组入口冲突。

---

## 五、将来合并时的候选步骤（仅记录，未执行）

1. 以 **root 副本**为基线（它是生产版本）；
2. 把子项目副本里**多出来的**逻辑（`ExchangeBridge` +272 行、`MarketBridge` +210 行）逐段比对，
   确认是否有 root 缺失的功能；
3. 若确认 root 已覆盖 ⇒ 删除 `subprojects\*\src\`，子项目 `csproj` 改为
   `<Compile Include="..\..\src\ExchangeExtension\**\*.cs" />`（需同时改命名空间引用）；
4. 若确认子项目有 root 缺失的功能 ⇒ 先移植到 root，再执行 3；
5. 合并后**必须**跑：`build-csharp.cmd`（0/0）· `tests\run-domain-tests.cmd`（exit 0）·
   `tools\verify-snapshot.cmd`（PASS, 277 keys）。

---

## 六、相关文件

* `FinanceExchange.Mod.csproj` —— `<Compile Include="src\**\*.cs" />` 决定了 root 副本进 dist
* `src\Mod.cs` —— 注册 root 副本的系统
* `build-all.cmd` —— 不构建 subprojects
* `subprojects\ExchangeExtension\ExchangeExtension.Mod.csproj` —— `<Compile Include="src\**\*.cs" />`（各自独立）
* `subprojects\NaturalDisaster\NaturalDisaster.Mod.csproj` —— 同上
