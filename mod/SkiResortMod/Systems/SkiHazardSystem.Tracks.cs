// Mountain hazards, debris on tracks and paths. The pure rules are HazardWorldRules.cs ("Tracks", "Paths"); this
// partial applies them from the road scan (RoadDebrisFor: one scan per slide) and the expiry check.
//   Tracks     every train or tram edge (Edge + Curve + SubLane + Composition, TrainTrack or TramTrack, not a road) whose curve samples
//              lie in the slide's snow, with the road rule's tunnel, snow-shed and bridge tests; and the tram lanes of a road edge that gets debris.
//              Each edge track lane (TrackLane) runs at HazardWorldRules.TrackSpeedAfterSlide: half the composition speed
//              (TrackComposition, RoadComposition on a tram road). Nothing else: no Updated, no PathfindUpdated (no reroute, no line
//              warning, no train stuck; trains read TrackLane.m_SpeedLimit each step, VehicleUtils.cs:708-717). Node lanes untouched.
//   Fallback   vanilla has no track crew: RoadFallbackHours after the slide the resort's crew puts each lane back (TrackRestore: only a
//              lane still at our half speed). An edge deleted meanwhile drops.
//   Load sweep TrackLane is saved by vanilla (Game.Net/TrackLane.cs:6-36): a save made mid-debris keeps the half speed. The first update
//              after a load puts every edge track lane at exactly half its composition speed back to full (TrackSweep), retried while
//              compositions are not resolved yet (Composition is not saved, IEmptySerializable). One "Hazard [load]" line.
//              Residue: a player who removes the mod keeps the half speed on those lanes until the edge is rebuilt.
//   Paths      a pedestrian path edge (composition with PathwayComposition) in the snow (tunnels, sheds and bridges spared, as above):
//              logged and counted only. No vanilla lever slows
//              walkers (HumanNavigationSystem.cs:700-781); the debris look is the slide's own deposit.
// Saved: nothing of ours (the speed is vanilla's TrackLane field; the list and the timers are memory only).

using System.Collections.Generic;
using System.Text;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrackLane = Game.Net.TrackLane;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private struct TrackDebris
        {
            public Entity Trail;
            public Entity[] Lanes;
            public float[] Before;
            public float Full;
            public int FallbackFrame;
        }

        private const int TrackSweepTries = 64;

        private EntityQuery m_TrackQuery, m_PathQuery, m_TrackLaneEdgeQuery;
        private readonly Dictionary<Entity, TrackDebris> m_TrackDebris = new Dictionary<Entity, TrackDebris>();
        private bool m_TrackSwept;
        private int m_TrackSweepTries;
        private int m_TracksHit, m_TracksTunnel, m_TracksShed, m_TracksBridge, m_TramRoads, m_TracksFallback, m_TracksVanilla, m_PathsHit, m_PathsShed,
                    m_PathsBridge, m_Swept;

        private void CreateTracks()
        {
            m_TrackQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Game.Net.SubLane>(),
                              ComponentType.ReadOnly<Composition>() },
                Any = new[] { ComponentType.ReadOnly<TrainTrack>(), ComponentType.ReadOnly<TramTrack>() },
                None = new[] { ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_PathQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Composition>() },
                None = new[] { ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<TrainTrack>(), ComponentType.ReadOnly<TramTrack>(),
                               ComponentType.ReadOnly<SubwayTrack>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            // the load sweep: every edge that may own a track lane (train, tram, and roads: a tram road edge carries no TramTrack, only
            // TrackPrefab adds it, TrackPrefab.cs:72)
            m_TrackLaneEdgeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Game.Net.SubLane>(), ComponentType.ReadOnly<Composition>() },
                Any = new[] { ComponentType.ReadOnly<TrainTrack>(), ComponentType.ReadOnly<TramTrack>(), ComponentType.ReadOnly<Road>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        private void ResetTracks()
        {
            DropSweepJob();
            m_TrackDebris.Clear();
            m_TrackSwept = false;
            m_TrackSweepTries = 0;
            m_TracksHit = m_TracksTunnel = m_TracksShed = m_TracksBridge = m_TramRoads = m_TracksFallback = m_TracksVanilla = m_PathsHit = m_PathsShed =
                m_PathsBridge = m_Swept = 0;
        }

        /// <summary>The composition speed of an edge: TrackComposition (a track) or RoadComposition (a tram road). False while the
        /// composition is not resolved (after a load).</summary>
        private bool CompositionSpeed(Entity edge, out float speed)
        {
            speed = 0f;
            if (!EntityManager.TryGetComponent(edge, out Composition comp) || comp.m_Edge == Entity.Null)
                return false;
            if (EntityManager.TryGetComponent(comp.m_Edge, out TrackComposition tc))
                speed = tc.m_SpeedLimit;
            else if (EntityManager.TryGetComponent(comp.m_Edge, out RoadComposition rc))
                speed = rc.m_SpeedLimit;
            return speed > 0f;
        }

        /// <summary>Slide: the train / tram edges and the path edges in the snow (the road scan's sample, tunnel and shed tests). True = trains are slowed.</summary>
        private bool TrackDebrisFor(Entity trail, in TrailMemo m, float2 lo, float2 hi, int fallback, float3[] samples, bool[] inSnow, float[] ground,
                                    List<ShedBand> sheds, List<int> onGround, DeckReach decks, BridgeTally bridges)
        {
            bool slowed = false;
            using (NativeArray<Entity> edges = EdgesIn(m_TrackQuery, out NativeArray<Curve> curves))
            using (curves)
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    RoadEdgeFate fate = FateOf(edges[i], curves[i].m_Bezier, m, lo, hi, samples, inSnow, ground, sheds, onGround, decks, out float deck, out bool deckHit);
                    if (fate == RoadEdgeFate.Miss)
                        continue;
                    Entity edge = edges[i];
                    if (fate == RoadEdgeFate.Bridge)
                    {
                        m_TracksBridge++;
                        bridges.Note(edge, deck, SnowShedRules.HostTrack);
                        continue;
                    }
                    if (fate == RoadEdgeFate.Tunnel)
                    {
                        m_TracksTunnel++;
                        Mod.Log.Info($"Hazard [track] edge {edge.Index}:{edge.Version} under the avalanche on \"{NameOf(trail)}\" is a tunnel: no debris");
                        continue;
                    }
                    if (fate == RoadEdgeFate.Shed)
                    {
                        m_TracksShed++;
                        Mod.Log.Info($"Hazard [track] edge {edge.Index}:{edge.Version} under the avalanche on \"{NameOf(trail)}\" is covered by a snow shed: no debris");
                        continue;
                    }
                    if (deckHit)
                    {
                        bridges.NoteHit(edge, SnowShedRules.HostTrack);
                        FindDeck(edge, SnowShedRules.HostTrack, samples, inSnow, onGround);
                    }
                    slowed |= SlowTrackLanes(edge, trail, fallback, "track");
                }
            }
            int pathEdges = 0;   // one "Hazard [path]" line per slide, not one per path edge
            Entity firstPath = Entity.Null;
            using (NativeArray<Entity> edges = EdgesIn(m_PathQuery, out NativeArray<Curve> curves))
            using (curves)
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    Entity edge = edges[i];
                    if (!EntityManager.TryGetComponent(edge, out Composition comp) || comp.m_Edge == Entity.Null ||
                        !EntityManager.HasComponent<PathwayComposition>(comp.m_Edge))
                        continue;   // not a pedestrian path (a fence, a shed net, a power line ...)
                    RoadEdgeFate fate = FateOf(edge, curves[i].m_Bezier, m, lo, hi, samples, inSnow, ground, sheds, onGround, decks, out float deck, out bool deckHit);
                    if (fate == RoadEdgeFate.Miss || fate == RoadEdgeFate.Tunnel)
                        continue;
                    if (fate == RoadEdgeFate.Bridge)
                    {
                        m_PathsBridge++;
                        bridges.Note(edge, deck, SnowShedRules.HostPath);
                        continue;
                    }
                    if (fate == RoadEdgeFate.Shed)
                    {
                        m_PathsShed++;
                        continue;
                    }
                    if (deckHit)
                    {
                        bridges.NoteHit(edge, SnowShedRules.HostPath);
                        FindDeck(edge, SnowShedRules.HostPath, samples, inSnow, onGround);
                    }
                    m_PathsHit++;
                    if (pathEdges++ == 0)
                        firstPath = edge;
                }
            }
            if (pathEdges > 0)
                Mod.Log.Info($"Hazard [path] the avalanche on \"{NameOf(trail)}\" left debris on {pathEdges} path edge(s), the first " +
                             $"{firstPath.Index}:{firstPath.Version} (a look only: walkers keep their speed)");
            return slowed;
        }

        /// <summary>The road rule's edge test: the control-point box against the slide's box, the samples in the snow, the bridge
        /// samples (the terrain under them), the sheds over them, the tunnel. <paramref name="deck"/>: the lowest bridge sample's height
        /// over the terrain (NaN: none). <paramref name="deckHit"/>: a large slide reaches the edge's bridge deck.</summary>
        private RoadEdgeFate FateOf(Entity edge, Bezier4x3 b, in TrailMemo m, float2 lo, float2 hi, float3[] samples, bool[] inSnow, float[] ground,
                                    List<ShedBand> sheds, List<int> onGround, DeckReach decks, out float deck, out bool deckHit)
        {
            deckHit = false;
            deck = float.NaN;
            if (!HazardSlideRules.CurveInBox(b.a.xz, b.b.xz, b.c.xz, b.d.xz, lo, hi))
                return RoadEdgeFate.Miss;
            HazardSlideRules.Circle(b.a.xz, b.b.xz, b.c.xz, b.d.xz, out float2 mid, out float radius);
            if (!m.Snow.MayHit(mid, radius))
                return RoadEdgeFate.Miss;
            for (int k = 0; k < samples.Length; k++)
                samples[k] = MathUtils.Position(b, k / (float)(samples.Length - 1));
            HazardWorldRules.HitSamples(samples, t => MathUtils.Position(b, t), m.Snow.Hits, inSnow);
            HazardWorldRules.CountSamples(samples, inSnow, null, null, out int inside, out _, out _);
            int underShed = 0, bridged = 0;
            if (inside > 0)
            {
                ShedsOver(edge, b, sheds);
                GroundUnder(samples, ground);
                decks.At(samples, ground);
                HazardWorldRules.CountSamples(samples, inSnow, sheds, ground, out inside, out underShed, out bridged, out _, onGround, decks.ClearM);
                deckHit = HazardWorldRules.DeckHit(samples, ground, onGround);
                if (bridged > 0)
                    deck = HazardWorldRules.LowestDeckM(samples, inSnow, ground, decks.ClearM);
            }
            return HazardWorldRules.EdgeFate(inside > 0 && TunnelEdge(edge), inside, underShed, bridged);
        }

        /// <summary>Debris on one edge's track lanes: each to half the composition speed, the speed before kept for the fallback. A second
        /// slide keeps the first speed before and moves the fallback later. No Updated, no PathfindUpdated.</summary>
        private bool SlowTrackLanes(Entity edge, Entity trail, int fallback, string what)
        {
            if (!CompositionSpeed(edge, out float full))
                return false;
            DynamicBuffer<Game.Net.SubLane> subs = EntityManager.GetBuffer<Game.Net.SubLane>(edge, true);
            var lanes = new List<Entity>(4);
            var before = new List<float>(4);
            for (int j = 0; j < subs.Length; j++)
            {
                Entity lane = subs[j].m_SubLane;
                if (EntityManager.TryGetComponent(lane, out TrackLane tl))
                {
                    lanes.Add(lane);
                    before.Add(tl.m_SpeedLimit);
                }
            }
            if (lanes.Count == 0)
                return false;
            bool known = m_TrackDebris.TryGetValue(edge, out TrackDebris was);
            float speedWas = before[0];
            for (int j = 0; j < lanes.Count; j++)
            {
                TrackLane tl = EntityManager.GetComponentData<TrackLane>(lanes[j]);
                tl.m_SpeedLimit = HazardWorldRules.TrackSpeedAfterSlide(tl.m_SpeedLimit, full);
                EntityManager.SetComponentData(lanes[j], tl);
                if (known)
                {
                    int at = System.Array.IndexOf(was.Lanes, lanes[j]);
                    if (at >= 0)
                        before[j] = was.Before[at];
                }
            }
            m_TrackDebris[edge] = new TrackDebris { Trail = trail, Lanes = lanes.ToArray(), Before = before.ToArray(), Full = full, FallbackFrame = fallback };
            if (what == "track")
                m_TracksHit++;
            else
                m_TramRoads++;
            if (m_NextExpiry == 0 || (int)((uint)fallback - (uint)m_NextExpiry) < 0)
                m_NextExpiry = fallback;
            Mod.Log.Info($"Hazard [track] edge {edge.Index}:{edge.Version} ({what}): avalanche debris from \"{NameOf(trail)}\" on {lanes.Count} track " +
                         $"lane(s), speed limit {speedWas:F2} -> {HazardWorldRules.TrackSpeedAfterSlide(speedWas, full):F2} (half of {full:F2}); the " +
                         $"resort's crew clears it after {HazardWorldRules.RoadFallbackHours:F0} h");
            return true;
        }

        /// <summary>The expiry check's track part: past its fallback, each lane still at our half speed gets its speed back.</summary>
        private void TrackTick(uint now)
        {
            if (m_TrackDebris.Count == 0)
                return;
            foreach (Entity edge in new List<Entity>(m_TrackDebris.Keys))
            {
                TrackDebris d = m_TrackDebris[edge];
                if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge))
                {
                    m_TrackDebris.Remove(edge);
                    Mod.Log.Info($"Hazard [track] edge {edge.Index}:{edge.Version} removed while under avalanche debris");
                    continue;
                }
                if (AvalancheRules.FrameAfter(d.FallbackFrame, now))
                {
                    if (m_NextExpiry == 0 || (int)((uint)d.FallbackFrame - (uint)m_NextExpiry) < 0)
                        m_NextExpiry = d.FallbackFrame;
                    continue;
                }
                int back = 0, kept = 0;
                for (int j = 0; j < d.Lanes.Length; j++)
                {
                    if (!EntityManager.TryGetComponent(d.Lanes[j], out TrackLane tl))
                        continue;
                    float to = HazardWorldRules.TrackRestore(tl.m_SpeedLimit, d.Before[j], d.Full);
                    if (to != tl.m_SpeedLimit)
                    {
                        tl.m_SpeedLimit = to;
                        EntityManager.SetComponentData(d.Lanes[j], tl);
                        back++;
                    }
                    else
                        kept++;
                }
                m_TrackDebris.Remove(edge);
                m_TracksFallback++;
                if (kept > 0)
                    m_TracksVanilla++;
                Mod.Log.Info($"Hazard [track] edge {edge.Index}:{edge.Version}: the resort's crew cleared the avalanche debris after " +
                             $"{HazardWorldRules.RoadFallbackHours:F0} h ({back} lane(s) back to speed, {kept} rebuilt meanwhile and left alone)");
            }
        }

        /// <summary>The load sweep (once per load, retried while compositions are unresolved): every edge track lane at exactly half its
        /// composition speed back to full. Runs with Mountain hazards off too (a save made mid-debris).</summary>
        // The sweep's Burst job (TrackSweepBurst). The job walks the city's edges on Dependency; the next update takes its list.
        private NativeList<TrackSweepBurst.Hit> m_SweepHits;
        private NativeArray<int> m_SweepCounts;
        private JobHandle m_SweepJob;
        private bool m_SweepJobLive;
        private int m_SweepEdges;

        /// <summary>A load, leaving or OnDestroy: the job of the old city finishes (it only reads), its list is dropped.</summary>
        private void DropSweepJob()
        {
            if (m_SweepJobLive)
                m_SweepJob.Complete();   // perf-sync-ok: a load, leaving or OnDestroy only; the job ran on the last Dependency
            m_SweepJobLive = false;
        }

        private void DisposeSweepJob()
        {
            DropSweepJob();
            if (m_SweepHits.IsCreated)
                m_SweepHits.Dispose();
            if (m_SweepCounts.IsCreated)
                m_SweepCounts.Dispose();
        }

        /// <summary>Puts back the track lanes a save left at our half speed. The first call of a load schedules TrackSweepBurst.Job, the next
        /// update takes its list (SystemBase completed the job before the update) and writes the lanes it names: none on almost every load,
        /// so no sync point. While compositions are unresolved the walk repeats, up to TrackSweepTries. A game patch that resizes one of
        /// the job's structs runs the managed walk (SweepTracksManaged).</summary>
        private void SweepTracks()
        {
            if (!GameLayoutGuardSystem.BurstOk(nameof(TrackSweepBurst)))
            {
                SweepTracksManaged();
                return;
            }
            if (!m_SweepJobLive)
            {
                if (!m_SweepHits.IsCreated)
                {
                    m_SweepHits = new NativeList<TrackSweepBurst.Hit>(16, Allocator.Persistent);
                    m_SweepCounts = new NativeArray<int>(2, Allocator.Persistent);
                }
                m_SweepHits.Clear();
                m_SweepCounts[0] = m_SweepCounts[1] = 0;
                var job = new TrackSweepBurst.Job
                {
                    EntityType = GetEntityTypeHandle(),
                    CompositionType = GetComponentTypeHandle<Composition>(isReadOnly: true),
                    SubLaneType = GetBufferTypeHandle<Game.Net.SubLane>(isReadOnly: true),
                    TrackCompositions = GetComponentLookup<TrackComposition>(isReadOnly: true),
                    RoadCompositions = GetComponentLookup<RoadComposition>(isReadOnly: true),
                    TrackLanes = GetComponentLookup<TrackLane>(isReadOnly: true),
                    Hits = m_SweepHits,
                    Counts = m_SweepCounts,
                };
                m_SweepJob = job.Schedule(m_TrackLaneEdgeQuery, Dependency);
                Dependency = m_SweepJob;
                m_SweepJobLive = true;
                return;
            }
            m_SweepJob.Complete();   // finished before this update (SystemBase completed the last Dependency): this only releases the handle
            m_SweepJobLive = false;
            m_TrackSweepTries++;
            int pending = m_SweepCounts[0];
            m_SweepEdges = m_SweepCounts[1];
            int lanes = 0, edgesSwept = 0;
            var named = new StringBuilder();
            Entity lastEdge = Entity.Null;
            for (int h = 0; h < m_SweepHits.Length; h++)
            {
                TrackSweepBurst.Hit hit = m_SweepHits[h];
                // Re-read at the write (a sync point only on a load that has a lane to put back): the lane may have changed since the walk
                if (!EntityManager.TryGetComponent(hit.Lane, out TrackLane tl))
                    continue;
                float to = HazardWorldRules.TrackSweep(tl.m_SpeedLimit, hit.Full);
                if (to == tl.m_SpeedLimit)
                    continue;
                tl.m_SpeedLimit = to;
                EntityManager.SetComponentData(hit.Lane, tl);
                lanes++;
                if (hit.Edge != lastEdge)
                {
                    lastEdge = hit.Edge;
                    if (edgesSwept++ < 12)
                        named.Append(edgesSwept == 1 ? "" : ", ").Append(hit.Edge.Index).Append(':').Append(hit.Edge.Version);
                }
            }
            FinishSweep(lanes, pending, edgesSwept, named);
        }

        /// <summary>The managed walk through EntityManager (a sync point per read): the fallback when TrackSweepBurst is off.</summary>
        private void SweepTracksManaged()
        {
            m_TrackSweepTries++;
            int pending = 0, lanes = 0;
            var named = new StringBuilder();
            int edgesSwept = 0;
            using (NativeArray<Entity> edges = m_TrackLaneEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity edge in edges)
                {
                    if (!CompositionSpeed(edge, out float full))
                    {
                        pending++;
                        continue;
                    }
                    DynamicBuffer<Game.Net.SubLane> subs = EntityManager.GetBuffer<Game.Net.SubLane>(edge, true);
                    int here = 0;
                    for (int j = 0; j < subs.Length; j++)
                    {
                        Entity lane = subs[j].m_SubLane;
                        if (!EntityManager.TryGetComponent(lane, out TrackLane tl))
                            continue;
                        float to = HazardWorldRules.TrackSweep(tl.m_SpeedLimit, full);
                        if (to == tl.m_SpeedLimit)
                            continue;
                        tl.m_SpeedLimit = to;
                        EntityManager.SetComponentData(lane, tl);
                        here++;
                    }
                    if (here == 0)
                        continue;
                    lanes += here;
                    if (edgesSwept++ < 12)
                        named.Append(edgesSwept == 1 ? "" : ", ").Append(edge.Index).Append(':').Append(edge.Version);
                }
            }
            m_SweepEdges = -1;
            FinishSweep(lanes, pending, edgesSwept, named);
        }

        private void FinishSweep(int lanes, int pending, int edgesSwept, StringBuilder named)
        {
            m_Swept += lanes;
            if (pending > 0 && m_TrackSweepTries < TrackSweepTries)
                return;   // compositions not resolved yet: the next update sweeps again (a swept lane reads full, so a repeat is a no-op)
            m_TrackSwept = true;
            if (m_Swept > 0 || pending > 0)
                Mod.Log.Info($"Hazard [load] track sweep: {m_Swept} track lane(s) at half speed back to full (edges {named}" +
                             $"{(edgesSwept > 12 ? ", ..." : "")}); {pending} edge(s) without a resolved composition after {m_TrackSweepTries} tries");
        }

        /// <summary>The track and path counters for the "Hazard [cost]" line.</summary>
        private string TrackCounters() =>
            $"tracks: edges hit {m_TracksHit} (tunnels {m_TracksTunnel}, sheds {m_TracksShed}, bridges {m_TracksBridge}), tram roads {m_TramRoads}, cleared by the fallback " +
            $"{m_TracksFallback} ({m_TracksVanilla} with a lane rebuilt meanwhile), under debris now {m_TrackDebris.Count}, swept at load {m_Swept} ({(m_SweepEdges < 0 ? "managed walk" : $"Burst walk over {m_SweepEdges} edge(s)")}); " +
            $"paths: hit {m_PathsHit}, under a shed {m_PathsShed}, bridges {m_PathsBridge}";

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakeTracksTypes()
        {
            GetComponentLookup<TrackComposition>(isReadOnly: true);
            GetComponentLookup<RoadComposition>(isReadOnly: true);
            GetComponentLookup<TrackLane>(isReadOnly: true);
        }
    }
}
