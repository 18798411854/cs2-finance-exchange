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
}
