using FinanceExchange.NaturalDisaster.Domain;
using System;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster
{
    /// <summary>
    /// 与主模组 FinanceExchange 的**桥接**（契约 26 v1.0 / merge P2c：**同程序集直调**）。
    ///
    /// 为什么以前用反射：四个模组原本要能**独立安装、独立更新、任意加载顺序**，
    /// 直接引用主模组程序集会在主模组缺失时抛 TypeLoadException 让本模组整块失效，
    /// 因此所有调用都走反射 + 「解析失败就安全降级」。
    ///
    /// 现在四个模组已合并为**同一个程序集**（FinanceExchange）：类型在编译期就能绑定，
    /// 反射的唯一理由（主模组可能不在）随之消失。于是本文件删掉了整套反射基建
    /// （程序集扫描、按参数个数查找方法、按帧重试解析、各类成员缓存），
    /// 全部改成直接调用 `FinanceExchange.Domain.*` 的 public 成员。
    ///
    /// **对外契约一个都没变**：IsReady / CustomEventReady / Supports / CurrentDayIndex /
    /// TryTriggerCustomEvent / TryTriggerCatalogEvent / RefreshCatalogMirror /
    /// TryReadAssetTarget 的签名、返回值与错误字符串全部保留，
    /// 调用方（DisasterApplier / DisasterRuntimeSystem）无需改动。
    ///
    /// 仍然保留的防御：所有跨模块调用都捕获异常并返回失败，**绝不把异常抛进游戏循环**；
    /// 错误字符串沿用旧文案（逻辑上主模组永远在线，这些分支只会在真正异常时命中）。
    /// </summary>
    internal static class MarketBridge
    {
        /// <summary>目录镜像是否已经用主模组真实目录刷新过（只为一次性日志去重）。</summary>
        private static bool s_CatalogApplied;

        /// <summary>
        /// 主模组是否已连接。
        /// 同程序集 ⇒ 编译期即绑定，恒为 true；保留成员是为了冻结对外契约。
        /// </summary>
        public static bool IsReady
        {
            get { return true; }
        }

        /// <summary>
        /// 主模组是否提供参数化自定义事件入口（决定降级链走哪一支）。
        /// 同程序集 ⇒ <c>TriggerCustomMarketEvent</c> 必然存在，恒为 true。
        /// </summary>
        public static bool CustomEventReady
        {
            get { return true; }
        }

        /// <summary>契约风格的能力探测（界面/日志用）。同程序集内所列成员必然存在。</summary>
        public static bool Supports(string memberName)
        {
            if (string.Equals(memberName, "TriggerMarketEvent", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(memberName, "TriggerCustomMarketEvent", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(memberName, "CurrentDayIndex", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(memberName, "MarketEventCatalog", StringComparison.Ordinal))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// 主模组当前的游戏日序号（与它自己的突发事件调度同一来源）。
        /// 直调 <see cref="FinanceExchange.Domain.ExchangeStore.CurrentDayIndex"/>；
        /// <paramref name="fallback"/> 仅在意外异常时返回（签名冻结，不得删除该参数）。
        /// </summary>
        public static int CurrentDayIndex(int fallback)
        {
            try
            {
                return FinanceExchange.Domain.ExchangeStore.CurrentDayIndex;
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

            if (plan == null)
            {
                error = "计划为空";
                return false;
            }

            // Contract 26 v1.0 (merge P2c): same assembly now -- call the store directly, no reflection.
            // The 8-argument shape is unchanged, so every caller keeps working as before.
            try
            {
                bool ok = FinanceExchange.Domain.ExchangeStore.TriggerCustomMarketEvent(
                    plan.Scope == null ? string.Empty : plan.Scope,
                    plan.TargetId == null ? string.Empty : plan.TargetId,
                    plan.Direction,
                    plan.MagnitudePercent,
                    plan.DurationDays,
                    plan.NameZh == null ? string.Empty : plan.NameZh,
                    plan.NameEn == null ? string.Empty : plan.NameEn,
                    dayIndex);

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

            if (string.IsNullOrEmpty(definitionId))
            {
                error = "目录事件 id 为空";
                return false;
            }

            // Contract 26 v1.0 (merge P2c): direct call.
            // FinanceExchange.Domain.ExchangeStore.TriggerMarketEvent(string definitionId, string targetId, int dayIndex)
            try
            {
                bool ok = FinanceExchange.Domain.ExchangeStore.TriggerMarketEvent(
                    definitionId,
                    targetId == null ? string.Empty : targetId,
                    dayIndex);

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
            // Contract 26 v1.0 (merge P2c): direct call.
            // FinanceExchange.Domain.MarketEventCatalog.All() => MarketEventDefinition[]
            try
            {
                FinanceExchange.Domain.MarketEventDefinition[] entries =
                    FinanceExchange.Domain.MarketEventCatalog.All();
                if (entries == null || entries.Length == 0)
                {
                    return;
                }

                List<MarketCatalogEntry> mirror = new List<MarketCatalogEntry>();
                for (int i = 0; i < entries.Length; i++)
                {
                    FinanceExchange.Domain.MarketEventDefinition definition = entries[i];
                    if (definition == null)
                    {
                        continue;
                    }

                    MarketCatalogEntry entry = new MarketCatalogEntry();
                    entry.Id = definition.Id;
                    entry.MagnitudePercent = definition.MagnitudePercent;
                    entry.DurationDays = definition.DurationDays;
                    entry.Scope = definition.Scope == null ? string.Empty : definition.Scope;
                    entry.Sector = definition.Sector == null ? string.Empty : definition.Sector;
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

            // Contract 26 v1.0 (merge P2c): direct call.
            // FinanceExchange.Domain.ExchangeStore.BuildSnapshot() => ExchangeSnapshot
            //   .Assets : List<AssetQuote>，每项有 Id / Symbol 两个 public 字段。
            try
            {
                FinanceExchange.Domain.ExchangeSnapshot snapshot =
                    FinanceExchange.Domain.ExchangeStore.BuildSnapshot();
                if (snapshot == null || snapshot.Assets == null)
                {
                    return false;
                }

                List<FinanceExchange.Domain.AssetQuote> assets = snapshot.Assets;
                int guard = 0;
                for (int i = 0; i < assets.Count; i++)
                {
                    guard += 1;
                    if (guard > 512)
                    {
                        break;
                    }

                    FinanceExchange.Domain.AssetQuote asset = assets[i];
                    if (asset == null)
                    {
                        continue;
                    }

                    string id = asset.Id;
                    if (string.IsNullOrEmpty(id))
                    {
                        continue;
                    }

                    assetId = id;
                    symbol = asset.Symbol == null ? string.Empty : asset.Symbol;
                    return !string.IsNullOrEmpty(assetId);
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: asset target read failed: " + RootMessage(exception));
            }

            return false;
        }

        /// <summary>异常摘要（不再需要拆 TargetInvocationException：调用已不是反射调用）。</summary>
        private static string RootMessage(Exception exception)
        {
            if (exception == null)
            {
                return string.Empty;
            }

            return exception.GetType().Name + ": " + exception.Message;
        }
    }
}
