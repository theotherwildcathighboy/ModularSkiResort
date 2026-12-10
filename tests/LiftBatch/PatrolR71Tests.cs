// r71/patrol (r68 game check on 83676d8d, Mt Corwen nights A-C; docs/research/field/2026-12-09/r68-check/REPORT.md). Pure rules in
// mod/SkiResortMod/Systems/PatrolSweepRules.cs; the live wiring in SkiPatrolSweepSystem.cs and SkiCarrierSystem.Patrol.cs (source pins).
// - PS-HANDOUT the trail handout at a top (HandOutTrail, OthersComing): r68 night C's topology and arrival order (r67's hardest-first rule
//   reproduces "5 of 6, Lift 4's 4th patroller found all 4 trails claimed"; r71 sweeps 6 of 6), night B's order, every arrival order of
//   that night, a patroller that never comes, and seeded random hills against r67's rule.
// - PS-DESCENT a patroller that finds every trail at its top claimed descends toward a lift whose top has a trail left for nobody.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.PatrolSweepRules;

namespace LiftBatch
{
    public static class PatrolR71Tests
    {
        private static Func<bool, string, string, bool> s_Check;
        public static readonly List<string> Report = new List<string>();

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "patrol/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            HandOutUnit();
            HandOutNightC();
            HandOutOrders();
            HandOutRandom();
            Descent();
            HandOutSource();
        }

        // ---------------------------------------------------------------- the hill model
        /// <summary>A hill for the handout: the trail ids each planned top offers, each trail's band and length (by id), and the planned
        /// patrollers per top.</summary>
        private sealed class Hill
        {
            public readonly List<int[]> Tops = new List<int[]>();
            public readonly Dictionary<int, sbyte> Band = new Dictionary<int, sbyte>();
            public readonly Dictionary<int, float> Len = new Dictionary<int, float>();
        }

        /// <summary>r68's Mt Corwen (the [patroller] trails lines): Lift 4's top 546013 offers 55370, 65109, 68469, 68470; First Time's top
        /// 638757 offers 65112 and 68470; 192706's top 210533 offers 55369. Bands and lengths are not logged: chosen so r67's hardest-first
        /// order gives what night C logged (Lift 4's first patroller 68469, First Time's 68470 over 65112).</summary>
        private static Hill Corwen()
        {
            var h = new Hill();
            h.Tops.Add(new[] { 55370, 65109, 68469, 68470 });   // 0: Lift 4 (472325), top 546013
            h.Tops.Add(new[] { 65112, 68470 });                 // 1: First Time (159518), top 638757
            h.Tops.Add(new[] { 55369 });                        // 2: lift 192706, top 210533
            void T(int id, sbyte band, float len)
            {
                h.Band[id] = band;
                h.Len[id] = len;
            }
            T(68469, 3, 900f);
            T(68470, 3, 700f);
            T(55370, 2, 800f);
            T(65109, 2, 600f);
            T(65112, 1, 500f);
            T(55369, 2, 650f);
            return h;
        }

        /// <summary>One night of handouts: each patroller (its top index) arrives in <paramref name="order"/> and asks once (one visit, no
        /// laps: r68 night C's patrollers each swept at most one). <paramref name="never"/>: patrollers counted as coming who never arrive.
        /// <paramref name="r71"/> false = r67's NextTrail. Returns the trails swept; <paramref name="log"/> gets "top:trail" per arrival
        /// (-1: a plain descent).</summary>
        private static int Night(Hill h, IReadOnlyList<int> order, bool r71, List<string> log, IReadOnlyList<int> never = null)
        {
            var state = new Dictionary<int, PatrolTrailState>();
            foreach (int[] top in h.Tops)
                foreach (int t in top)
                    state[t] = PatrolTrailState.Unswept;
            var coming = new int[h.Tops.Count];
            foreach (int top in order)
                coming[top]++;
            if (never != null)
                foreach (int top in never)
                    coming[top]++;
            var keys = new List<int>();
            var trails = new List<IReadOnlyList<int>>();
            for (int k = 0; k < h.Tops.Count; k++)
            {
                keys.Add(1000 + k);
                trails.Add(h.Tops[k]);
            }
            int swept = 0;
            var others = new List<int>();
            foreach (int top in order)
            {
                coming[top]--;   // this one is at its top now
                int[] here = h.Tops[top];
                var bands = new List<sbyte>();
                var lens = new List<float>();
                var ids = new List<int>();
                var st = new List<PatrolTrailState>();
                foreach (int t in here)
                {
                    bands.Add(h.Band[t]);
                    lens.Add(h.Len[t]);
                    ids.Add(t);
                    st.Add(state[t]);
                }
                int pick;
                if (r71)
                {
                    R.OthersComing(ids, 1000 + top, keys, trails, new List<int>(coming), others);
                    pick = R.HandOutTrail(bands, lens, ids, st, others);
                }
                else
                    pick = R.NextTrail(bands, lens, ids, st);
                log?.Add($"{top}:{(pick >= 0 ? here[pick] : -1)}");
                if (pick >= 0)
                {
                    state[here[pick]] = PatrolTrailState.Swept;
                    swept++;
                }
            }
            return swept;
        }

        // ---------------------------------------------------------------- PS-HANDOUT
        private static void HandOutUnit()
        {
            var bands = new List<sbyte> { 3, 1, 2 };
            var lens = new List<float> { 900f, 500f, 700f };
            var ids = new List<int> { 10, 11, 12 };
            var st = new List<PatrolTrailState> { PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept };
            Check(R.HandOutTrail(bands, lens, ids, st, null) == R.NextTrail(bands, lens, ids, st) && R.NextTrail(bands, lens, ids, st) == 0,
                  "PS-HANDOUT", "no others list: r67's hardest first (NextTrail)");
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 1, 0, 0 }) == 2, "PS-HANDOUT",
                  "a trail another top's coming patroller can reach goes after this top's own trails (the hardest of those first)");
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 2, 1, 3 }) == 1, "PS-HANDOUT",
                  "all shared: the one the fewest still-coming patrollers can reach, whatever its band");
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 1, 1 }) == 2, "PS-HANDOUT", "a short others list reads 0 for the rest");
            st[2] = PatrolTrailState.Claimed;
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 1, 1, 0 }) == 0, "PS-HANDOUT",
                  "a claimed trail is never given, however unshared; tie on others: the hardest");
            st[0] = st[1] = PatrolTrailState.Swept;
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 0, 0, 0 }) == -1, "PS-HANDOUT", "none unswept: -1 (a plain descent)");

            var others = new List<int>();
            var keys = new List<int> { 7, 8, 9, 8 };
            var trails = new List<IReadOnlyList<int>> { new[] { 1, 2 }, new[] { 2, 3 }, new[] { 2 }, new[] { 3 } };
            R.OthersComing(new List<int> { 1, 2, 3 }, 7, keys, trails, new List<int> { 5, 2, 0, 4 }, others);
            Check(others.Count == 3 && others[0] == 0 && others[1] == 2 && others[2] == 6, "PS-HANDOUT",
                  $"OthersComing: own top skipped, a top with nobody coming adds nothing, two lifts to one top add up ({string.Join(",", others)})");
            R.OthersComing(new List<int> { 2 }, 8, keys, trails, new List<int> { 5, 2, 1, 4 }, others);
            Check(others.Count == 1 && others[0] == 6, "PS-HANDOUT", "OthersComing: every entry keyed as the asker's top is its own top");
        }

        private static void HandOutNightC()
        {
            Hill h = Corwen();
            // night C: 210533's patroller, Lift 4's first, First Time's, then Lift 4's other three (the sweep times 22:14 / 22:29 / 22:56 /
            // 23:36 / 23:41 and the 4th's plain descent)
            int[] orderC = { 2, 0, 1, 0, 0, 0 };
            var oldLog = new List<string>();
            var newLog = new List<string>();
            int oldSwept = Night(h, orderC, false, oldLog), newSwept = Night(h, orderC, true, newLog);
            Check(oldSwept == 5 && oldLog[2] == "1:68470" && oldLog[5] == "0:-1", "PS-HANDOUT",
                  $"r68 night C reproduced under r67's rule: First Time takes 68470, Lift 4's 4th finds all claimed, 5 of 6 ({string.Join(" ", oldLog)})");
            Check(newSwept == 6 && newLog[2] == "1:65112", "PS-HANDOUT",
                  $"r71 on night C: First Time takes 65112 (only its top offers it), 6 of 6 ({string.Join(" ", newLog)})");
            // night B: Lift 4's on-duty three, its called-in fourth, 210533's, First Time's late standby last
            int[] orderB = { 0, 0, 0, 0, 2, 1 };
            var bLog = new List<string>();
            int bOld = Night(h, orderB, false, null), bNew = Night(h, orderB, true, bLog);
            Check(bOld == 6 && bNew == 6 && bLog[3] == "0:68470" && bLog[5] == "1:65112", "PS-HANDOUT",
                  $"r68 night B's order: 6 of 6 under both rules; r71 hands Lift 4 its own three first, the shared one last ({string.Join(" ", bLog)})");
            // First Time's patroller never comes (lost on its way, still counted until its last boarding): Lift 4's four still sweep its four
            int[] lift4 = { 0, 0, 0, 0 };
            int lost = Night(h, lift4, true, null, new[] { 1 });
            Check(lost == 4, "PS-HANDOUT", "a patroller who never comes costs nothing: Lift 4's four sweep its four (the shared one last)");
            Report.Add($"PS-HANDOUT r68 night C: r67 {oldSwept} of 6 ({string.Join(" ", oldLog)}), r71 {newSwept} of 6 ({string.Join(" ", newLog)})");
        }

        /// <summary>Every arrival order of night C's six patrollers (4 Lift 4, 1 First Time, 1 at 210533).</summary>
        private static void HandOutOrders()
        {
            Hill h = Corwen();
            var orders = new HashSet<string>();
            int[] a = { 0, 0, 0, 0, 1, 2 };
            void Permute(int k)
            {
                if (k == a.Length)
                {
                    orders.Add(string.Join(",", a));
                    return;
                }
                for (int i = k; i < a.Length; i++)
                {
                    (a[k], a[i]) = (a[i], a[k]);
                    Permute(k + 1);
                    (a[k], a[i]) = (a[i], a[k]);
                }
            }
            Permute(0);
            int oldShort = 0, newShort = 0;
            foreach (string o in orders)
            {
                int[] order = Array.ConvertAll(o.Split(','), int.Parse);
                if (Night(h, order, false, null) < 6)
                    oldShort++;
                if (Night(h, order, true, null) < 6)
                    newShort++;
            }
            Check(newShort == 0 && oldShort > 0, "PS-HANDOUT",
                  $"every arrival order of night C's six: r71 sweeps 6 of 6 in all {orders.Count}; r67 short in {oldShort}");
            Report.Add($"PS-HANDOUT night C arrival orders: {orders.Count} distinct, r67 short in {oldShort}, r71 in {newShort}");
        }

        /// <summary>Seeded hills: 2-5 tops, 1-4 trails each with shared trails, the patrollers spread by R.Spread, a random arrival order.
        /// The bound: no patroller can sweep more than one trail (one visit), so the best a night can do is a maximum matching of patrollers
        /// to trails their top offers.</summary>
        private static void HandOutRandom()
        {
            var rnd = new Random(7101);
            int trials = 4000, oldBest = 0, newBest = 0, newWorse = 0, newBetter = 0;
            for (int t = 0; t < trials; t++)
            {
                var h = new Hill();
                int tops = rnd.Next(2, 6), nextId = 1;
                var pool = new List<int>();
                for (int k = 0; k < tops; k++)
                {
                    var set = new List<int>();
                    int n = rnd.Next(1, 5);
                    for (int j = 0; j < n; j++)
                    {
                        int id;
                        if (pool.Count > 0 && rnd.NextDouble() < 0.35)
                            id = pool[rnd.Next(pool.Count)];
                        else
                        {
                            id = nextId++;
                            pool.Add(id);
                            h.Band[id] = (sbyte)rnd.Next(0, 5);
                            h.Len[id] = (float)rnd.Next(200, 1500);
                        }
                        if (!set.Contains(id))
                            set.Add(id);
                    }
                    h.Tops.Add(set.ToArray());
                }
                var perLift = new int[tops];
                var trailLists = new List<IReadOnlyList<int>>();
                foreach (int[] s in h.Tops)
                    trailLists.Add(s);
                R.Spread(trailLists, rnd.Next(1, 8), perLift);
                var order = new List<int>();
                for (int k = 0; k < tops; k++)
                    for (int j = 0; j < perLift[k]; j++)
                        order.Add(k);
                for (int i = order.Count - 1; i > 0; i--)
                {
                    int j = rnd.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }
                int best = Matching(h, order);
                int o = Night(h, order, false, null), nw = Night(h, order, true, null);
                if (o == best)
                    oldBest++;
                if (nw == best)
                    newBest++;
                if (nw < o)
                    newWorse++;
                if (nw > o)
                    newBetter++;
            }
            Check(newBest > oldBest && newBetter > newWorse, "PS-HANDOUT",
                  $"seeded hills ({trials}): r71 reaches the best possible sweep in {newBest}, r67 in {oldBest}; r71 better in {newBetter}, worse in {newWorse}");
            Report.Add($"PS-HANDOUT seeded hills ({trials}, Spread plan, random arrival): best possible r67 {oldBest} / r71 {newBest}; r71 better in " +
                       $"{newBetter}, worse in {newWorse}");
        }

        /// <summary>The most trails the patrollers can sweep with one each (a maximum bipartite matching, augmenting paths).</summary>
        private static int Matching(Hill h, IReadOnlyList<int> patrollerTops)
        {
            var owner = new Dictionary<int, int>();
            bool Try(int p, HashSet<int> seen)
            {
                foreach (int t in h.Tops[patrollerTops[p]])
                {
                    if (!seen.Add(t))
                        continue;
                    if (!owner.TryGetValue(t, out int q) || Try(q, seen))
                    {
                        owner[t] = p;
                        return true;
                    }
                }
                return false;
            }
            int n = 0;
            for (int p = 0; p < patrollerTops.Count; p++)
                if (Try(p, new HashSet<int>()))
                    n++;
            return n;
        }

        // ---------------------------------------------------------------- PS-DESCENT
        private static void Descent()
        {
            Check(R.DescentToward(new List<int> { 0, 0, 0 }) == 0 && R.DescentToward(new List<int>()) == 0 && R.DescentToward(null) == 0,
                  "PS-DESCENT", "no lift below has a spare trail: the first open run (r20's plain descent)");
            Check(R.DescentToward(new List<int> { 0, 2, 1 }) == 1, "PS-DESCENT", "toward the lift whose top has the most trails left for nobody");
            Check(R.DescentToward(new List<int> { -2, 0, 1, 1 }) == 2, "PS-DESCENT", "ties: the lower index; a top with more coming than spare is not one");
        }

        private static void HandOutSource()
        {
            string s = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs"));
            string pick = Body(s, "internal int PickTrail(", "private int ComingTo(");
            Check(pick != null && pick.Contains("PatrolSweepRules.HandOutTrail(bands, lengths, m_IdScratch, m_StateScratch, m_OthersScratch)") &&
                  !pick.Contains("PatrolSweepRules.NextTrail(") && pick.IndexOf("p.Handouts++", StringComparison.Ordinal) <
                  pick.IndexOf("FillOthersComing(", StringComparison.Ordinal), "PS-SRC",
                  "r71: PickTrail hands out by HandOutTrail with the others' coming counts; the asker counts as arrived first");
            string car = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Patrol.cs"));
            Check(car.Contains("pick = patrol.PlainDescent(creature, m_PatrolBottoms);") && car.Contains("private Entity PatrolBottomOf(Spine sp)"),
                  "PS-SRC", "r71: a plain descent asks the sweep for the run toward a spare trail");
        }

        /// <summary>The text from <paramref name="start"/> to <paramref name="end"/> (null when either is missing).</summary>
        private static string Body(string s, string start, string end)
        {
            int a = s.IndexOf(start, StringComparison.Ordinal);
            if (a < 0)
                return null;
            int b = s.IndexOf(end, a + start.Length, StringComparison.Ordinal);
            return b < 0 ? null : s.Substring(a, b - a);
        }
    }
}
