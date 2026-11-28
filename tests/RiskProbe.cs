using System;
using System.Collections.Generic;
using System.Globalization;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **风险警示与退市·量级探针**（独立可执行，**不属于** run-domain-tests）。
    ///
    /// 目的：把阈值常量标定在"实测能触发 / 正常标的不误伤"的量级上，而不是照抄 A 股绝对数。
    /// 输出：每支股票的各日线窗口观测值（收盘价、**日成交量**、市值、日均资金流）以及
    ///       三条交易类退市规则当前的连续命中长度。
    ///
    /// 用法：tests\run-risk-probe.cmd [days]
    /// </summary>
    public static class RiskProbe
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static int Main(string[] args)
        {
            int days = 45;
            if (args != null && args.Length > 0)
            {
                int parsed;
                if (int.TryParse(args[0], out parsed) && parsed > 0)
                {
                    days = parsed;
                }
            }

            const int ticksPerDay = 8;
            Console.WriteLine("=== Risk magnitude probe (days=" + days.ToString(Inv)
                + ", ticksPerDay=" + ticksPerDay.ToString(Inv) + ") ===");

            ExchangeStore.Initialize("Risk Probe City", 2000000d);

            CitizenFlowSummary flow = new CitizenFlowSummary();
            flow.ParticipationRate = 0.35d;
            flow.NetFlow = 0d;
            flow.ActiveTraders = 8000;
            flow.TradingVolume = 3000000d;
            flow.AwarenessIndex = 0.6d;
            flow.CitizenHoldingsValue = 400000000d;
            flow.Revision = 1;

            List<double> perTickVolumes = new List<double>();
            for (int day = 1; day <= days; day++)
            {
                for (int tickInDay = 0; tickInDay < ticksPerDay; tickInDay++)
                {
                    int tick = (day - 1) * ticksPerDay + tickInDay;
                    flow.Revision = tick + 1;
                    ExchangeStore.SetCitizenFlow(flow);
                    ExchangeStore.ApplyCityTick(BuildMetrics(tick, day));
                    if (day == days)
                    {
                        ExchangeSnapshot live = ExchangeStore.BuildSnapshot();
                        for (int i = 0; i < live.Assets.Count; i++)
                        {
                            if (live.Assets[i].Kind == AssetKind.Stock)
                            {
                                perTickVolumes.Add(live.Assets[i].Volume);
                            }
                        }
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine("--- 每拍成交量（最后一日的 股票 样本，单位：股）---");
            Console.WriteLine("  samples=" + perTickVolumes.Count.ToString(Inv)
                + " min=" + Min(perTickVolumes).ToString("0", Inv)
                + " median=" + Median(perTickVolumes).ToString("0", Inv)
                + " max=" + Max(perTickVolumes).ToString("0", Inv));

            ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
            Console.WriteLine();
            Console.WriteLine("--- 每支股票的日线观测值 ---");
            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                AssetQuote quote = snapshot.Assets[i];
                if (quote.Kind != AssetKind.Stock)
                {
                    continue;
                }

                ReportAsset(quote.Id, quote.Symbol);
            }

            Console.WriteLine();
            Console.WriteLine("--- 本地小市值标的（注册一只 0.8 元 / 小深度 的壳公司）---");
            string error;
            bool ok = ExchangeStore.RegisterListedCompany(
                "shell-co",
                "SHELL",
                "壳资源测试",
                "Shell Test Co",
                0.8d,
                200000d,
                0.02d,
                out error);
            Console.WriteLine("  register=" + ok.ToString() + " error=" + (error ?? string.Empty));
            for (int day = days + 1; day <= days + 2; day++)
            {
                for (int tickInDay = 0; tickInDay < ticksPerDay; tickInDay++)
                {
                    int tick = (day - 1) * ticksPerDay + tickInDay;
                    ExchangeStore.SetCitizenFlow(flow);
                    ExchangeStore.ApplyCityTick(BuildMetrics(tick, day));
                }
            }

            ReportAsset("LC_shell-co", "SHELL");

            ScenarioChecks(days, ticksPerDay);
            LowLiquidityVolumeCheck(ticksPerDay);
            return 0;
        }

        /// <summary>
        /// 成交量退市的**可达性**验证：城市流动性≈0（liquidityBoost 取下限 0.65）时
        /// 每拍成交量会明显低于常态。用于标定 <see cref="RiskWarningThresholds.VolumeFloorShares"/>。
        /// </summary>
        private static void LowLiquidityVolumeCheck(int ticksPerDay)
        {
            Console.WriteLine();
            Console.WriteLine("--- 低流动性城市（Liquidity=0）+ ST 的成交量 ---");
            ExchangeStore.ResetAll(2000000d);
            ExchangeStore.Initialize("Low Liquidity City", 2000000d);

            const int days = 35;
            for (int day = 1; day <= days; day++)
            {
                for (int t = 0; t < ticksPerDay; t++)
                {
                    ExchangeStore.ApplyCityTick(BuildMetrics((day - 1) * ticksPerDay + t, day, 0d));
                }
            }

            ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
            List<double> volumes = new List<double>();
            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                if (snapshot.Assets[i].Kind == AssetKind.Stock)
                {
                    volumes.Add(snapshot.Assets[i].Volume);
                }
            }

            Console.WriteLine("  per-tick volume: min=" + Min(volumes).ToString("0", Inv)
                + " median=" + Median(volumes).ToString("0", Inv)
                + " max=" + Max(volumes).ToString("0", Inv)
                + "  (floor=" + RiskWarningThresholds.VolumeFloorShares.ToString("0", Inv) + ")");

            // 把成交量最低的几只标的上 ST，再跑一天看成交量是否跌破下限。
            List<AssetQuote> stocks = new List<AssetQuote>();
            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                if (snapshot.Assets[i].Kind == AssetKind.Stock)
                {
                    stocks.Add(snapshot.Assets[i]);
                }
            }

            stocks.Sort(delegate(AssetQuote a, AssetQuote b) { return a.Volume.CompareTo(b.Volume); });
            for (int i = 0; i < stocks.Count && i < 3; i++)
            {
                string error;
                bool ok = ExchangeStore.ImplementSt(stocks[i].Id, "probe low liquidity", out error);
                Console.WriteLine("  ST " + stocks[i].Symbol + " ok=" + ok.ToString()
                    + " volBefore=" + stocks[i].Volume.ToString("0"));
            }

            for (int t = 0; t < ticksPerDay; t++)
            {
                ExchangeStore.ApplyCityTick(BuildMetrics(days * ticksPerDay + t, days + 1, 0d));
            }

            ExchangeSnapshot after = ExchangeStore.BuildSnapshot();
            for (int i = 0; i < after.Assets.Count; i++)
            {
                AssetQuote quote = after.Assets[i];
                if (quote.Kind != AssetKind.Stock || quote.RiskState == 0)
                {
                    continue;
                }

                Console.WriteLine("    " + quote.Symbol + " state=" + quote.RiskStateName
                    + " perTickVol=" + quote.Volume.ToString("0")
                    + " belowFloor=" + (quote.Volume < RiskWarningThresholds.VolumeFloorShares).ToString());
            }

            // 走满 VolumeDays 日后看规则是否真的判定退市。
            for (int day = days + 2; day <= days + 2 + RiskWarningThresholds.VolumeDays + 1; day++)
            {
                for (int t = 0; t < ticksPerDay; t++)
                {
                    ExchangeStore.ApplyCityTick(BuildMetrics((day - 1) * ticksPerDay + t, day, 0d));
                }
            }

            ExchangeSnapshot final = ExchangeStore.BuildSnapshot();
            for (int i = 0; i < final.Assets.Count; i++)
            {
                AssetQuote quote = final.Assets[i];
                if (quote.Kind != AssetKind.Stock || quote.RiskState == 0)
                {
                    continue;
                }

                Console.WriteLine("    after " + RiskWarningThresholds.VolumeDays.ToString()
                    + "d: " + quote.Symbol + " state=" + quote.RiskStateName
                    + " delisted=" + quote.Delisted.ToString()
                    + " reason=" + quote.RiskReason);
            }
        }

        /// <summary>端到端量级 / 行为抽查：ST 的涨跌幅、名称前缀、成交量系数、整理期节奏。</summary>
        private static void ScenarioChecks(int days, int ticksPerDay)
        {
            Console.WriteLine();
            Console.WriteLine("--- 端到端抽查 ---");

            ExchangeSnapshot before = ExchangeStore.BuildSnapshot();
            AssetQuote target = null;
            for (int i = 0; i < before.Assets.Count; i++)
            {
                if (before.Assets[i].Kind == AssetKind.Stock && before.Assets[i].RiskState == 0)
                {
                    target = before.Assets[i];
                    break;
                }
            }

            if (target == null)
            {
                Console.WriteLine("  no normal stock found");
                return;
            }

            double volumeBefore = target.Volume;
            double limitBefore = target.PriceLimitPercent;
            string nameBefore = target.DisplayName;

            string error;
            bool ok = ExchangeStore.ImplementSt(target.Id, "probe", out error);
            AssetQuote afterSt = Find(ExchangeStore.BuildSnapshot(), target.Id);
            Console.WriteLine("  ST: ok=" + ok.ToString() + " err=" + (error ?? string.Empty)
                + " limit " + limitBefore.ToString("0.##") + "% -> " + afterSt.PriceLimitPercent.ToString("0.##") + "%"
                + " name '" + nameBefore + "' -> '" + afterSt.DisplayName + "'"
                + " prefix=" + afterSt.RiskPrefix
                + " state=" + afterSt.RiskStateName);

            // 跑一拍看成交量系数是否生效。
            int tick = days * ticksPerDay;
            ExchangeStore.ApplyCityTick(BuildMetrics(tick + 1, days + 1));
            AssetQuote afterTick = Find(ExchangeStore.BuildSnapshot(), target.Id);
            Console.WriteLine("  volume " + volumeBefore.ToString("0") + " -> " + afterTick.Volume.ToString("0")
                + " (ratio " + (volumeBefore > 0d ? afterTick.Volume / volumeBefore : 0d).ToString("0.###") + ")");

            // 退市整理期节奏。
            bool delisted = ExchangeStore.ForceDelist(target.Id, "probe force delist", out error);
            AssetQuote afterDelist = Find(ExchangeStore.BuildSnapshot(), target.Id);
            Console.WriteLine("  delist: ok=" + delisted.ToString() + " err=" + (error ?? string.Empty)
                + " state=" + afterDelist.RiskStateName
                + " remaining=" + afterDelist.RiskDelistingDaysRemaining
                + " limit=" + afterDelist.PriceLimitPercent.ToString("0.##") + "%"
                + " blocksOpen=" + afterDelist.RiskBlocksOpening.ToString());

            OrderRequest open = new OrderRequest();
            open.AssetId = target.Id;
            open.Side = OrderSide.Long;
            open.Quantity = 1;
            open.Leverage = 1d;
            double walletDelta;
            bool opened = ExchangeStore.PlaceOrder(open, 20d, out walletDelta, out error);
            Console.WriteLine("  open during delisting: ok=" + opened.ToString() + " err=" + (error ?? string.Empty));

            for (int extra = 1; extra <= RiskWarningThresholds.DelistingPeriodDays + 1; extra++)
            {
                int day = days + 1 + extra;
                for (int t = 0; t < ticksPerDay; t++)
                {
                    ExchangeStore.ApplyCityTick(BuildMetrics(day * ticksPerDay + t, day));
                }

                AssetQuote step = Find(ExchangeStore.BuildSnapshot(), target.Id);
                if (step == null)
                {
                    continue;
                }

                if (extra <= 3 || step.RiskDelistingDaysRemaining == 0)
                {
                    Console.WriteLine("    day+" + extra.ToString() + " state=" + step.RiskStateName
                        + " idx=" + step.RiskDelistingDayIndex
                        + " remaining=" + step.RiskDelistingDaysRemaining
                        + " limit=" + step.PriceLimitPercent.ToString("0.##") + "%"
                        + " delisted=" + step.Delisted.ToString());
                }
            }

            Console.WriteLine("  risk actions logged=" + ExchangeStore.RiskActionLog().Count.ToString());
        }

        private static void ReportAsset(string assetId, string symbol)
        {
            // 日线只在**选中标的**上输出（快照体积考虑），因此逐个选中再读。
            ExchangeStore.SetSelectedAsset(assetId);
            ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
            AssetQuote quote = Find(snapshot, assetId);
            if (quote == null)
            {
                Console.WriteLine("  " + symbol + ": asset not found (" + assetId + ")");
                return;
            }

            List<double> closes = Series(quote.DailyCandles, 3);
            List<double> volumes = Series(quote.DailyCandles, 4);

            RiskRuleInput input = new RiskRuleInput();
            input.AssetId = assetId;
            input.Symbol = symbol;
            input.Price = quote.Price;
            input.Shares = quote.Shares;
            input.MarketCap = quote.MarketCap;
            input.FloatMarketCap = quote.CitizenHoldingValue;
            input.DailyCloses = closes;
            input.DailyVolumes = volumes;

            int parStreak;
            double lastClose;
            bool par = RiskWarningRules.IsParValueDelisting(input, out parStreak, out lastClose);
            int capStreak;
            double lastCap;
            bool cap = RiskWarningRules.IsMarketCapDelisting(input, out capStreak, out lastCap);
            int volStreak;
            double lastVol;
            bool vol = RiskWarningRules.IsVolumeDelisting(input, out volStreak, out lastVol);

            bool dd20Done;
            double dd20 = RiskWarningRules.WindowReturn(closes, RiskWarningThresholds.StDrawdownDays, out dd20Done);
            bool dd30Done;
            double dd30 = RiskWarningRules.WindowReturn(closes, RiskWarningThresholds.StarStDrawdownDays, out dd30Done);

            Console.WriteLine(string.Format(
                Inv,
                "  {0,-8} px={1,10:0.###} shares={2,12:0} mcap={3,13:0} float={4,13:0} days={5,3} "
                + "close[min={6:0.###},max={7:0.###}] dailyVol[min={8:0},max={9:0}] "
                + "par={10}/{11}{12} cap={13}/{14}{15} vol={16}/{17}{18} dd20={19:0.##}% dd30={20:0.##}%",
                symbol,
                quote.Price,
                quote.Shares,
                quote.MarketCap,
                quote.CitizenHoldingValue,
                closes.Count,
                Min(closes),
                Max(closes),
                Min(volumes),
                Max(volumes),
                parStreak,
                RiskWarningThresholds.ParValueDays,
                par ? " HIT" : string.Empty,
                capStreak,
                RiskWarningThresholds.MarketCapDays,
                cap ? " HIT" : string.Empty,
                volStreak,
                RiskWarningThresholds.VolumeDays,
                vol ? " HIT" : string.Empty,
                dd20 * 100d,
                dd30 * 100d));
        }

        private static AssetQuote Find(ExchangeSnapshot snapshot, string assetId)
        {
            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                if (string.Equals(snapshot.Assets[i].Id, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return snapshot.Assets[i];
                }
            }

            return null;
        }

        private static List<double> Series(List<double> flat, int index)
        {
            List<double> result = new List<double>();
            if (flat == null)
            {
                return result;
            }

            for (int i = 0; i + 4 < flat.Count; i += 5)
            {
                result.Add(flat[i + index]);
            }

            return result;
        }

        private static double Min(List<double> values)
        {
            if (values == null || values.Count == 0)
            {
                return 0d;
            }

            double min = values[0];
            for (int i = 1; i < values.Count; i++)
            {
                if (values[i] < min)
                {
                    min = values[i];
                }
            }

            return min;
        }

        private static double Max(List<double> values)
        {
            if (values == null || values.Count == 0)
            {
                return 0d;
            }

            double max = values[0];
            for (int i = 1; i < values.Count; i++)
            {
                if (values[i] > max)
                {
                    max = values[i];
                }
            }

            return max;
        }

        private static double Median(List<double> values)
        {
            if (values == null || values.Count == 0)
            {
                return 0d;
            }

            List<double> copy = new List<double>(values);
            copy.Sort();
            return copy[copy.Count / 2];
        }

        private static CityMetrics BuildMetrics(int tick, int day)
        {
            return BuildMetrics(tick, day, 0.75d);
        }

        private static CityMetrics BuildMetrics(int tick, int day, double liquidity)
        {
            CityMetrics metrics = new CityMetrics();
            metrics.TickIndex = tick;
            metrics.DayIndex = day;
            metrics.Population = 25000L;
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
            metrics.Liquidity = liquidity;
            metrics.BudgetMonthlyIncome = 90000d;
            metrics.BudgetMonthlyExpense = 85000d;
            metrics.DaysPerMonth = 1d;
            metrics.DaysPerYear = 12d;
            return metrics;
        }
    }
}
