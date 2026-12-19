// PerfScaleTests - PerfScaleRules: the early-outs that keep the mod's per-frame and periodic cost on OUR entities,
// never on the city's. Literal expectations (an oracle table, not the code's rules): a city with no sign / custody vehicle / depot route
// / ride pays nothing; the sign cache walks the city only when it is invalid or unwatched.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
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

            check(!PerfScaleRules.RunQueryOwned(false, false, false), "perf runquery", "a normal sweep uses the free query");
            check(PerfScaleRules.RunQueryOwned(true, false, false), "perf runquery", "the load pass uses the full query");
            check(PerfScaleRules.RunQueryOwned(false, true, false), "perf runquery", "every sweep after a failed load pass keeps the full query (flag stays)");
            check(PerfScaleRules.RunQueryOwned(false, false, true), "perf runquery", "a pending retry uses the full query");

            check(PerfScaleRules.SalePay(100, 500) == 100 && PerfScaleRules.SalePay(100, 40) == 40 && PerfScaleRules.SalePay(100, -5) == 0 && PerfScaleRules.SalePay(-3, 50) == 0,
                "perf sale pay", "a buyer pays the price, at most what it holds now, never below 0");
            check(PerfScaleRules.SaleSliceEnd(0, 3000, PerfScaleRules.SaleRowsPerTick) == 1024 && PerfScaleRules.SaleSliceEnd(2048, 3000, 1024) == 3000,
                "perf sale slice", "slices stay 1024 rows per tick (the debit moved into the slice, the slicing did not change)");

            check(PerfScaleRules.ReachKey(0.0) == 1 && PerfScaleRules.ReachKey(800.0) == 8 && PerfScaleRules.ReachKey(25000.0) == 250 && PerfScaleRules.ReachKey(99.0) == 1,
                "perf reach key", "a reach under 1 km keys to a nonzero value, so the census can read as seen");

            // the census walks the city only for the baseline, after a Created lift entity, or without a scope
            check(PerfScaleRules.CensusWalksCity(true, false, true), "perf census", "the load baseline walks the city");
            check(PerfScaleRules.CensusWalksCity(false, true, true), "perf census", "a Created lift edge / station walks the city");
            check(PerfScaleRules.CensusWalksCity(false, false, false), "perf census", "no scope yet walks the city");
            check(!PerfScaleRules.CensusWalksCity(false, false, true), "perf census", "an edit, a removal or the watchdog reads the scope only");
            check(PerfScaleRules.CensusAuditEvery == 16 && !PerfScaleRules.CensusAuditDue(0) && !PerfScaleRules.CensusAuditDue(1) &&
                  !PerfScaleRules.CensusAuditDue(15) && PerfScaleRules.CensusAuditDue(16) && !PerfScaleRules.CensusAuditDue(17) &&
                  PerfScaleRules.CensusAuditDue(32), "perf census audit", "every 16th watchdog build walks the city again (finds a lift made without Created)");

            uint lastSim = 7;
            check(PerfScaleRules.SimFramesAdvanced(7, ref lastSim) == 0 && PerfScaleRules.SimFramesAdvanced(8, ref lastSim) == 1 && lastSim == 8 &&
                  PerfScaleRules.SimFramesAdvanced(8, ref lastSim) == 0 && PerfScaleRules.SimFramesAdvanced(11, ref lastSim) == 3,
                  "perf paused", "a watchdog clock counts sim frames (paused: 0, three steps in one frame: 3)");
            lastSim = 1000;
            check(PerfScaleRules.SimFramesAdvanced(10, ref lastSim) == 0 && lastSim == 10 &&
                  PerfScaleRules.SimFramesAdvanced(5_000_000, ref lastSim) == PerfScaleRules.MaxSimFramesPerCall,
                  "perf paused", "a load (a step back or a jump) does not fire a watchdog at once");

            // a watchdog keeps its real-time pace at any frame rate: 4096 sim frames at 1x is 4096 / 60 s, at 60, 144 or 240 fps
            foreach (int fps in new[] { 30, 60, 144, 240 })
            {
                uint sim = 0, last = 0;
                long clock = 0;
                double timer = 0;
                int frames = 0;
                while (clock < 4096 && frames < 1_000_000)
                {
                    frames++;
                    timer += 60.0 / fps;                   // SimulationSystem: floor(m_Timer * 60) steps, the rest carried over
                    int steps = (int)Math.Floor(timer);
                    timer -= steps;
                    sim += (uint)steps;
                    clock += PerfScaleRules.SimFramesAdvanced(sim, ref last);
                }
                double seconds = frames / (double)fps;
                check(Math.Abs(seconds - 4096 / 60.0) < 0.5, "perf paused",
                      $"the 4096 watchdog fires after {seconds:F1} s at {fps} fps (expected {4096 / 60.0:F1} s)");
            }

            // the outing snapshot cadence cannot phase-lock: at 240 fps (1 step per 4 frames) it runs once per 32 sim frames
            {
                uint sim = 0, lastRun = unchecked(0u - 32u);
                int snaps = 0, frames = 0, longestGap = 0, sinceRun = 0;
                for (frames = 0; frames < 240 * 60; frames++)
                {
                    if (frames % 4 == 0)
                        sim++;
                    sinceRun++;
                    if (PerfScaleRules.SimDue(sim, ref lastRun, 32))
                    {
                        snaps++;
                        longestGap = Math.Max(longestGap, sinceRun);
                        sinceRun = 0;
                    }
                }
                // 60 s at 1x = 3600 sim frames = 112.5 periods; the first run is the load's
                check(snaps >= 112 && snaps <= 114 && longestGap <= 32 * 4, "perf snapshot",
                      $"240 fps: {snaps} snapshots in 60 s (expected about 113), longest gap {longestGap} frames (expected 128 at most)");
                uint paused = 500, lastPaused = 500 - 32;
                check(PerfScaleRules.SimDue(paused, ref lastPaused, 32) && !PerfScaleRules.SimDue(paused, ref lastPaused, 32) &&
                      !PerfScaleRules.SimDue(paused, ref lastPaused, 32), "perf snapshot", "paused, a snapshot runs at most once");
                uint back = 100, lastBack = 9000;
                check(PerfScaleRules.SimDue(back, ref lastBack, 32) && lastBack == 100, "perf snapshot", "a load to an earlier frame runs at once");
            }

            // the crash guard is never switched off: its Burst jobs sit in fallback classes, not in a system the layout guard disables
            string root = HubTriggerTests.FindRoot();
            if (check(root != null, "perf layout", "no repo root above " + AppContext.BaseDirectory))
            {
                string table = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "GameLayoutTable.cs"));
                Match owners = Regex.Match(table, @"Owners =\s*\{(.*?)\};", RegexOptions.Singleline);
                Match fallbacks = Regex.Match(table, @"Fallbacks =\s*\{(.*?)\};", RegexOptions.Singleline);
                check(owners.Success && fallbacks.Success, "perf layout", "table has an Owners and a Fallbacks block");
                if (owners.Success && fallbacks.Success)
                {
                    foreach (string nm in new[] { "SkiGroupCutSystem", "SkiRiderSystem", "SkiGroupCutBurst", "SkiSeatScanBurst" })
                        check(!owners.Groups[1].Value.Contains("\"" + nm + "\""), "perf layout", nm + " must never be in the switch-off list (riders seated and uncut = the BoardingJob crash)");
                    foreach (string nm in new[] { "SkiGroupCutBurst", "SkiSeatScanBurst" })
                        check(fallbacks.Groups[1].Value.Contains("\"" + nm + "\""), "perf layout", nm + " is a fallback owner (managed path when its structs resize)");
                }
            }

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
            // the pre-season sale: sliced apply
            check(PerfScaleRules.SaleSliceEnd(0, 5000, PerfScaleRules.SaleRowsPerTick) == PerfScaleRules.SaleRowsPerTick, "perf sale", "a slice is the budget");
            check(PerfScaleRules.SaleSliceEnd(4500, 5000, PerfScaleRules.SaleRowsPerTick) == 5000, "perf sale", "the last slice stops at the length");
            check(PerfScaleRules.SaleSliceEnd(0, 0, PerfScaleRules.SaleRowsPerTick) == 0, "perf sale", "no rows: an empty slice");
            check(PerfScaleRules.SaleSliceEnd(3, 10, 0) == 4 && PerfScaleRules.SaleSliceEnd(3, 10, -5) == 4, "perf sale", "a zero budget still moves one row (the sale finishes)");
            check(PerfScaleRules.SaleSliceEnd(int.MaxValue - 1, int.MaxValue, 1024) == int.MaxValue, "perf sale", "no overflow near int.MaxValue");
            int at = 0, slices = 0;
            while (at < 5000) { at = PerfScaleRules.SaleSliceEnd(at, 5000, PerfScaleRules.SaleRowsPerTick); slices++; }
            check(at == 5000 && slices == 5, "perf sale", "5000 rows apply in 5 slices of 1024 (got " + slices + ")");

            // the guest counter's map: only with a resort of ours
            check(!PerfScaleRules.MapWalkAllowed(false) && PerfScaleRules.MapWalkAllowed(true), "perf guests", "the target map walks only while something of ours exists");

            // the reach census
            int maxP = PerfScaleRules.ReachCensusMaxPasses;
            check(!PerfScaleRules.ReachCensusDue(100000, 100000, true, true, 0), "perf reach", "nothing changed: no job");
            check(!PerfScaleRules.ReachCensusDue(100500, 100000, true, true, 3), "perf reach", "0.5 % more households: no job");
            check(PerfScaleRules.ReachCensusDue(102000, 100000, true, true, 3), "perf reach", "2 % more households: job");
            check(PerfScaleRules.ReachCensusDue(98000, 100000, true, true, 3), "perf reach", "2 % fewer households: job");
            check(!PerfScaleRules.ReachCensusDue(7, 0, true, true, 1), "perf reach", "under 8 households moved: no job");
            check(PerfScaleRules.ReachCensusDue(8, 0, true, true, 1), "perf reach", "a city that grows from 0 reads again at 8");
            check(PerfScaleRules.ReachCensusDue(100000, 100000, false, true, 0), "perf reach", "a target moved: job");
            check(PerfScaleRules.ReachCensusDue(100000, 100000, true, false, 0), "perf reach", "the reach changed: job");
            check(!PerfScaleRules.ReachCensusSkips(true, 0), "perf reach", "pass job done: no skip");
            check(PerfScaleRules.ReachCensusSkips(false, 0), "perf reach", "pass job busy, no skip before: skip once");
            check(!PerfScaleRules.ReachCensusSkips(false, 1), "perf reach", "pass job busy again right after a skip: read (no starving)");
            int skips = 0, reads = 0;
            for (int u = 0; u < 100; u++)   // a pass job busy at every census update (aligned offsets)
            {
                if (PerfScaleRules.ReachCensusSkips(false, skips))
                    skips++;
                else
                {
                    skips = 0;
                    reads++;
                }
            }
            check(reads == 50, "perf reach", $"a pass job busy at every update still reads every second update (got {reads} of 100)");
            check(!PerfScaleRules.ReachCensusDue(100000, 100000, true, true, maxP - 1) && PerfScaleRules.ReachCensusDue(100000, 100000, true, true, maxP), "perf reach", "a reading ages out after ReachCensusMaxPasses");

            // a main-thread pass in a MainLoop phase (SkiSeasonDressSystem: due 32, early 8)
            check(!PerfScaleRules.QuietPassNow(23, true, 32, 8), "perf quiet pass", "a quiet frame before the early window: no pass");
            check(PerfScaleRules.QuietPassNow(24, true, 32, 8), "perf quiet pass", "a quiet frame in the early window: pass");
            check(!PerfScaleRules.QuietPassNow(31, false, 32, 8), "perf quiet pass", "a busy frame before due: no pass");
            check(PerfScaleRules.QuietPassNow(32, false, 32, 8), "perf quiet pass", "due on a busy frame: pass anyway (no starving)");
            check(PerfScaleRules.QuietPassNow(32, true, 32, 0) && !PerfScaleRules.QuietPassNow(31, true, 32, 0), "perf quiet pass", "no early window: the fixed cadence");
            int since = 0, passes = 0, maxGap = 0;
            for (int f = 0; f < 3200; f++)   // jobs busy on 9 frames of every 10: the gap never exceeds due
            {
                since++;
                if (PerfScaleRules.QuietPassNow(since, f % 10 == 0, 32, 8))
                {
                    maxGap = Math.Max(maxGap, since);
                    since = 0;
                    passes++;
                }
            }
            check(maxGap <= 32 && passes >= 100, "perf quiet pass", $"the longest gap stays at most 32 frames (got {maxGap}, {passes} passes)");
            since = 0;
            passes = 0;
            for (int f = 0; f < 3200; f++)   // always busy: the old cadence exactly
            {
                if (PerfScaleRules.QuietPassNow(++since, false, 32, 8))
                {
                    since = 0;
                    passes++;
                }
            }
            check(passes == 100, "perf quiet pass", $"always busy: one pass every 32 frames (got {passes} in 3200)");
        }
    }
}
