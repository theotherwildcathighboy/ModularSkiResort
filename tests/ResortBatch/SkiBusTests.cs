// Tests for the Ski Bus Depot's pure rules:
// - SkiBusRules (the coach bill, the nearest pick, what a verdict means).
// - SkiDayRules.CheckDepot (the lodge order with the road always required, no slope-side rule, a passing hill lodge required).
// - The claim flag.
// - The ledger's bus charge.
// - SkiDepotRules: the switch, the parts of a standing depot, the off-season, the hub's row, and where the mod asks the switch.
// It is a `public static class SkiBusTests` with `Run(check)`. Program.Main calls it. Oracles are literal hand values, floats +-0.01.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;
using Rules = SkiResortMod.Systems.SkiDayRules;
using LodgeReject = SkiResortMod.Systems.SkiDayRules.LodgeReject;
using static ResortBatch.Tolerance;

namespace ResortBatch
{
    public static class SkiBusTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Bill();
            Nearest();
            Verdicts();
            Depot();
            Carless();
            Ledger();
            CoachEnd();
            Parts();
            NoLine();
            Season();
            Switch();
        }

        // A standing depot gets what it lacks, and a second load finds nothing to add.
        private static void Parts()
        {
            const string w = "bus depot parts";
            for (int m = 0; m < 16; m++)
            {
                bool depot = (m & 1) != 0, dispatch = (m & 2) != 0, vehicles = (m & 4) != 0, efficiency = (m & 8) != 0;
                SkiDepotRules.Parts missing = SkiDepotRules.Missing(depot, dispatch, vehicles, efficiency);
                s_Check((int)missing == 15 - m, w, $"case {m}: missing {missing}");
                bool Has(SkiDepotRules.Parts p, bool before) => before || (missing & p) != 0;
                s_Check(SkiDepotRules.Missing(Has(SkiDepotRules.Parts.Depot, depot), Has(SkiDepotRules.Parts.Dispatch, dispatch), Has(SkiDepotRules.Parts.Vehicles, vehicles),
                        Has(SkiDepotRules.Parts.Efficiency, efficiency)) == SkiDepotRules.Parts.None, w, $"case {m}: complete after one load");
            }
            s_Check(SkiDepotRules.Missing(false, false, true, true) == (SkiDepotRules.Parts.Depot | SkiDepotRules.Parts.Dispatch), w, "a depot of an old save has its vehicle list and efficiency");
            s_Check(SkiDepotRules.Vehicles == 10 && SkiDepotRules.RequirementName == "Bus Depot Built Req", w, "10 buses, the base game's requirement by its name");
        }

        // The hub row needs a depot, a road lodge and two looks at the stops without a line.
        private static void NoLine()
        {
            const string w = "bus depot no line";
            const int all = SkiDepotRules.NoLinePasses;
            s_Check(SkiDepotRules.NoLineRow(1, 1, all) && SkiDepotRules.NoLineRow(3, 2, all), w, "a depot, a road lodge, no line: the row");
            s_Check(!SkiDepotRules.NoLineRow(0, 1, all) && !SkiDepotRules.NoLineRow(1, 0, all) && !SkiDepotRules.NoLineRow(1, 1, all - 1), w, "no depot, no road lodge or too early: none");
            int passes = 0, shownAt = -1;
            for (int i = 1; i <= 100 && shownAt < 0; i++)
            {
                passes = SkiDepotRules.NextNoLine(passes, anyLine: false);
                if (SkiDepotRules.NoLineRow(1, 1, passes))
                    shownAt = i;
            }
            s_Check(shownAt == 40, w, $"first shown at pass 40, not {shownAt}");
            for (int i = 0; i < 1000; i++)
                passes = SkiDepotRules.NextNoLine(passes, false);
            s_Check(passes == all, w, "the count stops at its limit");
            passes = SkiDepotRules.NextNoLine(passes, anyLine: true);
            s_Check(passes == 0 && !SkiDepotRules.NoLineRow(1, 1, passes), w, "a line at a lodge clears the row at once");
        }

        // A depot that supplies the city's lines never closes. One that the resort closed in an old save opens again once, whatever the season or the setting.
        private static void Season()
        {
            const string w = "bus depot season";
            s_Check(SkiDepotRules.StaysOpen(false, false) && SkiDepotRules.StaysOpen(false, true) && SkiDepotRules.StaysOpen(true, true) && !SkiDepotRules.StaysOpen(true, false), w,
                    "open all year, or only with a tram while it takes guests");
            bool open = SkiDepotRules.StaysOpen(SkiDepotRules.DepotTakesGuests, false);
            for (int m = 0; m < 64; m++)
            {
                bool enabled = (m & 1) != 0, linked = (m & 2) != 0, known = (m & 4) != 0, off = (m & 8) != 0, due = (m & 16) != 0, work = (m & 32) != 0;
                OffSeasonRules.CloseAction Of(bool inactive, bool ours) => OffSeasonRules.ServiceActionOf(enabled, linked, known, off, false, work, due, inactive, ours, open);
                s_Check(Of(false, false) == OffSeasonRules.CloseAction.None, w, $"case {m}: an open depot stays open");
                s_Check(Of(true, false) == OffSeasonRules.CloseAction.None, w, $"case {m}: a depot the player switched off stays off");
                s_Check(Of(true, true) == OffSeasonRules.CloseAction.Open, w, $"case {m}: a depot the resort closed opens again");
            }
        }

        // The places that ask the one switch. Each source file must hold its test, or a depot would take guests again.
        private static void Switch()
        {
            const string w = "bus depot switch";
            s_Check(!SkiDepotRules.DepotTakesGuests, w, "off: no ski day starts at a depot");
            string root = Path.GetDirectoryName(typeof(SkiBusTests).Assembly.Location) ?? ".";
            while (root != null && !Directory.Exists(Path.Combine(root, "mod", "SkiResortMod", "Systems")))
                root = Path.GetDirectoryName(root);
            string Read(string f) => File.ReadAllText(Path.Combine(root ?? ".", "mod", "SkiResortMod", "Systems", f));
            foreach ((string file, string text) in new[]
            {
                ("SkiDaySystem.cs", "i < m_DepotScratch.Count && SkiDepotRules.DepotTakesGuests; i++)"),
                ("SkiGuestCounterSystem.cs", "if (!SkiDepotRules.DepotTakesGuests)"),
                ("OffSeasonStaffSystem.cs", "SkiDepotRules.StaysOpen(SkiDepotRules.DepotTakesGuests, m_TramAreas.Contains(sign))"),
                ("SkiResortHubUISystem.cs", "if (!SkiDepotRules.DepotTakesGuests)"),
                ("SkiAreaRingOverlaySystem.cs", "if (!SkiDepotRules.DepotTakesGuests)"),
            })
                s_Check(Read(file).Contains(text), w, file + " asks the switch");
            s_Check(Read("SkiDaySystem.cs").Split(new[] { "IsDepot = 1" }, StringSplitOptions.None).Length == 2, w, "one place makes a depot row of a pass, behind the switch");
        }

        // T153: the visual coach's far end (SkiBusRules.CoachEnd)
        private static void CoachEnd()
        {
            const string w = "bus coach end";
            const SkiBusRules.CoachEndKind Hill = SkiBusRules.CoachEndKind.HillLodge, Road = SkiBusRules.CoachEndKind.RoadNearHill,
                Other = SkiBusRules.CoachEndKind.OtherLodge, None = SkiBusRules.CoachEndKind.None;
            s_Check(SkiBusRules.CoachEnd(true, true, float.PositiveInfinity, true) == Hill, w, "the hill lodge has a road: it is the end (as before)");
            s_Check(SkiBusRules.CoachEnd(true, false, 120f, true) == Road, w, "a roadless hill lodge with a road 120 m away: that road, not a far lodge");
            s_Check(SkiBusRules.CoachEnd(true, false, SkiBusRules.CoachRoadRadiusM, false) == Road, w, "a road at exactly 400 m counts, also with no other lodge");
            s_Check(SkiBusRules.CoachEnd(true, false, SkiBusRules.CoachRoadRadiusM + 0.5f, true) == Other, w, "a road past 400 m: the old rule, the nearest billed lodge with a road");
            s_Check(SkiBusRules.CoachEnd(true, false, float.PositiveInfinity, false) == None && SkiBusRules.CoachEnd(true, false, float.NaN, false) == None, w,
                    "no road in reach and no lodge with a road: no coach (+inf and NaN alike)");
            s_Check(SkiBusRules.CoachEnd(false, false, 50f, true) == Other && SkiBusRules.CoachEnd(false, false, 50f, false) == None, w,
                    "no hill lodge: a road distance means nothing");
            s_Check(SkiBusRules.CoachEnd(true, false, -1f, true) == Other, w, "a negative distance is no road");
        }

        // SkiDayRules.PreferDepot: a guest without a car whose nearest lodge is beyond walking distance takes the depot in reach.
        private static void Carless()
        {
            const string w = "bus carless";
            s_Check(Rules.PreferDepot(false, 3500.0, 6000.0, 7), w, "no car, lodge 3.5 km, depot 6 km in a 7 km reach: the depot");
            s_Check(Rules.PreferDepot(false, 901.0, 2000.0, 7), w, "no car, lodge just past the walk (901 m): the depot");
            s_Check(!Rules.PreferDepot(false, Rules.WalkMaxM, 2000.0, 7), w, "no car, lodge at the walk limit (900 m): walk to the lodge");
            s_Check(!Rules.PreferDepot(true, 3500.0, 2000.0, 7), w, "with a car: the nearest target, never this rule");
            s_Check(!Rules.PreferDepot(false, 3500.0, 7001.0, 7), w, "the depot out of reach (7.001 km of 7): keep the lodge");
            s_Check(Rules.PreferDepot(false, 3500.0, 7000.0, 7), w, "the depot at the reach (7 km, inclusive): the depot");
            s_Check(!Rules.PreferDepot(false, 3500.0, double.NaN, 7) && !Rules.PreferDepot(false, 3500.0, -1.0, 7), w,
                    "no depot (NaN or negative): keep the lodge");
            s_Check(Rules.PreferDepot(false, double.PositiveInfinity, 500.0, 7), w, "no road lodge at all: the depot");
            s_Check(!Rules.PreferDepot(false, 3500.0, 13000.0, 50), w, "the reach is clamped to 12 km: a 13 km depot is out");
            // The mouse line of a depot being placed (DepotSpotOf, DepotShownM).
            s_Check(Rules.DepotSpotOf(400.0, 1) == Rules.DepotSpot.NearLodge && Rules.DepotSpotOf(Rules.WalkMaxM, 1) == Rules.DepotSpot.NearLodge, w,
                    "placing: 400 m and exactly 900 m are too near");
            s_Check(Rules.DepotSpotOf(901.0, 1) == Rules.DepotSpot.InTown && Rules.DepotSpotOf(double.PositiveInfinity, 1) == Rules.DepotSpot.InTown &&
                    Rules.DepotSpotOf(double.NaN, 1) == Rules.DepotSpot.InTown, w, "placing: past the walk, no road lodge and NaN are in town");
            s_Check(Rules.DepotSpotOf(double.PositiveInfinity, 0) == Rules.DepotSpot.NoLodge && Rules.DepotSpotOf(100.0, 0) == Rules.DepotSpot.NoLodge, w,
                    "placing: no lodge in the depot's area wins");
            s_Check(Rules.DepotShownM(424.0) == 400 && Rules.DepotShownM(426.0) == 450 && Rules.DepotShownM(900.0) == 900 && Rules.DepotShownM(3.0) == 50 &&
                    Rules.DepotShownM(double.NaN) == 0 && Rules.DepotShownM(double.PositiveInfinity) == 0, w, "placing: the distance in 50 m steps");
            // The trip to the depot is classed by its own distance: a depot 600 m from a carless home is a walk.
            s_Check(Rules.ClassOf(600.0, false, false, false) == Rules.TravelClass.Walk &&
                    Rules.ClassOf(3500.0, false, false, false) == Rules.TravelClass.NoCarFar, w,
                    "class: the depot at 600 m is Walk, the lodge at 3.5 km was NoCarFar");
        }

        private static void Bill()
        {
            const string w = "bus A";
            s_Check(SkiBusRules.BillFixedPerMonth == 1500f && SkiBusRules.BillPerKmPerMonth == 300f, w, "the constants: 1,500 + 300 per km (hubText repeats them, T22.1c)");
            s_Check(Near(SkiBusRules.MonthlyBill(7000f), 3600f, 0.01f), w, "7 km = 1,500 + 2,100");
            s_Check(Near(SkiBusRules.MonthlyBill(500f), 1650f, 0.01f), w, "0.5 km = 1,650 (a km is not rounded)");
            s_Check(Near(SkiBusRules.MonthlyBill(50000f), 16500f, 0.01f), w, "50 km = 16,500 (no cap)");
            s_Check(SkiBusRules.MonthlyBill(0f) == 1500f, w, "0 m = the fixed part");
            s_Check(SkiBusRules.MonthlyBill(-5f) == 1500f, w, "a negative distance = the fixed part");
            s_Check(SkiBusRules.MonthlyBill(float.NaN) == 1500f, w, "NaN = the fixed part");
            s_Check(SkiBusRules.MonthlyBill(float.PositiveInfinity) == 1500f, w, "+inf = the fixed part");
        }

        private static void Nearest()
        {
            const string w = "bus B";
            var none = new List<float2>();
            s_Check(SkiBusRules.NearestIndex(new float2(0f, 0f), none, out float d0) == -1 && float.IsPositiveInfinity(d0), w, "empty = -1, +inf");
            var two = new List<float2> { new float2(300f, 400f), new float2(0f, 100f) };
            s_Check(SkiBusRules.NearestIndex(new float2(0f, 0f), two, out float d1) == 1 && Near(d1, 100f, 0.01f), w, "the nearer one, 100 m");
            var tie = new List<float2> { new float2(100f, 0f), new float2(-100f, 0f) };
            s_Check(SkiBusRules.NearestIndex(new float2(0f, 0f), tie, out float d2) == 0 && Near(d2, 100f, 0.01f), w, "a tie: the first wins");
            var nan = new List<float2> { new float2(float.NaN, 0f), new float2(900f, 0f) };
            s_Check(SkiBusRules.NearestIndex(new float2(0f, 0f), nan, out float d3) == 1 && Near(d3, 900f, 0.01f), w, "a NaN position never wins");
            var inf = new List<float2> { new float2(float.PositiveInfinity, 0f) };
            s_Check(SkiBusRules.NearestIndex(new float2(0f, 0f), inf, out float d4) == -1 && float.IsPositiveInfinity(d4), w, "only an infinite position: none");
        }

        private static void Verdicts()
        {
            const string w = "bus C";
            s_Check(SkiBusRules.IsBilled(LodgeReject.None), w, "a working depot bills");
            foreach (LodgeReject v in Enum.GetValues(typeof(LodgeReject)))
            {
                if (v != LodgeReject.None)
                    s_Check(!SkiBusRules.IsBilled(v), w, v + " bills nothing");
                s_Check(SkiBusRules.CannotWork(v) == (v == LodgeReject.NoHillLodge || v == LodgeReject.NoRoad), w, v + ": the hub's depot row only for no hill lodge or no road");
            }
            s_Check((int)LodgeReject.NoHillLodge == 8, w, "LodgeReject.NoHillLodge = 8 (append only)");
            s_Check(SkiDayTiming.FlagToDepot == 128, w, "the claim's depot flag = 128");
        }

        private static Rules.LodgeFacts GoodDepot()
        {
            // IsLodgePrefab = the job's "this row is a claim target". The code never measures the depot's slope-side distance.
            return new Rules.LodgeFacts
            {
                IsLodgePrefab = true, OnLiveSign = true, Active = true, Destroyed = false, LeisureTagged = true, HasRoad = true,
                NearestRunOrStationM = float.PositiveInfinity,
            };
        }

        private static void Depot()
        {
            const string w = "bus D";
            Rules.LodgeFacts l = GoodDepot();
            s_Check(Rules.CheckDepot(l, 1) == LodgeReject.None, w, "in town, far from every run, with a hill lodge: None (IsSlopeside skipped)");
            s_Check(Rules.CheckLodge(l) == LodgeReject.NotSlopeside, w, "the same facts as a lodge would be not slope-side: the difference is the rule");
            s_Check(Rules.CheckDepot(l, 0) == LodgeReject.NoHillLodge, w, "no passing hill lodge: NoHillLodge");
            s_Check(Rules.CheckDepot(l, -1) == LodgeReject.NoHillLodge, w, "a negative count: NoHillLodge");
            l = GoodDepot(); l.HasRoad = false;
            s_Check(Rules.CheckDepot(l, 1) == LodgeReject.NoRoad, w, "no road: NoRoad");
            s_Check(Rules.CheckDepot(l, 0) == LodgeReject.NoRoad, w, "no road outranks no hill lodge");
            l = GoodDepot(); l.NoRoadNeeded = true; l.HasRoad = false;
            s_Check(Rules.CheckDepot(l, 1) == LodgeReject.NoRoad, w, "NoRoadNeeded never excuses a depot: it needs its own road");
            l = GoodDepot(); l.LeisureTagged = false;
            s_Check(Rules.CheckDepot(l, 1) == LodgeReject.None, w, "a depot without a leisure tag works: ResortParkRulesSystem removes the tag from every depot");
            s_Check(Rules.CheckDepot(l, 0) == LodgeReject.NoHillLodge, w, "without a tag the other checks still count");
            l = GoodDepot(); l.IsLodgePrefab = false; l.Destroyed = true;
            s_Check(Rules.CheckDepot(l, 1) == LodgeReject.NotLodge, w, "not a target + destroyed: NotLodge (the lodge order)");
            l = GoodDepot(); l.OnLiveSign = false;
            s_Check(Rules.CheckDepot(l, 1) == LodgeReject.NotInstalled, w, "no live sign: NotInstalled");
            l = GoodDepot(); l.Active = false; l.Destroyed = true;
            s_Check(Rules.CheckDepot(l, 1) == LodgeReject.Inactive, w, "inactive + destroyed: Inactive (the lodge order)");
            l = GoodDepot(); l.Destroyed = true;
            s_Check(Rules.CheckDepot(l, 1) == LodgeReject.Destroyed, w, "destroyed: Destroyed");
        }

        private static void Ledger()
        {
            const string w = "bus E";
            var a = new EntityRef(10, 1);
            var l = new SkiResortLedger();
            s_Check(l.Advance(700) != SkiResortLedger.AdvanceResult.None, w, "setup: the month starts");
            int rev = l.Revision;
            l.AddBusCharge(a, 12.5);
            l.AddBusCharge(a, 0.5);
            s_Check(l.TryGet(a, out SkiResortLedger.Entry e) && e.This.BusCharged == 13.0 && e.This.LiftCharged == 0.0 && l.Revision != rev, w,
                    "the bill books under the area, apart from the lift charge");
            rev = l.Revision;
            l.AddBusCharge(a, 0.0);
            l.AddBusCharge(a, -3.0);
            l.AddBusCharge(a, double.NaN);
            l.AddBusCharge(a, double.PositiveInfinity);
            s_Check(l.TryGet(a, out e) && e.This.BusCharged == 13.0 && l.Revision == rev, w, "zero, negative, NaN, +inf book nothing");
            var saved = new SkiResortLedger.Month { BusCharged = 40.0 };
            l.SeedThis(a, saved, 2025, 0, 0, 0, 0);
            s_Check(l.TryGet(a, out e) && e.This.BusCharged == 53.0, w, "a saved month with only a bill is not empty: it seeds (" + e.This.BusCharged + ")");
        }
    }
}
