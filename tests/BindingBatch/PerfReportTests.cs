// PerfReportTests - SkiPerfReport.cs: the always-on perf self-report's window (aggregation, the 99th percentile, the top-3
// lists, the speed shares, the game-time stamp) and its line. Literal expectations, not the code's own formulas.

using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace BindingBatch
{
    internal static class PerfReportTests
    {
        internal static void Run(Func<bool, string, string, bool> check)
        {
            // buckets: 0.01 ms steps to 2 ms, 0.1 ms to 20 ms, 1 ms to 200 ms, then overflow
            check(SkiPerfWindow.BucketOf(0.0) == 0 && SkiPerfWindow.BucketOf(0.005) == 0 && SkiPerfWindow.BucketOf(0.015) == 1,
                "perf bucket", "0.01 ms steps at the bottom");
            check(SkiPerfWindow.BucketOf(1.999) == 199 && SkiPerfWindow.BucketOf(2.0) == 200 && SkiPerfWindow.BucketOf(19.99) == 379,
                "perf bucket", "the 0.1 ms band starts at 2 ms and ends below 20 ms");
            check(SkiPerfWindow.BucketOf(20.0) == 380 && SkiPerfWindow.BucketOf(199.5) == 559 && SkiPerfWindow.BucketOf(5000.0) == 560,
                "perf bucket", "the 1 ms band, then the overflow bucket");
            check(Math.Abs(SkiPerfWindow.BucketUpperMs(0) - 0.01) < 1e-9 && Math.Abs(SkiPerfWindow.BucketUpperMs(200) - 2.1) < 1e-9 &&
                  Math.Abs(SkiPerfWindow.BucketUpperMs(380) - 21.0) < 1e-9 && double.IsPositiveInfinity(SkiPerfWindow.BucketUpperMs(560)),
                "perf bucket", "upper edges");
            check(SkiPerfWindow.BucketOf(double.NaN) == 0 && SkiPerfWindow.BucketOf(-1.0) == 0, "perf bucket", "NaN and negatives land in bucket 0");

            check(SkiPerfWindow.SpeedBucket(0f) == 0 && SkiPerfWindow.SpeedBucket(1f) == 1 && SkiPerfWindow.SpeedBucket(2f) == 2 &&
                  SkiPerfWindow.SpeedBucket(3f) == 3 && SkiPerfWindow.SpeedBucket(8f) == 3 && SkiPerfWindow.SpeedBucket(float.NaN) == 0,
                "perf speed", "paused, 1x, 2x, 3x and above");

            check(SkiPerfWindow.GameTimeText(2027 * 12 + 0, 13 * 60 + 42) == "2027-01 13:42", "perf game time", "month key + minute");
            check(SkiPerfWindow.GameTimeText(2027 * 12 + 11, 5) == "2027-12 00:05", "perf game time", "December, just after midnight");
            check(SkiPerfWindow.GameTimeText(-1, 5) == "unknown" && SkiPerfWindow.GameTimeText(24000, -1) == "unknown", "perf game time", "unknown");

            // an empty window
            var w = new SkiPerfWindow(4);
            check(w.P99Ms() == 0.0 && w.Frames == 0, "perf window", "an empty window has no p99");

            // 100 frames: 98 at 0.5 ms, one at 3.05 ms, one at 40.2 ms; the p99 is the 99th frame (3.05 ms, bucket 3.0-3.1)
            for (int i = 0; i < 98; i++)
                w.AddFrame(0.5, 16.0, 1);
            bool worst1 = w.AddFrame(3.05, 33.0, 2);
            w.StampWorst(2027 * 12 + 1, 8 * 60);
            bool worst2 = w.AddFrame(40.2, 12.0, 0);
            check(worst1 && !worst2, "perf window", "the worst frame is the slowest whole frame, not our slowest");
            check(w.Frames == 100 && Math.Abs(w.ModSumMs - (49.0 + 3.05 + 40.2)) < 1e-9 && Math.Abs(w.ModMaxMs - 40.2) < 1e-9,
                "perf window", "frame count, sum and max");
            check(Math.Abs(w.P99Ms() - 3.1) < 1e-9, "perf window", "p99 = the upper edge of the 99th frame's bucket, got " + w.P99Ms());
            check(w.WorstMonthKey == 2027 * 12 + 1 && w.WorstMinute == 480 && Math.Abs(w.WorstFrameMs - 33.0) < 1e-9,
                "perf window", "the worst frame keeps its game time");

            // a frame over 250 ms counts as a hitch; a paused one is counted apart, and a paused worst frame says so
            var hitch = new SkiPerfWindow(2);
            hitch.AddFrame(0.1, 300.0, 1);
            hitch.AddFrame(0.1, 600.0, 0);
            hitch.AddFrame(0.1, 250.0, 0);
            check(hitch.Hitches == 2 && hitch.HitchesPaused == 1 && hitch.WorstPaused, "perf window", "hitches over 250 ms, paused apart, worst paused");
            check(hitch.Format(60.0, default, null).Contains("game time (paused); frames over 250 ms: 2 (1 paused)"), "perf window", "paused hitch words");

            // a p99 never above the max (one frame of 0.123 ms: bucket edge 0.13, max 0.123)
            var one = new SkiPerfWindow(2);
            one.AddFrame(0.123, 16.0, 1);
            check(Math.Abs(one.P99Ms() - 0.123) < 1e-9, "perf window", "p99 clamps to the max");

            // systems: the top 3 by total and by single update, ties keep the registration order
            int a = w.Register("SysA"), b = w.Register("SysB"), c = w.Register("SysC"), d = w.Register("SysD");
            check(a == 0 && d == 3 && w.Systems == 4, "perf systems", "slots in registration order");
            check(w.Register("SysE") == 3 && w.Systems == 4, "perf systems", "past the last slot every name shares it");
            long ms1 = Stopwatch.Frequency / 1000;   // 1 ms in ticks
            w.AddSystem(a, 10 * ms1);
            w.AddSystem(b, 30 * ms1);
            w.AddSystem(b, 30 * ms1);
            w.AddSystem(c, 50 * ms1);
            w.AddSystem(d, 1 * ms1);
            w.AddSystem(99, 1000 * ms1);   // out of range: dropped
            check(!w.Format(300.0, default, null).Contains("garbage collection in them"), "perf systems", "no collection, no word of it");
            w.AddSystem(a, 0, collected: true);
            w.AddSystem(d, 34 * ms1, collected: true);
            w.AddSystem(d, -34 * ms1);   // the totals below stay as they were
            w.AddPass(PerfPass.ChairRebuild, 2.5);
            w.AddPass(PerfPass.ChairRebuild, 0.5);
            w.AddPass(PerfPass.CensusBuild, 7.25);
            w.AddPass(PerfPass.TramRebuild, 0.1);
            w.AddPass(PerfPass.OwnershipSweep, 0.05);
            w.AddPass(PerfPass.SkierGraph, double.NaN);   // dropped

            var counts = new PerfCounts
            {
                Entities = 4850000, Signs = 1, Runs = 11, Trails = 9, Lifts = 3, Chairs = 200, Riders = 73,
                BurstOn = true, Gen0 = 3, Gen1 = 1, Gen2 = 0, HeapStartMb = 3007.74, HeapEndMb = 3012.31,
            };
            string line = w.Format(300.0, counts, null);
            check(line.StartsWith("Perf [self-report] 300 s, 100 frames", StringComparison.Ordinal), "perf line", "head: " + line);
            check(line.Contains("mean frame 16.13 ms (62.0 fps)"), "perf line", "the mean whole frame (98 x 16 + 33 + 12) / 100");
            check(line.Contains("The mod's main thread: 0.92 ms per frame = 5.7 % of the frame (p99 3.10 ms, max 40.20 ms; 4 systems timed)"),
                "perf line", "our share: " + line);
            check(line.Contains("Most per frame: SysB 0.60, SysC 0.50, SysA 0.10 ms"), "perf line", "top 3 by total (ms per frame)");
            check(line.Contains("Slowest single updates: SysC 50.00, SysB 30.00, SysA 10.00 ms"), "perf line", "top 3 by single update");
            check(line.Contains("SysA 10.00 ms. Updates with a garbage collection in them: 2, the longest other systems 34.00 ms. Periodic"), "perf line", "a collection is told apart from the slowest updates");
            check(line.Contains("Periodic passes by max: lift census build 7.25 ms (1x), chair loop rebuild 2.50 ms (2x), tram rebuild 0.10 ms (1x)"),
                "perf line", "top 3 passes by max, with counts");
            check(line.Contains("Worst frame (the whole game) 33.0 ms at 2027-02 08:00 game time"), "perf line", "worst frame + game time");
            check(line.Contains("Speed: paused 1 %, 1x 98 %, 2x 1 %, 3x 0 %"), "perf line", "speed shares");
            check(line.Contains("Entities 4,850,000; ours: 1 sign(s), 11 run(s), 9 trail(s), 3 lift(s), 200 chair(s), 73 rider(s)"),
                "perf line", "counts");
            check(line.Contains("Garbage collections: gen0 3, gen1 1, gen2 0 (managed heap 3007.7 -> 3012.3 MB). Burst on."), "perf line", "GC, heap and Burst");
            check(line.Contains("game time; frames over 250 ms: 0 (0 paused)"), "perf line", "hitch count: " + line);
            var noHeap = counts;
            noHeap.HeapStartMb = 0.0;
            check(w.Format(300.0, noHeap, null).Contains("gen2 0. Burst on."), "perf line", "an unknown heap is left out");
            check(line.IndexOf('\n') < 0 && line.IndexOf('—') < 0, "perf line", "one line, no em dash");

            string partial = w.Format(75.4, counts, "the city was left");
            check(partial.StartsWith("Perf [self-report] 75 s (partial: the city was left), ", StringComparison.Ordinal), "perf line", "partial head");

            // Reset keeps the names, clears the numbers
            w.Reset();
            check(w.Frames == 0 && w.ModMaxMs == 0.0 && w.WorstMonthKey == -1 && w.Systems == 4, "perf reset", "numbers cleared, names kept");
            string empty = w.Format(300.0, default, null);
            check(!empty.Contains("garbage collection in them"), "perf reset", "the collections are cleared");
            check(empty.Contains("Most per frame: none") && empty.Contains("Periodic passes by max: none ran") && empty.Contains("at unknown game time") &&
                  empty.Contains("Burst OFF (managed jobs)"), "perf reset", "an empty window still formats: " + empty);

            // every system of ours is timed: each OnUpdate is the wrapper (Begin, OnUpdateBody, End with its own class name)
            string root = HubTriggerTests.FindRoot();
            if (!check(root != null, "perf wrap", "no repo root above " + AppContext.BaseDirectory))
                return;
            int wrapped = 0;
            // void OnUpdate() systems and the JobHandle OnUpdate(JobHandle) tool systems (ToolBaseSystem)
            var wrapper = new Regex(@"protected override (?:void OnUpdate\(\)\s*\{\s*long perfT0 = SkiPerfMeter\.Begin\(\);\s*OnUpdateBody\(\);\s*" +
                                    @"|JobHandle OnUpdate\(JobHandle inputDeps\)\s*\{\s*long perfT0 = SkiPerfMeter\.Begin\(\);\s*JobHandle perfDeps = OnUpdateBody\(inputDeps\);\s*" +
                                    @")SkiPerfMeter\.End\(ref m_PerfSlot, nameof\((\w+)\), perfT0\);\s*(?:return perfDeps;\s*)?\}");
            foreach (string file in Directory.GetFiles(Path.Combine(root, "mod", "SkiResortMod"), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) || Path.GetFileName(file) == "SkiPerfReportSystem.cs")
                    continue;
                string text = File.ReadAllText(file);
                int overrides = Regex.Matches(text, @"override (?:void|JobHandle) OnUpdate\(").Count;
                MatchCollection found = wrapper.Matches(text);
                bool namesOk = true;
                foreach (Match m in found)
                    namesOk &= Regex.IsMatch(text, @"\bclass " + m.Groups[1].Value + @"\b");
                check(found.Count == overrides && namesOk, "perf wrap",
                      Path.GetFileName(file) + ": every OnUpdate is the SkiPerfMeter wrapper around OnUpdateBody, named after its class");
                wrapped += found.Count;
            }
            check(wrapped >= 150, "perf wrap", "the mod's systems are found and timed (" + wrapped + ")");
        }
    }
}
