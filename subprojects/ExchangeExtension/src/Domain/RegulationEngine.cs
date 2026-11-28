using System;
using System.Collections.Generic;

namespace ExchangeExtension.Domain
{
    /// <summary>
    /// 一次计算得到的**监管全量视图**：把「基础监管参数」按当前生效政策调整后的结果。
    /// 游戏层拿它去调用主模组的 <c>SetPriceLimitPercent</c> / <c>SetRegulatorStampDutyPercent</c> /
    /// <c>SetRegulatorLeverageCap</c>（每次都全量下发，子项目是唯一决策方）。
    /// </summary>
    [Serializable]
    public sealed class RegulationView
    {
        public double PriceLimitPercent;
        public double StampDutyPercent;
        public double LeverageCap;
        public double CircuitBreakerThreshold;
        public bool CircuitBroken;
        public int CircuitBrokenUntilDay;
        public double IndexSupport;
        public double VolatilityDelta;
        public double DrainPerTick;
        public double LargeOrderLimit;
        public double AlertMultiplier;
        public bool IpoOpen;

        /// <summary>当前生效的政策数。</summary>
        public int ActivePolicyCount;

        /// <summary>
        /// 熔断/停牌造成的大盘是否**禁止一切开仓与平仓**。
        /// 契约 §1 行为约束 2：停牌期间拒绝一切开仓与平仓。
        /// </summary>
        public bool TradingHalted;

        public RegulationView()
        {
            PriceLimitPercent = RegulationState.kDefaultPriceLimitPercent;
            StampDutyPercent = RegulationState.kDefaultStampDutyPercent;
            LeverageCap = RegulationState.kDefaultLeverageCap;
            CircuitBreakerThreshold = RegulationState.kDefaultCircuitBreakerThreshold;
            CircuitBrokenUntilDay = -1;
            LargeOrderLimit = 1d;
            AlertMultiplier = 1d;
            IpoOpen = true;
        }

        public RegulationView Clone()
        {
            return (RegulationView)MemberwiseClone();
        }
    }

    /// <summary>
    /// 监管引擎：政策发布/叠加/到期回滚、熔断判定、通胀度量、停牌清单维护。
    ///
    /// 设计原则：
    ///   * 引擎**不持有**状态，全部读写都落在传入的 <see cref="RegulationState"/> 上，
    ///     因此不存在"内存状态与存档状态不一致"的问题；
    ///   * 所有计算都是纯函数式的，能被 tests\run-domain-tests.cmd 直接验证。
    /// </summary>
    public static class RegulationEngine
    {
        /// <summary>自动发布的冷却（游戏日），避免同一天反复出台。</summary>
        public const int kAutoCooldownDays = 15;

        /// <summary>通胀指数超过该值 → 自动加息。</summary>
        public const double kAutoIndexRateHike = 150d;

        /// <summary>通胀指数超过该值 → 自动上调印花税。</summary>
        public const double kAutoIndexStampHike = 220d;

        /// <summary>通胀指数低于该值（紧缩）→ 自动降准。</summary>
        public const double kAutoIndexRrrCut = 95d;

        /// <summary>单日跌幅达到该值（%）→ 自动平准基金入场。</summary>
        public const double kAutoStabilizationDrop = 7d;

        /// <summary>
        /// 计算调整后的监管全量视图。政策效果的叠加在
        /// <see cref="RegulationRules"/> 里完成（纯函数，可单测）。
        /// </summary>
        public static RegulationView Resolve(RegulationState state)
        {
            RegulationView view = new RegulationView();
            if (state == null)
            {
                return view;
            }

            state.EnsureInitialized();

            int count = state.ActivePolicies.Count;
            PolicyEffect[] effects = new PolicyEffect[count];
            for (int i = 0; i < count; i++)
            {
                PolicyDefinition definition = PolicyCatalog.Find(state.ActivePolicies[i].Id);
                effects[i] = definition == null ? null : definition.Effect;
            }

            view.PriceLimitPercent = RegulationRules.ApplyPriceLimit(state.PriceLimitPercent, effects);
            view.StampDutyPercent = RegulationRules.ApplyStampDuty(state.StampDutyPercent, effects);
            view.LeverageCap = RegulationRules.ApplyLeverageCap(state.LeverageCap, effects);
            view.CircuitBreakerThreshold = RegulationRules.ApplyCircuitBreakerThreshold(
                state.CircuitBreakerThreshold, effects);
            view.CircuitBroken = state.CircuitBroken;
            view.CircuitBrokenUntilDay = state.CircuitBroken ? state.CircuitBrokenUntilDay : -1;
            view.IndexSupport = RegulationRules.ApplyIndexSupport(effects);
            view.VolatilityDelta = RegulationRules.ApplyVolatilityDelta(effects);
            view.DrainPerTick = RegulationRules.ApplyDrainPerTick(effects);
            view.LargeOrderLimit = RegulationRules.ApplyLargeOrderLimit(effects);
            view.AlertMultiplier = RegulationRules.ApplyAlertMultiplier(effects);
            view.IpoOpen = RegulationRules.ResolveIpoOpen(state.IpoOpenBase, effects);
            view.ActivePolicyCount = count;
            view.TradingHalted = state.CircuitBroken;
            return view;
        }

        /// <summary>
        /// 发布一项政策。
        ///
        /// 规则（契约 §4）：**同一政策不可叠加，重复发布只刷新持续时间**。
        /// 冷却期内（且 cooldown 未到期）拒绝手动发布。
        /// </summary>
        public static bool IssuePolicy(RegulationState state, string policyId, int dayIndex, string source, out string error)
        {
            error = string.Empty;

            if (state == null)
            {
                error = "状态未初始化";
                return false;
            }

            PolicyDefinition definition = PolicyCatalog.Find(policyId);
            if (definition == null)
            {
                error = "未知政策：" + (policyId == null ? string.Empty : policyId);
                return false;
            }

            state.EnsureInitialized();

            bool isAuto = string.Equals(source, "auto", StringComparison.Ordinal);
            ActivePolicy active = FindActive(state, policyId);
            if (active != null)
            {
                // 重复发布：只刷新持续时间，不叠加效果。
                active.RemainingDays = definition.DurationDays;
                active.TotalDays = definition.DurationDays;
                active.Source = source;
                if (!isAuto)
                {
                    active.CooldownUntilDay = dayIndex + definition.CooldownDays;
                }

                SetCooldown(state, policyId, active.CooldownUntilDay);
                return true;
            }

            if (!isAuto)
            {
                int cooldownUntil = CooldownUntil(state, policyId);
                if (cooldownUntil > dayIndex)
                {
                    error = "冷却中，需等到第 " + cooldownUntil + " 游戏日";
                    return false;
                }
            }

            ActivePolicy issued = new ActivePolicy();
            issued.Id = definition.Id;
            issued.IssuedDay = dayIndex;
            issued.RemainingDays = definition.DurationDays;
            issued.TotalDays = definition.DurationDays;
            issued.Source = string.IsNullOrEmpty(source) ? "manual" : source;
            issued.CooldownUntilDay = dayIndex + definition.CooldownDays;
            state.ActivePolicies.Add(issued);
            SetCooldown(state, policyId, issued.CooldownUntilDay);
            return true;
        }

        /// <summary>
        /// 监管**自动发布**：按条件自动出台政策。
        /// 自动发布忽略冷却（监管主动出手），但仍受"同日最多一项"限制。
        /// </summary>
        public static bool AutoIssue(RegulationState state, int dayIndex, out string issuedId, out string reason)
        {
            issuedId = string.Empty;
            reason = string.Empty;

            if (state == null)
            {
                return false;
            }

            state.EnsureInitialized();

            // 同日最多自动出台一项，避免"一天内连发三项政策"。
            for (int i = 0; i < state.ActivePolicies.Count; i++)
            {
                ActivePolicy active = state.ActivePolicies[i];
                if (string.Equals(active.Source, "auto", StringComparison.Ordinal)
                    && active.IssuedDay == dayIndex)
                {
                    return false;
                }
            }

            string candidate = string.Empty;

            if (state.Index >= kAutoIndexStampHike)
            {
                candidate = PolicyCatalog.StampHike;
                reason = "通胀指数 " + state.Index.ToString("0.0") + " 超过 " + kAutoIndexStampHike.ToString("0");
            }
            else if (state.Index >= kAutoIndexRateHike)
            {
                candidate = PolicyCatalog.RateHike;
                reason = "通胀指数 " + state.Index.ToString("0.0") + " 超过 " + kAutoIndexRateHike.ToString("0");
            }
            else if (state.Index <= kAutoIndexRrrCut && state.Index > 0d)
            {
                candidate = PolicyCatalog.RrrCut;
                reason = "通胀指数 " + state.Index.ToString("0.0") + " 低于 " + kAutoIndexRrrCut.ToString("0");
            }

            if (string.IsNullOrEmpty(candidate))
            {
                return false;
            }

            if (FindActive(state, candidate) != null)
            {
                return false;
            }

            string error;
            if (!IssuePolicy(state, candidate, dayIndex, "auto", out error))
            {
                reason = error;
                return false;
            }

            issuedId = candidate;
            return true;
        }

        /// <summary>
        /// 熔断判定 + 政策到期回滚。
        /// 大盘跌幅达到阈值则熔断并解冻到 <paramref name="dayIndex"/> + 熔断天数。
        /// </summary>
        public static bool Tick(
            RegulationState state,
            int dayIndex,
            bool dayAdvanced,
            double indexChangePercent,
            out string expiredPolicyId)
        {
            expiredPolicyId = string.Empty;

            if (state == null)
            {
                return false;
            }

            state.EnsureInitialized();
            RegulationView view = Resolve(state);

            bool changed = false;

            // ===== 到期回滚：效果是每 tick 由生效政策重算的，
            //       因此"移除条目"本身就等价于回滚效果（无需反向抵消）。=====
            if (dayAdvanced && state.ActivePolicies.Count > 0)
            {
                for (int i = state.ActivePolicies.Count - 1; i >= 0; i--)
                {
                    ActivePolicy active = state.ActivePolicies[i];
                    active.RemainingDays -= 1;
                    if (active.RemainingDays <= 0)
                    {
                        state.ActivePolicies.RemoveAt(i);
                        expiredPolicyId = active.Id;
                        changed = true;
                    }
                }

                if (changed)
                {
                    view = Resolve(state);
                }
            }

            // ===== 熔断 =====
            if (state.CircuitBroken)
            {
                if (dayIndex >= state.CircuitBrokenUntilDay)
                {
                    state.CircuitBroken = false;
                    state.CircuitBrokenUntilDay = -1;
                    view.CircuitBroken = false;
                    view.CircuitBrokenUntilDay = -1;
                    view.TradingHalted = false;
                    changed = true;
                }
            }
            else
            {
                double drop = RegulationRules.CircuitBreakerDrop(indexChangePercent, view.CircuitBreakerThreshold);
                if (drop > 0d)
                {
                    state.CircuitBroken = true;
                    state.CircuitBrokenUntilDay = dayIndex + RegulationState.kCircuitBreakerDays;
                    view.CircuitBroken = true;
                    view.CircuitBrokenUntilDay = state.CircuitBrokenUntilDay;
                    view.TradingHalted = true;
                    changed = true;
                }
            }

            // ===== 政策带来的持续回笼（平准基金回吐等）=====
            if (view.DrainPerTick > 0d)
            {
                state.PolicyDrain += view.DrainPerTick;
            }

            return changed;
        }

        /// <summary>手动停牌。已停牌返回 false（不重复登记）。</summary>
        public static bool Suspend(RegulationState state, string assetId, string symbol, string reason, int dayIndex)
        {
            if (state == null || string.IsNullOrEmpty(assetId))
            {
                return false;
            }

            state.EnsureInitialized();
            if (FindSuspended(state, assetId) != null)
            {
                return false;
            }

            SuspendedAssetEntry entry = new SuspendedAssetEntry();
            entry.AssetId = assetId;
            entry.Symbol = string.IsNullOrEmpty(symbol) ? assetId : symbol;
            entry.Reason = string.IsNullOrEmpty(reason) ? "监管决定" : reason;
            entry.DayIndex = dayIndex;
            state.SuspendedAssets.Add(entry);
            return true;
        }

        /// <summary>复牌。未停牌返回 false。</summary>
        public static bool Resume(RegulationState state, string assetId)
        {
            if (state == null || string.IsNullOrEmpty(assetId))
            {
                return false;
            }

            state.EnsureInitialized();
            SuspendedAssetEntry entry = FindSuspended(state, assetId);
            if (entry == null)
            {
                return false;
            }

            state.SuspendedAssets.Remove(entry);
            return true;
        }

        /// <summary>记录一次异常交易警示。</summary>
        public static int RecordAlert(RegulationState state, int count)
        {
            if (state == null)
            {
                return 0;
            }

            int delta = count <= 0 ? 1 : count;
            state.AlertCount += delta;
            return state.AlertCount;
        }

        /// <summary>
        /// 采样主模组的资金流并更新通胀度量。
        ///
        /// 流入口径（契约 §5 + §6 提醒）：`injected` 只累加**正向增量**，
        /// 因为 RealizedPnl 是累计已实现盈亏、可能为负。
        /// 回笼取 `RegulatorCollectedTotal` 的增量（它是单调递增的累计税收）。
        /// </summary>
        public static void UpdateInflation(
            RegulationState state,
            double realizedPnl,
            double taxBonus,
            double serviceFees,
            double collectedTotal,
            double baseMonthlyIncome,
            bool bridgeReady)
        {
            if (state == null)
            {
                return;
            }

            state.EnsureInitialized();

            if (!bridgeReady)
            {
                // 桥接不可用时**不要把 0 当成真实数据**：
                // 保持上一次的指数，只刷新分母（它来自游戏系统，不依赖主模组）。
                state.Base = baseMonthlyIncome < InflationRules.kBaseFloor
                    ? InflationRules.kBaseFloor
                    : baseMonthlyIncome;
                state.Index = InflationRules.Index(state.Injected, TotalDrained(state), state.Base);
                state.Pressure = InflationRules.Pressure(state.Index);
                state.Level = RegulationRules.LevelFor(state.Index);
                return;
            }

            if (!state.FlowInitialized)
            {
                // 第一次采样只记基线：否则会把"进入存档前的历史累计"整块当成新注入。
                state.LastRealizedPnl = realizedPnl;
                state.LastTaxBonus = taxBonus;
                state.LastServiceFees = serviceFees;
                state.CollectedSampled = collectedTotal;
                state.FlowInitialized = true;
            }
            else
            {
                state.Injected = InflationRules.AccumulatePositiveFlow(state.Injected, state.LastRealizedPnl, realizedPnl);
                state.Injected = InflationRules.AccumulatePositiveFlow(state.Injected, state.LastTaxBonus, taxBonus);
                state.Injected = InflationRules.AccumulatePositiveFlow(state.Injected, state.LastServiceFees, serviceFees);

                double drainDelta = InflationRules.Safe(collectedTotal) - state.CollectedSampled;
                if (drainDelta > 0d)
                {
                    state.Drained += drainDelta;
                }

                state.LastRealizedPnl = realizedPnl;
                state.LastTaxBonus = taxBonus;
                state.LastServiceFees = serviceFees;
                state.CollectedSampled = collectedTotal;
            }

            state.RealizedPnlRaw = realizedPnl;
            state.TaxBonusRaw = taxBonus;
            state.ServiceFeesRaw = serviceFees;
            state.CollectedTotal = collectedTotal;

            state.Base = baseMonthlyIncome < InflationRules.kBaseFloor
                ? InflationRules.kBaseFloor
                : baseMonthlyIncome;

            // drained = 累计税收回笼 + 政策回笼（平准基金回吐等）
            double drained = TotalDrained(state);
            state.Index = InflationRules.Index(state.Injected, drained, state.Base);
            state.Pressure = InflationRules.Pressure(state.Index);
            state.Level = RegulationRules.LevelFor(state.Index);
        }

        /// <summary>净流动性 = injected − drained（含政策回笼）。</summary>
        public static double NetLiquidity(RegulationState state)
        {
            if (state == null)
            {
                return 0d;
            }

            return InflationRules.Safe(state.Injected) - TotalDrained(state);
        }

        private static double TotalDrained(RegulationState state)
        {
            return InflationRules.Safe(state.Drained)
                + InflationRules.Safe(state.PolicyDrain)
                + (state.Law == null ? 0d : InflationRules.Safe(state.Law.LawDrain));
        }

        /// <summary>手动调整涨跌停幅度（触发 setPriceLimit）。</summary>
        public static bool SetPriceLimit(RegulationState state, double percent)
        {
            if (state == null)
            {
                return false;
            }

            state.PriceLimitPercent = ExtensionRules.Clamp(percent, 0d, RegulationRules.kMaxPriceLimitPercent);
            return true;
        }

        /// <summary>手动调整印花税（触发 setStampDuty）。</summary>
        public static bool SetStampDuty(RegulationState state, double percent)
        {
            if (state == null)
            {
                return false;
            }

            state.StampDutyPercent = ExtensionRules.Clamp(percent, 0d, RegulationRules.kMaxStampDutyPercent);
            return true;
        }

        /// <summary>手动调整杠杆上限（触发 setLeverageCap）。</summary>
        public static bool SetLeverageCap(RegulationState state, double maxLeverage)
        {
            if (state == null)
            {
                return false;
            }

            state.LeverageCap = ExtensionRules.Clamp(
                maxLeverage, RegulationRules.kMinLeverageCap, RegulationRules.kMaxLeverageCap);
            return true;
        }

        /// <summary>恢复默认监管参数并清空政策（触发 resetRegulation）。</summary>
        public static void ResetRegulation(RegulationState state)
        {
            if (state == null)
            {
                return;
            }

            state.ResetParametersToDefaults();
            state.ActivePolicies.Clear();
            state.SuspendedAssets.Clear();
            state.AutoSuspendedAssets.Clear();
            state.AlertCount = 0;
            state.PolicyDrain = 0d;
            state.SetIpoOpen(true);
        }

        /// <summary>查正在生效的政策。</summary>
        public static ActivePolicy FindActive(RegulationState state, string policyId)
        {
            if (state == null || state.ActivePolicies == null || string.IsNullOrEmpty(policyId))
            {
                return null;
            }

            for (int i = 0; i < state.ActivePolicies.Count; i++)
            {
                ActivePolicy active = state.ActivePolicies[i];
                if (active != null && string.Equals(active.Id, policyId, StringComparison.Ordinal))
                {
                    return active;
                }
            }

            return null;
        }

        /// <summary>
        /// 取某政策的冷却到期日。查独立冷却表（因此政策到期后冷却仍然有效）。
        /// 没有任何记录时返回 int.MinValue。
        /// </summary>
        public static int CooldownUntil(RegulationState state, string policyId)
        {
            if (state == null || state.PolicyCooldowns == null || string.IsNullOrEmpty(policyId))
            {
                return int.MinValue;
            }

            for (int i = 0; i < state.PolicyCooldowns.Count; i++)
            {
                PolicyCooldown cooldown = state.PolicyCooldowns[i];
                if (cooldown != null && string.Equals(cooldown.Id, policyId, StringComparison.Ordinal))
                {
                    return cooldown.UntilDay;
                }
            }

            return int.MinValue;
        }

        /// <summary>写入/刷新一项政策的冷却到期日。</summary>
        public static void SetCooldown(RegulationState state, string policyId, int untilDay)
        {
            if (state == null || string.IsNullOrEmpty(policyId))
            {
                return;
            }

            state.EnsureInitialized();
            for (int i = 0; i < state.PolicyCooldowns.Count; i++)
            {
                PolicyCooldown cooldown = state.PolicyCooldowns[i];
                if (cooldown != null && string.Equals(cooldown.Id, policyId, StringComparison.Ordinal))
                {
                    cooldown.UntilDay = untilDay;
                    return;
                }
            }

            PolicyCooldown added = new PolicyCooldown();
            added.Id = policyId;
            added.UntilDay = untilDay;
            state.PolicyCooldowns.Add(added);
        }

        /// <summary>查停牌条目（手动或自动）。</summary>
        public static SuspendedAssetEntry FindSuspended(RegulationState state, string assetId)
        {
            if (state == null || string.IsNullOrEmpty(assetId))
            {
                return null;
            }

            SuspendedAssetEntry entry = FindIn(state.SuspendedAssets, assetId);
            return entry != null ? entry : FindIn(state.AutoSuspendedAssets, assetId);
        }

        /// <summary>合并后的停牌清单（手动 + 自动）。</summary>
        public static List<SuspendedAssetEntry> SuspendedList(RegulationState state)
        {
            List<SuspendedAssetEntry> list = new List<SuspendedAssetEntry>();
            if (state == null)
            {
                return list;
            }

            state.EnsureInitialized();
            for (int i = 0; i < state.SuspendedAssets.Count; i++)
            {
                list.Add(state.SuspendedAssets[i]);
            }

            for (int i = 0; i < state.AutoSuspendedAssets.Count; i++)
            {
                SuspendedAssetEntry auto = state.AutoSuspendedAssets[i];
                if (FindIn(list, auto.AssetId) == null)
                {
                    list.Add(auto);
                }
            }

            return list;
        }

        private static SuspendedAssetEntry FindIn(List<SuspendedAssetEntry> list, string assetId)
        {
            if (list == null)
            {
                return null;
            }

            for (int i = 0; i < list.Count; i++)
            {
                SuspendedAssetEntry entry = list[i];
                if (entry != null && string.Equals(entry.AssetId, assetId, StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return null;
        }
    }
}
