// r81, the r80 check's night 2 and load frames.
// - PM81-1..6 the mode on the way (678511:5: its car 0 m from home, a departure path with 137 of 212 elements on car or parking lanes,
//          the trip went walk and transit, lost at 4.62 of 2.21 h): PatrolSweepRules.ModeOnTheWay and ReplanOnTheWay
// - PR81-1..5 every replacement ask answered (689747:5: "[mode] ... a replacement is asked", a standby, no [replace] line):
//          PatrolSweepRules.ReplaceSkipOf and ReplaceSkipText
// - LF81-1..4 the load frames (the loops section 8.99 ms on the first load, 8.68 ms at the noon reload): SkiCustodyRules.AdoptWaitsAFrame
//          and WarmNow give the loop build, the adoption and the release warm a frame each
// - SRC81 the wiring in SkiPatrolSweepSystem.cs, SkiRiderSystem.cs, SkiMergeOverlaySystem.cs and SkiCarrierSystem.cs
// Where-tags `patrol/PM81-*`, `patrol/PR81-*`, `custody/LF81-*`, `r81/SRC81`.

using System;
using System.IO;
using SkiResortMod.Systems;
using Mode = SkiResortMod.Systems.PatrolSweepRules.ModeNow;
using Skip = SkiResortMod.Systems.PatrolSweepRules.ReplaceSkip;

namespace LiftBatch
{
    public static class PatrolModeTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            // PM81: the mode now (seenInCar, onVehicle, carOrTaxi, pathPending, elementsAhead, carLanesAhead)
            check(PatrolSweepRules.ModeOnTheWay(false, false, false, false, 75, 0) == Mode.PathNoCar, "patrol/PM81-1",
                  "678511:5's case: walking, 75 elements ahead, none on a car or parking lane: the path no longer drives");
            check(PatrolSweepRules.ModeOnTheWay(false, true, false, false, 0, 0) == Mode.Transit, "patrol/PM81-2",
                  "on a vehicle that is no car or taxi (a bus, a train): transit");
            check(PatrolSweepRules.ModeOnTheWay(false, true, true, false, 0, 0) == Mode.InCar &&
                  PatrolSweepRules.ModeOnTheWay(true, false, false, false, 20, 0) == Mode.InCar, "patrol/PM81-3",
                  "in a car or taxi now, or seen in one before (the walk from its parking at the end): the plan holds");
            check(PatrolSweepRules.ModeOnTheWay(false, false, false, false, 212, 137) == Mode.OnTheWay, "patrol/PM81-4",
                  "walking to its car, car lanes still ahead (the departure path): on the way, nothing to do");
            check(PatrolSweepRules.ModeOnTheWay(false, false, false, true, 30, 0) == Mode.Unknown &&
                  PatrolSweepRules.ModeOnTheWay(false, false, false, false, 0, 0) == Mode.Unknown, "patrol/PM81-5",
                  "a path pending or obsolete (vanilla plans again), or no element ahead: unknown, the next pass reads again");
            bool replan = PatrolSweepRules.ReplanOnTheWay(true, false, Mode.PathNoCar) && PatrolSweepRules.ReplanOnTheWay(true, false, Mode.Transit);
            bool hold = !PatrolSweepRules.ReplanOnTheWay(true, false, Mode.InCar) && !PatrolSweepRules.ReplanOnTheWay(true, false, Mode.OnTheWay) &&
                        !PatrolSweepRules.ReplanOnTheWay(true, false, Mode.Unknown) && !PatrolSweepRules.ReplanOnTheWay(false, false, Mode.Transit) &&
                        !PatrolSweepRules.ReplanOnTheWay(true, true, Mode.PathNoCar);
            check(replan && hold, "patrol/PM81-6",
                  "a car-planned caller not in its car where the plan needs it is planned again on foot once; in its car, on its way, unknown, " +
                  "planned on foot, or planned again already: no");

            // PR81: the ask's answer (hasArea, dayOver, replaced, replaces, standby, asked, jobs)
            check(PatrolSweepRules.ReplaceSkipOf(true, false, false, false, false, 2, 6) == Skip.None, "patrol/PR81-1",
                  "an ask with the day open, 2 of 6 asked: queued (its send writes the [replace] line)");
            check(PatrolSweepRules.ReplaceSkipOf(true, false, false, false, true, 2, 6) == Skip.Standby, "patrol/PR81-2",
                  "689747:5's case: a standby is the over-call itself: not queued, its own line");
            check(PatrolSweepRules.ReplaceSkipOf(true, false, true, false, true, 2, 6) == Skip.AlreadyAsked &&
                  PatrolSweepRules.ReplaceSkipOf(true, false, false, true, false, 2, 6) == Skip.IsReplacement &&
                  PatrolSweepRules.ReplaceSkipOf(true, false, false, false, false, 6, 6) == Skip.Cap &&
                  PatrolSweepRules.ReplaceSkipOf(true, true, false, false, false, 0, 6) == Skip.DayOver &&
                  PatrolSweepRules.ReplaceSkipOf(false, false, false, false, false, 0, 0) == Skip.NoArea, "patrol/PR81-3",
                  "the r57 / r64 order: no area, the day over, asked already, a replacement itself, a standby, the cap");
            bool texts = true;
            foreach (Skip s in (Skip[])Enum.GetValues(typeof(Skip)))
            {
                string t = PatrolSweepRules.ReplaceSkipText(s, 2, 2, 6, 6);
                texts &= s == Skip.None || s == Skip.AlreadyAsked ? t.Length == 0 : t.Length > 0 && t.IndexOf(';') < 0;
            }
            check(texts, "patrol/PR81-4", "every skipped ask but a second one has a [replace] answer (no semicolons in it)");
            string standby = PatrolSweepRules.ReplaceSkipText(Skip.Standby, 2, 2, 1, 6);
            check(standby.StartsWith("not needed", StringComparison.Ordinal) && standby.Contains("covered by 2 of 2 planned"), "patrol/PR81-5",
                  "the standby's line names the lift's cover in numbers: " + standby);

            // LF81: the load frames
            check(SkiCustodyRules.AdoptWaitsAFrame(true, 14, 0) && !SkiCustodyRules.AdoptWaitsAFrame(false, 14, 0), "custody/LF81-1",
                  "the frame that built the loops does not also adopt; the next frame adopts");
            check(!SkiCustodyRules.AdoptWaitsAFrame(true, 0, 0), "custody/LF81-2", "no loops known (AdoptWait's cap): nothing waits");
            check(!SkiCustodyRules.AdoptWaitsAFrame(true, 14, SkiCustodyRules.MaxAdoptHolds), "custody/LF81-3",
                  $"movers rebuilding frame after frame: after {SkiCustodyRules.MaxAdoptHolds} waits the adoption runs anyway");
            check(SkiCustodyRules.WarmNow(true, false, false, false, 3) && !SkiCustodyRules.WarmNow(true, false, true, false, 3) &&
                  !SkiCustodyRules.WarmNow(true, true, false, false, 3) && !SkiCustodyRules.WarmNow(true, false, false, true, 3) &&
                  !SkiCustodyRules.WarmNow(true, false, false, false, 0) && !SkiCustodyRules.WarmNow(false, false, false, false, 3), "custody/LF81-4",
                  "the release warm runs on a frame of its own: after the adoption, never with a loop build, a base station known");

            Sources(check);
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "r81/SRC81";
            string patrol = Path.Combine(Dir, "SkiPatrolSweepSystem.cs"), rider = Path.Combine(Dir, "SkiRiderSystem.cs"),
                   overlay = Path.Combine(Dir, "SkiMergeOverlaySystem.cs"), carrier = Path.Combine(Dir, "SkiCarrierSystem.cs"),
                   walk = Path.Combine(Dir, "SkiCarrierSystem.BootWalk.cs");
            foreach (string f in new[] { patrol, rider, overlay, carrier, walk })
                if (!check(File.Exists(f), W, f + " missing (run from the repo root)"))
                    return;
            string p = File.ReadAllText(patrol), r = File.ReadAllText(rider), o = File.ReadAllText(overlay), w = File.ReadAllText(walk),
                   c = File.ReadAllText(carrier);
            check(p.Contains("RecheckMode(p, body, now);") && p.Contains("PatrolSweepRules.ModeOnTheWay(") && p.Contains("PatrolSweepRules.ReplanOnTheWay(") &&
                  p.Contains("owner.m_ElementIndex"), W, "the mode is read again each pass from the vehicle and the path ahead (PathOwner.m_ElementIndex)");
            check(p.Contains("PatrolSweepRules.ReplaceSkipOf(") && p.Contains("PatrolSweepRules.ReplaceSkipText(") && !p.Contains("|| p.Standby || !m_Areas"),
                  W, "RequestReplacement answers every ask with a [replace] line (no silent return for a standby)");
            check(r.Contains("SkiCustodyRules.AdoptWaitsAFrame(") && r.Contains("SkiCustodyRules.WarmNow(") && r.Contains("UpdateAfterLoops();"), W,
                  "the rider system gives the loop build, the adoption and the warm a frame each");
            check(o.Contains("MergeRules.GrayNamesText(m_GrayNames, tooSmall)"), W, "the overlay's [cost] line names the first gray lots");
            check(w.Contains("s_Warm.Note(\"boot walk route build\");") && c.Contains("s_Warm.Start();") && c.Contains("s_Warm.Flush();"), W,
                  "the route path is compiled on a worker at the first Game preload (r101: the carrier system's WarmWalk), its line after the frame's timer");
        }
    }
}
