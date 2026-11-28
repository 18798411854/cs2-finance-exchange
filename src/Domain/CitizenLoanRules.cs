using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>市民贷款与违约拍卖的结果码（契约 §二十三 v3.0）。</summary>
    public static class CitizenLoanStatus
    {
        public const string Ok = "ok";
        public const string Disabled = "disabled";
        public const string NonePending = "nonePending";
        public const string NotApprovalMode = "notApprovalMode";
        public const string AlreadyAuctioned = "alreadyAuctioned";
        public const string InsufficientHoldings = "insufficientHoldings";
        public const string InvalidAmount = "invalidAmount";
    }

    /// <summary>市民贷款设置（契约 §二十三 v3.0）。玩家可调利率/期限/违约金率/宽限期/批准模式。</summary>
    [Serializable]
    public sealed class CitizenLoanSettings
    {
        /// <summary>总开关（默认开）。</summary>
        public bool Enabled = true;

        /// <summary>年化贷款利率（%，默认 8；范围 0–50）。**利息归玩家** ✓</summary>
        public double InterestPercent = 8d;

        /// <summary>贷款期限（游戏日，默认 90；范围 7–720）。</summary>
        public int TermDays = 90;

        /// <summary>违约金率（占本金 %，默认 5；范围 0–100）。</summary>
        public double PenaltyPercent = 5d;

        /// <summary>宽限期（游戏日，默认 15；范围 0–180）。宽限期内**不得拍卖** ✓</summary>
        public int GraceDays = 30;

        /// <summary>
        /// **拍卖需玩家批准**（默认 **false** = 自动处置）。
        /// true ⇒ 到期宽限后进**待处置队列**，只有玩家点按钮才拍卖 ✓（独立按钮 = 唯一入口）
        /// </summary>
        public bool RequireApproval = false;

        /// <summary>放贷规模：按参与度/财富派生的**聚合**本金上限系数（默认 0.05）。</summary>
        public double LendingFactor = 0.05d;

        /// <summary>
        /// **逾期强制核销阈值**（游戏日，默认 90；范围 0–365）——方案 A。
        ///
        /// 逾期天数 **≥ 该值** ⇒ 把未清偿本金 + 应收利息 + 应收违约金**一次性核销**进
        /// <see cref="CitizenLoanPortfolio.BadDebt"/>，并把应收三项归零、本轮贷款周期结清
        /// （`DueDay = -1`、`NextIssueDay = 结清日 + 冷却期`）。
        ///
        /// 为什么必须有它：违约拍卖只回收"市民持股"那部分，**未清偿部分按设计仍留在应收里**
        /// （`PrincipalOutstanding &gt; 0`），而"未放贷"的唯一判据是 `DueDay &lt; 0`
        /// ⇒ 这类坏账永远收不回、周期永不结清 ⇒ **该城市再也不会放贷** ✗。
        ///
        /// **0 = 关闭核销**（行为与本轮之前完全一致 ✓）。
        ///
        /// 这是**设置项**而不是存档状态：游戏层每 tick 从 `Setting.LoanWriteOffDays` 推入
        /// （见 <c>ExchangeStore.SetCitizenLoanWriteOffDays</c>），因此不进存档、也不加快照键。
        /// </summary>
        public int WriteOffDays = 90;

        public void Normalize()
        {
            InterestPercent = Clamp(InterestPercent, 0d, 50d);
            PenaltyPercent = Clamp(PenaltyPercent, 0d, 100d);
            LendingFactor = Clamp(LendingFactor, 0d, 1d);
            if (TermDays < 7)
            {
                TermDays = 7;
            }

            if (TermDays > 720)
            {
                TermDays = 720;
            }

            if (GraceDays < 0)
            {
                GraceDays = 0;
            }

            if (GraceDays > 180)
            {
                GraceDays = 180;
            }

            // 逾期核销阈值：0 = 关闭（合法值，不能夹成别的数字），上限 365。
            if (WriteOffDays < 0)
            {
                WriteOffDays = 0;
            }

            if (WriteOffDays > 365)
            {
                WriteOffDays = 365;
            }
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value))
            {
                return min;
            }

            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }

    /// <summary>
    /// **聚合**贷款组合（契约 §二十三 v3.0）：市民是海量实体，**不逐个建对象** ✗。
    /// 只用"借款人数 + 人均金额 + 逾期比例"这类聚合量模拟。
    /// </summary>
    [Serializable]
    public sealed class CitizenLoanPortfolio
    {
        /// <summary>在贷借款人数（聚合）。</summary>
        public int BorrowerCount;

        /// <summary>未偿本金合计。</summary>
        public double PrincipalOutstanding;

        /// <summary>应收利息合计（未收）。</summary>
        public double InterestReceivable;

        /// <summary>应收违约金合计。</summary>
        public double PenaltyReceivable;

        /// <summary>逾期人数（聚合）。</summary>
        public int OverdueCount;

        /// <summary>已回收（本息 + 违约金）。</summary>
        public double Recovered;

        /// <summary>坏账累计（拍卖不足部分，**不凭空补** ✓）。</summary>
        public double BadDebt;

        /// <summary>累计放贷本金（用于算回收率）。</summary>
        public double TotalLent;

        /// <summary>Sum of every claim that went through a disposal (conservation baseline).</summary>
        public double TotalClaimed;

        /// <summary>Interest actually collected from payments so far.</summary>
        public double InterestPaid;

        /// <summary>本金回收率（%，只读口径：`Recovered / TotalLent`）。</summary>
        public double RecoveryRatePercent
        {
            get
            {
                if (TotalLent <= 0.0001d)
                {
                    return 0d;
                }

                double rate = Recovered / TotalLent * 100d;
                return rate < 0d ? 0d : rate;
            }
        }
    }

    /// <summary>待处置的一笔（契约 §二十三 v3.0）。</summary>
    [Serializable]
    public sealed class PendingDisposal
    {
        public string CitizenId;
        /// <summary>欠款本金。</summary>
        public double OwedPrincipal;
        /// <summary>欠款利息。</summary>
        public double OwedInterest;
        /// <summary>违约金。</summary>
        public double OwedPenalty;
        /// <summary>可拍卖的持仓市值（市民持有的股票）。</summary>
        public double AuctionableHoldingsValue;
        /// <summary>逾期天数（含宽限之后）。</summary>
        public int OverdueDays;

        public PendingDisposal()
        {
            CitizenId = string.Empty;
        }

        /// <summary>本息 + 违约金合计。</summary>
        public double TotalOwed
        {
            get { return OwedPrincipal + OwedInterest + OwedPenalty; }
        }
    }

    /// <summary>一次拍卖记录（契约 §二十三 v3.0）。</summary>
    [Serializable]
    public sealed class AuctionRecord
    {
        public int DayIndex;
        public string CitizenId;
        public double Claimed;
        public double Recovered;
        public double WriteOff;

        public AuctionRecord()
        {
            CitizenId = string.Empty;
        }
    }

    /// <summary>
    /// **市民贷款 + 违约拍卖规则**（契约 §二十三 v3.0）：纯函数。
    ///
    /// **守恒**：本金从市银行（玩家一侧）出；拍卖所得**优先**偿还本息 + 违约金，
    /// 不足部分记**坏账**（`BadDebt`）—— **绝不凭空补钱** ✓；利息**归玩家** ✓。
    ///
    /// **逾期边界**：`逾期` 定义为 **当前日 &gt; 到期日**（到期日当天**不算**逾期 ✓）；
    /// **可拍卖** 还要再等 `GraceDays`（宽限期结束**之后**才可拍卖 ✓）。
    /// </summary>
    public static class CitizenLoanRules
    {
        /// <summary>到期日 = 放款日 + 期限。</summary>
        public static int DueDay(int issuedDay, CitizenLoanSettings settings)
        {
            CitizenLoanSettings effective = settings ?? new CitizenLoanSettings();
            effective.Normalize();
            return issuedDay + effective.TermDays;
        }

        /// <summary>是否逾期：**当前日 &gt; 到期日**才逾期（到期日当天不算 ✓）。</summary>
        public static bool IsOverdue(int currentDay, int dueDay)
        {
            return currentDay > dueDay;
        }

        /// <summary>是否已过宽限期（**宽限期结束之后**才可拍卖 ✓）。</summary>
        public static bool IsAuctionable(int currentDay, int dueDay, CitizenLoanSettings settings)
        {
            CitizenLoanSettings effective = settings ?? new CitizenLoanSettings();
            effective.Normalize();
            return currentDay > dueDay + effective.GraceDays;
        }

        /// <summary>
        /// 是否到了"逾期强制核销"的阈值（方案 A）：`逾期天数 = 当前日 − 到期日`，**≥ WriteOffDays** 才核销。
        ///
        /// 口径与 <see cref="IsOverdue"/> / <see cref="IsAuctionable"/> 完全一致（都是"当前日 vs 到期日"）：
        ///   · `WriteOffDays &lt;= 0` ⇒ 核销**关闭**，永远 false（设置 0 = 行为不变 ✓）；
        ///   · `dueDay &lt; 0` ⇒ 还没放贷（未放贷起点），false（幂等的空操作）；
        ///   · 到期日当天不算逾期 ⇒ 阈值取 **`&gt;=`**：逾期满 N 天当天就核销（验收 ②"逾期 &gt;= N 天"）。
        ///
        /// 判定只用**现有状态**（`s_LoanDueDay` 是"本轮放贷的到期日"，聚合口径下天然就是"这一个批次"），
        /// 因此**不存在"无法判断逾期批次属于哪一笔贷款"的数据缺口** ✓。
        /// </summary>
        public static bool IsWriteOffEligible(int currentDay, int dueDay, CitizenLoanSettings settings)
        {
            CitizenLoanSettings effective = settings ?? new CitizenLoanSettings();
            effective.Normalize();
            if (effective.WriteOffDays <= 0)
            {
                return false;
            }

            if (dueDay < 0 || !IsOverdue(currentDay, dueDay))
            {
                return false;
            }

            return currentDay - dueDay >= effective.WriteOffDays;
        }

        /// <summary>利息（单利，按 360 日折算）：`本金 × 年利率 × 天数 / 360`。</summary>
        public static double Interest(double principal, double annualRatePercent, int days)
        {
            if (principal <= 0d || annualRatePercent <= 0d || days <= 0)
            {
                return 0d;
            }

            double interest = principal * (annualRatePercent / 100d) * days / 360d;
            return interest < 0d ? 0d : interest;
        }

        /// <summary>违约金：`本金 × 违约金率%`（逾期后一次性计）。</summary>
        public static double Penalty(double principal, CitizenLoanSettings settings)
        {
            CitizenLoanSettings effective = settings ?? new CitizenLoanSettings();
            effective.Normalize();
            if (principal <= 0d)
            {
                return 0d;
            }

            return principal * (effective.PenaltyPercent / 100d);
        }

        /// <summary>
        /// 拍卖结算：主张金额 = 本息 + 违约金；回收 = `min(可拍卖市值, 主张)`；
        /// 坏账 = 主张 − 回收（≥ 0，**不凭空补** ✓）。
        /// **不超卖**：回收永不超过可拍卖市值 ✓。
        /// </summary>
        public static void SettleAuction(
            double claim, double auctionableValue, out double recovered, out double writeOff)
        {
            double safeClaim = claim > 0d ? claim : 0d;
            double safeValue = auctionableValue > 0d ? auctionableValue : 0d;

            recovered = safeValue < safeClaim ? safeValue : safeClaim;
            writeOff = safeClaim - recovered;
            if (writeOff < 0d)
            {
                writeOff = 0d;
            }
        }

        /// <summary>
        /// 聚合模拟：按"参与度 × 可投资财富 × 放贷系数"派生一个**本轮放贷本金**（确定性，不随机）。
        /// </summary>
        public static double LendingPrincipal(
            double participationRate, double investableWealth, CitizenLoanSettings settings)
        {
            CitizenLoanSettings effective = settings ?? new CitizenLoanSettings();
            effective.Normalize();
            double rate = participationRate < 0d ? 0d : (participationRate > 1d ? 1d : participationRate);
            double wealth = investableWealth > 0d ? investableWealth : 0d;
            double principal = wealth * effective.LendingFactor * rate;
            return principal < 0d ? 0d : principal;
        }

        /// <summary>
        /// 聚合模拟：借款人数（按参与度 × 人口，取整）。
        /// **不逐个市民建对象** ✓。
        /// </summary>
        public static int BorrowerCount(double participationRate, int population)
        {
            double rate = participationRate < 0d ? 0d : (participationRate > 1d ? 1d : participationRate);
            int people = population < 0 ? 0 : population;
            int count = (int)Math.Round(people * rate * 0.01d);
            return count < 0 ? 0 : count;
        }

        /// <summary>组合层面的本金守恒校验：`已回收 ≤ 累计放贷 + 应收`。用于断言。</summary>
        /// <summary>每期天数（契约 §二十三 v3.2：每 30 游戏日一期）。</summary>
        public const int kDaysPerInstallment = 30;

        /// <summary>Retail settlement lag in game days (T+1). Contract 31 v1.0.</summary>
        public const int kSettleLagRetail = 1;

        /// <summary>Large-account settlement lag (T+3), reserved for the three-bucket split.</summary>
        public const int kSettleLagLarge = 3;

        /// <summary>Settlement lag for a wealth tier (0 = retail).</summary>
        public static int CitizenSettleLag(int tier)
        {
            return tier >= 2 ? kSettleLagLarge : kSettleLagRetail;
        }

        /// <summary>期数 = ceil(期限 / 30)，最少 1 期。</summary>
        public static int InstallmentCount(int termDays)
        {
            if (termDays <= 0)
            {
                return 1;
            }

            int count = (termDays + kDaysPerInstallment - 1) / kDaysPerInstallment;
            return count < 1 ? 1 : count;
        }

        /// <summary>先息后本：还款先冲已计未付利息，剩余才减本金；利息未清本金不减。</summary>
        public static void ApplyPayment(double payment, ref double principal, ref double interest)
        {
            double pay = payment > 0d ? payment : 0d;
            double owedInterest = interest > 0d ? interest : 0d;

            double toInterest = pay < owedInterest ? pay : owedInterest;
            interest = owedInterest - toInterest;

            double rest = pay - toInterest;
            if (rest <= 0d)
            {
                return;
            }

            double owedPrincipal = principal > 0d ? principal : 0d;
            double toPrincipal = rest < owedPrincipal ? rest : owedPrincipal;
            principal = owedPrincipal - toPrincipal;
        }

        /// <summary>提前还款违约金 = 未偿本金 x 10%（一次性）。</summary>
        public static double PrepaymentPenalty(double outstandingPrincipal)
        {
            double p = outstandingPrincipal > 0d ? outstandingPrincipal : 0d;
            return p * 0.10d;
        }

        /// <summary>逾期违约金 = 该期应还 x 10%（一次性，不按天累加）。</summary>
        public static double OverduePenalty(double installmentDue)
        {
            double d = installmentDue > 0d ? installmentDue : 0d;
            return d * 0.10d;
        }

        /// <summary>拍卖清偿顺序：违约金 -> 利息 -> 本金，不足记坏账。</summary>
        public static void SettleWithPriority(
            double recovered, double penalty, double interest, double principal,
            out double paidPenalty, out double paidInterest, out double paidPrincipal, out double writeOff)
        {
            double pool = recovered > 0d ? recovered : 0d;
            double p = penalty > 0d ? penalty : 0d;
            paidPenalty = pool < p ? pool : p;
            pool -= paidPenalty;

            double it = interest > 0d ? interest : 0d;
            paidInterest = pool < it ? pool : it;
            pool -= paidInterest;

            double pr = principal > 0d ? principal : 0d;
            paidPrincipal = pool < pr ? pool : pr;

            double claim = p + it + pr;
            double paid = paidPenalty + paidInterest + paidPrincipal;
            writeOff = claim - paid;
            if (writeOff < 0d)
            {
                writeOff = 0d;
            }
        }

        public static bool PortfolioConserved(CitizenLoanPortfolio portfolio)
        {
            if (portfolio == null)
            {
                return true;
            }

            double inflow = portfolio.Recovered + portfolio.PrincipalOutstanding + portfolio.BadDebt;
            double outflow = portfolio.TotalLent;
            double tolerance = Math.Max(1d, outflow * 0.02d);
            return Math.Abs(inflow - outflow) <= tolerance;
        }
    }
}
