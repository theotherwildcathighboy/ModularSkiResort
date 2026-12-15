// MB-RG (1.1 S1b): the run graph on the converted Corwen and torture 1.0.5 layouts. Each saved run is planned (TrailConvertRules.Plan, as
// MB-C), every planned trail becomes a graph run in skiing order (downhill by the run's own terrain heights), every bowl its fall lines
// (CoverageRules.FallLines, one group per bowl). The fixtures hold no lift stations, so the numbers are:
//   * lift-independent: the share of run ends that lead onto another run (before S1b: 0, a run end only had a lift base).
//   * with SYNTHETIC lift bases at the valley floor (every run end within ValleyBandM of the lowest end, merged within ValleyMergeM; a base
//     at the end's height): the share of run ends that reach a lift, S1a's rule (a base within BottomReachM) against S1b's (a base, a
//     run-out or other runs to one). Synthetic: the merge pass reads the real share in game (bridge op skier graph).
// Prints one line per set; checks: chaining never loses a lift end, both layouts gain run-to-run ends, Corwen's Spur is a Split (MB-RG-SPLIT).

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using TrailSpikes;
using Unity.Mathematics;

namespace MigrationBatch
{
    internal static partial class Program
    {
        private const float ValleyBandM = 10f, ValleyMergeM = 100f;

        private static void RunGraphSaves()
        {
            const string W = "MB-RG";
            foreach (string set in new[] { "corwen-1.0.5", "torture-1.0.5" })
            {
                string source = set.StartsWith("corwen") ? "corwen" : "torture";
                List<RunShape> shapes = Corpus.Realized(Data(set + ".rings"), source);
                Dictionary<string, Corpus.SavedRun> meta = Corpus.SavedMeta(Data(set + ".tsv"), set);
                var runs = new List<GraphRun>();
                var names = new List<string>();
                int group = 0, bowls = 0, bowlLines = 0;
                foreach (RunShape s in shapes)
                {
                    meta.TryGetValue(s.Id, out Corpus.SavedRun m);
                    int kind = KindOf(s.Kind);
                    if (m != null && m.Prefab != null)
                        kind = m.Prefab.Contains("CatTrack") ? (int)RunKind.CatTrack : m.Prefab.Contains("Natural") ? (int)RunKind.Natural
                            : m.Prefab.Contains("Night") ? (int)RunKind.Night : m.Prefab.Contains("Snow") ? (int)RunKind.Snowmaking : (int)RunKind.Groomed;
                    Func<float2, float> h = HeightOf(s);
                    ConvertPlan p = TrailConvertRules.Plan(Old(s, m?.Paid ?? 0, 0, kind), h);
                    foreach (ConvertTrail t in p.Trails)
                    {
                        if (t.Kind == TrailRules.TrailBowl)
                        {
                            BowlLines lines = t.Mask != null ? CoverageRules.FallLines(CoverageRules.Grid(t.Mask), h) : null;
                            if (lines == null)
                                continue;
                            bowls++;
                            int g = group++;
                            foreach (TrailShape line in lines.Lines)
                            {
                                runs.Add(new GraphRun { Shape = line, EndY = h(line.Pos[line.Count - 1]), Band = (sbyte)t.Rating, Bowl = true, Group = g });
                                names.Add(s.Id + "/bowl");
                                bowlLines++;
                            }
                            continue;
                        }
                        if (t.Shape == null || t.Shape.Count < 2)
                            continue;
                        TrailShape shape = Downhill(t.Shape, h);
                        runs.Add(new GraphRun { Shape = shape, EndY = h(shape.Pos[shape.Count - 1]), Band = (sbyte)t.Rating, Group = group++ });
                        names.Add(s.Id);
                    }
                }
                Check(runs.Count > 0, W, $"{set}: no graph runs");
                if (runs.Count == 0)
                    continue;

                // lift-independent
                RunGraph free = SkiRunGraphRules.Build(runs, new List<GraphLift>());
                float onto = free.Ends == 0 ? 0f : free.ToRun / (float)free.Ends;

                // synthetic valley bases
                float lowest = runs.Min(r => r.EndY);
                var lifts = new List<GraphLift>();
                foreach (GraphRun r in runs)
                {
                    if (r.EndY > lowest + ValleyBandM)
                        continue;
                    float2 end = r.Shape.Pos[r.Shape.Count - 1];
                    if (lifts.Any(l => math.distance(l.Base, end) <= ValleyMergeM))
                        continue;
                    lifts.Add(new GraphLift { Base = end, BaseY = r.EndY, Top = end, TopY = r.EndY });
                }
                RunGraph g2 = SkiRunGraphRules.Build(runs, lifts);
                int s1a = 0;
                for (int i = 0; i < runs.Count; i++)
                    if (g2.First(i, RunExitKind.LiftBase).Kind == RunExitKind.LiftBase)
                        s1a++;
                float before = s1a / (float)g2.Ends, after = SkiRunGraphRules.LiftShare(g2);
                Check(after >= before, W, $"{set}: chaining lost lift ends ({after:P0} < {before:P0})");
                Check(free.ToRun > 0, W, $"{set}: no run end leads onto another run");
                int maxHops = MaxHops(g2);
                Check(maxHops <= SkiRunGraphRules.MaxHops, W, $"{set}: a route of {maxHops} hops passes MaxHops");
                Console.WriteLine($"  MB-RG {set}: {runs.Count} graph runs ({bowls} bowls, {bowlLines} fall lines); run ends onto another run " +
                                  $"{free.ToRun} of {free.Ends} = {onto:P0} (S1a: 0 %); with {lifts.Count} synthetic valley bases: reach a lift S1a " +
                                  $"{s1a} = {before:P0}, S1b {after:P0} (to a base {g2.ToLift}, onto a run {g2.ToRun}, run-out {g2.RunOut}, nowhere {g2.Nowhere}); " +
                                  $"longest route {maxHops} hops");
                OpenPassBench(set, runs, lifts);
                MemoBench(set, runs, lifts);
                SplitChecks(set, runs, free);
                if (s_Table)
                    for (int i = 0; i < runs.Count; i++)
                        Console.WriteLine($"    {set} {i,3} {names[i],-24} endY {runs[i].EndY,7:F1} reach {(g2.ReachesLift[i] ? "yes" : "no ")} exits " +
                                          string.Join(" ", g2.Exits[i].Select(e => ExitText(e))) + " " + StartText(runs, i));
            }
        }

        private static string ExitText(RunExit e) =>
            (e.Kind == RunExitKind.LiftBase ? "L" : e.Kind == RunExitKind.LiftRunOut ? "O" : e.Kind == RunExitKind.Split ? "S" : "R") + e.Target +
            (e.Kind == RunExitKind.Split ? ":" + e.LeaveM.ToString("F0") : "") +
            (e.Kind == RunExitKind.Run || e.Kind == RunExitKind.Split ? "@" + e.EntryM.ToString("F0") : "");

        /// <summary>The table's start column: the start's nearest spine of another run, the arc there, and the gap between the two corridors'
        /// edges (negative: they overlap; the Split rule takes up to SkiRunGraphRules.JoinMarginM).</summary>
        private static string StartText(List<GraphRun> runs, int i)
        {
            float2 st = runs[i].Shape.Pos[0];
            float bestD = float.MaxValue, bestAt = 0f, bestW = 0f;
            int host = -1;
            for (int k = 0; k < runs.Count; k++)
            {
                if (k == i || runs[k].Group == runs[i].Group)
                    continue;
                float d = TrailRules.DistanceToSpine(runs[k].Shape, st, out float at, out float w);
                if (d < bestD)
                {
                    bestD = d;
                    bestAt = at;
                    bestW = w;
                    host = k;
                }
            }
            return host < 0 ? "" : $"start: host {host} at {bestAt:F0}/{TrailRules.LengthM(runs[host].Shape):F0} m, {bestD:F1} m off, " +
                                   $"edge gap {bestD - 0.5f * (bestW + runs[i].Shape.Width[0]):F1} m";
        }

        /// <summary>MB-RG-SPLIT: the forks of a converted layout (a trail that starts in another trail's corridor). Corwen: Lake Wood Spur
        /// starts beside the Sawmill (about 7 m between the corridors' edges) and the Sawmill beside the Promenade (overlapping): both
        /// Split exits must exist (TrailRules.CorridorMarginM), or Lift 4 at the Spur's end has no way in.</summary>
        private static void SplitChecks(string set, List<GraphRun> runs, RunGraph free)
        {
            const string W = "MB-RG-SPLIT";
            var into = new int[runs.Count];
            for (int i = 0; i < runs.Count; i++)
                foreach (RunExit e in free.Exits[i])
                    if (e.Kind == RunExitKind.Split)
                        into[e.Target]++;
            int branched = into.Count(n => n > 0);
            Console.WriteLine($"  MB-RG-SPLIT {set}: {free.Splits} Split exits, {branched} runs entered from another run's corridor");
            if (!set.StartsWith("corwen"))
                return;
            int spur = NearestCenter(runs, new float2(-606f, -2391f)), sawmill = -1;
            for (int i = 0; i < runs.Count && spur >= 0; i++)
                foreach (RunExit e in free.Exits[i])
                    if (e.Kind == RunExitKind.Split && e.Target == spur)
                        sawmill = i;
            Check(spur >= 0 && sawmill >= 0, W, $"{set}: the Spur ({spur}) has no Split from a host");
            if (sawmill >= 0)
                Check(into[sawmill] > 0, W, $"{set}: the Spur's host ({sawmill}) is not entered from a run either");
        }

        private static int NearestCenter(List<GraphRun> runs, float2 at)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].Bowl)
                    continue;
                float2 c = float2.zero;
                for (int k = 0; k < runs[i].Shape.Count; k++)
                    c += runs[i].Shape.Pos[k];
                float d = math.distance(c / runs[i].Shape.Count, at);
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return bestD < 100f ? best : -1;
        }

        /// <summary>MB-RG-PERF (r14): the host benchmark of the graph's two halves on a layout. Synthetic tops: each valley base gets the start
        /// of the highest run still free as its top station, and its top runs are the runs that start within GlideMaxM of it (StartsAtTop's
        /// reach, without the terrain test). Measured: the geometry (BuildGeometry, the full rebuild of r13) and one closure change (flip
        /// one run's open flag, then WithOpen + BuildLifts over the open top runs + Reachable: the system's open pass without the hub
        /// calls), the median and the max of 60 flips after a warm-up. Corwen: the closure change must stay under 1 ms (the r14 target).</summary>
        private static void OpenPassBench(string set, List<GraphRun> runs, List<GraphLift> valley)
        {
            const string W = "MB-RG-PERF";
            var lifts = new List<GraphLift>();
            var used = new HashSet<int>();
            foreach (GraphLift b in valley)
            {
                int best = -1;
                float bestY = float.MinValue;
                for (int i = 0; i < runs.Count; i++)
                {
                    float y = runs[i].EndY + TrailRules.LengthM(runs[i].Shape) * 0.3f;   // a start height proxy: the end + a 30 % mean grade
                    if (!used.Contains(i) && y > bestY)
                    {
                        bestY = y;
                        best = i;
                    }
                }
                if (best < 0)
                    break;
                used.Add(best);
                lifts.Add(new GraphLift { Base = b.Base, BaseY = b.BaseY, Top = runs[best].Shape.Pos[0], TopY = bestY });
            }
            var allTop = new List<List<int>>();
            foreach (GraphLift l in lifts)
            {
                var t = new List<int>();
                for (int i = 0; i < runs.Count; i++)
                    if (math.distance(runs[i].Shape.Pos[0], l.Top) <= SkiCarrierRules.GlideMaxM)
                        t.Add(i);
                allTop.Add(t);
            }
            var sw = new System.Diagnostics.Stopwatch();
            RunGraph geo = null;
            var geoMs = new List<double>();
            for (int k = 0; k < 7; k++)
            {
                sw.Restart();
                geo = SkiRunGraphRules.BuildGeometry(runs, lifts);
                sw.Stop();
                geoMs.Add(sw.Elapsed.TotalMilliseconds);
            }
            var openMs = new List<double>();
            var rnd = new System.Random(14);
            var openTop = new List<List<int>>();
            int changedReach = 0;
            bool[] lastReach = null;
            for (int k = 0; k < 70; k++)
            {
                GraphRun flip = runs[rnd.Next(runs.Count)];
                flip.Open = !flip.Open;
                sw.Restart();
                RunGraph g = SkiRunGraphRules.WithOpen(geo, runs);
                openTop.Clear();
                foreach (List<int> t in allTop)
                {
                    var o = new List<int>();
                    foreach (int r in t)
                        if (runs[r].Open)
                            o.Add(r);
                    openTop.Add(o);
                }
                LiftGraph lg = SkiRunGraphRules.BuildLifts(lifts, openTop, g, runs);
                bool[] reach = SkiRunGraphRules.Reachable(g, lg, null, out _);
                sw.Stop();
                if (k >= 10)
                    openMs.Add(sw.Elapsed.TotalMilliseconds);
                if (lastReach != null && !reach.SequenceEqual(lastReach))
                    changedReach++;
                lastReach = reach;
            }
            foreach (GraphRun r in runs)
                r.Open = true;
            geoMs.Sort();
            openMs.Sort();
            double geoMed = geoMs[geoMs.Count / 2], openMed = openMs[openMs.Count / 2], openMax = openMs[openMs.Count - 1];
            Console.WriteLine($"  MB-RG-PERF {set}: {runs.Count} graph runs, {lifts.Count} lifts with synthetic tops ({allTop.Sum(t => t.Count)} top runs): " +
                              $"geometry (full rebuild) median {geoMed:F2} ms; one closure change (WithOpen + BuildLifts + Reachable) median {openMed:F3} ms, " +
                              $"max {openMax:F3} ms over {openMs.Count} flips ({changedReach} changed the reachable set); ratio {geoMed / Math.Max(openMed, 1e-6):F0}x");
            if (set.StartsWith("corwen"))
                Check(openMed < 1.0, W, $"{set}: one closure change takes {openMed:F3} ms (median), the target is under 1 ms");
            Check(openMed < geoMed, W, $"{set}: the open pass ({openMed:F3} ms) is not cheaper than the geometry ({geoMed:F2} ms)");
        }

        /// <summary>MB-RG-MEMO: the geometry on the layout's spines at the carrier system's 2 m step (SkiCarrierRules.PackStepM), a full build
        /// against the build after one run's end moved 3 m with a SpineDistanceMemo (SkiCarrierSystem keeps one per load), every run edited
        /// once: the same graph as a plain build, and the edit's build scans only the pairs it touches.</summary>
        private static void MemoBench(string set, List<GraphRun> source, List<GraphLift> lifts)
        {
            const string W = "MB-RG-MEMO";
            var runs = source.Select(r => new GraphRun { Shape = Step2(r.Shape), EndY = r.EndY, Band = r.Band, Bowl = r.Bowl, Group = r.Group }).ToList();
            var memo = new SpineDistanceMemo();
            var sw = new System.Diagnostics.Stopwatch();
            SkiRunGraphRules.BuildGeometry(runs, lifts, memo);
            int fullScans = memo.Scans;
            double fullMs = 0, editMs = 0, worstEdit = 0;
            int bad = 0, scans = 0;
            for (int i = 0; i < runs.Count; i++)
            {
                sw.Restart();
                RunGraph plainGeo = SkiRunGraphRules.BuildGeometry(runs, lifts);
                sw.Stop();
                fullMs += sw.Elapsed.TotalMilliseconds;
                GraphRun o = runs[i];
                var moved = new TrailShape(o.Shape.Count);
                Array.Copy(o.Shape.Pos, moved.Pos, moved.Count);
                Array.Copy(o.Shape.Width, moved.Width, moved.Count);
                moved.Pos[moved.Count - 1] += new float2(3f, 0f);
                runs[i] = new GraphRun { Shape = moved, EndY = o.EndY, Band = o.Band, Bowl = o.Bowl, Group = o.Group };
                sw.Restart();
                RunGraph memoGeo = SkiRunGraphRules.BuildGeometry(runs, lifts, memo);
                sw.Stop();
                editMs += sw.Elapsed.TotalMilliseconds;
                worstEdit = Math.Max(worstEdit, sw.Elapsed.TotalMilliseconds);
                scans += memo.Scans;
                RunGraph a = SkiRunGraphRules.WithOpen(memoGeo, runs), b = SkiRunGraphRules.Build(runs, lifts);
                for (int r = 0; r < runs.Count; r++)
                {
                    if (a.Exits[r].Count != b.Exits[r].Count || a.ReachesLift[r] != b.ReachesLift[r])
                    {
                        bad++;
                        continue;
                    }
                    for (int k = 0; k < a.Exits[r].Count; k++)
                        if (a.Exits[r][k].Kind != b.Exits[r][k].Kind || a.Exits[r][k].Target != b.Exits[r][k].Target ||
                            a.Exits[r][k].EntryM != b.Exits[r][k].EntryM || a.Exits[r][k].LeaveM != b.Exits[r][k].LeaveM)
                            bad++;
                }
            }
            int n = Math.Max(1, runs.Count);
            Console.WriteLine($"  MB-RG-MEMO {set}: {runs.Count} graph runs on 2 m spines ({runs.Sum(r => r.Shape.Count)} points): full geometry " +
                              $"{fullMs / n:F3} ms ({fullScans} spine scans); one run edited, with the memo {editMs / n:F3} ms, worst {worstEdit:F3} ms " +
                              $"({scans / (float)n:F1} spine scans)");
            Check(bad == 0, W, $"{set}: the memo's graph differs from a plain build {bad} times");
            Check(scans < runs.Count * Math.Max(1, fullScans), W, $"{set}: an edit scans as much as a full build ({scans / (float)n:F1} vs {fullScans})");
            ScanBits(set, runs);
        }

        /// <summary>MB-RG-SCAN: the memo's chunked scan (SpineDistanceMemo.Scan) against TrailRules.DistanceToSpine on every 2 m spine of the
        /// layout: the distance, the arc and the width bit for bit at every other run's ends and start, at points along and across each
        /// spine, far off and on a point exactly; the segments it reads against a full scan.</summary>
        private static void ScanBits(string set, List<GraphRun> runs)
        {
            const string W = "MB-RG-SCAN";
            var memo = new SpineDistanceMemo();
            var rng = new System.Random(218);
            int tests = 0, bad = 0;
            long full = 0;
            string first = null;
            var points = new List<float2>();
            foreach (GraphRun r in runs)
            {
                points.Add(r.Shape.Pos[0]);
                points.Add(r.Shape.Pos[r.Shape.Count - 1]);
            }
            foreach (GraphRun r in runs)
            {
                TrailShape s = r.Shape;
                var probe = new List<float2>(points);
                for (int k = 0; k < 40; k++)
                {
                    int i = rng.Next(s.Count);
                    probe.Add(s.Pos[i]);
                    probe.Add(s.Pos[i] + new float2((float)(rng.NextDouble() * 120 - 60), (float)(rng.NextDouble() * 120 - 60)));
                    probe.Add(s.Pos[i] + new float2((float)(rng.NextDouble() * 4000 - 2000), (float)(rng.NextDouble() * 4000 - 2000)));
                }
                foreach (float2 p in probe)
                {
                    float d0 = TrailRules.DistanceToSpine(s, p, out float at0, out float w0);
                    float d1 = memo.Scan(s, p, out float at1, out float w1);
                    tests++;
                    full += s.Count - 1;
                    if (BitConverter.SingleToInt32Bits(d0) != BitConverter.SingleToInt32Bits(d1) ||
                        BitConverter.SingleToInt32Bits(at0) != BitConverter.SingleToInt32Bits(at1) ||
                        BitConverter.SingleToInt32Bits(w0) != BitConverter.SingleToInt32Bits(w1))
                    {
                        bad++;
                        first ??= $"({p.x:R}, {p.y:R}) on {s.Count} points: {d0:R}/{at0:R}/{w0:R} vs {d1:R}/{at1:R}/{w1:R}";
                    }
                }
            }
            Console.WriteLine($"  MB-RG-SCAN {set}: {tests} scans, {memo.Segments} segment(s) read of {full} ({100.0 * memo.Segments / Math.Max(1, full):F1} %)");
            Check(bad == 0, W, $"{set}: {bad} of {tests} scans differ from DistanceToSpine; first {first}");
            Check(memo.Segments * 2 < full, W, $"{set}: the chunked scan read {memo.Segments} of {full} segments (under half expected)");
        }

        // the shape resampled every 2 m along its arc (widths interpolated), the spine the carrier system packs
        private static TrailShape Step2(TrailShape s)
        {
            float[] arc = TrailRules.Arc(s.Pos);
            float len = arc[arc.Length - 1];
            int n = Math.Max(2, (int)Math.Floor(len / 2f) + 1);
            var o = new TrailShape(n);
            int seg = 0;
            for (int i = 0; i < n; i++)
            {
                float at = Math.Min(len, i * 2f);
                while (seg < arc.Length - 2 && arc[seg + 1] < at)
                    seg++;
                float span = arc[seg + 1] - arc[seg], t = span > 1e-6f ? (at - arc[seg]) / span : 0f;
                o.Pos[i] = math.lerp(s.Pos[seg], s.Pos[seg + 1], t);
                o.Width[i] = math.lerp(s.Width[seg], s.Width[seg + 1], t);
            }
            return o;
        }

        /// <summary>The shape in skiing order: reversed when its first point lies lower than its last (as SkiCarrierSystem builds a trail spine).</summary>
        private static TrailShape Downhill(TrailShape s, Func<float2, float> h)
        {
            if (h(s.Pos[0]) >= h(s.Pos[s.Count - 1]))
                return s;
            var r = new TrailShape(s.Count);
            for (int i = 0; i < s.Count; i++)
            {
                r.Pos[i] = s.Pos[s.Count - 1 - i];
                r.Width[i] = s.Width[s.Count - 1 - i];
                r.Flags[i] = s.Flags[s.Count - 1 - i];
            }
            return r;
        }

        /// <summary>The longest chain of Run exits from any run (the graph is acyclic by the height rule).</summary>
        private static int MaxHops(RunGraph g)
        {
            int n = g.Exits.Length;
            var memo = new int[n];
            for (int i = 0; i < n; i++)
                memo[i] = -1;
            int best = 0;
            for (int i = 0; i < n; i++)
                best = Math.Max(best, Hops(g, i, memo, 0));
            return best;
        }

        private static int Hops(RunGraph g, int r, int[] memo, int depth)
        {
            if (memo[r] >= 0)
                return memo[r];
            if (depth > 64)
                return 64;   // a cycle would be a bug: the check above fails on it
            int m = 0;
            foreach (RunExit e in g.Exits[r])
                if (e.Kind == RunExitKind.Run)
                    m = Math.Max(m, 1 + Hops(g, e.Target, memo, depth + 1));
            memo[r] = m;
            return m;
        }
    }
}
