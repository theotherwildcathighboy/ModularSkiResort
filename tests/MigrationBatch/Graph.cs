// MB-RG (1.1 S1b): the run graph on the converted Corwen and torture 1.0.5 layouts. Each saved run is planned (TrailConvertRules.Plan, as
// MB-C), every planned trail becomes a graph run in skiing order (downhill by the run's own terrain heights), every bowl its fall lines
// (CoverageRules.FallLines, one group per bowl). The fixtures hold no lift stations, so the numbers are:
//   * lift-independent: the share of run ends that lead onto another run (before S1b: 0, a run end only had a lift base).
//   * with SYNTHETIC lift bases at the valley floor (every run end within ValleyBandM of the lowest end, merged within ValleyMergeM; a base
//     at the end's height): the share of run ends that reach a lift, S1a's rule (a base within BottomReachM) against S1b's (a base, a
//     run-out or other runs to one). Synthetic: the merge pass reads the real share in game (bridge op skier graph).
// Prints one line per set; checks only what S1b promises: chaining never loses a lift end, and both layouts gain run-to-run ends.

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
                if (s_Table)
                    for (int i = 0; i < runs.Count; i++)
                        Console.WriteLine($"    {set} {i,3} {names[i],-24} endY {runs[i].EndY,7:F1} reach {(g2.ReachesLift[i] ? "yes" : "no ")} exits " +
                                          string.Join(" ", g2.Exits[i].Select(e => (e.Kind == RunExitKind.LiftBase ? "L" : e.Kind == RunExitKind.LiftRunOut ? "O" : "R") +
                                                                                   e.Target + (e.Kind == RunExitKind.Run ? "@" + e.EntryM.ToString("F0") : ""))));
            }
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
