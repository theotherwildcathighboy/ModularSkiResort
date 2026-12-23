// What a base area links (BaseAreaRules derives the bases). Two buildings of one base count as linked, and so does a cat track that enters a
// base's outline. Every rule that asks keeps its own distance too: linked = the distance rule OR one of the tests here.
// Base number 0 means "in no base, or not derived yet": it links nothing, so a caller without bases gets its distance rule alone.
// The numbers are unique over all ski areas and change with every derivation: compare only numbers read together.
// Pure: System.Collections.Generic, Unity.Mathematics and BaseAreaRules. Linked into the test hosts of the rules that ask.
// Engine notes: EngineNotes/BaseLinkRules.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The ground one base covers: OutlineM around every member, and its drawn outline (which rounds the notches between two
    /// circles, so it covers a little more). Immutable.</summary>
    public sealed class BasePlace
    {
        public readonly float2[] Centers;
        public readonly IReadOnlyList<float2[]> Lines;   // closed: the last point is the first
        public readonly float2 Min, Max;

        public BasePlace(float2[] centers, IReadOnlyList<float2[]> lines)
        {
            Centers = centers;
            Lines = lines;
            Min = new float2(float.PositiveInfinity);
            Max = new float2(float.NegativeInfinity);
            for (int i = 0; i < centers.Length; i++)
            {
                Min = math.min(Min, centers[i] - BaseAreaRules.OutlineM);
                Max = math.max(Max, centers[i] + BaseAreaRules.OutlineM);
            }
        }

        public static BasePlace Of(float2[] centers) => new BasePlace(centers, BaseAreaRules.Outline(centers, BaseAreaRules.OutlineM));
    }

    public static class BaseLinkRules
    {
        /// <summary>Are two buildings in one base? The numbers are SkiBaseAreaSystem.BaseOf's, 0 = none.</summary>
        public static bool SameBase(int a, int b) => a > 0 && a == b;

        /// <summary>Does <paramref name="p"/> lie in the base's outline? False without a base.</summary>
        public static bool Inside(BasePlace place, float2 p)
        {
            if (place == null || !(math.all(p >= place.Min) && math.all(p <= place.Max)))
                return false;
            for (int i = 0; i < place.Centers.Length; i++)
                if (math.distancesq(p, place.Centers[i]) <= BaseAreaRules.OutlineM * BaseAreaRules.OutlineM)
                    return true;
            bool inside = false;   // the drawn lines: a border around the base, more of them around a hole
            for (int l = 0; l < place.Lines.Count; l++)
            {
                float2[] line = place.Lines[l];
                for (int i = 1; i < line.Length; i++)
                    inside ^= Passes(line[i - 1], line[i], p);
            }
            return inside;
        }

        /// <summary>Does the closed <paramref name="ring"/> (a cat track's outline) enter the base's outline? Within OutlineM of a member, inclusive,
        /// or into the drawn line. False without a base. Allocation-free.</summary>
        public static bool Enters(BasePlace place, float2[] ring) => MissingM(place, ring) <= 0f;

        /// <summary>How far the closed <paramref name="ring"/> stops short of the base's outline (m), 0 when it enters it. Infinite without a base
        /// or a ring, and when they are more than <paramref name="farM"/> apart.</summary>
        public static float MissingM(BasePlace place, float2[] ring, float farM = 0f)
        {
            if (place == null || ring == null || ring.Length < 2)
                return float.PositiveInfinity;
            float2 min = ring[0], max = ring[0];
            for (int i = 1; i < ring.Length; i++)
            {
                min = math.min(min, ring[i]);
                max = math.max(max, ring[i]);
            }
            if (!(math.all(max >= place.Min - farM) && math.all(min <= place.Max + farM)))
                return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            for (int c = 0; c < place.Centers.Length; c++)
            {
                best = math.min(best, FromCenterM(place.Centers[c], ring) - BaseAreaRules.OutlineM);
                if (best <= 0f)
                    return 0f;
            }
            for (int i = 0; i < ring.Length; i++)
                if (Inside(place, ring[i]))
                    return 0f;
            for (int l = 0; l < place.Lines.Count; l++)
            {
                float2[] line = place.Lines[l];
                for (int i = 1; i < line.Length; i++)
                {
                    if (!Near(line[i - 1], line[i], min, max, math.min(best, farM)))
                        continue;
                    for (int k = 0; k < ring.Length; k++)
                    {
                        best = math.min(best, SegmentsM(line[i - 1], line[i], ring[k], ring[k + 1 < ring.Length ? k + 1 : 0]));
                        if (best <= 0f)
                            return 0f;
                    }
                }
            }
            return best;
        }

        /// <summary>Does the closed <paramref name="ring"/> come within OutlineM of <paramref name="center"/>, the outline of a building that
        /// stands alone?</summary>
        public static bool EntersCircle(float2 center, float2[] ring) =>
            ring != null && ring.Length >= 2 && FromCenterM(center, ring) <= BaseAreaRules.OutlineM;

        /// <summary>Would a building at <paramref name="p"/> join this base (a member within LinkM)?</summary>
        public static bool WouldJoin(BasePlace place, float2 p)
        {
            for (int i = 0; place != null && i < place.Centers.Length; i++)
                if (math.distance(p, place.Centers[i]) <= BaseAreaRules.LinkM)
                    return true;
            return false;
        }

        /// <summary>From a point to a closed ring (m), 0 inside it.</summary>
        private static float FromCenterM(float2 p, float2[] ring)
        {
            float best = float.PositiveInfinity;
            bool inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                best = math.min(best, PointSq(p, ring[j], ring[i]));
                inside ^= Passes(ring[j], ring[i], p);
            }
            return inside ? 0f : math.sqrt(best);
        }

        /// <summary>The even-odd step of one edge.</summary>
        private static bool Passes(float2 a, float2 b, float2 p) =>
            (a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x;

        private static bool Near(float2 a, float2 b, float2 min, float2 max, float m) =>
            math.all(math.max(a, b) >= min - m) && math.all(math.min(a, b) <= max + m);

        private static float SegmentsM(float2 a0, float2 a1, float2 b0, float2 b1)
        {
            if (Cross(a0, a1, b0) * Cross(a0, a1, b1) < 0f && Cross(b0, b1, a0) * Cross(b0, b1, a1) < 0f)
                return 0f;
            return math.sqrt(math.min(math.min(PointSq(a0, b0, b1), PointSq(a1, b0, b1)), math.min(PointSq(b0, a0, a1), PointSq(b1, a0, a1))));
        }

        private static float Cross(float2 o, float2 p, float2 q) => (p.x - o.x) * (q.y - o.y) - (p.y - o.y) * (q.x - o.x);

        private static float PointSq(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len = math.lengthsq(ab), t = len > 0f ? math.clamp(math.dot(p - a, ab) / len, 0f, 1f) : 0f;
            return math.distancesq(a + ab * t, p);
        }
    }
}
