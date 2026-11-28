using System;

namespace FinanceExchange.NaturalDisaster.Domain
{
    /// <summary>
    /// 严重度档位（1..4）。**这是唯一的强度刻度**：
    /// 影响半径、目标数、市场冲击幅度与持续时长全部由它派生，
    /// 分别由 <see cref="DisasterRules.RadiusFor"/> / <see cref="DisasterRules.TargetsFor"/> /
    /// <see cref="DisasterRules.MagnitudeFor"/> / <see cref="DisasterRules.DurationFor"/> 计算。
    ///
    /// 为什么只有 4 档：玩家在 cohtml 面板里只能用按钮选档（原生 range 拖不动），
    /// 档位太多按钮会挤爆；4 档刚好覆盖 轻微 / 中等 / 严重 / 灾难。
    /// </summary>
    public static class DisasterSeverity
    {
        public const int Light = 1;
        public const int Moderate = 2;
        public const int Severe = 3;
        public const int Catastrophic = 4;

        public const int Min = Light;
        public const int Max = Catastrophic;

        /// <summary>全部档位（界面按顺序渲染按钮）。</summary>
        public static int[] All()
        {
            return new int[] { Light, Moderate, Severe, Catastrophic };
        }

        public static bool IsValid(int severity)
        {
            return severity >= Min && severity <= Max;
        }

        public static string LabelZh(int severity)
        {
            if (severity == Light) { return "轻微"; }
            if (severity == Moderate) { return "中等"; }
            if (severity == Severe) { return "严重"; }
            if (severity == Catastrophic) { return "灾难"; }
            return "未知";
        }

        public static string LabelEn(int severity)
        {
            if (severity == Light) { return "Light"; }
            if (severity == Moderate) { return "Moderate"; }
            if (severity == Severe) { return "Severe"; }
            if (severity == Catastrophic) { return "Catastrophic"; }
            return "Unknown";
        }
    }

    /// <summary>
    /// 领域层的确定性伪随机数：xorshift32。
    ///
    /// 为什么要自己写：随机模式的掷骰**必须由存档里的种子驱动**
    /// （照抄主模组 MarketEventState 的教训 —— 用 UnityEngine.Random 或
    /// 时间做种子会让玩家读档刷灾害），而且领域层不能依赖游戏程序集。
    /// </summary>
    public sealed class DisasterRandom
    {
        private uint m_State;

        public DisasterRandom(int seed)
        {
            // 0 会让 xorshift 永远停在 0，因此强制成非零常数。
            m_State = seed == 0 ? 0x9E3779B9u : (uint)seed;
        }

        /// <summary>下一个 32 位无符号整数。</summary>
        public uint NextUInt()
        {
            uint x = m_State;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            m_State = x;
            return x;
        }

        /// <summary>[0,1) 区间的浮点数。</summary>
        public double NextDouble()
        {
            return (NextUInt() & 0x00FFFFFFu) / 16777216d;
        }

        /// <summary>[0,count) 区间的整数；count &lt;= 0 时返回 0。</summary>
        public int NextInt(int count)
        {
            if (count <= 0)
            {
                return 0;
            }

            return (int)(NextUInt() % (uint)count);
        }

        /// <summary>从种子与计数器派生一个稳定随机数（不改变本实例状态）。</summary>
        public static double Derive(int seed, int counter)
        {
            unchecked
            {
                // 全部运算在 uint 域内完成：0x85EBCA6B 超过 int.MaxValue，
                // 直接写 int 字面量会被编译器提升成 long（C# 5 下会编译失败）。
                uint mixed = (uint)seed ^ ((uint)counter * 0x85EBCA6Bu);
                DisasterRandom random = new DisasterRandom((int)mixed);
                return random.NextDouble();
            }
        }
    }

    /// <summary>
    /// 灾害数值规则（**纯函数，全部可在离线单测里断言**）。
    ///
    /// 设计原则：所有强度都从一个刻度（严重度）派生，且**上界写死**，
    /// 避免出现「灾难级地震一次摧毁整座城」这种会毁掉存档体验的参数。
    /// </summary>
    public static class DisasterRules
    {
        /// <summary>1 格 ≈ 8 世界单位（CS2 的格宽），用于把半径折算成格数给界面显示。</summary>
        public const double UnitsPerCell = 8d;

        /// <summary>安全钳制：NaN 取上限，lo &gt; hi 时自动交换。</summary>
        public static double Clamp(double value, double low, double high)
        {
            if (low > high)
            {
                double swap = low;
                low = high;
                high = swap;
            }

            if (double.IsNaN(value))
            {
                return low;
            }

            if (value < low) { return low; }
            if (value > high) { return high; }
            return value;
        }

        /// <summary>整数钳制。</summary>
        public static int ClampInt(int value, int low, int high)
        {
            if (low > high)
            {
                int swap = low;
                low = high;
                high = swap;
            }

            if (value < low) { return low; }
            if (value > high) { return high; }
            return value;
        }

        /// <summary>严重度 → 半径倍数（1.0 / 1.5 / 2.1 / 2.8）。</summary>
        public static double RadiusMultiplier(int severity)
        {
            int level = Normalize(severity);
            if (level == DisasterSeverity.Light) { return 1.0d; }
            if (level == DisasterSeverity.Moderate) { return 1.5d; }
            if (level == DisasterSeverity.Severe) { return 2.1d; }
            return 2.8d;
        }

        /// <summary>严重度 → 目标数倍数（1.0 / 1.6 / 2.4 / 3.4）。</summary>
        public static double TargetsMultiplier(int severity)
        {
            int level = Normalize(severity);
            if (level == DisasterSeverity.Light) { return 1.0d; }
            if (level == DisasterSeverity.Moderate) { return 1.6d; }
            if (level == DisasterSeverity.Severe) { return 2.4d; }
            return 3.4d;
        }

        /// <summary>严重度 → 影响半径（世界单位）。半径 0 的灾害（如单点火灾）保持 0。</summary>
        public static double RadiusFor(DisasterDefinition definition, int severity)
        {
            if (definition == null)
            {
                return 0d;
            }

            if (definition.BaseRadius <= 0d)
            {
                return 0d;
            }

            double radius = definition.BaseRadius * RadiusMultiplier(severity);
            // 硬上界：半径不超过 32 格，避免一次覆盖整张地图。
            return Clamp(radius, 0d, 32d * UnitsPerCell);
        }

        /// <summary>严重度 → 目标数（建筑/树木）。</summary>
        public static int TargetsFor(DisasterDefinition definition, int severity)
        {
            if (definition == null)
            {
                return 0;
            }

            double targets = definition.BaseTargets * TargetsMultiplier(severity);
            // 硬上界：单次灾害最多 160 个目标。
            return ClampInt((int)Math.Round(targets, MidpointRounding.AwayFromZero), 1, 160);
        }

        /// <summary>
        /// 严重度 → 市场冲击幅度（%，正数；方向由调用方按灾害是否为利空决定）。
        /// 轻微 6 / 中等 11 / 严重 17 / 灾难 25。**只有自定义事件 API 可用时才能按此精确下发**；
        /// 退化到主模组现有 8 个目录事件时幅度由目录固定，见 <see cref="MarketShockPlanner"/>。
        /// </summary>
        public static double MagnitudeFor(int severity)
        {
            int level = Normalize(severity);
            if (level == DisasterSeverity.Light) { return 6d; }
            if (level == DisasterSeverity.Moderate) { return 11d; }
            if (level == DisasterSeverity.Severe) { return 17d; }
            return 25d;
        }

        /// <summary>严重度 → 市场冲击持续时长（游戏日）：2 / 3 / 4 / 6。</summary>
        public static int DurationFor(int severity)
        {
            int level = Normalize(severity);
            if (level == DisasterSeverity.Light) { return 2; }
            if (level == DisasterSeverity.Moderate) { return 3; }
            if (level == DisasterSeverity.Severe) { return 4; }
            return 6;
        }

        /// <summary>严重度 → 真实事件的持续帧数（60 帧 ≈ 1 游戏秒；再乘 60 得到「游戏分钟」量级）。</summary>
        public static int EventFramesFor(int severity)
        {
            int level = Normalize(severity);
            if (level == DisasterSeverity.Light) { return 60 * 20; }
            if (level == DisasterSeverity.Moderate) { return 60 * 35; }
            if (level == DisasterSeverity.Severe) { return 60 * 55; }
            return 60 * 80;
        }

        /// <summary>把半径折算成格数（界面显示用，保留一位小数）。</summary>
        public static double RadiusInCells(double radius)
        {
            return radius <= 0d ? 0d : radius / UnitsPerCell;
        }

        /// <summary>严重度超标时收敛到合法档位（默认「中等」）。</summary>
        public static int Normalize(int severity)
        {
            if (DisasterSeverity.IsValid(severity))
            {
                return severity;
            }

            if (severity <= 0)
            {
                return DisasterSeverity.Light;
            }

            return DisasterSeverity.Catastrophic;
        }

        /// <summary>
        /// 该灾害在**当前设置**下是否允许造成建筑摧毁。
        ///
        /// 关闭「允许摧毁建筑」时：真实气象/火灾灾害仍然可以触发（火光、损伤由游戏自己决定），
        /// 但**模拟灾害**（地震/陨石/天坑）会退化成一个都不摧毁 —— 因为它们的效果
        /// 完全由我们写进 TargetElement 的目标列表决定，没有别的表现方式。
        /// </summary>
        public static bool AllowsDestruction(DisasterDefinition definition, bool allowDestructionSetting)
        {
            if (definition == null)
            {
                return false;
            }

            if (allowDestructionSetting)
            {
                return true;
            }

            // 真实灾害由游戏自己推进（火会自己烧、龙卷风会自己卷），不受本开关限制。
            return !definition.Simulated;
        }
    }
}
