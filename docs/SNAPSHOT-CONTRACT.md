# 快照契约：核心区 + 扩展区（B 方案）

> 决策日期 2026-11-04（用户拍板）· 生效版本 v0.6.8 起
> 工具：`tools/verify-snapshot.ps1`（判定）· `tools/snapshot-ext-keys.txt`（扩展键白名单）

## 为什么要分两区

以前快照契约是**一个冻结的键集合（401 键）**。加任何玩法都要新增键 → 契约检查直接 FAIL
（`NOT REGISTERED`）→ 必须改断言、重跑全部基线。结果是「加一个功能」和「改一次架构」一样贵，
玩法建议书里过半条目都卡在这一步。

## 规则

| 区 | 位置 | 判定 | 计数 |
|---|---|---|---|
| **核心区** | `$expected` 列表（`verify-snapshot.ps1`） | 缺键或改名 = **FAIL**，删键 = FAIL | 401，**必须保持不变** |
| **扩展区** | 快照顶层 `ext` 对象 | 键名登记在 `snapshot-ext-keys.txt` 即通过 | **不计入 401** |

- `ext` 容器本身永远允许，且不计入核心键。**只在有数据时才输出**，不写空对象。
- 核心区可以**加**键，但要同步改 `$expected`（那是关键时刻，必须显式做，不能靠猜）。
- 扩展区的键仍要在 `ui/src/exchange/types.ts` 里声明（检查只是 warning，但漏了 UI 读不到）。

## 加一个扩展键的三步

1. 在 `src/UI/ExchangeSnapshotWriter.cs` 里，往顶层 `ext` 对象里写。
   **注意本工程用的是 Colossal 的 `IJsonWriter`，方法名不是 Newtonsoft 那套**（`WritePropertyName`/`WriteStartObject`/`WriteNumber` 都不存在），
   只有这几个：`PropertyName(string)` / `Write(value)` / `WriteNull()` / `TypeBegin(string)` / `TypeEnd()` / `ArrayBegin(n)` / `ArrayEnd()`：
   ```csharp
   writer.PropertyName("ext");
   writer.TypeBegin("FinanceExchange.ExchangeExt");   // 一个嵌套对象
   writer.PropertyName("dividendRate");
   writer.Write(ext.DividendRate);                    // 类型靠重载自动分派
   writer.TypeEnd();
   ```
   （多个扩展键共用一个 `ext` 对象，不要写两个 `ext`；数组用 `ArrayBegin(count)` + 每元素 `TypeBegin`/`TypeEnd` + `ArrayEnd()`。）
   **不想引入嵌套对象的话**，也可以把扁平键直接挂在顶层、用 `ext` 前缀命名（如 `extDividendRate`）——
   白名单只认「键名」，两种放法都通过；`ext` 对象胜在命名空间清楚，扁平键胜在零结构风险。
2. 把键名追加到 `tools/snapshot-ext-keys.txt`，一行一个（允许行尾 `# 说明`）。
3. 在 `types.ts` 声明（`ext?: { dividendRate?: number }` 这种可选嵌套写法）。

之后跑 `tools/verify-snapshot.cmd`，应该看到：

```
writer keys   : 402 (core 401 + ext 1)
snapshot contract: PASS (401 core keys + 1 ext)
```

**不需要**改 401、**不需要**重跑全基线。

## 约束（别把扩展区用成垃圾桶）

- **有上限的数组才能进 `ext`**：按值取前 N（照 `institutions[]` 的做法）。无上限数组虽然不破契约，
  但每拍都塞进快照 = 每拍都多传一份 JSON。
- **不要**为了绕过核心区判定把核心数据搬进 `ext`。核心区管的是「界面赖以工作的那批键」，
  搬家会让契约失去意义。
- 每标的（per-asset）的扩展键数量要**固定**，不能随标的数量增长。

## 验证记录（2026-11-04 实测）

| 场景 | 结果 |
|---|---|
| 不动写入器 | `PASS (401 core keys + 0 ext)` |
| 加探针键 + 登记白名单 | `PASS (401 core keys + 1 ext)` |
| 探针键从白名单移除 | `FAIL` → `NOT REGISTERED (writer writes it, list does not): extProbeKey` |
| 还原后 | `PASS (401 core keys + 0 ext)` |