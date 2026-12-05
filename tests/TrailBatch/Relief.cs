// T328 (R3 + R4 of docs research 1.1 TRAILMAP-TERRAIN-RESEARCH, DECISIONS 753 / 756): the trail map relief as one texture, per pixel.
// Cases:
// - TB-M8 the pixel rule (TrailMapRules.ReliefColor / ReliefPixelOf / PackRgba / SnowTint / ForestShares / ForestAt): the literal lights
//         equal Light(az); flat valley ground is the tuned paper-like tone; the per-pixel tone equals the cells' quantized tone at a step
//         center (one look, two routes); the four aspects order as TB-M4 (northwest lightest, southeast darkest); the tint runs valley ->
//         middle -> summit with the middle at the band rule (0.5 ^ 0.8); forest greens and keeps the relief; water covers; RGBA byte order;
//         the forest grid (cells per box, cell of a tree, counts -> cover through the T337 Gaussian blur and smoothstep: a lone tree is no
//         forest, a closed stand is full, a 30 m trail cuts it cleanly, the edge is soft; bilinear between centers); the T337 shadow floor
//         (ShadowCurve: the floor at 0, continuous with slope 1 at the knee, rising, unchanged above the knee).
// - TB-M9 the harness picture: mod/SkiResortUI/harness/relief-ashflat.png is THIS rule over the harness's synthetic Ash Flat mountain
//         (scenarios.js heightAt; T337: random tree positions, closed stands below a ragged tree line plus scattered lone trees everywhere,
//         as a game forest is; cut by the scenario's own trails and lifts; a lake on the plain). It fails when
//         the committed PNG differs from a fresh render (a rule or constant change without a new picture): rerun with --write-relief-png.
//         It also times the per-pixel rule over 512 x 512 in managed code (the job runs it under Burst on worker threads; this is the slow
//         upper bound, printed as INFO).
// Run from the repo root (the PNG and scenarios.js are read relative to it).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private const string ReliefPngPath = "mod/SkiResortUI/harness/relief-ashflat.png";
        private const string ScenariosPath = "mod/SkiResortUI/harness/scenarios.js";

        private struct ArrayGrid : TrailMapRules.IFloatGrid
        {
            public float[] A;
            public float Get(int i) => A[i];
            public void Set(int i, float v) => A[i] = v;
        }

        private static void ReliefTests()
        {
            ReliefPixelRule();
            ReliefForestGrid();
            ReliefHarnessPicture();
        }

        private static int3 Rgb(uint px) => new int3((int)(px & 0xFF), (int)((px >> 8) & 0xFF), (int)((px >> 16) & 0xFF));

        private static float Luma(int3 c) => 0.2126f * c.x + 0.7152f * c.y + 0.0722f * c.z;

        private static void ReliefPixelRule()
        {
            const string W = "trail-map/TB-M8";
            bool lights = math.all(math.abs(TrailMapRules.LightNw - TrailMapRules.Light(315f)) < 1e-6f) &&
                          math.all(math.abs(TrailMapRules.LightW - TrailMapRules.Light(270f)) < 1e-6f) &&
                          math.all(math.abs(TrailMapRules.LightN - TrailMapRules.Light(0f)) < 1e-6f);
            Check(lights, W, "the literal lights equal Light(315), Light(270), Light(0)");

            // flat valley ground: the tuned tone (T328, WAVE4 open call 6): the shadow hue toward the valley tint at ToneFlat
            int3 flat = Rgb(TrailMapRules.ReliefPixelOf(0f, 0f, 0f, 0f, 0f, 4f, 0f, 400f, 0f, 0f));
            var expect = new int3((int)math.round(TrailMapRules.ShadowR * (1f - TrailMapRules.ToneFlat) + TrailMapRules.ValleyR * TrailMapRules.ToneFlat),
                                  (int)math.round(TrailMapRules.ShadowG * (1f - TrailMapRules.ToneFlat) + TrailMapRules.ValleyG * TrailMapRules.ToneFlat),
                                  (int)math.round(TrailMapRules.ShadowB * (1f - TrailMapRules.ToneFlat) + TrailMapRules.ValleyB * TrailMapRules.ToneFlat));
            Console.WriteLine($"INFO  {W}: flat valley ground = rgb({flat.x}, {flat.y}, {flat.z}) (wave 4: rgb(186, 195, 208); paper rgb(232, 237, 242))");
            Check(math.all(flat == expect), W, $"flat valley = shadow -> valley tint at ToneFlat: {flat} vs {expect}");
            Check(Luma(flat) >= 210f, W, $"flat valley reads paper-like (luma {Luma(flat):F1} >= 210; wave 4: 194)");

            // one look, two routes: at a cell step's center the pixel tone equals the cells' (trailMapRules.ts shadeFill of the same code)
            for (int band = 0; band < TrailMapRules.ShadeBands; band++)
            {
                float share = band / (float)(TrailMapRules.ShadeBands - 1);
                float3 snow = TrailMapRules.SnowTint(share);
                float3 cell = math.lerp(new float3(TrailMapRules.ShadowR, TrailMapRules.ShadowG, TrailMapRules.ShadowB), snow, TrailMapRules.ToneFlat);
                int3 px = Rgb(TrailMapRules.ReliefPixelOf(share * 400f, share * 400f, share * 400f, share * 400f, share * 400f, 4f, 0f, 400f, 0f, 0f));
                Check(math.all(math.abs(px - (int3)math.round(cell)) <= 1), W, $"band {band}: the flat pixel equals the cells' flat fill ({px} vs {math.round(cell)})");
            }
            float3 mid = TrailMapRules.SnowTint(0.5f), lo = TrailMapRules.SnowTint(0f), hi = TrailMapRules.SnowTint(1f);
            Check(math.all(mid == new float3(TrailMapRules.MiddleR, TrailMapRules.MiddleG, TrailMapRules.MiddleB)) &&
                  math.all(lo == new float3(TrailMapRules.ValleyR, TrailMapRules.ValleyG, TrailMapRules.ValleyB)) &&
                  math.all(hi == new float3(TrailMapRules.SummitR, TrailMapRules.SummitG, TrailMapRules.SummitB)), W,
                  "the snow tint passes through the three band colors at share 0, 0.5, 1");
            float k = math.pow(0.5f, 0.8f);
            int3 derived = (int3)math.round(lo + (hi - lo) * k);
            Check(math.all(derived == (int3)mid), W, $"the middle tint is the valley-to-summit mix at 0.5 ^ 0.8 ({derived} vs {mid})");
            float l0 = Luma((int3)TrailMapRules.SnowTint(0.25f)), l1 = Luma((int3)TrailMapRules.SnowTint(0.75f));
            Check(l0 < l1, W, "higher ground is a lighter snow");

            // the aspects at 25 degrees: the face looks the way the ground falls; a face that looks northwest rises to the southeast
            float g = math.tan(math.radians(25f));
            float Aspect(float2 faces)
            {
                float2 rise = -math.normalize(faces) * g;   // dz/dx east, dz/dy north
                return Luma(Rgb(TrailMapRules.PackRgba(TrailMapRules.ReliefColor(rise.x, rise.y, 0f, 0f, 400f, 0f, 0f))));
            }
            float nw = Aspect(new float2(-1f, 1f)), ne = Aspect(new float2(1f, 1f)), sw = Aspect(new float2(-1f, -1f)), se = Aspect(new float2(1f, -1f));
            Console.WriteLine($"INFO  {W}: luma at 25 degrees: northwest {nw:F1}, northeast {ne:F1}, southwest {sw:F1}, southeast {se:F1}, flat {Luma(flat):F1}");
            Check(nw > Luma(flat) && ne < Luma(flat) - 8f && math.abs(ne - sw) < 1f && se < ne - 8f, W,
                  "northwest lighter than flat, northeast = southwest darker, southeast darkest (TB-M4's order, continuous)");

            // T337 shadow floor: the steepest shadow is the floor (slate, not the bare shadow hue); continuous, slope 1 and unchanged from the knee
            float f0 = TrailMapRules.ShadowCurve(0f), fk = TrailMapRules.ShadowCurve(TrailMapRules.ToneKnee);
            float slope = (TrailMapRules.ShadowCurve(TrailMapRules.ToneKnee) - TrailMapRules.ShadowCurve(TrailMapRules.ToneKnee - 1e-3f)) / 1e-3f;
            bool rising = true;
            for (int i = 1; i <= 100; i++)
                rising &= TrailMapRules.ShadowCurve(i / 100f) > TrailMapRules.ShadowCurve((i - 1) / 100f);
            Check(Near(f0, TrailMapRules.ToneFloor, 1e-6f) && Near(fk, TrailMapRules.ToneKnee, 1e-5f) && Near(slope, 1f, 0.01f) && rising &&
                  TrailMapRules.ShadowCurve(0.7f) == 0.7f && TrailMapRules.ShadowCurve(TrailMapRules.ToneFlat) == TrailMapRules.ToneFlat && TrailMapRules.ShadowCurve(-1f) == f0, W,
                  $"ShadowCurve: floor {f0} at 0, {fk} at the knee with slope {slope:F3}, rising, unchanged from the knee up (flat ground too)");
            int3 darkest = Rgb(TrailMapRules.PackRgba(TrailMapRules.ReliefColor(-1e3f, 1e3f, 0f, 0f, 400f, 0f, 0f)));
            Console.WriteLine($"INFO  {W}: the darkest relief pixel (a southeast wall) = rgb({darkest.x}, {darkest.y}, {darkest.z}), luma {Luma(darkest):F1} (T328: the bare shadow hue rgb(62, 78, 104))");
            Check(Luma(darkest) >= 110f, W, $"the steepest shadow face is slate, not navy (luma {Luma(darkest):F1} >= 110)");

            // forest: greener, darker, still shaded; water covers whatever the ground
            int3 snowLit = Rgb(TrailMapRules.ReliefPixelOf(0f, 0f, 0f, 0f, 0f, 4f, 0f, 400f, 0f, 0f));
            int3 tree = Rgb(TrailMapRules.ReliefPixelOf(0f, 0f, 0f, 0f, 0f, 4f, 0f, 400f, 1f, 0f));
            Check(tree.y > tree.x && tree.y > tree.z && Luma(tree) < Luma(snowLit), W, $"full forest on flat ground is green and darker ({tree})");
            float2 seRise = -math.normalize(new float2(1f, -1f)) * g;
            int3 treeShadow = Rgb(TrailMapRules.PackRgba(TrailMapRules.ReliefColor(seRise.x, seRise.y, 0f, 0f, 400f, 1f, 0f)));
            Check(Luma(treeShadow) < Luma(tree) - 8f, W, $"forest keeps the relief: a southeast face under trees is darker ({treeShadow} vs {tree})");
            int3 wet = Rgb(TrailMapRules.ReliefPixelOf(0f, 0f, 0f, 0f, 0f, 4f, 0f, 400f, 1f, TrailMapRules.WaterFullDepthM + 1f));
            int3 damp = Rgb(TrailMapRules.ReliefPixelOf(0f, 0f, 0f, 0f, 0f, 4f, 0f, 400f, 0f, TrailMapRules.WaterMinDepthM * 0.5f));
            Check(math.all(wet == new int3(TrailMapRules.WaterR, TrailMapRules.WaterG, TrailMapRules.WaterB)) && math.all(damp == snowLit), W,
                  $"deep water is the water color over forest too; wet ground under {TrailMapRules.WaterMinDepthM} m is not water");
            Check(wet.z > wet.x && !(wet.x < 100 && wet.z > 180), W, "water is a pale gray-blue, not a rating blue");

            // RGBA32 byte order (Texture2D.SetPixelData<uint>: R, G, B, A in memory, little endian)
            uint packed = TrailMapRules.PackRgba(new float3(1f, 2f, 3f));
            Check(packed == 0xFF030201u && TrailMapRules.PackRgba(new float3(-5f, 300f, 127.6f)) == 0xFF80FF00u, W, "PackRgba: R low byte, opaque, clamped and rounded");
        }

        private static void ReliefForestGrid()
        {
            const string W = "trail-map/TB-M8";
            Check(TrailMapRules.ForestCellsFor(600f) == 75 && TrailMapRules.ForestCellsFor(2000f) == 250 && TrailMapRules.ForestCellsFor(50f) == TrailMapRules.ForestMinCells &&
                  TrailMapRules.ForestCellsFor(20000f) == TrailMapRules.ForestCells, W, "forest cells: about 8 m each, clamped to 8 .. 512 per side");
            float2 min = new float2(-100f, 200f);
            Check(TrailMapRules.ForestCellOf(-100f, 200f, min, 100f, 10) == 0 && TrailMapRules.ForestCellOf(-0.01f, 299.99f, min, 100f, 10) == 99 &&
                  TrailMapRules.ForestCellOf(-50f, 215f, min, 100f, 10) == 15 && TrailMapRules.ForestCellOf(0f, 250f, min, 100f, 10) == -1 &&
                  TrailMapRules.ForestCellOf(float.NaN, 250f, min, 100f, 10) == -1, W, "a tree's cell: column east, row from the south; outside = -1");
            // T337: cover from trees per hectare: none to ForestEdgePerHa, full from ForestFullPerHa, a smoothstep between
            Check(TrailMapRules.ForestCover(TrailMapRules.ForestEdgePerHa) == 0f && TrailMapRules.ForestCover(TrailMapRules.ForestFullPerHa) == 1f &&
                  Near(TrailMapRules.ForestCover((TrailMapRules.ForestEdgePerHa + TrailMapRules.ForestFullPerHa) * 0.5f), 0.5f, 1e-5f) &&
                  TrailMapRules.ForestCover(5f) == 0f && TrailMapRules.ForestCover(400f) == 1f, W,
                  $"ForestCover: 0 up to {TrailMapRules.ForestEdgePerHa} / ha, 1 from {TrailMapRules.ForestFullPerHa} / ha, 0.5 halfway");
            // the derivation: the vanilla adult spruce crown (an ellipse in its 9.4 x 8.1 m mesh bounds, 60.2 m2 unrounded) at 60 % and 20 % cover
            const float crown = 60.2f;
            Check(math.abs(0.6f * 10000f / crown - TrailMapRules.ForestFullPerHa) < 1f && math.abs(0.2f * 10000f / crown - TrailMapRules.ForestEdgePerHa) < 1f, W,
                  $"ForestFullPerHa / ForestEdgePerHa = 60 % / 20 % crown cover of the vanilla adult spruce ({0.6f * 10000f / crown:F1} / {0.2f * 10000f / crown:F1})");
            const float cellM = TrailMapRules.ForestCellM;
            const int cells = 40;   // 320 m
            float perCell = cellM * cellM / 10000f;
            var counts = new ArrayGrid { A = new float[cells * cells] };
            var shares = new ArrayGrid { A = new float[cells * cells] };
            // a closed stand everywhere (150 / ha): full everywhere, the box edge too (the kernel renormalized)
            for (int i = 0; i < counts.A.Length; i++)
                counts.A[i] = 150f * perCell;
            int forested = TrailMapRules.ForestShares(ref counts, ref shares, cells, cellM);
            bool allFull = true;
            foreach (float v in shares.A)
                allFull &= v == 1f;
            Check(allFull && forested == cells * cells, W, $"150 trees / ha everywhere = full cover everywhere, the box edge too ({forested} cells counted)");
            // a lone tree: no forest (its blurred peak is about 11 / ha, under the edge): the T328 speckle
            Array.Clear(counts.A, 0, counts.A.Length);
            counts.A[20 * cells + 20] = 1f;
            int lone = TrailMapRules.ForestShares(ref counts, ref shares, cells, cellM);
            float loneMax = 0f;
            foreach (float v in shares.A)
                loneMax = math.max(loneMax, v);
            Check(loneMax == 0f && lone == 0, W, $"a lone tree draws no forest (max cover {loneMax})");
            // three trees in one cell (a small clump, about 33 trees in a 24 m square): still none
            Array.Clear(counts.A, 0, counts.A.Length);
            counts.A[20 * cells + 20] = 3f;
            TrailMapRules.ForestShares(ref counts, ref shares, cells, cellM);
            Check(shares.A[20 * cells + 20] < 0.05f, W, $"a clump of three trees stays snow ({shares.A[20 * cells + 20]:F3})");
            // a 30 m trail (cells 18..21 of x, 32 m) through a 150 / ha stand: its center is clear, 40 m in is full, the edge is soft
            for (int r = 0; r < cells; r++)
                for (int c = 0; c < cells; c++)
                    counts.A[r * cells + c] = c >= 18 && c <= 21 ? 0f : 150f * perCell;
            TrailMapRules.ForestShares(ref counts, ref shares, cells, cellM);
            float center = math.max(shares.A[20 * cells + 19], shares.A[20 * cells + 20]), inStand = shares.A[20 * cells + 26];
            bool soft = false;
            for (int c = 21; c <= 26; c++)
                soft |= shares.A[20 * cells + c] > 0.1f && shares.A[20 * cells + c] < 0.9f;
            Check(center < 0.02f && inStand == 1f && soft, W, $"a 30 m trail cuts the stand cleanly (center {center:F3}, 40 m in {inStand}), with a soft edge");
            // a 10 m gap (one cell) is not a trail: the stand closes over it (no hairline cracks from a missing row of trees)
            for (int r = 0; r < cells; r++)
                for (int c = 0; c < cells; c++)
                    counts.A[r * cells + c] = c == 20 ? 0f : 150f * perCell;
            TrailMapRules.ForestShares(ref counts, ref shares, cells, cellM);
            Check(shares.A[20 * cells + 20] > 0.9f, W, $"a one-cell gap in a stand stays forest ({shares.A[20 * cells + 20]:F3})");
            // bilinear between cell centers: a 2 x 2 grid 0 | 1 read at 4 pixels across
            var g2 = new ArrayGrid { A = new[] { 0f, 1f, 0f, 1f } };
            float a0 = TrailMapRules.ForestAt(ref g2, 2, 0, 0, 4), a1 = TrailMapRules.ForestAt(ref g2, 2, 1, 0, 4), a2 = TrailMapRules.ForestAt(ref g2, 2, 2, 0, 4),
                  a3 = TrailMapRules.ForestAt(ref g2, 2, 3, 0, 4);
            Check(a0 == 0f && Near(a1, 0.25f, 1e-5f) && Near(a2, 0.75f, 1e-5f) && a3 == 1f, W, $"bilinear between cell centers, clamped at the edges ({a0}, {a1}, {a2}, {a3})");
        }

        // ---- TB-M9: the harness picture -------------------------------------------------------------------------------------------------

        /// <summary>scenarios.js heightAt: xm east, zm from the north edge of the 1,600 m box (the same numbers, double then float).</summary>
        private static float AshFlatHeight(double xm, double zm)
        {
            const double box = 1600.0;
            double u = xm / box, v = zm / box;
            double ridge = 420.0 * Math.Exp(-Math.Pow((u - 0.52 + 0.04 * Math.Sin(v * 7.0)) / 0.17, 2.0));
            double shoulder = 160.0 * Math.Exp(-Math.Pow((u - 0.82) / 0.2, 2.0)) * Math.Exp(-Math.Pow((v - 0.3) / 0.25, 2.0));
            double s = Math.Max(0.0, Math.Min(1.0, (0.68 - v) / 0.45));
            double fall = s * s * (3.0 - 2.0 * s);   // smoothstep: the foot of the mountain has no crease
            return (float)(fall * fall * (ridge + shoulder) + 3.0 * Math.Sin(u * 40.0) * Math.Sin(v * 33.0) * 0.1);
        }

        private struct MapLine
        {
            public float[] Pts;   // map units, x right, y down
            public float HalfU;   // half the cleared width, map units
            public bool Loop;
        }

        /// <summary>The trail map scenario's trails and lifts from scenarios.js (the `const trailMapOpen` block), so the picture's forest is cut
        /// where the harness draws them. Empty when the block is not found (INFO line; the picture still renders).</summary>
        private static List<MapLine> ScenarioLines(float boxM)
        {
            var lines = new List<MapLine>();
            if (!File.Exists(ScenariosPath))
                return lines;
            string text = File.ReadAllText(ScenariosPath);
            int at = text.IndexOf("const trailMapOpen", StringComparison.Ordinal);
            int end = at < 0 ? -1 : text.IndexOf("window.SkiScenarios", at, StringComparison.Ordinal);
            if (at < 0 || end < 0)
                return lines;
            string block = text.Substring(at, end - at);
            float u = 1000f / boxM;
            foreach (Match m in Regex.Matches(block, @"loop:\s*(true|false),\s*widthM:\s*([\d.]+),\s*pts:\s*\[([^\]]*)\]"))
            {
                float[] pts = Array.ConvertAll(m.Groups[3].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    s => float.Parse(s, CultureInfo.InvariantCulture));
                float widthM = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                lines.Add(new MapLine { Pts = pts, HalfU = (math.max(widthM, 20f) * 0.5f + 8f) * u, Loop = m.Groups[1].Value == "true" });
            }
            foreach (Match m in Regex.Matches(block, @"x0:\s*(\d+),\s*y0:\s*(\d+),\s*x1:\s*(\d+),\s*y1:\s*(\d+)"))
            {
                float[] pts = { float.Parse(m.Groups[1].Value), float.Parse(m.Groups[2].Value), float.Parse(m.Groups[3].Value), float.Parse(m.Groups[4].Value) };
                lines.Add(new MapLine { Pts = pts, HalfU = 12f * u, Loop = false });
            }
            return lines;
        }

        private static bool InPolygon(float x, float y, float[] p)
        {
            bool inside = false;
            int n = p.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
                if ((p[2 * i + 1] > y) != (p[2 * j + 1] > y) &&
                    x < (p[2 * j] - p[2 * i]) * (y - p[2 * i + 1]) / (p[2 * j + 1] - p[2 * i + 1]) + p[2 * i])
                    inside = !inside;
            return inside;
        }

        private static bool OnALine(float x, float y, List<MapLine> lines)
        {
            foreach (MapLine l in lines)
            {
                if (l.Loop && l.Pts.Length >= 6 && InPolygon(x, y, l.Pts))
                    return true;
                for (int i = 0; i + 3 < l.Pts.Length; i += 2)
                    if (TrailMapRules.DistanceToSegment(new float2(x, y), new float2(l.Pts[i], l.Pts[i + 1]), new float2(l.Pts[i + 2], l.Pts[i + 3])) < l.HalfU)
                        return true;
            }
            return false;
        }

        /// <summary>A stable value noise 0..1 over a 2D lattice (the forest's ragged edge in the harness picture).</summary>
        private static float Noise(float x, float y)
        {
            int x0 = (int)math.floor(x), y0 = (int)math.floor(y);
            float tx = math.smoothstep(0f, 1f, x - x0), ty = math.smoothstep(0f, 1f, y - y0);
            float H(int a, int b) => Hash01(a * 73856093 ^ b * 19349663);
            return math.lerp(math.lerp(H(x0, y0), H(x0 + 1, y0), tx), math.lerp(H(x0, y0 + 1), H(x0 + 1, y0 + 1), tx), ty);
        }

        /// <summary>The harness picture: TrailMapRules over the synthetic Ash Flat box, rows from the north (PNG order), RGBA bytes. Returns
        /// the managed time of the per-pixel rule alone (ms).</summary>
        private static byte[] RenderAshFlat(out double ruleMs, out int forestPx, out int waterPx)
        {
            const float boxM = 1600f;
            const int size = TrailMapRules.ReliefPx;
            float pm = boxM / size;
            float span = math.max(pm, 3.5f);   // the job's span: at least one heightmap texel (3.5 m)
            // the band range from the shade's corner grid (as BuildShade: 97 x 97 corners)
            const int g = TrailMapRules.ShadeCells;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int r = 0; r <= g; r++)
                for (int c = 0; c <= g; c++)
                {
                    float h = AshFlatHeight(c * boxM / g, r * boxM / g);
                    lo = math.min(lo, h);
                    hi = math.max(hi, h);
                }
            // forest counts per cell (as the job: trees in cells, then ForestShares): a synthetic stand below the tree line, cut by the lines
            List<MapLine> lines = ScenarioLines(boxM);
            if (lines.Count == 0)
                Console.WriteLine($"INFO  trail-map/TB-M9: no trails read from {ScenariosPath}: the picture's forest is uncut");
            int cells = TrailMapRules.ForestCellsFor(boxM);
            float cellM = boxM / cells;
            var counts = new ArrayGrid { A = new float[cells * cells] };
            var shares = new ArrayGrid { A = new float[cells * cells] };
            // T337: a game forest, not a grid: each 8 m site holds a tree at random (a stand 140 / ha: 90 % of sites; open ground below
            // the tree line 8 / ha: lone trees, the speckle the T328 rule drew), placed at random in its site
            const float treeStepM = 8f;
            const float standPerHa = 140f, lonePerHa = 8f;
            int site = 0;
            for (float z = treeStepM * 0.5f; z < boxM; z += treeStepM)
                for (float x = treeStepM * 0.5f; x < boxM; x += treeStepM)
                {
                    site++;
                    float jx = x + (Hash01(site * 3 + 1) - 0.5f) * treeStepM, jz = z + (Hash01(site * 3 + 2) - 0.5f) * treeStepM;
                    float zmNorth = boxM - jz;
                    float share = TrailMapRules.HeightShare(AshFlatHeight(jx, zmNorth), lo, hi);
                    float edge = 0.55f + 0.18f * (Noise(jx / 120f, jz / 120f) - 0.5f);   // the tree line, ragged
                    bool stand = share < edge && share > 0.012f + 0.02f * Noise(jx / 60f, jz / 60f) && Noise(jx / 70f + 7f, jz / 70f) > 0.12f;
                    float perHa = stand ? standPerHa : share < edge + 0.08f ? lonePerHa : 0f;
                    if (Hash01(site * 3 + 3) >= perHa * treeStepM * treeStepM / 10000f || OnALine(jx / boxM * 1000f, zmNorth / boxM * 1000f, lines))
                        continue;
                    int cell = TrailMapRules.ForestCellOf(jx, jz, float2.zero, boxM, cells);
                    if (cell >= 0)
                        counts.A[cell] += 1f;
                }
            TrailMapRules.ForestShares(ref counts, ref shares, cells, cellM);
            // a lake on the plain, east of the lower lift (map units 900, 700, radius 55 x 38)
            float WaterAt(float xm, float zmNorth)
            {
                float dx = (xm / boxM * 1000f - 900f) / 55f, dy = (zmNorth / boxM * 1000f - 705f) / 38f;
                return math.saturate((1f - math.sqrt(dx * dx + dy * dy)) * 6f) * 3f;
            }
            var px = new uint[size * size];
            forestPx = waterPx = 0;
            var sw = Stopwatch.StartNew();
            for (int py = 0; py < size; py++)   // texture rows from the south, as the job
                for (int pxi = 0; pxi < size; pxi++)
                {
                    float x = (pxi + 0.5f) * pm, zm = boxM - (py + 0.5f) * pm;   // zm from the north edge
                    float hC = AshFlatHeight(x, zm), hE = AshFlatHeight(x + span, zm), hW = AshFlatHeight(x - span, zm);
                    float hN = AshFlatHeight(x, zm - span), hS = AshFlatHeight(x, zm + span);
                    float forest = TrailMapRules.ForestAt(ref shares, cells, pxi, py, size);
                    float water = WaterAt(x, zm);
                    px[py * size + pxi] = TrailMapRules.ReliefPixelOf(hC, hE, hW, hN, hS, span, lo, hi, forest, water);
                    if (forest > 0.5f) forestPx++;
                    if (water > TrailMapRules.WaterMinDepthM) waterPx++;
                }
            ruleMs = sw.Elapsed.TotalMilliseconds;
            var rgba = new byte[size * size * 4];
            for (int row = 0; row < size; row++)
            {
                int src = (size - 1 - row) * size;   // PNG rows from the north
                for (int c = 0; c < size; c++)
                {
                    uint v = px[src + c];
                    int o = (row * size + c) * 4;
                    rgba[o] = (byte)v;
                    rgba[o + 1] = (byte)(v >> 8);
                    rgba[o + 2] = (byte)(v >> 16);
                    rgba[o + 3] = (byte)(v >> 24);
                }
            }
            return rgba;
        }

        private static void ReliefHarnessPicture()
        {
            const string W = "trail-map/TB-M9";
            byte[] fresh = RenderAshFlat(out double ms, out int forestPx, out int waterPx);
            // warm: a second run of the rule alone (the first includes the JIT)
            RenderAshFlat(out double ms2, out _, out _);
            const int size = TrailMapRules.ReliefPx;
            Console.WriteLine($"INFO  {W}: {size} x {size} pixels, managed .NET per-pixel rule incl. 5 analytic heights: {ms:F1} ms cold, {ms2:F1} ms warm " +
                              $"(one thread; the game runs it as a Burst job on worker threads); forest {forestPx} px, water {waterPx} px");
            Check(forestPx > size * size / 20 && waterPx > 200, W, $"the harness picture shows forest and water ({forestPx} / {waterPx} px)");
            bool write = Array.IndexOf(Environment.GetCommandLineArgs(), "--write-relief-png") >= 0;
            if (write)
            {
                File.WriteAllBytes(ReliefPngPath, ReliefPng.Encode(fresh, size, size));
                Console.WriteLine($"INFO  {W}: wrote {ReliefPngPath} ({new FileInfo(ReliefPngPath).Length:N0} bytes)");
            }
            if (!File.Exists(ReliefPngPath))
            {
                Check(false, W, $"{ReliefPngPath} is missing (run TrailBatch with --write-relief-png from the repo root)");
                return;
            }
            byte[] committed = ReliefPng.Decode(File.ReadAllBytes(ReliefPngPath), out int w, out int h);
            if (committed == null || w != size || h != size)
            {
                Check(false, W, $"{ReliefPngPath}: not a {size} x {size} RGBA PNG of this writer");
                return;
            }
            int off = 0, worst = 0;
            for (int i = 0; i < fresh.Length; i++)
            {
                int d = Math.Abs(fresh[i] - committed[i]);
                if (d > 1) off++;
                worst = Math.Max(worst, d);
            }
            Check(off == 0, W, $"{ReliefPngPath} is the current rule's picture ({off} channel values off by more than 1, worst {worst}): rerun with --write-relief-png");
        }

        /// <summary>A minimal PNG writer and reader for 8-bit RGBA (filter Sub on every row, zlib by ZLibStream). Reads only what it writes.</summary>
        private static class ReliefPng
        {
            private static readonly uint[] Crc = MakeCrc();

            private static uint[] MakeCrc()
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++)
                        c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    t[n] = c;
                }
                return t;
            }

            private static uint CrcOf(byte[] type, byte[] data)
            {
                uint c = 0xFFFFFFFFu;
                foreach (byte b in type) c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
                foreach (byte b in data) c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
                return c ^ 0xFFFFFFFFu;
            }

            private static void Chunk(Stream s, string type, byte[] data)
            {
                byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
                WriteU32(s, (uint)data.Length);
                s.Write(t, 0, 4);
                s.Write(data, 0, data.Length);
                WriteU32(s, CrcOf(t, data));
            }

            private static void WriteU32(Stream s, uint v)
            {
                s.WriteByte((byte)(v >> 24));
                s.WriteByte((byte)(v >> 16));
                s.WriteByte((byte)(v >> 8));
                s.WriteByte((byte)v);
            }

            private static uint ReadU32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);

            public static byte[] Encode(byte[] rgba, int w, int h)
            {
                var raw = new byte[h * (w * 4 + 1)];
                for (int y = 0; y < h; y++)
                {
                    int o = y * (w * 4 + 1);
                    raw[o] = 1;   // Sub
                    for (int i = 0; i < w * 4; i++)
                        raw[o + 1 + i] = (byte)(rgba[y * w * 4 + i] - (i >= 4 ? rgba[y * w * 4 + i - 4] : 0));
                }
                byte[] z;
                using (var ms = new MemoryStream())
                {
                    using (var zs = new ZLibStream(ms, CompressionLevel.SmallestSize, true))
                        zs.Write(raw, 0, raw.Length);
                    z = ms.ToArray();
                }
                using var png = new MemoryStream();
                png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                var ihdr = new byte[13];
                ihdr[0] = (byte)(w >> 24); ihdr[1] = (byte)(w >> 16); ihdr[2] = (byte)(w >> 8); ihdr[3] = (byte)w;
                ihdr[4] = (byte)(h >> 24); ihdr[5] = (byte)(h >> 16); ihdr[6] = (byte)(h >> 8); ihdr[7] = (byte)h;
                ihdr[8] = 8; ihdr[9] = 6;   // 8 bit, RGBA
                Chunk(png, "IHDR", ihdr);
                Chunk(png, "IDAT", z);
                Chunk(png, "IEND", Array.Empty<byte>());
                return png.ToArray();
            }

            public static byte[] Decode(byte[] png, out int w, out int h)
            {
                w = h = 0;
                if (png.Length < 33 || png[0] != 137 || png[1] != 80)
                    return null;
                var idat = new MemoryStream();
                for (int o = 8; o + 8 <= png.Length;)
                {
                    int len = (int)ReadU32(png, o);
                    string type = System.Text.Encoding.ASCII.GetString(png, o + 4, 4);
                    if (type == "IHDR")
                    {
                        w = (int)ReadU32(png, o + 8);
                        h = (int)ReadU32(png, o + 12);
                        if (png[o + 16] != 8 || png[o + 17] != 6)
                            return null;
                    }
                    else if (type == "IDAT")
                        idat.Write(png, o + 8, len);
                    o += 12 + len;
                }
                idat.Position = 0;
                var raw = new MemoryStream();
                using (var zs = new ZLibStream(idat, CompressionMode.Decompress))
                    zs.CopyTo(raw);
                byte[] r = raw.ToArray();
                int stride = w * 4;
                if (r.Length != h * (stride + 1))
                    return null;
                var outp = new byte[h * stride];
                for (int y = 0; y < h; y++)
                {
                    int o = y * (stride + 1);
                    byte f = r[o];
                    for (int i = 0; i < stride; i++)
                    {
                        byte left = i >= 4 ? outp[y * stride + i - 4] : (byte)0;
                        byte up = y > 0 ? outp[(y - 1) * stride + i] : (byte)0;
                        byte v = r[o + 1 + i];
                        outp[y * stride + i] = f switch
                        {
                            0 => v,
                            1 => (byte)(v + left),
                            2 => (byte)(v + up),
                            _ => throw new InvalidDataException($"PNG filter {f}: this reader takes only its own files (0, 1, 2)"),
                        };
                    }
                }
                return outp;
            }
        }
    }
}
