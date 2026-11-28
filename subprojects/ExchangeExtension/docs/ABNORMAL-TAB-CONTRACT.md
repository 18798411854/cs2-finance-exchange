# 「股价异动」页签 · 数据契约（交接给异动监管线）

> 状态（v0.5.7 更新）：**界面与 C# 数据链路均已接通**。
> `snapshot.abnormal` 由 `ExchangeBridge.TryReadAbnormalPanel()` 从主模组快照的
> `Abnormal` 面板**只读转发**；页签顶部的「异动预告」由
> `TryReadAbnormalForecast()` 从主模组 `assets[]` 的 5 个**已有**字段转发
> （**主模组一个快照键都没加**）。本文保留原始字段清单，并新增 §2.4。

---

## 1. 结论（grep 结果，v0.5.6 首次落地时的记录）

在第 1 步的只读排查里（`src\Domain\`、`src\UI\`、`subprojects\ExchangeExtension\src\`）：
在第 1 步的只读排查里（`src\Domain\`、`src\UI\`、`subprojects\ExchangeExtension\src\`）：

| 项 | 结果 |
| --- | --- |
| 主模组是否已有「异动」相关的快照键 / 公开方法？ | **没有**。全仓只有 `RegulationRules.IsAbnormalOrder(...)`（**异常交易大单**判定，不是股价异动监管）、`SuspendAsset("abnormal volatility")` 这类停牌原因字符串，以及龙虎榜的 `LeaderboardEntry`（只有 `ChangePercent` / `TurnoverPercent` / `Cumulative3DayPercent`）。 |
| `abnormal` / `moveAlert` / `PriceMove` / `异动` 快照键 | **0 处**（不含 node_modules / Unity PackageCache）。 |
| 结论 | 数据源**在途** ⇒ 界面先按 mock 做完并出图，字段清单见第 2 节。 |

⚠️ 界面**不会**用龙虎榜数据反推异动：龙虎榜是「当日涨幅 / 当日换手 / 3 日累计涨跌幅」，
不含 **方向、相对指数累计偏离、停牌核查、解除日、公告**，硬凑就是编数据。

---

## 2. 需要下发的字段（请异动线照抄）

### 2.1 顶层键：`abnormal`

挂在**子项目**的快照上（`ExchangeExtension/snapshot`，即 `RegulationSnapshot`），
由 `subprojects\ExchangeExtension\src\UI\ExtensionSnapshotWriter.cs` 写出。

界面侧的读取顺序（`types.ts` 的 `ABNORMAL_KEYS`）：
`abnormal` → `abnormalMoves` → `moveAlerts` → `priceMoves`。
**规范名就用 `abnormal`**；用别名也能跑，但只能命中一个。

```text
snapshot.abnormal = {
  ready:         bool,      // true = 本节有效（异动监管已上线）
  failureReason: string,    // 读取失败原因，成功时写 ""（界面原样显示，不藏 bug）
  rows:          AbnormalMove[]
}
```

> `ready=false` 或整个 `abnormal` 键缺失 ⇒ 页签显示**诚实空态**
> （「异动监管数据尚未接入」），不会显示「0 只异动」去误导玩家。

### 2.2 一行 `AbnormalMove`

| # | 字段 | 类型 | 必填 | 语义 / 取值 | 缺失时界面行为 |
| --- | --- | --- | --- | --- | --- |
| 1 | `assetId` | string | ✓ | 标的 id（稳定键，用于行 key 与回查） | 退回用 `symbol` |
| 2 | `symbol` | string | ✓ | 交易代码（如 `XYNY`） | 显示 `—` |
| 3 | `name` | string | ✓ | 公司显示名（**不要**在这里加 ST 前缀，那是风险警示线的 `name`） | 显示 `—` |
| 4 | `price` | double | ✓ | 最新价 | `0.00` |
| 5 | `changePercent` | double | ✓ | 当日涨跌幅（%，带符号，**不要**乘 100） | `0.00%` |
| 6 | `direction` | string | ✓ | **冻结值**：`"up"` = 上涨异动 / `"down"` = 下跌异动 | 按 `cumulativeDeviationPercent` 符号兜底；都为 0 则显示 `—` |
| 7 | `windowDays` | int | ✓ | 观察窗口（交易日）：`3` = 3 日口径 / `5` = 5 日严重口径 | `0` ⇒ 文案不写窗口 |
| 8 | `cumulativeDeviationPercent` | double | ✓ | **相对指数**的累计偏离（%，带符号；正 = 跑赢指数） | `0.00%` |
| 9 | `detectedDay` | int | ✓ | **进入异动**的游戏日 | `-1` ⇒ 显示 `—` |
| 10 | `releaseDay` | int | ✓ | **预期解除 / 实际解除**的游戏日；未知写 `-1` | `-1` ⇒ 显示「待定」 |
| 11 | `released` | bool | ✓ | 是否**已解除**（true 时第 10 项是实际解除日） | `false` |
| 12 | `severity` | string | ✓ | **冻结值**：`"general"` = 一般异动 / `"severe"` = 严重异动 | 按 `general` |
| 13 | `trigger` | string | ✓ | **冻结代码**：`deviation3`（3 日偏离）/ `turnover3`（3 日换手）/ `severe5`（5 日严重） | 由 `severity` + `windowDays` 推导；仍推不出就原样显示代码 |
| 14 | `turnoverPercent` | double | ○ | 窗口内累计换手率（%，公告正文用） | `0.00%` |
| 15 | `suspended` | bool | ✓ | 是否**停牌核查** | `false` |
| 16 | `announcementTitle` | string | ○ | 公告标题；空串 ⇒ 界面用「`{name} 股票交易异常波动公告`」 | 自动生成 |
| 17 | `announcementBody` | string | ○ | 公告正文（`\n` 分段）。**建议下发**：这是玩家点开看到的内容 | 界面用第 4/5/6/8/9/10/12/13/14 项**真实字段**拼一段可核对正文 + 一行脚注说明「本条由快照字段即时生成」 |

补充约定：

* **所有百分比都直接给百分数**（`8.42` 表示 8.42%），不要再乘 100；
* `direction` / `severity` / `trigger` 是**冻结字符串**，大小写用小写；界面不认识的值不会崩（见上表兜底），但会显示得不好看；
* 排序 / 筛选 / 摘要**全部由界面现算**，C# 侧**不需要**提供 `upCount` / `downCount` 之类的计数；
* 建议同样只镜像**最近一批**异动（界面一屏约 10 行，给 40 行足够）。

### 2.3 建议的 C# 视图（可直接照抄，风格与 `RiskWarningView` 一致）
```csharp
[Serializable]
public sealed class AbnormalMoveView
{
    public string assetId;
    public string symbol;
    public string name;
    public double price;
    public double changePercent;
    public string direction;                  // "up" / "down"
    public int windowDays;
    public double cumulativeDeviationPercent;
    public int detectedDay;
    public int releaseDay;                    // -1 = 未知
    public bool released;
    public string severity;                   // "general" / "severe"
    public string trigger;                    // "deviation3" / "turnover3" / "severe5"
    public double turnoverPercent;
    public bool suspended;
    public string announcementTitle;
    public string announcementBody;

    public AbnormalMoveView()
    {
        assetId = string.Empty;
        symbol = string.Empty;
        name = string.Empty;
        direction = string.Empty;
        severity = "general";
        trigger = string.Empty;
        announcementTitle = string.Empty;
        announcementBody = string.Empty;
        releaseDay = -1;
        detectedDay = -1;
    }
}

[Serializable]
public sealed class AbnormalView
{
    public bool ready;
    public string failureReason;
    public List<AbnormalMoveView> rows;

    public AbnormalView()
    {
        failureReason = string.Empty;
        rows = new List<AbnormalMoveView>();
    }
}
```

writer 里加一段（`ExtensionSnapshotWriter.cs`，API 与 `WriteRisk` 完全同款）：

```csharp
private static void WriteAbnormal(IJsonWriter writer, AbnormalView abnormal)
{
    if (abnormal == null)
    {
        writer.WriteNull();
        return;
    }

    writer.TypeBegin("ExchangeExtension.AbnormalView");

    writer.PropertyName("ready");
    writer.Write(abnormal.ready);

    writer.PropertyName("failureReason");
    writer.Write(abnormal.failureReason ?? string.Empty);

    writer.PropertyName("rows");
    if (abnormal.rows == null || abnormal.rows.Count == 0)
    {
        writer.ArrayBegin(0u);
        writer.ArrayEnd();
    }
    else
    {
        writer.ArrayBegin((uint)abnormal.rows.Count);
        for (int i = 0; i < abnormal.rows.Count; i++)
        {
            AbnormalMoveView row = abnormal.rows[i];
            writer.TypeBegin("ExchangeExtension.AbnormalMoveView");
            writer.PropertyName("assetId");      writer.Write(row.assetId ?? string.Empty);
            writer.PropertyName("symbol");       writer.Write(row.symbol ?? string.Empty);
            writer.PropertyName("name");         writer.Write(row.name ?? string.Empty);
            writer.PropertyName("price");        writer.Write(row.price);
            writer.PropertyName("changePercent");writer.Write(row.changePercent);
            writer.PropertyName("direction");    writer.Write(row.direction ?? string.Empty);
            writer.PropertyName("windowDays");   writer.Write(row.windowDays);
            writer.PropertyName("cumulativeDeviationPercent"); writer.Write(row.cumulativeDeviationPercent);
            writer.PropertyName("detectedDay");  writer.Write(row.detectedDay);
            writer.PropertyName("releaseDay");   writer.Write(row.releaseDay);
            writer.PropertyName("released");     writer.Write(row.released);
            writer.PropertyName("severity");     writer.Write(row.severity ?? string.Empty);
            writer.PropertyName("trigger");      writer.Write(row.trigger ?? string.Empty);
            writer.PropertyName("turnoverPercent"); writer.Write(row.turnoverPercent);
            writer.PropertyName("suspended");    writer.Write(row.suspended);
            writer.PropertyName("announcementTitle"); writer.Write(row.announcementTitle ?? string.Empty);
            writer.PropertyName("announcementBody");  writer.Write(row.announcementBody ?? string.Empty);
            writer.TypeEnd();
        }

        writer.ArrayEnd();
    }

    writer.TypeEnd();
}
```

### 2.4 顶层键 `abnormalForecast`（「异动预告」区，v0.5.7 新增）

页签**顶部**的「异动预告（再涨/再跌多少将触发）」用这一节。
数据源是主模组快照 `assets[]` 的 6 个 `AssetQuote` 公开字段，
由 `ExchangeBridge.TryReadAbnormalForecast()` 反射转发。

- 其中 5 个**本来就有**：`AbnormalMoveLevel / PercentToUpTrigger / PercentToDownTrigger /
  ForecastTriggerKind / AbnormalLockedUntilDay`；
- 为"区分一般 / 严重口径"**新增 1 个每标的键** `abnormalWindowDays`（主模组只加这一个键，
  其余逻辑零改动；`tools\verify-snapshot.ps1` 已登记）。

```text
snapshot.abnormalForecast = {
  ready: bool,            // 读到 assets[] 即 true
  failureReason: string,  // 读不到时写明原因（空串 = 没问题）
  rows: ForecastRow[]     // 全部标的（含"太远 / 数据不足"，**过滤由界面做**）
}

ForecastRow = {
  assetId, symbol, name, price, changePercent,
  moveLevel,             // 0 正常 / 1 异常波动 / 2 严重异常波动
  percentToUpTrigger,    // 再涨多少个百分点触发（口径见 windowDays）
  percentToDownTrigger,  // 再跌多少个百分点触发（口径见 windowDays）
  windowDays,            // 3 = 一般异动（3 日累计偏离 ±20%）
                         // 5 = 严重异动（5 日累计偏离 ±60%）
                         // -1 = 口径未知（旧版主模组没下发）
  forecastTriggerKind,   // none / deviation / turnover / triggered
  lockedUntilDay         // 市民+机构卖出锁定到期日（-1 = 未锁定）；**玩家不受影响**
}
```

**为什么要 `windowDays`（严重异动能不能预告）**：
主模组算预告时在 **3 日窗口（±20%）与 5 日窗口（±60%）里取"更近的那个"**
（`ExchangeStore.RefreshAbnormalWindowLocked`），所以**严重异动当然有预告**，
但同一个 `X%` 既可能是"离一般还差 X"，也可能是"离严重还差 X" ——
两者后果差一个停牌核查（`SevereHaltDays = 1`）和 1.8 倍情绪冲击。
没有 `windowDays` 界面只能笼统写"触发上涨异动"，等于把两种口径混为一谈。
有了它，界面把 **5 日** 口径写成「再涨 X% ⇒ 严重异动」、触发类型列写「5 日严重」。
（`-1` ⇒ 触发类型列写「口径未知」，**不假装成一般口径**。）

> 若将来要**同时并列**"离一般差多少 / 离严重差多少"（而不是只给更近的那个），
> 需要再加两对距离键（4 个）；当前只发了"最近的那个"，与领域层的判定顺序一致。

**哨兵值（界面必须原样尊重，绝不能换算成 0）**：
`-1` = 窗口样本不足（显示「数据不足」，不进表、只在标题里计数）；
`-2` = 已异动（两列显示「已触发」，排序时**排在最后**）。

界面展示规则（阈值属于**展示**规则，因此写在 UI 这一侧）：

| 项 | 规则 |
| --- | --- |
| 进表条件 | 正常标的且 `min(up, down) ≤ 5` 个百分点；**已异动**恒保留（排最后）；「数据不足」不进表 |
| 排序 | 离触发由近到远（`min(up, down)` 升序），已异动最后，同值按代码升序 |
| 拥堵程度 | `< 1%` ⇒「临近」标签（警示色）；`1–3%` ⇒「接近」；其余「—」 |
| 口径 | `windowDays ≥ 5` ⇒ 距离后缀「严重异动」+ 触发类型「5 日严重」；否则「上涨/下跌异动」+「3 日偏离 / 3 日换手」；`-1` ⇒「口径未知」 |
| 空态 | 无任何临近标的 ⇒ 一行「当前没有临近异动的股票」 |
| 说明行 | 表下一行小字：市民/机构在临近异动时避让、玩家可顶到异动触发 10 日卖出锁定 |

---

## 3. 界面已实现的规则（不需要再讨论）

| 项 | 实现 |
| --- | --- |
| 页签位置 | 第 3 个，**紧跟「风险警示」之后**，标签「股价异动」 |
| 页签角标 | **未解除**的异动只数（`N 异动`），0 时不显示 |
| 表格列 | 代码 · 名称 · 现价 · **涨跌幅（涨红 #f7646a / 跌绿 #2fa84f）** · **方向**（`↑ 上涨异动` / `↓ 下跌异动` 标签） · **累计偏离**（±X%） · **触发条件**（3 日偏离 / 3 日换手 / 5 日严重，严重异动加红框标签） · **进入异动时间**（第 N 天） · **解除异动时间**（预计 第 N 天 / 已解除 / 待定） · **停牌核查**（已停牌 / 否） · 公告按钮 |
| 排序 | 未解除在前（**severe 优先**，同档按进入日由新到旧），已解除按解除日**倒序**在后，最后按代码升序 |
| 筛选 | 全部 / 上涨异动 / 下跌异动（三个切换按钮） |
| 摘要 | 上涨异动 N 只 · 下跌异动 N 只 · 停牌核查 N 只（**由 rows 现算**） |
| 弹层 | 点整行或「异动公告」按钮 ⇒ 该股公告：标题 + 元信息行 + 正文分段；**四个关闭入口**：右上角 `✕`、底部「关闭」、`Esc`、点遮罩空白；遮罩不会挡住关闭按钮 |
| 空态 | `abnormal` 缺失 ⇒「异动监管数据尚未接入」（不显示 0）；`ready` 但无行 ⇒「当前没有处于异动监管中的股票」；筛选后为空 ⇒ 提示切回全部 |
| 顶部「异动预告」 | 页签最顶部（已异动名单之上）：代码/名称/现价/涨跌幅/**再涨 ⇒ 上涨异动**/**再跌 ⇒ 下跌异动**/触发类型/拥堵程度/状态；只显示 ≤5pp + 已异动（排最后）；表下一行机制说明（见 §2.4） |

---

## 4. 证据

* 截图（本目录，1920×1080，真实 Chromium 渲染同一份 CSS Module）：
  * [`abnormal-all-1920.png`](abnormal-all-1920.png) —— 全部方向（上涨 5 / 下跌 4 / 停牌 2）
  * [`abnormal-up-1920.png`](abnormal-up-1920.png) —— **上涨异动**（筛选按下）
  * [`abnormal-down-1920.png`](abnormal-down-1920.png) —— **下跌异动**（筛选按下）
  * [`abnormal-modal-1920.png`](abnormal-modal-1920.png) —— 异动公告弹层（✕ + 关闭 可见）
  * [`abnormal-modal-auto-1920.png`](abnormal-modal-auto-1920.png) —— 主模组**未下发正文**时界面自拼的公告
* 三档布局审计：`tools\panel-measure\measure.cmd` → **1280/1920/2560 三档均为 0 违规**（24 场景 = 8 页签 × 3 档）。
* 关闭入口功能验证（headless 真渲染，`?shot=abnormal-close-check`）：

  ```text
  CLOSE_CHECK row-open=yes footer-close=closed x-close=closed backdrop-close=closed esc-close=closed
  ```

  即：点行能开；底部「关闭」、右上角 `✕`、点遮罩空白、按 `Esc` **四条路都能关掉**。
* mock 数据只存在于 `tools\panel-measure\mock.ts`，**不进游戏包**。

### 4.1 v0.5.7（「异动预告」区）新增证据

* 截图（1920×1080，真实 Chromium 渲染同一份 CSS Module）：
  * [`abnormal-forecast-1920.png`](abnormal-tab/abnormal-forecast-1920.png) —— 顶部「异动预告」：3 个「临近」+ 3 个「接近」+ 1 个「—」+ 末尾「已异动」
  * [`abnormal-forecast-empty-1920.png`](abnormal-tab/abnormal-forecast-empty-1920.png) —— 无临近标的 ⇒「当前没有临近异动的股票」（标题里仍报「数据不足 2 只」）
* 三档布局审计：`tools\panel-measure\measure.cmd` → **1280/1920/2560 均为 0 违规**，
  33 条断言 0 失败；其中 6 条专门钉住预告的展示规则（行数 8 / 首行最临近 / 末行已异动 /
  「临近」标签 3 个 / 严重口径标「5 日严重」/ 严重口径写「⇒ 严重异动」）。
* 数据链路：`ExchangeBridge.TryReadAbnormalPanel()`（转发主模组 `Abnormal` 面板）+
  `TryReadAbnormalForecast()`（转发 `assets[]` 的 6 个预告字段）。
  **主模组只新增 1 个键** `abnormalWindowDays`（用于区分一般 / 严重口径）。

---

## 5. 本次改动到的文件（共享文件只做**追加**，未改任何既有声明）

| 文件 | 改动 | 冲突面 |
| --- | --- | --- |
| `ui/src/extension/AbnormalTab.tsx` | **新增**（本页签全部逻辑，559 行） | 新文件，无冲突 |
| `ui/src/extension/styles.css` | **末尾追加** `.abn*` 段 + `.tabBarScroll`（约 490 行） | 追加；既有类零改动 |
| `ui/src/extension/types.ts` | **新增** `RegulationAbnormalMove` / `RegulationAbnormalView` / `snapshot.abnormal` + `readSnapshot` 内的 `readAbnormal()` | 追加；既有字段零改动 |
| `ui/src/extension/ExtensionPanel.tsx` | 页签表加第 3 项「股价异动」+ 渲染分支 + 角标；`.tabBar` 元素**多挂一个类** `tabBarScroll` | ⚠️ 别线若同时改这个文件，注意合并 |
| `tools/panel-measure/mock.ts` / `entry.tsx` | 异动 mock、`?shot=abnormal*` 截图模式、关闭入口验证、页签断言 7→8 | 仅离线测量工具 |
| `docs/ABNORMAL-TAB-CONTRACT.md`、`docs/abnormal-tab/*.png` | **新增** | 新文件 |
| ~~`RiskTab.tsx`~~ / ~~`RegulationTab.tsx`~~ / 主模组 C# / 版本号 | **一行未动** | — |

### 5.1 v0.5.7「异动预告」的改动面（子项目为主，主模组只 +1 键）

| 文件 | 改动 |
| --- | --- |
| `src/Domain/RegulationSnapshot.cs` | **新增** `AbnormalView` / `AbnormalMoveView` / `AbnormalForecastView` / `AbnormalForecastRowView`（追加，既有声明零改动） |
| `src/Domain/ExtensionState.cs` | `ExtensionSnapshot` 加 `abnormal` / `abnormalForecast` 两个字段（追加） |
| `src/Domain/ExtensionStore.cs` | 两个只读镜像字段 + setter + `FillRegulation` 赋值（追加，**不落盘**） |
| `src/Game/ExchangeBridge.cs` | **新增** `TryReadAbnormalPanel()` / `TryReadAbnormalForecast()` + 反射字段解析 + `ToIntOr` / `ToDoubleOr`（追加） |
| `src/Game/ExtensionRuntimeSystem.cs` | 每 tick 两次只读桥接调用（追加 4 行） |
| `src/UI/ExtensionSnapshotWriter.cs` | **新增** `WriteAbnormal()` / `WriteAbnormalForecast()` 并挂到快照（追加） |
| `ui/src/extension/types.ts` | **新增** `RegulationAbnormalForecastRow` / `...View` + `abnormalForecast` 字段 + `readAbnormalForecast()`（追加） |
| `ui/src/extension/AbnormalTab.tsx` | **追加** 顶部「异动预告」区块（`AbnormalForecastSection` / `ForecastRow`）；既有名单逻辑一行未改 |
| `ui/src/extension/styles.css` | **末尾追加** `.abnFc*` 段；既有类零改动 |
| `tools/panel-measure/mock.ts` / `entry.tsx` | 预告 mock + `?shot=abnormal-forecast[-empty]` + 6 条展示规则断言（含严重口径） |
| `tools/verify-contract.ps1` | ① 把 `abnormal` / `abnormalForecast` 的键登记进 section 2；② **修好货币符号 guard**：format.ts 只是 re-export 共享层常量，检查器改为顺着 re-export 找到真正写字面量的 `ui\src\shared\format.ts` 再比对（不再误报 `ts=''`，也**没有**把检查放宽成"找不到就跳过"） |
| 主模组 C#（`src/**`） | **新增 1 个每标的键** `abnormalWindowDays`（`Models.cs` 字段 / `ExchangeStore` 赋值 / `ExchangeSnapshotWriter` 写出 / `tools\verify-snapshot.ps1` 登记 / 根 `ui\src\exchange\types.ts` 声明）。**其余主模组逻辑零改动**（5 个预告字段与 `Abnormal` 面板本来就 public） |

### 为什么要动 `.tabBar`（这是唯一"额外"的改动）

第 8 个页签加进来后，页签条内容宽 **1338px** > 1280 档视口宽 **1250px**，
而 `.panel` 是 `overflow:hidden` ⇒ 最右侧「法规」页签会被裁掉、**玩家点不到**
（三档审计当时在 1280 档报 2 类共 32 处违规，正是这个原因）。

修复：**只新增一个类** `.tabBarScroll { overflow-x:auto; overflow-y:hidden }` 并挂到页签条元素，
`.tabBar` 自己的声明一个字都没改。宽屏（≥1338px —— 游戏内 1920/2560 两档都满足）**零变化**；
只有窗口化到 1280 左右时页签条才横向滚动 —— 远好过"页签被裁掉点不到"。
修完后三档审计回到 **0 违规**，见 [`abnormal-all-1280.png`](abnormal-all-1280.png)。

> 若不想窄屏出现滚动条，替代方案是把页签条改成两行，但那必须改既有类的
> `height`（54px）→ 违反铁律；本线按铁律选择了"只加类"。
