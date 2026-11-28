using System;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster.Domain
{
    /// <summary>
    /// 主模组**行业板块**维度（契约 §十 v1.9）的合法取值。
    ///
    /// 重要：这不是上市板（MainBoard / RiskWarning / GrowthBoard），
    /// 而是主模组新建的 `Sector` 维度。传错会被 `TriggerCustomMarketEvent` 拒绝（返回 false），
    /// 因此本模组只允许这四个值进入 <c>targetId</c>。
    /// </summary>
    public static class MarketSector
    {
        public const string Industry = "Industry";
        public const string Commerce = "Commerce";
        public const string Services = "Services";
        public const string Finance = "Finance";

        public static string[] All()
        {
            return new string[] { Industry, Commerce, Services, Finance };
        }

        /// <summary>大小写不敏感地校验板块名（主模组也是大小写不敏感的）。</summary>
        public static bool IsKnown(string sector)
        {
            if (string.IsNullOrEmpty(sector))
            {
                return false;
            }

            string[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i], sector, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>归一成主模组使用的规范写法；未知板块返回空串。</summary>
        public static string Normalize(string sector)
        {
            if (string.IsNullOrEmpty(sector))
            {
                return string.Empty;
            }

            string[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i], sector, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }

            return string.Empty;
        }

        public static string LabelZh(string sector)
        {
            string normalized = Normalize(sector);
            if (normalized == Industry) { return "工业"; }
            if (normalized == Commerce) { return "商业"; }
            if (normalized == Services) { return "服务业"; }
            if (normalized == Finance) { return "金融"; }
            return sector == null ? string.Empty : sector;
        }
    }

    /// <summary>市场冲击的下发通道（决定**实际**能下发的幅度）。</summary>
    public static class MarketShockChannel
    {
        /// <summary>主模组的参数化自定义事件入口可用 ⇒ 可按「灾害 × 严重度 × 受灾产业」精确下发。</summary>
        public const string Custom = "custom";

        /// <summary>退化到主模组现有 8 个目录事件 ⇒ 幅度与时长由目录固定。</summary>
        public const string Catalog = "catalog";

        /// <summary>没有下发（主模组未连接 / 设置关闭 / 无事可做）。</summary>
        public const string None = "none";
    }

    /// <summary>主模组突发事件目录里的一项（**只读镜像**，供降级链决定用哪个事件）。</summary>
    public sealed class MarketCatalogEntry
    {
        public string Id;
        public double MagnitudePercent;
        public int DurationDays;
        public string Scope;
        public string Sector;
    }

    /// <summary>
    /// 主模组目录的**镜像表**。
    ///
    /// 为什么要有镜像：降级到目录事件时，我们必须**如实报告**「实际下发的是哪个事件、多少幅度」，
    /// 而不是把自定义幅度的期望值写进公示记录（那是在骗玩家）。
    ///
    /// 镜像有两个来源：
    ///   1. 启动时的内置表（照抄主模组 `MarketEventCatalog.All()`，见 docs/PHASE1-BRIEF.md §A）；
    ///   2. 运行时通过反射桥接读取到的**真实目录**（优先，能自动跟上主模组改动）。
    /// 两者都失败也不影响功能：只用内置表。
    /// </summary>
    public static class MarketCatalogMirror
    {
        private static readonly object s_Lock = new object();
        private static Dictionary<string, MarketCatalogEntry> s_Entries;
        private static bool s_FromBridge;
        private static int s_Revision;

        /// <summary>镜像版本号：桥接更新或重置时 +1（界面据此提示"目录已同步"）。</summary>
        public static int Revision
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Revision;
                }
            }
        }

        /// <summary>当前镜像是否来自主模组的真实目录（false = 用内置表）。</summary>
        public static bool FromBridge
        {
            get
            {
                lock (s_Lock)
                {
                    return s_FromBridge;
                }
            }
        }

        /// <summary>内置表：主模组契约 §十 v1.4 的 8 个事件。</summary>
        public static MarketCatalogEntry[] BuiltIn()
        {
            return new MarketCatalogEntry[]
            {
                Entry("financial_crisis", 8d, 3, "market", ""),
                Entry("rate_cut", 5d, 2, "market", ""),
                Entry("broad_rally", 4d, 2, "market", ""),
                Entry("company_scandal", 12d, 2, "asset", ""),
                Entry("order_surge", 12d, 2, "asset", ""),
                Entry("mine_disaster", 18d, 3, "asset", ""),
                Entry("raw_material_spike", 9d, 2, "sector", "Industry"),
                Entry("tourism_boom", 7d, 2, "sector", "Commerce")
            };
        }

        public static MarketCatalogEntry Find(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            lock (s_Lock)
            {
                Dictionary<string, MarketCatalogEntry> table = Table();
                MarketCatalogEntry entry;
                if (table.TryGetValue(id, out entry))
                {
                    return entry;
                }

                return null;
            }
        }

        /// <summary>用桥接读到的真实目录覆盖镜像（失败时保持原样）。</summary>
        public static void ApplyFromBridge(List<MarketCatalogEntry> entries)
        {
            if (entries == null || entries.Count == 0)
            {
                return;
            }

            lock (s_Lock)
            {
                Dictionary<string, MarketCatalogEntry> table = new Dictionary<string, MarketCatalogEntry>(StringComparer.Ordinal);
                for (int i = 0; i < entries.Count; i++)
                {
                    MarketCatalogEntry entry = entries[i];
                    if (entry == null || string.IsNullOrEmpty(entry.Id))
                    {
                        continue;
                    }

                    table[entry.Id] = entry;
                }

                if (table.Count == 0)
                {
                    return;
                }

                s_Entries = table;
                s_FromBridge = true;
                s_Revision += 1;
            }
        }

        /// <summary>回到内置表（单测与「主模组断开」时使用）。</summary>
        public static void Reset()
        {
            lock (s_Lock)
            {
                s_Entries = null;
                s_FromBridge = false;
                s_Revision += 1;
            }
        }

        private static Dictionary<string, MarketCatalogEntry> Table()
        {
            if (s_Entries == null)
            {
                Dictionary<string, MarketCatalogEntry> table = new Dictionary<string, MarketCatalogEntry>(StringComparer.Ordinal);
                MarketCatalogEntry[] builtIn = BuiltIn();
                for (int i = 0; i < builtIn.Length; i++)
                {
                    table[builtIn[i].Id] = builtIn[i];
                }

                s_Entries = table;
            }

            return s_Entries;
        }

        private static MarketCatalogEntry Entry(string id, double magnitude, int days, string scope, string sector)
        {
            MarketCatalogEntry entry = new MarketCatalogEntry();
            entry.Id = id;
            entry.MagnitudePercent = magnitude;
            entry.DurationDays = days;
            entry.Scope = scope;
            entry.Sector = sector;
            return entry;
        }
    }

    /// <summary>一条已经决定要下发的市场冲击（**下发前的计划**，含降级理由）。</summary>
    public sealed class MarketShockPlan
    {
        /// <summary>见 <see cref="MarketShockChannel"/>。</summary>
        public string Channel;

        /// <summary>作用域：market / sector / asset。</summary>
        public string Scope;

        /// <summary>目标（sector / asset 作用域用；market 作用域为空串）。</summary>
        public string TargetId;

        /// <summary>方向：-1 利空（灾害默认）。</summary>
        public int Direction;

        /// <summary>实际下发幅度（%），正数。</summary>
        public double MagnitudePercent;

        /// <summary>实际下发时长（游戏日）。</summary>
        public int DurationDays;

        /// <summary>自定义通道里的事件名（中文）。</summary>
        public string NameZh;

        /// <summary>自定义通道里的事件名（英文）。</summary>
        public string NameEn;

        /// <summary>目录通道里对应的目录事件 id（自定义通道为空串）。</summary>
        public string CatalogId;

        /// <summary>降级理由（自定义通道可用时为空串）。</summary>
        public string DegradeNoteZh;
    }

    /// <summary>
    /// 市场冲击计划器：**降级链的唯一决策点**。
    ///
    /// 决策顺序（决策点 A = ③ 混合 + 优雅降级）：
    ///   1. 设置里关掉了「推送市场冲击」 ⇒ 空计划（渠道 none）；
    ///   2. 主模组的 `TriggerCustomMarketEvent` 可用 ⇒ **一条自定义计划**，
    ///      幅度/时长按严重度精确计算，作用域优先取灾害的首选板块；
    ///   3. 否则退化到目录事件 ⇒ 按严重度选 1~2 个**目录**事件，
    ///      幅度与时长**取自目录本身**（镜像表），并把降级理由写进记录；
    ///   4. 目录里也没有可用事件 ⇒ 空计划（渠道 none）。
    /// </summary>
    public static class MarketShockPlanner
    {
        /// <summary>目录降级链：严重度 → 依次尝试的目录事件 id。</summary>
        public static string[] CatalogLadder(int severity)
        {
            int level = DisasterRules.Normalize(severity);
            if (level == DisasterSeverity.Light)
            {
                return new string[] { "raw_material_spike" };
            }

            if (level == DisasterSeverity.Moderate)
            {
                return new string[] { "financial_crisis" };
            }

            if (level == DisasterSeverity.Severe)
            {
                return new string[] { "financial_crisis", "raw_material_spike" };
            }

            // 灾难档：能拿到具体标的时打一发最重的资产级事件，再叠一发全市场。
            return new string[] { "mine_disaster", "financial_crisis" };
        }

        /// <summary>
        /// 自定义通道实际使用的板块；不在合法板块集合里时返回空串（调用方会退到 market 作用域）。
        /// </summary>
        public static string ResolveSector(DisasterDefinition definition, bool sectorSupported)
        {
            if (definition == null || !sectorSupported)
            {
                return string.Empty;
            }

            return MarketSector.Normalize(definition.PreferredSector);
        }

        /// <summary>
        /// 生成市场冲击计划。
        /// </summary>
        /// <param name="definition">灾害定义。</param>
        /// <param name="severity">严重度 1..4。</param>
        /// <param name="pushMarketShock">设置项：是否推送市场冲击。</param>
        /// <param name="customApiReady">桥接探测：主模组是否提供 <c>TriggerCustomMarketEvent</c>。</param>
        /// <param name="sectorAvailable">桥接探测：主模组是否提供行业板块维度（自定义入口可用即为 true）。</param>
        /// <param name="assetTargetId">可用的标的 id（没有则空串）—— 目录降级链里资产级事件需要它。</param>
        public static List<MarketShockPlan> Build(
            DisasterDefinition definition,
            int severity,
            bool pushMarketShock,
            bool customApiReady,
            bool sectorAvailable,
            string assetTargetId)
        {
            List<MarketShockPlan> plans = new List<MarketShockPlan>();
            if (definition == null || !pushMarketShock)
            {
                return plans;
            }

            int level = DisasterRules.Normalize(severity);

            if (customApiReady)
            {
                string sector = ResolveSector(definition, sectorAvailable);

                MarketShockPlan plan = new MarketShockPlan();
                plan.Channel = MarketShockChannel.Custom;
                // 拿不到合法板块时退到全市场；**同一场灾害只下发一次**，
                // 避免"同板块打两次"造成重复计一次冲击。
                plan.Scope = string.IsNullOrEmpty(sector) ? "market" : "sector";
                plan.TargetId = string.IsNullOrEmpty(sector) ? string.Empty : sector;
                plan.Direction = -1;
                // 主模组把幅度夹在 ±30 并对 NaN/Infinity/0 直接拒绝；
                // 严重度最高档 25% 仍在其内，因此不需要本模组再夹一次。
                plan.MagnitudePercent = DisasterRules.MagnitudeFor(level);
                plan.DurationDays = DisasterRules.DurationFor(level);
                plan.NameZh = definition.NameZh + "（" + DisasterSeverity.LabelZh(level) + "）";
                plan.NameEn = definition.NameEn + " (" + DisasterSeverity.LabelEn(level) + ")";
                plan.CatalogId = string.Empty;
                plan.DegradeNoteZh = string.Empty;
                plans.Add(plan);
                return plans;
            }

            string[] ladder = CatalogLadder(level);
            for (int i = 0; i < ladder.Length; i++)
            {
                string id = ladder[i];
                MarketCatalogEntry entry = MarketCatalogMirror.Find(id);
                if (entry == null)
                {
                    continue;
                }

                string targetId = string.Empty;
                if (string.Equals(entry.Scope, "asset", StringComparison.Ordinal))
                {
                    // 资产级事件必须指名标的；拿不到就跳过这一档（继续尝试后面的全市场档）。
                    if (string.IsNullOrEmpty(assetTargetId))
                    {
                        continue;
                    }

                    targetId = assetTargetId;
                }
                else if (string.Equals(entry.Scope, "sector", StringComparison.Ordinal))
                {
                    targetId = entry.Sector == null ? string.Empty : entry.Sector;
                }

                MarketShockPlan plan = new MarketShockPlan();
                plan.Channel = MarketShockChannel.Catalog;
                plan.Scope = entry.Scope;
                plan.TargetId = targetId;
                plan.Direction = -1;
                plan.MagnitudePercent = entry.MagnitudePercent;
                plan.DurationDays = entry.DurationDays;
                plan.NameZh = "目录事件：" + CatalogDisplayZh(entry.Id);
                plan.NameEn = "Catalog event: " + entry.Id;
                plan.CatalogId = entry.Id;
                plan.DegradeNoteZh = string.Equals(entry.Scope, "sector", StringComparison.Ordinal)
                    ? "主模组未提供参数化入口，已退化到目录板块事件（幅度由目录固定；板块匹配取决于主模组该事件的实现）。"
                    : "主模组未提供参数化入口，已退化到目录事件（幅度与时长由目录固定，无法按严重度精确缩放）。";
                plans.Add(plan);
            }

            return plans;
        }

        /// <summary>计划里所有通道的合计幅度（公示记录里的「市场影响」）。</summary>
        public static double TotalMagnitude(List<MarketShockPlan> plans)
        {
            if (plans == null)
            {
                return 0d;
            }

            double total = 0d;
            for (int i = 0; i < plans.Count; i++)
            {
                if (plans[i] != null)
                {
                    total += plans[i].MagnitudePercent;
                }
            }

            return total;
        }

        /// <summary>计划的渠道汇总（界面显示用）。</summary>
        public static string ChannelOf(List<MarketShockPlan> plans)
        {
            if (plans == null || plans.Count == 0)
            {
                return MarketShockChannel.None;
            }

            return plans[0].Channel;
        }

        /// <summary>目录事件 id 的中文短名（公示记录与界面用；未知 id 原样返回）。</summary>
        public static string CatalogDisplayZh(string id)
        {
            if (string.Equals(id, "financial_crisis", StringComparison.Ordinal)) { return "金融危机"; }
            if (string.Equals(id, "rate_cut", StringComparison.Ordinal)) { return "央行降息"; }
            if (string.Equals(id, "broad_rally", StringComparison.Ordinal)) { return "全面利好"; }
            if (string.Equals(id, "company_scandal", StringComparison.Ordinal)) { return "公司丑闻"; }
            if (string.Equals(id, "order_surge", StringComparison.Ordinal)) { return "订单暴增"; }
            if (string.Equals(id, "mine_disaster", StringComparison.Ordinal)) { return "矿难事故"; }
            if (string.Equals(id, "raw_material_spike", StringComparison.Ordinal)) { return "原料涨价"; }
            if (string.Equals(id, "tourism_boom", StringComparison.Ordinal)) { return "旅游旺季"; }
            return id;
        }
    }
}
