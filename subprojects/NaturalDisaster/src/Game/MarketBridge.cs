using NaturalDisaster.Domain;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace NaturalDisaster
{
    /// <summary>
    /// 与主模组 FinanceExchange（天际线金融交易所）的**反射桥接**。
    ///
    /// 为什么不用直接引用：两个模组要能**独立安装、独立更新、任意加载顺序**。
    /// 直接引用主模组程序集会在主模组缺失时抛 TypeLoadException 让本模组整块失效；
    /// 反射桥接在缺失时只是安全降级（界面显示「主模组未连接」）。
    ///
    /// 只读/调用主模组的 **public static 成员**：这些名字是冻结契约，不得改名。
    ///
    /// 关键设计（与 ExchangeBridge 的差异，都是踩坑后的改进）：
    ///   1. **失败不留档**：主模组可能比本模组晚加载（用户随时启用），
    ///      因此解析失败时**不置"已解析"标志**，而是按帧节流重试；
    ///   2. **按参数个数选重载**：`GetMethod(name, flags)` 在存在重载时会抛
    ///      AmbiguousMatchException，这里改成遍历 + 参数个数匹配；
    ///   3. 所有调用都捕获异常并返回失败，**绝不把异常抛进游戏循环**。
    /// </summary>
    internal static class MarketBridge
    {
        private const string kMainAssembly = "FinanceExchange";
        private const string kStoreType = "FinanceExchange.Domain.ExchangeStore";
        private const string kCatalogType = "FinanceExchange.Domain.MarketEventCatalog";
        private const string kDefinitionType = "FinanceExchange.Domain.MarketEventDefinition";
        private const string kSnapshotType = "FinanceExchange.Domain.ExchangeSnapshot";
        private const string kQuoteType = "FinanceExchange.Domain.AssetQuote";

        /// <summary>解析失败后的重试间隔（帧）；主模组晚加载时最多等 ~5 秒。</summary>
        private const int kRetryFrames = 300;

        /// <summary>A009 审查（F4）：重试间隔的 wall-clock 等效值（300 帧 ≈ 5 秒，与 kRetryFrames 同源）。</summary>
        private const int kRetryMilliseconds = 5000;

        // ===== 解析结果 =====
        private static bool s_Resolved;
        private static int s_NextRetryTick;

        private static MethodInfo s_TriggerMarketEvent;
        private static MethodInfo s_TriggerCustomMarketEvent;
        private static MethodInfo s_CurrentDayIndexGetter;
        private static MethodInfo s_CatalogAll;

        private static FieldInfo s_DefinitionId;
        private static FieldInfo s_DefinitionMagnitude;
        private static FieldInfo s_DefinitionDuration;
        private static FieldInfo s_DefinitionScope;
        private static FieldInfo s_DefinitionSector;

        // ===== 读取一个可用标的（只有「目录降级链」里的资产级事件才需要）=====
        private static MethodInfo s_BuildSnapshot;
        private static FieldInfo s_SnapshotAssets;
        private static FieldInfo s_QuoteId;
        private static FieldInfo s_QuoteSymbol;

        private static bool s_CatalogApplied;

        /// <summary>主模组是否已连接（<c>TriggerMarketEvent</c> 可解析）。</summary>
        public static bool IsReady
        {
            get
            {
                Resolve(0);
                return s_TriggerMarketEvent != null;
            }
        }

        /// <summary>主模组是否提供参数化自定义事件入口（决定降级链走哪一支）。</summary>
        public static bool CustomEventReady
        {
            get
            {
                Resolve(0);
                return s_TriggerCustomMarketEvent != null;
            }
        }

        /// <summary>契约风格的能力探测（界面/日志用）。</summary>
        public static bool Supports(string memberName)
        {
            Resolve(0);
            if (string.Equals(memberName, "TriggerMarketEvent", StringComparison.Ordinal))
            {
                return s_TriggerMarketEvent != null;
            }

            if (string.Equals(memberName, "TriggerCustomMarketEvent", StringComparison.Ordinal))
            {
                return s_TriggerCustomMarketEvent != null;
            }

            if (string.Equals(memberName, "CurrentDayIndex", StringComparison.Ordinal))
            {
                return s_CurrentDayIndexGetter != null;
            }

            if (string.Equals(memberName, "MarketEventCatalog", StringComparison.Ordinal))
            {
                return s_CatalogAll != null;
            }

            return false;
        }

        /// <summary>
        /// 主模组当前的游戏日序号（与它自己的突发事件调度同一来源）。
        /// 主模组未连接时返回 <paramref name="fallback"/>。
        /// </summary>
        public static int CurrentDayIndex(int fallback)
        {
            Resolve(0);
            if (s_CurrentDayIndexGetter == null)
            {
                return fallback;
            }

            try
            {
                object value = s_CurrentDayIndexGetter.Invoke(null, null);
                return value is int ? (int)value : fallback;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: CurrentDayIndex failed: " + RootMessage(exception));
                return fallback;
            }
        }

        /// <summary>
        /// 尝试用**自定义**事件打一次精确冲击。
        /// 返回 false 时 <paramref name="error"/> 会说明原因；调用方据此把它记进公示记录，
        /// **不要**再退化成别的通道（避免同一场灾害被计两次冲击）。
        /// </summary>
        public static bool TryTriggerCustomEvent(MarketShockPlan plan, int dayIndex, out string error)
        {
            error = string.Empty;
            Resolve(0);

            if (plan == null)
            {
                error = "计划为空";
                return false;
            }

            if (s_TriggerCustomMarketEvent == null)
            {
                error = "主模组未连接（缺少 TriggerCustomMarketEvent）";
                return false;
            }

            try
            {
                object[] args = new object[]
                {
                    plan.Scope == null ? string.Empty : plan.Scope,
                    plan.TargetId == null ? string.Empty : plan.TargetId,
                    plan.Direction,
                    plan.MagnitudePercent,
                    plan.DurationDays,
                    plan.NameZh == null ? string.Empty : plan.NameZh,
                    plan.NameEn == null ? string.Empty : plan.NameEn,
                    dayIndex
                };

                object result = s_TriggerCustomMarketEvent.Invoke(null, args);
                bool ok = result is bool && (bool)result;
                if (!ok)
                {
                    error = "主模组拒绝了这次冲击（作用域/目标/幅度/时长不合法，或命中了 0 个标的，或同时生效的突发事件已达上限）";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "TriggerCustomMarketEvent 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 尝试用主模组**目录**事件下发（降级通道）。
        /// </summary>
        public static bool TryTriggerCatalogEvent(string definitionId, string targetId, int dayIndex, out string error)
        {
            error = string.Empty;
            Resolve(0);

            if (string.IsNullOrEmpty(definitionId))
            {
                error = "目录事件 id 为空";
                return false;
            }

            if (s_TriggerMarketEvent == null)
            {
                error = "主模组未连接（缺少 TriggerMarketEvent）";
                return false;
            }

            try
            {
                object[] args = new object[] { definitionId, targetId == null ? string.Empty : targetId, dayIndex };
                object result = s_TriggerMarketEvent.Invoke(null, args);
                bool ok = result is bool && (bool)result;
                if (!ok)
                {
                    error = "主模组拒绝了该目录事件（未知 id / 需要标的 / 已达同时生效上限）";
                }

                return ok;
            }
            catch (Exception exception)
            {
                error = "TriggerMarketEvent 调用失败：" + RootMessage(exception);
                ModDiagnostics.InfoThrottled("Bridge: " + error);
                return false;
            }
        }

        /// <summary>
        /// 用主模组**真实的**事件目录刷新本模组的镜像表（读不到就保持内置表）。
        /// 这样公示记录里写出的"目录事件幅度"不会与实际下发值不一致。
        /// </summary>
        public static void RefreshCatalogMirror()
        {
            Resolve(0);
            if (s_CatalogAll == null || s_DefinitionId == null)
            {
                return;
            }

            try
            {
                object catalog = s_CatalogAll.Invoke(null, null);
                Array entries = catalog as Array;
                if (entries == null || entries.Length == 0)
                {
                    return;
                }

                List<MarketCatalogEntry> mirror = new List<MarketCatalogEntry>();
                for (int i = 0; i < entries.Length; i++)
                {
                    object definition = entries.GetValue(i);
                    if (definition == null)
                    {
                        continue;
                    }

                    MarketCatalogEntry entry = new MarketCatalogEntry();
                    entry.Id = s_DefinitionId.GetValue(definition) as string;
                    entry.MagnitudePercent = s_DefinitionMagnitude == null ? 0d : ToDouble(s_DefinitionMagnitude.GetValue(definition));
                    entry.DurationDays = s_DefinitionDuration == null ? 0 : (int)ToDouble(s_DefinitionDuration.GetValue(definition));
                    entry.Scope = s_DefinitionScope == null ? string.Empty : (s_DefinitionScope.GetValue(definition) as string);
                    entry.Sector = s_DefinitionSector == null ? string.Empty : (s_DefinitionSector.GetValue(definition) as string);
                    if (string.IsNullOrEmpty(entry.Id))
                    {
                        continue;
                    }

                    mirror.Add(entry);
                }

                if (mirror.Count > 0)
                {
                    MarketCatalogMirror.ApplyFromBridge(mirror);
                    if (!s_CatalogApplied)
                    {
                        s_CatalogApplied = true;
                        ModDiagnostics.Info("Bridge: catalog mirror refreshed from the main mod (" + mirror.Count + " events)");
                    }
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: catalog refresh failed: " + RootMessage(exception));
            }
        }

        /// <summary>
        /// 读一个可用的标的 id（只给**目录降级链**里的资产级事件用）。
        ///
        /// 自定义事件入口可用时**根本不需要**它；只有在退化到主模组目录、
        /// 且严重度要求资产级事件（`mine_disaster`）时才会用到。
        /// 读不到就返回 false —— 那种情况下计划器会跳过资产级那一档，
        /// 改用全市场事件（不会硬塞一个空标的）。
        /// </summary>
        public static bool TryReadAssetTarget(out string assetId, out string symbol)
        {
            assetId = string.Empty;
            symbol = string.Empty;

            Resolve(0);
            if (s_BuildSnapshot == null || s_SnapshotAssets == null || s_QuoteId == null)
            {
                return false;
            }

            try
            {
                object snapshot = s_BuildSnapshot.Invoke(null, null);
                if (snapshot == null)
                {
                    return false;
                }

                object assetsObject = s_SnapshotAssets.GetValue(snapshot);
                IEnumerable assets = assetsObject as IEnumerable;
                if (assets == null)
                {
                    return false;
                }

                int guard = 0;
                foreach (object quote in assets)
                {
                    guard += 1;
                    if (guard > 512)
                    {
                        break;
                    }

                    if (quote == null)
                    {
                        continue;
                    }

                    string id = s_QuoteId.GetValue(quote) as string;
                    if (string.IsNullOrEmpty(id))
                    {
                        continue;
                    }

                    assetId = id;
                    symbol = s_QuoteSymbol == null ? string.Empty : (s_QuoteSymbol.GetValue(quote) as string);
                    return !string.IsNullOrEmpty(assetId);
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: asset target read failed: " + RootMessage(exception));
            }

            return false;
        }

        // =====================================================================
        // 反射基础设施
        // =====================================================================

        /// <summary>
        /// 解析目标成员。成功即固化；失败时按帧节流重试（主模组可能稍后才加载）。
        /// </summary>
        private static void Resolve(int frame)
        {
            if (s_Resolved)
            {
                return;
            }

            // A009 审查（F4）：旧节流条件 `frame != 0 && frame < s_NextRetryFrame` 对全部公共入口
            // 恒为假（调用方全部传 0）⇒ 主模组缺失时每 tick 都会做全程序集枚举扫描
            //（每秒 2-3 欠 GetAssemblies + 逐程序集 GetName 分配）。改为 wall-clock 节流，
            // 间隔与 kRetryFrames 同源（5 秒）；接口与调用方保持不变。
            int now = Environment.TickCount;
            if (s_NextRetryTick != 0 && now - s_NextRetryTick < 0)
            {
                return;
            }

            s_NextRetryTick = now + kRetryMilliseconds;

            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly assembly = assemblies[i];
                    if (!string.Equals(assembly.GetName().Name, kMainAssembly, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Type storeType = assembly.GetType(kStoreType, false);
                    if (storeType == null)
                    {
                        return;
                    }

                    const BindingFlags kPublicStatic = BindingFlags.Public | BindingFlags.Static;

                    s_TriggerMarketEvent = FindMethod(storeType, "TriggerMarketEvent", 3);
                    s_TriggerCustomMarketEvent = FindMethod(storeType, "TriggerCustomMarketEvent", 8);

                    PropertyInfo dayIndexProperty = storeType.GetProperty("CurrentDayIndex", kPublicStatic);
                    if (dayIndexProperty != null && dayIndexProperty.GetGetMethod() != null)
                    {
                        s_CurrentDayIndexGetter = dayIndexProperty.GetGetMethod();
                    }

                    Type catalogType = assembly.GetType(kCatalogType, false);
                    if (catalogType != null)
                    {
                        s_CatalogAll = FindMethod(catalogType, "All", 0);
                    }

                    Type definitionType = assembly.GetType(kDefinitionType, false);
                    if (definitionType != null)
                    {
                        const BindingFlags kPublicInstance = BindingFlags.Public | BindingFlags.Instance;
                        s_DefinitionId = definitionType.GetField("Id", kPublicInstance);
                        s_DefinitionMagnitude = definitionType.GetField("MagnitudePercent", kPublicInstance);
                        s_DefinitionDuration = definitionType.GetField("DurationDays", kPublicInstance);
                        s_DefinitionScope = definitionType.GetField("Scope", kPublicInstance);
                        s_DefinitionSector = definitionType.GetField("Sector", kPublicInstance);
                    }

                    // 标的读取（只给「目录降级链」的资产级事件用）：
                    // 全部走主模组已冻结的公开成员 —— BuildSnapshot → Assets[i].Id / .Symbol。
                    s_BuildSnapshot = FindMethod(storeType, "BuildSnapshot", 0);
                    Type snapshotType = assembly.GetType(kSnapshotType, false);
                    Type quoteType = assembly.GetType(kQuoteType, false);
                    if (snapshotType != null)
                    {
                        s_SnapshotAssets = snapshotType.GetField("Assets", BindingFlags.Public | BindingFlags.Instance);
                    }

                    if (quoteType != null)
                    {
                        s_QuoteId = quoteType.GetField("Id", BindingFlags.Public | BindingFlags.Instance);
                        s_QuoteSymbol = quoteType.GetField("Symbol", BindingFlags.Public | BindingFlags.Instance);
                    }

                    // 只有真正拿到下发入口才算解析成功；否则下一轮继续重试。
                    if (s_TriggerMarketEvent != null || s_TriggerCustomMarketEvent != null)
                    {
                        s_Resolved = true;
                        ModDiagnostics.Info("Bridge: main mod resolved (catalog="
                            + (s_TriggerMarketEvent != null ? "yes" : "no")
                            + ", custom=" + (s_TriggerCustomMarketEvent != null ? "yes" : "no")
                            + ", dayIndex=" + (s_CurrentDayIndexGetter != null ? "yes" : "no") + ")");
                    }

                    return;
                }
            }
            catch (Exception exception)
            {
                // 忽略：桥接失败等价于"主模组不可用"。
                ModDiagnostics.InfoThrottled("Bridge resolve failed: " + RootMessage(exception));
            }
        }

        /// <summary>
        /// 按**参数个数**找方法：主模组可能有重载，直接 <c>GetMethod(name, flags)</c>
        /// 会抛 AmbiguousMatchException（那把整个桥接就打瘫了）。
        /// </summary>
        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null || string.IsNullOrEmpty(name))
            {
                return null;
            }

            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                if (!string.Equals(method.Name, name, StringComparison.Ordinal))
                {
                    continue;
                }

                if (method.GetParameters().Length == parameterCount)
                {
                    return method;
                }
            }

            return null;
        }

        private static double ToDouble(object value)
        {
            if (value == null)
            {
                return 0d;
            }

            try
            {
                return Convert.ToDouble(value);
            }
            catch
            {
                return 0d;
            }
        }

        private static string RootMessage(Exception exception)
        {
            if (exception == null)
            {
                return string.Empty;
            }

            Exception inner = exception is TargetInvocationException && exception.InnerException != null
                ? exception.InnerException
                : exception;
            return inner.GetType().Name + ": " + inner.Message;
        }
    }
}
