# 模组功能地图（FEATURE-MAP）

> 2026-11-06 建立。**新玩法开工前必须先查这张表** —— 这次四条玩法里三处撞车
> （可卖量实现、「举牌」术语、资本动作体系），都是因为没先看现有代码。
> 维护规则：新增/改名一个 Domain 文件，同一次提交里必须更新本表。

## 一、唯一实现清单（这些**不许再造第二份**）

| 概念 | 唯一实现 | 说明 |
|---|---|---|
| 5% 持股锁定 / 可卖量 / 拒绝文案 | `BlockHolderLockRules` | `SellableShares` / `ClampToUnlocked`（四个卖出入口共用收口）/ `LockedSellReason`（文案不许另写） |
| 公司行动（增发/回购/频率闸） | `CapitalActionRules` | 任何「否决公司行动」的玩法都要引用它的行动记录 id |
| 机构持仓与机构侧锁定 | `InstitutionEntityRules` | 每家 × 每标的，自带 `BlockHolderLockUntilDay` |
| 玩家持股聚合 | `ShareSupplyRules.PlayerHeldShares` | 别再自己遍历 Positions |
| 解锁/进度门 | `StockExchangeProgression` + `UnlockRules` | 新玩法的「达到 X 才能玩」挂这里 |
| 涨跌幅例外 | `PriceLimitRules` + `MarketAsset.NoPriceLimit` | 上市初期/ST 共用同一机制 |
| 事件冲击与衰减 | `MarketEventRules` + `MarketEngine.NoteRiskShock` | 不新造冲击系统 |
| 股份上限 | `ShareSupplyRules` | 总股本硬约束 |
| 存档版本 | `ExchangeStore.kSchemaVersion` + `ExchangePersistence.kCurrentSchemaVersion` | 两处都要改；只增字段不必升版本 |
| 基金经理 / 基金净值 | `FundRules` | 只持现金；禁止第二套 ShareSupply 或第二套市民资金池；外部资金只走 `SettleCitizenTradeNotional` |

## 二、术语纪律（同词不同义是这次最大的坑）

| 词 | 模组内指定含义 | 不许用来说 |
|---|---|---|
| **举牌** | 持股 ≥5% ⇒ **自动**锁 10 天不许卖（被动惩罚，`BlockHolderLockRules`） | ❌「举牌进董事会」——那是 `DirectorSeatRules` 的主动入董 |
| **席位 / seat** | 龙虎榜席位（`LeaderboardSeat`） | ❌ 董事席位请写「董事席位 / DirectorSeat」 |
| **分批** | IPO 分批解禁 / 结算分批 | ❌ 卖单拆单请写「分批出货 / SellPlan」 |
| **大宗** | 限售股解禁的**供给冲击**（`ReleaseHerdMajor`） | ❌ 玩家接大单请写「大宗折价接单 / BlockTrade」 |
| **否决** | 「是否采纳游戏名」的三条否决（`ListedCompanyLink`） | ❌ 董事否决权请写「董事否决 / DirectorSeat.Veto」 |

## 三、全部 Domain 规则文件（48 个）

| 文件 | 职责 |
|---|---|
| `AbnormalMoveRules.cs` | 异动监管：涨跌幅/换手/连续异动触发警示与严重度分级（含 SevereLockDays） |
| `AuctionBook.cs` | 集合竞价订单簿容器（挂单/撤单/撮合数据结构） |
| `AuctionRules.cs` | 集合竞价的阶段机（窗口/截止/撮合分钟）与撤单、隔夜挂单意图（Open/Close） |
| `BlockHolderLockRules.cs` | **唯一**的 5% 持股锁定实现：SellableShares / ClampToUnlocked / LockedSellReason（四个卖出入口共用收口） |
| `BlockTradeRules.cs` | 玩法C 大宗折价接单：折价按 20 日换手插值、拒绝凭空生股、配额向下取整（锁定时复用机构持仓字段） |
| `BoardAccessRules.cs` | 板块**准入**：科创/创业板资产门槛与整手规则（注意：与董事席位无关） |
| `CapitalActionRules.cs` | 公司行动**唯一**体系：增发 Offering / 回购 Buyback + 频率闸 + 折价 + 锁定（否决权必须引用它的行动记录） |
| `CitizenCashRules.cs` | 市民现金收支与日结净流入（CitizenCashView.DailyNet） |
| `CitizenLoanApproval.cs` | 市民贷款审批规则 |
| `CitizenLoanBook.cs` | 市民贷款账本（逐笔） |
| `CitizenLoanRules.cs` | 市民贷款规则（额度/利率/违约） |
| `CitizenTiers.cs` | 市民分层：散户/大户/机构三桶门槛（kAffluentThreshold 等） |
| `CityBankRules.cs` | 城市银行（存款/贷款主体） |
| `CityBondRules.cs` | 城投债：票息基数/信用溢价/期限/发行额度/自动发行（可转债的债底口径必须对齐这里） |
| `ConvertibleBondRules.cs` | 可转债（E）：票息=城投×0.6、期限 1825（不共用城投 settings）、转股价=20日均价×(1+稳定溢价5~15%)、强赎105%/回售103%（防套利）、转股零头退现金 |
| `DipRules.cs` | 玩法D 指数定投：5 日一期、现金不足跳过不透支、摊薄均价；v2 全市场模式按**指数同一套权重**买入全部可买成分股（整手向下取整，不足一手跳过） |
| `DirectorSeatRules.cs` | 玩法A 董事**席位**（主动入董）：5% 可占席、一票否决 1 次/30 日、**不给分红定价权**。与 BlockHolderLockRules 的被动锁是两套状态机 |
| `DividendRules.cs` | 分红/除权：股息率锚在标的（FNV-1a 3%~6%/年）、30 日一派、除权同步降价 |
| `FundRules.cs` | 基金经理（轻量版）：只持现金的模拟基金、四策略篮子、NAV/费用/外部流/清盘纯规则 |
| `EarningsRules.cs` | 财报：业绩指引与估值锚（earningsGuidance / earningsFairValueFactor / earningsPe） |
| `ExchangeStore.cs` | 引擎状态总仓 + 日结（814KB，改动前必读） |
| `FuturesIndexRules.cs` | 指数期货合约规则 |
| `InstitutionEntityRules.cs` | 机构实体化：8 家机构 × 逐标的持仓（**自带 BlockHolderLockUntilDay**，锁定唯一真值来源之一） |
| `IpoRules.cs` | 打新：1000 股/签、超购倍数、WinRate=100÷超购（结算与界面同源） |
| `LeaderboardRules.cs` | 龙虎榜：LeaderboardSeat 席位与上榜口径 |
| `LeverageMarginRules.cs` | 两融：保证金/强平/融资日结计息/杠杆夹取 |
| `ListedCompanyLink.cs` | 上市主体与游戏内公司名联动（含 是否采纳游戏名 的三条否决） |
| `ListingRules.cs` | 新股上市：前 5 日无涨跌幅 + 限售解禁（ReleaseHerdMajor=-0.12 供给冲击） |
| `MarketEngine.cs` | 行情引擎（387KB）：每拍撮合/冲击回归/事件/资金池 |
| `MarketEventRules.cs` | 事件冲击：放大成交量、冲击衰减 |
| `MarketHaltRules.cs` | 停牌规则 |
| `MergerArbitrageRules.cs` | 并购套利（只读那一半）：成交概率=基准55%±溢价±规模−拖延+稳定扰动，夹[15%,90%]，永不到1；报价=期望值×(1−8%) |
| `MergerRules.cs` | 并购：提案/溢价/成交判定 |
| `ModDiagnostics.cs` | 诊断输出 |
| `Models.cs` | 共享数据模型（Position/ExchangeStateData/MarketAsset 等） |
| `MoneyChunking.cs` | 大额资金分块（防浮点/防溢出） |
| `OptionRules.cs` | 期权：定价/买开卖平/到期交割/60 行链（**UI 入口暂下线**：源码、存档与快照数据保留；恢复时在 `ExchangeApp.tsx` 重新挂载 `OptionChainPanel` 并补回 `options` 页签） |
| `PolicyImpactRules.cs` | 政策冲击 |
| `PriceLimitRules.cs` | 涨跌幅限制（ST/主板/成长板/上市初期例外） |
| `RiskWarningRules.cs` | 风险警示：资金流比、连续亏损、退市整理 |
| `SealedOrderBook.cs` | 涨跌停封单（SealedOrderRules）：排不上队的量的每日撮合比例 |
| `SellPlanRules.cs` | 玩法B 分批出货：只做**节奏**（每日上限/滚存/清仓天数），可卖基数必须由 BlockHolderLockRules 提供 |
| `SettlementRules.cs` | 结算：日结/交割/资金与股份过户 |
| `ShareSupplyRules.cs` | 股份供给：PlayerHeldShares + 总股本硬约束（可买量上限） |
| `StockExchangeProgression.cs` | 交易所五级进程 + UnlockRules 解锁条件（进度门的唯一实现） |
| `TradingEngine.cs` | 下单/成交引擎 |
| `TradingSessionRules.cs` | 交易时段 |
| `WalletLedger.cs` | 钱包流水账 |

## 四、本次四条玩法的落点（避免再次重复）

| 玩法 | 新文件 | 复用什么（不许重写） |
|---|---|---|
| A 董事席位 | `DirectorSeatRules` | 5% 门槛语义参考 BlockHolderLock 但状态机独立；否决引用 CapitalActionRules 的行动记录 |
| B 分批出货 | `SellPlanRules` | **可卖量必须调 BlockHolderLockRules.SellableShares**；只做节奏 |
| C 大宗折价接单 | `BlockTradeRules` | 机构持仓与锁定取 InstitutionEntityRules |
| D 指数定投 | `DipRules` | 成交走现有撮合，不新增流动性 |
| E 可转债 | 仅设计文档 | 债底口径必须对齐 CityBondRules；转股守恒不得凭空价值 |
| F 基金经理（轻量版） | `FundRules` | 只持现金、不建第二套股份账本；外部资金走 SettleCitizenTradeNotional |


## 五、大宗接单（C）的口径 A：机构超配驱动（2026-11-06 用户拍板）

**为什么不用「当日机构减持量」**：机构是逐 tick 交易的，`MarketEngine` 里没有这个记录；
要拿到它必须自己存「日初持仓快照」再比对，而机构持仓的唯一真值是 `InstitutionHoldingData.Shares`，
再造一份快照就是第二套状态（本项目刚清理完三处重复，不再制造第四处）。

**改成集中度上限驱动**（现实里真实存在的减持动机）：
- 超配 = 机构在某标的的合计持仓 − 总股本 × 8%（`BlockTradeRules.kConcentrationCapPercent`）
- 超配部分的 30%（`kExcessOfferRatio`）挂成大宗，不足 1000 股不挂
- 日结只**挂单不动持仓**；玩家点接单时才发生四条守恒同时成立：
  机构持仓减 → 玩家持仓增 → 玩家现金减 → 机构现金增（同量同额）

**唯一写入口**：`MarketEngine.TakeInstitutionShares(asset, shares, price)`。
机构持仓是私有状态，外部只有读接口 `InstitutionHeldShares`；任何直接改持仓的写法都会绕开守恒，
所以扣减与机构现金入账必须走这个方法（按各家持仓比例扣减，返回实际扣减股数）。
