using Colossal.Localization;
using FinanceExchange.ExchangeExtension.Domain;
using Game.SceneFlow;
using Game.UI;
using System;
using System.Reflection;
using System.Text;
using Unity.Entities;

namespace FinanceExchange.ExchangeExtension
{
    /// <summary>
    /// 实体显示名解析（市民名与公司名），**优雅降级**是硬要求：
    /// 取不到名字也绝不能抛异常、绝不阻塞游戏循环。
    ///
    /// <para>
    /// **上一轮的教训**：旧实现用 <c>Type.GetType("Game.UI.NameSystem")</c> 找类型，
    /// 而 <c>Type.GetType(string)</c> 只会在**调用方程序集与 mscorlib** 里找，
    /// 不会去 Game.dll 里找 —— 所以它永远返回 null，日志里就是
    /// <c>getName=False nameType=False localize=False</c>，公司名因此全部走了生成名。
    /// </para>
    ///
    /// <para>
    /// **本轮的修法**：Game.dll 已经是被引用的程序集，直接走强类型调用，
    /// 不再有"找类型"这一步：
    /// <code>
    /// Game.UI.NameSystem nameSystem = world.GetExistingSystemManaged&lt;Game.UI.NameSystem&gt;();
    /// Game.UI.NameSystem.Name name = nameSystem.GetName(entity, false);   // public
    /// </code>
    /// 只有 <c>Name</c> 的三个字段（m_NameType / m_NameID / m_NameArgs）是 private，
    /// 用编译期已知的 <c>typeof(Game.UI.NameSystem.Name)</c> 做一次反射即可。
    /// </para>
    ///
    /// <para>
    /// 本地化走强类型的 <c>GameManager.instance.localizationManager.activeDictionary</c>
    /// （<c>ActivityDictionary.TryGetValue</c>），同样不再需要反射找类型。
    /// </para>
    ///
    /// 因此本类现在是「直接链路」：**市民名与公司名走的是同一条链路**。
    /// 取不到时由调用方降级（市民 →「市民 #N」、公司 → 稳定的生成名）。
    /// </summary>
    internal static class LocalizationResolver
    {
        private static bool s_Resolved;
        private static FieldInfo s_NameTypeField;
        private static FieldInfo s_NameIdField;
        private static FieldInfo s_NameArgsField;

        /// <summary>最多只输出几次解析失败诊断，避免刷屏。</summary>
        private static int s_Diagnostics = 6;

        /// <summary>Formatted 样例诊断是否已经打过（整个会话只打一条）。</summary>
        private static bool s_FormattedSampleLogged;

        /// <summary>诊断计数（供运行时系统打印"直接链路是否可用"）。</summary>
        public static bool DirectLinkAvailable
        {
            get
            {
                Resolve();
                return s_NameIdField != null;
            }
        }

        /// <summary>
        /// 解析市民显示名。取不到时返回 null（调用方降级为「市民 #N」）。
        ///
        /// **与公司名共用同一条链路**（<see cref="TryResolveName"/> → <c>Compose</c> → <c>TryFormat</c>），
        /// 因此具名占位符的成对匹配逻辑对两者完全一致。
        /// </summary>
        public static string TryResolveCitizenName(World world, Entity entity, int entityIndex)
        {
            string name = TryResolveName(world, entity);
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            // 节流输出，便于在日志里直接核对"姓·名"顺序。
            ModDiagnostics.InfoThrottled("Citizen name resolved: "
                + FinancialLawRules.CitizenIdFor(entityIndex) + " = " + name);

            return name;
        }

        /// <summary>
        /// 解析公司显示名。取不到时返回 null（调用方降级为稳定的生成名）。
        /// </summary>
        public static string TryResolveCompanyName(World world, Entity entity, int entityIndex, string sector)
        {
            string name = TryResolveName(world, entity);
            return string.IsNullOrEmpty(name) ? null : name;
        }

        private static string TryResolveName(World world, Entity entity)
        {
            try
            {
                Resolve();

                if (world == null || !world.IsCreated || entity == Entity.Null)
                {
                    return null;
                }

                NameSystem nameSystem = GetNameSystem(world);
                if (nameSystem == null)
                {
                    WarnOnce("NameSystem unavailable");
                    return null;
                }

                NameSystem.Name name = nameSystem.GetName(entity, false);
                return Compose(name);
            }
            catch (Exception exception)
            {
                WarnOnce("Name resolve skipped: " + exception.GetType().Name + ": " + exception.Message);
                return null;
            }
        }

        /// <summary>取已创建（或现场创建）的 NameSystem。</summary>
        private static NameSystem GetNameSystem(World world)
        {
            try
            {
                return world.GetExistingSystemManaged<NameSystem>();
            }
            catch (Exception)
            {
                // 未创建时 GetExistingSystemManaged 会抛异常，改用 GetOrCreate。
            }

            try
            {
                return world.GetOrCreateSystemManaged<NameSystem>();
            }
            catch (Exception exception)
            {
                WarnOnce("NameSystem creation skipped: " + exception.Message);
                return null;
            }
        }

        /// <summary>把 <c>Name</c> 结构翻成显示字符串。</summary>
        private static string Compose(NameSystem.Name name)
        {
            string nameId = s_NameIdField == null ? null : s_NameIdField.GetValue(name) as string;
            if (string.IsNullOrEmpty(nameId))
            {
                return null;
            }

            string nameType = "Localized";
            if (s_NameTypeField != null)
            {
                object rawType = s_NameTypeField.GetValue(name);
                if (rawType != null)
                {
                    nameType = rawType.ToString();
                }
            }

            if (string.Equals(nameType, "Custom", StringComparison.Ordinal))
            {
                // Custom：m_NameID 本身就是名字（不需要查词典）。
                return nameId;
            }

            string localized;
            bool found = TryLocalize(nameId, out localized);

            if (string.Equals(nameType, "Formatted", StringComparison.Ordinal))
            {
                string format = found && !string.IsNullOrEmpty(localized) ? localized : nameId;
                string formatted = TryFormat(format, name);
                if (!string.IsNullOrEmpty(formatted))
                {
                    return formatted;
                }
            }

            if (found && !string.IsNullOrEmpty(localized))
            {
                return localized;
            }

            // 词典里没有这个 ID：ID 通常仍是可读的英文标识，比生成名更有信息量，
            // 但为了避免界面出现乱码般的 key，只在看起来像普通单词时采用。
            return LooksReadable(nameId) ? nameId : null;
        }

        /// <summary>
        /// 格式化名（<c>m_NameArgs</c> 里也是本地化 ID，逐个先本地化）。
        ///
        /// **不再依赖 <c>string.Format</c>**：CS2 本地化格式串用的是具名占位符
        /// （<c>{NAME}</c> 之类），.NET 的 <c>string.Format</c> 会抛
        /// "Input string was not in a correct format" —— 这正是过去每次公司扫描都刷
        /// <c>Formatted name skipped</c>、然后一路回退成生成名的原因。
        /// 现在交给纯函数 <see cref="NameFormatRules.Format"/> 做三档降级，
        /// **只要格式串非空就一定返回可读文本**（最差是去掉占位符的文本），
        /// 因此不会再因为格式化失败而回退成「本区第 N 家…企业」。
        /// </summary>
        private static string TryFormat(string format, NameSystem.Name name)
        {
            if (string.IsNullOrEmpty(format))
            {
                return null;
            }

            try
            {
                string[] args = s_NameArgsField == null ? null : s_NameArgsField.GetValue(name) as string[];

                string[] names = null;
                string[] values;

                if (args == null || args.Length == 0)
                {
                    values = new string[0];
                }
                else if (IsNameValuePairList(format, args))
                {
                    // CS2 的真实形状：m_NameArgs = [ 占位符名, 值, 占位符名, 值, ... ]
                    // （实测 format="{LAST_NAME}·{FIRST_NAME}"，
                    //   args = ["LAST_NAME","皮尔森","FIRST_NAME","奥菲利亚"]）
                    // 必须按名字查表，否则姓·名会错位。
                    int pairs = args.Length / 2;
                    names = new string[pairs];
                    values = new string[pairs];
                    for (int i = 0; i < pairs; i++)
                    {
                        names[i] = args[i * 2];
                        values[i] = Localize(args[i * 2 + 1]);
                    }
                }
                else
                {
                    values = new string[args.Length];
                    for (int i = 0; i < args.Length; i++)
                    {
                        values[i] = Localize(args[i]);
                    }
                }

                LogFormattedSample(format, args, values);

                string formatted = names != null
                    ? NameFormatRules.FormatNamed(format, names, values)
                    : NameFormatRules.Format(format, values);

                // 节流输出解析结果，便于在日志里直接核对"姓·名"顺序是否真的对了。
                ModDiagnostics.InfoThrottled("Formatted name resolved: \"" + formatted
                    + "\" from format=\"" + format + "\" pairs=" + (names != null));

                return formatted;
            }
            catch (Exception exception)
            {
                // 连反射/本地化都炸了：退化成"去掉占位符的可读文本"，绝不返回 null。
                WarnOnce("Formatted name degraded: " + exception.Message);
                return NameFormatRules.StripPlaceholders(format);
            }
        }

        /// <summary>本地化一个 ID；查不到就用原样。</summary>
        private static string Localize(string id)
        {
            string localized;
            if (TryLocalize(id, out localized) && !string.IsNullOrEmpty(localized))
            {
                return localized;
            }

            return id;
        }

        /// <summary>
        /// 判断 <c>m_NameArgs</c> 是不是「占位符名 → 值」成对排列。
        ///
        /// 判据（比"偶数位像标识符"更强，避免误判）：
        /// <list type="number">
        /// <item><description>长度为偶数且 ≥ 2；</description></item>
        /// <item><description>**偶数位**（0/2/4…）看起来都是占位符名（标识符形状，且本身不被词典翻译 ——
        /// 名字像 <c>LAST_NAME</c> 这种 key，值才是被翻译出来的中文）；</description></item>
        /// <item><description>**至少有一个**偶数位真的出现在格式串的 <c>{...}</c> 占位符里
        /// （这一条最关键：它证明"偶数位是名字"而不是普通参数）。</description></item>
        /// </list>
        /// 不满足时按"扁平参数列表"处理（向后兼容）。
        /// </summary>
        private static bool IsNameValuePairList(string format, string[] args)
        {
            if (args == null || args.Length < 2 || (args.Length % 2) != 0)
            {
                return false;
            }

            bool anyMatchesFormat = false;

            for (int i = 0; i < args.Length; i += 2)
            {
                string raw = args[i];
                if (string.IsNullOrEmpty(raw) || !NameFormatRules.LooksLikePlaceholder(raw))
                {
                    return false;
                }

                // 占位符名本身应当是词典里的"键"，不该被翻译出来。
                string localized;
                if (TryLocalize(raw, out localized) && !string.IsNullOrEmpty(localized)
                    && !string.Equals(localized, raw, StringComparison.Ordinal))
                {
                    return false;
                }

                if (FormatMentionsPlaceholder(format, raw))
                {
                    anyMatchesFormat = true;
                }
            }

            return anyMatchesFormat;
        }

        /// <summary>格式串里是否有 <c>{NAME}</c>／<c>{$NAME}</c> 这样名为 <paramref name="name"/> 的占位符。</summary>
        private static bool FormatMentionsPlaceholder(string format, string name)
        {
            if (string.IsNullOrEmpty(format) || string.IsNullOrEmpty(name))
            {
                return false;
            }

            string braced = "{" + name + "}";
            if (format.IndexOf(braced, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            string dollar = "{$" + name + "}";
            return format.IndexOf(dollar, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// **一次性**样例诊断：把 Formatted 名的原始格式串与参数逐字打出来，
        /// 用来确认 CS2 的占位符到底是 <c>{0}</c>、<c>{NAME}</c>、<c>{$NAME}</c> 还是别的语法。
        /// 整个会话最多打一条，避免刷屏。
        /// </summary>
        private static void LogFormattedSample(string format, string[] args, string[] values)
        {
            if (s_FormattedSampleLogged)
            {
                return;
            }

            s_FormattedSampleLogged = true;

            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("Formatted sample: format=\"");
                builder.Append(format);
                builder.Append("\" placeholders=");
                builder.Append(CountPlaceholders(format));
                builder.Append(" args.Length=");
                builder.Append(args == null ? 0 : args.Length);

                for (int i = 0; i < (args == null ? 0 : args.Length); i++)
                {
                    builder.Append(" | arg[");
                    builder.Append(i);
                    builder.Append("] raw=\"");
                    builder.Append(args[i]);
                    builder.Append("\" localized=\"");
                    builder.Append(i < values.Length ? values[i] : string.Empty);
                    builder.Append("\"");
                }

                ModDiagnostics.Info(builder.ToString());
            }
            catch (Exception)
            {
                // 诊断本身绝不能影响取名。
            }
        }

        private static int CountPlaceholders(string format)
        {
            if (string.IsNullOrEmpty(format))
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < format.Length; i++)
            {
                if (format[i] == '{' && (i + 1 >= format.Length || format[i + 1] != '{'))
                {
                    count += 1;
                }
            }

            return count;
        }

        /// <summary>查本地化词典（强类型链路，不再反射找类型）。</summary>
        private static bool TryLocalize(string id, out string value)
        {
            value = null;

            try
            {
                GameManager manager = GameManager.instance;
                if (manager == null)
                {
                    return false;
                }

                LocalizationManager localization = manager.localizationManager;
                if (localization == null)
                {
                    return false;
                }

                LocalizationDictionary dictionary = localization.activeDictionary;
                if (dictionary == null)
                {
                    return false;
                }

                return dictionary.TryGetValue(id, out value) && !string.IsNullOrEmpty(value);
            }
            catch (Exception exception)
            {
                WarnOnce("Localization lookup skipped: " + exception.Message);
                return false;
            }
        }

        /// <summary>粗略判断一个本地化 ID 是否"看起来像普通单词"（避免界面出现怪 key）。</summary>
        private static bool LooksReadable(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 48)
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')
                    || (c >= '0' && c <= '9') || c == ' ' || c == '-' || c == '_' || c == '\'';
                if (!ok)
                {
                    return false;
                }
            }

            return true;
        }

        private static void WarnOnce(string message)
        {
            if (s_Diagnostics <= 0)
            {
                return;
            }

            s_Diagnostics -= 1;
            ModDiagnostics.InfoThrottled(message);
        }

        private static void Resolve()
        {
            if (s_Resolved)
            {
                return;
            }

            s_Resolved = true;

            try
            {
                // typeof(...) 是编译期解析，不存在"找不到程序集"的问题
                // （这正是旧实现 Type.GetType("Game.UI.NameSystem") 失败的原因）。
                Type nameType = typeof(NameSystem.Name);
                s_NameTypeField = nameType.GetField("m_NameType", BindingFlags.Instance | BindingFlags.NonPublic);
                s_NameIdField = nameType.GetField("m_NameID", BindingFlags.Instance | BindingFlags.NonPublic);
                s_NameArgsField = nameType.GetField("m_NameArgs", BindingFlags.Instance | BindingFlags.NonPublic);

                ModDiagnostics.InfoThrottled(string.Format(
                    "LocalizationResolver (direct link): nameType={0} nameId={1} nameArgs={2}",
                    s_NameTypeField != null,
                    s_NameIdField != null,
                    s_NameArgsField != null));
            }
            catch (Exception exception)
            {
                WarnOnce("LocalizationResolver resolve failed: " + exception.Message);
            }
        }
    }
}
