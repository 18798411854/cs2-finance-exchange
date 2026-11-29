using System;
using System.Collections.Generic;
using FinanceExchange.Domain;

internal static class FundIntegrationProbe
{
    internal static int Pass;
    internal static int Fail;
    private static double s_WalletDelta;

    private sealed class Totals
    {
        public double Player;
        public double Funds;
        public double Citizens;
        public double Fees;
        public double Total;
    }

    internal static void Run()
    {
        Console.WriteLine("Fund integration probe: start");
        Scenario("unlock and player lifecycle", TestUnlockAndPlayerLifecycle);
        Scenario("external subscription and redemption", TestExternalFlows);
        Scenario("insufficient citizen cash", TestInsufficientCitizenCash);
        Scenario("fees and external high-water amount", TestFeesAndHighWater);
        Scenario("close rollback", TestCloseRollback);
        Scenario("save round-trip and city reset", TestPersistenceAndReset);
        Scenario("persisted fund validation", TestPersistedValidation);
        Console.WriteLine("Fund integration probe passed: " + Pass.ToString()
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
            Console.WriteLine("  FAIL  FI scenario " + name + ": " + exception.Message);
        }
    }

    private static void TestUnlockAndPlayerLifecycle()
    {
        ExchangeStore.ResetAll(1000000000d);
        s_WalletDelta = 0d;
        string locked = ExchangeStore.CreateFund("Locked", 0, FundRules.kMinSeed, 1d);
        Check("FI create rejected below exchange level", string.IsNullOrEmpty(FindFundId())
            && !string.IsNullOrEmpty(locked));

        Setup(false, 0d);
        Totals beforeCreate = Measure();
        string id = CreateFund("Player Lifecycle", 0, 1000000d, 1d);
        Check("FI create succeeds at exchange level 3", !string.IsNullOrEmpty(id));
        FundRowView created = FindFund(id);
        Check("FI create seed cash", Near(created.Cash, 1000000d));
        Check("FI create seed shares", Near(created.TotalShares, 1000000d)
            && Near(created.PlayerShares, 1000000d) && Near(created.ExternalShares, 0d));
        Check("FI create initial NAV", Near(created.Nav, 1d));
        CheckConservation("FI create", beforeCreate, Measure());
        CheckInvariants("FI after create");

        Totals beforeSubscribe = Measure();
        ExchangeStore.SubscribeFundPlayer(id, 100000d);
        FundRowView subscribed = FindFund(id);
        Check("FI player subscription adds cash and shares", Near(subscribed.Cash, 1100000d)
            && Near(subscribed.PlayerShares, 1100000d) && Near(subscribed.Nav, 1d));
        CheckConservation("FI player subscribe", beforeSubscribe, Measure());

        Totals beforeRedeem = Measure();
        ExchangeStore.RedeemFundPlayer(id, 50000d);
        FundRowView redeemed = FindFund(id);
        Check("FI player redemption removes cash and shares", Near(redeemed.Cash, 1050000d)
            && Near(redeemed.PlayerShares, 1050000d) && Near(redeemed.TotalShares, 1050000d));
        CheckConservation("FI player redeem", beforeRedeem, Measure());

        int revision = ExchangeStore.BuildSnapshot().Revision;
        ExchangeStore.SubscribeFundPlayer(id, FundRules.kMinPlayerFlow - 1d);
        Check("FI below-minimum subscription is rejected without revision", revision == ExchangeStore.BuildSnapshot().Revision
            && Near(FindFund(id).Cash, 1050000d));

        Totals beforeDay = Measure();
        AdvanceDay(1, null);
        FundRowView settled = FindFund(id);
        double expectedFee = 1050000d * 0.01d / FundRules.kDaysPerYear;
        Check("FI daily management fee uses 12 game days", Near(settled.MgmtFeePaid, expectedFee)
            && Near(settled.Cash, 1050000d - expectedFee));
        Check("FI disabled citizen pool suspends strategy PnL", Near(settled.DayPnl, 0d));
        Check("FI disabled citizen pool creates no external shares", Near(settled.ExternalShares, 0d));
        Totals afterDay = Measure();
        Check("FI management fee reaches player wallet", Near(afterDay.Player - beforeDay.Player, expectedFee));
        CheckConservation("FI daily settlement pool off", beforeDay, afterDay);
        CheckInvariants("FI after pool-off settlement");

        double cashBeforeRepeat = settled.Cash;
        double feeBeforeRepeat = settled.MgmtFeePaid;
        ExchangeStore.ApplyCityTick(Metrics(1));
        FundRowView repeated = FindFund(id);
        Check("FI same-day settlement is idempotent", Near(repeated.Cash, cashBeforeRepeat)
            && Near(repeated.MgmtFeePaid, feeBeforeRepeat));

        Totals beforeClose = Measure();
        ExchangeStore.CloseFund(id);
        FundRowView closed = FindFund(id);
        Check("FI player-only close succeeds with citizen pool off", closed != null && closed.Closed == 1
            && Near(closed.Cash, 0d) && Near(closed.TotalShares, 0d) && Near(closed.Nav, 0d));
        CheckConservation("FI player-only close", beforeClose, Measure());
        CheckInvariants("FI after player-only close");
    }

    private static void TestExternalFlows()
    {
        Setup(true, 50000000d);
        string id = CreateFund("External Flow", 0, 1000000d, 1d);
        ExchangeStore.SubscribeFundPlayer(id, 100000d);

        Totals beforeSubscribe = Measure();
        AdvanceDay(4, delegate(ExchangeStateData state)
        {
            FundState fund = FindStateFund(state, id);
            fund.ReturnHistory = new List<double> { 0.02d, 0.02d, 0.02d };
            fund.LastRebalanceDay = 4;
            SetStablePrices(state);
        });
        FundRowView subscribed = FindFund(id);
        Check("FI external investors subscribe after day 3", subscribed.ExternalShares > 0d);
        Check("FI external subscription moves citizen cash into fund", Measure().Citizens < beforeSubscribe.Citizens);
        Check("FI external subscription updates high-water amount", Near(
            subscribed.ExternalHighWaterValue,
            subscribed.ExternalShares * subscribed.Nav));
        Check("FI external fees are recorded as fee sink", subscribed.CitizenFeePaid > 0d);
        CheckConservation("FI external subscribe", beforeSubscribe, Measure());
        CheckInvariants("FI after external subscribe");

        double externalBefore = subscribed.ExternalShares;
        double highWaterBefore = subscribed.ExternalHighWaterValue;
        Totals beforeRedeem = Measure();
        AdvanceDay(5, delegate(ExchangeStateData state)
        {
            FundState fund = FindStateFund(state, id);
            fund.ReturnHistory = new List<double> { -0.02d, -0.02d, -0.02d };
            fund.LastRebalanceDay = 5;
            SetStablePrices(state);
        });
        FundRowView redeemed = FindFund(id);
        Check("FI external investors redeem after negative rating", redeemed.ExternalShares < externalBefore);
        Check("FI external redemption reduces high-water amount", redeemed.ExternalHighWaterValue < highWaterBefore);
        Check("FI external redemption pays citizen cash", Measure().Citizens > beforeRedeem.Citizens);
        CheckConservation("FI external redeem", beforeRedeem, Measure());
        CheckInvariants("FI after external redeem");

        Totals beforeClose = Measure();
        ExchangeStore.CloseFund(id);
        FundRowView closed = FindFund(id);
        Check("FI close pays player and external claims", closed != null && closed.Closed == 1
            && Near(closed.PlayerShares, 0d) && Near(closed.ExternalShares, 0d)
            && Near(closed.Cash, 0d) && Near(closed.Nav, 0d));
        CheckConservation("FI close with external shares", beforeClose, Measure());
        CheckInvariants("FI after external close");
    }

    private static void TestInsufficientCitizenCash()
    {
        Setup(true, 100d);
        string id = CreateFund("Cash Constraint", 0, 1000000d, 1d);
        Totals before = Measure();
        AdvanceDay(4, delegate(ExchangeStateData state)
        {
            FundState fund = FindStateFund(state, id);
            fund.Open = false;
            fund.LastRebalanceDay = 4;
            fund.Basket = new List<FundHoldingWeight>
            {
                new FundHoldingWeight { AssetId = "INDUSTRY", Symbol = "IND", Weight = 1d }
            };
            SetIndustryPriceRatio(state, 1.04d);
        });

        FundRowView settled = FindFund(id);
        Totals after = Measure();
        Check("FI positive strategy PnL is constrained by citizen cash", settled.DayPnl > 0d
            && settled.DayPnl < 40000d);
        Check("FI insufficient citizen cash records settlement shortfall", settled.SettlementShortfall > 0d);
        Check("FI insufficient citizen cash does not mint fund assets", after.Funds < before.Funds + 40000d);
        Check("FI citizen cash is clamped at zero", Near(after.Citizens, 0d));
        Check("FI citizen fee is limited to actual cash movement", settled.CitizenFeePaid <= 0.05d + 0.0001d);
        CheckConservation("FI insufficient citizen cash", before, after);
        CheckInvariants("FI after constrained PnL");

        double externalBefore = settled.ExternalShares;
        Totals beforeFlow = Measure();
        AdvanceDay(5, delegate(ExchangeStateData state)
        {
            FundState fund = FindStateFund(state, id);
            fund.Open = true;
            fund.ReturnHistory = new List<double> { 0.02d, 0.02d, 0.02d };
            fund.LastRebalanceDay = 5;
            SetStablePrices(state);
        });
        FundRowView noFlow = FindFund(id);
        Check("FI external subscription cannot draw from empty citizen pool", Near(noFlow.ExternalShares, externalBefore));
        CheckConservation("FI empty-pool external subscription", beforeFlow, Measure());
        CheckInvariants("FI after empty-pool flow");
    }

    private static void TestFeesAndHighWater()
    {
        Setup(false, 0d);
        string id = CreateFund("Fee Watermark", 0, 1000000d, 1d);
        LoadDay(3, delegate(ExchangeStateData state)
        {
            FundState fund = FindStateFund(state, id);
            fund.Cash = 1200000d;
            fund.TotalShares = 1000000d;
            fund.PlayerShares = 800000d;
            fund.ExternalShares = 200000d;
            fund.Nav = 1.2d;
            fund.HighWaterNav = 1.2d;
            fund.ExternalHighWaterValue = 200000d;
            fund.Open = false;
            fund.LastRebalanceDay = 3;
            fund.ReturnHistory = new List<double>();
            SetStablePrices(state);
        });
        Totals before = Measure();

        ExchangeStore.ApplyCityTick(Metrics(3));
        FundRowView settled = FindFund(id);
        Totals after = Measure();
        double expectedMgmt = 1200000d * 0.01d / FundRules.kDaysPerYear;
        double expectedPerf = (1199000d / 1000000d * 200000d - 200000d) * FundRules.kPerfFeeRate;
        CheckNear("FI quarterly management fee", settled.MgmtFeePaid, expectedMgmt);
        CheckNear("FI performance fee uses external high-water amount", settled.PerfFeePaid, expectedPerf);
        CheckNear("FI both fees transfer fund cash to player", after.Player - before.Player, expectedMgmt + expectedPerf);
        CheckNear("FI performance fee advances external amount high-water mark", settled.ExternalHighWaterValue, 239800d);
        CheckNear("FI fee settlement preserves share NAV invariant", settled.Cash, 1200000d - expectedMgmt - expectedPerf);
        CheckNear("FI fee settlement NAV equals cash over shares", settled.TotalShares * settled.Nav, settled.Cash, 0.01d);
        CheckConservation("FI quarterly fees", before, after);
        CheckInvariants("FI after quarterly fees");

        string secondId = CreateFund("Below Watermark", 0, 1000000d, 1d);
        LoadDay(6, delegate(ExchangeStateData state)
        {
            FundState fund = FindStateFund(state, secondId);
            fund.Cash = 1100000d;
            fund.TotalShares = 1000000d;
            fund.PlayerShares = 800000d;
            fund.ExternalShares = 200000d;
            fund.Nav = 1.1d;
            fund.HighWaterNav = 1.1d;
            fund.ExternalHighWaterValue = 250000d;
            fund.Open = false;
            fund.LastRebalanceDay = 6;
            fund.ReturnHistory = new List<double>();
            SetStablePrices(state);
        });
        // （A011 二轮修）改为**真正跑一遍结算**：此前用 Metrics(3) 推进，而本场景的
        // 基准日 LastRebalanceDay=6 晚于 3 ⇒ 季度费用结算被整体跳过，PerfFeePaid 恒 0，
        // 「外部高水位之下不计业绩报酬」这条断言从未真正执行过（恒真盲区）。
        // 改成与上文首个场景同构的同日结算（day == LastRebalanceDay == 6），
        // 并补一条「管理费照常计提」作锐度断言：结算确实跑了，业绩费为 0 才有判定力。
        ExchangeStore.ApplyCityTick(Metrics(6));
        FundRowView belowWater = FindFund(secondId);
        Check("FI below-water management fee still accrues (settlement actually ran)",
            belowWater != null && belowWater.MgmtFeePaid > 0d);
        Check("FI no performance fee below external high-water amount",
            Near(belowWater == null ? -1d : belowWater.PerfFeePaid, 0d));
        CheckInvariants("FI below high-water amount");
    }

    private static void TestCloseRollback()
    {
        Setup(false, 0d);
        string id = CreateFund("Rollback Close", 0, 1000000d, 1d);
        AdvanceDay(1, delegate(ExchangeStateData state)
        {
            FundState fund = FindStateFund(state, id);
            fund.PlayerShares = 800000d;
            fund.ExternalShares = 200000d;
            fund.TotalShares = 1000000d;
            fund.ExternalHighWaterValue = 200000d;
            fund.Nav = 1d;
        });

        FundRowView beforeRow = FindFund(id);
        Totals before = Measure();
        int revisionBefore = ExchangeStore.BuildSnapshot().Revision;
        ExchangeStore.CloseFund(id);
        FundRowView rejected = FindFund(id);
        Totals after = Measure();
        Check("FI close without citizen pool preserves fund", rejected != null && rejected.Closed == 0
            && Near(rejected.Cash, beforeRow.Cash) && Near(rejected.TotalShares, beforeRow.TotalShares)
            && Near(rejected.PlayerShares, beforeRow.PlayerShares)
            && Near(rejected.ExternalShares, beforeRow.ExternalShares)
            && Near(rejected.Nav, beforeRow.Nav));
        Check("FI rejected close does not move money", Near(after.Total, before.Total)
            && Near(after.Player, before.Player) && Near(after.Citizens, before.Citizens));
        Check("FI rejected close does not bump snapshot revision", revisionBefore == ExchangeStore.BuildSnapshot().Revision);
        CheckInvariants("FI after rejected close");

        ExchangeStore.ApplyCityTick(Metrics(1), BuildOptions(true));
        ExchangeStore.SeedCitizenCash(1000000d, 0d, 0d);
        Totals beforeRetry = Measure();
        ExchangeStore.CloseFund(id);
        FundRowView closed = FindFund(id);
        Check("FI close retry succeeds after citizen pool is enabled", closed != null && closed.Closed == 1
            && Near(closed.Cash, 0d) && Near(closed.TotalShares, 0d));
        CheckConservation("FI close retry", beforeRetry, Measure());
        CheckInvariants("FI after close retry");
    }

    private static void TestPersistenceAndReset()
    {
        Setup(true, 20000000d);
        string id = CreateFund("Persistent Fund", 1, 1000000d, 1.5d);
        ExchangeStore.SubscribeFundPlayer(id, 100000d);
        Totals beforeDay = Measure();
        AdvanceDay(1, null);
        CheckConservation("FI pre-save settlement", beforeDay, Measure());

        ExchangeStateData saved = ExchangeStore.ExportState();
        FundState expected = FindStateFund(saved, id);
        Check("FI export contains fund state", expected != null && Near(expected.Cash, FindFund(id).Cash)
            && Near(expected.PlayerShares, FindFund(id).PlayerShares));
        Check("FI export contains citizen cash", saved.CitizenCash != null && Near(saved.CitizenCash.RetailCash
            + saved.CitizenCash.AffluentCash + saved.CitizenCash.InstitutionCash, ExchangeStore.CitizenCashTotal));

        double runtimeCash = FindFund(id).Cash;
        expected.Cash += 123d;
        Check("FI export is a deep copy", Near(FindFund(id).Cash, runtimeCash));
        expected.Cash -= 123d;
        ExchangeStore.ImportState(saved);
        FundRowView restored = FindFund(id);
        Check("FI import restores fund identity and economics", restored != null && restored.Name == expected.Name
            && Near(restored.Cash, expected.Cash) && Near(restored.Nav, expected.Nav)
            && Near(restored.TotalShares, expected.TotalShares)
            && Near(restored.PlayerShares, expected.PlayerShares)
            && Near(restored.ExternalShares, expected.ExternalShares)
            && Near(restored.MgmtFeePaid, expected.MgmtFeePaid)
            && Near(restored.PerfFeePaid, expected.PerfFeePaid)
            && Near(restored.CitizenFeePaid, expected.CitizenFeePaid)
            && restored.Notice == expected.Notice);
        Check("FI import restores NAV history", SameSeries(restored.NavHistory, expected.NavHistory));
        CheckInvariants("FI after import");

        double feeBeforeRepeat = restored.MgmtFeePaid;
        ExchangeStore.ApplyCityTick(Metrics(1));
        Check("FI imported same-day guard prevents duplicate fee", Near(FindFund(id).MgmtFeePaid, feeBeforeRepeat));

        ExchangeStateData oldSave = ExchangeStore.ExportState();
        oldSave.Funds = null;
        ExchangeStore.ImportState(oldSave);
        Check("FI old save without fund state degrades to empty list", ExchangeStore.BuildSnapshot().Funds.Count == 0);

        ExchangeStore.ResetAll(1000000000d);
        ExchangeSnapshot reset = ExchangeStore.BuildSnapshot();
        Check("FI city reset clears funds", reset.Funds.Count == 0);
        Check("FI city reset clears citizen cash", Near(ExchangeStore.CitizenCashTotal, 0d));
        Check("FI city reset clears pending wallet delta", Near(ExchangeStore.ConsumePendingWalletDelta(), 0d));
        Check("FI city reset restores exchange level", reset.Exchange.Level == 1);
    }

    private static void TestPersistedValidation()
    {
        Setup(true, 1000000d);
        string id = CreateFund("Validation", 0, 1000000d, 1d);
        ExchangeStateData state = ExchangeStore.ExportState();
        string reason;
        Check("FI valid persisted fund passes validation", FundRules.TryValidatePersistedFunds(state.Funds, out reason));

        ExchangeStateData negative = ExchangeStore.ExportState();
        FindStateFund(negative, id).Cash = -1d;
        Check("FI negative persisted cash is rejected", !FundRules.TryValidatePersistedFunds(negative.Funds, out reason)
            && !string.IsNullOrEmpty(reason));

        ExchangeStateData shares = ExchangeStore.ExportState();
        FindStateFund(shares, id).TotalShares += 100d;
        Check("FI persisted share-sum mismatch is rejected", !FundRules.TryValidatePersistedFunds(shares.Funds, out reason));

        ExchangeStateData closed = ExchangeStore.ExportState();
        FindStateFund(closed, id).Closed = true;
        Check("FI closed fund with residual assets is rejected", !FundRules.TryValidatePersistedFunds(closed.Funds, out reason));

        ExchangeStateData duplicate = ExchangeStore.ExportState();
        FundState copy = FindStateFund(duplicate, id);
        duplicate.Funds.Add(new FundState
        {
            Id = copy.Id,
            Name = copy.Name,
            Cash = copy.Cash,
            TotalShares = copy.TotalShares,
            PlayerShares = copy.PlayerShares,
            Nav = copy.Nav
        });
        Check("FI duplicate persisted fund ids are rejected", !FundRules.TryValidatePersistedFunds(duplicate.Funds, out reason));
    }

    private static void Setup(bool citizenPoolEnabled, double citizenCash)
    {
        ExchangeStore.ResetAll(1000000000d);
        s_WalletDelta = 0d;
        ExchangeStore.SetCityName("Fund Integration City");
        ExchangeStore.SetGameClock(1, 0);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCitizenFlow(new CitizenFlowSummary());
        ExchangeStore.ApplyCityTick(Metrics(0), BuildOptions(citizenPoolEnabled));

        ExchangeStateData state = ExchangeStore.ExportState();
        state.ExchangeLevel = FundRules.kUnlockLevel;
        state.LastExchangeSettledDay = 0;
        state.LastFinanceInterestDay = 0;
        state.MarketHalted = true;
        state.HaltReason = "Fund integration probe";
        state.CitizenCash = new CitizenCashStateData
        {
            Engaged = false,
            RetailCash = 0d,
            AffluentCash = 0d,
            InstitutionCash = 0d,
            LastSettleDay = 0
        };
        IsolateCitizenMarket(state);
        ExchangeStore.ImportState(state);
        ExchangeStore.ApplyCityTick(Metrics(0), BuildOptions(citizenPoolEnabled));
        ExchangeStore.SetGameClock(1, 0);
        if (citizenPoolEnabled)
        {
            ExchangeStore.SeedCitizenCashByWeight(citizenCash);
        }
    }

    private static void AdvanceDay(int day, Action<ExchangeStateData> mutate)
    {
        LoadDay(day, mutate);
        ExchangeStore.ApplyCityTick(Metrics(day));
    }

    private static void LoadDay(int day, Action<ExchangeStateData> mutate)
    {
        ExchangeStateData state = ExchangeStore.ExportState();
        state.Cash += s_WalletDelta + ExchangeStore.ConsumePendingWalletDelta();
        s_WalletDelta = 0d;
        state.TickIndex = day * 8;
        state.DayIndex = day;
        state.LastExchangeSettledDay = day - 1;
        state.LastFinanceInterestDay = day;
        state.MarketHalted = true;
        state.HaltReason = "Fund integration probe";
        if (state.CitizenCash != null)
        {
            state.CitizenCash.LastSettleDay = day;
        }
        if (mutate != null)
        {
            mutate(state);
        }
        IsolateCitizenMarket(state);
        ExchangeStore.ImportState(state);
        ExchangeStore.SetGameClock(1, 0);
    }

    private static ExchangeOptions BuildOptions(bool citizenPoolEnabled)
    {
        ExchangeOptions options = new ExchangeOptions();
        options.Fees = TradeFeeOptions.None;
        options.EnableUpkeep = false;
        options.EnableTaxBonus = false;
        options.CitizenFeePercent = 0.05d;
        options.CitizenCashEnabled = citizenPoolEnabled;
        return options;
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

    private static CityMetrics Metrics(int day)
    {
        CityMetrics metrics = new CityMetrics();
        metrics.TickIndex = day * 8;
        metrics.DayIndex = day;
        metrics.Population = 25000;
        metrics.UnemploymentRate = 0d;
        metrics.HomelessnessRate = 0d;
        metrics.HouseholdWealth = 0d;
        metrics.CommercialTaxableIncome = 0d;
        metrics.IndustrialTaxableIncome = 0d;
        metrics.OfficeTaxableIncome = 0d;
        metrics.TouristCount = 0d;
        metrics.Trade = 0d;
        metrics.Income = 0d;
        metrics.Expense = 0d;
        metrics.Treasury = 0L;
        metrics.OfficeBuildingCount = 0;
        metrics.Liquidity = 0d;
        return metrics;
    }

    private static string CreateFund(string name, int strategy, double seed, double mgmtPercent)
    {
        int before = ExchangeStore.BuildSnapshot().Funds.Count;
        ExchangeStore.CreateFund(name, strategy, seed, mgmtPercent);
        List<FundRowView> funds = ExchangeStore.BuildSnapshot().Funds;
        return funds.Count > before ? funds[funds.Count - 1].Id : string.Empty;
    }

    private static string FindFundId()
    {
        List<FundRowView> funds = ExchangeStore.BuildSnapshot().Funds;
        return funds.Count == 0 ? string.Empty : funds[0].Id;
    }

    private static FundRowView FindFund(string id)
    {
        List<FundRowView> funds = ExchangeStore.BuildSnapshot().Funds;
        for (int i = 0; i < funds.Count; i++)
        {
            if (string.Equals(funds[i].Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return funds[i];
            }
        }
        return null;
    }

    private static FundState FindStateFund(ExchangeStateData state, string id)
    {
        if (state == null || state.Funds == null)
        {
            return null;
        }
        for (int i = 0; i < state.Funds.Count; i++)
        {
            if (state.Funds[i] != null && string.Equals(state.Funds[i].Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return state.Funds[i];
            }
        }
        return null;
    }

    private static void IsolateCitizenMarket(ExchangeStateData state)
    {
        if (state == null || state.Assets == null)
        {
            return;
        }
        for (int i = 0; i < state.Assets.Count; i++)
        {
            AssetStateData asset = state.Assets[i];
            if (asset == null)
            {
                continue;
            }
            asset.CitizenHeldShares = 0d;
            asset.CitizenHeldSharesPrev = 0d;
            asset.CitizenFrozenShares = 0d;
            asset.CitizenFrozenSharesRetail = 0d;
            asset.CitizenFrozenSharesAffluent = 0d;
            asset.CitizenFrozenSharesInstitution = 0d;
            asset.CitizenRetailWeight = 0d;
            asset.CitizenAffluentWeight = 0d;
            asset.CitizenInstitutionWeight = 0d;
            asset.RestrictedShares = 0d;
            asset.CapitalLockedShares = asset.Shares > 0d ? asset.Shares : 0d;
            asset.CapitalLockUntilDay = 1000000;
        }
    }

    private static void SetStablePrices(ExchangeStateData state)
    {
        if (state == null || state.Assets == null)
        {
            return;
        }
        for (int i = 0; i < state.Assets.Count; i++)
        {
            AssetStateData asset = state.Assets[i];
            if (asset != null && asset.PreviousClose > 0d)
            {
                asset.Price = asset.PreviousClose;
            }
        }
    }

    private static void SetIndustryPriceRatio(ExchangeStateData state, double ratio)
    {
        if (state == null || state.Assets == null)
        {
            return;
        }
        for (int i = 0; i < state.Assets.Count; i++)
        {
            AssetStateData asset = state.Assets[i];
            if (asset != null && string.Equals(asset.Id, "INDUSTRY", StringComparison.OrdinalIgnoreCase)
                && asset.PreviousClose > 0d)
            {
                asset.Price = asset.PreviousClose * ratio;
            }
        }
    }

    private static Totals Measure()
    {
        s_WalletDelta += ExchangeStore.ConsumePendingWalletDelta();
        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        Totals totals = new Totals();
        totals.Player = snapshot.Account.Cash + s_WalletDelta;
        totals.Citizens = ExchangeStore.CitizenCashTotal;
        for (int i = 0; i < snapshot.Funds.Count; i++)
        {
            FundRowView fund = snapshot.Funds[i];
            totals.Funds += fund.Cash;
            totals.Fees += fund.CitizenFeePaid;
        }
        totals.Total = totals.Player + totals.Funds + totals.Citizens + totals.Fees;
        return totals;
    }

    private static void CheckConservation(string label, Totals before, Totals after)
    {
        Check(label + " conservation", Near(after.Total, before.Total, 0.05d),
            "before=" + before.Total.ToString("0.000000") + " after=" + after.Total.ToString("0.000000")
            + " drift=" + (after.Total - before.Total).ToString("0.000000")
            + " player=" + (after.Player - before.Player).ToString("0.000000")
            + " funds=" + (after.Funds - before.Funds).ToString("0.000000")
            + " citizens=" + (after.Citizens - before.Citizens).ToString("0.000000")
            + " fees=" + (after.Fees - before.Fees).ToString("0.000000"));
    }

    private static void CheckInvariants(string label)
    {
        List<FundRowView> funds = ExchangeStore.BuildSnapshot().Funds;
        for (int i = 0; i < funds.Count; i++)
        {
            FundRowView fund = funds[i];
            Check(label + " nonnegative fund " + fund.Id, fund.Cash >= 0d
                && fund.TotalShares >= 0d && fund.PlayerShares >= 0d && fund.ExternalShares >= 0d);
            Check(label + " share sum " + fund.Id, Near(fund.TotalShares, fund.PlayerShares + fund.ExternalShares, 0.0001d));
            if (fund.Closed == 1)
            {
                Check(label + " closed fund empty " + fund.Id, Near(fund.Cash, 0d)
                    && Near(fund.TotalShares, 0d) && Near(fund.Nav, 0d));
            }
            else if (fund.TotalShares > 0d && fund.Cash > 0d)
            {
                Check(label + " NAV invariant " + fund.Id, Near(fund.TotalShares * fund.Nav, fund.Cash, 0.01d));
            }
        }
    }

    private static void CheckNear(string name, double actual, double expected)
    {
        CheckNear(name, actual, expected, 0.0001d);
    }

    private static void CheckNear(string name, double actual, double expected, double tolerance)
    {
        Check(name, Near(actual, expected, tolerance),
            "actual=" + actual.ToString("0.000000") + " expected=" + expected.ToString("0.000000"));
    }

    private static bool SameSeries(string left, List<double> right)
    {
        if (right == null || right.Count == 0)
        {
            return string.IsNullOrEmpty(left);
        }
        string[] parts = left.Split(new char[] { ',' });
        if (parts.Length != right.Count)
        {
            return false;
        }
        for (int i = 0; i < parts.Length; i++)
        {
            double value;
            if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value)
                || !Near(value, right[i], 0.00005d))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Near(double left, double right, double tolerance)
    {
        return !double.IsNaN(left) && !double.IsNaN(right)
            && Math.Abs(left - right) <= tolerance;
    }

    private static bool Near(double left, double right)
    {
        return Near(left, right, 0.0001d);
    }

    private static void Check(string name, bool ok)
    {
        Check(name, ok, string.Empty);
    }

    private static void Check(string name, bool ok, string detail)
    {
        if (ok)
        {
            Pass++;
            return;
        }
        Fail++;
        Console.WriteLine("  FAIL  FI " + name + (string.IsNullOrEmpty(detail) ? string.Empty : " | " + detail));
    }
}
