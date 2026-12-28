// The suggested line of the trail tool: from a start down to the rim of a circle, no steeper along the line than a rating allows. Pure: a
// shortest path over a height lattice with the direction in the state, so a turn has a price. The found path is smoothed like a stroke
// (TrailRules.Smooth) and rated together with the stroke before it (TrailRules.Profile). One that rates too hard is searched again in the
// next pass (Passes). A line up from the start is the same search on the heights turned over.
// One solver per worker: it keeps its arrays. No Unity engine calls.
// Engine notes: EngineNotes/TrailStrokeToolSystem.Guide.md. Tests: tests/TrailBatch/TrailGuide.cs (TB-GL*).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What one search reads. The lattice has to cover the circle and TrailGuideRules.PadNodes more nodes on each side.</summary>
    public sealed class TrailGuideInput
    {
        /// <summary>The place of node (0, 0); node (i, j) is at index j * Nx + i, StepM apart.</summary>
        public float2 Origin;
        public int Nx, Nz;
        /// <summary>Ground heights; NaN = no ground known there, no way through.</summary>
        public float[] H;
        /// <summary>The ground between the nodes for the rating of the found line; null: the lattice.</summary>
        public Func<float2, float> Ground;
        /// <summary>TrailGuideRules.Free, Closed (water, the land outside the city, a major road), Lot and Beside (the trail's half width around
        /// a lot), or Station (a lift station's lot, free close to the start).</summary>
        public byte[] Flags;
        public float2 Start;
        /// <summary>The direction the stroke has at its end (unit), or zero: no stroke yet.</summary>
        public float2 Ahead;
        /// <summary>The direction from the start to the end of the line that is shown now (unit), or zero.</summary>
        public float2 Shown;
        /// <summary>The line goes up from the start.</summary>
        public bool Up;
        /// <summary>The stroke before the start (TrailGuideRules.Tail), or null: the line is rated together with it.</summary>
        public float2[] Stroke;
        /// <summary>The line continues another one: its first step turns no more than any other.</summary>
        public bool Onward;
        public float RadiusM = TrailGuideRules.RadiusM, WidthM = 30f;
        public SlopeBand Target;
    }

    public sealed class TrailGuideLine
    {
        /// <summary>The line from the start, or null.</summary>
        public float2[] Pos;
        /// <summary>The ground goes down (up), and no way inside the circle keeps the rating's limits: the player should know. False when only
        /// the search gave up: its turns, its first direction and its length have limits, too.</summary>
        public bool NoWay;
        /// <summary>No line, because the stroke is past the rating already.</summary>
        public bool Past;
        public SlopeBand Band;
        public float LengthM, DropM;
        /// <summary>Searches it took, and the states they looked at.</summary>
        public int Tries, States;
    }

    public static class TrailGuideRules
    {
        public const byte Free = 0, Closed = 1, Lot = 2, Station = 3, Beside = 4;
        public const float StepM = 7f;
        /// <summary>The circle of the Slope colors (SkiSlopeOverlaySystem.Tuning.RadiusM).</summary>
        public const float RadiusM = 300f;
        public const int PadNodes = 4;
        /// <summary>The passes of a search, first to last: the share of the rating's limits, and whether an edge may be as steep as the P
        /// limit. The first ones leave room for a hand that misses the line by some meters.</summary>
        internal static readonly (float Share, bool Steep)[] Passes = { (0.8f, false), (0.9f, false), (0.8f, true), (0.9f, true), (0.7f, true), (0.6f, true) };
        /// <summary>A part of a line keeps this share of the S limit: its last bend is smoothed another way when the trail ends there.</summary>
        public const float EarlyShare = 0.96f;
        /// <summary>The price of a drop past the S limit, in lengths of the way that drop would need.</summary>
        public const float SteepCost = 6f;
        /// <summary>Real ground is rough: a part of an edge (about 7 m) may be this much steeper than the P limit, which counts over 30 m.</summary>
        public const float RoughShare = 1.5f;
        /// <summary>Ground steeper than this over 14 m is a cliff, and so is a step of CliffStepM from a node to the next (rough ground on a
        /// black face has steps of 7 m): no trail across it.</summary>
        public const float CliffGrade = 1f, CliffStepM = 9f;
        /// <summary>An edge climbs at most at this grade, and a meter up costs as much as this many meters of way.</summary>
        public const float ClimbGrade = 0.08f, ClimbCost = 30f;
        /// <summary>The price of one direction step (about 11 degrees) in a turn (m). It grows with the square of the steps. No turn is
        /// sharper than MaxTurnSteps.</summary>
        public const float TurnCost = 1.5f;
        public const int MaxTurnSteps = 3;
        /// <summary>The price per direction step between the stroke's direction and the line's first one (m), up to a right angle.</summary>
        public const float LeaveCost = 4f;
        /// <summary>A lift station's lot this near to the start is no obstacle: lines start there.</summary>
        public const float LotFreeM = 35f;
        /// <summary>A line gains at least this much height (m); ground this far below makes "no line" worth a word.</summary>
        public const float MinDropM = 8f, NoWayDropM = 20f;
        /// <summary>The way that is shown stays, unless another one is this much better.</summary>
        public const float KeepShare = 1.1f;
        /// <summary>Longer than this many radii is no suggestion.</summary>
        public const float MaxCostRadii = 5f;

        /// <summary>The end of a way that counts for a line after it: back until the way was RatingBandRules.DropM higher (going up: lower), and
        /// at least two lengths of P. No stretch that rates the way and the line together begins before that.</summary>
        public static float2[] Tail(float2[] way, Func<float2, float> ground, bool up)
        {
            if (way == null || way.Length < 2)
                return way;
            int from = way.Length - 1;
            float end = ground(way[from]), len = 0f;
            for (; from > 0; from--)
            {
                float higher = (ground(way[from]) - end) * (up ? -1f : 1f);
                if (higher >= RatingBandRules.DropM && len >= 2f * RatingBandRules.PitchM)
                    break;
                len += math.distance(way[from], way[from - 1]);
            }
            var tail = new float2[way.Length - from];
            Array.Copy(way, from, tail, 0, tail.Length);
            return tail;
        }

        /// <summary>Nodes per side of the lattice around a start.</summary>
        public static int WindowNodes(float radiusM) => 2 * ((int)math.ceil(radiusM / StepM) + PadNodes) + 1;

        /// <summary>The lattice of a start. Its nodes stand on fixed places of the world, so a line does not shiver as the start moves.</summary>
        public static void Window(TrailGuideInput q)
        {
            q.Nx = q.Nz = WindowNodes(q.RadiusM);
            q.Origin = (math.round(q.Start / StepM) - (q.Nx - 1) / 2) * StepM;
        }

        /// <summary>Marks lots with the trail's half width around them, major roads and the land outside the city in the flags.</summary>
        public static void Mark(TrailGuideInput q, IReadOnlyList<TrailLot> lots, IReadOnlyList<float2[]> roads, CityLand land)
        {
            float half = 0.5f * q.WidthM;
            for (int k = 0; lots != null && k < lots.Count; k++)
            {
                TrailLot lot = lots[k];
                float2 reach = lot.Half + half;
                float2 box = math.abs(lot.Right) * reach.x + math.abs(lot.Forward) * reach.y;
                Cells(q, lot.Center - box, lot.Center + box, (node, p) =>
                {
                    float2 d = p - lot.Center;
                    float2 at = math.abs(new float2(math.dot(d, lot.Right), math.dot(d, lot.Forward)));
                    if (math.any(at > reach) || q.Flags[node] == Closed || q.Flags[node] == Lot)
                        return;
                    if (!lot.Station && math.all(at <= lot.Half))
                        q.Flags[node] = Lot;
                    else if (!lot.Station)
                        q.Flags[node] = Beside;
                    else if (q.Flags[node] == Free)
                        q.Flags[node] = Station;
                });
            }
            for (int r = 0; roads != null && r < roads.Count; r++)
                for (int i = 1; i < roads[r].Length; i++)
                {
                    // one node to each side: the search widens closed ground by half the trail
                    float2 a = roads[r][i - 1], ab = roads[r][i] - a;
                    float len2 = math.max(math.lengthsq(ab), 1e-6f);
                    Cells(q, math.min(a, a + ab) - StepM, math.max(a, a + ab) + StepM, (node, p) =>
                    {
                        if (math.distancesq(p, a + ab * math.saturate(math.dot(p - a, ab) / len2)) <= StepM * StepM)
                            q.Flags[node] = Closed;
                    });
                }
            if (land != null && land.Touches(q.Origin, q.Origin + new float2(q.Nx, q.Nz) * StepM))
                Cells(q, q.Origin, q.Origin + new float2(q.Nx, q.Nz) * StepM, (node, p) =>
                {
                    if (land.Outside(p))
                        q.Flags[node] = Closed;
                });
        }

        private static void Cells(TrailGuideInput q, float2 lo, float2 hi, Action<int, float2> each)
        {
            int2 a = math.max((int2)math.ceil((lo - q.Origin) / StepM), 0), b = math.min((int2)math.floor((hi - q.Origin) / StepM), new int2(q.Nx - 1, q.Nz - 1));
            for (int j = a.y; j <= b.y; j++)
                for (int i = a.x; i <= b.x; i++)
                    each(j * q.Nx + i, q.Origin + new float2(i, j) * StepM);
        }
    }

    /// <summary>The search with its arrays. One thread at a time.</summary>
    public sealed class TrailGuideSolver
    {
        private const int Headings = 32;
        private static readonly int2[] s_Off = new int2[Headings];
        private static readonly float[] s_Len = new float[Headings];
        private static readonly int[] s_Parts = new int[Headings];

        private float[] m_Cost = new float[0], m_H = new float[0];
        private int[] m_From = new int[0];
        private byte[] m_Closed = new byte[0];
        private float[] m_Edge = new float[0];   // per node and heading: 0 not seen, < 0 no way, else its cost
        private readonly List<int> m_Entries = new List<int>(), m_Next = new List<int>();
        private int[] m_Head = new int[0];

        static TrailGuideSolver()
        {
            var all = new List<int2>();
            for (int z = -3; z <= 3; z++)
                for (int x = -3; x <= 3; x++)
                    if (Gcd(math.abs(x), math.abs(z)) == 1)
                        all.Add(new int2(x, z));
            all.Sort((a, b) => math.atan2((float)a.y, a.x).CompareTo(math.atan2((float)b.y, b.x)));
            for (int k = 0; k < Headings; k++)
            {
                s_Off[k] = all[k];
                float nodes = math.length((float2)all[k]);
                s_Len[k] = nodes * TrailGuideRules.StepM;
                s_Parts[k] = math.max(1, (int)math.round(nodes));
            }
        }

        private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

        /// <summary>Steps from heading a to b around the circle, signed.</summary>
        private static int Turn(int a, int b)
        {
            int d = (b - a + Headings) % Headings;
            return d > Headings / 2 ? d - Headings : d;
        }

        public TrailGuideLine Solve(TrailGuideInput q)
        {
            var line = new TrailGuideLine();
            if (q == null || q.H == null || q.Target < SlopeBand.Green || q.Target > SlopeBand.Black || q.Nx < 3 || q.Nz < 3)
                return line;
            int nodes = q.Nx * q.Nz;
            if (m_H.Length < nodes)
            {
                m_H = new float[nodes];
                m_Closed = new byte[nodes];
                m_Edge = new float[nodes * Headings];
                m_Cost = new float[nodes * Headings];
                m_From = new int[nodes * Headings];
            }
            // Up: the heights turned over, so "down" is the way of the search in both cases.
            for (int k = 0; k < nodes; k++)
                m_H[k] = q.Up ? -q.H[k] : q.H[k];
            int2 s = (int2)math.round((q.Start - q.Origin) / TrailGuideRules.StepM);
            if (s.x < 1 || s.y < 1 || s.x >= q.Nx - 1 || s.y >= q.Nz - 1)
                return line;
            int start = s.y * q.Nx + s.x;
            Close(q, s);
            if (float.IsNaN(m_H[start]) || (q.Flags != null && (q.Flags[start] == TrailGuideRules.Closed || q.Flags[start] == TrailGuideRules.Lot)))
                return line;
            Func<float2, float> ground = q.Ground ?? (p => HeightAt(q, p));
            line.Past = RatesPast(q.Stroke, null, q, ground, true);
            if (line.Past)
                return line;
            foreach ((float share, bool steep) in TrailGuideRules.Passes)
            {
                line.Tries++;
                int goal = Search(q, s, start, share, steep, line);
                if (goal >= 0 && Take(q, s, goal, ground, line))
                    return line;
            }
            line.NoWay = LowestNear(q, s) <= m_H[start] - TrailGuideRules.NoWayDropM && !Reachable(q, s, start);
            return line;
        }

        /// <summary>m_Closed: 2 = closed ground, cliffs and lots, 1 = half the trail's width around them, but not right at the start.</summary>
        private void Close(TrailGuideInput q, int2 s)
        {
            int nx = q.Nx, nz = q.Nz;
            for (int k = 0; k < nx * nz; k++)
            {
                byte f = q.Flags == null ? TrailGuideRules.Free : q.Flags[k];
                m_Closed[k] = (byte)(float.IsNaN(m_H[k]) || f == TrailGuideRules.Closed || Cliff(nx, nz, k) ? 2 : 0);
            }
            int r = Beside(q);
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                    if (m_Closed[j * nx + i] == 2)
                        for (int z = math.max(0, j - r); z <= math.min(nz - 1, j + r); z++)
                            for (int x = math.max(0, i - r); x <= math.min(nx - 1, i + r); x++)
                                if ((x - i) * (x - i) + (z - j) * (z - j) <= r * r && (x - s.x) * (x - s.x) + (z - s.y) * (z - s.y) > (r + 1) * (r + 1) &&
                                    m_Closed[z * nx + x] == 0)
                                    m_Closed[z * nx + x] = 1;
            // the lots have their own margin: the rectangles do not follow the lattice
            for (int k = 0; q.Flags != null && k < nx * nz; k++)
            {
                byte f = q.Flags[k];
                if (f < TrailGuideRules.Lot || m_Closed[k] == 2)
                    continue;
                int2 d = new int2(k % nx, k / nx) - s;
                float free = f == TrailGuideRules.Station ? TrailGuideRules.LotFreeM : (r + 1) * TrailGuideRules.StepM;
                if (f == TrailGuideRules.Lot)
                    m_Closed[k] = 2;
                else if (math.lengthsq(d) * TrailGuideRules.StepM * TrailGuideRules.StepM > free * free)
                    m_Closed[k] = 1;
            }
            m_Closed[s.y * nx + s.x] = 0;
        }

        /// <summary>Half the trail's width in nodes.</summary>
        private static int Beside(TrailGuideInput q) => (int)math.round(math.min(q.WidthM, 60f) * 0.5f / TrailGuideRules.StepM);

        private bool Cliff(int nx, int nz, int k)
        {
            int i = k % nx, j = k / nx;
            if (i < 1 || j < 1 || i >= nx - 1 || j >= nz - 1)
                return false;
            float gx = m_H[k + 1] - m_H[k - 1], gz = m_H[k + nx] - m_H[k - nx], over = 2f * TrailGuideRules.StepM * TrailGuideRules.CliffGrade;
            float step = math.max(math.max(math.abs(m_H[k + 1] - m_H[k]), math.abs(m_H[k - 1] - m_H[k])),
                                  math.max(math.abs(m_H[k + nx] - m_H[k]), math.abs(m_H[k - nx] - m_H[k])));
            return gx * gx + gz * gz > over * over || step > TrailGuideRules.CliffStepM;
        }

        /// <summary>The cost of the edge from a node along a heading, negative when there is no way. The heights between its ends are read
        /// between the nodes, so a long edge cannot jump over a step.</summary>
        private float Edge(TrailGuideInput q, int node, int h, float sLimit, float pLimit, bool steep)
        {
            int nx = q.Nx, i = node % nx, j = node / nx;
            int2 o = s_Off[h], e = new int2(i, j) + o;
            if (e.x < 0 || e.y < 0 || e.x >= nx || e.y >= q.Nz || m_Closed[e.y * nx + e.x] != 0)
                return -1f;
            float len = s_Len[h], a = m_H[node], b = m_H[e.y * nx + e.x], drop = a - b;
            if (drop > (steep ? pLimit : sLimit) * len || -drop > TrailGuideRules.ClimbGrade * len)
                return -1f;
            int parts = s_Parts[h];
            float part = len / parts, before = a, up = 0f;
            for (int k = 1; k <= parts; k++)
            {
                float at = b;
                if (k < parts)
                {
                    float2 p = new float2(i, j) + (float2)o * ((float)k / parts);
                    int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                    float fx = p.x - x, fz = p.y - z;
                    int c = z * nx + x, right = fx > 0f ? 1 : 0, below = fz > 0f ? nx : 0;
                    if (m_Closed[(int)math.round(p.y) * nx + (int)math.round(p.x)] != 0)
                        return -1f;
                    at = math.lerp(math.lerp(m_H[c], m_H[c + right], fx), math.lerp(m_H[c + below], m_H[c + below + right], fx), fz);
                    if (float.IsNaN(at))
                        return -1f;
                }
                if (before - at > TrailGuideRules.RoughShare * pLimit * part)
                    return -1f;
                up += math.max(0f, at - before);
                before = at;
            }
            return len + up * TrailGuideRules.ClimbCost + TrailGuideRules.SteepCost * math.max(0f, drop / sLimit - len);
        }

        /// <summary>The best end state, or -1.</summary>
        private int Search(TrailGuideInput q, int2 s, int start, float share, bool steep, TrailGuideLine line)
        {
            RatingBandRules.LimitsPast(q.Target, out float sLimit, out float pLimit);
            sLimit *= share;
            pLimit *= share;
            int nx = q.Nx, states = nx * q.Nz * Headings;
            for (int k = 0; k < states; k++)
                m_Cost[k] = float.PositiveInfinity;
            Array.Clear(m_Edge, 0, states);
            float maxCost = q.RadiusM * TrailGuideRules.MaxCostRadii;
            int buckets = (int)maxCost + 1;
            if (m_Head.Length < buckets)
                m_Head = new int[buckets];
            for (int k = 0; k < buckets; k++)
                m_Head[k] = -1;
            m_Entries.Clear();
            m_Next.Clear();

            bool ahead = math.lengthsq(q.Ahead) > 0.25f;
            for (int h = 0; h < Headings; h++)
            {
                float cost = 0f;
                if (ahead)
                {
                    float2 dir = math.normalize((float2)s_Off[h]);
                    float dot = math.clamp(math.dot(dir, math.normalize(q.Ahead)), -1f, 1f);
                    float turn = math.degrees(math.acos(dot)) / (360f / Headings);
                    if (dot < 0f || (q.Onward && turn > TrailGuideRules.MaxTurnSteps))
                        continue;
                    cost = TrailGuideRules.LeaveCost * turn;
                }
                Push(start * Headings + h, cost, -1, buckets);
            }

            float rim = q.RadiusM - 0.5f * TrailGuideRules.StepM, best = 0f, bestShown = 0f, valley = 0f;
            int goal = -1, goalShown = -1, valleyGoal = -1;
            for (int bucket = 0; bucket < buckets; bucket++)
                for (int entry = m_Head[bucket]; entry >= 0; entry = m_Next[entry])
                {
                    int state = m_Entries[entry];
                    float cost = m_Cost[state];
                    if ((int)cost != bucket)
                        continue;   // a cheaper way came later
                    line.States++;
                    int node = state / Headings, h = state % Headings;
                    float2 off = new float2(node % nx - s.x, node / nx - s.y) * TrailGuideRules.StepM;
                    float drop = m_H[start] - m_H[node];
                    if (math.lengthsq(off) >= rim * rim)
                    {
                        float score = drop >= TrailGuideRules.MinDropM ? drop / cost : 0f;
                        if (score > best)
                        {
                            best = score;
                            goal = state;
                        }
                        if (score > bestShown && math.dot(math.normalize(off), q.Shown) > 0.7f)
                        {
                            bestShown = score;
                            goalShown = state;
                        }
                        continue;
                    }
                    if (drop > math.max(TrailGuideRules.MinDropM, valley + 0.5f) && Bottom(q, node))
                    {
                        valley = drop;
                        valleyGoal = state;
                    }
                    for (int t = -TrailGuideRules.MaxTurnSteps; t <= TrailGuideRules.MaxTurnSteps; t++)
                    {
                        int next = (h + t + Headings) % Headings, slot = node * Headings + next;
                        float edge = m_Edge[slot];
                        if (edge == 0f)
                            m_Edge[slot] = edge = Edge(q, node, next, sLimit, pLimit, steep);
                        if (edge < 0f)
                            continue;
                        int2 o = s_Off[next];
                        Push((node + o.y * nx + o.x) * Headings + next, cost + edge + TrailGuideRules.TurnCost * t * t, state, buckets);
                    }
                }
            if (goalShown >= 0 && bestShown * TrailGuideRules.KeepShare >= best)
                return goalShown;
            return goal >= 0 ? goal : valleyGoal;
        }

        private void Push(int state, float cost, int from, int buckets)
        {
            if (!(cost < m_Cost[state]) || cost >= buckets - 1)
                return;
            m_Cost[state] = cost;
            m_From[state] = from;
            int bucket = (int)cost;
            m_Entries.Add(state);
            m_Next.Add(m_Head[bucket]);
            m_Head[bucket] = m_Entries.Count - 1;
        }

        /// <summary>Some way keeps the limits step by step, whatever its turns, its first direction and its length.</summary>
        private bool Reachable(TrailGuideInput q, int2 s, int start)
        {
            RatingBandRules.LimitsPast(q.Target, out float sLimit, out float pLimit);
            int nx = q.Nx, count = 1;
            float rim = q.RadiusM - 0.5f * TrailGuideRules.StepM;
            Array.Clear(m_Edge, 0, nx * q.Nz);   // 1 = seen
            m_From[0] = start;                   // the queue
            m_Edge[start] = 1f;
            for (int k = 0; k < count; k++)
            {
                int node = m_From[k];
                bool low = m_H[start] - m_H[node] >= TrailGuideRules.MinDropM;
                bool outside = math.lengthsq(new float2(node % nx - s.x, node / nx - s.y)) * TrailGuideRules.StepM * TrailGuideRules.StepM >= rim * rim;
                if (low && (outside || Bottom(q, node)))
                    return true;
                for (int h = 0; h < Headings && !outside; h++)
                {
                    int next = node + s_Off[h].y * nx + s_Off[h].x;
                    if (Edge(q, node, h, sLimit, pLimit, true) < 0f || m_Edge[next] != 0f)
                        continue;
                    m_Edge[next] = 1f;
                    m_From[count++] = next;
                }
            }
            return false;
        }

        /// <summary>The ground around a node is nowhere lower: a valley floor, where a line may end inside the circle. A shelf over a face is
        /// no end.</summary>
        private bool Bottom(TrailGuideInput q, int node)
        {
            const int reach = 4;
            int nx = q.Nx, i = node % nx, j = node / nx;
            for (int z = math.max(0, j - reach); z <= math.min(q.Nz - 1, j + reach); z++)
                for (int x = math.max(0, i - reach); x <= math.min(nx - 1, i + reach); x++)
                    if (m_H[z * nx + x] < m_H[node] - 1f)
                        return false;
            return true;
        }

        private float LowestNear(TrailGuideInput q, int2 s)
        {
            float low = float.PositiveInfinity, r = q.RadiusM / TrailGuideRules.StepM;
            for (int j = 0; j < q.Nz; j++)
                for (int i = 0; i < q.Nx; i++)
                    if ((i - s.x) * (i - s.x) + (j - s.y) * (j - s.y) <= r * r && m_H[j * q.Nx + i] < low)
                        low = m_H[j * q.Nx + i];
            return low;
        }

        /// <summary>The path to a goal as a line: smoothed like a stroke, only when it still keeps off closed ground, and only when it rates at
        /// most the target, alone and as the way on of the stroke.</summary>
        private bool Take(TrailGuideInput q, int2 s, int goal, Func<float2, float> ground, TrailGuideLine line)
        {
            var raw = new List<float3>();
            for (int state = goal; state >= 0; state = m_From[state])
            {
                int node = state / Headings;
                float2 p = m_From[state] < 0 ? q.Start : q.Origin + new float2(node % q.Nx, node / q.Nx) * TrailGuideRules.StepM;
                raw.Add(new float3(p.x, p.y, q.WidthM));
            }
            raw.Reverse();
            TrailShape shape = TrailRules.Smooth(raw);
            if (shape == null || Touches(q, s, shape.Pos))
                return false;
            TrailProfile p1 = TrailRules.Profile(shape, ground);
            if (float.IsNaN(p1.DropM) || p1.Band > q.Target)
                return false;
            if (RatesPast(q.Stroke, shape.Pos, q, ground, false))
                return false;
            line.Pos = shape.Pos;
            line.Band = p1.Band;
            line.LengthM = p1.LengthM;
            line.DropM = p1.SkiedDropM;
            return true;
        }

        /// <summary>A stroke and the line after it, drawn as one trail, rate harder than the target. A stroke along the line is smoothed once
        /// more, which cuts its bends a little. <paramref name="whole"/>: a way under the length of P has no rating yet.</summary>
        private static bool RatesPast(float2[] stroke, float2[] line, TrailGuideInput q, Func<float2, float> ground, bool whole)
        {
            var raw = new List<float3>();
            foreach (float2 p in stroke ?? new float2[0])
                raw.Add(new float3(p.x, p.y, q.WidthM));
            foreach (float2 p in line ?? new float2[0])
                TrailRules.AddRaw(raw, p.x, p.y, q.WidthM);
            TrailShape shape = TrailRules.Smooth(raw);
            if (shape == null)
                return line != null;
            TrailProfile p1 = TrailRules.Profile(shape, ground);
            if (p1.Band > q.Target)
                return !(whole && p1.LengthM < RatingBandRules.PitchM);
            return line != null && EarlyPast(shape.Pos, stroke, q, ground);
        }

        /// <summary>The trail may end anywhere on the line. A trail that drops under 30 m has S over its whole length, so it can rate harder than
        /// the whole line. P of a part is a P of the whole.</summary>
        private static bool EarlyPast(float2[] pos, float2[] stroke, TrailGuideInput q, Func<float2, float> ground)
        {
            SpineLine way = TrailRules.SpineOf(pos);
            if (way == null)
                return false;
            float before = 0f, top = ground(way.At[0]);
            for (int k = 1; stroke != null && k < stroke.Length; k++)
                before += math.distance(stroke[k - 1], stroke[k]);
            RatingBandRules.LimitsPast(q.Target, out float sLimit, out float _);
            for (int k = 1; k < way.At.Length; k++)
            {
                float drop = math.abs(top - ground(way.At[k]));
                if (drop >= RatingBandRules.DropM)
                    return false;   // from here on S has its 30 m
                if (way.D[k] >= math.max(before, RatingBandRules.PitchM) && drop >= TrailGuideRules.EarlyShare * sLimit * way.D[k])
                    return true;
            }
            return false;
        }

        /// <summary>The smoothed line cuts bends: its middle or an edge of the trail lies on closed ground.</summary>
        private bool Touches(TrailGuideInput q, int2 s, float2[] pos)
        {
            // one node less than half the width: closed nodes stand for 7 m of ground
            float half = math.max(0f, 0.5f * math.min(q.WidthM, 60f) - TrailGuideRules.StepM), free = (Beside(q) + 1) * TrailGuideRules.StepM;
            for (int i = 1; i < pos.Length; i++)
            {
                float2 ab = pos[i] - pos[i - 1], side = math.normalizesafe(new float2(-ab.y, ab.x)) * half;
                int n = math.max(1, (int)math.ceil(math.length(ab) / (0.5f * TrailGuideRules.StepM)));
                for (int k = 1; k <= n; k++)
                    for (int e = -1; e <= 1; e++)
                    {
                        float2 p = pos[i - 1] + ab * ((float)k / n) + side * e;
                        int2 c = (int2)math.round((p - q.Origin) / TrailGuideRules.StepM);
                        if (math.any(c < 0) || c.x >= q.Nx || c.y >= q.Nz || (math.distancesq(p, q.Start) > free * free && m_Closed[c.y * q.Nx + c.x] == 2))
                            return true;
                    }
            }
            return false;
        }

        /// <summary>The lattice's ground between its nodes.</summary>
        public static float HeightAt(TrailGuideInput q, float2 p)
        {
            float2 u = (p - q.Origin) / TrailGuideRules.StepM;
            int2 c = math.clamp((int2)math.floor(u), 0, new int2(q.Nx - 2, q.Nz - 2));
            float2 f = u - c;
            int k = c.y * q.Nx + c.x;
            return math.lerp(math.lerp(q.H[k], q.H[k + 1], f.x), math.lerp(q.H[k + q.Nx], q.H[k + q.Nx + 1], f.x), f.y);
        }
    }
}
