using ExchangeBuilding.Domain;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace ExchangeBuilding
{
    /// <summary>
    /// 与主模组 FinanceExchange（天际线金融交易所）的**反射桥接**。
    ///
    /// 只做两件事，**不修改主模组源码**：
    ///   1. **读**主模组的真实数值：交易所等级、当前手续费率、当前授信系数；
    ///   2. **写**主模组的两个设置项（`FinanceExchange.Setting.TradingFeePercent` /
    ///      `BankCreditLimitFactor`）并调用它的公开方法 `ExchangeStore.SetCityBankSettings(...)`
    ///      让银行立即生效。
    ///
    /// 依据（主模组源码实测）：
    ///   * `src\Settings\Setting.cs`：`public static Setting Current;`、
    ///     `public float TradingFeePercent`（`[SettingsUIHidden]`，默认 0）、
    ///     `public float BankCreditLimitFactor`（默认 0.25）以及 5 个银行参数；
    ///   * `src\Domain\ExchangeStore.cs:2822`：`public static void SetCityBankSettings(
    ///     bool enabled, double depositBase, double loanBase, double spread, double limitFactor, bool accrueDaily)`；
    ///   * `ExchangeStore.BuildSnapshot().Account.ExchangeLevel`：交易所等级（int）。
    ///
    /// 失败即降级：任何一步拿不到就当作"主模组未连接"，**绝不抛进游戏循环**。
    /// </summary>
    internal static class FinanceBridge
    {
        private const string kMainAssembly = "FinanceExchange";
        private const string kSettingType = "FinanceExchange.Setting";
        private const string kStoreType = "FinanceExchange.Domain.ExchangeStore";
        private const string kSnapshotType = "FinanceExchange.Domain.ExchangeSnapshot";
        private const string kAccountType = "FinanceExchange.Domain.ExchangeAccount";

        private const int kRetryFrames = 300;

        private static bool s_Resolved;
        private static int s_NextRetryFrame;

        private static object s_SettingCurrent;
        private static PropertyInfo s_TradingFeePercent;
        private static PropertyInfo s_BankCreditLimitFactor;
        private static PropertyInfo s_CityBankEnabled;
        private static PropertyInfo s_BankDepositRateBase;
        private static PropertyInfo s_BankLoanRateBase;
        private static PropertyInfo s_BankCreditSpread;
        private static PropertyInfo s_BankAccrueDaily;
        private static MethodInfo s_ApplyAndSave;

        private static MethodInfo s_BuildSnapshot;
        private static MethodInfo s_SetCityBankSettings;
        private static FieldInfo s_SnapshotAccount;
        private static FieldInfo s_AccountExchangeLevel;

        public static bool IsReady
        {
            get
            {
                Resolve(0);
                return s_TradingFeePercent != null && s_BankCreditLimitFactor != null;
            }
        }

        /// <summary>交易所等级（拿不到返回 0）。</summary>
        public static int ExchangeLevel()
        {
            Resolve(0);
            if (s_BuildSnapshot == null || s_SnapshotAccount == null || s_AccountExchangeLevel == null)
            {
                return 0;
            }

            try
            {
                object snapshot = s_BuildSnapshot.Invoke(null, null);
                if (snapshot == null)
                {
                    return 0;
                }

                object account = s_SnapshotAccount.GetValue(snapshot);
                if (account == null)
                {
                    return 0;
                }

                object value = s_AccountExchangeLevel.GetValue(account);
                return value is int ? (int)value : 0;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: ExchangeLevel read failed: " + exception.Message);
                return 0;
            }
        }

        public static bool TryReadFeePercent(out double value)
        {
            value = 0d;
            Resolve(0);
            object setting = SettingObject();
            if (setting == null || s_TradingFeePercent == null)
            {
                return false;
            }

            try
            {
                object raw = s_TradingFeePercent.GetValue(setting, null);
                value = raw == null ? 0d : Convert.ToDouble(raw);
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: fee read failed: " + exception.Message);
                return false;
            }
        }

        public static bool TryReadCreditFactor(out double value)
        {
            value = 0d;
            Resolve(0);
            object setting = SettingObject();
            if (setting == null || s_BankCreditLimitFactor == null)
            {
                return false;
            }

            try
            {
                object raw = s_BankCreditLimitFactor.GetValue(setting, null);
                value = raw == null ? 0d : Convert.ToDouble(raw);
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: credit factor read failed: " + exception.Message);
                return false;
            }
        }

        /// <summary>把手续费率写回主模组设置（**只写这一个字段**）。</summary>
        public static bool TryWriteFeePercent(double value)
        {
            Resolve(0);
            object setting = SettingObject();
            if (setting == null || s_TradingFeePercent == null)
            {
                return false;
            }

            try
            {
                object current = s_TradingFeePercent.GetValue(setting, null);
                double now = current == null ? 0d : Convert.ToDouble(current);
                if (BuildingRules.NearlyEqual(now, value))
                {
                    return true; // 已经是目标值，不必写盘
                }

                s_TradingFeePercent.SetValue(setting, ConvertTo(s_TradingFeePercent.PropertyType, value), null);
                Save(setting);
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: fee write failed: " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 把授信系数写回主模组设置，并调用 <c>SetCityBankSettings</c> 让它**立刻**生效。
        /// </summary>
        public static bool TryWriteCreditFactor(double value)
        {
            Resolve(0);
            object setting = SettingObject();
            if (setting == null || s_BankCreditLimitFactor == null)
            {
                return false;
            }

            try
            {
                object current = s_BankCreditLimitFactor.GetValue(setting, null);
                double now = current == null ? 0d : Convert.ToDouble(current);
                bool changed = !BuildingRules.NearlyEqual(now, value);
                if (changed)
                {
                    s_BankCreditLimitFactor.SetValue(setting, ConvertTo(s_BankCreditLimitFactor.PropertyType, value), null);
                    Save(setting);
                }

                // 立刻让银行用上新系数（主模组每次读取 s_BankSettings，所以必须显式推一次）。
                PushBankSettings(setting, value);
                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: credit write failed: " + exception.Message);
                return false;
            }
        }

        private static void PushBankSettings(object setting, double limitFactor)
        {
            if (s_SetCityBankSettings == null)
            {
                return;
            }

            try
            {
                bool enabled = ReadBool(setting, s_CityBankEnabled, true);
                double deposit = ReadDouble(setting, s_BankDepositRateBase, 1.5d);
                double loan = ReadDouble(setting, s_BankLoanRateBase, 6d);
                double spread = ReadDouble(setting, s_BankCreditSpread, 3d);
                bool accrue = ReadBool(setting, s_BankAccrueDaily, true);

                s_SetCityBankSettings.Invoke(null, new object[] { enabled, deposit, loan, spread, limitFactor, accrue });
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: SetCityBankSettings failed: " + exception.Message);
            }
        }

        private static bool ReadBool(object setting, PropertyInfo property, bool fallback)
        {
            if (property == null)
            {
                return fallback;
            }

            try
            {
                object raw = property.GetValue(setting, null);
                return raw is bool ? (bool)raw : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private static double ReadDouble(object setting, PropertyInfo property, double fallback)
        {
            if (property == null)
            {
                return fallback;
            }

            try
            {
                object raw = property.GetValue(setting, null);
                return raw == null ? fallback : Convert.ToDouble(raw);
            }
            catch
            {
                return fallback;
            }
        }

        private static object ConvertTo(Type targetType, double value)
        {
            if (targetType == typeof(float))
            {
                return (float)value;
            }

            if (targetType == typeof(decimal))
            {
                return (decimal)value;
            }

            if (targetType == typeof(double))
            {
                return value;
            }

            return Convert.ChangeType(value, targetType);
        }

        private static void Save(object setting)
        {
            if (s_ApplyAndSave == null)
            {
                return;
            }

            try
            {
                s_ApplyAndSave.Invoke(setting, null);
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge: ApplyAndSave failed: " + exception.Message);
            }
        }

        private static object SettingObject()
        {
            Resolve(0);
            return s_SettingCurrent;
        }

        private static void Resolve(int frame)
        {
            if (s_Resolved)
            {
                return;
            }

            if (s_NextRetryFrame != 0 && frame != 0 && frame < s_NextRetryFrame)
            {
                return;
            }

            s_NextRetryFrame = frame + kRetryFrames;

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

                    Type settingType = assembly.GetType(kSettingType, false);
                    if (settingType == null)
                    {
                        return;
                    }

                    FieldInfo currentField = settingType.GetField("Current", BindingFlags.Public | BindingFlags.Static);
                    if (currentField != null)
                    {
                        s_SettingCurrent = currentField.GetValue(null);
                    }

                    const BindingFlags kInstance = BindingFlags.Public | BindingFlags.Instance;
                    s_TradingFeePercent = settingType.GetProperty("TradingFeePercent", kInstance);
                    s_BankCreditLimitFactor = settingType.GetProperty("BankCreditLimitFactor", kInstance);
                    s_CityBankEnabled = settingType.GetProperty("CityBankEnabled", kInstance);
                    s_BankDepositRateBase = settingType.GetProperty("BankDepositRateBasePercent", kInstance);
                    s_BankLoanRateBase = settingType.GetProperty("BankLoanRateBasePercent", kInstance);
                    s_BankCreditSpread = settingType.GetProperty("BankCreditSpreadPercent", kInstance);
                    s_BankAccrueDaily = settingType.GetProperty("BankAccrueDaily", kInstance);

                    MethodInfo[] settingMethods = settingType.GetMethods(BindingFlags.Public | BindingFlags.Instance);
                    for (int m = 0; m < settingMethods.Length; m++)
                    {
                        if (string.Equals(settingMethods[m].Name, "ApplyAndSave", StringComparison.Ordinal)
                            && settingMethods[m].GetParameters().Length == 0)
                        {
                            s_ApplyAndSave = settingMethods[m];
                            break;
                        }
                    }

                    Type storeType = assembly.GetType(kStoreType, false);
                    if (storeType != null)
                    {
                        s_BuildSnapshot = FindMethod(storeType, "BuildSnapshot", 0);
                        s_SetCityBankSettings = FindMethod(storeType, "SetCityBankSettings", 6);
                    }

                    Type snapshotType = assembly.GetType(kSnapshotType, false);
                    if (snapshotType != null)
                    {
                        s_SnapshotAccount = snapshotType.GetField("Account", BindingFlags.Public | BindingFlags.Instance);
                    }

                    Type accountType = assembly.GetType(kAccountType, false);
                    if (accountType != null)
                    {
                        s_AccountExchangeLevel = accountType.GetField("ExchangeLevel", BindingFlags.Public | BindingFlags.Instance);
                    }

                    if (s_TradingFeePercent != null && s_BankCreditLimitFactor != null)
                    {
                        s_Resolved = true;
                        ModDiagnostics.Info("Bridge: main mod resolved (fee=" + (s_TradingFeePercent != null)
                            + ", credit=" + (s_BankCreditLimitFactor != null)
                            + ", bankSetter=" + (s_SetCityBankSettings != null)
                            + ", level=" + (s_AccountExchangeLevel != null) + ")");
                    }

                    return;
                }
            }
            catch (Exception exception)
            {
                ModDiagnostics.InfoThrottled("Bridge resolve failed: " + exception.Message);
            }
        }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null || string.IsNullOrEmpty(name))
            {
                return null;
            }

            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
            {
                if (string.Equals(methods[i].Name, name, StringComparison.Ordinal)
                    && methods[i].GetParameters().Length == parameterCount)
                {
                    return methods[i];
                }
            }

            return null;
        }
    }
}
