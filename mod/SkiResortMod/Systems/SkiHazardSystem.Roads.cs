// Mountain hazards, debris on roads (1.1 r21/avaworld, owner call 5 a-c on AVALANCHE-ROADS-INJURIES-RESEARCH.md part A). The pure rules are
// HazardWorldRules.cs ("Roads", "Cut off"); this partial applies them from Slide (one road scan per slide: rare) and the expiry check.
//   Debris     every road edge (Edge + Road + Curve + SubLane) whose 9 curve samples touch the slide's corridor: a tunnel is safe (Elevation
//              < 0 on both ends AND the composition's Tunnel flag, vanilla's NetPollutionSystem.cs:165 test); an edge whose every hit sample
//              lies under a snow shed footprint (HazardWorldRules.SnowShedPrefabName: no asset yet, so none) is spared; any other gets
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
//   Hub        r23/hub: one RoadDebris ledger event per slide (the first street, the count of streets; with the cut-off state for the
//              chirp) and one RoadClear when the slide's last edge is clear (crew or fallback; a deleted edge says nothing). CutOffRoad: the
//              street that cuts an area off, for the Guests view's state line. Streets are vanilla's Aggregated (the named street).
// Logs: "Hazard [road]" per edge hit, spared or cleared, one line per slide's roads, one line per cut-off change.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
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
            /// <summary>r23/hub: the slide's first street (StreetOf) and its count of streets: the RoadDebris / RoadClear ledger events.</summary>
            public Entity Lead;
            public int Streets;
        }

        private EntityQuery m_RoadQuery, m_ShedQuery;
        private readonly Dictionary<Entity, RoadDebris> m_RoadDebris = new Dictionary<Entity, RoadDebris>();
        private readonly HashSet<Entity> m_CutOff = new HashSet<Entity>();
        /// <summary>r23/hub: per cut-off area, the street under debris (its Welcome Sign's first, else a base station's): the hub's state line.</summary>
        private readonly Dictionary<Entity, Entity> m_CutOffRoad = new Dictionary<Entity, Entity>();
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_RoadViews = new List<SkiResortAttractivenessSystem.LiftScoreView>(16);
        private Entity m_ShedPrefab;
        private int m_CutOffRevision;
        private bool m_ShedResolved;
        private int m_RoadsHit, m_RoadsTunnel, m_RoadsShed, m_RoadsCleared, m_RoadsFallback, m_RoadScans, m_CutOffChanges;

        private void CreateRoads()
        {
            m_RoadQuery = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<Game.Net.SubLane>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_ShedQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Objects.Static>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.Exclude<Game.Buildings.Building>(), ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
        }

        private void ResetRoads()
        {
            m_RoadDebris.Clear();
            m_CutOff.Clear();
            m_CutOffRoad.Clear();
            m_CutOffRevision++;
            m_ShedPrefab = Entity.Null;
            m_ShedResolved = false;
            m_RoadsHit = m_RoadsTunnel = m_RoadsShed = m_RoadsCleared = m_RoadsFallback = m_RoadScans = m_CutOffChanges = 0;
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

        /// <summary>r23/hub: the street (StreetOf) whose debris cuts <paramref name="sign"/> off, Entity.Null when the area is not cut off or the
        /// edge is gone. Main thread (SkiResortStatsSystem's live row).</summary>
        internal static Entity CutOffRoad(Entity sign)
        {
            SkiHazardSystem s = Current;
            if (s == null || !CutOffArea(sign) || !s.m_CutOffRoad.TryGetValue(sign, out Entity road))
                return Entity.Null;
            return road != Entity.Null && s.EntityManager.Exists(road) && !s.EntityManager.HasComponent<Deleted>(road) ? road : Entity.Null;
        }

        /// <summary>r23/hub: the street a road edge belongs to (vanilla Aggregated: the named street, as its label shows it), else the edge.</summary>
        private Entity StreetOf(Entity edge) =>
            EntityManager.TryGetComponent(edge, out Aggregated agg) && agg.m_Aggregate != Entity.Null && EntityManager.Exists(agg.m_Aggregate)
                ? agg.m_Aggregate : edge;

        /// <summary>Slide: debris on every road edge in the corridor (tunnels and shed-covered edges spared). One scan of the road edges.</summary>
        private void RoadDebrisFor(Entity trail, in TrailMemo m, double hours, uint now)
        {
            if (m.Runout == null || m.Runout.Length == 0)
                return;
            m_RoadScans++;
            float reach = m.HalfWidthM + 5f;
            HazardSlideRules.CorridorBounds(m.Runout, reach, out float2 lo, out float2 hi);
            float2[] sheds = ShedQuads(lo, hi);
            int fallback = AvalancheRules.FrameIn(now, HazardWorldRules.RoadFallbackHours);
            var samples = new float2[HazardWorldRules.EdgeSamples];
            bool changed = false;
            var hit = new List<Entity>(4);   // r23/hub: the edges this slide put debris on, in scan order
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
                        samples[k] = MathUtils.Position(b, k / (float)(samples.Length - 1)).xz;
                    HazardWorldRules.CountSamples(samples, m.Runout, m.HalfWidthM, sheds, out int inside, out int underShed);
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
                    if (WearEdge(edge, trail, m.Gate, fallback))
                    {
                        changed = true;
                        hit.Add(edge);
                    }
                }
            }
            if (changed)
                RefreshCutOff("debris on a road");
            NoteRoadsHit(trail, m.Gate, hit);
        }

        /// <summary>r23/hub: the slide's road event. The first edge's street leads, Streets counts the distinct streets; every hit edge keeps
        /// both for its RoadClear. One ledger event per slide (RoadDebris), with the area's cut-off state for the chirp.</summary>
        private void NoteRoadsHit(Entity trail, Entity gate, List<Entity> hit)
        {
            if (hit.Count == 0)
                return;
            var streets = new HashSet<Entity>();
            Entity lead = Entity.Null;
            foreach (Entity edge in hit)
            {
                Entity street = StreetOf(edge);
                if (lead == Entity.Null)
                    lead = street;
                streets.Add(street);
            }
            foreach (Entity edge in hit)
            {
                RoadDebris d = m_RoadDebris[edge];
                d.Lead = lead;
                d.Streets = streets.Count;
                m_RoadDebris[edge] = d;
            }
            bool cutOff = gate != Entity.Null && m_CutOff.Contains(gate);
            Mod.Log.Info($"Hazard [road] the avalanche on \"{NameOf(trail)}\" left debris on {hit.Count} edge(s) of {streets.Count} street(s), the first " +
                         $"{lead.Index}:{lead.Version}{(cutOff ? "; its ski area is cut off" : "")} (hub: a Today line)");
            SkiResortDaySystem.Current?.NoteHazardEvent(gate, SkiDayEventKind.RoadDebris, lead, streets.Count, trail, cutOff);
        }

        /// <summary>r23/hub: an edge left the list cleared (by a crew or the fallback): the slide's RoadClear event when no edge of that slide
        /// (the same trail and lead street) is still under debris.</summary>
        private void NoteRoadCleared(in RoadDebris d)
        {
            if (d.Lead == Entity.Null)
                return;
            foreach (RoadDebris other in m_RoadDebris.Values)
                if (other.Trail == d.Trail && other.Lead == d.Lead)
                    return;
            SkiResortDaySystem.Current?.NoteHazardEvent(d.Gate, SkiDayEventKind.RoadClear, d.Lead, d.Streets);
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

        /// <summary>The plan footprints (4 corners each) of the snow sheds whose center lies in the box. None while no prefab of that name is
        /// loaded (resolved once a load).</summary>
        /// <summary>The snow shed prefab by a name scan of the object prefabs (once a load, only when the PrefabID key missed). Null when
        /// none is loaded.</summary>
        private Entity ScanShedPrefabs()
        {
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectGeometryData>());
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < all.Length; i++)
                    if (string.Equals(m_Prefabs.GetPrefabName(all[i]), HazardWorldRules.SnowShedPrefabName, System.StringComparison.Ordinal))
                        return all[i];
            }
            return Entity.Null;
        }

        private float2[] ShedQuads(float2 lo, float2 hi)
        {
            if (!m_ShedResolved)
            {
                m_ShedResolved = true;
                m_ShedPrefab = m_Prefabs.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), HazardWorldRules.SnowShedPrefabName), out PrefabBase pb) &&
                               pb != null && m_Prefabs.TryGetEntity(pb, out Entity shed) ? shed : Entity.Null;
                if (m_ShedPrefab == Entity.Null)
                    m_ShedPrefab = ScanShedPrefabs();   // an Editor-saved pack prefab has a hash: the name-only key misses it (PREFABID)
                Mod.Log.Info($"Hazard [road] snow shed prefab \"{HazardWorldRules.SnowShedPrefabName}\" {(m_ShedPrefab != Entity.Null ? "loaded" : "not loaded (no shed protects a road)")}");
            }
            if (m_ShedPrefab == Entity.Null)
                return null;
            var quads = new List<float2>();
            float2 blo = new float2(-5f), bhi = new float2(5f);
            if (EntityManager.TryGetComponent(m_ShedPrefab, out ObjectGeometryData geo))
            {
                blo = geo.m_Bounds.min.xz;
                bhi = geo.m_Bounds.max.xz;
            }
            using (NativeArray<PrefabRef> refs = m_ShedQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (NativeArray<Game.Objects.Transform> ts = m_ShedQuery.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
            {
                for (int i = 0; i < refs.Length; i++)
                {
                    if (refs[i].m_Prefab != m_ShedPrefab)
                        continue;
                    float3 p = ts[i].m_Position;
                    if (p.x < lo.x - 100f || p.x > hi.x + 100f || p.z < lo.y - 100f || p.z > hi.y + 100f)
                        continue;
                    HazardSlideRules.Footprint(p, ts[i].m_Rotation, blo, bhi, out float2 c0, out float2 c1, out float2 c2, out float2 c3);
                    quads.Add(c0);
                    quads.Add(c1);
                    quads.Add(c2);
                    quads.Add(c3);
                }
            }
            return quads.ToArray();
        }

        /// <summary>The expiry check's road part: an edge cleared by the city (wear under 2.5) or past its fallback (the resort's crew puts the
        /// wear back) leaves the list. Returns nothing: a road is no trail reason.</summary>
        private void RoadTick(uint now)
        {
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
                    NoteRoadCleared(d);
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
                NoteRoadCleared(d);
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
            m_CutOffRoad.Clear();
            if (m_RoadDebris.Count > 0)
            {
                var signs = new HashSet<Entity>();
                foreach (TrailMemo memo in m_Memo.Values)
                    if (memo.Gate != Entity.Null)
                        signs.Add(memo.Gate);
                m_Attraction.CopyLiftViews(m_RoadViews);
                var bases = new Dictionary<Entity, int>();
                var baseEdge = new Dictionary<Entity, Entity>();   // r23/hub: a base station's edge under debris, per sign (the first seen)
                foreach (SkiResortAttractivenessSystem.LiftScoreView v in m_RoadViews)
                {
                    if (v.Sign == Entity.Null)
                        continue;
                    signs.Add(v.Sign);
                    Entity edge = v.Base != Entity.Null ? RoadEdgeOf(v.Base) : Entity.Null;
                    if (edge != Entity.Null && m_RoadDebris.ContainsKey(edge))
                    {
                        bases[v.Sign] = bases.TryGetValue(v.Sign, out int n) ? n + 1 : 1;
                        if (!baseEdge.ContainsKey(v.Sign))
                            baseEdge[v.Sign] = edge;
                    }
                }
                foreach (Entity sign in signs)
                {
                    Entity signEdge = RoadEdgeOf(sign);
                    bool signDebris = signEdge != Entity.Null && m_RoadDebris.ContainsKey(signEdge);
                    if (HazardWorldRules.CutOff(signDebris, bases.TryGetValue(sign, out int nb) ? nb : 0))
                    {
                        m_CutOff.Add(sign);
                        m_CutOffRoad[sign] = StreetOf(signDebris ? signEdge : baseEdge[sign]);
                    }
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
            $"roads: scans {m_RoadScans}, edges hit {m_RoadsHit} (tunnels spared {m_RoadsTunnel}, sheds {m_RoadsShed}), cleared by a crew " +
            $"{m_RoadsCleared}, by the fallback {m_RoadsFallback}, under debris now {m_RoadDebris.Count}, cut-off changes {m_CutOffChanges}";
    }
}
