// SnowcatSpace: everything solid that a snowcat can meet in one night, in a grid, and the way around it off the trails. Pure
// (Unity.Mathematics only), tests/TrailBatch runs it headless (TB-SC).
// SnowcatThing turns one prop into the boxes that stand in a machine's way: the legs of a mast, not its lamps high above.
// SnowcatLane keeps the machines clear on the trails. No result depends on the order in which the boxes come.
// Engine notes: EngineNotes/SnowcatNight.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A halfpipe that stands: from its top at Origin down along Axis. A machine fits on its flat, between the walls.</summary>
    internal struct SnowcatPipe
    {
        public float2 Origin, Axis;
        public float LengthM, WidthM;

        /// <summary>The wall begins 3 m from the middle (park_features.py, half_flat) and is 3 cm high here: a track passes it.</summary>
        public const float WallFromM = 3.6f;

        public SnowcatBox Wall(int side)
        {
            float half = 0.5f * (0.5f * WidthM - WallFromM);
            var left = new float2(-Axis.y, Axis.x);
            return new SnowcatBox { Center = Origin + 0.5f * LengthM * Axis + side * (WallFromM + half) * left, Axis = Axis, Half = new float2(0.5f * LengthM, half) };
        }
    }

    /// <summary>Which part of a prop a machine can touch.</summary>
    internal static class SnowcatThing
    {
        /// <summary>The cab of SkiGroomerA is 3.03 m high (footprint_author_m); a thing that begins higher than this is driven under.</summary>
        public const float UnderM = 3.4f;

        /// <summary>Flatter things (a mat, a plate in the ground) are driven over.</summary>
        public const float FlatM = 0.35f;

        /// <summary>A tree is its trunk and the inner half of its crown, no less and no more than this (m).</summary>
        public const float TreeMinM = 0.5f, TreeMaxM = 1.5f;

        public static SnowcatBox Tree(float2 trunk, float crownM)
        {
            float r = math.clamp(0.5f * crownM, TreeMinM, TreeMaxM);
            return new SnowcatBox { Center = trunk, Axis = new float2(1f, 0f), Half = new float2(r, r) };
        }

        /// <summary>The boxes of one prop, 0 to 2. <paramref name="min"/>, <paramref name="max"/>: its bounds; <paramref name="leg"/>: the
        /// size of its legs (y = how high the rest begins, 0 = no legs); <paramref name="legAt"/>: two legs stand this far beside the middle
        /// (0 = one); <paramref name="overGroundM"/>: its origin over the ground.</summary>
        public static int Boxes(float3 min, float3 max, float3 leg, float2 legAt, float2 at, float2 right, float overGroundM, out SnowcatBox a, out SnowcatBox b)
        {
            a = b = default;
            if (!math.all(math.isfinite(min + max)) || max.y + overGroundM < FlatM || min.y + overGroundM > UnderM)
                return 0;
            float2 fwd = new float2(-right.y, right.x);
            if (leg.y > 0f && leg.y + overGroundM >= UnderM)
            {
                a = b = new SnowcatBox { Center = at + legAt.x * right + legAt.y * fwd, Axis = right, Half = 0.5f * leg.xz };
                b.Center = at - legAt.x * right - legAt.y * fwd;
                return math.any(legAt != 0f) ? 2 : 1;
            }
            float2 c = 0.5f * (min.xz + max.xz);
            a = new SnowcatBox { Center = at + c.x * right + c.y * fwd, Axis = right, Half = 0.5f * (max.xz - min.xz) };
            return 1;
        }
    }

    internal sealed class SnowcatSpace
    {
        private const float CellM = 16f;

        /// <summary>The way off the trails: the squares it is searched in, and how far around the straight line.</summary>
        private const float WayCellM = 2f;
        public const float WayPadM = 24f;
        private const int WayMaxCells = 220;

        /// <summary>It would rather keep this much more away: the machine cuts the corners of its line.</summary>
        private const float WideM = 1.4f;

        private const float BlockedCost = 40f, NearCost = 2.5f;

        private readonly List<SnowcatBox> m_Boxes = new List<SnowcatBox>();
        private readonly List<bool> m_Zone = new List<bool>();
        private readonly List<int> m_Seen = new List<int>();
        private readonly Dictionary<int2, int> m_First = new Dictionary<int2, int>();
        private readonly List<int2> m_Chain = new List<int2>();   // the box, the next entry of its cell
        private int m_Query;

        public int Count => m_Boxes.Count;

        public SnowcatBox this[int i] => m_Boxes[i];

        /// <summary>Adds a box; a zone (a shed with its parking places) counts for the ways, never as a touch.</summary>
        public void Add(in SnowcatBox b, bool zone = false)
        {
            if (!math.all(math.isfinite(b.Center + b.Half + b.Axis)))
                return;
            int i = m_Boxes.Count;
            m_Boxes.Add(b);
            m_Zone.Add(zone);
            m_Seen.Add(0);
            float2 r = Reach(b);
            int2 lo = (int2)math.floor((b.Center - r) / CellM), hi = (int2)math.floor((b.Center + r) / CellM);
            for (int x = lo.x; x <= hi.x; x++)
                for (int y = lo.y; y <= hi.y; y++)
                {
                    var c = new int2(x, y);
                    m_Chain.Add(new int2(i, m_First.TryGetValue(c, out int next) ? next : -1));
                    m_First[c] = m_Chain.Count - 1;
                }
        }

        /// <summary>Half the box's extent along x and z.</summary>
        public static float2 Reach(in SnowcatBox b) => new float2(math.abs(b.Axis.x) * b.Half.x + math.abs(b.Axis.y) * b.Half.y,
                                                                  math.abs(b.Axis.y) * b.Half.x + math.abs(b.Axis.x) * b.Half.y);

        /// <summary>The boxes that may reach into the rectangle.</summary>
        public void Near(float2 lo, float2 hi, List<int> into)
        {
            into.Clear();
            m_Query++;
            int2 a = (int2)math.floor(lo / CellM), b = (int2)math.floor(hi / CellM);
            for (int x = a.x; x <= b.x; x++)
                for (int y = a.y; y <= b.y; y++)
                {
                    if (!m_First.TryGetValue(new int2(x, y), out int k))
                        continue;
                    for (; k >= 0; k = m_Chain[k].y)
                    {
                        int i = m_Chain[k].x;
                        if (m_Seen[i] == m_Query)
                            continue;
                        m_Seen[i] = m_Query;
                        SnowcatBox box = m_Boxes[i];
                        float2 r = Reach(box);
                        if (math.all(box.Center + r > lo) && math.all(box.Center - r < hi))
                            into.Add(i);
                    }
                }
        }

        private readonly List<int> m_Found = new List<int>();

        /// <summary>The rectangle overlaps a box.</summary>
        public bool Hits(in SnowcatBox rect, bool zones)
        {
            float2 r = Reach(rect);
            Near(rect.Center - r, rect.Center + r, m_Found);
            foreach (int i in m_Found)
                if ((zones || !m_Zone[i]) && Overlap(rect, m_Boxes[i]))
                    return true;
            return false;
        }

        /// <summary>The machine's outline (blade included), grown by <paramref name="keep"/>.</summary>
        public static SnowcatBox Outline(float2 at, float yaw, float keep) => new SnowcatBox
        {
            Center = at, Axis = SnowcatTrace.Dir(yaw), Half = new float2(SnowcatNight.HalfLengthM + keep, SnowcatNight.HalfWidthM + keep),
        };

        public bool Holds(float2 p, float grow)
        {
            Near(p - grow, p + grow, m_Found);
            foreach (int i in m_Found)
                if (m_Boxes[i].Holds(p, grow))
                    return true;
            return false;
        }

        public bool Free(float2 a, float2 b, float keep)
        {
            Near(math.min(a, b) - keep, math.max(a, b) + keep, m_Found);
            foreach (int i in m_Found)
                if (m_Boxes[i].Crosses(a, b, keep))
                    return false;
            return true;
        }

        public static bool Overlap(in SnowcatBox p, in SnowcatBox q)
        {
            float2 d = q.Center - p.Center, py = new float2(-p.Axis.y, p.Axis.x), qy = new float2(-q.Axis.y, q.Axis.x);
            float xx = math.abs(math.dot(p.Axis, q.Axis)), xy = math.abs(math.dot(p.Axis, qy));   // yy = xx, yx = xy in the plane
            return math.abs(math.dot(d, p.Axis)) < p.Half.x + q.Half.x * xx + q.Half.y * xy && math.abs(math.dot(d, py)) < p.Half.y + q.Half.x * xy + q.Half.y * xx &&
                   math.abs(math.dot(d, q.Axis)) < q.Half.x + p.Half.x * xx + p.Half.y * xy && math.abs(math.dot(d, qy)) < q.Half.y + p.Half.x * xy + p.Half.y * xx;
        }

        // ---------------------------------------------------------------------------------------- off the trails

        private readonly List<int> m_Around = new List<int>();
        private float[] m_Cost = new float[0], m_Dist = new float[0];
        private int[] m_Before = new int[0];
        private readonly List<KeyValuePair<float, int>> m_Heap = new List<KeyValuePair<float, int>>();

        /// <summary>Adds the way from the line's end to a point, around what stands between them: straight when that is free, else the
        /// cheapest way over small squares, pulled tight. Through a closed place it takes the shortest way.</summary>
        public IEnumerable<int> Way(List<float2> line, float2 to, float keep)
        {
            float2 from = line[line.Count - 1];
            if (math.distancesq(from, to) < 1f)
                yield break;
            if (Free(from, to, keep))
            {
                AddTo(line, to);
                yield break;
            }
            float2 lo = math.min(from, to) - WayPadM, size = math.max(from, to) + WayPadM - lo;
            float cell = math.max(WayCellM, math.cmax(size) / WayMaxCells);
            int2 n = (int2)math.ceil(size / cell) + 1;
            int all = n.x * n.y;
            if (m_Cost.Length < all)
            {
                m_Cost = new float[all];
                m_Dist = new float[all];
                m_Before = new int[all];
            }
            for (int i = 0; i < all; i++)
            {
                m_Cost[i] = 1f;
                m_Dist[i] = float.PositiveInfinity;
            }
            yield return 0;
            Near(lo - keep - WideM, lo + size + keep + WideM, m_Around);
            for (int k = 0; k < m_Around.Count; k++)
            {
                SnowcatBox b = m_Boxes[m_Around[k]];
                float2 r = Reach(b) + 1.5f * (keep + WideM);
                int2 a = math.max(0, (int2)math.ceil((b.Center - r - lo) / cell)), z = math.min(n - 1, (int2)math.floor((b.Center + r - lo) / cell));
                for (int y = a.y; y <= z.y; y++)
                    for (int x = a.x; x <= z.x; x++)
                    {
                        float2 p = lo + cell * new float2(x, y);
                        int i = y * n.x + x;
                        if (m_Cost[i] < NearCost && b.Holds(p, keep + WideM))
                            m_Cost[i] = NearCost;
                        if (m_Cost[i] < BlockedCost && b.Holds(p, keep))
                            m_Cost[i] = BlockedCost;
                    }
                if (k % 24 == 23)
                    yield return k;
            }
            yield return 0;
            int2 s2 = (int2)math.round((from - lo) / cell), t2 = (int2)math.round((to - lo) / cell);
            int start = s2.y * n.x + s2.x, goal = t2.y * n.x + t2.x, popped = 0;
            float Left(int i)
            {
                int2 d = math.abs(new int2(i % n.x, i / n.x) - t2);
                return cell * (math.cmax(d) + 0.41421f * math.cmin(d));
            }
            m_Heap.Clear();
            m_Dist[start] = 0f;
            m_Before[start] = -1;
            Push(Left(start), start);
            while (m_Heap.Count > 0)
            {
                KeyValuePair<float, int> top = Pop();
                int at = top.Value;
                if (at == goal)
                    break;
                if (top.Key > m_Dist[at] + Left(at) + 1e-3f)
                    continue;
                int ax = at % n.x, ay = at / n.x;
                for (int k = 0; k < 9; k++)
                {
                    int x = ax + k % 3 - 1, y = ay + k / 3 - 1;
                    if (k == 4 || x < 0 || y < 0 || x >= n.x || y >= n.y)
                        continue;
                    int i = y * n.x + x;
                    float d = m_Dist[at] + cell * (k % 2 == 0 ? 1.41421f : 1f) * 0.5f * (m_Cost[at] + m_Cost[i]);
                    if (!(d < m_Dist[i] - 1e-4f))
                        continue;
                    m_Dist[i] = d;
                    m_Before[i] = at;
                    Push(d + Left(i), i);
                }
                if (++popped % 128 == 0)
                    yield return popped;
            }
            var way = new List<float2> { to };
            for (int i = m_Before[goal]; i >= 0 && i != start; i = m_Before[i])
                way.Add(lo + cell * new float2(i % n.x, i / n.x));
            way.Add(from);
            way.Reverse();
            yield return 0;
            for (int i = 0; i < way.Count - 1;)
            {
                int next = Farthest(way, i, keep + WideM);
                if (next == i + 1)
                    next = Farthest(way, i, keep);
                AddTo(line, way[next]);
                i = next;
                yield return i;
            }
        }

        /// <summary>The farthest point of the way that is reached straight, at least the next one.</summary>
        private int Farthest(List<float2> way, int i, float keep)
        {
            int lo = i + 1, step = 1;
            while (lo + step < way.Count && Free(way[i], way[lo + step], keep))
            {
                lo += step;
                step *= 2;
            }
            for (step /= 2; step > 0; step /= 2)
                if (lo + step < way.Count && Free(way[i], way[lo + step], keep))
                    lo += step;
            return lo;
        }

        public static void AddTo(List<float2> line, float2 to)
        {
            float2 from = line[line.Count - 1];
            int n = math.max(1, (int)math.ceil(math.distance(from, to) / 4f));
            for (int i = 1; i <= n; i++)
                line.Add(math.lerp(from, to, (float)i / n));
        }

        private static bool Less(KeyValuePair<float, int> a, KeyValuePair<float, int> b) => a.Key < b.Key || (a.Key == b.Key && a.Value < b.Value);

        private void Push(float key, int node)
        {
            m_Heap.Add(new KeyValuePair<float, int>(key, node));
            for (int i = m_Heap.Count - 1; i > 0 && Less(m_Heap[i], m_Heap[(i - 1) >> 1]); i = (i - 1) >> 1)
                (m_Heap[i], m_Heap[(i - 1) >> 1]) = (m_Heap[(i - 1) >> 1], m_Heap[i]);
        }

        private KeyValuePair<float, int> Pop()
        {
            KeyValuePair<float, int> top = m_Heap[0];
            int last = m_Heap.Count - 1;
            m_Heap[0] = m_Heap[last];
            m_Heap.RemoveAt(last);
            for (int i = 0; ;)
            {
                int k = 2 * i + 1;
                if (k >= last)
                    return top;
                if (k + 1 < last && Less(m_Heap[k + 1], m_Heap[k]))
                    k++;
                if (!Less(m_Heap[k], m_Heap[i]))
                    return top;
                (m_Heap[i], m_Heap[k]) = (m_Heap[k], m_Heap[i]);
                i = k;
            }
        }
    }
}
