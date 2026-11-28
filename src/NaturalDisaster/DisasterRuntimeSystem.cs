using Game;
using Game.City;
using Game.Events;
using Game.Prefabs;
using Game.Simulation;
using FinanceExchange.NaturalDisaster.Domain;
using System;
using System.Collections.Generic;
using Unity.Entities;

namespace FinanceExchange.NaturalDisaster
{
    /// <summary>
    /// 灾害运行时系统（**模拟线程**）。
    ///
    /// 职责边界：
    ///   * 读游戏状态（城市名、地图灾害开关、游戏自身灾害活动量、prefab 枚举）；
    ///   * 消费界面线程排队的触发请求、执行随机调度（含节流）；
    ///   * 调 <see cref="DisasterApplier"/> 在游戏里落地（走游戏自己的事件管线）；
    ///   * 调 <see cref="MarketBridge"/> 下发市场冲击（优先自定义事件，退化到目录事件）；
    ///   * 写公示记录、落盘。
    ///
    /// **整个 OnUpdate 包在 try/catch 里**：这里出异常会打断整个游戏循环，
    /// 而本模组只是"附加内容"，绝不允许拖垮游戏。
    /// </summary>
    public sealed class DisasterRuntimeSystem : GameSystemBase
    {
        /// <summary>自动落盘间隔（帧）。60 帧 ≈ 1 游戏秒；1800 帧 ≈ 30 秒。</summary>
        private const int kAutosaveFrames = 1800;

        /// <summary>触发后延迟多少帧回填"实际摧毁/燃烧"观测（90 帧 ≈ 1.5 秒）。</summary>
        private const int kObserveDelayFrames = 90;

        /// <summary>prefab 扫描失败/为空时的重试间隔（帧）。</summary>
        private const int kScanRetryFrames = 600;

        /// <summary>每帧最多消费几条待处理请求（避免界面连点造成一帧内多场灾害）。</summary>
        private const int kMaxPendingPerFrame = 2;

        /// <summary>市场冲击回执里最多保留几条说明。</summary>
        private const int kMaxMarketNotes = 3;

        private TimeSystem m_TimeSystem;
        private PrefabSystem m_PrefabSystem;
        private CityConfigurationSystem m_CityConfigurationSystem;
        private SimulationSystem m_SimulationSystem;

        private EntityQuery m_PhenomenaQuery;
        private EntityQuery m_BurningQuery;
        private EntityQuery m_FloodedQuery;
        private EntityQuery m_DestroyedQuery;

        // ===== 扫描状态 =====
        private DisasterPrefabCatalog m_Catalog = new DisasterPrefabCatalog();
        private bool m_Scanned;
        private int m_NextScanFrame = -1;
        private int m_ScanAttempts;
        private bool m_LastAllowRealWeather;

        // ===== 城市 / 落盘 =====
        private string m_LoadedCity = string.Empty;
        private int m_NextSaveFrame = -1;
        private bool m_Dirty;
        private bool m_SaveSuspended;

        // ===== 设置镜像（只在变化时推给领域层，避免每帧刷 revision）=====
        private DisasterSettingsView m_LastSettings;

        // ===== 触发后的观测回填 =====
        private int m_ObserveAtFrame = -1;
        private int m_BaselineDestroyed;
        private int m_BaselineBurning;
        private bool m_LastAppliedGameSide;
        private string m_LastNoteZh = string.Empty;
        private string m_LastNoteEn = string.Empty;

        // ===== 桥接镜像刷新 =====
        private bool m_CatalogMirrorRefreshed;

        protected override void OnCreate()
        {
            base.OnCreate();

            try
            {
                m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
                m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
                m_CityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
                m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();

                // 现象实例用 Game.Events.WeatherPhenomenon（prefab 上是 ...Data，别写错）。
                m_PhenomenaQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Events.WeatherPhenomenon>());
                m_BurningQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Events.OnFire>());
                m_FloodedQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Events.Flooded>());
                m_DestroyedQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Common.Destroyed>());
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("Runtime system OnCreate degraded: " + exception.Message);
            }
        }

        protected override void OnUpdate()
        {
            try
            {
                Tick();
            }
            catch (Exception exception)
            {
                // 绝不把异常抛进游戏循环。
                ModDiagnostics.Warn("Runtime tick failed (ignored): " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        private void Tick()
        {
            Setting setting = Setting.Current;
            if (setting == null || m_TimeSystem == null || m_CityConfigurationSystem == null)
            {
                return;
            }

            DateTime now;
            try
            {
                now = m_TimeSystem.GetCurrentDateTime();
            }
            catch
            {
                return;
            }

            int frame = m_SimulationSystem == null ? 0 : (int)m_SimulationSystem.frameIndex;

            // 与主模组完全相同的游戏日公式（Year * 366 + DayOfYear）：
            // 这样突发事件落在同一天，期限也对得上。
            int dayIndex = now.Year * 366 + now.DayOfYear;
            int marketDay = MarketBridge.CurrentDayIndex(dayIndex);

            string cityName = m_CityConfigurationSystem.cityName;
            EnsureLoadedForCity(cityName);
            DisasterStore.SetCityName(cityName);
            DisasterStore.SetCurrentDay(dayIndex);

            SyncSettings(setting, dayIndex);

            bool mapAllows = true;
            try
            {
                mapAllows = m_CityConfigurationSystem.naturalDisasters;
            }
            catch
            {
                mapAllows = true;
            }

            DisasterStore.SetMapSetting(mapAllows, setting.OverrideMapDisasters);

            GameDisasterActivity activity = ObserveActivity();
            DisasterStore.SetActivity(activity);

            UpdateBridgeStatus();
            EnsureScanned(setting, frame);

            ConsumePending(setting, now, dayIndex, marketDay, frame, activity);
            RunRandomSchedule(setting, dayIndex, frame, activity);
            UpdateObservation(frame);
            AutoSave(cityName, frame);
        }

        // =====================================================================
        // 存档载入（按城市名分文件，切换城市不会互相污染）
        // =====================================================================

        private void EnsureLoadedForCity(string cityName)
        {
            if (!string.IsNullOrEmpty(cityName) && string.Equals(m_LoadedCity, cityName, StringComparison.Ordinal))
            {
                return;
            }

            m_LoadedCity = cityName == null ? string.Empty : cityName;
            m_Dirty = false;
            m_NextSaveFrame = -1;
            m_SaveSuspended = false;

            if (string.IsNullOrEmpty(m_LoadedCity))
            {
                return;
            }

            DisasterState loaded;
            DisasterLoadOutcome outcome = DisasterPersistence.TryLoad(m_LoadedCity, out loaded);
            if (outcome == DisasterLoadOutcome.Loaded)
            {
                DisasterStore.ImportState(loaded);
                ModDiagnostics.Info("Disaster state loaded for city: " + m_LoadedCity);
                return;
            }

            DisasterStore.DropPendingTriggers();
            if (outcome == DisasterLoadOutcome.FileMissing)
            {
                DisasterStore.Reset(m_LoadedCity);
                return;
            }

            // A009 审查（P2）：Failed 分支不再 Reset —— 与主模组 T017 同一契约：
            // 文件损坏 / 空档 / 版本过高时**保留当前内存状态**（公示记录、调度游标、观测），
            // 只暂停落盘保护原文件；旧实现清空内存会让玩家本次会话的灾害历史当场归零，
            // 且日志说「保护」实际已把状态清空，行为与文案不符。修复存档后重新进城即恢复落盘。
            m_SaveSuspended = true;
            ModDiagnostics.Warn("灾害存档读取失败：已保留当前内存状态，并暂停落盘以保护原文件（修复存档后重新进城即可恢复）：" + m_LoadedCity);
        }

        // =====================================================================
        // 设置镜像
        // =====================================================================

        private void SyncSettings(Setting setting, int dayIndex)
        {
            DisasterSettingsView view = new DisasterSettingsView();
            view.enabled = setting.Enabled;
            view.mode = setting.Mode();
            view.chancePercentPerDay = setting.RandomChancePercentPerDay;
            view.defaultSeverity = setting.NormalizedSeverity();
            view.dailyLimit = setting.DailyLimit < 0 ? 0 : setting.DailyLimit;
            view.manualDailyLimit = setting.ManualDailyLimit < 0 ? 0 : setting.ManualDailyLimit;
            view.randomDailyLimit = setting.RandomDailyLimit < 0 ? 0 : setting.RandomDailyLimit;
            view.randomMinIntervalDays = setting.RandomMinIntervalDays < 0 ? 0 : setting.RandomMinIntervalDays;
            view.manualCooldownFrames = setting.ManualCooldownFrames();
            view.allowDestruction = setting.AllowDestruction;
            view.allowRealWeather = setting.AllowRealWeather;
            view.pushMarketShock = setting.PushMarketShock;
            view.overrideMapSetting = setting.OverrideMapDisasters;

            if (m_LastSettings != null && SameSettings(m_LastSettings, view))
            {
                return;
            }

            m_LastSettings = view;
            DisasterStore.SetSettingsView(view);
        }

        private static bool SameSettings(DisasterSettingsView a, DisasterSettingsView b)
        {
            return a.enabled == b.enabled
                && string.Equals(a.mode, b.mode, StringComparison.Ordinal)
                && Math.Abs(a.chancePercentPerDay - b.chancePercentPerDay) < 0.0001d
                && a.defaultSeverity == b.defaultSeverity
                && a.dailyLimit == b.dailyLimit
                && a.manualDailyLimit == b.manualDailyLimit
                && a.randomDailyLimit == b.randomDailyLimit
                && a.randomMinIntervalDays == b.randomMinIntervalDays
                && a.manualCooldownFrames == b.manualCooldownFrames
                && a.allowDestruction == b.allowDestruction
                && a.allowRealWeather == b.allowRealWeather
                && a.pushMarketShock == b.pushMarketShock
                && a.overrideMapSetting == b.overrideMapSetting;
        }

        // =====================================================================
        // 观测：游戏自身的灾害活动（随机节流要用它）
        // =====================================================================

        private GameDisasterActivity ObserveActivity()
        {
            GameDisasterActivity activity = new GameDisasterActivity();

            activity.ActivePhenomena = SafeCount(m_PhenomenaQuery);
            activity.BurningObjects = SafeCount(m_BurningQuery);
            activity.FloodedObjects = SafeCount(m_FloodedQuery);
            activity.DestroyedObjects = SafeCount(m_DestroyedQuery);

            return activity;
        }

        private static int SafeCount(EntityQuery query)
        {
            try
            {
                return query.CalculateEntityCount();
            }
            catch
            {
                return 0;
            }
        }

        // =====================================================================
        // 桥接状态
        // =====================================================================

        private void UpdateBridgeStatus()
        {
            string assetId;
            string symbol;
            MarketBridge.TryReadAssetTarget(out assetId, out symbol);

            bool ready = MarketBridge.IsReady;
            bool custom = MarketBridge.CustomEventReady;

            DisasterStore.SetBridgeStatus(ready, custom, custom, assetId, symbol);

            if (ready && !m_CatalogMirrorRefreshed)
            {
                m_CatalogMirrorRefreshed = true;
                MarketBridge.RefreshCatalogMirror();
            }
        }

        // =====================================================================
        // prefab 扫描
        // =====================================================================

        private void EnsureScanned(Setting setting, int frame)
        {
            bool rescanRequested = DisasterStore.ConsumeRescan();
            if (rescanRequested)
            {
                m_Scanned = false;
                m_NextScanFrame = -1;
            }

            bool needScan = !m_Scanned
                || setting.AllowRealWeather != m_LastAllowRealWeather
                || m_ScanAttempts == 0;

            if (!needScan)
            {
                return;
            }

            if (m_NextScanFrame > 0 && frame < m_NextScanFrame)
            {
                return;
            }

            m_ScanAttempts += 1;
            m_LastAllowRealWeather = setting.AllowRealWeather;

            try
            {
                m_Catalog = DisasterPrefabScanner.Scan(EntityManager, m_PrefabSystem, setting.AllowRealWeather);
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("Prefab scan threw, keeping the previous catalogue: " + exception.Message);
                m_Catalog = new DisasterPrefabCatalog();
            }

            m_Scanned = true;
            m_NextScanFrame = m_Catalog.ScannedTotal > 0 ? -1 : frame + kScanRetryFrames;

            List<DisasterAvailability> availability = m_Catalog.ToAvailability(setting.AllowRealWeather);
            DisasterStore.SetAvailability(
                availability,
                m_Catalog.ScanText,
                m_Catalog.ScannedTotal,
                m_Catalog.MatchedTotal);

            // 扫描结论写进日志：这是"游戏内验证"的第一步（哪几个灾害真的可用）。
            ModDiagnostics.Info("Prefab scan #" + m_ScanAttempts + ": " + m_Catalog.ScanText);
        }

        // =====================================================================
        // 触发：消费界面队列
        // =====================================================================

        private void ConsumePending(
            Setting setting,
            DateTime now,
            int dayIndex,
            int marketDay,
            int frame,
            GameDisasterActivity activity)
        {
            if (DisasterStore.ConsumeClearRecords())
            {
                DisasterStore.ClearRecords();
                MarkDirty();
            }

            int handled = 0;
            while (handled < kMaxPendingPerFrame)
            {
                PendingTrigger pending = DisasterStore.ConsumePendingTrigger();
                if (pending == null)
                {
                    return;
                }

                handled += 1;
                Execute(pending, setting, now, dayIndex, marketDay, frame, activity);
            }
        }

        // =====================================================================
        // 触发：随机调度
        // =====================================================================

        private void RunRandomSchedule(Setting setting, int dayIndex, int frame, GameDisasterActivity activity)
        {
            ScheduleInputs inputs = new ScheduleInputs();
            inputs.DayIndex = dayIndex;
            inputs.Frame = frame;
            inputs.Enabled = setting.Enabled;
            inputs.Mode = setting.Mode();
            inputs.ChancePercentPerDay = setting.RandomChancePercentPerDay;
            inputs.DailyLimit = setting.DailyLimit;
            inputs.ManualDailyLimit = setting.ManualDailyLimit;
            inputs.RandomDailyLimit = setting.RandomDailyLimit;
            inputs.RandomMinIntervalDays = setting.RandomMinIntervalDays;
            inputs.ManualCooldownFrames = setting.ManualCooldownFrames();
            inputs.ActiveGameDisasters = activity == null ? 0 : activity.Total();
            inputs.MapAllowsDisasters = m_CityConfigurationSystem.naturalDisasters;
            // 随机模式**始终尊重地图设置**（只有手动触发才受"覆盖"开关影响）。
            inputs.OverrideMapSetting = false;

            double roll;
            bool hit;
            TriggerVerdict verdict;
            if (!DisasterStore.TryRollRandom(inputs, setting.RandomChancePercentPerDay, out roll, out hit, out verdict))
            {
                return;
            }

            MarkDirty();
            if (!hit)
            {
                return;
            }

            SchedulerState scheduler = DisasterStore.SnapshotScheduler();
            List<DisasterDefinition> available = AvailableDefinitions(setting);
            if (available.Count == 0)
            {
                return;
            }

            double pickRoll;
            DisasterDefinition picked = DisasterScheduler.PickDefinition(scheduler, available, out pickRoll);
            if (picked == null)
            {
                return;
            }

            // 随机模式不单独加严重度抖动：用设置里的默认严重度，
            // 这样玩家调高档位后整座城市的强度是一致的。
            PendingTrigger pending = new PendingTrigger();
            pending.KindId = picked.Id;
            pending.Severity = setting.NormalizedSeverity();
            pending.Manual = false;

            ModDiagnostics.Info("Random schedule fired: roll=" + roll.ToString("0.###")
                + " picked=" + picked.Id + " severity=" + pending.Severity);

            Execute(pending, setting, SafeNow(), dayIndex, MarketBridge.CurrentDayIndex(dayIndex), frame, activity);
        }

        private DateTime SafeNow()
        {
            try
            {
                return m_TimeSystem == null ? DateTime.MinValue : m_TimeSystem.GetCurrentDateTime();
            }
            catch
            {
                return DateTime.MinValue;
            }
        }

        /// <summary>当前**真的能触发**的灾害（随机调度只在这个池子里挑）。</summary>
        private List<DisasterDefinition> AvailableDefinitions(Setting setting)
        {
            List<DisasterDefinition> list = new List<DisasterDefinition>();
            DisasterDefinition[] all = DisasterCatalog.All();
            for (int i = 0; i < all.Length; i++)
            {
                DisasterDefinition definition = all[i];
                if (definition.Simulated)
                {
                    // 关闭「允许摧毁建筑」时模拟灾害没有任何效果 ⇒ 不参与随机调度。
                    if (setting.AllowDestruction)
                    {
                        list.Add(definition);
                    }

                    continue;
                }

                if (!setting.AllowRealWeather && definition.Family == DisasterFamily.Weather)
                {
                    continue;
                }

                if (m_Catalog.EntityFor(definition.Id) == Entity.Null)
                {
                    continue;
                }

                list.Add(definition);
            }

            return list;
        }

        // =====================================================================
        // 执行一场灾害
        // =====================================================================

        private void Execute(
            PendingTrigger pending,
            Setting setting,
            DateTime now,
            int dayIndex,
            int marketDay,
            int frame,
            GameDisasterActivity activity)
        {
            DisasterDefinition definition = DisasterCatalog.Find(pending.KindId);
            if (definition == null)
            {
                DisasterStore.ReportMessage("未知的灾害：" + pending.KindId);
                return;
            }

            int severity = DisasterRules.Normalize(pending.Severity);

            SchedulerState scheduler = DisasterStore.SnapshotScheduler();

            ScheduleInputs inputs = new ScheduleInputs();
            inputs.DayIndex = dayIndex;
            inputs.Frame = frame;
            inputs.Enabled = setting.Enabled;
            inputs.Mode = setting.Mode();
            inputs.ChancePercentPerDay = setting.RandomChancePercentPerDay;
            inputs.DailyLimit = setting.DailyLimit;
            inputs.ManualDailyLimit = setting.ManualDailyLimit;
            inputs.RandomDailyLimit = setting.RandomDailyLimit;
            inputs.RandomMinIntervalDays = setting.RandomMinIntervalDays;
            inputs.ManualCooldownFrames = setting.ManualCooldownFrames();
            inputs.ActiveGameDisasters = activity == null ? 0 : activity.Total();
            inputs.MapAllowsDisasters = m_CityConfigurationSystem.naturalDisasters;
            inputs.OverrideMapSetting = setting.OverrideMapDisasters;

            TriggerVerdict verdict = pending.Manual
                ? DisasterScheduler.CanTriggerManually(scheduler, inputs)
                : TriggerVerdict.Ok();

            if (!verdict.Allowed)
            {
                DisasterStore.ReportMessage(verdict.ReasonZh);
                return;
            }

            // A009 审查（P7）：种子掺入 TriggersToday —— MarkTriggered 不递增 RollCounter，
            // 冷却为 0 时同帧两条手动触发会拿到相同随机序（落点/目标完全重叠）。
            // TriggersToday 在 MarkTriggered 里逐次 +1，同帧第二条必然不同。
            DisasterRandom random = new DisasterRandom(scheduler.Seed ^ (scheduler.RollCounter * 31) ^ (scheduler.TriggersToday * 7));

            DisasterApplyResult applied = DisasterApplier.Apply(
                EntityManager,
                m_Catalog,
                definition,
                severity,
                setting.AllowDestruction,
                random,
                frame);

            // ===== 市场冲击（降级链在领域层决定，这里只负责执行 + 记账）=====
            List<MarketShockPlan> plans = MarketShockPlanner.Build(
                definition,
                severity,
                setting.PushMarketShock,
                MarketBridge.CustomEventReady,
                MarketBridge.CustomEventReady,
                ResolveAssetTarget());

            List<string> executedCatalogIds = new List<string>();
            List<string> marketNotes = new List<string>();
            List<string> assets = new List<string>();
            double executedMagnitude = 0d;
            int executedCount = 0;

            for (int i = 0; i < plans.Count; i++)
            {
                MarketShockPlan plan = plans[i];
                if (plan == null)
                {
                    continue;
                }

                string error;
                bool ok;
                if (string.Equals(plan.Channel, MarketShockChannel.Custom, StringComparison.Ordinal))
                {
                    ok = MarketBridge.TryTriggerCustomEvent(plan, marketDay, out error);
                }
                else
                {
                    ok = MarketBridge.TryTriggerCatalogEvent(plan.CatalogId, plan.TargetId, marketDay, out error);
                }

                if (ok)
                {
                    executedCount += 1;
                    executedMagnitude += plan.MagnitudePercent;
                    if (!string.IsNullOrEmpty(plan.CatalogId))
                    {
                        executedCatalogIds.Add(plan.CatalogId);
                    }

                    if (!string.IsNullOrEmpty(plan.TargetId) && !assets.Contains(plan.TargetId))
                    {
                        assets.Add(plan.TargetId);
                    }
                }
                else if (marketNotes.Count < kMaxMarketNotes)
                {
                    // 探测到了入口但返回 false ⇒ 本次冲击无效，**不**退化成别的行为
                    // （否则同一场灾害会被计两次冲击）。
                    marketNotes.Add(string.IsNullOrEmpty(error) ? "冲击未被接受" : error);
                }
            }

            // ===== 公示记录 =====
            DisasterRecord record = new DisasterRecord();
            record.KindId = definition.Id;
            record.NameZh = definition.NameZh;
            record.NameEn = definition.NameEn;
            record.Simulated = definition.Simulated;
            record.Severity = severity;
            record.Manual = pending.Manual;
            record.DayIndex = dayIndex;
            record.Year = now.Year;
            record.DayOfYear = now.DayOfYear;
            record.Hour = now.Hour;
            record.Minute = now.Minute;
            record.OriginX = applied.OriginX;
            record.OriginZ = applied.OriginZ;
            record.Radius = applied.Radius;
            record.TargetsRequested = applied.TargetsRequested;
            record.TargetsSelected = applied.TargetsSelected;
            record.GameSideApplied = applied.GameSideApplied;
            record.GameSideNoteZh = applied.NoteZh;
            record.GameSideNoteEn = applied.NoteEn;
            record.PrefabName = applied.PrefabName;
            record.Industries = definition.Industries;
            record.MarketChannel = MarketShockPlanner.ChannelOf(plans);
            record.MarketPlanCount = executedCount;
            record.MarketMagnitude = executedMagnitude;
            record.MarketTarget = plans.Count == 0 ? string.Empty : DescribeMarketTarget(plans[0]);
            record.MarketCatalogIds = executedCatalogIds.ToArray();
            record.Assets = assets.ToArray();
            record.BridgeConnected = MarketBridge.IsReady;
            record.MarketNoteZh = marketNotes.Count == 0
                ? string.Empty
                : string.Join("；", marketNotes.ToArray());

            DisasterStore.AddRecord(record);
            DisasterStore.ApplyScheduling(dayIndex, frame, pending.Manual);

            // ===== 观测基线（延迟回填"实际摧毁/燃烧"）=====
            m_BaselineDestroyed = SafeCount(m_DestroyedQuery);
            m_BaselineBurning = SafeCount(m_BurningQuery);
            m_ObserveAtFrame = frame + kObserveDelayFrames;
            m_LastAppliedGameSide = applied.GameSideApplied;
            m_LastNoteZh = applied.NoteZh;
            m_LastNoteEn = applied.NoteEn;

            MarkDirty();

            DisasterStore.ReportMessage(record.SummaryZh()
                + (applied.GameSideApplied ? "：已在游戏内落地" : "：仅市场层")
                + (executedCount > 0 ? "，" + executedCount + " 次市场冲击" : "，无市场冲击"));
        }

        /// <summary>目录降级链需要的标的 id（自定义事件可用时根本不需要）。</summary>
        private string ResolveAssetTarget()
        {
            if (MarketBridge.CustomEventReady)
            {
                return string.Empty;
            }

            string assetId;
            string symbol;
            MarketBridge.TryReadAssetTarget(out assetId, out symbol);
            return assetId;
        }

        private static string DescribeMarketTarget(MarketShockPlan plan)
        {
            if (plan == null)
            {
                return string.Empty;
            }

            if (string.Equals(plan.Scope, "sector", StringComparison.Ordinal))
            {
                return "板块：" + MarketSector.LabelZh(plan.TargetId);
            }

            if (string.Equals(plan.Scope, "asset", StringComparison.Ordinal))
            {
                return "标的：" + plan.TargetId;
            }

            return "全市场";
        }

        // =====================================================================
        // 观测回填
        // =====================================================================

        private void UpdateObservation(int frame)
        {
            if (m_ObserveAtFrame < 0 || frame < m_ObserveAtFrame)
            {
                return;
            }

            m_ObserveAtFrame = -1;

            int destroyed = SafeCount(m_DestroyedQuery) - m_BaselineDestroyed;
            int burning = SafeCount(m_BurningQuery) - m_BaselineBurning;
            if (destroyed < 0) { destroyed = 0; }
            if (burning < 0) { burning = 0; }

            DisasterStore.UpdateLatestObservation(
                destroyed,
                burning,
                m_LastAppliedGameSide,
                m_LastNoteZh,
                m_LastNoteEn);

            ModDiagnostics.Info("Disaster observation: destroyed+" + destroyed + " burning+" + burning);
            MarkDirty();
        }

        // =====================================================================
        // 落盘
        // =====================================================================

        private void MarkDirty()
        {
            m_Dirty = true;
        }

        private void AutoSave(string cityName, int frame)
        {
            if (m_SaveSuspended || !m_Dirty)
            {
                return;
            }

            if (m_NextSaveFrame > 0 && frame < m_NextSaveFrame)
            {
                return;
            }

            if (string.IsNullOrEmpty(cityName))
            {
                return;
            }

            if (DisasterPersistence.Save(cityName, DisasterStore.ExportState()))
            {
                m_Dirty = false;
                m_NextSaveFrame = frame + kAutosaveFrames;
            }
            else
            {
                // 写失败也别每帧重试。
                m_NextSaveFrame = frame + kAutosaveFrames;
            }
        }
    }
}
