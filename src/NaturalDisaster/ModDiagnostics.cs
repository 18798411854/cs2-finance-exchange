using System;

namespace FinanceExchange.NaturalDisaster.Domain
{
    /// <summary>
    /// 领域层的诊断日志出口。
    ///
    /// 领域层不依赖 Unity 与游戏程序集，因此由游戏层在启动时把日志实现挂到 <see cref="Sink"/> 上。
    /// 未挂接时所有诊断输出被静默丢弃。
    /// </summary>
    public static class ModDiagnostics
    {
        /// <summary>日志实现。未挂接时所有诊断输出被静默丢弃。</summary>
        public static Action<string> Sink;

        /// <summary>带节流的诊断输出上限，避免刷屏；<see cref="Reset"/> 可重置。</summary>
        private const int kDefaultBudget = 60;
        private static int s_Budget = kDefaultBudget;

        public static void Info(string message)
        {
            Action<string> sink = Sink;
            if (sink != null && !string.IsNullOrEmpty(message))
            {
                sink(message);
            }
        }

        /// <summary>输出受预算限制的诊断（每个存档周期内最多 <see cref="kDefaultBudget"/> 条）。</summary>
        public static void InfoThrottled(string message)
        {
            if (s_Budget <= 0)
            {
                return;
            }

            s_Budget -= 1;
            Info(message);
        }

        /// <summary>不受预算限制的告警（灾害触发这类必须留痕的事件用它）。</summary>
        public static void Warn(string message)
        {
            Action<string> sink = Sink;
            if (sink != null && !string.IsNullOrEmpty(message))
            {
                sink("WARN " + message);
            }
        }

        public static void Reset()
        {
            s_Budget = kDefaultBudget;
        }
    }
}
