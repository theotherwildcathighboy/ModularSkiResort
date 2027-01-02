// SkiCarrierSystem, the run graph side (the run graph on trails). The pure rules are SkiRunGraphRules.cs (tests/LiftBatch
// RG-*, tests/MigrationBatch MB-G); this file feeds them the live spines and lifts and acts on the answer.
//   graph    UpdateGraph: one GraphRun per live spine (a trail, a bowl fall line, a 1.0.x run's centerline; a run's spines share a group),
//            one GraphLift per lift of ours. the geometry (BuildGeometry) is rebuilt only when a spine, the lifts or their stations changed
//            (once the owed spines are built), or the terrain moved (checked every GraphRefreshFrames); an open flag, a band or a hazard
//            reason runs only the cheap open pass (WithOpen). "Skiers [rebuild]" (Measurement diagnostics) names each reason. Spine.Reach =
//            it leads back to a lift (its end, or a branch); Spine.Reachable = a lift top's candidates, a reachable run's end or fork lead onto it.
//   forks    ArmFork / DecideFork: one choice per fork (stay, or PhaseChain onto the branch from the fork; SkiRunGraphRules.PickFork).
//            "Skiers [graph]" logs the counts when they change and names the runs that lead nowhere.
//   bottom   Decide (near the end): another lap at the base at the end, else at a run-out's base (a longer lead-out); else onto
//            another run (PhaseChain: PickRoute by "leads back to a lift" and ability, the same carrier, only m_Host moves); else a run-out
//            home (PhaseHomeOut: released at that base); else home at the end (a dead end: released at the nearest walk lane by the rider system's
//            release ladder, m_DeadEnd). A skier with no time left takes no chain away from a base at the end: it goes home there. before
//            the lap, TrySpread (SkiCarrierSystem.Spread.cs) weighs the lap against the other bases of the base area (RunGraph.NearBases)
//            and the runs whose end reaches another lift; the lap stays the default.
//   traffic  SampleTraffic every TrafficSampleFrames: skier-frames per trail segment (TrailSnowRules' segments); PushTraffic every
//            TrafficPushFrames: the mean skiers over the segment's capacity (SkiRunGraphRules.Load), smoothed by half, to
//            TrailSnowSystem.SetTraffic, for every trail a skier can reach, once skiers ski this load. A trail no skier can reach keeps T3's
//            estimate (the graph may miss a connection the player meant). A trail that left gets null.
//   transfer: at a lift top the skier may glide on its carrier to another lift's line (GatherTransfers: the links of
//            the top, to a lift that takes riders and is not closed, within the skier's time; PickTop). The carrier's m_Host is the target's
//            base station (a load adopts the glide). At the gate: TakeIntoLine, else released at that base. The base gone mid-glide: another
//            route from the top it left (Replan), else the release at that top. Hub: TopEndOf (LiftRiderCount.topEnd).
//   seam     TrailSystem.ReleaseRidersOn -> NoteTrailsLeaving: a log line only. A deleted trail drops at the next frame (Live); its skiers
//            wait up to SuccessorWaitFrames for the run they now stand on (a conversion's trails, a join's survivor), else the run-gone
//            rule. A cut keeps the trail alive: its new shape re-projects its skiers, and one left off it moves to the cut-off part.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Citizens;
using Game.Common;
using Game.Objects;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        /// <summary>A bowl's fall line takes skiers from a lift top only in its top band (this share of its length).</summary>
        private const float BowlTopBandShare = 0.35f;
        /// <summary>A skier whose run left waits this many frames for the run it now stands on (a conversion, a split) before the rule.</summary>
        private const int SuccessorWaitFrames = 120;
        /// <summary>While it waits, it looks for a spine every this many frames (a rehost scans every spine).</summary>
        private const int RehostEveryFrames = 15;
        private const int GraphRefreshFrames = 8192;
        private const int LiftServiceFrames = 64;        // system frames between two reads of which lifts take transfers (SyncLiftService)
        private const int TrafficSampleFrames = 16;      // system frames between samples
        private const uint TrafficPushFrames = 2048;     // simulation frames between pushes (about 11 game minutes)
        private const uint TrafficMaxGapFrames = 4096;   // a longer gap between two samples (a pause, a load) is not counted
        private const byte FlagRunOut = 16;              // the lead-out is a run-out (counted as m_RunOutLap); the job never sets or reads it
        private const uint SaltFork = 128u;              // the fork pick's seed site (SaltExit + hops uses 16..31, SaltSpread 64)

        // (perf): the graph has two halves. The geometry (SkiRunGraphRules.BuildGeometry: every run end against every run, the top reach)
        // is owed only by a spine change, a lift list change or the terrain; the open pass (WithOpen, the lift side, the top block,
        // Reachable) by an open flag, a band or a hazard reason. Each owed state keeps its first reason for the "Skiers [rebuild]" line.
        private bool m_GeoOwed = true, m_OpenOwed;
        private string m_GeoWhy = "first build of the load", m_OpenWhy;
        private int m_GeoWhyMore, m_OpenWhyMore;
        private RunGraph m_Geometry;
        private readonly SpineDistanceMemo m_GeoMemo = new SpineDistanceMemo();   // an edit rescans only the spines it touches
        private int m_GeoTerrainEpoch = int.MinValue;
        private int m_GeoBuilds, m_OpenPasses, m_GeoSkips;
        private double m_GeoMaxMs, m_OpenMaxMs, m_LastTopMs;
        private readonly List<GraphLift> m_LiftProbe = new List<GraphLift>();
        private readonly List<Entity> m_LiftProbeBase = new List<Entity>();
        private readonly List<Entity> m_LiftProbeTop = new List<Entity>();
        private readonly List<bool> m_LiftProbeShuttle = new List<bool>();
        /// <summary>A spine end or a station that moved less than this (m) is the same place (the terrain check, the lift list check).</summary>
        private const float GeoSameM = 0.01f;
        private readonly Dictionary<Entity, Entity> m_SourceOf = new Dictionary<Entity, Entity>();   // a trail that left -> its old run area
        private readonly HashSet<Entity> m_TrafficGone = new HashSet<Entity>();
        private readonly HashSet<Entity> m_TrafficPushed = new HashSet<Entity>();

        private readonly List<GraphRun> m_GraphRuns = new List<GraphRun>();
        private readonly List<Spine> m_GraphSpines = new List<Spine>();
        private readonly List<GraphLift> m_GraphLifts = new List<GraphLift>();
        private readonly List<Entity> m_GraphLiftBase = new List<Entity>();
        private readonly List<Entity> m_GraphLiftTop = new List<Entity>();     // parallel to m_GraphLifts, Null = no top
        private readonly List<bool> m_GraphLiftShuttle = new List<bool>();     // parallel to m_GraphLifts, the tram (never top-blocked)
        private readonly List<List<int>> m_TopRunScratch = new List<List<int>>();
        private LiftGraph m_LiftGraph;                                          // the top transfers
        private readonly List<int> m_ExitScratch = new List<int>();
        private readonly List<int> m_PickExit = new List<int>();
        private readonly List<sbyte> m_PickBand = new List<sbyte>();
        private readonly List<bool> m_PickReach = new List<bool>();
        private RunGraph m_Graph;
        private int m_GraphLiftsRev = int.MinValue, m_GraphFrame = int.MinValue / 2, m_GraphReachable;
        private string m_GraphLine;

        private uint m_TrafficSampleAt, m_TrafficPushAt;
        private bool m_TrafficClock;

        // counters this load
        private int m_DeadEnd, m_RunOutHome, m_Chained, m_RunOutLap, m_Rehosted, m_GraphBuilds, m_TrafficPushes;

        private void ForgetGraph()
        {
            m_GeoMemo.Clear();
            m_GeoOwed = true;
            m_GeoWhy = "first build of the load";
            m_OpenOwed = false;
            m_OpenWhy = null;
            m_GeoWhyMore = m_OpenWhyMore = 0;
            m_Geometry = null;
            m_GeoTerrainEpoch = int.MinValue;
            m_GeoBuilds = m_OpenPasses = m_GeoSkips = 0;
            m_GeoMaxMs = m_OpenMaxMs = 0.0;
            m_Riders?.SetTopOpensAt(null, null);
            m_Riders?.SetTopBlocked(null, null);   // no graph, no top rule (fail open)
            m_Riders?.SetTopUnlit(null);
            m_Riders?.SetTopOpen(null, null);
            m_SourceOf.Clear();
            m_TrafficGone.Clear();
            m_TrafficPushed.Clear();
            m_GraphRuns.Clear();
            m_GraphSpines.Clear();
            m_GraphLifts.Clear();
            m_GraphLiftBase.Clear();
            m_GraphLiftTop.Clear();
            m_GraphLiftShuttle.Clear();
            m_TopRunScratch.Clear();
            m_LiftLeadsOn.Clear();
            m_LiftServiceRev = int.MinValue;
            m_LiftServiceFrame = 0;
            m_LiftGraph = null;
            m_Graph = null;
            m_GraphLiftsRev = int.MinValue;
            m_GraphFrame = int.MinValue / 2;
            m_GraphReachable = 0;
            m_GraphLine = null;
            m_TrafficSampleAt = m_TrafficPushAt = 0;
            m_TrafficClock = false;
            m_DeadEnd = m_RunOutHome = m_Chained = m_RunOutLap = m_Rehosted = m_GraphBuilds = m_TrafficPushes = 0;
            m_Forks = m_ForkTurns = m_ForkBranched = m_ForkStays = m_ForkLate = m_ForkUndone = 0;
            ForgetTransfers();
            ForgetSpread();
        }

        // ================================================================ the graph

        /// <summary>The graph geometry is owed (a spine, the lift list or the terrain changed). The first reason is kept for the log line.</summary>
        private void OweGeometry(string why)
        {
            if (!m_GeoOwed)
            {
                m_GeoOwed = true;
                m_GeoWhy = why;
                m_GeoWhyMore = 0;
            }
            else
                m_GeoWhyMore++;
        }

        /// <summary>The cheap open pass is owed (an open flag, a band, a hazard reason). The first reason is kept for the log
        /// line.</summary>
        private void OweOpenPass(string why)
        {
            if (!m_OpenOwed)
            {
                m_OpenOwed = true;
                m_OpenWhy = why;
                m_OpenWhyMore = 0;
            }
            else
                m_OpenWhyMore++;
        }

        /// <summary>Once every owed spine is built and packed: the geometry when owed (spines; a lift list whose lifts or stations changed,
        /// SkiRunGraphRules.LiftsDiffer; the terrain under a spine end or a station, checked every GraphRefreshFrames), then the open pass
        /// when owed. a lift revision with the same lifts in the same places (ChairPinSystem's and TramShuttleSystem's watchdog rebuild
        /// their loop caches every 4096 frames) and a quiet terrain rebuild nothing. A frame that built a run's spines leaves the graph to the
        /// next frame (the two halves of an edit's cost in two frames; the graph is the same).</summary>
        private void UpdateGraph()
        {
            if (m_AnyOwed || m_RepackOwed || m_BuiltRun)
                return;
            int rev = m_Riders.LiftsRevision;
            if (rev != m_GraphLiftsRev)
            {
                m_GraphLiftsRev = rev;
                RefreshLifts();
                if (!m_GeoOwed)
                {
                    CollectLifts(m_LiftProbe, m_LiftProbeBase, m_LiftProbeTop, m_LiftProbeShuttle);
                    string diff = SkiRunGraphRules.LiftsDiffer(m_GraphLifts, m_GraphLiftBase, m_GraphLiftTop, m_GraphLiftShuttle, m_LiftProbe,
                                                                  m_LiftProbeBase, m_LiftProbeTop, m_LiftProbeShuttle, GeoSameM);
                    if (diff != null)
                        OweGeometry($"lift revision {rev}: {diff}");
                    else
                    {
                        m_GeoSkips++;
                        if (SkiResortSettings.DiagnosticsOn)
                            LogAfterFrame($"Skiers [rebuild] skipped: lift revision {rev} with the same {m_GraphLifts.Count} lifts in the same places " +
                                         $"(a loop cache rebuild, such as a lift watchdog); {m_GeoSkips} skips this load");
                    }
                }
            }
            if (!m_GeoOwed && m_Frame - m_GraphFrame >= GraphRefreshFrames)
            {
                m_GraphFrame = m_Frame;
                string moved = TerrainMoved();
                if (moved != null)
                    OweGeometry("terrain: " + moved);
            }
            if (!m_GeoOwed)
                SyncLiftService();
            double geoMs = -1.0;
            string geoWhy = null;
            if (m_GeoOwed || m_OpenOwed)
                m_SpineWork = true;   // the adoption waits a frame (SkiCarrierRules.AdoptHolds)
            if (m_GeoOwed)
            {
                geoWhy = m_GeoWhy + (m_GeoWhyMore > 0 ? $" (+{m_GeoWhyMore} more)" : "");
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                BuildGeometry();
                geoMs = SkiFrameCost.Ms(t0);
                SkiPerfMeter.Pass(PerfPass.SkierGraph, geoMs);
                m_GeoMaxMs = Math.Max(m_GeoMaxMs, geoMs);
                m_SpineSplit.GeometryMs = geoMs;
            }
            if (!m_OpenOwed)
                return;
            string openWhy = m_OpenWhy != null ? m_OpenWhy + (m_OpenWhyMore > 0 ? $" (+{m_OpenWhyMore} more)" : "") : null;
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            OpenPass();
            double openMs = SkiFrameCost.Ms(t1);
            m_OpenMaxMs = Math.Max(m_OpenMaxMs, openMs);
            m_SpineSplit.OpenMs = openMs;
            if (!SkiResortSettings.DiagnosticsOn)
                return;
            string counts = $"{m_GraphSpines.Count} spines, {m_GraphLifts.Count} lifts, {m_Graph.ToRun} run ends onto another run, {m_GraphReachable} reachable";
            string tally = $"(geometry builds {m_GeoBuilds}, open passes {m_OpenPasses}, skips {m_GeoSkips} this load)";
            string scans = $"; {m_GeoMemo.Scans} spine scan(s) ({m_GeoMemo.Segments} segment(s) read), {m_GeoMemo.Reused} reused";
            string geoText = geoMs.ToString("F2", CultureInfo.InvariantCulture), openText = openMs.ToString("F2", CultureInfo.InvariantCulture),
                   topText = m_LastTopMs.ToString("F2", CultureInfo.InvariantCulture);
            string buildText = m_LastBuildRunMs.ToString("F2", CultureInfo.InvariantCulture);
            LogAfterFrame(geoWhy != null
                ? $"Skiers [rebuild] full graph: {geoWhy}; {counts}; {geoText} ms geometry{scans} + {openText} ms open pass ({topText} ms of it the lift tops); " +
                  $"the last run spine build {buildText} ms (its own frame) {tally}"
                : $"Skiers [rebuild] open pass only: {openWhy ?? "-"}; {counts}; {openText} ms ({topText} ms of it the lift tops) {tally}");
        }

        /// <summary>Owes the open pass when a lift began or stopped taking the skiers its top transfers bring (SkiRiderSystem.LeadsOn): the
        /// reach of the lifts below it changed with no trail opened or closed. Read at a close or a reopening (ServiceRevision), when the
        /// sightseeing lifts change (SightsRevision), else every LiftServiceFrames.</summary>
        private void SyncLiftService()
        {
            int rev = m_Riders.ServiceRevision, sights = m_Riders.SightsRevision;
            if (rev == m_LiftServiceRev && sights == m_SightsRev && m_Frame - m_LiftServiceFrame < LiftServiceFrames)
                return;
            m_LiftServiceRev = rev;
            m_SightsRev = sights;
            m_LiftServiceFrame = m_Frame;
            for (int l = 0; l < m_LiftLeadsOn.Count && l < m_GraphLifts.Count; l++)
            {
                bool leadsOn = m_Riders.LeadsOn(m_GraphLiftBase[l], m_GraphLiftTop[l]);
                if (leadsOn != m_LiftLeadsOn[l])
                    OweOpenPass($"the lift at station {m_GraphLiftBase[l].Index}:{m_GraphLiftBase[l].Version} " +
                                (leadsOn ? "takes transfers again" : "takes no transfers"));
            }
            SyncSights();
        }

        /// <summary>Owes the open pass when a gondola with a mid station began or stopped carrying sightseers (SkiRiderSystem.RunsForSights): its
        /// top is never blocked in summer, and the season changes no lift and no trail.</summary>
        private void SyncSights()
        {
            foreach (RideLoop loop in m_Lifts)
            {
                bool sights = m_Riders.RunsForSights(loop);
                for (int l = 0; l < m_GraphLiftShuttle.Count && l < m_GraphLiftBase.Count; l++)
                {
                    if (m_GraphLiftBase[l] != loop.Base || (m_GraphLiftTop[l] != loop.Top && m_GraphLiftTop[l] != Entity.Null) || m_GraphLiftShuttle[l] == sights)
                        continue;
                    m_GraphLiftShuttle[l] = sights;
                    OweOpenPass($"the lift at station {loop.Base.Index}:{loop.Base.Version} " + (sights ? "carries sightseers now" : "carries skiers now"));
                }
            }
        }

        private readonly List<bool> m_LiftLeadsOn = new List<bool>();   // each graph lift at the last open pass (PublishTopBlocked)
        private int m_LiftServiceRev = int.MinValue, m_SightsRev, m_LiftServiceFrame;

        /// <summary>The lifts of ours with a live base station: their stations' places, the base and top entities, and which run for
        /// sightseers: the tram, off-season also a gondola with a mid station.</summary>
        private void CollectLifts(List<GraphLift> lifts, List<Entity> bases, List<Entity> tops, List<bool> shuttles)
        {
            EntityManager em = EntityManager;
            lifts.Clear();
            bases.Clear();
            tops.Clear();
            shuttles.Clear();
            foreach (RideLoop loop in m_Lifts)
            {
                if (!Live(loop.Base) || !em.HasComponent<Transform>(loop.Base))
                    continue;
                float3 b = em.GetComponentData<Transform>(loop.Base).m_Position;
                bool hasTop = Live(loop.Top) && em.HasComponent<Transform>(loop.Top);
                float3 t = hasTop ? em.GetComponentData<Transform>(loop.Top).m_Position : b;
                lifts.Add(new GraphLift { Base = b.xz, BaseY = b.y, Top = t.xz, TopY = t.y, NoTop = !hasTop });
                bases.Add(loop.Base);
                tops.Add(hasTop ? loop.Top : Entity.Null);
                shuttles.Add(m_Riders.RunsForSights(loop));
            }
        }

        /// <summary>The terrain check every GraphRefreshFrames: the catalog's terrain epoch moved (the player left a terrain tool), else the
        /// first spine end or station whose height moved by GeoSameM or more. Null = quiet. n height samples, no distance test.</summary>
        private string TerrainMoved()
        {
            if (m_Catalog.TerrainEpoch != m_GeoTerrainEpoch)
                return $"terrain epoch {m_GeoTerrainEpoch} -> {m_Catalog.TerrainEpoch}";
            for (int i = 0; i < m_GraphSpines.Count; i++)
            {
                Spine sp = m_GraphSpines[i];
                if (sp.U.Pos == null || sp.U.Pos.Length < 2)
                    continue;
                float y = HeightAt(sp.U.Pos[sp.U.Pos.Length - 1]);
                if (math.abs(y - m_GraphRuns[i].EndY) >= GeoSameM)
                    return FormattableString.Invariant($"the end of \"{sp.Name}\" moved {m_GraphRuns[i].EndY:F2} -> {y:F2} m");
            }
            CollectLifts(m_LiftProbe, m_LiftProbeBase, m_LiftProbeTop, m_LiftProbeShuttle);
            return SkiRunGraphRules.LiftsDiffer(m_GraphLifts, m_GraphLiftBase, m_GraphLiftTop, m_GraphLiftShuttle, m_LiftProbe, m_LiftProbeBase,
                                                   m_LiftProbeTop, m_LiftProbeShuttle, GeoSameM);
        }

        /// <summary>The geometry half: the lifts, one GraphRun per spine (its shape and end height), SkiRunGraphRules.BuildGeometry, the
        /// top reach dropped (StartsAtTop again at the next CandidatesAt / CountAtTop). The open pass is owed.</summary>
        private void BuildGeometry()
        {
            m_GeoOwed = false;
            m_GeoWhy = null;
            m_GeoWhyMore = 0;
            m_GraphFrame = m_Frame;
            m_GeoTerrainEpoch = m_Catalog.TerrainEpoch;
            RefreshLifts();
            m_GraphLiftsRev = m_Riders.LiftsRevision;
            CollectLifts(m_GraphLifts, m_GraphLiftBase, m_GraphLiftTop, m_GraphLiftShuttle);

            m_GraphRuns.Clear();
            m_GraphSpines.Clear();
            for (int r = 0; r < m_RunList.Count; r++)
            {
                RunEntry run = m_RunList[r];
                foreach (Spine sp in run.Spines)
                {
                    sp.Graph = -1;
                    sp.Reach = true;
                    sp.Reachable = false;
                    if (sp.U.Pos == null || sp.U.Pos.Length < 2 || sp.Slice < 0)
                        continue;
                    int n = sp.U.Pos.Length;
                    TrailShape shape = sp.GraphShape;
                    if (shape == null)
                    {
                        shape = new TrailShape(n);
                        for (int k = 0; k < n; k++)
                        {
                            shape.Pos[k] = sp.U.Pos[k];
                            shape.Width[k] = 2f * sp.U.Half[k];
                        }
                        sp.GraphShape = shape;
                    }
                    sp.Graph = m_GraphRuns.Count;
                    m_GraphRuns.Add(new GraphRun
                    {
                        Shape = shape, EndY = HeightAt(sp.U.Pos[n - 1]), Band = run.Band, Bowl = run.Source == SourceBowl, Open = run.Open, Group = r,
                    });
                    m_GraphSpines.Add(sp);
                }
            }
            m_Geometry = SkiRunGraphRules.BuildGeometry(m_GraphRuns, m_GraphLifts, m_GeoMemo);
            m_GeoBuilds++;
            m_TopReach.Clear();   // the stations, the spines or the terrain moved: StartsAtTop again
            m_TopCache.Clear();
            OweOpenPass(null);
        }

        /// <summary>The open half, no distance test: each graph run's
        /// open flag and band from its run, SkiRunGraphRules.WithOpen, the closure, the lift side from the cached top reach, the top block
        /// (PublishTopBlocked), Reachable and the log line.</summary>
        private void OpenPass()
        {
            m_OpenOwed = false;
            m_OpenWhy = null;
            m_OpenWhyMore = 0;
            if (m_Geometry == null)
                return;
            for (int i = 0; i < m_GraphSpines.Count; i++)
            {
                RunEntry run = m_GraphSpines[i].Owner;
                m_GraphRuns[i].Open = run.Open;
                m_GraphRuns[i].Band = run.Band;
            }
            m_Graph = SkiRunGraphRules.WithOpen(m_Geometry, m_GraphRuns);
            m_GraphBuilds++;
            m_OpenPasses++;

            // Reach: the closure and the lift side (each top's runs, its top transfers, where each top leads). Reachable: from every lift
            // (each can get riders: the lodge intercept, the lift day's reroute, the lift's own line) through its top's runs and its top transfers,
            // down the Run exits, and on through the lift at a reachable run's end (SkiRunGraphRules.Reachable).
            for (int i = 0; i < m_GraphSpines.Count; i++)
                m_GraphSpines[i].Reach = m_Graph.ReachesLift[i];
            long tTop = System.Diagnostics.Stopwatch.GetTimestamp();
            m_TopRunScratch.Clear();
            for (int l = 0; l < m_GraphLifts.Count; l++)
            {
                var top = new List<int>();
                Entity ts = m_GraphLiftTop[l];
                if (ts != Entity.Null)
                    foreach (Candidate k in CandidatesAt(ts))
                        if (k.Spine.Graph >= 0)
                            top.Add(k.Spine.Graph);
                m_TopRunScratch.Add(top);
            }
            m_LiftGraph = SkiRunGraphRules.BuildLifts(m_GraphLifts, m_TopRunScratch, m_Graph, m_GraphRuns);
            PublishTopBlocked();
            m_LastTopMs = SkiFrameCost.Ms(tTop);
            bool[] reachable = SkiRunGraphRules.Reachable(m_Graph, m_LiftGraph, null, out _);
            m_GraphReachable = 0;
            for (int i = 0; i < m_GraphSpines.Count; i++)
            {
                m_GraphSpines[i].Reachable = reachable[i];
                if (reachable[i])
                    m_GraphReachable++;
            }
            RearmForks();   // a branch opened, closed or appeared: each skier's next fork from where it is
            LogGraph();
        }

        /// <summary>The lifts with no open terrain in reach of their top go to SkiRiderSystem, which stops boarding there
        /// (IsLiftClosedForRiders): runs in reach, at the top or over top transfers (SkiRunGraphRules.TopReachOf), every one closed (the
        /// player's Close, a hazard or the snow: the run's Open; HazardRules.TopBlocksBoarding). Without it a summit whose trails all
        /// closed keeps loading pointless laps. A transfer to a lift that takes nobody leads to no open terrain
        /// (SkiRiderSystem.LeadsOn). A tram is never top-blocked: it is a sightseeing ride. The
        /// loop gate never reads this list: carriers keep moving, empty.</summary>
        private void PublishTopBlocked()
        {
            m_TopBlockedScratch.Clear();
            m_TopWaitsScratch.Clear();
            m_TopOpensAtScratch.Clear();
            m_TopLitOpensAtScratch.Clear();
            m_TopUnlitScratch.Clear();
            m_TopOpenScratch.Clear();
            m_TopLitScratch.Clear();
            m_TopTallyScratch.Clear();
            m_LiftLeadsOn.Clear();
            for (int l = 0; l < m_GraphLifts.Count; l++)
            {
                var own = new TopTally();
                if (m_GraphLiftTop[l] != Entity.Null)
                    CountAtTop(m_GraphLiftTop[l], out own.Runs, out own.Open, out own.Timed, out own.Unlit, out own.OpensAt, out own.LitOpensAt);
                m_TopTallyScratch.Add(own);
                m_LiftLeadsOn.Add(m_Riders.LeadsOn(m_GraphLiftBase[l], m_GraphLiftTop[l]));
            }
            for (int l = 0; l < m_GraphLifts.Count; l++)
            {
                if (m_GraphLiftTop[l] == Entity.Null)
                    continue;
                TopTally reach = SkiRunGraphRules.TopReachOf(m_LiftGraph, l, m_TopTallyScratch, m_LiftLeadsOn);
                if (reach.Open > 0)
                    m_TopOpenScratch.Add(m_GraphLiftBase[l]);
                if (reach.Open > reach.Unlit)
                    m_TopLitScratch.Add(m_GraphLiftBase[l]);
                if (DaylightRules.TopUnlit(reach.Open, reach.Unlit, m_GraphLiftShuttle[l]))
                    m_TopUnlitScratch.Add(m_GraphLiftBase[l]);
                if (HazardRules.TopBlocksBoarding(reach.Runs, reach.Open, 0, m_GraphLiftShuttle[l]))
                {
                    m_TopBlockedScratch.Add(m_GraphLiftBase[l]);
                    // A top in reach has only timed morning Control closures: the line waits for the opening
                    if (HazardRules.TopWaitsForOpening(reach.Runs, reach.Open, reach.Timed, 0, m_GraphLiftShuttle[l]))
                    {
                        m_TopWaitsScratch.Add(m_GraphLiftBase[l]);
                        m_TopOpensAtScratch[m_GraphLiftBase[l]] = reach.OpensAt;
                        m_TopLitOpensAtScratch[m_GraphLiftBase[l]] = reach.LitOpensAt;
                    }
                }
            }
            m_Riders.SetTopOpensAt(m_TopOpensAtScratch, m_TopLitOpensAtScratch);
            m_Riders.SetTopBlocked(m_TopBlockedScratch, m_TopWaitsScratch);
            m_Riders.SetTopUnlit(m_TopUnlitScratch);
            m_Riders.SetTopOpen(m_TopOpenScratch, m_TopLitScratch);
        }

        private readonly HashSet<Entity> m_TopBlockedScratch = new HashSet<Entity>();
        private readonly HashSet<Entity> m_TopWaitsScratch = new HashSet<Entity>();
        private readonly Dictionary<Entity, uint> m_TopOpensAtScratch = new Dictionary<Entity, uint>(), m_TopLitOpensAtScratch = new Dictionary<Entity, uint>();   // of the waiting ones
        private readonly HashSet<Entity> m_TopUnlitScratch = new HashSet<Entity>();
        private readonly HashSet<Entity> m_TopOpenScratch = new HashSet<Entity>();   // tops with an open trail in reach (the ride down)
        private readonly HashSet<Entity> m_TopLitScratch = new HashSet<Entity>();    // tops with an open lit trail in reach, trams too
        private readonly List<TopTally> m_TopTallyScratch = new List<TopTally>();   // each graph lift's own top

        /// <summary>"Skiers [graph]" when the counts or the dead-end runs changed (not per rebuild).</summary>
        private void LogGraph()
        {
            RunGraph g = m_Graph;
            var nowhere = new List<string>();
            foreach (RunEntry run in m_RunList)
                if (EndOf(run) == RunEnd.Nowhere && nowhere.Count < 12)
                    nowhere.Add("\"" + run.Name + "\"");
            // the counts without their zero clauses (the head stays)
            string line = SkiLogLine.Compact($"{g.Ends} run ends from {m_RunList.Count} runs and {m_GraphLifts.Count} lifts", $"; {g.ToLift} at a lift, {g.ToRun} onto another run, " +
                          $"{g.RunOut} by a run-out to a lift, {g.Nowhere} lead nowhere; {g.Splits} branches where a run starts on another; " +
                          $"{SkiRunGraphRules.LiftShare(g):P0} lead back to a lift; " +
                          $"{m_GraphReachable} of {m_GraphSpines.Count} spines reachable from a lift top" +
                          (m_LiftGraph != null
                              ? $"; lift tops: {m_LiftGraph.TopRun} with a run, {m_LiftGraph.TopLift} only to another lift's line, {m_LiftGraph.TopNowhere} " +
                                $"lead nowhere; {m_LiftGraph.LinkCount} top transfers"
                              : "") +
                          (nowhere.Count > 0 ? $"; runs whose end leads nowhere (skiers go home there): {string.Join(", ", nowhere)}" : ""));
            if (line == m_GraphLine)
                return;
            m_GraphLine = line;
            LogAfterFrame($"Skiers [graph]: {line}");
        }

        /// <summary>Where a run's end leads, for the hub (RunLive.runEnd, RUN_END): Lift when one of its spines leads back to a lift,
        /// Nowhere when none does, Unknown with no graph, no spine or the skiers off. Main thread.</summary>
        public byte EndOf(Entity run)
        {
            if (!m_Armed || m_Disabled || m_Graph == null || !m_Runs.TryGetValue(run, out RunEntry entry))
                return (byte)RunEnd.Unknown;
            return (byte)EndOf(entry);
        }

        private RunEnd EndOf(RunEntry run)
        {
            bool any = false;
            foreach (Spine sp in run.Spines)
            {
                if (sp.Graph < 0)
                    continue;
                any = true;
                if (sp.Reach)
                    return RunEnd.Lift;
            }
            return any ? RunEnd.Nowhere : RunEnd.Unknown;
        }

        /// <summary>Where the top of the lift at this base station leads, for the hub (LiftRiderCount.topEnd, LIFT_TOP_END): Unknown
        /// with no graph, the skiers off, or no top. Main thread.</summary>
        public byte TopEndOf(Entity baseStation)
        {
            if (!m_Armed || m_Disabled || m_LiftGraph == null || baseStation == Entity.Null)
                return (byte)LiftTopEnd.Unknown;
            int l = m_GraphLiftBase.IndexOf(baseStation);
            return (byte)m_LiftGraph.EndOf(l);
        }

        // ================================================================ the top transfer

        private readonly List<Entity> m_XferBase = new List<Entity>();
        private readonly List<int> m_XferLift = new List<int>();
        private readonly List<sbyte> m_XferBand = new List<sbyte>();
        private readonly List<bool> m_XferHome = new List<bool>();
        private readonly List<bool> m_XferBusy = new List<bool>();
        // counters this load
        private int m_Transfers, m_TransferLine, m_TransferRefused, m_TransferReleased, m_TransferReplanned, m_TransferLate, m_TransferAdopted;

        private void ForgetTransfers()
        {
            m_XferBase.Clear();
            m_XferLift.Clear();
            m_XferBand.Clear();
            m_XferHome.Clear();
            m_XferBusy.Clear();
            m_Transfers = m_TransferLine = m_TransferRefused = m_TransferReleased = m_TransferReplanned = m_TransferLate = m_TransferAdopted = 0;
        }

        /// <summary>The transfers a skier at this top may take, nearest first (m_Xfer*): every link of a lift whose top this is, to a base
        /// whose lift takes riders now and is not closed for riders (SkiRiderSystem.TakesTransfer), within the skier's time (the lap via
        /// that lift: its line, its ride, a mean run from its top; SkiRunGraphRules.TransferInTime). Band = the easiest route home from the
        /// target's top; Busy = its line waits longer than its ride.</summary>
        private void GatherTransfers(Entity topStation, Entity creature, in SkiLine line)
        {
            m_XferBase.Clear();
            m_XferLift.Clear();
            m_XferBand.Clear();
            m_XferHome.Clear();
            m_XferBusy.Clear();
            if (m_LiftGraph == null || m_Graph == null)
                return;
            Entity citizen = CitizenOf(creature);
            bool hasDeadline = citizen != Entity.Null && EntityManager.HasComponent<Leisure>(citizen);
            uint deadline = hasDeadline ? EntityManager.GetComponentData<Leisure>(citizen).m_LastPossibleFrame : 0u;
            if (m_Riders.OutingSkierDeadline(creature, out uint outingDeadline))
            {
                hasDeadline = true;   // a sightseeing tourist skis to its stay (its day note), not to its Leisure
                deadline = outingDeadline;
            }
            uint now = m_Simulation.frameIndex;
            for (int a = 0; a < m_GraphLiftTop.Count; a++)
            {
                if (m_GraphLiftTop[a] != topStation)
                    continue;
                foreach (LiftLink k in m_LiftGraph.Links[a])
                {
                    Entity b = m_GraphLiftBase[k.Target];
                    if (m_XferBase.Contains(b) || !Live(b) || !m_Riders.TakesTransfer(b))
                        continue;
                    LiftNumbersAt(b, out float liftLen, out float speed, out float waitS);
                    if (m_Riders.CanStayUp(creature, topStation, b))
                        waitS = 0f;   // a mid station: it stays seated, past the line
                    if (!m_DevEndless &&
                        !SkiRunGraphRules.TransferInTime(now, deadline, hasDeadline,
                            SkiCarrierRules.LapBudgetFrames(waitS, liftLen, speed)))
                    {
                        m_TransferLate++;
                        continue;
                    }
                    m_XferBase.Add(b);
                    m_XferLift.Add(k.Target);
                    m_XferBand.Add(m_LiftGraph.HomeBand[k.Target]);
                    m_XferHome.Add(m_LiftGraph.HasHome[k.Target]);
                    m_XferBusy.Add(SkiRunGraphRules.LineBusy(waitS, speed > 0f ? liftLen / speed : 0f));
                }
            }
        }

        /// <summary>Starts a transfer: a carrier at the rider's composed pose (m_Host = the target's base station) facing the target's line
        /// gate, the rider system's HandOff (one Set), the state in PhaseTransfer. False when the handoff seated nobody (the carrier is deleted empty).</summary>
        private bool StartTransfer(Entity creature, Entity topStation, Entity targetBase, SkiLine line, int skill)
        {
            EntityManager em = EntityManager;
            Transform composed = SkiRiderSystem.Compose(em, creature);
            float2 from = composed.m_Position.xz;
            float2 gate = m_Riders.LineGateOf(targetBase).xz;
            float len = math.max(1f, math.distance(from, gate));
            float drop = HeightAt(from) - HeightAt(gate);
            float2 dir = math.normalizesafe(gate - from, new float2(0f, 1f));
            var pose = new Transform(composed.m_Position, quaternion.LookRotationSafe(new float3(dir.x, 0f, dir.y), math.up()));
            Entity carrier = CreateCarrier(targetBase, pose, skill);
            if (!m_Riders.HandOff(creature, carrier, float3.zero, SkiStance.ActivityFor(line.Board)))
            {
                em.AddComponent<Deleted>(carrier);   // empty: HandOff seated nobody on it
                return false;
            }
            var started = new CarrierState
            {
                Carrier = carrier, Body = creature, Run = Entity.Null, Base = targetBase, From = topStation,
                Gear = CreateGear(pose, line), Poles = CreatePoles(pose, line), Slice = -1, SpineId = 0, Skill = skill,
                Phase = PhaseTransfer, Decided = 1, S = 0f, CruiseMps = SkiCarrierRules.TransferCruiseMps(line.SpeedMps, drop, len),
                Path = new SkiPath { GlideFrom = from, OutTo = gate, OutLen = len },
                Line = line, LastPos = composed.m_Position, LastUp = math.up(), Prev1 = from, Prev2 = from,
                StepOffM = m_Riders.StepOffM(topStation, composed.m_Position),
            };
            NoteGlide(ref started, from, gate, true);   // hidden over a transfer that does not read
            m_States.Add(started);
            m_Started++;
            m_Transfers++;
            return true;
        }

        /// <summary>A transfer whose target base left mid-glide (bulldozed, a section redo that took the station): another route from the
        /// top it left (PickRoute over that top's runs; the skier glides from where it is to the run's entry, same carrier). False
        /// when the top is gone or offers no run: the caller releases the rider through the rider system's ladder at that top.</summary>
        private bool Replan(ref CarrierState c)
        {
            if (!Live(c.From) || !EntityManager.HasComponent<Transform>(c.From))
                return false;
            List<Candidate> list = LitRoutes(CandidatesAt(c.From), false);
            if (list.Count == 0)
                return false;
            uint hash = HashOf(c.Body);
            m_BandScratch.Clear();
            m_ReachScratch.Clear();
            foreach (Candidate k in list)
            {
                m_BandScratch.Add(k.Spine.Band);
                m_ReachScratch.Add(k.Spine.Reach);
            }
            RouteWeights(list, c.Skill, c.Body);   // the skill frozen at the handoff
            int pick = SkiRunGraphRules.PickRoute(SkiAbilityRules.TierOf(c.Skill), m_BandScratch, m_ReachScratch,
                                                  SkiAbilityRules.PickSeed(hash, m_Simulation.frameIndex, SaltReplan), m_RouteWeights);
            if (pick < 0)
                return false;
            NoteRun(c.Body, list[pick].Spine);
            MoveOnto(ref c, list[pick].Spine, list[pick].SEntry, true);   // m_Host moves to the run
            c.Base = Entity.Null;
            c.From = Entity.Null;
            c.CruiseMps = 0f;
            c.Hops = 0;
            return true;
        }

        /// <summary>A transfer state this frame (HandleEvents): its target base gone -> Replan, else the release at the top it left (with
        /// Delete all: at once); at the gate -> Finish (TakeIntoLine, else released at the target base). True when the state stays.</summary>
        private bool TransferEvents(ref CarrierState c, bool deleteAll)
        {
            if (!Live(c.Base))
            {
                if (!deleteAll && Replan(ref c))
                {
                    m_TransferReplanned++;
                    return true;
                }
                m_Riders.ReleaseFromCarrier(c.Body, c.Carrier, Live(c.From) ? c.From : Entity.Null, runEnds: !deleteAll);
                m_TransferReleased++;
                m_Home++;
                return false;
            }
            if ((c.Flags & FlagAtEnd) == 0)
                return true;
            return Finish(ref c);
        }

        // ================================================================ the bottom

        /// <summary>The bottom decision (see the file header). Sets Phase, Base and, for a chain, NextSpine / NextEntry. A family member
        /// goes through Decide (SkiCarrierSystem.Party.cs: the party's decision on this spine first).</summary>
        private void DecideOwn(ref CarrierState c)
        {
            c.Decided = 1;
            c.Flags &= unchecked((byte)~FlagNearEnd);
            if (!m_SpineById.TryGetValue(c.SpineId, out Spine sp) || sp.U.Pos == null)
            {
                c.Phase = PhaseHome;
                return;
            }
            sp.U.Sample(sp.Length, out float2 end, out _, out _);
            RunGraph g = m_Graph;
            int gi = g != null ? sp.Graph : -1;
            Entity bottom = Entity.Null;
            bool runOut = false;
            if (gi >= 0)
            {
                RunExit lift = g.First(gi, RunExitKind.LiftBase);
                if (lift.Kind == RunExitKind.None)
                {
                    lift = g.First(gi, RunExitKind.LiftRunOut);
                    runOut = lift.Kind != RunExitKind.None;
                }
                if (lift.Kind != RunExitKind.None && lift.Target < m_GraphLiftBase.Count && Live(m_GraphLiftBase[lift.Target]))
                    bottom = m_GraphLiftBase[lift.Target];
                else
                    runOut = false;
            }
            else
                bottom = NearestBase(end);   // no graph yet (the first frames of a load): the rule
            c.Base = bottom;
            // A day rider takes the bottom lift's line even when it is closed (the lift day reroutes it there); one whose lodge is gone
            // takes none and is released through the release ladder. Other skiers: only a lift that takes riders.
            bool accepts = bottom != Entity.Null && m_Riders.LapAtBottom(c.Body, bottom);
            bool hasDeadline = DeadlineOf(c.Body, out uint deadline);
            uint now = m_Simulation.frameIndex;
            bool patrolLap = PatrolAtEnd(c.Body, c.Run, bottom, accepts);   // the trail is swept; a lap only to an unswept trail
            BottomChoice choice = (m_DevEndless || patrolLap) && accepts
                ? BottomChoice.AnotherLap
                : SkiCarrierRules.LapFits(now, deadline, hasDeadline, accepts ? LapBudgetAt(bottom) : 0u, accepts);   // the last chair (LapFits)
            // the lift spread (SkiCarrierSystem.Spread.cs). With a lap possible, the run's own base competes with the other bases of its
            // base area and the runs toward other lifts; a bottom lift that refuses this skier leaves the other bases. False: as before.
            if (gi >= 0 && !patrolLap && (choice == BottomChoice.AnotherLap || (bottom != Entity.Null && !accepts && !runOut)) &&
                TrySpread(ref c, sp, gi, end, bottom, choice == BottomChoice.AnotherLap, hasDeadline, deadline, now))
                return;
            if (choice == BottomChoice.AnotherLap)
            {
                LeadOut(ref c, end, bottom, runOut, PhaseLeadOut);
                if (runOut)
                    c.Flags |= FlagRunOut;
                return;
            }
            bool timeLeft = m_DevEndless || (hasDeadline && unchecked((int)(deadline - now)) >= (long)SkiCarrierRules.HomeMarginFrames);
            bool directBase = bottom != Entity.Null && !runOut;
            if (runOut && !timeLeft)
            {
                LeadOut(ref c, end, bottom, true, PhaseHomeOut);   // the run-out is the way home
                return;
            }
            // Onto another run: with time left (from a base whose lift takes no lap, only towards another lift); with no time left and no
            // base here, only towards a lift (a base is where a skier goes home).
            if (gi >= 0 && c.Hops < SkiRunGraphRules.MaxHops && (timeLeft || !directBase))
            {
                int pick = PickExit(g, gi, c.Body, c.Skill, c.Hops, onlyReach: directBase || !timeLeft, mayDark: !directBase);
                if (pick >= 0)
                {
                    RunExit e = g.Exits[gi][pick];
                    c.Phase = PhaseChain;
                    c.NextSpine = m_GraphSpines[e.Target].Id;
                    c.NextEntry = e.EntryM;
                    return;
                }
            }
            if (runOut)
            {
                LeadOut(ref c, end, bottom, true, PhaseHomeOut);
                return;
            }
            c.Phase = PhaseHome;
            if (bottom == Entity.Null)
                m_DeadEnd++;   // the run's end leads nowhere: home at the nearest walk lane
        }

        /// <summary>The lead-out (a lap, or a run-out home) from the run's end to the line gate of <paramref name="bottom"/>.</summary>
        private void LeadOut(ref CarrierState c, float2 end, Entity bottom, bool runOut, byte phase)
        {
            float3 gate = m_Riders.LineGateOf(bottom);
            c.Path.OutTo = gate.xz;
            c.Path.OutLen = math.clamp(math.distance(end, gate.xz), 1f, (runOut ? SkiRunGraphRules.RunOutM : SkiCarrierRules.BottomReachM) + 20f);
            c.Phase = phase;
            c.Flags &= unchecked((byte)~FlagAtEnd);   // the finish moved on: ski the lead-out
        }

        /// <summary>The exit (index into Exits[gi]) a skier takes onto another run: SkiRunGraphRules.PickRoute over the Run exits (only those
        /// that lead back to a lift when <paramref name="onlyReach"/>), by the skier's frozen skill (weighted by ceiling x crowd x
        /// novelty) and a seed per hop and lap. A dark run is left out while a lit one leads on, and always without
        /// <paramref name="mayDark"/> (at a lift base the skier can go home). -1 when none.</summary>
        private int PickExit(RunGraph g, int gi, Entity body, int skill, int hops, bool onlyReach, bool mayDark)
        {
            SkiRunGraphRules.RunExitsOf(g, m_GraphRuns, gi, m_ExitScratch, m_BandScratch, m_ReachScratch);
            m_PickExit.Clear();
            m_PickBand.Clear();
            m_PickReach.Clear();
            bool lit = !mayDark;
            for (int i = 0; i < m_ExitScratch.Count && !lit && m_DarkPhase != DarkPhase.Day; i++)
            {
                Spine next = m_GraphSpines[g.Exits[gi][m_ExitScratch[i]].Target];
                lit = m_ReachScratch[i] && next.Slice >= 0 && next.Owner.Open && !IsDark(next);
            }
            for (int i = 0; i < m_ExitScratch.Count; i++)
            {
                if (onlyReach && !m_ReachScratch[i])
                    continue;
                Spine next = m_GraphSpines[g.Exits[gi][m_ExitScratch[i]].Target];
                if (next.Slice < 0 || !next.Owner.Open || !m_SpineById.ContainsKey(next.Id) || !DaylightRules.RouteAllowed(IsDark(next), lit))
                    continue;
                m_PickExit.Add(m_ExitScratch[i]);
                m_PickBand.Add(m_BandScratch[i]);
                m_PickReach.Add(m_ReachScratch[i]);
            }
            if (m_PickExit.Count == 0)
                return -1;
            uint hash = HashOf(body);
            m_WeightSpines.Clear();
            foreach (int x in m_PickExit)
                m_WeightSpines.Add(m_GraphSpines[g.Exits[gi][x].Target]);
            RouteWeights(m_WeightSpines, skill, body);
            int k = SkiRunGraphRules.PickRoute(SkiAbilityRules.TierOf(skill), m_PickBand, m_PickReach,
                                               SkiAbilityRules.PickSeed(hash, m_Simulation.frameIndex, SaltExit + (uint)hops), m_RouteWeights);
            return k < 0 ? -1 : m_PickExit[k];
        }

        /// <summary>At the finish: onto the next run (the same carrier: true), into the line, or home (released at the base, else at the
        /// nearest walk lane). False when the state ends.</summary>
        private bool Finish(ref CarrierState c)
        {
            NoteDayRun(c);   // the run just ended adds its drop to "vertical skied" (before a chain moves the state on)
            switch (c.Phase)
            {
                case PhaseChain:
                    bool fork = (c.Flags & FlagForkTurn) != 0;
                    if (m_SpineById.TryGetValue(c.NextSpine, out Spine next) && next.Slice >= 0 && next.Owner.Open && Live(next.Run))
                    {
                        NoteRun(c.Body, next, remember: false);   // picks by band (the novelty memory keeps the top pick)
                        MoveOnto(ref c, next, c.NextEntry, true, fork);
                        c.Hops++;
                        c.Base = Entity.Null;
                        if (fork)
                            m_ForkBranched++;
                        else
                            m_Chained++;
                        return true;
                    }
                    if (fork && UndoForkTurn(ref c))
                        return true;   // the branch closed or changed under it: it skis on down its run
                    break;   // the next run changed or closed under it: home here
                case PhaseLeadOut:
                    if (m_Riders.TakeIntoLine(c.Body, c.Carrier, c.Base))
                    {
                        m_Laps++;
                        if ((c.Flags & FlagRunOut) != 0)
                            m_RunOutLap++;
                        return false;
                    }
                    m_LineFail++;
                    break;
                case PhaseHomeOut:
                    m_RunOutHome++;
                    break;
                case PhaseTransfer:
                    // into the other lift's line. Refused (a non-day skier at a lift that closed or lost power mid-glide, a day skier
                    // whose lodge is gone, the lift's loop gone): released at that base's walk lanes, like a refused lead-out.
                    if (m_Riders.TakeIntoLine(c.Body, c.Carrier, c.Base))
                    {
                        m_TransferLine++;
                        return false;
                    }
                    m_TransferRefused++;
                    break;
            }
            NotePractice(c.Body);   // the skier's day on the hill is done: one practice day (applied after the events)
            if (PartyHome(ref c))
            {
                m_Home++;
                return false;   // it waits in its base's corral and goes home with its party
            }
            if (c.Base != Entity.Null && m_Riders.TakeIntoLineWalkHome(c.Body, c.Carrier, c.Base))
            {
                m_Home++;
                return false;   // from its base's corral it walks the route home (the next line pass), else released there
            }
            m_Riders.ReleaseFromCarrier(c.Body, c.Carrier, c.Base, runEnds: true);
            m_Home++;
            return false;
        }

        // ================================================================ the forks

        private readonly List<int> m_ForkExit = new List<int>();
        // counters this load: forks decided, branches taken (decided and skied onto), stays, forks too close to turn smoothly, turns undone
        private int m_Forks, m_ForkTurns, m_ForkBranched, m_ForkStays, m_ForkLate, m_ForkUndone;

        /// <summary>Arms the first fork of the skier's spine past arc <paramref name="fromS"/> (SkiRunGraphRules.NextFork): the job raises
        /// FlagFork ForkLeadM before it. A fork already that close (a skier put mid-run by a re-projection, a load or a new graph) is passed
        /// by: turning there would bend the line in a jump. A skier still gliding in may take any fork ahead; with <paramref
        /// name="decideNow"/> one already in reach is decided at once (before the job moves the skier on its new path). Patrollers sweep
        /// their trail to its end: no forks.</summary>
        private void ArmFork(ref CarrierState c, Spine sp, float fromS, bool decideNow)
        {
            c.ForkAt = c.ForkFlagS = 0f;
            c.Flags &= unchecked((byte)~FlagFork);
            RunGraph g = m_Graph;
            if (g == null || sp == null || sp.Graph < 0 || g.Splits == 0 || c.Phase != PhaseSki || c.Decided != 0)
                return;
            SkiPatrolSweepSystem patrol = SkiPatrolSweepSystem.Current;
            if (patrol != null && patrol.IsOnPatrol(c.Body))
                return;
            float lead = SkiCarrierRules.ForkLeadM(c.Line);
            bool gliding = c.S < c.Path.SStart;
            for (float at = SkiRunGraphRules.NextFork(g, sp.Graph, fromS); at > 0f;
                 at = SkiRunGraphRules.NextFork(g, sp.Graph, at + SkiRunGraphRules.ForkClusterM))
            {
                if (gliding || at - lead > c.S)
                {
                    c.ForkAt = at;
                    c.ForkFlagS = at - lead;
                    break;
                }
                m_ForkLate++;
            }
            if (decideNow && c.ForkAt > 0f && c.S >= c.ForkFlagS)
                DecideFork(ref c, sp);
        }

        /// <summary>Where a skier starting <paramref name="sp"/> at a lift top looks for forks: past its entry, and past every fork whose
        /// branch the top itself offered (<paramref name="top"/>): the top pick already chose between them.</summary>
        private float TopForkFrom(Spine sp, float entryS, List<Candidate> top)
        {
            float from = entryS;
            RunGraph g = m_Graph;
            if (g == null || sp.Graph < 0 || g.Splits == 0)
                return from;
            foreach (RunExit e in g.Exits[sp.Graph])
            {
                if (e.Kind != RunExitKind.Split || e.LeaveM <= from)
                    continue;
                Spine branch = m_GraphSpines[e.Target];
                foreach (Candidate k in top)
                    if (k.Spine == branch)
                    {
                        from = e.LeaveM + SkiRunGraphRules.ForkClusterM;   // that fork and its cluster
                        break;
                    }
            }
            return from;
        }

        /// <summary>The one decision at the fork at ForkAt (HandleEvents on FlagFork, or ArmFork): stay, or leave the run there for a branch
        /// (ChooseFork). A turn ends the path at the fork (SkiCarrierRules.LeaveAt: no slow-down) and sets PhaseChain to the branch's entry,
        /// decided, so the end of the run is never asked; Finish moves the skier onto the branch. A stay arms the next fork.</summary>
        private void DecideFork(ref CarrierState c, Spine sp)
        {
            float at = c.ForkAt;
            c.ForkAt = c.ForkFlagS = 0f;
            c.Flags &= unchecked((byte)~FlagFork);
            RunGraph g = m_Graph;
            if (g == null || sp.Graph < 0 || at <= 0f || c.Phase != PhaseSki || c.Decided != 0)
                return;
            m_Forks++;
            int turn = c.Hops < SkiRunGraphRules.MaxHops ? ChooseFork(c, sp, g, at) : -1;
            if (turn < 0)
            {
                m_ForkStays++;
                ArmFork(ref c, sp, at + SkiRunGraphRules.ForkClusterM, false);
                return;
            }
            RunExit e = g.Exits[sp.Graph][turn];
            c.Path = SkiCarrierRules.LeaveAt(c.Path, e.LeaveM);
            c.Phase = PhaseChain;
            c.NextSpine = m_GraphSpines[e.Target].Id;
            c.NextEntry = e.EntryM;
            c.Base = Entity.Null;
            c.Decided = 1;
            c.Flags = (byte)((c.Flags | FlagForkTurn) & ~FlagNearEnd);
            m_ForkTurns++;
        }

        /// <summary>The branch a skier takes at the fork at <paramref name="at"/>: an index into the spine's exits, -1 = stay. The candidates
        /// are the run itself (its band; it leads to a lift when its end or a later fork does, SkiRunGraphRules.StayReaches) and each open
        /// branch of the fork, picked like a top pick: SkiRunGraphRules.PickFork by the skier's frozen skill, weighted by RouteWeight and
        /// the lift factor of the lift each one leads to. A party member takes the party's choice at this fork (SkiPartyRules.CacheHit).</summary>
        private int ChooseFork(in CarrierState c, Spine sp, RunGraph g, float at)
        {
            SkiRunGraphRules.ForkOptions(g, sp.Graph, at, m_ForkExit);
            // a dark branch only when neither this run nor a lit branch leads on
            bool lit = m_DarkPhase == DarkPhase.Day || SkiRunGraphRules.StayReaches(g, sp.Graph, at);
            for (int i = 0; i < m_ForkExit.Count && !lit; i++)
            {
                int target = g.Exits[sp.Graph][m_ForkExit[i]].Target;
                lit = g.ReachesLift[target] && m_GraphSpines[target].Owner.Open && !IsDark(m_GraphSpines[target]);
            }
            for (int i = m_ForkExit.Count - 1; i >= 0; i--)
            {
                Spine next = m_GraphSpines[g.Exits[sp.Graph][m_ForkExit[i]].Target];
                if (next.Slice < 0 || !next.Owner.Open || !m_SpineById.ContainsKey(next.Id) || !DaylightRules.RouteAllowed(IsDark(next), lit))
                    m_ForkExit.RemoveAt(i);
            }
            if (m_ForkExit.Count == 0)
                return -1;
            int party = m_Riders.PartyOf(c.Body);
            if (party != 0 && TryPartyFork(party, c.SpineId, at, out int cachedSpine))
            {
                if (cachedSpine == 0)
                    return -1;
                foreach (int x in m_ForkExit)
                    if (m_GraphSpines[g.Exits[sp.Graph][x].Target].Id == cachedSpine)
                        return x;
            }
            m_BandScratch.Clear();
            m_ReachScratch.Clear();
            m_RouteWeights.Clear();
            m_LastRun.TryGetValue(c.Body, out Entity last);
            m_BandScratch.Add(sp.Band);
            m_ReachScratch.Add(SkiRunGraphRules.StayReaches(g, sp.Graph, at));
            m_RouteWeights.Add(SkiAbilityRules.RouteWeight(c.Skill, sp.Band, LoadOf(sp), false) *
                               LiftFactorOf(c.Body, SkiLiftSpreadRules.LeadLift(g, sp.Graph)));
            foreach (int x in m_ForkExit)
            {
                int target = g.Exits[sp.Graph][x].Target;
                Spine next = m_GraphSpines[target];
                m_BandScratch.Add(next.Band);
                m_ReachScratch.Add(g.ReachesLift[target]);
                m_RouteWeights.Add(SkiAbilityRules.RouteWeight(c.Skill, next.Band, LoadOf(next), last != Entity.Null && next.Run == last) *
                                   LiftFactorOf(c.Body, SkiLiftSpreadRules.LeadLift(g, target)));
            }
            uint seed = SkiAbilityRules.PickSeed(HashOf(c.Body), m_Simulation.frameIndex, math.hash(new uint2(SaltFork, (uint)at)));
            int k = SkiRunGraphRules.PickFork(SkiAbilityRules.TierOf(c.Skill), m_BandScratch, m_ReachScratch, seed, m_RouteWeights);
            int pick = k <= 0 ? -1 : m_ForkExit[k - 1];
            if (party != 0)
                NotePartyFork(party, c.SpineId, at, pick < 0 ? 0 : m_GraphSpines[g.Exits[sp.Graph][pick].Target].Id);
            return pick;
        }

        /// <summary>A fork turn whose branch closed or changed before the skier left: the path runs to the run's end again and the next fork
        /// is armed. False when the spine is gone (the caller's home rule).</summary>
        private bool UndoForkTurn(ref CarrierState c)
        {
            if (!m_SpineById.TryGetValue(c.SpineId, out Spine sp) || sp.U.Pos == null)
                return false;
            c.Path.SEnd = sp.Length;
            c.Path.Through = (byte)(c.Path.Through & ~SkiCarrierRules.ThroughOut);
            c.Phase = PhaseSki;
            c.Decided = 0;
            c.Flags &= unchecked((byte)~(FlagForkTurn | FlagNearEnd | FlagAtEnd));
            m_ForkUndone++;
            ArmFork(ref c, sp, c.S, false);
            return true;
        }

        /// <summary>After an open pass: every skier on a run (not yet decided at its end) arms its next fork again from where it is (a branch
        /// opened, closed or a new one was drawn). A pending turn is left as it is (Finish undoes it when the branch is gone).</summary>
        private void RearmForks()
        {
            if (m_Graph == null || !m_Allocated)
                return;
            bool forks = m_Graph.Splits > 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if ((!forks && c.ForkAt <= 0f) || c.Phase != PhaseSki || c.Decided != 0 || c.Slice < 0 ||
                    !m_SpineById.TryGetValue(c.SpineId, out Spine sp))
                    continue;
                // only forks still far enough ahead (a fork the skier already passed by or stayed at is not offered again)
                float from = c.S < c.Path.SStart ? c.Path.SStart : c.S + SkiCarrierRules.ForkLeadM(c.Line);
                ArmFork(ref c, sp, from, false);
                m_States[i] = c;
            }
        }

        // ================================================================ the seam and the traffic

        /// <summary>TrailSystem.ReleaseRidersOn (delete, Delete all, the sign cascade, Undo conversion, a cut or join): the log line. Nothing
        /// else is needed here: a deleted trail drops at the next frame (SyncSpines, Live) and its skiers move to the run they stand on, else
        /// the run-gone rule (HandleEvents); a cut trail stays and re-projects. The carriers keep their riders: a trail's Deleted tag never
        /// touches a carrier. Main thread.</summary>
        internal void NoteTrailsLeaving(NativeArray<Entity> trails, string source)
        {
            if (!m_Armed || m_Disabled || !trails.IsCreated || trails.Length == 0)
                return;
            m_Job.Complete();
            int skiers = 0;
            for (int t = 0; t < trails.Length; t++)
                for (int i = 0; i < m_States.Length; i++)
                    if (m_States[i].Run == trails[t])
                        skiers++;
            if (skiers > 0)
                Mod.Log.Info($"Skiers [run]: {skiers} skiers on {trails.Length} trails that change or leave ({source}): they stay on their carriers " +
                             "and move to the run they stand on, else into the bottom lift's line or home");
        }

        /// <summary>A trail spine's segments (TrailSnowRules' count over the trail's own length) and each segment's comfortable skiers
        /// (SkiRunGraphRules.SegmentCapacity of its plan area: the trail width at the segment's middle x its length).</summary>
        private void SetSegments(Spine sp, TrailShape shape, int stepCm)
        {
            float[] arc = TrailRules.Arc(shape.Pos);
            float len = arc[arc.Length - 1];
            int n = TrailSnowRules.SegmentCount(len, stepCm);
            float step = len / n;
            sp.TrailLengthM = len;
            sp.Segments = n;
            sp.SegCapacity = new float[n];
            sp.Acc = new double[n];
            sp.AccFrames = 0.0;
            for (int k = 0; k < n; k++)
            {
                float mid = (k + 0.5f) * step;
                int i = TrailRules.SegmentAt(arc, mid);
                float seg = arc[i + 1] - arc[i];
                float t = seg > 1e-4f ? math.saturate((mid - arc[i]) / seg) : 0f;
                float width = math.lerp(shape.Width[i], shape.Width[i + 1], t);
                sp.SegCapacity[k] = SkiRunGraphRules.SegmentCapacity(sp.Owner.Band, sp.Owner.Features, width * step);
            }
        }

        /// <summary>Skier-frames per trail segment, weighted by the simulation frames since the last sample (the job is complete).</summary>
        private void SampleTraffic()
        {
            if (m_Frame % TrafficSampleFrames != 0)
                return;
            uint now = m_Simulation.frameIndex;
            if (!m_TrafficClock)
            {
                m_TrafficClock = true;
                m_TrafficSampleAt = m_TrafficPushAt = now;
                return;
            }
            uint dt = unchecked(now - m_TrafficSampleAt);
            m_TrafficSampleAt = now;
            if (dt == 0 || dt > TrafficMaxGapFrames)
                return;
            foreach (Spine sp in m_Spines)
                if (sp.Segments > 0)
                    sp.AccFrames += dt;
            for (int i = 0; i < m_States.Length; i++)
            {
                ref CarrierState c = ref m_States.ElementAt(i);
                if (c.S < c.Path.SStart || c.S > c.Path.SEnd || c.Rest.Stands(c.S) || !m_SpineById.TryGetValue(c.SpineId, out Spine sp) || sp.Segments <= 0)
                    continue;
                sp.Acc[SkiRunGraphRules.TrailSegmentOf(c.S, sp.Length, sp.Reversed, sp.TrailLengthM, sp.Segments)] += dt;
            }
        }

        /// <summary>Every TrafficPushFrames: the measured load of every reachable trail to TrailSnowSystem (null for a trail that left or
        /// that no skier can reach any more). Nothing before the first skier of the load: T3's estimate stands.</summary>
        private void PushTraffic()
        {
            if (!m_TrafficClock)
                return;
            uint now = m_Simulation.frameIndex;
            if (unchecked(now - m_TrafficPushAt) < TrafficPushFrames)
                return;
            m_TrafficPushAt = now;
            foreach (Entity gone in m_TrafficGone)
            {
                m_TrailSnow.SetTraffic(gone, null);
                m_TrafficPushed.Remove(gone);
            }
            m_TrafficGone.Clear();
            if (m_Started + m_Adopted == 0)
                return;
            foreach (RunEntry run in m_RunList)
            {
                if (run.Source != SourceTrail || run.Spines.Count != 1)
                    continue;
                Spine sp = run.Spines[0];
                if (!sp.Reachable || sp.Segments <= 0)
                {
                    if (m_TrafficPushed.Remove(run.Run))
                        m_TrailSnow.SetTraffic(run.Run, null);
                    continue;
                }
                if (!(sp.AccFrames > 0.0))
                    continue;
                var load = new float[sp.Segments];
                bool smooth = sp.Load != null && sp.Load.Length == sp.Segments;
                for (int k = 0; k < sp.Segments; k++)
                {
                    float window = SkiRunGraphRules.Load(sp.Acc[k], sp.AccFrames, sp.SegCapacity[k]);
                    load[k] = smooth ? 0.5f * (sp.Load[k] + window) : window;
                    sp.Acc[k] = 0.0;
                }
                sp.AccFrames = 0.0;
                sp.Load = load;
                m_TrailSnow.SetTraffic(run.Run, load);
                m_TrafficPushed.Add(run.Run);
            }
            m_TrafficPushes++;
        }

        /// <summary>The skiers stop for the load (an exception): every trail gets T3's estimate back. Never throws.</summary>
        private void DropTraffic()
        {
            try
            {
                foreach (Entity e in m_TrafficPushed)
                    m_TrailSnow.SetTraffic(e, null);
                m_TrafficPushed.Clear();
            }
            catch (Exception)
            {
                // the next load starts from the estimate
            }
        }

        // ================================================================ dev

        /// <summary>Dev (bridge op skier "graph"): the counts, the shares, the graph counters and one row per spine (its exits as L = lift base,
        /// O = run-out, R = run, S = a branch with its fork arc: S target:leave@entry, with the target index and the entry arc).</summary>
        public string DevGraph()
        {
            m_Job.Complete();
            var sb = new StringBuilder();
            RunGraph g = m_Graph;
            sb.Append("{\"built\":").Append(g != null ? "true" : "false").Append(",\"builds\":").Append(m_GraphBuilds)
              .Append(",\"lifts\":").Append(m_GraphLifts.Count).Append(",\"runs\":").Append(m_RunList.Count).Append(",\"spines\":").Append(m_GraphSpines.Count)
              .Append(",\"reachable\":").Append(m_GraphReachable).Append(",\"geoBuilds\":").Append(m_GeoBuilds).Append(",\"openPasses\":").Append(m_OpenPasses)
              .Append(",\"geoSkips\":").Append(m_GeoSkips)
              .Append(FormattableString.Invariant($",\"geoMaxMs\":{m_GeoMaxMs:F2},\"openMaxMs\":{m_OpenMaxMs:F2}"));
            if (g != null)
                sb.Append(",\"ends\":").Append(g.Ends).Append(",\"toLift\":").Append(g.ToLift).Append(",\"toRun\":").Append(g.ToRun)
                  .Append(",\"runOut\":").Append(g.RunOut).Append(",\"nowhere\":").Append(g.Nowhere).Append(",\"splits\":").Append(g.Splits)
                  .Append(FormattableString.Invariant($",\"reachShare\":{SkiRunGraphRules.ReachShare(g):F3},\"liftShare\":{SkiRunGraphRules.LiftShare(g):F3}"));
            sb.Append(",\"deadEnd\":").Append(m_DeadEnd).Append(",\"runOutHome\":").Append(m_RunOutHome).Append(",\"chained\":").Append(m_Chained)
              .Append(",\"runOutLap\":").Append(m_RunOutLap).Append(",\"rehosted\":").Append(m_Rehosted).Append(",\"trafficPushes\":").Append(m_TrafficPushes)
              .Append(",\"trafficTrails\":").Append(m_TrafficPushed.Count)
              .Append(",\"forks\":").Append(m_Forks).Append(",\"forkTurns\":").Append(m_ForkTurns).Append(",\"forkBranched\":").Append(m_ForkBranched)
              .Append(",\"forkStays\":").Append(m_ForkStays).Append(",\"forkLate\":").Append(m_ForkLate).Append(",\"forkUndone\":").Append(m_ForkUndone)
              .Append(",\"spineRows\":[");
            for (int i = 0; i < m_GraphSpines.Count; i++)
            {
                Spine sp = m_GraphSpines[i];
                GraphRun gr = m_GraphRuns[i];
                if (i > 0)
                    sb.Append(',');
                sb.Append("{\"i\":").Append(i).Append(",\"run\":\"").Append((sp.Name ?? "").Replace("\"", "'")).Append("\",\"line\":").Append(sp.Line)
                  .Append(",\"src\":").Append(sp.Owner.Source).Append(",\"band\":").Append(sp.Band).Append(",\"open\":").Append(sp.Owner.Open ? "true" : "false")
                  .Append(FormattableString.Invariant($",\"len\":{sp.Length:F0},\"endY\":{gr.EndY:F1}"))
                  .Append(",\"reach\":").Append(sp.Reach ? "true" : "false").Append(",\"reachable\":").Append(sp.Reachable ? "true" : "false")
                  .Append(",\"exits\":\"");
                if (g != null)
                {
                    bool first = true;
                    foreach (RunExit e in g.Exits[i])
                    {
                        if (!first)
                            sb.Append(' ');
                        first = false;
                        char kind = e.Kind == RunExitKind.LiftBase ? 'L' : e.Kind == RunExitKind.LiftRunOut ? 'O' : e.Kind == RunExitKind.Split ? 'S' : 'R';
                        sb.Append(kind).Append(e.Target.ToString(CultureInfo.InvariantCulture));
                        if (e.Kind == RunExitKind.Split)
                            sb.Append(':').Append(e.LeaveM.ToString("F0", CultureInfo.InvariantCulture));
                        if (e.Kind == RunExitKind.Run || e.Kind == RunExitKind.Split)
                            sb.Append('@').Append(e.EntryM.ToString("F0", CultureInfo.InvariantCulture));
                    }
                }
                sb.Append("\"}");
            }
            sb.Append(']');
            // one row per lift: where its top leads (1 run, 2 only another lift, 3 nowhere), its top runs, its transfers (target @ m)
            // and the easiest band home from its top (-9 = none)
            LiftGraph lg = m_LiftGraph;
            if (lg != null)
            {
                sb.Append(",\"tops\":").Append(lg.Tops).Append(",\"topRun\":").Append(lg.TopRun).Append(",\"topLift\":").Append(lg.TopLift)
                  .Append(",\"topNowhere\":").Append(lg.TopNowhere).Append(",\"links\":").Append(lg.LinkCount).Append(",\"liftRows\":[");
                for (int l = 0; l < lg.Links.Length; l++)
                {
                    if (l > 0)
                        sb.Append(',');
                    sb.Append("{\"i\":").Append(l).Append(",\"base\":").Append(m_GraphLiftBase[l].Index).Append(",\"topEnd\":").Append((int)lg.TopEnd[l])
                      .Append(",\"topRuns\":").Append(lg.TopRuns[l].Count).Append(",\"home\":").Append(lg.HasHome[l] ? lg.HomeBand[l] : -9).Append(",\"links\":\"");
                    for (int k = 0; k < lg.Links[l].Count; k++)
                    {
                        if (k > 0)
                            sb.Append(' ');
                        sb.Append(lg.Links[l][k].Target.ToString(CultureInfo.InvariantCulture)).Append('@')
                          .Append(lg.Links[l][k].DistanceM.ToString("F0", CultureInfo.InvariantCulture));
                    }
                    sb.Append("\"}");
                }
                sb.Append(']');
            }
            sb.Append('}');
            return sb.ToString();
        }
    }
}
