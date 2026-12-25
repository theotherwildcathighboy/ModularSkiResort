// The run graph: where a skier can go when its run ends. Pure rules, host-tested (tests/LiftBatch RG-*, tests/MigrationBatch MB-G on the
// Corwen and torture layouts). SkiCarrierSystem.Graph.cs feeds it the live spines (trails, bowl fall lines, 1.0.x run areas) and the lifts.
//   * A run end has exits, nearest first in each kind:
//       LiftBase    a lift's base station within BottomReachM (150 m) of the end: the lead-out to its line (SkiCarrierRules.BottomReachM).
//       Run         another run whose spine passes within its half width + JoinMarginM of the end (BowlJoinMarginM for a bowl line), with
//                   ChainMinM or more left below the entry point and its own end at least ChainDropM lower than this end. The trails'
//                   junctions (Chain, Merge) are the exact case; painted 1.0.x runs that overlap are the loose one. The height rule keeps the
//                   graph acyclic: every hop ends lower.
//       LiftRunOut  no base within BottomReachM, but one within RunOutM that sits at most RunOutClimbM above the end: a longer lead-out
//                   (a run-out to the lift).
//   * Split exits (a branch): a run whose START lies in this run's corridor (TrailRules.CorridorsTouch), ChainMinM from both its ends: the
//     fork (LeaveM, nearest first), the entry (EntryM). ReachesLift: a lift directly, by a run-out, or through Run / Split exits (a fixpoint).
//   * The end of a run whose ReachesLift is false leads nowhere (RunEnd.Nowhere): its skiers go home there (released at the nearest walk lane
//     by the release ladder). The hub names it on the run (RunLive.runEnd) and the log line "Skiers [graph]" lists such runs.
//   * Picks (soft rules, plausibility over strict rules): a skier takes a route that leads back to a lift before one that
//     does not; among those, a run its ability fits (SkiCarrierRules.BandFits); with no fitting route to a lift it takes the easiest route to a
//     lift (a resort with no intermediate way down still runs: an intermediate skis the black that leads home); with no route to a lift at
//     all, the ability rule of SkiCarrierRules.PickRun (fits, else the easiest). With weights (SkiAbilityRules): inside the first class the
//     pick is weighted (ceiling x crowd x novelty, SkiAbilityRules.RouteWeight) instead of uniform; the classes and the fallbacks stay, so
//     a weight never refuses a route. With no weights (null) every pick is the uniform pick, bit for bit.
//   * Top transfer: a lift whose base station lies within TransferM (150 m) of another lift's top station and at
//     most TransferClimbM (5 m) above it is a link (BuildLifts): a skier at that top may glide or skate on its carrier to the lift's line.
//     A top leads to a run, only to another lift, or nowhere (LiftTopEnd, the hub's LIFT_TOP_END). PickTop weighs a top's runs and
//     transfers (a transfer's band = the easiest route home from the target's top); Reachable follows lift tops, transfers, Run / Split exits and
//     the lifts at run ends. No paths: skiing never requires player-built paths.
//   * Base areas: RunGraph.NearBases lists every lift base within BottomReachM of a run's end (the LiftBase exit's lift first);
//     SkiLiftSpreadRules lets a skier lead out to any of them. Reachable follows them only when asked (nearBases, the feed log).
//   * Traffic: a segment's load = the skiers on it on average over the window / its comfortable carrying capacity (skiers per
//     hectare by band x the kind factor, SkiResortScore.SkiersPerHa / SkiersFactorOf). TrailSnowSystem.SetTraffic takes it per 10 m segment.
// Pure file: System + Unity.Mathematics only (net48 mod and the net8 hosts).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public enum RunExitKind : byte { None = 0, LiftBase = 1, Run = 2, LiftRunOut = 3, Split = 4 }

    /// <summary>The hub's RUN_END (RunLive.runEnd): where a run's end leads. Unknown = no spine (not skied, or skiers off).</summary>
    public enum RunEnd : byte { Unknown = 0, Lift = 1, Nowhere = 2 }

    /// <summary>One way off a run's end.</summary>
    public struct RunExit
    {
        public RunExitKind Kind;
        /// <summary>The lift index (LiftBase, LiftRunOut) or the run index (Run, Split) in the caller's lists.</summary>
        public int Target;
        /// <summary>Run and Split exits: the arc (m) on the target's spine where the skier joins it.</summary>
        public float EntryM;
        /// <summary>Plan distance from the end (a Split: from this run's spine to the branch's start) to the target (m).</summary>
        public float DistanceM;
        /// <summary>Split exits: the arc (m) on this run's spine where the skier leaves it (the fork).</summary>
        public float LeaveM;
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
        /// <summary>The lift has no top station (a half-built line): no top transfer from it.</summary>
        public bool NoTop;
    }

    /// <summary>Where a lift's top leads (the hub's LIFT_TOP_END, LiftRiderCount.topEnd). Unknown = no top, no graph or skiers off;
    /// Run = an open run starts there; Lift = no run, but another lift's base is in transfer reach; Nowhere = neither.</summary>
    public enum LiftTopEnd : byte { Unknown = 0, Run = 1, Lift = 2, Nowhere = 3 }

    /// <summary>A top transfer, from a lift's top to another lift's base (its line).</summary>
    public struct LiftLink
    {
        public int Target;         // the lift index
        public float DistanceM;    // plan distance top -> base (m)
    }

    /// <summary>The lift side of the graph: the top transfers, the runs each top offers, where each top leads and its easiest route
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

    /// <summary>What a skier at a lift top does: a run (Index into the runs), a transfer (Index into the transfers) or nothing.</summary>
    public enum TopPickKind : byte { None = 0, Run = 1, Transfer = 2 }

    /// <summary>The runs a lift top reaches: all of them, the open ones, the ones closed only by a timed morning control, and the open ones
    /// without lights (DaylightRules.TopUnlit).</summary>
    public struct TopTally
    {
        public int Runs, Open, Timed, Unlit;
        public uint OpensAt, LitOpensAt;   // the first end of a timed control, and of one on a lit trail; 0 = none, or not known
    }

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
        /// <summary>The run indices in end-height order (lowest end first): the closure order WithOpen walks.</summary>
        public int[] Order;
        /// <summary>Per run, every lift whose base station lies within BottomReachM of the end, nearest first (then by index). The
        /// first is the LiftBase exit; the others are the lifts of a shared base area that a skier may also lead out to
        /// (SkiLiftSpreadRules). Geometry only (WithOpen shares it); empty for a run with no base in reach.</summary>
        public List<int>[] NearBases;
        /// <summary>Counts over the runs (one end each): to a lift base, onto another run, by a run-out, nowhere.</summary>
        public int Ends, ToLift, ToRun, RunOut, Nowhere;
        /// <summary>The Split exits (branches onto an open run) over all runs.</summary>
        public int Splits;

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

    /// <summary>TrailRules.DistanceToSpine answers and TrailRules.Arc kept from one geometry build to the next, by shape (the object: a caller hands
    /// a new TrailShape for a changed spine and never changes one it handed) and point (its exact bits). A build asks
    /// the memo first and keeps what it asked; the rest is dropped. An edit of one run then scans only its own spine and the spines its ends
    /// reach, and the graph is the one a build without the memo makes. A scan skips the chunks of ChunkSegments segments whose bounds lie
    /// farther than a first guess (Scan): the same answer as DistanceToSpine bit for bit, at a fraction of the segment reads.</summary>
    public sealed class SpineDistanceMemo
    {
        private struct Answer
        {
            public float D, At, W;
        }

        /// <summary>Segments per chunk of a scan.</summary>
        public const int ChunkSegments = 8;
        /// <summary>A chunk is skipped only when its bounds lie this much farther than the guess: above any float rounding of the distances
        /// at map coordinates (an ulp at 8 km is 1 mm).</summary>
        public const float SkipSlackM = 0.05f;

        private Dictionary<TrailShape, Dictionary<ulong, Answer>> m_Last = new Dictionary<TrailShape, Dictionary<ulong, Answer>>();
        private Dictionary<TrailShape, Dictionary<ulong, Answer>> m_Next = new Dictionary<TrailShape, Dictionary<ulong, Answer>>();
        private Dictionary<TrailShape, float[]> m_LastArc = new Dictionary<TrailShape, float[]>();
        private Dictionary<TrailShape, float[]> m_NextArc = new Dictionary<TrailShape, float[]>();
        private Dictionary<TrailShape, float4[]> m_LastChunks = new Dictionary<TrailShape, float4[]>();
        private Dictionary<TrailShape, float4[]> m_NextChunks = new Dictionary<TrailShape, float4[]>();

        /// <summary>The last build's spine scans (DistanceToSpine run) and answers reused.</summary>
        public int Scans { get; private set; }
        public int Reused { get; private set; }

        /// <summary>Segment distances the last build's scans computed (a full scan reads every segment of the spine).</summary>
        public int Segments { get; private set; }

        /// <summary>Forgets every answer (a new load).</summary>
        public void Clear()
        {
            m_Last.Clear();
            m_Next.Clear();
            m_LastArc.Clear();
            m_NextArc.Clear();
            m_LastChunks.Clear();
            m_NextChunks.Clear();
            Scans = Reused = Segments = 0;
        }

        internal void Begin()
        {
            m_Next.Clear();
            m_NextArc.Clear();
            m_NextChunks.Clear();
            Scans = Reused = Segments = 0;
        }

        internal void End()
        {
            Dictionary<TrailShape, Dictionary<ulong, Answer>> t = m_Last;
            m_Last = m_Next;
            m_Next = t;
            m_Next.Clear();
            Dictionary<TrailShape, float[]> ta = m_LastArc;
            m_LastArc = m_NextArc;
            m_NextArc = ta;
            m_NextArc.Clear();
            Dictionary<TrailShape, float4[]> tc = m_LastChunks;
            m_LastChunks = m_NextChunks;
            m_NextChunks = tc;
            m_NextChunks.Clear();
        }

        /// <summary>The chunk bounds of a shape (min x, min z, max x, max z of the points of each ChunkSegments segments), kept like the arc.</summary>
        private float4[] ChunksOf(TrailShape s)
        {
            if (m_NextChunks.TryGetValue(s, out float4[] c))
                return c;
            if (!m_LastChunks.TryGetValue(s, out c))
            {
                int n = s.Count, chunks = (n - 1 + ChunkSegments - 1) / ChunkSegments;
                c = new float4[chunks];
                for (int k = 0; k < chunks; k++)
                {
                    int first = 1 + k * ChunkSegments, last = math.min(n - 1, first + ChunkSegments - 1);
                    float2 lo = s.Pos[first - 1], hi = lo;
                    for (int i = first; i <= last; i++)
                    {
                        lo = math.min(lo, s.Pos[i]);
                        hi = math.max(hi, s.Pos[i]);
                    }
                    c[k] = new float4(lo, hi);
                }
            }
            m_NextChunks[s] = c;
            return c;
        }

        /// <summary>TrailRules.DistanceToSpine(s, p), the same three answers bit for bit. The chunk whose bounds lie nearest gives a guess;
        /// then DistanceToSpine's own loop runs in segment order over the chunks whose bounds lie within the guess (plus SkipSlackM), each
        /// starting from the arc before its first segment (TrailRules.Arc: the same sums in the same order as the loop's running length).
        /// A skipped chunk holds no segment as near as the guess, so it can neither hold the minimum nor tie it (a tie keeps the first
        /// segment).</summary>
        internal float Scan(TrailShape s, float2 p, out float atM, out float widthM)
        {
            int n = s.Count;
            if (n < 2 * ChunkSegments + 1)
            {
                Segments += n > 1 ? n - 1 : 0;
                return TrailRules.DistanceToSpine(s, p, out atM, out widthM);
            }
            float[] arc = ArcOf(this, s);
            float4[] c = ChunksOf(s);
            int guessChunk = 0;
            float guessLb = float.MaxValue;
            for (int k = 0; k < c.Length; k++)
            {
                float lb = BoundsDistance(c[k], p);
                if (lb < guessLb)
                {
                    guessLb = lb;
                    guessChunk = k;
                }
            }
            float guess = float.MaxValue;
            ChunkMin(s, arc, guessChunk, p, ref guess, out _, out _);
            float cut = guess + SkipSlackM;
            float best = float.MaxValue;
            atM = 0f;
            widthM = 0f;
            for (int k = 0; k < c.Length; k++)
            {
                if (BoundsDistance(c[k], p) > cut)
                    continue;
                if (ChunkMin(s, arc, k, p, ref best, out float at, out float w))
                {
                    atM = at;
                    widthM = w;
                }
            }
            return best;
        }

        /// <summary>DistanceToSpine's loop over one chunk's segments from <paramref name="best"/>; true when a segment of it set a new best
        /// (its arc and width out).</summary>
        private bool ChunkMin(TrailShape s, float[] arc, int chunk, float2 p, ref float best, out float atM, out float widthM)
        {
            int n = s.Count, first = 1 + chunk * ChunkSegments, last = math.min(n - 1, first + ChunkSegments - 1);
            atM = 0f;
            widthM = 0f;
            bool improved = false;
            for (int i = first; i <= last; i++)
            {
                float2 a = s.Pos[i - 1], b = s.Pos[i];
                float2 ab = b - a;
                float len2 = math.lengthsq(ab);
                float t = len2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
                float d = math.distance(p, a + ab * t);
                float seg = math.sqrt(len2);
                if (d < best)
                {
                    best = d;
                    atM = arc[i - 1] + seg * t;
                    widthM = math.lerp(s.Width[i - 1], s.Width[i], t);
                    improved = true;
                }
            }
            Segments += last - first + 1;
            return improved;
        }

        /// <summary>The plan distance from a point to a chunk's bounds (0 inside).</summary>
        private static float BoundsDistance(float4 b, float2 p)
        {
            float dx = math.max(0f, math.max(b.x - p.x, p.x - b.z));
            float dz = math.max(0f, math.max(b.y - p.y, p.y - b.w));
            return math.sqrt(dx * dx + dz * dz);
        }

        /// <summary>TrailRules.Arc through the memo (none: computed).</summary>
        internal static float[] ArcOf(SpineDistanceMemo memo, TrailShape s)
        {
            if (memo == null)
                return TrailRules.Arc(s.Pos);
            if (!memo.m_NextArc.TryGetValue(s, out float[] arc))
            {
                if (!memo.m_LastArc.TryGetValue(s, out arc))
                    arc = TrailRules.Arc(s.Pos);
                memo.m_NextArc[s] = arc;
            }
            return arc;
        }

        /// <summary>DistanceToSpine through the memo (none: a plain scan).</summary>
        internal static float Distance(SpineDistanceMemo memo, TrailShape s, float2 p, out float atM, out float widthM)
        {
            if (memo == null)
                return TrailRules.DistanceToSpine(s, p, out atM, out widthM);
            ulong key = (ulong)math.asuint(p.x) << 32 | math.asuint(p.y);
            if (!memo.m_Next.TryGetValue(s, out Dictionary<ulong, Answer> next))
            {
                next = new Dictionary<ulong, Answer>();
                memo.m_Next[s] = next;
            }
            if (!next.TryGetValue(key, out Answer a))
            {
                if (memo.m_Last.TryGetValue(s, out Dictionary<ulong, Answer> last) && last.TryGetValue(key, out a))
                    memo.Reused++;
                else
                {
                    a.D = memo.Scan(s, p, out a.At, out a.W);
                    memo.Scans++;
                }
                next[key] = a;
            }
            atM = a.At;
            widthM = a.W;
            return a.D;
        }
    }

    public static class SkiRunGraphRules
    {
        /// <summary>A lift base within this of a run's end takes its skiers straight into the line (SkiCarrierRules.BottomReachM).</summary>
        public const float BottomReachM = SkiCarrierRules.BottomReachM;
        /// <summary>A run-out: a base this far from the end at most (no base within BottomReachM)...</summary>
        public const float RunOutM = SkiCarrierRules.RunOutM;
        /// <summary>...and at most this much higher than the end (a skier skates a few meters up, never climbs).</summary>
        public const float RunOutClimbM = SkiCarrierRules.RunOutClimbM;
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
        /// <summary>Top transfer: another lift's base station within this of a lift's top station (plan, m) is a link: a skier at the
        /// top glides to that lift's line. The same reach as a run's end to a base (BottomReachM).</summary>
        public const float TransferM = BottomReachM;
        /// <summary>...and that base at most this much higher than the top (a short skate up, never a climb: RunOutClimbM's rule).</summary>
        public const float TransferClimbM = RunOutClimbM;
        /// <summary>Two stations closer than this (plan, m) are one spot: a lift whose base is the other's base is no transfer target.</summary>
        public const float SameSpotM = 1f;

        /// <summary>Fills Arc, LengthM and Box of each run (once per build; the arc from the memo when it knows the shape).</summary>
        public static void Prepare(IReadOnlyList<GraphRun> runs, SpineDistanceMemo memo = null)
        {
            for (int i = 0; i < runs.Count; i++)
            {
                GraphRun r = runs[i];
                if (r?.Shape == null || r.Shape.Count < 2)
                    continue;
                r.Arc = SpineDistanceMemo.ArcOf(memo, r.Shape);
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

        /// <summary>The geometry half of Build, the expensive part (every run end against every run: DistanceToSpine). Every Run
        /// exit is kept whatever the target's open flag; Order = the run indices in end-height order (the closure order). Rebuild it only
        /// when a spine, a lift's place or the terrain changed. A closure, an opening or a band change needs only WithOpen. With a
        /// <paramref name="memo"/> (SpineDistanceMemo) a spine scan whose shape and point the last build asked is not repeated: the same
        /// graph, and an edit scans only the pairs it touches.</summary>
        public static RunGraph BuildGeometry(IReadOnlyList<GraphRun> runs, IReadOnlyList<GraphLift> lifts, SpineDistanceMemo memo = null)
        {
            memo?.Begin();
            int n = runs?.Count ?? 0;
            Prepare(runs ?? new List<GraphRun>(), memo);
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
                    float d = SpineDistanceMemo.Distance(memo, b.Shape, end, out float at, out float w);
                    float reach = w * 0.5f + (b.Bowl ? BowlJoinMarginM : JoinMarginM);
                    if (d > reach || b.LengthM - at < ChainMinM)
                        continue;
                    exits.Add(new RunExit { Kind = RunExitKind.Run, Target = k, EntryM = at, DistanceM = d });
                }
                AddSplits(runs, r, exits, memo);
            }
            memo?.End();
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

        /// <summary>Run <paramref name="host"/>'s Split exits, appended to <paramref name="exits"/> nearest fork first (then by run index): every
        /// other run (not a bowl's fall line, not the host's group) whose start lies in the host's corridor (TrailRules.CorridorsTouch: the walls at
        /// most TrailRules.CorridorMarginM apart; a bowl line's wider margin), with at least ChainMinM of the host above the fork and below it, and ChainMinM of the branch below its entry.
        /// The entry arc is BranchEntryM: a branch whose start lies off the host's spine is joined a little way down, so the glide across
        /// runs downhill, not sideways.</summary>
        private static void AddSplits(IReadOnlyList<GraphRun> runs, int host, List<RunExit> exits, SpineDistanceMemo memo)
        {
            GraphRun a = runs[host];
            int first = exits.Count;
            float margin = a.Bowl ? math.max(BowlJoinMarginM, TrailRules.CorridorMarginM) : TrailRules.CorridorMarginM;
            for (int k = 0; k < runs.Count; k++)
            {
                GraphRun b = runs[k];
                if (k == host || b?.Shape == null || b.Shape.Count < 2 || b.Arc == null || b.Bowl || b.Group == a.Group)
                    continue;
                float2 start = b.Shape.Pos[0];
                // the box holds the host's half width + its join margin; the branch's half width and the wider corridor margin on top
                float pad = 0.5f * b.Shape.Width[0] + math.max(0f, margin - (a.Bowl ? BowlJoinMarginM : JoinMarginM));
                if (start.x < a.Box.x - pad || start.y < a.Box.y - pad || start.x > a.Box.z + pad || start.y > a.Box.w + pad)
                    continue;
                float d = SpineDistanceMemo.Distance(memo, a.Shape, start, out float at, out float w);
                if (!TrailRules.CorridorsTouch(d, w, b.Shape.Width[0], margin) || at < ChainMinM || a.LengthM - at < ChainMinM)
                    continue;
                float entry = BranchEntryM(d, b.LengthM);
                if (b.LengthM - entry < ChainMinM)
                    continue;
                exits.Add(new RunExit { Kind = RunExitKind.Split, Target = k, EntryM = entry, DistanceM = d, LeaveM = at });
            }
            if (exits.Count - first > 1)
                exits.Sort(first, exits.Count - first, Comparer<RunExit>.Create((x, y) =>
                    x.LeaveM != y.LeaveM ? x.LeaveM.CompareTo(y.LeaveM) : x.Target.CompareTo(y.Target)));
        }

        /// <summary>Where a skier joins a branch whose start lies <paramref name="offM"/> from the host's spine: that far down the branch (a
        /// diagonal glide across, never more than half the branch), 0 for a branch that starts on the spine.</summary>
        public static float BranchEntryM(float offM, float branchLengthM) => math.clamp(offM, 0f, 0.5f * math.max(0f, branchLengthM));

        /// <summary>The open half of Build, the cheap part (no distance test): a new graph with the Run and Split exits onto a closed run
        /// dropped (a closed run takes no skiers), the closure (ReachesLift) and the counts. A closed run keeps its own exits (its skiers
        /// still finish it). The closure walks the geometry's end-height order (every Run exit ends lower: one pass closes a graph without
        /// branches) and repeats while a branch, which may end higher than its host, still changes it. O(exits) per pass; <paramref
        /// name="geometry"/> stays unchanged.</summary>
        public static RunGraph WithOpen(RunGraph geometry, IReadOnlyList<GraphRun> runs, bool everyRunOpen = false)
        {
            int n = geometry?.Exits?.Length ?? 0;
            var g = new RunGraph { Exits = new List<RunExit>[n], ReachesLift = new bool[n], Order = geometry?.Order, NearBases = geometry?.NearBases };
            for (int r = 0; r < n; r++)
            {
                List<RunExit> all = geometry.Exits[r];
                var exits = new List<RunExit>(all.Count);
                foreach (RunExit e in all)
                    if ((e.Kind != RunExitKind.Run && e.Kind != RunExitKind.Split) ||
                        (runs != null && e.Target < runs.Count && runs[e.Target] != null && (everyRunOpen || runs[e.Target].Open)))
                    {
                        exits.Add(e);
                        if (e.Kind == RunExitKind.Split)
                            g.Splits++;
                    }
                g.Exits[r] = exits;
            }
            if (g.Order != null)
                for (int pass = 0; pass <= n; pass++)
                {
                    bool changed = false;
                    foreach (int r in g.Order)
                    {
                        if (g.ReachesLift[r])
                            continue;
                        foreach (RunExit e in g.Exits[r])
                            if (e.Kind == RunExitKind.LiftBase || e.Kind == RunExitKind.LiftRunOut ||
                                ((e.Kind == RunExitKind.Run || e.Kind == RunExitKind.Split) && g.ReachesLift[e.Target]))
                            {
                                g.ReachesLift[r] = changed = true;
                                break;
                            }
                    }
                    if (!changed || g.Splits == 0)
                        break;   // without branches the end-height order closes it in one pass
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

        /// <summary>What changed between two lift lists, as the "Skiers [rebuild]" reason, or null when they are the same lifts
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

        /// <summary>Picks among candidate runs (a lift top's runs, the runs a run's end joins, a fork's run and branches): a route to a lift
        /// the ability fits, else the easiest route to a lift, else SkiCarrierRules.PickRun (fits, else the easiest). Uniform by hash inside a class; with
        /// <paramref name="weights"/> (SkiAbilityRules.RouteWeight per candidate) the first class picks by weight. -1 when none.</summary>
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

        // ---------------------------------------------------------------- the forks

        /// <summary>Forks closer than this along a run (m) are one decision point (TrailSignRules.ClusterM: one signpost there).</summary>
        public const float ForkClusterM = 20f;

        /// <summary>The fork a skier on <paramref name="run"/> meets next past arc <paramref name="afterM"/>: the LeaveM of its first open
        /// Split exit beyond it, -1 when none.</summary>
        public static float NextFork(RunGraph g, int run, float afterM)
        {
            if (g?.Exits == null || run < 0 || run >= g.Exits.Length)
                return -1f;
            foreach (RunExit e in g.Exits[run])
                if (e.Kind == RunExitKind.Split && e.LeaveM > afterM)
                    return e.LeaveM;   // nearest fork first (AddSplits)
            return -1f;
        }

        /// <summary>The branches of the fork at <paramref name="forkM"/> (one decision): the indices into Exits[run] of the Split exits that
        /// leave within ForkClusterM past it.</summary>
        public static void ForkOptions(RunGraph g, int run, float forkM, List<int> into)
        {
            into.Clear();
            if (g?.Exits == null || run < 0 || run >= g.Exits.Length)
                return;
            List<RunExit> ex = g.Exits[run];
            for (int i = 0; i < ex.Count; i++)
                if (ex[i].Kind == RunExitKind.Split && ex[i].LeaveM >= forkM && ex[i].LeaveM <= forkM + ForkClusterM)
                    into.Add(i);
        }

        /// <summary>Staying on the run past the fork at <paramref name="forkM"/> leads to a lift: its end does (a base, a run-out, a run that
        /// leads to one) or a later fork's branch does.</summary>
        public static bool StayReaches(RunGraph g, int run, float forkM)
        {
            if (g?.Exits == null || run < 0 || run >= g.Exits.Length)
                return false;
            foreach (RunExit e in g.Exits[run])
                if (e.Kind == RunExitKind.LiftBase || e.Kind == RunExitKind.LiftRunOut ||
                    (e.Kind == RunExitKind.Run && g.ReachesLift[e.Target]) ||
                    (e.Kind == RunExitKind.Split && e.LeaveM > forkM + ForkClusterM && g.ReachesLift[e.Target]))
                    return true;
            return false;
        }

        /// <summary>The one choice at a fork: index 0 = stay on the run, k = the k-th branch. The same rules and weights as a top pick
        /// (PickRoute over the run itself and its branches, each judged by its own band and whether it leads to a lift); no look further
        /// ahead. A skier meets each fork once.</summary>
        public static int PickFork(byte tier, IReadOnlyList<sbyte> bands, IReadOnlyList<bool> reachesLift, uint hash, IReadOnlyList<float> weights = null) =>
            PickRoute(tier, bands, reachesLift, hash, weights);

        // ---------------------------------------------------------------- the top transfer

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

        /// <summary>The runs in the reach of a lift's top without skiing a closed one: its own top runs plus those of every lift its top
        /// transfers lead to, over any number of transfers (<paramref name="tops"/> = each lift's own top, by lift index). An open run
        /// anywhere in it is open terrain, so a lower lift whose own trails are closed keeps running while it feeds an open upper lift, and
        /// one that only leads to other closed terrain does not. <paramref name="leadsOn"/> (by lift index; null = all): the lift takes the
        /// skiers a transfer brings (HazardRules.LeadsOn). The runs behind one that does not count as closed. Timed = Runs when some lift in the reach has only timed closures at its
        /// own top (it opens by itself: the line waits), else 0. OpensAt = the first such lift's opening. The input of HazardRules.TopBlocksBoarding and TopWaitsForOpening.</summary>
        public static TopTally TopReachOf(LiftGraph lg, int lift, IReadOnlyList<TopTally> tops, IReadOnlyList<bool> leadsOn = null)
        {
            var sum = new TopTally();
            int n = tops?.Count ?? 0;
            if (lift < 0 || lift >= n)
                return sum;
            bool[] linked = TransferReach(lg, lift, n, null);
            bool[] ridden = leadsOn == null ? linked : TransferReach(lg, lift, n, leadsOn);
            bool waits = false;
            for (int l = 0; l < n; l++)
            {
                TopTally t = tops[l];
                if (linked[l])
                    sum.Runs += t.Runs;
                if (!ridden[l])
                    continue;
                sum.Open += t.Open;
                sum.Unlit += t.Unlit;
                if (t.Runs > 0 && t.Open <= 0 && t.Timed >= t.Runs)
                {
                    waits = true;
                    sum.OpensAt = EarlierOpening(sum.OpensAt, t.OpensAt);
                    sum.LitOpensAt = EarlierOpening(sum.LitOpensAt, t.LitOpensAt);
                }
            }
            sum.Timed = waits ? sum.Runs : 0;
            return sum;
        }

        /// <summary>The earlier of two opening frames (0 = not known), wrap-safe.</summary>
        public static uint EarlierOpening(uint a, uint b) =>
            a == 0u ? b : b == 0u ? a : unchecked((int)(a - b)) <= 0 ? a : b;

        /// <summary>The lifts a rider of <paramref name="lift"/> gets to over top transfers, itself included. A transfer to a lift with
        /// <paramref name="leadsOn"/> false is not taken (null = every transfer is).</summary>
        private static bool[] TransferReach(LiftGraph lg, int lift, int n, IReadOnlyList<bool> leadsOn)
        {
            var seen = new bool[n];
            var stack = new Stack<int>();
            seen[lift] = true;
            stack.Push(lift);
            while (stack.Count > 0)
            {
                int l = stack.Pop();
                if (lg?.Links == null || l >= lg.Links.Length || lg.Links[l] == null)
                    continue;
                foreach (LiftLink k in lg.Links[l])
                    if (k.Target >= 0 && k.Target < n && !seen[k.Target] && (leadsOn == null || k.Target >= leadsOn.Count || leadsOn[k.Target]))
                    {
                        seen[k.Target] = true;
                        stack.Push(k.Target);
                    }
            }
            return seen;
        }

        /// <summary>The runs skiers can reach from the fed lifts (<paramref name="seedLifts"/>; null = every lift): a fed lift's top runs and
        /// its top transfers (the target lift is fed), a reachable run's Run and Split exits, and the lift at a reachable run's end (base or
        /// run-out) is fed. <paramref name="fedLifts"/>: the lifts reached. <paramref name="nearBases"/> also feeds every lift of a reachable
        /// run's NearBases (the base area a skier may lead out to; SkiLiftSpreadRules.Feed). Default off: the plain closure.
        /// <paramref name="stands"/>: lifts that carry nobody. Skiers reach such a lift, and nothing from its top. Null = none.</summary>
        public static bool[] Reachable(RunGraph g, LiftGraph lg, IReadOnlyList<bool> seedLifts, out bool[] fedLifts, bool nearBases = false,
                                       IReadOnlyList<bool> stands = null)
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
                    if (stands != null && x < stands.Count && stands[x])
                        continue;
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
                    if (e.Kind == RunExitKind.Run || e.Kind == RunExitKind.Split)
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

        /// <summary>The choice at a lift top between its runs and its transfers (PickRoute with the transfers as more routes; with
        /// no transfer it IS PickRoute). A transfer leads to a lift by itself; its band is the easiest band of a route home from the
        /// target's top (<paramref name="xferHome"/> false: none). <paramref name="xferBusy"/>: the target's line is long (a wait over its
        /// ride). Transfers come nearest first.
        ///   1. Uniform by hash over the routes home the tier fits: runs home, and transfers to a line that is not long whose target
        ///      offers a route home the tier fits.
        ///   2. Else the nearest transfer whose target offers a fitting route home, its line long or not (a beginner at a top with only a
        ///      black takes the lift above to its green).
        ///   3. Else the easiest route home: runs home, then transfers (a transfer only when strictly easier).
        ///   4. Else (no route home here or after a transfer) the nearest transfer: it reaches a lift, a dead-end run does not.
        ///   5. Else SkiCarrierRules.PickRun over the runs; nothing at all: None.
        /// With <paramref name="runWeights"/> / <paramref name="xferWeights"/> (SkiAbilityRules.RouteWeight / TransferWeight) step 1
        /// picks by weight; null = uniform.</summary>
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

        /// <summary>The time budget of a transfer (the same deadline rule as at a run's end, SkiCarrierRules.LapFits): only when the time left
        /// before the claim deadline covers the budget of a lap through the other lift (SkiCarrierRules.LapBudgetFrames: its line and the part
        /// of its ride past the grace).</summary>
        public static bool TransferInTime(uint now, uint deadline, bool hasDeadline, uint budgetFramesViaTarget) =>
            SkiCarrierRules.LapFits(now, deadline, hasDeadline, budgetFramesViaTarget, true) == BottomChoice.AnotherLap;

        /// <summary>A long line at the target: the wait for the last skier in it is longer than the ride (LiftRiderRules' Long grade).</summary>
        public static bool LineBusy(float waitS, float rideS) => rideS > 0f && waitS > rideS;

        // ---------------------------------------------------------------- traffic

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

        /// <summary>The load of a segment: mean skiers on the segment over the window / its capacity (0 with no capacity).</summary>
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
