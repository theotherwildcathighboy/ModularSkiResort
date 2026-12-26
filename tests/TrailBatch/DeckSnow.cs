// The snow of a large avalanche on a bridge deck (AV-K*, DeckSnowRules).
//   AV-K1 on the deck's surface, inside the parapets, thin; AV-K2 only where the slide crosses, pressed down in the wheel tracks;
//   AV-K3 none where the slide does not reach the deck; AV-K4 two edges of one bridge meet without a step; AV-K5 the vertex cap, the
//   faces look up; AV-K6 the game's code: gone with the wear, nothing per frame without a patch, nothing saved.
// TB_DECKSNOW_DIR=<dir> writes a scene (a size 4 slide over a curved, climbing bridge) for deck_snow.py.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>A bridge's middle line: an arc through <paramref name="mid"/> along <paramref name="dir"/> with a curvature and a grade.</summary>
        private sealed class DeckLine
        {
            public float3 Mid;
            public float2 Dir;
            public float K, Grade;

            public float3 At(float s, float x)
            {
                float a = K * s;
                float2 along = math.abs(K) < 1e-6f ? new float2(s, 0f) : new float2(math.sin(a), 1f - math.cos(a)) / K;
                float2 side = new float2(-Dir.y, Dir.x), t = Dir * math.cos(a) + side * math.sin(a);
                float2 p = Mid.xz + Dir * along.x + side * along.y + new float2(t.y, -t.x) * x;
                return new float3(p.x, Mid.y + Grade * s, p.y);
            }
        }

        /// <summary>One edge of the line as the game hands it over: a Small Road deck (14 m, 3 m walkways 0.2 m over the lanes) by default.</summary>
        private static DeckStrip DeckEdge(DeckLine b, float from, float to, float widthM = 14f, float walkM = 3f, float[] lanes = null)
        {
            int n = (int)math.ceil((to - from) / 1.5f) + 1;
            var d = new DeckStrip
            {
                Left = new float3[n], Right = new float3[n], WidthM = widthM, LaneX = lanes ?? new[] { -2f, 2f }, Surface = new float[DeckSnowRules.SurfacePoints],
                Samples = new float3[9], Reached = Enumerable.Repeat(true, 9).ToArray(),
            };
            for (int i = 0; i < n; i++)
            {
                float s = math.lerp(from, to, (float)i / (n - 1));
                d.Left[i] = b.At(s, -0.5f * widthM);
                d.Right[i] = b.At(s, 0.5f * widthM);
            }
            for (int i = 0; i < d.Surface.Length; i++)
                d.Surface[i] = DeckSurface(((i + 0.5f) / d.Surface.Length - 0.5f) * widthM, widthM, walkM);
            for (int k = 0; k < 9; k++)
                d.Samples[k] = b.At(math.lerp(from, to, k / 8f), 0f);
            return d;
        }

        private static float DeckSurface(float x, float widthM, float walkM) => math.abs(x) > 0.5f * widthM - walkM ? 0f : -0.2f;

        private static void DeckSnowTests()
        {
            var b = new DeckLine { Mid = new float3(500f, 900f, 500f), Dir = math.normalize(new float2(1f, 0.2f)), K = 1f / 160f, Grade = 0.06f };
            var runout = new[] { new float2(495f, 300f), new float2(505f, 520f), new float2(490f, 700f) };
            const float half = 32f;
            Func<float2, float> At(float halfM) => q => halfM - math.sqrt(HazardSlideRules.PolylineDist2(runout, q));
            const float reachM = half + DeckSnowRules.SpreadM;
            DeckStrip e0 = DeckEdge(b, -95f, 0f), e1 = DeckEdge(b, 0f, 95f);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            DeckSnowMesh m0 = DeckSnowRules.Lay(e0, At(half), DeckSnowRules.SlideVertexCap / 2, 7u), m1 = DeckSnowRules.Lay(e1, At(half), DeckSnowRules.SlideVertexCap / 2, 7u);
            double ms = sw.Elapsed.TotalMilliseconds;
            Check(m0 != null && m1 != null, "AV-K1", "no patch on a deck the slide crosses");
            int visible = 0, off = 0, high = 0, far = 0, down = 0;
            float rutSum = 0f, walkSum = 0f, midSum = 0f, open = 0f, all = 0f;
            int ruts = 0, walks = 0, mids = 0, road = 0;
            foreach (DeckSnowMesh m in new[] { m0, m1 })
            {
                for (int i = 0; i < m.Pos.Length; i++)
                {
                    Locate(b, m.Pos[i].xz, out float s, out float x);
                    float lift = m.Pos[i].y - (900f + 0.06f * s + DeckSurface(x, 14f, 3f));
                    if (math.abs(x) > 7f - DeckSnowRules.ParapetM + 0.02f)
                        off++;
                    if (lift < -0.3f || lift > DeckSnowRules.TopMaxM + 0.22f)   // a curb's step belongs to the surface
                        high++;
                    bool snow = lift >= 0.01f;
                    visible += snow ? 1 : 0;
                    if (snow && HazardSlideRules.PolylineDist2(runout, m.Pos[i].xz) > reachM * reachM + 0.5f)
                        far++;
                    if (HazardSlideRules.PolylineDist2(runout, m.Pos[i].xz) > (half - 8f) * (half - 8f))
                        continue;
                    float gauge = math.abs(math.abs(math.abs(x) - 2f) - 0.8f);
                    if (gauge < 0.15f) { rutSum += math.max(0f, lift); ruts++; road += snow ? 0 : 1; }
                    else if (math.abs(x) > 5f) { walkSum += lift; walks++; }
                    else if (math.abs(math.abs(x) - 2f) < 0.25f) { midSum += lift; mids++; }
                }
                for (int t = 0; t < m.Tri.Length; t += 3)
                    if (math.cross(m.Pos[m.Tri[t + 1]] - m.Pos[m.Tri[t]], m.Pos[m.Tri[t + 2]] - m.Pos[m.Tri[t]]).y < -1e-4f)
                        down++;
            }
            Check(off == 0 && high == 0, "AV-K1", $"{off} vertices past the parapets, {high} not on the deck's surface");
            Check(visible > 800 && far == 0, "AV-K2", $"{far} of {visible} snow vertices outside the slide's corridor");
            rutSum /= math.max(1, ruts); walkSum /= math.max(1, walks); midSum /= math.max(1, mids);
            Check(ruts > 50 && rutSum < 0.08f && road > 0.15f * ruts && road < 0.7f * ruts && midSum > 1.5f * rutSum && walkSum > midSum && walkSum < 0.45f, "AV-K2",
                $"the snow's mean height: wheel tracks {rutSum:F2} m ({road} of {ruts} bare), between them {midSum:F2} m, walkways {walkSum:F2} m");
            // the deck under the slide is white beside the wheel tracks: points well inside the slide
            var top = new List<float3>();
            foreach (DeckSnowMesh m in new[] { m0, m1 })
                for (int t = 0; t < m.Tri.Length; t++)
                    top.Add(m.Pos[m.Tri[t]]);
            for (float s = -90f; s <= 90f; s += 1f)
                for (float x = -6f; x <= 6f; x += 1.5f)
                {
                    float3 p = b.At(s, x);
                    if (math.abs(math.abs(math.abs(x) - 2f) - 0.8f) < 0.6f || HazardSlideRules.PolylineDist2(runout, p.xz) > (half - 5f) * (half - 5f))
                        continue;
                    all++;
                    open += SnowAt(top, p.xz) > p.y + DeckSurface(x, 14f, 3f) + 0.01f ? 0f : 1f;
                }
            Check(all > 100 && open <= 0.03f * all, "AV-K2", $"{open} of {all} points of the deck under the slide are bare");
            // the height rule: samples the slide does not reach stay clear
            DeckStrip low = DeckEdge(b, -95f, 0f);
            low.Reached = DeckSnowRules.ReachedOf(low.Samples.Select(p => HazardSlideRules.PolylineDist2(runout, p.xz) <= half * half).ToArray(), new List<int>());
            Check(DeckSnowRules.Lay(low, At(half), 4000, 7u) == null, "AV-K3", "a deck over the slide's reach has snow");
            Check(low.Reached[0] && !low.Reached[8], "AV-K3", "a sample beside the snow says nothing about the height");
            Check(DeckSnowRules.Lay(e0, q => half - math.distance(q, 900f), 4000, 7u) == null, "AV-K3", "a deck far from the slide has snow");
            // the joint of two edges: the last row of one is the first of the other
            float step = 0f;
            int joint = 0;
            var ends = m1.Pos.Where(p => Along(b, p) < 0.02f).ToList();
            foreach (float3 p in m0.Pos)
                if (Along(b, p) > -0.02f)
                {
                    float3 q = ends.OrderBy(o => math.lengthsq(o.xz - p.xz) + 1e-6f * math.abs(o.y - p.y)).First();
                    step = math.max(step, math.abs(q.y - p.y));
                    joint++;
                }
            Check(joint > 20 && step < 0.03f, "AV-K4", $"the snow steps {step:F2} m at the joint of two edges ({joint} vertices)");
            // the cap: a wide highway deck under the widest slide, and the narrowest deck
            DeckSnowMesh wide = DeckSnowRules.Lay(DeckEdge(b, -120f, 120f, 26f, 0.5f, new[] { -10f, -6f, 6f, 10f }), At(110f), DeckSnowRules.SlideVertexCap, 7u);
            DeckSnowMesh narrow = DeckSnowRules.Lay(DeckEdge(b, -60f, 60f, 4f, 0f, new float[0]), At(half), 1000, 7u);
            Check(wide != null && wide.Pos.Length <= DeckSnowRules.SlideVertexCap && narrow != null && narrow.Pos.Length <= 1000 && m0.Pos.Length <= DeckSnowRules.SlideVertexCap / 2, "AV-K5",
                $"over the cap: {wide?.Pos.Length}, {narrow?.Pos.Length}, {m0.Pos.Length}");
            Check(down == 0, "AV-K5", $"{down} faces look down");
            Console.WriteLine($"INFO  AV-K deck snow: {m0.Pos.Length} + {m1.Pos.Length} vertices, {ms:F1} ms for both on this host, top {math.max(m0.TopM, m1.TopM):F2} m, {m0.LengthM + m1.LengthM:F0} m of deck; mean height in the " +
                              $"wheel tracks {rutSum:F2} m ({road} of {ruts} bare), between them {midSum:F2} m, walkways {walkSum:F2} m; a 26 m deck under a 220 m wide slide {wide?.Pos.Length} vertices");
            var profile = new[] { 1.1f, 0f, -0.2f, float.NaN, -0.2f, 0f, 0.9f };
            DeckSnowRules.Level(profile);
            Check(float.IsNaN(profile[0]) && float.IsNaN(profile[6]) && float.IsNaN(profile[3]) && profile[1] == 0f && profile[2] == -0.2f, "AV-K1", "a parapet's top counts as the deck's surface");
            Check(DeckSnowRules.ShareOf(10f, 2.5f, 10f) == 1f && DeckSnowRules.ShareOf(2.5f, 2.5f, 10f) == 0f && DeckSnowRules.ShareOf(5f, 2.5f, 10f) > 0.3f, "AV-K6", "the snow does not thin with the wear");
            string sys = Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems");
            string deck = File.ReadAllText(Path.Combine(sys, "SkiHazardSystem.Deck.cs")), rib = File.ReadAllText(Path.Combine(sys, "TrailRibbonSystem.Deck.cs"));
            Check(deck.Contains("HazardWorldRules.Cleared(") && deck.Contains("m_TrackDebris.ContainsKey(") && deck.Contains("if (m_Decks.Count == 0 && m_DecksSeeded)"), "AV-K6",
                "the patch no longer ends with the road's wear or the track's slow stretch, or the check runs without a patch");
            Check(rib.Contains("if (m_DeckWaiting == 0)\r\n                return;") || rib.Contains("if (m_DeckWaiting == 0)\n                return;"), "AV-K6", "the deck snow works every frame with no patch waiting");
            Check(!deck.Contains("ISerializable") && !rib.Contains("ISerializable"), "AV-K6", "the deck snow is saved");
        }

        private static float Along(DeckLine b, float3 p)
        {
            Locate(b, p.xz, out float s, out _);
            return s;
        }

        /// <summary>Plan point to (along, across) of the bridge's middle line.</summary>
        private static void Locate(DeckLine b, float2 p, out float s, out float x)
        {
            s = math.dot(p - b.Mid.xz, b.Dir);
            for (int i = 0; i < 12; i++)
            {
                float3 q = b.At(s, 0f), f = b.At(s + 0.5f, 0f);
                s += math.dot(p - q.xz, math.normalize(f.xz - q.xz));
            }
            float2 q0 = b.At(s, 0f).xz, r = math.normalize(b.At(s, 1f).xz - q0);
            x = math.dot(p - q0, r);
        }

        /// <summary>The highest snow face over a plan point (NegativeInfinity: none).</summary>
        private static float SnowAt(List<float3> tri, float2 p)
        {
            float best = float.NegativeInfinity;
            for (int i = 0; i < tri.Count; i += 3)
            {
                float2 a = tri[i].xz, u = tri[i + 1].xz - a, v = tri[i + 2].xz - a, w = p - a;
                float det = u.x * v.y - u.y * v.x;
                if (math.abs(det) < 1e-6f)
                    continue;
                float s = (w.x * v.y - w.y * v.x) / det, t = (u.x * w.y - u.y * w.x) / det;
                if (s >= -1e-3f && t >= -1e-3f && s + t <= 1.002f)
                    best = math.max(best, tri[i].y + s * (tri[i + 1].y - tri[i].y) + t * (tri[i + 2].y - tri[i].y));
            }
            return best;
        }

        // ------------------------------------------------------------------------------------------------ the pictures

        private static void DeckSnowPreview()
        {
            string dir = Environment.GetEnvironmentVariable("TB_DECKSNOW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            AvaTextures(dir, "after");
            HostTerrain ter = AvaHill(256, a => a < 0f ? 0.25f : a < 190f ? 0.72f : math.max(0.05f, 0.72f - 0.0022f * (a - 190f)), 170f, 5u);
            float mid = 0.5f * 256 * ter.TexelM;
            SlideLook k = BowlSlideLook(q => ter.Sample(q), TrailRules.Line(new float2(mid, 190f), new float2(mid + 6f, 760f), 60f), 4, out float2[] path);
            var field = new SlideField(k);
            float[] arc = TrailRules.Arc(path);
            float2 cross = TrailRules.PointAt(path, arc, 0.52f * arc[arc.Length - 1]);
            foreach (string name in new[] { "road", "track" })
            {
                bool road = name == "road";
                var b = new DeckLine { Mid = new float3(cross.x, ter.Sample(cross) + 9f, cross.y), Dir = math.normalize(new float2(1f, road ? 0.12f : 0f)), K = road ? -1f / 190f : 0f, Grade = road ? 0.06f : 0f };
                float width = road ? 14f : 11f, walk = road ? 3f : 0f;
                float[] lanes = road ? new[] { -2f, 2f } : new[] { -2.5f, 2.5f };
                var parts = new List<ObjPart>();
                AvaRelief(parts, "curb", BowlCurb(k), ter, new[] { "curb_slab_natural", "curb_face", null, "curb_bed" });
                AvaRelief(parts, "pile", AvalancheLookRules.Pile(k.Shape, k, k.Seed, 0), ter, new[] { null, null, "pile_blocks" });
                const float edge = 88f;
                foreach (float from in new[] { -edge, 0f })
                {
                    DeckSnowMesh m = DeckSnowRules.Lay(DeckEdge(b, from, from + edge, width, walk, lanes), field.At, DeckSnowRules.SlideVertexCap / 2, k.Seed);
                    if (m == null)
                        continue;
                    parts.Add(new ObjPart { Name = from < 0f ? "pile_blocks_deck0" : "pile_blocks_deck1", Pos = m.Pos, Nrm = m.Normal, Uv = m.Uv, Tri = m.Tri });
                    Console.WriteLine($"INFO  deck snow {name}: {m.LengthM:F0} m, {m.Pos.Length} vertices, top {m.TopM:F2} m");
                }
                AvaObj(Path.Combine(dir, name + ".obj"), parts);
                AvaTerrain(dir, name, ter, BowlCurb(k).Xz);
                string J(float3 p) => string.Format(CultureInfo.InvariantCulture, "[{0:F3}, {1:F3}, {2:F3}]", p.x, p.y, p.z);
                var rows = new List<string>();
                for (float s = -2f * edge; s <= 2f * edge; s += 2f)
                    rows.Add("[" + J(b.At(s, 0f)) + ", " + J(b.At(s, 1f) - b.At(s, 0f)) + "]");
                float2 down = math.normalize(path[path.Length - 1] - path[0]);
                File.WriteAllText(Path.Combine(dir, name + ".json"), string.Format(CultureInfo.InvariantCulture,
                    "{{\"width\": {0:F2}, \"walk\": {1:F2}, \"down\": [{2:F4}, {3:F4}], \"lanes\": [{4}], \"line\": [{5}]}}", width, walk, down.x, down.y,
                    string.Join(", ", lanes.Select(v => v.ToString(CultureInfo.InvariantCulture))), string.Join(",\n", rows)));
            }
        }
    }
}
