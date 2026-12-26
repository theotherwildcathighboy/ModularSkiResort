// What a snowcat keeps clear of, read from the city for SnowcatNight and SnowcatLane: buildings (SkiCarrierSystem.StandingBoxes), then
// everything else that stands near its ways. Saved things (guns, masts, signs placed by hand, trees, rocks, towers, fences) come from
// the static search trees, one 512 m square a frame, in a Burst job. The never-saved props (trail signs, gantries, park features) are in
// no search tree: their systems name them, and they are read once an evening.
// The machines without a shed get the same clearance here, one track after another, before they come out.
// Engine notes: EngineNotes/SkiGroomerSystem.md, "Things"

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiGroomerSystem
    {
        /// <summary>A square of the marks: the ways of the machines, wide enough for a way around something.</summary>
        internal const float MarkCellM = 16f;
        private const int MarkCells = (int)(TileM / MarkCellM);

        /// <summary>Things count this far beside a trail, and around a way off the trails (m).</summary>
        private const float BesideM = 16f, OffTrailM = SnowcatSpace.WayPadM + 6f, ShedLotM = 48f;

        /// <summary>Passes to wait after a load for the signs and park features (the first sign plan may wait 20 s itself).</summary>
        private const int OwnWaitPasses = 2400;

        /// <summary>A fence is read in pieces of this length (m). A tree's crown is this share of its bounds (TrailSignSystem.CrownShare).</summary>
        private const float FencePieceM = 8f, CrownShare = 0.9f;

        /// <summary>The solid part of a prefab, read once a load.</summary>
        internal struct ThingShape
        {
            public bool Skip;
            public float3 Min, Max, Leg;
            public float2 LegAt;
            public float RopeHalfM;      // a closure rope: only its two poles, this far beside the middle
        }

        internal struct FoundThing
        {
            public Entity Prefab;
            public Transform At;
            public float OverGroundM;
        }

        /// <summary>The trees, props and fences near the marks of one square.</summary>
        [BurstCompile]
        internal struct ThingsJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Objects, Nets;
            [ReadOnly] public NativeArray<float3> Marks;
            [ReadOnly] public TerrainHeightData Heights;
            [ReadOnly] public ComponentLookup<Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public ComponentLookup<Temp> Temps;
            [ReadOnly] public ComponentLookup<Game.Buildings.Building> Buildings;
            [ReadOnly] public ComponentLookup<Game.Buildings.Extension> Extensions;
            [ReadOnly] public ComponentLookup<Game.Vehicles.Vehicle> Vehicles;
            [ReadOnly] public ComponentLookup<Game.Net.Edge> Edges;
            [ReadOnly] public ComponentLookup<Game.Net.Curve> Curves;
            [ReadOnly] public ComponentLookup<NetFenceData> NetFences;
            [ReadOnly] public ComponentLookup<FenceData> Fences;
            [ReadOnly] public ComponentLookup<NetData> NetDatas;
            [ReadOnly] public ComponentLookup<NetGeometryData> NetGeometry;
            [ReadOnly] public NativeArray<Entity> Own;   // never-saved props, in no search tree: read wherever they stand
            public float2 Origin;
            public NativeArray<byte> Mask;
            public NativeList<float3> Trees;       // the trunk, the crown's radius
            public NativeList<FoundThing> Things;
            public NativeList<float4> Fence;       // from, to
            public NativeList<float> FenceHalf;
            public bool WantWays;                  // the roads, paths, tracks and snow sheds too (SkierClearSystem)
            public NativeList<float4> Ways;
            public NativeList<float> WayHalf;

            /// <summary>The job with its lookups, for OnCreate (SkierClearSystem runs it too).</summary>
            public static ThingsJob Of(ref SystemState state) => new ThingsJob
            {
                Transforms = state.GetComponentLookup<Transform>(isReadOnly: true),
                Prefabs = state.GetComponentLookup<PrefabRef>(isReadOnly: true),
                Deleteds = state.GetComponentLookup<Deleted>(isReadOnly: true),
                Temps = state.GetComponentLookup<Temp>(isReadOnly: true),
                Buildings = state.GetComponentLookup<Game.Buildings.Building>(isReadOnly: true),
                Extensions = state.GetComponentLookup<Game.Buildings.Extension>(isReadOnly: true),
                Vehicles = state.GetComponentLookup<Game.Vehicles.Vehicle>(isReadOnly: true),
                Edges = state.GetComponentLookup<Game.Net.Edge>(isReadOnly: true),
                Curves = state.GetComponentLookup<Game.Net.Curve>(isReadOnly: true),
                NetFences = state.GetComponentLookup<NetFenceData>(isReadOnly: true),
                Fences = state.GetComponentLookup<FenceData>(isReadOnly: true),
                NetDatas = state.GetComponentLookup<NetData>(isReadOnly: true),
                NetGeometry = state.GetComponentLookup<NetGeometryData>(isReadOnly: true),
            };

            public void Update(SystemBase system)
            {
                Transforms.Update(system);
                Prefabs.Update(system);
                Deleteds.Update(system);
                Temps.Update(system);
                Buildings.Update(system);
                Extensions.Update(system);
                Vehicles.Update(system);
                Edges.Update(system);
                Curves.Update(system);
                NetFences.Update(system);
                Fences.Update(system);
                NetDatas.Update(system);
                NetGeometry.Update(system);
            }

            /// <summary>Its lists for one square; false: no mark reaches it.</summary>
            public bool Open(int2 tile, List<float3> marks, List<float3> scratch, List<Entity> own = null)
            {
                Origin = (float2)tile * TileM;
                scratch.Clear();
                foreach (float3 m in marks)
                    if (math.all(m.xy + m.z > Origin) && math.all(m.xy - m.z < Origin + TileM))
                        scratch.Add(m);
                if (scratch.Count == 0)
                    return false;
                var near = new NativeArray<float3>(scratch.Count, Allocator.Persistent);
                for (int i = 0; i < near.Length; i++)
                    near[i] = scratch[i];
                Marks = near;
                var props = new NativeArray<Entity>(own == null ? 0 : own.Count, Allocator.Persistent);
                for (int i = 0; i < props.Length; i++)
                    props[i] = own[i];
                Own = props;
                Mask = new NativeArray<byte>(MarkCells * MarkCells, Allocator.Persistent);
                Trees = new NativeList<float3>(1024, Allocator.Persistent);
                Things = new NativeList<FoundThing>(256, Allocator.Persistent);
                Fence = new NativeList<float4>(64, Allocator.Persistent);
                FenceHalf = new NativeList<float>(64, Allocator.Persistent);
                Ways = new NativeList<float4>(64, Allocator.Persistent);
                WayHalf = new NativeList<float>(64, Allocator.Persistent);
                return true;
            }

            public void Close()
            {
                Marks.Dispose();
                Own.Dispose();
                Mask.Dispose();
                Trees.Dispose();
                Things.Dispose();
                Fence.Dispose();
                FenceHalf.Dispose();
                Ways.Dispose();
                WayHalf.Dispose();
            }

            /// <summary>Nets where nobody stands around: roads, paths and every track, on the ground or on a bridge.</summary>
            private const uint WayLayers = (uint)(Game.Net.Layer.Road | Game.Net.Layer.Pathway | Game.Net.Layer.PublicTransportRoad | Game.Net.Layer.TrainTrack |
                                                  Game.Net.Layer.TramTrack | Game.Net.Layer.SubwayTrack | Game.Net.Layer.Taxiway | Game.Net.Layer.Waterway);

            public static void AddFence(float4 piece, float half, List<SnowcatBox> into)
            {
                float2 d = piece.zw - piece.xy;
                float len = math.length(d);
                if (len > 1e-3f)
                    into.Add(new SnowcatBox { Center = piece.xy + 0.5f * d, Axis = d / len, Half = new float2(0.5f * len, half) });
            }

            public void Execute()
            {
                for (int i = 0; i < Own.Length; i++)
                    if (!Deleteds.HasComponent(Own[i]) && Transforms.TryGetComponent(Own[i], out Transform at) && Prefabs.TryGetComponent(Own[i], out PrefabRef prefab))
                        Things.Add(new FoundThing { Prefab = prefab.m_Prefab, At = at, OverGroundM = at.m_Position.y - TerrainUtils.SampleHeight(ref Heights, at.m_Position) });
                for (int i = 0; i < Marks.Length; i++)
                {
                    float3 m = Marks[i];
                    int2 a = math.max(0, (int2)math.floor((m.xy - m.z - Origin) / MarkCellM)), b = math.min(MarkCells - 1, (int2)math.floor((m.xy + m.z - Origin) / MarkCellM));
                    for (int y = a.y; y <= b.y; y++)
                        for (int x = a.x; x <= b.x; x++)
                            Mask[y * MarkCells + x] = 1;
                }
                var found = new NativeList<Entity>(1024, Allocator.Temp);
                var bounds = new NativeList<QuadTreeBoundsXZ>(1024, Allocator.Temp);
                var it = new ThingsIterator { Mask = Mask, Origin = Origin, Found = found, Bounds = bounds };
                Objects.Iterate(ref it);
                for (int i = 0; i < found.Length; i++)
                    Object(found[i], bounds[i]);
                found.Clear();
                bounds.Clear();
                Nets.Iterate(ref it);
                for (int i = 0; i < found.Length; i++)
                    Net(found[i]);
                found.Dispose();
                bounds.Dispose();
            }

            /// <summary>Each thing belongs to one square: the one its middle is in.</summary>
            private bool Mine(float2 p) => math.all(p >= Origin) && math.all(p < Origin + TileM);

            private void Object(Entity e, QuadTreeBoundsXZ b)
            {
                if ((b.m_Mask & BoundsMask.NormalLayers) == 0 || (b.m_Mask & BoundsMask.NotOverridden) == 0 || !Mine(0.5f * (b.m_Bounds.min.xz + b.m_Bounds.max.xz)))
                    return;
                if (Deleteds.HasComponent(e) || Temps.HasComponent(e) || !Transforms.TryGetComponent(e, out Transform at) || !Prefabs.TryGetComponent(e, out PrefabRef prefab))
                    return;
                if ((b.m_Mask & BoundsMask.IsTree) != 0)
                {
                    float2 size = b.m_Bounds.max.xz - b.m_Bounds.min.xz;
                    Trees.Add(new float3(at.m_Position.xz, CrownShare * 0.25f * (size.x + size.y)));
                    return;
                }
                if (Buildings.HasComponent(e) || Extensions.HasComponent(e) || Vehicles.HasComponent(e))
                    return;
                Things.Add(new FoundThing { Prefab = prefab.m_Prefab, At = at, OverGroundM = at.m_Position.y - TerrainUtils.SampleHeight(ref Heights, at.m_Position) });
            }

            private void Net(Entity e)
            {
                if (Deleteds.HasComponent(e) || Temps.HasComponent(e) || !Edges.HasComponent(e) || !Curves.TryGetComponent(e, out Game.Net.Curve curve) ||
                    !Prefabs.TryGetComponent(e, out PrefabRef prefab))
                    return;
                uint layers = NetDatas.TryGetComponent(prefab.m_Prefab, out NetData net) ? (uint)net.m_RequiredLayers : 0u;
                bool shed = SnowShedRules.IsShedLayers(layers);
                bool way = shed || (layers & WayLayers) != 0;
                if (way && WantWays)
                    Pieces(curve, prefab.m_Prefab, ref Ways, ref WayHalf);
                // a snow shed is a roof: the way goes under or over it
                if (shed || !(NetFences.HasComponent(prefab.m_Prefab) || Fences.HasComponent(prefab.m_Prefab)))
                    return;
                Pieces(curve, prefab.m_Prefab, ref Fence, ref FenceHalf);
            }

            private void Pieces(in Game.Net.Curve curve, Entity prefab, ref NativeList<float4> into, ref NativeList<float> halves)
            {
                float half = NetGeometry.TryGetComponent(prefab, out NetGeometryData geometry) ? math.max(0.25f, 0.5f * geometry.m_DefaultWidth) : 0.25f;
                int n = math.clamp((int)math.ceil(curve.m_Length / FencePieceM), 1, 256);
                float2 a = MathUtils.Position(curve.m_Bezier, 0f).xz;
                for (int k = 1; k <= n; k++)
                {
                    float2 b = MathUtils.Position(curve.m_Bezier, k / (float)n).xz;
                    if (Mine(0.5f * (a + b)))
                    {
                        into.Add(new float4(a, b));
                        halves.Add(half);
                    }
                    a = b;
                }
            }
        }

        /// <summary>The items and nodes of a search tree that reach into a marked square.</summary>
        private struct ThingsIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            [ReadOnly] public NativeArray<byte> Mask;
            public float2 Origin;
            public NativeList<Entity> Found;
            public NativeList<QuadTreeBoundsXZ> Bounds;

            public bool Intersect(QuadTreeBoundsXZ bounds)
            {
                int2 a = (int2)math.floor((bounds.m_Bounds.min.xz - Origin) / MarkCellM), b = (int2)math.floor((bounds.m_Bounds.max.xz - Origin) / MarkCellM);
                if (math.any(b < 0) || math.any(a >= MarkCells))
                    return false;
                a = math.max(a, 0);
                b = math.min(b, MarkCells - 1);
                for (int y = a.y; y <= b.y; y++)
                    for (int x = a.x; x <= b.x; x++)
                        if (Mask[y * MarkCells + x] != 0)
                            return true;
                return false;
            }

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (!Intersect(bounds))
                    return;
                Found.Add(entity);
                Bounds.Add(bounds);
            }
        }

        private Game.Objects.SearchSystem m_ObjectSearch;
        private Game.Net.SearchSystem m_NetSearch;
        private TrailSignSystem m_TrailSigns;
        private ParkFeatureSystem m_ParkFeatures;
        private ThingsJob m_ThingsJob;           // its lookups, made once
        private ComponentLookup<ObjectGeometryData> m_GeometryLookup;
        private readonly Dictionary<Entity, ThingShape> m_ThingShapes = new Dictionary<Entity, ThingShape>();
        private readonly List<float3> m_TileMarks = new List<float3>();

        // the never-saved props, once an evening
        private readonly List<Entity> m_OwnProps = new List<Entity>();
        private readonly List<ParkFeatureSystem.Stood> m_OwnFeatures = new List<ParkFeatureSystem.Stood>();
        private readonly List<SnowcatBox> m_OwnBoxes = new List<SnowcatBox>();
        private readonly List<SnowcatPipe> m_OwnPipes = new List<SnowcatPipe>();
        private bool m_OwnListed, m_OwnRead, m_OwnEvening;
        private int m_OwnNext, m_OwnWaited;

        /// <summary>The track (without a shed) whose way is being cleared.</summary>
        private Track m_Clearing;
        private GroomerPath m_ClearPath;                     // the path the squares were read for
        private Task<(GroomerPath Path, int Narrow)> m_ClearTask;
        private readonly List<int2> m_ClearTiles = new List<int2>();
        private readonly List<float3> m_ClearMarks = new List<float3>();
        private readonly HashSet<Entity> m_ClearSeen = new HashSet<Entity>();
        private readonly List<SnowcatBox> m_ClearBoxes = new List<SnowcatBox>();
        private bool m_ClearBuildings;
        private int m_TracksLed, m_TracksNarrow, m_TracksCleared;
        private double m_ClearMostMs;

        private void CreateThings()
        {
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_TrailSigns = World.GetOrCreateSystemManaged<TrailSignSystem>();
            m_ParkFeatures = World.GetOrCreateSystemManaged<ParkFeatureSystem>();
            m_GeometryLookup = GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            m_ThingsJob = ThingsJob.Of(ref CheckedStateRef);
        }

        private void ForgetThings()
        {
            m_ThingShapes.Clear();
            StopClearing();
            m_OwnEvening = false;
            m_OwnWaited = 0;
            m_TracksLed = m_TracksNarrow = m_TracksCleared = 0;
            m_ClearMostMs = 0.0;
            DropOwn();
        }

        private void DropOwn()
        {
            m_OwnListed = m_OwnRead = false;
            m_OwnNext = 0;
            m_OwnProps.Clear();
            m_OwnFeatures.Clear();
            m_OwnBoxes.Clear();
            m_OwnPipes.Clear();
        }

        /// <summary>A new day: tonight everything is read again, and the machines without a shed get a new way.</summary>
        private void ThingsPass()
        {
            bool evening = SnowcatWindow.Evening(SinceNoon(), m_Daylight.DayClose);
            if (evening == m_OwnEvening)
                return;
            m_OwnEvening = evening;
            if (!evening)
                return;
            DropOwn();
            foreach (Track t in m_Tracks)
                t.Cleared = false;
            StopClearing();
        }

        /// <summary>A worker that still runs works on its own lists: its answer is dropped.</summary>
        private void StopClearing()
        {
            m_Clearing = null;
            m_ClearPath = null;
            m_ClearTask = null;
        }

        // ---- the never-saved props --------------------------------------------------------------------------------------------------

        /// <summary>Reads them a little a frame; true when done. After a load it waits until the signs and features stand, for the same
        /// drives as before it.</summary>
        private bool OwnReady(double timeS, long t0)
        {
            if (m_OwnRead)
                return true;
            if (!m_OwnListed)
            {
                if (timeS != m_LastTimeS)
                    m_OwnWaited++;
                if (!(m_TrailSigns.Settled && m_ParkFeatures.Settled) && m_OwnWaited < OwnWaitPasses)
                    return false;
                m_OwnListed = true;
                m_TrailSigns.StandingProps(m_OwnProps);
                m_ParkFeatures.StandingProps(m_OwnProps);
                m_ParkFeatures.StandingFeatures(m_OwnFeatures);
                foreach (ParkFeatureSystem.Stood f in m_OwnFeatures)
                    f.AddTo(m_OwnBoxes, m_OwnPipes);
                return false;
            }
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return false;
            m_ThingsJob.Transforms.Update(this);
            m_ThingsJob.Prefabs.Update(this);
            m_StorageLookup.Update(this);
            m_GeometryLookup.Update(this);
            while (m_OwnNext < m_OwnProps.Count && SkiFrameCost.Ms(t0) < StepBudgetMs)
                for (int k = 0; k < 16 && m_OwnNext < m_OwnProps.Count; k++)
                {
                    Entity e = m_OwnProps[m_OwnNext++];
                    if (!m_StorageLookup.Exists(e) || !m_ThingsJob.Transforms.TryGetComponent(e, out Transform at) || !m_ThingsJob.Prefabs.TryGetComponent(e, out PrefabRef prefab))
                        continue;
                    AddThing(new FoundThing { Prefab = prefab.m_Prefab, At = at, OverGroundM = at.m_Position.y - TerrainUtils.SampleHeight(ref heights, at.m_Position) }, m_OwnBoxes);
                }
            m_OwnRead = m_OwnNext >= m_OwnProps.Count;
            return m_OwnRead;
        }

        /// <summary>The boxes of one prop. The shape of a prefab is read once a load.</summary>
        private void AddThing(in FoundThing t, List<SnowcatBox> into)
        {
            if (!m_ThingShapes.TryGetValue(t.Prefab, out ThingShape s))
                m_ThingShapes[t.Prefab] = s = ShapeOf(t.Prefab, ref m_GeometryLookup, m_PrefabSystem);
            BoxesOf(s, t, into);
        }

        /// <summary><paramref name="ropes"/>: the rope between its poles counts too (a skier).</summary>
        internal static void BoxesOf(in ThingShape s, in FoundThing t, List<SnowcatBox> into, bool ropes = false)
        {
            if (s.Skip)
                return;
            float2 right = math.normalizesafe(math.mul(t.At.m_Rotation, new float3(1f, 0f, 0f)).xz, new float2(1f, 0f));
            if (s.RopeHalfM > 0f && ropes)
            {
                into.Add(new SnowcatBox { Center = t.At.m_Position.xz, Axis = right, Half = new float2(s.RopeHalfM, 0.08f) });
                return;
            }
            if (s.RopeHalfM > 0f)
            {
                // the rope hangs between two thin poles: a snowcat drives through it, as the crew takes it down for the machine
                for (int side = -1; side <= 1; side += 2)
                    into.Add(new SnowcatBox { Center = t.At.m_Position.xz + side * s.RopeHalfM * right, Axis = right, Half = 0.08f });
                return;
            }
            int n = SnowcatThing.Boxes(s.Min, s.Max, s.Leg, s.LegAt, t.At.m_Position.xz, right, t.OverGroundM, out SnowcatBox a, out SnowcatBox b);
            if (n > 0)
                into.Add(a);
            if (n > 1)
                into.Add(b);
        }

        internal static ThingShape ShapeOf(Entity prefab, ref ComponentLookup<ObjectGeometryData> geometry, PrefabSystem prefabs)
        {
            if (!geometry.TryGetComponent(prefab, out ObjectGeometryData g) || (g.m_Flags & (Game.Objects.GeometryFlags.WalkThrough | Game.Objects.GeometryFlags.Marker)) != 0)
                return new ThingShape { Skip = true };   // a decal, a marker: nothing solid
            var s = new ThingShape { Min = g.m_Bounds.min, Max = g.m_Bounds.max };
            // legs on two axes (four of them): the whole outline
            if ((g.m_Flags & Game.Objects.GeometryFlags.Standing) != 0 && !math.all(g.m_LegOffset != 0f))
            {
                s.Leg = g.m_LegSize;
                s.LegAt = g.m_LegOffset;
            }
            string name = prefabs.GetPrefabName(prefab);
            s.RopeHalfM = TrailSignRules.RopeHalfM(name);
            s.Skip = name == TrailSignRules.ClosedPlateNa || name == TrailSignRules.ClosedPlateEu;   // hangs on the rope
            return s;
        }

        // ---- the search trees -------------------------------------------------------------------------------------------------------

        /// <summary>Marks a way: a circle every few meters, from one width to another.</summary>
        private static void MarkWay(List<float3> marks, float2 a, float2 b, float ra, float rb)
        {
            int n = math.max(1, (int)math.ceil(math.distance(a, b) / 12f));
            for (int k = 0; k <= n; k++)
            {
                float f = (float)k / n;
                marks.Add(new float3(math.lerp(a, b, f), math.lerp(ra, rb, f)));
            }
        }

        /// <summary>Where tonight's machines may drive: the trails, the sheds' lots, the ways between a shed and the snow.</summary>
        private static void MarksOf(ShedNight n)
        {
            foreach (GroomTrail t in n.Input.Net.Trails)
                for (int i = 1; i < t.Shape.Count; i++)
                    MarkWay(n.Marks, t.Shape.Pos[i - 1], t.Shape.Pos[i], 0.5f * t.Shape.Width[i - 1] + BesideM, 0.5f * t.Shape.Width[i] + BesideM);
            foreach (SnowcatShed s in n.Input.Sheds)
                n.Marks.Add(new float3(s.Door, ShedLotM));
            var legs = new List<GroomLeg>();
            var one = new GroomTour();
            foreach (GroomTour tour in n.Input.Tours)
                // any stop may be the first or the last one: some are left out (no snow, no time)
                for (int k = 0; tour.Shed >= 0 && tour.Shed < n.Input.Sheds.Count && k < 2 * tour.Stops.Count; k++)
                {
                    GroomStop stop = tour.Stops[k / 2];
                    float2 door = n.Input.Sheds[tour.Shed].Door;
                    bool home = k % 2 == 1;
                    one.Shed = tour.Shed;
                    one.Stops.Clear();
                    one.Stops.Add(stop);
                    if (stop.NoRoute || !GroomCapacityRules.Drive(n.Input.Net, door, one, home ? 1 : 0, legs))
                        continue;
                    int trail = legs.Count == 0 ? stop.Trail : legs[home ? legs.Count - 1 : 0].Trail;
                    float at = legs.Count == 0 ? stop.EntryM : home ? legs[legs.Count - 1].ToM : legs[0].FromM;
                    int own = n.Input.Net.OfInput[trail];
                    MarkWay(n.Marks, door, TrailRules.PointAt(n.Input.Net.Trails[own].Shape.Pos, n.Input.Net.Arc[own], at), OffTrailM, OffTrailM);
                }
        }

        /// <summary>What stands near the marks in one square of TileM.</summary>
        private void ReadTile(int2 tile, List<float3> marks, List<SnowcatBox> into)
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            ThingsJob job = m_ThingsJob;
            if (!heights.isCreated || !job.Open(tile, marks, m_TileMarks))
                return;
            try
            {
                job.Objects = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle objects);
                job.Nets = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle nets);
                JobHandle.CombineDependencies(objects, nets).Complete();
                // the job reads these on the main thread; vanilla jobs that write them finish first
                EntityManager.CompleteDependencyBeforeRO<PrefabRef>();
                EntityManager.CompleteDependencyBeforeRO<Game.Net.Curve>();
                job.Heights = heights;
                job.Update(this);
                m_GeometryLookup.Update(this);
                job.Run();
                foreach (float3 t in job.Trees.AsArray())
                    into.Add(SnowcatThing.Tree(t.xy, t.z));
                foreach (FoundThing t in job.Things.AsArray())
                    AddThing(t, into);
                for (int i = 0; i < job.Fence.Length; i++)
                    ThingsJob.AddFence(job.Fence[i], job.FenceHalf[i], into);
            }
            finally
            {
                job.Close();
            }
        }

        // ---- the machines without a shed --------------------------------------------------------------------------------------------

        /// <summary>One small step for the track that is to get its machine next: its squares, then its new path on a worker (3 km among
        /// 3,000 things take 13 ms in the host).</summary>
        private void ClearTrack(Track track, double timeS)
        {
            if (track.Cleared || track.BasePath == null)
            {
                StopClearing();
                return;
            }
            long t0 = Stopwatch.GetTimestamp();
            if (!OwnReady(timeS, t0))
                return;
            if (m_Clearing != track || m_ClearPath != track.BasePath)
            {
                m_Clearing = track;
                m_ClearPath = track.BasePath;
                m_ClearTask = null;
                m_ClearMarks.Clear();
                m_ClearTiles.Clear();
                m_ClearSeen.Clear();
                m_ClearBoxes.Clear();
                m_ClearBuildings = true;
                float2[] p = track.BasePath.Points;
                float r = 0.5f * track.BasePath.WidthM + BesideM;
                for (int i = 0; i < p.Length; i += 4)
                    m_ClearMarks.Add(new float3(p[i], r));
                m_ClearMarks.Add(new float3(p[p.Length - 1], r));
                foreach (float3 m in m_ClearMarks)
                {
                    int2 lo = (int2)math.floor((m.xy - m.z) / TileM), hi = (int2)math.floor((m.xy + m.z) / TileM);
                    for (int x = lo.x; x <= hi.x; x++)
                        for (int y = lo.y; y <= hi.y; y++)
                            if (!m_ClearTiles.Contains(new int2(x, y)))
                                m_ClearTiles.Add(new int2(x, y));
                }
                return;
            }
            if (m_ClearTiles.Count > 0)
            {
                int2 tile = m_ClearTiles[m_ClearTiles.Count - 1];
                if (m_ClearBuildings)
                    m_Carrier.StandingBoxes(new Bounds2((float2)tile * TileM, (float2)tile * TileM + TileM), m_ClearSeen, m_ClearBoxes);
                else
                {
                    ReadTile(tile, m_ClearMarks, m_ClearBoxes);
                    m_ClearTiles.RemoveAt(m_ClearTiles.Count - 1);
                }
                m_ClearBuildings = !m_ClearBuildings;
                m_ClearMostMs = Math.Max(m_ClearMostMs, SkiFrameCost.Ms(t0));
                return;
            }
            if (m_ClearTask == null)
            {
                StartClear(track);
                m_ClearMostMs = Math.Max(m_ClearMostMs, SkiFrameCost.Ms(t0));
                return;
            }
            if (!m_ClearTask.IsCompleted)
                return;
            Task<(GroomerPath Path, int Narrow)> task = m_ClearTask;
            StopClearing();
            if (task.IsFaulted && task.Exception != null)
                ExceptionDispatchInfo.Capture(task.Exception.GetBaseException()).Throw();
            GroomerPath path = task.Result.Path;
            track.Cleared = true;
            m_TracksCleared++;
            m_TracksNarrow += task.Result.Narrow > 0 ? 1 : 0;
            if (!ReferenceEquals(path, track.BasePath))
                m_TracksLed++;
            if (!ReferenceEquals(path, track.Path))
            {
                track.Path = path;
                track.PhaseS = GroomerRules.PhaseFor(track.Seed, GroomerRules.PeriodSeconds(path.LengthM));
                track.Ground = default;
                track.WriteNow = true;
            }
        }

        /// <summary>Everything the worker reads is its own copy.</summary>
        private void StartClear(Track track)
        {
            float2 min = float.MaxValue, max = float.MinValue;
            foreach (float3 m in m_ClearMarks)
            {
                min = math.min(min, m.xy - m.z);
                max = math.max(max, m.xy + m.z);
            }
            var boxes = new List<SnowcatBox>(m_ClearBoxes);
            foreach (SnowcatBox b in m_OwnBoxes)
                if (math.all(b.Center > min) && math.all(b.Center < max))
                    boxes.Add(b);
            var pipes = new List<SnowcatPipe>(m_OwnPipes);
            // a cat track under a lift is the player's own layout (AvoidLines)
            var lifts = track.IsTrail ? new List<GroomerCenterline.LiftPiece>(m_LiftPieces) : new List<GroomerCenterline.LiftPiece>();
            GroomerPath path = track.BasePath;
            m_ClearTask = Task.Run(() =>
            {
                var space = new SnowcatSpace();
                foreach (SnowcatBox b in boxes)
                    space.Add(b);
                foreach (SnowcatPipe pipe in pipes)
                    for (int side = -1; side <= 1; side += 2)
                        space.Add(pipe.Wall(side));
                GroomerPath led = SnowcatLane.Around(path, space, lifts, pipes, out int narrow);
                return (led, narrow);
            });
        }
    }
}
