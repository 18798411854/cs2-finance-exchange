using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>交割日设置（契约 §十五 v2.0）。</summary>
    [Serializable]
    public sealed class SettlementSettings
    {
        /// <summary>总开关（**默认开**：交割是市场制度的一部分，缺省就应当有）。</summary>
        public bool Enabled = true;

        /// <summary>
        /// 强制结算阈值（**持仓名义市值**，默认 1,000,000）。
        ///
        /// ⚠️ 口径：玩家口语里的「资金 &gt; 100 万」在本模组里实现为
        /// **该标的的市民侧持仓名义市值 &gt; 阈值**（`CitizenHoldingQuantity × Price`），
        /// 因为市民侧只有"持仓"这一种可结算的资产敞口，没有独立可读的"现金"余额。
        /// </summary>
        public double Threshold = 1000000d;

        /// <summary>周期（游戏日，默认 30）——每 30 游戏日一个交割日。</summary>
        public int PeriodDays = 30;

        /// <summary>
        /// 结算方式：**true = 整仓**（超过阈值即把该标的的市民侧持仓全部结算，默认）；
        /// false = 只结算**超出阈值的部分**。
        /// 默认整仓的口径理由：与"交割/结算"的语义一致（到期了结，而不是部分减仓），
        /// 且更容易被玩家预期；需要温和处理时切到"仅超额"。
        /// </summary>
        public bool WholePosition = true;

        public void Normalize()
        {
            if (Threshold < 0d || double.IsNaN(Threshold))
            {
                Threshold = 1000000d;
            }

            if (PeriodDays < 1)
            {
                PeriodDays = 1;
            }

            if (PeriodDays > 365)
            {
                PeriodDays = 365;
            }
        }
    }

    /// <summary>一条交割记录（进存档 + 进快照，供公示类界面展示）。</summary>
    [Serializable]
    public sealed class SettlementRecord
    {
        /// <summary>交割发生的游戏日。</summary>
        public int DayIndex;

        /// <summary>被强制结算的标的数。</summary>
        public int AssetCount;

        /// <summary>被结算的总名义金额（正数）。</summary>
        public double TotalNotional;

        /// <summary>对市场的净影响（%，负值表示净卖出压力把价格压低）。</summary>
        public double NetImpactPercent;

        /// <summary>玩家持仓是否受影响（恒为 false —— 玩家豁免）。</summary>
        public bool PlayerAffected;
    }

    /// <summary>等待分批结算的一项（进存档，保证交割**不会**因为跨 tick/读档而丢失）。</summary>
    [Serializable]
    public sealed class SettlementPendingItem
    {
        public string AssetId;

        /// <summary>待结算的名义金额（正数 = 卖出压力）。</summary>
        public double Notional;

        public SettlementPendingItem()
        {
            AssetId = string.Empty;
        }
    }

    /// <summary>
    /// **交割日（结算日）规则**（契约 §十五 v2.0）：纯函数，只管"哪天交割 / 该不该结算 / 结算多少"。
    ///
    /// 与既有机制的关系（**明确口径**）：
    /// * **休市冻结 / 熔断**：交割**顺延**到下一个可交易 tick 执行（冻结期间价格不可动，
    ///   强行施加冲击等于无效操作）—— 队列保留，不丢失；
    /// * **停牌**：停牌标的**跳过本次**，保留在队列里，复牌后再结算；
    /// * **涨跌停**：交割冲击与玩家下单走**同一条**路径，因此同样被涨跌停夹取；
    /// * **估值上界（棘轮）**：同样生效，交割不会把价格顶穿上界；
    /// * **爆仓强平**：**爆仓优先**（先处理保证金强平，再做交割）；交割**只作用于市民侧持仓**，
    ///   玩家仓位永不参与 ⇒ 玩家豁免。
    /// </summary>
    public static class SettlementRules
    {
        /// <summary>每个 tick 最多结算多少个标的（**分批**，避免一次性卡 tick）。</summary>
        public const int kMaxBatchPerTick = 3;

        /// <summary>保留最近多少条交割记录（进存档与快照）。</summary>
        public const int kMaxRecords = 12;

        /// <summary>今天是否是交割日（每 <paramref name="periodDays"/> 天一次；同一天不重复触发）。</summary>
        public static bool IsSettlementDay(int dayIndex, int periodDays, int lastSettlementDay)
        {
            if (dayIndex <= 0)
            {
                return false;
            }

            if (periodDays < 1)
            {
                periodDays = 1;
            }

            if (lastSettlementDay == dayIndex)
            {
                return false;
            }

            return dayIndex % periodDays == 0;
        }

        /// <summary>距下一个交割日还有几天（1..period；今天就是交割日时返回 period）。</summary>
        public static int DaysUntilNext(int dayIndex, int periodDays)
        {
            if (periodDays < 1)
            {
                periodDays = 1;
            }

            if (dayIndex < 0)
            {
                dayIndex = 0;
            }

            int remainder = dayIndex % periodDays;
            return periodDays - remainder;
        }

        /// <summary>该持仓名义市值是否**超过**阈值（严格大于；恰好等于阈值**不**结算）。</summary>
        public static bool ShouldSettle(double holdingNotional, double threshold)
        {
            if (double.IsNaN(holdingNotional) || holdingNotional <= 0d)
            {
                return false;
            }

            if (double.IsNaN(threshold) || threshold < 0d)
            {
                return false;
            }

            return holdingNotional > threshold;
        }

        /// <summary>
        /// 该结算多少名义金额：
        /// * **整仓**（<paramref name="wholePosition"/> = true）⇒ 全部持仓名义市值；
        /// * **仅超额** ⇒ `持仓 − 阈值`（恒非负）。
        /// </summary>
        public static double SettleNotional(double holdingNotional, double threshold, bool wholePosition)
        {
            if (!ShouldSettle(holdingNotional, threshold))
            {
                return 0d;
            }

            if (wholePosition)
            {
                return holdingNotional;
            }

            double excess = holdingNotional - threshold;
            return excess > 0d ? excess : 0d;
        }
    }
}
