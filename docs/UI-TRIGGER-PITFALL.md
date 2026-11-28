# UI 触发器踩坑留档 · Cohtml 对布尔参数及其后参数静默丢弃

> 结论先行（2026-11-06 01:52 按 wb 的玩家日志实证修正，原标题「只送前 2 个参数」属过度泛化）：
> **分界不是「参数个数」而是「参数类型」——从布尔参数本身起、以及它后面的参数全部静默丢失。**
> - 纯 `string` / `number` 的参数，哪怕 5 个也能全到（`OnPlaceOrder` 已实证）；
> - 含布尔的多参触发器（如 `buyOption`）会从布尔那一位开始丢；
> - 稳妥做法仍是：**参数多于 2 个或含布尔 → 打包成单个字符串**。
>
> 首次踩中：2026-11-05 期权买入（玩家报「点了没反应」→ 修后又「只能买一张」）。
> 状态：已修（0.7.0 之后本地装机，未发布）；铁律已于 2026-11-06 按实证纠正。

## 一、现象（两次报障，同一个根因）

玩家按顺序报了三轮：

1. 「期权买入无反应」——点买入按钮，界面不动、持仓不出现。
2. 修完参数类型后：「依旧没反应」。
3. 修完兜底后：「只能买一张」，改不了张数。

## 二、决定性证据（日志，不是推测）

`FinanceExchange.Mod.log`：

```
buyOption args: asset=CHIRPAIR strikeIndex=0 isCall=True contracts=0 count=2
buyOption: 张数必须在 1–100 之间。
```

关键在 `count=2`：**UI 明明传了 4 个参数，C# 只收到 2 个**。

`bindings.ts` 当时是：

```ts
trigger("FinanceExchange", "buyOption", assetId, strikeIndex, isCall, contracts);
```

→ 第 3 个是**布尔**（`isCall`），从它开始，以及它后面的 `contracts`，全部**静默丢弃**，C# 侧拿不到、也不报错。

反证（同一份 `FinanceExchange.Mod.log`、同一次会话 11-05 22:37，这是纠正「只送前 2 个」的关键）：

```
OnPlaceOrder argumentCount=5   // JS 传 5 个：string/string/number/number/number，全部到达
buyOption    count=2           // JS 传 4 个：string/number/boolean/number，布尔起全丢
```

同一个运行时、同一次会话：**5 参全到 vs 4 参只到 2**。分界变量是类型不是个数——
引擎按位置解析，碰到布尔即截断其后全部。`OnBuyOption` 里自己的注释（「布尔参数之后的张数丢失」）
才是对的，是卡片标题把它泛化错了。

## 三、为什么排查绕了三个来回

前两轮我修的都是「C# 怎么读参数」：

| 第几轮 | 我以为是 | 实际 |
|---|---|---|
| 1 | `reader.Read(out int)` 遇到 JS 的 double 会抛，抛了后面全丢 | 这是次要因素，但不是主因 |
| 2 | 加 `ReadIntArg` / `ReadBoolArg` 容错 + `contracts≤0` 兜底成 1 张 | 让「点了没反应」变成「只能买一张」，把症状推进了一步 |
| 3 | **打印实际收到的参数个数** → 看见 `count=2` | 才定位到是引擎截断，不是我的解析问题 |

教训：**先证明参数到没到，再修解析**。一行 `count=N` 的日志省下两轮。

## 四、修法（现在生效的形态）

前端打包成单参数：

```ts
// ui/src/exchange/bindings.ts
export const buyOption = (assetId, strikeIndex, isCall, contracts) =>
  trigger("FinanceExchange", "buyOption",
    assetId + "|" + strikeIndex + "|" + (isCall ? 1 : 0) + "|" + contracts);
```

C# 侧解析（`FinanceExchangeUISystem.TryParsePackedOptionArgs`）：

```csharp
string[] parts = packed.Split('|');   // assetId | 数值 | 0/1 | 张数
// 资产名里不会出现 '|'，所以 3 段就够（老形态），4 段带张数
```

同时**保留旧的 2~4 参数解析路径**，老界面不会因为新版 C# 而失效。

## 五、铁律（2026-11-06 按实证纠正，后续所有新触发器照此办）

1. **参数类型只允许 `string` / `number`**，不要直接传布尔。
2. **布尔一律编码成 `0/1`**，打包或单独传都按这个来。
3. **参数多于 2 个、或含布尔 → 打包成单字符串**，格式 `主键|参数1|参数2|…`，用 `|`（资产 id 与公司 id 都不会含它）。
   > 纯 string/number 的多参直传已被 `OnPlaceOrder` 5 参实证可达，不必为它改造；但打包仍是本项目现行约定，新触发器优先打包。
4. **触发器里必须打印收到的参数个数与原值**（`count=N`），这是唯一能一眼分辨「没送到」和「解析错了」的手段。
5. 参数个数可能变化时，**C# 侧按段数容错**，不要写死 `parts[3]` 而不判长度。

## 六、同类风险点（待自查）

以下触发器目前仍是多参数形态，**在游戏里尚未实测**，建议后续统一改打包：

| 触发器 | 参数 | 位置 |
|---|---|---|
| `requestCapitalAction` | `assetId` + `kind(int)` + `fractionPercent(double)` | `FinanceExchangeUISystem.OnRequestCapitalAction` |
| `auctionOne` / `auctionAll` | 视实现而定 | 同上 |
| `loanApprove` / `loanReject` | id + 可能带金额 | 同上 |
| `mergerApprove` / `mergerReject` | 提案 id | 同上 |

> 单参数的（`setPriceLimit`、`bondBuy`、`subscribeIpo` 之类）不受影响。
> **待实证**：`setSmallWindowMode` / `setPaused` / `setTradingHours` 是「布尔在第 1 位」的老触发器，多版本在产、暂无反证，先按现状不动，等有日志再看。
> **0.7.2 新增触发器核查（wb 01:52，低风险）**：全部 string/number、无布尔——`setSellPlan`(3 参)、`setDipPlan`（2 参起，v2 全市场加第三个 `mode` 字符串）、`subscribeIpo`/`buyConvertibleBond`/`convertBond`(2 参)、`claim`/`arm`/`cancel`/`acceptBlockTrade`(1 参)。最坏情形是 `setSellPlan` 的 `dayCapPercent` 丢失 → 落回默认 10%，`targetShares` 不受影响、面板下一帧从 `ext.sellPlans` 读回，降级不致残；留到 0.7.3 与打包铁律一起做防御性加固。

## 七、时间线

| 时间 | 事件 |
|---|---|
| 22:19 | 玩家首次报「期权买入无反应」，日志 31 次 `张数必须在 1–100`，`count` 字段还没加 |
| 22:31 | 加容错读法 + `contracts≤0` 兜底成 1 张，装机 |
| 22:35 | 玩家复测：日志变成 `可用资金不足`（说明参数通了、钱不够），后又确认能买成 1 张 |
| 22:42 | 加打包 + C# 解析 + 张数步进器，装机 |
| 01:45 | 玩家要求留档，本文建立 |
| 01:52 | wb 补验被 429 打断的两项：用同会话日志实证「分界是类型不是个数」，本文标题与铁律据此纠正 |

---

## 八、规则修订（2026-11-14，重要）

本文最初写的结论是「Cohtml 只送前 2 个参数」。**这条不准确**，实测数据推翻了它：

| 触发器 | JS 实参 | C# 收到 | 结果 |
|---|---|---|---|
| `placeOrder` | 5（string, string, number, number, number） | **5** | ✅ 正常 |
| `buyOption` | 4（string, number, **boolean**, number） | **2** | ❌ 布尔及其后全丢 |

**真正的规则：Cohtml 的 `trigger` 遇到布尔实参时，会把它和它后面的参数一起静默丢弃。**
数字和字符串参数没这个问题（5 个都到得去）。

所以：
- ❌ 不是「超过 2 个参数就丢」
- ✅ 是「**参数里别出现 boolean**」

## 九、据此做的全量加固（2026-11-14）

三份 `bindings.ts` 里**所有**布尔实参已改成 `? 1 : 0`（共 10 个触发器）：

| 文件 | 触发器 |
|---|---|
| `ui/src/exchange/bindings.ts` | setSmallWindowMode · setPaused · setTradingHours · setPanelVisible · buyOption · closeOption |
| `subprojects/ExchangeExtension/ui/src/extension/bindings.ts` | riskRemoveWarning · setLawEnabled · setTradingHours · setPanelCompact · setExtensionEnabled |
| `subprojects/NaturalDisaster/ui/src/naturaldisaster/bindings.ts` | setEnabled · setRandomEnabled · setAllowDestruction · setAllowRealWeather · setPushMarketShock · setOverrideMapSetting |

C# 侧对应地全部改成**同时接受 int(1/0) 与 bool**：
`FinanceExchangeUISystem.ReadBoolArg` / `ExtensionUISystem.ReadBoolArg` / `DisasterUISystem.ReadBool`。
这样任何一边漏改都不会静默失效（旧写法 `reader.Read(out bool)` 遇到 1/0 会抛，被 catch 吞掉 ⇒ 表现为"点了没反应"）。

**注意**：`NaturalDisaster` 的 `ReadBool` 原来只读 bool，界面若发 1/0 会直接失败并写
「trigger argument is not a bool」—— 这正是"开关点了没反应"的典型成因，现已修。

## 十、教训（比结论更值钱）

1. **先证明参数到没到，再修解析**：一行 `count=N` 的日志省下两轮瞎改。
2. **规则要拿反例验证**：`placeOrder` 一直是 5 个参数正常工作 —— 如果我早看它一眼，
   就不会写出"只送 2 个"这条错规则。
3. **批量文本替换必须带护栏**：本轮用脚本批量替换 `reader.Read(out x)` 时误伤了
   `ReadIntArg`/helper 自身，把两个 UI 文件改成不能编译，最后靠归档副本才恢复。
   改大文件应当「定位方法 → 只在方法体内替换 → 每次改完立刻编译」。
