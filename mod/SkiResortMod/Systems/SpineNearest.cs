// SpineNearest (r84, the r82 check: the noon load's "Skiers [cost]" frame 38.40 ms = spines 9.79 (7.07 ms of it the lift tops) + adopt
// 28.58 for 125 skiers): SkiCarrierRules.NearestArc over a UniformSpine, the same answer bit for bit, with far parts of the spine skipped.
// Why: NearestArc samples the whole spine every 2 m (UniformSpine.Sample: position, tangent with a normalize, half width) and refines with
// 49 more samples. A load adopts every skier with one call per spine of its run (125 skiers x ~550 samples), and the open pass measures every
// spine from every lift top (StartsAtTop: 5 tops x 11 spines, most of them far from the top). On Mono a full sample costs ~0.25 ms per 1,000.
// What:
//   SpineBounds   once per spine (SkiCarrierSystem.AddSpine): one plan box per Chunk coarse samples (the boxes of the Pos points the
//                 samples interpolate between, grown by PadM) and the box of the whole spine.
//   NearestArc    the coarse scan visits the chunk whose box is nearest first (its best squared distance = an upper bound U), then scans
//                 the chunks in order as the original does and skips a chunk whose box lies farther than U (Prunes, with a margin): no
//                 point of a skipped chunk can be the minimum or tie it. The refine is the original's, on positions only. The answer
//                 (arc and distance) equals SkiCarrierRules.NearestArc bit for bit (LiftBatch SN84-*).
//   Beyond        the whole spine lies farther than a radius from a point (StartsAtTop: farther than GlideMaxM = no run from that top).
// Pure: Unity.Mathematics only (host-linked by tests/LiftBatch).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The plan boxes of one UniformSpine's coarse samples (SpineNearest).</summary>
    public sealed class SpineBounds
    {
        /// <summary>Coarse samples (2 m apart) per box.</summary>
        public const int Chunk = 16;

        /// <summary>Each box is grown by this much (m): a sample's float rounding never leaves its box.</summary>
        public const float PadM = 0.05f;

        /// <summary>The coarse sample count of the spine (n + 1 in NearestArc's scan).</summary>
        public int Samples;

        /// <summary>Per chunk: min x, min z, max x, max z (plan).</summary>
        public float4[] Box;

        /// <summary>The box of the whole spine (every Pos point), grown by PadM.</summary>
        public float4 All;
    }

    public static class SpineNearest
    {
        /// <summary>The boxes of a spine. Null for a spine with no points or one point (NearestArc then runs the original).</summary>
        public static SpineBounds Bounds(ref UniformSpine spine)
        {
            if (spine.Pos == null || spine.Pos.Length < 2)
                return null;
            float len = spine.LengthM;
            int n = math.max(1, (int)math.ceil(len / 2f));
            int chunks = (n + SpineBounds.Chunk) / SpineBounds.Chunk;   // samples 0..n: n + 1 of them
            var b = new SpineBounds { Samples = n + 1, Box = new float4[chunks] };
            int count = spine.Pos.Length;
            for (int c = 0; c < chunks; c++)
            {
                int i0 = c * SpineBounds.Chunk, i1 = math.min(n, i0 + SpineBounds.Chunk - 1);
                SkiCarrierRules.Locate(math.min(len, i0 * 2f), spine.Step, count, len, out int lo, out _);
                SkiCarrierRules.Locate(math.min(len, i1 * 2f), spine.Step, count, len, out int hi, out _);
                b.Box[c] = BoxOf(spine.Pos, lo, math.min(count - 1, hi + 1));
            }
            b.All = BoxOf(spine.Pos, 0, count - 1);
            return b;
        }

        private static float4 BoxOf(float2[] pos, int from, int to)
        {
            float2 mn = pos[from], mx = pos[from];
            for (int k = from + 1; k <= to; k++)
            {
                mn = math.min(mn, pos[k]);
                mx = math.max(mx, pos[k]);
            }
            return new float4(mn.x - SpineBounds.PadM, mn.y - SpineBounds.PadM, mx.x + SpineBounds.PadM, mx.y + SpineBounds.PadM);
        }

        /// <summary>The squared plan distance from a point to a box (0 inside).</summary>
        public static float LowerBoundSq(float4 box, float2 p)
        {
            float dx = math.max(0f, math.max(box.x - p.x, p.x - box.z));
            float dz = math.max(0f, math.max(box.y - p.y, p.y - box.w));
            return dx * dx + dz * dz;
        }

        /// <summary>A box whose squared distance is <paramref name="lowerSq"/> holds no point at or under <paramref name="upperSq"/>
        /// (a relative and an absolute margin over the float rounding of both).</summary>
        public static bool Prunes(float lowerSq, float upperSq) => lowerSq > upperSq * (1f + 1e-4f) + 1e-3f;

        /// <summary>UniformSpine.Sample's position, bit for bit (the same Locate and lerp), without the tangent and the half width.</summary>
        public static float2 PositionAt(ref UniformSpine spine, float s)
        {
            SkiCarrierRules.Locate(s, spine.Step, spine.Pos.Length, spine.LengthM, out int i, out float t);
            if (spine.Pos.Length < 2)
                return spine.Pos.Length > 0 ? spine.Pos[0] : float2.zero;
            return math.lerp(spine.Pos[i], spine.Pos[i + 1], t);
        }

        /// <summary>The whole spine lies farther than <paramref name="radiusM"/> (+ 1 m) from <paramref name="point"/>: NearestArc's distance
        /// is over the radius. False with no bounds (measure it).</summary>
        public static bool Beyond(SpineBounds bounds, float2 point, float radiusM)
        {
            if (bounds == null)
                return false;
            float r = radiusM + 1f;
            return LowerBoundSq(bounds.All, point) > r * r;
        }

        /// <summary>SkiCarrierRules.NearestArc over <paramref name="spine"/>, the same arc and distance bit for bit (file header). Null
        /// <paramref name="bounds"/> (or bounds of another spine length) runs the original.</summary>
        public static float NearestArc(ref UniformSpine spine, SpineBounds bounds, float2 point, out float distM)
        {
            if (bounds == null || spine.Pos == null || spine.Pos.Length < 2)
                return SkiCarrierRules.NearestArc(ref spine, point, out distM);
            float len = spine.LengthM;
            int n = math.max(1, (int)math.ceil(len / 2f));
            if (n + 1 != bounds.Samples)
                return SkiCarrierRules.NearestArc(ref spine, point, out distM);
            int chunks = bounds.Box.Length;

            // the upper bound: the chunk whose box is nearest, scanned whole
            int seed = 0;
            float seedLower = float.MaxValue;
            for (int c = 0; c < chunks; c++)
            {
                float lb = LowerBoundSq(bounds.Box[c], point);
                if (lb < seedLower)
                {
                    seedLower = lb;
                    seed = c;
                }
            }
            float upper = float.MaxValue;
            for (int i = seed * SpineBounds.Chunk, end = math.min(n, i + SpineBounds.Chunk - 1); i <= end; i++)
                upper = math.min(upper, math.distancesq(PositionAt(ref spine, math.min(len, i * 2f)), point));

            // the original scan, in order, over the chunks that can hold the minimum
            float best = 0f, bestD = float.MaxValue;
            for (int c = 0; c < chunks; c++)
            {
                if (c != seed && Prunes(LowerBoundSq(bounds.Box[c], point), upper))
                    continue;
                for (int i = c * SpineBounds.Chunk, end = math.min(n, i + SpineBounds.Chunk - 1); i <= end; i++)
                {
                    float s = math.min(len, i * 2f);
                    float d = math.distancesq(PositionAt(ref spine, s), point);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = s;
                    }
                }
            }
            float lo = math.max(0f, best - 2f), hi = math.min(len, best + 2f);
            for (int k = 0; k < 24; k++)
            {
                float m1 = lo + (hi - lo) / 3f, m2 = hi - (hi - lo) / 3f;
                float2 q1 = PositionAt(ref spine, m1);
                float2 q2 = PositionAt(ref spine, m2);
                if (math.distancesq(q1, point) <= math.distancesq(q2, point))
                    hi = m2;
                else
                    lo = m1;
            }
            float sOut = (lo + hi) * 0.5f;
            distM = math.distance(PositionAt(ref spine, sOut), point);
            return sOut;
        }
    }
}
