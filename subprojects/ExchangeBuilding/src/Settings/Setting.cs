using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
using Game.UI;
using Game.UI.Widgets;
using System.Collections.Generic;

namespace ExchangeBuilding
{
    /// <summary>
    /// 模组设置。分两组：**交易中心**（产品开关）与**探针**（诊断，默认关闭）。
    /// </summary>
    [FileLocation("ExchangeBuilding")]
    [SettingsUIGroupOrder(kProductGroup, kProbeGroup)]
    [SettingsUIShowGroupName(kProductGroup, kProbeGroup)]
    public sealed class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kProductGroup = "Product";
        public const string kProbeGroup = "Probe";

        public static Setting Current;

        public Setting(IMod mod) : base(mod)
        {
            Current = this;
        }

        // =====================================================================
        // 产品
        // =====================================================================

        /// <summary>
        /// **显式模板覆盖**：填了精确的 prefab 名（例如 `EU_Park01`）就直接用它；
        /// 留空则按规则打分择优。
        ///
        /// 用途：玩家在游戏里看中某个外观，把名字填进来即可，**不需要改代码**。
        /// 名字填错/不可用时会回退打分，并在日志里打 WARN。
        /// </summary>
        [SettingsUITextInput]
        [SettingsUISection(kSection, kProductGroup)]
        public string PreferredTemplateName { get; set; } = "";

        /// <summary>总开关。关闭后不建 prefab、不下发效果（并会把效果还原）。</summary>
        [SettingsUISection(kSection, kProductGroup)]
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// **使用自家 prefab 当外观**（默认关闭）。
        ///
        /// ⚠️ 前提：必须已经在游戏里有一个包含该 prefab 的 `.cok` 资产包
        /// （`.cok` 由官方资产管线/游戏内资产编辑器生成，命令行工具链不做这件事 ——
        /// 见 docs\UNITY-RUN.md 第三节）。
        ///
        /// 打开后 `Ensure()` 会先尝试取自家 prefab；取不到就**自动回退**到复制现有建筑，
        /// 并在日志里说明，绝不会让建筑彻底消失。
        /// </summary>
        [SettingsUISection(kSection, kProductGroup)]
        public bool UseCustomPrefab { get; set; }

        /// <summary>两条效果的总闸门（关掉 ⇒ 折扣与加成都是 0，但建筑与等级照常显示）。</summary>
        [SettingsUISection(kSection, kProductGroup)]
        public bool EffectsEnabled { get; set; } = true;


        /// <summary>
        /// 发现多座时**拆除多余、保留最早一座**（方案 B）。
        /// 关闭则只提醒不拆（适合想在旧存档里手动清理的玩家）。
        /// </summary>
        [SettingsUISection(kSection, kProductGroup)]
        public bool AutoDemolishExtras { get; set; } = true;

        // =====================================================================
        // 探针（诊断，默认关闭）
        // =====================================================================

        /// <summary>是否运行只读探针（会**额外**建一个 Probe prefab，产品使用时请保持关闭）。</summary>
        [SettingsUISection(kSection, kProbeGroup)]
        public bool ProbeEnabled { get; set; }

        [SettingsUISection(kSection, kProbeGroup)]
        public bool DuplicateEnabled { get; set; } = true;

        [SettingsUISection(kSection, kProbeGroup)]
        public bool LockToggleTest { get; set; } = true;

        [SettingsUISection(kSection, kProbeGroup)]
        public bool CopyAsset { get; set; } = true;

        [SettingsUISection(kSection, kProbeGroup)]
        public bool CopyGeometry { get; set; } = true;

        [SettingsUISlider(min = 0, max = 200, step = 10, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kProbeGroup)]
        public int ListedCandidates { get; set; } = 40;

        public override void SetDefaults()
        {
            PreferredTemplateName = "";
            UseCustomPrefab = false;
            Enabled = true;
            EffectsEnabled = true;
            AutoDemolishExtras = true;

            ProbeEnabled = false;
            DuplicateEnabled = true;
            LockToggleTest = true;
            CopyAsset = true;
            CopyGeometry = true;
            ListedCandidates = 40;
        }
    }

    public sealed class LocaleZH : IDictionarySource
    {
        private readonly Setting m_Setting;

        public LocaleZH(Setting setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(
            IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "交易所建筑" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "交易中心" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kProductGroup), "交易中心" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kProbeGroup), "探针（诊断）" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.UseCustomPrefab)), "使用自家 prefab 当外观（需先有 .cok 资产包）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.UseCustomPrefab)), "开启后会尝试直接使用名为 ExchangeTradingCenter 的自家 prefab；取不到会自动回退到复制游戏自带建筑，不会让建筑消失。注意：.cok 资产包由官方资产管线生成，命令行工具链不做这一步。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PreferredTemplateName)), "指定模板 prefab 名（留空=自动挑）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PreferredTemplateName)), "填游戏里那个建筑 prefab 的精确名字（例如 EU_Park01），模组就直接拿它当外观；留空则按「可手动放置 + 体量合适」的规则自动挑。填错会自动回退并在日志里提示。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Enabled)), "启用交易所建筑" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Enabled)), "关闭后不登记 prefab、不下发效果，并把已经改动的主模组设置还原。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EffectsEnabled)), "启用两条效果" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EffectsEnabled)), "交易手续费折扣（3%×等级）与市银行授信额度加成（10%×等级）。关掉后建筑与等级照常显示，但两项效果都是 0。" },


                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AutoDemolishExtras)), "自动拆除多余交易中心（保留最早一座）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AutoDemolishExtras)), "每城只允许一座。若检测到多座（例如旧存档带进来的），自动拆除多余的并保留最早建成的那座。关闭则只提醒、不拆除。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ProbeEnabled)), "启用只读探针" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ProbeEnabled)), "诊断用：会额外登记一个 Probe prefab 并打印候选表。正常游玩请保持关闭。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DuplicateEnabled)), "探针：执行 prefab 复制" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DuplicateEnabled)), "探针专用开关。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.LockToggleTest)), "探针：Locked 开关实验" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.LockToggleTest)), "探针专用：锁定 10 秒再恢复，用于人工确认菜单可见性。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CopyAsset)), "探针：复制模板资产引用" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CopyAsset)), "探针专用开关。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CopyGeometry)), "探针：复制组件数据" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CopyGeometry)), "探针专用开关。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ListedCandidates)), "探针：日志列出候选数" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ListedCandidates)), "探针专用：按分数从高到低列多少个候选。" },
            };
        }

        public void Unload()
        {
        }
    }

    public sealed class LocaleEN : IDictionarySource
    {
        private readonly Setting m_Setting;

        public LocaleEN(Setting setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(
            IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Exchange Building" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "Trading centre" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kProductGroup), "Trading centre" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kProbeGroup), "Probe (diagnostics)" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.UseCustomPrefab)), "Use the custom prefab (needs a .cok asset pack first)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.UseCustomPrefab)), "Tries to use the prefab named ExchangeTradingCenter directly; if it cannot be found it falls back to copying an in-game building, so the building never disappears. Note: .cok packs are produced by the official asset pipeline, not by the command line toolchain." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PreferredTemplateName)), "Template prefab name (empty = auto)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PreferredTemplateName)), "The exact prefab name of an existing building (for example EU_Park01). Filled in, the mod uses it as the appearance; empty, it picks automatically by the placeable-and-right-size rules. A wrong name falls back automatically and logs a warning." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Enabled)), "Enable the exchange building" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Enabled)), "When off, no prefab is registered and no effect is applied; anything already changed in the main mod is restored." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EffectsEnabled)), "Enable both effects" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EffectsEnabled)), "Trade fee discount (3% per level) and city bank credit bonus (10% per level). When off, the building and level still show but both effects are 0." },


                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AutoDemolishExtras)), "Auto-remove extra trading centres (keep the oldest)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AutoDemolishExtras)), "Only one per city. If more are detected (for example imported from an old save), the extras are removed and the oldest is kept. When off it only reports them." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ProbeEnabled)), "Enable the read-only probe" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ProbeEnabled)), "Diagnostics only: registers an extra Probe prefab and dumps the candidate table. Keep it off for normal play." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DuplicateEnabled)), "Probe: duplicate the prefab" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DuplicateEnabled)), "Probe-only switch." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.LockToggleTest)), "Probe: Locked toggle test" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.LockToggleTest)), "Probe-only: locks the entry for 10 seconds then restores it, for a manual menu-visibility check." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CopyAsset)), "Probe: copy the template asset" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CopyAsset)), "Probe-only switch." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.CopyGeometry)), "Probe: copy component data" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.CopyGeometry)), "Probe-only switch." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ListedCandidates)), "Probe: candidates listed" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ListedCandidates)), "Probe-only: how many candidates to list, highest score first." },
            };
        }

        public void Unload()
        {
        }
    }
}
