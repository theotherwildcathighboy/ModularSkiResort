// The tool behind op "liftpreview" (TestBridgeSystem.LiftPreview.cs): both stations of a lift and the courses of its line as ONE preview of
// the game. A tool, because the game takes definitions only from the active tool. It derives from ObjectToolBaseSystem for CreateDefinitions,
// which writes a building with its sub-nets, and because the ski mod sets the stub's exact place for such tools (StationJoinSystem).
// First a preview of the stations alone, for the stub nodes and as the control. Then all together, `repeat` times: the game joins two courses
// at equal positions, and the last one read gives the node its owner (GenerateNodesSystem.cs, CollectUpdatesJob). A parallel job fills that list.
// It changes nothing until `apply`.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public sealed partial class LiftPreviewProbeTool : ObjectToolBaseSystem
    {
        internal enum Step { Idle, EmitStations, SeeStations, EmitAll, SeeAll, Hold, Applied, Watch, Done }

        internal sealed class Plan
        {
            public Entity BasePrefab, TopPrefab, LinePrefab;
            public float3 BaseAt, TopAt;
            public quaternion BaseTurn, TopTurn;
            public float2 BaseTip, TopTip;
            public float SpanM, TowerM;
            public int Repeat;
        }

        private const int TimeoutFrames = 30;    // no preview after this many frames: the game made none
        private const int SettleFrames = 2;      // from the first sight of the preview to the reading: the validation has run
        private const int WatchFrames = 120;     // from Apply to the second reading: the lots have cut the ground
        private const float TipM = 1.5f;         // a node this close (xz) to the stub's tip belongs to that end

        private CityConfigurationSystem m_CityConfig;
        private CitySystem m_City;
        private EntityQuery m_Definitions, m_TempQuery, m_TempEdges, m_TempNodes, m_TempBuildings;
        private NativeList<ControlPoint> m_BasePoint, m_TopPoint;
        private JobHandle m_Emit;
        private RandomSeed m_Look;
        private Plan m_Plan;
        private int m_Frame, m_EmitFrame, m_SeenFrame, m_ApplyFrame;
        private long m_MoneyBefore;
        private bool m_ApplyAsked, m_ClearAsked;
        private float3 m_BaseTip, m_TopTip;
        private float2 m_BaseTipElevation, m_TopTipElevation;
        private Entity m_Base, m_Top;
        private readonly List<Entity> m_LineEdges = new List<Entity>();
        private readonly Dictionary<Entity, float> m_Clearance = new Dictionary<Entity, float>();

        internal Step Now { get; private set; }
        internal JObject Report { get; private set; } = new JObject();

        public override string toolID => "Lift Preview Probe";
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_CityConfig = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Definitions = GetDefinitionQuery();
            m_TempQuery = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>());
            m_TempEdges = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>());
            m_TempNodes = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Node>(), ComponentType.Exclude<Deleted>());
            m_TempBuildings = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>());
            m_BasePoint = new NativeList<ControlPoint>(1, Allocator.Persistent);
            m_TopPoint = new NativeList<ControlPoint>(1, Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            m_Emit.Complete();
            m_BasePoint.Dispose();
            m_TopPoint.Dispose();
            base.OnDestroy();
        }

        internal void Begin(Plan plan)
        {
            if (Now != Step.Idle && Now != Step.Done)
                throw new InvalidOperationException($"a preview is up (step {Now}): action=clear first");
            m_Plan = plan;
            m_Look = RandomSeed.Next();
            m_ApplyAsked = m_ClearAsked = false;
            m_Base = m_Top = Entity.Null;
            m_LineEdges.Clear();
            m_Clearance.Clear();
            Report = new JObject { ["together"] = new JArray() };
            Now = Step.EmitStations;
            m_ToolSystem.activeTool = this;
        }

        internal void AskApply()
        {
            if (Now != Step.Hold)
                throw new InvalidOperationException($"nothing to apply (step {Now}): start, then wait for step Hold");
            m_ApplyAsked = true;
        }

        /// <summary>Takes the preview away. After an apply it changes nothing: the lift stands.</summary>
        internal void AskClear() => m_ClearAsked = Now != Step.Idle && Now != Step.Done;

        protected override void OnStopRunning()
        {
            if (Now != Step.Idle && Now != Step.Done)
            {
                m_Emit.Complete();
                if (!m_Definitions.IsEmptyIgnoreFilter)
                    EntityManager.DestroyEntity(m_Definitions);
                Report["ended"] = $"another tool took over in step {Now}";
                Now = Step.Done;
            }
            base.OnStopRunning();
        }

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            m_Frame++;
            applyMode = ApplyMode.None;
            try
            {
                if (m_ClearAsked)
                    return Leave(inputDeps, "cleared");
                switch (Now)
                {
                    case Step.EmitStations: return Emit(inputDeps, false);
                    case Step.EmitAll: return Emit(inputDeps, true);
                    case Step.SeeStations:
                        if (!Settled())
                            return inputDeps;
                        Report["stationsAlone"] = ReadPreview(false);
                        m_BaseTip = TipOf(m_Plan.BaseTip, "base", out m_BaseTipElevation);
                        m_TopTip = TipOf(m_Plan.TopTip, "top", out m_TopTipElevation);
                        Now = Step.EmitAll;
                        return inputDeps;
                    case Step.SeeAll:
                        if (!Settled())
                            return inputDeps;
                        var rows = (JArray)Report["together"];
                        rows.Add(ReadPreview(true));
                        Now = rows.Count < m_Plan.Repeat ? Step.EmitAll : Step.Hold;
                        return inputDeps;
                    case Step.Hold: return m_ApplyAsked ? Apply(inputDeps) : inputDeps;
                    case Step.Applied:
                        if (m_Frame - m_ApplyFrame < TimeoutFrames && EntityManager.HasComponent<Temp>(m_Base))
                            return inputDeps;
                        Report["built"] = ReadBuilt();
                        Now = Step.Watch;
                        return inputDeps;
                    case Step.Watch:
                        if (m_Frame - m_ApplyFrame < WatchFrames)
                            return inputDeps;
                        Report["settled"] = ReadBuilt();
                        return Leave(inputDeps, "applied");
                    default: return Leave(inputDeps, "idle");
                }
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"liftpreview: {e}");
                return Leave(inputDeps, $"failed in step {Now}: {e.GetType().Name}: {e.Message}");
            }
        }

        private JobHandle Leave(JobHandle deps, string why)
        {
            // After Apply the preview is the city: a Clear then would find nothing of ours
            applyMode = ApplyMode.Clear;
            Report["ended"] = why;
            Now = Step.Done;
            m_ClearAsked = false;
            JobHandle destroy = DestroyDefinitions(m_Definitions, m_ToolOutputBarrier, deps);
            m_ToolSystem.activeTool = m_DefaultToolSystem;
            return destroy;
        }

        // ---- Definitions ----

        private JobHandle Emit(JobHandle deps, bool withLine)
        {
            m_Emit.Complete();   // the last jobs read the control points
            applyMode = ApplyMode.Clear;   // the standing preview goes in the frame that makes the new one, as in the game's tools
            JobHandle destroy = DestroyDefinitions(m_Definitions, m_ToolOutputBarrier, deps);
            JobHandle first = Station(m_Plan.BasePrefab, m_Plan.BaseAt, m_Plan.BaseTurn, m_BasePoint, deps);
            m_Emit = Station(m_Plan.TopPrefab, m_Plan.TopAt, m_Plan.TopTurn, m_TopPoint, first);
            if (withLine)
                Report["courses"] = Line();
            m_EmitFrame = m_Frame;
            m_SeenFrame = -1;
            Now = withLine ? Step.SeeAll : Step.SeeStations;
            return JobHandle.CombineDependencies(destroy, m_Emit);
        }

        /// <summary>A plain new building, with the arguments ObjectToolSystem.UpdateDefinitions passes for one.</summary>
        private JobHandle Station(Entity prefab, float3 at, quaternion turn, NativeList<ControlPoint> point, JobHandle deps)
        {
            point.Clear();
            point.Add(new ControlPoint { m_Position = at, m_HitPosition = at, m_Rotation = turn });
            return CreateDefinitions(prefab, Entity.Null, Entity.Null, Entity.Null, Entity.Null, Entity.Null, m_CityConfig.defaultTheme, point,
                default(NativeReference<AttachmentData>), editorMode: false, m_CityConfig.leftHandTraffic, removing: false, stamping: false, brushSize,
                math.radians(brushAngle), brushStrength, distance: 0f, UnityEngine.Time.deltaTime, m_Look, Snap.None, Game.Tools.AgeMask.None,
                randomizeAge: true, age: 0.5f, decorationMode: false, default(PlacementOverrides), deps);
        }

        /// <summary>Straight spans from stub tip to stub tip, as LiftLineToolSystem emits them, but with towers of one height at equal distances.
        /// The end courses name no node: the stub's node does not stand yet. Only the equal position can join them.</summary>
        private int Line()
        {
            TerrainHeightData ground = m_TerrainSystem.GetHeightData();
            int spans = math.max(1, (int)math.ceil(math.distance(m_BaseTip.xz, m_TopTip.xz) / m_Plan.SpanM));
            var at = new float3[spans + 1];
            var up = new float2[spans + 1];
            for (int i = 1; i < spans; i++)
            {
                at[i] = math.lerp(m_BaseTip, m_TopTip, i / (float)spans);
                at[i].y = TerrainUtils.SampleHeight(ref ground, at[i]) + m_Plan.TowerM;
                up[i] = m_Plan.TowerM;
            }
            at[0] = m_BaseTip;
            up[0] = m_BaseTipElevation;
            at[spans] = m_TopTip;
            up[spans] = m_TopTipElevation;
            EntityCommandBuffer ecb = m_ToolOutputBarrier.CreateCommandBuffer();
            var random = m_Look.GetRandom(7);
            for (int i = 0; i < spans; i++)
            {
                var course = new NetCourse { m_Curve = NetUtils.StraightCurve(at[i], at[i + 1]), m_FixedIndex = -1 };
                course.m_StartPosition = Pos(course.m_Curve, at[i], up[i], 0f, i == 0 ? CoursePosFlags.IsFirst : 0);
                course.m_EndPosition = Pos(course.m_Curve, at[i + 1], up[i + 1], 1f, i == spans - 1 ? CoursePosFlags.IsLast : 0);
                course.m_Length = MathUtils.Length(course.m_Curve);
                Entity e = ecb.CreateEntity();
                ecb.AddComponent(e, new CreationDefinition { m_Prefab = m_Plan.LinePrefab, m_Flags = CreationFlags.SubElevation, m_RandomSeed = random.NextInt() });
                ecb.AddComponent(e, course);
                ecb.AddComponent(e, default(Updated));
            }
            return spans;
        }

        private static CoursePos Pos(Bezier4x3 curve, float3 at, float2 up, float delta, CoursePosFlags end) => new CoursePos
        {
            m_Position = at, m_Rotation = NetUtils.GetNodeRotation(MathUtils.Tangent(curve, delta)), m_Elevation = up, m_CourseDelta = delta,
            m_Flags = end | CoursePosFlags.IsLeft | CoursePosFlags.IsRight, m_ParentMesh = -1,
        };

        private JobHandle Apply(JobHandle deps)
        {
            m_ApplyAsked = false;
            if (!GetAllowApply())
            {
                Report["apply"] = "refused: the preview has errors (together, the last row). Nothing is built, the preview stays";
                return deps;
            }
            Report["apply"] = "applied";
            m_MoneyBefore = Money();
            m_ApplyFrame = m_Frame;
            applyMode = ApplyMode.Apply;
            Now = Step.Applied;
            return DestroyDefinitions(m_Definitions, m_ToolOutputBarrier, deps);
        }

        // ---- Reading ----

        /// <summary>True once both stations stand as a preview and the validation has run. Throws when the game makes none.</summary>
        private bool Settled()
        {
            m_Base = TempStation(m_Plan.BasePrefab, m_Plan.BaseAt);
            m_Top = TempStation(m_Plan.TopPrefab, m_Plan.TopAt);
            if (m_Base == Entity.Null || m_Top == Entity.Null)
            {
                if (m_Frame - m_EmitFrame > TimeoutFrames)
                    throw new InvalidOperationException($"no preview of the {(m_Base == Entity.Null ? "base" : "top")} station after {TimeoutFrames} frames");
                m_SeenFrame = -1;
                return false;
            }
            if (m_SeenFrame < 0)
                m_SeenFrame = m_Frame;
            return m_Frame - m_SeenFrame >= SettleFrames;
        }

        private Entity TempStation(Entity prefab, float3 at)
        {
            using (NativeArray<Entity> all = m_TempBuildings.ToEntityArray(Allocator.Temp))
                foreach (Entity e in all)
                    if (EntityManager.GetComponentData<PrefabRef>(e).m_Prefab == prefab && (EntityManager.GetComponentData<Temp>(e).m_Flags & TempFlags.Create) != 0
                        && EntityManager.TryGetComponent(e, out Game.Objects.Transform t) && math.distance(t.m_Position.xz, at.xz) < 1f)
                        return e;
            return Entity.Null;
        }

        /// <summary>The place the game gave the stub's node nearest to the planned tip, to the last bit.</summary>
        private float3 TipOf(float2 plan, string end, out float2 elevation)
        {
            Entity best = Entity.Null;
            float bestM = TipM;
            using (NativeArray<Entity> nodes = m_TempNodes.ToEntityArray(Allocator.Temp))
                foreach (Entity n in nodes)
                {
                    float m = math.distance(EntityManager.GetComponentData<Node>(n).m_Position.xz, plan);
                    if (m < bestM)
                    {
                        bestM = m;
                        best = n;
                    }
                }
            if (best == Entity.Null)
                throw new InvalidOperationException($"the {end} station's preview has no stub node within {TipM} m of ({plan.x:F1}, {plan.y:F1})");
            elevation = EntityManager.TryGetComponent(best, out Game.Net.Elevation up) ? up.m_Elevation : default;
            return EntityManager.GetComponentData<Node>(best).m_Position;
        }

        private JObject ReadPreview(bool withLine)
        {
            var edges = new List<Entity>();
            using (NativeArray<Entity> all = m_TempEdges.ToEntityArray(Allocator.Temp))
                edges.AddRange(all);
            int touched = edges.Count(e => IsLine(e) && !Creates(e));
            m_LineEdges.Clear();
            m_LineEdges.AddRange(edges.Where(e => IsLine(e) && Creates(e)));
            long cost = 0;
            using (NativeArray<Temp> temps = m_TempQuery.ToComponentDataArray<Temp>(Allocator.Temp))
                foreach (Temp t in temps)
                    cost += t.m_Cost;
            var row = new JObject
            {
                ["base"] = Station(m_Base), ["top"] = Station(m_Top), ["cost"] = cost, ["canApply"] = GetAllowApply(), ["errors"] = Errors(),
            };
            if (!withLine)
                return row;
            row["lineEdges"] = m_LineEdges.Count;
            row["otherLinesTouched"] = touched;
            var nodes = new List<Entity>();
            using (NativeArray<Entity> all = m_TempNodes.ToEntityArray(Allocator.Temp))
                nodes.AddRange(all);
            row["atBase"] = End(m_BaseTip.xz, nodes, edges);
            row["atTop"] = End(m_TopTip.xz, nodes, edges);
            row["joined"] = (bool)row["atBase"]["joined"] && (bool)row["atTop"]["joined"];
            m_Clearance.Clear();
            foreach (Entity n in LineNodes())
                m_Clearance[n] = Clearance(n);
            return row;
        }

        /// <summary>What stands after Apply. The game keeps the preview's entities, so the ids are the same.</summary>
        private JObject ReadBuilt()
        {
            List<Entity> lines = m_LineEdges.Where(Stands).ToList();
            var edges = new HashSet<Entity>(lines);
            foreach (Entity station in new[] { m_Base, m_Top })
                if (EntityManager.Exists(station) && EntityManager.TryGetBuffer(station, true, out DynamicBuffer<Game.Net.SubNet> nets))
                    foreach (Game.Net.SubNet net in nets)
                        if (EntityManager.HasComponent<Edge>(net.m_SubNet))
                            edges.Add(net.m_SubNet);
            var nodes = new HashSet<Entity>();
            foreach (Entity e in edges)
            {
                Edge edge = EntityManager.GetComponentData<Edge>(e);
                nodes.Add(edge.m_Start);
                nodes.Add(edge.m_End);
            }
            float low = 0f, high = 0f;
            foreach (KeyValuePair<Entity, float> n in m_Clearance.Where(n => Stands(n.Key)))
            {
                float change = Clearance(n.Key) - n.Value;
                low = math.min(low, change);
                high = math.max(high, change);
            }
            var row = new JObject
            {
                ["base"] = Station(m_Base), ["top"] = Station(m_Top), ["lineEdges"] = lines.Count, ["lineEdgesLost"] = m_LineEdges.Count - lines.Count,
                ["paid"] = m_MoneyBefore - Money(), ["atBase"] = End(m_BaseTip.xz, nodes, edges), ["atTop"] = End(m_TopTip.xz, nodes, edges),
                ["clearanceChangeM"] = new JArray(Math.Round(low, 2), Math.Round(high, 2)),
            };
            row["joined"] = (bool)row["atBase"]["joined"] && (bool)row["atTop"]["joined"];
            return row;
        }

        /// <summary>The nodes at one stub tip. Joined = one node, with an edge of the line and an edge of the stub.</summary>
        private JObject End(float2 tip, IEnumerable<Entity> nodes, IEnumerable<Entity> edges)
        {
            var rows = new JArray();
            bool joined = false;
            foreach (Entity n in nodes)
            {
                float3 at = EntityManager.GetComponentData<Node>(n).m_Position;
                if (math.distance(at.xz, tip) >= TipM)
                    continue;
                int line = 0, stub = 0;
                foreach (Entity e in edges)
                {
                    Edge edge = EntityManager.GetComponentData<Edge>(e);
                    if (edge.m_Start != n && edge.m_End != n)
                        continue;
                    if (IsLine(e))
                        line++;
                    else
                        stub++;
                }
                joined |= line > 0 && stub > 0;
                Entity owner = EntityManager.TryGetComponent(n, out Owner o) ? o.m_Owner : Entity.Null;
                rows.Add(new JObject
                {
                    ["node"] = TestBridgeSystem.EntityId(n), ["prefab"] = PrefabName(n), ["line"] = line, ["stub"] = stub,
                    ["owner"] = owner == Entity.Null ? "none" : owner == m_Base ? "base" : owner == m_Top ? "top" : TestBridgeSystem.EntityId(owner),
                    ["inStation"] = InStation(n, m_Base) || InStation(n, m_Top), ["y"] = Math.Round(at.y, 3),
                });
            }
            return new JObject { ["joined"] = joined && rows.Count == 1, ["nodes"] = rows };
        }

        private bool InStation(Entity net, Entity station)
        {
            if (EntityManager.Exists(station) && EntityManager.TryGetBuffer(station, true, out DynamicBuffer<Game.Net.SubNet> nets))
                foreach (Game.Net.SubNet sub in nets)
                    if (sub.m_SubNet == net)
                        return true;
            return false;
        }

        private JObject Station(Entity e)
        {
            if (!EntityManager.Exists(e))
                return new JObject { ["id"] = TestBridgeSystem.EntityId(e), ["exists"] = false };
            var row = new JObject { ["id"] = TestBridgeSystem.EntityId(e), ["prefab"] = PrefabName(e), ["built"] = Stands(e) };
            if (EntityManager.TryGetComponent(e, out Game.Objects.Transform t))
                row["at"] = TestBridgeSystem.Vec(t.m_Position);
            if (EntityManager.TryGetComponent(e, out Temp temp))
                row["cost"] = temp.m_Cost;
            return row;
        }

        /// <summary>One row per flagged entity (the query behind GetAllowApply), its error types from the icons on it.</summary>
        private JArray Errors()
        {
            var rows = new JArray();
            using (NativeArray<Entity> flagged = m_ErrorQuery.ToEntityArray(Allocator.Temp))
                foreach (Entity e in flagged.Take(20))
                {
                    var types = new JArray();
                    if (EntityManager.TryGetBuffer(e, true, out DynamicBuffer<Game.Notifications.IconElement> icons))
                        foreach (Game.Notifications.IconElement icon in icons)
                            if (EntityManager.TryGetComponent(icon.m_Icon, out PrefabRef p) && EntityManager.TryGetComponent(p.m_Prefab, out ToolErrorData error))
                                types.Add(error.m_Error.ToString()
                                          + (EntityManager.TryGetComponent(icon.m_Icon, out Target with) && with.m_Target != Entity.Null ? " with " + PrefabName(with.m_Target) : ""));
                    string kind = e == m_Base ? "base" : e == m_Top ? "top" : EntityManager.HasComponent<Edge>(e) ? "edge" : EntityManager.HasComponent<Node>(e) ? "node" : "other";
                    rows.Add(new JObject { ["on"] = kind, ["prefab"] = PrefabName(e), ["types"] = types });
                }
            return rows;
        }

        private IEnumerable<Entity> LineNodes() =>
            m_LineEdges.Select(e => EntityManager.GetComponentData<Edge>(e)).SelectMany(e => new[] { e.m_Start, e.m_End }).Distinct().ToList();

        private float Clearance(Entity node)
        {
            TerrainHeightData ground = m_TerrainSystem.GetHeightData();
            float3 at = EntityManager.GetComponentData<Node>(node).m_Position;
            return at.y - TerrainUtils.SampleHeight(ref ground, at);
        }

        private bool IsLine(Entity edge) => EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab == m_Plan.LinePrefab;
        private bool Creates(Entity temp) => (EntityManager.GetComponentData<Temp>(temp).m_Flags & TempFlags.Create) != 0;
        private bool Stands(Entity e) => EntityManager.Exists(e) && !EntityManager.HasComponent<Temp>(e) && !EntityManager.HasComponent<Deleted>(e);
        private long Money() => EntityManager.GetComponentData<PlayerMoney>(m_City.City).money;
        private string PrefabName(Entity e) => EntityManager.TryGetComponent(e, out PrefabRef p) ? m_PrefabSystem.GetPrefabName(p.m_Prefab) : "?";
    }
}
