using FinanceExchange.Domain;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace FinanceExchange
{
    /// <summary>
    /// 交易账户与行情状态的落盘。
    ///
    /// 注意：这里**不能**用 UnityEngine.JsonUtility。
    /// 实测它不会序列化 ExchangeStateData 里的 List&lt;T&gt; 字段
    /// （Assets / Positions / Fills 三个数组每次都丢失），
    /// 结果就是持仓、成交与 K 线永远无法存盘，重载游戏后全部消失。
    /// 因此改用游戏自带的 Newtonsoft.Json。
    /// </summary>
    /// <summary>Result of a save-file load attempt.</summary>
    internal enum LoadOutcome
    {
        /// <summary>Nothing was written for this city yet -- safe to start a fresh state.</summary>
        FileMissing = 0,

        /// <summary>The file existed and was parsed -- import it.</summary>
        Loaded = 1,

        /// <summary>The file existed but could not be used -- keep the current state and stop saving.</summary>
        Failed = 2
    }

    internal static class ExchangePersistence
    {
        /// <summary>
        /// Current save schema version written by this build.
        /// 2 -> 3: bank account (deposit / loan / credit / accrued interest) and
        /// citizen-loan state (pending queue, loan book, due day, disposals, auctions)
        /// are persisted for the first time. Older saves simply carry no such fields,
        /// and ImportState falls back to safe defaults for them.
        /// </summary>
        public const int kCurrentSchemaVersion = 3;

        private static string s_SuspendedCity;

        public static bool IsSaveSuspended(string cityName)
        {
            return !string.IsNullOrEmpty(s_SuspendedCity)
                && string.Equals(s_SuspendedCity, cityName, StringComparison.Ordinal);
        }

        public static void SuspendSaves(string cityName)
        {
            s_SuspendedCity = cityName;
            // A010：同步镜像给领域层（快照经 ext.saveSuspended 下发，界面显示
            // 「进度不再写入」警告横幅；此前玩家对落盘保护完全无感知）。
            ExchangeStore.SetSaveSuspended(true);
        }

        public static void ResumeSaves()
        {
            s_SuspendedCity = null;
            // 与 SuspendSaves 对称：解除时同步镜像（读档成功 / 缺档新开后恢复落盘）。
            ExchangeStore.SetSaveSuspended(false);
        }

        /// <summary>
        /// Loads the exchange state for a city.
        /// IMPORTANT: a *failed* load (corrupt JSON, unreadable file, future schema) must never be
        /// treated as "new city", because that used to wipe the store and the next tick immediately
        /// overwrote the good save with the empty state.
        /// </summary>
        public static LoadOutcome TryLoad(string cityName, out ExchangeStateData state)
        {
            state = null;

            string path;
            try
            {
                path = GetPath(cityName);
            }
            catch (Exception exception)
            {
                ModDiagnostics.Info("读档失败（无法生成存档路径），已暂停落盘以保护原文件：" + exception.Message);
                return LoadOutcome.Failed;
            }

            if (!File.Exists(path))
            {
                return LoadOutcome.FileMissing;
            }

            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception exception)
            {
                ModDiagnostics.Info("读档失败（无法读取文件），已暂停落盘以保护原文件：" + exception.Message);
                return LoadOutcome.Failed;
            }

            try
            {
                state = JsonConvert.DeserializeObject<ExchangeStateData>(json);
            }
            catch (Exception exception)
            {
                ModDiagnostics.Info("读档失败（存档 JSON 无法解析），已暂停落盘以保护原文件：" + exception.Message);
                state = null;
                return LoadOutcome.Failed;
            }

            if (state == null)
            {
                ModDiagnostics.Info("读档失败（存档内容为空），已暂停落盘以保护原文件。");
                return LoadOutcome.Failed;
            }

            if (state.SchemaVersion > kCurrentSchemaVersion)
            {
                ModDiagnostics.Info("读档失败（存档版本 " + state.SchemaVersion + " 高于本模组支持的 "
                    + kCurrentSchemaVersion + "），已暂停落盘以保护原文件。");
                state = null;
                return LoadOutcome.Failed;
            }

            if (state.SchemaVersion <= 0)
            {
                // Contract 28 v1.0: legacy save without a schema marker. Migration hook is a no-op
                // for now; it only logs so that old saves keep working.
                ModDiagnostics.Info("检测到旧版存档（无版本号），按当前版本继续读取：" + cityName);
            }
            else if (state.SchemaVersion < kCurrentSchemaVersion)
            {
                // Contract 28 v1.1 (schema 3): migration hook. Saves written before schema 3 have no
                // bank / citizen-loan block at all; ImportState fills those with safe defaults
                // (default settings + empty account + "no loan issued yet") instead of wiping the
                // rest of the city's state. Nothing is rewritten here -- we only log the upgrade.
                ModDiagnostics.Info("检测到旧版存档（schema " + state.SchemaVersion + " < "
                    + kCurrentSchemaVersion + "），按当前版本继续读取并迁移：" + cityName);
            }

            // 旧档缺字段（例如 0.7.x 没有 NavHistory）是合法的，校验器只拒绝“非零且非法”的
            // 基金记录。这里必须在 ImportState / Normalize 之前拦截：Normalize 会把负现金、
            // 残留学份额等坏账静默改成安全值，一旦随后落盘就会覆盖原文件。
            string fundProblem;
            if (!FundRules.TryValidatePersistedFunds(state.Funds, out fundProblem))
            {
                ModDiagnostics.Info("读档失败（基金记录损坏：" + fundProblem
                    + "），已暂停落盘以保护原文件：" + path);
                state = null;
                SuspendSaves(cityName);
                return LoadOutcome.Failed;
            }

            return LoadOutcome.Loaded;
        }

        public static void Save(string cityName, ExchangeStateData state)
        {
            if (state == null || IsSaveSuspended(cityName))
            {
                return;
            }

            string tempPath = null;
            try
            {
                // 落盘前再校验一次：内存状态若已损坏，宁可暂停存档也不要把坏账写回原文件。
                string fundProblem;
                if (!FundRules.TryValidatePersistedFunds(state.Funds, out fundProblem))
                {
                    Mod.log.Warn("拒绝写入：基金记录损坏（" + fundProblem
                        + "），已暂停该城落盘以保护原文件。");
                    SuspendSaves(cityName);
                    return;
                }

                string directory = GetDirectory();
                Directory.CreateDirectory(directory);
                string path = GetPath(cityName);
                tempPath = path + ".tmp";
                string backupPath = path + ".bak";
                string json = JsonConvert.SerializeObject(state, Formatting.Indented);

                using (FileStream stream = new FileStream(
                    tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(path))
                {
                    // 同目录原子替换；第三个参数把上一份完整存档留成 .bak。
                    File.Replace(tempPath, path, backupPath, true);
                }
                else
                {
                    File.Move(tempPath, path);
                }

                tempPath = null;
            }
            catch (Exception exception)
            {
                if (!string.IsNullOrEmpty(tempPath))
                {
                    try
                    {
                        if (File.Exists(tempPath))
                        {
                            File.Delete(tempPath);
                        }
                    }
                    catch
                    {
                        // 临时文件清理失败不影响原文件。
                    }
                }

                Mod.log.Warn("Could not save exchange state: " + exception.Message);
            }
        }

        private static string GetDirectory()
        {
            return Path.Combine(Application.persistentDataPath, "FinanceExchange");
        }

        private static string GetPath(string cityName)
        {
            string safeName = string.IsNullOrEmpty(cityName) ? "New City" : cityName;
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++)
            {
                safeName = safeName.Replace(invalid[i], '_');
            }

            return Path.Combine(GetDirectory(), safeName + ".json");
        }
    }
}
