using ExchangeExtension.Domain;
using System;
using System.Collections.Generic;

/// <summary>
/// Domain-layer smoke tests for the ExchangeExtension sub-project.
///
/// These compile the files under src\Domain ONLY - no Unity, no game assemblies -
/// so business rules can be verified in a second without launching the game.
/// Run via tests\run-domain-tests.cmd.
/// </summary>
public static class DomainSmokeTests
{
    private static int s_Assertions;

    public static int Main()
    {
        // The Chinese Windows console codepage cannot render localized .NET
        // exception messages, which makes failures unreadable. Force UTF-8.
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch
        {
            // Redirected streams may refuse the encoding change; ignore.
        }

        try
        {
            Run();
            Console.WriteLine("Domain smoke tests passed: " + s_Assertions);
            return 0;
        }
        catch (Exception exception)
        {
            Console.WriteLine("FAILED after " + s_Assertions + " assertions: " + exception.Message);
            return 1;
        }
    }

    private static void Run()
    {
        Step("Clamp", TestClamp);
        Step("SmoothDelta", TestSmoothDelta);
        Step("Accumulate", TestAccumulate);
        Step("Normalize", TestNormalize);
        Step("IsActive", TestIsActive);
        Step("StoreLifecycle", TestStoreLifecycle);
        Step("BridgeDegradation", TestBridgeDegradation);
        Step("StateRoundTrip", TestStateRoundTrip);

        // ===== 金融监管（REGULATION-CONTRACT §1..§5）=====
        Step("InflationIndex", TestInflationIndex);
        Step("InflationFlowAccumulation", TestInflationFlowAccumulation);
        Step("PriceLimitBlocking", TestPriceLimitBlocking);
        Step("CircuitBreaker", TestCircuitBreaker);
        Step("PolicyCatalog", TestPolicyCatalog);
        Step("PolicyIssueAndStacking", TestPolicyIssueAndStacking);
        Step("PolicyExpiryRollback", TestPolicyExpiryRollback);
        Step("AutoPolicy", TestAutoPolicy);
        Step("StampDutyAdjustment", TestStampDutyAdjustment);
        Step("LeverageCapAdjustment", TestLeverageCapAdjustment);
        Step("SuspendedAssets", TestSuspendedAssets);
        Step("ListingThreshold", TestListingThreshold);
        Step("ListingApproval", TestListingApproval);
        Step("ListedQuoteRevision", TestListedQuoteRevision);
        Step("ListingIdempotency", TestListingIdempotency);
        Step("RegulationStateRoundTrip", TestRegulationStateRoundTrip);
        Step("RegulationSnapshotContract", TestRegulationSnapshotContract);

        // ===== 契约 §1 v1.1：熔断下发 =====
        Step("HaltDispatch", TestHaltDispatch);

        // ===== 金融法规与投机倒把执法（FINANCIAL_LAW-CONTRACT）=====
        Step("LawCatalog", TestLawCatalog);
        Step("LawArticleToggles", TestLawArticleToggles);
        Step("SuspicionComponents", TestSuspicionComponents);
        Step("SuspicionFormula", TestSuspicionFormula);
        Step("LawWeights", TestLawWeights);
        Step("LawThreshold", TestLawThreshold);
        Step("Sentencing", TestSentencing);
        Step("Confiscation", TestConfiscation);
        Step("ConvictionList", TestConvictionList);
        Step("SentenceLifecycle", TestSentenceLifecycle);
        Step("ConvictionLimits", TestConvictionLimits);
        Step("LawDrainInflation", TestLawDrainInflation);
        Step("LawStateRoundTrip", TestLawStateRoundTrip);
        Step("PrisonEscort", TestPrisonEscort);
        Step("NameFormat", TestNameFormat);
        Step("PreRelease", TestPreRelease);
        Step("DebtDeath", TestDebtDeath);
        Step("TradingHoursBridge", TestTradingHoursBridge);
        Step("CurrencyFormat", TestCurrencyFormat);

        // ===== 风险警示名单的退市口径（「退市后界面不更新」回归）=====
        // 主模组有**两套**退市标记：RiskState（状态机）与 Delisted（底层停止交易）。
        // 并购退市只置后者、RiskState 仍是 0 ⇒ 只按 RiskState 显示就会把已退市公司当「正常」。
        Step("RiskMirrorDisplayState", TestRiskMirrorDisplayState);
        Step("RiskMirrorMergerDelisted", TestRiskMirrorMergerDelisted);
        Step("RiskMirrorVisibleActions", TestRiskMirrorVisibleActions);
        Step("RiskMirrorSummaryBucket", TestRiskMirrorSummaryBucket);
        Step("RiskMirrorRevisionBump", TestRiskMirrorRevisionBump);
        Step("RiskMirrorSnapshotCarriesDelisted", TestRiskMirrorSnapshotCarriesDelisted);
    }

    /// <summary>Runs one test case, printing its name first so a failure is easy to locate.</summary>
    private static void Step(string name, Action body)
    {
        Console.WriteLine("  ... " + name);
        body();
    }

    private static void TestClamp()
    {
        Assert(Math.Abs(ExtensionRules.Clamp(5d, 0d, 10d) - 5d) < 0.0001d, "Clamp should keep in-range values");
        Assert(Math.Abs(ExtensionRules.Clamp(-3d, 0d, 10d) - 0d) < 0.0001d, "Clamp should floor below-range values");
        Assert(Math.Abs(ExtensionRules.Clamp(99d, 0d, 10d) - 10d) < 0.0001d, "Clamp should cap above-range values");
        Assert(Math.Abs(ExtensionRules.Clamp(5d, 10d, 0d) - 5d) < 0.0001d, "Clamp should swap inverted bounds");
        Assert(Math.Abs(ExtensionRules.Clamp(double.NaN, 2d, 4d) - 2d) < 0.0001d, "Clamp should map NaN to the lower bound");
    }

    private static void TestSmoothDelta()
    {
        Assert(Math.Abs(ExtensionRules.SmoothDelta(10d, 1d) - 10d) < 0.0001d, "Smoothing 1 should pass the raw value through");
        Assert(Math.Abs(ExtensionRules.SmoothDelta(10d, 0d)) < 0.0001d, "Smoothing 0 should suppress the value");
        Assert(Math.Abs(ExtensionRules.SmoothDelta(10d, 0.25d) - 2.5d) < 0.0001d, "Smoothing should scale linearly");
        Assert(Math.Abs(ExtensionRules.SmoothDelta(10d, 5d) - 10d) < 0.0001d, "Smoothing above 1 should be clamped to 1");
        Assert(Math.Abs(ExtensionRules.SmoothDelta(double.NaN, 1d)) < 0.0001d, "NaN input should produce 0");
    }

    private static void TestAccumulate()
    {
        Assert(Math.Abs(ExtensionRules.Accumulate(1d, 2d) - 3d) < 0.0001d, "Accumulate should add the delta");
        Assert(Math.Abs(ExtensionRules.Accumulate(double.NaN, 2d) - 2d) < 0.0001d, "NaN current value should be treated as 0");
        Assert(ExtensionRules.Accumulate(1000000d, 1000000d) <= 1000000d, "Accumulate must stay within its clamp range");
    }

    private static void TestNormalize()
    {
        Assert(Math.Abs(ExtensionRules.Normalize(5d, 0d, 10d) - 0.5d) < 0.0001d, "Normalize should map to 0..1");
        Assert(Math.Abs(ExtensionRules.Normalize(-5d, 0d, 10d)) < 0.0001d, "Normalize should floor at 0");
        Assert(Math.Abs(ExtensionRules.Normalize(50d, 0d, 10d) - 1d) < 0.0001d, "Normalize should cap at 1");
        Assert(Math.Abs(ExtensionRules.Normalize(5d, 3d, 3d)) < 0.0001d, "Normalize must not divide by zero");
    }

    private static void TestIsActive()
    {
        Assert(ExtensionRules.IsActive(2d, 1d), "Value above the threshold should be active");
        Assert(!ExtensionRules.IsActive(0.5d, 1d), "Value below the threshold should be inactive");
        Assert(!ExtensionRules.IsActive(double.NaN, 1d), "NaN must never be active");
    }

    private static void TestStoreLifecycle()
    {
        int before = ModDiagnostics_Nothing();
        Assert(before == 0, "diagnostics helper should be a no-op placeholder");

        ExtensionStore.Reset("Test City");
        ExtensionSnapshot initial = ExtensionStore.BuildSnapshot();
        Assert(initial.CityName == "Test City", "Reset should store the city name");
        Assert(!initial.BridgeReady, "Bridge should start disconnected");
        Assert(Math.Abs(initial.Value) < 0.0001d, "Value should start at zero");
        Assert(initial.Enabled, "Extension should start enabled");

        // Without a bridge the tick must not invent data.
        ExtensionStore.SetSource(false, 1234d, 5d);
        ExtensionStore.ApplyTick(10, 20, 1d);
        ExtensionSnapshot standalone = ExtensionStore.BuildSnapshot();
        Assert(Math.Abs(standalone.Value) < 0.0001d, "Standalone ticks must not accumulate bridge data");
        Assert(!standalone.BridgeReady, "Bridge ready flag should stay false");
        Assert(standalone.SampleCount == 1, "An enabled tick should be counted even without a bridge");

        // With a bridge the raw change percent flows through the smoothing rule.
        ExtensionStore.SetSource(true, 1234d, 5d);
        ExtensionStore.ApplyTick(11, 20, 1d);
        ExtensionSnapshot linked = ExtensionStore.BuildSnapshot();
        Assert(linked.BridgeReady, "Bridge ready flag should follow SetSource");
        Assert(Math.Abs(linked.LastDelta - 5d) < 0.0001d, "Linked tick should carry the source change percent");
        Assert(Math.Abs(linked.Value - 5d) < 0.0001d, "Linked tick should accumulate the delta");
        Assert(linked.SampleCount == 2, "The second enabled tick should be counted as well");

        // Disabled ticks neither accumulate nor count.
        ExtensionStore.SetEnabled(false);
        ExtensionStore.ApplyTick(12, 20, 1d);
        ExtensionSnapshot disabled = ExtensionStore.BuildSnapshot();
        Assert(!disabled.Enabled, "Enabled flag should follow SetEnabled");
        Assert(Math.Abs(disabled.Value - 5d) < 0.0001d, "Disabled ticks must not change the value");
        Assert(disabled.SampleCount == 2, "Disabled ticks must not increment the sample count");

        // Revision must move so the UI system pushes a fresh snapshot.
        Assert(disabled.Revision > initial.Revision, "Revision should increase across operations");
    }

    private static void TestBridgeDegradation()
    {
        ExtensionStore.Reset("Bridge City");
        ExtensionStore.SetSource(true, 2000d, 1.5d);
        ExtensionSnapshot ready = ExtensionStore.BuildSnapshot();
        Assert(ready.BridgeReady, "Bridge should be ready after SetSource(true)");
        Assert(Math.Abs(ready.SourceIndexValue - 2000d) < 0.0001d, "Source index value should be kept");
        Assert(Math.Abs(ready.SourceIndexChangePercent - 1.5d) < 0.0001d, "Source change percent should be kept");

        ExtensionStore.SetSource(false, 2000d, 1.5d);
        ExtensionSnapshot lost = ExtensionStore.BuildSnapshot();
        Assert(!lost.BridgeReady, "Bridge should drop back to disconnected");
        Assert(Math.Abs(lost.SourceIndexValue) < 0.0001d, "Stale bridge values must be cleared, not shown as real data");
    }

    private static void TestStateRoundTrip()
    {
        ExtensionStore.Reset("Round Trip");
        ExtensionStore.SetSource(true, 1000d, 2d);
        ExtensionStore.ApplyTick(1, 2, 1d);
        ExtensionStore.ApplyTick(2, 2, 1d);

        ExtensionState exported = ExtensionStore.ExportState();
        Assert(exported != null, "ExportState should return a state");
        Assert(exported.CityName == "Round Trip", "Exported state should carry the city name");
        Assert(Math.Abs(exported.Value - 4d) < 0.0001d, "Exported state should carry the accumulated value");

        // Mutating the export must not affect the live store (defensive copy).
        exported.Value = -999d;
        Assert(Math.Abs(ExtensionStore.BuildSnapshot().Value - 4d) < 0.0001d, "ExportState must be a copy");

        ExtensionStore.Reset("Other City");
        ExtensionStore.ImportState(exported);
        ExtensionSnapshot restored = ExtensionStore.BuildSnapshot();
        Assert(Math.Abs(restored.Value + 999d) < 0.0001d, "ImportState should restore the exported values");
    }

    // =====================================================================
    // 金融监管：通胀度量（REGULATION-CONTRACT §5）
    // =====================================================================

    private static void TestInflationIndex()
    {
        // 基准：注入=回笼、或净注入为 0 → 指数恰好 100。
        Assert(Math.Abs(InflationRules.Index(100d, 100d, 50d) - 100d) < 0.0001d,
            "Index should be exactly 100 at the baseline");
        Assert(Math.Abs(InflationRules.Index(0d, 0d, 1d) - 100d) < 0.0001d,
            "Zero net flow should still yield the baseline index");

        // 净流入 300、分母 100 → 100 * (1 + 300 / 1200) = 125。
        Assert(Math.Abs(InflationRules.Index(300d, 0d, 100d) - 125d) < 0.0001d,
            "Index should be 100 * (1 + net / (base * 12))");
        Assert(Math.Abs(InflationRules.Index(0d, 300d, 100d) - 75d) < 0.0001d,
            "Drained liquidity should push the index below the baseline");

        // 分母保底 1。
        Assert(Math.Abs(InflationRules.Index(12d, 0d, 0d) - 200d) < 0.0001d,
            "A zero base must fall back to 1");

        // 夹在 [0, 500]。
        Assert(Math.Abs(InflationRules.Index(1000000d, 0d, 1d) - 500d) < 0.0001d,
            "Index must be clamped to 500");
        Assert(Math.Abs(InflationRules.Index(0d, 1000000d, 1d)) < 0.0001d,
            "Index must be clamped to 0");

        // 压力换算：normalize(index, 100, 300) * 100。
        Assert(Math.Abs(InflationRules.Pressure(100d)) < 0.0001d, "Baseline index means zero pressure");
        Assert(Math.Abs(InflationRules.Pressure(200d) - 50d) < 0.0001d, "Index 200 means half the pressure bar");
        Assert(Math.Abs(InflationRules.Pressure(300d) - 100d) < 0.0001d, "Index 300 means a full pressure bar");
        Assert(Math.Abs(InflationRules.Pressure(400d) - 100d) < 0.0001d, "Pressure must cap at 100");

        // 等级文案（契约 §5）。
        Assert(InflationRules.LevelFor(109d) == "温和", "Below 110 is mild");
        Assert(InflationRules.LevelFor(110d) == "偏高", "110 and above is elevated");
        Assert(InflationRules.LevelFor(149d) == "偏高", "Below 150 stays elevated");
        Assert(InflationRules.LevelFor(150d) == "严重", "150 and above is severe");
        Assert(InflationRules.LevelFor(219d) == "严重", "Below 220 stays severe");
        Assert(InflationRules.LevelFor(220d) == "恶性", "220 and above is runaway");
    }

    private static void TestInflationFlowAccumulation()
    {
        // 只累加正向增量：RealizedPnl 可能为负。
        Assert(Math.Abs(InflationRules.AccumulatePositiveFlow(100d, 40d, 70d) - 130d) < 0.0001d,
            "Positive deltas must accumulate");
        Assert(Math.Abs(InflationRules.AccumulatePositiveFlow(130d, 70d, 20d) - 130d) < 0.0001d,
            "Negative deltas must not reduce the injected total");
        Assert(Math.Abs(InflationRules.AccumulatePositiveFlow(130d, 70d, 70d) - 130d) < 0.0001d,
            "A flat delta must not change the injected total");
        Assert(Math.Abs(InflationRules.AccumulatePositiveFlow(double.NaN, 0d, 10d) - 10d) < 0.0001d,
            "NaN accumulation must be treated as 0");

        RegulationState state = new RegulationState();

        // 第一次采样只记基线，不产生流入（否则会把历史累计当成新注入）。
        RegulationEngine.UpdateInflation(state, 500d, 100d, 50d, 200d, 100d, true);
        Assert(Math.Abs(state.Injected) < 0.0001d, "The first sample must only record a baseline");
        Assert(Math.Abs(state.Drained) < 0.0001d, "The first sample must not drain");
        Assert(Math.Abs(state.Index - 100d) < 0.0001d, "The first sample keeps the baseline index");

        // 第二次采样：RealizedPnl 正向增量 100、TaxBonus 增量 25、服务费增量 10 → injected 135。
        // 税收增量 50 → drained 50；net = 135 - 50 = 85；index = 100 * (1 + 85 / 1200)。
        RegulationEngine.UpdateInflation(state, 600d, 125d, 60d, 250d, 100d, true);
        Assert(Math.Abs(state.Injected - 135d) < 0.0001d, "Injected should sum the positive deltas of all three sources");
        Assert(Math.Abs(state.Drained - 50d) < 0.0001d, "Drained should follow the collected-total delta");
        Assert(Math.Abs(state.Index - (100d * (1d + 85d / 1200d))) < 0.0001d, "Index should follow the contract formula");
        Assert(Math.Abs(state.RealizedPnlRaw - 600d) < 0.0001d, "The raw realized PnL should be kept for display");

        // 行情回撤（负增量）不减少 injected，但税收继续回笼。
        RegulationEngine.UpdateInflation(state, 300d, 125d, 60d, 350d, 100d, true);
        Assert(Math.Abs(state.Injected - 135d) < 0.0001d, "A drawdown must not reduce injected");
        Assert(Math.Abs(state.Drained - 150d) < 0.0001d, "Collected tax keeps accumulating while the market falls");

        // 桥接不可用时不得清零：指数只按已有口径重算。
        double before = state.Index;
        RegulationEngine.UpdateInflation(state, 0d, 0d, 0d, 0d, 100d, false);
        Assert(Math.Abs(state.Injected - 135d) < 0.0001d, "A lost bridge must not reset injected");
        Assert(state.Index > 0d, "A lost bridge must not zero the index");
        Assert(before > 0d, "Sanity: the previous index was positive");
    }

    // =====================================================================
    // 金融监管：涨跌停 / 熔断 / 停牌
    // =====================================================================

    private static void TestPriceLimitBlocking()
    {
        double previousClose = 100d;
        double limit = 10d;
        double limitUp = RegulationRules.LimitUp(previousClose, limit);
        double limitDown = RegulationRules.LimitDown(previousClose, limit);

        Assert(Math.Abs(limitUp - 110d) < 0.0001d, "Limit up should be previous close * 1.10");
        Assert(Math.Abs(limitDown - 90d) < 0.0001d, "Limit down should be previous close * 0.90");

        // 涨停：拒绝买入、允许卖出。
        Assert(!RegulationRules.CanBuy(false, 110d, limitUp, limitDown), "Buying at the limit up price must be refused");
        Assert(RegulationRules.CanSell(false, 110d, limitUp, limitDown), "Selling at the limit up price must be allowed");
        Assert(RegulationRules.CanBuy(false, 109.9d, limitUp, limitDown), "Buying below the limit up price must be allowed");

        // 跌停：拒绝卖出、允许买入。
        Assert(!RegulationRules.CanSell(false, 90d, limitUp, limitDown), "Selling at the limit down price must be refused");
        Assert(RegulationRules.CanBuy(false, 90d, limitUp, limitDown), "Buying at the limit down price must be allowed");

        // 停牌：买卖都不允许。
        Assert(!RegulationRules.CanBuy(true, 100d, limitUp, limitDown), "Suspended assets must refuse buys");
        Assert(!RegulationRules.CanSell(true, 100d, limitUp, limitDown), "Suspended assets must refuse sells");

        // 行情演化必须被夹在涨跌停之间。
        Assert(Math.Abs(RegulationRules.ClampToLimit(130d, previousClose, limit) - 110d) < 0.0001d,
            "Quotes above limit up must be clamped");
        Assert(Math.Abs(RegulationRules.ClampToLimit(70d, previousClose, limit) - 90d) < 0.0001d,
            "Quotes below limit down must be clamped");
        Assert(Math.Abs(RegulationRules.ClampToLimit(105d, previousClose, limit) - 105d) < 0.0001d,
            "In-range quotes must be untouched");
        Assert(Math.Abs(RegulationRules.ClampToLimit(105d, 0d, limit) - 105d) < 0.0001d,
            "A missing previous close must not clamp anything");

        // 异常交易警示：单笔名义金额超过市场深度的若干倍。
        Assert(RegulationRules.IsAbnormalOrder(10000d, 1000d, 1d), "A large order relative to depth is abnormal");
        Assert(!RegulationRules.IsAbnormalOrder(1000d, 1000d, 1d), "A small order is not abnormal");
        Assert(RegulationRules.IsAbnormalOrder(4000d, 1000d, 2.5d),
            "The crackdown policy must lower the alert threshold");
    }

    private static void TestCircuitBreaker()
    {
        Assert(Math.Abs(RegulationRules.CircuitBreakerDrop(-6d, 5d) - 6d) < 0.0001d,
            "A 6% drop must breach a 5% threshold");
        Assert(Math.Abs(RegulationRules.CircuitBreakerDrop(-4d, 5d)) < 0.0001d,
            "A 4% drop must not breach a 5% threshold");
        Assert(Math.Abs(RegulationRules.CircuitBreakerDrop(3d, 5d)) < 0.0001d,
            "A rising index never triggers the breaker");

        RegulationState state = new RegulationState();
        Assert(!state.CircuitBroken, "The breaker starts released");
        Assert(state.CircuitBrokenUntilDay == -1, "An idle breaker reports -1 until day");

        string expired;
        bool changed = RegulationEngine.Tick(state, 100, false, -6d, out expired);
        Assert(changed, "Breaching the threshold must change the state");
        Assert(state.CircuitBroken, "The breaker must trip on a 6% drop");
        Assert(state.CircuitBrokenUntilDay == 101, "The breaker must release on the next game day");
        Assert(RegulationEngine.Resolve(state).TradingHalted, "A tripped breaker must halt market-wide trading");

        // 同一天再次 tick 不得重复触发（幂等）。
        RegulationEngine.Tick(state, 100, false, -9d, out expired);
        Assert(state.CircuitBrokenUntilDay == 101, "Re-ticking the same day must not extend the breaker");

        // 到达解除日 → 自动解除。
        RegulationEngine.Tick(state, 101, true, 0d, out expired);
        Assert(!state.CircuitBroken, "The breaker must release on its release day");
        Assert(state.CircuitBrokenUntilDay == -1, "A released breaker reports -1 until day");

        // 政策可以加宽熔断阈值，从而抑制熔断。
        RegulationState widened = new RegulationState();
        widened.CircuitBreakerThreshold = 20d;
        RegulationEngine.Tick(widened, 10, false, -6d, out expired);
        Assert(!widened.CircuitBroken, "A widened threshold must not trip on a 6% drop");
    }

    private static void TestSuspendedAssets()
    {
        RegulationState state = new RegulationState();

        Assert(RegulationEngine.Suspend(state, "A1", "AAA", "异常波动", 30), "Suspending a fresh asset must succeed");
        Assert(!RegulationEngine.Suspend(state, "A1", "AAA", "再次", 30), "Suspending twice must be rejected");
        Assert(state.SuspendedAssets.Count == 1, "Only one suspension entry may exist per asset");

        SuspendedAssetEntry entry = RegulationEngine.FindSuspended(state, "A1");
        Assert(entry != null, "The suspension must be findable");
        Assert(entry.Reason == "异常波动", "The suspension reason must be kept");
        Assert(entry.DayIndex == 30, "The suspension day must be kept");

        Assert(RegulationEngine.SuspendedList(state).Count == 1, "The merged suspension list must contain the asset");
        Assert(RegulationEngine.Resume(state, "A1"), "Resuming a suspended asset must succeed");
        Assert(!RegulationEngine.Resume(state, "A1"), "Resuming twice must be rejected");
        Assert(RegulationEngine.SuspendedList(state).Count == 0, "The suspension list must be empty after resuming");

        RegulationEngine.RecordAlert(state, 1);
        RegulationEngine.RecordAlert(state, 2);
        Assert(state.AlertCount == 3, "Alerts must accumulate");
    }

    // =====================================================================
    // 金融监管：政策目录 / 发布 / 叠加 / 到期回滚 / 自动发布
    // =====================================================================

    private static void TestPolicyCatalog()
    {
        PolicyDefinition[] all = PolicyCatalog.All();
        Assert(all.Length == 12, "The catalog must contain exactly the 12 policies from the contract");

        string[] expected =
        {
            "rrr_cut", "rate_hike", "stamp_cut", "stamp_hike", "widen_limit", "tighten_limit",
            "margin_tighten", "margin_ease", "ipo_pause", "ipo_resume", "stabilization_fund",
            "speculation_crackdown"
        };

        for (int i = 0; i < expected.Length; i++)
        {
            PolicyDefinition definition = PolicyCatalog.Find(expected[i]);
            Assert(definition != null, "Policy id must exist verbatim: " + expected[i]);
            Assert(definition.DurationDays > 0, "Every policy needs a duration");
            Assert(definition.CooldownDays > 0, "Every policy needs a cooldown");
            Assert(!string.IsNullOrEmpty(definition.NameZh), "Every policy needs a Chinese name");
            Assert(!string.IsNullOrEmpty(definition.NameEn), "Every policy needs an English name");
            Assert(!string.IsNullOrEmpty(definition.SummaryZh), "Every policy needs a Chinese summary");
            Assert(definition.Direction == PolicyDirection.Loose
                || definition.Direction == PolicyDirection.Tight
                || definition.Direction == PolicyDirection.Neutral,
                "Direction must be loose/tight/neutral");
        }

        Assert(PolicyCatalog.Find("rrr_cut").Direction == PolicyDirection.Loose, "rrr_cut is loose");
        Assert(PolicyCatalog.Find("rate_hike").Direction == PolicyDirection.Tight, "rate_hike is tight");
        Assert(PolicyCatalog.Find("stamp_hike").Effect.StampDutyMultiplier > 1d, "stamp_hike raises stamp duty");
        Assert(PolicyCatalog.Find("stamp_hike").Effect.DrainPerTick > 0d, "stamp_hike must recover funds");
        Assert(PolicyCatalog.Find("stamp_cut").Effect.StampDutyMultiplier < 1d, "stamp_cut halves stamp duty");
        Assert(PolicyCatalog.Find("widen_limit").Effect.PriceLimitMultiplier > 1d, "widen_limit doubles the limit");
        Assert(PolicyCatalog.Find("tighten_limit").Effect.PriceLimitMultiplier < 1d, "tighten_limit halves the limit");
        Assert(PolicyCatalog.Find("margin_tighten").Effect.LeverageCapMultiplier < 1d, "margin_tighten lowers leverage");
        Assert(PolicyCatalog.Find("margin_ease").Effect.LeverageCapMultiplier > 1d, "margin_ease raises leverage");
        Assert(PolicyCatalog.Find("ipo_pause").Effect.PauseIpo, "ipo_pause closes the IPO window");
        Assert(PolicyCatalog.Find("ipo_resume").Effect.ResumeIpo, "ipo_resume opens the IPO window");
        Assert(PolicyCatalog.Find("stabilization_fund").Effect.DrainPerTick > 0d,
            "The stabilization fund must drain liquidity");
        Assert(PolicyCatalog.Find("speculation_crackdown").Effect.AlertMultiplier > 1d,
            "The crackdown must raise the alert rate");

        Assert(PolicyCatalog.Ids().Length == 12, "Ids() must mirror the catalog");
        Assert(!PolicyCatalog.Exists("does_not_exist"), "Unknown policy ids must not resolve");
        Assert(PolicyCatalog.Find(null) == null, "A null id must not resolve");
    }

    private static void TestPolicyIssueAndStacking()
    {
        RegulationState state = new RegulationState();
        string error;

        Assert(RegulationEngine.IssuePolicy(state, PolicyCatalog.WidenLimit, 1, "manual", out error),
            "Issuing a known policy must succeed");
        Assert(state.ActivePolicies.Count == 1, "One policy must be active");
        Assert(Math.Abs(RegulationEngine.Resolve(state).PriceLimitPercent - 20d) < 0.0001d,
            "widen_limit must double the 10% limit");

        // 同一政策重复发布 → 只刷新持续时间，不叠加效果。
        ActivePolicy active = RegulationEngine.FindActive(state, PolicyCatalog.WidenLimit);
        active.RemainingDays = 2;
        Assert(RegulationEngine.IssuePolicy(state, PolicyCatalog.WidenLimit, 5, "manual", out error),
            "Re-issuing the same policy must be accepted");
        Assert(state.ActivePolicies.Count == 1, "The same policy must never stack");
        Assert(active.RemainingDays == PolicyCatalog.Find(PolicyCatalog.WidenLimit).DurationDays,
            "Re-issuing must refresh the remaining duration");
        Assert(Math.Abs(RegulationEngine.Resolve(state).PriceLimitPercent - 20d) < 0.0001d,
            "Re-issuing must not double the effect again");

        // 第二项政策（收窄到 0.5 倍）→ 10 * 2 * 0.5 = 10。
        Assert(RegulationEngine.IssuePolicy(state, PolicyCatalog.TightenLimit, 6, "manual", out error),
            "A second policy must be accepted");
        Assert(state.ActivePolicies.Count == 2, "Two different policies may be active together");
        Assert(Math.Abs(RegulationEngine.Resolve(state).PriceLimitPercent - 10d) < 0.0001d,
            "Stacked limit policies must multiply");

        // 冷却：刚发布的政策在冷却期内不得再次手动发布（先移除让它变成"新发布"）。
        RegulationState cooldown = new RegulationState();
        Assert(RegulationEngine.IssuePolicy(cooldown, PolicyCatalog.StampCut, 10, "manual", out error),
            "The first issue must succeed");
        // 到期后进入冷却：把剩余天数清掉再 tick。
        RegulationEngine.FindActive(cooldown, PolicyCatalog.StampCut).RemainingDays = 1;
        string expired;
        RegulationEngine.Tick(cooldown, 11, true, 0d, out expired);
        Assert(expired == PolicyCatalog.StampCut, "The policy must expire");
        Assert(cooldown.ActivePolicies.Count == 0, "An expired policy must leave the active list");
        Assert(!RegulationEngine.IssuePolicy(cooldown, PolicyCatalog.StampCut, 12, "manual", out error),
            "A policy on cooldown must refuse a manual re-issue");
        Assert(!string.IsNullOrEmpty(error), "A cooldown refusal must explain itself");

        // 未知政策必须被拒绝且不改变状态。
        Assert(!RegulationEngine.IssuePolicy(cooldown, "nope", 12, "manual", out error),
            "Unknown policy ids must be refused");
        Assert(cooldown.ActivePolicies.Count == 0, "A refused policy must not appear");
    }

    private static void TestPolicyExpiryRollback()
    {
        RegulationState state = new RegulationState();
        string error;

        Assert(RegulationEngine.IssuePolicy(state, PolicyCatalog.StampHike, 1, "manual", out error),
            "Issuing stamp_hike must succeed");

        RegulationView view = RegulationEngine.Resolve(state);
        Assert(Math.Abs(view.StampDutyPercent - 0.1d) < 0.0001d,
            "stamp_hike must double the 0.05% default");
        Assert(view.DrainPerTick > 0d, "stamp_hike must expose a per-tick drain");

        // 政策带来的资金回笼会累加进 PolicyDrain（用于通胀 drained）。
        RegulationEngine.Tick(state, 2, true, 0d, out error);
        Assert(state.PolicyDrain > 0d, "An active draining policy must accumulate policy drain");

        // 到期：remainingDays 归零后条目被移除 → 效果**自动回滚**（因为每 tick 重算）。
        ActivePolicy active = RegulationEngine.FindActive(state, PolicyCatalog.StampHike);
        active.RemainingDays = 1;
        string expired;
        RegulationEngine.Tick(state, 3, true, 0d, out expired);
        Assert(expired == PolicyCatalog.StampHike, "Expiry must be reported");
        Assert(state.ActivePolicies.Count == 0, "The expired policy must be gone");
        Assert(Math.Abs(RegulationEngine.Resolve(state).StampDutyPercent - RegulationState.kDefaultStampDutyPercent) < 0.0001d,
            "Expiry must roll the stamp duty back to the base parameter");

        // 基础参数本体不应该被政策改写（回滚的正确性依赖这一点）。
        Assert(Math.Abs(state.StampDutyPercent - RegulationState.kDefaultStampDutyPercent) < 0.0001d,
            "Policy effects must never mutate the base parameters");

        // resetRegulation 恢复默认并清空政策。
        RegulationEngine.IssuePolicy(state, PolicyCatalog.WidenLimit, 9, "manual", out error);
        RegulationEngine.SetStampDuty(state, 1d);
        RegulationEngine.SetLeverageCap(state, 5d);
        RegulationEngine.ResetRegulation(state);
        Assert(state.ActivePolicies.Count == 0, "resetRegulation must clear the policies");
        Assert(Math.Abs(state.PriceLimitPercent - RegulationState.kDefaultPriceLimitPercent) < 0.0001d,
            "resetRegulation must restore the default price limit");
        Assert(Math.Abs(state.StampDutyPercent - RegulationState.kDefaultStampDutyPercent) < 0.0001d,
            "resetRegulation must restore the default stamp duty");
        Assert(Math.Abs(state.LeverageCap - RegulationState.kDefaultLeverageCap) < 0.0001d,
            "resetRegulation must restore the default leverage cap");
        Assert(state.CircuitBrokenUntilDay == -1, "resetRegulation must release the breaker");
    }

    private static void TestAutoPolicy()
    {
        string issuedId;
        string reason;

        // 通胀过高 → 自动上调印花税（>220 优先于加息）。
        RegulationState hot = new RegulationState();
        hot.Index = 250d;
        Assert(RegulationEngine.AutoIssue(hot, 10, out issuedId, out reason), "A hot index must trigger an auto policy");
        Assert(issuedId == PolicyCatalog.StampHike, "Above 220 the regulator must raise stamp duty first");
        Assert(!string.IsNullOrEmpty(reason), "The auto policy must explain itself");
        Assert(RegulationEngine.FindActive(hot, PolicyCatalog.StampHike) != null, "The auto policy must be active");

        // 同日不得再自动出台第二项。
        Assert(!RegulationEngine.AutoIssue(hot, 10, out issuedId, out reason), "Only one auto policy per day");
        Assert(issuedId == string.Empty, "No second policy id must be reported");

        // 通胀偏高（150..220）→ 自动加息。
        RegulationState warm = new RegulationState();
        warm.Index = 170d;
        Assert(RegulationEngine.AutoIssue(warm, 20, out issuedId, out reason), "An elevated index must trigger a policy");
        Assert(issuedId == PolicyCatalog.RateHike, "Between 150 and 220 the regulator must hike rates");

        // 通缩（<=95）→ 自动降准。
        RegulationState cold = new RegulationState();
        cold.Index = 90d;
        Assert(RegulationEngine.AutoIssue(cold, 30, out issuedId, out reason), "A cold index must trigger a policy");
        Assert(issuedId == PolicyCatalog.RrrCut, "Below 95 the regulator must cut the reserve requirement");

        // 温和区间（95..150）→ 不出手。
        RegulationState calm = new RegulationState();
        calm.Index = 120d;
        Assert(!RegulationEngine.AutoIssue(calm, 40, out issuedId, out reason), "A calm index must not trigger a policy");
        Assert(issuedId == string.Empty, "No policy id may be reported when nothing is issued");

        // 已经生效的政策不会被自动重复发布。
        RegulationState already = new RegulationState();
        already.Index = 250d;
        string error;
        RegulationEngine.IssuePolicy(already, PolicyCatalog.StampHike, 1, "manual", out error);
        Assert(!RegulationEngine.AutoIssue(already, 50, out issuedId, out reason),
            "An already active policy must not be auto-issued again");
    }

    // =====================================================================
    // 金融监管：印花税 / 杠杆上限 / 上市
    // =====================================================================

    private static void TestStampDutyAdjustment()
    {
        RegulationState state = new RegulationState();
        Assert(Math.Abs(state.StampDutyPercent - 0.05d) < 0.0000001d,
            "The default stamp duty must be 0.05% (two-way)");

        RegulationEngine.SetStampDuty(state, 0.1d);
        Assert(Math.Abs(state.StampDutyPercent - 0.1d) < 0.0000001d, "Stamp duty should accept a manual value");

        // 夹取：负数归零，超上限按上限。
        RegulationEngine.SetStampDuty(state, -5d);
        Assert(Math.Abs(state.StampDutyPercent) < 0.0000001d, "A negative stamp duty must clamp to zero");
        RegulationEngine.SetStampDuty(state, 1000d);
        Assert(Math.Abs(state.StampDutyPercent - RegulationRules.kMaxStampDutyPercent) < 0.0000001d,
            "Stamp duty must clamp to its maximum");
    }

    private static void TestLeverageCapAdjustment()
    {
        RegulationState state = new RegulationState();
        Assert(Math.Abs(state.LeverageCap - 20d) < 0.0000001d, "The default leverage cap must be 20x");

        RegulationEngine.SetLeverageCap(state, 5d);
        Assert(Math.Abs(state.LeverageCap - 5d) < 0.0000001d, "The leverage cap should accept a manual value");
        RegulationEngine.SetLeverageCap(state, 0.1d);
        Assert(Math.Abs(state.LeverageCap - RegulationRules.kMinLeverageCap) < 0.0000001d,
            "The leverage cap must never go below 1x");

        string error;
        RegulationEngine.IssuePolicy(state, PolicyCatalog.MarginTighten, 1, "manual", out error);
        Assert(Math.Abs(RegulationEngine.Resolve(state).LeverageCap - RegulationRules.kMinLeverageCap) < 0.0001d,
            "margin_tighten must halve the capped base");

        RegulationState eased = new RegulationState();
        RegulationEngine.IssuePolicy(eased, PolicyCatalog.MarginEase, 1, "manual", out error);
        Assert(Math.Abs(RegulationEngine.Resolve(eased).LeverageCap - 30d) < 0.0001d,
            "margin_ease must raise the 20x default by 1.5x");
    }

    private static void TestListingThreshold()
    {
        Assert(ListingSystem.kDefaultThreshold == 200, "The IPO threshold default must be 200 worker slots");
        Assert(!ListingSystem.IsEligible(199, 200), "199 worker slots is below the default threshold");
        Assert(ListingSystem.IsEligible(200, 200), "200 worker slots meets the default threshold");
        Assert(ListingSystem.IsEligible(500, 200), "A larger company clearly qualifies");
        Assert(!ListingSystem.IsEligible(10, 0),
            "A zero threshold must fall back to the default threshold (not open the gate)");
        Assert(ListingSystem.IsEligible(200, 0), "The fallback threshold must still admit 200 worker slots");

        Assert(ListingSystem.ReasonFor(200, 200) == string.Empty, "An eligible company needs no reason text");
        Assert(!string.IsNullOrEmpty(ListingSystem.ReasonFor(50, 200)), "An ineligible company must explain why");

        // 规模评估：同一规模必须得到同一个价格/深度/波动（可复现）。
        Assert(Math.Abs(ListingSystem.SuggestedPrice(400) - ListingSystem.SuggestedPrice(400)) < 0.0000001d,
            "The suggested price must be deterministic");
        Assert(ListingSystem.SuggestedPrice(800) > ListingSystem.SuggestedPrice(200),
            "A bigger company must suggest a higher issue price");
        Assert(ListingSystem.SuggestedVolatility(800) < ListingSystem.SuggestedVolatility(200),
            "A bigger company must be less volatile");
        Assert(ListingSystem.SuggestedDepth(800) > ListingSystem.SuggestedDepth(200),
            "A bigger company must suggest more depth");

        // companyId 稳定：同一实体序号永远得到同一个 id。
        Assert(ListingSystem.CompanyIdFor(1234) == ListingSystem.CompanyIdFor(1234),
            "The company id must be stable for a given entity index");
        Assert(ListingSystem.CompanyIdFor(1234) != ListingSystem.CompanyIdFor(1235),
            "Different entities must get different company ids");

        // T-20261104-364「点击定位」的 id 逆运算：往返一致 + 非法输入一律 -1（不抛异常）。
        Assert(ListingSystem.EntityIndexFromCompanyId(ListingSystem.CompanyIdFor(1234)) == 1234,
            "EntityIndexFromCompanyId must invert CompanyIdFor");
        Assert(ListingSystem.EntityIndexFromCompanyId(ListingSystem.CompanyIdFor(0)) == 0,
            "Entity index 0 round-trips through the company id");
        Assert(ListingSystem.EntityIndexFromCompanyId(ListingSystem.CompanyIdFor(999999)) == 999999,
            "The D6 domain upper bound round-trips");
        Assert(ListingSystem.EntityIndexFromCompanyId("COMP00123x") == -1,
            "A non digit tail must be rejected");
        Assert(ListingSystem.EntityIndexFromCompanyId("COMP1234") == -1,
            "A missing zero padding must be rejected (id format is fixed-width)");
        Assert(ListingSystem.EntityIndexFromCompanyId("XOMP001234") == -1,
            "A wrong prefix must be rejected");
        Assert(ListingSystem.EntityIndexFromCompanyId("") == -1,
            "An empty id must be rejected");
        Assert(ListingSystem.EntityIndexFromCompanyId(null) == -1,
            "A null id must be rejected");

        // 定位请求队列：取走即清空（长度 1，连点保留最后一次）。
        ExtensionStore.RequestLocate(ListingSystem.CompanyIdFor(7));
        Assert(ExtensionStore.TakeLocateRequest() == ListingSystem.CompanyIdFor(7),
            "A queued locate request must be handed to the game layer");
        Assert(ExtensionStore.TakeLocateRequest() == null,
            "The locate queue must drain after one take");
        ExtensionStore.RequestLocate("COMP000001");
        ExtensionStore.RequestLocate("COMP000002");
        Assert(ExtensionStore.TakeLocateRequest() == "COMP000002",
            "The queue keeps only the newest locate request");
        ExtensionStore.RequestLocate("");
        Assert(ExtensionStore.TakeLocateRequest() == null,
            "An empty locate request must not enter the queue");

        // 门槛夹取。
        Assert(ListingSystem.NormalizeThreshold(-5) == ListingSystem.kMinThreshold,
            "A negative threshold must clamp up");
    }

    private static void TestListingApproval()
    {
        RegulationState state = new RegulationState();
        bool added;
        string error;

        Assert(ListingSystem.Register(state, "COMP000001", "测试工业", "工业", 500, 320, 10, out added),
            "Registering a candidate must succeed");
        Assert(added, "The first registration must be reported as new");
        Assert(state.Candidates.Count == 1, "One candidate must be registered");

        CompanyCandidate candidate = ListingSystem.FindCandidate(state, "COMP000001");
        Assert(candidate.Eligible, "A 500-slot company must be eligible");
        Assert(candidate.Status == CandidateStatus.Pending, "A new candidate must be pending");
        Assert(!string.IsNullOrEmpty(candidate.SuggestedSymbol), "A symbol must be suggested on registration");
        Assert(candidate.SuggestedPrice > 0d, "A price must be suggested on registration");

        // 未达门槛的公司不能被批准。
        Assert(ListingSystem.Register(state, "COMP000002", "小商户", "商业", 20, 5, 10, out added),
            "A small company must still be registered");
        CompanyCandidate small = ListingSystem.FindCandidate(state, "COMP000002");
        Assert(!small.Eligible, "A 20-slot company must be ineligible");
        Assert(!ListingSystem.Approve(state, "COMP000002", 11, out error), "An ineligible company must not be approved");
        Assert(!string.IsNullOrEmpty(error), "A refusal must explain itself");

        // 待审批队列只列未处理的公司。
        Assert(ListingSystem.Pending(state).Count == 2, "Both candidates must be pending");

        // 批准合格公司。
        Assert(ListingSystem.Approve(state, "COMP000001", 12, out error), "An eligible company must be approved");
        Assert(ListingSystem.FindCandidate(state, "COMP000001").Status == CandidateStatus.Approved,
            "Approved companies enter the pending-registration state");
        Assert(ListingSystem.FindListed(state, "COMP000001") != null, "Approval must add a listed entry");
        Assert(ListingSystem.Listed(state).Count == 1, "Exactly one company is listed");
        Assert(ListingSystem.Pending(state).Count == 1, "The approved company leaves the pending queue");

        // 主模组注册成功 → 标记为已上市。
        Assert(ListingSystem.MarkRegistration(state, "COMP000001", true, null), "Marking registration must succeed");
        Assert(ListingSystem.FindCandidate(state, "COMP000001").Status == CandidateStatus.Listed,
            "A successful registration marks the company as listed");
        Assert(ListingSystem.FindListed(state, "COMP000001").Registered, "The listed entry must be flagged registered");

        // 上市后行情回填。
        Assert(ListingSystem.UpdateQuote(state, "COMP000001", 20d, true), "A quote refresh must apply");
        ListedCompany listed = ListingSystem.FindListed(state, "COMP000001");
        Assert(Math.Abs(listed.Price - 20d) < 0.0001d, "The current price must follow the quote");
        Assert(Math.Abs(listed.ChangePercent - (20d - listed.IssuePrice) / listed.IssuePrice * 100d) < 0.0001d,
            "Change percent must be measured against the issue price");
        Assert(!ListingSystem.UpdateQuote(state, "COMP000001", 99d, false),
            "A missing quote must not overwrite the price");
        Assert(Math.Abs(listed.Price - 20d) < 0.0001d, "The price must survive a missing quote");

        // 驳回。
        Assert(ListingSystem.Reject(state, "COMP000002", out error), "Rejecting a pending company must succeed");
        Assert(ListingSystem.FindCandidate(state, "COMP000002").Status == CandidateStatus.Rejected,
            "The rejected company must be marked as such");
        Assert(ListingSystem.Pending(state).Count == 0, "A rejected company leaves the pending queue");
        Assert(!ListingSystem.Reject(state, "COMP000002", out error), "Rejecting twice must be refused");
        Assert(!ListingSystem.Approve(state, "COMP000002", 13, out error),
            "A rejected company must not be approved afterwards");
        Assert(!ListingSystem.Reject(state, "COMP000001", out error),
            "A listed company must not be rejected");

        // 未知公司。
        Assert(!ListingSystem.Approve(state, "COMP999999", 14, out error), "Unknown companies must not be approved");
        Assert(!ListingSystem.Reject(state, "COMP999999", out error), "Unknown companies must not be rejected");
    }

    /// <summary>
    /// 回归（玩家 2026-11-04 报障）：「上市审批」底部那列「标的上市至今涨跌幅」不实时更新。
    ///
    /// 根因有两层，任何一层没修都会卡住：
    ///   ① 游戏层只在**跨游戏日**才回填行情（已改为每拍）—— 属于调用频率，不在本测试范围；
    ///   ② 领域层回填了价却**不推进 Revision**，而界面只在 Revision 变化时重建快照 ⇒
    ///      数据是新的、面板仍是旧的。这里锁死第②层。
    /// </summary>
    private static void TestListedQuoteRevision()
    {
        ExtensionStore.Reset("Quote Refresh City");
        Assert(
            ExtensionStore.RegisterCompany("COMP900001", "报价刷新测试", "工业", 600, 400, 10),
            "A brand-new company must be registered");
        string error;
        Assert(
            ExtensionStore.ApproveListing("COMP900001", 11, out error),
            "An eligible company must be approved: " + error);
        ExtensionStore.MarkCompanyRegistration("COMP900001", true, null);

        ExtensionStore.UpdateListedQuote("COMP900001", 20d, true);
        int afterFirst = ExtensionStore.Revision;
        ListingListedView firstQuote = ExtensionStore.BuildSnapshot().listings.listed[0];
        Assert(
            Math.Abs(firstQuote.price - 20d) < 0.0001d,
            "The listed price must follow the first quote");
        // 从第一次报价反推发行价：后面的涨跌幅必须仍以**同一发行价**为分母。
        double issueFromFirst = firstQuote.price / (1d + firstQuote.changePercent / 100d);

        // 同一价格重复回填：不该刷出无意义的 revision（否则每拍都重建快照）。
        ExtensionStore.UpdateListedQuote("COMP900001", 20d, true);
        Assert(
            ExtensionStore.Revision == afterFirst,
            "Re-feeding the same price must not bump the revision");

        // 价格真的变了：必须推进 revision，界面才会重画这一行。
        ExtensionStore.UpdateListedQuote("COMP900001", 26d, true);
        Assert(
            ExtensionStore.Revision > afterFirst,
            "A changed price MUST bump the revision, otherwise the panel keeps showing the stale change%");
        ListingListedView updated = ExtensionStore.BuildSnapshot().listings.listed[0];
        Assert(
            Math.Abs(updated.price - 26d) < 0.0001d,
            "The snapshot must carry the refreshed price (got " + updated.price.ToString("0.####") + ")");
        double issueFromSecond = updated.price / (1d + updated.changePercent / 100d);
        Assert(
            Math.Abs(issueFromSecond - issueFromFirst) < 0.0001d,
            "The change percent must keep using the issue price as its base ("
                + issueFromFirst.ToString("0.####") + " vs " + issueFromSecond.ToString("0.####") + ")");

        // 主模组没返回该标的（found=false）：价格与 revision 都不得变动。
        int beforeMissing = ExtensionStore.Revision;
        ExtensionStore.UpdateListedQuote("COMP900001", 99d, false);
        Assert(
            ExtensionStore.Revision == beforeMissing,
            "A missing quote must not bump the revision");
        Assert(
            Math.Abs(ExtensionStore.BuildSnapshot().listings.listed[0].price - 26d) < 0.0001d,
            "A missing quote must not overwrite the price");
    }

    private static void TestListingIdempotency()
    {
        RegulationState state = new RegulationState();
        bool added;
        string error;

        Assert(ListingSystem.Register(state, "COMP000010", "甲", "工业", 400, 100, 1, out added), "First register");
        string symbol = ListingSystem.FindCandidate(state, "COMP000010").SuggestedSymbol;

        // 重复登记同一 companyId → 刷新度量，不新增条目、不改代码。
        Assert(ListingSystem.Register(state, "COMP000010", "甲改名", "工业", 900, 700, 2, out added),
            "Re-registering the same company must succeed");
        Assert(!added, "Re-registering must be reported as a refresh, not a new entry");
        Assert(state.Candidates.Count == 1, "Re-registering must never add a duplicate row");
        CompanyCandidate candidate = ListingSystem.FindCandidate(state, "COMP000010");
        Assert(candidate.Name == "甲改名", "A refresh must update the display name");
        Assert(candidate.Scale == 900, "A refresh must update the scale");
        Assert(candidate.SuggestedSymbol == symbol, "A refresh must keep the symbol stable");
        Assert(candidate.RegisteredDay == 1, "A refresh must keep the original registration day");

        // 审批幂等：重复批准返回 false，且不重复登记。
        Assert(ListingSystem.Approve(state, "COMP000010", 3, out error), "First approval");
        Assert(!ListingSystem.Approve(state, "COMP000010", 3, out error), "Second approval must be refused");
        Assert(ListingSystem.Listed(state).Count == 1, "Idempotent approval must not duplicate the listing");
        Assert(ListingSystem.MarkRegistration(state, "COMP000010", true, null), "Mark registration");
        Assert(!ListingSystem.Approve(state, "COMP000010", 4, out error),
            "An already listed company must never be approved again");
        Assert(ListingSystem.Listed(state).Count == 1, "The listed list must still hold one entry");

        // 注册失败时保留在待注册队列，重试成功后转为已上市。
        RegulationState retry = new RegulationState();
        ListingSystem.Register(retry, "COMP000020", "乙", "商业", 300, 200, 1, out added);
        Assert(ListingSystem.Approve(retry, "COMP000020", 2, out error), "Approval for the retry case");
        Assert(ListingSystem.MarkRegistration(retry, "COMP000020", false, "主模组未连接"),
            "A failed registration must be recordable");
        CompanyCandidate retried = ListingSystem.FindCandidate(retry, "COMP000020");
        Assert(retried.Status == CandidateStatus.Approved, "A failed registration must stay retryable");
        Assert(!ListingSystem.FindListed(retry, "COMP000020").Registered, "The listed entry must stay unregistered");
        Assert(ListingSystem.MarkRegistration(retry, "COMP000020", true, null), "The retry must be recordable");
        Assert(retried.Status == CandidateStatus.Listed, "A successful retry marks the company as listed");
    }

    private static void TestRegulationStateRoundTrip()
    {
        RegulationState state = new RegulationState();
        string error;

        RegulationEngine.SetPriceLimit(state, 12d);
        RegulationEngine.SetStampDuty(state, 0.2d);
        RegulationEngine.SetLeverageCap(state, 8d);
        RegulationEngine.IssuePolicy(state, PolicyCatalog.WidenLimit, 5, "manual", out error);
        RegulationEngine.Suspend(state, "A7", "GGG", "异常波动", 40);
        RegulationEngine.RecordAlert(state, 2);
        RegulationEngine.UpdateInflation(state, 10d, 20d, 30d, 40d, 100d, true);
        RegulationEngine.UpdateInflation(state, 110d, 60d, 45d, 90d, 100d, true);
        bool added;
        ListingSystem.Register(state, "COMP000030", "丙", "办公", 600, 400, 6, out added);
        ListingSystem.Approve(state, "COMP000030", 7, out error);
        ListingSystem.MarkRegistration(state, "COMP000030", true, null);

        double expectedInjected = state.Injected;
        double expectedDrained = state.Drained + state.PolicyDrain;
        double expectedIndex = state.Index;
        int expectedPolicies = state.ActivePolicies.Count;

        RegulationState restored = state.Clone();
        Assert(restored.SuspendedAssets.Count == 1, "A round trip must keep the suspensions");
        Assert(restored.ActivePolicies.Count == expectedPolicies, "A round trip must keep the active policies");
        Assert(restored.Candidates.Count == 1, "A round trip must keep the candidate registry");
        Assert(restored.Listed.Count == 1, "A round trip must keep the listed companies");
        Assert(restored.AlertCount == 2, "A round trip must keep the alert count");
        Assert(Math.Abs(restored.Injected - expectedInjected) < 0.0001d, "A round trip must keep injected");
        Assert(Math.Abs((restored.Drained + restored.PolicyDrain) - expectedDrained) < 0.0001d,
            "A round trip must keep drained");
        Assert(Math.Abs(restored.Index - expectedIndex) < 0.0001d, "A round trip must keep the index");
        Assert(Math.Abs(restored.PriceLimitPercent - 12d) < 0.0001d, "A round trip must keep the price limit");
        Assert(Math.Abs(restored.StampDutyPercent - 0.2d) < 0.0001d, "A round trip must keep the stamp duty");
        Assert(Math.Abs(restored.LeverageCap - 8d) < 0.0001d, "A round trip must keep the leverage cap");
        Assert(restored.SuspendedAssets[0].Reason == "异常波动", "A round trip must keep the suspension reason");
        Assert(restored.Listed[0].Symbol == state.Listed[0].Symbol, "A round trip must keep the symbols");
        Assert(restored.Listed[0].Registered, "A round trip must keep the registration flag");

        // 副本是深拷贝：改副本不能影响原状态。
        restored.SuspendedAssets.Clear();
        restored.ActivePolicies.Clear();
        restored.Listed.Clear();
        Assert(state.SuspendedAssets.Count == 1, "Clone must be a deep copy (suspensions)");
        Assert(state.ActivePolicies.Count == expectedPolicies, "Clone must be a deep copy (policies)");
        Assert(state.Listed.Count == 1, "Clone must be a deep copy (listings)");

        // 混合进 ExtensionState 后仍然完整。
        ExtensionState envelope = new ExtensionState();
        envelope.Regulation = state.Clone();
        ExtensionState envelopeCopy = envelope.Clone();
        Assert(envelopeCopy.Regulation != null, "ExtensionState.Clone must carry the regulation state");
        Assert(envelopeCopy.Regulation.Listed.Count == 1, "ExtensionState.Clone must deep-copy the listings");
        Assert(Math.Abs(envelopeCopy.Regulation.Injected - expectedInjected) < 0.0001d,
            "ExtensionState.Clone must carry the inflation counters");

        // 经过 ExtensionStore 的导出/导入往返（模拟落盘再读回）。
        ExtensionStore.Reset("Regulation Round Trip");
        ExtensionStore.ImportState(envelope);
        RegulationState viaStore = ExtensionStore.SnapshotRegulation();
        Assert(viaStore.Listed.Count == 1, "ImportState must restore the regulation listings");
        Assert(viaStore.SuspendedAssets.Count == 1, "ImportState must restore the suspensions");
        Assert(Math.Abs(viaStore.Injected - expectedInjected) < 0.0001d,
            "ImportState must restore the inflation counters");
        Assert(ExtensionStore.BuildRegulationSnapshot().policies.Count == expectedPolicies,
            "The regulation snapshot must expose the restored policies");

        // 防御性复制：改返回值不能影响 store。
        viaStore.Listed.Clear();
        Assert(ExtensionStore.SnapshotRegulation().Listed.Count == 1, "SnapshotRegulation must be a copy");
    }

    private static void TestRegulationSnapshotContract()
    {
        ExtensionStore.Reset("Contract City");
        ExtensionStore.SetLanguage("zh");

        string error;
        ExtensionStore.IssuePolicy(PolicyCatalog.StampHike, 3, out error);
        ExtensionStore.SuspendAsset("A9", "ZZZ", "异常波动", 3);
        ExtensionStore.RecordAlert(4);
        ExtensionStore.UpdateInflation(10d, 10d, 10d, 10d, 100d, true);
        ExtensionStore.UpdateInflation(210d, 35d, 20d, 110d, 100d, true);

        ExtensionStore.RegisterCompany("COMP000040", "丁", "工业", 800, 600, 3);

        ExtensionSnapshot snapshot = ExtensionStore.BuildSnapshot();
        Assert(snapshot != null, "BuildSnapshot must return a snapshot");
        Assert(snapshot.inflation != null, "The snapshot must expose inflation");
        Assert(snapshot.regulator != null, "The snapshot must expose regulator");
        Assert(snapshot.policies != null, "The snapshot must expose policies");
        Assert(snapshot.listings != null, "The snapshot must expose listings");

        // 通胀三个数字必须自洽：net = injected - drained。
        Assert(Math.Abs(snapshot.inflation.net
            - (snapshot.inflation.injected - snapshot.inflation.drained)) < 0.0001d,
            "net must equal injected - drained");
        Assert(Math.Abs(snapshot.inflation.index - 100d * (1d
            + snapshot.inflation.net / (100d * 12d))) < 0.0001d,
            "The snapshot index must follow the contract formula");
        Assert(Math.Abs(snapshot.inflation.pressure
            - InflationRules.Pressure(snapshot.inflation.index)) < 0.0001d,
            "The snapshot pressure must follow the contract formula");
        Assert(!string.IsNullOrEmpty(snapshot.inflation.level), "The level label must be localized");

        // 政策视图：目录里的 id/name/summary/direction 必须齐全。
        Assert(snapshot.policies.Count == 1, "One policy must be reported");
        Assert(snapshot.policies[0].id == PolicyCatalog.StampHike, "The policy id must round-trip verbatim");
        Assert(snapshot.policies[0].direction == PolicyDirection.Tight, "stamp_hike must be tight");
        Assert(!string.IsNullOrEmpty(snapshot.policies[0].name), "A policy must carry a localized name");
        Assert(!string.IsNullOrEmpty(snapshot.policies[0].summary), "A policy must carry a summary");
        Assert(snapshot.policies[0].remainingDays > 0, "A fresh policy must have remaining days");
        Assert(snapshot.policies[0].totalDays > 0, "A fresh policy must have a total duration");

        // 监管视图：政策效果必须体现在数值上。
        Assert(Math.Abs(snapshot.regulator.stampDutyPercent - 0.1d) < 0.0001d,
            "The regulator view must include the policy effect on stamp duty");
        Assert(snapshot.regulator.suspendedCount == 1, "The suspension count must match");
        Assert(snapshot.regulator.suspended[0].assetId == "A9", "The suspended asset id must round-trip");
        Assert(snapshot.regulator.suspended[0].reason == "异常波动", "The suspension reason must round-trip");
        Assert(snapshot.regulator.alertCount == 4, "The alert count must round-trip");
        Assert(snapshot.regulator.circuitBrokenUntilDay == -1, "An idle breaker must report -1");

        // 上市视图。
        Assert(snapshot.listings.threshold == ListingSystem.kDefaultThreshold, "The threshold must be exposed");
        Assert(snapshot.listings.pending.Count == 1, "The pending queue must expose the registered company");
        Assert(snapshot.listings.pending[0].companyId == "COMP000040", "The pending company id must round-trip");
        Assert(snapshot.listings.pending[0].scale == 800, "The pending scale must round-trip");
        Assert(snapshot.listings.pending[0].eligible, "An 800-slot company must be eligible");
        Assert(snapshot.listings.pending[0].suggestedPrice > 0d, "A suggested price must be exposed");
        Assert(snapshot.listings.listed.Count == 0, "Nothing is listed yet");

        // 批准后就出现在 listed 里。
        Assert(ExtensionStore.ApproveListing("COMP000040", 4, out error), "Approving must succeed");
        ExtensionStore.MarkCompanyRegistration("COMP000040", true, null);
        ExtensionSnapshot after = ExtensionStore.BuildSnapshot();
        Assert(after.listings.listed.Count == 1, "The approved company must appear in the listed list");
        Assert(after.listings.listed[0].companyId == "COMP000040", "The listed company id must round-trip");
        Assert(after.listings.listed[0].dayIndex == 4, "The listing day must round-trip");
        Assert(after.listings.listed[0].price > 0d, "The listed price must be exposed");
        Assert(after.listings.pending.Count == 0, "An approved company leaves the pending queue");

        // resetRegulation 清空政策。
        ExtensionStore.ResetRegulation();
        ExtensionSnapshot reset = ExtensionStore.BuildSnapshot();
        Assert(reset.policies.Count == 0, "resetRegulation must clear the policy list");
        Assert(Math.Abs(reset.regulator.stampDutyPercent - RegulationState.kDefaultStampDutyPercent) < 0.0001d,
            "resetRegulation must restore the default stamp duty");
        Assert(reset.regulator.suspendedCount == 0, "resetRegulation must clear the suspensions");

        // 语言切换会改变等级文案。
        ExtensionStore.SetLanguage("en");
        ExtensionStore.UpdateInflation(0d, 0d, 0d, 0d, 100d, true);
        Assert(!string.IsNullOrEmpty(ExtensionStore.BuildSnapshot().inflation.level),
            "The English level label must be produced");
        ExtensionStore.SetLanguage("zh");
    }

    /// <summary>
    /// 契约 §1 v1.1：熔断状态何时下发给主模组。
    /// 判定在子项目，主模组只是执行方，因此"只在状态变化时下发"必须可验证。
    /// </summary>
    private static void TestHaltDispatch()
    {
        // 首次运行（-1 = 还没下发过）→ 必须下发，把当前状态同步过去。
        HaltDispatchDecision first = RegulationRules.DecideHaltDispatch(-1, false, 20, 20);
        Assert(first.ShouldSend, "The first run must dispatch the halt state once");
        Assert(!first.Halted, "The first run must dispatch the current (released) state");

        // 已经下发过 false、当前仍然 false、倒计时未到 → 不下发（省掉反射调用）。
        HaltDispatchDecision idle = RegulationRules.DecideHaltDispatch(0, false, 20, 20);
        Assert(!idle.ShouldSend, "An unchanged state must not be re-dispatched while the countdown runs");
        Assert(idle.ResendCountdown == 19, "The countdown must tick down while idle");

        // 状态变化 → 立即下发，并重置倒计时。
        HaltDispatchDecision trip = RegulationRules.DecideHaltDispatch(0, true, 12, 20);
        Assert(trip.ShouldSend, "A tripped breaker must be dispatched immediately");
        Assert(trip.Halted, "The dispatched state must be halt=true");
        Assert(trip.ResendCountdown == 20, "A successful dispatch must reset the countdown");

        // 熔断持续期间：状态没变，但倒计时到点 → 对账重发。
        HaltDispatchDecision resend = RegulationRules.DecideHaltDispatch(1, true, 0, 20);
        Assert(resend.ShouldSend, "The countdown must force a reconciliating resend");
        Assert(resend.Halted, "The resend must carry the same halt state");

        // 解除熔断 → 立即下发 false。
        HaltDispatchDecision release = RegulationRules.DecideHaltDispatch(1, false, 15, 20);
        Assert(release.ShouldSend, "Releasing the breaker must be dispatched immediately");
        Assert(!release.Halted, "The dispatched state must be halt=false");

        // 非法间隔（<=0）也必须回落到 1，避免倒计时永远到点导致每个 tick 都调用。
        HaltDispatchDecision guarded = RegulationRules.DecideHaltDispatch(0, true, 5, 0);
        Assert(guarded.ShouldSend, "A state change is dispatched regardless of the interval");
        Assert(guarded.ResendCountdown >= 1, "A non-positive interval must fall back to at least 1");

        // 与真实熔断引擎串起来：触发 → 下发 true；解除日 → 下发 false。
        RegulationState state = new RegulationState();
        string expired;
        RegulationEngine.Tick(state, 200, false, -6d, out expired);
        Assert(state.CircuitBroken, "The breaker must trip on a 6% drop");
        HaltDispatchDecision onTrip = RegulationRules.DecideHaltDispatch(
            -1, RegulationEngine.Resolve(state).CircuitBroken, 0, 20);
        Assert(onTrip.ShouldSend && onTrip.Halted, "A tripped breaker must dispatch halt=true");

        RegulationEngine.Tick(state, state.CircuitBrokenUntilDay, true, 0d, out expired);
        Assert(!state.CircuitBroken, "The breaker must release on its release day");
        HaltDispatchDecision onRelease = RegulationRules.DecideHaltDispatch(
            1, RegulationEngine.Resolve(state).CircuitBroken, 0, 20);
        Assert(onRelease.ShouldSend && !onRelease.Halted, "A released breaker must dispatch halt=false");
    }

    // =====================================================================
    // 金融法规与投机倒把执法（FINANCIAL_LAW-CONTRACT §1..§5）
    // =====================================================================

    /// <summary>一条只启用指定条文的法规状态（用于隔离单条公式）。</summary>
    private static FinancialLawState OnlyArticle(string articleId)
    {
        FinancialLawState law = new FinancialLawState();
        law.EnsureInitialized();

        string[] ids = FinancialLawCatalog.Ids();
        for (int i = 0; i < ids.Length; i++)
        {
            FinancialLawRules.SetArticleEnabled(
                law, ids[i], string.Equals(ids[i], articleId, StringComparison.Ordinal));
        }

        return law;
    }

    /// <summary>造一条判决记录（默认刑期 30 天）。</summary>
    private static ConvictionRecord MakeRecord(string citizenId, int dayIndex, int confiscated)
    {
        ConvictionRecord record = new ConvictionRecord();
        record.CitizenId = citizenId;
        record.Name = citizenId;
        record.ArticleId = FinancialLawCatalog.Hoarding;
        record.ArticleName = FinancialLawCatalog.Find(FinancialLawCatalog.Hoarding).NameZh;
        record.Suspicion = 80d;
        record.JailDays = 30;
        record.Confiscated = confiscated;
        record.HouseholdResources = 100000;
        record.DayIndex = dayIndex;
        record.SentenceEndDay = dayIndex + 30;
        record.Released = false;
        return record;
    }

    private static void TestLawCatalog()
    {
        FinancialLawArticle[] all = FinancialLawCatalog.All();
        Assert(all.Length == 5, "The law catalog must contain exactly the 5 articles from the contract");

        string[] expected =
        {
            "excessive_trading", "excessive_leverage", "market_manipulation",
            "hoarding", "insider_trading"
        };

        for (int i = 0; i < expected.Length; i++)
        {
            FinancialLawArticle article = FinancialLawCatalog.Find(expected[i]);
            Assert(article != null, "The article id must exist verbatim: " + expected[i]);
            Assert(article.Id == expected[i], "The article id must round-trip verbatim");
            Assert(!string.IsNullOrEmpty(article.NameZh), "Every article needs a Chinese name");
            Assert(!string.IsNullOrEmpty(article.NameEn), "Every article needs an English name");
            Assert(!string.IsNullOrEmpty(article.SummaryZh), "Every article needs a Chinese summary");
            Assert(!string.IsNullOrEmpty(article.SummaryEn), "Every article needs an English summary");
            Assert(article.Name("en") == article.NameEn && article.Name("zh") == article.NameZh,
                "Name(language) must select the right label");
            Assert(article.Summary("en") == article.SummaryEn, "Summary(language) must select the right text");
            Assert(all[i].Id == expected[i], "Catalog order is the tie-break priority");
        }

        Assert(FinancialLawCatalog.Ids().Length == 5, "Ids() must mirror the catalog");
        Assert(!FinancialLawCatalog.Exists("does_not_exist"), "Unknown article ids must not resolve");
        Assert(FinancialLawCatalog.Find(null) == null, "A null id must not resolve");

        // 契约 §4 默认值：默认开启 / 阈值 70 / 刑期 30 / 没收 100% / 5 条全开。
        FinancialLawState law = new FinancialLawState();
        Assert(law.Enabled, "The law system must default to enabled");
        Assert(Math.Abs(law.SuspicionThreshold - 70d) < 0.0001d, "The suspicion threshold must default to 70");
        Assert(law.JailDays == 30, "The base jail term must default to 30 game days");
        Assert(Math.Abs(law.ConfiscationPercent - 100d) < 0.0001d, "The confiscation percent must default to 100");
        Assert(law.LastSweepDay == -1, "A fresh law state must report lastSweepDay = -1");
        Assert(law.Articles.Count == 5, "All 5 articles must be registered");
        Assert(FinancialLawRules.JailedCount(law) == 0, "Nobody starts jailed");
        Assert(FinancialLawRules.AnyArticleEnabled(law), "Every article must default to enabled");

        // 老存档（完全没有 law 段）必须安全升级成默认值，
        // 而不是留下"阈值 0 → 全员有罪"这种灾难。
        FinancialLawState legacy = new FinancialLawState();
        legacy.Initialized = false;
        legacy.Enabled = false;
        legacy.SuspicionThreshold = 0d;
        legacy.JailDays = 0;
        legacy.ConfiscationPercent = 0d;
        legacy.LastSweepDay = 0;
        legacy.EnsureInitialized();
        Assert(legacy.Enabled, "A legacy save must be upgraded to the default (enabled)");
        Assert(Math.Abs(legacy.SuspicionThreshold - 70d) < 0.0001d, "A legacy save must get the default threshold");
        Assert(legacy.JailDays == 30, "A legacy save must get the default base jail term");
        Assert(Math.Abs(legacy.ConfiscationPercent - 100d) < 0.0001d, "A legacy save must get the default confiscation");
        Assert(legacy.LastSweepDay == -1, "A legacy save must report lastSweepDay = -1");
        Assert(legacy.Articles.Count == 5, "A legacy save must get all 5 articles");
    }

    private static void TestLawArticleToggles()
    {
        FinancialLawState law = new FinancialLawState();
        Assert(FinancialLawRules.CanEnforce(law), "Enforcement is on by default");

        Assert(FinancialLawRules.ToggleArticle(law, FinancialLawCatalog.Hoarding),
            "Toggling a known article must report a change");
        Assert(!FinancialLawRules.IsArticleEnabled(law, FinancialLawCatalog.Hoarding),
            "The toggled article must be disabled");
        Assert(FinancialLawRules.ToggleArticle(law, FinancialLawCatalog.Hoarding), "Toggling back must report a change");
        Assert(FinancialLawRules.IsArticleEnabled(law, FinancialLawCatalog.Hoarding), "The article must be back on");
        Assert(!FinancialLawRules.ToggleArticle(law, "nope"), "Toggling an unknown article must be refused");
        Assert(!FinancialLawRules.SetArticleEnabled(law, FinancialLawCatalog.Hoarding, true),
            "Setting an already-set value must report no change");
        Assert(FinancialLawRules.SetArticleEnabled(law, FinancialLawCatalog.Hoarding, false),
            "Setting a new value must report a change");

        string[] ids = FinancialLawCatalog.Ids();
        for (int i = 0; i < ids.Length; i++)
        {
            FinancialLawRules.SetArticleEnabled(law, ids[i], false);
        }

        Assert(!FinancialLawRules.AnyArticleEnabled(law), "Disabling every article must leave none enabled");
        Assert(!FinancialLawRules.CanEnforce(law), "All articles off must stop enforcement (contract section 2)");

        FinancialLawState master = new FinancialLawState();
        master.Enabled = false;
        Assert(!FinancialLawRules.CanEnforce(master), "The master switch must stop enforcement");
        master.Enabled = true;
        FinancialLawRules.SetArticleEnabled(master, FinancialLawCatalog.ExcessiveTrading, false);
        Assert(FinancialLawRules.CanEnforce(master), "One remaining article is enough to enforce");

        // 关闭的条文**完全不参与**判定：只开囤积居奇、集中度拉满 → 0.55 * 100 = 55。
        FinancialLawState onlyHoarding = OnlyArticle(FinancialLawCatalog.Hoarding);
        SuspicionInputs concentrated = default(SuspicionInputs);
        concentrated.Concentration = 1d;

        LawVerdict verdict = FinancialLawRules.Evaluate(onlyHoarding, concentrated, "zh");
        Assert(verdict.ArticleId == FinancialLawCatalog.Hoarding, "Only the enabled article may match");
        Assert(verdict.ArticleName == FinancialLawCatalog.Find(FinancialLawCatalog.Hoarding).NameZh,
            "The verdict must carry the localized article name");
        Assert(Math.Abs(verdict.Suspicion - 55d) < 0.0001d, "The disabled articles must not contribute");
        Assert(!verdict.Convict, "55 is below the default threshold of 70");

        FinancialLawRules.SetArticleEnabled(onlyHoarding, FinancialLawCatalog.Hoarding, false);
        LawVerdict none = FinancialLawRules.Evaluate(onlyHoarding, concentrated, "zh");
        Assert(none.ArticleId == string.Empty, "With no article enabled there is no matching article");
        Assert(Math.Abs(none.Suspicion) < 0.0001d, "With no article enabled the suspicion is 0");
        Assert(!none.Convict, "With no article enabled nobody is convicted");
    }

    private static void TestSuspicionComponents()
    {
        // 财富分：对数归一化到 [1000, 1000万]。
        Assert(Math.Abs(FinancialLawRules.WealthScore(0d)) < 0.0001d, "No wealth means no wealth score");
        Assert(Math.Abs(FinancialLawRules.WealthScore(500d)) < 0.0001d, "Below the wealth floor the score is 0");
        Assert(Math.Abs(FinancialLawRules.WealthScore(1000d)) < 0.0001d, "At the wealth floor the score is 0");
        Assert(Math.Abs(FinancialLawRules.WealthScore(10000000d) - 1d) < 0.0001d, "At the ceiling the score is 1");
        Assert(Math.Abs(FinancialLawRules.WealthScore(90000000d) - 1d) < 0.0001d, "Above the ceiling it caps at 1");
        Assert(Math.Abs(FinancialLawRules.WealthScore(double.NaN)) < 0.0001d, "NaN wealth must map to 0");
        Assert(Math.Abs(FinancialLawRules.WealthScore(double.PositiveInfinity)) < 0.0001d, "Infinite wealth must map to 0");
        Assert(FinancialLawRules.WealthScore(1000000d) > FinancialLawRules.WealthScore(100000d),
            "The wealth score must be monotonic");

        // 教育分：等级 / 4（解码方式与游戏的 GetEducationLevel 一致）。
        Assert(Math.Abs(FinancialLawRules.EducationScore(0)) < 0.0001d, "No education means no education score");
        Assert(Math.Abs(FinancialLawRules.EducationScore(2) - 0.5d) < 0.0001d, "Level 2 is half of the maximum");
        Assert(Math.Abs(FinancialLawRules.EducationScore(4) - 1d) < 0.0001d, "Level 4 is the maximum");
        Assert(Math.Abs(FinancialLawRules.EducationScore(99) - 1d) < 0.0001d, "Levels above 4 cap at 1");
        Assert(Math.Abs(FinancialLawRules.EducationScore(-3)) < 0.0001d, "Negative levels floor at 0");

        // 市场侧分量的量纲。
        Assert(Math.Abs(FinancialLawRules.VolumeScore(0d)) < 0.0001d, "No volume means no volume score");
        Assert(Math.Abs(FinancialLawRules.VolumeScore(25000d) - 0.5d) < 0.0001d, "Half the volume reference is 0.5");
        Assert(Math.Abs(FinancialLawRules.VolumeScore(50000d) - 1d) < 0.0001d, "The volume reference is saturated");
        Assert(Math.Abs(FinancialLawRules.VolumeScore(double.NaN)) < 0.0001d, "NaN volume must map to 0");
        Assert(Math.Abs(FinancialLawRules.VolatilityScore(0.25d) - 0.5d) < 0.0001d, "Volatility 0.25 is half of the reference");
        Assert(Math.Abs(FinancialLawRules.VolatilityScore(0.5d) - 1d) < 0.0001d, "Volatility 0.5 is saturated");
        Assert(Math.Abs(FinancialLawRules.ConcentrationScore(1d) - 1d) < 0.0001d, "Full concentration is saturated");
        Assert(Math.Abs(FinancialLawRules.ConcentrationScore(0.4d) - 0.4d) < 0.0001d, "Concentration maps linearly");
        Assert(Math.Abs(FinancialLawRules.AlertScore(10d) - 0.5d) < 0.0001d, "10 alerts is half of the reference");
        Assert(Math.Abs(FinancialLawRules.AlertScore(20d) - 1d) < 0.0001d, "20 alerts is saturated");

        // 偏离分只取**高于**均值的一侧。
        Assert(Math.Abs(FinancialLawRules.DeviationScore(50000d, 2)) < 0.0001d, "At the city mean the deviation is 0");
        Assert(Math.Abs(FinancialLawRules.DeviationScore(0d, 0)) < 0.0001d, "Below the mean the deviation is still 0");
        Assert(FinancialLawRules.DeviationScore(5000000d, 4) > 0.99d, "Far above the mean the deviation saturates");
        Assert(FinancialLawRules.DeviationScore(500000d, 2) > 0d, "Richer than average raises the deviation");

        // 教育/年龄位的解码与游戏的 IL 一致。
        Assert(FinancialLawRules.EducationLevel(false, false, false) == 0, "No education bits means level 0");
        Assert(FinancialLawRules.EducationLevel(true, false, false) == 2, "EducationBit1 alone means level 2");
        Assert(FinancialLawRules.EducationLevel(false, true, false) == 1, "EducationBit2 alone means level 1");
        Assert(FinancialLawRules.EducationLevel(true, true, false) == 3, "Both bits mean level 3");
        Assert(FinancialLawRules.EducationLevel(false, false, true) == 4, "EducationBit3 means level 4");
        Assert(FinancialLawRules.AgeFromBits(false, false) == 0, "No age bits is Child (0)");
        Assert(FinancialLawRules.AgeFromBits(true, false) == 1, "AgeBit1 is Teen (1)");
        Assert(FinancialLawRules.AgeFromBits(false, true) == 2, "AgeBit2 is Adult (2)");
        Assert(FinancialLawRules.AgeFromBits(true, true) == 3, "Both age bits is Elderly (3)");
        Assert(FinancialLawRules.IsChildFromBits(false, false), "A child sets neither age bit");
        Assert(!FinancialLawRules.IsChildFromBits(true, false), "A teen is not a child");
    }

    private static void TestSuspicionFormula()
    {
        // 代理量全部拉满 → 每条条文都必须给出 100（权重之和为 1）。
        SuspicionInputs saturated = default(SuspicionInputs);
        saturated.HouseholdResources = 10000000;
        saturated.EducationLevel = 4;
        saturated.Volume = 50000d;
        saturated.Volatility = 0.5d;
        saturated.Concentration = 1d;
        saturated.AlertCount = 20;

        string[] ids = FinancialLawCatalog.Ids();
        for (int i = 0; i < ids.Length; i++)
        {
            Assert(Math.Abs(FinancialLawRules.SuspicionOf(ids[i], saturated) - 100d) < 0.0001d,
                "Saturated proxies must produce exactly 100 for " + ids[i]);
        }

        // 代理量全部为 0 → 每条条文都必须是 0（这条不变量挡住了"穷人被判内幕交易"）。
        SuspicionInputs zero = default(SuspicionInputs);
        for (int i = 0; i < ids.Length; i++)
        {
            Assert(Math.Abs(FinancialLawRules.SuspicionOf(ids[i], zero)) < 0.0001d,
                "All-zero proxies must produce 0 for " + ids[i]);
        }

        // NaN / Infinity 不得污染结果。
        SuspicionInputs dirty = default(SuspicionInputs);
        dirty.HouseholdResources = 1000000;
        dirty.EducationLevel = 2;
        dirty.Volume = double.NaN;
        dirty.Volatility = double.PositiveInfinity;
        dirty.Concentration = double.NaN;
        dirty.AlertCount = -5;

        for (int i = 0; i < ids.Length; i++)
        {
            double value = FinancialLawRules.SuspicionOf(ids[i], dirty);
            Assert(!double.IsNaN(value) && value >= 0d && value <= 100d,
                "NaN market proxies must not poison the score for " + ids[i]);
        }

        Assert(Math.Abs(FinancialLawRules.SuspicionOf(null, saturated)) < 0.0001d, "A null article id scores 0");
        Assert(Math.Abs(FinancialLawRules.SuspicionOf("nope", saturated)) < 0.0001d, "An unknown article id scores 0");

        // 中间值可解释：单开囤积、集中度 100% → 0.55 * 100 = 55。
        SuspicionInputs concentrated = default(SuspicionInputs);
        concentrated.Concentration = 1d;
        Assert(Math.Abs(FinancialLawRules.SuspicionOf(FinancialLawCatalog.Hoarding, concentrated) - 55d) < 0.0001d,
            "Hoarding with a 100% concentrated position must score 0.55 * 100");

        // 单开过度投机、财富封顶 → 0.50 * 100 = 50（与成交量无关）。
        SuspicionInputs rich = default(SuspicionInputs);
        rich.HouseholdResources = 10000000;
        Assert(Math.Abs(FinancialLawRules.SuspicionOf(FinancialLawCatalog.ExcessiveTrading, rich) - 50d) < 0.0001d,
            "Excessive trading with maximum wealth and no volume must score 50");
    }

    private static void TestLawWeights()
    {
        string[] ids = FinancialLawCatalog.Ids();
        for (int i = 0; i < ids.Length; i++)
        {
            Assert(Math.Abs(FinancialLawRules.TotalWeight(ids[i]) - 1d) < 0.0000001d,
                "Every article's weights must sum to 1 so the score is exactly 0..100: " + ids[i]);
        }

        Assert(Math.Abs(FinancialLawRules.TotalWeight("nope")) < 0.0001d, "An unknown article has no weight");
    }

    private static void TestLawThreshold()
    {
        FinancialLawState law = OnlyArticle(FinancialLawCatalog.Hoarding);
        SuspicionInputs concentrated = default(SuspicionInputs);
        concentrated.Concentration = 1d;

        law.SuspicionThreshold = 55d;
        Assert(FinancialLawRules.Evaluate(law, concentrated, "zh").Convict,
            "A suspicion exactly at the threshold must convict (>=)");

        law.SuspicionThreshold = 55.5d;
        Assert(!FinancialLawRules.Evaluate(law, concentrated, "zh").Convict,
            "A suspicion below the threshold must not convict");

        law.SuspicionThreshold = 0d;
        Assert(FinancialLawRules.Evaluate(law, concentrated, "zh").Convict,
            "A zero threshold convicts any positive suspicion");

        law.SuspicionThreshold = 100d;
        Assert(!FinancialLawRules.Evaluate(law, concentrated, "zh").Convict,
            "A 100 threshold needs a perfect score");

        // 参数规范化（契约 §4 的合法区间）。
        Assert(Math.Abs(FinancialLawRules.NormalizeThreshold(-10d)) < 0.0001d, "A negative threshold clamps to 0");
        Assert(Math.Abs(FinancialLawRules.NormalizeThreshold(1000d) - 100d) < 0.0001d, "A huge threshold clamps to 100");
        Assert(Math.Abs(FinancialLawRules.NormalizeThreshold(double.NaN)) < 0.0001d, "A NaN threshold becomes 0");
        Assert(FinancialLawRules.NormalizeJailDays(0) == 1, "The base jail term floors at 1 day");
        Assert(FinancialLawRules.NormalizeJailDays(1000) == 360, "The base jail term caps at 360 days");
        Assert(FinancialLawRules.NormalizeJailDays(180) == 180, "A legal base jail term is untouched");
        Assert(Math.Abs(FinancialLawRules.NormalizeConfiscationPercent(-5d)) < 0.0001d,
            "A negative confiscation clamps to 0");
        Assert(Math.Abs(FinancialLawRules.NormalizeConfiscationPercent(1000d) - 100d) < 0.0001d,
            "The confiscation percent caps at 100");
    }

    private static void TestSentencing()
    {
        // 契约 §5.5：jailDays = round(基准刑期 × (0.5 + 嫌疑度 / 200))，夹在 [1, 720]。
        Assert(FinancialLawRules.JailDaysFor(30, 0d) == 15, "round(30 * (0.5 + 0/200)) = 15");
        Assert(FinancialLawRules.JailDaysFor(30, 100d) == 30, "round(30 * 1.0) = 30");
        Assert(FinancialLawRules.JailDaysFor(30, 70d) == 26, "round(30 * 0.85) = 26 (half away from zero)");
        Assert(FinancialLawRules.JailDaysFor(30, 50d) == 23, "round(22.5) = 23 (half away from zero)");
        Assert(FinancialLawRules.JailDaysFor(30, double.NaN) == 15, "A NaN suspicion is treated as 0");
        Assert(FinancialLawRules.JailDaysFor(30, -50d) == 15, "A negative suspicion is treated as 0");
        Assert(FinancialLawRules.JailDaysFor(30, 500d) == 30, "A suspicion above 100 is clamped to 100");

        // 下界夹取。
        Assert(FinancialLawRules.JailDaysFor(1, 0d) == 1, "The imposed term is clamped up to at least 1 day");
        Assert(FinancialLawRules.JailDaysFor(0, 100d) == 1, "A zero base term falls back to 1 day");
        Assert(FinancialLawRules.JailDaysFor(-30, 100d) == 1, "A negative base term falls back to 1 day");

        // 上界夹取：基准刑期本身先夹到 360，因此 720 是纯防御性的上界。
        Assert(FinancialLawRules.JailDaysFor(360, 100d) == 360, "A 360-day base term with a perfect score is 360");
        Assert(FinancialLawRules.JailDaysFor(100000, 100d) == 360, "The base term itself is clamped to 360 first");
        for (int suspicion = 0; suspicion <= 100; suspicion += 5)
        {
            int days = FinancialLawRules.JailDaysFor(360, (double)suspicion);
            Assert(days >= 1 && days <= 720, "The imposed term must stay inside [1, 720]");
        }

        Assert(FinancialLawState.kMaxImposedJailDays == 720, "The imposed cap must be 720 per the contract");
        Assert(FinancialLawState.kMaxImposedJailDays <= 65535,
            "The imposed term must never overflow Criminal.m_JailTime (UInt16)");
        Assert(FinancialLawState.kMaxJailDays == 360, "The configurable base term caps at 360 (contract section 4)");

        // 刑期结束日。
        Assert(FinancialLawRules.SentenceEndDayFor(100, 20) == 120, "The end day is the sentence day plus the term");
        Assert(FinancialLawRules.SentenceEndDayFor(100, 0) == 101, "A zero term still ends at least a day later");

        ConvictionRecord record = MakeRecord("CIT000001", 100, 0);
        record.SentenceEndDay = 0;
        Assert(FinancialLawRules.EndDayOf(record) == 130, "A legacy record without an end day must be recomputed");
        Assert(!FinancialLawRules.IsSentenceServed(record, 129), "The sentence must not expire early");
        Assert(FinancialLawRules.IsSentenceServed(record, 130), "The sentence expires on the end day");
        Assert(FinancialLawRules.IsSentenceServed(record, 200), "The sentence stays expired afterwards");
        record.Released = true;
        Assert(!FinancialLawRules.IsSentenceServed(record, 200), "An already released record is never due again");
    }

    private static void TestConfiscation()
    {
        Assert(FinancialLawRules.ConfiscationFor(1000, 100d) == 1000, "100% confiscates everything");
        Assert(FinancialLawRules.ConfiscationFor(1000, 50d) == 500, "50% confiscates half");
        Assert(FinancialLawRules.ConfiscationFor(101, 50d) == 50, "Fractions are floored, never rounded up");
        Assert(FinancialLawRules.ConfiscationFor(12345, 33d) == 4073, "floor(12345 * 0.33) = 4073");
        Assert(FinancialLawRules.ConfiscationFor(1000, 0d) == 0, "0% confiscates nothing");
        Assert(FinancialLawRules.ConfiscationFor(0, 100d) == 0, "A penniless household loses nothing");

        // 保底 0、不可为负。
        Assert(FinancialLawRules.ConfiscationFor(-500, 100d) == 0,
            "A negative household balance must floor at 0 (never negative)");
        Assert(FinancialLawRules.ConfiscationFor(1000, -50d) == 0, "A negative percent must floor at 0");
        Assert(FinancialLawRules.ConfiscationFor(1000, double.NaN) == 0, "A NaN percent must confiscate nothing");
        Assert(FinancialLawRules.ConfiscationFor(1000, 500d) == 1000, "A percent above 100 clamps to 100");
        Assert(FinancialLawRules.ConfiscationFor(int.MaxValue, 100d) == int.MaxValue,
            "A maximum balance must not overflow");

        for (int percent = 0; percent <= 100; percent += 25)
        {
            int amount = FinancialLawRules.ConfiscationFor(7777, (double)percent);
            Assert(amount >= 0 && amount <= 7777, "The confiscation must stay inside [0, household resources]");
        }
    }

    private static void TestConvictionList()
    {
        FinancialLawState law = new FinancialLawState();

        Assert(FinancialLawRules.AddConviction(law, MakeRecord("CIT000001", 10, 1000)),
            "Adding a conviction must succeed");
        Assert(FinancialLawRules.AddConviction(law, MakeRecord("CIT000002", 12, 200)),
            "Adding a second conviction must succeed");
        Assert(FinancialLawRules.AddConviction(law, MakeRecord("CIT000003", 11, 50)),
            "Adding a third conviction must succeed");

        Assert(law.Convictions.Count == 3, "Three records must be kept");
        Assert(law.Convictions[0].CitizenId == "CIT000002", "The list must be sorted by judgement day descending");
        Assert(law.Convictions[1].CitizenId == "CIT000003", "The middle record must follow the descending order");
        Assert(law.Convictions[2].CitizenId == "CIT000001", "The oldest record must be last");
        Assert(law.ConvictedTotal == 3, "The conviction counter must accumulate");
        Assert(Math.Abs(law.ConfiscatedTotal - 1250d) < 0.0001d, "The confiscation total must accumulate");
        Assert(FinancialLawRules.JailedCount(law) == 3, "Three citizens must be recorded as jailed");
        Assert(FinancialLawRules.FindConviction(law, "CIT000002") != null, "A record must be findable by id");
        Assert(FinancialLawRules.FindConviction(law, "CIT999999") == null, "An unknown id must not resolve");

        // 同日的新记录排在同日最前。
        Assert(FinancialLawRules.AddConviction(law, MakeRecord("CIT000004", 12, 0)),
            "A fourth conviction must succeed");
        Assert(law.Convictions[0].CitizenId == "CIT000004", "The newest same-day record must be first");

        // 未释放的重复判决必须被拒绝。
        Assert(!FinancialLawRules.AddConviction(law, MakeRecord("CIT000001", 20, 0)),
            "A second conviction for an unreleased citizen must be refused");
        Assert(law.Convictions.Count == 4, "A refused conviction must not be recorded");
        Assert(law.ConvictedTotal == 4, "A refused conviction must not inflate the counter");

        // 200 条上限：超出后丢弃最旧的，但累计金额与在押登记表都不受影响。
        FinancialLawState capped = new FinancialLawState();
        for (int i = 0; i < 260; i++)
        {
            FinancialLawRules.AddConviction(capped, MakeRecord(FinancialLawRules.CitizenIdFor(i), i, 10));
        }

        Assert(capped.Convictions.Count == 200, "The public list must keep at most 200 records");
        Assert(capped.ConvictedTotal == 260, "The counter must keep counting past the cap");
        Assert(Math.Abs(capped.ConfiscatedTotal - 2600d) < 0.0001d,
            "Trimmed records must still count towards the confiscation total");
        Assert(capped.Convictions[0].DayIndex == 259, "The retained records must be the newest ones");
        Assert(capped.Convictions[199].DayIndex == 60, "The oldest retained day must be 259 - 199");
        Assert(FinancialLawRules.JailedCount(capped) == 260,
            "The jail registry must NOT be trimmed by the public 200-record cap");
        Assert(FinancialLawRules.TrimConvictions(capped) == 0, "Trimming an in-range list must remove nothing");
    }

    private static void TestSentenceLifecycle()
    {
        FinancialLawState law = new FinancialLawState();
        Assert(FinancialLawRules.AddConviction(law, MakeRecord("CIT000123", 100, 500)),
            "The conviction must be recorded");
        Assert(law.Convictions[0].SentenceEndDay == 130, "The sentence end day must be recorded");
        Assert(law.ActiveSentences.Count == 1, "The jail registry must hold the sentence");
        Assert(FinancialLawRules.JailedCount(law) == 1, "The citizen must be counted as jailed");

        // 刑期到期自动释放：DueForRelease 只报到期的人。
        Assert(FinancialLawRules.DueForRelease(law, 129, 10).Count == 0, "The sentence must not expire early");
        List<string> due = FinancialLawRules.DueForRelease(law, 130, 10);
        Assert(due.Count == 1 && due[0] == "CIT000123", "The sentence must expire on the end day");

        // 手动释放与刑满释放共用同一条路径。
        Assert(FinancialLawRules.MarkReleased(law, "CIT000123"), "Releasing a jailed citizen must report a change");
        Assert(!FinancialLawRules.MarkReleased(law, "CIT000123"), "Releasing twice must report no change");
        Assert(law.Convictions[0].Released, "The public record must be flagged released");
        Assert(FinancialLawRules.JailedCount(law) == 0, "A released citizen must leave the jail registry");
        Assert(FinancialLawRules.FindActiveSentence(law, "CIT000123") == null, "The registry entry must be gone");
        Assert(FinancialLawRules.DueForRelease(law, 999, 10).Count == 0, "A released citizen is never due again");
        Assert(FinancialLawRules.UnreleasedIds(law, 10).Count == 0, "A released citizen needs no reconciliation");

        // 释放后可以再次被判决（重新判定用当时的嫌疑度）。
        Assert(FinancialLawRules.AddConviction(law, MakeRecord("CIT000123", 200, 100)),
            "A released citizen may be convicted again");
        Assert(law.Convictions.Count == 2, "The re-conviction must be a new record");
        Assert(law.ConvictedTotal == 2, "The re-conviction must count again");
        Assert(FinancialLawRules.JailedCount(law) == 1, "The re-convicted citizen is jailed again");

        // 清空公示名单**不影响**在押登记表（否则囚犯永远无法释放）。
        FinancialLawState cleared = new FinancialLawState();
        FinancialLawRules.AddConviction(cleared, MakeRecord("CIT000777", 50, 900));
        FinancialLawRules.ClearConvictions(cleared);
        Assert(cleared.Convictions.Count == 0, "Clearing must empty the public list");
        Assert(FinancialLawRules.JailedCount(cleared) == 1,
            "Clearing the public list must NOT affect the jail registry");
        Assert(FinancialLawRules.UnreleasedIds(cleared, 10).Count == 1,
            "The prisoner must still be reconciled after clearing");
        Assert(FinancialLawRules.DueForRelease(cleared, 100, 10).Count == 1,
            "The expired prisoner must still be released after clearing");
        Assert(Math.Abs(cleared.ConfiscatedTotal - 900d) < 0.0001d,
            "Clearing must not touch the confiscation total");
        Assert(cleared.ConvictedTotal == 1, "Clearing must not touch the conviction counter");
        Assert(Math.Abs(cleared.LawDrain - 0d) < 0.0001d,
            "The rules layer must not invent an inflation drain (the store does that)");

        // 每 tick 释放上限。
        FinancialLawState many = new FinancialLawState();
        for (int i = 0; i < 50; i++)
        {
            FinancialLawRules.AddConviction(many, MakeRecord(FinancialLawRules.CitizenIdFor(i), 10, 0));
        }

        Assert(many.ActiveSentences.Count == 50, "All 50 unreleased convictions must be registered");
        Assert(FinancialLawRules.DueForRelease(many, 100, FinancialLawState.kMaxReleasesPerTick).Count
            == FinancialLawState.kMaxReleasesPerTick, "The per-tick release cap must apply");
        Assert(FinancialLawRules.DueForRelease(many, 100, 0).Count == 0, "A zero cap releases nobody");
        Assert(FinancialLawRules.UnreleasedIds(many, 7).Count == 7, "The reconciliation list must respect its cap");

        // 自愈：在押登记表丢失时能从公示名单重建（否则那些囚犯永远无法释放）。
        FinancialLawState healed = new FinancialLawState();
        FinancialLawRules.AddConviction(healed, MakeRecord("CIT000888", 10, 0));
        healed.ActiveSentences.Clear();
        healed.EnsureInitialized();
        Assert(FinancialLawRules.JailedCount(healed) == 1, "The jail registry must be rebuilt from the public list");
    }

    private static void TestConvictionLimits()
    {
        // 契约 §5.1 的限流上限。
        Assert(FinancialLawState.kMaxScanPerSweep == 400, "The per-sweep scan cap must be 400");
        Assert(FinancialLawState.kMaxConvictionsPerSweep == 20, "The per-sweep conviction cap must be 20");
        Assert(FinancialLawState.kMaxConvictionRecords == 200, "The public list keeps at most 200 records");
        Assert(FinancialLawState.kMaxReleasesPerTick > 0 && FinancialLawState.kMaxReleasesPerTick <= 200,
            "The per-tick release cap must be sane");
        Assert(FinancialLawState.kMaxScanPerSweep > FinancialLawState.kMaxConvictionsPerSweep,
            "The scan budget must be larger than the conviction budget");

        // 扫描游标必须**轮转**：大地图上市民数远超 400，
        // 不轮转的话永远只审到同一批人。
        int total = 1000;
        int start = 950 % total;
        int limit = FinancialLawState.kMaxScanPerSweep;
        int scanned = 0;
        for (int i = 0; i < limit; i++)
        {
            int slot = start + i;
            if (slot >= total)
            {
                slot -= total;
            }

            Assert(slot >= 0 && slot < total, "A rotated slot must stay inside the population");
            scanned += 1;
        }

        Assert(scanned == 400, "A sweep must examine exactly the cap when enough citizens exist");
        Assert((start + scanned) % total == 350, "The next cursor must wrap around the city population");

        // 市民 id 必须稳定且可反解（游戏层靠它重新定位实体）。
        Assert(FinancialLawRules.CitizenIdFor(1234) == "CIT001234", "The citizen id must be zero-padded and stable");
        Assert(FinancialLawRules.CitizenIdFor(1234) == FinancialLawRules.CitizenIdFor(1234),
            "The citizen id must be deterministic");
        Assert(FinancialLawRules.CitizenIdFor(-5) == "CIT000000", "A negative index must floor at 0");
        Assert(FinancialLawRules.EntityIndexFromCitizenId("CIT001234") == 1234, "The citizen id must be reversible");
        Assert(FinancialLawRules.EntityIndexFromCitizenId("CIT000000") == 0, "Zero must round-trip");
        Assert(FinancialLawRules.EntityIndexFromCitizenId("nope") == -1, "A malformed id must not resolve");
        Assert(FinancialLawRules.EntityIndexFromCitizenId("CIT12x4") == -1, "A non-numeric id must not resolve");
        Assert(FinancialLawRules.EntityIndexFromCitizenId(null) == -1, "A null id must not resolve");
        Assert(FinancialLawRules.EntityIndexFromCitizenId("CIT") == -1, "A prefix-only id must not resolve");
        Assert(FinancialLawRules.EntityIndexFromCitizenId("001234") == -1,
            "A numeric id without the citizen prefix must not resolve");

        string versioned = FinancialLawRules.CitizenIdFor(1234, 42);
        Assert(versioned == "CIT001234:0000002A", "A versioned citizen id must carry the ECS version");
        Assert(versioned != FinancialLawRules.CitizenIdFor(1234, 43),
            "A recycled entity index with a new version must be a different citizen");
        Assert(FinancialLawRules.EntityIndexFromCitizenId(versioned) == 1234,
            "A versioned citizen id must preserve the entity index");
        Assert(FinancialLawRules.EntityVersionFromCitizenId(versioned) == 42,
            "A versioned citizen id must round-trip its version");
        Assert(FinancialLawRules.CitizenIdFor(1234, -1) == "CIT001234:00000000",
            "A negative entity version must floor at zero");
        Assert(FinancialLawRules.EntityVersionFromCitizenId("CIT001234") == -1,
            "A legacy id must not invent an entity version");
        Assert(FinancialLawRules.EntityVersionFromCitizenId("CIT001234:0000002A:00000001") == -1,
            "A citizen id must not contain multiple version separators");
        Assert(FinancialLawRules.EntityVersionFromCitizenId("CIT001234:0000002G") == -1,
            "A malformed version must not resolve");
        Assert(FinancialLawRules.EntityVersionFromCitizenId("CIT001234:000002A") == -1,
            "A version must contain exactly eight hexadecimal digits");

        // 降级姓名（契约：姓名取不到时用「市民 #N」）。
        Assert(FinancialLawRules.FallbackName(42) == "市民 #42", "The fallback name must follow the contract");
        Assert(FinancialLawRules.FallbackName(-1) == "市民 #0", "The fallback name must floor at 0");
    }

    private static void TestLawDrainInflation()
    {
        ExtensionStore.Reset("Law Drain City");
        ExtensionStore.UpdateInflation(0d, 0d, 0d, 0d, 100d, true);
        ExtensionStore.UpdateInflation(1000d, 0d, 0d, 0d, 100d, true);

        double drainedBefore = ExtensionStore.BuildSnapshot().inflation.drained;

        Assert(ExtensionStore.RecordConviction(
            "CIT000001", "甲", FinancialLawCatalog.Hoarding, "禁止囤积居奇", 80d, 30, 400, 1000, 5),
            "Recording a conviction must succeed");

        ExtensionSnapshot after = ExtensionStore.BuildSnapshot();
        Assert(Math.Abs(after.inflation.drained - (drainedBefore + 400d)) < 0.0001d,
            "Confiscation must be added to the inflation drain (contract: drained = tax + confiscation + fund)");
        Assert(Math.Abs(after.law.confiscatedTotal - 400d) < 0.0001d,
            "The public confiscation total must accumulate as well");
        Assert(after.law.convictedTotal == 1, "The conviction counter must be exposed");
        Assert(after.law.jailedNow == 1, "The jailed count must be exposed");
        Assert(Math.Abs(after.inflation.net - (after.inflation.injected - after.inflation.drained)) < 0.0001d,
            "net must stay self-consistent after a confiscation");
        Assert(after.law.convicted.Count == 1, "The public list must expose the conviction");
        Assert(after.law.convicted[0].citizenId == "CIT000001", "The citizen id must be exposed");
        Assert(after.law.convicted[0].articleId == FinancialLawCatalog.Hoarding, "The article id must be exposed");
        Assert(after.law.articles.Count == 5, "All 5 articles must be exposed");

        // 没有没收金额的判决不得影响 drained。
        double drainedAfterFirst = after.inflation.drained;
        Assert(ExtensionStore.RecordConviction(
            "CIT000002", "乙", FinancialLawCatalog.Hoarding, "禁止囤积居奇", 90d, 30, 0, 0, 6),
            "A conviction without confiscation must still be recorded");
        Assert(Math.Abs(ExtensionStore.BuildSnapshot().inflation.drained - drainedAfterFirst) < 0.0001d,
            "A zero-confiscation conviction must not change the inflation drain");

        // 清空公示名单不动累计没收、不动回笼、不放在押。
        ExtensionStore.ClearConvictions();
        ExtensionSnapshot cleared = ExtensionStore.BuildSnapshot();
        Assert(cleared.law.convicted.Count == 0, "clearConvictions must empty the public list");
        Assert(Math.Abs(cleared.law.confiscatedTotal - 400d) < 0.0001d,
            "clearConvictions must not reset the confiscation total");
        Assert(Math.Abs(cleared.inflation.drained - (drainedBefore + 400d)) < 0.0001d,
            "clearConvictions must not undo the inflation drain");
        Assert(cleared.law.convictedTotal == 2, "clearConvictions must not reset the conviction counter");
        Assert(cleared.law.jailedNow == 2, "clearConvictions must not release anybody");
        Assert(Math.Abs(ExtensionStore.SnapshotLaw().LawDrain - 400d) < 0.0001d,
            "The law drain must stay separate from the confiscation total");

        RegulationState regulation = new RegulationState();
        regulation.Injected = 1000d;
        regulation.Drained = 100d;
        regulation.PolicyDrain = 50d;
        regulation.Law.LawDrain = 400d;
        regulation.Base = 1000d;
        double expectedIndex = InflationRules.Index(1000d, 550d, 1000d);
        RegulationEngine.UpdateInflation(regulation, 0d, 0d, 0d, 100d, 1000d, true);
        Assert(Math.Abs(regulation.Index - expectedIndex) < 0.0001d,
            "A normal inflation refresh must include law confiscation in total drain");
        Assert(Math.Abs(RegulationEngine.NetLiquidity(regulation) - 450d) < 0.0001d,
            "Net liquidity must subtract tax, policy and law drains exactly once");

        regulation.Index = 100d;
        RegulationEngine.UpdateInflation(regulation, 0d, 0d, 0d, 0d, 1000d, false);
        Assert(Math.Abs(regulation.Index - expectedIndex) < 0.0001d,
            "A bridge outage must not drop law drain from the refreshed inflation index");
        Assert(Math.Abs(RegulationEngine.NetLiquidity(regulation) - 450d) < 0.0001d,
            "Net liquidity must remain consistent while the bridge is unavailable");
    }

    private static void TestLawStateRoundTrip()
    {
        FinancialLawState law = new FinancialLawState();
        law.SuspicionThreshold = 66d;
        law.JailDays = 45;
        law.ConfiscationPercent = 80d;
        law.LastSweepDay = 77;
        law.ScanCursor = 123;
        law.ScannedToday = 400;
        law.CrackdownActive = true;
        law.LawDrain = 700d;
        FinancialLawRules.SetArticleEnabled(law, FinancialLawCatalog.Hoarding, false);
        FinancialLawRules.AddConviction(law, MakeRecord("CIT000555", 60, 700));

        FinancialLawState copy = law.Clone();
        Assert(copy.Convictions.Count == 1, "A clone must keep the public list");
        Assert(copy.ActiveSentences.Count == 1, "A clone must keep the jail registry");
        Assert(!FinancialLawRules.IsArticleEnabled(copy, FinancialLawCatalog.Hoarding),
            "A clone must keep the article switches");
        Assert(Math.Abs(copy.SuspicionThreshold - 66d) < 0.0001d, "A clone must keep the threshold");
        Assert(copy.JailDays == 45, "A clone must keep the base jail term");
        Assert(Math.Abs(copy.ConfiscationPercent - 80d) < 0.0001d, "A clone must keep the confiscation percent");
        Assert(copy.LastSweepDay == 77 && copy.ScanCursor == 123 && copy.ScannedToday == 400,
            "A clone must keep the sweep bookkeeping");
        Assert(copy.CrackdownActive, "A clone must keep the crackdown flag");
        Assert(Math.Abs(copy.LawDrain - 700d) < 0.0001d, "A clone must keep the law drain");

        // 深拷贝：改副本（含列表元素）不能影响原状态。
        copy.Convictions[0].Released = true;
        copy.ActiveSentences[0].Released = true;
        copy.Articles[0].Enabled = false;
        Assert(!law.Convictions[0].Released, "Clone must deep-copy the conviction records");
        Assert(!law.ActiveSentences[0].Released, "Clone must deep-copy the jail registry records");
        Assert(FinancialLawRules.IsArticleEnabled(law, FinancialLawCatalog.ExcessiveTrading),
            "Clone must deep-copy the article switches");

        copy.Convictions.Clear();
        copy.ActiveSentences.Clear();
        copy.Articles.Clear();
        Assert(law.Convictions.Count == 1, "Clone must deep-copy the public list");
        Assert(law.ActiveSentences.Count == 1, "Clone must deep-copy the jail registry");
        Assert(law.Articles.Count == 5, "Clone must deep-copy the article list");

        // RegulationState / ExtensionState / ExtensionStore 全链路往返（模拟落盘再读回）。
        RegulationState regulation = new RegulationState();
        regulation.Law = law.Clone();
        regulation.EnsureInitialized();
        RegulationState regulationCopy = regulation.Clone();
        Assert(regulationCopy.Law != null, "RegulationState.Clone must carry the law state");
        Assert(regulationCopy.Law.Convictions.Count == 1, "RegulationState.Clone must keep the convictions");
        Assert(regulationCopy.Law.ActiveSentences.Count == 1, "RegulationState.Clone must keep the jail registry");

        ExtensionState envelope = new ExtensionState();
        envelope.Regulation = regulation.Clone();
        ExtensionStore.Reset("Law Round Trip");
        ExtensionStore.ImportState(envelope);

        RegulationState viaStore = ExtensionStore.SnapshotRegulation();
        Assert(viaStore.Law != null, "ImportState must restore the law state");
        Assert(viaStore.Law.Convictions.Count == 1, "ImportState must restore the convictions");
        Assert(Math.Abs(viaStore.Law.SuspicionThreshold - 66d) < 0.0001d, "ImportState must restore the threshold");
        Assert(viaStore.Law.JailDays == 45, "ImportState must restore the base jail term");
        Assert(FinancialLawRules.JailedCount(viaStore.Law) == 1, "ImportState must restore the jail registry");

        ExtensionSnapshot snapshot = ExtensionStore.BuildSnapshot();
        Assert(snapshot.law != null, "The snapshot must expose the law view");
        Assert(snapshot.law.enabled, "The law view must expose the master switch");
        Assert(snapshot.law.crackdownActive, "The law view must expose the crackdown flag");
        Assert(snapshot.law.convicted.Count == 1, "The law view must expose the public list");
        Assert(snapshot.law.jailedNow == 1, "The law view must expose the jailed count");
        Assert(snapshot.law.articles.Count == 5, "The law view must expose all 5 articles");
        Assert(snapshot.law.lastSweepDay == 77, "The law view must expose the last sweep day");
        Assert(snapshot.law.jailDays == 45, "The law view must expose the base jail term");
        Assert(Math.Abs(snapshot.law.confiscationPercent - 80d) < 0.0001d,
            "The law view must expose the confiscation percent");
        Assert(snapshot.law.convicted[0].citizenId == "CIT000555", "The conviction view must round-trip the id");
        Assert(snapshot.law.convicted[0].articleId == FinancialLawCatalog.Hoarding,
            "The conviction view must round-trip the article id");
        Assert(!snapshot.law.convicted[0].released, "The conviction view must round-trip the released flag");
        Assert(snapshot.law.convicted[0].jailDays == 30, "The conviction view must round-trip the jail term");
        Assert(snapshot.law.convicted[0].confiscated == 700, "The conviction view must round-trip the amount");

        LawArticleView articleView = null;
        for (int i = 0; i < snapshot.law.articles.Count; i++)
        {
            if (snapshot.law.articles[i].id == FinancialLawCatalog.Hoarding)
            {
                articleView = snapshot.law.articles[i];
            }
        }

        Assert(articleView != null, "Every catalog article must appear in the law view");
        Assert(!articleView.enabled, "The law view must mirror the article switch");
        Assert(!string.IsNullOrEmpty(articleView.name), "The article view needs a localized name");
        Assert(!string.IsNullOrEmpty(articleView.summary), "The article view needs a summary");

        // 防御性复制：改返回值不能影响 store。
        viaStore.Law.Convictions.Clear();
        Assert(ExtensionStore.SnapshotRegulation().Law.Convictions.Count == 1,
            "SnapshotRegulation must be a copy (law)");

        // ===== 触发器入口（store 侧）=====
        ExtensionStore.SetSuspicionThreshold(42d);
        Assert(Math.Abs(ExtensionStore.BuildSnapshot().law.suspicionThreshold - 42d) < 0.0001d,
            "setSuspicionThreshold must apply");
        ExtensionStore.SetSuspicionThreshold(-5d);
        Assert(Math.Abs(ExtensionStore.BuildSnapshot().law.suspicionThreshold) < 0.0001d,
            "A negative threshold must clamp to 0");

        ExtensionStore.SetJailDays(400);
        Assert(ExtensionStore.BuildSnapshot().law.jailDays == 360, "setJailDays must clamp to the contract maximum");
        ExtensionStore.SetJailDays(60);
        Assert(ExtensionStore.BuildSnapshot().law.jailDays == 60, "setJailDays must apply a legal value");

        ExtensionStore.SetConfiscationPercent(150d);
        Assert(Math.Abs(ExtensionStore.BuildSnapshot().law.confiscationPercent - 100d) < 0.0001d,
            "setConfiscationPercent must clamp to 100");

        Assert(ExtensionStore.ToggleArticle(FinancialLawCatalog.Hoarding), "toggleArticle must report a change");
        Assert(!ExtensionStore.ToggleArticle("nope"), "toggleArticle must refuse unknown ids");
        Assert(ExtensionStore.IsLawEnforcementActive(), "All 5 articles on must keep enforcement active");

        // 只留一条也应继续执法；全部关闭才停。
        Assert(ExtensionStore.ToggleArticle(FinancialLawCatalog.ExcessiveTrading), "Toggling another must work");
        Assert(ExtensionStore.ToggleArticle(FinancialLawCatalog.ExcessiveLeverage), "Toggling another must work");
        Assert(ExtensionStore.ToggleArticle(FinancialLawCatalog.MarketManipulation), "Toggling another must work");
        Assert(ExtensionStore.ToggleArticle(FinancialLawCatalog.Hoarding), "Toggling another must work");
        Assert(ExtensionStore.IsLawEnforcementActive(), "The remaining article must keep enforcement on");

        Assert(ExtensionStore.ToggleArticle(FinancialLawCatalog.InsiderTrading),
            "Toggling the last article must report a change");
        Assert(!ExtensionStore.IsLawEnforcementActive(), "Disabling every article must stop enforcement");
        Assert(ExtensionStore.ToggleArticle(FinancialLawCatalog.InsiderTrading),
            "Re-enabling an article must report a change");
        Assert(ExtensionStore.IsLawEnforcementActive(), "Re-enabling an article must restore enforcement");

        ExtensionStore.SetLawEnabled(false);
        Assert(!ExtensionStore.BuildSnapshot().law.enabled, "setLawEnabled must flip the master switch");
        Assert(!ExtensionStore.IsLawEnforcementActive(), "A disabled master switch must stop enforcement");
        ExtensionStore.SetLawEnabled(true);
        Assert(ExtensionStore.IsLawEnforcementActive(), "Re-enabling the master switch must restore enforcement");

        // 专项打击。
        ExtensionStore.RequestCrackdown();
        Assert(ExtensionStore.IsCrackdownRequested(), "launchCrackdown must queue a crackdown");
        Assert(ExtensionStore.ConsumeCrackdown(), "The crackdown must be consumable");
        Assert(!ExtensionStore.IsCrackdownRequested(), "A consumed crackdown must clear");
        Assert(!ExtensionStore.ConsumeCrackdown(), "Consuming twice must report nothing");

        // 释放请求队列 + 标记释放。
        Assert(ExtensionStore.RequestConvictRelease("CIT000555"), "releaseConvict must queue a known convict");
        Assert(!ExtensionStore.RequestConvictRelease("CIT999999"), "releaseConvict must refuse an unknown convict");
        Assert(ExtensionStore.HasPendingReleases(), "The queue must hold the request");
        List<string> pending = ExtensionStore.TakePendingReleases(10);
        Assert(pending.Count == 1 && pending[0] == "CIT000555", "TakePendingReleases must return the queued id");
        Assert(!ExtensionStore.HasPendingReleases(), "The queue must be empty after taking");

        ExtensionStore.RequeueRelease("CIT000555");
        Assert(ExtensionStore.HasPendingReleases(), "RequeueRelease must put the request back");
        ExtensionStore.TakePendingReleases(10);

        Assert(ExtensionStore.MarkConvictReleased("CIT000555"), "MarkConvictReleased must flag the record");
        Assert(!ExtensionStore.MarkConvictReleased("CIT000555"), "MarkConvictReleased must be idempotent");
        Assert(ExtensionStore.BuildSnapshot().law.jailedNow == 0, "Releasing must lower the jailed count");
        Assert(ExtensionStore.BuildSnapshot().law.convicted[0].released,
            "The public record must be flagged released after a release");
    }

    /// <summary>
    /// 押送进监狱的**纯决策**（Game 层只做写入，判定全在这里）。
    ///
    /// 口径依据（IL 已核对）：囚犯人数 = 监狱建筑的 Occupant 缓冲长度；
    /// 押送 = 给市民写一条 TripNeeded { Purpose = GoingToPrison(19), TargetAgent = 监狱建筑 }。
    /// </summary>
    private static void TestPrisonEscort()
    {
        // 与游戏枚举逐字一致。
        Assert(FinancialLawRules.kPurposeGoingToPrison == 19,
            "The GoingToPrison purpose must match the game enum value (19)");
        Assert(FinancialLawRules.kPrisonTripPriority == 128,
            "The escort trip priority must match the game's GoToPrison (128)");

        // 没有监狱 → 不押送。
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[0], new int[0]) == -1,
            "With no prison at all there is nothing to escort to");
        Assert(FinancialLawRules.SelectPrisonWithSpace(null, null) == -1,
            "A null prison list must not throw");
        Assert(!FinancialLawRules.CanEscort(-1), "No selected prison means no escort");

        // 有监狱但满员 → 不押送（只对空位内的人数押送）。
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[] { 2 }, new int[] { 2 }) == -1,
            "A full prison must not accept another prisoner");
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[] { 2 }, new int[] { 3 }) == -1,
            "An over-capacity prison must not accept another prisoner");
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[] { 0 }, new int[] { 0 }) == -1,
            "A prison with zero capacity must be skipped");

        // 有空位 → 选中（跳过满员的那一所）。
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[] { 2 }, new int[] { 0 }) == 0,
            "A prison with free beds must be selected");
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[] { 2 }, new int[] { 1 }) == 0,
            "One free bed is enough");
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[] { 10, 3 }, new int[] { 10, 0 }) == 1,
            "The first prison with free beds must win, skipping the full one");
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[] { 0, 4 }, new int[] { 0, 1 }) == 1,
            "A zero-capacity prison must be skipped in favour of a real one");
        Assert(FinancialLawRules.SelectPrisonWithSpace(new int[] { 5 }, new int[] { -3 }) == 0,
            "A negative occupancy must be treated as empty");
        Assert(FinancialLawRules.CanEscort(0), "A selected prison means escort is allowed");

        // 幂等：已经有 GoingToPrison 或人已经在监狱里，就不再写出行需求。
        Assert(FinancialLawRules.NeedsPrisonEscort(false, false),
            "A citizen with no prison trip and not in prison needs an escort");
        Assert(!FinancialLawRules.NeedsPrisonEscort(true, false),
            "An existing GoingToPrison trip must not be duplicated (idempotent)");
        Assert(!FinancialLawRules.NeedsPrisonEscort(false, true),
            "A citizen already inside the prison needs no escort");
        Assert(!FinancialLawRules.NeedsPrisonEscort(true, true),
            "Both conditions set must also skip");

        Assert(FinancialLawRules.ContainsGoingToPrison(new int[] { 19, 3 }),
            "An existing GoingToPrison purpose must be detected");
        Assert(!FinancialLawRules.ContainsGoingToPrison(new int[] { 3, 4 }),
            "Other purposes must not be mistaken for GoingToPrison");
        Assert(!FinancialLawRules.ContainsGoingToPrison(new int[0]), "An empty trip list has no prison trip");
        Assert(!FinancialLawRules.ContainsGoingToPrison(null), "A null trip list must not throw");

        // 释放时清理：只清"已释放且人还占着监狱床位"的那一条。
        Assert(FinancialLawRules.NeedsOccupancyCleanup(true, true),
            "Releasing a citizen still inside a prison must clean up the occupancy");
        Assert(!FinancialLawRules.NeedsOccupancyCleanup(true, false),
            "A released citizen outside the prison needs no cleanup");
        Assert(!FinancialLawRules.NeedsOccupancyCleanup(false, true),
            "A citizen still serving time must keep the occupancy");

        // 剩余刑期：用于把 Criminal.m_JailTime 对齐到子项目自己的排期。
        Assert(FinancialLawRules.RemainingJailDays(130, 100) == 30, "30 days remain");
        Assert(FinancialLawRules.RemainingJailDays(130, 129) == 1, "At least one day must remain");
        Assert(FinancialLawRules.RemainingJailDays(130, 200) == 1, "An overdue sentence floors at 1 day");
        Assert(FinancialLawRules.RemainingJailDays(10000, 0) == 720, "The remaining term caps at 720 days");
        Assert(FinancialLawRules.RemainingJailDays(130, 130) == 1, "The end day itself floors at 1 day");

        // ===== 姓名自愈：老存档里被拼错的姓名（FIRST_NAME·阿尔伯特）必须能被真名覆盖 =====
        FinancialLawState named = new FinancialLawState();
        FinancialLawRules.AddConviction(named, MakeRecord("CIT000999", 10, 0));
        named.Convictions[0].Name = "FIRST_NAME·阿尔伯特";
        named.ActiveSentences[0].Name = "FIRST_NAME·阿尔伯特";

        Assert(FinancialLawRules.UpdateConvictionName(named, "CIT000999", "皮尔森·阿尔伯特"),
            "Refreshing a stale conviction name must report a change");
        Assert(named.Convictions[0].Name == "皮尔森·阿尔伯特",
            "The public list must take the real name");
        Assert(named.ActiveSentences[0].Name == "皮尔森·阿尔伯特",
            "The jail registry must take the real name too");
        Assert(!FinancialLawRules.UpdateConvictionName(named, "CIT000999", "皮尔森·阿尔伯特"),
            "Refreshing with the same name must report no change");
        Assert(!FinancialLawRules.UpdateConvictionName(named, "CIT999999", "某人"),
            "Refreshing an unknown citizen must be refused");
        Assert(!FinancialLawRules.UpdateConvictionName(named, "CIT000999", null),
            "A null name must be refused");
        Assert(!FinancialLawRules.UpdateConvictionName(null, "CIT000999", "某人"),
            "A null state must be refused");

        // ===== 涨跌停量纲（问题 2 的结论用断言锁住）=====
        // priceLimitPercent 的单位是「百分数」：默认 10（=10%），0 = 不限制，上限 100。
        Assert(Math.Abs(RegulationState.kDefaultPriceLimitPercent - 10d) < 0.0001d,
            "The default price limit is 10 (percent)");
        Assert(Math.Abs(RegulationRules.kMaxPriceLimitPercent - 100d) < 0.0001d,
            "100 is the clamp ceiling for the price limit (percent)");

        // widen_limit 是**乘 2**：基准 10 → 20；基准 50（设置滑条上限）→ 100（被上限夹住）。
        PolicyEffect widen = new PolicyEffect();
        widen.PriceLimitMultiplier = 2d;
        Assert(Math.Abs(RegulationRules.ApplyPriceLimit(10d, new PolicyEffect[] { widen }) - 20d) < 0.0001d,
            "widen_limit doubles a 10% base to 20%");
        Assert(Math.Abs(RegulationRules.ApplyPriceLimit(50d, new PolicyEffect[] { widen }) - 100d) < 0.0001d,
            "A 50% base doubled by widen_limit lands exactly on the 100% ceiling (this is the screenshot case)");
        Assert(Math.Abs(RegulationRules.ApplyPriceLimit(80d, new PolicyEffect[] { widen }) - 100d) < 0.0001d,
            "The effective value can never exceed the 100% ceiling");

        // ===== 当前使用的主机制：补上"抵达落位" =====
        // IL 证据：CitizenArriveJob 的 GoingToPrison 分支（IL_04BE）要求 CurrentBuilding
        // 此刻已经是监狱，否则只移除 TravelPurpose（IL_051C）—— 所以只写 TripNeeded 走不通，
        // 必须把 CurrentBuilding + Arrived 补上（游戏自己在"抵达"时也是这么写的）。
        Assert(FinancialLawRules.NeedsArrivalFinalization(false, false),
            "A citizen not yet in the prison needs the arrival finalization");
        Assert(FinancialLawRules.NeedsArrivalFinalization(false, true),
            "Not pointing at the prison must still need the finalization");
        Assert(FinancialLawRules.NeedsArrivalFinalization(true, false),
            "Pointing at the prison but not yet an occupant still needs the finalization");
        Assert(!FinancialLawRules.NeedsArrivalFinalization(true, true),
            "A citizen already registered in the prison needs nothing (idempotent)");

        // ===== 兜底「直接落位」（默认关）：只在还没占用时写 =====
        Assert(FinancialLawRules.NeedsDirectOccupancy(false),
            "The direct-occupancy fallback must write when the citizen is not listed yet");
        Assert(!FinancialLawRules.NeedsDirectOccupancy(true),
            "The direct-occupancy fallback must be idempotent");
    }

    /// <summary>
    /// 显示名格式化（公司真名解析的核心）。
    ///
    /// 背景：CS2 的 Formatted 名用**具名占位符**，`string.Format` 会抛
    /// "Input string was not in a correct format"（.NET 只认 {0}），
    /// 过去因此把公司名一路回退成生成名「本区第 N 家…企业」。
    /// 这里保证：**只要格式串非空，就一定能拿到可读文本**。
    /// </summary>
    private static void TestNameFormat()
    {
        // .NET 位置占位符原样可用。
        Assert(NameFormatRules.Format("{0}公司", new string[] { "甲" }) == "甲公司",
            "Positional placeholders must keep working through string.Format");
        Assert(NameFormatRules.Format("{0}·{1}", new string[] { "甲", "乙" }) == "甲·乙",
            "Multiple positional placeholders must work");

        // 具名占位符（.NET 会抛异常的那种）——按出现顺序替换。
        Assert(NameFormatRules.Format("{NAME}", new string[] { "天际线重工" }) == "天际线重工",
            "Named placeholders must be substituted in order (this is what string.Format cannot do)");
        Assert(NameFormatRules.Format("{$NAME}", new string[] { "天际线重工" }) == "天际线重工",
            "Dollar-prefixed named placeholders must be substituted");
        Assert(NameFormatRules.Format("[NAME]", new string[] { "天际线重工" }) == "天际线重工",
            "Bracket placeholders must be substituted");
        Assert(NameFormatRules.Format("{CompanyName} 股份有限公司", new string[] { "甲" }) == "甲 股份有限公司",
            "A named placeholder inside a longer pattern must be replaced in place");
        Assert(NameFormatRules.Format("{0}-{NAME}", new string[] { "甲", "乙" }) == "甲-乙",
            "Positional and named placeholders must both resolve");

        // 含中文与标点的模板不能被破坏。
        Assert(NameFormatRules.Format("「{NAME}」贸易行", new string[] { "甲乙" }) == "「甲乙」贸易行",
            "Chinese text around the placeholder must be preserved");
        Assert(NameFormatRules.Format("{{中文}}", new string[] { "x" }) == "{中文}",
            "Escaped braces must be unescaped");

        // 缺参数：不得回退成生成名，而是给"去掉占位符的可读文本"。
        string missing = NameFormatRules.Format("前缀 {0} 中缀 {1} 后缀", new string[] { "只有一个" });
        Assert(!string.IsNullOrEmpty(missing), "A missing argument must still produce readable text");
        Assert(missing.IndexOf('{') < 0, "No raw placeholder may survive a missing-argument fallback");
        Assert(missing.IndexOf("前缀", StringComparison.Ordinal) >= 0, "Readable text must keep the literal parts");

        // 多余占位符（参数比占位符少）同上。
        string extra = NameFormatRules.Format("{A}{B}{C}", new string[] { "一" });
        Assert(extra.IndexOf('{') < 0, "Extra placeholders must not survive either");

        // 空格式串 / null：返回空串（由调用方决定降级）。
        Assert(NameFormatRules.Format(null, new string[] { "x" }) == string.Empty, "A null format yields an empty string");
        Assert(NameFormatRules.Format(string.Empty, new string[] { "x" }) == string.Empty,
            "An empty format yields an empty string");

        // 没有参数时也必须给出可读文本（不能返回 null）。
        string noArgs = NameFormatRules.Format("{NAME}公司", new string[0]);
        Assert(noArgs == "公司", "With no arguments the placeholders must be stripped, keeping the literal text");

        // 去掉占位符 + 清理多余空格。
        Assert(NameFormatRules.StripPlaceholders("在 {NAME} 工作") == "在 工作",
            "Stripping must keep the surrounding literal text");
        Assert(NameFormatRules.CollapseSpaces("a   b  ") == "a b", "Collapsed spaces must be trimmed");

        // 辅助判定。
        Assert(NameFormatRules.HasPlaceholders("{0}"), "A brace must be detected as a placeholder");
        Assert(NameFormatRules.HasPlaceholders("[NAME]"), "A bracket must be detected as a placeholder");
        Assert(!NameFormatRules.HasPlaceholders("普通名字"), "Plain text has no placeholders");
        Assert(NameFormatRules.LooksLikePlaceholder("CompanyName"), "An identifier-like token is a placeholder name");
        Assert(!NameFormatRules.LooksLikePlaceholder("甲 乙"), "A token with spaces is not a placeholder name");
        Assert(NameFormatRules.LooksUsable("甲"), "Chinese text is usable");
        Assert(!NameFormatRules.LooksUsable("  ---  "), "Punctuation-only text is not usable");

        // 关键回归：**可格式化但参数缺失时，绝不能变成生成名**。
        string degraded = NameFormatRules.Format("本区 {0} 企业", new string[0]);
        Assert(degraded == "本区 企业",
            "A format with no arguments must degrade to the stripped-but-readable text, never to a generated name");

        // ===== 按占位符名匹配（CS2 的真实形状：m_NameArgs = [name, value, name, value, ...]）=====
        // 实测样例：format="{LAST_NAME}·{FIRST_NAME}"
        //           args   = ["LAST_NAME","皮尔森","FIRST_NAME","奥菲利亚"]
        string[] pairNames = new string[] { "LAST_NAME", "FIRST_NAME" };
        string[] pairValues = new string[] { "皮尔森", "奥菲利亚" };

        Assert(NameFormatRules.FormatNamed("{LAST_NAME}·{FIRST_NAME}", pairNames, pairValues) == "皮尔森·奥菲利亚",
            "Named placeholders must resolve BY NAME so the surname comes first (the real game sample)");
        Assert(NameFormatRules.FormatNamed("{FIRST_NAME} {LAST_NAME}", pairNames, pairValues) == "奥菲利亚 皮尔森",
            "The same pair map must follow what the format asks for, not the argument order");
        Assert(NameFormatRules.FormatNamed("{LAST_NAME}", pairNames, pairValues) == "皮尔森",
            "A single named placeholder must pick its own value");
        Assert(NameFormatRules.FormatNamed("{$LAST_NAME}", pairNames, pairValues) == "皮尔森",
            "A dollar-prefixed named placeholder must still match by name");

        // 名字查不到 → 退回按出现顺序（仍然有信息量，不会 null）。
        Assert(NameFormatRules.FormatNamed("{UNKNOWN}", pairNames, pairValues) == "皮尔森",
            "An unknown placeholder name must fall back to the ordered argument");

        // 扁平参数列表（不成对）时按顺序仍然可用（向后兼容）。
        Assert(NameFormatRules.FormatNamed("{X}·{Y}", null, new string[] { "甲", "乙" }) == "甲·乙",
            "A flat argument list must still work in order");

        // 具名占位符识别（决定是否交给 string.Format）。
        Assert(NameFormatRules.HasNamedPlaceholder("{LAST_NAME}"), "A named placeholder must be detected");
        Assert(!NameFormatRules.HasNamedPlaceholder("{0} {1}"), "Positional-only formats are not 'named'");
        Assert(!NameFormatRules.HasNamedPlaceholder("普通文本"), "Plain text has no named placeholder");

        // ===== 市民名场景（法规页公示名单用的就是这条）=====
        // 游戏实测：format="{LAST_NAME}·{FIRST_NAME}"
        //           args = ["FIRST_NAME","阿尔伯特","LAST_NAME","皮尔森"]
        // 这里**参数顺序与格式顺序不同** —— 正是它暴露了"按出现顺序"是错的。
        string[] citizenNames = new string[] { "FIRST_NAME", "LAST_NAME" };
        string[] citizenValues = new string[] { "阿尔伯特", "皮尔森" };

        Assert(NameFormatRules.FormatNamed("{LAST_NAME}·{FIRST_NAME}", citizenNames, citizenValues)
            == "皮尔森·阿尔伯特",
            "A citizen name must be resolved by placeholder name, so the surname comes first");
        Assert(NameFormatRules.FormatNamed("{LAST_NAME}·{FIRST_NAME}", citizenNames, citizenValues)
            != "FIRST_NAME·阿尔伯特",
            "The ordered-arguments bug must never reproduce the leaked placeholder name");

        // 值/名字混排（真实 CS2 参数：偶数位是名字、奇数位是值）。
        string[] mixedArgs = new string[]
        {
            "LAST_NAME", "Assets.CITIZEN_SURNAME_FEMALE:91",
            "FIRST_NAME", "Assets.CITIZEN_NAME_FEMALE:40"
        };
        string[] mixedNames = new string[] { mixedArgs[0], mixedArgs[2] };
        string[] mixedValues = new string[] { "皮尔森", "奥菲利亚" };
        Assert(NameFormatRules.FormatNamed("{LAST_NAME}·{FIRST_NAME}", mixedNames, mixedValues) == "皮尔森·奥菲利亚",
            "The real CS2 name/value pairing must produce surname-first output");

        // 占位符名**不得**泄漏到输出里（回归：截图里的 FIRST_NAME·阿尔伯特）。
        string leaked = NameFormatRules.FormatNamed("{LAST_NAME}·{FIRST_NAME}", mixedNames, mixedValues);
        Assert(leaked.IndexOf("FIRST_NAME", StringComparison.Ordinal) < 0
            && leaked.IndexOf("LAST_NAME", StringComparison.Ordinal) < 0,
            "No raw placeholder name may leak into the formatted result");
    }

    /// <summary>
    /// 上架前一轮的三项需求：
    /// ① 涨跌停 **0 = 不限制** 必须全链路保留；
    /// ② 「一键审批」批量批准（幂等 + 跳过未达门槛 + 限批）；
    /// ③ 三套法规参数预设（宽松 / 中性 / 严格，契约 §4.1）。
    /// </summary>
    private static void TestPreRelease()
    {
        // ============ ① 0 = 不限制 ============
        RegulationState limit = new RegulationState();

        limit.PriceLimitPercent = 0d;
        limit.EnsureInitialized();
        Assert(Math.Abs(limit.PriceLimitPercent) < 0.0001d,
            "0 must survive normalization: it means 'no price limit'");
        Assert(RegulationRules.IsPriceLimitUnlimited(0d), "0 is the unlimited marker");
        Assert(!RegulationRules.IsPriceLimitUnlimited(10d), "10 is a real limit");
        Assert(Math.Abs(RegulationRules.ApplyPriceLimit(0d, new PolicyEffect[0])) < 0.0001d,
            "A 0 base must stay 0 (unlimited) through the policy layer");

        PolicyEffect widen = new PolicyEffect();
        widen.PriceLimitMultiplier = 2d;
        Assert(Math.Abs(RegulationRules.ApplyPriceLimit(0d, new PolicyEffect[] { widen })) < 0.0001d,
            "Even widen_limit must not turn 'no limit' into a real limit");

        limit.PriceLimitPercent = 10d;
        limit.EnsureInitialized();
        Assert(Math.Abs(limit.PriceLimitPercent - 10d) < 0.0001d, "10 stays 10");

        limit.PriceLimitPercent = 100d;
        limit.EnsureInitialized();
        Assert(Math.Abs(limit.PriceLimitPercent - 100d) < 0.0001d, "100 is the ceiling and survives");

        limit.PriceLimitPercent = 250d;
        limit.EnsureInitialized();
        Assert(Math.Abs(limit.PriceLimitPercent - 100d) < 0.0001d, "Above the ceiling clamps to 100");

        limit.PriceLimitPercent = -5d;
        limit.EnsureInitialized();
        Assert(Math.Abs(limit.PriceLimitPercent - 10d) < 0.0001d, "A negative value falls back to 10");

        limit.PriceLimitPercent = double.NaN;
        limit.EnsureInitialized();
        Assert(Math.Abs(limit.PriceLimitPercent - 10d) < 0.0001d, "NaN falls back to 10");

        // 引擎写入 0 也要保留，并且快照必须如实上报 0（主模组据此"不设限"）。
        RegulationState engine = new RegulationState();
        Assert(RegulationEngine.SetPriceLimit(engine, 0d), "setPriceLimit(0) must be accepted");
        Assert(Math.Abs(engine.PriceLimitPercent) < 0.0001d, "setPriceLimit(0) must be stored as 0");
        Assert(Math.Abs(RegulationEngine.Resolve(engine).PriceLimitPercent) < 0.0001d,
            "The resolved view must report 0 (unlimited) to the main mod");

        // ============ ③ 法规参数预设 ============
        LawPreset[] presets = LawPresetCatalog.All();
        Assert(presets.Length == 3, "There must be exactly three law presets");

        LawPreset loose = LawPresetCatalog.Find(LawPresetId.Loose);
        LawPreset neutral = LawPresetCatalog.Find(LawPresetId.Neutral);
        LawPreset strict = LawPresetCatalog.Find(LawPresetId.Strict);
        Assert(loose != null && neutral != null && strict != null, "All three preset ids must resolve");

        Assert(Math.Abs(loose.SuspicionThreshold - 85d) < 0.0001d && loose.JailDays == 10
            && Math.Abs(loose.ConfiscationPercent - 50d) < 0.0001d,
            "loose = threshold 85 / 10 days / 50% (contract 4.1)");
        Assert(Math.Abs(neutral.SuspicionThreshold - 70d) < 0.0001d && neutral.JailDays == 30
            && Math.Abs(neutral.ConfiscationPercent - 100d) < 0.0001d,
            "neutral = threshold 70 / 30 days / 100% (the contract defaults)");
        Assert(Math.Abs(strict.SuspicionThreshold - 50d) < 0.0001d && strict.JailDays == 120
            && Math.Abs(strict.ConfiscationPercent - 100d) < 0.0001d,
            "strict = threshold 50 / 120 days / 100% (contract 4.1)");

        Assert(loose.SuspicionThreshold > strict.SuspicionThreshold,
            "Loose must require a HIGHER suspicion than strict");
        Assert(loose.JailDays < strict.JailDays, "Loose must sentence for SHORTER than strict");
        Assert(loose.ConfiscationPercent < strict.ConfiscationPercent,
            "Loose must confiscate LESS than strict");

        FinancialLawState law = new FinancialLawState();
        Assert(LawPresetCatalog.Apply(law, LawPresetId.Strict), "Applying the strict preset must report a change");
        Assert(Math.Abs(law.SuspicionThreshold - 50d) < 0.0001d && law.JailDays == 120,
            "The strict preset must be written into the law state");
        Assert(!LawPresetCatalog.Apply(law, LawPresetId.Strict),
            "Applying the same preset twice must report no change");
        Assert(LawPresetCatalog.Apply(law, LawPresetId.Loose), "Applying the loose preset must report a change");
        Assert(Math.Abs(law.SuspicionThreshold - 85d) < 0.0001d && law.JailDays == 10
            && Math.Abs(law.ConfiscationPercent - 50d) < 0.0001d,
            "The loose preset must be written into the law state");
        Assert(!LawPresetCatalog.Apply(law, "nope"), "An unknown preset id must be refused");
        Assert(law.Articles.Count == 5, "Presets must not touch the per-article switches");

        // store 侧 + 快照暴露
        ExtensionStore.Reset("Preset City");
        Assert(ExtensionStore.ApplyLawPreset(LawPresetId.Strict), "The store must apply a preset");
        LawView presetView = ExtensionStore.BuildSnapshot().law;
        Assert(Math.Abs(presetView.suspicionThreshold - 50d) < 0.0001d && presetView.jailDays == 120,
            "The snapshot must expose the applied preset");
        Assert(presetView.presets.Count == 3, "The snapshot must expose all three presets");
        Assert(presetView.presets[0].id == LawPresetId.Loose, "Preset order must be loose/neutral/strict");
        Assert(!ExtensionStore.ApplyLawPreset("nope"), "The store must refuse an unknown preset");

        // ============ ② 一键审批 ============
        ExtensionStore.Reset("Bulk City");
        ExtensionStore.RegisterCompany("COMP000101", "甲", "工业", 800, 600, 3);
        ExtensionStore.RegisterCompany("COMP000102", "乙", "商业", 900, 700, 3);
        ExtensionStore.RegisterCompany("COMP000103", "丙", "办公", 50, 20, 3);

        RegulationState bulk = ExtensionStore.SnapshotRegulation();
        int approved;
        int skipped;

        ListingSystem.ApproveEligible(bulk, 4, 0, out approved, out skipped);
        Assert(approved == 2, "Two eligible companies must be approved in one shot");
        Assert(skipped == 1, "The below-threshold company must be skipped");
        Assert(ListingSystem.AwaitingRegistration(bulk).Count == 2,
            "Both approved companies must be waiting for registration");

        ListingSystem.ApproveEligible(bulk, 4, 0, out approved, out skipped);
        Assert(approved == 0, "A second bulk approve must be idempotent (nothing new to approve)");
        Assert(skipped == 3, "All three companies are skipped on the second run");

        // 限批：maxBatch=1 时一次只批 1 家（界面据此显示进度）
        RegulationState limited = ExtensionStore.SnapshotRegulation();
        ListingSystem.ApproveEligible(limited, 5, 1, out approved, out skipped);
        Assert(approved == 1, "maxBatch=1 must approve exactly one company");
        Assert(skipped == 2, "The remaining eligible company is reported as skipped in this batch");

        // store 侧的分批驱动
        ExtensionStore.Reset("Bulk Step City");
        ExtensionStore.RegisterCompany("COMP000201", "甲", "工业", 800, 600, 3);
        ExtensionStore.RequestBulkApprove();
        Assert(ExtensionStore.IsBulkApproveActive(), "Requesting a bulk approve must arm the flag");

        int totalApproved = 0;
        bool more = true;
        int guard = 0;
        while (more && guard < 10)
        {
            more = ExtensionStore.StepBulkApprove(6, 25, out approved, out skipped);
            totalApproved += approved;
            guard += 1;
        }

        Assert(totalApproved == 1, "The batched bulk approve must approve the eligible company exactly once");
        Assert(ExtensionStore.BuildSnapshot().listings.bulkApproved == 1,
            "The snapshot must report the bulk approve count");
        Assert(!ExtensionStore.IsBulkApproveActive(), "The bulk approve must finish and clear the flag");
    }

    /// <summary>
    /// 契约 §7：因债务违约死亡 —— 组合触发（聚合侧 + 归因侧）、边界、每天上限、
    /// 幂等、候选人实体不存在时安全跳过、**开关关闭时零动作**。
    /// </summary>
    private static void TestDebtDeath()
    {
        // ===== 聚合侧：真实爆仓数据缺失一律不触发 =====
        Assert(DebtDeathRules.AggregateConfirms(true, 3, 50000d, 700, 0d),
            "A real liquidation aggregate must confirm the trigger");
        Assert(!DebtDeathRules.AggregateConfirms(false, 3, 50000d, 700, 0d),
            "No data from the main mod must never trigger");
        Assert(!DebtDeathRules.AggregateConfirms(true, 0, 50000d, 700, 0d),
            "Zero liquidations must never trigger");
        Assert(!DebtDeathRules.AggregateConfirms(true, 3, 50000d, -1, 0d),
            "A missing last-liquidation day must never trigger");
        Assert(!DebtDeathRules.AggregateConfirms(true, 3, 10d, 700, 1000d),
            "A loss below the floor must never trigger");
        Assert(DebtDeathRules.AggregateConfirms(true, 1, 1000d, 700, 1000d),
            "The loss floor is inclusive");

        // ===== 归因侧（代理模型）=====
        Assert(Math.Abs(DebtDeathRules.AttributionWeight(100d, 100000d) - 1d) < 0.0001d,
            "A maximally suspicious, maximally wealthy citizen has weight 1");
        Assert(Math.Abs(DebtDeathRules.AttributionWeight(0d, 100000d)) < 0.0001d,
            "Zero suspicion means zero weight");
        Assert(Math.Abs(DebtDeathRules.AttributionWeight(100d, 0d)) < 0.0001d,
            "Zero wealth means zero weight");
        Assert(Math.Abs(DebtDeathRules.AttributionWeight(200d, 500000d) - 1d) < 0.0001d,
            "Weights are clamped to 1");

        Assert(Math.Abs(DebtDeathRules.AttributedLoss(100000d, 1d, 4d) - 25000d) < 0.0001d,
            "The aggregate loss is shared by weight");
        Assert(Math.Abs(DebtDeathRules.AttributedLoss(100000d, 0d, 4d)) < 0.0001d,
            "A zero weight gets no attributed loss");
        Assert(Math.Abs(DebtDeathRules.AttributedLoss(100000d, 1d, 0d)) < 0.0001d,
            "A zero total weight attributes nothing");

        Assert(Math.Abs(DebtDeathRules.DebtRatioPercent(50000d, 100000d) - 50d) < 0.0001d,
            "Debt ratio is the attributed loss over household wealth");
        Assert(Math.Abs(DebtDeathRules.DebtRatioPercent(50000d, 0d) - 100d) < 0.0001d,
            "Zero wealth is treated as a 100% debt ratio (nothing left to repay with)");
        Assert(Math.Abs(DebtDeathRules.DebtRatioPercent(0d, 100000d)) < 0.0001d,
            "No attributed loss means no debt ratio");

        // ===== 单名市民的触发边界 =====
        Assert(DebtDeathRules.ShouldTrigger(true, 0d, 100d, 60d, 50000d, 100d),
            "Exactly at the threshold must trigger");
        Assert(!DebtDeathRules.ShouldTrigger(true, 0d, 100d, 60d, 50000d, 99.9d),
            "Just below the threshold must NOT trigger");
        Assert(!DebtDeathRules.ShouldTrigger(false, 0d, 100d, 60d, 50000d, 500d),
            "The master switch off must never trigger (zero action)");
        Assert(!DebtDeathRules.ShouldTrigger(true, 1000d, 100d, 60d, 999d, 500d),
            "Below the minimum attributed loss must not trigger");
        Assert(!DebtDeathRules.ShouldTrigger(true, 0d, 100d, 39.9d, 50000d, 500d),
            "Below the participation floor must not trigger");

        Assert(Math.Abs(DebtDeathRules.NormalizeThreshold(double.NaN) - 100d) < 0.0001d,
            "A NaN threshold falls back to 100%");
        Assert(Math.Abs(DebtDeathRules.NormalizeThreshold(-5d)) < 0.0001d,
            "A negative threshold clamps to 0");
        Assert(Math.Abs(DebtDeathRules.NormalizeThreshold(9999d) - 1000d) < 0.0001d,
            "An excessive threshold clamps to 1000");
        Assert(DebtDeathRules.NormalizeDailyLimit(-3) == 0, "A negative daily limit becomes 0");
        Assert(DebtDeathRules.NormalizeDailyLimit(999) == DebtDeathRules.kMaxDailyLimit,
            "The daily limit is capped");
        Assert(Math.Abs(DebtDeathRules.NormalizeMinLoss(-1d)) < 0.0001d,
            "A negative minimum loss becomes 0");

        // ===== 挑选：每天上限 / 幂等 / 排序 =====
        DebtDeathSettingsSnapshot settings = new DebtDeathSettingsSnapshot();
        Assert(!settings.Enabled, "The debt-death switch must default to OFF");
        Assert(Math.Abs(settings.ThresholdPercent - 100d) < 0.0001d, "The default threshold is 100%");
        Assert(settings.DailyLimit == 3, "The default daily limit is 3");
        Assert(Math.Abs(settings.MinLoss) < 0.0001d, "The default minimum loss is 0");

        // 关闭开关 ⇒ 空列表（零动作）
        List<DebtDeathCandidate> pool = new List<DebtDeathCandidate>();
        pool.Add(MakeDebtCandidate("CIT000001", 80d, 10000d, 15000d, 150d));
        pool.Add(MakeDebtCandidate("CIT000002", 70d, 10000d, 12000d, 120d));
        Assert(DebtDeathRules.SelectToday(settings, 0, pool, 1d, null).Count == 0,
            "An OFF switch must select nobody even with perfect candidates");

        settings.Enabled = true;
        List<string> selected = DebtDeathRules.SelectToday(settings, 0, pool, 1d, null);
        Assert(selected.Count == 2, "Both candidates qualify when the switch is on");

        // 每天上限
        settings.DailyLimit = 1;
        selected = DebtDeathRules.SelectToday(settings, 0, pool, 1d, null);
        Assert(selected.Count == 1, "The daily limit must cap the selection");
        Assert(selected[0] == "CIT000001", "The worst debt ratio is picked first");
        Assert(DebtDeathRules.SelectToday(settings, 1, pool, 1d, null).Count == 0,
            "Once the daily limit is reached nothing more is selected");
        settings.DailyLimit = 3;

        // 幂等键
        List<string> processed = new List<string>();
        processed.Add("CIT000001");
        selected = DebtDeathRules.SelectToday(settings, 0, pool, 1d, processed);
        Assert(selected.Count == 1 && selected[0] == "CIT000002",
            "A citizen in the idempotency key must never be selected again");

        // 排序稳定性：债务比降序
        List<DebtDeathCandidate> ordering = new List<DebtDeathCandidate>();
        ordering.Add(MakeDebtCandidate("CIT000003", 50d, 10000d, 11000d, 110d));
        ordering.Add(MakeDebtCandidate("CIT000004", 50d, 10000d, 13000d, 130d));
        List<string> ordered = DebtDeathRules.SelectToday(settings, 0, ordering, 1d, null);
        Assert(ordered[0] == "CIT000004", "The higher debt ratio sorts first");

        // 候选人实体不存在 ⇒ 安全跳过（且调用方仍应计入幂等键）
        Assert(DebtDeathRules.ShouldSkipCandidate(false), "A missing entity must be skipped");
        Assert(!DebtDeathRules.ShouldSkipCandidate(true), "An existing entity is not skipped");

        // ===== 持久状态：幂等 + 跨天滚动 + 上限 =====
        DebtDeathState state = new DebtDeathState();
        state.EnsureInitialized();
        Assert(!state.HasProcessed("CIT000001"), "A fresh state has processed nobody");
        Assert(state.MarkProcessed("CIT000001", 500d), "Marking a citizen must succeed the first time");
        Assert(!state.MarkProcessed("CIT000001", 500d), "Marking the same citizen twice must fail (idempotent)");
        Assert(state.HasProcessed("CIT000001"), "The citizen is now in the idempotency key");
        Assert(state.DeathsTotal == 1 && state.DeathsToday == 1, "Counters must advance exactly once");
        Assert(Math.Abs(state.AttributedLossTotal - 500d) < 0.0001d, "Attributed loss accumulates");
        Assert(!state.MarkProcessed("", 100d), "An empty id must be refused");
        Assert(!state.MarkProcessed(null, 100d), "A null id must be refused");

        state.RollDay(100);
        Assert(state.DeathsToday == 0, "The first roll into a new day resets the daily counter");
        state.MarkProcessed("CIT000002", 100d);
        Assert(state.DeathsToday == 1 && state.DeathsTotal == 2, "Counters advance for the second citizen");
        state.RollDay(100);
        Assert(state.DeathsToday == 1, "Same day: the daily counter stays");
        state.RollDay(101);
        Assert(state.DeathsToday == 0, "A new day resets the daily counter");
        Assert(state.DeathsTotal == 2, "The total is never reset by rolling the day");

        // 上限保护：不会无限增长
        DebtDeathState bounded = new DebtDeathState();
        for (int i = 0; i < DebtDeathState.kMaxProcessed + 50; i++)
        {
            bounded.MarkProcessed("CIT" + i.ToString("D6"), 1d);
        }

        Assert(bounded.Processed.Count <= DebtDeathState.kMaxProcessed,
            "The idempotency key must stay bounded");

        // ===== 公示名单：复用既有结构 + 事由/金额/日期 =====
        ExtensionStore.Reset("Debt City");
        Assert(ExtensionStore.RecordDebtDeath("CIT000900", "皮尔森·阿尔伯特", 40000d, 30000d, 88d, 500),
            "Recording a debt death must succeed");
        Assert(!ExtensionStore.RecordDebtDeath("CIT000900", "皮尔森·阿尔伯特", 40000d, 30000d, 88d, 500),
            "Recording the same debt death twice must be refused (idempotent)");
        Assert(ExtensionStore.HasDebtDeathProcessed("CIT000900"),
            "The citizen must be in the idempotency key");

        LawView debtView = ExtensionStore.BuildSnapshot().law;
        Assert(debtView.convicted.Count == 1, "The debt death appears in the public list");
        Assert(debtView.convicted[0].cause == DebtDeathRules.kCause,
            "The public list must record the cause as '债务违约'");
        Assert(debtView.convicted[0].deceased, "The record must be marked as deceased");
        Assert(Math.Abs(debtView.convicted[0].debtAmount - 40000d) < 0.0001d,
            "The debt amount must be recorded");
        Assert(debtView.convicted[0].dayIndex == 500, "The date must be recorded");
        Assert(debtView.convicted[0].jailDays == 0, "A debt death carries no jail term");
        Assert(debtView.convicted[0].released, "There is nothing to release for a deceased citizen");

        FinancialLawState lawState = ExtensionStore.SnapshotLaw();
        Assert(lawState.ActiveSentences.Count == 0,
            "A debt death must never enter the jail registry");

        // 关闭开关 ⇒ 快照里的开关字段也是关的
        Assert(!debtView.debtDeathEnabled, "The snapshot must report the switch as OFF by default");
        Assert(!debtView.liquidationReady, "Without a reported aggregate the snapshot says not-ready");
    }

    /// <summary>
    /// 契约 §八 v1.1：监管页的「一键切换交易时段」链路与**主模组缺失降级**。
    /// 子项目只转发给主模组；桥接不可用时必须安全失败、界面隐藏按钮。
    /// </summary>
    private static void TestTradingHoursBridge()
    {
        ExtensionStore.Reset("Bridge City");

        // ===== 主模组缺失（没有挂载转发器）⇒ 安全失败，界面据此隐藏按钮 =====
        ExtensionStore.TradingSessionToggleHandler = null;
        Assert(!ExtensionStore.SetTradingHoursEnabled(false),
            "Without the main mod the toggle must report failure");
        ExtensionStore.ReportTradingSession(0, "不限时段", "", false, true, false);
        LawView missing = ExtensionStore.BuildSnapshot().law;
        Assert(!ExtensionStore.BuildSnapshot().regulator.tradingSessionToggleAvailable,
            "The snapshot must tell the UI to hide the button when the bridge is unavailable");
        Assert(!missing.enabled || true, "Snapshot must stay readable while degraded");

        // ===== 主模组可用：转发器收到请求，界面显示按钮 =====
        bool? forwarded = null;
        int calls = 0;
        ExtensionStore.TradingSessionToggleHandler = delegate(bool enabled)
        {
            forwarded = enabled;
            calls += 1;
            return true;
        };

        Assert(ExtensionStore.SetTradingHoursEnabled(false),
            "With the main mod present the toggle must succeed");
        Assert(forwarded.HasValue && !forwarded.Value,
            "The main mod must receive the requested value");
        Assert(calls == 1, "The bridge must be called exactly once per press");

        ExtensionStore.ReportTradingSession(1, "交易中（至 11:30）", "13:00", false, true, true);
        ExtensionSnapshot snapshot = ExtensionStore.BuildSnapshot();
        Assert(snapshot.regulator.tradingSessionToggleAvailable,
            "The button must be available once the bridge reports support");
        Assert(!snapshot.regulator.tradingSessionEnabled,
            "The snapshot must expose the switch state so the button renders the right text");
        Assert(snapshot.regulator.closeOnWeekends,
            "The weekend switch is independent and must still be reported");
        Assert(snapshot.regulator.tradingSessionLabel == "交易中（至 11:30）",
            "The label comes straight from the main mod (single source of truth)");
        Assert(snapshot.regulator.tradingSessionNextOpen == "13:00",
            "The next-open time comes straight from the main mod");

        // 四种组合的标签都只是**转发**（生成逻辑在主模组，避免两端各写一份）
        string[] labels = new string[]
        {
            "交易时段：按规则（09:15–11:30 / 13:00–15:30，周末休市）",
            "交易时段：按规则（09:15–11:30 / 13:00–15:30，周末不休市）",
            "交易时段：不限时段（周末仍休市）",
            "交易时段：不限时段（周末也交易）",
        };
        for (int i = 0; i < labels.Length; i++)
        {
            ExtensionStore.ReportTradingSession(0, labels[i], "", i < 2, i % 2 == 0, true);
            Assert(ExtensionStore.BuildSnapshot().regulator.tradingSessionLabel == labels[i],
                "Label pass-through #" + i);
        }

        // ===== 转发器抛异常 ⇒ 安全失败，不冒泡 =====
        ExtensionStore.TradingSessionToggleHandler = delegate(bool enabled)
        {
            throw new InvalidOperationException("bridge exploded");
        };
        Assert(!ExtensionStore.SetTradingHoursEnabled(true),
            "A throwing bridge must be reported as failure, never propagated");

        ExtensionStore.TradingSessionToggleHandler = null;
    }

    /// <summary>
    /// 契约 §十三 v1.7：货币标识**单一事实来源** —— 金额一律经 Currency 输出为
    /// $1,234.56（负数 -$1,234.56），分组与两位小数口径不变。
    /// </summary>
    private static void TestCurrencyFormat()
    {
        Assert(MoneyFormat.Symbol == "$", "The currency symbol must be a dollar sign (single source)");

        Assert(MoneyFormat.Format(1234.56d) == "$1,234.56", "Positive: $1,234.56 (prefix, no space)");
        Assert(MoneyFormat.Format(-1234.56d) == "-$1,234.56", "Negative keeps the sign in front");
        Assert(MoneyFormat.Format(0d) == "$0.00", "Zero: $0.00");
        Assert(MoneyFormat.Format(999d) == "$999.00", "No grouping below one thousand");
        Assert(MoneyFormat.Format(1234567.891d) == "$1,234,567.89", "Grouping + two decimals unchanged");
        Assert(MoneyFormat.Format(1234.5d) == "$1,234.50", "Trailing zero kept");
        Assert(MoneyFormat.Format(double.NaN) == "$0.00", "NaN falls back to $0.00 (never NaN on screen)");
        Assert(MoneyFormat.Format(double.PositiveInfinity) == "$0.00", "Infinity falls back to $0.00");

        Assert(MoneyFormat.FormatSigned(12.5d) == "+$12.50", "Signed gains: +$12.50");
        Assert(MoneyFormat.FormatSigned(-12.5d) == "-$12.50", "Signed losses: -$12.50");
        Assert(MoneyFormat.FormatSigned(0d) == "+$0.00", "Signed zero stays positive");

        Assert(MoneyFormat.Symbol != "Cr", "The symbol must not be the Cr word root");
        Assert(MoneyFormat.Format(1d).IndexOf("Cr", StringComparison.Ordinal) < 0,
            "Formatted money must never contain the Cr word root");
    }

    /// <summary>构造一名归因候选人（测试用）。</summary>
    private static DebtDeathCandidate MakeDebtCandidate(
        string citizenId, double suspicion, double wealth, double attributedLoss, double ratio)
    {
        DebtDeathCandidate candidate = new DebtDeathCandidate();
        candidate.CitizenId = citizenId;
        candidate.Name = citizenId;
        candidate.Suspicion = suspicion;
        candidate.HouseholdResources = wealth;
        candidate.AttributedLoss = attributedLoss;
        candidate.DebtRatioPercent = ratio;
        return candidate;
    }

    /// <summary>Placeholder helper keeping the diagnostics class referenced by the tests.</summary>
    private static int ModDiagnostics_Nothing()
    {
        ModDiagnostics.Sink = null;
        ModDiagnostics.Reset();
        return 0;
    }

    // =====================================================================
    // 风险警示名单的退市口径（「股票退市以后风险警示界面没有更新」回归）
    //
    // 主模组的两套标记（都来自 AssetQuote，逐字镜像）：
    //   state     = RiskWarningState 监管状态机：0 正常 / 1 ST / 2 *ST / 3 整理期 / 4 终止上市
    //   delisted  = 底层"已停止交易"：并购吸收只置它（state 仍 0）；整理期届满两者同时置位
    // 展示口径必须折算：displayState = delisted ? 4 : state。
    // =====================================================================

    /// <summary>① displayState 折算：并购退市（delisted 但 state=0）必须显示成第 4 档。</summary>
    private static void TestRiskMirrorDisplayState()
    {
        // 正常上市：两套标记都是 0/false ⇒ 原样。
        Assert(RiskMirrorRules.DisplayState(RiskMirrorRules.kStateNormal, false) == RiskMirrorRules.kStateNormal,
            "Normal + not delisted => display state stays 0");
        Assert(!RiskMirrorRules.IsDelisted(RiskMirrorRules.kStateNormal, false),
            "Normal + not delisted => IsDelisted false");

        // ST / *ST / 整理期：只由状态机决定。
        Assert(RiskMirrorRules.DisplayState(RiskMirrorRules.kStateSt, false) == RiskMirrorRules.kStateSt,
            "ST survives the mapping");
        Assert(RiskMirrorRules.DisplayState(RiskMirrorRules.kStateStarSt, false) == RiskMirrorRules.kStateStarSt,
            "StarSt survives the mapping");
        Assert(RiskMirrorRules.DisplayState(RiskMirrorRules.kStateDelisting, false) == RiskMirrorRules.kStateDelisting,
            "Delisting (state 3) survives the mapping");

        // 整理期届满：两者同时置位 ⇒ 第 4 档。
        Assert(RiskMirrorRules.DisplayState(RiskMirrorRules.kStateDelisted, true) == RiskMirrorRules.kStateDelisted,
            "Terminal delisting (state 4, delisted) => 4");

        // ★ 本条 bug 的核心：并购退市只置 Delisted，state 仍是 0。
        Assert(RiskMirrorRules.DisplayState(RiskMirrorRules.kStateNormal, true) == RiskMirrorRules.kStateDelisted,
            "Merger delisting (delisted=true, state=0) MUST be displayed as state 4, not as Normal");
        Assert(RiskMirrorRules.IsDelisted(RiskMirrorRules.kStateNormal, true),
            "Merger delisting counts as delisted");

        // 防御：Delisted 与更严重的状态同时存在时，也不能显示成正常。
        Assert(RiskMirrorRules.DisplayState(RiskMirrorRules.kStateSt, true) == RiskMirrorRules.kStateDelisted,
            "ST + delisted => displayed as delisted (delisted wins)");
        Assert(RiskMirrorRules.DisplayState(RiskMirrorRules.kStateDelisting, true) == RiskMirrorRules.kStateDelisted,
            "Delisting period + delisted flag => displayed as delisted");

        // 越界 / 未知状态码回落成正常（宁可少标一个风险，也不显示乱码档位）。
        Assert(RiskMirrorRules.DisplayState(9, false) == RiskMirrorRules.kStateNormal,
            "Unknown state code falls back to Normal");
        Assert(RiskMirrorRules.DisplayState(-3, false) == RiskMirrorRules.kStateNormal,
            "Negative state code falls back to Normal");
    }

    /// <summary>② 并购退市必须与"整理期届满"区分（标签「已退市（被并购）」）。</summary>
    private static void TestRiskMirrorMergerDelisted()
    {
        Assert(RiskMirrorRules.IsMergerDelisted(RiskMirrorRules.kStateNormal, true),
            "Merger delisting (delisted=true, state=0) is flagged as merger-delisted");
        Assert(!RiskMirrorRules.IsMergerDelisted(RiskMirrorRules.kStateDelisted, true),
            "Terminal delisting (state=4) is NOT merger-delisted");
        Assert(!RiskMirrorRules.IsMergerDelisted(RiskMirrorRules.kStateNormal, false),
            "A normal listing is not merger-delisted");
        Assert(!RiskMirrorRules.IsMergerDelisted(RiskMirrorRules.kStateDelisting, false),
            "A delisting period is not merger-delisted");
    }

    /// <summary>④ 已退市 / 整理期的行只保留「重组上市」（其余按钮点了必被主模组拒绝）。</summary>
    private static void TestRiskMirrorVisibleActions()
    {
        string[] delistedActions = RiskMirrorRules.VisibleActionCodes(RiskMirrorRules.kStateDelisted, true);
        Assert(delistedActions.Length == 1, "A delisted row must expose exactly ONE action button");
        Assert(delistedActions[0] == RiskMirrorRules.kActionRestructure,
            "The only action left on a delisted row is 重组上市 (restructure)");
        Assert(!RiskMirrorRules.AllowsAction(RiskMirrorRules.kStateDelisted, true, RiskMirrorRules.kActionSt),
            "A delisted row must NOT offer ST again");
        Assert(!RiskMirrorRules.AllowsAction(RiskMirrorRules.kStateDelisted, true, RiskMirrorRules.kActionStarSt),
            "A delisted row must NOT offer *ST");
        Assert(!RiskMirrorRules.AllowsAction(RiskMirrorRules.kStateDelisted, true, RiskMirrorRules.kActionDelist),
            "A delisted row must NOT offer another forced delisting");
        Assert(!RiskMirrorRules.AllowsAction(RiskMirrorRules.kStateDelisted, true, RiskMirrorRules.kActionRemoveWarning),
            "A delisted row must NOT offer 摘帽");
        Assert(RiskMirrorRules.AllowsAction(RiskMirrorRules.kStateDelisted, true, RiskMirrorRules.kActionRestructure),
            "A delisted row keeps 重组上市");

        // 并购退市走同一口径（只置 Delisted、state 仍 0）。
        string[] mergerActions = RiskMirrorRules.VisibleActionCodes(RiskMirrorRules.kStateNormal, true);
        Assert(mergerActions.Length == 1 && mergerActions[0] == RiskMirrorRules.kActionRestructure,
            "Merger-delisted row also keeps only 重组上市");

        // 整理期：ST / *ST / 再退市 / 摘帽都会被主模组拒绝 ⇒ 同样只留重组上市。
        string[] delistingActions = RiskMirrorRules.VisibleActionCodes(RiskMirrorRules.kStateDelisting, false);
        Assert(delistingActions.Length == 1 && delistingActions[0] == RiskMirrorRules.kActionRestructure,
            "Delisting-period row also keeps only 重组上市");

        // 正常 / ST / *ST：五个按钮全在（与改动前一致，不回退既有功能）。
        string[] normalActions = RiskMirrorRules.VisibleActionCodes(RiskMirrorRules.kStateNormal, false);
        Assert(normalActions.Length == 5, "Normal row keeps all five action codes");
        Assert(RiskMirrorRules.AllowsAction(RiskMirrorRules.kStateNormal, false, RiskMirrorRules.kActionSt),
            "Normal row can still implement ST");
        Assert(RiskMirrorRules.AllowsAction(RiskMirrorRules.kStateSt, false, RiskMirrorRules.kActionDelist),
            "ST row can still be force-delisted");
        Assert(RiskMirrorRules.AllowsAction(RiskMirrorRules.kStateStarSt, false, RiskMirrorRules.kActionRemoveWarning),
            "StarSt row can still have the warning removed");

        // 视图用的 List 与数组逐项一致、且永不为 null。
        List<string> list = RiskMirrorRules.VisibleActionList(RiskMirrorRules.kStateNormal, true);
        Assert(list != null && list.Count == 1 && list[0] == RiskMirrorRules.kActionRestructure,
            "VisibleActionList mirrors the array (merger-delisted)");
        Assert(RiskMirrorRules.VisibleActionList(RiskMirrorRules.kStateSt, false).Count == 5,
            "VisibleActionList mirrors the array (ST)");
    }

    /// <summary>③ 摘要分桶：「已退市」桶必须吃掉并购退市的标的（不能落进「正常」）。</summary>
    private static void TestRiskMirrorSummaryBucket()
    {
        Assert(RiskMirrorRules.SummaryKey(RiskMirrorRules.kStateNormal, false) == "normal",
            "Normal listing lands in the normal bucket");
        Assert(RiskMirrorRules.SummaryKey(RiskMirrorRules.kStateSt, false) == "st", "ST bucket");
        Assert(RiskMirrorRules.SummaryKey(RiskMirrorRules.kStateStarSt, false) == "starSt", "*ST bucket");
        Assert(RiskMirrorRules.SummaryKey(RiskMirrorRules.kStateDelisting, false) == "delisting", "Delisting bucket");
        Assert(RiskMirrorRules.SummaryKey(RiskMirrorRules.kStateDelisted, true) == "delisted",
            "Terminal delisting lands in the delisted bucket");
        Assert(RiskMirrorRules.SummaryKey(RiskMirrorRules.kStateNormal, true) == "delisted",
            "Merger delisting must land in the delisted bucket, NOT in normal (summary +1)");

        // 汇总一条与界面同口径的计数：正常 2 / ST 0 / *ST 0 / 整理期 1 / 已退市 2（含并购退市）。
        int normal = 0;
        int st = 0;
        int starSt = 0;
        int delisting = 0;
        int delisted = 0;
        int[,] rows =
        {
            { RiskMirrorRules.kStateNormal, 0 },
            { RiskMirrorRules.kStateNormal, 0 },
            { RiskMirrorRules.kStateDelisting, 0 },
            { RiskMirrorRules.kStateDelisted, 1 },
            { RiskMirrorRules.kStateNormal, 1 },
        };
        for (int i = 0; i < rows.GetLength(0); i++)
        {
            string key = RiskMirrorRules.SummaryKey(rows[i, 0], rows[i, 1] != 0);
            if (key == "st")
            {
                st += 1;
            }
            else if (key == "starSt")
            {
                starSt += 1;
            }
            else if (key == "delisting")
            {
                delisting += 1;
            }
            else if (key == "delisted")
            {
                delisted += 1;
            }
            else
            {
                normal += 1;
            }
        }

        Assert(normal == 2, "Summary: normal=2 (a merger-delisted row must not be counted here)");
        Assert(st == 0 && starSt == 0, "Summary: no ST / *ST in this fixture");
        Assert(delisting == 1, "Summary: delisting=1");
        Assert(delisted == 2, "Summary: delisted=2 (one terminal + one merger-delisted)");
    }

    /// <summary>⑤ 镜像变化必须 bump Revision（界面只在 revision 变化时重建快照）。</summary>
    private static void TestRiskMirrorRevisionBump()
    {
        ExtensionStore.Reset("Risk Mirror City");

        RiskWarningView first = BuildRiskMirror("LC_a", 0, false);
        int before = ExtensionStore.Revision;
        ExtensionStore.SetRiskWarningView(first);
        int afterFirst = ExtensionStore.Revision;
        Assert(afterFirst > before, "Writing a fresh risk mirror must bump the revision (UI rebuilds on revision change)");

        // 内容逐字相同的第二次写入：不制造无意义的重渲染。
        ExtensionStore.SetRiskWarningView(BuildRiskMirror("LC_a", 0, false));
        Assert(ExtensionStore.Revision == afterFirst,
            "An unchanged mirror must not bump the revision (no pointless UI rebuild)");

        // 只有"退市标记"变了（state 仍是 0）：这就是并购退市那一刻 ⇒ 必须 bump。
        ExtensionStore.SetRiskWarningView(BuildRiskMirror("LC_a", 0, true));
        Assert(ExtensionStore.Revision > afterFirst,
            "A delisted flag flip MUST bump the revision (otherwise the tab would show a stale 'Normal')");

        // 整理期推进（state 0 -> 3）同样必须 bump。
        int afterDelist = ExtensionStore.Revision;
        ExtensionStore.SetRiskWarningView(BuildRiskMirror("LC_a", RiskMirrorRules.kStateDelisting, false));
        Assert(ExtensionStore.Revision > afterDelist, "A state change must bump the revision");

        // 主模组断开连接（view 变空）也要 bump，否则界面会一直显示旧名单。
        int afterState = ExtensionStore.Revision;
        ExtensionStore.SetRiskWarningView(null);
        Assert(ExtensionStore.Revision > afterState, "Losing the bridge must bump the revision too");
    }

    /// <summary>
    /// 镜像 → 快照 的搬运断言：`BuildSnapshot().risk.assets[]` 里必须带着
    /// delisted / displayState / mergerDelisted / visibleActions 四栏（界面全靠它们）。
    /// </summary>
    private static void TestRiskMirrorSnapshotCarriesDelisted()
    {
        ExtensionStore.Reset("Risk Snapshot City");
        ExtensionStore.SetRiskWarningView(BuildRiskMirror("LC_merged", 0, true));

        ExtensionSnapshot snapshot = ExtensionStore.BuildSnapshot();
        Assert(snapshot != null && snapshot.risk != null, "The extension snapshot must carry the risk section");
        Assert(snapshot.risk.assets != null && snapshot.risk.assets.Count == 1,
            "The risk mirror row must reach BuildSnapshot()");

        RiskAssetView row = snapshot.risk.assets[0];
        Assert(row.delisted, "risk.assets[].delisted must be mirrored through (merger delisting)");
        Assert(row.state == RiskMirrorRules.kStateNormal,
            "raw state stays as the main mod reports it (0) — the mirror never rewrites main-mod state");
        Assert(row.displayState == RiskMirrorRules.kStateDelisted,
            "risk.assets[].displayState must be 4 so the tab cannot render it as Normal");
        Assert(row.mergerDelisted, "risk.assets[].mergerDelisted must be true for a merger delisting");
        Assert(row.visibleActions != null && row.visibleActions.Count == 1
            && row.visibleActions[0] == RiskMirrorRules.kActionRestructure,
            "risk.assets[].visibleActions must contain only 重组上市 for a delisted row");
        Assert(snapshot.risk.delistedCount == 1,
            "risk.delistedCount must count the merger-delisted row (+1)");
    }

    /// <summary>构造一条风险镜像（一条标的，字段刚好够断言用）。</summary>
    private static RiskWarningView BuildRiskMirror(string assetId, int state, bool delisted)
    {
        RiskWarningView view = new RiskWarningView();
        view.bridgeReady = true;

        RiskAssetView row = new RiskAssetView();
        row.assetId = assetId;
        row.symbol = "TEST";
        row.name = "Test Co";
        row.price = 10d;
        row.changePercent = 0d;
        row.state = state;
        row.delisted = delisted;
        row.displayState = RiskMirrorRules.DisplayState(state, delisted);
        row.mergerDelisted = RiskMirrorRules.IsMergerDelisted(state, delisted);
        row.visibleActions = RiskMirrorRules.VisibleActionList(state, delisted);
        row.stateName = "test";
        row.prefix = string.Empty;
        row.reason = string.Empty;
        row.sinceDay = 1;
        row.blocksOpening = RiskMirrorRules.IsDelisted(state, delisted);
        view.assets.Add(row);

        if (row.displayState == RiskMirrorRules.kStateDelisted)
        {
            view.delistedCount = 1;
        }
        else if (row.displayState == RiskMirrorRules.kStateDelisting)
        {
            view.delistingCount = 1;
        }

        return view;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }

        s_Assertions += 1;
    }
}
