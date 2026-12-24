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

        /// <summary>The sample pitch over a corridor (m).</summary>
        public const float SampleM = 2f;

        private const int GridN = 32;

        private readonly float2[][] m_Rings;
        private readonly float2[] m_Lo, m_Hi;
        private readonly bool[] m_Box;          // the ring is its own bounds (the vanilla tiles)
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
            if (m_Box[t] && math.all(p - m_Lo[t] >= SlackM) && math.all(m_Hi[t] - p > SlackM))
                return true;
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

        /// <summary>The corridor area of a trail outside the city (m2, sampled).</summary>
        public double OutsideM2(TrailShape s) => Corridor(s, false);

        /// <summary>True when any part of a trail's corridor lies outside the city.</summary>
        public bool AnyOutside(TrailShape s) => Corridor(s, true) > 0.0;

        /// <summary>The corridor sampled segment by segment, from wall to wall and with both segment ends: a segment an edit leaves alone gives
        /// the same area before and after. <paramref name="any"/>: stops at the first sample outside.</summary>
        private double Corridor(TrailShape s, bool any)
        {
            double sum = 0.0;
            int n = s == null ? 0 : s.Count;
            for (int i = 0; i + 1 < n; i++)
            {
                float2 a = s.Pos[i], b = s.Pos[i + 1], d = b - a;
                float ha = 0.5f * s.Width[i], hb = 0.5f * s.Width[i + 1], h = math.max(ha, hb), len = math.length(d);
                if (!(len > 1e-3f) || !Touches(math.min(a, b) - h, math.max(a, b) + h))
                    continue;
                float2 side = new float2(-d.y, d.x) / len;
                int nu = math.max(1, (int)math.ceil(len / SampleM)), nv = math.max(2, (int)math.ceil(2f * h / SampleM));
                double seg = 0.0;
                for (int u = 0; u <= nu; u++)
                {
                    float at = (float)u / nu, half = math.lerp(ha, hb, at);
                    float2 p = math.lerp(a, b, at);
                    for (int v = 0; v <= nv; v++)
                    {
                        if (!Outside(p + side * (half * (2f * v / nv - 1f))))
                            continue;
                        if (any)
                            return 1.0;
                        seg += (u == 0 || u == nu ? 0.5 : 1.0) * (v == 0 || v == nv ? 0.5 : 1.0) * half;
                    }
                }
                sum += seg * 2.0 * len / ((double)nu * nv);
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
            if (land == null || !land.AnyOutside(s))
                return null;
            return old != null && NoMore(land.OutsideM2(s), land.OutsideM2(old), Widest(old)) ? null : RefuseTrail;
        }

        /// <summary>The same for the join of two trails into one: what both had outside the city before counts.</summary>
        public static string JoinRefusal(CityLand land, TrailShape joined, TrailShape a, TrailShape b)
        {
            if (land == null || !land.AnyOutside(joined))
                return null;
            return NoMore(land.OutsideM2(joined), land.OutsideM2(a) + land.OutsideM2(b), math.max(Widest(a), Widest(b))) ? null : RefuseTrail;
        }

        /// <summary>A node put into a segment moves the samples, so where a trail already crosses the border its area may read one sample row
        /// more. A trail that was all inside has no such allowance.</summary>
        private static bool NoMore(double now, double before, float widthM) => before > 0.0 && now <= before + SampleM * widthM;

        private static float Widest(TrailShape s)
        {
            float w = 0f;
            for (int i = 0; s != null && i < s.Count; i++)
                w = math.max(w, s.Width[i]);
            return w;
        }

        /// <summary>RefuseBowl for a bowl with more cells outside the city than <paramref name="old"/> (null: a new bowl).</summary>
        public static string BowlRefusal(CityLand land, CoverageMask mask, CoverageMask old)
        {
            int now = land == null ? 0 : land.OutsideCells(mask);
            return now > 0 && now > land.OutsideCells(old) ? RefuseBowl : null;
        }
    }
}
