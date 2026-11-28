using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 一次**政策变更**的记录（玩法建议书第一批 ②）。
    ///
    /// 事故：玩家在监管页把涨跌停从 20% 调到 10%、把印花税从 0.05% 调到 0.1% 之后，
    /// 界面只会在**当下**跳一下数字，没有任何地方告诉他"改了之后市场到底怎么了"。
    /// 于是所有政策调整都是**盲调**：调完不知道有没有用、下次该往哪边调。
    /// 这里只记"哪天、改了哪项、改成多少"，统计在 <see cref="PolicyImpactRules"/> 里现算。
    /// </summary>
    public sealed class PolicyImpactRecord
    {
        /// <summary>政策键（稳定标识，界面按它分组，如 <c>priceLimit</c>）。</summary>
        public string Key = string.Empty;

        /// <summary>给人看的名字（如「涨跌停幅度」）。</summary>
        public string Label = string.Empty;

        /// <summary>变更后的值，已经格式化好（如「10%」），界面直接用。</summary>
        public string ValueText = string.Empty;

        /// <summary>生效日（游戏日索引，见 <see cref="MarketEngine.DayIndex"/>）。</summary>
        public int DayIndex;
    }

    /// <summary>
    /// 一项政策的**前后对比**结果（生效前 <see cref="PolicyImpactRules.kWindowDays"/> 个完成日
    /// vs 生效后同样天数）。
    ///
    /// 全部字段都是"已经算好、界面直接显示"的形态 —— 界面不参与任何统计，
    /// 这样同一套数字在快照、公告、测试里是同一个来源。
    /// </summary>
    public sealed class PolicyImpactRow
    {
        public string Key = string.Empty;
        public string Label = string.Empty;
        public string ValueText = string.Empty;
        public int DayIndex;

        /// <summary>生效前实际取到的完成日数（&lt; 窗口说明历史不够，界面应显示「—」而不是骗人的 0）。</summary>
        public int DaysBefore;

        /// <summary>生效后实际取到的完成日数。</summary>
        public int DaysAfter;

        /// <summary>生效前日均成交量（股）。</summary>
        public double VolumeBefore;

        /// <summary>生效后日均成交量（股）。</summary>
        public double VolumeAfter;

        /// <summary>生效前日收益波动（百分比，标准差）。</summary>
        public double VolatilityBefore;

        /// <summary>生效后日收益波动（百分比，标准差）。</summary>
        public double VolatilityAfter;

        /// <summary>成交量变化（%，正=放量）。</summary>
        public double VolumeChangePercent;

        /// <summary>波动变化（%，正=更颠）。</summary>
        public double VolatilityChangePercent;

        /// <summary>两侧都够 ≥ <see cref="PolicyImpactRules.kMinDaysForVerdict"/> 天时才给出结论。</summary>
        public bool HasVerdict;
    }

    /// <summary>
    /// 政策评估的**纯计算**（无存档、无 IO、无锁）。
    ///
    /// 口径（写死在这里，界面与测试共用）：
    /// · 窗口 = 生效日**前** <see cref="kWindowDays"/> 个**已完成**游戏日 vs 生效日**起**同样天数；
    /// · 成交量取**全市场日成交量之和**的日均值（不是单只标的，避免个股噪音冒充政策效果）；
    /// · 波动取**大盘指数日收益率**的标准差（%），比"最高最低差"更抗单点异常；
    /// · 任一侧可用天数 &lt; <see cref="kMinDaysForVerdict"/> ⇒ <see cref="PolicyImpactRow.HasVerdict"/> = false
    ///   （不许用 1 天数据编出"政策有效"的结论）。
    /// </summary>
    public static class PolicyImpactRules
    {
        /// <summary>对比窗口（游戏日）。20 天 ≈ 一个月的交易日，够平滑又不会把政策前的旧环境混进来。</summary>
        public const int kWindowDays = 20;

        /// <summary>少于这么多天就不给结论（避免"1 天数据也算出变化"）。</summary>
        public const int kMinDaysForVerdict = 3;

        /// <summary>最多保留几条政策记录（越新越靠前），防止长存档无限增长。</summary>
        public const int kMaxRecords = 12;

        /// <summary>
        /// 计算一项政策的对比行。
        ///
        /// 两条序列各自带**首元素对应的游戏日**（<paramref name="volumesFirstDayIndex"/> /
        /// <paramref name="closesFirstDayIndex"/>），因为它们的长度天然不同：
        /// 成交量来自各标的的日线蜡烛（最多 120 根），指数收盘来自指数历史（最多 90 日）。
        /// 末元素都对应 <paramref name="lastCompletedDayIndex"/>（= 今天之前最后一个完成的游戏日）。
        /// 传 null 或长度不足都安全（缺的一侧记 0 天、<c>HasVerdict=false</c>）。
        /// </summary>
        public static PolicyImpactRow Build(
            PolicyImpactRecord record,
            IList<double> marketVolumes,
            int volumesFirstDayIndex,
            IList<double> indexCloses,
            int closesFirstDayIndex,
            int lastCompletedDayIndex,
            int windowDays)
        {
            PolicyImpactRow row = new PolicyImpactRow();
            if (record != null)
            {
                row.Key = record.Key ?? string.Empty;
                row.Label = record.Label ?? string.Empty;
                row.ValueText = record.ValueText ?? string.Empty;
                row.DayIndex = record.DayIndex;
            }

            int window = windowDays > 0 ? windowDays : kWindowDays;

            // 生效前的窗口：[DayIndex - window, DayIndex - 1]
            int beforeFrom = row.DayIndex - window;
            int beforeTo = row.DayIndex - 1;
            // 生效后的窗口：[DayIndex, DayIndex + window - 1]，但只能取到已完成的日
            int afterFrom = row.DayIndex;
            int afterTo = row.DayIndex + window - 1;
            if (afterTo > lastCompletedDayIndex)
            {
                afterTo = lastCompletedDayIndex;
            }

            int volBefore = 0;
            int volAfter = 0;
            row.VolumeBefore = WindowAverage(
                marketVolumes, volumesFirstDayIndex, lastCompletedDayIndex, beforeFrom, beforeTo, out volBefore);
            row.VolumeAfter = WindowAverage(
                marketVolumes, volumesFirstDayIndex, lastCompletedDayIndex, afterFrom, afterTo, out volAfter);

            int idxBefore = 0;
            int idxAfter = 0;
            row.VolatilityBefore = WindowVolatility(
                indexCloses, closesFirstDayIndex, lastCompletedDayIndex, beforeFrom, beforeTo, out idxBefore);
            row.VolatilityAfter = WindowVolatility(
                indexCloses, closesFirstDayIndex, lastCompletedDayIndex, afterFrom, afterTo, out idxAfter);

            // 两侧天数取较保守的一侧：成交量与波动必须来自"同一段可用数据"才能相减。
            row.DaysBefore = Math.Min(volBefore, idxBefore);
            row.DaysAfter = Math.Min(volAfter, idxAfter);

            row.VolumeChangePercent = ChangePercent(row.VolumeBefore, row.VolumeAfter);
            row.VolatilityChangePercent = ChangePercent(row.VolatilityBefore, row.VolatilityAfter);
            row.HasVerdict = row.DaysBefore >= kMinDaysForVerdict && row.DaysAfter >= kMinDaysForVerdict;
            return row;
        }

        /// <summary>
        /// 窗口内日均值；同时回报**实际用到的天数**（0 = 这段数据没有）。
        /// 只有落在 [firstDayIndex, lastCompletedDayIndex] 之内的日才算数。
        /// </summary>
        public static double WindowAverage(
            IList<double> series,
            int firstDayIndex,
            int lastCompletedDayIndex,
            int fromDayIndex,
            int toDayIndex,
            out int usedDays)
        {
            usedDays = 0;
            if (series == null || series.Count == 0)
            {
                return 0d;
            }

            int from = Math.Max(fromDayIndex, firstDayIndex);
            int to = Math.Min(toDayIndex, lastCompletedDayIndex);
            if (to < from)
            {
                return 0d;
            }

            double sum = 0d;
            for (int day = from; day <= to; day++)
            {
                int index = day - firstDayIndex;
                if (index < 0 || index >= series.Count)
                {
                    continue;
                }

                double value = series[index];
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    continue;
                }

                sum += value;
                usedDays += 1;
            }

            if (usedDays <= 0)
            {
                return 0d;
            }

            return sum / usedDays;
        }

        /// <summary>
        /// 窗口内**日收益率标准差**（%）。需要至少 2 个收盘价（= 1 个收益率）才有值；
        /// 返回值同时给出用到的**收盘价个数**（0/1 = 数据不够）。
        /// </summary>
        public static double WindowVolatility(
            IList<double> closes,
            int firstDayIndex,
            int lastCompletedDayIndex,
            int fromDayIndex,
            int toDayIndex,
            out int usedDays)
        {
            usedDays = 0;
            if (closes == null || closes.Count == 0)
            {
                return 0d;
            }

            int from = Math.Max(fromDayIndex, firstDayIndex);
            int to = Math.Min(toDayIndex, lastCompletedDayIndex);
            if (to < from)
            {
                return 0d;
            }

            // 先把窗口内的收盘价捞出来（跳过坏值），再算相邻收益率。
            List<double> window = new List<double>();
            for (int day = from; day <= to; day++)
            {
                int index = day - firstDayIndex;
                if (index < 0 || index >= closes.Count)
                {
                    continue;
                }

                double close = closes[index];
                if (double.IsNaN(close) || double.IsInfinity(close) || close <= 0d)
                {
                    continue;
                }

                window.Add(close);
            }

            usedDays = window.Count;
            if (window.Count < 3)
            {
                // 少于 2 个收益率的标准差没有统计意义（那是"噪音"，不是波动）。
                return 0d;
            }

            double sum = 0d;
            double sumSquares = 0d;
            int returns = 0;
            for (int i = 1; i < window.Count; i++)
            {
                double ret = (window[i] / window[i - 1] - 1d) * 100d;
                if (double.IsNaN(ret) || double.IsInfinity(ret))
                {
                    continue;
                }

                sum += ret;
                sumSquares += ret * ret;
                returns += 1;
            }

            if (returns < 2)
            {
                return 0d;
            }

            double mean = sum / returns;
            double variance = (sumSquares / returns) - (mean * mean);
            if (variance < 0d)
            {
                variance = 0d;
            }

            return Math.Sqrt(variance);
        }

        /// <summary>变化百分比；分母 &lt;= 0 时返回 0（没有基线就不编结论）。</summary>
        public static double ChangePercent(double before, double after)
        {
            if (double.IsNaN(before) || double.IsNaN(after) || before <= 0d)
            {
                return 0d;
            }

            double percent = (after - before) / before * 100d;
            return double.IsNaN(percent) || double.IsInfinity(percent) ? 0d : percent;
        }
    }
}