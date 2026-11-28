using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 交易时段闸门（契约 §八）。**纯函数**，不引用任何游戏类型，写完立刻能在单测里验证。
    ///
    /// ==== 口径声明（README 与界面必须如实标注）====
    /// 1. 这里的"星期"是**由游戏日历映射导出的**（`TimeSystem.GetCurrentDateTime().DayOfWeek`）：
    ///    游戏本身**不模拟"星期"这个社会概念**，周期固定 7 天，**与现实日历、节假日无关**。
    /// 2. 游戏日历是"年 + 年内第几天"，`CreateDateTime` 里的 `AddYears` 进位（闰年）会让
    ///    某一年内第 1 天的星期发生偏移 —— 这是**确定性行为，不是 bug**（同一天读档/回放结果一致）。
    /// 3. **不要用 `TimeSystem.GetTimeOfDay()` 当小时**：它返回的是累计天数（整数部分=天、
    ///    小数部分=当天进度）。本文件的小时/分钟一律由 `GetCurrentDateTime()` 或
    ///    `normalizedTime` 换算得到（见 <see cref="FromNormalizedTime"/>）。
    /// </summary>
    public static class TradingSessionRules
    {
        // ===== 闸门状态 =====
        /// <summary>未启用时段限制。</summary>
        public const int StateDisabled = 0;

        /// <summary>交易中。</summary>
        public const int StateTrading = 1;

        /// <summary>午间休市（上午已收盘、下午未开盘）。</summary>
        public const int StateLunchBreak = 2;

        /// <summary>已收盘（不在任何时段内，且当天不会再开盘）。</summary>
        public const int StateClosed = 3;

        /// <summary>
        /// **遗留枚举值（仅为存档 / 老快照兼容而保留）**：v0.5.5 起「周六周日休市」这条规则已**取消** ——
        /// 周末的每一天都按与工作日**完全相同**的日内时段运行，
        /// 因此 <see cref="Evaluate"/> **永远不会再返回 4**。
        ///
        /// 值 4 保留不动（老存档 / 老 DLL 下发的 `tradingSessionState = 4` 仍可被读取，
        /// 界面按「非交易时段」处理即可）；**不得**把它复用成别的含义。
        /// </summary>
        public const int StateWeekend = 4;

        /// <summary>开盘前（当天还没到第一个时段的开始）。</summary>
        public const int StatePreOpen = 5;

        // ===== 默认时段（契约 §八）=====
        public const int kDefaultMorningStart = 9 * 60 + 15;   // 09:15
        public const int kDefaultMorningEnd = 11 * 60 + 30;    // 11:30
        public const int kDefaultAfternoonStart = 13 * 60;     // 13:00
        public const int kDefaultAfternoonEnd = 15 * 60 + 30;  // 15:30

        /// <summary>把"一天内的分钟数"夹到 [0, 1439]。</summary>
        public static int ClampMinutes(int minutes)
        {
            if (minutes < 0)
            {
                return 0;
            }

            return minutes > 1439 ? 1439 : minutes;
        }

        /// <summary>
        /// 由游戏的"一天内归一化进度"换算成分钟（0..1439）。
        /// `normalizedTime` 是 0..1 的浮点；越界与 NaN 都安全夹取。
        /// </summary>
        public static int FromNormalizedTime(float normalizedTime)
        {
            if (float.IsNaN(normalizedTime) || normalizedTime <= 0f)
            {
                return 0;
            }

            if (normalizedTime >= 1f)
            {
                return 1439;
            }

            return ClampMinutes((int)Math.Floor(normalizedTime * 1440f));
        }

        /// <summary>
        /// 「时钟推算」用：一天内进度**环绕**（前一次 23:59 → 这一次 00:00）时把星期推进一天。
        ///
        /// 只用于 <see cref="FromNormalizedTime"/> 兜底分支 —— 主分支读
        /// `TimeSystem.GetCurrentDateTime()` 的 `DayOfWeek`，不需要推算。
        ///
        /// **已知误差**：两次采样间如果跨过**不止一天**（游戏 3 倍速 + 长时间掉帧），
        /// 只会推进一天 ⇒ 星期会**落后**（时段判定可能把工作日当成周末）。
        /// 因此该分支一律标记"推算值"，且一旦拿回真实 DateTime 立刻回到精确值。
        /// </summary>
        public static int AdvanceDayOfWeekOnWrap(int dayOfWeek, int previousMinutes, int currentMinutes)
        {
            int safeDay = ((dayOfWeek % 7) + 7) % 7;
            if (previousMinutes < 0 || currentMinutes < 0)
            {
                return safeDay;
            }

            if (ClampMinutes(currentMinutes) >= ClampMinutes(previousMinutes))
            {
                return safeDay;
            }

            return (safeDay + 1) % 7;
        }

        /// <summary>
        /// 时钟**绑定状态**的一行文案（界面状态条与日志共用；必须能分辨三态）：
        /// <list type="bullet">
        /// <item><description>已连接：`游戏时钟已连接（TimeSystem.GetCurrentDateTime）`</description></item>
        /// <item><description>推算值：`时钟为推算值（TimeSystem.normalizedTime）` —— **绝不静默**</description></item>
        /// <item><description>不可用：`时钟不可用：&lt;原因&gt;`</description></item>
        /// </list>
        /// </summary>
        public static string DescribeClockSource(
            bool clockReady, bool clockInferred, string source, string unavailableReason)
        {
            if (!clockReady)
            {
                return "时钟不可用："
                    + (string.IsNullOrEmpty(unavailableReason)
                        ? "尚未推入游戏时钟（等待首个模拟拍）"
                        : unavailableReason);
            }

            string text = clockInferred ? "时钟为推算值" : "游戏时钟已连接";
            if (!string.IsNullOrEmpty(source))
            {
                text += "（" + source + "）";
            }

            return text;
        }

        /// <summary>由小时/分钟组装"一天内的分钟数"。</summary>
        public static int ToMinutes(int hour, int minute)
        {
            int h = hour < 0 ? 0 : (hour > 23 ? 23 : hour);
            int m = minute < 0 ? 0 : (minute > 59 ? 59 : minute);
            return h * 60 + m;
        }

        /// <summary>格式化成 HH:mm（纯数字，界面与日志通用）。</summary>
        public static string FormatMinutes(int minutes)
        {
            int safe = ClampMinutes(minutes);
            int hour = safe / 60;
            int minute = safe % 60;
            return (hour < 10 ? "0" : string.Empty) + hour.ToString()
                + ":" + (minute < 10 ? "0" : string.Empty) + minute.ToString();
        }

        /// <summary>
        /// 是否周末（0=周日、6=周六，与 .NET 的 DayOfWeek 取整一致）。
        ///
        /// **遗留辅助函数**：v0.5.5 起「周末休市」规则取消，交易闸门**不再调用它**
        /// （任何 `if (IsWeekend(...)) return StateWeekend` 都已删除）。
        /// 保留仅为老调用方 / 诊断日志的兼容，**不要再拿它挡住交易**。
        /// </summary>
        public static bool IsWeekend(int dayOfWeek)
        {
            return dayOfWeek == 0 || dayOfWeek == 6;
        }

        /// <summary>星期名（中文，供界面与日志）。</summary>
        public static string WeekdayName(int dayOfWeek)
        {
            switch (dayOfWeek)
            {
                case 0: return "周日";
                case 1: return "周一";
                case 2: return "周二";
                case 3: return "周三";
                case 4: return "周四";
                case 5: return "周五";
                case 6: return "周六";
                default: return "未知";
            }
        }

        // ===== 时段包含判定 =====

        /// <summary>分钟是否落在某个时段内（**闭区间**：恰好 09:15 与 11:30 都算在内）。</summary>
        public static bool WithinSession(int minutes, int start, int end)
        {
            if (end < start)
            {
                // 跨零点的时段（允许玩家把夜盘配成 22:00–02:00）。
                return minutes >= start || minutes <= end;
            }

            return minutes >= start && minutes <= end;
        }

        /// <summary>
        /// 是否处于交易中（任一上午/下午时段内）。
        ///
        /// v0.5.5：**星期完全不参与判定** —— 每天都按同一套日内时段运行
        /// （`dayOfWeek` 仅为 API 兼容而保留，任何"周末 ⇒ 休市"的分支都已删除）。
        /// </summary>
        public static bool IsTrading(TradingSessionSettings settings, int dayOfWeek, int minutes)
        {
            if (settings == null || !settings.Enabled)
            {
                // 关闭时段限制 ⇒ **零限制**（永远可以交易）。
                return true;
            }

            int safe = ClampMinutes(minutes);
            if (WithinSession(safe, settings.MorningStart, settings.MorningEnd))
            {
                return true;
            }

            return WithinSession(safe, settings.AfternoonStart, settings.AfternoonEnd);
        }

        /// <summary>闸门状态（见 State* 常量）。</summary>
        /// <summary>Night session (futures only), 21:00 to 02:30 the next calendar day.</summary>
        public const int StateNight = 6;

        /// <summary>Night session start (21:00).</summary>
        public const int kDefaultNightStart = 21 * 60;

        /// <summary>Night session end (02:30, i.e. minutes measured from midnight).</summary>
        public const int kDefaultNightEnd = 150;

        /// <summary>
        /// Contract 29 v1.0: trading state for a specific asset class. Only futures trade in the
        /// night session; stocks and funds keep the day-session rules.
        /// </summary>
        public static int EvaluateForAsset(TradingSessionSettings settings, int dayOfWeek, int minutes, bool isFutures)
        {
            if (settings == null || !settings.Enabled)
            {
                return StateDisabled;
            }

            if (isFutures && IsNightSession(minutes))
            {
                return StateNight;
            }

            return Evaluate(settings, dayOfWeek, minutes);
        }

        /// <summary>True inside the night window (21:00-24:00 or 00:00-02:30).</summary>
        public static bool IsNightSession(int minutes)
        {
            int safe = ClampMinutes(minutes);
            return safe >= kDefaultNightStart || safe < kDefaultNightEnd;
        }

        /// <summary>
        /// Contract 29 v1.0: the trading day a night session belongs to. The night session belongs
        /// to the day it STARTED on, so 02:00 on Monday belongs to Sunday (the previous day).
        ///
        /// v0.5.5：周末不再休市 ⇒ 「上一交易日」就是**自然日的昨天**，不再跳过周六周日
        /// （旧实现把 `周一 02:00` 归到周五、`周日 02:00` 也归到周五，那正是"周末跳日"的残留）。
        /// </summary>
        public static int NightSessionOwnerDay(int dayOfWeek, int minutes)
        {
            if (ClampMinutes(minutes) >= kDefaultNightEnd)
            {
                return dayOfWeek;
            }

            // 02:30 之前属于**前一天**开始的夜盘；跨周同样只退一天（按自然日推进）。
            return ((dayOfWeek - 1) % 7 + 7) % 7;
        }

        public static int Evaluate(TradingSessionSettings settings, int dayOfWeek, int minutes)
        {
            if (settings == null || !settings.Enabled)
            {
                return StateDisabled;
            }

            if (IsTrading(settings, dayOfWeek, minutes))
            {
                return StateTrading;
            }

            int safe = ClampMinutes(minutes);

            // 午休：上午收盘之后、下午开盘之前。
            if (safe > settings.MorningEnd && safe < settings.AfternoonStart)
            {
                return StateLunchBreak;
            }

            // 开盘前：还没到当天最早的那个时段开始。
            int firstStart = FirstStart(settings);
            if (safe < firstStart)
            {
                return StatePreOpen;
            }

            return StateClosed;
        }

        /// <summary>当天最早的开盘时间（用于"开盘前"判定）。</summary>
        public static int FirstStart(TradingSessionSettings settings)
        {
            return settings.MorningStart <= settings.AfternoonStart
                ? settings.MorningStart
                : settings.AfternoonStart;
        }

        // ===== 下一次开盘时间 =====

        /// <summary>
        /// 下一次开盘：**纯计算结果**（不依赖真实日历）。
        ///
        /// 返回值：<c>DayOffset</c>（0=今天、1=明天、2=后天、3=周一…）、
        /// <c>Hour</c>/<c>Minute</c>、以及可直接显示的 <c>Label</c>（如 `"周一 09:15"` / `"13:00"`）。
        ///
        /// 已是交易中（或未启用限制）时返回 `DayOffset = 0` 且 <c>IsOpen = true</c>。
        /// </summary>
        public static NextOpenInfo ComputeNextOpen(TradingSessionSettings settings, int dayOfWeek, int minutes)
        {
            NextOpenInfo info = new NextOpenInfo();
            info.IsOpen = true;
            info.DayOffset = 0;
            info.Hour = 0;
            info.Minute = 0;
            info.Label = string.Empty;

            if (settings == null || !settings.Enabled)
            {
                return info;
            }

            int safe = ClampMinutes(minutes);
            if (IsTrading(settings, dayOfWeek, safe))
            {
                return info;
            }

            info.IsOpen = false;

            for (int dayOffset = 0; dayOffset <= 7; dayOffset++)
            {
                int dow = ((dayOfWeek + dayOffset) % 7 + 7) % 7;

                int candidate = FirstStart(settings);
                if (dayOffset == 0 && candidate <= safe)
                {
                    // 今天的第一个时段已经开始过了 —— 试当天的下一个时段（午休用得上）。
                    int second = SecondStart(settings);
                    if (second > safe)
                    {
                        candidate = second;
                    }
                    else
                    {
                        continue;
                    }
                }

                info.DayOffset = dayOffset;
                info.Hour = candidate / 60;
                info.Minute = candidate % 60;
                info.Label = LabelFor(dayOffset, dow, candidate);
                return info;
            }

            // 理论上到不了这里（每个自然日都有开盘）。
            info.DayOffset = 0;
            info.Hour = FirstStart(settings) / 60;
            info.Minute = FirstStart(settings) % 60;
            info.Label = FormatMinutes(FirstStart(settings));
            return info;
        }

        /// <summary>当天第二个开盘时间（下午时段）。</summary>
        public static int SecondStart(TradingSessionSettings settings)
        {
            return settings.MorningStart <= settings.AfternoonStart
                ? settings.AfternoonStart
                : settings.MorningStart;
        }

        private static string LabelFor(int dayOffset, int dayOfWeek, int minutes)
        {
            string time = FormatMinutes(minutes);
            if (dayOffset == 0)
            {
                return time;
            }

            if (dayOffset == 1)
            {
                return "明日 " + time;
            }

            return WeekdayName(dayOfWeek) + " " + time;
        }

        /// <summary>
        /// 是否应当**打一次**「时钟未就绪」的 warning。
        ///
        /// 背景（玩家实测 bug）：为"开局不误拒单"，时钟未推入时闸门会**静默全放行**，
        /// 结果玩家在限制时段外照样能交易，而界面上什么都看不出来 —— 静默降级必须改成显式。
        /// 纯函数，便于单测（<paramref name="alreadyWarned"/> 由调用方持有）。
        /// </summary>
        public static bool ShouldWarnClockNotReady(bool clockReady, bool alreadyWarned)
        {
            return !clockReady && !alreadyWarned;
        }

        /// <summary>
        /// 时钟/开关的三态文案（**必须把「未连接时钟」与「已关闭限制」区分开**）。
        ///
        /// 这是本次投诉的根源之一：两者过去都显示「不限时段」，玩家无法分辨
        /// "闸门没生效" 与 "我把它关了"。
        ///
        /// v0.5.5：**不再出现任何"周末"口径**（周末休市规则已取消）。
        /// <paramref name="closeOnWeekends"/> 仅为 API / 老调用方兼容而保留，**不参与文案**。
        /// </summary>
        public static string DescribeClockStatus(bool clockReady, bool sessionsEnabled, bool closeOnWeekends)
        {
            if (!clockReady)
            {
                return "未连接游戏时钟（交易时段限制暂不生效）";
            }

            if (!sessionsEnabled)
            {
                return "不限时段";
            }

            return "交易时段：按规则";
        }

        /// <summary>
        /// 面板内一键切换控件的主文案（**必须一眼看出当前处于哪一态**）。
        ///
        /// v0.5.5：周末休市已取消 ⇒ 只剩「按规则」与「不限时段」两态，
        /// 不再有"周末休市 / 周末不休市"的四种组合。
        /// <paramref name="closeOnWeekends"/> 仅为兼容而保留，**不参与文案**。
        /// </summary>
        public static string ToggleLabel(bool sessionsEnabled, bool closeOnWeekends)
        {
            return sessionsEnabled
                ? "交易时段：按规则（09:15–11:30 / 13:00–15:30，每天交易）"
                : "交易时段：不限时段";
        }

        /// <summary>面板内一键切换控件的按钮文案（按下之后会切到哪一态）。</summary>
        public static string ToggleActionLabel(bool sessionsEnabled)
        {
            return sessionsEnabled ? "切换为不限时段" : "切换为按规则";
        }

        /// <summary>
        /// 状态文案（界面状态条直接用）。
        ///
        /// v0.5.5 起状态条**只有三类**（玩家要求）：
        /// <list type="bullet">
        /// <item><description>时钟不可用：&lt;原因&gt;（见 <see cref="DescribeClockSource"/>）</description></item>
        /// <item><description>`非交易时段：午间休市 / 已收盘 / 尚未开盘（下次开盘 HH:MM）`</description></item>
        /// <item><description>`交易中：上午盘 / 下午盘（至 HH:MM）`</description></item>
        /// </list>
        /// 「周末休市」这一类**已彻底删除**：周末的每一天都按同一套日内时段运行。
        /// </summary>
        public static string DescribeState(TradingSessionSettings settings, int dayOfWeek, int minutes)
        {
            int state = Evaluate(settings, dayOfWeek, minutes);
            switch (state)
            {
                case StateTrading:
                    {
                        // 显示当前时段名 + "至几点收盘"：当前处于哪个时段就用哪个时段的结束时间。
                        int safe = ClampMinutes(minutes);
                        bool afternoon = WithinSession(
                            safe, settings.AfternoonStart, settings.AfternoonEnd)
                            && !WithinSession(safe, settings.MorningStart, settings.MorningEnd);
                        return "交易中：" + (afternoon ? "下午盘" : "上午盘")
                            + "（至 "
                            + FormatMinutes(afternoon ? settings.AfternoonEnd : settings.MorningEnd)
                            + "）";
                    }

                case StateLunchBreak:
                    return "非交易时段：午间休市（下次开盘 "
                        + FormatMinutes(settings.AfternoonStart) + "）";

                case StatePreOpen:
                    return "非交易时段：尚未开盘（下次开盘 "
                        + FormatMinutes(FirstStart(settings)) + "）";

                case StateClosed:
                    return "非交易时段：已收盘（下次开盘 "
                        + ComputeNextOpen(settings, dayOfWeek, minutes).Label + "）";

                default:
                    // 关闭时段限制 ⇒ 零限制（没有"周末仍休市"这种例外了）。
                    return "不限时段";
            }
        }

        /// <summary>拒绝下单的原因文案（供界面直接显示，**不静默失败**）。</summary>
        public static string RejectReason(TradingSessionSettings settings, int dayOfWeek, int minutes)
        {
            int state = Evaluate(settings, dayOfWeek, minutes);
            if (state == StateTrading || state == StateDisabled)
            {
                return string.Empty;
            }

            string label = ComputeNextOpen(settings, dayOfWeek, minutes).Label;
            if (state == StateLunchBreak)
            {
                return "Market closed: lunch break (next open " + label + ")";
            }

            return "Market closed: outside trading hours (next open " + label + ")";
        }
    }

    /// <summary>交易时段设置（由主模组设置页填充；纯数据，便于单测）。</summary>
    [Serializable]
    public sealed class TradingSessionSettings
    {
        /// <summary>
        /// 值相等判定（只比**仍然生效**的字段；遗留的 CloseOnWeekends 不参与）。
        /// 用途：设置页每帧都会把设置推过来，值没变就不该重建对象、不该触状态机。
        /// </summary>
        public bool SameAs(TradingSessionSettings other)
        {
            if (other == null)
            {
                return false;
            }

            return Enabled == other.Enabled
                && MorningStart == other.MorningStart
                && MorningEnd == other.MorningEnd
                && AfternoonStart == other.AfternoonStart
                && AfternoonEnd == other.AfternoonEnd;
        }

        /// <summary>总开关「启用交易时段限制」。**默认 true**（玩家明确要求的行为）。</summary>
        public bool Enabled;

        /// <summary>
        /// **遗留字段（不再生效）**：v0.5.5 起「周末休市」规则取消 —— 每天都按同一套日内时段运行。
        ///
        /// 字段保留**只为存档兼容**（老存档 / 老设置文件里这个键仍能被反序列化），
        /// 任何判定（<see cref="TradingSessionRules.IsTrading"/> / <see cref="TradingSessionRules.Evaluate"/>
        /// / <see cref="TradingSessionRules.ComputeNextOpen"/>）都**不再读它**。
        /// </summary>
        public bool CloseOnWeekends;

        public int MorningStart;
        public int MorningEnd;
        public int AfternoonStart;
        public int AfternoonEnd;

        public TradingSessionSettings()
        {
            Enabled = true;
            CloseOnWeekends = false;   // 遗留字段：v0.5.5 起"每天交易"，该值不再生效
            MorningStart = TradingSessionRules.kDefaultMorningStart;
            MorningEnd = TradingSessionRules.kDefaultMorningEnd;
            AfternoonStart = TradingSessionRules.kDefaultAfternoonStart;
            AfternoonEnd = TradingSessionRules.kDefaultAfternoonEnd;
        }

        public TradingSessionSettings Clone()
        {
            return (TradingSessionSettings)MemberwiseClone();
        }

        /// <summary>四项时段参数归一化（越界夹取、起止颠倒则交换）。</summary>
        public void Normalize()
        {
            MorningStart = TradingSessionRules.ClampMinutes(MorningStart);
            MorningEnd = TradingSessionRules.ClampMinutes(MorningEnd);
            AfternoonStart = TradingSessionRules.ClampMinutes(AfternoonStart);
            AfternoonEnd = TradingSessionRules.ClampMinutes(AfternoonEnd);

            if (MorningEnd < MorningStart)
            {
                int swap = MorningStart;
                MorningStart = MorningEnd;
                MorningEnd = swap;
            }

            if (AfternoonEnd < AfternoonStart)
            {
                int swap = AfternoonStart;
                AfternoonStart = AfternoonEnd;
                AfternoonEnd = swap;
            }
        }
    }

    /// <summary>下一次开盘的计算结果。</summary>
    [Serializable]
    public sealed class NextOpenInfo
    {
        /// <summary>是否当前就在交易中（true 时其余字段无意义）。</summary>
        public bool IsOpen;

        /// <summary>距下一次开盘还有几天（0=今天、1=明天…）。</summary>
        public int DayOffset;

        public int Hour;
        public int Minute;

        /// <summary>可直接显示的文案：`"13:00"` / `"明日 09:15"` / `"周一 09:15"`。</summary>
        public string Label;

        public NextOpenInfo()
        {
            Label = string.Empty;
        }
    }
}
