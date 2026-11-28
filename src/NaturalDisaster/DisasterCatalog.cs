using System;
using System.Collections.Generic;

namespace FinanceExchange.NaturalDisaster.Domain
{
    /// <summary>
    /// 灾害族：决定走哪条「游戏事件管线」。
    ///
    /// 证据（Game.dll IL，详见 docs\IL-EVIDENCE.md）：
    ///   * <c>weather</c> —— prefab 带 <c>Game.Prefabs.WeatherPhenomenonData</c>，
    ///     实例化后由 <c>Game.Events.InitializeSystem::InitializeWeatherEvent</c> 初始化，
    ///     由 <c>Game.Simulation.WeatherPhenomenonSystem</c> 推进（龙卷风漏斗 + 雷击）。
    ///   * <c>fire</c> —— prefab 带 <c>Game.Prefabs.FireData</c>，由 <c>Game.Events.InitializeSystem::InitializeFire</c>
    ///     生成 <c>Game.Events.Ignite</c> 子事件，<c>IgniteSystem</c> 点燃目标。
    ///   * <c>water</c> —— prefab 带 <c>Game.Prefabs.WaterLevelChangeData</c>（海啸；本模组 v1 不改真实水位）。
    ///   * <c>ground</c> —— 基础游戏**没有**地震/陨石/天坑 prefab（Locale.cok 无对应本地化键），
    ///     因此只能走「模拟」：实例化游戏的摧毁事件 prefab 并把目标写进 <c>TargetElement</c>。
    /// </summary>
    public static class DisasterFamily
    {
        public const string Weather = "weather";
        public const string Fire = "fire";
        public const string Water = "water";
        public const string Ground = "ground";
    }

    /// <summary>
    /// 一个灾害的静态定义（目录项）。
    ///
    /// **不可变事实**：字段名与 <c>Id</c> 一旦发布即视为冻结契约（界面、存档记录都引用 Id）。
    /// </summary>
    public sealed class DisasterDefinition
    {
        /// <summary>稳定 id（存档与记录引用它，不得改名）。</summary>
        public string Id;

        public string NameZh;
        public string NameEn;

        /// <summary>true = **模拟灾害**（基础游戏没有对应 prefab，界面必须如实标注）。</summary>
        public bool Simulated;

        /// <summary>见 <see cref="DisasterFamily"/>。</summary>
        public string Family;

        /// <summary>
        /// 该灾害对应的游戏 prefab 判定关键字（小写、逗号分隔，任一命中即可）。
        /// 由游戏层在运行时对 prefab 名做包含匹配；匹配不到时该灾害标记为「不可用」，
        /// **绝不**退化成凭空造 prefab。
        /// </summary>
        public string PrefabKeywords;

        /// <summary>受影响产业的稳定 id（见 <see cref="IndustryTag"/>）。</summary>
        public string[] Industries;

        /// <summary>首选市场板块（自定义事件 API 的 targetId，或资产作用域的归属）。</summary>
        public string PreferredSector;

        /// <summary>基础影响半径（游戏世界单位，1 格 ≈ 8 单位）。</summary>
        public double BaseRadius;

        /// <summary>基准摧毁/影响目标数（严重度会放大它）。</summary>
        public int BaseTargets;

        /// <summary>界面用的一句话说明（中文）。</summary>
        public string SummaryZh;

        /// <summary>界面用的一句话说明（英文）。</summary>
        public string SummaryEn;

        /// <summary>本灾害是否可能造成「水位未模拟」这类限制（界面如实提示）。</summary>
        public bool NotesWaterNotSimulated;
    }

    /// <summary>受影响产业的稳定 id（与主模组 <c>MarketFactor</c> 的语义对齐）。</summary>
    public static class IndustryTag
    {
        public const string Forestry = "forestry";
        public const string Oil = "oil";
        public const string Ore = "ore";
        public const string Farming = "farming";
        public const string Industry = "industry";
        public const string Office = "office";
        public const string Commerce = "commerce";
        public const string Logistics = "logistics";
        public const string Residential = "residential";

        /// <summary>把稳定 id 翻成中文名（界面与公示记录都用它）。</summary>
        public static string LabelZh(string tag)
        {
            if (tag == Forestry) { return "林业"; }
            if (tag == Oil) { return "石油"; }
            if (tag == Ore) { return "矿石"; }
            if (tag == Farming) { return "农业"; }
            if (tag == Industry) { return "制造业"; }
            if (tag == Office) { return "办公 / 金融"; }
            if (tag == Commerce) { return "商业"; }
            if (tag == Logistics) { return "物流货运"; }
            if (tag == Residential) { return "住宅 / 人口"; }
            return tag;
        }

        /// <summary>把稳定 id 翻成英文名。</summary>
        public static string LabelEn(string tag)
        {
            if (tag == Forestry) { return "Forestry"; }
            if (tag == Oil) { return "Oil"; }
            if (tag == Ore) { return "Ore"; }
            if (tag == Farming) { return "Farming"; }
            if (tag == Industry) { return "Manufacturing"; }
            if (tag == Office) { return "Office / Finance"; }
            if (tag == Commerce) { return "Commerce"; }
            if (tag == Logistics) { return "Logistics"; }
            if (tag == Residential) { return "Residential"; }
            return tag;
        }
    }

    /// <summary>
    /// 灾害目录：7 个**真实**灾害（走游戏 prefab + 事件管线）+ 3 个**模拟**灾害
    /// （基础游戏无 prefab，界面明确标注「模拟」）。
    ///
    /// 真实项是否可用**由运行时 prefab 枚举决定**（见 <c>DisasterPrefabScanner</c>）：
    ///   匹配不到就显示「未在游戏中找到对应灾害 prefab」并禁用触发按钮，
    ///   绝不退化成本模组自己伪造 prefab。
    /// </summary>
    public static class DisasterCatalog
    {
        public const string Tornado = "tornado";
        public const string HailStorm = "hailstorm";
        public const string ThunderStorm = "thunderstorm";
        public const string BuildingFire = "building_fire";
        public const string ForestFire = "forest_fire";
        public const string Flood = "flood";
        public const string Tsunami = "tsunami";
        public const string Earthquake = "earthquake";
        public const string Meteor = "meteor";
        public const string Sinkhole = "sinkhole";

        private static DisasterDefinition[] s_All;

        public static DisasterDefinition[] All()
        {
            if (s_All == null)
            {
                DisasterDefinition[] all = new DisasterDefinition[10];

                all[0] = MakeReal(Tornado, "龙卷风", "Tornado", DisasterFamily.Weather,
                    "tornado",
                    new string[] { IndustryTag.Forestry, IndustryTag.Ore, IndustryTag.Farming, IndustryTag.Industry, IndustryTag.Logistics },
                    "Industry", 190d, 26,
                    "真实的移动漏斗：沿路径卷入并摧毁建筑与树木，附带雷击起火。",
                    "A real moving funnel: shreds buildings and trees along its path and throws lightning.");

                all[1] = MakeReal(HailStorm, "冰雹暴", "Hail Storm", DisasterFamily.Weather,
                    "hail",
                    new string[] { IndustryTag.Farming, IndustryTag.Forestry, IndustryTag.Commerce },
                    "Industry", 260d, 34,
                    "大范围冰雹：以区域损伤为主，农业与林业受灾最重。",
                    "Wide-area hail: mostly area damage, hardest on farming and forestry.");

                all[2] = MakeReal(ThunderStorm, "雷暴与雷击", "Thunderstorm & Lightning", DisasterFamily.Weather,
                    // ⚠️ 这里刻意**不**写裸关键字 "storm"：它会同时命中 "Hail Storm" /
                    // "Snow Storm" / "Fire Storm"，把别的气象 prefab 误标成雷暴。
                    // 宁可漏判（显示「不可用」并如实报告原因），也不要错判（触发错的灾害）。
                    // 等游戏内 `Prefab scan` 日志给出真实 prefab 名后，再按需补精确关键字。
                    "thunder,lightning",
                    new string[] { IndustryTag.Forestry, IndustryTag.Office, IndustryTag.Commerce },
                    "Services", 220d, 20,
                    "雷暴云团：随机雷击点燃建筑，可能演变为城区大火。",
                    "A thunder cell: lightning ignites buildings and can grow into an urban fire.");

                all[3] = MakeReal(BuildingFire, "建筑火灾", "Building Fire", DisasterFamily.Fire,
                    "building,house,urban",
                    new string[] { IndustryTag.Industry, IndustryTag.Commerce, IndustryTag.Office, IndustryTag.Residential },
                    "Commerce", 0d, 1,
                    "从单栋建筑起火，火势会自行蔓延、烧穿结构并留下废墟。",
                    "Starts in one building; the game spreads it, burns through the structure and leaves rubble.");

                all[4] = MakeReal(ForestFire, "森林火灾", "Forest Fire", DisasterFamily.Fire,
                    "forest,tree,wild",
                    new string[] { IndustryTag.Forestry, IndustryTag.Farming },
                    "Industry", 160d, 18,
                    "林地起火：烧毁树木，重创林业产业链。",
                    "Ignites woodland: burns trees and hits the forestry chain hard.");

                all[5] = MakeReal(Flood, "洪水 / 内涝", "Flood", DisasterFamily.Water,
                    "flood,water",
                    new string[] { IndustryTag.Farming, IndustryTag.Commerce, IndustryTag.Logistics, IndustryTag.Residential },
                    "Commerce", 240d, 22,
                    "沿河 / 沿海区域受灾。**v1 不改真实水位**，只做沿岸建筑损伤与市场冲击。",
                    "Hits river and coastal districts. **v1 does not change real water levels** - only coastal damage and a market shock.");

                all[6] = MakeReal(Tsunami, "海啸", "Tsunami", DisasterFamily.Water,
                    "tsunami",
                    new string[] { IndustryTag.Commerce, IndustryTag.Logistics, IndustryTag.Residential, IndustryTag.Farming },
                    "Commerce", 320d, 30,
                    "巨浪冲击海岸带。**v1 不改真实水位**，只做沿岸建筑损伤与市场冲击。",
                    "A huge wave hits the coastline. **v1 does not change real water levels** - only coastal damage and a market shock.");

                // ===== 以下三项基础游戏没有 prefab（Locale.cok 无对应键）⇒ 模拟 =====
                all[7] = MakeSimulated(Earthquake, "地震", "Earthquake", DisasterFamily.Ground,
                    new string[] { IndustryTag.Ore, IndustryTag.Industry, IndustryTag.Office, IndustryTag.Residential, IndustryTag.Logistics },
                    "Industry", 300d, 40,
                    "**模拟灾害**：基础游戏没有地震 prefab。以震中半径内的建筑损伤/摧毁波 + 板块冲击表现。",
                    "**Simulated**: the base game has no earthquake prefab. Rendered as a damage/destroy wave inside an epicentre radius plus a sector shock.");

                all[8] = MakeSimulated(Meteor, "陨石", "Meteor", DisasterFamily.Ground,
                    new string[] { IndustryTag.Ore, IndustryTag.Industry, IndustryTag.Forestry, IndustryTag.Residential },
                    "Industry", 150d, 20,
                    "**模拟灾害**：基础游戏没有陨石 prefab。落点小半径内高密度摧毁 + 强板块冲击。",
                    "**Simulated**: the base game has no meteor prefab. Dense destruction in a small impact radius plus a strong sector shock.");

                all[9] = MakeSimulated(Sinkhole, "天坑", "Sinkhole", DisasterFamily.Ground,
                    new string[] { IndustryTag.Industry, IndustryTag.Commerce, IndustryTag.Logistics },
                    "Commerce", 90d, 10,
                    "**模拟灾害**：基础游戏没有天坑 prefab。小半径内定点摧毁，主要打击制造业与商业。",
                    "**Simulated**: the base game has no sinkhole prefab. Point destruction in a small radius, mainly hitting manufacturing and commerce.");

                s_All = all;
            }

            return s_All;
        }

        public static DisasterDefinition Find(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            DisasterDefinition[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Id, id, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }

            return null;
        }

        /// <summary>按族筛选（界面按分组渲染用）。</summary>
        public static List<DisasterDefinition> ForFamily(string family)
        {
            List<DisasterDefinition> list = new List<DisasterDefinition>();
            DisasterDefinition[] all = All();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Family, family, StringComparison.Ordinal))
                {
                    list.Add(all[i]);
                }
            }

            return list;
        }

        /// <summary>族的中文名。</summary>
        public static string FamilyLabelZh(string family)
        {
            if (family == DisasterFamily.Weather) { return "气象灾害"; }
            if (family == DisasterFamily.Fire) { return "火灾"; }
            if (family == DisasterFamily.Water) { return "水患"; }
            if (family == DisasterFamily.Ground) { return "地质灾害（模拟）"; }
            return family;
        }

        /// <summary>族的英文名。</summary>
        public static string FamilyLabelEn(string family)
        {
            if (family == DisasterFamily.Weather) { return "Weather"; }
            if (family == DisasterFamily.Fire) { return "Fire"; }
            if (family == DisasterFamily.Water) { return "Water"; }
            if (family == DisasterFamily.Ground) { return "Geological (simulated)"; }
            return family;
        }

        private static DisasterDefinition MakeReal(
            string id, string nameZh, string nameEn, string family, string keywords,
            string[] industries, string sector, double radius, int targets,
            string summaryZh, string summaryEn)
        {
            DisasterDefinition definition = new DisasterDefinition();
            definition.Id = id;
            definition.NameZh = nameZh;
            definition.NameEn = nameEn;
            definition.Simulated = false;
            definition.Family = family;
            definition.PrefabKeywords = keywords;
            definition.Industries = industries;
            definition.PreferredSector = sector;
            definition.BaseRadius = radius;
            definition.BaseTargets = targets;
            definition.SummaryZh = summaryZh;
            definition.SummaryEn = summaryEn;
            definition.NotesWaterNotSimulated = family == DisasterFamily.Water;
            return definition;
        }

        private static DisasterDefinition MakeSimulated(
            string id, string nameZh, string nameEn, string family,
            string[] industries, string sector, double radius, int targets,
            string summaryZh, string summaryEn)
        {
            DisasterDefinition definition = new DisasterDefinition();
            definition.Id = id;
            definition.NameZh = nameZh;
            definition.NameEn = nameEn;
            definition.Simulated = true;
            definition.Family = family;
            definition.PrefabKeywords = string.Empty;
            definition.Industries = industries;
            definition.PreferredSector = sector;
            definition.BaseRadius = radius;
            definition.BaseTargets = targets;
            definition.SummaryZh = summaryZh;
            definition.SummaryEn = summaryEn;
            definition.NotesWaterNotSimulated = false;
            return definition;
        }
    }
}
