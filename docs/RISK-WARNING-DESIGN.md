# 风险警示与退市 · 设计说明（参照上交所 / 深交所《股票上市规则》第九章）

> 状态机、阈值常量与全部纯判定函数在 `src\Domain\RiskWarningRules.cs`；
> 落地（改状态 / 涨跌停 / 情绪 / 日志 / 存档）在 `src\Domain\ExchangeStore.cs`；
> 市场影响（夹价 / 成交量 / 情绪衰减）在 `src\Domain\MarketEngine.cs`；
> 界面在 `subprojects\ExchangeExtension`（监管面板「风险警示与退市」区）。

---

## 一、状态机

```
Normal（正常上市）
   │  资金持续净流出 / 股价窗口跌幅达标
   ▼
 ST（其他风险警示，涨跌幅 ±5%）
   │  更严重的流出 / 跌幅（或手动）
   ▼
*ST（退市风险警示，涨跌幅 ±5%）
   │  玩家强制退市，或交易类指标直接命中
   ▼
 Delisting（退市整理期：可卖不可买，前 2 日无涨跌幅限制，之后 ±10%）
   │  走满 10 个交易日
   ▼
Delisted（终止上市：价格冻结 / 不进指数 / 不进龙虎榜 / 不可开仓）

 ST / *ST ──摘帽（需玩家批准，撤销风险警示）──► Normal
 ST / *ST / Delisting ──重组上市（借壳，需玩家批准）──► Normal（可扩股 + 更名）
```

**与既有字段的分工（关键，别混）**

| 字段 | 语义 | 谁在用 |
|---|---|---|
| `MarketAsset.Delisted` | **底层"停止交易"标记** | 行情引擎（价格冻结/成交量归零）、指数成分、龙虎榜、下单闸门、`EnsureShares` 反推保护。**并购（`ApproveMerger`）直接用它，本功能不改其实现。** |
| `MarketAsset.RiskState` | **监管语义**状态机 | 涨跌停倍率、名称前缀、成交量系数、情绪冲击、界面文案 |

整理期（`Delisting`）刻意**不置** `Delisted`：真 A 股整理期仍可交易，只是只能卖出。

---

## 二、规则表（真实规则 → 游戏内采用值 → 换算理由）

### 1. 交易类退市（直接终止上市，**没有 \*ST 缓冲**）

| # | 真实规则（上交所/深交所） | 游戏内采用 | 换算理由（一句话） | 实测能否触发 |
|---|---|---|---|---|
| ⑤ | 连续 **20** 个交易日**收盘价 < 1 元** | 连续 **10** 个交易日收盘 < 1 元 | 保留经典"一元退市"，天数减半以匹配游戏节奏 | ✅ 本地壳公司实测 10 元→0.834 元，par streak 2/10 起算 |
| ⑥ | 连续 **20** 个交易日**市值 < 3 亿元** | 连续 **15** 个交易日市值 < **5,000 万元** | 3 亿对本地小公司（总股本约 960 万～1250 万股）几乎等于永不触发 | ✅ 实测壳公司市值 1,042 万 < 5,000 万 |
| ⑦ | 连续 **120** 个交易日**累计**成交量 < 500 万股 | 连续 **30** 个交易日**每拍平均**成交量 < **6 万股** | 见下方"为什么不用日线成交量" | ✅ 低流动性城市 + ST 实测 33,100～51,681 股/拍 < 6 万，30 日后自动退市 |

**为什么 ⑦ 不用日线蜡烛里的 Volume**：日线成交量 = 当日**所有 tick 之和**，实测 8 tick/日 ≈ 90 万～230 万股、真实 288 tick/日 ≈ 3000 万股以上 ⇒ 同一个绝对阈值在测试与游戏里表现差 36 倍。
⇒ 改用「每拍平均成交量」累积成日序列，跨 tick 节奏可比。

**⑦ 的实测标定**（`tests\run-risk-probe.cmd` 的原始输出）

```
正常城市（Liquidity≈0.75）每拍成交量：min 89,040 / median 132,634 / max 282,699  （112 样本）
低流动性城市（Liquidity=0）每拍成交量：min 48,772 / median 76,127 / max 177,050
同一批标的被实施 ST 之后（×0.6）：      33,100 ～ 51,681
判定下限（VolumeFloorShares）：          60,000
```
- **刚好不触发**：正常城市全部 ≥ 89,040（> 60,000，安全边际 1.48 倍）
- **刚好触发**：低流动性城市 + ST ⇒ 全部 < 60,000

### 2. 财务类风险警示（**替代口径**）

> ⚠️ **诚实声明**：本游戏**没有财报系统**（没有营收 / 净利润 / 净资产 / 审计意见）。
> 按授权改用两个**可观测代理**：
> ① **资金流**：市民真实净持股变动 × 现价 ÷ 流通市值，逐日累加（数据源 `CitizenHeldShares`）；
> ② **价格跌幅**：日线收盘价的窗口涨跌幅（数据源 `DailyCandles`）。
> **替代关系**：真实"净利润为负 + 营收 < 1 亿" ≈ "资金持续净流出 + 股价持续下跌"，
> 即用**市场对基本面的定价结果**替代**基本面报表本身**。

| # | 真实规则 | 游戏内采用 | 换算理由 |
|---|---|---|---|
| ① | 最近年度净利润为负 **且** 营收 < 1 亿 | 连续 **5** 个交易日累计净流出 > 流通市值 **15%** **或** 20 个交易日内跌幅 > **40%** | 亏损公司在真实市场表现为持续被资金抛弃；15% 流通市值流出是实质性失血 |
| ③ | 净资产为负（或审计保留/无法表示意见） | 同上（20 日跌幅 > 40% 分支） | 净资产为负会直接反映为股价长期破位 |
| ② | 净利润**连续两年**为负 | 连续 **15** 个交易日累计净流出 > **25%** **或** 30 个交易日内跌幅 > **55%** | 比 ST 档更长窗口 + 更大比例，对应"连续两年"的严重程度升级 |
| ④ | 净资产**连续两年**为负 | 同上（30 日跌幅 > 55% 分支） | 同上 |
| ⑬ | 净利润为正 **且** 净资产为正 **且** 营收 ≥ 1 亿（或完成重大资产重组） | 连续 **5** 个交易日累计净流入 > **10%** **且** 10 个交易日内涨幅 > **15%**；**另**可"完成重大资产重组"直接摘帽（需玩家批准） | 与 ST 触发条件**严格对称**，否则会出现"触发容易、摘帽不可能" |

### 3. 状态 → 市场影响

| 影响 | 真实规则 | 游戏内实现 | 位置 |
|---|---|---|---|
| 涨跌幅 | ST / *ST **±5%**（主板 10% → 5%） | `PriceLimitRatio = 0.5`（默认 10% ⇒ ±5%） | `RiskWarningRules.PriceLimitRatio` + `MarketAsset.ClampPriceToLimit` |
| 名称 | 名称前加 `ST` / `*ST` | **快照显示名**加前缀（不改存档里的公司名） | `ExchangeSnapshotWriter` / `ExchangeStore.BuildSnapshot` |
| 流动性 | ST 换手显著低于主板 | 成交量系数 **×0.6**（整理期 ×0.8） | `MarketEngine.ApplyCityTick` 的成交量行 |
| 龙虎榜 | ST 股**仍然纳入** | 不改龙虎榜逻辑 ⇒ 默认仍在榜 | `ExchangeStore.SettleLeaderboard`（未改） |
| 整理期 | 30 个交易日；前 5 日无涨跌幅限制、之后 ±10% | **10** 个交易日；前 **2** 日无限制、之后 ±10% | `RiskWarningRules.DelistingPeriodDays / DelistingNoLimitDays` |
| 整理期交易 | 只能卖出 | 拒绝新开仓、**放行平仓** | `ExchangeStore.PlaceOrder` 闸门 1c |
| 终止上市 | 摘牌 | `Delisted = true`：价格冻结 / 成交量 0 / 不进指数 / 不进龙虎榜 / 不可开仓 | 沿用既有 `Delisted` 机制（未改实现） |
| 指数 | 退市后调出成分 | 沿用既有过滤（`asset.Delisted`） | `MarketEngine.ComputeMarketIndex`（未改） |

### 4. 市民情绪联动

| 事件 | panic 冲击 | herd 冲击 | 持续效果 |
|---|---|---|---|
| 实施 ST | **+0.35** | **−0.10**（折价抛压） | 目标权重 ×(1 − 0.5) = **×0.5** |
| 实施 *ST | **+0.60** | **−0.25** | 目标权重 ×(1 − 0.7) = **×0.3** |
| 强制退市 | **+1.00**（顶格） | **−0.75**（市民强制减持 / 出逃） | 整理期内继续按风险状态削减 |
| 摘帽 | 清零 | **+0.30** | 权重恢复 |
| 重组上市 | 清零 | **+0.60**（重组预期） | 权重恢复 |

- **衰减**：与既有恐慌记忆**同一条** `MarketEngine.kPanicMemoryDecay = 0.88`（每 tick），不另造衰减机制。
- **不外溢（结构性保证，不是靠调参）**：
  - 每标的的 `RiskPanicImpulse` / `RiskHerdImpulse` 只被 `EffectivePanicOf` / `HerdOf` 消费（影响该标的市民目标权重）；
  - 全市场聚合 `ComputePanicMarket` / `ComputeHerdMarket` 只用 **`PanicOfBase` / `HerdOfEventImpact`**（不含风险冲击）⇒ 单只票被 ST **不会**抬高 `panicMarket`，也就不会经 cityMood 传导到其它股票。
  - 唯一的例外：**玩家手动强制退市且该标的市值占全市场 > 5%** ⇒ 给全市场一个轻微外溢 panic（上限 0.12）。

---

## 三、阈值常量（**全部集中**在 `RiskWarningThresholds`）

| 常量 | 值 | 含义 |
|---|---|---|
| `ParValuePrice` / `ParValueDays` | 1 元 / 10 日 | 面值退市 |
| `MarketCapFloor` / `MarketCapDays` | 5,000 万元 / 15 日 | 市值退市 |
| `VolumeFloorShares` / `VolumeDays` | 60,000 股（每拍平均）/ 30 日 | 成交量退市 |
| `StOutflowDays` / `StOutflowRatio` | 5 日 / 15% | ST·资金净流出 |
| `StDrawdownDays` / `StDrawdownRatio` | 20 日 / 40% | ST·股价跌幅 |
| `StarStOutflowDays` / `StarStOutflowRatio` | 15 日 / 25% | *ST·资金净流出 |
| `StarStDrawdownDays` / `StarStDrawdownRatio` | 30 日 / 55% | *ST·股价跌幅 |
| `RemoveWarningInflowDays` / `RemoveWarningInflowRatio` | 5 日 / 10% | 摘帽·净流入 |
| `RemoveWarningRallyDays` / `RemoveWarningRallyRatio` | 10 日 / 15% | 摘帽·涨幅 |
| `DelistingPeriodDays` / `DelistingNoLimitDays` | 10 日 / 2 日 | 整理期长度 / 无限制日数 |
| `WarningPriceLimitRatio` | 0.5 | ST/*ST 涨跌幅倍率 |
| `WarningVolumeFactor` | 0.6 | ST/*ST 成交量系数 |
| `StWeightCut` / `StarStWeightCut` | 0.5 / 0.7 | 持续持有意愿削减 |
| `PlayerDelistSpilloverMarketCapShare` | 5% | 外溢门槛 |

---

## 四、已知未做 / 简化之处（如实）

1. **没有财报系统** ⇒ 财务类指标（净利/净资产/审计意见）全部用"资金流 + 价格"替代（见第二节）。
2. **"连续两年"用 15/30 个交易日的窗口替代**，不是真的两个游戏年（一个游戏年只有 12 天，两年=24 天与 30 日窗口量级不同，但更贴近"连续多期恶化"的语义）。
3. **成交量退市口径改为"每拍平均"**，不是"日累计"（原因见第二节 ⑦）。
4. **强制减持不是逐笔强制卖单**：本模组的市民持仓是聚合模拟（权重驱动），"出逃"通过 `herd −0.75` 压低目标权重、由 `DistributeCitizenHoldings` 在随后数拍真实卖出实现。
5. **摘帽的非强制路径无法在单测里端到端构造**（需要连续 10 日上涨 + 5 日净流入），因此：
   - 条件判定（`CanRemoveWarning`）在**纯规则层**用精确序列断言（含正反例）；
   - 端到端只覆盖"不满足 ⇒ 被拒"（⑭）与"强制摘帽（等价于完成重大资产重组）⇒ 成功"（⑬⑮）。
6. **整理期仍留在指数成分里**（真实规则会调出）；终止上市后才退出成分。
7. **资金流 / 成交量历史不进存档**（与 `MarketEngine` 的 panic 记忆同口径）：读档后约 5～30 个游戏日自然重建。风险状态本身、整理期进度、执行日志**都进存档**。
8. **并购退市不进入本状态机**：`ApproveMerger` 继续只置 `Delisted`，其 `RiskState` 保持 `Normal`；本状态机的每日结算显式跳过这类标的（`Delisted && RiskState == Normal`）。
9. **整理期内封单**：`NoPriceLimit` 只作用于涨跌停夹价与下单闸门，封单逻辑仍读市场默认幅度（极端边缘情况，未单独处理）。
10. **ST 后不自动取消**：进入 ST/*ST 后，即使资金流转正也**不会**自动摘帽（真实规则同样要交易所批准）。

---

## 五、自验命令

```bat
build-csharp.cmd                                         :: 0 警告 0 错误
build-all.cmd                                            :: 0 error（含 UI + 快照契约）
subprojects\ExchangeExtension\build-all.cmd               :: 0 error
tests\run-domain-tests.cmd                               :: exit 0（5976 条）
tools\verify-snapshot.cmd                                :: PASS（328 键，原 319）
ui\tools\check-cohtml.cmd                                :: PASS
subprojects\ExchangeExtension\tools\check-cohtml.cmd      :: PASS

tests\run-risk-probe.cmd 20                              :: 阈值量级探针（实测数字的来源）
```
