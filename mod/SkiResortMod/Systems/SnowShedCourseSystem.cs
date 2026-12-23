// A snow shed being drawn takes its height from the road, track or path under it. The vanilla net tool gives every point "terrain plus the
// elevation of the tool" and takes a road's own height only at the road's nodes. This system rewrites the finished definitions, so the
// preview and the built shed are the same: SnowShedLineRules.NodeHeight for the ends, Follow for the edge between them.
// Untouched: a shed with nothing under it, a standing shed (m_Original), a standing node, anything that is no shed.
// Phase: after ToolReadyBarrier at PostTool (Mod.cs), so it sees what CourseSplitSystem made. A "!!!" turns it off until the next load.
// Engine notes: EngineNotes/SnowShedSystem.md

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
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SnowShedCourseSystem : GameSystemBase
    {
        private const string Tag = "Shed";
        private const float HostReachM = 20f;   // the search margin around the shed
        private const CreationFlags NotDrawing = CreationFlags.Permanent | CreationFlags.Select | CreationFlags.Delete | CreationFlags.Upgrade |
                                                 CreationFlags.Relocate | CreationFlags.Hidden;
        private const CoursePosFlags LineFlags = CoursePosFlags.IsParallel | CoursePosFlags.IsRight | CoursePosFlags.IsLeft | CoursePosFlags.IsGrid;

        private Game.Net.SearchSystem m_NetSearch;
        private TerrainSystem m_Terrain;
        private EntityQuery m_CourseQuery;
        private ErrorLatch m_Error;   // tripped = off until the next load
        private bool m_Said;          // one log line per load
        private readonly List<ShedHost> m_Hosts = new List<ShedHost>(8);
        private readonly List<ShedCubic> m_Pieces = new List<ShedCubic>(8);
        private readonly Dictionary<float3, float> m_NodeY = new Dictionary<float3, float>();
        private readonly HashSet<float3> m_NodeOn = new HashSet<float3>();

        protected override void OnCreate()
        {
            base.OnCreate();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_CourseQuery = GetEntityQuery(ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadWrite<NetCourse>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<OwnerDefinition>(), ComponentType.Exclude<Deleted>());
            RequireForUpdate(m_CourseQuery);
            Mod.Log.Info($"{nameof(SnowShedCourseSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Said = false;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SnowShedCourseSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Error.Tripped)
                return;
            try
            {
                Lay();
            }
            catch (Exception ex)
            {
                m_Error.Fail(nameof(SnowShedCourseSystem), " — a new snow shed keeps the height of the vanilla net tool until the next game load " +
                                                           "(standing sheds are untouched)", ex);
            }
        }

        private void Lay()
        {
            using (NativeArray<CreationDefinition> defs = m_CourseQuery.ToComponentDataArray<CreationDefinition>(Allocator.Temp))
            {
                bool any = false;
                for (int i = 0; i < defs.Length && !any; i++)
                    any = Drawn(defs[i]);
                if (!any)
                    return;
                using (NativeArray<Entity> entities = m_CourseQuery.ToEntityArray(Allocator.Temp))
                using (NativeArray<NetCourse> courses = m_CourseQuery.ToComponentDataArray<NetCourse>(Allocator.Temp))
                {
                    var area = new Bounds2(new float2(float.MaxValue), new float2(float.MinValue));
                    for (int i = 0; i < defs.Length; i++)
                    {
                        if (!Drawn(defs[i]))
                            continue;
                        Bounds3 b = MathUtils.Bounds(courses[i].m_Curve);
                        area.min = math.min(area.min, b.min.xz);
                        area.max = math.max(area.max, b.max.xz);
                    }
                    area.min -= HostReachM;
                    area.max += HostReachM;
                    NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle deps);
                    deps.Complete();
                    m_Hosts.Clear();
                    ShedHostFinder.Find(EntityManager, tree, area, m_Hosts, null);
                    if (m_Hosts.Count == 0)
                        return;
                    m_NodeY.Clear();
                    m_NodeOn.Clear();
                    int laid = 0, pieces = 0;
                    TerrainHeightData terrain = m_Terrain.GetHeightData(waitForPending: false);
                    for (int i = 0; i < defs.Length; i++)
                    {
                        if (!Drawn(defs[i]) || !Lay(entities[i], defs[i], courses[i], ref terrain))
                            continue;
                        laid++;
                        pieces += m_Pieces.Count;
                    }
                    if (laid > 0 && !m_Said)
                    {
                        m_Said = true;
                        Mod.Log.Info($"{Tag} [height] the shed being drawn follows what runs under it: {laid} edge(s), {pieces} after the cuts at its nodes");
                    }
                }
            }
        }

        private bool Drawn(CreationDefinition d) =>
            d.m_Original == Entity.Null && d.m_Owner == Entity.Null && (d.m_Flags & NotDrawing) == 0 &&
            SnowShedSystem.IsShedPrefab(EntityManager, d.m_Prefab);

        private bool Lay(Entity e, CreationDefinition def, NetCourse course, ref TerrainHeightData terrain)
        {
            bool fixedStart = course.m_StartPosition.m_Entity != Entity.Null, fixedEnd = course.m_EndPosition.m_Entity != Entity.Null;
            if (course.m_StartPosition.m_Position.Equals(course.m_EndPosition.m_Position))
                return false;
            Bezier4x3 b = MathUtils.Cut(course.m_Curve, new float2(course.m_StartPosition.m_CourseDelta, course.m_EndPosition.m_CourseDelta));
            var c = new ShedCubic(Standing(course.m_StartPosition), b.b, b.c, Standing(course.m_EndPosition));
            bool startOn = Node(ref c.A, c.Tangent(0f).xz, fixedStart), endOn = Node(ref c.D, c.Tangent(1f).xz, fixedEnd);
            if (!SnowShedLineRules.Follow(c, startOn, endOn, fixedStart && fixedEnd, m_Hosts, m_Pieces))
                return false;
            NetGeometryData geo = EntityManager.GetComponentData<NetGeometryData>(def.m_Prefab);
            CoursePos start = course.m_StartPosition;
            for (int i = 0; i < m_Pieces.Count; i++)
            {
                ShedCubic p = m_Pieces[i];
                NetCourse part = course;
                part.m_Curve = new Bezier4x3(p.A, p.B, p.C, p.D);
                part.m_StartPosition = start;
                part.m_EndPosition = i == m_Pieces.Count - 1 ? course.m_EndPosition : Middle(course, p.D, p.Tangent(1f));
                part.m_StartPosition.m_Position = p.A;
                part.m_EndPosition.m_Position = p.D;
                part.m_StartPosition.m_CourseDelta = 0f;
                part.m_EndPosition.m_CourseDelta = 1f;
                part.m_Length = MathUtils.Length(part.m_Curve);
                part.m_StartPosition.m_Elevation = Elevation(part.m_Curve, 0f, geo, ref terrain);
                part.m_Elevation = Elevation(part.m_Curve, 0.5f, geo, ref terrain);
                part.m_EndPosition.m_Elevation = Elevation(part.m_Curve, 1f, geo, ref terrain);
                start = part.m_EndPosition;
                if (i == 0)
                {
                    EntityManager.SetComponentData(e, part);
                    continue;
                }
                CreationDefinition more = def;
                more.m_RandomSeed += 1000 + i;
                Entity next = EntityManager.CreateEntity();
                EntityManager.AddComponentData(next, more);
                EntityManager.AddComponentData(next, part);
                EntityManager.AddComponentData(next, default(Updated));
            }
            return true;
        }

        /// <summary>Where the end of a course really comes to lie. On a standing node, or on a split edge, GenerateNodesSystem takes the place of
        /// that node or edge. The course itself carries the terrain's height there when the node has no elevation (under 4 m).</summary>
        private float3 Standing(CoursePos pos)
        {
            if (EntityManager.TryGetComponent(pos.m_Entity, out Game.Net.Node node))
                return node.m_Position;
            return EntityManager.TryGetComponent(pos.m_Entity, out Curve curve) ? MathUtils.Position(curve.m_Bezier, pos.m_SplitPosition) : pos.m_Position;
        }

        /// <summary>The height of a node, once per place: two edges of the drawing meet only when their node is the same to the bit.</summary>
        private bool Node(ref float3 p, float2 dir, bool isFixed)
        {
            if (isFixed)
                return false;
            float3 key = p;
            if (!m_NodeY.TryGetValue(key, out float y))
            {
                if (SnowShedLineRules.NodeHeight(p, dir, m_Hosts, out y))
                    m_NodeOn.Add(key);
                m_NodeY[key] = y;
            }
            p.y = y;
            return m_NodeOn.Contains(key);
        }

        /// <summary>A node between two pieces of one course, as CourseSplitSystem.CutCourse makes it.</summary>
        private static CoursePos Middle(NetCourse course, float3 at, float3 tangent) => new CoursePos
        {
            m_Position = at,
            m_Rotation = NetUtils.GetNodeRotation(tangent),
            m_Flags = (course.m_StartPosition.m_Flags & LineFlags) | CoursePosFlags.FreeHeight,
            m_ParentMesh = course.m_StartPosition.m_ParentMesh == course.m_EndPosition.m_ParentMesh ? course.m_StartPosition.m_ParentMesh : -1,
        };

        /// <summary>The height over the terrain on both sides (CourseSplitSystem.CalculateElevation): it decides between the ground and the
        /// deck piece. Under the net's limit it is 0. A shed cut into the ground counts as standing on it.</summary>
        private static float2 Elevation(Bezier4x3 curve, float t, NetGeometryData geo, ref TerrainHeightData terrain)
        {
            float3 p = MathUtils.Position(curve, t);
            float3 side = default;
            side.xz = math.normalizesafe(MathUtils.Right(MathUtils.Tangent(curve, t).xz)) * (geo.m_DefaultWidth * 0.5f);
            var high = new float2(p.y - TerrainUtils.SampleHeight(ref terrain, p - side), p.y - TerrainUtils.SampleHeight(ref terrain, p + side));
            return math.select(default, high, high >= geo.m_ElevationLimit);
        }
    }

    /// <summary>The roads, tracks and paths a shed can stand over (the height of a new shed, the tooltip).</summary>
    internal static class ShedHostFinder
    {
        /// <summary>The host edges in a box of the net search tree: no Temp, no Deleted, no shed, no tunnel. <paramref name="kinds"/> (may be
        /// null) gets the kind of each. Main thread, the tree's writers must be complete.</summary>
        public static void Find(EntityManager em, NativeQuadTree<Entity, QuadTreeBoundsXZ> tree, Bounds2 area, List<ShedHost> hosts, List<int> kinds)
        {
            var found = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                var it = new XzBoxCollector(area, found);
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (!em.HasComponent<Edge>(e) || em.HasComponent<Temp>(e) || em.HasComponent<Deleted>(e) ||
                        !em.TryGetComponent(e, out PrefabRef pr) || SnowShedSystem.IsShedPrefab(em, pr.m_Prefab) ||
                        !em.TryGetComponent(e, out Curve c) || !em.TryGetComponent(e, out Composition comp))
                        continue;
                    int kind = KindOf(em, e, comp, out float width);
                    if (kind < 0)
                        continue;
                    int n = SnowShedRules.SpineSamples(c.m_Length);
                    var line = new float3[n];
                    for (int j = 0; j < n; j++)
                        line[j] = MathUtils.Position(c.m_Bezier, j / (float)(n - 1));
                    hosts.Add(new ShedHost { Line = line, Half = width * 0.5f });
                    kinds?.Add(kind);
                }
            }
            finally
            {
                found.Dispose();
            }
        }

        /// <summary>The host kind of an edge (the debris test's hosts): a road, a train or tram track, a pedestrian path. -1 for anything else
        /// and for a tunnel (its composition's Tunnel flag).</summary>
        private static int KindOf(EntityManager em, Entity e, Composition comp, out float width)
        {
            width = 0f;
            if (comp.m_Edge == Entity.Null || !em.TryGetComponent(comp.m_Edge, out NetCompositionData data) ||
                (data.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0)
                return -1;
            width = data.m_Width;
            if (em.HasComponent<Road>(e))
                return SnowShedRules.HostRoad;
            if (em.HasComponent<TrainTrack>(e) || em.HasComponent<TramTrack>(e))
                return SnowShedRules.HostTrack;
            return em.HasComponent<PathwayComposition>(comp.m_Edge) ? SnowShedRules.HostPath : -1;
        }
    }
}
