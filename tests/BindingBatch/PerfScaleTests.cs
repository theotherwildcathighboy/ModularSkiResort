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
        /// <summary>A vehicle is removed at step 1000 with two passengers. Vanilla deletes the leader k steps later (k = 1..15) and the other
        /// passenger at step 1016. The next frame sees each deletion, and a walking follower gets the other passenger as its leader. Returns
        /// the cases in which the group cut does not run in that frame, so the follower boards the removed vehicle.</summary>
        private static int NewLeaderBoards(uint speed, bool withHold)
        {
            const uint removedAt = 1000u, otherGoes = 1016u;
            int boards = 0;
            for (uint k = 1; k <= 15; k++)
            {
                uint frame = removedAt;
                while (frame < removedAt + k)
                    frame += speed;   // the steps of one frame
                if (frame >= otherGoes)
                    continue;         // both passengers go in this frame: no new leader sits in the vehicle
                if (!PerfScaleRules.GroupCutRuns(true, false, withHold && PerfScaleRules.GoneHolds(true, removedAt, frame), true, false, out _))
                    boards++;
            }
            return boards;
        }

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
            check(!PerfScaleRules.GroupCutRuns(true, false, false, false, true, out bool full) && !full, "perf groupcut", "no custody vehicle / cart: no pass");
            check(!PerfScaleRules.GroupCutRuns(false, true, true, false, true, out full), "perf groupcut", "not in game: no pass");
            check(PerfScaleRules.GroupCutRuns(true, true, false, true, false, out full) && full, "perf groupcut", "the first custody vehicle: a full pass (the change filter lost the gap)");
            check(PerfScaleRules.GroupCutRuns(true, true, false, false, true, out full) && full, "perf groupcut", "the load's first frame: a full pass");
            check(PerfScaleRules.GroupCutRuns(true, true, false, false, false, out full) && !full, "perf groupcut", "steady state: changed chunks only");
            check(PerfScaleRules.GroupCutRuns(true, false, true, true, false, out full) && !full, "perf groupcut",
                "a removed vehicle with passengers opens the gate without a custody vehicle: changed chunks only");
            check(PerfScaleRules.GroupCutRuns(true, true, true, true, false, out full) && full, "perf groupcut",
                "the first custody vehicle inside the hold: still a full pass");
            check(!PerfScaleRules.GoneHolds(false, 0u, 0u), "perf groupcut", "nothing was removed: no hold");
            check(PerfScaleRules.GoneHolds(true, 1000u, 1032u) && !PerfScaleRules.GoneHolds(true, 1000u, 1033u), "perf groupcut",
                "the hold ends after 32 simulation steps");
            check(PerfScaleRules.GoneHolds(true, uint.MaxValue - 3u, 10u) && !PerfScaleRules.GoneHolds(true, 1000u, 900u), "perf groupcut",
                "the step counter may wrap; an older step (another load) holds nothing");
            foreach (uint speed in new[] { 1u, 2u, 4u, 8u })
            {
                check(NewLeaderBoards(speed, true) == 0, "perf groupcut", "a passenger of the removed vehicle becomes the leader: nobody follows it, speed " + speed);
                check(NewLeaderBoards(speed, false) == 16 - (int)speed, "perf groupcut",
                    "control without the hold: a follower boards unless both passengers go in the same frame, speed " + speed);
            }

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

            KeptListTests(check);
            CueScopeTests(check);
            ScanSourcePins(check);
        }

        // ------------------------------------------------------------ The kept lists against a full walk

        // A toy city. Group 0 building, 1 net edge, 2 area. Kinds as SkiRulesKind numbers do not matter here: 0 lift edge, 1..6 buildings,
        // 7 run, 8 cat track. Prefabs 1..6 are our buildings (kind = prefab), 10 a lift line, 20 a run, 21 a cat track; anything else is vanilla.
        private sealed class Ent
        {
            public int Id, Group, Prefab;
            public bool Owned, Temp, Alive = true;
        }

        private static int KindOfPrefab(int group, int prefab, bool owned)
        {
            switch (group)
            {
                case 0: return prefab >= 1 && prefab <= 6 ? prefab : -1;
                case 1: return !owned && prefab == 10 ? 0 : -1;
                case 2: return prefab == 20 ? 7 : prefab == 21 ? 8 : -1;
                default: return -1;
            }
        }

        // The old intake: every live, non-Temp entity of the three queries (an edge without Owner), its kind now, filtered by the mask
        private static List<int> FullWalk(List<Ent> city, int mask)
        {
            var into = new List<int>();
            for (int g = 0; g < 3; g++)
                foreach (Ent e in city)
                {
                    if (e.Group != g || !e.Alive || e.Temp || (g == 1 && e.Owned))
                        continue;
                    int k = KindOfPrefab(g, e.Prefab, e.Owned);
                    if (k >= 0 && (mask & (1 << k)) != 0)
                        into.Add(e.Id);
                }
            return into;
        }

        private static void KeptListTests(Func<bool, string, string, bool> check)
        {
            check(PerfScaleRules.IntakeReadsLists(true, true) && !PerfScaleRules.IntakeReadsLists(false, true) && !PerfScaleRules.IntakeReadsLists(true, false),
                "perf kept lists", "the intake reads the lists only with a live stamp system and valid lists (else it walks)");
            check(PerfScaleRules.StampWatchRuns(true, false) && !PerfScaleRules.StampWatchRuns(true, true) && !PerfScaleRules.StampWatchRuns(false, false),
                "perf kept lists", "the Created watch runs only while the lists are valid and not yet taken");
            check(PerfScaleRules.CensusAfterBuildingRuns(true) && !PerfScaleRules.CensusAfterBuildingRuns(false),
                "perf kept lists", "the census after building is a diagnostics read");

            var lists = new KeptLists<int>();
            check(!lists.Valid && lists.Add(0, 5, 3) && !lists.Add(0, 5, 3) && !lists.Add(1, 5, 0) && !lists.Add(0, 6, -1) && !lists.Add(3, 7, 1),
                "perf kept lists", "an entity is held once; kind -1 and a bad group are refused");
            lists.EndWalk();
            check(lists.Valid && lists.AddedAfterWalk == 0 && lists.Add(2, 9, 7) && lists.AddedAfterWalk == 1, "perf kept lists",
                "adds after the walk are counted as the watch's");
            lists.Invalidate();
            check(!lists.Valid && lists.Count(0) == 0 && lists.Count(2) == 0, "perf kept lists", "Invalidate drops the lists (the reader walks)");

            const int allMask = (1 << 9) - 1;
            int[] masks = { allMask, 1 << 4, (1 << 0) | (1 << 7) | (1 << 8), 1 << 2 };
            int scenarios = 0, equal = 0;
            for (int seed = 1; seed <= 40; seed++)
            {
                var rng = new System.Random(seed);
                var city = new List<Ent>();
                int next = 1;
                Ent Make(bool ours)
                {
                    int g = rng.Next(3);
                    int prefab = ours ? (g == 0 ? rng.Next(1, 7) : g == 1 ? 10 : (rng.Next(2) == 0 ? 20 : 21)) : rng.Next(30, 60);
                    var e = new Ent { Id = next++, Group = g, Prefab = prefab, Owned = g == 1 && rng.Next(5) == 0 };
                    city.Add(e);
                    return e;
                }
                for (int i = 0; i < 400; i++)
                    Make(rng.Next(8) == 0);
                for (int i = 0; i < 6; i++)   // tool previews: never walked, never watched
                    Make(true).Temp = true;

                // the load census: one walk of the three queries into the lists
                var kept = new KeptLists<int>();
                for (int g = 0; g < 3; g++)
                    foreach (Ent e in city)
                        if (e.Group == g && e.Alive && !e.Temp && !(g == 1 && e.Owned))
                            kept.Add(g, e.Id, KindOfPrefab(g, e.Prefab, e.Owned));
                kept.EndWalk();

                // frames until the intake: builds (ours and vanilla), bulldozes, a re-emit (copy + delete), a Created tag seen twice
                var createdThisFrame = new List<Ent>();
                for (int frame = 0; frame < 30; frame++)
                {
                    createdThisFrame.Clear();
                    int builds = rng.Next(4);
                    for (int b = 0; b < builds; b++)
                        createdThisFrame.Add(Make(rng.Next(3) == 0));
                    if (rng.Next(4) == 0)
                    {
                        Ent victim = city[rng.Next(city.Count)];
                        victim.Alive = false;
                    }
                    if (rng.Next(6) == 0)
                    {
                        Ent src = city.Find(x => x.Alive && !x.Temp && x.Group == 2 && KindOfPrefab(2, x.Prefab, false) >= 0);
                        if (src != null)
                        {
                            var copy = new Ent { Id = next++, Group = 2, Prefab = src.Prefab };
                            city.Add(copy);
                            createdThisFrame.Add(copy);
                            src.Alive = false;
                        }
                    }
                    // the watch at ModificationEnd: every Created, non-Temp entity of the frame (Owner'd edges classify to -1)
                    foreach (Ent e in createdThisFrame)
                        if (e.Alive && !e.Temp)
                            kept.Add(e.Group, e.Id, KindOfPrefab(e.Group, e.Prefab, e.Owned));
                    if (frame == 0)   // the census frame's own Created entities are walked AND watched: still once
                        foreach (Ent e in city)
                            if (e.Alive && !e.Temp && !(e.Group == 1 && e.Owned))
                                kept.Add(e.Group, e.Id, KindOfPrefab(e.Group, e.Prefab, e.Owned));
                }

                var byId = new Dictionary<int, Ent>();
                foreach (Ent e in city)
                    byId[e.Id] = e;
                foreach (int mask in masks)
                {
                    scenarios++;
                    // the new intake: the held entities of a targeted kind, each re-checked (alive, not Temp, its kind now)
                    var fromLists = new List<int>();
                    for (int g = 0; g < KeptLists<int>.GroupCount; g++)
                        for (int i = 0; i < kept.Count(g); i++)
                        {
                            if ((mask & (1 << kept.KindAt(g, i))) == 0)
                                continue;
                            Ent e = byId[kept.EntityAt(g, i)];
                            int k = e.Alive && !e.Temp ? KindOfPrefab(e.Group, e.Prefab, e.Owned) : -1;
                            if (k >= 0 && (mask & (1 << k)) != 0)
                                fromLists.Add(e.Id);
                        }
                    List<int> walk = FullWalk(city, mask);
                    var seen = new HashSet<int>();
                    bool noDup = fromLists.TrueForAll(seen.Add);
                    if (noDup && fromLists.Count == walk.Count && PerfScaleRules.SetDifference(fromLists, walk, new HashSet<int>()) == 0)
                        equal++;
                    else
                        check(false, "perf kept lists", $"seed {seed} mask {mask}: lists {fromLists.Count} vs walk {walk.Count}, dup {!noDup}");
                }
            }
            check(equal == scenarios && scenarios == 160, "perf kept lists",
                $"the intake from the kept lists equals a full walk in {equal} of {scenarios} scenarios (builds, bulldozes, re-emits, previews)");

            // an entity of ours made WITHOUT a Created tag (another mod's direct instantiation) is what the lists cannot see: the
            // diagnostics check and the fallback walk exist for it
            var keptMiss = new KeptLists<int>();
            keptMiss.Add(0, 1, 2);
            keptMiss.EndWalk();
            var fromMiss = new List<int>();
            keptMiss.CopyKinds(allMask, fromMiss, null);
            check(PerfScaleRules.SetDifference(fromMiss, new List<int> { 1, 2 }, new HashSet<int>()) == 1, "perf kept lists",
                "a silent add is one difference against the walk (the [intake check] line shows it)");

            var copy2 = new List<int>();
            var mixed = new KeptLists<int>();
            mixed.Add(2, 30, 7);
            mixed.Add(0, 10, 4);
            mixed.Add(1, 20, 0);
            mixed.Add(0, 11, 2);
            mixed.CopyKinds((1 << 4) | (1 << 0) | (1 << 7), copy2, x => x != 20);
            check(copy2.Count == 2 && copy2[0] == 10 && copy2[1] == 30, "perf kept lists",
                "CopyKinds keeps group order (buildings, edges, areas), the kind mask and the live filter");
            int[] counts = new int[9];
            mixed.CountKinds(counts);
            check(counts[7] == 1 && counts[4] == 1 && counts[0] == 1 && counts[2] == 1, "perf kept lists", "CountKinds per kind");
        }

        // ------------------------------------------------------------ The lift power cue scope against the city walk

        private static void CueScopeTests(Func<bool, string, string, bool> check)
        {
            check(PerfScaleRules.PowerCueWalksCity(true, true, false, 1), "perf cue scope", "the load's first pass walks");
            check(PerfScaleRules.PowerCueWalksCity(false, false, false, 5), "perf cue scope", "a census that is not current walks");
            check(PerfScaleRules.PowerCueWalksCity(false, true, true, 5), "perf cue scope", "after a miss the load keeps walking");
            check(!PerfScaleRules.PowerCueWalksCity(false, true, false, 5) && !PerfScaleRules.PowerCueWalksCity(false, true, false, 31) &&
                  PerfScaleRules.PowerCueWalksCity(false, true, false, 32) && PerfScaleRules.PowerCueWalksCity(false, true, false, 64) &&
                  !PerfScaleRules.PowerCueWalksCity(false, true, false, 0), "perf cue scope", "the audit walks every 32nd status pass, the rest read the scope");

            // Edges: id -> (prefab, powered, temp). Prefab 1 lift line, 2 marker, 3 road. Stations hold sub-nets (marker edges and nodes).
            const int line = 1, marker = 2;
            for (int seed = 1; seed <= 20; seed++)
            {
                var rng = new System.Random(seed * 7);
                var prefab = new Dictionary<int, int>();
                var powered = new HashSet<int>();
                var temp = new HashSet<int>();
                var stations = new List<int>();
                var subNets = new Dictionary<int, List<int>>();
                var liftEdges = new List<int>();
                int id = 1000;
                for (int i = 0; i < 300; i++)   // roads, some powered
                {
                    prefab[++id] = 3;
                    if (rng.Next(2) == 0) powered.Add(id);
                }
                for (int s = 0; s < 4; s++)
                {
                    int st = ++id;
                    stations.Add(st);
                    var subs = new List<int>();
                    for (int k = 0; k < 3; k++)
                    {
                        int m = ++id;
                        prefab[m] = k == 2 ? 999 : marker;   // a node (not an edge: no prefab of ours)
                        if (rng.Next(4) != 0) powered.Add(m);
                        subs.Add(m);
                    }
                    if (rng.Next(3) == 0)   // a station stub of a lift-line prefab: in the census edges AND the sub-nets
                    {
                        int stub = ++id;
                        prefab[stub] = line;
                        powered.Add(stub);
                        subs.Add(stub);
                        liftEdges.Add(stub);
                    }
                    subNets[st] = subs;
                }
                for (int i = 0; i < 25; i++)   // lift line sections, mostly powered
                {
                    int e = ++id;
                    prefab[e] = line;
                    if (rng.Next(5) != 0) powered.Add(e);
                    liftEdges.Add(e);
                }
                int preview = ++id;   // a Temp lift edge: never in the census, never in the walk
                prefab[preview] = line;
                powered.Add(preview);
                temp.Add(preview);

                bool IsCue(int e) => prefab.TryGetValue(e, out int p) && (p == line || p == marker) && powered.Contains(e) && !temp.Contains(e);
                var walk = new List<int>();
                foreach (KeyValuePair<int, int> kv in prefab)
                    if (IsCue(kv.Key))
                        walk.Add(kv.Key);
                var scope = new List<int>();
                PerfScaleRules.CueEdgeScope(liftEdges, stations, (st, into) => { into.AddRange(subNets[st]); return subNets[st].Count; }, IsCue,
                    new List<int>(), new HashSet<int>(), scope);
                var dupCheck = new HashSet<int>();
                check(scope.TrueForAll(dupCheck.Add) && PerfScaleRules.SetDifference(scope, walk, new HashSet<int>()) == 0, "perf cue scope",
                    $"seed {seed}: the census scope ({scope.Count}) equals the city walk ({walk.Count}), each edge once");

                // a marker edge outside every station (another mod) is a miss the audit sees
                int stray = ++id;
                prefab[stray] = marker;
                powered.Add(stray);
                walk.Add(stray);
                check(PerfScaleRules.SetDifference(scope, walk, new HashSet<int>()) == 1, "perf cue scope", $"seed {seed}: a stray marker is one difference");

                // a lift section deleted this frame: the census built at once without it, the walk (no Deleted filter) still holds it
                walk.Remove(stray);
                int deleted = liftEdges.Find(x => IsCue(x));
                if (deleted == 0)
                    continue;
                var scopeAfter = new List<int>(scope);
                scopeAfter.Remove(deleted);
                var keptA = new List<int>();
                var keptB = new List<int>();
                check(PerfScaleRules.SetDifference(scopeAfter, walk, new HashSet<int>()) == 1 &&
                      PerfScaleRules.CueAuditDifference(scopeAfter, walk, x => x == deleted, keptA, keptB, new HashSet<int>()) == 0 &&
                      keptA.Count == keptB.Count && keptB.Count == walk.Count - 1, "perf cue scope",
                      $"seed {seed}: an edge deleted this frame is no audit miss (only in the walk)");
                walk.Add(stray);
                check(PerfScaleRules.CueAuditDifference(scopeAfter, walk, x => x == deleted, keptA, keptB, new HashSet<int>()) == 1,
                      "perf cue scope", $"seed {seed}: a stray marker is still a miss beside a deleted edge");
            }
        }

        // ------------------------------------------------------------ The systems read the lists, not the city

        private static void ScanSourcePins(Func<bool, string, string, bool> check)
        {
            string root = HubTriggerTests.FindRoot();
            if (!check(root != null, "perf scan pins", "no repo root above " + AppContext.BaseDirectory))
                return;
            string Src(string file) => File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", file));
            string sync = Src("SkiSyncSystem.cs");
            check(sync.Contains("m_Stamp.TakeLoadLists()") && sync.Contains("m_Stamp.WalkOurs(") && !sync.Contains("m_Edges") &&
                  !sync.Contains("m_Areas") && !sync.Contains("m_Buildings.ToEntityArray"), "perf scan pins",
                  "the Sync intake reads the kept lists (fallback: the stamp's walk), no own walk of edges / areas / buildings");
            string stamp = Src("SkiRulesStampSystem.cs");
            check(stamp.Contains("PerfScaleRules.CensusAfterBuildingRuns(") && stamp.Contains("WalkOurs(m_Lists)") && stamp.Contains("m_Lists.Invalidate()"),
                "perf scan pins", "the stamp census fills the lists once, gates the after-building walk, and invalidates on a throw");
            // The wiring the toy cities cannot see: the watch runs every frame from the census to the intake, the take adds this frame's
            // Created first, and the intake releases the lists (a mutation that drops the per-frame watch call passed every other check)
            check(Regex.IsMatch(stamp, @"if \(PerfScaleRules\.StampWatchRuns\(m_Lists\.Valid, m_ListsReleased\) && !m_CreatedAny\.IsEmptyIgnoreFilter\)\s*WatchCreated\(\);") &&
                  Regex.IsMatch(stamp, @"internal KeptLists<Entity> TakeLoadLists\(\)\s*\{[^}]*?if \(!m_CreatedAny\.IsEmptyIgnoreFilter\)\s*WatchCreated\(\);") &&
                  Regex.IsMatch(stamp, @"if \(!m_LoadCensusDone && m_Ownership\.PrefabSetsReady\)\s*\{[^}]*?WalkOurs\(m_Lists\);"),
                "perf scan pins", "the Created watch runs per frame while the lists are open, the take adds this frame's Created, the census fills m_Lists");
            check(Regex.IsMatch(sync, @"if \(m_IntakeFromLists\)\s*m_Stamp\.ReleaseLoadLists\(\);") && sync.IndexOf("TakeSource();", StringComparison.Ordinal) >= 0 &&
                  sync.IndexOf("TakeSource();", StringComparison.Ordinal) < sync.IndexOf("CollectIntake();", StringComparison.Ordinal),
                "perf scan pins", "the intake takes its source before it collects and releases the lists after (the watch stops)");
            string lv = Src("StationLvIconSystem.cs");
            check(lv.Contains("LiftCensusSystem.StationArrays(") && !lv.Contains("m_IconQuery.ToEntityArray"), "perf scan pins",
                "the LV icon poll takes its stations from the census (the icon query is the fallback only)");
            string cue = Src("LiftPowerCueSystem.cs");
            check(cue.Contains("CopyLiftEdges(") && cue.Contains("PerfScaleRules.PowerCueWalksCity(") && cue.Contains("PerfScaleRules.CueEdgeScope(") &&
                  cue.Contains("PerfScaleRules.CueAuditDifference("),
                "perf scan pins", "the power cue edge pass reads the census scope, walks only by PowerCueWalksCity");
            string bind = Src("SkiRunBindTriggerSystem.cs");
            check(Regex.IsMatch(bind, @"if \(m_Disabled \|\| !m_Armed\)\s*return;\s*SwitchToTrailTool\(\);") && bind.Contains("? m_TrailTool.ActivateCatTrack(source) : m_TrailTool.ActivateStroke(source)"),
                "run prefab switch", "a run prefab in the area tool (Find It) opens the trail tool: no new 1.0 run, no fee without a text");
            check(bind.Contains("m_AreaTool.mode = AreaToolSystem.Mode.Edit;"),
                "run prefab switch", "should the trail tool not open, the area tool never stays in Replace mode: the old run would lose its binding");
            check(bind.Contains("m_Ownership.CopyGates(") && !bind.Contains("m_AllBuildings"), "perf scan pins",
                "sign naming reads the sign cache, no building query");
            string jobs = Src("MountainJobsSystem.cs");
            check(jobs.Contains("m_Ownership.CopyGates(") && jobs.Contains("PrefabSetsReady"), "perf scan pins",
                "the MountainJobs load scan reads the sign cache (the WorkProvider walk is the fallback only)");
        }
    }
}
