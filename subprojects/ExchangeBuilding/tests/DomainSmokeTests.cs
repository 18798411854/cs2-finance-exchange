using ExchangeBuilding.Domain;
using System;
using System.Collections.Generic;

/// <summary>
/// Domain-layer smoke tests for the ExchangeBuilding product.
///
/// Only src\Domain is compiled here - no Unity, no game assemblies - so the level
/// table, the two effects, the once-per-city decision and the template picking can
/// be verified in a second without launching the game.
/// Assertions are append-only.
/// </summary>
public static class DomainSmokeTests
{
    private static int s_Assertions;

    public static int Main()
    {
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch
        {
        }

        try
        {
            Run();
            Console.WriteLine("Domain smoke tests passed: " + s_Assertions);
            return 0;
        }
        catch (Exception exception)
        {
            Console.WriteLine("FAILED after " + s_Assertions + " assertions: " + exception.Message);
            return 1;
        }
    }

    private static void Run()
    {
        Step("FrozenConstants", TestFrozenConstants);
        Step("LevelTable", TestLevelTable);
        Step("LevelFor", TestLevelFor);
        Step("Effects", TestEffects);
        Step("EffectMath", TestEffectMath);
        Step("AdoptBase", TestAdoptBase);
        Step("Placeable", TestPlaceable);
        Step("TemplateBand", TestTemplateBand);
        Step("TemplateNames", TestTemplateNames);
        Step("TemplateScore", TestTemplateScore);
        Step("TemplatePick", TestTemplatePick);
        Step("TemplateOverride", TestTemplateOverride);
        Step("InstitutionScore", TestInstitutionScore);
        Step("SportsPenalty", TestSportsPenalty);
        Step("MenuGroup", TestMenuGroup);
        Step("RetryPolicy", TestRetryPolicy);
        Step("Presence", TestPresence);
        Step("MenuLock", TestMenuLock);
        Step("StoreDefaults", TestStoreDefaults);
        Step("StoreLevels", TestStoreLevels);
        Step("StoreBaselines", TestStoreBaselines);
        Step("StoreRescan", TestStoreRescan);
    }

    private static void Step(string name, Action body)
    {
        Console.WriteLine("  ... " + name);
        body();
    }

    private static BuildingCandidate Make(string name, int w, int h, float height)
    {
        BuildingCandidate candidate = new BuildingCandidate();
        candidate.Name = name;
        candidate.LotWidth = w;
        candidate.LotHeight = h;
        candidate.Height = height;
        // 默认造一个"可手动放置"的候选；测试里再按需把某些标志翻掉。
        candidate.HasPlaceableObject = true;
        candidate.HasUIGroup = true;
        return candidate;
    }

    private static void TestFrozenConstants()
    {
        // Renaming the prefab changes its PrefabID and breaks every saved building.
        Assert(BuildingCatalog.kPrefabName == "ExchangeTradingCenter", "the prefab name is frozen");
        Assert(BuildingCatalog.kMaxLevel == 5, "the maximum level is 5");
        Assert(Math.Abs(BuildingCatalog.kFeeDiscountPerLevel - 3d) < 0.0001d, "fee discount is 3% per level");
        Assert(Math.Abs(BuildingCatalog.kCreditBonusPerLevel - 10d) < 0.0001d, "credit bonus is 10% per level");
        Assert(BuildingCatalog.kMaxLotArea < 26860, "the lot cap excludes the 26860-cell excavator");

        // 冻结：绝不用 Locked 遮蔽建造菜单（Exclude<Locked> 只看存在性，加了就永久看不见）。
        Assert(!BuildingCatalog.kUseLockedComponent, "the Locked component must never be used");
        Assert(!BuildingRules.ShouldStripLocked(false), "a prefab without Locked is left alone");
        Assert(BuildingRules.ShouldStripLocked(true), "a prefab carrying Locked gets it removed");
        Assert(BuildingCatalog.kPrimaryMenuGroup == "LargeParks", "the menu group is frozen");
        Assert(BuildingCatalog.kPrimaryMenuGroupZh == "大型公园和广场", "the Chinese group name is frozen");

        // 模板自带 Locked **必须允许**（大量公园/广场本身 IsUnlockable）；
        // 由 StripLocked 在克隆之后摘掉，而不是在选型阶段拒掉 —— 否则会"一个模板都选不出来"。
        BuildingCandidate lockedTemplate = Make("EU_Park01", 6, 6, 40f);
        lockedTemplate.HasLocked = true;
        string lockedReason;
        Assert(BuildingRules.IsUsable(lockedTemplate, out lockedReason),
            "a locked template IS selectable (StripLocked cleans it after cloning): " + lockedReason);
        Assert(BuildingRules.ShouldStripLocked(lockedTemplate.HasLocked), "StripLocked then removes it");
    }

    private static void TestLevelTable()
    {
        LevelEffect[] levels = BuildingCatalog.Levels();
        Assert(levels.Length == 6, "there are 6 levels (0..5)");

        for (int level = 0; level <= BuildingCatalog.kMaxLevel; level++)
        {
            LevelEffect effect = levels[level];
            Assert(effect != null, "level " + level + " exists");
            Assert(effect.Level == level, "level " + level + " reports its own index");
            Assert(!string.IsNullOrEmpty(effect.NameZh), "level " + level + " has a Chinese name");
            Assert(!string.IsNullOrEmpty(effect.NameEn), "level " + level + " has an English name");
            Assert(Math.Abs(effect.FeeDiscountPercent - 3d * level) < 0.0001d,
                "level " + level + " fee discount is 3*level");
            Assert(Math.Abs(effect.CreditBonusPercent - 10d * level) < 0.0001d,
                "level " + level + " credit bonus is 10*level");
        }

        Assert(Math.Abs(levels[0].FeeDiscountPercent) < 0.0001d, "level 0 gives no fee discount");
        Assert(Math.Abs(levels[0].CreditBonusPercent) < 0.0001d, "level 0 gives no credit bonus");
        Assert(Math.Abs(levels[5].FeeDiscountPercent - 15d) < 0.0001d, "level 5 discount is 15%");
        Assert(Math.Abs(levels[5].CreditBonusPercent - 50d) < 0.0001d, "level 5 bonus is 50%");

        Assert(BuildingCatalog.EffectFor(-3).Level == 0, "EffectFor clamps negative levels to 0");
        Assert(BuildingCatalog.EffectFor(99).Level == 5, "EffectFor clamps oversize levels to 5");
    }

    private static void TestLevelFor()
    {
        Assert(BuildingRules.LevelFor(0) == 0, "exchange level 0 maps to 0");
        Assert(BuildingRules.LevelFor(-5) == 0, "a negative exchange level maps to 0");
        Assert(BuildingRules.LevelFor(1) == 1, "exchange level 1 maps to 1");
        Assert(BuildingRules.LevelFor(4) == 4, "exchange level 4 maps to 4");
        Assert(BuildingRules.LevelFor(5) == 5, "exchange level 5 maps to 5");
        Assert(BuildingRules.LevelFor(9) == 5, "an exchange level above 5 is capped at 5");
    }

    private static void TestEffects()
    {
        Assert(Math.Abs(BuildingRules.FeeDiscountPercent(0)) < 0.0001d, "level 0 fee discount is 0");
        Assert(Math.Abs(BuildingRules.FeeDiscountPercent(5) - 15d) < 0.0001d, "level 5 fee discount is 15");
        Assert(Math.Abs(BuildingRules.CreditBonusPercent(0)) < 0.0001d, "level 0 credit bonus is 0");
        Assert(Math.Abs(BuildingRules.CreditBonusPercent(5) - 50d) < 0.0001d, "level 5 credit bonus is 50");

        Assert(Math.Abs(BuildingRules.EffectiveFeeDiscountPercent(5, false)) < 0.0001d,
            "the gate zeroes the fee discount");
        Assert(Math.Abs(BuildingRules.EffectiveCreditBonusPercent(5, false)) < 0.0001d,
            "the gate zeroes the credit bonus");
        Assert(Math.Abs(BuildingRules.EffectiveFeeDiscountPercent(5, true) - 15d) < 0.0001d,
            "the gate open keeps the fee discount");
        Assert(Math.Abs(BuildingRules.EffectiveCreditBonusPercent(5, true) - 50d) < 0.0001d,
            "the gate open keeps the credit bonus");

        Assert(Math.Abs(BuildingRules.FeeDiscountPercent(BuildingRules.LevelFor(0))) < 0.0001d,
            "no building means no fee discount");
    }

    private static void TestEffectMath()
    {
        Assert(Math.Abs(BuildingRules.FeeAfterDiscount(1d, 15d) - 0.85d) < 0.0001d,
            "a 15% discount on a 1% fee leaves 0.85%");
        Assert(Math.Abs(BuildingRules.FeeAfterDiscount(1d, 0d) - 1d) < 0.0001d,
            "a 0% discount leaves the fee untouched");
        Assert(Math.Abs(BuildingRules.FeeAfterDiscount(0d, 15d)) < 0.0001d,
            "a 0 base fee stays 0 (the discount has nothing to take)");
        Assert(Math.Abs(BuildingRules.FeeAfterDiscount(-3d, 10d)) < 0.0001d,
            "a negative base fee is floored to 0");
        Assert(Math.Abs(BuildingRules.FeeAfterDiscount(1d, 500d)) < 0.0001d,
            "an absurd discount is capped at 100%");

        Assert(Math.Abs(BuildingRules.CreditFactorAfterBonus(0.25d, 50d) - 0.375d) < 0.0001d,
            "a 50% bonus lifts 0.25 to 0.375");
        Assert(Math.Abs(BuildingRules.CreditFactorAfterBonus(0.25d, 0d) - 0.25d) < 0.0001d,
            "a 0% bonus leaves the factor untouched");
        Assert(Math.Abs(BuildingRules.CreditFactorAfterBonus(-1d, 50d)) < 0.0001d,
            "a negative base factor is floored to 0");
        Assert(Math.Abs(BuildingRules.CreditFactorAfterBonus(0.25d, 1000d) - 1.5d) < 0.0001d,
            "an absurd bonus is capped at 500%");
    }

    private static void TestAdoptBase()
    {
        Assert(Math.Abs(BuildingRules.AdoptBase(2d, 0d, 0d, false) - 2d) < 0.0001d,
            "without a baseline the current value is adopted");
        Assert(Math.Abs(BuildingRules.AdoptBase(1.7d, 1.7d, 2d, true) - 2d) < 0.0001d,
            "our own write does not become the new baseline");
        Assert(Math.Abs(BuildingRules.AdoptBase(3d, 1.7d, 2d, true) - 3d) < 0.0001d,
            "a player edit becomes the new baseline");

        Assert(BuildingRules.NearlyEqual(1d, 1.0000001d), "NearlyEqual tolerates float noise");
        Assert(!BuildingRules.NearlyEqual(1d, 1.01d), "NearlyEqual rejects a real difference");
    }

    private static void TestPlaceable()
    {
        // 玩家实测：区划建筑（growable）派生出来也进不了建造菜单 —— 必须整类排除。
        string reason;

        BuildingCandidate zoned = Make("EU_CommercialHigh01_L5_6x6", 6, 6, 48.4f);
        zoned.HasSpawnableBuilding = true;
        Assert(zoned.IsZoned(), "a spawnable building is zoned");
        Assert(!BuildingRules.IsUsable(zoned, out reason), "a zoned growable is NOT usable");
        Assert(reason.Contains("区划"), "the reason says it is a zoned growable");
        Assert(!BuildingRules.IsUsable(zoned, out reason), "the probe's old template is rejected as zoned");

        BuildingCandidate noPlaceable = Make("SomeMidBlock", 6, 6, 40f);
        noPlaceable.HasPlaceableObject = false;
        Assert(!BuildingRules.IsUsable(noPlaceable, out reason), "a non-placeable prefab is rejected");
        Assert(reason.Contains("PlaceableObjectData"), "the reason names the missing component");

        BuildingCandidate noGroup = Make("SomeMidBlock", 6, 6, 40f);
        noGroup.HasUIGroup = false;
        Assert(!BuildingRules.IsUsable(noGroup, out reason), "a prefab without a menu group is rejected");
        Assert(reason.Contains("分组"), "the reason names the missing menu group");

        // 公园/广场是可放置的通用建筑，应当被接受并被"首选"。
        BuildingCandidate park = Make("EU_Park01", 6, 6, 40f);
        Assert(BuildingRules.IsUsable(park, out reason), "a park is usable: " + reason);
        // 需求变更：公园/广场是"装饰类" ⇒ 不再是首选（改成重罚），但仍然**可用**（池不空）。
        Assert(BuildingCatalog.IsDiscouragedName("EU_Park01"), "a park is discouraged now");
        Assert(BuildingCatalog.IsDiscouragedName("Plaza01"), "a plaza is discouraged now");
        Assert(!BuildingCatalog.IsExcludedName("EU_Park01"), "a park is still not hard-excluded");

        // 服务属性只降权、不否决（公园也带 ServiceObjectData）。
        BuildingCandidate servicePark = Make("EU_Park01", 6, 6, 40f);
        servicePark.HasServiceObject = true;
        Assert(BuildingRules.IsUsable(servicePark, out reason), "a service-flagged park is still usable");
        Assert(BuildingRules.Score(park) > BuildingRules.Score(servicePark),
            "the service flag only lowers the score");

        // 真正的服务机构仍由名字排除名单挡住。
        Assert(BuildingCatalog.IsExcludedName("EU_FireStation01"), "a fire station is excluded by name");
        Assert(!BuildingRules.IsUsable(Make("EU_Police01", 6, 6, 40f), out reason),
            "a police station stays rejected even though it is placeable");

        Assert(!string.IsNullOrEmpty(BuildingRules.DescribeCandidate(zoned)), "the description renders");
        Assert(BuildingRules.DescribeCandidate(zoned).Contains("zoned"), "the description marks zoned prefabs");
    }

    private static void TestTemplateBand()
    {
        Assert(BuildingRules.IsLotInRange(6, 6), "6x6 is inside the band");
        Assert(BuildingRules.IsLotInRange(5, 4), "5x4 is inside the band");
        Assert(!BuildingRules.IsLotInRange(2, 2), "2x2 is too small");
        Assert(!BuildingRules.IsLotInRange(300, 90), "300x90 is far too big");
        Assert(BuildingRules.CountsHeight(48.4f), "48.4 m is a usable height");
        Assert(!BuildingRules.CountsHeight(0f), "0 m is not usable");
        Assert(!BuildingRules.CountsHeight(99999f), "99999 m is not usable");
        Assert(BuildingRules.IsHeightPreferred(48.4f), "48.4 m is in the preferred band");
        Assert(!BuildingRules.IsHeightPreferred(5f), "5 m is outside the band");
        Assert(!BuildingRules.IsHeightPreferred(300f), "300 m is outside the band");

        string reason;
        Assert(BuildingRules.IsUsable(Make("EU_CommercialHigh01_L5_6x6", 6, 6, 48.4f), out reason),
            "the real template from the probe run is usable: " + reason);
        Assert(BuildingRules.IsUsable(Make("NA_CommercialHigh02_L4_5x5", 5, 5, 40f), out reason),
            "the NA variant is usable too");
    }

    private static void TestTemplateNames()
    {
        // Round-1 lesson: real prefab names carry a region prefix and no "Office" prefix.
        Assert(BuildingCatalog.IsPreferredName("EU_CommercialHigh01_L5_6x6"), "EU_CommercialHigh is preferred");
        Assert(BuildingCatalog.IsPreferredName("NA_CommercialHigh02_L4_5x5"), "NA_CommercialHigh is preferred");
        Assert(BuildingCatalog.IsPreferredName("OfficeTower01"), "Office is still preferred");
        Assert(!BuildingCatalog.IsPreferredName("EU_ResidentialHigh01_L5_6x6"), "residential is not preferred");

        // 机构类名字现在走"加分偏好"，可用性交由 signature/unique 硬判定；
        // 真正带独特功能的服务设施仍然被名字挡掉。
        Assert(BuildingCatalog.IsPreferredName("ServiceBuildingCentralBank"), "central bank counts as institution-like");
        Assert(BuildingCatalog.IsPreferredName("CityHall01"), "city hall counts as institution-like");
        Assert(!BuildingCatalog.IsExcludedName("CityHall01"), "city hall is no longer name-excluded");
        Assert(BuildingCatalog.IsExcludedName("FireStation01"), "a fire station is still name-excluded");
        Assert(BuildingCatalog.IsExcludedName("BucketWheelExcavator"), "excavator excluded");
        Assert(BuildingCatalog.IsExcludedName("EU_Farm01"), "farm excluded");
        Assert(BuildingCatalog.IsExcludedName("AirportTerminal"), "airport excluded");
        Assert(BuildingCatalog.IsExcludedName("EU_ResidentialHigh01_L5_6x6"), "residential excluded");
        Assert(BuildingCatalog.IsExcludedName(""), "empty name excluded");
        Assert(BuildingCatalog.IsExcludedName(null), "null name excluded");
        Assert(!BuildingCatalog.IsExcludedName("EU_CommercialHigh01_L5_6x6"), "the template is not excluded");

        Assert(BuildingRules.ParseTrailingLevel("EU_CommercialHigh01_L5_6x6") == 5, "L5 parses with a region prefix");
        Assert(BuildingRules.ParseTrailingLevel("NoLevel") == 0, "no level yields 0");
    }

    private static void TestTemplateScore()
    {
        BuildingCandidate ideal = Make("EU_CommercialHigh01_L5_6x8", 6, 8, 48f); // 48 cells = ideal
        BuildingCandidate smaller = Make("EU_CommercialHigh01_L5_6x4", 6, 4, 48f); // 24 cells
        BuildingCandidate huge = Make("EU_CommercialHigh01_L5_10x9", 10, 9, 48f); // 90 cells, near the cap

        Assert(BuildingRules.Score(ideal) > BuildingRules.Score(smaller), "the ideal area beats a small lot");
        Assert(BuildingRules.Score(ideal) > BuildingRules.Score(huge), "the ideal area beats a near-cap lot");
        Assert(BuildingRules.Score(null) == int.MinValue, "a null candidate scores int.MinValue");

        BuildingCandidate inBand = Make("EU_CommercialHigh01_L5_6x8", 6, 8, 60f);
        Assert(BuildingRules.Score(inBand) == BuildingRules.Score(ideal), "heights inside the band score equally");

        BuildingCandidate outOfBand = Make("EU_CommercialHigh01_L5_6x8", 6, 8, 200f);
        Assert(BuildingRules.Score(outOfBand) < BuildingRules.Score(ideal), "a 200 m model loses the band bonus");

        string reason;
        Assert(!BuildingRules.IsUsable(Make("BucketWheelExcavator", 300, 90, 40f), out reason),
            "the excavator can never be the template");
    }

    private static void TestTemplatePick()
    {
        List<BuildingCandidate> list = new List<BuildingCandidate>();
        list.Add(Make("EU_ResidentialHigh01_L5_6x6", 6, 6, 40f));
        list.Add(Make("EU_IndustrialHigh01_L5_6x6", 6, 6, 40f));
        list.Add(Make("EU_CommercialHigh01_L4_5x5", 5, 5, 40f));
        list.Add(Make("EU_CommercialHigh01_L5_6x6", 6, 6, 48.4f));

        int best = BuildingRules.PickBest(list);
        Assert(best == 3, "the best commercial building wins, got " + best);
        Assert(BuildingRules.PickBest(list) == best, "picking is deterministic");

        List<BuildingCandidate> noPreferred = new List<BuildingCandidate>();
        noPreferred.Add(Make("SomeMidSizedBlock", 6, 6, 40f));
        Assert(BuildingRules.PickBest(noPreferred) == 0, "the fallback accepts a usable non-preferred name");

        Assert(BuildingRules.PickBest(null) == -1, "a null list picks nothing");
        Assert(BuildingRules.PickBest(new List<BuildingCandidate>()) == -1, "an empty list picks nothing");

        List<BuildingCandidate> allBad = new List<BuildingCandidate>();
        allBad.Add(Make("EU_ResidentialHigh01_L5_2x2", 2, 2, 10f));
        Assert(BuildingRules.PickBest(allBad) == -1, "a list of rejected candidates picks nothing");

        Assert(!string.IsNullOrEmpty(BuildingRules.DescribeCandidate(list[3])), "DescribeCandidate renders a line");
        Assert(BuildingRules.DescribeCandidate(null) == "(null)", "a null candidate describes as (null)");
    }

    private static EntityRef Ref(int index, int sequence)
    {
        EntityRef reference = new EntityRef();
        reference.Index = index;
        reference.Version = 1;
        reference.Sequence = sequence;
        return reference;
    }

    private static void TestTemplateOverride()
    {
        List<BuildingCandidate> list = new List<BuildingCandidate>();
        list.Add(Make("EU_CommercialHigh01_L5_6x6", 6, 6, 48.4f));
        list.Add(Make("EU_Park01", 6, 6, 40f));
        list.Add(Make("ZoneOnlyTower", 6, 6, 40f));
        list[2].HasSpawnableBuilding = true; // 区划建筑：不可用

        // 1) 覆盖名存在且可用 => 就用它，来源 = 覆盖
        BuildingRules.TemplateChoice chosen = BuildingRules.Choose(list, "EU_Park01");
        Assert(chosen.Index == 1, "the override name wins, got " + chosen.Index);
        Assert(chosen.Name == "EU_Park01", "the override name is reported back");
        Assert(chosen.FromOverride, "the choice is marked as coming from the override");
        Assert(!chosen.OverrideMissed, "no miss is reported when the override works");

        // 2) 覆盖名大小写不同也认（防止玩家手抄大小写出错）
        BuildingRules.TemplateChoice lower = BuildingRules.Choose(list, "eu_park01");
        Assert(lower.Index == 1, "the override match is case-insensitive");
        Assert(lower.FromOverride, "the case-insensitive match still counts as an override");

        // 3) 覆盖名根本不存在 => 回退打分 + 标记 miss
        BuildingRules.TemplateChoice missing = BuildingRules.Choose(list, "NoSuchBuilding99");
        Assert(missing.Index >= 0, "a missing override still yields a scored fallback");
        Assert(!missing.FromOverride, "the fallback is not marked as an override");
        Assert(missing.OverrideMissed, "a missing override is reported as a miss");
        Assert(missing.OverrideMissedReason.Contains("找不到"), "the miss reason says it was not found");

        // 4) 覆盖名存在但不可用（区划建筑）=> 回退打分 + 标记 miss
        BuildingRules.TemplateChoice unusable = BuildingRules.Choose(list, "ZoneOnlyTower");
        Assert(unusable.Index != 2, "an unusable override is never selected");
        Assert(unusable.OverrideMissed, "an unusable override is reported as a miss");
        Assert(unusable.OverrideMissedReason.Contains("不可用"), "the miss reason says it is unusable");

        // 5) 空覆盖名 / 空白覆盖名 => 正常打分，不算 miss
        BuildingRules.TemplateChoice auto1 = BuildingRules.Choose(list, null);
        Assert(!auto1.FromOverride && !auto1.OverrideMissed, "a null override scores normally");
        BuildingRules.TemplateChoice auto2 = BuildingRules.Choose(list, "   ");
        Assert(!auto2.FromOverride && !auto2.OverrideMissed, "a blank override scores normally");
        // Same lot, same band: the name carries an _L5 level token -> level bonus tips it (index 0).
        Assert(BuildingRules.Choose(list, "").Index == 0, "scoring prefers the higher-level candidate on a tie of size");
        Assert(BuildingRules.Choose(list, "").Name == "EU_CommercialHigh01_L5_6x6", "the scored name is reported");

        // 6) 边界：空列表 + 覆盖名
        BuildingRules.TemplateChoice empty = BuildingRules.Choose(new List<BuildingCandidate>(), "EU_Park01");
        Assert(empty.Index == -1, "an empty list yields no choice even with an override");
        Assert(empty.OverrideMissed, "the override is reported as a miss on an empty list");
        Assert(BuildingRules.Choose(null, "EU_Park01").Index == -1, "a null list yields no choice");
    }

    private static void TestInstitutionScore()
    {
        // 玩家要求：像"金融交易中心"的建筑优先，装饰性小公园要远低于它们。
        Assert(BuildingCatalog.IsPreferredName("EU_CityHall01"), "a city hall is institution-like");
        Assert(BuildingCatalog.IsPreferredName("EU_Museum01"), "a museum is institution-like");
        Assert(BuildingCatalog.IsPreferredName("EU_CommercialHigh01_L5_6x6"), "a high-rise commerce block counts too");

        Assert(BuildingCatalog.IsDiscouragedName("ChirperPark03"), "ChirperPark is decoration");
        Assert(BuildingCatalog.IsDiscouragedName("EU_Plaza01"), "a plaza is decoration");
        Assert(BuildingCatalog.IsDiscouragedName("Bench01"), "a bench is decoration");
        Assert(!BuildingCatalog.IsDiscouragedName("EU_CityHall01"), "a city hall is NOT decoration");

        // 同占地、同高度：机构类必须比装饰类高得多。
        BuildingCandidate hall = Make("EU_CityHall01", 6, 6, 40f);
        BuildingCandidate park = Make("ChirperPark03", 6, 6, 40f);
        Assert(BuildingRules.Score(hall) - BuildingRules.Score(park) > 3000,
            "an institution beats decoration by a wide margin");

        // 5 m 装饰公园 vs 40 m 机构楼：>3000 分差。
        BuildingCandidate tinyPark = Make("ChirperPark03", 6, 8, 5f);
        BuildingCandidate bigHall = Make("EU_CityHall01", 6, 8, 40f);
        Assert(BuildingRules.Score(bigHall) - BuildingRules.Score(tinyPark) > 3000,
            "a 5 m decoration park loses to a 40 m institution by more than 3000");
        Assert(BuildingRules.Score(bigHall) > BuildingRules.Score(tinyPark),
            "and it loses in plain terms too");

        // ≥35 m 与 ≥6x6 加分：同一机构名，高而大的更强。
        BuildingCandidate shortHall = Make("EU_CityHall01", 6, 6, 25f);
        BuildingCandidate tallHall = Make("EU_CityHall01", 6, 6, 50f);
        Assert(BuildingRules.Score(tallHall) > BuildingRules.Score(shortHall),
            "a taller institution scores higher once above 35 m");

        BuildingCandidate smallLot = Make("EU_CityHall01", 5, 4, 40f);
        BuildingCandidate bigLot = Make("EU_CityHall01", 6, 6, 40f);
        Assert(BuildingRules.Score(bigLot) > BuildingRules.Score(smallLot),
            "a 6x6 lot beats a 5x4 lot for the same institution");

        // **候选池绝不能被清空**：装饰类仍然可用（只是分低）。
        string parkReason;
        Assert(BuildingRules.IsUsable(park, out parkReason),
            "a decoration park stays usable so the pool never empties: " + parkReason);
        List<BuildingCandidate> onlyParks = new List<BuildingCandidate>();
        onlyParks.Add(park);
        onlyParks.Add(Make("ChirperPark04", 6, 6, 4f));
        Assert(BuildingRules.PickBest(onlyParks) >= 0, "even an all-decoration pool still yields a template");
    }

    private static void TestSportsPenalty()
    {
        // 实测选中过 BasketballCourt04 与摩天轮 ⇒ 体育/球场类必须重罚。
        Assert(BuildingCatalog.IsDiscouragedName("BasketballCourt04"), "a basketball court is discouraged");
        Assert(BuildingCatalog.IsDiscouragedName("TennisCourt02"), "a tennis court is discouraged");
        Assert(BuildingCatalog.IsDiscouragedName("FootballField01"), "a football field is discouraged");
        Assert(BuildingCatalog.IsDiscouragedName("Stadium01"), "a stadium is discouraged");
        Assert(BuildingCatalog.IsDiscouragedName("SportsArena"), "a sports arena is discouraged");

        // 机构类仍然加分，且必须压过球场。
        BuildingCandidate court = Make("BasketballCourt04", 6, 6, 40f);
        BuildingCandidate hall = Make("EU_CommercialHigh02_L4_6x6", 6, 6, 45f);
        Assert(BuildingRules.Score(hall) - BuildingRules.Score(court) > 3000,
            "an institution beats a basketball court by more than 3000");

        // 球场仍然可用（池不空），只是永远排在后面。
        string reason;
        Assert(BuildingRules.IsUsable(court, out reason), "a court stays usable so the pool never empties");
        List<BuildingCandidate> pool = new List<BuildingCandidate>();
        pool.Add(court);
        Assert(BuildingRules.PickBest(pool) == 0, "even an all-court pool still yields a template");

        // 选中理由必须能说清"为什么是它"。
        string explanation = BuildingRules.ExplainChoice(hall, false);
        Assert(explanation.Contains("自动打分"), "the reason says it was auto-scored");
        Assert(explanation.Contains("+800") || explanation.Contains("机构词"), "the reason lists the institution bonus");
        Assert(explanation.Contains("总分="), "the reason reports the final score");
        Assert(BuildingRules.ExplainChoice(court, false).Contains("-5000"),
            "the reason exposes the decoration/sports penalty");
        Assert(BuildingRules.ExplainChoice(hall, true).Contains("覆盖名命中"),
            "the reason says when the override decided it");
        Assert(BuildingRules.ExplainChoice(null, false) == "(none)", "a null choice explains as (none)");
    }

    private static void TestMenuGroup()
    {
        // 克隆体的 UIObjectData.m_Group 可能是 Null（实测 ChirperPark03）⇒ 菜单没有槽位 ⇒ 永远找不到。
        // 规则：模板自带就用模板的；模板没有就用兜底分组 LargeParks。
        Assert(!BuildingRules.ShouldUseFallbackMenuGroup(false), "a template group is preferred when present");
        Assert(BuildingRules.ShouldUseFallbackMenuGroup(true), "a missing template group falls back");
        Assert(BuildingCatalog.kPrimaryMenuGroup == "LargeParks", "the fallback group is LargeParks");

        // 太矮的模板必须被**强降权**（不是排除，避免候选池空掉）。
        BuildingCandidate tinyPark = Make("EU_Park01", 6, 8, 5f);
        BuildingCandidate realBuilding = Make("EU_Park01", 6, 8, 40f);
        Assert(tinyPark.Height < BuildingCatalog.kMinCredibleHeight, "a 5 m model is below the credible height");
        Assert(BuildingRules.Score(tinyPark) < BuildingRules.Score(realBuilding) - 1000,
            "a 5 m decoration park scores far below a real building of the same lot");
        string tinyReason;
        Assert(BuildingRules.IsUsable(tinyPark, out tinyReason),
            "a short template stays usable so the candidate pool never empties: " + tinyReason);
        Assert(BuildingCatalog.kMinCredibleHeight == 20f, "the credibility floor is frozen at 20 m");

        // 高度未知（0）不能被当成"太矮"而重罚。
        BuildingCandidate unknownHeight = Make("EU_Park01", 6, 8, 0f);
        Assert(BuildingRules.Score(unknownHeight) > BuildingRules.Score(tinyPark),
            "an unknown height is not penalised like a 5 m model");
    }

    private static void TestRetryPolicy()
    {
        // 日志刷屏的根治：同一原因只告警一次 + 指数退避封顶 30 秒。
        TemplateRetryPolicy policy = new TemplateRetryPolicy();
        Assert(policy.Attempts == 0, "a fresh policy has no attempts");

        const string reason = "找不到可用模板";
        Assert(policy.ShouldWarn(reason), "the first failure warns");
        Assert(!policy.ShouldWarn(reason), "the SAME reason never warns twice");
        Assert(!policy.ShouldWarn(reason), "still no second warn on the third call");
        Assert(policy.ShouldWarn("另一个原因"), "a DIFFERENT reason warns once more");
        Assert(!policy.ShouldWarn("另一个原因"), "the new reason also only warns once");

        Assert(policy.RecordFailure() == TemplateRetryPolicy.kBaseRetryFrames, "the first retry is 5s");
        Assert(policy.Attempts == 1, "the failure is counted");
        int second = policy.RecordFailure();
        Assert(second == TemplateRetryPolicy.kBaseRetryFrames * 2, "the second retry doubles to 10s");
        int previous = second;
        for (int i = 0; i < 8; i++)
        {
            int next = policy.RecordFailure();
            Assert(next <= TemplateRetryPolicy.kMaxRetryFrames, "the retry never exceeds the 30s cap");
            Assert(next >= previous, "the retry never shrinks");
            previous = next;
        }

        Assert(previous == TemplateRetryPolicy.kMaxRetryFrames, "it settles at the 30s cap");
        Assert(TemplateRetryPolicy.kMaxRetryFrames == 1800, "the cap is 30 seconds at 60fps");
        Assert(policy.NextFrame(1000) == 1000 + TemplateRetryPolicy.kMaxRetryFrames,
            "NextFrame returns the absolute frame");

        policy.Reset();
        Assert(policy.Attempts == 0, "Reset clears the attempts");
        Assert(policy.ShouldWarn(reason), "Reset lets the same reason warn again");
    }

    private static void TestPresence()
    {
        PresenceDecision empty = BuildingRules.Decide(null);
        Assert(empty.Count == 0, "no buildings means count 0");
        Assert(!empty.HasAny, "no buildings means HasAny is false");
        Assert(!empty.Keep.IsValid(), "no buildings means nothing is kept");
        Assert(empty.Remove.Count == 0, "no buildings means nothing is removed");

        PresenceDecision one = BuildingRules.Decide(new List<EntityRef> { Ref(10, 10) });
        Assert(one.Count == 1, "one building is counted");
        Assert(one.HasAny, "one building sets HasAny");
        Assert(one.Keep.Index == 10, "the only building is kept");
        Assert(one.Remove.Count == 0, "nothing is removed");

        List<EntityRef> three = new List<EntityRef> { Ref(10, 10), Ref(20, 20), Ref(30, 30) };
        PresenceDecision decision = BuildingRules.Decide(three);
        Assert(decision.Count == 3, "three buildings are counted");
        Assert(decision.Keep.Index == 10, "the OLDEST building is kept");
        Assert(decision.Remove.Count == 2, "the two newer buildings are removed");
        Assert(decision.Remove[0].Index == 20 && decision.Remove[1].Index == 30,
            "the removals keep their order");

        PresenceDecision nullList = BuildingRules.Decide(new List<EntityRef>());
        Assert(nullList.Count == 0, "an empty list means count 0");
    }

    private static void TestMenuLock()
    {
        Assert(!BuildingRules.ShouldLockMenu(0), "the menu stays open with no building");
        Assert(BuildingRules.ShouldLockMenu(1), "the menu is locked once one exists");
        Assert(BuildingRules.ShouldLockMenu(3), "the menu stays locked with several");
    }

    private static void TestStoreDefaults()
    {
        BuildingStore.Reset("Test City");
        BuildingSnapshot snapshot = BuildingStore.BuildSnapshot();
        Assert(snapshot != null, "a snapshot is produced");
        Assert(snapshot.cityName == "Test City", "the city name is carried");
        Assert(snapshot.prefabName == BuildingCatalog.kPrefabName, "the snapshot names the frozen prefab");
        Assert(!snapshot.hasBuilding, "a fresh city has no building");
        Assert(snapshot.buildingCount == 0, "a fresh city has count 0");
        Assert(snapshot.buildingLevel == 0, "a fresh city is level 0");
        Assert(Math.Abs(snapshot.feeDiscountPercent) < 0.0001d, "a fresh city has no fee discount");
        Assert(Math.Abs(snapshot.creditBonusPercent) < 0.0001d, "a fresh city has no credit bonus");
        Assert(!snapshot.hasBuilding, "no building means no 'provided by' line is needed");
        Assert(!snapshot.prefabReady, "the prefab starts unregistered");
    }

    private static void TestStoreLevels()
    {
        BuildingStore.Reset("Level City");

        BuildingStore.SetPrefabInfo(true, "EU_CommercialHigh01_L5_6x6", "6x6 (36 格²)", 48.4d);
        BuildingStore.SetRuntime(1, 4, true, true, 1d, 0.25d);
        BuildingSnapshot level4 = BuildingStore.BuildSnapshot();
        Assert(level4.prefabReady, "the prefab is reported ready");
        Assert(level4.hasBuilding, "the building is reported");
        Assert(level4.buildingLevel == 4, "exchange level 4 gives building level 4");
        Assert(Math.Abs(level4.feeDiscountPercent - 12d) < 0.0001d, "level 4 fee discount is 12%");
        Assert(Math.Abs(level4.creditBonusPercent - 40d) < 0.0001d, "level 4 credit bonus is 40%");
        Assert(level4.levelSourceText.Contains("Lv.4"), "the panel line names the level");
        Assert(level4.levelSourceText.Contains("12"), "the panel line carries the discount");
        Assert(level4.levelSourceText.Contains("40"), "the panel line carries the bonus");
        Assert(level4.menuLocked, "the menu lock state is exposed");

        BuildingStore.SetRuntime(0, 4, false, true, 1d, 0.25d);
        BuildingSnapshot noBuilding = BuildingStore.BuildSnapshot();
        Assert(noBuilding.buildingLevel == 0, "no building forces level 0");
        Assert(Math.Abs(noBuilding.feeDiscountPercent) < 0.0001d, "no building means no discount");
        Assert(Math.Abs(noBuilding.creditBonusPercent) < 0.0001d, "no building means no bonus");
        Assert(noBuilding.effectNoteZh.Length > 0, "the snapshot explains why the effects are 0");

        BuildingStore.SetRuntime(1, 0, true, true, 1d, 0.25d);
        Assert(BuildingStore.BuildSnapshot().buildingLevel == 0,
            "exchange level 0 keeps the building level at 0");

        BuildingStore.SetRuntime(1, 3, true, false, 0d, 0d);
        BuildingSnapshot noBridge = BuildingStore.BuildSnapshot();
        Assert(!noBridge.bridgeReady, "the bridge state is exposed");
        Assert(noBridge.effectNoteZh.Length > 0, "a missing bridge is explained");
    }

    private static void TestStoreBaselines()
    {
        BuildingStore.Reset("Baseline City");

        bool hasFeeBase;
        double feeBase;
        double feeApplied;
        bool hasCreditBase;
        double creditBase;
        double creditApplied;
        BuildingStore.ReadBaselines(out hasFeeBase, out feeBase, out feeApplied,
            out hasCreditBase, out creditBase, out creditApplied);
        Assert(!hasFeeBase, "a fresh store has no fee baseline");
        Assert(!hasCreditBase, "a fresh store has no credit baseline");

        BuildingStore.RecordAppliedFees(2d, 1.7d);
        BuildingStore.RecordAppliedCredit(0.25d, 0.375d);
        BuildingStore.ReadBaselines(out hasFeeBase, out feeBase, out feeApplied,
            out hasCreditBase, out creditBase, out creditApplied);
        Assert(hasFeeBase, "the fee baseline is recorded");
        Assert(Math.Abs(feeBase - 2d) < 0.0001d, "the fee baseline keeps the original");
        Assert(Math.Abs(feeApplied - 1.7d) < 0.0001d, "the applied fee is recorded");
        Assert(hasCreditBase, "the credit baseline is recorded");
        Assert(Math.Abs(creditBase - 0.25d) < 0.0001d, "the credit baseline keeps the original");
        Assert(Math.Abs(creditApplied - 0.375d) < 0.0001d, "the applied credit factor is recorded");

        BuildingState exported = BuildingStore.ExportState();
        BuildingStore.Reset("Other City");
        BuildingStore.ImportState(exported);
        BuildingStore.ReadBaselines(out hasFeeBase, out feeBase, out feeApplied,
            out hasCreditBase, out creditBase, out creditApplied);
        Assert(hasFeeBase && Math.Abs(feeBase - 2d) < 0.0001d, "the fee baseline survives a round-trip");
        Assert(hasCreditBase && Math.Abs(creditBase - 0.25d) < 0.0001d,
            "the credit baseline survives a round-trip");

        exported.FeeBase = 99d;
        BuildingStore.ReadBaselines(out hasFeeBase, out feeBase, out feeApplied,
            out hasCreditBase, out creditBase, out creditApplied);
        Assert(Math.Abs(feeBase - 2d) < 0.0001d, "ExportState returns a copy");

        BuildingStore.ImportState(null);
        Assert(BuildingStore.BuildSnapshot() != null, "importing null leaves a usable snapshot");
    }

    private static void TestStoreRescan()
    {
        BuildingStore.Reset("Rescan City");
        Assert(!BuildingStore.ConsumeRescan(), "no rescan is pending initially");

        BuildingStore.RequestRescan();
        Assert(BuildingStore.ConsumeRescan(), "the rescan request fires once");
        Assert(!BuildingStore.ConsumeRescan(), "the rescan request does not fire twice");

        int before = BuildingStore.Revision;
        BuildingStore.RequestRescan();
        Assert(BuildingStore.Revision > before, "a rescan request bumps the revision");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }

        s_Assertions += 1;
    }
}
