// Tests for the Ski Bus Depot's pure rules:
// - SkiBusRules (the coach bill, the nearest pick, what a verdict means).
// - SkiDayRules.CheckDepot (the lodge order with the road always required, no slope-side rule, a passing hill lodge required).
// - The claim flag.
// - The ledger's bus charge.
// - The stops of an area with a road and without.
// The timetable has its own file (SkiBusRideTests).
// It is a `public static class SkiBusTests` with `Run(check)`. Program.Main calls it. Oracles are literal hand values, floats +-0.01.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
            Stops();
        }

        // The stops of an area: the ones without a road have their own hub row.
        private static void Stops()
        {
            const string w = "bus stops by road";
            SkiBusRules.AreaDepots none = SkiBusRules.DepotsOf(new bool[0]), roadless = SkiBusRules.DepotsOf(new[] { false }), mixed = SkiBusRules.DepotsOf(new[] { true, false, true, false });
            s_Check(none.NoRoad == 0 && none.WithRoad == 0 && none.FirstNoRoad == -1, w, "no stop");
            s_Check(roadless.NoRoad == 1 && roadless.WithRoad == 0 && roadless.FirstNoRoad == 0, w, "one without a road");
            s_Check(mixed.NoRoad == 2 && mixed.WithRoad == 2 && mixed.FirstNoRoad == 1, w, "two of each, the first without a road is the second one");
        }

        // T153: the coach's hill end (SkiBusRules.CoachEnd)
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
            s_Check(SkiBusRules.IsBilled(LodgeReject.None) && SkiBusRules.IsBilled(LodgeReject.NoBusRun), w, "a working stop bills, also while no ski day can start there");
            foreach (LodgeReject v in Enum.GetValues(typeof(LodgeReject)))
            {
                if (v != LodgeReject.None && v != LodgeReject.NoBusRun)
                    s_Check(!SkiBusRules.IsBilled(v), w, v + " bills nothing");
            }
            s_Check((int)LodgeReject.NoHillLodge == 8 && (int)LodgeReject.NoBusRun == 9, w, "LodgeReject.NoHillLodge = 8, NoBusRun = 9 (append only)");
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
