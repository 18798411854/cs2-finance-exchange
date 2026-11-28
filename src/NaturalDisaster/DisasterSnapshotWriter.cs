using Colossal.UI.Binding;
using FinanceExchange.NaturalDisaster.Domain;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster
{
    /// <summary>
    /// 把领域快照写成 cohtml 能读的 JSON。
    ///
    /// **字段名是冻结契约**：C# 写入器与 <c>ui\src\naturaldisaster\types.ts</c>
    /// 必须逐字一致，由 <c>tools\verify-contract.cmd</c> 交叉校验。
    ///
    /// 数值一律以 double 原样输出（保留完整精度），需要几位小数由界面决定 ——
    /// 界面侧必须自己 `toFixed(2)`，**不要依赖 toLocaleString**
    /// （cohtml 不支持带 options 的调用，会直出原始浮点）。
    /// </summary>
    internal sealed class DisasterSnapshotWriter : IWriter<DisasterSnapshot>
    {
        public void Write(IJsonWriter writer, DisasterSnapshot snapshot)
        {
            if (snapshot == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("NaturalDisaster.DisasterSnapshot");

            writer.PropertyName("revision");
            writer.Write(snapshot.revision);

            writer.PropertyName("statusMessage");
            writer.Write(snapshot.statusMessage == null ? string.Empty : snapshot.statusMessage);

            writer.PropertyName("cityName");
            writer.Write(snapshot.cityName == null ? string.Empty : snapshot.cityName);

            // ===== 总开关与生效状态 =====
            writer.PropertyName("enabled");
            writer.Write(snapshot.enabled);

            writer.PropertyName("mapAllowsDisasters");
            writer.Write(snapshot.mapAllowsDisasters);

            writer.PropertyName("overridingMapSetting");
            writer.Write(snapshot.overridingMapSetting);

            writer.PropertyName("effectiveAllowed");
            writer.Write(snapshot.effectiveAllowed);

            writer.PropertyName("blockedReasonZh");
            writer.Write(snapshot.blockedReasonZh == null ? string.Empty : snapshot.blockedReasonZh);

            writer.PropertyName("blockedReasonEn");
            writer.Write(snapshot.blockedReasonEn == null ? string.Empty : snapshot.blockedReasonEn);

            // ===== 调度状态 =====
            writer.PropertyName("mode");
            writer.Write(snapshot.mode == null ? string.Empty : snapshot.mode);

            writer.PropertyName("modeLabelZh");
            writer.Write(snapshot.modeLabelZh == null ? string.Empty : snapshot.modeLabelZh);

            writer.PropertyName("triggersToday");
            writer.Write(snapshot.triggersToday);

            writer.PropertyName("manualToday");
            writer.Write(snapshot.manualToday);

            writer.PropertyName("randomToday");
            writer.Write(snapshot.randomToday);

            writer.PropertyName("triggersTotal");
            writer.Write(snapshot.triggersTotal);

            writer.PropertyName("cooldownDaysRemaining");
            writer.Write(snapshot.cooldownDaysRemaining);

            writer.PropertyName("activeGameDisasters");
            writer.Write(snapshot.activeGameDisasters);

            writer.PropertyName("gameActivityText");
            writer.Write(snapshot.gameActivityText == null ? string.Empty : snapshot.gameActivityText);

            // ===== 累计统计 =====
            writer.PropertyName("destroyedTotal");
            writer.Write(snapshot.destroyedTotal);

            writer.PropertyName("marketShocksTotal");
            writer.Write(snapshot.marketShocksTotal);

            writer.PropertyName("appliedTotal");
            writer.Write(snapshot.appliedTotal);

            // ===== 桥接状态 =====
            writer.PropertyName("bridgeReady");
            writer.Write(snapshot.bridgeReady);

            writer.PropertyName("bridgeCustomApiReady");
            writer.Write(snapshot.bridgeCustomApiReady);

            writer.PropertyName("bridgeCatalogFromBridge");
            writer.Write(snapshot.bridgeCatalogFromBridge);

            writer.PropertyName("bridgeCatalogRevision");
            writer.Write(snapshot.bridgeCatalogRevision);

            writer.PropertyName("bridgeSectorReady");
            writer.Write(snapshot.bridgeSectorReady);

            writer.PropertyName("bridgeAssetTargetId");
            writer.Write(snapshot.bridgeAssetTargetId == null ? string.Empty : snapshot.bridgeAssetTargetId);

            writer.PropertyName("bridgeAssetSymbol");
            writer.Write(snapshot.bridgeAssetSymbol == null ? string.Empty : snapshot.bridgeAssetSymbol);

            // ===== prefab 扫描结论 =====
            writer.PropertyName("prefabScanText");
            writer.Write(snapshot.prefabScanText == null ? string.Empty : snapshot.prefabScanText);

            writer.PropertyName("prefabScannedTotal");
            writer.Write(snapshot.prefabScannedTotal);

            writer.PropertyName("prefabMatchedTotal");
            writer.Write(snapshot.prefabMatchedTotal);

            // ===== 设置镜像 =====
            writer.PropertyName("settings");
            WriteSettings(writer, snapshot.settings);

            // ===== 灾害目录 =====
            writer.PropertyName("kinds");
            List<DisasterKindView> kinds = snapshot.kinds;
            if (kinds == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)kinds.Count);
                for (int i = 0; i < kinds.Count; i++)
                {
                    WriteKind(writer, kinds[i]);
                }
            }

            writer.ArrayEnd();

            // ===== 公示记录 =====
            writer.PropertyName("records");
            List<DisasterRecordView> records = snapshot.records;
            if (records == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)records.Count);
                for (int i = 0; i < records.Count; i++)
                {
                    WriteRecord(writer, records[i]);
                }
            }

            writer.ArrayEnd();

            writer.TypeEnd();
        }

        private static void WriteSettings(IJsonWriter writer, DisasterSettingsView settings)
        {
            if (settings == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("NaturalDisaster.DisasterSettingsView");

            writer.PropertyName("enabled");
            writer.Write(settings.enabled);

            writer.PropertyName("mode");
            writer.Write(settings.mode == null ? string.Empty : settings.mode);

            writer.PropertyName("chancePercentPerDay");
            writer.Write(settings.chancePercentPerDay);

            writer.PropertyName("defaultSeverity");
            writer.Write(settings.defaultSeverity);

            writer.PropertyName("dailyLimit");
            writer.Write(settings.dailyLimit);

            writer.PropertyName("manualDailyLimit");
            writer.Write(settings.manualDailyLimit);

            writer.PropertyName("randomDailyLimit");
            writer.Write(settings.randomDailyLimit);

            writer.PropertyName("randomMinIntervalDays");
            writer.Write(settings.randomMinIntervalDays);

            writer.PropertyName("manualCooldownFrames");
            writer.Write(settings.manualCooldownFrames);

            writer.PropertyName("defaultRadiusScale");
            writer.Write(settings.defaultRadiusScale);

            writer.PropertyName("allowDestruction");
            writer.Write(settings.allowDestruction);

            writer.PropertyName("allowRealWeather");
            writer.Write(settings.allowRealWeather);

            writer.PropertyName("pushMarketShock");
            writer.Write(settings.pushMarketShock);

            writer.PropertyName("overrideMapSetting");
            writer.Write(settings.overrideMapSetting);

            writer.TypeEnd();
        }

        private static void WriteKind(IJsonWriter writer, DisasterKindView kind)
        {
            if (kind == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("NaturalDisaster.DisasterKindView");

            writer.PropertyName("id");
            writer.Write(kind.id == null ? string.Empty : kind.id);

            writer.PropertyName("nameZh");
            writer.Write(kind.nameZh == null ? string.Empty : kind.nameZh);

            writer.PropertyName("nameEn");
            writer.Write(kind.nameEn == null ? string.Empty : kind.nameEn);

            writer.PropertyName("simulated");
            writer.Write(kind.simulated);

            writer.PropertyName("family");
            writer.Write(kind.family == null ? string.Empty : kind.family);

            writer.PropertyName("familyLabelZh");
            writer.Write(kind.familyLabelZh == null ? string.Empty : kind.familyLabelZh);

            writer.PropertyName("familyLabelEn");
            writer.Write(kind.familyLabelEn == null ? string.Empty : kind.familyLabelEn);

            writer.PropertyName("summaryZh");
            writer.Write(kind.summaryZh == null ? string.Empty : kind.summaryZh);

            writer.PropertyName("summaryEn");
            writer.Write(kind.summaryEn == null ? string.Empty : kind.summaryEn);

            writer.PropertyName("available");
            writer.Write(kind.available);

            writer.PropertyName("prefabName");
            writer.Write(kind.prefabName == null ? string.Empty : kind.prefabName);

            writer.PropertyName("unavailableReasonZh");
            writer.Write(kind.unavailableReasonZh == null ? string.Empty : kind.unavailableReasonZh);

            writer.PropertyName("unavailableReasonEn");
            writer.Write(kind.unavailableReasonEn == null ? string.Empty : kind.unavailableReasonEn);

            writer.PropertyName("industriesText");
            writer.Write(kind.industriesText == null ? string.Empty : kind.industriesText);

            writer.PropertyName("preferredSector");
            writer.Write(kind.preferredSector == null ? string.Empty : kind.preferredSector);

            writer.PropertyName("radiusCells");
            writer.Write(kind.radiusCells);

            writer.PropertyName("targets");
            writer.Write(kind.targets);

            writer.PropertyName("lastTriggeredDay");
            writer.Write(kind.lastTriggeredDay);

            writer.PropertyName("notesWaterNotSimulated");
            writer.Write(kind.notesWaterNotSimulated);

            writer.PropertyName("severityHintZh");
            writer.Write(kind.severityHintZh == null ? string.Empty : kind.severityHintZh);

            writer.TypeEnd();
        }

        private static void WriteRecord(IJsonWriter writer, DisasterRecordView record)
        {
            if (record == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("NaturalDisaster.DisasterRecordView");

            writer.PropertyName("seq");
            writer.Write(record.seq);

            writer.PropertyName("kindId");
            writer.Write(record.kindId == null ? string.Empty : record.kindId);

            writer.PropertyName("nameZh");
            writer.Write(record.nameZh == null ? string.Empty : record.nameZh);

            writer.PropertyName("nameEn");
            writer.Write(record.nameEn == null ? string.Empty : record.nameEn);

            writer.PropertyName("simulated");
            writer.Write(record.simulated);

            writer.PropertyName("severity");
            writer.Write(record.severity);

            writer.PropertyName("severityLabelZh");
            writer.Write(record.severityLabelZh == null ? string.Empty : record.severityLabelZh);

            writer.PropertyName("severityLabelEn");
            writer.Write(record.severityLabelEn == null ? string.Empty : record.severityLabelEn);

            writer.PropertyName("summaryZh");
            writer.Write(record.summaryZh == null ? string.Empty : record.summaryZh);

            writer.PropertyName("modeLabelZh");
            writer.Write(record.modeLabelZh == null ? string.Empty : record.modeLabelZh);

            writer.PropertyName("manual");
            writer.Write(record.manual);

            writer.PropertyName("dayIndex");
            writer.Write(record.dayIndex);

            writer.PropertyName("timeText");
            writer.Write(record.timeText == null ? string.Empty : record.timeText);

            writer.PropertyName("originText");
            writer.Write(record.originText == null ? string.Empty : record.originText);

            writer.PropertyName("radiusCells");
            writer.Write(record.radiusCells);

            writer.PropertyName("targetsRequested");
            writer.Write(record.targetsRequested);

            writer.PropertyName("targetsSelected");
            writer.Write(record.targetsSelected);

            writer.PropertyName("destroyedObserved");
            writer.Write(record.destroyedObserved);

            writer.PropertyName("ignitedObserved");
            writer.Write(record.ignitedObserved);

            writer.PropertyName("gameSideApplied");
            writer.Write(record.gameSideApplied);

            writer.PropertyName("gameSideNoteZh");
            writer.Write(record.gameSideNoteZh == null ? string.Empty : record.gameSideNoteZh);

            writer.PropertyName("gameSideNoteEn");
            writer.Write(record.gameSideNoteEn == null ? string.Empty : record.gameSideNoteEn);

            writer.PropertyName("prefabName");
            writer.Write(record.prefabName == null ? string.Empty : record.prefabName);

            writer.PropertyName("industriesText");
            writer.Write(record.industriesText == null ? string.Empty : record.industriesText);

            writer.PropertyName("marketChannel");
            writer.Write(record.marketChannel == null ? string.Empty : record.marketChannel);

            writer.PropertyName("marketChannelLabelZh");
            writer.Write(record.marketChannelLabelZh == null ? string.Empty : record.marketChannelLabelZh);

            writer.PropertyName("marketPlanCount");
            writer.Write(record.marketPlanCount);

            writer.PropertyName("marketMagnitude");
            writer.Write(record.marketMagnitude);

            writer.PropertyName("marketTarget");
            writer.Write(record.marketTarget == null ? string.Empty : record.marketTarget);

            writer.PropertyName("marketEventsText");
            writer.Write(record.marketEventsText == null ? string.Empty : record.marketEventsText);

            writer.PropertyName("assetsText");
            writer.Write(record.assetsText == null ? string.Empty : record.assetsText);

            writer.PropertyName("bridgeConnected");
            writer.Write(record.bridgeConnected);

            writer.PropertyName("marketNoteZh");
            writer.Write(record.marketNoteZh == null ? string.Empty : record.marketNoteZh);

            writer.TypeEnd();
        }
    }
}
