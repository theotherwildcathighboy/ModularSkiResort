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
//     all, the ability rule of S1a (fits, else the easiest). S2 (SkiAbilityRules): inside the first class the pick is weighted (ceiling x
//     crowd x novelty, SkiAbilityRules.RouteWeight) instead of uniform; the classes and the fallbacks stay, so a weight never refuses a
//     route. With no weights (null) every pick is the uniform pick of S1b / T317, bit for bit.
//   * Top transfer (T317, DECISIONS 740 A / 741): a lift whose base station lies within TransferM (150 m) of another lift's top station and at
//     most TransferClimbM (5 m) above it is a link (BuildLifts): a skier at that top may glide or skate on its carrier to the lift's line.
//     A top leads to a run, only to another lift, or nowhere (LiftTopEnd, the hub's LIFT_TOP_END). PickTop weighs a top's runs and
//     transfers (a transfer's band = the easiest route home from the target's top); Reachable follows lift tops, transfers, Run exits and
//     the lifts at run ends. No paths: skiing never requires player-built paths.
//   * Base areas (r62): RunGraph.NearBases lists every lift base within BottomReachM of a run's end (the LiftBase exit's lift first);
//     SkiLiftSpreadRules lets a skier lead out to any of them. Reachable follows them only when asked (nearBases, the feed log).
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
        /// <summary>T317: the lift has no top station (a half-built line): no top transfer from it.</summary>
        public bool NoTop;
    }

    /// <summary>T317: where a lift's top leads (the hub's LIFT_TOP_END, LiftRiderCount.topEnd). Unknown = no top, no graph or skiers off;
    /// Run = an open run starts there; Lift = no run, but another lift's base is in transfer reach; Nowhere = neither.</summary>
    public enum LiftTopEnd : byte { Unknown = 0, Run = 1, Lift = 2, Nowhere = 3 }

    /// <summary>T317: a top transfer, from a lift's top to another lift's base (its line).</summary>
    public struct LiftLink
    {
        public int Target;         // the lift index
        public float DistanceM;    // plan distance top -> base (m)
    }

    /// <summary>T317: the lift side of the graph: the top transfers, the runs each top offers, where each top leads and its easiest route
    /// home.</summary>
    public sealed class LiftGraph
    {
        public List<LiftLink>[] Links;   // per lift, nearest first
        public List<int>[] TopRuns;      // per lift: the graph run indices its top offers (the caller's top candidates)
        public LiftTopEnd[] TopEnd;
        /// <summary>The easiest band of a route home from this top (a run that leads back to a lift, here or after transfers); valid
        /// when HasHome.</summary>
        public sbyte[] HomeBand;
        public bool[] HasHome;
        /// <summary>Counts over the lifts with a top: a run there, only another lift's line, nowhere; and the links.</summary>
        public int Tops, TopRun, TopLift, TopNowhere, LinkCount;

        public LiftTopEnd EndOf(int lift) => TopEnd == null || lift < 0 || lift >= TopEnd.Length ? LiftTopEnd.Unknown : TopEnd[lift];
    }

    /// <summary>T317: what a skier at a lift top does: a run (Index into the runs), a transfer (Index into the transfers) or nothing.</summary>
    public enum TopPickKind : byte { None = 0, Run = 1, Transfer = 2 }

    public struct TopPick
    {
        public TopPickKind Kind;
        public int Index;

        public static TopPick None => new TopPick { Kind = TopPickKind.None, Index = -1 };
        public static TopPick RunAt(int i) => i < 0 ? None : new TopPick { Kind = TopPickKind.Run, Index = i };
        public static TopPick TransferAt(int i) => new TopPick { Kind = TopPickKind.Transfer, Index = i };
    }

    /// <summary>The graph of one build: exits per run, the closure and the counts.</summary>
    public sealed class RunGraph
    {
        public List<RunExit>[] Exits;
        public bool[] ReachesLift;
        /// <summary>r14: the run indices in end-height order (lowest end first): the closure order WithOpen walks.</summary>
        public int[] Order;
        /// <summary>r62: per run, every lift whose base station lies within BottomReachM of the end, nearest first (then by index). The
        /// first is the LiftBase exit; the others are the lifts of a shared base area that a skier may also lead out to
        /// (SkiLiftSpreadRules). Geometry only (WithOpen shares it); empty for a run with no base in reach.</summary>
        public List<int>[] NearBases;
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
        /// <summary>T317 top transfer: another lift's base station within this of a lift's top station (plan, m) is a link: a skier at the
        /// top glides to that lift's line. The same reach as a run's end to a base (BottomReachM).</summary>
        public const float TransferM = BottomReachM;
        /// <summary>...and that base at most this much higher than the top (a short skate up, never a climb: RunOutClimbM's rule).</summary>
        public const float TransferClimbM = RunOutClimbM;
        /// <summary>Two stations closer than this (plan, m) are one spot: a lift whose base is the other's base is no transfer target.</summary>
        public const float SameSpotM = 1f;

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

        /// <summary>The graph over the runs and the lifts (see the file header). Deterministic: exits in run order, lifts nearest first.
        /// = WithOpen(BuildGeometry(runs, lifts), runs).</summary>
        public static RunGraph Build(IReadOnlyList<GraphRun> runs, IReadOnlyList<GraphLift> lifts) => WithOpen(BuildGeometry(runs, lifts), runs);

        /// <summary>r14 (perf): the geometry half of Build, the expensive part (every run end against every run: DistanceToSpine). Every Run
        /// exit is kept whatever the target's open flag; Order = the run indices in end-height order (the closure order). Rebuild it only
        /// when a spine, a lift's place or the terrain changed. A closure, an opening or a band change needs only WithOpen.</summary>
        public static RunGraph BuildGeometry(IReadOnlyList<GraphRun> runs, IReadOnlyList<GraphLift> lifts)
        {
            int n = runs?.Count ?? 0;
            Prepare(runs ?? new List<GraphRun>());
            var g = new RunGraph { Exits = new List<RunExit>[n], ReachesLift = new bool[n], NearBases = new List<int>[n] };
            int nl = lifts?.Count ?? 0;
            for (int r = 0; r < n; r++)
            {
                var exits = new List<RunExit>();
                g.Exits[r] = exits;
                var near = new List<int>();
                g.NearBases[r] = near;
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
                    if (d <= BottomReachM)
                        near.Add(l);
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
                if (near.Count > 1)
                {
                    near.Sort((x, y) =>
                    {
                        float dx = math.distance(lifts[x].Base, end), dy = math.distance(lifts[y].Base, end);
                        return dx != dy ? dx.CompareTo(dy) : x.CompareTo(y);
                    });
                    if (near[0] != best)
                    {
                        near.Remove(best);   // an exact tie: the LiftBase exit's lift stays first
                        near.Insert(0, best);
                    }
                }
                if (best >= 0)
                    exits.Add(new RunExit { Kind = RunExitKind.LiftBase, Target = best, DistanceM = bestD });
                else if (runOut >= 0)
                    exits.Add(new RunExit { Kind = RunExitKind.LiftRunOut, Target = runOut, DistanceM = runOutD });
                // the runs this end joins (open or not: WithOpen drops the closed targets)
                for (int k = 0; k < n; k++)
                {
                    GraphRun b = runs[k];
                    if (k == r || b?.Shape == null || b.Shape.Count < 2 || b.Arc == null || b.Group == a.Group)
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
            // the closure order: every Run exit ends lower, so its target is decided first
            var order = new int[n];
            for (int i = 0; i < n; i++)
                order[i] = i;
            System.Array.Sort(order, (x, y) =>
            {
                float hx = runs[x]?.EndY ?? 0f, hy = runs[y]?.EndY ?? 0f;
                return hx != hy ? hx.CompareTo(hy) : x.CompareTo(y);
            });
            g.Order = order;
            return g;
        }

        /// <summary>r14 (perf): the open half of Build, the cheap part (no distance test): a new graph with the Run exits onto a closed run
        /// dropped (a closed run takes no skiers), the closure (ReachesLift, in the geometry's end-height order) and the counts. A closed run
        /// keeps its own exits (its skiers still finish it). O(exits); <paramref name="geometry"/> stays unchanged.</summary>
        public static RunGraph WithOpen(RunGraph geometry, IReadOnlyList<GraphRun> runs)
        {
            int n = geometry?.Exits?.Length ?? 0;
            var g = new RunGraph { Exits = new List<RunExit>[n], ReachesLift = new bool[n], Order = geometry?.Order, NearBases = geometry?.NearBases };
            for (int r = 0; r < n; r++)
            {
                List<RunExit> all = geometry.Exits[r];
                var exits = new List<RunExit>(all.Count);
                foreach (RunExit e in all)
                    if (e.Kind != RunExitKind.Run || (runs != null && e.Target < runs.Count && runs[e.Target] != null && runs[e.Target].Open))
                        exits.Add(e);
                g.Exits[r] = exits;
            }
            if (g.Order != null)
                foreach (int r in g.Order)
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
                if (runs == null || r >= runs.Count || runs[r]?.Shape == null || runs[r].Shape.Count < 2)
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

        /// <summary>r14 (perf): what changed between two lift lists, as the "Skiers [rebuild]" reason, or null when they are the same lifts
        /// (base and top entities, the tram flag) with every station within <paramref name="sameM"/> of its old place (plan and height).
        /// A lift revision that passes this test (a watchdog's loop cache rebuild) rebuilds no graph geometry.</summary>
        public static string LiftsDiffer<T>(IReadOnlyList<GraphLift> a, IReadOnlyList<T> aBase, IReadOnlyList<T> aTop, IReadOnlyList<bool> aShuttle,
                                            IReadOnlyList<GraphLift> b, IReadOnlyList<T> bBase, IReadOnlyList<T> bTop, IReadOnlyList<bool> bShuttle,
                                            float sameM) where T : System.IEquatable<T>
        {
            int n = a?.Count ?? 0, m = b?.Count ?? 0;
            if (n != m)
                return $"{n} -> {m} lifts";
            for (int i = 0; i < n; i++)
            {
                if (!aBase[i].Equals(bBase[i]) || !aTop[i].Equals(bTop[i]))
                    return $"lift {i}: another station";
                if (aShuttle[i] != bShuttle[i] || a[i].NoTop != b[i].NoTop)
                    return $"lift {i}: another kind";
                if (math.distance(a[i].Base, b[i].Base) >= sameM || math.abs(a[i].BaseY - b[i].BaseY) >= sameM ||
                    math.distance(a[i].Top, b[i].Top) >= sameM || math.abs(a[i].TopY - b[i].TopY) >= sameM)
                    return $"lift {i}: a station moved";
            }
            return null;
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
        /// the easiest route to a lift, else S1a's PickRun (fits, else the easiest). Uniform by hash inside a class; with
        /// <paramref name="weights"/> (S2: SkiAbilityRules.RouteWeight per candidate) the first class picks by weight. -1 when none.</summary>
        public static int PickRoute(byte tier, IReadOnlyList<sbyte> bands, IReadOnlyList<bool> reachesLift, uint hash,
                                    IReadOnlyList<float> weights = null)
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
            if (fitsReach > 0 && weights != null)
            {
                int w = SkiAbilityRules.WeightedPick(weights, i => Reach(reachesLift, i) && SkiCarrierRules.BandFits(tier, bands[i]), n, hash);
                if (w >= 0)
                    return w;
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

        // ---------------------------------------------------------------- the top transfer (T317)

        /// <summary>The lift side of the graph: per lift with a top, the links to the lifts whose base station lies within TransferM of
        /// its top and at most TransferClimbM above it (nearest first, then by index; never itself or a lift loading at its own base),
        /// where the top leads (a run, only another lift, nowhere) and the easiest band of a route home from it (its top runs that lead
        /// back to a lift, or through a transfer the target's own, to a fixpoint). <paramref name="topRuns"/>: per lift, the graph run
        /// indices its top offers (open runs only; null = none).</summary>
        public static LiftGraph BuildLifts(IReadOnlyList<GraphLift> lifts, IReadOnlyList<List<int>> topRuns, RunGraph g, IReadOnlyList<GraphRun> runs)
        {
            int n = lifts?.Count ?? 0;
            var lg = new LiftGraph
            {
                Links = new List<LiftLink>[n], TopRuns = new List<int>[n], TopEnd = new LiftTopEnd[n], HomeBand = new sbyte[n], HasHome = new bool[n],
            };
            for (int a = 0; a < n; a++)
            {
                var links = new List<LiftLink>();
                lg.Links[a] = links;
                lg.TopRuns[a] = topRuns != null && a < topRuns.Count && topRuns[a] != null ? new List<int>(topRuns[a]) : new List<int>();
                GraphLift la = lifts[a];
                if (la.NoTop)
                    continue;
                for (int b = 0; b < n; b++)
                {
                    GraphLift lb = lifts[b];
                    if (b == a || math.distance(lb.Base, la.Base) < SameSpotM)
                        continue;
                    float d = math.distance(la.Top, lb.Base);
                    if (d <= TransferM && lb.BaseY <= la.TopY + TransferClimbM)
                        links.Add(new LiftLink { Target = b, DistanceM = d });
                }
                links.Sort((x, y) => x.DistanceM != y.DistanceM ? x.DistanceM.CompareTo(y.DistanceM) : x.Target.CompareTo(y.Target));
                lg.LinkCount += links.Count;
            }
            // the easiest route home from each top: its own runs home, then relaxed over the links (values only fall: n passes at most)
            var order = new int[n];
            for (int l = 0; l < n; l++)
            {
                order[l] = int.MaxValue;
                if (lifts[l].NoTop)
                    continue;
                foreach (int r in lg.TopRuns[l])
                    if (g?.ReachesLift != null && r >= 0 && r < g.ReachesLift.Length && g.ReachesLift[r] && runs != null && r < runs.Count &&
                        BandOrder(runs[r].Band) < order[l])
                    {
                        order[l] = BandOrder(runs[r].Band);
                        lg.HomeBand[l] = runs[r].Band;
                    }
            }
            for (int pass = 0; pass < n; pass++)
            {
                bool changed = false;
                for (int l = 0; l < n; l++)
                    foreach (LiftLink k in lg.Links[l])
                        if (order[k.Target] < order[l])
                        {
                            order[l] = order[k.Target];
                            lg.HomeBand[l] = lg.HomeBand[k.Target];
                            changed = true;
                        }
                if (!changed)
                    break;
            }
            for (int l = 0; l < n; l++)
            {
                lg.HasHome[l] = order[l] != int.MaxValue;
                if (lifts[l].NoTop)
                {
                    lg.TopEnd[l] = LiftTopEnd.Unknown;
                    continue;
                }
                lg.Tops++;
                if (lg.TopRuns[l].Count > 0)
                {
                    lg.TopEnd[l] = LiftTopEnd.Run;
                    lg.TopRun++;
                }
                else if (lg.Links[l].Count > 0)
                {
                    lg.TopEnd[l] = LiftTopEnd.Lift;
                    lg.TopLift++;
                }
                else
                {
                    lg.TopEnd[l] = LiftTopEnd.Nowhere;
                    lg.TopNowhere++;
                }
            }
            return lg;
        }

        /// <summary>The runs skiers can reach from the fed lifts (<paramref name="seedLifts"/>; null = every lift): a fed lift's top runs and
        /// its top transfers (the target lift is fed), a reachable run's Run exits, and the lift at a reachable run's end (base or run-out)
        /// is fed. <paramref name="fedLifts"/>: the lifts reached. r62: <paramref name="nearBases"/> also feeds every lift of a reachable
        /// run's NearBases (the base area a skier may lead out to; SkiLiftSpreadRules.Feed). Default off: the S1b / T317 closure.</summary>
        public static bool[] Reachable(RunGraph g, LiftGraph lg, IReadOnlyList<bool> seedLifts, out bool[] fedLifts, bool nearBases = false)
        {
            int nr = g?.Exits?.Length ?? 0, nl = lg?.Links?.Length ?? 0;
            var reach = new bool[nr];
            fedLifts = new bool[nl];
            var stack = new Stack<int>();   // >= 0: a lift; < 0: run ~index
            for (int l = 0; l < nl; l++)
                if (seedLifts == null || (l < seedLifts.Count && seedLifts[l]))
                {
                    fedLifts[l] = true;
                    stack.Push(l);
                }
            while (stack.Count > 0)
            {
                int x = stack.Pop();
                if (x >= 0)
                {
                    foreach (int r in lg.TopRuns[x])
                        if (r >= 0 && r < nr && !reach[r])
                        {
                            reach[r] = true;
                            stack.Push(~r);
                        }
                    foreach (LiftLink k in lg.Links[x])
                        if (!fedLifts[k.Target])
                        {
                            fedLifts[k.Target] = true;
                            stack.Push(k.Target);
                        }
                    continue;
                }
                foreach (RunExit e in g.Exits[~x])
                {
                    if (e.Kind == RunExitKind.Run)
                    {
                        if (e.Target >= 0 && e.Target < nr && !reach[e.Target])
                        {
                            reach[e.Target] = true;
                            stack.Push(~e.Target);
                        }
                    }
                    else if ((e.Kind == RunExitKind.LiftBase || e.Kind == RunExitKind.LiftRunOut) && e.Target >= 0 && e.Target < nl && !fedLifts[e.Target])
                    {
                        fedLifts[e.Target] = true;
                        stack.Push(e.Target);
                    }
                }
                if (nearBases && g.NearBases != null && ~x < g.NearBases.Length && g.NearBases[~x] != null)
                    foreach (int l in g.NearBases[~x])
                        if (l >= 0 && l < nl && !fedLifts[l])
                        {
                            fedLifts[l] = true;
                            stack.Push(l);
                        }
            }
            return reach;
        }

        /// <summary>The choice at a lift top between its runs and its transfers (S1b's PickRoute with the transfers as more routes; with
        /// no transfer it IS PickRoute). A transfer leads to a lift by itself; its band is the easiest band of a route home from the
        /// target's top (<paramref name="xferHome"/> false: none). <paramref name="xferBusy"/>: the target's line is long (a wait over its
        /// ride). Transfers come nearest first.
        ///   1. Uniform by hash over the routes home the tier fits: runs home, and transfers to a line that is not long whose target
        ///      offers a route home the tier fits.
        ///   2. Else the nearest transfer whose target offers a fitting route home, its line long or not (a beginner at a top with only a
        ///      black takes the lift above to its green).
        ///   3. Else the easiest route home: runs home, then transfers (a transfer only when strictly easier).
        ///   4. Else (no route home here or after a transfer) the nearest transfer: it reaches a lift, a dead-end run does not.
        ///   5. Else S1a's PickRun over the runs; nothing at all: None.
        /// S2: with <paramref name="runWeights"/> / <paramref name="xferWeights"/> (SkiAbilityRules.RouteWeight / TransferWeight) step 1
        /// picks by weight; null = uniform (T317 exactly).</summary>
        public static TopPick PickTop(byte tier, IReadOnlyList<sbyte> runBands, IReadOnlyList<bool> runReach, IReadOnlyList<sbyte> xferBands,
                                      IReadOnlyList<bool> xferHome, IReadOnlyList<bool> xferBusy, uint hash,
                                      IReadOnlyList<float> runWeights = null, IReadOnlyList<float> xferWeights = null)
        {
            int nr = runBands?.Count ?? 0, nx = xferBands?.Count ?? 0;
            if (nx == 0)
                return TopPick.RunAt(PickRoute(tier, runBands, runReach, hash, runWeights));
            bool Home(int i) => xferHome != null && i < xferHome.Count && xferHome[i];
            bool Busy(int i) => xferBusy != null && i < xferBusy.Count && xferBusy[i];
            int fits = 0;
            for (int i = 0; i < nr; i++)
                if (Reach(runReach, i) && SkiCarrierRules.BandFits(tier, runBands[i]))
                    fits++;
            for (int i = 0; i < nx; i++)
                if (Home(i) && !Busy(i) && SkiCarrierRules.BandFits(tier, xferBands[i]))
                    fits++;
            if (fits > 0 && (runWeights != null || xferWeights != null))
            {
                // one weighted draw over runs then transfers (the same eligibility as the uniform draw below)
                bool RunOk(int i) => Reach(runReach, i) && SkiCarrierRules.BandFits(tier, runBands[i]);
                bool XferOk(int i) => Home(i) && !Busy(i) && SkiCarrierRules.BandFits(tier, xferBands[i]);
                var all = new float[nr + nx];
                for (int i = 0; i < nr; i++)
                    all[i] = runWeights == null || i >= runWeights.Count ? 1f : runWeights[i];
                for (int i = 0; i < nx; i++)
                    all[nr + i] = xferWeights == null || i >= xferWeights.Count ? 1f : xferWeights[i];
                int w = SkiAbilityRules.WeightedPick(all, j => j < nr ? RunOk(j) : XferOk(j - nr), nr + nx, hash);
                if (w >= 0)
                    return w < nr ? TopPick.RunAt(w) : TopPick.TransferAt(w - nr);
            }
            if (fits > 0)
            {
                int k = (int)(math.hash(new uint2(hash, (uint)(nr + nx) * 7919u)) % (uint)fits);
                for (int i = 0; i < nr; i++)
                    if (Reach(runReach, i) && SkiCarrierRules.BandFits(tier, runBands[i]) && k-- == 0)
                        return TopPick.RunAt(i);
                for (int i = 0; i < nx; i++)
                    if (Home(i) && !Busy(i) && SkiCarrierRules.BandFits(tier, xferBands[i]) && k-- == 0)
                        return TopPick.TransferAt(i);
            }
            for (int i = 0; i < nx; i++)
                if (Home(i) && SkiCarrierRules.BandFits(tier, xferBands[i]))
                    return TopPick.TransferAt(i);
            int bestRun = -1, bestX = -1;
            for (int i = 0; i < nr; i++)
                if (Reach(runReach, i) && (bestRun < 0 || BandOrder(runBands[i]) < BandOrder(runBands[bestRun])))
                    bestRun = i;
            for (int i = 0; i < nx; i++)
                if (Home(i) && (bestX < 0 || BandOrder(xferBands[i]) < BandOrder(xferBands[bestX])))
                    bestX = i;
            if (bestRun >= 0 && (bestX < 0 || BandOrder(runBands[bestRun]) <= BandOrder(xferBands[bestX])))
                return TopPick.RunAt(bestRun);
            if (bestX >= 0)
                return TopPick.TransferAt(bestX);
            return TopPick.TransferAt(0);   // step 4: nx > 0, and no route home from here or after a transfer
        }

        /// <summary>The time budget of a transfer (the 722 / 726 rule, as at a run's end): only when the time left before the claim deadline
        /// covers the lap through the other lift (its line, its ride, a run from its top) plus HomeMarginFrames.</summary>
        public static bool TransferInTime(uint now, uint deadline, bool hasDeadline, uint lapFramesViaTarget) =>
            SkiCarrierRules.AtBottom(now, deadline, hasDeadline, lapFramesViaTarget, true) == BottomChoice.AnotherLap;

        /// <summary>A long line at the target: the wait for the last skier in it is longer than the ride (LiftRiderRules' Long grade).</summary>
        public static bool LineBusy(float waitS, float rideS) => rideS > 0f && waitS > rideS;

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
