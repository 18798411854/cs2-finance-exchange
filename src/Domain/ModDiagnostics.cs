using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 领域层的诊断日志出口。领域层不依赖 Unity 与游戏程序集，
    /// 因此由游戏层在启动时把日志实现挂到 <see cref="Sink"/> 上。
    ///
    /// 验证用：前若干个游戏日会把采集到的城市指标原样写进模组日志，
    /// 便于确认 CS2 侧各统计项的实际量纲是否与行情模型匹配。
    /// </summary>
    public static class ModDiagnostics
    {
        /// <summary>日志实现。未挂接时所有诊断输出被静默丢弃。</summary>
        public static Action<string> Sink;

        private const int kMetricLogDays = 20;
        private static int s_MetricLogsRemaining = kMetricLogDays;

        /// <summary>
        /// 单拍允许写出的诊断行数上限。
        ///
        /// 为什么要有它（2026-11-14 玩家报「间歇性卡顿」）：逐标的诊断（事件冲击 / Event shock detail）
        /// 在**全市场事件**下会一次打出 2 × 标的本数 行 —— 实测 19 标的 55 行/秒；159 标的的存档一次 300+ 行。
        /// 每行都是一次同步文件写入，集中在一拍里就是几十毫秒主线程停顿，表现为"时不时卡一下"。
        /// 这里给每拍硬预算，超出的折叠成一行汇总（不静默吞掉，也不刷屏）。
        /// </summary>
        public const int kMaxLinesPerTick = 16;

        private static int s_LinesThisTick;
        private static int s_SuppressedThisTick;
        private static long s_SuppressedTotal;

        /// <summary>本轮（一拍）已写出的行数。</summary>
        public static int LinesThisTick
        {
            get { return s_LinesThisTick; }
        }

        /// <summary>上一拍被折叠掉的行数。</summary>
        public static int SuppressedLastTick
        {
            get { return s_SuppressedThisTick; }
        }

        /// <summary>历史累计被折叠的行数。</summary>
        public static long SuppressedTotal
        {
            get { return s_SuppressedTotal; }
        }

        /// <summary>
        /// 每拍开头调用一次：先把上一拍折叠掉的行数补一条汇总，再重置预算。
        /// **必须**在每拍最开始调用，否则预算会跨拍累积、把正常日志也压掉。
        /// </summary>
        public static void BeginTick()
        {
            if (s_SuppressedThisTick > 0)
            {
                Action<string> sink = Sink;
                if (sink != null)
                {
                    sink("诊断折叠：上一拍有 " + s_SuppressedThisTick
                        + " 行逐标的明细未写出（每拍上限 " + kMaxLinesPerTick
                        + " 行，累计折叠 " + s_SuppressedTotal + " 行）");
                }
            }

            s_SuppressedThisTick = 0;
            s_LinesThisTick = 0;
        }

        /// <summary>普通诊断：受每拍预算限制；超预算静默折叠并计数，由下一次 BeginTick 汇总。</summary>
        public static void Info(string message)
        {
            Action<string> sink = Sink;
            if (sink == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            if (s_LinesThisTick >= kMaxLinesPerTick)
            {
                s_SuppressedThisTick += 1;
                s_SuppressedTotal += 1;
                return;
            }

            s_LinesThisTick += 1;
            sink(message);
        }

        /// <summary>
        /// **不受预算限制**：状态变更、错误、一次性开关记录必须留下。
        /// 每拍都会调用的地方一律用 <see cref="Info"/>。
        /// </summary>
        public static void InfoAlways(string message)
        {
            Action<string> sink = Sink;
            if (sink == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            s_LinesThisTick += 1;
            sink(message);
        }

        public static void Reset()
        {
            s_MetricLogsRemaining = kMetricLogDays;
            s_FiscalLogsRemaining = kFiscalLogDays;
        }

        /// <summary>记录一天的城市指标原值，用于核对量纲。</summary>
        public static void LogMetrics(CityMetrics metrics)
        {
            if (metrics == null || s_MetricLogsRemaining <= 0)
            {
                return;
            }

            s_MetricLogsRemaining -= 1;
            // 单位/来源如实标注（契约 §十二 v1.6 的口径审计）：
            //  - healthLevelRaw：CS2 的 HealthLevel 统计项，**刻度未公开**（实测 4 万量级），
            //    不能当"健康等级 0..1"读；因子评分已改为变化率口径（见 MarketEngine）。
            //  - trucksCargo：StatisticType.CargoCountTruck 是**卡车货运吞吐量**（累计货运单位），
            //    不是卡车数量；车辆数看 cars。
            Info(string.Format(
                "CityMetrics day={0} pop={1} offices={2} "
                + "airPax={3} cruisePax={4} crimeRate={5} healthLevelRaw={6} cars={7} "
                + "trucksCargo={8}(throughput) deathcare={9}",
                metrics.DayIndex,
                metrics.Population,
                metrics.OfficeBuildingCount,
                metrics.AirPassengers,
                metrics.CruisePassengers,
                metrics.CrimeRate,
                metrics.HealthLevel,
                metrics.PersonalCarCount,
                metrics.CargoTruckCount,
                metrics.DeathcareBuildingCount));

            Info(string.Format(
                "CityEconomy householdWealth={0} rawTrade={1} cargoTotal={2} effectiveTrade={3} tourists={4} "
                + "statIncome={5} statExpense={6} treasury={7} "
                + "commercialTaxable={8} industrialTaxable={9} officeTaxable={10}",
                metrics.HouseholdWealth,
                metrics.RawTrade,
                metrics.CargoTotal,
                metrics.Trade,
                metrics.TouristCount,
                metrics.Income,
                metrics.Expense,
                metrics.Treasury,
                metrics.CommercialTaxableIncome,
                metrics.IndustrialTaxableIncome,
                metrics.OfficeTaxableIncome));

            Info(string.Format(
                "CityBudget daysPerYear={0} daysPerMonth={1} monthlyIncome={2} monthlyExpense={3} monthlyOfficeTax={4}",
                metrics.DaysPerYear,
                metrics.DaysPerMonth,
                metrics.BudgetMonthlyIncome,
                metrics.BudgetMonthlyExpense,
                metrics.OfficeTaxIncome));
        }

        /// <summary>记录每日税率加成结算结果，用于核对金额量级。</summary>
        public static void LogTaxBonus(int level, double percent, double officeIncome, double bonus)
        {
            Info(string.Format(
                "TaxBonus level={0} bonus={1}% dailyOfficeTax={2} dailyPayout={3}",
                level,
                percent,
                officeIncome,
                bonus));
        }

        private const int kFiscalLogDays = 20;
        private static int s_FiscalLogsRemaining = kFiscalLogDays;

        /// <summary>记录财政状况因子的取值，用于确认它没有被恒定顶到上限。</summary>
        public static void LogFiscal(double score, CityMetrics metrics)
        {
            if (metrics == null || s_FiscalLogsRemaining <= 0)
            {
                return;
            }

            s_FiscalLogsRemaining -= 1;
            Info(string.Format(
                "FiscalBalance score={0} budgetIncome={1} budgetExpense={2} statIncome={3} statExpense={4}",
                score,
                metrics.BudgetMonthlyIncome,
                metrics.BudgetMonthlyExpense,
                metrics.Income,
                metrics.Expense));
        }

        /// <summary>记录交易手续费的收取情况。</summary>
        public static void LogTradeFee(string symbol, string phase, double notional, double fee)
        {
            Info(string.Format(
                "TradeFee {0} {1} notional={2} fee={3}",
                symbol,
                phase,
                notional,
                fee));
        }
    }
}
