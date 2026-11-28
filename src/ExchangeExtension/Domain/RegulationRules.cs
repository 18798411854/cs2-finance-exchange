using System;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// 熔断下发的决策结果（契约 §1 v1.1 的 <c>SetMarketHalted</c>）。
    /// 抽成纯数据 + 纯函数是为了能被单测直接覆盖：
    /// 熔断**判定**在子项目、主模组只是执行方，"什么时候该下发"是最容易被改错的一小块逻辑。
    /// </summary>
    [Serializable]
    public sealed class HaltDispatchDecision
    {
        /// <summary>本次是否应该调用主模组。</summary>
        public bool ShouldSend;

        /// <summary>要下发的熔断状态。</summary>
        public bool Halted;

        /// <summary>下发成功后应重置的对账倒计时。</summary>
        public int ResendCountdown;
    }

    /// <summary>
    /// 监管与通胀的**纯计算规则**。不依赖任何游戏类型，因此可以被
    /// tests\run-domain-tests.cmd 直接编译并单测。
    ///
    /// 通胀口径**逐字**来自 REGULATION-CONTRACT.md §5：
    /// <code>
    /// injected = 主模组累计付给玩家的钱（行情盈亏结算 + 税率加成 + 市民服务费）
    /// drained  = 累计回笼（印花税 + 罚没 + 平准基金回吐）
    /// net      = injected − drained
    /// base     = 城市月度预算收入，保底取 1
    /// index    = 100 × (1 + net / (base × 12))，夹在 [0, 500]
    /// pressure = normalize(index, 100, 300) × 100
    /// level    = &lt;110 温和 / &lt;150 偏高 / &lt;220 严重 / 否则 恶性
    /// </code>
    ///
    /// **注意**：这是「本模组自身注入资金」的通胀度量，不是游戏原生通胀。
    /// 界面必须如实标注，避免误导玩家。
    /// </summary>
    public static class InflationRules
    {
        /// <summary>指数下限。</summary>
        public const double kIndexMin = 0d;

        /// <summary>指数上限。</summary>
        public const double kIndexMax = 500d;

        /// <summary>压力条线性映射的下界（指数 100 = 基准）。</summary>
        public const double kPressureMin = 100d;

        /// <summary>压力条线性映射的上界（指数 300 = 满格）。</summary>
        public const double kPressureMax = 300d;

        /// <summary>分母保底值，避免除零。</summary>
        public const double kBaseFloor = 1d;

        /// <summary>
        /// 累加**正向增量**。RealizedPnl 是累计已实现盈亏、可能为负，
        /// 因此流入只能按「玩家实际收到的钱」累加（契约 §6 的流入口径提醒）。
        /// </summary>
        public static double AccumulatePositiveFlow(double accumulated, double previousSample, double currentSample)
        {
            double delta = Safe(currentSample) - Safe(previousSample);
            if (delta <= 0d)
            {
                return Safe(accumulated);
            }

            return Safe(accumulated) + delta;
        }

        /// <summary>按契约算通胀指数：100 × (1 + net / (base × 12))，夹在 [0, 500]。</summary>
        public static double Index(double injected, double drained, double baseMonthlyIncome)
        {
            double net = Safe(injected) - Safe(drained);
            double denominator = Safe(baseMonthlyIncome);
            if (denominator < kBaseFloor)
            {
                denominator = kBaseFloor;
            }

            double raw = 100d * (1d + net / (denominator * 12d));
            return ExtensionRules.Clamp(raw, kIndexMin, kIndexMax);
        }

        /// <summary>按契约算压力条：normalize(index, 100, 300) × 100。</summary>
        public static double Pressure(double index)
        {
            return ExtensionRules.Normalize(index, kPressureMin, kPressureMax) * 100d;
        }

        /// <summary>按契约取等级文案：&lt;110 温和 / &lt;150 偏高 / &lt;220 严重 / 否则 恶性。</summary>
        public static string LevelFor(double index)
        {
            double value = Safe(index);
            if (value < 110d)
            {
                return "温和";
            }

            if (value < 150d)
            {
                return "偏高";
            }

            if (value < 220d)
            {
                return "严重";
            }

            return "恶性";
        }

        /// <summary>按语言取等级文案（英文界面用）。</summary>
        public static string LevelFor(double index, string language)
        {
            if (!string.Equals(language, "en", StringComparison.OrdinalIgnoreCase))
            {
                return LevelFor(index);
            }

            double value = Safe(index);
            if (value < 110d)
            {
                return "Mild";
            }

            if (value < 150d)
            {
                return "Elevated";
            }

            if (value < 220d)
            {
                return "Severe";
            }

            return "Runaway";
        }

        /// <summary>把 NaN / Infinity 统一当 0，避免脏数据污染指数。</summary>
        public static double Safe(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return 0d;
            }

            return value;
        }
    }

    /// <summary>
    /// 涨跌停 / 停牌 / 熔断的**决策规则**。主模组负责执行，这里负责决策。
    /// </summary>
    public static class RegulationRules
    {
        /// <summary>熔断阈值下限，避免政策把它调到 0 导致永久熔断。</summary>
        public const double kMinCircuitBreakerThreshold = 0.5d;

        /// <summary>熔断阈值上限。</summary>
        public const double kMaxCircuitBreakerThreshold = 90d;

        /// <summary>涨跌停幅度上限（%）。</summary>
        public const double kMaxPriceLimitPercent = 100d;

        /// <summary>印花税上限（%）。</summary>
        public const double kMaxStampDutyPercent = 5d;

        /// <summary>杠杆上限的下限与上限。</summary>
        public const double kMinLeverageCap = 1d;
        public const double kMaxLeverageCap = 200d;

        /// <summary>单笔名义金额超过市场深度的多少倍记一次异常交易警示。</summary>
        public const double kAlertDepthMultiple = 3d;

        /// <summary>价格触及涨停时拒绝买入。</summary>
        public static bool CanBuy(bool suspended, double price, double limitUp, double limitDown)
        {
            if (suspended)
            {
                return false;
            }

            if (limitUp > 0d && price >= limitUp - 0.000001d)
            {
                return false;
            }

            return true;
        }

        /// <summary>价格触及跌停时拒绝卖出。</summary>
        public static bool CanSell(bool suspended, double price, double limitUp, double limitDown)
        {
            if (suspended)
            {
                return false;
            }

            if (limitDown > 0d && price <= limitDown + 0.000001d)
            {
                return false;
            }

            return true;
        }

        /// <summary>把价格夹进 [前收 × (1−limit), 前收 × (1+limit)]。</summary>
        public static double ClampToLimit(double price, double previousClose, double limitPercent)
        {
            double close = InflationRules.Safe(previousClose);
            if (close <= 0d || limitPercent <= 0d)
            {
                return InflationRules.Safe(price);
            }

            double ratio = limitPercent / 100d;
            return ExtensionRules.Clamp(InflationRules.Safe(price), close * (1d - ratio), close * (1d + ratio));
        }

        /// <summary>涨停价。</summary>
        public static double LimitUp(double previousClose, double limitPercent)
        {
            return InflationRules.Safe(previousClose) * (1d + limitPercent / 100d);
        }

        /// <summary>跌停价。</summary>
        public static double LimitDown(double previousClose, double limitPercent)
        {
            return InflationRules.Safe(previousClose) * (1d - limitPercent / 100d);
        }

        /// <summary>
        /// 大盘是否触发熔断：当日跌幅（ChangePercent，负数表示下跌）达到阈值。
        /// 返回触发熔断的跌幅（正数），未触发返回 0。
        /// </summary>
        public static double CircuitBreakerDrop(double indexChangePercent, double threshold)
        {
            double change = InflationRules.Safe(indexChangePercent);
            if (change >= 0d)
            {
                return 0d;
            }

            double drop = -change;
            return drop >= threshold ? drop : 0d;
        }

        /// <summary>单笔名义金额是否构成异常交易警示。</summary>
        public static bool IsAbnormalOrder(double notional, double marketDepth, double alertMultiplier)
        {
            double depth = InflationRules.Safe(marketDepth);
            if (depth <= 0d)
            {
                return false;
            }

            double multiplier = alertMultiplier <= 0d ? 1d : alertMultiplier;
            return InflationRules.Safe(notional) > depth * kAlertDepthMultiple / multiplier;
        }

        /// <summary>按契约 §5 取通胀等级。</summary>
        public static string LevelFor(double index)
        {
            return InflationRules.LevelFor(index);
        }

        // ===== 政策效果叠加 =====

        /// <summary>
        /// **0 = 涨跌停不限制**（界面上的「不限制」预设就是下发 0）。
        ///
        /// 主模组语义：`SetPriceLimitPercent(0)` → `EffectivePriceLimit` 返回 0 →
        /// `LimitUpPrice` / `LimitDownPrice` 返回 ±<c>double.MaxValue</c>，
        /// 也就是**不设限**，**不是**禁止交易或停牌（熔断/停牌是另外两层闸门）。
        /// </summary>
        public static bool IsPriceLimitUnlimited(double percent)
        {
            return InflationRules.Safe(percent) <= 0d;
        }

        /// <summary>把一组政策效果叠加到涨跌停幅度上（0 保持 0，最多夹到 100）。</summary>
        public static double ApplyPriceLimit(double basePercent, PolicyEffect[] effects)
        {
            double value = InflationRules.Safe(basePercent);
            if (value < 0d)
            {
                // 负数才视为非法，回落到契约默认值；0 是合法的"不限制"。
                value = RegulationState.kDefaultPriceLimitPercent;
            }

            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null)
                    {
                        value *= effect.PriceLimitMultiplier <= 0d ? 1d : effect.PriceLimitMultiplier;
                    }
                }
            }

            return ExtensionRules.Clamp(value, 0d, kMaxPriceLimitPercent);
        }

        /// <summary>把一组政策效果叠加到印花税上（先乘后加）。</summary>
        public static double ApplyStampDuty(double basePercent, PolicyEffect[] effects)
        {
            double value = basePercent;
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null)
                    {
                        value *= effect.StampDutyMultiplier <= 0d ? 1d : effect.StampDutyMultiplier;
                        value += effect.StampDutyDelta;
                    }
                }
            }

            return ExtensionRules.Clamp(value, 0d, kMaxStampDutyPercent);
        }

        /// <summary>把一组政策效果叠加到杠杆上限上（先乘后加）。</summary>
        public static double ApplyLeverageCap(double baseCap, PolicyEffect[] effects)
        {
            double value = baseCap;
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null)
                    {
                        value *= effect.LeverageCapMultiplier <= 0d ? 1d : effect.LeverageCapMultiplier;
                        value += effect.LeverageCapDelta;
                    }
                }
            }

            return ExtensionRules.Clamp(value, kMinLeverageCap, kMaxLeverageCap);
        }

        /// <summary>把一组政策效果叠加到熔断阈值上。</summary>
        public static double ApplyCircuitBreakerThreshold(double basePercent, PolicyEffect[] effects)
        {
            double value = basePercent;
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null)
                    {
                        value *= effect.CircuitBreakerMultiplier <= 0d ? 1d : effect.CircuitBreakerMultiplier;
                    }
                }
            }

            return ExtensionRules.Clamp(value, kMinCircuitBreakerThreshold, kMaxCircuitBreakerThreshold);
        }

        /// <summary>
        /// 叠加指数托底强度：正值表示托底，负值表示承压（加息等）。
        /// 各项累加后夹在 [-1, 1]，避免多政策叠加出无意义的大数。
        /// </summary>
        public static double ApplyIndexSupport(PolicyEffect[] effects)
        {
            double value = 0d;
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null)
                    {
                        value += effect.IndexSupport;
                    }
                }
            }

            return ExtensionRules.Clamp(value, -1d, 1d);
        }

        /// <summary>叠加波动率增量。</summary>
        public static double ApplyVolatilityDelta(PolicyEffect[] effects)
        {
            double value = 0d;
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null)
                    {
                        value += effect.VolatilityDelta;
                    }
                }
            }

            return value;
        }

        /// <summary>叠加每个 tick 的资金回笼。</summary>
        public static double ApplyDrainPerTick(PolicyEffect[] effects)
        {
            double value = 0d;
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null && effect.DrainPerTick > 0d)
                    {
                        value += effect.DrainPerTick;
                    }
                }
            }

            return value;
        }

        /// <summary>叠加大额申报限制（取最严格者）。</summary>
        public static double ApplyLargeOrderLimit(PolicyEffect[] effects)
        {
            double value = 1d;
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null && effect.LargeOrderLimit > 0d && effect.LargeOrderLimit < value)
                    {
                        value = effect.LargeOrderLimit;
                    }
                }
            }

            return ExtensionRules.Clamp(value, 0.01d, 1d);
        }

        /// <summary>叠加异常交易警示倍率（取最大者）。</summary>
        public static double ApplyAlertMultiplier(PolicyEffect[] effects)
        {
            double value = 1d;
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect != null && effect.AlertMultiplier > value)
                    {
                        value = effect.AlertMultiplier;
                    }
                }
            }

            return value;
        }

        /// <summary>
        /// IPO 是否开放：以**最后发布**的暂停/恢复政策为准（后发布者覆盖）。
        /// 没有任何 IPO 政策时沿用传入的默认值。
        /// </summary>
        public static bool ResolveIpoOpen(bool current, PolicyEffect[] effects)
        {
            bool open = current;
            if (effects != null)
            {
                // 目录按发布顺序传入，后面的覆盖前面的。
                for (int i = 0; i < effects.Length; i++)
                {
                    PolicyEffect effect = effects[i];
                    if (effect == null)
                    {
                        continue;
                    }

                    if (effect.PauseIpo && !effect.ResumeIpo)
                    {
                        open = false;
                    }
                    else if (effect.ResumeIpo && !effect.PauseIpo)
                    {
                        open = true;
                    }
                }
            }

            return open;
        }

        /// <summary>
        /// 判断本 tick 是否要把熔断状态下发给主模组（契约 §1 v1.1 的 <c>SetMarketHalted</c>）。
        ///
        /// 规则：
        ///   * 状态与"最近一次已下发"不同 → 立即下发（这就是"只在状态变化时调用"）；
        ///   * 状态没变但对账倒计时到点 → 重发一次（防止主模组中途重载后脱节）；
        ///   * 其余情况不下发（省掉高频反射调用）。
        /// </summary>
        /// <param name="lastSentState">最近一次**成功下发**的状态；-1 表示本次会话还没下发过。</param>
        /// <param name="circuitBroken">当前熔断判定结果（由子项目负责）。</param>
        /// <param name="resendCountdown">对账倒计时，&lt;=0 表示到点。</param>
        /// <param name="resendInterval">重发间隔（下发成功后重置为该值）。</param>
        public static HaltDispatchDecision DecideHaltDispatch(
            int lastSentState,
            bool circuitBroken,
            int resendCountdown,
            int resendInterval)
        {
            HaltDispatchDecision decision = new HaltDispatchDecision();
            decision.Halted = circuitBroken;
            decision.ResendCountdown = resendCountdown <= 0 ? 0 : resendCountdown - 1;

            int desired = circuitBroken ? 1 : 0;
            bool stateChanged = lastSentState != desired;
            bool resendDue = resendCountdown <= 0;

            decision.ShouldSend = stateChanged || resendDue;
            if (decision.ShouldSend)
            {
                // 成功后由调用方重置倒计时：这里给出目标值，失败时调用方不用它。
                decision.ResendCountdown = resendInterval <= 0 ? 1 : resendInterval;
            }

            return decision;
        }
    }
}
