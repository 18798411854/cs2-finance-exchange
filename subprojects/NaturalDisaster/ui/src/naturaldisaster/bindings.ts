import { bindValue, trigger } from "cs2/api";
import { DisasterSnapshot, EMPTY_SNAPSHOT } from "naturaldisaster/types";

/**
 * 绑定约定（重要，来自主模组的实战教训）：
 *
 * C# 侧的触发器注册为 Colossal.UI.Binding.RawTriggerBinding，
 * 其回调签名是 Action<IJsonReader>，对应的 JS API 是 trigger(group, name, ...args)。
 *
 * **不能用 bindTriggerWithArgs**：那是配对类型化 TriggerBinding<T1..T3> 的，
 * 与 RawTriggerBinding 错配时调用会被**静默丢弃**，游戏内表现为"按钮点了没反应"。
 * 类型化 TriggerBinding 最多只支持 3 个参数 —— 统一用 trigger。
 */

/** 面板 group 名固定为 NaturalDisaster（必须与 C# 的 kGroup 一致）。 */
const GROUP = "NaturalDisaster";

export const snapshotBinding = bindValue<DisasterSnapshot>(
  GROUP,
  "snapshot",
  EMPTY_SNAPSHOT,
);

// ── 触发灾害 ────────────────────────────────────────────────

/**
 * 触发一场灾害。真正的 ECS 写入由 C# 侧（模拟线程）完成，
 * 这里只是把请求入队；成功与否通过快照的 `statusMessage` 回读。
 */
export const triggerDisaster = (kindId: string, severity: number) =>
  trigger(GROUP, "triggerDisaster", kindId, severity);

// ── 设置：总开关 / 模式 / 频率 / 严重度 ──────────────────────

export const setEnabled = (enabled: boolean) =>
  // 布尔转 1/0：Cohtml 遇到布尔实参会丢弃它及其后的参数（2026-11-14 实测）。
  trigger(GROUP, "setEnabled", enabled ? 1 : 0);

export const setRandomEnabled = (enabled: boolean) =>
  trigger(GROUP, "setRandomEnabled", enabled ? 1 : 0);

/** 随机频率（每游戏日 %，0..100）。 */
export const setChance = (percent: number) => trigger(GROUP, "setChance", percent);

/** 默认严重度（1..4）。 */
export const setSeverity = (severity: number) => trigger(GROUP, "setSeverity", severity);

// ── 设置：节流与上限 ────────────────────────────────────────

export const setDailyLimit = (value: number) => trigger(GROUP, "setDailyLimit", value);

export const setManualDailyLimit = (value: number) =>
  trigger(GROUP, "setManualDailyLimit", value);

export const setRandomDailyLimit = (value: number) =>
  trigger(GROUP, "setRandomDailyLimit", value);

export const setMinInterval = (days: number) => trigger(GROUP, "setMinInterval", days);

export const setCooldownSeconds = (seconds: number) =>
  trigger(GROUP, "setCooldownSeconds", seconds);

// ── 设置：行为开关 ──────────────────────────────────────────

export const setAllowDestruction = (enabled: boolean) =>
  trigger(GROUP, "setAllowDestruction", enabled ? 1 : 0);

export const setAllowRealWeather = (enabled: boolean) =>
  trigger(GROUP, "setAllowRealWeather", enabled ? 1 : 0);

export const setPushMarketShock = (enabled: boolean) =>
  trigger(GROUP, "setPushMarketShock", enabled ? 1 : 0);

export const setOverrideMapSetting = (enabled: boolean) =>
  trigger(GROUP, "setOverrideMapSetting", enabled ? 1 : 0);

// ── 维护操作（无参数，必须显式传空参调用）────────────────────

/** 清空公示记录（不影响统计与已发生的灾害）。 */
export const clearRecords = () => trigger(GROUP, "clearRecords");

/** 恢复本模组默认设置。 */
export const resetSettings = () => trigger(GROUP, "resetSettings");

/** 重新扫描游戏内的灾害 prefab（换版本/装 DLC 后用）。 */
export const rescanPrefabs = () => trigger(GROUP, "rescanPrefabs");
