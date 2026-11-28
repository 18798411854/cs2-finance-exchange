# 交易所建筑（交易中心）· ExchangeBuilding

天际线 2（Cities: Skylines II）模组：给「天际线金融交易所」加一座**交易中心**建筑。
是 `FinanceExchange`（主模组）的**独立子模组**：可单独装卸，主模组不在时不崩溃。

---

## 一、它做什么

| 行为 | 说明 |
|---|---|
| **一座可放置的交易中心** | 运行时复制游戏里现有的商业高层（实测模板 `EU_CommercialHigh01_L5_6x6`，6×6 格 / 高 48.4 m）⇒ **零美术资产** |
| **等级 0–5** | 跟随**交易所等级**（取 `min(交易所等级, 5)`）；城里没有交易中心时恒为 0 |
| **两条效果** | 交易手续费折扣 **3% × 等级**（0→15%）· 市银行授信额度加成 **10% × 等级**（0→50%） |
| **每城一个** | 方案 A：已有 1 座 ⇒ 建造菜单里该项**被遮蔽**；方案 B：万一有多座 ⇒ 自动拆除多余、**保留最早一座** |

面板会显示一句：**“由交易中心 Lv.N 提供：手续费折扣 X%，市银行授信 +Y%”**（等级为 0 时不显示）。

---

## 二、⚠️ 已知行为（透明披露）

1. **本模组会写主模组的设置项。**
   为了把两条效果接到主模组，本模组会改写 `FinanceExchange` 设置里的
   **交易手续费率**（`TradingFeePercent`）与**授信额度系数**（`BankCreditLimitFactor`），
   并调用主模组公开的 `ExchangeStore.SetCityBankSettings(...)` 让银行立即生效。

2. **数值会还原。**
   本模组会记住改动前的**基础值**；当交易中心被拆掉、等级降到 0、或在设置里关闭本模组时，
   两个设置项会**自动还原**成你原来的数值。

3. **你自己改设置不会被覆盖。**
   如果你手动改了手续费率/授信系数，本模组会把你的新值当成新的基础值（不会再把旧值写回去）。

4. **建造菜单里「交易中心」在「公园和广场 → 大型公园」下面**（实测 prefab 的菜单分组是 `LargeParks`，属于基础游戏的公园服务子分类）。我们**不会**用 `Locked` 组件去隐藏菜单项 —— ECS 的 `Exclude<Locked>` 只看组件存在性、不看启用状态，加了就永久看不见（这正是玩家两次「菜单里找不到」的根因）。「每城一个」只靠拆除多余建筑保证。

5. **拆除多余建筑会留废墟。**
   方案 B 走的是游戏自身的摧毁流程，所以**会留下废墟**，需要你自己铲掉。
   （我们没有找到"静默删除"的可靠入口：`Game.Common.CleanUpSystem` 的清理队列是由各系统自行推入的，
   直接给实体加 `Deleted` 标记**不保证**被回收。贸然强删有毁存档风险，因此不做。）

6. **手续费折扣在费率为 0 时看不出差别。**
   主模组该项默认 0（且不在设置界面显示）。0 打几折还是 0，面板会在 `effectNoteZh` 里说明。

7. **模板外观是复用游戏自带的现成建筑**，不是定制模型。想换成"上海证券交易所"那种圆形+穹顶外观，见 [APPEARANCE-FEASIBILITY.md](docs/APPEARANCE-FEASIBILITY.md)（结论：现在的做法只能"神似"；真模型必须先装 Unity 2022.3.62f2 走资产打包）。

---

## 三、安装

1. 构建：`build-csharp.cmd`（产物在 `dist\ExchangeBuilding\`）。
2. 把 `dist\ExchangeBuilding\` 整个目录放进 CS2 本地模组目录。
3. 进游戏 → 设置 → 模组 → 「交易所建筑」确认已启用。

不装主模组也能运行：建筑可放、等级为 0、两条效果不生效，日志会写 `Bridge: main mod not resolved`。

---

## 四、测试与自检

```
tests\run-domain-tests.cmd   → Domain smoke tests passed: 176（16 用例）
tools\verify-all.cmd         → 构建 + 单测 + 脚本纯 ASCII 检查
```

---

## 五、文档

| 文件 | 内容 |
|---|---|
| [FEASIBILITY.md](docs/FEASIBILITY.md) | 可行性研究（IL 证据：`DuplicatePrefab` / `AddPrefab` / `Locked` / 存档 ID） |
| [PROBE.md](docs/PROBE.md) | 只读探针两轮实测记录（几何丢失根因、模板选错根因） |
| [IMPLEMENTATION.md](docs/IMPLEMENTATION.md) | 实现说明：等级、效果接线、基线机制、日志 |
| [SNAPSHOT-FIELDS.md](docs/SNAPSHOT-FIELDS.md) | 面板用的 26 个快照字段契约 |
| [PLAYER-CHECKLIST.md](docs/PLAYER-CHECKLIST.md) | 给玩家的 5 步验收清单 |

---

## 六、目录结构

```
src\Domain\    纯领域层（C# 5，无 Unity 依赖，可离线单测）
src\Game\      运行时：prefab 登记 / 每城一个 / 等级与效果 / 反射桥
src\UI\        只读快照 + rescan 触发器（面板由别处实现）
src\Settings\  模组设置（产品 4 项 + 探针 6 项，中英双语）
tests\         领域层断言（176）
tools\         verify-all 自检
docs\          可行性 / 探针 / 实现 / 字段契约 / 玩家清单
```
