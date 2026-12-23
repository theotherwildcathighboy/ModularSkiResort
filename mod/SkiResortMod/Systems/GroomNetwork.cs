// GroomNetwork: the snow a snowcat can drive on in one ski area, as a graph of trails and cat tracks. Pure (Unity.Mathematics only),
// tests/TrailBatch runs it headless (TB-GN). GroomCapacityRules assigns the grooming on it.
// A node is a point of a trail: its ends, its joins with other trails, and points between so no gap is over NodeGapM. Machines drive both
// ways. Everything is in plan meters. The trails are sorted by saved facts first, so the input order and entity numbers change nothing.
// Engine notes: EngineNotes/GroomCapacityRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One trail or cat track a snowcat can drive on, and what it asks of the grooming shed.</summary>
    internal struct GroomTrail
    {
        public int Id;               // the entity index: the very last tie-break (stable within a load only)
        public TrailShape Shape;
        public float AreaM2;
        public byte Band;            // SlopeBand: green before blue before black
        public float Grade;          // the steepest window (the tie-break after the band)
        public int IntervalDays;     // TrailSnowRules.GroomIntervalDays: 1, 2 or 4 nights; 0 = never
        public bool NeedsGroomer;    // a groomed trail; false for a cat track or a natural trail, which are only driven on
    }

    internal sealed class GroomNetwork
    {
        /// <summary>The longest stretch of a trail without a node (m): a machine enters and leaves a trail at a node.</summary>
        public const float NodeGapM = 400f;

        /// <summary>Two nodes of one trail closer than this are one (m).</summary>
        private const float NodeMergeM = 1f;

        public struct Edge
        {
            public int To;
            public float M;
        }

        public int TrailCount;       // the trails, in the network's own order
        public GroomTrail[] Trails;
        public int[] InputOf;        // the network's trail -> the caller's index
        public int[] OfInput;        // and back
        public float[][] Arc;        // the arc length at each spine point
        public float[] LengthM;
        public int[] FirstNode;      // trail t owns the nodes FirstNode[t] .. FirstNode[t + 1] - 1, rising by arc
        public int NodeCount;
        public int[] NodeTrail;
        public float[] NodeArcM;
        public float2[] NodePos;
        public Edge[][] Edges;
        public int[] Component;      // of a node: nodes with the same number are joined by snow
        public int ComponentCount;
        public float[] Route;        // NodeCount x NodeCount: the shortest way over snow (m), +inf = no snow route
        public int[] Order;          // the trails that need a groomer, first served first where the ways to the shed are alike
        public int[] Visit;          // the same trails in the order a machine passes them (near ones follow each other, whatever the sheds)
        public int[] Phase;          // per trail: its night in the cycle of CycleNights (every 2nd night: also Phase + 2)

        /// <summary>The ways of the sheds that stand (GroomCapacityRules.Keep).</summary>
        public readonly List<KeyValuePair<float2, GroomCapacityRules.Ways>> KnownWays = new List<KeyValuePair<float2, GroomCapacityRules.Ways>>();

        /// <summary>The nights of one cycle: the longest plan interval.</summary>
        public const int CycleNights = 4;

        public float RouteM(int a, int b) => Route[a * NodeCount + b];

        /// <summary>The trail is groomed in the night with this number (any whole number: the day count).</summary>
        public bool DueOn(int t, int night)
        {
            int n = Trails[t].IntervalDays;
            return n > 0 && ((night % n) + n) % n == Phase[t] % n;
        }

        /// <summary>Which trail is served first where the ways to the shed are alike: nightly trails first, then green, blue, black, double
        /// black, then the patrol study's tie-break (grade, area, start), so the order survives a load.</summary>
        public static int ServedFirst(in GroomTrail a, in GroomTrail b)
        {
            int c = a.IntervalDays.CompareTo(b.IntervalDays);
            if (c != 0)
                return c;
            c = a.Band.CompareTo(b.Band);
            if (c != 0)
                return c;
            c = b.Grade.CompareTo(a.Grade);
            if (c != 0)
                return c;
            c = b.AreaM2.CompareTo(a.AreaM2);
            return c != 0 ? c : ByPlace(a, b);
        }

        /// <summary>An order by saved facts: the start point, the end point, the area, the features, then the entity number.</summary>
        public static int ByPlace(in GroomTrail a, in GroomTrail b)
        {
            float2 a0 = a.Shape.Pos[0], b0 = b.Shape.Pos[0], a1 = a.Shape.Pos[a.Shape.Count - 1], b1 = b.Shape.Pos[b.Shape.Count - 1];
            int c = a0.x.CompareTo(b0.x);
            if (c == 0) c = a0.y.CompareTo(b0.y);
            if (c == 0) c = a1.x.CompareTo(b1.x);
            if (c == 0) c = a1.y.CompareTo(b1.y);
            if (c == 0) c = a.AreaM2.CompareTo(b.AreaM2);
            if (c == 0) c = a.NeedsGroomer.CompareTo(b.NeedsGroomer);
            if (c == 0) c = a.IntervalDays.CompareTo(b.IntervalDays);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        }

        /// <summary>A trail the network can hold: at least two finite points, a finite positive length and area.</summary>
        public static bool Usable(in GroomTrail t)
        {
            if (t.Shape == null || t.Shape.Count < 2 || !(t.AreaM2 > 0f) || !math.isfinite(t.AreaM2))
                return false;
            for (int i = 0; i < t.Shape.Count; i++)
                if (!math.all(math.isfinite(t.Shape.Pos[i])) || !math.isfinite(t.Shape.Width[i]))
                    return false;
            return TrailRules.LengthM(t.Shape) > 1f;
        }

        /// <summary>The network of one ski area's trails (the caller leaves out bowls and glades: a machine drives through neither). A
        /// trail that is not <see cref="Usable"/> stays out: OfInput is -1. Allocates; build it when a trail changes, not per night.</summary>
        public static GroomNetwork Build(IReadOnlyList<GroomTrail> trails)
        {
            var net = new GroomNetwork();
            int n = trails?.Count ?? 0;
            var pick = new List<int>(n);
            net.OfInput = new int[n];
            for (int i = 0; i < n; i++)
            {
                net.OfInput[i] = -1;
                if (Usable(trails[i]))
                    pick.Add(i);
            }
            pick.Sort((a, b) =>
            {
                int c = ByPlace(trails[a], trails[b]);
                return c != 0 ? c : a.CompareTo(b);
            });
            int m = net.TrailCount = pick.Count;
            net.InputOf = pick.ToArray();
            net.Trails = new GroomTrail[m];
            net.Arc = new float[m][];
            net.LengthM = new float[m];
            for (int t = 0; t < m; t++)
            {
                net.OfInput[pick[t]] = t;
                net.Trails[t] = trails[pick[t]];
                net.Arc[t] = TrailRules.Arc(net.Trails[t].Shape.Pos);
                net.LengthM[t] = net.Arc[t][net.Arc[t].Length - 1];
            }
            net.BuildNodes();
            net.BuildRoutes();
            net.BuildOrder();
            return net;
        }

        // ---- nodes and edges

        private struct Join
        {
            public int A, B;          // trails
            public float ArcA, ArcB, M;
        }

        private void BuildNodes()
        {
            int m = TrailCount;
            var lo = new float2[m];
            var hi = new float2[m];
            for (int t = 0; t < m; t++)
            {
                float2 a = new float2(float.MaxValue, float.MaxValue), b = -a;
                float w = 0f;
                TrailShape s = Trails[t].Shape;
                for (int i = 0; i < s.Count; i++)
                {
                    a = math.min(a, s.Pos[i]);
                    b = math.max(b, s.Pos[i]);
                    w = math.max(w, s.Width[i]);
                }
                lo[t] = a - w * 0.5f;
                hi[t] = b + w * 0.5f;
            }
            var joins = new List<Join>();
            for (int a = 0; a < m; a++)
                for (int b = a + 1; b < m; b++)
                {
                    if (math.any(lo[a] > hi[b] + TrailRules.CorridorMarginM) || math.any(lo[b] > hi[a] + TrailRules.CorridorMarginM))
                        continue;
                    EndJoins(joins, a, b);
                    EndJoins(joins, b, a);
                    CrossJoins(joins, a, b);
                }
            // the arcs of each trail's nodes: ends, joins, then points between
            var arcs = new List<float>[m];
            for (int t = 0; t < m; t++)
                arcs[t] = new List<float> { 0f, LengthM[t] };
            foreach (Join j in joins)
            {
                arcs[j.A].Add(j.ArcA);
                arcs[j.B].Add(j.ArcB);
            }
            FirstNode = new int[m + 1];
            var trail = new List<int>();
            var arc = new List<float>();
            for (int t = 0; t < m; t++)
            {
                FirstNode[t] = arc.Count;
                List<float> own = arcs[t];
                own.Sort();
                float last = float.MinValue;
                for (int i = 0; i < own.Count; i++)
                {
                    float at = own[i];
                    if (at - last < NodeMergeM)
                        continue;
                    if (last >= 0f)
                    {
                        int cuts = (int)math.ceil((at - last) / NodeGapM) - 1;
                        for (int k = 1; k <= cuts; k++)
                        {
                            trail.Add(t);
                            arc.Add(last + (at - last) * k / (cuts + 1));
                        }
                    }
                    trail.Add(t);
                    arc.Add(at);
                    last = at;
                }
            }
            FirstNode[m] = arc.Count;
            NodeCount = arc.Count;
            NodeTrail = trail.ToArray();
            NodeArcM = arc.ToArray();
            NodePos = new float2[NodeCount];
            var edges = new List<Edge>[NodeCount];
            for (int i = 0; i < NodeCount; i++)
            {
                NodePos[i] = TrailRules.PointAt(Trails[NodeTrail[i]].Shape.Pos, Arc[NodeTrail[i]], NodeArcM[i]);
                edges[i] = new List<Edge>(4);
            }
            for (int i = 1; i < NodeCount; i++)
                if (NodeTrail[i] == NodeTrail[i - 1])
                    Link(edges, i - 1, i, NodeArcM[i] - NodeArcM[i - 1]);
            foreach (Join j in joins)
            {
                int a = NodeNear(j.A, j.ArcA), b = NodeNear(j.B, j.ArcB);
                Link(edges, a, b, j.M + math.abs(NodeArcM[a] - j.ArcA) + math.abs(NodeArcM[b] - j.ArcB));
            }
            Edges = new Edge[NodeCount][];
            for (int i = 0; i < NodeCount; i++)
                Edges[i] = edges[i].ToArray();
        }

        private static void Link(List<Edge>[] edges, int a, int b, float m)
        {
            if (a == b)
                return;
            edges[a].Add(new Edge { To = b, M = m });
            edges[b].Add(new Edge { To = a, M = m });
        }

        /// <summary>The node of trail <paramref name="t"/> closest to the arc length <paramref name="at"/>.</summary>
        public int NodeNear(int t, float at)
        {
            int best = FirstNode[t];
            for (int i = best + 1; i < FirstNode[t + 1]; i++)
                if (math.abs(NodeArcM[i] - at) < math.abs(NodeArcM[best] - at))
                    best = i;
            return best;
        }

        /// <summary>The ends of trail <paramref name="a"/> that touch trail <paramref name="b"/> (TrailRules.CorridorsTouch, the skiers' rule).</summary>
        private void EndJoins(List<Join> joins, int a, int b)
        {
            TrailShape s = Trails[a].Shape;
            for (int k = 0; k < 2; k++)
            {
                int i = k == 0 ? 0 : s.Count - 1;
                float d = TrailRules.DistanceToSpine(Trails[b].Shape, s.Pos[i], out float at, out float w);
                if (TrailRules.CorridorsTouch(d, w, s.Width[i]))
                    joins.Add(new Join { A = a, B = b, ArcA = k == 0 ? 0f : LengthM[a], ArcB = at, M = d });
            }
        }

        /// <summary>The points where two spines cross.</summary>
        private void CrossJoins(List<Join> joins, int a, int b)
        {
            float2[] p = Trails[a].Shape.Pos, q = Trails[b].Shape.Pos;
            for (int i = 1; i < p.Length; i++)
            {
                float2 pl = math.min(p[i - 1], p[i]), ph = math.max(p[i - 1], p[i]);
                for (int j = 1; j < q.Length; j++)
                {
                    if (math.any(math.min(q[j - 1], q[j]) > ph) || math.any(math.max(q[j - 1], q[j]) < pl) ||
                        !TrailRules.SegmentsCross(p[i - 1], p[i], q[j - 1], q[j]))
                        continue;
                    float2 u = p[i] - p[i - 1], v = q[j] - q[j - 1], w = q[j - 1] - p[i - 1];
                    float den = u.x * v.y - u.y * v.x;
                    if (math.abs(den) < 1e-6f)
                        continue;   // parallel: they share an end, and EndJoins has it
                    float f = math.saturate((w.x * v.y - w.y * v.x) / den), g = math.saturate((w.x * u.y - w.y * u.x) / den);
                    joins.Add(new Join { A = a, B = b, ArcA = Arc[a][i - 1] + f * math.length(u), ArcB = Arc[b][j - 1] + g * math.length(v) });
                }
            }
        }

        // ---- the shortest ways

        private void BuildRoutes()
        {
            int n = NodeCount;
            Route = new float[n * n];
            Component = new int[n];
            for (int i = 0; i < n; i++)
                Component[i] = -1;
            var heap = new NodeHeap(n);
            var dist = new float[n];
            for (int i = 0; i < n; i++)
            {
                Shortest(i, dist, null, heap);
                bool fresh = Component[i] < 0;
                for (int k = 0; k < n; k++)
                {
                    Route[i * n + k] = dist[k];
                    if (fresh && dist[k] < float.PositiveInfinity)
                        Component[k] = ComponentCount;
                }
                if (fresh)
                    ComponentCount++;
            }
            // both directions read the same number (the two sums can differ in the last bit)
            for (int i = 0; i < n; i++)
                for (int k = i + 1; k < n; k++)
                    Route[k * n + i] = Route[i * n + k];
        }

        /// <summary>Dijkstra from a node: the way to every node (+inf = none) and, when given, the node before it on that way (-1 = none).</summary>
        private void Shortest(int from, float[] dist, int[] before, NodeHeap heap)
        {
            for (int i = 0; i < NodeCount; i++)
            {
                dist[i] = float.PositiveInfinity;
                if (before != null)
                    before[i] = -1;
            }
            dist[from] = 0f;
            heap.Clear();
            heap.Push(from, 0f);
            while (heap.Count > 0)
            {
                int a = heap.Pop(out float d);
                if (d > dist[a])
                    continue;
                Edge[] es = Edges[a];
                for (int k = 0; k < es.Length; k++)
                {
                    float to = d + es[k].M;
                    if (!(to < dist[es[k].To]))
                        continue;
                    dist[es[k].To] = to;
                    if (before != null)
                        before[es[k].To] = a;
                    heap.Push(es[k].To, to);
                }
            }
        }

        /// <summary>The nodes of the shortest way over snow from <paramref name="a"/> to <paramref name="b"/>, both included; null = no way.</summary>
        public List<int> Way(int a, int b)
        {
            if (!(RouteM(a, b) < float.PositiveInfinity))
                return null;
            var dist = new float[NodeCount];
            var before = new int[NodeCount];
            Shortest(a, dist, before, new NodeHeap(NodeCount));
            var way = new List<int>();
            for (int k = b; k >= 0; k = before[k])
                way.Add(k);
            way.Reverse();
            return way;
        }

        /// <summary>A binary heap of (key, node), ties by node, so equal ways always resolve alike.</summary>
        private sealed class NodeHeap
        {
            private int[] m_Node;
            private float[] m_Key;
            public int Count;

            public NodeHeap(int n)
            {
                m_Node = new int[math.max(16, n * 2)];
                m_Key = new float[m_Node.Length];
            }

            public void Clear() => Count = 0;

            private bool Less(int i, int j) => m_Key[i] < m_Key[j] || (m_Key[i] == m_Key[j] && m_Node[i] < m_Node[j]);

            private void Swap(int i, int j)
            {
                (m_Node[i], m_Node[j]) = (m_Node[j], m_Node[i]);
                (m_Key[i], m_Key[j]) = (m_Key[j], m_Key[i]);
            }

            public void Push(int node, float key)
            {
                if (Count == m_Node.Length)
                {
                    Array.Resize(ref m_Node, Count * 2);
                    Array.Resize(ref m_Key, Count * 2);
                }
                int i = Count++;
                m_Node[i] = node;
                m_Key[i] = key;
                while (i > 0 && Less(i, (i - 1) >> 1))
                {
                    Swap(i, (i - 1) >> 1);
                    i = (i - 1) >> 1;
                }
            }

            public int Pop(out float key)
            {
                int node = m_Node[0];
                key = m_Key[0];
                Count--;
                m_Node[0] = m_Node[Count];
                m_Key[0] = m_Key[Count];
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1, best = i;
                    if (l < Count && Less(l, best))
                        best = l;
                    if (l + 1 < Count && Less(l + 1, best))
                        best = l + 1;
                    if (best == i)
                        return node;
                    Swap(i, best);
                    i = best;
                }
            }
        }

        // ---- the served order, the visiting order, the nights

        private void BuildOrder()
        {
            var need = new List<int>();
            for (int t = 0; t < TrailCount; t++)
                if (Trails[t].NeedsGroomer && Trails[t].IntervalDays > 0)
                    need.Add(t);
            Visit = VisitOrder(need.ToArray());
            need.Sort((a, b) =>
            {
                int c = ServedFirst(Trails[a], Trails[b]);
                return c != 0 ? c : a.CompareTo(b);
            });
            Order = need.ToArray();
            // the nights: each trail that skips nights takes the night with the least area so far, first served first
            Phase = new int[TrailCount];
            var load = new double[CycleNights];
            foreach (int t in Order)
            {
                int every = math.clamp(Trails[t].IntervalDays, 1, CycleNights), best = 0;
                double least = double.MaxValue;
                for (int p = 0; p < every; p++)
                {
                    double sum = 0.0;
                    for (int k = p; k < CycleNights; k += every)
                        sum += load[k];
                    if (sum < least)
                    {
                        least = sum;
                        best = p;
                    }
                }
                Phase[t] = best;
                for (int k = best; k < CycleNights; k += every)
                    load[k] += Trails[t].AreaM2;
            }
        }

        /// <summary>The trails so that neighbors follow each other: nearest neighbor from the first by place, then 2-opt. The sheds do not
        /// count, so a moved shed only changes the drives, never the order.</summary>
        private int[] VisitOrder(int[] trails)
        {
            int n = trails.Length;
            if (n < 3)
                return trails;
            var d = new float[n * n];
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    d[i * n + j] = d[j * n + i] = Between(trails[i], trails[j]);
            var seq = new int[n];
            var used = new bool[n];
            used[0] = true;
            for (int k = 1; k < n; k++)
            {
                int best = -1;
                for (int j = 0; j < n; j++)
                    if (!used[j] && (best < 0 || d[seq[k - 1] * n + j] < d[seq[k - 1] * n + best]))
                        best = j;
                seq[k] = best;
                used[best] = true;
            }
            for (int round = 0; round < 20; round++)
            {
                bool better = false;
                for (int i = 0; i < n - 1; i++)
                    for (int j = i + 1; j < n; j++)
                    {
                        // turn the part i..j around (an open path: the outer sides may be missing)
                        float was = (i > 0 ? d[seq[i - 1] * n + seq[i]] : 0f) + (j < n - 1 ? d[seq[j] * n + seq[j + 1]] : 0f);
                        float now = (i > 0 ? d[seq[i - 1] * n + seq[j]] : 0f) + (j < n - 1 ? d[seq[i] * n + seq[j + 1]] : 0f);
                        if (!(now < was - 0.5f))
                            continue;
                        Array.Reverse(seq, i, j - i + 1);
                        better = true;
                    }
                if (!better)
                    break;
            }
            var r = new int[n];
            for (int k = 0; k < n; k++)
                r[k] = trails[seq[k]];
            return r;
        }

        /// <summary>The way between two trails (their closest nodes); without snow between them the fallback distance.</summary>
        private float Between(int a, int b)
        {
            float route = float.PositiveInfinity, straight = float.PositiveInfinity;
            for (int i = FirstNode[a]; i < FirstNode[a + 1]; i++)
                for (int k = FirstNode[b]; k < FirstNode[b + 1]; k++)
                {
                    route = math.min(route, RouteM(i, k));
                    straight = math.min(straight, math.distance(NodePos[i], NodePos[k]));
                }
            return route < float.PositiveInfinity ? route : straight * GroomCapacityRules.NoRouteFactor;
        }
    }
}
