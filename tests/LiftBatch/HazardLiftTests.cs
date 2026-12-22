// LD-H (1.1 T354a, T354-DESIGN section 8): a hazard closure reaches a lift only through the Close path. Where-tags `hazard-lift/LD-H-n`.
//   LD-H-1  TopBlocksBoarding: a top whose runs are all closed (the player's Close or a hazard: both read Open = false) and with no
//           transfer blocks boarding of a loop lift; a top with no run, an open run or a transfer never does; a tram never (its
//           sightseeing exemption, LiftServedRule.HoldsWhenClosed; critique M4). With the switch off on a released save the only change
//           is the all-player-closed top: it blocks a chair, never the tram.
//   LD-H-2  IsClosedForRiders (boarding): the player's Close, a blocked top, a destroyed base or top station each close the lift for riders.
//   LD-H-3  The loop gate (ChairPin, TramShuttle) reads IsClosedForLoop: the player's Close only. A blocked top keeps the carriers
//           running, empty (critique M4); the player's Close runs until empty, then holds (LiftLoopHold.ClosedForGate).
//   LD-H-4  Riders in the line or holding take the Close lift reroute (SkiCustodyRules CloseLift -> Reroute; families keep the R9 capped
//           wait, PartyTests); a rider on a carrier is not touched (rides it out). r15: a real top block that stands
//           TopBlockDownloadFrames takes the chair riders off at the base (LD-H-10 / LD-H-11, TopBlockDownloadTests.cs).
//   LD-H-5  HazardRules' mirrors equal the TrailRules constants (saved values: the player's Close bit, the trail kinds). LD-H-6  A destroyed station, ONE rule (critique M5): a power cut. The loop holds at once, even occupied (no run until empty); chair
//           riders take the power-cut release; line and holding riders take the Close reroute (boarding reads the destroyed station).
//   LD-H-7  (1.1 T354b) A slide's debris close is a Close lift: it holds only with bit 1, an until frame after now (signed, 0 = none) and
//           the switch on (HZ-OFF: off reads the player's Close only); boarding closes, the loop runs until empty, then holds; line and
//           holding riders take the Close reroute. The mirror bit equals SkiLiftService.FlagDebrisClosed (SaveBatch SL-LS4).
//   LD-H-8  (1.1 T354b, fix-check N1) A top blocked only by timed morning Control closures waits for the opening: riders wait (no
//           reroute, no "closed"), the ski day counts the lift. A real closed run at the top, the player's Close, a ruin or debris make
//           it a real close (capacity 0, as T354a). A tram is never top-blocked.
//   LD-H-9  (1.1 T354e, critique H1) A storm hold is a timed wait like the Control: a one-lift resort in a 3-hour storm stops boarding, the
//           loop runs until empty then holds, the line keeps its place (no reroute) and the ski day counts the lift; a real close is none.
//   LD-H-12 (r33) A top whose only trail the player closed stops boarding: trail flags -> TakesSkiers -> TallyTopRun (CountAtTop's tally) ->
//           TopBlocksBoarding; another open trail in the reach, a transfer or a tram keeps it boarding.
//   LD-H-13 The block reads the whole reach of a top, transfers included (ReachOfTop).
//   LD-H-14 A lift that takes no transfers leads to no open terrain (ClosedUpperLift).
// The ECS side (SkiCarrierSystem.PublishTopBlocked, SkiRiderSystem.IsLiftClosedForRiders) is test slot 8 (T354A-REPORT).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class HazardLiftTests
    {
        private const string Tag = "hazard-lift/";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            TopBlocks();
            ClosedForRiders();
            Gate();
            Custody();
            Mirrors();
            DestroyedLift();
            DebrisClose();
            TimedWait();
            StormWait();
            ClosedTrailTop();
            ReachOfTop();
            ClosedUpperLift();
        }

        // LD-H-14: lift 0 (the village gondola, its trails closed) -> lift 1 -> lift 2 (the summit, open), lift 1 -> lift 0. An upper lift that takes
        // nobody (HazardRules.LeadsOn) cuts the way up, a short storm hold or power cut does not.
        private static void ClosedUpperLift()
        {
            var lg = new LiftGraph { Links = new[] { new List<LiftLink>(), new List<LiftLink>(), new List<LiftLink>() } };
            lg.Links[0].Add(new LiftLink { Target = 1, DistanceM = 40f });
            lg.Links[1].Add(new LiftLink { Target = 2, DistanceM = 40f });
            lg.Links[1].Add(new LiftLink { Target = 0, DistanceM = 40f });
            string All(TopTally[] tops, params bool[] leadsOn)
            {
                var s = new string[tops.Length];
                for (int l = 0; l < tops.Length; l++)
                {
                    TopTally r = SkiRunGraphRules.TopReachOf(lg, l, tops, leadsOn);
                    s[l] = !HazardRules.TopBlocksBoarding(r.Runs, r.Open, 0, false) ? "runs"
                        : HazardRules.TopWaitsForOpening(r.Runs, r.Open, r.Timed, 0, false) ? "waits" : "closed";
                }
                return string.Join(" ", s);
            }
            TopTally T(int runs, int open, int timed = 0) => new TopTally { Runs = runs, Open = open, Timed = timed };
            TopTally[] summit = { T(3, 0), T(2, 0), T(2, 2) };
            string s1 = All(summit, true, true, true), s2 = All(summit, true, true, false), s3 = All(summit, true, false, true), s4 = All(summit, false, true, true);
            Check(s1 == "runs runs runs", "LD-H-14", "every lift takes riders: " + s1);
            Check(s2 == "closed closed runs", "LD-H-14", "the summit lift is closed, the lifts below still run (its own top has open trails): " + s2);
            Check(s3 == "closed runs runs", "LD-H-14", "the middle lift is closed, the gondola still runs: " + s3);
            Check(s4 == "runs runs runs", "LD-H-14", "a lift's own close is not its top block: " + s4);
            string own = All(new[] { T(3, 1), T(2, 0), T(2, 2) }, true, true, false);
            Check(own == "runs runs runs", "LD-H-14", "an open trail at the bottom keeps both lower lifts running: " + own);
            string bare = All(new[] { T(0, 0), T(0, 0), T(2, 2) }, true, true, false);
            Check(bare == "closed closed runs", "LD-H-14", "a gondola with no trail of its own runs to a closed summit lift: " + bare);
            string none = All(new[] { T(0, 0), T(0, 0), T(0, 0) }, true, false, true);
            Check(none == "runs runs runs", "LD-H-14", "no trail in the graph (an old area resort) must not block: " + none);
            string timed = All(new[] { T(3, 0), T(2, 0), T(2, 0, 2) }, true, true, true), timedShut = All(new[] { T(3, 0), T(2, 0), T(2, 0, 2) }, true, true, false);
            Check(timed == "waits waits waits" && timedShut == "closed closed waits", "LD-H-14",
                  $"a morning control at the summit: the lines wait only for a lift that will take them: {timed} / {timedShut}");

            const uint start = uint.MaxValue - 100u, hour = HazardRules.OutageHoldFrames;   // the frame counter wraps
            bool Out(uint after) => HazardRules.LeadsOn(false, false, false, true, start, unchecked(start + after));
            Check(HazardRules.LeadsOn(false, false, false, false, 0u, 5u) && !HazardRules.LeadsOn(true, false, false, false, 0u, 5u) &&
                  !HazardRules.LeadsOn(false, true, false, false, 0u, 5u) && !HazardRules.LeadsOn(false, false, true, false, 0u, 5u), "LD-H-14",
                  "the player's Close, debris and a ruin count at once");
            Check(hour == 10923u && Out(0) && Out(hour - 1) && !Out(hour) && !Out(20 * hour), "LD-H-14", "a storm hold or a power cut counts after a game hour");

            string graph = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Graph.cs"), day = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.Day.cs");
            string g = graph == null ? "" : System.IO.File.ReadAllText(graph), d = day == null ? "" : System.IO.File.ReadAllText(day);
            int at = d.IndexOf("internal bool LeadsOn(", StringComparison.Ordinal);
            string body = at < 0 ? "" : d.Substring(at, d.IndexOf("m_OutageSince = new", at, StringComparison.Ordinal) - at);
            Check(g.Contains("SyncLiftService();") && g.Contains("TopReachOf(m_LiftGraph, l, m_TopTallyScratch, m_LiftLeadsOn)"), "LD-H-14",
                  "the graph does not read which lifts take transfers, or a change owes no open pass");
            Check(body.Length > 0 && !body.Contains("m_TopBlocked") && !body.Contains("IsLiftClosedForRiders") && !body.Contains("IsOutOfHours"), "LD-H-14",
                  "LeadsOn must not read the top block (circular) or the night");
        }

        // LD-H-13: the block reads the whole reach of a top, its own runs and those of the lifts its top transfers lead to (SkiRunGraphRules.
        // TopReachOf -> TopBlocksBoarding / TopWaitsForOpening, as SkiCarrierSystem.PublishTopBlocked runs them). The valley: lift 0 (the
        // gondola from the village) -> lift 1 -> lift 2 (the summit), lift 3 apart, lift 4 with no run at all.
        private static void ReachOfTop()
        {
            var links = new[] { new[] { 1 }, new[] { 2, 0 }, new int[0], new int[0], new int[0] };
            var lg = new LiftGraph { Links = new List<LiftLink>[links.Length] };
            for (int l = 0; l < links.Length; l++)
            {
                lg.Links[l] = new List<LiftLink>();
                foreach (int t in links[l])
                    lg.Links[l].Add(new LiftLink { Target = t, DistanceM = 40f });
            }
            TopTally T(int runs, int open, int timed = 0) => new TopTally { Runs = runs, Open = open, Timed = timed };
            string State(TopTally[] tops, int l)
            {
                TopTally r = SkiRunGraphRules.TopReachOf(lg, l, tops);
                return !HazardRules.TopBlocksBoarding(r.Runs, r.Open, 0, false) ? "runs"
                    : HazardRules.TopWaitsForOpening(r.Runs, r.Open, r.Timed, 0, false) ? "waits" : "closed";
            }
            string All(params TopTally[] tops)
            {
                var s = new string[tops.Length];
                for (int l = 0; l < tops.Length; l++)
                    s[l] = State(tops, l);
                return string.Join(" ", s);
            }
            string upper = All(T(3, 0), T(2, 0), T(2, 1), T(1, 0), T(0, 0));
            Check(upper == "runs runs runs closed runs", "LD-H-13", "one open trail at the summit: the lower lifts that lead to it do not keep running: " + upper);
            string shut = All(T(3, 0), T(2, 0), T(2, 0), T(1, 1), T(0, 0));
            Check(shut == "closed closed closed runs runs", "LD-H-13", "every trail in reach is closed and a lift still runs on its transfer alone: " + shut);
            string low = All(T(3, 1), T(2, 0), T(2, 0), T(0, 0), T(0, 0));
            Check(low == "runs runs closed runs runs", "LD-H-13", "an open trail at the bottom (lift 1 leads back to lift 0): " + low);
            string morning = All(T(3, 0), T(0, 0), T(2, 0, 2), T(2, 0, 1), T(0, 0));
            Check(morning == "waits waits waits closed runs", "LD-H-13", "a summit that waits for its timed control: the lifts below do not hold their lines: " + morning);
            TopTally tram = SkiRunGraphRules.TopReachOf(lg, 0, new[] { T(3, 0), T(2, 0), T(2, 0), T(1, 0), T(0, 0) });
            Check(!HazardRules.TopBlocksBoarding(tram.Runs, tram.Open, 0, true), "LD-H-13", "a tram is blocked");
            TopTally none = SkiRunGraphRules.TopReachOf(null, 1, new[] { T(1, 1), T(2, 0) });
            Check(none.Runs == 2 && none.Open == 0 && SkiRunGraphRules.TopReachOf(lg, 7, null).Runs == 0, "LD-H-13", "no lift graph: the lift's own top only");
        }

        // LD-H-12 (r33): a lift top whose only trail the player closed stops boarding (the r29 promise). The chain as the game runs it: the
        // trail's flags -> TakesSkiers (TrailRunSource's Open) -> HazardRules.TallyTopRun per run in the top's reach (SkiCarrierSystem.CountAtTop:
        // the reach never filters by state, so the closed trail stays in it) -> TopBlocksBoarding. The r31 field test (a562bbd3) could not show
        // it: after the close its graph line still read "lift tops: 5 with a run" (open runs only, BuildLifts), so every top still had an open
        // run and no top lost its last one.
        private static bool TopBlocked(int[] flags, HazardReason[] reasons, int transfers, bool shuttle, out bool waits)
        {
            int all = 0, open = 0, timed = 0;
            for (int i = 0; i < flags.Length; i++)
            {
                bool runOpen = HazardRules.TakesSkiers(flags[i], true, reasons[i]);
                HazardRules.TallyTopRun(runOpen, !runOpen && HazardRules.ClosedOnlyTimed(flags[i], true, reasons[i]), ref all, ref open, ref timed);
            }
            waits = HazardRules.TopWaitsForOpening(all, open, timed, transfers, shuttle);
            return HazardRules.TopBlocksBoarding(all, open, transfers, shuttle);
        }

        private static void ClosedTrailTop()
        {
            const int open = 0x18C, closed = 0x18E;   // the field test's flags: Lower Chickadee before and after the Closed check
            Check((closed & TrailRules.FlagClosed) != 0 && (open & TrailRules.FlagClosed) == 0, "LD-H-12", "the sample flags are not open / closed");
            HazardReason none = HazardReason.None;
            bool waits;
            Check(TopBlocked(new[] { closed }, new[] { none }, 0, false, out waits) && !waits &&
                  HazardRules.IsClosedForRiders(false, true, false, false, false), "LD-H-12", "a top whose only trail is closed still boards (or only waits)");
            Check(!TopBlocked(new[] { open }, new[] { none }, 0, false, out _), "LD-H-12", "the reopened trail's top stays blocked");
            Check(!TopBlocked(new[] { closed, open }, new[] { none, none }, 0, false, out _), "LD-H-12",
                  "a top with one closed and one open trail blocks (the field layout: every top kept an open run)");
            Check(TopBlocked(new[] { closed, open }, new[] { none, HazardReason.Danger }, 0, false, out waits) && !waits, "LD-H-12",
                  "a top with a player-closed and a hazard-closed trail boards");
            Check(!TopBlocked(new[] { closed }, new[] { none }, 1, false, out _), "LD-H-12", "a top transfer does not keep the closed top boarding");
            Check(!TopBlocked(new[] { closed }, new[] { none }, 0, true, out _), "LD-H-12", "a tram is top-blocked by a closed trail");
            Check(TopBlocked(new[] { open }, new[] { HazardReason.Control }, 0, false, out waits) && waits, "LD-H-12",
                  "a top whose only trail waits for a timed Control does not block and wait");
            Check(TopBlocked(new[] { closed }, new[] { HazardReason.Control }, 0, false, out waits) && !waits, "LD-H-12",
                  "the player's Close under a timed Control waits (it must close)");
            int a = 0, o = 0, t = 0;
            HazardRules.TallyTopRun(false, false, ref a, ref o, ref t);
            HazardRules.TallyTopRun(true, false, ref a, ref o, ref t);
            HazardRules.TallyTopRun(false, true, ref a, ref o, ref t);
            Check(a == 3 && o == 1 && t == 1, "LD-H-12", $"TallyTopRun counted {a} / {o} / {t} (want 3 runs, 1 open, 1 timed)");
        }

        private static void StormWait()
        {
            bool closed = HazardRules.IsClosedForRiders(false, false, false, false, true);
            bool waits = HazardRules.WaitsForOpening(false, false, false, false, false, false, true);
            bool loop = HazardRules.IsClosedForLoop(false, false, true);
            Check(closed && waits && HazardRules.CountsForDay(closed, waits), "LD-H-9", "a one-lift resort in a storm: boarding stops, the line waits, the ski day counts the lift");
            Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, loop, true)) == LoopGate.Run &&
                  LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, loop, false)) == LoopGate.Hold, "LD-H-9",
                  "the storm hold runs the carriers until empty, then holds them");
            // the wait ends with the storm: after the last storm hour the lift is open again and counts as before
            Check(!HazardRules.IsClosedForRiders(false, false, false, false, false) && !HazardRules.WaitsForOpening(false, false, false, false, false, false, false), "LD-H-9", "after the storm nothing waits");
            Check(!HazardRules.WaitsForOpening(false, false, false, false, false, true, true) && !HazardRules.CountsForDay(true, HazardRules.WaitsForOpening(true, false, false, false, false, false, true)), "LD-H-9",
                  "a debris close or the player's Close in a storm is a real close (capacity 0, the reroute)");
        }

        private static void DebrisClose()
        {
            int bit = HazardRules.LiftFlagDebrisClosed;
            Check(bit == 1 << 1, "LD-H-7", "the debris close is not bit 1");
            Check(HazardRules.LiftDebrisClosed(bit, 5000, 4000, true), "LD-H-7", "a debris close before its until frame does not hold");
            Check(!HazardRules.LiftDebrisClosed(bit, 5000, 5000, true) && !HazardRules.LiftDebrisClosed(bit, 5000, 6000, true), "LD-H-7",
                  "a debris close at or after its until frame still holds");
            Check(!HazardRules.LiftDebrisClosed(bit, 0, 4000, true), "LD-H-7", "until frame 0 (none) holds");
            Check(!HazardRules.LiftDebrisClosed(1, 5000, 4000, true), "LD-H-7", "bit 0 (the player's Close) reads as a debris close");
            Check(!HazardRules.LiftDebrisClosed(bit, 5000, 4000, false), "LD-H-7", "HZ-OFF: the switch off still reads the debris close");
            uint wrap = uint.MaxValue - 100;
            Check(HazardRules.LiftDebrisClosed(bit, unchecked((int)(wrap + 500)), wrap, true), "LD-H-7", "across the i32 wrap the close does not hold");
            Check(HazardRules.IsClosedForRiders(false, false, false, false, true) && !HazardRules.IsClosedForRiders(false, false, false, false, false),
                  "LD-H-7", "boarding does not read the debris close");
            bool loop = HazardRules.IsClosedForLoop(false, false, true);
            Check(loop && !HazardRules.IsClosedForLoop(false, true, false), "LD-H-7", "the loop input is not the debris close (or reads the top)");
            Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, loop, true)) == LoopGate.Run &&
                  LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, loop, false)) == LoopGate.Hold,
                  "LD-H-7", "the debris-closed lift does not run until empty, then hold");
            Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute &&
                  SkiCustodyRules.Decide(CustodyState.Chair, CustodyEvent.CloseLift, true, false) != CustodyOutcome.Release, "LD-H-7",
                  "the Close path the debris close takes reroutes no line rider (or releases a chair rider)");
        }

        private static void TimedWait()
        {
            Check(HazardRules.TopWaitsForOpening(2, 0, 2, 0, false), "LD-H-8", "a top with only timed control closures does not wait");
            Check(!HazardRules.TopWaitsForOpening(2, 0, 1, 0, false), "LD-H-8", "a top with one real closed run waits (it must close)");
            Check(!HazardRules.TopWaitsForOpening(2, 1, 1, 0, false) && !HazardRules.TopWaitsForOpening(2, 0, 2, 1, false), "LD-H-8",
                  "an open run or a transfer: the top is not blocked, so it does not wait either");
            Check(!HazardRules.TopWaitsForOpening(2, 0, 2, 0, true), "LD-H-8", "a tram waits (it is never top-blocked)");
            Check(!HazardRules.TopWaitsForOpening(2, 0, 0, 0, false), "LD-H-8", "all closed, none timed: waits");
            Check(HazardRules.WaitsForOpening(false, true, true, false, false, false), "LD-H-8", "the timed top block does not wait");
            Check(!HazardRules.WaitsForOpening(true, true, true, false, false, false) && !HazardRules.WaitsForOpening(false, true, true, true, false, false) &&
                  !HazardRules.WaitsForOpening(false, true, true, false, true, false) && !HazardRules.WaitsForOpening(false, true, true, false, false, true) &&
                  !HazardRules.WaitsForOpening(false, true, false, false, false, false) && !HazardRules.WaitsForOpening(false, false, true, false, false, false),
                  "LD-H-8", "a real close (player, ruin, debris, a real top block) waits");
            bool closed = HazardRules.IsClosedForRiders(false, true, false, false, false);
            Check(HazardRules.CountsForDay(closed, true) && !HazardRules.CountsForDay(closed, false) && HazardRules.CountsForDay(false, false),
                  "LD-H-8", "the ski day's capacity term: timed wait counts, real close 0, open counts");
            Check(HazardRules.ClosedOnlyTimed(0, true, HazardReason.Control) && !HazardRules.ClosedOnlyTimed(HazardRules.FlagPlayerClosed, true, HazardReason.Control) &&
                  !HazardRules.ClosedOnlyTimed(0, false, HazardReason.Control) && !HazardRules.ClosedOnlyTimed(0, true, HazardReason.Danger) &&
                  !HazardRules.ClosedOnlyTimed(0, true, HazardReason.Debris), "LD-H-8", "ClosedOnlyTimed: Control only, not player-closed, switch on");
        }

        private static void Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static void TopBlocks()
        {
            // a summit with two trails: the player closes both (or a hazard closes both): Open = false for both
            Check(HazardRules.TopBlocksBoarding(2, 0, 0, false), "LD-H-1", "two runs, none open, no transfer: does not block (player Close case)");
            bool playerOpenA = HazardRules.TakesSkiers(HazardRules.FlagPlayerClosed, false, HazardReason.None);
            bool hazardOpenB = HazardRules.TakesSkiers(0, true, HazardReason.Danger);
            int open = (playerOpenA ? 1 : 0) + (hazardOpenB ? 1 : 0);
            Check(HazardRules.TopBlocksBoarding(2, open, 0, false), "LD-H-1", "one player-closed and one hazard-closed run: does not block");
            Check(!HazardRules.TopBlocksBoarding(2, open, 0, true), "LD-H-1", "the tram is top-blocked (it is a sightseeing ride)");
            int openOff = (HazardRules.TakesSkiers(0, false, HazardReason.Danger) ? 1 : 0);
            Check(!HazardRules.TopBlocksBoarding(1, openOff, 0, false), "LD-H-1", "hazards off: a hazard reason blocks the top");
            Check(!HazardRules.TopBlocksBoarding(2, 1, 0, false), "LD-H-1", "one open run blocks");
            Check(!HazardRules.TopBlocksBoarding(2, 0, 1, false), "LD-H-1", "a top transfer (another lift leads on) blocks");
            Check(!HazardRules.TopBlocksBoarding(0, 0, 0, false), "LD-H-1", "a top with no run (a lift before its trails) blocks");
            // switch off, released save: every run at the top player-closed. The chair stops boarding (the one allowed change), the tram
            // keeps boarding, and neither loop stops (the loop input is the lift's own Close, not pressed)
            int offOpen = (HazardRules.TakesSkiers(HazardRules.FlagPlayerClosed, false, HazardReason.None) ? 1 : 0) +
                          (HazardRules.TakesSkiers(HazardRules.FlagPlayerClosed, false, HazardReason.Danger) ? 1 : 0);
            bool chairBlocked = HazardRules.TopBlocksBoarding(2, offOpen, 0, false), tramBlocked = HazardRules.TopBlocksBoarding(2, offOpen, 0, true);
            Check(chairBlocked && !tramBlocked, "LD-H-1", "switch off, all trails player-closed: chair " + chairBlocked + ", tram " + tramBlocked +
                  " (want true, false)");
            Check(!HazardRules.IsClosedForLoop(false, chairBlocked) && !HazardRules.IsClosedForRiders(false, tramBlocked, false, false), "LD-H-1",
                  "switch off: the chair loop stops or the tram stops boarding");
        }

        private static void ClosedForRiders()
        {
            Check(!HazardRules.IsClosedForRiders(false, false, false, false), "LD-H-2", "an open lift reads closed");
            Check(HazardRules.IsClosedForRiders(true, false, false, false), "LD-H-2", "the player's Close does not close");
            Check(HazardRules.IsClosedForRiders(false, true, false, false), "LD-H-2", "a blocked top does not close");
            Check(HazardRules.IsClosedForRiders(false, false, true, false) && HazardRules.IsClosedForRiders(false, false, false, true),
                  "LD-H-2", "a destroyed station does not close");
        }

        private static void Gate()
        {
            // a hazard-blocked top: boarding stops, the loop keeps running (empty or not)
            bool blocked = HazardRules.TopBlocksBoarding(1, 0, 0, false);
            bool loop = HazardRules.IsClosedForLoop(false, blocked);
            Check(blocked && HazardRules.IsClosedForRiders(false, blocked, false, false), "LD-H-3", "setup: the blocked top takes riders");
            foreach (bool occupied in new[] { false, true })
                Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, loop, occupied)) == LoopGate.Run,
                      "LD-H-3", "a top-blocked lift (occupied " + occupied + ") holds its carriers");
            // the player's Close: run until empty, then hold (unchanged)
            bool player = HazardRules.IsClosedForLoop(true, false);
            Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, player, true)) == LoopGate.Run,
                  "LD-H-3", "the player-closed lift holds with riders aboard");
            Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, player, false)) == LoopGate.Hold,
                  "LD-H-3", "the player-closed empty lift runs");
        }

        private static void Custody()
        {
            Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, "LD-H-4",
                  "a line rider at a closed lift is not rerouted");
            Check(SkiCustodyRules.Decide(CustodyState.Holding, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, "LD-H-4",
                  "a holding rider at a closed lift is not rerouted");
        }

        private static void DestroyedLift()
        {
            foreach ((bool b, bool t) in new[] { (true, false), (false, true), (true, true) })
            {
                LiftPower p = DestroyedRules.LiftPowerOf(LiftPower.Unknown, b, t);
                string at = "base " + b + " top " + t;
                Check(p == LiftPower.NoPower, "LD-H-6", at + ": a destroyed station is not a power cut");
                foreach (bool occupied in new[] { false, true })
                    Check(LiftLoopHold.GateOf(true, true, p, LiftLoopHold.ClosedForGate(false, false, occupied)) == LoopGate.Hold, "LD-H-6",
                          at + ", occupied " + occupied + ": the ruin runs (it must stop at once, no run until empty)");
                Check(HazardRules.IsClosedForRiders(false, false, b, t), "LD-H-6", at + ": boarding stays open at a ruin");
            }
            Check(DestroyedRules.LiftPowerOf(LiftPower.Powered, false, false) == LiftPower.Powered, "LD-H-6", "standing stations changed the power");
            Check(SkiCustodyRules.Decide(CustodyState.Chair, CustodyEvent.PowerCut, true, false) == CustodyOutcome.Release, "LD-H-6",
                  "a chair rider at a ruin is not released by the power cut");
            Check(SkiCustodyRules.PowerDebounceFrames == 2048u, "LD-H-6", "the power-cut debounce moved (the report names 2,048 frames)");
            Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute &&
                  SkiCustodyRules.Decide(CustodyState.Holding, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, "LD-H-6",
                  "line and holding riders at a ruin are not rerouted");
            Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.PowerCut, true, false) == CustodyOutcome.Untouched &&
                  SkiCustodyRules.Decide(CustodyState.Holding, CustodyEvent.PowerCut, true, false) == CustodyOutcome.Untouched, "LD-H-6",
                  "the power cut itself moves line or holding riders (the reroute is the boarding read's job)");
        }

        private static void Mirrors()
        {
            Check(HazardRules.FlagPlayerClosed == TrailRules.FlagClosed, "LD-H-5", "FlagPlayerClosed != TrailRules.FlagClosed");
            Check(HazardRules.TrailKindGroomed == TrailRules.TrailGroomed && HazardRules.TrailKindNatural == TrailRules.TrailNatural &&
                  HazardRules.TrailKindCatTrack == TrailRules.TrailCatTrack && HazardRules.TrailKindBowl == TrailRules.TrailBowl, "LD-H-5", "trail kind mirrors != TrailRules");
        }
    }
}
