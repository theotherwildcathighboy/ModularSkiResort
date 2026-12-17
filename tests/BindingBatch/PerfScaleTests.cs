// PerfScaleTests - PerfScaleRules (r236, DECISIONS 1068): the early-outs that keep the mod's per-frame and periodic cost on OUR entities,
// never on the city's. Literal expectations (an oracle table, not the code's rules): a city with no sign / custody vehicle / depot route
// / ride pays nothing; the sign cache walks the city only when it is invalid or unwatched.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace BindingBatch
{
    internal static class PerfScaleTests
    {
        internal static void Run(Func<bool, string, string, bool> check)
        {
            // the sign cache: walk only when invalid or unwatched
            check(!PerfScaleRules.MustWalkGates(true, true), "perf gates", "a valid, watched cache must not walk");
            check(PerfScaleRules.MustWalkGates(false, true), "perf gates", "an invalid cache (load, a placed sign) walks");
            check(PerfScaleRules.MustWalkGates(true, false), "perf gates", "no live watch (Editor, trigger off) walks on every read");
            check(PerfScaleRules.MustWalkGates(false, false), "perf gates", "invalid and unwatched walks");

            var pos = new List<float2> { new float2(100, 0), new float2(float.NaN, float.NaN), new float2(10, 0), new float2(10, 0) };
            int n = PerfScaleRules.NearestGate(pos, float2.zero, out float d);
            check(n == 2 && Math.Abs(d - 10f) < 1e-4f, "perf nearest", "nearest = index 2 at 10 m (NaN never wins, ties keep the first), got " + n + " at " + d);
            n = PerfScaleRules.NearestGate(new List<float2>(), float2.zero, out d);
            check(n == -1 && float.IsPositiveInfinity(d), "perf nearest", "no sign: -1 and +inf");

            // the custody seat scan
            var S = PerfScaleRules.SeatScan.None;
            check(PerfScaleRules.SeatScanAction(false, true, true, true) == S, "perf seats", "no custody vehicle: never scans, even due / first / dev");
            check(PerfScaleRules.SeatScanAction(true, false, false, false) == S, "perf seats", "not due: nothing");
            check(PerfScaleRules.SeatScanAction(true, true, true, false) == PerfScaleRules.SeatScan.Now, "perf seats", "first scan of a load completes at once");
            check(PerfScaleRules.SeatScanAction(true, true, false, true) == PerfScaleRules.SeatScan.Now, "perf seats", "dev every-frame assert completes at once");
            check(PerfScaleRules.SeatScanAction(true, true, false, false) == PerfScaleRules.SeatScan.HarvestAndSchedule, "perf seats",
                "a normal due scan never waits on the main thread");

            // the group cut
            check(!PerfScaleRules.GroupCutRuns(true, false, false, true, out bool full) && !full, "perf groupcut", "no custody vehicle / cart: no pass");
            check(!PerfScaleRules.GroupCutRuns(false, true, false, true, out full), "perf groupcut", "not in game: no pass");
            check(PerfScaleRules.GroupCutRuns(true, true, true, false, out full) && full, "perf groupcut", "the gate opens: a full pass (the change filter lost the gap)");
            check(PerfScaleRules.GroupCutRuns(true, true, false, true, out full) && full, "perf groupcut", "the load's first frame: a full pass");
            check(PerfScaleRules.GroupCutRuns(true, true, false, false, out full) && !full, "perf groupcut", "steady state: changed chunks only");

            // the custody heal
            check(PerfScaleRules.HealPassRuns(1, false, false, false, false), "perf heal", "the load pass always runs");
            check(PerfScaleRules.HealPassRuns(2, false, false, false, false), "perf heal", "the second pass always runs");
            check(!PerfScaleRules.HealPassRuns(3, false, false, false, false), "perf heal", "a periodic pass with nothing of ours is skipped");
            check(PerfScaleRules.HealPassRuns(7, true, false, false, false), "perf heal", "a pass asked for at once always runs");
            check(PerfScaleRules.HealPassRuns(3, false, true, false, false) && PerfScaleRules.HealPassRuns(3, false, false, true, false) &&
                  PerfScaleRules.HealPassRuns(3, false, false, false, true), "perf heal", "a marked vehicle, a cart or an engaged citizen runs it");
            check(PerfScaleRules.HealCompletesAtOnce(1) && PerfScaleRules.HealCompletesAtOnce(2) && !PerfScaleRules.HealCompletesAtOnce(3),
                "perf heal", "only the load passes complete on the main thread");

            // the coach job: runs with a route / slot, then CoachCleanupTicks more ticks, then never
            check(PerfScaleRules.CoachJobRuns(1, 0, 0, out int left) && left == PerfScaleRules.CoachCleanupTicks, "perf coach", "a depot route runs and re-arms the cleanup");
            check(PerfScaleRules.CoachJobRuns(0, 2, 0, out left) && left == PerfScaleRules.CoachCleanupTicks, "perf coach", "a known slot runs");
            int runs = 0;
            left = PerfScaleRules.CoachCleanupTicks;
            for (int t = 0; t < 100; t++)
                if (PerfScaleRules.CoachJobRuns(0, 0, left, out left))
                    runs++;
            check(runs == PerfScaleRules.CoachCleanupTicks && left == 0, "perf coach",
                "after the last route: exactly CoachCleanupTicks runs, then none (got " + runs + ")");
            check(PerfScaleRules.CoachCleanupTicks >= 2 && PerfScaleRules.CoachCleanupTicks <= 16, "perf coach", "cleanup ticks in 2..16");
        }
    }
}
