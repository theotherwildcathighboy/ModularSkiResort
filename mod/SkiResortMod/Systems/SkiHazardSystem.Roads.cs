// Mountain hazards, debris on roads. The pure rules are
// HazardWorldRules.cs ("Roads", "Cut off"); this partial applies them from Slide (one road scan per slide: rare) and the expiry check.
//   Debris     every road edge (Edge + Road + Curve + SubLane) whose 9 curve samples touch the slide's corridor: a tunnel is safe (Elevation
//              < 0 on both ends AND the composition's Tunnel flag, vanilla's NetPollutionSystem.cs:165 test); an edge whose every hit sample
//              lies under a snow shed is spared (the shed net edges over the road edge, found in Game.Net.SearchSystem's net search
//              tree around the edge and kept when their prefab's NetData.m_RequiredLayers has the shed bit 30 (SnowShedSystem's forge):
//              SnowShedRules.UnderShed, the band test, within BandDyM of the shed's own height); an edge whose every other hit
//              sample lies higher over the terrain than the slide reaches (ClearanceM: 5 m, sizes 4 and 5 more) is a bridge: it runs under
//              it (TerrainUtils.SampleHeight, the heightmap the game shaped; one "Hazard [bridge]" line per slide, roads + tracks + paths);
//              A bridge edge's end samples on the ground (its joints with the road on the ground) are left to the neighbor edge
//              (HazardWorldRules.JoinsOnGround); any other gets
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
//   Hub        one RoadDebris ledger event per slide (the first street, the count of streets; with the cut-off state for the
//              chirp) and one RoadClear when the slide's last edge is clear (crew or fallback; a deleted edge says nothing). CutOffRoad: the
//              street that cuts an area off, for the Guests view's state line. Streets are vanilla's Aggregated (the named street).
// Tracks and paths: SkiHazardSystem.Tracks.cs, called from this scan (the train / tram edges, the tram lanes of a hit road edge) and
// from RoadTick.
// Logs: "Hazard [road]" per edge hit, spared or cleared, one line per slide's roads, one line per cut-off change; "Hazard [bridge]" one
// line per slide (the edges it ran under, roads + tracks + paths); "Hazard [raised]" per raised road edge with debris or a
// bridge spared at a ground joint: its heights over the terrain per sample.
// Engine notes: EngineNotes/SkiHazardSystem.Roads.md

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
            /// <summary>the slide's first street (StreetOf) and its count of streets: the RoadDebris / RoadClear ledger events.</summary>
            public Entity Lead;
            public int Streets;
        }

        private EntityQuery m_RoadQuery;
        private Game.Net.SearchSystem m_NetSearch;
        private readonly Dictionary<Entity, RoadDebris> m_RoadDebris = new Dictionary<Entity, RoadDebris>();
        private readonly HashSet<Entity> m_CutOff = new HashSet<Entity>();
        /// <summary>per cut-off area, the street under debris (its Welcome Sign's first, else a base station's): the hub's state line.</summary>
        private readonly Dictionary<Entity, Entity> m_CutOffRoad = new Dictionary<Entity, Entity>();
        private readonly List<SkiResortAttractivenessSystem.LiftScoreView> m_RoadViews = new List<SkiResortAttractivenessSystem.LiftScoreView>(16);
        private int m_CutOffRevision;
        private int m_RoadsHit, m_RoadsTunnel, m_RoadsShed, m_RoadsBridge, m_RoadsCleared, m_RoadsFallback, m_RoadScans, m_CutOffChanges;

        private void CreateRoads()
        {
            m_RoadQuery = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<Game.Net.SubLane>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<Game.Simulation.TerrainSystem>();   // the bridge test's terrain heights
            m_Ribbons = World.GetOrCreateSystemManaged<TrailRibbonSystem>();   // the snow on a hit deck (SkiHazardSystem.Deck.cs)
            CreateTracks();   // tracks and paths (SkiHazardSystem.Tracks.cs)
        }

        private void ResetRoads()
        {
            m_RoadDebris.Clear();
            m_CutOff.Clear();
            m_CutOffRoad.Clear();
            ClearDecks();
            m_CutOffRevision++;
            m_RoadsHit = m_RoadsTunnel = m_RoadsShed = m_RoadsBridge = m_RoadsCleared = m_RoadsFallback = m_RoadScans = m_CutOffChanges = m_RoadShedLookups = 0;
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

        /// <summary>the street (StreetOf) whose debris cuts <paramref name="sign"/> off, Entity.Null when the area is not cut off or the
        /// edge is gone. Main thread (SkiResortStatsSystem's live row).</summary>
        internal static Entity CutOffRoad(Entity sign)
        {
            SkiHazardSystem s = Current;
            if (s == null || !CutOffArea(sign) || !s.m_CutOffRoad.TryGetValue(sign, out Entity road))
                return Entity.Null;
            return road != Entity.Null && s.EntityManager.Exists(road) && !s.EntityManager.HasComponent<Deleted>(road) ? road : Entity.Null;
        }

        /// <summary>the street a road edge belongs to (vanilla Aggregated: the named street, as its label shows it), else the edge.</summary>
        private Entity StreetOf(Entity edge) =>
            EntityManager.TryGetComponent(edge, out Aggregated agg) && agg.m_Aggregate != Entity.Null && EntityManager.Exists(agg.m_Aggregate)
                ? agg.m_Aggregate : edge;

        /// <summary>Slide: debris on every road edge in the corridor (tunnels and shed-covered edges spared). One scan of the road edges.</summary>
        private void RoadDebrisFor(Entity trail, in TrailMemo m, double hours, uint now)
        {
            if (m.Runout == null || m.Runout.Length == 0)
                return;
            m_RoadScans++;
            m_GroundMissing = false;
            float reach = m.HalfWidthM + 5f;
            HazardSlideRules.CorridorBounds(m.Runout, reach, out float2 lo, out float2 hi);
            int fallback = AvalancheRules.FrameIn(now, HazardWorldRules.RoadFallbackHours);
            var samples = new float3[HazardWorldRules.EdgeSamples];
            var ground = new float[HazardWorldRules.EdgeSamples];
            var sheds = new List<ShedBand>();
            var onGround = new List<int>(HazardWorldRules.EdgeSamples);   // the samples that decide debris, for the [raised] line
            var decks = new DeckReach(m, m_Terrain);
            var bridges = new BridgeTally(decks.Size);   // the edges the slide ran under (roads, tracks, paths): one line per slide
            bool changed = false;
            var hit = new List<Entity>(4);   // the edges this slide put debris on, in scan order
            m_DeckFinds.Clear();
            using (NativeArray<Entity> edges = EdgesIn(m_RoadQuery, out NativeArray<Curve> curves))
            using (curves)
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
                    HazardWorldRules.CountSamples(samples, m.Runout, m.HalfWidthM, null, null, out int inside, out _, out _);
                    int underShed = 0, bridged = 0, joints = 0;
                    onGround.Clear();
                    if (inside > 0)
                    {
                        ShedsOver(edges[i], b, sheds);
                        GroundUnder(samples, ground);
                        decks.At(samples, ground);   // how high a deck must stand at each sample to be a bridge for this slide
                        HazardWorldRules.CountSamples(samples, m.Runout, m.HalfWidthM, sheds, ground, out inside, out underShed, out bridged, out joints, onGround, decks.ClearM);
                    }
                    Entity edge = edges[i];
                    RoadEdgeFate fate = HazardWorldRules.EdgeFate(TunnelEdge(edge), inside, underShed, bridged);
                    if (fate == RoadEdgeFate.Miss)
                        continue;
                    // a raised edge (any sample more than BridgeClearanceM up) that got debris, or a bridge spared with a joint on the
                    // ground, prints its heights over the terrain per sample (t = 0 .. 1, "*" in the corridor). The debris text names the
                    // samples that decided it (in the corridor, within the slide's clearance); "*" marks the corridor only, not the clearance.
                    if ((fate == RoadEdgeFate.Debris && HazardWorldRules.AnyRaised(samples, ground)) || (fate == RoadEdgeFate.Bridge && joints > 0))
                        Mod.Log.Info($"Hazard [raised] edge {edge.Index}:{edge.Version} under the avalanche on \"{NameOf(trail)}\": " +
                                     (fate == RoadEdgeFate.Debris ? $"debris ({onGround.Count} sample(s) in the corridor {decks.HighestM:F0} m or less over the terrain: " +
                                                                    $"{HazardWorldRules.DebrisSamplesText(samples, ground, onGround)})" :
                                                                    $"spared as a bridge ({joints} end(s) on the ground at a joint, left to the neighbor edge)") +
                                     $"; heights over the terrain (* in the corridor) {HazardWorldRules.HeightsText(samples, ground, m.Runout, m.HalfWidthM)} m");
                    if (fate == RoadEdgeFate.Bridge)
                    {
                        m_RoadsBridge++;
                        bridges.Note(edge, HazardWorldRules.LowestDeckM(samples, m.Runout, m.HalfWidthM, ground, decks.ClearM), SnowShedRules.HostRoad);
                        continue;
                    }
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
                    if (HazardWorldRules.DeckHit(samples, ground, onGround))
                    {
                        bridges.NoteHit(edge, SnowShedRules.HostRoad);
                        FindDeck(edge, SnowShedRules.HostRoad, samples, onGround, m);   // its snow (SkiHazardSystem.Deck.cs)
                    }
                    if (WearEdge(edge, trail, m.Gate, fallback))
                    {
                        changed = true;
                        hit.Add(edge);
                    }
                    SlowTrackLanes(edge, trail, fallback, "tram road");   // the tram lanes of a hit road (no TrackLane: nothing)
                }
            }
            TrackDebrisFor(trail, m, lo, hi, fallback, samples, ground, sheds, onGround, decks, bridges);   // train / tram edges and paths (SkiHazardSystem.Tracks.cs)
            if (changed)
                RefreshCutOff("debris on a road");
            NoteRoadsHit(trail, m.Gate, hit);
            int until = AvalancheRules.FrameIn(now, hours);
            LayDecks(trail, m.Slide.Until(until), m.Anchor, until, loaded: false);
            bridges.Log(NameOf(trail), m_GroundMissing);
        }

        /// <summary>The query's edges and their curves; for a map slide only those the avalanche map found in its path (m_OnlyEdges).</summary>
        private NativeArray<Entity> EdgesIn(EntityQuery query, out NativeArray<Curve> curves)
        {
            if (m_OnlyEdges == null)
            {
                curves = query.ToComponentDataArray<Curve>(Allocator.Temp);
                return query.ToEntityArray(Allocator.Temp);
            }
            EntityQueryMask mask = query.GetEntityQueryMask();
            var some = new List<Entity>();
            foreach (Entity e in m_OnlyEdges)
                if (EntityManager.Exists(e) && mask.MatchesIgnoreFilter(e))
                    some.Add(e);
            curves = new NativeArray<Curve>(some.Count, Allocator.Temp);
            for (int i = 0; i < some.Count; i++)
                curves[i] = EntityManager.GetComponentData<Curve>(some[i]);   // perf-sync-ok: per edge in a map slide's path (rare); written only when a road is built
            return new NativeArray<Entity>(some.ToArray(), Allocator.Temp);
        }

        /// <summary>How high a deck one slide reaches (HazardWorldRules.ClearanceM). Only a size 4 or 5 slide needs its path here: its size at
        /// each deck comes from the avalanche map's own rule (AvalancheAreaRules.Arrives), so the map and the slide agree.</summary>
        private sealed class DeckReach
        {
            private struct PathPoints : IZonePoints
            {
                public float3[] A;
                public float3 this[int i] => A[i];
            }

            public readonly byte Size;
            public readonly float[] ClearM = new float[HazardWorldRules.EdgeSamples];   // At's answer, one per sample
            private readonly AvalancheZone m_Zone;
            private PathPoints m_Path;

            /// <summary>The highest deck (m) this slide can hit, or BridgeClearanceM.</summary>
            public float HighestM => HazardWorldRules.ClearanceM(Size, Size);

            public DeckReach(in TrailMemo m, Game.Simulation.TerrainSystem terrain)
            {
                Size = m.Slide.m_Size;
                if (AvalancheSizeRules.DeckReachM(Size) <= 0f || m.Path == null || m.Path.Length < 2)
                    return;
                Game.Simulation.TerrainHeightData hd = terrain.GetHeightData();
                if (!hd.isCreated)
                    return;   // no heights: no sample is a bridge either
                var path = new float3[m.Path.Length];
                for (int i = 0; i < path.Length; i++)
                {
                    path[i] = new float3(m.Path[i].x, 0f, m.Path[i].y);
                    path[i].y = Game.Simulation.TerrainUtils.SampleHeight(ref hd, path[i]);
                }
                m_Path = new PathPoints { A = path };
                m_Zone = new AvalancheZone
                {
                    Release = m.Path[0], TopY = path[0].y, LengthM = m.Slide.LengthM, HalfM = m.Slide.HalfWidthM, Size = Size, Count = path.Length,
                };
            }

            public void At(float3[] samples, float[] ground)
            {
                for (int k = 0; k < ClearM.Length; k++)
                    ClearM[k] = m_Path.A != null && HazardWorldRules.Bridged(samples[k].y, ground[k])
                        ? HazardWorldRules.ClearanceM(Size, AvalancheAreaRules.Arrives(ref m_Path, m_Zone, samples[k].xz))
                        : HazardWorldRules.BridgeClearanceM;
            }
        }

        /// <summary>the bridge edges one slide ran under or hit (roads, tracks, paths), for its "Hazard [bridge]" lines.</summary>
        private sealed class BridgeTally
        {
            private readonly byte m_Size;
            private readonly int[] m_ByKind = new int[3], m_HitByKind = new int[3];
            private Entity m_FirstHit;
            private Entity m_First;
            private float m_FirstDeckM = float.NaN;
            private int m_FirstKind = -1;

            public void Note(Entity edge, float lowestDeckM, int kind)
            {
                m_ByKind[kind]++;
                if (m_First != Entity.Null)
                    return;
                m_First = edge;
                m_FirstDeckM = lowestDeckM;
                m_FirstKind = kind;
            }

            public BridgeTally(byte size) => m_Size = size;

            /// <summary>A large slide put debris on this edge's deck.</summary>
            public void NoteHit(Entity edge, int kind)
            {
                m_HitByKind[kind]++;
                if (m_FirstHit == Entity.Null)
                    m_FirstHit = edge;
            }

            public void Log(string trail, bool groundMissing)
            {
                if (m_FirstHit != Entity.Null)
                    Mod.Log.Info($"Hazard [bridge] the size {m_Size} avalanche on \"{trail}\" hit the deck of {m_HitByKind[0] + m_HitByKind[1] + m_HitByKind[2]} bridge edge(s) " +
                                 $"(roads {m_HitByKind[0]}, tracks {m_HitByKind[1]}, paths {m_HitByKind[2]}), the first {m_FirstHit.Index}:{m_FirstHit.Version}");
                int n = m_ByKind[0] + m_ByKind[1] + m_ByKind[2];
                if (n == 0)
                {
                    if (groundMissing)
                        Mod.Log.Info($"Hazard [bridge] the avalanche on \"{trail}\": the terrain heights were not ready, so no edge counted as a bridge");
                    return;
                }
                Mod.Log.Info($"Hazard [bridge] the avalanche on \"{trail}\" ran under {n} bridge edge(s) (roads {m_ByKind[0]}, tracks {m_ByKind[1]}, " +
                             $"paths {m_ByKind[2]}): no debris on them; the first {m_First.Index}:{m_First.Version} " +
                             $"({SnowShedRules.HostKindNames[m_FirstKind].ToLowerInvariant()}, lowest deck {m_FirstDeckM:F1} m over the terrain, " +
                             $"size {m_Size} reaches decks up to {HazardWorldRules.ClearanceM(m_Size, m_Size):F0} m)");
            }
        }

        /// <summary>the terrain height under each sample (TerrainUtils.SampleHeight on the CPU copy of the heightmap cascade,
        /// TerrainSystem.GetHeightData, 1.7.0f1 TerrainSystem.cs:2733-2753: the terrain as the game shaped it, so a road on the ground or on
        /// raised terrain sits on it and a bridge on pillars or retaining walls stands over it, TerrainSystem.cs:1555-1561, :1593-1611).
        /// NaN for every sample while the heightmap is not ready (then no sample is a bridge).</summary>
        private void GroundUnder(float3[] samples, float[] ground)
        {
            Game.Simulation.TerrainHeightData hd = m_Terrain.GetHeightData();
            bool ok = hd.isCreated;
            if (!ok)
                m_GroundMissing = true;
            for (int k = 0; k < samples.Length && k < ground.Length; k++)
                ground[k] = ok ? Game.Simulation.TerrainUtils.SampleHeight(ref hd, samples[k]) : float.NaN;
        }

        private Game.Simulation.TerrainSystem m_Terrain;
        private bool m_GroundMissing;   // this slide's scan found no heightmap (logged once in its bridge line)

        /// <summary>the slide's road event. The first edge's street leads, Streets counts the distinct streets; every hit edge keeps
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
            bool far = m_FarSlide && !cutOff;   // a map slide away from every ski area: its chirp names the street, not the area
            if (far)
                SkiChirpSystem.Current?.OfferMapSlide(trail, lead, SkiChirpRules.SlideStreet);
            if (!far || gate != Entity.Null)
                SkiResortDaySystem.Current?.NoteHazardEvent(gate, SkiDayEventKind.RoadDebris, lead, streets.Count, far ? Entity.Null : trail, cutOff);
        }

        /// <summary>an edge left the list cleared (by a crew or the fallback): the slide's RoadClear event when no edge of that slide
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

        /// <summary>The snow shed edges over a road edge (reverse direction): the net search tree around the road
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
                var it = new XzBoxCollector(area, found);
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
                    // the band is the covered host width, not the net width (the net now spans the wedge too, up to 44 m)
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
            TrackTick(now);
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
                var baseEdge = new Dictionary<Entity, Entity>();   // a base station's edge under debris, per sign (the first seen)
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
            $"roads: scans {m_RoadScans}, edges hit {m_RoadsHit} (tunnels spared {m_RoadsTunnel}, sheds {m_RoadsShed}, bridges {m_RoadsBridge}, shed lookups with a shed {m_RoadShedLookups}), cleared by a crew " +
            $"{m_RoadsCleared}, by the fallback {m_RoadsFallback}, under debris now {m_RoadDebris.Count}, cut-off changes {m_CutOffChanges}";
    }
}
