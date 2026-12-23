// The snow a large avalanche leaves on a bridge deck (pure: TrailBatch AV-K*; the game half: SkiHazardSystem.Deck.cs and
// TrailRibbonSystem.Deck.cs). Look only: the wear and the track speed slow the traffic, this shows why.
//   Where   the deck's own surface (its curve, slope and height profile across), inside the parapets, where the drawn slide crosses it
//           (its line plus SpreadM) and the slide reaches the deck (Reach over the edge's 9 samples). The outline is ragged.
//   Height  uneven, about MeanM; pressed down in the wheel tracks of each lane, to the bare road in places, deeper on the walkways. The
//           noise reads world meters, so two edges of one bridge meet without a step.
// Engine notes: EngineNotes/DeckSnowRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One bridge edge as the patch needs it: its two border lines (the composition's full width, start to end), the surface's
    /// height over the line between them in bands across, and the lanes' middles (m from the edge's middle).</summary>
    public sealed class DeckStrip
    {
        public float3[] Left, Right;
        public float[] Surface;       // across, in evenly wide bands from the left border to the right one (NaN: no surface there)
        public float[] LaneX;
        public float WidthM;
        public float3[] Samples;      // the edge's curve samples (HazardWorldRules.EdgeSamples) ...
        public bool[] Reached;        // ... and whether the slide reaches the deck there (false: too high, under a shed or a joint)
    }

    /// <summary>A patch as mesh arrays, world meters.</summary>
    public sealed class DeckSnowMesh
    {
        public float3[] Pos, Normal;
        public float2[] Uv;
        public int[] Tri;
        public float3 Middle;
        public float TopM;            // the highest snow over the deck
        public float LengthM;         // the covered length along the deck
    }

    public static class DeckSnowRules
    {
        public const float MeanM = 0.20f;          // the snow between the wheel tracks
        public const float TopMaxM = 0.55f;        // never over a car's hood
        public const float HideM = 0.07f;          // the hidden rest lies this far under the deck's surface
        public const float CurbMaxM = 0.45f;
        public const float StretchGapM = 6f;
        public const float ParapetM = 0.55f;       // clear of each border: the railing or the wall stands there
        public const float SpreadM = 3f;           // thrown past the slide's own line
        public const float RimM = 2.5f, RaggedM = 3.5f;   // the outline: the run from nothing to full, and how far it wanders
        public const float WalkwayShare = 1.7f;    // the walkways and the shoulders hold more: nobody drives there
        public const float RutHalfGaugeM = 0.8f, RutWideM = 0.36f, RutShare = 0.78f, RutBareM = 0.12f;
        public const float LaneHalfM = 1.7f;
        public const float AcrossM = 0.42f, AlongM = 0.8f;
        /// <summary>All patches of one slide together: a quarter of the pile's own cap (AvalancheLookRules.ReliefVertexCap).</summary>
        public const int SlideVertexCap = AvalancheLookRules.ReliefVertexCap / 4;
        public const int SurfacePoints = 33;

        private static float Smooth(float t) => t * t * (3f - 2f * t);

        /// <summary>How much of the slide arrives at plan point <paramref name="p"/> of the edge: 1 where its nearest samples are reached, 0
        /// where they are not, a ramp between two that differ.</summary>
        public static float Reach(float3[] samples, bool[] reached, float2 p)
        {
            float best = float.MaxValue, share = 0f;
            for (int k = 0; k + 1 < samples.Length; k++)
            {
                float2 a = samples[k].xz, d = samples[k + 1].xz - a;
                float t = math.saturate(math.dot(p - a, d) / math.max(1e-6f, math.lengthsq(d)));
                float d2 = math.lengthsq(p - a - d * t);
                if (d2 >= best)
                    continue;
                best = d2;
                share = math.lerp(reached[k] ? 1f : 0f, reached[k + 1] ? 1f : 0f, t);
            }
            return Smooth(math.saturate((share - 0.25f) / 0.5f));
        }

        /// <summary>A sample outside the corridor says nothing about the height: it counts as reached, the corridor itself cuts there.</summary>
        public static bool[] ReachedOf(float3[] samples, float2[] runout, float halfWidthM, IReadOnlyList<int> deciding)
        {
            var r = new bool[samples.Length];
            for (int k = 0; k < r.Length; k++)
                r[k] = HazardSlideRules.PolylineDist2(runout, samples[k].xz) > halfWidthM * halfWidthM;
            for (int i = 0; i < deciding.Count; i++)
                r[deciding[i]] = true;
            return r;
        }

        /// <summary>How much of the patch still lies at road wear <paramref name="wear"/>: all of it at the slide's own wear, none where the
        /// road counts as cleared.</summary>
        public static float ShareOf(float wear, float clearedWear, float slideWear) => math.saturate((wear - clearedWear) / math.max(0.1f, slideWear - clearedWear));

        /// <summary>Points far over the rest (a wall's or a barrier's top) are no surface to drive or walk on.</summary>
        public static void Level(float[] surface)
        {
            float low = float.MaxValue;
            foreach (float y in surface)
                low = math.isfinite(y) ? math.min(low, y) : low;
            for (int i = 0; i < surface.Length; i++)
                if (!(surface[i] <= low + CurbMaxM))
                    surface[i] = float.NaN;
        }

        /// <summary>The snow's height over the deck at world point <paramref name="p"/>, <paramref name="x"/> m from the edge's middle, before
        /// the outline: uneven, less in the wheel tracks (under 0: the road shows), more beside the lanes.</summary>
        public static float DepthM(float2 p, float x, float[] laneX, uint seed)
        {
            float big = TrailRibbonRules.ValueNoise(p.x / 3.4f, p.y / 3.4f, seed ^ 0xD3C1u);
            float small = TrailRibbonRules.ValueNoise(p.x / 0.9f, p.y / 0.9f, seed ^ 0xD3C2u);
            float h = MeanM * (0.45f + 0.95f * big) + 0.08f * (small - 0.5f);
            float rut = 0f, off = float.MaxValue;
            for (int i = 0; laneX != null && i < laneX.Length; i++)
            {
                float d = math.abs(x - laneX[i]);
                off = math.min(off, d);
                float g = (d - RutHalfGaugeM) / RutWideM;
                rut = math.max(rut, math.exp(-g * g));
            }
            if (laneX != null && laneX.Length > 0)
                h *= math.lerp(1f, WalkwayShare, math.saturate((off - LaneHalfM) / 0.8f));
            float bare = math.saturate((TrailRibbonRules.ValueNoise(p.x / 5.3f, p.y / 5.3f, seed ^ 0xD3C5u) - 0.45f) / 0.25f);
            return math.clamp(h * (1f - RutShare * rut), 0.03f, TopMaxM) - RutBareM * rut * bare;
        }

        /// <summary>The patch on one edge, or null when nothing of the slide lies on it. <paramref name="insideM"/>: m
        /// inside the drawn slide's line, negative outside. <paramref name="cap"/>: its share of SlideVertexCap.</summary>
        public static DeckSnowMesh Lay(DeckStrip d, Func<float2, float> insideM, int cap, uint seed)
        {
            int n = d?.Left?.Length ?? 0;
            float inner = n > 1 ? 0.5f * d.WidthM - ParapetM : 0f;
            if (inner < 0.5f || d.Right.Length != n || insideM == null)
                return null;
            var at = new float[n];
            for (int i = 1; i < n; i++)
                at[i] = at[i - 1] + math.distance(0.5f * (d.Left[i - 1] + d.Right[i - 1]), 0.5f * (d.Left[i] + d.Right[i]));
            float len = at[n - 1];
            if (!(len > 1f))
                return null;
            // the covered stretch of the edge, on both sides of the deck: the longest one (a bent slide's line can leave a speck past it)
            float from = 0f, to = -1f, run = 0f, last = float.MinValue;
            for (float s = 0f; s <= len; s += 0.5f)
            {
                Border(d, at, s, out float3 l, out float3 r);
                bool snow = false;
                for (int side = -1; side <= 1; side++)
                    snow |= CoverAt(d, insideM, math.lerp(l, r, 0.5f + side * inner / d.WidthM).xz, seed) > 0f;
                if (!snow)
                    continue;
                if (s - last > StretchGapM)
                    run = s;
                last = s;
                if (s - run > to - from)
                {
                    from = run;
                    to = s;
                }
            }
            if (to < from)
                return null;
            from = math.max(0f, from - 1f);
            to = math.min(len, to + 1f);
            // the grid, coarser along the deck when the cap says so; two more rows and columns close the borders downward
            int cols = math.max(3, (int)math.ceil(2f * inner / AcrossM) + 1), rows = math.max(3, (int)math.ceil((to - from) / AlongM) + 1);
            cols = math.min(cols, math.max(3, (int)math.sqrt(cap)));
            rows = math.min(rows, math.max(3, cap / (cols + 2) - 2));
            int w = cols + 2, h = rows + 2;
            var m = new DeckSnowMesh { Pos = new float3[w * h], Normal = new float3[w * h], Uv = new float2[w * h], LengthM = to - from };
            var lift = new float[w * h];
            for (int r = 0; r < rows; r++)
            {
                float s = math.lerp(from, to, (float)r / (rows - 1));
                Border(d, at, s, out float3 l, out float3 rt);
                for (int c = 0; c < cols; c++)
                {
                    float x = math.lerp(-inner, inner, (float)c / (cols - 1)), f = 0.5f + x / d.WidthM;
                    float3 p = math.lerp(l, rt, f);
                    float cover = CoverAt(d, insideM, p.xz, seed);
                    int i = (r + 1) * w + c + 1;
                    lift[i] = math.lerp(-HideM, DepthM(p.xz, x, d.LaneX, seed), Smooth(cover));
                    float2 y = SurfaceAt(d, x, AcrossM);   // the hidden rest lies under the lower side of a curb
                    p.y += math.lerp(y.x, y.y, Smooth(cover)) + lift[i];
                    m.Pos[i] = p;
                    m.Uv[i] = p.xz / AvalancheLookRules.BlockTileM;
                    m.TopM = math.max(m.TopM, lift[i]);
                }
            }
            for (int r = 1; r <= rows; r++)
                for (int c = 1; c <= cols; c++)
                {
                    int i = r * w + c;
                    float3 dr = m.Pos[math.min(r + 1, rows) * w + c] - m.Pos[math.max(r - 1, 1) * w + c];
                    float3 dc = m.Pos[r * w + math.min(c + 1, cols)] - m.Pos[r * w + math.max(c - 1, 1)];
                    float3 nn = math.normalizesafe(math.cross(dr, dc), math.up());
                    m.Normal[i] = nn.y < 0f ? -nn : nn;
                }
            for (int r = 0; r < h; r++)
                for (int c = 0; c < w; c++)
                {
                    if (r > 0 && r <= rows && c > 0 && c <= cols)
                        continue;
                    int i = r * w + c, j = math.clamp(r, 1, rows) * w + math.clamp(c, 1, cols);
                    m.Pos[i] = m.Pos[j] - new float3(0f, lift[j] + HideM, 0f);
                    m.Normal[i] = m.Normal[j];
                    m.Uv[i] = m.Uv[j] + new float2(r == 0 ? -1f : r > rows ? 1f : 0f, c == 0 ? -1f : c > cols ? 1f : 0f) * ((lift[j] + HideM) / AvalancheLookRules.BlockTileM);
                    lift[i] = -HideM;
                }
            var tri = new List<int>(6 * w * h);
            for (int r = 0; r + 1 < h; r++)
                for (int c = 0; c + 1 < w; c++)
                {
                    int a = r * w + c, b = a + 1, e = a + w, g = e + 1;
                    if (lift[a] <= 0f && lift[b] <= 0f && lift[e] <= 0f && lift[g] <= 0f)
                        continue;   // wholly under the deck
                    tri.Add(a); tri.Add(e); tri.Add(b);
                    tri.Add(b); tri.Add(e); tri.Add(g);
                }
            if (tri.Count == 0)
                return null;
            // wound so that the top looks up (Unity: cross(p1 - p0, p2 - p0).y > 0); one test holds for the whole grid
            int q = w + 1;
            if (math.cross(m.Pos[q + w] - m.Pos[q], m.Pos[q + 1] - m.Pos[q]).y < 0f)
                for (int i = 0; i < tri.Count; i += 3)
                {
                    int t = tri[i + 1];
                    tri[i + 1] = tri[i + 2];
                    tri[i + 2] = t;
                }
            m.Tri = tri.ToArray();
            m.Middle = m.Pos[(h / 2) * w + w / 2];
            return m;
        }

        /// <summary>The outline at a point of the deck: 0 outside, 1 from RimM inside the ragged line on.</summary>
        private static float CoverAt(DeckStrip d, Func<float2, float> insideM, float2 p, uint seed)
        {
            float inside = insideM(p) + SpreadM;
            if (inside <= 0f)
                return 0f;
            inside -= RaggedM * TrailRibbonRules.ValueNoise(p.x / 4.1f, p.y / 4.1f, seed ^ 0xD3C3u);
            float reach = Reach(d.Samples, d.Reached, p);
            float grain = 0.35f * (TrailRibbonRules.ValueNoise(p.x / 1.3f, p.y / 1.3f, seed ^ 0xD3C4u) - 0.5f);
            float rim = math.saturate(inside / RimM);
            return math.saturate(rim * reach + grain * 4f * rim * (1f - rim));
        }

        /// <summary>The surface's lowest and highest point within <paramref name="reachM"/> of <paramref name="x"/>: the snow covers a curb.</summary>
        private static float2 SurfaceAt(DeckStrip d, float x, float reachM)
        {
            var best = new float2(float.MaxValue, float.MinValue);
            int n = d.Surface?.Length ?? 0;
            for (int i = 0; i < n; i++)
            {
                float at = ((i + 0.5f) / n - 0.5f) * d.WidthM, y = d.Surface[i];
                if (math.abs(at - x) <= math.max(reachM, 0.5f * d.WidthM / n) * 1.001f && math.isfinite(y))
                    best = new float2(math.min(best.x, y), math.max(best.y, y));
            }
            return best.x <= best.y ? best : float2.zero;
        }

        private static void Border(DeckStrip d, float[] at, float s, out float3 l, out float3 r)
        {
            int i = Array.BinarySearch(at, s);
            i = math.clamp(i >= 0 ? i : ~i - 1, 0, at.Length - 2);
            float t = math.saturate((s - at[i]) / math.max(1e-5f, at[i + 1] - at[i]));
            l = math.lerp(d.Left[i], d.Left[i + 1], t);
            r = math.lerp(d.Right[i], d.Right[i + 1], t);
        }
    }
}
