using FinanceExchange.NaturalDisaster.Domain;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Text;

namespace FinanceExchange.NaturalDisaster
{
    /// <summary>落盘信封（带版本号，便于以后迁移；字段名即存档格式）。</summary>
    [Serializable]
    internal sealed class DisasterSaveFile
    {
        public int Version;
        public string CityName;
        public string SavedAtUtc;

        /// <summary>领域层的纯数据状态（只含本模组自己的东西）。</summary>
        public DisasterState State;
    }

    /// <summary>
    /// 存档读写。
    ///
    /// **为什么用 Newtonsoft 而不是 <c>UnityEngine.JsonUtility</c>**：
    /// 实测 JsonUtility 不会序列化 <c>[Serializable]</c> 类里的 <c>List&lt;T&gt;</c>
    /// 字段，而且**静默跳过、不报错** —— 主模组曾因此让整个持仓/成交/K 线数组永远存不下来。
    /// 因此这里统一用游戏自带的 Newtonsoft.Json。
    ///
    /// 落盘位置：<c>%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\NaturalDisaster\</c>，
    /// **按城市名分文件** —— 这样切换城市不会互相污染，也不需要额外的"当前城市"判据。
    /// </summary>
    internal enum DisasterLoadOutcome
    {
        FileMissing,
        Loaded,
        Failed
    }

    internal static class DisasterPersistence
    {
        private const string kFolderName = "NaturalDisaster";
        private const int kVersion = 1;
        private const int kMaxSlugLength = 64;

        public static string FolderPath()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            // LocalApplicationData 在 Windows 上是 %LOCALAPPDATA%，
            // 而 CS2 的用户目录在 %USERPROFILE%\AppData\LocalLow —— 手工拼回去。
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string localLow = Path.Combine(userProfile, "AppData", "LocalLow");
            string baseDir = Directory.Exists(localLow) ? localLow : root;

            return Path.Combine(baseDir, "Colossal Order", "Cities Skylines II", kFolderName);
        }

        /// <summary>某座城市的存档文件路径（城市名做成安全文件名）。</summary>
        public static string PathFor(string cityName)
        {
            string slug = Slug(cityName);
            if (slug.Length == 0)
            {
                slug = "unnamed";
            }

            return Path.Combine(FolderPath(), slug + ".json");
        }

        /// <summary>
        /// 读存档。文件缺失允许启用全新状态；损坏或版本过高必须暂停落盘，避免覆盖原档。
        /// </summary>
        public static DisasterLoadOutcome TryLoad(string cityName, out DisasterState state)
        {
            state = null;

            try
            {
                string path = PathFor(cityName);
                if (!File.Exists(path))
                {
                    return DisasterLoadOutcome.FileMissing;
                }

                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrEmpty(json))
                {
                    ModDiagnostics.Warn("Save file is empty, automatic saving suspended: " + path);
                    return DisasterLoadOutcome.Failed;
                }

                DisasterSaveFile file = JsonConvert.DeserializeObject<DisasterSaveFile>(json);
                if (file == null || file.State == null)
                {
                    ModDiagnostics.Warn("Save file could not be parsed, automatic saving suspended: " + path);
                    return DisasterLoadOutcome.Failed;
                }

                if (file.Version > kVersion)
                {
                    ModDiagnostics.Warn("Save file version " + file.Version + " is newer than " + kVersion
                        + ", automatic saving suspended to protect it.");
                    return DisasterLoadOutcome.Failed;
                }

                state = file.State;
                return DisasterLoadOutcome.Loaded;
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("Save load failed, automatic saving suspended: " + exception.GetType().Name + ": " + exception.Message);
                state = null;
                return DisasterLoadOutcome.Failed;
            }
        }

        /// <summary>写存档。失败只记日志，不抛。</summary>
        public static bool Save(string cityName, DisasterState state)
        {
            if (state == null)
            {
                return false;
            }

            string tempPath = null;
            try
            {
                DisasterSaveFile file = new DisasterSaveFile();
                file.Version = kVersion;
                file.CityName = cityName == null ? string.Empty : cityName;
                file.SavedAtUtc = DateTime.UtcNow.ToString("o");
                file.State = state;

                string json = JsonConvert.SerializeObject(file, Formatting.Indented);

                string folder = FolderPath();
                Directory.CreateDirectory(folder);

                string path = PathFor(cityName);

                // A009 审查（P8）：对齐主模组 T017 的原子写标准 ——
                // ① FileStream + Flush(true) 把数据真正刷到磁盘（断电级保护，WriteAllText
                //    只进 OS 缓存）；② File.Replace 保留 .bak（上一份完好档可回滚）；
                // ③ 失败时清理 .tmp 残留。旧实现三处均缺。
                tempPath = path + ".tmp";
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
                    File.Replace(tempPath, path, path + ".bak");
                }
                else
                {
                    File.Move(tempPath, path);
                }
                tempPath = null;

                return true;
            }
            catch (Exception exception)
            {
                ModDiagnostics.Warn("Save write failed: " + exception.GetType().Name + ": " + exception.Message);
                // 只清理本次写入留下的临时文件，不动原档。
                if (tempPath != null && File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                    }
                }
                return false;
            }
        }

        /// <summary>把城市名做成安全文件名（保留中英文与数字，其它字符替换成下划线）。</summary>
        private static string Slug(string cityName)
        {
            if (string.IsNullOrEmpty(cityName))
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(cityName.Length);
            for (int i = 0; i < cityName.Length && builder.Length < kMaxSlugLength; i++)
            {
                char c = cityName[i];
                bool safe = char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ' ';
                builder.Append(safe ? c : '_');
            }

            string result = builder.ToString().Trim();
            return result.Length == 0 ? string.Empty : result;
        }
    }
}
