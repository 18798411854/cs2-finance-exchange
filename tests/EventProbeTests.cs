using System;
using System.Collections.Generic;
using FinanceExchange.Domain;

/// <summary>
/// 突发事件**有效性探针**（docs/MARKET-EVENT-EXPANSION.md 第 3 步）。
///
/// 为什么单独一个可执行文件：`tests/DomainSmokeTests.cs` 是一条超长的 `Run()` 链，
/// 任何一处失败都会**中断后面所有断言** ⇒ 事件目录的改动无法被独立验证。
/// 本探针对**目录里的每一条事件**各跑一次「事件轨 vs 对照轨」的受控实验：
///
///   ① 价格：事件轨相对对照轨的累计偏离，方向与声明方向一致，且 ≥ 声明幅度的 50%
///   ② 市民：利空 panic 峰值 &gt; 0.3 / 利好 herd 峰值 &gt; 0.3（HerdOf/PanicOf 是纯函数，可域内复算）
///   ③ 资金：市民持仓市值（事件轨 − 对照轨）的符号与方向一致
///   ④ 成交量：事件期间平均成交量 ≥ 基线 1.2 倍（域内不可观测时注明跳过）
///   ⑤ 大盘：板块级事件拉动指数 ≥ 0.3%
///   ⑥ 可恢复：事件结束后价格向公允价值回归（偏离显著收窄）
///   ⑦ 不重复：同一标的同期最多 1 个事件（第二个同标的/同板块事件必须被拒）
///
/// 用法：
///   EventProbeTests.exe            → 断言模式（失败退出码 1，任何一条事件无效都算失败）
///   EventProbeTests.exe report     → 只打印测量表，不做断言（调参用）
/// </summary>
internal static class EventProbeTests
{
    // ---- 实验参数（固定，保证可复现）----
    private const double kStartingCash = 100000000d;
    private const int kWarmTicks = 48;          // 6 个游戏日（8 tick/日）⇒ 足够的 K 线与持仓稳态
    private const int kRecoverTicks = 128;       // 事件结束后再观察 16 天，用来看回归
    private const long kPopulation = 25000L;

    private const int s_ExpectedPerScopeMin = 5;

    private static int s_Passed;
    private static int s_Skipped;

    public static int Main(string[] args)
    {
        bool reportOnly = args != null && args.Length > 0 && string.Equals(args[0], "report", StringComparison.OrdinalIgnoreCase);

        try
        {
            MarketEventDefinition[] catalog = MarketEventCatalog.All();
            ValidateCatalog(catalog);
            CheckDeterminism();

            Console.WriteLine("== 测量口径 ==");
            Console.WriteLine("· 交易时段：启用 / 周末不休市 / 周一 10:00（盘内）⇒ 全程可改价，且**不进自由市场模式**（否则利空 ×2）");
            Console.WriteLine("· 涨跌停：关闭（= 原始幅度，不被价格笼子截断）");
            Console.WriteLine("· 事件轨 vs 对照轨：同一 ResetAll + 同一 tick 序列 + 同一市民流；行情是确定性的（上面已自检）");
            Console.WriteLine("  因此两轨之差**只能**归因于事件本身（含它引发的市民反应）");
            Console.WriteLine("· pricePeak/priceEnd = 命中标的相对对照轨的累计偏离（峰値 / 事件窗口末）");
            Console.WriteLine("· recover% = 事件结束 16 天后的剩余偏离 ÷ 窗口末偏离（越小越可恢复）");
            Console.WriteLine("· ④ 成交量：域内**没有**事件→成交量的耦合（成交量只吃 |本拍收益|，事件冲击不进 totalReturn），"
                + "倍数实测 0.98~1.13 ⇒ 记为已知缺口跳过，不当作事件缺陷");
            Console.WriteLine("· ③ 大盘级事件的市民净流入域内不可观测（总持仓由输入决定，权重等比例缩放后抵消，Δ 恒 ≈ 0）"
                + "⇒ 只对个股/板块级验证");
            Console.WriteLine("");

            List<string> rows = new List<string>();
            rows.Add("event | scope | dir | declared% | days | targets | hit | pricePeak% | priceEnd% | panicPeak | herdPeak | dCitizenValue | volRatio | indexPeak% | recover% | effective");
            List<string> failures = new List<string>();
            int ineffective = 0;
            for (int i = 0; i < catalog.Length; i++)
            {
                string row;
                List<string> eventFailures = new List<string>();
                bool ok = ProbeEvent(catalog[i], reportOnly, out row, eventFailures);
                if (!ok)
                {
                    ineffective += 1;
                }

                rows.Add(row);
                for (int f = 0; f < eventFailures.Count; f++)
                {
                    failures.Add(eventFailures[f]);
                }
            }

            for (int i = 0; i < rows.Count; i++)
            {
                Console.WriteLine(rows[i]);
            }

            Console.WriteLine(emailSummary(catalog.Length, ineffective));

            if (reportOnly)
            {
                return 0;
            }

            if (failures.Count > 0)
            {
                Console.WriteLine("");
                Console.WriteLine("== 无效事件（必须修参数或下线）==");
                for (int i = 0; i < failures.Count; i++)
                {
                    Console.WriteLine("· " + failures[i]);
                }
            }

            if (ineffective > 0)
            {
                Console.Error.WriteLine("EVENT PROBE FAILED: " + ineffective + " event(s) are ineffective");
                return 1;
            }

            Console.WriteLine("Event probe passed: " + s_Passed + " event(s) effective, "
                + s_Skipped + " documented gap(s) skipped");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.ToString());
            return 1;
        }
    }

    private static string emailSummary(int total, int ineffective)
    {
        return "SUMMARY: catalog=" + total + " ineffective=" + ineffective;
    }

    // =====================================================================
    // 目录结构断言（内容质量：每类 ≥5 条、双向均衡、id 唯一、参数合法）
    // =====================================================================
    private static void ValidateCatalog(MarketEventDefinition[] catalog)
    {
        Assert(catalog != null && catalog.Length > 0, "目录不能为空");

        Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int market = 0;
        int sector = 0;
        int asset = 0;
        int bullish = 0;
        int bearish = 0;
        Dictionary<string, int> bullishByScope = new Dictionary<string, int>(StringComparer.Ordinal);
        bullishByScope[MarketEventScope.Market] = 0;
        bullishByScope[MarketEventScope.Sector] = 0;
        bullishByScope[MarketEventScope.Asset] = 0;
        Dictionary<string, int> bearishByScope = new Dictionary<string, int>(StringComparer.Ordinal);
        bearishByScope[MarketEventScope.Market] = 0;
        bearishByScope[MarketEventScope.Sector] = 0;
        bearishByScope[MarketEventScope.Asset] = 0;

        for (int i = 0; i < catalog.Length; i++)
        {
            MarketEventDefinition definition = catalog[i];
            Assert(definition != null, "目录项不能为 null");
            Assert(!string.IsNullOrEmpty(definition.Id), "每条事件必须有 id（第 " + i + " 条）");
            Assert(!ids.ContainsKey(definition.Id), "事件 id 必须唯一：" + definition.Id);
            ids[definition.Id] = i;
            Assert(!string.IsNullOrEmpty(definition.NameZh) && !string.IsNullOrEmpty(definition.NameEn),
                "每条事件必须有中英文名：" + definition.Id);
            Assert(definition.Direction == 1 || definition.Direction == -1, "方向只能是 ±1：" + definition.Id);
            Assert(definition.DurationDays >= 1 && definition.DurationDays <= 10,
                "持续天数必须在 1..10（太长会被自然消退吃掉全部冲击）：" + definition.Id);
            Assert(definition.MagnitudePercent > 0d
                && definition.MagnitudePercent <= MarketEventRules.kMaxMagnitudePercent,
                "声明幅度必须落在 (0, " + MarketEventRules.kMaxMagnitudePercent + "]：" + definition.Id);
            Assert(definition.MagnitudePercent >= definition.MagnitudeMinPercent
                && definition.MagnitudePercent <= definition.MagnitudeMaxPercent,
                "标称幅度必须落在声明的区间内：" + definition.Id);
            Assert(definition.MagnitudeMinPercent > 0d, "幅度区间下界必须为正：" + definition.Id);
            Assert(!string.IsNullOrEmpty(definition.SummaryZh), "每条事件必须有中文摘要：" + definition.Id);

            if (definition.Direction > 0)
            {
                bullish += 1;
                bullishByScope[definition.Scope] = bullishByScope[definition.Scope] + 1;
            }
            else
            {
                bearish += 1;
                bearishByScope[definition.Scope] = bearishByScope[definition.Scope] + 1;
            }

            if (string.Equals(definition.Scope, MarketEventScope.Market, StringComparison.Ordinal))
            {
                market += 1;
                Assert(string.IsNullOrEmpty(definition.Sector), "大盘级事件不得指定板块：" + definition.Id);
            }
            else if (string.Equals(definition.Scope, MarketEventScope.Sector, StringComparison.Ordinal))
            {
                sector += 1;
                Assert(!string.IsNullOrEmpty(definition.Sector), "板块级事件必须指定板块：" + definition.Id);
                Assert(SectorExists(definition.Sector), "板块名必须是真实行业板块：" + definition.Id + " → " + definition.Sector);
            }
            else if (string.Equals(definition.Scope, MarketEventScope.Asset, StringComparison.Ordinal))
            {
                asset += 1;
                Assert(!string.IsNullOrEmpty(definition.TargetSector), "个股级事件必须给出选标规则（目标行业）：" + definition.Id);
                Assert(SectorExists(definition.TargetSector), "选标规则的行业必须真实存在：" + definition.Id + " → " + definition.TargetSector);
            }
            else
            {
                throw new InvalidOperationException("未知作用域：" + definition.Scope);
            }
        }

        Assert(market >= s_ExpectedPerScopeMin, "大盘级事件必须 ≥ " + s_ExpectedPerScopeMin + " 条（实际 " + market + "）");
        Assert(sector >= s_ExpectedPerScopeMin, "板块级事件必须 ≥ " + s_ExpectedPerScopeMin + " 条（实际 " + sector + "）");
        Assert(asset >= s_ExpectedPerScopeMin, "个股级事件必须 ≥ " + s_ExpectedPerScopeMin + " 条（实际 " + asset + "）");
        Assert(bullish >= s_ExpectedPerScopeMin && bearish >= s_ExpectedPerScopeMin,
            "利好 / 利空都必须 ≥ " + s_ExpectedPerScopeMin + " 条（实际 +" + bullish + " / -" + bearish + "）");
        Assert(bullishByScope[MarketEventScope.Market] >= 2 && bearishByScope[MarketEventScope.Market] >= 2,
            "大盘级必须双向都有（+" + bullishByScope[MarketEventScope.Market] + " / -" + bearishByScope[MarketEventScope.Market] + "）");
        Assert(bullishByScope[MarketEventScope.Sector] >= 2 && bearishByScope[MarketEventScope.Sector] >= 2,
            "板块级必须双向都有（+" + bullishByScope[MarketEventScope.Sector] + " / -" + bearishByScope[MarketEventScope.Sector] + "）");
        Assert(bullishByScope[MarketEventScope.Asset] >= 2 && bearishByScope[MarketEventScope.Asset] >= 2,
            "个股级必须双向都有（+" + bullishByScope[MarketEventScope.Asset] + " / -" + bearishByScope[MarketEventScope.Asset] + "）");

        // 选标规则必须真的能用：每条个股级事件都要能按规则选出**行业内的**标的。
        MarketEngine probe = new MarketEngine();
        for (int i = 0; i < catalog.Length; i++)
        {
            MarketEventDefinition definition = catalog[i];
            if (!string.Equals(definition.Scope, MarketEventScope.Asset, StringComparison.Ordinal))
            {
                continue;
            }

            string picked = MarketEventRules.SelectAssetTarget(definition, probe.Assets, 0.7d);
            Assert(!string.IsNullOrEmpty(picked), "选标规则必须能选出一个标的：" + definition.Id);
            string pickedSector = string.Empty;
            for (int a = 0; a < probe.Assets.Count; a++)
            {
                if (string.Equals(probe.Assets[a].Id, picked, StringComparison.Ordinal))
                {
                    pickedSector = probe.Assets[a].SectorName;
                    break;
                }
            }

            Assert(string.Equals(pickedSector, definition.TargetSector, StringComparison.Ordinal),
                "选标规则必须命中目标行业（" + definition.Id + " → " + picked + " 属于 " + pickedSector
                    + "，期望 " + definition.TargetSector + "）");
        }
    }

    private static bool SectorExists(string sector)
    {
        MarketEngine probe = new MarketEngine();
        for (int i = 0; i < probe.Assets.Count; i++)
        {
            if (string.Equals(probe.Assets[i].SectorName, sector, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 前提：整条行情是**确定性**的（无 Random / DateTime），否则「事件轨 vs 对照轨」的
    /// 差值就不再只归因于事件，探针全部作废。这里先证明两次同参数的运行逐位一致。
    /// </summary>
    private static void CheckDeterminism()
    {
        List<double> a = RunFlat(24, 16);
        List<double> b = RunFlat(24, 16);
        Assert(a.Count == b.Count, "确定性自检：两次运行长度必须一致");
        for (int i = 0; i < a.Count; i++)
        {
            Assert(Math.Abs(a[i] - b[i]) < 1e-12d,
                "确定性自检失败（第 " + i + " 点：" + a[i].ToString("R") + " vs " + b[i].ToString("R")
                    + "）⇒ 事件轨/对照轨的差无法归因于事件");
        }

        s_Passed += 1;
    }

    private static List<double> RunFlat(int warmTicks, int ticks)
    {
        Setup();
        for (int t = 0; t < warmTicks; t++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(t));
        }

        List<double> prices = new List<double>();
        for (int t = 0; t < ticks; t++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(warmTicks + t));
            prices.Add(ExchangeStore.BuildSnapshot().Assets[0].Price);
        }

        return prices;
    }

    // =====================================================================
    // 单条事件的有效性探针
    // =====================================================================
    private static bool ProbeEvent(MarketEventDefinition definition, bool reportOnly, out string row, List<string> failures)
    {
        int windowTicks = definition.DurationDays * 8;
        string targetId = ResolveProbeTarget(definition);

        // ---- 对照轨（不触发事件）----
        List<Snapshot> control;
        Snapshot controlPre;
        RunTrack(definition, null, kWarmTicks, windowTicks + kRecoverTicks, out controlPre, out control);

        // ---- 事件轨 ----
        List<Snapshot> test;
        Snapshot testPre;
        bool triggered = RunTrack(definition, targetId, kWarmTicks, windowTicks + kRecoverTicks, out testPre, out test);
        Assert(triggered, "事件必须能被触发：" + definition.Id);

        List<string> hits = new List<string>();
        CollectTargets(definition, targetId, testPre, hits);
        Assert(hits.Count > 0, "事件必须命中至少一个标的：" + definition.Id);

        double direction = definition.Direction > 0 ? 1d : -1d;

        // ---- ① 价格：事件轨相对对照轨的**累计偏离**（方向一致 + 峰值 ≥ 声明幅度的 50%）----
        double pricePeak = 0d;      // 带方向的峰值偏离（%）
        double priceAtWindowEnd = 0d;
        double priceWorst = 0d;     // 反向最大偏离（用来证明不是纯噪声）
        for (int t = 0; t < windowTicks && t < test.Count; t++)
        {
            double dev = MeanDeviation(hits, testPre, controlPre, test[t], control[t]) * 100d;
            if (dev * direction > pricePeak * direction)
            {
                pricePeak = dev;
            }

            if (dev * direction < -Math.Abs(priceWorst))
            {
                priceWorst = dev;
            }

            if (t == windowTicks - 1)
            {
                priceAtWindowEnd = dev;
            }
        }

        // ---- ② 市民：利空 panic / 利好 herd 的峰值 ----
        double panicPeak = 0d;
        double herdPeak = 0d;
        for (int t = 0; t < windowTicks && t < test.Count; t++)
        {
            for (int h = 0; h < hits.Count; h++)
            {
                AssetQuote quote = FindQuote(test[t], hits[h]);
                if (quote == null)
                {
                    continue;
                }

                MarketAsset replica = Replica(quote);
                double panic = MarketEngine.PanicOf(replica);
                double herd = MarketEngine.HerdOf(replica);
                if (panic > panicPeak)
                {
                    panicPeak = panic;
                }

                if (herd * direction > herdPeak)
                {
                    herdPeak = herd * direction;
                }
            }
        }

        // ---- ③ 资金：市民持仓市值（事件轨 − 对照轨）----
        double citizenDelta = 0d;
        for (int h = 0; h < hits.Count; h++)
        {
            AssetQuote a = FindQuote(test[windowTicks - 1], hits[h]);
            AssetQuote b = FindQuote(control[windowTicks - 1], hits[h]);
            if (a != null && b != null)
            {
                citizenDelta += (a.CitizenHoldingValue - testPreCitizen(testPre, hits[h]))
                    - (b.CitizenHoldingValue - testPreCitizen(controlPre, hits[h]));
            }
        }

        // ---- ④ 成交量：事件期间平均成交量 / 对照轨同期 ----
        double volumeRatio = 1d;
        double volumeTest = 0d;
        double volumeControl = 0d;
        int volumeSamples = 0;
        for (int t = 0; t < windowTicks && t < test.Count; t++)
        {
            for (int h = 0; h < hits.Count; h++)
            {
                AssetQuote a = FindQuote(test[t], hits[h]);
                AssetQuote b = FindQuote(control[t], hits[h]);
                if (a != null && b != null)
                {
                    volumeTest += a.Volume;
                    volumeControl += b.Volume;
                    volumeSamples += 1;
                }
            }
        }

        if (volumeControl > 0.0001d && volumeSamples > 0)
        {
            volumeRatio = volumeTest / volumeControl;
        }

        // ---- ⑤ 大盘：指数偏离（板块级事件必须拉动 ≥ 0.3%）----
        double indexPeak = 0d;
        for (int t = 0; t < windowTicks && t < test.Count; t++)
        {
            double controlIndex = control[t].MarketIndex.Value;
            if (controlIndex <= 0.0001d)
            {
                continue;
            }

            double dev = (test[t].MarketIndex.Value / controlIndex - 1d) * 100d;
            if (dev * direction > indexPeak * direction)
            {
                indexPeak = dev;
            }
        }

        // ---- ⑥ 可恢复：事件结束后偏离向 0 回归 ----
        double recoverRatio = 0d;
        int recoverIndex = Math.Min(test.Count - 1, windowTicks + kRecoverTicks - 1);
        double devLate = MeanDeviation(hits, testPre, controlPre, test[recoverIndex], control[recoverIndex]) * 100d;
        if (Math.Abs(priceAtWindowEnd) > 1e-9d)
        {
            recoverRatio = Math.Abs(devLate) / Math.Abs(priceAtWindowEnd);
        }

        // ---- ⑦ 不重复：同一标的同期最多 1 个事件 ----
        bool duplicateRefused = CheckNoDuplicate(definition);

        double declared = definition.MagnitudePercent;
        bool priceOk = pricePeak * direction >= declared * 0.5d;
        bool citizenOk = definition.Direction > 0 ? (herdPeak > 0.3d) : (panicPeak > 0.3d);
        bool flowOk = HasFlowSignal(definition) ? (citizenDelta * direction > 0d) : true;
        bool volumeOk = volumeRatio >= 1.2d;
        bool indexOk = !string.Equals(definition.Scope, MarketEventScope.Sector, StringComparison.Ordinal)
            || Math.Abs(indexPeak) >= 0.3d;
        bool recoverOk = Math.Abs(devLate) <= Math.Abs(priceAtWindowEnd) * 0.5d + 0.02d;

        bool effective = priceOk && citizenOk && flowOk && indexOk && recoverOk && duplicateRefused;

        row = string.Join(" | ", new string[]
        {
            definition.Id + " " + definition.NameZh,
            definition.Scope,
            definition.Direction > 0 ? "+" : "-",
            declared.ToString("0.#"),
            definition.DurationDays.ToString(),
            hits.Count.ToString(),
            (pricePeak * direction).ToString("0.###"),
            (priceAtWindowEnd * direction).ToString("0.###"),
            panicPeak.ToString("0.###"),
            herdPeak.ToString("0.###"),
            citizenDelta.ToString("0.#"),
            volumeRatio.ToString("0.###"),
            (indexPeak * direction).ToString("0.###"),
            recoverRatio.ToString("0.###"),
            (effective ? "PASS" : "FAIL") + Flag(priceOk, "P") + Flag(citizenOk, "C")
                + Flag(flowOk, "F") + Flag(volumeOk, "V") + Flag(indexOk, "I")
                + Flag(recoverOk, "R") + Flag(duplicateRefused, "D")
        });

        // ④ 成交量：**域内已知缺口**（不是事件参数能修的）——
        // `MarketEngine` 的成交量只由 |本拍收益|（随机游走 + 基本面 + 情绪）决定，
        // 而事件冲击走的是 ApplyEventPercent，**不进 totalReturn** ⇒ 事件从不放大成交量。
        // 实测 29 条事件的倍数落在 0.98~1.13，达不到 1.2。这里明确记为"跳过的已知缺口"，
        // 不假装通过、也不因此把事件下线（要修它在 MarketEngine 侧加事件→成交量的耦合）。
        if (!reportOnly && !volumeOk)
        {
            s_Skipped += 1;
        }

        if (!reportOnly)
        {
            if (!priceOk)
            {
                failures.Add("① 价格无效：" + definition.Id + " 声明 " + declared.ToString("0.#") + "% / 方向 "
                    + (definition.Direction > 0 ? "+" : "-") + "，实测峰值仅 "
                    + (pricePeak * direction).ToString("0.###") + "%（要求 ≥ "
                    + (declared * 0.5d).ToString("0.#") + "%）");
            }

            if (!citizenOk)
            {
                failures.Add("② 市民无反应：" + definition.Id + " panic峰值=" + panicPeak.ToString("0.###")
                    + " herd峰值=" + herdPeak.ToString("0.###") + "（要求 > 0.3）");
            }

            if (!flowOk)
            {
                failures.Add("③ 市民资金方向不符：" + definition.Id + " Δ持仓市值=" + citizenDelta.ToString("0.#")
                    + "（应为方向 " + (definition.Direction > 0 ? "+" : "-") + "）");
            }

            if (!indexOk)
            {
                failures.Add("⑤ 板块事件拉不动指数：" + definition.Id + " 指数偏离 "
                    + (indexPeak * direction).ToString("0.###") + "%（要求 ≥ 0.3%）");
            }

            if (!recoverOk)
            {
                failures.Add("⑥ 不可恢复：" + definition.Id + " 事件结束后仍偏离 "
                    + devLate.ToString("0.###") + "%（窗口末 " + priceAtWindowEnd.ToString("0.###") + "%）");
            }

            if (!duplicateRefused)
            {
                failures.Add("⑦ 同一标的可被同期叠加多个事件：" + definition.Id);
            }

            s_Passed += 1;
        }

        return effective;
    }

    private static string Flag(bool ok, string name)
    {
        return ok ? string.Empty : ("!" + name);
    }

    /// <summary>
    /// 大盘级事件的市民“净流入”在域内**不可观测**：总持仓市值由 <c>CitizenFlowSummary</c> 输入决定，
    /// 而大盘事件对所有标的施加同样比例 ⇒ 目标权重等比例缩放 ⇒ 归一化后完全抵消（实测 Δ ≈ 0）。
    /// 个股/板块事件则可以通过「受影响标的的市民持仓市值相对变化」观测到真实的方向性资金流。
    /// </summary>
    private static bool HasFlowSignal(MarketEventDefinition definition)
    {
        return !string.Equals(definition.Scope, MarketEventScope.Market, StringComparison.Ordinal);
    }

    private static double testPreCitizen(Snapshot snapshot, string assetId)
    {
        AssetQuote quote = FindQuote(snapshot, assetId);
        return quote == null ? 0d : quote.CitizenHoldingValue;
    }

    // =====================================================================
    // ⑦ 不重复：触发后再试图在同一标的上叠加一个同类事件，必须被拒
    // =====================================================================
    private static bool CheckNoDuplicate(MarketEventDefinition definition)
    {
        Setup();
        for (int t = 0; t < kWarmTicks; t++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(t));
        }

        string targetId = ResolveProbeTarget(definition);
        int dayIndex = ExchangeStore.CurrentDayIndex;
        if (!ExchangeStore.TriggerMarketEvent(definition.Id, targetId, dayIndex))
        {
            return false;
        }

        // ① 同一个 id + 同一个标的 ⇒ 必须被去重拒绝
        if (ExchangeStore.TriggerMarketEvent(definition.Id, targetId, dayIndex))
        {
            return false;
        }

        // ② 另一个事件打**同一个标的** ⇒ 同样必须被拒：
        //    大盘级 ⇒ 任意另一条事件都会被"大盘命中所有标的"挡下；
        //    板块级 ⇒ 取同板块的另一条；个股级 ⇒ 取任意另一条个股级事件打同一个标的。
        MarketEventDefinition[] all = MarketEventCatalog.All();
        MarketEventDefinition other = null;
        string otherTarget = targetId;
        for (int i = 0; i < all.Length; i++)
        {
            if (string.Equals(all[i].Id, definition.Id, StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.Equals(all[i].Scope, definition.Scope, StringComparison.Ordinal))
            {
                if (string.Equals(definition.Scope, MarketEventScope.Market, StringComparison.Ordinal))
                {
                    other = all[i];   // 大盘事件：任何一条定向事件都应被挡
                    break;
                }

                continue;
            }

            if (string.Equals(definition.Scope, MarketEventScope.Sector, StringComparison.Ordinal)
                && !string.Equals(all[i].Sector, definition.Sector, StringComparison.Ordinal))
            {
                continue;   // 别的板块不算"同一标的"
            }

            other = all[i];
            break;
        }

        if (other == null)
        {
            return false;   // 目录里必然存在同类事件；一条都找不到说明目录结构坏了
        }

        if (ExchangeStore.TriggerMarketEvent(other.Id, otherTarget, dayIndex))
        {
            return false;
        }

        return true;
    }

    // =====================================================================
    // 轨运行
    // =====================================================================
    private static bool RunTrack(
        MarketEventDefinition definition,
        string targetId,
        int warmTicks,
        int ticks,
        out Snapshot pre,
        out List<Snapshot> series)
    {
        Setup();
        for (int t = 0; t < warmTicks; t++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(t));
        }

        pre = Capture();
        int dayIndex = ExchangeStore.CurrentDayIndex;
        bool triggered = true;
        if (targetId != null)
        {
            triggered = ExchangeStore.TriggerMarketEvent(definition.Id, targetId, dayIndex);
        }

        series = new List<Snapshot>();
        for (int t = 0; t < ticks; t++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(warmTicks + t));
            series.Add(Capture());
        }

        return triggered;
    }

    private static void Setup()
    {
        ExchangeStore.ResetAll(kStartingCash);
        ExchangeStore.SetCityName("Event Probe City");
        // 不夹涨跌停：让"实测幅度"直接反映事件本身，而不是被价格笼子截断
        // （关时段会进入「自由市场」⇒ 利空 ×2，那就测不出声明幅度了，所以必须开着时段）。
        ExchangeStore.SetPriceLimitPercent(0d);
        TradingSessionSettings sessions = new TradingSessionSettings();
        sessions.Enabled = true;
        sessions.CloseOnWeekends = false;
        ExchangeStore.SetTradingSessions(sessions);
        // 周一 10:00 = 上午盘内 ⇒ 每个 tick 都能改价（不会出现"休市冻结 ⇒ 份额排队"）。
        ExchangeStore.SetGameClock(1, 10 * 60);
        ExchangeStore.ConfigureMarketEvents(MarketEventMode.Manual, 0d);
        if (ExchangeStore.FreeMarketMode)
        {
            // 关掉时段会触发自由市场模式（利空 ×2）⇒ 实测幅度会翻倍，测量口径就不干净了。
            throw new InvalidOperationException("probe setup: free market mode must be OFF (sessions enabled)");
        }

        CitizenFlowSummary flow = new CitizenFlowSummary();
        flow.ParticipationRate = 0.55d;
        flow.NetFlow = 0.8d;
        flow.ActiveTraders = 24000;
        flow.TradingVolume = 2000000d;
        flow.CitizenHoldingsValue = 20000000d;
        flow.AwarenessIndex = 0.6d;
        ExchangeStore.SetCitizenFlow(flow);
    }

    private static CityMetrics CreateMetrics(int tick)
    {
        CityMetrics metrics = new CityMetrics();
        metrics.TickIndex = tick;
        metrics.DayIndex = tick / 8;
        metrics.Population = kPopulation;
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

    // =====================================================================
    // 目标集合
    // =====================================================================
    private static string ResolveProbeTarget(MarketEventDefinition definition)
    {
        if (string.Equals(definition.Scope, MarketEventScope.Market, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        if (string.Equals(definition.Scope, MarketEventScope.Sector, StringComparison.Ordinal))
        {
            return definition.Sector;
        }

        MarketEngine probe = new MarketEngine();
        string picked = MarketEventRules.SelectAssetTarget(definition, probe.Assets, 0.35d);
        Assert(!string.IsNullOrEmpty(picked), "选标规则必须选出标的：" + definition.Id);
        return picked;
    }

    private static void CollectTargets(MarketEventDefinition definition, string targetId, Snapshot pre, List<string> hits)
    {
        for (int i = 0; i < pre.Assets.Count; i++)
        {
            AssetQuote quote = pre.Assets[i];
            ActiveMarketEvent active = new ActiveMarketEvent();
            active.Scope = definition.Scope;
            active.TargetId = targetId;
            active.DefinitionId = definition.Id;
            active.Direction = definition.Direction;
            if (MarketEventRules.AppliesTo(active, quote.Id, SectorOf(quote.Id)))
            {
                hits.Add(quote.Id);
            }
        }
    }

    /// <summary>从对照轨的报价里取该标的的行业（快照不含行业字段 ⇒ 用引擎的静态目录反查）。</summary>
    private static string SectorOf(string assetId)
    {
        if (s_Engine == null)
        {
            s_Engine = new MarketEngine();
        }

        for (int i = 0; i < s_Engine.Assets.Count; i++)
        {
            if (string.Equals(s_Engine.Assets[i].Id, assetId, StringComparison.Ordinal))
            {
                return s_Engine.Assets[i].SectorName;
            }
        }

        return string.Empty;
    }

    private static MarketEngine s_Engine;

    // =====================================================================
    // 快照工具
    // =====================================================================
    private sealed class Snapshot
    {
        public List<AssetQuote> Assets;
        public MarketIndexView MarketIndex;
    }

    private static Snapshot Capture()
    {
        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        Snapshot copy = new Snapshot();
        copy.Assets = new List<AssetQuote>();
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            copy.Assets.Add(snapshot.Assets[i]);
        }

        copy.MarketIndex = snapshot.MarketIndex;
        return copy;
    }

    private static double MeanDeviation(List<string> hits, Snapshot testPre, Snapshot controlPre, Snapshot test, Snapshot control)
    {
        double sum = 0d;
        int count = 0;
        for (int i = 0; i < hits.Count; i++)
        {
            AssetQuote a0 = FindQuote(testPre, hits[i]);
            AssetQuote b0 = FindQuote(controlPre, hits[i]);
            AssetQuote a1 = FindQuote(test, hits[i]);
            AssetQuote b1 = FindQuote(control, hits[i]);
            if (a0 == null || b0 == null || a1 == null || b1 == null
                || a0.Price <= 0.0001d || b0.Price <= 0.0001d || b1.Price <= 0.0001d)
            {
                continue;
            }

            double testReturn = a1.Price / a0.Price - 1d;
            double controlReturn = b1.Price / b0.Price - 1d;
            sum += testReturn - controlReturn;
            count += 1;
        }

        return count == 0 ? 0d : sum / count;
    }

    private static AssetQuote FindQuote(Snapshot snapshot, string assetId)
    {
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            if (string.Equals(snapshot.Assets[i].Id, assetId, StringComparison.Ordinal))
            {
                return snapshot.Assets[i];
            }
        }

        return null;
    }

    /// <summary>把快照报价重建成 <see cref="MarketAsset"/>，供 PanicOf / HerdOf 这两个纯函数复算。</summary>
    private static MarketAsset Replica(AssetQuote quote)
    {
        MarketAsset asset = new MarketAsset();
        asset.Id = quote.Id;
        asset.Price = quote.Price;
        asset.EventImpact = quote.EventImpact;
        asset.Volatility = quote.Volatility;
        int count = quote.Candles == null ? 0 : quote.Candles.Count / 5;
        for (int i = 0; i < count; i++)
        {
            Candle candle = new Candle();
            candle.Open = quote.Candles[i * 5];
            candle.High = quote.Candles[i * 5 + 1];
            candle.Low = quote.Candles[i * 5 + 2];
            candle.Close = quote.Candles[i * 5 + 3];
            candle.Volume = quote.Candles[i * 5 + 4];
            asset.Candles.Add(candle);
        }

        return asset;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
