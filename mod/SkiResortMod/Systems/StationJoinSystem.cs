// A lift station joins the end of a lift line with the tip of its stub, on level and on steep ground.
// StationSnapSystem decides where the object tool snaps the station. This system makes the join.
// Before CourseSplitSystem, the stub of the station on the object tool gets its own place back: a move copies the offset of its old join.
// With a loose end of its own lift type in reach (StationJoinRules), the tip gets that end by name (Join). Otherwise the stub stays free. The
// game's own search for nets to join is off for the stub: it reaches 8 to 11 m and gave the station a line end that stands elsewhere.
// Writes the tool's definitions of this frame only, so nothing is saved.
// Engine notes: EngineNotes/StationJoinSystem.md

using System;
using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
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
    public sealed partial class StationJoinSystem : GameSystemBase
    {
        private const string Tag = "StationJoin";

        private ToolSystem m_ToolSystem;
        private Game.Net.SearchSystem m_NetSearch;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private EntityQuery m_CourseQuery;
        private EntityQuery m_OriginalQuery;   // definitions of standing nets (a moved station's old stub)
        private ErrorLatch m_Error;   // tripped = off until the next load
        private Entity m_SaidEnd;            // the last line end that got a log line
        private int m_SaidAhead;             // and how far it lay ahead of the stub's tip, whole meters
        private readonly List<StationJoinRules.EndEdge<Entity>> m_AtEnd = new List<StationJoinRules.EndEdge<Entity>>(4);   // TryHolder scratch
        private int m_PerfSlot;              // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        /// <summary>A loose end of a lift line under a stub.</summary>
        private struct LooseEnd
        {
            public Entity Node;
            public float3 Pos;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_CourseQuery = GetEntityQuery(ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadOnly<NetCourse>(),
                ComponentType.ReadOnly<OwnerDefinition>(), ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<Deleted>());
            m_OriginalQuery = GetEntityQuery(ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadOnly<NetCourse>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<OwnerDefinition>(), ComponentType.Exclude<Deleted>());
            Mod.Log.Info($"{nameof(StationJoinSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_SaidEnd = Entity.Null;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(StationJoinSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped || !m_PrefabCatalog.IsResolved)
                return;
            try
            {
                if (!m_CourseQuery.IsEmptyIgnoreFilter && m_ToolSystem.activeTool is ObjectToolBaseSystem)
                    Reach();
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(StationJoinSystem), " — a station can be refused at a line's end until the next game load", ex);
            }
        }

        private void Reach()
        {
            Entity marker = m_PrefabCatalog.MarkerEntity;
            if (marker == Entity.Null)
                return;
            using (NativeArray<Entity> entities = m_CourseQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<CreationDefinition> defs = m_CourseQuery.ToComponentDataArray<CreationDefinition>(Allocator.Temp))
            using (NativeArray<OwnerDefinition> owners = m_CourseQuery.ToComponentDataArray<OwnerDefinition>(Allocator.Temp))
            using (NativeArray<NetCourse> courses = m_CourseQuery.ToComponentDataArray<NetCourse>(Allocator.Temp))
            {
                for (int i = 0; i < defs.Length; i++)
                {
                    if (defs[i].m_Prefab != marker || defs[i].m_Original != Entity.Null ||
                        !m_PrefabCatalog.TryGetStation(owners[i].m_Prefab, out StationDef def) || def == null)
                        continue;
                    float stationY = owners[i].m_Position.y;
                    NetCourse course = courses[i];
                    float2 axis = StationAlign.Axis(owners[i].m_Rotation);
                    bool tipIsEnd = StationJoinRules.TipIsEnd(axis, course.m_StartPosition.m_Position.xz, course.m_EndPosition.m_Position.xz);
                    float3 tip = StationAlign.StubTip(owners[i].m_Position, owners[i].m_Rotation, def.StubTipLocalZ, def.StubTipLocalX);
                    float3 inner = StationAlign.StubInner(owners[i].m_Position, owners[i].m_Rotation, def.StubTipLocalZ, def.StubTipLocalX);
                    tip.y = inner.y = StationJoinRules.StubY(stationY);
                    if (math.distance((tipIsEnd ? course.m_EndPosition : course.m_StartPosition).m_Position, tip) > 0.01f ||
                        math.distance((tipIsEnd ? course.m_StartPosition : course.m_EndPosition).m_Position, inner) > 0.01f)
                        Place(ref course, tipIsEnd, tip, inner);
                    // Both flags together: CourseSplitSystem looks for no net to join (:252).
                    course.m_StartPosition.m_Flags |= CoursePosFlags.DisableMerge;
                    course.m_EndPosition.m_Flags |= CoursePosFlags.DisableMerge;
                    if (!TryFindEnd(def, axis, tip.xz, out LooseEnd end))
                    {
                        EntityManager.SetComponentData(entities[i], course);
                        continue;
                    }
                    float rise = stationY - end.Pos.y, maxRise = StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ);
                    bool joins = StationJoinRules.InReach(rise, maxRise);
                    float ahead = math.dot(end.Pos.xz - tip.xz, axis);
                    if (m_SaidEnd != end.Node || m_SaidAhead != (int)math.round(ahead))
                    {
                        m_SaidEnd = end.Node;
                        m_SaidAhead = (int)math.round(ahead);
                        Mod.Log.Info($"{Tag}: {def.Prefab} at the loose line end {end.Node.Index}:{end.Node.Version}, {rise:F1} m over it (limit +-{maxRise:F1}), " +
                                     $"the end {ahead:F1} m ahead of the stub's tip, {(joins ? "joined by name" : "too steep: not joined")}");
                    }
                    if (joins)
                    {
                        NameOldStub(marker, end.Node);
                        Join(ref course, tipIsEnd, tip, axis, end);
                    }
                    EntityManager.SetComponentData(entities[i], course);
                }
            }
        }

        /// <summary>A station that stands here joins a loose line end (MidStationSnapSystem lets it).</summary>
        internal bool HasEndInReach(StationDef def, float3 position, quaternion rotation) => m_PrefabCatalog.MarkerEntity != Entity.Null &&
            TryFindEnd(def, StationAlign.Axis(rotation), StationAlign.StubTip(position, rotation, def.StubTipLocalZ, def.StubTipLocalX).xz, out _);

        /// <summary>The nearest loose end of a built line of the station's own lift type in reach of its stub's tip, with the line ahead of it.</summary>
        private bool TryFindEnd(StationDef def, float2 axis, float2 tip, out LooseEnd end)
        {
            end = default;
            bool any = false;
            const float SearchM = StationJoinRules.OldReachM + StationAlign.AttachTolM;   // over the corner of the farthest reach
            var area = new Bounds2(tip - SearchM, tip + SearchM);
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                var it = new XzBoxCollector(area, found);
                tree.Iterate(ref it);
                for (int i = 0; i < found.Length; i++)
                {
                    Entity e = found[i];
                    if (EntityManager.HasComponent<Temp>(e) || EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Owner>(e) ||
                        !EntityManager.TryGetComponent(e, out Edge edge) || !EntityManager.TryGetComponent(e, out PrefabRef prefab) ||
                        !m_PrefabCatalog.LiftLineTypes.TryGetValue(prefab.m_Prefab, out LiftTypeDef type) || type.Id != def.LiftTypeId)
                        continue;
                    if ((TryEnd(edge.m_Start, edge.m_End, axis, tip, out LooseEnd found1) ||
                         TryEnd(edge.m_End, edge.m_Start, axis, tip, out found1)) &&
                        (!any || math.distancesq(found1.Pos.xz, tip) < math.distancesq(end.Pos.xz, tip)))
                    {
                        end = found1;
                        any = true;
                    }
                }
            }
            finally
            {
                found.Dispose();
            }
            return any;
        }

        private bool TryEnd(Entity node, Entity next, float2 axis, float2 tip, out LooseEnd end)
        {
            end = default;
            if (!EntityManager.TryGetComponent(node, out Node at) || !EntityManager.TryGetComponent(next, out Node ahead) ||
                !StationJoinRules.Takes(tip, axis, at.m_Position.xz, ahead.m_Position.xz, HeldAhead(node, at.m_Position.xz)) || !IsLoose(node))
                return false;
            end = new LooseEnd { Node = node, Pos = at.m_Position };
            return true;
        }

        /// <summary>How far ahead of its station's tip an end stands that a station's stub holds (StationJoinRules.Reaches), 0 for a free one. Only the
        /// station being moved can get it: with any other the end is not loose.</summary>
        private float HeldAhead(Entity node, float2 end) =>
            TryHolder(EntityManager, m_PrefabCatalog.MarkerEntity, node, m_AtEnd, out Entity station) && EntityManager.TryGetComponent(station, out PrefabRef prefab) &&
            m_PrefabCatalog.TryGetStation(prefab.m_Prefab, out StationDef def) && def != null &&
            EntityManager.TryGetComponent(station, out Game.Objects.Transform at)
                ? StationJoinRules.Ahead(def, at.m_Position, at.m_Rotation, end) : 0f;

        /// <summary>The station whose standing stub ends at the node (StationJoinRules.HolderOf).</summary>
        internal static bool TryHolder(EntityManager em, Entity marker, Entity node, List<StationJoinRules.EndEdge<Entity>> scratch, out Entity station)
        {
            scratch.Clear();
            if (em.TryGetBuffer(node, isReadOnly: true, out DynamicBuffer<ConnectedEdge> edges))
                for (int i = 0; i < edges.Length; i++)
                {
                    Entity e = edges[i].m_Edge;
                    if (em.HasComponent<Temp>(e) || em.HasComponent<Deleted>(e) || !em.TryGetComponent(e, out Edge edge) || !em.TryGetComponent(e, out PrefabRef net))
                        continue;
                    bool owned = em.TryGetComponent(e, out Owner owner);
                    scratch.Add(new StationJoinRules.EndEdge<Entity>
                    {
                        EndsThere = edge.m_Start == node || edge.m_End == node, IsStub = net.m_Prefab == marker, HasOwner = owned, Owner = owner.m_Owner,
                    });
                }
            return StationJoinRules.HolderOf(scratch, out station);
        }

        /// <summary>Exactly one edge ends at the node: no tower inside a line, and no end that has its station. The old stub of the station being
        /// moved does not count (CourseSplitSystem leaves it out as well, m_DeletedEntities).</summary>
        private bool IsLoose(Entity node)
        {
            if (!EntityManager.TryGetBuffer(node, isReadOnly: true, out DynamicBuffer<ConnectedEdge> edges))
                return false;
            int ends = 0;
            for (int i = 0; i < edges.Length; i++)
                if (EntityManager.TryGetComponent(edges[i].m_Edge, out Edge e) && (e.m_Start == node || e.m_End == node) &&
                    !EntityManager.HasComponent<Temp>(edges[i].m_Edge) && !EntityManager.HasComponent<Deleted>(edges[i].m_Edge) &&
                    !(EntityManager.HasComponent<Owner>(edges[i].m_Edge) && Leaves(edges[i].m_Edge)))
                    ends++;
            return ends == 1;
        }

        /// <summary>The tool's definitions of this frame delete the standing edge.</summary>
        private bool Leaves(Entity edge)
        {
            using (NativeArray<CreationDefinition> defs = m_OriginalQuery.ToComponentDataArray<CreationDefinition>(Allocator.Temp))
                for (int i = 0; i < defs.Length; i++)
                    if (defs[i].m_Original == edge && (defs[i].m_Flags & CreationFlags.Delete) != 0)
                        return true;
            return false;
        }

        /// <summary>Gives the stub's tip the line's end as its node and keeps the inner node free, behind the end.</summary>
        private static void Join(ref NetCourse course, bool tipIsEnd, float3 tip, float2 axis, LooseEnd end)
        {
            if (tipIsEnd)
                course.m_EndPosition.m_Entity = end.Node;
            else
                course.m_StartPosition.m_Entity = end.Node;
            float2 inner = StationJoinRules.JoinedInner(tip.xz, axis, end.Pos.xz);
            Place(ref course, tipIsEnd, end.Pos, new float3(inner.x, tip.y, inner.y));
        }

        /// <summary>Puts the two nodes of the stub's course at these places, with a straight curve between them.</summary>
        private static void Place(ref NetCourse course, bool tipIsEnd, float3 tip, float3 inner)
        {
            course.m_StartPosition.m_Position = tipIsEnd ? inner : tip;
            course.m_EndPosition.m_Position = tipIsEnd ? tip : inner;
            course.m_Curve = NetUtils.StraightCurve(course.m_StartPosition.m_Position, course.m_EndPosition.m_Position);
            course.m_Length = MathUtils.Length(course.m_Curve);
        }

        /// <summary>A station moved a little joins the line end that its old stub still holds. The old stub's delete definition names no prefab, and
        /// then the preview can take the end for a plain line end with a tower in the station's lot (StationJoinRules.NamesOldStub).</summary>
        private void NameOldStub(Entity marker, Entity end)
        {
            using (NativeArray<Entity> entities = m_OriginalQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<CreationDefinition> defs = m_OriginalQuery.ToComponentDataArray<CreationDefinition>(Allocator.Temp))
                for (int i = 0; i < defs.Length; i++)
                {
                    CreationDefinition def = defs[i];
                    if (!EntityManager.TryGetComponent(def.m_Original, out Edge edge) || !EntityManager.TryGetComponent(def.m_Original, out PrefabRef net) ||
                        !EntityManager.TryGetComponent(def.m_Original, out Owner owner) || !EntityManager.TryGetComponent(owner.m_Owner, out PrefabRef station) ||
                        !StationJoinRules.NamesOldStub((def.m_Flags & CreationFlags.Delete) != 0, def.m_Prefab != Entity.Null, net.m_Prefab == marker,
                            m_PrefabCatalog.IsStation(station.m_Prefab), edge.m_Start == end || edge.m_End == end))
                        continue;
                    def.m_Prefab = marker;
                    EntityManager.SetComponentData(entities[i], def);
                }
        }
    }
}
