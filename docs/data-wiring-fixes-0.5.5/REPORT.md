# 数据接入审计 0.5.5 · P1 断链修复报告（R1 / R3 / R7 + R4 / R2）

> 版本号 **0.5.5 未改**。本报告只覆盖审计 §5 风险清单里的 3 个 P1 + 2 个 P2，
> 不做大面积重构：**未删除任何快照键**、未改布局几何/配色、未碰 ST/退市、异动规则、
> 新股限售、5% 限售实现、手续费实现、封单、增发/回购规则、手数规则、期货 ±30%。

## 0. 一句话结论

| 项 | 状态 | 根因（确认过，不是猜） | 落点 |
| --- | --- | --- | --- |
| **R1** 两套熔断互不相通 | ✅ 已修 | 附加模组只读自己的 `regulator.circuitBroken`，主模组 `marketHalted` 无消费者 | `src\Domain\MarketHaltRules.cs`（新）、`src\ExchangeExtension\{Game,Domain,UI}`、扩展 `types.ts` + `RegulationTab.tsx`、主面板加一行熔断提示 |
| **R3** 并购换股不同步市民持股 | ✅ 已修 | `ApproveMerger` 只写 `CitizenHoldingQuantity`；`MarketEngine` 每拍用 `CitizenHoldingValue` 反推 ⇒ 换股被抹掉 | `src\Domain\ExchangeStore.cs::ApproveMerger`（四字段同步 + 冻结夹取 + 按合并后新价计值） |
| **R7** 资金池 13 键"写出去看不见" | ✅ 已有消费端 + 本轮补主面板 | 扩展面板 `CitizenTierCard` 在 01:45 后已读主模组快照并渲染现金/总资产（审计基于冻结快照漏了）；主面板仍为 0 消费者 | 主面板账户页签加一行（`ExchangeApp.tsx`，`citizenCashEngaged === true` 为开关）；截图见 `docs\data-wiring-fixes-0.5.5\` |
| **R4** 两条路径缺恒等式断言 | ✅ 已补 | 恒等式只覆盖回购；重组/并购/30 日性质无断言 | `tests\DomainSmokeTests.cs`：`TestMergerShareSync` / `TestRestructuringShareIdentity` + `AssertShareIdentity` / `AssertShareIdentityOverDays` |
| **R2** 夜盘 6 键没接 UI | ✅ 已接（最低成本） | `nightSession` 已下发但界面无说明 | 主面板账户页签「市场状态」加一行「夜盘（仅期货可交易）」，复用 `statusText`，无新样式类 |

## 1. R1：两套熔断（P1）

**根因确认**
* 主模组：`ExchangeStore.s_MarketHalted` → 拦截所有下单（`ExchangeStore.cs` 的 `PlaceOrder` 前置检查），以快照 `marketHalted` / `haltReason` 下发。
* 附加模组：`ExtensionRuntimeSystem.DispatchMarketHalt` 把 `RegulationEngine.CircuitBroken` 下发给主模组；**面板只读** `regulator.circuitBroken`。
* ⇒ 主模组熔断（尤其是玩家/别线手动 `SetMarketHalted`）时，扩展面板显示"正常"；主面板则完全没有熔断行。

**改动（方案 A：显示层互读，不合并判决权）**
1. `src\Domain\MarketHaltRules.cs`（新，纯函数）：`IsHaltedForDisplay(main, regulator) = main || regulator` —— 唯一展示口径，可单测。
2. `src\ExchangeExtension\Game\ExchangeBridge.cs`：新增 `TryReadMarketHalt(out bool halted, out string reason)`（只读 `IsMarketHalted` + `MarketHaltReason`）。
3. `src\ExchangeExtension\Game\ExtensionRuntimeSystem.cs`：每 tick 在 `DispatchMarketHalt` **之后**回读主模组熔断态并 `ReportMainMarketHalt(...)`；读不到时沿用上次已知值（不假报"未熔断"）。
4. `src\ExchangeExtension\Domain\ExtensionStore.cs`：新增 `ReportMainMarketHalt`（仅在状态/原因变化时 `Revision += 1`）+ `FillRegulation` 里填 `mainMarketHalted` / `mainHaltReason` / `haltActive`。
5. `src\ExchangeExtension\Domain\RegulationSnapshot.cs` + `UI\ExtensionSnapshotWriter.cs`：`RegulatorView` 增 3 字段并写出（只加键，不删键）。
6. 扩展 UI：`types.ts` 声明 + `readSnapshot` 兜底（再按"任一为真"兜一次，旧主模组不会显示"正常"）；`RegulationTab.tsx` 熔断格显示「熔断中（主模组/监管/主模组+监管）」，横幅写明来源与各自原因。
7. 主面板：`ExchangeApp.tsx` 账户页签「市场状态」在 `marketHalted === true` 时显示「熔断中（主模组）：<原因>」。

**断言 / 证据**
* `TestMarketHaltDisplayRules`（`tests\DomainSmokeTests.cs`）：真值表 4 格（任一为真 ⇒ 熔断；都假 ⇒ 不显示）+ 数据侧（`SetMarketHalted(true,"…")` ⇒ 快照 `marketHalted=true`、`haltReason` 非空、"主模组 true + 监管 false" 判为熔断中）+ 解除后反向断言。
* 截图（真实构建产物离线渲染）：
  * `01-r1-halt-main-only.png` —— `mainMarketHalted=true`、`circuitBroken=false` ⇒ 「熔断状态：熔断中（主模组）」+ 横幅「全市场熔断中（主模组）：禁止开仓 / 主模组：人工熔断：核查 R1」。
  * `02-r1-normal.png` —— 两者都 false ⇒ 「正常」+「熔断未触发，市场正常交易」。

## 2. R3：并购换股（P1）

**根因确认**：`ExchangeStore.ApproveMerger` 原实现只有
`acquirer.CitizenHoldingQuantity += converted; target.CitizenHoldingQuantity = 0;`
而 `MarketEngine.DistributeCitizenHoldings` 每拍 `CitizenHoldingQuantity = CitizenHoldingValue / Price` 且 `CitizenHeldShares = CitizenHoldingQuantity`
⇒ 换股结果只活到下一拍：**收购方的市民股数回退、被收购方的市民持仓凭空消失**。

**改动**（`src\Domain\ExchangeStore.cs`，与"回购注销"同一口径）
* 收购方：`CitizenHeldShares / CitizenHoldingQuantity / CitizenHeldSharesPrev` 一起 `+= converted`；价格按合并市值重算之后 `CitizenHoldingValue = CitizenHeldShares × 新价`。
* 被收购方：四项逐位归零 + `ClampCitizenFrozenToHeldLocked`（否则"持仓 − 冻结"为负）。
* 未改任何判决/规则，只做字段同步；未新增/删除快照键。

**断言**（`TestMergerShareSync`）
* 逐位：收购方 `heldByCitizens == 换股前 + ConvertHolding(被收购方数量, ratio)`，且 `数量 == 份额`、`市值 == 数量 × 合并后新价`；被收购方四项逐位归零 + `Delisted`。
* **关键**：换股后跑 **3 拍**，收购方市民持股 `>= converted×0.5` 且高于换股前（旧实现会被抹回）。
* 恒等式：换股前/当拍/3 拍后各一次；随后 **30 个游戏日**逐日核对（R4 性质检查）。
* 实测：`day=1 ratio=0.337723 acquirerCitizens=29592.67 targetQty=31489.88 converted=10634.86 expected=40227.536733`，实际 `held=qty=40227.536733`（逐位一致）。

## 3. R7：市民资金池 13 键（P1）

**根因确认（与审计结论**不同**，如实说明）**
* 审计 §5-R7 说"消费端 0"。实时复核：**扩展面板的 `CitizenTierCard` 已读主模组快照并渲染现金/总资产**
  （`subprojects\ExchangeExtension\ui\src\extension\CitizenTierCard.tsx`，`citizenCashEngaged === true` 为开关；01:45 由资金池线落地，审计基于 01:42 冻结快照）。
* 主面板确实 0 消费者 —— 本轮补上。

**改动**：`ui\src\exchange\ExchangeApp.tsx` 账户页签「市场状态」加一行
`市民/机构资金池：现金 X · 持仓 Y · 总资产 Z`（取 `citizenCashTotal / citizenHoldingsValueTotal / citizenAssetsTotal`，全部 C# 下发，UI 不重算），
`citizenCashEngaged !== true` ⇒ **整行不渲染**。复用 `statusText`，无新样式类。

**截图（真实数据，离线渲染真实构建产物）**
* `03-r7-citizen-cash-card.png`：散户 现金 $824,231,772.62 / 总资产 $1,159,879,832.12；大户 $0.00 / $882,156,022.81；机构 $995,375,812.07 / $2,255,598,701.81；合计 现金 $1,819,607,584.69、总资产 $4,297,634,556.74；另有每日结算流水行。
* `04-r7-citizen-cash-card-disengaged.png`：`citizenCashEngaged=false` ⇒ 整组现金/总资产不渲染（不显示 0/0/0 假数据）。
* 数字来源：`CashProbe.exe` 用真实 `src\Domain` 跑 40 拍后打印 `cash-snapshot.json`（非手写）。

> **当前玩家是否真的能看到市民资金池？** 能看到：金融监管面板 → 监管页 →「市民与机构持仓」卡片已有现金/总资产两栏（上图）；主面板账户页签本轮新增一行（需游戏内目视，离线未截该面板）。

## 4. R4：恒等式断言（P2）

* `AssertShareIdentity(snapshot, stage)`：逐标的核对 **`R + C + P ≤ S`**（`restrictedShares + heldByCitizens + heldByPlayer <= shares`）与
  `availableShares == floor(max(0, S−R−C−P))` 同源；跳过期货、退市空壳、未反推股本（审计 §3.1 的三类例外），违规数汇总成一条断言。
* `TestMergerShareSync`：换股前 / 当拍 / 3 拍后 / **30 个游戏日逐日**。
* `TestRestructuringShareIdentity`：重组上市 `Shares × 2` 后断言
  * 股本 ×2（±1 股）；限售 / 市民 / 玩家持股**不变**（"注入资产发行新股"口径被钉死）；
  * 限售占比被稀释且 `RestrictedPercent == ListingRules.RestrictedPercent(S, R)` 逐位一致（用新注册标的的 70% ⇒ 35%）；
  * 当拍 + **30 个游戏日逐日**恒等式。

## 5. R2：夜盘（P2）

`ExchangeApp.tsx` 账户页签「市场状态」在 `nightSession === true` 时显示
`translate("FinanceExchange.UI.NightSession", "夜盘（仅期货可交易）")`；复用既有 `statusText` 行，不新增样式类、不动布局几何。

## 6. 五项验收（原文 + 本轮实测，02:16 复跑）

```
build-csharp.cmd             Build succeeded. 0 Warning(s) 0 Error(s)        exit 0
build-all.cmd                webpack compiled successfully ×3（主 UI / 市民 / 市民 UI）
                             verify-snapshot: PASS (399 keys)
                             "Built to dist\FinanceExchange / dist\CitizenFinance" exit 0
tests\run-domain-tests.cmd   Institution assertions passed: 201
                             Domain smoke tests passed: 6906                    exit 0
tools\verify-snapshot.cmd    writer keys 399 / expected keys 402 → PASS (399 keys)  exit 0
ui\tools\check-cohtml.cmd    cohtml compliance (root ui product): PASS               exit 0
（附）extension verify-contract.cmd  Contract cross-check: PASS（91 字段）            exit 0
```

* 测试基线 **6736**（本轮开始 01:53 实测）→ **6906**（02:16 实测，+170）。
  其中 `Institution assertions passed: 201` 来自并行"机构实体化"线；同期还有其它线在增删用例，
  **因此本轮新增用例的条数不单独虚报**（本轮的 3 个新用例是 `TestMarketHaltDisplayRules` /
  `TestMergerShareSync` / `TestRestructuringShareIdentity`，其中后两个各含 30 个游戏日的逐日恒等式核对）。
* 02:12–02:14 期间曾有一次 `tests` 红：失败点是 `TestBlockHolderLockEngine ④ 第 10 日仍不得卖出`
  （第 291 行）与 `InstitutionSmokeTests B①`，均为并行线在飞重写 `MarketEngine.cs` / `ExchangeStore.cs`
  的中间态（一度出现 `SettleCitizenTradeNotional` 未定义的编译错误）。**本轮新增用例（第 190/191/219 行）
  在那两个失败点之前执行且未抛异常**；并行线收尾后整套已恢复 exit 0。
* 版本号未改：`FinanceExchange.Mod.csproj` `<Version>0.5.5</Version>`、`ui\mod.json` `"version": "0.5.5"`。

## 7. 并发与冲突记录（按铁律执行）

* 每次落盘前查 mtime；`tests\DomainSmokeTests.cs`、`ExchangeSnapshotWriter.cs`、`MarketEngine.cs`、`ExchangeStore.cs`
  在我编辑期间被别线重写过多次，我**只做定向 `edit`，从不整文件覆盖**；被重写后按最新内容重读再改。
* 我唯一动过的构建配置是 `tests\run-domain-tests.cmd` 的编译清单：补 `InstitutionEntityRules.cs`（别线新增文件，
  不补则测试根本编译不过）与 `MarketHaltRules.cs`（本轮新增文件）。
* 扩展子项目副本（`subprojects\ExchangeExtension\src\`）**未同步**本轮键 —— 它是不进 `dist` 的分叉副本
  （`docs\SOURCE-DUPLICATION-NOTE.md`），因此 `subprojects\ExchangeExtension\tools\verify-contract.cmd` 仍按原 91 键 PASS。

## 8. 顺带发现（只报告，未改）

用**极端**市民流（20 亿）跑并购 30 日扫描时抓到一次 `CPA R+C+P=9,619,904.78 > S=9,600,000`（超 19,904 股）；
真实量级流（6,000 万）不复现。怀疑机构桶持仓进入了 `heldByCitizens` 但没过 `MaxCitizenShares` 夹取，
建议"机构实体化"线核查。
