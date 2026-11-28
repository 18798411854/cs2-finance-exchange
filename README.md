# 天际线金融交易所

《城市：天际线 II》的**股票交易所模组**，把《城市：天际线》1 代 **Financial Districts**
资料片的股票系统移植到 2 代，并按 2 代的玩法做了扩展。

- 主模组 `FinanceExchange`：证券交易所五级进程 + CS1 原版 13 支股票 + 移植新增的「教育基金」+ 交易手续费等设置。
- 附加模组 `CitizenFinance`：让游戏内市民形成金融账户并自动交易，可点击市民查看持仓。

---

### UI 适配说明

- **面板设计下限为 ≥ 1440 宽**：三栏骨架固定为 640 / 自适应 / 800，因此 **1200–1440 宽区间下单栏与中栏会被挤压**（下单栏可能横向裁切、中栏可能被压到极窄），**属已知限制**，不是故障。
- **高度适配覆盖 600–1600**：1600 / 1080 / 900 / 720 / 600 高度均验证通过（内容不足时内部滚动，绝无"被裁且无滚动条"）。
- 银行独立窗口另有 **「小窗口 / 全屏」** 切换（小窗口固定 1280×800，容器外点击穿透，内容超长时窗口内可滚动）。

## 一、与《城市：天际线》1 代一致的内容

### 1. 股票（名称、行情驱动、解锁条件均取自 CS1，另含 1 支移植新增的基金）

| 股票 | 解锁条件（CS1 原文） | 行情驱动 |
| --- | --- | --- |
| 雀航航空 ChirpAir | 机场每周客运量 ≥ 30 | 机场客运量、旅游业 |
| 雀币 ChirperCrypto | 证券交易所达到 3 级 | 季节性、财政状况（高波动投机品） |
| 雀悦邮轮 Chirpy Cruises | 邮轮每周客运量 ≥ 50 | 邮轮客运量、旅游业、商业 |
| 殡葬服务基金 Deathcare Service Fund | 城市拥有 ≥ 3 座殡葬设施 | 医疗投入越高越低迷（负相关）、殡葬设施数量 |
| 农业产业 Farming Industry | 无（始终开放） | 农业产业建筑数量、家庭财富 |
| 林业产业 Forestry Industry | 林业产业 ≥ 200 格 | 林业产业建筑数量、贸易 |
| 通用工业 Generic Industry | 无（始终开放） | 工业应税收入、贸易、失业率 |
| 油腻汽油公司 Greasy Gasoline Inc. | 无（始终开放） | 地图上私家车数量、家庭财富 |
| 医疗服务基金 Healthcare Service Fund | 无（始终开放） | 医疗投入越高越强劲（正相关）、人口增长 |
| 石油产业 Oil Industry | 石油产业 ≥ 200 格 | 石油产业建筑数量、贸易 |
| 矿石产业 Ore Industry | 矿石产业 ≥ 200 格 | 矿石产业建筑数量、工业收入 |
| 非常合法公司 The Very Legit Company | 无（始终开放） | 犯罪率、商业收入 |
| 交通果冻物流 Traffic Jelly Logistics | 无（始终开放） | 城市货运流量、贸易 |
| **教育基金 Education Service Fund**（移植新增） | 无（始终开放） | **城市教育投入**（CS2 `StatisticType.EducationCount` 的变化率）、人口增长 |

与 CS1 一致：**解锁一旦达成便永久保留**，不会因为条件回落而重新锁上。

### 2. 证券交易所五级进程（数值表与 CS1 完全相同）

| 等级 | 升级所需累计投资收益 | 升级费用 | 每周维护费 | 税率加成 | 解锁的服务建筑 | 解锁的独特建筑 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 0 | — | 960 | 2% | — | — |
| 2 | 50,000 | 15,000 | 1,280 | 3% | 小型银行 | 青铜牛 / 青铜熊猫 |
| 3 | 250,000 | 30,000 | 1,600 | 4% | 大型银行 | 高架广场 |
| 4 | 750,000 | 60,000 | 1,920 | 5% | 摩天银行 | 地下花园广场 |
| 5 | 1,500,000 | 120,000 | 2,240 | 6% | — | 国际贸易大厦 |

与 CS1 一致：**只有盈利计入"投资收益"，亏损不会倒扣**；**等级提升后不会下降**。

界面上会显示当前等级、投资收益进度条、升级费用、维护费、税率加成以及下一级解锁内容，
并可直接点击"升级交易所"完成升级（费用从城市资金中扣除）。

### 3. 移植到 2 代时的等价处理（已尽量贴近原版，但两代机制不同处需说明）

- **"200 格产业区" → 产业建筑数量**：CS2 没有与 CS1 等价的"格数"统计，因此林业、石油、
  矿石产业的解锁条件改用 **12 座对应产业建筑**作为等价门槛，判定依据是建筑上
  `IndustrialProperty` 的资源类型（木材/石油/矿石/农产品等）。
- **证券交易所建筑 → 金融办公楼**：CS1 需要花 $60,000 放置证券交易所独特建筑；
  本模组以"城市中至少有一座金融办公楼"作为交易所开始运营的条件（建筑成本已在建楼时支付），
  因此等级 1 不再重复收费，2～5 级按上表收取升级费用。
- **"半径内税率加成" → 全城办公税基加成**：CS1 的加成只作用于半径内的金融办公楼。由于本模组
  不新增可放置建筑资产，改为按**全城办公应税收入 × 税率加成**发放每日税收。
  因两代办公税基量级不同，设置中提供了"税率加成强度"系数用于缩放（见下）。

---

## 二、相对 1 代新增的优化

| 优化项 | 说明 |
| --- | --- |
| **玩家下单手续费固定为 0（不可调）** | 按玩家要求，**玩家自己的买卖不收取任何手续费**，等同 CS1 原版体验。政策单一来源是 `TradeFeeOptions.ForPlayerSettings()`：`Setting.BuildOptions()` 永远返回 `TradeFeeOptions.None`，**即使老设置文件里残留非 0 的 `TradingFeePercent` / `MinimumFee` 也一律不生效**（读档不会突然开始扣钱）。交易面板「资金」页签里那一行是**只读展示**，文案「固定为 0%」，没有输入框、也没有触发器（`setTradingFee` 已删除）——不存在能改它的界面入口，因此不会出现"面板能改、成交却不收"的假开关。 |
| **市民交易手续费可调** | 向游戏内市民（NPC）的自动交易收取手续费，默认 0.05%（万分之五），费用直接计入城市资金。**有两个调整入口，且是同一个值**：模组设置页的「交易手续费」分组滑条，以及交易面板「资金」标签页内的「手续费设置」**手动输入框**（文本框 + 「确定」，单位 %，范围 0 ~ 2%）。面板内调整通过设置基类的 `ApplyAndSave()` 立即持久化，两处永远不会不同步。附加模组通过反射桥接读取该费率，**收取与面板显示共用同一条数据**；主模组未加载时回退到 0.05%。<br>注意：这里刻意**不用滑条做面板控件** —— cohtml 下 `<input type="range">` 拖不动（实测触发器从未被调用）；`<input type="text">` 是可用且可靠的输入方式（官方 ModsUI 同样是 React input）。 |
| **数据统一两位小数** | 价格、金额、盈亏、手续费、保证金、成交量/额、各类百分比统一显示**两位小数**并保留千分位；数量、笔数、K 线根数、到期天数等**整数计数保持整数**，避免出现「持仓 3.00 笔」这类噪声。<br>实现上**必须手写千分位分组**：cohtml 的 JS 引擎不支持带 options 的 `toLocaleString`，会退化成 `toString()` 直接输出原始浮点（游戏内实测价格显示成 `45.97733997885384` 即由此而来）。 |
| **交易所维护费开关** | 按 CS1 原值收取每周维护费（折算到每个游戏日），可单独关闭。 |
| **税率加成开关与强度** | 可关闭税率加成，或用 0～200% 的强度系数缩放实际发放金额。 |
| **期货与做空（保留）** | 移植 CS1 股票系统的同时，**完整保留**原有的 5 种期货（原油/金属/粮食/木材/电力）、做空、杠杆与保证金强平玩法，默认开启。 |
| **实时行情面板** | 游戏内 React 面板：**蜡烛图（K 线）** 与量柱、行情列表、下单票据、持仓、成交记录、城市因子。 |
| **蜡烛图与刷新节奏** | 每 3 个行情报价聚合成一根蜡烛（默认报价间隔 5 游戏分钟，即约 15 游戏分钟一根），每支标的保留最近 60 根；**正在形成中的那根会随每个报价刷新收盘价**，因此图表跟随行情实时跳动。K 线随存档一起保存，重载后接着画。 |
| **教育基金（移植新增标的）** | 在 CS1 的 13 支具名股票之外**新增一支「教育基金 Education Service Fund」（代码 EDF，基准价 41）**，与医疗服务基金、殡葬服务基金同属服务型基金，默认解锁可交易。行情驱动为**城市教育投入**，取自 CS2 的 `StatisticType.EducationCount`；由于该统计量在 CS2 中量纲未明确，领域层采用**变化率评分**（与交通流量、私家车数一致）而非绝对水平，避免把尺度猜错导致行情失真。 |
| **市场冲击（大额订单推动行情）** | 大额买入 / 平空会**推高**行情，大额卖出 / 开空 / 平多会**压低**行情。采用**平方根冲击律**：`冲击幅度 = 1.2% × √(名义金额 ÷ 市场深度)`，单笔上限 10%。其中 **35% 永久并入公允价值**（形成持续的方向性影响），**65% 为临时冲击**，随每个行情 tick 回归 12%（约 6 个 tick 回归一半）。<br>**每支标的都有独立的市场深度**（推动价格 1% 所需的名义金额；股票按「价格 × 参考成交量 × 1.6」估算，期货按合约乘数计入），并随**城市流动性与全民金融参与度**放大 —— 城市越大、市场越活跃，越能吸收大单。<br>**冲击在成交之前施加**，因此成交价本身包含滑点，大单会以更差的价格成交。这个顺序很关键：若改成成交后再推价，就会出现「买入推高、再按推高后的价格卖出」的无风险套利。被拒的订单会**精确撤销**冲击，不影响行情。<br>界面上可看到每支标的的**市场深度**与**当前冲击**，下单区会预估**预计冲击**与**预计成交价**。 |
| **大盘综合指数（固定在界面顶部）** | 把所有**股票**汇总为一个像上证综指那样的大盘指数，`flex:none` 固定在交易界面最顶部常驻显示。编制方式为**固定权重的拉氏指数**：`Index(t) = 基期点位 × Σ(wᵢ × pᵢ(t) / pᵢ(基期)) / Σwᵢ`。<br>基期点位 **1000**；权重 `wᵢ` 取各标的的**市场深度**（规模 / 流动性代理）；基期价格取标的**创建时**的价格；权重在创建时固定、**不随行情漂移** —— 等价于真实指数只在再平衡时调整成分与权重。**只有 14 支股票参与编制，期货不属于股票、不计入**；在起始时刻所有价格相对数均为 1，指数恰好等于 1000，且引擎**构造时即先算一次**，因此任何行情 tick 之前面板也能显示有效指数。<br>同时产出：当前 / 昨收 / 涨跌点数 / 涨跌幅 / 今开 / 今日最高 / 今日最低、**上涨·下跌·平盘家数**（三者之和恒等于成分股数，已用断言保证）、**总成交额**、以及最近 90 个 tick 的点位历史（界面据此绘制迷你走势线，涨红跌绿）。 |
| **全民金融** | 附加模组让市民自动参与股票与期货交易，并把净流向反馈到市场情绪与成交量。 |
| **市民持仓分布** | 界面会显示**每只标的的市民持仓量占比**。数据链路：附加模组按约 6 个交易日的成交容量估算「市民持仓总市值」→ 通过反射桥接交给主模组 → 主模组按「市场深度 × 成交量活跃度」分布到各标的，并以 18%/tick 缓慢逼近目标（避免占比每 tick 跳动）。提供**两种口径**：`citizenSharePercent`（占全部市民持仓的百分比，所有标的**合计恰好 100%**，已用测试断言）与 `citizenFloatPercent`（占该标的未平仓合约市值的百分比）。<br>界面位于中栏 K 线下方：19 个标的按占比降序、每行带金色横向条形图与两位小数占比。 |
| **爆仓数据** | 界面显示累计爆仓次数、累计被强平名义金额、累计爆仓亏损、最近一次爆仓（游戏日 + 标的），以及**当前爆仓风险**（红 ≥100% / 黄 ≥70% / 绿其余）、风险标的、已达强平的持仓数。<br>**口径完全复用游戏内的强平判定**，不是另算一套：`维持保证金 = Σ|已占用保证金| × 0.35`（**与杠杆同比例**，不再按开仓名义计），`权益 < 维持保证金` 即强制平仓（等价于「亏掉 65% 已占用保证金」才达线：1x / 2x / 3x / 10x 满仓分别要 −65% / −32.5% / −21.7% / −6.5%）。因此「爆仓风险 ≥ 100%」意味着真的会被强平（该百分比就是 `维持保证金 / 权益`）。每次强平还会写一条 `Liquidation #N notional=… loss=… symbol=…` 日志，可用它核对统计准确性。<br>**回读接口（v1.2 追加）**：`ExchangeStore.LiquidationCount` / `LiquidationLoss` / `LastLiquidationDay` 三个 **public static 只读属性**，供附加模组 ExchangeExtension 的「因债务违约死亡」执法判定使用（既有成员签名一律未改）。它们是**全市场聚合量**，没有逐市民归因 —— 逐市民归因由附加模组的代理模型负责（见 `subprojects\ExchangeExtension\docs\FINANCIAL_LAW-CONTRACT.md` §7）。 |

### 交易时段（契约 §八）

按**游戏内时间**限制交易：上午 **09:15–11:30**、下午 **13:00–15:30**，**周六/周日休市**（均可配置）。

**四层闸门顺序**（独立叠加，任一层拒绝即返回**该层**的原因文案）：

| 顺序 | 闸门 | 口径 |
|---|---|---|
| 0 | **熔断** | 全市场停止交易（`SetMarketHalted`） |
| 1 | **停牌** | 单标的停止交易 |
| 2 | **交易时段**（本次新增） | 非时段/周末拒绝**新开仓与新平仓**请求 |
| 3 | **涨跌停** | 价格越界的那个方向被拒绝（**仅开仓**；平仓豁免，见下） |

**平仓豁免涨跌停（产品裁决）**：闸门 3 **只作用于开仓**。平仓是**减风险**动作 ——
跌停时平多、涨停时平空**一律放行**，否则玩家会被锁在仓位里无法离场。
实现上 `ClosePosition` / `CloseAll` **不检查**涨跌停；开仓仍按方向拒绝（涨停不买、跌停不卖）。

**强平例外（重要）**：与熔断/停牌完全一致 —— **爆仓强制平仓（`FillAction.Liquidation`）绕过以上四层**
（它不走 `PlaceOrder`/`ClosePosition`/`CloseAll`），否则非交易时段一旦爆仓，
风险敞口会被锁死到下一个交易日。**单测已锁住"休市期间强平仍然成功并记录进爆仓统计"。**

**平仓（`ClosePosition` / `CloseAll`）的执行口径**：

- **数量**：`quantity <= 0` 拒绝（`"Quantity must be positive"`）；`quantity > 持仓量` 拒绝
  （`"Quantity exceeds position (N)"`）；只有 `1..持仓量` 才成交。**不再静默夹取**，
  也不再像旧实现那样把 0 / 负数当成 1 手。持仓数量为 0 时拒绝（避免 `0/0` 把账户写成 NaN）。
- **成交价**：平多按 `BestBid`、平空按 `BestAsk`（对手价），且**先施加冲击再成交**（成交价含滑点）；
  冲击名义额按**实际成交数量**计算，超量请求不会放大行情冲击。
- **结算**：`walletDelta = 退还保证金 + 毛盈亏 − 手续费 − 印花税`；成交记录里的 `realizedPnl`
  是**毛盈亏**（未扣费），两者数值不同是设计口径。平仓**不抵扣** `settledPnl`
  （本版本没有任何"提前把盈亏打进玩家钱包"的路径）。
- **一键全平**：调用后若仍有持仓残留（典型：持仓标的已不在行情表、被引擎跳过），
  返回 `false` + `"Some positions could not be closed (x/y closed)"`，**不再假成功**。
- **暂停（`SetPaused`）**：只禁止**开新仓**（`"Market is paused: opening new positions is disabled,
  closing is still allowed"`），平仓照常放行 —— 暂停同样要给玩家离场通道。

**时钟来源（IL 证据）**：`TimeSystem.GetCurrentDateTime()` 返回 `System.DateTime`，
其 IL（`IL_0001-005F`）用 `normalizedTime` 换算 `hour = FloorToInt(t*24)`、
`minute = FloorToInt(t*60 − hour*60)`，再经 `CreateDateTime` 组装 ⇒ **分钟精度**。
⚠️ **不要用 `TimeSystem.GetTimeOfDay()` 当小时**：它返回的是 `GetTicks(...)/262144f`，
即**累计天数**（整数部分=天、小数部分=当天进度），不是"几点"。

**"星期"的口径（必须如实告知：这不是游戏原生概念）**：
1. 这个星期是**由游戏日历映射导出的**（`CreateDateTime` = `new DateTime(1,1,1).AddYears(year−1).AddDays(day−1)…`
   的 `DayOfWeek`）—— 游戏本身**不模拟"星期"这个社会概念**，周期固定 7 天，**与现实日历、节假日无关**；
2. 因为游戏日历是"年 + 年内第几天"，`AddYears` 的**闰年进位会让某一年内第 1 天的星期发生偏移** ——
   这是**确定性行为，不是 bug**（同一天读档/重放结果永远一致，不会漂移）。

**一键切换的位置**：切换按钮在**附加模组**（天际线金融监管 →「监管」页）里，
主模组交易面板只保留**只读**的时段状态行（玩家仍能一眼看到当前是否可交易）。

主模组为此新增了一个公开写入口 `ExchangeStore.SetTradingHoursEnabled(bool)`
（契约 §八 v1.1）：**唯一**写 `Setting.EnableTradingHours` 的地方 ——
写设置 + `ApplyAndSave()` 持久化 + 立即推进闸门。主模组自己的面板触发器与附加模组的按钮
都走它，因此两边与设置页**不可能不一致**。返回 false 表示没有设置层接管（附加模组据此隐藏按钮）。

**设置项**（模组设置 → 证券交易所分组）：`EnableTradingHours`（默认 **开**）、`CloseOnWeekends`（默认 **开**）、
上午/下午各自的起止小时与分钟（默认 09:15 / 11:30 / 13:00 / 15:30）。

**界面**：交易界面「市场状态」区块显示四态之一并附**下一次开盘时间** ——
`交易中（至 11:30）` / `午间休市（13:00 开盘）` / `尚未开盘（今日 09:15 开盘）` /
`已收盘（明日 09:15 开盘）` / `周末休市（周一 09:15 开盘）`；下单被拒时把返回原因**原样显示**（如
`Market closed: weekend (next open 周一 09:15)`），**不静默失败**。

### 估值上界与旧存档估值回归（契约 §十二 v1.7）

**背景（玩家真实日志）**：
`Market day=742251 … avg fundamental=0.0000 cityMood=0.0000 noise=0.0000 meanRev=0.0000 ret=0.0000 | atCeiling=15 degradedPrimary=19`
* `atCeiling=15/19` ⇒ 15 个标的顶在 `BasePrice × 50` 上界（原默认 50× **太大**）
* `degradedPrimary=19` ⇒ **诊断假象**：该行取自 `m_PreviousMetrics`，而"本 tick 未推进行情"时它是 `null`
  （暂停、或读档后第一个 tick —— `ImportState` 会把它置空）⇒ 所有主因子被误判"缺数据"、四项均值必然为 0。
  **已修**：诊断改用**当前** `CityMetrics`，并输出 `paused=` 与每个标的的 `primary= / primaryValue=`。

**设置项**
| 设置 | 范围 | 默认 | 说明 |
|---|---|---|---|
| `MaxValuationMultiple` | 2–50 | **10** | 价格相对 `BasePrice` 的绝对倍数天花板（原 50 ⇒ 15/19 顶格）。10 倍已足够表达泡沫 |
| `RepairOvervaluedOnLoad` | 开/关 | **开** | 载入存档时把超过上界的旧价**一次性**拉回 |

**一次性估值回归（为什么必需）**：`ClampToValuationCeiling` 只阻止继续涨，**不会**把旧存档里已经顶在
50× 的价格降下来 ⇒ 调小上界后旧价仍虚高。回归逻辑：

* 幂等：`ExchangeStateData.ValuationRepairVersion` 进存档，同一存档**只做一次**（重复读档不会反复拉回）；
* 范围：只动价格与 `FairValue`/`PriorClose`/`SessionOpen/High/Low`，**不改任何价格推进公式**；
* **不引发强平风暴**：拉回当天开启**免强平窗口**（`ValuationRepairGraceActive`），并按新价重算保证金
  （`MarkToMarket`）—— 否则一次性回调会把原本刚好达线的仓位连锁强平；
* 日志：`Valuation repair: N assets pulled back to cap (max ratio 50.0 -> 10.0)`。
### 因子评分范围 / 城市数据口径 / 行情诊断（契约 §十二 v1.6）

**问题（玩家日志）**：`FiscalBalance score=1.5` 超出设计范围 ⇒ 长期单向把公允价值推高；
`cargoTrucks=41839675` 与 `healthLevel=40624` 名不符实；日志里**没有行情推进信息**，无法追价格演进。

**① 因子评分：声明范围统一为 [-1, 1]，出口**唯一夹取点****
`MarketEngine.CalculateFactorScores` 末尾统一 `Clamp(score, -1, 1)`（常量 `kFactorScoreRange`）。
各公式内部的除数保持不变（只改出口范围），所以"典型值达到 ±1"的标定仍然成立；
`FiscalBalance` 的 1.5、`Unemployment` 的 2.0 等旧上限一律收敛到 1.0。

**② 字段口径审计（改名 / 改口径）**

| 字段 | 原诊断标签 | 真实口径 | 处置 |
|---|---|---|---|
| `CargoTruckCount` | `cargoTrucks` | `StatisticType.CargoCountTruck` 是**卡车货运吞吐量**（累计货运单位），**不是卡车数量** | 标签改为 `trucksCargo=…(throughput)`；车辆数看 `cars` |
| `HealthLevel` | `healthLevel` | CS2 的 `HealthLevel` **刻度未公开**（实测 4 万量级，既不是 0..1 也不是万分比） | 标签改为 `healthLevelRaw`；**因子评分从"水平归一化"改为变化率口径**（原 `/5000` 会恒被顶到上限 ⇒ 长期单向推价） |
| `AirPassengers` | `airPax` | 实测 `airPax=0` 而 `tourists=70` ⇒ 该统计项在部分存档恒为 0 | **可用性判定回退用游客量**（`AirPassengers > 0 || TouristCount > 0`），避免航空类标的被误判为缺数据 |
| `RawTrade` | `rawTrade` | 原为 `StatisticType.Trade`（当前窗口恒 0，死字段） | 已改为**货运量口径**（= `CargoTotal`），并新增 `TradeSource` 字段标注来源 |

**③ 行情推进诊断**（每游戏日一条，由游戏层调用 `ExchangeStore.DescribeMarketDiagnostics`）：
一条日志即可看出当天涨跌**主要来自哪一项**，并给出**触及估值上界的标的数**：
`
Market day=742251 tick=5931552 assets=19 | avg fundamental=0.00021 cityMood=0.00084 noise=-0.00003 meanRev=-0.00012 ret=0.00090 | atCeiling=0 degradedPrimary=4 | top: FRM price=27.4 fund=0.0009 mood=0.0008 ret=0.21% | OIL price=64.0 fund=0.0000 mood=0.0003 ret=0.05% | IND price=39.1 fund=0.0002 mood=0.0008 ret=0.13%
`
#### 自定义事件入口（契约 §十 v1.9，供外部模组接线）

`csharp
public static bool TriggerCustomMarketEvent(
    string scope,          // "market" / "asset" / "sector"（大小写不敏感）
    string targetId,       // asset ⇒ 标的 id（必须存在）；sector ⇒ 行业板块名（Industry/Commerce/...）；market ⇒ 忽略
    int direction,         // 只接受 +1（利好）/ -1（利空）
    double magnitudePercent, // 夹在 ±30；NaN/Infinity/0 一律拒绝
    int durationDays,      // 1~365
    string nameZh, string nameEn,  // nameZh 为空时回退 nameEn
    int dayIndex)          // 业务日（用于 StartDay/EndDay）
`

**行为与约束（与 TriggerMarketEvent 完全同风格，无后门）**：

* 合法性：scope 未知 / 	argetId 非法或不存在 / direction 不是 ±1 / 幅度 NaN、Infinity、0 /
  时长越界 ⇒ **一律拒绝**（返回 false，只写状态消息，**不产生任何价格影响**）；
* 影响路径：只走 MarketEngine.ApplyEventShock ⇒ **按市值归一**（depth = max(Depth, 市值 × 0.02)），
  并照旧受**涨跌停**与**估值上界 BasePrice × MaxValuationMultiple** 约束；
* 名额：受 MarketEventState.kMaxActive（**64**，原为 6）限制；**命中 0 个标的一律拒绝且不占名额**；
  v0.6.2 玩家要求：**64 只是防失控的安全上限**（平时远达不到 ⇒ 实质无上限），
  且**解除**「同一类型 / 同一标的不得重复」（`ConflictsWithActive` / `FindConflict` 现恒不冲突）；
  叠加后的数值安全由 `MarketEventRules.kMaxStackedImpact`（±50%）的物理夹子保证
  （**不是限制**：不拦事件、不拦重复，只把同一标的的累计 `EventImpact` 夹在 ±0.5，防止价格穿透 0）；
* 幅度超范围时**夹取而非拒绝**（便于外部模组直接传"严重度"）；
* 典型用法（自然灾害模组）：TriggerCustomMarketEvent("sector", "Industry", -1, severity * 10, 3, "地震", "Earthquake", day)。
> **口径澄清（上市板 ≠ 行业板块）**：MarketAsset.Board（MainBoard / RiskWarning / GrowthBoard）是**上市板**，
> 属**交易制度**维度；MarketAsset.Sector（Industry / Commerce / Services / Finance）才是**行业板块**。
> 突发事件的"行业/板块作用域"匹配 **Sector**。历史 bug：曾用 Board 去匹配目录里的 "Industry"/"Commerce"
> ⇒ aw_material_spike / 	ourism_boom **永远打不到标的**，还白占 kMaxActive 名额。
> 现已修正（含"一个标的都没命中 ⇒ 不占名额"）。
### 龙虎榜（契约 §二十一 v2.8）

**仅在开启「交易时段限制」时生效** —— `EnableTradingHours == false` 时**不计算、不记录**，
快照里的 `leaderboard` 是**空数组** ✓（这是玩家的明确要求）。龙虎榜另有独立开关（默认开），两个都开才出榜。

**上榜触发**（每个游戏日**收盘后结算一次**，任一条件满足即上榜）：

| 条件 | 阈值 | 口径 |
|---|---|---|
| 当日涨跌幅 | **±7%** | **达到即上榜** —— 恰好 `+7.00%` / `−7.00%` 都算，`6.99%` 不算 ✓ |
| 当日换手率 | **≥20%** | 换手 = 当日成交量 / 总股本（`Volume / Shares`） |
| 连续 3 日累计 | **≥±20%** | **只取最近 3 个交易日**，按复利 `∏(1+r) − 1` 合成 |

**榜单内容**：每只上榜标的给**买入前 5 席位 + 卖出前 5 席位**（各带金额）。

* 席位名从 **20 个确定性席位**池里取（`机构专用`、`沪股通专用`、`深股通专用`、各营业部…），
  由 `标的哈希 + 交易日` 决定 ⇒ **同一交易日重算结果稳定**，同一存档内稳定 ✓
* 买卖各占当日成交额的 50% ⇒ **席位金额之和 ≤ 当日成交额**、且**买入总额 ≈ 卖出总额** ✓
* **玩家大单**：当日成交额达到门槛（默认 **100,000**）时，买一席会变成
  **`你的席位（个人）`**（`isPlayer = true`）✓；**小额不出现** ✓

**历史**：保留最近 **N 个交易日**（默认 10），快照里**最新在前** ✓。

| 设置项 | 范围 | 默认 |
|---|---|---|
| `LeaderboardEnabled` | 开/关 | 开 |
| `LeaderboardChangePercent`（涨跌幅阈值） | 0.1–30 % | 7 |
| `LeaderboardTurnoverPercent`（换手率阈值） | 0.1–100 % | 20 |
| `LeaderboardCumulativePercent`（3 日累计阈值） | 0.1–100 % | 20 |
| `LeaderboardKeepDays`（保留交易日） | 1–60 | 10 |
| `LeaderboardPlayerSeatThreshold`（玩家上榜门槛） | 0–5,000,000 | 100,000 |

### 收购 / 并购（契约 §二十四 v3.2）

**本市上市的公司可以互相收购**：城发引擎会定期生成**收购提案**，**必须玩家批准**才生效。

### 市民贷款：分期 / 先息后本 / 违约金（契约 §二十三 v3.2）

**分期**：贷款按 `每 30 游戏日一期` 切成 `ceil(期限 / 30)` 期（**最少 1 期**）。

**先息后本**：每期还款**先冲已计未付利息**，剩余部分才减本金；
**利息没还清之前，本金不减少** ✓（`ApplyPayment` 的语义）

**两条 10% 违约金**（都是一次性，**不按天累加**）

| 情形 | 金额 |
|---|---|
| **提前还款** | `未偿本金 × 10%` |
| **逾期还款** | `该期应还 × 10%` |

> 旧的"逾期每日 +0.5%、上限 +10%"口径**已废弃** ✓

**宽限期 30 天**：逾期后要再等 **30 天**才进入可拍卖（第 30 天仍不拍卖，**第 31 天才可拍卖**）✓

**提前还款入口**：`PrepayLoan()` —— 一次性结清未偿本金 + 已计利息，并收取 `未偿本金 × 10%` 的违约金；
没有未偿本金时返回 `nonePending`（幂等）✓

**拍卖清偿顺序**（**违约金 → 利息 → 本金**），不足部分记**坏账**（不凭空补）✓
并且台账只扣**实际清偿**的部分 —— 未清偿的利息/本金会留在应收里，**不会凭空抹掉** ✓

> **口径披露（近似，必须说明）**：聚合模型里"某一期能否足额还款"用**城市财政**做代理 ——
> **`Treasury <= 0` 视为该期未足额**（进入逾期）。
> 这**不是**逐个市民的现金流模拟 ✗ —— 市民侧没有独立现金台账，这是聚合口径下最自然的近似 ✓

| 设置项 | 范围 | 默认 |
|---|---|---|
| `LoanGraceDays`（宽限期，已改为 30） | 0–180 日 | **30** |
| `LoanInterestPercent` / `LoanTermDays` / `LoanPenaltyPercent` | 见上文贷款表 | 8 / 90 / 5 |


**提案怎么来**
* 仅在**本地上市公司 ≥ 2 家**时才可能生成 ✓
* **收购方 = 市值最大者**，**被收购方 = 市值最小者**（且不在驳回冷却期内）✓
* 溢价 **5%–15%**（确定性：同一存档内稳定，不随机跳变）
* 同时最多 **2 个待审**（可调）；每 **7 个游戏日**尝试一次（可调）

**绝不自动通过** ✓ —— `MergerApprovalRequired` 默认 **开**，
即使把它关掉，引擎也**只生成提案、仍然需要玩家点按钮**才合并。

**批准后的效果**
* **保留收购方**，**被收购方退市**（从本地上市列表移除、股本清零）✓
* 收购方**更名为新集团名**（`<收购方名>集团`；已以"集团"结尾则不重复追加）✓
* **换股**：市民持有的被收购方面值按比例换成收购方面值

**换股口径（重要）**

```
ratio = 被收购方市值 / 收购方市值 × (1 + 溢价%)
换股后价值 = 原值 × (1 + 溢价%)
```
⇒ 被收购方股东**额外拿到溢价**（这是收购补偿，**不是**"价值守恒的等式"）✓
同集团的总市值按 `收购方市值 + 被收购方市值 × (1 + 溢价)` 重算 ✓

**驳回**：提案作废 + 对被收购方设**冷却期**（默认 60 日，期间不再对同一标的提案）✓

**一键审批**：`ApproveAllMergers()` **只批准当前待审**的全部提案（不会误批历史）✓

**结果码（8 个）**：`ok` / `disabled` / `nonePending` / `notFound` /
`alreadyResolved` / `notEnoughCompanies` / `cooldown` / `queueFull`

| 设置项 | 范围 | 默认 |
|---|---|---|
| `MergerEnabled` | 开/关 | 开 |
| `MergerApprovalRequired`（**必须玩家批准**） | 开/关 | **开** |
| `MergerMinPremiumPercent`（溢价下限） | 0–50 % | 5 |
| `MergerMaxPremiumPercent`（溢价上限） | 0–50 % | 15 |
| `MergerMaxPending`（待审上限） | 1–5 | 2 |
| `MergerCooldownDays`（驳回冷却） | 0–720 日 | 60 |
| `MergerProposeIntervalDays`（提案间隔） | 1–120 日 | 7 |

### 市民贷款 + 违约拍卖（契约 §二十三 v3.0）

市民会向**市银行**借款，玩家可对**违约且过宽限期**的市民进行**财产拍卖**（卖其股票持仓还债）。

**聚合模拟（不是逐个市民）**：市民是海量实体，全部用聚合量模拟 ——
`borrowerCount`（借款人数）/ `principalOutstanding`（未偿本金）/ `interestReceivable`（应收利息）/
`penaltyReceivable`（应收违约金）/ `overdueCount`（逾期人数）/ `recovered`（已回收）/ `badDebt`（坏账）/
`totalLent`（累计放贷）/ `recoveryRatePercent`（回收率 = `recovered / totalLent`）。

**资金口径（玩家常问"我放贷的钱从哪来"）**

* **本金不直接扣玩家现金** —— 钱包累加器按既有约定只承载"付出/回收"（**必须非负**），
  扣负会破坏交割与税费的既有账目。因此本金记为**银行的贷出资产** `totalLent`。
* **只有拍卖回收才进玩家钱包** ⇒ 玩家**既不凭空赚、也不凭空亏** ✓
* **利息归玩家**（`interestReceivable` 计入应收）✓

**违约链**：逾期（`当前日 > 到期日`，**到期日当天不算**）⇒ 计**违约金**（本金 × 违约金率，只计一次）
⇒ 等**宽限期**（`当前日 > 到期日 + 宽限天数`）⇒ 才**可拍卖**。

**拍卖覆盖全体违约市民** ✓：待处置是**一条聚合项**（`citizenId = all-defaulters`），
金额 = 全体欠款本息 + 违约金，可拍卖市值 = **市民持股总池的合计市值**（`Σ 价格 × 市民持股`）；
拍卖时走既有成交路径（受涨跌停/棘轮约束），按比例从总池扣减且 **clamp 到不为负（不超卖 ✓）**。
⇒ **不是抽样处置 5 个人** ✓

**守恒公式**（每笔处置都满足）：

```
claim      = 本金 + 应收利息 + 违约金
recovered + writeOff == claim              （单笔恒等）
跨全部周期：Recovered + BadDebt == TotalClaimed
```
**坏账不补钱** ✓：拍卖所得不足时记 `badDebt`，绝不凭空补齐。

**两种模式**

| 模式 | 行为 |
|---|---|
| **自动处置**（默认） | 宽限期一过，下一次结算就自动拍卖 |
| **需玩家批准** | 进入**待处置队列**，只有玩家点「一键拍卖 / 逐个拍卖」按钮才执行 ✓ |

**独立按钮**：`auctionAll`（一键拍卖）/ `auctionOne`（1 个字符串参数）。
聚合模式下属民的 id 没有意义 ⇒ **`auctionOne` 退化为"处置该组"**（传任何 id 都处置这条聚合项）；
传已处置过的 id 返回 `alreadyAuctioned`，队列为空返回 `nonePending`。

**结果码**：`ok` / `disabled` / `nonePending` / `notApprovalMode` / `alreadyAuctioned` /
`insufficientHoldings` / `invalidAmount`

| 设置项 | 范围 | 默认 |
|---|---|---|
| `CitizenLoanEnabled` | 开/关 | 开 |
| `LoanInterestPercent`（利率） | 0–50 %/年 | 8 |
| `LoanTermDays`（期限） | 7–720 日 | 90 |
| `LoanPenaltyPercent`（违约金率） | 0–100 % | 5 |
| `LoanGraceDays`（宽限期） | 0–180 日 | 15 |
| `LoanRequireApproval`（**拍卖需玩家批准**） | 开/关 | **关** |
| `LoanLendingFactor`（放贷系数） | 0–1 | 0.05 |

### 市债券（契约 §二十 v2.7）

城市可**发行一支市债券**，玩家可**买入 / 卖出**，到期**自动兑付**（本金 + 票息）。
**市民也会买卖**这支债券（聚合模拟，见下「市民参与」）。

**市民参与（契约 §二十 v2.12）**

市民是海量实体，用**聚合**模拟：引擎维护一个"**市民合计持有面值**"（`cityBond.citizenHolding`），
每游戏日按**参与度 × 票息吸引力**决定买还是卖：

```
吸引力 appeal = 票息% / 8            （8% 视为"很想买"，上限 1.5）
每日上限      = 发行总量 × 5% × 参与度 × appeal
可买量        = 发行总量 − 玩家持有 − 市民持有      ← 不超发 ✓
市民持有      = clamp(市民持有 + 净流入, 0, 发行总量 − 玩家持有)   ← 不为负 ✓
```

* **市民买了玩家就买不到**（可买量被市民占掉 ⇒ 不超发 ✓）
* **参与度设 0 ⇒ 市民完全不参与**（持有恒 0）✓
* 顶层 `bondCitizenFlow` 给出**最近一次净流入**（+ 净买入 / − 净卖出），界面可显示"市民净买入/卖出"
* **票息**：市民持有部分同样计息，**单列**在 `cityBond.citizenCouponPaid`，
  并**同时计入** `totalCouponPaid`（所以总票息成本里包含市民那部分）
* **到期兑付**：市民与玩家的持仓在**同一次**兑付里结算（只兑付一次、幂等 ✓）；
  玩家钱包只收玩家那部分，市民票息进 `citizenCouponPaid` 台账
* 与既有机制无冲突：**玩家债券照旧豁免交割**、不影响银行与拍卖

| 设置项 | 范围 | 默认 |
|---|---|---|
| `BondCitizenParticipation`（市民参与度） | 0–1 | **0.5** |


**口径**

* **面值 100** 为基准，价格用"面值百分比"表示（90 = 折价）。
* **票息** = `基数 + 利差 × (1 − 信誉)` ⇒ **信誉越差、票息越高**（城投风险溢价）✓
* **价格** = `80 + 20 × 信誉`，随**剩余期限缩短向面值 100 收敛**，夹在 **[50, 120]**；
  信誉差 ⇒ 价格低 ⇒ **收益率高** ✓（`收益率 = 票息 × 100 / 价格`）
* **发行上限** = `市财政 × 发行系数`（财政为 0 ⇒ **不能发行**，不允许凭空发债）✓
* **买入**：现金流出 = `面值 × 价格%`、持仓 +面值；**卖出**反之 —— **本金严格守恒** ✓
* **到期兑付**：`面值 + 累计票息` 一次性进钱包，随后债券结束；**只兑付一次**（幂等）✓
* **发行所得仅记账，不改市财政** —— 主模组无法安全写游戏的 `CityBudget` 资源，
  因此 `issueTotal / totalBought / totalSold / totalCouponPaid` 只是账目，**不会真的进入城市预算** ✓（如实说明）
* **与交割日的关系**：交割只作用于**市民侧持仓**，**玩家持有的债券天然不参与** ✓

| 设置项 | 范围 | 默认 |
|---|---|---|
| `CityBondEnabled` | 开/关 | 开 |
| `BondCouponBasePercent`（票息基数） | 0–20 %/年 | 4 |
| `BondCouponCreditSpreadPercent`（信用利差） | 0–20 | 4 |
| `BondTermDays`（期限） | 30–1080 日 | 360 |
| `BondIssueCapFactor`（发行系数） | 0–2 | 0.5 |
| `BondAutoRenew`（到期自动续发） | 开/关 | 关 |

**结果码（6 个）**：`ok` / `disabled` / `invalidAmount` / `insufficientFunds` /
`insufficientHolding` / `noActiveBond` —— 最近一次写在 `lastBondOperationStatus`，
成功时的金额写在 `lastBondOperationAmount`（失败为 0）。

### 市银行（契约 §十八 v2.6）

玩家可与**市银行**往来的四件事：**存款 / 取款 / 借款 / 还款**（设置页 → 证券交易所分组可调参数）。

**口径（重要）**

* **本金严格守恒**：每笔操作都成对记账（钱包 ⇄ 银行账户），**一分不多、一分不少** ✓
  —— 存款：钱包 −A、存款 +A；取款反之；借款：钱包 +A、借款 +A；还款：钱包 −A、借款 −A。
* **利息由银行创造 / 收取**：存款利息进存款、借款利息进借款，并分别累计到
  `totalInterestEarned` / `totalInterestPaid`。**这是银行的本性，不是凭空造钱** ✓
* **按 360 游戏日折算**：`日利息 = 本金 × 年利率 / 360`（与既有"30 日/月"口径一致）。
* **利率随城市信誉浮动**（信誉 0..1，由**财政结余率 + 国库备用金月数**导出，不新增数据源）：
  * 存款利率 = `基数 + 利差 × 信誉` ⇒ 信誉越好**越高** ✓
  * 借款利率 = `基数 + 利差 × (1 − 信誉)` ⇒ 信誉越好**越低** ✓，且恒 ≥ 存款利率（无免费套利）
* **授信额度** = `市财政 × 额度系数 × (0.5 + 信誉)`，超额借款返回 `insufficientCredit` ✓
* **欠款不还的后果：只做轻度惩罚** —— 借款利率按**逾期天数 +0.5%/天**上浮（上限 +10%），
  借新还旧会清零逾期计数；**不触发债务违约死亡**（不会因为欠银行钱把玩家杀死）✓

| 设置项 | 范围 | 默认 |
|---|---|---|
| `CityBankEnabled` | 开/关 | 开 |
| `BankDepositRateBasePercent`（存款利率基数） | 0–15 %/年 | 1.5 |
| `BankLoanRateBasePercent`（借款利率基数） | 0–50 %/年 | 6 |
| `BankCreditSpreadPercent`（信誉利差） | 0–20 | 3 |
| `BankCreditLimitFactor`（额度系数） | 0–5 | 0.25 |
| `BankAccrueDaily`（按日结息） | 开/关 | 开 |

**操作入口**（触发器，均 1 个金额参数）：`bankDeposit` / `bankWithdraw` / `bankBorrow` / `bankRepay`。
每次操作的结果码写在 `lastBankOperationStatus`（`ok` / `disabled` / `invalidAmount` /
`insufficientFunds` / `insufficientDeposit` / `insufficientCredit` / `noOutstandingLoan`），
成功时金额写在 `lastBankOperationAmount`（失败为 0）。

### 锚放松与市民资金流桥接（契约 §十二 v2.1）

**锚放松**：价格可随时间在锚之上缓慢上行，上限 = **上界 × 放松倍数**；**放松倍数调到 1 等于永久封顶**，
**放松速度 0 等于不随时间放松**。两项都在设置页（证券交易所分组）：AnchorRelaxPercentPerDay（默认 2%/日）、
AnchorMaxRelaxMultiple（默认 4，范围 1–10）。护栏**仍不追溯压低现价** ✓。

**CitizenFinance 桥接**：主模组用**反射**读 CitizenFinance.ExchangeBridge.GetSnapshot()
（对方该类型是 internal，只能反射），把 CitizenParticipation / ActiveCitizenTraders / 市民持仓
映射进 CitizenFlowSummary 后调 ExchangeStore.SetCitizenFlow(...)。
* 装上 CitizenFinance ⇒ 诊断显示 **cityFlow=wired**；
* 未装 / 版本不符 ⇒ 保持 **cityFlow=NOT-WIRED** 并**不崩、不误报** ✓
* **口径说明**：对方快照**不提供净流入（NetFlow）**，而 cityMood 的市民项只吃 NetFlow × Participation
  ⇒ 桥改善的是**市民持仓/参与度**这条链路；cityMood 仍主要由财政/人口/贸易驱动。这一点已在断言里如实体现。

**⚠️ 一次性重估提示**：本次版本调整了**因子口径**（新增水平分量）与**估值锚的放松**，
因此升级后标的价格会因**市场自身的重新定价**而一次性回落（实测约 -18%）。
这**不是**"强制回归"——RepairOvervaluedOnLoad 仍默认关闭，护栏仍不追溯压低现价。
### 交割日（结算日）（契约 §十五 v2.0）

**口径**：每 **30 游戏日**一天的交割日，对**市民侧**持仓**名义市值严格大于阈值**（默认 **1,000,000**）的仓位
**强制平仓结算**；**玩家仓位永不参与**（记录里 `playerAffected` **恒 false**）。

| 设置项 | 默认 | 说明 |
|---|---|---|
| `EnableSettlementDay` | **开** | 交割是市场制度的组成部分，缺省就该有；关掉则完全不交割（跨多个交割日也不触发） |
| `SettlementThreshold` | **1,000,000** | 玩家口语「资金 > 100 万」在本模组实现为**该标的的市民侧持仓名义市值**（`CitizenHoldingQuantity × Price`）。如此映射的原因：市民侧只有"持仓"这一种可结算的资产敞口，没有独立可读的现金余额 |
| `SettlementPeriodDays` | **30** | 与既有的 `kBudgetDaysPerMonth = 30` 口径一致；**不**去读游戏日历的"月"字段（那是"年 + 年内第几天"，与真实日历无关） |
| `SettlementWholePosition` | **整仓** | 超过阈值即把该标的的市民侧持仓**全部**结算；切到"仅超额"则只结超出阈值的部分。默认整仓的理由：与"交割/了结"的语义一致、更容易被玩家预期 |

**冲击怎么走**（**不得直接改价**）：唯一入口是 `MarketEngine.ApplyOrderImpact(asset, -notional)`——
与玩家下单**完全同一条**公式（`depth = max(Depth, 市值 × 0.02)` 归一 → **涨跌停夹取** → **棘轮上界**）。

**分批**：每 tick 最多结算 `SettlementRules.kMaxBatchPerTick = 3` 个标的；待结算队列（`SettlementPendingItem`）
**进存档** ⇒ 不卡 tick、跨存档继续、不会因跨 tick 而丢失。

**与其它机制的优先级**

| 机制 | 行为 |
|---|---|
| **爆仓强平** | **优先**：同一 tick 内先执行保证金强平，再执行交割 |
| **休市冻结 / 熔断** | 交割**顺延**（冻结下施加冲击无效），队列**保留**，解冻后继续 |
| **停牌** | 该标的**跳过本次**，保留在队列，复牌后再结 |
| **涨跌停** | 与玩家下单同一路径 ⇒ 同样被涨跌停夹取，不突破 |
| **估值上界（棘轮）** | 同样生效，交割不会把价格顶穿上界 |
| **玩家仓位** | **永不参与**（交割只作用于 `CitizenHolding*`） |

**界面契约字段**（由 `src\UI\ExchangeSnapshotWriter.cs` 写出，**全部 camelCase**）

| 写入的 PropertyName | 类型 | 含义 |
|---|---|---|
| `settlementEnabled` | bool | 总开关（关时倒计时为 -1） |
| `settlementDaysUntilNext` | int | 距下一个交割日还有几天（关闭时 **-1**） |
| `settlementEstimateCount` | int | 预计会被结算的标的数（只读预估） |
| `settlementEstimateNotional` | double | 预计会被结算的总名义金额 |
| `settlementPendingCount` | int | 分批执行中的待结算项数量（> 0 表示结算进行中） |
| `settlementRecords` | array | 最近 N 次交割记录（最多 12 条，旧的在前） |

`settlementRecords` 每项（类型 `FinanceExchange.SettlementRecord`）：
`dayIndex`（交割日）、`assetCount`（标的数）、`totalNotional`（总金额）、
`netImpactPercent`（净影响 %，负值 = 净卖出压价）、`playerAffected`（**恒 false**）。

### 突发事件模块（契约 §十 v1.4）

**模式三态**（设置页 → 证券交易所分组）：`off`（关闭）／**`random`（默认，低频）**／`manual`（玩家控制）。
默认选 **random 但低频**（当日概率 **15%**、间隔下限 **2 游戏日**、每日上限 **1 个**、同时生效上限 **6 个**）：
这是"市场有意外"的方向，同时用节流保证不会一天砸一堆；`manual` 供沙盒/测试，`off` 供完全不想要的玩家。

**事件目录（8 个，覆盖三种作用域）**：

| 作用域 | 事件 | 方向 | 幅度 | 时长 |
|---|---|---|---|---|
| 全市场 | 金融危机 / 央行降息 / 全面利好 | − / + / + | 8% / 5% / 4% | 3 / 2 / 2 日 |
| 单标的 | 公司丑闻 / 订单暴增 / 矿难事故 | − / + / − | 12% / 12% / 18% | 2 / 2 / 3 日 |
| 行业 | 原料涨价（Industry）/ 旅游旺季（Commerce） | − / + | 9% / 7% | 2 / 2 日 |

**冲击如何按市值归一且有界**（**不绕过总股本机制**）：事件的百分比先换算成
**等值名义订单** `notional = 幅度% × 市值`，再走**与玩家下单完全同一条**冲击公式
`rate = 0.012 × sqrt(|notional| / max(Depth, 市值 × 0.02))` ⇒ 天然按市值归一；
百分比本身被夹在 ±30%，并照旧受**涨跌停**与**绝对估值上界** `BasePrice × 50` 约束。
影响记在独立的 `EventImpact` 上（**不动** `FairValue`），每 tick 按 8% **自然消退** ⇒ 到期回到原轨迹。

**与既有机制的边界**：
* **涨跌停**：事件冲击照旧被 `ClampPriceToLimit` 夹住（不突破）。
* **休市冻结 / 熔断 / 停牌**：期间**不施加、也不消退**冲击（**不改价**），但事件**时长照常推进**。
* **总股本**：事件必须经过同一条市值归一公式，因此不可能制造 180 万亿那种数值。

**持久化与确定性**：模式、生效中的事件（含剩余时长与已计入影响）、**确定性种子**都进存档；
随机掷骰由 `种子 + 游戏日 + 计数器` 派生 ⇒ **读档不会刷事件**。
### 总股本与市值归一（契约 §九 v1.3）

**要解决的问题**：玩家实测出现 ORE 180,990,131,962,480.00（180 万亿）与多个标的 +100.00% ——
价格**没有上界**、且资金对价格的推动**与市值无关** ⇒ 钱越多涨得越凶 ⇒ 正反馈泡沫。

**根因（逐条）**：
1. **冲击深度是固定名义量**：ComputeImpactRate 用
   `magnitude = kImpactPerDepth * sqrt(|notional| / depth)`，而 `depth` 是标的创建时定下的
   **名义金额**（`asset.Depth = price * 120000 * 1.6`），与**市值无关** ⇒ 同样一笔钱在任何价位
   都推动同样的**百分比**（价格涨 100 倍后依然如此）⇒ 指数发散。
2. **永久冲击改的是"锚"本身**：`ApplyOrderImpact` 里
   `FairValue *= (1 + rate * 0.35)` ⇒ 买单永久抬高公允价值，均值回归的锚跟着买盘走。
3. **公允价值随价格/资金流漂移**：`MarketEngine` 原本
   `FairValue *= (1 + fundamental*0.45 + cityMood*0.15)`，而 `cityMood` 含市民净流入
   （`NetFlow * ParticipationRate * 0.0035`），市民资金流又与持仓市值正相关 ⇒ 正反馈。
4. **没有任何绝对上界**：`Price = max(0.1, Price * (1 + totalReturn))` 只受**当日**涨跌停约束，
   而 `PreviousClose` 每个游戏日重置为现价 ⇒ 涨跌停只限单日，不限长期。

**修复**：
* 新增 **`MarketAsset.Shares`（总股本）** 与 **`MarketCap = Price × Shares`**；
  **市值 = 价格 × 总股本**，界面（标的信息区）显示**总股本**与**总市值**。
* **资金推动按市值归一（核心）**：有效深度 = `max(Depth, 市值 × DepthFraction)`，
  默认 `DepthFraction = 0.02`（2%）⇒ 市值越大，同样一笔钱推动的**百分比**越小。
  公式：`impactRatio = kImpactPerDepth × sqrt(|订单金额| / max(Depth, Price×Shares×0.02)) × 冲击份额`
  （`kImpactPerDepth = 0.012`，临时冲击份额 `0.65`）。
* **公允价值锚定**：去掉 `cityMood` 项，只由**基本面**（城市经济规模等客观因子）驱动，
  并把 `FairValue` 夹在 `[0.2, MaxValuationMultiple] × BasePrice` 带内 ⇒ 锚不会被价格带走。
* **绝对估值上界**：`ClampToValuationCeiling` 保证 `Price ≤ BasePrice × MaxValuationMultiple`
  （默认 **50 倍**，可配置）—— 这是"市值有界"的硬保证。
* **老存档兼容**：`Shares ≤ 0`（旧存档没有该字段）时由 `EnsureShares` 按
  `Depth / (BasePrice × 0.02)` 反推补齐，**与既有初始经济学完全一致**（不改变既有价格与持仓），
  且 `MarketCap` 在股本缺失时返回 0 而非除零。
* **配置项**（`MarketEngine` 公开字段，默认值即上文）：`DepthFractionOfMarketCap`、`MaxValuationMultiple`。

**三组对比数字**（同一笔 **1000 万** 买入，`DepthFraction = 0.02`，只计临时冲击）：

| 市值 | 有效深度 | 价格推动 |
|---|---|---|
| **10 亿** | 2×10⁷ | **+0.551%** |
| **1000 亿** | 2×10⁹ | **+0.055%** |
| **10 万亿** | 2×10¹¹ | **+0.0055%** |

⇒ 市值每放大 100 倍，推动幅度缩小 √100 = **10 倍**（有单测断言"小市值至少比大市值猛 5 倍"）。

**⚠️ 口径声明**：本模组的"总股本 / 市值"是**游戏化的近似**（`价格 × 总股本`），
**不对应真实财务口径**（没有净资产、盈利、市盈率、稀释等概念）；总股本只用于
① 让资金推动按体量归一、② 给玩家一个直观的体量刻度。
### 价格冻结（契约 §八 v1.2）

**语义：没有成交就不该有价格变动。** 休市 / 熔断 ⇒ **全市场冻结**；停牌 ⇒ **只冻结该标的**。

**根因（玩家实测"休市仍在波动"）**：价格由行情引擎**自身的每 tick 随机游走**推进 ——
`MarketEngine.ApplyCityTick` 里
`asset.Price = max(0.1, asset.Price * (1 + cityMood + meanReversion + noise + seasonal + fundamental))`，
外加冲击回归 `asset.Price = Price * (1 - revert)`、`FairValue` 演化、`Volume` 重算、
`UpdateCandle` **每 tick 生成新 K 线**。这条推进**不受玩家下单闸门约束**
（闸门只管 `PlaceOrder`/`ClosePosition`/`CloseAll`），市民资金流也只是通过与
`cityMood`/深度的间接耦合参与 —— 所以**只加下单闸门不够，必须在引擎内部冻结**。

**实现**：`ExchangeStore.ApplyCityTick` 在推进行情**之前**调用 `ApplyPriceFreeze()`，把
`MarketEngine.MarketFrozen`（休市 或 熔断，且**不是**期货夜盘）与
`FrozenAssetIds`（停牌标的 **+ 夜盘期间的股票/基金**）下发；
`MarketEngine` 的逐标的循环**开头** `if (IsAssetFrozen(asset.Id)) continue;` ——
价格、公允价值、成交量、会话高低、K 线、合约展期**全部跳过**（图表停在最后一根）。
`PricesFrozen` / `AnyPriceFrozen` 按**实时**状态判定（不依赖上一次 tick 的缓存），
避免"时钟刚变、界面晚一拍"。

**夜盘（21:00–02:30）的特殊口径**：期货在夜盘仍可交易（Contract 29），所以夜盘**不冻结全市场**；
股票/基金没有夜盘，改为**逐个**加入 `FrozenAssetIds`。若仍按"日盘休市 ⇒ 全市场冻结"处理，
就会出现"期货能下单、价格却不动"——平仓成交价会停在冻结前的旧价上（**审计已复现的缺陷**）。
夜盘期间 `PricesFrozen` 为 `false`，`AnyPriceFrozen` 为 `true`（存在被冻结的股票/基金），
状态行据此显示"部分标的已冻结"。04:00 这类既非日盘也非夜盘的时段，仍**全市场冻结**。

**界面**：状态行在冻结时追加 **` · 价格已冻结`**（全市场）或 **` · 停牌标的已冻结`**（单标的），
主模组交易面板与附加模组监管面板**同一文案**。

**与既有闸门一致（避免同类问题复发）**：熔断原样冻结全市场；停牌只冻该标的、其他照常；
**爆仓强平例外不受影响** —— 强平用**冻结前**的价格做维持保证金判定，冻结只阻止价格**变动**，
因此"休市期间强平仍放行"的既有断言继续通过；**重新开盘立即恢复波动**（有断言锁住）。

### 模组设置项

| 分组 | 设置 | 默认值 |
| --- | --- | --- |
| 市场运行 | 最大杠杆 | 20 |
| 市场运行 | 行情更新间隔 | **5 游戏分钟**（可调到 1 分钟，间隔越短蜡烛图刷新越快） |
| 交易手续费 | **玩家下单交易手续费率（%）** | **固定 0（不可调）**；面板里只读展示「固定为 0%」，设置页不显示该字段 |
| 交易手续费 | ~~每笔最低手续费~~ | 已移除（固定 0，不参与计算） |
| 交易手续费 | **市民交易手续费率（%）** | 0.05（万分之五），设为 0 即不向市民收费；面板内用**手动输入框**调整（范围 0 ~ 2%） |
| 证券交易所 | 收取交易所维护费 | 开 |
| 证券交易所 | 启用税率加成 | 开 |
| 证券交易所 | 税率加成强度（%） | 100 |

---

## 三、金融监管执行能力（供「金融监管」子项目反射调用）

主模组在这套监管体系里只承担**执行**：涨跌停、停牌、印花税、杠杆上限、本地公司上市。
**规则由子项目决策**，它把参数全量下发给主模组，主模组负责让规则真正落到行情与撮合上。
公开 API 以 `subprojects/ExchangeExtension/docs/REGULATION-CONTRACT.md` §1 为**冻结契约**
（`FinanceExchange.Domain.ExchangeStore` 的 public static 成员，名字与签名逐字一致）：

```csharp
public static bool   SuspendAsset(string assetId, string reason);
public static bool   ResumeAsset(string assetId);
public static void   SetMarketHalted(bool halted, string reason);   // v1.1：全市场熔断
public static bool   IsMarketHalted { get; }                        // v1.1：只读回读
public static void   SetPriceLimitPercent(double percent);          // %，<= 0 表示不限制
public static void   SetRegulatorStampDutyPercent(double percent);  // %，买卖双向收取
public static void   SetRegulatorLeverageCap(double maxLeverage);   // < 1 视为 1
public static bool   RegisterListedCompany(string companyId, string symbol, string nameZh,
                                           string nameEn, double price, double depth,
                                           double volatility, out string error);
public static int    ListedCompanyCount { get; }
public static double RegulatorCollectedTotal { get; }
```

> 领域测试里有一组**反射形状校验**（`TestRegulationContractShape`）逐字核对上表的
> 方法名、参数类型与顺序、返回类型，以及只读属性。名字或签名一旦漂移，测试立刻失败。

### 1. 涨跌停：全市场默认值 × 板块倍率

仿 A 股三档制度。`SetPriceLimitPercent` 下发的是**全市场默认幅度**，
每支标的再持有一个**涨跌停倍率**，实际生效幅度 = 默认值 × 倍率：

| 板块 | 枚举值 | 倍率 | 默认 10% 时的实际幅度 | 本模组中的标的 |
| --- | --- | --- | --- | --- |
| 主板 | `Board.MainBoard` | 1.0 | **±10%** | 其余股票与全部期货 |
| 风险警示股（ST） | `Board.RiskWarning` | 0.5 | **±5%** | 非常合法公司（`LEGIT`） |
| 科创 / 创业板块 | `Board.GrowthBoard` | 2.0 | **±20%** | 雀币（`CRYPTO`）、教育基金（`EDUCATION`）、全部本地上市公司 |

这样设计的好处：**放宽 / 收紧涨跌停的政策只需下发一次默认值**，三档会同步缩放
（默认收紧到 2% 即变成 2% / 1% / 4%），个股仍可用
`SetAssetPriceLimitRatio(assetId, ratio)` 单独覆盖，`SetAssetBoard(assetIds, board)`
可按板块批量划转。`SetPriceLimitPercent(percent <= 0)` 表示**不限制**。

**执行落点有两处，且只有一套限价计算**：

- **撮合前校验**（`ExchangeStore.PlaceOrder`，在任何价格冲击之前）：
  现价触及涨停 → **拒绝买入、允许卖出**；触及跌停 → **拒绝卖出、允许买入**。
  错误文案带具体价格，例如
  `INDUSTRY is at the daily limit up (39.5000); buying is not allowed`。
- **行情引擎自身的价格演化同样被夹住**（`MarketEngine`）：自然演化、大额订单冲击、
  期货换月每一处改动价格之后都会 `ClampPriceToLimit`，把现价夹进
  `[前收 × (1−limit), 前收 × (1+limit)]`。**这才是涨跌停的本质** ——
  光在下单处拦一道，行情自己照样能跑出界。

限价的计算只写在 `MarketAsset` 上（`EffectivePriceLimit` / `LimitUpPrice` /
`LimitDownPrice` / `IsLimitUp` / `IsLimitDown` / `ClampPriceToLimit`），
**引擎夹价与下单校验共用这同一套方法**，因此界面显示的跌停价与实际的拒单依据永远一致，
不会出现"显示一个价、实际按另一个价拒绝"。

快照里每支标的都给出 `priceLimitPercent`（实际生效幅度，%）以及
**`dailyLimitUp` / `dailyLimitDown` 两个具体价格**，界面直接显示即可，不必自己再算一遍。

### 2. 停牌与复牌

`SuspendAsset(assetId, reason)` 把停牌状态与原因记在**标的自身**上（随存档持久化），
`ResumeAsset(assetId)` 复牌。两者都不存在/状态不符时返回 `false`。

**停牌期间拒绝一切开仓与平仓**，错误文案固定为
`"Asset is suspended: <reason>"`（供界面直接显示），具体拦截点：

| 入口 | 行为 |
| --- | --- |
| `PlaceOrder`（开仓） | 拒绝 |
| `ClosePosition`（平仓） | 拒绝 |
| `CloseAll`（一键平仓） | 只要有一笔持仓停牌就整批拒绝 |
| 爆仓强制平仓 | **放行**（见下） |

> 例外说明：**爆仓强平属于系统处置**，会绕过停牌限制。否则监管一旦停牌，
> 触发爆仓的持仓将被永久锁死、无法处置，反而制造出更大的风险敞口。

### 3. 熔断：全市场停止交易（v1.1）

子项目负责**判定**熔断（指数跌幅达阈值 → `circuitBroken`），主模组负责**执行**：
`SetMarketHalted(halted, reason)` 打开/关闭全市场熔断，`IsMarketHalted` 只读回读便于诊断。

- `halted = true` 时**拒绝一切开仓与平仓**，错误文案统一为
  `"Market is halted: <reason>"`；拦截点与停牌完全一致（`PlaceOrder` / `ClosePosition` /
  `CloseAll`）。
- **与个股停牌是两层独立闸门**：熔断是全市场口径、停牌是单标的口径，两者都会检查，
  且**熔断优先**（同时生效时报熔断，因为全市场的原因对玩家更有解释力）；
  文案可据此区分 —— 熔断是 `Market is halted: …`，停牌是 `Asset is suspended: …`。
- **与停牌完全相同的例外：爆仓强制平仓仍然放行**（`FillAction.Liquidation` 路径）。
  否则监管一熔断，触发爆仓的持仓会被永久锁死、无法处置，反而放大风险敞口。
- 熔断状态**随存档持久化**（与停牌同口径）：读档后仍在熔断中，原因一并恢复；
  `ResetRegulation()` 与新城市会解除熔断并清空停牌。
- 可选展示：主模组快照顶层输出 `marketHalted`（bool）与 `haltReason`（string），
  主交易所面板可据此显示「熔断中」。

### 4. 印花税：真·资金回笼，不是记账

`SetRegulatorStampDutyPercent(percent)` 设置印花税率（%，`<= 0` 表示不收取）：

- **买卖双向**收取：开仓与平仓**各按当次成交名义金额**征收一次；
- 金额**进入下单 / 平仓的 `walletDelta`**，和保证金、手续费一样从玩家货币里真实扣除；
- 单独累计进 `RegulatorCollectedTotal`，**绝不混进 `TotalFees`**（玩家手续费是交易所收入，
  印花税是资金回笼，子项目要分别统计）；
- 与玩家手续费（`TradeFeeOptions`，当前固定为 0）**独立叠加**，互不影响；
- 每一笔成交记录（`Fill`）都单独携带 `regulatorTax`，便于逐笔对账。

> **重要口径：印花税是资金回笼手段（把货币从玩家手中移除），不是转移支付。**
> 它不会付给任何一方（既不进交易所账户，也不进市民口袋），
> 因此子项目可以直接用 `RegulatorCollectedTotal` 作为「累计回笼」计入通胀指数
> （见契约 §5 的 `drained`）。这也正是用印花税治理通胀能生效的原因：
> 钱真的离开了流通。

### 5. 杠杆上限：超限**夹取**，不拒单

`SetRegulatorLeverageCap(maxLeverage)`（`< 1` 视为 1）对下单生效。
**本模组的选择是「按上限夹取（clamp）」而不是拒绝订单**：玩家请求 10 倍而政策上限 2 倍时，
订单会以 **2 倍**成交，界面上持仓的杠杆也会显示为 2。

选择夹取的理由：政策收紧的那一刻，界面上的下单参数不会自动跟着变，
若改为拒单就会出现"按钮点了没反应"这类难以排查的现象（本项目历史上已被触发器错配坑过一次）。
夹取对玩家的语义是明确的：**想加的杠杆加不上去，但交易照常进行**。

边界说明：监管上限**只收紧不放宽**。模组设置里的「最大杠杆」仍是硬上限，
请求杠杆高于它时照旧拒绝；监管上限高于硬上限时不会把硬上限打开。

### 6. 本地公司上市与指数再平衡

`RegisterListedCompany(...)` 把一家本地公司动态变成可交易标的：

- **幂等**：对同一 `companyId` 重复调用返回 `false`，**不清空、不重复添加**已有标的；
  交易代码与既有标的冲突、发行价非正、缺 `companyId` 都会带原因返回 `false`；
- 上市成功后新标的**真正进入市场**：出现在快照 `assets`、立即可交易、按正常行情引擎
  滚动 K 线，并按市场深度**计入大盘指数成分股**；
- 新标的按**科创创业板**挂牌（涨跌停 ±20%），行情驱动为家庭财富 / 商业收入 / 人口增长；
- 标的 id 由公司 id 稳定推导（`LC_<companyId>`），因此读档与重复申请都能命中同一标的。

**指数再平衡用的是「调整基期」的标准做法（除数修正法）**，而不是去改当前点位：

```
Index(t) = 基期点位 × Σ(wᵢ × pᵢ(t) / pᵢ(基期)) / (Σwᵢ × 除数)
```

加入新成分股时，指数引擎先算出**含新成分**的加权和，再解出新的基期除数，
使指数在加入的**那一瞬间点位与加入前完全相等**：

```
除数' = 基期点位 × Σ(wᵢ × pᵢ/pᵢ基期) / (Σwᵢ × 加入前的点位)
```

这样新标的立刻参与指数编制，而**加入当日指数不跳变**（领域测试断言前后点位差 < 0.01）。
反过来，如果直接去调当前点位来"对齐"，等于伪造历史 —— 之后所有涨跌幅都是错的。

### 7. 快照新增字段（自 `ExchangeSnapshotWriter` 输出）

每个 `AssetQuote` 增加：

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `suspended` | bool | 是否停牌 |
| `suspendReason` | string | 停牌原因，未停牌为空串 |
| `priceLimitPercent` | double | 实际生效的涨跌停幅度（%，已含板块/个股倍率），0 表示不限制 |
| `dailyLimitUp` | double | **涨停价（具体价格）** |
| `dailyLimitDown` | double | **跌停价（具体价格）** |
| `isLocalListing` | bool | 是否为本地公司上市标的 |

顶层增加：`regulatorCollectedTotal`（累计监管税收，供通胀指数计算 `drained`）、
`listedCompanyCount`（已上市本地公司数）、`marketHalted`（是否熔断）、
`haltReason`（熔断原因，未熔断为空串）。每笔成交记录另增 `regulatorTax`。

存档层面，监管参数（涨跌停 / 印花税 / 杠杆上限）、累计监管税收、停牌与**熔断**状态、
涨跌停倍率与本地上市公司清单都随行情一起落盘；读档时**先重建本地上市标的，再恢复行情状态**，
否则新标的的行情数据会因找不到对应标的而被丢弃。熔断与停牌同口径：读档后仍在熔断中。

---

## 四、目录结构

```text
src/Domain/                     无 Unity 依赖的交易内核
  Models.cs                       领域模型与存档结构（含板块、停牌、熔断、监管税收字段）
  MarketEngine.cs                 行情引擎（13 支 CS1 股票 + 教育基金 + 5 种期货）+ 涨跌停夹价与指数基期调整
  StockExchangeProgression.cs     CS1 证券交易所五级进程、手续费与解锁规则
  TradingEngine.cs                下单、持仓、保证金、手续费、印花税（监管税收）
  ExchangeStore.cs                全局状态门面 + 金融监管执行 API（熔断/停牌/涨跌停/印花税/杠杆/上市）
  ModDiagnostics.cs               可插拔诊断日志出口
src/Game/                       游戏数据采集、存档与系统注册
src/Settings/                   模组设置与中英文本地化
src/UI/                         C# UI binding（ExchangeSnapshotWriter 输出监管执行状态与监管执行量）
ui/                             主模组 React UI
citizen-finance/                全民金融附加模组 C# 源码
citizen-ui/                     市民金融档案面板
tests/                          纯领域冒烟测试（353 项断言，含冻结契约签名校验）
tools/                          安装、元数据探针与资产生成脚本
asset-project/                  官方 Unity 工程骨架与交易所大楼源模型
subprojects/                    关联子项目（各自独立构建与安装）
  ExchangeExtension/              交易所扩展：骨架已就绪，等具体需求
    docs/PLAYBOOK.md              **CS2 模组开发手册：踩坑与约定（强烈建议先读）**
    docs/REGULATION-CONTRACT.md   **金融监管系统冻结契约（反射桥接的方法名/字段名不得改）**
```

---

## 五、构建

项目会依次尝试以下游戏程序集路径：

1. 环境变量 `CSII_MANAGEDPATH`。
2. `D:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Managed`。
3. 默认 Steam `Program Files (x86)` 路径。

构建脚本优先使用项目内 `.tools` 的便携版 .NET SDK 8.0.404 与 Node.js，无需联网。

```bat
build-csharp.cmd        主模组 C#
build-ui.cmd            主模组 React UI
build-citizen.cmd       附加模组 C#
build-citizen-ui.cmd    市民面板 UI
build-all.cmd           一次构建全部
tests\run-domain-tests.cmd   纯领域冒烟测试
```

当前构建状态：**四个组件全部零警告零错误**，领域测试 **353 项断言全部通过**。

---

## 六、安装

### 方式一：脚本安装（推荐）

```bat
tools\install-to-cs2.cmd
```

脚本会把 `dist\FinanceExchange` 与 `dist\CitizenFinance` 复制到本地模组目录
`.cache\Mods\local\`，备份当前 playset 配置，并把两个模组加入当前启用的 playset。

> 注意：CS2 的模组加载还依赖 `content_load.json`。如果你通过 Paradox 启动器进入游戏，
> 启动器会依据 playset 重新生成该文件；如果启动器不可用，需要手动确认
> `content_load.json` 的 `enabledMods` 中包含
> `.cache\Mods\local\FinanceExchange` 与 `...\CitizenFinance` 两个路径。

### 方式二：手动安装

```text
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\local\
  FinanceExchange\  (FinanceExchange.dll / .mjs / .css / mod.json / Properties\Thumbnail.png)
  CitizenFinance\   (CitizenFinance.dll / .mjs / .css / mod.json)
```

附加模组的 `mod.json` 声明依赖 `FinanceExchange`，请同时启用两个模组。

### 可分发压缩包

- `dist\FinanceExchange-0.2.0.zip`
- `dist\CitizenFinance-0.2.0.zip`
- `dist\SkylineFinance-Bundle-0.2.0.zip`（两者合并）

---

## 七、使用

进入城市后，模组界面有**两个入口**：

1. **右上角**的「FX 天际线金融交易所」按钮（信息条内的常驻入口）。
2. **官方模组菜单**：点击右下角的 Paradox Mods 图标打开模组菜单面板，其中也有同名入口。

> 早期版本曾同时挂载悬浮按钮与常驻入口，两者外观完全相同、会并排出现两个按钮，
> 现已移除悬浮按钮，只保留上述两个入口。

点击入口后，交易面板会**停靠在屏幕右上角**（尺寸 1700×1010，随屏幕自适应）。

### 界面布局（模仿东方财富手机版，自上而下）

1. **顶部栏**：标题、城市与市场状态、暂停与关闭按钮。
2. **标的选择条**：股票 / 期货分段切换 + 横向滚动的标的卡片（名称、代码、最新价、涨跌幅；未解锁置灰并带角标）。
3. **大字价格区**：大号现价、涨跌额与涨跌幅，右上角为流动性 / 全民金融 / 交易中心统计；下方是**五档盘口样式**的买一 / 卖一对照行（只有一档真实数据，未编造档位）。
4. **周期标签行**：分时 / 5分 / 15分 / 30分 / 60分 / 日K。注意：游戏只提供一种粒度的行情，这些标签是**显示窗口**而非真实重采样（界面内已标注）。
5. **蜡烛图区**：K 线 + 底部量柱，宽度自适应。
   - 蜡烛由每 3 个行情报价聚合而成，默认报价间隔 5 游戏分钟（约 15 游戏分钟一根），每支标的保留最近 60 根；
   - **正在形成中的那根会随每个报价刷新收盘价**，因此图表是实时跳动的；K 线随存档保存。
6. **关键数据网格**：今开 / 最高 / 最低 / 昨收 / 成交量 / 持仓量 / 波动率 / 到期日，数值不会被截断。
7. **解锁提示横幅**（仅在选中未解锁标的时出现）。
8. **底部标签栏**：持仓 / 成交 / 资金 / 交易所 / 因子，各自内容区可滚动。
9. **固定底部下单区**：买入 / 卖出分段 + 数量步进器 + 杠杆滑块 + 费用预览 + 下单按钮。
   该区域固定在面板底部，**任何滚动位置下都能看到下单按钮**。

> **颜色约定**：采用中国市场习惯，**涨 = 红、跌 = 绿**（与欧美相反），行情、盈亏、盘口、蜡烛与量柱全局一致。

### 操作顺序

1. 在标的选择条里挑一支标的（面板默认选中第一支**已解锁**的标的，避免一打开就落在锁定股票上下不了单）。
2. 用底部下单区的「买入 / 卖出」切换方向，设定数量与杠杆，再点大号按钮提交委托。
3. 在「交易所」页签查看等级与投资收益进度，满足条件后点「升级交易所」。
4. 在模组设置中调整手续费率、维护费、税率加成与报价间隔。
5. 点击任意市民，可获得该市民的金融档案（持仓、资产、收支、负债、交易记录）。

> 交易前提：城市中至少需要有一座**金融办公楼**，交易所才会开始运营（等级 1）。

---

## 八、游戏内实测验证结果

主模组与附加模组已在本机《城市：天际线 II》1.6.2f1 上**真机加载并运行验证通过**：
两个模组均被 Modding 运行时载入、UI 模块成功注册（`m_ModuleVersion = 0.2.0`），
载入城市后运行时系统正常结算，**全程无异常、无报错**。

实测采集到的城市数据（人口约 1.48 万，62 座金融办公楼的一局存档）：

```text
IndustryScan buildings=326 matched=0 areas=4 | forestry=12(b0+a1)
CityMetrics  day=741522 pop=14828 offices=62 airPax=0 cruisePax=0 crimeRate=1
             healthLevel=4469 cars=8490 cargoTrucks=9268016 deathcare=14
CityEconomy  rawTrade=0 cargoTotal=9268016 effectiveTrade=9268016
             commercialTaxable=591032 industrialTaxable=2349266 officeTaxable=503147
CityBudget   daysPerYear=12 daysPerMonth=1 monthlyIncome=4855798 monthlyExpense=-2882577
FiscalBalance score=0.6845
TaxBonus     level=1 bonus=2% dailyOfficeTax=503147 dailyPayout=10062.94
```

### 验证过程中发现并修正的 CS2 数据适配问题

这些问题是**只有在真机运行后才能发现**的，已经全部修正：

| 问题 | 现象 | 处理 |
| --- | --- | --- |
| 产业分类取错数据源 | `IndustrialProperty.m_Resources` 的 326 座建筑全部无资源标记，林业/石油/矿石永远解锁不了 | 改为按**专业化产业区** prefab 上的 `Game.Prefabs.ExtractorAreaData.m_MapFeature`（`FertileLand` / `Forest` / `Oil` / `Ore`）分类；一个产业区折算 12 点进度（等价于 CS1 的 200 格产业区），并保留建筑资源标记作为第二数据源 |
| 健康水平量纲错误 | `HealthLevel = 4469`，并非 0~5 的等级 | 按万分比归一（5000 为中位值） |
| 办公税基恒为 0 | `StatisticType.OfficeTaxableIncome = 0`，税率加成每天发放 0，功能空转 | 改用预算系统 `CityServiceBudgetSystem.GetIncome(IncomeSource.TaxOffice)`，与游戏预算面板同源 |
| 三类应税收入统计项恒为 0 | `Commercial / Industrial / OfficeTaxableIncome` 全为 0，工业、商业、办公三个行情因子失去信号 | 分别改用 `IncomeSource.TaxCommercial / TaxIndustrial / TaxOffice` |
| `Trade` 统计项恒为 0 | 依赖贸易的股票失去次要驱动 | 用货运总量（卡车+火车+船+飞机）作为贸易活动的替代指标 |
| 财政因子被顶到上限 | `StatisticType.Expense = 0`，导致财政状况恒为最大值 1.5，市场长期单向偏多 | 改用预算系统的月度收支，并修正「支出为负数」的符号问题（净额 = 收入 − ｜支出｜） |
| 预算金额口径 | 一度担心把月度金额按日发放会造成约 30 倍偏差 | 实测 `daysPerYear = 12`：CS2 的日历一年只有 12 天，**每个游戏日就是预算面板的一个月**，因此预算金额本身就是日口径，换算系数为 1 |
| UI 使用了 CSS Grid | 游戏内日志报 `CSS parsing error near text: 1fr`（27 次）、`display - grid`、`align-self`、`:disabled`、`font - inherit` | CS2 的 cohtml 引擎不支持 Grid，已把两个模组的面板全部改写为 Flexbox，并改用类名表达禁用态 |
| **触发器配对错误（最严重）** | 所有按钮都"点了没反应"：下单、暂停、平仓、升级、选择市民全部无效，且模组日志里连一条拒绝记录都没有 | JS 侧用了 `bindTriggerWithArgs`（配对类型化 `TriggerBinding<T1..T3>`），而 C# 侧注册的是 `RawTriggerBinding`（回调为 `Action<IJsonReader>`，配对 `trigger(...)`）。两者错配时调用被静默丢弃。已全部改用 `trigger(group, name, ...args)`；另外类型化 `TriggerBinding` 最多只支持 3 个参数，而下单需要 5 个，本来也只能走 `RawTriggerBinding` |
| 点击市民后游戏 UI 整片消失 | 市民面板的 `useMemo` 写在提前 `return null` 之后，选中市民前后 Hook 数量不一致，React 抛错并卸载整棵 UI 树 | 把 Hook 移到提前返回之前；并给两个模组 UI 都加上 **React 错误边界**，任何渲染异常最多只让该面板不显示 |
| 打开面板默认落在锁定股票上 | 面板默认选中列表首项「雀航航空」，其解锁条件为机场周客运 ≥ 30，多数城市不满足 → 下单按钮一直禁用 | 改为**自动选中第一支已解锁的标的**（仅在用户未主动选择时生效） |
| **持仓从不落盘（历史遗留，最隐蔽）** | 存档文件始终只有几百字节，`Assets` / `Positions` / `Fills` 三个数组**从未被写入**。根因是 Unity 的 `JsonUtility` 不会序列化 `ExchangeStateData` 里的 `List<T>` 字段（新旧版本都如此），而它又是静默跳过、不报错 | 改用游戏自带的 **Newtonsoft.Json** 读写存档；文件从 491 字节变为 25 KB，`Assets`/`Positions`/`Fills`/`Candles` 全部正常落盘 |
| **存档写入过于稀疏** | 原先只在「游戏日切换」保存，而实测一个游戏日约 72 分钟 → 持仓几乎从不落盘；强制结束游戏时 `OnDestroy` 也不执行，持仓直接丢失 | 改为**每个行情 tick 落盘**（约 15 秒一次），并在**下单 / 平仓 / 全部平仓 / 升级**后立即再存一次 |
| 持仓与下单按钮被挤出视野 | 东财风格纵向信息流总高约 1500px，而面板可用高度仅约 950px → 持仓列表在折叠线以下约 550px 处，用户点完下单看不到任何变化，误以为交易失效 | 改为**左右两栏**：右列固定 640px、内部只有标签内容区滚动，标签栏与下单区均 `flex:none` 常驻；并新增**下单即时反馈**行（显示 `statusMessage`，成功绿、失败红） |
| **数字显示成原始浮点** | 游戏内价格显示成 `45.97733997885384`、卖一 `46.041708254824236`，而百分比却是正常的两位小数 | 根因是 **cohtml 的 JS 引擎不支持带 options 的 `toLocaleString`**，会退化成 `toString()` 直接输出原始浮点。改为**手写千分位分组 + `toFixed(2)`**，产物中 `toLocaleString` 归零 |
| **手续费滑条拖不动** | 面板内的费率滑条毫无反应，日志中 `setCitizenFee` 触发器从未被调用、设置文件也未生成 | cohtml 下 `<input type="range">` 不可交互。先改为按钮步进（`−` / `重置` / `+` 加快捷预设）；**v0.5.5 起**按玩家要求再改为 `<input type="text">` + 「确定」（文本框在该环境可用，官方 ModsUI 同样是 React input），预设档位全部删除 |
| **面板远超实际视口** | 截图实测：面板只占屏幕右侧约 48%，且底部（标签栏、下单区、手续费按钮）全部落在屏幕之外 | cohtml 的实际 CSS 视口远小于按 `1700×1010` 的设计值（高 DPI 缩放），且 `max-height: 86vh` 未生效。改为**视口自适应 + 单列手机形态**（`96vw` / `88vh` + 固定高度兜底），并给 `.panel` 加 `overflow: hidden` 兜底，标签栏与下单区固定在面板底部 |

---

## 九、已知事项与限制

- **交割日（结算日）只作用于模拟的市民侧持仓**，**玩家仓位豁免**（`playerAffected` 恒 false）。
  这是**游戏化近似**：真实市场并不存在"每月固定日期强制平掉散户持仓"这种机制，
  该设计只希望给"大资金到期了结"提供一个可预期的制度性事件；不想要可在设置里关闭。
- **税率加成的实际金额**可在设置中用"税率加成强度"调整。实测在 62 座金融办公楼的城市里，
  1 级（2%）每天发放约 $10,063，约占该城日净收入（收入 485.6 万 − 支出 288.3 万）的 0.5%，
  与 CS1 中该独特建筑的定位一致。CS1 的半径效果在 CS2 中以全城办公税基近似，
  若希望更保守可下调强度系数。
- 部分 CS2 统计项在存档中恒为 0（本局中 `Trade`、`Expense`、三类应税收入均如此），
  模组已为它们接入预算系统等替代数据源；但游戏版本更新后这些接口仍可能变化。
- `Game.dll` 的系统接口随游戏版本变化，升级游戏后需要重新核对 `StatisticType`、
  `IncomeSource` 与 ECS 组件引用。
- 林业/石油/矿石产业的解锁条件以「1 个专业化产业区 ≈ CS1 的 200 格产业区」折算；
  若你的城市以区划方式而非产业区方式经营这些产业，进度可能偏低。
- 游戏原版没有"金融交易服务费"收入枚举，市民手续费直接进入城市资金并在模组账户中单列。
- 存档按城市名称区分。重命名城市后会创建新的交易账户文件。
- 本机 Paradox 启动器**本身正常**；此前无法启动游戏是因为从工具环境启动时继承了
  `ELECTRON_RUN_AS_NODE=1`（该变量会让同为 Electron 应用的启动器退化成纯 Node 而静默退出），
  在干净环境中启动即可正常运行。

---

## 十、开发合规

项目只使用官方公开的程序集接口、官方 Unity 工程骨架与官方 UI 模板类型声明。
交易模型、交易引擎、市民金融模型、UI、设置、存档逻辑与建筑模型均为本项目原创实现。
股票名称、解锁条件与等级数值表为《城市：天际线》Financial Districts 的游戏设定移植。

---

## 十一、开源与二创

本项目以 **MIT License** 开源（见 [LICENSE](LICENSE)），欢迎任何形式的二次开发、修改与再发布。

### 构建

前提：Windows、.NET SDK（8.0 已验证）、《城市：天际线 II》游戏本体、Node.js（仅构建 UI 部分）。

把游戏托管目录告诉构建脚本（二选一）：

```powershell
$env:CSII_MANAGEDPATH = "<Steam>\steamapps\common\Cities Skylines II\Cities2_Data\Managed"
# 或在命令行传参
dotnet build FinanceExchange.Mod.csproj /p:ManagedPath="<上面的目录>"
```

完整构建执行 `build-all.cmd`，领域层测试执行 `tests\run-domain-tests.cmd`。

### 二创须知

1. **先读 [docs/SOURCE-DUPLICATION-NOTE.md](docs/SOURCE-DUPLICATION-NOTE.md)**：`src\ExchangeExtension` 与 `subprojects\ExchangeExtension`（`NaturalDisaster` 同理）是两份**已分叉**的源码，改错一份不会编译报错、只会静默失效；玩家实际运行的是 `src\` 下那一份。
2. **发布修改版必须改 [ui/mod.json](ui/mod.json) 的 `id` 与 `displayName`**，否则会和原版在 PDX Mods 上撞 ID。请在描述中注明基于本项目。
3. **保留 `LICENSE` 与 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)**：MIT 要求保留版权声明，后者说明了官方 UI 模板与 Unity 工程骨架的来源。
4. **仓库不含任何游戏 DLL 与美术资源**：构建时通过 `HintPath` 引用本机游戏目录（`Private=false`，不会复制进产物）。请勿把 `Game.dll` 等文件提交进你的 fork。
5. `docs/SNAPSHOT-CONTRACT.md`（UI 快照字段契约）与 `docs/FEATURE-MAP.md`（功能地图）适合作为改动起点。

### 参与贡献

提交 Issue 说明问题或想法，或 Fork 后发 Pull Request。改动涉及存档结构、快照契约或交易结算口径时，请同步更新对应文档。
