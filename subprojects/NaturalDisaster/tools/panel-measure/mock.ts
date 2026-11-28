import { DisasterSnapshot } from "naturaldisaster/types";

/**
 * 测量用的假快照。
 *
 * 刻意做**两档**内容量：
 *   * `full`：满目录 10 个灾害 + 40 条公示记录 ⇒ 必然超出可视高度（验证"该出滚动条"）；
 *   * `tiny`：2 个灾害 + 1 条记录 ⇒ 必然装得下（验证"不该出滚动条 / 整条隐藏"）。
 */

const INDUSTRIES = "林业、石油、矿石、农业、制造业、办公 / 金融";

const FAMILIES: { id: string; zh: string; en: string }[] = [
  { id: "weather", zh: "气象灾害", en: "Weather" },
  { id: "fire", zh: "火灾", en: "Fire" },
  { id: "water", zh: "水患", en: "Water" },
  { id: "ground", zh: "地质灾害（模拟）", en: "Geological (simulated)" },
];

const KINDS: { id: string; zh: string; en: string; family: string; simulated: boolean }[] = [
  { id: "tornado", zh: "龙卷风", en: "Tornado", family: "weather", simulated: false },
  { id: "hailstorm", zh: "冰雹暴", en: "Hail Storm", family: "weather", simulated: false },
  { id: "thunderstorm", zh: "雷暴与雷击", en: "Thunderstorm", family: "weather", simulated: false },
  { id: "building_fire", zh: "建筑火灾", en: "Building Fire", family: "fire", simulated: false },
  { id: "forest_fire", zh: "森林火灾", en: "Forest Fire", family: "fire", simulated: false },
  { id: "flood", zh: "洪水 / 内涝", en: "Flood", family: "water", simulated: false },
  { id: "tsunami", zh: "海啸", en: "Tsunami", family: "water", simulated: false },
  { id: "earthquake", zh: "地震", en: "Earthquake", family: "ground", simulated: true },
  { id: "meteor", zh: "陨石", en: "Meteor", family: "ground", simulated: true },
  { id: "sinkhole", zh: "天坑", en: "Sinkhole", family: "ground", simulated: true },
];

function buildKind(index: number): any {
  const kind = KINDS[index % KINDS.length];
  const family = FAMILIES.filter((item) => item.id === kind.family)[0];
  return {
    id: kind.id,
    nameZh: kind.zh,
    nameEn: kind.en,
    simulated: kind.simulated,
    family: kind.family,
    familyLabelZh: family ? family.zh : kind.family,
    familyLabelEn: family ? family.en : kind.family,
    summaryZh:
      "这是一段用来撑高度的说明文字：灾害会沿路径卷入并摧毁建筑与树木，附带雷击起火，" +
      "并可能演变为城区大火；严重度越高，影响半径与波及建筑数越大。",
    summaryEn: "Long English summary used to stretch the layout for measurement.",
    available: true,
    prefabName: "Tornado",
    unavailableReasonZh: "",
    unavailableReasonEn: "",
    industriesText: INDUSTRIES,
    preferredSector: "Industry",
    radiusCells: 23.8,
    targets: 42,
    lastTriggeredDay: 128,
    notesWaterNotSimulated: kind.family === "water",
    severityHintZh: "严重 · 半径 23.8 格 · 目标 42",
  };
}

function buildRecord(index: number): any {
  return {
    seq: 100 - index,
    kindId: "earthquake",
    nameZh: "地震",
    nameEn: "Earthquake",
    simulated: true,
    severity: 3,
    severityLabelZh: "严重",
    severityLabelEn: "Severe",
    summaryZh: "严重·模拟·地震",
    modeLabelZh: index % 2 === 0 ? "手动触发" : "随机发生",
    manual: index % 2 === 0,
    dayIndex: 128 - index,
    timeText: "第 3 年 第 128 天 08:05",
    originText: "(1204, -382)",
    radiusCells: 37.5,
    targetsRequested: 68,
    targetsSelected: 63,
    destroyedObserved: 41,
    ignitedObserved: 7,
    gameSideApplied: true,
    gameSideNoteZh:
      "**模拟灾害**：已实例化游戏的「摧毁」事件 prefab（来源 Building Collapse），摧毁与废墟簿记由游戏完成。",
    gameSideNoteEn: "Simulated disaster applied through the game's destruction event prefab.",
    prefabName: "Building Collapse",
    industriesText: INDUSTRIES,
    marketChannel: "custom",
    marketChannelLabelZh: "主模组自定义事件（按严重度精确下发）",
    marketPlanCount: 1,
    marketMagnitude: 17,
    marketTarget: "板块：工业",
    marketEventsText: "—",
    assetsText: "—",
    bridgeConnected: true,
    marketNoteZh: "",
  };
}

function baseSnapshot(): DisasterSnapshot {
  return {
    revision: 42,
    statusMessage: "严重·模拟·地震：已在游戏内落地，1 次市场冲击",
    cityName: "测量城 Measurement City",
    enabled: true,
    mapAllowsDisasters: true,
    overridingMapSetting: false,
    effectiveAllowed: true,
    blockedReasonZh: "",
    blockedReasonEn: "",
    mode: "manual",
    modeLabelZh: "仅手动",
    triggersToday: 2,
    manualToday: 2,
    randomToday: 0,
    triggersTotal: 17,
    cooldownDaysRemaining: 1,
    activeGameDisasters: 3,
    gameActivityText: "气象 1 · 燃烧 2 · 淹没 0 · 废墟 41",
    destroyedTotal: 213,
    marketShocksTotal: 9,
    appliedTotal: 17,
    bridgeReady: true,
    bridgeCustomApiReady: true,
    bridgeCatalogFromBridge: true,
    bridgeCatalogRevision: 3,
    bridgeSectorReady: true,
    bridgeAssetTargetId: "asset-7",
    bridgeAssetSymbol: "METAL",
    prefabScanText:
      "候选 prefab 10 个，归类成功 7 个；气象：Hail Storm / Lightning Strike / Tornado；" +
      "火灾：Building Fire / Forest Fire；水患：Flood / Tsunami；摧毁来源：Building Collapse；" +
      "已排除（语义不符，不参与匹配）：Lose Control Accident",
    prefabScannedTotal: 10,
    prefabMatchedTotal: 7,
    settings: {
      enabled: true,
      mode: "manual",
      chancePercentPerDay: 12,
      defaultSeverity: 3,
      dailyLimit: 3,
      manualDailyLimit: 2,
      randomDailyLimit: 1,
      randomMinIntervalDays: 2,
      manualCooldownFrames: 300,
      defaultRadiusScale: 1,
      allowDestruction: true,
      allowRealWeather: true,
      pushMarketShock: true,
      overrideMapSetting: false,
    },
    kinds: [],
    records: [],
  };
}

/** 满内容快照（必然溢出）。 */
export function makeFullSnapshot(): DisasterSnapshot {
  const snapshot = baseSnapshot();
  const kinds: any[] = [];
  for (let i = 0; i < KINDS.length; i++) {
    kinds.push(buildKind(i));
  }

  const records: any[] = [];
  for (let i = 0; i < 40; i++) {
    records.push(buildRecord(i));
  }

  snapshot.kinds = kinds;
  snapshot.records = records;
  return snapshot;
}

/** 极简快照（必然装得下 ⇒ 滚动条必须整条消失）。 */
export function makeTinySnapshot(): DisasterSnapshot {
  const snapshot = baseSnapshot();
  snapshot.kinds = [buildKind(3), buildKind(4)];
  snapshot.records = [buildRecord(0)];
  snapshot.statusMessage = "轻微·真实·建筑火灾：已在游戏内落地，1 次市场冲击";
  return snapshot;
}
