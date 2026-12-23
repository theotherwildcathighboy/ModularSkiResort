// SnowcatMend: the last look at a finished snowcat route. Pure (Unity.Mathematics only), tests/TrailBatch runs it headless (TB-SC).
// The lanes and turns know most of what stands around. Where the outline still touches something (two features close together, a pole
// beside a sharp bend), this file searches a new piece of way: forward, bends, turns on the spot, as the machine really moves.
// Where the search finds nothing the route stays as it is, and the place is not tried again in this night.
// Engine notes: EngineNotes/SnowcatNight.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class SnowcatMend
    {
        /// <summary>The new piece begins and ends this far before and behind the touch (m), one after another until one works.</summary>
        private static readonly float[] s_PadM = { 7f, 16f };

        /// <summary>The air it wants on the new piece (m), and the way it checks in one step.</summary>
        private const float SeeM = 0.08f, KeepM = 0.2f, CheckM = 0.5f, CheckRad = 0.03f;

        /// <summary>A longer touch is a place without room: a trail too narrow.</summary>
        private const float MostTouchM = 45f;

        private const int MostNodes = 1600, Heads = 24;
        private const float CellM = 0.75f, SideM = 9f;

        /// <summary>Costs in seconds: forward, a turn on the spot by one of the 24 headings, a meter away from the old way.</summary>
        private const float Mps = 3f, SpotS = 1.6f, AwayS = 0.05f;

        /// <summary>More than 1: the search runs for the goal and takes a way that is good, not the best one.</summary>
        private const float HurryX = 1.6f;

        private static readonly float2[] s_Moves =
        {
            new float2(1f, 0f), new float2(1.2f, 0.29f), new float2(1.2f, -0.29f), new float2(1.1f, 0.13f), new float2(1.1f, -0.13f),
            new float2(0f, 1f), new float2(0f, -1f),
        };

        private struct Node
        {
            public float3 Pose;
            public float Cost;
            public int Before, Move;
        }

        private readonly SnowcatSpace m_Space;
        private readonly SnowcatTurnPlan m_Turn;
        private readonly List<float4> m_Failed = new List<float4>();   // where, which way
        private readonly List<Node> m_Nodes = new List<Node>();
        private readonly Dictionary<int3, int> m_At = new Dictionary<int3, int>();
        private readonly SortedSet<(float Key, int Node)> m_Open = new SortedSet<(float, int)>();
        private readonly List<float3> m_Goal = new List<float3>();
        private readonly List<int> m_Way = new List<int>();
        private readonly List<float2> m_Old = new List<float2>();

        /// <summary>The pieces found, and the places where there is none.</summary>
        public int Mended { get; private set; }
        public int Failed => m_Failed.Count;

        public SnowcatMend(SnowcatSpace space)
        {
            m_Space = space;
            m_Turn = new SnowcatTurnPlan(space);
        }

        private bool Hit(float2 at, float yaw, float keep) => m_Space.Hits(SnowcatSpace.Outline(at, yaw, keep), false);

        /// <summary>The outline touches something on the piece before point i.</summary>
        private bool TouchAt(SnowcatRoute r, int i)
        {
            float2 a = r.PointOf(i - 1), b = r.PointOf(i);
            float p = r.YawOf(i - 1), q = r.YawOf(i);
            int n = math.max(1, (int)math.ceil(math.max(math.distance(a, b) / CheckM, math.abs(q - p) / CheckRad)));
            for (int k = 1; k <= n; k++)
                if (Hit(math.lerp(a, b, (float)k / n), math.lerp(p, q, (float)k / n), SeeM))
                    return true;
            return false;
        }

        /// <summary>Mends the points up to <paramref name="fromEnd"/> before the route's last one.</summary>
        public IEnumerable<int> Run(SnowcatRoute r, int fromEnd)
        {
            int again = -1;
            for (int i = 3; i < r.Count - fromEnd; i++)
            {
                if (i % 24 == 0)
                    yield return i;
                if (!TouchAt(r, i))
                    continue;
                int a = i - 1, b = i;
                float way = r.StepOf(i), clear = 0f;
                for (int k = i + 1; k < r.Count - fromEnd && clear < 8f && way < MostTouchM; k++)
                {
                    clear += r.StepOf(k);
                    if (TouchAt(r, k))
                    {
                        way += clear;
                        clear = 0f;
                        b = k;
                    }
                    if (k % 24 == 0)
                        yield return k;
                }
                float4 here = new float4(0.5f * (r.PointOf(a) + r.PointOf(b)), SnowcatTrace.Dir(r.YawOf(a)));
                bool done = way >= MostTouchM || m_Failed.Exists(f => math.distancesq(f.xy, here.xy) < 25f && math.dot(f.zw, here.zw) > 0.9f), found = false;
                for (int t = 0; t < s_PadM.Length && !done; t++)
                {
                    int from = Back(r, a, s_PadM[t]), to = On(r, b, s_PadM[t], r.Count - 1 - fromEnd);
                    if (from < 1 || to < 0)
                        continue;
                    foreach (int k in Search(r, from, to))
                        yield return k;
                    if (m_Turn.TouchM > 0f)
                    {
                        // it gave up in open ground: a longer piece will not help
                        done = m_Open.Count > 0;
                        continue;
                    }
                    int more = Put(r, from, to);
                    Mended++;
                    // looked over again, once
                    i = again == from ? to + more : from;
                    again = from;
                    done = found = true;
                }
                if (!found)
                {
                    if (way < MostTouchM)
                        m_Failed.Add(here);
                    i = b;
                }
                yield return i;
            }
        }

        /// <summary>The last free point at least this far before a point; -1 = none.</summary>
        private int Back(SnowcatRoute r, int i, float m)
        {
            for (float way = 0f; i > 0; way += r.StepOf(i--))
                if (way >= m && !Hit(r.PointOf(i), r.YawOf(i), KeepM))
                    return i;
            return -1;
        }

        private int On(SnowcatRoute r, int i, float m, int last)
        {
            for (float way = 0f; i < last; way += r.StepOf(++i))
                if (way >= m && !Hit(r.PointOf(i), r.YawOf(i), KeepM))
                    return i;
            return -1;
        }

        private static int3 Key(float3 pose) => new int3((int2)math.floor(pose.xy / CellM),
                                                         (int)math.round((SnowcatTrace.Wrap(pose.z) + math.PI) / (2f * math.PI) * Heads) % Heads);

        /// <summary>One move from a pose; false = it touches something.</summary>
        private bool Go(ref float3 pose, int move)
        {
            float2 m = s_Moves[move];
            if (m.x == 0f)
            {
                pose.z += 0.5f * m.y * 2f * math.PI / Heads;
                if (Hit(pose.xy, pose.z, KeepM))
                    return false;
                pose.z += 0.5f * m.y * 2f * math.PI / Heads;
            }
            else
            {
                float3 was = pose;
                pose.xy += m.x * SnowcatTrace.Dir(pose.z + 0.5f * m.x * m.y);
                pose.z += m.x * m.y;
                // between the ends of a sharp bend a corner swings out
                if (math.abs(m.y) > 0.2f && (Hit(math.lerp(was.xy, pose.xy, 0.33f), math.lerp(was.z, pose.z, 0.33f), KeepM) ||
                                             Hit(math.lerp(was.xy, pose.xy, 0.67f), math.lerp(was.z, pose.z, 0.67f), KeepM)))
                    return false;
            }
            return !Hit(pose.xy, pose.z, KeepM);
        }

        /// <summary>Looks for a way between two points of the route: the moves in m_Way, then the turn in m_Turn (free when TouchM = 0).</summary>
        private IEnumerable<int> Search(SnowcatRoute r, int from, int to)
        {
            m_Nodes.Clear();
            m_At.Clear();
            m_Open.Clear();
            m_Way.Clear();
            var goal = new float3(r.PointOf(to), r.YawOf(to));
            m_Goal.Clear();
            m_Goal.Add(goal);
            List<float2> old = m_Old;
            old.Clear();
            for (int i = from; i <= to; i++)
                if (i == from || i == to || math.distancesq(old[old.Count - 1], r.PointOf(i)) > 9f)
                    old.Add(r.PointOf(i));
            float Away(float2 p)
            {
                float d = float.MaxValue;
                for (int i = 1; i < old.Count; i++)
                {
                    float2 ab = old[i] - old[i - 1];
                    d = math.min(d, math.distance(p, old[i - 1] + math.saturate(math.dot(p - old[i - 1], ab) / math.max(1e-3f, math.lengthsq(ab))) * ab));
                }
                return d;
            }
            float Left(float3 p) => math.distance(p.xy, goal.xy) / Mps + 0.5f * math.abs(SnowcatTrace.Wrap(p.z - goal.z)) / SnowcatTurnPlan.SpotRadPerS;
            m_Nodes.Add(new Node { Pose = new float3(r.PointOf(from), r.YawOf(from)), Before = -1 });
            m_At[Key(m_Nodes[0].Pose)] = 0;
            m_Open.Add((0f, 0));
            for (int popped = 0; popped < MostNodes && m_Open.Count > 0; popped++)
            {
                (float Key, int Node) top = m_Open.Min;
                m_Open.Remove(top);
                Node at = m_Nodes[top.Node];
                if (popped % (math.distancesq(at.Pose.xy, goal.xy) < 100f ? 6 : 24) == 0)
                {
                    // straight into the goal from here?
                    foreach (int k in m_Turn.Find(at.Pose.xy, at.Pose.z, m_Goal, true))
                        yield return k;
                    if (!(m_Turn.TouchM > 0f))
                    {
                        for (int i = top.Node; m_Nodes[i].Before >= 0; i = m_Nodes[i].Before)
                            m_Way.Add(m_Nodes[i].Move);
                        m_Way.Reverse();
                        yield break;
                    }
                }
                for (int k = 0; k < s_Moves.Length; k++)
                {
                    float3 p = at.Pose;
                    if (!Go(ref p, k))
                        continue;
                    float away = Away(p.xy);
                    if (away > SideM)
                        continue;
                    float cost = at.Cost + (s_Moves[k].x == 0f ? SpotS : s_Moves[k].x * (1f / Mps + AwayS * away + (math.abs(s_Moves[k].y) > 0.2f ? 0.15f : 0f)));
                    int3 key = Key(p);
                    if (m_At.TryGetValue(key, out int was) && m_Nodes[was].Cost <= cost + 1e-3f)
                        continue;
                    m_At[key] = m_Nodes.Count;
                    m_Open.Add((cost + HurryX * Left(p), m_Nodes.Count));
                    m_Nodes.Add(new Node { Pose = p, Cost = cost, Before = top.Node, Move = k });
                }
                if (popped % 12 == 11)
                    yield return popped;
            }
            m_Turn.Forget();
        }

        /// <summary>Puts the found way into the route; returns how many points it is longer.</summary>
        private int Put(SnowcatRoute r, int from, int to)
        {
            var piece = new SnowcatRoute();
            var trace = new SnowcatTrace(piece, r.PointOf(from), r.YawOf(from), float.MaxValue);
            for (int i = 0; i < m_Way.Count; i++)
            {
                float2 m = s_Moves[m_Way[i]];
                if (m.x > 0f)
                {
                    trace.Bend(m.x, m.y, float.MaxValue);
                    continue;
                }
                float turn = m.y;
                while (i + 1 < m_Way.Count && s_Moves[m_Way[i + 1]].x == 0f)
                    turn += s_Moves[m_Way[++i]].y;
                trace.Spot(turn * 2f * math.PI / Heads);
            }
            m_Turn.Drive(trace, float.MaxValue);
            trace.End();
            return r.Splice(from, to, piece);
        }
    }
}
