// TB-RG: regrading a trail to an easier rating (TrailRegradeRules.cs).
//   RG1 which rating is offered; RG2 the line on made ground: planes, a step, a cliff, a hump, random ground; RG3 the ground across the
//   width: side slope, edges, earth; RG4 lots, other runs, lift ropes, water; RG5 zigzags; RG6 the eleven real trails (real-trails.txt),
//   each to every easier rating, rated again by the game's own rater on the rounded ground; RG7 the time; RG8 random winding
//   trails.
// TB_ONLY=RG runs these alone and prints the table of RG6.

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
        /// <summary>A heightmap of 3.5 m cells whose texel centers are the lattice points of real-trails.txt, in the game's height steps.</summary>
        private static GradeMap RegradeMap() => new GradeMap
        {
            Offset = new float2(-1.75f - 3.5f * 512f), Area = new float2(3.5f * 1024f), Res = new int2(1024), HeightScale = 4096f, HeightOffset = 0f,
        };

        /// <summary>The ground of the test as the map holds it: rounded to the height step at the cells, bilinear between them.</summary>
        private static Func<float2, float> OnMap(GradeMap map, Func<float2, float> h)
        {
            var cells = new Dictionary<int2, float>();
            float Cell(int i, int j)
            {
                var key = new int2(i, j);
                if (!cells.TryGetValue(key, out float v))
                    cells[key] = v = map.ToHeight(map.ToU16(h(map.TexelCenter(i, j))));
                return v;
            }
            return p =>
            {
                float2 t = map.ToTexel(p);
                int i = (int)math.floor(t.x + 1e-3f), j = (int)math.floor(t.y + 1e-3f);
                float fx = math.max(0f, t.x - i), fz = math.max(0f, t.y - j);
                if (fx < 2e-3f && fz < 2e-3f)
                    return Cell(i, j);
                return math.lerp(math.lerp(Cell(i, j), Cell(i + 1, j), fx), math.lerp(Cell(i, j + 1), Cell(i + 1, j + 1), fx), fz);
            };
        }

        private static RegradeResult Regrade(TrailShape shape, Func<float2, float> ground, SlopeBand target, GradeObstacles obs = null, Func<int, int, bool> wet = null,
                                             params float2[][] held) =>
            TrailRegrade.Solve(new RegradeInput
            {
                Map = RegradeMap(), Shape = shape, Ring = RunSourceRules.TrailRing(shape), Target = target, Height = w => ground(w.xz), Obstacles = obs ?? new GradeObstacles(),
                IsWet = wet, Held = held.ToList(), RateOrigin = new double2(-3.5 * 512.0), RateTexel = 3.5f,
            });

        /// <summary>The ground after the regrade, as the game reads it.</summary>
        private static Func<float2, float> After(RegradeResult r, Func<float2, float> ground)
        {
            var s = new GradeRaster.Sampler { Map = RegradeMap(), R = r.Raster, After = true, Outside = w => ground(w.xz) };
            return p => s.Sample(new float3(p.x, 0f, p.y));
        }

        private static TrailShape Straight(float2 a, float2 b, float width)
        {
            int n = math.max(2, (int)(math.distance(a, b) / 8f) + 1);
            var s = new TrailShape(n);
            for (int k = 0; k < n; k++)
            {
                s.Pos[k] = math.lerp(a, b, k / (float)(n - 1));
                s.Width[k] = width;
            }
            return s;
        }

        /// <summary>A profile from (distance, height) corners.</summary>
        private static Func<float, float> Corners(params (float D, float H)[] c) => x =>
        {
            for (int k = 1; k < c.Length; k++)
                if (x <= c[k].D)
                    return math.lerp(c[k - 1].H, c[k].H, math.saturate((x - c[k - 1].D) / (c[k].D - c[k - 1].D)));
            return c[c.Length - 1].H;
        };

        /// <summary>What every finished regrade keeps: the rating by both raters, both ends, the depth, no wall at the edges.</summary>
        private static void CheckRegrade(string where, TrailShape shape, Func<float2, float> ground, SlopeBand target, RegradeResult r)
        {
            Check(r.Ok, where, $"refused: {r.Refusal} {r.Guard} at ({r.At.x:F0}, {r.At.y:F0}), depth {r.DepthM:F1} m, S {r.S:P1}, P {r.P:P1}");
            if (!r.Ok)
                return;
            Func<float2, float> after = After(r, ground);
            TrailProfile p = TrailRules.Profile(shape, after);
            SlopeResult rated = RateTrail(shape, after);
            Check(p.Band <= target, where, $"the estimate reads {p.Band}, want {target} (S {p.DropGrade:P1}, P {p.MaxGrade:P1})");
            Check(rated.Band <= target && rated.Band > SlopeBand.Flat, where, $"the rating reads {rated.Band}, want {target}");
            float2 a = shape.Pos[0], b = shape.Pos[shape.Count - 1];
            Check(math.abs(after(a) - ground(a)) < 1e-3f && math.abs(after(b) - ground(b)) < 1e-3f, where, $"an end moved: {after(a) - ground(a):F2}, {after(b) - ground(b):F2} m");
            Check(r.DepthM <= TrailRegrade.MaxDepthM + 0.1f, where, $"{r.DepthM:F1} m deep");
            Check(Wall(r.Raster) <= 1.25f, where, $"a bank gets {Wall(r.Raster):F2} m per m steeper");
            float2 bank = EndBank(r.Raster, a, b);
            s_EndBank = math.max(s_EndBank, new float3(bank, EndRise(r, ground, after)));
            Check(bank.x <= 0.75f && bank.y <= 0.3f, where, $"within 20 m of an end the change grows by {bank.x:F2} m per m, from the end on by {bank.y:F2}");
        }

        private static float3 s_EndBank;          // the most of all cases: any two cells, from the end on, along the middle

        /// <summary>The steepest bank the work adds along the middle within 20 m of both ends. (A filled hole counts too.)</summary>
        private static float EndRise(RegradeResult r, Func<float2, float> ground, Func<float2, float> after)
        {
            float[] d = r.Spine.D;
            int n = d.Length;
            float worst = 0f;
            float M(int k) => after(r.Spine.At[k]) - ground(r.Spine.At[k]);
            for (int k = 0; k + 1 < n; k++)
                if (d[k + 1] - d[0] <= 20f || d[n - 1] - d[k] <= 20f)
                    worst = math.max(worst, math.abs(M(k + 1) - M(k)) / (d[k + 1] - d[k]));
            return worst;
        }

        /// <summary>The steepest bank the work adds within 20 m of both ends, m per m: how much more one cell moves than the next, and how
        /// much a cell moves for its distance from the end.</summary>
        private static float2 EndBank(GradeRaster r, float2 a, float2 b)
        {
            GradeMap map = RegradeMap();
            float worst = 0f, share = 0f;
            float M(int t) => r.After[t] - r.Before[t];
            for (int t = 0; t < r.Zone.Length; t++)
            {
                float2 c = map.TexelCenter(r.X0 + t % r.W, r.Z0 + t / r.W);
                float d = math.min(math.distance(a, c), math.distance(b, c));
                if (d > 20f)
                    continue;
                share = math.max(share, math.abs(M(t)) / math.max(1f, d));
                if (t % r.W + 1 < r.W)
                    worst = math.max(worst, math.abs(M(t) - M(t + 1)));
                if (t + r.W < r.Zone.Length)
                    worst = math.max(worst, math.abs(M(t) - M(t + r.W)));
            }
            return new float2(worst / 3.5f, share);
        }

        /// <summary>The most that the ground between two cells side by side gets steeper, m per m. (A cliff that is dug away gets no steeper.)</summary>
        private static float Wall(GradeRaster r)
        {
            float worst = 0f;
            float M(int t, int o) => math.abs(r.After[t] - r.After[o]) - math.abs(r.Before[t] - r.Before[o]);
            for (int j = 0; j < r.H; j++)
                for (int i = 0; i < r.W; i++)
                {
                    int t = j * r.W + i;
                    if (i + 1 < r.W)
                        worst = math.max(worst, M(t, t + 1));
                    if (j + 1 < r.H)
                        worst = math.max(worst, M(t, t + r.W));
                }
            return worst / 3.5f;
        }

        private static void RegradeTests()
        {
            bool alone = Environment.GetEnvironmentVariable("TB_ONLY") == "RG";
            GradeMap map = RegradeMap();
            const SlopeBand Flat = SlopeBand.Flat, Green = SlopeBand.Green, Blue = SlopeBand.Blue, Black = SlopeBand.Black, Double = SlopeBand.DoubleBlack;

            // RG1
            foreach (var (band, target, want) in new[]
                     {
                         (Flat, Flat, Flat), (Green, Flat, Flat), (Blue, Flat, Green), (Black, Flat, Blue), (Double, Flat, Black),
                         (Double, Green, Green), (Black, Blue, Blue), (Blue, Blue, Flat), (Green, Blue, Flat), (Black, Black, Flat), (Blue, Green, Green),
                     })
                Check(TrailRegrade.TargetOf(band, target) == want, "TB-RG1", $"{band} with the target {target}: {TrailRegrade.TargetOf(band, target)}, want {want}");
            Check(!RegradeLimit.Of(Flat, out _) && !RegradeLimit.Of(Double, out _), "TB-RG1", "Flat and DoubleBlack are no targets");
            foreach (SlopeBand t in new[] { Green, Blue, Black })
            {
                RegradeLimit.Of(t, out RegradeLimit lim);
                Check(RatingBandRules.BandOf(lim.S - 1e-4f, lim.P - 1e-4f) == t && RatingBandRules.BandOf(lim.S, 0.2f) > t && RatingBandRules.BandOf(0.1f, lim.P) > t, "TB-RG1", $"the limits of {t}");
            }

            // RG2: straight down +x over made ground, 30 m wide
            Func<float2, float> Along(Func<float, float> f, float side = 0f) => OnMap(map, p => f(p.x) + side * p.y);
            RegradeResult Down(string where, Func<float, float> f, float len, SlopeBand target, RegradeRefusal want, float side = 0f, float width = 30f)
            {
                TrailShape s = Straight(float2.zero, new float2(len, 0f), width);
                Func<float2, float> ground = Along(f, side);
                RegradeResult r = Regrade(s, ground, target);
                if (want == RegradeRefusal.None)
                    CheckRegrade(where, s, ground, target, r);
                else
                    Check(r.Refusal == want && (want != RegradeRefusal.TooDeep || r.DepthM > TrailRegrade.MaxDepthM), where, $"{r.Refusal} at {r.DepthM:F1} m, want {want}");
                if (alone)
                    Console.WriteLine($"  {where}: {r.Refusal} S {r.S:P1} P {r.P:P1} length {r.LengthM:F0} m depth {r.DepthM:F1} m earth {r.EarthM3:F0} m3 (cut {r.Raster?.CutM3:F0}, fill {r.Raster?.FillM3:F0}) {r.TotalMs:F1} ms");
                return r;
            }
            Down("TB-RG2 plane 30 % to green", x => 1000f - 0.30f * x, 400f, Green, RegradeRefusal.EndToEnd);
            Down("TB-RG2 plane 20 % is green", x => 1000f - 0.20f * x, 400f, Green, RegradeRefusal.NotHarder);
            // the mean close under 25 %, with one steeper roll: solved up to 24 %, then "too close", over the limit "end to end"
            Func<float, float> Close(float mean) => x => 1000f - mean * x + (x > 150f && x < 210f ? 1.8f * math.sin((x - 150f) * 6.2832f / 60f) : 0f);
            foreach (float mean in new[] { 0.232f, 0.236f, 0.240f })
                Check(Down($"TB-RG2 mean {mean:P1}", Close(mean), 400f, Green, RegradeRefusal.None).DepthM < 2.5f, "TB-RG2 a mean close to the limit", "too deep");
            Down("TB-RG2 mean 24.8 %", Close(0.248f), 400f, Green, RegradeRefusal.TooClose);
            Down("TB-RG2 mean 25.2 %", Close(0.252f), 400f, Green, RegradeRefusal.EndToEnd);
            Down("TB-RG2 a short plane, 18 m of drop", x => 1000f - 0.30f * x, 60f, Green, RegradeRefusal.EndToEnd);
            Func<float, float> pitch = Corners((0f, 1000f), (150f, 985f), (250f, 953f), (400f, 938f));                      // 100 m at 32 %
            RegradeResult even = Down("TB-RG2 a 32 % pitch to green", pitch, 400f, Green, RegradeRefusal.None);
            Func<float, float> pit50 = Corners((0f, 1000f), (200f, 960f), (260f, 930f), (500f, 890f));                       // 60 m at 50 %
            Down("TB-RG2 a 50 % pitch to blue", pit50, 500f, Blue, RegradeRefusal.None);
            Down("TB-RG2 a 50 % pitch to green", pit50, 500f, Green, RegradeRefusal.None);
            Down("TB-RG2 a step of 8 m", Corners((0f, 1000f), (200f, 970f), (205f, 962f), (400f, 935f)), 400f, Green, RegradeRefusal.None);
            Down("TB-RG2 a cliff of 40 m", Corners((0f, 1000f), (200f, 980f), (210f, 940f), (400f, 920f)), 400f, Blue, RegradeRefusal.TooDeep);
            Down("TB-RG2 a pitch at the very top", Corners((0f, 1000f), (200f, 934f), (600f, 900f)), 600f, Green, RegradeRefusal.TooDeep);
            Down("TB-RG2 a pitch at the very top that just fits", Corners((0f, 1000f), (200f, 940f), (600f, 900f)), 600f, Green, RegradeRefusal.None);
            // it starts at 50 % and its mean is close under 25 %: the fill grows gently from the end on, so there is no hump
            foreach (float m in new[] { 20f, 30f, 40f })
            {
                Func<float, float> fast = Corners((0f, 1000f), (m, 1000f - 0.5f * m), (300f, 1000f - 0.236f * 300f));
                RegradeResult r = Down($"TB-RG2 the first {m:F0} m at 50 %", fast, 300f, Green, RegradeRefusal.None);
                Func<float2, float> old = Along(fast), now = After(r, old);
                float at10 = now(new float2(10f, 0f)) - old(new float2(10f, 0f));
                Check(at10 > 0.5f && EndRise(r, old, now) <= 0.32f, "TB-RG2 a steep start", $"{m:F0} m at 50 %: the fill is {at10:F2} m at 10 m and grows by {EndRise(r, old, now):F2} m per m");
            }
            Down("TB-RG2 a hump", Corners((0f, 1000f), (150f, 980f), (190f, 962f), (230f, 978f), (400f, 940f)), 400f, Green, RegradeRefusal.None);
            // the ground outside the stretch and its run-in and run-out stays
            Check(even.Ok && math.abs(even.Y[10] - even.Ground[10]) < 0.01f && even.LengthM < 250f, "TB-RG2 the rest stays", $"{even.LengthM:F0} m change of 400");
            // uphill on the way: drawn the other way round it is the same work
            TrailShape there = Straight(float2.zero, new float2(400f, 0f), 30f), back = Straight(new float2(400f, 0f), float2.zero, 30f);
            Func<float2, float> pg = Along(pitch);
            float e1 = Regrade(there, pg, Green).EarthM3, e2 = Regrade(back, pg, Green).EarthM3;
            Check(math.abs(e1 - e2) < 0.03f * e1, "TB-RG2 drawn uphill", $"{e1:F0} and {e2:F0} m3");

            var rnd = new System.Random(410);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            int solved = 0, deep = 0, steep = 0, close = 0, hard = 0;
            for (int c = 0; c < 600; c++)
            {
                int n = 20 + rnd.Next(900);
                var d = new float[n];
                var g = new float[n];
                var waves = Enumerable.Range(0, 5).Select(_ => (A: R(0f, 7f), L: R(25f, 500f), F: R(0f, 6.3f))).ToArray();
                float trend = R(0.05f, 0.6f);
                for (int k = 0; k < n; k++)
                {
                    d[k] = 2f * k;
                    g[k] = 1000f - trend * d[k] + waves.Sum(w => w.A * math.sin(d[k] * 6.2832f / w.L + w.F)) + R(-0.05f, 0.05f);
                }
                var target = (SlopeBand)(1 + rnd.Next(3));
                RegradeLimit.Of(target, out RegradeLimit lim);
                RegradeLine line = RegradeLine.Solve(g, d, lim, 12f);
                if (line.Refusal != RegradeRefusal.None)
                {
                    deep += line.Refusal == RegradeRefusal.TooDeep ? 1 : 0;
                    steep += line.Refusal == RegradeRefusal.EndToEnd ? 1 : 0;
                    hard += line.Refusal == RegradeRefusal.StillHard ? 1 : 0;
                    close += line.Refusal == RegradeRefusal.TooClose ? 1 : 0;
                    // each reason is true: over the limit from end to end, or less than 8 % under it
                    float mean = math.abs(g[0] - g[n - 1]) / d[n - 1];
                    if (line.Refusal == RegradeRefusal.EndToEnd || line.Refusal == RegradeRefusal.TooClose)
                        Check(line.Refusal == RegradeRefusal.EndToEnd ? mean >= lim.S : mean < lim.S && mean > 0.92f * lim.S, "TB-RG2 random", $"case {c}: {line.Refusal} with a mean of {mean:P1}, limit {lim.S:P0}");
                    continue;
                }
                solved++;
                float s = RatingBandRules.DropGrade(line.Y, d, n, new int[n]), p = RatingBandRules.SteepestWindow(line.Y, d, n, RatingBandRules.PitchM, out _, out _);
                Check(s < lim.S && p < lim.P, "TB-RG2 random", $"case {c} to {target}: S {s:P1}, P {p:P1}");
                Check(line.Y[0] == g[0] && line.Y[n - 1] == g[n - 1], "TB-RG2 random", $"case {c}: an end moved");
            }
            Check(solved > 150 && hard == 0, "TB-RG2 random", $"{solved} solved, {deep} too deep, {steep} end to end, {close} too close, {hard} without an answer");
            if (alone)
                Console.WriteLine($"  random: {solved} solved, {deep} too deep, {steep} end to end, {close} too close, {hard} without an answer");

            // RG3: 40 m wide across a 40 % side slope
            RegradeResult wide = Down("TB-RG3 side slope 40 %, 40 m wide", pitch, 400f, Green, RegradeRefusal.None, 0.40f, 40f), flat = Down("TB-RG3 no side slope, 40 m wide", pitch, 400f, Green, RegradeRefusal.None, 0f, 40f);
            RegradeResult vast = Down("TB-RG3 a trail 200 m wide", pitch, 400f, Green, RegradeRefusal.None, 0f, 200f);
            Check(math.abs(After(vast, Along(pitch))(new float2(160f, 0f)) - Along(pitch)(new float2(160f, 0f))) > 2f && vast.EarthM3 < 2f * flat.EarthM3 &&
                  math.abs(After(vast, Along(pitch))(new float2(160f, 60f)) - Along(pitch)(new float2(160f, 60f))) < 0.01f, "TB-RG3 a trail 200 m wide", $"{vast.EarthM3:F0} m3, or the ground 60 m beside the middle moved");
            Check(wide.EarthM3 < 1.1f * flat.EarthM3, "TB-RG3 side slope", $"{wide.EarthM3:F0} m3 on the side slope, {flat.EarthM3:F0} without it");
            Func<float2, float> sideAfter = After(wide, Along(pitch, 0.40f));
            for (float x = 100f; x <= 300f; x += 10f)
                Check(math.abs((sideAfter(new float2(x, 18f)) - sideAfter(new float2(x, -18f))) / 36f - 0.40f) < 0.02f, "TB-RG3 side slope kept", $"at {x:F0} m");
            // rolls beside the middle are evened out: a step that runs over the trail at 45 degrees
            Func<float2, float> oblique = OnMap(map, p => 1000f - 0.1f * p.x - 8f * math.smoothstep(0f, 12f, p.x + p.y - 200f));
            TrailShape os = Straight(float2.zero, new float2(400f, 0f), 40f);
            RegradeResult ob = Regrade(os, oblique, Green);
            CheckRegrade("TB-RG3 an oblique step", os, oblique, Green, ob);

            // RG4: what stays
            TrailShape t4 = Straight(float2.zero, new float2(400f, 0f), 30f);
            Func<float2, float> g4 = Along(pitch);
            GradeObstacles With(Action<GradeObstacles> add)
            {
                var o = new GradeObstacles();
                add(o);
                return o;
            }
            GradeObstacles.Lot LotAt(float2 c, float half) => new GradeObstacles.Lot { Center = c, Right = new float2(1f, 0f), Forward = new float2(0f, 1f), Half = half };
            float2[] Box(float x0, float z0, float x1, float z1) => new[] { new float2(x0, z0), new float2(x1, z0), new float2(x1, z1), new float2(x0, z1) };
            GradeObstacles beside = With(o => o.Lots.Add(LotAt(new float2(170f, 36f), 16f)));
            RegradeResult lot = Regrade(t4, g4, Green, beside);
            CheckRegrade("TB-RG4 a lot beside", t4, g4, Green, lot);
            Func<float2, float> la = After(lot, g4);
            for (float x = 154f; x <= 186f; x += 2f)
                Check(math.abs(la(new float2(x, 20f)) - g4(new float2(x, 20f))) < 0.01f, "TB-RG4 a lot beside", $"the lot's edge moved at {x:F0} m");
            Check(Regrade(t4, g4, Green, With(o => o.Lots.Add(LotAt(new float2(170f, 0f), 12f)))).Refusal == RegradeRefusal.Lot, "TB-RG4 a lot on it", "want Lot");
            float2[] across = Box(150f, -100f, 180f, 100f);
            Check(Regrade(t4, g4, Green, null, null, across).Refusal == RegradeRefusal.Run, "TB-RG4 a road over the steep part", "want Run");
            // another trail over the steep part, 40 m beside the middle down the hill: its ground may move while its rating stays
            TrailShape cross = Straight(new float2(60f, -120f), new float2(340f, 120f), 20f);
            float2[] crossRing = RunSourceRules.TrailRing(cross);
            RegradeResult met = Regrade(t4, g4, Green, With(o =>
            {
                o.Runs.Add(crossRing);
                o.Spines[crossRing] = TrailRules.SpineOf(cross.Pos);
            }));
            SlopeBand crossNow = RateTrail(cross, g4).Band;
            Check(met.Ok ? RateTrail(cross, After(met, g4)).Band == crossNow : met.Refusal == RegradeRefusal.Run, "TB-RG4 a trail across", $"{met.Refusal}, it rated {crossNow}");
            if (alone)
                Console.WriteLine($"  a trail across ({crossNow}): {met.Refusal}, moved up to {(met.Ok ? cross.Pos.Max(q => math.abs(After(met, g4)(q) - g4(q))) : 0f):F1} m at its middle");
            float2[] top = Box(-60f, -40f, 40f, 40f);
            RegradeResult joined = Regrade(t4, g4, Green, null, null, top);
            CheckRegrade("TB-RG4 joined at the top", t4, g4, Green, joined);
            Func<float2, float> ja = After(joined, g4);
            Check(Enumerable.Range(0, 20).All(k => math.abs(ja(new float2(2f * k, 5f)) - g4(new float2(2f * k, 5f))) < 0.01f), "TB-RG4 joined at the top", "the other run's ground moved");
            // a bowl beside it: an outline without a center line. Its ground may move only while the bowl keeps its rating.
            foreach (float z0 in new[] { -20f, 5f, 14f })
            {
                float2[] bowl = Box(90f, z0, 330f, z0 + 120f);
                RegradeResult by = Regrade(t4, g4, Green, With(o => o.Runs.Add(bowl)));
                Check(by.Ok ? RateOutline(bowl, After(by, g4)) == RateOutline(bowl, g4) : by.Refusal == RegradeRefusal.Run, $"TB-RG4 a bowl at {z0:F0} m", $"{by.Refusal}");
                if (alone)
                    Console.WriteLine($"  a bowl at {z0:F0} m ({RateOutline(bowl, g4)}): {by.Refusal}, earth {by.EarthM3:F0} m3");
            }
            // built since the solve: at Build the strip is tested again, with what stood there at the solve and with something new on it
            RegradeResult plain = Regrade(t4, g4, Green);
            var lots = new List<GradeObstacles.Lot>();
            var ways = new List<float2[]> { Box(-60f, -40f, 40f, 40f), Box(150f, 80f, 180f, 200f) };
            Check(TrailRegrade.StillFree(map, plain.Raster, lots, ways, out _, out _), "TB-RG4 still free", "a way far from the change refuses");
            Check(TrailRegrade.StillFree(map, lot.Raster, beside.Lots, ways, out _, out _), "TB-RG4 still free", "the lot of the solve refuses its own result");
            Check(!TrailRegrade.StillFree(map, plain.Raster, beside.Lots, ways, out float2 hit, out bool byWay) && !byWay && math.abs(hit.x - 170f) < 50f, "TB-RG4 a new building", $"at ({hit.x:F0}, {hit.y:F0})");
            ways.Add(across);
            Check(!TrailRegrade.StillFree(map, plain.Raster, lots, ways, out hit, out byWay) && byWay && math.abs(hit.x - 165f) < 50f, "TB-RG4 a new road", $"at ({hit.x:F0}, {hit.y:F0})");
            // the preview paints each cell that moves once, in its color, and no other
            foreach (RegradeResult p in new[] { plain, lot, joined0(), wide })
            {
                List<TrailRegrade.Patch> patches = TrailRegrade.Patches(p.Raster, 0.1f);
                var painted = new int[p.Raster.Zone.Length];
                foreach (TrailRegrade.Patch q in patches)
                    for (int j = q.From.y; j <= q.To.y; j++)
                        for (int i = q.From.x; i <= q.To.x; i++)
                            painted[p.Raster.Index(i, j)] += q.Cut ? -1 : 10;
                Check(Enumerable.Range(0, painted.Length).All(t => painted[t] == (p.Raster.After[t] - p.Raster.Before[t] < -0.1f ? -1 : p.Raster.After[t] - p.Raster.Before[t] > 0.1f ? 10 : 0)),
                      "TB-RG4 the preview", "a cell is not painted as it moves");
                Check(patches.Count < 2 * p.Raster.H, "TB-RG4 the preview", $"{patches.Count} patches on {p.Raster.H} rows");
            }
            RegradeResult joined0() => Regrade(t4, g4, Green, null, null, Box(-60f, -40f, 40f, 40f));
            // heights that are no number: under the middle, beside it on the trail, beyond its edge
            foreach (float z in new[] { 0f, 10f, 17f })
            {
                RegradeResult nan = Regrade(t4, p => p.x > 180f && p.x < 190f && p.y >= z ? float.NaN : g4(p), Green);
                Check(nan.Refusal == RegradeRefusal.Guard && nan.Guard == GradeGuardKind.OffMap && !float.IsNaN(nan.EarthM3), $"TB-RG4 no height from {z:F0} m on", $"{nan.Refusal} {nan.Guard}, earth {nan.EarthM3}");
            }
            float3[] rope = { new float3(170f, 0f, -60f), new float3(170f, 0f, 60f) };
            GradeObstacles Rope(float over) => With(o => o.Lines.Add(new GradeObstacles.Line
            {
                A = new float2(170f, -60f), B = new float2(170f, 60f), Clearance = 5f, Caps = rope.Select(q => new float3(q.x, g4(q.xz) + over, q.z)).ToArray(),
            }));
            Check(Regrade(t4, g4, Green, Rope(30f)).Ok, "TB-RG4 a rope high up", "refused");
            RegradeResult wet = Regrade(t4, g4, Green, null, (i, j) => i == 512 + 45);
            Check(wet.Refusal == RegradeRefusal.Guard && wet.Guard == GradeGuardKind.Water, "TB-RG4 water", $"{wet.Refusal} {wet.Guard}");
            RegradeResult tower = Regrade(t4, g4, Green, With(o => o.Towers.Add(new GradeObstacles.Tower { At = new float2(185f, 8f), Radius = 5f })));
            Check(tower.Refusal == RegradeRefusal.Guard && tower.Guard == GradeGuardKind.LiftTower, "TB-RG4 a tower", $"{tower.Refusal} {tower.Guard}");

            // RG5: five legs, 57 degrees off the fall line; the face is 60 % with a steeper belt
            TrailShape zig = Zigzag(57.0, 24f);
            foreach (var (face, target) in new[] { (0.55f, Blue), (0.34f, Green) })
            {
                Func<float2, float> zg = OnMap(map, p => 1500f - face * p.x - 9f * math.smoothstep(120f, 150f, p.x));
                RegradeResult z = Regrade(zig, zg, target);
                if (alone)
                    Console.WriteLine($"  zigzag {face:P0} ({RateTrail(zig, zg).Band}) to {target}: {z.Refusal} depth {z.DepthM:F1} earth {z.EarthM3:F0} S {z.S:P1} P {z.P:P1} wall {(z.Raster == null ? 0f : Wall(z.Raster)):F2} {z.TotalMs:F1} ms");
                CheckRegrade($"TB-RG5 zigzag {face:P0}", zig, zg, target, z);
            }

            // RG6
            string path = Path.Combine(AppContext.BaseDirectory, "real-trails.txt");
            double slowest = 0;
            int offers = 0;
            foreach (RealTrail t in File.Exists(path) ? LoadRealTrails(path) : new List<RealTrail>())
            {
                // the file holds the cells under the trail: beyond them the ground goes on level
                Func<float2, float> real = OnMap(map, Spread(t));
                SlopeBand now = RateTrail(t.Shape, real).Band;
                for (int k = (int)now - 1; k >= 1; k--)
                {
                    var target = (SlopeBand)k;
                    RegradeResult r = Regrade(t.Shape, real, target);
                    slowest = Math.Max(slowest, r.TotalMs);
                    if (alone)
                        Console.WriteLine($"  {t.Name} {now} to {target}: {r.Refusal} {r.Guard} S {r.S:P1} P {r.P:P1}, {r.LengthM:F0} of {TrailRules.LengthM(t.Shape):F0} m, depth {r.DepthM:F1} m, earth {r.EarthM3:F0} m3, wall {(r.Raster == null ? 0f : Wall(r.Raster)):F2}, {r.TotalMs:F1} ms ({r.LineMs:F1} {r.GroundMs:F1} {r.RateMs:F1})");
                    if (r.Ok)
                    {
                        offers++;
                        CheckRegrade($"TB-RG6 {t.Name} to {target}", t.Shape, real, target, r);
                    }
                    else
                        Check(r.Refusal == RegradeRefusal.TooDeep || r.Refusal == RegradeRefusal.EndToEnd || r.Refusal == RegradeRefusal.TooClose, $"TB-RG6 {t.Name} to {target}", $"{r.Refusal} {r.Guard}, S {r.S:P1}, P {r.P:P1}");
                }
            }
            Check(offers >= 4, "TB-RG6", offers + " offers on the real trails");

            // RG7: 1.7 km, 40 m wide, a pitch every 300 m
            TrailShape big = Straight(float2.zero, new float2(1700f, 0f), 40f);
            Func<float2, float> bg = Along(x => 2000f - 0.18f * x - 8f * (float)Math.Floor(x / 300f) - 8f * math.smoothstep(0f, 40f, x % 300f));
            RegradeResult w1 = Regrade(big, bg, Green), w2 = Regrade(big, bg, Green);
            CheckRegrade("TB-RG7 a long trail", big, bg, Green, w2);
            double best = Math.Min(w1.TotalMs, w2.TotalMs);
            Check(best < 150.0, "TB-RG7 the time", $"{best:F0} ms for 1.7 km, at most 150");   // about 20 on a free machine
            if (alone)
                Console.WriteLine($"  long: {best:F1} ms ({w2.LineMs:F1} {w2.GroundMs:F1} {w2.RateMs:F1}), {w2.Raster?.Zone.Length} cells; slowest real trail {slowest:F1} ms");

            // the engine half, by its source: an old run's band is no reason against an offer and goes after the write, so the undo's snapshot has it
            string sys = CtSrc("TrailSystem.Regrade.cs"), bed = CtSrc("TrackBed.cs"), tool = CtSrc("TrailStrokeToolSystem.Regrade.cs"), core = CtSrc("TrailSystem.cs");
            int At(string src, string what, int from = 0) => src.IndexOf(what, Math.Max(0, from), StringComparison.Ordinal);
            int take = At(sys, "Take(e)"), write = At(sys, "WriteRegrade(", take), pin = At(sys, ".Unpinned()", write);
            Check(!sys.Contains("PinnedBand(") && take > 0 && write > take && pin > write && At(sys, "PushUndo(step)", pin) > pin, "TB-RG engine", "the pin: offered by the ground's rating, cleared after the snapshot and the write");
            Check(At(core, "op == Op.Regrade;", At(core, "static bool IsToolOp(")) > 0, "TB-RG engine", "a right click steps back over a regrade");
            int held = At(bed, "private List<float2[]> HeldGround("), way = At(bed, "private void WayOutline(");
            Check(At(bed, "trails.FeaturesOf(v.Run).Length > 0", held) > 0 && At(bed, "HasComponent<PathwayData>(prefab)", way) > 0, "TB-RG engine", "trails with park features and paths keep their ground");
            int plan = At(bed, "public Plan PlanOf("), again = At(bed, "TrailRegrade.StillFree(", plan);
            Check(again > plan && At(bed, "CheckGuards(map, r, now", plan) > again && At(bed, "plan.Pre = m_Writer.Read(", plan) > again, "TB-RG engine", "Build reads the obstacles again before it writes");
            // something new in the way at Build: no "Try again". The click drops the plan, so the next update solves again and the chip says why.
            int ask = At(tool, "RequestRegrade("), drop = At(tool, "private void DropRegrade()");
            Check(At(sys, "if (!blocked)", write) > 0 && At(CtSrc("TrailSystem.TrackEarth.cs"), "blocked = plan.Guard != GradeGuardKind.None;") > 0 &&
                  At(tool, "DropRegrade();", ask) - ask < 120 && At(tool, "m_RegradeVersion = -1;", drop) > drop, "TB-RG engine", "a new obstacle at Build closes the plan without a notice");
            Check(tool.Contains("if (task.IsFaulted)") && !tool.Contains(".GetResult()"), "TB-RG engine", "a failed solve refuses, the tool stays on");

            // RG8
            int wound = 0, tried = 0;
            for (int c = 0; c < 120; c++)
            {
                int n = 20 + rnd.Next(60);
                var s = new TrailShape(n);
                float dir = R(-0.8f, 0.8f), turn = 0f, w = R(12f, 45f), trend = R(0.12f, 0.55f), side = R(-0.3f, 0.3f);
                float2 at = new float2(-700f, 0f);
                for (int k = 0; k < n; k++)
                {
                    s.Pos[k] = at;
                    s.Width[k] = w;
                    turn = math.clamp(turn + R(-0.06f, 0.06f), -0.15f, 0.15f);
                    dir = math.clamp(dir + turn, -1.3f, 1.3f);
                    at += 8f * new float2(math.cos(dir), math.sin(dir));
                }
                var waves = Enumerable.Range(0, 5).Select(_ => (A: R(0f, 4f), L: R(40f, 400f), F: R(0f, 6.3f), T: R(0f, 6.3f))).ToArray();
                Func<float2, float> ground = OnMap(map, p => 1500f - trend * p.x + side * p.y +
                    waves.Sum(v => v.A * math.sin((p.x * math.cos(v.T) + p.y * math.sin(v.T)) * 6.2832f / v.L + v.F)));
                SlopeBand now = RateTrail(s, ground).Band;
                if (now <= Green)
                    continue;
                tried++;
                var target = (SlopeBand)((int)now - 1);
                RegradeResult r = Regrade(s, ground, target);
                if (r.Ok)
                {
                    wound++;
                    CheckRegrade($"TB-RG8 winding {c}", s, ground, target, r);
                }
            }
            Check(wound > 25, "TB-RG8", $"{wound} of {tried} winding trails got an easier rating");
            if (alone)
            {
                Console.WriteLine($"  winding: {wound} of {tried} solved");
                Console.WriteLine($"  the steepest added bank within 20 m of an end: {s_EndBank.x:F2}, from the end on {s_EndBank.y:F2}, along the middle {s_EndBank.z:F2}");
            }
        }

        /// <summary>The rating of an outline without a center line, as a bowl is rated.</summary>
        private static SlopeBand RateOutline(float2[] ring, Func<float2, float> ground)
        {
            float H(float3 w) => ground(w.xz);
            var nodes = ring.Select(p => new float3(p.x, ground(p), p.y)).ToArray();
            var probe = new GradeRaster.Sampler { Map = RegradeMap(), R = null, Outside = H };
            var rated = new SlopeResult();
            RateStatus st = SkiRunRater.Rate(nodes, nodes.Length, new double2(-3.5 * 512.0), ref probe, 3.5f, 0, new SlopeGrid(), null, rated, out int _, out float _, out float _);
            return st == RateStatus.Rated ? rated.Band : SlopeBand.Flat;
        }

        /// <summary>The heights of a real trail, and beyond its cells the height of the nearest one.</summary>
        private static Func<float2, float> Spread(RealTrail t)
        {
            var known = t.Cells.Keys.ToArray();
            var far = new Dictionary<(int, int), float>();
            return p =>
            {
                int i = (int)Math.Round(p.x / 3.5), j = (int)Math.Round(p.y / 3.5);
                if (t.Cells.TryGetValue((i, j), out float h) || far.TryGetValue((i, j), out h))
                    return h;
                long best = long.MaxValue;
                foreach ((int a, int b) in known)
                {
                    long d = (long)(a - i) * (a - i) + (long)(b - j) * (b - j);
                    if (d < best)
                    {
                        best = d;
                        h = t.Cells[(a, b)];
                    }
                }
                return far[(i, j)] = h;
            };
        }
    }
}
