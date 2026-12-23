// The sunset rule at the lifts (DaylightRules, SkiRiderSystem.Dark.cs, SkiCarrierSystem.Dark.cs).
// - DK-1  the unlit tops: a lift with unlit trails only, a mixed one, one whose top transfer leads to a lit trail, a tram, no open trail
// - DK-2  the evening at such a lift: closed for guests, riders aboard ride out, it rests empty, a patroller in its line starts it again
// - DK-3  the route: a dark trail only without a lit way on; the posted last ride
// - DK-SRC the wiring: a filter at boarding and at the four route choices, never the open flag, the graph or the top block
// Where-tags `dark/DK-*`.

using System;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class DarkLiftTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Tops(check);
            Evening(check);
            Route(check);
            Sources(check);
        }

        private static TopTally T(int runs, int open, int unlit) => new TopTally { Runs = runs, Open = open, Unlit = unlit };

        private static bool Unlit(TopTally t, bool tram = false) => DaylightRules.TopUnlit(t.Open, t.Unlit, tram);

        private static void Tops(Func<bool, string, string, bool> check)
        {
            const string W = "dark/DK-1";
            check(Unlit(T(3, 2, 2)) && !Unlit(T(3, 3, 2)) && !Unlit(T(2, 0, 0)) && !Unlit(T(3, 2, 2), true), W,
                  "unlit trails only = daylight lift; one open lit trail, no open trail or a tram = not");
            TopTally own = SkiRunGraphRules.TopReachOf(null, 0, new[] { T(2, 2, 2), T(1, 1, 0) });
            check(own.Open == 2 && own.Unlit == 2 && Unlit(own), W, "without a transfer the neighbor's lit trail does not count");
        }

        private static bool Holds(bool rests, bool line, bool dark, bool riders) =>
            LiftLoopHold.GateOf(true, true, LiftPower.Powered,
                LiftLoopHold.ClosedForGate(false, false, riders, LiftLoopHold.IdleForGate(rests, line, false, false, dark))) == LoopGate.Hold;

        private static void Evening(Func<bool, string, string, bool> check)
        {
            const string W = "dark/DK-2";
            check(DaylightRules.ClosesLift(true, DarkPhase.Evening) && !DaylightRules.ClosesLift(true, DarkPhase.Morning) && !DaylightRules.ClosesLift(true, DarkPhase.Day) &&
                  !DaylightRules.ClosesLift(false, DarkPhase.Evening), W, "closed in the evening; before sunrise its line waits; a lit top goes on");
            check(!Holds(false, false, true, riders: true) && Holds(false, false, true, riders: false), W, "it runs until its last rider is up, then rests");
            check(!Holds(false, true, true, riders: false) && !Holds(false, false, false, riders: false), W, "a patroller in the line starts it; by day it runs empty");
            check(LiftLoopHold.IdleForGate(false, false, true, false, false) && !LiftLoopHold.IdleForGate(true, true, false, false, false), W, "the older reasons hold");
        }

        private static void Route(Func<bool, string, string, bool> check)
        {
            const string W = "dark/DK-3";
            check(!DaylightRules.RouteAllowed(true, true) && DaylightRules.RouteAllowed(true, false) && DaylightRules.RouteAllowed(false, true), W,
                  "a dark trail is taken only without a lit way on");
            check(DaylightRules.LastBoardMinute(1300, true, true, 16.2) == 972 && DaylightRules.LastBoardMinute(1300, false, true, 16.2) == 1300 &&
                  DaylightRules.LastBoardMinute(950, true, false, 16.2) == 950 && DaylightRules.LastBoardMinute(1300, true, true, 0.0) == -1 &&
                  DaylightRules.LastBoardMinute(1300, false, true, 0.0) == 1300 && DaylightRules.LastBoardMinute(0, false, false, 0.0) == -1, W,
                  "the last ride: sunset at an unlit top, the area's at a lit one, none without daylight");
        }

        private static string Read(string f) => File.ReadAllText(Path.Combine(Dir, f)).Replace("\r\n", "\n");

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "dark/DK-SRC";
            string day = Read("SkiRiderSystem.Day.cs"), dark = Read("SkiRiderSystem.Dark.cs"), patrol = Read("SkiRiderSystem.Patrol.cs"), car = Read("SkiRiderSystem.Carriers.cs");
            string sys = Read("SkiCarrierSystem.cs"), cdark = Read("SkiCarrierSystem.Dark.cs"), graph = Read("SkiCarrierSystem.Graph.cs"), spread = Read("SkiCarrierSystem.Spread.cs");
            check(day.Contains("private bool ClosedForRiders(Entity baseStation) => IsDarkClosed(baseStation) || ClosedByDay(baseStation);") &&
                  day.Contains("m_Time != null && !DarkNow(loop.Base) && SkiLiftDayRules.BoardingOpen("), W, "guests: closed in the evening, no boarding before sunrise");
            check(patrol.Contains("&& !ClosedByDay(baseStation);") && day.Contains("if (closed && !(IsDarkClosed(r.Host) && OnPatrolDuty(r) && !ClosedByDay(r.Host)))") &&
                  car.Contains("SkiPatrolSweepSystem.Current.IsOnPatrol(creature) && RestsForPatrol(bottom)"), W, "a patroller: the plan, the line and its next lap ignore the dark");
            check(!dark.Contains("m_TopBlocked.") && !dark.Contains("SetTopBlocked(") && dark.Contains("m_DirtyLines.Add(b);") && !dark.Contains("ReleaseRider("), W,
                  "sunset only marks lines dirty: the line pass moves them in its budget, and nobody leaves a chair");
            check(graph.Contains("DaylightRules.TopUnlit(reach.Open, reach.Unlit, m_GraphLiftShuttle[l])") && graph.Contains("m_Riders.SetTopUnlit(m_TopUnlitScratch);") &&
                  graph.Contains("m_Riders?.SetTopUnlit(null);"), W, "the tops come from the graph's tally, none without a graph");
            check(sys.Contains("run.Open != open || run.Lit != lit") && !cdark.Contains("OweOpenPass(") && !cdark.Contains("OweGeometry("), W,
                  "new lights owe an open pass; dusk owes nothing");
            check(sys.Contains("list = LitRoutes(list, LitTransfer());") && graph.Contains("LitRoutes(CandidatesAt(c.From), false)") &&
                  Regex.Matches(graph, @"DaylightRules\.RouteAllowed\(IsDark\(next\), lit\)").Count == 2 && graph.Contains("mayDark: !directBase") &&
                  spread.Contains("|| IsDark(next))"), W, "the top, the replan, the run's end, the fork and the spread choose the lit way");
            string copy = Regex.Match(Read("SkiCarrierSystem.Patrol.cs"), @"int CopyOpenRunsAt\([\s\S]*?\n        \}").Value;
            check(copy.Length > 0 && !Regex.IsMatch(copy, "LitRoutes|IsDark"), W, "the patrol sweeps dark trails too");
        }
    }
}
