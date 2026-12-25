// A lift station on the object tool snaps to the loose end of a line of its own lift type, and to nothing else.
// The game snaps the station's stub to every net node in reach: the towers inside a line, the ends that have their station, power lines.
// A moved station cannot snap to its own line end, so the next tower of its line took it, from 12 m away.
// Before the tool snaps, this system finds the node the tool would take at this frame's cursor. It clears the snap flag of the stub's tip in the
// station's prefab when that node is not such an end. The station then stands at the cursor. The inner node never snaps.
// Phase (load-bearing): ToolUpdate, before ObjectToolSystem (Mod.cs). Prefab data in memory only, so nothing is saved.
// Engine notes: EngineNotes/StationJoinSystem.md

using System;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game;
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
    public sealed partial class StationSnapSystem : GameSystemBase
    {
        private const float SearchM = 16f;      // ObjectToolSystem.SnapJob: 8 m x its scale of 2, each way around the tip
        private const float SnapScale = 0.5f;   // and 1 / 2 on the distances it compares

        private ToolSystem m_ToolSystem;
        private ObjectToolSystem m_ObjectTool;
        private ToolRaycastSystem m_Raycast;
        private PrefabSystem m_PrefabSystem;
        private Game.Net.SearchSystem m_NetSearch;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private ErrorLatch m_Error;   // tripped = off until the next load
        private Entity m_SaidNode;    // the last node that got a log line
        private int m_PerfSlot;       // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ObjectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            m_Raycast = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            Mod.Log.Info($"{nameof(StationSnapSystem)} created");
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(StationSnapSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped || m_ToolSystem.activeTool != m_ObjectTool || m_ObjectTool.prefab == null || !m_PrefabCatalog.IsResolved)
                return;
            try
            {
                Entity marker = m_PrefabCatalog.MarkerEntity;
                if (marker == Entity.Null || !m_PrefabSystem.TryGetEntity(m_ObjectTool.prefab, out Entity station) ||
                    !m_PrefabCatalog.TryGetStation(station, out StationDef def) || def == null ||
                    !EntityManager.TryGetBuffer(station, isReadOnly: true, out DynamicBuffer<Game.Prefabs.SubNet> rows))
                    return;
                for (int i = 0; i < rows.Length; i++)
                {
                    Game.Prefabs.SubNet row = rows[i];
                    if (row.m_Prefab != marker)
                        continue;
                    bool2 tip = StationJoinRules.TipSnap(row.m_Curve.a.xz, row.m_Curve.d.xz, true);
                    bool2 snaps = tip & TipSnaps(def, marker, row, tip.x);
                    if (math.any(snaps != row.m_Snapping))
                    {
                        row.m_Snapping = snaps;
                        rows = EntityManager.GetBuffer<Game.Prefabs.SubNet>(station);
                        rows[i] = row;
                    }
                    return;   // a station has one stub for its line
                }
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(StationSnapSystem), " — a lift station can snap to a tower inside a line until the next game load", ex);
            }
        }

        /// <summary>The node the object tool would snap the tip to at this cursor is a loose end of the station's lift type, or there is none. The
        /// same candidates and scores as ObjectToolSystem's NetIterator (:566-715): per node the station as it is turned now, and turned
        /// along the node's net.</summary>
        private bool TipSnaps(StationDef def, Entity marker, Game.Prefabs.SubNet row, bool tipIsStart)
        {
            if (!m_Raycast.GetRaycastResult(out RaycastResult hit) || !math.all(math.isfinite(hit.m_Hit.m_HitPosition)) ||
                !EntityManager.TryGetComponent(marker, out NetData stub))
                return true;
            float3 cursor = hit.m_Hit.m_HitPosition;
            NativeList<ControlPoint> points = m_ObjectTool.GetControlPoints(out JobHandle snapping);
            snapping.Complete();
            // The tool keeps the turn of its last snap, so its last point has the turn it starts from.
            quaternion turn = points.Length > 0 ? points[points.Length - 1].m_Rotation : quaternion.identity;
            float3 local = tipIsStart ? row.m_Curve.a : row.m_Curve.d;
            float2 localTangent = NetUtils.GetSubNetSnapTangent(row, tipIsStart, isConnectionMarker: false);
            float2 tangent = math.mul(turn, new float3(localTangent.x, 0f, localTangent.y)).xz;
            float2 tip = (cursor + math.mul(turn, local)).xz;

            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            float best = 0f;   // a score of 0 or less never wins against the cursor's own place
            Entity taken = Entity.Null;
            bool loose = false;
            var found = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                var it = new XzBoxCollector(new Bounds2(tip - SearchM, tip + SearchM), found);
                tree.Iterate(ref it);
                for (int i = 0; i < found.Length; i++)
                {
                    if (!TryNode(found[i], def, stub.m_RequiredLayers, tangent, out float3 at, out float2 along, out bool isLoose))
                        continue;
                    quaternion turned = quaternion.RotateY(MathUtils.RotationAngleSignedRight(localTangent, -along));
                    float score = math.max(Score(cursor, at - math.mul(turn, local), turn), Score(cursor, at - math.mul(turned, local), turned));
                    if (!(score > best))
                        continue;
                    best = score;
                    taken = found[i];
                    loose = isLoose;
                }
            }
            finally
            {
                found.Dispose();
            }
            if (taken == Entity.Null || loose)
                return true;
            if (m_SaidNode != taken)
            {
                m_SaidNode = taken;
                Mod.Log.Info($"StationSnap: {def.Prefab} stays at the cursor: the nearest net node {SkiLog.Ent(taken)} is not a loose end of its lift type");
            }
            return false;
        }

        /// <summary>A net node the stub can snap to: its place, the direction of the net there that the station turns to, and whether it is a loose
        /// end of the station's lift type. An end with a station has the station as its owner.</summary>
        private bool TryNode(Entity node, StationDef def, Layer layers, float2 tangent, out float3 at, out float2 along, out bool isLoose)
        {
            at = default;
            along = default;
            isLoose = false;
            if (!EntityManager.HasComponent<Node>(node) || !EntityManager.TryGetBuffer(node, isReadOnly: true, out DynamicBuffer<ConnectedEdge> edges))
                return false;
            int ends = 0;
            bool snaps = false, ownType = false;
            float least = float.MaxValue;
            for (int i = 0; i < edges.Length; i++)
            {
                Entity e = edges[i].m_Edge;
                if (!EntityManager.TryGetComponent(e, out Edge edge) || (edge.m_Start != node && edge.m_End != node) ||
                    !EntityManager.TryGetComponent(e, out Curve curve) || !EntityManager.TryGetComponent(e, out PrefabRef prefab))
                    continue;
                ends++;
                ownType = m_PrefabCatalog.LiftLineTypes.TryGetValue(prefab.m_Prefab, out LiftTypeDef type) && type.Id == def.LiftTypeId;
                if (!EntityManager.TryGetComponent(prefab.m_Prefab, out NetData net) || (net.m_RequiredLayers & layers) == 0)
                    continue;
                bool starts = edge.m_Start == node;
                float2 dir = math.normalizesafe((starts ? MathUtils.StartTangent(curve.m_Bezier) : -MathUtils.EndTangent(curve.m_Bezier)).xz);
                snaps = true;
                at = starts ? curve.m_Bezier.a : curve.m_Bezier.d;
                float dot = math.dot(tangent, dir);
                if (dot < least)
                {
                    least = dot;
                    along = dir;
                }
            }
            isLoose = ends == 1 && ownType && !EntityManager.HasComponent<Owner>(node);
            return snaps;
        }

        private static float Score(float3 cursor, float3 station, quaternion turn) =>
            ToolUtils.CalculateSnapPriority(0f, 1f, 1f, cursor * SnapScale, station * SnapScale, math.normalizesafe(math.forward(turn).xz)).y;
    }
}
