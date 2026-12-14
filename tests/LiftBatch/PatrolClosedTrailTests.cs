// r79/patrol (r77 game check on 2138fb53, Mt Corwen night 4 = the season end; docs/research/field/2026-12-10/r77-check/REPORT.md).
// Pure rules in mod/SkiResortMod/Systems/PatrolSweepRules.cs (TrailOpenNow, SummaryState, SweepFlagAfter, PathDrives, ReplanOnFoot); the
// live wiring in SkiPatrolSweepSystem.cs (HillClosed, Summarize, CallRuns, ReadPath), SkiLiftChargeSystem.IsAreaClosed and
// SkiResortDaySystem.NotePatrolSweep (source pins).
// - PS79-CLOSED a trail not swept that is no longer open at the summary (its snow, the player or a hazard, its hill) closed since the call
// - PS79-NIGHT4 night 4 replayed: 6 trails at the call, 1 swept, the hill closed at 13:47: 0 of 0 open trails left, 6 closed, no chirp
// - PS79-FLAG  the sweep flag mirrors SkiChirpRules.SweepFlag and is 0 after a hill closing
// - PS79-MODE  the caller's own path decides the mode; 54684:7 (car 28 m from home, 1,480 m trip, walk + transit) is planned again on foot
//              at its departure and replaced at once (r77: replaced only at 13:53, in line 17:35)
// - PS79-SRC   the wiring

using System;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.PatrolSweepRules;

namespace LiftBatch
{
    public static class PatrolClosedTrailTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "patrol/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Closed();
            NightFour();
            Flag();
            Mode();
            Sources();
        }

        // ---------------------------------------------------------------- PS79-CLOSED
        private static void Closed()
        {
            Check(R.TrailOpenNow(true, true, true), "PS79-CLOSED", "listed, open by its snow, its hill open: open");
            Check(!R.TrailOpenNow(true, false, true) && !R.TrailOpenNow(false, true, true) && !R.TrailOpenNow(true, true, false), "PS79-CLOSED",
                  "bare snow, the player's Close or a hazard, or a closed hill: not open");
            Check(R.SummaryState(PatrolTrailState.Unswept, false) == PatrolTrailState.Closed &&
                  R.SummaryState(PatrolTrailState.Claimed, false) == PatrolTrailState.Closed, "PS79-CLOSED",
                  "an unswept or claimed trail that is not open at the summary closed since the call");
            Check(R.SummaryState(PatrolTrailState.Swept, false) == PatrolTrailState.Swept &&
                  R.SummaryState(PatrolTrailState.Closed, true) == PatrolTrailState.Closed &&
                  R.SummaryState(PatrolTrailState.Unswept, true) == PatrolTrailState.Unswept, "PS79-CLOSED",
                  "a swept trail stays swept, a closed one closed, an open unswept one unswept");
        }

        // ---------------------------------------------------------------- PS79-NIGHT4
        /// <summary>r77 night 4: the 11:12 call planned 6 trails; the snow went bare (96 %), the hill closed about 13:47; one trail was swept
        /// at 17:41, five never. r77's summary: "1 of 6 open trails swept (0 closed since the call)", chirp PatrolSweepPartial.</summary>
        private static void NightFour()
        {
            var states = new[] { PatrolTrailState.Swept, PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept,
                                 PatrolTrailState.Claimed, PatrolTrailState.Unswept };
            int swept = 0, unswept = 0, closed = 0;
            foreach (PatrolTrailState s0 in states)
            {
                PatrolTrailState s = R.SummaryState(s0, R.TrailOpenNow(true, false, false));   // bare and the hill closed
                if (s == PatrolTrailState.Swept) swept++;
                else if (s == PatrolTrailState.Closed) closed++;
                else unswept++;
            }
            int flag = R.SweepFlagAfter(swept, swept + unswept, true);
            Check(swept == 1 && unswept == 0 && closed == 5 && flag == 0, "PS79-NIGHT4",
                  $"night 4 with the r79 rule: {swept} of {swept + unswept} open trails swept, {closed} closed since the call, chirp flag {flag} (r77: 1 of 6, 0 closed, Partial)");
            // the same night if only the snow had closed the five (the hill still open): an all-clear for the one open trail
            swept = unswept = closed = 0;
            foreach (PatrolTrailState s0 in states)
            {
                PatrolTrailState s = R.SummaryState(s0, R.TrailOpenNow(true, false, true));
                if (s == PatrolTrailState.Swept) swept++;
                else if (s == PatrolTrailState.Closed) closed++;
                else unswept++;
            }
            Check(swept == 1 && closed == 5 && R.SweepFlagAfter(swept, swept + unswept, false) == 1, "PS79-NIGHT4",
                  "five trails closed by their snow, the hill open: 1 of 1 swept, the all-clear");
        }

        // ---------------------------------------------------------------- PS79-FLAG
        private static void Flag()
        {
            bool mirror = true;
            for (int s = 0; s <= 7; s++)
                for (int o = 0; o <= 7; o++)
                {
                    int chirp = s <= 0 || o <= 0 ? 0 : s >= o ? 1 : 2;   // SkiChirpRules.SweepFlag, r42
                    mirror &= R.SweepFlagAfter(s, o, false) == chirp && R.SweepFlagAfter(s, o, true) == 0;
                }
            Check(mirror, "PS79-FLAG", "the sweep flag is SkiChirpRules.SweepFlag's on an open hill and 0 after a hill closing");
            string chirp2 = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiChirpRules.cs"));
            Check(chirp2.Contains("public const int SweepAll = 1, SweepPartial = 2") &&
                  chirp2.Contains("SweepFlag(int swept, int open) => swept <= 0 || open <= 0 ? 0 : swept >= open ? SweepAll : SweepPartial"),
                  "PS79-FLAG", "the mirror's numbers are SkiChirpRules' (SweepAll 1, SweepPartial 2)");
        }

        // ---------------------------------------------------------------- PS79-MODE
        private static void Mode()
        {
            Check(R.PathDrives(0, 0) == null && R.PathDrives(-1, 0) == null, "PS79-MODE", "no path element yet: not known");
            Check(R.PathDrives(42, 0) == false && R.PathDrives(42, 3) == true, "PS79-MODE",
                  "a path with car or parking lanes drives, one with none walks or rides transit");
            Check(R.ReplanOnFoot(true, false) && !R.ReplanOnFoot(true, true) && !R.ReplanOnFoot(true, null) && !R.ReplanOnFoot(false, false),
                  "PS79-MODE", "only a caller planned with its car whose path does not drive is planned again");
            // r77 night 4, citizen 54684:7: car kept 28 m from home, 1,480 m from the target, allowance 4.31 h, sent 11:44, last boarding
            // 18:10, the move to the line 49 m; it went walk + transit and stood in line 17:35 after 5.79 h, too late for its own lift
            double allow = 4.31;
            bool car = R.CarCounts(true, 28f);
            double planned = R.CallerTripHours(car, 1480f, allow);
            double foot = R.CallerTripHours(false, 1480f, allow);
            uint sent = R.Frames(11.0 + 44.0 / 60.0), last = R.Frames(18.0 + 10.0 / 60.0);
            bool reachPlanned = R.CanStillReach(sent, planned, R.MoveFrames(49f), last);
            bool reachFoot = R.CanStillReach(sent, foot, R.MoveFrames(49f), last);
            Check(car && planned == allow && reachPlanned && foot > 5.79 && !reachFoot, "PS79-MODE",
                  $"54684:7: planned with its car at {planned:0.00} h (in time), its path walks: planned again on foot at {foot:0.00} h, late: " +
                  "a replacement at its departure (r77: asked at 13:53 only)");
        }

        // ---------------------------------------------------------------- PS79-SRC
        private static void Sources()
        {
            string s = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs"));
            string pass = Body(s, "private void Pass(", "private double PlanCallHour(");
            Check(pass != null && pass.Contains("m_Charge.IsAreaClosed(sign)") && pass.Contains("!area.ClosedAtCall") && pass.Contains("HillClosed(area, now)"),
                  "PS79-SRC", "the pass stops the day's sweep when the hill closed since the call");
            string hill = Body(s, "private void HillClosed(", "// ================================================================ the call");
            Check(hill != null && hill.Contains("m_Riders.ReleasePatroller(p.Body)") && hill.Contains("Stage.StoodDown") &&
                  hill.Contains("s.Done = true") && hill.Contains("Patrol [closed] area") && hill.Contains("AreaLog("), "PS79-SRC",
                  "a hill closing releases the patrollers in line, stands down those on their way, makes no further send and logs one [closed] line");
            string sum = Body(s, "private void Summarize(", "private static string ChirpText(");
            Check(sum != null && sum.Contains("PatrolSweepRules.SummaryState(") && sum.Contains("PatrolSweepRules.TrailOpenNow(") &&
                  sum.Contains("SnowOpen(run)") && sum.Contains("m_Carriers.CopyOpenRunsAt(t.Top, runs)") &&
                  sum.Contains("PatrolSweepRules.SweepFlagAfter(swept, swept + unswept, hillClosed)") && sum.Contains("by their snow"),
                  "PS79-SRC", "the summary counts closed trails by their cause and asks no chirp after a hill closing");
            string runs = Body(s, "private void CallRuns(", "private void CallStaff(");
            Check(runs != null && runs.Contains("runs.RemoveAll(r => !SnowOpen(r))"), "PS79-SRC", "the call plans no trail its snow closed");
            string snow = Body(s, "private bool SnowOpen(", "// ================================================================ the carrier's questions");
            Check(snow != null && snow.Contains("TrailRules.FlagOpen"), "PS79-SRC", "the snow's open state is the trail signs' bit (FlagOpen)");
            string sample = Body(s, "private bool SampleTrip(", "private void ReadPath(");
            string read = Body(s, "private void ReadPath(", "private static string PathText(");
            Check(sample != null && sample.Contains("ReadPath(p, body, now)") && read != null &&
                  read.Contains("Game.Pathfind.PathElement") && read.Contains("Game.Net.CarLane") && read.Contains("Game.Net.ParkingLane") &&
                  read.Contains("PatrolSweepRules.ReplanOnFoot(p.CarPlanned && !p.OnFoot, p.PathDrives)") && read.Contains("p.OnFoot = true") &&
                  read.Contains("RequestReplacement(p, ") && read.Contains("Patrol [mode] area"), "PS79-SRC",
                  "the departure reads the caller's own path, plans a walking caller again on foot (no allowance sample) and replaces a late one");
            Check(Regex.Matches(s, @"RequestReplacement\(p, ").Count == 5, "PS79-SRC",
                  "five replacement asks: dropped / stuck, clearly behind, its path has no car, r81: not in its car on its way, r83: a driver late");
            string charge = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiLiftChargeSystem.cs"));
            Check(charge.Contains("internal bool IsAreaClosed(Entity sign)") && charge.Contains("LiftClosedRule.ClosedFor(true, st)"), "PS79-SRC",
                  "the hill's closed state is LiftClosedRule's published one (the state its lifts hold for)");
            string day = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiResortDaySystem.cs"));
            Check(day.Contains("flag >= 0 ? flag : SkiChirpRules.SweepFlag(swept, open)"), "PS79-SRC", "the ledger takes the sweep's own flag");
        }

        private static string Body(string s, string start, string end)
        {
            int a = s.IndexOf(start, StringComparison.Ordinal);
            if (a < 0)
                return null;
            int b = s.IndexOf(end, a + start.Length, StringComparison.Ordinal);
            return b < 0 ? null : s.Substring(a, b - a);
        }
    }
}
