using System;
using System.Text;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// 显示名格式化（**纯函数，可单测**）。
    ///
    /// <para><b>为什么需要它</b>：CS2 的 <c>Game.UI.NameSystem/Name</c> 在
    /// <c>NameType.Formatted</c> 下给出 (formatId, args[])：formatId 是本地化 ID，
    /// args 也是本地化 ID。实测对本地化后的 format 调 <c>string.Format</c> 会抛
    /// <i>"Input string was not in a correct format"</i> —— 这正是 .NET 遇到
    /// <c>{NAME}</c> 这类**具名占位符**时的异常（.NET 只认 <c>{0}</c> 位置占位符）。
    /// 于是公司名解析一路失败、回退成生成名「本区第 N 家…企业」，股票名也就成了生成名。</para>
    ///
    /// <para><b>三档降级，保证永远给出可读文本</b>：
    /// <list type="number">
    /// <item><description>先试 .NET 的 <c>string.Format</c>（<c>{0}</c> 语法，含 <c>{{</c>/<c>}}</c> 转义）；</description></item>
    /// <item><description>失败则**自己解析**占位符：位置型 <c>{0}</c>、具名 <c>{NAME}</c> / <c>{$NAME}</c> /
    /// <c>[NAME]</c>，按出现顺序依次取参数（个数相符时最可靠）；</description></item>
    /// <item><description>仍不可靠（参数不够等）则**去掉占位符**并清理多余空格 ——
    /// 宁可给"去掉占位符的可读文本"，也**绝不**回退成生成名。</description></item>
    /// </list></para>
    /// </summary>
    public static class NameFormatRules
    {
        /// <summary>
        /// **按占位符名匹配**的格式化（CS2 的 <c>m_NameArgs</c> 真实形状）。
        ///
        /// 实测样例（游戏内日志）：
        /// <code>
        /// format="{LAST_NAME}·{FIRST_NAME}"
        /// args   = [ "LAST_NAME", "皮尔森", "FIRST_NAME", "奥菲利亚" ]
        /// </code>
        /// 也就是说 <c>m_NameArgs</c> 是「**占位符名 → 值**」成对排列的，
        /// 因此必须按名字查表，**不能按出现顺序**
        /// （否则会把「皮尔森·奥菲利亚」拼成「奥菲利亚·皮尔森」）。
        /// 查不到该名字时退回"按出现顺序"，仍不行才去掉占位符。
        /// </summary>
        /// <param name="names">占位符名（与 <paramref name="values"/> 等长）。</param>
        /// <param name="values">对应的值（已本地化）。</param>
        public static string FormatNamed(string format, string[] names, string[] values)
        {
            if (string.IsNullOrEmpty(format))
            {
                return string.Empty;
            }

            if (values == null || values.Length == 0)
            {
                return StripPlaceholders(format);
            }

            // 第一档：只有当格式串里全部是位置型占位符时，才交给 .NET 的 string.Format。
            if (format.IndexOf('{') >= 0 && !HasNamedPlaceholder(format))
            {
                try
                {
                    return string.Format(format, ToObjectArray(values));
                }
                catch (Exception)
                {
                    // 落到自己的解析器。
                }
            }

            // 第二档：按名字查表（查不到再按出现顺序）。
            bool reliable;
            string substituted = Substitute(format, names, values, out reliable);
            if (reliable && LooksUsable(substituted))
            {
                return substituted;
            }

            // 第三档：去掉占位符。
            string stripped = StripPlaceholders(format);
            if (LooksUsable(stripped))
            {
                return stripped;
            }

            return substituted;
        }

        /// <summary>格式串里是否含**非纯数字**的占位符（即具名占位符）。</summary>
        public static bool HasNamedPlaceholder(string format)
        {
            if (string.IsNullOrEmpty(format))
            {
                return false;
            }

            int i = 0;
            while (i < format.Length)
            {
                if (format[i] != '{')
                {
                    i += 1;
                    continue;
                }

                if (i + 1 < format.Length && format[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }

                int close = format.IndexOf('}', i + 1);
                if (close < 0)
                {
                    return false;
                }

                string token = format.Substring(i + 1, close - i - 1).Trim();
                if (token.Length > 0 && token[0] == '$')
                {
                    token = token.Substring(1);
                }

                bool allDigits = token.Length > 0;
                for (int k = 0; k < token.Length; k++)
                {
                    if (token[k] < '0' || token[k] > '9')
                    {
                        allDigits = false;
                        break;
                    }
                }

                if (!allDigits)
                {
                    return true;
                }

                i = close + 1;
            }

            return false;
        }

        /// <summary>
        /// 用 <paramref name="args"/> 格式化 <paramref name="format"/>（**按出现顺序**取参）。
        /// 只要 <paramref name="format"/> 非空，返回值就**一定非空**（最差是去掉占位符的文本）。
        /// </summary>
        public static string Format(string format, string[] args)
        {
            if (string.IsNullOrEmpty(format))
            {
                return string.Empty;
            }

            if (args == null || args.Length == 0)
            {
                // 没有参数：直接把占位符去掉，给出可读文本。
                return StripPlaceholders(format);
            }

            // 第一档：.NET 的位置占位符（只有出现 `{` 时才值得交给它，
            // 否则 `[NAME]` 这类方括号占位符会被 string.Format 原样返回）。
            if (format.IndexOf('{') >= 0)
            {
                try
                {
                    return string.Format(format, ToObjectArray(args));
                }
                catch (Exception)
                {
                    // 落到自己的解析器（具名占位符正是走这里）。
                }
            }

            // 第二档：宽松解析。
            bool reliable;
            string substituted = Substitute(format, args, out reliable);
            if (reliable && LooksUsable(substituted))
            {
                return substituted;
            }

            // 第三档：去掉占位符（保留其余可读文本）。
            string stripped = StripPlaceholders(format);
            if (LooksUsable(stripped))
            {
                return stripped;
            }

            // 连去掉占位符都不剩东西：退回宽松替换的结果（至少带了参数）。
            return substituted;
        }

        /// <summary>格式串里是否含可能的占位符（<c>{...}</c> 或 <c>[...]</c>）。</summary>
        public static bool HasPlaceholders(string format)
        {
            if (string.IsNullOrEmpty(format))
            {
                return false;
            }

            return format.IndexOf('{') >= 0 || format.IndexOf('[') >= 0;
        }

        /// <summary>占位符 token 是否"长得像占位符名"（字母/数字/下划线/点/连字符/$）。</summary>
        public static bool LooksLikePlaceholder(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            for (int i = 0; i < token.Length; i++)
            {
                char c = token[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')
                    || (c >= '0' && c <= '9') || c == '_' || c == '.' || c == '-' || c == '$';
                if (!ok)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 去掉所有占位符（<c>{...}</c> 与"像占位符的" <c>[...]</c>），
        /// 处理 <c>{{</c>/<c>}}</c> 转义，并把因此产生的多余空格合并掉。
        /// </summary>
        public static string StripPlaceholders(string format)
        {
            if (string.IsNullOrEmpty(format))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(format.Length);
            int i = 0;
            while (i < format.Length)
            {
                char c = format[i];

                if (c == '{')
                {
                    if (i + 1 < format.Length && format[i + 1] == '{')
                    {
                        sb.Append('{');
                        i += 2;
                        continue;
                    }

                    int close = format.IndexOf('}', i + 1);
                    if (close < 0)
                    {
                        i += 1;
                        continue;
                    }

                    i = close + 1;
                    continue;
                }

                if (c == '}')
                {
                    if (i + 1 < format.Length && format[i + 1] == '}')
                    {
                        sb.Append('}');
                        i += 2;
                        continue;
                    }

                    i += 1;
                    continue;
                }

                if (c == '[')
                {
                    int close = format.IndexOf(']', i + 1);
                    if (close > i + 1 && LooksLikePlaceholder(format.Substring(i + 1, close - i - 1).Trim()))
                    {
                        i = close + 1;
                        continue;
                    }

                    sb.Append(c);
                    i += 1;
                    continue;
                }

                sb.Append(c);
                i += 1;
            }

            return CollapseSpaces(sb.ToString());
        }

        /// <summary>
        /// 自己解析占位符并替换（**按出现顺序**取参）。
        /// <paramref name="reliable"/> 表示"所有占位符都成功取到了参数"。
        /// </summary>
        public static string Substitute(string format, string[] args, out bool reliable)
        {
            return Substitute(format, null, args, out reliable);
        }

        /// <summary>
        /// 自己解析占位符并替换：先按 <paramref name="names"/> **精确查表**，
        /// 查不到再按出现顺序取 <paramref name="values"/>。
        /// <paramref name="reliable"/> 表示"所有占位符都成功取到了值"。
        /// </summary>
        public static string Substitute(
            string format, string[] names, string[] values, out bool reliable)
        {
            reliable = false;
            if (string.IsNullOrEmpty(format))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(format.Length + 16);
            int argCursor = 0;
            int placeholders = 0;
            int replaced = 0;
            int i = 0;

            while (i < format.Length)
            {
                char c = format[i];

                if (c == '{')
                {
                    if (i + 1 < format.Length && format[i + 1] == '{')
                    {
                        sb.Append('{');
                        i += 2;
                        continue;
                    }

                    int close = format.IndexOf('}', i + 1);
                    if (close < 0)
                    {
                        i += 1;
                        continue;
                    }

                    string token = format.Substring(i + 1, close - i - 1).Trim();
                    placeholders += 1;

                    string value;
                    if (TryResolve(token, names, values, ref argCursor, out value))
                    {
                        sb.Append(value);
                        replaced += 1;
                    }

                    i = close + 1;
                    continue;
                }

                if (c == '}')
                {
                    if (i + 1 < format.Length && format[i + 1] == '}')
                    {
                        sb.Append('}');
                        i += 2;
                        continue;
                    }

                    i += 1;
                    continue;
                }

                if (c == '[')
                {
                    int close = format.IndexOf(']', i + 1);
                    if (close > i + 1)
                    {
                        string token = format.Substring(i + 1, close - i - 1).Trim();
                        if (LooksLikePlaceholder(token))
                        {
                            placeholders += 1;
                            string value;
                            if (TryResolve(token, names, values, ref argCursor, out value))
                            {
                                sb.Append(value);
                                replaced += 1;
                            }

                            i = close + 1;
                            continue;
                        }
                    }

                    sb.Append(c);
                    i += 1;
                    continue;
                }

                sb.Append(c);
                i += 1;
            }

            reliable = placeholders > 0 && replaced == placeholders;
            return CollapseSpaces(sb.ToString());
        }

        /// <summary>
        /// 解析一个占位符 token：
        /// <list type="number">
        /// <item><description>纯数字 → 按**下标**取 <paramref name="values"/>；</description></item>
        /// <item><description>具名 → 先在 <paramref name="names"/> 里**精确查表**（大小写不敏感），命中就用同下标的值；</description></item>
        /// <item><description>仍查不到 → 退回"按出现顺序"取下一个值。</description></item>
        /// </list>
        /// 取不到返回 false。
        /// </summary>
        private static bool TryResolve(
            string token, string[] names, string[] values, ref int argCursor, out string value)
        {
            value = null;
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            if (token[0] == '$')
            {
                token = token.Substring(1);
            }

            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            bool allDigits = true;
            for (int i = 0; i < token.Length; i++)
            {
                if (token[i] < '0' || token[i] > '9')
                {
                    allDigits = false;
                    break;
                }
            }

            if (allDigits)
            {
                int index;
                if (int.TryParse(token, out index) && index >= 0 && index < values.Length)
                {
                    argCursor = index + 1;
                    value = values[index];
                    return true;
                }

                return false;
            }

            // 按名字精确查表（CS2 的真实语义：m_NameArgs = [name, value, name, value, ...]）。
            if (names != null)
            {
                for (int i = 0; i < names.Length && i < values.Length; i++)
                {
                    if (string.IsNullOrEmpty(names[i]))
                    {
                        continue;
                    }

                    if (string.Equals(names[i], token, StringComparison.Ordinal)
                        || string.Equals(names[i], token, StringComparison.OrdinalIgnoreCase))
                    {
                        value = values[i];
                        return true;
                    }
                }
            }

            // 查不到名字 → 退回按出现顺序。
            if (argCursor < values.Length)
            {
                value = values[argCursor];
                argCursor += 1;
                return true;
            }

            return false;
        }

        private static object[] ToObjectArray(string[] args)
        {
            object[] values = new object[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                values[i] = args[i] == null ? string.Empty : args[i];
            }

            return values;
        }

        /// <summary>合并多余空格并 trim（占位符被去掉后常留下双空格）。</summary>
        public static string CollapseSpaces(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(value.Length);
            bool lastWasSpace = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool isSpace = c == ' ' || c == '\t';
                if (isSpace)
                {
                    if (lastWasSpace)
                    {
                        continue;
                    }

                    lastWasSpace = true;
                    sb.Append(' ');
                    continue;
                }

                lastWasSpace = false;
                sb.Append(c);
            }

            return sb.ToString().Trim();
        }

        /// <summary>结果是否"有信息量"（不是空的、也不是只剩标点）。</summary>
        public static bool LooksUsable(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsLetterOrDigit(c))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
