using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using ExchangeExtension.Domain;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// READ-ONLY end-to-end probe for:
    ///   "after a stock is delisted, the Risk Warning tab does not update".
    ///
    /// It drives the REAL main-mod domain layer (ExchangeStore) and then replays the
    /// REAL mirror rules used by the sub-project (ExchangeExtension.Domain.RiskMirrorRules),
    /// so the numbers below are the numbers the panel would show.
    ///
    /// It ASSERTS, and exits non-zero when an assertion fails:
    ///   (1) ForceDelist  -> the asset STAYS in assets[] (it must not disappear)
    ///   (2) after the delisting period expires -> Delisted=true, state=4, displayState=4
    ///   (3) merger delisting -> Delisted=true while RiskState is still 0
    ///       => displayState MUST be 4 ("already delisted"), never 0 ("normal")
    ///   (4) summary buckets: every Delisted asset lands in the delisted bucket (+1),
    ///       none of them lands in "normal"
    ///   (5) a delisted row exposes exactly ONE action: restructure (重组上市)
    ///
    /// It never writes the five files owned by the other workstream
    /// (Models.cs / ExchangeStore.cs / ExchangeSnapshotWriter.cs / verify-snapshot.ps1 /
    ///  ui\src\exchange\types.ts) - it only compiles them.
    ///
    /// Usage: tests\run-delist-probe.cmd
    /// </summary>
    public static class DelistMirrorProbe
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const int kTicksPerDay = 8;

        private static int s_Tick;
        private static int s_Failures;
        private static int s_Checks;

        public static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
            }
            catch
            {
                // Console may reject the encoding in some hosts; keep going.
            }

            Console.WriteLine("=== Delist mirror probe (read-only, assertion based) ===");

            ScenarioForceDelist();
            ScenarioMergerDelist();
            ReplayMirror();

            Console.WriteLine();
            Console.WriteLine("checks=" + s_Checks.ToString(Inv) + " failures=" + s_Failures.ToString(Inv));
            if (s_Failures > 0)
            {
                Console.WriteLine("RESULT: FAIL");
                return 2;
            }

            Console.WriteLine("RESULT: PASS");
            return 0;
        }

        // ==================================================================
        // S1/S2: ForceDelist -> delisting period -> terminal delisting
        // ==================================================================

        private static void ScenarioForceDelist()
        {
            ResetWorld("Force Delist City");
            RunDays(1, 4);

            string error;
            bool a = ExchangeStore.RegisterListedCompany(
                "probe-a", "PRBA", "Probe A Co", "Probe A Co", 12.5d, 5000000d, 0.03d, out error);
            Check(a, "S1 register local listed company", "err=" + (error ?? string.Empty));
            RunDays(5, 6);

            Console.WriteLine();
            Console.WriteLine("--- S1a: BEFORE ForceDelist ---");
            ExchangeSnapshot before = ExchangeStore.BuildSnapshot();
            AssetQuote pre = Find(before, "LC_probe-a");
            Console.WriteLine("  assets[] total=" + before.Assets.Count.ToString(Inv)
                + " revision=" + before.Revision.ToString(Inv));
            Console.WriteLine("  " + Row(pre));
            Check(pre != null && !pre.Delisted && pre.RiskState == 0,
                "S1 precondition: listed and normal", Row(pre));

            Console.WriteLine();
            Console.WriteLine("--- S1b: ForceDelist(\"LC_probe-a\") ---");
            int revBefore = ExchangeStore.Revision;
            bool ok = ExchangeStore.ForceDelist("LC_probe-a", "probe force delist", out error);
            int revAfter = ExchangeStore.Revision;
            Check(ok, "S1 ForceDelist accepted", "err=" + (error ?? string.Empty));
            Check(revAfter > revBefore,
                "S1 main-mod revision bumped by ForceDelist",
                revBefore.ToString(Inv) + " -> " + revAfter.ToString(Inv));

            ExchangeSnapshot after = ExchangeStore.BuildSnapshot();
            AssetQuote post = Find(after, "LC_probe-a");
            Console.WriteLine("  assets[] total=" + after.Assets.Count.ToString(Inv)
                + " (was " + before.Assets.Count.ToString(Inv) + ")");
            Console.WriteLine("  " + Row(post) + "  displayState="
                + RiskMirrorRules.DisplayState(SafeState(post), SafeDelisted(post)).ToString(Inv));

            // (1) 标的不消失
            Check(post != null, "S1 the delisted asset STILL exists in assets[] (it must not disappear)");
            Check(after.Assets.Count == before.Assets.Count,
                "S1 assets[] count unchanged after ForceDelist",
                before.Assets.Count.ToString(Inv) + " -> " + after.Assets.Count.ToString(Inv));
            // 主模组的语义：强制退市只进整理期（真实 A 股也有整理期），不是终态。
            Check(post != null && post.RiskState == RiskMirrorRules.kStateDelisting,
                "S1 ForceDelist enters the delisting PERIOD (state 3), not the terminal state",
                Row(post));
            Check(post != null && !post.Delisted,
                "S1 during the delisting period the bottom-level Delisted flag is still false",
                Row(post));

            Console.WriteLine();
            Console.WriteLine("--- S1c: run out the delisting period (10 trading days) ---");
            AssetQuote target = post;
            int day = 7;
            for (int guard = 0; guard < 40 && target != null && target.RiskState != RiskMirrorRules.kStateDelisted; guard++)
            {
                RunDays(day, day);
                day += 1;
                target = Find(ExchangeStore.BuildSnapshot(), "LC_probe-a");
                if (target == null || guard < 3 || target.RiskState == RiskMirrorRules.kStateDelisted)
                {
                    Console.WriteLine("  day+" + (guard + 1).ToString(Inv) + ": " + Row(target));
                }
            }

            ExchangeSnapshot terminal = ExchangeStore.BuildSnapshot();
            AssetQuote done = Find(terminal, "LC_probe-a");
            Console.WriteLine("  assets[] total=" + terminal.Assets.Count.ToString(Inv));
            Console.WriteLine("  " + Row(done));
            Check(done != null, "S1 the terminally delisted asset still exists in assets[]");
            Check(done != null && done.Delisted && done.RiskState == RiskMirrorRules.kStateDelisted,
                "S1 after the period: Delisted=true and state=4 (terminal listing)",
                Row(done));
            Check(done != null && RiskMirrorRules.DisplayState(done.RiskState, done.Delisted) == RiskMirrorRules.kStateDelisted,
                "S1 displayState is 4 (rendered as delisted, not as normal)");
        }

        // ==================================================================
        // S3: merger delisting of a NORMAL listed company
        // ==================================================================

        private static void ScenarioMergerDelist()
        {
            ResetWorld("Merger Delist City");
            RunDays(1, 4);

            string error;
            bool small = ExchangeStore.RegisterListedCompany(
                "m-small", "MSML", "Merger Small", "Merger Small", 1.0d, 5000000d, 0.03d, out error);
            bool big = ExchangeStore.RegisterListedCompany(
                "m-big", "MBIG", "Merger Big", "Merger Big", 60d, 5000000d, 0.02d, out error);

            Console.WriteLine();
            Console.WriteLine("--- S2: merger delisting (ApproveMerger) ---");
            Check(small && big, "S2 register two local listed companies", "err=" + (error ?? string.Empty));

            // Proposals only; never auto-approved.
            ExchangeStore.SetMergerSettings(true, true, 5d, 30d, 2, 10, 5);
            RunDays(5, 40);

            List<MergerProposal> proposals = ExchangeStore.GetMergerProposals();
            Console.WriteLine("  pending proposals=" + proposals.Count.ToString(Inv));

            MergerProposal chosen = null;
            for (int i = 0; i < proposals.Count; i++)
            {
                AssetQuote t = Find(ExchangeStore.BuildSnapshot(), proposals[i].TargetId);
                Console.WriteLine("    proposal " + proposals[i].ProposalId + " target=" + proposals[i].TargetId
                    + " -> " + Row(t));
                if (chosen == null && t != null && t.RiskState == RiskMirrorRules.kStateNormal && !t.Delisted)
                {
                    chosen = proposals[i];
                }
            }

            if (chosen == null)
            {
                Check(false, "S2 a merger proposal targeting a NORMAL listed company exists", "none found");
                return;
            }

            string targetId = chosen.TargetId;
            Console.WriteLine("  approve: acquirer=" + chosen.AcquirerId + " target=" + targetId);

            int revBefore = ExchangeStore.Revision;
            string status = ExchangeStore.ApproveMerger(chosen.ProposalId);
            int revAfter = ExchangeStore.Revision;
            Check(status == MergerStatus.Ok, "S2 ApproveMerger returns ok", "status=" + status);
            Check(revAfter > revBefore, "S2 main-mod revision bumped by ApproveMerger",
                revBefore.ToString(Inv) + " -> " + revAfter.ToString(Inv));

            ExchangeSnapshot merged = ExchangeStore.BuildSnapshot();
            AssetQuote victim = Find(merged, targetId);
            Console.WriteLine("  assets[] total=" + merged.Assets.Count.ToString(Inv)
                + "  (target still present=" + (victim != null).ToString() + ")");
            Console.WriteLine("  " + Row(victim));
            Console.WriteLine("  displayState="
                + RiskMirrorRules.DisplayState(SafeState(victim), SafeDelisted(victim)).ToString(Inv)
                + " mergerDelisted="
                + RiskMirrorRules.IsMergerDelisted(SafeState(victim), SafeDelisted(victim)).ToString()
                + " visibleActions=["
                + string.Join(",", RiskMirrorRules.VisibleActionCodes(SafeState(victim), SafeDelisted(victim))) + "]");

            Check(victim != null, "S2 the merged-away asset still exists in assets[]");
            Check(victim != null && victim.Delisted, "S2 merger sets the bottom-level Delisted flag");
            Check(victim != null && victim.RiskState == RiskMirrorRules.kStateNormal,
                "S2 merger leaves the raw RiskState at 0 - this is exactly why the old tab showed 'Normal'",
                Row(victim));

            // ★ 核心断言：展示口径必须把它算成"已退市"，而不是"正常"。
            Check(victim != null && RiskMirrorRules.DisplayState(victim.RiskState, victim.Delisted)
                    != RiskMirrorRules.kStateNormal,
                "S2 displayState of a merger-delisted asset is NOT 0 (normal)");
            Check(victim != null && RiskMirrorRules.DisplayState(victim.RiskState, victim.Delisted)
                    == RiskMirrorRules.kStateDelisted,
                "S2 displayState of a merger-delisted asset is 4 (already delisted)");
            Check(victim != null && RiskMirrorRules.IsMergerDelisted(victim.RiskState, victim.Delisted),
                "S2 it is flagged as merger-delisted => the tab can label it 已退市（被并购）");

            // (5) 已退市行只留「重组上市」
            string[] actions = RiskMirrorRules.VisibleActionCodes(SafeState(victim), SafeDelisted(victim));
            Check(actions.Length == 1 && actions[0] == RiskMirrorRules.kActionRestructure,
                "S2 the delisted row exposes exactly one action: restructure (重组上市)",
                "[" + string.Join(",", actions) + "]");

            // The mirror is REPLACED every tick without any manual action: the merger stays delisted.
            for (int i = 0; i < 5; i++)
            {
                RunDays(41 + i, 41 + i);
            }

            AssetQuote later = Find(ExchangeStore.BuildSnapshot(), targetId);
            Console.WriteLine("  after 5 more days: " + Row(later));
            Check(later != null && later.Delisted && later.RiskState == RiskMirrorRules.kStateNormal,
                "S2 the merger delisting is persistent (still Delisted=true, RiskState=0 after 5 days)",
                Row(later));
        }

        // ==================================================================
        // Mirror replay: what the Risk Warning tab would actually show
        // ==================================================================

        private static void ReplayMirror()
        {
            Console.WriteLine();
            Console.WriteLine("--- Mirror replay: risk.assets[] rows and the summary the tab renders ---");

            ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();

            int rows = 0;
            int normal = 0;
            int st = 0;
            int starSt = 0;
            int delisting = 0;
            int delisted = 0;

            int mainDelistedFlag = 0;
            int shownAsNormalButDelisted = 0;
            int badActionRows = 0;

            Console.WriteLine("  " + Pad("id", 18) + Pad("Delisted", 10) + Pad("state", 7)
                + Pad("displayState", 14) + Pad("mergerDelisted", 16) + "visibleActions");
            Console.WriteLine("  " + new string('-', 96));

            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                AssetQuote quote = snapshot.Assets[i];
                if (quote == null)
                {
                    continue;
                }

                int displayState = RiskMirrorRules.DisplayState(quote.RiskState, quote.Delisted);
                bool mergerDelisted = RiskMirrorRules.IsMergerDelisted(quote.RiskState, quote.Delisted);
                string[] actions = RiskMirrorRules.VisibleActionCodes(quote.RiskState, quote.Delisted);

                rows += 1;
                switch (RiskMirrorRules.SummaryKey(quote.RiskState, quote.Delisted))
                {
                    case "st":
                        st += 1;
                        break;
                    case "starSt":
                        starSt += 1;
                        break;
                    case "delisting":
                        delisting += 1;
                        break;
                    case "delisted":
                        delisted += 1;
                        break;
                    default:
                        normal += 1;
                        break;
                }

                if (quote.Delisted)
                {
                    mainDelistedFlag += 1;
                    if (displayState == RiskMirrorRules.kStateNormal)
                    {
                        shownAsNormalButDelisted += 1;
                    }
                }

                if (displayState == RiskMirrorRules.kStateDelisted && !(actions.Length == 1
                        && actions[0] == RiskMirrorRules.kActionRestructure))
                {
                    badActionRows += 1;
                }

                Console.WriteLine("  " + Pad(quote.Id, 18)
                    + Pad(quote.Delisted.ToString(), 10)
                    + Pad(quote.RiskState.ToString(Inv), 7)
                    + Pad(displayState.ToString(Inv), 14)
                    + Pad(mergerDelisted.ToString(), 16)
                    + "[" + string.Join(",", actions) + "]");
            }

            Console.WriteLine();
            Console.WriteLine("  risk.assets[] rows = " + rows.ToString(Inv)
                + "  (the bridge maps EVERY asset in assets[] - nothing is filtered out)");
            Console.WriteLine("  summary: normal=" + normal.ToString(Inv)
                + " st=" + st.ToString(Inv)
                + " starSt=" + starSt.ToString(Inv)
                + " delisting=" + delisting.ToString(Inv)
                + " delisted=" + delisted.ToString(Inv));
            Console.WriteLine("  main-mod assets with Delisted=true = " + mainDelistedFlag.ToString(Inv));

            Check(rows == snapshot.Assets.Count,
                "the mirror row count equals assets[] count (delisted rows are NOT dropped)",
                rows.ToString(Inv) + " vs " + snapshot.Assets.Count.ToString(Inv));
            Check(shownAsNormalButDelisted == 0,
                "no Delisted asset is summarised as 'normal' (the reported bug)",
                shownAsNormalButDelisted.ToString(Inv));
            Check(delisted == mainDelistedFlag,
                "the 'delisted' summary bucket counts every Delisted asset (+1 per delisting)",
                delisted.ToString(Inv) + " vs " + mainDelistedFlag.ToString(Inv));
            Check(badActionRows == 0,
                "every delisted row exposes only the restructure action",
                badActionRows.ToString(Inv));
            Check(delisted >= 1, "this scenario really contains a delisted asset",
                delisted.ToString(Inv));
        }

        // ==================================================================
        // Helpers
        // ==================================================================

        private static void Check(bool condition, string what, string detail)
        {
            s_Checks += 1;
            if (condition)
            {
                Console.WriteLine("  [ok] " + what);
                return;
            }

            s_Failures += 1;
            Console.WriteLine("  [FAIL] " + what
                + (string.IsNullOrEmpty(detail) ? string.Empty : "  (" + detail + ")"));
        }

        private static void Check(bool condition, string what)
        {
            Check(condition, what, string.Empty);
        }

        private static int SafeState(AssetQuote quote)
        {
            return quote == null ? RiskMirrorRules.kStateNormal : quote.RiskState;
        }

        private static bool SafeDelisted(AssetQuote quote)
        {
            return quote != null && quote.Delisted;
        }

        private static void RunDays(int fromDay, int toDay)
        {
            for (int day = fromDay; day <= toDay; day++)
            {
                for (int t = 0; t < kTicksPerDay; t++)
                {
                    s_Tick += 1;
                    ExchangeStore.ApplyCityTick(BuildMetrics(s_Tick, day));
                }
            }
        }

        private static void ResetWorld(string cityName)
        {
            ExchangeStore.ResetAll(2000000d);
            ExchangeStore.Initialize(cityName, 2000000d);
            s_Tick = 0;
        }

        private static CityMetrics BuildMetrics(int tick, int day)
        {
            CityMetrics metrics = new CityMetrics();
            metrics.TickIndex = tick;
            metrics.DayIndex = day;
            metrics.Population = 25000L;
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
            metrics.Liquidity = 0.75d;
            metrics.BudgetMonthlyIncome = 90000d;
            metrics.BudgetMonthlyExpense = 85000d;
            metrics.DaysPerMonth = 1d;
            metrics.DaysPerYear = 12d;
            return metrics;
        }

        private static string Row(AssetQuote quote)
        {
            if (quote == null)
            {
                return "(null)";
            }

            return string.Format(
                Inv,
                "id={0} delisted={1} state={2} stateName='{3}' prefix='{4}' price={5:0.###} shares={6:0}"
                + " riskReason='{7}'",
                quote.Id,
                quote.Delisted.ToString(),
                quote.RiskState.ToString(Inv),
                quote.RiskStateName ?? string.Empty,
                quote.RiskPrefix ?? string.Empty,
                quote.Price,
                quote.Shares,
                quote.RiskReason ?? string.Empty);
        }

        private static AssetQuote Find(ExchangeSnapshot snapshot, string assetId)
        {
            if (snapshot == null || snapshot.Assets == null)
            {
                return null;
            }

            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                AssetQuote quote = snapshot.Assets[i];
                if (quote != null && string.Equals(quote.Id, assetId, StringComparison.OrdinalIgnoreCase))
                {
                    return quote;
                }
            }

            return null;
        }

        private static string Pad(string value, int width)
        {
            string text = value ?? string.Empty;
            if (text.Length >= width)
            {
                return text + " ";
            }

            return text + new string(' ', width - text.Length);
        }
    }
}
