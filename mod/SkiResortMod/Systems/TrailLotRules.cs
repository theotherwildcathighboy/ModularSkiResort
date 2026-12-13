// The trail tool's lot warning: a stroke or a pending trail whose corridor crosses the lot of one of our
// resort buildings (a lodge, a lift station, the school, a patrol building, the bus depot, the Welcome Sign) says so in the draw
// readout, naming the building. A warning, never a refusal: Create still builds it (the vanilla warning tint idea). Pure (Unity.Mathematics
// and SkiCatalog's kinds only), linked into tests/TrailBatch (TB-LOT*).
//   * A lot is the building's plan rectangle: the transform's position, its yaw axes and BuildingData.m_LotSize x 4 m half extents
//     (BuildingUtils.CalculateCorners, decompile 1.7.0f1 Game.Buildings/BuildingUtils.cs:152-165).
//   * Crossed = some spine segment comes nearer to the rectangle than its half width less LotGraceM (a corridor that only grazes the
//     lot's edge says nothing; a spine through the lot always counts).
//   * A lift station's lot does not count when a stroke end lies within StationEndM of it: a trail meets its lift there (the start snaps
//     to the top station, the end to the bottom one, TrailEditRules.SnapLiftM; the base apron runs the end out to the station).
//   * The first lot is the one the stroke reaches first from its start; Count = every lot crossed.
//   * Cost: one bounds test per lot, then segments x candidate lots inside the stroke's bounds (one tiny array a call). The caller caches the
//     lots (TrailStrokeToolSystem.Lots.cs reads them at each stroke start), so a readout of a drag pays only this.

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One resort building lot in plan.</summary>
    public struct TrailLot
    {
        public float2 Center;
        /// <summary>The unit local x and z axes in plan (the transform's yaw).</summary>
        public float2 Right, Forward;
        /// <summary>Half extents along Right and Forward (m): BuildingData.m_LotSize x 4.</summary>
        public float2 Half;
        /// <summary>A lift station: no warning where a stroke end meets it (StationEndM).</summary>
        public bool Station;

        public static TrailLot Of(float2 center, float2 right, float2 forward, int2 lotSize, bool station) => new TrailLot
        {
            Center = center,
            Right = math.normalizesafe(right, new float2(1f, 0f)),
            Forward = math.normalizesafe(forward, new float2(0f, 1f)),
            Half = math.max(new float2(0f), (float2)lotSize * 4f),
            Station = station,
        };
    }

    public static class TrailLotRules
    {
        /// <summary>The corridor must reach this far into a lot (m) before the readout warns: grazing an edge is no crossing.</summary>
        public const float LotGraceM = 2f;

        /// <summary>A stroke end this near a lift station's lot (m) meets the lift there: TrailEditRules.SnapLiftM (TrailBatch TB-LOT6).</summary>
        public const float StationEndM = 25f;

        /// <summary>The lot the corridor of <paramref name="shape"/> crosses first (from its start), or -1; <paramref name="count"/> = the
        /// lots it crosses. Null or one-point shapes and an empty list cross nothing.</summary>
        public static int FirstCrossed(TrailShape shape, IReadOnlyList<TrailLot> lots, out int count) =>
            FirstCrossed(new[] { shape }, lots, out count);

        /// <summary>The same over the pieces of a pending trail (what Create builds): the first lot is the one the first piece that crosses
        /// any reaches first; a lot two pieces cross counts once. A lift station is exempt for a piece that starts or ends at it.</summary>
        public static int FirstCrossed(IReadOnlyList<TrailShape> pieces, IReadOnlyList<TrailLot> lots, out int count)
        {
            count = 0;
            int np = pieces?.Count ?? 0;
            int m = lots?.Count ?? 0;
            if (np == 0 || m == 0)
                return -1;
            int first = -1;
            long firstAt = long.MaxValue;   // piece x 2^32 + segment: the order along the pieces
            bool[] seen = np > 1 ? new bool[m] : null;   // a lot two pieces cross counts once (one piece: no allocation)
            for (int p = 0; p < np; p++)
            {
                TrailShape shape = pieces[p];
                int n = shape?.Count ?? 0;
                if (n < 2)
                    continue;
                // the piece's corridor bounds: its points widened by its widest half width
                float maxHalf = 0f;
                float2 lo = shape.Pos[0], hi = shape.Pos[0];
                for (int i = 0; i < n; i++)
                {
                    lo = math.min(lo, shape.Pos[i]);
                    hi = math.max(hi, shape.Pos[i]);
                    maxHalf = math.max(maxHalf, 0.5f * shape.Width[i]);
                }
                lo -= maxHalf;
                hi += maxHalf;
                for (int k = 0; k < m; k++)
                {
                    if (seen != null && seen[k])
                        continue;
                    TrailLot lot = lots[k];
                    float2 ext = math.abs(lot.Right) * lot.Half.x + math.abs(lot.Forward) * lot.Half.y;
                    if (math.any(lot.Center + ext < lo) || math.any(lot.Center - ext > hi))
                        continue;   // the piece's bounds miss the lot's
                    if (lot.Station && (PointDistance(lot, shape.Pos[0]) <= StationEndM || PointDistance(lot, shape.Pos[n - 1]) <= StationEndM))
                        continue;   // this piece meets its lift at the station
                    int seg = FirstSegment(shape, lot, ext);
                    if (seg < 0)
                        continue;
                    count++;
                    if (seen != null)
                        seen[k] = true;
                    long at = ((long)p << 32) + seg;
                    if (at < firstAt)
                    {
                        firstAt = at;
                        first = k;
                    }
                }
            }
            return first;
        }

        /// <summary>The first spine segment whose corridor crosses <paramref name="lot"/>, or -1.</summary>
        private static int FirstSegment(TrailShape shape, TrailLot lot, float2 ext)
        {
            int n = shape.Count;
            for (int i = 0; i + 1 < n; i++)
            {
                float2 a = shape.Pos[i], b = shape.Pos[i + 1];
                float half = 0.5f * math.max(shape.Width[i], shape.Width[i + 1]);
                float2 sl = math.min(a, b) - half, sh = math.max(a, b) + half;
                if (math.any(lot.Center + ext < sl) || math.any(lot.Center - ext > sh))
                    continue;
                if (Crosses(lot, a, b, half))
                    return i;
            }
            return -1;
        }

        /// <summary>The corridor of the segment a-b (half width <paramref name="half"/>) reaches more than LotGraceM into the lot, or the
        /// spine itself enters it.</summary>
        public static bool Crosses(TrailLot lot, float2 a, float2 b, float half)
        {
            float d = SegmentDistance(lot, a, b);
            return d <= 0f || d < half - LotGraceM;
        }

        /// <summary>Plan distance (m) from the segment a-b to the lot rectangle; 0 when the segment touches or enters it.</summary>
        public static float SegmentDistance(TrailLot lot, float2 a, float2 b)
        {
            float2 la = Local(lot, a), lb = Local(lot, b), h = lot.Half;
            if (InBox(la, h) || InBox(lb, h) || SegmentHitsBox(la, lb, h))
                return 0f;
            float d = math.min(BoxDistance(la, h), BoxDistance(lb, h));
            d = math.min(d, PointSegment(new float2(-h.x, -h.y), la, lb));
            d = math.min(d, PointSegment(new float2(h.x, -h.y), la, lb));
            d = math.min(d, PointSegment(new float2(h.x, h.y), la, lb));
            d = math.min(d, PointSegment(new float2(-h.x, h.y), la, lb));
            return d;
        }

        /// <summary>Plan distance (m) from a point to the lot rectangle; 0 inside.</summary>
        public static float PointDistance(TrailLot lot, float2 p) => BoxDistance(Local(lot, p), lot.Half);

        private static float2 Local(TrailLot lot, float2 p)
        {
            float2 v = p - lot.Center;
            return new float2(math.dot(v, lot.Right), math.dot(v, lot.Forward));
        }

        private static bool InBox(float2 p, float2 h) => math.all(math.abs(p) <= h);

        private static float BoxDistance(float2 p, float2 h) => math.length(math.max(math.abs(p) - h, 0f));

        private static float PointSegment(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len2 = math.dot(ab, ab);
            float t = len2 > 1e-12f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            return math.distance(p, a + t * ab);
        }

        /// <summary>The slab test: does the segment a-b pass through the box [-h, h]?</summary>
        private static bool SegmentHitsBox(float2 a, float2 b, float2 h)
        {
            float t0 = 0f, t1 = 1f;
            float2 d = b - a;
            for (int axis = 0; axis < 2; axis++)
            {
                float p = axis == 0 ? a.x : a.y, dv = axis == 0 ? d.x : d.y, e = axis == 0 ? h.x : h.y;
                if (math.abs(dv) < 1e-9f)
                {
                    if (p < -e || p > e)
                        return false;
                    continue;
                }
                float u0 = (-e - p) / dv, u1 = (e - p) / dv;
                if (u0 > u1)
                {
                    float s = u0;
                    u0 = u1;
                    u1 = s;
                }
                t0 = math.max(t0, u0);
                t1 = math.min(t1, u1);
                if (t0 > t1)
                    return false;
            }
            return true;
        }
    }

    /// <summary>The building kinds whose lot a trail stroke is warned about (TrailStrokeToolSystem.Lots.cs): every top-level building of
    /// ours (SkiCatalog kinds; TrailBatch TB-LOT7).</summary>
    public static class TrailLotKinds
    {
        public static bool Warns(CatalogKind kind) =>
            kind == CatalogKind.Station || kind == CatalogKind.Lodge || kind == CatalogKind.School || kind == CatalogKind.Patrol ||
            kind == CatalogKind.Depot || kind == CatalogKind.Sign;

        /// <summary>The Welcome Sign's lot is named as the sign: its custom name is the resort's ("Mt Corwen"), which reads as the
        /// mountain. Every other building keeps its custom or asset name (TrailBatch TB-LOT10).</summary>
        public static bool NamedAsSign(CatalogKind kind) => kind == CatalogKind.Sign;

        /// <summary>The readout's lot line key (SkiResort.Trail.*): LOT / LOT_MORE with the building's name, LOT_SIGN / LOT_SIGN_MORE for
        /// the Welcome Sign first; the _MORE forms when the corridor crosses more than one lot.</summary>
        public static string LotKey(bool sign, int count) =>
            sign ? (count > 1 ? "LOT_SIGN_MORE" : "LOT_SIGN") : (count > 1 ? "LOT_MORE" : "LOT");
    }
}
