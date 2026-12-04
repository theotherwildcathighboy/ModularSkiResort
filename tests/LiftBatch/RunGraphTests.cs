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

using System;
using System.Collections.Generic;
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
            s_Check = null;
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
    }
}
