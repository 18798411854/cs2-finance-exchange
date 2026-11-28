using System;
using FinanceExchange.Domain;

// Standalone magnitude probe for the "close at 15:00 cannot place a close auction order" bug.
// It is NOT part of run-domain-tests.cmd. Keep this file ASCII-only.
internal static class AuctionCloseProbe
{
    private static void Main()
    {
        Console.WriteLine("minute | clock | phase | acceptsNewOrders | sessionState | openAuction | closeAuction");
        Console.WriteLine("-------+-------+-------+------------------+--------------+-------------+-------------");

        int[] minutes = new int[] { 899, 900, 901, 929, 930, 931 };
        for (int i = 0; i < minutes.Length; i++)
        {
            Probe(minutes[i]);
        }

        Console.WriteLine();
        Console.WriteLine("Extra: PhaseFor boundaries around the close");
        int[] around = new int[] { 555, 559, 560, 564, 565, 569, 570, 899, 900, 901, 929, 930, 931, 1439 };
        for (int i = 0; i < around.Length; i++)
        {
            int phase = AuctionRules.PhaseFor(around[i]);
            Console.WriteLine("  " + TradingSessionRules.FormatMinutes(around[i])
                + " (" + around[i].ToString() + ") => phase=" + phase.ToString()
                + " label=\"" + AuctionRules.PhaseLabel(phase, around[i]) + "\""
                + " accepts=" + AuctionRules.AcceptsNewOrders(phase).ToString()
                + " cancelable=" + AuctionRules.IsCancelable(phase).ToString());
        }

        Console.WriteLine();
        Console.WriteLine("kDaySessionCloseMinute = " + AuctionRules.kDaySessionCloseMinute.ToString()
            + " (" + TradingSessionRules.FormatMinutes(AuctionRules.kDaySessionCloseMinute) + ")");
        Console.WriteLine("kDefaultAfternoonEnd   = " + TradingSessionRules.kDefaultAfternoonEnd.ToString()
            + " (" + TradingSessionRules.FormatMinutes(TradingSessionRules.kDefaultAfternoonEnd) + ")");

        Console.WriteLine();
        ProbeNextOpen();
    }

    // End-to-end: 15:01 overnight close order must NOT fill today, and MUST fill at the next 09:30 open.
    private static void ProbeNextOpen()
    {
        Console.WriteLine("E2E: 15:01 overnight close order -> next 09:30 open");
        string positionId = SetupLongPosition();
        SnapshotProbe start = ReadSnapshot();
        double previousClose = start.IndustryPreviousClose;
        Console.WriteLine("  previousClose=" + previousClose.ToString("0.####")
            + " price=" + start.IndustryPrice.ToString("0.####"));

        ExchangeStore.SetGameClock(1, 15 * 60 + 1);
        string error;
        bool closeOk = ExchangeStore.PlaceCloseAuctionOrder(positionId, 4, previousClose * 0.90d, out error);
        Console.WriteLine("  15:01 place close(4 @ " + (previousClose * 0.90d).ToString("0.####") + ") => "
            + closeOk.ToString() + " " + error);

        OrderRequest counterparty = new OrderRequest();
        counterparty.AssetId = "INDUSTRY";
        counterparty.Side = OrderSide.Long;
        counterparty.Quantity = 4;
        counterparty.Leverage = 1d;
        counterparty.LimitPrice = previousClose * 1.09d;
        Console.WriteLine("  15:01 place open-buy(4 @ " + (previousClose * 1.09d).ToString("0.####") + ") => "
            + ExchangeStore.PlaceAuctionOrder(counterparty, 20d, out error).ToString() + " " + error);
        Console.WriteLine("  (this crossing player buy makes the same-day 15:05 tick a real test of the");
        Console.WriteLine("   [09:30, close) guard: with the guard removed it fills on day 0 at 15:05)");

        Report("after 15:01", positionId);

        CitizenFlowSummary flow = new CitizenFlowSummary();
        flow.ParticipationRate = 0.5d;
        flow.NetFlow = 0.2d;
        flow.ActiveTraders = 15000;
        flow.TradingVolume = 800000d;
        flow.AwarenessIndex = 0.7d;
        flow.CitizenHoldingsValue = 24000000d;
        flow.Revision = 1;
        ExchangeStore.SetCitizenFlow(flow);

        ExchangeStore.SetGameClock(1, 15 * 60 + 5);
        ExchangeStore.ApplyCityTick(Metrics(1));
        Report("after 15:05 tick", positionId);

        CityMetrics nextDay = Metrics(8);
        nextDay.DayIndex = 1;
        ExchangeStore.SetGameClock(1, 9 * 60 + 16);
        ExchangeStore.ApplyCityTick(nextDay);
        Report("after next-day 09:16 tick", positionId);

        bool citizenOk = ExchangeStore.PlaceCitizenAuctionOrder(
            "INDUSTRY", AuctionSide.Buy, 4, previousClose * 1.09d, out error);
        Console.WriteLine("  citizen buy(4 @ " + (previousClose * 1.09d).ToString("0.####") + ") => "
            + citizenOk.ToString() + " " + error);
        Report("after citizen buy", positionId);

        Console.WriteLine("  planned opening price = "
            + ExchangeStore.AuctionOpeningPrice("INDUSTRY").ToString("0.####"));

        ExchangeStore.SetGameClock(1, 9 * 60 + 30);
        CityMetrics matchDay = Metrics(9);
        matchDay.DayIndex = 1;
        ExchangeStore.ApplyCityTick(matchDay);
        Report("after next-day 09:30 tick", positionId);

        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        int newFills = Math.Min(snapshot.Fills.Count, 8);
        for (int i = 0; i < newFills; i++)
        {
            FillView fill = snapshot.Fills[i];
            Console.WriteLine("  fill[" + i.ToString() + "] action=" + fill.Action.ToString()
                + " qty=" + fill.Quantity.ToString()
                + " price=" + fill.Price.ToString("0.####")
                + " symbol=" + fill.Symbol
                + " day=" + fill.DayIndex.ToString());
        }
    }

    private static void Report(string label, string positionId)
    {
        SnapshotProbe probe = ReadSnapshot();
        System.Collections.Generic.List<AuctionOrderView> orders = ExchangeStore.AuctionOrders();
        Console.WriteLine("  " + label + ": orders=" + orders.Count.ToString()
            + " overnight=" + ExchangeStore.OvernightOrderCount.ToString()
            + " positionQty=" + probe.IndustryQuantity.ToString()
            + " frozen=" + probe.IndustryFrozen.ToString()
            + " fills=" + probe.FillCount.ToString()
            + " phase=" + ExchangeStore.AuctionPhaseState.ToString());

        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        for (int i = 0; i < snapshot.Positions.Count; i++)
        {
            PositionView position = snapshot.Positions[i];
            if (!string.Equals(position.AssetId, "INDUSTRY", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Console.WriteLine("      position " + position.Id
                + " side=" + position.Side.ToString()
                + " qty=" + position.Quantity.ToString()
                + " frozen=" + position.FrozenQuantity.ToString()
                + " entry=" + position.EntryPrice.ToString("0.####")
                + " margin=" + position.Margin.ToString("0.##"));
        }

        for (int i = 0; i < orders.Count; i++)
        {
            Console.WriteLine("      order " + orders[i].Id + " " + orders[i].Side
                + " qty=" + orders[i].Quantity.ToString()
                + " price=" + orders[i].Price.ToString("0.####")
                + " overnight=" + orders[i].IsOvernight.ToString()
                + " intent=" + orders[i].Intent);
        }
    }

    private static void Probe(int minute)
    {
        string positionId = SetupLongPosition();

        ExchangeStore.SetGameClock(1, minute);

        int phase = AuctionRules.PhaseFor(minute);
        int storePhase = ExchangeStore.AuctionPhaseState;
        bool accepts = AuctionRules.AcceptsNewOrders(phase);

        TradingSessionSettings sessions = RegularSessions();
        int sessionState = TradingSessionRules.Evaluate(sessions, 1, minute);

        SnapshotProbe snap = ReadSnapshot();
        double price = snap.IndustryPrice;

        string openError;
        bool openOk = TryPlaceOpenAuction(price, out openError);

        string closeError;
        bool closeOk = ExchangeStore.PlaceCloseAuctionOrder(positionId, 2, price * 0.99d, out closeError);

        SnapshotProbe after = ReadSnapshot();

        Console.WriteLine(
            Pad(TradingSessionRules.FormatMinutes(minute), 6) + " | "
            + Pad(minute.ToString(), 5) + " | "
            + Pad(phase.ToString() + "/" + storePhase.ToString(), 5) + " | "
            + Pad(accepts.ToString(), 16) + " | "
            + Pad(sessionState.ToString(), 12) + " | "
            + Pad(openOk ? "OK" : "REJECT", 11) + " | "
            + Pad(closeOk ? "OK" : "REJECT", 11));

        Console.WriteLine("        open  => " + (openOk ? "(accepted)" : "\"" + openError + "\""));
        Console.WriteLine("        close => " + (closeOk ? "(accepted)" : "\"" + closeError + "\""));
        Console.WriteLine("        frozen position: before=" + snap.IndustryFrozen.ToString()
            + " after=" + after.IndustryFrozen.ToString()
            + " queueOvernight=" + after.OvernightCount.ToString());
    }

    private static bool TryPlaceOpenAuction(double price, out string error)
    {
        OrderRequest request = new OrderRequest();
        request.AssetId = "INDUSTRY";
        request.Side = OrderSide.Long;
        request.Quantity = 2;
        request.Leverage = 1d;
        request.LimitPrice = price;
        return ExchangeStore.PlaceAuctionOrder(request, 20d, out error);
    }

    private sealed class SnapshotProbe
    {
        public double IndustryPrice;
        public double IndustryPreviousClose;
        public int IndustryQuantity;
        public int IndustryFrozen;
        public int OvernightCount;
        public int FillCount;
    }

    private static SnapshotProbe ReadSnapshot()
    {
        SnapshotProbe probe = new SnapshotProbe();
        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        probe.FillCount = snapshot.Fills.Count;

        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            if (string.Equals(snapshot.Assets[i].Id, "INDUSTRY", StringComparison.OrdinalIgnoreCase))
            {
                probe.IndustryPrice = snapshot.Assets[i].Price;
                probe.IndustryPreviousClose = snapshot.Assets[i].PreviousClose;
                break;
            }
        }

        for (int i = 0; i < snapshot.Positions.Count; i++)
        {
            if (string.Equals(snapshot.Positions[i].AssetId, "INDUSTRY", StringComparison.OrdinalIgnoreCase))
            {
                probe.IndustryQuantity = snapshot.Positions[i].Quantity;
                probe.IndustryFrozen = snapshot.Positions[i].FrozenQuantity;
                break;
            }
        }

        System.Collections.Generic.List<AuctionOrderView> orders = ExchangeStore.AuctionOrders();
        for (int i = 0; i < orders.Count; i++)
        {
            if (orders[i].IsOvernight)
            {
                probe.OvernightCount += 1;
            }
        }

        return probe;
    }

    private static string Pad(string text, int width)
    {
        if (text == null)
        {
            text = string.Empty;
        }

        while (text.Length < width)
        {
            text += " ";
        }

        return text;
    }

    private static string SetupLongPosition()
    {
        ExchangeStore.ResetAll(1000000d);
        ExchangeStore.SetCityName("Auction Close Probe City");
        ExchangeStore.SetPriceLimitPercent(10d);
        ExchangeStore.SetTradingSessions(RegularSessions());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Off, 0d);
        ExchangeStore.SetCitizenFlow(new CitizenFlowSummary());
        ExchangeStore.SetGameClock(1, 10 * 60);
        ExchangeStore.ApplyCityTick(Metrics(0));

        OrderRequest request = new OrderRequest();
        request.AssetId = "INDUSTRY";
        request.Side = OrderSide.Long;
        request.Quantity = 10;
        request.Leverage = 1d;

        double walletDelta;
        string error;
        if (!ExchangeStore.PlaceOrder(request, 20d, out walletDelta, out error))
        {
            Console.WriteLine("SETUP FAILED: " + error);
            return string.Empty;
        }

        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        for (int i = 0; i < snapshot.Positions.Count; i++)
        {
            if (string.Equals(snapshot.Positions[i].AssetId, "INDUSTRY", StringComparison.OrdinalIgnoreCase))
            {
                return snapshot.Positions[i].Id;
            }
        }

        Console.WriteLine("SETUP FAILED: no position");
        return string.Empty;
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

    private static CityMetrics Metrics(int tick)
    {
        CityMetrics metrics = new CityMetrics();
        metrics.TickIndex = tick;
        metrics.DayIndex = tick / 8;
        metrics.Population = 25000;
        metrics.UnemploymentRate = 0.065d;
        metrics.HomelessnessRate = 0.012d;
        metrics.HouseholdWealth = 18000d;
        metrics.CommercialTaxableIncome = 10000d;
        metrics.IndustrialTaxableIncome = 10000d;
        metrics.OfficeTaxableIncome = 10000d;
        metrics.TouristCount = 1100d;
        metrics.Trade = 15000d;
        metrics.Income = 90000d;
        metrics.Expense = 85000d;
        metrics.Treasury = 500000L;
        metrics.OfficeBuildingCount = 3;
        metrics.Liquidity = 0.75d;
        return metrics;
    }
}
