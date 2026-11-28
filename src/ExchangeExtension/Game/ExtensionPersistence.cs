using FinanceExchange.ExchangeExtension.Domain;
using Newtonsoft.Json;
using System;
using System.IO;
using UnityEngine;

namespace FinanceExchange.ExchangeExtension
{
    /// <summary>
    /// 状态落盘。
    ///
    /// **不要用 UnityEngine.JsonUtility**：实测它不会序列化 [Serializable] 类里的
    /// List&lt;T&gt; 字段，而且是**静默跳过、不报错**（主模组曾因此让整个持仓、
    /// 成交与 K 线数组永远存不下来）。这里统一用游戏自带的 Newtonsoft.Json。
    ///
    /// 与主模组相同的另一条经验：**每个行情 tick 都落盘**。
    /// 只在"游戏日切换"保存过一次的话，一个游戏日约 72 分钟，
    /// 期间强制结束游戏就会丢掉全部进度。
    /// </summary>
    internal static class ExtensionPersistence
    {
        public static bool TryLoad(string cityName, out ExtensionState state)
        {
            state = null;

            try
            {
                string path = GetPath(cityName);
                if (!File.Exists(path))
                {
                    return false;
                }

                string json = File.ReadAllText(path);
                state = JsonConvert.DeserializeObject<ExtensionState>(json);
                return state != null;
            }
            catch (Exception exception)
            {
                FinanceExchange.Mod.log.Warn("Could not load extension state: " + exception.Message);
                return false;
            }
        }

        public static void Save(string cityName, ExtensionState state)
        {
            if (state == null)
            {
                return;
            }

            try
            {
                string directory = GetDirectory();
                Directory.CreateDirectory(directory);
                string json = JsonConvert.SerializeObject(state, Formatting.Indented);
                File.WriteAllText(GetPath(cityName), json);
            }
            catch (Exception exception)
            {
                FinanceExchange.Mod.log.Warn("Could not save extension state: " + exception.Message);
            }
        }

        private static string GetDirectory()
        {
            return Path.Combine(Application.persistentDataPath, "ExchangeExtension");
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
