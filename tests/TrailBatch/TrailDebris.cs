// T354e (1.1): the debris look of a trail ribbon after a slide (TrailRibbonRules: SurfaceDebris, the debris lift, the textures).
//   TB-R12a  a trail with no debris span lays bit for bit as before (the span argument is inert at or under from)
//   TB-R12b  the span's cells are Debris, the cells outside are not; the span ignores bare ground and thin snow, never a keep-clear circle
//   TB-R12c  the lift: the middle of the span rises DebrisLiftM over the packed lift, ramps over DebrisRampRows rows, tapers at the walls
//   TB-R12d  triangles: four submeshes, the debris one holds two triangles per Debris cell
//   TB-R12e  the textures: albedo mean ~0.80 and no seam worse than an interior step, normals valid and chunkier than the packed one
//   TB-R12f  the debris look preview (TB_PREVIEW_DIR): the two textures, a plan with the span, and a lit render of a 36 m stretch
// With TB_PREVIEW_DIR set, writes debris-albedo.png, debris-normal.png, debris-plan.png and debris-lit.png there.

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
        private static void TrailDebrisTests()
        {
            DebrisLay();
            DebrisTextures();
            DebrisPreview();
        }

        private static TrailShape DebrisTrail() => TrailRules.Line(float2.zero, new float2(0f, 200f), 24f);

        private static void DebrisLay()
        {
            TrailShape s = DebrisTrail();
            RibbonPlan none = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 9u);
            RibbonPlan inert = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 9u, new float2(80f, 80f));
            RibbonPlan inert2 = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 9u, new float2(120f, 60f));
            Check(none.Cell.AsSpan().SequenceEqual(inert.Cell) && none.Lift.AsSpan().SequenceEqual(inert.Lift) && none.Cell.AsSpan().SequenceEqual(inert2.Cell) &&
                  none.Lift.AsSpan().SequenceEqual(inert2.Lift), "TB-R12a", "no span (to at or under from): the same plan bit for bit");

            // span 60..120 m; bare ground between 90 and 100 m (a slide buries it); a keep-clear circle inside the span near a wall
            var keep = new[] { new float3(8f, 105f, 3f) };
            Func<float, RibbonSegment> seg = at => at >= 90f && at <= 100f ? Seg(0f) : Seg(1f);
            RibbonPlan p = TrailRibbonRules.Lay(s, seg, keep, 9u, new float2(60f, 120f));
            RibbonPlan bare = TrailRibbonRules.Lay(s, seg, keep, 9u);
            int inside = 0, outsideDebris = 0, bareRowDebris = 0, bareRowAll = 0, keepDebris = 0, keepHoles = 0;
            for (int k = 0; k < p.Rows - 1; k++)
            {
                float a = p.Uv[k * p.Cols].y * TrailRibbonRules.TileM, b = p.Uv[(k + 1) * p.Cols].y * TrailRibbonRules.TileM;
                bool rowIn = a >= 66f && b <= 116f, rowOut = b < 58f || a > 128f;   // the tongue runs up to 3 rows (6 m) past the toe
                for (int c = 0; c < p.Cols - 1; c++)
                {
                    byte cell = p.Cell[p.CellIndex(k, c)];
                    if (cell == TrailRibbonRules.SurfaceDebris && rowOut)
                        outsideDebris++;
                    if (rowIn && c > 2 && c < p.Cols - 4)
                    {
                        if (cell == TrailRibbonRules.SurfaceDebris)
                            inside++;
                        if (a >= 90f && b <= 100f)
                        {
                            bareRowAll++;
                            if (cell == TrailRibbonRules.SurfaceDebris)
                                bareRowDebris++;
                        }
                    }
                    float2 q = 0.25f * (p.Xz[k * p.Cols + c] + p.Xz[k * p.Cols + c + 1] + p.Xz[(k + 1) * p.Cols + c] + p.Xz[(k + 1) * p.Cols + c + 1]);
                    if (a >= 66f && b <= 116f && math.distance(q, keep[0].xy) < keep[0].z - 0.5f)
                    {
                        if (cell == TrailRibbonRules.SurfaceDebris)
                            keepDebris++;
                        else if (cell == TrailRibbonRules.Hole)
                            keepHoles++;
                    }
                }
            }
            Console.WriteLine($"INFO  TB-R12 span 60-120 m on a 200 m x 24 m trail: {inside} inner Debris cells");
            Check(inside > 80 && outsideDebris == 0, "TB-R12b", $"the span draws Debris, nothing far outside it does ({inside} inside, {outsideDebris} outside)");
            Check(bareRowAll > 0 && bareRowDebris * 10 >= bareRowAll * 8, "TB-R12b",
                $"bare ground inside the span is buried too ({bareRowDebris} of {bareRowAll} cells; the empty cells take a few)");
            Check(keepDebris == 0 && keepHoles > 0, "TB-R12b", $"a keep-clear circle inside the span stays a hole ({keepDebris} Debris cells, {keepHoles} holes inside it)");
            int bareHoles = 0;
            for (int k = 0; k < bare.Rows - 1; k++)
            {
                float a = bare.Uv[k * bare.Cols].y * TrailRibbonRules.TileM;
                if (a >= 90f && a < 99f && bare.Cell[bare.CellIndex(k, bare.Cols / 2)] == TrailRibbonRules.Hole)
                    bareHoles++;
            }
            Check(bareHoles > 0, "TB-R12b", "(control) without the span the same bare stretch is a hole");

            // ragged, tongue-shaped ends: the last Debris row differs by column and runs furthest in the middle
            int cols = p.Cols;
            var lastRow = new int[cols - 1];
            for (int c = 0; c < cols - 1; c++)
                for (int k = p.Rows - 2; k >= 0; k--)
                    if (p.Cell[p.CellIndex(k, c)] == TrailRibbonRules.SurfaceDebris)
                    {
                        lastRow[c] = k;
                        break;
                    }
            int distinct = lastRow.Skip(1).Take(cols - 3).Distinct().Count();
            Check(distinct >= 3 && lastRow[(cols - 1) / 2] >= lastRow[1] + 1 && lastRow[(cols - 1) / 2] >= 60 && lastRow[(cols - 1) / 2] <= 66, "TB-R12c",
                $"the toe is a tongue: last Debris row by column {string.Join(",", lastRow)} (middle at least one row past the wall, 120-132 m)");

            // the lift: 0.2-1.2 m over the packed lift inside the span, lumpy, deeper toward the toe, ramped at the ends, tapered at the walls
            float Base(int k) => TrailRibbonRules.BaseLiftM + (p.Uv[k * cols].y * TrailRibbonRules.TileM >= 90f && p.Uv[k * cols].y * TrailRibbonRules.TileM <= 100f ? 0f
                : math.min(TrailRibbonRules.MaxDepthLiftM, TrailRibbonRules.DepthLiftPerM * 1f));
            var extra = new List<float>();
            double headSum = 0, toeSum = 0;
            int headN = 0, toeN = 0;
            for (int k = (int)(66f / TrailRibbonRules.RowStepM); k <= (int)(114f / TrailRibbonRules.RowStepM); k++)
                for (int c = 2; c <= 8; c++)
                {
                    if (c == 7 || c == 8 && k >= 50 && k <= 56)
                        continue;   // the circle's reach
                    float e = p.Lift[k * cols + c] - Base(k);
                    extra.Add(e);
                    if (k <= 40) { headSum += e; headN++; }
                    if (k >= 50) { toeSum += e; toeN++; }
                }
            float lo = extra.Min(), hi = extra.Max();
            double meanE = extra.Average(), sd = Math.Sqrt(extra.Sum(v => (v - meanE) * (v - meanE)) / extra.Count);
            Console.WriteLine($"INFO  TB-R12 debris lift over the base: min {lo:F2}, max {hi:F2}, mean {meanE:F2}, sd {sd:F2}; head {headSum / headN:F2}, toe {toeSum / toeN:F2}");
            Check(lo >= TrailRibbonRules.DebrisLiftMinM - 0.02f && hi <= TrailRibbonRules.DebrisLiftMaxM + 0.02f, "TB-R12c", $"the span lifts {TrailRibbonRules.DebrisLiftMinM}-{TrailRibbonRules.DebrisLiftMaxM} m over the base ({lo:F2}-{hi:F2})");
            Check(sd > 0.1 && hi - lo > 0.5, "TB-R12c", $"the lift is lumpy (sd {sd:F2} m, range {hi - lo:F2} m)");
            Check(toeSum / toeN > headSum / headN + 0.05, "TB-R12c", "the pile is deeper toward the toe than at the head");
            int rowStart = (int)math.round(60f / TrailRibbonRules.RowStepM), mid = cols / 2;
            float l0 = p.Lift[(rowStart - 3) * cols + mid], l1 = p.Lift[rowStart * cols + mid], l2 = p.Lift[(rowStart + 2) * cols + mid];
            Check(Near(l0, Base(rowStart - 3), 1e-3f) && l1 > l0 + 0.05f && l2 > l0 + 0.2f - 0.01f, "TB-R12c",
                $"the lift ramps in at the head (3 rows before {l0:F3}, at {l1:F3}, 2 rows in {l2:F3} m)");
            Check(Near(p.Lift[(int)(70f / TrailRibbonRules.RowStepM) * cols], TrailRibbonRules.EdgeLiftM, 1e-4f), "TB-R12c", "the wall stays at the edge lift: the pile tapers into the wall");

            // triangles
            int[][] t = TrailRibbonRules.Triangles(p, false);
            int debrisCells = 0;
            foreach (byte c in p.Cell)
                if (c == TrailRibbonRules.SurfaceDebris)
                    debrisCells++;
            Check(t.Length == 4 && t[TrailRibbonRules.SurfaceDebris].Length == debrisCells * 6, "TB-R12d",
                $"four submeshes, the debris one holds {debrisCells} cells x 2 triangles ({t[TrailRibbonRules.SurfaceDebris].Length / 3})");
            RibbonPlan again = TrailRibbonRules.Lay(s, seg, keep, 9u, new float2(60f, 120f));
            Check(again.Cell.AsSpan().SequenceEqual(p.Cell) && again.Lift.AsSpan().SequenceEqual(p.Lift), "TB-R12d", "a rebuild lays the same plan (stable for a seed)");
            // the prefilter reference holds with a span
            RibbonPlan full = TrailRibbonRules.Lay(s, seg, keep, 9u, false, new float2(60f, 120f));
            Check(full.Cell.AsSpan().SequenceEqual(p.Cell) && full.Lift.AsSpan().SequenceEqual(p.Lift), "TB-R12d", "the keep-clear prefilter lays the same plan with a span");
            Check(TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceDebris) < TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceGroomed), "TB-R12d",
                "debris is rougher than corduroy");
        }

        private static void DebrisTextures()
        {
            const int n = 256;
            byte[] alb = TrailRibbonRules.DebrisAlbedo(n), nrm = TrailRibbonRules.DebrisNormal(n), packedN = TrailRibbonRules.PackedNormal(n);
            Luma(alb, out float mean, out float min);
            Console.WriteLine($"INFO  TB-R12 debris albedo mean {mean:F3}, min {min:F3}");
            Check(alb.Length == n * n * 4 && nrm.Length == n * n * 4, "TB-R12e", "RGBA32 at the texture size");
            Check(math.abs(mean - TrailRibbonRules.DebrisAlbedoMean) <= 0.05f && min >= 0.40f && min <= 0.62f, "TB-R12e", $"debris albedo about {TrailRibbonRules.DebrisAlbedoMean} with dark dirt streaks (mean {mean:F3}, min {min:F3})");
            Check(NormalsValid(nrm), "TB-R12e", "the normal map points out of the surface (b over 128)");
            Check(NormalDeviation(nrm, n) > 1.4f * NormalDeviation(packedN, n), "TB-R12e",
                $"chunky: the debris normal bends far more than the packed one ({NormalDeviation(nrm, n):F1} vs {NormalDeviation(packedN, n):F1})");
            Check(WrapStep(alb, n) <= InteriorMaxStep(alb, n) && WrapStep(nrm, n) <= InteriorMaxStep(nrm, n), "TB-R12e",
                "the tiles wrap without a seam (the step across the edge is no larger than the largest interior step)");
            Check(math.abs(TrailRibbonRules.DebrisHeight(0.3f, 0.7f) - TrailRibbonRules.DebrisHeight(1.3f, 2.7f)) < 1e-4f, "TB-R12e", "the block field wraps by whole tiles");
        }

        private static float NormalDeviation(byte[] px, int n)
        {
            double sum = 0;
            for (int i = 0; i < n * n; i++)
                sum += Math.Abs(px[i * 4] - 128) + Math.Abs(px[i * 4 + 1] - 128);
            return (float)(sum / (n * n));
        }

        private static int WrapStep(byte[] px, int n)
        {
            int worst = 0;
            for (int y = 0; y < n; y++)
                for (int ch = 0; ch < 3; ch++)
                    worst = Math.Max(worst, Math.Abs(px[(y * n) * 4 + ch] - px[(y * n + n - 1) * 4 + ch]));
            for (int x = 0; x < n; x++)
                for (int ch = 0; ch < 3; ch++)
                    worst = Math.Max(worst, Math.Abs(px[x * 4 + ch] - px[((n - 1) * n + x) * 4 + ch]));
            return worst;
        }

        private static int InteriorMaxStep(byte[] px, int n)
        {
            int worst = 0;
            for (int y = 0; y < n; y++)
                for (int x = 1; x < n; x++)
                    for (int ch = 0; ch < 3; ch++)
                        worst = Math.Max(worst, Math.Abs(px[(y * n + x) * 4 + ch] - px[(y * n + x - 1) * 4 + ch]));
            for (int y = 1; y < n; y++)
                for (int x = 0; x < n; x++)
                    for (int ch = 0; ch < 3; ch++)
                        worst = Math.Max(worst, Math.Abs(px[(y * n + x) * 4 + ch] - px[((y - 1) * n + x) * 4 + ch]));
            return worst;
        }

        // TB-R12f
        private static void DebrisPreview()
        {
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            const int n = 256;
            byte[] alb = TrailRibbonRules.DebrisAlbedo(n), nrm = TrailRibbonRules.DebrisNormal(n);
            Png(Path.Combine(dir, "debris-albedo.png"), alb, n, n);
            Png(Path.Combine(dir, "debris-normal.png"), nrm, n, n);
            // a bend trail with a slide on its second leg: the plan (debris brown-gray), and the lit render
            TrailShape bend = Bend();
            var keep = new[] { new float3(bend.Pos[0], 14f) };
            Func<float, RibbonSegment> seg = at => at > 300f ? Seg(0.8f, groomed: false) : Seg(1f);
            RibbonPlan b = TrailRibbonRules.Lay(bend, seg, keep, 11u, new float2(170f, 230f));
            PlanPng(Path.Combine(dir, "debris-plan.png"), b);
            // lit render of a straight 36 m stretch: the same plan code, corduroy before the slide and packed after it, debris between
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 48f), 22f);
            RibbonPlan lit = TrailRibbonRules.Lay(s, at => at < 30f ? Seg(1f) : Seg(1f, groomed: false), null, 5u, new float2(14f, 32f));
            LitPng(Path.Combine(dir, "debris-lit.png"), lit, 16f, 1);
            // the long view (a 150 m trail, a 70 m slide) and the same seen from far: box-filtered 8x (about 100-300 m on a city camera), shown 3x
            TrailShape longTrail = TrailRules.Line(float2.zero, new float2(0f, 150f), 30f);
            RibbonPlan far = TrailRibbonRules.Lay(longTrail, at => at < 80f ? Seg(1f) : Seg(1f, groomed: false), null, 21u, new float2(40f, 110f));
            LitPng(Path.Combine(dir, "debris-lit-long.png"), far, 8f, 1);
            LitPng(Path.Combine(dir, "debris-distance.png"), far, 8f, 8);
            Console.WriteLine("INFO  TB-R12 debris previews written: textures, plan (corduroy white, packed gray, debris tan), lit stretch (light from the upper left)");
        }

        /// <summary>A lit plan render: per pixel the cell's surface texture (albedo x a lambert term of the normal map and the lift's slope)
        /// with the light from the upper left at 35 degrees over the horizon, 8 px per m. A preview, not the game's lighting.</summary>
        private static void LitPng(string path, RibbonPlan p, float pxPerM, int boxFilter)
        {
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            foreach (float2 q in p.Xz)
            {
                lo = math.min(lo, q);
                hi = math.max(hi, q);
            }
            int w = (int)math.ceil((hi.x - lo.x) * pxPerM) + 16, h = (int)math.ceil((hi.y - lo.y) * pxPerM) + 16;
            w -= w % boxFilter;
            h -= h % boxFilter;
            var img = new byte[w * h * 4];
            for (int i = 0; i < img.Length; i += 4)
            {
                img[i] = 92; img[i + 1] = 74; img[i + 2] = 58; img[i + 3] = 255;
            }
            const int tex = 256;
            byte[][] alb = { TrailRibbonRules.CorduroyAlbedo(tex), TrailRibbonRules.PackedAlbedo(tex), TrailRibbonRules.IcyAlbedo(tex), TrailRibbonRules.DebrisAlbedo(tex) };
            byte[][] nrm = { TrailRibbonRules.CorduroyNormal(tex), TrailRibbonRules.PackedNormal(tex), TrailRibbonRules.FlatNormal(tex), TrailRibbonRules.DebrisNormal(tex) };
            float3 light = math.normalize(new float3(-0.6f, 0.55f, 0.6f));   // x right, y up (plan north in the image), z up out of the surface
            for (int k = 0; k < p.Rows - 1; k++)
                for (int c = 0; c < p.Cols - 1; c++)
                {
                    byte cell = p.Cell[p.CellIndex(k, c)];
                    if (cell >= TrailRibbonRules.Surfaces)
                        continue;
                    int va = k * p.Cols + c, vb = va + 1, ve = va + p.Cols, vf = ve + 1;
                    float2 a = p.Xz[va], b = p.Xz[vb], e = p.Xz[ve], f = p.Xz[vf];
                    // the lift's slope over the cell (a rough geometric normal added to the texture normal)
                    float dxAB = math.max(0.01f, math.distance(a, b)), dyAE = math.max(0.01f, math.distance(a, e));
                    int sub = math.max(24, (int)math.ceil(3f * pxPerM));
                    for (int sy = 0; sy < sub; sy++)
                        for (int sx = 0; sx < sub; sx++)
                        {
                            float u = (sx + 0.5f) / sub, v = (sy + 0.5f) / sub;
                            float dLx = math.lerp(p.Lift[vb] - p.Lift[va], p.Lift[vf] - p.Lift[ve], v) / dxAB, dLy = math.lerp(p.Lift[ve] - p.Lift[va], p.Lift[vf] - p.Lift[vb], u) / dyAE;
                            float2 q = math.lerp(math.lerp(a, b, u), math.lerp(e, f, u), v);
                            float2 uv = math.lerp(math.lerp(p.Uv[va], p.Uv[vb], u), math.lerp(p.Uv[ve], p.Uv[vf], u), v);
                            int tx = ((int)math.floor((uv.x - math.floor(uv.x)) * tex)) % tex, ty = ((int)math.floor((uv.y - math.floor(uv.y)) * tex)) % tex;
                            int ti = (ty * tex + tx) * 4;
                            float3 col = new float3(alb[cell][ti], alb[cell][ti + 1], alb[cell][ti + 2]) / 255f;
                            float3 tn = math.normalize(new float3(nrm[cell][ti] / 255f * 2f - 1f, nrm[cell][ti + 1] / 255f * 2f - 1f, nrm[cell][ti + 2] / 255f * 2f - 1f));
                            float3 nn = math.normalize(new float3(tn.x - dLx, tn.y - dLy, tn.z));
                            float lam = math.saturate(math.dot(nn, light));
                            float shade = 0.28f + 0.95f * lam;
                            int x = (int)((q.x - lo.x) * pxPerM) + 8, y = h - 1 - ((int)((q.y - lo.y) * pxPerM) + 8);
                            if (x < 0 || y < 0 || x >= w || y >= h)
                                continue;
                            int o = (y * w + x) * 4;
                            img[o] = (byte)(math.saturate(col.x * shade) * 255f);
                            img[o + 1] = (byte)(math.saturate(col.y * shade) * 255f);
                            img[o + 2] = (byte)(math.saturate(col.z * shade) * 255f);
                        }
                }
            if (boxFilter > 1)
            {
                // filter down, then show 3x (nearest) so the file is big enough to look at
                int bw = w / boxFilter, bh = h / boxFilter, z = 3;
                var big = new byte[bw * z * bh * z * 4];
                for (int y = 0; y < bh; y++)
                    for (int x = 0; x < bw; x++)
                    {
                        float r = 0, g = 0, b = 0;
                        for (int yy = 0; yy < boxFilter; yy++)
                            for (int xx = 0; xx < boxFilter; xx++)
                            {
                                int o = ((y * boxFilter + yy) * w + x * boxFilter + xx) * 4;
                                r += img[o]; g += img[o + 1]; b += img[o + 2];
                            }
                        float n2 = boxFilter * boxFilter;
                        for (int yy = 0; yy < z; yy++)
                            for (int xx = 0; xx < z; xx++)
                            {
                                int o = ((y * z + yy) * bw * z + x * z + xx) * 4;
                                big[o] = (byte)(r / n2); big[o + 1] = (byte)(g / n2); big[o + 2] = (byte)(b / n2); big[o + 3] = 255;
                            }
                    }
                PngTopDown(path, big, bw * z, bh * z);
                return;
            }
            PngTopDown(path, img, w, h);
        }
    }
}
