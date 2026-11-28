using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// **并购套利**（玩法建议书第二批 ⑦）：要约窗口内的价差怎么算。
    ///
    /// 为什么需要这一层：现在并购只是一条公告 + 情绪冲击，玩家**只能看**。
    /// 一旦允许"买目标、等结果"，就必须先回答一个问题 ——
    /// **这个套利会不会是无风险加钱？**
    ///
    /// 只要"成交概率 = 100%"，玩家在要约价以下买入就等于捡钱（和不除权的分红一样）。
    /// 所以这里的核心不是"算出目标价"，而是让报价里**始终带着失败的可能**：
    ///
    ///   成交 = 拿要约价；失败 = 跌回自己的独立价（standalone）。
    ///   期望值 = p × 要约价 + (1 − p) × 独立价
    ///   报价   = 期望值 × (1 − 风险折价)
    ///
    /// 因为 p &lt; 1 且风险折价 &gt; 0，报价**恒低于要约价**（见 MergerArbitrageRules.NoFreeLunch），
    /// 玩家买在报价上拿到的是"承担失败风险的报酬"，不是白捡的钱。
    ///
    /// 本类全部是纯函数（不碰状态、不碰随机数），便于单测钉死。
    /// </summary>
    public static class MergerArbitrageRules
    {
        // ---- 成交概率的口径 ----
        // 基准 55%：并购失败是常态而不是意外（现实里要约撤回、监管否决、股东反对都会发生）。

        /// <summary>成交概率基准。</summary>
        public const double kBaseCompletionProbability = 0.55d;

        /// <summary>概率下限：再烂的案子也不是 0（否则报价会掉到独立价，套利窗口消失）。</summary>
        public const double kProbabilityMin = 0.15d;

        /// <summary>概率上限：**故意不给 1**，最高 90% —— 没有"必成"的并购。</summary>
        public const double kProbabilityMax = 0.90d;

        /// <summary>单个案子自身的随机扰动幅度（按提案 id 稳定哈希，读档不跳变）。</summary>
        public const double kIdNoiseAmplitude = 0.06d;

        // ---- 溢价档位：给得太少股东不卖，给得太多像冤大头 ----

        /// <summary>溢价太低（&lt; 5%）：股东不会点头。</summary>
        public const double kPremiumLow = 5d;

        /// <summary>甜点区下沿。</summary>
        public const double kPremiumSweetLow = 15d;

        /// <summary>甜点区上沿。</summary>
        public const double kPremiumSweetHigh = 35d;

        /// <summary>溢价过高（&gt; 50%）：市场怀疑在乱花钱。</summary>
        public const double kPremiumHigh = 50d;

        // ---- 相对规模：蛇吞象难成 ----

        /// <summary>目标市值 / 收购方市值 超过这个比例算"蛇吞象"。</summary>
        public const double kRelativeSizeBig = 0.7d;

        /// <summary>小案子（目标不到收购方 30%）阻力小。</summary>
        public const double kRelativeSizeSmall = 0.3d;

        // ---- 时间：拖得越久越像要黄 ----

        /// <summary>要约窗口长度（游戏日）。</summary>
        public const int kOfferWindowDays = 20;

        /// <summary>超过窗口的这个比例还没落地 ⇒ 视为拖延，扣概率。</summary>
        public const double kDraggingRatio = 0.8d;

        // ---- 风险折价：玩家要求承担失败风险的报酬 ----

        /// <summary>
        /// 报价相对期望值的折价（8%）。
        /// 这就是玩家看到的"折价"里**属于风险报酬**的那一部分 ——
        /// 不是市场算错了，是市场不愿意白给。
        /// </summary>
        public const double kRiskDiscount = 0.08d;

        /// <summary>要约价（每股）= 目标现价 × (1 + 溢价%)。</summary>
        public static double OfferPrice(double targetPrice, double premiumPercent)
        {
            if (!(targetPrice > 0d) || double.IsNaN(targetPrice) || double.IsInfinity(targetPrice))
            {
                return 0d;
            }

            double premium = SanitizePercent(premiumPercent);
            double offer = targetPrice * (1d + premium / 100d);
            return offer > 0d ? offer : 0d;
        }

        /// <summary>
        /// **成交概率**：由四件玩家看得见的事决定，再加一点按提案 id 的稳定扰动。
        ///
        /// · 溢价档位：太低（&lt;5%）股东不卖；甜点区（15%~35%）最容易过；过高（&gt;50%）像乱花钱。
        /// · 相对规模：目标 / 收购方 &gt; 0.7 ⇒ 蛇吞象，融资与审批都更难。
        /// · 时间：窗口走过 80% 还没落地 ⇒ 视为拖延。
        /// · id 扰动：±6%，保证两个案子不会长得一模一样（用稳定哈希，读档不变）。
        ///
        /// 结果夹在 [15%, 90%] —— **永远不可能等于 1**。
        /// </summary>
        public static double CompletionProbability(
            string proposalId,
            double premiumPercent,
            double acquirerMarketCap,
            double targetMarketCap,
            int daysElapsed,
            int windowDays)
        {
            double premium = SanitizePercent(premiumPercent);
            double probability = kBaseCompletionProbability;

            // ① 溢价档位
            if (premium < kPremiumLow)
            {
                probability -= 0.10d;
            }
            else if (premium < kPremiumSweetLow)
            {
                probability += 0.02d;
            }
            else if (premium <= kPremiumSweetHigh)
            {
                probability += 0.06d;
            }
            else if (premium <= kPremiumHigh)
            {
                probability -= 0.02d;
            }
            else
            {
                probability -= 0.05d;
            }

            // ② 相对规模
            if (acquirerMarketCap > 0d && targetMarketCap > 0d)
            {
                double ratio = targetMarketCap / acquirerMarketCap;
                if (ratio > kRelativeSizeBig)
                {
                    probability -= 0.12d;
                }
                else if (ratio <= kRelativeSizeSmall)
                {
                    probability += 0.05d;
                }
            }

            // ③ 时间
            int window = windowDays > 0 ? windowDays : kOfferWindowDays;
            if (daysElapsed > (int)(window * kDraggingRatio))
            {
                probability -= 0.08d;
            }

            // ④ 按 id 的稳定扰动
            probability += (StableHash01(proposalId) - 0.5d) * 2d * kIdNoiseAmplitude;

            return Clamp(probability, kProbabilityMin, kProbabilityMax);
        }

        /// <summary>期望值 = p × 要约价 + (1 − p) × 独立价（失败的退路）。</summary>
        public static double ExpectedValue(double completionProbability, double offerPrice, double standalonePrice)
        {
            if (!(offerPrice > 0d) || !(standalonePrice > 0d))
            {
                return 0d;
            }

            double p = Clamp(completionProbability, 0d, 1d);
            return p * offerPrice + (1d - p) * standalonePrice;
        }

        /// <summary>
        /// **要约期内的市场报价**：期望值 × (1 − 风险折价)。
        ///
        /// 这个价一定低于要约价（当 p &lt; 1），也一定低于期望值 ——
        /// 低于期望值的那 8% 就是"你替市场承担了失败风险"的价钱。
        /// </summary>
        public static double ArbitrageQuote(double completionProbability, double offerPrice, double standalonePrice)
        {
            double expected = ExpectedValue(completionProbability, offerPrice, standalonePrice);
            if (expected <= 0d)
            {
                return 0d;
            }

            double quote = expected * (1d - kRiskDiscount);
            return quote > 0d ? quote : 0d;
        }

        /// <summary>
        /// 玩家视角的折价（%）：(要约价 − 报价) / 报价。
        /// 界面显示的就是这个数 —— 它是**风险报酬**，不是免费午餐。
        /// </summary>
        public static double SpreadPercent(double offerPrice, double quotePrice)
        {
            if (!(offerPrice > 0d) || !(quotePrice > 0d))
            {
                return 0d;
            }

            return (offerPrice - quotePrice) / quotePrice * 100d;
        }

        /// <summary>
        /// **无免费午餐**自检：概率 &lt; 1 时，报价必须严格低于要约价。
        /// 单测直接调它；任何改动让这个式子不成立，都等于把套利变成印钞机。
        /// </summary>
        public static bool NoFreeLunch(double completionProbability, double offerPrice, double standalonePrice)
        {
            if (!(offerPrice > 0d) || !(standalonePrice > 0d))
            {
                return true;   // 没有有效输入 ⇒ 也没有套利空间
            }

            if (completionProbability >= 1d)
            {
                return false;   // 概率被写成了 1，本身就是错的
            }

            double quote = ArbitrageQuote(completionProbability, offerPrice, standalonePrice);
            return quote < offerPrice - 1e-9d;
        }

        /// <summary>
        /// 玩家的**最高可接受买价**：给定期望收益率（%），超过这个价买就不划算。
        ///
        /// 买价 P 的期望收益 = (期望值 − P) / P ⇒ 要 ≥ r 就得 P ≤ 期望值 / (1 + r)。
        /// 注意这里用的是**期望值**而不是折价后的报价：折价是市场定价，玩家自己可以不那么怕。
        /// </summary>
        public static double MaxAcceptablePrice(
            double completionProbability,
            double offerPrice,
            double standalonePrice,
            double requiredReturnPercent)
        {
            double expected = ExpectedValue(completionProbability, offerPrice, standalonePrice);
            if (expected <= 0d)
            {
                return 0d;
            }

            double required = SanitizePercent(requiredReturnPercent);
            if (required <= 0d)
            {
                return expected;
            }

            return expected / (1d + required / 100d);
        }

        /// <summary>要约窗口还剩几天（≤0 = 已经到期，该出结果了）。</summary>
        public static int DaysRemaining(int daysElapsed, int windowDays)
        {
            int window = windowDays > 0 ? windowDays : kOfferWindowDays;
            int elapsed = daysElapsed < 0 ? 0 : daysElapsed;
            return window - elapsed;
        }

        /// <summary>要约窗口是否还在进行（玩家能不能在这段时间里进出）。</summary>
        public static bool IsOfferWindowOpen(int daysElapsed, int windowDays)
        {
            return DaysRemaining(daysElapsed, windowDays) > 0;
        }

        /// <summary>
        /// 成交判定用的阈值口径：把 [0,1) 的稳定哈希和概率比较。
        /// 抽出来是为了让"判定"可复现：同一个提案 id 走多少次结果都一样（读档不能重抽）。
        /// </summary>
        public static bool ResolvesAsCompleted(string proposalId, double completionProbability)
        {
            return StableHash01(proposalId ?? string.Empty) < Clamp(completionProbability, 0d, 1d);
        }

        /// <summary>
        /// **带盐**的成交判定（第二批 ⑦ 设计债 T-20261105-004）。
        ///
        /// 为什么需要：只用 <c>hash(提案 id)</c> 时，模组源码公开 ⇒ 玩家在到期前就能
        /// 自己算出成败，套利退化成无风险。盐是**每个存档一个、从不进快照、从不上界面**
        /// 的隐藏值：玩家不读存档文件算不出来，但读档后同一提案仍然同一结果（不重抽）。
        ///
        /// <paramref name="settlementSalt"/> 为 0 时退回不带盐口径（旧存档 / 老调用点）。
        /// </summary>
        public static bool ResolvesAsCompleted(
            string proposalId, double completionProbability, long settlementSalt)
        {
            if (settlementSalt == 0L)
            {
                return ResolvesAsCompleted(proposalId, completionProbability);
            }

            // 盐先拌进 id，再走同一条 FNV-1a —— 换盐即换结果，读档不变。
            string salted = (proposalId ?? string.Empty) + "#" + settlementSalt.ToString("x16");
            return StableHash01(salted) < Clamp(completionProbability, 0d, 1d);
        }

        /// <summary>
        /// 由一段种子字符串生成结算盐（非 0）。
        /// 抽成公开方法是为了让"生成"也走同一个哈希口径，而不是各处自己拼位运算。
        /// </summary>
        /// <summary>
        /// 要约期内**每天**的破裂概率系数（乘以 1 − 成交概率）。
        ///
        /// 为什么要有"早期破裂"：此前要约只能活到期满当天才裁决，于是"窗口开头买入、
        /// 到期前卖掉"能**确定性地**吃掉每天的拉价涨幅 —— 零风险。真实市场里并购在
        /// 窗口内随时可能因为尽调 / 融资 / 监管崩掉，这条就是把它补上。
        /// 0.05 × (1 − p)：p=0.67 时约 1.65%/天，20 天窗口累计约 28%。
        /// </summary>
        public const double kEarlyBreakHazard = 0.05d;

        /// <summary>
        /// 第 <paramref name="dayIndex"/> 天是否**提前破裂**。
        /// 口径与结算判定一致：稳定哈希 + 存档盐 ⇒ 同一提案同一天永远同一结果（读档不重抽）。
        /// </summary>
        public static bool BreaksEarly(string proposalId, long settlementSalt, int dayIndex, double probability)
        {
            double clamped = Clamp(probability, 0d, 1d);
            if (clamped >= 1d)
            {
                return false;
            }

            double hazard = kEarlyBreakHazard * (1d - clamped);
            if (hazard <= 0d)
            {
                return false;
            }

            string key = (proposalId ?? string.Empty)
                + "@" + dayIndex.ToString()
                + "%" + settlementSalt.ToString("x16");
            return StableHash01(key) < hazard;
        }

        public static long SecretFromSeed(string seed)
        {
            long value = (long)(StableHash01(seed ?? string.Empty) * 9.007199254740992E15d);
            return value == 0L ? 1L : value;
        }

        // ---------------- 内部工具 ----------------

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

        /// <summary>溢价 / 收益率一类百分比输入：NaN、无穷、负值一律当 0 处理（不能把脏数带进定价）。</summary>
        private static double SanitizePercent(double percent)
        {
            if (double.IsNaN(percent) || double.IsInfinity(percent) || percent < 0d)
            {
                return 0d;
            }

            return percent;
        }

        /// <summary>
        /// 稳定哈希到 [0,1)：FNV-1a 32 位。
        /// 不用 <c>string.GetHashCode()</c> —— .NET 对字符串哈希做了随机化，同一 id 换进程就变，
        /// 读档后概率和成交结果会跳变（分红那边同一处坑）。
        /// </summary>
        private static double StableHash01(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0d;
            }

            uint hash = 2166136261u;
            for (int i = 0; i < text.Length; i++)
            {
                hash ^= (uint)text[i];
                hash *= 16777619u;
            }

            return (hash % 1000000u) / 1000000d;
        }
    }

/// <summary>
    /// 一份**待处理要约**的套利面板数据（界面一行 = 一个要约）。
    ///
    /// 所有数值都由 MergerArbitrageRules 算好；界面只负责显示，**不得重算**
    /// （重算就会和引擎口径分叉 —— 换手率、封单都吃过这个亏）。
    /// </summary>
    public sealed class MergerArbitrageRow
    {
        public string ProposalId;
        public string TargetId;
        public string TargetSymbol;
        public string AcquirerName;

        /// <summary>目标现在的价格（= 失败后跌回去的独立价）。</summary>
        public double StandalonePrice;

        /// <summary>要约价（每股）= 独立价 × (1 + 溢价%)。</summary>
        public double OfferPrice;

        /// <summary>要约期内的市场报价 = 期望值 × (1 − 风险折价)。**恒低于要约价**。</summary>
        public double QuotePrice;

        /// <summary>成交概率（15%~90%，永远不到 1）。</summary>
        public double CompletionProbability;

        /// <summary>折价%（要约价相对报价），界面显示的就是"风险报酬"。</summary>
        public double SpreadPercent;

        public int DaysElapsed;
        public int DaysRemaining;

        public MergerArbitrageRow()
        {
            ProposalId = string.Empty;
            TargetId = string.Empty;
            TargetSymbol = string.Empty;
            AcquirerName = string.Empty;
        }
    }
}
