// The city limits for our own tools: the map tiles the city has not bought. Vanilla refuses buildings, nets and areas there
// (Game.Areas/ValidationHelpers.cs, ExceedsCityLimits); our trails, bowls and terrain writes never pass that validation.
//   * A trail is judged by its corridor (spine and both walls), a bowl by its cells, a terrain write by its texels.
//   * An edit is refused only when it puts more of the trail on land outside the city than before: a trail a save holds there stays editable.
//   * Of() gives null when every tile is owned: every caller then skips the check.
// Immutable (the cat track solve reads it on a worker). Pure: System + Unity.Mathematics. The tiles come from TrailSystem.Land.cs.
// Tests: tests/TrailBatch/CityLand.cs. Engine notes: EngineNotes/TrailStrokeToolSystem.md (City limits)

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed class CityLand
    {
        public const string RefuseTrail = "REFUSE_LAND", RefuseBowl = "REFUSE_BOWL_LAND";

        /// <summary>Ground closer than this (m) to a tile the city owns counts as inside. A trail along the border is not refused for a meter.
        /// Vanilla lets an area reach 0.1 m over the border and a terrain brush 20 % of its radius. 2 m is less than a terrain texel (3.5 m)
        /// and a third of the narrowest trail.</summary>
        public const float SlackM = 2f;

        /// <summary>The corridor area (m2) that never counts as outside: the rounding of the stored points (1 cm). The area is exact, so a node put
        /// into a trail or taken out leaves it as it is, and one edit can add no more than this (2 cm of a 30 m trail).</summary>
        public const float SpareM2 = 0.5f;

        private const int GridN = 32;

        private readonly float2[][] m_Rings;
        private readonly float2[] m_Lo, m_Hi;
        private readonly bool[] m_Box;          // the ring is its own bounds (the vanilla tiles)
        private readonly float2[] m_InLo, m_InHi;   // a box tile without the slack along its owned neighbors
        private readonly float2 m_Min, m_Max, m_Cell;
        private readonly int[] m_First, m_Items;   // grid cell c holds the tiles m_Items[m_First[c] .. m_First[c + 1])

        /// <summary>Tiles the city does not own.</summary>
        public int Count => m_Rings.Length;

        /// <summary>The land outside the city from its tiles' rings (xz). Null when there is none (the city owns every tile).</summary>
        public static CityLand Of(IReadOnlyList<float2[]> unowned)
        {
            var rings = new List<float2[]>();
            for (int i = 0; unowned != null && i < unowned.Count; i++)
                if (unowned[i] != null && unowned[i].Length >= 3)
                    rings.Add(unowned[i]);
            return rings.Count == 0 ? null : new CityLand(rings.ToArray());
        }

        private CityLand(float2[][] rings)
        {
            int n = rings.Length;
            m_Rings = rings;
            m_Lo = new float2[n];
            m_Hi = new float2[n];
            m_Box = new bool[n];
            m_InLo = new float2[n];
            m_InHi = new float2[n];
            m_Min = new float2(float.MaxValue);
            m_Max = new float2(float.MinValue);
            for (int t = 0; t < n; t++)
            {
                float2[] ring = rings[t];
                float2 lo = ring[0], hi = ring[0];
                double area2 = 0;
                for (int k = 0; k < ring.Length; k++)
                {
                    float2 a = ring[k], b = ring[(k + 1) % ring.Length];
                    lo = math.min(lo, a);
                    hi = math.max(hi, a);
                    area2 += (double)(a.x - ring[0].x) * (b.y - ring[0].y) - (double)(b.x - ring[0].x) * (a.y - ring[0].y);
                }
                bool corners = ring.Length == 4;
                for (int k = 0; k < ring.Length && corners; k++)
                    corners = math.all((ring[k] == lo) | (ring[k] == hi));
                m_Lo[t] = lo;
                m_Hi[t] = hi;
                m_Box[t] = corners && math.abs(area2) > 1.99 * (hi.x - lo.x) * (hi.y - lo.y);
                m_Min = math.min(m_Min, lo);
                m_Max = math.max(m_Max, hi);
            }
            m_Cell = math.max((m_Max - m_Min) / GridN, new float2(1f));
            m_First = new int[GridN * GridN + 1];
            for (int t = 0; t < n; t++)
            {
                CellsOf(m_Lo[t], m_Hi[t], out int2 a, out int2 b);
                for (int j = a.y; j <= b.y; j++)
                    for (int i = a.x; i <= b.x; i++)
                        m_First[j * GridN + i + 1]++;
            }
            for (int c = 0; c < GridN * GridN; c++)
                m_First[c + 1] += m_First[c];
            m_Items = new int[m_First[GridN * GridN]];
            var used = new int[GridN * GridN];
            for (int t = 0; t < n; t++)
            {
                CellsOf(m_Lo[t], m_Hi[t], out int2 a, out int2 b);
                for (int j = a.y; j <= b.y; j++)
                    for (int i = a.x; i <= b.x; i++)
                    {
                        int c = j * GridN + i;
                        m_Items[m_First[c] + used[c]++] = t;
                    }
            }
            for (int t = 0; t < n; t++)
            {
                float2 lo = m_Lo[t], hi = m_Hi[t], mid = 0.5f * (lo + hi);
                m_InLo[t] = lo + SlackM * new float2(TileAt(new float2(lo.x - SlackM, mid.y)) < 0 ? 1f : 0f, TileAt(new float2(mid.x, lo.y - SlackM)) < 0 ? 1f : 0f);
                m_InHi[t] = hi - SlackM * new float2(TileAt(new float2(hi.x + SlackM, mid.y)) < 0 ? 1f : 0f, TileAt(new float2(mid.x, hi.y + SlackM)) < 0 ? 1f : 0f);
            }
        }

        private void CellsOf(float2 lo, float2 hi, out int2 a, out int2 b)
        {
            a = CellOf(lo);
            b = CellOf(hi);
        }

        private int2 CellOf(float2 p) => (int2)math.floor(math.clamp((p - m_Min) / m_Cell, new float2(0f), new float2(GridN - 1)));

        private bool InTile(int t, float2 p) =>
            math.all(p >= m_Lo[t]) && math.all(p < m_Hi[t]) && (m_Box[t] || RingMath.Inside(m_Rings[t], p));

        /// <summary>The unowned tile <paramref name="p"/> lies in, -1 when it lies in none.</summary>
        private int TileAt(float2 p)
        {
            if (!(math.all(p >= m_Min) && math.all(p < m_Max)))
                return -1;
            int2 g = CellOf(p);
            int c = g.y * GridN + g.x;
            for (int k = m_First[c]; k < m_First[c + 1]; k++)
                if (InTile(m_Items[k], p))
                    return m_Items[k];
            return -1;
        }

        /// <summary>True when <paramref name="p"/> lies outside the city by more than SlackM. A point off every tile is not outside: the
        /// callers have their own map edge.</summary>
        public bool Outside(float2 p)
        {
            int t = TileAt(p);
            if (t < 0)
                return false;
            if (m_Box[t])
                return math.all(p >= m_InLo[t]) && math.all(p < m_InHi[t]);
            return TileAt(p + new float2(SlackM, 0f)) >= 0 && TileAt(p - new float2(SlackM, 0f)) >= 0 &&
                   TileAt(p + new float2(0f, SlackM)) >= 0 && TileAt(p - new float2(0f, SlackM)) >= 0;
        }

        /// <summary>True when the box may reach an unowned tile (by the tiles' bounds).</summary>
        public bool Touches(float2 lo, float2 hi)
        {
            if (!(math.all(hi >= m_Min) && math.all(lo <= m_Max)))
                return false;
            CellsOf(lo, hi, out int2 a, out int2 b);
            for (int j = a.y; j <= b.y; j++)
                for (int i = a.x; i <= b.x; i++)
                {
                    int c = j * GridN + i;
                    for (int k = m_First[c]; k < m_First[c + 1]; k++)
                        if (math.all(hi >= m_Lo[m_Items[k]]) && math.all(lo <= m_Hi[m_Items[k]]))
                            return true;
                }
            return false;
        }

        /// <summary>True when more than SpareM2 of a trail's corridor lies outside the city.</summary>
        public bool AnyOutside(TrailShape s) => OutsideM2(s) > SpareM2;

        /// <summary>The corridor area of a trail outside the city (m2): each segment's quad cut by each unowned tile. Exact, so splitting a segment
        /// changes nothing. A tile that is no box counts whole, without the slack (the game's tiles are boxes).</summary>
        public double OutsideM2(TrailShape s)
        {
            double sum = 0.0;
            double2[] poly = null, work = null;
            int n = s == null ? 0 : s.Count;
            for (int i = 0; i + 1 < n; i++)
            {
                float2 a = s.Pos[i], b = s.Pos[i + 1];
                float ha = 0.5f * s.Width[i], hb = 0.5f * s.Width[i + 1], h = math.max(ha, hb);
                float2 lo = math.min(a, b) - h, hi = math.max(a, b) + h;
                if (!(math.distance(a, b) > 1e-3f) || !Touches(lo, hi))
                    continue;
                if (poly == null)
                {
                    poly = new double2[ClipPoints];
                    work = new double2[ClipPoints];
                }
                double2 pa = new double2(a.x, a.y), pb = new double2(b.x, b.y), d = pb - pa;
                double2 side = new double2(-d.y, d.x) / math.length(d);
                double2 q0 = pa + side * (double)ha, q1 = pb + side * (double)hb, q2 = pb - side * (double)hb, q3 = pa - side * (double)ha;
                CellsOf(lo, hi, out int2 g0, out int2 g1);
                for (int y = g0.y; y <= g1.y; y++)
                    for (int x = g0.x; x <= g1.x; x++)
                    {
                        int c = y * GridN + x;
                        for (int k = m_First[c]; k < m_First[c + 1]; k++)
                        {
                            int t = m_Items[k];
                            if (!(math.all(hi >= m_Lo[t]) && math.all(lo <= m_Hi[t])))
                                continue;
                            int2 first = math.max(g0, CellOf(m_Lo[t]));
                            if (first.x != x || first.y != y)
                                continue;   // a tile over several grid cells counts once
                            if (m_Box[t])
                                sum += InBox(m_InLo[t], m_InHi[t], q0, q1, q2, q3, poly, work);
                            else
                                sum += InRing(m_Rings[t], q0, q1, q2, q3, poly, work);
                        }
                    }
            }
            return sum;
        }

        /// <summary>A quad cut by four edges has at most eight corners; the rest is room for rounding.</summary>
        private const int ClipPoints = 24;

        private static double InBox(float2 lo, float2 hi, double2 q0, double2 q1, double2 q2, double2 q3, double2[] poly, double2[] work)
        {
            poly[0] = q0;
            poly[1] = q1;
            poly[2] = q2;
            poly[3] = q3;
            double2 l = new double2(lo.x, lo.y), h = new double2(hi.x, hi.y);
            int n = Cut(poly, 4, work, l, new double2(1.0, 0.0));
            n = Cut(work, n, poly, h, new double2(-1.0, 0.0));
            n = Cut(poly, n, work, l, new double2(0.0, 1.0));
            n = Cut(work, n, poly, h, new double2(0.0, -1.0));
            return math.abs(Area2(poly, n)) * 0.5;
        }

        /// <summary>The part of a quad inside any simple ring: the sum over the ring's fan of triangles, each with its turn's sign.</summary>
        private static double InRing(float2[] ring, double2 q0, double2 q1, double2 q2, double2 q3, double2[] poly, double2[] work)
        {
            double sum = 0.0;
            double2 a = new double2(ring[0].x, ring[0].y);
            for (int i = 1; i + 1 < ring.Length; i++)
            {
                double2 b = new double2(ring[i].x, ring[i].y), c = new double2(ring[i + 1].x, ring[i + 1].y);
                double turn = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
                if (turn == 0.0)
                    continue;
                double sign = turn > 0.0 ? 1.0 : -1.0;
                poly[0] = q0;
                poly[1] = q1;
                poly[2] = q2;
                poly[3] = q3;
                int n = Cut(poly, 4, work, a, Inward(a, b, sign));
                n = Cut(work, n, poly, b, Inward(b, c, sign));
                n = Cut(poly, n, work, c, Inward(c, a, sign));
                sum += sign * math.abs(Area2(work, n)) * 0.5;
            }
            return math.abs(sum);
        }

        private static double2 Inward(double2 a, double2 b, double sign) => new double2(a.y - b.y, b.x - a.x) * sign;

        /// <summary>The part of a convex polygon on the inward side of the line through <paramref name="at"/>. Returns its corner count.</summary>
        private static int Cut(double2[] from, int n, double2[] to, double2 at, double2 inward)
        {
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                double2 a = from[i], b = from[i + 1 < n ? i + 1 : 0];
                double da = math.dot(a - at, inward), db = math.dot(b - at, inward);
                if (da >= 0.0 && m < to.Length)
                    to[m++] = a;
                if ((da >= 0.0) != (db >= 0.0) && m < to.Length)
                    to[m++] = a + (b - a) * (da / (da - db));
            }
            return m;
        }

        private static double Area2(double2[] p, int n)
        {
            double sum = 0.0;
            for (int i = 1; i + 1 < n; i++)
            {
                double2 a = p[i] - p[0], b = p[i + 1] - p[0];
                sum += a.x * b.y - b.x * a.y;
            }
            return sum;
        }

        /// <summary>The bowl cells outside the city (cells at or above CoverageRules.InsideValue).</summary>
        public int OutsideCells(CoverageMask mask)
        {
            if (mask == null)
                return 0;
            int n = 0;
            foreach (KeyValuePair<int, byte[]> kv in mask.Chunks)
            {
                int row = CoverageMask.RowOf(kv.Key), x0 = CoverageMask.ChunkOf(kv.Key) * CoverageMask.ChunkCells;
                if (!Touches(mask.CenterOf(x0, row), mask.CenterOf(x0 + CoverageMask.ChunkCells - 1, row)))
                    continue;
                for (int k = 0; k < CoverageMask.ChunkCells; k++)
                    if (kv.Value[k] >= CoverageRules.InsideValue && Outside(mask.CenterOf(x0 + k, row)))
                        n++;
            }
            return n;
        }

        // ---- the refusals (null = allowed; land null = the city owns every tile)

        /// <summary>RefuseTrail for a new trail with any part outside the city, and for an edit of <paramref name="old"/> that puts more of
        /// the trail there. Called after TrailRules.Refusal (the shape is finite).</summary>
        public static string Refusal(CityLand land, TrailShape s, TrailShape old = null)
        {
            double now = land == null ? 0.0 : land.OutsideM2(s);
            return now <= SpareM2 || (old != null && now <= land.OutsideM2(old) + SpareM2) ? null : RefuseTrail;
        }

        /// <summary>The same for the join of two trails into one: what both had outside the city before counts. Where they were outside, the joint
        /// may close a gap of SlackM at its own width (the two ends rarely have the same width). A join uses up a trail, so this cannot add up.</summary>
        public static string JoinRefusal(CityLand land, TrailShape joined, TrailShape a, TrailShape b)
        {
            double now = land == null ? 0.0 : land.OutsideM2(joined);
            if (now <= SpareM2)
                return null;
            double before = land.OutsideM2(a) + land.OutsideM2(b);
            double joint = before > SpareM2 ? SlackM * 0.5 * (a.Width[a.Count - 1] + b.Width[0]) : 0.0;
            return now <= before + joint + SpareM2 ? null : RefuseTrail;
        }

        /// <summary>RefuseBowl for a bowl with more cells outside the city than <paramref name="old"/> (null: a new bowl).</summary>
        public static string BowlRefusal(CityLand land, CoverageMask mask, CoverageMask old)
        {
            int now = land == null ? 0 : land.OutsideCells(mask);
            return now > 0 && now > land.OutsideCells(old) ? RefuseBowl : null;
        }
    }
}
