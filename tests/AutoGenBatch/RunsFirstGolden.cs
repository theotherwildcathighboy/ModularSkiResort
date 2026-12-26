// The runs-first golden (port round R0-c): the planner plans synthetic regions (V2Fixtures.Synthetic, in git, unlike the real
// heightmaps) and each plan's hash (RunsFirstResult.Hash) must be:
// - the same on a second run in the same process (no state leaks from one region into the next, the input is not changed),
// - the same with 1 reach-scan thread as with 4 (the Parallel.For writes its results by index),
// - the recorded constant below,
// - and every plain run carries the band scorecard v7 gives it (port step R2-p1: the rater's band of its ribbon).
// A planner change that moves a plan changes the constant on purpose: run the host, review the change on the real sets
// (rf / rf-golden), then record the new value printed in the FAIL line.

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace AutoGenBatch
{
    internal static partial class Program
    {
        private static readonly (string Id, ulong Hash)[] RfGolden =
        {
            ("Alpine1 full", 0x01b7743ce8a1361dUL),   // T251 (1.0.2): easier bands moved runs and connectors, not lifts
            ("Benched1 full", 0x83e758d57492bd63UL),  // r72: queue lines hang their end spans from the station anchors (L4 not shifted, L6 top 10 m)
            ("Steep1 full", 0xd5f8bfe5611e5c2fUL),    // 30 m from a lot to any other lift's line: L6's top 119 m off L2's line, L4 not shifted
        };

        private static void RunsFirstGoldenTests()
        {
            var cases = V2Fixtures.Synthetic();
            foreach (var (id, want) in RfGolden)
            {
                V2Case c = cases.First(x => x.Id == id);
                HeightSnapshot snap = c.Snap();
                var four = new RunsFirstOptions { ScanThreads = 4 };
                var one = new RunsFirstOptions { ScanThreads = 1 };
                var sw = System.Diagnostics.Stopwatch.StartNew();
                RunsFirstResult first = RunsFirst.PlanRegion(snap, c.Region, four, id);
                long ms = sw.ElapsedMilliseconds;
                ulong a = first.Hash();
                ulong b = RunsFirst.PlanRegion(snap, c.Region, four, id).Hash();
                ulong s = RunsFirst.PlanRegion(snap, c.Region, one, id).Hash();
                string where = "RunsFirstGolden " + id;
                Check(first.Runs.Count > 0 && first.Lifts.Count > 0, where, $"an empty plan ({first.Runs.Count} runs, {first.Lifts.Count} lifts)");
                Check(a == b, where, $"second run {b:x16} != first {a:x16}");
                Check(a == s, where, $"1 thread {s:x16} != 4 threads {a:x16}");
                Check(a == want, where, $"hash {a:x16} != recorded {want:x16}");
                Check(LotOverlaps(first) == 0, where, $"{LotOverlaps(first)} pair(s) of station lots overlap (T171)");
                Check(LotsBesideLines(first).Count == 0, where, "station lots beside another lift's line: " + string.Join(", ", LotsBesideLines(first)));
                // port step R2-p1: a plain run's band in the plan is the band scorecard v7 gives it (the rater on its ribbon)
                int differ = RunsFirst.BandDiffers(snap, first, out int plain, out double dkm);
                Check(differ == 0, where, $"the plan's band differs from the scorecard's on {differ} of {plain} plain run(s) ({dkm:F2} km)");
                Console.WriteLine($"REPORT rf golden {id}: {a:x16}, {first.Runs.Count} runs, {first.Lifts.Count} lifts, {first.Connectors.Count} connectors, {ms} ms");
            }
            RunsFirstPlannerTests();   // the planner object: two threads, cancel, progress (RunsFirstPlannerTests.cs)
        }
    }
}
