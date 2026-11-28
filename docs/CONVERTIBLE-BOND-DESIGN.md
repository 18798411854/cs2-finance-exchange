# 可转债（Convertible Bond）设计文档

> **状态**：设计阶段（2026-11-06，T-20261106-005）
> **目标**：只出设计文档不动引擎。解决三个核心问题：
> 1. 债底与城投债定价口径对齐
> 2. 转股价/强赎/回售与审批解锁体系的关系
> 3. 转股守恒路径（债桶减、股票桶增，不得凭空价值）

---

## 一、它补的是什么缺口

当前模组已有**城投债**（`CityBondRules`）：玩家买入 → 持有收息 → 到期还本。这是一条**纯债权**路径。

可转债补的是「**债 + 期权**」的混合体：
- 向下有债底保护（最差情况当债券持有到期）
- 向上有转股期权（正股涨到转股价以上时，转股分享涨幅）
- 强赎/回售条款给双方一个「提前结束」的按钮

对玩家而言，可转债是**第一条「可以主动选择变成股票」的资产**。它让「债」和「股」两个桶之间多了一条可控通道。

---

## 二、债底与城投债定价口径对齐

### 2.1 城投债现有定价（基准）

```
IssuePricePercent = f(creditRating, termDays)
CouponPercent     = base + creditSpread
YieldPercent      = Coupon / IssuePrice × 100
```

- 发行价：按信用评级与期限查表（AAA 99%、AA+ 97%、AA 95%...）
- 票息：基准利率 + 信用利差
- 到期收益：票息 / 发行价

### 2.2 可转债债底对齐方案

可转债的**债底** = 同评级同期限城投债的发行价与票息。

| 项 | 城投债 | 可转债债底 | 理由 |
|---|---|---|---|
| 发行价 | `PricePercent(credit, term)` | **相同函数** | 债底必须可比，否则玩家无法判断「转债 vs 纯债」哪个划算 |
| 票息 | `base + spread` | **相同函数 × 0.6** | 可转债票息通常低于纯债（期权价值补偿），实测 A 股约为纯债的 50%~70% |
| 到期收益 | `Coupon / Price` | **相同公式** | 口径一致，玩家可直接对比 |

**关键约束**：可转债的 `IssuePricePercent` 与同评级城投债**完全相同**，唯一差异是票息打六折。这样玩家看到的「债底」就是「如果我不转股，最差能拿到的收益」，且这个收益与纯债可直接比较。

### 2.3 定价示例

假设某公司信用评级 AA、期限 5 年：

| | 城投债 | 可转债 |
|---|---|---|
| 发行价 | 95% | 95%（对齐） |
| 票息 | 4.5% | 2.7%（4.5% × 0.6） |
| 到期收益 | 4.74% | 2.84% |
| 转股期权 | 无 | 有（见第三节） |

玩家选择逻辑：
- 看好正股 → 买可转债（牺牲 1.9% 票息，换转股期权）
- 不看好 → 买城投债（拿满 4.74% 到期收益）

---

## 三、转股价/强赎/回售与审批解锁体系的关系

### 3.1 转股价

**转股价** = 可转债发行时约定的「每股转换价格」。

```
转换比例 = 面值 / 转股价
```

例：面值 100 元、转股价 25 元 ⇒ 每张可转债可换 4 股。

**转股价与正股价格的关系**：
- 正股 > 转股价 ⇒ 转股有价值（转债价格跟随正股上涨）
- 正股 < 转股价 ⇒ 转股亏损（转债价格贴近债底）

### 3.2 转股价与审批解锁体系的对接

现有审批解锁体系（`UnlockRules` / `CapitalActionRules`）控制的是「公司行为」（并购/增发/回购等）。可转债的转股**不属于公司行为**，而是**玩家主动选择**。

因此：
- **转股不需要审批**：玩家随时可申请转股（T+1 到账）
- **但转股受「解锁条件」约束**：只有当标的已解锁（`asset.Unlocked == true`）时才可转股
- **转股价调整**：若公司发生送股/拆股/分红等除权事件，转股价同步调整（与 A 股真实规则一致）

### 3.3 强赎条款（发行人权利）

**强赎** = 发行人有权在特定条件下提前赎回可转债。

触发条件（二选一）：
1. **正股连续 30 日 ≥ 转股价 × 130%**（正股涨太多，发行人逼你转股）
2. **未转股余额 < 发行总额的 10%**（剩余太少，清理尾债）

强赎价格 = 面值 × 103%（略高于面值，给玩家一个缓冲）

**玩家应对**：
- 若正股 > 转股价 ⇒ 转股（拿股票，价值更高）
- 若正股 < 转股价 ⇒ 接受强赎（拿 103% 面值现金）

### 3.4 回售条款（持有人权利）

**回售** = 持有人有权在特定条件下提前卖回给发行人。

触发条件：
- **正股连续 30 日 < 转股价 × 70%**（正股跌太多，保护玩家）

回售价格 = 面值 × 105%（略高于面值，补偿玩家）

### 3.5 与现有体系的接口

| 现有模块 | 可转债对接点 |
|---|---|
| `UnlockRules` | 转股前检查 `asset.Unlocked` |
| `CapitalActionRules` | 强赎/回售触发时发公告（与资本动作公告同通道） |
| `MarketEventRules` | 强赎/回售触发时打情绪冲击（与事件冲击同通道） |
| `ExchangeStore.s_Bond` | 新增 `ConvertibleBondState`（与城投债状态并列） |

---

## 四、转股守恒路径

### 4.1 核心约束

**债桶减 = 股票桶增**，不得凭空创造价值。

```
转股前：玩家持有 N 张可转债（面值 100 × N）
转股后：玩家持有 M 股正股（M = N × 100 / 转股价）

守恒等式：
  债桶减少 = N × 100（面值）
  股票桶增加 = M × 转股价 = N × 100 ✓
```

### 4.2 实现路径

```
ConvertBond(bondId, quantity):
  1. 校验：bond.Unlocked && asset.Unlocked && quantity <= playerHolding
  2. 计算：shares = quantity × 100 / conversionPrice（向下取整）
  3. 债桶：s_ConvertibleBond.PlayerHolding -= quantity × 100
  4. 股票桶：s_Trading.AddPosition(assetId, shares, entryPrice = conversionPrice)
  5. 存档：s_Revision += 1
  6. 公告：「玩家 XXX 将 N 张可转债转换为 M 股」
```

### 4.3 边界情况

| 场景 | 处理 |
|---|---|
| 转股后不足 1 股 | 退回现金（余额 = 面值 − shares × 转股价） |
| 标的停牌 | 允许转股（停牌不影响转换） |
| 标的退市 | 禁止转股（退市后无正股可换） |
| 存档迁移 | 旧档无 `ConvertibleBondState` ⇒ 空状态（与期权/财报/打新同口径） |

### 4.4 与城投债的隔离

可转债与城投债**共用同一套定价函数**（`CityBondRules.PricePercent` / `CouponPercent`），但**状态完全隔离**：

```
s_Bond              → 城投债状态（CityBondState）
s_ConvertibleBond   → 可转债状态（ConvertibleBondState，新增）
```

玩家可同时持有两者，互不干扰。

---

## 五、数值口径（提案）

| 项 | 取值 | 来源 / 理由 |
|---|---|---|
| 面值 | 100 元/张 | A 股标准口径 |
| 发行价 | 同评级城投债发行价 | 债底对齐 |
| 票息 | 同评级城投债票息 × 0.6 | 期权价值补偿 |
| 期限 | 5 年（1825 游戏日） | A 股可转债主流期限 |
| 转股价 | 发行前 20 日均价 × (1 + 溢价率) | 溢价率 5%~15%（稳定哈希） |
| 转换比例 | 面值 / 转股价 | 固定，除权时调整 |
| 强赎触发 | 连续 30 日 ≥ 转股价 × 130% | A 股标准条款 |
| 强赎价格 | 面值 × 103% | 略高于面值 |
| 回售触发 | 连续 30 日 < 转股价 × 70% | A 股标准条款 |
| 回售价格 | 面值 × 105% | 略高于面值 |
| 转股 T+1 | 申请后下一游戏日到账 | 与打新交割同口径 |

---

## 六、存档与迁移

### 6.1 新增状态

```csharp
public class ConvertibleBondState {
    public string BondId;
    public string AssetId;          // 关联正股
    public double ConversionPrice;  // 转股价
    public double PlayerHolding;    // 玩家持有面值
    public double CitizenHolding;   // 市民持有面值
    public int IssueDay;            // 发行日
    public int MaturityDay;         // 到期日
    public bool ForcedRedemption;   // 是否已强赎
    public bool PutBack;            // 是否已回售
}
```

### 6.2 迁移策略

- `kSchemaVersion` **不升**（与董事席位/分批出货/大宗/定投同口径：只增字段不升版）
- 旧档读入：`ConvertibleBondState == null` ⇒ 空状态（不抛异常）
- 新档写出：`ext.convertibleBond` 单对象（与 `ext.bond` 并列）

### 6.3 快照字段

```
ext.convertibleBond: {
  bondId, assetId, conversionPrice, playerHolding, citizenHolding,
  issueDay, maturityDay, daysToMaturity, couponPercent, yieldPercent,
  forcedRedemption, putBack, conversionRatio, bondPricePercent
}
```

---

## 七、前端对接（wb 负责）

| 字段 | 用途 |
|---|---|
| `bondPricePercent` | 当前价格（用于计算市值） |
| `conversionPrice` | 转股价（用于计算转股价值） |
| `conversionRatio` | 转换比例（用于计算可换股数） |
| `daysToMaturity` | 剩余天数（用于判断是否临近到期） |
| `forcedRedemption` | 强赎标志（用于显示警告） |
| `putBack` | 回售标志（用于显示按钮） |

**界面建议**：
- 在现有「债券」页签新增「可转债」子页签
- 每张可转债显示：当前价 / 转股价值 / 强赎状态 / 回售状态
- 「转股」按钮：点击后 T+1 到账

---

## 八、验收标准

| # | 验收项 | 预期结果 |
|---|---|---|
| 1 | 发行价与同评级城投债一致 | `ConvertibleBond.IssuePricePercent == CityBond.IssuePricePercent` |
| 2 | 票息为城投债的 60% | `ConvertibleBond.CouponPercent == CityBond.CouponPercent × 0.6` |
| 3 | 转股守恒 | 转股前后 `债桶减少 == 股票桶增加` |
| 4 | 强赎触发 | 连续 30 日 ≥ 转股价 × 130% ⇒ `ForcedRedemption = true` |
| 5 | 回售触发 | 连续 30 日 < 转股价 × 70% ⇒ `PutBack = true` |
| 6 | 旧档兼容 | 旧档读入不抛异常，`ConvertibleBondState == null` |
| 7 | 域断言 | 新增断言 ≥ 10 条，总数 ≥ 8062 |

---

## 九、风险与待决策

| # | 风险 | 建议 |
|---|---|---|
| 1 | 转股价调整逻辑复杂（送股/拆股/分红） | v1 暂不实现，留接口 |
| 2 | 强赎/回售的「连续 30 日」需要每日检查 | 挂日结 `SettleConvertibleBond` |
| 3 | 市民是否参与可转债 | v1 仅玩家可买，市民不参与 |
| 4 | 可转债是否可交易（二级市场） | v1 不可交易，仅持有/转股/强赎/回售 |

**待用户决策**：
- [ ] 票息折扣系数（提案 0.6，可调整）
- [ ] 强赎/回售触发阈值（提案 130%/70%，可调整）
- [ ] 市民是否参与（提案不参与）

---

> **下一步**：用户确认上述设计后，拆引擎实现卡（规则层 + 接线 + 存档 + 快照 + 断言）。


---

## 十、dsh 复核意见（2026-11-06，对照真实代码逐条核过）

> 结论：**框架可用，但有 1 处会让它编译不过、1 处数值冲突、2 处状态缺口、1 处无风险套利**。
> 下面每条都标了代码位置，改完才能装箱。

### 10.1 ❌ 硬错误：`AddPosition` 签名不对（§4.2 第 4 步）

文档写 `s_Trading.AddPosition(assetId, shares, entryPrice)` —— **不存在这个重载**。
真实签名是 `TradingEngine.AddPosition(Position position)`（`TradingEngine.cs:635`），单参数。
而且 `Positions` 是只读视图，必须构造 `Position` 再走 AddPosition。本仓有两处现成范例可抄：

- IPO 交割建仓：`ExchangeStore.cs` 的 `SettleIpo`（`new Position()` 逐字段赋值 + `AddPosition` + `MarkToMarket`）
- 大宗接单建仓：本仓 `AcceptBlockTrade`（同样是这一套）

**注意**：`position.Id` 必须唯一（IPO 用 `"IPO"+assetId+"_"+day`，大宗用 `"BLK"+assetId+"_"+day+"_"+tick`）。
可转债转股要照这个规则起名，重名会被持仓去重逻辑吃掉。

### 10.2 ❌ 数值冲突：期限 1825 日超出既有上限

§5 写「期限 5 年（1825 游戏日）」，但 `CityBondSettings.Normalize()`（`CityBondRules.cs:50`）把
`TermDays` 夹在 **30 ~ 1080**。1080 日 = 3 个游戏年。

两条路，必须选一个：
- **A）可转债自己一套 settings**（不复用 `CityBondSettings`），`TermDays` 上限放宽到 1825；
- **B）沿用 1080 上限**，可转债口径改成「3 年」。

我倾向 **A**：可转债期限本来就该比城投债长（真实 A 股主流 5~6 年），而且 §4.4 说"共用同一套定价函数"指的是
`PricePercent` / `CouponPercent` 这两个**纯函数**，不是共用那份被夹取的 settings。

### 10.3 ⚠️ 状态缺口一：「连续 30 日」需要 streak 字段

§3.3/§3.4 的强赎与回售都以「连续 30 日」为条件，但 §6.1 的 `ConvertibleBondState` 里
**没有任何计数字段**。没有它就没法判断"连续" —— 只能每天重置，条件永远不成立。

至少要补两个字段（口径与既有 `AbnormalMoveRules` 的 streak 写法一致）：
```csharp
public int Above130Streak;   // 连续 ≥ 转股价×130% 的天数
public int Below70Streak;    // 连续 < 转股价×70% 的天数
```
并且日结里"不满足就清零"必须写死 —— 否则跨过一次回调还能凑够 30 天。

### 10.4 ⚠️ 状态缺口二：「T+1 到账」需要 pending 队列

§3.2 说转股 T+1 到账，§4.2 的实现却是**立即** `AddPosition`。两者矛盾。
真做 T+1 就得有 `List<PendingConversion>`（申请日、张数、目标股数、目标标的），
日结时兑现。**v1 建议改成即时到账**（与 IPO 交割、大宗接单一致），T+1 留 v2 —— 少一个状态、少一类边界。

### 10.5 ⚠️ 无风险套利：回售价 105% > 强赎价 103%

§3.3 强赎 103%、§3.4 回售 105%。玩家买到转债后：
- 正股涨 → 被强赎，拿 103%
- 正股跌 → 触发回售，拿 105%

**两头都不亏，中间还有票息** —— 这是一条无风险套利。真实市场里回售价通常**低于**强赎价
（回售 100%+利息、强赎 103%~105%）。建议对调：**强赎 105%、回售 103%**，让"跌"那条路收益更低。

### 10.6 ⚠️ 未定：一张还是多张

§6.1 的 `ConvertibleBondState` 只有一个 `BondId`，§6.3 快照也是单个 `ext.convertibleBond` 对象。
但玩家现实中会同时持有**不同发行人**的多张可转债。

三条路：
- **A）v1 只允许一张**（与城投债 `s_Bond` 单实例同口径）—— 最省，但玩法很薄；
- **B）改成列表** `List<ConvertibleBondState>` + cap 常量（我们契约要求数组必带 cap 并写理由）；
- **C）按标的各一张**（每只正股最多一张转债）。

我倾向 **C**：既支持多发行人，又不用处理"同一标的重复发行"的边界。

### 10.7 ⚠️ 未定：`ConvertibleBondSettings` 从哪来

§4.4 说共用 `CityBondRules.PricePercent` / `CouponPercent`，但这两个函数都**要一个 settings 参数**。
可转债的 settings 是新建一份（含票息折扣 0.6、期限上限、转股价溢价率），还是从 `CityBondSettings` 派生？
不写清楚，接线时一定会随手 new 一个默认的，结果票息/期限全走城投的默认值。

### 10.8 ✅ 复核通过的部分

| 项 | 结论 |
|---|---|
| `CityBondRules.PricePercent` / `CouponPercent` / `YieldPercent` 存在 | ✅ 签名对（都要 settings） |
| `MarketAsset.Unlocked` 存在 | ✅ `Models.cs:302` |
| `s_Bond` 是城投债状态、可并列新增 | ✅ `ExchangeStore.cs:14511` |
| `kSchemaVersion` 不升 | ✅ 与董事席位/分批/大宗/定投同口径 |
| 验收 #7「8062」 | ✅ 当前 8052，+10 正好 8062 |
| 债底/票息/转股三块口径方向 | ✅ 与 A 股真实规则一致 |

### 10.9 开工前必须先定（4 项）

1. 期限：A 自有 settings（1825）还是 B 沿用 1080？
2. 转股：即时到账（v1 推荐）还是真做 T+1（要加 pending 状态）？
3. 强赎/回售价：是否按建议对调成 105%/103%？
4. 容量：一张 / 列表 / 按标的各一张？

这 4 项定了我再拆引擎卡。**在此之前不要开工** —— 每一条都会改状态结构，晚改就是重构。


---

## 十一、最终口径（2026-11-06 用户「按推荐生成」，以下为唯一实现依据）

上一节 4 项待定已全部裁定，**实现时以本节为准；与前面章节冲突的地方，本节覆盖**。

| # | 待定项 | 裁定 | 理由 |
|---|---|---|---|
| 1 | 期限 | **可转债自有 settings，`TermDays = 1825`（5 年）** | 城投债 `CityBondSettings.Normalize` 夹 30~1080，可转债不共用那份 settings，只共用 `PricePercent`/`CouponPercent` 两个纯函数 |
| 2 | 转股到账 | **即时到账**（不开 T+1） | 与 IPO 交割、大宗接单同一口径；T+1 要多一个 pending 队列与一类边界，v1 不做 |
| 3 | 强赎/回售价 | **强赎 105%、回售 103%**（对调） | 原方案回售 105% > 强赎 103% 构成无风险套利（涨跌两头都赚还拿票息） |
| 4 | 容量 | **按标的各一张**（每只正股最多一张转债） | 支持多发行人；不用处理"同一标的重复发行"的边界 |

### 11.1 修正后的关键实现约束

**① 建仓必须构造完整 `Position` 再 `AddPosition(position)`**（`TradingEngine.cs:635` 只有单参数重载）。
`Id` 命名沿用既有规则：`"CVB" + assetId + "_" + dayIndex + "_" + tickIndex`。

**② streak 必须显式保存并清零**（否则强赎/回售永远触发不了）：
```csharp
public int Above130Streak;   // 连续 ≥ 转股价×130% 的天数
public int Below70Streak;    // 连续 < 转股价×70% 的天数
```
日结规则：当日满足条件则 +1，**不满足立刻归零**（不能累加跨过一次回调的天数）。

**③ 转股守恒（唯一等式）**
```
转股前：玩家持有 F 元面值转债
转股后：股数 M = floor(F / 转股价)
        零头 R = F − M × 转股价  ← 以现金退还玩家，不得吞掉
债仓减少 = F ；股票仓增加 = M 股 × 转股价 = F − R ；现金增加 = R
三处之和恒等于 F
```

**④ 发行价与票息**
```
CouponPercent = CityBondRules.CouponPercent(credit, cityBondSettings) × 0.6
PricePercent  = CityBondRules.PricePercent(credit, remainingDays, termDays, cityBondSettings)
```
注意 `PricePercent` 要传**城投的** settings（那是信用与期限的定价曲线），但 `termDays` 传 **1825**
—— 不能把可转债自己的 settings 传进去，否则会用到被夹到 1080 的默认值。

**⑤ 转股价** = 发行前 20 日收盘均价 × (1 + 溢价率)，溢价率 5%~15% 由标的 id 的 FNV-1a 稳定哈希给出
（与 `DividendRules.AnnualYield` 同一手法：同一只票重进游戏必须是同一个转股价，否则玩家无法判断）。

**⑥ v1 边界（明确不做）**
- 不实现转股价的除权调整（送股/拆股/分红）
- 不可二级市场交易（只能持有 / 转股 / 被强赎 / 回售）
- 市民不参与（只有玩家持有）
