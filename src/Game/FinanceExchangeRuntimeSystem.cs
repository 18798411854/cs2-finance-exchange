using FinanceExchange.Domain;
using Game;
using Game.Areas;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Economy;
using Game.Prefabs;
using Game.Simulation;
using Game.Vehicles;
using System;
using Unity.Collections;
using Unity.Entities;

namespace FinanceExchange
{
    public sealed class FinanceExchangeRuntimeSystem : GameSystemBase
    {
        /// <summary>
        /// 一个 CS2 专业化产业区在解锁进度上折算的权重。
        /// CS1 的解锁条件是“至少 200 格产业区”，而 CS2 的产业以产业区为单位，
        /// 因此一个产业区按 12 个产业建筑（等于解锁门槛）折算。
        /// </summary>
        private const int kAreaWeight = 12;

        private CityStatisticsSystem m_CityStatisticsSystem;
        private CountHouseholdDataSystem m_HouseholdDataSystem;
        private CityServiceBudgetSystem m_BudgetSystem;
        private TimeSystem m_TimeSystem;
        private CitySystem m_CitySystem;
        private CityConfigurationSystem m_CityConfigurationSystem;
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_OfficeQuery;
        private EntityQuery m_IndustrialQuery;
        private EntityQuery m_ExtractorAreaQuery;
        private EntityQuery m_PersonalCarQuery;
        private EntityQuery m_DeathcareQuery;

        private string m_LoadedCityName;
        private int m_LastTickIndex = -1;
        private int m_IndustryLogDays = 20;

        /// <summary>行情推进诊断的剩余天数（每游戏日一条，避免刷屏）。</summary>
        private int m_MarketLogDays = 5;

        /// <summary>Contract 12 v2.15: the first time the city metrics are genuinely populated we print
        /// one full market diagnostic, so the startup "fundamental=0" line cannot be mistaken for a bug.</summary>
        private static bool s_MetricsReadyLogged;

        /// <summary>Last day the loan-book reconciliation line was printed (-1 = never).</summary>
        private static int s_LastLoanBookLogDay = -1;

        /// <summary>
        /// 已输出的诊断条数（契约 §十二 v2.2）：**每个会话前 3 条立即打印**（间隔 ≥1 游戏日），
        /// 之后才受 <see cref="m_MarketLogDays"/> 的节流约束 —— 否则玩家整场只能看到加载时那 1 条。
        /// </summary>
        private int m_MarketLogCount;

        /// <summary>上一次输出行情诊断的游戏日。</summary>
        private int m_LastMarketLogDay = -1;

        /// <summary>Contract 23 v3.6: reconcile the per-citizen book against the aggregate (60-day cadence).</summary>
        private static void TryLogLoanBook(CityMetrics metrics)
        {
            if (metrics == null)
            {
                return;
            }

            if (s_LastLoanBookLogDay >= 0 && metrics.DayIndex - s_LastLoanBookLogDay < 60)
            {
                return;
            }

            s_LastLoanBookLogDay = metrics.DayIndex;
            System.Collections.Generic.List<FinanceExchange.Domain.CitizenLoanEntry> book = ExchangeStore.LoanBook();
            double sumOutstanding = 0d;
            double sumInterest = 0d;
            for (int i = 0; i < book.Count; i++)
            {
                sumOutstanding += book[i].OutstandingPrincipal;
                sumInterest += book[i].InterestReceivable;
            }

            FinanceExchange.Domain.CitizenLoanPortfolio portfolio = ExchangeStore.LoanPortfolio();
            ModDiagnostics.Info("Loan book: count=" + book.Count
                + " sumOutstanding=" + sumOutstanding.ToString("0.00")
                + " sumInterest=" + sumInterest.ToString("0.00")
                + " (aggregate=" + portfolio.PrincipalOutstanding.ToString("0.00") + ")");
        }
        protected override void OnCreate()
        {
            base.OnCreate();

            m_CityStatisticsSystem = World.GetOrCreateSystemManaged<CityStatisticsSystem>();
            m_HouseholdDataSystem = World.GetOrCreateSystemManaged<CountHouseholdDataSystem>();
            m_BudgetSystem = World.GetOrCreateSystemManaged<CityServiceBudgetSystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_CityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();

            m_OfficeQuery = GetEntityQuery(
                ComponentType.ReadOnly<OfficeProperty>(),
                ComponentType.Exclude<Destroyed>());
            // 产业建筑：按 IndustrialProperty 上的资源标记分类。
            m_IndustrialQuery = GetEntityQuery(
                ComponentType.ReadOnly<IndustrialProperty>(),
                ComponentType.Exclude<Destroyed>());
            // 专业化产业区：按区域 prefab 的 ExtractorAreaData.m_MapFeature 分类，
            // 这才是 CS2 中“林业/石油/矿石/农业产业”的实际载体。
            m_ExtractorAreaQuery = GetEntityQuery(
                ComponentType.ReadOnly<Extractor>(),
                ComponentType.Exclude<Destroyed>());
            m_PersonalCarQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Vehicles.PersonalCar>(),
                ComponentType.Exclude<Destroyed>());
            m_DeathcareQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Buildings.DeathcareFacility>(),
                ComponentType.Exclude<Destroyed>());
        }

        protected override void OnUpdate()
        {
            // ===== 契约 §八 v1.3：**先推时钟**，再做任何可能提前 return 的判断 =====
            // 事故（玩家反馈「交易无法连接游戏时钟」）：时钟过去在 OnUpdate **中段**才推入，
            // 而它前面有 early return（下面读 DateTime 失败、同一拍去重）与 LoadCity → ResetAll
            // （ResetAll 会把 s_ClockReady 复位）。任何一步命中，这一拍就不推时钟；
            // 再叠加「GameSimulation 在暂停时不走」和「快照里根本没下发时钟状态」，
            // 面板就长期停在「未连接游戏时钟」，集合竞价 / 交易时段 / 夜盘连带静默失效。
            // 现在：时段设置与时钟**无条件、幂等**地先推一次 —— 每帧调用都安全，
            // 只有状态真的变化时才会 bump revision（不会造成无谓的快照重建）。
            Setting setting = Setting.Current;
            ExchangeStore.SetTradingSessions(setting == null ? null : setting.BuildTradingSession());
            ExchangeClockBridge.PushClock(m_TimeSystem);

            DateTime now;
            try
            {
                now = m_TimeSystem.GetCurrentDateTime();
            }
            catch
            {
                // 时钟已由上面的桥推入（必要时用推算兜底）；这里只表示本拍拿不到指标来源，
                // 因此不推进行情 —— 但**绝不**因此把市场静默关掉。
                return;
            }

            int interval = setting == null ? 5 : Math.Max(1, setting.TickMinutes);
            int slotsPerDay = Math.Max(1, 1440 / interval);
            int dayIndex = now.Year * 366 + now.DayOfYear;
            int tickIndex = dayIndex * slotsPerDay + now.Hour * 60 / interval + now.Minute / interval;

            if (tickIndex == m_LastTickIndex)
            {
                return;
            }

            string cityName = m_CityConfigurationSystem == null ? "New City" : m_CityConfigurationSystem.cityName;
            if (string.IsNullOrEmpty(cityName))
            {
                cityName = "New City";
            }

            if (!string.Equals(m_LoadedCityName, cityName, StringComparison.Ordinal))
            {
                LoadCity(cityName);

                // 断言②：`ResetAll` / `ImportState` 会把「时钟就绪」复位 —— 读档、换城、新城的
                // **同一拍**必须立刻重推一次时钟（幂等），否则整拍之后的闸门与快照都会落在
                // 「未连接游戏时钟」上，而且下一次推入还要再等一整拍。
                ExchangeClockBridge.PushClock(m_TimeSystem);
            }

            m_LastTickIndex = tickIndex;

            // 契约 §十 v1.4：把突发事件模式与当日概率推入领域层（每 tick，改设置立即生效）。
            // 契约 §十二 v1.7：估值上界（立即生效）+ 一次性估值回归（幂等）。
            ExchangeStore.SetMaxValuationMultiple(
                setting == null ? 10d : setting.MaxValuationMultiple);

            // 契约 §十二 v2.0：锚放松参数（立即生效）。放松倍数 1 ⇒ 永久封顶；放松速度 0 ⇒ 不随时间放松。
            // 契约 §十二 v2.3：**旧存档兼容** —— 这两个设置项是本版本新加的，
            // 老存档反序列化出来是 0，若直接使用会被夹成「倍数 1 ⇒ 硬上限=上界」，
            // 进而把高于上界的旧价强行拉低（实测 -99.98%）✗。
            // 因此 0 / 负数一律视为「未设置」⇒ 回落到默认值（速度 2%/日、倍数 4）。
            double relaxPerDay = setting == null || setting.AnchorRelaxPercentPerDay <= 0f
                ? 0.02d
                : setting.AnchorRelaxPercentPerDay / 100d;
            double relaxMultiple = setting == null || setting.AnchorMaxRelaxMultiple <= 0
                ? 4d
                : setting.AnchorMaxRelaxMultiple;
            ExchangeStore.SetAnchorRelaxation(relaxPerDay, relaxMultiple);
            ExchangeStore.ConfigureValuationRepair(
                setting == null || setting.RepairOvervaluedOnLoad);
            ExchangeStore.RepairOvervaluedAssets();

            // 契约 §十八 v2.5：市银行设置（每 tick 推入 ⇒ 改设置立即生效；越界由 Normalize 夹取）。
            ExchangeStore.SetCityBankSettings(
                setting == null || setting.CityBankEnabled,
                setting == null ? 1.5d : setting.BankDepositRateBasePercent,
                setting == null ? 6d : setting.BankLoanRateBasePercent,
                setting == null ? 3d : setting.BankCreditSpreadPercent,
                // A009 审查（P9）：兜底默认值与 Setting 声明 / SetDefaults 的 0.5 保持同源
                //（旧兜底 0.25 会让 Setting.Current 恰为空的极短窗口里授信强度腰斩）。
                setting == null ? 0.5d : setting.BankCreditLimitFactor,
                setting == null || setting.BankAccrueDaily);

            // 契约 §二十 v2.7：市债券设置（每 tick 推入 ⇒ 立即生效；越界由 Normalize 夹取）。
            ExchangeStore.SetCityBondSettings(
                setting == null || setting.CityBondEnabled,
                setting == null ? 4d : setting.BondCouponBasePercent,
                setting == null ? 4d : setting.BondCouponCreditSpreadPercent,
                setting == null ? 360 : setting.BondTermDays,
                setting == null ? 0.5d : setting.BondIssueCapFactor,
                setting != null && setting.BondAutoRenew);
            ExchangeStore.SetCityBondAutoIssue(setting == null || setting.BondAutoIssue);
            ExchangeStore.SetBondCitizenParticipation(setting == null ? 0.5d : setting.BondCitizenParticipation);

            // 市民贷款 + 违约拍卖（契约 §二十三 v3.0）：每 tick 推入。
            ExchangeStore.SetCitizenLoanSettings(
                setting == null || setting.CitizenLoanEnabled,
                setting == null ? 8d : setting.LoanInterestPercent,
                setting == null ? 90 : (int)setting.LoanTermDays,
                setting == null ? 5d : setting.LoanPenaltyPercent,
                setting == null ? 15 : setting.LoanGraceDays,
                setting != null && setting.LoanRequireApproval,
                setting == null ? 0.05d : setting.LoanLendingFactor);
            // 设置层拿不到时回落**产品默认**（玩家审批），而不是硬编码 0 = Auto ——
            // Auto 是直接放贷、不产生申请单，会让市银行永远看不到"市民申请贷款"。
            ExchangeStore.SetCitizenLoanApprovalMode(
                setting == null ? LoanApprovalMode.ProductDefault : setting.LoanApprovalMode);
            // 坏账核销（方案 A）：逾期 ≥ 该天数 ⇒ 强制核销并结清本轮贷款周期。
            // 默认 90；**0 = 关闭核销**（越界由 CitizenLoanSettings.Normalize 夹到 0–365）。
            ExchangeStore.SetCitizenLoanWriteOffDays(
                setting == null ? 90 : setting.LoanWriteOffDays);

            // 收购并购（契约 §二十四 v3.2）：每 tick 推入（只生成提案，绝不自动通过）。
            ExchangeStore.SetMergerSettings(
                setting == null || setting.MergerEnabled,
                setting == null || setting.MergerApprovalRequired,
                setting == null ? 5d : setting.MergerMinPremiumPercent,
                setting == null ? 15d : setting.MergerMaxPremiumPercent,
                setting == null ? 2 : setting.MergerMaxPending,
                setting == null ? 60 : setting.MergerCooldownDays,
                setting == null ? 7 : setting.MergerProposeIntervalDays);

            // 契约 §二十一 v2.9：龙虎榜设置（每 tick 推入；是否生效还要看交易时段限制）。
            ExchangeStore.SetLeaderboardSettings(
                setting == null || setting.LeaderboardEnabled,
                setting == null ? 7d : setting.LeaderboardChangePercent,
                setting == null ? 20d : setting.LeaderboardTurnoverPercent,
                setting == null ? 20d : setting.LeaderboardCumulativePercent,
                setting == null ? 10 : setting.LeaderboardKeepDays,
                setting == null ? 100000d : setting.LeaderboardPlayerSeatThreshold,
                setting == null ? 10 : setting.LeaderboardMaxRows);

            // 契约 §十二 v2.2：**删除了反向桥**。
            // 事故原因：CitizenFinanceBridge 会反方向构造 CitizenFlowSummary 并调 SetCitizenFlow，
            // 而它的快照拿不到 NetFlow（只能填 0）⇒ 一旦在 CI 推送**之后**写，就把 CI 推的
            // NetFlow 覆盖成 0 ⇒ cityMood 市民项归零、甚至被误判为 NOT-WIRED。
            // CI 的推送（CitizenFinance.ExchangeBridge.SetCitizenFlow）是**权威来源**，已确认可用 ✓，
            // 因此这里不再做任何反向写入。

            ExchangeStore.ConfigureMarketEvents(
                setting == null ? MarketEventMode.Random : setting.MarketEventMode,
                setting == null ? 0.15d : setting.MarketEventProbability);

            ExchangeOptions options = setting == null ? new ExchangeOptions() : setting.BuildOptions();
            // 市民 / 机构真实资金池（改造 A）：**系统模拟，运行时常开**，没有界面开关。
            // 即使设置层拿不到（setting == null）也必须开启 —— 否则这类玩家会静默失去资金池，
            // 表现成"市民又能凭空买了"（正是本次要修的那个缺陷）。
            options.CitizenCashEnabled = true;
            ExchangeStore.SetOptions(options);

            // ===== 交易时段闸门（契约 §八）=====
            // 时段设置与时钟**已经在 OnUpdate 开头无条件推入过**（见那里的注释：时钟不再受任何
            // early return / LoadCity / ResetAll 影响）。这里再推一次是**幂等**的保险：
            // 保证"进入行情推进"这一刻的闸门状态与快照读到的是同一个时钟。
            //
            // ⚠️ 口径不变：时钟**必须**取自 GetCurrentDateTime()（Hour/Minute/DayOfWeek），
            //    绝不能用 `TimeSystem.GetTimeOfDay()`（它返回累计天数，不是一天内的小时）。
            //    拿不到 DateTime 时的降级顺序在 ExchangeClockBridge 里（精确 → normalizedTime → 沿用上次）。
            ExchangeClockBridge.PushClock(m_TimeSystem);

            CityMetrics metrics = BuildMetrics(now, tickIndex, dayIndex);

            // ===== 行情推进诊断（契约 §十二 v2.2）=====
            // 回答"今天的涨跌主要来自哪一项"（fundamental / cityMood / noise / event / impact），
            // 并给出 aboveCap（≥ 上界，合法）与 anchoredLocked（真的被锚封住）。
            //
            // 节流规则：**每个会话前 3 条立即打印**（间隔 ≥1 游戏日），之后才走原来的 20 日节流。
            // 原因（实测）：20 游戏日 ≈ 24 真实小时 ⇒ 玩家整场只能看到加载时那 1 条，无法验证任何改动。
            if (dayIndex != m_LastMarketLogDay
                && (m_MarketLogCount < 3 || m_MarketLogDays > 0))
            {
                m_LastMarketLogDay = dayIndex;
                m_MarketLogCount += 1;
                if (m_MarketLogCount > 3)
                {
                    m_MarketLogDays = 5;   // Contract 12 v2.14: every 5 game days, not 20
                }

                // 之前这里**同一行写了两次**，等于每拍重复打印两次同样的行情摘要（日志里能直接看到重复行）。
                ModDiagnostics.Info(ExchangeStore.DescribeMarketDiagnostics(metrics, false, 3));
                TryLogLoanBook(metrics);

                // Contract 12 v2.12: the raw statistic values, so "fundamental=0" can be told apart
                // from "the statistics are genuinely zero".
                ModDiagnostics.Info("Stats: population=" + metrics.Population
                    + " tourists=" + metrics.TouristCount.ToString("0")
                    + " airPassengers=" + metrics.AirPassengers.ToString("0")
                    + " education=" + metrics.EducationCount.ToString("0")
                    + " | treasury=" + metrics.Treasury);
            }
            // 拆账兜底：钱包超过软上限（190 亿）的部分转入交易所账户；
            // 被游戏本体支出扣成负数时自动赎回补足。必须在 SyncExternalCash 之前，
            // 否则账户现金会滞后一个 tick，界面出现"现金 200 亿 + 交易所账户 N 亿"的重复计数。
            PlayerMoneyBridge.MaintainExchangeSplit(EntityManager, m_CitySystem);
            ExchangeStore.SyncExternalCash(PlayerMoneyBridge.GetMoney(EntityManager, m_CitySystem));
            // Contract 12 v2.15: one diagnostic at the moment the metrics first become usable.
            if (!s_MetricsReadyLogged && metrics != null && metrics.Population > 0L)
            {
                s_MetricsReadyLogged = true;
                ModDiagnostics.Info("Metrics ready: population=" + metrics.Population
                    + " education=" + metrics.EducationCount.ToString("0")
                    + " treasury=" + metrics.Treasury);
                ModDiagnostics.Info(ExchangeStore.DescribeMarketDiagnostics(metrics, false, 3));
            }

            ExchangeStore.ApplyCityTick(metrics, options);

            double pendingWalletDelta = ExchangeStore.ConsumePendingWalletDelta();
            if (Math.Abs(pendingWalletDelta) > 0.000001d)
            {
                PlayerMoneyBridge.ApplyDelta(EntityManager, m_CitySystem, pendingWalletDelta);
            }

            // 注意：这里**刻意不做逐 tick 的市值结算（mark-to-market）**。
            //
            // 早期版本每 15 秒就把浮动盈亏打进玩家余额，结果有两个严重问题：
            //   1. 玩家在"平仓"这一刻看不到盈亏到账（盈亏早已被一点点付掉，
            //      平仓时只剩未结算的零头 + 退还的保证金），与"卖出才结算"的预期不符；
            //   2. 行情回撤时会反向从玩家余额里扣钱，余额忽上忽下。
            // 现在改为只在平仓（或强制平仓）时一次性结算：
            // TradingEngine.ClosePosition 返回的 walletDelta = 退还保证金 + 全部盈亏 - 手续费，
            // 因此平仓按钮一按，盈亏就整笔进入城市资金。
            // 未结算盈亏仍通过 PreviewUnsettledPnl 展示在面板的"未结算"一栏。

            // 每个行情 tick 都落盘。
            // 实测行情 tick 间隔约 15 秒（一个游戏日约 72 分钟），而状态只有几 KB，
            // 这样即使游戏被强制结束（任务管理器、崩溃）也不会丢持仓与 K 线。
            // 原先只在“游戏日切换”时保存，等于约 72 分钟才写一次，
            // 期间退出游戏则持仓、成交与 K 线全部丢失。
            if (ExchangePersistence.IsSaveSuspended(cityName))
            {
                return;
            }

            ExchangePersistence.Save(cityName, ExchangeStore.ExportState());
        }

        protected override void OnDestroy()
        {
            if (!string.IsNullOrEmpty(m_LoadedCityName))
            {
                ExchangePersistence.Save(m_LoadedCityName, ExchangeStore.ExportState());
            }

            base.OnDestroy();
        }

        private void LoadCity(string cityName)
        {
            m_LoadedCityName = cityName;
            m_LastTickIndex = -1;

            ExchangeStateData state;
            LoadOutcome outcome = ExchangePersistence.TryLoad(cityName, out state);

            if (outcome == LoadOutcome.Loaded)
            {
                ExchangeStore.ImportState(state);
                ExchangeStore.SetCityName(cityName);
                ExchangePersistence.ResumeSaves();
                return;
            }

            if (outcome == LoadOutcome.FileMissing)
            {
                // A genuinely new city: starting from scratch is correct here.
                PlayerMoneyBridge.ResetRemainder();
                ExchangeStore.ResetAll(0d);
                ExchangeStore.SetCityName(cityName);
                ExchangePersistence.ResumeSaves();
                return;
            }

            // Contract 28 v1.0: the file existed but could not be used. Wiping the store here used
            // to destroy the player progress permanently, because the next tick saved the empty
            // state over the good file. Keep what we have and stop saving instead.
            ExchangePersistence.SuspendSaves(cityName);
            ExchangeStore.SetCityName(cityName);
            ModDiagnostics.Info("读档失败，已暂停落盘以保护原文件：" + cityName
                + "（持仓与资金保持当前值，不会被空状态覆盖）");
        }

        private CityMetrics BuildMetrics(DateTime now, int tickIndex, int dayIndex)
        {
            CityMetrics metrics = new CityMetrics();
            metrics.TickIndex = tickIndex;
            metrics.DayIndex = dayIndex;
            metrics.Population = StatisticLong(StatisticType.Population);
            metrics.HouseholdWealth = StatisticLong(StatisticType.HouseholdWealth);
            metrics.CommercialTaxableIncome = StatisticLong(StatisticType.CommercialTaxableIncome);
            metrics.IndustrialTaxableIncome = StatisticLong(StatisticType.IndustrialTaxableIncome);
            metrics.OfficeTaxableIncome = StatisticLong(StatisticType.OfficeTaxableIncome);
            metrics.OfficeTaxableIncomeStat = metrics.OfficeTaxableIncome;
            metrics.TouristCount = StatisticLong(StatisticType.TouristCount);
            // ===== 贸易/货运口径（修正）=====
            // StatisticType.Trade 在本游戏的当前采样窗口恒为 0（已用 IL 核对：
            // Game.City.StatisticType.Trade = 4 确实存在，但读出来就是 0）。
            // 继续用它会让 RawTrade 变成"看起来有兜底、实际永远为 0"的死字段，
            // 任何直接消费者都会静默失效（玩家日志里的 rawTrade=0 就是这么来的）。
            //
            // 现在统一采用**货运量口径**：CargoTotal = 卡车 + 火车 + 船 + 空运的货运统计之和。
            metrics.CargoTotal = StatisticLong(StatisticType.CargoCountTruck)
                + StatisticLong(StatisticType.CargoCountTrain)
                + StatisticLong(StatisticType.CargoCountShip)
                + StatisticLong(StatisticType.CargoCountAirplane);
            metrics.RawTrade = metrics.CargoTotal;   // ← 语义：**货运量**（保留字段名兼容既有因子）
            metrics.TradeSource = "Cargo";
            metrics.Trade = metrics.CargoTotal;
            metrics.Income = StatisticLong(StatisticType.Income);
            metrics.Expense = StatisticLong(StatisticType.Expense);
            metrics.Treasury = m_CitySystem == null ? 0L : m_CitySystem.moneyAmount;

            // ===== CS1 股票系统所需的统计项 =====
            metrics.AirPassengers = StatisticLong(StatisticType.PassengerCountAirplane);
            metrics.CruisePassengers = StatisticLong(StatisticType.PassengerCountShip);
            metrics.CrimeRate = StatisticLong(StatisticType.CrimeRate);
            metrics.HealthLevel = StatisticLong(StatisticType.HealthLevel);
            // 「教育基金」的行情驱动。CS2 的 EducationCount 量纲未明确，
            // 领域层以变化率评分消费该值，因此这里直接传原始统计量即可。
            metrics.EducationCount = StatisticLong(StatisticType.EducationCount);
            metrics.CargoTruckCount = StatisticLong(StatisticType.CargoCountTruck);

            // 办公税收入取自预算系统：CS1 的税率加成就是加在办公楼税收上的。
            // 注意：预算系统为月度口径，加成结算时会折算为日均。
            try
            {
                metrics.OfficeTaxIncome = m_BudgetSystem.GetIncome(IncomeSource.TaxOffice);
                metrics.BudgetMonthlyIncome = m_BudgetSystem.GetTotalIncome();
                metrics.BudgetMonthlyExpense = m_BudgetSystem.GetTotalExpenses();

                // CS2 的 Commercial / Industrial / OfficeTaxableIncome 统计项在部分存档中
                // 恒为 0，会让工业、商业、办公收入这几个行情因子一直失去信号。
                // 预算系统提供了分类税收收入，作为这些统计项的等价替代。
                if (metrics.CommercialTaxableIncome <= 0d)
                {
                    metrics.CommercialTaxableIncome = m_BudgetSystem.GetIncome(IncomeSource.TaxCommercial);
                }

                if (metrics.IndustrialTaxableIncome <= 0d)
                {
                    metrics.IndustrialTaxableIncome = m_BudgetSystem.GetIncome(IncomeSource.TaxIndustrial);
                }

                if (metrics.OfficeTaxableIncome <= 0d)
                {
                    metrics.OfficeTaxableIncome = m_BudgetSystem.GetIncome(IncomeSource.TaxOffice);
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.Info("Budget read failed: " + exception.Message);
                metrics.OfficeTaxIncome = 0d;
                metrics.BudgetMonthlyIncome = 0d;
                metrics.BudgetMonthlyExpense = 0d;
            }

            try
            {
                // 游戏一年 12 个月（CS2 的日历一年只有 12 天），
                // 用于把预算金额按采集到的月长换算。
                metrics.DaysPerYear = m_TimeSystem.daysPerYear;
                metrics.DaysPerMonth = Math.Max(1d, m_TimeSystem.daysPerYear / 12d);
            }
            catch
            {
                metrics.DaysPerYear = 12d;
                metrics.DaysPerMonth = 1d;
            }

            try
            {
                metrics.UnemploymentRate = m_HouseholdDataSystem.UnemploymentRate;
                metrics.HomelessnessRate = m_HouseholdDataSystem.HomelessnessRate;
            }
            catch
            {
                metrics.UnemploymentRate = Math.Max(0d, 1d - SafeDivide(StatisticLong(StatisticType.WorkerCount), Math.Max(1L, metrics.Population)));
            }

            metrics.OfficeBuildingCount = SafeCount(m_OfficeQuery);
            metrics.PersonalCarCount = SafeCount(m_PersonalCarQuery);
            metrics.DeathcareBuildingCount = SafeCount(m_DeathcareQuery);
            CountIndustry(metrics);

            metrics.Liquidity = 0.55d + Math.Min(1d, metrics.OfficeBuildingCount / 8d) * 0.45d;
            return metrics;
        }

        /// <summary>
        /// 统计四类专业产业。同时使用两个数据源：
        /// 1) 专业化产业区（按区域 prefab 的 MapFeature 分类），每个折算 12 点进度；
        /// 2) 带资源标记的产业建筑（按 IndustrialProperty.m_Resources 分类），每座 1 点。
        /// 这样无论玩家用产业区工具还是产业区划，都能被正确识别。
        /// </summary>
        private void CountIndustry(CityMetrics metrics)
        {
            int farming = 0;
            int forestry = 0;
            int oil = 0;
            int ore = 0;
            int buildingTotal = 0;
            int buildingMatched = 0;

            try
            {
                NativeArray<IndustrialProperty> properties =
                    m_IndustrialQuery.ToComponentDataArray<IndustrialProperty>(Allocator.Temp);
                try
                {
                    buildingTotal = properties.Length;
                    for (int i = 0; i < properties.Length; i++)
                    {
                        Resource resource = properties[i].m_Resources;
                        bool matched = false;
                        if (HasAny(resource, Resource.Grain | Resource.Vegetables | Resource.Livestock | Resource.Cotton | Resource.Fish))
                        {
                            farming += 1;
                            matched = true;
                        }

                        if (HasAny(resource, Resource.Wood | Resource.Timber))
                        {
                            forestry += 1;
                            matched = true;
                        }

                        if (HasAny(resource, Resource.Oil | Resource.Petrochemicals))
                        {
                            oil += 1;
                            matched = true;
                        }

                        if (HasAny(resource, Resource.Ore | Resource.Coal | Resource.Stone | Resource.Minerals))
                        {
                            ore += 1;
                            matched = true;
                        }

                        if (matched)
                        {
                            buildingMatched += 1;
                        }
                    }
                }
                finally
                {
                    properties.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.Info("Industry building scan failed: " + exception.Message);
            }

            int farmingAreas = 0;
            int forestryAreas = 0;
            int oilAreas = 0;
            int oreAreas = 0;
            int areaTotal = 0;
            int areaNoFeature = 0;
            // 逐项记录每个区域的 MapFeature **原值**：这是判定"城市确实没有石油采掘区"
            // 还是"枚举/读取写错"的唯一依据（玩家日志里 oil=0 时需要它来定性）。
            System.Text.StringBuilder areaFeatures = new System.Text.StringBuilder();

            try
            {
                NativeArray<Entity> areas = m_ExtractorAreaQuery.ToEntityArray(Allocator.Temp);
                try
                {
                    areaTotal = areas.Length;
                    for (int i = 0; i < areas.Length; i++)
                    {
                        MapFeature feature;
                        if (!TryGetAreaFeature(areas[i], out feature))
                        {
                            areaNoFeature += 1;
                            if (areaFeatures.Length < 200)
                            {
                                areaFeatures.Append("-");
                                areaFeatures.Append(' ');
                            }

                            continue;
                        }

                        if (areaFeatures.Length < 200)
                        {
                            areaFeatures.Append(feature.ToString());
                            areaFeatures.Append(' ');
                        }

                        switch (feature)
                        {
                            case MapFeature.FertileLand:
                            case MapFeature.Fish:  // 渔业同属食品供给，计入农业信号
                                farmingAreas += 1;
                                break;
                            case MapFeature.Forest:
                                forestryAreas += 1;
                                break;
                            case MapFeature.Oil:
                                oilAreas += 1;
                                break;
                            case MapFeature.Ore:
                                oreAreas += 1;
                                break;
                        }
                    }
                }
                finally
                {
                    areas.Dispose();
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.Info("Industry area scan failed: " + exception.Message);
            }

            metrics.FarmingIndustryCount = farming + farmingAreas * kAreaWeight;
            metrics.ForestryIndustryCount = forestry + forestryAreas * kAreaWeight;
            metrics.OilIndustryCount = oil + oilAreas * kAreaWeight;
            metrics.OreIndustryCount = ore + oreAreas * kAreaWeight;

            if (m_IndustryLogDays > 0)
            {
                m_IndustryLogDays -= 1;
                ModDiagnostics.Info(string.Format(
                    "IndustryScan buildings={0} matched={1} (building-branch=UNAVAILABLE, area-only) areas={2} | "
                    + "farming={3}(b{4}+a{5}) forestry={6}(b{7}+a{8}) oil={9}(b{10}+a{11}) ore={12}(b{13}+a{14})",
                    buildingTotal,
                    buildingMatched,
                    areaTotal,
                    metrics.FarmingIndustryCount, farming, farmingAreas,
                    metrics.ForestryIndustryCount, forestry, forestryAreas,
                    metrics.OilIndustryCount, oil, oilAreas,
                    metrics.OreIndustryCount, ore, oreAreas));
            }
        }

        /// <summary>读取产业区 prefab 上的 MapFeature（FertileLand / Forest / Oil / Ore）。</summary>
        private bool TryGetAreaFeature(Entity area, out MapFeature feature)
        {
            feature = MapFeature.None;

            try
            {
                if (!EntityManager.HasComponent<PrefabRef>(area))
                {
                    return false;
                }

                PrefabRef prefabRef = EntityManager.GetComponentData<PrefabRef>(area);
                PrefabBase prefab = m_PrefabSystem.GetPrefab<PrefabBase>(prefabRef);
                if (prefab == null)
                {
                    return false;
                }

                ExtractorAreaData data;
                if (!m_PrefabSystem.TryGetComponentData<ExtractorAreaData>(prefab, out data))
                {
                    return false;
                }

                feature = data.m_MapFeature;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool HasAny(Resource value, Resource flags)
        {
            return (value & flags) != Resource.NoResource;
        }

        private int SafeCount(EntityQuery query)
        {
            try
            {
                return query.CalculateEntityCount();
            }
            catch
            {
                return 0;
            }
        }

        private long StatisticLong(StatisticType type)
        {
            // 契约 §十二 v2.11：**不再静默 catch 成 0** ✗（那会让所有因子恒 0 且无从诊断）。
            // 依次尝试 (Long,int) 与 (int,int)，arg ∈ {有效缓存, 0, 1, -1}；
            // **第一次失败打一条日志**（类型 + arg + 异常消息），之后同类不再刷屏。
            if (m_CityStatisticsSystem == null)
            {
                LogStatisticFailure(type, 0, "CityStatisticsSystem is null");
                return 0L;
            }

            int[] args;
            if (s_ValidStatisticArg != int.MinValue)
            {
                args = new int[] { s_ValidStatisticArg };
            }
            else
            {
                args = new int[] { 0, 1, -1 };
            }

            for (int a = 0; a < args.Length; a++)
            {
                int arg = args[a];

                try
                {
                    long value = m_CityStatisticsSystem.GetStatisticValueLong(type, arg);
                    s_ValidStatisticArg = arg;
                    return value;
                }
                catch (Exception ex)
                {
                    LogStatisticFailure(type, arg, "GetStatisticValueLong: " + ex.Message);
                }

                try
                {
                    long value = m_CityStatisticsSystem.GetStatisticValue(type, arg);
                    s_ValidStatisticArg = arg;
                    return value;
                }
                catch (Exception ex)
                {
                    LogStatisticFailure(type, arg, "GetStatisticValue: " + ex.Message);
                }
            }

            return 0L;
        }

        /// <summary>记录一次统计取值失败（**每个类型只打一条**，避免刷屏）。</summary>
        private void LogStatisticFailure(StatisticType type, int arg, string message)
        {
            if (!m_StatisticFailureLogged.Add(type))
            {
                return;
            }

            ModDiagnostics.Info("Statistic fail: type=" + type
                + " arg0=" + arg + " ex=" + message);
        }

        /// <summary>起作用的那组统计参数（int.MinValue = 还没验证过）。</summary>
        private static int s_ValidStatisticArg = int.MinValue;

        /// <summary>已经打过失败日志的统计类型（避免刷屏）。</summary>
        private readonly System.Collections.Generic.HashSet<StatisticType> m_StatisticFailureLogged =
            new System.Collections.Generic.HashSet<StatisticType>();

        private static double SafeDivide(double numerator, double denominator)
        {
            return Math.Abs(denominator) < 0.0001d ? 0d : numerator / denominator;
        }
    }
}
