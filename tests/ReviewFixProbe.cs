using System;
using System.Collections.Generic;
using FinanceExchange.Domain;

// A009 全项目审查（2026-11-29）：本轮修复的关键缺陷复现断言。
// 覆盖：
//   H1  融资利息现金不足挂账时，欠息不得对市民入账（旧实现全额入账 = 凭空印钱）；
//       平仓真实现金结清欠息时，经 AccruedInterestSettled 委托对市民入账。
//   M1  大宗锁仓与市价加仓合并成混合仓后，卖出非锁定部分不得消耗锁定量（限售穿透）；
//       强平允许卖穿锁定份额，超出非锁定部分才消耗锁定。
//   中1 市民 pending 分红 / 期权权利金 / 期权赔付三个在途累计器随存档往返（旧实现读档即蒸发）。
// 运行方式：由 DomainSmokeTests.Run() 接线调用（见 run-domain-tests.cmd 编译清单）。
internal static class ReviewFixProbe
{
    internal static int Pass;
    internal static int Fail;

    internal static void Run()
    {
        Console.WriteLine("Review fix probe: start");
        Scenario("accrued interest stays out of citizen pending until settled", TestAccruedInterestNotPaidEarly);
        Scenario("settled accrued interest reaches citizen pending on close", TestSettledInterestReachesCitizens);
        Scenario("locked quantity survives selling unlocked shares", TestLockedQuantityNotConsumed);
        Scenario("pending citizen income survives save round-trip", TestPendingRoundTrip);
        // A011 二轮（2026-11-29）：
        Scenario("overdue installments stop after maturity (no default wash-out)", TestOverdueInstallmentsStop);
        Scenario("accrued interest freezes after maturity (no 30-day rollback evaporation)", TestOverdueInterestFrozen);
        Scenario("manual loan applications are gated per game day", TestLoanApplicationDayGate);
        Scenario("city bond reissue is refused while holdings unsettled", TestBondReissueRefusedWithHoldings);
        Scenario("stale save with leftover disposals clears on heal tick", TestStaleDisposalsClearedOnHeal);
        Scenario("auction disposal decrements citizen value (no share resurrection)", TestAuctionDisposalSynchronizesValue);
        Console.WriteLine("Review fix probe passed: " + Pass.ToString()
            + ", failed: " + Fail.ToString());
    }

    private static void Scenario(string name, Action test)
    {
        try
        {
            test();
        }
        catch (Exception exception)
        {
            Fail++;
            Console.WriteLine("  FAIL  RF scenario " + name + ": " + exception.Message);
            Console.WriteLine("    stack: " + (exception.StackTrace ?? "<null>"));
        }
    }

    private static void Check(string label, bool condition)
    {
        if (condition)
        {
            Pass++;
        }
        else
        {
            Fail++;
            Console.WriteLine("  FAIL  RF " + label);
        }
    }

    private static void Check(string label, bool condition, string detail)
    {
        if (condition)
        {
            Pass++;
        }
        else
        {
            Fail++;
            Console.WriteLine("  FAIL  RF " + label + " — " + detail);
        }
    }

    private static bool Near(double left, double right, double tolerance)
    {
        return Math.Abs(left - right) <= tolerance;
    }

    // ==== 共用小基建（与 FundIntegrationProbe 同款的最小集） ====

    private static CityMetrics Metrics(int day)
    {
        CityMetrics metrics = new CityMetrics();
        metrics.TickIndex = day * 8;
        metrics.DayIndex = day;
        metrics.Population = 25000;
        metrics.Treasury = 0L;
        return metrics;
    }

    private static ExchangeOptions BuildOptions()
    {
        ExchangeOptions options = new ExchangeOptions();
        options.Fees = TradeFeeOptions.None;
        options.EnableUpkeep = false;
        options.EnableTaxBonus = false;
        options.CitizenCashEnabled = false;
        return options;
    }

    /// <summary>注入一只「现金不足以付息」的杠杆股票仓，并推进到日结。</summary>
    private static string SetupLeveragedPositionWithUnpayableInterest(out double expectedInterest)
    {
        ExchangeStore.ResetAll(1000d);
        ExchangeStore.SetCityName("Review Fix City");
        ExchangeStore.SetGameClock(1, 0);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCitizenFlow(new CitizenFlowSummary());
        ExchangeStore.ApplyCityTick(Metrics(0), BuildOptions());

        ExchangeStateData state = ExchangeStore.ExportState();
        string assetId = state.Assets.Count > 0 ? state.Assets[0].Id : string.Empty;
        // 伪造一只两融股票仓，参数按「活的过强平闸」设计（A009 探针）：
        // · Borrowed=5000 ⇒ 当日利息 ≈1.11 元 > Cash(1) ⇒ 命中「现金不足挂账」分支；
        // · 多仓担保比例 = 市值 ÷ (Borrowed+欠息)，Quantity=50000 且现价远大于
        //   0.13 ⇒ 担保比例 ≥ 200 ≫ 130%，不触强平。
        PositionStateData leveraged = new PositionStateData();
        leveraged.Id = "RF-LEV-1";
        leveraged.AssetId = assetId;
        leveraged.Side = PositionSide.Long;
        leveraged.Quantity = 50000;
        leveraged.EntryPrice = 10d;
        leveraged.Multiplier = 1d;
        leveraged.Leverage = 2d;
        leveraged.Margin = 10d;
        leveraged.OpenedTick = 0;
        leveraged.OpenedDay = 0;
        leveraged.IsStock = true;
        leveraged.Borrowed = 5000d;
        leveraged.AccruedInterest = 0d;
        state.Positions.Add(leveraged);
        state.Cash = 1d; // 现金不足以支付当日利息（但 Equity 充足不触强平）
        state.LastFinanceInterestDay = 0;
        state.DayIndex = 1;
        state.LastExchangeSettledDay = 0;
        state.MarketHalted = true;
        state.HaltReason = "Review fix probe";
        ExchangeStore.ImportState(state);
        ExchangeStore.SetGameClock(1, 0);

        // 期望利息 = Borrowed × 默认年利率 / 360（与 LeverageMarginRules 同源）
        expectedInterest = LeverageMarginRules.DailyInterest(5000d, LeverageMarginRules.kFinanceRatePercent);

        // AdvanceDay：推进日结（含 SettleFinanceInterest）
        ExchangeStateData dayState = ExchangeStore.ExportState();
        dayState.DayIndex = 2;
        dayState.LastExchangeSettledDay = 1;
        dayState.LastFinanceInterestDay = 1;
        dayState.TickIndex = 16;
        ExchangeStore.ImportState(dayState);
        ExchangeStore.ApplyCityTick(Metrics(2));

        return "RF-LEV-1";
    }

    // ==== H1：挂账欠息不得提前进市民 pending ====

    private static void TestAccruedInterestNotPaidEarly()
    {
        double expectedInterest;
        SetupLeveragedPositionWithUnpayableInterest(out expectedInterest);

        ExchangeStateData settled = ExchangeStore.ExportState();
        PositionStateData position = FindPosition(settled, "RF-LEV-1");
        Check("RF H1 interest accrues into position when cash is short",
            position != null && position.AccruedInterest.HasValue
            && Near(position.AccruedInterest.Value, expectedInterest, 0.01d));

        double pending = settled.CitizenCash != null
            ? (settled.CitizenCash.PendingDividendIncome ?? 0d)
            : 0d;
        Check("RF H1 accrued interest NOT queued to citizens early",
            Near(pending, 0d, 0.000001d),
            "挂账利息仍全额进入了市民 pending（旧 H1 行为）");
    }

    // ==== H1：平仓结清欠息后，经委托对市民入账 ====

    private static void TestSettledInterestReachesCitizens()
    {
        double expectedInterest;
        string positionId = SetupLeveragedPositionWithUnpayableInterest(out expectedInterest);

        double walletDelta;
        string error;
        ExchangeStateData beforeClose = ResumeMarketAndExport();
        PositionStateData position = FindPosition(beforeClose, positionId);
        Check("RF H1 close precheck position exists", position != null);

        // 玩家现金不足以付息 → 平仓会扣 walletDelta（releasedInterest 等）失败？不会：
        // ClosePosition 内部挂单不要求充值，钱包侧在 UI 层结算；引擎层平仓直接成功。
        bool closed = ExchangeStore.ClosePosition(positionId, position.Quantity,
            out walletDelta, out error);
        Check("RF H1 close succeeds", closed, "平仓失败: " + (error ?? "unknown"));

        ExchangeStateData afterClose = ExchangeStore.ExportState();
        double pendingAfter = afterClose.CitizenCash != null
            ? (afterClose.CitizenCash.PendingDividendIncome ?? 0d)
            : 0d;
        Check("RF H1 settled interest reaches citizen pending after close",
            Near(pendingAfter, expectedInterest, 0.02d),
            "平仓结清的欠息未对市民入账（found=" + pendingAfter.ToString("0.####")
            + " expected=" + expectedInterest.ToString("0.####") + "）");
    }

    // ==== M1：卖非锁定份额不消耗锁定量 ====

    private static void TestLockedQuantityNotConsumed()
    {
        TradingEngine engine = new TradingEngine(1000000d);
        double reported = 0d;
        engine.AccruedInterestSettled = amount => reported += amount;

        // 模拟「大宗接货 100 股全锁定 + 市价加仓 100 股合并」的混合仓：
        // Quantity=200, LockedQuantity=100, LockUntilDay=999（尚未到期）。
        Position mixed = new Position();
        mixed.Id = "RF-MIX-1";
        mixed.AssetId = "RF-ASSET";
        mixed.Side = PositionSide.Long;
        mixed.Quantity = 200;
        mixed.EntryPrice = 10d;
        mixed.Multiplier = 1d;
        mixed.Leverage = 1d;
        mixed.Margin = 0d;
        mixed.OpenedTick = 0;
        mixed.OpenedDay = 1;
        mixed.IsStock = true;
        mixed.Borrowed = 0d;
        mixed.AccruedInterest = 0d;
        mixed.LockedQuantity = 100;
        mixed.LockUntilDay = 999;
        engine.AddPosition(mixed);

        MarketAsset asset = new MarketAsset();
        asset.Id = "RF-ASSET";
        asset.Price = 10d;
        asset.Multiplier = 1d;
        // BestBid / BestAsk 是只读计算属性（价 ± 半点差）；本探针全部走
        // executionPriceOverride=10 显式注入，不依赖盘口。

        // 卖出 100 股（= Quantity - Locked，闸门应放行）：
        // 锁定量必须保持 100 —— 旧实现直减 closeQuantity 会把锁定量清零（限售穿透）。
        double walletDelta;
        string error;
        bool sold = engine.ClosePositionAtPrice("RF-MIX-1", 100, asset, 1, 2,
            FillAction.Close, TradeFeeOptions.None, 0d, false, 10d,
            out walletDelta, out error);
        Check("RF M1 selling unlocked shares succeeds", sold, "卖出非锁定份额被拒: " + (error ?? "unknown"));

        Position after = FindEnginePosition(engine, "RF-MIX-1");
        Check("RF M1 locked quantity preserved after unlocked sell",
            after != null && after.Quantity == 100 && after.LockedQuantity == 100,
            "卖出非锁定份额后锁定量被错误消耗（quantity=" + (after == null ? -1 : after.Quantity)
            + " locked=" + (after == null ? -1 : after.LockedQuantity) + "）");

        // 剩余 100 股全锁定：锁定期内继续卖出应被闸门拒绝。
        bool overSold = engine.ClosePositionAtPrice("RF-MIX-1", 1, asset, 1, 2,
            FillAction.Close, TradeFeeOptions.None, 0d, false, 10d,
            out walletDelta, out error);
        Check("RF M1 selling locked shares rejected during lock window", !overSold);

        // 强平允许卖穿锁定份额：LockedConsumed = closeQuantity - (Quantity - locked)。
        bool liquidated = engine.ClosePositionAtPrice("RF-MIX-1", 100, asset, 1, 2,
            FillAction.Liquidation, TradeFeeOptions.None, 0d, true, 10d,
            out walletDelta, out error);
        Check("RF M1 liquidation sells through locked shares", liquidated,
            "强平失败: " + (error ?? "unknown"));
        Check("RF M1 position fully closed by liquidation",
            FindEnginePosition(engine, "RF-MIX-1") == null);
        Check("RF M1 no accrued interest reported for zero-debt position",
            Near(reported, 0d, 0.000001d));
    }

    // ==== 中1：pending 在途金额随档往返 ====

    private static void TestPendingRoundTrip()
    {
        double expectedInterest;
        string positionId = SetupLeveragedPositionWithUnpayableInterest(out expectedInterest);

        // 让 pending 变为非零的真实通道：平仓结清欠息 → H1 委托 →
        // MarketEngine.QueueCitizenFinanceIncome（内部并入 m_PendingDividendIncome）。
        double walletDelta;
        string error;
        ExchangeStateData beforeClose = ResumeMarketAndExport();
        PositionStateData position = FindPosition(beforeClose, positionId);
        Check("RF C1 roundtrip precheck position exists", position != null);
        bool closed = ExchangeStore.ClosePosition(positionId, position.Quantity,
            out walletDelta, out error);
        Check("RF C1 roundtrip close succeeds", closed, "平仓失败: " + (error ?? "unknown"));

        ExchangeStateData saved = ExchangeStore.ExportState();
        double savedPending = saved.CitizenCash != null
            ? (saved.CitizenCash.PendingDividendIncome ?? 0d)
            : 0d;
        Check("RF C1 pending dividend exported non-zero",
            Near(savedPending, expectedInterest, 0.02d),
            "平仓结清的欠息未进 pending（found=" + savedPending.ToString("0.####") + "）");

        // 读档（ImportState 覆盖静态引擎）后再导出：pending 不得蒸发
        //（旧行为：三个 pending 累计器完全不进档，读档即归零）。
        ExchangeStore.ImportState(saved);
        ExchangeStateData reloaded = ExchangeStore.ExportState();
        double reloadedPending = reloaded.CitizenCash != null
            ? (reloaded.CitizenCash.PendingDividendIncome ?? 0d)
            : 0d;
        Check("RF C1 pending survives round-trip",
            Near(reloadedPending, savedPending, 0.000001d),
            "pending 在途金额在存档往返后丢失（saved=" + savedPending.ToString("0.####")
            + " reloaded=" + reloadedPending.ToString("0.####") + "）");
    }

    /// <summary>解除 Setup 拉起的市场停摆（ClosePosition 会拒绝 Halt 状态）并导出当前状态。</summary>
    private static ExchangeStateData ResumeMarketAndExport()
    {
        // 交易时段：默认 09:15 后开盘；Setup 已用 RegularSessions，这里把时钟拨到盘中。
        ExchangeStore.SetGameClock(2, 10 * 60); // day 2, 10:00（盘中）
        ExchangeStateData state = ExchangeStore.ExportState();
        state.MarketHalted = false;
        state.HaltReason = string.Empty;
        state.DayIndex = 2;
        state.LastExchangeSettledDay = 2;
        state.LastFinanceInterestDay = 3; // 防止解锁后同日再计一轮息
        state.TickIndex = 20;
        ExchangeStore.ImportState(state);
        return state;
    }

    private static TradingSessionSettings RegularSessions()
    {
        TradingSessionSettings sessions = new TradingSessionSettings();
        sessions.Enabled = true;
        sessions.CloseOnWeekends = false;
        sessions.MorningStart = TradingSessionRules.kDefaultMorningStart;
        sessions.MorningEnd = TradingSessionRules.kDefaultMorningEnd;
        sessions.AfternoonStart = TradingSessionRules.kDefaultAfternoonStart;
        sessions.AfternoonEnd = TradingSessionRules.kDefaultAfternoonEnd;
        return sessions;
    }

    private static PositionStateData FindPosition(ExchangeStateData state, string positionId)
    {
        if (state == null || state.Positions == null)
        {
            return null;
        }
        for (int i = 0; i < state.Positions.Count; i++)
        {
            if (state.Positions[i] != null
                && string.Equals(state.Positions[i].Id, positionId, StringComparison.OrdinalIgnoreCase))
            {
                return state.Positions[i];
            }
        }
        return null;
    }

    private static Position FindEnginePosition(TradingEngine engine, string positionId)
    {
        IList<Position> positions = engine.Positions;
        for (int i = 0; i < positions.Count; i++)
        {
            if (positions[i] != null
                && string.Equals(positions[i].Id, positionId, StringComparison.OrdinalIgnoreCase))
            {
                return positions[i];
            }
        }
        return null;
    }

    // =====================================================================
    // A011 二轮（2026-11-29）防回归探针
    // =====================================================================

    private static CityMetrics MetricsAt(int day, int tick, long treasury)
    {
        CityMetrics metrics = new CityMetrics();
        metrics.TickIndex = tick;
        metrics.DayIndex = day;
        metrics.Population = 25000;
        metrics.Treasury = treasury;
        return metrics;
    }

    /// <summary>
    /// A011 共用前置：放一笔贷款（Auto 模式、GraceDays=0、写销关闭）。
    /// termDays=31（期限故意不取 30 的倍数：到期日当天预提窗口恰好回卷到零头，
    /// 欠息会被覆盖归零——错开一天让「逾期后欠息非零」可被观测）。
    /// Day 0 富裕放贷；第一期到期日（Day 31）由各场景自行破产推进。
    /// </summary>
    private static double SetupOverdueLoan(bool requireApproval)
    {
        ExchangeStore.ResetAll(1000000d);
        ExchangeStore.SetCityName("Review Fix Loan City");
        ExchangeStore.SetGameClock(1, 0);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCitizenFlow(new CitizenFlowSummary());
        ExchangeStore.SetCitizenLoanSettings(true, 8d, 31, 5d, 0, requireApproval, 0.5d);
        ExchangeStore.SetCitizenLoanWriteOffDays(0);
        ExchangeStore.SetCitizenLoanApprovalMode(LoanApprovalMode.Auto);
        ExchangeStore.ApplyCityTick(MetricsAt(0, 0, 5000000L), BuildOptions());

        double principal = ExchangeStore.LoanPortfolio().PrincipalOutstanding;
        Check("RF A011 setup lends a loan", principal > 0d);
        return principal;
    }

    // ==== A011-M4：到期后分期立即停（违约本金不被逐期洗白） + A011-M1：欠息冻结 ====

    private static void TestOverdueInstallmentsStop()
    {
        double principal = SetupOverdueLoan(true);

        // Day 31 是到期日（当天不逾期）：破产付不出第一期 ⇒ 本金原地未动。
        ExchangeStore.ApplyCityTick(MetricsAt(31, 248, 0L), BuildOptions());
        double principalOverdue = ExchangeStore.LoanPortfolio().PrincipalOutstanding;
        Check("RF A011 M4 setup principal intact on maturity day",
            Near(principalOverdue, principal, 0.01d));

        // Day 32 起逾期；随后财政恢复（Day 60 是第二期分期日：旧实现会以充足
        // 财政继续逐期把违约本金扣光 —— 即「违约被分期洗白」）。
        ExchangeStore.ApplyCityTick(MetricsAt(32, 256, 0L), BuildOptions());
        Check("RF A011 M4 overdue principal still outstanding",
            ExchangeStore.LoanPortfolio().PrincipalOutstanding > 0.01d);

        ExchangeStore.ApplyCityTick(MetricsAt(60, 480, 5000000L), BuildOptions());
        Check("RF A011 M4 installments stop after maturity",
            Near(ExchangeStore.LoanPortfolio().PrincipalOutstanding, principal, 0.01d),
            "到期后分期仍在推进（违约本金被洗白）: "
                + ExchangeStore.LoanPortfolio().PrincipalOutstanding.ToString("0.##"));

        ExchangeStore.ApplyCityTick(MetricsAt(97, 776, 5000000L), BuildOptions());
        Check("RF A011 M4 principal frozen far past maturity",
            Near(ExchangeStore.LoanPortfolio().PrincipalOutstanding, principal, 0.01d),
            "到期两个多月后违约本金仍应保持冻结: "
                + ExchangeStore.LoanPortfolio().PrincipalOutstanding.ToString("0.##"));
    }

    private static void TestOverdueInterestFrozen()
    {
        SetupOverdueLoan(true);

        // Day 31 是到期日（不逾期，预提跑到窗口头）；Day 32 起逾期 ⇒ 欠息冻结。
        // Day 65 记基准值，再推到 Day 105（跨过 30 天预提窗口的回卷点）：
        // 旧实现会按新窗口重新覆盖（欠息蒸发）。
        ExchangeStore.ApplyCityTick(MetricsAt(31, 248, 0L), BuildOptions());
        ExchangeStore.ApplyCityTick(MetricsAt(32, 256, 0L), BuildOptions());
        double interest65;
        double interestOverdue = ExchangeStore.LoanPortfolio().InterestReceivable;
        Check("RF A011 M1 overdue interest exists", interestOverdue > 0d,
            "逾期后欠息为零（term=31 场景下窗口错开应给 >0 预提）: " + interestOverdue.ToString("0.####"));

        ExchangeStore.ApplyCityTick(MetricsAt(65, 520, 0L), BuildOptions());
        interest65 = ExchangeStore.LoanPortfolio().InterestReceivable;
        Check("RF A011 M1 interest frozen before window rollover",
            Near(interest65, interestOverdue, 0.01d),
            "欠息在窗口内被改动（overdue=" + interestOverdue.ToString("0.##")
                + " day65=" + interest65.ToString("0.##") + "）");

        ExchangeStore.ApplyCityTick(MetricsAt(105, 840, 0L), BuildOptions());
        double interest105 = ExchangeStore.LoanPortfolio().InterestReceivable;
        Check("RF A011 M1 interest does not evaporate across window rollover",
            Near(interest105, interest65, 0.01d),
            "跨 30 天窗口后欠息蒸发（day65=" + interest65.ToString("0.##")
                + " day105=" + interest105.ToString("0.##") + "）");
    }

    // ==== A011-M3：Manual 模式申请日界闸（同日至多 1 条） ====

    private static void TestLoanApplicationDayGate()
    {
        ExchangeStore.ResetAll(1000000d);
        ExchangeStore.SetCityName("Review Fix App Gate City");
        ExchangeStore.SetGameClock(1, 0);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCitizenFlow(new CitizenFlowSummary());
        ExchangeStore.SetCitizenLoanSettings(true, 8d, 90, 5d, 30, true, 0.5d);
        ExchangeStore.SetCitizenLoanApprovalMode(LoanApprovalMode.Manual);

        // 同一游戏日的第 1、2 拍：只允许产生 1 条申请
        ExchangeStore.ApplyCityTick(MetricsAt(50, 400, 5000000L), BuildOptions());
        int afterFirstTick = ExchangeStore.LoanApplications().Count;
        ExchangeStore.ApplyCityTick(MetricsAt(50, 401, 5000000L), BuildOptions());
        int afterSecondTick = ExchangeStore.LoanApplications().Count;
        Check("RF A011 M3 first tick of the day queues one application", afterFirstTick == 1);
        Check("RF A011 M3 same-day ticks must not queue another application",
            afterSecondTick == afterFirstTick && afterSecondTick == 1,
            "同一天第二拍又产生了申请（旧缺口：批量批准会放出 N 倍额度）: " + afterSecondTick);

        // 跨天再拍：新的一天可以再产生 1 条
        ExchangeStore.ApplyCityTick(MetricsAt(51, 402, 5000000L), BuildOptions());
        Check("RF A011 M3 next day queues exactly one more",
            ExchangeStore.LoanApplications().Count == 2);

        // 冷却期内（本轮贷款已批）不再产生 —— 用同一个 tick 验证冻结仍稳定
        ExchangeStore.ApplyCityTick(MetricsAt(51, 403, 5000000L), BuildOptions());
        Check("RF A011 M3 day gate stays closed within the same day",
            ExchangeStore.LoanApplications().Count == 2);
    }

    // ==== A011-M5：旧券有未兑付持仓时禁发新券（玩家持仓不被整券覆盖蒸发） ====

    private static void TestBondReissueRefusedWithHoldings()
    {
        ExchangeStore.ResetAll(1000000d);
        ExchangeStore.SetCityName("Review Fix Bond City");
        ExchangeStore.SetGameClock(1, 0);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCityBondSettings(true, 4d, 4d, 360, 0.5d, false);
        ExchangeStore.SetCityBondAutoIssue(false);
        ExchangeStore.ApplyCityTick(MetricsAt(0, 0, 5000000L), BuildOptions());

        double cap = ExchangeStore.BondIssueCap;
        Check("RF A011 M5 setup has cap", cap > 0d);
        Check("RF A011 M5 first issue succeeds",
            ExchangeStore.IssueBond(cap * 0.1d, 0) == CityBondStatus.Ok);
        Check("RF A011 M5 buy succeeds", ExchangeStore.BuyBond(1000d) == CityBondStatus.Ok);
        double holding = ExchangeStore.BondState().PlayerHolding;
        Check("RF A011 M5 player holds the bond", holding > 0.01d);

        Check("RF A011 M5 reissue refused while holdings unsettled",
            ExchangeStore.IssueBond(cap * 0.2d, 1) == CityBondStatus.BondNotSettled,
            "持有未兑付时再发新券未拒绝（旧缺陷：PlayerHolding 被整券覆盖蒸发）");

        // 卖光持仓后，发行恢复正常
        Check("RF A011 M5 sell back the holding",
            ExchangeStore.SellBond(holding) == CityBondStatus.Ok);
        Check("RF A011 M5 reissue allowed after settlement",
            ExchangeStore.IssueBond(cap * 0.2d, 2) == CityBondStatus.Ok);
    }

    // ==== A011-H4：旧档残留待处置队列在自愈拍被清（防已消灭主张二次清算） ====

    private static void TestStaleDisposalsClearedOnHeal()
    {
        ExchangeStore.ResetAll(1000000d);
        ExchangeStore.SetCityName("Review Fix Stale City");
        ExchangeStore.SetGameClock(1, 0);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCitizenFlow(new CitizenFlowSummary());
        ExchangeStore.ApplyCityTick(MetricsAt(0, 0, 5000000L), BuildOptions());

        // 伪造「旧版本遗留」的矛盾状态：本金早已清零，但 DueDay 停在正数、
        // 待处置队列还挂着一条旧主张。
        ExchangeStateData state = ExchangeStore.ExportState();
        Check("RF A011 H4 setup loan data exists", state.CitizenLoans != null);
        state.CitizenLoans.DueDay = 100;
        state.CitizenLoans.Portfolio.PrincipalOutstanding = 0d;
        PendingDisposal stale = new PendingDisposal();
        stale.CitizenId = "stale-defaulter";
        stale.OwedPrincipal = 500d;
        stale.OwedInterest = 30d;
        stale.OwedPenalty = 5d;
        state.CitizenLoans.PendingDisposals.Add(stale);
        ExchangeStore.ImportState(state);

        Check("RF A011 H4 leftover disposal imported",
            ExchangeStore.GetPendingDisposals().Count == 1);

        // 自愈拍：本金为零 ⇒ CompleteLoanCycleIfSettled 收口（stale-heal）⇒ 队列一并清空
        ExchangeStore.ApplyCityTick(MetricsAt(101, 808, 5000000L), BuildOptions());
        Check("RF A011 H4 stale disposals cleared on heal tick",
            ExchangeStore.GetPendingDisposals().Count == 0,
            "结清/自愈后旧主张仍残留队列（可被二次清算双花）");
        Check("RF A011 H4 stale due day healed",
            ExchangeStore.LoanDueDay == -1);
    }

    // ==== A011-H3：违约拍卖后市民持仓量与市值同减（股份不被引擎反推复活） ====

    private static void TestAuctionDisposalSynchronizesValue()
    {
        ExchangeStore.ResetAll(1000000d);
        ExchangeStore.SetCityName("Review Fix Auction City");
        ExchangeStore.SetGameClock(1, 0);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCitizenLoanSettings(true, 8d, 30, 5d, 0, false, 0.5d);
        ExchangeStore.SetCitizenLoanWriteOffDays(0);
        ExchangeStore.SetCitizenLoanApprovalMode(LoanApprovalMode.Auto);

        // 市民资金流：给一个真实持仓池（可拍卖市值 > 0）
        CitizenFlowSummary flow = new CitizenFlowSummary();
        flow.ParticipationRate = 0.5d;
        flow.NetFlow = 0.2d;
        flow.ActiveTraders = 15000;
        flow.TradingVolume = 800000d;
        flow.AwarenessIndex = 0.7d;
        flow.CitizenHoldingsValue = 24000000d;
        flow.Revision = 1;
        ExchangeStore.SetCitizenFlow(flow);
        for (int day = 0; day <= 28; day++)
        {
            // 放贷基数放大（Treasury 5e7）：让违约主张（≈本金×1.05）显著大于
            // 引擎每拍市民市值自适应的回补幅度，扣减信号不被噪声淹没。
            ExchangeStore.ApplyCityTick(MetricsAt(day, day * 8, day == 0 ? 50000000L : 0L), BuildOptions());
        }

        double principal = ExchangeStore.LoanPortfolio().PrincipalOutstanding;
        Check("RF A011 H3 setup lends a loan", principal > 0d);
        double heldBefore = TotalCitizenHeldQuantity();
        Check("RF A011 H3 citizens hold shares", heldBefore > 0d);

        // Day 30 破产付不出第一期（当天不逾期），Day 31 逾期 + GraceDays=0 +
        // RequireApproval=false ⇒ 自动拍卖在下一拍落地。
        ExchangeStore.ApplyCityTick(MetricsAt(30, 240, 0L), BuildOptions());
        ExchangeStore.ApplyCityTick(MetricsAt(31, 248, 0L), BuildOptions());

        double heldAfterAuction = TotalCitizenHeldQuantity();
        Check("RF A011 H3 auction sells citizen collateral (quantity drops)",
            heldAfterAuction < heldBefore * 0.999d,
            "拍卖未扣减市民持仓（before=" + heldBefore.ToString("0.##")
                + " after=" + heldAfterAuction.ToString("0.##") + "）");

        // 旧缺陷的「复活」形态：只扣 Quantity 时，引擎下一拍用未扣减的市值反推
        //（Quantity = Value / Price）⇒ 一拍内回到拍卖前的量（缺口 100% 回填）。
        // 修复后量与市值同步扣减，反推基础就是扣减后的值：一拍内的回填只应来自
        // 市民资金池对目标市值的缓慢自适应（远小于缺口的一半）。
        ExchangeStore.ApplyCityTick(MetricsAt(32, 256, 0L), BuildOptions());
        double heldAfterOneTick = TotalCitizenHeldQuantity();
        double gap = heldBefore - heldAfterAuction;
        double refill = heldAfterOneTick - heldAfterAuction;
        Check("RF A011 H3 citizen shares do not resurrect within one tick",
            refill <= gap * 0.5d,
            "拍卖后一拍回填超过缺口一半（复活特征）：gap=" + gap.ToString("0.##")
                + " refill=" + refill.ToString("0.##"));

        for (int day = 33; day <= 35; day++)
        {
            ExchangeStore.ApplyCityTick(MetricsAt(day, day * 8, 0L), BuildOptions());
        }

        double heldAfterTicks = TotalCitizenHeldQuantity();
        Check("RF A011 H3 consecutive ticks refill only gradually",
            heldAfterTicks < heldBefore * 0.999d,
            "连续数拍回填至原位（复活性恢复）: before=" + heldBefore.ToString("0.##")
                + " after=" + heldAfterTicks.ToString("0.##") + ")");
    }

    private static double TotalCitizenHeldQuantity()
    {
        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        double total = 0d;
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            if (snapshot.Assets[i] != null)
            {
                total += snapshot.Assets[i].CitizenHoldingQuantity;
            }
        }

        return total;
    }
}
