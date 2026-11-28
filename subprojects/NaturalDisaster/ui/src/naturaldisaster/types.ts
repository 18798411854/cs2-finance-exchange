/**
 * 快照契约（**冻结**）。
 *
 * 字段名与 C# 侧 `src\UI\DisasterSnapshotWriter.cs` 逐字一致，
 * 由 `tools\verify-contract.cmd` 交叉校验；改名必须两边同时改并通过校验。
 */

/** 设置镜像：唯一事实来源是 `Setting.Current`，这里只是回显。 */
export interface DisasterSettingsView {
  enabled: boolean;
  mode: string;
  chancePercentPerDay: number;
  defaultSeverity: number;
  dailyLimit: number;
  manualDailyLimit: number;
  randomDailyLimit: number;
  randomMinIntervalDays: number;
  manualCooldownFrames: number;
  defaultRadiusScale: number;
  allowDestruction: boolean;
  allowRealWeather: boolean;
  pushMarketShock: boolean;
  overrideMapSetting: boolean;
}

/** 一个灾害条目。 */
export interface DisasterKindView {
  id: string;
  nameZh: string;
  nameEn: string;
  /** true = 模拟灾害（界面必须显式标注）。 */
  simulated: boolean;
  family: string;
  familyLabelZh: string;
  familyLabelEn: string;
  summaryZh: string;
  summaryEn: string;
  /** 运行时 prefab 枚举结论：当前游戏内容里能不能真的触发。 */
  available: boolean;
  prefabName: string;
  unavailableReasonZh: string;
  unavailableReasonEn: string;
  industriesText: string;
  preferredSector: string;
  radiusCells: number;
  targets: number;
  lastTriggeredDay: number;
  notesWaterNotSimulated: boolean;
  severityHintZh: string;
}

/** 一条公示记录（所有格式化都在 C# 侧做完）。 */
export interface DisasterRecordView {
  seq: number;
  kindId: string;
  nameZh: string;
  nameEn: string;
  simulated: boolean;
  severity: number;
  severityLabelZh: string;
  severityLabelEn: string;
  summaryZh: string;
  modeLabelZh: string;
  manual: boolean;
  dayIndex: number;
  timeText: string;
  originText: string;
  radiusCells: number;
  targetsRequested: number;
  targetsSelected: number;
  destroyedObserved: number;
  ignitedObserved: number;
  gameSideApplied: boolean;
  gameSideNoteZh: string;
  gameSideNoteEn: string;
  prefabName: string;
  industriesText: string;
  marketChannel: string;
  marketChannelLabelZh: string;
  marketPlanCount: number;
  marketMagnitude: number;
  marketTarget: string;
  marketEventsText: string;
  assetsText: string;
  bridgeConnected: boolean;
  marketNoteZh: string;
}

/** 界面快照。 */
export interface DisasterSnapshot {
  revision: number;
  statusMessage: string;
  cityName: string;

  enabled: boolean;
  mapAllowsDisasters: boolean;
  overridingMapSetting: boolean;
  effectiveAllowed: boolean;
  blockedReasonZh: string;
  blockedReasonEn: string;

  mode: string;
  modeLabelZh: string;
  triggersToday: number;
  manualToday: number;
  randomToday: number;
  triggersTotal: number;
  cooldownDaysRemaining: number;
  activeGameDisasters: number;
  gameActivityText: string;

  destroyedTotal: number;
  marketShocksTotal: number;
  appliedTotal: number;

  bridgeReady: boolean;
  bridgeCustomApiReady: boolean;
  bridgeCatalogFromBridge: boolean;
  bridgeCatalogRevision: number;
  bridgeSectorReady: boolean;
  bridgeAssetTargetId: string;
  bridgeAssetSymbol: string;

  prefabScanText: string;
  prefabScannedTotal: number;
  prefabMatchedTotal: number;

  settings: DisasterSettingsView;
  kinds: DisasterKindView[];
  records: DisasterRecordView[];
}

const DEFAULT_SETTINGS: DisasterSettingsView = {
  enabled: false,
  mode: "manual",
  chancePercentPerDay: 0,
  defaultSeverity: 2,
  dailyLimit: 0,
  manualDailyLimit: 0,
  randomDailyLimit: 0,
  randomMinIntervalDays: 0,
  manualCooldownFrames: 0,
  defaultRadiusScale: 0,
  allowDestruction: false,
  allowRealWeather: false,
  pushMarketShock: false,
  overrideMapSetting: false,
};

/**
 * 空快照。
 *
 * ⚠️ 全部给零值 + false：界面靠 `bridgeReady` / `available` / `prefabScannedTotal`
 * 这些**标志位**区分"未连接/未探测"与"真的是 0"，绝不把 0 当真实数据。
 */
export const EMPTY_SNAPSHOT: DisasterSnapshot = {
  revision: 0,
  statusMessage: "",
  cityName: "",
  enabled: false,
  mapAllowsDisasters: true,
  overridingMapSetting: false,
  effectiveAllowed: false,
  blockedReasonZh: "",
  blockedReasonEn: "",
  mode: "manual",
  modeLabelZh: "",
  triggersToday: 0,
  manualToday: 0,
  randomToday: 0,
  triggersTotal: 0,
  cooldownDaysRemaining: 0,
  activeGameDisasters: 0,
  gameActivityText: "",
  destroyedTotal: 0,
  marketShocksTotal: 0,
  appliedTotal: 0,
  bridgeReady: false,
  bridgeCustomApiReady: false,
  bridgeCatalogFromBridge: false,
  bridgeCatalogRevision: 0,
  bridgeSectorReady: false,
  bridgeAssetTargetId: "",
  bridgeAssetSymbol: "",
  prefabScanText: "",
  prefabScannedTotal: 0,
  prefabMatchedTotal: 0,
  settings: DEFAULT_SETTINGS,
  kinds: [],
  records: [],
};

/** 严重度档位（与 C# `DisasterSeverity` 一致）。 */
export const SEVERITY_LABELS: { value: number; label: string }[] = [
  { value: 1, label: "轻微" },
  { value: 2, label: "中等" },
  { value: 3, label: "严重" },
  { value: 4, label: "灾难" },
];
