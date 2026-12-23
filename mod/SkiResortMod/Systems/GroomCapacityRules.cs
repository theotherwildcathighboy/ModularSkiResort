// GroomCapacityRules: which trails the grooming sheds of one ski area get to each night, and the tour of every snowcat. Pure
// (Unity.Mathematics only), tests/TrailBatch runs it headless (TB-GC). GroomNetwork is the snow the machines drive on.
// One snowcat drives NightBudgetM a night: its work is area / WorkWidthM, the rest is the way out, between trails and back.
// One answer for three readers: GroomPlan (the snow model), Tours (the driving snowcats), Look (the coverage colors).
// Engine notes: EngineNotes/GroomCapacityRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A grooming shed: the point its machines leave from, and how many it has.</summary>
    internal struct GroomShed
    {
        public float2 Door;
        public int Groomers;
    }

    /// <summary>What a trail gets, per trail of the caller's list (GroomCapacityRules.Assign).</summary>
    internal sealed class GroomPlan
    {
        public float[] Share;        // the part groomed on each of the trail's own nights (0..1); 0 for a trail that asks for nothing
        public float[] FromM, ToM;   // that part of the arc; the whole trail at a share of 1
        public int[] Order;          // the trails (the network's own numbers) in the order they are served
        public int Reached;          // the grid step of that order the sheds get to (GroomCapacityRules.Grid steps a trail)
        public float NeedHa, DoneHa; // per night, a trail that skips nights counted at its share of nights
        public bool Whole;           // every trail that asks is groomed in full
    }

    /// <summary>One stop of a tour: a trail, or a part of its lanes, worked in loops, so the machine leaves where it came in.</summary>
    internal struct GroomStop
    {
        public int Trail;            // the caller's index
        public float FromShare, ToShare;   // the part of the trail's work this machine does
        public float EntryM;         // the arc length where it comes in and leaves
        public float DriveM;         // the way here from the stop before (or the shed)
        public float WorkM;
        public bool NoRoute;         // no snow route from the shed: the machine appears here, the way is the fallback distance
        internal int Node;
    }

    /// <summary>One snowcat's night: out of the shed, the stops in order, back into the shed.</summary>
    internal sealed class GroomTour
    {
        public int Shed;             // the caller's index
        public readonly List<GroomStop> Stops = new List<GroomStop>();
        public float BackM;          // the way home
        public float TotalM;         // all ways and all work
    }

    /// <summary>One straight run of a drive: trail <see cref="Trail"/> from one arc length to another (up or down).</summary>
    internal struct GroomLeg
    {
        public int Trail;            // the caller's index
        public float FromM, ToM;
    }

    /// <summary>The coverage color of a trail while a shed is placed or selected.</summary>
    internal enum CoverageLook : byte
    {
        NotAsked = 0,                // not a trail this building looks after
        Covered = 1,                 // by what exists
        ByFirst = 2,                 // by the first unit of the new building (or the next one of the selected building)
        ByAll = 3,                   // by all four
        Not = 4,
    }

    internal static class GroomCapacityRules
    {
        /// <summary>What one snowcat drives in a night (m), work and ways together. At GroomerRules.SpeedMps (3.33 m/s, 606 m a game hour) that
        /// is 13.2 game hours, inside the 15 hours from half an hour after the lifts stop (17:00) to an hour before the first chair (08:00).</summary>
        public const float NightBudgetM = 8000f;

        /// <summary>The trail width one lane finishes (m): the 4 m blade with its overlap, once up and once down. 6 ha are 7,500 m of work, so
        /// 500 m of a night's budget are left for the ways of a groomer with near trails.</summary>
        public const float WorkWidthM = 8f;

        public const int MinGroomers = 1, MaxGroomers = 4;

        /// <summary>The door joins every trail this near in a straight line (m): the snow of the base area around a shed.</summary>
        public const float ShedLinkM = 250f;

        /// <summary>Nearest first, in rings of this width from the nearest trail on (m): trails in one ring go by rating, the easier first.</summary>
        public const float RingM = 250f;

        /// <summary>A trail without a snow route counts the straight line times this as its way.</summary>
        public const float NoRouteFactor = 2f;

        /// <summary>No single way from or to a shed counts more than this (m): even the farthest trail can get a groomer's 2,000 m of work.</summary>
        public const float MaxWayM = 3000f;

        /// <summary>The steps a trail's work is cut into (one step = 5 %).</summary>
        public const int Grid = 20;

        /// <summary>From this share on a trail counts as covered (the colors).</summary>
        public const float CoveredShare = 0.5f;

        /// <summary>The sheds' groomers are combined in every order up to this many combinations (four full sheds), else the best next one.</summary>
        private const int MaxCombinations = 700;

        /// <summary>What one groomer finishes in a night on trails near its shed (ha): the number the hub shows as its capacity.</summary>
        public const float NightHa = 6f;

        public static int ClampGroomers(int n) => math.clamp(n, MinGroomers, MaxGroomers);

        /// <summary>The work on a trail (m of driving).</summary>
        public static float WorkM(float areaM2) => areaM2 / WorkWidthM;

        // ---- one shed on the network

        /// <summary>A shed's ways: to every node, and where its door joins the snow.</summary>
        internal sealed class Ways
        {
            public float[] ToNode;       // the counted way (m), at most MaxWayM
            public float[] ToTrail;      // per trail: the way to its closest node, without the cap (the served order)
            public bool[] ByRoute;       // per component: the door has snow to it
            public readonly List<GroomLeg> Links = new List<GroomLeg>();   // Trail (the network's own index), FromM = the arc, ToM = the straight way from the door
        }

        /// <summary>The ways from a door. The trails within ShedLinkM join it; a trail without a snow route counts NoRouteFactor times the
        /// straight line to the closest point of its own snow, then the way over that snow.</summary>
        public static Ways WaysFrom(GroomNetwork net, float2 door)
        {
            foreach (KeyValuePair<float2, Ways> k in net.KnownWays)
                if (k.Key.Equals(door))
                    return k.Value;
            int n = net.NodeCount;
            var w = new Ways { ToNode = new float[n], ByRoute = new bool[net.ComponentCount] };
            for (int i = 0; i < n; i++)
                w.ToNode[i] = float.PositiveInfinity;
            for (int t = 0; t < net.TrailCount; t++)
            {
                float d = TrailRules.DistanceToSpine(net.Trails[t].Shape, door, out float at, out _);
                if (!(d <= ShedLinkM))
                    continue;
                w.Links.Add(new GroomLeg { Trail = t, FromM = at, ToM = d });
                w.ByRoute[net.Component[net.FirstNode[t]]] = true;
                for (int i = net.FirstNode[t]; i < net.FirstNode[t + 1]; i++)
                    w.ToNode[i] = math.min(w.ToNode[i], d + math.abs(net.NodeArcM[i] - at));
            }
            var seed = (float[])w.ToNode.Clone();
            for (int i = 0; i < n; i++)
                if (!w.ByRoute[net.Component[i]])
                    seed[i] = NoRouteFactor * math.distance(door, net.NodePos[i]);
            for (int i = 0; i < n; i++)
            {
                if (!(seed[i] < float.PositiveInfinity))
                    continue;
                int row = i * n;
                for (int k = 0; k < n; k++)
                {
                    float d = seed[i] + net.Route[row + k];
                    if (d < w.ToNode[k])
                        w.ToNode[k] = d;
                }
            }
            w.ToTrail = new float[net.TrailCount];
            for (int t = 0; t < net.TrailCount; t++)
            {
                w.ToTrail[t] = float.PositiveInfinity;
                for (int i = net.FirstNode[t]; i < net.FirstNode[t + 1]; i++)
                    w.ToTrail[t] = math.min(w.ToTrail[t], w.ToNode[i]);
            }
            for (int i = 0; i < n; i++)
                w.ToNode[i] = math.min(w.ToNode[i], MaxWayM);   // a finite door reaches every node; a NaN one reads the cap
            return w;
        }

        /// <summary>Keeps the ways of a shed that stands (a ghost's change with every move): the next calls read them.</summary>
        public static void Keep(GroomNetwork net, IReadOnlyList<GroomShed> sheds)
        {
            for (int i = 0; sheds != null && i < sheds.Count; i++)
            {
                Ways w = math.all(math.isfinite(sheds[i].Door)) ? WaysFrom(net, sheds[i].Door) : null;
                if (w != null && !net.KnownWays.Exists(k => k.Value == w))
                    net.KnownWays.Add(new KeyValuePair<float2, Ways>(sheds[i].Door, w));
            }
        }

        /// <summary>Per trail of the caller: some shed has a way to it over the snow (a snowcat can drive there).</summary>
        public static bool[] Routed(GroomNetwork net, IReadOnlyList<GroomShed> sheds)
        {
            var routed = new bool[net.OfInput.Length];
            for (int s = 0; s < sheds.Count; s++)
            {
                if (!math.all(math.isfinite(sheds[s].Door)))
                    continue;
                bool[] by = WaysFrom(net, sheds[s].Door).ByRoute;
                for (int i = 0; i < routed.Length; i++)
                    routed[i] |= net.OfInput[i] >= 0 && by[net.Component[net.FirstNode[net.OfInput[i]]]];
            }
            return routed;
        }

        // ---- the assignment

        private sealed class Crew
        {
            public Ways[] Sheds;
            public int[] Groomers;
        }

        /// <summary>The order the trails are served in: nightly trails first, then the nearest to a shed (over the snow, in rings of
        /// RingM), then green, blue, black, double black, then the network's own order (grade, area, start). Far trails cost a machine most
        /// of its night, so near trails first grooms the most. Same facts, same order, also after a load.</summary>
        private static int[] ServedOrder(GroomNetwork net, Crew crew)
        {
            int n = net.Order.Length;
            var far = new float[n];
            var rank = new int[n];
            float nearest = float.PositiveInfinity;
            for (int k = 0; k < n; k++)
            {
                rank[k] = k;
                far[k] = float.PositiveInfinity;
                foreach (Ways w in crew.Sheds)
                    far[k] = math.min(far[k], w.ToTrail[net.Order[k]]);
                nearest = math.min(nearest, far[k]);
            }
            for (int k = 0; k < n; k++)
                far[k] = math.floor((far[k] - nearest) / RingM);   // no shed: NaN, all alike
            Array.Sort(rank, (a, b) =>
            {
                GroomTrail p = net.Trails[net.Order[a]], q = net.Trails[net.Order[b]];
                int c = p.IntervalDays.CompareTo(q.IntervalDays);
                if (c == 0) c = far[a].CompareTo(far[b]);
                if (c == 0) c = p.Band.CompareTo(q.Band);
                return c != 0 ? c : a.CompareTo(b);
            });
            for (int k = 0; k < n; k++)
                rank[k] = net.Order[rank[k]];
            return rank;
        }

        private static Crew CrewOf(GroomNetwork net, IReadOnlyList<GroomShed> sheds, out int[] inputOf)
        {
            var pick = new List<int>();
            for (int i = 0; sheds != null && i < sheds.Count; i++)
                if (sheds[i].Groomers > 0 && math.all(math.isfinite(sheds[i].Door)))
                    pick.Add(i);
            pick.Sort((a, b) =>
            {
                int c = sheds[a].Door.x.CompareTo(sheds[b].Door.x);
                if (c == 0) c = sheds[a].Door.y.CompareTo(sheds[b].Door.y);
                if (c == 0) c = sheds[a].Groomers.CompareTo(sheds[b].Groomers);
                return c != 0 ? c : a.CompareTo(b);
            });
            inputOf = pick.ToArray();
            var crew = new Crew { Sheds = new Ways[pick.Count], Groomers = new int[pick.Count] };
            for (int i = 0; i < pick.Count; i++)
            {
                crew.Sheds[i] = WaysFrom(net, sheds[pick[i]].Door);
                crew.Groomers[i] = sheds[pick[i]].Groomers;
            }
            return crew;
        }

        /// <summary>The trails of one night that the served order reaches, in the visiting order, with the steps of each to groom.</summary>
        private static void Night(GroomNetwork net, int[] order, int reached, int night, int[] stepsOf, List<int> trails, List<int> steps)
        {
            Array.Clear(stepsOf, 0, stepsOf.Length);
            for (int k = 0; k < order.Length && k * Grid < reached; k++)
                stepsOf[order[k]] = math.min(Grid, reached - k * Grid);
            trails.Clear();
            steps.Clear();
            foreach (int t in net.Visit)
                if (stepsOf[t] > 0 && net.DueOn(t, night))
                {
                    trails.Add(t);
                    steps.Add(stepsOf[t]);
                }
        }

        /// <summary>One night's trails cut into the machines' chunks. A place is trail x (Grid + 1) + step along the visiting order. A
        /// machine that starts later never ends earlier (dropping a stop never makes a tour longer), so taking as much as fits is best,
        /// and a longer way from any shed never gets more done.</summary>
        private sealed class Cutter
        {
            private readonly GroomNetwork m_Net;
            private readonly Crew m_Crew;
            private readonly int[][] m_Ends;      // per shed: the end of a machine that starts at a place (-1 = not asked yet)
            private readonly float[] m_Cost, m_Next;
            private readonly int[] m_Best;
            private readonly int[] m_By;
            private readonly int m_States;
            public List<int> Trails, Steps;
            public float BudgetM;

            public Cutter(GroomNetwork net, Crew crew)
            {
                m_Net = net;
                m_Crew = crew;
                int widest = 1;
                for (int t = 0; t < net.TrailCount; t++)
                    widest = math.max(widest, net.FirstNode[t + 1] - net.FirstNode[t]);
                m_Cost = new float[widest];
                m_Next = new float[widest];
                m_Ends = new int[crew.Sheds.Length][];
                long states = 1;
                for (int s = 0; s < crew.Sheds.Length; s++)
                {
                    m_Ends[s] = new int[(net.Visit.Length + 1) * (Grid + 1)];
                    states = math.min(states * (crew.Groomers[s] + 1), MaxCombinations + 1);
                }
                m_States = states <= MaxCombinations ? (int)states : 0;
                m_Best = new int[math.max(1, m_States)];
                m_By = new int[math.max(1, m_States)];
            }

            public void Load(List<int> trails, List<int> steps, float budgetM)
            {
                Trails = trails;
                Steps = steps;
                BudgetM = budgetM;
                foreach (int[] e in m_Ends)
                    for (int i = 0; i < e.Length; i++)
                        e[i] = -1;
            }

            public int End => Trails.Count * (Grid + 1);

            /// <summary>Where a machine of shed <paramref name="s"/> that starts at a place has to stop to be home in time.</summary>
            private int EndFrom(int s, int place)
            {
                int known = m_Ends[s][place];
                if (known >= 0)
                    return known;
                return m_Ends[s][place] = Walk(s, place, null);
            }

            /// <summary>The walk behind <see cref="EndFrom"/>. With a tour it also writes the stops (their entry points are set later).</summary>
            private int Walk(int s, int place, GroomTour tour)
            {
                float[] way = m_Crew.Sheds[s].ToNode;
                int k = place / (Grid + 1), step = place % (Grid + 1), before = -1;
                float work = 0f;
                for (; k < Trails.Count; k++, step = 0)
                {
                    int t = Trails[k], first = m_Net.FirstNode[t], count = m_Net.FirstNode[t + 1] - first;
                    Enter(way, before, first, count);
                    float round = float.PositiveInfinity;
                    for (int i = 0; i < count; i++)
                        round = math.min(round, m_Next[i] + way[first + i]);
                    float perStep = WorkM(m_Net.Trails[t].AreaM2) / Grid;
                    int want = Steps[k] - step;
                    int fits = (int)math.floor((BudgetM - work - round) / perStep + 1e-3f);
                    int take = math.clamp(fits, 0, want);
                    if (take > 0)
                    {
                        tour?.Stops.Add(new GroomStop
                        {
                            Trail = t, FromShare = (float)step / Grid, ToShare = (float)(step + take) / Grid, WorkM = take * perStep,
                        });
                    }
                    if (take < want)
                        return k * (Grid + 1) + step + take;
                    work += take * perStep;
                    Array.Copy(m_Next, m_Cost, count);
                    before = t;
                }
                return End;
            }

            /// <summary>The least way to each node of the next trail: from the shed, or from the trail before (straight over the snow, or
            /// by the shed).</summary>
            private void Enter(float[] way, int before, int first, int count)
            {
                if (before < 0)
                {
                    for (int i = 0; i < count; i++)
                        m_Next[i] = way[first + i];
                    return;
                }
                int b0 = m_Net.FirstNode[before], bn = m_Net.FirstNode[before + 1] - b0, n = m_Net.NodeCount;
                float home = float.PositiveInfinity;
                for (int j = 0; j < bn; j++)
                    home = math.min(home, m_Cost[j] + way[b0 + j]);
                for (int i = 0; i < count; i++)
                    m_Next[i] = home + way[first + i];
                for (int j = 0; j < bn; j++)
                {
                    int row = (b0 + j) * n + first;
                    for (int i = 0; i < count; i++)
                        m_Next[i] = math.min(m_Next[i], m_Cost[j] + m_Net.Route[row + i]);
                }
            }

            /// <summary>Every machine once: do they finish the night? <paramref name="chunks"/> (when given) gets each machine's shed and start.</summary>
            public bool Finishes(List<int2> chunks)
            {
                chunks?.Clear();
                if (Trails.Count == 0)
                    return true;
                int sheds = m_Crew.Sheds.Length;
                if (sheds == 0)
                    return false;
                return m_States > 0 ? AllOrders(sheds, chunks) : BestNext(sheds, chunks);
            }

            private bool AllOrders(int sheds, List<int2> chunks)
            {
                // state = how many machines of each shed are out (mixed radix); m_Best = the farthest place they get to together
                m_Best[0] = 0;
                m_By[0] = -1;
                for (int state = 1; state < m_States; state++)
                {
                    m_Best[state] = -1;
                    int radix = 1;
                    for (int s = 0; s < sheds; s++)
                    {
                        int r = m_Crew.Groomers[s] + 1;
                        if (state / radix % r > 0)
                        {
                            int to = EndFrom(s, m_Best[state - radix]);
                            if (to > m_Best[state])
                            {
                                m_Best[state] = to;
                                m_By[state] = s;
                            }
                        }
                        radix *= r;
                    }
                    if (m_Best[state] < End)
                        continue;
                    for (int at = state; chunks != null && at > 0;)
                    {
                        int s = m_By[at], step = 1;
                        for (int k = 0; k < s; k++)
                            step *= m_Crew.Groomers[k] + 1;
                        at -= step;
                        chunks.Add(new int2(s, m_Best[at]));
                    }
                    chunks?.Reverse();
                    return true;
                }
                return false;
            }

            private bool BestNext(int sheds, List<int2> chunks)
            {
                var left = (int[])m_Crew.Groomers.Clone();
                int at = 0;
                while (at < End)
                {
                    int best = -1, to = at;
                    for (int s = 0; s < sheds; s++)
                        if (left[s] > 0 && EndFrom(s, at) > to)
                        {
                            best = s;
                            to = EndFrom(s, at);
                        }
                    if (best < 0)
                        return false;
                    left[best]--;
                    chunks?.Add(new int2(best, at));
                    at = to;
                }
                return true;
            }

            /// <summary>The tour of a machine that starts at a place: the stops, their entry nodes and the ways, traced back from home.</summary>
            public GroomTour TourFrom(int s, int place)
            {
                var tour = new GroomTour();
                Walk(s, place, tour);
                float[] way = m_Crew.Sheds[s].ToNode;
                int stops = tour.Stops.Count, before = -1;
                var cost = new float[stops][];
                for (int k = 0; k < stops; k++)
                {
                    int t = tour.Stops[k].Trail, first = m_Net.FirstNode[t], count = m_Net.FirstNode[t + 1] - first;
                    Enter(way, before, first, count);
                    cost[k] = new float[count];
                    Array.Copy(m_Next, cost[k], count);
                    Array.Copy(m_Next, m_Cost, count);
                    before = t;
                }
                int next = -1;   // the node of the stop after
                for (int k = stops - 1; k >= 0; k--)
                {
                    GroomStop stop = tour.Stops[k];
                    int first = m_Net.FirstNode[stop.Trail], best = 0;
                    float least = float.PositiveInfinity;
                    for (int i = 0; i < cost[k].Length; i++)
                    {
                        float c = cost[k][i] + (next < 0 ? way[first + i] : Between(way, first + i, next));
                        if (c < least)
                        {
                            least = c;
                            best = i;
                        }
                    }
                    if (next < 0)
                        tour.BackM = way[first + best];
                    else
                    {
                        GroomStop after = tour.Stops[k + 1];
                        after.DriveM = Between(way, first + best, next);
                        tour.Stops[k + 1] = after;
                    }
                    next = stop.Node = first + best;
                    stop.EntryM = m_Net.NodeArcM[next];
                    stop.NoRoute = !m_Crew.Sheds[s].ByRoute[m_Net.Component[next]];
                    if (k == 0)
                        stop.DriveM = way[next];
                    tour.Stops[k] = stop;
                }
                tour.TotalM = tour.BackM;
                foreach (GroomStop stop in tour.Stops)
                    tour.TotalM += stop.DriveM + stop.WorkM;
                return tour;
            }

            private float Between(float[] way, int a, int b) => math.min(m_Net.RouteM(a, b), way[a] + way[b]);
        }

        /// <summary>The nights of the cycle that differ: one when every trail is groomed nightly.</summary>
        private static int Nights(GroomNetwork net)
        {
            int n = 1;
            foreach (int t in net.Order)
                n = math.max(n, math.min(GroomNetwork.CycleNights, net.Trails[t].IntervalDays));
            return n;
        }

        /// <summary>The trails the sheds get to. The served order (<see cref="ServedOrder"/>) is filled from the front as far as every
        /// night of the cycle can be finished; the last trail gets the part that fits, the rest gets nothing. So a trail's share is the same
        /// on each of its nights. One more groomer never grooms less. A shed farther from every trail never grooms more in the same served
        /// order; where the nearest-first order turns on the way, a little more is possible (TB-GC3d).</summary>
        public static GroomPlan Assign(GroomNetwork net, IReadOnlyList<GroomShed> sheds)
        {
            Crew crew = CrewOf(net, sheds, out _);
            int[] order = ServedOrder(net, crew);
            return PlanOf(net, crew, order, Reach(net, crew, order));
        }

        private static int Reach(GroomNetwork net, Crew crew, int[] order)
        {
            var found = new int[1];
            foreach (int _ in ReachSteps(net, crew, order, 0, found)) { }
            return found[0];
        }

        /// <summary>The search of <see cref="Reach"/>, one try per step. <paramref name="lo"/> = a reach that is known to fit; the result goes
        /// to <paramref name="found"/>[0].</summary>
        private static IEnumerable<int> ReachSteps(GroomNetwork net, Crew crew, int[] order, int lo, int[] found)
        {
            int all = order.Length * Grid;
            found[0] = lo;
            if (crew.Sheds.Length == 0 || all == 0 || lo >= all)
                yield break;
            var cutter = new Cutter(net, crew);
            var stepsOf = new int[net.TrailCount];
            var trails = new List<int>();
            var steps = new List<int>();
            int nights = Nights(net);
            bool Fits(int reached)
            {
                for (int p = 0; p < nights; p++)
                {
                    Night(net, order, reached, p, stepsOf, trails, steps);
                    cutter.Load(trails, steps, NightBudgetM);
                    if (!cutter.Finishes(null))
                        return false;
                }
                return true;
            }
            yield return lo;
            if (Fits(all))
            {
                found[0] = all;
                yield break;
            }
            int hi = all;   // lo fits, hi does not
            while (hi - lo > 1)
            {
                yield return lo;
                int mid = (lo + hi) >> 1;
                if (Fits(mid))
                    lo = mid;
                else
                    hi = mid;
            }
            found[0] = lo;
        }

        private static GroomPlan PlanOf(GroomNetwork net, Crew crew, int[] order, int reached)
        {
            int n = net.OfInput.Length;
            var plan = new GroomPlan
            {
                Share = new float[n], FromM = new float[n], ToM = new float[n], Order = order, Reached = reached, Whole = reached >= order.Length * Grid,
            };
            for (int k = 0; k < order.Length; k++)
            {
                int t = order[k], i = net.InputOf[t];
                float ha = net.Trails[t].AreaM2 / 10000f / net.Trails[t].IntervalDays;
                int steps = math.clamp(reached - k * Grid, 0, Grid);
                plan.NeedHa += ha;
                plan.DoneHa += ha * steps / Grid;
                plan.Share[i] = (float)steps / Grid;
                if (steps <= 0)
                    continue;
                float len = net.LengthM[t], part = len * steps / Grid;
                // the part a machine reaches first: around the node closest to a shed, so it does not move from night to night
                float from = steps >= Grid ? 0f : math.clamp(net.NodeArcM[NearestNode(net, crew, t)] - part * 0.5f, 0f, len - part);
                plan.FromM[i] = from;
                plan.ToM[i] = steps >= Grid ? len + 1f : from + part;   // the last segment's middle lies inside
            }
            return plan;
        }

        private static int NearestNode(GroomNetwork net, Crew crew, int t)
        {
            int best = net.FirstNode[t];
            float least = float.PositiveInfinity;
            for (int i = net.FirstNode[t]; i < net.FirstNode[t + 1]; i++)
                foreach (Ways w in crew.Sheds)
                    if (w.ToNode[i] < least)
                    {
                        least = w.ToNode[i];
                        best = i;
                    }
            return best;
        }

        // ---- the driving snowcats

        /// <summary>The tours of one night (<paramref name="night"/> = the day count of its evening), one per machine that goes out, in the
        /// order they pass the trails. They cover exactly the plan's trails of that night, and the work is spread over the machines: the
        /// smallest day's budget that still finishes. Empty without a shed.</summary>
        public static List<GroomTour> Tours(GroomNetwork net, IReadOnlyList<GroomShed> sheds, GroomPlan plan, int night)
        {
            var tours = new List<GroomTour>();
            Crew crew = CrewOf(net, sheds, out int[] inputOf);
            if (crew.Sheds.Length == 0 || plan == null || plan.Reached <= 0)
                return tours;
            var cutter = new Cutter(net, crew);
            var trails = new List<int>();
            var steps = new List<int>();
            Night(net, plan.Order, plan.Reached, night, new int[net.TrailCount], trails, steps);
            if (trails.Count == 0)
                return tours;
            var chunks = new List<int2>();
            float budget = NightBudgetM;
            for (float less = budget - 250f; less > 0f; less -= 250f)
            {
                cutter.Load(trails, steps, less);
                if (!cutter.Finishes(null))
                    break;
                budget = less;
            }
            cutter.Load(trails, steps, budget);
            if (!cutter.Finishes(chunks))
                return tours;
            foreach (int2 c in chunks)
            {
                GroomTour tour = cutter.TourFrom(c.x, c.y);
                if (tour.Stops.Count == 0)
                    continue;
                tour.Shed = inputOf[c.x];
                for (int k = 0; k < tour.Stops.Count; k++)
                {
                    GroomStop s = tour.Stops[k];
                    s.Trail = net.InputOf[s.Trail];
                    tour.Stops[k] = s;
                }
                tours.Add(tour);
            }
            return tours;
        }

        /// <summary>The drive over snow to stop <paramref name="k"/> of a tour (k = the stop count: the way home), as runs along trails. The
        /// step from the last point of a run to the first of the next is a join, and from the shed's door to the first run its link.
        /// False = no snow route: the machine appears at the stop.</summary>
        public static bool Drive(GroomNetwork net, float2 door, GroomTour tour, int k, List<GroomLeg> legs)
        {
            legs.Clear();
            if (tour.Stops.Count == 0)
                return false;
            int from = k > 0 ? tour.Stops[k - 1].Node : -1, to = k < tour.Stops.Count ? tour.Stops[k].Node : -1;
            if (from >= 0 && to >= 0)
            {
                List<int> way = net.Way(from, to);
                Ways w = WaysFrom(net, door);
                if (way != null && !(w.ToNode[from] + w.ToNode[to] < net.RouteM(from, to)))
                {
                    AddWay(net, way, legs);
                    return true;
                }
                // by the shed: home and out again
                return FromDoor(net, w, from, true, legs) & FromDoor(net, w, to, false, legs);
            }
            return FromDoor(net, WaysFrom(net, door), math.max(from, to), to < 0, legs);
        }

        private static bool FromDoor(GroomNetwork net, Ways w, int node, bool home, List<GroomLeg> legs)
        {
            float least = float.PositiveInfinity;
            GroomLeg link = default;
            int first = -1;
            foreach (GroomLeg l in w.Links)
                for (int i = net.FirstNode[l.Trail]; i < net.FirstNode[l.Trail + 1]; i++)
                {
                    float d = l.ToM + math.abs(net.NodeArcM[i] - l.FromM) + net.RouteM(i, node);
                    if (d < least)
                    {
                        least = d;
                        link = l;
                        first = i;
                    }
                }
            if (first < 0)
                return false;
            var part = new List<GroomLeg>();
            if (math.abs(link.FromM - net.NodeArcM[first]) > 0.01f)
                part.Add(new GroomLeg { Trail = net.InputOf[link.Trail], FromM = link.FromM, ToM = net.NodeArcM[first] });
            AddWay(net, net.Way(first, node), part);
            if (home)
            {
                part.Reverse();
                for (int i = 0; i < part.Count; i++)
                    part[i] = new GroomLeg { Trail = part[i].Trail, FromM = part[i].ToM, ToM = part[i].FromM };
            }
            legs.AddRange(part);
            return true;
        }

        private static void AddWay(GroomNetwork net, List<int> way, List<GroomLeg> legs)
        {
            for (int i = 1; i < way.Count; i++)
            {
                int a = way[i - 1], b = way[i];
                if (net.NodeTrail[a] != net.NodeTrail[b])
                    continue;
                int t = net.InputOf[net.NodeTrail[a]];
                GroomLeg last = legs.Count > 0 ? legs[legs.Count - 1] : default;
                bool on = legs.Count > 0 && last.Trail == t && math.abs(last.ToM - net.NodeArcM[a]) < 0.01f &&
                          math.sign(last.ToM - last.FromM) == math.sign(net.NodeArcM[b] - net.NodeArcM[a]);
                if (on)
                    legs[legs.Count - 1] = new GroomLeg { Trail = t, FromM = last.FromM, ToM = net.NodeArcM[b] };
                else
                    legs.Add(new GroomLeg { Trail = t, FromM = net.NodeArcM[a], ToM = net.NodeArcM[b] });
            }
        }

        // ---- the coverage colors

        /// <summary>The colors while a shed is placed (<paramref name="selected"/> = -1, <paramref name="door"/> = the ghost's door) or
        /// selected (its index in <paramref name="sheds"/>: "first" is then its next groomer). <paramref name="now"/> = Assign of the sheds
        /// that exist. Per trail of the caller's list.</summary>
        public static CoverageLook[] Look(GroomNetwork net, IReadOnlyList<GroomShed> sheds, GroomPlan now, float2 door, int selected = -1)
        {
            var look = new CoverageLook[net.OfInput.Length];
            foreach (int _ in LookSteps(net, sheds, now, door, selected, look)) { }
            return look;
        }

        /// <summary><see cref="Look"/> in small steps, for a ghost that moves: enumerate it to the end, then read <paramref name="look"/> (one
        /// entry per trail of the caller's list). Net, sheds and plan must not change until then.</summary>
        public static IEnumerable<int> LookSteps(GroomNetwork net, IReadOnlyList<GroomShed> sheds, GroomPlan now, float2 door, int selected, CoverageLook[] look)
        {
            var list = new List<GroomShed>();
            for (int i = 0; sheds != null && i < sheds.Count; i++)
                list.Add(sheds[i]);
            int own = selected >= 0 && selected < list.Count ? selected : list.Count, have = own < list.Count ? list[own].Groomers : 0;
            var full = new GroomShed { Door = own < list.Count ? list[own].Door : door, Groomers = MaxGroomers };
            if (own < list.Count)
                list[own] = full;
            else
                list.Add(full);
            int[] inputOf = Array.Empty<int>();
            Crew crew = now.Whole ? null : CrewOf(net, list, out inputOf);
            own = Array.IndexOf(inputOf, own);   // -1: the door is no point
            yield return 0;
            int[] order = crew == null || own < 0 ? Array.Empty<int>() : ServedOrder(net, crew);
            yield return 0;
            var found = new int[1];
            int first = 0, all = 0;
            if (have < MaxGroomers && order.Length > 0)
            {
                crew.Groomers[own] = have + 1;
                foreach (int s in ReachSteps(net, crew, order, 0, found))
                    yield return s;
                first = found[0];
                crew.Groomers[own] = MaxGroomers;    // one more groomer never grooms less
                foreach (int s in ReachSteps(net, crew, order, first, found))
                    yield return s;
                all = found[0];
            }
            foreach (int t in net.Order)
                look[net.InputOf[t]] = now.Share[net.InputOf[t]] >= CoveredShare ? CoverageLook.Covered : CoverageLook.Not;
            for (int k = 0; k < order.Length; k++)
            {
                int i = net.InputOf[order[k]];
                if (look[i] == CoverageLook.Not && all - k * Grid >= CoveredShare * Grid)
                    look[i] = first - k * Grid >= CoveredShare * Grid ? CoverageLook.ByFirst : CoverageLook.ByAll;
            }
        }
    }
}
