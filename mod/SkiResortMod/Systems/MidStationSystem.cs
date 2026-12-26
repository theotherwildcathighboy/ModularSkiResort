// The mid stations of the city: which gondola top station and which gondola base station stand front to front (MidStationRules).
// The hub, the snap and the guests ask here. Of a pair only its summer is saved (SkiSetting.SummerOpen).
// It also feeds the upper base from the lower lift: one edge of the game's own electricity graph from the lower base's connection, so no
// line has to climb the mountain. The game carries, saves and deletes that edge like its own. It stands as long as the pair does.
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
        private bool m_Armed, m_Passed;   // a pass of this load ran
        private int m_SeenRevision = -1, m_Wait;
        private ComponentLookup<Transform> m_TransformRO;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private readonly List<MidStationRules.Station<Entity>> m_Stations = new List<MidStationRules.Station<Entity>>(8);
        private readonly List<MidStationRules.Pair<Entity>> m_Pairs = new List<MidStationRules.Pair<Entity>>(4);
        private readonly List<MidStationRules.Pair<Entity>> m_Last = new List<MidStationRules.Pair<Entity>>(4);
        private readonly Dictionary<Entity, Entity> m_PartnerOf = new Dictionary<Entity, Entity>(8);
        private readonly HashSet<Entity> m_Fed = new HashSet<Entity>();      // upper bases that get their power from the lower lift
        private readonly HashSet<Entity> m_FedNow = new HashSet<Entity>();
        private struct StubNode { public Entity Net, Flow; public int Capacity; }
        private readonly List<StubNode> m_Stub = new List<StubNode>(4);     // scratch of the feed pass
        private readonly List<Entity> m_From = new List<Entity>(4), m_Drop = new List<Entity>(4);

        /// <summary>The lower lift's top station and the upper lift's base station of every mid station.</summary>
        internal IReadOnlyList<MidStationRules.Pair<Entity>> Pairs => m_Pairs;

        /// <summary>Counts up when a pair appears or goes.</summary>
        internal int Revision { get; private set; }

        /// <summary>Counts up when a pair appears or goes, and when the player opens or closes one for the summer.</summary>
        internal int SummerRevision { get; private set; }

        /// <summary>The pairs of this load are known (or will not be: the pass failed or this is no city).</summary>
        internal bool Known => !m_Armed || m_Error.Tripped || m_Passed;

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

        /// <summary>The angle of the mid station that this station is half of; Straight when it is none.</summary>
        internal MidBend BendOf(Entity station)
        {
            for (int i = 0; i < m_Pairs.Count; i++)
                if (m_Pairs[i].Top == station || m_Pairs[i].Base == station)
                    return m_Pairs[i].Bend;
            return MidBend.Straight;
        }

        /// <summary>The base station of the lift that ends at the front of this base station, or Null.</summary>
        internal Entity LowerBaseOf(Entity upperBase) =>
            m_Census != null && m_PartnerOf.TryGetValue(upperBase, out Entity top) && m_Census.TryGetOppositeStation(top, out Entity low) && low != upperBase
                ? low : Entity.Null;

        /// <summary>The upper lift's base station in front of the top station of the lift from this base, or Null.</summary>
        internal Entity UpperBaseOf(Entity lowerBase) =>
            m_Census != null && lowerBase != Entity.Null && m_Census.TryGetOppositeStation(lowerBase, out Entity top) &&
            m_PartnerOf.TryGetValue(top, out Entity upper) && upper != lowerBase ? upper : Entity.Null;

        /// <summary>The player has the pair above this lower base open in summer (SkiSetting.SummerOpen).</summary>
        internal bool SummerOpen(Entity lowerBase) =>
            MidStationRules.SummerRides && EntityManager.TryGetSetting(lowerBase, SkiSetting.SummerOpen, out int open) && open != 0;

        internal void SetSummerOpen(Entity lowerBase, bool open)
        {
            EntityManager.SetSetting(lowerBase, SkiSetting.SummerOpen, open ? 1 : 0);   // perf-sync-ok: a click, and once per pair
            SummerRevision++;
        }

        /// <summary>The cabins of the pair with this upper base may run through (ChairPinSystem.Seam.cs). Two gondolas that stood together in a save from
        /// before that stay as they were, until one of the two stations is built or moved there again.</summary>
        internal bool RidesThrough(Entity upperBase)
        {
            Entity lower = LowerBaseOf(upperBase);
            return lower != Entity.Null && !(EntityManager.TryGetSetting(lower, SkiSetting.RideThrough, out int through) && through == 0);
        }

        /// <summary>This lift is half of a pair that the player has open in summer.</summary>
        internal bool OpenInSummer(Entity baseStation, Entity top) =>
            (m_PartnerOf.ContainsKey(top) && SummerOpen(baseStation)) || (m_PartnerOf.ContainsKey(baseStation) && SummerOpen(LowerBaseOf(baseStation)));

        /// <summary>This base station gets its power from the lower lift of its mid station. Before the first pass of a load the saved feed
        /// answers.</summary>
        internal static bool IsFed(EntityManager em, Entity baseStation)
        {
            MidStationSystem mid = em.World.GetExistingSystemManaged<MidStationSystem>();
            return mid != null && (mid.m_Passed && !mid.m_Error.Tripped ? mid.m_Fed.Contains(baseStation) : mid.HasFeed(baseStation));
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Flow = World.GetOrCreateSystemManaged<ElectricityFlowSystem>();
            m_TransformRO = GetComponentLookup<Transform>(isReadOnly: true);
            m_ObjectPrefabs = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            Mod.Log.Info($"{nameof(MidStationSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Passed = false;
            m_SeenRevision = -1;
            m_Wait = 0;
            m_Stations.Clear();
            m_Pairs.Clear();
            m_Last.Clear();
            m_PartnerOf.Clear();
            m_Fed.Clear();
            ForgetBends();
            Revision++;
            SummerRevision++;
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
            if (!m_Armed || m_Error.Tripped || !m_Census.IsArmed || m_Census.Builds == 0 ||
                (m_Census.Revision == m_SeenRevision && --m_Wait > 0))
                return;
            try
            {
                m_SeenRevision = m_Census.Revision;
                m_Wait = PollFrames;
                ReadStations();
                FindPairs();
                SetRideThrough();
                SetSummer();
                Feed();
                StandBends();
                m_Passed = true;
            }
            catch (Exception ex)
            {
                m_Pairs.Clear();
                m_PartnerOf.Clear();
                Revision++;
                SummerRevision++;
                RemoveBends();
                m_Error.Fail(nameof(MidStationSystem), " — two gondolas at a mid station count as two lifts until the next game load", ex);
            }
        }

        private void ReadStations()
        {
            m_Stations.Clear();
            m_TransformRO.Update(this);
            for (int i = 0; i < m_Census.StationCount; i++)
            {
                Entity s = m_Census.StationEntityAt(i);
                if (!EntityManager.Exists(s) || EntityManager.HasComponent<Deleted>(s) || EntityManager.HasComponent<Destroyed>(s) ||
                    !EntityManager.TryGetComponent(s, out PrefabRef prefab) || !m_Census.TryGetStationDef(prefab.m_Prefab, out StationDef def) ||
                    !MidStationRules.CanBeHalf(def) || !m_TransformRO.TryGetComponent(s, out Transform at))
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
                same = m_Pairs[i].Top == m_Last[i].Top && m_Pairs[i].Base == m_Last[i].Base && m_Pairs[i].Bend == m_Last[i].Bend;
            if (same)
                return;
            m_PartnerOf.Clear();
            for (int i = 0; i < m_Pairs.Count; i++)
            {
                m_PartnerOf[m_Pairs[i].Top] = m_Pairs[i].Base;
                m_PartnerOf[m_Pairs[i].Base] = m_Pairs[i].Top;
                Mod.Log.Info($"MidStation: top station {SkiLog.Ent(m_Pairs[i].Top)} and base station {SkiLog.Ent(m_Pairs[i].Base)} stand front to front ({m_Pairs[i].Bend})");
            }
            if (m_Pairs.Count == 0)
                Mod.Log.Info("MidStation: no mid station left");
            Revision++;
            SummerRevision++;
        }

        /// <summary>Which pairs keep their old way (RidesThrough): written before SetSummer gives the pair its row, which no save from before mid
        /// stations has.</summary>
        private void SetRideThrough()
        {
            for (int i = 0; i < m_Pairs.Count; i++)
            {
                Entity lower = LowerBaseOf(m_Pairs[i].Base);
                if (lower == Entity.Null)
                    continue;
                bool known = m_Passed && m_Last.Exists(p => p.Top == m_Pairs[i].Top && p.Base == m_Pairs[i].Base);
                bool chosen = EntityManager.TryGetSetting(lower, SkiSetting.SummerOpen, out _);
                bool old = EntityManager.TryGetSetting(lower, SkiSetting.RideThrough, out int through) && through == 0;
                bool keeps = MidStationRules.KeepsTurning(old, firstPass: !m_Passed, known, chosen);
                if (keeps != old)
                    EntityManager.SetSetting(lower, SkiSetting.RideThrough, keeps ? 0 : 1);   // perf-sync-ok: once per pair
            }
        }

        /// <summary>A pair that appears in play is open in summer. One that a save brings without the choice was built before there was one:
        /// it stays closed until the player opens it. Written once per pair.</summary>
        private void SetSummer()
        {
            for (int i = 0; i < m_Pairs.Count; i++)
            {
                Entity lower = LowerBaseOf(m_Pairs[i].Base);
                if (lower != Entity.Null && !EntityManager.TryGetSetting(lower, SkiSetting.SummerOpen, out _))
                    SetSummerOpen(lower, MidStationRules.OpensInSummer(firstPass: !m_Passed));
            }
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
                sb.Append('\n').Append(m_Pairs[i].Bend).Append(": top ").Append(SkiLog.Ent(m_Pairs[i].Top)).Append(" + base ").Append(SkiLog.Ent(m_Pairs[i].Base))
                  .Append($" at ({bas.At.Position.x:F1}, {bas.At.Position.y:F1}, {bas.At.Position.z:F1}): gap {gap:F2} m, aside {lateral:F2} m, turned {yaw:F2} deg, step {step:F2} m")
                  .Append(", lower lift ").Append(LowerBaseOf(m_Pairs[i].Base) == Entity.Null ? "not complete" : "base " + SkiLog.Ent(LowerBaseOf(m_Pairs[i].Base)))
                  .Append(m_Fed.Contains(m_Pairs[i].Base) ? ", power from the lower lift" : HasOwnPower(m_Pairs[i].Base) ? ", own power" : ", no power")
                  .Append(SummerOpen(LowerBaseOf(m_Pairs[i].Base)) ? ", open in summer" : ", closed in summer")
                  .Append(RidesThrough(m_Pairs[i].Base) ? ", cabins may run through" : ", cabins turn");
            }
            return sb.ToString();
        }

        // ---- power -----------------------------------------------------------------------------------------------------------------

        /// <summary>Every gondola base has exactly the feeds it should have. The upper base of a pair: one from the lower lift, and one from its
        /// own road when it has one (fed, it has valves, and the game then leaves it out of its road's demand). They stay beside a power line of its own: the
        /// game solves one flow over the whole graph, and every building draws through its one consumer edge, so no power counts twice.</summary>
        private void Feed()
        {
            m_FedNow.Clear();
            // A chain of mid stations is fed from below, one lift per round
            for (int round = 0, before = -1; round < m_Pairs.Count && before != m_FedNow.Count; round++)
            {
                before = m_FedNow.Count;
                for (int i = 0; i < m_Pairs.Count; i++)
                {
                    Entity upper = m_Pairs[i].Base;
                    if (m_FedNow.Contains(upper) || !Sources(LowerBaseOf(upper)))
                        continue;
                    StubNodes(upper);
                    if (m_Stub.Count > 0)
                        m_FedNow.Add(upper);
                }
            }
            for (int i = 0; i < m_Stations.Count; i++)
            {
                Entity station = m_Stations[i].Id;
                if (!m_Stations[i].IsBase)
                    continue;
                bool fed = m_FedNow.Contains(station);
                if (!fed || !Sources(LowerBaseOf(station)))
                    m_From.Clear();
                StubNodes(station);
                Entity road = fed ? RoadNode(station) : Entity.Null;
                if (m_From.Contains(road) || AtStub(road))
                    road = Entity.Null;   // the feed starts there already, or the road touches the stub
                KeepFeeds(road, out bool lowerStands, out bool roadStands);
                if (m_Stub.Count > 0)
                {
                    if (m_From.Count > 0 && !lowerStands)
                    {
                        MakeFeed(m_From[0]);
                        Mod.Log.Info($"MidStation: base station {SkiLog.Ent(station)} gets its power from the lower lift");
                    }
                    if (road != Entity.Null && !roadStands)
                        MakeFeed(road);
                }
                if (fed == m_Fed.Contains(station))
                    continue;
                if (!fed)
                    Mod.Log.Info($"MidStation: base station {SkiLog.Ent(station)} gets no power from a lower lift any more");
                if (!EntityManager.HasComponent<Updated>(station))
                    EntityManager.AddComponent<Updated>(station);   // PowerBridgeSystem reads its supply again
            }
            m_Fed.Clear();
            m_Fed.UnionWith(m_FedNow);
        }

        /// <summary>m_From = the nodes of the graph a feed from this lower base may start at: its stub's when a wire or its own feed ends there, else its
        /// road's. False when it has no supply.</summary>
        private bool Sources(Entity lower)
        {
            m_From.Clear();
            if (lower == Entity.Null)
                return false;
            if (m_FedNow.Contains(lower) || HasWire(lower))
            {
                StubNodes(lower);
                for (int i = 0; i < m_Stub.Count; i++)
                    m_From.Add(m_Stub[i].Flow);
            }
            else
            {
                Entity road = RoadNode(lower);
                if (road != Entity.Null)
                    m_From.Add(road);
            }
            return m_From.Count > 0;
        }

        private void MakeFeed(Entity from) =>
            ElectricityGraphUtils.CreateFlowEdge(EntityManager, m_Flow.edgeArchetype, from, m_Stub[0].Flow, FlowDirection.Forward, m_Stub[0].Capacity);

        /// <summary>A power line at the station's own stub, or a powered road. Not StationLvStubProbe: its answer counts the feed.</summary>
        private bool HasOwnPower(Entity station) => HasWire(station) || RoadNode(station) != Entity.Null;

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

        /// <summary>m_Stub = every live node of the station's low-voltage stub with its node in the electricity graph. The game may list them in
        /// another order after a load, so a reader looks at all of them.</summary>
        private void StubNodes(Entity station)
        {
            m_Stub.Clear();
            if (!EntityManager.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Net.SubNet> parts))
                return;
            for (int i = 0; i < parts.Length; i++)
            {
                Entity part = parts[i].m_SubNet;
                if (EntityManager.HasComponent<Node>(part) && TryLowVoltage(part, out ElectricityConnectionData wire) && TryFlowNode(part, out Entity flow))
                    m_Stub.Add(new StubNode { Net = part, Flow = flow, Capacity = wire.m_Capacity });
            }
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

        /// <summary>Goes through the feeds into every node of m_Stub: one from m_From and one from <paramref name="road"/> stay, all others go.
        /// The game's own edges into these nodes come from the stub's valve and from the nets that end there, and they run both ways. A feed runs one way,
        /// so it is known after a load too.</summary>
        private void KeepFeeds(Entity road, out bool lowerStands, out bool roadStands)
        {
            lowerStands = roadStands = false;
            m_Drop.Clear();
            for (int n = 0; n < m_Stub.Count; n++)
            {
                DynamicBuffer<ConnectedFlowEdge> edges = EntityManager.GetBuffer<ConnectedFlowEdge>(m_Stub[n].Flow, isReadOnly: true);
                for (int i = 0; i < edges.Length; i++)
                {
                    if (!IsFeed(edges[i].m_Edge, m_Stub[n], out Entity from))
                        continue;
                    if (!lowerStands && m_From.Contains(from))
                        lowerStands = true;
                    else if (!roadStands && road != Entity.Null && from == road)
                        roadStands = true;
                    else
                        m_Drop.Add(edges[i].m_Edge);
                }
            }
            for (int i = 0; i < m_Drop.Count; i++)
                EntityManager.AddComponent<Deleted>(m_Drop[i]);   // ElectricityGraphReferencesSystem takes it out of both nodes this frame
        }

        /// <summary>A feed ends at the station's stub.</summary>
        private bool HasFeed(Entity station)
        {
            StubNodes(station);
            for (int n = 0; n < m_Stub.Count; n++)
            {
                DynamicBuffer<ConnectedFlowEdge> edges = EntityManager.GetBuffer<ConnectedFlowEdge>(m_Stub[n].Flow, isReadOnly: true);
                for (int i = 0; i < edges.Length; i++)
                    if (IsFeed(edges[i].m_Edge, m_Stub[n], out _))
                        return true;
            }
            return false;
        }

        private bool IsFeed(Entity edge, in StubNode into, out Entity from)
        {
            bool feed = EntityManager.TryGetComponent(edge, out ElectricityFlowEdge flow) && flow.m_End == into.Flow && flow.direction == FlowDirection.Forward &&
                       !EntityManager.HasComponent<Deleted>(edge) && !IsGameEdge(into.Net, flow.m_Start);
            from = feed ? flow.m_Start : Entity.Null;
            return feed;
        }

        /// <summary>One of the game's own edges joins this node of the graph to the stub.</summary>
        private bool AtStub(Entity flowNode)
        {
            for (int n = 0; flowNode != Entity.Null && n < m_Stub.Count; n++)
                if (IsGameEdge(m_Stub[n].Net, flowNode))
                    return true;
            return false;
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
