// The debris pile is solid (AvalancheLookRules.Pile, PileGround).
//   TB-AL7  on rough and hollow host terrain, with the ribbon draped as the game drapes it (its sag raise included): no interior pile
//           vertex and no interior pile triangle lies under the ground (the terrain or the ribbon's bed, the higher). Interior: 1.5 m
//           inside the slide's line and below the deposit's head (the ragged film above the head is the only place the bed may show).
//           The mound's height at the toe by kind and size.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private const float AvaInteriorM = 1.5f;

        private static void AvaSolid()
        {
            HostTerrain rough = HostTerrain.Rough(256, new float2(0.05f, -0.32f), 1.6f, 5u);
            HostTerrain rougher = HostTerrain.Rough(256, new float2(0.04f, -0.45f), 2.8f, 9u);
            TrailShape narrow = TrailRules.Line(new float2(400f, 820f), new float2(430f, 420f), 40f);
            TrailShape wide = TrailRules.Line(new float2(380f, 860f), new float2(420f, 400f), 90f);
            SlideLook natural = SlideLook.Of(70f, 300f);
            SlideLook control = SlideLook.Of(100f, 230f, AvalancheLookRules.SlideControlled);
            SlideLook course = SlideLook.Of(60f, 330f);
            // a course across the trail (the fall line, AvalancheSlabRules.CenterLine): 0 at the crown to 15 m at the toe
            course.Center = new float[200];
            course.CenterFromM = 0f;
            course.CenterStepM = 2f;
            for (int i = 0; i < course.Center.Length; i++)
                course.Center[i] = 15f * math.saturate((i * 2f - course.CrownM) / (course.ToM - course.CrownM));
            AvaSolidCase("a natural slide on a rough 32 % mountainside", rough, narrow, natural, 4u);
            AvaSolidCase("a controlled release on a rough 32 % mountainside", rough, narrow, control, 4u);
            AvaSolidCase("a natural slide off the spine on rougher 45 % ground", rougher, wide, course, 11u);
            AvaSolidCase("a controlled release on rougher 45 % ground", rougher, wide, SlideLook.Of(120f, 260f, AvalancheLookRules.SlideControlled), 12u);
            // the mound's height at the toe's middle: natural 1.5-3.5 m by size, a controlled release 1-2 m (the test button's too)
            float nSmall = AvalancheLookRules.PileTop(SlideLook.Of(60f, 90f)), nBig = AvalancheLookRules.PileTop(SlideLook.Of(60f, 470f));
            float cShort = AvalancheLookRules.PileTop(SlideLook.Of(100f, 210f, AvalancheLookRules.SlideControlled)),
                  cLong = AvalancheLookRules.PileTop(SlideLook.Of(100f, 300f, AvalancheLookRules.SlideControlled));
            Check(nSmall >= 1.5f && nSmall < 1.55f && Near(nBig, 3.5f, 1e-4f) && cShort >= 1f && cLong <= 2f && cLong > cShort &&
                  AvalancheLookRules.BlockHeightM * AvalancheLookRules.BlockScaleMax <= AvalancheLookRules.BlockMaxHeightM, "TB-AL7",
                $"the mound: natural {nSmall:F2}-{nBig:F2} m, a controlled release {cShort:F2}-{cLong:F2} m; the largest block {AvalancheLookRules.BlockHeightM * AvalancheLookRules.BlockScaleMax:F2} m tall at most");
            // the drape's chord: a plane gives the plain terrain (no lift on an even slope)
            var plane = new HostTerrain(64);
            for (int z = 0; z < 64; z++)
                for (int x = 0; x < 64; x++)
                    plane.H[z * 64 + x] = (ushort)math.round((1500f - 0.6f * z * plane.TexelM + 0.2f * x * plane.TexelM) * plane.Scale.y);
            var ph = new HostHeight { T = plane };
            float2 mid = new float2(100f, 100f);
            float lifted = AvalancheLookRules.PileGround(ref ph, mid, AvalancheLookRules.GroundChordM) - plane.Sample(mid);
            Check(math.abs(lifted) < 0.07f, "TB-AL7", $"PileGround on an even 60 % slope is the plain terrain within its height steps ({lifted:F3} m)");
        }

        private static void AvaSolidCase(string name, HostTerrain ter, TrailShape shape, SlideLook look, uint seed)
        {
            var hh = new HostHeight { T = ter };
            // the ribbon as the game drapes it: terrain + lift, then the sag raise
            RibbonPlan p = TrailRibbonRules.Lay(shape, _ => Seg(0.9f, groomed: false), null, seed, look);
            int n = p.Xz.Length;
            var y = new float[n];
            for (int i = 0; i < n; i++)
                y[i] = ter.Sample(p.Xz[i]) + p.Lift[i];
            float[] raise = TrailRibbonRules.SagRaise(p, TrailRibbonRules.TopTriangles(p), y, ref hh);
            for (int i = 0; i < n; i++)
                y[i] += raise[i];
            var bed = new AvaSurface(p.Xz, y, TrailRibbonRules.TopTriangles(p));
            // the pile as the game drapes it (ReliefDrapeJob)
            ReliefPlan pile = AvalancheLookRules.Pile(shape, look, seed, 0);
            var py = new float[pile.Vertices];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < pile.Vertices; i++)
            {
                float2 a = pile.Anchor[i];
                ter.Sample(a, out float3 hn);
                float h = AvalancheLookRules.PileGround(ref hh, a, pile.GroundChordM);
                py[i] = AvalancheLookRules.DrapedHeight(h, TrailRibbonRules.WorldNormal(hn, ter.Scale), pile.Xz[i] - a, pile.Lift[i]);
            }
            double groundMs = sw.Elapsed.TotalMilliseconds;
            float2 a0 = shape.Pos[0], t = math.normalize(shape.Pos[shape.Count - 1] - a0), nrm = new float2(t.y, -t.x);
            float half = 0.5f * shape.Width[0];
            var interior = new bool[pile.BaseVertices];
            int inner = 0, hidden = 0, under = 0, thin = 0;
            float worst = float.MaxValue;
            for (int i = 0; i < pile.BaseVertices; i++)
            {
                float2 q = pile.Xz[i];
                float s = math.dot(q - a0, t), o = math.dot(q - a0, nrm);
                if (!(s >= look.HeadM && AvalancheLookRules.Distance(s, o, half, look, seed) >= AvaInteriorM))
                    continue;
                interior[i] = true;
                inner++;
                if (pile.Lift[i] <= AvalancheLookRules.HideLiftM + 1e-4f)
                    hidden++;
                float gap = py[i] - AvaGround(ter, bed, q);
                worst = math.min(worst, gap);
                if (gap < 0f)
                    under++;
                else if (gap < 0.05f)
                    thin++;
            }
            // the base's triangles between interior vertices: their centroids and edge middles
            int tris = 0, triUnder = 0;
            int[] bt = pile.Tri[AvalancheLookRules.ReliefBlocks];
            for (int i = 0; i + 2 < bt.Length; i += 3)
            {
                int u = bt[i], v = bt[i + 1], w = bt[i + 2];
                if (u >= pile.BaseVertices || v >= pile.BaseVertices || w >= pile.BaseVertices || !interior[u] || !interior[v] || !interior[w])
                    continue;
                tris++;
                bool bad = false;
                for (int k = 0; k < 4; k++)
                {
                    float3 wt = k == 0 ? new float3(1f / 3f) : k == 1 ? new float3(0.5f, 0.5f, 0f) : k == 2 ? new float3(0f, 0.5f, 0.5f) : new float3(0.5f, 0f, 0.5f);
                    float2 q = wt.x * pile.Xz[u] + wt.y * pile.Xz[v] + wt.z * pile.Xz[w];
                    float yq = wt.x * py[u] + wt.y * py[v] + wt.z * py[w];
                    float gap = yq - AvaGround(ter, bed, q);
                    worst = math.min(worst, gap);
                    bad |= gap < 0f;
                }
                if (bad)
                    triUnder++;
            }
            float most = 0f;
            for (int i = 0; i < n; i++)
                most = math.max(most, raise[i]);
            Console.WriteLine($"INFO  TB-AL7 {name}: {inner} interior base vertices ({hidden} hidden by the film rule, {under} under the ground, {thin} within 5 cm), " +
                              $"{tris} interior triangles ({triUnder} under the ground at a probe), closest {worst:F2} m over the ground; the ribbon's sag raise up to " +
                              $"{most:F2} m; pile {pile.Vertices} vertices, cell {pile.CellM:F2} m, top {pile.TopM:F2} m, chord {pile.GroundChordM:F1} m, the drape {groundMs:F1} ms managed on one thread (the game: Burst on workers)");
            Check(inner > 500 && hidden == 0 && under == 0 && triUnder == 0, "TB-AL7",
                $"{name}: the pile is solid: no interior vertex hidden ({hidden} of {inner}) or under the ground ({under}), no interior triangle under it " +
                $"({triUnder} of {tris}); the closest {worst:F2} m over it");
        }

        /// <summary>The ground under a plan point: the terrain or the ribbon's draped top surface, the higher.</summary>
        private static float AvaGround(HostTerrain ter, AvaSurface bed, float2 q)
        {
            float g = ter.Sample(q);
            return bed.TryHeight(q, out float b) ? math.max(g, b) : g;
        }

        /// <summary>A draped triangle surface with a plan bucket grid (2 m) for point lookups.</summary>
        private sealed class AvaSurface
        {
            private const float Cell = 2f;
            private readonly float2[] m_Xz;
            private readonly float[] m_Y;
            private readonly int[] m_Tri;
            private readonly Dictionary<long, List<int>> m_Buckets = new Dictionary<long, List<int>>();

            public AvaSurface(float2[] xz, float[] y, int[] tri)
            {
                m_Xz = xz;
                m_Y = y;
                m_Tri = tri;
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    float2 lo = math.min(xz[tri[i]], math.min(xz[tri[i + 1]], xz[tri[i + 2]]));
                    float2 hi = math.max(xz[tri[i]], math.max(xz[tri[i + 1]], xz[tri[i + 2]]));
                    for (int bx = (int)math.floor(lo.x / Cell); bx <= (int)math.floor(hi.x / Cell); bx++)
                        for (int bz = (int)math.floor(lo.y / Cell); bz <= (int)math.floor(hi.y / Cell); bz++)
                        {
                            long key = ((long)bx << 32) ^ (uint)bz;
                            if (!m_Buckets.TryGetValue(key, out List<int> l))
                                m_Buckets[key] = l = new List<int>();
                            l.Add(i);
                        }
                }
            }

            /// <summary>The highest surface over <paramref name="q"/> (false: none).</summary>
            public bool TryHeight(float2 q, out float h)
            {
                h = float.MinValue;
                long key = ((long)(int)math.floor(q.x / Cell) << 32) ^ (uint)(int)math.floor(q.y / Cell);
                if (!m_Buckets.TryGetValue(key, out List<int> l))
                    return false;
                bool any = false;
                foreach (int i in l)
                {
                    float2 a = m_Xz[m_Tri[i]], b = m_Xz[m_Tri[i + 1]], c = m_Xz[m_Tri[i + 2]];
                    float d = Cross2(b - a, c - a);
                    if (math.abs(d) < 1e-6f)
                        continue;
                    float wb = Cross2(q - a, c - a) / d, wc = Cross2(b - a, q - a) / d, wa = 1f - wb - wc;
                    if (wa < -1e-4f || wb < -1e-4f || wc < -1e-4f)
                        continue;
                    h = math.max(h, wa * m_Y[m_Tri[i]] + wb * m_Y[m_Tri[i + 1]] + wc * m_Y[m_Tri[i + 2]]);
                    any = true;
                }
                return any;
            }
        }
    }
}
