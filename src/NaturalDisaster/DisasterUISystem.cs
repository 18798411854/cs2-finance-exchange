using Colossal.UI.Binding;
using Game.UI;
using FinanceExchange.NaturalDisaster.Domain;
using System;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster
{
    /// <summary>
    /// 界面系统：向 cohtml 暴露一个只读快照 + 一组触发器。
    ///
    /// **绑定配对约定（必须遵守）**：
    ///   值绑定   C# ValueBinding&lt;T&gt;   ↔ JS bindValue(group, name, default)
    ///   触发器   C# **RawTriggerBinding** ↔ JS `trigger(group, name, ...args)`
    ///
    /// 千万不要在 JS 侧用 bindTriggerWithArgs —— 那是配对**类型化** TriggerBinding&lt;T1..T3&gt;
    /// 的，与 RawTriggerBinding 错配时调用会被**静默丢弃**，表现为"按钮点了没反应"
    /// （主模组曾因此所有下单按钮全部失效）。类型化 TriggerBinding 最多 3 个参数。
    ///
    /// 设置类触发器写的都是 **`Setting.Current` 的同一份字段**
    /// （面板与游戏设置页共用一个对象），写后立即 `ApplyAndSave()` 持久化，
    /// 因此结构上不可能出现"面板值与设置页不一致"。
    /// </summary>
    public sealed class DisasterUISystem : UISystemBase
    {
        private const string kGroup = "NaturalDisaster";

        /// <summary>快照重推的最小间隔（帧）。避免每帧都往 cohtml 塞一份 JSON。</summary>
        private const int kMinPushFrames = 10;

        private ValueBinding<DisasterSnapshot> m_SnapshotBinding;
        private int m_LastRevision = -1;
        private int m_LastPushFrame;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_SnapshotBinding = new ValueBinding<DisasterSnapshot>(
                kGroup,
                "snapshot",
                DisasterStore.BuildSnapshot(),
                new DisasterSnapshotWriter(),
                EqualityComparer<DisasterSnapshot>.Default);

            AddBinding(m_SnapshotBinding);

            // ===== 触发灾害（kindId, severity）=====
            AddBinding(new RawTriggerBinding(kGroup, "triggerDisaster", OnTriggerDisaster));

            // ===== 设置：总开关 / 模式 / 频率 / 严重度 =====
            AddBinding(new RawTriggerBinding(kGroup, "setEnabled", OnSetEnabled));
            AddBinding(new RawTriggerBinding(kGroup, "setRandomEnabled", OnSetRandomEnabled));
            AddBinding(new RawTriggerBinding(kGroup, "setChance", OnSetChance));
            AddBinding(new RawTriggerBinding(kGroup, "setSeverity", OnSetSeverity));

            // ===== 设置：节流与上限 =====
            AddBinding(new RawTriggerBinding(kGroup, "setDailyLimit", OnSetDailyLimit));
            AddBinding(new RawTriggerBinding(kGroup, "setManualDailyLimit", OnSetManualDailyLimit));
            AddBinding(new RawTriggerBinding(kGroup, "setRandomDailyLimit", OnSetRandomDailyLimit));
            AddBinding(new RawTriggerBinding(kGroup, "setMinInterval", OnSetMinInterval));
            AddBinding(new RawTriggerBinding(kGroup, "setCooldownSeconds", OnSetCooldownSeconds));

            // ===== 设置：行为开关 =====
            AddBinding(new RawTriggerBinding(kGroup, "setAllowDestruction", OnSetAllowDestruction));
            AddBinding(new RawTriggerBinding(kGroup, "setAllowRealWeather", OnSetAllowRealWeather));
            AddBinding(new RawTriggerBinding(kGroup, "setPushMarketShock", OnSetPushMarketShock));
            AddBinding(new RawTriggerBinding(kGroup, "setOverrideMapSetting", OnSetOverrideMapSetting));

            // ===== 维护操作（无参数）=====
            AddBinding(new RawTriggerBinding(kGroup, "clearRecords", OnClearRecords));
            AddBinding(new RawTriggerBinding(kGroup, "resetSettings", OnResetSettings));
            AddBinding(new RawTriggerBinding(kGroup, "rescanPrefabs", OnRescanPrefabs));
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();

            int revision = DisasterStore.Revision;
            if (revision == m_LastRevision)
            {
                return;
            }

            int frame = UnityEngine.Time.frameCount;
            if (frame - m_LastPushFrame < kMinPushFrames)
            {
                return;
            }

            m_LastRevision = revision;
            m_LastPushFrame = frame;
            m_SnapshotBinding.Update(DisasterStore.BuildSnapshot());
        }

        // =====================================================================
        // 触发器实现
        //
        // 重要：RawTriggerBinding 的回调运行在 UI 线程，
        // **绝不能把异常抛出去**（会中断整个 UI 更新），因此每个入口都包 try/catch。
        // =====================================================================

/// <summary>
        /// 容错读布尔：JS 侧可能发 true/false、1/0 或 "true"。
        /// 背景（2026-11-14 实测）：Cohtml 的 trigger 遇到布尔实参会把它**及其后的参数**静默丢弃
        /// （期权买入当时只收到 2/4 个参数）。界面现已一律改传 1/0；这里同时接受两种形态。
        /// </summary>
        private static bool ReadBoolArg(IJsonReader reader)
        {
            try
            {
                int flag;
                reader.Read(out flag);
                return flag != 0;
            }
            catch
            {
            }

            try
            {
                bool boolean;
                reader.Read(out boolean);
                return boolean;
            }
            catch
            {
            }

            try
            {
                string text;
                reader.Read(out text);
                return !string.IsNullOrEmpty(text) && (text == "true" || text == "1" || text == "True");
            }
            catch
            {
            }

            return false;
        }

        private static void OnTriggerDisaster(IJsonReader reader)
        {
            try
            {
                string kindId;
                if (!ReadString(reader, out kindId))
                {
                    return;
                }

                double severityValue;
                int severity;
                if (ReadDouble(reader, out severityValue))
                {
                    severity = (int)Math.Round(severityValue, MidpointRounding.AwayFromZero);
                }
                else
                {
                    Setting setting = Setting.Current;
                    severity = setting == null ? DisasterSeverity.Moderate : setting.NormalizedSeverity();
                }

                if (!DisasterStore.RequestTrigger(kindId, severity))
                {
                    DisasterStore.ReportMessage("未知的灾害：" + kindId);
                }
            }
            catch (Exception exception)
            {
                Mod.log.Warn("triggerDisaster failed: " + exception.Message);
            }
        }

        private static void OnSetEnabled(IJsonReader reader)
        {
            WriteBool(reader, "setEnabled", delegate (Setting setting, bool value)
            {
                setting.Enabled = value;
            });
        }

        private static void OnSetRandomEnabled(IJsonReader reader)
        {
            WriteBool(reader, "setRandomEnabled", delegate (Setting setting, bool value)
            {
                setting.RandomEnabled = value;
            });
        }

        private static void OnSetAllowDestruction(IJsonReader reader)
        {
            WriteBool(reader, "setAllowDestruction", delegate (Setting setting, bool value)
            {
                setting.AllowDestruction = value;
            });
        }

        private static void OnSetAllowRealWeather(IJsonReader reader)
        {
            WriteBool(reader, "setAllowRealWeather", delegate (Setting setting, bool value)
            {
                setting.AllowRealWeather = value;
            });
        }

        private static void OnSetPushMarketShock(IJsonReader reader)
        {
            WriteBool(reader, "setPushMarketShock", delegate (Setting setting, bool value)
            {
                setting.PushMarketShock = value;
            });
        }

        private static void OnSetOverrideMapSetting(IJsonReader reader)
        {
            WriteBool(reader, "setOverrideMapSetting", delegate (Setting setting, bool value)
            {
                setting.OverrideMapDisasters = value;
            });
        }

        private static void OnSetChance(IJsonReader reader)
        {
            WriteNumber(reader, "setChance", delegate (Setting setting, double value)
            {
                setting.RandomChancePercentPerDay = (float)DisasterRules.Clamp(value, 0d, 100d);
            });
        }

        private static void OnSetSeverity(IJsonReader reader)
        {
            WriteInteger(reader, "setSeverity", delegate (Setting setting, int value)
            {
                setting.DefaultSeverity = DisasterRules.ClampInt(value, DisasterSeverity.Min, DisasterSeverity.Max);
            });
        }

        private static void OnSetDailyLimit(IJsonReader reader)
        {
            WriteInteger(reader, "setDailyLimit", delegate (Setting setting, int value)
            {
                setting.DailyLimit = DisasterRules.ClampInt(value, 0, 20);
            });
        }

        private static void OnSetManualDailyLimit(IJsonReader reader)
        {
            WriteInteger(reader, "setManualDailyLimit", delegate (Setting setting, int value)
            {
                setting.ManualDailyLimit = DisasterRules.ClampInt(value, 0, 20);
            });
        }

        private static void OnSetRandomDailyLimit(IJsonReader reader)
        {
            WriteInteger(reader, "setRandomDailyLimit", delegate (Setting setting, int value)
            {
                setting.RandomDailyLimit = DisasterRules.ClampInt(value, 0, 20);
            });
        }

        private static void OnSetMinInterval(IJsonReader reader)
        {
            WriteInteger(reader, "setMinInterval", delegate (Setting setting, int value)
            {
                setting.RandomMinIntervalDays = DisasterRules.ClampInt(value, 0, 30);
            });
        }

        private static void OnSetCooldownSeconds(IJsonReader reader)
        {
            WriteInteger(reader, "setCooldownSeconds", delegate (Setting setting, int value)
            {
                setting.ManualCooldownSeconds = DisasterRules.ClampInt(value, 0, 60);
            });
        }

        /// <summary>清空公示记录（不影响统计与已发生的灾害）。无参数。</summary>
        private static void OnClearRecords(IJsonReader reader)
        {
            try
            {
                DisasterStore.RequestClearRecords();
            }
            catch (Exception exception)
            {
                Mod.log.Warn("clearRecords failed: " + exception.Message);
            }
        }

        /// <summary>恢复本模组的默认设置（不动存档里的灾害记录）。无参数。</summary>
        private static void OnResetSettings(IJsonReader reader)
        {
            try
            {
                Setting setting = Setting.Current;
                if (setting == null)
                {
                    return;
                }

                setting.SetDefaults();
                Apply(setting, "resetSettings");
                DisasterStore.ReportMessage("已恢复默认设置。");
            }
            catch (Exception exception)
            {
                Mod.log.Warn("resetSettings failed: " + exception.Message);
            }
        }

        /// <summary>重新扫描游戏内的灾害 prefab。无参数。</summary>
        private static void OnRescanPrefabs(IJsonReader reader)
        {
            try
            {
                DisasterStore.RequestRescan();
                DisasterStore.ReportMessage("已请求重新探测灾害 prefab，下一 tick 生效。");
            }
            catch (Exception exception)
            {
                Mod.log.Warn("rescanPrefabs failed: " + exception.Message);
            }
        }

        // =====================================================================
        // 设置写入助手：读参数 → 写 Setting → ApplyAndSave
        // =====================================================================

        private delegate void SettingBoolWriter(Setting setting, bool value);

        private delegate void SettingNumberWriter(Setting setting, double value);

        private delegate void SettingIntegerWriter(Setting setting, int value);

        private static void WriteBool(IJsonReader reader, string name, SettingBoolWriter apply)
        {
            try
            {
                bool value;
                if (!ReadBool(reader, out value))
                {
                    return;
                }

                Setting setting = Setting.Current;
                if (setting == null)
                {
                    return;
                }

                apply(setting, value);
                Apply(setting, name);
            }
            catch (Exception exception)
            {
                Mod.log.Warn(name + " failed: " + exception.Message);
            }
        }

        private static void WriteNumber(IJsonReader reader, string name, SettingNumberWriter apply)
        {
            try
            {
                double value;
                if (!ReadDouble(reader, out value))
                {
                    return;
                }

                Setting setting = Setting.Current;
                if (setting == null)
                {
                    return;
                }

                apply(setting, value);
                Apply(setting, name);
            }
            catch (Exception exception)
            {
                Mod.log.Warn(name + " failed: " + exception.Message);
            }
        }

        private static void WriteInteger(IJsonReader reader, string name, SettingIntegerWriter apply)
        {
            try
            {
                double raw;
                if (!ReadDouble(reader, out raw))
                {
                    return;
                }

                Setting setting = Setting.Current;
                if (setting == null)
                {
                    return;
                }

                apply(setting, (int)Math.Round(raw, MidpointRounding.AwayFromZero));
                Apply(setting, name);
            }
            catch (Exception exception)
            {
                Mod.log.Warn(name + " failed: " + exception.Message);
            }
        }

        /// <summary>
        /// 持久化设置。`ApplyAndSave` 失败只记 warning，**不回滚**玩家的操作
        /// （内存态已切换，下一次成功保存会一并写入）。
        /// </summary>
        private static void Apply(Setting setting, string source)
        {
            try
            {
                setting.ApplyAndSave();
            }
            catch (Exception exception)
            {
                Mod.log.Warn("Could not persist setting (" + source + "): " + exception.Message);
            }
        }

        // =====================================================================
        // 参数读取助手：cohtml 传错类型时安全降级，绝不抛异常
        // =====================================================================

        private static bool ReadString(IJsonReader reader, out string value)
        {
            value = string.Empty;
            if (reader == null || reader.GetArgumentsCount() < 1)
            {
                return false;
            }

            try
            {
                reader.Read(out value);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("trigger argument is not a string: " + exception.Message);
                return false;
            }

            return !string.IsNullOrEmpty(value);
        }

        /// <summary>
        /// 读布尔参数：int(1/0)、bool、字符串三种形态都接受。
        /// 为什么不能只读 bool（2026-11-14 实测）：Cohtml 的 trigger 遇到布尔实参会把它**及其后的参数**
        /// 静默丢弃；界面已统一改传 1/0，这里必须同时接受数字，否则开关类触发器会以
        /// 「trigger argument is not a bool」为由静默失败（玩家看到的就是"点了没反应"）。
        /// </summary>
        private static bool ReadBool(IJsonReader reader, out bool value)
        {
            value = false;
            if (reader == null || reader.GetArgumentsCount() < 1)
            {
                return false;
            }

            try
            {
                int flag;
                reader.Read(out flag);
                value = flag != 0;
                return true;
            }
            catch
            {
            }

            try
            {
                bool boolean;
                reader.Read(out boolean);
                value = boolean;
                return true;
            }
            catch (Exception exception)
            {
                Mod.log.Warn("trigger argument is not a bool: " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// cohtml 传过来的数字统一按 double 读，再按需取整 ——
        /// 这样 JS 侧传 3 或 3.0 都不会失败。
        /// </summary>
        private static bool ReadDouble(IJsonReader reader, out double value)
        {
            value = 0d;
            if (reader == null || reader.GetArgumentsCount() < 1)
            {
                return false;
            }

            try
            {
                reader.Read(out value);
            }
            catch (Exception exception)
            {
                Mod.log.Warn("trigger argument is not a number: " + exception.Message);
                return false;
            }

            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
