// r17 (1.1, test slot 11: "the trail snow edge is a saw-tooth of squares along every trail"): the ribbon's smooth outline
// (TrailRibbonRules: the outline field, marching triangles, skirts). Cases:
//   TB-R13a..b  a straight trail: the wall inset stays within WallInsetMinM..WallInsetMaxM, the outline is continuous with no step (the
//               walls only: since r19 each end is a half circle, TB-R15 in TrailEdgeFix.cs; the old TB-R13c checked a straight end)
//   TB-R13d..e  a bend and a tapered trail: the same against the local half width
//   TB-R13f     turning angles along every outline (the old staircase turned 90 degrees at every cell corner), closed loops
//   TB-R13g     skirts: one point under every outline point, SkirtDepthM down and (r110) SkirtOutM outward (an apron, outside the
//               drawn area), two triangles per outline segment
//   TB-R13h     cost: the triangle count against the old two per cell (printed), the lay time inside TB-R8 / TB-R9
// With TB_PREVIEW_DIR set: ribbon-edge-plan.png (a wall and a station rim, 16 px per m), ribbon-edge-lit.png (the same lit),
// ribbon-edge-far.png (the lit plan box-filtered 8x: about a hub camera at 150-300 m) and ribbon-thin-plan.png (15 cm of snow).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void RibbonOutline()
        {
            // TB-R13a..c: straight 300 m x 30 m
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 7u);
            WallInsets(p, z => 15f, 16f, 284f, out float lo, out float hi, out float maxGap, out float maxStep, out int pts);   // r19: past the round ends
            Console.WriteLine($"INFO  TB-R13 straight 300 m x 30 m: {pts} wall outline points, inset {lo:F2}-{hi:F2} m, largest gap along {maxGap:F2} m, " +
                              $"largest inset change between neighbors {maxStep:F2} m");
            Check(pts > 2 * 125 && lo >= TrailRibbonRules.WallInsetMinM - 1e-3f && hi <= TrailRibbonRules.WallInsetMaxM + 1e-3f, "TB-R13a",
                $"the drawn edge runs {TrailRibbonRules.WallInsetMinM}-{TrailRibbonRules.WallInsetMaxM} m inside each wall ({lo:F2}-{hi:F2})");
            Check(maxGap <= TrailRibbonRules.RowStepM + 0.01f && maxStep <= 0.35f, "TB-R13b",
                $"the wall outline is continuous (a point at least every row) and never steps (at most 0.35 m between neighbors; the old feather stepped a whole 2.5 m column)");
            // TB-R13d: a 35 m bend (radius 80 m)
            TrailShape bend = Bend();
            RibbonPlan b = TrailRibbonRules.Lay(bend, _ => Seg(1f), null, 11u);
            float[] arc = TrailRules.Arc(bend.Pos);
            float bLo = float.MaxValue, bHi = 0f;
            for (int i = b.OutlineStart; i < b.OutlineStart + b.OutlinePoints; i++)
            {
                SpineNearest(bend.Pos, arc, b.Xz[i], out float dist, out float at);
                if (at < 18.5f || at > arc[arc.Length - 1] - 18.5f)
                    continue;   // r19: past the round ends (radius 17.5)
                float inset = 17.5f - dist;
                bLo = math.min(bLo, inset);
                bHi = math.max(bHi, inset);
            }
            Check(bLo >= TrailRibbonRules.WallInsetMinM - 0.25f && bHi <= TrailRibbonRules.WallInsetMaxM + 0.25f, "TB-R13d",
                $"on a bend the drawn edge keeps its inset against the spine ({bLo:F2}-{bHi:F2} m; 0.25 m for the rows fanning on the curve)");

            // TB-R13e: a tapered trail, 40 m wide at the top to 6 m at the bottom
            TrailShape taper = TrailRules.Line(float2.zero, new float2(0f, 300f), 40f);
            for (int i = 0; i < taper.Count; i++)
                taper.Width[i] = math.lerp(40f, 6f, taper.Pos[i].y / 300f);
            RibbonPlan t = TrailRibbonRules.Lay(taper, _ => Seg(1f), null, 5u);
            bool taperOk = true;
            float tLo = float.MaxValue, tHi = 0f;
            for (int i = t.OutlineStart; i < t.OutlineStart + t.OutlinePoints; i++)
            {
                float2 q = t.Xz[i];
                if (q.y < 21f || q.y > 292f)
                    continue;   // r19: past the round ends (radius 20 at the top, 3 at the bottom)
                float half = 0.5f * math.lerp(40f, 6f, q.y / 300f);
                float inset = half - math.abs(q.x);
                float max = math.min(TrailRibbonRules.WallInsetMaxM, TrailRibbonRules.InsetHalfShare * half);
                if (inset < TrailRibbonRules.WallInsetMinM - 0.05f || inset > max + 0.05f)
                    taperOk = false;
                tLo = math.min(tLo, inset);
                tHi = math.max(tHi, inset);
            }
            Check(taperOk, "TB-R13e", $"a tapered trail keeps the inset to its own width at every row ({tLo:F2}-{tHi:F2} m; at most {TrailRibbonRules.InsetHalfShare:P0} of the half width)");

            // TB-R13f: turning angles along every outline
            var keep = new[] { new float3(bend.Pos[0], 14f), new float3(bend.Pos[bend.Count / 2] + new float2(4f, 2f), 14f) };
            RibbonPlan k = TrailRibbonRules.Lay(bend, _ => Seg(1f), keep, 11u);
            foreach ((string name, RibbonPlan plan) in new[] { ("straight", p), ("bend", b), ("tapered", t), ("bend with two stations", k) })
            {
                Turning(plan, out float maxDeg, out float p95Deg, out int loops, out bool closed, 0f, out _, out float sharp);
                Console.WriteLine($"INFO  TB-R13 {name}: {plan.OutlineSegments} outline segments in {loops} loop(s), turning p95 {p95Deg:F1} deg, max {maxDeg:F1} deg, " +
                                  $"{sharp:P1} of the points over 60 deg");
                Check(closed && p95Deg <= 12f && sharp <= 0.01f, "TB-R13f",
                    $"{name}: closed outline loops that turn gently (p95 {p95Deg:F1} deg, {sharp:P1} over 60 deg; the old staircase turned 90 at every cell corner)");
            }

            // TB-R13g: skirts
            bool skirtOk = p.SkirtStart == p.OutlineStart + p.OutlinePoints && p.Xz.Length == p.SkirtStart + p.OutlinePoints;
            float outLo = float.MaxValue, outHi = 0f;
            for (int i = 0; skirtOk && i < p.OutlinePoints; i++)
            {
                float2 o = p.Xz[p.OutlineStart + i], sk = p.Xz[p.SkirtStart + i];
                float d = math.distance(o, sk);
                outLo = math.min(outLo, d);
                outHi = math.max(outHi, d);
                // outward: the skirt point lies outside the drawn area (farther from the spine x = 0, or past an end)
                bool outward = math.abs(sk.x) > math.abs(o.x) - 1e-3f || sk.y < o.y && o.y < 20f || sk.y > o.y && o.y > 280f;
                skirtOk = outward && Near(d, TrailRibbonRules.SkirtOutM, 1e-3f) &&
                          Near(p.Lift[p.OutlineStart + i] - p.Lift[p.SkirtStart + i], TrailRibbonRules.SkirtDepthM, 1e-5f);
            }
            int[][] tris = TrailRibbonRules.Triangles(p, false);
            int skirtTris = 0;
            foreach (int[] list in tris)
                for (int i = 0; i < list.Length; i += 3)
                    if (list[i] >= p.SkirtStart || list[i + 1] >= p.SkirtStart || list[i + 2] >= p.SkirtStart)
                        skirtTris++;
            Check(skirtOk && skirtTris == 2 * p.OutlineSegments, "TB-R13g",
                $"a skirt point {TrailRibbonRules.SkirtDepthM} m under and {TrailRibbonRules.SkirtOutM} m outward of every outline point ({outLo:F2}-{outHi:F2} m), " +
                $"two skirt triangles per outline segment ({skirtTris} for {p.OutlineSegments})");
            Check(Watertight(k, out string why), "TB-R13g", $"the bend with stations is one sheet whose open edges are exactly the outline ({why})");

            // TB-R13h: size against the old two triangles per cell
            int cells = (p.Rows - 1) * (p.Cols - 1);
            int total = tris.Sum(x => x.Length) / 3;
            Console.WriteLine($"INFO  TB-R13 straight trail: {total} triangles ({p.TopTriangles} top + {skirtTris} skirt) against {2 * cells} for two per cell; " +
                              $"{p.Xz.Length} vertices against {p.GridVertices}");
            Check(total - 2 * cells <= 6f * p.LengthM && p.Xz.Length - p.GridVertices <= 5f * p.LengthM, "TB-R13h",
                $"the outline and its skirts add at most 6 triangles and 5 vertices per meter of trail ({(total - 2f * cells) / p.LengthM:F1} and {(p.Xz.Length - p.GridVertices) / p.LengthM:F1})");

            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                // a wall and a station rim on the bend's first leg, at 16 px per m
                PlanPng(Path.Combine(dir, "ribbon-edge-plan.png"), k, 16f, new float2(-22f, 60f), new float2(8f, 110f));
                TrailShape lit = TrailRules.Line(float2.zero, new float2(0f, 60f), 24f);
                RibbonPlan l = TrailRibbonRules.Lay(lit, _ => Seg(1f), new[] { new float3(10f, 30f, 1.5f) }, 13u);
                LitPng(Path.Combine(dir, "ribbon-edge-lit.png"), l, 16f, 1);
                TrailShape longT = TrailRules.Line(float2.zero, new float2(0f, 200f), 30f);
                RibbonPlan far = TrailRibbonRules.Lay(longT, _ => Seg(1f), null, 21u);
                LitPng(Path.Combine(dir, "ribbon-edge-far.png"), far, 8f, 8);
                TrailShape thinT = TrailRules.Line(float2.zero, new float2(0f, 120f), 40f);
                RibbonPlan thin = TrailRibbonRules.Lay(thinT, _ => Seg(0.15f), null, 3u);
                PlanPng(Path.Combine(dir, "ribbon-thin-plan.png"), thin, 6f, null, null);
                Console.WriteLine("INFO  TB-R13 outline previews written: ribbon-edge-plan / -lit / -far, ribbon-thin-plan");
            }
        }

        /// <summary>The outline points along both walls of a ribbon laid along +z from x = 0: the inset (half width at z less |x|) and the
        /// largest gap along z and the largest inset change between neighbors on each wall.</summary>
        private static void WallInsets(RibbonPlan p, Func<float, float> halfAt, float zFrom, float zTo, out float lo, out float hi, out float maxGap,
                                       out float maxStep, out int pts)
        {
            lo = float.MaxValue; hi = 0f; maxGap = 0f; maxStep = 0f; pts = 0;
            for (int side = 0; side < 2; side++)
            {
                var wall = new List<float2>();   // (z, inset)
                for (int i = p.OutlineStart; i < p.OutlineStart + p.OutlinePoints; i++)
                {
                    float2 q = p.Xz[i];
                    if ((side == 0) != (q.x < 0f) || q.y < zFrom || q.y > zTo)
                        continue;
                    wall.Add(new float2(q.y, halfAt(q.y) - math.abs(q.x)));
                }
                wall.Sort((a, b) => a.x.CompareTo(b.x));
                pts += wall.Count;
                for (int i = 0; i < wall.Count; i++)
                {
                    lo = math.min(lo, wall[i].y);
                    hi = math.max(hi, wall[i].y);
                    if (i > 0)
                    {
                        maxGap = math.max(maxGap, wall[i].x - wall[i - 1].x);
                        maxStep = math.max(maxStep, math.abs(wall[i].y - wall[i - 1].y));
                    }
                }
            }
        }

        /// <summary>The nearest point of a spine polyline: its distance and its arc length.</summary>
        private static void SpineNearest(float2[] pos, float[] arc, float2 q, out float dist, out float at)
        {
            dist = float.MaxValue;
            at = 0f;
            for (int i = 0; i + 1 < pos.Length; i++)
            {
                float2 a = pos[i], d = pos[i + 1] - a;
                float l2 = math.lengthsq(d);
                float tt = l2 > 1e-9f ? math.saturate(math.dot(q - a, d) / l2) : 0f;
                float dd = math.distance(q, a + d * tt);
                if (dd < dist)
                {
                    dist = dd;
                    at = math.lerp(arc[i], arc[i + 1], tt);
                }
            }
        }

        /// <summary>Walks the outline loops (each point is the start of one segment and the end of one) and measures the turning angle
        /// at every point, ignoring points closer than 5 cm to the last one kept (a crossing right at a grid vertex).</summary>
        private static void Turning(RibbonPlan p, out float maxDeg, out float p95Deg, out int loops, out bool closed, float minLoopM = 0f)
        {
            Turning(p, out maxDeg, out p95Deg, out loops, out closed, minLoopM, out _, out _);
        }

        private static void Turning(RibbonPlan p, out float maxDeg, out float p95Deg, out int loops, out bool closed, float minLoopM, out int small, out float sharpShare)
        {
            var next = new Dictionary<int, int>();
            var into = new HashSet<int>();
            closed = true;
            for (int i = 0; i < p.OutlineSegments; i++)
            {
                if (next.ContainsKey(p.Segments[2 * i]) || !into.Add(p.Segments[2 * i + 1]))
                    closed = false;
                next[p.Segments[2 * i]] = p.Segments[2 * i + 1];
            }
            closed &= into.SetEquals(next.Keys);
            var angles = new List<float>();
            var seen = new HashSet<int>();
            loops = 0;
            small = 0;
            foreach (int start in next.Keys)
            {
                if (seen.Contains(start))
                    continue;
                loops++;
                var q = new List<float2>();
                int v = start;
                while (seen.Add(v))
                {
                    float2 pt = p.Xz[v];
                    if (q.Count == 0 || math.distance(pt, q[q.Count - 1]) > 0.05f)
                        q.Add(pt);
                    if (!next.TryGetValue(v, out int w))
                    {
                        closed = false;
                        break;
                    }
                    v = w;
                }
                if (v != start)
                    closed = false;
                while (q.Count > 2 && math.distance(q[0], q[q.Count - 1]) <= 0.05f)
                    q.RemoveAt(q.Count - 1);
                if (q.Count < 3)
                    continue;
                float perimeter = 0f;
                for (int j = 0; j < q.Count; j++)
                    perimeter += math.distance(q[j], q[(j + 1) % q.Count]);
                if (perimeter < minLoopM)
                {
                    small++;
                    continue;
                }
                for (int j = 0; j < q.Count; j++)
                {
                    float2 d1 = math.normalize(q[j] - q[(j + q.Count - 1) % q.Count]), d2 = math.normalize(q[(j + 1) % q.Count] - q[j]);
                    angles.Add(math.degrees(math.acos(math.clamp(math.dot(d1, d2), -1f, 1f))));
                }
            }
            angles.Sort();
            maxDeg = angles.Count > 0 ? angles[angles.Count - 1] : 0f;
            p95Deg = angles.Count > 0 ? angles[(int)(0.95f * (angles.Count - 1))] : 0f;
            sharpShare = angles.Count > 0 ? (float)angles.Count(a => a > 60f) / angles.Count : 0f;
        }

        /// <summary>Thin-snow patches: closed loops whose turning stays moderate (small blobs are a few segments around, so the bar is
        /// looser than the walls'). The old cells turned 90 degrees at every corner.</summary>
        private static bool OutlineSmooth(RibbonPlan p, out string why)
        {
            Turning(p, out float maxDeg, out float p95Deg, out int loops, out bool closed, 12f, out int small, out float sharp);
            why = $"{loops} loop(s), {small} under 12 m around left out, closed {closed}, turning p95 {p95Deg:F1} deg, max {maxDeg:F1}, {sharp:P1} over 60 deg";
            Console.WriteLine($"INFO  TB-R3 thin snow outline: {why}");
            return closed && sharp <= 0.1f;
        }

        private static bool IsTop(RibbonPlan p, int[] t, int i) => t[i] < p.SkirtStart && t[i + 1] < p.SkirtStart && t[i + 2] < p.SkirtStart;

        /// <summary>The top triangles form one sheet: no edge in more than two of them, and the edges in exactly one are the outline
        /// segments (as a set).</summary>
        private static bool Watertight(RibbonPlan p, out string why)
        {
            var use = new Dictionary<long, int>();
            foreach (int[] t in p.Tri)
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (!IsTop(p, t, i))
                        continue;
                    for (int e = 0; e < 3; e++)
                    {
                        int a = t[i + e], b = t[i + (e + 1) % 3];
                        long key = (long)math.min(a, b) * p.Xz.Length + math.max(a, b);
                        use.TryGetValue(key, out int n);
                        use[key] = n + 1;
                    }
                }
            int over = use.Values.Count(n => n > 2);
            var open = new HashSet<long>(use.Where(kv => kv.Value == 1).Select(kv => kv.Key));
            var outline = new HashSet<long>();
            for (int i = 0; i < p.OutlineSegments; i++)
            {
                int a = p.Segments[2 * i], b = p.Segments[2 * i + 1];
                outline.Add((long)math.min(a, b) * p.Xz.Length + math.max(a, b));
            }
            why = $"{use.Count} edges, {over} in more than two triangles, {open.Count} open, {outline.Count} outline segments";
            if (!open.SetEquals(outline))   // where: the first stray edges, so a crack can be found
            {
                string At(long k) { int i = (int)(k / p.Xz.Length), j = (int)(k % p.Xz.Length); return $"[{i}({p.Xz[i].x:F2},{p.Xz[i].y:F2}) {j}({p.Xz[j].x:F2},{p.Xz[j].y:F2}) grid {p.SplitStart} splits {p.SplitPoints}]"; }
                why += "; open, not outline: " + string.Join(" ", open.Except(outline).Take(4).Select(At)) +
                       "; outline, not open: " + string.Join(" ", outline.Except(open).Take(4).Select(At));
            }
            return over == 0 && open.SetEquals(outline);
        }

        /// <summary>The nearest drawn (top) point of the ribbon to <paramref name="c"/> in plan.</summary>
        private static float MinDrawnDistance(RibbonPlan p, float2 c)
        {
            float best = float.MaxValue;
            foreach (int[] t in p.Tri)
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (!IsTop(p, t, i))
                        continue;
                    float2 a = p.Xz[t[i]], b = p.Xz[t[i + 1]], e = p.Xz[t[i + 2]];
                    if (math.min(math.min(math.distance(a, c), math.distance(b, c)), math.distance(e, c)) > best + 4f)
                        continue;
                    float d = InTriangle(c, a, b, e) ? 0f : math.min(SegDist(c, a, b), math.min(SegDist(c, b, e), SegDist(c, e, a)));
                    best = math.min(best, d);
                }
            return best;
        }

        private static bool InTriangle(float2 q, float2 a, float2 b, float2 c)
        {
            float d1 = Cross2(b - a, q - a), d2 = Cross2(c - b, q - b), d3 = Cross2(a - c, q - c);
            bool neg = d1 < 0f || d2 < 0f || d3 < 0f, pos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(neg && pos);
        }

        private static float Cross2(float2 a, float2 b) => a.x * b.y - a.y * b.x;

        private static float SegDist(float2 q, float2 a, float2 b)
        {
            float2 d = b - a;
            float l2 = math.lengthsq(d);
            float t = l2 > 1e-12f ? math.saturate(math.dot(q - a, d) / l2) : 0f;
            return math.distance(q, a + d * t);
        }

        /// <summary>The drawn (top) area whose triangle centroids lie in the window (m2).</summary>
        private static double DrawnArea(RibbonPlan p, float2 lo, float2 hi)
        {
            double area = 0;
            foreach (int[] t in p.Tri)
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (!IsTop(p, t, i))
                        continue;
                    float2 a = p.Xz[t[i]], b = p.Xz[t[i + 1]], c = p.Xz[t[i + 2]];
                    float2 m = (a + b + c) / 3f;
                    if (math.any(m < lo) || math.any(m > hi))
                        continue;
                    area += 0.5 * math.abs(Cross2(b - a, c - a));
                }
            return area;
        }

        /// <summary>Calls <paramref name="pixel"/> for every pixel center inside a top triangle (surface, the three vertex ids, the
        /// barycentric weights, pixel x and y). The image covers [lo, hi] at <paramref name="pxPerM"/> with a margin of
        /// <paramref name="pad"/> pixels; y grows downward (north up).</summary>
        private static void RasterTop(RibbonPlan p, float2 lo, float pxPerM, int w, int h, int pad, Action<int, int, int, int, float3, int, int> pixel)
        {
            for (int s = 0; s < p.Tri.Length; s++)
            {
                int[] t = p.Tri[s];
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (!IsTop(p, t, i))
                        continue;
                    float2 a = (p.Xz[t[i]] - lo) * pxPerM + pad, b = (p.Xz[t[i + 1]] - lo) * pxPerM + pad, c = (p.Xz[t[i + 2]] - lo) * pxPerM + pad;
                    float area = Cross2(b - a, c - a);
                    if (math.abs(area) < 1e-6f)
                        continue;
                    int x0 = math.max(0, (int)math.floor(math.min(a.x, math.min(b.x, c.x)))), x1 = math.min(w - 1, (int)math.ceil(math.max(a.x, math.max(b.x, c.x))));
                    int y0 = math.max(0, (int)math.floor(math.min(a.y, math.min(b.y, c.y)))), y1 = math.min(h - 1, (int)math.ceil(math.max(a.y, math.max(b.y, c.y))));
                    for (int py = y0; py <= y1; py++)
                        for (int px = x0; px <= x1; px++)
                        {
                            float2 q = new float2(px + 0.5f, py + 0.5f);
                            float w0 = Cross2(c - b, q - b) / area, w1 = Cross2(a - c, q - c) / area, w2 = 1f - w0 - w1;
                            if (w0 < 0f || w1 < 0f || w2 < 0f)
                                continue;
                            pixel(s, t[i], t[i + 1], t[i + 2], new float3(w0, w1, w2), px, h - 1 - py);
                        }
                }
            }
        }

        /// <summary>The plan's bounds (grid vertices), or the given window.</summary>
        private static void Bounds(RibbonPlan p, float2? from, float2? to, out float2 lo, out float2 hi)
        {
            lo = new float2(float.MaxValue);
            hi = new float2(float.MinValue);
            for (int i = 0; i < p.GridVertices; i++)
            {
                lo = math.min(lo, p.Xz[i]);
                hi = math.max(hi, p.Xz[i]);
            }
            if (from.HasValue) lo = from.Value;
            if (to.HasValue) hi = to.Value;
        }
    }
}
