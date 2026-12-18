// The loop cache's cable-lane harvest. BuildLoopCache step 2 calls HarvestCableLanes. Both paths sort by lane entity (LiftLaneHarvest ORDER).
//   SCOPED (normal): the census's line edges + end nodes (LiftCensusSystem.CopyLineOwners), their SubLane buffers, the full scan's filter
//     lane by lane (LiftLaneHarvest.Scoped, Loop movers). O(lift edges). The census builds at Modification4B before this system (Mod.cs
//     anchor) and rebuilds the same frame on a lift edge Created / Deleted. Updated-only edits do not change the edge set (curves are read live).
//   FULL (fallback): the city-wide utility-lane scan (m_LaneQuery): census not registered, not armed (Editor) or not built yet.
//   One "[cost] lane harvest" line per load names the path.
// Stations and carriers follow the same rule (CollectStations, CollectCarriers: the census's stations and its SubObject buffers, else the
// city-wide walks), so a watchdog rebuild costs what the lifts cost. Both paths list them in entity order.

using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem
    {
        private readonly List<Entity> m_HarvestOwners = new List<Entity>();
        private readonly HashSet<Entity> m_HarvestSeen = new HashSet<Entity>();
        private string m_DiagHarvestMode = "-";
        private int m_DiagHarvestOwners, m_DiagHarvestVisited;
        private double m_DiagHarvestMs;

        private struct StationIn
        {
            public Entity Entity;
            public StationDef Def;
            public Transform Transform;
        }

        private readonly List<StationIn> m_StationScratch = new List<StationIn>();
        private readonly List<Entity> m_ScopeScratch = new List<Entity>();
        private ComponentLookup<Transform> m_StationTransformRO;   // OnCreate. The scoped station read: no main-thread wait
        private string m_DiagScopeMode = "-";                      // dev tab: which path the last rebuild took
        private double m_DiagLastRebuildMs;                        // dev tab: the last loop-cache rebuild, whole

        /// <summary>The chairs on the loops of the last rebuild (the perf self-report). Main thread.</summary>
        internal int RosterChairs
        {
            get
            {
                int n = 0;
                for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
                    n += m_LoopCache.m_Loops[l].m_Chairs.Count;
                return n;
            }
        }

        private static readonly System.Comparison<StationIn> s_StationByEntity =
            (a, b) => a.Entity.Index != b.Entity.Index ? a.Entity.Index.CompareTo(b.Entity.Index) : a.Entity.Version.CompareTo(b.Entity.Version);

        /// <summary>The rebuild's stations into m_StationScratch, entity order. With the census built: its station list, each read live
        /// (Exists, not Deleted, a station prefab, the Transform through a read-only lookup, as the city walk's chunk read: no wait on the
        /// jobs that write Transform). Else every building of the city.</summary>
        private void CollectStations(IReadOnlyDictionary<Entity, StationDef> stationDefs)
        {
            m_StationScratch.Clear();
            LiftCensusSystem census = World.GetExistingSystemManaged<LiftCensusSystem>();
            if (census != null && census.CopyStations(m_ScopeScratch))
            {
                m_DiagScopeMode = "scoped (census)";
                m_StationTransformRO.Update(this);
                EntityManager em = EntityManager;
                for (int i = 0; i < m_ScopeScratch.Count; i++)
                {
                    Entity s = m_ScopeScratch[i];
                    if (!em.Exists(s) || em.HasComponent<Deleted>(s) || em.HasComponent<Game.Tools.Temp>(s) ||
                        !em.TryGetComponent(s, out PrefabRef prefab) || !stationDefs.TryGetValue(prefab.m_Prefab, out StationDef def) ||
                        !m_StationTransformRO.TryGetComponent(s, out Transform t))
                        continue;
                    m_StationScratch.Add(new StationIn { Entity = s, Def = def, Transform = t });
                }
                m_ScopeScratch.Clear();
            }
            else
            {
                m_DiagScopeMode = census == null ? "city walk (census not registered)" : "city walk (census not armed or not built)";
                var chunks = m_StationQuery.ToArchetypeChunkArray(Allocator.Temp);
                try
                {
                    var entityHandle = GetEntityTypeHandle();
                    var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                    var transformHandle = GetComponentTypeHandle<Transform>(isReadOnly: true);
                    for (int c = 0; c < chunks.Length; c++)
                    {
                        var entities = chunks[c].GetNativeArray(entityHandle);
                        var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                        var transforms = chunks[c].GetNativeArray(ref transformHandle);
                        for (int i = 0; i < entities.Length; i++)
                        {
                            if (stationDefs.TryGetValue(prefabRefs[i].m_Prefab, out StationDef def))
                                m_StationScratch.Add(new StationIn { Entity = entities[i], Def = def, Transform = transforms[i] });
                        }
                    }
                }
                finally
                {
                    chunks.Dispose();
                }
            }
            m_StationScratch.Sort(s_StationByEntity);
        }

        /// <summary>The rebuild's carriers into <paramref name="chairs"/> (pinnable ones), entity order; a carrier of ours that is not
        /// pinnable (a tram cabin) counts in <paramref name="shuttleCarriers"/>. With the census built: the sub-objects of its lift edges,
        /// nodes and stations (LiftCensusSystem.CopyLiftSubObjects). Else every static owned object of the city (m_AllChairQuery).</summary>
        private void CollectCarriers(IReadOnlyDictionary<Entity, float> drops, IReadOnlyDictionary<Entity, LiftTypeDef> carrierTypes,
                                     NativeList<Entity> chairs, ref int shuttleCarriers)
        {
            LiftCensusSystem census = World.GetExistingSystemManaged<LiftCensusSystem>();
            if (census != null && census.CopyLiftSubObjects(m_ScopeScratch) >= 0)
            {
                EntityManager em = EntityManager;
                for (int i = 0; i < m_ScopeScratch.Count; i++)
                {
                    Entity e = m_ScopeScratch[i];
                    if (!em.TryGetComponent(e, out PrefabRef prefab) || !em.HasComponent<Game.Common.Owner>(e) || !em.HasComponent<Transform>(e))
                        continue;   // m_AllChairQuery's filter (Static, live: CopyLiftSubObjects)
                    if (IsPinnable(drops, carrierTypes, prefab.m_Prefab))
                        chairs.Add(e);
                    else if (drops.ContainsKey(prefab.m_Prefab))
                        shuttleCarriers++;
                }
                m_ScopeScratch.Clear();
                return;
            }
            var chunks = m_AllChairQuery.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var entityHandle = GetEntityTypeHandle();
                var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity prefab = prefabRefs[i].m_Prefab;
                        if (IsPinnable(drops, carrierTypes, prefab))
                            chairs.Add(entities[i]);
                        else if (drops.ContainsKey(prefab))
                            shuttleCarriers++;
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }
            chairs.Sort();
        }

        /// <summary>Per load (MoverReset).</summary>
        private void HarvestReset()
        {
            m_DiagHarvestMode = "-";
            m_DiagHarvestOwners = m_DiagHarvestVisited = 0;
            m_DiagHarvestMs = 0.0;
        }

        private List<LiftLoopCache.CableLane> HarvestCableLanes()
        {
            IReadOnlyDictionary<Entity, LiftTypeDef> lineTypes = m_PrefabCatalog.LiftLineTypes;
            LiftCensusSystem census = World.GetExistingSystemManaged<LiftCensusSystem>();
            int owners = census != null ? census.CopyLineOwners(m_HarvestOwners) : -1;

            if (owners < 0)
            {
                var full = new List<LiftLoopCache.CableLane>();
                long f0 = System.Diagnostics.Stopwatch.GetTimestamp();
                FullLaneScan(lineTypes, full, out int seen, out int hv);
                double fullMs = SkiFrameCost.Ms(f0);
                m_DiagHarvestMode = census == null ? "full scan (census not registered)" : "full scan (census not armed)";
                m_DiagHarvestOwners = 0;
                m_DiagHarvestVisited = seen;
                m_DiagHarvestMs = fullMs;
                if (!m_LaneScanLogged)
                {
                    m_LaneScanLogged = true;
                    Mod.Log.Info($"{nameof(ChairPinSystem)} [cost] lane harvest (first rebuild of the load): {m_DiagHarvestMode}: " +
                                 $"{seen} utility lane(s) in the city, {hv} of an HV lane prefab, {full.Count} kept as chairlift cable " +
                                 $"lane(s), {fullMs:F2} ms");
                }
                return full;
            }

            var scoped = new List<LiftLoopCache.CableLane>();
            long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int visited = LiftLaneHarvest.Scoped(EntityManager, m_HarvestOwners, lineTypes, MoverKind.Loop, scoped, m_HarvestSeen);
            LiftLaneHarvest.SortByLane(scoped);
            double scopedMs = SkiFrameCost.Ms(s0);
            m_DiagHarvestMode = "scoped (census line edges + nodes)";
            m_DiagHarvestOwners = owners;
            m_DiagHarvestVisited = visited;
            m_DiagHarvestMs = scopedMs;
            if (!m_LaneScanLogged)
            {
                m_LaneScanLogged = true;
                Mod.Log.Info($"{nameof(ChairPinSystem)} [cost] lane harvest (first rebuild of the load): scoped {scoped.Count} " +
                             $"chairlift cable lane(s) from {owners} line edge/node owner(s) ({visited} SubLane entries) in {scopedMs:F3} ms");
            }
            return scoped;
        }

        /// <summary>The city-wide scan (m_LaneQuery: every utility lane), sorted by lane. The lane PREFAB is tested first through
        /// the cached lookup (CableLanePrefabs), so only HV-lane-prefab lanes pay for the owner read.</summary>
        private void FullLaneScan(IReadOnlyDictionary<Entity, LiftTypeDef> lineTypes, List<LiftLoopCache.CableLane> lanes,
            out int lanesSeen, out int lanesHv)
        {
            lanesSeen = 0;
            lanesHv = 0;
            // Complete the writers of the query's components first (same pattern as TramShuttleSystem.HarvestLanes).
            m_LaneQuery.CompleteDependency();
            var chunks = m_LaneQuery.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                var entityHandle = GetEntityTypeHandle();
                var laneHandle = GetComponentTypeHandle<Game.Net.Lane>(isReadOnly: true);
                var curveHandle = GetComponentTypeHandle<Curve>(isReadOnly: true);
                var ownerHandle = GetComponentTypeHandle<Game.Common.Owner>(isReadOnly: true);
                var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var laneData = chunks[c].GetNativeArray(ref laneHandle);
                    var curves = chunks[c].GetNativeArray(ref curveHandle);
                    var owners = chunks[c].GetNativeArray(ref ownerHandle);
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    lanesSeen += entities.Length;
                    for (int i = 0; i < entities.Length; i++)
                    {
                        if (!CableLanePrefabs.IsHighVoltage(EntityManager, prefabRefs[i].m_Prefab))
                            continue;
                        lanesHv++;
                        Entity ownerEntity = owners[i].m_Owner;
                        if (ownerEntity == Entity.Null ||
                            !EntityManager.TryGetComponent<PrefabRef>(ownerEntity, out var ownerPrefab) ||
                            !lineTypes.TryGetValue(ownerPrefab.m_Prefab, out LiftTypeDef lineDef) || lineDef == null ||
                            lineDef.Mover != MoverKind.Loop)
                            continue;
                        lanes.Add(new LiftLoopCache.CableLane
                        {
                            m_Lane = entities[i],
                            m_Owner = ownerEntity,
                            m_Bezier = curves[i].m_Bezier,
                            m_Start = laneData[i].m_StartNode,
                            m_End = laneData[i].m_EndNode,
                            m_Length = curves[i].m_Length,
                            m_TypeIndex = lineDef.Index,
                        });
                    }
                }
            }
            finally
            {
                chunks.Dispose();
            }
            LiftLaneHarvest.SortByLane(lanes);
        }
    }
}
