using System;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster.Domain
{
    /// <summary>
    /// 设置镜像（界面只读回显用）。
    ///
    /// **唯一事实来源仍是 <c>Setting.Current</c>**（游戏设置页与本面板写的是同一份），
    /// 这里只是每 tick 抄一份给 cohtml，避免面板自己维护一份状态而与设置页不一致。
    /// </summary>
    public sealed class DisasterSettingsView
    {
        public bool enabled;
        public string mode;
        public double chancePercentPerDay;
        public int defaultSeverity;
        public int dailyLimit;
        public int manualDailyLimit;
        public int randomDailyLimit;
        public int randomMinIntervalDays;
        public int manualCooldownFrames;
        public double defaultRadiusScale;
        public bool allowDestruction;
        public bool allowRealWeather;
        public bool pushMarketShock;
        public bool overrideMapSetting;
    }

    /// <summary>界面上的一个灾害条目。</summary>
    public sealed class DisasterKindView
    {
        public string id;
        public string nameZh;
        public string nameEn;
        public bool simulated;
        public string family;
        public string familyLabelZh;
        public string familyLabelEn;
        public string summaryZh;
        public string summaryEn;

        /// <summary>运行时 prefab 枚举的结论：这个灾害在当前游戏版本/内容里能不能触发。</summary>
        public bool available;
        public string prefabName;
        public string unavailableReasonZh;
        public string unavailableReasonEn;

        /// <summary>受影响产业的中文串（已拼好，界面直接显示）。</summary>
        public string industriesText;

        /// <summary>首选板块。</summary>
        public string preferredSector;

        /// <summary>默认严重度下的影响半径（格，已折算）。</summary>
        public double radiusCells;

        /// <summary>默认严重度下的目标数。</summary>
        public int targets;

        /// <summary>最近一次触发的游戏日；从未触发为 -1。</summary>
        public int lastTriggeredDay;

        /// <summary>是否带"水位未模拟"这类限制提示。</summary>
        public bool notesWaterNotSimulated;

        /// <summary>界面按钮上的严重度提示（默认档位）。</summary>
        public string severityHintZh;
    }

    /// <summary>界面上的一条公示记录（已格式化，避免 cohtml 里做格式化）。</summary>
    public sealed class DisasterRecordView
    {
        public int seq;
        public string kindId;
        public string nameZh;
        public string nameEn;
        public bool simulated;
        public int severity;
        public string severityLabelZh;
        public string severityLabelEn;
        public string summaryZh;
        public string modeLabelZh;

        /// <summary>是否手动触发（界面可以据此加一个"手动"角标）。</summary>
        public bool manual;

        /// <summary>触发时的游戏日序号（排序 / 界面显示用）。</summary>
        public int dayIndex;

        public string timeText;
        public string originText;
        public double radiusCells;
        public int targetsRequested;
        public int targetsSelected;
        public int destroyedObserved;
        public int ignitedObserved;
        public bool gameSideApplied;
        public string gameSideNoteZh;
        public string gameSideNoteEn;
        public string prefabName;
        public string industriesText;
        public string marketChannel;
        public string marketChannelLabelZh;
        public int marketPlanCount;
        public double marketMagnitude;
        public string marketTarget;
        public string marketEventsText;
        public string assetsText;
        public bool bridgeConnected;
        public string marketNoteZh;
    }

    /// <summary>
    /// 界面快照（每 tick 只在 <c>DisasterStore.Revision</c> 变化时推送）。
    ///
    /// 字段名是**冻结契约**：C# 写入器与 <c>ui\src\naturaldisaster\types.ts</c> 必须逐字一致，
    /// 由 <c>tools\verify-contract.cmd</c> 交叉校验。
    /// </summary>
    public sealed class DisasterSnapshot
    {
        public int revision;
        public string statusMessage;
        public string cityName;

        // ===== 总开关与生效状态 =====
        public bool enabled;
        public bool mapAllowsDisasters;
        public bool overridingMapSetting;
        public bool effectiveAllowed;
        public string blockedReasonZh;
        public string blockedReasonEn;

        // ===== 调度状态 =====
        public string mode;
        public string modeLabelZh;
        public int triggersToday;
        public int manualToday;
        public int randomToday;
        public int triggersTotal;
        public int cooldownDaysRemaining;
        public int activeGameDisasters;
        public string gameActivityText;

        // ===== 累计统计 =====
        public int destroyedTotal;
        public int marketShocksTotal;
        public int appliedTotal;

        // ===== 桥接状态（缺失时界面必须显示"主模组未连接"，绝不把 0 当真实数据）=====
        public bool bridgeReady;
        public bool bridgeCustomApiReady;
        public bool bridgeCatalogFromBridge;
        public int bridgeCatalogRevision;
        public bool bridgeSectorReady;
        public string bridgeAssetTargetId;
        public string bridgeAssetSymbol;

        // ===== 设置镜像 =====
        public DisasterSettingsView settings;

        // ===== 目录与记录 =====
        public List<DisasterKindView> kinds;
        public List<DisasterRecordView> records;

        /// <summary>prefab 扫描的结论摘要（界面"游戏内探测"区块显示）。</summary>
        public string prefabScanText;
        public int prefabScannedTotal;
        public int prefabMatchedTotal;

        public DisasterSnapshot()
        {
            statusMessage = string.Empty;
            cityName = string.Empty;
            mode = DisasterMode.Manual;
            modeLabelZh = string.Empty;
            bridgeAssetTargetId = string.Empty;
            bridgeAssetSymbol = string.Empty;
            blockedReasonZh = string.Empty;
            blockedReasonEn = string.Empty;
            gameActivityText = string.Empty;
            prefabScanText = string.Empty;
            settings = new DisasterSettingsView();
            kinds = new List<DisasterKindView>();
            records = new List<DisasterRecordView>();
        }
    }

    /// <summary>把领域对象转成界面视图（**所有格式化都在这里做**，cohtml 只负责画）。</summary>
    public static class DisasterViewBuilder
    {
        public static DisasterKindView BuildKind(DisasterDefinition definition, DisasterAvailability availability, int defaultSeverity, int lastTriggeredDay)
        {
            if (definition == null)
            {
                return null;
            }

            DisasterKindView view = new DisasterKindView();
            view.id = definition.Id;
            view.nameZh = definition.NameZh;
            view.nameEn = definition.NameEn;
            view.simulated = definition.Simulated;
            view.family = definition.Family;
            view.familyLabelZh = DisasterCatalog.FamilyLabelZh(definition.Family);
            view.familyLabelEn = DisasterCatalog.FamilyLabelEn(definition.Family);
            view.summaryZh = definition.SummaryZh;
            view.summaryEn = definition.SummaryEn;
            view.available = availability != null && availability.Available;
            view.prefabName = availability == null || availability.PrefabName == null ? string.Empty : availability.PrefabName;
            view.unavailableReasonZh = availability == null || availability.ReasonZh == null ? string.Empty : availability.ReasonZh;
            view.unavailableReasonEn = availability == null || availability.ReasonEn == null ? string.Empty : availability.ReasonEn;
            view.industriesText = JoinIndustryLabels(definition.Industries);
            view.preferredSector = definition.PreferredSector == null ? string.Empty : definition.PreferredSector;
            view.radiusCells = Round1(DisasterRules.RadiusInCells(DisasterRules.RadiusFor(definition, defaultSeverity)));
            view.targets = DisasterRules.TargetsFor(definition, defaultSeverity);
            view.lastTriggeredDay = lastTriggeredDay;
            view.notesWaterNotSimulated = definition.NotesWaterNotSimulated;
            view.severityHintZh = DisasterSeverity.LabelZh(defaultSeverity)
                + " · 半径 " + view.radiusCells.ToString("0.#") + " 格 · 目标 " + view.targets;
            return view;
        }

        public static DisasterRecordView BuildRecord(DisasterRecord record)
        {
            if (record == null)
            {
                return null;
            }

            DisasterRecordView view = new DisasterRecordView();
            view.seq = record.Seq;
            view.kindId = record.KindId;
            view.nameZh = record.NameZh;
            view.nameEn = record.NameEn;
            view.simulated = record.Simulated;
            view.severity = record.Severity;
            view.severityLabelZh = DisasterSeverity.LabelZh(record.Severity);
            view.severityLabelEn = DisasterSeverity.LabelEn(record.Severity);
            view.summaryZh = record.SummaryZh();
            view.modeLabelZh = record.Manual ? "手动触发" : "随机发生";
            view.manual = record.Manual;
            view.dayIndex = record.DayIndex;
            view.timeText = FormatTime(record);
            view.originText = record.OriginX == 0d && record.OriginZ == 0d
                ? "全城 / 未指定落点"
                : "(" + record.OriginX.ToString("0") + ", " + record.OriginZ.ToString("0") + ")";
            view.radiusCells = Round1(DisasterRules.RadiusInCells(record.Radius));
            view.targetsRequested = record.TargetsRequested;
            view.targetsSelected = record.TargetsSelected;
            view.destroyedObserved = record.DestroyedObserved;
            view.ignitedObserved = record.IgnitedObserved;
            view.gameSideApplied = record.GameSideApplied;
            view.gameSideNoteZh = record.GameSideNoteZh == null ? string.Empty : record.GameSideNoteZh;
            view.gameSideNoteEn = record.GameSideNoteEn == null ? string.Empty : record.GameSideNoteEn;
            view.prefabName = record.PrefabName == null ? string.Empty : record.PrefabName;
            view.industriesText = JoinIndustryLabels(record.Industries);
            view.marketChannel = record.MarketChannel == null ? MarketShockChannel.None : record.MarketChannel;
            view.marketChannelLabelZh = ChannelLabelZh(view.marketChannel);
            view.marketPlanCount = record.MarketPlanCount;
            view.marketMagnitude = record.MarketMagnitude;
            view.marketTarget = record.MarketTarget == null ? string.Empty : record.MarketTarget;
            view.marketEventsText = JoinCatalogLabels(record.MarketCatalogIds);
            view.assetsText = JoinPlain(record.Assets);
            view.bridgeConnected = record.BridgeConnected;
            view.marketNoteZh = record.MarketNoteZh == null ? string.Empty : record.MarketNoteZh;
            return view;
        }

        /// <summary>市场通道的中文说明（含降级语义，界面必须如实显示）。</summary>
        public static string ChannelLabelZh(string channel)
        {
            if (string.Equals(channel, MarketShockChannel.Custom, StringComparison.Ordinal))
            {
                return "主模组自定义事件（按严重度精确下发）";
            }

            if (string.Equals(channel, MarketShockChannel.Catalog, StringComparison.Ordinal))
            {
                return "主模组目录事件（降级：幅度由目录固定）";
            }

            return "未下发（主模组未连接或已关闭市场冲击）";
        }

        public static string FormatTime(DisasterRecord record)
        {
            string clock = Two(record.Hour) + ":" + Two(record.Minute);
            if (record.Year > 0)
            {
                return "第 " + record.Year + " 年 第 " + record.DayOfYear + " 天 " + clock;
            }

            return "第 " + record.DayIndex + " 天 " + clock;
        }

        private static string Two(int value)
        {
            if (value < 10)
            {
                return "0" + value;
            }

            return value.ToString();
        }

        private static double Round1(double value)
        {
            return Math.Round(value, 1, MidpointRounding.AwayFromZero);
        }

        private static string JoinIndustryLabels(string[] tags)
        {
            if (tags == null || tags.Length == 0)
            {
                return "—";
            }

            string text = string.Empty;
            for (int i = 0; i < tags.Length; i++)
            {
                if (i > 0)
                {
                    text += "、";
                }

                text += IndustryTag.LabelZh(tags[i]);
            }

            return text;
        }

        private static string JoinCatalogLabels(string[] ids)
        {
            if (ids == null || ids.Length == 0)
            {
                return "—";
            }

            string text = string.Empty;
            for (int i = 0; i < ids.Length; i++)
            {
                if (i > 0)
                {
                    text += " + ";
                }

                text += MarketShockPlanner.CatalogDisplayZh(ids[i]);
            }

            return text;
        }

        private static string JoinPlain(string[] values)
        {
            if (values == null || values.Length == 0)
            {
                return "—";
            }

            string text = string.Empty;
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0)
                {
                    text += " / ";
                }

                text += values[i];
            }

            return text;
        }
    }
}
