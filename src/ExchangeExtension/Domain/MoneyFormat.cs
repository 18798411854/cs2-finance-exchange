using System;
using System.Globalization;
using System.Text;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// **货币标识的单一事实来源**（契约 §十三 v1.7）。
    ///
    /// 背景：子项目过去完全没有货币前缀（界面上把金额渲染成裸数字 `1234.56`），
    /// 玩家要求统一成 **`$`** 前缀（前缀、无空格、负号在前，例如 `$1,234.56` / `-$1,234.56`）。
    ///
    /// ⚠️ 注意：**不做**全局字符串替换 —— `Cr` 是常见词根（`Criminal` / `Crackdown` /
    /// `Create` / `scroll`…），无脑替换会误伤代码。这里只提供**金额格式化**的收敛点：
    /// C# 侧一律走 <see cref="Format"/>；界面侧的对应常量见
    /// `ui\src\extension\format.ts` 的 `CURRENCY_SYMBOL`，并由 `tools\verify-contract.cmd`
    /// **强制校验两侧一致**（不一致直接 FAIL）。
    /// </summary>
    public static class MoneyFormat
    {
        /// <summary>货币符号（**唯一来源**）：前缀、无空格。</summary>
        public const string Symbol = "$";

        /// <summary>千分位分组（手写，不依赖区域设置；与界面 format.ts 同口径）。</summary>
        public static string GroupThousands(double value)
        {
            double safe = double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
            bool negative = safe < 0d;
            string fixedText = Math.Abs(safe).ToString("0.00", CultureInfo.InvariantCulture);
            int dot = fixedText.IndexOf('.');
            string intPart = dot >= 0 ? fixedText.Substring(0, dot) : fixedText;
            string fracPart = dot >= 0 ? fixedText.Substring(dot) : string.Empty;

            StringBuilder grouped = new StringBuilder(intPart.Length + 4);
            for (int i = 0; i < intPart.Length; i++)
            {
                if (i > 0 && (intPart.Length - i) % 3 == 0)
                {
                    grouped.Append(',');
                }

                grouped.Append(intPart[i]);
            }

            return (negative ? "-" : string.Empty) + grouped.ToString() + fracPart;
        }

        /// <summary>
        /// **金额格式化**：`$1,234.56`；负数写成 `-$1,234.56`（符号前缀、无空格）。
        /// 分组与两位小数口径与界面完全一致。
        /// </summary>
        public static string Format(double value)
        {
            double safe = double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
            if (safe < 0d)
            {
                return "-" + Symbol + GroupThousands(Math.Abs(safe));
            }

            return Symbol + GroupThousands(safe);
        }

        /// <summary>带正负号的金额（用于流入/流出这类需要显式方向的场合）：`+$1,234.56` / `-$1,234.56`。</summary>
        public static string FormatSigned(double value)
        {
            double safe = double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
            return (safe >= 0d ? "+" : "-") + Symbol + GroupThousands(Math.Abs(safe));
        }
    }
}
