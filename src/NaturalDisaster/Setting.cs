using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
using Game.UI;
using Game.UI.Widgets;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster
{
    /// <summary>
    /// 模组设置页。<see cref="FileLocationAttribute"/> 决定设置文件的落盘位置
    /// （用户目录 ModsSettings\NaturalDisaster\）。
    ///
    /// **这是所有设置项的唯一事实来源**：面板里的按钮写的是同一份
    /// （通过 <c>ApplyAndSave()</c> 立即持久化），快照只是把它抄给 cohtml 回显。
    ///
    /// 注意：设置页里的滑条用 <c>[SettingsUISlider]</c> 是游戏原生设置页的控件
    /// （与 cohtml 面板里的自制控件不是一回事）；**面板内**一律用按钮，
    /// 因为 cohtml 下原生 <c>&lt;input type="range"&gt;</c> 拖不动（见 docs\PLAYBOOK.md）。
    /// </summary>
    [FileLocation("NaturalDisaster")]
    [SettingsUIGroupOrder(kGeneralGroup, kTriggerGroup, kMarketGroup)]
    [SettingsUIShowGroupName(kGeneralGroup, kTriggerGroup, kMarketGroup)]
    public sealed class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kGeneralGroup = "General";
        public const string kTriggerGroup = "Trigger";
        public const string kMarketGroup = "Market";

        /// <summary>当前设置实例，供游戏系统与 UI 系统读取。</summary>
        public static Setting Current;

        public Setting(IMod mod) : base(mod)
        {
            Current = this;
        }

        // =====================================================================
        // 常规
        // =====================================================================

        /// <summary>总开关。关闭后所有灾害（**含手动触发**）都不会发生。</summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 是否允许触发**真实**气象灾害（龙卷风 / 冰雹 / 雷暴）。
        /// 关闭后只保留火灾与模拟灾害（它们的作用范围更可控）。
        /// </summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        public bool AllowRealWeather { get; set; } = true;

        /// <summary>
        /// 是否允许灾害**真的摧毁建筑**。
        ///
        /// * 打开（默认）：真实灾害照游戏自身逻辑摧毁；模拟灾害按落点半径摧毁目标。
        /// * 关闭：模拟灾害退化成"什么都不摧毁"（它的效果完全来自目标列表），
        ///   真实灾害仍按游戏自身逻辑运行（火会自己烧、龙卷风会自己卷），
        ///   因为我们无法也不应该去改写游戏的灾害传播规则。
        /// </summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        public bool AllowDestruction { get; set; } = true;

        /// <summary>默认严重度（1 轻微 / 2 中等 / 3 严重 / 4 灾难）。</summary>
        [SettingsUISlider(min = 1, max = 4, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kGeneralGroup)]
        public int DefaultSeverity { get; set; } = 2;

        // =====================================================================
        // 触发与随机
        // =====================================================================

        /// <summary>随机模式开关（默认关：只允许玩家手动触发，最不影响既有城市节奏）。</summary>
        [SettingsUISection(kSection, kTriggerGroup)]
        public bool RandomEnabled { get; set; }

        /// <summary>随机模式：每游戏日的触发概率（%）。</summary>
        [SettingsUISlider(min = 0f, max = 100f, step = 1f, unit = "%")]
        [SettingsUISection(kSection, kTriggerGroup)]
        public float RandomChancePercentPerDay { get; set; } = 12f;

        /// <summary>随机模式：两次触发之间的最小间隔（游戏日）。</summary>
        [SettingsUISlider(min = 0, max = 30, step = 1, unit = "天")]
        [SettingsUISection(kSection, kTriggerGroup)]
        public int RandomMinIntervalDays { get; set; } = 2;

        /// <summary>每游戏日触发总上限（手动 + 随机）。</summary>
        [SettingsUISlider(min = 0, max = 20, step = 1, unit = "次/天")]
        [SettingsUISection(kSection, kTriggerGroup)]
        public int DailyLimit { get; set; } = 3;

        /// <summary>每游戏日**手动**触发上限。</summary>
        [SettingsUISlider(min = 0, max = 20, step = 1, unit = "次/天")]
        [SettingsUISection(kSection, kTriggerGroup)]
        public int ManualDailyLimit { get; set; } = 2;

        /// <summary>每游戏日**随机**触发上限。</summary>
        [SettingsUISlider(min = 0, max = 20, step = 1, unit = "次/天")]
        [SettingsUISection(kSection, kTriggerGroup)]
        public int RandomDailyLimit { get; set; } = 1;

        /// <summary>手动触发的冷却帧数（60 帧 ≈ 1 游戏秒），防止连点刷屏。</summary>
        [SettingsUISlider(min = 0, max = 3600, step = 60, unit = "秒")]
        [SettingsUISection(kSection, kTriggerGroup)]
        public int ManualCooldownSeconds { get; set; } = 5;

        /// <summary>
        /// 即使地图禁用灾害也允许**玩家手动**触发（**默认关**：尊重地图作者/玩家的选择）。
        ///
        /// 打开后界面会明确显示"当前覆盖地图设置"。
        /// 注意它**不会**让随机模式绕过地图设置（随机始终尊重地图设置）。
        /// </summary>
        [SettingsUISection(kSection, kTriggerGroup)]
        public bool OverrideMapDisasters { get; set; }

        // =====================================================================
        // 市场
        // =====================================================================

        /// <summary>
        /// 是否把灾害作为**突发事件**推送给主模组（天际线金融交易所）。
        ///
        /// 主模组未安装时本项无副作用（桥接失败 ⇒ 快照显示"未连接"，
        /// 绝不会把 0 当成真实市场数据）。
        /// </summary>
        [SettingsUISection(kSection, kMarketGroup)]
        public bool PushMarketShock { get; set; } = true;

        public override void SetDefaults()
        {
            Enabled = true;
            AllowRealWeather = true;
            AllowDestruction = true;
            DefaultSeverity = 2;

            RandomEnabled = false;
            RandomChancePercentPerDay = 12f;
            RandomMinIntervalDays = 2;
            DailyLimit = 3;
            ManualDailyLimit = 2;
            RandomDailyLimit = 1;
            ManualCooldownSeconds = 5;
            OverrideMapDisasters = false;

            PushMarketShock = true;
        }

        /// <summary>手动冷却的帧数形式（游戏以帧计时）。</summary>
        public int ManualCooldownFrames()
        {
            int seconds = ManualCooldownSeconds < 0 ? 0 : ManualCooldownSeconds;
            return seconds * 60;
        }

        /// <summary>严重度收敛到合法档位。</summary>
        public int NormalizedSeverity()
        {
            return Domain.DisasterRules.Normalize(DefaultSeverity);
        }

        /// <summary>生效模式字符串（随机开关 → mode）。</summary>
        public string Mode()
        {
            return RandomEnabled ? Domain.DisasterMode.Random : Domain.DisasterMode.Manual;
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
                { m_Setting.GetSettingsLocaleID(), "自然灾害" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "自然灾害" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kGeneralGroup), "常规" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kTriggerGroup), "触发与随机" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kMarketGroup), "金融市场" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Enabled)), "启用自然灾害" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Enabled)), "总开关。关闭后所有灾害（含面板里的手动触发）都不会发生。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AllowRealWeather)), "允许真实气象灾害" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AllowRealWeather)), "允许触发游戏自带的气象现象 prefab（龙卷风 / 冰雹暴 / 雷暴雷击）。关闭后只保留火灾与「模拟」地质灾害。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AllowDestruction)), "允许摧毁建筑" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AllowDestruction)), "打开后灾害会真的摧毁建筑（走游戏自己的摧毁事件管线，废墟/电网/水网等簿记全部由游戏处理）。关闭后「模拟」灾害不再摧毁任何建筑；真实灾害仍按游戏自身逻辑演进（模组无法也不应改写游戏的灾害传播规则）。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DefaultSeverity)), "默认严重度" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DefaultSeverity)), "1 轻微 / 2 中等 / 3 严重 / 4 灾难。影响半径、波及建筑数、市场冲击幅度与持续时长都从它派生。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomEnabled)), "随机发生（默认关）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomEnabled)), "打开后灾害会按频率自动发生。默认关闭：只允许玩家手动触发，最不影响既有城市节奏。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomChancePercentPerDay)), "随机频率（%/游戏日）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomChancePercentPerDay)), "每个游戏日掷一次骰子的命中概率。掷骰由存档内的固定种子驱动，因此读档不会刷新结果。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomMinIntervalDays)), "随机最小间隔（游戏日）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomMinIntervalDays)), "两次触发之间至少间隔多少游戏日，避免连续打击。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DailyLimit)), "每日总上限" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DailyLimit)), "每个游戏日最多触发几次（手动 + 随机合计）。0 表示完全不触发。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ManualDailyLimit)), "每日手动上限" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ManualDailyLimit)), "每个游戏日玩家最多手动触发几次。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomDailyLimit)), "每日随机上限" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomDailyLimit)), "每个游戏日随机调度最多触发几次。与游戏自身的随机灾害互不叠加：检测到游戏已有灾害在生效时本模组跳过随机掷骰。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ManualCooldownSeconds)), "手动触发冷却（秒）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ManualCooldownSeconds)), "两次手动触发之间的最短间隔，防止连点。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.OverrideMapDisasters)), "即使地图禁用灾害也允许手动触发（默认关）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.OverrideMapDisasters)), "默认尊重地图创建时的「自然灾害」设置。打开后玩家仍可手动触发灾害，面板会明确提示当前处于「覆盖地图设置」状态。随机模式始终尊重地图设置，不受本开关影响。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PushMarketShock)), "把灾害推送给金融市场" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PushMarketShock)), "灾害发生后向主模组（天际线金融交易所）下发一次突发事件冲击：优先使用可参数化的自定义事件按「灾害 × 严重度 × 受灾行业」精确打击，探测不到该入口时自动退化到主模组现有的事件目录。未安装主模组时本项无副作用。" },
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
                { m_Setting.GetSettingsLocaleID(), "Natural Disasters" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "Natural Disasters" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kGeneralGroup), "General" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kTriggerGroup), "Trigger & random" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kMarketGroup), "Financial market" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Enabled)), "Enable natural disasters" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Enabled)), "Master switch. When off no disaster can happen, including manual triggers from the panel." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AllowRealWeather)), "Allow real weather disasters" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AllowRealWeather)), "Allows spawning the game's own weather phenomenon prefabs (tornado, hail storm, thunderstorm). When off only fires and the simulated geological disasters remain." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AllowDestruction)), "Allow destroying buildings" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AllowDestruction)), "When on, disasters really destroy buildings through the game's own destroy event pipeline (rubble, power and water graph bookkeeping are all handled by the game). When off, simulated disasters stop destroying anything, while real disasters keep their own game-side behaviour (the mod cannot and should not rewrite the game's disaster propagation)." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DefaultSeverity)), "Default severity" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DefaultSeverity)), "1 Light / 2 Moderate / 3 Severe / 4 Catastrophic. The radius, number of affected buildings, market magnitude and duration are all derived from it." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomEnabled)), "Random occurrence (default off)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomEnabled)), "When on, disasters happen on their own. Off by default so that only the player triggers them, which disturbs an existing city the least." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomChancePercentPerDay)), "Random frequency (% per game day)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomChancePercentPerDay)), "Probability of a hit for the once-per-day roll. The roll is driven by a seed stored in the save file, so reloading never rerolls it." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomMinIntervalDays)), "Minimum interval (game days)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomMinIntervalDays)), "Minimum number of game days between two triggers, so the city is never hit back to back." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DailyLimit)), "Daily total cap" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DailyLimit)), "How many disasters may trigger per game day in total (manual plus random). 0 disables triggering entirely." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ManualDailyLimit)), "Daily manual cap" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ManualDailyLimit)), "How many times the player may trigger a disaster manually per game day." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RandomDailyLimit)), "Daily random cap" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RandomDailyLimit)), "How many random disasters may trigger per game day. These never stack on the game's own random disasters: when the game already has one active, this mod skips its roll." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ManualCooldownSeconds)), "Manual cooldown (seconds)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ManualCooldownSeconds)), "Minimum wait between two manual triggers, to stop button mashing." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.OverrideMapDisasters)), "Allow manual triggers even when the map disables disasters (default off)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.OverrideMapDisasters)), "By default the map's own 'natural disasters' setting is respected. When on, the player may still trigger disasters manually and the panel shows an explicit 'overriding map setting' banner. Random mode always respects the map setting." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PushMarketShock)), "Push disasters to the financial market" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PushMarketShock)), "After a disaster, one market event is pushed to the main mod (Cities: Skylines II Exchange). It prefers the parameterised custom event to hit the exact 'disaster x severity x affected sector', and automatically degrades to the main mod's existing event catalogue when that entry point is unavailable. Without the main mod installed this option has no effect." },
            };
        }

        public void Unload()
        {
        }
    }
}
