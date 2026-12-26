// r21: the slide look (AvalancheLookRules.cs) and the mesh frame without Mesh.Recalculate* (TrailRibbonRules.Tangents).
//   TB-AL1  the zones: the start zone is 30 m + 10 % of the saved span (the hazard rules' steepest window plus the owner's pick), the
//           crown never above the trail's top end; the deposit's head; the key moves with the stage, the kind and the dirt accent
//   TB-AL2  the vertex cap and the LODs: no pile over ReliefVertexCap, LOD 1 a fraction of LOD 0, every LOD 1 block is a LOD 0 block
//   TB-AL3  the blocks: rounded lumps of 5-7 sides (16, 19 or 22 vertices), most of them small, none taller than BlockMaxHeightM over
//           its base, inside the trail's walls; a block stands on the ground's plane at its center (one anchor per block: no shear on
//           rough ground)
//   TB-AL4  motion, cleanup, LOD pick, the dirt rule, the controlled release's size (pure rules)
//   TB-AL5  tangents and bounds on a draped ribbon and a draped pile: unit, square to the normal, along +u, the bounds hold every
//           vertex; the cost on the cold Corwen case (a 1,222 m trail, 613 x 36 grid): the host's managed loop, the game runs it in
//           Burst on a worker behind the drape
//   TB-AL6  the textures: a light dirt accent, the maps wrap, the bed (ScourLinear) darker than the snow and never warmer

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void AvaLookTests()
        {
            AvaZones();
            AvaPiles();
            AvaSolid();
            AvaRules();
            AvaFrames();
            AvaTextureTests();
        }

        private static void AvaZones()
        {
            SlideLook a = SlideLook.Of(100f, 300f), b = SlideLook.Of(60f, 90f), top = SlideLook.Of(10f, 60f), none = SlideLook.Of(80f, 80f);
            Check(AvalancheLookRules.StartZoneM == TrailRules.GradeWindowM, "TB-AL1", "the start zone's base is the hazard rules' steepest window (TrailRules.GradeWindowM)");
            Check(Near(a.CrownM, 100f - (30f + 20f), 1e-3f) && Near(b.CrownM, 60f - 33f, 1e-3f), "TB-AL1",
                $"the start zone is 30 m + 10 % of the span above it (span 200 m: crown {a.CrownM:F1}, want 50; span 30 m: crown {b.CrownM:F1}, want 27)");
            Check(Near(top.CrownM, AvalancheLookRules.CrownMinM, 1e-3f) && !none.Any && none.Key() == 0, "TB-AL1",
                $"the crown never lies above CrownMinM from the trail's top (crown {top.CrownM:F1}); no span is no slide (key 0)");
            Check(a.HeadM > a.FromM && a.HeadM < a.ToM && Near(a.ToM - a.HeadM, 0.45f * 200f, 1e-3f), "TB-AL1", $"the deposit is 45 % of a 200 m span ({a.ToM - a.HeadM:F1} m)");
            SlideLook stage = a, dirt = a, small = SlideLook.Of(100f, 300f, AvalancheLookRules.SlideControlled);
            stage.ShownToM = a.FromM;
            dirt.Dirty = true;
            var keys = new HashSet<int> { a.Key(), stage.Key(), dirt.Key(), small.Key() };
            Check(keys.Count == 4 && !keys.Contains(0) && a.Key() == SlideLook.Of(100f, 300f).Key(), "TB-AL1", "the key moves with the stage shown, the kind and the dirt accent, and is stable");
        }

        private static IEnumerable<(float2 anchor, int count, float foot, float top, float size)> AvaBlocks(ReliefPlan p)
        {
            int i = 0;
            while (i < p.Vertices)
            {
                if (p.Anchor[i].Equals(p.Xz[i]))
                {
                    i++;   // the base grid (or a block's center vertex, counted with its block below)
                    continue;
                }
                float2 a = p.Anchor[i];
                int from = i;
                float lo = float.MaxValue, hi = float.MinValue, far = 0f;
                while (i < p.Vertices && p.Anchor[i].Equals(a))
                {
                    lo = math.min(lo, p.Lift[i]);
                    hi = math.max(hi, p.Lift[i]);
                    far = math.max(far, math.distance(p.Xz[i], a));
                    i++;
                }
                yield return (a, i - from, lo, hi, 2f * far);
            }
        }

        private static void AvaPiles()
        {
            var cases = new[]
            {
                ("150 m x 30 m, span 60-90 m", TrailRules.Line(float2.zero, new float2(0f, 150f), 30f), SlideLook.Of(60f, 90f), 5u),
                ("420 m x 46 m, span 70-300 m", TrailRules.Line(float2.zero, new float2(0f, 420f), 46f), SlideLook.Of(70f, 300f), 21u),
                ("500 m x 90 m, span 60-470 m", TrailRules.Line(float2.zero, new float2(0f, 500f), 90f), SlideLook.Of(60f, 470f), 8u),
                ("150 m x 30 m, a controlled release 60-78 m", TrailRules.Line(float2.zero, new float2(0f, 150f), 30f), SlideLook.Of(60f, 78f, AvalancheLookRules.SlideControlled), 5u),
            };
            foreach ((string name, TrailShape s, SlideLook k, uint seed) in cases)
            {
                float half = 0.5f * s.Width[0];
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ReliefPlan curb = AvalancheLookRules.Curb(s, k, seed), p0 = AvalancheLookRules.Pile(s, k, seed, 0), p1 = AvalancheLookRules.Pile(s, k, seed, 1);
                double ms = sw.Elapsed.TotalMilliseconds;
                var b0 = AvaBlocks(p0).ToList();
                var b1 = AvaBlocks(p1).ToList();
                var at0 = new HashSet<float2>(b0.Select(b => b.anchor));
                float bs = AvalancheLookRules.BlockScale(AvalancheLookRules.PileTop(k));   // a deeper pile has larger blocks
                int small = b0.Count(b => b.size < bs), sides = b0.Count(b => b.count == 16 || b.count == 19 || b.count == 22);
                float tallest = b0.Count > 0 ? b0.Max(b => b.top - b.foot) : 0f, widest = b0.Count > 0 ? b0.Max(b => b.size) : 0f;
                int outside = 0;
                for (int i = 0; i < p0.Vertices; i++)
                    if (math.abs(p0.Xz[i].x) > half + 1e-3f || p0.Xz[i].y < -1e-3f || p0.Xz[i].y > s.Pos[s.Count - 1].y + 1e-3f)
                        outside++;
                for (int i = 0; i < curb.Vertices; i++)
                    if (math.abs(curb.Xz[i].x) > half + 1e-3f)
                        outside++;
                Console.WriteLine($"INFO  TB-AL {name}: curb {curb.Vertices} vertices; pile LOD 0 {p0.Vertices} vertices / {p0.Triangles} triangles, {b0.Count} blocks " +
                                  $"({small} under {bs:F2} m, widest {widest:F2} m, tallest {tallest:F2} m), LOD 1 {p1.Vertices} / {p1.Triangles}, {b1.Count} blocks; layout {ms:F1} ms");
                Check(p0.Vertices > 0 && p0.Vertices <= AvalancheLookRules.ReliefVertexCap && p1.Vertices <= AvalancheLookRules.ReliefVertexCap && p0.Vertices < 65000 &&
                      curb.Vertices > 0 && curb.Vertices <= AvalancheLookRules.ReliefVertexCap / 4, "TB-AL2",
                    $"{name}: no relief over the cap of {AvalancheLookRules.ReliefVertexCap} vertices a slide (pile {p0.Vertices}, LOD 1 {p1.Vertices}, curb {curb.Vertices})");
                Check(p1.Vertices * 3 <= p0.Vertices && b1.Count < b0.Count && b1.All(b => at0.Contains(b.anchor)), "TB-AL2",
                    $"{name}: LOD 1 is at most a third of LOD 0 ({p1.Vertices} of {p0.Vertices} vertices) and each of its {b1.Count} blocks is a LOD 0 block");
                Check(b0.Count > 20 && sides == b0.Count && small * 10 >= b0.Count * 7 && widest <= AvalancheLookRules.BlockMaxM * 1.3f * bs + 0.01f, "TB-AL3",
                    $"{name}: {b0.Count} blocks, each a lump of 5-7 sides ({sides} with 16, 19 or 22 vertices), most of them small ({small} under {bs:F2} m, want 70 %), " +
                    $"none wider than {AvalancheLookRules.BlockMaxM * 1.3f * bs:F2} m ({widest:F2})");
                Check(tallest <= AvalancheLookRules.BlockMaxHeightM * 1.35f + AvalancheLookRules.BlockSinkM + 0.01f && outside == 0, "TB-AL3",
                    $"{name}: no block stands over {AvalancheLookRules.BlockMaxHeightM * 1.35f:F2} m (its tilted top's high corner) above its base (tallest with its sunk foot {tallest:F2} m); " +
                    $"{outside} relief vertices outside the trail's walls");
                ReliefPlan again = AvalancheLookRules.Pile(s, k, seed, 0);
                Check(again.Xz.AsSpan().SequenceEqual(p0.Xz) && again.Lift.AsSpan().SequenceEqual(p0.Lift), "TB-AL2", $"{name}: a rebuild lays the same pile (stable for a seed)");
            }
            // the block plane: draped on a rough mountainside, every vertex of a block lies on ONE plane through its center's ground (its own
            // lift on top); the old per-vertex drape followed every bump under each corner
            HostTerrain ter = HostTerrain.Rough(256, new float2(0.05f, -0.32f), 1.6f, 5u);
            TrailShape down = TrailRules.Line(new float2(400f, 820f), new float2(430f, 420f), 40f);
            ReliefPlan pr = AvalancheLookRules.Pile(down, SlideLook.Of(70f, 300f), 4u, 0);
            float worstPlane = 0f, worstOld = 0f;
            int blockVerts = 0;
            for (int i = 0; i < pr.Vertices; i++)
            {
                if (pr.Anchor[i].Equals(pr.Xz[i]))
                    continue;
                blockVerts++;
                float ha = ter.Sample(pr.Anchor[i], out float3 hn);
                float3 wn = TrailRibbonRules.WorldNormal(hn, ter.Scale);
                float y = AvalancheLookRules.DrapedHeight(ha, wn, pr.Xz[i] - pr.Anchor[i], pr.Lift[i]);
                float2 off = pr.Xz[i] - pr.Anchor[i];
                float plane = ha - (wn.x * off.x + wn.z * off.y) / wn.y + pr.Lift[i];
                worstPlane = math.max(worstPlane, math.abs(y - plane));
                worstOld = math.max(worstOld, math.abs(ter.Sample(pr.Xz[i]) + pr.Lift[i] - plane));
            }
            Console.WriteLine($"INFO  TB-AL a pile on a rough 32 % mountainside: {blockVerts} block vertices, at most {worstPlane * 1000f:F2} mm off their block's ground plane " +
                              $"(the per-vertex drape: up to {worstOld:F2} m off it, the shear)");
            Check(blockVerts > 1000 && worstPlane < 1e-3f && worstOld > 0.05f, "TB-AL3",
                $"a block takes the ground's plane at its center ({worstPlane * 1000f:F2} mm off at most; a per-vertex drape sheared blocks by up to {worstOld:F2} m here)");
            Check(Near(AvalancheLookRules.DrapedHeight(100f, new float3(0f, 1f, 0f), new float2(3f, 4f), 0.5f), 100.5f, 1e-5f) &&
                  Near(AvalancheLookRules.DrapedHeight(100f, math.normalize(new float3(-1f, 1f, 0f)), new float2(2f, 0f), 0f), 102f, 1e-4f), "TB-AL3",
                "DrapedHeight: flat ground adds the lift only; a 45 degree slope rising along +x lifts a vertex 2 m out by 2 m");
        }

        private static void AvaRules()
        {
            AvalancheLookRules.Motion(0f, 8f, 100f, out float s0, out float p0, out bool m0);
            AvalancheLookRules.Motion(4f, 8f, 100f, out float s1, out float p1, out bool m1);
            AvalancheLookRules.Motion(11f, 8f, 100f, out float s2, out float p2, out bool m2);
            AvalancheLookRules.Motion(8f + AvalancheLookRules.PileRiseS, 8f, 100f, out float s3, out float p3, out bool m3);
            Check(s0 == 100f && p0 == 0f && m0 && s1 >= AvalancheLookRules.ShownAll && p1 == 0f && m1, "TB-AL4",
                "motion: the start zone alone first (the crown breaks first), the whole bed from half the front's run, no pile yet");
            Check(s2 >= AvalancheLookRules.ShownAll && Near(p2, 0.5f, 1e-4f) && m2 && Near(p3, 1f, 1e-5f) && !m3 && s3 >= AvalancheLookRules.ShownAll, "TB-AL4",
                $"motion: the pile rises over {AvalancheLookRules.PileRiseS} s after the front reached the toe ({p2:F2} at half), then the slide rests");
            Check(AvalancheLookRules.SinkHours(AvalancheLookRules.SlideNatural, true) == 6f && AvalancheLookRules.SinkHours(AvalancheLookRules.SlideNatural, false) == 12f &&
                  AvalancheLookRules.SinkHours(AvalancheLookRules.SlideControlled, false) == 1f, "TB-AL4", "cleanup: the pile sinks over the last 6 h (patrol), 12 h (none), 1 h (a controlled release)");
            Check(AvalancheLookRules.Sink(12f, 6f) == 1f && Near(AvalancheLookRules.Sink(3f, 6f), 0.5f, 1e-5f) && AvalancheLookRules.Sink(0f, 6f) == 0f &&
                  AvalancheLookRules.Sink(-1f, 6f) == 0f, "TB-AL4", "cleanup: the share falls from 1 to 0 over the sink hours");
            Check(AvalancheLookRules.PileOffset(1f, 2f) == 0f && Near(AvalancheLookRules.PileOffset(0f, 2f), -(2f + AvalancheLookRules.PileTravelM), 1e-5f) &&
                  AvalancheLookRules.PileOffset(0.5f, 2f) < 0f && AvalancheLookRules.PileOffset(0.5f, 2f) > AvalancheLookRules.PileOffset(0.25f, 2f), "TB-AL4",
                "the pile's offset: 0 at full share, its whole height plus the travel under the ground at 0, monotonic between");
            Check(AvalancheLookRules.Lod(0, 100f) == 0 && AvalancheLookRules.Lod(0, 150f) == 0 && AvalancheLookRules.Lod(0, 170f) == 1 && AvalancheLookRules.Lod(1, 150f) == 1 &&
                  AvalancheLookRules.Lod(1, 130f) == 0, "TB-AL4", "the pile's LOD: 1 from 165 m, back to 0 under 135 m (150 m with hysteresis)");
            Check(!AvalancheLookRules.Dirty(1f, 1f) && !AvalancheLookRules.Dirty(float.MaxValue, 1f) && AvalancheLookRules.Dirty(0.1f, 1f) && AvalancheLookRules.Dirty(1f, 0.8f), "TB-AL4",
                "the dirt accent only where it fits: thin snow on the slide, or trees in the start zone; never on deep snow in the open");
            SlideLook c = SlideLook.Of(60f, 60f + AvalancheLookRules.ControlRun(0.4), AvalancheLookRules.SlideControlled), n = SlideLook.Of(60f, 300f);
            Check(AvalancheLookRules.ControlRun(0.0) == 110f && AvalancheLookRules.ControlRun(1.0) == 200f && AvalancheLookRules.ControlRun(7.0) == 200f &&
                  Near(AvalancheLookRules.RimHeight(c.CrownM, c), AvalancheLookRules.RimControlledM, 1e-5f), "TB-AL4",
                "a controlled release runs 110-200 m past the start zone by the danger (r234: 150 m crown to toe at least), with a 0.35 m crown");
            float rim = AvalancheLookRules.RimHeight(n.CrownM, n), rimSmall = AvalancheLookRules.RimHeight(SlideLook.Of(60f, 80f).CrownM, SlideLook.Of(60f, 80f));
            Check(rim <= AvalancheLookRules.RimMaxM + 1e-5f && rim > rimSmall && rimSmall >= AvalancheLookRules.RimMinM - 1e-5f, "TB-AL4",
                $"the crown step stays 0.5-1.0 m by the slide's size (owner pick: small {rimSmall:F2} m, large {rim:F2} m)");
        }

        private static void AvaFrames()
        {
            // FIRST in this process (its first Tangents call is the cold number): the cost on the cold Corwen case (test slot 14: the 1,222 m trail, 613 x 36 grid, 48,822 triangles; Mesh.RecalculateBounds +
            // RecalculateTangents took 5.2 ms of the main thread on the cold load, 3.7 ms warm). Here: the same math, managed, one thread;
            // the first call of this process is the "cold" number (it holds the JIT too).
            var big = new HostTerrain(512);
            for (int z = 0; z < 512; z++)
                for (int x = 0; x < 512; x++)
                {
                    float wx = x * big.TexelM, wz = z * big.TexelM;
                    float h = 1500f + 0.03f * wx - 0.3f * wz + 1.6f * (6f * TrailRibbonRules.ValueNoise(wx / 70f, wz / 70f, 9u) + 2.2f * TrailRibbonRules.ValueNoise(wx / 23f, wz / 23f, 10u));
                    big.H[z * 512 + x] = (ushort)math.clamp(math.round(h * big.Scale.y), 0f, 65535f);
                }
            TrailShape corwen = TrailRules.Line(new float2(600f, 1500f), new float2(640f, 278.6f), 87.5f);
            RibbonPlan pc = TrailRibbonRules.Lay(corwen, _ => Seg(1f), null, 66661u);
            int[] all = AvaFlat(TrailRibbonRules.Triangles(pc, !TrailRibbonRules.UpWinding(pc.Xz[pc.Cols] - pc.Xz[0], pc.Xz[pc.Cols - 1] - pc.Xz[0])));
            AvaFrame($"the cold Corwen case ({pc.LengthM:F0} m, {pc.Rows} x {pc.Cols} grid)", pc.Xz, pc.Lift, pc.Uv, null, null, all, big, false, out double warmMs);
            double coldMs = s_AvaFirstMs;
            Check(pc.Rows >= 600 && pc.Cols >= 34 && pc.Cols <= 38 && all.Length / 3 >= 40000 && warmMs < AvaWarmBudgetMs * CiTimingSlack, "TB-AL5",
                $"the Corwen-size ribbon ({pc.Rows} x {pc.Cols}, {all.Length / 3} triangles): tangents + bounds in {warmMs:F2} ms warm, {coldMs:F2} ms cold (the first call, with the JIT) managed on one thread (want under {AvaWarmBudgetMs} warm, x {CiTimingSlack} CI slack; the game runs it " +
                "in Burst on a worker, so the main-thread stage no longer holds it at all)");
            // a ribbon with a slide, draped on a rough mountainside
            HostTerrain ter = HostTerrain.Rough(256, new float2(0.05f, -0.32f), 1.6f, 5u);
            TrailShape down = TrailRules.Line(new float2(400f, 820f), new float2(430f, 420f), 40f);
            SlideLook k = SlideLook.Of(70f, 300f);
            RibbonPlan p = TrailRibbonRules.Lay(down, _ => Seg(1f), null, 4u, k);
            AvaFrame("a 400 m ribbon with a slide", p.Xz, p.Lift, p.Uv, null, null, AvaFlat(TrailRibbonRules.Triangles(p, !TrailRibbonRules.UpWinding(p.Xz[p.Cols] - p.Xz[0], p.Xz[p.Cols - 1] - p.Xz[0]))), ter, true, out _);
            ReliefPlan pile = AvalancheLookRules.Pile(down, k, 4u, 0);
            AvaFrame("its pile", pile.Xz, pile.Lift, pile.Uv, pile.Anchor, pile.Rel, AvaFlat(pile.Tri), ter, true, out _);
            ReliefPlan curb = AvalancheLookRules.Curb(down, k, 4u);
            AvaFrame("its curb", curb.Xz, curb.Lift, curb.Uv, curb.Anchor, curb.Rel, AvaFlat(curb.Tri), ter, true, out _);
        }

        private static int[] AvaFlat(int[][] tri) => tri.SelectMany(t => t).ToArray();

        /// <summary>TB-AL5 warm budget on the dev host. 6 ms, not 5: with the tangent code unchanged the quiet dev box measured
        /// 4.76 ms once and 5.42-5.80 ms in four later runs (2026-12-08), so 5 sat inside the noise. Still a regression tripwire: the
        /// game runs this in Burst on a worker, not on the main thread.</summary>
        private const double AvaWarmBudgetMs = 6.0;

        private static bool s_AvaFrameCold = true;
        private static double s_AvaFirstMs;

        /// <summary>Drapes a mesh as the game's jobs do (the terrain at each vertex's anchor), runs TrailRibbonRules.Tangents and checks it.</summary>
        private static void AvaFrame(string name, float2[] xz, float[] lift, float2[] uv, float2[] anchor, float3[] rel, int[] tri, HostTerrain ter, bool check, out double warmMs)
        {
            int n = xz.Length;
            var pos = new float3[n];
            var nrm = new float3[n];
            for (int i = 0; i < n; i++)
            {
                float2 a = anchor != null ? anchor[i] : xz[i];
                float h = ter.Sample(a, out float3 hn);
                float3 wn = TrailRibbonRules.WorldNormal(hn, ter.Scale);
                pos[i] = new float3(xz[i].x, TrailRibbonRules.DrapedHeight(h, wn, xz[i] - a, lift[i]), xz[i].y);
                nrm[i] = rel != null ? TrailRibbonRules.DrapedNormal(wn, rel[i]) : wn;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            float4[] tan = TrailRibbonRules.Tangents(pos, nrm, uv, tri, n, out float3 min, out float3 max);
            double firstMs = sw.Elapsed.TotalMilliseconds;
            bool cold = s_AvaFrameCold;
            if (cold)
                s_AvaFirstMs = firstMs;
            s_AvaFrameCold = false;
            warmMs = double.MaxValue;
            for (int run = 0; run < 5; run++)
            {
                sw.Restart();
                TrailRibbonRules.Tangents(pos, nrm, uv, tri, n, out _, out _);
                warmMs = Math.Min(warmMs, sw.Elapsed.TotalMilliseconds);
            }
            int notUnit = 0, notSquare = 0, noHand = 0, outside = 0, againstU = 0, used = 0;
            var inTri = new bool[n];
            foreach (int i in tri)
                inTri[i] = true;
            for (int i = 0; i < n; i++)
            {
                float3 t = tan[i].xyz;
                if (math.abs(math.length(t) - 1f) > 1e-3f) notUnit++;
                if (math.abs(math.dot(t, nrm[i])) > 2e-3f) notSquare++;
                if (math.abs(math.abs(tan[i].w) - 1f) > 1e-6f) noHand++;
                if (math.any(pos[i] < min - 1e-4f) || math.any(pos[i] > max + 1e-4f)) outside++;
            }
            // along +u: over each triangle, stepping along the vertex tangent raises u
            for (int i = 0; i + 2 < tri.Length; i += 3)
            {
                int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                TrailRibbonRules.TriangleTangent(pos[a], pos[b], pos[c], uv[a], uv[b], uv[c], out float3 s, out _);
                if (math.lengthsq(s) < 1e-8f)
                    continue;
                used++;
                if (math.dot(math.normalize(s), math.normalize(tan[a].xyz + tan[b].xyz + tan[c].xyz)) < 0.2f)
                    againstU++;
            }
            Console.WriteLine($"INFO  TB-AL5 {name}: {n} vertices, {tri.Length / 3} triangles; tangents + bounds {(cold ? $"{firstMs:F2} ms on this process's first call (cold, with the JIT), " : "")}" +
                              $"{warmMs:F2} ms warm (managed, one thread); bounds {min} .. {max}");
            if (!check)
                return;
            Check(notUnit == 0 && notSquare == 0 && noHand == 0 && outside == 0 && n > 100, "TB-AL5",
                $"{name}: every tangent is unit ({notUnit} not), square to its normal ({notSquare} not), with a handedness of 1 or -1 ({noHand} not); the bounds hold every vertex ({outside} outside)");
            Check(used > 100 && againstU * 50 <= used, "TB-AL5", $"{name}: the tangents run along +u ({againstU} of {used} triangles disagree, want 2 % at most)");
        }

        private static void AvaTextureTests()
        {
            int n = AvalancheLookRules.BlockTextureSize;
            byte[] clean = AvalancheLookRules.BlockAlbedo(n, false), dirty = AvalancheLookRules.BlockAlbedo(n, true), nrm = AvalancheLookRules.BlockNormal(n);
            int changed = 0;
            double step = 0;
            float darkest = 1f;
            for (int i = 0; i < clean.Length; i += 4)
            {
                float a = (clean[i] + clean[i + 1] + clean[i + 2]) / 765f, b = (dirty[i] + dirty[i + 1] + dirty[i + 2]) / 765f;
                if (math.abs(a - b) > 0.01f)
                    changed++;
                step += a - b;
                darkest = math.min(darkest, b / math.max(a, 1e-3f));
            }
            float share = changed / (float)(n * n);
            Console.WriteLine($"INFO  TB-AL6 the dirt accent: {share:P1} of the pixels change, mean step {step / (n * n):F4}, the darkest pixel keeps {darkest:P0} of its clean value");
            Check(share > 0.02f && share < 0.35f && step / (n * n) < 0.02 && darkest > 0.7f, "TB-AL6",
                $"the dirt accent is light (owner pick): {share:P1} of the pixels (want 2-35 %), mean step {step / (n * n):F4} (want under 0.02), no pixel under 70 % of its clean value ({darkest:P0})");
            Check(clean.Length == n * n * 4 && NormalsValid(nrm) && WrapStep(clean, n) <= InteriorMaxStep(clean, n) && WrapStep(nrm, n) <= InteriorMaxStep(nrm, n), "TB-AL6",
                "the block maps are RGBA32 at 512 px, the normal map points out of the surface, both wrap without a seam");
            int s = 256;
            byte[] scour = AvalancheLookRules.ScourAlbedo(s), scourN = AvalancheLookRules.ScourNormal(s);
            Check(scour.Length == s * s * 4 && NormalsValid(scourN) && WrapStep(scour, s) <= InteriorMaxStep(scour, s), "TB-AL6", "the scour maps are RGBA32 at 256 px and wrap");
            float3 bed = TrailRibbonRules.MeanLinear(scour), snow = TrailRibbonRules.SnowLinear;
            float bedLum = 0.2126f * bed.x + 0.7152f * bed.y + 0.0722f * bed.z, snowLum = 0.2126f * snow.x + 0.7152f * snow.y + 0.0722f * snow.z;
            Console.WriteLine($"INFO  TB-AL6 the bed: mean {bed} (target {AvalancheLookRules.ScourLinear}), {bedLum / snowLum:P0} of the snow's luminance, blue / red {bed.z / bed.x:F3} (snow {snow.z / snow.x:F3})");
            Check(math.all(math.abs(bed - AvalancheLookRules.ScourLinear) < 0.01f) && bedLum < snowLum * 0.95f && bedLum > snowLum * 0.8f
                  && bed.z / bed.x >= snow.z / snow.x && bed.y / bed.x >= snow.y / snow.x, "TB-AL6",
                "the bed reads as hard snow: its mean is ScourLinear, 5-20 % darker than the snow, never warmer (blue / red and green / red at least the snow's)");
            // the light multiplies the pile and the bed alike, so their ratio per channel is the tint in sun and in shade
            foreach (bool dirt in new[] { false, true })
            {
                float3 pile = TrailRibbonRules.MeanLinear(dirt ? dirty : clean), r = pile / bed;
                float lum = (0.2126f * pile.x + 0.7152f * pile.y + 0.0722f * pile.z) / bedLum, green = 2f * r.y / (r.x + r.z);
                Console.WriteLine($"INFO  TB-AL6 the pile{(dirt ? " with dirt" : "")}: mean {pile}, against the bed {r}, luminance {lum:P1}, green against red and blue {green:F3}");
                Check(lum > 0.86f && lum < 0.96f && math.cmax(r) - math.cmin(r) < 0.05f && green > 0.99f && green < 1.01f, "TB-AL6",
                    $"the pile{(dirt ? " with dirt" : "")} is a little darker than the bed ({lum:P0}, want 86-96 %) and has no tint beside it (channels {math.cmax(r) - math.cmin(r):F3} apart, want under 0.05; green {green:F3}, want 0.99-1.01)");
            }
        }
    }
}
