using System;
using System.Collections.Generic;
using System.Globalization;

namespace FinanceExchange.Domain
{
    public static class ExchangeStore
    {
        /// <summary>
        /// 预算金额换算成日均金额时使用的每月天数。
        /// CS2 的日历一年只有 12 天（每个游戏日即预算面板的一个月），
        /// 因此预算系统的金额本身就是“每日”口径，换算系数为 1；
        /// 这里保留字段是为了兼容不同游戏版本，天数缺失时按 30 天兜底。
        /// </summary>
        public const double kBudgetDaysPerMonth = 30d;

        /// <summary>
        /// 当前存档结构版本（contract 28 v1.0）。
        /// 2 → 3：市银行（存款 / 借款 / 授信 / 累计利息）与市民贷款（待审队列 / 已放贷款明细 /
        /// 到期日 / 待处置 / 拍卖记录）**首次进存档**。旧档（&lt; 3）缺这些字段 ⇒ 按安全默认读入。
        /// </summary>
        public const int kSchemaVersion = 3;

        private static readonly object s_Lock = new object();
        private static MarketEngine s_Market = CreateMarketEngine();
        private static TradingEngine s_Trading = CreateTradingEngine(0d);

        /// <summary>
        /// 创建玩家交易引擎，并把「托底基金真实持仓」接到撮合层的共享可买池扣减上。
        /// 引擎被重建的三处（静态初始化 / 读档 / 重置）都必须走本方法，否则托底基金
        /// 买走的股份会从可买池里消失一段时间，玩家又能再买一遍（总股本被超卖）。
        /// </summary>
        private static TradingEngine CreateTradingEngine(double startingCapital)
        {
            TradingEngine engine = new TradingEngine(startingCapital);
            engine.ExternalHeldSharesProvider = BackstopHeldSharesOf;
            // H1 修复接线：欠息在平仓真实现金结清时，把这笔钱记到市民融出收益。
            // 静态字段初始化顺序保证本方法被调用时 s_Market 已初始化（见字段声明顺序）；
            // 读档 / 重置重建引擎时 s_Market 已存在。包装器内部再做一次 null / 金额防御。
            engine.AccruedInterestSettled = QueueCitizenFinanceIncomeSafe;
            return engine;
        }

        /// <summary>
        /// H1 修复：平仓结清的欠息对市民资金池入账（欠息日结时未入账，见 AccruedInterestSettled 注释）。
        /// 独立成方法而非内联 lambda：读档 / ResetAll 重建引擎时接线也要走到，方法体里的
        /// null / 非正数防御对两个接入点统一生效。
        /// </summary>
        private static void QueueCitizenFinanceIncomeSafe(double amount)
        {
            if (amount > 0d && !double.IsNaN(amount) && !double.IsInfinity(amount) && s_Market != null)
            {
                s_Market.QueueCitizenFinanceIncome(amount);
            }
        }

        /// <summary>
        /// 创建行情引擎，并把「玩家多头持仓查询」接上去（**总股本硬约束**的共享可买池）。
        ///
        /// 为什么必须在这里接线：`MarketEngine` 刻意不持有 `TradingEngine`（行情引擎会被重建，
        /// 也不该反向依赖交易引擎），而市民分配要减掉"玩家已经占用的股数"才能收敛到同一个池子，
        /// 因此只能靠这个委托回调。行情引擎被重建的三处（静态初始化 / 重置 / 读档）都必须走本方法，
        /// 否则重建之后市民分配会退化成"只减限售股"，池子又会各算各的。
        /// </summary>
        private static MarketEngine CreateMarketEngine()
        {
            MarketEngine market = new MarketEngine();
            market.PlayerHeldSharesProvider = PlayerHeldSharesOf;
            return market;
        }

        /// <summary>
        /// 共享可买池里"非市民已占用"的股数 = 玩家多头持仓 + 城市托底基金真实持仓。
        ///
        /// 为什么把托底基金并进来：总股本只有那么多，托底基金买走的股份必须同时从
        /// ① 玩家可买量、② 市民目标持仓上限中扣掉；否则同一批股份会被三方重复分配。
        /// 名字沿用 `PlayerHeldSharesProvider`（MarketEngine 的既有契约），但语义是
        /// "除市民之外已被占用的股本"。
        /// </summary>
        private static double PlayerHeldSharesOf(string assetId)
        {
            double player = s_Trading == null
                ? 0d
                : ShareSupplyRules.PlayerHeldShares(s_Trading.Positions, assetId);
            return player + BackstopHeldSharesOf(assetId);
        }

        /// <summary>城市托底基金在某标的上的真实多头持仓（股）。</summary>
        private static double BackstopHeldSharesOf(string assetId)
        {
            BackstopFundState fund = s_Backstop;
            if (fund == null || fund.Holdings == null || string.IsNullOrEmpty(assetId))
            {
                return 0d;
            }

            for (int i = 0; i < fund.Holdings.Count; i++)
            {
                BackstopHoldingState holding = fund.Holdings[i];
                if (holding != null
                    && string.Equals(holding.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return holding.Shares > 0 ? holding.Shares : 0d;
                }
            }

            return 0d;
        }
        private static CityMetrics s_Metrics = new CityMetrics();
        private static string s_CityName = "New City";
        private static string s_StatusMessage = "Waiting for city data";
        private static CitizenFlowSummary s_CitizenFlow = new CitizenFlowSummary();
        private static bool s_Paused;
        private static int s_Revision;
        private static double s_PendingWalletDelta;

        // ===== 拆账：交易所账户（钱包软上限 190 亿之外的钱，见 WalletLedger）=====
        /// <summary>交易所账户余额（long：拆账的全部意义就是它能超过游戏 200 亿上限）。</summary>
        private static long s_ExchangeReserve;
        /// <summary>累计转入交易所账户的金额（流水口径，只增不减）。</summary>
        private static long s_ExchangeTotalCredited;
        /// <summary>累计从交易所账户赎回的金额（流水口径，只增不减）。</summary>
        private static long s_ExchangeTotalRedeemed;

        // ===== 爆仓（强制平仓）统计 =====
        private static int s_LiquidationCount;
        private static double s_LiquidationNotional;
        private static double s_LiquidationLoss;
        private static int s_LastLiquidationDay = -1;
        private static string s_LastLiquidationSymbol = string.Empty;

        /// <summary>《城市：天际线》证券交易所五级进程。</summary>
        private static readonly StockExchangeProgression s_Exchange = new StockExchangeProgression();
        /// <summary>最近一次由游戏层传入的运行选项。</summary>
        private static ExchangeOptions s_Options = new ExchangeOptions();
        /// <summary>上一次结算维护费与税率加成的游戏日。</summary>
        private static int s_LastSettledDay = -1;

        /// <summary>
        /// 界面当前选中的标的。K 线数据量较大（每根蜡烛 5 个数字），
        /// 只对选中的标的输出，避免每个行情 tick 都推送全部标的的 K 线拖慢 UI。
        /// </summary>
        private static string s_SelectedAssetId;

        // ===== 金融监管执行参数（由子项目「金融监管」通过反射全量下发）=====
        /// <summary>全市场默认涨跌停幅度（比例，0.10 = ±10%，见 SetPriceLimitPercent）。&lt;= 0 表示不限制。</summary>
        private static double s_MarketPriceLimit = 0.10d;
        /// <summary>印花税率（%），买卖双向按成交名义金额收取。&lt;= 0 表示不收取。</summary>
        private static double s_StampDutyPercent;
        /// <summary>杠杆上限。&lt; 1 视为 1。下单超过时**按上限夹取**（不拒绝）。</summary>
        private static double s_LeverageCap = 20d;

        /// <summary>
        /// 股票杠杆上限（两融化，方案 A）：默认 2.8x，独立于期货的 <see cref="s_LeverageCap"/>（20x）。
        /// 两融口径的数学上限是 3.33x（1/(1−1/L) ≥ 1.3），留余量取 2.8。
        /// </summary>
        /// <summary>
        /// 两融化（方案 A）总开关。**默认关闭**：机制（上限/利息/逐仓强平）已全部就位并有单测，
        /// 但开启会改变既有行为（股票 20x 消失、1x 不再强平、健康仓不被清扫），而现有 15+ 条
        /// 旧断言写的是 20x 时代的保证金数学。开启前必须先做一次断言迁移（见 docs/LEVERAGE-MARGIN-DESIGN.md §四）。
        /// 监管调 <see cref="SetTwoMarginEnabled"/> 即可在线切换。
        /// </summary>
        private static bool s_TwoMarginEnabled = true;

        private static double s_StockLeverageCap = LeverageMarginRules.kStockLeverageCap;

        /// <summary>融资年利率（%），默认 8%，可调 0–30%。</summary>
        private static double s_FinanceRatePercent = LeverageMarginRules.kFinanceRatePercent;

        /// <summary>累计融资利息（与银行贷款利息分账，审计用）。</summary>
        private static double s_FinanceInterestPaid;

        /// <summary>今日已计利息（界面显示，按日重置）。</summary>
        private static double s_FinanceInterestToday;

        /// <summary>最近一次计息的日号（防止同一天重复计息）。</summary>
        private static int s_FinanceInterestDay = -1;

        /// <summary>
        /// 货币符号（C# 侧单一来源）。所有玩家可见的金额文案（状态栏 / 日志）都从这里取，
        /// 与界面用的符号保持一致（界面侧单一来源是 ui 的 CURRENCY_SYMBOL）。
        /// 以后换币种需要同时改这两处，且**不要在别处再写死货币字面量**。
        /// </summary>
        public const string CurrencySymbol = "$";

        /// <summary>本地上市公司登记表（companyId → 已上市的资产 id），用于 RegisterListedCompany 幂等。</summary>
        private static readonly Dictionary<string, string> s_ListedCompanies =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // ===== 扫描覆盖率（玩家裁定：停牌窗口自动适应城市规模）=====
        //
        // 游戏层每天扫描一次公司，单次有上限（CompanyScanner.kMaxPerScan）。
        // 公司数越多，扫完一轮需要的天数越长 ⇒ "连续 N 天没扫到"这个判据
        // 必须随城市规模放宽，否则大城市会被集体误停牌。
        // 这两个数由游戏层每日上报（ReportCompanyScanCoverage），**不存档**：
        // 每次扫描都会重新上报；未上报时窗口退回默认 5 天（安全）。
        private static int s_CompanyScanTotal;
        private static int s_CompanyScanCapacity;

        // ===== 全市场熔断（与个股停牌是两层独立闸门）=====
        /// <summary>是否全市场停止交易（熔断）。</summary>
        private static bool s_MarketHalted;
        /// <summary>熔断原因（供错误文案与界面显示）。</summary>
        private static string s_MarketHaltReason = string.Empty;

        public static bool IsPaused
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Paused;
                }
            }
        }

        /// <summary>
        /// 面板是否可见（由界面在挂载/卸载时上报）。
        ///
        /// 为什么要它（2026-11-14 卡顿排查）：一次快照重建要分配 ~69 KB，并把 532 个键 + 805 个蜡烛点
        /// 编组到 Cohtml。玩家**没开面板**时这些开销纯属浪费，而重建按 revision 触发、频率随游戏速度上升
        /// ⇒ 累积成 GC 峰值与主线程抖动。不可见时跳过重建，可见时补一次。
        /// </summary>
        private static bool s_PanelVisible;

        /// <summary>界面上报面板可见性（幂等；变为可见时 bump 一次 revision 以便立刻出新数据）。</summary>
        public static void SetPanelVisible(bool visible)
        {
            lock (s_Lock)
            {
                if (s_PanelVisible == visible)
                {
                    return;
                }

                s_PanelVisible = visible;
                s_Revision += 1;
            }
        }

        /// <summary>
        /// **外部消费者**是否正在展示主模组快照（附加模组 ExchangeExtension 的「金融监管」面板）。
        ///
        /// 事故（2026-11-29 玩家报「并购审批点击审批后无反应」）：并购页签读的是**主模组快照**，
        /// 而主快照只在 <see cref="s_PanelVisible"/> 为 true 时重建 —— 主面板关着、只开监管面板时，
        /// 触发器其实已经批准成功（日志有 "Merger approved"），但快照永远不刷新，
        /// 界面上的待审提案原样不动 ⇒ 玩家看到的就是"点了没反应"。
        /// 「市民与机构持仓」卡片（也在监管面板里）读主快照，同样会一直显示旧值。
        ///
        /// 与主面板可见性是 **OR** 关系、各记各的：两边开关互不覆盖（两个面板可以同时打开）。
        /// </summary>
        private static bool s_ExternalPanelVisible;

        /// <summary>附加模组上报：监管面板是否正在消费主快照（幂等；变化时 bump revision 立刻补推一次）。</summary>
        public static void SetExternalPanelVisible(bool visible)
        {
            lock (s_Lock)
            {
                if (s_ExternalPanelVisible == visible)
                {
                    return;
                }

                s_ExternalPanelVisible = visible;
                s_Revision += 1;
            }
        }

        /// <summary>
        /// A010：本城市自动存档是否已被持久层挂起（读档失败保护原文件）的**镜像**。
        /// 状态唯一真源在 Game 层 <c>ExchangePersistence</c>（Domain 不能依赖持久层实现），
        /// 由其 SuspendSaves/ResumeSaves 推送镜像到这里，快照经 <c>ext.saveSuspended</c> 下发，
        /// 界面据此显示「进度不再写入」警告横幅（此前玩家完全无感知）。
        /// </summary>
        private static bool s_SaveSuspended;

        /// <summary>持久层推送存档暂停状态镜像（幂等；变化时 bump revision 立刻补推一次）。</summary>
        public static void SetSaveSuspended(bool suspended)
        {
            lock (s_Lock)
            {
                if (s_SaveSuspended == suspended)
                {
                    return;
                }

                s_SaveSuspended = suspended;
                s_Revision += 1;
            }
        }

        /// <summary>面板当前是否可见（诊断/测试用）。</summary>
        public static bool PanelVisible
        {
            get { return s_PanelVisible; }
        }

        /// <summary>
        /// 是否有任何界面在消费主快照（主面板自身 **或** 附加模组监管面板）。
        /// UI 系统只在它为 true 时重建快照，避免无人查看时的 69 KB/次开销。
        /// </summary>
        public static bool SnapshotConsumersVisible
        {
            get { return s_PanelVisible || s_ExternalPanelVisible; }
        }

        public static int Revision
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Revision;
                }
            }
        }

        public static string CityName
        {
            get
            {
                lock (s_Lock)
                {
                    return s_CityName;
                }
            }
        }

        public static void Initialize(string cityName, double startingCapital)
        {
            lock (s_Lock)
            {
                if (!string.IsNullOrEmpty(cityName))
                {
                    s_CityName = cityName;
                }

                if (s_Trading.Account.StartingCapital <= 0d)
                {
                    s_Trading = CreateTradingEngine(startingCapital);
                }

                s_Revision += 1;
            }
        }

        public static void ApplyCityTick(CityMetrics metrics)
        {
            ApplyCityTick(metrics, null);
        }

        public static void ApplyCityTick(CityMetrics metrics, ExchangeOptions options)
        {
            if (metrics == null)
            {
                return;
            }

            lock (s_Lock)
            {
                if (options != null)
                {
                    s_Options = options;
                }

                s_Metrics = metrics.Clone();
                // 雀币等股票的解锁条件依赖交易所等级，行情引擎需要先知道当前等级。
                s_Market.ExchangeLevel = s_Exchange.Level;
                // ===== 市民资金池（改造 A）：把「是否启用」与「市民手续费率」推进行情引擎 =====
                // 费率只有一处来源（本类的 s_Options.CitizenFeePercent，范围 0–2%），
                // 这里只是把它交给行情引擎**记流水**，手续费实现本身完全不动。
                s_Market.CitizenFeePercent = s_Options.CitizenFeePercent;
                s_Market.CitizenCashEnabled = s_Options.CitizenCashEnabled;
                // 机构实体化（改造 B）：机构中文名 = 城市名 + 字号 + 行业，需要引擎知道城市名。
                s_Market.CityName = s_CityName;


                if (!s_Paused)
                {
                    // 契约 §三十三：先把「自由市场模式」推进行情引擎（涨跌停 0 = 不限制 / T+0 标记），
                    // 必须在推进行情**之前**，否则本 tick 仍按旧的 ±10% 夹价。
                    PushFreeMarketMode();

                    // ===== 价格冻结（契约 §八 v1.2）=====
                    // 没有成交就不该有价格变动：休市 / 熔断 ⇒ 全市场冻结；停牌 ⇒ 只冻结该标的。
                    // 必须在推进行情**之前**下发，否则本 tick 仍会走一次随机游走。
                    ApplyPriceFreeze();

                    // 集合竞价 / 隔夜挂单（设计 §一 / §八）：
                    // **行情之前**生成市民挂单并把挂单簿折算成情绪反馈（要作为本拍 cityMood 的输入），
                    // **行情之后**做 09:30 开盘撮合（开盘价要落在本拍行情之上）、15:00 收盘失效。
                    AuctionTickPre(metrics);

                    // 涨跌停封单·市民抢单意图（`SEALED-ORDER-DESIGN.md` §三 ① / ②）：
                    // 必须在行情**之前** —— 用"玩家此刻看到的板价"判断是否在板上，
                    // 否则同一拍里价格先被行情推走，市民永远挂不上板。
                    SealedTickPre(metrics);

                    s_StatusMessage = s_Market.ApplyCityTick(metrics);

                    AuctionTickPost(metrics);

                    // 涨跌停封单·过期清理 + 次日开盘撮合（设计 §三 ③ / ④）：
                    // 必须在行情之后 —— 先按本拍真实价格判断"还在不在板上"。
                    SealedTickPost(metrics);

                    // 契约 §十 v1.4：推进突发事件（随机调度 / 到期清理）。
                    AdvanceMarketEvents(metrics, metrics.DayIndex);

                    // 契约 §十五 v2.0：交割日结算（**爆仓强平优先**：上面刚处理完保证金强平）。
                    // 休市冻结/熔断 ⇒ 内部自动顺延；停牌标的跳过并保留在队列。
                    AdvanceSettlement(metrics, PricesFrozenInternal());

                    // 契约 §十八 v2.5：市银行按游戏日结息（同一天只结一次）。
                    SettleBankInterest(metrics);

                    // 契约 §二十 v2.7：市债券到期兑付（只兑付一次）。
                    SettleBondMaturity(metrics);

                    // 契约 §二十 v2.11：没有在发债券时自动发行一笔（否则玩家无券可买）。
                    AutoIssueBondIfNeeded(metrics);

                    // 契约 §二十一 v2.9：先把**这一 tick** 的真实市民净持股变动累加进当日累计值
                    // （龙虎榜真实席位的唯一数据源）；顺序不能反 —— 日结算要消费当天累计值。
                    AccumulateLeaderboardFlow();

                    // 风险警示与退市：每 tick 累加"今日资金净流入"与"今日成交量"。
                    // 必须紧跟在 AccumulateLeaderboardFlow 之后（同一拍、同一份已更新持股）。
                    // 刻意**不共用**龙虎榜的那份累加器：监管判定不能依赖某个展示开关。
                    AccumulateRiskFlow();

                    // 契约 §二十一 v2.8：龙虎榜每日结算（关闭时段限制时内部直接返回并清空）。
                    SettleLeaderboard(metrics);

                    // 契约 §二十三 v3.0：市民贷款与违约拍卖（聚合模拟）。
                    SettleCitizenLoans(metrics);

                    // 契约 §二十四 v3.2：并购提案（只生成，绝不自动通过）。
                    SettleMergers(metrics);

                    double realizedBefore = s_Trading.Account.RealizedPnl;
                    s_Trading.MarkToMarket(s_Market);

                    // 契约 §十二 v1.7：估值回归的**一次性豁免** —— 拉回当天不执行强制平仓，
                    // 否则一次性回调可能把原本刚好达线的仓位连锁强平（玩家明确要求不得如此）。
                    bool liquidationGrace = IsValuationRepairGraceActive(metrics.DayIndex);
                    int liquidationsBefore = s_LiquidationCount;

                    if (s_TwoMarginEnabled)
                    {
                        // 两融化：**股票仓逐仓独立判定** —— 每拍都算，不再挂在账户级 MarginCall 上。
                        // 旧实现把这段塞在 if (Account.MarginCall) 里 ⇒ 单仓跌破 130% 也不会平仓，
                        // 必须等整个账户权益跌破 35% 维持线（2.8x 实测要跌 23.2% 而不是 16.4%），
                        // 且账户里有其他现金/健康仓时可能永远等不到 —— 界面「将强平」与真实强平时点不一致。
                        if (!liquidationGrace)
                        {
                            int liquidatedStocks = LiquidateUnderCollateralStocks(metrics);
                            if (liquidatedStocks > 0)
                            {
                                s_Trading.MarkToMarket(s_Market);
                            }

                            // 期货侧仍按账户级 35% 维持口径，但**只平期货仓** ——
                            // 股票仓的生死由各自的担保比例决定，不能被期货的账户级信号连坐清掉。
                            if (s_Trading.Account.MarginCall)
                            {
                                s_PendingWalletDelta += LiquidateFuturesOnAccountLevel(metrics);
                            }
                        }
                    }
                    else if (!liquidationGrace && s_Trading.Account.MarginCall)
                    {
                        // 未开启两融化：保持旧的账户级 CloseAll（统计口径也沿用旧口径）。
                        // 先记录被强平的持仓规模，再执行平仓，用于爆仓统计。
                        double liquidatedNotional = 0d;
                        string liquidatedSymbol = string.Empty;
                        for (int i = 0; i < s_Trading.Positions.Count; i++)
                        {
                            Position position = s_Trading.Positions[i];
                            MarketAsset positionAsset = s_Market.FindAsset(position.AssetId);
                            double markPrice = positionAsset == null ? position.EntryPrice : positionAsset.Price;
                            liquidatedNotional += Math.Abs(markPrice * position.Quantity * position.Multiplier);
                            if (string.IsNullOrEmpty(liquidatedSymbol) && positionAsset != null)
                            {
                                liquidatedSymbol = positionAsset.Symbol;
                            }
                        }

                        double realizedBeforeLiquidation = s_Trading.Account.RealizedPnl;
                        s_PendingWalletDelta += s_Trading.CloseAll(
                            s_Market,
                            metrics.TickIndex,
                            metrics.DayIndex,
                            FillAction.Liquidation,
                            s_Options.Fees,
                            s_StampDutyPercent);

                        double realizedDelta = s_Trading.Account.RealizedPnl - realizedBeforeLiquidation;
                        s_LiquidationCount += 1;
                        s_LiquidationNotional += liquidatedNotional;
                        if (realizedDelta < 0d)
                        {
                            s_LiquidationLoss += -realizedDelta;
                        }

                        s_LastLiquidationDay = metrics.DayIndex;
                        s_LastLiquidationSymbol = liquidatedSymbol;
                    }

                    int liquidatedNow = s_LiquidationCount - liquidationsBefore;
                    if (liquidatedNow > 0)
                    {
                        // 统计由两条强平路径各自逐仓记账；这里只负责状态文案与汇总日志。
                        // 旧实现无论有没有真的平掉仓位都会喊 "all positions were liquidated"，
                        // 还会把**未触发**的健康仓一起算进强平名义额 —— 本轮一并修掉。
                        s_StatusMessage = "Margin call: " + liquidatedNow.ToString() + " position(s) liquidated";
                        ModDiagnostics.Info(string.Format(
                            "Liquidation #{0} count={1} cumulativeNotional={2:0} cumulativeLoss={3:0} symbol={4}",
                            s_LiquidationCount,
                            liquidatedNow,
                            s_LiquidationNotional,
                            s_LiquidationLoss,
                            s_LastLiquidationSymbol));
                    }

                    RecordInvestmentGains(s_Trading.Account.RealizedPnl - realizedBefore);

                    // 按游戏日结算交易所维护费与金融办公楼税率加成。
                    SettleExchangeDaily(metrics);
                }

                s_Revision += 1;
            }
        }

        /// <summary>
        /// 把刚实现的盈利计入 CS1 的“投资收益”升级进度。亏损不倒扣，
        /// 因此这里只处理正向增量。
        /// </summary>
        private static void RecordInvestmentGains(double delta)
        {
            if (delta > 0d)
            {
                s_Exchange.AddInvestmentGains(delta);
            }
        }

        /// <summary>
        /// 每个游戏日结算一次：
        /// 收取证券交易所维护费（CS1 每周维护费折算到日），
        /// 并按当前等级的税率加成发放金融办公楼税收。
        /// </summary>
        private static void SettleExchangeDaily(CityMetrics metrics)
        {
            if (s_LastSettledDay == metrics.DayIndex)
            {
                return;
            }

            s_LastSettledDay = metrics.DayIndex;

            ModDiagnostics.LogMetrics(metrics);

            // 口径变更（v0.5.5 玩家要求）：建筑不再是"交易所是否运营"的开关 ——
            // 交易 / 市银行 / 市民贷款 / 监管 / 指数 / 集合竞价都不再看建筑，所以这一趟日结照常运行。
            // 但**这两项经济账仍然与实体建筑挂钩**（这是"建筑的经济价值"，不是门槛）：
            //   · 维护费：没有办公楼 ⇒ 没有交易所实体 ⇒ **不收**（与旧行为逐项一致，不凭空扣钱）；
            //   · 税率加成：没有办公楼 ⇒ 没有可加成的办公税基础 ⇒ **不发**（与旧行为一致）。
            // 另见 ExchangeBuilding 子项目：交易中心等级还提供手续费折扣 / 市银行授信加成（纯增益）。
            if (s_Options.EnableUpkeep && metrics.OfficeBuildingCount > 0)
            {
                double upkeep = s_Exchange.DailyUpkeep;
                if (upkeep > 0d)
                {
                    s_PendingWalletDelta -= upkeep;
                    s_Exchange.AddUpkeepPaid(upkeep);
                }
            }

            if (s_Options.EnableTaxBonus && metrics.OfficeBuildingCount > 0)
            {
                double scale = s_Options.TaxBonusScalePercent / 100d;
                // 预算系统返回的是月度办公税收入（预算面板同源），
                // 而维护费与结算按游戏日进行，因此先折算成日均再计提加成，
                // 否则会把月度金额当日度金额发放，放大约 30 倍。
                // CS2 的日历一年 12 天，预算系统的“月度”金额实际就是当日金额，
                // 因此 daysPerMonth 正常为 1，这里仍按采集到的月长换算以兼容版本差异。
                double daysPerMonth = s_Metrics.DaysPerMonth > 0.5d
                    ? s_Metrics.DaysPerMonth
                    : kBudgetDaysPerMonth;
                double dailyOfficeTaxIncome = s_Metrics.OfficeTaxIncome / daysPerMonth;
                double bonus = dailyOfficeTaxIncome * s_Exchange.TaxBonusPercent / 100d * scale;
                if (bonus > 0d)
                {
                    s_PendingWalletDelta += bonus;
                    s_Exchange.AddTaxBonus(bonus);
                }

                ModDiagnostics.LogTaxBonus(
                    s_Exchange.Level,
                    s_Exchange.TaxBonusPercent,
                    dailyOfficeTaxIncome,
                    bonus);
            }

            // 风险警示与退市（参照上交所 / 深交所规则）——**每日结算一次**。
            // 放在日结的最后：此时当日的日线收盘、每拍平均成交量与资金流都已归档完毕，
            // 判定用的是"截至今天"的完整窗口（内部自带"同一天只跑一次"保护）。
            SettleRiskWarning(metrics);

            // 新股上市（v0.5.5）：上市初期无涨跌幅到期 + 限售股解禁，**每日结算一次**。
            // 必须排在风险警示之后：它要在"今天该恢复 ±5% / ±10%"的基础上再叠加
            // "上市初期是否还无限制"的判定，两者共用 NoPriceLimit（唯一写入口 SyncRiskPriceLimit）。
            SettleListings(metrics.DayIndex);

            // 股价异动监管（参照 A 股异常波动核查规则）——**每日结算一次**。
            // 放在最后：日线蜡烛（当日成交量）与风险/上市状态都已就位，本方法只做"读窗口 → 判定 → 落地"。
            // 内部自带"同一天只跑一次"保护，并且**先解除到期的停牌核查再判定**
            //（这样"停牌 1 个游戏日"在下一个日结就能复牌）。
            SettleAbnormalMove(metrics);

            // （A011 二轮）当日的龙虎榜席位累计（s_LeaderboardDailyDelta）在跨日榜结算
            //（SettleLeaderboard）与异动强制上榜（ForceLeaderboardEntryForAbnormal）都消费完之后，
            // 才在这里统一清零 —— 此前清得太早（结算完立刻清），跨日那拍的异动上榜席位恒空。
            if (s_LeaderboardFlushDeltaPending)
            {
                s_LeaderboardDailyDelta.Clear();
                s_LeaderboardFlushDeltaPending = false;
            }

            // 上市公司增发 / 回购注销（CapitalActionRules）——**每日结算一次**，系统随机触发。
            // 排在最后：它要用"当日收盘价 vs 基期价"与"连续涨跌日数"判定，
            // 并把股本、限售股、市民持仓、可买量一起改掉（界面下一帧就能看到总股本变化）。
            // ⚠️ 玩家要求**不加任何操作按钮**：这里只有一个日结入口，没有 UI 写入口。
            SettleCapitalActions(metrics.DayIndex);
            SettleSellPlans(metrics.DayIndex);
            SettleDip(metrics.DayIndex);
            SettleBlockTrades(metrics.DayIndex);
            SettleConvertibles(metrics.DayIndex);
            // 分红 / 除权（玩法建议书 ⑥）：排在股本事件之后 —— 股本变了，每股股息才算得准。
            SettleDividends(metrics.DayIndex);
            // 基金经理（轻量版）：排在分红之后 —— 净值要用当日已落定的价格与股息率。
            SettleFunds(metrics.DayIndex);
            // 城市托底基金（真实持仓）：排在分红之后 —— 今日新买入不参与当日派息；
            // 排在并购套利之前 —— 托底买入会真实推高价格，让随后的套利定价基于真实成交。
            SettleBackstop(metrics.DayIndex);

            // 并购套利（第二批 ⑦ 经济侧）：要约期内把价格往套利报价上拉，到期按稳定哈希结算。
            SettleMergerArbitrage(metrics.DayIndex);

            // 期权到期交割（新玩法）：排在最后 —— 它要按"当日现价"结算，
            // 而分红/并购套利都会改价格，必须等它们都落定。
            SettleOptions(metrics.DayIndex);

            // 季度财报（0.7.0 之后的新玩法）：只改估值锚与留档，不动现金。
            // 排在期权之后 —— 它要用当日收盘价算基准 EPS。
            SettleEarnings(metrics.DayIndex);

            // 打新上市日交割（新玩法）：只在上市日那天动作，其余日子直接返回。
            SettleIpo(metrics.DayIndex);

            // 融资计息（两融化，方案 A）：股票仓按融资额计息，进市民收入，保证守恒。
            SettleFinanceInterest(metrics.DayIndex);
        }

        // =========================================================================
        // 股价异动监管（AbnormalMoveRules）—— 状态 / 日结 / 预告 / 锁定 / 公告 / 存档
        //
        // 规则全部在 src\Domain\AbnormalMoveRules.cs（纯函数 + 集中常量），本段只做落地：
        //   ① 采样（指数日收盘 + 个股日收盘，同一时刻 ⇒ 同日对齐）；
        //   ② 判定（3 日相对偏离 ±20% / 5 日 ±60% / 3 日累计换手）；
        //   ③ 处置（公告 + 强制上龙虎榜 + 严重 ⇒ 停牌核查 1 个游戏日 + 市民机构卖出锁定 10 日）；
        //   ④ 情绪冲击（只写该标的的 AbnormalPanicImpulse / AbnormalHerdImpulse，不外溢）。
        //
        // ⚠️ 玩家豁免：本段**没有**任何针对玩家账户 / 持仓 / 操作的写操作。
        //   异动判定只看价格与换手率结果（不看谁成交），处置只落在"该标的"的
        //   停牌、公告、市民/机构锁定与情绪冲击上 —— 玩家照常买卖、照常平仓。
        // =========================================================================

        /// <summary>异动监管整块状态（随存档往返，见 <see cref="ExchangeStateData.AbnormalMoves"/>）。</summary>
        private static AbnormalMoveStateData s_AbnormalMoves = new AbnormalMoveStateData();

        /// <summary>当日全市场「3 日累计换手率」中位数（%）；0 = 样本不足 ⇒ 只按绝对阈值。</summary>
        private static double s_AbnormalMedianTurnover;

        private static readonly List<double> s_AbnormalVolumeScratch = new List<double>();
        private static readonly List<double> s_AbnormalTurnoverScratch = new List<double>();

        /// <summary>异动公告记录（旧 → 新，只读副本）。</summary>
        public static List<AbnormalMoveRecord> AbnormalMoveRecords()
        {
            lock (s_Lock)
            {
                List<AbnormalMoveRecord> copy = new List<AbnormalMoveRecord>();
                if (s_AbnormalMoves == null || s_AbnormalMoves.Records == null)
                {
                    return copy;
                }

                for (int i = 0; i < s_AbnormalMoves.Records.Count; i++)
                {
                    if (s_AbnormalMoves.Records[i] != null)
                    {
                        copy.Add(s_AbnormalMoves.Records[i]);
                    }
                }

                return copy;
            }
        }

        /// <summary>某标的的异动状态（只读副本；不存在 ⇒ null）。</summary>
        public static AbnormalMoveAssetStateData AbnormalMoveStateOf(string assetId)
        {
            lock (s_Lock)
            {
                AbnormalMoveAssetStateData entry = FindAbnormalEntryLocked(assetId);
                if (entry == null)
                {
                    return null;
                }

                AbnormalMoveAssetStateData copy = new AbnormalMoveAssetStateData();
                copy.AssetId = entry.AssetId;
                copy.Symbol = entry.Symbol;
                copy.Level = entry.Level;
                copy.Direction = entry.Direction;
                copy.SinceDay = entry.SinceDay;
                copy.HaltDay = entry.HaltDay;
                copy.HaltCount = entry.HaltCount;
                copy.CooldownUntilDay = entry.CooldownUntilDay;
                copy.DeviationPercent = entry.DeviationPercent;
                copy.TurnoverPercent = entry.TurnoverPercent;
                copy.Closes = entry.Closes == null ? new List<double>() : new List<double>(entry.Closes);
                return copy;
            }
        }

        /// <summary>
        /// 某标的**当前**的异动预告（实时重算：既有的日收盘序列 + 已完成日成交量，不写状态）。
        /// 数据不足 ⇒ 两个距离都是 -1；已异动 ⇒ 两个距离都是 -2。
        /// </summary>
        public static AbnormalMoveForecast AbnormalMoveForecastOf(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return new AbnormalMoveForecast();
                }

                AbnormalMoveInput input = BuildAbnormalInputLocked(asset, s_AbnormalMedianTurnover);
                AbnormalMoveLevel level = (AbnormalMoveLevel)asset.AbnormalMoveLevel;
                return AbnormalMoveForecastRules.Forecast(input, level);
            }
        }

        /// <summary>
        /// 该标的当前的**复牌散户抛盘强度**（0..1，只作用于散户桶，0.88/拍恢复）。
        /// 严重异动停牌核查结束那一刻由 <c>NoteAbnormalResumeSelloff</c> 置位；供断言 / 诊断用。
        /// </summary>
        public static double AbnormalRetailSelloffOf(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                return asset == null ? 0d : asset.AbnormalRetailSelloff;
            }
        }
        /// <summary>该标的是否处于「异动卖出锁定」期（**只约束市民/机构，玩家不受影响**）。</summary>
        public static bool IsAbnormalLockActive(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null || asset.AbnormalLockUntilDay < 0)
                {
                    return false;
                }

                return s_Market.DayIndex <= asset.AbnormalLockUntilDay;
            }
        }

        private static AbnormalMoveAssetStateData FindAbnormalEntryLocked(string assetId)
        {
            if (s_AbnormalMoves == null || s_AbnormalMoves.Assets == null || string.IsNullOrEmpty(assetId))
            {
                return null;
            }

            for (int i = 0; i < s_AbnormalMoves.Assets.Count; i++)
            {
                AbnormalMoveAssetStateData entry = s_AbnormalMoves.Assets[i];
                if (entry != null && string.Equals(entry.AssetId, assetId, StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>组装规则输入（纯读：状态序列 + 已完成日成交量 + 自由流通股本）。</summary>
        private static AbnormalMoveInput BuildAbnormalInputLocked(MarketAsset asset, double marketMedianTurnover)
        {
            AbnormalMoveInput input = new AbnormalMoveInput();
            if (asset == null)
            {
                return input;
            }

            input.AssetId = asset.Id;
            input.Symbol = asset.Symbol;
            input.FreeFloatShares = asset.FreeFloatShares();
            // 新股期换手率改用总股本口径（玩法建议书第一批 ⑤）：
            // 限售未解禁时自由流通股本很小，用它做分母会算出虚高换手率并误触异动监管。
            input.TotalShares = asset.Shares;
            input.NewListing = ListingRules.IsNewListing(asset.ListingDayIndex);
            input.MarketMedianTurnoverPercent = marketMedianTurnover;

            AbnormalMoveAssetStateData entry = FindAbnormalEntryLocked(asset.Id);
            if (entry != null && entry.Closes != null)
            {
                input.Closes.AddRange(entry.Closes);
            }

            if (s_AbnormalMoves != null)
            {
                s_AbnormalMoves.EnsureInitialized();
                input.IndexCloses.AddRange(s_AbnormalMoves.IndexCloses);
            }

            s_Market.ReadCompletedDailyVolumes(
                asset, AbnormalMoveThresholds.TurnoverWindowDays, s_AbnormalVolumeScratch);
            input.DailyVolumes.AddRange(s_AbnormalVolumeScratch);
            return input;
        }

        /// <summary>
        /// **每日结算**：异动判定 + 处置 + 预告基准 + 锁定期。每个游戏日只跑一次
        /// （由 <see cref="SettleExchangeDaily"/> 调用）。
        /// </summary>
        private static void SettleAbnormalMove(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            if (s_AbnormalMoves == null)
            {
                s_AbnormalMoves = new AbnormalMoveStateData();
            }

            s_AbnormalMoves.EnsureInitialized();
            int day = metrics.DayIndex;
            if (s_AbnormalMoves.LastSettledDay == day)
            {
                return;
            }

            s_AbnormalMoves.LastSettledDay = day;

            // ① 先解除到期的停牌核查（"停牌 1 个游戏日"在下一个日结就复牌）。
            ResumeExpiredAbnormalHaltLocked(day);

            // ② 采样：指数日收盘 + 每标的日收盘（同一时刻 ⇒ 与指数同日对齐）。
            AbnormalMoveStateData.AppendSample(s_AbnormalMoves.IndexCloses, s_Market.BuildIndexView().Value);
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!IsAbnormalCandidate(asset))
                {
                    continue;
                }

                AbnormalMoveAssetStateData entry = s_AbnormalMoves.EnsureAsset(asset.Id, asset.Symbol);
                AbnormalMoveStateData.AppendSample(entry.Closes, asset.Price);
            }

            // ③ 全市场「3 日累计换手率」中位数（样本 < 3 ⇒ 0 ⇒ 只按绝对阈值）。
            s_AbnormalTurnoverScratch.Clear();
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!IsAbnormalCandidate(asset))
                {
                    continue;
                }

                double freeFloat = asset.FreeFloatShares();
                if (freeFloat <= 0.0001d)
                {
                    continue;
                }

                s_Market.ReadCompletedDailyVolumes(
                    asset, AbnormalMoveThresholds.TurnoverWindowDays, s_AbnormalVolumeScratch);
                double turnover = AbnormalMoveRules.CumulativeTurnoverPercent(
                    s_AbnormalVolumeScratch,
                    AbnormalMoveThresholds.TurnoverWindowDays,
                    freeFloat,
                    asset.Shares,
                    ListingRules.IsNewListing(asset.ListingDayIndex));
                if (turnover > 0d)
                {
                    s_AbnormalTurnoverScratch.Add(turnover);
                }
            }

            s_AbnormalMedianTurnover = Median(s_AbnormalTurnoverScratch, 3);

            // ④ 逐标的判定 + 处置。
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!IsAbnormalCandidate(asset))
                {
                    continue;
                }

                // 已被**别的系统**停牌（监管决定 / 上市公司实体消失 / 缺失扫描）：不评估。
                // 异动停牌自己（AbnormalHaltActive）除外 —— 停牌期间仍要跑预告与复牌计时。
                if (asset.Suspended && !asset.AbnormalHaltActive)
                {
                    continue;
                }

                AbnormalMoveAssetStateData entry = s_AbnormalMoves.EnsureAsset(asset.Id, asset.Symbol);
                AbnormalMoveInput input = BuildAbnormalInputLocked(asset, s_AbnormalMedianTurnover);
                AbnormalMoveDecision decision = AbnormalMoveRules.Evaluate(input);

                entry.DeviationPercent = decision.DeviationPercent;
                entry.TurnoverPercent = decision.TurnoverPercent;
                entry.WindowDays = decision.WindowDays;
                entry.ReasonCode = decision.ReasonCode;

                // 预告基准（实时重算在 MarketEngine，那里只读这几个基准值）。
                RefreshAbnormalWindowLocked(asset, input);

                if (decision.Level == AbnormalMoveLevel.None)
                {
                    // 窗口内已不满足阈值：等级回落。**不撤锁、不撤停牌**
                    //（锁定与停牌有自己的计时器，避免"一天没达标就解锁"的抖动）。
                    if (entry.Level != (int)AbnormalMoveLevel.None)
                    {
                        entry.Level = (int)AbnormalMoveLevel.None;
                        asset.AbnormalMoveLevel = (int)AbnormalMoveLevel.None;
                        s_Revision += 1;
                    }

                    continue;
                }

                // 冷却期内不重复公告（滚动窗口会连续多天命中同一情形）。
                if (entry.CooldownUntilDay >= day)
                {
                    continue;
                }

                // ⚠️ 严重异动锁定期间，后续的「一般异动」**不得**覆盖等级 / 触发日 / 锁定到期日。
                // 事故（第二轮审计 P0，探针实测 `abnormalLock 10 -> -1`）：滚动窗口会让同一情形
                // 连续多天命中，冷却期一过，一次「一般异动」就把仍在生效的 10 日锁清成 -1
                // ⇒ 大户/机构当场可卖；而且读档重建（ImportAbnormalMovesLocked 按
                // `Level == Severe` 反推锁期）也会按 General 算成"未锁定"，内存与存档一起错。
                // 口径：锁定只由**严重异动**产生、只由**它自己的计时器**到期结束；
                // 一般异动只负责公告 + 情绪冲击 + 冷却。
                bool severeLockActive = asset.AbnormalLockUntilDay >= 0
                    && day <= asset.AbnormalLockUntilDay;
                if (!severeLockActive || decision.Level == AbnormalMoveLevel.Severe)
                {
                    entry.Level = (int)decision.Level;
                    entry.Direction = decision.Direction;
                    entry.SinceDay = day;
                    asset.AbnormalMoveLevel = (int)decision.Level;
                    asset.AbnormalMoveSinceDay = day;
                }

                entry.CooldownUntilDay = day + AbnormalMoveThresholds.CooldownDays;

                // ===== 处置 A：严重异动 ⇒ 停牌核查（下一个日结自动复牌）+ 记录停牌日 =====
                bool halted = false;
                if (decision.ShouldHalt && !asset.Suspended)
                {
                    asset.Suspended = true;
                    asset.AbnormalHaltActive = true;
                    asset.SuspendReason = AbnormalMoveThresholds.HaltReasonPrefix
                        + "（第 " + day.ToString() + " 个游戏日；平仓仍放行）";
                    asset.AbnormalHaltDay = day;
                    entry.HaltDay = day;
                    entry.HaltCount += 1;
                    halted = true;
                    ModDiagnostics.Info(string.Format(
                        "Abnormal move halt asset={0} day={1} deviation={2:0.##}% window={3}d",
                        asset.Id, day, decision.DeviationPercent, decision.WindowDays));
                }

                // ===== 处置 B：**只有严重异动**才锁——大户桶（≥500 万）与机构桶（无门槛）各锁 10 日 =====
                // 玩家裁定（v2）：一般异动只公告 + 上龙虎榜，**不锁任何人**；
                // 严重异动才锁：大户桶要过 500 万门槛、机构桶无门槛、散户桶不锁、
                // **玩家永远不受影响**（玩家的卖出走 ClosePosition，本段从不读玩家持仓）。
                // 分桶判定与"粘住当前值"的算法在 AbnormalMoveRules.SplitTargets /
                // MarketEngine.IsAffluentSellLocked / IsInstitutionSellLocked。
                //
                // ⚠️ 只**写**不清：一般异动不动锁定。旧实现在这里写 `: -1`，把"清锁"当成了
                // 一般异动的副作用 ⇒ 锁定被提前解除（第二轮审计 P0）。
                if (decision.Level == AbnormalMoveLevel.Severe)
                {
                    asset.AbnormalLockUntilDay = day + AbnormalMoveThresholds.SevereLockDays;
                }

                // ===== 处置 C：情绪冲击（只写该标的的两个冲击字段，不进任何全市场聚合）=====
                double herdShock = AbnormalMoveRules.HerdShockFor(decision.Level, decision.Direction);
                double panicShock = AbnormalMoveRules.PanicShockFor(decision.Level, decision.Direction);
                if (herdShock != 0d || panicShock != 0d)
                {
                    s_Market.NoteAbnormalShock(asset.Id, panicShock, herdShock);
                }

                // ===== 处置 D：公告 + **强制上龙虎榜**（现实中异动必上龙虎榜）=====
                AddAbnormalMoveRecordLocked(asset, decision, day, halted);
                ForceLeaderboardEntryForAbnormal(asset, day, decision);

                s_StatusMessage = asset.Symbol + " " + AbnormalMoveRules.Describe(decision.Level)
                    + "（" + decision.ReasonText + "）";
                s_Revision += 1;
                ModDiagnostics.Info(string.Format(
                    "Abnormal move asset={0} level={1} reason={2} deviation={3:0.##}% turnover={4:0.##}%",
                    asset.Id, decision.Level, decision.ReasonCode,
                    decision.DeviationPercent, decision.TurnoverPercent));
            }
        }

        /// <summary>
        /// 组装「股价异动」面板（顶层快照键 <c>abnormal</c>）。
        /// 契约：subprojects\ExchangeExtension\docs\ABNORMAL-TAB-CONTRACT.md
        ///   `{ ready, failureReason, rows: [{ assetId, symbol, name, price, changePercent,
        ///      direction, windowDays, cumulativeDeviationPercent, detectedDay, releaseDay, released,
        ///      severity, trigger, turnoverPercent, suspended, announcementTitle, announcementBody }] }`
        /// 百分比一律给**百分数**（8.42 = 8.42%）；计数由界面现算。
        /// 数据不足（指数日收盘序列不够）⇒ ready=false + failureReason，**不编造行**。
        /// </summary>
        private static AbnormalMovePanelView BuildAbnormalPanelLocked()
        {
            AbnormalMovePanelView panel = new AbnormalMovePanelView();
            if (s_AbnormalMoves == null)
            {
                s_AbnormalMoves = new AbnormalMoveStateData();
            }

            s_AbnormalMoves.EnsureInitialized();
            int required = AbnormalMoveThresholds.NormalWindowDays + 1;
            if (s_AbnormalMoves.IndexCloses.Count < required)
            {
                panel.Ready = false;
                panel.FailureReason = "指数日收盘序列不足（已有 "
                    + s_AbnormalMoves.IndexCloses.Count.ToString() + " 个游戏日，至少需要 "
                    + required.ToString() + " 个）—— 异动预告与判定在数据不足时不会触发";
                return panel;
            }

            panel.Ready = true;
            int day = s_Market.DayIndex;
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!IsAbnormalCandidate(asset))
                {
                    continue;
                }

                AbnormalMoveAssetStateData entry = FindAbnormalEntryLocked(asset.Id);
                if (entry == null)
                {
                    continue;
                }

                bool active = entry.Level != 0;
                bool lockActive = asset.AbnormalLockUntilDay >= 0 && asset.AbnormalLockUntilDay >= day;
                if (!active && !lockActive)
                {
                    continue;
                }

                AbnormalMoveRowView row = new AbnormalMoveRowView();
                row.AssetId = asset.Id;
                row.Symbol = asset.Symbol;
                row.Name = asset.DisplayNameZh == null ? string.Empty : asset.DisplayNameZh;
                row.Price = asset.Price;
                row.ChangePercent = asset.ChangePercent;
                row.Direction = entry.Direction < 0 ? "down" : "up";
                row.WindowDays = entry.WindowDays > 0 ? entry.WindowDays : AbnormalMoveThresholds.NormalWindowDays;
                row.CumulativeDeviationPercent = entry.DeviationPercent;
                row.DetectedDay = entry.SinceDay;
                row.Released = !active;
                row.Suspended = asset.Suspended && asset.AbnormalHaltActive;
                row.TurnoverPercent = entry.TurnoverPercent;
                bool severe = entry.Level == (int)AbnormalMoveLevel.Severe;
                row.Severity = severe ? "severe" : "general";
                if (severe)
                {
                    row.Trigger = "severe5";
                    row.WindowDays = AbnormalMoveThresholds.SevereWindowDays;
                }
                else if (string.Equals(entry.ReasonCode, AbnormalMoveReason.Turnover, StringComparison.Ordinal))
                {
                    row.Trigger = "turnover3";
                }
                else
                {
                    row.Trigger = "deviation3";
                }

                // 解除日：停牌核查 ⇒ 停牌结束日；否则 ⇒ 卖出锁定到期日；都没有 ⇒ -1（未知）。
                if (entry.HaltDay >= 0)
                {
                    row.ReleaseDay = entry.HaltDay + AbnormalMoveThresholds.SevereHaltDays;
                }
                else if (asset.AbnormalLockUntilDay >= 0)
                {
                    row.ReleaseDay = asset.AbnormalLockUntilDay;
                }

                row.AnnouncementTitle = AbnormalMoveRules.Describe((AbnormalMoveLevel)entry.Level);
                // 公告正文取该标的**最近一条**公告（旧 → 新，从尾部往前找）。
                for (int r = s_AbnormalMoves.Records.Count - 1; r >= 0; r--)
                {
                    AbnormalMoveRecord record = s_AbnormalMoves.Records[r];
                    if (record != null && string.Equals(record.AssetId, asset.Id, StringComparison.Ordinal))
                    {
                        row.AnnouncementBody = record.Text == null ? string.Empty : record.Text;
                        break;
                    }
                }

                panel.Rows.Add(row);
            }

            return panel;
        }
        /// <summary>异动判定的候选：股票、未退市、有有效价格。</summary>
        private static bool IsAbnormalCandidate(MarketAsset asset)
        {
            return asset != null
                && !string.IsNullOrEmpty(asset.Id)
                && asset.Kind == AssetKind.Stock
                && !asset.Delisted
                && asset.Price > 0.0001d;
        }

        /// <summary>
        /// 写入预告的**窗口基准**（起点收盘 / 指数窗口收益 / 窗口天数），
        /// 让 MarketEngine 每一拍都能用实时价格重算"还需多少百分点"。
        /// 选窗口规则：3 日（±20%）与 5 日（±60%）里，**取更接近触发**的那个。
        /// </summary>
        private static void RefreshAbnormalWindowLocked(MarketAsset asset, AbnormalMoveInput input)
        {
            if (asset == null || input == null)
            {
                return;
            }

            asset.AbnormalWindowStartClose = 0d;
            asset.AbnormalWindowIndexReturnPercent = 0d;
            asset.AbnormalWindowDays = 0;

            double bestRemaining = double.MaxValue;
            int bestWindow = 0;
            int[] windows = new int[]
            {
                AbnormalMoveThresholds.NormalWindowDays,
                AbnormalMoveThresholds.SevereWindowDays,
            };

            for (int w = 0; w < windows.Length; w++)
            {
                int window = windows[w];
                double deviation;
                if (!AbnormalMoveRules.TryCumulativeRelativeDeviation(
                        input.Closes, input.IndexCloses, window, out deviation))
                {
                    continue;
                }

                double threshold = window >= AbnormalMoveThresholds.SevereWindowDays
                    ? AbnormalMoveThresholds.SevereDeviationPercent
                    : AbnormalMoveThresholds.NormalDeviationPercent;
                double up = threshold - deviation;
                double down = threshold + deviation;
                double nearest = up < down ? up : down;
                if (nearest < 0d)
                {
                    nearest = 0d;
                }

                if (nearest < bestRemaining)
                {
                    bestRemaining = nearest;
                    bestWindow = window;
                }
            }

            if (bestWindow <= 0
                || input.Closes.Count < bestWindow + 1
                || input.IndexCloses.Count < bestWindow + 1)
            {
                // 历史不足：两个距离都保持 -1（不编造）。
                asset.AbnormalUpTriggerPercent = AbnormalMoveThresholds.ForecastNoData;
                asset.AbnormalDownTriggerPercent = AbnormalMoveThresholds.ForecastNoData;
                asset.AbnormalForecastKind = AbnormalMoveForecastKind.None;
                return;
            }

            int start = input.Closes.Count - 1 - bestWindow;
            double startClose = input.Closes[start];
            double indexStart = input.IndexCloses[input.IndexCloses.Count - 1 - bestWindow];
            double indexEnd = input.IndexCloses[input.IndexCloses.Count - 1];
            if (startClose <= 0.0001d || indexStart <= 0.0001d)
            {
                asset.AbnormalUpTriggerPercent = AbnormalMoveThresholds.ForecastNoData;
                asset.AbnormalDownTriggerPercent = AbnormalMoveThresholds.ForecastNoData;
                asset.AbnormalForecastKind = AbnormalMoveForecastKind.None;
                return;
            }

            asset.AbnormalWindowStartClose = startClose;
            asset.AbnormalWindowIndexReturnPercent = (indexEnd / indexStart - 1d) * 100d;
            asset.AbnormalWindowDays = bestWindow;

            double thresholdNow = bestWindow >= AbnormalMoveThresholds.SevereWindowDays
                ? AbnormalMoveThresholds.SevereDeviationPercent
                : AbnormalMoveThresholds.NormalDeviationPercent;
            double forecastDeviation = (asset.Price / startClose - 1d) * 100d
                - asset.AbnormalWindowIndexReturnPercent;
            double remainUp = thresholdNow - forecastDeviation;
            double remainDown = thresholdNow + forecastDeviation;
            asset.AbnormalUpTriggerPercent = remainUp < 0d ? 0d : remainUp;
            asset.AbnormalDownTriggerPercent = remainDown < 0d ? 0d : remainDown;
            asset.AbnormalForecastKind = AbnormalMoveForecastKind.Deviation;
        }

        /// <summary>到期解除「异动停牌核查」（复牌；不清情绪冲击 —— 按 0.88/拍自然退潮）。</summary>
        private static void ResumeExpiredAbnormalHaltLocked(int day)
        {
            for (int i = 0; i < s_AbnormalMoves.Assets.Count; i++)
            {
                AbnormalMoveAssetStateData entry = s_AbnormalMoves.Assets[i];
                if (entry == null || entry.HaltDay < 0)
                {
                    continue;
                }

                if (day < entry.HaltDay + AbnormalMoveThresholds.SevereHaltDays)
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(entry.AssetId);
                entry.HaltDay = -1;
                if (asset == null)
                {
                    continue;
                }

                asset.AbnormalHaltDay = -1;
                if (asset.Suspended && asset.AbnormalHaltActive)
                {
                    asset.Suspended = false;
                    asset.SuspendReason = string.Empty;
                    s_StatusMessage = asset.Symbol + " resumed trading (abnormal-move review finished)";
                    // 复牌那一刻：未被限制的散户负面情绪爆发（恐慌 + 散户目标权重下调，
                    // 只作用于散户桶，0.88/拍退潮）⇒ 复牌后 N 拍内散户撤离、跌幅大于不停牌的对照组。
                    if (entry.Level == (int)AbnormalMoveLevel.Severe)
                    {
                        s_Market.NoteAbnormalResumeSelloff(asset.Id);
                    }
                    s_Revision += 1;
                    ModDiagnostics.Info("Abnormal move halt ended asset=" + asset.Id + " day=" + day);
                }

                asset.AbnormalHaltActive = false;
            }
        }

        /// <summary>追加一条「异常波动公告」（旧 → 新，超过上限丢最旧）。</summary>
        private static void AddAbnormalMoveRecordLocked(
            MarketAsset asset,
            AbnormalMoveDecision decision,
            int day,
            bool suspended)
        {
            if (asset == null || decision == null)
            {
                return;
            }

            AbnormalMoveRecord record = new AbnormalMoveRecord();
            record.DayIndex = day;
            record.Revision = s_Revision;
            record.AssetId = asset.Id;
            record.Symbol = asset.Symbol;
            record.Level = (int)decision.Level;
            record.Direction = decision.Direction;
            record.Reason = decision.ReasonCode;
            record.Text = AbnormalMoveRules.BuildAnnouncementTitle(decision)
                + (suspended ? "；已停牌核查 " + AbnormalMoveThresholds.SevereHaltDays.ToString() + " 个游戏日" : string.Empty);
            record.DeviationPercent = decision.DeviationPercent;
            record.TurnoverPercent = decision.TurnoverPercent;
            record.WindowDays = decision.WindowDays;
            record.Suspended = suspended;
            s_AbnormalMoves.Records.Add(record);
            while (s_AbnormalMoves.Records.Count > AbnormalMoveThresholds.MaxRecords)
            {
                s_AbnormalMoves.Records.RemoveAt(0);
            }
        }

        /// <summary>
        /// **强制上龙虎榜**（现实中"异动必上龙虎榜"）。
        /// 与常规上榜共用同一条榜与同一套席位口径；龙虎榜被关掉时不上榜（与既有门控一致，
        /// 但公告仍然发布 —— 公告是监管动作，不依赖展示开关）。
        /// </summary>
        private static void ForceLeaderboardEntryForAbnormal(
            MarketAsset asset,
            int day,
            AbnormalMoveDecision decision)
        {
            if (asset == null || decision == null)
            {
                return;
            }

            if (!LeaderboardRules.IsEnabled(s_TradingSessions.Enabled && s_ClockReady, s_LeaderboardSettings))
            {
                return;
            }

            // 幂等：同一天同一标的只插一条（常规上榜可能已经插过）。
            for (int i = 0; i < s_Leaderboard.Count; i++)
            {
                LeaderboardEntry existing = s_Leaderboard[i];
                if (existing != null && existing.DayIndex == day
                    && string.Equals(existing.AssetId, asset.Id, StringComparison.Ordinal))
                {
                    return;
                }
            }

            LeaderboardEntry entry = new LeaderboardEntry();
            entry.DayIndex = day;
            entry.AssetId = asset.Id;
            entry.Symbol = asset.Symbol;
            entry.Reason = AbnormalMoveThresholds.LeaderboardReason;
            entry.ChangePercent = asset.ChangePercent;
            entry.TurnoverPercent = decision.TurnoverPercent;
            entry.Cumulative3DayPercent = decision.DeviationPercent;
            entry.TurnoverAmount = Math.Max(0d, asset.Volume * asset.Price);

            double deltaShares;
            if (!s_LeaderboardDailyDelta.TryGetValue(asset.Id ?? string.Empty, out deltaShares))
            {
                deltaShares = 0d;
            }

            double netNotional = Math.Abs(deltaShares) * asset.Price;
            List<LeaderboardSeat> citizenSide = deltaShares >= 0d ? entry.BuySeats : entry.SellSeats;
            AddBucketSeats(citizenSide, asset, netNotional);
            BalanceSeats(entry.BuySeats, entry.SellSeats);

            double seatSum = Math.Max(
                LeaderboardRules.Sum(entry.BuySeats), LeaderboardRules.Sum(entry.SellSeats));
            if (seatSum > entry.TurnoverAmount)
            {
                entry.TurnoverAmount = seatSum;
            }

            s_Leaderboard.Insert(0, entry);
            LeaderboardRules.PruneToKeepDays(s_Leaderboard, s_LeaderboardSettings);
            ModDiagnostics.Info("Abnormal move forced leaderboard entry asset=" + asset.Id + " day=" + day);
        }

        /// <summary>中位数（样本少于 <paramref name="minSamples"/> ⇒ 0 = "拿不到"）。</summary>
        private static double Median(List<double> values, int minSamples)
        {
            if (values == null || values.Count < minSamples || values.Count == 0)
            {
                return 0d;
            }

            List<double> sorted = new List<double>(values);
            sorted.Sort();
            int mid = sorted.Count / 2;
            return sorted.Count % 2 == 0 ? (sorted[mid - 1] + sorted[mid]) * 0.5d : sorted[mid];
        }

        /// <summary>导出异动状态（随存档往返）。</summary>
        private static AbnormalMoveStateData ExportAbnormalMovesLocked()
        {
            if (s_AbnormalMoves == null)
            {
                s_AbnormalMoves = new AbnormalMoveStateData();
            }

            s_AbnormalMoves.EnsureInitialized();
            return s_AbnormalMoves;
        }

        /// <summary>读档恢复异动状态（旧档缺失 ⇒ 空状态；不抛异常）。</summary>
        private static void ImportAbnormalMovesLocked(AbnormalMoveStateData state)
        {
            s_AbnormalMoves = state ?? new AbnormalMoveStateData();
            s_AbnormalMoves.EnsureInitialized();
            s_AbnormalMedianTurnover = 0d;

            // 把状态镜像回标的字段（等级 / 停牌日 / 锁定日 / 预告窗口基准）。
            for (int i = 0; i < s_AbnormalMoves.Assets.Count; i++)
            {
                AbnormalMoveAssetStateData entry = s_AbnormalMoves.Assets[i];
                if (entry == null)
                {
                    continue;
                }

                if (entry.Closes == null)
                {
                    entry.Closes = new List<double>();
                }

                MarketAsset asset = s_Market.FindAsset(entry.AssetId);
                if (asset == null)
                {
                    continue;
                }

                asset.AbnormalMoveLevel = entry.Level;
                asset.AbnormalMoveSinceDay = entry.SinceDay;
                asset.AbnormalHaltDay = entry.HaltDay;
                if (entry.HaltDay >= 0)
                {
                    // 读档时仍在停牌核查窗口内：恢复"可平仓的停牌"语义。
                    asset.AbnormalHaltActive = true;
                    if (!asset.Suspended)
                    {
                        asset.Suspended = true;
                        asset.SuspendReason = AbnormalMoveThresholds.HaltReasonPrefix
                            + "（读档恢复，第 " + entry.HaltDay.ToString() + " 个游戏日）";
                    }
                }
                else
                {
                    asset.AbnormalHaltActive = false;
                }

                // 锁定到期日由"最近一次触发日 + SevereLockDays"重建（不用第二份状态，避免两处漂移）。
                // 只有**严重**异动才有锁定（一般异动只公告+龙虎榜）。
                asset.AbnormalLockUntilDay = entry.SinceDay >= 0
                        && entry.Level == (int)AbnormalMoveLevel.Severe
                    ? entry.SinceDay + AbnormalMoveThresholds.SevereLockDays
                    : -1;
                RefreshAbnormalWindowLocked(asset, BuildAbnormalInputLocked(asset, 0d));
            }
        }

        private static void ResetAbnormalMoves()
        {
            s_AbnormalMoves = new AbnormalMoveStateData();
            s_AbnormalMedianTurnover = 0d;
        }

        // =========================================================================
        // 上市公司增发（定向 / 公开增发）与回购注销（CapitalActionRules）——状态 / 日结 / 公告 / 存档
        //
        // 规则全部在 src\Domain\CapitalActionRules.cs（纯函数 + 集中常量），本段只做落地：
        //   ① 释放到期的增发限售（15 个游戏日）；
        //   ② 每日收盘推进"连续上涨 / 连续下跌"计数器（触发条件用）；
        //   ③ 频率闸门（同股 20 游戏日 / 全市场每日 1 次 / 每 12 游戏日 3 次）+ 选最极端的一只；
        //   ④ 落地：改 Shares / 增发限售 / 市民持仓 + 一条公告 + 一次情绪冲击。
        //
        // ⚠️ **没有任何操作入口**（玩家明确要求）：本段只由日结调用，
        //   界面不加按钮，唯一的公开写入口 `TryTriggerCapitalAction` 是**诊断 / 单测**用的，
        //   它一样要过全部频率闸门（不是"玩家可以按的开关"）。
        //
        // ⚠️ 玩家裁决（增发与回购的持有人处理**不一样**）：
        //   · **增发不改变任何现有持有人的股数**：老股东只是被摊薄 —— 股数不变、占比下降；
        //   · **回购注销必须从"卖给公司的人"账上扣** ⇒ 本模组扣**市民 / 机构池**
        //     （它们是市场上唯一的非玩家卖方）。**玩家持仓永不扣**：玩家没有主动卖出，
        //     凭空拿走玩家的股票不可接受。
        //   ⇒ 恒等式 `总股本 = 限售 + 市民/机构 + 玩家 + 可买量` 在两种事件后都成立。
        // =========================================================================

        /// <summary>股本事件整块状态（随存档往返，见 <see cref="ExchangeStateData.CapitalActions"/>）。</summary>
        private static CapitalActionStateData s_CapitalActions = new CapitalActionStateData();

        /// <summary>股本事件公告记录（旧 → 新，只读副本）。</summary>
        public static List<CapitalActionRecord> CapitalActionRecords()
        {
            lock (s_Lock)
            {
                List<CapitalActionRecord> copy = new List<CapitalActionRecord>();
                if (s_CapitalActions == null || s_CapitalActions.Records == null)
                {
                    return copy;
                }

                for (int i = 0; i < s_CapitalActions.Records.Count; i++)
                {
                    if (s_CapitalActions.Records[i] != null)
                    {
                        copy.Add(s_CapitalActions.Records[i]);
                    }
                }

                return copy;
            }
        }

        /// <summary>
        /// 某标的的股本事件状态（只读副本；不存在 ⇒ null）。
        /// 诊断 / 单测用它验证"间隔计数器真的被保留"（断言⑨⑬），界面不读它。
        /// </summary>
        public static CapitalActionAssetStateData CapitalActionStateOf(string assetId)
        {
            lock (s_Lock)
            {
                CapitalActionStateData state = s_CapitalActions;
                if (state == null || state.Assets == null || string.IsNullOrEmpty(assetId))
                {
                    return null;
                }

                for (int i = 0; i < state.Assets.Count; i++)
                {
                    CapitalActionAssetStateData entry = state.Assets[i];
                    if (entry != null && string.Equals(entry.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                    {
                        CapitalActionAssetStateData copy = new CapitalActionAssetStateData();
                        copy.AssetId = entry.AssetId;
                        copy.Symbol = entry.Symbol;
                        copy.LastActionDay = entry.LastActionDay;
                        copy.LastKind = entry.LastKind;
                        copy.ActionCount = entry.ActionCount;
                        copy.UpStreak = entry.UpStreak;
                        copy.DownStreak = entry.DownStreak;
                        copy.StreakStartPrice = entry.StreakStartPrice;
                        copy.LastClose = entry.LastClose;
                        copy.LastNotice = entry.LastNotice;
                        return copy;
                    }
                }

                return null;
            }
        }

        /// <summary>
        /// **每日结算**：股本事件（增发 / 回购注销）。
        /// 每个游戏日只跑一次（由 <see cref="SettleExchangeDaily"/> 调用，排在异动监管之后）。
        ///
        /// 顺序：先释放到期限售 → 再推进趋势计数器 → 最后判定与落地（当日只落 1 件）。
        /// </summary>
        private static void SettleCapitalActions(int dayIndex)
        {
            if (s_CapitalActions == null)
            {
                s_CapitalActions = new CapitalActionStateData();
            }

            s_CapitalActions.EnsureInitialized();
            if (s_CapitalActions.LastSettledDay == dayIndex)
            {
                return;
            }

            s_CapitalActions.LastSettledDay = dayIndex;
            s_CapitalActions.PruneRecentDays(dayIndex);

            // ---- ① 释放到期的增发限售（15 个游戏日）：从"不属于任何人"变成自由流通 ----
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                if (asset.CapitalLockedShares > 0d && asset.CapitalLockUntilDay >= 0
                    && dayIndex >= asset.CapitalLockUntilDay)
                {
                    double released = asset.CapitalLockedShares;
                    asset.CapitalLockedShares = 0d;
                    asset.CapitalLockUntilDay = -1;
                    asset.RestrictedShares = Math.Max(0d, asset.RestrictedShares - released);
                    asset.CapitalActionNotice = string.Format(
                        "第 {0} 天：增发限售股 {1:0.##} 万股解禁（原占总股本 {2:0.##}%），全部转入自由流通",
                        dayIndex,
                        released / 10000d,
                        ListingRules.RestrictedPercent(asset.Shares, released));
                    ModDiagnostics.Info(string.Format(
                        "Capital action lock released: asset={0} shares={1:0} day={2}",
                        asset.Id,
                        released,
                        dayIndex));
                    // 解禁改变了限售股与自由流通（快照里的 restrictedShares / freeFloatShares /
                    // availableShares 都变） ⇒ 必须递增 Revision，否则界面会停在旧的一帧。
                    s_Revision += 1;
                }
            }

            // ---- ② 每日收盘推进"连续上涨 / 连续下跌"计数器（触发条件的唯一来源）----
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || asset.Kind != AssetKind.Stock || asset.Delisted || !(asset.Shares > 0d))
                {
                    continue;
                }

                CapitalActionAssetStateData entry = s_CapitalActions.EnsureAsset(asset.Id, asset.Symbol);
                CapitalActionRules.AdvanceStreak(entry, asset.Price);
            }

            // ---- ③ 频率闸门 + 挑"最极端"的一只（全市场每日最多 1 次）----
            if (!CapitalActionRules.PassesPerDayGate(s_CapitalActions.LastMarketActionDay, dayIndex)
                || !CapitalActionRules.PassesYearGate(s_CapitalActions.RecentActionDays, dayIndex))
            {
                return;
            }

            MarketAsset bestAsset = null;
            CapitalActionPlan bestPlan = null;
            double bestStrength = -1d;

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!IsCapitalActionEligible(asset))
                {
                    continue;
                }

                CapitalActionAssetStateData entry = s_CapitalActions.EnsureAsset(asset.Id, asset.Symbol);
                if (!CapitalActionRules.PassesPerAssetGate(entry.LastActionDay, dayIndex))
                {
                    continue;
                }

                CapitalActionInput input = BuildCapitalActionInput(asset, entry);
                int kind = CapitalActionKind.None;
                if (CapitalActionRules.MeetsOffering(input))
                {
                    kind = CapitalActionKind.Offering;
                }
                else if (CapitalActionRules.MeetsBuyback(input))
                {
                    kind = CapitalActionKind.Buyback;
                }
                else
                {
                    continue;
                }

                CapitalActionPlan plan = BuildCapitalActionPlan(asset, kind, dayIndex);
                if (plan == null || plan.Strength <= bestStrength)
                {
                    continue;
                }

                bestAsset = asset;
                bestPlan = plan;
                bestStrength = plan.Strength;
            }

            if (bestPlan == null)
            {
                return;
            }

            string notice;
            ApplyCapitalActionLocked(dayIndex, bestAsset, bestPlan, out notice);
        }

        /// <summary>
        /// 该标的是否可以参与股本事件：股票 / 未退市 / 股本已知 / 价格与基期价可用。
        /// 期货不是股本（没有"总股本"概念），一律排除。
        /// </summary>
        private static bool IsCapitalActionEligible(MarketAsset asset)
        {
            if (asset == null || asset.Kind != AssetKind.Stock || asset.Delisted)
            {
                return false;
            }

            if (!(asset.Shares > 0d) || !(asset.Price > 0d) || !(asset.BasePrice > 0.0001d))
            {
                return false;
            }

            return true;
        }

        /// <summary>把某标的的行情 + 它的趋势计数器装成规则输入（纯数据，供 <see cref="CapitalActionRules"/> 判定）。</summary>
        private static CapitalActionInput BuildCapitalActionInput(MarketAsset asset, CapitalActionAssetStateData entry)
        {
            CapitalActionInput input = new CapitalActionInput();
            input.AssetId = asset.Id ?? string.Empty;
            input.Symbol = asset.Symbol ?? string.Empty;
            input.Price = asset.Price;
            input.BasePrice = asset.BasePrice;
            input.TotalShares = asset.Shares;
            input.RestrictedShares = asset.RestrictedShares > 0d ? asset.RestrictedShares : 0d;
            input.FreeFloatShares = asset.FreeFloatShares();
            input.UpStreak = entry == null ? 0 : entry.UpStreak;
            input.DownStreak = entry == null ? 0 : entry.DownStreak;
            input.StreakStartPrice = entry == null ? 0d : entry.StreakStartPrice;
            input.Applies = IsCapitalActionEligible(asset);
            return input;
        }

        /// <summary>
        /// 算出这一次事件的**具体方案**（比例 / 股数 / 价格）。
        ///
        /// 随机性来源：<see cref="CapitalActionRules.Roll"/>（assetId + 游戏日 + 盐的确定性哈希）。
        /// 不用 <see cref="Random"/>：状态全部随存档往返，一个没存盘的骰子会让读档后结果不一致。
        /// 返回 null 表示"这次做不成"（回购比例会被 30% 自由流通 / 市民持仓夹到不足 2%）——
        /// 宁可不做，也不做一次"看不见效果"的微型事件。
        /// </summary>
        private static CapitalActionPlan BuildCapitalActionPlan(MarketAsset asset, int kind, int dayIndex)
        {
            if (asset == null || !(asset.Shares > 0d))
            {
                return null;
            }

            double sharesBefore = asset.Shares;
            CapitalActionPlan plan = new CapitalActionPlan();
            plan.Kind = kind;
            plan.Strength = CapitalActionRules.SignalStrength(BuildCapitalActionInput(asset, null));

            if (kind == CapitalActionKind.Offering)
            {
                double rollFraction = CapitalActionRules.Roll(asset.Id, dayIndex, 7);
                double rollPrice = CapitalActionRules.Roll(asset.Id, dayIndex, 11);
                plan.Fraction = CapitalActionRules.OfferingFraction(rollFraction);
                plan.Shares = CapitalActionRules.OfferingSharesToIssue(sharesBefore, plan.Fraction);
                if (!(plan.Shares > 0d))
                {
                    return null;
                }

                plan.Price = CapitalActionRules.OfferingPrice(asset.Price, rollPrice);
                return plan;
            }

            double fraction = CapitalActionRules.BuybackFraction(CapitalActionRules.Roll(asset.Id, dayIndex, 8));
            double cancelled = CapitalActionRules.BuybackSharesToCancel(
                sharesBefore,
                asset.FreeFloatShares(),
                fraction,
                asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d);
            if (!(cancelled > 0d))
            {
                return null;
            }

            plan.Shares = cancelled;
            plan.Fraction = cancelled / sharesBefore;
            // 比例被夹到不足下限（市民持仓 / 自由流通不够）⇒ 这只标的这次不回购。
            // 断言⑤要求"回购比例在 2%~10%"，因此这里必须真的落在区间内，而不是"名义 2% 实际 0.3%"。
            if (plan.Fraction < CapitalActionRules.BuybackFractionMin - 1e-9d)
            {
                return null;
            }

            plan.Price = asset.Price;
            return plan;
        }

        /// <summary>
        /// **落地**一次股本事件：改股本 / 限售 / 市民持仓，写公告，打情绪冲击，记状态。
        /// 调用方必须已持有 <see cref="s_Lock"/>，并且已过频率闸门（本方法不重复判闸门）。
        /// </summary>
        private static bool ApplyCapitalActionLocked(
            int dayIndex,
            MarketAsset asset,
            CapitalActionPlan plan,
            out string notice)
        {
            notice = string.Empty;
            if (asset == null || plan == null || plan.Kind == CapitalActionKind.None)
            {
                return false;
            }

            double sharesBefore = asset.Shares;
            double restrictedBefore = asset.RestrictedShares > 0d ? asset.RestrictedShares : 0d;
            double freeFloatBefore = asset.FreeFloatShares();
            double locked = 0d;
            double changed = 0d;

            if (plan.Kind == CapitalActionKind.Offering)
            {
                double issued = plan.Shares;
                if (!(issued > 0d))
                {
                    return false;
                }

                // —— 增发：股本扩大；20% 计入增发限售（15 日），80% 进入自由流通。
                // 持有人的股数**一个都不动**（老股东只是被摊薄）。
                locked = CapitalActionRules.OfferingRestrictedPart(issued);
                asset.Shares = sharesBefore + issued;
                if (locked > 0d)
                {
                    asset.CapitalLockedShares = (asset.CapitalLockedShares > 0d ? asset.CapitalLockedShares : 0d) + locked;
                    asset.RestrictedShares = restrictedBefore + locked;
                    int until = dayIndex + CapitalActionRules.OfferingLockDays;
                    if (asset.CapitalLockUntilDay < until)
                    {
                        asset.CapitalLockUntilDay = until;
                    }
                }

                changed = issued;
                notice = CapitalActionRules.BuildOfferingText(
                    CapitalActionNameOf(asset), issued, plan.Price, sharesBefore, asset.Shares);
                // 折价发行 ⇒ 短期抛压（复用既有 herd 脉冲衰减，不新造冲击系统）。
                s_Market.NoteRiskShock(asset.Id, 0d, CapitalActionRules.OfferingHerdImpulse);
            }
            else
            {
                double cancelled = plan.Shares;
                if (!(cancelled > 0d))
                {
                    return false;
                }

                // —— 回购注销：股本缩小；注销的那部分**从市民 / 机构池扣**
                //（它们是市场上唯一的非玩家卖方）。玩家持仓永不扣。
                double citizenBefore = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
                double institutionBefore = s_Market.InstitutionHeldShares(asset.Id);
                double sellerTotal = citizenBefore;
                if (!(sellerTotal > 0d))
                {
                    return false;
                }

                cancelled = Math.Min(cancelled, sellerTotal);
                double institutionCut = institutionBefore > 0d
                    ? s_Market.TakeInstitutionShares(asset, cancelled * Math.Min(1d, institutionBefore / sellerTotal), plan.Price)
                    : 0d;
                double citizenCut = Math.Max(0d, cancelled - institutionCut);
                double citizenAfter = sellerTotal - cancelled;

                asset.CitizenHeldShares = citizenAfter;
                // 冻结量（T+1 / T+3）不得超过扣减后的持仓：否则"持仓 − 冻结"变成负数。
                ClampCitizenFrozenToHeldLocked(asset);
                // 市民持仓的"市值 / 数量"两栏与股数同源（界面读的是这三栏），一起改掉，
                // 避免出现"股数减了、市民持仓市值还是旧的"这种自相矛盾的快照。
                asset.CitizenHoldingQuantity = asset.CitizenHeldShares;
                asset.CitizenHoldingValue = asset.Price > 0d
                    ? asset.CitizenHeldShares * asset.Price
                    : 0d;
                asset.CitizenHeldSharesPrev = asset.CitizenHeldShares;

                asset.Shares = Math.Max(0d, sharesBefore - cancelled);
                changed = -cancelled;
                notice = CapitalActionRules.BuildBuybackText(
                    CapitalActionNameOf(asset), cancelled, plan.Price, sharesBefore, asset.Shares);
                // ===== 回购款**必须付给卖方**（第二轮审计 P0-2③）=====
                // 事故（探针实测）：公告写"回购价 X 元"、记录里也有 Price，但三桶现金一分未进
                // ⇒ 市民持仓市值凭空消失 `注销股数 × 回购价`（实测 51.7 万股 × 10.01 ≈ 517 万）。
                // 回购在经济上是"市民把股票卖回给公司" ⇒ 走与卖出**同一条**资金记账通道
                //（负数 = 市民收入），因此守恒等式 Δ现金 == 卖出 − 买入 − 手续费 + 收入 − 支出
                // 仍然逐项成立；资金池未启用时本方法原样返回、不动现金（旧行为逐位不变）。
                s_Market.SettleCitizenTradeNotional(-citizenCut * plan.Price);
                // 注销股本 ⇒ 短期正向冲击（护盘信号）。
                s_Market.NoteRiskShock(asset.Id, 0d, CapitalActionRules.BuybackHerdImpulse);
            }

            asset.CapitalActionNotice = notice;

            // —— 状态：间隔计数器 / 趋势归零（本日起重新数）/ 公告记录 ——
            CapitalActionAssetStateData entry = s_CapitalActions.EnsureAsset(asset.Id, asset.Symbol);
            entry.LastActionDay = dayIndex;
            entry.LastKind = plan.Kind;
            entry.ActionCount += 1;
            entry.LastNotice = notice;
            entry.UpStreak = 0;
            entry.DownStreak = 0;
            entry.StreakStartPrice = asset.Price;
            entry.LastClose = asset.Price;

            CapitalActionRecord record = new CapitalActionRecord();
            record.DayIndex = dayIndex;
            record.Revision = s_Revision;
            record.AssetId = asset.Id ?? string.Empty;
            record.Symbol = asset.Symbol ?? string.Empty;
            record.Kind = plan.Kind;
            record.Fraction = plan.Fraction;
            record.Shares = changed;
            record.Price = plan.Price;
            record.SharesBefore = sharesBefore;
            record.SharesAfter = asset.Shares;
            record.RestrictedAfter = asset.RestrictedShares > 0d ? asset.RestrictedShares : 0d;
            record.FreeFloatAfter = asset.FreeFloatShares();
            record.Text = notice;
            record.Impulse = plan.Kind == CapitalActionKind.Offering
                ? CapitalActionRules.OfferingHerdImpulse
                : CapitalActionRules.BuybackHerdImpulse;
            s_CapitalActions.Records.Add(record);
            while (s_CapitalActions.Records.Count > CapitalActionRules.MaxRecords)
            {
                s_CapitalActions.Records.RemoveAt(0);
            }

            s_CapitalActions.LastMarketActionDay = dayIndex;
            s_CapitalActions.RecentActionDays.Add(dayIndex);

            s_StatusMessage = notice;
            s_Revision += 1;

            // 诊断口径：股本事件必须能被"事后核对"——把改前改后一起打出来。
            ModDiagnostics.Info(string.Format(
                "Capital action {0}: asset={1} day={2} shares {3:0} -> {4:0} (delta={5:0}) fraction={6:0.####} "
                    + "price={7:0.####} restricted {8:0} -> {9:0} freeFloat {10:0} -> {11:0} locked={12:0}",
                plan.Kind == CapitalActionKind.Offering ? "offering" : "buyback",
                asset.Id,
                dayIndex,
                sharesBefore,
                asset.Shares,
                changed,
                plan.Fraction,
                plan.Price,
                restrictedBefore,
                asset.RestrictedShares,
                freeFloatBefore,
                asset.FreeFloatShares(),
                locked));
            return true;
        }

        /// <summary>
        /// 公告里用的公司名：优先中文品牌名 → 英文名 → 交易代码。
        /// （<see cref="MarketAsset"/> 没有统一的 <c>DisplayName</c> 属性，只有 Zh / En 两栏，
        /// 快照层的 <see cref="AssetQuote.DisplayName"/> 是拼装出来的。）
        /// </summary>
        private static string CapitalActionNameOf(MarketAsset asset)
        {
            if (asset == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrEmpty(asset.DisplayNameZh))
            {
                return asset.DisplayNameZh;
            }

            if (!string.IsNullOrEmpty(asset.DisplayNameEn))
            {
                return asset.DisplayNameEn;
            }

            return asset.Symbol == null ? string.Empty : asset.Symbol;
        }

        /// <summary>
        /// 冻结量（散户 T+1 / 大户 T+3 / 机构 T+3 三桶）不得超过持仓。
        /// 回购注销扣减了市民持仓后必须调用，否则 `持仓 − 冻结` 会变成负数。
        /// 三桶**按比例**缩减，保持三桶之间的相对结构。
        /// </summary>
        private static void ClampCitizenFrozenToHeldLocked(MarketAsset asset)
        {
            if (asset == null)
            {
                return;
            }

            double held = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
            double frozen = asset.CitizenFrozenSharesRetail + asset.CitizenFrozenSharesAffluent
                + asset.CitizenFrozenSharesInstitution;
            if (frozen <= held + 0.000001d)
            {
                asset.CitizenFrozenShares = frozen > 0d ? frozen : 0d;
                return;
            }

            double scale = held <= 0d ? 0d : held / frozen;
            asset.CitizenFrozenSharesRetail = Math.Floor(asset.CitizenFrozenSharesRetail * scale);
            asset.CitizenFrozenSharesAffluent = Math.Floor(asset.CitizenFrozenSharesAffluent * scale);
            asset.CitizenFrozenSharesInstitution = Math.Floor(asset.CitizenFrozenSharesInstitution * scale);
            asset.CitizenFrozenShares = asset.CitizenFrozenSharesRetail + asset.CitizenFrozenSharesAffluent
                + asset.CitizenFrozenSharesInstitution;
            if (asset.CitizenFrozenSharesRetail <= 0.5d)
            {
                asset.CitizenFrozenSharesRetail = 0d;
                asset.CitizenFrozenSettleDayRetail = -1;
            }

            if (asset.CitizenFrozenSharesAffluent <= 0.5d)
            {
                asset.CitizenFrozenSharesAffluent = 0d;
                asset.CitizenFrozenSettleDayAffluent = -1;
            }

            if (asset.CitizenFrozenSharesInstitution <= 0.5d)
            {
                asset.CitizenFrozenSharesInstitution = 0d;
                asset.CitizenFrozenSettleDayInstitution = -1;
            }
        }

        
/// <summary>
        /// **玩家「提议」公司行动**（玩法建议书第一批 ③ 的收敛版）：回购 / 增发。
        ///
        /// 背景：原版是「AI 公司按行情自发触发，玩家无从发号施令」（代码里那条
        /// 「界面不加按钮」的裁决就是为这个写的）。缺口是**长期持股除了价差没有别的故事**。
        ///
        /// 收敛点（为什么不直接开一个自由按钮）：
        /// · **立场门槛**：只能对自己**持有**的标的提议，否则玩家可以对任意公司喊回购/增发，
        ///   还能靠喊话来薅自己持仓的价差。
        /// · **闸门不豁免**：同股 20 游戏日 / 全市场每日 1 次 / 每 12 游戏日 3 次照常生效，
        ///   走的是与 AI 触发**完全相同**的 ApplyCapitalActionLocked，市场反应也一样。
        /// · **比例由玩家给**（fractionPercent，5% ~ 10%）：AI 的比例是内部掷骰子决定，
        ///   玩家提议必须自己说清"回购多少"，否则就是「系统替我决定了规模」，玩家仍旧没有主动权。
        ///
        /// status 是给界面直显的中文结果（成功 / 被哪一关拦住）。
        /// </summary>
        public static bool RequestCapitalAction(string assetId, int kind, double fractionPercent, out string status)
        {
            lock (s_Lock)
            {
                status = string.Empty;
                if (string.IsNullOrEmpty(assetId))
                {
                    return FailCapitalActionRequest("还没选标的", out status);
                }

                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return FailCapitalActionRequest("找不到这个标的", out status);
                }

                if (kind != CapitalActionKind.Offering && kind != CapitalActionKind.Buyback)
                {
                    return FailCapitalActionRequest("只支持回购 / 增发", out status);
                }

                if (!IsCapitalActionEligible(asset))
                {
                    return FailCapitalActionRequest("这只标的不支持公司行动（需为可交易股票且股本已知）", out status);
                }

                double held = ShareSupplyRules.PlayerHeldShares(s_Trading.Positions, assetId);
                if (held <= 0.0001d)
                {
                    return FailCapitalActionRequest("只对自己持有的股票提议（当前没有持仓）", out status);
                }

                if (s_Paused)
                {
                    return FailCapitalActionRequest("交易所已暂停，恢复后再提议", out status);
                }

                if (!(fractionPercent >= CapitalActionRules.kPlayerFractionMinPercent
                    && fractionPercent <= CapitalActionRules.kPlayerFractionMaxPercent))
                {
                    return FailCapitalActionRequest(
                        "提议比例必须在 " + CapitalActionRules.kPlayerFractionMinPercent.ToString("0.#")
                        + "% ~ " + CapitalActionRules.kPlayerFractionMaxPercent.ToString("0.#") + "% 之间",
                        out status);
                }

                if (s_CapitalActions == null)
                {
                    s_CapitalActions = new CapitalActionStateData();
                }

                s_CapitalActions.EnsureInitialized();

                int day = s_Market.DayIndex;
                if (!CapitalActionRules.PassesPerDayGate(s_CapitalActions.LastMarketActionDay, day))
                {
                    return FailCapitalActionRequest(
                        "提议被拒：全市场每个游戏日最多 " + CapitalActionRules.MaxActionsPerDay.ToString()
                        + " 次公司行动，今天已经用掉了",
                        out status);
                }

                if (!CapitalActionRules.PassesYearGate(s_CapitalActions.RecentActionDays, day))
                {
                    return FailCapitalActionRequest(
                        "提议被拒：" + CapitalActionRules.GameDaysPerYear.ToString() + " 个游戏日内最多 "
                        + CapitalActionRules.MaxActionsPerYear.ToString() + " 次公司行动",
                        out status);
                }

                CapitalActionAssetStateData entry = s_CapitalActions.EnsureAsset(asset.Id, asset.Symbol);
                if (!CapitalActionRules.PassesPerAssetGate(entry.LastActionDay, day))
                {
                    int nextDay = entry.LastActionDay + CapitalActionRules.MinDaysBetweenActions;
                    return FailCapitalActionRequest(
                        "提议被拒：同一只股票两次公司行动至少间隔 "
                        + CapitalActionRules.MinDaysBetweenActions.ToString() + " 个游戏日（上次第 "
                        + entry.LastActionDay.ToString() + " 天，最早第 " + nextDay.ToString() + " 天）",
                        out status);
                }

                string reason;
                CapitalActionPlan plan = BuildPlayerCapitalActionPlan(
                    asset, kind, day, fractionPercent / 100d, out reason);
                if (plan == null)
                {
                    return FailCapitalActionRequest("提议被拒：" + reason, out status);
                }

                string notice;
                if (!ApplyCapitalActionLocked(day, asset, plan, out notice))
                {
                    return FailCapitalActionRequest("提议被拒：股本事件没能落地", out status);
                }

                status = string.IsNullOrEmpty(notice) ? "提议已通过" : "提议已通过：" + notice;
                s_LastCapitalActionStatus = status;
                ModDiagnostics.Info("Player capital action accepted: " + assetId
                    + " kind=" + kind.ToString()
                    + " requestedPercent=" + fractionPercent.ToString("0.#")
                    + " actualFraction=" + plan.Fraction.ToString("0.000"));
                return true;
            }
        }

        /// <summary>提议失败：统一回填状态文案（界面靠它显示原因，不能只留"点了没反应"）。</summary>
        private static bool FailCapitalActionRequest(string reason, out string status)
        {
            status = reason;
            s_LastCapitalActionStatus = reason;
            ModDiagnostics.Info("Capital action request rejected: " + reason);
            return false;
        }

        /// <summary>
        /// 玩家提议用的股本事件计划：**比例由玩家指定**，其余口径（价格、可回购上限、
        /// 2% 下限）与 AI 触发完全一致。失败时 reason 给出人话原因。
        /// </summary>
        private static CapitalActionPlan BuildPlayerCapitalActionPlan(
            MarketAsset asset, int kind, int dayIndex, double fraction, out string reason)
        {
            reason = string.Empty;
            if (asset == null || !(asset.Shares > 0d))
            {
                reason = "这只标的没有已知股本";
                return null;
            }

            CapitalActionPlan plan = new CapitalActionPlan();
            plan.Kind = kind;
            plan.Strength = CapitalActionRules.SignalStrength(BuildCapitalActionInput(asset, null));
            double sharesBefore = asset.Shares;

            if (kind == CapitalActionKind.Offering)
            {
                plan.Fraction = fraction;
                plan.Shares = CapitalActionRules.OfferingSharesToIssue(sharesBefore, fraction);
                if (!(plan.Shares > 0d))
                {
                    reason = "按这个比例算出来的增发股数是 0";
                    return null;
                }

                plan.Price = CapitalActionRules.OfferingPrice(
                    asset.Price, CapitalActionRules.Roll(asset.Id, dayIndex, 11));
                return plan;
            }

            // 回购注销：只能从市民 / 机构池里扣（玩家持仓永不扣，见文件顶部的玩家裁决）。
            double cancelable = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
            double cancelled = CapitalActionRules.BuybackSharesToCancel(
                sharesBefore, asset.FreeFloatShares(), fraction, cancelable);
            if (!(cancelled > 0d))
            {
                reason = "现在没有可回购的流通股（市民 / 机构手里没有这只股票可卖）";
                return null;
            }

            plan.Shares = cancelled;
            plan.Fraction = cancelled / sharesBefore;
            if (plan.Fraction < CapitalActionRules.BuybackFractionMin - 1e-9d)
            {
                reason = "可回购股数不足总股本的 2%（流通盘太小）";
                return null;
            }

            plan.Price = asset.Price;
            return plan;
        }

// ===== 并购套利（玩法建议书第二批 ⑦ · 经济侧）=====
        //
        // 上一轮只让玩家"看见"价差；这一段才让套利真的成立：
        //   · 要约期内，目标价每天被往**套利报价**拉一段（不做瞬间跳变）；
        //   · 窗口到期，按 ResolvesAsCompleted(提案 id, 概率) 结算 —— 同一提案永远同一结果（读档不重抽）；
        //   · 成交 ⇒ 玩家在**要约价**被兑付，然后走既有 ApproveMerger（换股 / 退市 / 更名都是它的活）；
        //   · 失败 ⇒ 价格**跌回独立价**，玩家浮亏留在自己账上（这才是风险的那一半）。
        //
        // 三条硬约束，破了任何一条这个功能就是印钞机：
        //   ① 要约期内价格**永不超过要约价**（cap = offer × 0.999）；
        //   ② 概率永远 < 1（MergerArbitrageRules 已经夹死）；
        //   ③ 失败必须把价格打回独立价，不能"停在折价上"。
        // =====================================================================

        /// <summary>
        /// 取（必要时生成）结算盐。
        ///
        /// 生成源用 <c>Guid.NewGuid()</c> 的哈希：域名层不引 UnityEngine，也不能用
        /// <c>string.GetHashCode()</c>（.NET 每个进程加随机种子 —— 那样存读档就会重抽，
        /// 直接违反"同一提案永远同一结果"）。
        /// </summary>
        private static long EnsureArbitrationSecret()
        {
            if (s_ArbitrationSecret != 0L)
            {
                return s_ArbitrationSecret;
            }

            string raw = Guid.NewGuid().ToString("N");
            long secret = MergerArbitrageRules.SecretFromSeed(raw);

            s_ArbitrationSecret = secret;
            ModDiagnostics.Info("Merger arbitration salt generated for this save.");
            return secret;
        }

        /// <summary>要约期内价格每天向套利报价靠拢的比例（35%：约 5 天吃掉大部分价差）。</summary>
        private const double kArbitragePullRate = 0.35d;

        /// <summary>
        /// **每日并购套利结算**（排在分红之后：分红改过价，套利要基于最新价算）。
        /// </summary>
        private static void SettleMergerArbitrage(int dayIndex)
        {
            // 套利只在"市场自己裁决"的模式下成立。
            // 需要玩家审批时（ApprovalRequired）不动价：这时候价格反映的是"等一个决定"，
            // 不是"等市场出结果"，把价格往套利报价上拉会误导玩家（也会让别的系统的
            // 涨跌榜 / 换手率口径跟着变，属于跨系统的隐性影响）。
            if (!s_MergerSettings.Enabled || s_MergerSettings.ApprovalRequired)
            {
                return;
            }

            if (s_MergerProposals == null || s_MergerProposals.Count == 0)
            {
                return;
            }

            // 收盘（周末 / 午休 / 熔断）时价格必须是冻的 —— 这条不变量有既有断言守着
            // （"Closed market: every asset must be frozen"）。要约期的拉扯也一样：
            // 冻结日不动价，等下一个交易日再拉/再结算。
            if (PricesFrozen)
            {
                return;
            }

            // 倒序遍历：结算可能把提案从列表里摘掉（ApproveMerger / RejectMerger）。
            for (int i = s_MergerProposals.Count - 1; i >= 0; i--)
            {
                MergerProposal proposal = s_MergerProposals[i];
                if (proposal == null)
                {
                    continue;
                }

                MarketAsset target = FindAsset(proposal.TargetId);
                if (target == null || !(target.Price > 0d) || target.Delisted)
                {
                    continue;
                }

                // 旧档里的提案没有独立价：用当前价补上（此后才有"跌回去"这件事）。
                if (!(proposal.StandalonePrice > 0d))
                {
                    proposal.StandalonePrice = target.Price;
                }

                int elapsed = dayIndex - proposal.ProposedDay;
                if (elapsed < 0)
                {
                    elapsed = 0;
                }

                double probability = MergerArbitrageRules.CompletionProbability(
                    proposal.ProposalId,
                    proposal.PremiumPercent,
                    proposal.AcquirerMarketCap,
                    proposal.TargetMarketCap,
                    elapsed,
                    MergerArbitrageRules.kOfferWindowDays);

                double offer = MergerArbitrageRules.OfferPrice(proposal.StandalonePrice, proposal.PremiumPercent);
                double quote = MergerArbitrageRules.ArbitrageQuote(probability, offer, proposal.StandalonePrice);
                if (!(offer > 0d) || !(quote > 0d))
                {
                    continue;
                }

                bool expired = elapsed >= MergerArbitrageRules.kOfferWindowDays;

                if (!expired)
                {
                    // ---- 窗口内：先判"今天有没有崩"（早期破裂），再谈拉价 ----
                    //
                    // 不做这一步，窗口内就是一条**确定性上坡**：买在开头、到期前卖掉，
                    // 稳稳吃掉每天的拉价涨幅，一点风险都没有。现实中并购随时可能崩，
                    // 崩了价格立刻打回独立价 —— 这才是持有到期的代价。
                    if (MergerArbitrageRules.BreaksEarly(
                        proposal.ProposalId, EnsureArbitrationSecret(), dayIndex, probability))
                    {
                        FailMergerProposal(proposal, target, "early break");
                        continue;
                    }

                    // ---- 往报价上拉，但永不超过要约价 ----
                    double blended = target.Price + (quote - target.Price) * kArbitragePullRate;
                    double cap = offer * 0.999d;
                    if (blended > cap)
                    {
                        blended = cap;
                    }

                    if (blended > 0d && Math.Abs(blended - target.Price) > 0.000001d)
                    {
                        target.Price = blended;
                    }

                    continue;
                }

                // ---- 到期：按稳定哈希判定（同一提案永远同一结果）----
                long settlementSalt = EnsureArbitrationSecret();
                bool completed = MergerArbitrageRules.ResolvesAsCompleted(
                    proposal.ProposalId, probability, settlementSalt);

                if (!completed)
                {
                    FailMergerProposal(proposal, target, "expiry");
                    continue;
                }

                if (s_MergerSettings.ApprovalRequired)
                {
                    // 需要玩家裁决：价格停在报价上，等玩家点（这是"审批权"的全部意义）。
                    target.Price = quote;
                    continue;
                }

                // 成交：先把玩家在目标上的持仓按**要约价**兑付，再走既有批准流程。
                double paid = SettlePlayerPositionsAtPrice(target, offer, dayIndex);
                string approveStatus = ApproveMerger(proposal.ProposalId);
                ModDiagnostics.Info(string.Format(
                    "Merger arbitration COMPLETED {0} ({1}): probability {2:0.0}% offer {3:0.###} paid {4:0.00}, status={5}",
                    proposal.ProposalId, target.Symbol, probability * 100d, offer, paid, approveStatus));
            }
        }

        /// <summary>
        /// 要约**失败**（到期未获通过 / 窗口内提前破裂）的统一处置：
        /// 价格打回独立价、FairValue 按跌幅下调、落一条 Approved=false 的记录。
        ///
        /// 抽成一处是因为"到期失败"与"提前破裂"必须完全同一个口径 ——
        /// 两处各写一遍，早晚会漂移成"某一类失败不掉价"，那就是白送。
        /// </summary>
        private static void FailMergerProposal(MergerProposal proposal, MarketAsset target, string reason)
        {
            if (proposal == null || target == null)
            {
                return;
            }

            // ⚠️ 只改 Price 不够：引擎的均值回归每拍都按 1.8% 把价格往 FairValue 拉
            // （实测跌到独立价后 8 拍又涨回 +17%），那样"失败"等于白送一次反弹，
            // 套利就成了无风险。所以 FairValue 也要按同样的比例下调。
            double priceBeforeFail = target.Price > 0d ? target.Price : proposal.StandalonePrice;
            target.Price = proposal.StandalonePrice;
            if (target.FairValue > 0d && priceBeforeFail > 0d)
            {
                double fairValue = target.FairValue * (proposal.StandalonePrice / priceBeforeFail);
                target.FairValue = fairValue > 0.1d ? fairValue : 0.1d;
            }

            string status = RejectMerger(proposal.ProposalId);
            ModDiagnostics.Info(string.Format(
                "Merger arbitration FAILED ({0}) {1} ({2}): price back to {3:0.###}, status={4}",
                reason, proposal.ProposalId, target.Symbol, proposal.StandalonePrice, status));
        }

        /// <summary>
        /// 按指定价格把玩家在该标的上的持仓全部平掉（并购兑付用）。
        ///
        /// 为什么要在 ApproveMerger 之前做：批准会把目标**退市**（Shares=0、Delisted=true），
        /// 之后玩家持仓既不能交易也没有报价，很容易变成"钱就这么没了"。
        /// 这里先把价格放到要约价、用既有平仓通道（Liquidation 绕过停牌、零手续费）兑付，
        /// 再把价格还原 —— ApproveMerger 自己会按现价重算市值。
        /// </summary>
        private static double SettlePlayerPositionsAtPrice(MarketAsset target, double price, int dayIndex)
        {
            if (target == null || !(price > 0d) || s_Trading == null)
            {
                return 0d;
            }

            double savedPrice = target.Price;
            target.Price = price;

            Position[] positions = new Position[s_Trading.Positions.Count];
            s_Trading.Positions.CopyTo(positions, 0);

            double total = 0d;
            for (int i = 0; i < positions.Length; i++)
            {
                if (positions[i] == null
                    || !string.Equals(positions[i].AssetId, target.Id, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // 免费午餐闸（第二批 ⑦ 补丁）：只有**在结算日之前就持有**的仓位才按要约价兑付。
                //
                // 为什么必须有这条：结算发生在当日日结，而玩家可以在同一天白天以市场价买入、
                // 晚上就被按要约价兑付 —— 而要约期内价格被硬顶在「要约价 × 0.999」以下，
                // 于是"当天买、当天兑"变成**零风险**的价格差。那不是套利，那是对着定价规则提款。
                //
                // 当天开的仓位按实际建仓成本平掉，不授予任何并购溢价；
                // 结算前市价已被要约拉近报价，用它仍会留下无风险尾差。
                double closePrice;
                if (positions[i].OpenedDay < dayIndex)
                {
                    closePrice = price;
                }
                else if (positions[i].OpenedDay == dayIndex)
                {
                    closePrice = positions[i].EntryPrice > 0d ? positions[i].EntryPrice : savedPrice;
                }
                else
                {
                    closePrice = savedPrice;
                }
                target.Price = closePrice;

                double delta;
                string error;
                if (s_Trading.ClosePositionAtPrice(
                    positions[i].Id,
                    positions[i].Quantity,
                    target,
                    s_Market.TickIndex,
                    dayIndex,
                    FillAction.Liquidation,
                    TradeFeeOptions.None,
                    0d,
                    true,
                    closePrice,
                    out delta,
                    out error))
                {
                    total += delta;
                    s_PendingWalletDelta += delta;
                }
                else
                {
                    ModDiagnostics.Info("Merger payout close failed: " + (error == null ? "unknown" : error));
                }
            }

            target.Price = savedPrice;
            return total;
        }

        /// <summary>
        /// **并购套利面板**（第二批 ⑦）：把每份待处理要约换算成一行给界面。
        ///
        /// 只读：不改价格、不发钱、不推进状态。真正的"要约期内把价格压在报价附近"
        /// 与"到期结算"是下一步的事 —— 这里先让玩家能看见价差有多大、风险有多大，
        /// 而不是只看到一条"某公司要收购某公司"的公告。
        ///
        /// 概率与报价全部来自 MergerArbitrageRules（纯函数），界面不得自算。
        /// </summary>
        public static List<MergerArbitrageRow> ReadMergerArbitrage()
        {
            lock (s_Lock)
            {
                List<MergerArbitrageRow> rows = new List<MergerArbitrageRow>();
                if (s_MergerProposals == null || s_MergerProposals.Count == 0)
                {
                    return rows;
                }

                int today = s_LastSettledDay;

                for (int i = 0; i < s_MergerProposals.Count; i++)
                {
                    MergerProposal proposal = s_MergerProposals[i];
                    if (proposal == null)
                    {
                        continue;
                    }

                    MarketAsset target = FindAsset(proposal.TargetId);
                    if (target == null || !(target.Price > 0d))
                    {
                        continue;
                    }

                    int elapsed = today - proposal.ProposedDay;
                    if (elapsed < 0)
                    {
                        elapsed = 0;
                    }

                    double probability = MergerArbitrageRules.CompletionProbability(
                        proposal.ProposalId,
                        proposal.PremiumPercent,
                        proposal.AcquirerMarketCap,
                        proposal.TargetMarketCap,
                        elapsed,
                        MergerArbitrageRules.kOfferWindowDays);

                    double offer = MergerArbitrageRules.OfferPrice(target.Price, proposal.PremiumPercent);
                    double quote = MergerArbitrageRules.ArbitrageQuote(probability, offer, target.Price);
                    if (!(offer > 0d) || !(quote > 0d))
                    {
                        continue;
                    }

                    MergerArbitrageRow row = new MergerArbitrageRow();
                    row.ProposalId = proposal.ProposalId;
                    row.TargetId = target.Id;
                    row.TargetSymbol = target.Symbol;
                    row.AcquirerName = proposal.AcquirerName;
                    row.StandalonePrice = target.Price;
                    row.OfferPrice = offer;
                    row.QuotePrice = quote;
                    row.CompletionProbability = probability;
                    row.SpreadPercent = MergerArbitrageRules.SpreadPercent(offer, quote);
                    row.DaysElapsed = elapsed;
                    row.DaysRemaining = MergerArbitrageRules.DaysRemaining(elapsed, MergerArbitrageRules.kOfferWindowDays);
                    rows.Add(row);
                }

                return rows;
            }
        }

// ===== 分红 / 除权（玩法建议书第二批 ⑥）=====
        //
        // 规则全在 DividendRules.cs（纯函数）：股息率锚在标的上、30 游戏日派一次、除权同步。
        // 本段只做落地：算每股股息 → 改价（除权）→ 玩家钱包到账 → 市民收入排队 → 记一条记录。
        //
        // ⚠️ **钱不是凭空来的**：派息当天价格按每股股息下调，
        //   「现金 + 持仓市值」对任何持有人都不变（单测 TestDividendRules 有守恒断言）。
        //   去掉除权就是无限套利，这个功能只能在有除权的前提下存在。
        // =====================================================================

        /// <summary>分红整块状态（随存档往返，见 <see cref="ExchangeStateData.Dividends"/>）。</summary>
        private static DividendStateData s_Dividends = new DividendStateData();

        /// <summary>期权持仓状态（0.6.9 之后的新玩法）：随存档往返，见 <see cref="OptionStateData"/>。</summary>
        private static OptionStateData s_OptionBook = new OptionStateData();

        /// <summary>财报状态（0.7.0 之后的新玩法）：预告 + 已披露记录，随存档往返。</summary>
        private static EarningsStateData s_Earnings = new EarningsStateData();

        /// <summary>打新状态：在途申购与已交割记录（随存档往返）。</summary>
        private static IpoStateData s_IpoBook = new IpoStateData();

        /// <summary>董事席位状态（玩法 A）：与 s_IpoBook 同级，整块跟着存档走。</summary>
        private static DirectorSeatStateData s_DirectorSeats = new DirectorSeatStateData();

        /// <summary>分批出货在途计划（玩法 B）：随存档走，否则读档后卖单凭空消失。</summary>
        private static SellPlanStateData s_SellPlans = new SellPlanStateData();

        /// <summary>指数定投计划（玩法 D）：单对象，随存档走。</summary>
        private static DipPlan s_DipPlan = new DipPlan();

        /// <summary>大宗折价接单（玩法 C）：机构超配挂出的可接单，随存档走。</summary>
        private static BlockTradeStateData s_BlockTrades = new BlockTradeStateData();

        /// <summary>可转债（玩法 E）：按标的各一张，随存档走。</summary>
        private static ConvertibleBondBook s_Convertibles = new ConvertibleBondBook();

        /// <summary>基金经理（轻量版）：只持现金的模拟基金（最多 3 只），随存档走。</summary>
        private static List<FundState> s_Funds = new List<FundState>();

        /// <summary>
        /// 城市托底基金（真实持仓版）：默认 1 万亿专项额度，启用计划后按日自动买卖。
        /// 与 s_Funds 分开存放：托底基金不吃管理费、不分份额、不参与业绩报酬，盈亏全部留在基金自身。
        /// </summary>
        private static BackstopFundState s_Backstop = BackstopFundRules.CreateDefault(-1);

        /// <summary>最近派息记录（旧 → 新，最多 8 条）。</summary>
        public static List<DividendRecord> ReadDividendRecords()
        {
            lock (s_Lock)
            {
                List<DividendRecord> copy = new List<DividendRecord>();
                if (s_Dividends == null || s_Dividends.Records == null)
                {
                    return copy;
                }

                for (int i = 0; i < s_Dividends.Records.Count; i++)
                {
                    if (s_Dividends.Records[i] != null)
                    {
                        copy.Add(s_Dividends.Records[i]);
                    }
                }

                return copy;
            }
        }

        /// <summary>
        /// **每日派息**（排在股本事件之后：股本变了每股股息才算得准）。
        /// 每只标的每 30 游戏日派一次；没有股东（玩家 / 市民都没有持仓）⇒ 不派也不除权，
        /// 避免"没人拿钱却把价格压低"的纯通缩。
        /// </summary>
        private static void SettleDividends(int dayIndex)
        {
            if (s_Dividends == null)
            {
                s_Dividends = new DividendStateData();
            }

            s_Dividends.EnsureInitialized();

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                if (!IsCapitalActionEligible(asset))
                {
                    continue;
                }

                DividendAssetStateData entry = s_Dividends.EnsureAsset(asset.Id, asset.Symbol);
                if (entry.FirstSeenDay < 0)
                {
                    // 第一次看到这只标的：只记日子，当天不派（见 DividendRules.IsPayoutDue）。
                    entry.FirstSeenDay = dayIndex;
                    continue;
                }

                if (!DividendRules.IsPayoutDue(entry.LastPaidDay, dayIndex, entry.FirstSeenDay))
                {
                    continue;
                }

                double perShare = DividendRules.DividendPerShare(asset.Id, asset.Price);
                if (!(perShare > 0d))
                {
                    // 低价股这天派不出（除权会把价格打到地板）：不记 LastPaidDay，价格涨上来后照样会派。
                    continue;
                }

                double playerShares = ShareSupplyRules.PlayerHeldShares(s_Trading.Positions, asset.Id);
                double citizenShares = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
                // 托底基金持有的是真实股份：除权价跌多少，股息就必须补多少，否则基金价值凭空蒸发。
                double fundShares = BackstopHeldSharesOf(asset.Id);
                double playerCash = DividendRules.CashFor(playerShares, perShare);
                double citizenCash = DividendRules.CashFor(citizenShares, perShare);
                double fundCash = DividendRules.CashFor(fundShares, perShare);
                if (playerCash <= 0d && citizenCash <= 0d && fundCash <= 0d)
                {
                    continue;
                }

                double priceBefore = asset.Price;
                double priceAfter = DividendRules.ExDividendPrice(priceBefore, perShare);
                asset.Price = priceAfter;

                // 除权不是"今天跌了"：昨收同步下调，否则第二天会凭空显示一个 -1.2% 的跌幅，
                // 玩家会以为市场在跌，实际只是除权。
                if (asset.PreviousClose > 0d)
                {
                    asset.PreviousClose = DividendRules.ExDividendPrice(asset.PreviousClose, perShare);
                }

                if (playerCash > 0d)
                {
                    s_PendingWalletDelta += playerCash;
                }

                if (citizenCash > 0d)
                {
                    s_Market.QueueCitizenDividend(citizenCash);
                }

                if (fundCash > 0d)
                {
                    // 托底基金现金独立于玩家 / 市民 / 模拟基金，直接回到基金可用额度。
                    BackstopFundState backstop = EnsureBackstopLocked(dayIndex);
                    backstop.Cash += fundCash;
                    backstop.DividendCash += fundCash;
                }

                entry.LastPaidDay = dayIndex;

                DividendRecord record = new DividendRecord();
                record.DayIndex = dayIndex;
                record.AssetId = asset.Id;
                record.Symbol = asset.Symbol;
                record.DividendPerShare = perShare;
                record.PlayerCash = playerCash;
                record.CitizenCash = citizenCash;
                record.PriceBefore = priceBefore;
                record.PriceAfter = priceAfter;
                s_Dividends.Records.Add(record);

                while (s_Dividends.Records.Count > DividendRules.kMaxRecords)
                {
                    s_Dividends.Records.RemoveAt(0);
                }

                ModDiagnostics.Info(string.Format(
                    "Dividend paid {0}: {1:0.00}/share price {2:0.###}->{3:0.###} player={4:0.00} citizens={5:0.00} backstop={6:0.00}",
                    asset.Symbol, perShare, priceBefore, priceAfter, playerCash, citizenCash, fundCash));
            }
        }

        /// <summary>导出分红状态（随存档往返；记录夹到上限）。</summary>
        /// <summary>
        /// 两融化下期货侧的强平：账户级 35% 维持保证金仍然有效，但**只清期货仓**。
        /// 股票仓一律交给 <see cref="LiquidateUnderCollateralStocks"/> 按 130% 担保逐仓判定。
        /// </summary>
        private static double LiquidateFuturesOnAccountLevel(CityMetrics metrics)
        {
            double walletDeltaTotal = 0d;
            List<Position> doomed = new List<Position>();
            for (int i = 0; i < s_Trading.Positions.Count; i++)
            {
                Position position = s_Trading.Positions[i];
                if (position != null && !position.IsStock)
                {
                    doomed.Add(position);
                }
            }

            for (int i = 0; i < doomed.Count; i++)
            {
                Position position = doomed[i];
                MarketAsset asset = s_Market.FindAsset(position.AssetId);
                if (asset == null)
                {
                    continue;
                }

                double walletDelta;
                string closeError;
                double realizedBefore = s_Trading.Account.RealizedPnl;
                if (!s_Trading.ClosePosition(
                        position.Id,
                        position.Quantity,
                        asset,
                        metrics.TickIndex,
                        metrics.DayIndex,
                        FillAction.Liquidation,
                        s_Options.Fees,
                        s_StampDutyPercent,
                        true,
                        out walletDelta,
                        out closeError))
                {
                    ModDiagnostics.Info("Futures liquidation failed: " + position.Id + " " + closeError);
                    continue;
                }

                double realized = s_Trading.Account.RealizedPnl - realizedBefore;
                if (realized < 0d)
                {
                    s_LiquidationLoss += -realized;
                }

                walletDeltaTotal += walletDelta;
                s_LiquidationCount += 1;
                s_LiquidationNotional += Math.Abs(asset.Price * position.Quantity * position.Multiplier);
                s_LastLiquidationDay = metrics.DayIndex;
                s_LastLiquidationSymbol = asset.Symbol;
            }

            return walletDeltaTotal;
        }

        /// <summary>
        /// 两融化（方案 A）的**逐仓强平**：只平担保比例跌破 130% 的**股票仓**，健康仓位不动。
        ///
        /// 为什么必须改：旧口径是"账户级一条线 + CloseAll 全清"，一个仓爆掉会把同一账户里
        /// 还在盈利的仓位一起清掉（玩家报障过）。现在股票按两融担保比例逐仓判定；
        /// 期货仓仍走原来的账户级 35% 维持口径，两条线互不清扫。
        /// 返回本次强平的仓位数（0 = 没有股票仓触发，调用方再按原逻辑处理期货侧）。
        /// </summary>
        private static int LiquidateUnderCollateralStocks(CityMetrics metrics)
        {
            List<Position> doomed = new List<Position>();
            for (int i = 0; i < s_Trading.Positions.Count; i++)
            {
                Position position = s_Trading.Positions[i];
                if (position == null || !position.IsStock)
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(position.AssetId);
                if (asset == null)
                {
                    continue;
                }

                // 判定价与界面「担保比例」同源：多头按卖一、空头按买一，
                // 也就是真正平仓会拿到的价格（不再用 last price 偏乐观地估值）。
                double markPrice = position.Side == PositionSide.Long ? asset.BestBid : asset.BestAsk;
                double ratio = LeverageMarginRules.PositionCollateralRatio(position, markPrice);
                if (LeverageMarginRules.ShouldLiquidate(ratio))
                {
                    doomed.Add(position);
                }
            }

            if (doomed.Count == 0)
            {
                return 0;
            }

            for (int i = 0; i < doomed.Count; i++)
            {
                Position position = doomed[i];
                MarketAsset asset = s_Market.FindAsset(position.AssetId);
                double markPrice = asset == null
                    ? 0d
                    : (position.Side == PositionSide.Long ? asset.BestBid : asset.BestAsk);
                double marketValue = asset == null ? 0d : Math.Abs(markPrice * position.Quantity * position.Multiplier);

                double walletDelta;
                string closeError;
                double realizedBefore = s_Trading.Account.RealizedPnl;
                // 强平是系统处置：停牌不得阻断（否则持仓被永久锁死），印花税与普通平仓同口径。
                if (!s_Trading.ClosePosition(
                        position.Id,
                        position.Quantity,
                        asset,
                        metrics.TickIndex,
                        metrics.DayIndex,
                        FillAction.Liquidation,
                        s_Options.Fees,
                        s_StampDutyPercent,
                        true,
                        out walletDelta,
                        out closeError))
                {
                    ModDiagnostics.Info("Stock liquidation failed: " + position.Id + " " + closeError);
                    continue;
                }

                double realized = s_Trading.Account.RealizedPnl - realizedBefore;
                if (realized < 0d)
                {
                    s_LiquidationLoss += -realized;
                }

                s_PendingWalletDelta += walletDelta;
                s_LiquidationCount += 1;
                s_LiquidationNotional += marketValue;
                s_LastLiquidationDay = metrics.DayIndex;
                s_LastLiquidationSymbol = asset == null ? string.Empty : asset.Symbol;

                ModDiagnostics.Info(string.Format(
                    "Stock liquidated (per-position): {0} {1} qty={2} mv={3:0.##} wallet={4:0.##} loss={5:0.##}",
                    asset == null ? "?" : asset.Symbol, position.Side, position.Quantity,
                    marketValue, walletDelta, realized < 0d ? -realized : 0d));
            }

            s_Revision += 1;
            return doomed.Count;
        }

        /// <summary>董事席位：读档/首次访问时归一（旧档缺字段也不抛）。</summary>
        private static DirectorSeatStateData EnsureDirectorSeatsLocked()
        {
            if (s_DirectorSeats == null)
            {
                s_DirectorSeats = new DirectorSeatStateData();
            }

            s_DirectorSeats.EnsureInitialized();
            return s_DirectorSeats;
        }

        /// <summary>
        /// 占领董事席位（玩法 A）：持股占自由流通股本 ≥5% 时每标的可占一席。
        /// 返回给玩家看的提示（成功与被拒都用它，界面不另编文案）。
        ///
        /// 不给分红定价权（口径硬边界）：股息率锚在标的上，动它会连锁改除权与市民到账。
        /// </summary>
        public static string ClaimDirectorSeat(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "没有这只标的。";
                }

                DirectorSeatStateData book = EnsureDirectorSeatsLocked();
                DirectorSeatAsset seat = book.EnsureAsset(asset.Id, asset.Symbol);

                double held = ShareSupplyRules.PlayerHeldShares(s_Trading.Positions, asset.Id);
                double floatShares = asset.FreeFloatShares();
                string reason;

                if (!DirectorSeatRules.CanClaim(seat, (long)Math.Floor(held), (long)Math.Floor(floatShares), out reason))
                {
                    return reason;
                }

                int day = s_Market.DayIndex;
                double percent = DirectorSeatRules.OwnershipPercent((long)Math.Floor(held), (long)Math.Floor(floatShares));
                DirectorSeatRules.Claim(seat, day, (long)Math.Floor(held), percent);

                return asset.Symbol + " 董事席位已占（持股 " + percent.ToString("0.00") + "%），"
                    + "可否决一次资本动作（每 " + DirectorSeatRules.kVetoRefreshDays + " 游戏日恢复一次）。";
            }
        }

        /// <summary>
        /// 举旗否决（玩法 A）：消耗一次配额，声明该标的下一次资本动作被拦下。
        /// 真正拦截发生在 <see cref="ConsumeDirectorVetoLocked"/>（资本动作执行前调用）。
        /// </summary>
        public static string ArmDirectorVeto(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "没有这只标的。";
                }

                DirectorSeatAsset seat = EnsureDirectorSeatsLocked().Find(asset.Id);
                if (seat == null || !seat.HasSeat)
                {
                    return "你还没有这只标的的董事席位（先达到 5% 并占席）。";
                }

                int day = s_Market.DayIndex;
                if (DirectorSeatRules.IsArmed(seat))
                {
                    return "已经举旗了：下一次资本动作会被拦下，不需要重复操作。";
                }

                if (!DirectorSeatRules.ArmVeto(seat, day, "下一次资本动作"))
                {
                    return "否决配额已用完（每 " + DirectorSeatRules.kVetoRefreshDays + " 游戏日恢复 1 次）。";
                }

                return asset.Symbol + " 已举旗：该标的下一次资本动作将被否决。";
            }
        }

        /// <summary>
        /// 资本动作执行前的一致性检查（玩法 A 的拦截点，**调用方持锁**）：
        /// 若该标的的董事席位已举旗，则拦下本次动作并返回 true。
        /// </summary>
        private static bool ConsumeDirectorVetoLocked(string assetId, int day, string actionLabel)
        {
            if (s_DirectorSeats == null)
            {
                return false;
            }

            DirectorSeatAsset seat = s_DirectorSeats.Find(assetId);
            if (seat == null)
            {
                return false;
            }

            return DirectorSeatRules.TryConsumeVeto(seat, day, actionLabel);
        }

        /// <summary>分批出货：读档/首次访问归一。</summary>
        private static SellPlanStateData EnsureSellPlansLocked()
        {
            if (s_SellPlans == null)
            {
                s_SellPlans = new SellPlanStateData();
            }

            s_SellPlans.EnsureInitialized();
            return s_SellPlans;
        }

        /// <summary>
        /// 设/改分批卖单（玩法 B）：只定节奏（每日不超过当日成交量的 X%），不在这里成交。
        /// 可卖基数扣锁定由 <see cref="BlockHolderLockRules.SellableShares"/> 负责 ——
        /// 本方法只校验"目标量不超过当前持仓"，避免玩家挂一个永远卖不完的数。
        /// </summary>
        public static string SetSellPlan(string assetId, int targetShares, double dayCapPercent)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "没有这只标的。";
                }

                if (targetShares <= 0)
                {
                    return "卖出数量必须大于 0。";
                }

                double held = ShareSupplyRules.PlayerHeldShares(s_Trading.Positions, asset.Id);
                if (targetShares > held)
                {
                    return "卖出数量超过持仓（持有 " + ((long)held) + " 股）。";
                }

                SellPlanStateData book = EnsureSellPlansLocked();
                SellPlan plan = book.EnsureAsset(asset.Id, asset.Symbol);
                plan.TargetShares = targetShares;
                plan.RemainingShares = targetShares;
                plan.FilledShares = 0;
                plan.DayCapPercent = SellPlanRules.ClampDayCapPercent(dayCapPercent);
                plan.CreatedDay = s_Market.DayIndex;
                plan.Active = true;

                return asset.Symbol + " 分批出货已设：目标 " + targetShares + " 股，"
                    + "每日不超过成交量的 " + plan.DayCapPercent.ToString("0.#") + "%（锁定部分不计入）。";
            }
        }

        /// <summary>取消分批卖单（不改持仓，只停计划）。</summary>
        public static string CancelSellPlan(string assetId)
        {
            lock (s_Lock)
            {
                if (s_SellPlans == null)
                {
                    return "没有在途卖单。";
                }

                SellPlan plan = s_SellPlans.Find(assetId);
                if (plan == null)
                {
                    return "没有在途卖单。";
                }

                plan.Active = false;
                return plan.Symbol + " 分批出货已取消（剩余 " + plan.RemainingShares + " 股未卖）。";
            }
        }

        /// <summary>
        /// 分批出货日结（玩法 B）：按当日成交量与比例成交，未成交滚存。
        /// 实际卖出走与一次性卖出**完全相同**的通道（<see cref="TrySell"/>），所以资金守恒不变 ——
        /// 本段只决定"今天卖多少"，不自己动钱。
        /// </summary>
        /// <summary>标的最近一根已完成日 K 的成交量；没有日 K（新上市/停牌）返回 0。</summary>
        private static long LastDailyVolume(MarketAsset asset)
        {
            if (asset == null || asset.DailyCandles == null || asset.DailyCandles.Count == 0)
            {
                return 0L;
            }

            Candle last = asset.DailyCandles[asset.DailyCandles.Count - 1];
            if (last == null || last.Volume <= 0d)
            {
                return 0L;
            }

            return (long)Math.Floor(last.Volume);
        }

        private static void SettleSellPlans(int dayIndex)
        {
            if (s_SellPlans == null)
            {
                return;
            }

            s_SellPlans.EnsureInitialized();

            for (int i = 0; i < s_SellPlans.Plans.Count; i++)
            {
                SellPlan plan = s_SellPlans.Plans[i];
                if (plan == null || !plan.Active || plan.RemainingShares <= 0L)
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(plan.AssetId);
                if (asset == null)
                {
                    plan.Active = false;
                    continue;
                }

                // 当日成交量：取最后一根已完成日 K 的 Volume（与换手率同源；没有日 K 就算 0，
                // PlannedFill 会退回保底 1 股，清仓天数显示"暂时无法成交"）。
                long dayVolume = LastDailyVolume(asset);

                int closableTotal = 0;
                bool hasLongPosition = false;
                for (int k = 0; k < s_Trading.Positions.Count; k++)
                {
                    Position candidate = s_Trading.Positions[k];
                    if (candidate == null || candidate.Side != PositionSide.Long
                        || !string.Equals(candidate.AssetId, plan.AssetId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    hasLongPosition = true;
                    int lockedQuantity = dayIndex <= candidate.LockUntilDay
                        ? Math.Max(0, Math.Min(candidate.LockedQuantity, candidate.Quantity))
                        : 0;
                    closableTotal += Math.Max(0, candidate.Quantity - lockedQuantity);
                }

                if (!hasLongPosition)
                {
                    plan.Active = false;
                    continue;
                }

                if (closableTotal <= 0)
                {
                    plan.SkippedDays += 1;
                    continue;
                }

                long sellable = Math.Min(plan.RemainingShares, closableTotal);
                long fill = SellPlanRules.PlannedFill(dayVolume, plan.DayCapPercent, sellable);
                int closedTotal = 0;
                for (int k = s_Trading.Positions.Count - 1; k >= 0 && closedTotal < fill; k--)
                {
                    Position candidate = s_Trading.Positions[k];
                    if (candidate == null || candidate.Side != PositionSide.Long
                        || !string.Equals(candidate.AssetId, plan.AssetId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    int lockedQuantity = dayIndex <= candidate.LockUntilDay
                        ? Math.Max(0, Math.Min(candidate.LockedQuantity, candidate.Quantity))
                        : 0;
                    int closable = Math.Max(0, candidate.Quantity - lockedQuantity);
                    int closeQty = Math.Min((int)(fill - closedTotal), closable);
                    if (closeQty <= 0)
                    {
                        continue;
                    }

                    double walletDelta;
                    string error;
                    if (!ClosePosition(candidate.Id, closeQty, out walletDelta, out error))
                    {
                        plan.SkippedDays += 1;
                        continue;
                    }

                    closedTotal += closeQty;
                }

                if (closedTotal <= 0)
                {
                    plan.SkippedDays += 1;
                    continue;
                }

                plan.RemainingShares -= closedTotal;
                plan.FilledShares += closedTotal;
                plan.LastFilledDay = dayIndex;
                plan.LastFilledShares = closedTotal;

                if (SellPlanRules.IsFinished(plan))
                {
                    plan.Active = false;
                }
            }
        }

        /// <summary>分批出货只读视图（写快照用）。</summary>
        private static List<SellPlanRow> ReadSellPlanRowsLocked()
        {
            List<SellPlanRow> rows = new List<SellPlanRow>();
            if (s_SellPlans == null)
            {
                return rows;
            }

            s_SellPlans.EnsureInitialized();
            int limit = SellPlanRules.kMaxRows;

            for (int i = 0; i < s_SellPlans.Plans.Count && rows.Count < limit; i++)
            {
                SellPlan plan = s_SellPlans.Plans[i];
                if (plan == null || !plan.Active)
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(plan.AssetId);
                long dayVolume = LastDailyVolume(asset);

                SellPlanRow row = new SellPlanRow();
                row.AssetId = plan.AssetId;
                row.Symbol = plan.Symbol;
                row.TargetShares = plan.TargetShares;
                row.RemainingShares = plan.RemainingShares;
                row.FilledShares = plan.FilledShares;
                row.DayCapPercent = plan.DayCapPercent;
                row.EstimatedDays = SellPlanRules.EstimatedDays(plan.RemainingShares, dayVolume, plan.DayCapPercent);
                row.LastFilledDay = plan.LastFilledDay;
                row.LastFilledShares = plan.LastFilledShares;
                row.LockedExcludedShares = plan.LockedExcludedShares;
                rows.Add(row);
            }

            return rows;
        }

        /// <summary>定投：读档/首次访问归一（null 也不抛）。</summary>
        private static DipPlan EnsureDipLocked()
        {
            if (s_DipPlan == null)
            {
                s_DipPlan = new DipPlan();
            }

            return s_DipPlan;
        }

        /// <summary>设定/修改定投（单标的快捷入口，保留旧签名）。</summary>
        public static string SetDipPlan(string assetId, double amountPerCycle)
        {
            return SetDipPlan(assetId, amountPerCycle, DipRules.kModeSingle);
        }

        /// <summary>
        /// 设定/修改定投（玩法 D）。<paramref name="amountPerCycle"/> 传 0 = 关闭定投。
        ///
        /// <paramref name="mode"/>：
        ///  · `single`：标的是**一只真实标的**，走真实买入通道；
        ///  · `market`：按大盘指数的同一套权重买入全部可买成分股（assetId 忽略），
        ///    用于托底指数。两种模式都走真实下单，守恒不变。
        /// </summary>
        public static string SetDipPlan(string assetId, double amountPerCycle, string mode)
        {
            lock (s_Lock)
            {
                DipPlan plan = EnsureDipLocked();
                string normalizedMode = DipRules.NormalizeMode(mode);

                if (amountPerCycle <= 0d)
                {
                    plan.Enabled = false;
                    return "定投已关闭。";
                }

                double amount = DipRules.ClampAmount(amountPerCycle);
                bool modeChanged = !string.Equals(
                    DipRules.NormalizeMode(plan.Mode),
                    normalizedMode,
                    StringComparison.OrdinalIgnoreCase);

                if (DipRules.IsWholeMarket(normalizedMode))
                {
                    int constituents = CountMarketDipCandidates();
                    if (constituents <= 0)
                    {
                        return "市场上没有可定投的成分股。";
                    }

                    // 模式 / 篮子变了就把累计量清零：否则单只的成本线会串进全市场汇总，均价失真。
                    if (modeChanged || !string.IsNullOrEmpty(plan.AssetId))
                    {
                        ResetDipAccumulation(plan);
                    }

                    plan.Mode = normalizedMode;
                    plan.AssetId = string.Empty;
                    plan.Enabled = true;
                    plan.AmountPerCycle = amount;

                    return "全市场定投已开启：每 " + DipRules.CycleDays + " 游戏日按指数权重买入 "
                        + constituents.ToString() + " 只成分股，每期 " + amount.ToString("0")
                        + " 元（不足一手自动跳过，不透支）。";
                }

                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "没有这只标的。";
                }

                // 换标的 / 换模式时把累计量清零（否则成本线会串到另一只票上，玩家看到假均价）。
                if (modeChanged || !string.Equals(plan.AssetId, asset.Id, StringComparison.OrdinalIgnoreCase))
                {
                    ResetDipAccumulation(plan);
                }

                plan.Mode = normalizedMode;
                plan.AssetId = asset.Id;
                plan.Enabled = true;
                plan.AmountPerCycle = amount;

                return asset.Symbol + " 定投已开启：每 " + DipRules.CycleDays + " 游戏日投入 "
                    + amount.ToString("0") + " 元（现金不足当日跳过，不透支）。";
            }
        }

        /// <summary>切换标的 / 模式时清空累计量（跳过次数属于历史，保留）。</summary>
        private static void ResetDipAccumulation(DipPlan plan)
        {
            plan.Shares = 0L;
            plan.TotalCost = 0d;
            plan.AvgCost = 0d;
            plan.LastBuyDay = 0;
            plan.LastBoughtCount = 0;
            plan.LastSpent = 0d;
        }

        /// <summary>
        /// 全市场定投当前**可买**的成分股数量：与指数成分同一口径，再排除停牌 /
        /// 退市整理期（这些标的 `PlaceOrder` 会拒，事先排除才能给出准确的数量）。
        /// </summary>
        private static int CountMarketDipCandidates()
        {
            int count = 0;
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!MarketEngine.IsIndexConstituent(asset) || !(asset.Price > 0d))
                {
                    continue;
                }

                // 未解锁 = PlaceOrder 必拒（进度门），先排除才能给出真实的「可买」数量。
                if (!asset.Unlocked || asset.Suspended || RiskWarningRules.BlocksOpening(asset.RiskState))
                {
                    continue;
                }

                count += 1;
            }

            return count;
        }

        /// <summary>
        /// 定投日结（玩法 D）：到周期就按当日价买入，走真实下单通道。
        /// 买入必须整手（BoardAccessRules），所以按手数向下取整；1 手都买不到就跳过并记原因。
        /// </summary>
        private static void SettleDip(int dayIndex)
        {
            DipPlan plan = s_DipPlan;
            if (plan == null || !plan.Enabled)
            {
                return;
            }

            if (!DipRules.IsDueDay(dayIndex, plan.LastBuyDay))
            {
                return;
            }

            if (DipRules.IsWholeMarket(plan.Mode))
            {
                SettleDipMarket(plan, dayIndex);
                return;
            }

            if (string.IsNullOrEmpty(plan.AssetId))
            {
                return;
            }

            MarketAsset asset = s_Market.FindAsset(plan.AssetId);
            if (asset == null)
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = "标的已不存在";
                return;
            }

            double price = asset.Price;
            double amount = DipRules.ClampAmount(plan.AmountPerCycle);
            string reason;

            // 现金判断用账本余额（与下单通道同源：PlaceOrder 会自己再校验一次）。
            if (DipRules.ShouldSkip(amount, s_Trading.Account.Cash, price, out reason))
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = reason;
                return;
            }

            int lotShares = Math.Max(1, BoardAccessRules.MinBuyShares(asset.Board));
            int lots = (int)Math.Floor(amount / (price * lotShares));
            if (lots <= 0)
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = "金额买不到 1 手（" + lotShares + " 股）";
                return;
            }

            OrderRequest req = new OrderRequest();
            req.AssetId = asset.Id;
            req.Side = OrderSide.Long;
            req.Quantity = lots * lotShares;
            req.Leverage = 1d;
            req.LimitPrice = 0d;

            double walletDelta;
            string error;
            if (!PlaceOrder(req, 1d, out walletDelta, out error))
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = string.IsNullOrEmpty(error) ? "下单被拒" : error;
                return;
            }

            int bought = req.Quantity;
            double spent = (double)bought * price;
            plan.Shares += bought;
            plan.TotalCost += spent;
            plan.AvgCost = DipRules.AverageCost(plan.TotalCost, plan.Shares);
            plan.LastBuyDay = dayIndex;
            plan.LastBoughtCount = 1;
            plan.LastSpent = spent;
            plan.LastSkipReason = string.Empty;
        }

        /// <summary>
        /// 全市场定投日结：把每期金额按**指数权重**拆到全部可买成分股，逐只走真实下单通道。
        ///
        /// 口径：
        ///  · 权重取 `MarketEngine.IndexWeightOf`（与大盘点位同一份权重，含单只 10% 上限）；
        ///    读档首拍权重表尚未建立时，`DipRules.AllocateByWeight` 自动退化为等权；
        ///  · 每只预算再按板块整手向下取整，不足 1 手的标的当期跳过（不硬凑、不白送）；
        ///  · 总预算 = 每期金额，未花完的钱留在账上；现金不足整期跳过（沿用单标的红线，绝不透支）；
        ///  · 当日一只都没买成 ⇒ 不推进 LastBuyDay，第二天继续尝试（与单标的跳过语义一致）。
        /// </summary>
        private static void SettleDipMarket(DipPlan plan, int dayIndex)
        {
            double amount = DipRules.ClampAmount(plan.AmountPerCycle);
            string reason;

            // price 传 1 作哨兵：全市场模式的价格有效性逐只判断，这里只检查金额与现金。
            if (DipRules.ShouldSkip(amount, s_Trading.Account.Cash, 1d, out reason))
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = reason;
                plan.LastBoughtCount = 0;
                plan.LastSpent = 0d;
                return;
            }

            List<MarketAsset> candidates = new List<MarketAsset>();
            List<double> weights = new List<double>();
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!MarketEngine.IsIndexConstituent(asset) || !(asset.Price > 0d))
                {
                    continue;
                }

                // 未解锁 / 停牌 / 退市整理期：PlaceOrder 会拒，事先排除并让其余标的按权重分完预算。
                if (!asset.Unlocked || asset.Suspended || RiskWarningRules.BlocksOpening(asset.RiskState))
                {
                    continue;
                }

                candidates.Add(asset);
                weights.Add(s_Market.IndexWeightOf(asset));
            }

            if (candidates.Count == 0)
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = "没有可买成分股（停牌 / 无报价）";
                plan.LastBoughtCount = 0;
                plan.LastSpent = 0d;
                return;
            }

            double[] budgets = DipRules.AllocateByWeight(amount, weights);
            int boughtCount = 0;
            int skippedCount = 0;
            long totalShares = 0L;
            double spent = 0d;
            string lastError = string.Empty;

            for (int i = 0; i < candidates.Count; i++)
            {
                MarketAsset asset = candidates[i];
                double price = asset.Price;
                int lotShares = Math.Max(1, BoardAccessRules.MinBuyShares(asset.Board));
                long shares = DipRules.WholeLotSharesFor(budgets[i], price, lotShares);
                if (shares <= 0L)
                {
                    skippedCount += 1;
                    continue;
                }

                // OrderRequest.Quantity 是 int：超出时宁可不买，也不能截断成非整手数量。
                if (shares > (long)int.MaxValue)
                {
                    skippedCount += 1;
                    continue;
                }

                OrderRequest req = new OrderRequest();
                req.AssetId = asset.Id;
                req.Side = OrderSide.Long;
                req.Quantity = (int)shares;
                req.Leverage = 1d;
                req.LimitPrice = 0d;

                double walletDelta;
                string error;
                if (!PlaceOrder(req, 1d, out walletDelta, out error))
                {
                    skippedCount += 1;
                    if (string.IsNullOrEmpty(lastError))
                    {
                        lastError = error;
                    }

                    continue;
                }

                // PlaceOrder 可能夹取数量（股本上限等），成交数以请求对象回写为准。
                int filled = req.Quantity;
                boughtCount += 1;
                totalShares += filled;
                spent += (double)filled * price;
            }

            plan.LastBoughtCount = boughtCount;
            plan.LastSpent = spent;
            plan.Shares += totalShares;
            plan.TotalCost += spent;
            plan.AvgCost = DipRules.AverageCost(plan.TotalCost, plan.Shares);

            if (boughtCount <= 0)
            {
                plan.SkippedCount += 1;
                plan.LastSkipReason = !string.IsNullOrEmpty(lastError)
                    ? "本期未买入：" + lastError
                    : "本期未买入（每只都买不到 1 手）";
                return;
            }

            plan.LastBuyDay = dayIndex;
            plan.LastSkipReason = skippedCount > 0
                ? "本期买入 " + boughtCount.ToString() + "/" + candidates.Count.ToString()
                    + " 只，" + skippedCount.ToString() + " 只不足一手或被拒"
                    + (string.IsNullOrEmpty(lastError) ? string.Empty : "：" + lastError)
                : string.Empty;
        }

        /// <summary>定投只读视图（写快照用；未开启时 Enabled=false，前端据此给引导文案）。</summary>
        private static DipRow ReadDipRowLocked()
        {
            DipPlan plan = s_DipPlan;
            DipRow row = new DipRow();
            row.CycleDays = DipRules.CycleDays;
            // 未开启时也给出当前可买成分股数量：前端据此显示「全市场可买 N 只」的引导。
            row.ConstituentCount = CountMarketDipCandidates();

            if (plan == null)
            {
                return row;
            }

            row.Mode = DipRules.NormalizeMode(plan.Mode);
            row.AssetId = plan.AssetId ?? string.Empty;
            row.Symbol = string.Empty;
            if (DipRules.IsWholeMarket(row.Mode))
            {
                // 全市场模式没有单一标的：给一个稳定的展示名，界面不必自己拼文案。
                row.AssetId = string.Empty;
                row.Symbol = "全市场";
            }
            else if (!string.IsNullOrEmpty(row.AssetId))
            {
                MarketAsset asset = s_Market.FindAsset(row.AssetId);
                if (asset != null)
                {
                    row.Symbol = asset.Symbol;
                }
            }

            row.Enabled = plan.Enabled;
            row.AmountPerCycle = plan.AmountPerCycle;
            row.Shares = plan.Shares;
            row.TotalCost = plan.TotalCost;
            row.AvgCost = plan.AvgCost;
            row.LastBuyDay = plan.LastBuyDay;
            row.SkippedCount = plan.SkippedCount;
            row.LastBoughtCount = plan.LastBoughtCount;
            row.LastSpent = plan.LastSpent;
            row.LastSkipReason = plan.LastSkipReason ?? string.Empty;
            return row;
        }

        // =====================================================================
        // 基金经理（轻量版）—— 只持现金的模拟基金
        //
        // 铁律（docs/fund-manager/spec.md §2 / §5）：
        //   · 基金不持真实股票，不进入 ShareSupply / 可买池；
        //   · 外部申购 / 赎回 / 策略盈亏 / 调仓成本全部经
        //     s_Market.SettleCitizenTradeNotional 与市民三桶现金对冲；
        //   · 市民资金池未启用时，外部结算全部冻结（NAV 不变）；
        //   · 费用一律 min(费用, 基金现金)，绝不透支。
        // =====================================================================

        /// <summary>基金列表归一（null / 已清盘的隔日记录都在这里清理）。</summary>
        private static List<FundState> EnsureFundsLocked()
        {
            if (s_Funds == null)
            {
                s_Funds = new List<FundState>();
            }

            return s_Funds;
        }

        private static int CountActiveFundsLocked()
        {
            List<FundState> funds = EnsureFundsLocked();
            int count = 0;
            for (int i = 0; i < funds.Count; i++)
            {
                FundState fund = funds[i];
                if (fund != null && !fund.Closed)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>清掉"已清盘且不是今天"的留痕行（快照当天还能看到一条提示）。</summary>
        private static void PruneClosedFundsLocked(int dayIndex)
        {
            List<FundState> funds = EnsureFundsLocked();
            for (int i = funds.Count - 1; i >= 0; i--)
            {
                FundState fund = funds[i];
                if (fund == null)
                {
                    funds.RemoveAt(i);
                    continue;
                }

                if (fund.Closed && fund.ClosedDay < dayIndex)
                {
                    funds.RemoveAt(i);
                }
            }
        }

        private static FundState FindActiveFundLocked(string fundId)
        {
            if (string.IsNullOrEmpty(fundId))
            {
                return null;
            }

            List<FundState> funds = EnsureFundsLocked();
            for (int i = 0; i < funds.Count; i++)
            {
                FundState fund = funds[i];
                if (fund != null && !fund.Closed
                    && string.Equals(fund.Id, fundId, StringComparison.OrdinalIgnoreCase))
                {
                    return fund;
                }
            }

            return null;
        }

        private static bool FundIdExistsLocked(string fundId)
        {
            List<FundState> funds = EnsureFundsLocked();
            for (int i = 0; i < funds.Count; i++)
            {
                FundState fund = funds[i];
                if (fund != null && string.Equals(fund.Id, fundId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string NextFundIdLocked(int dayIndex)
        {
            int serial = 1;
            string id = "fund-" + serial + "-" + dayIndex;
            while (FundIdExistsLocked(id))
            {
                serial++;
                id = "fund-" + serial + "-" + dayIndex;
            }

            return id;
        }

        /// <summary>创建基金：等级 ≥3、最多 3 只、名称合法、种子在区间、玩家现金足够。</summary>
        public static string CreateFund(string name, int strategyValue, double seed, double mgmtPercent)
        {
            lock (s_Lock)
            {
                if (s_Exchange.Level < FundRules.kUnlockLevel)
                {
                    return "交易所等级不足：基金经理需要等级 " + FundRules.kUnlockLevel + "。";
                }

                List<FundState> funds = EnsureFundsLocked();
                PruneClosedFundsLocked(s_Metrics.DayIndex);
                if (CountActiveFundsLocked() >= FundRules.kMaxFunds)
                {
                    return "最多同时管理 " + FundRules.kMaxFunds + " 只基金。";
                }

                string reason;
                if (!FundRules.ValidateName(name, out reason))
                {
                    return reason;
                }

                if (!FundRules.IsSeedValid(seed))
                {
                    return "种子资金需在 " + FundRules.kMinSeed.ToString("0")
                        + "–" + FundRules.kMaxSeed.ToString("0") + " 之间。";
                }

                if (seed > s_Trading.Account.Cash)
                {
                    return "账户现金不足，无法出资 " + seed.ToString("0") + "。";
                }

                FundState fund = new FundState();
                fund.Id = NextFundIdLocked(s_Metrics.DayIndex);
                fund.Name = name.Trim();
                fund.Strategy = FundRules.ParseStrategy(strategyValue);
                fund.CreatedDay = s_Metrics.DayIndex;
                fund.SeedCapital = seed;
                fund.Cash = seed;
                fund.PlayerShares = seed;
                fund.TotalShares = seed;
                fund.Nav = FundRules.kNavStart;
                fund.HighWaterNav = FundRules.kNavStart;
                fund.MgmtFeeAnnual = FundRules.ClampMgmtFeePercent(mgmtPercent);
                fund.ExternalHighWaterValue = 0d;
                fund.CitizenFeePaid = 0d;
                fund.Open = true;
                fund.Notice = "基金已成立，等待首个交易日结算。";
                fund.NavHistory.Add(FundRules.kNavStart);
                funds.Add(fund);

                // 玩家钱包 → 基金现金：只在玩家内部搬运，守恒。
                s_PendingWalletDelta -= seed;
                s_Revision += 1;
                return "基金「" + fund.Name + "」已成立（" + FundRules.Describe(fund.Strategy)
                    + "），种子资金 " + seed.ToString("0") + "。";
            }
        }

        /// <summary>玩家申购：钱包 → 基金，按当前 NAV 折份额。</summary>
        public static string SubscribeFundPlayer(string fundId, double amount)
        {
            lock (s_Lock)
            {
                if (double.IsNaN(amount) || double.IsInfinity(amount) || amount < FundRules.kMinPlayerFlow)
                {
                    return "单次申购不能低于 " + FundRules.kMinPlayerFlow.ToString("0") + "。";
                }

                FundState fund = FindActiveFundLocked(fundId);
                if (fund == null)
                {
                    return "没有这只基金。";
                }

                if (amount > s_Trading.Account.Cash)
                {
                    return "账户现金不足。";
                }

                double nav = FundRules.NavOf(fund.Cash, fund.TotalShares);
                double shares = FundRules.SharesFor(amount, nav);
                if (!(shares > 0d))
                {
                    return "当前净值无法折算份额。";
                }

                fund.Cash += amount;
                fund.PlayerShares += shares;
                fund.TotalShares += shares;
                fund.Nav = FundRules.NavOf(fund.Cash, fund.TotalShares);
                fund.Notice = "玩家申购 " + amount.ToString("0") + "。";

                s_PendingWalletDelta -= amount;
                s_Revision += 1;
                return "已申购 " + amount.ToString("0") + "，获得 " + shares.ToString("0.00") + " 份。";
            }
        }

        /// <summary>玩家赎回：基金 → 钱包，按当前 NAV 销毁份额。</summary>
        public static string RedeemFundPlayer(string fundId, double amount)
        {
            lock (s_Lock)
            {
                if (double.IsNaN(amount) || double.IsInfinity(amount) || amount < FundRules.kMinPlayerFlow)
                {
                    return "单次赎回不能低于 " + FundRules.kMinPlayerFlow.ToString("0") + "。";
                }

                FundState fund = FindActiveFundLocked(fundId);
                if (fund == null)
                {
                    return "没有这只基金。";
                }

                double nav = FundRules.NavOf(fund.Cash, fund.TotalShares);
                double playerValue = fund.PlayerShares * nav;
                if (amount > playerValue + 0.0001d)
                {
                    return "赎回金额超过你的持仓市值。";
                }

                if (amount > fund.Cash)
                {
                    amount = fund.Cash;
                }

                if (!(amount > 0d))
                {
                    return "基金现金不足，无法赎回。";
                }

                double shares = FundRules.SharesFor(amount, nav);
                if (shares > fund.PlayerShares)
                {
                    shares = fund.PlayerShares;
                    amount = shares * nav;
                }

                if (!(shares > 0d) || !(amount > 0d))
                {
                    return "当前净值无法折算份额。";
                }

                fund.Cash -= amount;
                fund.PlayerShares -= shares;
                if (fund.PlayerShares < 0d)
                {
                    fund.PlayerShares = 0d;
                }

                fund.TotalShares = fund.PlayerShares + fund.ExternalShares;
                fund.Nav = FundRules.NavOf(fund.Cash, fund.TotalShares);
                fund.Notice = "玩家赎回 " + amount.ToString("0") + "。";

                s_PendingWalletDelta += amount;
                s_Revision += 1;
                return "已赎回 " + amount.ToString("0") + "，销毁 " + shares.ToString("0.00") + " 份。";
            }
        }

        /// <summary>开关外部申购（不动钱，只改入口）。</summary>
        public static string SetFundOpen(string fundId, bool open)
        {
            lock (s_Lock)
            {
                FundState fund = FindActiveFundLocked(fundId);
                if (fund == null)
                {
                    return "没有这只基金。";
                }

                fund.Open = open;
                fund.Notice = open ? "已开放外部申购。" : "已暂停外部申购。";
                s_Revision += 1;
                return fund.Notice;
            }
        }

        /// <summary>玩家主动清盘（外部份额必须能通过市民池兑付，否则拒绝）。</summary>
        public static string CloseFund(string fundId)
        {
            lock (s_Lock)
            {
                FundState fund = FindActiveFundLocked(fundId);
                if (fund == null)
                {
                    return "没有这只基金。";
                }

                // CloseFundLocked 成功时自己递增 revision；失败/取消时不能假装有变更。
                return CloseFundLocked(fund, "玩家发起清盘。");
            }
        }

        /// <summary>
        /// 基金 ↔ 市民的唯一资金收口：调既有 <see cref="MarketEngine.SettleCitizenTradeNotional"/>，
        /// 并用三桶现金**前后差**校准实际成交额。
        ///
        /// 为什么不能直接用返回值：交易收口按三桶权重分摊，某个桶现金为 0 时该桶份额会被
        /// ClampCash 截掉（引擎既有行为，SeedTierWeights 在未启用时与启用后权重不同也会触发）。
        /// 若基金按返回值入账，就会出现"市民没扣那么多、基金却收到全额"的印钱。
        /// 正成交额（申购 / 正盈亏）只入账 `实际扣款 − 实际费用`；负成交额（赎回 / 负盈亏）
        /// 由市民收款，按返回的全额卖出额由基金支付。
        /// </summary>
        private static double FundSettleCitizenNotional(double signedNotional, out double citizenFee)
        {
            citizenFee = 0d;
            if (double.IsNaN(signedNotional) || double.IsInfinity(signedNotional) || signedNotional == 0d)
            {
                return 0d;
            }

            double before = s_Market.CitizenCashTotal;
            double settled = s_Market.SettleCitizenTradeNotional(signedNotional);
            double after = s_Market.CitizenCashTotal;
            double nominalFee = FundCitizenFeeOn(settled);

            if (signedNotional > 0d)
            {
                double actualPaid = before > after ? before - after : 0d;
                citizenFee = nominalFee < actualPaid ? nominalFee : actualPaid;
                double net = actualPaid - citizenFee;
                if (net > settled)
                {
                    net = settled;
                }

                return net > 0d ? net : 0d;
            }

            double actualReceived = after > before ? after - before : 0d;
            citizenFee = nominalFee < actualReceived ? nominalFee : actualReceived;
            return settled;
        }

        /// <summary>
        /// 本基金结算触发的市民交易费（既有费率口径）。
        /// 只记账用于守恒审计：真正的扣费已经在 SettleCitizenTradeNotional 内部发生，这里不重复扣钱。
        /// </summary>
        private static double FundCitizenFeeOn(double notional)
        {
            if (double.IsNaN(notional) || double.IsInfinity(notional) || notional <= 0d)
            {
                return 0d;
            }

            double fee = CitizenCashRules.FeeOn(notional, s_Options.CitizenFeePercent);
            return double.IsNaN(fee) || double.IsInfinity(fee) || fee <= 0d ? 0d : fee;
        }

        /// <summary>清盘落地：按份额比例兑付，玩家走钱包、外部走市民池；现金清零后留一行当日记账。</summary>
        private static string CloseFundLocked(FundState fund, string reason)
        {
            if (fund == null || fund.Closed)
            {
                return "基金已清盘。";
            }

            FundRules.Normalize(fund);
            double nav = FundRules.NavOf(fund.Cash, fund.TotalShares);
            double ratio = FundRules.PayoutRatio(fund.Cash, fund.TotalShares, nav);
            double playerPay = fund.PlayerShares * nav * ratio;
            double externalPay = fund.ExternalShares * nav * ratio;

            if (externalPay > 0.0001d && !s_Market.BuildCitizenCashView().Engaged)
            {
                return "市民资金池未启用，外部份额暂时无法兑付，清盘已取消。";
            }

            if (playerPay < 0d)
            {
                playerPay = 0d;
            }

            if (externalPay < 0d)
            {
                externalPay = 0d;
            }

            if (playerPay > fund.Cash)
            {
                playerPay = fund.Cash;
            }

            if (playerPay + externalPay > fund.Cash)
            {
                externalPay = Math.Max(0d, fund.Cash - playerPay);
            }

            // 先结算市民侧：任何异常都直接返回，基金现金 / 份额 / Closed 仍是原值。
            double feePaid = 0d;
            double settled = 0d;
            if (externalPay > 0d)
            {
                try
                {
                    settled = FundSettleCitizenNotional(-externalPay, out feePaid);
                }
                catch (Exception exception)
                {
                    Console.WriteLine("[FinanceExchange] 基金清盘失败，基金状态未变：" + exception.Message);
                    return "清盘失败，基金状态未变。";
                }

                if (double.IsNaN(settled) || double.IsInfinity(settled) || settled < 0d)
                {
                    settled = 0d;
                }
                else if (settled > externalPay)
                {
                    settled = externalPay;
                }
            }

            // 市民侧已经结算成功；从这里开始只有赋值，不会中途失败。
            fund.Cash -= playerPay + externalPay;
            if (fund.Cash < 0d)
            {
                fund.Cash = 0d;
            }

            if (playerPay > 0d)
            {
                s_PendingWalletDelta += playerPay;
            }

            if (externalPay > 0d)
            {
                fund.CitizenFeePaid += feePaid;
                if (settled < externalPay)
                {
                    fund.SettlementShortfall += externalPay - settled;
                }
            }

            fund.PlayerShares = 0d;
            fund.ExternalShares = 0d;
            fund.TotalShares = 0d;
            fund.Nav = 0d;
            fund.Open = false;
            fund.Closed = true;
            fund.ClosedDay = s_Metrics.DayIndex;
            fund.Notice = reason;

            s_Revision += 1;
            return "基金「" + fund.Name + "」已清盘：玩家兑付 " + playerPay.ToString("0")
                + "，外部兑付 " + externalPay.ToString("0") + "。";
        }

        /// <summary>每日基金结算：管理费 → 调仓 → 策略盈亏 → NAV → 外部净流 → 业绩报酬 → 清盘。</summary>
        private static void SettleFunds(int dayIndex)
        {
            List<FundState> funds = EnsureFundsLocked();
            PruneClosedFundsLocked(dayIndex);

            CitizenCashView cashView = s_Market.BuildCitizenCashView();
            bool poolAvailable = cashView.Engaged;
            List<FundCandidate> candidates = BuildFundCandidatesLocked();

            for (int i = 0; i < funds.Count; i++)
            {
                FundState fund = funds[i];
                if (fund == null || fund.Closed)
                {
                    continue;
                }

                FundRules.Normalize(fund);
                if (fund.CreatedDay >= dayIndex)
                {
                    continue;
                }

                // 本日成本 / 外部净流的明细，结算末尾进近 3 日简报。
                double dayFee = 0d;
                double dayFlow = 0d;

                // ① 管理费：年化 / 12，现金封顶，转玩家钱包。
                if (fund.LastFeeDay != dayIndex)
                {
                    double fee = FundRules.MgmtFeeFor(fund.Cash, fund.MgmtFeeAnnual);
                    if (fee > 0d)
                    {
                        fund.Cash -= fee;
                        fund.MgmtFeePaid += fee;
                        dayFee += fee;
                        s_PendingWalletDelta += fee;
                    }

                    fund.LastFeeDay = dayIndex;
                }

                // ② 再平衡：每 5 个游戏日重算篮子；成本率随规模上浮（0.1% → 最高 0.3%），
                // 只在市民池可用时收取，且直接付给市民（不是费用沉淀）。
                if (fund.LastRebalanceDay < 0
                    || dayIndex - fund.LastRebalanceDay >= FundRules.kRebalanceDays)
                {
                    List<FundHoldingWeight> basket = FundRules.BuildBasket(fund.Strategy, candidates);
                    if (basket.Count > 0)
                    {
                        fund.Basket = basket;
                        if (poolAvailable)
                        {
                            double cost = fund.Cash * FundRules.RebalanceCostRateFor(fund.Cash);
                            if (cost > 0d && cost <= fund.Cash)
                            {
                                fund.Cash -= cost;
                                dayFee += cost;
                                double costFee;
                                FundSettleCitizenNotional(-cost, out costFee);
                                fund.CitizenFeePaid += costFee;
                            }
                        }
                    }

                    fund.LastRebalanceDay = dayIndex;
                }

                // ③ 策略盈亏：与市民池对冲；池未启用则当日盈亏记 0，NAV 不变。
                double cashBeforePnl = fund.Cash;
                double basketReturn = FundRules.BasketReturn(fund.Basket, candidates);
                double pnl = FundRules.DailyPnl(fund.Cash, basketReturn);
                if (poolAvailable)
                {
                    double feePaid;
                    double settled = FundSettleCitizenNotional(pnl, out feePaid);
                    if (pnl >= 0d)
                    {
                        fund.Cash += settled;
                        fund.DayPnl = settled;
                    }
                    else
                    {
                        fund.Cash -= settled;
                        fund.DayPnl = -settled;
                    }

                    if (fund.Cash < 0d)
                    {
                        fund.Cash = 0d;
                    }

                    fund.CitizenFeePaid += feePaid;
                    double shortfall = Math.Abs(pnl) - settled;
                    if (shortfall > 0.0001d)
                    {
                        fund.SettlementShortfall += shortfall;
                    }
                }
                else
                {
                    fund.DayPnl = 0d;
                    fund.Notice = "市民资金池未启用，外部结算暂停。";
                }

                fund.TotalPnl += fund.DayPnl;
                // 评级用**实际入账**收益率（市民付不出时会低于篮子收益），避免"纸面业绩"吸引外部资金。
                fund.ReturnHistory.Add(cashBeforePnl > 0d ? fund.DayPnl / cashBeforePnl : 0d);
                while (fund.ReturnHistory.Count > 5)
                {
                    fund.ReturnHistory.RemoveAt(0);
                }

                fund.Nav = FundRules.NavOf(fund.Cash, fund.TotalShares);

                // ④ 外部净流：成立满 3 日后按评级进出，单日上限 10% AUM。
                if (fund.Open && poolAvailable && fund.TotalShares > 0d
                    && dayIndex - fund.CreatedDay >= 3)
                {
                    double target = FundRules.ExternalFlowTarget(fund.Cash, fund.ReturnHistory);
                    if (target > 0d)
                    {
                        double feePaid;
                        double settled = FundSettleCitizenNotional(target, out feePaid);
                        if (settled > 0d)
                        {
                            double shares = FundRules.SharesFor(settled, fund.Nav);
                            fund.Cash += settled;
                            dayFlow += settled;
                            fund.ExternalShares += shares;
                            fund.TotalShares += shares;
                            // 新本金全额计入外部高水位：这部分不是业绩，不参与业绩报酬。
                            fund.ExternalHighWaterValue =
                                FundRules.AddExternalHighWater(fund.ExternalHighWaterValue, settled);
                            fund.CitizenFeePaid += feePaid;
                        }
                    }
                    else if (target < 0d && fund.ExternalShares > 0d)
                    {
                        double request = -target;
                        double externalValue = fund.ExternalShares * fund.Nav;
                        if (request > externalValue)
                        {
                            request = externalValue;
                        }

                        if (request > fund.Cash)
                        {
                            request = fund.Cash;
                        }

                        if (request > 0d)
                        {
                            double feePaid;
                            double settled = FundSettleCitizenNotional(-request, out feePaid);
                            if (settled > 0d)
                            {
                                double shares = FundRules.SharesFor(settled, fund.Nav);
                                if (shares > fund.ExternalShares)
                                {
                                    shares = fund.ExternalShares;
                                }

                                fund.Cash -= settled;
                                dayFlow -= settled;
                                fund.ExternalShares -= shares;
                                fund.TotalShares -= shares;
                                if (fund.TotalShares < 0d)
                                {
                                    fund.TotalShares = 0d;
                                }

                                fund.CitizenFeePaid += feePaid;
                                fund.ExternalHighWaterValue =
                                    FundRules.ReduceExternalHighWater(fund.ExternalHighWaterValue, settled);
                                if (fund.ExternalShares <= 0.0001d)
                                {
                                    fund.ExternalShares = 0d;
                                    fund.ExternalHighWaterValue = 0d;
                                }
                            }
                        }
                    }

                    fund.Nav = FundRules.NavOf(fund.Cash, fund.TotalShares);
                }

                // ⑤ 业绩报酬：季度日、创新高才收，收取后高水位更新到当日 NAV。
                if (dayIndex > 0 && dayIndex % FundRules.kQuarterDays == 0)
                {
                    // 业绩报酬只对**外部份额**收：按外部高水位金额，新申购本金不参与。
                    double externalValue = FundRules.ExternalValueOf(fund.Nav, fund.ExternalShares);
                    double perf = FundRules.PerfFeeForExternal(
                        fund.Nav, fund.ExternalShares, fund.ExternalHighWaterValue);
                    if (perf > 0d)
                    {
                        double pay = perf < fund.Cash ? perf : fund.Cash;
                        if (pay > 0d)
                        {
                            fund.Cash -= pay;
                            fund.PerfFeePaid += pay;
                            dayFee += pay;
                            s_PendingWalletDelta += pay;
                        }

                        // 现金不足时只付可用部分，高水位仍推进到当前值：不挂应付款、不重复追收。
                        fund.ExternalHighWaterValue = externalValue;
                        if (fund.Nav > fund.HighWaterNav)
                        {
                            fund.HighWaterNav = fund.Nav;
                        }

                        if (pay < perf)
                        {
                            fund.Notice = "业绩报酬现金不足，按可用现金支付。";
                        }
                    }
                }

                fund.Nav = FundRules.NavOf(fund.Cash, fund.TotalShares);
                // 历史净值高点：只用于界面显示，不参与业绩报酬（业绩报酬走外部高水位金额）。
                if (fund.Nav > fund.HighWaterNav)
                {
                    fund.HighWaterNav = fund.Nav;
                }

                // 界面用的历史序列：净值曲线、近 3 日盈亏 / 成本 / 外部流。
                // 放在清盘判定之前，清盘行的曲线仍保留最后一个有效净值。
                FundRules.AppendCapped(fund.NavHistory, fund.Nav, FundRules.kNavHistoryMax);
                FundRules.AppendCapped(fund.PnlHistory, fund.DayPnl, FundRules.kHistoryMax);
                FundRules.AppendCapped(fund.FeeHistory, dayFee, FundRules.kHistoryMax);
                FundRules.AppendCapped(fund.FlowHistory, dayFlow, FundRules.kHistoryMax);

                // ⑥ 清盘：NAV < 0.2 连续 3 日。
                if (fund.Nav < FundRules.kLiquidationNav)
                {
                    fund.LowNavDays += 1;
                }
                else
                {
                    fund.LowNavDays = 0;
                }

                if (FundRules.ShouldLiquidate(fund.Nav, fund.LowNavDays))
                {
                    CloseFundLocked(fund, "净值连续低于 0.2，基金自动清盘。");
                }
            }

            s_Revision += 1;
        }

        // =====================================================================
        // 城市托底基金（真实持仓）
        //
        // 与上面的模拟基金经理完全独立：
        //   · 有真实 BackstopHoldingState（股数 / 均价），占用总股本可买池；
        //   · 买入 / 卖出走真实行情（ApplyOrderImpact + BestAsk/BestBid），不是账面净值；
        //   · 资金是城市专项额度，不经过玩家钱包 / 市民三桶 / 模拟基金现金；
        //   · 派息、并购换股、退市清算必须与玩家持仓同口径处理，否则价值会凭空蒸发。
        // =====================================================================

        /// <summary>读取 / 初始化托底基金状态。调用方必须已持有 s_Lock。</summary>
        private static BackstopFundState EnsureBackstopLocked(int dayIndex)
        {
            if (s_Backstop == null)
            {
                s_Backstop = BackstopFundRules.CreateDefault(dayIndex);
            }

            BackstopFundRules.Normalize(s_Backstop);
            if (s_Backstop.CreatedDay < 0)
            {
                s_Backstop.CreatedDay = dayIndex;
            }

            return s_Backstop;
        }

        /// <summary>
        /// 玩家制定 / 修改托底计划。只改参数，不立即下单：真正的买卖在下一游戏日日结由
        /// <see cref="SettleBackstop"/> 执行，避免"点保存瞬间砸出一笔巨单"。
        /// </summary>
        public static bool SetBackstopPlan(
            bool enabled,
            double triggerPercent,
            double dailyBuyBudget,
            double maxHoldingPercent,
            double takeProfitPercent,
            double dailySellBudget,
            out string message)
        {
            lock (s_Lock)
            {
                if (double.IsNaN(triggerPercent) || double.IsInfinity(triggerPercent)
                    || double.IsNaN(dailyBuyBudget) || double.IsInfinity(dailyBuyBudget)
                    || double.IsNaN(maxHoldingPercent) || double.IsInfinity(maxHoldingPercent)
                    || double.IsNaN(takeProfitPercent) || double.IsInfinity(takeProfitPercent)
                    || double.IsNaN(dailySellBudget) || double.IsInfinity(dailySellBudget))
                {
                    message = "托底计划参数非法。";
                    return false;
                }

                if (triggerPercent < BackstopFundRules.kMinTriggerPercent
                    || triggerPercent > BackstopFundRules.kMaxTriggerPercent)
                {
                    message = "触发跌幅需在 "
                        + BackstopFundRules.kMinTriggerPercent.ToString("0.##") + "% ~ "
                        + BackstopFundRules.kMaxTriggerPercent.ToString("0.##") + "% 之间。";
                    return false;
                }

                if (dailyBuyBudget < BackstopFundRules.kMinDailyBuyBudget
                    || dailyBuyBudget > BackstopFundRules.kMaxDailyBuyBudget)
                {
                    message = "单日买入预算超出允许范围。";
                    return false;
                }

                if (maxHoldingPercent < BackstopFundRules.kMinMaxHoldingPercent
                    || maxHoldingPercent > BackstopFundRules.kMaxMaxHoldingPercent)
                {
                    message = "单只持仓上限需在 "
                        + BackstopFundRules.kMinMaxHoldingPercent.ToString("0.##") + "% ~ "
                        + BackstopFundRules.kMaxMaxHoldingPercent.ToString("0.##") + "% 之间。";
                    return false;
                }

                if (takeProfitPercent < BackstopFundRules.kMinTakeProfitPercent
                    || takeProfitPercent > BackstopFundRules.kMaxTakeProfitPercent)
                {
                    message = "止盈线需在 "
                        + BackstopFundRules.kMinTakeProfitPercent.ToString("0.##") + "% ~ "
                        + BackstopFundRules.kMaxTakeProfitPercent.ToString("0.##") + "% 之间。";
                    return false;
                }

                if (dailySellBudget < BackstopFundRules.kMinDailySellBudget
                    || dailySellBudget > BackstopFundRules.kMaxDailySellBudget)
                {
                    message = "单日卖出预算超出允许范围。";
                    return false;
                }

                BackstopFundState fund = EnsureBackstopLocked(s_Market == null ? -1 : s_Market.DayIndex);
                fund.Enabled = enabled;
                fund.BuyTriggerPercent = triggerPercent;
                fund.DailyBuyBudget = dailyBuyBudget;
                fund.MaxHoldingPercent = maxHoldingPercent;
                fund.TakeProfitPercent = takeProfitPercent;
                fund.DailySellBudget = dailySellBudget;
                fund.Notice = enabled
                    ? "托底计划已启用，将于下一游戏日日结自动执行买入 / 止盈卖出。"
                    : "自动托底已暂停；已有持仓继续保留并按市价计值。";
                s_Revision += 1;
                message = fund.Notice;
                return true;
            }
        }

        /// <summary>
        /// 每日结算：退市清算 → 止盈卖出 → 跌幅托底买入 → 重新计值。
        /// 幂等标记 LastSettledDay 与基金经理同口径，重复调用不会重复下单。
        /// </summary>
        private static void SettleBackstop(int dayIndex)
        {
            BackstopFundState fund = EnsureBackstopLocked(dayIndex);
            if (fund.LastSettledDay == dayIndex)
            {
                return;
            }

            bool hadHoldings = fund.Holdings != null && fund.Holdings.Count > 0;
            fund.LastSettledDay = dayIndex;
            fund.LastBuyCount = 0;
            fund.LastSellCount = 0;
            fund.LastBuyNotional = 0d;
            fund.LastSellNotional = 0d;

            BackstopForceExitInvalidHoldingsLocked(fund, dayIndex);

            // 同一天已经止盈卖出的标的今天不再回补：否则"翻红止盈 → 回撤仍达阈值 → 又买回来"
            // 会在一天内自相矛盾地高卖低买，既不合政策口径，也会让换手与税费失真。
            List<string> soldToday = new List<string>();
            if (fund.Enabled)
            {
                BackstopSellLocked(fund, dayIndex, soldToday);
                BackstopBuyLocked(fund, dayIndex, soldToday);
            }

            BackstopUpdateValuationLocked(fund);

            if (fund.LastBuyCount > 0 || fund.LastSellCount > 0)
            {
                fund.Notice = "自动托底完成：买入 "
                    + fund.LastBuyCount + " 只 / " + FormatMoneyShort(fund.LastBuyNotional)
                    + "，卖出 " + fund.LastSellCount + " 只 / " + FormatMoneyShort(fund.LastSellNotional) + "。";
                s_Market.RefreshMarketIndex();
            }
            else if (fund.Enabled)
            {
                fund.Notice = "今日未触发托底条件（跌幅未达 "
                    + fund.BuyTriggerPercent.ToString("0.##") + "% 或无可买额度）。";
            }

            // 未启用且空仓 ⇒ 不制造无意义的界面刷新（既有玩法 / 域测试的快照节奏保持原样）；
            // 一旦启用或持有真实股份，就必须每日刷新（价格变了，持仓市值与盈亏要跟着变）。
            if (fund.Enabled || hadHoldings
                || (fund.Holdings != null && fund.Holdings.Count > 0))
            {
                s_Revision += 1;
            }
        }

        /// <summary>
        /// 退市 / 标的消失的兜底清算：托底基金不允许出现"永远悬空、无法卖出"的持仓。
        /// 并购退市在 ApproveMerger 里已经换成收购方股份，走到这里的是风险退市等路径。
        /// </summary>
        private static void BackstopForceExitInvalidHoldingsLocked(BackstopFundState fund, int dayIndex)
        {
            if (fund.Holdings == null || fund.Holdings.Count == 0)
            {
                return;
            }

            for (int i = fund.Holdings.Count - 1; i >= 0; i--)
            {
                BackstopHoldingState holding = fund.Holdings[i];
                if (holding == null)
                {
                    fund.Holdings.RemoveAt(i);
                    continue;
                }

                MarketAsset asset = s_Market == null ? null : s_Market.FindAsset(holding.AssetId);
                if (asset == null)
                {
                    // 标的已从行情表消失：按 0 清算，避免持仓永久占着额度。
                    double cost = holding.AvgCost * holding.Shares;
                    fund.RealizedPnl -= cost;
                    fund.Holdings.RemoveAt(i);
                    fund.LastSellCount += 1;
                    fund.TotalSellCount += 1;
                    continue;
                }

                if (!asset.Delisted && asset.RiskState != RiskWarningState.Delisted)
                {
                    continue;
                }

                double price = asset.Price > 0d ? asset.Price : 0d;
                double proceeds = price * holding.Shares;
                double costBasis = holding.AvgCost * holding.Shares;
                fund.Cash += proceeds;
                fund.RealizedPnl += proceeds - costBasis;
                fund.LastSellCount += 1;
                fund.LastSellNotional += proceeds;
                fund.TotalSellCount += 1;
                fund.LastTradeDay = dayIndex;
                fund.Holdings.RemoveAt(i);
                fund.Notice = "退市清算：" + (asset.Symbol ?? string.Empty)
                    + " 持仓按最后价 " + price.ToString("0.##") + " 清出。";
            }
        }

        /// <summary>达到止盈线后分批卖出；单日预算与单只深度双重约束。</summary>
        private static void BackstopSellLocked(BackstopFundState fund, int dayIndex, List<string> soldToday)
        {
            if (!(fund.DailySellBudget > 0d) || !(fund.Cash >= 0d) || fund.Holdings == null)
            {
                return;
            }

            List<BackstopHoldingState> candidates = new List<BackstopHoldingState>();
            for (int i = 0; i < fund.Holdings.Count; i++)
            {
                BackstopHoldingState holding = fund.Holdings[i];
                if (holding == null || holding.Shares <= 0)
                {
                    continue;
                }

                MarketAsset asset = s_Market == null ? null : s_Market.FindAsset(holding.AssetId);
                if (asset == null || asset.Delisted || asset.Suspended || asset.Price <= 0d)
                {
                    continue;
                }

                double bid = asset.BestBid > 0d ? asset.BestBid : asset.Price;
                if (bid >= holding.AvgCost * (1d + fund.TakeProfitPercent / 100d))
                {
                    candidates.Add(holding);
                }
            }

            if (candidates.Count == 0)
            {
                return;
            }

            double perStockBudget = fund.DailySellBudget / candidates.Count;
            for (int i = 0; i < candidates.Count; i++)
            {
                BackstopHoldingState holding = candidates[i];
                MarketAsset asset = s_Market.FindAsset(holding.AssetId);
                if (asset == null || holding.Shares <= 0)
                {
                    continue;
                }

                double quote = asset.BestBid > 0d ? asset.BestBid : asset.Price;
                if (!(quote > 0d))
                {
                    continue;
                }

                double budget = Math.Min(perStockBudget, BackstopFundRules.DailyNotionalCap(
                    asset.EffectiveDepth, asset.MarketCap));
                int quantity = BackstopFundRules.SellQuantity(holding.Shares, budget, quote);
                quantity = Math.Min(quantity, holding.Shares);
                if (quantity <= 0)
                {
                    continue;
                }

                double impactNotional = quote * quantity;
                s_Market.ApplyOrderImpact(asset, -impactNotional);
                double execPrice = asset.BestBid > 0d ? asset.BestBid : asset.Price;
                double proceeds = execPrice * quantity;
                double stampDuty = proceeds * Math.Max(0d, s_StampDutyPercent) / 100d;
                double netProceeds = proceeds - stampDuty;
                if (netProceeds < 0d)
                {
                    netProceeds = 0d;
                }

                fund.Cash += netProceeds;
                fund.StampDutyPaid += stampDuty;
                fund.RealizedPnl += netProceeds - holding.AvgCost * quantity;
                fund.LastSellCount += 1;
                fund.LastSellNotional += netProceeds;
                fund.TotalSellCount += 1;
                fund.LastTradeDay = dayIndex;

                holding.Shares -= quantity;
                holding.LastTradeDay = dayIndex;
                if (soldToday != null)
                {
                    soldToday.Add(holding.AssetId);
                }

                if (holding.Shares <= 0)
                {
                    fund.Holdings.Remove(holding);
                }
            }
        }

        /// <summary>按跌幅触发托底买入：优先接跌幅最大的标的，单只受持仓上限 / 可买池 / 深度约束。</summary>
        private static void BackstopBuyLocked(BackstopFundState fund, int dayIndex, List<string> soldToday)
        {
            if (!(fund.Cash > 0d) || !(fund.DailyBuyBudget > 0d) || s_Market == null || s_Market.Assets == null)
            {
                return;
            }

            List<MarketAsset> candidates = new List<MarketAsset>();
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!IsBackstopBuyEligible(asset, fund.BuyTriggerPercent))
                {
                    continue;
                }

                if (soldToday != null && ContainsAssetId(soldToday, asset.Id))
                {
                    continue;
                }

                candidates.Add(asset);
            }

            if (candidates.Count == 0)
            {
                return;
            }

            candidates.Sort(delegate(MarketAsset a, MarketAsset b)
            {
                double dropA = BackstopFundRules.DropPercent(a.Price, BackstopReferenceHigh(a));
                double dropB = BackstopFundRules.DropPercent(b.Price, BackstopReferenceHigh(b));
                int cmp = dropB.CompareTo(dropA);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Symbol, b.Symbol);
            });

            double perStockBudget = fund.DailyBuyBudget / candidates.Count;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!(fund.Cash > 0d))
                {
                    break;
                }

                MarketAsset asset = candidates[i];
                double fundHeld = BackstopHeldSharesOf(asset.Id);
                double playerHeld = s_Trading == null
                    ? 0d
                    : ShareSupplyRules.PlayerHeldShares(s_Trading.Positions, asset.Id);
                // 基金自己已持有的股份也占池子：把 fundHeld 一起传进"已占用"侧，
                // 否则每次加仓都会把自己的持仓再算成可买量。
                ShareSupplyView supply = ShareSupplyRules.Compute(asset, playerHeld + fundHeld);
                int available = supply.AvailableWholeShares;
                if (available <= 0)
                {
                    continue;
                }

                double capByPercent = Math.Floor(asset.Shares * fund.MaxHoldingPercent / 100d) - fundHeld;
                int maxShares = available;
                if (capByPercent < maxShares)
                {
                    maxShares = capByPercent > 0d ? (int)Math.Floor(capByPercent) : 0;
                }

                if (maxShares <= 0)
                {
                    continue;
                }

                double quote = asset.BestAsk > 0d ? asset.BestAsk : asset.Price;
                if (!(quote > 0d))
                {
                    continue;
                }

                // 留 1% 缓冲吸收买入冲击（深度上限把冲击压在 ~0.85%），保证成交后不越过单只日预算。
                double budget = Math.Min(perStockBudget, fund.Cash) * 0.99d;
                budget = Math.Min(budget, BackstopFundRules.DailyNotionalCap(
                    asset.EffectiveDepth, asset.MarketCap));
                int lot = BoardAccessRules.MinBuyShares(asset.Board);
                int quantity = BackstopFundRules.BuyQuantity(budget, quote, lot, maxShares);
                if (quantity <= 0)
                {
                    continue;
                }

                double impactNotional = quote * quantity;
                s_Market.ApplyOrderImpact(asset, impactNotional);
                double execPrice = asset.BestAsk > 0d ? asset.BestAsk : asset.Price;
                double cost = execPrice * quantity;
                double stampDuty = cost * Math.Max(0d, s_StampDutyPercent) / 100d;
                if (cost + stampDuty > fund.Cash + 0.0001d
                    || cost + stampDuty > perStockBudget + 0.0001d)
                {
                    // 冲击把价格推高后越过现金 / 单只日预算：撤回冲击，今天不买这一只。
                    s_Market.ReverseOrderImpact(asset, impactNotional);
                    continue;
                }

                fund.Cash -= cost + stampDuty;
                fund.StampDutyPaid += stampDuty;
                BackstopAddHoldingLocked(fund, asset, quantity, execPrice, dayIndex);
                fund.LastBuyCount += 1;
                fund.LastBuyNotional += cost + stampDuty;
                fund.TotalBuyCount += 1;
                fund.LastTradeDay = dayIndex;
            }
        }

        /// <summary>
        /// 托底买入的参照价：**近 20 个完整交易日的最高收盘**。
        ///
        /// 为什么不用 <see cref="MarketAsset.PreviousClose"/>：
        /// 行情引擎在每个新游戏日的**第一拍**就把 PreviousClose 重定基到现价（涨跌停基准），
        /// 而 `SettleExchangeDaily` 恰好排在那一拍之后 —— 此时 Price ≈ PreviousClose，
        /// 用 PreviousClose 算跌幅会永远是 0，托底永远不触发。日线蜡烛则保留"昨日收盘"，
        /// 且第一拍结算时今日蜡烛刚生成、不会污染 20 日高点，因此用它做回撤基准。
        /// </summary>
        private static double BackstopReferenceHigh(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double todayStart = (s_Market == null ? 0d : s_Market.DayIndex * 1440d);
            double reference = 0d;
            int scanned = 0;
            if (asset.DailyCandles != null && asset.DailyCandles.Count > 0)
            {
                for (int i = asset.DailyCandles.Count - 1; i >= 0 && scanned < 20; i--)
                {
                    Candle candle = asset.DailyCandles[i];
                    if (candle == null || candle.Time >= todayStart - 0.5d)
                    {
                        // 今日正在形成的蜡烛不是"历史高点"，跳过。
                        continue;
                    }

                    if (candle.Close > reference)
                    {
                        reference = candle.Close;
                    }

                    scanned++;
                }
            }

            if (reference > 0d)
            {
                return reference;
            }

            if (asset.PreviousClose > 0d)
            {
                return asset.PreviousClose;
            }

            return asset.Price > 0d ? asset.Price : 0d;
        }

        private static bool ContainsAssetId(List<string> assetIds, string assetId)
        {
            if (assetIds == null || assetIds.Count == 0 || string.IsNullOrEmpty(assetId))
            {
                return false;
            }

            for (int i = 0; i < assetIds.Count; i++)
            {
                if (string.Equals(assetIds[i], assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsBackstopBuyEligible(MarketAsset asset, double triggerPercent)
        {
            if (asset == null || asset.Kind != AssetKind.Stock || asset.Delisted || asset.Suspended)
            {
                return false;
            }

            if (asset.Price <= 0d || asset.Shares <= 0d)
            {
                return false;
            }

            // 托底只买正常交易标的：ST / *ST / 整理期 / 退市都不接（风险不可用额度兜）。
            if (asset.RiskState != RiskWarningState.Normal)
            {
                return false;
            }

            double reference = BackstopReferenceHigh(asset);
            if (!(reference > 0d))
            {
                return false;
            }

            return BackstopFundRules.DropPercent(asset.Price, reference) + 0.000001d
                >= triggerPercent;
        }

        private static void BackstopAddHoldingLocked(
            BackstopFundState fund,
            MarketAsset asset,
            int quantity,
            double price,
            int dayIndex)
        {
            if (fund == null || asset == null || quantity <= 0 || !(price > 0d))
            {
                return;
            }

            BackstopHoldingState holding = BackstopFundRules.FindHolding(fund, asset.Id);
            if (holding == null)
            {
                holding = new BackstopHoldingState();
                holding.AssetId = asset.Id;
                holding.Symbol = asset.Symbol;
                holding.Shares = quantity;
                holding.AvgCost = price;
                holding.FirstBuyDay = dayIndex;
                holding.LastTradeDay = dayIndex;
                fund.Holdings.Add(holding);
                return;
            }

            double oldCost = holding.AvgCost * holding.Shares;
            holding.Shares += quantity;
            holding.AvgCost = (oldCost + price * quantity) / holding.Shares;
            holding.Symbol = asset.Symbol;
            holding.LastTradeDay = dayIndex;
        }

        private static void BackstopUpdateValuationLocked(BackstopFundState fund)
        {
            if (fund == null)
            {
                return;
            }

            double holdingsValue = 0d;
            if (fund.Holdings != null)
            {
                for (int i = 0; i < fund.Holdings.Count; i++)
                {
                    BackstopHoldingState holding = fund.Holdings[i];
                    if (holding == null)
                    {
                        continue;
                    }

                    MarketAsset asset = s_Market == null ? null : s_Market.FindAsset(holding.AssetId);
                    double price = asset != null && asset.Price > 0d ? asset.Price : 0d;
                    holdingsValue += price * holding.Shares;
                }
            }

            double totalAsset = fund.Cash + holdingsValue;
            double previous = fund.LastTotalAsset;
            if (!(previous > 0d) || double.IsNaN(previous) || double.IsInfinity(previous))
            {
                previous = totalAsset;
            }

            fund.HoldingsValue = holdingsValue;
            fund.TotalAsset = totalAsset;
            fund.DayPnl = totalAsset - previous;
            fund.TotalPnl = totalAsset - fund.CreditLimit;
            fund.LastTotalAsset = totalAsset;
        }

        /// <summary>并购批准时把托底基金持有的被收购方股份换成收购方股份（价值守恒）。</summary>
        private static void ConvertBackstopFundForMergerLocked(
            MarketAsset target,
            MarketAsset acquirer,
            double ratio)
        {
            BackstopFundState fund = s_Backstop;
            if (fund == null || fund.Holdings == null || target == null || acquirer == null
                || string.IsNullOrEmpty(target.Id))
            {
                return;
            }

            BackstopHoldingState holding = BackstopFundRules.FindHolding(fund, target.Id);
            if (holding == null)
            {
                return;
            }

            fund.Holdings.Remove(holding);
            double totalCost = holding.AvgCost * holding.Shares;
            int newShares = 0;
            double carriedCost = 0d;
            if (ratio > 0d && acquirer.Price > 0d)
            {
                double raw = holding.Shares * ratio;
                // A009 审查 L2：raw 超过 int.MaxValue 时 (int) 截断溢出（x64 上通常得负值），
                // newShares>0 不成立会误走零头分支，把「raw - 负数」的天文数字折现进 fund.Cash。
                // 防御：溢出档位直接改走下方的整仓折现分支（被收购方价格口径）。
                if (raw >= int.MaxValue)
                {
                    double proceeds = holding.Shares * (target.Price > 0d ? target.Price : 0d);
                    fund.Cash += proceeds;
                    fund.RealizedPnl += proceeds - totalCost;
                    fund.LastSellNotional += proceeds;
                    fund.LastSellCount += 1;
                    fund.TotalSellCount += 1;
                }
                else
                {
                newShares = raw >= 1d ? (int)Math.Floor(raw + 0.000001d) : 0;
                if (newShares > 0)
                {
                    carriedCost = totalCost * (newShares / raw);
                    if (!(carriedCost > 0d) || double.IsNaN(carriedCost) || double.IsInfinity(carriedCost))
                    {
                        carriedCost = totalCost;
                    }

                    BackstopAddHoldingLocked(fund, acquirer, newShares, carriedCost / newShares,
                        s_Market == null ? -1 : s_Market.DayIndex);
                }

                // 不足 1 股的零头按收购方现价折现，避免"换股后凭空少一截"。
                double fraction = raw - newShares;
                if (fraction > 0d)
                {
                    double cashInLieu = fraction * acquirer.Price;
                    fund.Cash += cashInLieu;
                    double fractionCost = raw > 0d ? totalCost * (fraction / raw) : totalCost;
                    fund.RealizedPnl += cashInLieu - fractionCost;
                }
                }
            }
            else
            {
                // 换股比异常：按被收购方最后价折现，托底基金不接受无法定价的换股。
                double proceeds = holding.Shares * (target.Price > 0d ? target.Price : 0d);
                fund.Cash += proceeds;
                fund.RealizedPnl += proceeds - totalCost;
                fund.LastSellNotional += proceeds;
                fund.LastSellCount += 1;
                fund.TotalSellCount += 1;
            }

            fund.Notice = "并购换股：" + (target.Symbol ?? string.Empty) + " 的托底持仓已按 "
                + ratio.ToString("0.####") + " 换成 " + (acquirer.Symbol ?? string.Empty) + "。";
        }

        /// <summary>
        /// 托底基金快照。金额按**当前行情**重算（不必等日结），持仓按市值降序、最多 40 行。
        /// 调用方必须已持有 s_Lock（BuildSnapshot 内调用）。
        /// </summary>
        private static BackstopRowView ReadBackstopRowLocked()
        {
            int dayIndex = s_Market == null ? -1 : s_Market.DayIndex;
            BackstopFundState fund = EnsureBackstopLocked(dayIndex);
            BackstopRowView row = new BackstopRowView();
            row.Enabled = fund.Enabled ? 1 : 0;
            row.CreditLimit = fund.CreditLimit;
            row.Cash = fund.Cash;
            row.TotalPnl = fund.TotalPnl;
            row.RealizedPnl = fund.RealizedPnl;
            row.DividendCash = fund.DividendCash;
            row.StampDutyPaid = fund.StampDutyPaid;
            row.BuyTriggerPercent = fund.BuyTriggerPercent;
            row.DailyBuyBudget = fund.DailyBuyBudget;
            row.MaxHoldingPercent = fund.MaxHoldingPercent;
            row.TakeProfitPercent = fund.TakeProfitPercent;
            row.DailySellBudget = fund.DailySellBudget;
            row.HoldingCount = fund.Holdings == null ? 0 : fund.Holdings.Count;
            row.LastBuyCount = fund.LastBuyCount;
            row.LastSellCount = fund.LastSellCount;
            row.LastBuyNotional = fund.LastBuyNotional;
            row.LastSellNotional = fund.LastSellNotional;
            row.Notice = fund.Notice == null ? string.Empty : fund.Notice;

            double holdingsValue = 0d;
            List<BackstopHoldingRowView> rows = new List<BackstopHoldingRowView>();
            if (fund.Holdings != null)
            {
                for (int i = 0; i < fund.Holdings.Count; i++)
                {
                    BackstopHoldingState holding = fund.Holdings[i];
                    if (holding == null)
                    {
                        continue;
                    }

                    MarketAsset asset = s_Market == null ? null : s_Market.FindAsset(holding.AssetId);
                    double price = asset != null && asset.Price > 0d ? asset.Price : 0d;
                    double marketValue = price * holding.Shares;
                    holdingsValue += marketValue;

                    BackstopHoldingRowView line = new BackstopHoldingRowView();
                    line.AssetId = holding.AssetId;
                    line.Symbol = asset != null && !string.IsNullOrEmpty(asset.Symbol)
                        ? asset.Symbol
                        : holding.Symbol;
                    line.Name = asset != null && !string.IsNullOrEmpty(asset.DisplayNameZh)
                        ? asset.DisplayNameZh
                        : line.Symbol;
                    line.Shares = holding.Shares;
                    line.AvgCost = holding.AvgCost;
                    line.Price = price;
                    line.MarketValue = marketValue;
                    line.Pnl = marketValue - holding.AvgCost * holding.Shares;
                    line.PnlPercent = holding.AvgCost > 0d
                        ? (price / holding.AvgCost - 1d) * 100d
                        : 0d;
                    line.HeldPercent = asset != null && asset.Shares > 0d
                        ? holding.Shares / asset.Shares * 100d
                        : 0d;
                    line.FirstBuyDay = holding.FirstBuyDay;
                    line.LastTradeDay = holding.LastTradeDay;
                    rows.Add(line);
                }
            }

            rows.Sort(delegate(BackstopHoldingRowView a, BackstopHoldingRowView b)
            {
                int cmp = b.MarketValue.CompareTo(a.MarketValue);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Symbol, b.Symbol);
            });

            for (int i = 0; i < rows.Count; i++)
            {
                rows[i].WeightPercent = holdingsValue > 0d
                    ? rows[i].MarketValue / holdingsValue * 100d
                    : 0d;
            }

            if (rows.Count > BackstopFundRules.kMaxSnapshotHoldings)
            {
                rows.RemoveRange(
                    BackstopFundRules.kMaxSnapshotHoldings,
                    rows.Count - BackstopFundRules.kMaxSnapshotHoldings);
            }

            row.HoldingsValue = holdingsValue;
            row.TotalAsset = fund.Cash + holdingsValue;
            row.TotalPnl = row.TotalAsset - fund.CreditLimit;
            // 日结当天显示"已落定的当日盈亏"；新的一天尚未结算时显示"自昨收以来的浮动"。
            row.DayPnl = s_Market != null && s_Market.DayIndex <= fund.LastSettledDay
                ? fund.DayPnl
                : row.TotalAsset - fund.LastTotalAsset;
            row.Holdings = rows;
            return row;
        }

        private static BackstopFundState ExportBackstopLocked(int dayIndex)
        {
            return BackstopFundRules.Copy(EnsureBackstopLocked(dayIndex));
        }

        private static BackstopFundState ImportBackstopLocked(BackstopFundState source, int dayIndex)
        {
            BackstopFundState fund = BackstopFundRules.Copy(source);
            if (fund == null)
            {
                return BackstopFundRules.CreateDefault(dayIndex);
            }

            BackstopFundRules.Normalize(fund);
            if (fund.CreatedDay < 0)
            {
                fund.CreatedDay = dayIndex;
            }

            return fund;
        }

        private static string FormatMoneyShort(double value)
        {
            double amount = value;
            if (double.IsNaN(amount) || double.IsInfinity(amount))
            {
                amount = 0d;
            }

            if (Math.Abs(amount) >= 100000000d)
            {
                return (amount / 100000000d).ToString("0.##") + "亿";
            }

            if (Math.Abs(amount) >= 10000d)
            {
                return (amount / 10000d).ToString("0.##") + "万";
            }

            return amount.ToString("0.##");
        }

        /// <summary>把现有股票行情翻译成策略候选行（纯数据，不持有任何订单/股本）。</summary>
        private static List<FundCandidate> BuildFundCandidatesLocked()
        {
            List<FundCandidate> candidates = new List<FundCandidate>();
            if (s_Market.Assets == null)
            {
                return candidates;
            }

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || asset.Kind != AssetKind.Stock || asset.Delisted || asset.Price <= 0d)
                {
                    continue;
                }

                FundCandidate candidate = new FundCandidate();
                candidate.AssetId = asset.Id == null ? string.Empty : asset.Id;
                candidate.Symbol = asset.Symbol == null ? string.Empty : asset.Symbol;
                candidate.Price = asset.Price;
                candidate.PrevClose = asset.PreviousClose > 0d ? asset.PreviousClose : asset.Price;
                // 宽基按总市值加权；行情层没算市值时用 价格 × 股本 兜底，避免整只篮子为空。
                candidate.MarketCap = asset.MarketCap > 0d ? asset.MarketCap : asset.Price * asset.Shares;
                candidate.DividendYield = DividendRules.AnnualYield(candidate.AssetId);
                candidate.Momentum20 = FundMomentum20(asset);
                candidate.EventShock = asset.EventImpact
                    + asset.RiskPanicImpulse
                    + asset.RiskHerdImpulse
                    + asset.AbnormalPanicImpulse
                    + asset.AbnormalHerdImpulse;
                candidates.Add(candidate);
            }

            return candidates;
        }

        private static double FundMomentum20(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            List<Candle> daily = asset.DailyCandles;
            if (daily != null && daily.Count >= 2)
            {
                int lastIndex = daily.Count - 1;
                int firstIndex = daily.Count - 21;
                if (firstIndex < 0)
                {
                    firstIndex = 0;
                }

                Candle first = daily[firstIndex];
                Candle last = daily[lastIndex];
                if (first != null && last != null && first.Close > 0d && last.Close > 0d)
                {
                    return last.Close / first.Close - 1d;
                }
            }

            if (asset.BasePrice > 0d && asset.Price > 0d)
            {
                return asset.Price / asset.BasePrice - 1d;
            }

            return 0d;
        }

        /// <summary>基金快照行（数字全部来自持久状态，不在快照里重算交易）。</summary>
        private static List<FundRowView> ReadFundRowsLocked()
        {
            List<FundRowView> rows = new List<FundRowView>();
            List<FundState> funds = EnsureFundsLocked();
            for (int i = 0; i < funds.Count; i++)
            {
                FundState fund = funds[i];
                if (fund == null || string.IsNullOrEmpty(fund.Id))
                {
                    continue;
                }

                FundRowView row = new FundRowView();
                row.Id = fund.Id;
                row.Name = fund.Name == null ? string.Empty : fund.Name;
                row.Strategy = (int)fund.Strategy;
                row.StrategyName = FundRules.Describe(fund.Strategy);
                row.Open = fund.Open ? 1 : 0;
                row.Nav = fund.Nav;
                row.TotalShares = fund.TotalShares;
                row.PlayerShares = fund.PlayerShares;
                row.ExternalShares = fund.ExternalShares;
                row.Aum = fund.Cash;
                row.Cash = fund.Cash;
                row.DayPnl = fund.DayPnl;
                row.TotalPnl = fund.TotalPnl;
                row.MgmtFeePaid = fund.MgmtFeePaid;
                row.PerfFeePaid = fund.PerfFeePaid;
                row.ExternalHighWaterValue = fund.ExternalHighWaterValue;
                row.CitizenFeePaid = fund.CitizenFeePaid;
                row.MgmtFeeAnnual = fund.MgmtFeeAnnual;
                row.HighWaterNav = fund.HighWaterNav;
                row.CreatedDay = fund.CreatedDay;
                row.LastRebalanceDay = fund.LastRebalanceDay;
                row.LowNavDays = fund.LowNavDays;
                row.SettlementShortfall = fund.SettlementShortfall;
                row.Notice = fund.Notice == null ? string.Empty : fund.Notice;
                row.Closed = fund.Closed ? 1 : 0;
                row.NavHistory = FormatSeries(fund.NavHistory);
                row.Drawdown = FundRules.MaxDrawdown(fund.NavHistory);
                row.Basket = FormatBasket(fund.Basket);
                row.RebalanceCostRate = FundRules.RebalanceCostRateFor(fund.Cash);
                row.ReportDays = Math.Min(
                    FundRules.kReportDays,
                    fund.PnlHistory == null ? 0 : fund.PnlHistory.Count);
                // 用净值序列而不是 ReturnHistory：后者只反映策略盈亏，不含管理费 / 业绩报酬 / 调仓成本。
                row.ReportReturn = FundRules.RecentNavReturn(fund.NavHistory, FundRules.kReportDays);
                row.ReportPnl = FundRules.RecentSum(fund.PnlHistory, FundRules.kReportDays);
                row.ReportFee = FundRules.RecentSum(fund.FeeHistory, FundRules.kReportDays);
                row.ReportFlow = FundRules.RecentSum(fund.FlowHistory, FundRules.kReportDays);
                rows.Add(row);
            }

            return rows;
        }

        /// <summary>存档导出：深拷贝，避免界面线程与存档线程共享同一批对象。</summary>
        private static List<FundState> ExportFundsLocked()
        {
            return CopyFunds(EnsureFundsLocked());
        }

        /// <summary>基金深拷贝 + 归一（旧档清洗 / 导出 / 读档共用）。</summary>
        private static List<FundState> CopyFunds(List<FundState> source)
        {
            List<FundState> copy = new List<FundState>();
            if (source == null)
            {
                return copy;
            }

            int maxRows = FundRules.kMaxFunds + 1;   // 允许当天一条清盘留痕
            for (int i = 0; i < source.Count && copy.Count < maxRows; i++)
            {
                FundState fund = source[i];
                if (fund == null || string.IsNullOrEmpty(fund.Id))
                {
                    continue;
                }

                FundState item = new FundState();
                item.Id = fund.Id;
                item.Name = fund.Name == null ? string.Empty : fund.Name;
                item.Strategy = fund.Strategy;
                item.CreatedDay = fund.CreatedDay;
                item.SeedCapital = fund.SeedCapital;
                item.Cash = fund.Cash;
                item.PlayerShares = fund.PlayerShares;
                item.ExternalShares = fund.ExternalShares;
                item.HighWaterNav = fund.HighWaterNav;
                item.MgmtFeeAnnual = fund.MgmtFeeAnnual;
                item.Open = fund.Open;
                item.LastFeeDay = fund.LastFeeDay;
                item.LastRebalanceDay = fund.LastRebalanceDay;
                item.LowNavDays = fund.LowNavDays;
                item.DayPnl = fund.DayPnl;
                item.TotalPnl = fund.TotalPnl;
                item.MgmtFeePaid = fund.MgmtFeePaid;
                item.PerfFeePaid = fund.PerfFeePaid;
                item.ExternalHighWaterValue = fund.ExternalHighWaterValue;
                item.CitizenFeePaid = fund.CitizenFeePaid;
                item.SettlementShortfall = fund.SettlementShortfall;
                item.Notice = fund.Notice == null ? string.Empty : fund.Notice;
                item.Closed = fund.Closed;
                item.ClosedDay = fund.ClosedDay;

                if (fund.Basket != null)
                {
                    for (int b = 0; b < fund.Basket.Count; b++)
                    {
                        FundHoldingWeight row = fund.Basket[b];
                        if (row == null)
                        {
                            continue;
                        }

                        FundHoldingWeight weight = new FundHoldingWeight();
                        weight.AssetId = row.AssetId == null ? string.Empty : row.AssetId;
                        weight.Symbol = row.Symbol == null ? string.Empty : row.Symbol;
                        weight.Weight = row.Weight;
                        item.Basket.Add(weight);
                    }
                }

                if (fund.ReturnHistory != null)
                {
                    for (int r = 0; r < fund.ReturnHistory.Count; r++)
                    {
                        item.ReturnHistory.Add(fund.ReturnHistory[r]);
                    }
                }

                CopyHistory(fund.NavHistory, item.NavHistory);
                CopyHistory(fund.PnlHistory, item.PnlHistory);
                CopyHistory(fund.FeeHistory, item.FeeHistory);
                CopyHistory(fund.FlowHistory, item.FlowHistory);

                FundRules.Normalize(item);
                if (item.TotalShares <= 0d && item.Cash <= 0d && !item.Closed)
                {
                    continue;
                }

                if (item.Closed)
                {
                    // 清盘行只用于当天提示：净值保持 0，不让 Normalize 的"零份额回落 1"复活成假净值。
                    item.Nav = 0d;
                }

                copy.Add(item);
            }

            return copy;
        }

        private static void CopyHistory(List<double> source, List<double> target)
        {
            if (source == null || target == null)
            {
                return;
            }

            for (int i = 0; i < source.Count; i++)
            {
                target.Add(source[i]);
            }
        }

        /// <summary>净值曲线：逗号分隔，固定 InvariantCulture（存档/界面都不受系统语言影响）。</summary>
        private static string FormatSeries(List<double> values)
        {
            if (values == null || values.Count == 0)
            {
                return string.Empty;
            }

            List<string> parts = new List<string>(values.Count);
            for (int i = 0; i < values.Count; i++)
            {
                double value = values[i];
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    value = 0d;
                }

                parts.Add(value.ToString("0.####", CultureInfo.InvariantCulture));
            }

            return string.Join(",", parts.ToArray());
        }

        /// <summary>策略权重：`SYM:35.0/SYM2:25.0`（只读展示，不参与任何交易）。</summary>
        private static string FormatBasket(List<FundHoldingWeight> basket)
        {
            if (basket == null || basket.Count == 0)
            {
                return string.Empty;
            }

            List<string> parts = new List<string>(basket.Count);
            for (int i = 0; i < basket.Count && parts.Count < FundRules.kMaxBasket; i++)
            {
                FundHoldingWeight row = basket[i];
                if (row == null || row.Weight <= 0d)
                {
                    continue;
                }

                string label = string.IsNullOrEmpty(row.Symbol) ? row.AssetId : row.Symbol;
                if (string.IsNullOrEmpty(label))
                {
                    continue;
                }

                label = label.Replace(",", string.Empty).Replace(":", string.Empty).Replace("/", string.Empty);
                parts.Add(label + ":" + (row.Weight * 100d).ToString("0.#", CultureInfo.InvariantCulture));
            }

            return string.Join("/", parts.ToArray());
        }

        /// <summary>大宗接单：读档/首次访问归一。</summary>
        private static BlockTradeStateData EnsureBlockTradesLocked()
        {
            if (s_BlockTrades == null)
            {
                s_BlockTrades = new BlockTradeStateData();
            }

            s_BlockTrades.EnsureInitialized();
            return s_BlockTrades;
        }

        /// <summary>
        /// 大宗单日结（玩法 C，口径 A）：扫描机构超配，把超配部分的 30% 挂成可接大宗单。
        ///
        /// **不动任何持仓**：这里只"挂单"（记录可接量），真正扣减发生在玩家接单时
        /// <see cref="AcceptBlockTrade"/>。所以本段不会改变守恒等式，也不会被反复执行放大。
        /// </summary>
        private static void SettleBlockTrades(int dayIndex)
        {
            BlockTradeStateData book = EnsureBlockTradesLocked();
            book.EnsureInitialized();

            // 每天重算：昨天的挂单作废（行情变了，折价与可接量都要跟着变）。
            book.Rows.Clear();

            if (s_Market.InstitutionCount <= 0)
            {
                return;
            }

            for (int a = 0; a < s_Market.Assets.Count && book.Rows.Count < BlockTradeRules.kMaxRows; a++)
            {
                MarketAsset asset = s_Market.Assets[a];
                if (asset == null || asset.Price <= 0d || asset.Shares <= 0d)
                {
                    continue;
                }

                // 折价按 20 日累计换手分档（口径写死 20：大宗折价本该看中期流动性，不是当日）
                List<double> vols = new List<double>();
                s_Market.ReadCompletedDailyVolumes(asset, 20, vols);
                double turnover20 = AbnormalMoveRules.CumulativeTurnoverPercent(vols, 20, asset.FreeFloatShares());
                double discount = BlockTradeRules.DiscountFor(turnover20);

                // 机构桶在该标的上的合计持股（公开聚合接口；逐家明细不对外，也不需要）
                double bucketShares = s_Market.InstitutionHeldShares(asset.Id);
                if (bucketShares <= 0d)
                {
                    continue;
                }

                long offer = BlockTradeRules.OfferSharesFor(bucketShares, asset.Shares);
                if (offer <= 0L)
                {
                    continue;
                }

                BlockTradeRow row = new BlockTradeRow();
                row.AssetId = asset.Id;
                row.Symbol = asset.Symbol;
                row.OpenDay = dayIndex;
                row.OfferedShares = offer;
                row.FilledShares = 0L;
                row.DiscountPercent = discount;
                row.DealPrice = BlockTradeRules.DiscountPrice(asset.Price, discount);
                row.LockUntilDay = BlockTradeRules.LockedUntilDay(dayIndex);
                row.CounterpartyInstitution = "机构";
                book.Rows.Add(row);
            }
        }

        /// <summary>
        /// 接单（玩法 C）：玩家按折价买入一笔大宗，股数从挂单里扣、从机构持仓里扣，钱从玩家账户到机构。
        ///
        /// 守恒四条（缺一条就会凭空生股/生钱）：
        /// ① 机构持仓减 → ② 玩家持仓增 → ③ 玩家现金减 → ④ 机构现金增，且 ①② 同量、③④ 同额。
        /// </summary>
        public static string AcceptBlockTrade(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "没有这只标的。";
                }

                BlockTradeStateData book = EnsureBlockTradesLocked();
                BlockTradeRow row = null;
                for (int i = 0; i < book.Rows.Count; i++)
                {
                    BlockTradeRow candidate = book.Rows[i];
                    if (candidate != null
                        && string.Equals(candidate.AssetId, assetId, StringComparison.OrdinalIgnoreCase)
                        && candidate.OfferedShares > candidate.FilledShares)
                    {
                        row = candidate;
                        break;
                    }
                }

                if (row == null)
                {
                    return "当前没有可接的大宗单（机构没有超配，或已接完）。";
                }

                double price = row.DealPrice;
                long available = row.OfferedShares - row.FilledShares;
                long affordable = price > 0d ? (long)Math.Floor(s_Trading.Account.Cash / price) : 0L;
                long want = Math.Min(available, affordable);

                if (want <= 0L)
                {
                    return "现金不足：这笔大宗需要 " + price.ToString("0.00") + " 元/股。";
                }

                int dayIndex = s_Market.DayIndex;

                // ① 从机构持仓真实扣除：走 MarketEngine 的唯一写入口（按各家比例扣减 + 记现金）。
                double takenDouble = s_Market.TakeInstitutionShares(asset, (double)want, price);
                long taken = (long)Math.Floor(takenDouble);
                if (taken <= 0L)
                {
                    return "机构持仓已不足，接单失败。";
                }

                // ③ 玩家现金减少（②④ 已在 TakeInstitutionShares 与下面的建仓里完成/对冲）。
                double cost = Math.Round((double)taken * price, 2);
                s_Trading.Account.Cash -= cost;

                // ② 玩家持仓增加（照抄 IPO 交割的建仓写法：Positions 是只读视图，必须走 AddPosition）。
                Position position = new Position();
                position.Id = "BLK" + asset.Id + "_" + dayIndex + "_" + s_Market.TickIndex;
                position.AssetId = asset.Id;
                position.Side = PositionSide.Long;
                position.Quantity = (int)taken;
                position.EntryPrice = price;
                position.Multiplier = asset.Multiplier;
                position.Leverage = 1d;
                position.Margin = cost;
                position.OpenedTick = s_Market.TickIndex;
                position.OpenedDay = dayIndex;
                position.IsStock = true;
                position.Borrowed = 0d;
                position.AccruedInterest = 0d;
                position.OverCap = false;
                position.LockedQuantity = (int)taken;
                position.LockUntilDay = row.LockUntilDay;
                s_Trading.AddPosition(position);
                s_Trading.MarkToMarket(s_Market);
                s_PendingWalletDelta -= cost;

                row.FilledShares += taken;
                s_Revision += 1;

                return asset.Symbol + " 接大宗 " + taken + " 股，"
                    + price.ToString("0.00") + " 元/股（折价 " + row.DiscountPercent.ToString("0.0") + "%），"
                    + "锁定至第 " + row.LockUntilDay + " 日。";
            }
        }

        /// <summary>大宗只读视图（写快照用）。</summary>
        private static List<BlockTradeRow> ReadBlockTradeRowsLocked()
        {
            EnsureBlockTradesLocked();
            return new List<BlockTradeRow>(s_BlockTrades.Rows);
        }

        /// <summary>可转债：读档/首次访问归一。</summary>
        private static ConvertibleBondBook EnsureConvertiblesLocked()
        {
            if (s_Convertibles == null)
            {
                s_Convertibles = new ConvertibleBondBook();
            }

            s_Convertibles.EnsureInitialized();
            return s_Convertibles;
        }

        /// <summary>标的最近 N 根日 K 的收盘均价（可转债转股价用它做基准）。</summary>
        private static double AverageClose20(MarketAsset asset)
        {
            if (asset == null || asset.DailyCandles == null || asset.DailyCandles.Count == 0)
            {
                return 0d;
            }

            int count = asset.DailyCandles.Count;
            int take = count < 20 ? count : 20;
            double sum = 0d;
            int used = 0;

            for (int i = count - take; i < count; i++)
            {
                Candle c = asset.DailyCandles[i];
                if (c == null || c.Close <= 0d)
                {
                    continue;
                }

                sum += c.Close;
                used++;
            }

            return used > 0 ? sum / used : 0d;
        }

        /// <summary>
        /// 买入可转债（玩法 E）：按面值扣现金，票息与发行价**复用城投债的定价函数**（债底对齐）。
        ///
        /// 口径：期限 1825 日、票息 = 城投票息 × 0.6、转股价 = 20 日均价 ×(1+溢价率)。
        /// 每只正股最多一张转债（口径 ④），重复买入是**加仓**同一张。
        /// </summary>
        public static string BuyConvertibleBond(string assetId, double faceValue)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "没有这只标的。";
                }

                if (!(faceValue > 0d) || double.IsNaN(faceValue) || double.IsInfinity(faceValue))
                {
                    return RecordBondOperation(CityBondStatus.InvalidAmount, 0d);
                }

                double avg = AverageClose20(asset);
                if (avg <= 0d)
                {
                    return "该标的还没有足够的日 K，暂时无法定价可转债。";
                }

                double premium = ConvertibleBondRules.PremiumFor(asset.Id);
                double convPrice = ConvertibleBondRules.ConversionPrice(avg, premium);
                if (convPrice <= 0d)
                {
                    return "转股价无效，暂无法发行。";
                }

                // 债底对齐：票息取城投口径后再打六折；发行价用城投的信用/期限曲线。
                double credit = CityBankRules.CreditScore(s_Metrics);
                double cityCoupon = CityBondRules.CouponPercent(credit, s_BondSettings);
                double coupon = ConvertibleBondRules.CouponPercent(cityCoupon);
                double issuePricePercent = CityBondRules.PricePercent(
                    credit, ConvertibleBondRules.kTermDays, ConvertibleBondRules.kTermDays, s_BondSettings);

                double cost = Math.Round(faceValue * issuePricePercent / 100d, 2);
                if (cost <= 0d)
                {
                    return "发行价无效。";
                }

                if (s_Trading.Account.Cash < cost)
                {
                    return "现金不足：这笔需要 " + cost.ToString("0.00") + " 元。";
                }

                int dayIndex = s_Market.DayIndex;
                ConvertibleBondBook book = EnsureConvertiblesLocked();
                ConvertibleBondAsset bond = book.Ensure(asset.Id, asset.Symbol);

                if (bond.PlayerFaceValue <= 0d)
                {
                    // 首次买入才定条款；后续加仓沿用同一张的转股价与票息。
                    bond.ConversionPrice = convPrice;
                    bond.CouponPercent = coupon;
                    bond.IssueDay = dayIndex;
                    bond.MaturityDay = dayIndex + ConvertibleBondRules.kTermDays;
                    bond.ForcedRedeemed = false;
                    bond.PutBack = false;
                    bond.Above130Streak = 0;
                    bond.Below70Streak = 0;
                }

                s_Trading.Account.Cash -= cost;
                bond.PlayerFaceValue += faceValue;
                s_Revision += 1;

                return asset.Symbol + " 买入可转债 " + faceValue.ToString("0") + " 元面值，"
                    + "价 " + issuePricePercent.ToString("0.##") + "%，票息 " + coupon.ToString("0.##") + "%，"
                    + "转股价 " + bond.ConversionPrice.ToString("0.00") + "（溢价 " + (premium * 100d).ToString("0.0") + "%）。";
            }
        }

        /// <summary>
        /// 转股（玩法 E）：债仓减、股票仓增、零头退现金 —— 三处之和恒等于消耗的面值。
        ///
        /// 守恒（唯一等式）：
        ///   股数 M = floor(F / 转股价)；零头 R = F − M×转股价
        ///   债 −F ；股 +M 股（成本 M×转股价）；现金 +R
        /// </summary>
        public static string ConvertBondToShares(string assetId, double faceValue)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "没有这只标的。";
                }

                if (asset.Delisted)
                {
                    return "标的已退市，不能转股。";
                }

                ConvertibleBondAsset bond = EnsureConvertiblesLocked().Find(assetId);
                if (bond == null || bond.PlayerFaceValue <= 0d)
                {
                    return "你没有这只标的的可转债。";
                }

                if (!(faceValue > 0d))
                {
                    faceValue = bond.PlayerFaceValue;
                }

                if (faceValue > bond.PlayerFaceValue)
                {
                    return "转股面值超过持有（持有 " + bond.PlayerFaceValue.ToString("0") + " 元）。";
                }

                long shares = ConvertibleBondRules.SharesFor(faceValue, bond.ConversionPrice);
                if (shares <= 0L)
                {
                    return "面值不足一股（转股价 " + bond.ConversionPrice.ToString("0.00") + "）。";
                }

                double odd = ConvertibleBondRules.OddCash(faceValue, shares, bond.ConversionPrice);
                int dayIndex = s_Market.DayIndex;

                // 债仓减
                bond.PlayerFaceValue -= faceValue;
                if (bond.PlayerFaceValue < 0.000001d)
                {
                    bond.PlayerFaceValue = 0d;
                }

                // 股票仓增：照抄 IPO 交割建仓（Positions 只读，必须走 AddPosition）
                double basis = (double)shares * bond.ConversionPrice;
                Position position = new Position();
                position.Id = "CVB" + asset.Id + "_" + dayIndex + "_" + s_Market.TickIndex;
                position.AssetId = asset.Id;
                position.Side = PositionSide.Long;
                position.Quantity = (int)shares;
                position.EntryPrice = bond.ConversionPrice;
                position.Multiplier = asset.Multiplier;
                position.Leverage = 1d;
                position.Margin = basis;
                position.OpenedTick = s_Market.TickIndex;
                position.OpenedDay = dayIndex;
                position.IsStock = true;
                position.Borrowed = 0d;
                position.AccruedInterest = 0d;
                position.OverCap = false;
                s_Trading.AddPosition(position);
                s_Trading.MarkToMarket(s_Market);

                // 零头退现金（不退就是吞掉玩家的钱）
                if (odd > 0d)
                {
                    s_Trading.Account.Cash += odd;
                }

                s_Revision += 1;

                return asset.Symbol + " 转股 " + faceValue.ToString("0") + " 元面值 → "
                    + shares + " 股（转股价 " + bond.ConversionPrice.ToString("0.00") + "），"
                    + (odd > 0d ? "零头 " + odd.ToString("0.00") + " 元已退现金。" : "无零头。");
            }
        }

        /// <summary>
        /// 可转债日结（玩法 E）：推进两条连击计数，满足条件就强赎 / 回售兑付。
        /// 两条路都必须**把面值清零**，否则玩家能反复触发（一天兑一次 = 无限印钱）。
        /// </summary>
        private static void SettleConvertibles(int dayIndex)
        {
            if (s_Convertibles == null)
            {
                return;
            }

            s_Convertibles.EnsureInitialized();

            for (int i = 0; i < s_Convertibles.Bonds.Count; i++)
            {
                ConvertibleBondAsset bond = s_Convertibles.Bonds[i];
                if (bond == null || bond.PlayerFaceValue <= 0d)
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(bond.AssetId);
                if (asset == null || asset.Price <= 0d)
                {
                    continue;
                }

                // 到期兑付（期限 5 年）：按面值还本，清仓。
                if (bond.MaturityDay > 0 && dayIndex >= bond.MaturityDay)
                {
                    double par = Math.Round(bond.PlayerFaceValue, 2);
                    s_Trading.Account.Cash += par;
                    bond.PlayerFaceValue = 0d;
                    bond.PutBack = true;
                    s_Revision += 1;
                    continue;
                }

                ConvertibleBondRules.AdvanceStreaks(bond, asset.Price);

                if (ConvertibleBondRules.ShouldForceRedeem(bond))
                {
                    double payout = ConvertibleBondRules.ForcedRedeemAmount(bond.PlayerFaceValue);
                    s_Trading.Account.Cash += payout;
                    bond.PlayerFaceValue = 0d;
                    bond.ForcedRedeemed = true;
                    s_Revision += 1;
                    continue;
                }

                if (ConvertibleBondRules.ShouldPutBack(bond))
                {
                    double payout = ConvertibleBondRules.PutBackAmount(bond.PlayerFaceValue);
                    s_Trading.Account.Cash += payout;
                    bond.PlayerFaceValue = 0d;
                    bond.PutBack = true;
                    s_Revision += 1;
                }
            }
        }

        /// <summary>可转债只读视图（写快照用）。</summary>
        private static List<ConvertibleBondRow> ReadConvertibleRowsLocked()
        {
            List<ConvertibleBondRow> rows = new List<ConvertibleBondRow>();
            if (s_Convertibles == null)
            {
                return rows;
            }

            s_Convertibles.EnsureInitialized();
            int dayIndex = s_Market.DayIndex;

            for (int i = 0; i < s_Convertibles.Bonds.Count && rows.Count < ConvertibleBondRules.kMaxRows; i++)
            {
                ConvertibleBondAsset bond = s_Convertibles.Bonds[i];
                if (bond == null || bond.PlayerFaceValue <= 0d)
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(bond.AssetId);

                ConvertibleBondRow row = new ConvertibleBondRow();
                row.AssetId = bond.AssetId;
                row.Symbol = bond.Symbol;
                row.ConversionPrice = bond.ConversionPrice;
                row.ConversionRatio = ConvertibleBondRules.ConversionRatio(bond.ConversionPrice);
                row.ConversionValue = asset == null
                    ? 0d
                    : ConvertibleBondRules.ConversionValue(asset.Price, bond.ConversionPrice);
                row.PlayerFaceValue = bond.PlayerFaceValue;
                row.CouponPercent = bond.CouponPercent;
                row.IssueDay = bond.IssueDay;
                row.MaturityDay = bond.MaturityDay;
                row.DaysToMaturity = bond.MaturityDay > 0 ? Math.Max(0, bond.MaturityDay - dayIndex) : 0;
                row.Above130Streak = bond.Above130Streak;
                row.Below70Streak = bond.Below70Streak;
                row.ForcedRedeemed = bond.ForcedRedeemed;
                row.PutBack = bond.PutBack;
                rows.Add(row);
            }

            return rows;
        }

        private static IpoStateData EnsureIpoLocked()
        {
            if (s_IpoBook == null)
            {
                s_IpoBook = new IpoStateData();
            }

            s_IpoBook.EnsureInitialized();
            return s_IpoBook;
        }

        /// <summary>
        /// 申购新股：冻结 股数 × 发行价（从交易所账户现金扣走），记录签数。
        ///
        /// 钱的口径：全程在交易所账户内部搬家 —— 申购扣 <c>Account.Cash</c>，
        /// 上市日未中签部分原路退回同一个账户。**不动钱包、不新造钱**。
        /// 窗口外 / 重复申购 / 资金不足 一律拒单并给可读原因。
        /// </summary>
        public static string SubscribeIpo(string assetId, int quantity)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "没有这只标的。";
                }

                int day = s_Market.DayIndex;
                IpoStateData book = EnsureIpoLocked();
                IpoIssueStateData issue = book.Find(assetId);
                if (issue == null)
                {
                    // 没有在途发行 ⇒ 用当天作为公告日，发行价按参考价算。
                    issue = book.Ensure(assetId, asset.Symbol, asset.Price, day);
                }

                if (issue.Settled)
                {
                    return "该新股已完成交割，不能再申购。";
                }

                if (!IpoRules.IsSubscriptionOpen(issue.AnnounceDay, day))
                {
                    return "当前不在申购窗口内（公告第 " + issue.AnnounceDay + " 天起 "
                        + IpoRules.kSubscriptionDays + " 天）。";
                }

                int signs = IpoRules.SignsFor(quantity);
                if (signs <= 0)
                {
                    return "申购数量不足 1 签（每签 " + IpoRules.kLotteryUnit + " 股）。";
                }

                if (issue.PlayerSigns > 0)
                {
                    return "本次发行已经申购过，不能重复申购。";
                }

                double frozen = IpoRules.FrozenCash(signs * IpoRules.kLotteryUnit, issue.IssuePrice);
                if (!(frozen > 0d) || frozen > s_Trading.Account.Cash)
                {
                    return "可用资金不足以冻结（需要 " + frozen.ToString("0.00") + " 元）。";
                }

                s_Trading.Account.Cash -= frozen;
                issue.PlayerSigns = signs;
                issue.FrozenCash = frozen;
                s_Revision += 1;
                ModDiagnostics.Info(string.Format(
                    "IPO subscribe: {0} signs={1} price={2:0.##} frozen={3:0.00} listingDay={4}",
                    asset.Symbol, signs, issue.IssuePrice, frozen,
                    IpoRules.ListingDay(issue.AnnounceDay)));

                return string.Format("申购 {0} 签（{1} 股），冻结 {2:0.00} 元，第 {3} 天上市。",
                    signs, signs * IpoRules.kLotteryUnit, frozen, IpoRules.ListingDay(issue.AnnounceDay));
            }
        }

        /// <summary>
        /// 上市日交割（日结调用）：逐签判定中签 → 中签股数按发行价变成持仓，
        /// 未中签部分退回交易所账户。中签是"把冻结的钱换成股票"，不产生新钱。
        /// </summary>
        private static void SettleIpo(int dayIndex)
        {
            IpoStateData book = EnsureIpoLocked();
            for (int i = 0; i < book.Issues.Count; i++)
            {
                IpoIssueStateData issue = book.Issues[i];
                if (issue == null || issue.Settled || issue.PlayerSigns <= 0)
                {
                    continue;
                }

                if (!IpoRules.IsListingDay(issue.AnnounceDay, dayIndex))
                {
                    continue;
                }

                issue.Settled = true;
                MarketAsset asset = s_Market.FindAsset(issue.AssetId);
                // 中签率单轨（T-20261105-036）：结算与界面都走 WinRate（100 ÷ 超购）。
                // 旧口径这里用的是 AllotmentRate（assetId 哈希 0.1%~5%），与界面显示的
                // WinRate（1%~100%）差一个数量级，玩家会同时看到两个中签率。
                double rate = IpoRules.WinRate(issue.AssetId);
                int allotted = IpoRules.AllottedShares(issue.AssetId, issue.PlayerSigns, rate);
                double refund = IpoRules.Refund(issue.FrozenCash, allotted, issue.IssuePrice);

                issue.AllottedShares = allotted;
                issue.Refunded = refund;

                if (refund > 0d)
                {
                    s_Trading.Account.Cash += refund;
                }

                if (allotted > 0 && asset != null)
                {
                    double cost = Math.Round(allotted * issue.IssuePrice, 2);
                    Position position = new Position();
                    position.Id = "IPO" + issue.AssetId + "_" + dayIndex;
                    position.AssetId = issue.AssetId;
                    position.Side = PositionSide.Long;
                    position.Quantity = allotted;
                    position.EntryPrice = issue.IssuePrice;
                    position.Multiplier = asset.Multiplier;
                    position.Leverage = 1d;
                    position.Margin = cost;
                    position.OpenedTick = dayIndex * 8;
                    position.OpenedDay = dayIndex;
                    position.IsStock = true;
                    position.Borrowed = 0d;
                    position.AccruedInterest = 0d;
                    position.OverCap = false;
                    // Positions 是只读视图（AsReadOnly）——必须走引擎的写入口，
                    // 直接 Insert 会抛 NotSupportedException（旧实现只有在真的中签时才暴露）。
                    s_Trading.AddPosition(position);
                    s_Trading.MarkToMarket(s_Market);
                }

                s_Revision += 1;
                ModDiagnostics.Info(string.Format(
                    "IPO settled: {0} signs={1} rate={2:0.####} allotted={3} price={4:0.##} refund={5:0.00}",
                    issue.Symbol, issue.PlayerSigns, rate, allotted, issue.IssuePrice, refund));
            }
        }

        /// <summary>快照用：我的申购行（只发真的申购过的）。</summary>
        private static List<IpoSubscriptionRow> ReadIpoSubscriptionRowsLocked()
        {
            IpoStateData book = EnsureIpoLocked();
            List<IpoSubscriptionRow> rows = new List<IpoSubscriptionRow>();
            int day = s_Market.DayIndex;
            for (int i = 0; i < book.Issues.Count; i++)
            {
                IpoIssueStateData issue = book.Issues[i];
                if (issue == null || issue.PlayerSigns <= 0)
                {
                    continue;
                }

                MarketAsset underlying = s_Market.FindAsset(issue.AssetId);
                double price = underlying == null ? issue.IssuePrice : underlying.Price;
                int shares = issue.PlayerSigns * IpoRules.kLotteryUnit;

                IpoSubscriptionRow row = new IpoSubscriptionRow();
                row.IpoId = issue.AssetId;
                row.Symbol = issue.Symbol;
                row.Name = underlying == null ? issue.Symbol
                    : (string.IsNullOrEmpty(underlying.DisplayNameZh) ? issue.Symbol : underlying.DisplayNameZh);
                row.SubscribedShares = shares;
                row.FrozenCash = issue.FrozenCash;
                row.AllottedShares = issue.AllottedShares;
                row.RefundCash = issue.Refunded;
                row.LotteryRate = IpoRules.WinRate(issue.AssetId) * 100d;
                row.IssuePrice = issue.IssuePrice;
                row.Status = IpoRules.Status(issue.AnnounceDay, day);
                row.ListingDay = IpoRules.ListingDay(issue.AnnounceDay);

                // 浮盈：中签股数按现价与发行价之差
                row.Profit = issue.AllottedShares > 0 ? (price - issue.IssuePrice) * issue.AllottedShares : 0d;
                row.ProfitPercent = issue.AllottedShares > 0 && issue.IssuePrice > 0d
                    ? (price - issue.IssuePrice) / issue.IssuePrice * 100d
                    : 0d;
                rows.Add(row);
            }

            return rows;
        }

        /// <summary>快照用：把打新状态换成一行行只读视图。</summary>
        private static List<IpoRow> ReadIpoRowsLocked()
        {
            IpoStateData book = EnsureIpoLocked();
            List<IpoRow> rows = new List<IpoRow>(book.Issues.Count);
            int day = s_Market.DayIndex;
            for (int i = 0; i < book.Issues.Count; i++)
            {
                IpoIssueStateData issue = book.Issues[i];
                if (issue == null)
                {
                    continue;
                }

                IpoRow row = new IpoRow();
                row.AssetId = issue.AssetId;
                row.Symbol = issue.Symbol;
                row.IssuePrice = issue.IssuePrice;
                row.AnnounceDay = issue.AnnounceDay;
                row.ListingDay = IpoRules.ListingDay(issue.AnnounceDay);
                row.Signs = issue.PlayerSigns;
                row.FrozenCash = issue.FrozenCash;
                row.AllottedShares = issue.AllottedShares;
                row.Refunded = issue.Refunded;
                // 契约单位是「%」（与 ipoWinRatePercent 同量纲），不是 0~1 的小数。
                row.AllotmentRate = IpoRules.WinRate(issue.AssetId) * 100d;
                row.Settled = issue.Settled;
                row.DaysToListing = IpoRules.DaysUntilListing(issue.AnnounceDay, day);
                int untilClose = IpoRules.SubscriptionCloseDay(issue.AnnounceDay) - day;
                row.DaysLeft = untilClose > 0 ? untilClose : 0;

                // ===== wb 契约（types.ts IpoRowView）补充字段：字符串原文由 C# 给，前端不重拼 =====
                MarketAsset underlying = s_Market.FindAsset(issue.AssetId);
                row.Name = underlying == null ? issue.Symbol
                    : (string.IsNullOrEmpty(underlying.DisplayNameZh) ? issue.Symbol : underlying.DisplayNameZh);
                row.Sector = underlying == null ? string.Empty
                    : (string.IsNullOrEmpty(underlying.ListedSector) ? underlying.Sector : underlying.ListedSector);
                // 契约要的是「网上发行量」（总股本 × 30% = ListingRules.InitialFreeFloatFraction），
                // 不是总股本本身。旧实现发 underlying.Shares，界面按万股显示会大 3.3 倍。
                row.IssueShares = underlying == null
                    ? 0d
                    : Math.Round(underlying.Shares * ListingRules.InitialFreeFloatFraction, 0);
                row.MinLot = IpoRules.kLotteryUnit;
                row.SubscribeEndDay = IpoRules.SubscriptionCloseDay(issue.AnnounceDay);
                row.OversubscribeX = IpoRules.OversubscribeMultiple(issue.AssetId);
                row.WinRatePercent = IpoRules.WinRate(issue.AssetId) * 100d;
                row.HotLabel = IpoRules.HotLabel(issue.AssetId);
                row.BreakRiskLabel = IpoRules.BreakRiskLabel(issue.AssetId);
                row.ExpectedOpenPremium = IpoRules.ExpectedOpenPremium(issue.AssetId);
                row.Status = IpoRules.Status(issue.AnnounceDay, day);
                rows.Add(row);
            }

            return rows;
        }

        /// <summary>界面用：当前在途 / 最近交割的打新记录（防御性副本）。</summary>
        public static List<IpoIssueStateData> ReadIpoIssues()
        {
            lock (s_Lock)
            {
                IpoStateData book = EnsureIpoLocked();
                List<IpoIssueStateData> copy = new List<IpoIssueStateData>(book.Issues.Count);
                for (int i = 0; i < book.Issues.Count; i++)
                {
                    if (book.Issues[i] != null)
                    {
                        copy.Add(book.Issues[i]);
                    }
                }

                return copy;
            }
        }

        private static IpoStateData ExportIpoLocked()
        {
            return EnsureIpoLocked();
        }

        /// <summary>读档恢复打新状态：旧档没有该字段 ⇒ 空状态；坏行（空 id / 负签数）逐条丢掉。</summary>
        private static void ImportIpoLocked(IpoStateData state)
        {
            s_IpoBook = new IpoStateData();
            if (state == null)
            {
                return;
            }

            state.EnsureInitialized();
            for (int i = 0; i < state.Issues.Count; i++)
            {
                IpoIssueStateData issue = state.Issues[i];
                if (issue == null || string.IsNullOrEmpty(issue.AssetId) || issue.PlayerSigns < 0)
                {
                    continue;
                }

                s_IpoBook.Issues.Add(issue);
            }
        }

        /// <summary>
        /// 季度财报（0.7.0 之后的新玩法）—— 纯信息玩法，**不碰任何现金**：
        ///   ① 财报前 5 天：发业绩预告（区间写进状态，界面显示"预计每股 X~Y 元"）；
        ///   ② 财报日：算实际 EPS，与预告中值比出 surprise，按 <see cref="EarningsRules.ReRateFactor"/>
        ///      改估值锚 <c>FairValue</c>（价格会随均值回归慢慢反映过来，不是一次性跳空）；
        ///   ③ 记录留档（最近 12 条），供界面复盘。
        /// 因为只改估值锚、不动钱，这条功能对现金守恒零风险 —— 这是它能在夜里安全落地的原因。
        /// </summary>
        private static void SettleEarnings(int dayIndex)
        {
            if (s_Earnings == null)
            {
                s_Earnings = new EarningsStateData();
            }

            s_Earnings.EnsureInitialized();

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (!IsCapitalActionEligible(asset))
                {
                    continue;
                }

                EarningsAssetStateData entry = s_Earnings.EnsureAsset(asset.Id, asset.Symbol);
                double baseline = EarningsRules.BaselineEps(asset.Price);

                // ① 预告
                if (EarningsRules.IsGuidanceDay(asset.Id, dayIndex))
                {
                    int reportDay = EarningsRules.NextReportDay(asset.Id, dayIndex);
                    entry.GuidanceLow = EarningsRules.GuidanceLow(asset.Id, reportDay, baseline);
                    entry.GuidanceHigh = EarningsRules.GuidanceHigh(asset.Id, reportDay, baseline);
                    entry.GuidanceForDay = reportDay;
                    ModDiagnostics.Info(string.Format(
                        "Earnings guidance: {0} day={1} for={2} range={3:0.###}~{4:0.###}",
                        asset.Symbol, dayIndex, reportDay, entry.GuidanceLow, entry.GuidanceHigh));
                }

                // ② 披露
                if (!EarningsRules.IsReportDay(asset.Id, dayIndex))
                {
                    continue;
                }

                double actual = EarningsRules.ActualEps(asset.Id, dayIndex, baseline);
                double low = entry.GuidanceForDay >= 0 ? entry.GuidanceLow : EarningsRules.GuidanceLow(asset.Id, dayIndex, baseline);
                double high = entry.GuidanceForDay >= 0 ? entry.GuidanceHigh : EarningsRules.GuidanceHigh(asset.Id, dayIndex, baseline);
                double mid = (low + high) * 0.5d;
                double surprise = EarningsRules.SurprisePercent(actual, mid);
                double factor = EarningsRules.ReRateFactor(surprise);

                double before = asset.FairValue;
                asset.FairValue = Math.Max(0.1d, asset.FairValue * factor);

                EarningsRecord record = new EarningsRecord();
                record.DayIndex = dayIndex;
                record.AssetId = asset.Id;
                record.Symbol = asset.Symbol;
                record.GuidanceLow = low;
                record.GuidanceHigh = high;
                record.GuidanceMid = mid;
                record.ActualEps = actual;
                record.SurprisePercent = surprise;
                record.FairValueFactor = factor;
                record.PriceAtReport = asset.Price;
                s_Earnings.Records.Add(record);
                while (s_Earnings.Records.Count > EarningsStateData.kMaxRecords)
                {
                    s_Earnings.Records.RemoveAt(0);
                }

                entry.LastReportDay = dayIndex;
                entry.LastActualEps = actual;
                entry.LastSurprisePercent = surprise;
                entry.GuidanceLow = 0d;
                entry.GuidanceHigh = 0d;
                entry.GuidanceForDay = -1;

                ModDiagnostics.Info(string.Format(
                    "Earnings report: {0} day={1} actual={2:0.###} guide={3:0.###}~{4:0.###} surprise={5:0.##}% factor={6:0.####} fair {7:0.####}->{8:0.####} ({9})",
                    asset.Symbol, dayIndex, actual, low, high, surprise * 100d, factor, before, asset.FairValue,
                    EarningsRules.SurpriseLabel(surprise)));
            }
        }

        /// <summary>界面用：最近披露的财报（防御性副本，旧 → 新）。</summary>
        public static List<EarningsRecord> ReadEarningsRecords()
        {
            lock (s_Lock)
            {
                if (s_Earnings == null)
                {
                    s_Earnings = new EarningsStateData();
                }

                s_Earnings.EnsureInitialized();
                List<EarningsRecord> copy = new List<EarningsRecord>(s_Earnings.Records.Count);
                for (int i = 0; i < s_Earnings.Records.Count; i++)
                {
                    if (s_Earnings.Records[i] != null)
                    {
                        copy.Add(s_Earnings.Records[i]);
                    }
                }

                return copy;
            }
        }

        /// <summary>审计/测试用：两融参数与累计值（杠杆上限、年利率、负债、累计利息、今日利息）。</summary>
        public static void ReadFinanceStats(
            out double stockLeverageCap,
            out double financeRatePercent,
            out double debt,
            out double interestPaid,
            out double interestToday)
        {
            lock (s_Lock)
            {
                stockLeverageCap = s_StockLeverageCap;
                financeRatePercent = s_FinanceRatePercent;
                interestPaid = s_FinanceInterestPaid;
                interestToday = s_FinanceInterestToday;
                debt = 0d;
                for (int i = 0; i < s_Trading.Positions.Count; i++)
                {
                    Position p = s_Trading.Positions[i];
                    if (p != null && p.IsStock)
                    {
                        debt += p.Borrowed + p.AccruedInterest;
                    }
                }
            }
        }

        /// <summary>快照用：所有在途业绩预告（一行一只标的）。</summary>
        private static List<EarningsAssetStateData> ReadPendingGuidances()
        {
            List<EarningsAssetStateData> rows = new List<EarningsAssetStateData>();
            lock (s_Lock)
            {
                if (s_Earnings == null)
                {
                    s_Earnings = new EarningsStateData();
                }

                s_Earnings.EnsureInitialized();
                for (int i = 0; i < s_Earnings.Assets.Count; i++)
                {
                    EarningsAssetStateData entry = s_Earnings.Assets[i];
                    if (entry != null && entry.GuidanceForDay >= 0)
                    {
                        rows.Add(entry);
                    }
                }
            }

            return rows;
        }

        /// <summary>界面用：在途业绩预告（还没被财报兑现的那份）；没有返回 null。</summary>
        public static EarningsAssetStateData ReadPendingGuidance(string assetId)
        {
            lock (s_Lock)
            {
                if (s_Earnings == null || s_Earnings.Assets == null || string.IsNullOrEmpty(assetId))
                {
                    return null;
                }

                for (int i = 0; i < s_Earnings.Assets.Count; i++)
                {
                    EarningsAssetStateData entry = s_Earnings.Assets[i];
                    if (entry != null
                        && string.Equals(entry.AssetId, assetId, StringComparison.OrdinalIgnoreCase)
                        && entry.GuidanceForDay >= 0)
                    {
                        return entry;
                    }
                }

                return null;
            }
        }

        private static EarningsStateData ExportEarningsLocked()
        {
            if (s_Earnings == null)
            {
                s_Earnings = new EarningsStateData();
            }

            s_Earnings.EnsureInitialized();
            while (s_Earnings.Records.Count > EarningsStateData.kMaxRecords)
            {
                s_Earnings.Records.RemoveAt(0);
            }

            return s_Earnings;
        }

        /// <summary>读档恢复财报状态：旧档没有该字段 ⇒ 空状态；坏行逐条丢掉。</summary>
        private static void ImportEarningsLocked(EarningsStateData state)
        {
            s_Earnings = new EarningsStateData();
            if (state == null)
            {
                return;
            }

            state.EnsureInitialized();
            for (int i = 0; i < state.Assets.Count; i++)
            {
                EarningsAssetStateData entry = state.Assets[i];
                if (entry == null || string.IsNullOrEmpty(entry.AssetId))
                {
                    continue;
                }

                s_Earnings.Assets.Add(entry);
            }

            for (int i = 0; i < state.Records.Count; i++)
            {
                EarningsRecord record = state.Records[i];
                if (record == null || string.IsNullOrEmpty(record.AssetId))
                {
                    continue;
                }

                s_Earnings.Records.Add(record);
            }
        }

        /// <summary>
        /// 期权核心实现（0.6.9 之后的新玩法）：买入 + 到期现金交割。
        ///
        /// 资金口径（唯一诚实答案）：
        ///   · 权利金：玩家钱包 −cost（s_PendingWalletDelta），市民（做市方）收入 +cost；
        ///   · 赔付：  玩家钱包 +payoff，市民支出 −payoff。
        ///   两侧都走同一笔钱 ⇒ 全局守恒；任何一侧漏记，VerifyCitizenCashConservation 会立刻报警。
        ///
        /// 线程/锁：本段全部在 s_Lock 内执行；到期结算由日结调用，绝不在 UI 线程跑。
        /// </summary>
        private static OptionStateData EnsureOptionsLocked()
        {
            if (s_OptionBook == null)
            {
                s_OptionBook = new OptionStateData();
                s_Earnings = new EarningsStateData();
            }

            s_OptionBook.EnsureInitialized();
            return s_OptionBook;
        }

        /// <summary>买入期权。返回可读状态（界面直接显示），失败不动任何状态。</summary>
        public static string BuyOption(string assetId, int strikeIndex, bool isCall, int contracts)
        {
            lock (s_Lock)
            {
                if (contracts <= 0 || contracts > OptionRules.kMaxContractsPerAsset)
                {
                    s_StatusMessage = "张数必须在 1–" + OptionRules.kMaxContractsPerAsset + " 之间。"; s_Revision += 1; return s_StatusMessage;
                }

                MarketAsset asset = s_Market.FindAsset(assetId);
                if (!IsCapitalActionEligible(asset))
                {
                    s_StatusMessage = "该标的不可交易（未上市 / 已退市 / 停牌）。"; s_Revision += 1; return s_StatusMessage;
                }

                double strike = OptionRules.StrikeAt(asset.Price, strikeIndex);
                if (!(strike > 0d))
                {
                    return "行权价档位无效。";
                }

                OptionStateData state = EnsureOptionsLocked();
                int held = 0;
                for (int i = 0; i < state.Positions.Count; i++)
                {
                    OptionPositionStateData p = state.Positions[i];
                    if (p != null && string.Equals(p.AssetId, asset.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        held += p.Contracts;
                    }
                }

                if (held + contracts > OptionRules.kMaxContractsPerAsset)
                {
                    return "单只期权最多持有 " + OptionRules.kMaxContractsPerAsset + " 张（已持有 " + held + " 张）。";
                }

                double annualVol = OptionRules.AnnualVolatilityFromDaily(asset.Volatility);
                double cost = OptionRules.PremiumCost(isCall, asset.Price, strike, annualVol, OptionRules.kBaseExpiryDays, contracts);
                if (!(cost > 0d))
                {
                    return "权利金计算异常，已中止。";
                }

                if (cost > s_Trading.Account.Cash)
                {
                    string shortfallMessage = string.Format(
                        "可用资金不足：这一张需要 {0:0.00} 元，交易所账户现金只有 {1:0.00} 元（现金在「账户」区，钱包里的钱不会自动转入）。",
                        cost, s_Trading.Account.Cash);
                    s_StatusMessage = shortfallMessage;
                    s_Revision += 1;
                    return shortfallMessage;
                }

                int day = s_Market.DayIndex;
                OptionPositionStateData position = new OptionPositionStateData();
                position.AssetId = asset.Id;
                position.Symbol = asset.Symbol;
                position.IsCall = isCall;
                position.Strike = strike;
                position.Contracts = contracts;
                position.OpenedDay = day;
                position.PremiumPaid = cost;
                position.EntrySpot = asset.Price;
                state.Positions.Insert(0, position);
                state.TotalPremiumIn += cost;

                s_PendingWalletDelta -= cost;
                s_Market.QueueCitizenOptionPremium(cost);
                s_Revision += 1;

                ModDiagnostics.Info(string.Format(
                    "Option bought: {0} {1} K={2:0.##} x{3} premium={4:0.00} spot={5:0.####} expiry={6}",
                    asset.Symbol, isCall ? "CALL" : "PUT", strike, contracts, cost, asset.Price,
                    OptionRules.ExpiryDay(day)));

                string boughtMessage = string.Format(
                    "买入 {0} {1} 张 {2}（行权价 {3:0.00}，权利金 {4:0.00} 元，{5} 天后到期）。",
                    asset.Symbol, contracts, isCall ? "认购" : "认沽", strike, cost,
                    OptionRules.kBaseExpiryDays);
                s_StatusMessage = boughtMessage;
                s_Revision += 1;
                return boughtMessage;
            }
        }

        /// <summary>
        /// 提前平仓：按做市方买回价（mid × 0.98）把在手期权卖回给做市方。
        ///
        /// 参数用**行权价数值**而不是档位下标：持仓是开仓时锁定的行权价，可能来自旧网格，
        /// 用当前网格下标反查会平错行（这是界面 bindings 注释里写死的约定）。
        /// 到期日当天不允许平仓（那天只能等现金交割），避免"先平再按交割价套一遍"。
        /// </summary>
        public static string SellOption(string assetId, double strike, bool isCall, int contracts)
        {
            lock (s_Lock)
            {
                if (contracts <= 0)
                {
                    return "平仓张数必须大于 0。";
                }

                OptionStateData book = EnsureOptionsLocked();
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return "该标的已不存在，无法平仓（等日结按最后价格结算）。";
                }

                int day = s_Market.DayIndex;
                OptionPositionStateData target = null;
                for (int i = 0; i < book.Positions.Count; i++)
                {
                    OptionPositionStateData p = book.Positions[i];
                    if (p != null
                        && string.Equals(p.AssetId, assetId, StringComparison.OrdinalIgnoreCase)
                        && p.IsCall == isCall
                        && Math.Abs(p.Strike - strike) < 0.005d)
                    {
                        target = p;
                        break;
                    }
                }

                if (target == null)
                {
                    return "没有匹配的期权持仓。";
                }

                if (OptionRules.RemainingDays(target.OpenedDay, day) <= 0 || OptionRules.IsExpired(target.OpenedDay, day))
                {
                    return "到期日当天不能平仓，只能等当日现金交割。";
                }

                int lots = contracts > target.Contracts ? target.Contracts : contracts;
                double annualVol = OptionRules.AnnualVolatilityFromDaily(asset.Volatility);
                int remaining = OptionRules.RemainingDays(target.OpenedDay, day);
                double bid = OptionRules.BidPrice(target.IsCall, asset.Price, target.Strike, annualVol, remaining);
                double proceeds = Math.Round(bid * lots * OptionRules.kContractMultiplier, 2);
                if (!(proceeds > 0d))
                {
                    return "买回价过低，收回金额为 0，已中止（等日结或到期处理）。";
                }

                double citizenCash = s_Market.CitizenCashTotal;
                double payable = proceeds;
                if (payable > citizenCash)
                {
                    payable = citizenCash > 0d ? citizenCash : 0d;
                    book.TotalShortfall += proceeds - payable;
                    ModDiagnostics.Info(string.Format(
                        "Option close capped: want={0:0.00} paid={1:0.00} citizenCash={2:0.00}",
                        proceeds, payable, citizenCash));
                }

                if (payable > 0d)
                {
                    s_PendingWalletDelta += payable;
                    s_Market.QueueCitizenOptionPayout(payable);
                    book.TotalPayoutOut += payable;
                }

                target.Contracts -= lots;
                if (target.Contracts <= 0)
                {
                    book.Positions.Remove(target);
                }

                s_Revision += 1;
                ModDiagnostics.Info(string.Format(
                    "Option closed: {0} {1} K={2:0.##} x{3} bid={4:0.####} proceeds={5:0.00} left={6}",
                    target.Symbol, target.IsCall ? "CALL" : "PUT", target.Strike, lots, bid, proceeds,
                    target.Contracts > 0 ? target.Contracts : 0));

                string closedMessage = string.Format(
                    "平仓 {0} {1} 张 {2}（买回价 {3:0.###}，收回 {4:0.00} 元）。",
                    target.Symbol, lots, target.IsCall ? "认购" : "认沽", bid, proceeds);
                s_StatusMessage = closedMessage;
                s_Revision += 1;
                return closedMessage;
            }
        }

        /// <summary>界面行内用：按做市方买回价平掉**全部**在手张数能收回的现金；0 表示当前不可平。</summary>
        private static double OptionCloseValueLocked(OptionPositionStateData position, MarketAsset asset, int day)
        {
            if (position == null || asset == null)
            {
                return 0d;
            }

            int remaining = OptionRules.RemainingDays(position.OpenedDay, day);
            if (remaining <= 0)
            {
                return 0d;
            }

            double annualVol = OptionRules.AnnualVolatilityFromDaily(asset.Volatility);
            double bid = OptionRules.BidPrice(position.IsCall, asset.Price, position.Strike, annualVol, remaining);
            return Math.Round(bid * position.Contracts * OptionRules.kContractMultiplier, 2);
        }

        /// <summary>
        /// 到期现金交割（日结调用）：到期的仓位按标的现价结算，钱从市民（做市方）池赔给玩家。
        /// 市民池现金不足时按余额封顶（诚实降级，缺口记日志 + 累计到 TotalShortfall），不让桶变负。
        /// </summary>
        private static void SettleOptions(int dayIndex)
        {
            OptionStateData state = EnsureOptionsLocked();
            if (state.Positions.Count == 0)
            {
                return;
            }

            for (int i = state.Positions.Count - 1; i >= 0; i--)
            {
                OptionPositionStateData position = state.Positions[i];
                if (position == null)
                {
                    state.Positions.RemoveAt(i);
                    continue;
                }

                if (!OptionRules.IsExpired(position.OpenedDay, dayIndex))
                {
                    continue;
                }

                state.Positions.RemoveAt(i);

                MarketAsset asset = s_Market.FindAsset(position.AssetId);
                if (asset == null)
                {
                    ModDiagnostics.Info("Option expired but asset missing: " + position.AssetId);
                    continue;
                }

                double payoff = OptionRules.Payoff(position.IsCall, asset.Price, position.Strike, position.Contracts);
                double payable = payoff;
                double citizenCash = s_Market.CitizenCashTotal;
                if (payable > citizenCash)
                {
                    payable = citizenCash > 0d ? citizenCash : 0d;
                    state.TotalShortfall += payoff - payable;
                    ModDiagnostics.Info(string.Format(
                        "Option payoff capped: want={0:0.00} paid={1:0.00} shortfall={2:0.00} citizenCash={3:0.00}",
                        payoff, payable, payoff - payable, citizenCash));
                }

                if (payable > 0d)
                {
                    s_PendingWalletDelta += payable;
                    s_Market.QueueCitizenOptionPayout(payable);
                    state.TotalPayoutOut += payable;
                }

                s_Revision += 1;
                ModDiagnostics.Info(string.Format(
                    "Option settled: {0} {1} K={2:0.##} x{3} spot={4:0.####} payoff={5:0.00} premium={6:0.00} pnl={7:0.00}",
                    position.Symbol, position.IsCall ? "CALL" : "PUT", position.Strike, position.Contracts,
                    asset.Price, payoff, position.PremiumPaid, payable - position.PremiumPaid));
            }
        }

        /// <summary>快照用：期权链报价（能买什么）。每只标的 5 档 × 2 方向，最多 6 只标的。</summary>
        private static List<OptionChainRow> ReadOptionChainLocked()
        {
            List<OptionChainRow> rows = new List<OptionChainRow>();
            OptionStateData book = EnsureOptionsLocked();
            double cash = s_Trading.Account.Cash;
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                if (rows.Count >= OptionRules.kOptionChainMaxUnderlyings * OptionRules.kStrikeRatios.Length * 2)
                {
                    break;
                }

                MarketAsset asset = s_Market.Assets[i];
                if (!IsCapitalActionEligible(asset))
                {
                    continue;
                }

                double annualVol = OptionRules.AnnualVolatilityFromDaily(asset.Volatility);
                for (int index = 0; index < OptionRules.kStrikeRatios.Length; index++)
                {
                    double strike = OptionRules.StrikeAt(asset.Price, index);
                    for (int side = 0; side < 2; side++)
                    {
                        bool isCall = side == 0;
                        OptionChainRow row = new OptionChainRow();
                        row.UnderlyingId = asset.Id;
                        row.UnderlyingSymbol = asset.Symbol;
                        row.UnderlyingPrice = asset.Price;
                        row.IsCall = isCall;
                        row.StrikeIndex = index;
                        row.Strike = strike;
                        row.RemainingDays = OptionRules.kBaseExpiryDays;
                        row.AnnualVolatility = annualVol;
                        row.MidPrice = OptionRules.MidPrice(isCall, asset.Price, strike, annualVol, OptionRules.kBaseExpiryDays);
                        row.AskPrice = OptionRules.AskPrice(isCall, asset.Price, strike, annualVol, OptionRules.kBaseExpiryDays);
                        row.BidPrice = OptionRules.BidPrice(isCall, asset.Price, strike, annualVol, OptionRules.kBaseExpiryDays);
                        row.Intrinsic = OptionRules.Intrinsic(isCall, asset.Price, strike);
                        row.InTheMoney = row.Intrinsic > 0d;

                        int held = 0;
                        for (int p = 0; p < book.Positions.Count; p++)
                        {
                            OptionPositionStateData pos = book.Positions[p];
                            if (pos != null
                                && string.Equals(pos.AssetId, asset.Id, StringComparison.OrdinalIgnoreCase)
                                && pos.IsCall == isCall
                                && Math.Abs(pos.Strike - strike) < 0.005d)
                            {
                                held += pos.Contracts;
                            }
                        }

                        row.ContractsHeld = held;
                        int affordable = OptionRules.AffordableContracts(cash, row.AskPrice);
                        int room = OptionRules.kMaxContractsPerAsset - held;
                        if (room < 0)
                        {
                            room = 0;
                        }

                        row.MaxContracts = affordable < room ? affordable : room;
                        rows.Add(row);
                    }
                }
            }

            return rows;
        }

        /// <summary>快照用：把在手期权换成一行行只读视图（含盯市重估）。</summary>
        private static List<OptionRow> ReadOptionRowsLocked()
        {
            OptionStateData state = EnsureOptionsLocked();
            List<OptionRow> rows = new List<OptionRow>(state.Positions.Count);
            int day = s_Market.DayIndex;
            for (int i = 0; i < state.Positions.Count; i++)
            {
                OptionPositionStateData p = state.Positions[i];
                if (p == null)
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(p.AssetId);
                if (asset == null)
                {
                    continue;
                }

                double annualVol = OptionRules.AnnualVolatilityFromDaily(asset.Volatility);
                int remaining = OptionRules.RemainingDays(p.OpenedDay, day);
                OptionRow row = new OptionRow();
                row.AssetId = p.AssetId;
                row.Symbol = p.Symbol;
                row.IsCall = p.IsCall;
                row.Strike = p.Strike;
                row.Contracts = p.Contracts;
                row.OpenedDay = p.OpenedDay;
                row.ExpiryDay = OptionRules.ExpiryDay(p.OpenedDay);
                row.RemainingDays = remaining;
                row.PremiumPaid = p.PremiumPaid;
                row.MarkValue = OptionRules.MidPrice(p.IsCall, asset.Price, p.Strike, annualVol, remaining)
                    * p.Contracts * OptionRules.kContractMultiplier;
                row.Pnl = row.MarkValue - p.PremiumPaid;
                row.Intrinsic = OptionRules.Intrinsic(p.IsCall, asset.Price, p.Strike);
                row.BidPrice = OptionRules.BidPrice(p.IsCall, asset.Price, p.Strike, annualVol, remaining);
                row.CloseValue = OptionCloseValueLocked(p, asset, day);
                row.CanClose = row.CloseValue > 0d;
                rows.Add(row);
            }

            return rows;
        }

        /// <summary>审计口径：累计权利金收入 / 累计赔付 / 因市民池不足而欠下的缺口。</summary>
        public static void ReadOptionTotals(out double premiumIn, out double payoutOut, out double shortfall)
        {
            lock (s_Lock)
            {
                OptionStateData state = EnsureOptionsLocked();
                premiumIn = state.TotalPremiumIn;
                payoutOut = state.TotalPayoutOut;
                shortfall = state.TotalShortfall;
            }
        }

        /// <summary>界面用：当前在手期权（防御性副本，调用方不得长期持有）。</summary>
        public static List<OptionPositionStateData> ReadOptionPositions()
        {
            lock (s_Lock)
            {
                OptionStateData state = EnsureOptionsLocked();
                List<OptionPositionStateData> copy = new List<OptionPositionStateData>(state.Positions.Count);
                for (int i = 0; i < state.Positions.Count; i++)
                {
                    if (state.Positions[i] != null)
                    {
                        copy.Add(state.Positions[i]);
                    }
                }

                return copy;
            }
        }

        /// <summary>当前在手期权的盯市价值合计（按今日现价、剩余天数重新定价）。</summary>
        public static double OptionsMarkValue()
        {
            lock (s_Lock)
            {
                OptionStateData state = EnsureOptionsLocked();
                int day = s_Market.DayIndex;
                double total = 0d;
                for (int i = 0; i < state.Positions.Count; i++)
                {
                    OptionPositionStateData p = state.Positions[i];
                    if (p == null)
                    {
                        continue;
                    }

                    MarketAsset asset = s_Market.FindAsset(p.AssetId);
                    if (asset == null)
                    {
                        continue;
                    }

                    double annualVol = OptionRules.AnnualVolatilityFromDaily(asset.Volatility);
                    int remaining = OptionRules.RemainingDays(p.OpenedDay, day);
                    total += OptionRules.MidPrice(p.IsCall, asset.Price, p.Strike, annualVol, remaining)
                        * p.Contracts * OptionRules.kContractMultiplier;
                }

                return total;
            }
        }

        private static OptionStateData ExportOptionsLocked()
        {
            return EnsureOptionsLocked();
        }

        /// <summary>读档恢复期权持仓：旧档没有该字段 ⇒ 空状态；坏行（空 id / 张数≤0）逐条丢掉。</summary>
        private static void ImportOptionsLocked(OptionStateData state)
        {
            s_OptionBook = new OptionStateData();
            if (state == null)
            {
                return;
            }

            state.EnsureInitialized();
            s_OptionBook.TotalPremiumIn = state.TotalPremiumIn > 0d ? state.TotalPremiumIn : 0d;
            s_OptionBook.TotalPayoutOut = state.TotalPayoutOut > 0d ? state.TotalPayoutOut : 0d;
            s_OptionBook.TotalShortfall = state.TotalShortfall > 0d ? state.TotalShortfall : 0d;
            for (int i = 0; i < state.Positions.Count; i++)
            {
                OptionPositionStateData position = state.Positions[i];
                if (position == null || string.IsNullOrEmpty(position.AssetId) || position.Contracts <= 0 || !(position.Strike > 0d))
                {
                    continue;
                }

                s_OptionBook.Positions.Add(position);
            }
        }

        private static DividendStateData ExportDividendsLocked()
        {
            if (s_Dividends == null)
            {
                s_Dividends = new DividendStateData();
            }

            s_Dividends.EnsureInitialized();

            while (s_Dividends.Records.Count > DividendRules.kMaxRecords)
            {
                s_Dividends.Records.RemoveAt(0);
            }

            return s_Dividends;
        }

        /// <summary>
        /// 读档恢复分红状态：旧档没有这个字段 ⇒ null ⇒ 空状态（不抛异常、不编造记录）；
        /// 坏数据（null 记录 / 空 id / 非正股息）逐条丢掉。
        /// </summary>
        private static void ImportDividendsLocked(DividendStateData state)
        {
            s_Dividends = new DividendStateData();
            if (state == null)
            {
                return;
            }

            state.EnsureInitialized();
            s_Dividends.Assets = state.Assets;

            for (int i = 0; i < state.Records.Count; i++)
            {
                DividendRecord record = state.Records[i];
                if (record == null || string.IsNullOrEmpty(record.AssetId))
                {
                    continue;
                }

                if (!(record.DividendPerShare > 0d))
                {
                    continue;
                }

                s_Dividends.Records.Add(record);
            }

            while (s_Dividends.Records.Count > DividendRules.kMaxRecords)
            {
                s_Dividends.Records.RemoveAt(0);
            }

            for (int i = 0; i < s_Dividends.Assets.Count; i++)
            {
                if (s_Dividends.Assets[i] == null)
                {
                    s_Dividends.Assets.RemoveAt(i);
                    i--;
                }
            }
        }        /// <summary>
        /// **诊断 / 单测入口**：在当前游戏日对指定标的落地一次股本事件，**全部频率闸门照常生效**
        ///（同股 20 游戏日 / 全市场每日 1 次 / 每 12 游戏日 3 次）。
        ///
        /// ⚠️ 界面**不绑定任何按钮**（玩家要求"系统随机触发、不要操作按钮"）；
        /// 它只给单测 / 诊断用，语义与日结里的系统触发完全相同（同一个 <see cref="ApplyCapitalActionLocked"/>）。
        /// 玩家侧的入口是 <see cref="RequestCapitalAction"/>（多了持仓立场门槛，闸门相同）。
        /// </summary>
        public static bool TryTriggerCapitalAction(string assetId, int kind, out string error)
        {
            lock (s_Lock)
            {
                error = string.Empty;
                if (kind != CapitalActionKind.Offering && kind != CapitalActionKind.Buyback)
                {
                    error = "Unknown capital action kind: " + kind.ToString();
                    return false;
                }

                if (s_CapitalActions == null)
                {
                    s_CapitalActions = new CapitalActionStateData();
                }

                s_CapitalActions.EnsureInitialized();

                MarketAsset asset = s_Market.FindAsset(assetId);
                if (!IsCapitalActionEligible(asset))
                {
                    error = "Capital actions apply to tradable stocks with a known share count only";
                    return false;
                }

                int day = s_Market.DayIndex;
                if (!CapitalActionRules.PassesPerDayGate(s_CapitalActions.LastMarketActionDay, day))
                {
                    error = "Already triggered once on game day " + day.ToString()
                        + " (at most " + CapitalActionRules.MaxActionsPerDay.ToString()
                        + " capital action per game day)";
                    return false;
                }

                if (!CapitalActionRules.PassesYearGate(s_CapitalActions.RecentActionDays, day))
                {
                    error = "Already " + CapitalActionRules.MaxActionsPerYear.ToString()
                        + " capital actions within " + CapitalActionRules.GameDaysPerYear.ToString()
                        + " game days";
                    return false;
                }

                CapitalActionAssetStateData entry = s_CapitalActions.EnsureAsset(asset.Id, asset.Symbol);
                if (!CapitalActionRules.PassesPerAssetGate(entry.LastActionDay, day))
                {
                    int next = entry.LastActionDay + CapitalActionRules.MinDaysBetweenActions;
                    error = "Same instrument needs " + CapitalActionRules.MinDaysBetweenActions.ToString()
                        + " game days between capital actions (last day "
                        + entry.LastActionDay.ToString() + ", next allowed day " + next.ToString() + ")";
                    return false;
                }

                CapitalActionPlan plan = BuildCapitalActionPlan(asset, kind, day);
                if (plan == null)
                {
                    error = "Capital action plan collapsed to zero (fraction out of range or capped by free float)";
                    return false;
                }

                string notice;
                if (!ApplyCapitalActionLocked(day, asset, plan, out notice))
                {
                    error = "Capital action could not be applied";
                    return false;
                }

                error = notice;
                return true;
            }
        }

        /// <summary>导出股本事件状态（随存档往返）。</summary>
        private static CapitalActionStateData ExportCapitalActionsLocked()
        {
            if (s_CapitalActions == null)
            {
                s_CapitalActions = new CapitalActionStateData();
            }

            s_CapitalActions.EnsureInitialized();
            return s_CapitalActions;
        }

        /// <summary>
        /// 导出**政策变更史**（玩法建议书第一批 ②）：政策评估卡片的所有数字都从它现算，
        /// 不存盘 ⇒ 一读档卡片就空 ⇒ 「调完政策等几十天再看效果」这个用法直接失效。
        /// </summary>
        private static List<PolicyImpactRecord> ExportPolicyChangesLocked()
        {
            List<PolicyImpactRecord> copy = new List<PolicyImpactRecord>(s_PolicyChanges.Count);
            for (int i = 0; i < s_PolicyChanges.Count; i++)
            {
                PolicyImpactRecord record = s_PolicyChanges[i];
                if (record == null)
                {
                    continue;
                }

                PolicyImpactRecord clone = new PolicyImpactRecord();
                clone.Key = record.Key ?? string.Empty;
                clone.Label = record.Label ?? string.Empty;
                clone.ValueText = record.ValueText ?? string.Empty;
                clone.DayIndex = record.DayIndex;
                copy.Add(clone);
            }

            while (copy.Count > PolicyImpactRules.kMaxRecords)
            {
                copy.RemoveAt(0);
            }

            return copy;
        }

        /// <summary>
        /// 读档恢复政策变更史：旧档没有这个字段 ⇒ <c>null</c> ⇒ 空列表（不抛异常、不编造记录）；
        /// 存档被手改坏（超长 / 空条目 / key 为空）⇒ 逐条丢掉坏数据，剩下的照收。
        /// </summary>
        private static void ImportPolicyChangesLocked(List<PolicyImpactRecord> state)
        {
            s_PolicyChanges.Clear();
            if (state == null)
            {
                return;
            }

            for (int i = 0; i < state.Count; i++)
            {
                PolicyImpactRecord record = state[i];
                if (record == null || string.IsNullOrEmpty(record.Key))
                {
                    continue;
                }

                s_PolicyChanges.Add(record);
            }

            while (s_PolicyChanges.Count > PolicyImpactRules.kMaxRecords)
            {
                s_PolicyChanges.RemoveAt(0);
            }
        }

        /// <summary>
        /// 读档恢复股本事件状态（旧档缺失 ⇒ 空状态；不抛异常）。
        /// ⚠️ 必须排在 <c>s_Market.ImportState</c> **之后**：要把公告镜像回标的字段。
        /// </summary>
        private static void ImportCapitalActionsLocked(CapitalActionStateData state)
        {
            s_CapitalActions = state ?? new CapitalActionStateData();
            s_CapitalActions.EnsureInitialized();

            // 把"最近一条公告"镜像回标的字段（界面读的是标的字段，权威记录在 Records 里）。
            for (int i = 0; i < s_CapitalActions.Assets.Count; i++)
            {
                CapitalActionAssetStateData entry = s_CapitalActions.Assets[i];
                if (entry == null || string.IsNullOrEmpty(entry.AssetId))
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(entry.AssetId);
                if (asset == null)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(entry.LastNotice))
                {
                    asset.CapitalActionNotice = entry.LastNotice;
                }
            }
        }

        /// <summary>换城 / 重开存档：股本事件状态属于"这一座城市"，全部归零。</summary>
        private static void ResetCapitalActions()
        {
            s_CapitalActions = new CapitalActionStateData();
        }

        public static bool PlaceOrder(
            OrderRequest request,
            double maxLeverage,
            out double walletDelta,
            out string error)
        {
            walletDelta = 0d;
            lock (s_Lock)
            {
                error = string.Empty;
                if (s_Paused)
                {
                    // 口径（产品裁决）：暂停只禁止**开新仓**，平仓仍放行 —— 必须给玩家离场通道。
                    // 文案必须写清楚，否则玩家会以为整个面板都不能操作（"点了没反应"的观感）。
                    error = "Market is paused: opening new positions is disabled, closing is still allowed";
                    ModDiagnostics.Info("Order rejected: market is paused (closing is still allowed)");
                    return false;
                }

                // ---- 监管闸门 0：全市场熔断（优先级高于个股停牌）----
                bool halted;
                RejectIfHalted("Order", out halted, out error);
                if (halted)
                {
                    return false;
                }

                // 口径变更（v0.5.5 玩家要求）：**建筑不再是交易的前置条件**。
                // 旧实现在这里用 `s_Metrics.OfficeBuildingCount <= 0` 拒单
                //（"Build at least one financial office to operate the exchange"），
                // 使"没建金融办公楼/交易中心"的城市整个面板变成只读。
                // 现在：没有建筑照常可下单、可平仓；建筑的价值改为**纯增益**
                // （交易中心的手续费折扣 / 市银行授信加成见 ExchangeBuilding 子项目，
                //  办公楼的办公税收入驱动税率加成见 SettleExchangeDaily）。
                // 因此这里**不再**读取 OfficeBuildingCount —— 不许把建筑门槛加回来。

                MarketAsset asset = s_Market.FindAsset(request == null ? null : request.AssetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    ModDiagnostics.Info("Order rejected: unknown asset id=" + (request == null ? "<null>" : request.AssetId));
                    return false;
                }

                // ---- 监管闸门 1：个股停牌期间拒绝**开新仓** ----
                // 停牌 = 不能定价 ⇒ 不能开新仓（含"异动停牌核查"）。
                // 平仓走 ClosePosition，那里对"异动停牌核查"刻意放行（减风险动作永远放行）。
                if (asset.Suspended)
                {
                    error = "Asset is suspended: " + (asset.SuspendReason ?? string.Empty);
                    ModDiagnostics.Info("Order rejected: " + asset.Id + " is suspended");
                    return false;
                }

                // ---- 闸门 1b：已并购退市的标的不再接受**新开仓**（契约 §二十四 v3.2）----
                // 退市后股本恒为 0、市值恒为 0：允许继续交易等于让玩家买入一家不存在的公司，
                // 且报价/市值/深度三处口径全部失真。**平仓仍放行**（走 ClosePosition），
                // 否则玩家在退市标的上已有的持仓会被永久锁死。
                if (asset.Delisted)
                {
                    error = "该标的已退市（被并购），不能再开新仓";
                    ModDiagnostics.Info("Order rejected: " + asset.Id + " is delisted");
                    return false;
                }

                // ---- 闸门 1c：退市整理期只许卖不许买（参照上交所/深交所规则）----
                // 真实规则：进入退市整理期的股票可以继续交易、但**只能卖出**（风险警示板的特有安排）。
                // 实现上这里只拦**新开仓**：平仓走 ClosePosition（那里刻意没有本品闸门），
                // 否则玩家在整理期的持仓会被永久锁死，违背"给玩家离场通道"的既有产品口径。
                if (RiskWarningRules.BlocksOpening(asset.RiskState))
                {
                    error = "该标的处于退市整理期（第 " + (asset.DelistingDayIndex + 1).ToString()
                        + " 个交易日），只能卖出、不能开新仓";
                    ModDiagnostics.Info("Order rejected: " + asset.Id + " is in the delisting period");
                    return false;
                }

                // ---- 监管闸门 2：交易时段（契约 §八；独立一层，与熔断/停牌/涨跌停叠加）----
                // 非时段内拒绝**新开仓与新平仓**。爆仓强制平仓不走本方法
                //（见 TradingEngine 的 FillAction.Liquidation 路径），因此休市期间仍放行。
                if (RejectIfOutsideTradingHours("Order", out error, IsFuturesAsset(asset)))
                {
                    return false;
                }

                // ---- 监管闸门 2b：集合竞价窗口（设计 §一：09:15–09:30 只接受挂单，不成交）----
                // 与时段闸门同理，是**独立一层**：过了时段闸门还要过竞价窗口闸门。
                if (RejectIfAuctionWindow("Order", out error))
                {
                    return false;
                }

                // ---- 监管闸门 3：涨跌停 ⇒ **封单排队**（SEALED-ORDER-DESIGN.md §三 ① / ②、§五 ①）----
                // 口径修正（本次交付）：旧实现"涨停拒买、跌停拒卖"，但真实 A 股是
                // **涨停时买单照下、只是排不上队**（这部分量就是封单）。因此这里不再拒单，
                // 而是把单子转成封单队列条目：不成交、资金冻结、返回"已挂单，当前排队 X 股"。
                // 另一方向仍按原行为**立即成交**（断言②：涨停卖出可成交）。
                if (request.Quantity <= 0)
                {
                    error = "Quantity must be positive";
                    return false;
                }

                // ---- 监管闸门 3：**下单单位（手）**（真实 A 股：1 手 = 100 股）----
                // 规则与文案的唯一来源是 BoardAccessRules（板块判定**只看 Board 枚举**，
                // 绝不拿价格涨跌停百分比反推板块 —— 默认幅度可被监管改写，20% 不是成长板的身份证）：
                //   · 买入必须整手（100 股的整数倍）；主板 / ST 最低 1 手，成长板最低 2 手（200 股）；
                //   · 卖出 / 平仓 / 减仓（含开空）**允许零股** —— 真实 A 股如此，锁死卖出通道是产品事故；
                //   · 期货不受手数限制（不是股份）。
                // 位置刻意在「总股本硬约束」**之前**：手数不合法时先报手数原因，
                // 否则玩家会看到"超出可买数量"而误以为是股本不够（两件事必须分清）。
                string lotError;
                if (BoardAccessRules.TryRejectBuy(asset, request.Side, request.Quantity, out lotError))
                {
                    error = lotError;
                    ModDiagnostics.Info("Order rejected: lot size asset=" + asset.Id
                        + " qty=" + request.Quantity.ToString()
                        + " board=" + BoardAccessRules.BoardCode(asset.Board)
                        + " reason=" + lotError);
                    return false;
                }

                // ---- 监管闸门 3a：**总股本硬约束**（买单不得超过可买量）----
                // 事故（玩家实测）：总股本过去只是个显示数字，没有任何地方拿它拦订单 ⇒
                // 玩家持仓可以超过总股本，自由流通股本 / 限售股算得再准也没有约束力（限售股形同虚设）。
                //
                // 可买量 = max(0, 总股本 − 限售股 − 市民持仓 − 玩家多头持仓)，
                // 玩家与市民**共享同一个池子**（总股本只有那么多，谁买了就占掉谁的可买量）。
                // 唯一算式见 ShareSupplyRules，本处只做"拒单"这一件事，不夹取玩家数量。
                //
                // 位置刻意在**封单分支之前**：涨停封单也是"想买"，不能因为本拍还没成交就绕开股本上限。
                // 卖单 / 平仓（OrderSide.Short 开空、ClosePosition）与期货一律放行 —— 见规则类注释。
                if (ShareSupplyRules.IsBuySide(request.Side))
                {
                    int availableShares;
                    string supplyError;
                    if (ShareSupplyRules.TryRejectBuy(
                        asset,
                        // 已占用 = 玩家多头 + 城市托底基金真实持仓（同一份共享池，不许超卖）。
                        PlayerHeldSharesOf(asset.Id),
                        request.Quantity,
                        out availableShares,
                        out supplyError))
                    {
                        error = supplyError;
                        ModDiagnostics.Info("Order rejected: share supply exceeded asset=" + asset.Id
                            + " requested=" + request.Quantity
                            + " available=" + availableShares);
                        return false;
                    }
                }

                // 限价计算与行情引擎夹价共用 MarketAsset 上的同一套方法，
                // 保证「显示给你的涨跌停价」与「实际拒单依据」永远一致。
                // 契约 §三十三：这里读「当前生效幅度」——自由市场模式 ⇒ 0 ⇒ 涨跌停闸门自动失效。
                double activePriceLimit = ActivePriceLimit;
                if (activePriceLimit > 0d
                    && ((request.Side == OrderSide.Long && asset.IsLimitUp(activePriceLimit))
                        || (request.Side == OrderSide.Short && asset.IsLimitDown(activePriceLimit))))
                {
                    // ===== 期货**不进封单队列**（第二轮审计 P1 #10：封单只对股票）=====
                    // 市民侧的封单生成早已跳过期货（GenerateCitizenSealedOrders 里的
                    // `Kind != Stock ⇒ continue`），但玩家这条入口没有过滤 ⇒ 期货板上挂单会
                    // 进"按股统计"的封单队列、把保证金冻到过期。期货的真实处置是**板上不成交**：
                    // ±30% 是硬边界，价格不能越过它，所以这里直接拒（不是转成封单，也不是放行
                    // 到普通市价成交 —— 后者的成交价 BestAsk = Price×(1+点差/2) 会**高过**涨停价，
                    // 等于用一个不受限的价突破 ±30%）。
                    if (asset.Kind != AssetKind.Stock)
                    {
                        error = "期货不参与涨跌停封单（幅度恒 ±30%，板上不接受新开仓）";
                        ModDiagnostics.Info("Order rejected: futures at the price limit asset=" + asset.Id
                            + " side=" + request.Side);
                        return false;
                    }

                    // 杠杆上限先按监管口径夹取，再入队（与正常下单完全同一口径）。
                    double sealedCap = LeverageCapFor(asset);
                    if (request.Leverage > sealedCap)
                    {
                        request.Leverage = sealedCap;
                    }

                    // 封单**不成交** ⇒ 钱包 delta 恒为 0（钱没离手，只是被冻结在可用保证金里）。
                    walletDelta = 0d;
                    SealedSide sealedSide = request.Side == OrderSide.Long ? SealedSide.Buy : SealedSide.Sell;
                    return PlacePlayerSealedOrder(asset, request, sealedSide, maxLeverage, out error);
                }

                // ---- 监管闸门 3：杠杆上限（按上限夹取，选择见 README）----
                // 只把**监管上限**作为夹取依据：玩家请求的杠杆高于监管上限时按上限成交，
                // 而不是直接拒单。模组设置里的硬上限仍然照旧拒绝（由下单引擎校验）。
                double requestedLeverage = request.Leverage;
                double orderCap = LeverageCapFor(asset);
                if (requestedLeverage > orderCap)
                {
                    request.Leverage = orderCap;
                }

                // 下单前的价格快照：被拒时精确回滚，保证"被拒订单不影响行情"。
                double priceBefore = asset.Price;
                double fairValueBefore = asset.FairValue;
                double impactOffsetBefore = asset.ImpactOffset;

                // 大额订单**先推动行情，再以被推动后的价格成交**，因此成交价本身包含滑点。
                // 顺序很关键：若改成成交后再推价，"买入推高、再按推高后的价格卖出"
                // 就会变成无风险套利（买卖两侧不对称）。
                double quote = request.Side == OrderSide.Long ? asset.BestAsk : asset.BestBid;
                double impactNotional = quote * Math.Max(1, request.Quantity) * asset.Multiplier;
                s_Market.ApplyOrderImpact(
                    asset,
                    request.Side == OrderSide.Long ? impactNotional : -impactNotional);

                bool placed = s_Trading.PlaceMarketOrder(
                    request,
                    asset,
                    maxLeverage,
                    s_Market.TickIndex,
                    s_Market.DayIndex,
                    s_Options.Fees,
                    s_StampDutyPercent,
                    out walletDelta,
                    out error);

                if (placed)
                {
                    s_StatusMessage = request.Side == OrderSide.Long
                        ? asset.Symbol + " long position opened"
                        : asset.Symbol + " short position opened";
                    // 契约 §二十一 v2.9：玩家**真实成交**名义额入账（龙虎榜「你的席位」数据源）。
                    // 主仓与期货走的是同一条 PlaceOrder 通道，靠 asset.Multiplier 区分，
                    // 因此这一处接线同时覆盖两条路径 ✓
                    NotePlayerTradeNotional(impactNotional);
                    // 契约 §十二 v2.20 ②：玩家**实际成交** ⇒ 市民同向跟随（followersFlow）。
                    // 只放在成交成功分支里：被拒的单会走下面的回滚路径，**绝不触发跟随**
                    // （与「被拒订单不影响行情」的既有口径一致）。
                    s_Market.NotePlayerTrade(
                        asset,
                        request.Side == OrderSide.Long ? impactNotional : -impactNotional);
                    LogLastFill(asset, "open");
                    // 契约 §三十七 v1.0：本单**成交**⇒ 价格已被 ApplyOrderImpact 改写 ⇒ 指数当场同步，
                    // 否则快照会出现"报价已经被大单推高、指数一点没动"（实测 delta=0.000000 pts）✗。
                    // 放在"成交成功"分支而不是 ApplyOrderImpact 内部：被拒的单会在下面把价格回滚，
                    // 那时刷新反而会让指数按一个已经不存在的价格算一次。
                    s_Market.RefreshMarketIndex();
                    s_Revision += 1;
                }
                else
                {
                    // 被拒的订单不应影响行情：直接回滚到下单前的价格快照
                    // （比按倍率反向计算更精确，不会因为涨跌停夹取而残留误差）。
                    asset.Price = priceBefore;
                    asset.FairValue = fairValueBefore;
                    asset.ImpactOffset = impactOffsetBefore;
                    request.Leverage = requestedLeverage;

                    // 下单被拒时写日志，便于排查“按钮点不动”这类问题。
                    ModDiagnostics.Info(string.Format(
                        "Order rejected asset={0} side={1} qty={2} leverage={3} reason={4}",
                        asset.Id,
                        request.Side,
                        request.Quantity,
                        request.Leverage,
                        error));
                }

                return placed;
            }
        }

        public static bool ClosePosition(
            string positionId,
            int quantity,
            out double walletDelta,
            out string error)
        {
            walletDelta = 0d;
            lock (s_Lock)
            {
                error = string.Empty;
                Position match = null;
                for (int i = 0; i < s_Trading.Positions.Count; i++)
                {
                    if (string.Equals(s_Trading.Positions[i].Id, positionId, StringComparison.OrdinalIgnoreCase))
                    {
                        match = s_Trading.Positions[i];
                        break;
                    }
                }

                if (match == null)
                {
                    error = "Position not found";
                    return false;
                }

                MarketAsset asset = s_Market.FindAsset(match.AssetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                // 监管闸门 0：全市场熔断（优先级高于个股停牌）。
                bool halted;
                RejectIfHalted("Close", out halted, out error);
                if (halted)
                {
                    return false;
                }

                // 监管闸门 1：个股停牌期间拒绝平仓 —— **异动停牌核查是唯一例外**。
                // 产品口径（硬要求）：停牌核查期间"不可交易"指的是**不能开新仓**；
                // 平仓是减风险动作，永远放行（否则玩家持仓会被锁死一整天，等于惩罚玩家）。
                // 判定用 AbnormalHaltActive 而不是文本匹配原因：监管/上市公司那条线的停牌
                // 语义是"开仓与平仓都拒"，两套语义必须分开（见 MarketAsset.AbnormalHaltActive）。
                if (asset.Suspended && !asset.AbnormalHaltActive)
                {
                    error = "Asset is suspended: " + (asset.SuspendReason ?? string.Empty);
                    ModDiagnostics.Info("Close rejected: " + asset.Id + " is suspended");
                    return false;
                }

                if (asset.AbnormalHaltActive)
                {
                    ModDiagnostics.Info("Close allowed during abnormal-move review halt: " + asset.Id);
                }

                // 监管闸门 2：交易时段（非时段内拒绝新平仓请求）。
                if (RejectIfOutsideTradingHours("Close", out error, IsFuturesAsset(asset)))
                {
                    return false;
                }

                // 数量判定（与开仓同口径）：0 / 负数 / 超量一律拒绝。
                // 旧实现用 Math.Max(1, …) 把 0 与负数悄悄变成 1 手成交，把超量静默夹到持仓量，
                // 而下面的冲击仍按**请求量**计算 —— 玩家看到的成交与行情/钱包变化对不上。
                if (quantity <= 0)
                {
                    error = "Quantity must be positive";
                    ModDiagnostics.Info("Close rejected: quantity must be positive (got "
                        + quantity.ToString() + ")");
                    return false;
                }

                if (quantity > match.Quantity)
                {
                    error = "Quantity exceeds position (" + match.Quantity.ToString() + ")";
                    ModDiagnostics.Info("Close rejected: quantity " + quantity.ToString()
                        + " exceeds position " + match.Quantity.ToString());
                    return false;
                }

                // 防重复平仓（断言⑥）：已被**平仓竞价单 / 隔夜平仓单**冻结的那部分，
                // 不能再用普通平仓重复平一次，否则同一批股数会被平两遍
                // （保证金被释放两次、盈亏被结算两次）。
                int frozenClosable = ClosableQuantity(match);
                if (quantity > frozenClosable)
                {
                    error = "Quantity exceeds closable position (" + frozenClosable.ToString()
                        + ", " + (match.Quantity - frozenClosable).ToString()
                        + " frozen by close auction orders)";
                    ModDiagnostics.Info("Close rejected: quantity " + quantity.ToString()
                        + " exceeds closable " + frozenClosable.ToString()
                        + " position=" + match.Id);
                    return false;
                }

                // 注意：**平仓刻意不设涨跌停闸门**（与开仓的闸门 3 不同）。
                // 平仓是减风险动作，跌停时同样必须让玩家离场；开仓侧仍按方向拒绝（见 PlaceOrder）。
                // 该豁免属于产品口径，README 的「四层闸门」表已同步注明。
                double realizedBefore = s_Trading.Account.RealizedPnl;
                double priceBefore = asset.Price;
                double fairValueBefore = asset.FairValue;
                double impactOffsetBefore = asset.ImpactOffset;

                // 平仓也是主动成交：平多 = 卖出（压低行情），平空 = 买回（推高行情）。
                // 同样在成交前施加，使成交价包含滑点，避免"推价后按推高价卖出"的套利。
                // 冲击名义额按**实际成交数量**（已通过上面的校验）计算，避免超量请求放大冲击。
                double closeNotional = asset.Price * quantity * asset.Multiplier;
                double closeSigned = match.Side == PositionSide.Long ? -closeNotional : closeNotional;
                s_Market.ApplyOrderImpact(asset, closeSigned);

                bool closed = s_Trading.ClosePosition(
                    positionId,
                    quantity,
                    asset,
                    s_Market.TickIndex,
                    s_Market.DayIndex,
                    FillAction.Close,
                    s_Options.Fees,
                    s_StampDutyPercent,
                    // ⚠️ 异动停牌核查期间必须放行平仓（减风险动作）：把"忽略停牌"这一位
                    // 直接连到 AbnormalHaltActive ⇒ 交易引擎内部那道 Suspended 闸门也一并放行；
                    // 纯监管停牌时该值为 false，行为与改动前逐位一致。
                    asset.AbnormalHaltActive,
                    out walletDelta,
                    out error);

                if (closed)
                {
                    RecordInvestmentGains(s_Trading.Account.RealizedPnl - realizedBefore);
                    s_StatusMessage = (asset == null ? "Position" : asset.Symbol + " position") + " closed";
                    // 契约 §十二 v2.20 ②：平仓也是**主动成交** ⇒ 市民同向跟随。
                    // closeSigned 与上面 ApplyOrderImpact 用的是同一个带方向名义额
                    // （平多 = 卖出、平空 = 买回），因此方向天然正确。
                    s_Market.NotePlayerTrade(asset, closeSigned);
                    LogLastFill(asset, "close");
                    // 契约 §三十七 v1.0：平仓同样会推动价格 ⇒ 指数当场同步（与 PlaceOrder 同一口径）。
                    s_Market.RefreshMarketIndex();
                    s_Revision += 1;
                }
                else
                {
                    // 被拒的平仓同样不得影响行情：回滚到成交前快照。
                    asset.Price = priceBefore;
                    asset.FairValue = fairValueBefore;
                    asset.ImpactOffset = impactOffsetBefore;
                }

                return closed;
            }
        }

        public static bool CloseAll(out double walletDelta, out string error)
        {
            walletDelta = 0d;
            lock (s_Lock)
            {
                error = string.Empty;
                if (s_Trading.Positions.Count == 0)
                {
                    error = "No open positions";
                    return false;
                }

                // 监管闸门 0：全市场熔断。
                bool halted;
                RejectIfHalted("Close all", out halted, out error);
                if (halted)
                {
                    return false;
                }

                // 监管闸门 1：个股停牌期间拒绝整批平仓（**异动停牌核查**除外：减风险动作永远放行）。
                for (int i = 0; i < s_Trading.Positions.Count; i++)
                {
                    MarketAsset suspendedAsset = s_Market.FindAsset(s_Trading.Positions[i].AssetId);
                    if (suspendedAsset != null && suspendedAsset.Suspended && !suspendedAsset.AbnormalHaltActive)
                    {
                        error = "Asset is suspended: " + (suspendedAsset.SuspendReason ?? string.Empty);
                        ModDiagnostics.Info("Close all rejected: " + suspendedAsset.Id + " is suspended");
                        return false;
                    }
                }

                // 监管闸门 2：交易时段（非时段内拒绝整批平仓请求）。
            // 监管闸门 2：交易时段（非时段内拒绝整批平仓请求）。
            // Contract 29 v1.0: the batch may mix classes. Only when EVERY open position is a
            // futures contract do we allow the night session; otherwise the day-session rules apply
            // (conservative: a mixed basket is rejected at night rather than smuggling stocks in).
            bool allFutures = s_Trading.Positions.Count > 0;
            for (int i = 0; i < s_Trading.Positions.Count; i++)
            {
                MarketAsset positionAsset = s_Market.FindAsset(s_Trading.Positions[i].AssetId);
                if (!IsFuturesAsset(positionAsset))
                {
                    allFutures = false;
                    break;
                }
            }

            if (RejectIfOutsideTradingHours("Close all", out error, allFutures))
            {
                return false;
            }

                double realizedBefore = s_Trading.Account.RealizedPnl;

                // 一次性平掉全部持仓时，按各持仓的方向分别对其标的施加冲击：
                // 平多 = 卖出（压低行情），平空 = 买回（推高行情）。
                // 契约 §十二 v2.20 ②：这些带方向名义额同时要喂给「跟随玩家」的市民流
                // （唯一一次收集在这里，成交成功后才真正入账，被拒整批平仓不触发跟随）。
                List<MarketAsset> closeAssets = new List<MarketAsset>();
                List<double> closeSignedNotionals = new List<double>();
                for (int i = 0; i < s_Trading.Positions.Count; i++)
                {
                    Position position = s_Trading.Positions[i];
                    MarketAsset positionAsset = s_Market.FindAsset(position.AssetId);
                    if (positionAsset == null)
                    {
                        continue;
                    }

                    double notional = positionAsset.Price * Math.Max(1, position.Quantity) * position.Multiplier;
                    double signed = position.Side == PositionSide.Long ? -notional : notional;
                    closeAssets.Add(positionAsset);
                    closeSignedNotionals.Add(signed);
                    s_Market.ApplyOrderImpact(positionAsset, signed);
                }

                int positionsBefore = s_Trading.Positions.Count;
                walletDelta = s_Trading.CloseAll(
                    s_Market,
                    s_Market.TickIndex,
                    s_Market.DayIndex,
                    FillAction.Close,
                    s_Options.Fees,
                    s_StampDutyPercent);
                int positionsAfter = s_Trading.Positions.Count;
                RecordInvestmentGains(s_Trading.Account.RealizedPnl - realizedBefore);
                s_Revision += 1;

                // 逐笔失败（典型：持仓标的已不在行情表 / 被引擎跳过）不能被吞掉。
                // 旧实现无论是否真的全部平掉都返回 true 并显示 "All positions closed"，
                // 玩家会以为仓位已清空，实际仍有持仓与保证金占用（且该持仓在快照里不可见）。
                if (positionsAfter > 0)
                {
                    error = "Some positions could not be closed ("
                        + (positionsBefore - positionsAfter).ToString()
                        + "/" + positionsBefore.ToString() + " closed)";
                    s_StatusMessage = error;
                    ModDiagnostics.Info("Close all incomplete: " + error);
                    return false;
                }

                s_StatusMessage = "All positions closed";
                // 整批平仓**全部成交** ⇒ 才把市民跟随入账（部分失败/全拒时不触发）。
                for (int i = 0; i < closeAssets.Count; i++)
                {
                    s_Market.NotePlayerTrade(closeAssets[i], closeSignedNotionals[i]);
                }

                return true;
            }
        }

        public static void ResetAccount(double startingCapital)
        {
            lock (s_Lock)
            {
                s_Trading.Reset(Math.Max(1d, startingCapital), s_Market.TickIndex, s_Market.DayIndex);
                // 账户重置 ⇒ 冻结账本一起清零；此时若还把封单留在队列里，
                // 就会出现"钱没冻着、单子还在排队"的幽灵封单（成交时才突然扣钱）。
                CancelAllSealedOrders("trading account reset");
                s_PendingWalletDelta = 0d;
                s_StatusMessage = "Trading account reset";
                s_Revision += 1;
            }
        }

        /// <summary>由游戏层把当前模组设置写入领域层。</summary>
        public static void SetOptions(ExchangeOptions options)
        {
            if (options == null)
            {
                return;
            }

            lock (s_Lock)
            {
                s_Options = options;
            }
        }

        /// <summary>
        /// 市民交易手续费率的允许下限（%）。0 = 不向市民收费。
        /// </summary>
        public const double MinCitizenFeePercent = 0d;

        /// <summary>
        /// 市民交易手续费率的允许上限（%）。
        ///
        /// **单一来源**：领域层用它校验、界面文本框用它显示范围、C# 触发器不另写一份
        /// （触发器直接调 <see cref="TrySetCitizenFeePercent"/>，范围判断只在这里）。
        /// 与设置页滑条的 0 ~ 2 是同一个区间。
        /// </summary>
        public const double MaxCitizenFeePercent = 2d;

        /// <summary>
        /// 面板内**手动输入**市民交易手续费率（单位 %）的唯一领域写入口。
        ///
        /// 校验（任何一条不通过 ⇒ **拒绝且不改值**，返回 false）：
        ///   · NaN / ±Infinity（文本框被清空、"abc" 之类在 JS 侧解析后的兜底）
        ///   · 小于 <see cref="MinCitizenFeePercent"/> 或大于 <see cref="MaxCitizenFeePercent"/>
        ///
        /// 成功 ⇒ 写 <c>s_Options.CitizenFeePercent</c>、状态栏提示、<c>s_Revision += 1</c>。
        /// Revision 必须递增：界面只在 revision 变化时收到新快照，不递增则输入框里的
        /// 值不会回显，玩家会以为"点了确定没反应"。
        ///
        /// 玩家自己的下单手续费**不在这里**：它按玩家要求**固定为 0**
        /// （见 <see cref="TradeFeeOptions.ForPlayerSettings"/>），本方法改不动它。
        /// 印花税（<c>s_StampDutyPercent</c>）与过户费同样完全不经过这里。
        /// </summary>
        public static bool TrySetCitizenFeePercent(double percent)
        {
            if (double.IsNaN(percent) || double.IsInfinity(percent))
            {
                return false;
            }

            if (percent < MinCitizenFeePercent || percent > MaxCitizenFeePercent)
            {
                return false;
            }

            lock (s_Lock)
            {
                if (s_OptionBook == null)
                {
                    s_Options = new ExchangeOptions();
                }

                s_Options.CitizenFeePercent = percent;
                s_StatusMessage = "市民手续费率已保存：" + percent.ToString("0.00") + "%";
                s_Revision += 1;
            }

            // 诊断日志放在锁外（ModDiagnostics 自己不碰 ExchangeStore，但没必要占着锁写日志）。
            ModDiagnostics.Info("Citizen fee percent set by player: " + percent.ToString("0.####"));
            return true;
        }

        /// <summary>
        /// 市民交易手续费率（%）。「全民金融」附加模组通过反射读取该只读属性，
        /// 因此这里必须保持 public static 属性且名称稳定。
        /// </summary>
        public static double CitizenFeePercent
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Options.CitizenFeePercent;
                }
            }
        }

        // ============================================================
        // 金融监管执行能力
        //
        // 主模组只提供**执行**，规则由子项目「金融监管」决策后全量下发：
        //   涨跌停（SetPriceLimitPercent / SetAssetPriceLimitRatio）
        //   停牌与复牌（SuspendAsset / ResumeAsset）
        //   印花税（SetRegulatorStampDutyPercent）
        //   杠杆上限（SetRegulatorLeverageCap）
        //   本地公司上市（RegisterListedCompany）
        // 全部为 public static，方法名与签名属于**冻结契约**，不得改名。
        // ============================================================

        /// <summary>
        /// 停牌。成功返回 true；标的已停牌或不存在返回 false。
        /// 停牌期间一律拒绝开仓与平仓，错误文案为 "Asset is suspended: &lt;reason&gt;"。
        /// </summary>
        public static bool SuspendAsset(string assetId, string reason)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null || asset.Suspended)
                {
                    return false;
                }

                asset.Suspended = true;
                asset.SuspendReason = string.IsNullOrEmpty(reason) ? "unspecified" : reason;
                s_StatusMessage = asset.Symbol + " suspended: " + asset.SuspendReason;
                ModDiagnostics.Info(string.Format(
                    "Regulator suspended asset={0} reason={1}", asset.Id, asset.SuspendReason));
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>复牌。成功返回 true；标的未停牌或不存在返回 false。</summary>
        public static bool ResumeAsset(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null || !asset.Suspended)
                {
                    return false;
                }

                asset.Suspended = false;
                asset.SuspendReason = string.Empty;
                // 人工复牌的宽限期（玩家裁定）：本地上市标的把"复牌日"记下来，
                // 停牌计时器从今天重新起算 ⇒ 不会第二天又被自动停牌。
                if (asset.IsLocalListing)
                {
                    asset.ListedResumedDay = s_Market.DayIndex;
                }

                s_StatusMessage = asset.Symbol + " resumed trading";
                ModDiagnostics.Info("Regulator resumed asset=" + asset.Id);
                s_Revision += 1;
                return true;
            }
        }

        // ========================= 交易时段闸门（契约 §八）=========================
        //
        // 四层闸门的判定顺序（任一层拒绝即返回**该层**的原因文案）：
        //   0) 熔断（全市场）        → RejectIfHalted
        //   1) 停牌（单标的）        → asset.Suspended
        //   2) 交易时段（本次新增）  → RejectIfOutsideTradingHours
        //   3) 涨跌停（价格约束）    → asset.IsLimitUp / IsLimitDown
        //
        // **强平例外**：爆仓强制平仓走 TradingEngine 的 FillAction.Liquidation 路径，
        // **不经过**上述任何一层（与熔断/停牌的既有例外完全一致）——
        // 否则非交易时段一旦爆仓，风险敞口会被锁死到下一个交易日。

        /// <summary>交易时段设置（由游戏层从 Setting 推入；默认启用）。</summary>
        private static TradingSessionSettings s_TradingSessions = new TradingSessionSettings();

        /// <summary>当前游戏时钟（由游戏层每 tick 推入；默认"周一 00:00"，仅用于无时钟时的安全默认）。</summary>
        private static int s_ClockDayOfWeek = 1;

        /// <summary>当前时刻（一天内的分钟数）。</summary>
        private static int s_ClockMinutes;

        /// <summary>游戏层是否已推入过真实时钟（未推入时不施加时段限制，避免开局误拒单）。</summary>
        private static bool s_ClockReady;

        /// <summary>
        /// 当前时钟是否是**推算值**（游戏层拿不到 `GetCurrentDateTime()` 时的兜底）。
        ///
        /// 语义：**推算 ≠ 不可用**。推算时闸门照常生效（时段可判定），
        /// 但界面与日志必须如实标注"推算值"，绝不允许静默降级。
        /// </summary>
        private static bool s_ClockInferred;

        /// <summary>时钟来源描述（`TimeSystem.GetCurrentDateTime` / `TimeSystem.normalizedTime` / `last-known`）。</summary>
        private static string s_ClockSource = string.Empty;

        /// <summary>时钟**不可用**的原因（仅当 <see cref="s_ClockReady"/> 为 false 时有意义）。</summary>
        private static string s_ClockUnavailableReason = string.Empty;

        /// <summary>「时钟未就绪」warning 是否已打过（只打一次，避免刷屏）。</summary>
        private static bool s_ClockNotReadyWarned;

        /// <summary>「被设置关掉」是否已记录过（只记一次，恢复开启后重置）。</summary>
        private static bool s_DisabledLogged;

        /// <summary>
        /// 由游戏层推入**交易时段设置**（每 tick 一次，玩家改设置立即生效）。
        /// </summary>
        public static void SetTradingSessions(TradingSessionSettings sessions)
        {
            lock (s_Lock)
            {
                if (sessions == null)
                {
                    return;
                }

                // 每帧都会调用（设置页可能随时改）⇒ 先归一化到临时对象，与当前值相等就**直接返回**：
                // 省掉每帧一次 Clone 分配与后面的状态机比对（恒定开销里最没必要的一块）。
                TradingSessionSettings incoming = sessions.Clone();
                incoming.Normalize();
                if (s_TradingSessions != null && s_TradingSessions.SameAs(incoming))
                {
                    return;
                }

                TradingSessionSettings copy = incoming;
                s_TradingSessions = copy;

                // 契约 §三十三：「自由市场模式」随开关**立即生效**（关 ⇒ 四条规则生效；开 ⇒ 全部回到原行为）。
                bool wasFreeMarket = s_Market.FreeMarketMode;
                // 切回「按规则」时必须先把涨跌停基准重定基到现价，再让限制生效。
                // 否则无限制期间涨出来的价格会被 [昨收 ±10%] 追着夹回去 ——
                // 玩家报障「一按按规则，个股和大盘都打回原样」的根因就在这里（2026-11-04）。
                if (wasFreeMarket && s_TradingSessions != null && s_TradingSessions.Enabled)
                {
                    s_Market.RebasePriceLimitsToCurrentPrice();
                }

                PushFreeMarketMode();

                // 规则①「所有交易者 T+0」：**false→true 的跳变当场清零**三桶冻结与三个可卖日。
                // 不能只等下一个行情 tick —— 设置页改完到下一拍最长约 15 秒，玩家看到的是"冻结没变化"；
                // 再 bump 一次 revision，界面拿到的下一份快照就是清零后的值（不必等下一拍）。
                if (!wasFreeMarket && s_Market.FreeMarketMode)
                {
                    s_Market.ClearCitizenFreezes();
                }

                if (wasFreeMarket != s_Market.FreeMarketMode)
                {
                    // 第一原则（SEALED-ORDER-DESIGN §二）：进入自由市场模式（涨跌幅无限制）⇒
                    // 封单在切换瞬间全部撤销并归还冻结资金 / 持仓；封单合计随后恒为 0。
                    if (s_Market.FreeMarketMode)
                    {
                        CancelAllSealedOrders("free market mode has no daily price limit");
                        s_SealedLastMatchDay = -1;
                        s_SealedLastCitizenDay = -1;
                    }

                    s_Revision += 1;
                }
            }
        }

        // ========================= 「自由市场模式」（契约 §三十三）=========================
        //
        // 触发条件（唯一）：设置里**关闭交易时段限制** ⇒ `s_TradingSessions.Enabled == false`。
        // 该模式下四条规则同时生效：
        //   ① **T+0**：市民冻结份额每 tick 清零（落在 MarketEngine.DistributeCitizenHoldings）；
        //   ② **涨跌幅无限制**：生效幅度按 **0** 下发（0 = 不限制是既有口径，见 SetPriceLimitPercent）；
        //   ③ **不触发自动熔断**：自动下发路径在 ExchangeExtension 的 DispatchMarketHalt 提前返回，
        //      玩家**手动**调用 SetMarketHalted 不经过那条路径，仍然照常可用；
        //   ④ **利空冲击 ×2**：TriggerMarketEvent / TriggerCustomMarketEvent 里在归一化之前乘 2。
        // 恢复交易时段后四条规则**全部**回到原行为 —— 配置值 s_MarketPriceLimit 从不被本模式改写。

        /// <summary>
        /// 是否处于「自由市场模式」：**关闭交易时段限制**（`TradingSessionEnabled == false`）即进入。
        /// 只读回读，供附加模组的自动熔断路径与诊断/测试使用。
        /// </summary>
        public static bool FreeMarketMode
        {
            get
            {
                lock (s_Lock)
                {
                    return s_TradingSessions == null || !s_TradingSessions.Enabled;
                }
            }
        }

        /// <summary>
        /// 当前**生效**的涨跌停幅度（比例；**0 = 不限制**）。
        ///
        /// 这就是「涨跌停百分比参与价格归一（夹取）」的唯一来源：
        /// 自由市场模式 ⇒ **0**（不夹取）；其余情况 ⇒ 下发的 <see cref="s_MarketPriceLimit"/>。
        /// 下单价闸门与行情引擎的夹价都读它，因此"显示 / 拒单 / 夹价"三者永远一致。
        /// </summary>
        private static double ActivePriceLimit
        {
            get { return FreeMarketMode ? 0d : s_MarketPriceLimit; }
        }

        /// <summary>
        /// 把「自由市场模式」所需状态推进行情引擎（**每 tick 一次 + 设置变更时一次**）：
        /// * 涨跌停幅度按 <see cref="ActivePriceLimit"/> 下发（freeMarket ⇒ 0 ⇒ 引擎夹价退化为无约束）；
        /// * 置 T+0 标记（引擎据此每 tick 清零市民冻结）。
        /// </summary>
        private static void PushFreeMarketMode()
        {
            bool freeMarket = FreeMarketMode;
            s_Market.FreeMarketMode = freeMarket;
            s_Market.DefaultPriceLimit = freeMarket ? 0d : s_MarketPriceLimit;
        }

        /// <summary>
        /// 「交易时段限制」的一键切换**写入口**（设置页之外的第二入口）。
        ///
        /// 为什么用委托而不是直接写 `Setting`：领域层是**纯 C#**（单测只编译 `src\Domain`），
        /// 不能引用 `Setting`（`src\Settings`）。因此由**拥有设置的层**在启动时挂上
        /// <see cref="TradingSessionToggleHandler"/>，本入口只负责"调用 + 立即生效 + 报告结果"。
        ///
        /// 语义：
        /// <list type="bullet">
        /// <item><description>**唯一事实来源**始终是主模组的 `Setting.EnableTradingHours`
        /// —— 处理器写的就是它，因此面板与设置页**不可能不一致**；</description></item>
        /// <item><description>返回 true 表示已写入（并已 `ApplyAndSave` 持久化）；
        /// 返回 false 表示没有处理器（无人接管）——调用方据此隐藏/禁用按钮，**不会**显示错误态；</description></item>
        /// <item><description>处理器抛异常时同样返回 false，并只写一条诊断。</description></item>
        /// </list>
        /// 供**子项目**通过反射桥接调用（契约 §八 v1.1）。
        /// </summary>
        public static Func<bool, bool> TradingSessionToggleHandler;

        /// <summary>
        /// 一键切换「规定时段 ↔ 不限时段」（供附加模组 ExchangeExtension 的监管面板调用）。
        /// 返回是否真的写入成功。**强平例外不受影响**（切换只改闸门配置）。
        /// </summary>
        public static bool SetTradingHoursEnabled(bool enabled)
        {
            Func<bool, bool> handler = TradingSessionToggleHandler;
            if (handler == null)
            {
                ModDiagnostics.Info(
                    "Trading hours toggle requested but no handler is registered (settings layer missing)");
                return false;
            }

            try
            {
                bool applied = handler(enabled);
                if (applied)
                {
                    RecordPolicyChange("tradingHours", "交易时段", enabled ? "开启" : "关闭（自由市场）");
                }

                return applied;
            }
            catch (Exception exception)
            {
                ModDiagnostics.Info("Trading hours toggle failed: " + exception.Message);
                return false;
            }
        }

        /// ⚠️ **不要**用 `TimeSystem.GetTimeOfDay()` 当小时（它返回累计天数）；
        /// 调用方必须用 `GetCurrentDateTime()` 的 `Hour/Minute/DayOfWeek`，
        /// 或 `normalizedTime` 的换算值（见 <see cref="TradingSessionRules.FromNormalizedTime"/>）。
        /// </summary>
        public static void SetGameClock(int dayOfWeek, int minutes)
        {
            SetGameClock(dayOfWeek, minutes, false, "TimeSystem.GetCurrentDateTime");
        }

        /// <summary>
        /// 推入游戏时钟（**可带"推算值"标记**）。
        ///
        /// 契约 §八 v1.3（本次修复）：
        /// * **无条件、幂等**：任何一个入口（模拟拍 / 界面拍）每帧都可以调用；
        ///   `ResetAll` / `ImportState` 把状态清掉之后，下一拍立刻恢复（不再永久失效）。
        /// * **推算 ≠ 不可用**：<paramref name="inferred"/> 为 true 时闸门**照常生效**，
        ///   只是界面与日志必须写"推算值"（不允许因为拿不到时钟就让市场静默失效）。
        /// * 时刻/星期/就绪/推算**发生变化**时才 bump revision（界面靠它刷新状态条），
        ///   因此每帧重推不会造成无谓的快照重建。
        /// </summary>
        public static void SetGameClock(int dayOfWeek, int minutes, bool inferred, string source)
        {
            lock (s_Lock)
            {
                int safeDay = ((dayOfWeek % 7) + 7) % 7;
                int safeMinutes = TradingSessionRules.ClampMinutes(minutes);
                string safeSource = source == null ? string.Empty : source;

                bool changed = !s_ClockReady
                    || s_ClockInferred != inferred
                    || s_ClockDayOfWeek != safeDay
                    || s_ClockMinutes != safeMinutes
                    || !string.Equals(s_ClockSource, safeSource, StringComparison.Ordinal);

                s_ClockDayOfWeek = safeDay;
                s_ClockMinutes = safeMinutes;
                s_ClockReady = true;
                s_ClockInferred = inferred;
                s_ClockSource = safeSource;
                s_ClockUnavailableReason = string.Empty;
                // K 线时间戳的唯一来源：行情引擎按"游戏分钟"给每根蜡烛打时间，
                // 界面才能做 5/15/30/60 分钟与日/周的真实重采样（没有它只能数 tick 猜时间）。
                s_Market.SetMinuteOfDay(s_ClockMinutes);

                if (changed)
                {
                    s_Revision += 1;
                }
            }
        }

        /// <summary>
        /// 标记"时钟确实拿不到"（**必须写明原因**，界面直接显示，绝不静默）。
        ///
        /// 只有连推算都做不到时才会走到这里；此时闸门回到"零限制"（与既有口径一致），
        /// 但界面状态条会显示 `时钟不可用：&lt;原因&gt;`，不会只写"暂不生效"。
        /// </summary>
        public static void MarkClockUnavailable(string reason)
        {
            lock (s_Lock)
            {
                string safe = string.IsNullOrEmpty(reason) ? "未知原因" : reason;
                bool changed = s_ClockReady
                    || !string.Equals(s_ClockUnavailableReason, safe, StringComparison.Ordinal);
                s_ClockReady = false;
                s_ClockInferred = false;
                s_ClockSource = string.Empty;
                s_ClockUnavailableReason = safe;
                if (changed)
                {
                    s_Revision += 1;
                }
            }
        }

        /// <summary>当前时钟是否是推算值（界面/日志/单测的断言点）。</summary>
        public static bool IsClockInferred
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ClockReady && s_ClockInferred;
                }
            }
        }

        /// <summary>当前时钟的星期（0=周日 … 6=周六；未就绪时是安全默认 周一）。</summary>
        public static int ClockDayOfWeek
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ClockDayOfWeek;
                }
            }
        }

        /// <summary>当前时刻（一天内的分钟数 0..1439；未就绪时是安全默认 0）。</summary>
        public static int ClockMinuteOfDay
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ClockMinutes;
                }
            }
        }

        /// <summary>当前时钟来源（`TimeSystem.GetCurrentDateTime` 等；时钟不可用时为空串）。</summary>
        public static string ClockSource
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ClockSource == null ? string.Empty : s_ClockSource;
                }
            }
        }

        /// <summary>时钟不可用的原因（可用时为空串）。</summary>
        public static string ClockUnavailableReason
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ClockUnavailableReason == null ? string.Empty : s_ClockUnavailableReason;
                }
            }
        }

        /// <summary>
        /// 状态条的一行总汇：`游戏时钟已连接（…）· 周二十点 · 交易中（至 11:30）`。
        /// 推算时前缀为 `时钟为推算值`，不可用时前缀为 `时钟不可用：&lt;原因&gt;`。
        /// **这条文案就是玩家诊断入口**，不允许只写"暂不生效"。
        /// </summary>
        public static string ClockStatusText
        {
            get
            {
                lock (s_Lock)
                {
                    string clock = TradingSessionRules.DescribeClockSource(
                        s_ClockReady, s_ClockInferred, s_ClockSource, s_ClockUnavailableReason);
                    if (!s_ClockReady)
                    {
                        return clock;
                    }

                    string when = TradingSessionRules.WeekdayName(s_ClockDayOfWeek)
                        + " " + TradingSessionRules.FormatMinutes(s_ClockMinutes);
                    string session = !s_TradingSessions.Enabled
                        ? TradingSessionRules.DescribeClockStatus(
                            s_ClockReady, false, s_TradingSessions.CloseOnWeekends)
                        : TradingSessionRules.IsNightSession(s_ClockMinutes)
                            // 夜盘（21:00–02:30）期货仍可交易：只写"已收盘"会让玩家以为夜盘失效。
                            ? "夜盘（仅期货可交易）"
                            : TradingSessionRules.DescribeState(
                                s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes);
                    return clock + " · " + when + " · " + session;
                }
            }
        }

        /// <summary>当前闸门状态（State* 常量）。</summary>
        public static int TradingSessionState
        {
            get
            {
                lock (s_Lock)
                {
                    if (!s_ClockReady || !s_TradingSessions.Enabled)
                    {
                        return TradingSessionRules.StateDisabled;
                    }

                    return TradingSessionRules.Evaluate(s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes);
                }
            }
        }

        /// <summary>状态文案（界面状态条直接用）。</summary>
        public static string TradingSessionLabel
        {
            get
            {
                lock (s_Lock)
                {
                    return DescribeCurrentSessionUnlocked();
                }
            }
        }

        /// <summary>
        /// 当前时段文案（调用方必须已持有 <see cref="s_Lock"/>）。**界面与快照共用这一份**，
        /// 避免"状态条说已收盘、竞价条说夜盘"这类自相矛盾的显示。
        ///
        /// 口径（契约 §八 v1.3）：
        /// * 未连接时钟 / 时钟不可用 ⇒ 如实写「未连接游戏时钟（…）」，**绝不**写成「不限时段」；
        /// * 期货夜盘（21:00–02:30）⇒ 追加「夜盘（仅期货）」，而不是只显示"已收盘"
        ///   （玩家反馈"夜盘失效"的一半原因就是界面从来没写过夜盘）；
        /// * 休市/熔断 ⇒ 「价格已冻结」；推算时钟 ⇒ 「时钟为推算值」。
        /// </summary>
        private static string DescribeCurrentSessionUnlocked()
        {
            if (!s_ClockReady || !s_TradingSessions.Enabled)
            {
                return TradingSessionRules.DescribeClockStatus(
                    s_ClockReady, s_TradingSessions.Enabled, s_TradingSessions.CloseOnWeekends);
            }

            string label = TradingSessionRules.DescribeState(
                s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes);
            if (TradingSessionRules.IsNightSession(s_ClockMinutes))
            {
                label += " · 夜盘（仅期货）";
            }

            // 契约 §八 v1.2：休市/熔断时**如实标注"价格已冻结"**，
            // 避免玩家看到"盯着不动的行情"却以为是卡了（或反过来以为还在交易）。
            if (IsPriceFrozenNow())
            {
                label += " · 价格已冻结";
            }
            else if (AnySuspendedAsset())
            {
                label += " · 停牌标的已冻结";
            }

            // 推算值必须**自报家门**：否则玩家会以为显示的是真实游戏时刻。
            if (s_ClockInferred)
            {
                label += " · 时钟为推算值";
            }

            return label;
        }

        /// <summary>下一次开盘时间文案（`"13:00"` / `"明日 09:15"` / `"周一 09:15"`；已开盘为空串）。</summary>
        public static string TradingSessionNextOpen
        {
            get
            {
                lock (s_Lock)
                {
                    if (!s_ClockReady || !s_TradingSessions.Enabled)
                    {
                        return string.Empty;
                    }

                    NextOpenInfo info = TradingSessionRules.ComputeNextOpen(
                        s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes);
                    return info.IsOpen ? string.Empty : info.Label;
                }
            }
        }

        /// <summary>Contract 29 v1.0: same gate, evaluated for a specific asset class.</summary>
        public static bool IsTradingHoursOpenFor(bool isFutures)
        {
            lock (s_Lock)
            {
                if (!s_ClockReady || !s_TradingSessions.Enabled)
                {
                    return true;
                }

                int state = TradingSessionRules.EvaluateForAsset(
                    s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes, isFutures);
                return state == TradingSessionRules.StateTrading || state == TradingSessionRules.StateNight;
            }
        }

        /// <summary>当前是否允许下单（时段闸门；界面可据此灰化按钮）。</summary>
        public static bool IsTradingHoursOpen
        {
            get
            {
                lock (s_Lock)
                {
                    if (!s_ClockReady || !s_TradingSessions.Enabled)
                    {
                        return true;
                    }

                    return TradingSessionRules.IsTrading(
                        s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes);
                }
            }
        }

        // =====================================================================
        // 集合竞价 + 隔夜挂单（`docs/AUCTION-OVERNIGHT-DESIGN.md`）
        // =====================================================================
        //
        // 设计文档逐条对应到下面的实现：
        //  §一 时段：09:15–09:20 可撤 / 09:20–09:25 不可撤 / 09:25–09:30 静默 / 09:30 开盘撮合
        //             / 15:00–次日 09:15 隔夜挂单（次日 09:20 前可撤）
        //             ⇒ `AuctionRules.PhaseFor` + 本节的 AuctionTickPre / AuctionTickPost
        //  §二 开盘价 = 使成交量最大的价格（并列取最接近昨收，再并列取较高，夹在涨跌停内）
        //             ⇒ `AuctionRules.ComputeOpeningPrice`
        //  §三 数据结构 ⇒ `AuctionOrder`：真队列，玩家冻结保证金、市民扣可用额度
        //  §四 涨跌停 / 封单 / 自由市场 / 恐慌 ⇒ 见各分支注释
        //             （封单队列实现见 SealedOrderBook.cs / SealedOrderRules，状态挂在各标的上）
        //  §四之二 情绪双向反馈 ⇒ 两个方向分别落地：
        //             **情绪 → 挂单**：GenerateCitizenAuctionOrders 读 panicMarket / LastHerdMarket；
        //                              **挂单 → 情绪**：UpdateAuctionSentiment 发布
        //                              `MarketEngine.SetAuctionFeedback` 信号位（herd ≥ 0 / panic 增量），
        //                              由**情绪线**统一并进 cityMood（见该方法的注释）。
        //  §五 界面 ⇒ 快照 8 个聚合键 + `auctionOrders` 数组（见 BuildSnapshot）
        //  §六 断言 ⇒ `tests\DomainSmokeTests.cs` 的 TestAuctionRules / TestAuctionSessionGates /
        //             TestAuctionOpeningMatch / TestAuctionOvernightAndSentiment
        //  §七 隔夜单开盘不成交 ⇒ 按 **A 案**「保留到连续竞价（限价单当日有效）」
        //  §八 实施约束 ⇒ 不新建撮合引擎；成交复用 TradingEngine 的同一条开仓通道
        //             （`PlaceMarketOrderAtPrice`），冲击/费用/印花税/成交记录全部同一口径

        /// <summary>集合竞价 / 隔夜挂单的真实队列（设计 §三「订单必须真实存在」）。</summary>
        private static AuctionBook s_AuctionBook = new AuctionBook();

        /// <summary>最近一次执行 09:30 开盘撮合的游戏日（-1 = 还没撮合过；防同日重复撮合）。</summary>
        private static int s_AuctionLastMatchDay = -1;

        /// <summary>最近一次执行 15:00 收盘失效的游戏日（-1 = 还没执行过）。</summary>
        private static int s_AuctionLastExpireDay = -1;

        /// <summary>最近一次生成市民集合竞价挂单的游戏日（保证每个游戏日只生成一次）。</summary>
        private static int s_AuctionLastCitizenDay = -1;

        /// <summary>
        /// **封单（涨跌停排队）的全局状态**（`SEALED-ORDER-DESIGN.md`）。
        ///
        /// 队列本体挂在每个标的身上（`MarketAsset.SealedBuyOrders` / `SealedSellOrders`），
        /// 因为"涨停只有一个方向"是**标的级**的事实；这里的静态量只有序号 / 日闸 / 配置。
        /// </summary>

        /// <summary>时间优先序号（全局单调递增；越小越先成交）。</summary>
        private static int s_SealedSeq = 1;

        /// <summary>最近一次执行「次日开盘撮合封单」的游戏日（-1 = 还没执行过；防同日重复撮合）。</summary>
        private static int s_SealedLastMatchDay = -1;

        /// <summary>最近一次生成「市民封单」的游戏日（每个游戏日只生成一次，避免每 tick 无限堆积）。</summary>
        private static int s_SealedLastCitizenDay = -1;

        /// <summary>封单最长挂单天数（设计 §三 ④，默认 3；由 <see cref="SetMaxSealedDays"/> 写入，&lt; 1 视为 1）。</summary>
        private static int s_MaxSealedDays = SealedOrderRules.kDefaultMaxSealedDays;

        /// <summary>市民封单**买入**名义额占其该标的持仓市值的比例（每个游戏日，与集合竞价同口径）。</summary>
        private const double kCitizenSealedNotionalFraction = 0.02d;

        /// <summary>市民封单**卖出**股数占其该标的可卖持股的比例（每个游戏日）。</summary>
        private const double kCitizenSealedShareFraction = 0.01d;

        /// <summary>市民封单数量上限（聚合模拟下防止一笔把封单堆到天文数字）。</summary>
        private const int kCitizenSealedMaxQuantity = 5000;

        /// <summary>隔夜单买卖比给出的**次日** herd 偏置（一次性，赋值不累加）。</summary>
        private static double s_OvernightHerdBias;

        /// <summary>隔夜单买卖比给出的**次日** panic 偏置（一次性，赋值不累加）。</summary>
        private static double s_OvernightPanicBias;

        /// <summary>本 tick 已生效的挂单簿 → herd 信号（带衰减与上限）。</summary>
        private static double s_AuctionHerdSignal;

        /// <summary>本 tick 已生效的挂单簿 → panic 增量（带衰减与上限）。</summary>
        private static double s_AuctionPanicSignal;

        /// <summary>市民集合竞价**买入**名义额占其该标的持仓市值的比例（每个游戏日）。</summary>
        private const double kCitizenAuctionNotionalFraction = 0.02d;

        /// <summary>市民集合竞价**卖出**股数占其该标的持股的比例（每个游戏日）。</summary>
        private const double kCitizenAuctionShareFraction = 0.01d;

        /// <summary>市民挂单数量上限（防止聚合模拟下生成巨量单把开盘价打到板外）。</summary>
        private const int kCitizenAuctionMaxQuantity = 5000;

        /// <summary>
        /// 当前集合竞价阶段（见 <see cref="AuctionPhase"/>）。
        ///
        /// 与「下单闸门」的关系：未连接时钟 ⇒ <see cref="AuctionPhase.None"/>（与"零限制"同口径）。
        /// v0.5.5 起**没有"周末 ⇒ 不生成集合竞价"**这一条：周末照常走 09:15–09:30 的竞价流程。
        /// </summary>
        public static int AuctionPhaseState
        {
            get
            {
                lock (s_Lock)
                {
                    return ComputeAuctionPhase();
                }
            }
        }

        /// <summary>阶段文案（「集合竞价（可撤单）剩余 X 分钟」等；设计 §五 ①）。</summary>
        public static string AuctionPhaseLabel
        {
            get
            {
                lock (s_Lock)
                {
                    return AuctionRules.PhaseLabel(ComputeAuctionPhase(), s_ClockMinutes);
                }
            }
        }

        /// <summary>本阶段剩余分钟数（隔夜 / 连续竞价阶段为 0）。</summary>
        public static int AuctionRemainingMinutes
        {
            get
            {
                lock (s_Lock)
                {
                    return AuctionRules.RemainingMinutes(ComputeAuctionPhase(), s_ClockMinutes);
                }
            }
        }

        /// <summary>活动中的隔夜挂单笔数。</summary>
        public static int OvernightOrderCount
        {
            get
            {
                lock (s_Lock)
                {
                    return s_AuctionBook.OvernightActiveCount;
                }
            }
        }

        /// <summary>玩家挂单已冻结的保证金合计（诊断 / 断言用；与账户字段同源）。</summary>
        public static double AuctionFrozenMargin
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Trading.Account.AuctionFrozenMargin;
                }
            }
        }

        /// <summary>
        /// 全市场**涨停方向**封单股数合计（市民 + 玩家）。
        ///
        /// 语义变更：早期实现是"开盘撮合后剩余买量只累计到字段"（没有封单队列），
        /// 现在这个属性改为**封单队列合计的只读映射**（队列是唯一事实来源），
        /// 因此既有断言（`TestAuctionOpeningMatch` 的 ⑩）与诊断日志继续成立。
        /// </summary>
        public static double SealedBuyVolume
        {
            get
            {
                lock (s_Lock)
                {
                    return TotalSealedVolume(SealedSide.Buy);
                }
            }
        }

        /// <summary>全市场**跌停方向**封单股数合计（同上，队列合计的只读映射）。</summary>
        public static double SealedSellVolume
        {
            get
            {
                lock (s_Lock)
                {
                    return TotalSealedVolume(SealedSide.Sell);
                }
            }
        }

        /// <summary>全市场涨停封单市值合计（**万元**，与快照 `sealedBuyValueTotal` 同源）。</summary>
        public static double SealedBuyValueTotal
        {
            get
            {
                lock (s_Lock)
                {
                    return TotalSealedValue(SealedSide.Buy);
                }
            }
        }

        /// <summary>全市场跌停封单市值合计（万元）。</summary>
        public static double SealedSellValueTotal
        {
            get
            {
                lock (s_Lock)
                {
                    return TotalSealedValue(SealedSide.Sell);
                }
            }
        }

        /// <summary>玩家封单已冻结的资金合计（诊断 / 断言用；来源是账户字段，由队列整体下发）。</summary>
        public static double SealedFrozenMargin
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Trading.Account.SealedFrozenMargin;
                }
            }
        }

        /// <summary>封单最长挂单天数（默认为 <see cref="SealedOrderRules.kDefaultMaxSealedDays"/>）。</summary>
        public static int MaxSealedDays
        {
            get
            {
                lock (s_Lock)
                {
                    return s_MaxSealedDays;
                }
            }
        }

        /// <summary>设置封单最长挂单天数（&lt; 1 按 1 处理；供设置页 / 单测）。</summary>
        public static void SetMaxSealedDays(int days)
        {
            lock (s_Lock)
            {
                s_MaxSealedDays = days < 1 ? 1 : days;
            }
        }

        /// <summary>本 tick 生效的挂单簿 → herd 信号（−0.35..+0.35，正 = 偏买 ⇒ 市民追买）。</summary>
        public static double AuctionHerdSignal
        {
            get
            {
                lock (s_Lock)
                {
                    return s_AuctionHerdSignal;
                }
            }
        }

        /// <summary>本 tick 生效的挂单簿 → panic 增量（0..0.35，预期跌幅越大越高）。</summary>
        public static double AuctionPanicSignal
        {
            get
            {
                lock (s_Lock)
                {
                    return s_AuctionPanicSignal;
                }
            }
        }

        /// <summary>当前集合竞价阶段（内部口径；调用方必须已持有 s_Lock）。</summary>
        private static int ComputeAuctionPhase()
        {
            if (!s_ClockReady || s_TradingSessions == null)
            {
                return AuctionPhase.None;
            }

            // v0.5.5：**星期不再参与**。周末的每一天都走与工作日完全相同的日内时段，
            // 因此这里只剩"时钟是否就绪"这一道判定（旧的 `周末 ⇒ None` 已删除）。
            return AuctionRules.PhaseFor(s_ClockMinutes);
        }

        /// <summary>把「挂单冻结保证金」的总量重新下发给账户（队列是唯一事实来源）。</summary>
        private static void SyncAuctionFreeze()
        {
            s_Trading.SetAuctionFrozenMargin(s_AuctionBook.PlayerFrozenMarginTotal());
        }

        /// <summary>
        /// 集合竞价窗口内**拒绝连续竞价的下单**（设计 §一：09:15–09:30 只接受挂单，不成交）。
        ///
        /// 只在**开启了时段限制**时生效：关闭限制（自由市场模式）的既有契约是"任何时刻都能交易"，
        /// 集合竞价在那里退化为"照常可挂单、照常撮合"，不构成额外限制（设计 §四）。
        /// </summary>
        private static bool RejectIfAuctionWindow(string action, out string error)
        {
            error = string.Empty;
            if (s_TradingSessions == null || !s_TradingSessions.Enabled)
            {
                return false;
            }

            if (!AuctionRules.IsAuctionWindow(ComputeAuctionPhase()))
            {
                return false;
            }

            error = "auction in progress (09:15-09:30): continuous orders start at 09:30, "
                + "place an auction order instead";
            ModDiagnostics.Info(action + " rejected: inside the opening auction window");
            return true;
        }

        /// <summary>
        /// 集合竞价 / 隔夜挂单的**时段闸门（唯一入口）**：开仓（<see cref="PlaceAuctionOrder"/>）、
        /// 平仓（<see cref="PlaceCloseAuctionOrder"/>）、市民（<see cref="PlaceCitizenAuctionOrder"/>）
        /// 三条路径**一律**走这里，拒绝文案也只在 <see cref="AuctionRules.RejectNewOrderReason"/> 里维护一份。
        ///
        /// 为什么必须收敛成一份：旧实现两条路径各自复制了一段 if/else，闸门虽然都是
        /// `AcceptsNewOrders`，文案却各自维护 —— 收盘时刻改成 15:00 之后，任何一处漏改
        /// 就会让玩家看到一条**已经不成立**的时段说明。
        /// 返回 true = 拒绝（<paramref name="error"/> 已填好「当前时段 + 下次可挂时点」）。
        /// </summary>
        private static bool RejectIfAuctionClosed(string action, int phase, out string error)
        {
            error = string.Empty;
            if (AuctionRules.AcceptsNewOrders(phase))
            {
                return false;
            }

            error = AuctionRules.RejectNewOrderReason(phase, s_ClockMinutes);
            ModDiagnostics.Info(action + " rejected: phase=" + phase.ToString());
            return true;
        }

        /// <summary>
        /// 玩家挂出一笔集合竞价 / 隔夜挂单（设计 §三 / §六）。
        ///
        /// * 主仓与期货**共用**本入口（靠 <see cref="OrderRequest.AssetId"/> 指向的标的区分，
        ///   与 `PlaceOrder` 同一条口径）；
        /// * 下单成功 ⇒ **冻结保证金**（可用保证金立即减少，见 ExchangeAccount.AuctionFrozenMargin）；
        /// * `request.LimitPrice` &lt;= 0 表示市价单（只在 09:20 前允许，按 09:30 开盘价成交）。
        /// </summary>
        public static bool PlaceAuctionOrder(OrderRequest request, double maxLeverage, out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                if (request == null)
                {
                    error = "Invalid order";
                    return false;
                }

                int phase = ComputeAuctionPhase();
                if (RejectIfAuctionClosed("Auction order", phase, out error))
                {
                    return false;
                }

                if (s_Paused)
                {
                    error = "Market is paused: opening new positions is disabled";
                    return false;
                }

                bool halted;
                RejectIfHalted("Auction order", out halted, out error);
                if (halted)
                {
                    return false;
                }

                MarketAsset asset = s_Market.FindAsset(request.AssetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                if (asset.Suspended)
                {
                    error = "Asset is suspended: " + (asset.SuspendReason ?? string.Empty);
                    return false;
                }

                if (asset.Delisted)
                {
                    error = "该标的已退市（被并购），不能再挂单";
                    return false;
                }

                if (!asset.Unlocked)
                {
                    error = "该股票尚未解锁：" + (asset.UnlockDescriptionZh ?? string.Empty);
                    return false;
                }

                if (request.Quantity <= 0)
                {
                    error = "Quantity must be positive";
                    return false;
                }

                // ---- 下单单位（手）：集合竞价**买单**与连续竞价同一套闸门 ----
                // 与 `PlaceOrder` 共用同一个判定与同一句文案（`BoardAccessRules` 是唯一事实来源），
                // 否则「开盘竞价」就会变成绕过整手规则的后门。
                // 卖方向的竞价单（含平仓竞价单）照旧放行：真实 A 股允许零股卖出。
                string auctionLotError;
                if (BoardAccessRules.TryRejectBuy(asset, request.Side, request.Quantity, out auctionLotError))
                {
                    error = auctionLotError;
                    ModDiagnostics.Info("Auction order rejected: lot size asset=" + asset.Id
                        + " qty=" + request.Quantity.ToString()
                        + " board=" + BoardAccessRules.BoardCode(asset.Board)
                        + " reason=" + auctionLotError);
                    return false;
                }

                // ---- 总股本硬约束：集合竞价**买单**同样不得超过可买量（竞价开仓买单也受限）----
                // 与 `PlaceOrder` 同一份算式、同一句错误文案（`ShareSupplyRules` 是唯一事实来源），
                // 否则"开盘竞价"就会变成绕过股本上限的后门。卖出方向的竞价单照旧放行。
                if (ShareSupplyRules.IsBuySide(request.Side))
                {
                    int availableShares;
                    string supplyError;
                    if (ShareSupplyRules.TryRejectBuy(
                        asset,
                        // 竞价买单同样要给托底基金已买走的股份让路，否则竞价会成为绕过池子的后门。
                        PlayerHeldSharesOf(asset.Id),
                        request.Quantity,
                        out availableShares,
                        out supplyError))
                    {
                        error = supplyError;
                        ModDiagnostics.Info("Auction order rejected: share supply exceeded asset=" + asset.Id
                            + " requested=" + request.Quantity
                            + " available=" + availableShares);
                        return false;
                    }
                }

                double limitPrice = request.LimitPrice;
                bool marketOrder = limitPrice <= 0.000001d;
                if (marketOrder && !AuctionRules.AcceptsMarketOrders(phase))
                {
                    // 设计 §三：市价单只在 09:20 前允许（之后无法再定价）。
                    error = "market orders are accepted only before 09:20 (cancel window closed)";
                    return false;
                }

                // ---- 涨跌停：集合竞价限价必须落在当日涨跌停内（设计 §四 / §六 ⑨）----
                double activeLimit = ActivePriceLimit;
                if (!marketOrder && activeLimit > 0d)
                {
                    double limitUp = asset.LimitUpPrice(activeLimit);
                    double limitDown = asset.LimitDownPrice(activeLimit);
                    bool outside = limitUp < double.MaxValue && limitPrice > limitUp + 0.000001d;
                    if (!outside && limitDown > 0.000001d && limitPrice < limitDown - 0.000001d)
                    {
                        outside = true;
                    }

                    if (outside)
                    {
                        error = string.Format(
                            "{0} limit price {1:0.####} is outside the daily limit [{2:0.####}, {3:0.####}]",
                            asset.Symbol,
                            limitPrice,
                            limitDown,
                            limitUp < double.MaxValue ? limitUp : 0d);
                        ModDiagnostics.Info("Auction order rejected: " + asset.Id + " limit price outside the band");
                        return false;
                    }
                }

                // ---- 杠杆：与 PlaceOrder 同口径（硬上限拒绝、监管上限夹取）----
                double leverage = request.Leverage;
                if (leverage < 1d)
                {
                    error = "Leverage is outside the allowed range";
                    return false;
                }

                if (maxLeverage > 0d && leverage > maxLeverage + 0.001d)
                {
                    error = "Leverage is outside the allowed range";
                    return false;
                }

                if (leverage > s_LeverageCap)
                {
                    leverage = s_LeverageCap;
                }

                // ---- 冻结保证金：与 PlaceOrder 开仓同一算式 ----
                double reference = marketOrder
                    ? (request.Side == OrderSide.Long ? asset.BestAsk : asset.BestBid)
                    : limitPrice;
                double notional = reference * request.Quantity * asset.Multiplier;
                double margin = notional * asset.MarginRate / leverage;
                double fee = s_Options.Fees == null ? 0d : s_Options.Fees.Calculate(notional);
                double freeze = margin + fee;
                if (s_Trading.Account.AvailableMargin + 0.0001d < freeze)
                {
                    error = "Insufficient available margin (auction orders already froze "
                        + s_Trading.Account.AuctionFrozenMargin.ToString("0.##") + ")";
                    ModDiagnostics.Info("Auction order rejected: insufficient margin for " + asset.Id);
                    return false;
                }

                AuctionSide side = request.Side == OrderSide.Long ? AuctionSide.Buy : AuctionSide.Sell;
                bool isOvernight = AuctionRules.IsOvernightPhase(phase);
                AuctionOrder order = s_AuctionBook.Add(
                    asset.Id,
                    asset.Symbol,
                    side,
                    AuctionOwner.Player,
                    marketOrder ? 0d : limitPrice,
                    request.Quantity,
                    s_ClockMinutes,
                    s_Market.DayIndex,
                    AuctionRules.kCancelDeadlineMinute,
                    isOvernight,
                    freeze,
                    leverage);
                SyncAuctionFreeze();

                s_StatusMessage = (isOvernight ? "Overnight " : "Auction ")
                    + (side == AuctionSide.Buy ? "buy" : "sell")
                    + " order frozen: " + asset.Symbol + " x " + request.Quantity.ToString()
                    + (marketOrder ? " @ market" : " @ " + limitPrice.ToString("0.####"));
                ModDiagnostics.Info(string.Format(
                    "Auction order placed id={0} asset={1} side={2} qty={3} price={4:0.####} overnight={5} frozen={6:0.##}",
                    order.Id, asset.Id, side, request.Quantity, limitPrice, isOvernight, freeze));
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>
        /// 某笔持仓的**可平仓量** = 持仓数量 − 已被平仓竞价单冻结的数量（内部口径，调用方须持锁）。
        ///
        /// 冻结量**从队列派生**（`AuctionBook.PendingCloseVolume`），不是第二个计数器：
        /// 挂单 +N、部分成交 -N、撤单 / 收盘过期 / 全部成交自动归零，
        /// 因此不可能出现"撤了单持仓还冻着"或"两份账对不上"。
        /// </summary>
        private static int ClosableQuantity(Position position)
        {
            if (position == null)
            {
                return 0;
            }

            int frozen = s_AuctionBook.PendingCloseVolume(position.Id);
            int closable = position.Quantity - frozen;
            return closable > 0 ? closable : 0;
        }

        /// <summary>
        /// 清掉**指向已消失持仓**的平仓挂单（强平 / 全部平仓 / 读档缺仓之后）。
        ///
        /// 为什么必须在每 tick 前跑一次：平仓单的冻结量是从队列派生的，若持仓已经
        /// 不存在而订单还活动，`AuctionBook.PendingCloseVolume` 就永远找不到主，
        /// 界面会出现"没有持仓却冻着 N 股"的幽灵单（与旧的"冻结了钱却看不到单"同类缺陷）。
        /// 这里只清**开仓单之外**的那一类，不动任何 `Sealed*` 队列。
        /// 返回被清掉的笔数。
        /// </summary>
        private static int PurgeOrphanCloseOrders()
        {
            IList<AuctionOrder> orders = s_AuctionBook.Orders;
            List<string> orphans = new List<string>();
            for (int i = 0; i < orders.Count; i++)
            {
                AuctionOrder order = orders[i];
                if (!AuctionRules.IsActive(order)
                    || order.Intent != AuctionIntent.Close
                    || order.Owner != AuctionOwner.Player)
                {
                    continue;
                }

                bool alive = false;
                for (int p = 0; p < s_Trading.Positions.Count; p++)
                {
                    if (string.Equals(s_Trading.Positions[p].Id, order.PositionId, StringComparison.OrdinalIgnoreCase))
                    {
                        alive = true;
                        break;
                    }
                }

                if (!alive)
                {
                    orphans.Add(order.Id);
                }
            }

            for (int i = 0; i < orphans.Count; i++)
            {
                s_AuctionBook.Remove(orphans[i]);
            }

            if (orphans.Count > 0)
            {
                ModDiagnostics.Info("Close auction orders dropped (position gone): " + orphans.Count.ToString());
            }

            return orphans.Count;
        }

        /// <summary>
        /// 玩家把**已有持仓**挂成集合竞价 / 隔夜**平仓单**（冻结持仓，不冻结资金）。
        ///
        /// 与 <see cref="PlaceAuctionOrder"/> 的分工：
        /// * 本方法 = **平仓**意图：`Intent = Close` + `PositionId`，冻结的是**持仓数量**，
        ///   成交时走**平仓**通道（释放保证金、结算盈亏），不新开任何仓位；
        /// * `PlaceAuctionOrder` = **开仓**意图，行为与旧版本逐位一致（未回归）。
        ///
        /// 口径（与现有竞价规则保持一致，不新造）：
        /// * 时段：与开仓挂单**同一套**闸门（`RejectIfAuctionClosed` → `AcceptsNewOrders`，
        ///   即 09:15–09:25 与**收盘后 15:00** 起）；
        ///   但**不受** `s_Paused` 限制 —— 暂停是"禁止开新仓"，平仓是减风险动作，必须放行
        ///   （与 `ClosePosition` 同样刻意不设暂停闸门）。
        /// * 方向：平多 ⇒ `Sell`，平空 ⇒ `Buy`（买回）。撮合按 A 股语义自动生效：
        ///   卖单只在「限价 ≤ 开盘价」时参与，买单只在「限价 ≥ 开盘价」时参与
        ///   （见 `AuctionRules.MatchAtOpen`），因此"开盘价优于或等于限价才成交"是既有行为。
        /// * 成交价恒为**开盘价**（不是挂单价）：与开仓竞价单完全同一口径。
        /// * 市价平仓单同样只在 09:20 前允许（`AcceptsMarketOrders`）。
        /// * 撤单：沿用 <see cref="CancelAuctionOrder"/>（09:20 前 / 隔夜窗口可撤），
        ///   撤掉即解冻持仓（冻结量是从队列派生的，订单离队即归零）。
        /// * 未成交：沿用现有口径 —— 当日有效的限价单保留到连续竞价，
        ///   触发即按现价成交（`WorkAuctionLimitOrders`），收盘未成交则当日失效。
        /// </summary>
        public static bool PlaceCloseAuctionOrder(
            string positionId,
            int quantity,
            double limitPrice,
            out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                if (string.IsNullOrEmpty(positionId))
                {
                    error = "Position not found";
                    return false;
                }

                int phase = ComputeAuctionPhase();
                if (RejectIfAuctionClosed("Close auction order", phase, out error))
                {
                    return false;
                }

                // ⚠️ 刻意**不**判 s_Paused：暂停只禁止开新仓，平仓必须放行。
                bool halted;
                RejectIfHalted("Close auction order", out halted, out error);
                if (halted)
                {
                    return false;
                }

                Position position = null;
                for (int i = 0; i < s_Trading.Positions.Count; i++)
                {
                    if (string.Equals(s_Trading.Positions[i].Id, positionId, StringComparison.OrdinalIgnoreCase))
                    {
                        position = s_Trading.Positions[i];
                        break;
                    }
                }

                if (position == null)
                {
                    error = "Position not found";
                    return false;
                }

                MarketAsset asset = s_Market.FindAsset(position.AssetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                // 停牌期间不接受新的平仓委托（与 ClosePosition 同口径：停牌不能定价）。
                // ⚠️ 例外：**异动停牌核查**期间平仓放行（同上：减风险动作永远放行）。
                if (asset.Suspended && !asset.AbnormalHaltActive)
                {
                    error = "Asset is suspended: " + (asset.SuspendReason ?? string.Empty);
                    return false;
                }

                // 已退市（被并购吸收）：与开仓竞价单**同一条口径** —— 价格已冻结、成交量恒为 0、
                // 也不进集合竞价，因此这里一律拒绝（错误文案必须含"退市"，便于界面如实显示）。
                // 玩家仍然可以走普通 `ClosePosition` 平掉退市标的的持仓（那条通道刻意放行）。
                if (asset.Delisted)
                {
                    error = "该标的已退市（被并购），不能再挂竞价单（请用普通平仓）";
                    ModDiagnostics.Info("Close auction order rejected: " + asset.Id + " is delisted");
                    return false;
                }

                if (quantity <= 0)
                {
                    error = "Quantity must be positive";
                    return false;
                }

                int closable = ClosableQuantity(position);
                if (quantity > closable)
                {
                    error = "Quantity exceeds closable position (" + closable.ToString()
                        + (closable < position.Quantity
                            ? ", " + (position.Quantity - closable).ToString()
                                + " already frozen by close auction orders"
                            : string.Empty)
                        + ")";
                    ModDiagnostics.Info("Close auction order rejected: quantity " + quantity.ToString()
                        + " exceeds closable " + closable.ToString() + " on " + position.Id);
                    return false;
                }

                bool marketOrder = limitPrice <= 0.000001d;
                if (marketOrder && !AuctionRules.AcceptsMarketOrders(phase))
                {
                    error = "market orders are accepted only before 09:20 (cancel window closed)";
                    return false;
                }

                // ---- 涨跌停：与开仓竞价单同一套夹取口径（平仓方向同样不许挂板外价）----
                double activeLimit = ActivePriceLimit;
                if (!marketOrder && activeLimit > 0d)
                {
                    double limitUp = asset.LimitUpPrice(activeLimit);
                    double limitDown = asset.LimitDownPrice(activeLimit);
                    bool outside = limitUp < double.MaxValue && limitPrice > limitUp + 0.000001d;
                    if (!outside && limitDown > 0.000001d && limitPrice < limitDown - 0.000001d)
                    {
                        outside = true;
                    }

                    if (outside)
                    {
                        error = string.Format(
                            "{0} limit price {1:0.####} is outside the daily limit [{2:0.####}, {3:0.####}]",
                            asset.Symbol,
                            limitPrice,
                            limitDown,
                            limitUp < double.MaxValue ? limitUp : 0d);
                        ModDiagnostics.Info("Close auction order rejected: " + asset.Id + " limit price outside the band");
                        return false;
                    }
                }

                // 平多 = 卖出（供给），平空 = 买回（需求）：与 A 股撮合方向一致。
                AuctionSide side = position.Side == PositionSide.Long ? AuctionSide.Sell : AuctionSide.Buy;
                bool isOvernight = AuctionRules.IsOvernightPhase(phase);
                AuctionOrder order = s_AuctionBook.Add(
                    asset.Id,
                    asset.Symbol,
                    side,
                    AuctionOwner.Player,
                    marketOrder ? 0d : limitPrice,
                    quantity,
                    s_ClockMinutes,
                    s_Market.DayIndex,
                    AuctionRules.kCancelDeadlineMinute,
                    isOvernight,
                    0d,                     // 平仓单**不**冻结资金（只冻结持仓）
                    position.Leverage);
                order.Intent = AuctionIntent.Close;
                order.PositionId = position.Id;
                SyncAuctionFreeze();

                // 明确告诉玩家"这一单不会在盘口立刻成交"：隔夜单排队等**次日 09:30 开盘**撮合。
                s_StatusMessage = (isOvernight ? "Overnight " : "Auction ")
                    + "close order frozen: " + asset.Symbol + " x " + quantity.ToString()
                    + (marketOrder ? " @ market" : " @ " + limitPrice.ToString("0.####"))
                    + (isOvernight
                        ? " — matches at the NEXT 09:30 open, cancellable before 09:20"
                        : " — matches at the 09:30 open, cancellable before 09:20")
                    + " (closable left " + (closable - quantity).ToString() + ")";
                ModDiagnostics.Info(string.Format(
                    "Close auction order placed id={0} position={1} asset={2} side={3} qty={4} price={5:0.####} overnight={6}",
                    order.Id, position.Id, asset.Id, side, quantity, limitPrice, isOvernight));
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>
        /// 撤销一笔**自己的**集合竞价 / 隔夜挂单（设计 §六 ② / ③ / ⑪）。
        ///
        /// 只有 09:15–09:20 与隔夜窗口可撤；09:20 之后返回含 "cannot cancel" 的错误。
        /// </summary>
        public static bool CancelAuctionOrder(string orderId, out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                AuctionOrder order = s_AuctionBook.Find(orderId);
                if (order == null || !AuctionRules.IsActive(order))
                {
                    error = "auction order not found: " + (orderId ?? string.Empty);
                    return false;
                }

                if (order.Owner != AuctionOwner.Player)
                {
                    error = "cannot cancel: only your own auction orders can be cancelled";
                    return false;
                }

                int phase = ComputeAuctionPhase();
                if (!AuctionRules.IsCancelable(phase))
                {
                    error = "cannot cancel"
                        + (phase == AuctionPhase.None ? ": auction is not available" : string.Empty)
                        + " (cancellation closed at 09:20; phase="
                        + AuctionRules.PhaseLabel(phase, s_ClockMinutes) + ")";
                    ModDiagnostics.Info("Auction cancel rejected id=" + orderId + " phase=" + phase.ToString());
                    return false;
                }

                s_AuctionBook.Remove(orderId);
                SyncAuctionFreeze();
                s_StatusMessage = "Auction order cancelled: " + order.Symbol + " x "
                    + order.Quantity.ToString();
                ModDiagnostics.Info("Auction order cancelled id=" + orderId);
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>
        /// 全部活动挂单（玩家在前，各自保持挂单顺序）。界面「挂单」页签的数据源（设计 §五 ③ / ④）。
        /// </summary>
        public static List<AuctionOrderView> AuctionOrders()
        {
            lock (s_Lock)
            {
                int phase = ComputeAuctionPhase();
                bool cancelable = AuctionRules.IsCancelable(phase);

                List<AuctionOrderView> rows = new List<AuctionOrderView>();
                IList<AuctionOrder> orders = s_AuctionBook.Orders;

                // 两遍：先玩家（有撤单入口），再市民（只读）。两遍内部都保持挂单顺序。
                for (int pass = 0; pass < 2; pass++)
                {
                    AuctionOwner wanted = pass == 0 ? AuctionOwner.Player : AuctionOwner.Citizen;
                    for (int i = 0; i < orders.Count; i++)
                    {
                        AuctionOrder order = orders[i];
                        if (!AuctionRules.IsActive(order) || order.Owner != wanted)
                        {
                            continue;
                        }

                        AuctionOrderView view = new AuctionOrderView();
                        view.Id = order.Id;
                        view.AssetId = order.AssetId;
                        view.Symbol = order.Symbol;
                        view.Side = order.Side == AuctionSide.Buy ? "buy" : "sell";
                        view.Owner = order.Owner == AuctionOwner.Player ? "player" : "citizen";
                        view.Price = order.Price;
                        view.Quantity = order.Quantity;
                        view.FilledQuantity = order.FilledQuantity;
                        view.Cancelable = cancelable && order.Owner == AuctionOwner.Player;
                        view.IsOvernight = order.IsOvernight;
                        // 开仓 / 平仓意图：「挂单」页签据此加「平」标记（与开仓单区分显示）。
                        view.Intent = order.Intent == AuctionIntent.Close ? "close" : "open";
                        rows.Add(view);
                    }
                }

                return rows;
            }
        }

        /// <summary>
        /// 某标的的**虚拟盘口**（设计 §五 ②：虚拟撮合价 / 虚拟成交量 / 未匹配量）。
        ///
        /// 找不到标的，或标的**已退市（被并购吸收）** ⇒ 返回 false 且 <paramref name="quote"/> 为 null。
        /// 退市口径（并购线交付的语义）：价格冻结、Volume 0、不可开仓、不进指数 / 龙虎榜 ——
        /// 因此它同样**不参与集合竞价**；再给一个"虚拟开盘价"就是假象（玩家会以为还能竞价）。
        /// </summary>
        public static bool GetAuctionQuote(string assetId, out AuctionQuoteView quote)
        {
            quote = null;
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null || asset.Delisted)
                {
                    return false;
                }

                double limitUp = asset.LimitUpPrice(ActivePriceLimit);
                double limitDown = asset.LimitDownPrice(ActivePriceLimit);
                double previousClose = asset.PreviousClose > 0.000001d ? asset.PreviousClose : asset.Price;
                quote = AuctionRules.BuildQuote(s_AuctionBook.Orders, asset.Id, previousClose, limitUp, limitDown);
                return true;
            }
        }

        /// <summary>
        /// 某标的**此刻若开盘**的开盘价（设计 §二）。没有活动挂单时返回昨收（§六 ⑧）。
        /// </summary>
        public static double AuctionOpeningPrice(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return 0d;
                }

                double limitUp = asset.LimitUpPrice(ActivePriceLimit);
                double limitDown = asset.LimitDownPrice(ActivePriceLimit);
                double previousClose = asset.PreviousClose > 0.000001d ? asset.PreviousClose : asset.Price;
                int matchedVolume;
                return AuctionRules.ComputeOpeningPrice(
                    s_AuctionBook.ActiveFor(asset.Id), previousClose, limitUp, limitDown, out matchedVolume);
            }
        }

        /// <summary>
        /// 市民挂单入口（设计 §三：「市民挂单 ⇒ 从市民可用额度扣，不足则拒」）。
        ///
        /// 额度口径：
        /// * **买**：该标的市民持仓市值 × <see cref="kCitizenAuctionNotionalFraction"/>，
        ///   已挂的市民买单会先占额度；
        /// * **卖**：该标的市民**可卖股数** = 持股 − T+N 冻结 − 已挂市民卖单。
        /// 不足时**拒单**（返回 false + 原因），绝不静默缩量 —— 与玩家侧同一产品口径。
        ///
        /// 供领域内部（市民挂单生成）使用；同时对外开放，便于诊断与单测直接验证额度拒绝。
        /// </summary>
        public static bool PlaceCitizenAuctionOrder(
            string assetId,
            AuctionSide side,
            int quantity,
            double price,
            out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                if (quantity <= 0)
                {
                    error = "Quantity must be positive";
                    return false;
                }

                int phase = ComputeAuctionPhase();
                if (RejectIfAuctionClosed("Citizen auction order", phase, out error))
                {
                    return false;
                }

                double multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;
                if (side == AuctionSide.Buy)
                {
                    double quota = asset.CitizenHoldingValue * kCitizenAuctionNotionalFraction;
                    double used = s_AuctionBook.PendingOwnerNotional(
                        asset.Id, AuctionSide.Buy, AuctionOwner.Citizen, multiplier);
                    double available = quota - used;
                    double wanted = (price > 0.000001d ? price : asset.Price) * quantity * multiplier;
                    if (wanted > available + 0.000001d)
                    {
                        error = string.Format(
                            "Insufficient citizen quota: wanted {0:0.##}, available {1:0.##}",
                            wanted,
                            available > 0d ? available : 0d);
                        return false;
                    }
                }
                else
                {
                    double available = CitizenSellableForOrders(asset)
                        - s_AuctionBook.PendingOwnerVolume(asset.Id, AuctionSide.Sell, AuctionOwner.Citizen);
                    if (quantity > available + 0.000001d)
                    {
                        // 5% 持股锁定（BlockHolderLockRules）：锁定期内锁定桶不得减持。
                        // 文案集中在规则层（必含 "5%" 与剩余天数），这里绝不另写一份。
                        string lockedReason = BlockHolderLockRules.LockedSellReason(asset, s_Market.DayIndex);
                        if (lockedReason.Length > 0)
                        {
                            error = "Sell rejected: " + lockedReason;
                            ModDiagnostics.Info(
                                "Citizen auction sell rejected by the 5% block holder lock: " + asset.Id);
                            return false;
                        }

                        error = string.Format(
                            "Insufficient citizen holdings: wanted {0}, available {1:0.##}",
                            quantity,
                            available > 0d ? available : 0d);
                        return false;
                    }
                }

                bool isOvernight = AuctionRules.IsOvernightPhase(phase);
                s_AuctionBook.Add(
                    asset.Id,
                    asset.Symbol,
                    side,
                    AuctionOwner.Citizen,
                    price,
                    quantity,
                    s_ClockMinutes,
                    s_Market.DayIndex,
                    AuctionRules.kCancelDeadlineMinute,
                    isOvernight,
                    0d,
                    1d);
                return true;
            }
        }

        // ---------------------------------------------------------------------
        // 每 tick 驱动（由 ApplyCityTick 在推进行情前后各调一次）
        // ---------------------------------------------------------------------

        /// <summary>
        /// 行情推进**之前**：生成市民挂单（每天一次）＋ 把挂单簿折算成情绪反馈。
        ///
        /// 必须在行情之前：情绪反馈要作为本拍 cityMood 的输入（`MarketEngine.SetAuctionFeedback`）。
        /// </summary>
        private static void AuctionTickPre(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            int phase = ComputeAuctionPhase();
            if (phase == AuctionPhase.None)
            {
                // 未连接时钟：不生成、不撮合，也不动已有信号。
                // （v0.5.5 起**不再有"周末休市"这一支**：周末照常生成市民挂单并撮合。）
                return;
            }

            // 先清掉"持仓已经不存在"的平仓挂单（强平 / 全部平仓之后），
            // 否则冻结量会永远挂在一条没有主的订单上（幽灵冻结）。
            if (PurgeOrphanCloseOrders() > 0)
            {
                s_Revision += 1;
            }

            if (AuctionRules.IsAuctionWindow(phase) && s_AuctionLastCitizenDay != metrics.DayIndex)
            {
                s_AuctionLastCitizenDay = metrics.DayIndex;
                // 顺序很关键：先按隔夜单定"次日情绪偏置"，再生成市民挂单
                //（设计 §四之二 A ②：昨收后的事件要作用到当天早上的挂单）。
                ComputeOvernightSentiment();
                GenerateCitizenAuctionOrders();
            }

            UpdateAuctionSentiment(phase);
        }

        /// <summary>
        /// 行情推进**之后**：15:00 收盘失效、09:30 开盘撮合、盘中限价单成交（设计 §七 A）。
        /// </summary>
        private static void AuctionTickPost(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            if (ComputeAuctionPhase() == AuctionPhase.None)
            {
                return;
            }

            // ① 15:00 收盘：非隔夜挂单当日失效（A 股「限价单当日有效」）。
            if (s_ClockMinutes >= AuctionRules.kDaySessionCloseMinute
                && s_AuctionLastExpireDay != metrics.DayIndex)
            {
                s_AuctionLastExpireDay = metrics.DayIndex;
                int expired = s_AuctionBook.ExpireDayOrders();
                SyncAuctionFreeze();
                if (expired > 0)
                {
                    ModDiagnostics.Info("Auction: " + expired.ToString() + " day order(s) expired at the close");
                }
            }

            // ② 09:30 开盘撮合：每个游戏日**只跑一次**，且只在真的有挂单时跑。
            //
            // ⚠️ 必须夹在 [09:30, 收盘) 之内：否则**收盘后挂入的隔夜单会在当日下一拍就被
            // 当成"开盘"撮合掉**（收盘后 s_ClockMinutes 早已 ≥ 570，且当天可能因为
            // 09:30 那一拍没有挂单、`s_AuctionLastMatchDay` 还没被写 ⇒ 条件全部成立）。
            // 那会让"收盘后挂单 → 次日 09:30 开盘成交"变成"收盘后挂单 → 15:05 当刻成交"。
            if (s_ClockMinutes >= AuctionRules.kOpenMatchMinute
                && s_ClockMinutes < AuctionRules.kDaySessionCloseMinute
                && s_AuctionLastMatchDay != metrics.DayIndex
                && s_AuctionBook.ActiveCount > 0)
            {
                RunOpeningMatch(metrics);
                s_AuctionLastMatchDay = metrics.DayIndex;
            }

            // ③ 连续竞价：未成交的**玩家**限价单当日有效，盘中价格触及即成交（设计 §七 A）。
            if (ComputeAuctionPhase() == AuctionPhase.Continuous && s_AuctionBook.ActiveCount > 0)
            {
                WorkAuctionLimitOrders();
            }
        }

        /// <summary>
        /// 09:30 开盘撮合：按开盘价**一次性**撮合所有未撤订单（设计 §一 / §六 ⑤）。
        /// </summary>
        private static void RunOpeningMatch(CityMetrics metrics)
        {
            List<string> assetIds = s_AuctionBook.ActiveAssetIds();
            int totalMatched = 0;
            int matchedInstruments = 0;

            for (int a = 0; a < assetIds.Count; a++)
            {
                MarketAsset asset = s_Market.FindAsset(assetIds[a]);
                List<AuctionOrder> orders = s_AuctionBook.ActiveFor(assetIds[a]);
                if (orders.Count == 0)
                {
                    continue;
                }

                if (asset == null)
                {
                    // 标的不存在（旧存档 / 退市）：挂单直接失效，不能永久占着簿。
                    for (int i = 0; i < orders.Count; i++)
                    {
                        orders[i].Active = false;
                    }

                    s_AuctionBook.PruneInactive();
                    SyncAuctionFreeze();
                    continue;
                }

                double limitUp = asset.LimitUpPrice(ActivePriceLimit);
                double limitDown = asset.LimitDownPrice(ActivePriceLimit);
                double previousClose = asset.PreviousClose > 0.000001d ? asset.PreviousClose : asset.Price;
                if (previousClose <= 0.000001d)
                {
                    previousClose = asset.Price;
                }

                int plannedVolume;
                double openingPrice = AuctionRules.ComputeOpeningPrice(
                    orders, previousClose, limitUp, limitDown, out plannedVolume);

                // 设计 §四：隔夜发生的事件在 09:30 **一次性**反映到开盘价。
                // 只对**股票**做：期货夜盘 21:00–02:30 是连续成交，事件冲击当时就已打进价格。
                if (asset.Kind == AssetKind.Stock && Math.Abs(asset.EventImpact) > 0.000001d)
                {
                    double adjusted = openingPrice * (1d + asset.EventImpact);
                    if (limitUp < double.MaxValue && adjusted > limitUp)
                    {
                        adjusted = limitUp;
                    }

                    if (limitDown > 0.000001d && adjusted < limitDown)
                    {
                        adjusted = limitDown;
                    }

                    if (adjusted > 0.000001d)
                    {
                        openingPrice = adjusted;
                    }
                }

                AuctionMatch match = AuctionRules.MatchAtOpen(orders, openingPrice, limitUp, limitDown);
                if (match.MatchedVolume <= 0)
                {
                    // 无可成交订单 ⇒ 开盘价 = 昨收（设计 §二）。**没有成交就不该有价格变动**，
                    // 所以这里不动价格；订单按 §七 A 保留到连续竞价。
                    ModDiagnostics.Info("Opening auction: no cross for " + asset.Id
                        + " (plannedVolume=" + plannedVolume.ToString() + ")");
                    continue;
                }

                // ① 开盘价落到行情上：之后每一笔都以这个价格结算（设计 §六 ⑤）。
                s_Market.ApplyOpeningPrice(asset, openingPrice);

                // ② 逐笔成交：玩家走 TradingEngine 的开仓通道，市民调整其聚合持仓市值。
                for (int k = 0; k < match.Allocations.Count; k++)
                {
                    AuctionAllocation allocation = match.Allocations[k];
                    if (allocation == null || allocation.Order == null || allocation.Quantity <= 0)
                    {
                        continue;
                    }

                    if (allocation.Order.Owner == AuctionOwner.Player)
                    {
                        FillPlayerAuctionOrder(allocation.Order, allocation.Quantity, openingPrice, asset);
                    }
                    else
                    {
                        FillCitizenAuctionOrder(allocation.Order, allocation.Quantity, openingPrice, asset);
                    }
                }

                // ③ 队列收尾（设计 §四 / §六 ⑩ / §七 A）：
                //    · 市民剩余量 ⇒ 失效（市民是聚合模拟，不挂盘中簿）；
                //    · 全部成交 ⇒ 移出；
                //    · **开盘价被夹在涨停（买）/ 跌停（卖）且仍有剩余量** ⇒ 这部分就是"封单"：
                //      它不可能再在盘中被成交（板上没有对手盘），因此从挂单簿移出并**排进封单队列**
                //      （`SEALED-ORDER-DESIGN.md` §二「订单真实存在」：玩家 + 市民都进队列）。
                //    · 其余剩余量 ⇒ 保留为当日有效的限价单，盘中价格触及即成交（§七 A）。
                bool atLimitUp = limitUp < double.MaxValue
                    && openingPrice >= limitUp - 0.000001d;
                bool atLimitDown = limitDown > 0.000001d
                    && openingPrice <= limitDown + 0.000001d;
                int sealedBuy = 0;
                int sealedSell = 0;

                for (int i = 0; i < orders.Count; i++)
                {
                    AuctionOrder order = orders[i];
                    int left = AuctionRules.Remaining(order);
                    if (left <= 0)
                    {
                        order.Active = false;
                        continue;
                    }

                    // 涨停的买剩余 / 跌停的卖剩余 ⇒ 转成真实封单条目（时间优先序号在这里分配，
                    // 因此开盘撮合的顺序天然就是封单的排队顺序）。
                    //
                    // ⚠️ **平仓单不进封单队列**：封单队列冻结的是"资金 + 一笔将来要开的新仓"
                    //（`SealedFrozenMargin` / `EnqueueSealed`），而平仓单冻结的是**已有持仓**，
                    // 两边口径不同。平仓单未成交时按 §七 A「限价单当日有效」留在挂单簿里，
                    // 盘中价格触及即按现价成交（`WorkAuctionLimitOrders`），收盘未成交则当日失效、
                    // 持仓自动解冻。这样既沿用现有口径，也不改动封单（Sealed*）那条线。
                    // （A011 二轮硬修）限价门槛转封单：只有「愿意按板价成交」的剩余量才封板。
                    // 限价低于涨停价的买单在板上本来就不可能成交，却曾被无条件转成封单并按
                    // 板后盘口价成交——10 元的限价买单被按 15 元涨停价强买，限价保护失效。
                    // 现在加门槛：买侧限价须 ≥ 涨停价（市价单 Price≤0 视为无约束，可封板），
                    // 其余保留为「当日有效的限价单」（§六 ⑩ 原语义），盘中价格回落触及即成交。
                    bool buysAtBoard = order.Price <= 0.000001d || order.Price >= limitUp - 0.000001d;
                    bool sellsAtBoard = order.Price <= 0.000001d || order.Price <= limitDown + 0.000001d;
                    bool sealBuy = order.Side == AuctionSide.Buy && atLimitUp && buysAtBoard && order.Intent != AuctionIntent.Close;
                    bool sealSell = order.Side == AuctionSide.Sell && atLimitDown && sellsAtBoard && order.Intent != AuctionIntent.Close;
                    if (sealBuy || sealSell)
                    {
                        // 市民的额度在挂集合竞价单时已经校验过，这里不再重复校验（重放校验会因
                        // 价格变动误删有效量）；玩家则把**剩余的冻结额**原样带进封单，转账是冻结中性的。
                        EnqueueSealed(
                            asset,
                            order.Owner == AuctionOwner.Player ? SealedOwner.Player : SealedOwner.Citizen,
                            sealBuy ? SealedSide.Buy : SealedSide.Sell,
                            left,
                            sealBuy ? limitUp : limitDown,
                            order.Owner == AuctionOwner.Player ? order.FrozenMargin : 0d,
                            order.Leverage,
                            s_Market.DayIndex);
                        order.Active = false;
                        if (sealBuy)
                        {
                            sealedBuy += left;
                        }
                        else
                        {
                            sealedSell += left;
                        }

                        continue;
                    }

                    if (order.Owner == AuctionOwner.Citizen)
                    {
                        order.Active = false;
                        continue;
                    }
                }

                s_AuctionBook.PruneInactive();
                SyncAuctionFreeze();

                // ④ 剩余量 → 封单队列（设计 §四 / §六 ⑩）：上面已经**逐笔入队**，
                //    这里只把冻结总额按队列重算一次，并留一条可核对的对账日志。
                SyncSealedFreeze();
                if (sealedBuy > 0)
                {
                    ModDiagnostics.Info("Sealed buy queued: " + sealedBuy.ToString()
                        + " on " + asset.Id + " (limit up)");
                }

                if (sealedSell > 0)
                {
                    ModDiagnostics.Info("Sealed sell queued: " + sealedSell.ToString()
                        + " on " + asset.Id + " (limit down)");
                }

                totalMatched += match.MatchedVolume;
                matchedInstruments += 1;
                s_Revision += 1;
            }

            s_Market.RefreshMarketIndex();
            if (matchedInstruments > 0)
            {
                s_StatusMessage = "Opening auction matched " + totalMatched.ToString()
                    + " unit(s) across " + matchedInstruments.ToString() + " instrument(s)";
            }

            ModDiagnostics.Info("Opening auction: matched=" + totalMatched.ToString()
                + " instruments=" + matchedInstruments.ToString()
                + " sealedBuy=" + SealedBuyVolume.ToString("0")
                + " sealedSell=" + SealedSellVolume.ToString("0"));
            if (metrics.DayIndex < 0)
            {
                // 只为消除"未使用参数"的编译告警；实际不会有负的游戏日。
                ModDiagnostics.Info("Opening auction day clamp");
            }
        }

        /// <summary>
        /// 落地一笔**玩家**的集合竞价成交：解冻该笔保证金 → 按成交价走真实开仓。
        ///
        /// 为什么必须先解冻：`PlaceMarketOrderAtPrice` 的可用保证金校验会读
        /// `AuctionFrozenMargin`，不解冻就等于"用这笔钱既冻结又开仓"，必然被判不足。
        /// </summary>
        private static void FillPlayerAuctionOrder(
            AuctionOrder order,
            int quantity,
            double price,
            MarketAsset asset)
        {
            if (order == null || asset == null || quantity <= 0)
            {
                return;
            }

            // 平仓单走**平仓**通道（释放保证金、结算盈亏、不新开仓）；
            // 开仓单保持旧路径逐位不变（断言⑧：开仓竞价单行为未回归）。
            if (order.Intent == AuctionIntent.Close)
            {
                FillPlayerCloseAuctionOrder(order, quantity, price, asset);
                return;
            }

            int remaining = AuctionRules.Remaining(order);
            if (quantity > remaining)
            {
                quantity = remaining;
            }

            if (quantity <= 0)
            {
                return;
            }

            // 按成交比例释放冻结（部分成交只解冻对应的那一份）。
            int totalQuantity = order.Quantity > 0 ? order.Quantity : quantity;
            double release = order.FrozenMargin * (quantity / (double)totalQuantity);
            order.FrozenMargin -= release;
            if (order.FrozenMargin < 0d)
            {
                order.FrozenMargin = 0d;
            }

            SyncAuctionFreeze();

            OrderRequest request = new OrderRequest();
            request.AssetId = order.AssetId;
            request.Side = order.Side == AuctionSide.Buy ? OrderSide.Long : OrderSide.Short;
            request.Quantity = quantity;
            request.Leverage = order.Leverage < 1d ? 1d : order.Leverage;
            request.LimitPrice = price;

            // 杠杆在挂单时已经校验过，这里只放宽"上限"以免监管中途收紧把有效挂单判死。
            double maxLeverage = Math.Max(s_LeverageCap, request.Leverage);
            double walletDelta;
            string error;
            if (!s_Trading.PlaceMarketOrderAtPrice(
                request,
                asset,
                maxLeverage,
                s_Market.TickIndex,
                s_Market.DayIndex,
                s_Options.Fees,
                s_StampDutyPercent,
                price,
                out walletDelta,
                out error))
            {
                order.Active = false;
                s_StatusMessage = "Auction fill rejected (" + order.Symbol + "): " + error;
                ModDiagnostics.Info("Auction fill rejected order=" + order.Id + " reason=" + error);
                return;
            }

            order.FilledQuantity += quantity;
            if (AuctionRules.Remaining(order) <= 0)
            {
                order.Active = false;
            }

            s_PendingWalletDelta += walletDelta;
            // 契约 §二十一 v2.9：真实成交名义额入账（龙虎榜「你的席位」数据源），
            // 与 PlaceOrder 同一口径 —— 集合竞价成交同样是"玩家真实成交"。
            NotePlayerTradeNotional(price * quantity * asset.Multiplier);
            LogLastFill(asset, "auction");
            s_Trading.MarkToMarket(asset);
        }

        /// <summary>
        /// 落地一笔**玩家平仓竞价单**的成交：按成交价（开盘价 / 盘中触及价）平掉持仓。
        ///
        /// 与开仓分支的关键差异：
        /// * **不冻结 / 不释放任何资金**：挂单时冻结的是**持仓数量**（
        ///   `AuctionBook.PendingCloseVolume`），钱从来没有被扣过；
        /// * 成交走 `TradingEngine.ClosePositionAtPrice`（成交价显式注入）⇒
        ///   释放该比例的保证金、结算已实现盈亏、收手续费与印花税，**不新开任何仓位**；
        /// * 成交后 `position.Quantity` 减少 ⇒ 冻结量（队列派生）同刻减少 ⇒
        ///   "同一批股数被重复平仓"在结构上不可能发生（断言⑥）。
        /// </summary>
        private static void FillPlayerCloseAuctionOrder(
            AuctionOrder order,
            int quantity,
            double price,
            MarketAsset asset)
        {
            int remaining = AuctionRules.Remaining(order);
            if (quantity > remaining)
            {
                quantity = remaining;
            }

            if (quantity <= 0)
            {
                return;
            }

            Position position = null;
            for (int i = 0; i < s_Trading.Positions.Count; i++)
            {
                if (string.Equals(s_Trading.Positions[i].Id, order.PositionId, StringComparison.OrdinalIgnoreCase))
                {
                    position = s_Trading.Positions[i];
                    break;
                }
            }

            if (position == null)
            {
                // 持仓在挂单之后被强平 / 手动清掉 ⇒ 这张平仓单已无标的可平，直接失效。
                // 队列整理交给调用方（RunOpeningMatch / WorkAuctionLimitOrders 收尾时统一 Prune），
                // 这里不自己动 m_Orders，避免在遍历挂单簿的过程中修改它。
                order.Active = false;
                s_StatusMessage = "Close auction order cancelled: position " + order.PositionId + " no longer exists";
                ModDiagnostics.Info("Close auction order dropped order=" + order.Id
                    + " position=" + order.PositionId + " (position gone)");
                return;
            }

            // 数量不得超过持仓本身（持仓可能因部分强平而变少）。
            if (quantity > position.Quantity)
            {
                quantity = position.Quantity;
            }

            if (quantity <= 0)
            {
                order.Active = false;
                return;
            }

            double walletDelta;
            string error;
            if (!s_Trading.ClosePositionAtPrice(
                position.Id,
                quantity,
                asset,
                s_Market.TickIndex,
                s_Market.DayIndex,
                FillAction.Close,
                s_Options.Fees,
                s_StampDutyPercent,
                false,
                price,
                out walletDelta,
                out error))
            {
                order.Active = false;
                s_StatusMessage = "Close auction fill rejected (" + order.Symbol + "): " + error;
                ModDiagnostics.Info("Close auction fill rejected order=" + order.Id + " reason=" + error);
                return;
            }

            order.FilledQuantity += quantity;
            if (AuctionRules.Remaining(order) <= 0)
            {
                order.Active = false;
            }

            s_PendingWalletDelta += walletDelta;
            NotePlayerTradeNotional(price * quantity * asset.Multiplier);
            s_StatusMessage = "Auction close filled: " + order.Symbol + " x " + quantity.ToString()
                + " @ " + price.ToString("0.####");
            LogLastFill(asset, "close");
            s_Trading.MarkToMarket(asset);
        }

        /// <summary>
        /// 落地一笔**市民**的集合竞价成交。
        ///
        /// 市民是聚合模拟（没有逐人账户），因此成交的落地方式是调整其在该标的上的
        /// **持仓市值**：下一拍的 `DistributeCitizenHoldings` 会把它折算成股数并进入
        /// T+1 / T+3 冻结桶 —— 与"市民真的买了"完全同一口径，不是只改显示。
        /// </summary>
        private static void FillCitizenAuctionOrder(
            AuctionOrder order,
            int quantity,
            double price,
            MarketAsset asset)
        {
            if (order == null || asset == null || quantity <= 0)
            {
                return;
            }

            double multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;
            double notional = price * quantity * multiplier;
            // ===== 资金池记账（第二轮审计 P0-2①）=====
            // 事故：本方法过去只改 CitizenHoldingValue、**从不扣现金** ⇒ 市民通过集合竞价
            // 买到股票却没付钱（探针实测：现金 300 万 → 300 万、持仓市值 +20 万），
            // 守恒核对也看不到（TickBuyValue 没记 ⇒ drift 恒为 0）。
            // 现在统一走 s_Market.SettleCitizenTradeNotional：买 = 支出（不足则缩量入账）、
            // 卖 = 收入（扣手续费）。资金池未启用 ⇒ 原样返回、不动现金（旧行为逐位不变）。
            if (order.Side == AuctionSide.Buy)
            {
                double paid = s_Market.SettleCitizenTradeNotional(notional);
                asset.CitizenHoldingValue += paid;
            }
            else
            {
                s_Market.SettleCitizenTradeNotional(-notional);
                asset.CitizenHoldingValue -= notional;
                if (asset.CitizenHoldingValue < 0d)
                {
                    asset.CitizenHoldingValue = 0d;
                }
            }

            if (double.IsNaN(asset.CitizenHoldingValue) || double.IsInfinity(asset.CitizenHoldingValue))
            {
                asset.CitizenHoldingValue = 0d;
            }

            order.FilledQuantity += quantity;
            if (AuctionRules.Remaining(order) <= 0)
            {
                order.Active = false;
            }
        }

        /// <summary>
        /// 连续竞价阶段的**玩家限价单**（设计 §七 A：限价单当日有效，盘中触及即成交）。
        /// 市民挂单不进入盘中簿（聚合模拟，开盘未成交即失效，已在 RunOpeningMatch 收尾）。
        /// </summary>
        private static void WorkAuctionLimitOrders()
        {
            IList<AuctionOrder> orders = s_AuctionBook.Orders;
            List<AuctionOrder> snapshot = new List<AuctionOrder>();
            for (int i = 0; i < orders.Count; i++)
            {
                if (AuctionRules.IsActive(orders[i]) && orders[i].Owner == AuctionOwner.Player)
                {
                    snapshot.Add(orders[i]);
                }
            }

            if (snapshot.Count == 0)
            {
                return;
            }

            bool filled = false;
            for (int i = 0; i < snapshot.Count; i++)
            {
                AuctionOrder order = snapshot[i];
                MarketAsset asset = s_Market.FindAsset(order.AssetId);
                if (asset == null || asset.Suspended)
                {
                    continue;
                }

                double marketPrice = asset.Price;
                if (marketPrice <= 0.000001d)
                {
                    continue;
                }

                bool crosses;
                if (order.Price <= 0.000001d)
                {
                    // 开盘未成交的市价单：按现价继续成交（设计 §三 市价单口径）。
                    crosses = true;
                }
                else if (order.Side == AuctionSide.Buy)
                {
                    crosses = marketPrice <= order.Price + AuctionRules.kPriceEpsilon;
                }
                else
                {
                    crosses = marketPrice >= order.Price - AuctionRules.kPriceEpsilon;
                }

                if (!crosses)
                {
                    continue;
                }

                FillPlayerAuctionOrder(order, AuctionRules.Remaining(order), marketPrice, asset);
                filled = true;
            }

            if (filled)
            {
                s_AuctionBook.PruneInactive();
                SyncAuctionFreeze();
                s_Market.RefreshMarketIndex();
                s_Revision += 1;
            }
        }

        /// <summary>
        /// 市民集合竞价挂单的**生成规则**（设计 §四之二 A）。
        ///
        /// 三股力量叠加：① 昨日情绪残留（panicMarket）② 昨收后的事件（隔夜偏置 + 市场从众度）
        /// ③ 挂单簿自我强化（本拍已生效的 herd 信号）。利空 ⇒ 买盘萎缩 + 卖盘放大 ⇒ 开盘价被压低。
        /// </summary>
        private static void GenerateCitizenAuctionOrders()
        {
            if (s_CitizenFlow == null || s_CitizenFlow.CitizenHoldingsValue <= 0.000001d)
            {
                // 市民资金流未接入（CI 未桥接）⇒ 没有可用额度，一单都挂不出来。
                return;
            }

            double participation = AuctionRules.Clamp(s_CitizenFlow.ParticipationRate, 0d, 1d);
            if (participation <= 0.000001d)
            {
                return;
            }

            // ① 昨日情绪残留（panic 在 MarketEngine 里已经带记忆与衰减）+ ② 事件从众度
            //    （`LastHerdMarket` 是情绪线的公开只读口径，这里只**读**，不参与它的计算）。
            double panic = AuctionRules.Clamp(s_Market.LastPanicMarket + s_AuctionPanicSignal * 0.5d, 0d, 1d);
            double herd = AuctionRules.Clamp(
                s_OvernightHerdBias + s_AuctionHerdSignal + s_Market.LastHerdMarket * 0.5d,
                -1d,
                1d)
                + AuctionRules.Clamp(s_CitizenFlow.NetFlow, -1d, 1d) * 0.5d;

            // ② 力度：利空 ⇒ 买盘萎缩、卖盘放大；利好 ⇒ 反之（抢买）。
            double buyFactor = (1d + herd) * (1d - 0.70d * panic);
            double sellFactor = (1d - herd) * (1d + 0.70d * panic);
            if (buyFactor < 0d)
            {
                buyFactor = 0d;
            }

            if (sellFactor < 0d)
            {
                sellFactor = 0d;
            }

            if (buyFactor <= 0.000001d && sellFactor <= 0.000001d)
            {
                return;
            }

            // ③ 挂单倾向价：利好 ⇒ 愿意追高（买卖限价一起抬）；利空 ⇒ 一起压。
            //    买限价恒高于卖限价 1%，因此两侧只要都有量就一定能撮合出成交量。
            double tilt = AuctionRules.Clamp(herd * 0.05d - panic * 0.04d, -0.06d, 0.06d);

            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null || asset.Suspended || asset.Delisted)
                {
                    continue;
                }

                // 设计 §四「期货不参与**股票**集合竞价」：市民侧的股票竞价单不碰期货
                //（期货夜盘是连续成交，开盘参考价由夜盘成交给出）。
                if (asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                if (asset.Price <= 0.000001d)
                {
                    continue;
                }

                double limitUp = asset.LimitUpPrice(ActivePriceLimit);
                double limitDown = asset.LimitDownPrice(ActivePriceLimit);
                double multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;
                string error;

                int buyQuantity = CitizenAuctionQuantity(
                    asset.CitizenHoldingValue * kCitizenAuctionNotionalFraction * participation * buyFactor,
                    asset.Price * multiplier);
                if (buyQuantity > 0)
                {
                    double buyPrice = ClampAuctionPrice(asset.Price * (1d + tilt + 0.005d), limitUp, limitDown);
                    if (!PlaceCitizenAuctionOrder(asset.Id, AuctionSide.Buy, buyQuantity, buyPrice, out error))
                    {
                        ModDiagnostics.Info("Citizen auction buy skipped: " + asset.Id + " " + error);
                    }
                }

                double sellable = CitizenSellableForOrders(asset)
                    - s_AuctionBook.PendingOwnerVolume(asset.Id, AuctionSide.Sell, AuctionOwner.Citizen);
                if (sellable > 0.000001d)
                {
                    int sellQuantity = CitizenAuctionQuantity(
                        sellable * kCitizenAuctionShareFraction * participation * sellFactor,
                        1d);
                    if (sellQuantity > 0)
                    {
                        double sellPrice = ClampAuctionPrice(asset.Price * (1d + tilt - 0.005d), limitUp, limitDown);
                        if (!PlaceCitizenAuctionOrder(asset.Id, AuctionSide.Sell, sellQuantity, sellPrice, out error))
                        {
                            ModDiagnostics.Info("Citizen auction sell skipped: " + asset.Id + " " + error);
                        }
                    }
                }
            }
        }

        /// <summary>市民挂单数量换算（预算 / 单价 ⇒ 股数），不足 1 手则不挂、超上限则夹取。</summary>
        private static int CitizenAuctionQuantity(double budget, double unitPrice)
        {
            if (budget <= 0.000001d || unitPrice <= 0.000001d)
            {
                return 0;
            }

            double quantity = budget / unitPrice;
            if (quantity < 1d)
            {
                return 0;
            }

            if (quantity > kCitizenAuctionMaxQuantity)
            {
                quantity = kCitizenAuctionMaxQuantity;
            }

            return (int)Math.Round(quantity);
        }

        /// <summary>把价格夹进当日涨跌停区间（不设涨跌停时原样返回）。</summary>
        private static double ClampAuctionPrice(double price, double limitUp, double limitDown)
        {
            double result = price;
            if (limitUp < double.MaxValue && result > limitUp)
            {
                result = limitUp;
            }

            if (limitDown > 0.000001d && result < limitDown)
            {
                result = limitDown;
            }

            return result > 0.000001d ? result : 0.01d;
        }

        /// <summary>
        /// 隔夜单买卖比 ⇒ **次日**情绪偏置（设计 §四之二 C）。
        ///
        /// 在每个游戏日的集合竞价开始时（09:15 那次 tick）算一次：
        /// 买多卖少 ⇒ 次日 herd 正偏；卖多买少 ⇒ 次日 panic 抬升。
        /// 采用**赋值**而不是累加，因此绝不会累积到第 3 天（一次性影响）。
        /// </summary>
        private static void ComputeOvernightSentiment()
        {
            double buyVolume = 0d;
            double sellVolume = 0d;
            IList<AuctionOrder> orders = s_AuctionBook.Orders;
            for (int i = 0; i < orders.Count; i++)
            {
                AuctionOrder order = orders[i];
                if (!AuctionRules.IsActive(order) || !order.IsOvernight)
                {
                    continue;
                }

                if (order.Side == AuctionSide.Buy)
                {
                    buyVolume += AuctionRules.Remaining(order);
                }
                else
                {
                    sellVolume += AuctionRules.Remaining(order);
                }
            }

            double herd;
            double panic;
            AuctionRules.OvernightSentiment(buyVolume, sellVolume, out herd, out panic);
            s_OvernightHerdBias = herd;
            s_OvernightPanicBias = panic;

            if (buyVolume > 0d || sellVolume > 0d)
            {
                ModDiagnostics.Info(string.Format(
                    "Overnight sentiment: buy={0:0} sell={1:0} herdBias={2:0.####} panicBias={3:0.####}",
                    buyVolume,
                    sellVolume,
                    herd,
                    panic));
            }
        }

        /// <summary>
        /// 挂单簿 → 情绪信号（设计 §四之二 B）＋ 隔夜偏置（§四之二 C）。
        ///
        /// 输出两个**带衰减与上限**的信号并推给行情引擎：
        /// 衰减在这里做（× `MarketEngine.kAuctionFeedbackDecay`），上限在
        /// `MarketEngine.SetAuctionFeedback` 里兜底 ⇒ 挂单簿撤空后反馈自然退潮（不是单向崩塌）。
        ///
        /// ⚠️ 分工（与「情绪线」的协调）：本方法只**发布**信号，不碰 cityMood / CitizenWeight。
        /// 情绪线在 cityMood 的市民项里消费 <c>MarketEngine.LastAuctionHerd</c> /
        /// <c>MarketEngine.LastAuctionPanicBoost</c> 即可完成最后一段接线。
        /// </summary>
        private static void UpdateAuctionSentiment(int phase)
        {
            double herd = s_AuctionHerdSignal * MarketEngine.kAuctionFeedbackDecay;
            double panic = s_AuctionPanicSignal * MarketEngine.kAuctionFeedbackDecay;

            if (s_AuctionBook.ActiveCount > 0)
            {
                double imbalance;
                double gapPercent;
                ComputeAuctionAggregates(out imbalance, out gapPercent);
                // 挂单簿越偏买 ⇒ herd 越正（市民追买）；虚拟价越低 ⇒ panic 越强。
                herd += AuctionRules.HerdBoost(imbalance, gapPercent);
                panic += AuctionRules.PanicBoost(gapPercent);
            }

            // 隔夜单 → 次日情绪：**只作用于开盘前的竞价窗口**（设计 §四之二 C「次日开盘前」）。
            // 09:30 之后不再叠加，信号按上面的衰减自然退潮 —— 这样它是"一次性预期"而不是
            // "一整天的情绪偏移"，也绝不会累积到第 3 天（每次都是赋值，不是累加）。
            if (AuctionRules.IsAuctionWindow(phase))
            {
                herd += s_OvernightHerdBias;
                panic += s_OvernightPanicBias;
            }

            s_AuctionHerdSignal = AuctionRules.Clamp(
                herd, -AuctionRules.kAuctionFeedbackMax, AuctionRules.kAuctionFeedbackMax);
            s_AuctionPanicSignal = AuctionRules.Clamp(
                panic, 0d, AuctionRules.kAuctionFeedbackMax);
            s_Market.SetAuctionFeedback(s_AuctionHerdSignal, s_AuctionPanicSignal);
        }

        /// <summary>
        /// 全市场挂单簿的两个聚合量：
        /// * <paramref name="imbalance"/>：(买 − 卖) / (买 + 卖)；
        /// * <paramref name="gapPercent"/>：各标的虚拟价的预期涨跌，按挂单量加权平均。
        /// </summary>
        private static void ComputeAuctionAggregates(out double imbalance, out double gapPercent)
        {
            imbalance = 0d;
            gapPercent = 0d;

            List<string> assetIds = s_AuctionBook.ActiveAssetIds();
            double buyTotal = 0d;
            double sellTotal = 0d;
            double weightedGap = 0d;
            double weightSum = 0d;

            for (int i = 0; i < assetIds.Count; i++)
            {
                MarketAsset asset = s_Market.FindAsset(assetIds[i]);
                if (asset == null)
                {
                    continue;
                }

                double limitUp = asset.LimitUpPrice(ActivePriceLimit);
                double limitDown = asset.LimitDownPrice(ActivePriceLimit);
                double previousClose = asset.PreviousClose > 0.000001d
                    ? asset.PreviousClose
                    : asset.Price;
                AuctionQuoteView quote = AuctionRules.BuildQuote(
                    s_AuctionBook.Orders, asset.Id, previousClose, limitUp, limitDown);

                buyTotal += quote.BuyVolume;
                sellTotal += quote.SellVolume;

                double weight = quote.BuyVolume + quote.SellVolume;
                if (weight > 0.000001d)
                {
                    weightedGap += AuctionRules.GapPercent(quote.VirtualPrice, previousClose) * weight;
                    weightSum += weight;
                }
            }

            imbalance = AuctionRules.Imbalance(buyTotal, sellTotal);
            gapPercent = weightSum > 0.000001d ? weightedGap / weightSum : 0d;
        }

        /// <summary>集合竞价状态导出（深拷贝，见 <see cref="AuctionStateData"/>）。</summary>
        private static AuctionStateData ExportAuctionState()
        {
            AuctionStateData state = new AuctionStateData();
            state.Orders = s_AuctionBook.Export();
            state.LastMatchDay = s_AuctionLastMatchDay;
            state.LastExpireDay = s_AuctionLastExpireDay;
            state.LastCitizenDay = s_AuctionLastCitizenDay;
            // 兼容字段：旧档在这里存的是"开盘剩余量累计"（历史语义），现在改为**封单队列合计**的
            // 只读映射（唯一事实来源是各标的的封单队列）。读档时**不**用它们还原（见 ImportAuctionState）。
            state.SealedBuyVolume = SealedBuyVolume;
            state.SealedSellVolume = SealedSellVolume;
            state.OvernightHerdBias = s_OvernightHerdBias;
            state.OvernightPanicBias = s_OvernightPanicBias;
            state.HerdFeedback = s_AuctionHerdSignal;
            state.PanicFeedback = s_AuctionPanicSignal;
            return state;
        }

        /// <summary>
        /// 集合竞价状态读回（设计 §六 ⑬：未成交的集合竞价 / 隔夜订单必须保留）。
        ///
        /// 旧档（本次新增之前）里本块为 null ⇒ 走安全默认（空队列 + 未撮合起始日），
        /// 不会抛异常，也不会清掉持仓 / 行情 / 债券等既有数据。
        /// </summary>
        private static void ImportAuctionState(AuctionStateData state)
        {
            s_AuctionBook.Reset();
            s_AuctionLastMatchDay = -1;
            s_AuctionLastExpireDay = -1;
            s_AuctionLastCitizenDay = -1;
            // 封单状态**不在这里**读写：它挂在各标的上（`AssetStateData.SealedOrders`），
            // 由 `ExchangeStore.ImportState` 在行情状态恢复之后单独还原。
            // 这里刻意不碰，否则会把刚还原好的封单队列清空。
            s_OvernightHerdBias = 0d;
            s_OvernightPanicBias = 0d;
            s_AuctionHerdSignal = 0d;
            s_AuctionPanicSignal = 0d;

            if (state != null)
            {
                s_AuctionBook.Import(state.Orders);
                s_AuctionLastMatchDay = state.LastMatchDay;
                s_AuctionLastExpireDay = state.LastExpireDay;
                s_AuctionLastCitizenDay = state.LastCitizenDay;
                // 旧档里的 `SealedBuyVolume/SealedSellVolume` 是"开盘剩余量累计"的兼容字段，
                // 现在以各标的的封单队列为唯一事实来源 ⇒ 读档**不**采用这两个数。
                s_OvernightHerdBias = state.OvernightHerdBias;
                s_OvernightPanicBias = state.OvernightPanicBias;
                s_AuctionHerdSignal = state.HerdFeedback;
                s_AuctionPanicSignal = state.PanicFeedback;
                if (double.IsNaN(s_AuctionHerdSignal) || double.IsInfinity(s_AuctionHerdSignal))
                {
                    s_AuctionHerdSignal = 0d;
                }

                if (double.IsNaN(s_AuctionPanicSignal) || double.IsInfinity(s_AuctionPanicSignal))
                {
                    s_AuctionPanicSignal = 0d;
                }
            }

            // 冻结量按**队列**重算（存档里的账户标量与队列可能不同步，队列才是唯一事实来源）。
            SyncAuctionFreeze();
            s_Market.SetAuctionFeedback(s_AuctionHerdSignal, s_AuctionPanicSignal);
        }

        // =====================================================================
        // 涨跌停封单（SEALED-ORDER-DESIGN.md）
        // =====================================================================
        //
        // 设计逐条对应：
        //  §二 数据模型 ⇒ `MarketAsset.SealedBuyOrders / SealedSellOrders`（真队列）+
        //                 7 个缓存字段；`SealedOrder` 见 SealedOrderBook.cs
        //  §二 第一原则 ⇒ `SealedOrdersActive` 只读 `ActivePriceLimit`（**不另造开关**）
        //  §三 ① 涨停 ⇒ 只卖能成交、买单（含玩家）进 SealedBuy
        //  §三 ② 跌停 ⇒ 只买能成交、卖单进 SealedSell
        //  §三 ③ 价格离开涨跌停 ⇒ 次日开盘按时间优先撮合（每日限额 25%）
        //  §三 ④ 超过 MaxSealedDays（默认 3 天）⇒ 自动撤单并归还
        //  §三 资金占用 ⇒ 玩家封单冻结保证金（复用 AuctionFrozenMargin 那条通道的**独立字段**）
        //  §三 市民封单 ⇒ 从市民可用额度里扣，不够就不再排队
        //  §四 快照 ⇒ 每标的 4 个键 + 顶层 2 个键（见 BuildSnapshot）
        //  §五 断言 ⇒ `tests\DomainSmokeTests.cs` 的 TestSealedOrders

        /// <summary>
        /// 封单是否**生效**（设计 §二 第一原则）。
        ///
        /// 判定入口**统一用 `ActivePriceLimit`**：自由市场模式下它已经是 0，因此不需要
        /// 第二个开关，也不可能出现"界面说无限制、封单却还在"的自相矛盾。
        /// </summary>
        private static bool SealedOrdersActive()
        {
            return ActivePriceLimit > 0d;
        }

        /// <summary>全市场某方向封单股数合计（内部口径；公开属性与快照都从这里取）。</summary>
        private static double TotalSealedVolume(SealedSide side)
        {
            double total = 0d;
            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null)
                {
                    continue;
                }

                total += SealedOrderRules.TotalVolume(
                    side == SealedSide.Buy ? asset.SealedBuyOrders : asset.SealedSellOrders);
            }

            return total;
        }

        /// <summary>全市场某方向封单市值合计（**万元**口径，与快照顶层键同源）。</summary>
        private static double TotalSealedValue(SealedSide side)
        {
            double total = 0d;
            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null)
                {
                    continue;
                }

                total += SealedOrderRules.TotalNotional(
                    side == SealedSide.Buy ? asset.SealedBuyOrders : asset.SealedSellOrders) / 10000d;
            }

            return total;
        }

        /// <summary>
        /// 把「封单冻结保证金」的总额重新下发给账户（封单队列是唯一事实来源）。
        /// 与 <see cref="SyncAuctionFreeze"/> 逐字同构：撤单 / 部分成交 / 过期 / 读档都走它，
        /// 因此不存在"同一笔钱被冻结两次"或"永远解不开"。
        /// </summary>
        private static void SyncSealedFreeze()
        {
            s_Trading.SetSealedFrozenMargin(SealedOrderRules.PlayerFrozenTotal(s_Market.Assets));
        }

        /// <summary>
        /// 入队（**唯一的入队口**）：分配 id / 时间序号、挂到对应方向、回写合计缓存。
        /// 调用方负责额度 / 保证金校验与 <see cref="SyncSealedFreeze"/>。
        /// </summary>
        private static SealedOrder EnqueueSealed(
            MarketAsset asset,
            SealedOwner owner,
            SealedSide side,
            int quantity,
            double price,
            double frozenAmount,
            double leverage,
            int placedDay)
        {
            if (asset == null || quantity <= 0)
            {
                return null;
            }

            if (asset.SealedBuyOrders == null)
            {
                asset.SealedBuyOrders = new List<SealedOrder>();
            }

            if (asset.SealedSellOrders == null)
            {
                asset.SealedSellOrders = new List<SealedOrder>();
            }

            SealedOrder order = new SealedOrder();
            order.Id = "S" + s_SealedSeq.ToString();
            order.Seq = s_SealedSeq;
            s_SealedSeq += 1;
            order.AssetId = asset.Id;
            order.Symbol = asset.Symbol;
            order.Owner = owner;
            order.Side = side;
            order.Quantity = quantity;
            order.Price = price > 0.000001d ? price : asset.Price;
            // 挂单日由调用方给：行情**之前**生成市民封单时 `s_Market.DayIndex` 还停在昨天，
            // 用它会让封单提前一天过期（跨日第一拍正是最容易触板的时刻）。
            order.PlacedDay = placedDay;
            order.FrozenAmount = frozenAmount > 0d ? frozenAmount : 0d;
            order.Leverage = leverage < 1d ? 1d : leverage;
            order.Multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;

            if (side == SealedSide.Buy)
            {
                asset.SealedBuyOrders.Add(order);
            }
            else
            {
                asset.SealedSellOrders.Add(order);
            }

            SealedOrderRules.Refresh(asset);
            return order;
        }

        /// <summary>
        /// 玩家挂单进封单队列（由 `PlaceOrder` 在触及涨跌停时调用，设计 §三 ① / §五 ①）。
        ///
        /// **资金占用**：按与 `PlaceOrder` 完全相同的算式冻结（保证金 + 手续费），
        /// 通过 `SealedFrozenMargin` 从可用保证金里扣掉；撤单 / 成交 / 过期后释放。
        /// `walletDelta` 恒为 0 —— 钱没有离手（与集合竞价冻结同口径）。
        /// </summary>
        private static bool PlacePlayerSealedOrder(
            MarketAsset asset,
            OrderRequest request,
            SealedSide side,
            double maxLeverage,
            out string error)
        {
            error = string.Empty;
            if (asset == null || request == null)
            {
                error = "Invalid order";
                return false;
            }

            if (!SealedOrdersActive())
            {
                // 第一原则：封单只在涨跌幅限制开启时存在。走到这里说明调用方判定有误。
                error = "sealed orders require an active daily price limit";
                return false;
            }

            if (asset.Suspended)
            {
                error = "Asset is suspended: " + (asset.SuspendReason ?? string.Empty);
                return false;
            }

            if (asset.Delisted)
            {
                error = "该标的已退市（被并购），不能再挂封单";
                return false;
            }

            if (!asset.Unlocked)
            {
                error = "该股票尚未解锁：" + (asset.UnlockDescriptionZh ?? string.Empty);
                return false;
            }

            if (request.Quantity <= 0)
            {
                error = "Quantity must be positive";
                return false;
            }

            if (request.Leverage < 1d)
            {
                error = "Leverage is outside the allowed range";
                return false;
            }

            // 硬上限（模组设置）照旧**拒绝**；监管上限已在调用方夹取过（与正常下单同一口径）。
            if (maxLeverage > 0d && request.Leverage > maxLeverage + 0.001d)
            {
                error = "Leverage is outside the allowed range";
                return false;
            }

            double activeLimit = ActivePriceLimit;
            if (activeLimit > 0d)
            {
                // 只有"真的在板上"才允许进队列（涨跌停价之外的单子仍按原有路径成交）。
                bool atLimit = side == SealedSide.Buy
                    ? asset.IsLimitUp(activeLimit)
                    : asset.IsLimitDown(activeLimit);
                if (!atLimit)
                {
                    error = "sealed orders are accepted only at the daily price limit";
                    return false;
                }
            }

            double price = side == SealedSide.Buy
                ? asset.LimitUpPrice(activeLimit)
                : asset.LimitDownPrice(activeLimit);
            if (price <= 0.000001d || price >= double.MaxValue)
            {
                error = "the daily price limit is not available";
                return false;
            }

            // 冻结算式与 PlaceOrder / PlaceAuctionOrder 同一口径。
            double notional = price * request.Quantity * asset.Multiplier;
            double margin = notional * asset.MarginRate / request.Leverage;
            double fee = s_Options.Fees == null ? 0d : s_Options.Fees.Calculate(notional);
            double freeze = margin + fee;
            if (s_Trading.Account.AvailableMargin + 0.0001d < freeze)
            {
                error = "Insufficient available margin (sealed orders already froze "
                    + s_Trading.Account.SealedFrozenMargin.ToString("0.##") + ")";
                ModDiagnostics.Info("Sealed order rejected: insufficient margin for " + asset.Id);
                return false;
            }

            SealedOrder order = EnqueueSealed(
                asset,
                SealedOwner.Player,
                side,
                request.Quantity,
                price,
                freeze,
                request.Leverage,
                s_Market.DayIndex);
            SyncSealedFreeze();

            // 产品文案（设计 §二）：必须明确"已挂单 + 当前排队 X 股"，否则玩家会以为下单失败了。
            int queue = (int)(side == SealedSide.Buy ? asset.SealedBuyVolume : asset.SealedSellVolume);
            s_StatusMessage = (side == SealedSide.Buy ? "Sealed buy queued: " : "Sealed sell queued: ")
                + asset.Symbol + " x " + request.Quantity.ToString()
                + " @ " + price.ToString("0.####")
                + " (queued " + queue.ToString() + " share(s))";
            ModDiagnostics.Info(string.Format(
                "Sealed order queued id={0} asset={1} side={2} qty={3} price={4:0.####} frozen={5:0.##}",
                order == null ? "<null>" : order.Id,
                asset.Id,
                side,
                request.Quantity,
                price,
                freeze));
            s_Revision += 1;
            return true;
        }

        /// <summary>
        /// 市民挂单进封单队列（设计 §三 ① / ②「市民抢单在触及涨跌停时转入封单队列」、
        /// §三「市民封单：从市民可用额度里扣，不够就不再排队」）。
        ///
        /// 额度口径（与集合竞价市民挂单同构）：
        /// * **买**：该标的市民持仓市值 × <see cref="kCitizenSealedNotionalFraction"/>，
        ///   已挂的市民封单先占额度；
        /// * **卖**：市民**可卖股数** = 持股 − T+N 冻结 − 已挂市民封单。
        /// 不足时**拒单**（返回 false + 原因），绝不静默缩量（断言⑦）。
        /// </summary>
        public static bool PlaceCitizenSealedOrder(
            string assetId,
            SealedSide side,
            int quantity,
            out string error)
        {
            lock (s_Lock)
            {
                return PlaceCitizenSealedOrderAt(assetId, side, quantity, s_Market.DayIndex, out error);
            }
        }

        /// <summary>
        /// 同 <see cref="PlaceCitizenSealedOrder"/>，但显式给出**挂单日**。
        /// 为什么需要：市民封单是在行情**之前**生成的，那一刻 `s_Market.DayIndex` 还是昨天，
        /// 用它会让封单提前一天过期；调用方（`GenerateCitizenSealedOrders`）传 metrics.DayIndex。
        /// </summary>
        private static bool PlaceCitizenSealedOrderAt(
            string assetId,
            SealedSide side,
            int quantity,
            int placedDay,
            out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                if (quantity <= 0)
                {
                    error = "Quantity must be positive";
                    return false;
                }

                if (asset.Suspended || asset.Delisted)
                {
                    error = "asset is not tradable";
                    return false;
                }

                double activeLimit = ActivePriceLimit;
                if (activeLimit <= 0d)
                {
                    // 第一原则：没有涨跌幅限制 ⇒ 不存在封单。
                    error = "sealed orders require an active daily price limit";
                    return false;
                }

                if (side == SealedSide.Buy && !asset.IsLimitUp(activeLimit))
                {
                    error = "citizen sealed buys are accepted only at the daily limit up";
                    return false;
                }

                if (side == SealedSide.Sell && !asset.IsLimitDown(activeLimit))
                {
                    error = "citizen sealed sells are accepted only at the daily limit down";
                    return false;
                }

                double multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;
                double price = side == SealedSide.Buy
                    ? asset.LimitUpPrice(activeLimit)
                    : asset.LimitDownPrice(activeLimit);
                if (side == SealedSide.Buy)
                {
                    double quota = asset.CitizenHoldingValue * kCitizenSealedNotionalFraction;
                    // 额度只被**市民自己的**封单占用（玩家封单是真实冻结资金，不挤占市民额度）。
                    double used = SealedOrderRules.OwnerNotional(asset.SealedBuyOrders, SealedOwner.Citizen);
                    double available = quota - used;
                    double wanted = price * quantity * multiplier;
                    if (wanted > available + 0.000001d)
                    {
                        error = string.Format(
                            "Insufficient citizen quota: wanted {0:0.##}, available {1:0.##}",
                            wanted,
                            available > 0d ? available : 0d);
                        return false;
                    }
                }
                else
                {
                    double available = CitizenSellableForOrders(asset)
                        - SealedOrderRules.OwnerVolume(asset.SealedSellOrders, SealedOwner.Citizen);
                    if (quantity > available + 0.000001d)
                    {
                        // 5% 持股锁定：跌停封单同样属于"减持"，锁定期内一律拒（文案与集合竞价同源）。
                        string lockedReason = BlockHolderLockRules.LockedSellReason(asset, s_Market.DayIndex);
                        if (lockedReason.Length > 0)
                        {
                            error = "Sell rejected: " + lockedReason;
                            ModDiagnostics.Info(
                                "Citizen sealed sell rejected by the 5% block holder lock: " + asset.Id);
                            return false;
                        }

                        error = string.Format(
                            "Insufficient citizen holdings: wanted {0}, available {1:0.##}",
                            quantity,
                            available > 0d ? available : 0d);
                        return false;
                    }
                }

                EnqueueSealed(asset, SealedOwner.Citizen, side, quantity, price, 0d, 1d, placedDay);
                return true;
            }
        }

        /// <summary>
        /// 撤销一笔**自己的**封单（设计 §五 ⑤）。
        ///
        /// A 股真实口径：涨停排队买单 / 跌停排队卖单**随时可撤**（撤单只损失排队优先权，
        /// 资金 / 持仓当场解冻），唯一不可撤的窗口是集合竞价的 09:20–09:30
        /// （09:20–09:25 不可撤 + 09:25–09:30 静默）。此前该入口没有任何时间判定，
        /// 也没有界面入口 ⇒ 玩家反馈"下了涨跌停封单之后没办法撤单"。
        ///
        /// 撤单后冻结资金 / 持仓立即归还：资金侧由 <see cref="SyncSealedFreeze"/> 按队列总额
        /// 重算（队列是唯一事实来源，因此天然幂等）；持仓侧（市民）本来就没有真扣股数
        /// （只用额度占位），队列一减额度即恢复。
        /// </summary>
        public static bool CancelSealedOrder(string orderId, out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                if (string.IsNullOrEmpty(orderId))
                {
                    error = "sealed order not found: (empty)";
                    return false;
                }

                IList<MarketAsset> assets = s_Market.Assets;
                for (int i = 0; i < assets.Count; i++)
                {
                    MarketAsset asset = assets[i];
                    if (asset == null)
                    {
                        continue;
                    }

                    List<SealedOrder> queue = asset.SealedBuyOrders;
                    SealedOrder order = FindSealedOrder(queue, orderId);
                    if (order == null)
                    {
                        queue = asset.SealedSellOrders;
                        order = FindSealedOrder(queue, orderId);
                    }

                    if (order == null)
                    {
                        continue;
                    }

                    // 市民封单不接受玩家撤单（市民是聚合模拟，没有逐笔持有人账户）。
                    if (order.Owner != SealedOwner.Player)
                    {
                        error = "cannot cancel: only your own sealed orders can be cancelled";
                        ModDiagnostics.Info(
                            "Sealed cancel rejected id=" + orderId + " owner=" + order.Owner.ToString());
                        return false;
                    }

                    int phase = ComputeAuctionPhase();
                    if (!SealedCancelable(phase))
                    {
                        error = "cannot cancel (sealed orders cannot be cancelled 09:20-09:30; phase="
                            + AuctionRules.PhaseLabel(phase, s_ClockMinutes) + ")";
                        ModDiagnostics.Info(
                            "Sealed cancel rejected id=" + orderId + " phase=" + phase.ToString());
                        return false;
                    }

                    queue.Remove(order);
                    SealedOrderRules.Refresh(asset);
                    SyncSealedFreeze();
                    s_StatusMessage = "Sealed order cancelled: " + asset.Symbol + " x "
                        + order.Quantity.ToString();
                    ModDiagnostics.Info("Sealed order cancelled id=" + orderId + " asset=" + asset.Id);
                    s_Revision += 1;
                    return true;
                }

                error = "sealed order not found: " + orderId;
                return false;
            }
        }

        /// <summary>
        /// 当前阶段是否允许撤封单（**唯一**的不可撤窗口是 09:20–09:30）。
        ///
        /// 连续竞价 / 09:15–09:20 / 盘前盘后（隔夜）/ 未连接时钟（<see cref="AuctionPhase.None"/>）
        /// 一律可撤 —— 封单跨日保留，次日开盘前也必须能撤。
        /// </summary>
        private static bool SealedCancelable(int phase)
        {
            return phase != AuctionPhase.Frozen && phase != AuctionPhase.Silent;
        }

        /// <summary>按 id 在一条封单队列里找某一笔（找不到返回 null）。</summary>
        private static SealedOrder FindSealedOrder(List<SealedOrder> queue, string orderId)
        {
            if (queue == null)
            {
                return null;
            }

            for (int i = 0; i < queue.Count; i++)
            {
                SealedOrder order = queue[i];
                if (order != null && string.Equals(order.Id, orderId, StringComparison.OrdinalIgnoreCase))
                {
                    return order;
                }
            }

            return null;
        }

        /// <summary>
        /// 玩家自己的封单（全部标的、两个方向），每笔一行 —— 快照 `playerSealedOrders` 的数据源。
        ///
        /// 只出**玩家**的（市民封单不可撤，列出来只是噪音），且队列顺序 = 时间优先
        /// （`Seq` 升序），因此 `queuePosition` 就是真实排队位置。
        /// </summary>
        public static List<SealedOrderView> PlayerSealedOrders()
        {
            lock (s_Lock)
            {
                return BuildPlayerSealedOrderViews();
            }
        }

        /// <summary>构造玩家封单行（调用方必须已持有 s_Lock）。</summary>
        private static List<SealedOrderView> BuildPlayerSealedOrderViews()
        {
            List<SealedOrderView> rows = new List<SealedOrderView>();
            bool cancelable = SealedCancelable(ComputeAuctionPhase());
            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null)
                {
                    continue;
                }

                AddPlayerSealedRows(rows, asset, asset.SealedBuyOrders, "buy", cancelable);
                AddPlayerSealedRows(rows, asset, asset.SealedSellOrders, "sell", cancelable);
            }

            return rows;
        }

        /// <summary>把某个方向的队列里**玩家自己的**那几笔追加成快照行。</summary>
        private static void AddPlayerSealedRows(
            List<SealedOrderView> rows,
            MarketAsset asset,
            List<SealedOrder> queue,
            string side,
            bool cancelable)
        {
            if (queue == null || queue.Count == 0)
            {
                return;
            }

            List<SealedOrder> ordered = SealedOrderRules.TimeOrder(queue);
            for (int i = 0; i < ordered.Count; i++)
            {
                SealedOrder order = ordered[i];
                if (order == null || order.Owner != SealedOwner.Player || order.Quantity <= 0)
                {
                    continue;
                }

                SealedOrderView view = new SealedOrderView();
                view.OrderId = order.Id;
                view.AssetId = asset.Id;
                view.Symbol = asset.Symbol;
                view.Side = side;
                view.Quantity = order.Quantity;
                view.Price = order.Price;
                // 排队位置含市民（市民也真实占位），因此它就是"我排在第几"。
                view.QueuePosition = i + 1;
                view.PlacedDay = order.PlacedDay;
                view.Cancelable = cancelable;
                rows.Add(view);
            }
        }

        /// <summary>
        /// 某标的某方向的封单队列**深拷贝**（只读诊断 / 单测口径；改它不会影响运行态）。
        /// 快照不走这里 —— 快照只出聚合键，不随标的数量膨胀。
        /// </summary>
        public static List<SealedOrder> SealedOrderQueue(string assetId, SealedSide side)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return new List<SealedOrder>();
                }

                return SealedOrderRules.Clone(
                    side == SealedSide.Buy ? asset.SealedBuyOrders : asset.SealedSellOrders);
            }
        }

        /// <summary>
        /// 每 tick 驱动（**行情之前**）：市民抢单意图在板上时转成市民封单。
        ///
        /// 为什么放在行情**之前**：入队判断应该用"玩家此刻看到的板价"
        /// （= 上一拍的收盘价），否则同一拍里价格先被行情推走，市民就永远挂不上板；
        /// 撮合（需要本拍价格）和过期清理则放在行情之后，见 <see cref="SealedTickPost"/>。
        /// </summary>
        private static void SealedTickPre(CityMetrics metrics)
        {
            if (metrics == null || !SealedOrdersActive())
            {
                return;
            }

            GenerateCitizenSealedOrders(metrics);
        }

        /// <summary>
        /// 每 tick 驱动（**行情之后**）：
        ///
        /// * 涨跌幅限制**不生效** ⇒ 立即撤掉全部封单并归还（断言⑨，设计 §二 第一原则）；
        /// * 超过 <see cref="MaxSealedDays"/> ⇒ 自动撤单（断言⑥，设计 §三 ④）；
        /// * 价格**离开**涨跌停 ⇒ 次日开盘按时间优先撮合（每日限额，断言④ / 设计 §三 ③）。
        ///
        /// 顺序不可颠倒：先清理过期的，再撮合 —— 否则同一拍里"该撤的单"会被先放掉一部分。
        /// </summary>
        private static void SealedTickPost(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            if (!SealedOrdersActive())
            {
                CancelAllSealedOrders("the daily price limit is disabled");
                s_SealedLastMatchDay = -1;
                s_SealedLastCitizenDay = -1;
                return;
            }

            ExpireSealedOrders(metrics.DayIndex);
            MatchSealedOrders(metrics);
        }

        /// <summary>
        /// 撤掉**全部**封单（切自由市场 / 幅度归零 / ResetAll 用）。
        ///
        /// 「归还」的含义：玩家冻结的资金随队列清空自动解冻（<see cref="SyncSealedFreeze"/> 按总额重算）；
        /// 市民冻结的持仓本来只是额度占位（没有真扣股数），队列清空即恢复。
        /// </summary>
        private static void CancelAllSealedOrders(string reason)
        {
            int removed = 0;
            bool changed = false;
            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null)
                {
                    continue;
                }

                int count = (asset.SealedBuyOrders == null ? 0 : asset.SealedBuyOrders.Count)
                    + (asset.SealedSellOrders == null ? 0 : asset.SealedSellOrders.Count);
                if (count <= 0)
                {
                    continue;
                }

                SealedOrderRules.Clear(asset);
                removed += count;
                changed = true;
            }

            if (!changed)
            {
                return;
            }

            SyncSealedFreeze();
            s_Revision += 1;
            s_StatusMessage = "Sealed orders cancelled (" + reason + ")";
            ModDiagnostics.Info("Sealed orders cancelled: " + removed.ToString() + " order(s), reason=" + reason);
        }

        /// <summary>
        /// 超过 <see cref="MaxSealedDays"/> 的封单自动撤单（设计 §三 ④ / 断言⑥）。
        /// 返回被撤掉的笔数。
        /// </summary>
        private static int ExpireSealedOrders(int dayIndex)
        {
            int maxDays = s_MaxSealedDays;
            int removed = 0;
            bool changed = false;
            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null)
                {
                    continue;
                }

                int before = removed;
                removed += ExpireSealedQueue(asset.SealedBuyOrders, dayIndex, maxDays);
                removed += ExpireSealedQueue(asset.SealedSellOrders, dayIndex, maxDays);
                if (removed != before)
                {
                    SealedOrderRules.Refresh(asset);
                    changed = true;
                }
            }

            if (changed)
            {
                SyncSealedFreeze();
                s_Revision += 1;
                ModDiagnostics.Info("Sealed orders expired after " + maxDays.ToString()
                    + " day(s): " + removed.ToString() + " order(s)");
            }

            return removed;
        }

        /// <summary>把一个队列里过期的条目删掉（玩家冻结随队列总额一起释放）。</summary>
        private static int ExpireSealedQueue(List<SealedOrder> queue, int dayIndex, int maxDays)
        {
            if (queue == null || queue.Count == 0)
            {
                return 0;
            }

            int removed = 0;
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                if (!SealedOrderRules.IsExpired(queue[i], dayIndex, maxDays))
                {
                    continue;
                }

                ModDiagnostics.Info("Sealed order expired id=" + (queue[i] == null ? "<null>" : queue[i].Id)
                    + " placedDay=" + (queue[i] == null ? -1 : queue[i].PlacedDay).ToString()
                    + " day=" + dayIndex.ToString());
                queue.RemoveAt(i);
                removed += 1;
            }

            return removed;
        }

        /// <summary>
        /// 市民封单生成（设计 §三 ① / ②：「抢单意图在触及涨跌停时转入封单队列」）。
        ///
        /// 数据源只用**情绪线的公开只读口径**（`LastHerdMarket` / `LastPanicMarket`）与市民资金流，
        /// 绝不回写 cityMood / CitizenWeight / pendingDemand（那是情绪线的地盘）。
        /// 每个游戏日只生成一次：否则每 5 分钟一拍、一拍一笔，封单会在一天内堆到天文数字。
        /// </summary>
        private static void GenerateCitizenSealedOrders(CityMetrics metrics)
        {
            int day = metrics.DayIndex;
            if (s_SealedLastCitizenDay == day)
            {
                return;
            }

            if (s_CitizenFlow == null || s_CitizenFlow.CitizenHoldingsValue <= 0.000001d)
            {
                // 市民资金流未接入（CI 未桥接）⇒ 没有可用额度，一单都挂不出来。
                return;
            }

            double participation = ClampSealed(s_CitizenFlow.ParticipationRate, 0d, 1d);
            if (participation <= 0.000001d)
            {
                return;
            }

            double panic = ClampSealed(s_Market.LastPanicMarket, 0d, 1d);
            double herd = ClampSealed(s_Market.LastHerdMarket, -1d, 1d);

            // 追买力度：从众为正才抢买，恐慌时打折（恐慌里没人抢涨停）。
            double buyForce = ClampSealed(herd, 0d, 1d) * (1d - 0.70d * panic);
            // 抛售力度：恐慌 + 从众为负（利空抢卖）叠加。
            double sellForce = ClampSealed(panic + Math.Max(0d, -herd), 0d, 1d);
            if (buyForce <= 0.000001d && sellForce <= 0.000001d)
            {
                return;
            }

            double activeLimit = ActivePriceLimit;
            bool queuedAnything = false;
            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null || asset.Suspended || asset.Delisted)
                {
                    continue;
                }

                // 期货不参与股票式的板（沿用集合竞价对期货的口径）。
                if (asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                if (asset.Price <= 0.000001d)
                {
                    continue;
                }

                double multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;
                string error;

                // ① 涨停 ⇒ 市民抢买 ⇒ 封单
                if (buyForce > 0.000001d && asset.IsLimitUp(activeLimit))
                {
                    double limitUp = asset.LimitUpPrice(activeLimit);
                    int buyQuantity = CitizenSealedQuantity(
                        asset.CitizenHoldingValue * kCitizenSealedNotionalFraction * participation * buyForce,
                        limitUp * multiplier);
                    if (buyQuantity > 0)
                    {
                        if (PlaceCitizenSealedOrderAt(asset.Id, SealedSide.Buy, buyQuantity, day, out error))
                        {
                            queuedAnything = true;
                            ModDiagnostics.Info("Citizen sealed buy queued: " + asset.Id
                                + " x " + buyQuantity.ToString() + " (herd-driven herd=" + herd.ToString("0.##") + ")");
                        }
                        else
                        {
                            ModDiagnostics.Info("Citizen sealed buy skipped: " + asset.Id + " " + error);
                        }
                    }
                }

                // ② 跌停 ⇒ 市民恐慌抛售 ⇒ 封单
                if (sellForce > 0.000001d && asset.IsLimitDown(activeLimit))
                {
                    double sellable = CitizenSellableForOrders(asset);
                    int sellQuantity = CitizenSealedQuantity(
                        (sellable > 0d ? sellable : 0d) * kCitizenSealedShareFraction * participation * sellForce,
                        1d);
                    if (sellQuantity > 0)
                    {
                        if (PlaceCitizenSealedOrderAt(asset.Id, SealedSide.Sell, sellQuantity, day, out error))
                        {
                            queuedAnything = true;
                            ModDiagnostics.Info("Citizen sealed sell queued: " + asset.Id
                                + " x " + sellQuantity.ToString() + " (panic-driven panic=" + panic.ToString("0.##") + ")");
                        }
                        else
                        {
                            ModDiagnostics.Info("Citizen sealed sell skipped: " + asset.Id + " " + error);
                        }
                    }
                }
            }

            // 每个游戏日只"吃掉"一次生成机会：真的挂出了单子才打上当日标记，
            // 否则（这一拍没有任何标的在板上）下一拍继续尝试 —— 不会被一次空扫描锁死一整天。
            if (queuedAnything)
            {
                s_SealedLastCitizenDay = day;
            }
        }

        /// <summary>市民封单数量换算（预算 / 单价 ⇒ 股数），不足 1 股不挂、超上限夹取。</summary>
        private static int CitizenSealedQuantity(double budget, double unitPrice)
        {
            if (budget <= 0.000001d || unitPrice <= 0.000001d)
            {
                return 0;
            }

            double quantity = budget / unitPrice;
            if (quantity < 1d)
            {
                return 0;
            }

            if (quantity > kCitizenSealedMaxQuantity)
            {
                quantity = kCitizenSealedMaxQuantity;
            }

            return (int)Math.Round(quantity);
        }

        /// <summary>
        /// 「价格离开涨跌停 ⇒ 次日开盘按时间优先撮合」（设计 §三 ③ / 断言④）。
        ///
        /// 闸门：
        /// * 每个游戏日**只跑一次**（`s_SealedLastMatchDay`）—— 每日限额的前提；
        /// * 启用了交易时段限制时，要等本日开盘撮合时刻（09:30）之后；
        ///   未连接时钟时，每个游戏日的第一拍即视为开盘（与"不限时段 ⇒ 随时可交易"一致）；
        /// * 价格**仍在板上**的标的不撮合：涨停时买封单没有对手盘，跌停时卖封单同理。
        /// </summary>
        private static void MatchSealedOrders(CityMetrics metrics)
        {
            int day = metrics.DayIndex;
            if (s_SealedLastMatchDay == day)
            {
                return;
            }

            if (s_ClockReady && s_TradingSessions != null && s_TradingSessions.Enabled
                && s_ClockMinutes < kSealedOpenMinute)
            {
                return;
            }

            s_SealedLastMatchDay = day;

            double activeLimit = ActivePriceLimit;
            if (activeLimit <= 0d)
            {
                return;
            }

            bool filled = false;
            int matched = 0;
            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset asset = assets[i];
                if (asset == null || asset.Suspended || asset.Delisted)
                {
                    continue;
                }

                // 买封单：价格离开涨停（跌回板内）才有对手盘。
                if (!asset.IsLimitUp(activeLimit))
                {
                    int buyMatched;
                    filled |= FillSealedQueue(asset, SealedSide.Buy, out buyMatched);
                    matched += buyMatched;
                }

                // 卖封单：价格离开跌停（涨回板内）才有对手盘。
                if (!asset.IsLimitDown(activeLimit))
                {
                    int sellMatched;
                    filled |= FillSealedQueue(asset, SealedSide.Sell, out sellMatched);
                    matched += sellMatched;
                }
            }

            if (!filled)
            {
                return;
            }

            s_Market.RefreshMarketIndex();
            s_Revision += 1;
            s_StatusMessage = "Sealed orders matched " + matched.ToString() + " share(s) at the open";
            ModDiagnostics.Info("Sealed match day=" + day.ToString() + " matched=" + matched.ToString());
        }

        /// <summary>
        /// 撮合单个标的的单个方向：**时间优先**（`Seq` 升序），受当日限额约束。
        /// 返回是否产生了成交；<paramref name="matched"/> 为成交股数。
        ///
        /// 成交价取当前盘口（买按卖一、卖按买一），与市价单完全同一口径
        /// （集合竞价用的是"开盘价一次性成交"，封单是"价格离开板后按理排队吃单"，两者不同）。
        /// </summary>
        private static bool FillSealedQueue(MarketAsset asset, SealedSide side, out int matched)
        {
            matched = 0;
            List<SealedOrder> queue = side == SealedSide.Buy ? asset.SealedBuyOrders : asset.SealedSellOrders;
            int sealedVolume = SealedOrderRules.TotalVolume(queue);
            int budget = SealedOrderRules.DailyMatchLimit(sealedVolume);
            if (budget <= 0)
            {
                return false;
            }

            List<SealedOrder> ordered = SealedOrderRules.TimeOrder(queue);
            bool filled = false;
            for (int i = 0; i < ordered.Count && budget > 0; i++)
            {
                SealedOrder order = ordered[i];
                int quantity = Math.Min(SealedOrderRules.Remaining(order), budget);
                if (quantity <= 0)
                {
                    continue;
                }

                double price = side == SealedSide.Buy ? asset.BestAsk : asset.BestBid;
                if (price <= 0.000001d)
                {
                    break;
                }

                bool ok = order.Owner == SealedOwner.Player
                    ? FillPlayerSealedOrder(order, quantity, price, asset)
                    : FillCitizenSealedOrder(order, quantity, price, asset);
                if (!ok)
                {
                    // 被拒（例如保证金不够）⇒ 出队，冻结随队列总额一起释放，绝不"钱冻着、单不成交"。
                    queue.Remove(order);
                    SealedOrderRules.Refresh(asset);
                    SyncSealedFreeze();
                    continue;
                }

                order.Quantity -= quantity;
                matched += quantity;
                budget -= quantity;
                if (order.Quantity <= 0)
                {
                    queue.Remove(order);
                }

                filled = true;
            }

            SealedOrderRules.Refresh(asset);
            SyncSealedFreeze();
            return filled;
        }

        /// <summary>
        /// 落地一笔**玩家**封单成交：按比例解冻 → 以成交价走真实开仓（与集合竞价成交同一条通道）。
        /// </summary>
        private static bool FillPlayerSealedOrder(
            SealedOrder order,
            int quantity,
            double price,
            MarketAsset asset)
        {
            if (order == null || asset == null || quantity <= 0)
            {
                return false;
            }

            int remaining = SealedOrderRules.Remaining(order);
            if (quantity > remaining)
            {
                quantity = remaining;
            }

            if (quantity <= 0)
            {
                return false;
            }

            // 按**剩余量**的比例释放冻结（多次部分成交也不会漏解冻 / 多解冻）。
            double release = remaining > 0 ? order.FrozenAmount * (quantity / (double)remaining) : order.FrozenAmount;
            order.FrozenAmount -= release;
            if (order.FrozenAmount < 0d)
            {
                order.FrozenAmount = 0d;
            }

            SyncSealedFreeze();

            OrderRequest request = new OrderRequest();
            request.AssetId = order.AssetId;
            request.Side = order.Side == SealedSide.Buy ? OrderSide.Long : OrderSide.Short;
            request.Quantity = quantity;
            request.Leverage = order.Leverage < 1d ? 1d : order.Leverage;
            request.LimitPrice = price;

            // 杠杆在入队时已经校验过，这里只放宽"上限"以免监管中途收紧把有效封单判死。
            double maxLeverage = Math.Max(s_LeverageCap, request.Leverage);
            double walletDelta;
            string error;
            if (!s_Trading.PlaceMarketOrderAtPrice(
                request,
                asset,
                maxLeverage,
                s_Market.TickIndex,
                s_Market.DayIndex,
                s_Options.Fees,
                s_StampDutyPercent,
                price,
                out walletDelta,
                out error))
            {
                s_StatusMessage = "Sealed fill rejected (" + order.Symbol + "): " + error;
                ModDiagnostics.Info("Sealed fill rejected order=" + order.Id + " reason=" + error);
                return false;
            }

            s_PendingWalletDelta += walletDelta;
            // 与集合竞价 / 市价单同一口径：真实成交名义额入账（龙虎榜「你的席位」数据源）。
            NotePlayerTradeNotional(price * quantity * asset.Multiplier);
            LogLastFill(asset, "sealed");
            s_Trading.MarkToMarket(asset);
            return true;
        }

        /// <summary>
        /// 落地一笔**市民**封单成交（与 <see cref="FillCitizenAuctionOrder"/> 同一口径：
        /// 调整市民在该标的上的聚合持仓市值，下一拍的分布逻辑会把它折算成股数并进冻结桶）。
        /// </summary>
        private static bool FillCitizenSealedOrder(
            SealedOrder order,
            int quantity,
            double price,
            MarketAsset asset)
        {
            if (order == null || asset == null || quantity <= 0)
            {
                return false;
            }

            double multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;
            double notional = price * quantity * multiplier;
            // ===== 资金池记账（第二轮审计 P0-2②）=====
            // 事故：本方法过去只改 CitizenHoldingValue、**从不扣现金** ⇒ 市民在涨停板上
            // 抢到的封单成交是"白拿"（探针实测：现金 300 万 → 300 万、持仓市值 +10 万），
            // 而且守恒核对看不到（TickBuyValue 也没记）。现在统一走
            // s_Market.SettleCitizenTradeNotional：买 = 支出（不足则缩量入账）、卖 = 收入（扣手续费）。
            // 资金池未启用 ⇒ 原样返回、不动现金 ⇒ 旧行为逐位不变。
            if (order.Side == SealedSide.Buy)
            {
                double paid = s_Market.SettleCitizenTradeNotional(notional);
                asset.CitizenHoldingValue += paid;
            }
            else
            {
                s_Market.SettleCitizenTradeNotional(-notional);
                asset.CitizenHoldingValue -= notional;
                if (asset.CitizenHoldingValue < 0d)
                {
                    asset.CitizenHoldingValue = 0d;
                }
            }

            if (double.IsNaN(asset.CitizenHoldingValue) || double.IsInfinity(asset.CitizenHoldingValue))
            {
                asset.CitizenHoldingValue = 0d;
            }

            return true;
        }

        /// <summary>把值夹进 [lo, hi]（封单线的本地工具；不依赖集合竞价线的工具函数）。</summary>
        private static double ClampSealed(double value, double lo, double hi)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return lo;
            }

            if (value < lo)
            {
                return lo;
            }

            if (value > hi)
            {
                return hi;
            }

            return value;
        }

        /// <summary>封单跨日撮合的"开盘时刻"（09:30，与集合竞价的开盘撮合同一时刻）。</summary>
        private const int kSealedOpenMinute = 9 * 60 + 30;

        /// <summary>
        /// 清零封单状态（新城市 / 读档前的归位）：队列、序号、日闸、最长挂单天数一起复位。
        /// 队列本体挂在标的上，`s_Market` 换新后本来就是空的，这里仍显式清一遍以防万一。
        /// </summary>
        private static void ResetSealedState()
        {
            s_SealedSeq = 1;
            s_SealedLastMatchDay = -1;
            s_SealedLastCitizenDay = -1;
            s_MaxSealedDays = SealedOrderRules.kDefaultMaxSealedDays;
            IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                SealedOrderRules.Clear(assets[i]);
            }

            SyncSealedFreeze();
        }

        /// <summary>
        /// 封单状态**导出**：把每个标的的封单队列写进它的 <see cref="AssetStateData"/>
        /// （设计 §二「进存档（AssetStateData 同名字段，schema 不变，null 安全）」）。
        ///
        /// 为什么不放在 `MarketEngine.ExportState` 里：封单是交易所层的记账（资金 / 持仓 / 撮合
        /// 都在 ExchangeStore），行情引擎只负责价格。放在这里 ⇒ 不需要改 MarketEngine，
        /// 也就不会和「情绪线 / 指数线」的改动冲突。
        /// </summary>
        private static void ExportSealedState(ExchangeStateData state)
        {
            if (state == null || state.Assets == null)
            {
                return;
            }

            for (int i = 0; i < state.Assets.Count; i++)
            {
                AssetStateData data = state.Assets[i];
                if (data == null || string.IsNullOrEmpty(data.Id))
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(data.Id);
                if (asset == null)
                {
                    continue;
                }

                SealedOrderRules.Refresh(asset);
                List<SealedOrder> orders = new List<SealedOrder>();
                orders.AddRange(SealedOrderRules.Clone(asset.SealedBuyOrders));
                orders.AddRange(SealedOrderRules.Clone(asset.SealedSellOrders));
                data.SealedOrders = orders;
                data.SealedBuyVolume = asset.SealedBuyVolume;
                data.SealedSellVolume = asset.SealedSellVolume;
                data.SealedBuyCitizen = asset.SealedBuyCitizen;
                data.SealedBuyPlayer = asset.SealedBuyPlayer;
                data.SealedSellCitizen = asset.SealedSellCitizen;
                data.SealedSellPlayer = asset.SealedSellPlayer;
                data.SealedDay = asset.SealedDay;
            }
        }

        /// <summary>
        /// 封单状态**读回**（设计 §五 ⑪：封单数量与归属必须跨存档保留）。
        ///
        /// 旧档（本次新增之前）里 `SealedOrders` 为 <c>null</c> ⇒ 安全默认（没有封单），
        /// 既不抛异常，也不会清掉持仓 / 行情 / 挂单等既有数据。
        /// 冻结资金**不**从存档读标量，而是按恢复后的队列重算（队列是唯一事实来源）。
        /// </summary>
        private static void ImportSealedState(ExchangeStateData state)
        {
            ResetSealedState();
            if (state == null || state.Assets == null)
            {
                return;
            }

            for (int i = 0; i < state.Assets.Count; i++)
            {
                AssetStateData data = state.Assets[i];
                if (data == null || string.IsNullOrEmpty(data.Id))
                {
                    continue;
                }

                MarketAsset asset = s_Market.FindAsset(data.Id);
                if (asset == null)
                {
                    continue;
                }

                asset.SealedBuyOrders = new List<SealedOrder>();
                asset.SealedSellOrders = new List<SealedOrder>();
                if (data.SealedOrders != null)
                {
                    for (int k = 0; k < data.SealedOrders.Count; k++)
                    {
                        SealedOrder order = data.SealedOrders[k];
                        if (order == null || order.Quantity <= 0)
                        {
                            continue;
                        }

                        // 时间优先序号按**数组顺序**重编（存档顺序就是排队顺序）。
                        // ⚠️ id 保留存档里的原值：若按"有效笔数"续号，撤过单的队列
                        // （例如只剩 S1 / S3）续出 S3 会与已存在的 id 撞车 ⇒ 撤单撤错单。
                        if (string.IsNullOrEmpty(order.Id))
                        {
                            order.Id = "S" + s_SealedSeq.ToString();
                        }

                        order.Seq = s_SealedSeq;
                        s_SealedSeq += 1;
                        int numericId;
                        if (order.Id.Length > 1
                            && int.TryParse(order.Id.Substring(1), out numericId)
                            && numericId >= s_SealedSeq)
                        {
                            s_SealedSeq = numericId + 1;
                        }
                        order.AssetId = asset.Id;
                        order.Symbol = asset.Symbol;
                        if (order.Price <= 0.000001d || double.IsNaN(order.Price) || double.IsInfinity(order.Price))
                        {
                            order.Price = asset.Price;
                        }

                        if (order.Leverage < 1d)
                        {
                            order.Leverage = 1d;
                        }

                        if (order.Multiplier <= 0d || double.IsNaN(order.Multiplier))
                        {
                            order.Multiplier = asset.Multiplier > 0d ? asset.Multiplier : 1d;
                        }

                        // 市民封单不冻结真实资金；脏存档里的负数 / NaN 一律归零。
                        order.FrozenAmount = order.Owner == SealedOwner.Player
                            && order.FrozenAmount > 0d
                            && !double.IsNaN(order.FrozenAmount)
                            && !double.IsInfinity(order.FrozenAmount)
                                ? order.FrozenAmount
                                : 0d;
                        if (order.PlacedDay < 0)
                        {
                            order.PlacedDay = s_Market.DayIndex;
                        }

                        if (order.Side == SealedSide.Buy)
                        {
                            asset.SealedBuyOrders.Add(order);
                        }
                        else
                        {
                            asset.SealedSellOrders.Add(order);
                        }
                    }
                }

                SealedOrderRules.Refresh(asset);
            }

            SyncSealedFreeze();

            // 第一原则：读档后如果涨跌幅限制不生效（自由市场），封单不能留着。
            if (!SealedOrdersActive())
            {
                CancelAllSealedOrders("the daily price limit is disabled after load");
            }
        }

        /// <summary>Contract 31 v1.0: read-only diagnostic entry for the T+N citizen freeze.
        /// The AGGREGATE number here is the sum of the three buckets (contract 34 v1.0); the
        /// per-bucket detail stays out of the snapshot, so the contract only grows by the 8
        /// aggregate keys registered by <see cref="GetCitizenTierSnapshot"/>.</summary>
        public static void GetCitizenFreezeStats(string assetId, out double heldShares, out double frozenShares, out int settleDay)
        {
            heldShares = 0d;
            frozenShares = 0d;
            settleDay = -1;
            if (string.IsNullOrEmpty(assetId) || s_Market == null)
            {
                return;
            }

            MarketAsset asset = s_Market.FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            heldShares = asset.CitizenHeldShares;
            frozenShares = asset.CitizenFrozenShares;
            settleDay = asset.CitizenFrozenSettleDay;
        }

        /// <summary>Contract 32 v1.0: read-only three-tier weights for the diagnostics/tests.
        /// Weights are not exposed per instrument in the snapshot (only the 8 aggregate values are).</summary>
        public static void GetCitizenTierWeights(string assetId, out double retail, out double affluent, out double institution)
        {
            retail = 0d;
            affluent = 0d;
            institution = 0d;
            if (string.IsNullOrEmpty(assetId) || s_Market == null)
            {
                return;
            }

            MarketAsset asset = s_Market.FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            retail = asset.CitizenRetailWeight;
            affluent = asset.CitizenAffluentWeight;
            institution = asset.CitizenInstitutionWeight;
        }

        /// <summary>Contract 34 v1.0: read-only three-tier **market value** for one asset.
        /// `*Value` = 该桶持仓股数 × 当前价；`*FrozenValue` = 该桶冻结股数 × 当前价。
        /// 逐标的入口只给诊断 / 单测用 —— 快照里放的是 8 个**聚合**键，
        /// 因此键数不会随标的数量膨胀。</summary>
        public static void GetCitizenTierSnapshot(string assetId,
            out double retailValue, out double affluentValue, out double institutionValue,
            out double retailFrozenValue, out double affluentFrozenValue, out double institutionFrozenValue)
        {
            retailValue = 0d;
            affluentValue = 0d;
            institutionValue = 0d;
            retailFrozenValue = 0d;
            affluentFrozenValue = 0d;
            institutionFrozenValue = 0d;
            if (string.IsNullOrEmpty(assetId) || s_Market == null)
            {
                return;
            }

            MarketAsset asset = s_Market.FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            double price = asset.Price > 0d ? asset.Price : 0d;
            if (price <= 0d)
            {
                return;
            }

            double retailWeight;
            double affluentWeight;
            double institutionWeight;
            MarketEngine.NormalizeTierWeights(asset, out retailWeight, out affluentWeight, out institutionWeight);

            double heldShares = asset.CitizenHeldShares > 0d ? asset.CitizenHeldShares : 0d;
            retailValue = heldShares * retailWeight * price;
            affluentValue = heldShares * affluentWeight * price;
            institutionValue = heldShares * institutionWeight * price;
            retailFrozenValue = asset.CitizenFrozenSharesRetail * price;
            affluentFrozenValue = asset.CitizenFrozenSharesAffluent * price;
            institutionFrozenValue = asset.CitizenFrozenSharesInstitution * price;
        }

        /// <summary>
        /// **5% 持股锁定的逐标的诊断口径**（单测 / 诊断用；快照只下发聚合 9 键）。
        ///
        /// * `*LockUntilDay` = 该桶锁定到期日（-1 = 未举牌 / 已解锁；&lt; 当前日 = 已解锁）；
        /// * `*Percent` = 该桶持股 ÷ **总股本** × 100（"以桶代主体"的占比口径）。
        /// </summary>
        public static void GetBlockHolderLockStats(
            string assetId,
            out int retailLockUntilDay,
            out int affluentLockUntilDay,
            out int institutionLockUntilDay,
            out double retailPercent,
            out double affluentPercent,
            out double institutionPercent)
        {
            retailLockUntilDay = -1;
            affluentLockUntilDay = -1;
            institutionLockUntilDay = -1;
            retailPercent = 0d;
            affluentPercent = 0d;
            institutionPercent = 0d;
            if (string.IsNullOrEmpty(assetId) || s_Market == null)
            {
                return;
            }

            MarketAsset asset = s_Market.FindAsset(assetId);
            if (asset == null)
            {
                return;
            }

            retailLockUntilDay = BlockHolderLockRules.LockUntilDayOf(asset, CitizenTier.Retail);
            affluentLockUntilDay = BlockHolderLockRules.LockUntilDayOf(asset, CitizenTier.Affluent);
            institutionLockUntilDay = BlockHolderLockRules.LockUntilDayOf(asset, CitizenTier.Institution);
            retailPercent = BlockHolderLockRules.BucketSharePercent(asset, CitizenTier.Retail);
            affluentPercent = BlockHolderLockRules.BucketSharePercent(asset, CitizenTier.Affluent);
            institutionPercent = BlockHolderLockRules.BucketSharePercent(asset, CitizenTier.Institution);
        }

        /// <summary>
        /// 公开查询：**该标的此刻是否有桶处于 5% 持股锁定期**（界面 / 诊断 / 单测用）。
        /// 玩家仓位永不受影响（玩家走 Position，不进三桶）。
        /// </summary>
        public static bool IsBlockHolderLocked(string assetId)
        {
            if (string.IsNullOrEmpty(assetId) || s_Market == null)
            {
                return false;
            }

            return BlockHolderLockRules.AnyLocked(s_Market.FindAsset(assetId), s_Market.DayIndex);
        }

        /// <summary>Contract 29 v1.0: does this asset trade the night session?</summary>
        private static bool IsFuturesAsset(MarketAsset asset)
        {
            return asset != null && asset.Kind == AssetKind.Futures;
        }

        /// <summary>
        /// 时段闸门：非交易时段返回 true 并写出拒绝原因（供界面直接显示）。
        /// 未推入时钟 / 未启用时段限制时**永远放行**（零限制）。
        /// </summary>
        private static bool RejectIfOutsideTradingHours(string action, out string error, bool isFutures = false)
        {
            error = string.Empty;

            // ===== 静默降级改为显式（玩家实测 bug 的加固）=====
            // 时钟未就绪时闸门会**全放行**（为"开局不误拒单"）。过去这是静默的，
            // 于是"限制时段外仍能交易"完全无法定位 —— 现在打一条 warning（只一次）+ 一条诊断。
            if (!s_ClockReady)
            {
                if (TradingSessionRules.ShouldWarnClockNotReady(s_ClockReady, s_ClockNotReadyWarned))
                {
                    s_ClockNotReadyWarned = true;
                    ModDiagnostics.Info(
                        "WARNING: Trading hours gate is INACTIVE because the game clock is not ready yet"
                        + " (orders are NOT restricted). "
                        + DescribeTradingSessionForLog(action, "skipped(clock not ready)"));
                }

                return false;
            }

            if (!s_TradingSessions.Enabled)
            {
                // 显式记录"是玩家自己关掉的"，与"时钟没连上"区分开（仅在开关状态变化时打一条）。
                if (!s_DisabledLogged)
                {
                    s_DisabledLogged = true;
                    ModDiagnostics.Info(
                        "Trading hours: DISABLED by setting -> "
                        + DescribeTradingSessionForLog(action, "skipped(disabled)"));
                }

                return false;
            }

            // Contract 29 v1.0: futures may trade the night session; stocks and funds cannot.
            int state = TradingSessionRules.EvaluateForAsset(
                s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes, isFutures);
            if (state == TradingSessionRules.StateTrading || state == TradingSessionRules.StateNight)
            {
                return false;
            }

            error = TradingSessionRules.RejectReason(
                s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes);
            ModDiagnostics.Info(action + " rejected: outside trading hours ("
                + TradingSessionRules.DescribeState(s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes)
                + ") | " + DescribeTradingSessionForLog(action, "rejected"));
            return true;
        }

        /// <summary>
        /// 交易时段闸门的**单行诊断**：一条日志即可定位"闸门为什么没生效"。
        ///
        /// 覆盖：时钟是否就绪、星期、当天分钟数、开关、两段时段起止、
        /// 本次判定结果与（拒绝时）原因。
        ///
        /// v0.5.5：日志里的 `closeOnWeekends=` 换成 `tradingDays=everyDay` ——
        /// 周末休市已取消，继续打印那个**不再生效**的遗留开关只会误导排查。
        /// </summary>
        public static string DescribeTradingSessionForLog(string action, string verdict)
        {
            return string.Format(
                "clockReady={0} dayOfWeek={1} minutes={2} enabled={3} tradingDays=everyDay "
                + "morning={4}-{5} afternoon={6}-{7} state={8} action={9} verdict={10}",
                s_ClockReady,
                TradingSessionRules.WeekdayName(s_ClockDayOfWeek),
                s_ClockMinutes,
                s_TradingSessions.Enabled,
                TradingSessionRules.FormatMinutes(s_TradingSessions.MorningStart),
                TradingSessionRules.FormatMinutes(s_TradingSessions.MorningEnd),
                TradingSessionRules.FormatMinutes(s_TradingSessions.AfternoonStart),
                TradingSessionRules.FormatMinutes(s_TradingSessions.AfternoonEnd),
                s_ClockReady && s_TradingSessions.Enabled
                    ? TradingSessionRules.Evaluate(s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes).ToString()
                    : TradingSessionRules.StateDisabled.ToString(),
                action == null ? "-" : action,
                verdict == null ? "-" : verdict);
        }

        /// <summary>是否允许下单（诊断用；不改任何状态）。</summary>
        public static bool IsTradingHoursClockReady
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ClockReady;
                }
            }
        }

        /// <summary>「时钟未就绪」warning 是否已经打过（诊断用）。</summary>
        public static bool ClockNotReadyWarned
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ClockNotReadyWarned;
                }
            }
        }

        /// <summary>
        /// 把「休市 / 熔断 / 停牌 / 夜盘」翻译成行情引擎的**冻结指令**（契约 §八 v1.2 / v1.3）。
        ///
        /// 语义（与四层闸门**保持一致**，避免同类问题复发）：
        /// <list type="bullet">
        /// <item><description>**熔断**（全市场停）⇒ 全市场冻结价格；</description></item>
        /// <item><description>**交易时段外**（午休 / 收盘 / 开盘前，且**不是**期货夜盘）⇒ 全市场冻结价格；</description></item>
        /// <item><description>**停牌**（单标的）⇒ 只冻结该标的，其他标的照常演化；</description></item>
        /// <item><description>**夜盘**（21:00–02:30）：期货照常交易 ⇒ **全市场不冻结**，但股票/基金没有夜盘，
        /// 逐个加入冻结清单（否则它们的价格会在无人能交易时继续漂移）。</description></item>
        /// </list>
        /// 时钟未就绪 / 时段限制被关闭 ⇒ **不冻结**（与下单闸门"零限制"的口径一致）。
        /// </summary>
        private static void ApplyPriceFreeze()
        {
            s_Market.MarketFrozen = IsPriceFrozenNow();

            List<string> frozen = s_Market.FrozenAssetIds;
            if (frozen == null)
            {
                frozen = new List<string>();
                s_Market.FrozenAssetIds = frozen;
            }

            // Contract 29 v1.0：夜盘只对期货开放，因此非期货标的必须逐个冻结。
            bool nightSession = IsNightSessionNow();

            frozen.Clear();
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || string.IsNullOrEmpty(asset.Id))
                {
                    continue;
                }

                if (asset.Suspended || (nightSession && asset.Kind != AssetKind.Futures))
                {
                    frozen.Add(asset.Id);
                }
            }
        }

        /// <summary>当前是否处于「期货夜盘」时段（时钟未就绪 / 时段限制被关闭时恒 false）。</summary>
        private static bool IsNightSessionNow()
        {
            return s_ClockReady
                && s_TradingSessions.Enabled
                && TradingSessionRules.IsNightSession(s_ClockMinutes);
        }

        /// <summary>
        /// **当前**是否应当全市场冻结价格（休市 或 熔断）—— 按实时状态判定，
        /// 不依赖上一次 tick 缓存的字段（避免"时钟刚变、界面晚一拍"的错觉）。
        ///
        /// 夜盘（21:00–02:30）期货仍可交易 ⇒ **全市场不冻结**；
        /// 该时段内股票/基金的冻结由 <see cref="ApplyPriceFreeze"/> 逐个下发。
        /// </summary>
        private static bool IsPriceFrozenNow()
        {
            if (s_MarketHalted)
            {
                return true;
            }

            if (!s_ClockReady || !s_TradingSessions.Enabled)
            {
                return false;
            }

            if (TradingSessionRules.IsNightSession(s_ClockMinutes))
            {
                return false;
            }

            return !TradingSessionRules.IsTrading(s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes);
        }

        /// <summary>估值回归是否已执行（幂等标记，进存档）。</summary>
        private static int s_ValuationRepairVersion;

        /// <summary>估值回归开关（设置项；默认开）。</summary>
        private static bool s_ValuationRepairEnabled = false;   // 默认关：棘轮护栏已足够，回归是破坏性操作

        /// <summary>由游戏层推入估值回归开关。</summary>
        public static void ConfigureValuationRepair(bool enabled)
        {
            lock (s_Lock)
            {
                s_ValuationRepairEnabled = enabled;
            }
        }

        /// <summary>
        /// 由游戏层推入**锚放松参数**（契约 §十二 v2.0，立即生效）。
        ///
        /// * <paramref name="maxMultiple"/> = **1** ⇒ **完全不放宽**（永久封顶，等于最严行为）；
        /// * <paramref name="perDay"/> = **0** ⇒ 每天不放松（等价于把锚冻结在设立时的价位）。
        /// </summary>
        public static void SetAnchorRelaxation(double perDay, double maxMultiple)
        {
            lock (s_Lock)
            {
                s_Market.AnchorRelaxPerDay = perDay < 0d ? 0d : (perDay > 0.2d ? 0.2d : perDay);
                // 契约 §十二 v2.3：**0 / 负数 = 未设置** ⇒ 回落默认 4，而不是夹成 1。
                // 事故：旧存档缺该字段 ⇒ 0 ⇒ 夹成 1 ⇒ 硬上限=上界 ⇒ 把高于上界的旧价强行拉低（-99.98%）✗
                double resolvedMultiple = maxMultiple <= 0d ? 4d : maxMultiple;
                s_Market.AnchorMaxRelaxMultiple = resolvedMultiple < 1d ? 1d : (resolvedMultiple > 10d ? 10d : resolvedMultiple);
            }
        }

        /// <summary>当前锚放松速度（诊断/断言用）。</summary>
        public static double AnchorRelaxPerDay
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market.AnchorRelaxPerDay;
                }
            }
        }

        /// <summary>当前锚最大放松倍数（诊断/断言用）。</summary>
        public static double AnchorMaxRelaxMultiple
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market.AnchorMaxRelaxMultiple;
                }
            }
        }

        /// <summary>由游戏层推入估值上界倍数（设置项，立即生效）。</summary>
        public static void SetMaxValuationMultiple(double multiple)
        {
            lock (s_Lock)
            {
                double safe = multiple < 1.5d ? 1.5d : (multiple > 200d ? 200d : multiple);
                s_Market.MaxValuationMultiple = safe;
            }
        }

        /// <summary>当前估值上界倍数（界面/诊断用）。</summary>
        public static double MaxValuationMultiple
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market.MaxValuationMultiple;
                }
            }
        }

        /// <summary>
        /// **一次性估值回归**（契约 §十二 v1.7）：读档后（或上界调小后）把超过上界的旧价拉回。
        ///
        /// * **幂等**：靠 <see cref="s_ValuationRepairVersion"/>，同一存档只做一次；
        /// * **不引发强平风暴**：拉回后给所有未平仓持仓**追加一次保证金缓冲**
        ///   （把 MarginUsed 按新价重算，并给一份等于"价差损失"的临时缓冲），
        ///   使原本刚好达线的仓位不会因为一次性回调而被判定爆仓；
        /// * 返回拉回的标的数；开关关闭时直接返回 0（玩家可保留旧价）。
        /// </summary>
        public static int RepairOvervaluedAssets()
        {
            lock (s_Lock)
            {
                if (!s_ValuationRepairEnabled || s_ValuationRepairVersion >= MarketEngine.kValuationRepairVersion)
                {
                    return 0;
                }

                s_ValuationRepairVersion = MarketEngine.kValuationRepairVersion;
                double before = s_Market.MaxValuationMultiple;
                int repaired = s_Market.RepairOvervaluedAssets();

                if (repaired > 0)
                {
                    // 一次性缓冲：按新价重算保证金占用，并把因回调产生的账面损失补回权益口径，
                    // 避免"一次性回调 ⇒ 连环爆仓"（等价于给玩家一个一次性豁免）。
                    s_Trading.MarkToMarket(s_Market);
                    s_ValuationRepairGraceDay = s_Market.DayIndex;

                    ModDiagnostics.Info(string.Format(
                        "Valuation repair: {0} assets pulled back to cap (max ratio {1:0.0} -> {2:0.0})",
                        repaired,
                        s_Market.LastRepairWorstRatio,
                        before));
                    s_StatusMessage = "估值回归：" + repaired + " 个标的已拉回上界（"
                        + before.ToString("0.#") + "× ）";
                    s_Revision += 1;
                }

                return repaired;
            }
        }

        /// <summary>估值回归的强制平仓豁免截止日（含当天）。</summary>
        private static int s_ValuationRepairGraceDay = -1;

        /// <summary>
        /// 估值回归当天是否处于"免强平"窗口。拉回价格会一次性改变保证金比例，
        /// 若不放行，可能把只因一次性回调而达线的仓位全部强平（强平风暴）。
        /// 仅豁免当天，之后恢复正常。
        /// </summary>
        private static bool IsValuationRepairGraceActive(int dayIndex)
        {
            return s_ValuationRepairGraceDay >= 0 && dayIndex <= s_ValuationRepairGraceDay;
        }

        /// <summary>当前是否处于估值回归的免强平窗口（诊断/断言用）。</summary>
        public static bool ValuationRepairGraceActive(int dayIndex)
        {
            lock (s_Lock)
            {
                return IsValuationRepairGraceActive(dayIndex);
            }
        }

        /// <summary>估值回归是否已执行过（诊断用）。</summary>
        public static bool ValuationRepairDone
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ValuationRepairVersion >= MarketEngine.kValuationRepairVersion;
                }
            }
        }

        /// <summary>
        /// **行情推进诊断**（契约 §十二 v1.6）：一条日志回答"今天价格变动主要来自哪一项"。
        /// 由游戏层每游戏日调用一次（节流）。
        /// </summary>
        public static string DescribeMarketDiagnostics(CityMetrics current, bool paused, int maxMovers)
        {
            lock (s_Lock)
            {
                return s_Market.DescribeMarketDiagnostics(current, paused || s_Paused, maxMovers);
            }
        }

        /// <summary>
        /// 当前是否**全市场**价格冻结（休市 或 熔断）。界面据此显示"价格已冻结"。
        /// </summary>
        public static bool PricesFrozen
        {
            get
            {
                lock (s_Lock)
                {
                    return IsPriceFrozenNow();
                }
            }
        }

        /// <summary>是否存在停牌标的（供 AnythingFrozen 与界面标注使用）。</summary>
        private static bool AnySuspendedAsset()
        {
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset != null && asset.Suspended)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 当前是否有**任一**标的被冻结（全市场冻结 / 夜盘股票 / 停牌标的）。界面据此显示"部分标的已冻结"。
        /// </summary>
        public static bool AnyPriceFrozen
        {
            get
            {
                lock (s_Lock)
                {
                    if (IsPriceFrozenNow())
                    {
                        return true;
                    }

                    // 夜盘：期货照常交易，股票/基金被逐个冻结（见 ApplyPriceFreeze）。
                    // 这里按**实时**时钟判定，不依赖上一次 tick 的冻结清单。
                    if (IsNightSessionNow())
                    {
                        for (int i = 0; i < s_Market.Assets.Count; i++)
                        {
                            MarketAsset nightAsset = s_Market.Assets[i];
                            if (nightAsset != null && nightAsset.Kind != AssetKind.Futures)
                            {
                                return true;
                            }
                        }
                    }

                    // 按**实时**停牌状态判定（不依赖上一次 tick 缓存下来的冻结清单，
                    // 否则刚停牌/刚复牌的那一瞬间界面会晚一拍）。
                    for (int i = 0; i < s_Market.Assets.Count; i++)
                    {
                        MarketAsset asset = s_Market.Assets[i];
                        if (asset != null && asset.Suspended)
                        {
                            return true;
                        }
                    }

                    return false;
                }
            }
        }

        /// <summary>
        /// 全市场熔断开关（v1.1 契约）。<paramref name="halted"/> = true 时**全市场停止交易**：
        /// 拒绝一切开仓与平仓，错误文案统一形如 `"Market is halted: &lt;reason&gt;"`。
        ///
        /// 与个股停牌是**两层独立闸门**：熔断是全市场口径、停牌是单标的口径，两者都要检查，
        /// 错误文案可据此区分。唯一的例外与停牌一致：**爆仓强制平仓仍然放行**
        /// （<see cref="FillAction.Liquidation"/> 路径），否则熔断会把触发爆仓的持仓永久锁死、
        /// 反而放大风险敞口。
        /// </summary>
        public static void SetMarketHalted(bool halted, string reason)
        {
            lock (s_Lock)
            {
                s_MarketHalted = halted;
                s_MarketHaltReason = halted
                    ? (string.IsNullOrEmpty(reason) ? "unspecified" : reason)
                    : string.Empty;
                s_StatusMessage = halted
                    ? "Market halted: " + s_MarketHaltReason
                    : "Market halt lifted";
                ModDiagnostics.Info(string.Format(
                    "Regulator market halt={0} reason={1}", halted, s_MarketHaltReason));
                s_Revision += 1;
            }
        }

        /// <summary>全市场是否处于熔断（停止交易）状态。只读回读，便于诊断。</summary>
        public static bool IsMarketHalted
        {
            get
            {
                lock (s_Lock)
                {
                    return s_MarketHalted;
                }
            }
        }

        /// <summary>当前熔断原因；未熔断时为空字符串。</summary>
        public static string MarketHaltReason
        {
            get
            {
                lock (s_Lock)
                {
                    return s_MarketHaltReason;
                }
            }
        }

        /// <summary>
        /// 熔断闸门：返回 true 表示应当拒单（同时把 <paramref name="error"/> 填好）。
        /// 熔断优先级高于个股停牌 —— 全市场层面的原因对玩家更有解释力。
        /// </summary>
        private static void RejectIfHalted(string action, out bool rejected, out string error)
        {
            rejected = false;
            error = string.Empty;
            if (!s_MarketHalted)
            {
                return;
            }

            error = "Market is halted: " + s_MarketHaltReason;
            rejected = true;
            ModDiagnostics.Info(action + " rejected: market is halted");
        }

        /// <summary>
        /// 下发**全市场默认涨跌停幅度**（%）。&lt;= 0 表示不限制。
        ///
        /// 个股实际幅度 = 该默认值 × 标的的涨跌停倍率（<see cref="MarketAsset.PriceLimitRatio"/>）：
        /// 主板 1.0（±10%）、风险警示股 ST 0.5（±5%）、科创创业板 2.0（±20%）。
        /// 因此放宽/收紧政策只需下发一次默认值，即可整体缩放各板块的限制。
        /// </summary>
        public static void SetPriceLimitPercent(double percent)
        {
            lock (s_Lock)
            {
                double percentValue = percent > 0d ? percent : 0d;
                bool changed = Math.Abs(percentValue - (s_MarketPriceLimit * 100d)) > 0.0000001d;
                s_MarketPriceLimit = percentValue / 100d;
                // 把新幅度推入行情引擎：引擎自身的价格演化会被夹在 [前收×(1−limit), 前收×(1+limit)]。
                // 契约 §三十三：自由市场模式下推入的仍是 **0**（= 不限制），配置值只留待恢复时生效。
                PushFreeMarketMode();
                s_Market.ClampAllPricesToLimit();
                // 第一原则（SEALED-ORDER-DESIGN §二）：幅度归零 = 不存在涨跌停 ⇒
                // 已有封单在**切换瞬间**全部撤销并归还冻结资金 / 持仓，绝不留下"无限制却还有封单"。
                if (ActivePriceLimit <= 0d)
                {
                    CancelAllSealedOrders("the daily price limit is disabled");
                    s_SealedLastMatchDay = -1;
                    s_SealedLastCitizenDay = -1;
                }

                ModDiagnostics.Info(string.Format(
                    "Regulator price limit set to {0}%", percentValue));
                if (changed)
                {
                    RecordPolicyChange(
                        "priceLimit",
                        "涨跌停幅度",
                        percentValue > 0d ? percentValue.ToString("0.##") + "%" : "不限");
                }

                s_Revision += 1;
            }
        }

        /// <summary>
        /// 覆盖单个标的的涨跌停倍率（相对全市场默认幅度）。
        /// 例如默认 10% 时设为 0.5 即该股涨跌停 ±5%。倍率 &lt;= 0 时复位为 1。
        /// </summary>
        public static bool SetAssetPriceLimitRatio(string assetId, double ratio)
        {
            lock (s_Lock)
            {
                if (!s_Market.SetAssetPriceLimitRatio(assetId, ratio))
                {
                    return false;
                }

                s_Revision += 1;
                return true;
            }
        }

        /// <summary>把一组标的划入某个板块（并按板块标准倍率设置涨跌停）。返回生效的标的数。</summary>
        public static int SetAssetBoard(string[] assetIds, Board board)
        {
            lock (s_Lock)
            {
                int changed = s_Market.SetBoardLimitRatio(board, assetIds);
                if (changed > 0)
                {
                    s_Revision += 1;
                }

                return changed;
            }
        }

        // ============================================================
        // 风险警示与退市（参照上交所 / 深交所《股票上市规则》第九章）
        //
        // 分工（重要）：
        //   · src\Domain\RiskWarningRules.cs —— **状态机 / 全部阈值 / 纯判定函数**；
        //   · 本段 —— **落地**：改状态、改涨跌停倍率、打情绪冲击、写执行日志、
        //     递增 Revision、存档往返。
        //   · MarketEngine —— 涨跌幅夹取（读 PriceLimitRatio / NoPriceLimit）、
        //     成交量系数（读 RiskState）、情绪冲击（RiskPanicImpulse / RiskHerdImpulse）。
        //   · Delisted（底层"停止交易"标记）—— 价格冻结 / 不进指数 / 不进龙虎榜 / 拒新开仓
        //     全部**沿用既有实现**，本段只负责在终止上市时把它置位。
        //
        // 铁律提醒：**不要**在这里改 SettleMergers / ApproveMerger 的实现。
        // 并购继续直接用 Delisted（不经本状态机），两者共存、互不覆盖。
        // ============================================================

        /// <summary>风险执行日志的最大保留条数（超出丢弃最旧的）。</summary>
        public const int kRiskActionLogMax = 200;

        /// <summary>资金流 / 每拍平均成交量序列的最大保留日数（够覆盖最长窗口 30 日 + 余量）。</summary>
        public const int kRiskFlowHistoryMax = 60;

        /// <summary>风险执行日志（旧 → 新）。玩家手动操作与自动判定共用。</summary>
        private static List<RiskActionRecord> s_RiskActions = new List<RiskActionRecord>();

        /// <summary>
        /// 上一拍各标的的市民真实持股（股），用于算"今日资金净流入"。
        ///
        /// ⚠️ 刻意**不复用** `s_LeaderboardHeldShares`：龙虎榜关闭时 `SettleLeaderboard` 会清空它自己的
        /// 日累计，若共用基线会让资金流判定受"龙虎榜开关"影响 —— 监管判定不该依赖某个展示开关。
        /// </summary>
        private static readonly Dictionary<string, double> s_RiskHeldBaseline =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>风险结算已处理到的游戏日（同一天只结算一次）。</summary>
        private static int s_RiskLastSettledDay = -1;

        /// <summary>
        /// 每个 tick 累加"今日资金净流入名义额"与"今日成交量"。
        /// 必须在 <c>s_Market.ApplyCityTick</c> **之后**调用（要读本拍已更新的持股与成交量）。
        /// </summary>
        private static void AccumulateRiskFlow()
        {
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || string.IsNullOrEmpty(asset.Id))
                {
                    continue;
                }

                // 成交量：每拍成交量（股）。已退市标的不再累计（它的 Volume 恒为 0）。
                if (!asset.Delisted && asset.Volume > 0d)
                {
                    asset.RiskVolumeTodaySum += asset.Volume;
                    asset.RiskVolumeTodayTicks += 1;
                }

                if (asset.Delisted)
                {
                    continue;
                }

                double held = asset.CitizenHeldShares;
                if (double.IsNaN(held) || double.IsInfinity(held))
                {
                    continue;
                }

                double previousHeld;
                if (!s_RiskHeldBaseline.TryGetValue(asset.Id, out previousHeld))
                {
                    // 第一拍只建立基线：否则首日会出现一个虚假的巨量净流入。
                    s_RiskHeldBaseline[asset.Id] = held;
                    continue;
                }

                s_RiskHeldBaseline[asset.Id] = held;
                double delta = held - previousHeld;
                if (double.IsNaN(delta) || double.IsInfinity(delta) || Math.Abs(delta) < 1e-9d)
                {
                    continue;
                }

                // 净持股增加 = 资金净流入（正）；减少 = 净流出（负）。
                asset.RiskFlowTodayNotional += delta * Math.Max(0.0001d, asset.Price);
            }
        }

        /// <summary>
        /// **每日结算**：推进风险警示状态机。每个游戏日只跑一次（由
        /// <see cref="SettleExchangeDaily"/> 调用）。
        ///
        /// 判定顺序（详见 <see cref="RiskWarningRules.Evaluate"/>）：
        ///   交易类退市 → *ST → ST；**只升级不降级**（摘帽必须玩家批准）。
        /// 整理期进度也在这里推进（每日 +1，走满 <see cref="RiskWarningThresholds.DelistingPeriodDays"/> 日 ⇒ 终止上市）。
        /// </summary>
        private static void SettleRiskWarning(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            if (s_RiskLastSettledDay == metrics.DayIndex)
            {
                return;
            }

            s_RiskLastSettledDay = metrics.DayIndex;

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || string.IsNullOrEmpty(asset.Id) || asset.Kind != AssetKind.Stock)
                {
                    continue;
                }

                // 并购退市（Delisted 但 RiskState 仍是 Normal）不归本状态机管。
                if (asset.Delisted && asset.RiskState == RiskWarningState.Normal)
                {
                    continue;
                }

                // ---- ① 归档"今日"样本（资金流比例 + 每拍平均成交量）----
                ArchiveRiskDailySamples(asset);

                // ---- ② 整理期推进 ----
                if (asset.RiskState == RiskWarningState.Delisting)
                {
                    asset.DelistingDayIndex += 1;
                    if (RiskWarningRules.IsDelistingPeriodOver(asset.RiskState, asset.DelistingDayIndex))
                    {
                        ApplyRiskStateLocked(
                            asset,
                            RiskWarningState.Delisted,
                            "退市整理期届满（" + RiskWarningThresholds.DelistingPeriodDays + " 个交易日）",
                            RiskActionKind.TerminateListing,
                            false,
                            metrics.DayIndex);
                        continue;
                    }

                    SyncRiskPriceLimit(asset, metrics.DayIndex);
                }

                // 已终止上市：不再判定（价格已冻结）。
                if (asset.Delisted)
                {
                    continue;
                }

                // ---- ③ 自动判定（只升级不降级）----
                RiskRuleInput input = BuildRiskInput(asset);
                RiskDecision decision;
                if (!RiskWarningRules.Evaluate(input, out decision) || decision == null)
                {
                    continue;
                }

                RiskWarningState current = asset.RiskState;
                // 交易类退市没有 *ST 缓冲：目标就是整理期，直接进。
                if (decision.Target == RiskWarningState.Delisting)
                {
                    if (current == RiskWarningState.Delisting || current == RiskWarningState.Delisted)
                    {
                        continue;
                    }

                    asset.RiskStreak = decision.Streak;
                    ApplyRiskStateLocked(
                        asset,
                        RiskWarningState.Delisting,
                        decision.ReasonText,
                        RiskActionKind.AutoEscalate,
                        false,
                        metrics.DayIndex);
                    continue;
                }

                RiskWarningState target = RiskWarningRules.MoreSevere(current, decision.Target);
                if (target == current)
                {
                    continue;
                }

                asset.RiskStreak = decision.Streak;
                ApplyRiskStateLocked(
                    asset,
                    target,
                    decision.ReasonText,
                    RiskActionKind.AutoEscalate,
                    false,
                    metrics.DayIndex);
            }
        }

        /// <summary>
        /// 把某标的"今日"的资金流比例与每拍平均成交量归档进历史序列，然后清零累加器。
        /// 序列长度上限 <see cref="kRiskFlowHistoryMax"/> 日。
        /// </summary>
        private static void ArchiveRiskDailySamples(MarketAsset asset)
        {
            if (asset.RiskDailyFlowRatios == null)
            {
                asset.RiskDailyFlowRatios = new List<double>();
            }

            if (asset.RiskDailyAvgVolumes == null)
            {
                asset.RiskDailyAvgVolumes = new List<double>();
            }

            // 资金流比例：分母 = 流通市值（市民持股市值），为 0 时退回总市值。
            double denom = asset.CitizenHeldShares > 0.0001d
                ? asset.CitizenHeldShares * Math.Max(0.0001d, asset.Price)
                : asset.MarketCap;
            double ratio = denom > 0.0001d ? asset.RiskFlowTodayNotional / denom : 0d;
            if (double.IsNaN(ratio) || double.IsInfinity(ratio))
            {
                ratio = 0d;
            }

            asset.RiskDailyFlowRatios.Add(ratio);
            while (asset.RiskDailyFlowRatios.Count > kRiskFlowHistoryMax)
            {
                asset.RiskDailyFlowRatios.RemoveAt(0);
            }

            double avgVolume = asset.RiskVolumeTodayTicks > 0
                ? asset.RiskVolumeTodaySum / asset.RiskVolumeTodayTicks
                : 0d;
            if (double.IsNaN(avgVolume) || double.IsInfinity(avgVolume) || avgVolume < 0d)
            {
                avgVolume = 0d;
            }

            asset.RiskDailyAvgVolumes.Add(avgVolume);
            while (asset.RiskDailyAvgVolumes.Count > kRiskFlowHistoryMax)
            {
                asset.RiskDailyAvgVolumes.RemoveAt(0);
            }

            asset.RiskFlowTodayNotional = 0d;
            asset.RiskVolumeTodaySum = 0d;
            asset.RiskVolumeTodayTicks = 0;
        }

        /// <summary>把某标的的行情状态装成规则输入（纯数据，供 <see cref="RiskWarningRules"/> 判定）。</summary>
        private static RiskRuleInput BuildRiskInput(MarketAsset asset)
        {
            RiskRuleInput input = new RiskRuleInput();
            input.AssetId = asset.Id ?? string.Empty;
            input.Symbol = asset.Symbol ?? string.Empty;
            input.Price = asset.Price;
            input.Shares = asset.Shares;
            input.MarketCap = asset.MarketCap;
            input.FloatMarketCap = asset.CitizenHeldShares > 0d
                ? asset.CitizenHeldShares * Math.Max(0d, asset.Price)
                : 0d;

            input.DailyCloses = new List<double>();
            if (asset.DailyCandles != null)
            {
                for (int i = 0; i < asset.DailyCandles.Count; i++)
                {
                    Candle candle = asset.DailyCandles[i];
                    if (candle != null)
                    {
                        input.DailyCloses.Add(candle.Close);
                    }
                }
            }

            // ⚠️ 成交量喂**每拍平均**序列，不是日线蜡烛的 Volume（理由见
            // RiskWarningThresholds.VolumeFloorShares 的注释）。
            input.DailyVolumes = asset.RiskDailyAvgVolumes != null
                ? new List<double>(asset.RiskDailyAvgVolumes)
                : new List<double>();
            input.DailyNetFlowRatios = asset.RiskDailyFlowRatios != null
                ? new List<double>(asset.RiskDailyFlowRatios)
                : new List<double>();
            return input;
        }

        // ===== 新股上市（v0.5.5）：上市初期无涨跌幅 + 限售股解禁 =====
        //
        // 分工：
        //   · ListingRules —— 全部阈值与纯判定（前 5 日无限制 / 15 日与 30 日两档解禁）；
        //   · 本段 —— **落地**：每日同步 NoPriceLimit（到期自动恢复涨跌幅）、到期释放限售股、
        //     写一条公告 + 一次供给冲击、递增 Revision。
        // ⚠️ 不新造第二套无限价机制：涨跌幅一律走 MarketAsset.NoPriceLimit（见 SyncRiskPriceLimit）。

        /// <summary>
        /// **每日结算**：推进「新股上市」状态 —— 上市初期无涨跌幅到期、限售股按档解禁。
        /// 每个游戏日只跑一次（由 <see cref="SettleExchangeDaily"/> 调用，排在风险警示之后）。
        ///
        /// 解禁是**到期自动生效**的（不等玩家操作）：15 日档先放，30 日档后放；
        /// 释放只是把限售股从"不属于任何人"变成"自由流通"，不凭空给任何持仓者加股票。
        /// </summary>
        private static void SettleListings(int dayIndex)
        {
            bool revised = false;

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || asset.Kind != AssetKind.Stock || asset.ListingDayIndex < 0)
                {
                    continue;
                }

                // 已终止上市（Delisted）：不再解禁、不再公告（它的股本已被置 0 / 换股）。
                if (asset.Delisted)
                {
                    continue;
                }

                double released = 0d;

                // ---- ① 小额档（其他原始股东，15 个游戏日）到期解禁 ----
                if (ListingRules.ShouldReleaseMinor(asset.ListingDayIndex, dayIndex, asset.RestrictedSharesMinor))
                {
                    released += asset.RestrictedSharesMinor;
                    asset.RestrictedSharesMinor = 0d;
                    asset.ListingNotice = string.Format(
                        "第 {0} 天：其他原始股东 {1:0.##} 万股限售股解禁（原占总股本 {2:0.##}%），全部转入自由流通",
                        dayIndex,
                        released / 10000d,
                        ListingRules.RestrictedPercent(asset.Shares, released));
                    // 供给增加 ⇒ 一次性的折价抛压，复用既有恐慌/从众衰减机制（不新造冲击系统）。
                    s_Market.NoteRiskShock(asset.Id, 0d, ListingRules.ReleaseHerdMinor);
                    ModDiagnostics.Info(string.Format(
                        "Listing restricted shares released (minor): asset={0} shares={1:0} day={2}",
                        asset.Id,
                        released,
                        dayIndex));
                }

                // ---- ② 大额档（控股股东 + 发行商，30 个游戏日）到期解禁 ----
                if (ListingRules.ShouldReleaseMajor(asset.ListingDayIndex, dayIndex, asset.RestrictedSharesMajor))
                {
                    double releasedMajor = asset.RestrictedSharesMajor;
                    released += releasedMajor;
                    asset.RestrictedSharesMajor = 0d;
                    asset.ListingNotice = string.Format(
                        "第 {0} 天：控股股东 / 发行商 {1:0.##} 万股限售股解禁（原占总股本 {2:0.##}%），全部转入自由流通",
                        dayIndex,
                        releasedMajor / 10000d,
                        ListingRules.RestrictedPercent(asset.Shares, releasedMajor));
                    s_Market.NoteRiskShock(asset.Id, 0d, ListingRules.ReleaseHerdMajor);
                    ModDiagnostics.Info(string.Format(
                        "Listing restricted shares released (major): asset={0} shares={1:0} day={2}",
                        asset.Id,
                        releasedMajor,
                        dayIndex));
                }

                if (released > 0d)
                {
                    // 总量 = 上市两档 + **增发限售**：增发限售是 RestrictedShares 的组成部分，
                    // 只按 Major + Minor 重算会把它抹掉（自由流通凭空变大、可买量凭空变多）。
                    asset.RestrictedShares = asset.RestrictedSharesMajor + asset.RestrictedSharesMinor
                        + (asset.CapitalLockedShares > 0d ? asset.CapitalLockedShares : 0d);
                    if (asset.RestrictedShares < 0d)
                    {
                        asset.RestrictedShares = 0d;
                    }

                    revised = true;
                }

                // ---- ③ 涨跌幅：只在"应当无限制"与当前标记不一致时才重算 ----
                //
                // 为什么不每日无条件调用 SyncRiskPriceLimit：它会把 PriceLimitRatio 写回板块标准值，
                // 无条件调用会静默覆盖玩家用 SetAssetPriceLimitRatio 下的个股覆盖（每日一冲）。
                // 只在"上市初期到期 / 解禁"这两个改变状态的时点重算即可。
                bool expectedFree = RiskWarningRules.IsDelistingFreePrice(asset.RiskState, asset.DelistingDayIndex)
                    || ListingRules.IsNoPriceLimitGrace(asset.ListingDayIndex, dayIndex);
                if (released > 0d || asset.NoPriceLimit != expectedFree)
                {
                    SyncRiskPriceLimit(asset, dayIndex);
                }
            }

            if (revised)
            {
                s_Revision += 1;
            }
        }

        /// <summary>
        /// **市民 / 机构当前可卖股数**（股）= min(实际持仓 − 冻结, **自由流通股本**)。
        ///
        /// 这是"限售股不可卖出"的唯一落地点（断言⑤）：限售股不属于任何人
        ///（既不在市民/机构三桶账上，也不在玩家 <see cref="Position"/> 里），
        /// 因此任何人能卖出的总量都被**自由流通股本**封顶。
        /// 非新股（无限售股）时恰好退化为旧口径 <c>CitizenHeldShares − CitizenFrozenShares</c>，
        /// **逐位不变** ⇒ 旧存档 / 旧测试零影响。
        ///
        /// ⚠️ 本函数**只管限售股**。5% 持股锁定（<see cref="BlockHolderLockRules"/>）是**另一道闸门**，
        /// 由调用方在挂单入口再判一次（拒绝而非缩量）；两者叠加时以更严格的为准。
        ///
        /// 调用方必须已持有 <see cref="s_Lock"/>。
        /// </summary>
        private static double CitizenSellableLocked(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double held = asset.CitizenHeldShares - asset.CitizenFrozenShares;
            if (held <= 0d)
            {
                return 0d;
            }

            // 只有存在限售股时才封顶：没有限售股（或股本尚未反推）⇒ 保持旧口径，
            // 绝不让"股本未知"变成"一股都不能卖"。
            if (asset.RestrictedShares > 0d)
            {
                double freeFloat = asset.FreeFloatShares();
                if (held > freeFloat)
                {
                    return freeFloat > 0d ? freeFloat : 0d;
                }
            }

            return held;
        }

        /// <summary>
        /// **卖出入口专用的可卖股数** = <see cref="CitizenSellableLocked"/> 再削掉 5% 锁定桶。
        ///
        /// 为什么与 <see cref="CitizenSellableLocked"/> 分开（重要）：
        /// * `CitizenSellableLocked` / <see cref="GetCitizenSellableShares"/> /
        ///   `ListingStatus.SellableShares` 表达的是**限售股口径的"上限"**（min(持仓−冻结, 自由流通)），
        ///   界面与新股契约按"等于自由流通股本"钉死过断言；
        /// * 5% 持股锁定是**持有人层面**的额外限制，语义是"这些人这一笔不许卖"，
        ///   因此它只作用在**挂单入口**（集合竞价卖单 / 跌停封单，共 4 处），并给出明确拒绝文案。
        ///
        /// 未触发锁定时 <see cref="BlockHolderLockRules.ClampToUnlocked"/> **逐位返回入参** ⇒
        /// 四个入口的行为与本改动前完全一致。
        ///
        /// 调用方必须已持有 <see cref="s_Lock"/>。
        /// </summary>
        private static double CitizenSellableForOrders(MarketAsset asset)
        {
            return BlockHolderLockRules.ClampToUnlocked(
                asset,
                s_Market.DayIndex,
                CitizenSellableLocked(asset));
        }

        /// <summary>
        /// 公开查询：某标的**任何人当前最多能卖出多少股**（市民 / 机构口径，含自由流通封顶）。
        /// 诊断 / 单测 / 界面提示用；未持有锁时自动加锁。未知标的返回 0。
        /// </summary>
        public static double GetCitizenSellableShares(string assetId)
        {
            lock (s_Lock)
            {
                return CitizenSellableLocked(s_Market.FindAsset(assetId));
            }
        }

        /// <summary>
        /// 公开查询：某标的的**新股上市状态**（上市日 / 剩余不限涨跌幅日数 / 两档限售股 /
        /// 解除日 / 自由流通股本 / 可卖上限 / 最近公告）。
        ///
        /// 与快照里的 6 个键同源（同一个 <see cref="ListingStatus"/> 口径），
        /// 供诊断、单测与界面兜底读取；未知标的返回 false（不抛异常）。
        /// </summary>
        public static bool TryGetListingStatus(string assetId, out ListingStatus status)
        {
            status = null;
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    return false;
                }

                ListingStatus result = new ListingStatus();
                result.AssetId = asset.Id ?? string.Empty;
                result.Symbol = asset.Symbol ?? string.Empty;
                result.IsNewListing = ListingRules.IsNewListing(asset.ListingDayIndex);
                result.ListingDayIndex = asset.ListingDayIndex;
                result.NoLimitDaysRemaining = ListingRules.NoPriceLimitDaysRemaining(
                    asset.ListingDayIndex, s_Market.DayIndex);
                result.NoPriceLimit = asset.NoPriceLimit;
                result.PriceLimitPercent = asset.EffectivePriceLimit(ActivePriceLimit) * 100d;
                result.TotalShares = asset.Shares;
                result.RestrictedShares = asset.RestrictedShares > 0d ? asset.RestrictedShares : 0d;
                result.RestrictedSharesMajor = asset.RestrictedSharesMajor > 0d ? asset.RestrictedSharesMajor : 0d;
                result.RestrictedSharesMinor = asset.RestrictedSharesMinor > 0d ? asset.RestrictedSharesMinor : 0d;
                result.RestrictedPercent = asset.RestrictedPercent();
                result.FreeFloatShares = asset.FreeFloatShares();
                result.ReleaseDayMajor = asset.RestrictedReleaseDayMajor;
                result.ReleaseDayMinor = asset.RestrictedReleaseDayMinor;
                result.NextReleaseDay = ListingRules.NextReleaseDay(
                    asset.ListingDayIndex, asset.RestrictedSharesMinor, asset.RestrictedSharesMajor);
                result.SellableShares = CitizenSellableLocked(asset);
                result.Notice = asset.ListingNotice == null ? string.Empty : asset.ListingNotice;
                status = result;
                return true;
            }
        }

        /// <summary>
        /// 按当前风险状态同步涨跌停倍率 / 无限制标记。
        /// ST、*ST ⇒ 0.5 倍（默认 10% ⇒ ±5%）；整理期前 2 日无限制、之后 1.0；
        /// **新股上市前 5 个游戏日无限制**（与整理期共用 <see cref="MarketAsset.NoPriceLimit"/>）；
        /// 其余 ⇒ 板块标准倍率。**唯一写这两处的地方**。
        ///
        /// ⚠️ 优先级（两种无限价并存时的裁决，是唯一的一处判定）：
        ///   ① 退市整理期前 N 日 或 新股上市初期前 5 日 ⇒ 无限制（NoPriceLimit = true）；
        ///   ② 否则按风险状态：ST / *ST ⇒ ±5%，整理期后段 ⇒ ±10%（默认幅度），其余 ⇒ 板块标准。
        /// 新股与 ST 同时成立时**新股初期优先**（真实 A 股：上市前 5 个交易日不设涨跌幅，
        /// 这条与风险警示状态无关；第 6 日起才由 ST 的 ±5% 接管 ⇒ 断言③④）。
        /// </summary>
        private static void SyncRiskPriceLimit(MarketAsset asset, int dayIndex)
        {
            if (asset == null)
            {
                return;
            }

            bool delistingFreePrice = RiskWarningRules.IsDelistingFreePrice(asset.RiskState, asset.DelistingDayIndex);
            bool listingFreePrice = ListingRules.IsNoPriceLimitGrace(asset.ListingDayIndex, dayIndex);
            asset.NoPriceLimit = delistingFreePrice || listingFreePrice;
            if (asset.NoPriceLimit)
            {
                // 倍率仍写板块标准值：无限制靠 NoPriceLimit 表达，倍率不参与。
                asset.PriceLimitRatio = BoardRules.LimitRatio(asset.Board);
            }
            else
            {
                asset.PriceLimitRatio = RiskWarningRules.ClampRatio(
                    RiskWarningRules.PriceLimitRatio(asset.RiskState, asset.DelistingDayIndex)
                    * (asset.RiskState == RiskWarningState.St || asset.RiskState == RiskWarningState.StarSt
                        ? 1d
                        : BoardRules.LimitRatio(asset.Board)));
            }

            // 立即夹一次现价：断言⑧要求"实施 ST 后现价被夹到 ±5%"**立刻**可观测，
            // 不能等到下一拍。幅度 0（无限制 / 自由市场）时 ClampPriceToLimit 是空操作。
            asset.ClampPriceToLimit(ActivePriceLimit);
        }

        /// <summary>
        /// **状态落地的唯一收口**：改状态、同步涨跌停、打情绪冲击、写日志、递增 Revision。
        ///
        /// 参数 <paramref name="manual"/> 区分玩家手动操作与每日结算自动判定（日志与界面据此区分）。
        /// </summary>
        private static void ApplyRiskStateLocked(
            MarketAsset asset,
            RiskWarningState target,
            string reason,
            string action,
            bool manual,
            int dayIndex)
        {
            if (asset == null)
            {
                return;
            }

            RiskWarningState from = asset.RiskState;
            if (from == target)
            {
                return;
            }

            asset.RiskState = target;
            asset.RiskStateSinceDay = dayIndex;
            asset.RiskReason = string.IsNullOrEmpty(reason) ? RiskWarningRules.Describe(target) : reason;

            // ---- 状态副作用 ----
            if (target == RiskWarningState.Delisting)
            {
                asset.DelistingStartDay = dayIndex;
                asset.DelistingDayIndex = 0;
                // 整理期**不置** Delisted：仍可交易，只是禁止开新仓（见 PlaceOrder 闸门 1c）。
                asset.Delisted = false;
            }
            else if (target == RiskWarningState.Delisted)
            {
                // 终止上市：沿用既有 Delisted 机制（价格冻结 / 不进指数 / 不进龙虎榜 / 拒开仓）。
                asset.Delisted = true;
                asset.Suspended = false;
                asset.SuspendReason = string.Empty;
                asset.DelistingStartDay = asset.DelistingStartDay < 0 ? dayIndex : asset.DelistingStartDay;
            }
            else if (target == RiskWarningState.Normal)
            {
                // 摘帽 / 重组上市：整理期进度一并清掉。
                asset.DelistingStartDay = -1;
                asset.DelistingDayIndex = 0;
            }

            SyncRiskPriceLimit(asset, dayIndex);

            // ---- 情绪冲击（个股级，不外溢；退市大市值标的的外溢由调用方单独处理）----
            double panicImpulse = RiskWarningRules.PanicImpulseFor(target);
            double herdImpulse = RiskWarningRules.HerdImpulseFor(target);
            if (target == RiskWarningState.Normal)
            {
                // 摘帽（规则动作）与重组上市（见 ApproveRestructuringListing）走正向 herd。
                s_Market.ClearRiskShock(asset.Id);
            }

            if (panicImpulse > 0d || herdImpulse != 0d)
            {
                s_Market.NoteRiskShock(asset.Id, panicImpulse, herdImpulse);
            }

            // ---- 日志 + Revision ----
            s_Revision += 1;
            RecordRiskAction(asset, action, from, target, reason, manual, dayIndex);
            s_StatusMessage = (asset.Symbol ?? string.Empty) + " " + RiskWarningRules.Describe(target)
                + (string.IsNullOrEmpty(reason) ? string.Empty : "：" + reason);
            ModDiagnostics.Info(string.Format(
                "Risk state asset={0} {1} -> {2} manual={3} reason={4}",
                asset.Id,
                from.ToString(),
                target.ToString(),
                manual,
                asset.RiskReason));
        }

        /// <summary>写一条风险执行日志（自动截断到 <see cref="kRiskActionLogMax"/> 条）。</summary>
        private static void RecordRiskAction(
            MarketAsset asset,
            string action,
            RiskWarningState from,
            RiskWarningState to,
            string reason,
            bool manual,
            int dayIndex)
        {
            RiskActionRecord record = new RiskActionRecord();
            record.DayIndex = dayIndex;
            record.Revision = s_Revision;
            record.AssetId = asset == null ? string.Empty : (asset.Id ?? string.Empty);
            record.Symbol = asset == null ? string.Empty : (asset.Symbol ?? string.Empty);
            record.Action = action ?? string.Empty;
            record.FromState = (int)from;
            record.ToState = (int)to;
            record.Reason = reason ?? string.Empty;
            record.Manual = manual;
            s_RiskActions.Add(record);
            while (s_RiskActions.Count > kRiskActionLogMax)
            {
                s_RiskActions.RemoveAt(0);
            }
        }

        // ===== 玩家手动操作（金融监管面板「风险警示与退市」区）=====

        /// <summary>
        /// **实施其他风险警示（ST）**。成功 ⇒ 状态变 <see cref="RiskWarningState.St"/>、
        /// 涨跌停倍率 0.5、成交量系数 0.6、名称加 `ST` 前缀、panic 一次性冲击、Revision +1。
        /// 失败（标的不存在 / 已是 *ST 或更严重 / 已退市）返回 false 并给 <paramref name="error"/>。
        /// </summary>
        public static bool ImplementSt(string assetId, string reason, out string error)
        {
            return ManualSetRiskState(assetId, RiskWarningState.St, RiskActionKind.ImplementSt, reason, out error);
        }

        /// <summary>**实施退市风险警示（*ST）**。口径同上，冲击更强（panic 0.60 / herd −0.25）。</summary>
        public static bool ImplementStarSt(string assetId, string reason, out string error)
        {
            return ManualSetRiskState(assetId, RiskWarningState.StarSt, RiskActionKind.ImplementStarSt, reason, out error);
        }

        /// <summary>
        /// **摘帽**（撤销 ST / *ST，回到正常上市）。
        ///
        /// 真实规则要求"净利润转正 + 净资产为正 + 营收 ≥ 1 亿"，本模组用对称的资金流 / 涨幅条件替代：
        /// 不满足 <see cref="RiskWarningRules.CanRemoveWarning"/> 时**拒绝**（<paramref name="error"/>
        /// 里给出实测值与阈值）；满足才允许，并触发正向 herd。
        ///
        /// 例外：<paramref name="force"/> = true 时跳过条件检查（玩家手动强行摘帽；仅玩家可用）。
        /// </summary>
        public static bool RemoveRiskWarning(string assetId, string reason, bool force, out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                if (!RiskWarningRules.IsWarning(asset.RiskState))
                {
                    error = "该标的当前没有风险警示（当前：" + RiskWarningRules.Describe(asset.RiskState) + "）";
                    return false;
                }

                if (!force)
                {
                    RiskDecision decision;
                    if (!RiskWarningRules.CanRemoveWarning(BuildRiskInput(asset), out decision) || decision == null)
                    {
                        error = "不满足摘帽条件：需连续 " + RiskWarningThresholds.RemoveWarningInflowDays
                            + " 个交易日累计净流入 > "
                            + (RiskWarningThresholds.RemoveWarningInflowRatio * 100d).ToString("0.##")
                            + "% 且近 " + RiskWarningThresholds.RemoveWarningRallyDays + " 个交易日涨幅 > "
                            + (RiskWarningThresholds.RemoveWarningRallyRatio * 100d).ToString("0.##")
                            + "%（可用 force 强制摘帽）";
                        return false;
                    }
                }

                RiskWarningState from = asset.RiskState;
                ApplyRiskStateLocked(
                    asset,
                    RiskWarningState.Normal,
                    string.IsNullOrEmpty(reason) ? "满足摘帽条件，撤销风险警示" : reason,
                    RiskActionKind.RemoveWarning,
                    true,
                    s_Market.DayIndex);
                // 摘帽的正向 herd（一次性；ClearRiskShock 之后注入，顺序不能反）。
                s_Market.NoteRiskShock(asset.Id, 0d, RiskWarningThresholds.RemoveWarningHerdImpulse);
                ModDiagnostics.Info("Risk warning removed manually: " + asset.Id
                    + " " + from.ToString() + " -> Normal");
                return true;
            }
        }

        /// <summary>**摘帽**（不强制：不满足条件则拒绝）。</summary>
        public static bool RemoveRiskWarning(string assetId, string reason, out string error)
        {
            return RemoveRiskWarning(assetId, reason, false, out error);
        }

        /// <summary>
        /// **强制退市**：进入退市整理期（<see cref="RiskWarningState.Delisting"/>）。
        ///
        /// 与真实 A 股一致：整理期内**仍可交易、只能卖出**（禁止开新仓），
        /// 前 <see cref="RiskWarningThresholds.DelistingNoLimitDays"/> 日无涨跌幅限制、之后 ±10%，
        /// 走满 <see cref="RiskWarningThresholds.DelistingPeriodDays"/> 日 ⇒ 终止上市。
        ///
        /// 情绪：panic 顶格（1.0）+ 市民强制减持（herd −0.75，经权重通道在随后数拍真实卖出）。
        /// **外溢**：仅当该标的市值占全市场 &gt; 5% 时，给全市场一个轻微 panic（见阈值常量）。
        /// </summary>
        public static bool ForceDelist(string assetId, string reason, out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                if (asset.Delisted || asset.RiskState == RiskWarningState.Delisted)
                {
                    error = "该标的已退市";
                    return false;
                }

                if (asset.RiskState == RiskWarningState.Delisting)
                {
                    error = "该标的已在退市整理期（剩余 "
                        + RiskWarningRules.DelistingDaysRemaining(asset.RiskState, asset.DelistingDayIndex)
                        + " 个交易日）";
                    return false;
                }

                double marketCapShare = RiskMarketCapShare(asset);
                ApplyRiskStateLocked(
                    asset,
                    RiskWarningState.Delisting,
                    string.IsNullOrEmpty(reason) ? "监管强制退市" : reason,
                    RiskActionKind.ForceDelist,
                    true,
                    s_Market.DayIndex);

                // 外溢：只有"玩家手动强退大市值标的"才允许轻微影响全市场。
                if (marketCapShare > RiskWarningThresholds.PlayerDelistSpilloverMarketCapShare)
                {
                    double excess = marketCapShare - RiskWarningThresholds.PlayerDelistSpilloverMarketCapShare;
                    double spill = excess * RiskWarningThresholds.PlayerDelistSpilloverPerShare * 100d;
                    if (spill > RiskWarningThresholds.SpilloverPanicMax)
                    {
                        spill = RiskWarningThresholds.SpilloverPanicMax;
                    }

                    s_Market.NoteRiskMarketSpillover(spill);
                    ModDiagnostics.Info(string.Format(
                        "Risk spillover: asset={0} share={1:0.####} spillPanic={2:0.####}",
                        asset.Id,
                        marketCapShare,
                        spill));
                }

                return true;
            }
        }

        /// <summary>
        /// **批准重组上市（借壳）**：状态回 <see cref="RiskWarningState.Normal"/>、股本变更、更名。
        ///
        /// 真实规则：连续两年亏损的上市公司可由另一方注入资产重组上市（需交易所/监管批准）。
        /// 游戏内：任何处于 ST / *ST / 整理期的标的都可被玩家批准重组，效果 =
        ///   · 状态回 Normal（牌面与涨跌停恢复正常）；
        ///   · **股本按 <paramref name="shareMultiplier"/> 增发**（默认 1.0 = 不变；&gt; 1 表示注入资产后扩股）；
        ///   · 可选更名（<paramref name="newName"/> 非空时改 <see cref="MarketAsset.DisplayNameZh"/>）；
        ///   · herd 强正向冲击（重组预期）。
        ///
        /// 失败：标的不存在 / 已退市 / 正在正常上市（无需重组）/ 股本倍数非法。
        /// </summary>
        public static bool ApproveRestructuringListing(
            string assetId,
            string newName,
            double shareMultiplier,
            string reason,
            out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                if (asset.Delisted || asset.RiskState == RiskWarningState.Delisted)
                {
                    error = "该标的已终止上市，不能再重组上市";
                    return false;
                }

                if (asset.RiskState == RiskWarningState.Normal)
                {
                    error = "该标的处于正常上市状态，无需重组上市";
                    return false;
                }

                if (double.IsNaN(shareMultiplier) || double.IsInfinity(shareMultiplier) || shareMultiplier <= 0d)
                {
                    error = "股本倍数非法（必须 > 0）";
                    return false;
                }

                // 股本变更（注入资产 ⇒ 扩股）。上限 10 倍，避免把股本写成天文数字。
                double multiplier = shareMultiplier > 10d ? 10d : shareMultiplier;
                if (asset.Shares > 0d && multiplier != 1d)
                {
                    asset.Shares = asset.Shares * multiplier;
                }

                if (!string.IsNullOrEmpty(newName))
                {
                    asset.DisplayNameZh = newName;
                }

                ApplyRiskStateLocked(
                    asset,
                    RiskWarningState.Normal,
                    string.IsNullOrEmpty(reason) ? "重大资产重组完成，重组上市" : reason,
                    RiskActionKind.Restructuring,
                    true,
                    s_Market.DayIndex);
                // 重组预期的强正向 herd（ClearRiskShock 之后注入）。
                s_Market.NoteRiskShock(asset.Id, 0d, RiskWarningThresholds.RestructuringHerdImpulse);
                ModDiagnostics.Info(string.Format(
                    "Restructuring listing approved: asset={0} multiplier={1:0.###} name={2}",
                    asset.Id,
                    multiplier,
                    asset.DisplayNameZh));
                return true;
            }
        }

        /// <summary>
        /// 手动设置风险状态的公共实现（ST / *ST 共用）。
        /// 只允许"升级"到风险警示：已经 *ST 的不能再被"降级"成 ST（真实规则也不允许）。
        /// </summary>
        private static bool ManualSetRiskState(
            string assetId,
            RiskWarningState target,
            string action,
            string reason,
            out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    error = "Unknown asset";
                    return false;
                }

                if (asset.Delisted || asset.RiskState == RiskWarningState.Delisted)
                {
                    error = "该标的已退市";
                    return false;
                }

                if (asset.RiskState == RiskWarningState.Delisting)
                {
                    error = "该标的已在退市整理期";
                    return false;
                }

                if (RiskWarningRules.Severity(asset.RiskState) > RiskWarningRules.Severity(target))
                {
                    error = "当前状态更严重（" + RiskWarningRules.Describe(asset.RiskState)
                        + "），不能降级为 " + RiskWarningRules.Describe(target);
                    return false;
                }

                ApplyRiskStateLocked(
                    asset,
                    target,
                    string.IsNullOrEmpty(reason) ? ("监管实施" + RiskWarningRules.Describe(target)) : reason,
                    action,
                    true,
                    s_Market.DayIndex);
                return true;
            }
        }

        /// <summary>该标的市值占全市场股票总市值的比例（0..1）。外溢判定用。</summary>
        private static double RiskMarketCapShare(MarketAsset asset)
        {
            if (asset == null)
            {
                return 0d;
            }

            double total = 0d;
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset other = s_Market.Assets[i];
                if (other == null || other.Kind != AssetKind.Stock || other.Delisted)
                {
                    continue;
                }

                total += Math.Max(0d, other.MarketCap);
            }

            if (total <= 0.0001d)
            {
                return 0d;
            }

            return Math.Max(0d, asset.MarketCap) / total;
        }

        /// <summary>风险执行日志（旧 → 新）的只读副本。</summary>
        public static List<RiskActionRecord> RiskActionLog()
        {
            lock (s_Lock)
            {
                return new List<RiskActionRecord>(s_RiskActions);
            }
        }

        /// <summary>当前处于 ST / *ST 的标的数。</summary>
        public static int RiskWarningCount
        {
            get
            {
                lock (s_Lock)
                {
                    int count = 0;
                    for (int i = 0; i < s_Market.Assets.Count; i++)
                    {
                        MarketAsset asset = s_Market.Assets[i];
                        if (asset != null && RiskWarningRules.IsWarning(asset.RiskState))
                        {
                            count += 1;
                        }
                    }

                    return count;
                }
            }
        }

        /// <summary>当前处于退市整理期的标的数。</summary>
        public static int DelistingPeriodCount
        {
            get
            {
                lock (s_Lock)
                {
                    int count = 0;
                    for (int i = 0; i < s_Market.Assets.Count; i++)
                    {
                        MarketAsset asset = s_Market.Assets[i];
                        if (asset != null && asset.RiskState == RiskWarningState.Delisting)
                        {
                            count += 1;
                        }
                    }

                    return count;
                }
            }
        }

        /// <summary>当前风险状态的只读查询（界面 / 断言用；标的不存在返回 Normal）。</summary>
        public static RiskWarningState RiskStateOf(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                return asset == null ? RiskWarningState.Normal : asset.RiskState;
            }
        }

        /// <summary>
        /// 某标的的"今日资金净流入占流通市值比例"（诊断 / 断言用；无数据返回 0）。
        /// </summary>
        public static double RiskFlowRatioOf(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null || asset.RiskDailyFlowRatios == null || asset.RiskDailyFlowRatios.Count == 0)
                {
                    return 0d;
                }

                return asset.RiskDailyFlowRatios[asset.RiskDailyFlowRatios.Count - 1];
            }
        }

        /// <summary>
        /// 某标的的**有效恐慌度**（0..1，含风险警示冲击；断言⑯与界面诊断用）。
        /// 标的不存在 ⇒ 0。
        /// </summary>
        public static double AssetPanicOf(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                return asset == null ? 0d : s_Market.EffectivePanicOf(asset);
            }
        }

        /// <summary>
        /// 某标的的**从众强度**（−1..+1，含风险警示冲击；断言⑰与界面诊断用）。
        /// 标的不存在 ⇒ 0。
        /// </summary>
        public static double AssetHerdOf(string assetId)
        {
            lock (s_Lock)
            {
                MarketAsset asset = s_Market.FindAsset(assetId);
                return asset == null ? 0d : MarketEngine.HerdOf(asset);
            }
        }

        /// <summary>本 tick 的**全市场**恐慌度（0..1；只含基础恐慌 + 少量外溢）。</summary>
        public static double MarketPanicNow
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market.LastPanicMarket;
                }
            }
        }

        /// <summary>本 tick 的**全市场**从众度（−1..+1；只含事件冲击那一档）。</summary>
        public static double MarketHerdNow
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market.LastHerdMarket;
                }
            }
        }

        /// <summary>当前全市场风险外溢 panic（0 = 没有任何外溢）。</summary>
        public static double MarketRiskSpilloverNow
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market.RiskMarketSpillover;
                }
            }
        }

        /// <summary>存档往返：恢复风险状态（读档后统一归一 -1 这类哨兵值）。</summary>
        private static void ImportRiskActions(ExchangeStateData state)
        {
            s_RiskActions = state != null && state.RiskActions != null
                ? new List<RiskActionRecord>(state.RiskActions)
                : new List<RiskActionRecord>();
            while (s_RiskActions.Count > kRiskActionLogMax)
            {
                s_RiskActions.RemoveAt(0);
            }

            // 资金流 / 成交量历史不进存档 ⇒ 读档后从空开始重建（与 panic 记忆同口径）。
            s_RiskHeldBaseline.Clear();
            s_RiskLastSettledDay = -1;
        }

        /// <summary>导出：把日志写进存档（列表引用直接给，导出后不被内部修改）。</summary>
        private static void ExportRiskActions(ExchangeStateData state)
        {
            if (state == null)
            {
                return;
            }

            state.RiskActions = new List<RiskActionRecord>(s_RiskActions);
        }

        /// <summary>
        /// 下发印花税率（%）。买卖**双向**按成交名义金额收取，与玩家手续费**独立叠加**，
        /// 金额直接从玩家货币扣除（进入下单/平仓的 walletDelta），累计进
        /// <see cref="RegulatorCollectedTotal"/>。&lt;= 0 表示不收取。
        /// </summary>
        public static void SetRegulatorStampDutyPercent(double percent)
        {
            lock (s_Lock)
            {
                double value = percent > 0d ? percent : 0d;
                bool changed = Math.Abs(value - s_StampDutyPercent) > 0.0000001d;
                s_StampDutyPercent = value;
                ModDiagnostics.Info(string.Format(
                    "Regulator stamp duty set to {0}%", s_StampDutyPercent));
                if (changed)
                {
                    RecordPolicyChange("stampDuty", "印花税", s_StampDutyPercent.ToString("0.####") + "%");
                }

                s_Revision += 1;
            }
        }

        /// <summary>
        /// 下发杠杆上限。&lt; 1 视为 1。
        /// **选择：超限时按上限夹取（clamp），不拒绝订单** —— 界面显示的下单杠杆
        /// 与政策收紧后的上限不一致时，玩家仍能以合规杠杆成交，避免"按钮点了没反应"。
        /// </summary>
        /// <summary>按品种取杠杆上限：股票 2.8x（两融口径），期货 20x（原合约口径）。</summary>
        private static double LeverageCapFor(MarketAsset asset)
        {
            if (s_TwoMarginEnabled && asset != null && asset.Kind == AssetKind.Stock)
            {
                // 两融上限 2.8x 与监管上限取**更严**的一个：监管只能收紧、不能放宽
                // （否则把监管调到 20x 就等于绕开两融口径）。
                return Math.Min(s_StockLeverageCap, s_LeverageCap);
            }

            return s_LeverageCap;
        }

        /// <summary>监管设置股票杠杆上限（两融口径），夹在 [1.0, 3.33]。</summary>
        public static void SetRegulatorStockLeverageCap(double maxLeverage)
        {
            lock (s_Lock)
            {
                double value = maxLeverage;
                if (double.IsNaN(value) || value < LeverageMarginRules.kStockLeverageMin)
                {
                    value = LeverageMarginRules.kStockLeverageMin;
                }
                else if (value > 3.33d)
                {
                    value = 3.33d;
                }

                if (Math.Abs(value - s_StockLeverageCap) < 0.0000001d)
                {
                    return;
                }

                s_StockLeverageCap = value;
                s_Revision += 1;
                ModDiagnostics.Info("Regulator stock leverage cap set to " + value.ToString("0.##") + "x");
            }
        }

        /// <summary>在线开启/关闭两融化口径（默认关闭；开启前需先迁移旧断言）。</summary>
        public static void SetTwoMarginEnabled(bool enabled)
        {
            lock (s_Lock)
            {
                if (s_TwoMarginEnabled == enabled)
                {
                    return;
                }

                s_TwoMarginEnabled = enabled;
                s_Revision += 1;
                ModDiagnostics.Info("Two-margin (leverage margin) " + (enabled ? "ENABLED" : "DISABLED"));
            }
        }

        /// <summary>当前两融化是否开启（诊断/测试用）。</summary>
        public static bool TwoMarginEnabled
        {
            get { return s_TwoMarginEnabled; }
        }

        /// <summary>监管设置融资年利率（%），夹在 [0, 30]。</summary>
        public static void SetFinanceRatePercent(double ratePercent)
        {
            lock (s_Lock)
            {
                double value = LeverageMarginRules.ClampFinanceRate(ratePercent);
                if (Math.Abs(value - s_FinanceRatePercent) < 0.0000001d)
                {
                    return;
                }

                s_FinanceRatePercent = value;
                s_Revision += 1;
                ModDiagnostics.Info("Finance interest rate set to " + value.ToString("0.##") + "%");
            }
        }

        /// <summary>
        /// 融资计息（日结一次）：股票仓按 融资额 × 年利率/360 计息；现金够就扣、不够计入欠息。
        /// 利息进市民（做市方）收入 —— 与分红/期权同一条 income 通道，保证守恒。
        /// </summary>
        private static void SettleFinanceInterest(int dayIndex)
        {
            if (s_FinanceInterestDay == dayIndex)
            {
                return;
            }

            s_FinanceInterestDay = dayIndex;
            s_FinanceInterestToday = 0d;

            double totalToday = 0d;   // 今日计提总额（统计口径，含挂账）
            double paidToday = 0d;     // 今日实际从玩家现金扣走的部分（立即对市民入账）
            for (int i = 0; i < s_Trading.Positions.Count; i++)
            {
                Position position = s_Trading.Positions[i];
                if (position == null || !position.IsStock || !(position.Borrowed > 0d))
                {
                    continue;
                }

                if (s_FinanceRatePercent <= 0d)
                {
                    continue;
                }

                double debt = position.Borrowed + position.AccruedInterest;
                double interest = LeverageMarginRules.DailyInterest(debt, s_FinanceRatePercent);
                if (!(interest > 0d))
                {
                    continue;
                }

                if (s_Trading.Account.Cash >= interest)
                {
                    s_Trading.Account.Cash -= interest;
                    paidToday += interest;
                }
                else
                {
                    // 现金不足：滚入欠息（计入负债，参与强平判定）。不许静默跳过 —— 否则等于免费杠杆。
                    // H1 修复：挂账部分**不再**在此处对市民入账 —— 玩家的钱还没被扣走，
                    // 市民若此刻入账就成了凭空印钱（旧实现把含挂账的全额发给了市民，
                    // 且计入 income 通道后守恒探针自动平衡、完全测不出）。
                    // 挂账利息延迟到平仓结清（TradingEngine.AccruedInterestSettled）
                    // 真正从玩家钱包扣走时再入账。
                    position.AccruedInterest += interest;
                }

                totalToday += interest;
            }

            if (totalToday > 0d)
            {
                s_FinanceInterestPaid += totalToday;
                s_FinanceInterestToday = totalToday;
                // 只把实际扣现部分发给市民（挂账部分见上注）。
                if (paidToday > 0d)
                {
                    s_Market.QueueCitizenFinanceIncome(paidToday);
                }
                s_Revision += 1;
                ModDiagnostics.Info(string.Format(
                    "Finance interest day={0} total={1:0.####} paid={2:0.####} accrued={3:0.####} rate={4:0.##}% cumulative={5:0.##}",
                    dayIndex, totalToday, paidToday, totalToday - paidToday, s_FinanceRatePercent, s_FinanceInterestPaid));
            }
        }

        public static void SetRegulatorLeverageCap(double maxLeverage)
        {
            lock (s_Lock)
            {
                double value = maxLeverage < 1d ? 1d : maxLeverage;
                bool changed = Math.Abs(value - s_LeverageCap) > 0.0000001d;
                s_LeverageCap = value;
                ModDiagnostics.Info(string.Format(
                    "Regulator leverage cap set to {0}", s_LeverageCap));
                if (changed)
                {
                    RecordPolicyChange("leverageCap", "杠杆上限", s_LeverageCap.ToString("0.##") + "x");
                }

                s_Revision += 1;
            }
        }

        /// <summary>当前印花税率（%），供子项目回读与界面显示。</summary>
        public static double RegulatorStampDutyPercent
        {
            get
            {
                lock (s_Lock)
                {
                    return s_StampDutyPercent;
                }
            }
        }

        /// <summary>当前杠杆上限，供子项目回读与界面显示。</summary>
        public static double RegulatorLeverageCap
        {
            get
            {
                lock (s_Lock)
                {
                    return s_LeverageCap;
                }
            }
        }

        /// <summary>全市场默认涨跌停幅度（%），供子项目回读与界面显示。</summary>
        public static double PriceLimitPercent
        {
            get
            {
                lock (s_Lock)
                {
                    return s_MarketPriceLimit * 100d;
                }
            }
        }

        /// <summary>已上市本地公司数。</summary>
        public static int ListedCompanyCount
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ListedCompanies.Count;
                }
            }
        }

        // ===== 爆仓统计回读（供子项目 ExchangeExtension 的"债务违约"执法判定）=====
        //
        // 三个**追加的只读属性**，既有成员签名一律未改（冻结接口只能追加）。
        // 语义：累计强制平仓次数 / 累计爆仓已实现亏损（正数）/ 最近一次爆仓的游戏日（从未爆仓为 -1）。
        // ⚠️ 这是**全市场聚合量**，没有逐市民归因；"由谁承担后果"由子项目的代理模型决定。

        /// <summary>累计爆仓（强制平仓）次数，供子项目回读。</summary>
        public static int LiquidationCount
        {
            get
            {
                lock (s_Lock)
                {
                    return s_LiquidationCount;
                }
            }
        }

        /// <summary>累计爆仓已实现亏损金额（正数），供子项目回读。</summary>
        public static double LiquidationLoss
        {
            get
            {
                lock (s_Lock)
                {
                    return s_LiquidationLoss;
                }
            }
        }

        /// <summary>最近一次爆仓的游戏日；从未爆仓为 -1，供子项目回读。</summary>
        public static int LastLiquidationDay
        {
            get
            {
                lock (s_Lock)
                {
                    return s_LastLiquidationDay;
                }
            }
        }

        /// <summary>累计监管税收（印花税等），供子项目计算资金回笼与通胀压力。</summary>
        public static double RegulatorCollectedTotal
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Trading.RegulatorCollectedTotal;
                }
            }
        }

        /// <summary>
        /// 本地公司上市。对同一 <paramref name="companyId"/> **幂等**：
        /// 重复调用返回 false 且不动已有标的。
        ///
        /// 成功后会真正把新标的放进市场：出现在快照 assets、可交易、按正常行情引擎滚动 K 线，
        /// 并计入大盘指数成分股（按市场深度参与加权，同时调整指数基期除数，加入当日指数不跳变）。
        /// 本地公司按**科创创业板**挂牌（涨跌停 ±20%）。
        /// </summary>
        public static bool RegisterListedCompany(
            string companyId,
            string symbol,
            string nameZh,
            string nameEn,
            double price,
            double depth,
            double volatility,
            out string error)
        {
            // ⚠️ **冻结契约**：这个 8 参签名被单测（DomainSmokeTests）与附加模组的桥接钉死，
            // 只能保留、不能改参数。带实体绑定的新入口是 RegisterListedCompanyBound；
            // 这里传 -1/-1 = **未绑定**，语义与改动前逐位一致（旧档 / 旧调用方零影响）。
            return RegisterListedCompanyBound(
                companyId,
                symbol,
                nameZh,
                nameEn,
                price,
                depth,
                volatility,
                ListedCompanyLink.kUnbound,
                ListedCompanyLink.kUnbound,
                null,
                out error);
        }

        /// <summary>
        /// 本地公司上市（**带游戏公司实体绑定**）。
        ///
        /// 与 8 参 <see cref="RegisterListedCompany"/> 完全同一套校验与副作用，额外把
        /// "这家公司是游戏里的哪一个实体"记在标的上（<c>ListedEntityIndex/Version</c>），
        /// 供 <see cref="LinkListedCompanyEntity"/> / <see cref="SuspendListedCompanyMissing"/>
        /// 判定"公司还在不在"。
        ///
        /// <paramref name="entityIndex"/> = <see cref="ListedCompanyLink.kUnbound"/> 表示
        /// **未绑定**（旧调用方）：此时行为与改动前完全一致，且**永远不会被自动停牌**。
        /// </summary>
        public static bool RegisterListedCompanyBound(
            string companyId,
            string symbol,
            string nameZh,
            string nameEn,
            double price,
            double depth,
            double volatility,
            int entityIndex,
            int entityVersion,
            string sector,
            out string error)
        {
            error = string.Empty;
            lock (s_Lock)
            {
                if (string.IsNullOrEmpty(companyId))
                {
                    error = "companyId is required";
                    return false;
                }

                string existingAssetId;
                if (s_ListedCompanies.TryGetValue(companyId, out existingAssetId)
                    && s_Market.FindAsset(existingAssetId) != null)
                {
                    error = "Company is already listed";
                    return false;
                }

                if (string.IsNullOrEmpty(symbol))
                {
                    error = "symbol is required";
                    return false;
                }

                // 交易代码不得与既有标的冲突，否则行情、指数与下单都会指向歧义标的。
                if (FindAssetBySymbol(symbol) != null)
                {
                    error = "Instrument symbol already exists: " + symbol;
                    return false;
                }

                if (price <= 0d)
                {
                    error = "Listing price must be positive";
                    return false;
                }

                if (depth < 0d)
                {
                    error = "Market depth must not be negative";
                    return false;
                }

                string assetId = MarketEngine.BuildListedAssetId(companyId);
                if (!s_Market.AddListedAsset(assetId, symbol, nameZh, nameEn, companyId, price, depth, volatility))
                {
                    error = "Instrument already exists: " + assetId;
                    return false;
                }

                s_ListedCompanies[companyId] = assetId;
                // 新股上市（v0.5.5）：上市首日就进入「前 5 个游戏日不设涨跌幅」。
                // 必须在这里同步：AddListedAsset 只写上市日 / 限售股，
                // NoPriceLimit 的**唯一写入口**是 SyncRiskPriceLimit（不新造第二套开关）。
                SyncRiskPriceLimit(s_Market.FindAsset(assetId), s_Market.DayIndex);
                // 实体绑定：把"这家公司是游戏里的哪一个实体"记到标的上。
                // entityIndex < 0（旧调用方）⇒ 保持 -1 = 未绑定，后续绝不会被自动停牌。
                ApplyListedEntityLocked(
                    s_Market.FindAsset(assetId), entityIndex, entityVersion, nameZh, sector, s_Market.DayIndex);
                // 打新（T-20261105-036）：审批通过 / 注册成功当日起登记为在途发行。
                // ReadIpoRowsLocked 只遍历 book.Issues，而过去唯一写入点是 SubscribeIpo 内部 ——
                // 于是"招股表里没有新股 ⇒ 无法申购 ⇒ 永远不会 Ensure"的死锁。这里补上 seed。
                // Ensure 幂等：同一 assetId 只登记一次，后续申购只更新该条记录。
                MarketAsset seededAsset = s_Market.FindAsset(assetId);
                if (seededAsset != null)
                {
                    EnsureIpoLocked().Ensure(
                        assetId, seededAsset.Symbol, seededAsset.Price, s_Market.DayIndex);
                }

                // 指数成分股已随 AddListedAsset 再平衡基期，这里只更新状态文案。
                s_StatusMessage = symbol + " listed as a local company";
                ModDiagnostics.Info(string.Format(
                    "Local company listed: id={0} symbol={1} price={2:0.##} depth={3:0} listed={4}",
                    companyId,
                    symbol,
                    price,
                    depth,
                    s_ListedCompanies.Count));
                s_Revision += 1;
                return true;
            }
        }

        // ===== 游戏公司实体绑定（玩家核查项追加；只增不改既有签名）=====
        //
        // 玩家核查项：上市公司必须对应**游戏里真实存在的公司实体**，且实体消失时不能
        // 继续当活标的交易。判定规则全部在 ListedCompanyLink（纯规则、可单测）：
        //   · 版本变了      ⇒ 另一个实体（Index 被复用）⇒ 立即停牌；
        //   · 连续 5 日未见 ⇒ 停牌；
        //   · 未绑定（旧档）⇒ 永不自动停牌。
        // 停牌是**最终动作**：绝不自动退市（退市由玩家在监管面板决定），也不碰 ST/退市状态机。

        /// <summary>
        /// 按 companyId 找本地上市标的；未上市 / 已摘牌返回 null。
        /// 调用方必须已持有 <see cref="s_Lock"/>。
        /// </summary>
        private static MarketAsset FindListedAssetLocked(string companyId)
        {
            if (string.IsNullOrEmpty(companyId))
            {
                return null;
            }

            string assetId;
            if (!s_ListedCompanies.TryGetValue(companyId, out assetId))
            {
                return null;
            }

            return s_Market.FindAsset(assetId);
        }

        /// <summary>
        /// 写实体绑定（纯写入，不做任何判定）。<paramref name="lastSeenDay"/> &lt; 0 表示"不改计时器"。
        /// 调用方必须已持有 <see cref="s_Lock"/>。
        /// </summary>
        private static void ApplyListedEntityLocked(
            MarketAsset asset,
            int entityIndex,
            int entityVersion,
            string entityName,
            string sector,
            int lastSeenDay)
        {
            if (asset == null)
            {
                return;
            }

            asset.ListedEntityIndex = entityIndex;
            asset.ListedEntityVersion = entityVersion;
            asset.ListedEntityName = entityName == null ? string.Empty : entityName;
            asset.ListedSector = sector == null ? string.Empty : sector;
            if (lastSeenDay >= 0)
            {
                asset.ListedLastSeenDay = lastSeenDay;
            }
        }

        /// <summary>
        /// 给已上市公司**补绑 / 复核**游戏公司实体。三类结果：
        /// <list type="bullet">
        /// <item><description><b>未绑定</b>（旧存档 / 旧 8 参口径）⇒ 直接补绑，返回 true，
        /// <paramref name="entityReplaced"/> = false —— 旧档因此会在下一次扫描时自动获得绑定；</description></item>
        /// <item><description><b>同一实体</b> ⇒ 刷新"最近观察到的游戏名 / 行业"，返回 true；</description></item>
        /// <item><description><b>实体被替换</b>（同 Index 不同 Version = Index 被新公司复用；
        /// 或只有 Index 时名字/行业对不上）⇒ 立即**停牌**（绝不退市），
        /// <paramref name="entityReplaced"/> = true，且**保留原来的绑定**，玩家据此判断是否退市。</description></item>
        /// </list>
        /// 未上市 ⇒ false + error。**从不抛异常**。
        /// </summary>
        public static bool LinkListedCompanyEntity(
            string companyId,
            int entityIndex,
            int entityVersion,
            string entityName,
            string sector,
            out bool entityReplaced,
            out string error)
        {
            entityReplaced = false;
            error = string.Empty;

            lock (s_Lock)
            {
                MarketAsset asset = FindListedAssetLocked(companyId);
                if (asset == null)
                {
                    error = "Company is not listed";
                    return false;
                }

                // ① 未绑定（旧档 / 旧口径）：补绑，不算"替换"，也**不触发**停牌。
                if (!ListedCompanyLink.IsBound(asset.ListedEntityIndex))
                {
                    ApplyListedEntityLocked(asset, entityIndex, entityVersion, entityName, sector, s_Market.DayIndex);
                    s_Revision += 1;
                    return true;
                }

                // ② 实体被替换：
                //    · 同 Index 不同 Version（Index 被复用）；
                //    · Index 直接变了（companyId 与实体对不上，属于异常，一律按"消失"处理）；
                //    · 只有 Index（无 Version）时退回"名字 + 行业"比对。
                bool replaced = ListedCompanyLink.IsEntityReplaced(
                        asset.ListedEntityIndex, asset.ListedEntityVersion, entityIndex, entityVersion)
                    || asset.ListedEntityIndex != entityIndex
                    || (!ListedCompanyLink.HasVersion(asset.ListedEntityVersion)
                        && !ListedCompanyLink.SameEntityByName(
                            asset.ListedEntityName, asset.ListedSector, entityName, sector));

                if (replaced)
                {
                    entityReplaced = true;
                    ModDiagnostics.Info(string.Format(
                        "Listed company entity replaced: id={0} stored={1}/{2} current={3}/{4}",
                        companyId,
                        asset.ListedEntityIndex,
                        asset.ListedEntityVersion,
                        entityIndex,
                        entityVersion));
                    SuspendAsset(
                        asset.Id,
                        "绑定的游戏公司实体已消失（实体版本/索引变化，原公司可能已被拆除）");
                    s_Revision += 1;
                    return true;
                }

                // ③ 同一实体：只刷新"观察到什么"，显示名另走 SyncListedCompanyName。
                ApplyListedEntityLocked(asset, asset.ListedEntityIndex, asset.ListedEntityVersion, entityName, sector, -1);
                return true;
            }
        }

        /// <summary>
        /// 记录"今天在游戏里看到这家公司了"（把连续未见计时器推到 <paramref name="dayIndex"/>）。
        /// **单调不减**：时钟倒退或重复调用都不会把计时器往回拨。
        /// 已绑定但此前被停牌的**不会自动复牌**（复牌是玩家的决定）。
        /// </summary>
        public static bool NoteListedCompanySeen(string companyId, int dayIndex)
        {
            lock (s_Lock)
            {
                MarketAsset asset = FindListedAssetLocked(companyId);
                if (asset == null)
                {
                    return false;
                }

                if (dayIndex > asset.ListedLastSeenDay)
                {
                    asset.ListedLastSeenDay = dayIndex;
                }

                return true;
            }
        }

        // ===== 扫描覆盖率（玩家裁定：停牌窗口随城市规模自适应）=====

        /// <summary>
        /// 游戏层每天扫描后上报**城市里有多少家公司**与**单次扫描上限**。
        /// 领域层据此算出"连续多少天没见到才算消失"（<see cref="EffectiveMissingDaysWindow"/>）：
        /// 公司数越多，扫完一轮越久，窗口就必须越宽，否则大城市会被集体误停牌。
        ///
        /// **不存档**：每次扫描都会重新上报；从未上报 ⇒ 退回默认 5 天（安全）。
        /// </summary>
        public static void ReportCompanyScanCoverage(int companyCount, int perScanCapacity)
        {
            lock (s_Lock)
            {
                s_CompanyScanTotal = companyCount < 0 ? 0 : companyCount;
                s_CompanyScanCapacity = perScanCapacity < 0 ? 0 : perScanCapacity;
            }
        }

        /// <summary>
        /// 当前生效的**停牌判定窗口**（天）。≤ 400 家城市仍是 5 天；3000 家 / 400 ⇒ 9 天。
        /// 供诊断、单测，以及"为什么这家还没停牌"的解释文案使用。
        /// </summary>
        public static int EffectiveMissingDaysWindow
        {
            get
            {
                lock (s_Lock)
                {
                    return ListedCompanyLink.EffectiveMissingDaysBeforeSuspend(
                        s_CompanyScanTotal, s_CompanyScanCapacity);
                }
            }
        }

        /// <summary>当前游戏日（只读）。供附加模组与诊断做"天数"相关的判断，避免各自猜。</summary>
        public static int DayIndex
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market == null ? 0 : s_Market.DayIndex;
                }
            }
        }

        /// <summary>读回实体绑定（供附加模组诊断、界面与单测）。未上市 ⇒ false 且各 out 为未绑定值。</summary>
        public static bool GetListedCompanyLink(
            string companyId,
            out int entityIndex,
            out int entityVersion,
            out int lastSeenDay,
            out bool playerRenamed)
        {
            entityIndex = ListedCompanyLink.kUnbound;
            entityVersion = ListedCompanyLink.kUnbound;
            lastSeenDay = -1;
            playerRenamed = false;

            lock (s_Lock)
            {
                MarketAsset asset = FindListedAssetLocked(companyId);
                if (asset == null)
                {
                    return false;
                }

                entityIndex = asset.ListedEntityIndex;
                entityVersion = asset.ListedEntityVersion;
                lastSeenDay = asset.ListedLastSeenDay;
                playerRenamed = asset.ListedPlayerRenamed;
                return true;
            }
        }

        /// <summary>
        /// **游戏内改名 ⇒ 同步显示名**（玩家核查项 ④）。
        ///
        /// 口径：
        ///   · 玩家手动改过名（<c>ListedPlayerRenamed</c>）⇒ **拒绝**，游戏名永不复盖玩家名字；
        ///   · 与当前显示名相同 ⇒ 只刷新"观察到的游戏名"，不产生 revision 抖动；
        ///   · 其余 ⇒ 写 <c>DisplayNameZh/En</c>（CS2 的公司品牌名只有一个本地化串，
        ///     与注册时同一口径，两栏同源），<c>s_Revision += 1</c> 让界面立刻刷新。
        ///
        /// 这里**不做**重名校验（与玩家改名不同）：品牌名可能天然重复，
        /// 拒绝同步会让"游戏里改了名、面板还是旧名"，比撞名更难排查。
        /// </summary>
        public static bool SyncListedCompanyName(string companyId, string gameName, out string error)
        {
            error = string.Empty;

            lock (s_Lock)
            {
                MarketAsset asset = FindListedAssetLocked(companyId);
                if (asset == null)
                {
                    error = "Company is not listed";
                    return false;
                }

                string trimmed = gameName == null ? string.Empty : gameName.Trim();
                if (trimmed.Length == 0)
                {
                    error = "Game name is empty";
                    return false;
                }

                if (asset.ListedPlayerRenamed)
                {
                    error = "Player renamed this listing; the game name must not overwrite it";
                    return false;
                }

                if (ListedCompanyLink.SameText(trimmed, asset.DisplayNameZh))
                {
                    asset.ListedEntityName = trimmed;
                    return true;
                }

                string previous = asset.DisplayNameZh;
                asset.DisplayNameZh = trimmed;
                asset.DisplayNameEn = trimmed;
                asset.ListedEntityName = trimmed;
                s_StatusMessage = trimmed + " renamed (in game)";
                ModDiagnostics.Info("上市公司跟随游戏改名: " + companyId + " "
                    + (string.IsNullOrEmpty(previous) ? asset.Symbol : previous) + " → " + trimmed);
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>
        /// **连续未见 ⇒ 停牌**（玩家核查项 ⑦）。阈值由 <see cref="ListedCompanyLink"/> 统一裁定
        /// （<see cref="ListedCompanyLink.kMissingDaysBeforeSuspend"/> 个游戏日）：
        /// 领域层**自己复核**，因此即使调用方算错天数也不会误停牌。
        ///
        /// 语义：
        ///   · 未绑定 / 从未命中 ⇒ false（旧档安全）；
        ///   · 未达阈值 ⇒ false（这是"限流没扫到"，不是"消失"）；
        ///   · 已达阈值 ⇒ 停牌（复用既有 <see cref="SuspendAsset"/> 机制）+ true；
        ///   · 已经停牌 ⇒ false + error（**幂等但不重复计数**，免得每日复核把同一批标的反复报一次）。
        ///
        /// ⚠️ **绝不自动退市**，也绝不改写 <c>RiskWarningState</c>（ST/退市那条线另有主人）。
        /// </summary>
        public static bool SuspendListedCompanyMissing(string companyId, int dayIndex, out string error)
        {
            error = string.Empty;

            lock (s_Lock)
            {
                MarketAsset asset = FindListedAssetLocked(companyId);
                if (asset == null)
                {
                    error = "Company is not listed";
                    return false;
                }

                if (asset.Suspended)
                {
                    // 已经停牌（可能是玩家手动停的）：**返回 false**，绝不重复计一次"新停牌"。
                    // 调用方（扩展的每日复核）用它来统计"今天新停了几家"，
                    // 这里若返回 true，日志会每天把同一批已停牌标的重复报一遍。
                    error = "Asset is already suspended";
                    return false;
                }

                // 有效的"最近一次见到" = max(最近命中日, 人工复牌日)：
                // 玩家手动复牌后计时器从复牌日重新起算，不会第二天又被停牌。
                int lastSeen = ListedCompanyLink.EffectiveLastSeenDay(
                    asset.ListedLastSeenDay, asset.ListedResumedDay);

                // 窗口随城市规模自适应（公司数 / 每次扫描上限 + 1），避免大城市误停牌。
                int window = EffectiveMissingDaysWindow;
                if (!ListedCompanyLink.ShouldSuspendForMissing(
                        asset.ListedEntityIndex, lastSeen, dayIndex, window))
                {
                    error = "Not enough consecutive missing days yet";
                    return false;
                }

                int missing = ListedCompanyLink.MissingDays(lastSeen, dayIndex);
                return SuspendAsset(
                    asset.Id,
                    "本地公司已连续 " + missing + " 个游戏日未被扫描到（实体可能已消失）");
            }
        }

        // ===== 玩家自设上市公司名称（契约 §二十四 追加，只增不改既有签名）=====

        /// <summary>上市公司名字允许的最大**字符数**（中文一个汉字算 1 个字符，不按字节算）。</summary>
        public const int kListedCompanyNameMaxLength = 24;

        /// <summary>
        /// **玩家自设上市公司名称**。
        ///
        /// 名字的唯一事实来源是标的的 <see cref="MarketAsset.DisplayNameZh"/>：
        ///   ① 快照 <c>Assets[].DisplayName</c> 直接读它（界面 / 行情立刻变）；
        ///   ② 存档 <see cref="ListedCompanyStateData.NameZh"/> 也直接读它，
        ///      读档走 <c>MarketEngine.RestoreListedAsset</c> 原样灌回
        ///      ⇒ **只改这一处**即可让界面、行情与存档往返同时生效。
        ///
        /// 校验（任何一条不过都只返回 false + <paramref name="error"/>，**绝不抛异常**）：
        ///   - <paramref name="companyId"/> 必须是一家**已上市**的本地公司；
        ///   - 名字先去首尾空白（全角空格 U+3000 也算空白）再判空；
        ///   - 长度 1..<see cref="kListedCompanyNameMaxLength"/>，按**字符数**计（中文按 1 算）；
        ///   - 不含控制字符 / 换行 / 制表符（会破坏单行表格与存档可读性）；
        ///   - 不得与**其它**标的的显示名重名（忽略大小写与首尾空白，含内置标的）。
        ///
        /// 成功 ⇒ 改名 + <c>s_Revision += 1</c>（界面靠 revision 刷新）+ 诊断日志「旧 → 新」。
        /// </summary>
        public static bool RenameListedCompany(string companyId, string newName, out string error)
        {
            error = string.Empty;

            lock (s_Lock)
            {
                if (string.IsNullOrEmpty(companyId))
                {
                    error = "companyId is required";
                    return false;
                }

                string assetId;
                if (!s_ListedCompanies.TryGetValue(companyId, out assetId))
                {
                    error = "Company is not listed";
                    return false;
                }

                MarketAsset asset = s_Market.FindAsset(assetId);
                if (asset == null)
                {
                    error = "Company is not listed";
                    return false;
                }

                string trimmed = newName == null ? string.Empty : newName.Trim();

                if (trimmed.Length == 0)
                {
                    error = "Name is required";
                    return false;
                }

                if (trimmed.Length > kListedCompanyNameMaxLength)
                {
                    error = "Name must be 1-" + kListedCompanyNameMaxLength + " characters";
                    return false;
                }

                if (ContainsControlCharacter(trimmed))
                {
                    error = "Name must not contain control characters";
                    return false;
                }

                if (IsCompanyNameTaken(trimmed, asset))
                {
                    error = "Name is already used by another company";
                    return false;
                }

                string previous = asset.DisplayNameZh;
                asset.DisplayNameZh = trimmed;
                // 玩家改过名 ⇒ 打上标记：此后**游戏内改名不再覆盖**这个显示名
                //（见 SyncListedCompanyName）。标记随存档往返（ListedCompanyStateData.PlayerRenamed）。
                asset.ListedPlayerRenamed = true;
                s_StatusMessage = trimmed + " renamed";
                ModDiagnostics.Info("上市公司改名: "
                    + (string.IsNullOrEmpty(previous) ? asset.Symbol : previous)
                    + " → " + trimmed);
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>是否含控制字符 / 换行 / 制表符 / 行分隔符（单行表格与存档都不接受）。</summary>
        private static bool ContainsControlCharacter(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsControl(c))
                {
                    return true;
                }

                // U+2028/U+2029/U+0085 不是「控制字符」但同样是**换行类**分隔符，
                // 在单行表格里会把一行撑成两行，因此一并拒绝。
                if (c == '\u2028' || c == '\u2029' || c == '\u0085')
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 名字是否已被**其它**标的占用：忽略大小写与首尾空白，且**包含内置标的**
        /// （玩家把本地公司改成「天际线银行」会和既有股票撞名，界面上无法区分，必须拒绝）。
        /// </summary>
        private static bool IsCompanyNameTaken(string candidate, MarketAsset self)
        {
            System.Collections.Generic.IList<MarketAsset> assets = s_Market.Assets;
            for (int i = 0; i < assets.Count; i++)
            {
                MarketAsset other = assets[i];
                if (other == null || ReferenceEquals(other, self))
                {
                    continue;
                }

                string otherName = other.DisplayNameZh;
                if (string.IsNullOrEmpty(otherName))
                {
                    otherName = other.DisplayNameEn;
                }

                if (string.IsNullOrEmpty(otherName))
                {
                    continue;
                }

                if (string.Equals(otherName.Trim(), candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>恢复默认监管参数并清除全部停牌与全市场熔断（不影响本地上市标的与行情）。</summary>
        public static void ResetRegulation()
        {
            lock (s_Lock)
            {
                s_MarketPriceLimit = 0.10d;
                s_StampDutyPercent = 0d;
                s_LeverageCap = 20d;
                s_MarketHalted = false;
                s_MarketHaltReason = string.Empty;
                // 契约 §三十三：恢复默认值后仍按「当前模式」下发（自由市场 ⇒ 仍为 0 = 不限制）。
                PushFreeMarketMode();
                s_Market.ResetRegulation();

                // ⚠️ `MarketEngine.ResetRegulation` 会把每个标的的涨跌停倍率复位成**板块标准值**
                // （主板 1.0 ⇒ ±10%），但风险警示状态**不会**因此消失 —— 若不在这里回写，
                // 玩家点一次「恢复默认监管参数」就会让 ST 股的涨跌幅从 ±5% 变回 ±10%，
                // 而界面仍显示"其他风险警示（ST）"，两处口径直接打架。
                // 因此重置后必须按风险状态重新同步一次（正常标的写回板块标准值 ⇒ 逐位不变）。
                for (int i = 0; i < s_Market.Assets.Count; i++)
                {
                    MarketAsset asset = s_Market.Assets[i];
                    if (asset == null || asset.RiskState == RiskWarningState.Normal)
                    {
                        continue;
                    }

                    SyncRiskPriceLimit(asset, s_Market.DayIndex);
                }

                s_StatusMessage = "Regulation parameters reset";
                s_Revision += 1;
            }
        }

        /// <summary>
        /// 按符号查找标的（本地上市查重用）。符号不区分大小写。
        /// </summary>
        private static MarketAsset FindAssetBySymbol(string symbol)
        {
            if (string.IsNullOrEmpty(symbol))
            {
                return null;
            }

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (string.Equals(asset.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
                {
                    return asset;
                }
            }

            return null;
        }

        /// <summary>界面切换标的时告知领域层，用于只输出该标的的 K 线。</summary>
        public static void SetSelectedAsset(string assetId)
        {
            lock (s_Lock)
            {
                s_SelectedAssetId = assetId;
                s_Revision += 1;
            }
        }

        /// <summary>
        /// 当前应当输出 K 线的标的 id。
        /// 界面还没上报选择时，回退到第一支已解锁的标的，
        /// 与界面默认选中第一支可交易标的的规则保持一致。
        /// </summary>
        private static string ResolveSelectedAssetId()
        {
            if (!string.IsNullOrEmpty(s_SelectedAssetId) && s_Market.FindAsset(s_SelectedAssetId) != null)
            {
                return s_SelectedAssetId;
            }

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                if (s_Market.Assets[i].Unlocked)
                {
                    return s_Market.Assets[i].Id;
                }
            }

            return s_Market.Assets.Count > 0 ? s_Market.Assets[0].Id : string.Empty;
        }

        /// <summary>
        /// 升级证券交易所。成功后通过 <paramref name="cost"/> 返回需要从
        /// 玩家货币中扣除的升级费用（数值取自 CS1 交易所升级表）。
        /// </summary>
        public static bool UpgradeExchange(out double cost, out string error)
        {
            cost = 0d;
            lock (s_Lock)
            {
                error = string.Empty;
                double freeCash = s_Trading.Account.Cash;
                if (!s_Exchange.TryUpgrade(freeCash, out cost, out error))
                {
                    s_StatusMessage = "交易所升级失败：" + error;
                    s_Revision += 1;
                    return false;
                }

                // 雀币要求交易所达到 3 级，等级变化需要立刻反映到行情引擎。
                s_Market.ExchangeLevel = s_Exchange.Level;
                s_StatusMessage = "证券交易所已升级到 " + s_Exchange.Level.ToString() + " 级";
                ModDiagnostics.Info(string.Format(
                    "Exchange upgraded to level {0}, cost {1}, taxBonus {2}%, weeklyUpkeep {3}",
                    s_Exchange.Level,
                    cost,
                    s_Exchange.TaxBonusPercent,
                    s_Exchange.WeeklyUpkeep));
                s_Revision += 1;
                return true;
            }
        }

        private static void LogLastFill(MarketAsset asset, string phase)
        {
            if (asset == null || s_Trading.Fills.Count == 0)
            {
                return;
            }

            Fill fill = s_Trading.Fills[s_Trading.Fills.Count - 1];
            ModDiagnostics.LogTradeFee(
                asset.Symbol,
                phase,
                Math.Abs(fill.Price * fill.Quantity * asset.Multiplier),
                fill.Fee);
        }

        /// <summary>构建股票解锁条件的简体中文说明。</summary>
        private static string BuildUnlockDescription(MarketAsset asset, double current)
        {
            if (asset.Unlock == UnlockKind.None)
            {
                return "已开放交易";
            }

            string requirement = string.IsNullOrEmpty(asset.UnlockDescriptionZh)
                ? UnlockRules.Describe(asset.Unlock, asset.UnlockThreshold)
                : asset.UnlockDescriptionZh;

            return asset.Unlocked
                ? requirement + " · 已达成"
                : requirement + "（当前 " + UnlockRules.Format(current) + "）";
        }

        public static void SetPaused(bool paused)
        {
            lock (s_Lock)
            {
                s_Paused = paused;
                s_StatusMessage = paused ? "Market paused" : "Market resumed";
                s_Revision += 1;
            }
        }

        public static void ReportMessage(string message)
        {
            lock (s_Lock)
            {
                s_StatusMessage = string.IsNullOrEmpty(message) ? s_StatusMessage : message;
                s_Revision += 1;
            }
        }

        public static void SetCitizenFlow(CitizenFlowSummary flow)
        {
            lock (s_Lock)
            {
                // A009 审查：此处旧实现在合并事故中连写两行完全相同的赋值，删去重复行。
                s_CitizenFlow = flow == null ? new CitizenFlowSummary() : flow.Clone();
                s_Market.SetCitizenFlow(s_CitizenFlow);
                s_Revision += 1;

                // Contract 12 v2.11: prove the CitizenFinance push actually ARRIVED (the
                // NOT-WIRED symptom means the market never saw a usable flow).
                ModDiagnostics.Info("Citizen flow received: participation=" + s_CitizenFlow.ParticipationRate.ToString("0.####")
                    + " netFlow=" + s_CitizenFlow.NetFlow.ToString("0.##")
                    + " wired=" + s_Market.HasCitizenFlowData);
            }
        }

        // =====================================================================
        // 市民 / 机构**真实资金池**（改造 A）：对外入口
        //
        // 分工（与行情引擎）：现金的**账本**在 `MarketEngine`（那里是唯一的买入/卖出收口），
        // 本类只负责：① 把费率与启用标记推进去；② 把视图交给快照；③ 给夹具 / 诊断提供注资入口。
        // =====================================================================

        /// <summary>资金池的只读视图（快照 + 单测 + 诊断共用同一份口径）。</summary>
        public static CitizenCashView BuildCitizenCashView()
        {
            lock (s_Lock)
            {
                return s_Market.BuildCitizenCashView();
            }
        }

        /// <summary>
        /// **注资**：三个桶各加一笔现金并启用资金池（正向累加，负数按 0 处理）。
        ///
        /// 谁会用：单测夹具（给既有用例预先注资，让现金约束不改变它们要测的别的规则）、
        /// 诊断与未来的政策入口。**不是界面按钮** —— 本模组的市民行为全是系统模拟。
        /// </summary>
        public static void SeedCitizenCash(double retailCash, double affluentCash, double institutionCash)
        {
            lock (s_Lock)
            {
                s_Market.SeedCitizenCash(retailCash, affluentCash, institutionCash);
                s_Revision += 1;
            }
        }

        /// <summary>按当前三桶权重把一笔总注资摊到三个桶上。</summary>
        public static void SeedCitizenCashByWeight(double total)
        {
            lock (s_Lock)
            {
                s_Market.SeedCitizenCashByWeight(total);
                s_Revision += 1;
            }
        }

        /// <summary>三桶现金合计（诊断 / 断言用）。</summary>
        public static double CitizenCashTotal
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market.CitizenCashTotal;
                }
            }
        }

        /// <summary>机构实体列表的快照行（每家含真实逐标的持仓，最多 20 行）。</summary>
        public static List<InstitutionRowView> BuildInstitutionRows()
        {
            lock (s_Lock)
            {
                return s_Market.BuildInstitutionRows();
            }
        }

        /// <summary>某只标的的**机构实体**持仓市值（Σ 各家股数 × 现价）。</summary>
        public static double InstitutionValueOf(string assetId)
        {
            lock (s_Lock)
            {
                return string.IsNullOrEmpty(assetId) ? 0d : s_Market.InstitutionValueOf(s_Market.FindAsset(assetId));
            }
        }

        /// <summary>某只标的的**机构实体**持仓股数（Σ 各家）。</summary>
        public static double InstitutionHeldShares(string assetId)
        {
            lock (s_Lock)
            {
                return s_Market.InstitutionHeldShares(assetId);
            }
        }

        /// <summary>机构实体持仓市值合计（Σ 各家 × 逐标的）。</summary>
        public static double InstitutionValueTotal()
        {
            lock (s_Lock)
            {
                return s_Market.InstitutionValueTotal();
            }
        }

        /// <summary>
        /// 把一次「股价异动」情绪冲击注入行情引擎（情绪消费方是市民 `CitizenWeight` 与
        /// 机构 `InstitutionEntityRules.AppetiteFactor`）。
        ///
        /// ⚠️ 只做**转发**，不改异动规则的任何实现：生产路径由异动线在触发时调用同一个引擎方法；
        /// 本入口供诊断与单测复现"herd/panic 对交易的影响"（断言 B⑪）。
        /// </summary>
        public static void NoteAbnormalShock(string assetId, double panicImpulse, double herdImpulse)
        {
            lock (s_Lock)
            {
                s_Market.NoteAbnormalShock(assetId, panicImpulse, herdImpulse);
            }
        }

        /// <summary>某只标的的**机构桶账本值**（= Σ 各家；断言 B⑨ 用）。</summary>
        public static double InstitutionLedgerValue(string assetId)
        {
            lock (s_Lock)
            {
                return s_Market.InstitutionLedgerValue(assetId);
            }
        }

        /// <summary>某机构在某只标的上的**真实持股数**（账本原值；断言 B㉒ 用）。</summary>
        public static double InstitutionHeldSharesOf(string institutionId, string assetId)
        {
            lock (s_Lock)
            {
                return s_Market.InstitutionHeldSharesOf(institutionId, assetId);
            }
        }

        public static double PreviewUnsettledPnl()
        {
            lock (s_Lock)
            {
                return s_Trading.PreviewUnsettledPnl();
            }
        }

        public static void CommitUnsettledPnl()
        {
            lock (s_Lock)
            {
                s_Trading.CommitUnsettledPnl();
                s_Revision += 1;
            }
        }

        /// <summary>
        /// 把玩家钱包镜像到交易账户。**口径：总资产 = 钱包 + 交易所账户**。
        ///
        /// 为什么要把交易所账户加进来：拆账之后钱包只保留到软上限，赎回时钱包会被扣成 0；
        /// 若交易账户仍只认钱包，界面（可用保证金）与下单校验会误判"没钱"，
        /// 玩家明明总资产还有几十亿却一单都下不了。
        /// 交易所账户为 0 时本式与改动前**完全一致**（零回归）；
        /// 快照里给玩家看的"现金"仍是钱包本身，在 <see cref="BuildSnapshot"/> 里再减回去。
        /// </summary>
        public static void SyncExternalCash(double actualPlayerMoney)
        {
            lock (s_Lock)
            {
                s_Trading.SyncExternalCash(actualPlayerMoney + s_ExchangeReserve);
            }
        }

        // ===== 拆账：交易所账户（契约「拆账」；钱包只保留到 WalletLedger.SoftCap）=====

        /// <summary>交易所账户余额。界面口径：总资产 = 钱包（快照 cash）+ 本值。</summary>
        public static long ExchangeAccountReserve
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ExchangeReserve;
                }
            }
        }

        /// <summary>累计转入交易所账户的金额（流水口径，只增不减）。</summary>
        public static long ExchangeAccountTotalCredited
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ExchangeTotalCredited;
                }
            }
        }

        /// <summary>累计从交易所账户赎回补足钱包的金额（流水口径，只增不减）。</summary>
        public static long ExchangeAccountTotalRedeemed
        {
            get
            {
                lock (s_Lock)
                {
                    return s_ExchangeTotalRedeemed;
                }
            }
        }

        /// <summary>
        /// 计算一次钱包收支的拆账方案（**不修改任何状态**）。
        /// 返回真正应写入 <c>PlayerMoney</c> 的增量；<paramref name="reserveDelta"/> 为
        /// 交易所账户增量（正 = 转入，负 = 赎回补足）。
        ///
        /// 调用方必须在**钱包写入成功之后**再调用 <see cref="CommitPlayerWalletTransfer"/>，
        /// 否则会出现"交易所账户记了账、钱包没到账"的丢失。
        /// </summary>
        public static long PlanPlayerWalletTransfer(long wallet, long amount, out long reserveDelta)
        {
            lock (s_Lock)
            {
                WalletLedger.Transfer transfer = WalletLedger.Plan(wallet, s_ExchangeReserve, amount);
                reserveDelta = transfer.ReserveDelta;
                return transfer.WalletDelta;
            }
        }

        /// <summary>
        /// 提交一次交易所账户变动（对应一次成功的钱包写入）。
        /// 正 = 转入（累加 TotalCredited），负 = 赎回（累加 TotalRedeemed，且**不会把 Reserve 扣成负数**）。
        /// 同一笔只能提交一次：重复提交会重复记账。
        /// </summary>
        public static void CommitPlayerWalletTransfer(long reserveDelta)
        {
            lock (s_Lock)
            {
                if (reserveDelta > 0L)
                {
                    if (s_ExchangeReserve > long.MaxValue - reserveDelta)
                    {
                        reserveDelta = long.MaxValue - s_ExchangeReserve;
                    }

                    s_ExchangeReserve += reserveDelta;
                    s_ExchangeTotalCredited = SaturatingAdd(s_ExchangeTotalCredited, reserveDelta);
                }
                else if (reserveDelta < 0L)
                {
                    long redeem = reserveDelta == long.MinValue ? long.MaxValue : -reserveDelta;
                    if (redeem > s_ExchangeReserve)
                    {
                        redeem = s_ExchangeReserve;
                    }

                    s_ExchangeReserve -= redeem;
                    s_ExchangeTotalRedeemed = SaturatingAdd(s_ExchangeTotalRedeemed, redeem);
                }
                else
                {
                    return;
                }

                // 让下一个快照立刻带上新的交易所账户余额（界面无需等下一次行情 tick）。
                s_Revision += 1;
            }
        }

        /// <summary>加法饱和（只用于非负流水累加，避免 long 溢出翻负）。</summary>
        private static long SaturatingAdd(long left, long right)
        {
            if (right > 0L && left > long.MaxValue - right)
            {
                return long.MaxValue;
            }

            return left + right;
        }

        public static double ConsumePendingWalletDelta()
        {
            lock (s_Lock)
            {
                double delta = s_PendingWalletDelta;
                s_PendingWalletDelta = 0d;
                return delta;
            }
        }

        public static void AddServiceFeeIncome(double amount, bool citizenFee)
        {
            lock (s_Lock)
            {
                s_Trading.AddServiceFeeIncome(amount, citizenFee);
                s_Revision += 1;
            }
        }

        public static void SetCityName(string cityName)
        {
            lock (s_Lock)
            {
                if (!string.IsNullOrEmpty(cityName))
                {
                    s_CityName = cityName;
                }
            }
        }

        /// <summary>董事席位只读视图（写快照用；面板要能说清"有几个席位、还能否几次、否掉了什么"）。</summary>
        private static List<DirectorSeatRow> ReadDirectorSeatRowsLocked()
        {
            List<DirectorSeatRow> rows = new List<DirectorSeatRow>();
            if (s_DirectorSeats == null)
            {
                return rows;
            }

            s_DirectorSeats.EnsureInitialized();
            int limit = DirectorSeatRules.kMaxRows;

            for (int i = 0; i < s_DirectorSeats.Assets.Count && rows.Count < limit; i++)
            {
                DirectorSeatAsset seat = s_DirectorSeats.Assets[i];
                if (seat == null || !seat.HasSeat)
                {
                    continue;
                }

                DirectorSeatRow row = new DirectorSeatRow();
                row.AssetId = seat.AssetId;
                row.Symbol = seat.Symbol;
                row.SeatDay = seat.SeatDay;
                row.PercentAtClaim = seat.PercentAtClaim;
                row.VetoLeft = seat.VetoLeft;
                row.VetoUsedCount = seat.VetoUsedCount;
                row.NextReadyDay = seat.NextVetoReadyDay;
                row.Armed = seat.ArmedDay >= 0;
                row.ArmedLabel = seat.ArmedLabel;
                row.BlockedActionId = seat.BlockedActionId;
                row.BlockedDay = seat.BlockedDay;
                row.ThresholdPercent = DirectorSeatRules.kThresholdPercent;
                row.RefreshDays = DirectorSeatRules.kVetoRefreshDays;
                rows.Add(row);
            }

            return rows;
        }

        public static ExchangeSnapshot BuildSnapshot()
        {
            lock (s_Lock)
            {
                ExchangeSnapshot snapshot = new ExchangeSnapshot();
                snapshot.Revision = s_Revision;
                // 政策评估（第一批 ②）：现算，不依赖任何存档字段。
                snapshot.PolicyImpact = BuildPolicyImpact();
                snapshot.LastCapitalActionStatus = s_LastCapitalActionStatus ?? string.Empty;
                snapshot.Dividends = ReadDividendRecords();
                snapshot.MergerArbitrage = ReadMergerArbitrage();
            snapshot.EarningsRecords = ReadEarningsRecords();
            snapshot.EarningsGuidance = ReadPendingGuidances();
            lock (s_Lock)
            {
                snapshot.IpoIssues = ReadIpoRowsLocked();
                snapshot.IpoSubscriptions = ReadIpoSubscriptionRowsLocked();
                snapshot.DirectorSeats = ReadDirectorSeatRowsLocked();
                snapshot.SellPlans = ReadSellPlanRowsLocked();
                snapshot.Dip = ReadDipRowLocked();
                snapshot.BlockTrades = ReadBlockTradeRowsLocked();
                snapshot.ConvertibleBonds = ReadConvertibleRowsLocked();
                snapshot.Funds = ReadFundRowsLocked();
                // 城市托底基金：真实持仓 + 计划参数 + 额度 / 现金 / 盈亏，写 ext.backstop*。
                snapshot.Backstop = ReadBackstopRowLocked();

                double frozenTotal = 0d;
                int allottedTotal = 0;
                int pending = 0;
                for (int i = 0; i < snapshot.IpoIssues.Count; i++)
                {
                    IpoRow row = snapshot.IpoIssues[i];
                    if (row == null)
                    {
                        continue;
                    }

                    frozenTotal += row.Settled ? 0d : row.FrozenCash;
                    allottedTotal += row.AllottedShares;
                    if (!row.Settled)
                    {
                        pending++;
                    }
                }

                snapshot.IpoFrozenTotal = frozenTotal;
                snapshot.IpoAllottedTotal = allottedTotal;
                snapshot.IpoPendingCount = pending;
            }
            // 两融化（方案 A）：上限 / 利率 / 负债 / 利息，界面账户区直接显示。
            snapshot.StockLeverageCap = s_StockLeverageCap;
            snapshot.FinanceRatePercent = s_FinanceRatePercent;
            snapshot.FinanceInterestPaid = s_FinanceInterestPaid;
            snapshot.FinanceInterestToday = s_FinanceInterestToday;
            {
                double financeDebt = 0d;
                for (int i = 0; i < s_Trading.Positions.Count; i++)
                {
                    Position p = s_Trading.Positions[i];
                    if (p != null && p.IsStock)
                    {
                        financeDebt += p.Borrowed + p.AccruedInterest;
                    }
                }

                snapshot.FinanceDebt = financeDebt;
            }
            lock (s_Lock)
            {
                snapshot.Options = ReadOptionRowsLocked();
                snapshot.OptionChain = ReadOptionChainLocked();
                OptionStateData optionBook = EnsureOptionsLocked();
                snapshot.OptionTotalPremiumIn = optionBook.TotalPremiumIn;
                snapshot.OptionTotalPayoutOut = optionBook.TotalPayoutOut;
                snapshot.OptionShortfall = optionBook.TotalShortfall;
            }
                snapshot.CityName = s_CityName;
                snapshot.IsPaused = s_Paused;
                snapshot.MarketOpen = !s_Paused;
                snapshot.OfficeBuildingCount = s_Metrics.OfficeBuildingCount;
                // 遗留字段（v0.5.5）：快照键保留，但**不再**被任何功能当门槛
                //（下单 / 市银行 / 市民贷款 / 监管 / 指数 / 集合竞价都不读它）。
                // 见 Models.cs 的 ExchangeSnapshot.BuildingReady 注释。
                snapshot.BuildingReady = s_Metrics.OfficeBuildingCount > 0;
                snapshot.Liquidity = s_Metrics.Liquidity;
                snapshot.CitizenParticipation = s_CitizenFlow.ParticipationRate;
                snapshot.CitizenNetFlow = s_CitizenFlow.NetFlow;
                snapshot.ActiveCitizenTraders = s_CitizenFlow.ActiveTraders;
                snapshot.CitizenServiceFees = s_CitizenFlow.ServiceFeesPaid;

                // ===== 市民与机构总持仓 / 交易冻结额（契约 §三十四 v1.0）=====
                // 全市场聚合：三桶持仓市值 + 三桶冻结市值（市值 = 股数 × 当前价）。
                // 市银行面板直接读这 8 个字段，快照每 revision 推送 ⇒ 自动随行情刷新。
                double tierRetailHoldings;
                double tierAffluentHoldings;
                double tierInstitutionHoldings;
                double tierRetailFrozen;
                double tierAffluentFrozen;
                double tierInstitutionFrozen;
                s_Market.BuildCitizenTierTotals(
                    out tierRetailHoldings,
                    out tierAffluentHoldings,
                    out tierInstitutionHoldings,
                    out tierRetailFrozen,
                    out tierAffluentFrozen,
                    out tierInstitutionFrozen);
                snapshot.CitizenHoldingsValueRetail = tierRetailHoldings;
                snapshot.CitizenHoldingsValueAffluent = tierAffluentHoldings;
                snapshot.CitizenHoldingsValueInstitution = tierInstitutionHoldings;
                snapshot.CitizenHoldingsValueTotal =
                    tierRetailHoldings + tierAffluentHoldings + tierInstitutionHoldings;
                snapshot.CitizenFrozenValueRetail = tierRetailFrozen;
                snapshot.CitizenFrozenValueAffluent = tierAffluentFrozen;
                snapshot.CitizenFrozenValueInstitution = tierInstitutionFrozen;
                snapshot.CitizenFrozenValueTotal =
                    tierRetailFrozen + tierAffluentFrozen + tierInstitutionFrozen;

                // ===== 市民 / 机构**真实资金池**（改造 A）：13 个聚合键 =====
                // 现金 / 持仓 / 总资产 = cash + citizenHoldingsValue（上面刚算好的持仓市值）。
                // 未启用资金池（旧档 / 领域单测）时这里是全 0 + Engaged=false ⇒ 界面不会
                // 把"没启用"伪装成"现金为 0"（卡片按 Engaged 决定是否渲染资金列）。
                CitizenCashView cashView = s_Market.BuildCitizenCashView();
                snapshot.CitizenCashRetail = cashView.RetailCash;
                snapshot.CitizenCashAffluent = cashView.AffluentCash;
                snapshot.CitizenCashInstitution = cashView.InstitutionCash;
                snapshot.CitizenCashTotal = cashView.CashTotal;
                snapshot.CitizenAssetsRetail = cashView.RetailTotalAssets;
                snapshot.CitizenAssetsAffluent = cashView.AffluentTotalAssets;
                snapshot.CitizenAssetsInstitution = cashView.InstitutionTotalAssets;
                snapshot.CitizenAssetsTotal = cashView.TotalAssets;
                snapshot.CitizenDailyIncome = cashView.DailyIncome;
                snapshot.CitizenDailyExpense = cashView.DailyExpense;
                snapshot.CitizenDailyNetInflow = cashView.DailyNet;
                snapshot.CitizenFeePaidTotal = cashView.CumulativeFees;
                snapshot.CitizenCashEngaged = cashView.Engaged;
                // 基金经理：市民资金池是否启用（0/1）。未启用时外部申购/赎回与盈亏对冲暂停。
                snapshot.FundPoolAvailable = cashView.Engaged ? 1 : 0;
                // A010：存档暂停状态镜像（真源在 Game 层 ExchangePersistence，读档失败保护原文件时置起）。
                snapshot.SaveSuspended = s_SaveSuspended ? 1 : 0;

                // ===== 机构实体化（改造 B）：每家一行 + **真实逐标的持仓** =====
                // 行里的 holdings 是各家的真实股数账本（不是"聚合值 × 权重"折算），
                // 只下发按市值降序的前 20 大持仓；机构桶 = 各家之和（断言 B⑨/B⑳）。
                snapshot.Institutions = s_Market.BuildInstitutionRows();
                snapshot.CitizenInstitutionEntityValue = s_Market.InstitutionValueTotal();
                snapshot.InstitutionNotice = s_Market.InstitutionNotice;


                // ===== 5% 持股锁定（"以桶代主体"）：**聚合 9 键** =====
                // 只发聚合值（哪个桶被锁 / 有几只 / 最少还剩几天），不逐标的 ⇒ 不随标的数量膨胀。
                int lockAssetCount;
                int lockRetailCount;
                int lockAffluentCount;
                int lockInstitutionCount;
                int lockRetailMinDays;
                int lockAffluentMinDays;
                int lockInstitutionMinDays;
                s_Market.BuildBlockHolderLockTotals(
                    out lockAssetCount,
                    out lockRetailCount,
                    out lockAffluentCount,
                    out lockInstitutionCount,
                    out lockRetailMinDays,
                    out lockAffluentMinDays,
                    out lockInstitutionMinDays);
                snapshot.BlockHolderThresholdPercent = BlockHolderLockRules.kBlockHolderThreshold;
                snapshot.BlockHolderLockDays = BlockHolderLockRules.kBlockHolderDays;
                snapshot.BlockHolderLockedAssetCount = lockAssetCount;
                snapshot.BlockHolderRetailLockedCount = lockRetailCount;
                snapshot.BlockHolderAffluentLockedCount = lockAffluentCount;
                snapshot.BlockHolderInstitutionLockedCount = lockInstitutionCount;
                snapshot.BlockHolderRetailMinRemainingDays = lockRetailMinDays;
                snapshot.BlockHolderAffluentMinRemainingDays = lockAffluentMinDays;
                snapshot.BlockHolderInstitutionMinRemainingDays = lockInstitutionMinDays;
                snapshot.StatusMessage = s_StatusMessage;

                // 爆仓统计：累计数据 + 当前强平风险（口径见 LiquidationStatsView 注释）。
                snapshot.Liquidations.Count = s_LiquidationCount;
                snapshot.Liquidations.TotalNotional = s_LiquidationNotional;
                snapshot.Liquidations.TotalLoss = s_LiquidationLoss;
                snapshot.Liquidations.LastDayIndex = s_LastLiquidationDay;
                snapshot.Liquidations.LastSymbol = s_LastLiquidationSymbol;
                snapshot.Liquidations.MarginUsed = s_Trading.Account.MarginUsed;
                snapshot.Liquidations.MaintenanceMargin = s_Trading.Account.MaintenanceMargin;
                snapshot.Liquidations.Equity = s_Trading.Account.Equity;

                // 口径与 TradingEngine.RecalculateAccount **同源**（共用 kMaintenanceMarginRatio）：
                // 单笔维持保证金 = |已占用保证金| × 35%；一笔仓位占用的风险份额按**账户权益**度量，
                // 因此账户级 维持保证金/权益 恰好等于各笔份额之和，「≥100%」与
                // `Equity < maintenance`（真的会被强平）完全等价。
                double accountEquity = s_Trading.Account.Equity;
                double worstRisk = 0d;
                for (int i = 0; i < s_Trading.Positions.Count; i++)
                {
                    Position position = s_Trading.Positions[i];
                    double positionMaintenance =
                        Math.Abs(position.Margin) * TradingEngine.kMaintenanceMarginRatio;
                    double riskPercent = accountEquity > 0.0001d
                        ? positionMaintenance / accountEquity * 100d
                        : (positionMaintenance > 0.0001d ? 999d : 0d);

                    if (riskPercent > worstRisk)
                    {
                        worstRisk = riskPercent;
                        MarketAsset riskAsset = s_Market.FindAsset(position.AssetId);
                        snapshot.Liquidations.RiskSymbol =
                            riskAsset == null ? position.AssetId : riskAsset.Symbol;
                    }
                }

                // 强平是**整户**处置（CloseAll），所以「已达强平的持仓数」只有 0 与「全部持仓」两种；
                // 旧口径「单笔维持保证金 ≥ 该笔保证金」在保证金基数下恒为假（0.35 × 保证金 < 权益），
                // 会让面板永远显示 0 个，与实际正在被强平自相矛盾。
                int atRisk = 0;
                if (s_Trading.Account.MarginCall)
                {
                    atRisk = s_Trading.Positions.Count;
                }

                snapshot.Liquidations.RiskPercent = accountEquity > 0.0001d
                    ? s_Trading.Account.MaintenanceMargin / accountEquity * 100d
                    : worstRisk;
                snapshot.Liquidations.AtRiskCount = atRisk;

                // 大盘综合指数（所有股票参与编制，固定在界面顶部展示）。
                snapshot.MarketIndex = s_Market.BuildIndexView();
                // 期货指数（v0.6.0）：与上面那条**并列但完全独立**的第二条指数
                // （成分只含期货、按持仓量加权、有自己的除数与历史）。
                snapshot.FuturesIndex = s_Market.BuildFuturesIndexView();

                snapshot.Account.StartingCapital = s_Trading.Account.StartingCapital;
                // 拆账：交易账户的 Cash 是**总资产**（钱包 + 交易所账户），玩家看到的"现金"是钱包。
                // 减去 reserve 即回到钱包余额；reserve = 0 时与改动前完全一致。
                snapshot.Account.Cash = s_Trading.Account.Cash + s_Trading.Account.SettledPnl - s_ExchangeReserve;
                snapshot.Account.MarginUsed = s_Trading.Account.MarginUsed;
                snapshot.Account.RealizedPnl = s_Trading.Account.RealizedPnl;
                snapshot.Account.TotalFees = s_Trading.Account.TotalFees;
                snapshot.Account.ServiceFeeIncome = s_Trading.Account.ServiceFeeIncome;
                snapshot.Account.SettledPnl = s_Trading.Account.SettledPnl;
                snapshot.Account.Equity = s_Trading.Account.Equity;
                snapshot.Account.AvailableMargin = s_Trading.Account.AvailableMargin;
                snapshot.Account.MaintenanceMargin = s_Trading.Account.MaintenanceMargin;
                snapshot.Account.MarginCall = s_Trading.Account.MarginCall;
                snapshot.Account.ExchangeLevel = s_Exchange.Level;
                snapshot.Account.InvestmentGains = s_Exchange.InvestmentGains;
                snapshot.Account.TotalUpkeepPaid = s_Exchange.TotalUpkeepPaid;
                snapshot.Account.TotalTaxBonus = s_Exchange.TotalTaxBonus;
                // 拆账：交易所账户余额（界面据此显示 现金 + 交易所账户 = 总资产）。
                snapshot.ExchangeReserve = s_ExchangeReserve;
                snapshot.TradingFeePercent = s_Options.Fees == null ? 0d : s_Options.Fees.RatePercent;
                snapshot.CitizenFeePercent = s_Options.CitizenFeePercent;
                snapshot.Exchange = s_Exchange.BuildView(s_Trading.Account.Cash);
                // 监管执行量：累计税收供子项目统计资金回笼，上市数供其展示。
                snapshot.RegulatorCollectedTotal = s_Trading.RegulatorCollectedTotal;
                snapshot.ListedCompanyCount = s_ListedCompanies.Count;
                // 全市场熔断状态（主交易所面板可据此显示"熔断中"）。
                snapshot.MarketHalted = s_MarketHalted;
                snapshot.HaltReason = s_MarketHaltReason;

                // ===== 龙虎榜（契约 §二十一 v2.9）=====
                snapshot.Leaderboard = LeaderboardEntries();
                snapshot.LeaderboardEnabled = LeaderboardEnabled;
                snapshot.LeaderboardKeepDays = s_LeaderboardSettings.KeepDays;
                // 上榜阈值也推出：UI 空态文案要显示**实际生效**的 X/Y，不能写死。
                snapshot.LeaderboardChangePercent = s_LeaderboardSettings.ChangeThresholdPercent;
                snapshot.LeaderboardTurnoverPercent = s_LeaderboardSettings.TurnoverThresholdPercent;

                // ===== 市债券（契约 §二十 v2.7）=====
                snapshot.CityBond = BondState();
                snapshot.BondPricePercent = BondPricePercent;
                snapshot.BondYieldPercent = BondYieldPercent;
                snapshot.BondDaysToMaturity = BondDaysToMaturity;
                snapshot.BondIssueCap = BondIssueCap;
                snapshot.BondCitizenFlow = s_Bond.CitizenNetFlow;
                snapshot.LastBondOperationStatus = s_LastBondOperationStatus;
                snapshot.LastBondOperationAmount = s_LastBondOperationAmount;

                // ===== 市银行（契约 §十八 v2.5）=====
                snapshot.CityBank = BankAccount();
                snapshot.LastBankOperationStatus = s_LastBankOperationStatus;
                snapshot.LastBankOperationAmount = s_LastBankOperationAmount;
                snapshot.BankCreditScore = BankCreditScore;
                snapshot.BankDepositRatePercent = BankDepositRatePercent;
                snapshot.BankLoanRatePercent = BankLoanRatePercent;
                snapshot.BankAvailableCredit = BankAvailableCredit;

                // ===== 市民贷款 + 违约拍卖（契约 §二十三 v3.0）=====
                snapshot.CitizenLoans = LoanPortfolio();
                snapshot.PendingDisposals = GetPendingDisposals();
                snapshot.AuctionRecords = AuctionRecords();
                snapshot.AuctionAvailable = s_PendingDisposals.Count > 0;
                snapshot.AuctionRequireApproval = s_LoanSettings.RequireApproval;
                snapshot.AuctionPendingCount = s_PendingDisposals.Count;
                snapshot.LastAuctionStatus = s_LastAuctionStatus;
                snapshot.LastAuctionRecovered = s_LastAuctionRecovered;
                snapshot.LastAuctionWriteOff = s_LastAuctionWriteOff;
                snapshot.CitizenLoanRatePercent = s_LoanSettings.InterestPercent;
                snapshot.CitizenLoanTermDays = s_LoanSettings.TermDays;
                snapshot.LoanInstallmentIndexNow = s_LoanInstallmentIndex;
                snapshot.LoanInstallmentTotal = s_LoanInstallmentTotal;
                snapshot.LoanNextInstallmentDayNow = s_LoanNextInstallmentDay;
                // 「逾期天数」必须是天数（旧实现写的是 OverdueCount = 逾期人数，
                // 一旦借款人数修好就会把「21 人逾期」显示成「逾期 21 天」）。
                snapshot.LoanOverdueDays = LoanBookOverdueDays();
                snapshot.LoanPeriodDue = s_LoanPortfolio.PrincipalOutstanding / Math.Max(1, s_LoanInstallmentTotal - s_LoanInstallmentIndex) + CitizenLoanRules.Interest(s_LoanPortfolio.PrincipalOutstanding, s_LoanSettings.InterestPercent, CitizenLoanRules.kDaysPerInstallment);
                snapshot.LoanPrepaymentPenalty = CitizenLoanRules.PrepaymentPenalty(s_LoanPortfolio.PrincipalOutstanding);
                // 契约 §二十三 v3.4：拍卖实时报价（**每次快照重算，不缓存**）。
                // 预计回收与真实拍卖走**同一条** `SettleAuction(claim, poolValue)` 路径。
                double auctionClaim = 0d;
                for (int p = 0; p < s_PendingDisposals.Count; p++)
                {
                    if (s_PendingDisposals[p] != null)
                    {
                        auctionClaim += s_PendingDisposals[p].TotalOwed;
                    }
                }

                double auctionPool = s_PendingDisposals.Count > 0 ? CitizenPoolMarketValue() : 0d;
                double expectedRecovery;
                double expectedWriteOff;
                CitizenLoanRules.SettleAuction(auctionClaim, auctionPool, out expectedRecovery, out expectedWriteOff);

                snapshot.LoanAuctionAssetCount = s_PendingDisposals.Count;
                snapshot.LoanAuctionMarketValue = auctionPool;
                snapshot.LoanAuctionClaim = auctionClaim;
                snapshot.LoanAuctionExpectedRecovery = expectedRecovery;
                snapshot.LoanAuctionHaircutPercent = auctionPool > 0.01d
                    ? (1d - expectedRecovery / auctionPool) * 100d : 0d;
                snapshot.CitizenLoanBook = LoanBook();
                snapshot.CitizenLoanBookCount = s_LoanBook.Count;
                snapshot.InterestPaid = s_LoanPortfolio.InterestPaid;
                snapshot.LoanApprovalModeValue = s_LoanApprovalMode;
                snapshot.LoanPendingApplications = LoanApplications();
                snapshot.LoanPendingCount = s_LoanApplications.Count;
                snapshot.LoanApprovalHistory = LoanApprovalHistory();
                snapshot.LastLoanApprovalStatus = s_LastLoanApprovalStatus;
                snapshot.LoanAuctionCoveragePercent = auctionClaim > 0.01d
                    ? Math.Min(100d, expectedRecovery / auctionClaim * 100d) : 0d;

                // ===== 收购 / 并购（契约 §二十四 v3.2）=====
                snapshot.MergerProposals = GetMergerProposals();
                snapshot.MergerRecords = MergerRecords();
                snapshot.MergerPendingCount = s_MergerProposals.Count;
                snapshot.MergerApprovalRequired = s_MergerSettings.ApprovalRequired;
                snapshot.LastMergerStatus = s_LastMergerStatus;

                // ===== 交割日（结算日）（契约 §十五 v2.0）=====
                snapshot.CitizenFlowWired = s_Market.HasCitizenFlowData;
                snapshot.SettlementEnabled = s_SettlementSettings.Enabled;
                snapshot.SettlementDaysUntilNext = SettlementDaysUntilNext;
                int estimateCount;
                double estimateNotional;
                EstimateSettlement(out estimateCount, out estimateNotional);
                snapshot.SettlementEstimateCount = estimateCount;
                snapshot.SettlementEstimateNotional = estimateNotional;
                snapshot.SettlementPendingCount = s_SettlementPending.Count;
                snapshot.SettlementRecords = new List<SettlementRecordView>();
                for (int r = 0; r < s_SettlementRecords.Count; r++)
                {
                    SettlementRecord record = s_SettlementRecords[r];
                    if (record == null)
                    {
                        continue;
                    }

                    SettlementRecordView view = new SettlementRecordView();
                    view.DayIndex = record.DayIndex;
                    view.AssetCount = record.AssetCount;
                    view.TotalNotional = record.TotalNotional;
                    view.NetImpactPercent = record.NetImpactPercent;
                    view.PlayerAffected = record.PlayerAffected;
                    snapshot.SettlementRecords.Add(view);
                }

                // ===== 股价异动公告（AbnormalMoveRules）=====
                // 只读副本：公告是监管动作，与龙虎榜开关无关（关掉龙虎榜也照常发布公告）。
                snapshot.AbnormalMoveNotices = AbnormalMoveRecords();
                // ===== 股本事件公告（增发 / 回购注销）=====
                // 与上面同一套做法：公告是"公司行为"，与任何开关无关，照常发布。
                snapshot.CapitalActionNotices = CapitalActionRecords();
                snapshot.Abnormal = BuildAbnormalPanelLocked();

                // ===== 突发事件（契约 §十 v1.4）=====
                snapshot.MarketEventMode = s_Events.Mode;
                snapshot.MarketEvents = new List<MarketEventView>();
                for (int e = 0; e < s_Events.Active.Count; e++)
                {
                    ActiveMarketEvent active = s_Events.Active[e];
                    if (active == null)
                    {
                        continue;
                    }

                    MarketEventView view = new MarketEventView();
                    view.Id = active.DefinitionId;
                    view.Name = active.Name;
                    view.Scope = active.Scope;
                    view.Target = active.TargetId;
                    view.Direction = active.Direction;
                    view.MagnitudePercent = active.MagnitudePercent;
                    view.RemainingDays = active.RemainingDays(s_Market.DayIndex);
                    view.AppliedImpact = active.AppliedImpact;
                    snapshot.MarketEvents.Add(view);
                }

                // 可选事件目录：**只读适配** MarketEventCatalog（规则仍只有领域层一份）。
                // 界面「玩家控制」模式下用它渲染可选事件按钮列表。
                MarketEventDefinition[] catalog = MarketEventCatalog.All();
                snapshot.MarketEventOptions = new List<MarketEventOptionView>();
                for (int c = 0; c < catalog.Length; c++)
                {
                    MarketEventDefinition definition = catalog[c];
                    if (definition == null)
                    {
                        continue;
                    }

                    MarketEventOptionView option = new MarketEventOptionView();
                    option.Id = definition.Id;
                    option.Name = definition.NameZh;
                    option.Scope = definition.Scope;
                    option.Sector = definition.Sector;
                    option.Direction = definition.Direction;
                    option.MagnitudePercent = definition.MagnitudePercent;
                    option.DurationDays = definition.DurationDays;
                    option.Summary = definition.SummaryZh;
                    snapshot.MarketEventOptions.Add(option);
                }

                // ===== 交易时段 + 时钟绑定状态（契约 §八，v1.3 起**进快照**）=====
                // 事故（玩家反馈「交易无法连接游戏时钟」）：下面这些键一直**只在本层算，
                // 写入器一个都没写** ⇒ 界面拿不到时钟/时段，只能靠 `auctionPhase == 0` 猜，
                // 而 0 又同时代表"时钟不可用" ⇒ 暂停/首拍前面板一律谎报"未连接游戏时钟"。
                // 现在：时钟三态（就绪 / 推算 / 不可用）+ 当前时刻 + 时段文案全部下发。
                snapshot.ClockReady = s_ClockReady;
                snapshot.ClockInferred = s_ClockReady && s_ClockInferred;
                snapshot.ClockSource = s_ClockSource;
                snapshot.ClockUnavailableReason = s_ClockUnavailableReason;
                snapshot.ClockStatus = ClockStatusText;
                snapshot.TradingSessionState = s_ClockReady && s_TradingSessions.Enabled
                    ? TradingSessionRules.Evaluate(s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes)
                    : TradingSessionRules.StateDisabled;
                // **未连接时钟不能写成"不限时段"**（那是"玩家自己关了限制"的口径，
                // 两者必须能分辨 —— 这正是本层注释一直强调、而快照一直在违反的一条）。
                // 与 `TradingSessionLabel` 属性共用同一份口径（含夜盘 / 冻结 / 推算标注），
                // 避免"状态条说已收盘、竞价条说夜盘"这种自相矛盾的显示。
                snapshot.TradingSessionLabel = DescribeCurrentSessionUnlocked();
                snapshot.TradingSessionNextOpen = TradingSessionNextOpen;
                snapshot.TradingSessionOpen = !s_ClockReady || !s_TradingSessions.Enabled
                    || TradingSessionRules.IsTrading(s_TradingSessions, s_ClockDayOfWeek, s_ClockMinutes);
                snapshot.TradingSessionDayOfWeek = s_ClockDayOfWeek;
                snapshot.TradingSessionMinutes = s_ClockMinutes;
                snapshot.TradingSessionEnabled = s_TradingSessions.Enabled;
                // v0.5.5：「周末休市」已取消 ⇒ 这个**遗留键**恒写 false（键保留，快照键集合不变），
                // 免得界面/附加模组拿到 true 又去显示"周末休市"。
                snapshot.CloseOnWeekends = false;
                // 夜盘只对期货开放（Contract 29 v1.0）：快照给出"当前是否为夜盘"，
                // 界面据此显示"夜盘（仅期货）"而不是"已收盘"。
                snapshot.NightSession = s_ClockReady
                    && s_TradingSessions.Enabled
                    && TradingSessionRules.IsNightSession(s_ClockMinutes);

                string selectedAssetId = ResolveSelectedAssetId();

                // ===== 集合竞价 + 隔夜挂单（AUCTION-OVERNIGHT-DESIGN.md §五）=====
                // ① 当前时段 + 剩余分钟（「集合竞价（可撤单）剩余 X 分钟」）
                // ② 虚拟撮合价 / 虚拟成交量 / 未匹配量（**当前选中标的**，与蜡烛图同一口径）
                // ③ 挂单列表（含可否撤）
                // ④ 隔夜挂单笔数（界面单独一栏）
                int auctionPhase = ComputeAuctionPhase();
                snapshot.AuctionPhase = auctionPhase;
                snapshot.AuctionPhaseLabel = AuctionRules.PhaseLabel(auctionPhase, s_ClockMinutes);
                snapshot.AuctionRemainingMinutes =
                    AuctionRules.RemainingMinutes(auctionPhase, s_ClockMinutes);
                snapshot.OvernightOrderCount = s_AuctionBook.OvernightActiveCount;
                snapshot.AuctionOrders = AuctionOrders();

                MarketAsset auctionAsset = s_Market.FindAsset(selectedAssetId);
                // 已退市（被并购吸收）的标的一律**不显示竞价条**：
                // 它的价格已冻结、成交量恒为 0、也不接受任何挂单（开仓 / 平仓都拒），
                // 再给一个"虚拟开盘价"就是假象（玩家会以为它还能参与集合竞价）。
                if (auctionAsset != null && !auctionAsset.Delisted)
                {
                    double auctionLimitUp = auctionAsset.LimitUpPrice(ActivePriceLimit);
                    double auctionLimitDown = auctionAsset.LimitDownPrice(ActivePriceLimit);
                    double auctionPreviousClose = auctionAsset.PreviousClose > 0.000001d
                        ? auctionAsset.PreviousClose
                        : auctionAsset.Price;
                    AuctionQuoteView auctionQuote = AuctionRules.BuildQuote(
                        s_AuctionBook.Orders,
                        auctionAsset.Id,
                        auctionPreviousClose,
                        auctionLimitUp,
                        auctionLimitDown);
                    snapshot.AuctionVirtualPrice = auctionQuote.VirtualPrice;
                    snapshot.AuctionVirtualVolume = auctionQuote.VirtualVolume;
                    snapshot.AuctionUnmatchedVolume = auctionQuote.UnmatchedVolume;
                    snapshot.AuctionImbalance = auctionQuote.Imbalance;
                }
                else
                {
                    snapshot.AuctionVirtualPrice = 0d;
                    snapshot.AuctionVirtualVolume = 0d;
                    snapshot.AuctionUnmatchedVolume = 0d;
                    snapshot.AuctionImbalance = 0d;
                }

                // 契约 §三十三：快照上的涨跌停也必须是**生效**幅度（自由市场模式 ⇒ 0 = 不限制），
                // 否则界面会显示一个实际上不生效的 ±10%。
                double quotePriceLimit = ActivePriceLimit;

                for (int i = 0; i < s_Market.Assets.Count; i++)
                {
                    MarketAsset asset = s_Market.Assets[i];
                    AssetQuote quote = new AssetQuote();
                    quote.Id = asset.Id;
                    quote.Symbol = asset.Symbol;
                    // 风险警示名称前缀（"ST" / "*ST"）：只改**快照显示名**，
                    // 绝不改 asset.DisplayNameZh —— 否则存档里的公司名会被反复加前缀。
                    // 非风险标的：DecoratedName 原样返回，逐字不变。
                    quote.DisplayName = RiskWarningRules.DecoratedName(asset.RiskState, asset.DisplayNameZh);
                    quote.Kind = asset.Kind;
                    quote.Price = asset.Price;
                    quote.PreviousClose = asset.PreviousClose;
                    quote.Change = asset.Change;
                    quote.ChangePercent = asset.ChangePercent;
                    quote.Bid = asset.BestBid;
                    quote.Ask = asset.BestAsk;
                    quote.Volume = asset.Volume;
                    quote.OpenInterest = asset.OpenInterest;
                    quote.Volatility = asset.Volatility;
                    quote.Multiplier = asset.Multiplier;
                    quote.MarginRate = asset.MarginRate;
                    // 市场冲击：深度用于界面估算订单冲击成本，冲击值为当前尚未回归的临时冲击。
                    quote.DepthNotional = asset.EffectiveDepth;
                    quote.ImpactPercent = asset.ImpactOffset * 100d;
                // 契约 §九 v1.3：总股本与市值（界面显示；游戏化近似口径）。
                quote.BasePrice = asset.BasePrice;
                quote.Shares = asset.Shares;
                quote.MarketCap = asset.MarketCap;
                quote.EventImpact = asset.EventImpact;
                    // 市民持仓：界面用它在底部空白区展示每只标的的市民持仓占比。
                    quote.CitizenHoldingValue = asset.CitizenHoldingValue;
                    quote.CitizenHoldingQuantity = asset.CitizenHoldingQuantity;
                    quote.CitizenSharePercent = asset.CitizenSharePercent;
                    quote.CitizenFloatPercent = asset.CitizenFloatPercent;
                    quote.ExpiryDay = asset.ExpiryDay;
                    quote.DaysToExpiry = asset.Kind == AssetKind.Futures ? Math.Max(0, asset.ExpiryDay - s_Market.DayIndex) : 0;
                    quote.HasPosition = false;
                    quote.PositionQuantity = 0;
                    quote.Unlocked = asset.Unlocked;
                    quote.UnlockCurrent = asset.UnlockCurrent;
                    quote.UnlockRequired = asset.Unlock == UnlockKind.None ? 0d : asset.UnlockThreshold;
                    quote.UnlockProgress = quote.UnlockRequired <= 0.0001d
                        ? 1d
                        : Math.Max(0d, Math.Min(1d, asset.UnlockCurrent / quote.UnlockRequired));
                    quote.UnlockDescription = BuildUnlockDescription(asset, quote.UnlockCurrent);
                    // 监管执行状态：停牌、板块涨跌停（具体价格，供界面直接显示）、本地上市标记。
                    quote.Suspended = asset.Suspended;
                    quote.SuspendReason = asset.SuspendReason ?? string.Empty;
                    quote.PriceLimitPercent = asset.EffectivePriceLimit(quotePriceLimit) * 100d;
                    quote.DailyLimitUp = asset.LimitUpPrice(quotePriceLimit);
                    quote.DailyLimitDown = asset.LimitDownPrice(quotePriceLimit);
                    quote.IsLocalListing = asset.IsLocalListing;
                    // 本地上市公司的 companyId（**不等于**标的 Id：Id = "LC_" + companyId）。
                    // 附加模组的「已上市」清单按 companyId 索引，因此必须单独下发这一栏，
                    // 否则调用方只能拿 Id 去猜，两个 id 一混用现价就回填不上（见 Models.cs 的注释）。
                    quote.ListedCompanyId = asset.ListedCompanyId ?? string.Empty;
                    // 契约 §二十四 v3.5：已退市（被并购吸收）。界面据此灰显 + 禁用下单。
                    quote.Delisted = asset.Delisted;

                    // 股价异动监管（AbnormalMoveRules）：等级 + 预告 + 市民/机构锁定到期日。
                    // 预告距离由 MarketEngine 每拍用实时价格重算（-1 = 无数据 / -2 = 已异动）。
                    quote.AbnormalMoveLevel = asset.AbnormalMoveLevel;
                    quote.AbnormalMoveSinceDay = asset.AbnormalMoveSinceDay;
                    quote.AbnormalHaltDay = asset.AbnormalHaltDay;
                    quote.PercentToUpTrigger = asset.AbnormalUpTriggerPercent;
                    quote.PercentToDownTrigger = asset.AbnormalDownTriggerPercent;
                    // 本组距离对应的窗口：3 = 一般异动（累计偏离 ±20%）/ 5 = 严重异动（±60%）。
                    // 两个距离取的是"3 日与 5 日里**更近**的那个"，所以必须把窗口一起下发，
                    // 否则界面说不清"这个 X% 是离一般异动还是离严重异动"。
                    quote.AbnormalWindowDays = asset.AbnormalWindowDays;
                    quote.ForecastTriggerKind = string.IsNullOrEmpty(asset.AbnormalForecastKind)
                        ? AbnormalMoveForecastKind.None
                        : asset.AbnormalForecastKind;
                    quote.AbnormalLockedUntilDay = asset.AbnormalLockUntilDay;

                    // 风险警示与退市（监管面板「风险警示与退市」区）。
                    // 每个标的 9 个键：状态码 / 状态名 / 前缀 / 原因 / 起始日 /
                    // 整理期剩余 / 整理期进度 / 是否已进入 ±10% 阶段 / 是否禁止开仓。
                    quote.RiskState = (int)asset.RiskState;
                    quote.RiskStateName = RiskWarningRules.Describe(asset.RiskState);
                    quote.RiskPrefix = RiskWarningRules.DisplayPrefix(asset.RiskState);
                    quote.RiskReason = asset.RiskReason ?? string.Empty;
                    quote.RiskStateSinceDay = asset.RiskStateSinceDay;
                    quote.RiskDelistingDaysRemaining = RiskWarningRules.DelistingDaysRemaining(
                        asset.RiskState, asset.DelistingDayIndex);
                    quote.RiskDelistingDayIndex = asset.RiskState == RiskWarningState.Delisting
                        ? asset.DelistingDayIndex
                        : 0;
                    quote.RiskDelistingLimited = asset.RiskState == RiskWarningState.Delisting
                        && !RiskWarningRules.IsDelistingFreePrice(asset.RiskState, asset.DelistingDayIndex);
                    quote.RiskBlocksOpening = RiskWarningRules.BlocksOpening(asset.RiskState);
                    // ===== 新股上市（v0.5.5）：上市初期无涨跌幅 + 限售股 =====
                    // 逐项下发、界面**不重算**：剩余不限涨跌幅日数与解除日都依赖"上市日 vs 当前日"，
                    // 自由流通股本依赖"总股本 − 限售股"，任何一处让前端自己推都会与领域层分叉。
                    quote.ListingNoLimitDays = ListingRules.NoPriceLimitDaysRemaining(
                        asset.ListingDayIndex, s_Market.DayIndex);
                    quote.RestrictedShares = asset.RestrictedShares > 0d ? asset.RestrictedShares : 0d;
                    quote.RestrictedPercent = asset.RestrictedPercent();
                    quote.RestrictedReleaseDay = ListingRules.NextReleaseDay(
                        asset.ListingDayIndex, asset.RestrictedSharesMinor, asset.RestrictedSharesMajor);
                    quote.FreeFloatShares = asset.FreeFloatShares();
                    quote.ListingNotice = asset.ListingNotice == null ? string.Empty : asset.ListingNotice;
                    // 股本事件公告（增发 / 回购注销）：与上市公告**分两条下发**，界面各显示一条。
                    quote.CapitalActionNotice = asset.CapitalActionNotice == null
                        ? string.Empty
                        : asset.CapitalActionNotice;
                    // ===== 总股本硬约束：**可买量**逐项下发（与下单闸门同源，界面不重算）=====
                    // 每标的 3 键：可买量（向下取整，与闸门用同一个整数口径）/ 玩家多头持仓 / 市民持仓。
                    // 限售股已有 `restrictedShares`，因此"限售 R"不需要新键（每标的 +3 键）。
                    // ⚠️ 期货不受股本约束：界面必须按 `kind == stock` 判断，不要拿 availableShares 显示期货。
                    // 可买量必须同时扣掉玩家多头与托底基金真实持仓；但 `HeldByPlayer`
                    // 仍只下发玩家自己的股数（界面文案是"已持有"，不能把国家队算成玩家）。
                    double playerHeldShares = ShareSupplyRules.PlayerHeldShares(s_Trading.Positions, asset.Id);
                    ShareSupplyView supply = ShareSupplyRules.Compute(
                        asset, playerHeldShares + BackstopHeldSharesOf(asset.Id));
                    quote.AvailableShares = supply.AvailableWholeShares;
                    quote.HeldByPlayer = playerHeldShares;
                    quote.HeldByCitizens = supply.CitizenHeldShares;
                    // ===== 下单单位（手）+ 板块准入门槛：与下单闸门**同源**下发 =====
                    // 每标的 5 键：板块代码 / 1 手股数 / 最低买入手数 / 最低买入股数 / 散户可买否。
                    // 界面**不许**用 priceLimitPercent 反推板块（默认幅度可被监管改写），
                    // 也不许自己算"最低买多少股"（否则会出现"界面能点、下单被拒"）。
                    // 期货不是股份 ⇒ 手数三项下发 0（"不适用"），界面按 kind == stock 判断。
                    // 板块本身永远下发真实枚举值（期货也有板块归属，与 A 股无对应关系但语义一致）。
                    quote.Board = BoardAccessRules.BoardCode(asset.Board);
                    if (asset.Kind == AssetKind.Stock)
                    {
                        quote.LotSizeShares = BoardAccessRules.LotShares;
                        quote.MinBuyLots = BoardAccessRules.MinBuyLots(asset.Board);
                        quote.MinBuyShares = BoardAccessRules.MinBuyShares(asset.Board);
                    }
                    else
                    {
                        quote.LotSizeShares = 0;
                        quote.MinBuyLots = 0;
                        quote.MinBuyShares = 0;
                    }

                    quote.RetailCanBuy = BoardAccessRules.RetailCanBuy(asset.Board);
                    // 涨跌停封单（`SEALED-ORDER-DESIGN.md` §四）：**合计**股数 + 市民占比。
                    // 不生效（自由市场 / 幅度 0）时队列必然为空 ⇒ 四项恒为 0，
                    // 界面按 priceLimitPercent <= 0 显示「—」而不是 0。
                    // 玩家部分 = 100 − 市民占比，因此不需要额外的玩家键（每标的只 +4 键）。
                    quote.SealedBuyVolume = asset.SealedBuyVolume;
                    quote.SealedSellVolume = asset.SealedSellVolume;
                    quote.SealedBuyCitizenPercent = asset.SealedBuyVolume > 0.000001d
                        ? asset.SealedBuyCitizen / asset.SealedBuyVolume * 100d
                        : 0d;
                    quote.SealedSellCitizenPercent = asset.SealedSellVolume > 0.000001d
                        ? asset.SealedSellCitizen / asset.SealedSellVolume * 100d
                        : 0d;
                    // K 线：只对界面选中的标的输出（每根 5 个数字，全量推送会拖慢 UI）。
                    // 已完成蜡烛 + 正在形成中的那根，因此图表随每个 tick 刷新。
                    quote.SessionOpen = asset.SessionOpen;
                    quote.SessionHigh = asset.SessionHigh;
                    quote.SessionLow = asset.SessionLow;
                    if (string.Equals(asset.Id, selectedAssetId, StringComparison.OrdinalIgnoreCase))
                    {
                        MarketEngine.WriteFlatCandles(asset, quote.Candles);
                        // 与 candles 一一对应的时刻（游戏分钟）：界面按它把日内序列
                        // 重采样成 5/15/30/60 分钟，坐标轴也用它画真实时间刻度。
                        MarketEngine.WriteCandleTimes(asset, quote.CandleTimes);
                        // 日线（每游戏日一根）：日K / 周K 周期的数据源。
                        // 日内序列一天有 288 根、上限 240 根，永远聚不出日线，必须单独给。
                        MarketEngine.WriteDailyCandles(asset, quote.DailyCandles);
                        MarketEngine.WriteDailyCandleTimes(asset, quote.DailyCandleTimes);
                    }

                    snapshot.Assets.Add(quote);
                }

                for (int i = 0; i < s_Trading.Positions.Count; i++)
                {
                    Position position = s_Trading.Positions[i];
                    MarketAsset asset = s_Market.FindAsset(position.AssetId);
                    if (asset == null)
                    {
                        continue;
                    }

                    PositionView view = new PositionView();
                    view.Id = position.Id;
                    view.AssetId = position.AssetId;
                    view.Symbol = asset.Symbol;
                    view.Side = position.Side;
                    view.Quantity = position.Quantity;
                    view.EntryPrice = position.EntryPrice;
                    view.MarkPrice = position.Side == PositionSide.Long ? asset.BestBid : asset.BestAsk;
                    view.Multiplier = position.Multiplier;
                    view.Leverage = position.Leverage;
                    view.Margin = position.Margin;
                    view.UnrealizedPnl = position.UnrealizedPnl;
                    view.ReturnOnMargin = position.Margin <= 0.0001d ? 0d : position.UnrealizedPnl / position.Margin * 100d;
                    // 已被平仓竞价单冻结的股数（队列是唯一事实来源，见 AuctionBook.PendingCloseVolume）。
                    view.FrozenQuantity = s_AuctionBook.PendingCloseVolume(position.Id);
                    // 两融化：担保比例与负债（界面持仓行的「担保比例」列直接用，前端不得自算）。
                    // 与强平判定共用 PositionCollateralRatio：空头按补券成本重估，
                    // 否则界面会因为沿用多头公式而把「空头下跌」显示成危险仓。
                    view.Borrowed = position.Borrowed;
                    view.AccruedInterest = position.AccruedInterest;
                    view.CollateralRatioPercent =
                        LeverageMarginRules.PositionCollateralRatio(position, view.MarkPrice) * 100d;
                    view.OverCap = position.OverCap;
                    snapshot.Positions.Add(view);

                    for (int quoteIndex = 0; quoteIndex < snapshot.Assets.Count; quoteIndex++)
                    {
                        AssetQuote quote = snapshot.Assets[quoteIndex];
                        if (string.Equals(quote.Id, position.AssetId, StringComparison.OrdinalIgnoreCase))
                        {
                            quote.HasPosition = true;
                            quote.PositionQuantity += position.Quantity;
                            quote.PositionSide = position.Side;
                            break;
                        }
                    }
                }

                int fillStart = Math.Max(0, s_Trading.Fills.Count - 30);
                for (int i = s_Trading.Fills.Count - 1; i >= fillStart; i--)
                {
                    Fill fill = s_Trading.Fills[i];
                    FillView view = new FillView();
                    view.Id = fill.Id;
                    view.Symbol = fill.Symbol;
                    view.Side = fill.Side;
                    view.Action = fill.Action;
                    view.Quantity = fill.Quantity;
                    view.Price = fill.Price;
                    view.Fee = fill.Fee;
                    view.RegulatorTax = fill.RegulatorTax;
                    view.RealizedPnl = fill.RealizedPnl;
                    view.DayIndex = fill.DayIndex;
                    view.Message = fill.Message;
                    snapshot.Fills.Add(view);
                }

                // ===== 涨跌停封单合计（`SEALED-ORDER-DESIGN.md` §四）=====
                // 两个**顶层聚合键**（万元口径），不随标的数量膨胀；不生效时恒为 0。
                snapshot.SealedBuyValueTotal = TotalSealedValue(SealedSide.Buy);
                snapshot.SealedSellValueTotal = TotalSealedValue(SealedSide.Sell);
                // 玩家自己的封单（每笔一行）：界面「撤单」按钮靠它拿到 orderId。
                snapshot.PlayerSealedOrders = BuildPlayerSealedOrderViews();

                snapshot.Factors = s_Market.BuildFactorViews(s_Metrics);
                return snapshot;
            }
        }

        // =====================================================================
        // 突发事件（契约 §十 v1.4）
        // =====================================================================

        /// <summary>突发事件状态（模式 / 生效中事件 / 确定性种子），进存档。</summary>
        private static MarketEventState s_Events = new MarketEventState();

        /// <summary>随机模式的当日触发概率（由设置推入；默认低频）。</summary>
        private static double s_EventProbability = 0.15d;

        /// <summary>
        /// 「玩家手动触发大盘级事件」的掷骰计数器（v0.6.3）。
        ///
        /// 与自动调度的 <see cref="MarketEventState.RollCounter"/> **刻意分开**：
        /// 玩家点按钮不能扰动自动调度（个股 / 板块）的骰子序列 ——
        /// 否则"同一天先点一次按钮"会让当天自动事件换人，读档前后对不上。
        /// 递增它是为了让**连点多次**拿到不同的掷骰（否则 5 次触发全是同一条事件）。
        /// </summary>
        private static int s_ManualMarketRolls;

        // ===== 交割日（结算日）（契约 §十五 v2.0）=====
        /// <summary>交割日设置（默认：开 / 阈值 1,000,000 / 周期 30 日 / 整仓）。</summary>
        private static SettlementSettings s_SettlementSettings = new SettlementSettings();
        /// <summary>最近一次已完成的交割日。</summary>
        private static int s_LastSettlementDay = -1;

        // ===== 市银行（契约 §十八 v2.5）=====
        /// <summary>市银行设置（默认开；利率/额度可配置）。</summary>
        private static CityBankSettings s_BankSettings = new CityBankSettings();
        /// <summary>玩家在市银行的账户（进存档）。</summary>
        private static CityBankAccount s_BankAccount = new CityBankAccount();
        /// <summary>最近一次银行操作的结果码与金额（契约 §十八 v2.6，界面据此提示）。</summary>
        private static string s_LastBankOperationStatus = string.Empty;
        private static double s_LastBankOperationAmount;

        /// <summary>当前正在执行的银行操作名（deposit/withdraw/borrow/repay），仅用于诊断日志。</summary>
        private static string s_CurrentBankOp = string.Empty;

        /// <summary>
        /// 记录一次银行操作的结果（统一出口，避免漏记），并打一条**诊断日志**（契约 §十八 v2.10）。
        /// 日志一行看全：who / amount / status / 账户余额 / 剩余授信 / 信誉 / 利率
        /// —— 一眼区分"被额度拒"与"记账没生效"。
        /// </summary>
        private static string RecordBankOperation(string status, double amount)
        {
            s_LastBankOperationStatus = status;
            s_LastBankOperationAmount = status == CityBankStatus.Ok ? amount : 0d;
            ModDiagnostics.Info("Bank op: " + s_CurrentBankOp
                + " amount=" + amount.ToString("0.00")
                + " status=" + status
                + " deposit=" + s_BankAccount.Deposit.ToString("0.00")
                + " loan=" + s_BankAccount.Loan.ToString("0.00")
                + " credit=" + BankAvailableCredit.ToString("0.00")
                + " score=" + BankCreditScore.ToString("0.000")
                + " rate=" + BankLoanRatePercent.ToString("0.00") + "%");
            return status;
        }
        /// <summary>当前这批待结算项所属的交割日（记录日期用它）。</summary>
        private static int s_PendingSettlementDay = -1;
        /// <summary>等待分批结算的项（进存档）。</summary>
        private static List<SettlementPendingItem> s_SettlementPending = new List<SettlementPendingItem>();
        /// <summary>最近若干次交割记录（进存档）。</summary>
        private static List<SettlementRecord> s_SettlementRecords = new List<SettlementRecord>();

        /// <summary>当前模式（off / random / manual）。</summary>
        public static string MarketEventModeSetting
        {
            get
            {
                lock (s_Lock)
                {
                    s_Events.EnsureInitialized();
                    return s_Events.Mode;
                }
            }
        }

        /// <summary>
        /// 当前游戏日索引（**只读适配**）。
        /// 供 UI 层手动触发突发事件时传 dayIndex（`TriggerMarketEvent` 的第三个参数），
        /// 与 `ApplyCityTick` 内部推进事件用的是同一个来源（<see cref="MarketEngine.DayIndex"/>）。
        /// </summary>
        public static int CurrentDayIndex
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Market.DayIndex;
                }
            }
        }

        // ===== 政策评估（玩法建议书第一批 ②）=====
        //
        // 事故：监管页改涨跌停 / 印花税 / 杠杆之后，界面只在「当下」跳一下数字，
        // 没有任何地方告诉玩家「改了之后市场到底怎么了」⇒ 所有政策调整都是盲调。
        //
        // 这里只记「哪天、改了哪项、改成多少」；对比统计在 PolicyImpactRules 里**现算**
        // （从已有的日线蜡烛 + 指数历史取数），因此**不新增存档字段**，
        // 读档后历史从 0 开始积累，行为与新开档一致（不会凭空编出政策效果）。

        /// <summary>政策变更日志（旧 → 新，最多 <see cref="PolicyImpactRules.kMaxRecords"/> 条）。</summary>
        private static readonly List<PolicyImpactRecord> s_PolicyChanges = new List<PolicyImpactRecord>();

        /// <summary>最近一次「提议公司行动」的结果文案（界面直显；不进存档，读档后为空）。</summary>
        private static string s_LastCapitalActionStatus = string.Empty;

        /// <summary>最近一次公司行动提议的结果（空字符串 = 本次存档还没提过）。</summary>
        public static string LastCapitalActionStatus
        {
            get
            {
                lock (s_Lock)
                {
                    return s_LastCapitalActionStatus ?? string.Empty;
                }
            }
        }

        /// <summary>读取日成交量用的临时缓存（避免每次分配）。</summary>
        private static readonly List<double> s_PolicyVolumeScratch = new List<double>();

        /// <summary>「游戏日 → 全市场日成交量」临时字典（只在 <see cref="BuildPolicyImpact"/> 里用）。</summary>
        private static readonly Dictionary<int, double> s_PolicyVolumeByDay = new Dictionary<int, double>();

        /// <summary>
        /// 记一条政策变更。<b>只在值真的变了时调用</b>（每 tick 重复推同一个值不该产生记录）。
        /// 同一项政策在同一天内重复调用只保留最后一条（覆盖 <see cref="PolicyImpactRecord.ValueText"/>）。
        /// </summary>
        public static void RecordPolicyChange(string key, string label, string valueText)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            lock (s_Lock)
            {
                int day = s_Market.DayIndex;
                PolicyImpactRecord last = s_PolicyChanges.Count == 0
                    ? null
                    : s_PolicyChanges[s_PolicyChanges.Count - 1];
                if (last != null && string.Equals(last.Key, key, StringComparison.Ordinal) && last.DayIndex == day)
                {
                    last.Label = label ?? string.Empty;
                    last.ValueText = valueText ?? string.Empty;
                    return;
                }

                PolicyImpactRecord record = new PolicyImpactRecord();
                record.Key = key;
                record.Label = label ?? string.Empty;
                record.ValueText = valueText ?? string.Empty;
                record.DayIndex = day;
                s_PolicyChanges.Add(record);
                while (s_PolicyChanges.Count > PolicyImpactRules.kMaxRecords)
                {
                    s_PolicyChanges.RemoveAt(0);
                }
            }
        }

        /// <summary>政策变更记录（旧 → 新）的只读副本。</summary>
        public static List<PolicyImpactRecord> ReadPolicyChanges()
        {
            lock (s_Lock)
            {
                List<PolicyImpactRecord> copy = new List<PolicyImpactRecord>(s_PolicyChanges.Count);
                for (int i = 0; i < s_PolicyChanges.Count; i++)
                {
                    copy.Add(s_PolicyChanges[i]);
                }

                return copy;
            }
        }

        /// <summary>
        /// 算出每项政策的**前后对比**（新 → 旧）。数据全部来自现成的日线蜡烛与指数历史：
        /// · 成交量 = 全市场各标的日成交量之和（不是单只标的，避免个股噪音冒充政策效果）；
        /// · 波动 = 大盘指数日收益率标准差。
        /// 历史不够时该行 <see cref="PolicyImpactRow.HasVerdict"/> = false（界面显示「—」）。
        /// </summary>
        public static List<PolicyImpactRow> BuildPolicyImpact()
        {
            lock (s_Lock)
            {
                List<PolicyImpactRow> rows = new List<PolicyImpactRow>();
                if (s_PolicyChanges.Count == 0)
                {
                    return rows;
                }

                int window = PolicyImpactRules.kWindowDays;
                int lastCompleted = s_Market.DayIndex - 1;

                // ---------- 全市场日成交量（按游戏日聚合）----------
                s_PolicyVolumeByDay.Clear();
                int earliestDay = int.MaxValue;
                if (lastCompleted >= 0)
                {
                    int maxDays = window * 2 + 4;
                    IList<MarketAsset> assets = s_Market.Assets;
                    for (int i = 0; i < assets.Count; i++)
                    {
                        s_Market.ReadCompletedDailyVolumes(assets[i], maxDays, s_PolicyVolumeScratch);
                        int count = s_PolicyVolumeScratch.Count;
                        for (int k = 0; k < count; k++)
                        {
                            int day = lastCompleted - (count - 1 - k);
                            double running;
                            if (s_PolicyVolumeByDay.TryGetValue(day, out running))
                            {
                                s_PolicyVolumeByDay[day] = running + s_PolicyVolumeScratch[k];
                            }
                            else
                            {
                                s_PolicyVolumeByDay[day] = s_PolicyVolumeScratch[k];
                            }

                            if (day < earliestDay)
                            {
                                earliestDay = day;
                            }
                        }
                    }
                }

                List<double> volumes = new List<double>();
                int volumesFirstDay = 0;
                if (earliestDay != int.MaxValue && lastCompleted >= earliestDay)
                {
                    volumesFirstDay = earliestDay;
                    for (int day = earliestDay; day <= lastCompleted; day++)
                    {
                        double value;
                        volumes.Add(s_PolicyVolumeByDay.TryGetValue(day, out value) ? value : 0d);
                    }
                }

                // ---------- 大盘指数日收盘 ----------
                List<double> closes = new List<double>();
                MarketIndexView indexView = s_Market.BuildIndexView();
                if (indexView != null && indexView.History != null)
                {
                    closes = indexView.History;
                }

                int closesFirstDay = closes.Count > 0 ? lastCompleted - (closes.Count - 1) : 0;

                for (int i = s_PolicyChanges.Count - 1; i >= 0; i--)
                {
                    rows.Add(PolicyImpactRules.Build(
                        s_PolicyChanges[i], volumes, volumesFirstDay, closes, closesFirstDay, lastCompleted, window));
                }

                return rows;
            }
        }

        /// <summary>由游戏层推入模式与当日触发概率。</summary>
        public static void ConfigureMarketEvents(string mode, double probability)
        {
            lock (s_Lock)
            {
                s_Events.EnsureInitialized();
                s_Events.Mode = MarketEventMode.Normalize(mode);
                s_EventProbability = probability < 0d ? 0d : (probability > 1d ? 1d : probability);
                s_Revision += 1;
            }
        }

        /// <summary>生效中的事件（只读副本，供快照与界面）。</summary>
        public static List<ActiveMarketEvent> ActiveMarketEvents()
        {
            lock (s_Lock)
            {
                s_Events.EnsureInitialized();
                List<ActiveMarketEvent> list = new List<ActiveMarketEvent>();
                for (int i = 0; i < s_Events.Active.Count; i++)
                {
                    if (s_Events.Active[i] != null)
                    {
                        list.Add(s_Events.Active[i].Clone());
                    }
                }

                return list;
            }
        }

        /// <summary>
        /// 触发一个**指定目录 id** 的突发事件（玩家显式入口；随机调度已不再复用本方法）。
        ///
        /// 冲击**只走引擎的市值归一公式**（ApplyEventShock → ComputeImpactRate），
        /// 因此与玩家下单同一条路径、天然有界；并且照旧受涨跌停与
        /// MaxValuationMultiple（默认 50×）绝对上界约束。
        /// 返回是否真的触发了。
        /// </summary>
        public static bool TriggerMarketEvent(string definitionId, string targetId, int dayIndex)
        {
            lock (s_Lock)
            {
                MarketEventDefinition definition = MarketEventCatalog.Find(definitionId);
                if (definition == null)
                {
                    s_StatusMessage = "未知的突发事件：" + definitionId;
                    s_Revision += 1;
                    return false;
                }

                return TriggerMarketEventCore(definition, targetId, dayIndex);
            }
        }

        /// <summary>
        /// **玩家手动触发「大盘级」事件**（v0.6.3 玩家要求）：
        /// 「大盘（全市场）级事件改为**只由玩家触发**，不再自动触发。」
        ///
        /// 玩家点一次 ⇒ 从 <see cref="MarketEventCatalog.MarketWide"/>（8 条：4 利好 / 4 利空）
        /// 按 <see cref="MarketEventDefinition.Weight"/> 抽一条 ⇒ **立即施加到全市场**。
        ///
        /// 与 <see cref="TriggerMarketEvent"/> 走**同一条装配 / 施加路径**
        /// （`TriggerMarketEventCore`），因此所有既有约束原样生效：
        /// * 受 <see cref="MarketEventState.kMaxActive"/>（64）限制 —— 第 65 个被**拒绝并给出原因**；
        /// * 保留 ±<see cref="MarketEventRules.kMaxStackedImpact"/> 叠加夹子、**无去重**；
        /// * 自由市场模式下利空 ×2（与其他手动入口一致）；
        /// * 状态提示含**事件名 + 方向 + 幅度**（"突发事件：X（market，利空 -8%）"）。
        ///
        /// 抽取是**确定性**的：同一存档 + 同一天 + 同一触发次数 ⇒ 同一条事件（读档不能刷）。
        /// 计数器 <see cref="s_ManualMarketRolls"/> 与自动调度的 `RollCounter` **分开**，
        /// 所以玩家点按钮不会扰动自动调度的骰子序列。
        /// </summary>
        public static bool TriggerMarketWideEvent(int dayIndex)
        {
            lock (s_Lock)
            {
                MarketEventDefinition[] catalog = MarketEventCatalog.MarketWide();
                if (catalog.Length == 0)
                {
                    s_StatusMessage = "大盘级事件目录为空，无法触发";
                    s_Revision += 1;
                    return false;
                }

                s_Events.EnsureInitialized();
                s_ManualMarketRolls += 1;
                double roll = MarketEventRules.RollDeterministic(
                    s_Events.Seed, dayIndex, s_ManualMarketRolls);
                MarketEventDefinition picked = MarketEventRules.PickDefinition(roll, catalog);
                if (picked == null)
                {
                    s_StatusMessage = "大盘级事件抽取失败：目录里没有可用的条目";
                    s_Revision += 1;
                    return false;
                }

                ModDiagnostics.Info("Market-wide event requested by player: " + picked.Id
                    + " roll=" + roll.ToString("0.####"));
                return TriggerMarketEventCore(picked, string.Empty, dayIndex);
            }
        }

        /// <summary>
        /// 手动触发入口的**唯一装配 / 施加路径**（<see cref="TriggerMarketEvent"/> 与
        /// <see cref="TriggerMarketWideEvent"/> 共用 —— 两条路必须同约束，不许各写一遍）。
        /// 调用方**必须已持有** <see cref="s_Lock"/>。
        /// </summary>
        private static bool TriggerMarketEventCore(
            MarketEventDefinition definition, string targetId, int dayIndex)
        {
            s_Events.EnsureInitialized();
            if (s_Events.Active.Count >= MarketEventState.kMaxActive)
            {
                s_StatusMessage = "同时生效的突发事件已达上限";
                s_Revision += 1;
                return false;
            }

            ActiveMarketEvent active = new ActiveMarketEvent();
            active.DefinitionId = definition.Id;
            active.Name = definition.NameZh;
            active.Scope = definition.Scope;
            active.Direction = definition.Direction;
            // 契约 §三十三：自由市场模式下**利空**冲击 ×2（利好不变）。
            // 乘法必须发生在幅度归一化（NormalizeMagnitude 的 ±30% 夹取）**之前**，
            // 否则倍数会被上限吞掉；逐日分摊与引擎的 ±30% 上限都在这之后。
            double magnitudePercent = definition.MagnitudePercent;
            if (definition.Direction < 0 && FreeMarketMode)
            {
                magnitudePercent *= MarketEventRules.kFreeMarketBearishShockMultiplier;
            }

            active.MagnitudePercent = MarketEventRules.NormalizeMagnitude(magnitudePercent);
            active.StartDay = dayIndex;
            active.EndDay = dayIndex + Math.Max(1, definition.DurationDays) - 1;

            if (string.Equals(definition.Scope, MarketEventScope.Market, StringComparison.Ordinal))
            {
                active.TargetId = string.Empty;
            }
            else if (string.Equals(definition.Scope, MarketEventScope.Sector, StringComparison.Ordinal))
            {
                active.TargetId = definition.Sector;
            }
            else
            {
                active.TargetId = targetId == null ? string.Empty : targetId;
                if (string.IsNullOrEmpty(active.TargetId))
                {
                    s_StatusMessage = "该事件需要指定标的";
                    s_Revision += 1;
                    return false;
                }
            }

            // v0.6.2（玩家要求）：**解除「同一类型 / 同一标的不得重复」**。
            // 原来的 FindConflict 守卫已删除 —— 同一标的可以同期叠加多个事件
            // （利好 + 利空并存、同类型重复叠加都合法）。
            // 叠加后的数值安全由 ApplyEventToMarket 里的 ±kMaxStackedImpact 物理夹子保证
            // （那不是限制：不拦事件、不改列表，只夹累计冲击，防止价格穿透 0）。

            // 契约 §十 v1.4 修正：板块事件若**一个标的都没命中**（例如城里没有该行业），
            // 不得占用 kMaxActive 名额、也不留下一条空事件。
            if (ApplyEventToMarket(active) == 0)
            {
                s_StatusMessage = "该事件的板块/标的当前没有任何匹配标的，已忽略：" + active.Name;
                s_Revision += 1;
                return false;
            }

            s_Events.Active.Add(active);
            s_Events.TriggersTotal += 1;
            s_StatusMessage = "突发事件：" + active.Name + "（" + active.Scope + "，"
                + (active.Direction >= 0 ? "利好 +" : "利空 ") + active.MagnitudePercent.ToString("0.#") + "%）";
            s_Revision += 1;
            return true;
        }

        /// <summary>
        /// **自定义突发事件入口**（契约 §十 v1.9）：供外部模组（例如自然灾害模组）打「灾害 × 严重度 × 受灾产业」。
        ///
        /// 与 <see cref="TriggerMarketEvent"/> **同风格、同约束**，**没有任何后门**：
        /// * `scope` ∈ `market` / `asset` / `sector`（大小写不敏感），其它值一律拒绝；
        /// * `targetId` 语义随 scope：`asset` ⇒ **标的 id**（必须存在）；`sector` ⇒ **行业板块**
        ///   （<see cref="MarketAsset.SectorName"/> 的值，如 `Industry`/`Commerce`）；`market` ⇒ 忽略；
        /// * `direction` **只接受 +1 / -1**（利好/利空）；`magnitudePercent` 走
        ///   <see cref="MarketEventRules.NormalizeMagnitude"/>（夹在 ±30，NaN/Infinity 拒绝）；
        /// * `durationDays` 必须 ≥ 1（上限 365）；
        /// * 冲击**只走** <see cref="MarketEngine.ApplyEventShock"/>（按市值归一 + 涨跌停 + 估值上界），
        ///   并受 <see cref="MarketEventState.kMaxActive"/> 限制；命中 0 个标的一律拒绝且**不占名额**。
        ///
        /// 返回是否真的触发（失败时不改任何价格，并通过状态消息说明原因）。
        /// </summary>
        public static bool TriggerCustomMarketEvent(
            string scope,
            string targetId,
            int direction,
            double magnitudePercent,
            int durationDays,
            string nameZh,
            string nameEn,
            int dayIndex)
        {
            lock (s_Lock)
            {
                // ---- 参数校验（任何一项不合法都拒绝，且不产生任何价格影响）----
                string normalizedScope = scope == null ? string.Empty : scope.Trim().ToLowerInvariant();
                bool scopeOk = normalizedScope == MarketEventScope.Market
                    || normalizedScope == MarketEventScope.Asset
                    || normalizedScope == MarketEventScope.Sector;
                if (!scopeOk)
                {
                    s_StatusMessage = "自定义事件被拒：未知作用域 '" + (scope ?? string.Empty) + "'";
                    s_Revision += 1;
                    return false;
                }

                if (direction != 1 && direction != -1)
                {
                    s_StatusMessage = "自定义事件被拒：方向只能是 +1 或 -1";
                    s_Revision += 1;
                    return false;
                }

                if (double.IsNaN(magnitudePercent) || double.IsInfinity(magnitudePercent))
                {
                    s_StatusMessage = "自定义事件被拒：幅度不是有限数";
                    s_Revision += 1;
                    return false;
                }

                // 契约 §三十三：自由市场模式下**利空**冲击 ×2（利好不变）。
                // 倍数必须在幅度归一化（±30%）**之前**生效，否则会被上限吞掉。
                double scaledMagnitude = magnitudePercent;
                if (direction < 0 && FreeMarketMode)
                {
                    scaledMagnitude *= MarketEventRules.kFreeMarketBearishShockMultiplier;
                }

                double magnitude = MarketEventRules.NormalizeMagnitude(scaledMagnitude);
                if (Math.Abs(magnitude) < 0.0001d)
                {
                    s_StatusMessage = "自定义事件被拒：幅度为 0（不会产生任何影响）";
                    s_Revision += 1;
                    return false;
                }

                if (durationDays < 1 || durationDays > 365)
                {
                    s_StatusMessage = "自定义事件被拒：时长必须在 1~365 游戏日之间";
                    s_Revision += 1;
                    return false;
                }

                if (normalizedScope == MarketEventScope.Asset)
                {
                    if (string.IsNullOrEmpty(targetId) || s_Market.FindAsset(targetId) == null)
                    {
                        s_StatusMessage = "自定义事件被拒：找不到标的 '" + (targetId ?? string.Empty) + "'";
                        s_Revision += 1;
                        return false;
                    }
                }
                else if (normalizedScope == MarketEventScope.Sector)
                {
                    if (string.IsNullOrEmpty(targetId))
                    {
                        s_StatusMessage = "自定义事件被拒：行业板块作用域必须给出板块名";
                        s_Revision += 1;
                        return false;
                    }
                }

                s_Events.EnsureInitialized();
                if (s_Events.Active.Count >= MarketEventState.kMaxActive)
                {
                    s_StatusMessage = "自定义事件被拒：同时生效的突发事件已达上限";
                    s_Revision += 1;
                    return false;
                }

                // ---- 组装 ----
                ActiveMarketEvent active = new ActiveMarketEvent();
                active.DefinitionId = "custom:" + normalizedScope;
                active.Name = string.IsNullOrEmpty(nameZh)
                    ? (string.IsNullOrEmpty(nameEn) ? "自定义事件" : nameEn)
                    : nameZh;
                active.Scope = normalizedScope;
                active.Direction = direction;
                active.MagnitudePercent = magnitude;
                active.StartDay = dayIndex;
                active.EndDay = dayIndex + durationDays - 1;
                active.TargetId = normalizedScope == MarketEventScope.Market
                    ? string.Empty
                    : (targetId == null ? string.Empty : targetId.Trim());

                // v0.6.2（玩家要求）：**解除「同一类型 / 同一标的不得重复」**。
                // 原来的 FindConflict(..., true) 守卫已删除：大盘 × 大盘、大盘 × 定向、
                // 同板块 / 同标的重复**一律允许**；数值安全由 ApplyEventToMarket 里的
                // ±kMaxStackedImpact 物理夹子保证（只夹累计冲击，不拦事件）。

                // ---- 施加（唯一价改入口；命中 0 ⇒ 拒绝且不占名额）----
                if (ApplyEventToMarket(active) == 0)
                {
                    s_StatusMessage = "自定义事件被拒：该作用域当前没有任何匹配标的（" + active.Scope + "）";
                    s_Revision += 1;
                    return false;
                }

                s_Events.Active.Add(active);
                s_Events.TriggersTotal += 1;
                s_StatusMessage = "自定义事件：" + active.Name + "（" + active.Scope + "，"
                    + (direction >= 0 ? "利好 +" : "利空 ") + magnitude.ToString("0.#") + "%，"
                    + durationDays + " 日）";
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>
        /// 把**一份日份额**的事件冲击施加到所有受影响的标的上（**唯一**的价改入口）。
        /// 返回**命中**的标的数（0 表示该作用域当前没有任何匹配标的）。
        ///
        /// 契约 §十 v1.13（玩家反馈修复）：份额只有**真的改到价**时才计入
        /// <see cref="ActiveMarketEvent.AppliedShares"/>；休市 / 熔断 / 停牌挡下的那一份
        /// **不计数、不丢弃**，由 <see cref="ReapplyActiveEvents"/> 在下次能改价时补发。
        /// </summary>
        private static int ApplyEventToMarket(ActiveMarketEvent active)
        {
            bool landed;
            return ApplyEventToMarket(active, out landed);
        }

        /// <summary>同上，并通过 <paramref name="landed"/> 回报"这一份额是否真的落到了价格上"。</summary>
        private static int ApplyEventToMarket(ActiveMarketEvent active, out bool landed)
        {
            landed = false;
            int matched = 0;
            int changed = 0;
            int capped = 0;

            // 冲击波及面聚合（替代"逐标的打一行"，见 ModDiagnostics.kMaxLinesPerTick）
            int shockAssets = 0;
            double shockDeltaSum = 0d;
            double shockMaxDelta = 0d;
            string shockMaxSymbol = string.Empty;
            int span = active.ShareCount;
            double percentPerDay = active.MagnitudePercent * active.Direction / span;
            double notional = percentPerDay;   // 仅用于日志显示
            // 夜盘（21:00–02:30）期货仍交易 ⇒ "全市场冻结"不再等价于"这个标的不能改价"：
            // 必须**逐标的**判定（MarketFrozen + FrozenAssetIds）。旧写法只看全市场标志，
            // 结果 00:05 这类夜盘尾段里，事件份额会打到已冻结的股票上（"休市价格却在动"）。
            bool marketFrozen = IsPriceFrozenNow();

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null)
                {
                    continue;
                }

                // 契约 §十 v1.4 修正：板块作用域匹配的是**行业板块**（Sector），
                // 不是上市板（Board 只有 MainBoard/RiskWarning/GrowthBoard，与行业无关）。
                if (!MarketEventRules.AppliesTo(active, asset.Id, asset.SectorName))
                {
                    continue;
                }

                matched += 1;

                // 停牌 / 冻结的标的**本份额不改价**（与价格冻结契约一致），
                // 但这份份额不会被吞掉 —— 没落地 ⇒ 不计数 ⇒ 下次补发（见 ReapplyActiveEvents）。
                // 契约 §二十四 v3.5：**已退市**的标的一律不改价。大盘级 / 板块级事件走的是
                // AppliesTo（只看作用域），旧实现里它们会照常打到被收购方身上 ⇒ 探针实测
                // 读档后第一拍 B 的价格从 10.102906729311 被事件改成 10.09936448007。
                if (asset.Delisted || asset.Suspended || marketFrozen || s_Market.IsAssetFrozen(asset.Id))
                {
                    continue;
                }

                // 契约 §十 v1.11：按声明幅度**均分到每一天**直接改价（不走深度归一）。
                // v0.6.2：解除「同一标的不得重复」之后，同一标的可能同时挂多个事件
                // ⇒ 必须给累计冲击一个**物理夹子**：|EventImpact| ≤ kMaxStackedImpact（±50%），
                // 否则 10 个 −18% 的事件会叠成 −180%，价格直接穿透 0（只能兜到 0.1 元）。
                // 这不是业务限制（不拦事件、不拦重复）：空间不够就只施加剩余额度，
                // 完全没有空间就把这份份额按"已排期"处理（不逐拍重试，见下面的 landed 记账）。
                bool cappedByStackLimit;
                double sharePercent = MarketEventRules.ClampStackedShare(
                    asset.EventImpact, percentPerDay, out cappedByStackLimit);
                if (cappedByStackLimit)
                {
                    capped += 1;
                }

                if (sharePercent == 0d)
                {
                    continue;   // 已经顶在 ±50% 上，这份份额没有物理空间
                }

                double before = asset.Price;
                s_Market.ApplyEventPercent(asset, sharePercent);
                double delta = asset.Price / (before > 0.0001d ? before : 1d) - 1d;
                active.AppliedImpact += delta;
                if (Math.Abs(delta) > 1e-12d)
                {
                    // 只有价格真的变了才算"落地"（涨跌停/上界把幅度吃干净 ⇒ 不算落地，留到下次）。
                    changed += 1;
                }

                // 契约 §十 v1.10 诊断：**聚合**记录波及标的数 / 平均幅度 / 最大幅度与对应标的。
                // 旧实现逐个标的打一行（19 标的 ⇒ 19 行 "事件冲击" + 19 行 "Event shock detail"）
                // 是玩家报「间歇性卡顿」的直接来源之一。
                shockAssets += 1;
                shockDeltaSum += delta;
                if (Math.Abs(delta) > Math.Abs(shockMaxDelta))
                {
                    shockMaxDelta = delta;
                    shockMaxSymbol = asset.Symbol ?? string.Empty;
                }
            }

            if (changed > 0 || capped > 0)
            {
                // 被 ±kMaxStackedImpact 夹住的份额同样算"已排期"：物理空间没了，
                // 逐拍重试只会白烧 CPU（且会让事件永远删不掉）。
                landed = true;
                active.AppliedShares += 1;
                // 个股价格已经变了 ⇒ 大盘点位必须**当场**同步，
                // 否则界面出现"个股跌了、大盘没动"（或反之）的不一致。
                if (changed > 0)
                {
                    s_Market.RefreshMarketIndex();
                }
            }

            // 汇总一行（替代旧的"逐标的各一行"）：波及面 + 平均/最大幅度一个标的。
            ModDiagnostics.Info("事件生效: " + active.DefinitionId
                + " 命中=" + matched + " 个标的"
                + " 实际改价=" + shockAssets + " 个"
                + " 平均幅度=" + (shockAssets > 0 ? (shockDeltaSum / shockAssets * 100d).ToString("0.####") : "0") + "%"
                + " 最大=" + (shockMaxDelta * 100d).ToString("0.####") + "%(" + shockMaxSymbol + ")"
                + " 天数=" + span
                + (capped > 0 ? "（其中 " + capped + " 个标的已顶在 ±" + (MarketEventRules.kMaxStackedImpact * 100d).ToString("0.#") + "% 叠加夹子上）" : string.Empty)
                + (landed || matched == 0 ? string.Empty : "（休市/停牌：本份额已排期，可改价时补发）"));

            // 冲击明细也收成一行（MarketEngine 侧累计的计数）。
            int detailCount;
            int detailBlocked;
            double detailWantSum;
            MarketEngine.TakeShockDetailStats(out detailCount, out detailBlocked, out detailWantSum);
            if (detailCount > 0)
            {
                ModDiagnostics.Info("冲击明细汇总: " + detailCount + " 个标的"
                    + " 平均期望=" + (detailWantSum / detailCount).ToString("0.####") + "%"
                    + (detailBlocked > 0 ? " 被拦=" + detailBlocked + " 个（涨跌停/估值上界）" : " 无拦截"));
            }

            return matched;
        }

        /// <summary>
        /// 每 tick 推进事件：随机调度（确定性掷骰）+ 到期清理 + 记录累计影响。
        /// 休市/熔断/停牌时**不当场改价**（价格冻结契约），缺的那份份额**排队补发**。
        /// </summary>
        private static void AdvanceMarketEvents(CityMetrics metrics, int dayIndex)
        {
            s_Events.EnsureInitialized();
            s_Events.RollDay(dayIndex);

            // 契约 §十 v1.11 / v1.13：把**到期前应发、却还没落到价格上**的日份额补齐
            // （幅度已在 ApplyEventToMarket 里按天数均分），否则一个 3 天的事件只在第 1 天生效 ✗。
            ReapplyActiveEvents(dayIndex);

            if (string.Equals(s_Events.Mode, MarketEventMode.Random, StringComparison.Ordinal))
            {
                // ===== ① 大盘级事件：**不再自动触发**（玩家要求，v0.6.3）=====
                // v0.6.2 这里曾是「每天一次大盘级**无条件**抽取」：只要掷骰落到 market 层级就必定
                // 触发，不看当日概率 / 冷却 / 当天次数 / 活动数量。玩家现在要求：
                //   「大盘（全市场）级事件改为**只由玩家触发**，不再自动触发。」
                // ⇒ 整段抽取已删除，`MarketEventRules.TryRollMarketTier` 同时停用（恒 false）。
                //   大盘级 8 条**只能**经 `ExchangeStore.TriggerMarketWideEvent`
                //   （界面「事件」页签顶部「触发大盘事件」按钮）由玩家显式触发。
                // 下面 ② 的随机调度也只从 `MarketEventCatalog.AutoSchedule()`（**不含大盘级**）里抽，
                // 所以"自动抽到大盘"这条路也不存在了 —— 否则 100 个游戏日里仍会漏进约 8/72 的大盘事件。

                double roll;
                if (MarketEventRules.TryRollRandom(s_Events, dayIndex, s_EventProbability, out roll))
                {
                    // v0.6.3（玩家要求）：自动调度**只从非大盘目录**里抽 ⇒ 大盘级事件永不自动触发。
                    // 个股 / 板块仍按原权重自动发生（这是玩家明确保留的行为）。
                    MarketEventDefinition picked = MarketEventRules.PickDefinition(
                        roll, MarketEventCatalog.AutoSchedule());
                    if (picked != null)
                    {
                        ActiveMarketEvent active = new ActiveMarketEvent();
                        active.DefinitionId = picked.Id;
                        active.Name = picked.NameZh;
                        active.Scope = picked.Scope;
                        active.Direction = picked.Direction;
                        active.MagnitudePercent = MarketEventRules.NormalizeMagnitude(picked.MagnitudePercent);
                        active.StartDay = dayIndex;
                        active.EndDay = dayIndex + Math.Max(1, picked.DurationDays) - 1;
                        active.TargetId = string.Equals(picked.Scope, MarketEventScope.Asset, StringComparison.Ordinal)
                            ? PickEventTargetAsset(picked)
                            : (string.Equals(picked.Scope, MarketEventScope.Sector, StringComparison.Ordinal)
                                ? picked.Sector
                                : string.Empty);

                        // v0.6.2（玩家要求）：**解除「同一类型 / 同一标的不得重复」**。
                        // 原来的 ConflictsWithActive 守卫已删除 —— 随机调度也允许把事件叠在
                        // 同一个标的上（甚至同类型重复）。数值安全由 ApplyEventToMarket 的
                        // ±kMaxStackedImpact 物理夹子保证（只夹累计冲击，不拦事件）。
                        if (!string.Equals(picked.Scope, MarketEventScope.Asset, StringComparison.Ordinal)
                            || !string.IsNullOrEmpty(active.TargetId))
                        {
                            // 没命中任何标的 ⇒ 丢弃且**不占名额**（下次仍可再掷）。
                            if (ApplyEventToMarket(active) > 0)
                            {
                                s_Events.Active.Add(active);
                                ModDiagnostics.Info("Market event triggered: " + active.Name
                                    + " scope=" + active.Scope + " target=" + active.TargetId
                                    + " magnitude=" + active.MagnitudePercent.ToString("0.#") + "%");
                                s_Revision += 1;
                            }
                        }
                    }
                }
            }

            s_Events.PruneExpired(dayIndex);
        }

        /// <summary>
        /// 组装一个**大盘级**事件的运行时条目（**已废弃，v0.6.3 不再有调用方**）。
        ///
        /// v0.6.2 只有「无条件自动抽取」用它（口径：不乘自由市场利空 ×2）。那段抽取已被
        /// 玩家要求删除，大盘级事件改走手动入口 <see cref="TriggerMarketWideEvent"/> ⇒
        /// `TriggerMarketEventCore`（与其他手动入口同一条路径，含利空 ×2）。
        /// 方法本身保留只为不打断既有探针 / 外部模组的源码编译，行为不变。
        /// </summary>
        private static ActiveMarketEvent BuildMarketEvent(MarketEventDefinition definition, int dayIndex)
        {
            ActiveMarketEvent active = new ActiveMarketEvent();
            active.DefinitionId = definition.Id;
            active.Name = definition.NameZh;
            active.Scope = MarketEventScope.Market;
            active.Direction = definition.Direction;
            active.MagnitudePercent = MarketEventRules.NormalizeMagnitude(definition.MagnitudePercent);
            active.StartDay = dayIndex;
            active.EndDay = dayIndex + Math.Max(1, definition.DurationDays) - 1;
            active.TargetId = string.Empty;
            return active;
        }

        /// <summary>
        /// 每 tick 把**到期前应发、但还没真正落到价格上**的日份额补齐（每个份额只发一次）。
        ///
        /// 契约 §十 v1.13（玩家反馈修复，事故：`命中=6 个标的 平均冲击=0% 天数=6`）：
        /// 旧实现"每 tick 都发一份、休市就 `continue` 丢掉"，于是
        /// ① **休市 / 熔断期间的份额被静默吞掉、永不补发** ⇒ 事件对个股 0% 影响 ✗；
        /// ② 开盘时段一个游戏日里有多个 tick ⇒ 同一份日份额被重复发好几次 ✗。
        ///
        /// 现在按 <see cref="ActiveMarketEvent.AppliedShares"/> 记账：第 N 天最多发 N 份，
        /// 被休市 / 停牌挡住的那份留到下一次能改价时补（表现为**开盘跳空**），
        /// 累计效应恰好等于声明幅度。
        /// </summary>
        private static void ReapplyActiveEvents(int dayIndex)
        {
            for (int i = 0; i < s_Events.Active.Count; i++)
            {
                ActiveMarketEvent active = s_Events.Active[i];
                if (active == null)
                {
                    continue;
                }

                // 第 N 天应已发 N 份（StartDay 当天创建时已发第 1 份）。
                int dueShares = dayIndex - active.StartDay + 1;
                int span = active.ShareCount;
                if (dueShares > span)
                {
                    dueShares = span;
                }

                if (dueShares < 1)
                {
                    dueShares = 1;
                }

                while (active.AppliedShares < dueShares)
                {
                    bool landed;
                    if (ApplyEventToMarket(active, out landed) == 0)
                    {
                        break;   // 命中 0 个标的 ⇒ 不再重试
                    }

                    if (!landed)
                    {
                        break;   // 休市 / 停牌 ⇒ 本份额留着，下一次能改价时补发
                    }
                }
            }
        }
        /// <summary>
        /// 按**事件的选标规则**挑一个标的作为单标的事件目标（契约 §十 v0.5.4）。
        ///
        /// 旧实现是「全市场按 (RollCounter + Seed) 取模」⇒ "矿难事故"会打在随便一张合约上，
        /// 玩家无从预判。现在交给 <see cref="MarketEventRules.SelectAssetTarget"/>：
        /// 只在该事件的 <see cref="MarketEventDefinition.TargetSector"/> 行业里挑股票，
        /// 且**确定性**（种子 + 游戏日 + 计数器派生，读档不会换目标）。
        /// </summary>
        private static string PickEventTargetAsset(MarketEventDefinition definition)
        {
            if (s_Market.Assets.Count == 0)
            {
                return string.Empty;
            }

            double roll = MarketEventRules.RollDeterministic(
                s_Events.Seed, s_Market.DayIndex, s_Events.RollCounter + kEventTargetRollSalt);
            return MarketEventRules.SelectAssetTarget(definition, s_Market.Assets, roll);
        }

        /// <summary>选标的掷骰的盐：避开触发掷骰那一串哈希，避免"触发日"与"选中谁"强相关。</summary>
        private const int kEventTargetRollSalt = 7919;

        /// <summary>
        /// **交割日（结算日）**（契约 §十五 v2.0）：每 PeriodDays 游戏日一次，把**市民侧**持仓
        /// 名义市值超过阈值的仓位**强制平仓结算**；**玩家仓位永不参与**（豁免）。
        /// </summary>
        private static void AdvanceSettlement(CityMetrics metrics, bool marketFrozen)
        {
            if (metrics == null || !s_SettlementSettings.Enabled)
            {
                return;
            }

            s_SettlementSettings.Normalize();

            if (SettlementRules.IsSettlementDay(
                    metrics.DayIndex, s_SettlementSettings.PeriodDays, s_LastSettlementDay))
            {
                s_LastSettlementDay = metrics.DayIndex;
                s_PendingSettlementDay = metrics.DayIndex;
                s_SettlementPending.Clear();

                for (int i = 0; i < s_Market.Assets.Count; i++)
                {
                    MarketAsset asset = s_Market.Assets[i];
                    if (asset == null)
                    {
                        continue;
                    }

                    double holdings = asset.CitizenHoldingQuantity * asset.Price;
                    if (!SettlementRules.ShouldSettle(holdings, s_SettlementSettings.Threshold))
                    {
                        continue;
                    }

                    double notional = SettlementRules.SettleNotional(
                        holdings, s_SettlementSettings.Threshold, s_SettlementSettings.WholePosition);
                    if (notional < 1d)
                    {
                        continue;
                    }

                    SettlementPendingItem item = new SettlementPendingItem();
                    item.AssetId = asset.Id;
                    item.Notional = notional;
                    s_SettlementPending.Add(item);
                }

                if (s_SettlementPending.Count > 0)
                {
                    ModDiagnostics.Info("Settlement day " + metrics.DayIndex + ": queued "
                        + s_SettlementPending.Count + " asset(s) for delivery settlement");
                }
            }

            if (s_SettlementPending.Count == 0)
            {
                return;
            }

            // 休市冻结 / 熔断 ⇒ 顺延（冻结下施加冲击无效），队列保留。
            if (marketFrozen)
            {
                return;
            }

            int budget = SettlementRules.kMaxBatchPerTick;
            double totalNotional = 0d;
            double impactSum = 0d;
            int settledCount = 0;

            while (budget > 0 && s_SettlementPending.Count > 0)
            {
                SettlementPendingItem item = s_SettlementPending[0];
                MarketAsset asset = item == null ? null : s_Market.FindAsset(item.AssetId);
                if (asset == null)
                {
                    s_SettlementPending.RemoveAt(0);
                    continue;
                }

                // 停牌 / 被冻结（例如夜盘期间的股票）跳过本次（保留在队列，可改价时再结）。
                // 夜盘不再冻结"全市场"，所以这里必须逐标的判定，否则交割会把冻结标的的价格打下去。
                // 契约 §二十四 v3.5：**已退市**的标的没有"等到可改价的那天"——它的份额在换股时
                // 就已经归零。留着这条交割会永久堵在队首（下面是 break，后面的标的全结不了），
                // 因此直接丢弃；价格同理不得再被交割冲击改变。
                if (asset.Delisted)
                {
                    s_SettlementPending.RemoveAt(0);
                    continue;
                }

                if (asset.Suspended || s_Market.IsAssetFrozen(asset.Id))
                {
                    break;
                }

                double notional = item.Notional;
                if (notional > 0d)
                {
                    double before = asset.Price;
                    // 唯一价改入口：与玩家下单完全同一条路径（市值归一 + 涨跌停 + 棘轮上界）。
                    s_Market.ApplyOrderImpact(asset, -notional);
                    double after = asset.Price;
                    if (before > 0.0001d)
                    {
                        impactSum += after / before - 1d;
                    }

                    totalNotional += notional;
                    settledCount += 1;
                }

                s_SettlementPending.RemoveAt(0);
                budget -= 1;
            }

            if (settledCount > 0)
            {
                double impactPercent = impactSum * 100d;
                s_SettlementRecords.Add(MakeSettlementRecord(
                    s_PendingSettlementDay > 0 ? s_PendingSettlementDay : metrics.DayIndex, settledCount, totalNotional, impactPercent));

                while (s_SettlementRecords.Count > SettlementRules.kMaxRecords)
                {
                    s_SettlementRecords.RemoveAt(0);
                }

                s_StatusMessage = "交割日结算：" + settledCount + " 个标的，名义 "
                    + totalNotional.ToString("0") + "（净影响 " + impactPercent.ToString("0.00") + "%）";
                s_Revision += 1;
            }
        }

        private static SettlementRecord MakeSettlementRecord(
            int dayIndex, int assetCount, double totalNotional, double impactPercent)
        {
            SettlementRecord record = new SettlementRecord();
            record.DayIndex = dayIndex;
            record.AssetCount = assetCount;
            record.TotalNotional = totalNotional;
            record.NetImpactPercent = impactPercent;
            record.PlayerAffected = false;   // 玩家豁免：交割永不触及玩家仓位
            return record;
        }

        /// <summary>当前是否价格冻结（休市 或 熔断）—— 交割顺延的判据。</summary>
        private static bool PricesFrozenInternal()
        {
            return IsPriceFrozenNow();
        }

        /// <summary>交割日设置（总开关 / 阈值 / 周期 / 整仓或仅超额）。</summary>
        public static void SetSettlementSettings(bool enabled, double threshold, int periodDays, bool wholePosition)
        {
            lock (s_Lock)
            {
                s_SettlementSettings.Enabled = enabled;
                s_SettlementSettings.Threshold = threshold;
                s_SettlementSettings.PeriodDays = periodDays;
                s_SettlementSettings.WholePosition = wholePosition;
                s_SettlementSettings.Normalize();
            }
        }

        /// <summary>距下一个交割日还有几天（关闭时返回 -1）。</summary>
        public static int SettlementDaysUntilNext
        {
            get
            {
                lock (s_Lock)
                {
                    s_SettlementSettings.Normalize();
                    return s_SettlementSettings.Enabled
                        ? SettlementRules.DaysUntilNext(s_Market.DayIndex, s_SettlementSettings.PeriodDays)
                        : -1;
                }
            }
        }

        /// <summary>预计会被结算的规模：标的数与总名义金额（只读预估）。</summary>
        public static void EstimateSettlement(out int assetCount, out double totalNotional)
        {
            lock (s_Lock)
            {
                assetCount = 0;
                totalNotional = 0d;
                if (!s_SettlementSettings.Enabled)
                {
                    return;
                }

                s_SettlementSettings.Normalize();
                for (int i = 0; i < s_Market.Assets.Count; i++)
                {
                    MarketAsset asset = s_Market.Assets[i];
                    if (asset == null)
                    {
                        continue;
                    }

                    double holdings = asset.CitizenHoldingQuantity * asset.Price;
                    if (!SettlementRules.ShouldSettle(holdings, s_SettlementSettings.Threshold))
                    {
                        continue;
                    }

                    double notional = SettlementRules.SettleNotional(
                        holdings, s_SettlementSettings.Threshold, s_SettlementSettings.WholePosition);
                    if (notional < 1d)
                    {
                        continue;
                    }

                    assetCount += 1;
                    totalNotional += notional;
                }
            }
        }

        /// <summary>待结算项数量（分批执行中 &gt; 0）。</summary>
        public static int SettlementPendingCount
        {
            get
            {
                lock (s_Lock)
                {
                    return s_SettlementPending.Count;
                }
            }
        }

        /// <summary>最近若干次交割记录。</summary>
        public static List<SettlementRecord> SettlementRecords()
        {
            lock (s_Lock)
            {
                return new List<SettlementRecord>(s_SettlementRecords);
            }
        }

        /// <summary>最近一次已完成的交割日（-1 表示还没有过）。</summary>
        public static int LastSettlementDay
        {
            get
            {
                lock (s_Lock)
                {
                    return s_LastSettlementDay;
                }
            }
        }

        // =====================================================================
        // 市银行（契约 §十八 v2.5）
        // =====================================================================

        /// <summary>市银行设置（开关 / 利率基数 / 利差 / 额度系数 / 是否按日计息）。</summary>
        public static void SetCityBankSettings(bool enabled, double depositBase, double loanBase, double spread, double limitFactor, bool accrueDaily)
        {
            lock (s_Lock)
            {
                s_BankSettings.Enabled = enabled;
                s_BankSettings.DepositRateBasePercent = depositBase;
                s_BankSettings.LoanRateBasePercent = loanBase;
                s_BankSettings.CreditSpreadPercent = spread;
                s_BankSettings.CreditLimitFactor = limitFactor;
                s_BankSettings.AccrueDaily = accrueDaily;
                s_BankSettings.Normalize();
            }
        }

        /// <summary>玩家**存入**资金：钱包 -amount、存款 +amount（本金守恒 ✓）。</summary>
        public static string BankDeposit(double amount)
        {
            lock (s_Lock)
            {
                s_CurrentBankOp = "deposit";
                if (!s_BankSettings.Enabled)
                {
                    return RecordBankOperation(CityBankStatus.Disabled, 0d);
                }

                if (!(amount > 0d) || double.IsNaN(amount) || double.IsInfinity(amount))
                {
                    return RecordBankOperation(CityBankStatus.InvalidAmount, 0d);
                }

                if (amount > s_Trading.Account.Cash)
                {
                    return RecordBankOperation(CityBankStatus.InsufficientFunds, 0d);
                }

                s_BankAccount.Deposit += amount;
                s_PendingWalletDelta -= amount;
                s_Revision += 1;
                return RecordBankOperation(CityBankStatus.Ok, amount);
            }
        }

        /// <summary>玩家**取出**存款：存款 -amount、钱包 +amount（本金守恒 ✓）。</summary>
        public static string BankWithdraw(double amount)
        {
            lock (s_Lock)
            {
                s_CurrentBankOp = "withdraw";
                if (!s_BankSettings.Enabled)
                {
                    return RecordBankOperation(CityBankStatus.Disabled, 0d);
                }

                if (!(amount > 0d) || double.IsNaN(amount) || double.IsInfinity(amount))
                {
                    return RecordBankOperation(CityBankStatus.InvalidAmount, 0d);
                }

                if (amount > s_BankAccount.Deposit)
                {
                    return RecordBankOperation(CityBankStatus.InsufficientDeposit, 0d);
                }

                s_BankAccount.Deposit -= amount;
                s_PendingWalletDelta += amount;
                s_Revision += 1;
                return RecordBankOperation(CityBankStatus.Ok, amount);
            }
        }

        /// <summary>玩家**借入**：钱包 +amount、借款 +amount（本金守恒 ✓，且受授信额度限制）。</summary>
        public static string BankBorrow(double amount)
        {
            lock (s_Lock)
            {
                s_CurrentBankOp = "borrow";
                if (!s_BankSettings.Enabled)
                {
                    return RecordBankOperation(CityBankStatus.Disabled, 0d);
                }

                if (!(amount > 0d) || double.IsNaN(amount) || double.IsInfinity(amount))
                {
                    return RecordBankOperation(CityBankStatus.InvalidAmount, 0d);
                }

                double credit = CityBankRules.CreditScore(s_Metrics);
                double available = CityBankRules.AvailableCredit(
                    credit, s_Metrics == null ? 0d : s_Metrics.Treasury, s_BankAccount.Loan, s_BankSettings,
                    s_Metrics == null ? 0L : s_Metrics.Population);
                if (amount > available)
                {
                    return RecordBankOperation(CityBankStatus.InsufficientCredit, 0d);
                }

                s_BankAccount.Loan += amount;
                s_PendingWalletDelta += amount;
                if (s_BankAccount.Loan > 0d && s_BankAccount.OverdueDays > 0)
                {
                    s_BankAccount.OverdueDays = 0;   // 借新还旧视为履约，逾期计数清零
                }

                s_Revision += 1;
                return RecordBankOperation(CityBankStatus.Ok, amount);
            }
        }

        /// <summary>玩家**还款**：钱包 -amount、借款 -amount（本金守恒 ✓）。</summary>
        public static string BankRepay(double amount)
        {
            lock (s_Lock)
            {
                s_CurrentBankOp = "repay";
                if (!s_BankSettings.Enabled)
                {
                    return RecordBankOperation(CityBankStatus.Disabled, 0d);
                }

                if (!(amount > 0d) || double.IsNaN(amount) || double.IsInfinity(amount))
                {
                    return RecordBankOperation(CityBankStatus.InvalidAmount, 0d);
                }

                if (s_BankAccount.Loan <= 0d)
                {
                    return RecordBankOperation(CityBankStatus.NoOutstandingLoan, 0d);
                }

                if (amount > s_Trading.Account.Cash)
                {
                    return RecordBankOperation(CityBankStatus.InsufficientFunds, 0d);
                }

                double applied = amount < s_BankAccount.Loan ? amount : s_BankAccount.Loan;
                s_BankAccount.Loan -= applied;
                s_PendingWalletDelta -= applied;
                if (s_BankAccount.Loan <= 0.0001d)
                {
                    s_BankAccount.Loan = 0d;
                    s_BankAccount.OverdueDays = 0;
                }

                s_Revision += 1;
                return RecordBankOperation(CityBankStatus.Ok, applied);
            }
        }

        /// <summary>当前信誉（0..1）与利率/额度（供快照与断言）。</summary>
        public static double BankCreditScore
        {
            get
            {
                lock (s_Lock)
                {
                    return CityBankRules.CreditScore(s_Metrics);
                }
            }
        }

        public static double BankDepositRatePercent
        {
            get
            {
                lock (s_Lock)
                {
                    return CityBankRules.DepositRatePercent(BankCreditScore, s_BankSettings);
                }
            }
        }

        public static double BankLoanRatePercent
        {
            get
            {
                lock (s_Lock)
                {
                    return CityBankRules.LoanRatePercentWithOverdue(
                        BankCreditScore, s_BankSettings, s_BankAccount.OverdueDays);
                }
            }
        }

        public static double BankAvailableCredit
        {
            get
            {
                lock (s_Lock)
                {
                    return CityBankRules.AvailableCredit(
                        BankCreditScore,
                        s_Metrics == null ? 0d : s_Metrics.Treasury,
                        s_BankAccount.Loan,
                        s_BankSettings,
                        s_Metrics == null ? 0L : s_Metrics.Population);
                }
            }
        }

        /// <summary>玩家账户只读副本（快照/断言用）。</summary>
        public static CityBankAccount BankAccount()
        {
            lock (s_Lock)
            {
                // 逐字段复制（MemberwiseClone 是 protected，跨类不可用）
                CityBankAccount copy = new CityBankAccount();
                copy.Deposit = s_BankAccount.Deposit;
                copy.Loan = s_BankAccount.Loan;
                copy.LastAccrualDay = s_BankAccount.LastAccrualDay;
                copy.TotalInterestEarned = s_BankAccount.TotalInterestEarned;
                copy.TotalInterestPaid = s_BankAccount.TotalInterestPaid;
                copy.OverdueDays = s_BankAccount.OverdueDays;
                return copy;
            }
        }

        /// <summary>
        /// **按游戏日结息**（契约 §十八 v2.5）：存款利息进钱包，借款利息出钱包，并累计到
        /// `TotalInterestEarned/Paid`。同一天只结一次。
        /// </summary>
        private static void SettleBankInterest(CityMetrics metrics)
        {
            if (metrics == null || !s_BankSettings.Enabled || !s_BankSettings.AccrueDaily)
            {
                return;
            }

            if (s_BankAccount.LastAccrualDay == metrics.DayIndex)
            {
                return;
            }

            s_BankAccount.LastAccrualDay = metrics.DayIndex;
            double credit = CityBankRules.CreditScore(metrics);

            double depositInterest = CityBankRules.DailyInterest(
                s_BankAccount.Deposit, CityBankRules.DepositRatePercent(credit, s_BankSettings));
            if (depositInterest > 0d)
            {
                s_BankAccount.Deposit += depositInterest;
                s_BankAccount.TotalInterestEarned += depositInterest;
            }

            double loanInterest = CityBankRules.DailyInterest(
                s_BankAccount.Loan,
                CityBankRules.LoanRatePercentWithOverdue(credit, s_BankSettings, s_BankAccount.OverdueDays));
            if (loanInterest > 0d)
            {
                s_BankAccount.Loan += loanInterest;
                s_BankAccount.TotalInterestPaid += loanInterest;
                // 轻度后果：欠款未清且现金不足 ⇒ 逾期天数累加（借款利率上浮，最多 +10%）。
                if (s_BankAccount.Loan > 0d && s_Trading.Account.Cash < loanInterest)
                {
                    s_BankAccount.OverdueDays += 1;
                }
            }

            if (depositInterest > 0d || loanInterest > 0d)
            {
                s_Revision += 1;
            }
        }

        // =====================================================================
        // 市债券（契约 §二十 v2.7）
        // =====================================================================

        /// <summary>市债券设置（默认开；票息/期限/发行系数可配置）。</summary>
        private static CityBondSettings s_BondSettings = new CityBondSettings();
        /// <summary>在发的市债券（本轮为内存态，持久化下一轮接）。</summary>
        private static CityBondState s_Bond = new CityBondState();
        /// <summary>最近一次债券操作的结果码与金额（界面提示用）。</summary>
        private static string s_LastBondOperationStatus = string.Empty;
        private static double s_LastBondOperationAmount;

        private static string RecordBondOperation(string status, double amount)
        {
            s_LastBondOperationStatus = status;
            s_LastBondOperationAmount = status == CityBondStatus.Ok ? amount : 0d;
            return status;
        }

        /// <summary>市民参与债券交易的参与度（0-1；0 = 完全不参与）。</summary>
        public static void SetBondCitizenParticipation(double participation)
        {
            lock (s_Lock)
            {
                double safe = participation;
                if (double.IsNaN(safe) || safe < 0d)
                {
                    safe = 0d;
                }

                if (safe > 1d)
                {
                    safe = 1d;
                }

                s_BondSettings.CitizenParticipation = safe;
            }
        }

        /// <summary>城市自动发行债券开关（契约 §二十 v2.11）。</summary>
        public static void SetCityBondAutoIssue(bool autoIssue)
        {
            lock (s_Lock)
            {
                s_BondSettings.AutoIssue = autoIssue;
            }
        }

        /// <summary>
        /// 若开启自动发行、当前没有在发债券、且有发行额度 ⇒ 自动发行一笔（上限的 50%）。
        /// 没有这一步，新开局就**没有债券可买** ✗（玩家实测反馈）。
        /// </summary>
        private static void AutoIssueBondIfNeeded(CityMetrics metrics)
        {
            if (metrics == null || !s_BondSettings.Enabled || !s_BondSettings.AutoIssue)
            {
                return;
            }

            if (s_Bond.Active)
            {
                return;
            }

            double cap = CityBondRules.IssueCap(metrics.Treasury, s_BondSettings);
            if (cap <= 0d)
            {
                return;
            }

            IssueBond(cap * 0.5d, metrics.DayIndex);
        }

        /// <summary>市债券设置推入（开关 / 票息基数 / 利差 / 期限 / 发行系数 / 自动续期）。</summary>
        public static void SetCityBondSettings(bool enabled, double couponBase, double couponSpread, int termDays, double issueCapFactor, bool autoRenew)
        {
            lock (s_Lock)
            {
                s_BondSettings.Enabled = enabled;
                s_BondSettings.CouponBasePercent = couponBase;
                s_BondSettings.CouponCreditSpreadPercent = couponSpread;
                s_BondSettings.TermDays = termDays;
                s_BondSettings.IssueCapFactor = issueCapFactor;
                s_BondSettings.AutoRenew = autoRenew;
                s_BondSettings.Normalize();
            }
        }

        /// <summary>
        /// **发行**市债券：发行量受 `市财政 × 发行系数` 限制。
        /// 发行所得**不**直接改市财政（主模组无法安全写 `CityBudget`）⇒ **仅记账** ✓。
        /// </summary>
        public static string IssueBond(double faceValue, int dayIndex)
        {
            lock (s_Lock)
            {
                if (!s_BondSettings.Enabled)
                {
                    return RecordBondOperation(CityBondStatus.Disabled, 0d);
                }

                if (!(faceValue > 0d) || double.IsNaN(faceValue) || double.IsInfinity(faceValue))
                {
                    return RecordBondOperation(CityBondStatus.InvalidAmount, 0d);
                }

                // （A011 二轮硬修）旧券还有未兑付持仓时禁止发新券：
                // 此前这里无条件 `s_Bond = new CityBondState()` —— 旧券玩家/市民面值未兑付时
                // 再发一笔，PlayerHolding 与 CitizenHolding 被整券对象替换直接蒸发
                //（本金+应计利息全丢）。仅拦「有持仓」的覆盖：无人持有的旧券允许被
                // 新券直接替换（无损失，且「设置立即生效、随时改票息重发」是既有契约，
                // 见 TestCityBondSettings 连发三次断言）。自动续发线（AutoIssueBondIfNeeded）
                // 只在 !Active 时触发，不受伤。
                if (s_Bond.PlayerHolding > 0.01d || s_Bond.CitizenHolding > 0.01d)
                {
                    return RecordBondOperation(CityBondStatus.BondNotSettled, 0d);
                }

                double cap = CityBondRules.IssueCap(s_Metrics == null ? 0d : s_Metrics.Treasury, s_BondSettings);
                if (cap <= 0d)
                {
                    return RecordBondOperation(CityBondStatus.InvalidAmount, 0d);
                }

                double issue = faceValue > cap ? cap : faceValue;
                double credit = CityBankRules.CreditScore(s_Metrics);

                // 只重建**债券本身**。这里曾经误粘了一大段「新城市复位」（s_BankAccount /
                // s_LoanSettings / s_LoanPortfolio / s_LoanBook / s_PendingDisposals /
                // s_AuctionRecords / 并购 / 龙虎榜全部 = new ...）——
                // 后果：**每发一次债券就把玩家存款、借款、已放贷款、待审队列、违约拍卖记录全部清零**；
                // 而 `AutoIssueBondIfNeeded` 在每座城市的第一个 tick、以及每期债券到期后都会发新券，
                // 于是"重启游戏后银行数据归零"又多了一条触发路径（本次一并修掉 ✓）。
                s_Bond = new CityBondState();
                s_Bond.Active = true;
                s_Bond.IssueTotal = issue;
                s_Bond.CouponPercent = CityBondRules.CouponPercent(credit, s_BondSettings);
                s_Bond.IssueDay = dayIndex;
                s_Bond.MaturityDay = dayIndex + s_BondSettings.TermDays;
                s_Bond.IssuePricePercent = CityBondRules.PricePercent(
                    credit, s_BondSettings.TermDays, s_BondSettings.TermDays, s_BondSettings);
                s_Revision += 1;
                return RecordBondOperation(CityBondStatus.Ok, issue);
            }
        }

        /// <summary>玩家**买入**债券：现金流出 = 面值 × 价格%；持仓 +面值（守恒 ✓，不得超发）。</summary>
        public static string BuyBond(double faceValue)
        {
            lock (s_Lock)
            {
                if (!s_BondSettings.Enabled)
                {
                    return RecordBondOperation(CityBondStatus.Disabled, 0d);
                }

                if (!s_Bond.Active)
                {
                    return RecordBondOperation(CityBondStatus.NoActiveBond, 0d);
                }

                if (!(faceValue > 0d) || double.IsNaN(faceValue) || double.IsInfinity(faceValue))
                {
                    return RecordBondOperation(CityBondStatus.InvalidAmount, 0d);
                }

                // 契约 §二十 v2.12：市民已持有的面值也算"已被占用的发行量" ⇒ 玩家不一定抢得到 ✓
                double remaining = s_Bond.IssueTotal - s_Bond.PlayerHolding - s_Bond.CitizenHolding;
                if (remaining < 0d)
                {
                    remaining = 0d;
                }

                double face = faceValue > remaining ? remaining : faceValue;
                if (face <= 0d)
                {
                    return RecordBondOperation(CityBondStatus.InvalidAmount, 0d);
                }

                double cost = CityBondRules.PurchaseCost(face, BondPricePercentInternal());
                if (cost > s_Trading.Account.Cash)
                {
                    return RecordBondOperation(CityBondStatus.InsufficientFunds, 0d);
                }

                double playerDayWeight = s_Bond.PlayerHolding > 0d
                    ? (s_Bond.PlayerHoldingDayWeight >= 0d ? s_Bond.PlayerHoldingDayWeight : s_Bond.IssueDay * s_Bond.PlayerHolding)
                    : 0d;
                s_Bond.PlayerHolding += face;
                s_Bond.PlayerHoldingDayWeight = playerDayWeight + face * s_Market.DayIndex;
                s_Bond.TotalBought += face;
                s_PendingWalletDelta -= cost;
                s_Revision += 1;
                return RecordBondOperation(CityBondStatus.Ok, cost);
            }
        }

        /// <summary>玩家**卖出**债券：持仓 −面值、现金 +面值×价格%（守恒 ✓）。</summary>
        public static string SellBond(double faceValue)
        {
            lock (s_Lock)
            {
                if (!s_BondSettings.Enabled)
                {
                    return RecordBondOperation(CityBondStatus.Disabled, 0d);
                }

                if (!s_Bond.Active)
                {
                    return RecordBondOperation(CityBondStatus.NoActiveBond, 0d);
                }

                if (!(faceValue > 0d) || double.IsNaN(faceValue) || double.IsInfinity(faceValue))
                {
                    return RecordBondOperation(CityBondStatus.InvalidAmount, 0d);
                }

                if (faceValue > s_Bond.PlayerHolding)
                {
                    return RecordBondOperation(CityBondStatus.InsufficientHolding, 0d);
                }

                double proceeds = CityBondRules.PurchaseCost(faceValue, BondPricePercentInternal());
                double averageBuyDay = s_Bond.PlayerHolding > 0d
                    ? (s_Bond.PlayerHoldingDayWeight >= 0d ? s_Bond.PlayerHoldingDayWeight : s_Bond.IssueDay * s_Bond.PlayerHolding) / s_Bond.PlayerHolding
                    : s_Bond.IssueDay;
                s_Bond.PlayerHolding -= faceValue;
                s_Bond.PlayerHoldingDayWeight = Math.Max(0d,
                    (s_Bond.PlayerHoldingDayWeight >= 0d ? s_Bond.PlayerHoldingDayWeight : averageBuyDay * (s_Bond.PlayerHolding + faceValue))
                    - faceValue * averageBuyDay);
                s_Bond.TotalSold += faceValue;
                s_PendingWalletDelta += proceeds;
                s_Revision += 1;
                return RecordBondOperation(CityBondStatus.Ok, proceeds);
            }
        }

        /// <summary>
        /// **到期兑付**：本金（面值）+ 累计票息一次性进钱包，然后债券结束。
        /// **只兑付一次**（`Active` 置 false ⇒ 幂等 ✓）。
        /// </summary>
        private static void SettleBondMaturity(CityMetrics metrics)
        {
            if (metrics == null || !s_BondSettings.Enabled || !s_Bond.Active)
            {
                return;
            }

            // 契约 §二十 v2.12：市民每日净买入/净卖出（聚合，受参与度与票息吸引力驱动）。
            SettleCitizenBondFlow(metrics);

            if (metrics.DayIndex < s_Bond.MaturityDay)
            {
                return;
            }

            double playerAverageBuyDay = s_Bond.PlayerHolding > 0d
                ? (s_Bond.PlayerHoldingDayWeight >= 0d ? s_Bond.PlayerHoldingDayWeight : s_Bond.IssueDay * s_Bond.PlayerHolding) / s_Bond.PlayerHolding
                : s_Bond.IssueDay;
            int heldDays = Math.Max(0, (int)Math.Round(s_Bond.MaturityDay - playerAverageBuyDay));
            double accrued = CityBondRules.DailyCoupon(s_Bond.PlayerHolding, s_Bond.CouponPercent) * heldDays;
            double payout = CityBondRules.RedemptionAmount(s_Bond.PlayerHolding, accrued);
            if (payout > 0d)
            {
                s_PendingWalletDelta += payout;
                s_Bond.TotalCouponPaid += accrued;
            }

            // 契约 §二十 v2.12：市民持有部分**同一次**一起兑付（票息单列记账，不进玩家钱包）✓
            double citizenAverageBuyDay = s_Bond.CitizenHolding > 0d
                ? (s_Bond.CitizenHoldingDayWeight >= 0d ? s_Bond.CitizenHoldingDayWeight : s_Bond.IssueDay * s_Bond.CitizenHolding) / s_Bond.CitizenHolding
                : s_Bond.IssueDay;
            int citizenHeldDays = Math.Max(0, (int)Math.Round(s_Bond.MaturityDay - citizenAverageBuyDay));
            double citizenAccrued = CityBondRules.DailyCoupon(s_Bond.CitizenHolding, s_Bond.CouponPercent) * citizenHeldDays;
            if (citizenAccrued > 0d)
            {
                s_Bond.CitizenCouponPaid += citizenAccrued;
                s_Bond.TotalCouponPaid += citizenAccrued;
            }

            s_Bond.CitizenHolding = 0d;

            s_Bond.Active = false;
            s_Bond.PlayerHolding = 0d;
            s_Bond.PlayerHoldingDayWeight = -1d;
            s_Bond.CitizenHoldingDayWeight = -1d;
            s_Bond.IssueTotal = 0d;
            s_Revision += 1;
            ModDiagnostics.Info("City bond matured: payout=" + payout.ToString("0.##"));
        }

        private static double BondPricePercentInternal()
        {
            int remaining = s_Bond.Active ? Math.Max(0, s_Bond.MaturityDay - s_Market.DayIndex) : 0;
            return CityBondRules.PricePercent(
                CityBankRules.CreditScore(s_Metrics), remaining, s_BondSettings.TermDays, s_BondSettings);
        }

        /// <summary>当前债券只读副本（快照/断言用）。</summary>
        public static CityBondState BondState()
        {
            lock (s_Lock)
            {
                CityBondState copy = new CityBondState();
                copy.Active = s_Bond.Active;
                copy.IssueTotal = s_Bond.IssueTotal;
                copy.PlayerHolding = s_Bond.PlayerHolding;
                copy.PlayerHoldingDayWeight = s_Bond.PlayerHoldingDayWeight;
                copy.CitizenHoldingDayWeight = s_Bond.CitizenHoldingDayWeight;
                copy.CouponPercent = s_Bond.CouponPercent;
                copy.IssueDay = s_Bond.IssueDay;
                copy.MaturityDay = s_Bond.MaturityDay;
                copy.IssuePricePercent = s_Bond.IssuePricePercent;
                copy.TotalCouponPaid = s_Bond.TotalCouponPaid;
                copy.TotalBought = s_Bond.TotalBought;
                copy.TotalSold = s_Bond.TotalSold;
                copy.CitizenHolding = s_Bond.CitizenHolding;
                copy.CitizenCouponPaid = s_Bond.CitizenCouponPaid;
                copy.CitizenNetFlow = s_Bond.CitizenNetFlow;
                copy.CitizenLastFlowDay = s_Bond.CitizenLastFlowDay;
                return copy;
            }
        }

        /// <summary>
        /// **市民参与债券交易**（契约 §二十 v2.12，聚合模拟）。
        ///
        /// 每日按 `BondCitizenParticipation`（0–1）与**票息吸引力**决定净买入/净卖出：
        /// 票息越高、剩余期限越长 ⇒ 市民越想买；参与度 0 ⇒ 完全不参与 ✓。
        /// 守恒：市民买入只会占掉"玩家可买量"，**不超发、不为负** ✓。
        /// </summary>
        private static void SettleCitizenBondFlow(CityMetrics metrics)
        {
            double participation = s_BondSettings.CitizenParticipation;
            if (participation <= 0d)
            {
                s_Bond.CitizenNetFlow = 0d;
                return;
            }

            if (s_Bond.CitizenLastFlowDay == metrics.DayIndex)
            {
                return;
            }

            s_Bond.CitizenLastFlowDay = metrics.DayIndex;

            // 票息吸引力：票息 8% 视为"很想买"，0% 视为"不想买"。
            double appeal = s_Bond.CouponPercent / 8d;
            if (appeal > 1.5d)
            {
                appeal = 1.5d;
            }

            double capacity = s_Bond.IssueTotal * 0.05d * participation * appeal;
            double free = s_Bond.IssueTotal - s_Bond.PlayerHolding - s_Bond.CitizenHolding;
            if (free < 0d)
            {
                free = 0d;
            }

            double desired = capacity;
            if (desired > free)
            {
                desired = free;
            }

            // 市民也可能卖出（票息吸引力低时），但不能卖成负数 ✓
            double netFlow = desired;
            if (appeal < 0.4d && s_Bond.CitizenHolding > 0d)
            {
                netFlow = -Math.Min(s_Bond.CitizenHolding, s_Bond.CitizenHolding * 0.02d);
            }

            double next = s_Bond.CitizenHolding + netFlow;
            if (next < 0d)
            {
                next = 0d;
            }

            double maxCitizen = s_Bond.IssueTotal - s_Bond.PlayerHolding;
            if (maxCitizen < 0d)
            {
                maxCitizen = 0d;
            }

            if (next > maxCitizen)
            {
                next = maxCitizen;
            }

            s_Bond.CitizenNetFlow = next - s_Bond.CitizenHolding;
            double citizenDayWeight = s_Bond.CitizenHolding > 0d
                ? (s_Bond.CitizenHoldingDayWeight >= 0d ? s_Bond.CitizenHoldingDayWeight : s_Bond.IssueDay * s_Bond.CitizenHolding)
                : 0d;
            if (netFlow >= 0d)
            {
                citizenDayWeight += netFlow * metrics.DayIndex;
            }
            else
            {
                double averageBuyDay = s_Bond.CitizenHolding > 0d ? citizenDayWeight / s_Bond.CitizenHolding : s_Bond.IssueDay;
                citizenDayWeight = Math.Max(0d, citizenDayWeight + netFlow * averageBuyDay);
            }
            s_Bond.CitizenHolding = next;
            s_Bond.CitizenHoldingDayWeight = citizenDayWeight;
        }
        /// <summary>当前债券价格（面值 100 的百分比）。</summary>
        public static double BondPricePercent
        {
            get
            {
                lock (s_Lock)
                {
                    return BondPricePercentInternal();
                }
            }
        }

        /// <summary>当前债券到期收益率（% 年化）。</summary>
        public static double BondYieldPercent
        {
            get
            {
                lock (s_Lock)
                {
                    return CityBondRules.YieldPercent(s_Bond.CouponPercent, BondPricePercentInternal());
                }
            }
        }

        /// <summary>距到期还有多少游戏日（无在发债券时 -1）。</summary>
        public static int BondDaysToMaturity
        {
            get
            {
                lock (s_Lock)
                {
                    if (!s_Bond.Active)
                    {
                        return -1;
                    }

                    int remaining = s_Bond.MaturityDay - s_Market.DayIndex;
                    return remaining < 0 ? 0 : remaining;
                }
            }
        }

        /// <summary>本次可发行上限（面值）。</summary>
        public static double BondIssueCap
        {
            get
            {
                lock (s_Lock)
                {
                    return CityBondRules.IssueCap(s_Metrics == null ? 0d : s_Metrics.Treasury, s_BondSettings);
                }
            }
        }

        // =====================================================================
        // 龙虎榜（契约 §二十一 v2.8）
        // =====================================================================

        /// <summary>龙虎榜设置（默认开；三阈值/保留天数/玩家上榜门槛可配置）。</summary>
        private static LeaderboardSettings s_LeaderboardSettings = new LeaderboardSettings();
        /// <summary>龙虎榜记录（最新在前；跨日滚动保留 N 日）。</summary>
        private static List<LeaderboardEntry> s_Leaderboard = new List<LeaderboardEntry>();
        /// <summary>每个标的的近期收盘价（用于 3 日累计），按标的 id 索引。</summary>
        private static readonly Dictionary<string, List<double>> s_LeaderboardCloses =
            new Dictionary<string, List<double>>(StringComparer.Ordinal);
        /// <summary>上一次结算龙虎榜的游戏日（每天只结算一次）。</summary>
        private static int s_LastLeaderboardDay = -1;
        /// <summary>玩家当天已成交的名义金额（每天结算后清零）。</summary>
        private static double s_PlayerLeaderboardNotional;

        /// <summary>
        /// 当日每个标的的**真实市民净持股变动（股）**累加器（契约 §二十一 v2.9）。
        /// 每 tick 用 `s_LeaderboardHeldShares` 的基线做差后累加，每日结算后清零 ——
        /// 这是"真实席位"的唯一数据源（不再是硬编码券商名池 + 固定比例）。
        /// </summary>
        private static readonly Dictionary<string, double> s_LeaderboardDailyDelta =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>上一拍每个标的的真实市民持股（股）基线，用于算每 tick 的真实净变动。</summary>
        private static readonly Dictionary<string, double> s_LeaderboardHeldShares =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>
        /// （A011 二轮）跨日榜结算后是否还有待清的当日席位累计。置位后由 ApplyCityTick
        /// 在 SettleAbnormalMove（异动强制上榜消费席位数据）之后统一清
        /// s_LeaderboardDailyDelta——修「清得太早致异动上榜席位恒空」。
        /// </summary>
        private static bool s_LeaderboardFlushDeltaPending;

        /// <summary>龙虎榜设置推入（开关 / 三阈值 / 保留天数 / 玩家门槛 / Top N）。</summary>
        public static void SetLeaderboardSettings(bool enabled, double changePct, double turnoverPct, double cumulativePct, int keepDays, double playerThreshold, int maxRows)
        {
            lock (s_Lock)
            {
                s_LeaderboardSettings.Enabled = enabled;
                s_LeaderboardSettings.ChangeThresholdPercent = changePct;
                s_LeaderboardSettings.TurnoverThresholdPercent = turnoverPct;
                s_LeaderboardSettings.CumulativeThresholdPercent = cumulativePct;
                s_LeaderboardSettings.KeepDays = keepDays;
                s_LeaderboardSettings.PlayerSeatAmountThreshold = playerThreshold;
                s_LeaderboardSettings.MaxRows = maxRows;
                s_LeaderboardSettings.Normalize();
            }
        }

        /// <summary>当前龙虎榜记录（最新在前，只读副本）。</summary>
        public static List<LeaderboardEntry> LeaderboardEntries()
        {
            lock (s_Lock)
            {
                return new List<LeaderboardEntry>(s_Leaderboard);
            }
        }

        /// <summary>龙虎榜当前是否启用（时段限制与独立开关都要开）。</summary>
        public static bool LeaderboardEnabled
        {
            get
            {
                lock (s_Lock)
                {
                    return LeaderboardRules.IsEnabled(
                        s_TradingSessions.Enabled && s_ClockReady, s_LeaderboardSettings);
                }
            }
        }

        /// <summary>下单/成交时累加玩家当日成交额（供"大单上榜"判定）。</summary>
        public static void NotePlayerTradeNotional(double notional)
        {
            lock (s_Lock)
            {
                if (notional > 0d && !double.IsNaN(notional))
                {
                    s_PlayerLeaderboardNotional += notional;
                }
            }
        }

        /// <summary>
        /// **每个游戏日结算一次**龙虎榜（契约 §二十一 v2.8）。
        /// 门控：时段限制关闭或时钟未就绪 ⇒ **不计算、不记录**，并清空历史 ✓
        /// </summary>
        private static void SettleLeaderboard(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            lock (s_Lock)
            {
                if (s_LastLeaderboardDay == metrics.DayIndex)
                {
                    return;
                }

                s_LastLeaderboardDay = metrics.DayIndex;

                if (!LeaderboardRules.IsEnabled(s_TradingSessions.Enabled && s_ClockReady, s_LeaderboardSettings))
                {
                    s_Leaderboard.Clear();
                    s_LeaderboardCloses.Clear();
                    s_LeaderboardDailyDelta.Clear();
                    s_LeaderboardHeldShares.Clear();
                    return;
                }

                List<LeaderboardEntry> fresh = new List<LeaderboardEntry>();
                for (int i = 0; i < s_Market.Assets.Count; i++)
                {
                    MarketAsset asset = s_Market.Assets[i];
                    if (asset == null || asset.Price <= 0d)
                    {
                        continue;
                    }

                    // 契约 §二十四 v3.5：**已退市（被并购吸收）的标的不进龙虎榜**。
                    // 龙虎榜是"今天谁在交易"的榜；摘牌凭证没有成交（Volume 恒为 0）、
                    // 价格也不再变动 ⇒ 它既不该占榜位，也不该出现在"异动原因"里。
                    // 旧实现让它以"换手率 0"上榜，玩家看到的是"这家已经没了的公司还在榜上"。
                    if (asset.Delisted)
                    {
                        continue;
                    }

                    List<double> closes;
                    if (!s_LeaderboardCloses.TryGetValue(asset.Id, out closes))
                    {
                        closes = new List<double>();
                        s_LeaderboardCloses[asset.Id] = closes;
                    }

                    closes.Add(asset.Price);
                    while (closes.Count > 4)
                    {
                        closes.RemoveAt(0);
                    }

                    double changePercent = 0d;
                    if (closes.Count >= 2)
                    {
                        double previous = closes[closes.Count - 2];
                        if (previous > 0.0001d)
                        {
                            changePercent = (asset.Price / previous - 1d) * 100d;
                        }
                    }

                    double turnoverPercent = 0d;
                    // 换手率分母 = **自由流通股本**（断言⑧）：新股上市初期 70% 股本限售，
                    // 用总股本做分母会把换手率算成一个被稀释的极小值（"新股换手率异常低"）。
                    // 非新股 / 无限售股 ⇒ 自由流通 == 总股本 ⇒ 旧口径逐位不变。
                    double turnoverBase = asset.FreeFloatShares();
                    if (turnoverBase > 0.0001d)
                    {
                        turnoverPercent = asset.Volume / turnoverBase * 100d;
                    }

                    List<double> returns = new List<double>();
                    for (int c = 1; c < closes.Count; c++)
                    {
                        if (closes[c - 1] > 0.0001d)
                        {
                            returns.Add(closes[c] / closes[c - 1] - 1d);
                        }
                    }

                    double cumulative3 = LeaderboardRules.Cumulative3DayPercent(returns);
                    string reason = LeaderboardRules.EvaluateReason(
                        changePercent, turnoverPercent, cumulative3, s_LeaderboardSettings);
                    if (reason == null)
                    {
                        continue;
                    }

                    LeaderboardEntry entry = new LeaderboardEntry();
                    entry.DayIndex = metrics.DayIndex;
                    entry.AssetId = asset.Id;
                    entry.Symbol = asset.Symbol;
                    entry.Reason = reason;
                    entry.ChangePercent = changePercent;
                    entry.TurnoverPercent = turnoverPercent;
                    entry.Cumulative3DayPercent = cumulative3;
                    entry.TurnoverAmount = Math.Max(0d, asset.Volume * asset.Price);

                    // ===== 真实席位（契约 §二十一 v2.9）=====
                    // 当日该标的的真实净持股变动（股）⇒ 真实净流动名义额。
                    // 旧实现用 20 名硬编码券商池 + 固定 28/22/18/16/16 比例，与真实成交无关；
                    // 现在金额比例来自该标的的**真实散户/大户/机构权重**，逐标的、逐日不同。
                    double deltaShares;
                    if (!s_LeaderboardDailyDelta.TryGetValue(asset.Id ?? string.Empty, out deltaShares))
                    {
                        deltaShares = 0d;
                    }

                    double netNotional = Math.Abs(deltaShares) * asset.Price;
                    List<LeaderboardSeat> citizenSide = deltaShares >= 0d ? entry.BuySeats : entry.SellSeats;
                    AddBucketSeats(citizenSide, asset, netNotional);

                    // 玩家席位：按金额插到正确名次（不再硬替第 0 席）。
                    double playerNotional = s_PlayerLeaderboardNotional;
                    if (LeaderboardRules.ShouldPlayerAppear(playerNotional, s_LeaderboardSettings))
                    {
                        ApplyPlayerSeat(entry.BuySeats, playerNotional);
                    }

                    // 净额守恒：某一侧的真实净额必有等量对手方（市场其余持仓），
                    // 差额补齐 ⇒「买方席位总额 == 卖方席位总额」这条既有不变式继续成立。
                    BalanceSeats(entry.BuySeats, entry.SellSeats);

                    // 成交额是「席位金额之和的上界」（见 LeaderboardEntry.TurnoverAmount 注释）：
                    // 真实净流动可能大于单 tick 成交额，取最大以保证上界不变式。
                    // ⚠️「当日累计成交量」口径属于下一轮（本轮不改换手率 / 成交额口径）。
                    double seatSum = Math.Max(
                        LeaderboardRules.Sum(entry.BuySeats), LeaderboardRules.Sum(entry.SellSeats));
                    if (seatSum > entry.TurnoverAmount)
                    {
                        entry.TurnoverAmount = seatSum;
                    }

                    fresh.Add(entry);
                }

                // ===== 真正的「榜」：按 |当日涨跌幅| 降序取 Top N（契约 §二十一 v2.9）=====
                // 旧实现是"命中阈值的全部标的按资产顺序排列" —— 既没有排名，也没有上限。
                fresh.Sort(CompareLeaderboardRowsDescending);
                int maxRows = s_LeaderboardSettings.MaxRows;
                if (maxRows > 0 && fresh.Count > maxRows)
                {
                    fresh.RemoveRange(maxRows, fresh.Count - maxRows);
                }

                s_PlayerLeaderboardNotional = 0d;
                // （A011 二轮）这里不清 s_LeaderboardDailyDelta：同一游戏日的日结段还有
                // SettleAbnormalMove → ForceLeaderboardEntryForAbnormal 要消费当日席位数据；
                // 立刻清会让跨日那拍的异动上榜席位恒空（买卖席位全 0）。改为打标志，
                // 由 ApplyCityTick 在异动结算之后统一清零（见 s_LeaderboardFlushDeltaPending）。
                s_LeaderboardFlushDeltaPending = true;
                s_Leaderboard.InsertRange(0, fresh);
                LeaderboardRules.PruneToKeepDays(s_Leaderboard, s_LeaderboardSettings);
                if (fresh.Count > 0)
                {
                    s_Revision += 1;
                }
            }
        }

        /// <summary>
        /// 单个标的当日**真实**净持股变动（股）：每 tick 累加，结算后清零。
        ///
        /// ⚠️ **不能**用 `CitizenHeldShares - CitizenHeldSharesPrev`：那一对在
        /// `MarketEngine.DistributeCitizenHoldings` **内部**就已经同步完（tick 结束时恒相等），
        /// 从外面读永远是 0。因此这里自己维护一份"上一拍真实持股"基线（`s_LeaderboardHeldShares`）。
        /// </summary>
        private static void AccumulateLeaderboardFlow()
        {
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || asset.Price <= 0d)
                {
                    continue;
                }

                string key = asset.Id ?? string.Empty;
                double held = asset.CitizenHeldShares;
                if (double.IsNaN(held) || double.IsInfinity(held))
                {
                    continue;
                }

                double previousHeld;
                if (!s_LeaderboardHeldShares.TryGetValue(key, out previousHeld))
                {
                    // 第一拍只建立基线，不产生增量（否则首日会出现一个虚假巨量净流入）。
                    s_LeaderboardHeldShares[key] = held;
                    continue;
                }

                s_LeaderboardHeldShares[key] = held;
                double delta = held - previousHeld;
                if (double.IsNaN(delta) || double.IsInfinity(delta) || Math.Abs(delta) < 1e-9d)
                {
                    continue;
                }

                double current;
                if (!s_LeaderboardDailyDelta.TryGetValue(key, out current))
                {
                    current = 0d;
                }

                s_LeaderboardDailyDelta[key] = current + delta;
            }
        }

        /// <summary>
        /// 用**真实**市民三桶权重把当日真实净流动名义额拆成三个席位（契约 §二十一 v2.9）。
        /// 与旧实现（20 名硬编码券商池 + 固定 28/22/18/16/16 比例）不同：
        /// 比例来自该标的的真实散户 / 大户 / 机构权重 ⇒ 不同标的的比例不同 ✓
        /// </summary>
        private static void AddBucketSeats(List<LeaderboardSeat> seats, MarketAsset asset, double total)
        {
            if (seats == null || asset == null || total <= 0d || double.IsNaN(total))
            {
                return;
            }

            double retail;
            double affluent;
            double institution;
            LeaderboardRules.SplitByBucketWeights(
                total,
                asset.CitizenRetailWeight,
                asset.CitizenAffluentWeight,
                asset.CitizenInstitutionWeight,
                out retail,
                out affluent,
                out institution);

            AddSeat(seats, LeaderboardRules.RetailSeatName, retail);
            AddSeat(seats, LeaderboardRules.AffluentSeatName, affluent);
            AddSeat(seats, LeaderboardRules.InstitutionSeatName, institution);
        }

        private static void AddSeat(List<LeaderboardSeat> seats, string name, double amount)
        {
            if (seats == null || amount <= 0d || double.IsNaN(amount))
            {
                return;
            }

            LeaderboardSeat seat = new LeaderboardSeat();
            seat.Name = name;
            seat.Amount = amount;
            seats.Add(seat);
        }

        /// <summary>
        /// 净额守恒：两侧席位总额差额由「市场其余（对手盘）」补齐，
        /// 使「买方总额 == 卖方总额」这条既有不变式在任何真实净额方向下都成立。
        /// </summary>
        private static void BalanceSeats(List<LeaderboardSeat> buySeats, List<LeaderboardSeat> sellSeats)
        {
            if (buySeats == null || sellSeats == null)
            {
                return;
            }

            double diff = LeaderboardRules.Sum(buySeats) - LeaderboardRules.Sum(sellSeats);
            if (Math.Abs(diff) <= 0.01d)
            {
                return;
            }

            LeaderboardSeat counterparty = new LeaderboardSeat();
            counterparty.Name = LeaderboardRules.CounterpartySeatName;
            counterparty.Amount = Math.Abs(diff);
            if (diff > 0d)
            {
                sellSeats.Add(counterparty);
            }
            else
            {
                buySeats.Add(counterparty);
            }

            // 上限 5 席（真实桶 3 + 玩家 1 + 对手盘 1 = 5，正常不会进这个分支）。
            TrimSeats(buySeats);
            TrimSeats(sellSeats);
        }

        private static void TrimSeats(List<LeaderboardSeat> seats)
        {
            while (seats.Count > 5)
            {
                seats.RemoveAt(seats.Count - 1);
            }
        }

        /// <summary>
        /// 榜单排序：|当日涨跌幅| 降序；同幅时按 AssetId 序数升序（确定性 tie-break，跨平台稳定）。
        /// </summary>
        private static int CompareLeaderboardRowsDescending(LeaderboardEntry a, LeaderboardEntry b)
        {
            double left = a == null ? 0d : Math.Abs(a.ChangePercent);
            double right = b == null ? 0d : Math.Abs(b.ChangePercent);
            if (left > right)
            {
                return -1;
            }

            if (left < right)
            {
                return 1;
            }

            string leftId = a == null || a.AssetId == null ? string.Empty : a.AssetId;
            string rightId = b == null || b.AssetId == null ? string.Empty : b.AssetId;
            return string.CompareOrdinal(leftId, rightId);
        }

        /// <summary>
        /// 把玩家席位**按金额插到正确名次**（不再硬替第 0 席）。
        /// 金额就是玩家当日**真实**成交名义额（上界由 entry.TurnoverAmount 兜住）。
        /// </summary>
        private static void ApplyPlayerSeat(List<LeaderboardSeat> seats, double playerNotional)
        {
            if (seats == null || playerNotional <= 0d || double.IsNaN(playerNotional))
            {
                return;
            }

            LeaderboardSeat playerSeat = new LeaderboardSeat();
            playerSeat.Name = LeaderboardRules.PlayerSeatName;
            playerSeat.IsPlayer = true;
            playerSeat.Amount = playerNotional;

            int index = 0;
            while (index < seats.Count && seats[index] != null && seats[index].Amount >= playerSeat.Amount)
            {
                index += 1;
            }

            seats.Insert(index, playerSeat);
        }

        private static int StableHash(string value)
        {
            unchecked
            {
                int hash = 17;
                string text = value ?? string.Empty;
                for (int i = 0; i < text.Length; i++)
                {
                    hash = hash * 31 + text[i];
                }

                return hash & 0x7FFFFFF;
            }
        }

        // =====================================================================
        // 市民贷款 + 违约拍卖（契约 §二十三 v3.0）—— 聚合模拟，不逐个市民建对象
        // =====================================================================

        private static CitizenLoanSettings s_LoanSettings = new CitizenLoanSettings();
        private static CitizenLoanPortfolio s_LoanPortfolio = new CitizenLoanPortfolio();
        private static List<PendingDisposal> s_PendingDisposals = new List<PendingDisposal>();
        private static List<AuctionRecord> s_AuctionRecords = new List<AuctionRecord>();
        /// <summary>Loan approval mode (0 = auto, 1 = manual). Independent of the auction flag.</summary>
        private static int s_LoanApprovalMode = LoanApprovalMode.Auto;
        /// <summary>Pending loan applications (bounded to 20, oldest evicted).</summary>
        private static List<CitizenLoanApplication> s_LoanApplications = new List<CitizenLoanApplication>();
        /// <summary>最近一次产生申请的游戏日（A011 二轮：Manual 模式日界闸，防同日刷满 20 条）。</summary>
        private static int s_LoanApplicationQueuedDay = -1;
        /// <summary>Approval history (bounded to 100, oldest dropped).</summary>
        private static List<CitizenLoanDecisionRecord> s_LoanApprovalHistory = new List<CitizenLoanDecisionRecord>();
        private static int s_LoanApplicationCounter;
        /// <summary>Last loan-approval result code (for the UI).</summary>
        private static string s_LastLoanApprovalStatus = string.Empty;

        /// <summary>Max pending applications.</summary>
        public const int kMaxLoanApplications = 20;
        /// <summary>Max approval history entries.</summary>
        public const int kMaxLoanApprovalHistory = 100;

        /// <summary>
        /// 一笔贷款**结清**（本息还清 / 违约处置完）之后的冷却天数（游戏日）。
        ///
        /// 冷却结束银行才会开启**下一轮**放贷（Auto 直接放贷 / Manual 产生新的申请单）。
        /// 取 30 = 一个分期期数 <see cref="CitizenLoanRules.kDaysPerInstallment"/>：
        /// 既保证"还清后不会每 tick 立刻重新放贷"，又能在下一期内恢复"市民来贷款"。
        /// </summary>
        public const int kLoanCycleCooldownDays = 30;

        /// <summary>
        /// 结清来源：**旧档自愈**（`SettleCitizenLoans` 每 tick 入口的归位调用专用）。
        ///
        /// 它和"真的还清 / 拍卖处置 / 坏账核销"语义不同：只是替旧版本把漏掉的 `DueDay` 归位，
        /// 本金其实早已为 0。契约 §二十三 v3.21 起，只有它**不吃 30 天冷却**（见
        /// <see cref="CompleteLoanCycleIfSettled"/>）—— 否则老玩家升级后会被罚 30 天看不到申请。
        /// </summary>
        private const string kStaleHealReason = "stale-due-day";

        /// <summary>Set the loan approval mode (0 = auto, 1 = manual).</summary>
        public static void SetCitizenLoanApprovalMode(int mode)
        {
            lock (s_Lock)
            {
                s_LoanApprovalMode = LoanApprovalMode.Normalize(mode);
            }
        }

        public static string LastLoanApprovalStatusValue
        {
            get { lock (s_Lock) { return s_LastLoanApprovalStatus; } }
        }

        public static int RevisionValue
        {
            get { lock (s_Lock) { return s_Revision; } }
        }

        public static int LoanApprovalModeValue
        {
            get { lock (s_Lock) { return s_LoanApprovalMode; } }
        }

        public static List<CitizenLoanApplication> LoanApplications()
        {
            lock (s_Lock) { return new List<CitizenLoanApplication>(s_LoanApplications); }
        }

        public static List<CitizenLoanDecisionRecord> LoanApprovalHistory()
        {
            lock (s_Lock) { return new List<CitizenLoanDecisionRecord>(s_LoanApprovalHistory); }
        }

        /// <summary>
        /// Contract 23 v3.15: accrue interest DAILY (simple interest, overwrite not accumulate),
        /// so the UI shows a growing number during the period instead of $0 until day 30.
        /// </summary>
        private static void UpdateAccruedInterest(CityMetrics metrics)
        {
            if (metrics == null || s_LoanDueDay < 0 || s_LoanPortfolio.PrincipalOutstanding <= 0.01d)
            {
                return;
            }

            // （A011 二轮硬修）逾期后欠息冻结，不再计提也不被覆盖：
            // 1) 逾期即违约，违约金已一次性计提（SettleCitizenLoans ③），主张进入
            //    处置链（宽限/拍卖/核销），欠息停滚是银行实务口径；
            // 2) 腐蚀根因：下方覆盖式预提按 30 天窗口回卷——`elapsed` 每过 30 天归零重算，
            //    已计提未结的当期利息被新一轮预提直接覆盖蒸发（玩家收入侧真金白银损失）。
            //    到期即停 ⇒ 最后一个窗口的预提值原样冻结，回卷蒸发路径整体消失。
            // 口径与 IsOverdue 一致：到期日当天仍可计提。
            // ⚠️ 冻结只作用于「利息覆盖」；明细行每日报刷的「逾期 N 天」（v3.22）必须照跑——
            //    玩家面板的逾期天数不允许因欠息冻结而停在 0。
            if (CitizenLoanRules.IsOverdue(metrics.DayIndex, s_LoanDueDay))
            {
                if (s_LoanBook.Count > 0)
                {
                    int frozenOverdueDays = LoanBookOverdueDays();
                    for (int i = 0; i < s_LoanBook.Count; i++)
                    {
                        if (s_LoanBook[i] != null)
                        {
                            s_LoanBook[i].OverdueDays = frozenOverdueDays;
                        }
                    }
                }

                return;
            }

            int principalDays = CitizenLoanRules.kDaysPerInstallment;

            // Contract 23 v3.17: derive the period window PURELY from existing state, so no
            // state-machine change is needed (seeding s_LoanNextInstallmentDay broke 4 tests).
            int loanStart = s_LoanDueDay - s_LoanSettings.TermDays;
            if (loanStart < 0)
            {
                loanStart = 0;
            }

            int periodsElapsed = (metrics.DayIndex - loanStart) / principalDays;
            if (periodsElapsed < 0)
            {
                periodsElapsed = 0;
            }

            int startDay = loanStart + periodsElapsed * principalDays;
            int elapsed = metrics.DayIndex - startDay;
            if (elapsed < 0)
            {
                elapsed = 0;
            }

            if (elapsed > principalDays)
            {
                elapsed = principalDays;
            }

            s_LoanPortfolio.InterestReceivable = CitizenLoanRules.Interest(
                s_LoanPortfolio.PrincipalOutstanding, s_LoanSettings.InterestPercent, elapsed);

            // Contract 23 v3.18: keep the per-citizen book in step with the daily aggregate,
            // distributed by borrowed amount. PaidInstallments is NOT touched here.
            if (s_LoanBook.Count == 0)
            {
                return;
            }

            double totalAmount = 0d;
            for (int i = 0; i < s_LoanBook.Count; i++)
            {
                if (s_LoanBook[i] != null)
                {
                    totalAmount += s_LoanBook[i].Amount;
                }
            }

            if (totalAmount <= 0.01d)
            {
                return;
            }

            // v3.22：明细每行的「逾期 N 天」**每天**刷新。
            // 只在分期结算那一刻写（旧行为）会让它在两个还款日之间一直停在 0/旧值
            // —— 玩家在面板上看到的"逾期 0 天"就是这样来的（探针：逾期第 7 天仍为 0）。
            int overdueDaysNow = LoanBookOverdueDays();

            for (int i = 0; i < s_LoanBook.Count; i++)
            {
                CitizenLoanEntry entry = s_LoanBook[i];
                if (entry == null)
                {
                    continue;
                }

                entry.InterestReceivable =
                    s_LoanPortfolio.InterestReceivable * (entry.Amount / totalAmount);
                entry.OverdueDays = overdueDaysNow;
            }
        }
        /// <summary>Manual mode: queue an application instead of issuing the loan.</summary>
        private static void QueueLoanApplication(CityMetrics metrics)
        {
            if (metrics == null || metrics.Treasury <= 0L)
            {
                return;
            }

            // （A011 二轮硬修）日界闸：每个游戏日至多产生一条申请。
            // 此前无任何日界判定：SettleCitizenLoans 每个行情 tick 都调一次（一天多拍），
            // 同一天即可刷满 kMaxLoanApplications=20 条同日申请——「批量批准」会一次性
            // 放出 20 倍额度，与「市民每天来申请」的叙事完全脱节。
            if (s_LoanApplicationQueuedDay == metrics.DayIndex)
            {
                return;
            }

            double principal = CitizenLoanRules.LendingPrincipal(0.05d, metrics.Treasury, s_LoanSettings);
            if (principal <= 0d)
            {
                return;
            }

            s_LoanApplicationQueuedDay = metrics.DayIndex;
            s_LoanApplicationCounter += 1;
            CitizenLoanApplication application = new CitizenLoanApplication();
            application.ApplicationId = "loan-app-" + metrics.DayIndex.ToString() + "-" + s_LoanApplicationCounter.ToString();
            int seed = StableHash(application.ApplicationId);
            application.BorrowerName = "Citizen #" + (Math.Abs(seed) % 9000 + 1000).ToString();
            application.Amount = principal;
            application.TermDays = s_LoanSettings.TermDays;
            application.RatePercent = s_LoanSettings.InterestPercent;
            application.Day = metrics.DayIndex;

            s_LoanApplications.Add(application);
            while (s_LoanApplications.Count > kMaxLoanApplications)
            {
                s_LoanApplications.RemoveAt(0);
            }

            s_Revision += 1;
        }
        /// <summary>Approve one pending application: it becomes a loan and is recorded.</summary>
        public static string ApproveLoanApplication(string applicationId)
        {
            lock (s_Lock)
            {
                int index = FindApplicationIndex(applicationId);
                if (index < 0)
                {
                    s_LastLoanApprovalStatus = LoanApprovalStatus.NotFound;
                    return LoanApprovalStatus.NotFound;
                }

                CitizenLoanApplication application = s_LoanApplications[index];
                s_LoanApplications.RemoveAt(index);
                IssueLoanFromApplication(application, LoanDecision.PlayerApproved, -1, string.Empty);
                s_LastLoanApprovalStatus = LoanApprovalStatus.Ok;
                    return LoanApprovalStatus.Ok;
            }
        }

        /// <summary>Reject one pending application: no loan is issued, the vote is recorded.</summary>
        public static string RejectLoanApplication(string applicationId, int dayIndex, string reason)
        {
            lock (s_Lock)
            {
                int index = FindApplicationIndex(applicationId);
                if (index < 0)
                {
                    s_LastLoanApprovalStatus = LoanApprovalStatus.NotFound;
                    return LoanApprovalStatus.NotFound;
                }

                CitizenLoanApplication application = s_LoanApplications[index];
                s_LoanApplications.RemoveAt(index);
                RecordLoanDecision(application, LoanDecision.PlayerRejected, dayIndex, reason);
                s_LastLoanApprovalStatus = LoanApprovalStatus.Ok;
                    return LoanApprovalStatus.Ok;
            }
        }

        /// <summary>Approve every pending application (only the pending ones).</summary>
        public static string ApproveAllLoanApplications(int dayIndex)
        {
            lock (s_Lock)
            {
                if (s_LoanApplications.Count == 0)
                {
                    s_LastLoanApprovalStatus = LoanApprovalStatus.NonePending;
                    return LoanApprovalStatus.NonePending;
                }

                List<CitizenLoanApplication> copy = new List<CitizenLoanApplication>(s_LoanApplications);
                s_LoanApplications.Clear();
                for (int i = 0; i < copy.Count; i++)
                {
                    IssueLoanFromApplication(copy[i], LoanDecision.PlayerApproved, dayIndex, string.Empty);
                }

                s_LastLoanApprovalStatus = LoanApprovalStatus.Ok;
                    return LoanApprovalStatus.Ok;
            }
        }

        private static int FindApplicationIndex(string applicationId)
        {
            if (string.IsNullOrEmpty(applicationId))
            {
                return -1;
            }

            for (int i = 0; i < s_LoanApplications.Count; i++)
            {
                if (s_LoanApplications[i] != null && s_LoanApplications[i].ApplicationId == applicationId)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>Issue a loan from an approved application and record the decision.</summary>
        private static void IssueLoanFromApplication(CitizenLoanApplication application, string decision, int dayIndex, string reason)
        {
            if (application == null)
            {
                return;
            }

            double principal = application.Amount;
            if (principal > 0d)
            {
                s_LoanPortfolio.TotalLent += principal;
                s_LoanPortfolio.PrincipalOutstanding += principal;
                AddLoanBookEntry(principal, application.Day);
                s_LoanDueDay = CitizenLoanRules.DueDay(application.Day, s_LoanSettings);
            }

            RecordLoanDecision(application, decision, dayIndex, reason);
            s_Revision += 1;
        }

        private static void RecordLoanDecision(CitizenLoanApplication application, string decision, int dayIndex, string reason)
        {
            if (application == null)
            {
                return;
            }

            CitizenLoanDecisionRecord record = new CitizenLoanDecisionRecord();
            record.Day = dayIndex >= 0 ? dayIndex : application.Day;
            record.BorrowerName = application.BorrowerName;
            record.Amount = application.Amount;
            record.Decision = decision;
            record.Reason = reason ?? string.Empty;
            s_LoanApprovalHistory.Add(record);
            while (s_LoanApprovalHistory.Count > kMaxLoanApprovalHistory)
            {
                s_LoanApprovalHistory.RemoveAt(0);
            }
        }
        /// <summary>Single-loan book for the UI (bounded to 50 entries; aggregate stays authoritative).</summary>
        private static List<CitizenLoanEntry> s_LoanBook = new List<CitizenLoanEntry>();
        /// <summary>Earliest day the bank may issue the next loan after a repayment (-1 = now).</summary>
        private static int s_LoanNextIssueDay = -1;

        /// <summary>First day of the CURRENT installment period (-1 = unknown).</summary>
        private static int s_LoanInstallmentStartDay = -1;

        /// <summary>Last day the noisy "wait" probe printed (diagnostics only).</summary>
        private static int s_LastInstallmentProbeDay = -1;
        private static int s_LoanBookCounter;

        /// <summary>Maximum entries kept in the per-citizen loan book.</summary>
        public const int kMaxLoanBookEntries = 50;

        /// <summary>分期：下一期到期日（-1 = 未开始）。</summary>
        private static int s_LoanNextInstallmentDay = -1;
        /// <summary>分期：已经扣到第几期（0 基）。</summary>
        private static int s_LoanInstallmentIndex;
        /// <summary>分期：总期数。</summary>
        private static int s_LoanInstallmentTotal = 1;
        /// <summary>分期：本期是否已经计过逾期违约金（**仅首次** ✓）。</summary>
        private static bool s_LoanOverduePenaltyCharged;
        /// <summary>本轮放贷的到期日（聚合，单一批次）。</summary>
        private static int s_LoanDueDay = -1;
        private static bool s_LoanPenaltyCharged;
        /// <summary>最近一次拍卖的结果码 / 回收 / 坏账（界面提示）。</summary>
        private static string s_LastAuctionStatus = string.Empty;
        private static double s_LastAuctionRecovered;
        private static double s_LastAuctionWriteOff;

        /// <summary>市民贷款设置推入（开关 / 利率 / 期限 / 违约金 / 宽限 / 需批准 / 放贷系数）。</summary>
        public static void SetCitizenLoanSettings(bool enabled, double interest, int termDays, double penalty, int graceDays, bool requireApproval, double lendingFactor)
        {
            lock (s_Lock)
            {
                s_LoanSettings.Enabled = enabled;
                s_LoanSettings.InterestPercent = interest;
                s_LoanSettings.TermDays = termDays;
                s_LoanSettings.PenaltyPercent = penalty;
                s_LoanSettings.GraceDays = graceDays;
                s_LoanSettings.RequireApproval = requireApproval;
                s_LoanSettings.LendingFactor = lendingFactor;
                s_LoanSettings.Normalize();
            }
        }

        /// <summary>
        /// **逾期强制核销阈值**推入（游戏日，0 = 关闭核销；由 <see cref="CitizenLoanSettings.Normalize"/>
        /// 夹到 0–365）。这是方案 A 的可调开关，来自 <c>Setting.LoanWriteOffDays</c>。
        ///
        /// 单独一个入口（没有并进 <see cref="SetCitizenLoanSettings"/>）是为了**不动既有签名** ——
        /// 27 处调用点、以及所有既有断言都不需要改 ✓。
        /// </summary>
        public static void SetCitizenLoanWriteOffDays(int days)
        {
            lock (s_Lock)
            {
                s_LoanSettings.WriteOffDays = days;
                s_LoanSettings.Normalize();
            }
        }

        /// <summary>当前生效的逾期核销阈值（只读回读口；**0 = 关闭核销**）。</summary>
        public static int LoanWriteOffDaysValue
        {
            get { lock (s_Lock) { return s_LoanSettings.WriteOffDays; } }
        }

        /// <summary>Set only the loan interest rate (other settings untouched). Clamped to 0-50.</summary>
        public static string SetCitizenLoanRate(double percent)
        {
            lock (s_Lock)
            {
                if (!s_LoanSettings.Enabled)
                {
                    return CitizenLoanStatus.Disabled;
                }

                if (double.IsNaN(percent) || double.IsInfinity(percent))
                {
                    return CitizenLoanStatus.InvalidAmount;
                }

                double safe = percent < 0d ? 0d : (percent > 50d ? 50d : percent);
                s_LoanSettings.InterestPercent = safe;
                s_Revision += 1;
                return CitizenLoanStatus.Ok;
            }
        }

        /// <summary>Set only the loan term in days (other settings untouched). Clamped to 7-720.</summary>
        public static string SetCitizenLoanTerm(double days)
        {
            lock (s_Lock)
            {
                if (!s_LoanSettings.Enabled)
                {
                    return CitizenLoanStatus.Disabled;
                }

                if (double.IsNaN(days) || double.IsInfinity(days))
                {
                    return CitizenLoanStatus.InvalidAmount;
                }

                int safe = (int)Math.Round(days);
                if (safe < 7)
                {
                    safe = 7;
                }

                if (safe > 720)
                {
                    safe = 720;
                }

                s_LoanSettings.TermDays = safe;
                s_Revision += 1;
                return CitizenLoanStatus.Ok;
            }
        }

        /// <summary>Current loan interest rate (percent per year).</summary>
        public static double LoanRatePercent
        {
            get { lock (s_Lock) { return s_LoanSettings.InterestPercent; } }
        }

        /// <summary>Current loan term in days.</summary>
        public static int LoanTermDaysValue
        {
            get { lock (s_Lock) { return s_LoanSettings.TermDays; } }
        }
        /// <summary>
        /// **提前还款**（契约 §二十三 v3.2）：一次性结清未偿本金 + 已计利息，
        /// 并收取 **未偿本金 × 10%** 的违约金（一次性）。
        ///
        /// 钱从玩家钱包出（`s_PendingWalletDelta` 为负表示支出）—— 但钱包累加器按既有约定只承载
        /// 非负的"付出/回收"，因此这里把支出记为**银行侧应收**，回收时才进钱包（与放贷口径一致）。
        /// </summary>
        /// <summary>
        /// Write the installment result back onto the per-citizen book (contract 23 v3.6).
        /// The aggregate stays authoritative: the book is scaled proportionally so that
        /// Σ outstanding == PrincipalOutstanding holds after every period.
        /// </summary>
        private static void SyncLoanBookAfterInstallment()
        {
            if (s_LoanBook.Count == 0)
            {
                // 没有明细 ⇒ 借款人数必须是 0（口径与明细同源）。
                s_LoanPortfolio.BorrowerCount = 0;
                return;
            }

            // 先摘掉**已结清**的条目，再摊聚合。
            // 顺序反了（先摊后摘）会把已结清条目的份额摊成一个"幽灵余额"，
            // 摊完再删又把那份份额丢掉 ⇒ Σ 明细 < 聚合，
            // 正是玩家截图里「4789 万对不上 21 笔」那类偏差。
            for (int i = s_LoanBook.Count - 1; i >= 0; i--)
            {
                CitizenLoanEntry entry = s_LoanBook[i];
                if (entry == null || entry.OutstandingPrincipal <= 0.01d)
                {
                    s_LoanBook.RemoveAt(i);
                }
            }

            if (s_LoanBook.Count == 0)
            {
                s_LoanPortfolio.BorrowerCount = 0;
                return;
            }

            int overdueDaysNow = LoanBookOverdueDays();
            for (int i = 0; i < s_LoanBook.Count; i++)
            {
                CitizenLoanEntry entry = s_LoanBook[i];
                if (entry.PaidInstallments < entry.InstallmentTotal)
                {
                    entry.PaidInstallments += 1;
                }

                // 「逾期 N 天」= 真实天数（不是逾期人数）。
                entry.OverdueDays = overdueDaysNow;
            }

            // 聚合是权威口径：摊完 ⇒ Σ 明细未偿 == PrincipalOutstanding（±0.01）。
            DistributeAggregateToLoanBook();

            double bookTotal = 0d;
            for (int i = 0; i < s_LoanBook.Count; i++)
            {
                bookTotal += s_LoanBook[i].OutstandingPrincipal;
            }

            Console.WriteLine("Loan book sync: entries=" + s_LoanBook.Count
                + " bookTotal=" + bookTotal.ToString("0.##")
                + " aggregate=" + s_LoanPortfolio.PrincipalOutstanding.ToString("0.##")
                + " index=" + s_LoanInstallmentIndex + "/" + s_LoanInstallmentTotal);
        }

        /// <summary>Add a display entry, evicting the earliest maturity when the book is full.</summary>
        private static void AddLoanBookEntry(double principal, int dayIndex)
        {
            bool evicted = false;
            if (s_LoanBook.Count >= kMaxLoanBookEntries)
            {
                int oldest = 0;
                for (int i = 1; i < s_LoanBook.Count; i++)
                {
                    if (s_LoanBook[i] != null && s_LoanBook[i].MaturityDay < s_LoanBook[oldest].MaturityDay)
                    {
                        oldest = i;
                    }
                }

                s_LoanBook.RemoveAt(oldest);
                evicted = true;
            }

            s_LoanBookCounter += 1;
            CitizenLoanEntry entry = new CitizenLoanEntry();
            int seed = StableHash("loan-" + dayIndex.ToString() + "-" + s_LoanBookCounter.ToString());
            entry.BorrowerName = "Citizen #" + (Math.Abs(seed) % 9000 + 1000).ToString();
            entry.Amount = principal;
            entry.Day = dayIndex;
            entry.TermDays = s_LoanSettings.TermDays;
            entry.RatePercent = s_LoanSettings.InterestPercent;
            entry.PaidInstallments = 0;
            entry.InstallmentTotal = CitizenLoanRules.InstallmentCount(s_LoanSettings.TermDays);
            entry.OutstandingPrincipal = principal;
            entry.InterestReceivable = 0d;
            entry.OverdueDays = 0;
            s_LoanBook.Add(entry);

            // 满 50 条时的淘汰会带走它在聚合里的那一份主体份额（钱不会少，但明细会对不上）
            // ⇒ 立刻按聚合重摊，保持 Σ 明细 == 聚合。
            if (evicted)
            {
                DistributeAggregateToLoanBook();
            }
            else
            {
                s_LoanPortfolio.BorrowerCount = UnsettledLoanBookCount();
            }
        }

        /// <summary>
        /// **借款人数口径**（契约 §二十三 v3.22）：明细里**未结清**的笔数 ——
        /// `s_LoanBook` 中 `OutstandingPrincipal &gt; 0.01` 的条目数。
        ///
        /// 废掉的旧口径：放贷时写 `CitizenLoanRules.BorrowerCount(0.05, 1000)`
        /// = `Math.Round(1000 × 0.05 × 0.01)` = `Math.Round(0.5)` = **0**
        /// （.NET 默认 ToEven 取整），而且与逐笔明细完全无关
        /// ⇒ 玩家截图「借款市民明细 21 笔 / 借款人数 0」。
        /// 统计必须与明细同源，不允许再出现"聚合模拟公式"这种第二真相。
        /// </summary>
        private static int UnsettledLoanBookCount()
        {
            int count = 0;
            for (int i = 0; i < s_LoanBook.Count; i++)
            {
                CitizenLoanEntry entry = s_LoanBook[i];
                if (entry != null && entry.OutstandingPrincipal > 0.01d)
                {
                    count += 1;
                }
            }

            return count;
        }

        /// <summary>
        /// 把聚合未偿本金 / 应收利息按「借款金额」份额摊回逐笔明细（幂等）。
        /// 摊完 ⇒ **Σ 明细未偿 == PrincipalOutstanding**（±0.01），
        /// 并把借款人数刷新为未结清笔数 ⇒ 明细、汇总、快照三处永远同一口径。
        ///
        /// 口径细节：只摊给**未结清**（`OutstandingPrincipal &gt; 0.01`）的条目 ——
        /// 已结清条目（未偿 0）不许被"摊"回余额，否则明细会凭空复活一笔已还完的贷款。
        /// 若一个未结清条目都没有（旧档全是 0），退回按全部条目摊，保证 Σ == 聚合。
        /// </summary>
        private static void DistributeAggregateToLoanBook()
        {
            double unsettledAmount = 0d;
            double allAmount = 0d;
            for (int i = 0; i < s_LoanBook.Count; i++)
            {
                CitizenLoanEntry entry = s_LoanBook[i];
                if (entry == null)
                {
                    continue;
                }

                allAmount += entry.Amount;
                if (entry.OutstandingPrincipal > 0.01d)
                {
                    unsettledAmount += entry.Amount;
                }
            }

            bool onlyUnsettled = unsettledAmount > 0.01d;
            double totalAmount = onlyUnsettled ? unsettledAmount : allAmount;

            double aggregate = s_LoanPortfolio.PrincipalOutstanding;
            double aggregateInterest = s_LoanPortfolio.InterestReceivable;

            for (int i = 0; i < s_LoanBook.Count; i++)
            {
                CitizenLoanEntry entry = s_LoanBook[i];
                if (entry == null)
                {
                    continue;
                }

                if (onlyUnsettled && entry.OutstandingPrincipal <= 0.01d)
                {
                    // 已结清条目：保持 0（不复活），也不参与份额。
                    entry.OutstandingPrincipal = 0d;
                    entry.InterestReceivable = 0d;
                    continue;
                }

                double share = totalAmount > 0.01d ? entry.Amount / totalAmount : 0d;
                entry.OutstandingPrincipal = aggregate * share;
                entry.InterestReceivable = aggregateInterest * share;
            }

            s_LoanPortfolio.BorrowerCount = UnsettledLoanBookCount();
        }

        /// <summary>
        /// 本轮贷款的**真实逾期天数**（未到期 / 未放贷 ⇒ 0）。
        ///
        /// 口径纠偏：`OverdueCount` 是**人数**（未结清笔数），过去却被当成"逾期天数"
        /// 写进明细行（`entry.OverdueDays = OverdueCount`）和快照 `loanOverdueDays`
        /// ⇒ 界面会把「21 人逾期」显示成「逾期 21 天」。
        /// </summary>
        private static int LoanBookOverdueDays()
        {
            int today = s_Market != null ? s_Market.DayIndex : 0;
            if (s_LoanDueDay < 0 || today <= s_LoanDueDay)
            {
                return 0;
            }

            return today - s_LoanDueDay;
        }

        /// <summary>Read-only copy of the per-citizen loan book.</summary>
        public static List<CitizenLoanEntry> LoanBook()
        {
            lock (s_Lock)
            {
                return new List<CitizenLoanEntry>(s_LoanBook);
            }
        }
        /// <summary>Installment progress: periods already deducted (diagnostics / assertions).</summary>
        public static int LoanInstallmentIndex
        {
            get { lock (s_Lock) { return s_LoanInstallmentIndex; } }
        }

        /// <summary>Installment progress: next due day (-1 = not initialised).</summary>
        public static int LoanNextInstallmentDay
        {
            get { lock (s_Lock) { return s_LoanNextInstallmentDay; } }
        }

        /// <summary>
        /// 本轮放贷的到期日（-1 = 未放贷）。契约 §二十三 v3.19（schema 3）：
        /// 它决定逾期违约金与"可拍卖"判定，**必须随存档往返**，否则读档后旧贷款永远不会到期。
        /// </summary>
        public static int LoanDueDay
        {
            get { lock (s_Lock) { return s_LoanDueDay; } }
        }

        /// <summary>
        /// 下一次允许放贷的游戏日（-1 = 现在即可）。
        ///
        /// 契约 §二十三 v3.20：一笔贷款**结清**（还清 / 违约处置完）后写成
        /// `结清日 + kLoanCycleCooldownDays`，冷却结束银行才开启下一轮放贷；
        /// 在此之前它一直是 -1（从没被推进过 ⇒ 无法替代 `s_LoanDueDay &lt; 0` 这个判据，
        /// 这正是"市民不来贷款"的根因之一）。只读回读口，供测试与诊断使用。
        /// </summary>
        public static int LoanNextIssueDay
        {
            get { lock (s_Lock) { return s_LoanNextIssueDay; } }
        }
        public static string PrepayLoan()
        {
            lock (s_Lock)
            {
                if (!s_LoanSettings.Enabled)
                {
                    return CitizenLoanStatus.Disabled;
                }

                if (s_LoanPortfolio.PrincipalOutstanding <= 0.01d)
                {
                    return CitizenLoanStatus.NonePending;
                }

                double principal = s_LoanPortfolio.PrincipalOutstanding;
                double penalty = CitizenLoanRules.PrepaymentPenalty(principal);
                double interest = s_LoanPortfolio.InterestReceivable;

                s_LoanPortfolio.PenaltyReceivable += penalty;
                s_LoanPortfolio.PrincipalOutstanding = 0d;
                s_LoanPortfolio.InterestReceivable = 0d;
                s_LoanPortfolio.Recovered += principal + interest + penalty;
                s_LoanPortfolio.OverdueCount = 0;
                s_LoanDueDay = -1;
                s_PendingDisposals.Clear();
                // v3.22：明细必须与汇总一起结清。聚合未偿已归零，明细里任何"未结清"条目
                // 都是自相矛盾（玩家截图：未偿本金 0 / 明细仍挂着旧未偿）。
                // 清空后 Σ 明细 == 聚合 == 0，借款人数 == 0。
                s_LoanBook.Clear();
                s_LoanPortfolio.BorrowerCount = 0;
                s_Revision += 1;
                ModDiagnostics.Info("Loan prepaid: principal=" + principal.ToString("0.##")
                    + " interest=" + interest.ToString("0.##")
                    + " penalty=" + penalty.ToString("0.##"));
                return CitizenLoanStatus.Ok;
            }
        }
        /// <summary>待处置队列（只读副本，最新在前）。</summary>
        public static List<PendingDisposal> GetPendingDisposals()
        {
            lock (s_Lock)
            {
                return new List<PendingDisposal>(s_PendingDisposals);
            }
        }

        /// <summary>最近一次拍卖的记录（只读副本）。</summary>
        public static List<AuctionRecord> AuctionRecords()
        {
            lock (s_Lock)
            {
                return new List<AuctionRecord>(s_AuctionRecords);
            }
        }

        public static string LastAuctionStatus
        {
            get { lock (s_Lock) { return s_LastAuctionStatus; } }
        }

        public static double LastAuctionRecovered
        {
            get { lock (s_Lock) { return s_LastAuctionRecovered; } }
        }

        public static double LastAuctionWriteOff
        {
            get { lock (s_Lock) { return s_LastAuctionWriteOff; } }
        }

        public static CitizenLoanPortfolio LoanPortfolio()
        {
            lock (s_Lock)
            {
                CitizenLoanPortfolio copy = new CitizenLoanPortfolio();
                // v3.22：借款人数与逐笔明细同源（未结清笔数）。
                // 旧实现直接返回聚合字段，而那个字段被聚合模拟公式写成恒 0。
                copy.BorrowerCount = UnsettledLoanBookCount();
                copy.PrincipalOutstanding = s_LoanPortfolio.PrincipalOutstanding;
                copy.InterestReceivable = s_LoanPortfolio.InterestReceivable;
                copy.PenaltyReceivable = s_LoanPortfolio.PenaltyReceivable;
                copy.OverdueCount = s_LoanPortfolio.OverdueCount;
                copy.Recovered = s_LoanPortfolio.Recovered;
                copy.BadDebt = s_LoanPortfolio.BadDebt;
                copy.TotalLent = s_LoanPortfolio.TotalLent;
                copy.TotalClaimed = s_LoanPortfolio.TotalClaimed;
                copy.InterestPaid = s_LoanPortfolio.InterestPaid;
                return copy;
            }
        }

        /// <summary>当前是否处于"需玩家批准"模式。</summary>
        public static bool LoanRequireApproval
        {
            get { lock (s_Lock) { return s_LoanSettings.RequireApproval; } }
        }

        /// <summary>
        /// **一键拍卖**当前所有可处置的违约市民（独立按钮用，契约 §二十三 v3.0）。
        /// 需批准模式下这是唯一入口；自动处置模式下也可手动调用（幂等）。
        /// </summary>
        public static string AuctionAllPending()
        {
            lock (s_Lock)
            {
                if (!s_LoanSettings.Enabled)
                {
                    s_LastAuctionStatus = CitizenLoanStatus.Disabled;
                    return CitizenLoanStatus.Disabled;
                }

                if (s_PendingDisposals.Count == 0)
                {
                    s_LastAuctionStatus = CitizenLoanStatus.NonePending;
                    return CitizenLoanStatus.NonePending;
                }

                double recoveredTotal = 0d;
                double writeOffTotal = 0d;
                // （A011 二轮硬修）逐条处置时不能用倒序索引删：ApplyDisposal 尾部的
                // CompleteLoanCycleIfSettled 会在「本金清零」时按 H4 口径清空整只队列，
                // 循环内的 RemoveAt(i) 会踩空越界。改为先快照、逐条处置后按引用移除
                //（若该条已被结清批量清掉，Remove 是无操作，天然安全）。
                List<PendingDisposal> snapshot = new List<PendingDisposal>(s_PendingDisposals);
                for (int i = 0; i < snapshot.Count; i++)
                {
                    double recovered;
                    double writeOff;
                    if (snapshot[i] == null)
                    {
                        continue;
                    }

                    ApplyDisposal(snapshot[i], out recovered, out writeOff);
                    recoveredTotal += recovered;
                    writeOffTotal += writeOff;
                    s_PendingDisposals.Remove(snapshot[i]);
                }

                s_LastAuctionStatus = CitizenLoanStatus.Ok;
                s_LastAuctionRecovered = recoveredTotal;
                s_LastAuctionWriteOff = writeOffTotal;
                s_Revision += 1;
                return CitizenLoanStatus.Ok;
            }
        }

        /// <summary>逐个拍卖（契约 §二十三 v3.0）：按市民标识处置单笔。</summary>
        public static string AuctionOne(string citizenId)
        {
            lock (s_Lock)
            {
                if (!s_LoanSettings.Enabled)
                {
                    s_LastAuctionStatus = CitizenLoanStatus.Disabled;
                    return CitizenLoanStatus.Disabled;
                }

                if (string.IsNullOrEmpty(citizenId))
                {
                    s_LastAuctionStatus = CitizenLoanStatus.InvalidAmount;
                    return CitizenLoanStatus.InvalidAmount;
                }

                int index = -1;
                for (int i = 0; i < s_PendingDisposals.Count; i++)
                {
                    if (s_PendingDisposals[i] != null && s_PendingDisposals[i].CitizenId == citizenId)
                    {
                        index = i;
                        break;
                    }
                }

                if (index < 0)
                {
                    // 已处置过 ⇒ alreadyAuctioned；从未出现 ⇒ nonePending
                    bool auctioned = false;
                    for (int i = 0; i < s_AuctionRecords.Count; i++)
                    {
                        if (s_AuctionRecords[i] != null && s_AuctionRecords[i].CitizenId == citizenId)
                        {
                            auctioned = true;
                            break;
                        }
                    }

                    s_LastAuctionStatus = auctioned ? CitizenLoanStatus.AlreadyAuctioned : CitizenLoanStatus.NonePending;
                    return s_LastAuctionStatus;
                }

                double recovered;
                double writeOff;
                // （A011 二轮硬修）同 AuctionAllPending：ApplyDisposal 结清时可能整队被清，
                // 不能再用处置前的 index RemoveAt（踩空越界）；按引用移除。
                PendingDisposal disposal = s_PendingDisposals[index];
                ApplyDisposal(disposal, out recovered, out writeOff);
                s_PendingDisposals.Remove(disposal);
                s_LastAuctionStatus = CitizenLoanStatus.Ok;
                s_LastAuctionRecovered = recovered;
                s_LastAuctionWriteOff = writeOff;
                s_Revision += 1;
                return CitizenLoanStatus.Ok;
            }
        }

        /// <summary>
        /// 处置一笔：走**既有成交路径**卖出市民持仓（受涨跌停/棘轮约束），
        /// 所得优先还本息 + 违约金，不足记坏账（**不凭空补钱** ✓，**不超卖** ✓）。
        /// </summary>
        private static void ApplyDisposal(PendingDisposal disposal, out double recovered, out double writeOff)
        {
            recovered = 0d;
            writeOff = 0d;
            if (disposal == null)
            {
                return;
            }

            double claim = disposal.TotalOwed;
            double auctionable = disposal.AuctionableHoldingsValue;
            CitizenLoanRules.SettleAuction(claim, auctionable, out recovered, out writeOff);

            // 把拍卖额真的打到市场上（既有入口 ⇒ 受涨跌停/棘轮约束），并回补市民持仓。
            if (recovered > 0d)
            {
                MarketAsset target = FindLiquidAsset();
                if (target != null)
                {
                    double priceBefore = target.Price;
                    s_Market.ApplyOrderImpact(target, -recovered);
                    if (target.Price > 0d && priceBefore > 0d)
                    {
                        // 按成交额折算卖出股数，扣减市民持仓（不出现负持仓 ✓）。
                        double shares = recovered / Math.Max(0.01d, priceBefore);
                        if (shares > target.CitizenHoldingQuantity)
                        {
                            shares = target.CitizenHoldingQuantity;
                        }

                        target.CitizenHoldingQuantity -= shares;
                        // （A011 二轮硬修）数量与市值必须同步扣减，否则股份会「复活」：
                        // MarketEngine 每拍用 CitizenHoldingValue / Price 反推覆盖 Quantity，
                        // 只扣 Quantity 的话，卖掉的抵押品下一拍就被市值原样推回——
                        // 同一笔违约抵押品可被反复拍卖，s_PendingWalletDelta 反复把
                        // 拍卖所得打进玩家钱包（货币增发），BadDebt 也重复累计。
                        // 扣减额 = 卖出股数 × 成交前价（账面市值口径），底夹到 0。
                        target.CitizenHoldingValue -= shares * priceBefore;
                        if (target.CitizenHoldingValue < 0d)
                        {
                            target.CitizenHoldingValue = 0d;
                        }
                    }
                }
            }

            // 契约 §二十三 v3.2：清偿顺序 **违约金 → 利息 → 本金**（不足部分即坏账）。
            double paidPenalty;
            double paidInterest;
            double paidPrincipal;
            double priorityWriteOff;
            CitizenLoanRules.SettleWithPriority(
                recovered,
                disposal.OwedPenalty,
                disposal.OwedInterest,
                disposal.OwedPrincipal,
                out paidPenalty,
                out paidInterest,
                out paidPrincipal,
                out priorityWriteOff);

            s_LoanPortfolio.TotalClaimed += claim;
            s_LoanPortfolio.Recovered += recovered;
            s_LoanPortfolio.BadDebt += priorityWriteOff;
            // 只扣减**实际清偿**的部分；未清偿的留在应收里（或已记坏账），不会凭空消失。
            s_LoanPortfolio.PenaltyReceivable -= paidPenalty;
            s_LoanPortfolio.InterestReceivable -= paidInterest;
            s_LoanPortfolio.PrincipalOutstanding -= paidPrincipal;
            if (s_LoanPortfolio.PrincipalOutstanding < 0d) { s_LoanPortfolio.PrincipalOutstanding = 0d; }
            if (s_LoanPortfolio.InterestReceivable < 0d) { s_LoanPortfolio.InterestReceivable = 0d; }
            if (s_LoanPortfolio.PenaltyReceivable < 0d) { s_LoanPortfolio.PenaltyReceivable = 0d; }
            if (s_LoanPortfolio.OverdueCount > 0) { s_LoanPortfolio.OverdueCount -= 1; }

            // v3.22：部分清偿后按聚合重摊明细 ⇒ Σ 明细未偿 == 未偿本金。
            // 本金若已清零，下面的 CompleteLoanCycleIfSettled 会把明细一起结清。
            if (s_LoanPortfolio.PrincipalOutstanding > 0.01d && s_LoanBook.Count > 0)
            {
                DistributeAggregateToLoanBook();
            }

            s_PendingWalletDelta += recovered;

            AuctionRecord record = new AuctionRecord();
            record.DayIndex = s_Market.DayIndex;
            record.CitizenId = disposal.CitizenId;
            record.Claimed = claim;
            record.Recovered = recovered;
            record.WriteOff = writeOff;
            s_AuctionRecords.Add(record);
            while (s_AuctionRecords.Count > 30)
            {
                s_AuctionRecords.RemoveAt(0);
            }

            // 契约 §二十三 v3.20：违约处置把本息清零（或只剩坏账，本金已清）时，
            // 本轮贷款已经**终结**——同样必须把 s_LoanDueDay 归位，
            // 否则走违约拍卖的城市也永远等不到下一笔贷款 ✗。
            CompleteLoanCycleIfSettled(s_Market.DayIndex, "auction-settled");
        }

        /// <summary>挑一个最"能卖"的标的（成交额最大、未被停牌）。</summary>
        private static MarketAsset FindLiquidAsset()
        {
            MarketAsset best = null;
            // （A011 二轮硬修）挑选标准从「成交量 Volume 最大」改为「市民可卖市值最大」。
            // 旧口径的实锤缺陷：内置标的的 Volume 是初始常数（远大于真实成交标的的
            // 每日量纲），恒为「最流动」，但其市民持仓 ≈0 —— 拍卖打出去的回收额
            // 实际只卖掉零星碎股，账面却按全额 recovered 给玩家钱包入账
            //（抵押品根本没有真实卖出 = 凭空印钱的另一半链条），
            // 且市民持仓几乎毫发无损，同一抵押品下轮违约可以再拍卖一次。
            // 按 Price × CitizenHoldingQuantity 挑最大者：真正持有市民筹码的标的
            // 才是能承接拍卖卖出的「最流动」标的。
            double bestHoldingValue = -1d;
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || asset.Price <= 0d || asset.CitizenHoldingQuantity <= 0d)
                {
                    continue;
                }

                double holdingValue = asset.Price * asset.CitizenHoldingQuantity;
                if (double.IsNaN(holdingValue) || double.IsInfinity(holdingValue) || holdingValue <= 0d)
                {
                    continue;
                }

                if (holdingValue > bestHoldingValue)
                {
                    bestHoldingValue = holdingValue;
                    best = asset;
                }
            }

            return best;
        }

        /// <summary>
        /// 一笔贷款**结清**后把状态归位到"未放贷起点"，并把下一次允许放贷的日期推后一个冷却期。
        ///
        /// 事故（玩家实测第三轮）：**「市民不来贷款 / 市银行的待审申请是空的」**。
        ///
        /// 根因：`s_LoanDueDay &lt; 0` 是**唯一**的"未放贷"判据（Manual 产生申请单、
        /// Auto 直接放贷都要求它），而 `s_LoanDueDay` 只在
        /// ① `IssueLoanFromApplication`（写一个未来日）和 ② `PrepayLoan`（提前还款，归位 -1）
        /// 里被写过 —— **本息还清**（`AdvanceInstallments`）和**违约拍卖处置完**（`ApplyDisposal`）
        /// 都**不归位**。于是放过第一笔之后 `s_LoanDueDay` 永远是一个过去/未来的正数，
        /// `s_LoanDueDay &lt; 0` 再也不成立 ⇒ Manual 不再产生申请单、Auto 也不再放贷：
        /// 整个市民贷款功能**每档存档只放一笔**，玩家看到的就是"市民不来贷款"。
        ///
        /// 同时 `s_LoanNextIssueDay`（注释写着"下一次允许放贷的日期"、并且**已经在 schema 3 里存盘**）
        /// 在此之前**从来没有被任何代码推进过**，永远是 -1 ⇒ 它无法替代上面那个判据。
        /// 本方法补上这一步：结清后 `NextIssueDay = 结清日 + kLoanCycleCooldownDays`，
        /// 冷却期内不再重复放贷，冷却结束后自动开启下一轮 ✓。
        /// </summary>
        /// <param name="dayIndex">判定/结算发生的游戏日（<see cref="CityMetrics.DayIndex"/> 口径）。</param>
        /// <param name="reason">结清来源（诊断日志 + v3.21 起还决定是否给冷却期）。</param>
        private static void CompleteLoanCycleIfSettled(int dayIndex, string reason)
        {
            // 只有"已经放过贷"且"本息真的清零"才算结清；未放贷起点是幂等的空操作。
            if (s_LoanDueDay < 0 || s_LoanPortfolio.PrincipalOutstanding > 0.01d)
            {
                return;
            }

            s_LoanDueDay = -1;
            s_LoanPenaltyCharged = false;
            // v3.22：本息清零 ⇒ 明细里不允许再有余额（口径：借款人数 == 明细未结清笔数）。
            // 正常还清 / 拍卖处置完 / 坏账核销都从这里收口，明细与借款人数一起归零。
            s_LoanBook.Clear();
            s_LoanPortfolio.BorrowerCount = 0;
            // （A011 二轮硬修）结清时待处置队列一并清空，与 PrepayLoan / WriteOffOverdueLoan 同口径。
            // 此前只有「分期还清」从 AdvanceInstallments 走到这里且未清队：旧主张残留在队列 ⇒
            // 下一轮放贷后 BuildPendingDisposals（仅队列空时新建）永远造不出新处置项，
            // 且新一轮违约后玩家仍可按旧轮主张手动触发拍卖 ⇒ 已消灭的贷款主张被二次清算（双花）。
            s_PendingDisposals.Clear();
            if (dayIndex < 0)
            {
                dayIndex = 0;
            }

            // 契约 §二十三 v3.21（**本轮修复 B：旧档不惩罚**）：
            // `kStaleHealReason` 这条来源**不是**"刚刚真的还清"，而只是"替旧版本把漏掉的
            // 归位补上"（存档里 DueDay 停在正数、本金早已为 0）。若它也 +30，老玩家一升级就会
            // 被罚 30 个游戏日看不到申请 —— 实测探针：旧档自愈后 NextIssueDay=741530、
            // 首个申请日 741530，整整 30 天面板全空（而玩家看到的正是"没有市民申请贷款"）。
            // 因此：旧档自愈 ⇒ **当天即可**（=dayIndex）；真实结清（还清 / 拍卖处置 / 坏账核销）
            // ⇒ 仍给 `kLoanCycleCooldownDays` 冷却，防止"结清当天又立刻放贷"把分期用例打红。
            bool staleHeal = string.Equals(reason, kStaleHealReason, StringComparison.Ordinal);
            s_LoanNextIssueDay = staleHeal ? dayIndex : dayIndex + kLoanCycleCooldownDays;
            s_Revision += 1;
            ModDiagnostics.Info("Loan cycle settled (" + reason + "): day=" + dayIndex
                + " nextIssueDay=" + s_LoanNextIssueDay
                + (staleHeal ? " (stale heal: no cooldown)" : string.Empty));
        }

        /// <summary>
        /// **每 tick** 推进市民贷款（契约 §二十三 v3.0）：
        /// 放贷 → 收息 → 逾期判 → 违约金 → 可拍卖 → 自动处置或入队。
        /// 关闭功能 ⇒ 零放贷、零拍卖 ✓。
        /// </summary>
        private static void SettleCitizenLoans(CityMetrics metrics)
        {
            if (metrics == null || !s_LoanSettings.Enabled)
            {
                if (!s_LoanSettings.Enabled)
                {
                    s_PendingDisposals.Clear();
                }

                return;
            }

            lock (s_Lock)
            {
                // ⓪ 自愈：旧档 / 旧版本把贷款还清后没有把 s_LoanDueDay 归位（见
                //    CompleteLoanCycleIfSettled）。这里在每 tick 的入口补一次，
                //    使"已结清但 DueDay 仍是正数"的存档**不必等新贷款还清**就能恢复放贷 ✓。
                //    未放贷起点（DueDay = -1）时它是幂等的空操作。
                //    契约 §二十三 v3.21：这条来源**不吃冷却**（kStaleHealReason）——
                //    旧档升级后当天就能产生申请，而不是再等 30 天 ✗。
                CompleteLoanCycleIfSettled(metrics.DayIndex, kStaleHealReason);

                // ① 首次放贷（聚合、确定性）：财政 × 系数 × 参与度
                bool issueAllowed = s_LoanNextIssueDay < 0 || metrics.DayIndex >= s_LoanNextIssueDay;
                if (s_LoanDueDay < 0 && issueAllowed && s_LoanApprovalMode == LoanApprovalMode.Manual)
                {
                    QueueLoanApplication(metrics);
                }
                else if (s_LoanDueDay < 0 && issueAllowed && metrics.Treasury > 0L)
                {
                    double principal = CitizenLoanRules.LendingPrincipal(0.05d, metrics.Treasury, s_LoanSettings);
                    if (principal > 0d)
                    {
                        s_LoanPortfolio.TotalLent += principal;
                        s_LoanPortfolio.PrincipalOutstanding += principal;
                        AddLoanBookEntry(principal, metrics.DayIndex);
                        // 借款人数 = 明细未结清笔数（不再用聚合模拟公式 CitizenLoanRules.BorrowerCount，
                        // 它把 1000 人口写死并四舍五入成 0，玩家截图因此是「明细 21 笔 / 人数 0」）。
                        s_LoanPortfolio.BorrowerCount = UnsettledLoanBookCount();
                        s_LoanDueDay = CitizenLoanRules.DueDay(metrics.DayIndex, s_LoanSettings);
                        // NOTE (contract 23 v3.16, OPEN): seeding the period here makes the receivable
                        // accrue from day 1, but it conflicts with several existing installment
                        // assertions; reverted pending a dedicated round.
                        s_LoanPenaltyCharged = false;
                        ModDiagnostics.Info("Loan issued: principal=" + principal.ToString("0.##")
                            + " rate=" + s_LoanSettings.InterestPercent.ToString("0.##")
                            + " term=" + s_LoanSettings.TermDays
                            + " day=" + metrics.DayIndex);
                        // 聚合口径：本金记为银行的贷出资产（TotalLent），不直接扣玩家现金。
                        // 钱包累加器按既有约定只承载付出/回收（非负），扣负会污染交割与税费用例。
                        // 回收（拍卖所得）才进玩家钱包，玩家既不凭空赚也不凭空亏。
                        s_Revision += 1;
                    }
                }

                // ② 分期扣款（契约 §二十三 v3.2）：每 30 日一期，先息后本。
                AdvanceInstallments(metrics);
                UpdateAccruedInterest(metrics);

                // ③ 每日计息（利息归玩家 ⇒ 记入应收）
                // ③ 契约 §二十三 v3.2：利息改为**每期一次性计提**（在 AdvanceInstallments 内），
                //    不再逐日累加 —— 否则先息后本时"利息永远还不完、本金不动" ✗


                if (s_LoanDueDay < 0)
                {
                    return;
                }

                // ③ 逾期 ⇒ 违约金（只计一次）
                if (!s_LoanPenaltyCharged && CitizenLoanRules.IsOverdue(metrics.DayIndex, s_LoanDueDay))
                {
                    s_LoanPenaltyCharged = true;
                    s_LoanPortfolio.PenaltyReceivable +=
                        CitizenLoanRules.Penalty(s_LoanPortfolio.PrincipalOutstanding, s_LoanSettings);
                    s_LoanPortfolio.OverdueCount = s_LoanPortfolio.BorrowerCount;
                    s_Revision += 1;
                }

                // ④ 宽限结束 ⇒ 可拍卖 ⇒ 造待处置项（聚合切成若干"市民"）
                if (CitizenLoanRules.IsAuctionable(metrics.DayIndex, s_LoanDueDay, s_LoanSettings)
                    && s_PendingDisposals.Count == 0
                    && s_LoanPortfolio.PrincipalOutstanding > 0.01d)
                {
                    BuildPendingDisposals(metrics.DayIndex);

                    // ⑤ 自动处置模式（默认）⇒ 立刻拍卖；需批准模式 ⇒ 等玩家点按钮 ✓
                    if (!s_LoanSettings.RequireApproval)
                    {
                        AuctionAllPending();
                    }
                }

                // ⑥ 逾期超期 ⇒ **强制核销**（方案 A）。
                //    违约拍卖只回收"市民持股"那一部分，**未清偿部分按设计仍留在应收里**
                //    ⇒ 这类坏账永远收不回、`s_LoanDueDay` 永不归位 ⇒ 该城市再也不放贷 ✗。
                //    逾期 ≥ `Setting.LoanWriteOffDays`（默认 90；0 = 关闭）⇒ 一次性核销并结清本轮周期 ✓。
                WriteOffOverdueLoan(metrics);
            }
        }

        /// <summary>
        /// 核销台账里用的"市民标识"：聚合口径下违约市民是一个整体，
        /// 与 <see cref="BuildPendingDisposals"/> 的 `all-defaulters` 同源语义（一条覆盖全体）。
        /// </summary>
        public const string kBadDebtWriteOffCitizenId = "bad-debt-write-off";

        /// <summary>
        /// **坏账核销**（方案 A，每 tick 在 <see cref="SettleCitizenLoans"/> 的末尾检查一次）。
        ///
        /// 触发条件（纯函数 <see cref="CitizenLoanRules.IsWriteOffEligible"/>）：
        ///   逾期天数 = 当前日 − `s_LoanDueDay` **≥** <see cref="CitizenLoanSettings.WriteOffDays"/>
        ///   （默认 90；**0 = 关闭核销**，行为与本轮之前完全一致）。
        ///
        /// 一次核销做六件事：
        ///   ① 未清偿本金 + 应收利息 + 应收违约金 ⇒ 全额计入 <see cref="CitizenLoanPortfolio.BadDebt"/>，
        ///      三项应收归零（**只做账面归类，绝不凭空补钱** ✓，与拍卖坏账同一守恒口径）；
        ///   ② 待处置队列清空 + 逐笔明细清空（主张已消灭 ⇒ 不许再按旧主张"回收"一次，
        ///      也保持"Σ 明细未偿 == 聚合未偿"这条守恒约束 ✓）；
        ///   ③ 分期状态归位（与"本息还清"路径一致，否则下一笔贷款会继承死贷款的还款日 ✗）；
        ///   ④ 写一条审计记录到既有环形缓冲 `s_AuctionRecords`（字段完全吻合：主张 / 回收 = 0 / 核销额，
        ///      且它**已随存档往返**，不会加快照键 ✓）；
        ///   ⑤ `s_Revision += 1`；
        ///   ⑥ 调用 <see cref="CompleteLoanCycleIfSettled"/> ⇒ `DueDay = -1`、`NextIssueDay = 结清日 + 冷却期`
        ///      ⇒ 冷却结束后能产生新申请 / 放新贷 ✓。
        ///
        /// **幂等**：核销后应收归零且 `DueDay` 被归位 -1 ⇒ 下一次 <see cref="CitizenLoanRules.IsWriteOffEligible"/>
        /// 直接 false（主防线）；`writtenOff &lt;= 0.01` 的早退是第二条防线 ✓。
        /// </summary>
        private static void WriteOffOverdueLoan(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            if (!CitizenLoanRules.IsWriteOffEligible(metrics.DayIndex, s_LoanDueDay, s_LoanSettings))
            {
                return;
            }

            double principal = s_LoanPortfolio.PrincipalOutstanding > 0d ? s_LoanPortfolio.PrincipalOutstanding : 0d;
            double interest = s_LoanPortfolio.InterestReceivable > 0d ? s_LoanPortfolio.InterestReceivable : 0d;
            double penalty = s_LoanPortfolio.PenaltyReceivable > 0d ? s_LoanPortfolio.PenaltyReceivable : 0d;
            double writtenOff = principal + interest + penalty;
            if (writtenOff <= 0.01d)
            {
                // 第二条幂等防线：应收已经清零（本 tick 刚被拍卖/还清）⇒ 不重复记账。
                return;
            }

            int overdueDays = Math.Max(0, metrics.DayIndex - s_LoanDueDay);

            // ① 一次性核销（账面归类，不凭空补钱）。
            //    与 ApplyDisposal 同一口径：主张进 TotalClaimed，回收 0、全额进 BadDebt，
            //    从而"每一笔主张都满足 recovered + writeOff == claimed"这条守恒恒等式继续成立 ✓
            s_LoanPortfolio.TotalClaimed += writtenOff;
            s_LoanPortfolio.BadDebt += writtenOff;
            s_LoanPortfolio.PrincipalOutstanding = 0d;
            s_LoanPortfolio.InterestReceivable = 0d;
            s_LoanPortfolio.PenaltyReceivable = 0d;
            s_LoanPortfolio.OverdueCount = 0;

            // ② 主张已消灭：待处置队列必须一起清空，否则之后一次拍卖会按**旧主张**再"回收/记坏账"，
            //    导致 BadDebt 重复增长（破坏幂等断言 ✗）。
            s_PendingDisposals.Clear();
            // 逐笔明细只是聚合的按占比分解 ⇒ 聚合清零后所有明细份额都是 0，按既有"结清即移除"约定清空。
            s_LoanBook.Clear();
            // v3.22：明细清空 ⇒ 借款人数（未结清笔数）必须同步归零。
            s_LoanPortfolio.BorrowerCount = 0;

            // ③ 分期状态归位（与 AdvanceInstallments 的"本息还清"分支完全一致）。
            s_LoanNextInstallmentDay = -1;
            s_LoanInstallmentIndex = 0;
            s_LoanInstallmentTotal = 1;
            s_LoanInstallmentStartDay = -1;
            s_LoanOverduePenaltyCharged = false;

            // ④ 审计记录：复用拍卖台账（主张 / 回收 / 核销额三个字段口径一致，且已进存档）。
            AuctionRecord record = new AuctionRecord();
            record.DayIndex = metrics.DayIndex;
            record.CitizenId = kBadDebtWriteOffCitizenId;
            record.Claimed = writtenOff;
            record.Recovered = 0d;
            record.WriteOff = writtenOff;
            s_AuctionRecords.Add(record);
            while (s_AuctionRecords.Count > 30)
            {
                s_AuctionRecords.RemoveAt(0);
            }

            // ⑤ 版本号。
            s_Revision += 1;

            ModDiagnostics.Info("坏账核销: 未清偿 $" + principal.ToString("0.##")
                + " 利息 $" + interest.ToString("0.##")
                + " 违约金 $" + penalty.ToString("0.##")
                + "（逾期 " + overdueDays + " 天）");

            // ⑥ 本息归零 ⇒ 本轮贷款**结清**：DueDay 归位 -1、NextIssueDay = 结清日 + 冷却期。
            CompleteLoanCycleIfSettled(metrics.DayIndex, "bad-debt-write-off");
        }

        /// <summary>
        /// 造一条**覆盖全体违约市民**的待处置项（契约 §二十三 v3.1）。
        ///
        /// 不再把欠款切成 5 份（`citizen-1..5`）✗ —— 那会让拍卖只覆盖 5 个槽位。
        /// 聚合口径下"违约市民"是一个整体：一条处置项 = **全体**欠款本息 + 违约金，
        /// 可拍卖市值取自**市民持股总池**的合计市值，拍卖时按比例扣减 ⇒ 所有违约市民共同参与 ✓。
        /// </summary>
        private static void BuildPendingDisposals(int dayIndex)
        {
            s_PendingDisposals.Clear();
            double principal = s_LoanPortfolio.PrincipalOutstanding;
            double interest = s_LoanPortfolio.InterestReceivable;
            double penalty = s_LoanPortfolio.PenaltyReceivable;

            PendingDisposal disposal = new PendingDisposal();
            disposal.CitizenId = "all-defaulters";
            disposal.OwedPrincipal = principal;
            disposal.OwedInterest = interest;
            disposal.OwedPenalty = penalty;
            // 可拍卖市值 = 市民持股总池的合计市值（全体市民共同参与，不是抽样 5 人）。
            disposal.AuctionableHoldingsValue = CitizenPoolMarketValue();
            disposal.OverdueDays = Math.Max(0, dayIndex - s_LoanDueDay);
            s_PendingDisposals.Add(disposal);
        }

        /// <summary>市民持股总池的合计市值（全体市民可被拍卖的持仓上限）。</summary>
        private static double CitizenPoolMarketValue()
        {
            double total = 0d;
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset == null || asset.Price <= 0d || asset.CitizenHoldingQuantity <= 0d)
                {
                    continue;
                }

                total += asset.Price * asset.CitizenHoldingQuantity;
            }

            return total;
        }

        // =====================================================================
        // 收购 / 并购（契约 §二十四 v3.2）—— 提案 + 玩家审批（绝不自动通过）
        // =====================================================================

        private static MergerSettings s_MergerSettings = new MergerSettings();
        private static List<MergerProposal> s_MergerProposals = new List<MergerProposal>();

        /// <summary>
        /// 并购套利的结算盐（每个存档一个随机 long，**绝不进快照/界面**）。
        /// 0 = 旧存档还没生成，第一次结算时补上（见 EnsureArbitrationSecret）。
        /// </summary>
        private static long s_ArbitrationSecret;
        private static List<MergerRecord> s_MergerRecords = new List<MergerRecord>();
        /// <summary>被驳回后的冷却：被收购方 id → 驳回日。</summary>
        private static readonly Dictionary<string, int> s_MergerCooldowns =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private static int s_MergerNextProposalDay = -1;
        private static string s_LastMergerStatus = string.Empty;
        /// <summary>已裁决并购记录的保留条数（超出丢最旧）。</summary>
        private const int kMaxMergerRecords = 30;

        /// <summary>
        /// 追加一条已裁决记录并按上限裁剪。**批准与驳回共用**：此前只有批准路径裁剪，
        /// 长时间只驳回的存档里 <see cref="s_MergerRecords"/> 会无界增长。
        /// </summary>
        private static void AppendMergerRecord(MergerRecord record)
        {
            if (record == null)
            {
                return;
            }

            s_MergerRecords.Add(record);
            while (s_MergerRecords.Count > kMaxMergerRecords)
            {
                s_MergerRecords.RemoveAt(0);
            }
        }

        /// <summary>并购设置推入（开关 / 必须批准 / 溢价区间 / 待审上限 / 冷却 / 提案间隔）。</summary>
        public static void SetMergerSettings(bool enabled, bool approvalRequired, double minPremium, double maxPremium, int maxPending, int cooldownDays, int proposeInterval)
        {
            lock (s_Lock)
            {
                s_MergerSettings.Enabled = enabled;
                s_MergerSettings.ApprovalRequired = approvalRequired;
                s_MergerSettings.MinPremiumPercent = minPremium;
                s_MergerSettings.MaxPremiumPercent = maxPremium;
                s_MergerSettings.MaxPending = maxPending;
                s_MergerSettings.CooldownDays = cooldownDays;
                s_MergerSettings.ProposeIntervalDays = proposeInterval;
                s_MergerSettings.Normalize();
            }
        }

        public static List<MergerProposal> GetMergerProposals()
        {
            lock (s_Lock)
            {
                return new List<MergerProposal>(s_MergerProposals);
            }
        }

        public static List<MergerRecord> MergerRecords()
        {
            lock (s_Lock)
            {
                return new List<MergerRecord>(s_MergerRecords);
            }
        }

        public static int MergerPendingCount
        {
            get { lock (s_Lock) { return s_MergerProposals.Count; } }
        }

        public static bool MergerApprovalRequired
        {
            get { lock (s_Lock) { return s_MergerSettings.ApprovalRequired; } }
        }

        public static string LastMergerStatus
        {
            get { lock (s_Lock) { return s_LastMergerStatus; } }
        }

        /// <summary>
        /// **批准**一笔并购（契约 §二十四 v3.2）：保留收购方、被收购方退市、更名新集团、
        /// 持仓按 `ExchangeRatio` 换算（守恒 ✓）、股本与市值重算。
        /// </summary>
        public static string ApproveMerger(string proposalId)
        {
            lock (s_Lock)
            {
                if (!s_MergerSettings.Enabled)
                {
                    s_LastMergerStatus = MergerStatus.Disabled;
                    return MergerStatus.Disabled;
                }

                int index = FindProposalIndex(proposalId);
                if (index < 0)
                {
                    s_LastMergerStatus = MergerStatus.NotFound;
                    return MergerStatus.NotFound;
                }

                MergerProposal proposal = s_MergerProposals[index];
                s_MergerProposals.RemoveAt(index);

                MarketAsset acquirer = FindAsset(proposal.AcquirerId);
                MarketAsset target = FindAsset(proposal.TargetId);
                if (acquirer == null || target == null)
                {
                    s_LastMergerStatus = MergerStatus.NotFound;
                    return MergerStatus.NotFound;
                }

                // 换股：被收购方的市民持仓按比例转成收购方持仓（价值守恒）
                //
                // ⚠️ **先按"批准时刻"的市值重算换股口径**（契约 §二十四 v3.4，本轮修复）。
                // 事故（探针 tests\_repro_merger_stale）：提案里存的是**提案当日**的两个市值，
                // 而提案可以无限期挂着。探针实测：day0 生成提案、挂 90 天后批准，
                // 收购方市值已从 617.3M 变成 587.1M（×0.951），换股比与合并市值仍按 90 天前的
                // 数字算 ⇒ 批准瞬间收购方价格**凭空跳 +5.15%**，且新增股本按旧比例发行。
                // 用当前价重算后：同一批股本下 `MergedCap / newShares` 恰好等于批准前的价格
                // （股本相同时数学上恒等），价格不再跳变，换股也按现价成交。
                double currentAcquirerCap = acquirer.Price * acquirer.Shares;
                double currentTargetCap = target.Price * target.Shares;
                if (currentAcquirerCap > 0.0001d && currentTargetCap > 0.0001d)
                {
                    proposal.AcquirerMarketCap = currentAcquirerCap;
                    proposal.TargetMarketCap = currentTargetCap;
                }

                double ratio = proposal.ExchangeRatio;
                double targetInstitutions = s_Market.InstitutionHeldShares(target.Id);
                double convertedInstitutions = s_Market.ConvertInstitutionHolding(target.Id, acquirer.Id, ratio);
                double convertedCitizens = MergerRules.ConvertHolding(
                    Math.Max(0d, target.CitizenHoldingQuantity - targetInstitutions), ratio);
                double targetHolding = target.CitizenHoldingQuantity;

                // 契约 §三十：市民持股是**四个同源字段**（数量 / 份额 / 市值 / 上期值）。
                // 只写 CitizenHoldingQuantity 会被下一拍**整段抹掉**：MarketEngine 每拍用
                // `CitizenHoldingQuantity = CitizenHoldingValue / Price` 反推，再
                // `CitizenHeldShares = CitizenHoldingQuantity` ⇒ 换股结果立刻回退到换股前的市值。
                // 因此四个字段一起改（与"回购注销"同一口径，见 ApplyCapitalAction）。
                // 市值要等下面按合并市值重算价格之后再算（见 `acquirer.Price = ...` 之后那段）。
                double acquirerCitizenShares =
                    (acquirer.CitizenHeldShares > 0d ? acquirer.CitizenHeldShares : 0d)
                    + convertedCitizens + convertedInstitutions;
                acquirer.CitizenHeldShares = acquirerCitizenShares;
                acquirer.CitizenHoldingQuantity = acquirerCitizenShares;
                acquirer.CitizenHeldSharesPrev = acquirerCitizenShares;

                // 被收购方的市民持股随退市一起归零（含冻结三桶，否则"持仓 − 冻结"会变成负数）。
                target.CitizenHeldShares = 0d;
                target.CitizenHeldSharesPrev = 0d;
                target.CitizenHoldingQuantity = 0d;
                target.CitizenHoldingValue = 0d;
                ClampCitizenFrozenToHeldLocked(target);

                // 更名 + 被收购方退市 + 股本/市值重算
                acquirer.DisplayNameZh = proposal.NewGroupName;
                string targetCompanyId = FindListedCompanyId(proposal.TargetId);
                if (!string.IsNullOrEmpty(targetCompanyId))
                {
                    s_ListedCompanies.Remove(targetCompanyId);
                }

                acquirer.Shares += target.Shares * ratio;
                target.Shares = 0d;
                // 契约 §二十四 v3.2：退市必须是**持久**的。只把 Shares 置 0 不够 ——
                // MarketEngine.EnsureShares 把 `Shares <= 0` 当成"旧存档缺字段"，
                // 每个 tick 都会按深度反推把股本重建回来（探针：批准后下一 tick 股本 0 → 9,600,000），
                // 于是"退市"失效、同一标的被反复收购，且收购方股本被永久叠加。
                target.Delisted = true;
                // 契约 §二十四 v3.5：**合并完成瞬间**成交量就归零。
                // 只靠下一拍 ApplyCityTick 清零的话，玩家批准后立刻打开面板仍会看到
                // 一个非零成交量（"它刚还在成交"），与"已退市"的观感冲突。
                target.Volume = 0d;
                target.ImpactOffset = 0d;
                acquirer.Price = acquirer.Shares > 0.0001d
                    ? MergerRules.MergedMarketCap(
                        proposal.AcquirerMarketCap, proposal.TargetMarketCap, proposal.PremiumPercent) / acquirer.Shares
                    : acquirer.Price;

                // 托底基金持有的是真实股份：被收购方退市前必须同步换股，
                // 否则它的持仓会变成一张永远卖不掉的废纸（玩家持仓刻意保留原通道，不在此列）。
                ConvertBackstopFundForMergerLocked(target, acquirer, ratio);

                // 换股的最后一步：按**合并后的新价**给收购方的市民持仓计值，
                // 让"数量 / 份额 / 市值 / 上期值"四个字段继续指向同一笔持仓。
                acquirer.CitizenHoldingValue = acquirer.CitizenHeldShares
                    * (acquirer.Price > 0d ? acquirer.Price : 0d);

                MergerRecord record = new MergerRecord();
                record.DayIndex = s_Market.DayIndex;
                record.AcquirerId = proposal.AcquirerId;
                record.TargetId = proposal.TargetId;
                record.NewGroupName = proposal.NewGroupName;
                record.Approved = true;
                AppendMergerRecord(record);

                s_LastMergerStatus = MergerStatus.Ok;
                s_Revision += 1;
                ModDiagnostics.Info("Merger approved: " + proposal.TargetName + " -> " + proposal.NewGroupName
                    + " ratio=" + ratio.ToString("0.####") + " premium=" + proposal.PremiumPercent.ToString("0.##") + "%");
                return MergerStatus.Ok;
            }
        }

        /// <summary>**驳回**一笔并购（契约 §二十四 v3.2）：作废 + 对被收购方设冷却期。</summary>
        public static string RejectMerger(string proposalId)
        {
            lock (s_Lock)
            {
                if (!s_MergerSettings.Enabled)
                {
                    s_LastMergerStatus = MergerStatus.Disabled;
                    return MergerStatus.Disabled;
                }

                int index = FindProposalIndex(proposalId);
                if (index < 0)
                {
                    s_LastMergerStatus = MergerStatus.NotFound;
                    return MergerStatus.NotFound;
                }

                MergerProposal proposal = s_MergerProposals[index];
                s_MergerProposals.RemoveAt(index);
                s_MergerCooldowns[proposal.TargetId] = s_Market.DayIndex;

                MergerRecord record = new MergerRecord();
                record.DayIndex = s_Market.DayIndex;
                record.AcquirerId = proposal.AcquirerId;
                record.TargetId = proposal.TargetId;
                record.NewGroupName = proposal.NewGroupName;
                record.Approved = false;
                AppendMergerRecord(record);

                s_LastMergerStatus = MergerStatus.Ok;
                s_Revision += 1;
                return MergerStatus.Ok;
            }
        }

        /// <summary>**一键审批**：只批准当前待审的全部提案（契约 §二十四 v3.2）。</summary>
        public static string ApproveAllMergers()
        {
            lock (s_Lock)
            {
                if (!s_MergerSettings.Enabled)
                {
                    s_LastMergerStatus = MergerStatus.Disabled;
                    return MergerStatus.Disabled;
                }

                if (s_MergerProposals.Count == 0)
                {
                    s_LastMergerStatus = MergerStatus.NonePending;
                    return MergerStatus.NonePending;
                }

                List<string> ids = new List<string>();
                for (int i = 0; i < s_MergerProposals.Count; i++)
                {
                    ids.Add(s_MergerProposals[i].ProposalId);
                }

                // Contract 24 v3.13: batch approval bumps the revision exactly ONCE.
                int revisionBefore = s_Revision;
                for (int i = 0; i < ids.Count; i++)
                {
                    ApproveMerger(ids[i]);
                }

                s_Revision = revisionBefore + 1;

                s_LastMergerStatus = MergerStatus.Ok;
                return MergerStatus.Ok;
            }
        }

        /// <summary>
        /// **每 tick** 推进并购（契约 §二十四 v3.2）：只**生成提案**，
        /// **绝不自动通过** ✓（`ApprovalRequired` 默认 true；即使关掉也只生成，仍需玩家点按钮）。
        /// </summary>
        private static void SettleMergers(CityMetrics metrics)
        {
            if (metrics == null || !s_MergerSettings.Enabled)
            {
                return;
            }

            lock (s_Lock)
            {
                int day = metrics.DayIndex;
                if (s_MergerNextProposalDay >= 0 && day < s_MergerNextProposalDay)
                {
                    return;
                }

                if (!MergerRules.IsProposalDay(day, s_MergerSettings))
                {
                    return;
                }

                s_MergerNextProposalDay = day + s_MergerSettings.ProposeIntervalDays;

                List<MarketAsset> candidates = MergerCandidates();
                if (!MergerRules.CanPropose(candidates.Count, s_MergerSettings)
                    || !MergerRules.HasRoom(s_MergerProposals.Count, s_MergerSettings))
                {
                    return;
                }

                // 收购方 = 候选池里市值最大者，被收购方 = 市值最小者（且不在冷却期）
                MarketAsset acquirer = null;
                MarketAsset target = null;
                double bestCap = -1d;
                double worstCap = double.MaxValue;
                for (int i = 0; i < candidates.Count; i++)
                {
                    MarketAsset asset = candidates[i];
                    if (asset == null)
                    {
                        continue;
                    }

                    double cap = asset.Price * asset.Shares;
                    if (cap > bestCap)
                    {
                        bestCap = cap;
                        acquirer = asset;
                    }
                }

                for (int i = 0; i < candidates.Count; i++)
                {
                    MarketAsset asset = candidates[i];
                    if (asset == null || asset == acquirer)
                    {
                        continue;
                    }

                    int lastRejected;
                    if (s_MergerCooldowns.TryGetValue(asset.Id, out lastRejected)
                        && !MergerRules.CooldownElapsed(day, lastRejected, s_MergerSettings))
                    {
                        continue;
                    }

                    // 契约 §二十四 v3.3（**本轮修复**）：同一被收购方**不得同时挂多条待审提案**。
                    // 事故（探针复现，tests\_repro_merger）：待审上限 MaxPending=2 + 每天提案时，
                    // day0 与 day1 会对**同一个**最小市值标的各生成一条提案；玩家驳回其中一条后，
                    // 另一条（驳回前就已存在）仍在队列里 ⇒ 「驳回即冷却」看起来像失效 ✗。
                    // 冷却本身是生效的（探针里驳回后新提案只出现 CRYPTO），坏的是"同目标重复待审"
                    // 这个语义模糊点：既占满待审上限，也让"驳回后不得再现"无法判定。
                    if (HasPendingProposalFor(asset.Id))
                    {
                        continue;
                    }

                    double cap = asset.Price * asset.Shares;
                    if (cap < worstCap)
                    {
                        worstCap = cap;
                        target = asset;
                    }
                }

                if (acquirer == null || target == null)
                {
                    return;
                }

                MergerProposal proposal = new MergerProposal();
                proposal.ProposalId = "merger-" + day.ToString() + "-" + target.Id;
                proposal.AcquirerId = acquirer.Id;
                proposal.AcquirerName = string.IsNullOrEmpty(acquirer.DisplayNameZh) ? acquirer.Symbol : acquirer.DisplayNameZh;
                proposal.TargetId = target.Id;
                proposal.TargetName = string.IsNullOrEmpty(target.DisplayNameZh) ? target.Symbol : target.DisplayNameZh;
                proposal.PremiumPercent = MergerRules.PremiumPercent(StableHash(target.Id) + day, s_MergerSettings);
                proposal.NewGroupName = MergerRules.NewGroupName(proposal.AcquirerName);
                proposal.ProposedDay = day;
                proposal.AcquirerMarketCap = acquirer.Price * acquirer.Shares;
                proposal.TargetMarketCap = target.Price * target.Shares;
                s_MergerProposals.Add(proposal);
                s_Revision += 1;
                ModDiagnostics.Info("Merger proposal: " + proposal.AcquirerName + " -> " + proposal.TargetName
                    + " premium=" + proposal.PremiumPercent.ToString("0.##") + "% newName=" + proposal.NewGroupName);
            }
        }

        /// <summary>
        /// 该标的**是否已有一条待审并购提案**（契约 §二十四 v3.3）。
        ///
        /// 用于 `SettleMergers` 去重：同一被收购方不允许同时挂多条待审提案 ✗ ——
        /// 否则「驳回后 CooldownDays 内不得对同一被收购方再提案」这条语义无法判定
        /// （驳回一条后，另一条**驳回前就存在**的提案仍留在队列里，看上去像冷却失效）。
        /// 探针复现：MaxPending=2 + 每天提案 ⇒ day0/day1 都对最小市值标的各挂一条。
        /// </summary>
        private static bool HasPendingProposalFor(string assetId)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return false;
            }

            for (int i = 0; i < s_MergerProposals.Count; i++)
            {
                MergerProposal pending = s_MergerProposals[i];
                if (pending != null && string.Equals(pending.TargetId, assetId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 并购候选池（契约 §二十四 v3.2）。
        ///
        /// **正式口径**：本地上市公司（<see cref="s_ListedCompanies"/>）≥ 2 家时，只在这些公司里选。
        /// **回落口径**：本地上市公司不足 2 家（主模组单独安装时恒为 0）⇒ 回落到**全市场可交易股票**
        /// （<see cref="AssetKind.Stock"/> 且股本 &gt; 0）。不回落的话并购永远不会发生，
        /// 玩家看到的就是"一条申请都没有"（探针实测：0 家公司 × 56 天 ⇒ 0 条提案）。
        ///
        /// 期货不是公司，永远不进候选池；股本 ≤ 0（已被并购退市的空壳）也不进。
        /// </summary>
        private static List<MarketAsset> MergerCandidates()
        {
            List<MarketAsset> pool = new List<MarketAsset>();
            if (s_ListedCompanies.Count >= MergerRules.kMinCompanies)
            {
                foreach (KeyValuePair<string, string> pair in s_ListedCompanies)
                {
                    MarketAsset asset = FindAsset(pair.Value);
                    if (asset != null && MergerRules.IsMergerCandidate(asset.Kind, asset.Shares))
                    {
                        pool.Add(asset);
                    }
                }
            }

            if (pool.Count >= MergerRules.kMinCompanies)
            {
                return pool;
            }

            pool.Clear();
            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset != null && MergerRules.IsMergerCandidate(asset.Kind, asset.Shares))
                {
                    pool.Add(asset);
                }
            }

            return pool;
        }

        private static int FindProposalIndex(string proposalId)
        {
            if (string.IsNullOrEmpty(proposalId))
            {
                return -1;
            }

            for (int i = 0; i < s_MergerProposals.Count; i++)
            {
                if (s_MergerProposals[i] != null && s_MergerProposals[i].ProposalId == proposalId)
                {
                    return i;
                }
            }

            return -1;
        }

        private static MarketAsset FindAsset(string assetId)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return null;
            }

            for (int i = 0; i < s_Market.Assets.Count; i++)
            {
                MarketAsset asset = s_Market.Assets[i];
                if (asset != null && asset.Id == assetId)
                {
                    return asset;
                }
            }

            return null;
        }

        private static string FindListedCompanyId(string assetId)
        {
            foreach (KeyValuePair<string, string> pair in s_ListedCompanies)
            {
                if (pair.Value == assetId)
                {
                    return pair.Key;
                }
            }

            return null;
        }

        /// <summary>
        /// 分期扣款（契约 §二十三 v3.2）：每 30 游戏日一期，先息后本。
        /// 可付额口径（选项 A）：Treasury > 0 视为足额，否则未足额；未足额且首次才计一次违约金。
        /// </summary>
        private static void AdvanceInstallments(CityMetrics metrics)
        {
            if (metrics == null || s_LoanPortfolio.PrincipalOutstanding <= 0.01d)
            {
                return;
            }

            if (s_LoanNextInstallmentDay < 0)
            {
                s_LoanInstallmentTotal = CitizenLoanRules.InstallmentCount(s_LoanSettings.TermDays);
                s_LoanInstallmentIndex = 0;
                s_LoanNextInstallmentDay = metrics.DayIndex + CitizenLoanRules.kDaysPerInstallment;
                s_LoanInstallmentStartDay = metrics.DayIndex;
                s_LoanOverduePenaltyCharged = false;
                return;
            }

            if (metrics.DayIndex < s_LoanNextInstallmentDay)
            {
                if (s_LastInstallmentProbeDay != metrics.DayIndex)
                {
                    s_LastInstallmentProbeDay = metrics.DayIndex;
                }

                return;
            }

            // （A011 二轮硬修）贷款到期后分期立即停：到期未还即违约，交给违约处置链
            // （逾期罚金 / 宽限 / 拍卖 / 核销），不再「每期慢慢洗掉违约本金」。
            // 此前到期后分期照跑：每 30 天先息后本地把违约本金一点一点扣光——
            // 违约贷款被自动洗白，等玩家批准拍卖时 TotalOwed 主张已大幅缩水甚至归零；
            // 且与 H4（结清清待处置队列）叠加时队列生灭周期随机，下游断言被迫依赖
            // 双花残留旧主张才能通过。口径与 IsOverdue 一致：到期日当天分期仍有效。
            if (s_LoanDueDay >= 0 && CitizenLoanRules.IsOverdue(metrics.DayIndex, s_LoanDueDay))
            {
                return;
            }

            int remainingPeriods = s_LoanInstallmentTotal - s_LoanInstallmentIndex;
            if (remainingPeriods < 1)
            {
                remainingPeriods = 1;
            }

            double principalShare = s_LoanPortfolio.PrincipalOutstanding / remainingPeriods;
            double periodInterest = CitizenLoanRules.Interest(
                s_LoanPortfolio.PrincipalOutstanding, s_LoanSettings.InterestPercent,
                CitizenLoanRules.kDaysPerInstallment);
            double due = principalShare + periodInterest;

            // 本期利息一次性计提（取代逐日计息）
            // Interest is accrued daily by UpdateAccruedInterest; at day 30 it equals periodInterest.

            // Contract 23 v3.8 fix: use the metrics passed into this call, not the static cache --
            // in domain tests s_Metrics is never assigned, so canPay was always false and no
            // principal was ever repaid.
            bool canPay = metrics != null && metrics.Treasury > 0L;
            double payable = canPay ? due : 0d;

            double principal = s_LoanPortfolio.PrincipalOutstanding;
            double interest = s_LoanPortfolio.InterestReceivable;
            double interestBeforePayment = interest;
            CitizenLoanRules.ApplyPayment(payable, ref principal, ref interest);
            s_LoanPortfolio.InterestPaid += Math.Max(0d, interestBeforePayment - interest);
            s_LoanPortfolio.PrincipalOutstanding = principal < 0d ? 0d : principal;
            s_LoanPortfolio.InterestReceivable = interest < 0d ? 0d : interest;

            if (payable < due - 0.01d)
            {
                s_LoanPortfolio.OverdueCount += 1;
                if (!s_LoanOverduePenaltyCharged)
                {
                    s_LoanPortfolio.PenaltyReceivable += CitizenLoanRules.OverduePenalty(due);
                    s_LoanOverduePenaltyCharged = true;
                }
            }

            SyncLoanBookAfterInstallment();

            s_LoanInstallmentIndex += 1;
            s_LoanNextInstallmentDay = metrics.DayIndex + CitizenLoanRules.kDaysPerInstallment;
            s_LoanInstallmentStartDay = metrics.DayIndex;
            s_Revision += 1;

            if (s_LoanPortfolio.PrincipalOutstanding <= 0.01d)
            {
                s_LoanNextInstallmentDay = -1;
                s_LoanInstallmentIndex = 0;
                s_LoanInstallmentTotal = 1;
                s_LoanInstallmentStartDay = -1;
                s_LoanPortfolio.InterestReceivable = 0d;
                s_LoanOverduePenaltyCharged = false;
                // 契约 §二十三 v3.20（本轮修复）：**本息还清必须把本轮放贷状态归位** ——
                // 否则 s_LoanDueDay 永远停在旧到期日 ⇒ `s_LoanDueDay < 0` 再也不成立
                // ⇒「市民不来贷款 / 待审申请是空的」永久复发 ✗
                //
                // 此前这里留着 3 条 NOTE（v3.7 / v3.10 / v3.13）说"再放贷会让分期断言变红"，
                // 所以把周期重启整个关掉了 —— 代价就是贷款功能**每档存档只放一笔**。
                // 正确的解法不是"不放贷"，而是给结清加一个冷却期（kLoanCycleCooldownDays），
                // 这样"还清当天不会重复放贷"（分期断言保持绿色），冷却结束后又能恢复放贷 ✓。
                CompleteLoanCycleIfSettled(metrics.DayIndex, "installments-repaid");
            }
        }

        private static DirectorSeatStateData CopyDirectorSeats(DirectorSeatStateData source)
        {
            DirectorSeatStateData copy = new DirectorSeatStateData();
            if (source == null)
            {
                return copy;
            }

            source.EnsureInitialized();
            for (int i = 0; i < source.Assets.Count; i++)
            {
                DirectorSeatAsset item = source.Assets[i];
                if (item == null)
                {
                    continue;
                }

                DirectorSeatAsset seat = new DirectorSeatAsset();
                seat.AssetId = item.AssetId;
                seat.Symbol = item.Symbol;
                seat.HasSeat = item.HasSeat;
                seat.SeatDay = item.SeatDay;
                seat.VetoLeft = item.VetoLeft;
                seat.VetoUsedCount = item.VetoUsedCount;
                seat.NextVetoReadyDay = item.NextVetoReadyDay;
                seat.ArmedDay = item.ArmedDay;
                seat.ArmedLabel = item.ArmedLabel;
                seat.BlockedActionId = item.BlockedActionId;
                seat.BlockedDay = item.BlockedDay;
                seat.SharesAtClaim = item.SharesAtClaim;
                seat.PercentAtClaim = item.PercentAtClaim;
                copy.Assets.Add(seat);
            }

            return copy;
        }

        private static SellPlanStateData CopySellPlans(SellPlanStateData source)
        {
            SellPlanStateData copy = new SellPlanStateData();
            if (source == null)
            {
                return copy;
            }

            source.EnsureInitialized();
            for (int i = 0; i < source.Plans.Count; i++)
            {
                SellPlan item = source.Plans[i];
                if (item == null)
                {
                    continue;
                }

                SellPlan plan = new SellPlan();
                plan.AssetId = item.AssetId;
                plan.Symbol = item.Symbol;
                plan.TargetShares = item.TargetShares;
                plan.RemainingShares = item.RemainingShares;
                plan.FilledShares = item.FilledShares;
                plan.DayCapPercent = item.DayCapPercent;
                plan.CreatedDay = item.CreatedDay;
                plan.LastFilledDay = item.LastFilledDay;
                plan.LastFilledShares = item.LastFilledShares;
                plan.LockedExcludedShares = item.LockedExcludedShares;
                plan.SkippedDays = item.SkippedDays;
                plan.Active = item.Active;
                copy.Plans.Add(plan);
            }

            return copy;
        }

        private static DipPlan CopyDipPlan(DipPlan source)
        {
            DipPlan copy = new DipPlan();
            if (source == null)
            {
                return copy;
            }

            copy.AssetId = source.AssetId;
            copy.Mode = DipRules.NormalizeMode(source.Mode);
            copy.Enabled = source.Enabled;
            copy.AmountPerCycle = source.AmountPerCycle;
            copy.Shares = source.Shares;
            copy.TotalCost = source.TotalCost;
            copy.AvgCost = source.AvgCost;
            copy.LastBuyDay = source.LastBuyDay;
            copy.SkippedCount = source.SkippedCount;
            copy.LastSkipReason = source.LastSkipReason;
            copy.LastBoughtCount = source.LastBoughtCount;
            copy.LastSpent = source.LastSpent;
            return copy;
        }

        private static BlockTradeStateData CopyBlockTrades(BlockTradeStateData source)
        {
            BlockTradeStateData copy = new BlockTradeStateData();
            if (source == null)
            {
                return copy;
            }

            source.EnsureInitialized();
            for (int i = 0; i < source.Rows.Count; i++)
            {
                BlockTradeRow item = source.Rows[i];
                if (item == null)
                {
                    continue;
                }

                BlockTradeRow row = new BlockTradeRow();
                row.AssetId = item.AssetId;
                row.Symbol = item.Symbol;
                row.OpenDay = item.OpenDay;
                row.OfferedShares = item.OfferedShares;
                row.FilledShares = item.FilledShares;
                row.DiscountPercent = item.DiscountPercent;
                row.DealPrice = item.DealPrice;
                row.LockUntilDay = item.LockUntilDay;
                row.CounterpartyInstitution = item.CounterpartyInstitution;
                copy.Rows.Add(row);
            }

            return copy;
        }

        private static ConvertibleBondBook CopyConvertibles(ConvertibleBondBook source)
        {
            ConvertibleBondBook copy = new ConvertibleBondBook();
            if (source == null)
            {
                return copy;
            }

            source.EnsureInitialized();
            for (int i = 0; i < source.Bonds.Count; i++)
            {
                ConvertibleBondAsset item = source.Bonds[i];
                if (item == null)
                {
                    continue;
                }

                ConvertibleBondAsset bond = new ConvertibleBondAsset();
                bond.AssetId = item.AssetId;
                bond.Symbol = item.Symbol;
                bond.ConversionPrice = item.ConversionPrice;
                bond.PlayerFaceValue = item.PlayerFaceValue;
                bond.CouponPercent = item.CouponPercent;
                bond.IssueDay = item.IssueDay;
                bond.MaturityDay = item.MaturityDay;
                bond.Above130Streak = item.Above130Streak;
                bond.Below70Streak = item.Below70Streak;
                bond.ForcedRedeemed = item.ForcedRedeemed;
                bond.PutBack = item.PutBack;
                copy.Bonds.Add(bond);
            }

            return copy;
        }

        public static ExchangeStateData ExportState()
        {
            lock (s_Lock)
            {
                ExchangeStateData marketState = s_Market.ExportState();
                ExchangeStateData tradingState = s_Trading.ExportState();

                ExchangeStateData state = new ExchangeStateData();
                state.Events = s_Events;
                state.ValuationRepairVersion = s_ValuationRepairVersion;
                state.SchemaVersion = kSchemaVersion;
            state.LastSettlementDay = s_LastSettlementDay;
                state.CityBond = s_Bond;
                state.SettlementPending = s_SettlementPending;
                state.SettlementRecords = s_SettlementRecords;
                state.Revision = s_Revision;
                state.TickIndex = marketState.TickIndex;
                state.DayIndex = marketState.DayIndex;
                state.LastExchangeSettledDay = s_LastSettledDay;
                state.LastFinanceInterestDay = s_FinanceInterestDay;
                // 契约 §三十七 v1.0：大盘指数的点位 / 昨收 / 基期除数 / 走势历史随存档往返。
                // 这里只做"字段搬运"：真正的读写由 MarketEngine.ExportState / ImportState 负责。
                // 少了这四行，读档后指数会回到基期 1000，第一个 tick 把"离基期的距离"报成当日涨跌幅 ✗。
                state.IndexValue = marketState.IndexValue;
                state.IndexPreviousClose = marketState.IndexPreviousClose;
                state.IndexDivisor = marketState.IndexDivisor;
                state.IndexHistory = marketState.IndexHistory;
                // 期货指数（v0.6.0「期货独立大盘指数」）：与股票指数**各自独立**的六件套。
                // 同一份存档里两套状态互不覆盖：少了这六行，读档后期货指数会回到 1000 重新起算，
                // 玩家看到的就是"关掉游戏再进来，期货指数凭空归位"✗（断言⑧）。
                state.FuturesIndexValue = marketState.FuturesIndexValue;
                state.FuturesIndexPreviousClose = marketState.FuturesIndexPreviousClose;
                state.FuturesIndexDivisor = marketState.FuturesIndexDivisor;
                state.FuturesIndexHistory = marketState.FuturesIndexHistory;
                state.FuturesIndexDailyClose = marketState.FuturesIndexDailyClose;
                state.FuturesIndexDailyCloses = marketState.FuturesIndexDailyCloses;
                // 市民 / 机构真实资金池（改造 A）：三桶现金 / 日结算游标 / 累计流水
                // 必须随存档往返（断言 A⑤）—— 现金是**存量**，丢了等于"市民存款凭空消失"，
                // 读档后买入会被立刻缩量到 0。搬运由 MarketEngine.ExportState 负责。
                state.CitizenCash = marketState.CitizenCash;
                // 股价异动监管（AbnormalMoveRules）：指数日收盘序列 / 每标的异动状态 /
                // 停牌日 / 冷却日 / 公告记录全部随存档往返（断言⑨）。
                state.AbnormalMoves = ExportAbnormalMovesLocked();
                // 上市公司增发 / 回购注销：每标的的间隔计数器（LastActionDay）/ 连续涨跌日数 /
                // 全市场冷却日 / 公告记录必须随存档往返（断言⑬）—— 丢了间隔计数器，
                // 读档后同一只股票会被立刻再触发一次（玩家看到"刚增发完又增发"）。
                state.CapitalActions = ExportCapitalActionsLocked();
                // 政策变更史（第一批 ②）：政策评估卡片的数据源，必须跟着存档走。
                state.PolicyChanges = ExportPolicyChangesLocked();
                // 分红记录（⑥）：界面上「最近分红」卡片的数据源，跟着存档走。
                state.Dividends = ExportDividendsLocked();
                // 期权持仓（新玩法）：不落盘读档后到期的期权会凭空消失。
                state.Options = ExportOptionsLocked();
                // 财报状态（新玩法）：不落盘的话读档后预告会丢、业绩会重算成另一个数。
                state.Earnings = ExportEarningsLocked();
                // 打新状态：不落盘的话读档后申购记录会丢、冻结的钱也退不回来。
                state.Ipo = ExportIpoLocked();
                state.IsPaused = s_Paused;
                state.CityName = s_CityName;
                state.StartingCapital = tradingState.StartingCapital;
                state.Cash = tradingState.Cash;
                state.MarginUsed = tradingState.MarginUsed;
                state.RealizedPnl = tradingState.RealizedPnl;
                state.TotalFees = tradingState.TotalFees;
                state.ServiceFeeIncome = tradingState.ServiceFeeIncome;
                state.CitizenServiceFees = tradingState.CitizenServiceFees;
                state.ExchangeLevel = s_Exchange.Level;
                state.InvestmentGains = s_Exchange.InvestmentGains;
                state.TotalUpkeepPaid = s_Exchange.TotalUpkeepPaid;
                state.TotalTaxBonus = s_Exchange.TotalTaxBonus;
                // 监管状态与本地上市公司一起存盘。
                state.RegulatorPriceLimitPercent = s_MarketPriceLimit * 100d;
                state.RegulatorStampDutyPercent = s_StampDutyPercent;
                state.RegulatorLeverageCap = s_LeverageCap;
                state.RegulatorCollectedTotal = tradingState.RegulatorCollectedTotal;
                // 熔断状态与停牌同口径存盘：读档后仍在熔断中。
                state.MarketHalted = s_MarketHalted;
                state.HaltReason = s_MarketHaltReason;
                state.ListedCompanies = new List<ListedCompanyStateData>();
                foreach (KeyValuePair<string, string> entry in s_ListedCompanies)
                {
                    MarketAsset listed = s_Market.FindAsset(entry.Value);
                    if (listed == null)
                    {
                        continue;
                    }

                    ListedCompanyStateData listedState = new ListedCompanyStateData();
                    listedState.CompanyId = listed.ListedCompanyId;
                    listedState.AssetId = listed.Id;
                    listedState.Symbol = listed.Symbol;
                    listedState.NameZh = listed.DisplayNameZh;
                    listedState.NameEn = listed.DisplayNameEn;
                    listedState.Price = listed.BasePrice > 0.0001d ? listed.BasePrice : listed.Price;
                    listedState.Depth = listed.Depth;
                    listedState.Volatility = listed.Volatility;
                    listedState.DayIndex = s_Market.DayIndex;
                    // 游戏公司实体绑定（玩家核查项）：Index/Version/计时器/玩家改名标记一起存，
                    // 否则读档后"连续未见"计时器归零 ⇒ 消失的公司永远拿一次新的 5 天缓刑。
                    listedState.EntityIndex = listed.ListedEntityIndex;
                    listedState.EntityVersion = listed.ListedEntityVersion;
                    listedState.LastSeenDay = listed.ListedLastSeenDay;
                    listedState.EntityName = listed.ListedEntityName;
                    listedState.Sector = listed.ListedSector;
                    listedState.PlayerRenamed = listed.ListedPlayerRenamed;
                    // 人工复牌日必须一起存：否则读档后宽限期丢失，一载入就又被自动停牌。
                    listedState.ResumedDay = listed.ListedResumedDay;
                    state.ListedCompanies.Add(listedState);
                }

                // 契约 §二十四 v3.5：**已退市**的本地挂牌标的也要单独存一条记录。
                // `ApproveMerger` 把被收购方从 s_ListedCompanies 摘掉（它不再是上市公司，
                // 因此不计入 ListedCompanyCount），而读档只按 state.ListedCompanies 重建本地标的
                // ⇒ 不存这条的话**存档往返后标的凭空消失**（探针：assets 21 → 20）。
                // 这不是无害的：玩家在它上面的持仓仍在 s_Trading.Positions 里、保证金继续被占用，
                // 但 FindAsset 找不到标的 ⇒ 持仓既不上界面也平不掉（ClosePosition → "Unknown asset"）。
                for (int i = 0; i < s_Market.Assets.Count; i++)
                {
                    MarketAsset delistedAsset = s_Market.Assets[i];
                    if (delistedAsset == null || !delistedAsset.Delisted || !delistedAsset.IsLocalListing
                        || string.IsNullOrEmpty(delistedAsset.ListedCompanyId))
                    {
                        continue;
                    }

                    ListedCompanyStateData delistedState = new ListedCompanyStateData();
                    delistedState.CompanyId = delistedAsset.ListedCompanyId;
                    delistedState.AssetId = delistedAsset.Id;
                    delistedState.Symbol = delistedAsset.Symbol;
                    delistedState.NameZh = delistedAsset.DisplayNameZh;
                    delistedState.NameEn = delistedAsset.DisplayNameEn;
                    delistedState.Price = delistedAsset.BasePrice > 0.0001d
                        ? delistedAsset.BasePrice
                        : delistedAsset.Price;
                    delistedState.Depth = delistedAsset.Depth;
                    delistedState.Volatility = delistedAsset.Volatility;
                    delistedState.DayIndex = s_Market.DayIndex;
                    // 已退市的挂牌记录同样保留实体绑定：玩家可能还要按它追溯"这是哪家公司"。
                    delistedState.EntityIndex = delistedAsset.ListedEntityIndex;
                    delistedState.EntityVersion = delistedAsset.ListedEntityVersion;
                    delistedState.LastSeenDay = delistedAsset.ListedLastSeenDay;
                    delistedState.EntityName = delistedAsset.ListedEntityName;
                    delistedState.Sector = delistedAsset.ListedSector;
                    delistedState.PlayerRenamed = delistedAsset.ListedPlayerRenamed;
                    delistedState.ResumedDay = delistedAsset.ListedResumedDay;
                    delistedState.Delisted = true;
                    state.ListedCompanies.Add(delistedState);
                }

                state.Assets = marketState.Assets;
                // 涨跌停封单（SEALED-ORDER-DESIGN.md §二）：把每个标的的封单队列写进它自己的
                // AssetStateData（纯新增字段，schema 不升、null 安全）。
                ExportSealedState(state);
                state.Positions = tradingState.Positions;
                state.Fills = tradingState.Fills;
                state.DirectorSeats = CopyDirectorSeats(s_DirectorSeats);
                state.SellPlans = CopySellPlans(s_SellPlans);
                state.Dip = CopyDipPlan(s_DipPlan);
                state.BlockTrades = CopyBlockTrades(s_BlockTrades);
                state.Convertibles = CopyConvertibles(s_Convertibles);
                // 基金经理（轻量版）：只持现金的模拟基金，旧档缺失 ⇒ 空列表。
                state.Funds = ExportFundsLocked();
                // 城市托底基金：额度 / 现金 / 计划参数 / 真实持仓全部进存档；
                // 旧档缺失 ⇒ 读档按默认 1 万亿、未启用、空仓初始化。
                state.Backstop = ExportBackstopLocked(s_Market.DayIndex);
                // 契约 §十八 v2.14 / §二十三 v3.19（schema 3）：市银行与市民贷款状态进存档。
                // 此前这两块**完全没存**：重启游戏后存款 / 借款 / 授信 / 累计利息 / 待审队列 /
                // 已放贷款明细 / 到期日 / 待处置 / 拍卖记录全部归零（玩家实测）。
                state.Bank = ExportBankState();
                // 拆账：交易所账户（Reserve / 累计转入 / 累计赎回）进存档。
                // 旧档没有这块 ⇒ ImportState 按 0 处理，行为与改动前完全一致。
                state.ExchangeAccount = ExportExchangeAccountState();
                state.CitizenLoans = ExportCitizenLoanState();
                // 契约 §二十四 v3.2：并购（待审 / 记录 / 冷却 / 排期）进存档。
                // 此前没存 ⇒ 重启后申请与已裁决记录全部消失（玩家实测"申请凭空没了"）。
                state.Merger = ExportMergerState();
            state.ArbitrationSecret = s_ArbitrationSecret;
                // 集合竞价 / 隔夜挂单（设计 §六 ⑬）：未成交的挂单必须跨存档保留。
                state.Auction = ExportAuctionState();
                // 风险警示与退市：执行日志进存档（状态 / 整理期进度在 AssetStateData 里，
                // 由 s_Market 的行情导出负责，见 MarketEngine 的 assetState.RiskState）。
                ExportRiskActions(state);
                return state;
            }
        }

        /// <summary>
        /// 市银行状态导出（深拷贝：导出对象与运行态**不共享引用**）。
        /// 见 <see cref="BankStateData"/>：这块以前根本没进存档。
        /// </summary>
        private static BankStateData ExportBankState()
        {
            BankStateData bank = new BankStateData();
            bank.Settings.Enabled = s_BankSettings.Enabled;
            bank.Settings.DepositRateBasePercent = s_BankSettings.DepositRateBasePercent;
            bank.Settings.LoanRateBasePercent = s_BankSettings.LoanRateBasePercent;
            bank.Settings.CreditSpreadPercent = s_BankSettings.CreditSpreadPercent;
            bank.Settings.CreditLimitFactor = s_BankSettings.CreditLimitFactor;
            bank.Settings.AccrueDaily = s_BankSettings.AccrueDaily;
            bank.Account.Deposit = s_BankAccount.Deposit;
            bank.Account.Loan = s_BankAccount.Loan;
            bank.Account.LastAccrualDay = s_BankAccount.LastAccrualDay;
            bank.Account.TotalInterestEarned = s_BankAccount.TotalInterestEarned;
            bank.Account.TotalInterestPaid = s_BankAccount.TotalInterestPaid;
            bank.Account.OverdueDays = s_BankAccount.OverdueDays;
            return bank;
        }

        /// <summary>
        /// 拆账的交易所账户导出（深拷贝）。见 <see cref="ExchangeAccountData"/>。
        /// </summary>
        private static ExchangeAccountData ExportExchangeAccountState()
        {
            ExchangeAccountData account = new ExchangeAccountData();
            account.Reserve = s_ExchangeReserve;
            account.TotalCredited = s_ExchangeTotalCredited;
            account.TotalRedeemed = s_ExchangeTotalRedeemed;
            return account;
        }

        /// <summary>
        /// 拆账的交易所账户读回。旧档 / 字段缺失 ⇒ 全部按 0（**既有行为完全不变**）。
        /// </summary>
        private static void ImportExchangeAccountState(ExchangeAccountData account)
        {
            if (account == null)
            {
                s_ExchangeReserve = 0L;
                s_ExchangeTotalCredited = 0L;
                s_ExchangeTotalRedeemed = 0L;
                return;
            }

            s_ExchangeReserve = account.Reserve > 0L ? account.Reserve : 0L;
            s_ExchangeTotalCredited = account.TotalCredited > 0L ? account.TotalCredited : 0L;
            s_ExchangeTotalRedeemed = account.TotalRedeemed > 0L ? account.TotalRedeemed : 0L;
        }

        /// <summary>
        /// 市民贷款 / 违约拍卖状态导出（深拷贝）。见 <see cref="CitizenLoanStateData"/>。
        /// </summary>
        private static CitizenLoanStateData ExportCitizenLoanState()
        {
            CitizenLoanStateData loans = new CitizenLoanStateData();
            loans.Settings.Enabled = s_LoanSettings.Enabled;
            loans.Settings.InterestPercent = s_LoanSettings.InterestPercent;
            loans.Settings.TermDays = s_LoanSettings.TermDays;
            loans.Settings.PenaltyPercent = s_LoanSettings.PenaltyPercent;
            loans.Settings.GraceDays = s_LoanSettings.GraceDays;
            loans.Settings.RequireApproval = s_LoanSettings.RequireApproval;
            loans.Settings.LendingFactor = s_LoanSettings.LendingFactor;
            loans.Portfolio.BorrowerCount = UnsettledLoanBookCount();
            loans.Portfolio.PrincipalOutstanding = s_LoanPortfolio.PrincipalOutstanding;
            loans.Portfolio.InterestReceivable = s_LoanPortfolio.InterestReceivable;
            loans.Portfolio.PenaltyReceivable = s_LoanPortfolio.PenaltyReceivable;
            loans.Portfolio.OverdueCount = s_LoanPortfolio.OverdueCount;
            loans.Portfolio.Recovered = s_LoanPortfolio.Recovered;
            loans.Portfolio.BadDebt = s_LoanPortfolio.BadDebt;
            loans.Portfolio.TotalLent = s_LoanPortfolio.TotalLent;
            loans.Portfolio.TotalClaimed = s_LoanPortfolio.TotalClaimed;
            loans.Portfolio.InterestPaid = s_LoanPortfolio.InterestPaid;
            loans.ApprovalMode = s_LoanApprovalMode;
            loans.DueDay = s_LoanDueDay;
            loans.NextIssueDay = s_LoanNextIssueDay;
            loans.ApplicationCounter = s_LoanApplicationCounter;
            loans.BookCounter = s_LoanBookCounter;
            loans.PenaltyCharged = s_LoanPenaltyCharged;
            loans.InstallmentStartDay = s_LoanInstallmentStartDay;
            loans.InstallmentIndex = s_LoanInstallmentIndex;
            loans.InstallmentTotal = s_LoanInstallmentTotal;
            loans.NextInstallmentDay = s_LoanNextInstallmentDay;
            loans.OverduePenaltyCharged = s_LoanOverduePenaltyCharged;
            loans.Applications = CopyLoanApplications(s_LoanApplications);
            loans.ApprovalHistory = CopyLoanDecisionRecords(s_LoanApprovalHistory);
            loans.Book = CopyLoanBook(s_LoanBook);
            loans.PendingDisposals = CopyPendingDisposals(s_PendingDisposals);
            loans.AuctionRecords = CopyAuctionRecords(s_AuctionRecords);
            return loans;
        }

        /// <summary>
        /// 市银行状态读回。旧档（schema &lt; 3）没有这一块 ⇒ **安全默认**（默认设置 + 空账户），
        /// 既不清空玩家的其它数据，也不会抛异常。
        /// </summary>
        private static void ImportBankState(BankStateData bank, int schemaVersion)
        {
            s_BankSettings = new CityBankSettings();
            s_BankAccount = new CityBankAccount();
            if (bank == null)
            {
                if (schemaVersion > 0 && schemaVersion < kSchemaVersion)
                {
                    ModDiagnostics.Info("旧档（schema " + schemaVersion
                        + "）没有市银行状态，按默认设置 + 空账户继续（原有存款/借款无法恢复，其它数据不受影响）。");
                }

                return;
            }

            if (bank.Settings != null)
            {
                s_BankSettings.Enabled = bank.Settings.Enabled;
                s_BankSettings.DepositRateBasePercent = bank.Settings.DepositRateBasePercent;
                s_BankSettings.LoanRateBasePercent = bank.Settings.LoanRateBasePercent;
                s_BankSettings.CreditSpreadPercent = bank.Settings.CreditSpreadPercent;
                s_BankSettings.CreditLimitFactor = bank.Settings.CreditLimitFactor;
                s_BankSettings.AccrueDaily = bank.Settings.AccrueDaily;
                s_BankSettings.Normalize();
            }

            if (bank.Account != null)
            {
                s_BankAccount.Deposit = NonNegative(bank.Account.Deposit);
                s_BankAccount.Loan = NonNegative(bank.Account.Loan);
                s_BankAccount.LastAccrualDay = bank.Account.LastAccrualDay;
                s_BankAccount.TotalInterestEarned = NonNegative(bank.Account.TotalInterestEarned);
                s_BankAccount.TotalInterestPaid = NonNegative(bank.Account.TotalInterestPaid);
                s_BankAccount.OverdueDays = bank.Account.OverdueDays < 0 ? 0 : bank.Account.OverdueDays;
            }
        }

        /// <summary>
        /// 市民贷款 / 违约拍卖状态读回。旧档（schema &lt; 3）没有这一块 ⇒ **安全默认**：
        /// 空队列、空明细、`DueDay = -1`（未放贷起点）、设置默认 —— 不崩、不清别的东西。
        /// </summary>
        private static void ImportCitizenLoanState(CitizenLoanStateData loans, int schemaVersion)
        {
            s_LoanSettings = new CitizenLoanSettings();
            s_LoanPortfolio = new CitizenLoanPortfolio();
            s_LoanApplications = new List<CitizenLoanApplication>();
            s_LoanApprovalHistory = new List<CitizenLoanDecisionRecord>();
            s_LoanBook = new List<CitizenLoanEntry>();
            s_PendingDisposals = new List<PendingDisposal>();
            s_AuctionRecords = new List<AuctionRecord>();
            // 产品默认 = 玩家审批（见 LoanApprovalMode.ProductDefault）：旧档缺这个字段时按产品默认，
            // 而不是老旧的 Auto（Auto 直接放贷、不产生申请单）。游戏层每 tick 还会再用设置覆盖一次。
            s_LoanApprovalMode = LoanApprovalMode.ProductDefault;
            s_LoanApplicationCounter = 0;
            s_LoanApplicationQueuedDay = -1;
            s_LoanBookCounter = 0;
            s_LoanDueDay = -1;
            s_LoanNextIssueDay = -1;
            s_LoanPenaltyCharged = false;
            s_LoanInstallmentStartDay = -1;
            s_LoanInstallmentIndex = 0;
            s_LoanInstallmentTotal = 1;
            s_LoanNextInstallmentDay = -1;
            s_LoanOverduePenaltyCharged = false;
            s_LastLoanApprovalStatus = string.Empty;
            s_LastAuctionStatus = string.Empty;
            s_LastAuctionRecovered = 0d;
            s_LastAuctionWriteOff = 0d;
            if (loans == null)
            {
                if (schemaVersion > 0 && schemaVersion < kSchemaVersion)
                {
                    ModDiagnostics.Info("旧档（schema " + schemaVersion
                        + "）没有市民贷款状态，按未放贷起点继续（旧队列/已放贷款无法恢复，其它数据不受影响）。");
                }

                return;
            }

            if (loans.Settings != null)
            {
                s_LoanSettings.Enabled = loans.Settings.Enabled;
                s_LoanSettings.InterestPercent = loans.Settings.InterestPercent;
                s_LoanSettings.TermDays = loans.Settings.TermDays;
                s_LoanSettings.PenaltyPercent = loans.Settings.PenaltyPercent;
                s_LoanSettings.GraceDays = loans.Settings.GraceDays;
                s_LoanSettings.RequireApproval = loans.Settings.RequireApproval;
                s_LoanSettings.LendingFactor = loans.Settings.LendingFactor;
                s_LoanSettings.Normalize();
            }

            if (loans.Portfolio != null)
            {
                s_LoanPortfolio.BorrowerCount = loans.Portfolio.BorrowerCount < 0 ? 0 : loans.Portfolio.BorrowerCount;
                s_LoanPortfolio.PrincipalOutstanding = NonNegative(loans.Portfolio.PrincipalOutstanding);
                s_LoanPortfolio.InterestReceivable = NonNegative(loans.Portfolio.InterestReceivable);
                s_LoanPortfolio.PenaltyReceivable = NonNegative(loans.Portfolio.PenaltyReceivable);
                s_LoanPortfolio.OverdueCount = loans.Portfolio.OverdueCount < 0 ? 0 : loans.Portfolio.OverdueCount;
                s_LoanPortfolio.Recovered = NonNegative(loans.Portfolio.Recovered);
                s_LoanPortfolio.BadDebt = NonNegative(loans.Portfolio.BadDebt);
                s_LoanPortfolio.TotalLent = NonNegative(loans.Portfolio.TotalLent);
                s_LoanPortfolio.TotalClaimed = NonNegative(loans.Portfolio.TotalClaimed);
                s_LoanPortfolio.InterestPaid = NonNegative(loans.Portfolio.InterestPaid);
            }

            // 契约 §二十三 v3.21（**本轮真因修复 A**）：审批方式是**设置项**，不是存档状态
            // —— 它由游戏层每 tick 从 `Setting.LoanApprovalMode` 推入
            // （FinanceExchangeRuntimeSystem → SetCitizenLoanApprovalMode）。
            //
            // 事故（玩家实测第四轮）：这里曾写 `s_LoanApprovalMode = Normalize(loans.ApprovalMode);`，
            // 把**上一版存档里的 0（Auto）**读回来，直接盖掉上面刚设的产品默认 Manual(1) ✗。
            // 运行时证据（%LocalLow%\...\FinanceExchange\考文.json，2026-10-25 19:57 写盘）：
            //   ApprovalMode=0、Applications=[]、ApplicationCounter=2（整档只产生过 2 条申请，均在 Day 742624），
            //   而同档期的 FinanceExchange.coc 里 LoanApprovalMode 仍是 1(Manual)；
            //   日志 FinanceExchange.Mod.log 里 743347 那天是 `Loan issued`（Auto 分支独有）且无任何申请记录
            //   ⇒ 运行时实际是 Auto ⇒ 申请单永不产生 ⇒ 面板永远「暂无待审申请」。
            //
            // 因此**绝不**从存档恢复审批方式：默认值只应在"设置层拿不到"时兜底，
            // 否则"把默认改成 Manual"这类修复会被玩家旧存档永久打败 ✗。
            s_LoanDueDay = loans.DueDay;
            s_LoanNextIssueDay = loans.NextIssueDay;
            s_LoanApplicationCounter = loans.ApplicationCounter < 0 ? 0 : loans.ApplicationCounter;
            s_LoanBookCounter = loans.BookCounter < 0 ? 0 : loans.BookCounter;
            s_LoanPenaltyCharged = loans.PenaltyCharged;
            s_LoanInstallmentStartDay = loans.InstallmentStartDay;
            s_LoanInstallmentIndex = loans.InstallmentIndex < 0 ? 0 : loans.InstallmentIndex;
            s_LoanInstallmentTotal = loans.InstallmentTotal < 1 ? 1 : loans.InstallmentTotal;
            s_LoanNextInstallmentDay = loans.NextInstallmentDay;
            s_LoanOverduePenaltyCharged = loans.OverduePenaltyCharged;
            s_LoanApplications = CopyLoanApplications(loans.Applications);
            s_LoanApprovalHistory = CopyLoanDecisionRecords(loans.ApprovalHistory);
            s_LoanBook = CopyLoanBook(loans.Book);
            // v3.22：借款人数在**明细导入之后**按明细重算（未结清笔数）。
            // 旧档里这个字段是聚合模拟公式写死的 0；直接读回来会立刻复现
            // 「明细 21 笔 / 借款人数 0」⇒ 必须由明细自愈。
            if (s_LoanBook.Count > 0)
            {
                if (s_LoanPortfolio.PrincipalOutstanding <= 0.01d)
                {
                    // 汇总已清零 ⇒ 明细不许再挂旧余额（旧档"提前还款没清明细"的遗留 bug）。
                    s_LoanBook.Clear();
                    s_LoanPortfolio.BorrowerCount = 0;
                }
                else
                {
                    // 聚合是权威口径：旧档份额带着历史漂移 ⇒ 导入后按聚合重摊一次，
                    // 保证「Σ 明细未偿 == 未偿本金」（截图里那 4789 万必须等于明细之和）。
                    DistributeAggregateToLoanBook();
                }
            }
            else
            {
                s_LoanPortfolio.BorrowerCount = 0;
            }
            s_PendingDisposals = CopyPendingDisposals(loans.PendingDisposals);
            s_AuctionRecords = CopyAuctionRecords(loans.AuctionRecords);
        }

        /// <summary>
        /// 并购状态导出（深拷贝：导出对象与运行态**不共享引用**）。
        /// 见 <see cref="MergerStateData"/>：这块以前根本没进存档 ⇒ 重启后申请与记录全丢。
        /// </summary>
        private static MergerStateData ExportMergerState()
        {
            MergerStateData merger = new MergerStateData();
            merger.Pending = CopyMergerProposals(s_MergerProposals);
            merger.Records = CopyMergerRecords(s_MergerRecords);
            merger.NextProposalDay = s_MergerNextProposalDay;
            foreach (KeyValuePair<string, int> pair in s_MergerCooldowns)
            {
                if (string.IsNullOrEmpty(pair.Key))
                {
                    continue;
                }

                MergerCooldownStateData cooldown = new MergerCooldownStateData();
                cooldown.TargetId = pair.Key;
                cooldown.LastRejectedDay = pair.Value;
                merger.Cooldowns.Add(cooldown);
            }

            return merger;
        }

        /// <summary>
        /// 并购状态读回。**先归位再按状态覆盖**：即使 <paramref name="merger"/> 为 <c>null</c>
        /// （旧档 / 全新城市）也一定会把四个静态量归位 —— 这正是"换城后旧城排期挡住新城、
        /// 幽灵申请残留"的修复点（探针 H1/H3）。null 时按空队列 + 排期 -1 继续，不崩、不清别的东西。
        /// </summary>
        private static void ImportMergerState(MergerStateData merger, int schemaVersion)
        {
            s_MergerProposals = new List<MergerProposal>();
            s_MergerRecords = new List<MergerRecord>();
            s_MergerCooldowns.Clear();
            s_MergerNextProposalDay = -1;
            s_LastMergerStatus = string.Empty;

            if (merger == null)
            {
                if (schemaVersion > 0 && schemaVersion < kSchemaVersion)
                {
                    ModDiagnostics.Info("旧档（schema " + schemaVersion
                        + "）没有并购状态，按空队列继续（旧申请/记录无法恢复，其它数据不受影响）。");
                }

                return;
            }

            s_MergerProposals = CopyMergerProposals(merger.Pending);
            s_MergerRecords = CopyMergerRecords(merger.Records);
            while (s_MergerRecords.Count > kMaxMergerRecords)
            {
                s_MergerRecords.RemoveAt(0);
            }

            s_MergerNextProposalDay = merger.NextProposalDay;
            if (merger.Cooldowns != null)
            {
                for (int i = 0; i < merger.Cooldowns.Count; i++)
                {
                    MergerCooldownStateData cooldown = merger.Cooldowns[i];
                    if (cooldown == null || string.IsNullOrEmpty(cooldown.TargetId))
                    {
                        continue;
                    }

                    s_MergerCooldowns[cooldown.TargetId] = cooldown.LastRejectedDay;
                }
            }
        }

        private static List<MergerProposal> CopyMergerProposals(List<MergerProposal> source)
        {
            List<MergerProposal> copy = new List<MergerProposal>();
            if (source == null)
            {
                return copy;
            }

            for (int i = 0; i < source.Count; i++)
            {
                MergerProposal item = source[i];
                if (item == null || string.IsNullOrEmpty(item.ProposalId))
                {
                    continue;
                }

                MergerProposal row = new MergerProposal();
                row.ProposalId = item.ProposalId;
                row.AcquirerId = item.AcquirerId;
                row.AcquirerName = item.AcquirerName;
                row.TargetId = item.TargetId;
                row.TargetName = item.TargetName;
                row.PremiumPercent = item.PremiumPercent;
                row.NewGroupName = item.NewGroupName;
                row.ProposedDay = item.ProposedDay;
                row.AcquirerMarketCap = item.AcquirerMarketCap;
                row.TargetMarketCap = item.TargetMarketCap;
                // 独立价（第二批 ⑦）：漏了这一行，存档往返后独立价归零，
                // 失败分支就会"跌回当前价"= 根本没跌（实测被这条咬过）。
                row.StandalonePrice = item.StandalonePrice;
                copy.Add(row);
            }

            return copy;
        }

        private static List<MergerRecord> CopyMergerRecords(List<MergerRecord> source)
        {
            List<MergerRecord> copy = new List<MergerRecord>();
            if (source == null)
            {
                return copy;
            }

            for (int i = 0; i < source.Count; i++)
            {
                MergerRecord item = source[i];
                if (item == null)
                {
                    continue;
                }

                MergerRecord row = new MergerRecord();
                row.DayIndex = item.DayIndex;
                row.AcquirerId = item.AcquirerId;
                row.TargetId = item.TargetId;
                row.NewGroupName = item.NewGroupName;
                row.Approved = item.Approved;
                copy.Add(row);
            }

            return copy;
        }

        /// <summary>金额类的安全读入：NaN / 无穷 / 负数一律按 0（旧档或手改存档都不该让状态崩）。</summary>
        private static double NonNegative(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d)
            {
                return 0d;
            }

            return value;
        }

        private static List<CitizenLoanApplication> CopyLoanApplications(List<CitizenLoanApplication> source)
        {
            List<CitizenLoanApplication> copy = new List<CitizenLoanApplication>();
            if (source == null)
            {
                return copy;
            }

            for (int i = 0; i < source.Count; i++)
            {
                CitizenLoanApplication item = source[i];
                if (item == null)
                {
                    continue;
                }

                CitizenLoanApplication row = new CitizenLoanApplication();
                row.ApplicationId = item.ApplicationId;
                row.BorrowerName = item.BorrowerName;
                row.Amount = item.Amount;
                row.TermDays = item.TermDays;
                row.RatePercent = item.RatePercent;
                row.Day = item.Day;
                copy.Add(row);
            }

            return copy;
        }

        private static List<CitizenLoanDecisionRecord> CopyLoanDecisionRecords(List<CitizenLoanDecisionRecord> source)
        {
            List<CitizenLoanDecisionRecord> copy = new List<CitizenLoanDecisionRecord>();
            if (source == null)
            {
                return copy;
            }

            for (int i = 0; i < source.Count; i++)
            {
                CitizenLoanDecisionRecord item = source[i];
                if (item == null)
                {
                    continue;
                }

                CitizenLoanDecisionRecord row = new CitizenLoanDecisionRecord();
                row.Day = item.Day;
                row.BorrowerName = item.BorrowerName;
                row.Amount = item.Amount;
                row.Decision = item.Decision;
                row.Reason = item.Reason;
                copy.Add(row);
            }

            return copy;
        }

        private static List<CitizenLoanEntry> CopyLoanBook(List<CitizenLoanEntry> source)
        {
            List<CitizenLoanEntry> copy = new List<CitizenLoanEntry>();
            if (source == null)
            {
                return copy;
            }

            for (int i = 0; i < source.Count; i++)
            {
                CitizenLoanEntry item = source[i];
                if (item == null)
                {
                    continue;
                }

                CitizenLoanEntry row = new CitizenLoanEntry();
                row.BorrowerName = item.BorrowerName;
                row.Amount = item.Amount;
                row.Day = item.Day;
                row.TermDays = item.TermDays;
                row.RatePercent = item.RatePercent;
                row.PaidInstallments = item.PaidInstallments;
                row.InstallmentTotal = item.InstallmentTotal;
                row.OutstandingPrincipal = item.OutstandingPrincipal;
                row.InterestReceivable = item.InterestReceivable;
                row.OverdueDays = item.OverdueDays;
                copy.Add(row);
            }

            return copy;
        }

        private static List<PendingDisposal> CopyPendingDisposals(List<PendingDisposal> source)
        {
            List<PendingDisposal> copy = new List<PendingDisposal>();
            if (source == null)
            {
                return copy;
            }

            for (int i = 0; i < source.Count; i++)
            {
                PendingDisposal item = source[i];
                if (item == null)
                {
                    continue;
                }

                PendingDisposal row = new PendingDisposal();
                row.CitizenId = item.CitizenId;
                row.OwedPrincipal = item.OwedPrincipal;
                row.OwedInterest = item.OwedInterest;
                row.OwedPenalty = item.OwedPenalty;
                row.AuctionableHoldingsValue = item.AuctionableHoldingsValue;
                row.OverdueDays = item.OverdueDays;
                copy.Add(row);
            }

            return copy;
        }

        private static List<AuctionRecord> CopyAuctionRecords(List<AuctionRecord> source)
        {
            List<AuctionRecord> copy = new List<AuctionRecord>();
            if (source == null)
            {
                return copy;
            }

            for (int i = 0; i < source.Count; i++)
            {
                AuctionRecord item = source[i];
                if (item == null)
                {
                    continue;
                }

                AuctionRecord row = new AuctionRecord();
                row.DayIndex = item.DayIndex;
                row.CitizenId = item.CitizenId;
                row.Claimed = item.Claimed;
                row.Recovered = item.Recovered;
                row.WriteOff = item.WriteOff;
                copy.Add(row);
            }

            return copy;
        }

        public static void ImportState(ExchangeStateData state)
        {
            if (state == null)
            {
                return;
            }

            lock (s_Lock)
            {
                s_Trading = CreateTradingEngine(Math.Max(1d, state.StartingCapital));
                s_Market = CreateMarketEngine();
                // 先恢复监管参数，再重建本地上市标的，最后恢复行情状态 ——
                // 顺序反了会让本地标的的行情数据找不到对应标的而被丢弃。
                s_MarketPriceLimit = state.RegulatorPriceLimitPercent > 0d
                    ? state.RegulatorPriceLimitPercent / 100d
                    : 0d;
                s_StampDutyPercent = state.RegulatorStampDutyPercent > 0d ? state.RegulatorStampDutyPercent : 0d;
                s_LeverageCap = state.RegulatorLeverageCap < 1d ? 1d : state.RegulatorLeverageCap;
                // 契约 §三十三：读档后按「当前模式」下发幅度（自由市场 ⇒ 0 = 不限制）。
                PushFreeMarketMode();
                // 熔断与停牌同口径：读档后仍处于熔断中，且原因一并恢复。
                s_MarketHalted = state.MarketHalted;
                s_MarketHaltReason = state.MarketHalted
                    ? (string.IsNullOrEmpty(state.HaltReason) ? "unspecified" : state.HaltReason)
                    : string.Empty;

                s_ListedCompanies.Clear();
                if (state.ListedCompanies != null)
                {
                    for (int i = 0; i < state.ListedCompanies.Count; i++)
                    {
                        ListedCompanyStateData listed = state.ListedCompanies[i];
                        if (listed == null || string.IsNullOrEmpty(listed.CompanyId))
                        {
                            continue;
                        }

                        string listedAssetId = string.IsNullOrEmpty(listed.AssetId)
                            ? MarketEngine.BuildListedAssetId(listed.CompanyId)
                            : listed.AssetId;
                        s_Market.RestoreListedAsset(listed);

                        // 游戏公司实体绑定随存档往返（玩家核查项）：
                        // 旧档没有这几个字段 ⇒ 反序列化后是 -1 = **未绑定** ⇒
                        // 按"未绑定"处理（不报错、也**不会**被自动停牌），
                        // 下一次扫描命中时由 LinkListedCompanyEntity 自动补绑。
                        //
                        // ⚠️ 刻意放在 RestoreListedAsset **之外**：同一次会话里二次读档时，
                        // 标的已存在 ⇒ RestoreListedAsset 返回 false；若把"灌回绑定"也塞进
                        // 那个 if 里，绑定就会停留在上一份存档（COMP id 与实体版本对不上
                        // ⇒ 该停牌的没停、不该停的停了）。
                        MarketAsset restoredListing = s_Market.FindAsset(listedAssetId);
                        ApplyListedEntityLocked(
                            restoredListing,
                            listed.EntityIndex,
                            listed.EntityVersion,
                            listed.EntityName,
                            listed.Sector,
                            listed.LastSeenDay);
                        if (restoredListing != null)
                        {
                            restoredListing.ListedPlayerRenamed = listed.PlayerRenamed;
                            // 人工复牌日（宽限期基准）随存档往返。
                            restoredListing.ListedResumedDay = listed.ResumedDay;
                        }

                        // 已退市记录：只把标的原样重建回来，**不**回到 s_ListedCompanies
                        //（契约 §二十四 v3.5：它不再是一家上市公司 ⇒ 不计入 ListedCompanyCount、
                        //  也不进并购候选池；身份/价格/成交量由紧随其后的 ImportState 按
                        //  state.Assets 覆盖，其中包含 Shares = 0 与 Delisted = true）。
                        // 未退市记录：只要标的现在真的在市场里，就登记回 s_ListedCompanies。
                        // ⚠️ 判据用"标的是否存在"而不是"本次是否新建"：同一次会话里二次读档时
                        // 标的已存在（RestoreListedAsset 返回 false），若只认新建，这一轮
                        // ImportState 会先清空 s_ListedCompanies 再不再填回 ⇒ 上市公司集体消失。
                        if (!listed.Delisted && s_Market.FindAsset(listedAssetId) != null)
                        {
                            s_ListedCompanies[listed.CompanyId] = listedAssetId;
                        }
                    }
                }

                s_Market.ImportState(state);

                // 契约 §十 v1.4：突发事件状态随存档往返（生效中的事件与剩余时长一致）。
                s_ValuationRepairVersion = state.ValuationRepairVersion;
                s_LastSettlementDay = state.LastSettlementDay;
                if (state.CityBond != null)
                {
                    s_Bond = state.CityBond;
                }
                if (state.SettlementPending != null)
                {
                    s_SettlementPending = state.SettlementPending;
                }

                if (state.SettlementRecords != null)
                {
                    s_SettlementRecords = state.SettlementRecords;
                }

                if (state.Events != null)
                {
                    state.Events.EnsureInitialized();
                    s_Events = state.Events;
                }
                s_Trading.ImportState(state);
                s_DirectorSeats = CopyDirectorSeats(state.DirectorSeats);
                s_SellPlans = CopySellPlans(state.SellPlans);
                s_DipPlan = CopyDipPlan(state.Dip);
                s_BlockTrades = CopyBlockTrades(state.BlockTrades);
                s_Convertibles = CopyConvertibles(state.Convertibles);
                // 基金经理（轻量版）：旧档没有 Funds ⇒ 空列表；读档清洗数量 / 份额 / 净值。
                s_Funds = CopyFunds(state.Funds);
                // 城市托底基金：旧档没有 Backstop ⇒ 默认 1 万亿额度、未启用、空仓；
                // 有则清洗数值 / 去重持仓，保证真实持仓与共享可买池口径一致。
                s_Backstop = ImportBackstopLocked(state.Backstop, s_Market.DayIndex);
                // 契约 §十八 v2.14 / §二十三 v3.19（schema 3）：市银行与市民贷款状态读回。
                // 旧档（schema < 3）里这两块为 null ⇒ 走**安全默认**（默认设置 + 空账户 + 未放贷起点），
                // 既不会抛异常，也不会清空玩家的持仓 / 行情 / 债券 / 交割队列等既有数据。
                ImportBankState(state.Bank, state.SchemaVersion);
                // 拆账：交易所账户读回（旧档 / 字段缺失 ⇒ 0）。
                ImportExchangeAccountState(state.ExchangeAccount);
                ImportCitizenLoanState(state.CitizenLoans, state.SchemaVersion);
                // 契约 §二十四 v3.2（S3+S4）：并购状态**先归位再按存档覆盖**。
                // 此前 ImportState 完全不碰这四个静态量 ⇒ 同进程内换城后旧城的
                // s_MergerNextProposalDay / pending / records / cooldowns 全部残留在新城上，
                // 表现为"换城后 N 天一条申请都没有（被旧城排期挡住）+ 幽灵申请"（探针 H1/H3）。
                ImportMergerState(state.Merger, state.SchemaVersion);
            s_ArbitrationSecret = state.ArbitrationSecret;
                // 集合竞价 / 隔夜挂单（设计 §六 ⑬）：未成交订单读回，冻结保证金按队列重算。
                // 旧档里 state.Auction 为空对象 ⇒ 空队列 + 未撮合起始日（安全默认）。
                ImportAuctionState(state.Auction);
                // 涨跌停封单（SEALED-ORDER-DESIGN.md §五 ⑪）：封单数量与归属跨存档保留。
                // 必须放在 s_Market.ImportState **之后**（要按标的 id 找到已还原的标的）。
                ImportSealedState(state);
                // 风险警示与退市：执行日志读回 + 资金流基线清空（历史不进存档，自然重建）。
                ImportRiskActions(state);
                // 股价异动监管：等级 / 停牌日 / 冷却日 / 公告 / 指数日收盘序列读回，
                // 并把状态镜像回标的字段（必须在 s_Market.ImportState **之后**才有标的）。
                ImportAbnormalMovesLocked(state.AbnormalMoves);
                // 股本事件（增发 / 回购注销）：必须在 s_Market.ImportState **之后**，
                // 才能把"最近一条公告"镜像回标的字段（旧档缺失 ⇒ 空状态，不抛异常）。
                ImportCapitalActionsLocked(state.CapitalActions);
            // 政策变更史（第一批 ②）：旧档没有这个字段 ⇒ null ⇒ 空列表，不编造记录。
            ImportPolicyChangesLocked(state.PolicyChanges);
            ImportDividendsLocked(state.Dividends);
            ImportOptionsLocked(state.Options);
            ImportEarningsLocked(state.Earnings);
            ImportIpoLocked(state.Ipo);
                s_Exchange.Import(
                    state.ExchangeLevel,
                    state.InvestmentGains,
                    state.TotalUpkeepPaid,
                    state.TotalTaxBonus);
                s_Market.ExchangeLevel = s_Exchange.Level;
                s_LastSettledDay = state.LastExchangeSettledDay >= 0
                    ? state.LastExchangeSettledDay : state.DayIndex;
                s_FinanceInterestDay = state.LastFinanceInterestDay >= 0
                    ? state.LastFinanceInterestDay : state.DayIndex;
                // A009 审查：读档后旧城的在途钱包增量不能再消费（游戏本体钱包已随档恢复到
                // 存档时刻，若把旧城 delta 再打一次就是重复扣/加钱）；与下方换城归位纪律一致。
                s_PendingWalletDelta = 0d;
                ResetLiquidationStats();
                s_Paused = state.IsPaused;
                s_CityName = string.IsNullOrEmpty(state.CityName) ? s_CityName : state.CityName;
                s_Revision = Math.Max(s_Revision + 1, state.Revision + 1);
                s_StatusMessage = "Saved exchange state loaded";
            }
        }

        public static void ResetAll(double startingCapital)
        {
            lock (s_Lock)
            {
                s_Market = CreateMarketEngine();
                s_Market.DefaultPriceLimit = s_MarketPriceLimit;
                // 政策评估日志跟随「这座城市的交易所」一起清空（新城市不该继承上城的政策史）。
                s_PolicyChanges.Clear();
                if (s_Dividends != null)
                {
                    s_Dividends.Records.Clear();
                    s_Dividends.Assets.Clear();
                }
                s_Trading = CreateTradingEngine(startingCapital);
                s_Metrics = new CityMetrics();
                s_CityName = "New City";
                s_StatusMessage = "Waiting for city data";
                s_CitizenFlow = new CitizenFlowSummary();
                s_Market.SetCitizenFlow(s_CitizenFlow);
                s_Paused = false;
                s_Revision = 1;
                s_PendingWalletDelta = 0d;
                // 拆账：交易所账户属于"这一座城市"，新城市从 0 开始。
                s_ExchangeReserve = 0L;
                s_ExchangeTotalCredited = 0L;
                s_ExchangeTotalRedeemed = 0L;
                s_Exchange.Reset();
                s_Options = new ExchangeOptions();
                s_LastSettledDay = -1;
                // 期权持仓属于"这一座城市"：换城/重开必须清空，否则新城会把上一城的期权也结算掉。
                s_OptionBook = new OptionStateData();
                // 两融累计值与开关属于"这一座城市"：不清的话换城后界面会显示上一城的利息。
                s_IpoBook = new IpoStateData();
                s_DirectorSeats = new DirectorSeatStateData();
                s_SellPlans = new SellPlanStateData();
                s_DipPlan = new DipPlan();
                s_BlockTrades = new BlockTradeStateData();
                s_Convertibles = new ConvertibleBondBook();
                // 基金经理属于"这一座城市"：换城/重开必须清空，否则新城会继承上一城的基金。
                s_Funds = new List<FundState>();
                // 托底基金同理：额度与持仓都属于这一座城市，换城后回到"1 万亿、未启用、空仓"。
                s_Backstop = BackstopFundRules.CreateDefault(0);
                s_FinanceInterestPaid = 0d;
                s_FinanceInterestToday = 0d;
                s_FinanceInterestDay = -1;
                s_StockLeverageCap = LeverageMarginRules.kStockLeverageCap;
                s_FinanceRatePercent = LeverageMarginRules.kFinanceRatePercent;
                s_TwoMarginEnabled = true;
                // 监管状态属于"这一座城市"：新城市从默认监管参数开始，本地上市公司清空。
                s_ListedCompanies.Clear();
                // 扫描覆盖率也属于"这一座城市"：不清空的话，从 3000 家的大城市换到
                // 200 家的小城市后，停牌窗口会错误地停在 9 天（该停的迟迟不停）。
                s_CompanyScanTotal = 0;
                s_CompanyScanCapacity = 0;
                // 风险警示与退市：执行日志 / 资金流基线 / 日结游标都属于"这一座城市"。
                // 不清空的话换城后界面会显示上一座城市的 ST 记录（幽灵日志）。
                s_RiskActions.Clear();
                s_RiskHeldBaseline.Clear();
                s_RiskLastSettledDay = -1;
                s_MarketPriceLimit = 0.10d;
                s_StampDutyPercent = 0d;
                s_LeverageCap = 20d;
                s_MarketHalted = false;
                s_MarketHaltReason = string.Empty;
                // 契约 §三十三：交易时段与游戏时钟都是**游戏层每 tick 推入的输入**，重置时回到
                // 「未连接时钟 + 时段设置默认（启用）」——这样既不会误进「自由市场模式」，
                // 也不会因为上一次留下的时钟把新城市冻在某个休市时段（真正的推入发生在下一个 tick）。
                s_TradingSessions = new TradingSessionSettings();
                s_ClockReady = false;
                // 推算标记/来源/原因同样归位：否则新城市会沿用上一座城市的"推算值"
                // 标注（界面写着"时钟为推算值"却其实是新城的真实时钟，自相矛盾）。
                s_ClockInferred = false;
                s_ClockSource = string.Empty;
                s_ClockUnavailableReason = string.Empty;
                // 时钟本身也要归位：快照里 TradingSessionDayOfWeek / TradingSessionMinutes
                // **无论 s_ClockReady 都会输出**，漏了这两行新城市开局就显示上一座城市的
                // 星期与分钟数（"交易时段：周六 03:41"），与"未连接时钟"自相矛盾。
                s_ClockDayOfWeek = 1;
                s_ClockMinutes = 0;
                // 契约 §八 v1.3：**复位不是永久失效** —— 调用方（游戏层）必须在同一拍里
                // 重新推入时钟；本复位只保证"新城/新档不会继承旧城的时钟"。
                // 单测断言：ResetAll 后立刻 SetGameClock 必须能重新 ready（见 TestClockBinding）。
                s_ClockNotReadyWarned = false;
                s_DisabledLogged = false;
                // 契约 §三十三：新城市按**当前模式**重新下发涨跌停幅度（自由市场 ⇒ 0 = 不限制）与 T+0 标记。
                PushFreeMarketMode();
                s_ValuationRepairVersion = 0;
                s_ValuationRepairGraceDay = -1;
                s_ValuationRepairEnabled = false;   // 新城市回到默认（关）
                s_SettlementSettings = new SettlementSettings();
                s_LastSettlementDay = -1;
                s_SettlementPending = new List<SettlementPendingItem>();
                s_SettlementRecords = new List<SettlementRecord>();
                s_PendingSettlementDay = -1;
                s_Bond = new CityBondState();
                s_BankAccount = new CityBankAccount();
                // 待审申请单属于"这一座城市"：不清理会跨城市 / 跨 ResetAll 残留 ——
                // 队列上限 20 条被**上一座城市的**申请占满后，新城市里的市民就再也挤不进去，
                // 表现为"市银行里看不到本城市民的贷款申请"。同时保证测试可确定性断言。
                s_LoanApplications.Clear();
                s_LoanApplicationCounter = 0;
                s_LoanApplicationQueuedDay = -1;
                s_LoanSettings = new CitizenLoanSettings();
                s_LoanPortfolio = new CitizenLoanPortfolio();
                s_LoanBook = new List<CitizenLoanEntry>();
                s_LoanBookCounter = 0;
                s_LoanNextIssueDay = -1;
                // 契约 §二十三 v3.21：审批方式属于"这一座城市"的运行时状态，**此处必须复位**。
                // 事故：它是一个静态字段、`ResetAll` 之前没有复位 ⇒ 上一座城市 / 上一个用例残留的
                // Auto 会漏进新城市（游戏层每 tick 会用设置覆盖，但域层不该依赖那次覆盖；
                // 测试里更是直接表现为"该放贷的用例突然不放贷了"）。复位到产品默认（Manual）⇒
                // 需要放贷的用例必须显式 `SetCitizenLoanApprovalMode(Auto)`（造前置），不靠泄漏。
                s_LoanApprovalMode = LoanApprovalMode.ProductDefault;
                s_PendingDisposals = new List<PendingDisposal>();
                s_AuctionRecords = new List<AuctionRecord>();
                s_LoanDueDay = -1;
                s_LoanPenaltyCharged = false;
                // 契约 §二十三：审批**历史**同样属于"这一座城市"。
                // 漏了它 ⇒ 新城市的市银行面板里能看到上一座城市裁定的申请记录
                // （面板同时显示"本城申请人 0 条 / 历史 37 条"，玩家会以为数据错乱）。
                s_LoanApprovalHistory = new List<CitizenLoanDecisionRecord>();
                // 契约 §二十三 v3.20：分期状态同样属于"这一座城市"，此前**漏了归位** ——
                // 上一座城市留下的 s_LoanNextInstallmentDay 会被新城市的第一笔贷款继承，
                // 于是新城市的贷款要等很久才开始还本（读档/换城后"永远还不清"的同类卡死）。
                s_LoanInstallmentStartDay = -1;
                s_LoanInstallmentIndex = 0;
                s_LoanInstallmentTotal = 1;
                s_LoanNextInstallmentDay = -1;
                s_LoanOverduePenaltyCharged = false;
                s_LastLoanApprovalStatus = string.Empty;
                // 拍卖的"最近一次结果"是**三个**字段，必须一起归位。
                // 此前只清了 status、漏了金额 ⇒ 新城市的市银行显示"结果码为空、但回收 $12,345、
                // 坏账 $6,789"（上一座城市的数字），与"最近一次操作"语义直接矛盾。
                s_LastAuctionStatus = string.Empty;
                s_LastAuctionRecovered = 0d;
                s_LastAuctionWriteOff = 0d;
                // 市银行 / 市债券的"最近一次操作"同样是"这一座城市"的运行状态
                // （设置本身每 tick 由游戏层推入，不需要也不应该在这里复位上城的玩家偏好）。
                s_LastBankOperationStatus = string.Empty;
                s_LastBankOperationAmount = 0d;
                s_LastBondOperationStatus = string.Empty;
                s_LastBondOperationAmount = 0d;
                // 上一座城市的标的可能已不存在；选中项也要回到空（ResolveSelectedAssetId 会回落首个标的）。
                s_SelectedAssetId = null;
                // 分期探针游标：留着会让新城市的第一天少探一次（旧城的日号可能正好等于新城的）。
                s_LastInstallmentProbeDay = -1;
                s_MergerSettings = new MergerSettings();
                s_MergerProposals = new List<MergerProposal>();
                s_MergerRecords = new List<MergerRecord>();
                s_MergerCooldowns.Clear();
                s_MergerNextProposalDay = -1;
                s_LastMergerStatus = string.Empty;
                s_CurrentBankOp = string.Empty;
                s_Leaderboard = new List<LeaderboardEntry>();
                s_LeaderboardCloses.Clear();
                s_LeaderboardDailyDelta.Clear();
                s_LeaderboardFlushDeltaPending = false;
                s_LeaderboardHeldShares.Clear();
                s_LastLeaderboardDay = -1;
                s_PlayerLeaderboardNotional = 0d;
                // 股价异动监管属于"这一座城市"：序列 / 状态 / 公告 / 锁定全部归零。
                ResetAbnormalMoves();
                // 股本事件（增发 / 回购注销）同样属于"这一座城市"：间隔计数器 / 冷却日 / 公告全部归零，
                // 否则新城市开局就带着上一座城市留下的冷却期（第一年一次增发都触发不了）。
                ResetCapitalActions();
                ResetLiquidationStats();
                // 契约 §十 v1.4：突发事件属于"这一座城市"，新城市从默认（随机模式、零事件）开始。
                s_Events = new MarketEventState();
                s_EventProbability = 0.15d;
                s_ManualMarketRolls = 0;
                // 集合竞价 / 隔夜挂单属于"这一座城市"：换城后不能残留上一座城市的挂单
                // （否则新城市开局的集合竞价会出现幽灵订单，还把玩家的保证金冻着）。
                ImportAuctionState(null);
                // 涨跌停封单：新城市没有任何封单（队列 / 序号 / 日闸 / 最长天数一起复位）。
                ResetSealedState();
                // A009 审查：面板可见性标志也归零 —— 换城后前端必然重建并重新上报真实值；
                // 若残留旧城的 true（外部面板异常退出未发 false），主面板关闭时快照
                // 仍会按"有人消费"持续重建（每拍 ~69KB 分配 + 532 键编组），直到进程重启。
                s_PanelVisible = false;
                s_ExternalPanelVisible = false;
                // A010：存档暂停镜像一并复位 —— 换城读档会重新推送真实值；
                // 残留旧城的 true 会在新城弹出假警告。
                s_SaveSuspended = false;
                ModDiagnostics.Reset();
            }
        }

        /// <summary>清空爆仓统计（新城市或重开存档时调用）。</summary>
        private static void ResetLiquidationStats()
        {
            s_LiquidationCount = 0;
            s_LiquidationNotional = 0d;
            s_LiquidationLoss = 0d;
            s_LastLiquidationDay = -1;
            s_LastLiquidationSymbol = string.Empty;
        }
    }
}
