// SkiCarrierSystem, the lift spread. Skiers explore the mountain, avoid long lines and still lap the lift they just rode.
//   Memory     per skier (creature) and game day: the lifts ridden (a 64-bit mask by base station) and the last one, noted at each top
//              handoff (NoteRide). Memory only: a load starts every skier fresh; nothing is saved.
//   Top        OnTopHandoff multiplies the route weights by the lift factor of the lift each run leads to (SkiLiftSpreadRules.LeadLift) and
//              the top-transfer weights by their target's (TopLiftFactors). PickTop's classes are unchanged: the ability fit and a route
//              home first, so a beginner keeps to its grades.
//   Run's end  DecideOwn asks TrySpread when the skier may lap (or its bottom lift refused it): the lap at the run's own base, another base
//              of the base area (RunGraph.NearBases) or a run whose own end reaches another lift (one hop, the band fits), each within the
//              skier's time (SkiLiftSpreadRules.MoveInTime: a day skier also needs time for the longer walk home from a lift farther from
//              its lodge, SkiRiderSystem.DayLodgeSpot); one seeded draw by OptionWeight. The lap is the default path, bit for bit.
//   Logs       "Skiers [lifts]" names every lift and why it is fed or not (a lodge, skiing, NoWayIn, OnlyFromUnfed, with the nearest lodge),
//              when that text changes (a lodge distance alone does not). "Skiers [spread]" once a game hour while skiers ride, and at
//              the day's end: rides, skiers and moves per lift, the run-end choices, the top picks toward another lift and the decision cost.
// Main thread only (the callers completed m_Job).

using System.Collections.Generic;
using System.Text;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private const uint SaltSpread = 64u;   // SaltExit + hops uses 16..31
        private const int SkierDayCap = 50000;
        private const uint SpreadHourFrames = SkiCustodyRules.HoldWindowFrames;   // one game hour

        private struct SkierDay
        {
            public uint Day;
            public ulong Ridden;   // SkiLiftSpreadRules.LiftBit of every lift ridden today
            public Entity Last;    // the base station of the lift ridden last
        }

        private sealed class LiftDay
        {
            public int Rides, Skiers, MovesIn;
        }

        private struct LiftNow
        {
            public float LenM, SpeedMps, WaitS;
            public bool Takes;
        }

        private readonly Dictionary<Entity, SkierDay> m_SkierDay = new Dictionary<Entity, SkierDay>();
        private readonly Dictionary<Entity, LiftDay> m_LiftDay = new Dictionary<Entity, LiftDay>();
        private readonly HashSet<Entity> m_RiddenYesterday = new HashSet<Entity>();   // the lifts with a ride on the day before m_SpreadDay
        private readonly Dictionary<Entity, LiftNow> m_LiftNow = new Dictionary<Entity, LiftNow>();   // per frame: base -> its numbers
        private int m_LiftNowFrame = -1;
        private uint m_SpreadDay = uint.MaxValue, m_SpreadHour = uint.MaxValue;
        private int m_SpreadRidesLogged = -1;   // m_DayRides at the last hourly line: an hour with no new ride writes none
        private int m_DaySkiers, m_DayRides, m_DayMoves;
        private int m_EndLap, m_EndBase, m_EndChain, m_TopPicks, m_TopAway;
        private long m_SpreadTicks;
        private int m_SpreadCalls;
        private double m_SpreadMaxUs;
        private readonly List<float> m_OptW = new List<float>();
        private readonly List<SpreadKind> m_OptKind = new List<SpreadKind>();
        private readonly List<int> m_OptLift = new List<int>();
        private readonly List<int> m_OptExit = new List<int>();
        private string m_FeedKey;   // the last "Skiers [lifts]" line written, without its lodge distances
        private int m_FeedLodgeRev = int.MinValue;
        private RunGraph m_FeedGraph;
        // frames the "Skiers [lifts]" line has waited for the hub's lift names (0: not waiting); it asks again every FeedNameRetryFrames
        private int m_FeedWaitFrames;
        private const int FeedNameRetryFrames = 64;
        private const int FeedNameWaitFrames = 1800;
        // the lodges as they stand: the ones a skier reached this load go stale when one is bulldozed, switched off or moved
        private List<float2> m_StandingLodges = new List<float2>(), m_StandingNext = new List<float2>();
        private int m_StandingSetRev, m_StandingRecompute;
        private bool m_StandingRead;   // the standing lodges are known (the attraction's first recompute of the load is done)
        private readonly List<bool> m_LiftsOut = new List<bool>();   // per graph lift: SkiRiderSystem.IsOutOfService
        private RunGraph m_LiftsOutGraph;
        private int m_LiftsOutRev, m_LiftsOutFrame;
        private SkiResortAttractivenessSystem m_Attract;
        private OffSeasonStaffSystem m_OffSeason;

        private void ForgetSpread()
        {
            m_SkierDay.Clear();
            m_LiftDay.Clear();
            m_RiddenYesterday.Clear();
            m_LiftNow.Clear();
            m_LiftNowFrame = -1;
            m_SpreadDay = m_SpreadHour = uint.MaxValue;
            m_SpreadRidesLogged = -1;
            m_DaySkiers = m_DayRides = m_DayMoves = 0;
            m_EndLap = m_EndBase = m_EndChain = m_TopPicks = m_TopAway = 0;
            m_SpreadTicks = 0;
            m_SpreadCalls = 0;
            m_SpreadMaxUs = 0.0;
            m_FeedKey = null;
            m_FeedLodgeRev = int.MinValue;
            m_FeedGraph = null;
            m_FeedWaitFrames = 0;
            m_FeedByBase.Clear();
            m_StandingLodges.Clear();
            m_LiftsOut.Clear();
            m_LiftsOutGraph = null;
            m_StandingRead = false;
        }

        private readonly Dictionary<Entity, LiftFeed> m_FeedByBase = new Dictionary<Entity, LiftFeed>();

        /// <summary>Whether the layout brings the lift at this base station riders, for the hub's lift row (LiftRiderCount.feed, LIFT_FEED): read
        /// with every run open (LayoutFeed), so a snow closure is never a "no skiers reach it", and
        /// with the lodges as they stand, so neither is a lodge no guest has come to yet. Unknown with no graph, the skiers off, no lodge in
        /// the city, before the lodges are known after a load, or while guests ride a lift the layout leaves out (FeedShown).</summary>
        public byte FeedOf(Entity baseStation)
        {
            if (!m_Armed || m_Disabled || !m_StandingRead || m_StandingLodges.Count == 0 || baseStation == Entity.Null)
                return (byte)LiftFeed.Unknown;
            if (!m_FeedByBase.TryGetValue(baseStation, out LiftFeed f))
                return (byte)LiftFeed.Unknown;
            double hour = m_SpreadTime != null ? SkiDayRules.HourOf(m_SpreadTime.normalizedTime) : 0.0;
            return (byte)SkiLiftSpreadRules.FeedShown(f, m_LiftDay.ContainsKey(baseStation), m_RiddenYesterday.Contains(baseStation), hour);
        }

        // ================================================================ the memory

        /// <summary>The graph lift whose top station this is, -1 when none (no graph yet).</summary>
        private int LiftOfTop(Entity topStation)
        {
            for (int l = 0; l < m_GraphLiftTop.Count; l++)
                if (m_GraphLiftTop[l] == topStation)
                    return l;
            return -1;
        }

        /// <summary>The game calendar day, so the day rolls at midnight like Riders [day] and the SkiDays lines; the frame day until the
        /// TimeSystem is there.</summary>
        private uint SpreadDayNow(uint now)
        {
            if (m_SpreadTime == null)
                m_SpreadTime = World.GetExistingSystemManaged<TimeSystem>();
            return m_SpreadTime != null ? SkiLiftSpreadRules.DayStamp(m_SpreadTime.year, m_SpreadTime.normalizedDate, m_SpreadTime.daysPerYear)
                                        : SkiLiftSpreadRules.DayOf(now);
        }

        private TimeSystem m_SpreadTime;

        /// <summary>A new game day: the day's spread line, then the counts and the memory start again.</summary>
        private void RollSpreadDay(uint now)
        {
            uint day = SpreadDayNow(now);
            if (day == m_SpreadDay)
                return;
            if (m_SpreadDay != uint.MaxValue && m_DayRides > 0)
                Mod.Log.Info($"Skiers [spread] day ended: {SpreadText(m_SpreadDay)}");
            m_RiddenYesterday.Clear();
            if (m_SpreadDay != uint.MaxValue && day == m_SpreadDay + 1u)
                foreach (Entity b in m_LiftDay.Keys)
                    m_RiddenYesterday.Add(b);
            m_SpreadDay = day;
            m_SkierDay.Clear();
            m_LiftDay.Clear();
            m_DaySkiers = m_DayRides = m_DayMoves = 0;
            m_SpreadRidesLogged = -1;
            m_EndLap = m_EndBase = m_EndChain = m_TopPicks = m_TopAway = 0;
            m_SpreadTicks = 0;
            m_SpreadCalls = 0;
            m_SpreadMaxUs = 0.0;
        }

        /// <summary>The skier rode the lift whose top this is (OnTopHandoff, after the patrol): the day memory and the per-lift counts.</summary>
        private void NoteRide(Entity creature, Entity topStation)
        {
            uint now = m_Simulation.frameIndex;
            RollSpreadDay(now);
            int l = LiftOfTop(topStation);
            if (l < 0)
                return;
            Entity b = m_GraphLiftBase[l];
            ulong bit = SkiLiftSpreadRules.LiftBit(b.Index, b.Version);
            if (!m_SkierDay.TryGetValue(creature, out SkierDay d) || d.Day != m_SpreadDay)
                d = new SkierDay { Day = m_SpreadDay };
            if (!m_LiftDay.TryGetValue(b, out LiftDay n))
                m_LiftDay[b] = n = new LiftDay();
            n.Rides++;
            m_DayRides++;
            if (d.Last == Entity.Null)
                m_DaySkiers++;
            if ((d.Ridden & bit) == 0)
                n.Skiers++;
            if (d.Last != Entity.Null && d.Last != b)
            {
                n.MovesIn++;
                m_DayMoves++;
            }
            d.Ridden |= bit;
            d.Last = b;
            if (m_SkierDay.Count >= SkierDayCap && !m_SkierDay.ContainsKey(creature))
                m_SkierDay.Clear();   // memory only: past the cap a skier may read as new today
            m_SkierDay[creature] = d;
        }

        /// <summary>A lift's numbers now (length, rope speed, line wait, takes riders), once per frame and base.</summary>
        private LiftNow LiftNowOf(Entity baseStation)
        {
            if (m_LiftNowFrame != m_Frame)
            {
                m_LiftNowFrame = m_Frame;
                m_LiftNow.Clear();
            }
            if (m_LiftNow.TryGetValue(baseStation, out LiftNow v))
                return v;
            bool known = LiftNumbersAt(baseStation, out float len, out float speed, out float wait);
            v = new LiftNow { LenM = len, SpeedMps = speed, WaitS = wait, Takes = known && Live(baseStation) && m_Riders.TakesTransfer(baseStation) };
            m_LiftNow[baseStation] = v;
            return v;
        }

        /// <summary>SkiLiftSpreadRules.LiftFactor of graph lift <paramref name="lift"/> for this skier (1 for no lift).</summary>
        private float LiftFactorOf(Entity creature, int lift)
        {
            if (lift < 0 || lift >= m_GraphLiftBase.Count)
                return 1f;
            Entity b = m_GraphLiftBase[lift];
            LiftNow v = LiftNowOf(b);
            bool today = m_SkierDay.TryGetValue(creature, out SkierDay d) && d.Day == m_SpreadDay;
            bool ridden = today && (d.Ridden & SkiLiftSpreadRules.LiftBit(b.Index, b.Version)) != 0;
            bool just = today && d.Last == b;
            return SkiLiftSpreadRules.LiftFactor(v.WaitS, v.SpeedMps > 0f ? v.LenM / v.SpeedMps : 0f, ridden, just, v.Takes);
        }

        // ================================================================ the top

        /// <summary>m_RouteWeights x the lift factor of the lift each candidate run leads to; m_XferWeights x the target's.</summary>
        private void TopLiftFactors(Entity creature, List<Candidate> list)
        {
            if (m_Graph == null)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < list.Count && i < m_RouteWeights.Count; i++)
            {
                int gi = list[i].Spine.Graph;
                if (gi >= 0)
                    m_RouteWeights[i] *= LiftFactorOf(creature, SkiLiftSpreadRules.LeadLift(m_Graph, gi));
            }
            for (int i = 0; i < m_XferLift.Count && i < m_XferWeights.Count; i++)
                m_XferWeights[i] *= LiftFactorOf(creature, m_XferLift[i]);
            NoteSpreadCost(t0);
        }

        /// <summary>A top pick: counted, and as "toward another lift" when its run leads to another lift than this top's.</summary>
        private void NoteTopPick(Entity topStation, Spine sp)
        {
            m_TopPicks++;
            int here = LiftOfTop(topStation);
            int lead = m_Graph != null && sp.Graph >= 0 ? SkiLiftSpreadRules.LeadLift(m_Graph, sp.Graph) : -1;
            if (here >= 0 && lead >= 0 && lead != here)
                m_TopAway++;
        }

        // ================================================================ the run's end

        /// <summary>The choice at a run's end (see the file header). <paramref name="lapOk"/>: the lap at <paramref name="bottom"/> is
        /// possible (else only other bases compete). True when it decided another base or a run (Phase, Base, NextSpine set); false = the
        /// caller's own path (the lap, or the run graph's).</summary>
        private bool TrySpread(ref CarrierState c, Spine sp, int gi, float2 end, Entity bottom, bool lapOk, bool hasDeadline, uint deadline, uint now)
        {
            RunGraph g = m_Graph;
            if (g == null || gi < 0 || gi >= g.Exits.Length)
                return false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                RollSpreadDay(now);
                byte tier = SkiAbilityRules.TierOf(c.Skill);
                int lb = bottom != Entity.Null ? m_GraphLiftBase.IndexOf(bottom) : -1;
                // a day skier's walk home: a move farther from its lodge must also leave time for the longer walk (MoveInTime)
                m_SpreadHasLodge = m_Riders.DayLodgeSpot(c.Body, out m_SpreadLodge);
                m_SpreadHomeM = m_SpreadHasLodge ? math.distance(m_SpreadLodge, lb >= 0 ? m_GraphLifts[lb].Base : end) : 0f;
                m_OptW.Clear();
                m_OptKind.Clear();
                m_OptLift.Clear();
                m_OptExit.Clear();
                AddOption(SpreadKind.Lap, lb, -1, lapOk ? SkiLiftSpreadRules.OptionWeight(SpreadKind.Lap, tier, 0, LiftFactorOf(c.Body, lb)) : 0f);
                List<int> near = g.NearBases != null && gi < g.NearBases.Length ? g.NearBases[gi] : null;
                if (near != null)
                    foreach (int l in near)
                    {
                        if (m_OptW.Count >= SkiLiftSpreadRules.MaxOptions)
                            break;
                        if (l == lb || l < 0 || l >= m_GraphLiftBase.Count || !OtherLiftOk(c, l, sp.Length, hasDeadline, deadline, now))
                            continue;
                        AddOption(SpreadKind.Base, l, -1, SkiLiftSpreadRules.OptionWeight(SpreadKind.Base, tier, 0, LiftFactorOf(c.Body, l)));
                    }
                if (lapOk && c.Hops < SkiRunGraphRules.MaxHops)
                {
                    List<RunExit> ex = g.Exits[gi];
                    for (int i = 0; i < ex.Count && m_OptW.Count < SkiLiftSpreadRules.MaxOptions; i++)
                    {
                        RunExit e = ex[i];
                        if (e.Kind != RunExitKind.Run || e.Target < 0 || e.Target >= m_GraphSpines.Count)
                            continue;
                        Spine next = m_GraphSpines[e.Target];
                        if (next.Slice < 0 || !next.Owner.Open || !m_SpineById.ContainsKey(next.Id) || !SkiCarrierRules.BandFits(tier, next.Band) || IsDark(next))
                            continue;
                        int lt = SkiLiftSpreadRules.LeadLift(g, e.Target);
                        if (lt < 0 || lt == lb || lt >= m_GraphLiftBase.Count ||
                            !OtherLiftOk(c, lt, math.max(0f, next.Length - e.EntryM) + sp.Length, hasDeadline, deadline, now))
                            continue;
                        AddOption(SpreadKind.Chain, lt, i, SkiLiftSpreadRules.OptionWeight(SpreadKind.Chain, tier, next.Band, LiftFactorOf(c.Body, lt)));
                    }
                }
                if (m_OptW.Count < 2)
                    return false;
                int k = SkiLiftSpreadRules.Pick(m_OptW, m_OptW.Count, SkiAbilityRules.PickSeed(HashOf(c.Body), now, SaltSpread));
                if (k <= 0)
                {
                    if (k == 0)
                        m_EndLap++;
                    return false;
                }
                if (m_OptKind[k] == SpreadKind.Base)
                {
                    Entity b = m_GraphLiftBase[m_OptLift[k]];
                    c.Base = b;
                    LeadOut(ref c, end, b, false, PhaseLeadOut);
                    m_EndBase++;
                    return true;
                }
                RunExit pick = g.Exits[gi][m_OptExit[k]];
                c.Phase = PhaseChain;
                c.NextSpine = m_GraphSpines[pick.Target].Id;
                c.NextEntry = pick.EntryM;
                m_EndChain++;
                return true;
            }
            finally
            {
                NoteSpreadCost(t0);
            }
        }

        private void AddOption(SpreadKind kind, int lift, int exit, float weight)
        {
            m_OptKind.Add(kind);
            m_OptLift.Add(lift);
            m_OptExit.Add(exit);
            m_OptW.Add(weight);
        }

        private bool m_SpreadHasLodge;
        private float2 m_SpreadLodge;
        private float m_SpreadHomeM;

        /// <summary>Graph lift <paramref name="lift"/> is an option at a run's end: live, it takes riders now (not closed, not held), it
        /// takes this skier's lap (LapAtBottom: a day rider's lodge stands), and the move fits the day (SkiLiftSpreadRules.MoveInTime: the
        /// lap budget through it, plus the longer walk home from it for a day skier; <paramref name="runM"/> is not in the budget: the run after the last ride may end past the deadline).</summary>
        private bool OtherLiftOk(in CarrierState c, int lift, float runM, bool hasDeadline, uint deadline, uint now)
        {
            Entity b = m_GraphLiftBase[lift];
            if (!Live(b))
                return false;
            LiftNow v = LiftNowOf(b);
            if (!v.Takes || !m_Riders.LapAtBottom(c.Body, b))
                return false;
            float extraHome = m_SpreadHasLodge ? math.max(0f, math.distance(m_SpreadLodge, m_GraphLifts[lift].Base) - m_SpreadHomeM) : 0f;
            return m_DevEndless ||
                   SkiLiftSpreadRules.MoveInTime(now, deadline, hasDeadline, SkiCarrierRules.LapBudgetFrames(v.WaitS, v.LenM, v.SpeedMps),
                                                 extraHome);
        }

        private void NoteSpreadCost(long t0)
        {
            long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            m_SpreadTicks += dt;
            m_SpreadCalls++;
            double us = dt * 1e6 / System.Diagnostics.Stopwatch.Frequency;
            if (us > m_SpreadMaxUs)
                m_SpreadMaxUs = us;
        }

        /// <summary>Which graph lifts are out of service, read at a new graph, a close or a reopening (ServiceRevision), else every
        /// LiftServiceFrames (the power). True when one changed. Main thread.</summary>
        private bool ReadLiftsOut()
        {
            int rev = m_Riders.ServiceRevision;
            bool newGraph = !ReferenceEquals(m_LiftsOutGraph, m_Graph) || m_LiftsOut.Count != m_GraphLiftBase.Count;
            if (!newGraph && rev == m_LiftsOutRev && m_Frame - m_LiftsOutFrame < LiftServiceFrames)
                return false;
            m_LiftsOutGraph = m_Graph;
            m_LiftsOutRev = rev;
            m_LiftsOutFrame = m_Frame;
            if (newGraph)
                m_LiftsOut.Clear();
            bool changed = newGraph;
            for (int l = 0; l < m_GraphLiftBase.Count; l++)
            {
                bool stops = m_Riders.IsOutOfService(m_GraphLiftBase[l], m_GraphLiftTop[l]);
                if (newGraph)
                    m_LiftsOut.Add(stops);
                else if (m_LiftsOut[l] != stops)
                {
                    m_LiftsOut[l] = stops;
                    changed = true;
                }
            }
            return changed;
        }

        /// <summary>The standing lodges that take arrivals, copied when SkiLiftSpreadRules.ReadLodgesAgain says so. True when the list moved. Main thread.</summary>
        private bool ReadStandingLodges()
        {
            m_Attract ??= World.GetExistingSystemManaged<SkiResortAttractivenessSystem>();
            m_OffSeason ??= World.GetExistingSystemManaged<OffSeasonStaffSystem>();
            if (m_Attract == null || !m_Attract.HasSnapshot)
                return false;
            int set = m_Attract.LodgeSetRevision, recompute = m_Attract.RecomputeCount;
            if (!SkiLiftSpreadRules.ReadLodgesAgain(m_StandingRead, set, m_StandingSetRev, recompute, m_StandingRecompute))
                return false;
            m_StandingSetRev = set;
            m_StandingRecompute = recompute;
            m_Attract.CopyArrivalSpots(m_OffSeason, m_StandingNext);
            bool same = m_StandingRead && m_StandingNext.Count == m_StandingLodges.Count;
            for (int i = 0; same && i < m_StandingNext.Count; i++)
                same = m_StandingNext[i].Equals(m_StandingLodges[i]);
            m_StandingRead = true;
            if (same)
                return false;
            (m_StandingLodges, m_StandingNext) = (m_StandingNext, m_StandingLodges);
            return true;
        }

        // ================================================================ the logs

        /// <summary>The lift's name as the hub's Lifts list shows it (SkiResortStatsSystem's row), else the station entity.</summary>
        private string LiftNameOf(Entity baseStation)
        {
            SkiResortStatsSystem stats = World.GetExistingSystemManaged<SkiResortStatsSystem>();
            if (stats != null)
                for (int i = 0; i < stats.LiftCount; i++)
                {
                    LiftStats row = stats.GetLift(i);
                    if (row.Entity == baseStation && !string.IsNullOrEmpty(row.Name))
                        return "'" + row.Name + "'";
                }
            return $"lift {baseStation.Index}:{baseStation.Version}";
        }

        /// <summary>"Skiers [lifts]" when the graph or the lodges changed and the text did: every lift fed by a lodge, reached by
        /// skiing, or unfed with its reason and the nearest lodge. No line without lifts; one line per load once the lifts have their
        /// names (SkiLogLine.WaitForNames). Main thread, after UpdateGraph.</summary>
        private void MaybeLogLiftFeed()
        {
            if (m_LiftGraph == null || m_Graph == null)
                return;
            bool lodgesMoved = ReadStandingLodges();
            if (!m_StandingRead)
                return;
            bool liftsMoved = ReadLiftsOut();
            int rev = m_Riders.LodgeFeedRevision;
            if (!lodgesMoved && !liftsMoved && rev == m_FeedLodgeRev && ReferenceEquals(m_FeedGraph, m_Graph) &&
                (m_FeedWaitFrames == 0 || ++m_FeedWaitFrames % FeedNameRetryFrames != 0))
                return;
            m_FeedLodgeRev = rev;
            m_FeedGraph = m_Graph;
            int n = m_GraphLiftBase.Count;
            var lodgeFed = new bool[n];
            for (int l = 0; l < n; l++)
                lodgeFed[l] = m_Riders.LodgeFeeds(m_GraphLiftBase[l]);
            LiftFeed[] feed = SkiLiftSpreadRules.Feed(m_Graph, m_LiftGraph, lodgeFed);
            LiftFeed[] layout = LayoutFeed();
            m_FeedByBase.Clear();
            for (int l = 0; l < n && l < layout.Length; l++)
                m_FeedByBase[m_GraphLiftBase[l]] = layout[l];
            var lodge = new List<string>();
            var skiing = new List<string>();
            var quiet = new List<string>();     // a lodge stands in reach, no skier came from it yet this load
            var waiting = new List<string>();   // skiers reach it by the layout: a closed trail or a quiet lodge is in the way today
            var unfed = new List<string>();
            var unfedKey = new List<string>();
            bool named = true;
            for (int l = 0; l < n && l < feed.Length; l++)
            {
                string name = LiftNameOf(m_GraphLiftBase[l]);
                named &= name[0] == '\'';
                bool reached = l < layout.Length && (layout[l] == LiftFeed.Lodge || layout[l] == LiftFeed.Skiing);   // by the layout, as the hub reads it
                if (reached && feed[l] == LiftFeed.Lodge)
                    lodge.Add(name);
                else if (reached && feed[l] == LiftFeed.Skiing)
                    skiing.Add(name);
                else if (reached && layout[l] == LiftFeed.Lodge)
                    quiet.Add(name);
                else if (reached)
                    waiting.Add(name);
                else if (unfed.Count < 12)
                {
                    float? nearest = NearestLodgeM(m_GraphLifts[l].Base);
                    string why = SkiLiftSpreadRules.WhyText(l < layout.Length ? layout[l] : LiftFeed.Unknown);
                    unfed.Add($"{name} ({why}; {SkiLiftSpreadRules.LodgeText(nearest, true)})");
                    unfedKey.Add($"{name} ({why}; {SkiLiftSpreadRules.LodgeText(nearest, false)})");
                }
            }
            string head = $"{n} lifts: fed by a lodge: {Names(lodge)}; reached by skiing: {Names(skiing)}; " +
                          (quiet.Count > 0 ? $"near a lodge, no skiers from it yet: {Names(quiet)}; " : "") +
                          (waiting.Count > 0 ? $"reached once closed trails open or such a lodge has skiers: {Names(waiting)}; " : "");
            string line = head + (unfed.Count > 0 ? $"unfed, no riders expected: {string.Join(", ", unfed)}" : waiting.Count + quiet.Count > 0 ? "no fault in the layout" : "every lift is fed");
            string key = head + string.Join(", ", unfedKey);   // without the lodge distances (SkiLiftSpreadRules.LodgeText)
            switch (SkiLogLine.WaitForNames(n, named, m_FeedWaitFrames, FeedNameWaitFrames))
            {
                case SkiLogLine.NamedLine.Skip:
                    m_FeedWaitFrames = 0;
                    m_FeedKey = null;
                    return;
                case SkiLogLine.NamedLine.Wait:
                    m_FeedWaitFrames = math.max(m_FeedWaitFrames, 1);
                    return;
            }
            m_FeedWaitFrames = 0;
            if (key == m_FeedKey)
                return;
            m_FeedKey = key;
            LogAfterFrame($"Skiers [lifts]: {line}");
        }

        /// <summary>The feed with every run open: a lift nobody can reach in it is a fault of the layout (the hub's "no skiers reach it"); one
        /// that only a closed trail cuts off is not. Its runs are the geometry's and each top's whole reach, so it moves with the geometry,
        /// the standing lodges and the lifts out of service, never with the snow.</summary>
        private LiftFeed[] LayoutFeed()
        {
            RunGraph g = SkiRunGraphRules.WithOpen(m_Geometry, m_GraphRuns, everyRunOpen: true);
            var tops = new List<List<int>>(m_GraphLifts.Count);
            for (int l = 0; l < m_GraphLifts.Count; l++)
            {
                var top = new List<int>();
                if (m_GraphLiftTop[l] != Entity.Null)
                    foreach (Candidate k in TopReachAt(m_GraphLiftTop[l]))
                        if (k.Spine.Graph >= 0)
                            top.Add(k.Spine.Graph);
                tops.Add(top);
            }
            LiftGraph lg = SkiRunGraphRules.BuildLifts(m_GraphLifts, tops, g, m_GraphRuns);
            return SkiLiftSpreadRules.Feed(g, lg, SkiLiftSpreadRules.LodgeFedByLayout(m_StandingLodges, m_GraphLifts, m_GraphLiftShuttle, m_LiftsOut), m_LiftsOut);
        }

        private static string Names(List<string> names) => names.Count == 0 ? "none" : string.Join(", ", names);

        /// <summary>The distance from a lift base to the nearest lodge (m), or null when none stands.</summary>
        private float? NearestLodgeM(float2 baseXZ)
        {
            if (m_StandingLodges.Count == 0)
                return null;
            float best = float.MaxValue;
            foreach (float2 p in m_StandingLodges)
                best = math.min(best, math.distance(p, baseXZ));
            return best;
        }

        /// <summary>"Skiers [spread]" once a game hour while skiers ride, when the day's rides changed (main thread, the summary's place).</summary>
        private void MaybeLogSpread()
        {
            uint now = m_Simulation.frameIndex;
            RollSpreadDay(now);
            uint hour = now / SpreadHourFrames;
            if (hour == m_SpreadHour || m_DayRides == 0)
                return;
            m_SpreadHour = hour;
            if (m_DayRides == m_SpreadRidesLogged)
                return;
            m_SpreadRidesLogged = m_DayRides;
            Mod.Log.Info($"Skiers [spread]: {SpreadText(m_SpreadDay)}");
        }

        /// <summary>The spread today: rides, skiers, rides per skier, moves between lifts; per lift (rides / skiers / moved in / entered from a
        /// lodge); lifts with no ride; the run-end choices, the top picks toward another lift, the lodge entries off the nearest lift and the
        /// decision cost.</summary>
        private string SpreadText(uint day)
        {
            var sb = new StringBuilder();
            double per = m_DaySkiers > 0 ? (double)m_DayRides / m_DaySkiers : 0.0;
            sb.Append(System.FormattableString.Invariant($"today {m_DayRides} rides by {m_DaySkiers} skiers ({per:F2} each), {m_DayMoves} moves between lifts; per lift (rides / skiers / moved in / from a lodge):"));
            var none = new List<string>();
            for (int l = 0; l < m_GraphLiftBase.Count; l++)
            {
                Entity b = m_GraphLiftBase[l];
                if (!m_LiftDay.TryGetValue(b, out LiftDay n) || n.Rides == 0)
                {
                    if (none.Count < 12)
                        none.Add(LiftNameOf(b));
                    continue;
                }
                sb.Append(' ').Append(LiftNameOf(b)).Append(' ').Append(n.Rides).Append(" / ").Append(n.Skiers).Append(" / ").Append(n.MovesIn)
                  .Append(" / ").Append(m_Riders.EntriesOn(b, day)).Append(';');
            }
            double meanUs = m_SpreadCalls > 0 ? m_SpreadTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / m_SpreadCalls : 0.0;
            sb.Append(" no ride today: ").Append(none.Count > 0 ? string.Join(", ", none) : "none")
              .Append(System.FormattableString.Invariant(
                  $"; run ends with a choice: {m_EndLap} lapped, {m_EndBase} to another base, {m_EndChain} onto a run to another lift; top picks toward another lift {m_TopAway} of {m_TopPicks}; lodge entries off the nearest lift {m_Riders.EntrySpreadCount} this load; spread cost {meanUs:F1} us mean, {m_SpreadMaxUs:F0} us max over {m_SpreadCalls} decisions"));
            return sb.ToString();
        }
    }
}
