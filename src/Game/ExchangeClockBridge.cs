using FinanceExchange.Domain;
using Game.Simulation;
using System;

namespace FinanceExchange
{
    /// <summary>
    /// 游戏时钟 → 领域层的**唯一桥**（契约 §八 v1.3）。
    ///
    /// ==== 为什么需要这个文件（玩家反馈「交易无法连接游戏时钟」）====
    /// 修复前，时钟只由 `FinanceExchangeRuntimeSystem.OnUpdate` 在**拍的中段**推入：
    /// <list type="number">
    /// <item><description>`m_TimeSystem.GetCurrentDateTime()` 抛异常 ⇒ 整个 OnUpdate 提前 return
    ///   （时钟一格都推不进去，市场功能连带静默失效）；</description></item>
    /// <item><description>`tickIndex == m_LastTickIndex` 的去重 return 在推时钟**之前**；</description></item>
    /// <item><description>`LoadCity` ⇒ `ResetAll` 会把 `s_ClockReady` 复位，但复位与下一次推入
    ///   隔着好几步，任何一步出问题就永久停在「未连接」；</description></item>
    /// <item><description>`SystemUpdatePhase.GameSimulation` 在**暂停**时不走，而面板随时能打开
    ///   ⇒ 一暂停就显示「未连接游戏时钟」。</description></item>
    /// </list>
    ///
    /// 本桥的做法：
    /// * **无条件、幂等**：模拟拍（GameSimulation）与界面拍（UIUpdate）**都**调用它，
    ///   因此暂停、首拍前、ResetAll 之后都能立刻恢复；
    /// * **三级时钟源**（拿不到就降级，**绝不静默失效**）：
    ///   ① `TimeSystem.GetCurrentDateTime()`（精确）；
    ///   ② `TimeSystem.normalizedTime`（一天内进度 0..1 ⇒ 分钟；星期按"进度环绕"推进一天）；
    ///   ③ 上一次已知时刻（沿用）；
    /// * 三级都失败 ⇒ `MarkClockUnavailable("<原因>")`，界面显示「时钟不可用：&lt;原因&gt;」；
    /// * **状态变化时**才打一条日志（不是每帧/每 tick）。
    /// </summary>
    internal static class ExchangeClockBridge
    {
        /// <summary>精确时钟的来源名（会原样出现在界面与日志里）。</summary>
        public const string kSourceDateTime = "TimeSystem.GetCurrentDateTime";

        /// <summary>推算时钟的来源名。</summary>
        public const string kSourceNormalizedTime = "TimeSystem.normalizedTime";

        /// <summary>推算时钟（沿用上一次已知时刻）的来源名。</summary>
        public const string kSourceLastKnown = "last-known";

        /// <summary>上一次写日志时的状态签名（**只有状态变化才写**，避免每帧刷屏）。</summary>
        private static string s_LastLoggedSignature = string.Empty;

        /// <summary>
        /// 推算分支自己维护的星期（0=周日 … 6=周六）。精确时钟可用时会被同步成真实星期。
        /// </summary>
        private static int s_InferredDayOfWeek = 1;

        /// <summary>推算分支上一次的分钟数（用于识别"跨零点"）。</summary>
        private static int s_LastInferredMinutes = -1;

        /// <summary>
        /// 把当前游戏时钟推入领域层。**任何时机调用都安全**（幂等）。
        /// </summary>
        /// <param name="timeSystem">游戏时钟源（模拟拍与界面拍共用同一个实例）。</param>
        /// <param name="fillGapOnly">
        /// true ⇒ **只补空缺**：领域层已经有时钟时直接返回，绝不覆盖。
        /// 界面拍（UIUpdate）必须用 true —— 模拟拍才是时钟的权威来源，
        /// 界面拍只负责"暂停 / 首拍前没人推"的那种空档。
        /// </param>
        public static void PushClock(TimeSystem timeSystem, bool fillGapOnly = false)
        {
            if (fillGapOnly && ExchangeStore.IsTradingHoursClockReady)
            {
                return;
            }

            if (timeSystem == null)
            {
                PushUnavailable("TimeSystem 未就绪");
                return;
            }

            DateTime now = default(DateTime);
            bool haveDateTime = false;
            try
            {
                now = timeSystem.GetCurrentDateTime();
                haveDateTime = true;
            }
            catch (Exception)
            {
                // 拿不到 **不等于** 市场可以静默失效 —— 继续走推算分支。
                haveDateTime = false;
            }

            if (haveDateTime)
            {
                int dayOfWeek = (int)now.DayOfWeek;
                int minutes = TradingSessionRules.ToMinutes(now.Hour, now.Minute);

                // 推算分支的锚点跟随真实时钟，保证"降级"时星期不会跳。
                s_InferredDayOfWeek = dayOfWeek;
                s_LastInferredMinutes = minutes;

                ExchangeStore.SetGameClock(dayOfWeek, minutes, false, kSourceDateTime);
                LogIfStateChanged("exact");
                return;
            }

            // ===== 兜底①：一天内进度（不依赖 DateTime）=====
            float normalized = -1f;
            try
            {
                normalized = timeSystem.normalizedTime;
            }
            catch (Exception)
            {
                normalized = -1f;
            }

            if (!float.IsNaN(normalized) && normalized >= 0f && normalized <= 1f)
            {
                int minutes = TradingSessionRules.FromNormalizedTime(normalized);
                s_InferredDayOfWeek = TradingSessionRules.AdvanceDayOfWeekOnWrap(
                    s_InferredDayOfWeek, s_LastInferredMinutes, minutes);
                s_LastInferredMinutes = minutes;

                ExchangeStore.SetGameClock(s_InferredDayOfWeek, minutes, true, kSourceNormalizedTime);
                LogIfStateChanged("inferred(normalizedTime)");
                return;
            }

            // ===== 兜底②：沿用上一次已知时刻（仍然是"可判定的时段"，不是"不可用"）=====
            if (ExchangeStore.IsTradingHoursClockReady)
            {
                ExchangeStore.SetGameClock(
                    ExchangeStore.ClockDayOfWeek,
                    ExchangeStore.ClockMinuteOfDay,
                    true,
                    kSourceLastKnown);
                LogIfStateChanged("inferred(last-known)");
                return;
            }

            PushUnavailable("无法读取 TimeSystem 的日期/时间（GetCurrentDateTime 与 normalizedTime 均不可用）");
        }

        private static void PushUnavailable(string reason)
        {
            ExchangeStore.MarkClockUnavailable(reason);
            LogIfStateChanged("unavailable");
        }

        /// <summary>
        /// 状态发生变化时写一条日志。签名只包含**状态**（就绪/推算/时段/竞价阶段），
        /// 不含分钟数 —— 因此每个游戏日最多十来条，不会刷屏。
        /// </summary>
        private static void LogIfStateChanged(string verdict)
        {
            bool ready = ExchangeStore.IsTradingHoursClockReady;
            bool inferred = ExchangeStore.IsClockInferred;
            int sessionState = ExchangeStore.TradingSessionState;
            int auctionPhase = ExchangeStore.AuctionPhaseState;
            string signature = (ready ? "1" : "0")
                + "|" + (inferred ? "1" : "0")
                + "|" + sessionState.ToString()
                + "|" + auctionPhase.ToString();
            if (string.Equals(signature, s_LastLoggedSignature, StringComparison.Ordinal))
            {
                return;
            }

            s_LastLoggedSignature = signature;
            ModDiagnostics.Info("Clock: " + ExchangeStore.ClockStatusText
                + " | source=" + verdict
                + " | " + ExchangeStore.DescribeTradingSessionForLog("ClockPush", verdict));
        }
    }
}
