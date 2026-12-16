// r19 (1.1, test slot 12, the three minor snow-edge findings): the ribbon's drape on the terrain, its round ends and the debris outline.
//   TB-R14a  the heightmap normal: TerrainUtils.SampleHeight's out normal (replica of 1.7.0f1 TerrainUtils.cs:139-157) tilts 56 times too
//            steep at the default height scale; WorldNormal gives the plane's own normal
//   TB-R14b  the cause, reproduced: draped as T3 did (lift along that normal) on a rough mountainside (Corwen's second difference), the
//            terrain shows through the ribbon, most where the lift is smallest (the edge: the V-notches); a slide's lumps turn triangles
//            over on a steep traverse (culled: the hole below the toe)
//   TB-R14c  the fix: vertical lift + the sag check (TrailRibbonRules.SagRaise): no triangle turns over, the terrain stays under the
//            ribbon at every probe of the dense check, the raise stays small (printed: host cost)
//   TB-R14d  the system: the height job lifts along y and shades with WorldNormal; every SampleHeight normal in the mod goes through
//            WorldNormal (the lesson as a source scan)
//   TB-R14e  the real Corwen terrain (only with TB_CORWEN_DIR = docs/research/1.1/panorama-corwen): printed before / after
//   TB-R15a..c  round ends: a half circle of the end's half width, inset EndInset at the tip to the wall's inset at the side, no point
//            past the end, the corners well inside (the old end was straight across with 3 m corners); a short wide trail; the turning
//   TB-R12h  the debris outline: no straight stretch along a wall (its sides stay 1.5-4.5 m inside), one closed debris loop with round
//            corners, the toe a round lobe; under a neighbor trail's ribbon the debris edge is its own blob, not the neighbor's wall
//   TB-TF5   the glade log counts the glades the trail crosses (TrailTreeRules.Crossed), not every glade in the city

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    /// <summary>A heightmap window with the game's TerrainHeightData scale (4096 texels over 14,336 m, 65,535 steps over the default
    /// 4,096 m height scale, TerrainSystem.cs:2422 / 2749-2750) and a replica of TerrainUtils.SampleHeight(ref data, pos, out normal).</summary>
    internal sealed class HostTerrain
    {
        public readonly int N;
        public readonly ushort[] H;
        public readonly float3 Scale = new float3(4096f / 14336f, 65535f / 4096f, 4096f / 14336f);
        public float3 Offset;   // world + Offset, times Scale = heightmap space

        public HostTerrain(int n)
        {
            N = n;
            H = new ushort[n * n];
        }

        public float TexelM => 1f / Scale.x;

        /// <summary>The replica: bilinear height and the vanilla normal (heightmap space, as the game returns it).</summary>
        public float Sample(float2 xz, out float3 normal)
        {
            float2 p = (xz + Offset.xz) * Scale.xz;
            int2 i0 = (int2)math.floor(p);
            int4 v = math.clamp(new int4(i0, i0 + 1), 0, N - 1);
            float h00 = H[v.y * N + v.x], h10 = H[v.y * N + v.z], h01 = H[v.w * N + v.x], h11 = H[v.w * N + v.z];
            float2 t = math.saturate(p - v.xy);
            float2 f3 = math.lerp(new float2(h00, h01), new float2(h10, h11), t.x);
            float2 f4 = new float2(h00, h01) - new float2(h10, h11);
            normal = math.normalizesafe(new float3(math.lerp(f4.x, f4.y, t.y), 1f, f3.x - f3.y));
            return math.lerp(f3.x, f3.y, t.y) / Scale.y - Offset.y;
        }

        public float Sample(float2 xz) => Sample(xz, out _);

        /// <summary>A mountainside: a tilted plane plus value noise in four octaves (70, 23, 9, 4.5 m), quantized to the game's height
        /// steps. <paramref name="rough"/> scales the noise.</summary>
        public static HostTerrain Rough(int n, float2 slope, float rough, uint seed)
        {
            var t = new HostTerrain(n);
            float texel = t.TexelM;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    float wx = x * texel, wz = z * texel;
                    float h = 1500f + slope.x * wx + slope.y * wz;
                    h += rough * (6f * TrailRibbonRules.ValueNoise(wx / 70f, wz / 70f, seed) + 2.2f * TrailRibbonRules.ValueNoise(wx / 23f, wz / 23f, seed ^ 0x11u) +
                                  0.9f * TrailRibbonRules.ValueNoise(wx / 9f, wz / 9f, seed ^ 0x22u) + 0.35f * TrailRibbonRules.ValueNoise(wx / 4.5f, wz / 4.5f, seed ^ 0x33u));
                    t.H[z * n + x] = (ushort)math.clamp(math.round(h * t.Scale.y), 0f, 65535f);
                }
            return t;
        }

        /// <summary>The p90 of |second difference| at 4 m along x and z (m): Corwen's is about 0.5 (docs panorama-corwen, 4 m grid).</summary>
        public float SecondDiffP90()
        {
            var v = new List<float>();
            for (float z = 8f; z < N * TexelM - 8f; z += 4f)
                for (float x = 8f; x < N * TexelM - 8f; x += 4f)
                {
                    float2 q = new float2(x, z);
                    float h = Sample(q);
                    v.Add(math.abs(Sample(q - new float2(4f, 0f)) - 2f * h + Sample(q + new float2(4f, 0f))));
                    v.Add(math.abs(Sample(q - new float2(0f, 4f)) - 2f * h + Sample(q + new float2(0f, 4f))));
                }
            v.Sort();
            return v[(int)(0.9f * (v.Count - 1))];
        }
    }

    /// <summary>The host terrain as the sag check reads it.</summary>
    internal struct HostHeight : TrailRibbonRules.ITerrainHeight
    {
        public HostTerrain T;

        public float Height(float2 xz) => T.Sample(xz);
    }

    internal static partial class Program
    {
        /// <summary>What one drape shows: top triangles, turned over in plan, the dense check's probe points and how many the terrain pokes
        /// through (of them where the lift is under 9 cm), the deepest, the raise.</summary>
        private struct DrapeResult
        {
            public int Tris, Flips, Samples, Poke, PokeEdge, Raised;
            public float Deepest, MostRaise, Ms;

            public double Share => Samples > 0 ? (double)Poke / Samples : 0.0;

            public override string ToString() =>
                $"{Tris} top, {Flips} turned over, terrain above the ribbon at {Poke} of {Samples} points ({Share:P2}; {PokeEdge} where the lift is " +
                $"under 9 cm), deepest {Deepest:F3} m, {Raised} vertices raised (most {MostRaise:F2} m, {Ms:F1} ms)";
        }

        private static void EdgeFixTests()
        {
            DrapeTests();
            RoundEndTests();
            DebrisOutlineTests();
            GladeCrossedTests();
        }

        // ---- TB-R14

        private static void DrapeTests()
        {
            // TB-R14a: a plane of whole height steps per texel (2 and 16 steps: slopes 3.6 % and 28.6 %)
            var plane = new HostTerrain(64);
            for (int z = 0; z < 64; z++)
                for (int x = 0; x < 64; x++)
                    plane.H[z * 64 + x] = (ushort)(24000 + 2 * x - 16 * z);
            plane.Sample(new float2(100f, 100f), out float3 hm);
            float sx = 2f / plane.Scale.y / plane.TexelM, sz = -16f / plane.Scale.y / plane.TexelM;
            float3 world = TrailRibbonRules.WorldNormal(hm, plane.Scale), want = math.normalize(new float3(-sx, 1f, -sz));
            float tilt = math.degrees(math.acos(math.saturate(hm.y)));
            Check(tilt > 80f && math.distance(world, want) < 1e-4f, "TB-R14a",
                $"SampleHeight's normal on a 29 % slope tilts {tilt:F1} deg (heightmap space); WorldNormal {world} = the plane's {want}");

            // TB-R14b / c: a rough mountainside about as rough as Corwen
            HostTerrain ter = HostTerrain.Rough(256, new float2(0.05f, -0.32f), 1.6f, 5u);
            float p90 = ter.SecondDiffP90();
            Console.WriteLine($"INFO  TB-R14 host mountainside: second difference at 4 m p90 {p90:F2} m (Corwen 4 m grid: 0.5)");
            TrailShape down = TrailRules.Line(new float2(400f, 820f), new float2(430f, 80f), 30f);
            RibbonPlan pd = TrailRibbonRules.Lay(down, _ => Seg(1f), null, 3u);
            DrapeResult oldDown = Drape(pd, ter, false), newDown = Drape(pd, ter, true);
            Console.WriteLine($"INFO  TB-R14 fall line, T3 drape: {oldDown}");
            Console.WriteLine($"INFO  TB-R14 fall line, r19 drape: {newDown}");
            Check(p90 >= 0.35f && p90 <= 0.7f && oldDown.Share >= 0.002 && oldDown.PokeEdge > 0, "TB-R14b",
                $"the T3 drape (lift along the heightmap normal) lets the terrain through at {oldDown.Share:P2} of the points, {oldDown.PokeEdge} at the edge");
            Check(newDown.Flips == 0 && Clear(newDown), "TB-R14c", $"the r19 drape: nothing turns over, the terrain stays under the ribbon ({newDown})");

            // a slide on a gentle rough slope (6 %): the lumps (0.2-1.2 m) lifted along a heightmap normal that swings with every bump move
            // vertices sideways, in different directions, and turn triangles over
            HostTerrain gentle = HostTerrain.Rough(256, new float2(0.018f, -0.06f), 1.6f, 2u);
            RibbonPlan ps = TrailRibbonRules.Lay(down, _ => Seg(1f), null, 2u, new float2(250f, 330f));
            DrapeResult oldSlide = Drape(ps, gentle, false), newSlide = Drape(ps, gentle, true);
            Console.WriteLine($"INFO  TB-R14 a slide on a gentle rough slope, T3 drape: {oldSlide}");
            Console.WriteLine($"INFO  TB-R14 a slide on a gentle rough slope, r19 drape: {newSlide}");
            // r21: the ribbon's slide surface is a flat bed now (the lumps are the pile's relief, draped by its own job with a vertical lift),
            // so the T3 drape has no lumps to turn over here; its reproduction on the plain ribbon (the first TB-R14b check) stays
            Check(newSlide.Flips == 0 && Clear(newSlide), "TB-R14c", $"the r19 drape of the same slide: no hole, nothing pokes through ({newSlide})");

            // the cost on a Corwen-sized trail (667 m x 41 columns, the slot 10 trail): the host's managed loop, the game runs it in Burst
            TrailShape big = TrailRules.Line(new float2(300f, 860f), new float2(330f, 200f), 100f);
            RibbonPlan pb = TrailRibbonRules.Lay(big, _ => Seg(1f), null, 6u);
            DrapeResult b = Drape(pb, ter, true);
            Console.WriteLine($"INFO  TB-R14 cost: {pb.Xz.Length} vertices, {b.Tris} top triangles, sag check {b.Ms:F1} ms (managed, one thread; " +
                              $"{b.Tris * 10} terrain samples)");
            Check(b.Flips == 0 && Clear(b) && b.MostRaise <= TrailRibbonRules.SagMaxM, "TB-R14c", $"a 667 m x 100 m trail: {b}");

            // TB-R14d: the system's height job and every heightmap normal in the mod
            string root = FindRepoRoot();
            string sys = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Systems", "TrailRibbonSystem.cs"));
            bool vertical = sys.Contains("Pos[i] = new float3(q.x, h + Lift[i], q.y);") && sys.Contains("TrailRibbonRules.WorldNormal(n, Height.scale)") &&
                            !sys.Contains("up * Lift[i]") && sys.Contains("RibbonSagJob") && sys.Contains("RibbonRaiseJob");
            Check(vertical, "TB-R14d", "TrailRibbonSystem lifts along y, shades with WorldNormal and runs the sag and raise jobs");
            var bad = new List<string>();
            foreach (string f in Directory.GetFiles(Path.Combine(root, "mod", "SkiResortMod"), "*.cs", SearchOption.AllDirectories))
            {
                string[] lines = File.ReadAllLines(f);
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Contains("SampleHeight(") && lines[i].Contains("out float3"))
                    {
                        bool ok = false;
                        for (int j = i; j < Math.Min(lines.Length, i + 7) && !ok; j++)
                            ok = lines[j].Contains("WorldNormal(");
                        if (!ok)
                            bad.Add($"{Path.GetFileName(f)}:{i + 1}");
                    }
            }
            Check(bad.Count == 0, "TB-R14d", $"every SampleHeight normal in the mod goes through TrailRibbonRules.WorldNormal within 6 lines (it is in heightmap space): " +
                                             $"{(bad.Count == 0 ? "none raw" : string.Join(", ", bad))}");

            // TB-R14e: the real Corwen terrain (optional: docs/ is not in the repo)
            string dir = Environment.GetEnvironmentVariable("TB_CORWEN_DIR");
            if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "heights-main-4m.u16")))
            {
                HostTerrain c = Corwen(Path.Combine(dir, "heights-main-4m.u16"), new float2(-2000f, -3000f), 256);
                var rng = new Unity.Mathematics.Random(9u);
                int oldPoke = 0, newPoke = 0, oldFlips = 0, newFlips = 0, samples = 0;
                float newDeep = 0f;
                for (int i = 0; i < 6; i++)
                {
                    float2 a = rng.NextFloat2(new float2(60f), new float2(840f)), e = rng.NextFloat2(new float2(60f), new float2(840f));
                    if (math.distance(a, e) < 300f)
                    {
                        i--;
                        continue;
                    }
                    RibbonPlan cp = TrailRibbonRules.Lay(TrailRules.Line(a, e, 20f + 20f * rng.NextFloat()), _ => Seg(1f), null, (uint)(20 + i), new float2(100f, 160f));
                    DrapeResult o = Drape(cp, c, false), n = Drape(cp, c, true);
                    oldPoke += o.Poke; newPoke += n.Poke; oldFlips += o.Flips; newFlips += n.Flips; samples += o.Samples;
                    newDeep = math.max(newDeep, n.Deepest);
                }
                Console.WriteLine($"INFO  TB-R14e Corwen (second difference p90 {c.SecondDiffP90():F2} m in this window), six trails with a slide: T3 drape " +
                                  $"{oldPoke} of {samples} points under the terrain, {oldFlips} turned over; r19 drape {newPoke}, {newFlips} turned over, deepest {newDeep:F3} m");
            }
            else
                Console.WriteLine("INFO  TB-R14e skipped (set TB_CORWEN_DIR to docs/research/1.1/panorama-corwen for the real Corwen terrain)");
        }

        /// <summary>The dense check between probes: at most one point in 100,000 and never deeper than the clearance plus 1 cm (the sag
        /// check clears SagClearanceM at its own probes; a bilinear texel can bulge a little between them).</summary>
        private static bool Clear(DrapeResult r) => r.Poke <= r.Samples / 100000 && r.Deepest <= TrailRibbonRules.SagClearanceM + 0.01f;

        /// <summary>The ribbon draped on <paramref name="ter"/>: <paramref name="r19"/> false = T3's height job (position = terrain + the
        /// normalized heightmap normal x lift), true = r19's (terrain + lift along y, then TrailRibbonRules.SagRaise). The dense check: 21
        /// points per top triangle (barycentric fifths); a triangle that turns over in plan is culled in game (a hole).</summary>
        private static DrapeResult Drape(RibbonPlan p, HostTerrain ter, bool r19)
        {
            int n = p.Xz.Length;
            var pos = new float3[n];
            for (int i = 0; i < n; i++)
            {
                float h = ter.Sample(p.Xz[i], out float3 nv);
                pos[i] = r19 ? new float3(p.Xz[i].x, h + p.Lift[i], p.Xz[i].y) : new float3(p.Xz[i].x, h, p.Xz[i].y) + math.normalizesafe(nv) * p.Lift[i];
            }
            var r = new DrapeResult();
            if (r19)
            {
                var y = new float[n];
                for (int i = 0; i < n; i++)
                    y[i] = pos[i].y;
                var hh = new HostHeight { T = ter };
                var sw = Stopwatch.StartNew();
                float[] raise = TrailRibbonRules.SagRaise(p, TrailRibbonRules.TopTriangles(p), y, ref hh);
                r.Ms = (float)sw.Elapsed.TotalMilliseconds;
                for (int i = 0; i < n; i++)
                {
                    pos[i].y += raise[i];
                    if (raise[i] > 0f)
                        r.Raised++;
                    r.MostRaise = math.max(r.MostRaise, raise[i]);
                }
            }
            foreach (int[] t in p.Tri)
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (!IsTop(p, t, i))
                        continue;
                    r.Tris++;
                    float3 a = pos[t[i]], e = pos[t[i + 1]], b = pos[t[i + 2]];
                    float plan0 = Cross2(p.Xz[t[i + 1]] - p.Xz[t[i]], p.Xz[t[i + 2]] - p.Xz[t[i]]);
                    float plan1 = Cross2(e.xz - a.xz, b.xz - a.xz);
                    if (math.abs(plan0) > 1e-4f && math.sign(plan0) != math.sign(plan1))
                        r.Flips++;
                    for (int u = 0; u <= 5; u++)
                        for (int v = 0; u + v <= 5; v++)
                        {
                            float wa = u / 5f, we = v / 5f, wb = 1f - wa - we;
                            float3 q = wa * a + we * e + wb * b;
                            float lift = wa * p.Lift[t[i]] + we * p.Lift[t[i + 1]] + wb * p.Lift[t[i + 2]];
                            float gap = q.y - ter.Sample(q.xz);
                            r.Samples++;
                            if (gap < 0f)
                            {
                                r.Poke++;
                                if (lift < 0.09f)
                                    r.PokeEdge++;
                                r.Deepest = math.max(r.Deepest, -gap);
                            }
                        }
                }
            return r;
        }

        /// <summary>A window of the real Corwen terrain (the bridge's 4 m samples, 0.1 m steps), bilinear onto the game's 3.5 m texels and
        /// 1/16 m steps. Smoother than the game's own map (a resample of samples).</summary>
        private static HostTerrain Corwen(string file, float2 worldMin, int n)
        {
            byte[] raw = File.ReadAllBytes(file);
            const int g = 1085;
            const float minX = -3472f, minZ = -4312f, cell = 4f;
            var t = new HostTerrain(n);
            float H(int ix, int iz) => BitConverter.ToUInt16(raw, 2 * (iz * g + ix)) * 0.1f + 499.3f;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    float2 f = (worldMin + new float2(x, z) * t.TexelM - new float2(minX, minZ)) / cell;
                    int2 i0 = math.clamp((int2)math.floor(f), 0, g - 2);
                    float2 u = math.saturate(f - i0);
                    float h = math.lerp(math.lerp(H(i0.x, i0.y), H(i0.x + 1, i0.y), u.x), math.lerp(H(i0.x, i0.y + 1), H(i0.x + 1, i0.y + 1), u.x), u.y);
                    t.H[z * n + x] = (ushort)math.clamp(math.round(h * t.Scale.y), 0f, 65535f);
                }
            return t;   // plan coordinates local to the window (0 .. n texels)
        }

        // ---- TB-R15: round ends

        private static void RoundEndTests()
        {
            // TB-R15a: a straight 300 m x 30 m trail; the end's half circle has radius 15 with its center 15 m inside each end
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 7u);
            float lo = float.MaxValue, hi = float.MinValue, past = 0f, cornerIn = float.MaxValue;
            int capPts = 0;
            for (int i = p.OutlineStart; i < p.OutlineStart + p.OutlinePoints; i++)
            {
                float2 q = p.Xz[i];
                float endD = math.min(q.y, 300f - q.y);
                past = math.max(past, -endD);
                if (endD >= 15f)
                    continue;
                float2 c = new float2(0f, q.y < 150f ? 15f : 285f);
                float rho = math.distance(q, c);
                capPts++;
                lo = math.min(lo, 15f - rho);   // the inset from the circle
                if (endD >= TrailRibbonRules.EndFrayM + 1f)
                    hi = math.max(hi, 15f - rho);   // past the fray (r110) the edge is the circle less the insets
                if (math.abs(q.x) >= 10.5f && math.abs(q.x) <= 11.5f)
                    cornerIn = math.min(cornerIn, endD);
            }
            Check(capPts >= 30 && lo >= TrailRibbonRules.WallInsetMinM - 0.08f && hi <= TrailRibbonRules.WallInsetMaxM + 0.08f && past <= 0f, "TB-R15a",
                $"each end stays inside its half circle of the half width: {capPts} outline points inside the last 15 m, all at least {lo:F2} m inside " +
                $"the circle, the circle less the insets ({hi:F2}) where the fray ends, none past the end ({past:F2})");
            // the last EndFrayM dissolve into patches (no solid round blob): a share of the end area draws, not all, not none
            double frayDrawn = DrawnArea(p, new float2(-15f, 0f), new float2(15f, TrailRibbonRules.EndFrayM));
            double frayCircle = 0;
            for (float y = 0.05f; y < TrailRibbonRules.EndFrayM; y += 0.1f)
                for (float x = -14.95f; x < 15f; x += 0.1f)
                    if (math.distance(new float2(x, y), new float2(0f, 15f)) <= 15f)
                        frayCircle += 0.01;
            double frayShare = frayDrawn / frayCircle;
            Console.WriteLine($"INFO  TB-R15a the fray: {frayShare:P0} of the half circle's last {TrailRibbonRules.EndFrayM} m draws");
            Check(cornerIn >= 4f && frayShare >= 0.25 && frayShare <= 0.85, "TB-R15a",
                $"round, not square (11 m off the spine the edge is {cornerIn:F1} m inside the end), and feathered: {frayShare:P0} of the last " +
                $"{TrailRibbonRules.EndFrayM} m draws (patches like thin snow, r110: no solid blob)");

            // TB-R15b: a short wide trail (40 m x 60 m): the radius is half the length, the ends a blob
            TrailShape sh = TrailRules.Line(float2.zero, new float2(0f, 40f), 60f);
            RibbonPlan b = TrailRibbonRules.Lay(sh, _ => Seg(1f), null, 9u);
            Turning(b, out float bMax, out float bP95, out int bLoops, out bool bClosed, 0f, out _, out float bSharp);
            bool bTight = Watertight(b, out string bw);
            Check(TrailRibbonRules.EndCapRadius(30f, 40f) == 20f && bClosed && bLoops == 1 && bSharp <= 0.01f && bTight, "TB-R15b",
                $"a 40 m x 60 m trail draws one closed round loop (radius 20 = half the length; turning p95 {bP95:F1}, max {bMax:F1} deg; {bw})");

            // TB-R15c: the bend keeps gentle turning with its round ends (TB-R13f's bar) and the cap meets the wall without a step
            RibbonPlan bend = TrailRibbonRules.Lay(Bend(), _ => Seg(1f), null, 11u);
            Turning(bend, out float mx, out float p95, out int loops, out bool closed, 0f, out _, out float sharp);
            Check(closed && loops == 1 && p95 <= 12f && sharp <= 0.01f, "TB-R15c", $"the bend with round ends: p95 {p95:F1} deg, max {mx:F1}, {sharp:P1} over 60 deg");
            float step = 0f;   // across the circle's last row: the field just inside r against the wall's just outside
            for (float off = -15f; off <= 15f; off += 0.25f)
            {
                float wall = TrailRibbonRules.WallInset(15f, off < 0f ? 0 : 1, 7u, 15f);
                float fw = 15f - math.abs(off) - wall;
                float cap = TrailRibbonRules.EndCap(15f - 1e-3f, off, 15f, 0, 7u, 300f, wall);
                step = math.max(step, math.abs(math.min(fw, cap) - fw));
            }
            Check(step <= 0.05f, "TB-R15c", $"where the half circle meets the wall the field is continuous ({step:F3} m)");

            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                PlanPng(Path.Combine(dir, "r19-round-end-plan.png"), p, 8f, new float2(-20f, -4f), new float2(20f, 36f));
                LitPng(Path.Combine(dir, "r19-round-end-lit.png"), TrailRibbonRules.Lay(TrailRules.Line(float2.zero, new float2(0f, 60f), 24f), _ => Seg(1f), null, 13u), 12f, 1);
            }
        }

        // ---- TB-R12h: the debris outline

        private static void DebrisOutlineTests()
        {
            var cases = new[]
            {
                ("200 m x 30 m, a 60 m slide", TrailRules.Line(float2.zero, new float2(0f, 200f), 30f), new float2(80f, 140f), 31u),
                ("300 m x 45 m, a 90 m slide", TrailRules.Line(float2.zero, new float2(0f, 300f), 45f), new float2(120f, 210f), 32u),
                ("120 m x 18 m, a 30 m slide", TrailRules.Line(float2.zero, new float2(0f, 120f), 18f), new float2(50f, 80f), 33u),
                // slot 12's Snow Squall: 65 m wide, a 26 m slide (142-168 m), wider than long
                ("250 m x 65 m, a 26 m slide (Snow Squall)", TrailRules.Line(float2.zero, new float2(0f, 250f), 65f), new float2(142f, 168f), 34u),
            };
            foreach ((string name, TrailShape s, float2 span, uint seed) in cases)
            {
                float half = 0.5f * s.Width[0];
                RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f), null, seed, span);
                // the debris loop: the debris line (split points) and the debris part of the outline, walked from the plan's segments
                var debrisPts = new List<float2>();
                for (int i = p.SplitStart; i < p.SplitStart + p.SplitPoints; i++)
                    debrisPts.Add(p.Xz[i]);
                float minIn = float.MaxValue, maxIn = 0f;
                int nearWall = 0;
                // the sides: away from the head and from the toe's pull-back at the walls (DebrisSpan)
                float toeBack = math.min(TrailRibbonRules.DebrisToeBackShare * half, TrailRibbonRules.DebrisToeBackSpanShare * (span.y - span.x));
                float sideTo = span.y - 2f - toeBack;
                SlideLook lk = SlideLook.Of(span.x, span.y);
                float blobFrom = lk.HeadM + 6f;   // r21: the r19 blob's sides are the deposit's (above it the track is narrower by design)
                foreach (float2 q in debrisPts)
                {
                    float d = TrailRibbonRules.DebrisDistance(q.y, q.x, half, span, seed);
                    float inset = half - math.abs(q.x);
                    if (q.y > blobFrom && q.y < sideTo)   // the deposit's sides (away from its head and the toe)
                    {
                        minIn = math.min(minIn, inset);
                        maxIn = math.max(maxIn, inset);
                    }
                    if (inset < TrailRibbonRules.DebrisSideMinM * TrailRibbonRules.DebrisSideScale(half) - 0.3f)
                        nearWall++;
                }
                // the debris cells never touch the drawn wall: every outline segment of the debris surface is at most at the toe / head
                int debrisOnWall = 0;
                for (int i = 0; i < p.OutlineSegments; i++)
                {
                    float2 a = p.Xz[p.Segments[2 * i]], c = p.Xz[p.Segments[2 * i + 1]];
                    float2 m = 0.5f * (a + c);
                    if (math.abs(m.x) >= half - 1.5f && TrailRibbonRules.DebrisDistance(m.y, m.x, half, span, seed) > 0.05f)
                        debrisOnWall++;   // the wall outline (a gap's loop lies inside the debris on purpose)
                }
                // straightness: every 10 m window of a side bends at least 10 cm off its chord (a straight cut would not)
                int straight = 0, windows = 0;
                foreach (int sgn in new[] { -1, 1 })
                {
                    var side = debrisPts.Where(q => q.x * sgn > 0f && q.y > span.x + 6f && q.y < sideTo).OrderBy(q => q.y).ToList();
                    for (int i = 0; i < side.Count; i++)
                    {
                        int j = i;
                        while (j + 1 < side.Count && side[j + 1].y - side[i].y <= 10f)
                            j++;
                        if (side[j].y - side[i].y < 9f)
                            continue;
                        windows++;
                        float dev = 0f;
                        for (int m = i + 1; m < j; m++)
                        {
                            float u = (side[m].y - side[i].y) / (side[j].y - side[i].y);
                            dev = math.max(dev, math.abs(side[m].x - math.lerp(side[i].x, side[j].x, u)));
                        }
                        if (dev < 0.1f * TrailRibbonRules.DebrisSideScale(half))   // a narrow trail scales its wobble down
                            straight++;
                    }
                }
                float longest = windows > 0 ? (float)straight / windows : 0f;
                Console.WriteLine($"INFO  TB-R12h {name}: {debrisPts.Count} debris line points, sides {minIn:F2}-{maxIn:F2} m inside the walls, " +
                                  $"{debrisOnWall} outline segment(s) in debris, {straight} of {windows} 10 m windows of a side within 10 cm (times the narrow-trail scale) of a straight line");
                float sc = TrailRibbonRules.DebrisSideScale(half);
                // on a wide trail the deposit's width cap (AvalancheSlabRules, wobbling in by CapWobble, its lobes in by LobeShare) sets the sides
                float capD = AvalancheSlabRules.DepositHalfCap(lk.LengthM);
                float inLo = math.min(TrailRibbonRules.DebrisSideMinM * sc, half - capD), inHi = math.max(TrailRibbonRules.DebrisSideMaxInsetM * sc,
                    half - (1f - AvalancheSlabRules.CapWobble) * (1f - AvalancheLookRules.LobeShare) * capD);
                Check(debrisPts.Count > 20 && nearWall == 0 && debrisOnWall == 0 && minIn >= inLo - 0.3f &&
                      maxIn <= inHi + 0.3f && longest <= 0.1f, "TB-R12h",
                    $"{name}: the debris stays off the walls (sides {minIn:F2}-{maxIn:F2} m in, no debris on the drawn outline) and a side is rarely straight " +
                    $"over 10 m ({longest:P0} of the windows, want 10 % at most)");
                DebrisSmooth("r19 " + name, p, span, seed, half);
                Check(Watertight(p, out string why), "TB-R12h", $"{name}: one sheet ({why})");
            }

            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                RibbonPlan lit = TrailRibbonRules.Lay(TrailRules.Line(float2.zero, new float2(0f, 48f), 22f), _ => Seg(1f), null, 5u, new float2(14f, 32f));
                LitPng(Path.Combine(dir, "r19-debris-lit.png"), lit, 12f, 1);
                RibbonPlan longP = TrailRibbonRules.Lay(TrailRules.Line(float2.zero, new float2(0f, 150f), 30f), _ => Seg(1f), null, 6u, new float2(40f, 110f));
                LitPng(Path.Combine(dir, "r19-debris-lit-long.png"), longP, 6f, 1);
                PlanPng(Path.Combine(dir, "r19-debris-plan.png"), longP, 6f, null, null);
                RibbonPlan squall = TrailRibbonRules.Lay(TrailRules.Line(float2.zero, new float2(0f, 250f), 65f), _ => Seg(1f), null, 34u, new float2(142f, 168f));
                PlanPng(Path.Combine(dir, "r19-debris-snowsquall-plan.png"), squall, 4f, null, null);
            }
        }

        // ---- TB-TF5: the glade log

        private static void GladeCrossedTests()
        {
            float2[] Box(float x0, float z0, float x1, float z1) => new[] { new float2(x0, z0), new float2(x1, z0), new float2(x1, z1), new float2(x0, z1) };
            float2[] trail = Box(-15f, 0f, 15f, 300f);
            var glades = new List<float2[]>
            {
                Box(-40f, 100f, 40f, 140f),      // crossed (edges cross)
                Box(200f, 0f, 260f, 300f),       // far away
                Box(-5f, 50f, 5f, 60f),          // wholly inside the trail
                Box(-100f, -50f, 100f, 400f),    // the trail wholly inside it
                Box(16f, 0f, 40f, 300f),         // beside it, not touching
            };
            int n = TrailTreeRules.Crossed(trail, glades);
            Check(n == 3 && TrailTreeRules.Crossed(trail, null) == 0 && !TrailTreeRules.Overlaps(trail, new[] { new float2(0f, 0f), new float2(1f, 1f) }),
                "TB-TF5", $"the glade log counts the glades the trail crosses: {n} of 5 (crossing, inside, around; not far or beside)");
            string src = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems", "TrailSystem.Trees.cs"));
            Check(src.Contains("TrailTreeRules.Crossed(ring, glades)} crossed glade trail(s) kept whole") && !src.Contains("{glades.Count} other glade"), "TB-TF5",
                "the [trees] line prints the crossed glades (slot 12: it printed every glade in the city)");
        }
    }
}
