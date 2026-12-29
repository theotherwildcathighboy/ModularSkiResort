// The hub's Delete lift: takes away one lift, its whole line and its stations. It pays back what the bulldozer would piece by piece
// (NetUtils / ObjectUtils.GetRefundAmount: a share of the price that falls with the age). No undo.
// The lift is the hub's row (LiftCensusSystem), also over a gap in the line. Other lifts stay, and so does a station that a second line uses.
// It waits while a lift is being built (planner queue, one-act lift): closing the tool then would stop that work.
// Frame 1: an open tool goes back to the default tool, so no Temp preview outlives what it was drawn on. Then the delete, once the census has
// no rebuild pending. Scheduling (load-bearing): UpdateBefore<SkiLiftDeleteSystem, SubElementDeleteSystem>(PostTool), as SkiDeleteAllSystem,
// whose header lists what vanilla then cascades. PostTool runs paused too.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Node = Game.Net.Node;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftDeleteSystem : GameSystemBase
    {
        private const int WaitFrames = 120;   // for a pending census rebuild; then the request is dropped

        private LiftCensusSystem m_Census;
        private ResortLiftBuildSystem m_LiftBuild;
        private ToolSystem m_ToolSystem;
        private DefaultToolSystem m_DefaultTool;
        private CitySystem m_City;
        private SimulationSystem m_Simulation;
        private EntityQuery m_Economy;
        private ErrorLatch m_Error;
        private Entity m_Lift, m_Top;
        private int m_Frames = -1;   // since the request, -1 = none
        private string m_Why;
        private readonly List<Entity> m_Edges = new List<Entity>(), m_Stations = new List<Entity>();
        private readonly HashSet<Entity> m_EdgeSet = new HashSet<Entity>(), m_Seen = new HashSet<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_LiftBuild = World.GetOrCreateSystemManaged<ResortLiftBuildSystem>();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_DefaultTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Economy = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
            Mod.Log.Info($"{nameof(SkiLiftDeleteSystem)} created");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Frames = -1;   // a request never crosses a load
            m_Error = default;
        }

        /// <summary>Deletes the lift of the hub row (<paramref name="lift"/>, <paramref name="top"/>) within the next frames. One at a time.</summary>
        internal bool Request(Entity lift, Entity top, string why)
        {
            if (m_Error.Tripped || m_Frames >= 0 || lift == Entity.Null)
                return false;
            m_Lift = lift;
            m_Top = top;
            m_Why = why;
            m_Frames = 0;
            return true;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiLiftDeleteSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Frames < 0)
                return;
            try
            {
                if (m_LiftBuild.QueueBusy)
                {
                    m_Frames = 0;
                    return;
                }
                if (m_Frames++ == 0)
                {
                    if (m_ToolSystem.activeTool != m_DefaultTool)
                        m_ToolSystem.activeTool = m_DefaultTool;
                    return;
                }
                if (!m_Census.TryCopyLift(m_Lift, m_Top, m_Edges, m_Stations, out bool pending))
                {
                    if (pending && m_Frames < WaitFrames)
                        return;
                    m_Frames = -1;
                    Mod.Log.Info($"Lift [delete]: {SkiLog.Ent(m_Lift)} is no lift of the last census ({m_Why}): nothing deleted");
                    return;
                }
                m_Frames = -1;
                Delete();
            }
            catch (Exception e)
            {
                m_Frames = -1;
                m_Error.Fail(nameof(SkiLiftDeleteSystem), " — Delete lift is off until the next game load; the bulldozer still works", e);
            }
        }

        private bool Live(Entity e) => EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Temp>(e);

        private void Delete()
        {
            bool priced = m_Economy.TryGetSingleton(out EconomyParameterData economy);
            uint now = m_Simulation.frameIndex;
            long refund = 0;
            var edges = new NativeList<Entity>(m_Edges.Count, Allocator.Temp);
            var nodes = new NativeList<Entity>(m_Edges.Count + 1, Allocator.Temp);
            var stations = new NativeList<Entity>(2, Allocator.Temp);
            var touch = new NativeList<Entity>(4, Allocator.Temp);
            m_EdgeSet.Clear();
            m_Seen.Clear();
            try
            {
                // 1. Collect everything first. Mutate after (structural changes invalidate buffers)
                foreach (Entity edge in m_Edges)
                {
                    if (!Live(edge) || EntityManager.HasComponent<Owner>(edge) || !EntityManager.HasComponent<Edge>(edge) || !m_EdgeSet.Add(edge))
                        continue;   // an owned one is a station's stub: it goes with the station
                    edges.Add(edge);
                    if (priced && EntityManager.TryGetComponent(edge, out Recent recent))
                        refund += NetUtils.GetRefundAmount(recent, now, economy);
                }
                for (int i = 0; i < edges.Length; i++)
                {
                    Edge e = EntityManager.GetComponentData<Edge>(edges[i]);
                    AddNode(e.m_Start, nodes, touch);
                    AddNode(e.m_End, nodes, touch);
                }
                foreach (Entity station in m_Stations)
                {
                    if (!Live(station) || !m_Seen.Add(station))
                        continue;
                    stations.Add(station);
                    if (priced && EntityManager.TryGetComponent(station, out Recent recent))
                        refund += Game.Objects.ObjectUtils.GetRefundAmount(recent, now, economy);
                }
                // 2. Delete, the vanilla owner-cascade shape, as Delete all (SkiDeleteAllSystem.Run)
                RunAreaEmit.DeleteLikeOwnerCascade(EntityManager, edges);
                RunAreaEmit.DeleteLikeOwnerCascade(EntityManager, nodes);
                RunAreaEmit.DeleteLikeOwnerCascade(EntityManager, stations);
                if (touch.Length > 0)
                    EntityManager.AddComponent<Updated>(touch.AsArray());
                // 3. The money
                Entity city = m_City.City;
                if (refund > 0 && city != Entity.Null && EntityManager.TryGetComponent(city, out PlayerMoney money))
                {
                    money.Add((int)Math.Min(int.MaxValue, refund));
                    EntityManager.SetComponentData(city, money);
                }
                Mod.Log.Info($"Lift [delete]: {SkiLog.Ent(m_Lift)}: {edges.Length} section(s), {nodes.Length} node(s), {stations.Length} station(s), " +
                             $"{refund} refunded, {touch.Length} node(s) of another line kept ({m_Why})");
            }
            finally
            {
                edges.Dispose();
                nodes.Dispose();
                stations.Dispose();
                touch.Dispose();
            }
        }

        /// <summary>An end node of a deleted section: it goes when nothing else uses it (DeleteAllRules.NodeVerdict), else it rebuilds its geometry.</summary>
        private void AddNode(Entity node, NativeList<Entity> nodes, NativeList<Entity> touch)
        {
            if (node == Entity.Null || !m_Seen.Add(node) || !Live(node) || !EntityManager.HasComponent<Node>(node))
                return;
            int count = 0, deleted = 0;
            if (EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> connected))
            {
                for (int k = 0; k < connected.Length; k++)
                {
                    if (EntityManager.HasComponent<Deleted>(connected[k].m_Edge))
                        continue;
                    count++;
                    if (m_EdgeSet.Contains(connected[k].m_Edge))
                        deleted++;
                }
            }
            switch (DeleteAllRules.NodeVerdict(true, EntityManager.HasComponent<Owner>(node), count, deleted))
            {
                case DeleteNodeVerdict.Delete:
                    nodes.Add(node);
                    break;
                case DeleteNodeVerdict.KeepShared:
                    if (!EntityManager.HasComponent<Updated>(node))
                        touch.Add(node);
                    break;
            }
        }
    }
}
