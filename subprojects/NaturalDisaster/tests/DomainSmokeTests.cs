using NaturalDisaster.Domain;
using System;
using System.Collections.Generic;

/// <summary>
/// Domain-layer smoke tests for the NaturalDisaster sub-project.
///
/// These compile the files under src\Domain ONLY - no Unity, no game assemblies -
/// so every scheduling / severity / market-degradation rule can be verified in a
/// second without launching the game. Run via tests\run-domain-tests.cmd.
///
/// The listed assertions are append-only: existing cases are never removed, so a
/// regression in a rule that used to hold is always visible.
/// </summary>
public static class DomainSmokeTests
{
    private static int s_Assertions;

    public static int Main()
    {
        // The Chinese Windows console codepage cannot render localized .NET
        // exception messages, which makes failures unreadable. Force UTF-8.
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch
        {
            // Redirected streams may refuse the encoding change; ignore.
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
        Step("Clamp", TestClamp);
        Step("Catalog", TestCatalog);
        Step("IndustryLabels", TestIndustryLabels);
        Step("SeverityScale", TestSeverityScale);
        Step("RadiusAndTargets", TestRadiusAndTargets);
        Step("MagnitudeAndDuration", TestMagnitudeAndDuration);
        Step("DestructionGate", TestDestructionGate);
        Step("Random", TestRandom);
        Step("CatalogMirror", TestCatalogMirror);
        Step("SectorDimension", TestSectorDimension);
        Step("ShockPlannerCustom", TestShockPlannerCustom);
        Step("ShockPlannerCatalogDegrade", TestShockPlannerCatalogDegrade);
        Step("ManualGate", TestManualGate);
        Step("RandomGate", TestRandomGate);
        Step("DailyRandomRoll", TestDailyRandomRoll);
        Step("RollAndPick", TestRollAndPick);
        Step("TriggerAccounting", TestTriggerAccounting);
        Step("Cooldown", TestCooldown);
        Step("StoreRoundTrip", TestStoreRoundTrip);
        Step("RecordRing", TestRecordRing);
        Step("PendingQueue", TestPendingQueue);
        Step("ObservationBackfill", TestObservationBackfill);
        Step("BridgeSnapshot", TestBridgeSnapshot);
        Step("MapSettingGate", TestMapSettingGate);
        Step("AvailabilitySnapshot", TestAvailabilitySnapshot);
        Step("ViewBuilder", TestViewBuilder);
    }

    /// <summary>Runs one test case, printing its name first so a failure is easy to locate.</summary>
    private static void Step(string name, Action body)
    {
        Console.WriteLine("  ... " + name);
        body();
    }

    // =====================================================================
    // 基础数值
    // =====================================================================

    private static void TestClamp()
    {
        Assert(Math.Abs(DisasterRules.Clamp(5d, 0d, 10d) - 5d) < 0.0001d, "Clamp keeps in-range values");
        Assert(Math.Abs(DisasterRules.Clamp(-3d, 0d, 10d) - 0d) < 0.0001d, "Clamp floors below-range values");
        Assert(Math.Abs(DisasterRules.Clamp(99d, 0d, 10d) - 10d) < 0.0001d, "Clamp caps above-range values");
        Assert(Math.Abs(DisasterRules.Clamp(5d, 10d, 0d) - 5d) < 0.0001d, "Clamp swaps inverted bounds");
        Assert(Math.Abs(DisasterRules.Clamp(double.NaN, 2d, 4d) - 2d) < 0.0001d, "Clamp maps NaN to the lower bound");
        Assert(DisasterRules.ClampInt(7, 0, 5) == 5, "ClampInt caps");
        Assert(DisasterRules.ClampInt(-7, 0, 5) == 0, "ClampInt floors");
        Assert(DisasterRules.ClampInt(3, 5, 0) == 3, "ClampInt swaps inverted bounds");
    }

    // =====================================================================
    // 灾害目录
    // =====================================================================

    private static void TestCatalog()
    {
        DisasterDefinition[] all = DisasterCatalog.All();
        Assert(all.Length == 10, "Catalog must contain exactly 10 disasters");

        // Ids must be unique - records and saves reference them.
        Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.Ordinal);
        int simulated = 0;
        int real = 0;
        for (int i = 0; i < all.Length; i++)
        {
            DisasterDefinition definition = all[i];
            Assert(definition != null, "Catalog entry " + i + " must not be null");
            Assert(!string.IsNullOrEmpty(definition.Id), "Catalog id must not be empty");
            Assert(!seen.ContainsKey(definition.Id), "Catalog id must be unique: " + definition.Id);
            seen[definition.Id] = 1;

            Assert(!string.IsNullOrEmpty(definition.NameZh), "Chinese name required: " + definition.Id);
            Assert(!string.IsNullOrEmpty(definition.NameEn), "English name required: " + definition.Id);
            Assert(definition.Industries != null && definition.Industries.Length > 0,
                "Every disaster must declare affected industries: " + definition.Id);
            Assert(definition.BaseTargets >= 1, "Base targets must be at least 1: " + definition.Id);

            if (definition.Simulated)
            {
                simulated += 1;
                Assert(string.IsNullOrEmpty(definition.PrefabKeywords),
                    "A simulated disaster must not claim prefab keywords: " + definition.Id);
            }
            else
            {
                real += 1;
                Assert(!string.IsNullOrEmpty(definition.PrefabKeywords),
                    "A real disaster must declare prefab keywords: " + definition.Id);
            }

            bool familyOk = definition.Family == DisasterFamily.Weather
                || definition.Family == DisasterFamily.Fire
                || definition.Family == DisasterFamily.Water
                || definition.Family == DisasterFamily.Ground;
            Assert(familyOk, "Unknown family: " + definition.Family);
        }

        // The split is the whole point of the design: 7 real + 3 simulated.
        Assert(real == 7, "There must be exactly 7 real disasters, found " + real);
        Assert(simulated == 3, "There must be exactly 3 simulated disasters, found " + simulated);

        Assert(DisasterCatalog.Find(DisasterCatalog.Tornado) != null, "Find must resolve tornado");
        Assert(DisasterCatalog.Find("nope") == null, "Find must return null for an unknown id");
        Assert(DisasterCatalog.Find(null) == null, "Find must tolerate a null id");
        Assert(DisasterCatalog.Find(string.Empty) == null, "Find must tolerate an empty id");

        Assert(DisasterCatalog.ForFamily(DisasterFamily.Weather).Count == 3, "3 weather disasters expected");
        Assert(DisasterCatalog.ForFamily(DisasterFamily.Fire).Count == 2, "2 fire disasters expected");
        Assert(DisasterCatalog.ForFamily(DisasterFamily.Water).Count == 2, "2 water disasters expected");
        Assert(DisasterCatalog.ForFamily(DisasterFamily.Ground).Count == 3, "3 ground (simulated) disasters expected");

        // Simulated disasters are always triggerable (they need no prefab).
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].Simulated)
            {
                Assert(DisasterCatalog.Find(all[i].Id).Simulated, "Simulated flag must survive Find for " + all[i].Id);
            }
        }

        // Water disasters must carry the honest "water level not simulated" note.
        Assert(DisasterCatalog.Find(DisasterCatalog.Flood).NotesWaterNotSimulated,
            "Flood must declare that water level is not simulated");
        Assert(DisasterCatalog.Find(DisasterCatalog.Tsunami).NotesWaterNotSimulated,
            "Tsunami must declare that water level is not simulated");
        Assert(!DisasterCatalog.Find(DisasterCatalog.Earthquake).NotesWaterNotSimulated,
            "Earthquake must not claim a water limitation");

        Assert(DisasterCatalog.FamilyLabelZh(DisasterFamily.Ground).Contains("模拟"),
            "The ground family label must advertise that it is simulated");
    }

    private static void TestIndustryLabels()
    {
        Assert(IndustryTag.LabelZh(IndustryTag.Forestry) == "林业", "Forestry label");
        Assert(IndustryTag.LabelZh(IndustryTag.Oil) == "石油", "Oil label");
        Assert(IndustryTag.LabelZh(IndustryTag.Ore) == "矿石", "Ore label");
        Assert(IndustryTag.LabelZh(IndustryTag.Farming) == "农业", "Farming label");
        Assert(IndustryTag.LabelZh(IndustryTag.Logistics) == "物流货运", "Logistics label");
        Assert(IndustryTag.LabelEn(IndustryTag.Forestry) == "Forestry", "Forestry label (en)");
        Assert(IndustryTag.LabelZh("custom-tag") == "custom-tag", "Unknown tags fall through unchanged");
    }

    // =====================================================================
    // 严重度刻度
    // =====================================================================

    private static void TestSeverityScale()
    {
        Assert(DisasterSeverity.All().Length == 4, "Four severity levels");
        Assert(DisasterSeverity.IsValid(DisasterSeverity.Light), "Light is valid");
        Assert(DisasterSeverity.IsValid(DisasterSeverity.Catastrophic), "Catastrophic is valid");
        Assert(!DisasterSeverity.IsValid(0), "0 is not a valid severity");
        Assert(!DisasterSeverity.IsValid(5), "5 is not a valid severity");

        Assert(DisasterRules.Normalize(0) == DisasterSeverity.Light, "Normalize floors to Light");
        Assert(DisasterRules.Normalize(9) == DisasterSeverity.Catastrophic, "Normalize caps to Catastrophic");
        Assert(DisasterRules.Normalize(3) == 3, "Normalize keeps valid values");

        Assert(DisasterSeverity.LabelZh(1) == "轻微", "Light label");
        Assert(DisasterSeverity.LabelZh(4) == "灾难", "Catastrophic label");
        Assert(DisasterSeverity.LabelEn(2) == "Moderate", "Moderate label (en)");

        // Monotonicity is what makes the severity dial meaningful.
        double previousRadius = 0d;
        double previousTargets = 0d;
        double previousMagnitude = 0d;
        int previousDuration = 0;
        int previousFrames = 0;
        int[] levels = DisasterSeverity.All();
        for (int i = 0; i < levels.Length; i++)
        {
            double radius = DisasterRules.RadiusMultiplier(levels[i]);
            double targets = DisasterRules.TargetsMultiplier(levels[i]);
            double magnitude = DisasterRules.MagnitudeFor(levels[i]);
            int duration = DisasterRules.DurationFor(levels[i]);
            int frames = DisasterRules.EventFramesFor(levels[i]);

            Assert(radius > previousRadius, "Radius multiplier must strictly increase");
            Assert(targets > previousTargets, "Targets multiplier must strictly increase");
            Assert(magnitude > previousMagnitude, "Magnitude must strictly increase");
            Assert(duration > previousDuration, "Duration must strictly increase");
            Assert(frames > previousFrames, "Event frames must strictly increase");

            previousRadius = radius;
            previousTargets = targets;
            previousMagnitude = magnitude;
            previousDuration = duration;
            previousFrames = frames;
        }
    }

    private static void TestRadiusAndTargets()
    {
        DisasterDefinition tornado = DisasterCatalog.Find(DisasterCatalog.Tornado);
        DisasterDefinition fire = DisasterCatalog.Find(DisasterCatalog.BuildingFire);

        Assert(DisasterRules.RadiusFor(null, 1) == 0d, "A null definition has no radius");
        Assert(DisasterRules.RadiusFor(fire, 4) == 0d, "A single-building fire keeps a zero radius");
        Assert(DisasterRules.RadiusFor(tornado, 1) > 0d, "A tornado has a radius");

        double light = DisasterRules.RadiusFor(tornado, DisasterSeverity.Light);
        double severe = DisasterRules.RadiusFor(tornado, DisasterSeverity.Severe);
        Assert(severe > light, "Severe tornado must be wider than a light one");

        // Hard upper bound: 32 cells - a single disaster must never cover the map.
        double capped = DisasterRules.RadiusFor(tornado, DisasterSeverity.Catastrophic);
        Assert(capped <= 32d * DisasterRules.UnitsPerCell + 0.001d, "Radius must be capped at 32 cells");

        Assert(DisasterRules.TargetsFor(null, 1) == 0, "A null definition has no targets");
        Assert(DisasterRules.TargetsFor(fire, 1) >= 1, "A light building fire still targets one building");
        Assert(DisasterRules.TargetsFor(fire, 4) <= 160, "Targets must be capped at 160");
        Assert(DisasterRules.TargetsFor(tornado, 4) > DisasterRules.TargetsFor(tornado, 1),
            "A catastrophic tornado must hit more targets");

        Assert(Math.Abs(DisasterRules.RadiusInCells(0d)) < 0.0001d, "Zero radius is zero cells");
        Assert(Math.Abs(DisasterRules.RadiusInCells(DisasterRules.UnitsPerCell) - 1d) < 0.0001d,
            "One cell of radius converts back to 1.0");
        Assert(Math.Abs(DisasterRules.RadiusInCells(-5d)) < 0.0001d, "A negative radius reports zero cells");
    }

    private static void TestMagnitudeAndDuration()
    {
        Assert(Math.Abs(DisasterRules.MagnitudeFor(1) - 6d) < 0.0001d, "Light magnitude is 6%");
        Assert(Math.Abs(DisasterRules.MagnitudeFor(4) - 25d) < 0.0001d, "Catastrophic magnitude is 25%");
        Assert(DisasterRules.DurationFor(1) == 2, "Light duration is 2 days");
        Assert(DisasterRules.DurationFor(4) == 6, "Catastrophic duration is 6 days");

        // Out-of-range severities are normalised, never rejected.
        Assert(Math.Abs(DisasterRules.MagnitudeFor(0) - DisasterRules.MagnitudeFor(1)) < 0.0001d,
            "Severity 0 normalises to Light magnitude");
        Assert(DisasterRules.DurationFor(99) == DisasterRules.DurationFor(4),
            "Severity 99 normalises to Catastrophic duration");

        // Frames must stay in a sane range (20..80 game seconds).
        Assert(DisasterRules.EventFramesFor(1) == 60 * 20, "Light event lasts 20 seconds");
        Assert(DisasterRules.EventFramesFor(4) == 60 * 80, "Catastrophic event lasts 80 seconds");
    }

    private static void TestDestructionGate()
    {
        DisasterDefinition quake = DisasterCatalog.Find(DisasterCatalog.Earthquake);
        DisasterDefinition tornado = DisasterCatalog.Find(DisasterCatalog.Tornado);

        Assert(DisasterRules.AllowsDestruction(null, true) == false, "A null definition cannot destroy");
        Assert(DisasterRules.AllowsDestruction(tornado, true), "Destruction allowed when the setting is on");
        Assert(DisasterRules.AllowsDestruction(tornado, false),
            "A real disaster keeps its own game-side behaviour even when destruction is off");
        Assert(!DisasterRules.AllowsDestruction(quake, false),
            "A simulated disaster is inert when destruction is off (its only effect is the target list)");
        Assert(DisasterRules.AllowsDestruction(quake, true), "A simulated disaster destroys when allowed");
    }

    // =====================================================================
    // 随机数
    // =====================================================================

    private static void TestRandom()
    {
        DisasterRandom a = new DisasterRandom(12345);
        DisasterRandom b = new DisasterRandom(12345);
        for (int i = 0; i < 32; i++)
        {
            Assert(a.NextUInt() == b.NextUInt(), "Same seed must produce the same sequence at step " + i);
        }

        DisasterRandom different = new DisasterRandom(54321);
        Assert(different.NextUInt() != new DisasterRandom(12345).NextUInt(),
            "Different seeds must diverge");

        // A zero seed must not degenerate into a constant-zero stream.
        DisasterRandom zero = new DisasterRandom(0);
        uint first = zero.NextUInt();
        uint second = zero.NextUInt();
        Assert(first != 0u, "A zero seed must be remapped to a non-zero state");
        Assert(first != second, "A zero seed must still advance");

        DisasterRandom range = new DisasterRandom(7);
        for (int i = 0; i < 64; i++)
        {
            double value = range.NextDouble();
            Assert(value >= 0d && value < 1d, "NextDouble must stay in [0,1)");

            int index = range.NextInt(5);
            Assert(index >= 0 && index < 5, "NextInt must stay in range");
        }

        Assert(range.NextInt(0) == 0, "NextInt with a zero count returns 0");
        Assert(range.NextInt(-4) == 0, "NextInt with a negative count returns 0");

        // Derive must be a pure function of (seed, counter).
        Assert(Math.Abs(DisasterRandom.Derive(99, 3) - DisasterRandom.Derive(99, 3)) < 1e-12,
            "Derive must be deterministic");
        Assert(Math.Abs(DisasterRandom.Derive(99, 3) - DisasterRandom.Derive(99, 4)) > 1e-9,
            "Derive must change with the counter");
        Assert(Math.Abs(DisasterRandom.Derive(99, 3) - DisasterRandom.Derive(100, 3)) > 1e-9,
            "Derive must change with the seed");
    }

    // =====================================================================
    // 主模组目录镜像
    // =====================================================================

    private static void TestCatalogMirror()
    {
        MarketCatalogMirror.Reset();
        Assert(!MarketCatalogMirror.FromBridge, "A fresh mirror is not from the bridge");

        MarketCatalogEntry[] builtIn = MarketCatalogMirror.BuiltIn();
        Assert(builtIn.Length == 8, "The built-in mirror must contain the 8 catalog events");

        MarketCatalogEntry crisis = MarketCatalogMirror.Find("financial_crisis");
        Assert(crisis != null, "financial_crisis must exist in the mirror");
        Assert(Math.Abs(crisis.MagnitudePercent - 8d) < 0.0001d, "financial_crisis magnitude is 8%");
        Assert(crisis.DurationDays == 3, "financial_crisis lasts 3 days");
        Assert(crisis.Scope == "market", "financial_crisis is market scoped");

        MarketCatalogEntry spike = MarketCatalogMirror.Find("raw_material_spike");
        Assert(spike != null && spike.Scope == "sector", "raw_material_spike is sector scoped");
        Assert(spike.Sector == "Industry", "raw_material_spike targets the Industry sector");

        Assert(MarketCatalogMirror.Find("does_not_exist") == null, "Unknown catalog ids return null");
        Assert(MarketCatalogMirror.Find(null) == null, "A null catalog id returns null");

        // Bridge override: the real catalog wins and the revision moves.
        int before = MarketCatalogMirror.Revision;
        List<MarketCatalogEntry> fromBridge = new List<MarketCatalogEntry>();
        MarketCatalogEntry custom = new MarketCatalogEntry();
        custom.Id = "financial_crisis";
        custom.MagnitudePercent = 12d;
        custom.DurationDays = 5;
        custom.Scope = "market";
        custom.Sector = string.Empty;
        fromBridge.Add(custom);
        MarketCatalogMirror.ApplyFromBridge(fromBridge);

        Assert(MarketCatalogMirror.FromBridge, "The mirror must report a bridge source after ApplyFromBridge");
        Assert(MarketCatalogMirror.Revision > before, "ApplyFromBridge must bump the revision");
        Assert(Math.Abs(MarketCatalogMirror.Find("financial_crisis").MagnitudePercent - 12d) < 0.0001d,
            "The bridge catalog must override the built-in magnitude");

        // An empty / null bridge payload must not wipe the table.
        MarketCatalogMirror.ApplyFromBridge(null);
        Assert(Math.Abs(MarketCatalogMirror.Find("financial_crisis").MagnitudePercent - 12d) < 0.0001d,
            "A null bridge payload must be ignored");
        MarketCatalogMirror.ApplyFromBridge(new List<MarketCatalogEntry>());
        Assert(Math.Abs(MarketCatalogMirror.Find("financial_crisis").MagnitudePercent - 12d) < 0.0001d,
            "An empty bridge payload must be ignored");

        MarketCatalogMirror.Reset();
        Assert(!MarketCatalogMirror.FromBridge, "Reset returns the mirror to the built-in table");
        Assert(Math.Abs(MarketCatalogMirror.Find("financial_crisis").MagnitudePercent - 8d) < 0.0001d,
            "Reset restores the built-in magnitude");

        Assert(MarketShockPlanner.CatalogDisplayZh("financial_crisis") == "金融危机",
            "Catalog display names are localised");
        Assert(MarketShockPlanner.CatalogDisplayZh("unknown_id") == "unknown_id",
            "Unknown catalog ids display verbatim");
    }

    // =====================================================================
    // 行业板块维度（契约 §十 v1.9）
    // =====================================================================

    private static void TestSectorDimension()
    {
        // The four legal values are the ones TriggerCustomMarketEvent accepts.
        Assert(MarketSector.All().Length == 4, "The sector dimension has exactly four values");
        Assert(MarketSector.IsKnown("Industry"), "Industry is a known sector");
        Assert(MarketSector.IsKnown("commerce"), "Sector matching is case-insensitive");
        Assert(MarketSector.IsKnown("SERVICES"), "Sector matching is case-insensitive (upper)");
        Assert(MarketSector.IsKnown("Finance"), "Finance is a known sector");
        Assert(!MarketSector.IsKnown("Ore"), "Ore is an industry tag, NOT a market sector");
        Assert(!MarketSector.IsKnown("Forestry"), "Forestry is an industry tag, NOT a market sector");
        Assert(!MarketSector.IsKnown("MainBoard"), "A listing board is NOT a market sector");
        Assert(!MarketSector.IsKnown(string.Empty), "An empty sector is not known");
        Assert(!MarketSector.IsKnown(null), "A null sector is not known");

        Assert(MarketSector.Normalize("industry") == "Industry", "Normalize canonicalises the casing");
        Assert(MarketSector.Normalize("ORE") == string.Empty, "Normalize rejects unknown sectors");
        Assert(MarketSector.LabelZh("Industry") == "工业", "Sector label (zh)");
        Assert(MarketSector.LabelZh("Finance") == "金融", "Sector label (finance)");

        // Every catalog entry must point at a sector the main mod actually accepts,
        // otherwise the custom event would be rejected and the shock silently lost.
        DisasterDefinition[] all = DisasterCatalog.All();
        for (int i = 0; i < all.Length; i++)
        {
            Assert(MarketSector.IsKnown(all[i].PreferredSector),
                "Catalog sector must be one of Industry/Commerce/Services/Finance: "
                + all[i].Id + " -> " + all[i].PreferredSector);
        }

        // An out-of-range sector on a definition must degrade to a market-wide plan.
        DisasterDefinition bogus = new DisasterDefinition();
        bogus.Id = "bogus";
        bogus.NameZh = "测试";
        bogus.NameEn = "Test";
        bogus.PreferredSector = "Ore";
        bogus.BaseTargets = 5;
        bogus.Industries = new string[] { IndustryTag.Ore };

        Assert(MarketShockPlanner.ResolveSector(bogus, true) == string.Empty,
            "An unknown sector resolves to empty so the planner falls back to market scope");
        Assert(MarketShockPlanner.ResolveSector(bogus, false) == string.Empty,
            "Without sector support nothing resolves to a sector");
        Assert(MarketShockPlanner.ResolveSector(null, true) == string.Empty,
            "A null definition resolves to no sector");

        List<MarketShockPlan> fallback = MarketShockPlanner.Build(bogus, 3, true, true, true, string.Empty);
        Assert(fallback.Count == 1, "An invalid sector still produces exactly one plan");
        Assert(fallback[0].Scope == "market", "An invalid sector degrades the plan to market scope");
        Assert(fallback[0].TargetId == string.Empty, "A market plan must not carry a sector target");

        // Exactly one custom plan per disaster: the same sector must never be shocked twice.
        for (int i = 0; i < all.Length; i++)
        {
            for (int level = 1; level <= 4; level++)
            {
                List<MarketShockPlan> plans = MarketShockPlanner.Build(all[i], level, true, true, true, string.Empty);
                Assert(plans.Count == 1,
                    "Exactly one custom shock per disaster (no double counting): "
                    + all[i].Id + " severity " + level);
            }
        }

        // The custom magnitude must stay inside the main mod's +/-30 clamp for every level.
        int[] levels = DisasterSeverity.All();
        for (int i = 0; i < levels.Length; i++)
        {
            double magnitude = DisasterRules.MagnitudeFor(levels[i]);
            Assert(magnitude > 0d, "The custom magnitude must never be zero (the main mod rejects 0)");
            Assert(magnitude <= 30d, "The custom magnitude must stay within the main mod's clamp");
        }
    }

    // =====================================================================
    // 市场冲击降级链
    // =====================================================================

    private static void TestShockPlannerCustom()
    {
        MarketCatalogMirror.Reset();
        DisasterDefinition tornado = DisasterCatalog.Find(DisasterCatalog.Tornado);

        // Master gate off: no plan at all, and the channel reports "none".
        List<MarketShockPlan> off = MarketShockPlanner.Build(tornado, 3, false, true, true, string.Empty);
        Assert(off.Count == 0, "pushMarketShock=false must produce no plan");
        Assert(MarketShockPlanner.ChannelOf(off) == MarketShockChannel.None,
            "An empty plan list reports the none channel");
        Assert(Math.Abs(MarketShockPlanner.TotalMagnitude(off)) < 0.0001d, "An empty plan has zero magnitude");

        // Custom API available + sector known: a single, precisely scaled sector plan.
        List<MarketShockPlan> custom = MarketShockPlanner.Build(tornado, DisasterSeverity.Severe, true, true, true, string.Empty);
        Assert(custom.Count == 1, "The custom channel must produce exactly one plan");
        MarketShockPlan plan = custom[0];
        Assert(plan.Channel == MarketShockChannel.Custom, "The custom channel must be reported");
        Assert(plan.Scope == "sector", "A known preferred sector must be used as the scope");
        Assert(plan.TargetId == "Industry", "The sector target must be the disaster's preferred sector");
        Assert(plan.Direction == -1, "A disaster is bearish");
        Assert(Math.Abs(plan.MagnitudePercent - DisasterRules.MagnitudeFor(3)) < 0.0001d,
            "The custom plan must use the severity magnitude");
        Assert(plan.DurationDays == DisasterRules.DurationFor(3), "The custom plan must use the severity duration");
        Assert(plan.CatalogId == string.Empty, "A custom plan carries no catalog id");
        Assert(plan.DegradeNoteZh == string.Empty, "A custom plan must not carry a degradation note");
        Assert(plan.NameZh.Contains("严重"), "The custom event name must carry the severity label");

        // Custom API available but the sector is unknown: fall back to market scope.
        List<MarketShockPlan> marketWide = MarketShockPlanner.Build(tornado, 2, true, true, false, string.Empty);
        Assert(marketWide.Count == 1, "A single market plan expected");
        Assert(marketWide[0].Scope == "market", "An unknown sector degrades the scope to market");
        Assert(marketWide[0].TargetId == string.Empty, "A market plan has no target id");

        Assert(MarketShockPlanner.ChannelOf(custom) == MarketShockChannel.Custom, "ChannelOf reports custom");
    }

    private static void TestShockPlannerCatalogDegrade()
    {
        MarketCatalogMirror.Reset();
        DisasterDefinition quake = DisasterCatalog.Find(DisasterCatalog.Earthquake);

        // Light: exactly one sector rung - the gentlest catalog event available.
        List<MarketShockPlan> light = MarketShockPlanner.Build(quake, DisasterSeverity.Light, true, false, true, string.Empty);
        Assert(light.Count == 1, "A light disaster degrades to exactly one catalog event");
        Assert(light[0].Channel == MarketShockChannel.Catalog, "The degraded channel must be reported as catalog");
        Assert(light[0].CatalogId == "raw_material_spike", "The light rung is raw_material_spike");
        Assert(Math.Abs(light[0].MagnitudePercent - 9d) < 0.0001d,
            "The degraded magnitude must come from the catalog, not from the severity scale");
        Assert(light[0].DurationDays == 2, "The degraded duration must come from the catalog");
        Assert(!string.IsNullOrEmpty(light[0].DegradeNoteZh), "A degraded plan must explain why it degraded");

        // Moderate: the market-wide crisis.
        List<MarketShockPlan> moderate = MarketShockPlanner.Build(quake, DisasterSeverity.Moderate, true, false, true, string.Empty);
        Assert(moderate.Count == 1, "A moderate disaster degrades to one catalog event");
        Assert(moderate[0].CatalogId == "financial_crisis", "The moderate rung is financial_crisis");
        Assert(moderate[0].Scope == "market", "financial_crisis is market scoped");

        // Severe: crisis + sector spike (two rungs).
        List<MarketShockPlan> severe = MarketShockPlanner.Build(quake, DisasterSeverity.Severe, true, false, true, string.Empty);
        Assert(severe.Count == 2, "A severe disaster stacks two catalog events");
        Assert(severe[0].CatalogId == "financial_crisis", "Severe rung 1 is financial_crisis");
        Assert(severe[1].CatalogId == "raw_material_spike", "Severe rung 2 is raw_material_spike");
        Assert(Math.Abs(MarketShockPlanner.TotalMagnitude(severe) - 17d) < 0.0001d,
            "The stacked catalog magnitudes must be reported truthfully (8 + 9)");

        // Catastrophic without an asset id: the asset rung is skipped, only the market rung survives.
        List<MarketShockPlan> noAsset = MarketShockPlanner.Build(quake, DisasterSeverity.Catastrophic, true, false, true, string.Empty);
        Assert(noAsset.Count == 1, "Without an asset id the asset rung must be skipped");
        Assert(noAsset[0].CatalogId == "financial_crisis", "The surviving rung is the market crisis");

        // Catastrophic with an asset id: the hardest asset event plus the market crisis.
        List<MarketShockPlan> withAsset = MarketShockPlanner.Build(quake, DisasterSeverity.Catastrophic, true, false, true, "asset-42");
        Assert(withAsset.Count == 2, "With an asset id both rungs must fire");
        Assert(withAsset[0].CatalogId == "mine_disaster", "Catastrophic rung 1 is mine_disaster");
        Assert(withAsset[0].Scope == "asset", "mine_disaster is asset scoped");
        Assert(withAsset[0].TargetId == "asset-42", "The asset rung must carry the resolved asset id");
        Assert(Math.Abs(withAsset[0].MagnitudePercent - 18d) < 0.0001d, "mine_disaster is 18% in the mirror");
        Assert(Math.Abs(MarketShockPlanner.TotalMagnitude(withAsset) - 26d) < 0.0001d,
            "The asset + market stack must total 18 + 8");

        // A null definition is a programming error, not a crash.
        Assert(MarketShockPlanner.Build(null, 3, true, false, true, string.Empty).Count == 0,
            "A null definition produces no plan");

        // The ladder itself must be monotonic in "weight" (more events, never fewer).
        int previousCount = 0;
        int[] levels = DisasterSeverity.All();
        for (int i = 0; i < levels.Length; i++)
        {
            int count = MarketShockPlanner.CatalogLadder(levels[i]).Length;
            Assert(count >= previousCount, "The catalog ladder must never shrink as severity grows");
            previousCount = count;
        }
    }

    // =====================================================================
    // 调度与节流
    // =====================================================================

    private static ScheduleInputs BaseInputs()
    {
        ScheduleInputs inputs = new ScheduleInputs();
        inputs.DayIndex = 100;
        inputs.Frame = 10000;
        inputs.Enabled = true;
        inputs.Mode = DisasterMode.Manual;
        inputs.DailyLimit = 3;
        inputs.ManualDailyLimit = 2;
        inputs.RandomDailyLimit = 1;
        inputs.RandomMinIntervalDays = 2;
        inputs.ManualCooldownFrames = 300;
        inputs.ActiveGameDisasters = 0;
        inputs.MapAllowsDisasters = true;
        inputs.OverrideMapSetting = false;
        return inputs;
    }

    private static SchedulerState FreshScheduler()
    {
        SchedulerState state = new SchedulerState();
        state.EnsureInitialized();
        return state;
    }

    private static void TestManualGate()
    {
        SchedulerState state = FreshScheduler();
        ScheduleInputs inputs = BaseInputs();
        Assert(DisasterScheduler.CanTriggerManually(state, inputs).Allowed, "A clean state allows a manual trigger");

        inputs.Enabled = false;
        TriggerVerdict disabled = DisasterScheduler.CanTriggerManually(state, inputs);
        Assert(!disabled.Allowed, "The master switch must block manual triggers");
        Assert(!string.IsNullOrEmpty(disabled.ReasonZh), "A refusal must explain itself in Chinese");
        Assert(!string.IsNullOrEmpty(disabled.ReasonEn), "A refusal must explain itself in English");
        inputs.Enabled = true;

        // Map setting: blocked by default, allowed once the override is on.
        inputs.MapAllowsDisasters = false;
        Assert(!DisasterScheduler.CanTriggerManually(state, inputs).Allowed,
            "A map without natural disasters must block manual triggers by default");
        inputs.OverrideMapSetting = true;
        Assert(DisasterScheduler.CanTriggerManually(state, inputs).Allowed,
            "The override must re-enable manual triggers");
        Assert(inputs.IsOverridingMapSetting(), "The override state must be detectable for the UI banner");
        inputs.MapAllowsDisasters = true;
        inputs.OverrideMapSetting = false;

        // Daily total cap.
        state.TriggersToday = 3;
        Assert(!DisasterScheduler.CanTriggerManually(state, inputs).Allowed, "The daily total cap must block");
        state.TriggersToday = 0;

        // Manual cap.
        state.ManualToday = 2;
        Assert(!DisasterScheduler.CanTriggerManually(state, inputs).Allowed, "The manual daily cap must block");
        state.ManualToday = 0;

        // Cooldown between two manual clicks.
        state.LastTriggerFrame = 10000;
        TriggerVerdict cooling = DisasterScheduler.CanTriggerManually(state, inputs);
        Assert(!cooling.Allowed, "The manual cooldown must block an immediate second click");
        Assert(cooling.ReasonZh.Contains("冷却"), "The cooldown refusal must mention cooling down");

        inputs.Frame = 10000 + 300;
        Assert(DisasterScheduler.CanTriggerManually(state, inputs).Allowed, "The cooldown must expire");

        // A frame counter that wrapped (new city / load) must not lock the button forever.
        inputs.Frame = 5;
        Assert(DisasterScheduler.CanTriggerManually(state, inputs).Allowed,
            "A negative elapsed frame count (wrap-around) must be treated as cooled down");
    }

    private static void TestRandomGate()
    {
        SchedulerState state = FreshScheduler();
        ScheduleInputs inputs = BaseInputs();

        // Mode gate.
        inputs.Mode = DisasterMode.Manual;
        Assert(!DisasterScheduler.CanRollRandom(state, inputs).Allowed, "Manual mode must not roll randomly");
        inputs.Mode = DisasterMode.Random;
        Assert(DisasterScheduler.CanRollRandom(state, inputs).Allowed, "Random mode may roll");

        // The game's own disasters win: we must not stack a second one on top.
        inputs.ActiveGameDisasters = 1;
        TriggerVerdict gameBusy = DisasterScheduler.CanRollRandom(state, inputs);
        Assert(!gameBusy.Allowed, "An active game-native disaster must suppress our random roll");
        Assert(gameBusy.ReasonZh.Contains("叠加"), "The suppression reason must mention stacking");
        inputs.ActiveGameDisasters = 0;

        // Random cap.
        state.RandomToday = 1;
        Assert(!DisasterScheduler.CanRollRandom(state, inputs).Allowed, "The random daily cap must block");
        state.RandomToday = 0;

        // Minimum interval between triggers.
        state.LastTriggerDay = 100;
        Assert(!DisasterScheduler.CanRollRandom(state, inputs).Allowed, "The minimum interval must block a same-day roll");
        state.LastTriggerDay = 98;
        Assert(DisasterScheduler.CanRollRandom(state, inputs).Allowed, "The interval must open after two days");

        // Daily total cap also applies to random rolls.
        state.LastTriggerDay = 90;
        state.TriggersToday = 3;
        Assert(!DisasterScheduler.CanRollRandom(state, inputs).Allowed, "The daily total cap must block random rolls");
        state.TriggersToday = 0;

        // Master switch and map gate.
        inputs.Enabled = false;
        Assert(!DisasterScheduler.CanRollRandom(state, inputs).Allowed, "The master switch must block random rolls");
        inputs.Enabled = true;
        inputs.MapAllowsDisasters = false;
        Assert(!DisasterScheduler.CanRollRandom(state, inputs).Allowed, "The map gate must block random rolls");
        inputs.OverrideMapSetting = true;
        Assert(DisasterScheduler.CanRollRandom(state, inputs).Allowed, "The override must re-enable random rolls");

        Assert(DisasterScheduler.DescribeChance(12.5).Contains("12.5"), "The chance description must show the rate");
        Assert(DisasterScheduler.DescribeChance(-5).Contains("0"), "A negative chance clamps to zero");
        Assert(DisasterScheduler.DescribeChance(500).Contains("100"), "A >100 chance clamps to 100");
    }

    private static void TestDailyRandomRoll()
    {
        SchedulerState state = FreshScheduler();
        ScheduleInputs inputs = BaseInputs();
        inputs.Mode = DisasterMode.Random;
        inputs.RandomMinIntervalDays = 0;

        Assert(DisasterScheduler.CanRollRandom(state, inputs).Allowed, "A fresh day may roll once");
        double roll;
        DisasterScheduler.RollRandom(state, 0d, out roll);
        int counter = state.RollCounter;

        Assert(!DisasterScheduler.CanRollRandom(state, inputs).Allowed, "A second roll on the same day must be blocked");
        Assert(state.RollCounter == counter, "A blocked repeated roll must not advance the counter");

        inputs.DayIndex += 1;
        Assert(DisasterScheduler.CanRollRandom(state, inputs).Allowed, "A new day may roll again");

        DisasterStore.Reset("Daily roll");
        ScheduleInputs storeInputs = BaseInputs();
        storeInputs.Mode = DisasterMode.Random;
        storeInputs.RandomMinIntervalDays = 0;
        double storeRoll;
        bool storeHit;
        TriggerVerdict storeVerdict;
        Assert(DisasterStore.TryRollRandom(storeInputs, 0d, out storeRoll, out storeHit, out storeVerdict),
            "The store must commit the first daily roll");
        Assert(!DisasterStore.TryRollRandom(storeInputs, 0d, out storeRoll, out storeHit, out storeVerdict),
            "The store must reject a second daily roll");
        Assert(DisasterStore.SnapshotScheduler().RollCounter == 1,
            "The committed counter must survive snapshots instead of resetting every frame");
        storeInputs.DayIndex += 1;
        Assert(DisasterStore.TryRollRandom(storeInputs, 0d, out storeRoll, out storeHit, out storeVerdict),
            "The store must allow a new daily roll");
        Assert(DisasterStore.SnapshotScheduler().RollCounter == 2,
            "The next day must advance the committed counter");
    }

    private static void TestRollAndPick()
    {
        SchedulerState state = FreshScheduler();
        state.Seed = 4242;

        // Determinism: the same seed and counter must give the same roll.
        SchedulerState a = FreshScheduler();
        a.Seed = 777;
        SchedulerState b = FreshScheduler();
        b.Seed = 777;
        for (int i = 0; i < 16; i++)
        {
            double rollA;
            double rollB;
            bool hitA = DisasterScheduler.RollRandom(a, 50d, out rollA);
            bool hitB = DisasterScheduler.RollRandom(b, 50d, out rollB);
            Assert(hitA == hitB, "The same seed must roll identically at step " + i);
            Assert(Math.Abs(rollA - rollB) < 1e-12, "The same seed must produce the same roll value");
            Assert(rollA >= 0d && rollA < 1d, "Rolls stay in [0,1)");
        }

        // 0% never fires, 100% always fires (on a fresh counter).
        SchedulerState never = FreshScheduler();
        double sink;
        Assert(!DisasterScheduler.RollRandom(never, 0d, out sink), "A 0% chance never fires");
        SchedulerState always = FreshScheduler();
        Assert(DisasterScheduler.RollRandom(always, 100d, out sink), "A 100% chance always fires");

        // Playing the counter forward is what makes a reroll possible.
        SchedulerState counter = FreshScheduler();
        int before = counter.RollCounter;
        DisasterScheduler.RollRandom(counter, 50d, out sink);
        Assert(counter.RollCounter == before + 1, "Rolling must advance the deterministic counter");

        // PickIndex.
        Assert(DisasterScheduler.PickIndex(state, 0) == -1, "No candidates means no pick");
        for (int i = 0; i < 40; i++)
        {
            int index = DisasterScheduler.PickIndex(state, 5);
            Assert(index >= 0 && index < 5, "PickIndex must stay in range");
        }

        // PickDefinition: deterministic, and prefers the real disasters when they exist.
        List<DisasterDefinition> mixed = new List<DisasterDefinition>();
        mixed.Add(DisasterCatalog.Find(DisasterCatalog.Earthquake));
        mixed.Add(DisasterCatalog.Find(DisasterCatalog.Meteor));
        mixed.Add(DisasterCatalog.Find(DisasterCatalog.Tornado));
        mixed.Add(DisasterCatalog.Find(DisasterCatalog.BuildingFire));

        int realPicks = 0;
        int simulatedPicks = 0;
        for (int i = 0; i < 200; i++)
        {
            double pickRoll;
            DisasterDefinition picked = DisasterScheduler.PickDefinition(state, mixed, out pickRoll);
            Assert(picked != null, "PickDefinition must always return a candidate");
            if (picked.Simulated) { simulatedPicks += 1; } else { realPicks += 1; }

            // Each real trigger advances the deterministic counter (RollRandom does this),
            // so the sample below must advance it too - otherwise every pick is identical.
            state.RollCounter += 1;
        }

        Assert(realPicks > simulatedPicks, "Real disasters must dominate the random pool when available");
        Assert(simulatedPicks > 0, "Simulated disasters must still appear occasionally");
        Assert(realPicks + simulatedPicks == 200, "Every roll must produce exactly one pick");

        double firstRoll;
        DisasterDefinition first = DisasterScheduler.PickDefinition(state, mixed, out firstRoll);
        double secondRoll;
        DisasterDefinition second = DisasterScheduler.PickDefinition(state, mixed, out secondRoll);
        Assert(first.Id == second.Id, "The same counter must pick the same disaster (load-safe)");

        List<DisasterDefinition> simulatedOnly = new List<DisasterDefinition>();
        simulatedOnly.Add(DisasterCatalog.Find(DisasterCatalog.Earthquake));
        double onlyRoll;
        Assert(DisasterScheduler.PickDefinition(state, simulatedOnly, out onlyRoll) != null,
            "A simulated-only pool is still pickable");
        Assert(DisasterScheduler.PickDefinition(state, null, out onlyRoll) == null,
            "A null pool picks nothing");
        Assert(DisasterScheduler.PickDefinition(state, new List<DisasterDefinition>(), out onlyRoll) == null,
            "An empty pool picks nothing");
    }

    private static void TestTriggerAccounting()
    {
        SchedulerState state = FreshScheduler();
        state.CurrentDay = 10;
        state.TriggersToday = 2;
        state.ManualToday = 2;

        // Advancing to a new day resets the per-day counters.
        DisasterScheduler.RollDay(state, 11);
        Assert(state.TriggersToday == 0, "A new day resets the total counter");
        Assert(state.ManualToday == 0, "A new day resets the manual counter");
        Assert(state.RandomToday == 0, "A new day resets the random counter");
        Assert(state.CurrentDay == 11, "The day cursor advances");

        DisasterScheduler.MarkTriggered(state, 11, 5000, true);
        Assert(state.ManualToday == 1, "A manual trigger is counted as manual");
        Assert(state.RandomToday == 0, "A manual trigger is not counted as random");
        Assert(state.TriggersToday == 1, "A manual trigger counts towards the daily total");
        Assert(state.LastTriggerDay == 11, "The last trigger day is recorded");
        Assert(state.LastTriggerFrame == 5000, "The last trigger frame is recorded");
        Assert(state.TotalTriggered == 1, "The lifetime counter advances");

        DisasterScheduler.MarkTriggered(state, 11, 6000, false);
        Assert(state.RandomToday == 1, "A random trigger is counted as random");
        Assert(state.ManualToday == 1, "A random trigger does not inflate the manual counter");
        Assert(state.TriggersToday == 2, "Both kinds share the daily total");
        Assert(state.TotalTriggered == 2, "The lifetime counter keeps advancing");

        // MarkTriggered on a new day must roll the counters over first.
        DisasterScheduler.MarkTriggered(state, 12, 7000, true);
        Assert(state.TriggersToday == 1, "Triggering on a new day rolls the counters first");
    }

    private static void TestCooldown()
    {
        SchedulerState state = FreshScheduler();
        ScheduleInputs inputs = BaseInputs();
        inputs.DayIndex = 100;
        inputs.RandomMinIntervalDays = 3;

        Assert(DisasterScheduler.CooldownDaysRemaining(state, inputs) == 0,
            "A state that never triggered has no cooldown");

        state.LastTriggerDay = 100;
        Assert(DisasterScheduler.CooldownDaysRemaining(state, inputs) == 3,
            "Same-day cooldown equals the configured interval");

        state.LastTriggerDay = 99;
        Assert(DisasterScheduler.CooldownDaysRemaining(state, inputs) == 2, "One day later, two days remain");

        state.LastTriggerDay = 98;
        Assert(DisasterScheduler.CooldownDaysRemaining(state, inputs) == 1, "Two days later, one day remains");

        state.LastTriggerDay = 97;
        Assert(DisasterScheduler.CooldownDaysRemaining(state, inputs) == 0, "The cooldown expires");

        inputs.RandomMinIntervalDays = 0;
        Assert(DisasterScheduler.CooldownDaysRemaining(state, inputs) == 0,
            "A zero interval disables the cooldown");

        inputs.RandomMinIntervalDays = 3;
        state.LastTriggerDay = 200;
        Assert(DisasterScheduler.CooldownDaysRemaining(state, inputs) == 0,
            "A trigger day in the future (new city) must not report a cooldown");
    }

    // =====================================================================
    // 状态容器
    // =====================================================================

    private static void TestStoreRoundTrip()
    {
        DisasterStore.Reset("Round Trip City");
        Assert(DisasterStore.CityName == "Round Trip City", "Reset must store the city name");
        Assert(DisasterStore.TriggersTotal() == 0, "A fresh store has no triggers");

        DisasterRecord record = new DisasterRecord();
        record.KindId = DisasterCatalog.Tornado;
        record.NameZh = "龙卷风";
        record.NameEn = "Tornado";
        record.Severity = 3;
        record.DayIndex = 42;
        record.DestroyedObserved = 7;
        record.MarketChannel = MarketShockChannel.Custom;
        record.MarketPlanCount = 1;
        DisasterStore.AddRecord(record);

        Assert(DisasterStore.TriggersTotal() == 0, "Adding a record must not fake a scheduler trigger");
        Assert(DisasterStore.LastTriggeredDay(DisasterCatalog.Tornado) == 42, "The last trigger day is queryable");
        Assert(DisasterStore.LastTriggeredDay(DisasterCatalog.Meteor) == -1,
            "A disaster that never fired reports -1");

        DisasterState exported = DisasterStore.ExportState();
        Assert(exported != null, "ExportState returns a state");
        Assert(exported.Records.Count == 1, "The export carries the record");
        Assert(exported.CityName == "Round Trip City", "The export carries the city name");

        // Mutating the export must not disturb the live store.
        exported.Records[0].DestroyedObserved = 999;
        exported.CityName = "Hacked";
        DisasterSnapshot live = DisasterStore.BuildSnapshot();
        Assert(live.cityName == "Round Trip City", "The export must be a defensive copy");
        Assert(live.records[0].destroyedObserved == 7, "Record mutation through the export must not leak back");

        // Import restores everything.
        DisasterStore.Reset("Other City");
        Assert(DisasterStore.BuildSnapshot().records.Count == 0, "Reset clears the records");
        exported.Records[0].DestroyedObserved = 7;
        // Undo the deliberate tamper above so the import can be asserted field by field.
        exported.CityName = "Round Trip City";
        DisasterStore.ImportState(exported);
        DisasterSnapshot restored = DisasterStore.BuildSnapshot();
        Assert(restored.cityName == "Round Trip City", "Import restores the city name");
        Assert(restored.records.Count == 1, "Import restores the records");
        Assert(restored.records[0].destroyedObserved == 7, "Import restores the record fields");

        // Importing null must produce a usable state, not a crash.
        DisasterStore.ImportState(null);
        Assert(DisasterStore.BuildSnapshot() != null, "Importing null leaves a usable snapshot");
        Assert(DisasterStore.BuildSnapshot().records.Count == 0, "Importing null clears the records");
    }

    private static void TestRecordRing()
    {
        DisasterStore.Reset("Ring City");
        for (int i = 0; i < DisasterState.kMaxRecords + 15; i++)
        {
            DisasterRecord record = new DisasterRecord();
            record.KindId = DisasterCatalog.Earthquake;
            record.NameZh = "地震";
            record.NameEn = "Earthquake";
            record.Severity = 2;
            record.DayIndex = i;
            DisasterStore.AddRecord(record);
        }

        DisasterSnapshot snapshot = DisasterStore.BuildSnapshot();
        Assert(snapshot.records.Count == DisasterState.kMaxRecords,
            "The record ring must be capped at " + DisasterState.kMaxRecords);

        // Newest first.
        Assert(snapshot.records[0].dayIndex == DisasterState.kMaxRecords + 14,
            "The newest record must be first");
        Assert(snapshot.records[snapshot.records.Count - 1].dayIndex == 15,
            "The oldest surviving record must be " + 15);

        // Sequence numbers stay strictly increasing across the ring.
        Assert(snapshot.records[0].seq > snapshot.records[1].seq, "Sequence numbers descend from newest to oldest");
        Assert(snapshot.records[0].seq == DisasterState.kMaxRecords + 15,
            "Sequence numbers keep counting past the ring size");

        // Clear.
        DisasterStore.ClearRecords();
        Assert(DisasterStore.BuildSnapshot().records.Count == 0, "ClearRecords empties the list");
        Assert(DisasterStore.BuildSnapshot().appliedTotal > 0, "Clearing records keeps the lifetime counters");
    }

    private static void TestPendingQueue()
    {
        DisasterStore.Reset("Queue City");
        Assert(DisasterStore.PendingCount() == 0, "A fresh store has an empty queue");
        Assert(DisasterStore.ConsumePendingTrigger() == null, "Consuming an empty queue returns null");

        Assert(DisasterStore.RequestTrigger(DisasterCatalog.Tornado, 3), "A known kind is accepted");
        Assert(!DisasterStore.RequestTrigger("nope", 3), "An unknown kind is rejected");
        Assert(!DisasterStore.RequestTrigger(null, 3), "A null kind is rejected");
        Assert(!DisasterStore.RequestTrigger(string.Empty, 3), "An empty kind is rejected");

        DisasterStore.RequestTrigger(DisasterCatalog.Earthquake, 99);
        Assert(DisasterStore.PendingCount() == 2, "Both requests are queued");

        PendingTrigger first = DisasterStore.ConsumePendingTrigger();
        Assert(first != null, "The first request is consumed");
        Assert(first.KindId == DisasterCatalog.Tornado, "FIFO order is preserved");
        Assert(first.Manual, "A UI request is marked manual");
        Assert(first.Severity == 3, "The severity is preserved");

        PendingTrigger second = DisasterStore.ConsumePendingTrigger();
        Assert(second.Severity == 4, "An out-of-range severity is normalised on the way in");
        Assert(DisasterStore.PendingCount() == 0, "The queue is drained");

        // The runtime system can enqueue a random trigger through the same path.
        DisasterStore.RequestRandomTrigger(DisasterCatalog.Meteor, 2, false);
        PendingTrigger random = DisasterStore.ConsumePendingTrigger();
        Assert(random != null && !random.Manual, "A random request is not marked manual");

        // Dropping pending requests (load / new city) must clear the queue.
        DisasterStore.RequestTrigger(DisasterCatalog.Flood, 1);
        Assert(DisasterStore.PendingCount() == 1, "A request is pending before the drop");
        DisasterStore.DropPendingTriggers();
        Assert(DisasterStore.PendingCount() == 0, "Dropping clears the queue");
        Assert(DisasterStore.ConsumePendingTrigger() == null, "Nothing survives the drop");

        // Clear-records is a one-shot flag.
        Assert(!DisasterStore.ConsumeClearRecords(), "The clear flag starts unset");
        DisasterStore.RequestClearRecords();
        Assert(DisasterStore.ConsumeClearRecords(), "The clear flag fires once");
        Assert(!DisasterStore.ConsumeClearRecords(), "The clear flag does not fire twice");
    }

    private static void TestObservationBackfill()
    {
        DisasterStore.Reset("Observe City");
        // Backfilling with no records must be a no-op, not a crash.
        DisasterStore.UpdateLatestObservation(3, 2, true, "note", "note en");
        Assert(DisasterStore.BuildSnapshot().records.Count == 0, "Backfill without a record is a no-op");

        DisasterRecord record = new DisasterRecord();
        record.KindId = DisasterCatalog.ForestFire;
        record.NameZh = "森林火灾";
        record.NameEn = "Forest Fire";
        record.Severity = 2;
        record.GameSideApplied = false;
        DisasterStore.AddRecord(record);

        DisasterStore.UpdateLatestObservation(12, 4, true, "游戏侧已落地", "applied in game");
        DisasterRecordView view = DisasterStore.BuildSnapshot().records[0];
        Assert(view.destroyedObserved == 12, "The observed destroyed count is backfilled");
        Assert(view.ignitedObserved == 4, "The observed ignited count is backfilled");
        Assert(view.gameSideApplied, "The applied flag is backfilled");
        Assert(view.gameSideNoteZh == "游戏侧已落地", "The Chinese note is backfilled");
        Assert(view.gameSideNoteEn == "applied in game", "The English note is backfilled");

        // An empty note must not wipe an existing explanation.
        DisasterStore.UpdateLatestObservation(13, 5, true, string.Empty, string.Empty);
        DisasterRecordView again = DisasterStore.BuildSnapshot().records[0];
        Assert(again.gameSideNoteZh == "游戏侧已落地", "An empty note must not erase the previous one");
        Assert(again.destroyedObserved == 13, "Counters are still updated");
    }

    private static void TestBridgeSnapshot()
    {
        DisasterStore.Reset("Bridge City");

        // Before any observation the UI must be able to tell "unknown" from "zero".
        DisasterSnapshot cold = DisasterStore.BuildSnapshot();
        Assert(!cold.bridgeReady, "The bridge starts disconnected");
        Assert(!cold.bridgeCustomApiReady, "The custom API starts unavailable");
        Assert(cold.gameActivityText.Contains("尚未观测"), "Unobserved activity must say so instead of showing 0");
        Assert(cold.prefabScannedTotal == 0, "No prefabs scanned yet");

        DisasterStore.SetBridgeStatus(true, true, true, "asset-7", "METAL");
        DisasterSnapshot warm = DisasterStore.BuildSnapshot();
        Assert(warm.bridgeReady, "The bridge reports ready");
        Assert(warm.bridgeCustomApiReady, "The custom API reports ready");
        Assert(warm.bridgeSectorReady, "The sector support reports ready");
        Assert(warm.bridgeAssetTargetId == "asset-7", "The asset id is exposed");
        Assert(warm.bridgeAssetSymbol == "METAL", "The asset symbol is exposed");

        // Dropping the bridge must clear the values, not leave stale ones.
        DisasterStore.SetBridgeStatus(false, false, false, null, null);
        DisasterSnapshot lost = DisasterStore.BuildSnapshot();
        Assert(!lost.bridgeReady, "The bridge reports disconnected again");
        Assert(lost.bridgeAssetTargetId == string.Empty, "Stale asset ids must be cleared");
        Assert(lost.bridgeAssetSymbol == string.Empty, "Stale symbols must be cleared");

        // A null activity object must degrade to zeros rather than throwing.
        DisasterStore.SetActivity(null);
        DisasterSnapshot noActivity = DisasterStore.BuildSnapshot();
        Assert(noActivity.activeGameDisasters == 0, "A null activity reports zero disasters");

        GameDisasterActivity activity = new GameDisasterActivity();
        activity.ActivePhenomena = 1;
        activity.BurningObjects = 4;
        activity.FloodedObjects = 2;
        activity.DestroyedObjects = 9;
        DisasterStore.SetActivity(activity);
        DisasterSnapshot busy = DisasterStore.BuildSnapshot();
        Assert(busy.activeGameDisasters == 7, "The active disaster count sums phenomena, fires and floods");
        Assert(busy.gameActivityText.Contains("气象 1"), "The activity line is human readable");
    }

    private static void TestMapSettingGate()
    {
        DisasterStore.Reset("Map City");

        DisasterStore.SetMapSetting(true, false);
        DisasterSnapshot allowed = DisasterStore.BuildSnapshot();
        Assert(allowed.mapAllowsDisasters, "The map allows disasters");
        Assert(!allowed.overridingMapSetting, "Nothing is overridden");
        Assert(!allowed.effectiveAllowed, "The master switch is off in a fresh settings mirror");

        DisasterSettingsView settings = new DisasterSettingsView();
        settings.enabled = true;
        settings.mode = DisasterMode.Random;
        settings.chancePercentPerDay = 15d;
        settings.defaultSeverity = 3;
        settings.dailyLimit = 3;
        settings.manualDailyLimit = 2;
        settings.randomDailyLimit = 1;
        settings.randomMinIntervalDays = 2;
        settings.manualCooldownFrames = 300;
        settings.allowDestruction = true;
        settings.allowRealWeather = true;
        settings.pushMarketShock = true;
        DisasterStore.SetSettingsView(settings);

        DisasterSnapshot live = DisasterStore.BuildSnapshot();
        Assert(live.effectiveAllowed, "Enabled + map allowed means disasters are allowed");
        Assert(live.settings.mode == DisasterMode.Random, "The settings mirror is exposed");
        Assert(Math.Abs(live.settings.chancePercentPerDay - 15d) < 0.0001d, "The chance mirror is exposed");
        Assert(live.blockedReasonZh == string.Empty, "Nothing is blocked");

        // Map disables disasters: blocked by default, with an explicit reason.
        DisasterStore.SetMapSetting(false, false);
        DisasterSnapshot blocked = DisasterStore.BuildSnapshot();
        Assert(!blocked.effectiveAllowed, "A map without disasters blocks the system");
        Assert(blocked.blockedReasonZh.Contains("地图"), "The blocked reason must mention the map");
        Assert(!blocked.overridingMapSetting, "No override is in effect yet");

        // Override on: allowed AND the banner state is reported.
        DisasterStore.SetMapSetting(false, true);
        DisasterSnapshot overridden = DisasterStore.BuildSnapshot();
        Assert(overridden.effectiveAllowed, "The override re-enables disasters");
        Assert(overridden.overridingMapSetting, "The UI must be able to show the override banner");
        Assert(overridden.blockedReasonZh == string.Empty, "Nothing is blocked while overriding");

        // Master switch off wins over everything.
        settings.enabled = false;
        DisasterStore.SetSettingsView(settings);
        DisasterSnapshot off = DisasterStore.BuildSnapshot();
        Assert(!off.effectiveAllowed, "The master switch blocks even with the override on");
        Assert(off.blockedReasonZh.Contains("总开关"), "The blocked reason must mention the master switch");
    }

    private static void TestAvailabilitySnapshot()
    {
        DisasterStore.Reset("Scan City");
        DisasterSettingsView settings = new DisasterSettingsView();
        settings.enabled = true;
        settings.defaultSeverity = 2;
        DisasterStore.SetSettingsView(settings);

        // Before the scan: real disasters must read as "not yet probed" (never as available).
        DisasterSnapshot cold = DisasterStore.BuildSnapshot();
        Assert(cold.kinds.Count == 10, "All ten disasters are always listed");
        for (int i = 0; i < cold.kinds.Count; i++)
        {
            DisasterKindView kind = cold.kinds[i];
            if (kind.simulated)
            {
                Assert(kind.available, "A simulated disaster is triggerable without any prefab: " + kind.id);
            }
            else
            {
                Assert(!kind.available, "A real disaster must not claim availability before the scan: " + kind.id);
                Assert(kind.unavailableReasonZh.Contains("尚未探测"),
                    "The pre-scan reason must say the prefab has not been probed: " + kind.id);
            }
        }

        // After the scan: only the prefabs that were actually found become available.
        List<DisasterAvailability> availability = new List<DisasterAvailability>();
        DisasterAvailability tornado = new DisasterAvailability();
        tornado.KindId = DisasterCatalog.Tornado;
        tornado.Available = true;
        tornado.PrefabName = "Tornado";
        availability.Add(tornado);

        DisasterAvailability hail = new DisasterAvailability();
        hail.KindId = DisasterCatalog.HailStorm;
        hail.Available = false;
        hail.ReasonZh = "未在游戏中找到冰雹灾害 prefab。";
        hail.ReasonEn = "No hail prefab was found in this game version.";
        availability.Add(hail);

        DisasterStore.SetAvailability(availability, "扫描 12 个候选 prefab，匹配 1 个", 12, 1);
        DisasterSnapshot scanned = DisasterStore.BuildSnapshot();
        Assert(scanned.prefabScannedTotal == 12, "The scanned count is exposed");
        Assert(scanned.prefabMatchedTotal == 1, "The matched count is exposed");
        Assert(scanned.prefabScanText.Contains("12"), "The scan summary is exposed");

        DisasterKindView tornadoView = FindKind(scanned, DisasterCatalog.Tornado);
        Assert(tornadoView.available, "A matched prefab makes the disaster available");
        Assert(tornadoView.prefabName == "Tornado", "The matched prefab name is exposed");
        Assert(tornadoView.unavailableReasonZh == string.Empty, "An available disaster has no reason text");

        DisasterKindView hailView = FindKind(scanned, DisasterCatalog.HailStorm);
        Assert(!hailView.available, "An unmatched prefab keeps the disaster unavailable");
        Assert(hailView.unavailableReasonZh.Contains("冰雹"), "The unavailable reason is surfaced verbatim");

        // Disasters not mentioned by the scan fall back to the generic reason.
        DisasterKindView floodView = FindKind(scanned, DisasterCatalog.Flood);
        Assert(!floodView.available, "An unmentioned real disaster stays unavailable");
    }

    private static DisasterKindView FindKind(DisasterSnapshot snapshot, string id)
    {
        for (int i = 0; i < snapshot.kinds.Count; i++)
        {
            if (string.Equals(snapshot.kinds[i].id, id, StringComparison.Ordinal))
            {
                return snapshot.kinds[i];
            }
        }

        throw new InvalidOperationException("Kind not present in the snapshot: " + id);
    }

    private static void TestViewBuilder()
    {
        Assert(DisasterViewBuilder.ChannelLabelZh(MarketShockChannel.Custom).Contains("自定义"),
            "The custom channel label must name the custom API");
        Assert(DisasterViewBuilder.ChannelLabelZh(MarketShockChannel.Catalog).Contains("降级"),
            "The catalog channel label must advertise the degradation");
        Assert(DisasterViewBuilder.ChannelLabelZh(MarketShockChannel.None).Contains("未下发"),
            "The none channel label must say nothing was pushed");
        Assert(DisasterViewBuilder.ChannelLabelZh("garbage").Contains("未下发"),
            "An unknown channel degrades to the none label");

        DisasterDefinition quake = DisasterCatalog.Find(DisasterCatalog.Earthquake);
        DisasterKindView kind = DisasterViewBuilder.BuildKind(quake, null, DisasterSeverity.Severe, -1);
        Assert(kind != null, "A kind view is produced");
        Assert(kind.simulated, "The simulated flag reaches the view");
        Assert(kind.familyLabelZh.Contains("模拟"), "The family label advertises the simulation");
        Assert(kind.radiusCells > 0d, "The default radius is pre-formatted in cells");
        Assert(kind.targets > 0, "The default target count is pre-formatted");
        Assert(kind.industriesText.Contains("矿石"), "The industry labels are pre-joined");
        Assert(kind.severityHintZh.Contains("严重"), "The severity hint carries the default level");
        Assert(kind.lastTriggeredDay == -1, "A never-triggered disaster reports -1");
        Assert(DisasterViewBuilder.BuildKind(null, null, 1, -1) == null, "A null definition produces no view");

        DisasterRecord record = new DisasterRecord();
        record.Seq = 5;
        record.KindId = DisasterCatalog.Tsunami;
        record.NameZh = "海啸";
        record.NameEn = "Tsunami";
        record.Simulated = false;
        record.Severity = 4;
        record.DayIndex = 9;
        record.Year = 3;
        record.DayOfYear = 77;
        record.Hour = 8;
        record.Minute = 5;
        record.Manual = true;
        record.OriginX = 120d;
        record.OriginZ = -40d;
        record.Radius = 160d;
        record.TargetsRequested = 30;
        record.TargetsSelected = 28;
        record.GameSideApplied = true;
        record.Industries = new string[] { IndustryTag.Commerce, IndustryTag.Logistics };
        record.MarketChannel = MarketShockChannel.Catalog;
        record.MarketPlanCount = 2;
        record.MarketMagnitude = 17d;
        record.MarketCatalogIds = new string[] { "financial_crisis", "raw_material_spike" };
        record.Assets = new string[] { "SHIP", "CARGO" };
        record.BridgeConnected = true;

        DisasterRecordView view = DisasterViewBuilder.BuildRecord(record);
        Assert(view != null, "A record view is produced");
        Assert(view.timeText.Contains("08:05"), "The clock is zero padded");
        Assert(view.timeText.Contains("第 3 年"), "The in-game year is included when known");
        Assert(view.originText.Contains("120"), "The origin coordinates are pre-formatted");
        Assert(Math.Abs(view.radiusCells - 20d) < 0.0001d, "160 units converts to 20 cells");
        Assert(view.industriesText.Contains("商业") && view.industriesText.Contains("物流货运"),
            "The affected industries are pre-joined");
        Assert(view.marketEventsText.Contains("金融危机") && view.marketEventsText.Contains("原料涨价"),
            "The catalog events are pre-joined with localised names");
        Assert(view.assetsText.Contains("SHIP"), "The affected assets are pre-joined");
        Assert(view.marketChannelLabelZh.Contains("降级"), "The market channel label is pre-formatted");
        Assert(view.modeLabelZh == "手动触发", "The manual mode is labelled");
        Assert(view.summaryZh.Contains("灾难"), "The one-line summary carries the severity");

        // A record without a year / origin must still render.
        DisasterRecord bare = new DisasterRecord();
        bare.KindId = DisasterCatalog.Meteor;
        bare.NameZh = "陨石";
        bare.NameEn = "Meteor";
        bare.DayIndex = 4;
        DisasterRecordView bareView = DisasterViewBuilder.BuildRecord(bare);
        Assert(bareView.timeText.Contains("第 4 天"), "Without a year the day index is used");
        Assert(bareView.originText.Contains("未指定"), "An unset origin says so");
        Assert(bareView.industriesText == "—", "No industries renders as a dash");
        Assert(bareView.assetsText == "—", "No assets renders as a dash");
        Assert(bareView.modeLabelZh == "随机发生", "A non-manual record is labelled as random");
        Assert(DisasterViewBuilder.BuildRecord(null) == null, "A null record produces no view");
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
