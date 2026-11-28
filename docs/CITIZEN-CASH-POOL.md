# 市民 / 机构真实资金池（改造 A）—— 规则表与接入点

> 版本 **0.6.6**（本轮不改版本号）。本文件只记录**已落地**的口径，避免与代码漂移。
> 代码位置的单一事实来源：`src/Domain/CitizenCashRules.cs`（纯规则）+
> `src/Domain/MarketEngine.cs`（唯一的买入/卖出收口）。
>
> **0.6.6 变更**：资金池规模由「人口 × 收入」改为**按可交易自由流通市值标定**
> （目标池 = 流通市值 × 80%，每日补足缺口 8%）。修复玩家反馈的
> 「市民/机构资金池资金过少，对市场没有太多影响」。详见 §2.1、§2.2、§6.5。
>
> ⚠️ **§2.2 是必读**：本轮只放开了「买得起」（现金侧），**没有**放开「买多少」（需求侧
> `CitizenHoldingsValue` 仍按人口估算）。两侧不匹配时池子会长期闲置，参数标定的效果
> 无法体现在成交上。

## 1. 缺陷（改造前）

市民买卖只是把「目标持仓市值」写进 `MarketAsset.CitizenHoldingValue`：

```csharp
asset.CitizenHoldingValue += (target - asset.CitizenHoldingValue) * kCitizenHoldingAdapt;
```

**不扣现金、卖出也不产生现金** ⇒ 任何 tick 都算不出一条能逐项核对的资金流水；
市民可以"无上限买"，这也是历史上「市民持仓超过总股本」的深层原因
（`ShareSupplyRules` 只是在事后夹目标值，钱仍然凭空出现）。

## 2. 规则表

| 项 | 口径 | 常量 | 频率 |
|---|---|---|---|
| 工资性收入 | 基准 × 人口 × 就业率 | `kIncomePerCitizenDay = 8`（货币/人/日） | 每游戏日 |
| 财产性收入 | 家庭财富 × 日收益率 | `kWealthYieldPerDay = 0.0004`（万分之四/日 ≈ 年化 14.6%） | 每游戏日 |
| 就业率 | 1 − clamp(失业率, 0, 1) | — | 每游戏日 |
| 波动系数 | 1 ± 18%，按 (游戏日, salt) **确定性**伪随机 | `kIncomeVolatility = 0.18` | 每游戏日 |
| 财政系数 | 1 + 0.25 × clamp((收入−支出)/max(1000,支出), −1, 1) | `kFiscalInfluence = 0.25` | 每游戏日 |
| 支出比例 | 散户 55% / 大户 35% / 机构 25%（**散户最高**） | `kExpenseRatioRetail/Affluent/Institution` | 每游戏日 |
| 净流入 | 收入 − 支出，按三桶权重进桶现金 | — | 每游戏日 |
| **资金池目标** | **可交易自由流通市值 × 80%**（仅股票，期货不计入；已退市 / 非有限值剔除） | `kPoolTargetRatioOfFloat = 0.80` | 每游戏日重算 |
| **每日补足** | **缺口 × 8%**，封顶目标池 × 50%；池子达标即返回 0 | `kDailyReplenishRate = 0.08`、`kMaxDailyReplenishRatio = 0.50` | 每游戏日 |
| 首次注资 | **目标池 × 55%**（存量储蓄搬家，不是新收入，故不扣消费/生活成本） | `kSeedRatioOfTarget = 0.55` | 仅首次结算 |
| 结算周期 | 每游戏日 1 次（同一天重复 tick **不重复结算**） | `kSettleIntervalDays = 1` | — |
| 买入 | 现金不足 ⇒ **缩量到可负担**（`现金 ÷ (1+费率)`），不超支、不拒单 | 费率 = `ExchangeStore.CitizenFeePercent`（0–2%） | 每 tick |
| 卖出 | 现金 += 成交额 × (1 − 费率) | 同上 | 每 tick |
| 守恒 | Δ现金 == 卖出所得 − 买入支出 − 手续费 + 收入 − 支出 | 容差 `1e-6 + 1e-9×规模` | 每 tick（末尾核对） |

### 2.1 资金池规模标定（0.6.6）

**为什么必须按市值标定**：原先只有「人口 × 8」这一条收入式，城市即便 10 万人，
每日净流入也只有几十万（占流通市值 0.0070%/日，与改前实测吻合），
而全市场自由流通市值在十亿量级 ⇒ 市民买不动任何东西。这是「资金过少、对市场无影响」的根因。

**口径**（`MarketEngine.FreeFloatCapitalization()`）：

```
自由流通市值 = Σ（股票现价 × 自由流通股本）      ← 期货不计入；已退市、非有限值跳过
目标池       = 自由流通市值 × 0.80
首次注资     = 目标池 × 0.55
每日补足额   = min（max(0, 目标池 − 当前池) × 0.08 ,  目标池 × 0.50）
```

注入与收入共用同一套三桶权重（`NormalizeWeights`），但注资**不扣**消费/生活成本 ——
它是存量储蓄搬家，不是新收入。

**80% 的含义**：市民手里的存量可投资金与流通盘**同量级（略小于盘子）**，
于是「市民的集体行为」能推动价格，但**不能**单方面控盘（散户永远比流通盘小）。

**复核数据**（14 只内置股票，自由流通市值合计 5.04e9）：

| 量 | 值 | 说明 |
|---|---|---|
| 目标池（80%） | 40.32 亿 | 首日即到位 55% = 22.18 亿（占流通市值 44%） |
| 冷启动首日补足额 | 1.45 亿 | = 流通市值 1.81%，**仅占当日成交额的 0.85%**（约 2.4 个游戏分钟的成交量），不会造成首日价格失控 |
| 收敛到 95% 目标 | 26.4 游戏日 | ≈ 2.2 游戏年（1 游戏年 = 12 游戏日） |
| 单只标的买到涨停所需（持续口径） | 占该股市值 5.72% | 全部 14 只合计 2.88 亿/日，占池子 7.2% |

> 复核明细与参数网格（目标比例 40/60/80/100/150% × 补足率 2/5/8/15%）：
> `_shared/artifacts/资金池标定复核-20261104-0254.xlsx`（6 个工作表，含口径出处）
>
> ⚠️ 上表「单只标的买到涨停所需」是按**持续口径**（每日补足、逐拍复利）算的，
> 前提是需求侧真的每天花掉这笔钱。现行代码不满足该前提 —— 见 §2.2。
> 需求侧约束的量化补充：`_shared/artifacts/资金池标定复核-需求侧约束-*.xlsx`（3 个工作表）

### 2.2 需求侧约束（资金池只解决「买得起」，不解决「买多少」）

> 补充复核：`_shared/artifacts/资金池标定复核-需求侧约束-*.xlsx`（3 个工作表）

资金池决定的是**现金上限**。实际买入量由 `DistributeCitizenHoldings` 里的目标值决定：

```
target = CitizenFlowSummary.CitizenHoldingsValue × (该标的归一权重)
citizenValueDelta = (target − 现有持仓) × 0.18      ← 目标达成后 delta → 0
```

而 `CitizenHoldingsValue` 来自 `CitizenFinanceRuntimeSystem`：

```
holdings = tradingVolume × 6
tradingVolume = 人口 × 参与率 × 人均日容量
人均日容量 = max(40, 人均财富 × 0.0015 + 60) × 参与率
```

**这条链路本轮没有改动**，它仍与人口挂钩、与流通市值无关。10 万人口、人均财富 1 万的典型城市：

| 量 | 值 | 相对自由流通市值 |
|---|---|---|
| 日成交量 | 1.875e6 | — |
| 持仓目标（×6） | 1.125e7 | **0.22%** |
| 目标池（80%） | 4.03e9 | 80% |
| 池 / 持仓目标 | **358 倍** | — |
| 池子闲置比例 | **99.7%** | — |

后果：市民买满 1.1e7 后 `delta → 0` 就不再买，日补足继续把现金补到 40.32 亿然后永久闲置。
把目标比例从 40% 调到 150%，只改变闲置现金的多少，**不改变市民的买入总额**。

⇒ 因此：

- **参数标定只有在需求侧同步抬高后才有意义。** 建议把 `CitizenHoldingsValue` 也按
  `kCitizenFloatShare × 自由流通市值` 标定（真实市场散户约占自由流通市值 20%~30%，
  游戏内建议 0.25~0.35，与 80% 池子组合后现金/持仓 ≈ 2~3 倍）。
- **在需求侧修好之前，不要在文档/发布说明里承诺「市民成为稳定买方」。** 实际效果是
  「池子很大、几乎不动」，与玩家预期的「资金过少」修复不一致。
- 现行需求侧下，单票日买入仅占该股日成交额 **0.26%**（一次性冲击 0.39%）；
  需求放开后为 **7.4%**（一次性冲击 2.1%）—— **相差约 28 倍**。

## 3. 接入点（谁调谁）

```
ExchangeStore.ApplyCityTick(metrics, options)
  ├─ 推 s_Market.CitizenFeePercent = s_Options.CitizenFeePercent     ← 只消费费率，不改手续费实现
  ├─ 推 s_Market.CitizenCashEnabled = s_Options.CitizenCashEnabled   ← 运行时由 Setting.BuildOptions() 置真
  └─ MarketEngine.ApplyCityTick(metrics)
       ├─ 拍前：流水清零 + 记 m_CashAtTickStart
       ├─ SettleCitizenCash(metrics, newDay)   ← 日结算（含首次注资 / 每日补足），**必须早于分配持仓**
       │    └─ FreeFloatCapitalization() → PoolTarget() → SeedAmount() / Replenish()
       ├─ …价格 / 指数…
       ├─ DistributeCitizenHoldings()
       │    └─ target（截面见下）→ citizenValueDelta = (target − 现值) × 0.18
       │         └─ if (m_CashEngaged) ApplyCitizenCashGate(asset, delta)   ← 唯一收口
       └─ VerifyCitizenCashConservation()      ← 守恒断言（记录漂移，不抛异常）
```

`target` 的既有截面（**顺序未变**，资金池只作用在最后一步）：

1. 外部市民流 `CitizenFlowSummary.CitizenHoldingsValue` → 按 `EligibleCitizenWeight`
   （深度 × 成交量 × 恐慌 × 从众 × 风险 × 异动规避 × 板块准入）归一分配；
2. 分桶路径（触发 5% 锁定 / 异动锁定 / 复牌抛盘 / 板块准入时）：
   `AbnormalMoveLockRules.SplitTargets` + `BoardAccessRules.FilterTierTargets`；
3. `ShareSupplyRules.MaxCitizenShares`（总股本硬约束）；
4. **（本轮新增）现金闸门 → 18% 逼近 → 写 `CitizenHoldingValue`**。

## 4. 快照（**387 键**，本轮 +13）

| 键 | 含义 |
|---|---|
| `citizenCashRetail` / `citizenCashAffluent` / `citizenCashInstitution` | 三桶现金 |
| `citizenCashTotal` | 现金合计 |
| `citizenAssetsRetail` / `citizenAssetsAffluent` / `citizenAssetsInstitution` | 三桶总资产 = 现金 + 持仓 |
| `citizenAssetsTotal` | 总资产合计 |
| `citizenDailyIncome` / `citizenDailyExpense` / `citizenDailyNetInflow` | 最近一次日结算流水 |
| `citizenFeePaidTotal` | 市民交易累计手续费（只记账，**不**入城市金库） |
| `citizenCashEngaged` | 资金池是否启用（false ⇒ 界面整组隐藏，不把"未启用"显示成 0） |

持仓市值沿用既有 `citizenHoldingsValue*` 四键（不重复下发）。

加键同步三处：`src/UI/ExchangeSnapshotWriter.cs`、`tools/verify-snapshot.ps1`、`ui/src/exchange/types.ts`。

## 5. 断言（`tests/DomainSmokeTests.cs::TestCitizenCashPool`，46 条）

| 编号 | 断言 |
|---|---|
| A① | 现金不足 ⇒ 买入**缩量到恰好可负担**（实测 2,189,472.8567 = 2,190,567.5931 ÷ 1.0005），现金不为负 |
| A② | 卖出 ⇒ 现金逐位增加 成交额 ×(1−费率)（实测 394,105.1142 → +393,908.0616） |
| A③ | Δ现金 == 卖出 − 买入 − 手续费 + 收入 − 支出（漂移 = 0）；收入由人口 / 就业 / 财富 / 波动驱动 |
| A④ | 三桶互不挪用（权重 0 的桶现金**一分不动**；任何桶现金不为负） |
| A⑤ | 存档往返后三桶现金 / 累计手续费 / 持仓市值 / 总资产逐位保留，`Engaged` 仍为真 |
| A⑭ | 未启用（未注资）⇒ 现金恒 0、`citizenCashEngaged = false`，旧行为逐位一致 |

## 6. 如实的简化 / 边界

1. **手续费去向**：资金池按费率扣掉的这部分钱目前是**沉没项**（`citizenFeePaidTotal` 只累计、不给任何一方）。
   把它结算进城市金库属于「手续费实现」，本轮**明确不动**（另一条线）。
2. **外部服务费是另一笔**：`CitizenFinanceRuntimeSystem` 按自己估算的成交量向市民收服务费
   （`serviceFees = tradingVolume × 费率`），与本资金池按**真实成交**扣的手续费是两套估算，
   可能对不起来。本轮不合并（会动手续费与 CI 桥）。
3. **桶间换手不收费**：成长板把散户份额转给机构这类"同一笔市民资金的内部转移"不额外收费，
   逐桶现金只在**净敞口变化**时收付；资金池总守恒不受影响。
4. **未启用即旧行为**：`CitizenCashEnabled` 默认 false（领域单测 / 旧存档走旧路径逐位一致），
   运行时由 `Setting.BuildOptions()` / `FinanceExchangeRuntimeSystem` 置真 —— 这是**系统模拟**，
   界面上没有、也不应该有开关按钮。

5. **`kSeedDays = 30` 已成死代码**（0.6.6）：
   首次注资改由 `kSeedRatioOfTarget = 0.55` 决定后，`kSeedDays` 仍留在
   `CitizenCashRules.cs:245` 但**无任何引用**。保留它会让人误以为首注还按天数算 ——
   建议在下一个改动窗口删除（本轮只改文档、不动代码）。

6. **池子会随股价上涨而变大**：目标池 = 现价 × 自由流通股本 × 80%，
   股价涨 ⇒ 目标池涨 ⇒ 需要更多补足资金。这是设计上的自限机制：
   股价越高、市民越难继续推动（冲击深度取 `max(名义深度, 市值×0.02)`），
   但同时补足压力也越大。极端行情（连续涨停）下补足量会显著抬升，属预期行为。

7. **期货不参与标定**：`FreeFloatCapitalization()` 只累加 `AssetKind.Stock`。
   期货有杠杆（`Multiplier` / `MarginRate`），名义额口径不同，不并入池子分母。

8. **稳态水位远低于目标池**（容易被误读成"没生效"）：补足只补缺口，钱花掉就补回来，
   自洽稳态为 `池 ≈ 目标 × rate ÷ (1 + rate)` —— 80% / 8% 时只有目标的 **7.4%**（约 3 亿）。
   界面上 `citizenCashTotal` 长期停在几亿、而不是 40 亿，属预期行为。
9. **需求侧未同步**：见 §2.2。池子是「买得起」的上限，不是「会买多少」；
   在 `CitizenHoldingsValue` 仍按人口估算时，池子会在一次性买满持仓目标后停止消耗。
