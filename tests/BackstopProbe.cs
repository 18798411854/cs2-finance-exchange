using System;
using System.Collections.Generic;
using FinanceExchange.Domain;

/// <summary>
/// 城市托底基金探针：
///   · 纯规则：额度 / 计划夹取 / 可买股数 / 卖出股数 / 存档校验；
///   · 集成：真实买入、共享可买池扣减、止盈卖出、派息、存档往返、换城重置；
///   · 安全：默认未启用 ⇒ 不交易、不影响既有玩法。
/// </summary>
internal static class BackstopProbe
{
    internal static int Pass;
    internal static int Fail;
    private static double s_WalletDelta;

    internal static void Run()
    {
        Console.WriteLine("Backstop fund probe: start");
        Scenario("default state", TestDefaultState);
        Scenario("plan validation", TestPlanValidation);
        Scenario("disabled does not trade", TestDisabledDoesNotTrade);
        Scenario("buy on dip and share pool", TestBuyOnDipAndSharePool);
        Scenario("take profit sell", TestTakeProfitSell);
        Scenario("delisted holding forced exit", TestDelistedForcedExit);
        Scenario("dividend to real holding", TestDividendToFund);
        Scenario("persistence and city reset", TestPersistenceAndReset);
        Scenario("persisted validation and normalize", TestPersistedValidation);
        Console.WriteLine("Backstop fund probe passed: " + Pass.ToString()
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
            Console.WriteLine("  FAIL  BS scenario " + name + ": " + exception.Message);
        }
    }

    private static void TestDefaultState()
    {
        ExchangeStore.ResetAll(1000000000d);
        BackstopRowView fund = ExchangeStore.BuildSnapshot().Backstop;
        Check("BS default exists", fund != null);
        CheckNear("BS default credit limit", fund.CreditLimit, BackstopFundRules.kDefaultCreditLimit);
        CheckNear("BS default cash", fund.Cash, BackstopFundRules.kDefaultCreditLimit);
        Check("BS default disabled", fund.Enabled == 0);
        Check("BS default empty", fund.HoldingCount == 0 && fund.Holdings.Count == 0);
        Check("BS default plan", Near(fund.BuyTriggerPercent, BackstopFundRules.kDefaultTriggerPercent)
            && Near(fund.DailyBuyBudget, BackstopFundRules.kDefaultDailyBuyBudget)
            && Near(fund.MaxHoldingPercent, BackstopFundRules.kDefaultMaxHoldingPercent)
            && Near(fund.TakeProfitPercent, BackstopFundRules.kDefaultTakeProfitPercent)
            && Near(fund.DailySellBudget, BackstopFundRules.kDefaultDailySellBudget));
        Check("BS default notice", !string.IsNullOrEmpty(fund.Notice));
    }

    private static void TestPlanValidation()
    {
        Setup();
        string message;
        bool rejected = ExchangeStore.SetBackstopPlan(
            true, 0.1d, 1000000000d, 5d, 10d, 500000000d, out message);
        Check("BS rejects trigger below minimum", !rejected);

        rejected = ExchangeStore.SetBackstopPlan(
            true, 3d, 1d, 5d, 10d, 500000000d, out message);
        Check("BS rejects buy budget below minimum", !rejected);

        rejected = ExchangeStore.SetBackstopPlan(
            true, 3d, 1000000000d, 50d, 10d, 500000000d, out message);
        Check("BS rejects holding cap above maximum", !rejected);

        rejected = ExchangeStore.SetBackstopPlan(
            true, 3d, 1000000000d, 5d, 500d, 500000000d, out message);
        Check("BS rejects take profit above maximum", !rejected);

        bool accepted = ExchangeStore.SetBackstopPlan(
            true, 4d, 2000000000d, 4d, 12d, 600000000d, out message);
        BackstopRowView fund = ExchangeStore.BuildSnapshot().Backstop;
        Check("BS accepts valid plan", accepted && fund.Enabled == 1);
        Check("BS plan round-trips to snapshot", Near(fund.BuyTriggerPercent, 4d)
            && Near(fund.DailyBuyBudget, 2000000000d)
            && Near(fund.MaxHoldingPercent, 4d)
            && Near(fund.TakeProfitPercent, 12d)
            && Near(fund.DailySellBudget, 600000000d));
    }

    private static void TestDisabledDoesNotTrade()
    {
        Setup();
        double industryPrice = FindQuote(ExchangeStore.BuildSnapshot(), "INDUSTRY").Price;
        AdvanceDay(1, state => SetIndustryPriceRatio(state, 0.88d));
        BackstopRowView fund = ExchangeStore.BuildSnapshot().Backstop;
        AssetQuote industry = FindQuote(ExchangeStore.BuildSnapshot(), "INDUSTRY");
        Check("BS disabled does not buy", fund.HoldingCount == 0 && fund.Holdings.Count == 0);
        CheckNear("BS disabled cash untouched", fund.Cash, BackstopFundRules.kDefaultCreditLimit);
        Check("BS disabled does not take over the dip", industry.Price < industryPrice);
    }

    private static void TestBuyOnDipAndSharePool()
    {
        Setup();
        string message;
        bool enabled = ExchangeStore.SetBackstopPlan(
            true, 3d, 1000000000d, 5d, 10d, 500000000d, out message);
        Check("BS buy plan enabled", enabled);

        ExchangeSnapshot before = ExchangeStore.BuildSnapshot();
        AssetQuote industryBefore = FindQuote(before, "INDUSTRY");
        double totalShares = industryBefore.Shares;
        double priceBefore = industryBefore.Price;

        AdvanceDay(1, state => SetIndustryPriceRatio(state, 0.90d));

        ExchangeSnapshot after = ExchangeStore.BuildSnapshot();
        BackstopRowView fund = after.Backstop;
        AssetQuote industryAfter = FindQuote(after, "INDUSTRY");
        BackstopHoldingRowView holding = FindHolding(fund, "INDUSTRY");

        Check("BS bought on 10% dip", fund.HoldingCount >= 1 && holding != null,
            "enabled=" + fund.Enabled + " cash=" + fund.Cash.ToString("0.##")
            + " count=" + fund.HoldingCount
            + " availBefore=" + industryBefore.AvailableShares
            + " shares=" + industryBefore.Shares
            + " cit=" + industryBefore.HeldByCitizens
            + " restricted=" + industryBefore.RestrictedShares
            + " priceBefore=" + priceBefore.ToString("0.##")
            + " priceAfter=" + industryAfter.Price.ToString("0.##")
            + " notice=" + fund.Notice);
        Check("BS bought real shares", holding != null && holding.Shares > 0);
        Check("BS cash reduced by purchase", fund.Cash < BackstopFundRules.kDefaultCreditLimit);
        Check("BS holdings value positive", fund.HoldingsValue > 0d);
        Check("BS total asset conserved minus friction",
            Math.Abs(fund.TotalAsset - BackstopFundRules.kDefaultCreditLimit) < fund.Cash * 0.01d);
        Check("BS single holding cap respected", holding != null && holding.HeldPercent <= 5.0001d);
        Check("BS daily buy budget respected", fund.LastBuyNotional <= 1000000000d + 0.01d);
        Check("BS buy count recorded", fund.LastBuyCount >= 1);

        double occupied = industryAfter.HeldByPlayer + industryAfter.HeldByCitizens
            + industryAfter.RestrictedShares + (holding == null ? 0d : holding.Shares);
        CheckNear("BS available pool excludes fund shares",
            industryAfter.AvailableShares + occupied, totalShares, 2d);
        Check("BS buy supports price above the dip", industryAfter.Price > priceBefore * 0.90d);
        Check("BS day notice", !string.IsNullOrEmpty(fund.Notice));

        // 玩家不能把托底基金已经买走的股份再买一遍：下单闸门必须看得见基金持仓。
        ExchangeStore.SetMarketHalted(false, string.Empty);
        ExchangeStore.SetGameClock(1, 600);
        OrderRequest overBuy = new OrderRequest();
        overBuy.AssetId = "INDUSTRY";
        overBuy.Side = OrderSide.Long;
        overBuy.Quantity = (int)industryAfter.AvailableShares + 100;
        overBuy.Leverage = 1d;
        string orderError;
        double orderDelta;
        bool orderOk = ExchangeStore.PlaceOrder(overBuy, 20d, out orderDelta, out orderError);
        Check("BS player cannot buy fund-held shares",
            !orderOk && orderError != null && orderError.Contains("超出可买数量"),
            "ok=" + orderOk + " err=" + orderError);

        // 持久化必须带上真实持仓，否则读档后基金"凭空空仓"而股本仍被占着。
        ExchangeStateData exported = ExchangeStore.ExportState();
        Check("BS exported with real holding", exported.Backstop != null
            && exported.Backstop.Holdings != null && exported.Backstop.Holdings.Count >= 1);
        Check("BS exported cash matches", Near(exported.Backstop.Cash, fund.Cash, 2d));
    }

    private static void TestTakeProfitSell()
    {
        Setup();
        string message;
        ExchangeStore.SetBackstopPlan(true, 3d, 1000000000d, 5d, 2d, 1000000000d, out message);

        AdvanceDay(1, state => SetIndustryPriceRatio(state, 0.95d));
        BackstopRowView afterBuy = ExchangeStore.BuildSnapshot().Backstop;
        BackstopHoldingRowView bought = FindHolding(afterBuy, "INDUSTRY");
        Check("BS take-profit setup bought", bought != null && bought.Shares > 0);
        if (bought == null)
        {
            return;
        }

        double avgCost = bought.AvgCost;
        int sharesBefore = bought.Shares;
        double cashBefore = afterBuy.Cash;

        AdvanceDay(2, state => SetIndustryPrice(state, avgCost * 1.05d));

        BackstopRowView afterSell = ExchangeStore.BuildSnapshot().Backstop;
        BackstopHoldingRowView remaining = FindHolding(afterSell, "INDUSTRY");
        Check("BS take-profit sold", afterSell.LastSellCount >= 1);
        Check("BS take-profit realized gain", afterSell.RealizedPnl > 0d);
        Check("BS take-profit cash increased", afterSell.Cash > cashBefore);
        Check("BS take-profit reduced shares",
            remaining == null || remaining.Shares < sharesBefore);
    }

    private static void TestDelistedForcedExit()
    {
        Setup();
        string message;
        ExchangeStore.SetBackstopPlan(true, 3d, 1000000000d, 5d, 100d, 1000000000d, out message);

        AdvanceDay(1, state => SetIndustryPriceRatio(state, 0.95d));
        BackstopRowView afterBuy = ExchangeStore.BuildSnapshot().Backstop;
        BackstopHoldingRowView bought = FindHolding(afterBuy, "INDUSTRY");
        Check("BS delist setup bought", bought != null && bought.Shares > 0);
        if (bought == null)
        {
            return;
        }

        double cashBefore = afterBuy.Cash;
        double exitPrice = bought.AvgCost * 1.02d;
        AdvanceDay(2, state =>
        {
            SetIndustryPrice(state, exitPrice);
            AssetStateData asset = FindAssetState(state, "INDUSTRY");
            if (asset != null)
            {
                // 风险退市：股本归零 + Delisted，持仓必须走强制清算，不能永远悬空。
                asset.Shares = 0d;
                asset.Delisted = true;
                asset.RiskState = (int)RiskWarningState.Delisted;
            }
        });

        BackstopRowView afterExit = ExchangeStore.BuildSnapshot().Backstop;
        Check("BS delisted holding removed", FindHolding(afterExit, "INDUSTRY") == null);
        Check("BS delisted exit credits cash", afterExit.Cash > cashBefore);
        Check("BS delisted exit realizes profit", afterExit.RealizedPnl > 0d);
        Check("BS delisted exit count", afterExit.LastSellCount >= 1);
    }

    private static void TestDividendToFund()
    {
        Setup();
        string message;
        ExchangeStore.SetBackstopPlan(true, 3d, 1000000000d, 5d, 100d, 1000000000d, out message);

        AdvanceDay(1, state => SetIndustryPriceRatio(state, 0.95d));
        BackstopRowView afterBuy = ExchangeStore.BuildSnapshot().Backstop;
        BackstopHoldingRowView bought = FindHolding(afterBuy, "INDUSTRY");
        Check("BS dividend setup bought", bought != null && bought.Shares > 0);
        if (bought == null)
        {
            return;
        }

        double avgCost = bought.AvgCost;
        double cashBefore = afterBuy.Cash;
        // 把触发线推到 20%（仍合法）避免第 30 天因昨收更高而再买一笔，污染"派息增加现金"的断言。
        ExchangeStore.SetBackstopPlan(true, 20d, 1000000000d, 5d, 100d, 1000000000d, out message);
        // 派息从 FirstSeenDay 起算 30 天（lastPaidDay < 0 时不会立刻派）：
        // 直接跳到第 30 天，验证"托底基金的真实持仓确实参与派息"。
        AdvanceDay(30, state =>
        {
            SetIndustryPrice(state, avgCost);
            DividendAssetStateData entry = EnsureDividendEntry(state, "INDUSTRY");
            entry.FirstSeenDay = 0;
            entry.LastPaidDay = -1;
        });

        BackstopRowView afterDividend = ExchangeStore.BuildSnapshot().Backstop;
        List<DividendRecord> records = ExchangeStore.ReadDividendRecords();
        bool industryRecord = false;
        double recordPerShare = 0d;
        for (int i = 0; i < records.Count; i++)
        {
            if (records[i] != null
                && string.Equals(records[i].AssetId, "INDUSTRY", StringComparison.OrdinalIgnoreCase)
                && records[i].DayIndex == 30)
            {
                industryRecord = true;
                recordPerShare = records[i].DividendPerShare;
            }
        }

        Check("BS dividend credited", afterDividend.DividendCash > 0d,
            "divCash=" + afterDividend.DividendCash.ToString("0.##")
            + " cash=" + afterDividend.Cash.ToString("0.##")
            + " holding=" + (FindHolding(afterDividend, "INDUSTRY") == null
                ? "none"
                : FindHolding(afterDividend, "INDUSTRY").Shares.ToString())
            + " record=" + industryRecord
            + " perShare=" + recordPerShare.ToString("0.####")
            + " sells=" + afterDividend.LastSellCount
            + " notice=" + afterDividend.Notice);
        Check("BS dividend increases cash", afterDividend.Cash > cashBefore);
    }

    private static void TestPersistenceAndReset()
    {
        Setup();
        string message;
        ExchangeStore.SetBackstopPlan(true, 3d, 1000000000d, 5d, 10d, 500000000d, out message);
        AdvanceDay(1, state => SetIndustryPriceRatio(state, 0.94d));
        BackstopRowView before = ExchangeStore.BuildSnapshot().Backstop;
        Check("BS persistence setup bought", before.HoldingCount >= 1);

        ExchangeStateData exported = ExchangeStore.ExportState();
        ExchangeStore.ImportState(exported);
        BackstopRowView after = ExchangeStore.BuildSnapshot().Backstop;
        Check("BS persistence keeps plan", after.Enabled == 1
            && Near(after.BuyTriggerPercent, before.BuyTriggerPercent)
            && Near(after.DailyBuyBudget, before.DailyBuyBudget));
        Check("BS persistence keeps holdings", after.HoldingCount == before.HoldingCount
            && Near(after.Cash, before.Cash, 1d));

        ExchangeStore.ResetAll(1000000000d);
        BackstopRowView reset = ExchangeStore.BuildSnapshot().Backstop;
        Check("BS city reset clears holdings", reset.HoldingCount == 0);
        Check("BS city reset restores quota",
            Near(reset.Cash, BackstopFundRules.kDefaultCreditLimit)
            && reset.Enabled == 0);
    }

    private static void TestPersistedValidation()
    {
        BackstopFundState valid = BackstopFundRules.CreateDefault(3);
        string reason;
        Check("BS valid persisted state", BackstopFundRules.TryValidatePersistedState(valid, out reason));

        BackstopFundState nanCash = BackstopFundRules.CreateDefault(3);
        nanCash.Cash = double.NaN;
        Check("BS NaN cash rejected", !BackstopFundRules.TryValidatePersistedState(nanCash, out reason));

        BackstopFundState badHolding = BackstopFundRules.CreateDefault(3);
        badHolding.Holdings.Add(new BackstopHoldingState
        {
            AssetId = "INDUSTRY",
            Symbol = "IND",
            Shares = 100,
            AvgCost = 10d
        });
        Check("BS valid holding accepted", BackstopFundRules.TryValidatePersistedState(badHolding, out reason));

        badHolding.Holdings.Add(new BackstopHoldingState
        {
            AssetId = "INDUSTRY",
            Symbol = "IND",
            Shares = 100,
            AvgCost = 10d
        });
        Check("BS duplicate holding rejected", !BackstopFundRules.TryValidatePersistedState(badHolding, out reason));

        badHolding.Holdings.Clear();
        badHolding.Holdings.Add(new BackstopHoldingState
        {
            AssetId = "INDUSTRY",
            Symbol = "IND",
            Shares = -1,
            AvgCost = 10d
        });
        Check("BS negative shares rejected", !BackstopFundRules.TryValidatePersistedState(badHolding, out reason));

        BackstopFundState dirty = BackstopFundRules.CreateDefault(3);
        dirty.CreditLimit = double.NaN;
        dirty.Cash = -5d;
        dirty.BuyTriggerPercent = -3d;
        dirty.DailyBuyBudget = double.NaN;
        dirty.MaxHoldingPercent = 99d;
        dirty.TakeProfitPercent = -1d;
        dirty.DailySellBudget = 0d;
        dirty.Holdings.Add(new BackstopHoldingState
        {
            AssetId = "INDUSTRY",
            Symbol = "IND",
            Shares = 100,
            AvgCost = 10d
        });
        dirty.Holdings.Add(new BackstopHoldingState
        {
            AssetId = "INDUSTRY",
            Symbol = "IND",
            Shares = 100,
            AvgCost = 10d
        });
        BackstopFundRules.Normalize(dirty);
        Check("BS normalize clamps quota", Near(dirty.CreditLimit, BackstopFundRules.kDefaultCreditLimit));
        Check("BS normalize clamps cash", Near(dirty.Cash, 0d));
        Check("BS normalize clamps plan",
            dirty.BuyTriggerPercent >= BackstopFundRules.kMinTriggerPercent
            && dirty.BuyTriggerPercent <= BackstopFundRules.kMaxTriggerPercent
            && dirty.DailyBuyBudget >= BackstopFundRules.kMinDailyBuyBudget
            && dirty.MaxHoldingPercent <= BackstopFundRules.kMaxMaxHoldingPercent
            && dirty.TakeProfitPercent >= BackstopFundRules.kMinTakeProfitPercent
            && dirty.DailySellBudget >= BackstopFundRules.kMinDailySellBudget);
        Check("BS normalize dedupes holdings", dirty.Holdings.Count == 1);

        Check("BS buy quantity respects lot and cap",
            BackstopFundRules.BuyQuantity(1000000d, 10d, 100, 500) == 500
            && BackstopFundRules.BuyQuantity(1000000d, 10d, 100, 100000) == 100000
            && BackstopFundRules.BuyQuantity(500d, 10d, 100, 10000) == 0);
        Check("BS sell quantity fraction and budget",
            BackstopFundRules.SellQuantity(1000, 1000000d, 10d) == 250
            && BackstopFundRules.SellQuantity(1000, 1000d, 10d) == 100
            && BackstopFundRules.SellQuantity(40, 1000000d, 10d) == 10);
        Check("BS drop percent", Near(BackstopFundRules.DropPercent(90d, 100d), 10d));
        Check("BS invalid drop is zero", Near(BackstopFundRules.DropPercent(0d, 100d), 0d));
    }

    private static void Setup()
    {
        ExchangeStore.ResetAll(1000000000d);
        s_WalletDelta = 0d;
        ExchangeStore.SetCityName("Backstop City");
        ExchangeStore.SetGameClock(1, 0);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCitizenFlow(new CitizenFlowSummary());
        ExchangeStore.ApplyCityTick(Metrics(0), BuildOptions());

        ExchangeStateData state = ExchangeStore.ExportState();
        state.ExchangeLevel = 3;
        state.LastExchangeSettledDay = 0;
        state.LastFinanceInterestDay = 0;
        state.MarketHalted = true;
        state.HaltReason = "Backstop probe";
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
        ExchangeStore.ApplyCityTick(Metrics(0), BuildOptions());
        ExchangeStore.SetGameClock(1, 0);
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
        state.HaltReason = "Backstop probe";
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

    private static ExchangeOptions BuildOptions()
    {
        ExchangeOptions options = new ExchangeOptions();
        options.Fees = TradeFeeOptions.None;
        options.EnableUpkeep = false;
        options.EnableTaxBonus = false;
        options.CitizenFeePercent = 0.05d;
        options.CitizenCashEnabled = false;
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
            // MarketEngine 会用 Major/Minor 反推 RestrictedShares；只清聚合值会被下一拍重建回来。
            asset.RestrictedSharesMajor = 0d;
            asset.RestrictedSharesMinor = 0d;
            // 不能把所有股份都锁进增发限售（那会让可买池恒为 0，托底基金永远买不到）。
            asset.CapitalLockedShares = 0d;
            asset.CapitalLockUntilDay = -1;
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
                // 托底参照价 = 近 20 日最高收盘。探针把日线重置成"基准日收盘 = 昨收"，
                // 这样 ratio=0.90 就精确对应 10% 回撤，不依赖随机历史。
                SeedIndustryDailyClose(asset, asset.PreviousClose);
                asset.Price = asset.PreviousClose * ratio;
            }
        }
    }

    private static void SeedIndustryDailyClose(AssetStateData asset, double referenceClose)
    {
        if (asset == null || !(referenceClose > 0d))
        {
            return;
        }

        if (asset.DailyCandles == null)
        {
            asset.DailyCandles = new List<double>();
        }

        if (asset.DailyCandleTimes == null)
        {
            asset.DailyCandleTimes = new List<double>();
        }

        // 扁平格式：[开, 高, 低, 收, 量] × N；时间与蜡烛一一对应。
        // 只留一根"第 0 日"的日线，收盘 = 基准价；今日的蜡烛会在真实行情里另行生成。
        asset.DailyCandles.Clear();
        asset.DailyCandleTimes.Clear();
        asset.DailyCandles.Add(referenceClose);
        asset.DailyCandles.Add(referenceClose);
        asset.DailyCandles.Add(referenceClose);
        asset.DailyCandles.Add(referenceClose);
        asset.DailyCandles.Add(0d);
        asset.DailyCandleTimes.Add(0d);
    }

    private static void SetIndustryPrice(ExchangeStateData state, double price)
    {
        if (state == null || state.Assets == null)
        {
            return;
        }

        for (int i = 0; i < state.Assets.Count; i++)
        {
            AssetStateData asset = state.Assets[i];
            if (asset != null && string.Equals(asset.Id, "INDUSTRY", StringComparison.OrdinalIgnoreCase))
            {
                asset.Price = price;
            }
        }
    }

    private static AssetStateData FindAssetState(ExchangeStateData state, string assetId)
    {
        if (state == null || state.Assets == null)
        {
            return null;
        }

        for (int i = 0; i < state.Assets.Count; i++)
        {
            AssetStateData asset = state.Assets[i];
            if (asset != null && string.Equals(asset.Id, assetId, StringComparison.OrdinalIgnoreCase))
            {
                return asset;
            }
        }

        return null;
    }

    private static DividendAssetStateData EnsureDividendEntry(ExchangeStateData state, string assetId)
    {
        if (state.Dividends == null)
        {
            state.Dividends = new DividendStateData();
        }

        state.Dividends.EnsureInitialized();
        for (int i = 0; i < state.Dividends.Assets.Count; i++)
        {
            DividendAssetStateData entry = state.Dividends.Assets[i];
            if (entry != null && string.Equals(entry.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        DividendAssetStateData created = new DividendAssetStateData();
        created.AssetId = assetId;
        created.Symbol = "IND";
        state.Dividends.Assets.Add(created);
        return created;
    }

    private static AssetQuote FindQuote(ExchangeSnapshot snapshot, string assetId)
    {
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            AssetQuote quote = snapshot.Assets[i];
            if (quote != null && string.Equals(quote.Id, assetId, StringComparison.OrdinalIgnoreCase))
            {
                return quote;
            }
        }

        throw new InvalidOperationException("asset not found: " + assetId);
    }

    private static BackstopHoldingRowView FindHolding(BackstopRowView fund, string assetId)
    {
        if (fund == null || fund.Holdings == null)
        {
            return null;
        }

        for (int i = 0; i < fund.Holdings.Count; i++)
        {
            BackstopHoldingRowView row = fund.Holdings[i];
            if (row != null && string.Equals(row.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    private static void Check(string name, bool condition)
    {
        if (condition)
        {
            Pass++;
            return;
        }

        Fail++;
        Console.WriteLine("  FAIL  " + name);
    }

    private static void CheckNear(string name, double actual, double expected)
    {
        CheckNear(name, actual, expected, 0.01d);
    }

    private static void CheckNear(string name, double actual, double expected, double tolerance)
    {
        Check(name, Near(actual, expected, tolerance),
            "actual=" + actual.ToString("0.######") + " expected=" + expected.ToString("0.######"));
    }

    private static void Check(string name, bool condition, string detail)
    {
        if (condition)
        {
            Pass++;
            return;
        }

        Fail++;
        Console.WriteLine("  FAIL  " + name + " (" + detail + ")");
    }

    private static bool Near(double left, double right)
    {
        return Near(left, right, 0.01d);
    }

    private static bool Near(double left, double right, double tolerance)
    {
        return !double.IsNaN(left) && !double.IsNaN(right)
            && Math.Abs(left - right) <= tolerance;
    }
}
