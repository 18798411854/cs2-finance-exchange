using System;

namespace ExchangeBuilding.Domain
{
    /// <summary>
    /// 领域层的诊断日志出口（与自然灾害模组同款）。
    /// 领域层不依赖 Unity 与游戏程序集，由游戏层在启动时把日志实现挂到 <see cref="Sink"/>。
    /// </summary>
    public static class ModDiagnostics
    {
        public static Action<string> Sink;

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

        public static void InfoThrottled(string message)
        {
            if (s_Budget <= 0)
            {
                return;
            }

            s_Budget -= 1;
            Info(message);
        }

        /// <summary>不受预算限制的告警（探针的关键结论必须留痕）。</summary>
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
