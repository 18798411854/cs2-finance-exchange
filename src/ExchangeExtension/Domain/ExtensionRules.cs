using System;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// 纯计算规则。**不依赖任何游戏类型**，因此可以直接单测。
    ///
    /// 需求落地时，把这里的占位规则替换成真正的业务规则即可；
    /// 保持"规则与状态分离"能让绝大多数逻辑无需启动游戏就能验证。
    /// </summary>
    public static class ExtensionRules
    {
        /// <summary>把数值夹到 [min, max]；min &gt; max 时自动交换。</summary>
        public static double Clamp(double value, double min, double max)
        {
            if (min > max)
            {
                double swap = min;
                min = max;
                max = swap;
            }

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

        /// <summary>
        /// 对原始输入做指数平滑：smoothing 为 0 时完全沿用上一次的值，
        /// 为 1 时完全采用本次输入。越接近 0 越平滑。
        /// </summary>
        public static double SmoothDelta(double raw, double smoothing)
        {
            double factor = Clamp(smoothing, 0d, 1d);
            if (double.IsNaN(raw))
            {
                return 0d;
            }

            return raw * factor;
        }

        /// <summary>把增量累积进当前值，并夹在合理区间内避免无限增长。</summary>
        public static double Accumulate(double current, double delta)
        {
            double next = (double.IsNaN(current) ? 0d : current) + (double.IsNaN(delta) ? 0d : delta);
            return Clamp(next, -1000000d, 1000000d);
        }

        /// <summary>把数值归一化到 [0, 1]，供界面画进度条 / 条形图使用。</summary>
        public static double Normalize(double value, double min, double max)
        {
            if (min > max)
            {
                double swap = min;
                min = max;
                max = swap;
            }

            double span = max - min;
            if (span <= 0.0000001d)
            {
                return 0d;
            }

            return Clamp((value - min) / span, 0d, 1d);
        }

        /// <summary>“是/否”的稳定判定，避免浮点抖动导致界面状态闪烁。</summary>
        public static bool IsActive(double value, double threshold)
        {
            if (double.IsNaN(value))
            {
                return false;
            }

            return value >= threshold;
        }
    }
}
