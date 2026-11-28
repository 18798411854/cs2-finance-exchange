using System;
using System.Collections.Generic;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// 政策目录（契约 §4 的 12 项）。**静态定义**，可被单测直接枚举校验。
    ///
    /// 每项政策都带：id、中英文名、方向（loose/tight/neutral）、持续天数、冷却天数，
    /// 以及一组作用于监管参数与市场/通胀的**效果乘数**。
    /// 同一政策不可叠加：重复发布只刷新持续时间（见 <see cref="RegulationEngine.IssuePolicy"/>）。
    /// </summary>
    public static class PolicyCatalog
    {
        // 契约 §4 的 policyId，全部作为常量暴露，避免拼写漂移。
        public const string RrrCut = "rrr_cut";
        public const string RateHike = "rate_hike";
        public const string StampCut = "stamp_cut";
        public const string StampHike = "stamp_hike";
        public const string WidenLimit = "widen_limit";
        public const string TightenLimit = "tighten_limit";
        public const string MarginTighten = "margin_tighten";
        public const string MarginEase = "margin_ease";
        public const string IpoPause = "ipo_pause";
        public const string IpoResume = "ipo_resume";
        public const string StabilizationFund = "stabilization_fund";
        public const string SpeculationCrackdown = "speculation_crackdown";

        private static PolicyDefinition[] s_Definitions;

        /// <summary>全部政策定义（顺序即契约 §4 的表格顺序）。</summary>
        public static PolicyDefinition[] All()
        {
            if (s_Definitions == null)
            {
                s_Definitions = Build();
            }

            return s_Definitions;
        }

        /// <summary>按 id 查定义；找不到返回 null（调用方须安全降级）。</summary>
        public static PolicyDefinition Find(string policyId)
        {
            if (string.IsNullOrEmpty(policyId))
            {
                return null;
            }

            PolicyDefinition[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Id, policyId, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }

            return null;
        }

        /// <summary>政策 id 是否存在。</summary>
        public static bool Exists(string policyId)
        {
            return Find(policyId) != null;
        }

        /// <summary>全部政策 id（界面做下拉/按钮列表时用）。</summary>
        public static string[] Ids()
        {
            PolicyDefinition[] all = All();
            string[] ids = new string[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                ids[i] = all[i].Id;
            }

            return ids;
        }

        private static PolicyDefinition[] Build()
        {
            List<PolicyDefinition> list = new List<PolicyDefinition>();

            // 1. 降准：流动性↑、指数托底、通胀压力↑
            PolicyDefinition rrrCut = New(
                RrrCut, "降准", "Reserve Requirement Cut",
                "释放流动性，指数获得托底，但通胀压力上升。",
                "Releases liquidity, supports the index, raises inflation pressure.",
                PolicyDirection.Loose, 20, 10);
            rrrCut.Effect.IndexSupport = 0.35d;
            rrrCut.Effect.VolatilityDelta = 0.0015d;
            rrrCut.Effect.CircuitBreakerMultiplier = 1.2d;
            list.Add(rrrCut);

            // 2. 加息：指数承压、通胀压力↓、资金回笼↑
            PolicyDefinition rateHike = New(
                RateHike, "加息", "Rate Hike",
                "收紧货币，指数承压，资金回笼加快，通胀压力下降。",
                "Tightens money, weighs on the index, accelerates fund recovery, lowers inflation pressure.",
                PolicyDirection.Tight, 20, 10);
            rateHike.Effect.IndexSupport = -0.3d;
            rateHike.Effect.DrainPerTick = 120d;
            rateHike.Effect.LeverageCapMultiplier = 0.9d;
            rateHike.Effect.StampDutyMultiplier = 1.1d;
            list.Add(rateHike);

            // 3. 下调印花税：印花税减半、成交活跃
            PolicyDefinition stampCut = New(
                StampCut, "下调印花税", "Stamp Duty Cut",
                "印花税减半，交易成本下降，成交趋于活跃。",
                "Halves stamp duty, lowers trading cost, boosts turnover.",
                PolicyDirection.Loose, 30, 15);
            stampCut.Effect.StampDutyMultiplier = 0.5d;
            stampCut.Effect.VolatilityDelta = 0.001d;
            list.Add(stampCut);

            // 4. 上调印花税：印花税上调、资金回笼↑（治理通胀主力）
            PolicyDefinition stampHike = New(
                StampHike, "上调印花税", "Stamp Duty Hike",
                "印花税上调，资金回笼显著增加，是治理通胀的主力手段。",
                "Raises stamp duty; the main tool for draining liquidity and fighting inflation.",
                PolicyDirection.Tight, 30, 15);
            stampHike.Effect.StampDutyMultiplier = 2d;
            stampHike.Effect.DrainPerTick = 80d;
            list.Add(stampHike);

            // 5. 放宽涨跌停：涨跌停 ×2、波动↑
            PolicyDefinition widenLimit = New(
                WidenLimit, "放宽涨跌停", "Widen Price Limit",
                "涨跌停幅度翻倍，价格波动放大。",
                "Doubles the daily price limit, amplifying volatility.",
                PolicyDirection.Loose, 15, 10);
            widenLimit.Effect.PriceLimitMultiplier = 2d;
            widenLimit.Effect.VolatilityDelta = 0.003d;
            list.Add(widenLimit);

            // 6. 收紧涨跌停：涨跌停 ÷2、波动↓
            PolicyDefinition tightenLimit = New(
                TightenLimit, "收紧涨跌停", "Tighten Price Limit",
                "涨跌停幅度减半，抑制单日波动。",
                "Halves the daily price limit, damping intraday swings.",
                PolicyDirection.Tight, 15, 10);
            tightenLimit.Effect.PriceLimitMultiplier = 0.5d;
            tightenLimit.Effect.VolatilityDelta = -0.002d;
            list.Add(tightenLimit);

            // 7. 限制融资：杠杆上限降半
            PolicyDefinition marginTighten = New(
                MarginTighten, "限制融资", "Margin Tightening",
                "杠杆上限减半，抑制过度投机。",
                "Halves the leverage cap to curb speculation.",
                PolicyDirection.Tight, 25, 15);
            marginTighten.Effect.LeverageCapMultiplier = 0.5d;
            marginTighten.Effect.LargeOrderLimit = 0.6d;
            list.Add(marginTighten);

            // 8. 放宽融资：杠杆上限提高
            PolicyDefinition marginEase = New(
                MarginEase, "放宽融资", "Margin Easing",
                "杠杆上限提高，活跃成交与投机。",
                "Raises the leverage cap, encouraging turnover and speculation.",
                PolicyDirection.Loose, 25, 15);
            marginEase.Effect.LeverageCapMultiplier = 1.5d;
            list.Add(marginEase);

            // 9. 暂停 IPO
            PolicyDefinition ipoPause = New(
                IpoPause, "暂停 IPO", "IPO Pause",
                "一段时间内不再受理本地公司上市申请。",
                "Stops accepting new local company listings for a while.",
                PolicyDirection.Tight, 20, 10);
            ipoPause.Effect.PauseIpo = true;
            list.Add(ipoPause);

            // 10. 恢复 IPO
            PolicyDefinition ipoResume = New(
                IpoResume, "恢复 IPO", "IPO Resume",
                "重新受理本地公司上市申请。",
                "Reopens the IPO queue for local companies.",
                PolicyDirection.Loose, 20, 10);
            ipoResume.Effect.ResumeIpo = true;
            list.Add(ipoResume);

            // 11. 平准基金入场：指数托底 + 回笼资金（买入后回吐）
            PolicyDefinition stabilizationFund = New(
                StabilizationFund, "平准基金入场", "Stabilization Fund",
                "平准基金托底指数，同时持续回笼资金（买入后回吐）。",
                "The stabilization fund supports the index while steadily draining liquidity.",
                PolicyDirection.Loose, 15, 20);
            stabilizationFund.Effect.IndexSupport = 0.6d;
            stabilizationFund.Effect.DrainPerTick = 200d;
            stabilizationFund.Effect.VolatilityDelta = -0.0015d;
            list.Add(stabilizationFund);

            // 12. 打击投机：大额申报限制 + 异常交易警示增多
            PolicyDefinition crackdown = New(
                SpeculationCrackdown, "打击投机", "Speculation Crackdown",
                "限制大额申报，异常交易警示阈值收紧。",
                "Caps large orders and tightens the abnormal-trading alert threshold.",
                PolicyDirection.Tight, 20, 12);
            crackdown.Effect.LargeOrderLimit = 0.35d;
            crackdown.Effect.AlertMultiplier = 2.5d;
            crackdown.Effect.VolatilityDelta = -0.001d;
            list.Add(crackdown);

            return list.ToArray();
        }

        private static PolicyDefinition New(
            string id,
            string nameZh,
            string nameEn,
            string summaryZh,
            string summaryEn,
            string direction,
            int durationDays,
            int cooldownDays)
        {
            PolicyDefinition definition = new PolicyDefinition();
            definition.Id = id;
            definition.NameZh = nameZh;
            definition.NameEn = nameEn;
            definition.SummaryZh = summaryZh;
            definition.SummaryEn = summaryEn;
            definition.Direction = PolicyDirection.Normalize(direction);
            definition.DurationDays = durationDays;
            definition.CooldownDays = cooldownDays;
            return definition;
        }
    }
}
