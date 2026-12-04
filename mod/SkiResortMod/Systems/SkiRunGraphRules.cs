// The run graph (1.1 S1b, PLAN-1.1 "S1b Run graph on trails"): where a skier can go when its run ends. Pure rules, host-tested (tests/LiftBatch
// RG-1..RG-9, tests/MigrationBatch MB-G on the Corwen and torture trail layouts). SkiCarrierSystem.Graph.cs feeds it the live spines (trails,
// bowl fall lines, 1.0.x run areas) and the lifts, and asks it at each run's end.
//   * A run end has exits, nearest first in each kind:
//       LiftBase    a lift's base station within BottomReachM (150 m) of the end: the lead-out to its line (S1a's rule).
//       Run         another run whose spine passes within its half width + JoinMarginM of the end (BowlJoinMarginM for a bowl line), with
//                   ChainMinM or more left below the entry point and its own end at least ChainDropM lower than this end. The trails' T2b
//                   junctions (Chain, Merge) are the exact case; painted 1.0.x runs that overlap are the loose one. The height rule keeps the
//                   graph acyclic: every hop ends lower.
//       LiftRunOut  no base within BottomReachM, but one within RunOutM that sits at most RunOutClimbM above the end: a longer lead-out
//                   (a run-out to the lift).
//   * ReachesLift: the run's end reaches a lift directly, by a run-out, or through runs that do (closure in end-height order).
//   * The end of a run whose ReachesLift is false leads nowhere (RunEnd.Nowhere): its skiers go home there (released at the nearest walk lane
//     by L1's release ladder). The hub names it on the run (RunLive.runEnd) and the log line "Skiers [graph]" lists such runs.
//   * Picks (DECISIONS "planner: plausibility over rules" spirit, soft rules): a skier takes a route that leads back to a lift before one that
//     does not; among those, a run its ability fits (SkiCarrierRules.BandFits); with no fitting route to a lift it takes the easiest route to a
//     lift (a resort with no intermediate way down still runs: an intermediate skis the black that leads home); with no route to a lift at
//     all, the ability rule of S1a (fits, else the easiest).
//   * Traffic (T3's hook): a segment's load = the skiers on it on average over the window / its comfortable carrying capacity (skiers per
//     hectare by band x the kind factor, SkiResortScore.SkiersPerHa / SkiersFactorOf). TrailSnowSystem.SetTraffic takes it per 10 m segment.
// Pure file: System + Unity.Mathematics only (net48 mod and the net8 hosts).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public enum RunExitKind : byte { None = 0, LiftBase = 1, Run = 2, LiftRunOut = 3 }

    /// <summary>The hub's RUN_END (RunLive.runEnd): where a run's end leads. Unknown = no spine (not skied, or skiers off).</summary>
    public enum RunEnd : byte { Unknown = 0, Lift = 1, Nowhere = 2 }

    /// <summary>One way off a run's end.</summary>
    public struct RunExit
    {
        public RunExitKind Kind;
        /// <summary>The lift index (LiftBase, LiftRunOut) or the run index (Run) in the caller's lists.</summary>
        public int Target;
        /// <summary>Run exits: the arc (m) on the target's spine where the skier joins it.</summary>
        public float EntryM;
        /// <summary>Plan distance from the end to the target (m).</summary>
        public float DistanceM;
    }

    /// <summary>One spine of the graph: a trail, a bowl's fall line or a 1.0.x run's centerline, in skiing order (top first).</summary>
    public sealed class GraphRun
    {
        public TrailShape Shape;   // positions (m) and FULL widths (m), top first
        public float EndY;         // terrain height at the end (m)
        public sbyte Band;         // SlopeBand (negative = pending / unrated, read as blue)
        public bool Bowl;          // a bowl's fall line (the bowl is wide: BowlJoinMarginM)
        public bool Open = true;   // the player's open flag: a closed run takes no skiers
        public int Group;          // runs of one entity share a group (a bowl's lines): never an exit to the same group

        internal float[] Arc;
        internal float LengthM;
        internal float4 Box;       // xmin, zmin, xmax, zmax, widened by half the widest width + the join margin
    }

    /// <summary>A lift as the graph sees it: its base station (the line) and its top station.</summary>
    public struct GraphLift
    {
        public float2 Base;
        public float BaseY;
        public float2 Top;
        public float TopY;
    }

    /// <summary>The graph of one build: exits per run, the closure and the counts.</summary>
    public sealed class RunGraph
    {
        public List<RunExit>[] Exits;
        public bool[] ReachesLift;
        /// <summary>Counts over the runs (one end each): to a lift base, onto another run, by a run-out, nowhere.</summary>
        public int Ends, ToLift, ToRun, RunOut, Nowhere;

        public RunEnd EndOf(int run) =>
            run < 0 || ReachesLift == null || run >= ReachesLift.Length ? RunEnd.Unknown : ReachesLift[run] ? RunEnd.Lift : RunEnd.Nowhere;

        /// <summary>The first exit of a kind, else an exit of Kind None.</summary>
        public RunExit First(int run, RunExitKind kind)
        {
            if (Exits != null && run >= 0 && run < Exits.Length)
                foreach (RunExit e in Exits[run])
                    if (e.Kind == kind)
                        return e;
            return default;
        }
    }

    public static class SkiRunGraphRules
    {
        /// <summary>A lift base within this of a run's end takes its skiers straight into the line (S1a's BottomReachM).</summary>
        public const float BottomReachM = SkiCarrierRules.BottomReachM;
        /// <summary>A run-out: a base this far from the end at most (no base within BottomReachM)...</summary>
        public const float RunOutM = 300f;
        /// <summary>...and at most this much higher than the end (a skier skates a few meters up, never climbs).</summary>
        public const float RunOutClimbM = 5f;
        /// <summary>A run end joins another run whose spine passes within its half width plus this (m).</summary>
        public const float JoinMarginM = 12f;
        /// <summary>The same for a bowl's fall line: the bowl is wide and its lines sit inside it.</summary>
        public const float BowlJoinMarginM = 30f;
        /// <summary>At least this much of the other run below the entry point (m).</summary>
        public const float ChainMinM = 20f;
        /// <summary>The other run's end lies at least this much lower than this end (m): every hop goes down, so no loop.</summary>
        public const float ChainDropM = 1f;
        /// <summary>Hops between two lifts at most (a guard; the height rule already forbids loops).</summary>
        public const int MaxHops = 16;

        /// <summary>Fills Arc, LengthM and Box of each run (once per build).</summary>
        public static void Prepare(IReadOnlyList<GraphRun> runs)
        {
            for (int i = 0; i < runs.Count; i++)
            {
                GraphRun r = runs[i];
                if (r?.Shape == null || r.Shape.Count < 2)
                    continue;
                r.Arc = TrailRules.Arc(r.Shape.Pos);
                r.LengthM = r.Arc[r.Arc.Length - 1];
                float2 lo = r.Shape.Pos[0], hi = r.Shape.Pos[0];
                float w = 0f;
                for (int k = 0; k < r.Shape.Count; k++)
                {
                    lo = math.min(lo, r.Shape.Pos[k]);
                    hi = math.max(hi, r.Shape.Pos[k]);
                    w = math.max(w, r.Shape.Width[k]);
                }
                float pad = w * 0.5f + (r.Bowl ? BowlJoinMarginM : JoinMarginM);
                r.Box = new float4(lo - pad, hi + pad);
            }
        }

        /// <summary>The graph over the runs and the lifts (see the file header). Deterministic: exits in run order, lifts nearest first.</summary>
        public static RunGraph Build(IReadOnlyList<GraphRun> runs, IReadOnlyList<GraphLift> lifts)
        {
            int n = runs?.Count ?? 0;
            Prepare(runs ?? new List<GraphRun>());
            var g = new RunGraph { Exits = new List<RunExit>[n], ReachesLift = new bool[n] };
            int nl = lifts?.Count ?? 0;
            for (int r = 0; r < n; r++)
            {
                var exits = new List<RunExit>();
                g.Exits[r] = exits;
                GraphRun a = runs[r];
                if (a?.Shape == null || a.Shape.Count < 2 || a.Arc == null)
                    continue;
                float2 end = a.Shape.Pos[a.Shape.Count - 1];
                // the nearest lift base, then the run-out
                int best = -1, runOut = -1;
                float bestD = BottomReachM, runOutD = RunOutM;
                for (int l = 0; l < nl; l++)
                {
                    float d = math.distance(lifts[l].Base, end);
                    if (d <= bestD)
                    {
                        bestD = d;
                        best = l;
                    }
                    else if (d <= runOutD && lifts[l].BaseY <= a.EndY + RunOutClimbM)
                    {
                        runOutD = d;
                        runOut = l;
                    }
                }
                if (best >= 0)
                    exits.Add(new RunExit { Kind = RunExitKind.LiftBase, Target = best, DistanceM = bestD });
                else if (runOut >= 0)
                    exits.Add(new RunExit { Kind = RunExitKind.LiftRunOut, Target = runOut, DistanceM = runOutD });
                // the runs this end joins
                for (int k = 0; k < n; k++)
                {
                    GraphRun b = runs[k];
                    if (k == r || b?.Shape == null || b.Shape.Count < 2 || b.Arc == null || !b.Open || b.Group == a.Group)
                        continue;
                    if (end.x < b.Box.x || end.y < b.Box.y || end.x > b.Box.z || end.y > b.Box.w)
                        continue;
                    if (b.EndY > a.EndY - ChainDropM)
                        continue;
                    float d = TrailRules.DistanceToSpine(b.Shape, end, out float at, out float w);
                    float reach = w * 0.5f + (b.Bowl ? BowlJoinMarginM : JoinMarginM);
                    if (d > reach || b.LengthM - at < ChainMinM)
                        continue;
                    exits.Add(new RunExit { Kind = RunExitKind.Run, Target = k, EntryM = at, DistanceM = d });
                }
            }
            // the closure in end-height order: every Run exit ends lower, so its target is decided first
            var order = new int[n];
            for (int i = 0; i < n; i++)
                order[i] = i;
            System.Array.Sort(order, (x, y) =>
            {
                float hx = runs[x]?.EndY ?? 0f, hy = runs[y]?.EndY ?? 0f;
                return hx != hy ? hx.CompareTo(hy) : x.CompareTo(y);
            });
            foreach (int r in order)
            {
                bool reach = false;
                foreach (RunExit e in g.Exits[r])
                    if (e.Kind == RunExitKind.LiftBase || e.Kind == RunExitKind.LiftRunOut || (e.Kind == RunExitKind.Run && g.ReachesLift[e.Target]))
                    {
                        reach = true;
                        break;
                    }
                g.ReachesLift[r] = reach;
            }
            for (int r = 0; r < n; r++)
            {
                if (runs[r]?.Shape == null || runs[r].Shape.Count < 2)
                    continue;
                g.Ends++;
                RunExitKind first = g.Exits[r].Count > 0 ? g.Exits[r][0].Kind : RunExitKind.None;
                bool toRun = false;
                foreach (RunExit e in g.Exits[r])
                    toRun |= e.Kind == RunExitKind.Run;
                if (first == RunExitKind.LiftBase)
                    g.ToLift++;
                else if (toRun)
                    g.ToRun++;
                else if (first == RunExitKind.LiftRunOut)
                    g.RunOut++;
                else
                    g.Nowhere++;
            }
            return g;
        }

        /// <summary>The share of run ends with any exit (a lift base, a run-out or another run).</summary>
        public static float ReachShare(RunGraph g) => g == null || g.Ends == 0 ? 0f : (g.ToLift + g.ToRun + g.RunOut) / (float)g.Ends;

        /// <summary>The share of run ends that lead back to a lift (directly, by a run-out or through runs).</summary>
        public static float LiftShare(RunGraph g)
        {
            if (g == null || g.Ends == 0)
                return 0f;
            int n = 0;
            for (int r = 0; r < g.ReachesLift.Length; r++)
                if (g.ReachesLift[r] && g.Exits[r] != null)
                    n++;
            return n / (float)g.Ends;
        }

        /// <summary>Picks among candidate runs (a lift top's runs, or the runs a run's end joins): a route to a lift the ability fits, else
        /// the easiest route to a lift, else S1a's PickRun (fits, else the easiest). Uniform by hash inside a class. -1 when none.</summary>
        public static int PickRoute(byte tier, IReadOnlyList<sbyte> bands, IReadOnlyList<bool> reachesLift, uint hash)
        {
            int n = bands?.Count ?? 0;
            if (n == 0)
                return -1;
            int fitsReach = 0, reach = 0;
            for (int i = 0; i < n; i++)
            {
                bool rl = reachesLift == null || (i < reachesLift.Count && reachesLift[i]);
                if (!rl)
                    continue;
                reach++;
                if (SkiCarrierRules.BandFits(tier, bands[i]))
                    fitsReach++;
            }
            if (fitsReach > 0)
            {
                int k = (int)(math.hash(new uint2(hash, (uint)n * 7919u)) % (uint)fitsReach);
                for (int i = 0; i < n; i++)
                    if (Reach(reachesLift, i) && SkiCarrierRules.BandFits(tier, bands[i]) && k-- == 0)
                        return i;
            }
            if (reach > 0)
            {
                int easiest = -1;
                for (int i = 0; i < n; i++)
                    if (Reach(reachesLift, i) && (easiest < 0 || BandOrder(bands[i]) < BandOrder(bands[easiest])))
                        easiest = i;
                return easiest;
            }
            return SkiCarrierRules.PickRun(tier, bands, hash);
        }

        private static bool Reach(IReadOnlyList<bool> reachesLift, int i) => reachesLift == null || (i < reachesLift.Count && reachesLift[i]);

        private static int BandOrder(sbyte band) => band < 0 ? 2 : band;

        /// <summary>The Run exits of a run's end, as candidates for PickRoute: their indices in Exits[run], bands and closure flags.</summary>
        public static void RunExitsOf(RunGraph g, IReadOnlyList<GraphRun> runs, int run, List<int> exitIndex, List<sbyte> bands, List<bool> reach)
        {
            exitIndex.Clear();
            bands.Clear();
            reach.Clear();
            if (g?.Exits == null || run < 0 || run >= g.Exits.Length)
                return;
            List<RunExit> ex = g.Exits[run];
            for (int i = 0; i < ex.Count; i++)
            {
                if (ex[i].Kind != RunExitKind.Run)
                    continue;
                exitIndex.Add(i);
                bands.Add(runs[ex[i].Target].Band);
                reach.Add(g.ReachesLift[ex[i].Target]);
            }
        }

        // ---------------------------------------------------------------- traffic (T3's hook)

        /// <summary>Comfortable skiers at once on a segment of this plan area (m2): skiers per hectare by band x the kind factor.</summary>
        public static float SegmentCapacity(sbyte band, RunFeatures features, float areaM2)
        {
            if (!(areaM2 > 0f))
                return 0f;
            var state = band < 0 ? SkiResortScore.BandState.Unrateable : SkiResortScore.BandState.Rated;
            double perHa = SkiResortScore.SkiersPerHa(state, (byte)math.max(0, (int)band));
            if (perHa <= 0.0)
                perHa = SkiResortScore.SkiersPerHaUnrateable;   // a flat stretch still holds skiers on their way down
            return (float)(areaM2 / 10000.0 * perHa * SkiResortScore.SkiersFactorOf(features));
        }

        /// <summary>The load T3 reads: mean skiers on the segment over the window / its capacity (0 with no capacity).</summary>
        public static float Load(double skierFrames, double frames, float capacity) =>
            frames <= 0.0 || !(capacity > 0f) ? 0f : (float)(skierFrames / frames / capacity);

        /// <summary>The trail segment (TrailSnowRules' 10 m segments: count n over the trail's length) of spine arc s. The spine may run
        /// the other way (a trail drawn uphill, a two-way cat track) and may be a little shorter than the trail (the packed resample).</summary>
        public static int TrailSegmentOf(float s, float spineLengthM, bool reversed, float trailLengthM, int segments)
        {
            if (segments <= 0 || !(spineLengthM > 0f))
                return 0;
            float u = math.saturate(s / spineLengthM);
            if (reversed)
                u = 1f - u;
            return math.clamp((int)(u * segments), 0, segments - 1);
        }
    }
}
