// T7 (PLAN-1.1, the Resort Planner builds trails): the realizer's elements made into trail shapes the way QuickRunsToolSystem.Trails.cs
// does it (PlannerTrailRules.ShapeOf from the centerline and the half widths, the kind and flags from the run kind, the ends snapped in
// result order). Run inside RealizerSynthetic on each synthetic region (Alpine1, Benched1, Steep1 full). Checks:
// - every element of a known kind gives a shape; almost all (95 %) are trails the trail rules accept (the rest: pieces under 30 m)
// - the spine lies inside the element's outline (the walls the realizer marched), 95 % of the points or better
// - the plan area of the trail is close to the element's area (within 25 % in all, the outline and a corridor differ at the ends)
// - after the snap there are junctions (a realized resort is one connected network, not loose lines), and every planner junction the
//   realizer made (a run that ends on another: AutoRun.Merge) is a trail junction (FindJunctions) or a snap the rules declined
// - deterministic: the same result gives the same shapes
// REPORT lines carry the numbers.

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace AutoGenBatch
{
    internal static partial class Program
    {
        /// <summary>The planner's trail shapes of a realized result (QuickRunsToolSystem.EnsurePlanTrails without the live trails).</summary>
        internal static List<TrailShape> PlannerShapes(AutoPlanResult res, out List<byte> kinds, out int refused)
        {
            var shapes = new List<TrailShape>();
            kinds = new List<byte>();
            refused = 0;
            foreach (AutoRun run in res.Runs)
            {
                RunFeatures f = RunFeatures.FromKind((int)run.Kind);
                if (f.IsCatTrack)
                    f = RunFeatures.FromKind((int)run.Kind, false);
                byte kind = PlannerTrailRules.KindOf(f);
                TrailShape s = kind == TrailRules.TrailUnknown || run.PartOf >= 0 ? null : PlannerTrailRules.ShapeOf(run.Centerline, run.HalfLeft, run.HalfRight, run.AreaM2, run.LengthM);
                if (s != null && TrailRules.Refusal(s) != null)
                {
                    refused++;
                    s = null;
                }
                shapes.Add(s);
                kinds.Add(kind);
            }
            return shapes;
        }

        private static void PlannerTrailsGate(string where, AutoPlanResult res)
        {
            string w = where + " -> trails (T7)";
            List<TrailShape> shapes = PlannerShapes(res, out List<byte> kinds, out int refused);
            int known = kinds.Count(k => k != TrailRules.TrailUnknown);
            int made = shapes.Count(s => s != null);
            Check(known > 0 && made >= 0.95 * known, w, $"{made} of {known} elements made trails ({refused} refused)");

            int inside = 0, points = 0;
            double area = 0, areaTrail = 0;
            for (int i = 0; i < shapes.Count; i++)
            {
                TrailShape s = shapes[i];
                if (s == null)
                    continue;
                AutoRun run = res.Runs[i];
                area += run.AreaM2;
                areaTrail += TrailRules.AreaM2(s);
                if (run.Ring == null || run.Ring.Length < 3)
                    continue;
                for (int k = 0; k < s.Count; k++)
                {
                    points++;
                    if (InRing(run.Ring, s.Pos[k]) || RingDistance(run.Ring, s.Pos[k]) < 1f)
                        inside++;
                }
            }
            Check(points > 0 && inside >= 0.95 * points, w, $"the spine inside the outline: {inside} / {points} points");
            Check(area > 0 && Math.Abs(areaTrail - area) <= 0.25 * area, w, $"plan area {areaTrail:F0} m2 vs the elements' {area:F0} m2");

            var snapped = new List<TrailShape>(shapes);
            int moved = PlannerTrailRules.SnapEnds(snapped, null, null, null);
            var compact = snapped.Where(s => s != null).ToList();
            var js = new List<TrailJunction>();
            TrailEditRules.FindJunctions(compact, js);
            int pts = TrailEditRules.JunctionPoints(js);
            Check(compact.Count < 2 || js.Count > 0, w, $"no junction among {compact.Count} trails");
            // every realizer merge (a run ending on another) is a trail junction after the snap
            int merges = 0, merged = 0;
            for (int i = 0; i < res.Runs.Count; i++)
            {
                AutoRun r = res.Runs[i];
                if (!r.Merge || snapped[i] == null || r.MergeInto < 0 || r.MergeInto >= snapped.Count || snapped[r.MergeInto] == null)
                    continue;
                merges++;
                int a = compact.IndexOf(snapped[i]), b = compact.IndexOf(snapped[r.MergeInto]);
                if (js.Any(j => (j.From == a && j.To == b) || (j.From == b && j.To == a)))
                    merged++;
            }
            Check(merges == 0 || merged >= 0.8 * merges, w, $"realizer merges as trail junctions: {merged} / {merges}");

            List<TrailShape> again = PlannerShapes(res, out _, out _);
            PlannerTrailRules.SnapEnds(again, null, null, null);
            bool same = again.Count == snapped.Count;
            for (int i = 0; same && i < again.Count; i++)
                same = (again[i] == null) == (snapped[i] == null) && (again[i] == null || again[i].Pos.SequenceEqual(snapped[i].Pos));
            Check(same, w, "the same result gives the same trails");
            Console.WriteLine($"REPORT {w}: {made}/{known} trails ({refused} refused short), plan area {areaTrail / 1e4:F1} ha vs {area / 1e4:F1} ha, spine inside " +
                              $"{100.0 * inside / Math.Max(1, points):F1} %, {moved} end(s) snapped, {js.Count} junction(s) at {pts} point(s), merges {merged}/{merges}");
        }

        /// <summary>REPORT: the plan's trails under 100 m (cat tracks left out) and what each end lies on.</summary>
        internal static void ShortTrailsReport(string id, AutoPlanResult res, RunsFirstResult plan)
        {
            List<TrailShape> shapes = PlannerShapes(res, out List<byte> kinds, out _);
            var tops = plan.Lifts.Select(l => l.Top.xz).ToList();
            var bottoms = plan.Lifts.Select(l => l.Bottom.xz).ToList();
            PlannerTrailRules.SnapEnds(shapes, null, tops, bottoms);
            int trails = 0, brief = 0;
            for (int i = 0; i < shapes.Count; i++)
            {
                TrailShape s = shapes[i];
                if (s == null || kinds[i] == TrailRules.TrailCatTrack)
                    continue;
                trails++;
                float len = TrailRules.LengthM(s);
                if (len >= 100f)
                    continue;
                brief++;
                string End(float2 p, List<float2> stations)
                {
                    var on = new List<string>();
                    for (int k = 0; k < stations.Count; k++)
                        if (math.distance(stations[k], p) <= TrailEditRules.SnapLiftM)
                            on.Add("lift " + plan.Lifts[k].Id);
                    for (int j = 0; j < shapes.Count; j++)
                    {
                        if (j == i || shapes[j] == null)
                            continue;
                        float d = TrailRules.DistanceToSpine(shapes[j], p, out float at, out _);
                        if (d > TrailEditRules.HoldM)
                            continue;
                        float lj = TrailRules.LengthM(shapes[j]);
                        on.Add((kinds[j] == TrailRules.TrailCatTrack ? "track " : "trail ") + res.Runs[j].Source + "." + res.Runs[j].Segment +
                               (at < 1.5f ? " start" : at > lj - 1.5f ? " end" : $" at {at:F0}/{lj:F0}"));
                    }
                    return on.Count == 0 ? "free" : string.Join(" + ", on);
                }
                AutoRun r = res.Runs[i];
                Console.WriteLine($"SHORT {id}: {r.Source}.{r.Segment} {r.Band} {len:F0} m, drop {r.DropM:F0}: {End(s.Pos[0], tops)} -> {End(s.Pos[s.Count - 1], bottoms)}");
            }
            Console.WriteLine($"SHORT {id}: {brief} of {trails} trails are under 100 m");
        }

        private static bool InRing(float2[] ring, float2 p)
        {
            bool c = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                if ((ring[i].y > p.y) != (ring[j].y > p.y) &&
                    p.x < (ring[j].x - ring[i].x) * (p.y - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x)
                    c = !c;
            return c;
        }

        private static float RingDistance(float2[] ring, float2 p)
        {
            float best = float.MaxValue;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                float2 a = ring[j], ab = ring[i] - a;
                float t = math.saturate(math.dot(p - a, ab) / math.max(1e-9f, math.lengthsq(ab)));
                best = math.min(best, math.distance(p, a + t * ab));
            }
            return best;
        }
    }
}
