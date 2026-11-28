using System;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster.Domain
{
    /// <summary>触发模式（随机开关是**独立**于总开关的第二个闸门）。</summary>
    public static class DisasterMode
    {
        /// <summary>只允许玩家手动触发（默认）。</summary>
        public const string Manual = "manual";

        /// <summary>随机 + 手动。</summary>
        public const string Random = "random";

        public static string Normalize(string mode)
        {
            if (string.Equals(mode, Random, StringComparison.Ordinal))
            {
                return Random;
            }

            return Manual;
        }
    }

    /// <summary>一次触发的判定结果（为什么被拒也要能显示给玩家）。</summary>
    public sealed class TriggerVerdict
    {
        public bool Allowed;
        public string ReasonZh;
        public string ReasonEn;

        public static TriggerVerdict Ok()
        {
            TriggerVerdict verdict = new TriggerVerdict();
            verdict.Allowed = true;
            verdict.ReasonZh = string.Empty;
            verdict.ReasonEn = string.Empty;
            return verdict;
        }

        public static TriggerVerdict Deny(string reasonZh, string reasonEn)
        {
            TriggerVerdict verdict = new TriggerVerdict();
            verdict.Allowed = false;
            verdict.ReasonZh = reasonZh;
            verdict.ReasonEn = reasonEn;
            return verdict;
        }
    }

    /// <summary>调度的输入（全部来自游戏层或设置，纯数据 ⇒ 可离线单测）。</summary>
    public sealed class ScheduleInputs
    {
        public int DayIndex;
        public int Frame;

        /// <summary>总开关。</summary>
        public bool Enabled;

        /// <summary>随机模式开关 + 模式字符串。</summary>
        public string Mode = DisasterMode.Manual;

        /// <summary>每游戏日的随机触发概率（%）。</summary>
        public double ChancePercentPerDay = 12d;

        /// <summary>每游戏日触发总上限（含手动）。</summary>
        public int DailyLimit = 3;

        /// <summary>每游戏日手动触发上限。</summary>
        public int ManualDailyLimit = 2;

        /// <summary>每游戏日随机触发上限。</summary>
        public int RandomDailyLimit = 1;

        /// <summary>两次**随机**触发之间的最小间隔（游戏日）。</summary>
        public int RandomMinIntervalDays = 2;

        /// <summary>手动触发的最小间隔**帧数**（防连点刷屏；默认 300 帧 ≈ 5 游戏秒）。</summary>
        public int ManualCooldownFrames = 300;

        /// <summary>游戏自身**正在生效**的灾害事件数（气象现象 / 燃烧中 / 被淹没）。</summary>
        public int ActiveGameDisasters;

        /// <summary>地图设置是否允许自然灾害。</summary>
        public bool MapAllowsDisasters = true;

        /// <summary>是否覆盖地图设置（默认关）。</summary>
        public bool OverrideMapSetting;

        /// <summary>当前是否处于"覆盖地图设置"的生效状态（= !MapAllowsDisasters &amp;&amp; OverrideMapSetting）。</summary>
        public bool IsOverridingMapSetting()
        {
            return !MapAllowsDisasters && OverrideMapSetting;
        }
    }

    /// <summary>
    /// 随机调度与节流规则（**纯函数**）。
    ///
    /// 节流要解决的三个真实问题：
    ///   1. 游戏**自己**也会随机生成灾害（<c>WeatherHazardSystem</c> 按气候掷骰）。
    ///      如果我们再叠一场，城市会被连续打击成"灾荒" ⇒ 检测到游戏自身灾害在生效时**跳过随机掷骰**；
    ///   2. 玩家可以手动连点 ⇒ 手动触发有**帧冷却** + 每日上限；
    ///   3. 同一天既有随机又有手动 ⇒ 三个独立上限（总 / 手动 / 随机）+ 随机最小间隔。
    ///
    /// 掷骰由存档里的种子驱动（<see cref="DisasterRandom.Derive"/>），
    /// 因此读档**不会**刷新结果（照抄主模组 MarketEventState 的确定性种子设计）。
    /// </summary>
    public static class DisasterScheduler
    {
        /// <summary>手动触发的判定。</summary>
        public static TriggerVerdict CanTriggerManually(SchedulerState state, ScheduleInputs inputs)
        {
            if (!inputs.Enabled)
            {
                return TriggerVerdict.Deny("灾害系统总开关已关闭。", "The disaster system master switch is off.");
            }

            if (!inputs.MapAllowsDisasters && !inputs.OverrideMapSetting)
            {
                return TriggerVerdict.Deny(
                    "本地图创建时关闭了自然灾害；如需手动触发，请在设置里打开「即使地图禁用灾害也允许手动触发」。",
                    "This map was created with natural disasters disabled. Enable 'allow manual triggers even when the map disables disasters' to override.");
            }

            SchedulerState day = RollDay(state, inputs.DayIndex);

            if (day.TriggersToday >= inputs.DailyLimit)
            {
                return TriggerVerdict.Deny(
                    "今日触发总数已达上限（" + inputs.DailyLimit + " 次）。",
                    "Daily trigger cap reached (" + inputs.DailyLimit + ").");
            }

            if (day.ManualToday >= inputs.ManualDailyLimit)
            {
                return TriggerVerdict.Deny(
                    "今日手动触发已达上限（" + inputs.ManualDailyLimit + " 次）。",
                    "Manual trigger cap reached for today (" + inputs.ManualDailyLimit + ").");
            }

            if (inputs.ManualCooldownFrames > 0 && state.LastTriggerFrame >= 0)
            {
                int elapsed = inputs.Frame - state.LastTriggerFrame;
                // 帧号回绕（读档 / 新城市）时 elapsed 会是负数，此时视为已冷却。
                if (elapsed >= 0 && elapsed < inputs.ManualCooldownFrames)
                {
                    int wait = inputs.ManualCooldownFrames - elapsed;
                    return TriggerVerdict.Deny(
                        "冷却中，请等待约 " + FramesToSeconds(wait) + " 秒。",
                        "Cooling down, about " + FramesToSeconds(wait) + " more second(s).");
                }
            }

            return TriggerVerdict.Ok();
        }

        /// <summary>本 tick 是否该掷一次随机骰。</summary>
        public static TriggerVerdict CanRollRandom(SchedulerState state, ScheduleInputs inputs)
        {
            if (!inputs.Enabled)
            {
                return TriggerVerdict.Deny("总开关已关闭。", "Master switch off.");
            }

            if (!string.Equals(DisasterMode.Normalize(inputs.Mode), DisasterMode.Random, StringComparison.Ordinal))
            {
                return TriggerVerdict.Deny("随机模式未开启。", "Random mode is off.");
            }

            if (!inputs.MapAllowsDisasters && !inputs.OverrideMapSetting)
            {
                return TriggerVerdict.Deny("地图禁用了自然灾害。", "The map disables natural disasters.");
            }

            if (inputs.ActiveGameDisasters > 0)
            {
                return TriggerVerdict.Deny(
                    "游戏自身已有 " + inputs.ActiveGameDisasters + " 场灾害在生效，本轮不叠加。",
                    "The game already has " + inputs.ActiveGameDisasters + " active disaster(s); skipping this roll.");
            }

            SchedulerState day = RollDay(state, inputs.DayIndex);

            if (day.LastRoll >= 0d)
            {
                return TriggerVerdict.Deny("今日已经掷过骰。", "Today's random roll has already been used.");
            }

            if (day.TriggersToday >= inputs.DailyLimit)
            {
                return TriggerVerdict.Deny("今日总数已达上限。", "Daily total cap reached.");
            }

            if (day.RandomToday >= inputs.RandomDailyLimit)
            {
                return TriggerVerdict.Deny(
                    "今日随机触发已达上限（" + inputs.RandomDailyLimit + " 次）。",
                    "Random trigger cap reached for today (" + inputs.RandomDailyLimit + ").");
            }

            if (inputs.RandomMinIntervalDays > 0 && state.LastTriggerDay >= 0)
            {
                int gap = inputs.DayIndex - state.LastTriggerDay;
                if (gap >= 0 && gap < inputs.RandomMinIntervalDays)
                {
                    return TriggerVerdict.Deny(
                        "距离上次触发的间隔不足（" + inputs.RandomMinIntervalDays + " 游戏日）。",
                        "Minimum interval between triggers not reached (" + inputs.RandomMinIntervalDays + " game day(s)).");
                }
            }

            return TriggerVerdict.Ok();
        }

        /// <summary>
        /// 掷骰：返回 true 表示当天要触发一场随机灾害；每个游戏日只应调用一次。
        /// <paramref name="rollSink"/> 输出掷出的点数（界面/日志用）。
        /// </summary>
        public static bool RollRandom(SchedulerState state, double chancePercentPerDay, out double rollSink)
        {
            rollSink = DisasterRandom.Derive(state.Seed, state.RollCounter);
            state.RollCounter += 1;
            state.LastRoll = rollSink;

            double chance = DisasterRules.Clamp(chancePercentPerDay, 0d, 100d) / 100d;
            return rollSink < chance;
        }

        /// <summary>把「每游戏日概率」折算成「每 tick 概率」用的显示文本（界面提示）。</summary>
        public static string DescribeChance(double chancePercentPerDay)
        {
            double chance = DisasterRules.Clamp(chancePercentPerDay, 0d, 100d);
            return chance.ToString("0.#") + "% / game day";
        }

        /// <summary>距离上次触发还差几天冷却（0 = 无冷却）。</summary>
        public static int CooldownDaysRemaining(SchedulerState state, ScheduleInputs inputs)
        {
            if (state.LastTriggerDay < 0 || inputs.RandomMinIntervalDays <= 0)
            {
                return 0;
            }

            int gap = inputs.DayIndex - state.LastTriggerDay;
            if (gap < 0)
            {
                return 0;
            }

            int remaining = inputs.RandomMinIntervalDays - gap;
            return remaining > 0 ? remaining : 0;
        }

        /// <summary>把状态推进到指定游戏日：跨天时清零当日计数。</summary>
        public static SchedulerState RollDay(SchedulerState state, int dayIndex)
        {
            if (state.CurrentDay != dayIndex)
            {
                state.CurrentDay = dayIndex;
                state.TriggersToday = 0;
                state.ManualToday = 0;
                state.RandomToday = 0;
                state.LastRoll = -1d;
            }

            return state;
        }

        /// <summary>记录一次成功触发（手动或随机）。</summary>
        public static void MarkTriggered(SchedulerState state, int dayIndex, int frame, bool manual)
        {
            RollDay(state, dayIndex);
            state.TriggersToday += 1;
            if (manual)
            {
                state.ManualToday += 1;
            }
            else
            {
                state.RandomToday += 1;
            }

            state.LastTriggerDay = dayIndex;
            state.LastTriggerFrame = frame;
            state.TotalTriggered += 1;
        }

        /// <summary>
        /// 从可用灾害里确定性地挑一个（同一种子 + 同一计数器 ⇒ 同一结果，读档不刷新）。
        /// <paramref name="availableCount"/> 为 0 时返回 -1。
        /// </summary>
        public static int PickIndex(SchedulerState state, int availableCount)
        {
            if (availableCount <= 0)
            {
                return -1;
            }

            int index = (int)(DisasterRandom.Derive(state.Seed, state.RollCounter) * availableCount);
            if (index < 0) { index = 0; }
            if (index >= availableCount) { index = availableCount - 1; }
            return index;
        }

        /// <summary>
        /// 从可用定义里确定性挑一个，并尊重「随机模式优先真实灾害」的偏好：
        /// 真实灾害可用比例越高，越优先真实项（模拟项只在真实项不可用时兜底）。
        /// </summary>
        public static DisasterDefinition PickDefinition(SchedulerState state, List<DisasterDefinition> available, out double rollSink)
        {
            rollSink = 0d;
            if (available == null || available.Count == 0)
            {
                return null;
            }

            List<DisasterDefinition> realOnes = new List<DisasterDefinition>();
            for (int i = 0; i < available.Count; i++)
            {
                if (available[i] != null && !available[i].Simulated)
                {
                    realOnes.Add(available[i]);
                }
            }

            double roll = DisasterRandom.Derive(state.Seed, state.RollCounter + 7919);
            rollSink = roll;

            List<DisasterDefinition> pool = available;
            // 75% 的掷骰落在真实灾害池里（真实项存在时）；其余落在全体池里，
            // 这样模拟灾害仍然会出现，但不会喧宾夺主。
            if (realOnes.Count > 0 && roll >= 0.25d)
            {
                pool = realOnes;
            }

            int index = (int)(DisasterRandom.Derive(state.Seed, state.RollCounter) * pool.Count);
            if (index < 0) { index = 0; }
            if (index >= pool.Count) { index = pool.Count - 1; }
            return pool[index];
        }

        private static string FramesToSeconds(int frames)
        {
            if (frames <= 0)
            {
                return "0";
            }

            double seconds = frames / 60d;
            return seconds.ToString("0.#");
        }
    }
}
