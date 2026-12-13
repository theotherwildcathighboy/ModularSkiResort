// LvStubMoveSystem - once per load, moves the LV stub, the riser and the player's LV wires of each fixed-grip base station that still
// sits at the shipped corner (on the loading deck) to the prefab's current corner. The pole, the box and the
// insulator anchors already stand there: they are read live from the prefab. What is saved stays behind (LvStubMoveRules header).
// Per FG base station, read from the live prefab rows (so a game whose prefab copy is still the 1.0.x one moves nothing):
//   1. The stub (LvStubMoveRules.Classify). AtShipped: its two nodes, the nodes connected onto its middle and its edge curve move by the
//      prefab-local offset turned by the station; each player edge at a moved node gets its end moved (re-drawn straight when it was,
//      LvStubMoveRules.Recurve) and its new length. Tagged Updated: the moved nodes, the stub edge, the player edges and their far nodes.
//      GeometrySystem, SubObjectSystem and LaneSystem then rebuild them in this frame; LaneSystem.FindAnchors seats the wire ends on the
//      insulators of the station (the node's owner, Game.Net/LaneSystem.cs:2494-2507, the anchors live from the prefab :2424-2470).
//   2. The riser: the station's own LV wire lane still at the 1.0.x riser row gets the prefab row's curve
//      (LvStubMoveRules.RiserRowCurve, the curve LaneSystem would build) and Updated, the outputs of LaneSystem's own kept-lane path
//      (:4737-4793, :2174-2181). A station without a riser lane keeps none: probe P1 (lv-connect/p1) saw a station
//      Updated at Modification4 build none, cause not proven, so no pass creates one. The load line counts those.
// One-time without saved state: a moved stub classifies AtTarget on the next load. One log line per Game load (silence impossible).
// Writes the way vanilla applies a moved node (Game.Tools/ApplyNetSystem.cs:396-399 Node, :457 Curve, Updated :909) and the in-repo
// precedent LiftTowerFitSystem.Write (Node, Curve + m_Length, Updated on the nodes, the edges and both end nodes).
// Scheduling (load-bearing): UpdateAt<LvStubMoveSystem>(Modification1), no anchor to a vanilla system. Every consumer of the tags runs
// later in the same frame (SystemOrder: SubObjectSystem Modification2B, Game.Net.GeometrySystem and LaneSystem Modification4, the search
// trees Modification5) and Cleanup wipes Updated at the frame end. LvServiceBackfillSystem (Modification4) then finds these wires
// tagged already. An exception logs one !!! line with the stack and turns the pass off until the next load.
// Cost: one query over the buildings at the first frame after a load; a handful of component writes per old FG base station.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LvStubMoveSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_StationQuery;
        private bool m_Pending, m_ErrorLogged;

        private readonly Dictionary<Entity, bool> m_IsFgBase = new Dictionary<Entity, bool>();
        private readonly Dictionary<Entity, float3> m_Moved = new Dictionary<Entity, float3>();
        private readonly HashSet<Entity> m_Edges = new HashSet<Entity>();
        private readonly HashSet<Entity> m_Tags = new HashSet<Entity>();

        /// <summary>The last load's counts (the bridge's lvstub op reads it). Empty before the first Game load.</summary>
        internal LvStubMoveRules.Counts LastCounts { get; private set; }

        /// <summary>The last load's log line (the bridge's lvstub op reads it).</summary>
        internal string LastLine { get; private set; } = string.Empty;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_StationQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<Game.Net.SubNet>(),
                    ComponentType.ReadOnly<Game.Objects.Transform>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            Mod.Log.Info($"{nameof(LvStubMoveSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Pending = mode == GameMode.Game;
            m_ErrorLogged = false;
            m_IsFgBase.Clear();
        }

        protected override void OnUpdate()
        {
            if (!m_Pending)
                return;
            m_Pending = false;   // once per load; an exception also ends it until the next load
            try
            {
                var counts = new LvStubMoveRules.Counts();
                Run(ref counts);
                LastCounts = counts;
                LastLine = LvStubMoveRules.LoadLine(counts);
                Mod.Log.Info(LastLine);
            }
            catch (Exception e)
            {
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(LvStubMoveSystem)} EXCEPTION - the FG LV stub move is off until the next load. Please report this stack:\n{e}");
                }
            }
            finally
            {
                m_Moved.Clear();
                m_Edges.Clear();
                m_Tags.Clear();
            }
        }

        private void Run(ref LvStubMoveRules.Counts n)
        {
            using (NativeArray<Entity> all = m_StationQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < all.Length; i++)
                {
                    Entity station = all[i];
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(station).m_Prefab;
                    if (!IsFgBase(prefab))
                        continue;
                    n.Bases++;
                    Game.Objects.Transform t = EntityManager.GetComponentData<Game.Objects.Transform>(station);
                    if (PrefabStubRow(prefab, out float3 rowA, out float3 rowD))
                    {
                        if (LvStubMoveRules.PlanDistance(rowA, LvStubMoveRules.ShippedStubA) <= LvStubMoveRules.MatchM &&
                            LvStubMoveRules.PlanDistance(rowD, LvStubMoveRules.ShippedStubD) <= LvStubMoveRules.MatchM)
                            n.PrefabOld = true;
                        MoveStub(station, t, rowA, rowD, ref n);
                    }
                    else
                    {
                        n.NoRow++;
                    }
                    MoveRiser(station, prefab, t, ref n);
                    FlushTags(ref n);   // per station: a station's writes and its tags land together
                }
            }
        }

        private void FlushTags(ref LvStubMoveRules.Counts n)
        {
            foreach (Entity e in m_Tags)
            {
                if (EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Updated>(e))
                {
                    EntityManager.AddComponent<Updated>(e);
                    n.Tagged++;
                }
            }
            m_Tags.Clear();
        }

        private void MoveStub(Entity station, Game.Objects.Transform t, float3 rowA, float3 rowD, ref LvStubMoveRules.Counts n)
        {
            if (!StubEdge(station, out Entity stub, out Edge edge))
            {
                n.NoStub++;
                return;
            }
            float3 s = LvStubMoveRules.ToLocal(t.m_Position, t.m_Rotation, EntityManager.GetComponentData<Node>(edge.m_Start).m_Position);
            float3 e = LvStubMoveRules.ToLocal(t.m_Position, t.m_Rotation, EntityManager.GetComponentData<Node>(edge.m_End).m_Position);
            switch (LvStubMoveRules.Classify(s, e, rowA, rowD, out bool reversed))
            {
                case LvStubSpot.AtTarget:
                    n.AtTarget++;
                    return;
                case LvStubSpot.Elsewhere:
                    n.Elsewhere++;
                    return;
            }

            // AtShipped: collect every moved node with its world move first, then write.
            LvStubMoveRules.StubDeltas(t.m_Rotation, rowA, rowD, reversed, out float3 startDelta, out float3 endDelta);
            m_Moved.Clear();
            m_Moved[edge.m_Start] = startDelta;
            m_Moved[edge.m_End] = endDelta;
            if (EntityManager.TryGetBuffer(stub, isReadOnly: true, out DynamicBuffer<ConnectedNode> mids))
            {
                var list = new List<ConnectedNode>(mids.Length);
                for (int k = 0; k < mids.Length; k++)
                    list.Add(mids[k]);
                foreach (ConnectedNode cn in list)
                {
                    if (cn.m_Node == Entity.Null || m_Moved.ContainsKey(cn.m_Node) || EntityManager.HasComponent<Deleted>(cn.m_Node))
                        continue;
                    m_Moved[cn.m_Node] = math.lerp(startDelta, endDelta, math.saturate(cn.m_CurvePosition));
                    n.MidNodes++;
                }
            }

            // The player's edges at a moved node (the stub edge is re-curved below).
            m_Edges.Clear();
            foreach (Entity node in m_Moved.Keys)
            {
                if (!EntityManager.TryGetBuffer(node, isReadOnly: true, out DynamicBuffer<ConnectedEdge> connected))
                    continue;
                for (int k = 0; k < connected.Length; k++)
                {
                    Entity ce = connected[k].m_Edge;
                    if (ce != stub && ce != Entity.Null)
                        m_Edges.Add(ce);
                }
            }

            foreach (KeyValuePair<Entity, float3> kv in m_Moved)
            {
                Node node = EntityManager.GetComponentData<Node>(kv.Key);
                node.m_Position += kv.Value;
                EntityManager.SetComponentData(kv.Key, node);
                m_Tags.Add(kv.Key);
            }

            Curve sc = EntityManager.GetComponentData<Curve>(stub);
            float3 a = sc.m_Bezier.a, b = sc.m_Bezier.b, c = sc.m_Bezier.c, d = sc.m_Bezier.d;
            LvStubMoveRules.Blend(ref a, ref b, ref c, ref d, startDelta, endDelta);
            sc.m_Bezier = new Bezier4x3(a, b, c, d);
            sc.m_Length = MathUtils.Length(sc.m_Bezier);
            EntityManager.SetComponentData(stub, sc);
            m_Tags.Add(stub);

            foreach (Entity pe in m_Edges)
            {
                if (EntityManager.HasComponent<Deleted>(pe) || EntityManager.HasComponent<Temp>(pe) ||
                    !EntityManager.TryGetComponent(pe, out Edge pt) || !EntityManager.TryGetComponent(pe, out Curve pc))
                    continue;
                float3 ds = m_Moved.TryGetValue(pt.m_Start, out float3 v0) ? v0 : float3.zero;
                float3 de = m_Moved.TryGetValue(pt.m_End, out float3 v1) ? v1 : float3.zero;
                float hanging = EntityManager.TryGetComponent(pe, out PrefabRef pr) &&
                                EntityManager.TryGetComponent(pr.m_Prefab, out NetGeometryData geo) ? geo.m_Hanging : 0f;
                float3 pa = pc.m_Bezier.a, pb = pc.m_Bezier.b, pcc = pc.m_Bezier.c, pd = pc.m_Bezier.d;
                if (LvStubMoveRules.Recurve(ref pa, ref pb, ref pcc, ref pd, ds, de, hanging))
                    n.StraightEdges++;
                pc.m_Bezier = new Bezier4x3(pa, pb, pcc, pd);
                pc.m_Length = MathUtils.Length(pc.m_Bezier);
                EntityManager.SetComponentData(pe, pc);
                m_Tags.Add(pe);
                m_Tags.Add(pt.m_Start);   // the far node too: its geometry follows the edge (LiftTowerFitSystem.Write precedent)
                m_Tags.Add(pt.m_End);
                n.WireEdges++;
            }
            n.Moved++;
        }

        private void MoveRiser(Entity station, Entity prefab, Game.Objects.Transform t, ref LvStubMoveRules.Counts n)
        {
            if (!PrefabRiserRow(prefab, out Game.Prefabs.SubLane row, out float hanging))
                return;
            LvStubMoveRules.RiserRowCurve(row.m_Curve.a, row.m_Curve.b, row.m_Curve.c, row.m_Curve.d, hanging,
                out float3 ra, out float3 rb, out float3 rc, out float3 rd);
            bool found = false;
            if (EntityManager.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Net.SubLane> lanes))
            {
                var list = new List<Entity>(lanes.Length);
                for (int k = 0; k < lanes.Length; k++)
                    list.Add(lanes[k].m_SubLane);
                foreach (Entity lane in list)
                {
                    if (!EntityManager.TryGetComponent(lane, out PrefabRef pr) || pr.m_Prefab != row.m_Prefab ||
                        EntityManager.HasComponent<Deleted>(lane) || !EntityManager.TryGetComponent(lane, out Curve curve))
                        continue;
                    float3 la = LvStubMoveRules.ToLocal(t.m_Position, t.m_Rotation, curve.m_Bezier.a);
                    float3 ld = LvStubMoveRules.ToLocal(t.m_Position, t.m_Rotation, curve.m_Bezier.d);
                    found = true;
                    LvStubSpot spot = LvStubMoveRules.ClassifyRiser(la, ld, ra, rd, out bool reversed);
                    if (spot != LvStubSpot.AtShipped)
                    {
                        if (spot == LvStubSpot.AtTarget)
                            n.RisersInPlace++;
                        else
                            n.RisersElsewhere++;
                        continue;
                    }
                    var bez = new Bezier4x3(
                        LvStubMoveRules.ToWorld(t.m_Position, t.m_Rotation, reversed ? rd : ra),
                        LvStubMoveRules.ToWorld(t.m_Position, t.m_Rotation, reversed ? rc : rb),
                        LvStubMoveRules.ToWorld(t.m_Position, t.m_Rotation, reversed ? rb : rc),
                        LvStubMoveRules.ToWorld(t.m_Position, t.m_Rotation, reversed ? ra : rd));
                    curve.m_Bezier = bez;
                    curve.m_Length = MathUtils.Length(bez);
                    EntityManager.SetComponentData(lane, curve);
                    m_Tags.Add(lane);
                    n.RisersMoved++;
                }
            }
            if (!found)
                n.RisersNone++;
        }

        /// <summary>The station's own LV stub edge (its first LV sub-net with an Edge).</summary>
        private bool StubEdge(Entity station, out Entity stub, out Edge edge)
        {
            stub = Entity.Null;
            edge = default;
            if (!EntityManager.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Net.SubNet> buffer))
                return false;
            var subNets = new List<Entity>(buffer.Length);
            for (int i = 0; i < buffer.Length; i++)
                subNets.Add(buffer[i].m_SubNet);
            foreach (Entity sub in subNets)
            {
                if (EntityManager.HasComponent<Temp>(sub) || !IsLv(sub) || !EntityManager.TryGetComponent(sub, out Edge e) ||
                    !EntityManager.HasComponent<Node>(e.m_Start) || !EntityManager.HasComponent<Node>(e.m_End))
                    continue;
                stub = sub;
                edge = e;
                return true;
            }
            return false;
        }

        /// <summary>The prefab's LV sub-net row (live), curve a and d, prefab-local.</summary>
        private bool PrefabStubRow(Entity prefab, out float3 a, out float3 d)
        {
            a = d = float3.zero;
            if (!EntityManager.TryGetBuffer(prefab, isReadOnly: true, out DynamicBuffer<Game.Prefabs.SubNet> rows))
                return false;
            for (int i = 0; i < rows.Length; i++)
            {
                if (!IsLvPrefab(rows[i].m_Prefab))
                    continue;
                a = rows[i].m_Curve.a;
                d = rows[i].m_Curve.d;
                return true;
            }
            return false;
        }

        /// <summary>The prefab's riser row (live): its two-point utility sub-lane row, and that lane's hanging.</summary>
        private bool PrefabRiserRow(Entity prefab, out Game.Prefabs.SubLane row, out float hanging)
        {
            row = default;
            hanging = 0f;
            if (!EntityManager.TryGetBuffer(prefab, isReadOnly: true, out DynamicBuffer<Game.Prefabs.SubLane> rows))
                return false;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].m_NodeIndex.x == rows[i].m_NodeIndex.y ||
                    !EntityManager.TryGetComponent(rows[i].m_Prefab, out UtilityLaneData u))
                    continue;
                row = rows[i];
                hanging = u.m_Hanging;
                return true;
            }
            return false;
        }

        private bool IsFgBase(Entity prefab)
        {
            if (m_IsFgBase.TryGetValue(prefab, out bool known))
                return known;
            bool yes = m_PrefabSystem.TryGetPrefab(prefab, out PrefabBase pb) && pb != null &&
                       string.Equals(pb.name, SkiCatalog.Names.StationFixedGripBase, StringComparison.Ordinal);
            m_IsFgBase[prefab] = yes;
            return yes;
        }

        private bool IsLv(Entity net) =>
            !EntityManager.HasComponent<Deleted>(net) && EntityManager.TryGetComponent(net, out PrefabRef pr) && IsLvPrefab(pr.m_Prefab);

        private bool IsLvPrefab(Entity prefab) =>
            EntityManager.TryGetComponent(prefab, out ElectricityConnectionData c) &&
            c.m_Voltage == Game.Prefabs.ElectricityConnection.Voltage.Low;
    }
}
