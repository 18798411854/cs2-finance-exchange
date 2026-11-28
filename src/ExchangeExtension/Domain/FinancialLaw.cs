using System;
using System.Collections.Generic;

namespace FinanceExchange.ExchangeExtension.Domain
{
    /// <summary>
    /// 一条金融法规的**静态定义**（契约 §2 的法规条文目录）。
    ///
    /// <see cref="Id"/> 是冻结契约的一部分，逐字对应
    /// FINANCIAL_LAW-CONTRACT.md §2 的 `articleId` 列，改动必须同步改另一侧。
    /// </summary>
    [Serializable]
    public sealed class FinancialLawArticle
    {
        /// <summary>冻结的 articleId（excessive_trading / excessive_leverage / ...）。</summary>
        public string Id;

        public string NameZh;
        public string NameEn;
        public string SummaryZh;
        public string SummaryEn;

        public FinancialLawArticle()
        {
            Id = string.Empty;
            NameZh = string.Empty;
            NameEn = string.Empty;
            SummaryZh = string.Empty;
            SummaryEn = string.Empty;
        }

        /// <summary>按语言取显示名（未知语言回退中文）。</summary>
        public string Name(string language)
        {
            return string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? NameEn : NameZh;
        }

        /// <summary>按语言取摘要（说明判定重心与量纲）。</summary>
        public string Summary(string language)
        {
            return string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? SummaryEn : SummaryZh;
        }
    }

    /// <summary>
    /// 法规条文目录（契约 §2）。共 5 条，id **逐字**冻结：
    /// <code>
    /// excessive_trading    禁止过度投机   市场成交量 × 家庭财产
    /// excessive_leverage   禁止高杠杆投机 杠杆使用强度 × 家庭财产
    /// market_manipulation  禁止操纵市场   异常交易警示 alertCount × 教育程度
    /// hoarding             禁止囤积居奇   市民持仓集中度 × 家庭财产
    /// insider_trading      禁止内幕交易   教育与财富显著偏离均值
    /// </code>
    ///
    /// **诚实口径**（契约 §1）：游戏没有"市民逐笔交易记录"，因此上面这些
    /// "重心"都是**可观测代理**之间的关系，不是真实的逐笔交易审计。
    /// 界面必须如实标注这一点。
    /// </summary>
    public static class FinancialLawCatalog
    {
        public const string ExcessiveTrading = "excessive_trading";
        public const string ExcessiveLeverage = "excessive_leverage";
        public const string MarketManipulation = "market_manipulation";
        public const string Hoarding = "hoarding";
        public const string InsiderTrading = "insider_trading";

        private static FinancialLawArticle[] s_All;

        /// <summary>全部条文（顺序即界面展示顺序，也是嫌疑度并列时的优先级）。</summary>
        public static FinancialLawArticle[] All()
        {
            if (s_All == null)
            {
                FinancialLawArticle[] all = new FinancialLawArticle[5];

                all[0] = Make(
                    ExcessiveTrading,
                    "禁止过度投机",
                    "Ban on Excessive Speculation",
                    "市场成交量 × 家庭财产：成交越活跃、家庭财产越高，投机嫌疑越大。",
                    "Market volume x household wealth: busier tape and richer household raise the score.");

                all[1] = Make(
                    ExcessiveLeverage,
                    "禁止高杠杆投机",
                    "Ban on Excessive Leverage",
                    "杠杆使用强度（以市场波动率作代理）× 家庭财产。",
                    "Leverage intensity (proxied by market volatility) x household wealth.");

                all[2] = Make(
                    MarketManipulation,
                    "禁止操纵市场",
                    "Ban on Market Manipulation",
                    "异常交易警示 alertCount × 教育程度：警示越多、教育越高，越可能是有组织的操纵。",
                    "Abnormal-trade alerts x education: more alerts and higher education point at organised manipulation.");

                all[3] = Make(
                    Hoarding,
                    "禁止囤积居奇",
                    "Ban on Hoarding",
                    "市民持仓集中度 × 家庭财产：持仓越集中在单一标的、家庭财产越高，嫌疑越大。",
                    "Citizen holding concentration x household wealth: concentrated positions plus wealth raise the score.");

                all[4] = Make(
                    InsiderTrading,
                    "禁止内幕交易",
                    "Ban on Insider Trading",
                    "教育与财富显著偏离社会均值（对数财富偏离 + 教育偏离）。",
                    "Education and wealth deviating from the city mean (log-wealth gap + education gap).");

                s_All = all;
            }

            return s_All;
        }

        /// <summary>全部条文 id（顺序与 <see cref="All"/> 一致）。</summary>
        public static string[] Ids()
        {
            FinancialLawArticle[] all = All();
            string[] ids = new string[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                ids[i] = all[i].Id;
            }

            return ids;
        }

        public static FinancialLawArticle Find(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            FinancialLawArticle[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Id, id, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }

            return null;
        }

        public static bool Exists(string id)
        {
            return Find(id) != null;
        }

        private static FinancialLawArticle Make(
            string id, string nameZh, string nameEn, string summaryZh, string summaryEn)
        {
            FinancialLawArticle article = new FinancialLawArticle();
            article.Id = id;
            article.NameZh = nameZh;
            article.NameEn = nameEn;
            article.SummaryZh = summaryZh;
            article.SummaryEn = summaryEn;
            return article;
        }
    }

    /// <summary>法规参数预设 id（契约 §4.1，冻结）。</summary>
    public static class LawPresetId
    {
        /// <summary>宽松：阈值更高 / 刑期更短 / 没收比例更低。</summary>
        public const string Loose = "loose";

        /// <summary>中性：等于契约 §4 的默认值。</summary>
        public const string Neutral = "neutral";

        /// <summary>严格：阈值更低 / 刑期更长 / 没收比例更高。</summary>
        public const string Strict = "strict";
    }

    /// <summary>
    /// 一套法规参数预设（宽松 / 中性 / 严格）。
    /// 值与契约 `FINANCIAL_LAW-CONTRACT.md` §4.1 表格**逐字一致**，并由领域单测锁住。
    /// </summary>
    [Serializable]
    public sealed class LawPreset
    {
        public string Id;
        public string NameZh;
        public string NameEn;
        public double SuspicionThreshold;
        public int JailDays;
        public double ConfiscationPercent;

        public LawPreset()
        {
            Id = string.Empty;
            NameZh = string.Empty;
            NameEn = string.Empty;
        }

        public string Name(string language)
        {
            return string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? NameEn : NameZh;
        }

        public LawPreset Clone()
        {
            return (LawPreset)MemberwiseClone();
        }
    }

    /// <summary>三套法规参数预设（契约 §4.1）与其应用逻辑。</summary>
    public static class LawPresetCatalog
    {
        private static LawPreset[] s_All;

        /// <summary>
        /// 全部预设（顺序即界面按钮顺序）。
        /// <code>
        /// loose   宽松：阈值 85 / 刑期  10 日 / 没收  50%
        /// neutral 中性：阈值 70 / 刑期  30 日 / 没收 100%   ← 契约 §4 默认值
        /// strict  严格：阈值 50 / 刑期 120 日 / 没收 100%
        /// </code>
        /// </summary>
        public static LawPreset[] All()
        {
            if (s_All == null)
            {
                LawPreset[] all = new LawPreset[3];

                all[0] = Make(LawPresetId.Loose, "宽松", "Loose", 85d, 10, 50d);
                all[1] = Make(LawPresetId.Neutral, "中性", "Neutral", 70d, 30, 100d);
                all[2] = Make(LawPresetId.Strict, "严格", "Strict", 50d, 120, 100d);

                s_All = all;
            }

            return s_All;
        }

        public static LawPreset Find(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            LawPreset[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Id, id, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }

            return null;
        }

        public static bool Exists(string id)
        {
            return Find(id) != null;
        }

        /// <summary>
        /// 把某套预设写进法规状态（阈值 / 基准刑期 / 没收比例）。
        /// **不动**条文开关与总开关；返回是否发生了变化（未知 id 返回 false）。
        /// </summary>
        public static bool Apply(FinancialLawState state, string presetId)
        {
            LawPreset preset = Find(presetId);
            if (state == null || preset == null)
            {
                return false;
            }

            state.EnsureInitialized();

            bool changed = false;

            double threshold = FinancialLawRules.NormalizeThreshold(preset.SuspicionThreshold);
            if (Math.Abs(state.SuspicionThreshold - threshold) > 0.0000001d)
            {
                state.SuspicionThreshold = threshold;
                changed = true;
            }

            int jailDays = FinancialLawRules.NormalizeJailDays(preset.JailDays);
            if (state.JailDays != jailDays)
            {
                state.JailDays = jailDays;
                changed = true;
            }

            double percent = FinancialLawRules.NormalizeConfiscationPercent(preset.ConfiscationPercent);
            if (Math.Abs(state.ConfiscationPercent - percent) > 0.0000001d)
            {
                state.ConfiscationPercent = percent;
                changed = true;
            }

            return changed;
        }

        private static LawPreset Make(
            string id, string nameZh, string nameEn, double threshold, int jailDays, double percent)
        {
            LawPreset preset = new LawPreset();
            preset.Id = id;
            preset.NameZh = nameZh;
            preset.NameEn = nameEn;
            preset.SuspicionThreshold = threshold;
            preset.JailDays = jailDays;
            preset.ConfiscationPercent = percent;
            return preset;
        }
    }

    /// <summary>一条法规的**运行时开关**（每条条文可单独开关，契约 §2）。</summary>
    [Serializable]
    public sealed class LawArticleState
    {
        public string ArticleId;

        /// <summary>默认启用（契约 §4 默认值：全部 5 条法规默认启用）。</summary>
        public bool Enabled;

        public LawArticleState()
        {
            ArticleId = string.Empty;
            Enabled = true;
        }

        public LawArticleState Clone()
        {
            return (LawArticleState)MemberwiseClone();
        }
    }

    /// <summary>
    /// 一条**判决记录**（公示名单的一行，契约 §3 的 `convicted[]`）。
    ///
    /// <see cref="CitizenId"/> 由实体 Index 派生（见
    /// <see cref="FinancialLawRules.CitizenIdFor"/>），因此**读档后稳定不变**，
    /// 游戏层可以用它重新定位到实体。
    /// </summary>
    [Serializable]
    public sealed class ConvictionRecord
    {
        /// <summary>稳定 id，形如 CIT000123。</summary>
        public string CitizenId;

        /// <summary>真实姓名；取不到时为「市民 #N」。</summary>
        public string Name;

        public string ArticleId;
        public string ArticleName;

        /// <summary>判决时的嫌疑度 0..100。</summary>
        public double Suspicion;

        /// <summary>实际刑期（游戏日），已按嫌疑度缩放并夹在 [1, 720]。</summary>
        public int JailDays;

        /// <summary>实际没收金额（已从家庭财产扣除、并等额入财政的那部分）。</summary>
        public int Confiscated;

        /// <summary>判决时的家庭财产。</summary>
        public int HouseholdResources;

        /// <summary>判决游戏日。</summary>
        public int DayIndex;

        /// <summary>
        /// 刑期结束的游戏日 = 判决日 + 刑期。
        ///
        /// **为什么需要它**：游戏的 `Criminal.m_JailTime` 在本模组的用法下
        /// **不会自动倒计时**（`m_Event == Entity.Null` 会跳过游戏自身的犯罪处理分支，
        /// 递减刑期、押送监狱都在那个分支里）。因此刑期生命周期**必须由子项目自己管**：
        /// 每游戏日检查 `dayIndex &gt;= SentenceEndDay` 即自动释放。
        /// </summary>
        public int SentenceEndDay;

        /// <summary>是否已释放（手动赦免、刑满释放，或实体已不存在）。</summary>
        public bool Released;

        /// <summary>
        /// **事由**（契约 §7）：
        /// 空串 = 投机倒把（既有的监禁/没收记录）；
        /// <c>"债务违约"</c> = 因爆仓/严重亏损、债务无力偿还而死亡。
        /// 界面按此区分展示，**复用同一张公示名单表**。
        /// </summary>
        public string Cause;

        /// <summary>归因亏损 / 债务金额（仅"债务违约"记录非 0；投机记录为 0）。</summary>
        public double DebtAmount;

        /// <summary>是否已死亡（"债务违约"记录恒为 true；投机记录恒为 false）。</summary>
        public bool Deceased;

        public ConvictionRecord()
        {
            CitizenId = string.Empty;
            Name = string.Empty;
            ArticleId = string.Empty;
            ArticleName = string.Empty;
        }

        public ConvictionRecord Clone()
        {
            return (ConvictionRecord)MemberwiseClone();
        }
    }

    /// <summary>
    /// 金融法规与投机倒把执法的全部**运行状态**（契约 §2 / §4 / §5）。
    ///
    /// 纯数据 + [Serializable]，随存档一起落盘（Newtonsoft，见 ExtensionPersistence）。
    /// 由 <see cref="RegulationState.Law"/> 持有，因此不需要改落盘链路。
    /// </summary>
    [Serializable]
    public sealed class FinancialLawState
    {
        /// <summary>法规总开关默认值：默认开启（与其它监管项一致）。</summary>
        public const bool kDefaultEnabled = true;

        /// <summary>投机嫌疑阈值默认值（0..100）。</summary>
        public const double kDefaultSuspicionThreshold = 70d;

        /// <summary>基准刑期默认值（游戏日）。</summary>
        public const int kDefaultJailDays = 30;

        /// <summary>没收比例默认值（%）：100% —— "没收全部财产"是本功能的字面要求。</summary>
        public const double kDefaultConfiscationPercent = 100d;

        /// <summary>基准刑期的合法区间（契约 §4 的 setJailDays：1..360）。</summary>
        public const int kMinJailDays = 1;
        public const int kMaxJailDays = 360;

        /// <summary>实际刑期的夹取区间（契约 §5.5：夹在 [1, 720]）。</summary>
        public const int kMinImposedJailDays = 1;
        public const int kMaxImposedJailDays = 720;

        /// <summary>公示名单最多保留的记录数（契约 §3）。</summary>
        public const int kMaxConvictionRecords = 200;

        /// <summary>单次执法最多审查的市民数（契约 §5.1）。</summary>
        public const int kMaxScanPerSweep = 400;

        /// <summary>单次执法最多判决的人数（契约 §5.1）。</summary>
        public const int kMaxConvictionsPerSweep = 20;

        /// <summary>单次 tick 最多处理多少个释放（避免一次性大批结构性改动）。</summary>
        public const int kMaxReleasesPerTick = 40;

        /// <summary>
        /// 是否已按契约默认值初始化过。
        ///
        /// **为什么需要它**：老存档里根本没有 law 段，反序列化后所有数值都是 0，
        /// 若直接使用就会出现"嫌疑阈值 0 → 全员有罪"这种灾难。
        /// 用一个显式标志位区分"从未初始化"与"玩家真的设为 0"，
        /// 这样既能把老存档安全地升级成默认值，又不牺牲 0..100 的完整取值范围。
        /// </summary>
        public bool Initialized;

        /// <summary>法规总开关。</summary>
        public bool Enabled;

        /// <summary>投机嫌疑阈值 0..100。</summary>
        public double SuspicionThreshold;

        /// <summary>基准刑期（游戏日）1..360。</summary>
        public int JailDays;

        /// <summary>没收比例 0..100（%）。</summary>
        public double ConfiscationPercent;

        /// <summary>专项打击是否进行中（由 launchCrackdown 置位，游戏层消费后清零）。</summary>
        public bool CrackdownActive;

        /// <summary>本日已审查市民数（每个游戏日重置）。</summary>
        public int ScannedToday;

        /// <summary>
        /// 扫描游标：大地图市民数远超单次 400 的上限，用它**轮转**取样，
        /// 否则永远只审到同一批人。
        /// </summary>
        public int ScanCursor;

        /// <summary>累计判决人数（清空公示名单不会清零）。</summary>
        public int ConvictedTotal;

        /// <summary>累计没收金额（入财政）；清空公示名单不会清零。</summary>
        public double ConfiscatedTotal;

        /// <summary>
        /// 累计罚没带来的**资金回笼**，用于通胀口径的 drained
        /// （REGULATION-CONTRACT §5：`drained = 印花税 + 罚没 + 平准基金回吐`）。
        ///
        /// 为什么与 <see cref="ConfiscatedTotal"/> 分开：
        /// 前者是"公示用的罚没总额"，后者是"通胀口径的回笼"，**语义不同**，
        /// 数值目前相等但将来可能分化（例如部分罚没被退回）。
        /// 只在**真的没收成功**的那一次判决里累加。
        /// </summary>
        public double LawDrain;

        /// <summary>上次执法游戏日；从未执法为 -1。</summary>
        public int LastSweepDay;

        /// <summary>累计执法次数（诊断用）。</summary>
        public int SweepCount;

        /// <summary>条文开关表。</summary>
        public List<LawArticleState> Articles;

        /// <summary>
        /// **公示名单**：按判决游戏日倒序，最多 <see cref="kMaxConvictionRecords"/> 条，
        /// 供界面展示与存档。`clearConvictions` 清的就是它。
        /// </summary>
        public List<ConvictionRecord> Convictions;

        /// <summary>
        /// **因债务违约死亡的持久状态**（契约 §7）：幂等键 + 每天上限计数。
        /// 与 <see cref="Convictions"/> 分开，因为 `clearConvictions` 只清公示记录，
        /// **绝不能**因此让"已死过的人"重新变成候选人（那会重复处决）。
        /// </summary>
        public DebtDeathState DebtDeath;

        /// <summary>
        /// **在押登记表**（刑期生命周期的权威来源）：只放未释放的判决。
        ///
        /// 为什么必须与 <see cref="Convictions"/> 分开：
        /// 契约 §4 要求 `clearConvictions` **只清公示记录、不影响在押状态**。
        /// 如果只有一份名单，清空之后子项目就再也找不到这些囚犯去释放了
        /// （`Criminal.m_JailTime` 不会自动倒计时），他们会永久卡在监狱里。
        /// 因此刑满释放、界面赦免、在押对账一律以本表为准。
        ///
        /// 规模上界：每天最多判 <see cref="kMaxConvictionsPerSweep"/> 人、
        /// 刑期最多 <see cref="kMaxImposedJailDays"/> 天，因此同时最多约 14400 条。
        /// </summary>
        public List<ConvictionRecord> ActiveSentences;

        public FinancialLawState()
        {
            ResetToDefaults();
        }

        /// <summary>恢复契约 §4 的默认值并清空公示名单。</summary>
        public void ResetToDefaults()
        {
            Initialized = true;
            Enabled = kDefaultEnabled;
            SuspicionThreshold = kDefaultSuspicionThreshold;
            JailDays = kDefaultJailDays;
            ConfiscationPercent = kDefaultConfiscationPercent;
            CrackdownActive = false;
            ScannedToday = 0;
            ScanCursor = 0;
            ConvictedTotal = 0;
            ConfiscatedTotal = 0d;
            LawDrain = 0d;
            LastSweepDay = -1;
            SweepCount = 0;

            if (Articles == null)
            {
                Articles = new List<LawArticleState>();
            }
            else
            {
                Articles.Clear();
            }

            if (Convictions == null)
            {
                Convictions = new List<ConvictionRecord>();
            }
            else
            {
                Convictions.Clear();
            }

            if (ActiveSentences == null)
            {
                ActiveSentences = new List<ConvictionRecord>();
            }
            else
            {
                ActiveSentences.Clear();
            }

            EnsureInitialized();
        }

        /// <summary>
        /// 修补反序列化后可能为 null 的集合、补齐缺失的条文条目、
        /// 并把参数夹回合法区间（老存档没有这些字段时会是 0，直接使用会很危险）。
        /// </summary>
        public void EnsureInitialized()
        {
            if (Articles == null)
            {
                Articles = new List<LawArticleState>();
            }

            if (Convictions == null)
            {
                Convictions = new List<ConvictionRecord>();
            }

            if (ActiveSentences == null)
            {
                ActiveSentences = new List<ConvictionRecord>();
            }

            if (DebtDeath == null)
            {
                DebtDeath = new DebtDeathState();
            }

            DebtDeath.EnsureInitialized();

            // 老存档（没有 law 段）先整体升级成契约默认值。
            if (!Initialized)
            {
                Initialized = true;
                Enabled = kDefaultEnabled;
                SuspicionThreshold = kDefaultSuspicionThreshold;
                JailDays = kDefaultJailDays;
                ConfiscationPercent = kDefaultConfiscationPercent;
                LastSweepDay = -1;
            }

            // 补齐契约 §2 的 5 条条文（新存档、老存档、以及将来新增条文都要覆盖到）。
            string[] ids = FinancialLawCatalog.Ids();
            for (int i = 0; i < ids.Length; i++)
            {
                if (FinancialLawRules.FindArticle(this, ids[i]) == null)
                {
                    LawArticleState entry = new LawArticleState();
                    entry.ArticleId = ids[i];
                    entry.Enabled = true;
                    Articles.Add(entry);
                }
            }

            // 自愈：公示名单里还有未释放的记录、在押登记表却没有对应条目时补上。
            //
            // 正常运行时两边是一致写入的（登记表条目数 >= 公示名单里未释放的条数），
            // 因此下面这个 O(n·m) 的循环会被**跳过**；它只在
            // "存档缺少/损坏了在押登记表"时才真正跑起来 ——
            // 否则那些囚犯会永远无法释放（m_JailTime 不会自己倒计时）。
            int unreleasedInPublic = 0;
            for (int i = 0; i < Convictions.Count; i++)
            {
                ConvictionRecord record = Convictions[i];
                if (record != null && !record.Released && !string.IsNullOrEmpty(record.CitizenId))
                {
                    unreleasedInPublic += 1;
                }
            }

            if (ActiveSentences.Count < unreleasedInPublic)
            {
                for (int i = 0; i < Convictions.Count; i++)
                {
                    ConvictionRecord record = Convictions[i];
                    if (record == null || record.Released || string.IsNullOrEmpty(record.CitizenId))
                    {
                        continue;
                    }

                    if (FinancialLawRules.FindActiveSentence(this, record.CitizenId) == null)
                    {
                        ActiveSentences.Add(record.Clone());
                    }
                }
            }

            SuspicionThreshold = FinancialLawRules.NormalizeThreshold(SuspicionThreshold);
            JailDays = FinancialLawRules.NormalizeJailDays(JailDays);
            ConfiscationPercent = FinancialLawRules.NormalizeConfiscationPercent(ConfiscationPercent);

            if (ScannedToday < 0)
            {
                ScannedToday = 0;
            }

            if (ScanCursor < 0)
            {
                ScanCursor = 0;
            }

            if (ConvictedTotal < 0)
            {
                ConvictedTotal = 0;
            }

            if (ConfiscatedTotal < 0d)
            {
                ConfiscatedTotal = 0d;
            }

            if (LawDrain < 0d)
            {
                LawDrain = 0d;
            }

            if (SweepCount < 0)
            {
                SweepCount = 0;
            }

            if (LastSweepDay < -1)
            {
                LastSweepDay = -1;
            }
        }

        /// <summary>深拷贝，供 ExportState / 游戏层读取做防御性复制。</summary>
        public FinancialLawState Clone()
        {
            FinancialLawState copy = (FinancialLawState)MemberwiseClone();

            copy.Articles = new List<LawArticleState>();
            if (Articles != null)
            {
                for (int i = 0; i < Articles.Count; i++)
                {
                    copy.Articles.Add(Articles[i].Clone());
                }
            }

            copy.Convictions = new List<ConvictionRecord>();
            if (Convictions != null)
            {
                for (int i = 0; i < Convictions.Count; i++)
                {
                    copy.Convictions.Add(Convictions[i].Clone());
                }
            }

            copy.ActiveSentences = new List<ConvictionRecord>();
            if (ActiveSentences != null)
            {
                for (int i = 0; i < ActiveSentences.Count; i++)
                {
                    copy.ActiveSentences.Add(ActiveSentences[i].Clone());
                }
            }

            copy.EnsureInitialized();
            return copy;
        }
    }
}
