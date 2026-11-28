using System;

namespace FinanceExchange.Domain
{
    /// <summary>贷款审批模式（契约 §二十三 v3.11）。**独立于**拍卖的「需批准」开关。</summary>
    public static class LoanApprovalMode
    {
        /// <summary>自动审批：引擎直接放贷，历史记为 AutoApproved。</summary>
        public const int Auto = 0;

        /// <summary>玩家审批：申请进入待审队列，等玩家批准/驳回。</summary>
        public const int Manual = 1;

        /// <summary>
        /// **产品默认值 = 玩家审批**（玩家实测回归修复）。
        ///
        /// 事故：默认是 <see cref="Auto"/> ⇒ 引擎**直接放贷**、根本不产生"申请单"，
        /// 于是市银行的「市民申请贷款」区域永远是空的（玩家反馈"没有市民申请贷款"）。
        /// 更糟的是面板切换只写了内存态、没 <c>ApplyAndSave()</c> ⇒ 重进游戏又回到 Auto，
        /// 玩家曾经看到过的申请单也消失了。
        ///
        /// 因此把"默认要能看到申请单"固化成**一个常量**：设置层
        /// （<c>Setting.LoanApprovalMode</c> 的初始值与 <c>SetDefaults</c>）必须引用它，
        /// 引擎侧的 <see cref="Normalize"/> 之外的默认值也以它为准，避免默认值再次漂移 ✗。
        /// </summary>
        public const int ProductDefault = Manual;

        public static int Normalize(int mode)
        {
            return mode == Manual ? Manual : Auto;
        }
    }

    /// <summary>贷款审批结果码。</summary>
    public static class LoanApprovalStatus
    {
        public const string Ok = "ok";
        public const string Disabled = "disabled";
        public const string NonePending = "nonePending";
        public const string NotFound = "notFound";
        public const string AlreadyResolved = "alreadyResolved";
    }

    /// <summary>审批历史里的三种决定（写进快照，界面直接用字符串比较）。</summary>
    public static class LoanDecision
    {
        public const string AutoApproved = "AutoApproved";
        public const string PlayerApproved = "PlayerApproved";
        public const string PlayerRejected = "PlayerRejected";
    }

    /// <summary>一条待审的贷款申请（契约 §二十三 v3.11）。</summary>
    [Serializable]
    public sealed class CitizenLoanApplication
    {
        /// <summary>申请标识（批准/驳回时回传）。</summary>
        public string ApplicationId;

        /// <summary>合成姓名（同存档稳定）。</summary>
        public string BorrowerName;

        /// <summary>申请金额（本金）。</summary>
        public double Amount;

        /// <summary>期限（游戏日）。</summary>
        public int TermDays;

        /// <summary>利率（% 年化）。</summary>
        public double RatePercent;

        /// <summary>申请日（游戏日）。</summary>
        public int Day;

        public CitizenLoanApplication()
        {
            ApplicationId = string.Empty;
            BorrowerName = string.Empty;
        }
    }

    /// <summary>一条审批历史（契约 §二十三 v3.11）。</summary>
    [Serializable]
    public sealed class CitizenLoanDecisionRecord
    {
        /// <summary>决定发生的游戏日。</summary>
        public int Day;

        /// <summary>市民合成名。</summary>
        public string BorrowerName;

        /// <summary>金额。</summary>
        public double Amount;

        /// <summary>决定（见 <see cref="LoanDecision"/>）。</summary>
        public string Decision;

        /// <summary>原因（驳回时写明；自动/批准为空）。</summary>
        public string Reason;

        public CitizenLoanDecisionRecord()
        {
            BorrowerName = string.Empty;
            Decision = string.Empty;
            Reason = string.Empty;
        }
    }
}
