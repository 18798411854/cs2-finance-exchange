using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>收购/并购的结果码（契约 §二十四 v3.2）。</summary>
    public static class MergerStatus
    {
        public const string Ok = "ok";
        public const string Disabled = "disabled";
        public const string NonePending = "nonePending";
        public const string NotFound = "notFound";
        public const string AlreadyResolved = "alreadyResolved";
        public const string NotEnoughCompanies = "notEnoughCompanies";
        public const string Cooldown = "cooldown";
        public const string QueueFull = "queueFull";
    }

    /// <summary>收购/并购设置（契约 §二十四 v3.2）。</summary>
    [Serializable]
    public sealed class MergerSettings
    {
        /// <summary>总开关（默认开）。</summary>
        public bool Enabled = true;

        /// <summary>
        /// **必须玩家批准**（默认 **true** ⇒ **绝不自动通过** ✓，这是玩家的硬要求）。
        /// </summary>
        public bool ApprovalRequired = true;

        /// <summary>溢价下限（%，默认 5；范围 0–50）。</summary>
        public double MinPremiumPercent = 5d;

        /// <summary>溢加上限（%，默认 15；范围 0–50）。</summary>
        public double MaxPremiumPercent = 15d;

        /// <summary>同时最多几个待审提案（默认 2；范围 1–5）。</summary>
        public int MaxPending = 2;

        /// <summary>驳回后的冷却期（游戏日，默认 60；范围 0–720）。</summary>
        public int CooldownDays = 60;

        /// <summary>每隔多少游戏日尝试生成一次提案（默认 7）。</summary>
        public int ProposeIntervalDays = 7;

        public void Normalize()
        {
            MinPremiumPercent = Clamp(MinPremiumPercent, 0d, 50d);
            MaxPremiumPercent = Clamp(MaxPremiumPercent, 0d, 50d);
            if (MaxPremiumPercent < MinPremiumPercent)
            {
                MaxPremiumPercent = MinPremiumPercent;
            }

            if (MaxPending < 1)
            {
                MaxPending = 1;
            }

            if (MaxPending > 5)
            {
                MaxPending = 5;
            }

            if (CooldownDays < 0)
            {
                CooldownDays = 0;
            }

            if (CooldownDays > 720)
            {
                CooldownDays = 720;
            }

            if (ProposeIntervalDays < 1)
            {
                ProposeIntervalDays = 1;
            }

            if (ProposeIntervalDays > 120)
            {
                ProposeIntervalDays = 120;
            }
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value) || value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }

    /// <summary>一条待审的收购提案（契约 §二十四 v3.2）。</summary>
    [Serializable]
    public sealed class MergerProposal
    {
        public string ProposalId;
        public string AcquirerId;
        public string AcquirerName;
        public string TargetId;
        public string TargetName;
        /// <summary>收购溢价（%）。</summary>
        public double PremiumPercent;
        /// <summary>合并后的新集团名。</summary>
        public string NewGroupName;
        public int ProposedDay;
        public double AcquirerMarketCap;
        public double TargetMarketCap;

        /// <summary>
        /// 提出要约时的目标价（"独立价"）。
        /// 要约期内价格会被往套利报价上拉；**要约撤回时必须跌回这个价** ——
        /// 不跌回去，玩家买在折价上就永远不会亏，套利变成无风险加钱。
        /// 旧存档里的提案没有这个字段（0）⇒ 第一次结算时用当时的价格补上。
        /// </summary>
        public double StandalonePrice;

        public MergerProposal()
        {
            ProposalId = string.Empty;
            AcquirerId = string.Empty;
            AcquirerName = string.Empty;
            TargetId = string.Empty;
            TargetName = string.Empty;
            NewGroupName = string.Empty;
        }

        /// <summary>被收购方的换股比例 = 市值比 × (1 + 溢价)。</summary>
        public double ExchangeRatio
        {
            get
            {
                if (AcquirerMarketCap <= 0.0001d || TargetMarketCap <= 0d)
                {
                    return 0d;
                }

                return TargetMarketCap / AcquirerMarketCap * (1d + PremiumPercent / 100d);
            }
        }
    }

    /// <summary>一次已裁决的并购（契约 §二十四 v3.2）。</summary>
    [Serializable]
    public sealed class MergerRecord
    {
        public int DayIndex;
        public string AcquirerId;
        public string TargetId;
        public string NewGroupName;
        public bool Approved;

        public MergerRecord()
        {
            AcquirerId = string.Empty;
            TargetId = string.Empty;
            NewGroupName = string.Empty;
        }
    }

    /// <summary>
    /// **收购/并购规则**（契约 §二十四 v3.2）：纯函数 —— 提案条件、溢价、命名、换股换算。
    ///
    /// **硬要求**：**绝不自动通过** —— `ApprovalRequired` 默认 true，
    /// 引擎只生成提案，必须玩家逐个/一键批准才合并 ✓。
    /// **守恒**：换股只做"被收购方面值 → 收购方面值"的**等价换算**，
    /// 不凭空增减总市值（误差上限 `1e-6` 相对量）✓。
    /// </summary>
    public static class MergerRules
    {
        /// <summary>可以生成提案的最低本地上市公司数（**≥ 2** ✓）。</summary>
        public const int kMinCompanies = 2;

        /// <summary>候选池的最小股本：低于它视为"已并购退市的空壳"，不得再被选为并购一方。</summary>
        public const double kMinCandidateShares = 0.0001d;

        /// <summary>
        /// 是否可以作为并购候选（契约 §二十四 v3.2）：
        /// **只有股票**（期货不是公司，不能被收购）且**股本 &gt; 0**（已并购退市的空壳不参与）。
        ///
        /// 候选池的回落口径（本地上市公司 &lt; 2 家 ⇒ 全市场股票）必须用它过滤，
        /// 否则期货合同与 0 股本空壳都会挤进提案。
        /// </summary>
        public static bool IsMergerCandidate(AssetKind kind, double shares)
        {
            return kind == AssetKind.Stock && shares > kMinCandidateShares;
        }

        /// <summary>是否具备生成提案的前提（家数够 + 开关开）。</summary>
        public static bool CanPropose(int localCompanyCount, MergerSettings settings)
        {
            MergerSettings effective = settings ?? new MergerSettings();
            effective.Normalize();
            if (!effective.Enabled)
            {
                return false;
            }

            return localCompanyCount >= kMinCompanies;
        }

        /// <summary>是否还能接受新提案（待审数 &lt; 上限）。</summary>
        public static bool HasRoom(int pendingCount, MergerSettings settings)
        {
            MergerSettings effective = settings ?? new MergerSettings();
            effective.Normalize();
            return pendingCount < effective.MaxPending;
        }

        /// <summary>冷却期是否已过（驳回后 `CooldownDays` 内不得对同一被收购方再提案）。</summary>
        public static bool CooldownElapsed(int currentDay, int lastRejectedDay, MergerSettings settings)
        {
            if (lastRejectedDay < 0)
            {
                return true;
            }

            MergerSettings effective = settings ?? new MergerSettings();
            effective.Normalize();
            return currentDay - lastRejectedDay >= effective.CooldownDays;
        }

        /// <summary>是否到了生成提案的日子（每 `ProposeIntervalDays` 一次）。</summary>
        public static bool IsProposalDay(int currentDay, MergerSettings settings)
        {
            MergerSettings effective = settings ?? new MergerSettings();
            effective.Normalize();
            return currentDay >= 0 && currentDay % effective.ProposeIntervalDays == 0;
        }

        /// <summary>
        /// 确定性溢价（5%~15%）：由 `seed` 决定，同一存档同一对标的稳定 ✓。
        /// </summary>
        public static double PremiumPercent(int seed, MergerSettings settings)
        {
            MergerSettings effective = settings ?? new MergerSettings();
            effective.Normalize();
            int span = (int)Math.Round((effective.MaxPremiumPercent - effective.MinPremiumPercent) * 100d);
            if (span <= 0)
            {
                return effective.MinPremiumPercent;
            }

            // `seed` 是 int ⇒ `seed * 2654435761L` 绝对量 ≤ 2.15e9 × 2.65e9 ≈ 5.7e18 < long.MaxValue，
            // 取负不会溢出（因此 Math.Abs 不会抛 OverflowException）。
            // 旧实现写成 `Math.Abs(...).ToString().Length >= 0 ? Math.Abs(...) : 0`：
            // 条件恒真（长度永远 ≥ 0），既多算一次、又让人误以为存在分支。
            long product = (long)seed * 2654435761L;
            if (product < 0L)
            {
                product = -product;
            }

            int offset = (int)(product % (span + 1));
            return effective.MinPremiumPercent + offset / 100d;
        }

        /// <summary>
        /// 合并后的新集团名：`&lt;收购方名&gt;集团`（同存档稳定 ✓）。
        /// 若收购方名已以"集团"结尾则不重复追加。
        /// </summary>
        public static string NewGroupName(string acquirerName)
        {
            string baseName = string.IsNullOrEmpty(acquirerName) ? "新" : acquirerName.Trim();
            if (baseName.EndsWith("集团", StringComparison.Ordinal))
            {
                return baseName;
            }

            return baseName + "集团";
        }

        /// <summary>
        /// 换股：被收购方一次持有 `targetHolding` 面值，按 `ratio` 换成收购方面值。
        /// **守恒**：换算前后的**价值**相等（`targetHolding × targetPrice` ≈ `result × acquirerPrice`）。
        /// </summary>
        public static double ConvertHolding(double targetHolding, double exchangeRatio)
        {
            if (targetHolding <= 0d || exchangeRatio <= 0d)
            {
                return 0d;
            }

            return targetHolding * exchangeRatio;
        }

        /// <summary>换股守恒校验（相对误差 ≤ 1e-6）。</summary>
        public static bool HoldingConserved(
            double targetHolding, double targetPrice, double convertedHolding, double acquirerPrice)
        {
            double before = targetHolding * targetPrice;
            double after = convertedHolding * acquirerPrice;
            double tolerance = Math.Max(1e-6d, Math.Abs(before) * 1e-6d);
            return Math.Abs(before - after) <= tolerance;
        }

        /// <summary>合并后的总市值 = 收购方市值 + 被收购方市值 × (1 + 溢价)（溢价部分是真实付出）。</summary>
        public static double MergedMarketCap(double acquirerCap, double targetCap, double premiumPercent)
        {
            double a = acquirerCap > 0d ? acquirerCap : 0d;
            double t = targetCap > 0d ? targetCap : 0d;
            return a + t * (1d + premiumPercent / 100d);
        }
    }
}
