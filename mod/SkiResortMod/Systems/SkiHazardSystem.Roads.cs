// Mountain hazards, debris on roads (1.1 r21/avaworld, owner call 5 a-c on AVALANCHE-ROADS-INJURIES-RESEARCH.md part A). The pure rules are
// HazardWorldRules.cs ("Roads", "Cut off"); this partial applies them from Slide (one road scan per slide: rare) and the expiry check.
//   Debris     every road edge (Edge + Road + Curve + SubLane) whose 9 curve samples touch the slide's corridor: a tunnel is safe (Elevation
//              < 0 on both ends AND the composition's Tunnel flag, vanilla's NetPollutionSystem.cs:165 test); an edge whose every hit sample
//              lies under a snow shed is spared (r24: the shed net edges over the road edge, found in Game.Net.SearchSystem's net search
//              tree around the edge and kept when their prefab's NetData.m_RequiredLayers has the shed bit 30 (SnowShedSystem's forge):
//              SnowShedRules.UnderShed, the P0c band test); any other gets
//              vanilla lane wear: each car lane's LaneCondition.m_Wear goes to 10 (cars at 50 %, VehicleUtils.cs:644-648). Vanilla files a
//              MaintenanceRequest above wear 1.0 (NetDeteriorationSystem.cs:184-194, :333-336) and its plow (a snowy road: Surface snow
//              >= 15, BuildingUtils.cs:775-797) or road crew lowers the wear (MaintenanceVehicleAISystem.cs:1330-1356). The traffic is slowed,
//              never stopped: no lane blockage, no reroute (player text: "slowed until cleared").
//   Watch      the expiry check (every 256 frames while any edge has debris): the highest car-lane wear under 2.5 = cleared by the city;
//              RoadFallbackHours (24 h) after the slide the resort's crew puts each lane back to its wear before the slide (never higher
//              than now). An edge deleted meanwhile drops.
//   Cut off    a ski area whose Welcome Sign or a base station of its lifts has its road edge (Building.m_RoadEdge) under debris is cut off
//              (CutOffArea): SkiDaySystem starts no new ski days there (SkiDayRules.AreaState.CutOff). Reads false with the switch off.
// Saved: nothing of ours. The wear is vanilla's own LaneCondition (saved by vanilla): after a load the list, the fallback and the cut off
// are gone and the debris is ordinary wear that vanilla's road service clears (or that stays, as any worn road without a depot).
// Tracks and paths (r24): SkiHazardSystem.Tracks.cs, called from this scan (the train / tram edges, the tram lanes of a hit road edge) and
// from RoadTick.
// Logs: "Hazard [road]" per edge hit, spared or cleared, one line per cut-off change.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Collections;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiHazardSystem
    {
        private struct RoadDebris
        {
            public Entity Trail, Gate;
            public Entity[] Lanes;
            public float[] Before;
            public int FallbackFrame;
        }

        private EntityQuery m_RoadQuery;
        private Game.Net.SearchSystem m_NetSearch;
        private readonly Dictionary<Entity, RoadDebris> m_RoadDebris = new Dictionary<Entity, RoadDebris>();
        private readonly HashSet<Entity> m_CutOff = new HashSet<Entity>();
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_RoadViews = new List<SkiResortAttractivenessSystem.LiftScoreView>(16);
        private int m_CutOffRevision;
        private int m_RoadsHit, m_RoadsTunnel, m_RoadsShed, m_RoadsCleared, m_RoadsFallback, m_RoadScans, m_CutOffChanges;

        private void CreateRoads()
        {
            m_RoadQuery = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<Game.Net.SubLane>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            CreateTracks();   // r24: tracks and paths (SkiHazardSystem.Tracks.cs)
        }

        private void ResetRoads()
        {
            m_RoadDebris.Clear();
            m_CutOff.Clear();
            m_CutOffRevision++;
            m_RoadsHit = m_RoadsTunnel = m_RoadsShed = m_RoadsCleared = m_RoadsFallback = m_RoadScans = m_CutOffChanges = m_RoadShedLookups = 0;
            ResetTracks();
        }

        /// <summary>Moves when the cut-off set changes or the switch flips (SkiDaySystem's snapshot key).</summary>
        internal static int CutOffRevision => Current != null ? Current.m_CutOffRevision + (Live ? 0 : 1 << 30) : 0;

        /// <summary>The ski area <paramref name="sign"/> is cut off by avalanche debris on its Welcome Sign's or a base station's road (false
        /// with the switch off or the system off). Main thread (SkiDaySystem's snapshot).</summary>
        internal static bool CutOffArea(Entity sign)
        {
            SkiHazardSystem s = Current;
            return s != null && Live && sign != Entity.Null && s.m_CutOff.Contains(sign);
        }

        /// <summary>Slide: debris on every road edge in the corridor (tunnels and shed-covered edges spared). One scan of the road edges.</summary>
        private void RoadDebrisFor(Entity trail, in TrailMemo m, double hours, uint now)
        {
            if (m.Runout == null || m.Runout.Length == 0)
                return;
            m_RoadScans++;
            float reach = m.HalfWidthM + 5f;
            HazardSlideRules.CorridorBounds(m.Runout, reach, out float2 lo, out float2 hi);
            int fallback = AvalancheRules.FrameIn(now, HazardWorldRules.RoadFallbackHours);
            var samples = new float3[HazardWorldRules.EdgeSamples];
            var sheds = new List<ShedBand>();
            bool changed = false;
            using (NativeArray<Entity> edges = m_RoadQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<Curve> curves = m_RoadQuery.ToComponentDataArray<Curve>(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    Bezier4x3 b = curves[i].m_Bezier;
                    float2 bmin = math.min(math.min(b.a.xz, b.b.xz), math.min(b.c.xz, b.d.xz));
                    float2 bmax = math.max(math.max(b.a.xz, b.b.xz), math.max(b.c.xz, b.d.xz));
                    if (math.any(bmax < lo) || math.any(bmin > hi))
                        continue;   // the control-point box holds the curve: a true miss
                    for (int k = 0; k < samples.Length; k++)
                        samples[k] = MathUtils.Position(b, k / (float)(samples.Length - 1));
                    HazardWorldRules.CountSamples(samples, m.Runout, m.HalfWidthM, null, out int inside, out _);
                    int underShed = 0;
                    if (inside > 0)
                    {
                        ShedsOver(edges[i], b, sheds);
                        if (sheds.Count > 0)
                            HazardWorldRules.CountSamples(samples, m.Runout, m.HalfWidthM, sheds, out inside, out underShed);
                    }
                    Entity edge = edges[i];
                    RoadEdgeFate fate = HazardWorldRules.EdgeFate(TunnelEdge(edge), inside, underShed);
                    if (fate == RoadEdgeFate.Miss)
                        continue;
                    if (fate == RoadEdgeFate.Tunnel)
                    {
                        m_RoadsTunnel++;
                        Mod.Log.Info($"Hazard [road] edge {edge.Index}:{edge.Version} under the avalanche on \"{NameOf(trail)}\" is a tunnel: no debris");
                        continue;
                    }
                    if (fate == RoadEdgeFate.Shed)
                    {
                        m_RoadsShed++;
                        Mod.Log.Info($"Hazard [road] edge {edge.Index}:{edge.Version} under the avalanche on \"{NameOf(trail)}\" is covered by a snow shed: no debris");
                        continue;
                    }
                    changed |= WearEdge(edge, trail, m.Gate, fallback);
                    SlowTrackLanes(edge, trail, fallback, "tram road");   // r24: the tram lanes of a hit road (no TrackLane: nothing)
                }
            }
            TrackDebrisFor(trail, m, lo, hi, fallback, samples, sheds);   // r24: train / tram edges and paths (SkiHazardSystem.Tracks.cs)
            if (changed)
                RefreshCutOff("debris on a road");
        }

        /// <summary>Debris on one road edge: every car lane's wear to WearAfterSlide, the old wear kept for the fallback. A second slide on an
        /// edge already listed keeps the first wear before and moves the fallback later.</summary>
        private bool WearEdge(Entity edge, Entity trail, Entity gate, int fallback)
        {
            DynamicBuffer<Game.Net.SubLane> subs = EntityManager.GetBuffer<Game.Net.SubLane>(edge, true);
            var lanes = new List<Entity>(subs.Length);
            var before = new List<float>(subs.Length);
            for (int j = 0; j < subs.Length; j++)
            {
                Entity lane = subs[j].m_SubLane;
                if (!EntityManager.HasComponent<Game.Net.CarLane>(lane) || !EntityManager.TryGetComponent(lane, out LaneCondition lc))
                    continue;
                lanes.Add(lane);
                before.Add(lc.m_Wear);
            }
            if (lanes.Count == 0)
                return false;   // no car lane with a condition (a road with no maintenance): nothing to slow
            bool known = m_RoadDebris.TryGetValue(edge, out RoadDebris was);
            for (int j = 0; j < lanes.Count; j++)
            {
                float w = HazardWorldRules.WearAfterSlide(before[j]);
                EntityManager.SetComponentData(lanes[j], new LaneCondition { m_Wear = w });
                if (known)
                {
                    int at = System.Array.IndexOf(was.Lanes, lanes[j]);
                    if (at >= 0)
                        before[j] = was.Before[at];   // the first slide's wear before stays the fallback's target
                }
            }
            m_RoadDebris[edge] = new RoadDebris { Trail = trail, Gate = gate, Lanes = lanes.ToArray(), Before = before.ToArray(), FallbackFrame = fallback };
            m_RoadsHit++;
            if (m_NextExpiry == 0 || (int)((uint)fallback - (uint)m_NextExpiry) < 0)
                m_NextExpiry = fallback;
            Mod.Log.Info($"Hazard [road] edge {edge.Index}:{edge.Version}: avalanche debris from \"{NameOf(trail)}\" on {lanes.Count} car lane(s), wear " +
                         $"{HazardWorldRules.DebrisWear:F0} (cars at {HazardWorldRules.SpeedFactor(HazardWorldRules.DebrisWear) * 100f:F0} %); slowed until a " +
                         $"road crew clears it, the resort's crew after {HazardWorldRules.RoadFallbackHours:F0} h");
            return true;
        }

        /// <summary>The edge is a tunnel by vanilla's test (Elevation below ground at both ends and the composition's Tunnel flag).</summary>
        private bool TunnelEdge(Entity edge)
        {
            bool hasElevation = EntityManager.TryGetComponent(edge, out Game.Net.Elevation el);
            bool tunnelFlag = EntityManager.TryGetComponent(edge, out Composition comp) && comp.m_Edge != Entity.Null &&
                              EntityManager.TryGetComponent(comp.m_Edge, out NetCompositionData data) &&
                              (data.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0;
            return HazardWorldRules.IsTunnel(hasElevation, hasElevation ? el.m_Elevation : float2.zero, tunnelFlag);
        }

        private struct ShedIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 m_Bounds;
            public NativeList<Entity> m_Results;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, m_Bounds);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (Intersect(bounds))
                    m_Results.Add(entity);
            }
        }

        /// <summary>r24: the snow shed edges over a road edge (P0c "debris query", reverse direction): the net search tree around the road
        /// edge's curve (widened by ShedReachM, wider than the widest shed's half width), kept when the edge's prefab carries the shed layer
        /// bit (SnowShedSystem.IsShedPrefab). Each becomes a band: its curve sampled every SnowShedRules.SpineStepM, half its composition
        /// width. Main thread; the tree's writers are completed first.</summary>
        private void ShedsOver(Entity road, Bezier4x3 curve, List<ShedBand> sheds)
        {
            sheds.Clear();
            Bounds3 bb = MathUtils.Bounds(curve);
            var area = new Bounds2(bb.min.xz - ShedReachM, bb.max.xz + ShedReachM);
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                var it = new ShedIterator { m_Bounds = area, m_Results = found };
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (e == road || !EntityManager.HasComponent<Edge>(e) || EntityManager.HasComponent<Temp>(e) || EntityManager.HasComponent<Deleted>(e) ||
                        !EntityManager.TryGetComponent(e, out PrefabRef pr) || !SnowShedSystem.IsShedPrefab(EntityManager, pr.m_Prefab) ||
                        !EntityManager.TryGetComponent(e, out Curve sc) || !EntityManager.TryGetComponent(e, out Composition comp) ||
                        !EntityManager.TryGetComponent(comp.m_Edge, out NetCompositionData data))
                        continue;
                    int n = SnowShedRules.SpineSamples(sc.m_Length);
                    var spine = new float3[n];
                    for (int j = 0; j < n; j++)
                        spine[j] = MathUtils.Position(sc.m_Bezier, j / (float)(n - 1));
                    // the band is the covered host width, not the net width (r24: the net now spans the wedge too, up to 44 m)
                    ShedClass cls = SnowShedRules.ClassOf(m_Prefabs.GetPrefabName(pr.m_Prefab));
                    sheds.Add(new ShedBand { Spine = spine, Half = cls != null ? cls.WidthM * 0.5f : data.m_Width * 0.5f });
                }
            }
            finally
            {
                found.Dispose();
            }
            if (sheds.Count > 0)
                m_RoadShedLookups++;
        }

        private const float ShedReachM = 20f;   // the search margin around a road edge: more than the widest shed's half width (24 m class: 12 m)
        private int m_RoadShedLookups;

        /// <summary>The expiry check's road part: an edge cleared by the city (wear under 2.5) or past its fallback (the resort's crew puts the
        /// wear back) leaves the list. Returns nothing: a road is no trail reason.</summary>
        private void RoadTick(uint now)
        {
            TrackTick(now);   // r24
            if (m_RoadDebris.Count == 0)
                return;
            bool changed = false;
            foreach (Entity edge in new List<Entity>(m_RoadDebris.Keys))
            {
                RoadDebris d = m_RoadDebris[edge];
                if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge))
                {
                    m_RoadDebris.Remove(edge);
                    changed = true;
                    Mod.Log.Info($"Hazard [road] edge {edge.Index}:{edge.Version} removed while under avalanche debris");
                    continue;
                }
                float max = 0f;
                foreach (Entity lane in d.Lanes)
                    if (EntityManager.TryGetComponent(lane, out LaneCondition lc))
                        max = math.max(max, lc.m_Wear);
                if (HazardWorldRules.Cleared(max))
                {
                    m_RoadDebris.Remove(edge);
                    m_RoadsCleared++;
                    changed = true;
                    Mod.Log.Info($"Hazard [road] edge {edge.Index}:{edge.Version}: avalanche debris cleared by a road crew (wear {max:F1})");
                    continue;
                }
                if (AvalancheRules.FrameAfter(d.FallbackFrame, now))
                {
                    if (m_NextExpiry == 0 || (int)((uint)d.FallbackFrame - (uint)m_NextExpiry) < 0)
                        m_NextExpiry = d.FallbackFrame;
                    continue;
                }
                for (int j = 0; j < d.Lanes.Length; j++)
                    if (EntityManager.TryGetComponent(d.Lanes[j], out LaneCondition lc))
                        EntityManager.SetComponentData(d.Lanes[j], new LaneCondition { m_Wear = HazardWorldRules.WearAfterFallback(lc.m_Wear, d.Before[j]) });
                m_RoadDebris.Remove(edge);
                m_RoadsFallback++;
                changed = true;
                Mod.Log.Info($"Hazard [road] edge {edge.Index}:{edge.Version}: no road crew came in {HazardWorldRules.RoadFallbackHours:F0} h; the resort's " +
                             "crew cleared the avalanche debris (wear back as before the slide)");
            }
            if (changed)
                RefreshCutOff("a road cleared");
        }

        /// <summary>The cut-off areas from the debris list: per ski area (every trail's gate and every lift's sign), its Welcome Sign's road
        /// edge and its base stations' road edges. One line per change.</summary>
        private void RefreshCutOff(string why)
        {
            var was = new HashSet<Entity>(m_CutOff);
            m_CutOff.Clear();
            if (m_RoadDebris.Count > 0)
            {
                var signs = new HashSet<Entity>();
                foreach (TrailMemo memo in m_Memo.Values)
                    if (memo.Gate != Entity.Null)
                        signs.Add(memo.Gate);
                m_Attraction.CopyLiftViews(m_RoadViews);
                var bases = new Dictionary<Entity, int>();
                foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_RoadViews)
                {
                    if (v.Sign == Entity.Null)
                        continue;
                    signs.Add(v.Sign);
                    if (v.Base != Entity.Null && m_RoadDebris.ContainsKey(RoadEdgeOf(v.Base)))
                        bases[v.Sign] = bases.TryGetValue(v.Sign, out int n) ? n + 1 : 1;
                }
                foreach (Entity sign in signs)
                {
                    bool signDebris = m_RoadDebris.ContainsKey(RoadEdgeOf(sign));
                    if (HazardWorldRules.CutOff(signDebris, bases.TryGetValue(sign, out int nb) ? nb : 0))
                        m_CutOff.Add(sign);
                }
            }
            if (was.SetEquals(m_CutOff))
                return;
            m_CutOffChanges++;
            m_CutOffRevision++;
            foreach (Entity s in m_CutOff)
                if (!was.Contains(s))
                    Mod.Log.Info($"Hazard [road] ski area {s.Index}:{s.Version} cut off ({why}): avalanche debris on its Welcome Sign's or a base " +
                                 "station's road, no new ski days start until it is cleared");
            foreach (Entity s in was)
                if (!m_CutOff.Contains(s))
                    Mod.Log.Info($"Hazard [road] ski area {s.Index}:{s.Version} reachable again ({why}): new ski days start again");
        }

        /// <summary>The building's road edge (vanilla Building.m_RoadEdge), Null when it has none or is gone.</summary>
        private Entity RoadEdgeOf(Entity building) =>
            building != Entity.Null && EntityManager.TryGetComponent(building, out Game.Buildings.Building b) ? b.m_RoadEdge : Entity.Null;

        /// <summary>The road counters for the "Hazard [cost]" line.</summary>
        private string RoadCounters() =>
            $"roads: scans {m_RoadScans}, edges hit {m_RoadsHit} (tunnels spared {m_RoadsTunnel}, sheds {m_RoadsShed}, shed lookups with a shed {m_RoadShedLookups}), cleared by a crew " +
            $"{m_RoadsCleared}, by the fallback {m_RoadsFallback}, under debris now {m_RoadDebris.Count}, cut-off changes {m_CutOffChanges}";
    }
}
