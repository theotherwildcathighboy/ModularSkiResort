// Keeps the valves of each base station in step with its supply (StationLvRule.Supply and Valves, read by StationLvStubProbe):
// a wire on the low-voltage stub -> the stub nodes carry an ElectricityValveConnection, so ElectricityBuildingGraphSystem (EBGS) accepts
// our owned stub and the station is its own consumer. No wire -> no valves, and the game feeds the station from its road like a house.
// Scheduling (load-bearing): UpdateBefore<PowerBridgeSystem, EBGS> at Modification4B, after RoadConnectionSystem. Our EntityManager writes
// are immediate, so EBGS's job sees them the same frame, and the road demand is counted again in Modification5. Idempotent.
// Touches only nodes owned by our base stations. An exception logs once and stops the system until the next load.
// Engine notes: EngineNotes/PowerBridgeSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class PowerBridgeSystem : GameSystemBase
    {
        // The station prefabs whose stub nodes we bridge are SkiCatalog.Stations (a new station generation adds a row there), resolved per
        // load by the prefab catalog. Missing names are tolerated (WARN per load).
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private ElectricityFlowSystem m_ElectricityFlowSystem;
        private ElectricityRoadConnectionGraphSystem m_RoadGraph;
        private LiftCensusSystem m_Census;         // the station list; resolved lazily, never created

        private EntityQuery m_UpdatedStationQuery; // stations changed this frame
        private EntityQuery m_AllStationQuery;     // every live station (load pass)
        private EntityQuery m_PowerNetChangeQuery; // a wire or a road that carries electricity was built, changed or removed this frame

        private const int LogLinesMax = 64;        // supply lines per load
        private const int FillFramesMax = 30;      // frames to wait for the game's consumer edge after new valves

        private readonly Dictionary<Entity, StationSupply> m_Supply = new Dictionary<Entity, StationSupply>();   // the last one seen (log, DUMP)
        private readonly HashSet<Entity> m_Seen = new HashSet<Entity>();   // the stations of this frame's passes
        private readonly List<Entity> m_StubNodes = new List<Entity>(8);
        private readonly List<Entity> m_FlowEdges = new List<Entity>(8);
        private struct Fill { public Entity Station; public int Frames; }
        private readonly List<Fill> m_Fills = new List<Fill>(4);
        private int m_LogLines, m_Made, m_Taken, m_Filled;

        private bool m_FullPassPending;
        private bool m_Disabled; // tripped by the catch. Re-armed per load
        private ErrorLatch m_Error; // one error with stack per load

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_ElectricityFlowSystem = World.GetOrCreateSystemManaged<ElectricityFlowSystem>();
            m_RoadGraph = World.GetOrCreateSystemManaged<ElectricityRoadConnectionGraphSystem>();

            // No Transformer requirement in the QUERIES: a chunk-level Transformer term once made both queries silently empty, and the TOP
            // station intentionally has no Transformer. The requirement is an explicit per-entity check in the pass loop. The prefab filter is
            // the real selector; Building+SubNet is just the cheap chunk-level narrowing.
            m_UpdatedStationQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<Game.Net.SubNet>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<Created>(),
                    ComponentType.ReadOnly<Updated>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });

            m_AllStationQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<Game.Net.SubNet>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });

            // Every net edge in the electricity graph carries the ElectricityConnection tag (ElectricityEdgeGraphSystem.cs, its edge query).
            m_PowerNetChangeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Net.ElectricityConnection>(), ComponentType.ReadOnly<Edge>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });

            Mod.Log.Info($"{nameof(PowerBridgeSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode != GameMode.Game && mode != GameMode.Editor)
                return;

            // The load pass brings every saved station in step: a wired one keeps its valves (or gets lost ones back), one without a wire
            // loses them and takes its power from its road.
            m_FullPassPending = true;

            m_Disabled = false;
            m_Supply.Clear();
            m_Fills.Clear();
            m_LogLines = m_Made = m_Taken = m_Filled = 0;

            LogStationPrefabs();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(PowerBridgeSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                // The catalog's live station set, validated by the first catalog call of the frame. Empty before the first game / editor load,
                // so the startup main menu returns here.
                HashSet<Entity> stationPrefabs = m_PrefabCatalog.StationPrefabSet;
                if (m_Disabled || stationPrefabs.Count == 0)
                    return; // error-tripped this load, or station prefabs missing. Already logged

                FillConsumers();
                m_Seen.Clear();
                if (m_FullPassPending)
                {
                    m_FullPassPending = false;
                    Pass("load pass", everyStation: true);
                }
                else if (!m_PowerNetChangeQuery.IsEmptyIgnoreFilter)
                {
                    // A wire drawn to a stub or bulldozed off it does not tag the station.
                    Pass("net change", everyStation: true);
                }
                // Also after a net change: a station placed this frame may not be in the census yet.
                if (!m_UpdatedStationQuery.IsEmptyIgnoreFilter)
                    Pass("update", everyStation: false);
            }
            catch (Exception e)
            {
                // Unmissable, with the full stack, once per load. The next load re-arms automatically.
                m_Disabled = true;
                m_Error.Fail(nameof(PowerBridgeSystem), " — lift stations keep the power connections they have until the next game load. Please report this stack", e);
            }
        }

        /// <summary>Brings the valves of every base station (or of the ones changed this frame) in step with its supply. Main-thread
        /// EntityManager on a handful of stations: EBGS must see the writes later this same frame.</summary>
        private void Pass(string label, bool everyStation)
        {
            int seen = 0, made = 0, taken = 0;
            if (m_Census == null)
                m_Census = World.GetExistingSystemManaged<LiftCensusSystem>();
            NativeArray<Entity> entities;
            NativeArray<PrefabRef> prefabs;
            if (everyStation)
            {
                LiftCensusSystem.StationArrays(m_Census, EntityManager, m_AllStationQuery, requireSubNet: true, out entities, out prefabs);
            }
            else
            {
                entities = m_UpdatedStationQuery.ToEntityArray(Allocator.Temp);
                prefabs = m_UpdatedStationQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            }
            using (entities)
            using (prefabs)
            {
                HashSet<Entity> stationPrefabs = m_PrefabCatalog.StationPrefabSet;
                for (int i = 0; i < entities.Length; i++)
                {
                    // Only a base station carries a Transformer and the low-voltage stub. The top station takes no power of its own, and EBGS
                    // would never wire a valve there.
                    if (!stationPrefabs.Contains(prefabs[i].m_Prefab) || !EntityManager.HasComponent<Game.Buildings.Transformer>(entities[i]) ||
                        !m_Seen.Add(entities[i]))
                        continue;
                    seen++;
                    switch (Step(entities[i], label))
                    {
                        case ValveStep.Make: made++; break;
                        case ValveStep.Remove: taken++; break;
                    }
                }
            }
            m_Made += made;
            m_Taken += taken;
            if (made + taken > 0 || label == "load pass")
                Mod.Log.Info($"PowerBridge [{label}]: {seen} base station(s), valves made on {made}, removed from {taken}");
        }

        /// <summary>One base station: read its supply, then make or remove its valves (StationLvRule.Valves).</summary>
        private ValveStep Step(Entity station, string label)
        {
            // No low-voltage stub to read (a station still being built): leave it alone
            if (!StationLvStubProbe.TrySupply(EntityManager, station, out StationSupply supply))
                return ValveStep.Keep;
            CollectStubNodes(station);
            int valves = 0;
            for (int i = 0; i < m_StubNodes.Count; i++)
            {
                if (HasValve(m_StubNodes[i]))
                    valves++;
            }
            ValveStep step = StationLvRule.Valves(supply, EntityManager.HasComponent<Destroyed>(station),
                                                  allValves: valves == m_StubNodes.Count, anyValve: valves > 0,
                                                  connected: EntityManager.HasComponent<ElectricityBuildingConnection>(station));
            LogSupply(station, supply, label);
            if (step == ValveStep.Make)
            {
                for (int i = 0; i < m_StubNodes.Count; i++)
                {
                    if (!HasValve(m_StubNodes[i]))
                        MakeValve(m_StubNodes[i]);
                }
                TagUpdated(station);
                m_Fills.Add(new Fill { Station = station });
            }
            else if (step == ValveStep.Remove)
            {
                for (int i = 0; i < m_StubNodes.Count; i++)
                    RemoveValve(m_StubNodes[i]);
                TagUpdated(station);
                RecountRoad(station);
            }
            return step;
        }

        /// <summary>m_StubNodes = the station's live sub-net nodes whose net prefab carries ElectricityConnectionData (EBGS FindMarkerNodes'
        /// own qualification, without its orphan gate).</summary>
        private void CollectStubNodes(Entity station)
        {
            m_StubNodes.Clear();
            if (!EntityManager.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Net.SubNet> subNets))
                return;
            for (int i = 0; i < subNets.Length; i++)
            {
                Entity node = subNets[i].m_SubNet;
                if (EntityManager.HasComponent<Node>(node) && !EntityManager.HasComponent<Deleted>(node) &&
                    EntityManager.TryGetComponent<PrefabRef>(node, out var prefabRef) &&
                    EntityManager.HasComponent<ElectricityConnectionData>(prefabRef.m_Prefab))
                    m_StubNodes.Add(node);
            }
        }

        private bool HasValve(Entity node) =>
            EntityManager.TryGetComponent<ElectricityValveConnection>(node, out var valve) && valve.m_ValveNode != Entity.Null &&
            EntityManager.Exists(valve.m_ValveNode) && !EntityManager.HasComponent<Deleted>(valve.m_ValveNode);

        /// <summary>A valve flow node (vanilla's own archetype: ElectricityFlowNode + ConnectedFlowEdge) plus the valve component on the net
        /// node. EBGS's CreateOrUpdateMarkerNode does everything else.</summary>
        private void MakeValve(Entity node)
        {
            Entity valveNode;
            // NativeArray overload: the single-entity CreateEntity overload set pulls in ReadOnlySpan, which net48 lacks
            using (var createdEntities = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_ElectricityFlowSystem.nodeArchetype, createdEntities);
                valveNode = createdEntities[0];
            }
            EntityManager.AddComponentData(node, new ElectricityValveConnection { m_ValveNode = valveNode });
        }

        /// <summary>Vanilla's own valve removal (ElectricityGraphDeleteSystem.DeleteValveNodesJob), which skips a node with an owner: the valve
        /// flow node and its flow edges go, the net node keeps its place in the graph.</summary>
        private void RemoveValve(Entity node)
        {
            if (!EntityManager.TryGetComponent<ElectricityValveConnection>(node, out var valve))
                return;
            Entity flow = valve.m_ValveNode;
            if (flow != Entity.Null && EntityManager.Exists(flow) && !EntityManager.HasComponent<Deleted>(flow))
            {
                m_FlowEdges.Clear();
                if (EntityManager.TryGetBuffer(flow, isReadOnly: true, out DynamicBuffer<ConnectedFlowEdge> edges))
                {
                    for (int i = 0; i < edges.Length; i++)
                        m_FlowEdges.Add(edges[i].m_Edge);
                }
                for (int i = 0; i < m_FlowEdges.Count; i++)
                {
                    if (EntityManager.Exists(m_FlowEdges[i]))
                        EntityManager.AddComponent<Deleted>(m_FlowEdges[i]);
                }
                EntityManager.AddComponent<Deleted>(flow);
            }
            EntityManager.RemoveComponent<ElectricityValveConnection>(node);
        }

        /// <summary>EBGS handles a building only when it is tagged. It removes a connection without valves, and wires a new one.</summary>
        private void TagUpdated(Entity station)
        {
            if (!EntityManager.HasComponent<Updated>(station) && !EntityManager.HasComponent<Created>(station))
                EntityManager.AddComponent<Updated>(station);
        }

        /// <summary>EBGS asks for the road's new demand when it makes a connection, not when it removes one. The road graph system reads this
        /// queue in Modification5, after the connection is gone.</summary>
        private void RecountRoad(Entity station)
        {
            if (!StationLvStubProbe.RoadCarries(EntityManager, station))
                return;
            NativeQueue<Entity> queue = m_RoadGraph.GetEdgeUpdateQueue(out JobHandle deps);
            deps.Complete();
            queue.Enqueue(EntityManager.GetComponentData<Building>(station).m_RoadEdge);
        }

        /// <summary>A new connection starts with a consumer edge of capacity 0, and the game writes the capacity only when the station's demand
        /// changes (AdjustElectricityConsumptionSystem). A station that ran on its road already has its demand, so it is written here.</summary>
        private void FillConsumers()
        {
            for (int i = m_Fills.Count - 1; i >= 0; i--)
            {
                Fill fill = m_Fills[i];
                bool live = EntityManager.Exists(fill.Station) && !EntityManager.HasComponent<Deleted>(fill.Station);
                if (live && EntityManager.TryGetComponent(fill.Station, out ElectricityBuildingConnection connection) &&
                    connection.m_ConsumerEdge != Entity.Null && EntityManager.TryGetComponent(connection.m_ConsumerEdge, out ElectricityFlowEdge edge) &&
                    EntityManager.TryGetComponent(fill.Station, out ElectricityConsumer consumer))
                {
                    if (edge.m_Capacity != consumer.m_WantedConsumption)
                    {
                        edge.m_Capacity = consumer.m_WantedConsumption;
                        EntityManager.SetComponentData(connection.m_ConsumerEdge, edge);
                        m_Filled++;
                    }
                    m_Fills.RemoveAt(i);
                    continue;
                }
                if (live && ++fill.Frames < FillFramesMax)
                {
                    m_Fills[i] = fill;
                    continue;
                }
                if (live)
                    Mod.Log.Warn($"PowerBridge: base station {SkiLog.Ent(fill.Station)} got valves but no consumer connection in {FillFramesMax} frames");
                m_Fills.RemoveAt(i);
            }
        }

        private void LogSupply(Entity station, StationSupply supply, string label)
        {
            bool known = m_Supply.TryGetValue(station, out StationSupply last);
            if (known && last == supply)
                return;
            m_Supply[station] = supply;
            if (++m_LogLines <= LogLinesMax)
                Mod.Log.Info($"PowerBridge [{label}]: base station {SkiLog.Ent(station)} {(known ? last + " -> " : "")}{supply}: {StationLvRule.Describe(supply)}" +
                             (m_LogLines == LogLinesMax ? $" (the last of {LogLinesMax} lines this load; the DUMP has the state)" : ""));
        }

        /// <summary>DUMP: each base station's last supply and the counts of this load.</summary>
        internal void AppendDump(System.Text.StringBuilder sb)
        {
            sb.Append("  power bridge: disabled ").Append(m_Disabled).Append(", valves made on ").Append(m_Made).Append(", removed from ").Append(m_Taken)
              .Append(", consumer edges filled ").Append(m_Filled).Append(", waiting ").Append(m_Fills.Count).Append(';');
            foreach (KeyValuePair<Entity, StationSupply> kv in m_Supply)
            {
                if (EntityManager.Exists(kv.Key))
                    sb.Append(' ').Append(SkiLog.Ent(kv.Key)).Append(": ").Append(kv.Value).Append(';');
            }
            sb.Append('\n');
        }

        // Per-load lines of this system. SkiPrefabCatalogSystem resolves the names (its "PrefabCatalog [arm]" line lists every prefab FOUND
        // or MISSING). The station set is the catalog's (every lift type's terminals; a transformer-less station is skipped in
        // Pass). The per-station "not found" WARN fires for expected rows only (StationDef.Expected). Pending stations (designed,
        // not imported yet) get one Info line per load.
        private void LogStationPrefabs()
        {
            HashSet<Entity> stationPrefabs = m_PrefabCatalog.StationPrefabSet;
            var found = new System.Text.StringBuilder();
            var pending = new System.Text.StringBuilder();
            IReadOnlyList<StationDef> defs = SkiCatalog.Stations;
            for (int i = 0; i < defs.Count; i++)
            {
                string name = defs[i].Prefab;
                if (m_PrefabCatalog.EntityOf(name) == Entity.Null)
                {
                    if (!defs[i].Expected)
                    {
                        if (pending.Length > 0)
                            pending.Append(", ");
                        pending.Append('\'').Append(name).Append('\'');
                        continue;
                    }
                    Mod.Log.Warn($"{nameof(PowerBridgeSystem)}: station prefab '{name}' not found — " +
                                 "not bridged (asset pack missing or renamed?)");
                    continue;
                }
                if (found.Length > 0)
                    found.Append(", ");
                found.Append('\'').Append(name).Append('\'');
            }

            if (stationPrefabs.Count == 0)
                Mod.Log.Warn($"{nameof(PowerBridgeSystem)}: no station prefabs resolved — power bridging inactive this load");
            else
                Mod.Log.Info($"{nameof(PowerBridgeSystem)}: station prefab(s) {found} from the prefab catalog");
            if (pending.Length > 0)
                Mod.Log.Info($"{nameof(PowerBridgeSystem)}: pending station prefab(s) not imported yet: {pending}");
        }
    }
}
