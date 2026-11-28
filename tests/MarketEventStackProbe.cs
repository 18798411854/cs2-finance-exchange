using System;
using System.Collections.Generic;
using System.Diagnostics;
using FinanceExchange.Domain;

/// <summary>
/// 事件系统改造探针（v0.6.2 → v0.6.3，玩家要求）。
///
/// v0.6.2 三条要求：① 全市场事件**无条件触发**；② 解除「最多 6 个活动事件」；
/// ③ 解除「同一类型 / 同一标的不得重复」。
///
/// **v0.6.3 变更（玩家新要求）**：① 改为「大盘（全市场）级事件**只由玩家触发**，不再自动触发」——
/// 自动调度只从非大盘目录里抽（`MarketEventCatalog.AutoSchedule`），大盘级 8 条只能经
/// `ExchangeStore.TriggerMarketWideEvent` 由玩家手动触发。②③ 不变。
///
/// 保留的两条安全阀不变：64 的活动事件**防失控上限**，以及 ±50% 的**叠加冲击物理夹子**
/// （<see cref="MarketEventRules.kMaxStackedImpact"/>）。
///
/// 本文件是**新增** .cs ⇒ 必须登记进 `tests\run-domain-tests.cmd`（否则跑不到）。
/// 由 <see cref="DomainSmokeTests"/> 的 Main 在最后调用。
/// </summary>
internal static class MarketEventStackProbe
{
    private static int s_Passed;

    public static void Run()
    {
        TestMarketWideNotAuto();
        TestManualMarketWide();
        TestMoreThanSixActiveEvents();
        TestStackingOnOneAsset();
        TestSameTypeRepeated();
        TestStackedImpactClamp();
        TestSixtyFourEvents();
        TestPerTickCost();
        TestSaveRoundTrip();
        TestExpiryStillPrunes();
        Console.WriteLine("Market event stack probe passed: " + s_Passed.ToString());
    }

    // =====================================================================
    // ① 大盘事件**只由玩家触发**（v0.6.3 玩家要求：不再自动触发）
    // =====================================================================

    /// <summary>
    /// ①（断言 1 + 2）Random 模式、概率 0.5、连跑 **200 个游戏日**（= 1600 拍，每拍 1/8 日）：
    ///
    /// * 自动触发的大盘级事件必须 **= 0**（玩家要求：大盘事件只由玩家触发）；
    /// * 同期个股 / 板块事件仍必须自动触发（≥ 1 次），证明"只关大盘、没误伤"。
    ///
    /// 反向守卫：这条断言在 v0.6.2 的"无条件大盘抽取"下必然失败（100 日还跑出 6 次 + 第二个
    /// 100 日命中 12 个游戏日）—— 所以它真的在盯"自动触发已经被关掉"，不是一句空话。
    /// </summary>
    private static void TestMarketWideNotAuto()
    {
        ResetCity("Probe Market Wide Not Auto");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Random, 0.5d);

        HashSet<string> seen = new HashSet<string>();
        int marketStarts = 0;
        int otherStarts = 0;
        CollectStarts(seen, ref marketStarts, ref otherStarts);   // 种子（此刻 0 个）

        for (int tick = 1; tick <= 1600; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick));   // DayIndex = tick / 8 ⇒ 200 个游戏日
            CollectStarts(seen, ref marketStarts, ref otherStarts);
        }

        Assert(marketStarts == 0,
            "① 200 个游戏日（概率 0.5）自动触发的大盘事件必须 = 0（实测 " + marketStarts.ToString() + "）");
        Assert(otherStarts >= 1,
            "② 同期个股 / 板块事件必须仍自动触发（实测 " + otherStarts.ToString() + " 次）");
        Console.WriteLine("  [event-probe ①] 200 游戏日 / 概率 0.5：自动大盘事件 " + marketStarts.ToString()
            + " 次（要求 0），自动个股 / 板块事件 " + otherStarts.ToString() + " 次；同时生效 "
            + ExchangeStore.ActiveMarketEvents().Count.ToString() + " 个");
    }

    /// <summary>
    /// ③④⑤⑥ 玩家手动触发大盘事件（`ExchangeStore.TriggerMarketWideEvent`，
    /// 界面入口 = 「事件」页签顶部「触发大盘事件」按钮）。
    /// </summary>
    private static void TestManualMarketWide()
    {
        // ---- ③ 手动触发 ⇒ 立即出现一个大盘事件，且真的改到全市场价格 ----
        ResetCity("Probe Manual Market Wide");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        int day = ExchangeStore.CurrentDayIndex;
        List<string> ids = AssetIds();
        Dictionary<string, double> before = PricesById(ids);

        Assert(ExchangeStore.TriggerMarketWideEvent(day),
            "③ 玩家手动触发大盘事件必须成功（状态：" + ExchangeStore.BuildSnapshot().StatusMessage + "）");

        List<ActiveMarketEvent> active = ExchangeStore.ActiveMarketEvents();
        ActiveMarketEvent marketWide = null;
        for (int i = 0; i < active.Count; i++)
        {
            if (string.Equals(active[i].Scope, MarketEventScope.Market, StringComparison.Ordinal))
            {
                marketWide = active[i];
            }
        }

        Assert(active.Count == 1 && marketWide != null,
            "③ 手动触发后必须立即出现**一个**大盘级活动事件（实测 " + active.Count.ToString() + " 条）");

        int moved = 0;
        for (int i = 0; i < ids.Count; i++)
        {
            double now = PriceOf(ids[i]);
            if (Math.Abs(now - before[ids[i]]) > 1e-9d)
            {
                moved += 1;
            }
        }

        Assert(moved == ids.Count,
            "③ 大盘事件必须真的改到**全市场**每个标的的价格（实测 " + moved.ToString()
                + " / " + ids.Count.ToString() + "）");
        Assert(marketWide.AppliedImpact * marketWide.Direction > 0d,
            "③ 冲击方向必须与事件方向一致（方向 " + marketWide.Direction.ToString() + "，累计冲击 "
                + marketWide.AppliedImpact.ToString("0.####") + "）");
        string status = ExchangeStore.BuildSnapshot().StatusMessage;
        Assert(status != null && status.Contains(marketWide.Name) && status.Contains("%")
                && (status.Contains("利好") || status.Contains("利空")),
            "③ 状态提示必须含事件名 + 方向 + 幅度（实测：" + (status ?? "null") + "）");
        Console.WriteLine("  [event-probe ③] 手动触发「" + marketWide.Name + "」（" + marketWide.Scope + "，"
            + (marketWide.Direction >= 0 ? "利好 +" : "利空 ") + marketWide.MagnitudePercent.ToString("0.#")
            + "%）：全市场 " + moved.ToString() + " / " + ids.Count.ToString() + " 个标的价格立即变动；状态提示「"
            + (status ?? string.Empty) + "」");

        // ---- ④ 已有 64 个活动事件 ⇒ 第 65 个被拒并给出原因 ----
        ResetCity("Probe Manual Market Wide Cap");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        int seeded = 0;
        for (int i = 0; i < MarketEventState.kMaxActive; i++)
        {
            if (ExchangeStore.TriggerCustomMarketEvent(
                    "market", string.Empty, 1, 1d, 2, "占位" + i.ToString(), "Seed" + i.ToString(), 0))
            {
                seeded += 1;
            }
        }

        Assert(seeded == MarketEventState.kMaxActive,
            "④ 前置：64 个活动事件必须全部生效（实测 " + seeded.ToString() + "）");

        bool cappedRejected = ExchangeStore.TriggerMarketWideEvent(ExchangeStore.CurrentDayIndex);
        string capStatus = ExchangeStore.BuildSnapshot().StatusMessage;
        Assert(!cappedRejected,
            "④ 已有 64 个活动事件时手动触发必须被拒（实测返回 " + cappedRejected.ToString() + "）");
        Assert(capStatus != null && capStatus.Contains("上限"),
            "④ 被拒必须给出原因（实测：" + (capStatus ?? "null") + "）");
        Console.WriteLine("  [event-probe ④] 64 个活动事件在场：手动触发被拒，原因「" + (capStatus ?? string.Empty) + "」");

        // ---- ⑤ 连续手动触发 5 次 ⇒ 5 个全部生效（不受去重影响）----
        ResetCity("Probe Manual Market Wide Five");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        int fiveDay = ExchangeStore.CurrentDayIndex;
        int triggered = 0;
        for (int i = 0; i < 5; i++)
        {
            if (ExchangeStore.TriggerMarketWideEvent(fiveDay))
            {
                triggered += 1;
            }
        }

        Assert(triggered == 5,
            "⑤ 连续手动触发 5 次必须全部成功（实测 " + triggered.ToString() + " / 5）");

        List<ActiveMarketEvent> five = ExchangeStore.ActiveMarketEvents();
        int fiveApplied = 0;
        for (int i = 0; i < five.Count; i++)
        {
            if (Math.Abs(five[i].AppliedImpact) > 1e-9d)
            {
                fiveApplied += 1;
            }
        }

        Assert(five.Count == 5 && fiveApplied == 5,
            "⑤ 5 个大盘事件必须同时存在且全部改到价格（在册 " + five.Count.ToString()
                + " 条 / 生效 " + fiveApplied.ToString() + " 条）");

        // ---- ⑥ 存档往返后手动触发的事件保留 ----
        List<ActiveMarketEvent> beforeSave = ExchangeStore.ActiveMarketEvents();
        ExchangeStore.ImportState(ExchangeStore.ExportState());
        List<ActiveMarketEvent> afterSave = ExchangeStore.ActiveMarketEvents();

        bool kept = afterSave.Count == beforeSave.Count;
        for (int i = 0; i < beforeSave.Count && kept; i++)
        {
            kept = string.Equals(beforeSave[i].DefinitionId, afterSave[i].DefinitionId, StringComparison.Ordinal)
                && string.Equals(beforeSave[i].Scope, MarketEventScope.Market, StringComparison.Ordinal)
                && string.Equals(beforeSave[i].Scope, afterSave[i].Scope, StringComparison.Ordinal)
                && beforeSave[i].Direction == afterSave[i].Direction
                && beforeSave[i].StartDay == afterSave[i].StartDay
                && beforeSave[i].EndDay == afterSave[i].EndDay
                && Math.Abs(beforeSave[i].MagnitudePercent - afterSave[i].MagnitudePercent) < 1e-9d;
        }

        Assert(kept && afterSave.Count == 5,
            "⑥ 存档往返后手动触发的大盘事件必须保留（" + beforeSave.Count.ToString()
                + " → " + afterSave.Count.ToString() + " 条）");
        Console.WriteLine("  [event-probe ⑤⑥] 连续手动触发 5 次全部生效；存档往返后仍为 "
            + afterSave.Count.ToString() + " 条");
    }

    /// <summary>全市场标的 id（快照顺序）。</summary>
    private static List<string> AssetIds()
    {
        List<string> ids = new List<string>();
        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            ids.Add(snapshot.Assets[i].Id);
        }

        return ids;
    }

    /// <summary>全市场标的 id → 价格（触发前拍一张照，用来验"真的改到全市场价格"）。</summary>
    private static Dictionary<string, double> PricesById(List<string> ids)
    {
        Dictionary<string, double> prices = new Dictionary<string, double>();
        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            prices[snapshot.Assets[i].Id] = snapshot.Assets[i].Price;
        }

        for (int i = 0; i < ids.Count; i++)
        {
            if (!prices.ContainsKey(ids[i]))
            {
                prices[ids[i]] = 0d;
            }
        }

        return prices;
    }

    /// <summary>把活动列表里"新出现的事件"按 (定义|名称|起始日|目标) 去重后按作用域计数。</summary>
    private static void CollectStarts(HashSet<string> seen, ref int marketStarts, ref int otherStarts)
    {
        List<ActiveMarketEvent> active = ExchangeStore.ActiveMarketEvents();
        for (int i = 0; i < active.Count; i++)
        {
            ActiveMarketEvent item = active[i];
            string key = (item.DefinitionId ?? string.Empty) + "|" + (item.Name ?? string.Empty)
                + "|" + item.StartDay.ToString() + "|" + (item.TargetId ?? string.Empty);
            if (!seen.Add(key))
            {
                continue;
            }

            if (string.Equals(item.Scope, MarketEventScope.Market, StringComparison.Ordinal))
            {
                marketStarts += 1;
            }
            else
            {
                otherStarts += 1;
            }
        }
    }

    // =====================================================================
    // ② 活动事件数可以超过 6
    // =====================================================================

    /// <summary>② 构造 10 个活动事件 ⇒ 全部生效（原来 kMaxActive = 6 会砍掉 4 个）。</summary>
    private static void TestMoreThanSixActiveEvents()
    {
        ResetCity("Probe Ten Events");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);

        int triggered = 0;
        for (int i = 0; i < 10; i++)
        {
            if (ExchangeStore.TriggerCustomMarketEvent(
                    "market", string.Empty, 1, 2d, 3, "十连" + i.ToString(), "Ten" + i.ToString(), 0))
            {
                triggered += 1;
            }
        }

        Assert(triggered == 10, "② 10 个活动事件必须全部触发（实测 " + triggered.ToString() + " / 10）");
        Assert(ExchangeStore.ActiveMarketEvents().Count == 10,
            "② 活动列表必须真的留住 10 个（实测 " + ExchangeStore.ActiveMarketEvents().Count.ToString() + "）");

        int applied = 0;
        List<ActiveMarketEvent> active = ExchangeStore.ActiveMarketEvents();
        for (int i = 0; i < active.Count; i++)
        {
            if (Math.Abs(active[i].AppliedImpact) > 1e-9d)
            {
                applied += 1;
            }
        }

        Assert(applied == 10, "② 10 个事件必须全部真的改到了价格（实测 " + applied.ToString() + "）");
        Console.WriteLine("  [event-probe ②] 10 个活动事件全部生效（触发 " + triggered.ToString()
            + " / 生效 " + applied.ToString() + "，原上限 6）");
    }

    // =====================================================================
    // ③ 同一标的叠加 3 个事件
    // =====================================================================

    /// <summary>③ 同一标的同期叠加 3 个事件 ⇒ 三个都生效，冲击累加。</summary>
    private static void TestStackingOnOneAsset()
    {
        ResetCity("Probe Stack One Asset");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        string assetId = ExchangeStore.BuildSnapshot().Assets[0].Id;
        double before = PriceOf(assetId);

        int triggered = 0;
        for (int i = 0; i < 3; i++)
        {
            if (ExchangeStore.TriggerCustomMarketEvent(
                    "asset", assetId, 1, 3d, 3, "叠加" + i.ToString(), "Stack" + i.ToString(), 0))
            {
                triggered += 1;
            }
        }

        Assert(triggered == 3,
            "③ 同一标的必须能叠加 3 个事件（原来第 2 个就被去重挡掉；实测 " + triggered.ToString() + "）");

        int hit = 0;
        List<ActiveMarketEvent> active = ExchangeStore.ActiveMarketEvents();
        for (int i = 0; i < active.Count; i++)
        {
            if (string.Equals(active[i].TargetId, assetId, StringComparison.Ordinal)
                && Math.Abs(active[i].AppliedImpact) > 1e-9d)
            {
                hit += 1;
            }
        }

        Assert(hit == 3, "③ 三个事件必须都真的改到了该标的的价格（实测 " + hit.ToString() + "）");
        Assert(PriceOf(assetId) > before,
            "③ 三个利好叠加后价格必须高于事件前（" + before.ToString("0.####") + " → "
            + PriceOf(assetId).ToString("0.####") + "）");
        Assert(ExchangeStore.ActiveMarketEvents().Count == 3,
            "③ 活动事件必须保持 3 个（实测 " + ExchangeStore.ActiveMarketEvents().Count.ToString() + "）");
        Console.WriteLine("  [event-probe ③] 同一标的叠加 3 个事件全部生效，价格 "
            + before.ToString("0.####") + " → " + PriceOf(assetId).ToString("0.####"));
    }

    // =====================================================================
    // ④ 同一类型事件重复（同一条目录事件 × 同一标的 × 3 次）
    // =====================================================================

    /// <summary>④ 同一类型事件重复触发 ⇒ 都生效（不再被去重挡掉）。</summary>
    private static void TestSameTypeRepeated()
    {
        ResetCity("Probe Same Type Repeat");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        string assetId = ExchangeStore.BuildSnapshot().Assets[0].Id;

        int triggered = 0;
        for (int i = 0; i < 3; i++)
        {
            if (ExchangeStore.TriggerMarketEvent("order_surge", assetId, 0))
            {
                triggered += 1;
            }
        }

        Assert(triggered == 3,
            "④ 同一条目录事件重复 3 次必须全部触发（实测 " + triggered.ToString() + "）");

        int sameType = 0;
        int applied = 0;
        List<ActiveMarketEvent> active = ExchangeStore.ActiveMarketEvents();
        for (int i = 0; i < active.Count; i++)
        {
            if (string.Equals(active[i].DefinitionId, "order_surge", StringComparison.Ordinal)
                && string.Equals(active[i].TargetId, assetId, StringComparison.Ordinal))
            {
                sameType += 1;
                if (Math.Abs(active[i].AppliedImpact) > 1e-9d)
                {
                    applied += 1;
                }
            }
        }

        Assert(sameType == 3, "④ 同一类型 × 同一标的必须同时存在 3 条（实测 " + sameType.ToString() + "）");
        Assert(applied == 3, "④ 3 条重复事件必须都真的改到了价格（实测 " + applied.ToString() + "）");
        Console.WriteLine("  [event-probe ④] 同类型 order_surge × 同一标的 × 3 次：全部在册（" + sameType.ToString()
            + " 条）且全部生效（" + applied.ToString() + " 条）");
    }

    // =====================================================================
    // ⑤ 叠加冲击夹在 ±0.5
    // =====================================================================

    /// <summary>
    /// ⑤ 物理夹子：12 个 −18% 事件叠在同一标的（原始需求里的"−180%"极端场景）
    /// ⇒ 累计 EventImpact 必须被夹在 ±<see cref="MarketEventRules.kMaxStackedImpact"/> 内，价格不得穿透 0。
    /// </summary>
    private static void TestStackedImpactClamp()
    {
        // —— 纯函数口径（先钉死夹子本身）——
        bool capped;
        double share = MarketEventRules.ClampStackedShare(0d, -5d, out capped);
        Assert(!capped && Math.Abs(share + 5d) < 1e-9d,
            "⑤ 没有冲击时 −5% 份额必须原样放行（实测 " + share.ToString("0.####") + "%）");
        share = MarketEventRules.ClampStackedShare(-0.49d, -18d, out capped);
        Assert(capped && Math.Abs(share + 1d) < 1e-6d,
            "⑤ 只剩 1% 额度时必须把 −18% 夹成 −1%（实测 " + share.ToString("0.####") + "%）");
        share = MarketEventRules.ClampStackedShare(-0.5d, -18d, out capped);
        Assert(capped && share == 0d,
            "⑤ 已顶在 −50% 时份额必须完全不再施加（实测 " + share.ToString("0.####") + "%）");
        share = MarketEventRules.ClampStackedShare(0d, 5d, out capped);
        Assert(!capped && Math.Abs(share - 5d) < 1e-9d,
            "⑤ 反方向（利好）必须有独立额度（实测 " + share.ToString("0.####") + "%）");

        // —— 产品路径口径 ——
        ResetCity("Probe Stack Clamp");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        string assetId = ExchangeStore.BuildSnapshot().Assets[0].Id;
        int triggered = 0;
        for (int i = 0; i < 12; i++)
        {
            if (ExchangeStore.TriggerCustomMarketEvent(
                    "asset", assetId, -1, 18d, 5, "暴跌" + i.ToString(), "Crash" + i.ToString(), 0))
            {
                triggered += 1;
            }
        }

        Assert(triggered == 12, "⑤ 前置：12 个 −18% 事件必须全部允许叠加（实测 " + triggered.ToString() + "）");

        double worstImpact = 0d;
        double lowestPrice = double.MaxValue;
        for (int tick = 1; tick <= 96; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick));
            double impact = EventImpactOf(assetId);
            if (Math.Abs(impact) > Math.Abs(worstImpact))
            {
                worstImpact = impact;
            }

            double price = PriceOf(assetId);
            if (price < lowestPrice)
            {
                lowestPrice = price;
            }
        }

        Assert(Math.Abs(worstImpact) <= MarketEventRules.kMaxStackedImpact + 1e-6d,
            "⑤ 累计冲击必须夹在 ±50% 内（实测 " + worstImpact.ToString("0.####") + "）");
        Assert(worstImpact < -0.2d,
            "⑤ 夹子必须真的在夹（12 × −18% 的累计冲击实测 " + worstImpact.ToString("0.####") + "）");
        Assert(lowestPrice > 0d,
            "⑤ 价格不得被叠穿到 0 及以下（实测最低 " + lowestPrice.ToString("0.####") + "）");
        Console.WriteLine("  [event-probe ⑤] 12 × −18% 叠加：累计冲击最低 " + worstImpact.ToString("0.####")
            + "（夹子 " + (MarketEventRules.kMaxStackedImpact * 100d).ToString("0.#") + "%），最低价 "
            + lowestPrice.ToString("0.####") + " 元");
    }

    // =====================================================================
    // ⑥ 64 个活动事件：不崩、不死循环
    // =====================================================================

    /// <summary>⑥ 64 个活动事件全部生效；第 65 个被安全上限拒绝；连跑 64 拍不崩不死循环。</summary>
    private static void TestSixtyFourEvents()
    {
        Assert(MarketEventState.kMaxActive == 64,
            "⑥ 活动事件安全上限必须是 64（原为 6；实测 " + MarketEventState.kMaxActive.ToString() + "）");

        ResetCity("Probe SixtyFour Active");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);

        int triggered = 0;
        for (int i = 0; i < MarketEventState.kMaxActive + 1; i++)
        {
            if (ExchangeStore.TriggerCustomMarketEvent(
                    "market", string.Empty, 1, 1d, 2, "洪" + i.ToString(), "Flood" + i.ToString(), 0))
            {
                triggered += 1;
            }
        }

        Assert(triggered == MarketEventState.kMaxActive,
            "⑥ 64 个事件必须全部生效、第 65 个被安全上限拒绝（实测 " + triggered.ToString() + "）");
        Assert(ExchangeStore.ActiveMarketEvents().Count == MarketEventState.kMaxActive,
            "⑥ 活动列表必须是 64 个（实测 " + ExchangeStore.ActiveMarketEvents().Count.ToString() + "）");

        Stopwatch watch = Stopwatch.StartNew();
        for (int tick = 1; tick <= 64; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick));
        }

        watch.Stop();
        Assert(watch.ElapsedMilliseconds < 120000,
            "⑥ 64 个活动事件连续 64 拍必须跑完、不死循环（实测 " + watch.ElapsedMilliseconds.ToString() + " ms）");
        Assert(ExchangeStore.ActiveMarketEvents().Count <= MarketEventState.kMaxActive,
            "⑥ 活动事件数不得越过安全上限（实测 "
            + ExchangeStore.ActiveMarketEvents().Count.ToString() + "）");

        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        bool healthy = true;
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            AssetQuote quote = snapshot.Assets[i];
            if (!(quote.Price > 0d) || double.IsNaN(quote.Price) || double.IsInfinity(quote.Price)
                || double.IsNaN(quote.EventImpact) || double.IsInfinity(quote.EventImpact))
            {
                healthy = false;
                break;
            }
        }

        Assert(healthy, "⑥ 64 个事件下所有标的价格 / 冲击必须是有限正数");
        Console.WriteLine("  [event-probe ⑥] 64 个活动事件（第 65 个被安全上限拒绝），连续 64 拍耗时 "
            + watch.ElapsedMilliseconds.ToString() + " ms，所有标的价格 / 冲击均为有限正数");
    }

    // =====================================================================
    // ⑦ 每拍耗时：6 vs 64
    // =====================================================================

    /// <summary>
    /// ⑦ 实测每拍耗时（6 / 64 个活动事件，外加 0 个的基线）。
    /// 组内一半利好一半利空 ⇒ 净冲击≈0，避开 ±50% 夹子，让每个事件每拍都真的在改价。
    /// 只报告倍数，不在 >3 倍时判失败（按玩家要求：超了给优化建议，不强行优化）。
    /// </summary>
    private static void TestPerTickCost()
    {
        long baselineMs;
        double maxBaseline;
        double perTickBaseline = MeasurePerTick(0, out baselineMs, out maxBaseline);
        long sixMs;
        double maxSix;
        double perTickSix = MeasurePerTick(6, out sixMs, out maxSix);
        long sixtyFourMs;
        double maxSixtyFour;
        double perTickSixtyFour = MeasurePerTick(64, out sixtyFourMs, out maxSixtyFour);

        double ratio = perTickSix > 0d ? perTickSixtyFour / perTickSix : 0d;
        double baselineRatio = perTickBaseline > 0d ? perTickSixtyFour / perTickBaseline : 0d;
        Console.WriteLine("[event-perf] 每拍耗时（600 拍均值 / 最慢一拍）：0 个 = "
            + perTickBaseline.ToString("0.000") + " ms / " + maxBaseline.ToString("0.000")
            + " ms；6 个 = " + perTickSix.ToString("0.000") + " ms / " + maxSix.ToString("0.000")
            + " ms；64 个 = " + perTickSixtyFour.ToString("0.000") + " ms / "
            + maxSixtyFour.ToString("0.000") + " ms");
        Console.WriteLine("[event-perf] 64 vs 6 = " + ratio.ToString("0.00") + " 倍；64 vs 0 = "
            + baselineRatio.ToString("0.00") + " 倍；每多一个活动事件 ≈ 每拍 +"
            + (((perTickSixtyFour - perTickSix) / 58d) * 1000d).ToString("0.0") + " µs（64 个总计 "
            + sixtyFourMs.ToString() + " ms / 600 拍，6 个总计 " + sixMs.ToString() + " ms）");
        if (ratio > 3d)
        {
            Console.WriteLine("[event-perf] ⚠️ 超过 3 倍（按玩家要求：只报告 + 给建议，不强行优化）——"
                + "① ReapplyActiveEvents 里按到期日分桶，避免每拍全表扫描；"
                + "② ApplyEventToMarket 内对 market 作用域缓存可交易标的 id 列表；"
                + "③ 同拍多个事件的 RefreshMarketIndex 合并到拍末只刷一次；"
                + "④ 每标的的 ModDiagnostics 诊断串（5 次 ToString + 拼接）与施加同频，建议加 Enabled 门闩。");
        }

        Assert(perTickSix > 0d && perTickSixtyFour > 0d && !double.IsNaN(ratio) && ratio > 0d,
            "⑦ 每拍耗时必须可测（6 个 = " + perTickSix.ToString("0.000") + " ms，64 个 = "
            + perTickSixtyFour.ToString("0.000") + " ms，倍数 " + ratio.ToString("0.00") + "）");
        Assert(perTickSixtyFour < 1000d,
            "⑦ 64 个活动事件下每拍必须仍在毫秒级（实测 " + perTickSixtyFour.ToString("0.000") + " ms）");
    }

    private static double MeasurePerTick(int eventCount, out long totalMs, out double maxMs)
    {
        ResetCity("Probe Perf " + eventCount.ToString());
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);

        for (int i = 0; i < eventCount; i++)
        {
            ExchangeStore.TriggerCustomMarketEvent(
                "market", string.Empty, i % 2 == 0 ? 1 : -1, 5d, 365,
                "压测" + i.ToString(), "Perf" + i.ToString(), 0);
        }

        const int kTicks = 600;
        for (int tick = 1; tick <= 16; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick));   // 预热
        }

        maxMs = 0d;
        Stopwatch watch = Stopwatch.StartNew();
        for (int tick = 17; tick < 17 + kTicks; tick++)
        {
            Stopwatch one = Stopwatch.StartNew();
            ExchangeStore.ApplyCityTick(CreateMetrics(tick));
            one.Stop();
            if (one.Elapsed.TotalMilliseconds > maxMs)
            {
                maxMs = one.Elapsed.TotalMilliseconds;
            }
        }

        watch.Stop();
        totalMs = watch.ElapsedMilliseconds;
        return (double)watch.ElapsedMilliseconds / kTicks;
    }

    // =====================================================================
    // ⑧ 存档往返后活动事件全部保留
    // =====================================================================

    /// <summary>⑧ 10 条混合作用域的事件，存档往返后必须逐条保留（定义 / 作用域 / 标的 / 时长 / 幅度）。</summary>
    private static void TestSaveRoundTrip()
    {
        ResetCity("Probe Event Save Round Trip");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        string assetId = ExchangeStore.BuildSnapshot().Assets[0].Id;

        int triggered = 0;
        triggered += ExchangeStore.TriggerCustomMarketEvent("market", string.Empty, 1, 2d, 3, "存大盘", "SaveM", 5) ? 1 : 0;
        triggered += ExchangeStore.TriggerCustomMarketEvent("sector", "Industry", -1, 2d, 3, "存板块", "SaveS", 5) ? 1 : 0;
        for (int i = 0; i < 8; i++)
        {
            triggered += ExchangeStore.TriggerCustomMarketEvent(
                "asset", assetId, i % 2 == 0 ? 1 : -1, 1d, 3, "存个股" + i.ToString(), "SaveA" + i.ToString(), 5) ? 1 : 0;
        }

        Assert(triggered == 10, "⑧ 前置：10 条混合作用域事件必须全部生效（实测 " + triggered.ToString() + "）");

        List<ActiveMarketEvent> before = ExchangeStore.ActiveMarketEvents();
        ExchangeStore.ImportState(ExchangeStore.ExportState());
        List<ActiveMarketEvent> after = ExchangeStore.ActiveMarketEvents();

        Assert(after.Count == before.Count,
            "⑧ 存档往返后活动事件数量必须一致（" + before.Count.ToString() + " → " + after.Count.ToString() + "）");

        bool identical = true;
        for (int i = 0; i < before.Count && i < after.Count; i++)
        {
            ActiveMarketEvent a = before[i];
            ActiveMarketEvent b = after[i];
            if (!string.Equals(a.DefinitionId, b.DefinitionId, StringComparison.Ordinal)
                || !string.Equals(a.Scope, b.Scope, StringComparison.Ordinal)
                || !string.Equals(a.TargetId, b.TargetId, StringComparison.Ordinal)
                || a.Direction != b.Direction
                || a.StartDay != b.StartDay
                || a.EndDay != b.EndDay
                || Math.Abs(a.MagnitudePercent - b.MagnitudePercent) > 1e-9d)
            {
                identical = false;
                break;
            }
        }

        Assert(identical, "⑧ 存档往返后每条事件的定义 / 作用域 / 标的 / 起止日 / 幅度必须逐条一致");
        Assert(ExchangeStore.ActiveMarketEvents().Count == 10,
            "⑧ 往返后活动事件必须仍是 10 条（实测 "
            + ExchangeStore.ActiveMarketEvents().Count.ToString() + "）");
        Console.WriteLine("  [event-probe ⑧] 存档往返：" + before.Count.ToString() + " 条活动事件逐条保留（定义 / 作用域 / 标的 / 起止日 / 幅度）");
    }

    // =====================================================================
    // ⑨ 事件正常到期消退（不因解除限制而永久堆积）
    // =====================================================================

    /// <summary>⑨ 到期事件必须被清出活动列表，冲击必须消退回 0。</summary>
    private static void TestExpiryStillPrunes()
    {
        ResetCity("Probe Expire");
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        string assetId = ExchangeStore.BuildSnapshot().Assets[0].Id;

        for (int i = 0; i < 5; i++)
        {
            ExchangeStore.TriggerCustomMarketEvent(
                "market", string.Empty, 1, 2d, 2, "到期" + i.ToString(), "Expire" + i.ToString(), 0);
        }

        Assert(ExchangeStore.ActiveMarketEvents().Count == 5,
            "⑨ 前置：5 个 2 日事件必须全部生效（实测 "
            + ExchangeStore.ActiveMarketEvents().Count.ToString() + "）");

        for (int tick = 1; tick <= 200; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick));
        }

        Assert(ExchangeStore.ActiveMarketEvents().Count == 0,
            "⑨ 到期事件必须被清出活动列表（实测 "
            + ExchangeStore.ActiveMarketEvents().Count.ToString() + " 条残留）");
        double residual = Math.Abs(EventImpactOf(assetId));
        Assert(residual < 0.01d,
            "⑨ 到期后事件冲击必须消退回 0（实测 " + residual.ToString("0.####") + "）");
        Console.WriteLine("  [event-probe ⑨] 5 个 2 日事件到期后活动列表清零，残留冲击 " + residual.ToString("0.####"));
    }

    // =====================================================================
    // 公共设施（与 DomainSmokeTests 同口径，避免共享私有成员）
    // =====================================================================

    private static void ResetCity(string cityName)
    {
        ExchangeStore.ResetAll(100000000d);
        ExchangeStore.SetCityName(cityName);
        ExchangeStore.SetPriceLimitPercent(0d);
        ExchangeStore.ApplyCityTick(CreateMetrics(0));
    }

    private static CityMetrics CreateMetrics(int tick)
    {
        CityMetrics metrics = new CityMetrics();
        metrics.TickIndex = tick;
        metrics.DayIndex = tick / 8;
        metrics.Population = 25000;
        metrics.UnemploymentRate = 0.065d;
        metrics.HomelessnessRate = 0.012d;
        metrics.HouseholdWealth = 18000d;
        metrics.CommercialTaxableIncome = 10000d;
        metrics.IndustrialTaxableIncome = 10000d;
        metrics.OfficeTaxableIncome = 10000d;
        metrics.TouristCount = 1100d;
        metrics.Trade = 15000d;
        metrics.Income = 90000d;
        metrics.Expense = 85000d;
        metrics.Treasury = 500000L;
        metrics.OfficeBuildingCount = 3;
        metrics.Liquidity = 0.6d + Math.Min(1d, 3 / 8d) * 0.4d;
        return metrics;
    }

    private static double PriceOf(string assetId)
    {
        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            if (string.Equals(snapshot.Assets[i].Id, assetId, StringComparison.Ordinal))
            {
                return snapshot.Assets[i].Price;
            }
        }

        return 0d;
    }

    private static double EventImpactOf(string assetId)
    {
        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            if (string.Equals(snapshot.Assets[i].Id, assetId, StringComparison.Ordinal))
            {
                return snapshot.Assets[i].EventImpact;
            }
        }

        return 0d;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }

        s_Passed += 1;
    }
}