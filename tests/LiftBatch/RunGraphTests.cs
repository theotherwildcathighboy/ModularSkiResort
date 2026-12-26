// RunGraphTests - the run graph of 1.1 S1b (SkiRunGraphRules.cs). Where-tags `rungraph/...`.
// - RG-1 chain: a run that ends at the top of a lower run gets a Run exit (entry near 0); the lower run's end has a lift base; both reach a lift.
// - RG-2 merge: a run that ends on the middle of a lower run joins it at that arc; with under ChainMinM left below the point, no exit.
// - RG-3 height rule: two runs whose ends meet at the same height get no exit either way (every hop ends lower: no loop); a run never
//        exits onto itself or its own group.
// - RG-4 bowls: a bowl's lines (one group) never exit onto each other; a trail ending inside the bowl's wider margin joins a line.
// - RG-5 run-out: a base 150-300 m away and at most RunOutClimbM above the end is a run-out; higher or farther is none (the end leads nowhere).
// - RG-6 counts and shares: ToLift / ToRun / RunOut / Nowhere add up to Ends; ReachShare and LiftShare; EndOf maps to RunEnd.
// - RG-7 closed runs take no skiers: no exit onto a closed run, and a run behind it loses its way to a lift.
// - RG-8 picks: a route back to a lift first; among those the ability fits (uniform); a resort with no intermediate way down sends a
//        blue skier down the black that leads home; no route to a lift: S1a's PickRun; empty: -1.
// - RG-9 traffic: the segment capacity (skiers per hectare by band x the kind factor), the load (mean skiers / capacity), the trail segment of
//        a spine arc (reversed spines map from the other end; the ends clamp).
// - RG-10 a long chain closes in one pass (the closure runs in end-height order), and the box prefilter agrees with a brute force pass.
// - RG-11 stacked pair: A's top 50 m from B's base is a link; A's top leads to B's line, B's run is reachable from A alone; 200 m: none.
// - RG-12 the choice at a top: a beginner with only a black takes the transfer to a green; a black skier splits; a long line above keeps
//         skiers the run fits; no easier route above: the run; no run: the transfer; with no transfer PickTop == PickRoute (5,000 cases).
// - RG-13 closed or gone: B's only run closed, B removed, B filtered out (closed); no top station; a lift loading at the same base.
// - RG-14 reach and uphill limit: 150 m and 5 m inclusive; a base far below links; links nearest first.
// - RG-15 the deadline: the lap via the other lift + the home margin; past it, or no deadline: no transfer; the long-line test.
// - RG-16 the glide: straight, upright, ramps, arrival time; the cruise (skate on the flat and uphill, glide downhill).
// - RG-17 the route home through several lifts; a runless pair of lifts leads home nowhere.
// - RG-18 (r14 perf) the geometry / open split: WithOpen(BuildGeometry) = brute force and a fresh Build over random closures; LiftsDiffer;
//         source pins: the open path builds no geometry, a flag change owes only the open pass, CountAtTop reads the cached reach.
// - RG-19 Split (a trail starting in another's corridor): fork, tolerance, feed, fixpoint (19F), fork pick (19P), a skier taking it (19M).

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class RunGraphTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Rg1Chain();
            Rg2Merge();
            Rg3Height();
            Rg4Bowl();
            Rg5RunOut();
            Rg6Counts();
            Rg7Closed();
            Rg8Picks();
            Rg9Traffic();
            Rg10LongChain();
            Rg11Stacked();
            Rg12TopChoice();
            Rg13ClosedOrGone();
            Rg14Reach();
            Rg15Deadline();
            Rg16Glide();
            Rg17HomeThroughLifts();
            Rg18OpenSplit();
            Rg19Split();
            RgLink();
            Rg19Fixpoint();
            Rg19ForkPick();
            Rg19SkierMove();
            Rg20Memo();
            s_Check = null;
        }

        // ---------------------------------------------------------------- RG-20 the geometry memo (SpineDistanceMemo)

        /// <summary>RG-20: BuildGeometry with a SpineDistanceMemo (SkiCarrierSystem keeps one per load) makes the graph a build without it
        /// makes, exit for exit, over a run of edits on a random field: a reshaped run, a removed run, a new run, a terrain change (end
        /// heights), a closure. A rebuild with nothing changed scans no spine; an edit of a run far from every other scans none; an edit
        /// in a cluster scans only the pairs it touches. The timing line compares a full build with an edit's build on 2 m spines.</summary>
        private static void Rg20Memo()
        {
            const string W = "rungraph/RG-20";
            var rnd = new System.Random(20);
            var runs = new List<GraphRun>();
            for (int i = 0; i < 60; i++)
            {
                float x = rnd.Next(0, 1500), z = rnd.Next(0, 1500);
                runs.Add(R(x, z, x + rnd.Next(-300, 300), z + rnd.Next(-300, 300), rnd.Next(900, 1500), rnd.Next(10, 80), (sbyte)rnd.Next(1, 5), bowl: rnd.Next(0, 6) == 0));
            }
            // a run far from every other (its box overlaps none, no end or start of another lies near it)
            runs.Add(R(5000, 5000, 5000, 4700, 1000));
            runs = Groups(runs.ToArray());
            int far = runs.Count - 1;
            var lifts = new List<GraphLift>();
            for (int i = 0; i < 6; i++)
                lifts.Add(L(rnd.Next(0, 1500), rnd.Next(0, 1500), rnd.Next(850, 1300)));
            var memo = new SpineDistanceMemo();
            int bad = 0, steps = 0;
            void Compare(string what)
            {
                steps++;
                RunGraph a = SkiRunGraphRules.BuildGeometry(runs, lifts, memo), b = SkiRunGraphRules.BuildGeometry(runs, lifts);
                string diff = GraphDiff(SkiRunGraphRules.WithOpen(a, runs), SkiRunGraphRules.WithOpen(b, runs));
                if (diff != null)
                {
                    bad++;
                    Console.WriteLine($"  RG-20 {what}: {diff}");
                }
            }
            Compare("first build");
            int fullScans = memo.Scans;
            Compare("nothing changed");
            s_Check(memo.Scans == 0 && memo.Reused == fullScans, W, $"a rebuild with nothing changed scans {memo.Scans} spine(s), reuses {memo.Reused} of {fullScans}");
            runs[far] = new GraphRun { Shape = TrailRules.Line(new float2(5000f, 5000f), new float2(5010f, 4690f), 30f), EndY = 990f, Band = 2, Group = runs[far].Group };
            Compare("the far run reshaped");
            s_Check(memo.Scans == 0, W, $"an edit of a run far from every other scans {memo.Scans} spine(s), want 0");
            int edits = 0, editScans = 0;
            for (int e = 0; e < 30; e++)
            {
                int k = rnd.Next(0, far);
                GraphRun old = runs[k];
                switch (e % 5)
                {
                    case 0:   // reshaped: a new shape object, the end moved
                        float2 a = old.Shape.Pos[0], b = old.Shape.Pos[old.Shape.Count - 1] + new float2(rnd.Next(-40, 40), rnd.Next(-40, 40));
                        runs[k] = new GraphRun { Shape = TrailRules.Line(a, b, old.Shape.Width[0]), EndY = old.EndY, Band = old.Band, Group = old.Group, Bowl = old.Bowl };
                        break;
                    case 1:   // removed
                        runs.RemoveAt(k);
                        far--;
                        break;
                    case 2:   // a new run
                        float x = rnd.Next(0, 1500), z = rnd.Next(0, 1500);
                        runs.Insert(k, R(x, z, x + rnd.Next(-300, 300), z + rnd.Next(-300, 300), rnd.Next(900, 1500), rnd.Next(10, 80), 2, 5000 + e));
                        far++;
                        break;
                    case 3:   // terrain: every end height moves
                        foreach (GraphRun r in runs)
                            r.EndY += (float)rnd.NextDouble() - 0.5f;
                        break;
                    default:  // a closure (geometry unchanged)
                        runs[k].Open = !runs[k].Open;
                        break;
                }
                Compare($"edit {e}");
                if (e % 5 == 0)
                {
                    edits++;
                    editScans += memo.Scans;
                }
            }
            s_Check(bad == 0, W, $"the memo's graph differs from a plain build in {bad} of {steps} builds");
            s_Check(editScans < edits * fullScans / 4, W, $"one reshaped run scans {editScans / (float)Math.Max(1, edits):F1} spine(s) on average, a full build {fullScans}");

            // timing on 2 m spines (the carrier system's UniformSpine step): 14 runs of 0.4-2.2 km in a 2 km field
            var dense = new List<GraphRun>();
            for (int i = 0; i < 14; i++)
            {
                float x = rnd.Next(0, 2000), z = rnd.Next(0, 2000);
                float len = rnd.Next(400, 2200), ang = (float)(rnd.NextDouble() * Math.PI * 2.0);
                dense.Add(Dense(new float2(x, z), new float2(x, z) + len * new float2((float)Math.Cos(ang), (float)Math.Sin(ang)), rnd.Next(20, 60), rnd.Next(900, 1500), 9000 + i));
            }
            var denseLifts = new List<GraphLift>();
            for (int i = 0; i < 5; i++)
                denseLifts.Add(L(rnd.Next(0, 2000), rnd.Next(0, 2000), rnd.Next(850, 1300)));
            var dm = new SpineDistanceMemo();
            var sw = new System.Diagnostics.Stopwatch();
            double fullMs = 0, editMs = 0;
            int reps = 20, editScanSum = 0;
            for (int rep = 0; rep < reps; rep++)
            {
                sw.Restart();
                SkiRunGraphRules.BuildGeometry(dense, denseLifts);
                sw.Stop();
                fullMs += sw.Elapsed.TotalMilliseconds;
                SkiRunGraphRules.BuildGeometry(dense, denseLifts, dm);
                int k = rep % dense.Count;
                GraphRun o = dense[k];
                dense[k] = Dense(o.Shape.Pos[0], o.Shape.Pos[o.Shape.Count - 1] + new float2(3f, 0f), o.Shape.Width[0], o.EndY, o.Group);
                sw.Restart();
                SkiRunGraphRules.BuildGeometry(dense, denseLifts, dm);
                sw.Stop();
                editMs += sw.Elapsed.TotalMilliseconds;
                editScanSum += dm.Scans;
            }
            Console.WriteLine($"INFO  RG-20 14 runs on 2 m spines ({dense.Sum(r => r.Shape.Count)} points): full geometry {fullMs / reps:F3} ms, " +
                              $"after one edit with the memo {editMs / reps:F3} ms ({editScanSum / (float)reps:F1} spine scans)");
        }

        // a straight run sampled every 2 m
        private static GraphRun Dense(float2 a, float2 b, float width, float endY, int group)
        {
            int n = Math.Max(2, (int)Math.Ceiling(math.distance(a, b) / 2f) + 1);
            var s = new TrailShape(n);
            for (int i = 0; i < n; i++)
            {
                s.Pos[i] = math.lerp(a, b, i / (float)(n - 1));
                s.Width[i] = width;
            }
            return new GraphRun { Shape = s, EndY = endY, Band = 2, Group = group };
        }

        // null when the two graphs are the same exit for exit (kind, target, entry, distance, leave), closure, near bases, order and counts
        private static string GraphDiff(RunGraph a, RunGraph b)
        {
            if (a.Exits.Length != b.Exits.Length)
                return $"{a.Exits.Length} vs {b.Exits.Length} runs";
            for (int r = 0; r < a.Exits.Length; r++)
            {
                if (a.Exits[r].Count != b.Exits[r].Count)
                    return $"run {r}: {a.Exits[r].Count} vs {b.Exits[r].Count} exits";
                for (int k = 0; k < a.Exits[r].Count; k++)
                {
                    RunExit x = a.Exits[r][k], y = b.Exits[r][k];
                    if (x.Kind != y.Kind || x.Target != y.Target || x.EntryM != y.EntryM || x.DistanceM != y.DistanceM || x.LeaveM != y.LeaveM)
                        return $"run {r} exit {k}: {x.Kind} {x.Target} vs {y.Kind} {y.Target}";
                }
                if (a.ReachesLift[r] != b.ReachesLift[r])
                    return $"run {r}: reach {a.ReachesLift[r]} vs {b.ReachesLift[r]}";
                if (string.Join(",", a.NearBases[r]) != string.Join(",", b.NearBases[r]))
                    return $"run {r}: near bases differ";
                if (a.Order[r] != b.Order[r])
                    return $"order differs at {r}";
            }
            if (a.Ends != b.Ends || a.ToLift != b.ToLift || a.ToRun != b.ToRun || a.RunOut != b.RunOut || a.Nowhere != b.Nowhere || a.Splits != b.Splits)
                return "counts differ";
            return null;
        }

        // ---------------------------------------------------------------- RG-19 Split exits (a trail that starts on another trail)

        // The split resort: lift A base (0, 0) y 1000, top (0, 1000) y 1400; host H from A's top down to A's base (30 m wide). Branch B
        // starts beside the middle of H, (40, 500): 40 m from H's spine, walls 10 m apart (15 + 15 + 25 = 55 m reach), and ends at lift
        // C's base (720, -320) y 900, top (900, 600).
        private static List<GraphRun> SplitRuns(float branchX, float branchZ = 500f, float hostEndY = 1000f, float hostEndZ = 20f) =>
            Groups(R(0, 990, 0, hostEndZ, hostEndY, band: 1), R(branchX, branchZ, 700, -300, 905, band: 2));

        private static List<GraphLift> SplitLifts() =>
            new List<GraphLift> { LT(0, 0, 1000, 1000, 1400), new GraphLift { Base = new float2(720, -320), BaseY = 900, Top = new float2(900, 600), TopY = 1300 } };

        /// <summary>The hub's loose end and the planner's joins (SkiLinkRules, PlanChoiceRules) use the skiers' own reaches.</summary>
        private static void RgLink()
        {
            const string W = "rungraph/RG-link";
            s_Check(SkiLinkRules.LiftReachM == SkiCarrierRules.BottomReachM && SkiLinkRules.LiftReachM == SkiCarrierRules.GlideMaxM && SkiLinkRules.RunOutM == SkiCarrierRules.RunOutM &&
                    SkiLinkRules.RunOutClimbM == SkiCarrierRules.RunOutClimbM && SkiLinkRules.MinRunM == SkiCarrierRules.MinRunM && SkiLinkRules.EntryClimbM == SkiCarrierRules.EntryAboveStationM, W,
                    "a reach of SkiLinkRules is not the skiers'");
            // PlanChoiceRules is not in this host: its numbers are read from the source
            string plan = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/PlanChoiceRules.cs"));
            s_Check(plan.Contains("LodgeWalkM = 1500f, LodgeExtraM = 150f;") && SkiLiftDayRules.LiftReachM == 1500f && SkiLiftSpreadRules.EntryExtraM == 150f, W, "the planner's lodge walk is not the skiers'");
            // one end, two answers from one rule: the graph's exits and Passes agree on both sides of the reach
            foreach (float off in new[] { 26f, 28f })
            {
                List<GraphRun> runs = Groups(R(250, 600, 250, off, 1400), R(0, 0, 600, 0, 1200));
                bool exit = SkiRunGraphRules.Build(runs, new List<GraphLift>()).First(0, RunExitKind.Run).Kind == RunExitKind.Run;
                var link = new SkiLinkInputs { Trails = new[] { runs[0].Shape, runs[1].Shape }, GroundY = p => p.x == 600f ? 1200f : 1400f };
                s_Check(exit == (off < 27f) && SkiLinkRules.Passes(runs[0].Shape, 0, false, link) == exit, W, $"{off} m off a 30 m trail: the graph says {exit}, the end does not");
            }
        }

        private static void Rg19Split()
        {
            const string W = "rungraph/RG-19";
            s_Check(TrailRules.CorridorMarginM == 25f, W, "the corridors touch with the walls up to 25 m apart");
            List<GraphRun> runs = SplitRuns(40);
            List<GraphLift> lifts = SplitLifts();
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            RunExit s = g.First(0, RunExitKind.Split);
            s_Check(s.Kind == RunExitKind.Split && s.Target == 1, W, $"H has no Split exit onto B ({s.Kind} {s.Target})");
            s_Check(math.abs(s.LeaveM - 490f) < 0.5f && math.abs(s.DistanceM - 40f) < 0.01f, W, $"the fork at {s.LeaveM:F1} m, {s.DistanceM:F2} m off; want 490 / 40");
            s_Check(math.abs(s.EntryM - SkiRunGraphRules.BranchEntryM(40f, TrailRules.LengthM(runs[1].Shape))) < 1e-3f && math.abs(s.EntryM - 40f) < 1e-3f, W,
                    $"B is joined {s.EntryM:F1} m down (the glide runs diagonally down, not across)");
            s_Check(g.First(0, RunExitKind.LiftBase).Target == 0 && g.First(1, RunExitKind.LiftBase).Target == 1, W, "H ends at A's base, B at C's");
            s_Check(g.First(1, RunExitKind.Split).Kind == RunExitKind.None, W, "B has no Split back onto H");
            s_Check(g.Splits == 1 && g.ToLift == 2 && g.ToRun == 0, W, $"counts: {g.Splits} splits, {g.ToLift} to a lift, {g.ToRun} onto a run (a fork is no run end)");
            // A's top offers H only: C is fed through the branch, B is reachable; without the Split, C would have no way in
            LiftGraph lg = SkiRunGraphRules.BuildLifts(lifts, Tops(new[] { 0 }, new int[0]), g, runs);
            bool[] reach = SkiRunGraphRules.Reachable(g, lg, new List<bool> { true, false }, out bool[] fed);
            s_Check(reach[0] && reach[1] && fed[1], W, "Reachable(seed A): H, B and C through the Split");
            // the tolerance: the walls 25 m apart reach (inclusive), 1 m more does not
            s_Check(SkiRunGraphRules.Build(SplitRuns(55f), lifts).First(0, RunExitKind.Split).Kind == RunExitKind.Split, W, "walls 25 m apart: a Split");
            RunGraph far = SkiRunGraphRules.Build(SplitRuns(56f), lifts);
            s_Check(far.First(0, RunExitKind.Split).Kind == RunExitKind.None && far.Splits == 0, W, "1 m past the tolerance: no exit");
            LiftGraph flg = SkiRunGraphRules.BuildLifts(lifts, Tops(new[] { 0 }, new int[0]), far, runs);
            SkiRunGraphRules.Reachable(far, flg, new List<bool> { true, false }, out bool[] farFed);
            s_Check(!farFed[1], W, "1 m past the tolerance: C has no way in");
            // a start near the host's start is a shared start (the top offers both), near its end a chain (Run exit): no Split
            s_Check(SkiRunGraphRules.Build(SplitRuns(20f, 980f), lifts).Splits == 0, W, "a start 10 m below the host's start is no fork");
            s_Check(SkiRunGraphRules.Build(SplitRuns(20f, 30f), lifts).Splits == 0, W, "a start 10 m above the host's end is no fork");
            // a bowl's fall line is no branch; nor a run of the host's own group
            List<GraphRun> bowl = SplitRuns(40);
            bowl[1].Bowl = true;
            s_Check(SkiRunGraphRules.Build(bowl, lifts).Splits == 0, W, "a bowl's fall line is entered at a lift top, not from a trail");
            List<GraphRun> same = SplitRuns(40);
            same[1].Group = same[0].Group;
            s_Check(SkiRunGraphRules.Build(same, lifts).Splits == 0, W, "no Split inside one group");
            // a closed branch takes no skiers: WithOpen drops the exit, the geometry keeps it
            RunGraph geo = SkiRunGraphRules.BuildGeometry(runs, lifts);
            runs[1].Open = false;
            RunGraph closed = SkiRunGraphRules.WithOpen(geo, runs);
            s_Check(closed.First(0, RunExitKind.Split).Kind == RunExitKind.None && closed.Splits == 0 && geo.First(0, RunExitKind.Split).Kind == RunExitKind.Split,
                    W, "a closed branch: no Split in the open graph, kept in the geometry");
            runs[1].Open = true;
            // forks: the next one past an arc, the options of one fork (one cluster), staying
            s_Check(math.abs(SkiRunGraphRules.NextFork(g, 0, 0f) - s.LeaveM) < 1e-4f && SkiRunGraphRules.NextFork(g, 0, s.LeaveM) < 0f &&
                    SkiRunGraphRules.NextFork(g, 1, 0f) < 0f, W, "NextFork");
            var opts = new List<int>();
            SkiRunGraphRules.ForkOptions(g, 0, s.LeaveM, opts);
            s_Check(opts.Count == 1 && g.Exits[0][opts[0]].Target == 1, W, "ForkOptions");
            s_Check(SkiRunGraphRules.StayReaches(g, 0, s.LeaveM), W, "staying on H reaches A's base");
            // two branches 10 m apart are one fork; a third 60 m on is the next one
            List<GraphRun> three = Groups(R(0, 990, 0, 20, 1000, band: 1), R(40, 500, 700, -300, 905, band: 2), R(-40, 490, -700, -300, 905, band: 3),
                                          R(40, 400, 600, -400, 905, band: 1));
            RunGraph tg = SkiRunGraphRules.Build(three, lifts);
            SkiRunGraphRules.ForkOptions(tg, 0, SkiRunGraphRules.NextFork(tg, 0, 0f), opts);
            float second = SkiRunGraphRules.NextFork(tg, 0, SkiRunGraphRules.NextFork(tg, 0, 0f) + SkiRunGraphRules.ForkClusterM);
            s_Check(tg.Splits == 3 && opts.Count == 2 && math.abs(second - 590f) < 0.5f, W, $"forks: {tg.Splits} splits, {opts.Count} options at the first, the next at {second:F0}");
            // the Split prefilter agrees with brute force over a random field
            var rnd = new System.Random(19);
            var field = new List<GraphRun>();
            for (int i = 0; i < 80; i++)
            {
                float x = rnd.Next(0, 1500), z = rnd.Next(0, 1500);
                field.Add(R(x, z, x + rnd.Next(-300, 300), z + rnd.Next(-300, 300), rnd.Next(900, 1500), rnd.Next(10, 80), (sbyte)rnd.Next(1, 5), bowl: rnd.Next(0, 6) == 0));
            }
            List<GraphRun> fieldRuns = Groups(field.ToArray());
            RunGraph fg = SkiRunGraphRules.Build(fieldRuns, new List<GraphLift>());
            int mismatches = 0, splits = 0;
            for (int h = 0; h < field.Count; h++)
                for (int k = 0; k < field.Count; k++)
                {
                    if (k == h)
                        continue;
                    GraphRun a = field[h], b = field[k];
                    float d = TrailRules.DistanceToSpine(a.Shape, b.Shape.Pos[0], out float at, out float w);
                    float lenA = TrailRules.LengthM(a.Shape), lenB = TrailRules.LengthM(b.Shape);
                    float margin = a.Bowl ? math.max(SkiRunGraphRules.BowlJoinMarginM, TrailRules.CorridorMarginM) : TrailRules.CorridorMarginM;
                    bool want = !b.Bowl && d <= 0.5f * (w + b.Shape.Width[0]) + margin &&
                                at >= SkiRunGraphRules.ChainMinM && lenA - at >= SkiRunGraphRules.ChainMinM &&
                                lenB - SkiRunGraphRules.BranchEntryM(d, lenB) >= SkiRunGraphRules.ChainMinM;
                    bool have = false;
                    foreach (RunExit e in fg.Exits[h])
                        have |= e.Kind == RunExitKind.Split && e.Target == k;
                    if (want != have)
                        mismatches++;
                    if (have)
                        splits++;
                }
            s_Check(mismatches == 0 && splits > 0, W, $"{mismatches} Split prefilter mismatches against brute force ({splits} splits)");
            bool sorted = true;
            for (int h = 0; h < field.Count; h++)
            {
                float last = -1f;
                foreach (RunExit e in fg.Exits[h])
                    if (e.Kind == RunExitKind.Split)
                    {
                        sorted &= e.LeaveM >= last;
                        last = e.LeaveM;
                    }
            }
            s_Check(sorted, W, "Split exits come nearest fork first");
        }

        // RG-19F the closure with branches: H2 ends nowhere (no lift within reach of its end, 1,100 m below its top), its branch B ends at
        // C's base HIGHER than H2's end. The end-height order decides H2 before B, so one pass misses it: the fixpoint must not.
        private static void Rg19Fixpoint()
        {
            const string W = "rungraph/RG-19F";
            List<GraphRun> runs = SplitRuns(40, hostEndY: 800f, hostEndZ: -900f);
            List<GraphLift> lifts = SplitLifts();
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            s_Check(g.First(0, RunExitKind.LiftBase).Kind == RunExitKind.None && g.First(0, RunExitKind.LiftRunOut).Kind == RunExitKind.None, W,
                    "H2's end reaches no lift");
            s_Check(runs[1].EndY > runs[0].EndY && g.Order[0] == 0, W, "the branch ends higher than its host (the host comes first in the order)");
            s_Check(g.ReachesLift[0] && g.ReachesLift[1], W, "H2 leads to a lift through its branch");
            s_Check(g.EndOf(0) == RunEnd.Lift && g.Nowhere == 1, W, "the hub reads H2 as leading to a lift; its end still counts as leading nowhere");
            s_Check(!SkiRunGraphRules.StayReaches(g, 0, g.First(0, RunExitKind.Split).LeaveM), W, "staying on H2 past the fork leads nowhere");
            runs[1].Open = false;
            RunGraph closed = SkiRunGraphRules.Build(runs, lifts);
            s_Check(!closed.ReachesLift[0] && closed.EndOf(0) == RunEnd.Nowhere, W, "B closed: H2 leads nowhere");
            runs[1].Open = true;
            // a staircase of branches (each starts 40 m beside the middle of the one before, turns 90 degrees from it and ends 20 m higher):
            // only the last reaches a lift, so the closure needs one pass per step
            var chain = new List<GraphRun> { R(0, 990, 0, -1500, 600, band: 1) };
            float2 at0 = new float2(40, 500);
            for (int k = 0; k < 5; k++)
            {
                bool east = k % 2 == 0;
                float2 dir = east ? new float2(600, -100) : new float2(0, -600);
                chain.Add(R(at0.x, at0.y, at0.x + dir.x, at0.y + dir.y, 650 + 20 * k, band: 1));
                at0 += 0.5f * dir + (east ? new float2(0, -40) : new float2(40, 0));
            }
            List<GraphRun> cr = Groups(chain.ToArray());
            var last = new List<GraphLift> { new GraphLift { Base = new float2(1340, -400), BaseY = 500, Top = new float2(1340, 500), TopY = 900 } };
            RunGraph cg = SkiRunGraphRules.Build(cr, last);
            bool every = true;
            for (int r = 0; r < cr.Count; r++)
                every &= cg.ReachesLift[r];
            s_Check(cg.Splits == 5 && every, W, $"a host whose branches lead on through each other reaches the lift ({cg.Splits} splits)");
        }

        // RG-19P the pick at a fork: the same rule and weights as a top pick (PickFork == PickRoute over [stay, branches]), a share that
        // follows the weights, reach first.
        private static void Rg19ForkPick()
        {
            const string W = "rungraph/RG-19P";
            const int N = 30000;
            // a blue skier at a fork between a green (stay) and a blue branch, both home: the weights of a top pick (RouteWeight)
            int skill = SkiAbilityRules.SkillPerTier + SkiAbilityRules.SkillPerTier / 2;
            byte tier = SkiAbilityRules.TierOf(skill);
            var bands = new List<sbyte> { 1, 2 };
            var reach = new List<bool> { true, true };
            var w = new List<float> { SkiAbilityRules.RouteWeight(skill, 1, 0f, false), SkiAbilityRules.RouteWeight(skill, 2, 0f, false) };
            int turned = 0, same = 0;
            for (uint h = 0; h < N; h++)
            {
                uint seed = math.hash(new uint2(h, 19u));
                int f = SkiRunGraphRules.PickFork(tier, bands, reach, seed, w);
                same += f == SkiRunGraphRules.PickRoute(tier, bands, reach, seed, w) ? 1 : 0;
                turned += f == 1 ? 1 : 0;
            }
            float want = w[1] / (w[0] + w[1]);
            s_Check(same == N, W, "PickFork is PickRoute over the run and its branches");
            s_Check(math.abs(turned / (float)N - want) < 0.02f, W, $"share taking the branch {turned / (float)N:F3}, want {want:F3} (the band weights of a top pick)");
            // uniform without weights: half and half
            turned = 0;
            for (uint h = 0; h < N; h++)
                turned += SkiRunGraphRules.PickFork(tier, bands, reach, math.hash(new uint2(h, 20u))) == 1 ? 1 : 0;
            s_Check(math.abs(turned / (float)N - 0.5f) < 0.02f, W, $"uniform share {turned / (float)N:F3}, want 0.5");
            // reach first: a dead-end stay and a branch home: everyone turns, even a black branch for a green skier
            int all = 0;
            for (uint h = 0; h < 2000; h++)
                all += SkiRunGraphRules.PickFork(0, new List<sbyte> { 1, 3 }, new List<bool> { false, true }, math.hash(new uint2(h, 21u))) == 1 ? 1 : 0;
            s_Check(all == 2000, W, $"a dead-end run: {all} of 2000 take the branch home");
            // a green skier stays on a green home rather than take a black branch home
            int stays = 0;
            for (uint h = 0; h < 2000; h++)
                stays += SkiRunGraphRules.PickFork(0, new List<sbyte> { 1, 3 }, new List<bool> { true, true }, math.hash(new uint2(h, 22u))) == 0 ? 1 : 0;
            s_Check(stays == 2000, W, $"a green skier: {stays} of 2000 stay on the green");
        }

        // RG-19M a skier taking the split (the pure path rules the system uses): it skis H to the fork (LeaveAt: the path ends there, no
        // slow-down), glides onto B (EnterAt with Through: no ramp up) and skis B to its end, within BottomReachM of C's base.
        private static void Rg19SkierMove()
        {
            const string W = "rungraph/RG-19M";
            List<GraphRun> runs = SplitRuns(40);
            List<GraphLift> lifts = SplitLifts();
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            RunExit split = g.First(0, RunExitKind.Split);
            var hostPoly = new PolylineSpine(runs[0].Shape);
            UniformSpine host = UniformSpine.Of(ref hostPoly);
            var branchPoly = new PolylineSpine(runs[1].Shape);
            UniformSpine branch = UniformSpine.Of(ref branchPoly);
            SkiLine line = SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(SkiCarrierRules.TierBlue, 1234u), 13.5f);
            float lead = SkiCarrierRules.ForkLeadM(line);
            s_Check(lead >= SkiCarrierRules.LaneTaperM + SkiCarrierRules.ForkMarginM && lead >= 0.5f * line.WaveM, W, $"the fork lead {lead:F1} m");
            // the path decided at ForkLeadM before the fork: the line where the skier is does not move
            var full = new SkiPath { SStart = 0f, SEnd = host.LengthM };
            SkiPath cut = SkiCarrierRules.LeaveAt(full, split.LeaveM);
            float decideAt = split.LeaveM - lead;
            float2 before = SkiCarrierRules.Point(ref host, line, full, decideAt), after = SkiCarrierRules.Point(ref host, line, cut, decideAt);
            s_Check(math.distance(before, after) < 0.01f, W, $"deciding the turn moves the skier {math.distance(before, after):F3} m");
            s_Check(cut.SEnd == split.LeaveM && cut.Finish == split.LeaveM && (cut.Through & SkiCarrierRules.ThroughOut) != 0, W, "the path ends at the fork");
            s_Check(math.abs(SkiCarrierRules.SpeedAt(line, cut, cut.Finish) - math.max(SkiCarrierRules.GlideSpeedMps, line.SpeedMps)) < 1e-4f, W,
                    "no slow-down at the fork");
            // ski H from the decision point to the fork
            float s = decideAt;
            float2 last = before;
            int frames = 0;
            while (s < cut.Finish && frames++ < 100000)
            {
                SkiPose p = SkiCarrierRules.Pose(ref host, line, cut, s);
                s = math.min(cut.Finish, SkiCarrierRules.Advance(s, 1f / 60f, p));
                last = SkiCarrierRules.Point(ref host, line, cut, s);
            }
            host.Sample(split.LeaveM, out float2 forkPoint, out _, out _);
            s_Check(s >= cut.Finish && math.distance(last, forkPoint) < 0.5f, W, $"the skier leaves H at the fork ({math.distance(last, forkPoint):F2} m off its spine point)");
            // onto B at its entry, at speed
            branch.Sample(split.EntryM, out float2 entry, out _, out _);
            SkiPath onto = SkiCarrierRules.EnterAt(split.EntryM, branch.LengthM, last, entry, true);
            s_Check(math.abs(SkiCarrierRules.SpeedAt(line, onto, onto.Begin) - math.max(SkiCarrierRules.GlideSpeedMps, line.SpeedMps)) < 1e-4f, W,
                    "no ramp up onto the branch");
            s_Check(math.distance(SkiCarrierRules.Point(ref branch, line, onto, onto.Begin), last) < 0.01f, W, "the glide starts where the skier left H");
            float sb = onto.Begin;
            frames = 0;
            float minSpeed = float.MaxValue;
            while (sb < onto.Finish && frames++ < 200000)
            {
                SkiPose p = SkiCarrierRules.Pose(ref branch, line, onto, sb);
                if (sb < onto.Begin + 60f)
                    minSpeed = math.min(minSpeed, p.SpeedMps);
                sb = math.min(onto.Finish, SkiCarrierRules.Advance(sb, 1f / 60f, p));
            }
            float2 end = SkiCarrierRules.Point(ref branch, line, onto, sb);
            s_Check(minSpeed >= 0.95f * line.SpeedMps, W, $"the first 60 m after the fork keep the pace ({minSpeed:F2} of {line.SpeedMps:F2} m/s)");
            s_Check(sb >= onto.Finish && math.distance(end, lifts[1].Base) <= SkiRunGraphRules.BottomReachM, W,
                    $"the skier ends B {math.distance(end, lifts[1].Base):F0} m from C's base");
            s_Check(g.First(1, RunExitKind.LiftBase).Target == 1, W, "and B's end leads into C's line");
        }

        // ---------------------------------------------------------------- T317 top transfer

        /// <summary>A lift from (x, baseZ) at baseY up to (x, topZ) at topY.</summary>
        private static GraphLift LT(float x, float baseZ, float baseY, float topZ, float topY) =>
            new GraphLift { Base = new float2(x, baseZ), BaseY = baseY, Top = new float2(x, topZ), TopY = topY };

        private static List<List<int>> Tops(params int[][] perLift)
        {
            var list = new List<List<int>>();
            foreach (int[] t in perLift)
                list.Add(new List<int>(t));
            return list;
        }

        // RG-11 stacked pair: A's top (0, 800) at 1300, B's base 50 m beyond and 2 m up; B's top offers run 0, which ends at A's base.
        // A's top has no run: it leads to B's line (TopEnd Lift), B's top leads to a run; from A alone, B is fed and run 0 is reachable.
        private static void Rg11Stacked()
        {
            const string W = "rungraph/RG-11";
            List<GraphRun> runs = Groups(R(0, 1600, 0, 20, 1000, band: 2));
            var lifts = new List<GraphLift> { LT(0, 0, 1000, 800, 1300), LT(0, 850, 1302, 1600, 1600) };
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            LiftGraph lg = SkiRunGraphRules.BuildLifts(lifts, Tops(new int[0], new[] { 0 }), g, runs);
            s_Check(lg.Links[0].Count == 1 && lg.Links[0][0].Target == 1 && math.abs(lg.Links[0][0].DistanceM - 50f) < 0.01f, W, "A's top links to B's base 50 m away");
            s_Check(lg.Links[1].Count == 0, W, "B's top (far above A's base) links nowhere");
            s_Check(lg.EndOf(0) == LiftTopEnd.Lift && lg.EndOf(1) == LiftTopEnd.Run && lg.EndOf(5) == LiftTopEnd.Unknown, W, "top ends");
            s_Check(lg.Tops == 2 && lg.TopLift == 1 && lg.TopRun == 1 && lg.TopNowhere == 0 && lg.LinkCount == 1, W, "top counts");
            s_Check(lg.HasHome[0] && lg.HomeBand[0] == 2 && lg.HasHome[1] && lg.HomeBand[1] == 2, W, "the route home from A's top runs through B (blue)");
            bool[] reach = SkiRunGraphRules.Reachable(g, lg, new List<bool> { true, false }, out bool[] fed);
            s_Check(reach[0] && fed[0] && fed[1], W, "from A alone, the transfer feeds B and B's run is reachable");
            // B 200 m away: no link, A's top leads nowhere, B is not fed from A, its run not reachable
            lifts[1] = LT(0, 1000, 1302, 1600, 1600);
            g = SkiRunGraphRules.Build(runs, lifts);
            lg = SkiRunGraphRules.BuildLifts(lifts, Tops(new int[0], new[] { 0 }), g, runs);
            s_Check(lg.Links[0].Count == 0 && lg.EndOf(0) == LiftTopEnd.Nowhere && !lg.HasHome[0], W, "200 m: no link, A's top leads nowhere");
            reach = SkiRunGraphRules.Reachable(g, lg, new List<bool> { true, false }, out fed);
            s_Check(!reach[0] && !fed[1], W, "200 m: B not fed from A");
            // every lift seeded (the live system): the same reachable runs as S1b's top candidates + Run exits
            reach = SkiRunGraphRules.Reachable(g, lg, null, out fed);
            s_Check(reach[0] && fed[0] && fed[1], W, "all seeds: B's run reachable");
        }

        // RG-12 the choice at A's top: a black run home there, a transfer to B whose top offers a green home.
        private static void Rg12TopChoice()
        {
            const string W = "rungraph/RG-12";
            var runBands = new List<sbyte> { 3 };
            var runReach = new List<bool> { true };
            var xBands = new List<sbyte> { 1 };
            var xHome = new List<bool> { true };
            var idle = new List<bool> { false };
            var busy = new List<bool> { true };
            int beginnerX = 0, blackX = 0, blackBusyX = 0, beginnerBusyX = 0;
            const int N = 20000;
            for (uint h = 0; h < N; h++)
            {
                uint hh = math.hash(new uint2(h, 17u));
                if (SkiRunGraphRules.PickTop(0, runBands, runReach, xBands, xHome, idle, hh).Kind == TopPickKind.Transfer) beginnerX++;
                if (SkiRunGraphRules.PickTop(2, runBands, runReach, xBands, xHome, idle, hh).Kind == TopPickKind.Transfer) blackX++;
                if (SkiRunGraphRules.PickTop(2, runBands, runReach, xBands, xHome, busy, hh).Kind == TopPickKind.Transfer) blackBusyX++;
                if (SkiRunGraphRules.PickTop(0, runBands, runReach, xBands, xHome, busy, hh).Kind == TopPickKind.Transfer) beginnerBusyX++;
            }
            s_Check(beginnerX == N, W, $"a beginner at a top with only a black takes the transfer to the green ({beginnerX} of {N})");
            s_Check(math.abs(blackX / (float)N - 0.5f) < 0.02f, W, $"a black skier splits between the black and the transfer ({blackX / (float)N:F3}, want 0.5)");
            s_Check(blackBusyX == 0, W, $"a long line above: a skier the run fits skis it ({blackBusyX})");
            s_Check(beginnerBusyX == N, W, $"a long line above: the beginner still takes the transfer ({beginnerBusyX})");
            // B's top only black too: a beginner skis the black here (the transfer is not easier)
            TopPick p = SkiRunGraphRules.PickTop(0, runBands, runReach, new List<sbyte> { 3 }, xHome, idle, 5u);
            s_Check(p.Kind == TopPickKind.Run && p.Index == 0, W, "no easier route above: the black here");
            // B's top a blue, a beginner: the blue (easier than the black) through the transfer
            p = SkiRunGraphRules.PickTop(0, runBands, runReach, new List<sbyte> { 2 }, xHome, idle, 5u);
            s_Check(p.Kind == TopPickKind.Transfer, W, "an easier route above: the transfer");
            // no run at A's top: the transfer, whatever the tier and B's top
            for (byte t = 0; t < 4; t++)
            {
                p = SkiRunGraphRules.PickTop(t, new List<sbyte>(), new List<bool>(), new List<sbyte> { 4 }, xHome, busy, 9u);
                s_Check(p.Kind == TopPickKind.Transfer && p.Index == 0, W, $"tier {t}: no run at the top, the transfer");
            }
            // only dead-end runs at A's top, a transfer to a lift whose top leads nowhere: the transfer (it reaches a lift)
            p = SkiRunGraphRules.PickTop(1, new List<sbyte> { 2 }, new List<bool> { false }, new List<sbyte> { 0 }, new List<bool> { false }, idle, 3u);
            s_Check(p.Kind == TopPickKind.Transfer, W, "a dead-end run vs a transfer: the transfer");
            // two transfers, the nearer first: a beginner takes the nearest fitting one when every fitting line is long
            p = SkiRunGraphRules.PickTop(0, runBands, runReach, new List<sbyte> { 3, 1, 1 }, new List<bool> { true, true, true },
                                         new List<bool> { true, true, true }, 3u);
            s_Check(p.Kind == TopPickKind.Transfer && p.Index == 1, W, "the nearest fitting transfer");
            // no transfers: PickTop is S1b's PickRoute, bit for bit
            var rnd = new System.Random(23);
            int diff = 0;
            for (int k = 0; k < 5000; k++)
            {
                int n = rnd.Next(1, 6);
                var b = new List<sbyte>();
                var r = new List<bool>();
                for (int i = 0; i < n; i++)
                {
                    b.Add((sbyte)rnd.Next(-1, 5));
                    r.Add(rnd.Next(0, 3) > 0);
                }
                byte tier = (byte)rnd.Next(0, 4);
                uint hh = (uint)rnd.Next();
                TopPick tp = SkiRunGraphRules.PickTop(tier, b, r, new List<sbyte>(), new List<bool>(), new List<bool>(), hh);
                if (tp.Kind != TopPickKind.Run || tp.Index != SkiRunGraphRules.PickRoute(tier, b, r, hh))
                    diff++;
            }
            s_Check(diff == 0, W, $"with no transfer PickTop differs from PickRoute {diff} times");
            s_Check(SkiRunGraphRules.PickTop(1, new List<sbyte>(), new List<bool>(), new List<sbyte>(), xHome, idle, 1u).Kind == TopPickKind.None, W,
                "nothing at the top: None (L1's default)");
        }

        // RG-13 closed or gone: a closed run at B's top is no top run (the caller's candidates are open runs only), so A's route home
        // through B goes; a lift B removed from the list leaves A's top leading nowhere; a closed B is filtered by the caller
        // (SkiRiderSystem.TakesTransfer): with its transfer dropped and no run at A's top, the pick is None (L1's default).
        private static void Rg13ClosedOrGone()
        {
            const string W = "rungraph/RG-13";
            List<GraphRun> runs = Groups(R(0, 1600, 0, 20, 1000, band: 1));
            runs[0].Open = false;
            var lifts = new List<GraphLift> { LT(0, 0, 1000, 800, 1300), LT(0, 850, 1302, 1600, 1600) };
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            LiftGraph lg = SkiRunGraphRules.BuildLifts(lifts, Tops(new int[0], new int[0]), g, runs);
            s_Check(lg.EndOf(0) == LiftTopEnd.Lift && lg.EndOf(1) == LiftTopEnd.Nowhere && !lg.HasHome[0], W, "B's only run closed: no route home via B");
            lifts.RemoveAt(1);
            g = SkiRunGraphRules.Build(runs, lifts);
            lg = SkiRunGraphRules.BuildLifts(lifts, Tops(new int[0]), g, runs);
            s_Check(lg.Links[0].Count == 0 && lg.EndOf(0) == LiftTopEnd.Nowhere, W, "B gone: A's top leads nowhere");
            TopPick p = SkiRunGraphRules.PickTop(0, new List<sbyte>(), new List<bool>(), new List<sbyte>(), new List<bool>(), new List<bool>(), 4u);
            s_Check(p.Kind == TopPickKind.None, W, "B closed (filtered out) and no run: None");
            // a lift with no top station links from nowhere; a lift loading at the same base is no target; never itself
            lifts = new List<GraphLift> { LT(0, 0, 1000, 800, 1300), LT(0, 0, 1000, 100, 1010), LT(0, 900, 1300, 1500, 1500) };
            var noTop = lifts[2];
            noTop.NoTop = true;
            noTop.Top = noTop.Base;
            lifts[2] = noTop;
            lg = SkiRunGraphRules.BuildLifts(lifts, null, SkiRunGraphRules.Build(new List<GraphRun>(), lifts), new List<GraphRun>());
            s_Check(lg.Links[1].Count == 0, W, "a lift whose base is the other's base is no target (a 100 m lift)");
            s_Check(lg.Links[2].Count == 0 && lg.EndOf(2) == LiftTopEnd.Unknown, W, "no top station: no link, top end unknown");
            s_Check(lg.Links[0].Count == 1 && lg.Links[0][0].Target == 2, W, "A's top links to the lift above (its base 100 m on)");
        }

        // RG-14 the reach and the uphill limit: a base at most TransferClimbM above the top and within TransferM (both inclusive).
        private static void Rg14Reach()
        {
            const string W = "rungraph/RG-14";
            int Links(float baseZ, float baseY)
            {
                var lifts = new List<GraphLift> { LT(0, 0, 1000, 800, 1300), LT(0, baseZ, baseY, baseZ + 600, baseY + 200) };
                return SkiRunGraphRules.BuildLifts(lifts, null, SkiRunGraphRules.Build(new List<GraphRun>(), lifts), new List<GraphRun>()).Links[0].Count;
            }
            s_Check(Links(949, 1300) == 1 && Links(950, 1300) == 1 && Links(951, 1300) == 0, W, "149 / 150 m link, 151 m none");
            s_Check(Links(900, 1304.9f) == 1 && Links(900, 1305f) == 1 && Links(900, 1305.1f) == 0, W, "4.9 / 5 m up link, 5.1 m none");
            s_Check(Links(900, 1100) == 1, W, "a base far below the top links (a glide down)");
            // nearest first, ties by index
            var three = new List<GraphLift> { LT(0, 0, 1000, 800, 1300), LT(100, 800, 1290, 1400, 1500), LT(0, 840, 1290, 1400, 1500), LT(-40, 800, 1290, 1400, 1500) };
            LiftGraph lg = SkiRunGraphRules.BuildLifts(three, null, SkiRunGraphRules.Build(new List<GraphRun>(), three), new List<GraphRun>());
            s_Check(lg.Links[0].Count == 3 && lg.Links[0][0].Target == 2 && lg.Links[0][1].Target == 3 && lg.Links[0][2].Target == 1, W,
                "links nearest first");
        }

        // RG-15 the deadline (the 722 / 726 rule at a top): a transfer only when the lap budget through the other lift fits (the budget
        // is its line and the part of its ride past the grace, SkiCarrierRules.LapBudgetFrames; no home margin).
        private static void Rg15Deadline()
        {
            const string W = "rungraph/RG-15";
            uint lap = 20000, now = 100000;
            s_Check(SkiRunGraphRules.TransferInTime(now, now + lap, true, lap), W, "exactly enough time: transfer");
            s_Check(!SkiRunGraphRules.TransferInTime(now, now + lap - 1, true, lap), W, "one frame short: no transfer");
            s_Check(!SkiRunGraphRules.TransferInTime(now, now - 10, true, lap), W, "past the deadline: no transfer");
            s_Check(!SkiRunGraphRules.TransferInTime(now, 0, false, lap), W, "no deadline (no Leisure): no transfer, as no lap at a run's end");
            s_Check(SkiRunGraphRules.TransferInTime(0xFFFFF000u, 0x00100000u, true, 1000), W, "the frame counter wraps");
            s_Check(SkiRunGraphRules.LineBusy(301f, 300f) && !SkiRunGraphRules.LineBusy(300f, 300f) && !SkiRunGraphRules.LineBusy(50f, 0f), W, "a long line");
        }

        // RG-16 the glide: straight from the unload point to the gate, upright, ramps from GlideSpeedMps to the cruise and back.
        private static void Rg16Glide()
        {
            const string W = "rungraph/RG-16";
            var path = new SkiPath { GlideFrom = new float2(10f, 20f), OutTo = new float2(10f, 140f), OutLen = 120f };
            SkiPose a = SkiCarrierRules.TransferPose(path, 0f, 4f), m = SkiCarrierRules.TransferPose(path, 60f, 4f), e = SkiCarrierRules.TransferPose(path, 120f, 4f);
            s_Check(math.distance(a.Position, path.GlideFrom) < 1e-4f && math.distance(e.Position, path.OutTo) < 1e-4f, W, "ends");
            s_Check(math.distance(m.Position, new float2(10f, 80f)) < 1e-3f && math.abs(m.Heading.y - 1f) < 1e-5f, W, "middle and heading");
            s_Check(m.Up.y == 1f && m.LeanRad == 0f && m.Stretch == 1f, W, "upright, no lean");
            s_Check(math.abs(a.SpeedMps - SkiCarrierRules.GlideSpeedMps) < 1e-4f && math.abs(e.SpeedMps - SkiCarrierRules.GlideSpeedMps) < 1e-4f &&
                    math.abs(m.SpeedMps - 4f) < 1e-4f, W, $"speeds {a.SpeedMps:F2} / {m.SpeedMps:F2} / {e.SpeedMps:F2}");
            // reaches the gate in about len / cruise + the ramps (at 60 fps)
            float s = 0f;
            int frames = 0;
            while (s < path.OutLen && frames < 100000)
            {
                s = SkiCarrierRules.Advance(s, 1f / 60f, SkiCarrierRules.TransferPose(path, s, 4f));
                frames++;
            }
            s_Check(frames > 120f / 4f * 60f && frames < 120f / 3f * 60f + 60, W, $"120 m in {frames} frames");
            s_Check(math.abs(SkiCarrierRules.TransferCruiseMps(12f, 0f, 150f) - SkiCarrierRules.SkateMps) < 1e-5f, W, "flat: a skate");
            s_Check(math.abs(SkiCarrierRules.TransferCruiseMps(12f, -5f, 150f) - SkiCarrierRules.SkateMps) < 1e-5f, W, "uphill: a skate");
            s_Check(math.abs(SkiCarrierRules.TransferCruiseMps(12f, 30f, 150f) - 12f * SkiCarrierRules.TransferGlideShare) < 1e-4f, W, "steep down: a glide");
            s_Check(SkiCarrierRules.TransferCruiseMps(2f, 30f, 150f) >= SkiCarrierRules.GlideSpeedMps, W, "never under the glide speed");
            float mid = SkiCarrierRules.TransferCruiseMps(12f, 12.75f, 150f);
            s_Check(mid > SkiCarrierRules.SkateMps && mid < 12f * SkiCarrierRules.TransferGlideShare, W, "a gentle descent: between");
            SkiPose zero = SkiCarrierRules.TransferPose(new SkiPath { GlideFrom = new float2(1f, 1f), OutTo = new float2(1f, 1f), OutLen = 0f }, 0f, 4f);
            s_Check(math.isfinite(zero.Position.x) && math.isfinite(zero.SpeedMps) && math.abs(math.length(zero.Heading) - 1f) < 1e-4f, W, "zero length is finite");
        }

        // RG-17 the route home through several lifts: A -> B -> C, only C's top has a run home (green); a runless A <-> B pair leads to
        // each other but home nowhere.
        private static void Rg17HomeThroughLifts()
        {
            const string W = "rungraph/RG-17";
            List<GraphRun> runs = Groups(R(0, 2400, 0, 20, 1000, band: 1));
            var lifts = new List<GraphLift> { LT(0, 0, 1000, 800, 1300), LT(0, 850, 1300, 1600, 1600), LT(0, 1650, 1600, 2400, 1900) };
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            LiftGraph lg = SkiRunGraphRules.BuildLifts(lifts, Tops(new int[0], new int[0], new[] { 0 }), g, runs);
            s_Check(lg.HasHome[0] && lg.HomeBand[0] == 1 && lg.HasHome[1] && lg.HomeBand[1] == 1, W, "the green home from C's top reaches A's top");
            bool[] reach = SkiRunGraphRules.Reachable(g, lg, new List<bool> { true, false, false }, out bool[] fed);
            s_Check(fed[1] && fed[2] && reach[0], W, "A feeds B feeds C");
            // A <-> B, both tops at the other's base, no run
            var pair = new List<GraphLift> { LT(0, 0, 1000, 100, 1000), LT(0, 100, 1000, 0, 1000) };
            lg = SkiRunGraphRules.BuildLifts(pair, null, SkiRunGraphRules.Build(new List<GraphRun>(), pair), new List<GraphRun>());
            s_Check(lg.EndOf(0) == LiftTopEnd.Lift && lg.EndOf(1) == LiftTopEnd.Lift && !lg.HasHome[0] && !lg.HasHome[1], W, "a runless loop: no home");
        }

        private static GraphRun R(float ax, float az, float bx, float bz, float endY, float width = 30f, sbyte band = 2, int group = -1, bool bowl = false)
        {
            return new GraphRun { Shape = TrailRules.Line(new float2(ax, az), new float2(bx, bz), width), EndY = endY, Band = band, Group = group, Bowl = bowl };
        }

        private static GraphLift L(float x, float z, float y) => new GraphLift { Base = new float2(x, z), BaseY = y, Top = new float2(x, z + 800f), TopY = y + 300f };

        private static List<GraphRun> Groups(params GraphRun[] runs)
        {
            var list = new List<GraphRun>(runs);
            for (int i = 0; i < list.Count; i++)
                if (list[i].Group < 0)
                    list[i].Group = 1000 + i;
            return list;
        }

        private static void Rg1Chain()
        {
            const string W = "rungraph/RG-1";
            // A: (0,1000) -> (0,500), end y 1500; B: (0,495) -> (0,0), end y 1300; a lift base at (0,-40)
            List<GraphRun> runs = Groups(R(0, 1000, 0, 500, 1500), R(0, 495, 0, 0, 1300));
            var lifts = new List<GraphLift> { L(0, -40, 1295) };
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            RunExit a = g.First(0, RunExitKind.Run);
            s_Check(a.Kind == RunExitKind.Run && a.Target == 1, W, $"A has no Run exit onto B ({a.Kind} {a.Target})");
            s_Check(a.EntryM < 1f, W, $"A joins B at {a.EntryM:F1} m, want near 0");
            s_Check(g.First(0, RunExitKind.LiftBase).Kind == RunExitKind.None, W, "A has a lift base 540 m away");
            RunExit b = g.First(1, RunExitKind.LiftBase);
            s_Check(b.Kind == RunExitKind.LiftBase && b.Target == 0 && math.abs(b.DistanceM - 40f) < 0.01f, W, "B's lift base");
            s_Check(g.ReachesLift[0] && g.ReachesLift[1], W, "both reach a lift");
            s_Check(g.First(1, RunExitKind.Run).Kind == RunExitKind.None, W, "B (lower) has no Run exit back onto A");
        }

        private static void Rg2Merge()
        {
            const string W = "rungraph/RG-2";
            // B runs west -> east at z = 0 over 600 m, end y 1200; A comes down from the north and ends 5 m above B's line at x = 250
            List<GraphRun> runs = Groups(R(250, 600, 250, 5, 1400), R(0, 0, 600, 0, 1200));
            RunGraph g = SkiRunGraphRules.Build(runs, new List<GraphLift>());
            RunExit a = g.First(0, RunExitKind.Run);
            s_Check(a.Kind == RunExitKind.Run && a.Target == 1, W, "A does not merge onto B");
            s_Check(math.abs(a.EntryM - 250f) < 0.5f && math.abs(a.DistanceM - 5f) < 0.01f, W, $"merge at {a.EntryM:F1} m / {a.DistanceM:F2} m, want 250 / 5");
            // A ends 10 m before B's end: under ChainMinM left
            runs = Groups(R(590, 600, 590, 5, 1400), R(0, 0, 600, 0, 1200));
            g = SkiRunGraphRules.Build(runs, new List<GraphLift>());
            s_Check(g.First(0, RunExitKind.Run).Kind == RunExitKind.None, W, "merge with 10 m left below should not count");
            // beyond half the width + JoinMarginM (15 + 12 = 27 m): none; just inside: one
            runs = Groups(R(250, 600, 250, 28, 1400), R(0, 0, 600, 0, 1200));
            g = SkiRunGraphRules.Build(runs, new List<GraphLift>());
            s_Check(g.First(0, RunExitKind.Run).Kind == RunExitKind.None, W, "28 m off a 30 m run should not join");
            runs = Groups(R(250, 600, 250, 26, 1400), R(0, 0, 600, 0, 1200));
            g = SkiRunGraphRules.Build(runs, new List<GraphLift>());
            s_Check(g.First(0, RunExitKind.Run).Kind == RunExitKind.Run, W, "26 m off a 30 m run should join");
        }

        private static void Rg3Height()
        {
            const string W = "rungraph/RG-3";
            // two runs whose ends lie on each other's spine, both ending at y 1000: no exit
            List<GraphRun> runs = Groups(R(0, 0, 300, 0, 1000), R(300, 0, 0, 0, 1000));
            RunGraph g = SkiRunGraphRules.Build(runs, new List<GraphLift>());
            s_Check(g.Exits[0].Count == 0 && g.Exits[1].Count == 0, W, "equal-height ends must not chain");
            // 0.5 m lower is still under ChainDropM
            runs = Groups(R(0, 0, 300, 0, 1000), R(300, 0, 0, 0, 999.5f));
            g = SkiRunGraphRules.Build(runs, new List<GraphLift>());
            s_Check(g.First(0, RunExitKind.Run).Kind == RunExitKind.None, W, "0.5 m lower is under ChainDropM");
            // one group: never an exit inside it
            runs = new List<GraphRun> { R(0, 500, 0, 10, 1500, group: 7), R(0, 0, 0, -500, 1000, group: 7) };
            g = SkiRunGraphRules.Build(runs, new List<GraphLift>());
            s_Check(g.Exits[0].Count == 0, W, "an exit inside one group");
            // every Run exit ends lower (a random field of 60 runs): no cycle possible
            var rnd = new System.Random(5);
            var field = new List<GraphRun>();
            for (int i = 0; i < 60; i++)
            {
                float x = rnd.Next(0, 2000), z = rnd.Next(0, 2000), dx = rnd.Next(-400, 400), dz = rnd.Next(-400, 400);
                field.Add(R(x, z, x + dx, z + dz, rnd.Next(800, 1600), rnd.Next(10, 60)));
            }
            g = SkiRunGraphRules.Build(Groups(field.ToArray()), new List<GraphLift>());
            bool lower = true;
            int edges = 0;
            for (int r = 0; r < field.Count; r++)
                foreach (RunExit e in g.Exits[r])
                    if (e.Kind == RunExitKind.Run)
                    {
                        edges++;
                        lower &= field[e.Target].EndY <= field[r].EndY - SkiRunGraphRules.ChainDropM;
                    }
            s_Check(lower, W, "a Run exit to a run that does not end lower");
            s_Check(edges > 0, W, "the random field made no edge (the test proves nothing)");
        }

        private static void Rg4Bowl()
        {
            const string W = "rungraph/RG-4";
            // a bowl of three fall lines (group 3), 200 m wide, all ending at the exit (0, 0); a trail ending 40 m east of the middle line
            List<GraphRun> runs = Groups(
                R(-80, 600, 0, 0, 1000, 70f, 3, 3, true),
                R(0, 600, 0, 0, 1000, 70f, 3, 3, true),
                R(80, 600, 0, 0, 1000, 70f, 3, 3, true),
                R(400, 400, 40, 300, 1250, 25f, 2));
            RunGraph g = SkiRunGraphRules.Build(runs, new List<GraphLift> { L(0, -60, 995) });
            for (int i = 0; i < 3; i++)
            {
                s_Check(g.First(i, RunExitKind.Run).Kind == RunExitKind.None, W, $"bowl line {i} exits onto its own bowl");
                s_Check(g.First(i, RunExitKind.LiftBase).Kind == RunExitKind.LiftBase, W, $"bowl line {i} has no lift at the exit");
            }
            RunExit t = g.First(3, RunExitKind.Run);
            s_Check(t.Kind == RunExitKind.Run && t.Target < 3, W, "a trail ending inside the bowl does not join a line");
            s_Check(g.ReachesLift[3], W, "the trail into the bowl does not reach the lift");
            // the same trail end about 110 m off the nearest line: past the bowl margin (35 + 30 = 65 m)
            runs[3] = R(400, 400, 150, 300, 1250, 25f, 2, 1003);
            g = SkiRunGraphRules.Build(runs, new List<GraphLift> { L(0, -60, 995) });
            s_Check(g.First(3, RunExitKind.Run).Kind == RunExitKind.None, W, "a trail 110 m off the bowl's lines joins it");
        }

        private static void Rg5RunOut()
        {
            const string W = "rungraph/RG-5";
            List<GraphRun> runs = Groups(R(0, 1000, 0, 0, 1000));
            RunGraph g = SkiRunGraphRules.Build(runs, new List<GraphLift> { L(0, -200, 1004) });
            RunExit e = g.First(0, RunExitKind.LiftRunOut);
            s_Check(e.Kind == RunExitKind.LiftRunOut && math.abs(e.DistanceM - 200f) < 0.01f, W, "a base 200 m away 4 m up is a run-out");
            s_Check(g.ReachesLift[0] && g.RunOut == 1, W, "the run-out reaches a lift");
            g = SkiRunGraphRules.Build(runs, new List<GraphLift> { L(0, -200, 1010) });
            s_Check(g.Exits[0].Count == 0 && !g.ReachesLift[0] && g.Nowhere == 1, W, "a base 10 m up is no run-out");
            g = SkiRunGraphRules.Build(runs, new List<GraphLift> { L(0, -320, 990) });
            s_Check(g.Exits[0].Count == 0 && g.EndOf(0) == RunEnd.Nowhere, W, "a base 320 m away is no run-out");
            // a base within BottomReachM wins over a nearer-looking run-out
            g = SkiRunGraphRules.Build(runs, new List<GraphLift> { L(0, -250, 990), L(0, -140, 1100) });
            s_Check(g.First(0, RunExitKind.LiftBase).Target == 1 && g.First(0, RunExitKind.LiftRunOut).Kind == RunExitKind.None, W,
                "the base within 150 m comes first (any height), no run-out then");
        }

        private static void Rg6Counts()
        {
            const string W = "rungraph/RG-6";
            // 0 -> lift; 1 -> onto 0; 2 run-out; 3 nowhere; 4 -> onto 3 (so nowhere too)
            List<GraphRun> runs = Groups(
                R(0, 1000, 0, 0, 1000),
                R(-300, 800, -10, 500, 1300),
                R(2000, 1000, 2000, 0, 1000),
                R(4000, 1000, 4000, 0, 1000),
                R(4300, 800, 4010, 500, 1300));
            var lifts = new List<GraphLift> { L(0, -50, 995), L(2000, -250, 1002) };
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            s_Check(g.Ends == 5 && g.ToLift == 1 && g.ToRun == 2 && g.RunOut == 1 && g.Nowhere == 1, W,
                $"counts {g.Ends}/{g.ToLift}/{g.ToRun}/{g.RunOut}/{g.Nowhere}, want 5/1/2/1/1");
            s_Check(g.ToLift + g.ToRun + g.RunOut + g.Nowhere == g.Ends, W, "the counts do not add up");
            s_Check(math.abs(SkiRunGraphRules.ReachShare(g) - 0.8f) < 1e-5f, W, $"reach share {SkiRunGraphRules.ReachShare(g)}");
            s_Check(math.abs(SkiRunGraphRules.LiftShare(g) - 0.6f) < 1e-5f, W, $"lift share {SkiRunGraphRules.LiftShare(g)}");
            s_Check(g.EndOf(1) == RunEnd.Lift && g.EndOf(4) == RunEnd.Nowhere && g.EndOf(9) == RunEnd.Unknown, W, "EndOf");
            RunGraph empty = SkiRunGraphRules.Build(new List<GraphRun>(), lifts);
            s_Check(empty.Ends == 0 && SkiRunGraphRules.LiftShare(empty) == 0f, W, "empty graph");
        }

        private static void Rg7Closed()
        {
            const string W = "rungraph/RG-7";
            List<GraphRun> runs = Groups(R(0, 1000, 0, 500, 1500), R(0, 495, 0, 0, 1300));
            runs[1].Open = false;
            RunGraph g = SkiRunGraphRules.Build(runs, new List<GraphLift> { L(0, -40, 1295) });
            s_Check(g.First(0, RunExitKind.Run).Kind == RunExitKind.None, W, "an exit onto a closed run");
            s_Check(!g.ReachesLift[0], W, "the run above a closed run still reaches the lift through it");
        }

        private static void Rg8Picks()
        {
            const string W = "rungraph/RG-8";
            // reach first: a green that leads nowhere and a blue that leads home, a green (tier 0) skier
            var bands = new List<sbyte> { 1, 2 };
            var reach = new List<bool> { false, true };
            s_Check(SkiRunGraphRules.PickRoute(0, bands, reach, 77u) == 1, W, "a beginner should take the blue that leads home over a dead-end green");
            // no intermediate way down: a black (leads home) and a green dead end; a blue (tier 1) skier takes the black
            bands = new List<sbyte> { 3, 1 };
            reach = new List<bool> { true, false };
            s_Check(SkiRunGraphRules.PickRoute(1, bands, reach, 5u) == 0, W, "no intermediate way down: the black that leads home");
            // the easiest of the routes home when none fits
            bands = new List<sbyte> { 4, 3, 1 };
            reach = new List<bool> { true, true, false };
            s_Check(SkiRunGraphRules.PickRoute(0, bands, reach, 9u) == 1, W, "the easiest route home (black before double)");
            // uniform among fitting routes home (3 blues home, 1 blue nowhere): about a third each over 30,000 skiers
            bands = new List<sbyte> { 2, 2, 2, 2 };
            reach = new List<bool> { true, false, true, true };
            var hits = new int[4];
            for (uint h = 0; h < 30000; h++)
                hits[SkiRunGraphRules.PickRoute(2, bands, reach, math.hash(new uint2(h, 3u)))]++;
            s_Check(hits[1] == 0, W, "picked the dead end with routes home available");
            for (int i = 0; i < 4; i += i == 0 ? 2 : 1)
                s_Check(math.abs(hits[i] / 30000f - 1f / 3f) < 0.02f, W, $"route {i} share {hits[i] / 30000f:F3}, want 1/3");
            // nothing reaches a lift: S1a's PickRun (fits, else the easiest)
            bands = new List<sbyte> { 3, 1 };
            reach = new List<bool> { false, false };
            s_Check(SkiRunGraphRules.PickRoute(0, bands, reach, 1u) == SkiCarrierRules.PickRun(0, bands, 1u), W, "no route home: PickRun");
            s_Check(SkiRunGraphRules.PickRoute(0, new List<sbyte>(), new List<bool>(), 1u) == -1, W, "empty: -1");
            // RunExitsOf lists only Run exits, with their targets' bands and reach
            List<GraphRun> runs = Groups(R(250, 600, 250, 5, 1400, band: 2), R(0, 0, 600, 0, 1200, band: 3), R(250, 3, 250, -400, 1100, band: 1));
            RunGraph g = SkiRunGraphRules.Build(runs, new List<GraphLift> { L(600, -30, 1195) });
            var idx = new List<int>();
            var b = new List<sbyte>();
            var rl = new List<bool>();
            SkiRunGraphRules.RunExitsOf(g, runs, 0, idx, b, rl);
            s_Check(idx.Count == 2 && b.Contains(3) && b.Contains(1), W, $"RunExitsOf: {idx.Count} exits");
            int black = b.IndexOf(3), green = b.IndexOf(1);
            s_Check(black >= 0 && green >= 0 && rl[black] && !rl[green], W, "RunExitsOf reach flags");
        }

        private static void Rg9Traffic()
        {
            const string W = "rungraph/RG-9";
            RunFeatures groomed = RunFeatures.FromKind((int)RunKind.Groomed);
            RunFeatures natural = RunFeatures.FromKind((int)RunKind.Natural);
            RunFeatures cat = RunFeatures.FromKind((int)RunKind.CatTrack);
            // a 10 m x 40 m blue segment: 0.04 ha x 25 = 1 skier
            s_Check(math.abs(SkiRunGraphRules.SegmentCapacity(2, groomed, 400f) - 1f) < 1e-4f, W, "blue capacity");
            s_Check(math.abs(SkiRunGraphRules.SegmentCapacity(1, groomed, 400f) - 1.8f) < 1e-4f, W, "green capacity");
            s_Check(math.abs(SkiRunGraphRules.SegmentCapacity(2, natural, 400f) - 0.5f) < 1e-4f, W, "natural halves it");
            s_Check(math.abs(SkiRunGraphRules.SegmentCapacity(1, cat, 400f) - 0.45f) < 1e-4f, W, "a cat track is a quarter");
            s_Check(math.abs(SkiRunGraphRules.SegmentCapacity(-1, groomed, 400f) - 0.6f) < 1e-4f, W, "unrated reads 15 per ha");
            s_Check(SkiRunGraphRules.SegmentCapacity(0, groomed, 400f) > 0f, W, "a flat stretch still holds skiers");
            s_Check(SkiRunGraphRules.SegmentCapacity(2, groomed, 0f) == 0f, W, "no area: no capacity");
            // the load: 600 skier-frames over 1,200 frames on a capacity of 1 = 0.5 (half full on average)
            s_Check(math.abs(SkiRunGraphRules.Load(600, 1200, 1f) - 0.5f) < 1e-6f, W, "load");
            s_Check(SkiRunGraphRules.Load(600, 0, 1f) == 0f && SkiRunGraphRules.Load(600, 1200, 0f) == 0f, W, "load guards");
            // the trail segment of a spine arc: 100 m spine, 10 segments
            s_Check(SkiRunGraphRules.TrailSegmentOf(0f, 100f, false, 100f, 10) == 0, W, "top segment");
            s_Check(SkiRunGraphRules.TrailSegmentOf(55f, 100f, false, 100f, 10) == 5, W, "middle segment");
            s_Check(SkiRunGraphRules.TrailSegmentOf(100f, 100f, false, 100f, 10) == 9, W, "end clamps to the last segment");
            s_Check(SkiRunGraphRules.TrailSegmentOf(0f, 100f, true, 100f, 10) == 9, W, "a reversed spine starts at the trail's last segment");
            s_Check(SkiRunGraphRules.TrailSegmentOf(15f, 100f, true, 100f, 10) == 8, W, "reversed 15 m");
            s_Check(SkiRunGraphRules.TrailSegmentOf(98f, 98f, false, 100f, 10) == 9, W, "a resampled spine a little short reaches the last segment");
            s_Check(SkiRunGraphRules.TrailSegmentOf(-5f, 100f, false, 100f, 10) == 0 && SkiRunGraphRules.TrailSegmentOf(5f, 100f, false, 100f, 0) == 0, W, "guards");
        }

        private static void Rg10LongChain()
        {
            const string W = "rungraph/RG-10";
            // 40 runs in a staircase, each ending at the next one's top, the last at a lift: all reach it
            var runs = new List<GraphRun>();
            for (int i = 0; i < 40; i++)
                runs.Add(R(0, -i * 200f, 0, -i * 200f - 198f, 2000f - i * 20f));
            runs.Reverse();   // the input order must not matter
            RunGraph g = SkiRunGraphRules.Build(Groups(runs.ToArray()), new List<GraphLift> { L(0, -39 * 200f - 230f, 1200f) });
            bool all = true;
            for (int i = 0; i < runs.Count; i++)
                all &= g.ReachesLift[i];
            s_Check(all, W, "a 40-run staircase does not close in one pass");
            s_Check(g.ToRun == 39 && g.ToLift == 1, W, $"staircase counts {g.ToRun} / {g.ToLift}");
            // the box prefilter agrees with brute force over a random field
            var rnd = new System.Random(11);
            var field = new List<GraphRun>();
            for (int i = 0; i < 80; i++)
            {
                float x = rnd.Next(0, 1500), z = rnd.Next(0, 1500);
                field.Add(R(x, z, x + rnd.Next(-300, 300), z + rnd.Next(-300, 300), rnd.Next(900, 1500), rnd.Next(10, 80), (sbyte)rnd.Next(1, 5), bowl: rnd.Next(0, 6) == 0));
            }
            g = SkiRunGraphRules.Build(Groups(field.ToArray()), new List<GraphLift>());
            int mismatches = 0;
            for (int r = 0; r < field.Count; r++)
            {
                float2 end = field[r].Shape.Pos[field[r].Shape.Count - 1];
                for (int k = 0; k < field.Count; k++)
                {
                    if (k == r)
                        continue;
                    GraphRun b = field[k];
                    float d = TrailRules.DistanceToSpine(b.Shape, end, out float at, out float w);
                    bool want = b.EndY <= field[r].EndY - SkiRunGraphRules.ChainDropM &&
                                d <= w * 0.5f + (b.Bowl ? SkiRunGraphRules.BowlJoinMarginM : SkiRunGraphRules.JoinMarginM) &&
                                TrailRules.LengthM(b.Shape) - at >= SkiRunGraphRules.ChainMinM;
                    bool have = false;
                    foreach (RunExit e in g.Exits[r])
                        have |= e.Kind == RunExitKind.Run && e.Target == k;
                    if (want != have)
                        mismatches++;
                }
            }
            s_Check(mismatches == 0, W, $"{mismatches} prefilter mismatches against brute force");
        }

        // RG-18 (r14 perf): the geometry and open split. WithOpen(BuildGeometry) equals a brute force graph (exits onto open targets only, the
        // closure by fixpoint, the counts) for 40 random closure sets over a random field with lifts; the geometry is not changed by
        // WithOpen; one closure flip needs no new geometry. LiftsDiffer: the same lifts are no change, a moved station, a new station, a new
        // kind or another count are. Source pins: the open path never builds geometry; an open flag, a band or a hazard reason owes only the
        // open pass; a lift revision rebuilds geometry only through LiftsDiffer; CountAtTop reads the cached top reach.
        private static void Rg18OpenSplit()
        {
            const string W = "rungraph/RG-18";
            var rnd = new System.Random(18);
            var field = new List<GraphRun>();
            for (int i = 0; i < 70; i++)
            {
                float x = rnd.Next(0, 1500), z = rnd.Next(0, 1500);
                field.Add(R(x, z, x + rnd.Next(-300, 300), z + rnd.Next(-300, 300), rnd.Next(900, 1500), rnd.Next(10, 80), (sbyte)rnd.Next(1, 5), bowl: rnd.Next(0, 6) == 0));
            }
            List<GraphRun> runs = Groups(field.ToArray());
            var lifts = new List<GraphLift>();
            for (int i = 0; i < 6; i++)
                lifts.Add(L(rnd.Next(0, 1500), rnd.Next(0, 1500), rnd.Next(850, 1300)));
            RunGraph geo = SkiRunGraphRules.BuildGeometry(runs, lifts);
            int geoExits = 0;
            foreach (List<RunExit> ex in geo.Exits)
                geoExits += ex.Count;
            int bad = 0, closedSets = 0;
            for (int set = 0; set < 40; set++)
            {
                foreach (GraphRun r in runs)
                    r.Open = rnd.Next(0, 4) != 0;
                RunGraph g = SkiRunGraphRules.WithOpen(geo, runs);
                closedSets++;
                // brute force: the exits of the geometry onto open targets, in the same order; lift exits kept
                for (int r = 0; r < runs.Count; r++)
                {
                    var want = new List<RunExit>();
                    foreach (RunExit e in geo.Exits[r])
                        if ((e.Kind != RunExitKind.Run && e.Kind != RunExitKind.Split) || runs[e.Target].Open)
                            want.Add(e);
                    if (want.Count != g.Exits[r].Count)
                    {
                        bad++;
                        continue;
                    }
                    for (int k = 0; k < want.Count; k++)
                        if (want[k].Kind != g.Exits[r][k].Kind || want[k].Target != g.Exits[r][k].Target || want[k].EntryM != g.Exits[r][k].EntryM)
                            bad++;
                }
                // the closure by fixpoint
                var reach = new bool[runs.Count];
                for (bool changed = true; changed;)
                {
                    changed = false;
                    for (int r = 0; r < runs.Count; r++)
                    {
                        if (reach[r])
                            continue;
                        foreach (RunExit e in g.Exits[r])
                            if ((e.Kind != RunExitKind.Run && e.Kind != RunExitKind.Split) || reach[e.Target])
                            {
                                reach[r] = changed = true;
                                break;
                            }
                    }
                }
                for (int r = 0; r < runs.Count; r++)
                    if (reach[r] != g.ReachesLift[r])
                        bad++;
                if (g.ToLift + g.ToRun + g.RunOut + g.Nowhere != g.Ends || g.Ends != runs.Count)
                    bad++;
                // the same as a fresh Build
                RunGraph fresh = SkiRunGraphRules.Build(runs, lifts);
                for (int r = 0; r < runs.Count; r++)
                    if (fresh.Exits[r].Count != g.Exits[r].Count || fresh.ReachesLift[r] != g.ReachesLift[r])
                        bad++;
            }
            int geoAfter = 0;
            foreach (List<RunExit> ex in geo.Exits)
                geoAfter += ex.Count;
            s_Check(bad == 0, W, $"WithOpen differs from brute force or a fresh Build {bad} times over {closedSets} closure sets");
            s_Check(geoAfter == geoExits, W, $"WithOpen changed the geometry ({geoExits} -> {geoAfter} exits)");
            s_Check(geo.Order != null && geo.Order.Length == runs.Count, W, "the geometry keeps the closure order");
            // a closure on a chain: the run behind it loses its way home, the geometry still holds the exit
            List<GraphRun> chain = Groups(R(0, 1000, 0, 500, 1500), R(0, 495, 0, 0, 1300));
            var lift = new List<GraphLift> { L(0, -40, 1295) };
            RunGraph cg = SkiRunGraphRules.BuildGeometry(chain, lift);
            chain[1].Open = false;
            RunGraph closed = SkiRunGraphRules.WithOpen(cg, chain);
            s_Check(!closed.ReachesLift[0] && closed.ReachesLift[1] && cg.First(0, RunExitKind.Run).Target == 1, W, "B closed: A leads nowhere, the geometry keeps A -> B");
            chain[1].Open = true;
            s_Check(SkiRunGraphRules.WithOpen(cg, chain).ReachesLift[0], W, "B open again: A reaches the lift without new geometry");

            // LiftsDiffer
            var a = new List<GraphLift> { LT(0, 0, 1000, 800, 1300), LT(100, 0, 1000, 800, 1300) };
            var ids = new List<int> { 5, 6 };
            var tops = new List<int> { 7, 8 };
            var tram = new List<bool> { false, false };
            s_Check(SkiRunGraphRules.LiftsDiffer(a, ids, tops, tram, new List<GraphLift>(a), new List<int>(ids), new List<int>(tops), new List<bool>(tram), 0.01f) == null,
                    W, "the same lifts in the same places differ");
            var moved = new List<GraphLift>(a);
            GraphLift m = moved[1];
            m.Top += new float2(0.02f, 0f);
            moved[1] = m;
            s_Check(SkiRunGraphRules.LiftsDiffer(a, ids, tops, tram, moved, ids, tops, tram, 0.01f) != null, W, "a top station 2 cm away is no change");
            m.Top -= new float2(0.015f, 0f);
            moved[1] = m;
            s_Check(SkiRunGraphRules.LiftsDiffer(a, ids, tops, tram, moved, ids, tops, tram, 0.01f) == null, W, "5 mm is a change");
            s_Check(SkiRunGraphRules.LiftsDiffer(a, ids, tops, tram, a, ids, new List<int> { 7, 9 }, tram, 0.01f) != null, W, "another top station is no change");
            s_Check(SkiRunGraphRules.LiftsDiffer(a, ids, tops, tram, a, ids, tops, new List<bool> { false, true }, 0.01f) != null, W, "another kind is no change");
            s_Check(SkiRunGraphRules.LiftsDiffer(a, ids, tops, tram, a.GetRange(0, 1), ids.GetRange(0, 1), tops.GetRange(0, 1), tram.GetRange(0, 1), 0.01f) != null,
                    W, "one lift fewer is no change");

            // source pins (the system side has no host)
            string path = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Graph.cs");
            string main = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.cs");
            if (!s_Check(path != null && main != null, W, "SkiCarrierSystem sources not found"))
                return;
            string graph = System.IO.File.ReadAllText(path), sys = System.IO.File.ReadAllText(main);
            string open = Body(graph, "private void OpenPass()");
            s_Check(open != null && !open.Contains("BuildGeometry") && !open.Contains("DistanceToSpine") && !open.Contains("StartsAtTop") &&
                    open.Contains("SkiRunGraphRules.WithOpen("), W, "OpenPass must stay cheap: WithOpen only, no geometry, no StartsAtTop");
            string update = Body(graph, "private void UpdateGraph()");
            s_Check(update != null && update.Contains("SkiRunGraphRules.LiftsDiffer(") && !update.Contains("m_GraphOwed") &&
                    update.Contains("Skiers [rebuild] full graph:") && update.Contains("Skiers [rebuild] skipped:"), W,
                    "UpdateGraph: a lift revision rebuilds geometry only through LiftsDiffer, and every rebuild and skip logs its reason");
            string sync = Body(sys, "private void SyncSpines()");
            s_Check(sync != null && !sync.Contains("OweGeometry(") && System.Text.RegularExpressions.Regex.Matches(sync, "OweOpenPass\\(").Count == 2, W,
                    "SyncSpines: an open flag, a band or a hazard reason owes only the open pass");
            string count = Body(sys, "private void CountAtTop(");
            s_Check(count != null && count.Contains("TopReachAt(") && !count.Contains("StartsAtTop("), W, "CountAtTop reads the cached top reach");
        }

        /// <summary>The body of the method whose signature starts with <paramref name="head"/> (brace matched), else null.</summary>
        private static string Body(string text, string head)
        {
            int i = text.IndexOf(head, StringComparison.Ordinal);
            if (i < 0)
                return null;
            int open = text.IndexOf('{', i);
            int depth = 0;
            for (int k = open; k < text.Length; k++)
            {
                if (text[k] == '{')
                    depth++;
                else if (text[k] == '}' && --depth == 0)
                    return text.Substring(open, k - open + 1);
            }
            return null;
        }
    }
}
