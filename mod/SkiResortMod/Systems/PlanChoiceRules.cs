// The Resort Planner's plans to pick from: up to three sizes of one planned resort (First, Growing, Whole). One scan finds the whole
// mountain. The two smaller plans are parts of it, so they cost no second scan, and a smaller plan grows into the next one.
// A part is a set of lifts with their trails, plus every trail and cat track those lifts need: the way down of each trail, the way
// to a lift that starts up the mountain, and one way home per lift where the whole plan has one. It reads ResortPlan.Graph.
// A size that is not clearly different from the next one is left out, so flat or small ground gives one or two plans.
// Pure (System, Unity.Mathematics), on the scan's worker thread (QuickRunsScanJob). Linked into tests/AutoGenBatch.
// Engine notes: EngineNotes/ResortPlanner.md (Plans to pick from)

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public enum PlanSize : byte { First, Growing, Whole }

    /// <summary>One plan to pick: which lifts and which runs of the scan's result it holds.</summary>
    public sealed class PlanChoice
    {
        public PlanSize Size;
        public bool[] Lifts;       // by ResortPlan.Lifts index
        public bool[] Runs;        // by AutoPlanResult.Runs index
        public int LiftCount, Trails;   // Trails = pistes, cat tracks not counted
        public long Price;         // lifts plus the area fees: the measure the sizes are compared with, not the price shown
        public int Tracks;
        public readonly int[] Count = new int[5];   // trails by SlopeBand, cat tracks not counted
        public int EuGreen;        // of Count[Green]: green in European grading too
        public double Skiers;      // a day, once served
        public string[] Map;       // PlanChoiceMap's paths
    }

    public static class PlanChoiceRules
    {
        public const int FirstTrails = 4, FirstTrailsMin = 2;   // the first plan's trails, and the fewest it may have
        public const int GrowingLiftsMin = 2, GrowingLiftsMax = 4;
        public const double GrowingShare = 0.45;     // of the whole plan's lifts
        public const double GrowingTrails = 0.5;     // of the whole plan's trails, the easiest first
        public const int TrailsPerLift = 2;          // each lift of a plan gets this many before the other trails are shared out
        /// <summary>A plan is shown only when the next larger one costs this many times as much and has this many times the trails.</summary>
        public const double StepRatio = 1.4, TrailRatio = 1.25;
        private const double WaitsFactor = 1.6;      // the first plan avoids a lift the build queue leaves to the player
        private const float TransferM = 80f;         // a lift that starts this close to another lift's top is reached without a trail

        /// <summary>The plans of a result, smallest first. Empty without a plan, one entry (Whole) when no smaller part stands on its own.</summary>
        public static PlanChoice[] Of(AutoPlanResult r)
        {
            ResortPlan plan = r?.Resort;
            if (plan == null || r.Status != AutoPlanStatus.Ok || r.Runs.Count == 0)
                return new PlanChoice[0];
            var net = new Net(r);
            PlanChoice whole = net.Whole();
            var list = new List<PlanChoice>();
            PlanChoice first = net.First(whole);
            PlanChoice growing = net.Growing(first, whole);
            if (first != null)
                list.Add(first);
            if (growing != null)
                list.Add(growing);
            list.Add(whole);
            return list.ToArray();
        }

        /// <summary>The tool's switches that show one plan: lifts off by key, single runs off by id, and runs that stay on although their lift
        /// is off (another lift's way down runs over them). The sets are replaced.</summary>
        public static void Toggles(AutoPlanResult r, PlanChoice choice, HashSet<uint> offLifts, HashSet<int> offIds, HashSet<int> keepIds)
        {
            offLifts.Clear();
            offIds.Clear();
            keepIds.Clear();
            var offPods = new HashSet<uint>();
            for (int l = 0; l < choice.Lifts.Length; l++)
                if (!choice.Lifts[l])
                    offLifts.Add(r.Resort.Lifts[l].Key);
            for (int i = 0; i < choice.Runs.Length; i++)
            {
                bool leftOut = QuickRunsPlanRules.LeftOut(r.Resort, i, offPods, offLifts);
                if (choice.Runs[i] && leftOut)
                    keepIds.Add(r.Runs[i].Id);
                else if (!choice.Runs[i] && !leftOut)
                    offIds.Add(r.Runs[i].Id);
            }
        }

        /// <summary>The switches still show the plan as it was picked: the player changed no lift and no trail since.</summary>
        public static bool Untouched(AutoPlanResult r, PlanChoice choice, HashSet<uint> offPods, HashSet<uint> offLifts, HashSet<int> offIds, HashSet<int> keepIds)
        {
            for (int l = 0; l < choice.Lifts.Length; l++)
                if (choice.Lifts[l] != QuickRunsPlanRules.LiftOn(r.Resort, l, offPods, offLifts))
                    return false;
            for (int i = 0; i < choice.Runs.Length; i++)
                if (choice.Runs[i] != QuickRunsPlanRules.RunOn(r, i, offPods, offLifts, offIds, keepIds))
                    return false;
            return true;
        }

        /// <summary>The place of a size in the list, or -1.</summary>
        public static int IndexOf(PlanChoice[] choices, PlanSize size)
        {
            for (int i = 0; choices != null && i < choices.Length; i++)
                if (choices[i].Size == size)
                    return i;
            return -1;
        }

        /// <summary>The larger plan is clearly larger: a player sees it at once.</summary>
        private static bool Steps(PlanChoice small, PlanChoice large) =>
            small.Price > 0 && large.Price >= small.Price * StepRatio && large.LiftCount > small.LiftCount && large.Trails >= small.Trails * TrailRatio;

        /// <summary>The plan's graph (RunsFirstRealizer.Graph node numbers) as run lists.</summary>
        private sealed class Net
        {
            private readonly AutoPlanResult m_R;
            private readonly ResortPlan m_Plan;
            private readonly int m_L, m_A;
            private readonly List<int>[] m_Top, m_Next, m_ToLift, m_Ride;
            private readonly bool[] m_Base, m_Track;
            private readonly float[] m_Cost;     // meters, a harder run counts longer: a way home prefers the easy side
            private readonly int[] m_Group;      // the run's lift, -1 = links and ways home
            private readonly int[] m_Fee;

            public Net(AutoPlanResult r)
            {
                m_R = r;
                m_Plan = r.Resort;
                m_L = m_Plan.Lifts.Length;
                m_A = r.Runs.Count;
                m_Top = Lists(m_L);
                m_Next = Lists(m_A);
                m_ToLift = Lists(m_A);
                m_Ride = Lists(m_A);
                m_Base = new bool[m_L];
                m_Track = new bool[m_A];
                m_Cost = new float[m_A];
                m_Group = new int[m_A];
                m_Fee = new int[m_A];
                for (int l = 0; l < m_L; l++)
                {
                    int pad = m_Plan.Lifts[l].BottomPad;
                    m_Base[l] = pad >= 0 && pad < m_Plan.Pads.Length && (m_Plan.Pads[pad].IsBase || m_Plan.Pads[pad].TouchesBase);
                }
                for (int i = 0; i < m_A; i++)
                {
                    AutoRun run = r.Runs[i];
                    m_Track[i] = RunFeatures.FromKind((int)run.Kind).IsCatTrack;
                    m_Cost[i] = math.max(1f, run.LengthM) * (run.Band <= SlopeBand.Green ? 1f : run.Band == SlopeBand.Blue ? 1.2f : run.Band == SlopeBand.Black ? 2f : 3f);
                    m_Group[i] = i < m_Plan.RunLift.Length ? m_Plan.RunLift[i] : -1;
                    m_Fee[i] = QuickRunsRules.FeeOf(run.Kind, run.AreaM2);
                }
                int entry = 2 * m_L, exit = entry + m_A, ride = exit + m_A;
                foreach (PlanEdge e in m_Plan.Graph)
                {
                    if (e.From < m_L && e.To >= entry && e.To < exit)
                        m_Top[e.From].Add(e.To - entry);
                    else if (e.From >= exit && e.From < ride)
                    {
                        if (e.To >= entry && e.To < exit)
                            m_Next[e.From - exit].Add(e.To - entry);
                        else if (e.To >= m_L && e.To < entry)
                            m_ToLift[e.From - exit].Add(e.To - m_L);
                        else if (e.To >= ride)
                            m_Ride[e.From - exit].Add(e.To - ride);
                    }
                }
            }

            private static List<int>[] Lists(int n)
            {
                var a = new List<int>[n];
                for (int i = 0; i < n; i++)
                    a[i] = new List<int>();
                return a;
            }

            // ------------------------------------------------------------ the three sizes

            public PlanChoice Whole()
            {
                var lifts = new bool[m_L];
                var runs = new bool[m_A];
                for (int l = 0; l < m_L; l++)
                    lifts[l] = true;
                for (int i = 0; i < m_A; i++)
                    runs[i] = true;
                return Make(PlanSize.Whole, lifts, runs);
            }

            /// <summary>One lift from the valley with up to FirstTrails trails: the cheapest, where easy trails count for more.</summary>
            public PlanChoice First(PlanChoice whole)
            {
                PlanChoice best = null;
                double bestScore = double.PositiveInfinity;
                for (int l = 0; m_L >= 2 && l < m_L; l++)
                {
                    if (!m_Base[l])
                        continue;
                    PlanChoice c = Part(PlanSize.First, new List<int> { l }, FirstTrails, null);
                    if (c == null || c.Trails < FirstTrailsMin || !Steps(c, whole))
                        continue;
                    int[] n = c.Count;
                    PlanLift lift = m_Plan.Lifts[l];
                    double hard = (0.2 * n[2] + n[3] + 2.0 * n[4]) / c.Trails;   // 0 = all green, 2 = all double black
                    double score = c.Price * (1.0 + hard) * (1.0 + 0.1 * Math.Max(0, FirstTrails - c.Trails)) *
                                   (lift.HandFit && !lift.BuildsFlagged ? WaitsFactor : 1.0);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = c;
                    }
                }
                return best;
            }

            /// <summary>The first plan's lift and the lifts that add the most easy skiing for their price, two to four in all. Null when it
            /// would cost nearly as much as the whole mountain, or hardly more than the first plan.</summary>
            public PlanChoice Growing(PlanChoice first, PlanChoice whole)
            {
                if (m_L <= GrowingLiftsMin)
                    return null;
                int want = math.min(math.clamp((int)Math.Round(GrowingShare * m_L), GrowingLiftsMin, GrowingLiftsMax), m_L - 1);
                int most = math.max(FirstTrails + 1, (int)Math.Round(GrowingTrails * whole.Trails));
                var set = new List<int>();
                for (int l = 0; first != null && l < m_L; l++)
                    if (first.Lifts[l])
                        set.Add(l);
                PlanChoice now = null;
                while (set.Count < want)
                {
                    PlanChoice best = null;
                    double bestScore = double.NegativeInfinity;
                    int add = -1;
                    for (int l = 0; l < m_L; l++)
                    {
                        if (set.Contains(l))
                            continue;
                        set.Add(l);
                        PlanChoice c = Part(PlanSize.Growing, set, most, first);
                        set.RemoveAt(set.Count - 1);
                        if (c == null || !Steps(c, whole))
                            continue;
                        double score = Skiing(c) / Math.Max(1.0, c.Price) * (set.Count == 0 || Joined(set, l, c.Runs) ? 1.0 : 0.6);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = c;
                            add = l;
                        }
                    }
                    if (add < 0)
                        break;
                    set.Add(add);
                    now = best;
                }
                if (now == null || now.LiftCount < GrowingLiftsMin || (first != null && !Steps(first, now)))
                    return null;
                return now;
            }

            /// <summary>Kilometers of trail, easy ones counted higher, and more for each color.</summary>
            private double Skiing(PlanChoice c)
            {
                double km = 0.0;
                for (int i = 0; i < m_A; i++)
                    if (c.Runs[i] && !m_Track[i])
                    {
                        SlopeBand b = m_R.Runs[i].Band;
                        km += m_R.Runs[i].LengthM / 1000.0 * (b <= SlopeBand.Green ? 1.5 : b == SlopeBand.Blue ? 1.25 : b == SlopeBand.Black ? 0.6 : 0.25);
                    }
                int[] n = c.Count;
                int colors = (n[1] > 0 ? 1 : 0) + (n[2] > 0 ? 1 : 0) + (n[3] + n[4] > 0 ? 1 : 0);
                return km * (1.0 + 0.15 * colors);
            }

            /// <summary>The new lift and the others share the mountain: a kept trail of one side goes on to the other side's lift or trail.</summary>
            private bool Joined(List<int> set, int add, bool[] runs)
            {
                for (int i = 0; i < m_A; i++)
                {
                    if (!runs[i])
                        continue;
                    bool mine = m_Group[i] == add, theirs = m_Group[i] >= 0 && set.Contains(m_Group[i]);
                    if (!mine && !theirs)
                        continue;
                    foreach (int l in m_ToLift[i])
                        if (mine ? set.Contains(l) : l == add)
                            return true;
                    foreach (int k in m_Next[i])
                        if (runs[k] && (mine ? m_Group[k] >= 0 && set.Contains(m_Group[k]) : m_Group[k] == add))
                            return true;
                }
                return false;
            }

            private PlanChoice Make(PlanSize size, bool[] lifts, bool[] runs)
            {
                var c = new PlanChoice { Size = size, Lifts = lifts, Runs = runs };
                for (int l = 0; l < m_L; l++)
                    if (lifts[l])
                    {
                        c.LiftCount++;
                        c.Price += Math.Max(0L, m_Plan.Lifts[l].Cost);
                    }
                for (int i = 0; i < m_A; i++)
                    if (runs[i])
                    {
                        c.Price += m_Fee[i];
                        AutoRun run = m_R.Runs[i];
                        c.Skiers += QuickRunsRules.SkiersOf(run.Kind, run.Band, run.AreaM2);
                        if (m_Track[i])
                        {
                            c.Tracks++;
                            continue;
                        }
                        c.Trails++;
                        int band = math.clamp((int)run.Band, 0, 4);
                        c.Count[band]++;
                        if (band == (int)SlopeBand.Green && DisplayUnits.EuClassOf(band, run.RatingGrade * 100f) == EuClass.Green)
                            c.EuGreen++;
                    }
                return c;
            }

            // ------------------------------------------------------------ a part of the plan that stands on its own

            /// <summary>The lifts of <paramref name="set"/> (in build order) with their trails and what those need. <paramref name="most"/>:
            /// at most about this many trails, the easiest first, after TrailsPerLift for each lift. <paramref name="smaller"/>: a smaller
            /// plan whose trails this one holds too. Null when a lift up the mountain cannot be reached.</summary>
            private PlanChoice Part(PlanSize size, List<int> set, int most, PlanChoice smaller)
            {
                var lifts = new bool[m_L];
                var keep = smaller != null ? (bool[])smaller.Runs.Clone() : new bool[m_A];
                foreach (int l in set)
                {
                    if (!m_Base[l] && !Feed(set, lifts, l, keep))
                        return null;
                    lifts[l] = true;
                }
                // The trails skiers of these lifts reach over the lifts' own trails and the links between them
                var parent = new int[m_A];
                var seen = new bool[m_A];
                var order = new List<int>();
                foreach (int l in set)
                    foreach (int i in m_Top[l])
                        if (!seen[i] && Allowed(i, lifts, keep))
                        {
                            seen[i] = true;
                            parent[i] = -1;
                            order.Add(i);
                        }
                for (int q = 0; q < order.Count; q++)
                    foreach (int k in m_Next[order[q]])
                        if (!seen[k] && Allowed(k, lifts, keep))
                        {
                            seen[k] = true;
                            parent[k] = order[q];
                            order.Add(k);
                        }
                int[] down = Routes(i => Ends(i, lifts, false), out float[] _);
                var own = new List<int>();
                foreach (int i in order)
                    if (m_Group[i] >= 0 && lifts[m_Group[i]] && !m_Track[i])
                        own.Add(i);
                own.Sort((a, b) =>
                {
                    int c = m_R.Runs[a].Band.CompareTo(m_R.Runs[b].Band);
                    c = c != 0 ? c : m_R.Runs[b].LengthM.CompareTo(m_R.Runs[a].LengthM);
                    return c != 0 ? c : a.CompareTo(b);
                });
                int trails = smaller?.Trails ?? 0;
                var given = new int[m_L];
                for (int round = 0; round < 2; round++)
                    foreach (int i in own)
                    {
                        if (trails >= most)
                            break;
                        if (keep[i] || (round == 0 && given[m_Group[i]] >= TrailsPerLift))
                            continue;
                        given[m_Group[i]]++;
                        for (int p = i; p >= 0 && !keep[p]; p = parent[p])
                            trails += Take(p, keep);
                        trails += TakeRoute(i, down, keep);
                    }
                // One way home per lift, where the whole plan has one
                int[] home = Routes(i => Ends(i, lifts, true), out float[] cost);
                foreach (int l in set)
                    if (!HomeKept(l, lifts, keep))
                    {
                        int from = Cheapest(m_Top[l], cost);
                        if (from >= 0)
                        {
                            Take(from, keep);
                            TakeRoute(from, home, keep);
                        }
                    }
                return Make(size, lifts, keep);
            }

            private bool Allowed(int i, bool[] lifts, bool[] keep) => keep[i] || m_Group[i] < 0 || lifts[m_Group[i]];

            private int Take(int i, bool[] keep)
            {
                if (keep[i])
                    return 0;
                keep[i] = true;
                return m_Track[i] ? 0 : 1;
            }

            private int TakeRoute(int i, int[] next, bool[] keep)
            {
                int n = 0;
                for (int k = next[i]; k >= 0; k = next[k])
                    n += Take(k, keep);
                return n;
            }

            private static int Cheapest(List<int> runs, float[] cost)
            {
                int best = -1;
                foreach (int i in runs)
                    if (!float.IsPositiveInfinity(cost[i]) && (best < 0 || cost[i] < cost[best]))
                        best = i;
                return best;
            }

            /// <summary>The run ends where a skier goes on: the valley, a lift of the plan (home: one that starts in the valley), or the top
            /// of a cabin lift of the plan that rides down.</summary>
            private bool Ends(int i, bool[] lifts, bool home)
            {
                if (m_R.Runs[i].TouchesBase)
                    return true;
                foreach (int l in m_ToLift[i])
                    if (lifts[l] && (!home || m_Base[l]))
                        return true;
                foreach (int l in m_Ride[i])
                    if (lifts[l])
                        return true;
                return false;
            }

            /// <summary>The way to a lift that starts up the mountain, from the tops of the lifts taken before it.</summary>
            private bool Feed(List<int> set, bool[] lifts, int to, bool[] keep)
            {
                foreach (int l in set)
                    if (lifts[l] && math.distance(m_Plan.Lifts[l].Top.xz, m_Plan.Lifts[to].Bottom.xz) <= TransferM)
                        return true;
                int[] next = Routes(i => m_ToLift[i].Contains(to), out float[] cost);
                int from = -1;
                foreach (int l in set)
                {
                    if (!lifts[l])
                        continue;
                    int c = Cheapest(m_Top[l], cost);
                    if (c >= 0 && (from < 0 || cost[c] < cost[from]))
                        from = c;
                }
                if (from < 0)
                    return false;
                Take(from, keep);
                TakeRoute(from, next, keep);
                return true;
            }

            private bool HomeKept(int lift, bool[] lifts, bool[] keep)
            {
                var seen = new bool[m_A];
                var open = new Stack<int>();
                foreach (int i in m_Top[lift])
                    if (keep[i])
                    {
                        seen[i] = true;
                        open.Push(i);
                    }
                while (open.Count > 0)
                {
                    int i = open.Pop();
                    if (Ends(i, lifts, true))
                        return true;
                    foreach (int k in m_Next[i])
                        if (keep[k] && !seen[k])
                        {
                            seen[k] = true;
                            open.Push(k);
                        }
                }
                return false;
            }

            /// <summary>Per run the next run on the cheapest way to a run that ends (Dijkstra from the ends up), -1 at an end or with no way.
            /// Ties go to the lower run index.</summary>
            private int[] Routes(Func<int, bool> ends, out float[] cost)
            {
                var next = new int[m_A];
                var done = new bool[m_A];
                cost = new float[m_A];
                for (int i = 0; i < m_A; i++)
                {
                    next[i] = -1;
                    cost[i] = ends(i) ? m_Cost[i] : float.PositiveInfinity;
                }
                var before = Lists(m_A);
                for (int i = 0; i < m_A; i++)
                    foreach (int k in m_Next[i])
                        before[k].Add(i);
                for (int step = 0; step < m_A; step++)
                {
                    int at = -1;
                    for (int i = 0; i < m_A; i++)
                        if (!done[i] && !float.IsPositiveInfinity(cost[i]) && (at < 0 || cost[i] < cost[at]))
                            at = i;
                    if (at < 0)
                        break;
                    done[at] = true;
                    foreach (int i in before[at])
                        if (!done[i] && cost[at] + m_Cost[i] < cost[i])
                        {
                            cost[i] = cost[at] + m_Cost[i];
                            next[i] = at;
                        }
                }
                return next;
            }
        }
    }
}
