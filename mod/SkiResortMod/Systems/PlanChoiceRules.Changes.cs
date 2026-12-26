// The player's own changes to a picked plan: which lifts and trails he switched since the pick, by lift key and run id. They are kept apart
// from the switches, so another scan of the region (the ground moved, a feature chip, Undo) gets them again on top of its own plans.
// A lift that goes on or off takes the rest along: Net.Around keeps every lift reached and every trail with a way on.
// The warnings of the plan as it is switched are here too: the planner's own describe the whole mountain.
// Pure (System, Unity.Mathematics). Linked into tests/AutoGenBatch.
// Engine notes: EngineNotes/ResortPlanner.md (Plans to pick from)

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What the player switched since the pick: on or off by PlanLift.Key and by AutoRun.Id. A key or an id another plan does not
    /// have says nothing there.</summary>
    public sealed class PlanChanges
    {
        public readonly Dictionary<uint, bool> Lifts = new Dictionary<uint, bool>();
        public readonly Dictionary<int, bool> Runs = new Dictionary<int, bool>();
        public bool NoLinks;   // the links and ways home are off as a group

        public void Clear()
        {
            Lifts.Clear();
            Runs.Clear();
            NoLinks = false;
        }
    }

    public static partial class PlanChoiceRules
    {
        /// <summary>The picked plan with the player's changes, or the pick itself when they change nothing in it. Single trails come last: a
        /// trail he left out stays out, whatever needs it.</summary>
        public static PlanChoice Changed(AutoPlanResult r, PlanChoice pick, PlanChanges changes)
        {
            bool[] lifts = null, runs = null;
            for (int l = 0; l < pick.Lifts.Length; l++)
                if (changes.Lifts.TryGetValue(r.Resort.Lifts[l].Key, out bool on) && on != pick.Lifts[l])
                    (lifts = lifts ?? (bool[])pick.Lifts.Clone())[l] = on;
            Net net = null;
            if (lifts != null)
            {
                net = new Net(r);
                runs = net.Around(pick, lifts);
            }
            for (int i = 0; i < pick.Runs.Length; i++)
            {
                bool was = (runs ?? pick.Runs)[i];
                if (!changes.Runs.TryGetValue(r.Runs[i].Id, out bool on))
                    on = was && !(changes.NoLinks && r.Resort.RunLift[i] < 0);
                if (on != was)
                    (runs = runs ?? (bool[])pick.Runs.Clone())[i] = on;
            }
            return runs == null ? pick : (net ?? new Net(r)).Make(pick.Size, lifts ?? pick.Lifts, runs);
        }

        /// <summary>The player switches a lift. On: the lifts skiers need to get to it come on too, the cheapest way. Off: the lifts only it
        /// leads to go off with it (Changed), and come back with it. Returns whether the lift is on now.</summary>
        public static bool SwitchLift(AutoPlanResult r, PlanChoice pick, PlanChanges changes, int lift)
        {
            PlanChoice now = Changed(r, pick, changes);
            bool on = !now.Lifts[lift];
            if (on)
                foreach (int l in new Net(r).WayTo(lift, now.Lifts))
                    Set(changes.Lifts, r.Resort.Lifts[l].Key, true, pick.Lifts[l]);
            else
                Set(changes.Lifts, r.Resort.Lifts[lift].Key, false, pick.Lifts[lift]);
            return on;
        }

        /// <summary>The player switches one trail, and nothing else moves. Returns whether it is on now.</summary>
        public static bool SwitchRun(AutoPlanResult r, PlanChoice pick, PlanChanges changes, int run)
        {
            int id = r.Runs[run].Id;
            bool on = !Changed(r, pick, changes).Runs[run];
            changes.Runs.Remove(id);
            Set(changes.Runs, id, on, Changed(r, pick, changes).Runs[run]);
            return on;
        }

        private static void Set<T>(Dictionary<T, bool> changes, T key, bool on, bool without)
        {
            if (on == without)
                changes.Remove(key);
            else
                changes[key] = on;
        }

        /// <summary>The planner's warnings for the lifts and runs that are on. What the slope or the region does not give stays as the scan
        /// says it. What a trail or a lift does counts only for those in the plan.</summary>
        public static AutoPlanWarning Warnings(AutoPlanResult r, bool[] lifts, bool[] runs)
        {
            if (r.Resort == null || (Array.TrueForAll(lifts, x => x) && Array.TrueForAll(runs, x => x)))
                return r.Warnings;
            return (r.Warnings & ~(AutoPlanWarning.CrossesCatTrack | AutoPlanWarning.Download | AutoPlanWarning.DeadEnd | AutoPlanWarning.NoWayToBottom)) |
                   new Net(r).Warnings(lifts, runs);
        }

        private sealed partial class Net
        {
            private bool[,] m_Leads;     // [a, b]: skiers get from the top of lift a to the bottom of lift b

            private bool Leads(int a, int b)
            {
                if (m_Leads == null)
                {
                    m_Leads = new bool[m_L, m_L];
                    for (int to = 0; to < m_L; to++)
                    {
                        Routes(i => m_ToLift[i].Contains(to), out float[] cost);
                        for (int from = 0; from < m_L; from++)
                            m_Leads[from, to] = from != to && (Transfer(from, to) || Cheapest(m_Top[from], cost) >= 0);
                    }
                }
                return m_Leads[a, b];
            }

            /// <summary>The lifts of <paramref name="want"/> in an order skiers can reach them, from the valley up. A lift even the whole
            /// plan does not reach counts as reached.</summary>
            private List<int> Reached(bool[] want)
            {
                var all = new List<int>();
                for (int pass = 0; pass < 2; pass++)
                {
                    var on = new List<int>();
                    for (int l = 0; l < m_L; l++)
                        if (pass == 0 ? m_Base[l] : want[l] && (m_Base[l] || !all.Contains(l)))
                            on.Add(l);
                    for (int q = 0; q < on.Count; q++)
                        for (int l = 0; l < m_L; l++)
                            if ((pass == 0 || want[l]) && !on.Contains(l) && Leads(on[q], l))
                                on.Add(l);
                    if (pass == 1)
                        return on;
                    all = on;
                }
                return all;
            }

            /// <summary>The lifts to switch on for <paramref name="lift"/>, itself included: the cheapest way from the valley or a lift that is on.</summary>
            public List<int> WayTo(int lift, bool[] on)
            {
                var cost = new long[m_L];
                var from = new int[m_L];
                long Price(int l) => on[l] ? 0L : Math.Max(1L, m_Plan.Lifts[l].Cost);
                for (int l = 0; l < m_L; l++)
                {
                    from[l] = -1;
                    cost[l] = on[l] ? 0L : m_Base[l] ? Price(l) : long.MaxValue;
                }
                for (bool more = true; more;)
                {
                    more = false;
                    for (int a = 0; a < m_L; a++)
                        for (int b = 0; cost[a] != long.MaxValue && b < m_L; b++)
                            if (cost[a] + Price(b) < cost[b] && Leads(a, b))
                            {
                                cost[b] = cost[a] + Price(b);
                                from[b] = a;
                                more = true;
                            }
                }
                var way = new List<int>();
                for (int l = lift; l >= 0 && !on[l]; l = from[l])
                    way.Add(l);
                return way;
            }

            /// <summary>The runs of the picked plan when these lifts are on instead. <paramref name="lifts"/> loses the ones skiers do not reach
            /// any more. A new lift brings its trails, a trail that lost its way on gets another one or goes, and so do links nobody reaches.</summary>
            public bool[] Around(PlanChoice pick, bool[] lifts)
            {
                List<int> set = Reached(lifts);
                for (int l = 0; l < m_L; l++)
                    lifts[l] = set.Contains(l);
                var keep = new bool[m_A];
                for (int i = 0; i < m_A; i++)
                {
                    int g = m_Group[i];
                    keep[i] = g < 0 ? pick.Runs[i] : lifts[g] && (pick.Runs[i] || !pick.Lifts[g]);
                }
                var before = new bool[m_L];
                foreach (int l in set)
                {
                    if (!m_Base[l] && !Walks(before, keep, i => m_ToLift[i].Contains(l)))
                        Feed(set, before, l, keep);
                    before[l] = true;
                }
                var whole = new bool[m_L];
                for (int l = 0; l < m_L; l++)
                    whole[l] = true;
                Routes(i => Ends(i, whole, false), out float[] wholeWay);
                bool[] wholeSeen = Seen(whole, i => true, out int[] _);
                // Every trail: a way to it and a way on
                int[] down = Routes(i => Ends(i, lifts, false), out float[] way);
                bool[] seen = Seen(lifts, i => Allowed(i, lifts, keep), out int[] parent), trails = (bool[])keep.Clone();
                for (int i = 0; i < m_A; i++)
                {
                    if (!trails[i] || m_Group[i] < 0)
                        continue;
                    if ((float.IsPositiveInfinity(way[i]) && !float.IsPositiveInfinity(wholeWay[i])) || (!seen[i] && wholeSeen[i]))
                    {
                        keep[i] = false;
                        continue;
                    }
                    for (int p = seen[i] ? parent[i] : -1; p >= 0 && !keep[p]; p = parent[p])
                        Take(p, keep);
                    if (!GoesOn(lifts, keep)[i])
                        TakeRoute(i, down, keep);
                }
                WaysHome(set, lifts, keep);
                // Links nobody reaches or that lead nowhere now
                bool[] on = GoesOn(lifts, keep), here = Seen(lifts, i => keep[i], out int[] _);
                for (int i = 0; i < m_A; i++)
                    if ((!on[i] && !float.IsPositiveInfinity(wholeWay[i])) || (!here[i] && wholeSeen[i]))
                        keep[i] = false;
                // What went on only as one of those, on ground the whole plan leaves loose too
                for (bool more = true; more;)
                {
                    more = false;
                    for (int i = 0; i < m_A; i++)
                        if (keep[i] && m_Next[i].Count + m_ToLift[i].Count + m_Ride[i].Count > 0 && !Ends(i, lifts, false) && !m_Next[i].Exists(k => keep[k]))
                        {
                            keep[i] = false;
                            more = true;
                        }
                }
                return keep;
            }

            /// <summary>The runs skiers reach from the tops of these lifts over allowed runs, each with the run before it (-1 at a top).</summary>
            private bool[] Seen(bool[] lifts, Func<int, bool> allowed, out int[] parent)
            {
                var seen = new bool[m_A];
                parent = new int[m_A];
                var order = new List<int>();
                for (int l = 0; l < m_L; l++)
                    foreach (int i in m_Top[l])
                        if (lifts[l] && !seen[i] && allowed(i))
                        {
                            seen[i] = true;
                            parent[i] = -1;
                            order.Add(i);
                        }
                for (int q = 0; q < order.Count; q++)
                    foreach (int k in m_Next[order[q]])
                        if (!seen[k] && allowed(k))
                        {
                            seen[k] = true;
                            parent[k] = order[q];
                            order.Add(k);
                        }
                return seen;
            }

            /// <summary>From the tops of these lifts skiers come to a kept run that ends as asked.</summary>
            private bool Walks(bool[] lifts, bool[] keep, Func<int, bool> ends)
            {
                bool[] seen = Seen(lifts, i => keep[i], out int[] _);
                for (int i = 0; i < m_A; i++)
                    if (seen[i] && ends(i))
                        return true;
                return false;
            }

            /// <summary>Per kept run: over kept runs it comes to the valley, a lift that is on, or a cabin lift that rides down.</summary>
            private bool[] GoesOn(bool[] lifts, bool[] keep)
            {
                var on = new bool[m_A];
                for (bool more = true; more;)
                {
                    more = false;
                    for (int i = m_A - 1; i >= 0; i--)
                        if (keep[i] && !on[i] && (Ends(i, lifts, false) || m_Next[i].Exists(k => on[k])))
                            on[i] = more = true;
                }
                return on;
            }

            public AutoPlanWarning Warnings(bool[] lifts, bool[] runs)
            {
                AutoPlanWarning w = AutoPlanWarning.None;
                for (int i = 0; i < m_A; i++)
                {
                    if (!runs[i])
                        continue;
                    if (!m_Track[i] && m_R.Runs[i].CrossesCatTrack)
                        w |= AutoPlanWarning.CrossesCatTrack;
                    if (!Ends(i, lifts, false) && !m_Next[i].Exists(k => runs[k]))
                        w |= AutoPlanWarning.DeadEnd;
                }
                var one = new bool[m_L];
                for (int l = 0; l < m_L; l++)
                {
                    if (!lifts[l])
                        continue;
                    one[l] = true;
                    if (!Walks(one, runs, i => Ends(i, lifts, true)))
                        w |= AutoPlanWarning.Download;
                    if (m_Top[l].Exists(i => runs[i]) && !Walks(one, runs, i => m_R.Runs[i].TouchesBase))
                        w |= AutoPlanWarning.NoWayToBottom;
                    one[l] = false;
                }
                return w;
            }
        }
    }
}
