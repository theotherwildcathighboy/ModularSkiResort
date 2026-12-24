// The city limits for our own tools: the map tiles the city has not bought. Vanilla refuses buildings, nets and areas there
// (Game.Areas/ValidationHelpers.cs, ExceedsCityLimits); our trails, bowls and terrain writes never pass that validation.
//   * A trail is judged by its corridor (spine and both walls), a bowl by its cells, a terrain write by its texels.
//   * An edit is refused only when it covers land outside the city that the trail did not cover before: what a save holds there stays editable.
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

        /// <summary>An edit may reach this far (m) past the old corridor on land outside the city: the points stored to 1 cm and what the resampling of
        /// a section still moves (at most 0.3 m, see the engine notes). It counts per edit.</summary>
        public const float NewLandM = 0.5f;

        /// <summary>The largest step (m) between two samples of a corridor, along the trail and across it. Half a terrain texel.</summary>
        private const float SampleM = 2f;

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

        /// <summary>True when <paramref name="unowned"/> are the tiles of <paramref name="land"/> (null: none), in any order.</summary>
        public static bool SameTiles(CityLand land, IReadOnlyList<float2[]> unowned)
        {
            int n = 0;
            for (int i = 0; unowned != null && i < unowned.Count; i++)
            {
                if (unowned[i] == null || unowned[i].Length < 3)
                    continue;
                if (land == null || !land.Holds(unowned[i]))
                    return false;
                n++;
            }
            return n == (land == null ? 0 : land.Count);
        }

        private bool Holds(float2[] ring)
        {
            int2 g = CellOf(ring[0]);
            int c = g.y * GridN + g.x;
            for (int k = m_First[c]; k < m_First[c + 1]; k++)
            {
                float2[] own = m_Rings[m_Items[k]];
                bool same = own.Length == ring.Length;
                for (int i = 0; i < ring.Length && same; i++)
                    same = math.all(own[i] == ring[i]);
                if (same)
                    return true;
            }
            return false;
        }

        // ---- a trail's corridor

        /// <summary>True when a part of a trail's corridor lies outside the city.</summary>
        public bool AnyOutside(TrailShape s) => Reaches(s, null, null, false);

        /// <summary>True when the corridor of <paramref name="s"/> covers land outside the city that neither <paramref name="a"/> nor
        /// <paramref name="b"/> covers (both null: any land there). The corridor is sampled wall to wall. <paramref name="ends"/>: the old trails stop
        /// at their end points, else each end counts with the half circle around it. The points that s shares with the start of a and with the end of
        /// b (a alone: of a) are skipped, so an edit costs its own sections only.</summary>
        private bool Reaches(TrailShape s, TrailShape a, TrailShape b, bool ends)
        {
            int n = s == null ? 0 : s.Count, first = 0, last = n - 1;
            if (a != null)
            {
                while (first < n - 1 && first < a.Count - 1 && SamePoint(s, first, a, first) && SamePoint(s, first + 1, a, first + 1))
                    first++;
                TrailShape tail = b ?? a;
                int shift = tail.Count - n;
                while (last > first && last + shift > 0 && SamePoint(s, last, tail, last + shift) && SamePoint(s, last - 1, tail, last - 1 + shift))
                    last--;
            }
            int atA = 0, atB = 0;
            for (int i = first; i < last; i++)
            {
                float2 p = s.Pos[i], q = s.Pos[i + 1];
                float wide = math.max(s.Width[i], s.Width[i + 1]), len = math.distance(p, q);
                if (!(len > 1e-3f) || !Touches(math.min(p, q) - 0.5f * wide, math.max(p, q) + 0.5f * wide))
                    continue;
                float2 side = new float2(p.y - q.y, q.x - p.x) / len;
                int along = math.max(1, (int)math.ceil(len / SampleM)), across = 2 * math.max(1, (int)math.ceil(0.5f * wide / SampleM));
                for (int j = 0; j <= along; j++)
                {
                    float f = (float)j / along, w = math.lerp(s.Width[i], s.Width[i + 1], f);
                    float2 mid = math.lerp(p, q, f);
                    for (int k = 0; k <= across; k++)
                    {
                        float2 at = mid + side * (w * ((float)k / across - 0.5f));
                        if (Outside(at) && !Covered(a, at, mid, ends, ref atA) && !Covered(b, at, mid, ends, ref atB))
                            return true;
                    }
                }
            }
            return false;
        }

        private static bool SamePoint(TrailShape s, int i, TrailShape o, int k) => math.all(s.Pos[i] == o.Pos[k]) && s.Width[i] == o.Width[k];

        /// <summary>True when the corridor of <paramref name="o"/> covers <paramref name="at"/>, to NewLandM. <paramref name="mid"/> is the spine point of
        /// the sample's cross-section. <paramref name="hint"/> is the segment that covered the last sample: it is asked first.</summary>
        private static bool Covered(TrailShape o, float2 at, float2 mid, bool ends, ref int hint)
        {
            int n = o == null ? 0 : o.Count;
            bool near = hint + 1 < n && Near(o, hint, at);
            for (int i = 0; i + 1 < n && !near; i++)
                if (Near(o, i, at))
                {
                    near = true;
                    hint = i;
                }
            return near && (!ends || !PastEnd(o, mid, out float2 end, out float2 dir) || math.dot(at - end, dir) <= NewLandM || InSegments(o, at));
        }

        /// <summary>Segment i with the round joints at its ends, or the chord from point i over the next one: a resampled section cuts the inside of a
        /// bend, and the chord covers that cut.</summary>
        private static bool Near(TrailShape o, int i, float2 at) =>
            Beyond(at, o.Pos[i], o.Pos[i + 1], 0.5f * o.Width[i], 0.5f * o.Width[i + 1]) <= NewLandM ||
            (i + 2 < o.Count && Beyond(at, o.Pos[i], o.Pos[i + 2], 0.5f * o.Width[i], 0.5f * o.Width[i + 2]) <= NewLandM);

        /// <summary>How far <paramref name="at"/> lies outside the circles along the segment p-q, their radius running from <paramref name="hp"/> to
        /// <paramref name="hq"/>. A narrowed trail lies inside the old trail's circles at every point: the spine moves by half of what the width
        /// loses. So a narrowing passes at any bend and any taper.</summary>
        private static float Beyond(float2 at, float2 p, float2 q, float hp, float hq)
        {
            float2 v = at - p, d = q - p;
            float len = math.length(d), slope = len > 1e-3f ? (hq - hp) / len : 1f;
            if (math.abs(slope) >= 1f)
                return math.min(math.length(v) - hp, math.distance(at, q) - hq);   // one end's circle holds the other
            d /= len;
            float x = math.dot(v, d), y = math.abs(v.x * d.y - v.y * d.x);
            float t = math.clamp(x + y * slope / math.sqrt(1f - slope * slope), 0f, len);
            return math.length(new float2(x - t, y)) - (hp + slope * t);
        }

        /// <summary>True when the spine point <paramref name="mid"/> lies past an end of the old trail: that end is the nearest point of the old spine,
        /// and mid is more than NewLandM in front of it. <paramref name="dir"/> points out of the trail.</summary>
        private static bool PastEnd(TrailShape o, float2 mid, out float2 end, out float2 dir)
        {
            int n = o.Count, at = -1;
            float best = float.MaxValue;
            for (int i = 0; i + 1 < n; i++)
            {
                float2 v = mid - o.Pos[i], d = o.Pos[i + 1] - o.Pos[i];
                float t = math.saturate(math.dot(v, d) / math.max(1e-6f, math.lengthsq(d))), far = math.lengthsq(v - d * t);
                if (far >= best)
                    continue;
                best = far;
                at = i == 0 && t <= 0f ? 0 : i == n - 2 && t >= 1f ? n - 1 : -1;
            }
            end = dir = float2.zero;
            if (at < 0)
                return false;
            end = o.Pos[at];
            dir = end - o.Pos[at == 0 ? 1 : n - 2];
            float len = math.length(dir);
            if (!(len > 1e-3f))
                return false;
            dir /= len;
            return math.dot(mid - end, dir) > NewLandM;
        }

        /// <summary>True when a segment of the trail covers the point without the round joints, to NewLandM.</summary>
        private static bool InSegments(TrailShape o, float2 at)
        {
            for (int i = 0; i + 1 < o.Count; i++)
            {
                float2 v = at - o.Pos[i], d = o.Pos[i + 1] - o.Pos[i];
                float len = math.length(d);
                if (!(len > 1e-3f))
                    continue;
                d /= len;
                float x = math.dot(v, d);
                if (x >= -NewLandM && x <= len + NewLandM &&
                    math.abs(v.x * d.y - v.y * d.x) <= 0.5f * math.lerp(o.Width[i], o.Width[i + 1], math.saturate(x / len)) + NewLandM)
                    return true;
            }
            return false;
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

        /// <summary>RefuseTrail for a new trail with any part outside the city, and for an edit of <paramref name="old"/> that covers land there that
        /// old does not cover. Called after TrailRules.Refusal (the shape is finite).</summary>
        public static string Refusal(CityLand land, TrailShape s, TrailShape old = null)
        {
            if (land == null || s == null || s.Count < 2)
                return null;
            // a longer trail: only then the half circle at the old end is new land (a narrowed end moves sideways and turns inside it)
            bool longer = old != null && old.Count >= 2 &&
                          ((PastEnd(old, s.Pos[0], out float2 top, out float2 _) && math.all(top == old.Pos[0])) ||
                           (PastEnd(old, s.Pos[s.Count - 1], out float2 bottom, out float2 _) && math.all(bottom == old.Pos[old.Count - 1])));
            return land.Reaches(s, old, null, longer) ? RefuseTrail : null;
        }

        /// <summary>The same for the join of two trails into one: what one of them covers already is no new land. Two ends within SlackM count with
        /// their half circles, because they rarely have the same width. A wider gap outside the city is new land.</summary>
        public static string JoinRefusal(CityLand land, TrailShape joined, TrailShape a, TrailShape b) =>
            land != null && land.Reaches(joined, a, b, math.distance(a.Pos[a.Count - 1], b.Pos[0]) > SlackM) ? RefuseTrail : null;

        /// <summary>RefuseBowl for a bowl with more cells outside the city than <paramref name="old"/> (null: a new bowl).</summary>
        public static string BowlRefusal(CityLand land, CoverageMask mask, CoverageMask old)
        {
            int now = land == null ? 0 : land.OutsideCells(mask);
            return now > 0 && now > land.OutsideCells(old) ? RefuseBowl : null;
        }
    }
}
