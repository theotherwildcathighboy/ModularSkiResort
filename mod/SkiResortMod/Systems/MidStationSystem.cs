// The mid stations of the city: which gondola top station and which gondola base station stand front to front (MidStationRules).
// The hub, the snap and the guests ask here. Nothing about a pair is saved.
// It also feeds the upper base from the lower lift. An upper base with no power line and no powered road of its own gets one edge of the
// game's own electricity graph from the lower base's connection, so no line has to climb the mountain. The game carries, saves and
// deletes that edge like its own. It goes when the pair ends or the upper base gets its own power.
// Phase (load-bearing): Modification4B, before PowerBridgeSystem (Mod.cs), which reads whether a base is fed.
// Engine notes: EngineNotes/MidStationSystem.md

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
using Unity.Entities;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class MidStationSystem : GameSystemBase
    {
        private const int PollFrames = 32;   // power lines and roads change without a census build

        private LiftCensusSystem m_Census;
        private ElectricityFlowSystem m_Flow;
        private ErrorLatch m_Error;
        private bool m_Armed;
        private int m_SeenRevision = -1, m_Wait;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private readonly List<MidStationRules.Station<Entity>> m_Stations = new List<MidStationRules.Station<Entity>>(8);
        private readonly List<MidStationRules.Pair<Entity>> m_Pairs = new List<MidStationRules.Pair<Entity>>(4);
        private readonly List<MidStationRules.Pair<Entity>> m_Last = new List<MidStationRules.Pair<Entity>>(4);
        private readonly Dictionary<Entity, Entity> m_PartnerOf = new Dictionary<Entity, Entity>(8);
        private readonly HashSet<Entity> m_Fed = new HashSet<Entity>();      // upper bases that get their power from the lower lift
        private readonly HashSet<Entity> m_FedNow = new HashSet<Entity>();
        private readonly List<Entity> m_Drop = new List<Entity>(4);          // FeedEdges scratch

        /// <summary>The lower lift's top station and the upper lift's base station of every mid station.</summary>
        internal IReadOnlyList<MidStationRules.Pair<Entity>> Pairs => m_Pairs;

        /// <summary>Counts up when a pair appears or goes.</summary>
        internal int Revision { get; private set; }

        /// <summary>The pairs of this load are known (or will not be: the pass failed or this is no city).</summary>
        internal bool Known => !m_Armed || m_Error.Tripped || m_SeenRevision >= 0;

        /// <summary>The gondola stations of the last pass, with their places.</summary>
        internal IReadOnlyList<MidStationRules.Station<Entity>> Stations => m_Stations;

        internal bool TryGetStation(Entity station, out MidStationRules.Station<Entity> found)
        {
            for (int i = 0; i < m_Stations.Count; i++)
                if (m_Stations[i].Id == station)
                {
                    found = m_Stations[i];
                    return true;
                }
            found = default;
            return false;
        }

        /// <summary>The other half of a mid station.</summary>
        internal bool TryGetPartner(Entity station, out Entity partner) => m_PartnerOf.TryGetValue(station, out partner);

        /// <summary>The base station of the lift that ends at the front of this base station, or Null.</summary>
        internal Entity LowerBaseOf(Entity upperBase) =>
            m_Census != null && m_PartnerOf.TryGetValue(upperBase, out Entity top) && m_Census.TryGetOppositeStation(top, out Entity low) && low != upperBase
                ? low : Entity.Null;

        /// <summary>The lift between these two stations is one half of a mid station.</summary>
        internal bool HasMid(Entity baseStation, Entity top) => m_PartnerOf.ContainsKey(baseStation) || m_PartnerOf.ContainsKey(top);

        /// <summary>This base station gets its power from the lower lift of its mid station.</summary>
        internal static bool IsFed(EntityManager em, Entity baseStation)
        {
            MidStationSystem mid = em.World.GetExistingSystemManaged<MidStationSystem>();
            return mid != null && mid.m_Fed.Contains(baseStation);
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Flow = World.GetOrCreateSystemManaged<ElectricityFlowSystem>();
            Mod.Log.Info($"{nameof(MidStationSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_SeenRevision = -1;
            m_Wait = 0;
            m_Stations.Clear();
            m_Pairs.Clear();
            m_Last.Clear();
            m_PartnerOf.Clear();
            m_Fed.Clear();
            Revision++;
            if (m_Armed)
                Mod.Log.Info(SkiLog.ArmedLine("MidStation", "MidStation: ARMED — a gondola top station and a gondola base station front to front are one mid station"));
            else
                SkiLogLine.NotArmed("MidStation", mode);
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(MidStationSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Error.Tripped || !m_Census.IsArmed || (m_Census.Revision == m_SeenRevision && --m_Wait > 0))
                return;
            try
            {
                m_SeenRevision = m_Census.Revision;
                m_Wait = PollFrames;
                ReadStations();
                FindPairs();
                Feed();
            }
            catch (Exception ex)
            {
                m_Pairs.Clear();
                m_PartnerOf.Clear();
                Revision++;
                m_Error.Fail(nameof(MidStationSystem), " — two gondolas at a mid station count as two lifts until the next game load", ex);
            }
        }

        private void ReadStations()
        {
            m_Stations.Clear();
            for (int i = 0; i < m_Census.StationCount; i++)
            {
                Entity s = m_Census.StationEntityAt(i);
                if (!EntityManager.Exists(s) || EntityManager.HasComponent<Deleted>(s) || EntityManager.HasComponent<Destroyed>(s) ||
                    !EntityManager.TryGetComponent(s, out PrefabRef prefab) || !m_Census.TryGetStationDef(prefab.m_Prefab, out StationDef def) ||
                    !MidStationRules.CanBeHalf(def) || !EntityManager.TryGetComponent(s, out Transform at))
                    continue;
                m_Stations.Add(new MidStationRules.Station<Entity>
                {
                    Id = s, IsBase = def.Role == StationRole.Base, Def = def,
                    At = new MidStationRules.Pose { Position = at.m_Position, Rotation = at.m_Rotation },
                });
            }
        }

        private void FindPairs()
        {
            m_Last.Clear();
            m_Last.AddRange(m_Pairs);
            MidStationRules.FindPairs(m_Stations, m_Pairs);
            bool same = m_Last.Count == m_Pairs.Count;
            for (int i = 0; same && i < m_Pairs.Count; i++)
                same = m_Pairs[i].Top == m_Last[i].Top && m_Pairs[i].Base == m_Last[i].Base;
            if (same)
                return;
            m_PartnerOf.Clear();
            for (int i = 0; i < m_Pairs.Count; i++)
            {
                m_PartnerOf[m_Pairs[i].Top] = m_Pairs[i].Base;
                m_PartnerOf[m_Pairs[i].Base] = m_Pairs[i].Top;
                Mod.Log.Info($"MidStation: top station {SkiLog.Ent(m_Pairs[i].Top)} and base station {SkiLog.Ent(m_Pairs[i].Base)} stand front to front");
            }
            if (m_Pairs.Count == 0)
                Mod.Log.Info("MidStation: no mid station left");
            Revision++;
        }

        /// <summary>What stands, for the test bridge (op midstation, by reflection).</summary>
        internal string DevRead()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(m_Stations.Count).Append(" gondola station(s), ").Append(m_Pairs.Count).Append(" mid station(s)");
            for (int i = 0; i < m_Pairs.Count; i++)
            {
                MidStationRules.Station<Entity> top = default, bas = default;
                for (int k = 0; k < m_Stations.Count; k++)
                {
                    if (m_Stations[k].Id == m_Pairs[i].Top) top = m_Stations[k];
                    if (m_Stations[k].Id == m_Pairs[i].Base) bas = m_Stations[k];
                }
                if (top.Def == null || bas.Def == null)
                    continue;
                MidStationRules.Measure(top.At, top.Def, bas.At, bas.Def, out float gap, out float lateral, out float yaw, out float step);
                sb.Append("\ntop ").Append(SkiLog.Ent(m_Pairs[i].Top)).Append(" + base ").Append(SkiLog.Ent(m_Pairs[i].Base))
                  .Append($" at ({bas.At.Position.x:F1}, {bas.At.Position.y:F1}, {bas.At.Position.z:F1}): gap {gap:F2} m, aside {lateral:F2} m, turned {yaw:F2} deg, step {step:F2} m")
                  .Append(", lower lift ").Append(LowerBaseOf(m_Pairs[i].Base) == Entity.Null ? "not complete" : "base " + SkiLog.Ent(LowerBaseOf(m_Pairs[i].Base)))
                  .Append(m_Fed.Contains(m_Pairs[i].Base) ? ", power from the lower lift" : HasOwnPower(m_Pairs[i].Base) ? ", own power" : ", no power");
            }
            return sb.ToString();
        }

        // ---- power -----------------------------------------------------------------------------------------------------------------

        /// <summary>Every gondola base has exactly the feed it should have: one edge from the lower lift, or none.</summary>
        private void Feed()
        {
            m_FedNow.Clear();
            // A chain of mid stations is fed from below, one lift per round
            for (int round = 0, before = -1; round < m_Pairs.Count && before != m_FedNow.Count; round++)
            {
                before = m_FedNow.Count;
                for (int i = 0; i < m_Pairs.Count; i++)
                {
                    Entity upper = m_Pairs[i].Base, lower = LowerBaseOf(upper);
                    if (lower != Entity.Null && !HasOwnPower(upper) && (m_FedNow.Contains(lower) || HasOwnPower(lower)))
                        m_FedNow.Add(upper);
                }
            }
            for (int i = 0; i < m_Stations.Count; i++)
            {
                Entity station = m_Stations[i].Id;
                if (!m_Stations[i].IsBase || !TryStubNode(station, out Entity netNode, out Entity node, out ElectricityConnectionData wire))
                    continue;
                Entity source = m_FedNow.Contains(station) ? SourceOf(LowerBaseOf(station)) : Entity.Null;
                bool stands = FeedEdges(netNode, node, source);
                if (source != Entity.Null && !stands)
                {
                    ElectricityGraphUtils.CreateFlowEdge(EntityManager, m_Flow.edgeArchetype, source, node, FlowDirection.Forward, wire.m_Capacity);
                    Mod.Log.Info($"MidStation: base station {SkiLog.Ent(station)} gets its power from the lower lift");
                }
                if (m_FedNow.Contains(station) == m_Fed.Contains(station))
                    continue;
                if (!m_FedNow.Contains(station))
                    Mod.Log.Info($"MidStation: base station {SkiLog.Ent(station)} gets no power from a lower lift any more");
                if (!EntityManager.HasComponent<Updated>(station))
                    EntityManager.AddComponent<Updated>(station);   // PowerBridgeSystem reads its supply again
            }
            m_Fed.Clear();
            m_Fed.UnionWith(m_FedNow);
        }

        /// <summary>A power line at the station's own stub, or a powered road for a station that is not its own consumer. Not StationLvStubProbe: its
        /// answer may count the feed.</summary>
        private bool HasOwnPower(Entity station)
        {
            if (HasWire(station))
                return true;
            return !EntityManager.HasComponent<ElectricityBuildingConnection>(station) && RoadNode(station) != Entity.Null;
        }

        private bool HasWire(Entity station)
        {
            if (!EntityManager.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Net.SubNet> parts))
                return false;
            for (int i = 0; i < parts.Length; i++)
            {
                Entity part = parts[i].m_SubNet;
                if (!IsLowVoltage(part))
                    continue;
                if (EntityManager.TryGetBuffer(part, isReadOnly: true, out DynamicBuffer<ConnectedEdge> edges))
                    for (int k = 0; k < edges.Length; k++)
                        if (IsForeignWire(edges[k].m_Edge, station))
                            return true;
                if (EntityManager.HasComponent<Edge>(part) && EntityManager.TryGetBuffer(part, isReadOnly: true, out DynamicBuffer<ConnectedNode> nodes))
                    for (int k = 0; k < nodes.Length; k++)
                        if (IsForeignWire(nodes[k].m_Node, station))
                            return true;
            }
            return false;
        }

        private bool IsForeignWire(Entity net, Entity station) =>
            IsLowVoltage(net) && !(EntityManager.TryGetComponent(net, out Owner owner) && owner.m_Owner == station);

        private bool IsLowVoltage(Entity net) => TryLowVoltage(net, out _);

        private bool TryLowVoltage(Entity net, out ElectricityConnectionData data)
        {
            data = default;
            return EntityManager.TryGetComponent(net, out PrefabRef prefab) && EntityManager.TryGetComponent(prefab.m_Prefab, out data) &&
                   data.m_Voltage == Game.Prefabs.ElectricityConnection.Voltage.Low && !EntityManager.HasComponent<Deleted>(net) &&
                   !EntityManager.HasComponent<Game.Tools.Temp>(net);
        }

        /// <summary>A live node of the station's low-voltage stub, and its node in the electricity graph.</summary>
        private bool TryStubNode(Entity station, out Entity netNode, out Entity flowNode, out ElectricityConnectionData wire)
        {
            netNode = flowNode = Entity.Null;
            wire = default;
            if (!EntityManager.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Net.SubNet> parts))
                return false;
            for (int i = 0; i < parts.Length; i++)
            {
                Entity part = parts[i].m_SubNet;
                if (!EntityManager.HasComponent<Node>(part) || !TryLowVoltage(part, out wire) || !TryFlowNode(part, out flowNode))
                    continue;
                netNode = part;
                return true;
            }
            return false;
        }

        private bool TryFlowNode(Entity net, out Entity node)
        {
            node = EntityManager.TryGetComponent(net, out ElectricityNodeConnection c) ? c.m_ElectricityNode : Entity.Null;
            return node != Entity.Null && EntityManager.Exists(node) && !EntityManager.HasComponent<Deleted>(node) &&
                   EntityManager.HasBuffer<ConnectedFlowEdge>(node);
        }

        private Entity RoadNode(Entity station) =>
            EntityManager.TryGetComponent(station, out Building b) && b.m_RoadEdge != Entity.Null && !EntityManager.HasComponent<Deleted>(b.m_RoadEdge) &&
            TryFlowNode(b.m_RoadEdge, out Entity node) ? node : Entity.Null;

        /// <summary>Where the lower base takes its own power from: its stub, or its road.</summary>
        private Entity SourceOf(Entity lower) =>
            EntityManager.HasComponent<ElectricityBuildingConnection>(lower) ? TryStubNode(lower, out _, out Entity node, out _) ? node : Entity.Null : RoadNode(lower);

        /// <summary>Removes the feeds into the stub node that do not come from <paramref name="source"/>, and says whether the right one stands.
        /// The game's own edges into this node come from the stub's valve and from the nets that end there, and they run both ways. A feed runs one way,
        /// so it is known after a load too.</summary>
        private bool FeedEdges(Entity netNode, Entity node, Entity source)
        {
            bool stands = false;
            m_Drop.Clear();
            DynamicBuffer<ConnectedFlowEdge> edges = EntityManager.GetBuffer<ConnectedFlowEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity e = edges[i].m_Edge;
                if (!EntityManager.TryGetComponent(e, out ElectricityFlowEdge flow) || flow.m_End != node || flow.direction != FlowDirection.Forward ||
                    EntityManager.HasComponent<Deleted>(e) || IsGameEdge(netNode, flow.m_Start))
                    continue;
                if (flow.m_Start == source && !stands)
                    stands = true;
                else
                    m_Drop.Add(e);
            }
            for (int i = 0; i < m_Drop.Count; i++)
                EntityManager.AddComponent<Deleted>(m_Drop[i]);   // ElectricityGraphReferencesSystem takes it out of both nodes this frame
            return stands;
        }

        private bool IsGameEdge(Entity netNode, Entity start)
        {
            if (EntityManager.TryGetComponent(netNode, out ElectricityValveConnection valve) && valve.m_ValveNode == start)
                return true;
            if (EntityManager.TryGetBuffer(netNode, isReadOnly: true, out DynamicBuffer<ConnectedEdge> nets))
                for (int i = 0; i < nets.Length; i++)
                    if (EntityManager.TryGetComponent(nets[i].m_Edge, out ElectricityNodeConnection c) && c.m_ElectricityNode == start)
                        return true;
            return false;
        }
    }
}
