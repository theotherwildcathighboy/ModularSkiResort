// A lift station on steep ground joins the end of a lift line. The game joins them only when their height bands touch. Without that the
// line's end tower stays, stands in the station's lot, and the game says "Overlapping items".
// Before CourseSplitSystem this system looks at the station on the object tool. When its stub lies on a loose end of its own lift type, it
// widens the band of the stub's net prefab just enough (StationJoinRules). StationJoinRestoreSystem puts the values back right after
// CourseSplitSystem, in the same frame. So no save, no other net and no other tool ever sees the wider band.
// It also puts the stub of a moved station back to the station's height: a move copies the offset of its old join (StubY).
// No wider band: a station away from a loose end, a line that would run back through the building.
// Engine notes: EngineNotes/StationJoinSystem.md

using System;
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
        private ErrorLatch m_Error, m_RestoreError;   // tripped = off until the next load
        private Entity m_Widened;            // the marker prefab while its band is widened, else Null
        private Bounds1 m_Default, m_Elevated;   // its own bands
        private Entity m_SaidEnd;            // the last line end that got a log line
        private int m_PerfSlot;              // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        /// <summary>A loose end of a lift line under a stub.</summary>
        private struct LooseEnd
        {
            public Entity Node;
            public float Y;
            public Bounds1 Line;   // the line's band there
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

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            Restore();
            base.OnGamePreload(purpose, mode);
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Restore();
            m_SaidEnd = Entity.Null;
        }

        protected override void OnStopRunning()
        {
            Restore();
            base.OnStopRunning();
        }

        protected override void OnDestroy()
        {
            Restore();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(StationJoinSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            Restore();   // a second net: the restore system has done it in the frame before
            if (m_Error.Tripped || m_RestoreError.Tripped || m_CourseQuery.IsEmptyIgnoreFilter || !(m_ToolSystem.activeTool is ObjectToolBaseSystem) ||
                !m_PrefabCatalog.IsResolved)
                return;
            try
            {
                Reach();
            }
            catch (Exception ex)
            {
                Restore();
                m_Error.Fail(nameof(StationJoinSystem), " — a station on steep ground does not join a line's end until the next game load " +
                                                        "(level ground is untouched)", ex);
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
                    if (StationJoinRules.OffStation(course.m_StartPosition.m_Position.y, stationY) ||
                        StationJoinRules.OffStation(course.m_EndPosition.m_Position.y, stationY))
                    {
                        // The net is StrictNodes and StraightEdges: the game makes its curve from these two points.
                        course.m_StartPosition.m_Position.y = course.m_EndPosition.m_Position.y = StationJoinRules.StubY(stationY);
                        EntityManager.SetComponentData(entities[i], course);
                    }
                    if (m_Widened == Entity.Null && TryFindEnd(def, owners[i], course, out LooseEnd end))   // one station is placed at a time
                        Widen(marker, def, stationY, end);
                }
            }
        }

        /// <summary>The loose end of a built line of the station's own lift type under either node of its stub, with the line ahead of it.</summary>
        private bool TryFindEnd(StationDef def, OwnerDefinition owner, NetCourse course, out LooseEnd end)
        {
            end = default;
            float2 a = course.m_StartPosition.m_Position.xz, b = course.m_EndPosition.m_Position.xz, axis = StationAlign.Axis(owner.m_Rotation);
            var area = new Bounds2(math.min(a, b) - StationAlign.AttachTolM, math.max(a, b) + StationAlign.AttachTolM);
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
                        !m_PrefabCatalog.LiftLineTypes.TryGetValue(prefab.m_Prefab, out LiftTypeDef type) || type.Id != def.LiftTypeId ||
                        !EntityManager.TryGetComponent(e, out Composition composition))
                        continue;
                    if (TryEnd(edge.m_Start, edge.m_End, composition.m_StartNode, axis, a, b, out end) ||
                        TryEnd(edge.m_End, edge.m_Start, composition.m_EndNode, axis, a, b, out end))
                        return true;
                }
            }
            finally
            {
                found.Dispose();
            }
            return false;
        }

        private bool TryEnd(Entity node, Entity next, Entity composition, float2 axis, float2 a, float2 b, out LooseEnd end)
        {
            end = default;
            if (!EntityManager.TryGetComponent(node, out Node at) || StationAlign.StubNodeOn(a, b, at.m_Position.xz) == StationAlign.StubNode.None ||
                !EntityManager.TryGetComponent(next, out Node ahead) || StationAlign.LineLeavesBackward(axis, at.m_Position.xz, ahead.m_Position.xz) ||
                !EntityManager.TryGetComponent(composition, out NetCompositionData data) || !IsLoose(node))
                return false;
            end = new LooseEnd { Node = node, Y = at.m_Position.y, Line = data.m_HeightRange };
            return true;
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

        private void Widen(Entity marker, StationDef def, float stationY, LooseEnd end)
        {
            NetGeometryData geometry = EntityManager.GetComponentData<NetGeometryData>(marker);
            float rise = stationY - end.Y, maxRise = StationJoinRules.MaxRiseM(def.FrontLocalZ, def.StubTipLocalZ);
            Bounds1 was = geometry.m_DefaultHeightRange;
            var band = new Bounds1(StationJoinRules.BandMin(was.min, end.Line.max, rise, maxRise),
                                   StationJoinRules.BandMax(was.max, end.Line.min, rise, maxRise));
            if (m_SaidEnd != end.Node)
            {
                m_SaidEnd = end.Node;
                Mod.Log.Info($"{Tag}: {def.Prefab} on the loose line end {end.Node.Index}:{end.Node.Version}, {rise:F1} m over it (limit +-{maxRise:F1}), " +
                             $"line band {end.Line.min:F1}..{end.Line.max:F1}: stub band {was.min:F1}..{was.max:F1} -> {band.min:F1}..{band.max:F1}");
            }
            if (!(band.min < was.min) && !(band.max > was.max))
                return;
            m_Default = was;
            m_Elevated = geometry.m_ElevatedHeightRange;
            m_Widened = marker;
            geometry.m_DefaultHeightRange = band;
            geometry.m_ElevatedHeightRange = new Bounds1(math.min(m_Elevated.min, band.min), math.max(m_Elevated.max, band.max));
            EntityManager.SetComponentData(marker, geometry);
        }

        /// <summary>Puts the stub's own band back. Nothing to do when it is not widened. Main thread: the write waits for the jobs that read it.</summary>
        internal void Restore()
        {
            if (m_Widened == Entity.Null)
                return;
            Entity marker = m_Widened;
            m_Widened = Entity.Null;
            try
            {
                if (!EntityManager.TryGetComponent(marker, out NetGeometryData geometry))
                    return;
                geometry.m_DefaultHeightRange = m_Default;
                geometry.m_ElevatedHeightRange = m_Elevated;
                EntityManager.SetComponentData(marker, geometry);
            }
            catch (Exception ex)
            {
                m_Widened = marker;   // the next call tries again
                m_RestoreError.Fail(nameof(StationJoinSystem), " — the stub of the lift stations keeps a longer reach; no further change until the next " +
                                                               "game load", ex);
            }
        }
    }

    /// <summary>Puts the stub's band back right after CourseSplitSystem has read it (Mod.cs: UpdateAfter CourseSplitSystem at PostTool).</summary>
    public sealed partial class StationJoinRestoreSystem : GameSystemBase
    {
        private StationJoinSystem m_Join;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Join = World.GetOrCreateSystemManaged<StationJoinSystem>();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(StationJoinRestoreSystem), perfT0);
        }

        private void OnUpdateBody() => m_Join.Restore();
    }
}
