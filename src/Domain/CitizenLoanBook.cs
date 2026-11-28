using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 单笔个人贷款（契约 §二十三 v3.5）。
    ///
    /// 聚合模型仍然是权威口径；这里只是**有界规模**（最多 50 笔）的"展示用明细"，
    /// 用于界面的「个人贷款信息目录」。**Σ outstandingPrincipal 必须等于聚合的
    /// `PrincipalOutstanding`**（±0.01）—— 守恒是硬约束。
    /// </summary>
    [Serializable]
    public sealed class CitizenLoanEntry
    {
        /// <summary>合成姓名（同存档稳定）。</summary>
        public string BorrowerName;

        /// <summary>借款额（本金）。</summary>
        public double Amount;

        /// <summary>借款日（游戏日）。</summary>
        public int Day;

        /// <summary>期限（游戏日）。</summary>
        public int TermDays;

        /// <summary>利率（% 年化）。</summary>
        public double RatePercent;

        /// <summary>已还期数。</summary>
        public int PaidInstallments;

        /// <summary>总期数。</summary>
        public int InstallmentTotal;

        /// <summary>未偿本金。</summary>
        public double OutstandingPrincipal;

        /// <summary>应收利息。</summary>
        public double InterestReceivable;

        /// <summary>逾期天数。</summary>
        public int OverdueDays;

        public CitizenLoanEntry()
        {
            BorrowerName = string.Empty;
        }

        /// <summary>最早到期日（用于"超出上限时按最早到期淘汰"）。</summary>
        public int MaturityDay
        {
            get { return Day + Math.Max(1, TermDays); }
        }
    }
}
