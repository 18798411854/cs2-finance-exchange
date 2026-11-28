using System;
using System.Collections.Generic;

namespace ExchangeBuilding.Domain
{
    /// <summary>一档等级对应的效果。</summary>
    public sealed class LevelEffect
    {
        /// <summary>等级 0..5。0 = 没有交易中心。</summary>
        public int Level;

        /// <summary>等级中文名（界面显示）。</summary>
        public string NameZh;

        /// <summary>等级英文名。</summary>
        public string NameEn;

        /// <summary>交易手续费折扣（%，0..15）。</summary>
        public double FeeDiscountPercent;

        /// <summary>市银行授信额度加成（%，0..50）。</summary>
        public double CreditBonusPercent;
    }

    /// <summary>
    /// 交易中心目录：等级表 + 建 prefab 用的固定常量 + 模板挑选的关键字。
    ///
    /// **冻结项（改名就会破坏存档，绝对不能动）**：
    ///   * <see cref="kPrefabName"/> —— 运行时新建 prefab 的名字；
    ///     `PrefabID` 由它派生，改名会让存档里的建筑对不上（见 docs/FEASIBILITY.md §八）；
    ///   * 等级的效果系数（3% / 10% 每级）—— 已与玩家/上层确认过。
    /// </summary>
    public static class BuildingCatalog
    {
        /// <summary>
        /// **是否使用 <c>Locked</c> 组件来遮蔽建造菜单** —— 冻结为 <c>false</c>。
        ///
        /// 为什么：ECS 的 `Exclude&lt;Locked&gt;` 是**按组件存在性**过滤的，**不看启用状态**。
        /// 只要实体上有 Locked（哪怕 `SetComponentEnabled(false)`），所有 `WithNone&lt;Locked&gt;()`
        /// 的查询（建造菜单/工具就是这类）就再也看不到它 —— 玩家两次"菜单里找不到交易中心"就是这个。
        ///
        /// "每城一个"改由运行时拆除多余建筑保证，不依赖菜单遮蔽。
        /// **不要把它改回 true。**
        /// </summary>
        public const bool kUseLockedComponent = false;

        /// <summary>实测的菜单分类（prefab 的 <c>UIObjectData.m_Group</c>）。</summary>
        public const string kPrimaryMenuGroup = "LargeParks";

        /// <summary>该分类的中文界面名（Locale.cok 实测：`Assets.SUB_SERVICE_DESCRIPTION[LargeParks]`
        /// = "大型公园和广场可服务于大量…游客"，属于**基础游戏**的公园服务子分类，非 DLC）。</summary>
        public const string kPrimaryMenuGroupZh = "大型公园和广场";

        /// <summary>运行时新建 prefab 的**固定名字**（**永不改名**）。</summary>
        public const string kPrefabName = "ExchangeTradingCenter";

        /// <summary>最高等级。</summary>
        public const int kMaxLevel = 5;

        /// <summary>每级的交易手续费折扣（%）。</summary>
        public const double kFeeDiscountPerLevel = 3d;

        /// <summary>每级的市银行授信额度加成（%）。</summary>
        public const double kCreditBonusPerLevel = 10d;

        private static LevelEffect[] s_Levels;

        /// <summary>全部等级（0..5）。</summary>
        public static LevelEffect[] Levels()
        {
            if (s_Levels == null)
            {
                LevelEffect[] all = new LevelEffect[kMaxLevel + 1];
                string[] zh = new string[] { "未建造", "一级交易中心", "二级交易中心", "三级交易中心", "四级交易中心", "五级交易中心" };
                string[] en = new string[] { "Not built", "Trading Centre Lv.1", "Trading Centre Lv.2", "Trading Centre Lv.3", "Trading Centre Lv.4", "Trading Centre Lv.5" };

                for (int level = 0; level <= kMaxLevel; level++)
                {
                    LevelEffect effect = new LevelEffect();
                    effect.Level = level;
                    effect.NameZh = zh[level];
                    effect.NameEn = en[level];
                    effect.FeeDiscountPercent = kFeeDiscountPerLevel * level;
                    effect.CreditBonusPercent = kCreditBonusPerLevel * level;
                    all[level] = effect;
                }

                s_Levels = all;
            }

            return s_Levels;
        }

        public static LevelEffect EffectFor(int level)
        {
            LevelEffect[] all = Levels();
            int clamped = level < 0 ? 0 : (level > kMaxLevel ? kMaxLevel : level);
            return all[clamped];
        }

        // =====================================================================
        // 模板挑选（沿用探针两轮实测后的规则）
        // =====================================================================

        /// <summary>最小占地（格²）。</summary>
        public const int kMinLotArea = 20;

        /// <summary>最大占地（格²）。巨型工业/机场一律不要（探针第一轮就是被 26860 格² 的挖掘机带偏的）。</summary>
        public const int kMaxLotArea = 96;

        /// <summary>理想占地（格²）。</summary>
        public const int kIdealLotArea = 48;

        /// <summary>
        /// 低于这个高度的模板会被**强降权**（不是排除）。
        /// 理由：`ChirperPark03` 这类 5 m 装饰小公园体量完全不像"交易中心"；
        /// 但直接排除可能把候选池清空（很多可放置建筑都很矮），所以用重罚代替拒收。
        /// </summary>
        public const float kMinCredibleHeight = 20f;

        public const float kMinPreferredHeight = 30f;
        public const float kMaxPreferredHeight = 80f;

        /// <summary>
        /// 首选关键字。**实测命名规律（探针第二轮日志）**：
        /// 商业高层在游戏里叫 `EU_CommercialHigh01_L5_6x6` / `NA_CommercialHigh02_L4_5x5` 这种
        /// —— **没有 `Office` 前缀**，所以 `Commercial` 必须在内，且要允许 `EU_`/`NA_` 区域前缀。
        /// </summary>
        private static readonly string[] kPreferredKeywords = new string[]
        {
            // **机构感**：越像"金融/政务/文化机构"，越适合当交易中心。
            "CityHall", "Museum", "Library", "University", "College", "Court",
            "Parliament", "Office", "Bank", "Theatre", "Theater", "Opera",
            "Convention", "Exhibition", "Finance", "Financial", "Exchange",
            "Stock", "Trade", "Corporate", "Headquarter", "Tower", "CommercialHigh"
        };

        /// <summary>
        /// **强排斥（只扣分、不排除）**：装饰/公园类。
        /// 玩家明确说过"ChiirperPark03 那种小公园不合理"，但**不能硬排除**——
        /// 上次就是用硬排除把候选池清空过一次。这里用 -5000 的重罚代替拒收。
        /// </summary>
        private static readonly string[] kDiscouragedKeywords = new string[]
        {
            "Park", "Plaza", "Garden", "Playground", "Fountain", "Restroom",
            "Bench", "Kiosk", "Tree", "Statue", "Monument", "Picnic", "Lawn",
            "Hedge", "Flower", "Bush", "Trail", "Pier", "Deck", "Canopy",
            "Lamp", "Bollard", "Shelter", "Pavilion", "Rotunda", "Bandstand",
            "Chirper", "Decor", "Prop", "Sign",

            // 体育/球场类：篮球场/网球场/球场…体量与应用场景都不对（实测选中过 BasketballCourt04）
            "Basketball", "Tennis", "Football", "Soccer", "Baseball", "Hockey",
            "Golf", "Court", "Field", "Pitch", "Rink", "Arena", "Sports",
            "Gym", "Pool", "Track", "Stadium", "Athletic", "Basket"
        };

        /// <summary>
        /// 排除名单：带独特功能/任务依赖的机构建筑，以及重工业/交通设施。
        /// （探针两轮实测：这些要么有解锁链，要么体量与性质完全不符。）
        /// </summary>
        private static readonly string[] kExcludedNameParts = new string[]
        {
            // **结构上不可用**：升级件 / 点位 / 扩建件。
            "Spots", "Upgrade", "Extension", "Wing", "Practice",

            // 注意：**不在这里**排除 CityHall/University/Museum/Parliament 这类"机构"名字。
            // 原因：它们正是玩家想要的"机构感"，而"到底能不能用"由 IsUsable 的
            // signature / unique / upgrade 三个硬判定把关 —— 真正的独特建筑进不来，
            // 非 signature 的同名类别建筑（例如某个服务楼）就应该被允许当模板。
            "Embassy", "Ministry", "Investigation", "Agency", "Customs", "Immigration",

            // **带具体城市服务功能**的设施：用它当交易中心会凭空获得消防/治安/医疗等覆盖，
            // 属于"独特功能"，必须排除（公园/广场不在这一类，它们只是装饰，靠扣分处理）。
            "FireStation", "Fire", "Police", "Hospital", "Clinic", "School",
            "Prison", "Water", "Power", "Electric", "Garbage", "Sewage",
            "Deathcare", "Cemetery", "Crematorium", "Telecom", "Post", "Mail",
            "Depot", "Station", "Airport", "Harbor", "Port", "Bus", "Tram",
            "Subway", "Train", "Parking", "Ferry", "Taxi", "Laboratory",

            // **重工业 / 采掘 / 巨型设施**：体量与性质完全不符。
            "Excavator", "Mine", "Mining", "Oil", "Farm", "Forest", "Industry",
            "Industrial", "Warehouse", "Factory", "Cargo", "Quarry", "Silo",
            "Terminal", "Pumping", "Treatment", "Dam", "Nuclear", "Coal",
            "Solar", "Wind", "Turbine", "Refinery", "Smelter", "Mill",
            "Livestock", "Slaughter", "Bakery", "Brewery", "Storage", "Yard",

            // **住宅**：不是"机构"，也不会长成办公楼的样子。
            "Residential", "House", "Low01", "Low02"
        };

        public static bool IsPreferredName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            for (int i = 0; i < kPreferredKeywords.Length; i++)
            {
                if (name.IndexOf(kPreferredKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>是否是装饰/公园类（只扣分，不排除）。</summary>
        public static bool IsDiscouragedName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            for (int i = 0; i < kDiscouragedKeywords.Length; i++)
            {
                if (name.IndexOf(kDiscouragedKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsExcludedName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return true;
            }

            for (int i = 0; i < kExcludedNameParts.Length; i++)
            {
                if (name.IndexOf(kExcludedNameParts[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
