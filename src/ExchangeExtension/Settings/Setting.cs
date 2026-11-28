using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
using Game.UI;
using Game.UI.Widgets;
using System.Collections.Generic;

namespace FinanceExchange.ExchangeExtension
{
    /// <summary>
    /// 模组设置页。<see cref="FileLocationAttribute"/> 决定设置文件的落盘位置
    /// （用户目录 ModsSettings\ExchangeExtension\）。
    ///
    /// 注意：**不要给设置项用 [SettingsUISlider] 之外的输入控件**，
    /// 而且面板内的输入一律用按钮（cohtml 下原生 range 拖不动，见 docs\PLAYBOOK.md）。
    /// </summary>
    [FileLocation("ExchangeExtension")]
    [SettingsUIGroupOrder(kGeneralGroup)]
    [SettingsUIShowGroupName(kGeneralGroup)]
    public sealed class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kGeneralGroup = "General";

        /// <summary>当前设置实例，供游戏系统与 UI 系统读取。</summary>
        public static Setting Current;

        public Setting(IMod mod) : base(mod)
        {
            Current = this;
        }

        [SettingsUISection(kSection, kGeneralGroup)]
        public bool Enabled { get; set; } = true;

        /// <summary>平滑系数：越接近 0 越平滑，越接近 1 越跟随原始输入。</summary>
        [SettingsUISlider(min = 0f, max = 1f, step = 0.05f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kGeneralGroup)]
        public float Smoothing { get; set; } = 0.25f;

        /// <summary>每多少个行情 tick 落盘一次。</summary>
        [SettingsUISlider(min = 1, max = 60, step = 1, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kGeneralGroup)]
        public int AutosaveTicks { get; set; } = 5;

        /// <summary>默认涨跌停幅度（%）。主板按 A 股惯例为 10。</summary>
        [SettingsUISlider(min = 1f, max = 50f, step = 1f, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kGeneralGroup)]
        public float PriceLimitPercent { get; set; } = 10f;

        /// <summary>IPO 规模门槛（员工容量）。已确认默认 200。</summary>
        [SettingsUISlider(min = 10, max = 2000, step = 10, scalarMultiplier = 1)]
        [SettingsUISection(kSection, kGeneralGroup)]
        public int ListingThreshold { get; set; } = 200;

        /// <summary>
        /// 是否把判决生效的市民**真的收监**（写进监狱建筑的 Occupant 缓冲，监狱人口才会 +1）。
        ///
        /// 关闭后只加 <c>Criminal</c> 组件（罪犯身份 / 幸福感 / 出行限制仍然生效），
        /// 但不会占用监狱床位、也不会体现在警察信息视图的"囚犯人数"里。
        /// 默认开启。
        /// </summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        public bool EnablePrisonImprisonment { get; set; } = true;

        /// <summary>
        /// **默认开启**：直接落位收监 —— 自己把市民写进监狱的 <c>Occupant</c>，
        /// 并把出行用途置为 <c>InPrison(21)</c>。
        ///
        /// 为什么默认开：我们已用 IL 与游戏内实测证明，**只**补 <c>CurrentBuilding</c> + <c>Arrived</c>
        /// 的正常路径不会被游戏的抵达处理消费（`purpose` 始终停在 <c>GoingToPrison(19)</c>，
        /// 既不转 <c>InPrison(21)</c> 也不被移除），因此监狱人口不会上升。
        /// 打开本开关才会真的写进占用名单，警察信息视图的"囚犯人数"才会 +1。
        ///
        /// 代价：绕过游戏自身的行程簿记（不模拟"走到监狱"的过程，人数即时 +1）。
        /// 释放时会做对称清理（见 <c>RemoveStaleOccupancy</c>），不会留下无法释放的囚犯。
        /// 若你更希望完全不动游戏簿记，可以关掉它 —— 那时被判决者仍会获得罪犯身份、
        /// 幸福感下降与出行限制，只是不占用监狱床位。
        /// </summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        public bool ForceDirectImprisonment { get; set; } = true;

        // =====================================================================
        // 契约 §7：因债务违约死亡（**默认全部关闭**，与"直接登记进入监狱"同样处理）
        // =====================================================================

        /// <summary>
        /// 总开关：**因债务破产导致死亡**。**默认关闭**。
        ///
        /// 语义（**代理模型，界面上如实标注**）：先用主模组的爆仓聚合统计
        /// （累计爆仓次数 / 亏损 / 最近爆仓日）确认"真实爆仓确实发生过"，
        /// 再用子项目的代理信号（投机嫌疑 + 家庭财产）把全市场亏损归因到具体市民；
        /// 债务比 ≥ 阈值的人，由**游戏自身的死亡链路**结束生命
        /// （只写 <c>HealthProblem{Dead|RequireTransport}</c>，绝不删除实体）。
        /// 任何一侧缺数据都不触发。
        /// </summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        public bool EnableDebtDeath { get; set; }

        /// <summary>
        /// 触发阈值（%）：归因亏损 / 家庭财产 ≥ 该值。
        /// 默认 **100**（亏光全部财产）；1000 表示"要亏掉十倍财产才算"。
        /// </summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        [SettingsUISlider(min = 0f, max = 1000f, step = 10f, unit = "%")]
        public float DebtDeathThresholdPercent { get; set; } = 100f;

        /// <summary>每天最多处理几人（**避免一次死一大片**）。默认 **3**；0 = 不处理任何人。</summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        [SettingsUISlider(min = 0f, max = 50f, step = 1f, unit = "人/天")]
        public int DebtDeathDailyLimit { get; set; } = 3;

        /// <summary>归因亏损下限（金额）：低于它的市民不处理。默认 **0**（不做金额门槛）。</summary>
        [SettingsUISection(kSection, kGeneralGroup)]
        public float DebtDeathMinLoss { get; set; }

        public override void SetDefaults()
        {
            Enabled = true;
            Smoothing = 0.25f;
            AutosaveTicks = 5;
            PriceLimitPercent = 10f;
            ListingThreshold = 200;
            EnablePrisonImprisonment = true;
            ForceDirectImprisonment = true;
            EnableDebtDeath = false;
            DebtDeathThresholdPercent = 100f;
            DebtDeathDailyLimit = 3;
            DebtDeathMinLoss = 0f;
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
                { m_Setting.GetSettingsLocaleID(), "交易所扩展" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "常规" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kGeneralGroup), "常规" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Enabled)), "启用扩展" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Enabled)), "关闭后扩展不再处理任何数据，但保留已有存档。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Smoothing)), "平滑系数" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Smoothing)), "越接近 0 越平滑，越接近 1 越紧跟原始输入。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AutosaveTicks)), "自动保存间隔" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AutosaveTicks)), "每多少个行情 tick 落盘一次状态。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PriceLimitPercent)), "默认涨跌停幅度" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PriceLimitPercent)), "新建存档时的涨跌停幅度（%），主板按 A 股惯例为 10。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ListingThreshold)), "IPO 规模门槛" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ListingThreshold)), "员工容量达到该值的企业才可申请上市（默认 200）。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EnablePrisonImprisonment)), "判决后真的收监" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EnablePrisonImprisonment)), "开启后被判决的市民会被登记为在监狱建筑里（警察信息视图的囚犯人数会上升）；关闭则只标记罪犯身份、不占用监狱床位。" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ForceDirectImprisonment)), "直接登记进入监狱（默认开）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ForceDirectImprisonment)), "把被判决者直接写进监狱的占用名单，警察信息视图的“囚犯人数”才会上升。默认开启：实测表明只靠游戏自身的抵达流程不会把人送进监狱。代价是不模拟“走到监狱”的过程（人数即时 +1）并绕过游戏的部分簿记；释放时会做对称清理。若关闭，被判决者仍有罪犯身份、幸福感下降与出行限制，但不占用监狱床位。" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EnableDebtDeath)), "因债务破产导致死亡（默认关）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EnableDebtDeath)), "默认关闭。开启后：先用主模组的爆仓统计（累计爆仓次数/亏损/最近爆仓日）确认“真实爆仓确实发生过”，再用代理模型（投机嫌疑度 + 家庭财产）把全市场亏损归因到具体市民；债务比达到阈值的人由游戏自身的死亡流程结束生命（只写 HealthProblem 的 Dead|RequireTransport，不删除实体，尸体/灵车/死亡统计/人口曲线都由游戏处理）。注意：这是代理模型，游戏没有市民逐笔交易记录，也没有逐市民爆仓记录；任何一侧数据缺失都不会触发。" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DebtDeathThresholdPercent)), "债务违约阈值（%，默认 100）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DebtDeathThresholdPercent)), "归因亏损 / 家庭财产 ≥ 该阈值才处理。100 = 亏光全部财产；设为 1000 表示要亏掉十倍财产才算。仅在总开关开启时生效。" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DebtDeathDailyLimit)), "每天上限（默认 3 人）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DebtDeathDailyLimit)), "每个游戏日最多处理几人，避免一次死一大片。0 表示不处理任何人。同一市民只会被处理一次（幂等）。" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DebtDeathMinLoss)), "最小归因亏损（默认 0）" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DebtDeathMinLoss)), "归因亏损低于该金额的市民不处理。默认 0（不做金额门槛）。仅在总开关开启时生效。" },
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
                { m_Setting.GetSettingsLocaleID(), "Exchange Extension" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "General" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kGeneralGroup), "General" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Enabled)), "Enable extension" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Enabled)), "When disabled the extension stops processing data but keeps its save file." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Smoothing)), "Smoothing factor" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Smoothing)), "Closer to 0 is smoother; closer to 1 follows the raw input more closely." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AutosaveTicks)), "Autosave interval" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AutosaveTicks)), "Persist state every N market ticks." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PriceLimitPercent)), "Default price limit" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PriceLimitPercent)), "Daily price limit (%) applied to new saves; mainland A-shares use 10." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ListingThreshold)), "IPO size threshold" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ListingThreshold)), "A company needs at least this many worker slots to apply for listing (default 200)." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EnablePrisonImprisonment)), "Imprison convicted citizens" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EnablePrisonImprisonment)), "When enabled, convicted citizens are registered as being inside a prison building (the prison population in the police infoview rises). When disabled they only get the criminal status and take no prison beds." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ForceDirectImprisonment)), "Register prisoners directly (default on)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ForceDirectImprisonment)), "Writes convicted citizens straight into the prison occupancy list, which is what makes the prison population in the police infoview rise. Default on, because in-game testing showed the game's own arrival flow never consumes the escort trip. The trade-off is that the walk to prison is not simulated (the count jumps immediately) and part of the game's bookkeeping is bypassed; release is cleaned up symmetrically. If disabled, convicted citizens still get the criminal status, a happiness penalty and travel restrictions, but take no prison beds." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.EnableDebtDeath)), "Death from bankrupting debt (default off)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.EnableDebtDeath)), "Off by default. When enabled: the main mod's liquidation statistics (count / loss / last day) first confirm that forced liquidations really happened, then a proxy model (speculation suspicion + household wealth) attributes the market-wide loss to individual citizens; those whose debt ratio reaches the threshold are killed through the game's own death pipeline (only HealthProblem with Dead|RequireTransport is written, no entity is ever deleted, so corpses, hearses, death statistics and the population curve all come from the game). Note this is a proxy model: the game has no per-citizen trade records and no per-citizen liquidation records. If either side has no data, nothing triggers." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DebtDeathThresholdPercent)), "Debt default threshold (%, default 100)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DebtDeathThresholdPercent)), "Attributed loss / household wealth must reach this share. 100 means the whole fortune is gone; 1000 requires losing ten times the fortune. Only applies while the master switch is on." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DebtDeathDailyLimit)), "Daily cap (default 3 citizens)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DebtDeathDailyLimit)), "How many citizens may be processed per game day, so a whole district does not die at once. 0 means nobody is ever processed. Each citizen is only ever processed once (idempotent)." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DebtDeathMinLoss)), "Minimum attributed loss (default 0)" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DebtDeathMinLoss)), "Citizens whose attributed loss is below this amount are skipped. Default 0 (no money floor). Only applies while the master switch is on." },
            };
        }

        public void Unload()
        {
        }
    }
}
