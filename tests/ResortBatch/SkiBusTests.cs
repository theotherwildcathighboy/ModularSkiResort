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
            s_Check(SkiDepotRules.Vehicles == 6 && SkiDepotRules.RequirementName == "Bus Depot Built Req", w, "6 buses, the base game's requirement by its name");
        }

        /// <summary>The lodges of a city, area by area: per lodge whether it needs a road and whether a line serves it.</summary>
        private static SkiDepotRules.CityLodges City(params (bool NeedsRoad, bool Served)[][] areas)
        {
            var city = new SkiDepotRules.CityLodges();
            foreach (var area in areas)
            {
                foreach ((bool needsRoad, bool served) in area)
                    city.Add(needsRoad, served);
            }
            return city;
        }

        private static SkiDepotRules.AreaDepots Depots(params bool[] hasRoad) => SkiDepotRules.DepotsOf(hasRoad);

        // The hub row needs a depot with a road, a road lodge and two looks at the stops without a line at any lodge of the city.
        private static void NoLine()
        {
            const string w = "bus depot no line";
            const int all = SkiDepotRules.NoLinePasses;
            SkiDepotRules.AreaDepots one = Depots(true), none = Depots(), roadless = Depots(false), mixed = Depots(false, true, true, false);
            var bare = new[] { (true, false) };
            var served = new[] { (true, false), (true, true) };
            var hut = new[] { (false, false) };
            SkiDepotRules.CityLodges dry = City(bare);
            s_Check(SkiDepotRules.NoLineRow(one, dry, all) && SkiDepotRules.NoLineRow(Depots(true, true), City(bare, bare), all), w, "a depot, a road lodge, no line: the row");
            s_Check(!SkiDepotRules.NoLineRow(none, dry, all) && !SkiDepotRules.NoLineRow(one, City(hut), all) && !SkiDepotRules.NoLineRow(one, City(), all) &&
                    !SkiDepotRules.NoLineRow(one, dry, all - 1), w, "no depot, no road lodge or too early: none");

            // Two ski areas. The depot belongs to the first, and a line serves a lodge of the second.
            SkiDepotRules.CityLodges other = City(bare, served);
            s_Check(dry.AtRoad == 1 && !dry.AnyLine && other.AtRoad == 3 && other.AnyLine && City(served, bare).AnyLine, w, "a line at one lodge of any area counts for the city");
            int two = all;
            two = SkiDepotRules.NextNoLine(two, other.AnyLine);
            s_Check(two == 0 && !SkiDepotRules.NoLineRow(one, other, two), w, "two areas, a line in the other one: no row");
            two = all;
            two = SkiDepotRules.NextNoLine(two, City(bare, bare).AnyLine);
            s_Check(SkiDepotRules.NoLineRow(one, City(bare, bare), two) && !SkiDepotRules.NoLineRow(none, City(bare, bare), two), w, "two areas without a line: the row, only in the area with the depot");
            s_Check(SkiDepotRules.NoLineRow(one, City(hut, bare), two), w, "the depot's own area has no road lodge, the other one has: the row");
            s_Check(City(new[] { (false, true) }).AnyLine, w, "a line at a lodge that needs no road counts too");

            // A depot without a road has its own row (DepotNoRoad) and never this one.
            s_Check(roadless.NoRoad == 1 && roadless.WithRoad == 0 && roadless.FirstNoRoad == 0 && roadless.FirstWithRoad == -1 && !SkiDepotRules.NoLineRow(roadless, dry, all), w,
                    "a depot without a road: counted as such, no line row");
            s_Check(mixed.NoRoad == 2 && mixed.WithRoad == 2 && mixed.FirstNoRoad == 0 && mixed.FirstWithRoad == 1 && SkiDepotRules.NoLineRow(mixed, dry, all), w,
                    "with and without a road: both rows, each with its own depot");
            s_Check(none.NoRoad == 0 && none.WithRoad == 0 && none.FirstNoRoad == -1 && none.FirstWithRoad == -1, w, "no depot: no row and no depot");
            int passes = 0, shownAt = -1;
            for (int i = 1; i <= 100 && shownAt < 0; i++)
            {
                passes = SkiDepotRules.NextNoLine(passes, anyLine: false);
                if (SkiDepotRules.NoLineRow(one, dry, passes))
                    shownAt = i;
            }
            s_Check(shownAt == 40, w, $"first shown at pass 40, not {shownAt}");
            for (int i = 0; i < 1000; i++)
                passes = SkiDepotRules.NextNoLine(passes, false);
            s_Check(passes == all, w, "the count stops at its limit");
            passes = SkiDepotRules.NextNoLine(passes, anyLine: true);
            s_Check(passes == 0 && !SkiDepotRules.NoLineRow(one, dry, passes), w, "a line at a lodge clears the row at once");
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

        /// <summary>C# source without its comments, every run of white space as one space.</summary>
        private static string Code(string source)
        {
            var sb = new StringBuilder(source.Length);
            bool block = false;
            foreach (string line in source.Split('\n'))
            {
                bool text = false;
                for (int i = 0; i < line.Length; i++)
                {
                    char c = line[i], next = i + 1 < line.Length ? line[i + 1] : '\0';
                    if (block)
                    {
                        if (c == '*' && next == '/')
                        {
                            block = false;
                            i++;
                        }
                        continue;
                    }
                    if (text)
                    {
                        sb.Append(c);
                        if (c == '\\' && next != '\0')
                        {
                            sb.Append(next);
                            i++;
                        }
                        text = c != '"';
                        continue;
                    }
                    if (c == '\'' && next == '"')   // the character literal of a quote opens no text
                    {
                        i += 2;
                        continue;
                    }
                    if (c == '/' && next == '/')
                        break;
                    if (c == '/' && next == '*')
                    {
                        block = true;
                        i++;
                        continue;
                    }
                    text = c == '"';
                    sb.Append(c);
                }
                sb.Append(' ');
            }
            return string.Join(" ", sb.ToString().Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>The source with one line commented out: the one that holds <paramref name="text"/>, <paramref name="below"/> lines further down.</summary>
        private static string Without(string source, string text, int below)
        {
            string[] lines = source.Split('\n');
            int at = Array.FindIndex(lines, l => Code(l).Contains(text));
            if (at >= 0 && at + below < lines.Length)
                lines[at + below] = "//" + lines[at + below];
            return string.Join("\n", lines);
        }

        // The places that ask the one switch. Each source file must hold the question and what hangs on it, as code and in one piece, or a
        // depot would take guests again. The two mutants per place comment out the question and the line under it.
        private static void Switch()
        {
            const string w = "bus depot switch";
            s_Check(!SkiDepotRules.DepotTakesGuests, w, "off: no ski day starts at a depot");
            string root = Path.GetDirectoryName(typeof(SkiBusTests).Assembly.Location) ?? ".";
            while (root != null && !Directory.Exists(Path.Combine(root, "mod", "SkiResortMod", "Systems")))
                root = Path.GetDirectoryName(root);
            string Read(string f) => File.ReadAllText(Path.Combine(root ?? ".", "mod", "SkiResortMod", "Systems", f));
            foreach ((string file, string ask, string whole) in new[]
            {
                ("SkiDaySystem.cs", "i < m_DepotScratch.Count && SkiDepotRules.DepotTakesGuests; i++)",
                 "for (int i = 0; i < m_DepotScratch.Count && SkiDepotRules.DepotTakesGuests; i++) { Entity depot = m_DepotScratch[i]; " +
                 "if (depot != Entity.Null && m_LodgeIndex.TryAdd(depot, m_Lodges.Length)) m_Lodges.Add(new LodgeJob {"),
                ("SkiGuestCounterSystem.cs", "if (!SkiDepotRules.DepotTakesGuests)",
                 "if (depotPrefabs.Contains(pr.m_Prefab)) { if (!SkiDepotRules.DepotTakesGuests) continue;"),
                ("OffSeasonStaffSystem.cs", "SkiDepotRules.StaysOpen(SkiDepotRules.DepotTakesGuests, m_TramAreas.Contains(sign))",
                 ": kind == OffSeasonRules.CloseKind.Depot && SkiDepotRules.StaysOpen(SkiDepotRules.DepotTakesGuests, m_TramAreas.Contains(sign)); " +
                 "OffSeasonRules.CloseAction ActionOf(bool isInactive, bool isOurs) => service " +
                 "? OffSeasonRules.ServiceActionOf(enabled, linked, known, off, workSeason, work, due, isInactive, isOurs, tram)"),
                ("SkiResortHubUISystem.cs", "if (!SkiDepotRules.DepotTakesGuests)",
                 "private Entity BusCardDepotOf(Entity selected) { if (!SkiDepotRules.DepotTakesGuests) return Entity.Null;"),
                ("SkiAreaRingOverlaySystem.cs", "if (!SkiDepotRules.DepotTakesGuests)",
                 "if (!SkiDepotRules.DepotTakesGuests) return SkiDayRules.DepotSpot.InTown;"),
            })
            {
                string source = Read(file);
                s_Check(Code(source).Contains(whole), w, file + " asks the switch");
                for (int below = 0; below <= 1; below++)
                    s_Check(!Code(Without(source, ask, below)).Contains(whole), w, $"{file}: the check sees a commented line ({below} under the question)");
            }
            s_Check(Code(Read("SkiDaySystem.cs")).Split(new[] { "IsDepot = 1" }, StringSplitOptions.None).Length == 2, w, "one place makes a depot row of a pass, behind the switch");
            s_Check(Code("a = \"// b\"; // c\n/* d\ne */ f = '\"'; // g") == "a = \"// b\"; f = ;", w, "comments go, a text with slashes stays");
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
