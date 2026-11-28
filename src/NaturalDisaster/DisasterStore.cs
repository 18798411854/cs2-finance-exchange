using System;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster.Domain
{
    /// <summary>
    /// 领域层唯一的状态容器（界面线程与模拟线程的分界线）。
    ///
    /// 线程约定（照抄 ExchangeExtension 的 ExtensionStore）：
    ///   * 界面线程（cohtml 触发器）只允许调用 <see cref="RequestTrigger"/> /
    ///     <see cref="RequestClearRecords"/> 这类**入队**操作，以及读取
    ///     <see cref="BuildSnapshot"/> 的只读快照；
    ///   * 模拟线程（<c>DisasterRuntimeSystem</c>）负责消费队列、写 ECS、写记录；
    ///   * 所有状态访问都在同一把锁下，因此不存在"界面半读到一半"的问题。
    ///
    /// **绝不把异常抛给调用方**：触发器回调抛异常会打断整个 UI 更新。
    /// </summary>
    public static class DisasterStore
    {
        private static readonly object s_Lock = new object();

        private static DisasterState s_State = new DisasterState();
        private static int s_Revision = 1;
        private static string s_StatusMessage = string.Empty;

        // ===== 桥接状态（主模组）=====
        private static bool s_BridgeReady;
        private static bool s_BridgeCustomApiReady;
        private static bool s_BridgeSectorReady;
        private static string s_BridgeAssetTargetId = string.Empty;
        private static string s_BridgeAssetSymbol = string.Empty;

        // ===== 地图设置与生效状态 =====
        private static bool s_MapAllowsDisasters = true;
        private static bool s_OverrideMapSetting;

        // ===== 游戏侧观测 =====
        private static GameDisasterActivity s_Activity = new GameDisasterActivity();
        private static bool s_ActivityObserved;
        private static string s_PrefabScanText = string.Empty;
        private static int s_PrefabScannedTotal;
        private static int s_PrefabMatchedTotal;
        private static int s_CurrentDay = -1;
        private static Dictionary<string, DisasterAvailability> s_Availability =
            new Dictionary<string, DisasterAvailability>(StringComparer.Ordinal);

        // ===== 设置镜像（由 UI 系统每 tick 抄写）=====
        private static DisasterSettingsView s_Settings = new DisasterSettingsView();

        // ===== 界面 → 模拟线程的请求队列 =====
        private static readonly List<PendingTrigger> s_Pending = new List<PendingTrigger>();
        private static bool s_ClearRecordsRequested;
        private static bool s_RescanRequested;

        /// <summary>状态版本号：任何可见变化都 +1，界面据此决定是否重推快照。</summary>
        public static int Revision
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Revision;
                }
            }
        }

        public static string CityName
        {
            get
            {
                lock (s_Lock)
                {
                    return s_State.CityName;
                }
            }
        }

        /// <summary>主模组是否已连接（快照里也要暴露，界面据此显示"未连接"）。</summary>
        public static bool BridgeReady
        {
            get
            {
                lock (s_Lock)
                {
                    return s_BridgeReady;
                }
            }
        }

        /// <summary>主模组是否提供参数化自定义事件入口（决定降级链走哪一支）。</summary>
        public static bool BridgeCustomApiReady
        {
            get
            {
                lock (s_Lock)
                {
                    return s_BridgeCustomApiReady;
                }
            }
        }

        /// <summary>
        /// 重置为一座新城市的状态。**保留**桥接/扫描结论（它们与城市无关）。
        /// </summary>
        public static void Reset(string cityName)
        {
            lock (s_Lock)
            {
                s_State = new DisasterState();
                s_State.CityName = string.IsNullOrEmpty(cityName) ? "New City" : cityName;
                s_State.EnsureInitialized();
                s_Pending.Clear();
                s_ClearRecordsRequested = false;
                s_StatusMessage = string.Empty;
                s_Revision += 1;
            }

            ModDiagnostics.Reset();
        }

        /// <summary>更新城市名（游戏层在载入存档时调用）。</summary>
        public static void SetCityName(string cityName)
        {
            if (string.IsNullOrEmpty(cityName))
            {
                return;
            }

            lock (s_Lock)
            {
                if (string.Equals(s_State.CityName, cityName, StringComparison.Ordinal))
                {
                    return;
                }

                s_State.CityName = cityName;
                s_Revision += 1;
            }
        }

        /// <summary>写一条状态栏消息（界面顶部显示）。</summary>
        public static void ReportMessage(string message)
        {
            lock (s_Lock)
            {
                s_StatusMessage = message == null ? string.Empty : message;
                s_Revision += 1;
            }
        }

        // =====================================================================
        // 桥接 / 地图设置 / 游戏侧观测（模拟线程写入）
        // =====================================================================

        public static void SetBridgeStatus(bool ready, bool customApiReady, bool sectorReady, string assetTargetId, string assetSymbol)
        {
            lock (s_Lock)
            {
                bool changed = s_BridgeReady != ready
                    || s_BridgeCustomApiReady != customApiReady
                    || s_BridgeSectorReady != sectorReady
                    || !string.Equals(s_BridgeAssetTargetId, assetTargetId, StringComparison.Ordinal)
                    || !string.Equals(s_BridgeAssetSymbol, assetSymbol, StringComparison.Ordinal);

                s_BridgeReady = ready;
                s_BridgeCustomApiReady = customApiReady;
                s_BridgeSectorReady = sectorReady;
                s_BridgeAssetTargetId = assetTargetId == null ? string.Empty : assetTargetId;
                s_BridgeAssetSymbol = assetSymbol == null ? string.Empty : assetSymbol;

                if (changed) { s_Revision += 1; }
            }
        }

        public static void SetMapSetting(bool mapAllowsDisasters, bool overrideMapSetting)
        {
            lock (s_Lock)
            {
                if (s_MapAllowsDisasters == mapAllowsDisasters && s_OverrideMapSetting == overrideMapSetting)
                {
                    return;
                }

                s_MapAllowsDisasters = mapAllowsDisasters;
                s_OverrideMapSetting = overrideMapSetting;
                s_Revision += 1;
            }
        }

        public static void SetActivity(GameDisasterActivity activity)
        {
            lock (s_Lock)
            {
                GameDisasterActivity next = activity == null ? new GameDisasterActivity() : activity;
                bool observedNow = activity != null;
                // A009 审查：与 SetBridgeStatus / SetCurrentDay 同款的变更检测 ——
                // 旧实现无条件 s_Revision += 1，把「revision 不变就不推」的节流设计打穿，
                // 常态退化为每 10 帧全量序列化 + 推送 60 条记录的大快照（持续 GC 压力）。
                // 四个计数值绝大多数 tick 不变，只在观测态翻转或数值变化时才递增。
                bool changed = observedNow != s_ActivityObserved
                    || (observedNow
                        && (s_Activity.ActivePhenomena != next.ActivePhenomena
                            || s_Activity.BurningObjects != next.BurningObjects
                            || s_Activity.FloodedObjects != next.FloodedObjects
                            || s_Activity.DestroyedObjects != next.DestroyedObjects));
                s_Activity = next;
                s_ActivityObserved = observedNow;
                if (changed)
                {
                    s_Revision += 1;
                }
            }
        }

        /// <summary>记录当前游戏日（跨天时界面上的"今日 N 次"才会归零）。</summary>
        public static void SetCurrentDay(int dayIndex)
        {
            lock (s_Lock)
            {
                if (s_CurrentDay == dayIndex)
                {
                    return;
                }

                s_CurrentDay = dayIndex;
                s_Revision += 1;
            }
        }

        /// <summary>取调度器状态的**副本**（模拟线程据此判定，不把内部对象交出去）。</summary>
        public static SchedulerState SnapshotScheduler()
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                return s_State.Scheduler.Clone();
            }
        }

        public static bool TryRollRandom(
            ScheduleInputs inputs,
            double chancePercentPerDay,
            out double rollSink,
            out bool hit,
            out TriggerVerdict verdict)
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                rollSink = 0d;
                hit = false;
                verdict = DisasterScheduler.CanRollRandom(s_State.Scheduler, inputs);
                if (!verdict.Allowed)
                {
                    return false;
                }

                hit = DisasterScheduler.RollRandom(s_State.Scheduler, chancePercentPerDay, out rollSink);
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>记一次成功触发（在锁内完成，避免与快照读取交错）。</summary>
        public static void ApplyScheduling(int dayIndex, int frame, bool manual)
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                DisasterScheduler.MarkTriggered(s_State.Scheduler, dayIndex, frame, manual);
                s_Revision += 1;
            }
        }

        /// <summary>写入 prefab 扫描结论（整表替换）。</summary>
        public static void SetAvailability(
            List<DisasterAvailability> availability,
            string scanText,
            int scannedTotal,
            int matchedTotal)
        {
            lock (s_Lock)
            {
                Dictionary<string, DisasterAvailability> table =
                    new Dictionary<string, DisasterAvailability>(StringComparer.Ordinal);

                if (availability != null)
                {
                    for (int i = 0; i < availability.Count; i++)
                    {
                        DisasterAvailability item = availability[i];
                        if (item == null || string.IsNullOrEmpty(item.KindId))
                        {
                            continue;
                        }

                        table[item.KindId] = item;
                    }
                }

                s_Availability = table;
                s_PrefabScanText = scanText == null ? string.Empty : scanText;
                s_PrefabScannedTotal = scannedTotal;
                s_PrefabMatchedTotal = matchedTotal;
                s_Revision += 1;
            }
        }

        public static void SetSettingsView(DisasterSettingsView settings)
        {
            lock (s_Lock)
            {
                s_Settings = settings == null ? new DisasterSettingsView() : settings;
                s_Revision += 1;
            }
        }

        // =====================================================================
        // 界面 → 模拟线程：入队
        // =====================================================================

        /// <summary>
        /// 请求触发一场灾害（**只入队**；真正的 ECS 写入在模拟线程完成）。
        /// 返回 false 表示请求本身无效（kindId 未知或严重度非法）。
        /// </summary>
        public static bool RequestTrigger(string kindId, int severity)
        {
            if (string.IsNullOrEmpty(kindId) || DisasterCatalog.Find(kindId) == null)
            {
                return false;
            }

            lock (s_Lock)
            {
                PendingTrigger pending = new PendingTrigger();
                pending.KindId = kindId;
                pending.Severity = DisasterRules.Normalize(severity);
                pending.Manual = true;
                s_Pending.Add(pending);
                s_Revision += 1;
            }

            return true;
        }

        /// <summary>模拟线程请求一次随机触发（由 <c>DisasterRuntimeSystem</c> 入队，走同一条消费路径）。</summary>
        public static void RequestRandomTrigger(string kindId, int severity, bool manual)
        {
            if (string.IsNullOrEmpty(kindId))
            {
                return;
            }

            lock (s_Lock)
            {
                PendingTrigger pending = new PendingTrigger();
                pending.KindId = kindId;
                pending.Severity = DisasterRules.Normalize(severity);
                pending.Manual = manual;
                s_Pending.Add(pending);
                s_Revision += 1;
            }
        }

        /// <summary>取出一条待处理请求（没有则返回 null）。</summary>
        public static PendingTrigger ConsumePendingTrigger()
        {
            lock (s_Lock)
            {
                if (s_Pending.Count == 0)
                {
                    return null;
                }

                PendingTrigger pending = s_Pending[0];
                s_Pending.RemoveAt(0);
                s_Revision += 1;
                return pending;
            }
        }

        /// <summary>队列里还有多少待处理请求。</summary>
        public static int PendingCount()
        {
            lock (s_Lock)
            {
                return s_Pending.Count;
            }
        }

        public static void RequestClearRecords()
        {
            lock (s_Lock)
            {
                s_ClearRecordsRequested = true;
                s_Revision += 1;
            }
        }

        public static bool ConsumeClearRecords()        {
            lock (s_Lock)
            {
                if (!s_ClearRecordsRequested)
                {
                    return false;
                }

                s_ClearRecordsRequested = false;
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>请求重新扫描游戏内的灾害 prefab（界面上的"重新探测"按钮）。</summary>
        public static void RequestRescan()
        {
            lock (s_Lock)
            {
                s_RescanRequested = true;
                s_Revision += 1;
            }
        }

        /// <summary>取走"重新探测"请求。</summary>
        public static bool ConsumeRescan()
        {
            lock (s_Lock)
            {
                if (!s_RescanRequested)
                {
                    return false;
                }

                s_RescanRequested = false;
                s_Revision += 1;
                return true;
            }
        }

        /// <summary>丢弃队列里所有待处理请求（读档 / 新城市时调用，避免旧请求穿越存档）。</summary>
        public static void DropPendingTriggers()
        {
            lock (s_Lock)
            {
                if (s_Pending.Count == 0)
                {
                    return;
                }

                s_Pending.Clear();
                s_Revision += 1;
            }
        }

        // =====================================================================
        // 模拟线程：写记录与统计
        // =====================================================================

        public static SchedulerState Scheduler()
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                return s_State.Scheduler;
            }
        }

        /// <summary>写入一条灾害记录并累加统计。</summary>
        public static void AddRecord(DisasterRecord record)
        {
            if (record == null)
            {
                return;
            }

            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                s_State.AddRecord(record);

                s_State.TotalApplied += 1;
                s_State.TotalDestroyed += record.DestroyedObserved;
                if (record.MarketPlanCount > 0)
                {
                    s_State.TotalMarketShocks += record.MarketPlanCount;
                }

                s_Revision += 1;
            }
        }

        /// <summary>回填最近一条记录的"游戏侧实际观测"（触发后延迟若干 tick 统计）。</summary>
        public static void UpdateLatestObservation(int destroyedObserved, int ignitedObserved, bool gameSideApplied, string noteZh, string noteEn)
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                if (s_State.Records.Count == 0)
                {
                    return;
                }

                DisasterRecord record = s_State.Records[0];
                record.DestroyedObserved = destroyedObserved;
                record.IgnitedObserved = ignitedObserved;
                record.GameSideApplied = gameSideApplied;
                if (!string.IsNullOrEmpty(noteZh))
                {
                    record.GameSideNoteZh = noteZh;
                }

                if (!string.IsNullOrEmpty(noteEn))
                {
                    record.GameSideNoteEn = noteEn;
                }

                s_Revision += 1;
            }
        }

        public static void ClearRecords()
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                s_State.Records.Clear();
                s_Revision += 1;
            }
        }

        /// <summary>该灾害最近一次触发的游戏日（界面显示用）；从未触发为 -1。</summary>
        public static int LastTriggeredDay(string kindId)
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                for (int i = 0; i < s_State.Records.Count; i++)
                {
                    DisasterRecord record = s_State.Records[i];
                    if (record != null && string.Equals(record.KindId, kindId, StringComparison.Ordinal))
                    {
                        return record.DayIndex;
                    }
                }

                return -1;
            }
        }

        // =====================================================================
        // 存档（由游戏层用 Newtonsoft 落盘；领域层只负责导出/导入纯数据）
        // =====================================================================

        /// <summary>导出状态副本（防御性复制：外部改动不会影响实时状态）。</summary>
        public static DisasterState ExportState()
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();

                DisasterState copy = new DisasterState();
                copy.CityName = s_State.CityName;
                copy.Scheduler = s_State.Scheduler.Clone();
                copy.NextSeq = s_State.NextSeq;
                copy.TotalApplied = s_State.TotalApplied;
                copy.TotalDestroyed = s_State.TotalDestroyed;
                copy.TotalMarketShocks = s_State.TotalMarketShocks;
                copy.Records = new List<DisasterRecord>();
                for (int i = 0; i < s_State.Records.Count; i++)
                {
                    DisasterRecord record = s_State.Records[i];
                    if (record != null)
                    {
                        copy.Records.Add(record.Clone());
                    }
                }

                return copy;
            }
        }

        /// <summary>导入状态（读档）。结构与范围都会被收敛，坏数据不会让状态不可用。</summary>
        public static void ImportState(DisasterState state)
        {
            lock (s_Lock)
            {
                s_State = new DisasterState();
                if (state != null)
                {
                    s_State.CityName = string.IsNullOrEmpty(state.CityName) ? "New City" : state.CityName;
                    s_State.Scheduler = state.Scheduler == null ? new SchedulerState() : state.Scheduler.Clone();
                    s_State.NextSeq = state.NextSeq;
                    s_State.TotalApplied = state.TotalApplied;
                    s_State.TotalDestroyed = state.TotalDestroyed;
                    s_State.TotalMarketShocks = state.TotalMarketShocks;

                    if (state.Records != null)
                    {
                        for (int i = 0; i < state.Records.Count; i++)
                        {
                            DisasterRecord record = state.Records[i];
                            if (record != null)
                            {
                                s_State.Records.Add(record.Clone());
                            }
                        }
                    }

                    // 记录数量收敛到上限（存档可能来自旧版本）。
                    while (s_State.Records.Count > DisasterState.kMaxRecords)
                    {
                        s_State.Records.RemoveAt(s_State.Records.Count - 1);
                    }
                }

                s_State.EnsureInitialized();
                s_Pending.Clear();
                s_ClearRecordsRequested = false;
                s_Revision += 1;
            }
        }

        /// <summary>累计触发次数（界面页脚 + 单测断言）。</summary>
        public static int TriggersTotal()
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();
                return s_State.Scheduler.TotalTriggered;
            }
        }

        // =====================================================================
        // 快照
        // =====================================================================

        /// <summary>
        /// 构造界面快照。**任何时刻都可调用**：数据缺失时给零值并让界面自己显示"未连接/未探测"，
        /// 绝不把 0 冒充成真实数据（快照里带 <c>bridgeReady</c> / <c>available</c> 标志位）。
        /// </summary>
        public static DisasterSnapshot BuildSnapshot()
        {
            lock (s_Lock)
            {
                s_State.EnsureInitialized();

                DisasterSnapshot snapshot = new DisasterSnapshot();
                snapshot.revision = s_Revision;
                snapshot.statusMessage = s_StatusMessage;
                snapshot.cityName = s_State.CityName;

                snapshot.enabled = s_Settings.enabled;
                snapshot.mapAllowsDisasters = s_MapAllowsDisasters;
                snapshot.overridingMapSetting = !s_MapAllowsDisasters && s_OverrideMapSetting;
                snapshot.effectiveAllowed = s_Settings.enabled && (s_MapAllowsDisasters || s_OverrideMapSetting);

                if (!s_Settings.enabled)
                {
                    snapshot.blockedReasonZh = "总开关已关闭：所有灾害（含手动触发）都不会发生。";
                    snapshot.blockedReasonEn = "Master switch off: no disaster can happen, manual included.";
                }
                else if (!s_MapAllowsDisasters && !s_OverrideMapSetting)
                {
                    snapshot.blockedReasonZh = "本地图创建时关闭了自然灾害。打开「即使地图禁用灾害也允许手动触发」可覆盖。";
                    snapshot.blockedReasonEn = "This map was created with natural disasters disabled. Enable the override to allow manual triggers.";
                }

                snapshot.mode = s_State.Scheduler.Mode;
                snapshot.modeLabelZh = string.Equals(s_State.Scheduler.Mode, DisasterMode.Random, StringComparison.Ordinal)
                    ? "随机 + 手动"
                    : "仅手动";
                snapshot.triggersToday = s_State.Scheduler.TriggersToday;
                snapshot.manualToday = s_State.Scheduler.ManualToday;
                snapshot.randomToday = s_State.Scheduler.RandomToday;
                snapshot.triggersTotal = s_State.Scheduler.TotalTriggered;

                snapshot.destroyedTotal = s_State.TotalDestroyed;
                snapshot.marketShocksTotal = s_State.TotalMarketShocks;
                snapshot.appliedTotal = s_State.TotalApplied;

                snapshot.activeGameDisasters = s_Activity == null ? 0 : s_Activity.Total();
                snapshot.gameActivityText = s_ActivityObserved && s_Activity != null
                    ? s_Activity.DescribeZh()
                    : "尚未观测（进入城市后自动统计）";

                snapshot.bridgeReady = s_BridgeReady;
                snapshot.bridgeCustomApiReady = s_BridgeCustomApiReady;
                snapshot.bridgeSectorReady = s_BridgeSectorReady;
                snapshot.bridgeAssetTargetId = s_BridgeAssetTargetId;
                snapshot.bridgeAssetSymbol = s_BridgeAssetSymbol;
                snapshot.bridgeCatalogFromBridge = MarketCatalogMirror.FromBridge;
                snapshot.bridgeCatalogRevision = MarketCatalogMirror.Revision;

                snapshot.settings = s_Settings;
                snapshot.prefabScanText = s_PrefabScanText;
                snapshot.prefabScannedTotal = s_PrefabScannedTotal;
                snapshot.prefabMatchedTotal = s_PrefabMatchedTotal;

                snapshot.kinds = new List<DisasterKindView>();
                DisasterDefinition[] definitions = DisasterCatalog.All();
                for (int i = 0; i < definitions.Length; i++)
                {
                    DisasterDefinition definition = definitions[i];
                    DisasterAvailability availability;
                    if (!s_Availability.TryGetValue(definition.Id, out availability))
                    {
                        availability = new DisasterAvailability();
                        availability.KindId = definition.Id;
                        availability.Available = definition.Simulated;
                        availability.ReasonZh = definition.Simulated
                            ? string.Empty
                            : "尚未探测：进入城市后会自动扫描游戏内的灾害 prefab。";
                        availability.ReasonEn = definition.Simulated
                            ? string.Empty
                            : "Not scanned yet: the disaster prefabs are enumerated once a city is loaded.";
                    }

                    DisasterKindView view = DisasterViewBuilder.BuildKind(
                        definition,
                        availability,
                        s_Settings.defaultSeverity,
                        LastTriggeredDayLocked(definition.Id));

                    if (view != null)
                    {
                        snapshot.kinds.Add(view);
                    }
                }

                snapshot.records = new List<DisasterRecordView>();
                for (int i = 0; i < s_State.Records.Count; i++)
                {
                    DisasterRecordView view = DisasterViewBuilder.BuildRecord(s_State.Records[i]);
                    if (view != null)
                    {
                        snapshot.records.Add(view);
                    }
                }

                // 冷却剩余天数：随机模式的最小间隔还剩几天（界面显示"还要等 N 天"）。
                ScheduleInputs cooldownInputs = new ScheduleInputs();
                cooldownInputs.DayIndex = s_CurrentDay;
                cooldownInputs.RandomMinIntervalDays = s_Settings == null ? 0 : s_Settings.randomMinIntervalDays;
                snapshot.cooldownDaysRemaining = DisasterScheduler.CooldownDaysRemaining(
                    s_State.Scheduler, cooldownInputs);

                return snapshot;
            }
        }

        /// <summary>在**已持锁**的前提下查最近触发日（避免重入死锁）。</summary>
        private static int LastTriggeredDayLocked(string kindId)
        {
            for (int i = 0; i < s_State.Records.Count; i++)
            {
                DisasterRecord record = s_State.Records[i];
                if (record != null && string.Equals(record.KindId, kindId, StringComparison.Ordinal))
                {
                    return record.DayIndex;
                }
            }

            return -1;
        }
    }
}
