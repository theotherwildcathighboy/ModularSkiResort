// T3 (PLAN-1.1): the look side of the trail. Cases:
//   TB-R1..R8  the ribbon layout and textures (TrailRibbonRules.cs): columns, lifts, surfaces, feather, keep-clear, winding, textures, cost
//   TB-R9..R11 the rebuild rules (critic 2026-12-04 item 1): the keep-clear prefilter lays the same plan, the terrain signature, the
//              draw key (what the ribbon draws, not every 5 cm of depth)
//   TB-E1..E7  guns, hydrants and masts along the trail walls (TrailPropRules.cs, V2 A32 and the A29 density)
//   TB-G1..G4  the groomer drives the spine (GroomerCenterline.FromSpine)
//   TB-G5..G8  the drive keeps off a lift line running along the trail (GroomerCenterline.AvoidLines): a parallel line is passed at
//              the keep distance, a crossing is driven straight, a narrow trail keeps the groomer on the snow, a short line eases aside
//   TB-S10     T154: a dusting of fresh snow does not stop the guns of a thin segment; a deep base does
// With TB_PREVIEW_DIR set, the texture and a ribbon plan write PNG previews there (the look critique's offline set).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void TrailLookTests()
        {
            RibbonColumns();
            RibbonLay();
            RibbonSurfaces();
            RibbonKeepClear();
            RibbonWinding();
            RibbonOutline();   // r17: the smooth outline (test slot 11's saw-tooth)
            RibbonTextures();
            RibbonFromModel();
            RibbonCost();
            RibbonKeepPrefilter();
            RibbonTerrainSignature();
            RibbonDrawKey();
            TrailDebrisTests();   // T354e
            PropSpacing();
            PropWalls();
            PropKinds();
            PropBlocked();
            GroomerSpine();
            GroomerAvoidLines();
            SnowDustingT154();
        }

        private static RibbonSegment Seg(float depth, bool groomed = true, bool icy = false, float wear = 0f) =>
            new RibbonSegment { DepthM = depth, Groomed = groomed, Icy = icy, Wear = wear };

        // TB-R1
        private static void RibbonColumns()
        {
            Check(TrailRibbonRules.Columns(12f) == 6 && TrailRibbonRules.Columns(60f) == 25 && TrailRibbonRules.Columns(0f) == TrailRibbonRules.MinColumns &&
                  TrailRibbonRules.Columns(400f) == TrailRibbonRules.MaxColumns, "TB-R1", "columns at most 2.5 m apart, 5..41");
        }

        // TB-R2
        private static void RibbonLay()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 7u);
            Check(p.Rows == 151 && p.Cols == 13, "TB-R2a", $"300 m x 30 m = 151 rows at 2 m, 13 columns (got {p.Rows} x {p.Cols})");
            int mid = 75 * p.Cols + p.Cols / 2;
            float want = TrailRibbonRules.BaseLiftM + math.min(TrailRibbonRules.MaxDepthLiftM, TrailRibbonRules.DepthLiftPerM) + TrailRibbonRules.OverlapBias(7u);
            Check(Near(p.Lift[mid], want, 1e-4f), "TB-R2b", $"the middle lifts base + depth term + the trail's overlap bias ({p.Lift[mid]:F3} m, want {want:F3})");
            Check(Near(p.Lift[75 * p.Cols], TrailRibbonRules.EdgeLiftM, 1e-4f) && Near(p.Lift[p.Cols / 2], TrailRibbonRules.EdgeLiftM, 1e-4f),
                "TB-R2c", "the wall and the end sit at the edge lift (no step at the border)");
            Check(Near(p.Xz[75 * p.Cols].x, -15f, 0.01f) && Near(p.Xz[75 * p.Cols + p.Cols - 1].x, 15f, 0.01f), "TB-R2d", "the columns span the full width");
            int innerNotWhole = 0, wallClipped = 0, groomed = 0;
            const int capRows = 8;   // r19: the round ends (radius 15 m = 7.5 rows) clip their own cells: TB-R15
            for (int k = capRows; k < p.Rows - 1 - capRows; k++)
                for (int c = 0; c < p.Cols - 1; c++)
                {
                    int ci = p.CellIndex(k, c);
                    bool wall = c == 0 || c == p.Cols - 2;
                    if (wall && p.Part[ci] == 1) wallClipped++;
                    if (!wall && p.Part[ci] != 2) innerNotWhole++;
                }
            for (int i = 0; i < p.Cell.Length; i++)
                if (p.Cell[i] == TrailRibbonRules.SurfaceGroomed)
                    groomed++;
            int cellHoles = 0;
            for (int k = capRows; k < p.Rows - 1 - capRows; k++)
                for (int c = 0; c < p.Cols - 1; c++)
                    if (p.Part[p.CellIndex(k, c)] == 0)
                        cellHoles++;
            int wallRows = p.Rows - 1 - 2 * capRows;
            Check(innerNotWhole == 0 && wallClipped == 2 * wallRows && cellHoles == 0, "TB-R2e",
                $"deep snow: every inner cell whole, every wall cell clipped by the outline ({innerNotWhole} inner not whole, {wallClipped} of " +
                $"{2 * wallRows} wall cells clipped, {cellHoles} whole-cell holes; the round ends left out): no cell drops out, so no staircase");
            Check(groomed == p.Cell.Length - p.Holes, "TB-R2f", "every drawn cell of a groomed trail is corduroy");
            float2 uv0 = p.Uv[0], uv1 = p.Uv[p.Cols];
            Check(Near(uv1.y - uv0.y, TrailRibbonRules.RowStepM / TrailRibbonRules.TileM, 1e-4f) && Near(uv0.x, -15f / TrailRibbonRules.TileM, 1e-4f),
                "TB-R2g", "UVs in meters over the tile: along the spine in v, across in u (the corduroy runs down the fall line)");
        }

        // TB-R3
        private static void RibbonSurfaces()
        {
            Check(TrailRibbonRules.SurfaceOf(Seg(0.05f)) == TrailRibbonRules.Hole && TrailRibbonRules.SurfaceOf(Seg(0.5f, icy: true)) == TrailRibbonRules.SurfaceIcy &&
                  TrailRibbonRules.SurfaceOf(Seg(0.5f, groomed: false)) == TrailRibbonRules.SurfaceNatural &&
                  TrailRibbonRules.SurfaceOf(Seg(0.5f, wear: 0.6f)) == TrailRibbonRules.SurfacePacked &&
                  TrailRibbonRules.BaseOf(Seg(0.5f, wear: 0.6f)) == TrailRibbonRules.SurfaceGroomed &&
                  TrailRibbonRules.SurfaceOf(Seg(0.5f)) == TrailRibbonRules.SurfaceGroomed, "TB-R3a",
                  "bare = hole, icy, natural (r110: a natural trail never draws groomed or chop), chop past half worn, corduroy");
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 400f), 40f);
            float cover = (0.15f - TrailRibbonRules.PatchyNoneM) / (TrailRibbonRules.PatchyFullM - TrailRibbonRules.PatchyNoneM);
            double groundShare = 0;
            int seeds = 0;
            for (uint seed = 3u; seed < 11u; seed++, seeds++)
            {
                RibbonPlan t = TrailRibbonRules.Lay(s, _ => Seg(0.15f), null, seed);
                groundShare += 1.0 - DrawnArea(t, new float2(-15f, 10f), new float2(15f, 390f)) / (30.0 * 380.0);
            }
            groundShare /= seeds;
            Console.WriteLine($"INFO  TB-R3 15 cm of snow: {groundShare:P0} of the inner area shows the ground over {seeds} seeds (want {1f - cover:P0})");
            Check(math.abs(groundShare - (1f - cover)) < 0.07f, "TB-R3b", "thin snow is patchy by depth (the ground's area share within 7 points)");
            RibbonPlan thin = TrailRibbonRules.Lay(s, _ => Seg(0.15f), null, 3u);
            RibbonPlan again = TrailRibbonRules.Lay(s, _ => Seg(0.15f), null, 3u);
            Check(again.Cell.SequenceEqual(thin.Cell) && again.Xz.SequenceEqual(thin.Xz), "TB-R3c", "the patches are stable for a seed (a rebuild keeps the same ground spots)");
            Check(OutlineSmooth(thin, out string why), "TB-R3d", $"the patches have smooth outlines, no cell steps ({why})");
        }

        // TB-R4
        private static void RibbonKeepClear()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            var keep = new[] { new float3(0f, 150f, 14f), new float3(14f, 60f, 1.5f) };   // a station mid-trail, a gun base at the wall
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f), keep, 1u);
            float worstIn = MinDrawnDistance(p, new float2(0f, 150f));
            Check(worstIn >= 14f - 0.1f, "TB-R4a", $"nothing draws inside a station's keep-clear circle (nearest drawn point {worstIn:F2} m, radius 14)");
            bool liftFloor = true;
            for (int i = 0; i < p.GridVertices; i++)
                if (math.distance(p.Xz[i], new float2(0f, 150f)) <= 14f && !Near(p.Lift[i], TrailRibbonRules.EdgeLiftM, 1e-5f))
                    liftFloor = false;
            Check(liftFloor, "TB-R4b", "the lift is the edge lift inside the circle (no bright sliver at the station, no lift-0 band that flickers with the ground)");
            float near = p.Lift[75 * p.Cols + p.Cols / 2 - 0];
            Check(Near(near, TrailRibbonRules.EdgeLiftM, 1e-5f), "TB-R4c", "the vertex on the station center has only the edge lift");
            float rimLo = float.MaxValue, rimHi = 0f;
            for (int i = p.OutlineStart; i < p.OutlineStart + p.OutlinePoints; i++)
            {
                float d = math.distance(p.Xz[i], new float2(0f, 150f));
                if (d < 16f && math.abs(p.Xz[i].x) < 9f)   // the station's rim, away from the walls (where they meet, the outline rounds the corner)
                {
                    rimLo = math.min(rimLo, d);
                    rimHi = math.max(rimHi, d);
                }
            }
            Console.WriteLine($"INFO  TB-R4 station rim: outline points {rimLo:F3}-{rimHi:F3} m from the center (radius 14)");
            Check(rimLo >= 13.9f && rimHi <= 14.1f, "TB-R4d", $"the station's rim is a smooth circle: every outline point within 0.1 m of the radius ({rimLo:F2}-{rimHi:F2})");
            float gunIn = MinDrawnDistance(p, new float2(14f, 60f));
            Check(gunIn >= 1.5f - 0.25f, "TB-R4e", $"the gun base at the wall stays clear ({gunIn:F2} m, radius 1.5; chords of the small circle cut in up to 0.25 m)");
        }

        // TB-R5
        private static void RibbonWinding()
        {
            Check(TrailRibbonRules.UpWinding(new float2(0f, 1f), new float2(1f, 0f)) && !TrailRibbonRules.UpWinding(new float2(0f, 1f), new float2(-1f, 0f)),
                "TB-R5a", "the winding test: forward x right pointing up keeps (a, e, b)");
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 100f), 20f);
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 9u);
            int[][] t = TrailRibbonRules.Triangles(p, false);
            int whole = p.Part.Count(x => x == 2);
            Check(t.Sum(a => a.Length) == 3 * (p.TopTriangles + 2 * p.OutlineSegments) && p.TopTriangles >= 2 * whole && p.TopTriangles <= 4 * (whole + p.Clipped),
                "TB-R5b", $"two triangles per whole cell, one to four per clipped cell, two skirt triangles per outline segment ({p.TopTriangles} top, " +
                $"{p.OutlineSegments} segments)");
            // every top triangle faces the same way: up on a trail drawn toward +z (columns run left to right = +x)
            int[] g = t[TrailRibbonRules.SurfaceGroomed];
            float2 fwd = p.Xz[p.Cols] - p.Xz[0], right = p.Xz[p.Cols - 1] - p.Xz[0];
            int agree = 0, disagree = 0;
            for (int i = 0; i < g.Length; i += 3)
            {
                if (g[i] >= p.SkirtStart || g[i + 1] >= p.SkirtStart || g[i + 2] >= p.SkirtStart)
                    continue;   // a skirt triangle stands vertical
                float3 a3 = new float3(p.Xz[g[i]].x, 0f, p.Xz[g[i]].y), e3 = new float3(p.Xz[g[i + 1]].x, 0f, p.Xz[g[i + 1]].y), b3 = new float3(p.Xz[g[i + 2]].x, 0f, p.Xz[g[i + 2]].y);
                float cy = math.cross(e3 - a3, b3 - a3).y;
                if (math.abs(cy) < 1e-4f)
                    continue;
                if ((cy > 0f) == TrailRibbonRules.UpWinding(fwd, right)) agree++;
                else disagree++;
            }
            Check(agree > 0 && disagree == 0, "TB-R5c", $"the system's flip choice matches every top triangle the list holds, clipped ones too ({agree} agree, {disagree} not)");
            Check(Watertight(p, out string why), "TB-R5d", $"the top surface is one sheet: every inner edge shared by two triangles, the edges used once are the outline ({why})");
        }

        // TB-R6
        private static void RibbonTextures()
        {
            const int n = 256;
            byte[] cord = TrailRibbonRules.CorduroyAlbedo(n), icy = TrailRibbonRules.IcyAlbedo(n), packed = TrailRibbonRules.PackedAlbedo(n);
            byte[] cordN = TrailRibbonRules.CorduroyNormal(n), packedN = TrailRibbonRules.PackedNormal(n), flat = TrailRibbonRules.FlatNormal(n);
            Check(cord.Length == n * n * 4 && cordN.Length == n * n * 4, "TB-R6a", "RGBA32 at the texture size");
            Luma(cord, out float cMean, out float cMin);
            Luma(packed, out float pMean, out float pMin);
            Luma(icy, out float iMean, out float iMin);
            Console.WriteLine($"INFO  TB-R6 albedo mean / min: corduroy {cMean:F3} / {cMin:F3}, packed {pMean:F3} / {pMin:F3}, icy {iMean:F3} / {iMin:F3}");
            Check(cMean >= 0.78f && cMean <= 0.92f && pMean >= 0.78f && pMean <= 0.92f, "TB-R6b",
                "corduroy and chop albedo bytes 0.78-0.92 (sRGB of the vanilla-matched SnowLinear, r110)");
            Check(iMean >= 0.5f && iMean <= 0.68f && iMin >= 0.4f, "TB-R6c", $"the ice reads as ice: about 0.6 (mean {iMean:F3}), never black (min {iMin:F3})");
            Check(NormalsValid(cordN) && NormalsValid(packedN) && NormalsValid(flat), "TB-R6d", "normal maps point out of the surface (b over 128)");
            Check(Seamless(cord, n) && Seamless(cordN, n) && SeamlessRel(packedN, n), "TB-R6e", "the tiles wrap without a seam (left and right columns, top and bottom rows)");
            Check(GrooveContrast(cordN, n) > 3f * GrooveContrast(packedN, n), "TB-R6f", "the corduroy normal is much stronger across the grooves than the packed one");
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                Png(Path.Combine(dir, "corduroy-albedo.png"), cord, n, n);
                Png(Path.Combine(dir, "corduroy-normal.png"), cordN, n, n);
                Png(Path.Combine(dir, "packed-albedo.png"), packed, n, n);
                Png(Path.Combine(dir, "packed-normal.png"), packedN, n, n);
                Png(Path.Combine(dir, "icy-albedo.png"), icy, n, n);
                Console.WriteLine($"INFO  TB-R6 texture previews written to {Path.GetFileName(dir)}");
            }
        }

        // TB-R7
        private static void RibbonFromModel()
        {
            uint frame = 1;
            TrailSnowModel m = SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 600f);
            SnowRun(m, 72f, 3.1f, 500f, Fill(100, 0f), ref frame);   // TB-S5's trail: the run-out under the gun gate stays bare
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, -1000f), 30f);
            RibbonPlan p = TrailRibbonRules.Lay(s, at => TrailRibbonRules.SegmentAt(m, at), null, 5u);
            int topHoles = 0, bottomHoles = 0, cells = p.Cols - 1;
            int top = 0, bottom = 0;
            for (int k = 8; k < p.Rows - 1; k++)   // r19: past the top's round end (radius 15 m)
            {
                for (int c = 1; c < p.Cols - 2; c++)
                {
                    bool hole = p.Cell[p.CellIndex(k, c)] == TrailRibbonRules.Hole;
                    if (k < (p.Rows - 1) / 2) { top++; if (hole) topHoles++; }
                    else if (k >= (p.Rows - 1) * 92 / 100) { bottom++; if (hole) bottomHoles++; }
                }
            }
            Console.WriteLine($"INFO  TB-R7 model-driven ribbon: top half {topHoles}/{top} ground cells, last 8 % {bottomHoles}/{bottom}");
            Check(topHoles == 0 && bottomHoles == bottom, "TB-R7", "the ribbon draws the model: a covered top, a bare run-out");
            _ = cells;
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                TrailShape bend = Bend();
                var keep = new[] { new float3(bend.Pos[0], 14f), new float3(bend.Pos[bend.Count / 2] + new float2(19f, 0f), 1.5f) };
                RibbonPlan b = TrailRibbonRules.Lay(bend, at => at > 230f && at < 260f ? Seg(0.12f) : at > 120f && at < 160f ? Seg(0.8f, icy: true)
                    : at > 300f ? Seg(0.8f, groomed: false) : Seg(1f), keep, 11u);
                PlanPng(Path.Combine(dir, "ribbon-plan.png"), b);
                Console.WriteLine("INFO  TB-R7 ribbon plan preview written (corduroy white, packed gray, icy blue, ground brown)");
            }
        }

        // TB-R8
        private static void RibbonCost()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 2000f), 60f);
            var sw = Stopwatch.StartNew();
            RibbonPlan p = null;
            for (int i = 0; i < 5; i++)
                p = TrailRibbonRules.Lay(s, _ => Seg(0.6f), new[] { new float3(0f, 0f, 14f) }, 2u);
            double ms = sw.Elapsed.TotalMilliseconds / 5;
            int[][] t = TrailRibbonRules.Triangles(p, false);
            Console.WriteLine($"INFO  TB-R8 2 km x 60 m ribbon: {p.Rows} x {p.Cols} vertices, {t.Sum(a => a.Length) / 3} triangles, lay {ms:F1} ms on this host");
            Check(ms < 40.0, "TB-R8", $"a 2 km wide trail lays in under 40 ms on the host (one build per frame; {ms:F1} ms)");
        }

        // TB-R9: the field case (w2-mod.log:1463, trail 65693:7: 1,222 m, 613 x 36 vertices, 39 keep-clear points, 117 ms in game)
        private static void RibbonKeepPrefilter()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 1222f), 87.5f);
            var keep = new List<float3> { new float3(0f, 0f, 14f), new float3(0f, 1222f, 14f) };
            var rng = new System.Random(65693);
            for (int i = 0; i < 37; i++)   // guns and masts along both walls, a few inside
                keep.Add(new float3((float)(rng.NextDouble() < 0.5 ? -1 : 1) * (float)(30.0 + 16.0 * rng.NextDouble()),
                                    (float)(1222.0 * rng.NextDouble()), 1.5f));
            float3[] k = keep.ToArray();
            RibbonPlan fast = null, full = null;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 5; i++)
                fast = TrailRibbonRules.Lay(s, _ => Seg(0.6f), k, 7u, true);
            double fastMs = sw.Elapsed.TotalMilliseconds / 5;
            sw.Restart();
            for (int i = 0; i < 5; i++)
                full = TrailRibbonRules.Lay(s, _ => Seg(0.6f), k, 7u, false);
            double fullMs = sw.Elapsed.TotalMilliseconds / 5;
            bool same = fast.Lift.Length == full.Lift.Length && fast.Cell.Length == full.Cell.Length && fast.Holes == full.Holes;
            for (int i = 0; same && i < fast.Lift.Length; i++)
                same = fast.Lift[i] == full.Lift[i];
            for (int i = 0; same && i < fast.Cell.Length; i++)
                same = fast.Cell[i] == full.Cell[i];
            Console.WriteLine($"INFO  TB-R9 1,222 m x 87.5 m, {fast.Rows} x {fast.Cols} vertices, {k.Length} keep-clear points: lay {fastMs:F1} ms " +
                              $"with the row prefilter, {fullMs:F1} ms testing every vertex (this host)");
            Check(fast.Rows == 612 && fast.Cols == 36, "TB-R9a", $"the field trail's size ({fast.Rows} x {fast.Cols})");
            Check(same, "TB-R9b", "the prefilter lays the same plan bit for bit (lifts, cells, holes)");
            Check(fastMs < 30.0, "TB-R9c", $"the field trail lays in under 30 ms on the host with 39 points ({fastMs:F1} ms)");
            var bend = Bend();
            var bk = new[] { new float3(bend.Pos[0], 14f), new float3(bend.Pos[bend.Count / 2] + new float2(19f, 0f), 1.5f),
                             new float3(bend.Pos[bend.Count / 3] + new float2(-6f, 3f), 1.5f), new float3(bend.Pos[bend.Count - 1], 14f) };
            RibbonPlan a = TrailRibbonRules.Lay(bend, _ => Seg(0.6f), bk, 3u, true), b = TrailRibbonRules.Lay(bend, _ => Seg(0.6f), bk, 3u, false);
            bool bendSame = a.Holes == b.Holes;
            for (int i = 0; bendSame && i < a.Lift.Length; i++)
                bendSame = a.Lift[i] == b.Lift[i];
            for (int i = 0; bendSame && i < a.Cell.Length; i++)
                bendSame = a.Cell[i] == b.Cell[i];
            Check(bendSame, "TB-R9d", "the same on a bend (rows fan out on the inside of the curve)");
        }

        // TB-R10
        private static void RibbonTerrainSignature()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 400f), 30f);
            var pts = new List<float2>();
            int n = TrailRibbonRules.SignaturePoints(s, pts);
            Check(n == 51 * TrailRibbonRules.SignatureAcross.Length && pts.Count == n, "TB-R10a", $"400 m = 51 rows of 5 points ({n})");
            Check(Near(pts[0].x, -12f, 0.01f) && Near(pts[4].x, 12f, 0.01f), "TB-R10b", "the outer points sit at 80 % of the half width");
            var h = new float[n];
            for (int i = 0; i < n; i++)
                h[i] = 1000f - 0.25f * pts[i].y;
            uint sig = TrailRibbonRules.TerrainSignature(h, 0, n);
            var noise = (float[])h.Clone();
            for (int i = 0; i < n; i++)
                noise[i] += 0.004f;   // readback noise, well under half a quantum
            var brush = (float[])h.Clone();
            brush[n / 2] += 0.2f;      // a terraform brush under one point
            var shifted = new float[n + 3];
            Array.Copy(h, 0, shifted, 3, n);
            Check(TrailRibbonRules.TerrainSignature(noise, 0, n) == sig, "TB-R10c", "4 mm of noise keeps the signature (no rebuild)");
            Check(TrailRibbonRules.TerrainSignature(brush, 0, n) != sig, "TB-R10d", "20 cm under one point changes it (a rebuild)");
            Check(TrailRibbonRules.TerrainSignature(shifted, 3, n) == sig, "TB-R10e", "an offset slice reads the same heights the same");
        }

        // TB-R11: the w2 case: one trail rebuilt 4 times in 30 s (09:30:00-09:30:29) while its guns built the pack
        private static void RibbonDrawKey()
        {
            uint frame = 1;
            TrailSnowModel m = SnowLine(1000f, 30f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 300f);
            int lookChanges = 0, drawChanges = 0, deepDrawChanges = 0;
            int look = TrailSnowRules.LookKey(m), draw = TrailRibbonRules.DrawKey(m);
            float dt = 512f / RunSnowRules.FramesPerGameHour;   // TrailSnowSystem.StepFrames: one pass per 512 sim frames
            float[] none = Fill(100, 0f);
            for (int pass = 0; pass < 2048; pass++)   // 96 game hours, one model pass at a time as the system steps it
            {
                frame += 512u;
                TrailSnowRules.Step(m, SnowEnv(-4f, 700f, true, false, frame, dt), none, null);
                int l = TrailSnowRules.LookKey(m), d = TrailRibbonRules.DrawKey(m);
                if (l != look) lookChanges++;
                if (d != draw)
                {
                    drawChanges++;
                    if (pass >= 1536) deepDrawChanges++;
                }
                look = l;
                draw = d;
            }
            Console.WriteLine($"INFO  TB-R11 96 game hours (2,048 passes of 512 frames) of guns on a 1 km trail: the model's LookKey changed in {lookChanges} pass(es), the " +
                              $"ribbon's DrawKey in {drawChanges} (in the last 24 h {deepDrawChanges}); mean made depth {m.Made.Average():F2} m");
            Check(drawChanges * 2 <= lookChanges + 2 * TrailRibbonRules.LookWearSteps, "TB-R11a",
                $"the draw key moves at most half as often as the look key, plus one climb of the wear steps (r110: chop patches; {drawChanges} vs {lookChanges})");
            Check(deepDrawChanges == 0, "TB-R11b", "a deep, steady pack draws the same: no rebuilds once it stops building");
            int before = TrailRibbonRules.DrawKey(m);
            m.Flags[10] |= TrailSnowRules.SegIcy;
            Check(TrailRibbonRules.DrawKey(m) != before, "TB-R11c", "ice on one segment is a new look (a rebuild)");
            m.Flags[10] &= ~TrailSnowRules.SegIcy;
            m.Made[20] = 0.01f;
            m.Natural[20] = 0f;
            Check(TrailRibbonRules.DrawKey(m) != before, "TB-R11d", "a bare segment is a new look (a rebuild)");
            RibbonSegment[] table = TrailRibbonRules.SegmentTable(m);
            bool sameSeg = table != null && table.Length == m.Count;
            for (float at = -5f; sameSeg && at < 1010f; at += 3.7f)
            {
                RibbonSegment x = TrailRibbonRules.SegmentAt(m, at), y = TrailRibbonRules.SegmentAt(table, m.StepM, at);
                sameSeg = x.DepthM == y.DepthM && x.Icy == y.Icy && x.Groomed == y.Groomed;
            }
            Check(sameSeg && TrailRibbonRules.SegmentAt(null, 10f, 5f).DepthM == 1f, "TB-R11e",
                  "the segment table (the off-thread layout's copy) reads as the model does");
        }

        // TB-E1
        private static void PropSpacing()
        {
            Check(TrailPropRules.SpacingFor(50, 100) == 50 && TrailPropRules.SpacingFor(50, 200) == 25 && TrailPropRules.SpacingFor(50, 25) == 200 &&
                  TrailPropRules.SpacingFor(90, 25) == 360 && TrailPropRules.SpacingFor(0, 100) == 0 && TrailPropRules.SpacingFor(50, 0) == 0 &&
                  TrailPropRules.SpacingFor(5, 200) == TrailPropRules.MinSpacingM && TrailPropRules.SpacingFor(200, 25) == TrailPropRules.MaxSpacingM,
                "TB-E1", "the A29 density scales the kind spacing (100 % = 50 m guns, 200 % halves it), clamped 10-400 m");
        }

        private static List<PlacedProp> PropsOf(TrailShape s, byte kind, int flags, int density = 100, Func<float2, bool> blocked = null, float3[] keep = null)
        {
            var into = new List<PlacedProp>();
            TrailPropRules.Plan(s, null, kind, flags, density, blocked, keep, into);
            return into;
        }

        // TB-E2
        private static void PropWalls()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 1000f), 30f);
            List<PlacedProp> guns = PropsOf(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking);
            bool left = guns.All(p => Near(p.X, -16.5f, 0.01f));
            bool inRange = guns.All(p => p.Z >= TrailPropRules.EndClearM - 1e-3f && p.Z <= 1000f - TrailPropRules.EndClearM + 1e-3f);
            Check(guns.Count == 20 && left && inRange, "TB-E2a",
                $"1 km x 30 m with snowmaking: 20 guns at 49 m on the left wall, 1.5 m outside, off the ends ({guns.Count}, left {left}, in range {inRange})");
            Check(guns.All(p => p.Class == RunPropDensityRules.ClassGun || p.Class == RunPropDensityRules.ClassHydrant) &&
                  guns.Select(p => p.Prop).Distinct().Count() > 1, "TB-E2b", "the gun walk stands guns and hydrants from the area table, mixed");
            List<PlacedProp> lit = PropsOf(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagLights);
            var masts = lit.Where(p => p.Class == RunPropDensityRules.ClassMast).ToList();
            var g2 = lit.Where(p => p.Class != RunPropDensityRules.ClassMast).ToList();
            // Masts every MastSpacingM (40 m) on alternating walls, starting right, each aimed into the trail
            var byZ = masts.OrderBy(p => p.Z).ToList();
            bool alternate = byZ.Count > 1 && Enumerable.Range(1, byZ.Count - 1).All(i => Math.Sign(byZ[i].X) != Math.Sign(byZ[i - 1].X));
            bool aimed = masts.All(p => Near(Math.Abs(p.X), 16.5f, 0.01f) && p.FwdX * p.X < 0f);
            Check(masts.Count >= 23 && masts.Count <= 25 && alternate && aimed && byZ[0].X > 0f, "TB-E2c",
                $"lights: {masts.Count} masts every {TrailPropRules.MastSpacingM} m on alternating walls (first right), aimed into the trail " +
                $"(alternate {alternate}, aimed {aimed})");
            float gunMast = g2.Min(gp => masts.Where(m => Math.Sign(m.X) == Math.Sign(gp.X)).Select(m => Math.Abs(m.Z - gp.Z)).DefaultIfEmpty(1e6f).Min());
            Check(g2.Count == guns.Count && gunMast >= TrailPropRules.MastClearM - 0.01f, "TB-E2d",
                $"the guns keep their count when lights are added ({g2.Count}); a gun on a mast's wall keeps {gunMast:F1} m off it (MastClearM {TrailPropRules.MastClearM})");
            TrailShape wide = TrailRules.Line(float2.zero, new float2(0f, 1000f), 60f);
            List<PlacedProp> w = PropsOf(wide, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking);
            int l = w.Count(p => p.X < 0f), r = w.Count(p => p.X > 0f);
            Check(l == 10 && r == 10, "TB-E2e", $"a 60 m trail alternates its guns over both walls ({l} left, {r} right)");
            List<PlacedProp> dense = PropsOf(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 200);
            Check(dense.Count == 39, "TB-E2f", $"200 % density: 39 guns at 25 m ({dense.Count})");
            Check(PropsOf(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking).Select(p => (p.Prop, p.X, p.Z)).SequenceEqual(guns.Select(p => (p.Prop, p.X, p.Z))),
                "TB-E2g", "the plan is deterministic (a re-plan keeps every standing prop)");
        }

        // TB-E3..P5
        private static void PropKinds()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 600f), 20f);
            Check(PropsOf(s, TrailRules.TrailNatural, TrailRules.FlagSnowmaking | TrailRules.FlagLights).Count == 0, "TB-E3",
                "a natural trail stands nothing (its features have no snowmaking and no lights)");
            Check(PropsOf(s, TrailRules.TrailGroomed, 0).Count == 0, "TB-E4", "a groomed trail without snowmaking or lights stands nothing");
            List<PlacedProp> track = PropsOf(s, TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking);
            Check(track.Count == 10, "TB-E5a", $"a cat track trail uses the cat track spacing (60 m: 10 guns on 580 m; {track.Count})");
            uint k1 = TrailPropRules.Key(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 100);
            Check(k1 != TrailPropRules.Key(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 150) &&
                  k1 != TrailPropRules.Key(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagLights, 100) &&
                  k1 == TrailPropRules.Key(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagOpen, 100),
                "TB-E5b", "the key moves with the density and the features, not with the open bit");
        }

        // TB-E6, P7
        private static void PropBlocked()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 1000f), 30f);
            List<PlacedProp> cut = PropsOf(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 100, p => p.y > 400f && p.y < 600f);
            Check(cut.Count > 0 && cut.All(p => p.Z <= 400f || p.Z >= 600f), "TB-E6", "no prop on another trail (a crossing blocks its slots)");
            List<PlacedProp> station = PropsOf(s, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 100, null, new[] { new float3(-16.5f, 475.5f, 16f) });
            Check(station.Count == 19 && station.All(p => math.distance(new float2(p.X, p.Z), new float2(-16.5f, 475.5f)) >= 16f), "TB-E7",
                $"no prop inside a lift station's keep-out circle ({station.Count})");
        }

        // TB-G
        private static void GroomerSpine()
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 500f), 20f);
            GroomerPath p = GroomerCenterline.FromSpine(s.Pos, s.Width, out GroomerPathFail fail);
            Check(p != null && fail == GroomerPathFail.None && Near(p.LengthM, 480f, 1f) && Near(p.StepM, GroomerCenterline.PathStepM, 0.05f) &&
                  Near(p.Points[0].y, 10f, 0.05f) && Near(p.Points[0].x, 0f, 1e-3f), "TB-G1",
                $"a 500 m x 20 m spine: a 480 m drive at 2 m, trimmed half a width at each end ({p?.LengthM:F1} m, step {p?.StepM:F2})");
            TrailShape shortS = TrailRules.Line(float2.zero, new float2(0f, 40f), 20f);
            Check(GroomerCenterline.FromSpine(shortS.Pos, shortS.Width, out fail) == null && fail == GroomerPathFail.TooShort, "TB-G2", "under 30 m of drive: no groomer");
            TrailShape bend = Bend();
            GroomerPath b = GroomerCenterline.FromSpine(bend.Pos, bend.Width, out fail);
            bool inside = b != null && b.Points.All(q => TrailRules.Hits(bend, q, 0f, out _));
            float maxOff = b == null ? -1f : b.Points.Max(q => TrailRules.DistanceToSpine(bend, q, out _, out _));
            Console.WriteLine($"INFO  TB-G3 bend: drive {b?.LengthM:F0} m, farthest {maxOff:F2} m off the spine");
            Check(inside && maxOff < 2f, "TB-G3", "on a bend the drive stays on the trail, within 2 m of the spine");
            Check(GroomerCenterline.FromSpine(null, null, out fail) == null && fail == GroomerPathFail.NoOutline &&
                  GroomerCenterline.FromSpine(new[] { float2.zero, new float2(float.NaN, 1f) }, null, out fail) == null && fail == GroomerPathFail.NotFinite,
                "TB-G4", "no spine or a NaN point: no path and a reason");
        }

        // TB-G5..G8
        private static void GroomerAvoidLines()
        {
            const float fgHalf = 2.7f;   // the fixed grip's envelope (gauge 1.8 + carrier half width 0.9)
            float keep = fgHalf + GroomerCenterline.GroomerHalfM + GroomerCenterline.LiftKeepM;
            TrailShape wide = TrailRules.Line(float2.zero, new float2(0f, 500f), 30f);
            GroomerPath p = GroomerCenterline.FromSpine(wide.Pos, wide.Width, out _);

            // G5: a line 2 m beside the spine, the whole length: every point at the keep distance, on the far side, on the trail
            var along = new[] { new GroomerCenterline.LiftPiece(new float2(2f, -20f), new float2(2f, 520f), fgHalf) };
            GroomerPath a = GroomerCenterline.AvoidLines(p, along, out int moved);
            float closest = a.Points.Min(q => math.abs(q.x - 2f));
            float widest = a.Points.Max(q => math.abs(q.x));
            Check(moved == p.Points.Length && closest >= keep - 1e-3f && a.Points.All(q => q.x < 0f) && widest <= 15f - GroomerCenterline.LiftEdgeKeepM + 1e-3f &&
                  a.Points.Length == p.Points.Length && Near(a.LengthM, p.LengthM, 0.5f), "TB-G5",
                $"a parallel line 2 m off: {moved} of {p.Points.Length} points moved, closest {closest:F2} m (keep {keep:F2}), widest {widest:F2} m off the spine");

            // G6: a crossing (square, and at 50 deg) and a line far off change nothing
            var cross = new[]
            {
                new GroomerCenterline.LiftPiece(new float2(-100f, 250f), new float2(100f, 250f), fgHalf),
                new GroomerCenterline.LiftPiece(new float2(-60f, 100f), new float2(60f, 100f + 120f * math.tan(math.radians(40f))), fgHalf),
                new GroomerCenterline.LiftPiece(new float2(40f, 0f), new float2(40f, 500f), fgHalf),
            };
            GroomerPath c = GroomerCenterline.AvoidLines(p, cross, out moved);
            Check(ReferenceEquals(c, p) && moved == 0 && ReferenceEquals(GroomerCenterline.AvoidLines(p, null, out _), p) &&
                  GroomerCenterline.AvoidLines(null, along, out _) == null, "TB-G6", "crossings, a far line, no lines or no path: the path as it was");

            // G7: a narrow trail (10 m) with the rope on its spine: the groomer goes as far as fits (half width - LiftEdgeKeepM), one side
            TrailShape narrow = TrailRules.Line(float2.zero, new float2(0f, 500f), 10f);
            GroomerPath np = GroomerCenterline.FromSpine(narrow.Pos, narrow.Width, out _);
            var center = new[] { new GroomerCenterline.LiftPiece(new float2(0f, -20f), new float2(0f, 520f), fgHalf) };
            GroomerPath n = GroomerCenterline.AvoidLines(np, center, out _);
            float cap = 5f - GroomerCenterline.LiftEdgeKeepM;
            bool oneSide = n.Points.All(q => q.x > 0f) || n.Points.All(q => q.x < 0f);
            float nMax = n.Points.Max(q => math.abs(q.x)), nMin = n.Points.Min(q => math.abs(q.x));
            Check(oneSide && nMax <= cap + 1e-3f && nMin >= cap - 1e-3f, "TB-G7",
                $"a 10 m trail with the rope on the spine: the drive {nMin:F2}..{nMax:F2} m off, capped at {cap:F2}, one side {oneSide}");

            // G8: a short line (z 200..300) on the spine of the wide trail: the drive eases aside before it, keeps the distance along it,
            // eases back after it, and turns gently (the heading never changes more than 6 deg per 2 m step)
            var shortLine = new[] { new GroomerCenterline.LiftPiece(new float2(0f, 200f), new float2(0f, 300f), fgHalf) };
            GroomerPath s = GroomerCenterline.AvoidLines(p, shortLine, out moved);
            bool kept = s.Points.Where(q => q.y >= 200f && q.y <= 300f).All(q => math.abs(q.x) >= keep - 1e-3f);
            bool home = s.Points.Where(q => q.y < 120f || q.y > 380f).All(q => math.abs(q.x) < 1e-3f);
            float turn = 0f;
            for (int i = 1; i + 1 < s.Points.Length; i++)
            {
                float2 d0 = math.normalize(s.Points[i] - s.Points[i - 1]), d1 = math.normalize(s.Points[i + 1] - s.Points[i]);
                turn = math.max(turn, math.degrees(math.acos(math.clamp(math.dot(d0, d1), -1f, 1f))));
            }
            Check(kept && home && turn <= 6f && moved > 0 && moved < p.Points.Length, "TB-G8",
                $"a 100 m line on the spine: kept {kept} along it, back on the spine away from it {home}, sharpest turn {turn:F1} deg per step, {moved} points moved");
        }

        // TB-S10
        private static void SnowDustingT154()
        {
            uint frame = 1;
            TrailSnowModel m = SnowLine(400f, 20f, TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 1000f, 100f);
            for (int i = 0; i < m.Count; i++)
                m.Made[i] = 0.20f;
            SnowRun(m, SnowDt, -6f, 500f, Fill(m.Count, 0.05f), ref frame);   // one pass: the guns fill a thin base fast at -10 C
            Console.WriteLine($"INFO  TB-S10 after one pass: gun {m.TrailGun}, making {m.Flags.Count(f => (f & TrailSnowRules.SegMaking) != 0)} of {m.Count}, made {m.Made.Min():F2}..{m.Made.Max():F2} m");
            Check(TrailSnowRules.AnyMaking(m) && m.Flags.All(f => (f & TrailSnowRules.SegMaking) != 0), "TB-S10a",
                "T154: 5 cm of fresh snow on a 20 cm base: every segment's guns keep running (the stop reads the segment's depth)");
            SnowRun(m, SnowDt, -6f, 500f, Fill(m.Count, RunSnowRules.GunStopDepthM + 0.1f), ref frame);
            Check(!TrailSnowRules.AnyMaking(m), "TB-S10b", "a natural base over the stop depth (2 m, T222) stops them at once");
        }

        // ---- helpers

        /// <summary>A 400 m trail, 35 m wide, that turns 90 degrees over its middle (radius 80 m).</summary>
        private static TrailShape Bend()
        {
            var pts = new List<float2>();
            for (float d = 0f; d < 150f; d += 2f) pts.Add(new float2(0f, d));
            float r = 80f;
            for (float a = 0f; a <= math.PI / 2f; a += 2f / r) pts.Add(new float2(r - r * math.cos(a), 150f + r * math.sin(a)));
            float2 end = pts[pts.Count - 1];
            for (float d = 2f; d <= 125f; d += 2f) pts.Add(end + new float2(d, 0f));
            var s = new TrailShape(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                s.Pos[i] = pts[i];
                s.Width[i] = 35f;
            }
            return s;
        }

        private static void Luma(byte[] px, out float mean, out float min)
        {
            double sum = 0;
            min = 1f;
            for (int i = 0; i < px.Length; i += 4)
            {
                float l = (0.2126f * px[i] + 0.7152f * px[i + 1] + 0.0722f * px[i + 2]) / 255f;
                sum += l;
                min = math.min(min, l);
            }
            mean = (float)(sum / (px.Length / 4));
        }

        private static bool NormalsValid(byte[] px)
        {
            for (int i = 0; i < px.Length; i += 4)
                if (px[i + 2] <= 128)
                    return false;
            return true;
        }

        /// <summary>A seam no larger than the texture's own largest neighbor step (a high-frequency texture: the chop's ski tracks).</summary>
        private static bool SeamlessRel(byte[] px, int n)
        {
            int inner = 0, edge = 0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int a = px[(y * n + x) * 4 + ch];
                        int r = px[(y * n + (x + 1) % n) * 4 + ch], u = px[(((y + 1) % n) * n + x) * 4 + ch];
                        int d = Math.Max(Math.Abs(a - r), Math.Abs(a - u));
                        if (x == n - 1 || y == n - 1) edge = Math.Max(edge, d);
                        else inner = Math.Max(inner, d);
                    }
            return edge <= inner + 4;
        }

        private static bool Seamless(byte[] px, int n)
        {
            int worst = 0;
            for (int y = 0; y < n; y++)
                for (int ch = 0; ch < 3; ch++)
                    worst = Math.Max(worst, Math.Abs(px[(y * n) * 4 + ch] - px[(y * n + n - 1) * 4 + ch]));
            for (int x = 0; x < n; x++)
                for (int ch = 0; ch < 3; ch++)
                    worst = Math.Max(worst, Math.Abs(px[x * 4 + ch] - px[((n - 1) * n + x) * 4 + ch]));
            return worst <= 40;
        }

        /// <summary>The mean change of the normal's red (across) channel between neighbors along a row.</summary>
        private static float GrooveContrast(byte[] px, int n)
        {
            double sum = 0;
            for (int y = 0; y < n; y++)
                for (int x = 1; x < n; x++)
                    sum += Math.Abs(px[(y * n + x) * 4] - px[(y * n + x - 1) * 4]);
            return (float)(sum / (n * (n - 1)));
        }

        /// <summary>The plan seen from above (r17: the clipped triangles, so the outline shows as laid): corduroy white, packed gray, icy
        /// blue-gray, debris tan, natural pale green-white, ground brown. <paramref name="from"/> / <paramref name="to"/>: a window (m), else the whole plan.</summary>
        private static void PlanPng(string path, RibbonPlan p, float pxPerM = 2f, float2? from = null, float2? to = null)
        {
            Bounds(p, from, to, out float2 lo, out float2 hi);
            const int pad = 4;
            int w = (int)math.ceil((hi.x - lo.x) * pxPerM) + 2 * pad, h = (int)math.ceil((hi.y - lo.y) * pxPerM) + 2 * pad;
            var img = new byte[w * h * 4];
            for (int i = 0; i < img.Length; i += 4)
            {
                img[i] = 92; img[i + 1] = 74; img[i + 2] = 58; img[i + 3] = 255;   // ground
            }
            byte[][] cols = { new byte[] { 236, 240, 246 }, new byte[] { 200, 204, 210 }, new byte[] { 120, 140, 170 }, new byte[] { 176, 164, 148 },
                              new byte[] { 222, 236, 216 } };   // natural pale green-white, so it reads apart from corduroy in the plan
            RasterTop(p, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
            {
                int o = (y * w + x) * 4;
                img[o] = cols[s][0]; img[o + 1] = cols[s][1]; img[o + 2] = cols[s][2];
            });
            PngTopDown(path, img, w, h);
        }

        /// <summary>The textures are bottom-up (Unity's SetPixelData order): flip to the PNG's top-down rows.</summary>
        private static void Png(string path, byte[] rgbaBottomUp, int w, int h)
        {
            var top = new byte[rgbaBottomUp.Length];
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(rgbaBottomUp, (h - 1 - y) * w * 4, top, y * w * 4, w * 4);
            PngTopDown(path, top, w, h);
        }

        private static void PngTopDown(string path, byte[] rgba, int w, int h)
        {
            var raw = new byte[h * (w * 4 + 1)];
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(rgba, y * w * 4, raw, y * (w * 4 + 1) + 1, w * 4);
            byte[] z;
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var d = new DeflateStream(ms, CompressionLevel.Optimal, true))
                    d.Write(raw, 0, raw.Length);
                uint a = 1, b = 0;
                foreach (byte x in raw)
                {
                    a = (a + x) % 65521;
                    b = (b + a) % 65521;
                }
                uint adler = (b << 16) | a;
                ms.WriteByte((byte)(adler >> 24)); ms.WriteByte((byte)(adler >> 16)); ms.WriteByte((byte)(adler >> 8)); ms.WriteByte((byte)adler);
                z = ms.ToArray();
            }
            using (var f = File.Create(path))
            {
                f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                var ihdr = new byte[13];
                Be(ihdr, 0, (uint)w); Be(ihdr, 4, (uint)h);
                ihdr[8] = 8; ihdr[9] = 6;
                Chunk(f, "IHDR", ihdr);
                Chunk(f, "IDAT", z);
                Chunk(f, "IEND", new byte[0]);
            }
        }

        private static void Be(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
        }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4];
            Be(len, 0, (uint)data.Length);
            s.Write(len, 0, 4);
            byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(t, 0, 4);
            s.Write(data, 0, data.Length);
            uint crc = 0xFFFFFFFFu;
            foreach (byte x in t.Concat(data))
            {
                crc ^= x;
                for (int k = 0; k < 8; k++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
            var c = new byte[4];
            Be(c, 0, ~crc);
            s.Write(c, 0, 4);
        }
    }
}
