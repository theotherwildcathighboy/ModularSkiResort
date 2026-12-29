// PanoramaSystem.cs - the painted trail map in game: what the hub hands over (Input), the two Unity jobs that read the world, the buffers.
// Heights samples the terrain and the water into the main grid (the hub's box plus MarginM) and the 32 m backdrop; Snapshot collects the trees,
// buildings and roads of the box from the static search trees and is the only job with component lookups. Everything after them is
// PanoramaPasses and PrintMap on our own threads (PanoramaSystem.Paint), the same code tests/PanoramaBatch runs.
// PanoramaSystem.Hub shows the pictures in the hub, PanoramaSystem.Export saves the poster, PanoramaSystem.Places scans the services.
// Any failure logs one line and turns the painted map off for this load: the hub shows Plan. The layout guard (GameLayoutGuardSystem) switches
// the system off when a struct its jobs hold changed size. Never saved: nothing here reads or writes save data (check-never-saved).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using LWork = SkiResortMod.Systems.PanoramaWork<SkiResortMod.Systems.PanoLF, SkiResortMod.Systems.PanoLC, SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoTree>,
    SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoItem>, SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoContent>,
    SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoTrail>, SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoLift>,
    SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoBuilding>, SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoStation>,
    SkiResortMod.Systems.PanoLI<Unity.Mathematics.float2>>;
using AWork = SkiResortMod.Systems.PanoramaWork<SkiResortMod.Systems.PanoAF, SkiResortMod.Systems.PanoAC, SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoTree>,
    SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoItem>, SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoContent>,
    SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoTrail>, SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoLift>,
    SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoBuilding>, SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoStation>,
    SkiResortMod.Systems.PanoAI<Unity.Mathematics.float2>>;

namespace SkiResortMod.Systems
{
    // ---- the buffers of PanoramaPasses: NativeList for the single jobs, its deferred array for the parallel ones ---------------------------

    /// <summary>A NativeList sized to the exact length, and given back. NativeList.Resize rounds the capacity up to a
    /// power of two (Unity.Collections UnsafeList.SetCapacity: math.ceilpow2), so a poster's 8.6 M-pixel buffers took 16.8 M elements.
    /// Resize here grows to n exactly: m_length = n, then TrimExcess (UnsafeList.ResizeExact: allocate n, copy the old capacity's
    /// elements, free the old block). Release: Clear + TrimExcess frees the block and leaves an empty list (Ptr null; AsArray gives a
    /// length-0 view; Dispose and a later Resize handle it). Burst-compatible (one pointer write).</summary>
    internal static class PanoList
    {
        public static unsafe void Resize<T>(NativeList<T> l, int n) where T : unmanaged
        {
            if (n > l.Capacity)
            {
                l.GetUnsafeList()->m_length = n;
                l.TrimExcess();
            }
            else
                l.ResizeUninitialized(n);
        }

        public static void Release<T>(NativeList<T> l) where T : unmanaged
        {
            if (!l.IsCreated)
                return;
            l.Clear();
            l.TrimExcess();
        }
    }

    internal struct PanoLF : PanoramaPasses.IFloats
    {
        public NativeList<float> L;
        public float Get(int i) => L[i];
        public void Set(int i, float v) => L[i] = v;
        public int Count => L.Length;
        public void Add(float v) => L.Add(v);
        public void Clear() => L.Clear();
        public void Resize(int n) => PanoList.Resize(L, n);
        public void Release() => PanoList.Release(L);
    }

    internal struct PanoLC : PanoramaPasses.IColors
    {
        public NativeList<float3> L;
        public float3 Get(int i) => L[i];
        public void Set(int i, float3 c) => L[i] = c;
        public int Count => L.Length;
        public void Resize(int n) => PanoList.Resize(L, n);
        public void Release() => PanoList.Release(L);
    }

    internal struct PanoLI<T> : PanoramaPasses.IItems<T> where T : unmanaged
    {
        public NativeList<T> L;
        public T Get(int i) => L[i];
        public void Set(int i, T v) => L[i] = v;
        public int Count => L.Length;
        public void Add(T v) => L.Add(v);
        public void Clear() => L.Clear();
        public void Resize(int n) => PanoList.Resize(L, n);
        public void Release() => PanoList.Release(L);
    }

    /// <summary>A parallel job's view of a list: fixed length (the passes a parallel job runs never grow or clear a buffer).</summary>
    internal struct PanoAF : PanoramaPasses.IFloats
    {
        [NativeDisableParallelForRestriction] public NativeArray<float> A;
        public float Get(int i) => A[i];
        public void Set(int i, float v) => A[i] = v;
        public int Count => A.Length;
        public void Add(float v) { }
        public void Clear() { }
        public void Resize(int n) { }
        public void Release() { }
    }

    internal struct PanoAC : PanoramaPasses.IColors
    {
        [NativeDisableParallelForRestriction] public NativeArray<float3> A;
        public float3 Get(int i) => A[i];
        public void Set(int i, float3 c) => A[i] = c;
        public int Count => A.Length;
        public void Resize(int n) { }
        public void Release() { }
    }

    internal struct PanoAI<T> : PanoramaPasses.IItems<T> where T : unmanaged
    {
        [NativeDisableParallelForRestriction] public NativeArray<T> A;
        public T Get(int i) => A[i];
        public void Set(int i, T v) => A[i] = v;
        public int Count => A.Length;
        public void Add(T v) { }
        public void Clear() { }
        public void Resize(int n) { }
        public void Release() { }
    }

    /// <summary>A tree prefab: conifer 0/1 and its GrowthScaleData sizes by state (child, teen, adult, elderly, dead).</summary>
    internal struct PanoTreePrefab
    {
        public int Conifer;
        public float3 Child, Teen, Adult, Elderly, Dead;
    }

    public sealed partial class PanoramaSystem : GameSystemBase
    {
        private const string Tag = "Hub [panorama]";

        /// <summary>The main height grid: the hub's box plus MarginM each side, cells of at least MainCellM, at most MainMaxCells per side.</summary>
        public const float MarginM = 900f, MainCellM = 4f;
        public const int MainMaxCells = 1100;
        /// <summary>The backdrop grid: BackCellM over the whole playable map (WorldHalfM each side of the center).</summary>
        public const float BackCellM = 32f, WorldHalfM = 7168f;
        // ---- jobs ----------------------------------------------------------------------------------------------------------------------

        [BurstCompile]
        private struct HeightsJob : IJobParallelFor
        {
            [ReadOnly] public TerrainHeightData Height;
            public PanoGrid Main, Back;
            [NativeDisableParallelForRestriction] public NativeArray<float> M, B;
            // The water depths (WaterSystem.GetSurfaceData) and the flow (GetVelocitiesSurfaceData; HasFlow 0 = no readback: all
            // still), the sea level (HasSea 0 = no sea). M/B get the water SURFACE (terrain + depth), WM/WB the water code, WS the row stats.
            [ReadOnly] public WaterSurfaceData<SurfaceWater> Water, Flow;
            public int HasWater, HasFlow, HasSea;
            public float SeaLevel;
            [NativeDisableParallelForRestriction] public NativeArray<float> WM, WB, WS;

            public void Execute(int row)
            {
                bool main = row < Main.Rows;
                PanoGrid g = main ? Main : Back;
                int r = main ? row : row - Main.Rows;
                if (r >= g.Rows)
                    return;
                float wet = 0f, open = 0f, sea = 0f, speedSum = 0f, speedMax = 0f;
                for (int c = 0; c < g.Cols; c++)
                {
                    var p = new float3(g.MinX + c * g.Cell, 0f, g.MinZ + r * g.Cell);
                    float h = TerrainUtils.SampleHeight(ref Height, p);
                    float code = 0f;
                    if (HasWater != 0)
                    {
                        float depth = WaterUtils.SampleDepth(ref Water, p);
                        if (depth > PanoramaRules.WaterMinDepthM)
                        {
                            float speed = HasFlow != 0 ? math.length(WaterUtils.SampleVelocity(ref Flow, p)) : 0f;
                            code = PanoramaRules.WaterCode(depth, speed, h + depth, SeaLevel, HasSea != 0);
                            h += depth;
                            wet += 1f;
                            open += code < 0f ? 1f : 0f;
                            sea += HasSea != 0 && math.abs(h - SeaLevel) <= PanoramaRules.SeaBandM ? 1f : 0f;
                            speedSum += speed;
                            speedMax = math.max(speedMax, speed);
                        }
                    }
                    if (main)
                    {
                        M[r * g.Cols + c] = h;
                        if (HasWater != 0)   // without water the two code maps have no cells
                            WM[r * g.Cols + c] = code;
                    }
                    else
                    {
                        B[r * g.Cols + c] = h;
                        if (HasWater != 0)
                            WB[r * g.Cols + c] = code;
                    }
                }
                int k = row * PanoField<PanoLF>.WaterStatStride;
                WS[k] = wet;
                WS[k + 1] = open;
                WS[k + 2] = sea;
                WS[k + 3] = speedSum;
                WS[k + 4] = speedMax;
            }
        }

        /// <summary>The trees of the box and the buildings the map reads (PanoramaReach), told apart by the search tree's own mask
        /// (SearchSystem.cs:121-135; every building prefab has HasLot, BuildingInitializeSystem.cs:875): no component of a street lamp, a
        /// parked car or a far house is read.</summary>
        private struct ObjectCollector : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 Box;
            public PanoGrid Main;
            public int2 Cells;
            public PanoLF Grid, LotM;   // the resort's distance grid; the distance of each entry of Lots
            public NativeList<Entity> Trees, Lots;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, Box);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if ((bounds.m_Mask & (BoundsMask.IsTree | BoundsMask.HasLot)) == 0 || !MathUtils.Intersect(bounds.m_Bounds.xz, Box))
                    return;
                if ((bounds.m_Mask & BoundsMask.IsTree) != 0)
                {
                    Trees.Add(entity);
                    return;
                }
                float far = PanoramaReach.Distance(ref Grid, Main, Cells, MathUtils.Center(bounds.m_Bounds.xz));
                if (!PanoramaReach.Reads(far, math.cmax(MathUtils.Size(bounds.m_Bounds.xz))))
                    return;
                Lots.Add(entity);
                LotM.Add(far);
            }
        }

        /// <summary>Collects the static objects in the box (the static tree holds no Temp, SearchSystem.cs:344-358).</summary>
        [BurstCompile]
        private struct SnapshotJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Search;
            [ReadOnly] public ComponentLookup<Game.Objects.Tree> Trees;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<Game.Buildings.Building> Buildings;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> Geometry;
            [ReadOnly] public NativeParallelHashMap<Entity, int> Traits;
            [ReadOnly] public NativeParallelHashMap<Entity, PanoTreePrefab> TreePrefabs;
            [ReadOnly] public NativeParallelHashSet<Entity> Lodges;
            // The major roads (the net search tree holds no Temp either, Game.Net.SearchSystem queries)
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> NetSearch;
            [ReadOnly] public ComponentLookup<Game.Net.Curve> Curves;
            [ReadOnly] public ComponentLookup<Game.Net.Road> Roads;
            [ReadOnly] public ComponentLookup<RoadData> RoadPrefabs;
            [ReadOnly] public ComponentLookup<NetGeometryData> NetGeometry;
            // The road names (the edge's aggregate, named on the main thread) and the lifts (the anchors of the road selection)
            [ReadOnly] public ComponentLookup<Game.Net.Aggregated> Aggregated;
            [ReadOnly] public NativeArray<PanoLift> Lifts;
            public NativeList<float> OutRoadAggs;
            // The trails (their points) and the resort's places: the anchors of the building search (PanoramaReach)
            [ReadOnly] public NativeArray<PanoTrail> Trails;
            [ReadOnly] public NativeArray<float2> Pts;
            [ReadOnly] public NativeArray<float> Places;
            public PanoGrid Main;
            public NativeList<PanoTree> OutTrees;
            public NativeList<PanoBuilding> OutBuildings;
            public NativeList<float> OutRoads;

            /// <summary>The trees of the box and the nearest buildings of the resort.</summary>
            private void CollectBuildings(ref PanoAI<PanoLift> lifts, out ObjectCollector c)
            {
                var trails = new PanoAI<PanoTrail> { A = Trails };
                var pts = new PanoAI<float2> { A = Pts };
                var places = new PanoLF { L = new NativeList<float>(Places.Length + 1, Allocator.Temp) };
                places.L.AddRange(Places);
                c = new ObjectCollector
                {
                    Box = new Bounds2(new float2(Main.MinX, Main.MinZ), new float2(Main.MaxX, Main.MaxZ)), Main = Main, Cells = PanoramaReach.Size(Main),
                    Grid = new PanoLF { L = new NativeList<float>(4096, Allocator.Temp) }, LotM = new PanoLF { L = new NativeList<float>(1024, Allocator.Temp) },
                    Trees = new NativeList<Entity>(8192, Allocator.Temp), Lots = new NativeList<Entity>(1024, Allocator.Temp),
                };
                PanoramaReach.Fill(ref c.Grid, Main, ref trails, ref pts, ref lifts, ref places);
                Search.Iterate(ref c);
                PanoramaReach.Nearest(ref c.LotM, PanoramaReach.MostBuildings);
                int kept = 0;
                for (int i = 0; i < c.Lots.Length; i++)
                    if (c.LotM.Get(i) > 0.5f)
                        c.Lots[kept++] = c.Lots[i];
                c.Lots.ResizeUninitialized(kept);
            }

            public void Execute()
            {
                OutTrees.Clear();
                OutBuildings.Clear();
                var found = new NativeList<Entity>(1024, Allocator.Temp);
                var lifts = new PanoAI<PanoLift> { A = Lifts };
                CollectBuildings(ref lifts, out ObjectCollector objects);
                found.AddRange(objects.Trees.AsArray());
                found.AddRange(objects.Lots.AsArray());
                for (int i = 0; i < found.Length; i++)
                {
                    Entity e = found[i];
                    if (!Transforms.TryGetComponent(e, out Game.Objects.Transform tf) || !Prefabs.TryGetComponent(e, out PrefabRef pr))
                        continue;
                    float3 p = tf.m_Position;
                    if (p.x < Main.MinX || p.z < Main.MinZ || p.x > Main.MaxX || p.z > Main.MaxZ)
                        continue;
                    if (Trees.TryGetComponent(e, out Game.Objects.Tree tree))
                    {
                        int state = (int)tree.m_State;
                        if ((state & 0x30) != 0 || !TreePrefabs.TryGetValue(pr.m_Prefab, out PanoTreePrefab tp))
                            continue;   // a stump or a collected tree; an unknown prefab
                        float3 size = (state & 8) != 0 ? tp.Dead : (state & 4) != 0 ? tp.Elderly : (state & 2) != 0 ? tp.Adult : (state & 1) != 0 ? tp.Teen : tp.Child;
                        if (!(size.y > 0.5f))
                            continue;   // as the scene loader: a bush under half a meter
                        OutTrees.Add(new PanoTree
                        {
                            X = p.x, Z = p.z, Y = p.y, CrownW = (size.x + size.z) * 0.5f, HeightM = size.y, State = state & 0x0F, Broadleaf = tp.Conifer != 0 ? 0 : 1,
                        });
                        continue;
                    }
                    if (!Buildings.HasComponent(e) || !Geometry.TryGetComponent(pr.m_Prefab, out ObjectGeometryData g))
                        continue;
                    float w = g.m_Bounds.max.x - g.m_Bounds.min.x, d = g.m_Bounds.max.z - g.m_Bounds.min.z, h = g.m_Size.y;
                    if (h < 2f || !(w > 0f) || !(d > 0f))
                        continue;   // flat items (parking lots, placeholders) are not buildings in the painting
                    int shape = PanoramaShapes.Of(Traits.TryGetValue(pr.m_Prefab, out int traits) ? traits : 0, w, d, h);
                    if (shape == PanoramaShapes.None)
                        continue;
                    PanoramaShapes.Size(shape, ref w, ref d, ref h);
                    float3 c = shape != PanoramaShapes.House ? p : p + math.rotate(tf.m_Rotation, new float3(MathUtils.Center(g.m_Bounds).x, 0f, MathUtils.Center(g.m_Bounds).z));
                    float ang = math.degrees(2f * math.atan2(tf.m_Rotation.value.y, tf.m_Rotation.value.w));
                    OutBuildings.Add(new PanoBuilding { X = c.x, Z = c.z, W = w, D = d, H = h, AngleDeg = ang, Lodge = Lodges.Contains(pr.m_Prefab) ? 1 : 0, Shape = shape });
                }
                found.Clear();
                var it = new XzBoxCollector(new Bounds2(new float2(Main.MinX, Main.MinZ), new float2(Main.MaxX, Main.MaxZ)), found);
                // Every road edge of the box is a candidate (a small one only within PanoramaRoads.AccessReachM of the base anchor);
                // PanoramaRoads.SelectRoads keeps the major roads and highways, the small roads near the resort and the access road, and joins
                // the edges of one named road into one record (the host runs the same function on its scene)
                OutRoads.Clear();
                OutRoadAggs.Clear();
                var anchors = new PanoLF { L = new NativeList<float>(64, Allocator.Temp) };
                var buildings = new PanoLI<PanoBuilding> { L = OutBuildings };
                PanoramaRoads.Anchors(ref lifts, ref buildings, ref anchors);
                bool hasBase = PanoramaRoads.BaseAnchor(ref lifts, ref buildings, out float2 baseAt);
                var cand = new PanoLF { L = new NativeList<float>(4096, Allocator.Temp) };
                var aggs = new NativeParallelHashMap<Entity, int>(64, Allocator.Temp);
                NetSearch.Iterate(ref it);
                for (int i = 0; i < found.Length; i++)
                {
                    Entity e = found[i];
                    if (!Roads.HasComponent(e) || !Curves.TryGetComponent(e, out Game.Net.Curve curve) || !Prefabs.TryGetComponent(e, out PrefabRef pr)
                        || !RoadPrefabs.TryGetComponent(pr.m_Prefab, out RoadData rd))
                        continue;   // a node, a track, a path, a pipe
                    int kind = PanoramaRoads.KindOf((rd.m_Flags & RoadFlags.UseHighwayRules) != 0, rd.m_SpeedLimit);   // The speed bands
                    if (kind == PanoramaRoads.KindSmall)
                    {
                        float reach = PanoramaRoads.AccessReachM;
                        if (!hasBase || math.min(math.distance(curve.m_Bezier.a.xz, baseAt), math.distance(curve.m_Bezier.d.xz, baseAt)) > reach)
                            continue;   // a small road far from the base: neither near the resort nor on its access road
                    }
                    float width = NetGeometry.TryGetComponent(pr.m_Prefab, out NetGeometryData ng) ? ng.m_DefaultWidth : 12f;
                    int n = math.clamp((int)math.ceil(curve.m_Length / PanoramaPasses.RoadStepM) + 1, 2, PanoramaPasses.RoadMaxSamples);
                    if (cand.L.Length + PanoramaRoads.Head + 3 * n > PanoramaRoads.CandMaxFloats)
                        continue;
                    int name = -1;
                    if (Aggregated.TryGetComponent(e, out Game.Net.Aggregated ag) && ag.m_Aggregate != Entity.Null && !aggs.TryGetValue(ag.m_Aggregate, out name))
                    {
                        name = OutRoadAggs.Length / 4;
                        aggs.TryAdd(ag.m_Aggregate, name);
                        OutRoadAggs.Add(ag.m_Aggregate.Index & 0xFFFF);
                        OutRoadAggs.Add((ag.m_Aggregate.Index >> 16) & 0xFFFF);
                        OutRoadAggs.Add(ag.m_Aggregate.Version & 0xFFFF);
                        OutRoadAggs.Add((ag.m_Aggregate.Version >> 16) & 0xFFFF);
                    }
                    cand.Add(n);
                    cand.Add(width);
                    cand.Add(kind);
                    cand.Add(name);
                    for (int k = 0; k < n; k++)
                    {
                        float3 q = MathUtils.Position(curve.m_Bezier, k / (float)(n - 1));
                        cand.Add(q.x);
                        cand.Add(q.y);
                        cand.Add(q.z);
                    }
                }
                var work = new PanoLF { L = new NativeList<float>(1024, Allocator.Temp) };
                var chain = new PanoLF { L = new NativeList<float>(64, Allocator.Temp) };
                var outRoads = new PanoLF { L = OutRoads };
                PanoramaRoads.SelectRoads(ref cand, ref anchors, baseAt, hasBase, ref work, ref chain, ref outRoads, PanoramaPasses.RoadMaxFloats);
                aggs.Dispose();
                cand.L.Dispose();
                work.L.Dispose();
                chain.L.Dispose();
                anchors.L.Dispose();
                found.Dispose();
            }
        }

        [BurstCompile]
        private struct PrepareJob : IJob
        {
            public LWork W;
            public NativeArray<PanoramaState> S;
            /// <summary>The managed-run flags (XMarkManaged), and the warm Run (1: mark and return, nothing read).</summary>
            public NativeArray<int> Managed;
            public int Warm;

            public void Execute()
            {
                XMarkManaged(Managed, XJobPrepare);
                if (Warm != 0)
                    return;
                PanoramaState st = S[0];
                PanoramaPlan.StepOf(ref W, ref st, PanoramaPlan.StepPrepare);   // SmoothTrails, Prepare
                S[0] = st;
            }
        }

        /// <summary>The single scene / view steps in order: Prepare2, Frame (step 0); Skyline (1); SynthRidges (2); Strokes (3);
        /// LiftLines, BakeLines, Overlay (4).</summary>
        [BurstCompile]
        private struct StepJob : IJob
        {
            public LWork W;
            public NativeArray<PanoramaState> S;
            public int Step;
            /// <summary>As PrepareJob's.</summary>
            public NativeArray<int> Managed;
            public int Warm;

            public void Execute()
            {
                XMarkManaged(Managed, XJobStep);
                if (Warm != 0)
                    return;
                PanoramaState st = S[0];
                PanoramaPlan.StepOf(ref W, ref st, Step);
                S[0] = st;
            }
        }

        /// <summary>A wall-clock stamp between two stages (managed on purpose: Stopwatch; the [cost] line's job times).</summary>
        private struct StampJob : IJob
        {
            public NativeArray<long> T;
            public int K;

            public void Execute() => T[K] = Stopwatch.GetTimestamp();
        }

        // ---- state ---------------------------------------------------------------------------------------------------------------------

        private TerrainSystem m_Terrain;
        private WaterSystem m_Water;   // The water depths and flow (the heights pass)
        private Game.Objects.SearchSystem m_ObjectSearch;
        private Game.Net.SearchSystem m_NetSearch;
        private PrefabSystem m_PrefabSystem;
        private Game.UI.NameSystem m_NameSystem;   // Road names
        private EntityQuery m_TreePrefabQuery;

        private NativeParallelHashMap<Entity, PanoTreePrefab> m_TreePrefabs;
        private NativeParallelHashSet<Entity> m_Lodges;
        private NativeParallelHashMap<Entity, int> m_Traits;   // PanoramaShapes bits of the building prefabs that may be no houses
        private EntityQuery m_TraitQuery;
        private bool m_PrefabsRead;
        private readonly ViewMemory m_Views = new ViewMemory();

        /// <summary>One request's input: the hub's trails and lifts (world plan points), names for the labels, the box.</summary>
        private sealed class Input
        {
            public readonly List<PanoTrail> Trails = new List<PanoTrail>();
            public readonly List<PanoLift> Lifts = new List<PanoLift>();
            public readonly List<float2> Pts = new List<float2>();
            public readonly List<string> TrailNames = new List<string>(), LiftNames = new List<string>();
            public readonly List<Entity> TrailEntities = new List<Entity>(), LiftEntities = new List<Entity>(), LiftTops = new List<Entity>();
            /// <summary>Per trail: the mark (PosterRules.MarkShape) and its color, and the saved number (0 = none). A picture shows the number where
            /// the name has no room.</summary>
            public readonly List<float4> Marks = new List<float4>();
            public readonly List<int> Numbers = new List<int>();
            /// <summary>The ski area's bases (SkiBaseAreaSystem) and the building each name flies to.</summary>
            public readonly List<PrintScene.Base> Bases = new List<PrintScene.Base>();
            public readonly List<Entity> BaseEntities = new List<Entity>();
            /// <summary>The texts, in the player's language and units.</summary>
            public string AreaName = "", Title = "Trail map", Season = "", North = "N";
            public int Stars;
            private readonly Dictionary<float, string> m_Heights = new Dictionary<float, string>();
            public float2 BoxMin;
            public float BoxSize;
            public long Hash;
            /// <summary>The hub's summit and base (x, z, meters, w = 1 when there is one), set by SetAreaPoints.</summary>
            public bool AreaGiven;
            public float4 AreaSummit, AreaBase, AreaLow, AreaPeakA, AreaPeakB;
            /// <summary>The world places (PanoramaPlaces.PlaceStride records: our buildings, the lot groups, the vanilla places and
            /// stops of the places scan) and the area's parking totals (the poster key).</summary>
            public readonly List<float> Places = new List<float>();
            public int LotSpaces, StreetSpaces;
            /// <summary>The ski area (MapAreaRows.KeyOf of its Welcome Sign, 0 = the lifts and trails without one).</summary>
            public long Area;

            /// <summary>The heights the picture names, as text: made on the main thread, read by the paint thread.</summary>
            public string HeightText(float m) => m_Heights.TryGetValue(m, out string s) ? s : "";

            public void SetHeights(Func<float, string> text)
            {
                m_Heights.Clear();
                foreach (PrintScene.Base b in Bases)
                    m_Heights[b.M] = text(b.M);
                foreach (float4 p in new[] { AreaSummit, AreaPeakA, AreaPeakB })
                    if (p.w > 0f)
                        m_Heights[p.z] = text(p.z);
            }

            /// <summary>Every text of the picture (the choice of the fonts).</summary>
            public IEnumerable<string> Names()
            {
                yield return AreaName;
                foreach (string s in TrailNames)
                    yield return s;
                foreach (string s in LiftNames)
                    yield return s;
                foreach (PrintScene.Base b in Bases)
                    yield return b.Name;
            }

            /// <summary>What the printed names add to the painting's input (HashOf).</summary>
            public long NamesHash()
            {
                long h = North.GetHashCode();
                foreach (int n in Numbers)
                    h = unchecked(h * 31L + n);
                foreach (PrintScene.Base b in Bases)
                    h = unchecked(((h * 31L + (b.Name ?? "").GetHashCode()) * 31L + b.At.GetHashCode()) * 31L + (b.Main ? 1 : 0));
                foreach (KeyValuePair<float, string> t in m_Heights)
                    h = unchecked(h * 31L + t.Value.GetHashCode());
                return h;
            }

            public void Clear()
            {
                Places.Clear();
                Marks.Clear();
                Numbers.Clear();
                Bases.Clear();
                BaseEntities.Clear();
                m_Heights.Clear();
                AreaName = Season = "";
                Area = Stars = 0;
                LotSpaces = StreetSpaces = 0;
                Trails.Clear();
                Lifts.Clear();
                Pts.Clear();
                TrailNames.Clear();
                LiftNames.Clear();
                TrailEntities.Clear();
                LiftEntities.Clear();
                LiftTops.Clear();
                BoxSize = 0f;
                Hash = 0;
                AreaGiven = false;
                AreaSummit = AreaBase = AreaLow = AreaPeakA = AreaPeakB = float4.zero;
            }

            public void CopyFrom(Input o)
            {
                Clear();
                Trails.AddRange(o.Trails);
                Lifts.AddRange(o.Lifts);
                Pts.AddRange(o.Pts);
                TrailNames.AddRange(o.TrailNames);
                LiftNames.AddRange(o.LiftNames);
                TrailEntities.AddRange(o.TrailEntities);
                LiftEntities.AddRange(o.LiftEntities);
                LiftTops.AddRange(o.LiftTops);
                BoxMin = o.BoxMin;
                BoxSize = o.BoxSize;
                Hash = o.Hash;
                AreaGiven = o.AreaGiven;
                AreaSummit = o.AreaSummit;
                AreaBase = o.AreaBase;
                AreaLow = o.AreaLow;
                AreaPeakA = o.AreaPeakA;
                AreaPeakB = o.AreaPeakB;
                Places.AddRange(o.Places);
                LotSpaces = o.LotSpaces;
                StreetSpaces = o.StreetSpaces;
                Area = o.Area;
                Marks.AddRange(o.Marks);
                Numbers.AddRange(o.Numbers);
                Bases.AddRange(o.Bases);
                BaseEntities.AddRange(o.BaseEntities);
                foreach (KeyValuePair<float, string> t in o.m_Heights)
                    m_Heights[t.Key] = t.Value;
                AreaName = o.AreaName;
                Title = o.Title;
                Season = o.Season;
                Stars = o.Stars;
                North = o.North;
            }
        }

        private readonly Input m_Next = new Input();
        /// <summary>The request that AddTrail, AddLift and the others fill: m_Next, or the Overview's own (BeginMountain).</summary>
        private Input m_To;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_To = m_Next;
            TakePlacesTypes();   // FIRSTSYNC: PanoramaSystem.Places.cs
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<Game.Objects.Tree>(isReadOnly: true);
            GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            GetComponentLookup<Game.Buildings.Building>(isReadOnly: true);
            GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            GetComponentLookup<Game.Net.Curve>(isReadOnly: true);
            GetComponentLookup<Game.Net.Road>(isReadOnly: true);
            GetComponentLookup<RoadData>(isReadOnly: true);
            GetComponentLookup<NetGeometryData>(isReadOnly: true);
            GetComponentLookup<Game.Net.Aggregated>(isReadOnly: true);
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Water = World.GetOrCreateSystemManaged<WaterSystem>();
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_NameSystem = World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
            m_TreePrefabQuery = GetEntityQuery(ComponentType.ReadOnly<TreeData>(), ComponentType.ReadOnly<PrefabData>());
            m_TraitQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<PrefabData>() },
                Any = new[]
                {
                    ComponentType.ReadOnly<WindPoweredData>(), ComponentType.ReadOnly<WaterTowerData>(), ComponentType.ReadOnly<TelecomFacilityData>(), ComponentType.ReadOnly<DisasterFacilityData>(),
                    ComponentType.ReadOnly<PowerPlantData>(), ComponentType.ReadOnly<Game.Prefabs.TransformerData>(), ComponentType.ReadOnly<BatteryData>(), ComponentType.ReadOnly<ExtractorFacilityData>(),
                    ComponentType.ReadOnly<WaterPumpingStationData>(), ComponentType.ReadOnly<SewageOutletData>(), ComponentType.ReadOnly<PlaceholderBuildingData>(), ComponentType.ReadOnly<ParkData>(),
                    ComponentType.ReadOnly<AttractionData>(),
                },
            });
            // Job reflection data and JIT before the first Schedule (the SkiLodgeParkingSystem precedent). Schedules nothing.
            IJobParallelForExtensions.EarlyJobInit<HeightsJob>();
            IJobExtensions.EarlyJobInit<SnapshotJob>();
            IJobExtensions.EarlyJobInit<PrepareJob>();
            IJobExtensions.EarlyJobInit<StepJob>();
            IJobExtensions.EarlyJobInit<StampJob>();
            IJobExtensions.EarlyJobInit<XProbeJob>();            // the paint threads' jobs (Run)
            IJobExtensions.EarlyJobInit<XRowsJob>();
            IJobExtensions.EarlyJobInit<SplitJob>();
            IJobExtensions.EarlyJobInit<PrintJob>();
            IJobExtensions.EarlyJobInit<LetterJob>();
            CreatePlaces();   // The places scan's query and job init
            Mod.Log.Info($"{nameof(PanoramaSystem)} created ({Px} px pictures on request)");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Sweep(wait: true);
            ResetHub();
            ResetMountain();
            CancelExport();   // an export of the last city stops with it
            m_XSavedHere = m_XGrowStreak = 0;
            m_XReserveHigh = 0;
            ExportStatus = ExportIdle;
            ExportFile = ExportTrails = "";
            ExportRevision++;
            m_Views.Clear();   // a scanned view belongs to its city's terrain
            m_PrefabsRead = false;   // prefab sets can change between loads (asset packs)
            ResetPlaces();           // The places scan of the last city
            if (mode.IsGame())
                StartWarm();   // the painting's managed code compiled on a worker thread, once per process
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (!mode.IsGame())
                return;
            ResolveRestroomPrefabs();   // The restroom line at every load, map opened or not
            Rehearse();
        }

        protected override void OnDestroy()
        {
            Sweep(wait: true);
            XWork shown = m_HWork, mountain = m_MWork;
            ResetHub();
            ResetMountain();
            EndExport(shown, mountain);
            DestroyHub();
            DestroyMountain();
            if (m_TreePrefabs.IsCreated) m_TreePrefabs.Dispose();
            if (m_Lodges.IsCreated) m_Lodges.Dispose();
            if (m_Traits.IsCreated) m_Traits.Dispose();
            DisposePlaces();
            base.OnDestroy();
        }

        // ---- the hub's side ------------------------------------------------------------------------------------------------------------

        /// <summary>Starts a request: the hub adds the area's trails, lifts, bases and texts, then calls Commit or Export.</summary>
        internal void BeginInput()
        {
            m_Next.Clear();
            m_To = m_Next;
        }

        /// <summary>One trail: its world plan points (a spine, or an outline when <paramref name="loop"/>), TrailRules.Trail* kind,
        /// rating band, mean width (m), name and entity for the labels. <paramref name="ink"/>, <paramref name="shape"/> and
        /// <paramref name="color"/> are the line's ink and the mark in the grading scheme in use (the hub's TrailMarkAndInk).</summary>
        internal void AddTrail(float2[] pts, bool loop, int trailKind, int band, float widthM, string name, Entity entity, int ink, int shape, float3 color, int number)
        {
            if (pts == null || pts.Length < 2)
                return;
            int kind = trailKind == TrailRules.TrailNatural ? PanoramaRules.SwathNatural : trailKind == TrailRules.TrailCatTrack ? PanoramaRules.SwathCatTrack
                : trailKind == TrailRules.TrailBowl ? PanoramaRules.SwathBowl : PanoramaRules.SwathGroomed;   // a 1.0.x run area: groomed (Scene.cs)
            m_To.Trails.Add(new PanoTrail { First = m_To.Pts.Count, Count = pts.Length, Kind = kind, Band = band, Loop = loop ? 1 : 0, WidthM = loop ? 0f : widthM, Ink = ink });
            m_To.Pts.AddRange(pts);
            m_To.TrailNames.Add(name ?? "");
            m_To.TrailEntities.Add(entity);
            m_To.Marks.Add(new float4(shape, color));
            m_To.Numbers.Add(number);
        }

        /// <summary>One base area with a name: its middle, the height it is marked with, the building its name flies to.</summary>
        internal void AddBase(string name, float2 at, float m, bool main, Entity building)
        {
            m_To.Bases.Add(new PrintScene.Base { Name = name, At = at, M = m, Main = main });
            m_To.BaseEntities.Add(building);
        }

        /// <summary>The ski area and the texts of its pictures; after the bases and the area points (their heights become text here).</summary>
        internal void SetTexts(Entity area, string name, string title, string season, int stars, string north, Func<float, string> heightText)
        {
            m_To.Area = MapAreaRows.KeyOf(area);
            m_To.AreaName = name ?? "";
            m_To.Title = title ?? "";
            m_To.Season = season ?? "";
            m_To.Stars = stars;
            m_To.North = north ?? "";
            m_To.SetHeights(heightText);
        }

        /// <summary>One lift: base and top station (world plan points); towers are synthesized every ~115 m (PanoramaPasses.Prepare).</summary>
        internal void AddLift(float2 basePt, float2 topPt, string name, Entity entity, Entity top = default)
        {
            m_To.Lifts.Add(new PanoLift { Base = basePt, Top = topPt, TowerCount = -1 });
            m_To.LiftNames.Add(name ?? "");
            m_To.LiftEntities.Add(entity);
            m_To.LiftTops.Add(top);
        }

        /// <summary>One world place (PanoramaPlaces: kind, plan point, fact bits, car spaces, height in meters; 0 = a ground point).
        /// At most PanoramaPlaces.MaxPlaces per request.</summary>
        internal void AddPlace(int kind, float2 p, int facts, int spaces, float heightM)
        {
            var l = new PlaceFloats { L = m_To.Places };
            PanoramaPlaces.AddPlace(ref l, 0, kind, p, facts, spaces, heightM);
        }

        /// <summary>The area's lot and garage spaces and its street spaces (the poster key's parking line).</summary>
        internal void SetParkingTotals(int lotSpaces, int streetSpaces)
        {
            m_To.LotSpaces = lotSpaces;
            m_To.StreetSpaces = streetSpaces;
        }

        /// <summary>The area's summit and base as the hub defines them (its Mountain values): where each is measured (world xz,
        /// NaN = none) and its value in meters. The Summit and Base markers of the painting sit there and carry these values, and so does the
        /// poster. The points come from the trails (already in the input hash), the values are not hashed: a label's text is drawn by the hub.</summary>
        internal void SetAreaPoints(float2 summitAt, float summitM, float2 baseAt, float baseM)
            => SetAreaPoints(summitAt, summitM, baseAt, baseM, new float2(float.NaN), float.NaN, null);

        /// <summary>Also the lowest trail point (NaN = none: the hub gives it only when it lies 100 ft or more below the base) and the
        /// secondary peaks (x, z, meters; the first two are kept).</summary>
        internal void SetAreaPoints(float2 summitAt, float summitM, float2 baseAt, float baseM, float2 lowAt, float lowM, IReadOnlyList<float3> peaks)
        {
            m_To.AreaGiven = true;
            m_To.AreaSummit = math.all(math.isfinite(summitAt)) && math.isfinite(summitM) ? new float4(summitAt, summitM, 1f) : float4.zero;
            m_To.AreaBase = math.all(math.isfinite(baseAt)) && math.isfinite(baseM) ? new float4(baseAt, baseM, 1f) : float4.zero;
            m_To.AreaLow = math.all(math.isfinite(lowAt)) && math.isfinite(lowM) ? new float4(lowAt, lowM, 1f) : float4.zero;
            m_To.AreaPeakA = peaks != null && peaks.Count > 0 ? new float4(peaks[0].xy, peaks[0].z, 1f) : float4.zero;
            m_To.AreaPeakB = peaks != null && peaks.Count > 1 ? new float4(peaks[1].xy, peaks[1].z, 1f) : float4.zero;
        }

        /// <summary>The input hash (PanoramaPlaces.InputHash, PanoramaBatch PB-places tests it). It also covers the area points and the places,
        /// so a lodge, a lot or an area point change alone repaints the pictures.</summary>
        private static long HashOf(Input i) => PanoramaPlaces.InputHash(i.BoxMin, i.BoxSize, i.Trails, i.Pts, i.Lifts, i.TrailNames, i.LiftNames,
            i.AreaSummit, i.AreaBase, i.AreaLow, i.AreaPeakA, i.AreaPeakB, i.Places, i.LotSpaces, i.StreetSpaces) ^ i.NamesHash();

        // ---- the frame -----------------------------------------------------------------------------------------------------------------

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(PanoramaSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            Sweep(wait: false);
            ExportStep();
            PlacesStep();   // the places scan (the Plan needs it too, so a failed painting does not stop it)
            HubStep();
            MountainStep();   // after the trail map and the export: they paint first
        }

        /// <summary>The input lists, the grids and the state of one picture (no job holds them yet).</summary>
        private static void FillFront(ref LWork l, NativeArray<PanoramaState> state, Input inp, in PanoramaStyle look, int w, int ht)
        {
            l.Trails.L.Clear();
            l.Pts.L.Clear();
            l.Lifts.L.Clear();
            foreach (PanoTrail t in inp.Trails)
                l.Trails.L.Add(t);
            foreach (float2 p in inp.Pts)
                l.Pts.L.Add(p);
            foreach (PanoLift lift in inp.Lifts)
                l.Lifts.L.Add(lift);
            l.Places.L.Clear();
            foreach (float v in inp.Places)
                l.Places.L.Add(v);
            // the grids: the box plus the margin (main), the playable map (backdrop)
            float x0 = math.max(-WorldHalfM, inp.BoxMin.x - MarginM), z0 = math.max(-WorldHalfM, inp.BoxMin.y - MarginM);
            float x1 = math.min(WorldHalfM, inp.BoxMin.x + inp.BoxSize + MarginM), z1 = math.min(WorldHalfM, inp.BoxMin.y + inp.BoxSize + MarginM);
            float cell = math.max(MainCellM, math.max(x1 - x0, z1 - z0) / MainMaxCells);
            var main = new PanoGrid { MinX = x0, MinZ = z0, Cell = cell, Cols = (int)math.floor((x1 - x0) / cell) + 1, Rows = (int)math.floor((z1 - z0) / cell) + 1 };
            int bn = (int)math.round(2f * WorldHalfM / BackCellM) + 1;
            var back = new PanoGrid { MinX = -WorldHalfM, MinZ = -WorldHalfM, Cell = BackCellM, Cols = bn, Rows = bn };
            l.F.M.L.ResizeUninitialized(main.Cols * main.Rows);
            l.F.B.L.ResizeUninitialized(back.Cols * back.Rows);
            l.F.MG = main;
            l.F.BG = back;
            l.F.HasM = 1;
            l.F.HasB = 1;
            l.F.FadeM = 200f;
            state[0] = new PanoramaState { Framing = PanoramaFraming.Fitted, Print = 1, Style = look, Width = w, Height = ht, AreaGiven = inp.AreaGiven ? 1 : 0, AreaSummit = inp.AreaSummit,
                AreaBase = inp.AreaBase, AreaLow = inp.AreaLow, AreaPeakA = inp.AreaPeakA, AreaPeakB = inp.AreaPeakB };
        }

        /// <summary>Heights: the terrain and the water into the two grids.</summary>
        private JobHandle ScheduleHeights(ref LWork l, NativeArray<long> stamps, TerrainHeightData hd)
        {
            PanoGrid main = l.F.MG, back = l.F.BG;
            // The water (the Plan view's read, TrailMapReliefSystem): depths and flow from the CPU readbacks, their writers' deps
            // into Heights, Heights registered as their reader. No readback (a load in progress): no water this time, never a stall.
            WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle waterDeps);
            WaterSurfaceData<SurfaceWater> flow = m_Water.GetVelocitiesSurfaceData(out JobHandle flowDeps);
            bool hasWater = water.isCreated, hasFlow = hasWater && flow.isCreated;
            float seaLevel = m_Water.SeaLevel;
            l.F.WM.Resize(hasWater ? main.Cols * main.Rows : 0);
            l.F.WB.Resize(hasWater ? back.Cols * back.Rows : 0);
            l.F.WS.Resize((main.Rows + back.Rows) * PanoField<PanoLF>.WaterStatStride);
            l.F.HasW = hasWater ? 1 : 0;
            AWork a = Arrays(ref l);

            JobHandle h = new StampJob { T = stamps, K = 0 }.Schedule();
            if (hasWater)
                h = JobHandle.CombineDependencies(h, waterDeps, hasFlow ? flowDeps : default);
            JobHandle heights = new HeightsJob
            {
                Height = hd, Main = main, Back = back, M = a.F.M.A, B = a.F.B.A,
                Water = water, Flow = hasFlow ? flow : water, HasWater = hasWater ? 1 : 0, HasFlow = hasFlow ? 1 : 0,
                HasSea = seaLevel > 0f ? 1 : 0, SeaLevel = seaLevel, WM = a.F.WM.A, WB = a.F.WB.A, WS = a.F.WS.A,
            }.Schedule(main.Rows + back.Rows, 8, h);
            m_Terrain.AddCPUHeightReader(heights);
            if (hasWater)
                m_Water.AddSurfaceReader(heights);
            if (hasFlow)
                m_Water.AddVelocitySurfaceReader(heights);
            return new StampJob { T = stamps, K = 1 }.Schedule(heights);
        }

        /// <summary>Snapshot: the trees, buildings and roads of the main grid's box, after Heights (<paramref name="h"/>).</summary>
        private JobHandle ScheduleSnapshot(ref LWork l, NativeArray<long> stamps, JobHandle h)
        {
            NativeQuadTree<Entity, QuadTreeBoundsXZ> search = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle searchDeps);
            NativeQuadTree<Entity, QuadTreeBoundsXZ> netSearch = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle netDeps);
            JobHandle snap = new SnapshotJob
            {
                Search = search,
                Trees = GetComponentLookup<Game.Objects.Tree>(true),
                Transforms = GetComponentLookup<Game.Objects.Transform>(true),
                Prefabs = GetComponentLookup<PrefabRef>(true),
                Buildings = GetComponentLookup<Game.Buildings.Building>(true),
                Geometry = GetComponentLookup<ObjectGeometryData>(true),
                Traits = m_Traits,
                TreePrefabs = m_TreePrefabs,
                Lodges = m_Lodges,
                NetSearch = netSearch,
                Curves = GetComponentLookup<Game.Net.Curve>(true),
                Roads = GetComponentLookup<Game.Net.Road>(true),
                RoadPrefabs = GetComponentLookup<RoadData>(true),
                NetGeometry = GetComponentLookup<NetGeometryData>(true),
                Aggregated = GetComponentLookup<Game.Net.Aggregated>(true),
                Lifts = l.Lifts.L.AsArray(),
                Trails = l.Trails.L.AsArray(),
                Pts = l.Pts.L.AsArray(),
                Places = l.Places.L.AsArray(),
                OutRoadAggs = l.RoadAggs.L,
                Main = l.F.MG,
                OutTrees = l.InTrees.L,
                OutBuildings = l.Buildings.L,
                OutRoads = l.RoadPts.L,
            }.Schedule(JobHandle.CombineDependencies(h, JobHandle.CombineDependencies(searchDeps, netDeps), Dependency));
            m_ObjectSearch.AddStaticSearchTreeReader(snap);
            m_NetSearch.AddNetSearchTreeReader(snap);
            Dependency = snap;   // the only job with component lookups: the systems writing those types wait for it alone
            return new StampJob { T = stamps, K = 2 }.Schedule(snap);
        }

        private static readonly List<string> s_NoNames = new List<string>();
        private static readonly List<float> s_NoPlaces = new List<float>();

        private static long GeoKey(Input i) => PanoramaPlaces.InputHash(i.BoxMin, i.BoxSize, i.Trails, i.Pts, i.Lifts, s_NoNames, s_NoNames,
            float4.zero, float4.zero, float4.zero, float4.zero, float4.zero, s_NoPlaces, 0, 0);

        /// <summary>The main grid's water for the [cost] line (HeightsJob's row stats): wet cells, open ones, sea ones, the flow speed
        /// mean and max over the wet cells (the bridge's calibration of PanoramaRules.WaterOpenSpeed), the sea level. "" without water.</summary>
        private string WaterText(ref LWork l)
        {
            if (l.F.HasW == 0)
                return "; water: no readback";
            int n = PanoField<PanoLF>.WaterStatStride;
            if (l.F.WS.L.Length < l.F.MG.Rows * n)
                return "";
            float wet = 0f, open = 0f, sea = 0f, sum = 0f, max = 0f;
            for (int r = 0; r < l.F.MG.Rows; r++)
            {
                wet += l.F.WS.L[r * n];
                open += l.F.WS.L[r * n + 1];
                sea += l.F.WS.L[r * n + 2];
                sum += l.F.WS.L[r * n + 3];
                max = math.max(max, l.F.WS.L[r * n + 4]);
            }
            return FormattableString.Invariant($"; water: {wet:F0} of {l.F.MG.Cols * l.F.MG.Rows} cells ({open:F0} open, {sea:F0} sea), speed mean {(wet > 0f ? sum / wet : 0f):F2} max {max:F2}, sea level {m_Water.SeaLevel:F1} m");
        }

        // ---- buffers, prefabs, the texture ---------------------------------------------------------------------------------------------

        private static NativeList<float> F() => new NativeList<float>(0, Allocator.Persistent);

        private static PanoLF LF() => new PanoLF { L = F() };

        private static PanoLI<T> LI<T>() where T : unmanaged => new PanoLI<T> { L = new NativeList<T>(0, Allocator.Persistent) };

        /// <summary>One buffer set, every list empty (each pass sizes its own).</summary>
        private static LWork NewWork() => new LWork
            {
                F = new PanoField<PanoLF> { M = LF(), B = LF(), WM = LF(), WB = LF(), WS = LF() },
                InTrees = LI<PanoTree>(), Trails = LI<PanoTrail>(), Pts = LI<float2>(), Lifts = LI<PanoLift>(), Buildings = LI<PanoBuilding>(),
                Content = LI<PanoContent>(), Stations = LI<PanoStation>(), Towers = LI<float2>(), Trees = LI<PanoTree>(),
                TrailLenM = LF(), TrailBox = LF(), RGroomed = LF(), RNatural = LF(), RBowl = LF(), RId = LF(), Keep = LF(), Cover = LF(), Stand = LF(),
                ConShare = LF(), RawConifers = LF(), Valley = LF(), BuildingK = LF(),
                BlurA = LF(), BlurB = LF(), BlurC = LF(), BlurD = LF(), BlurE = LF(), BlurF = LF(), Scratch = LF(),
                FTab = LF(), CTab = LF(), ColSamples = LF(),
                Depth = LF(), Wx = LF(), Wz = LF(), Wh = LF(), LMain = LF(), LBack = LF(), Sky = LF(), SkyS = LF(), LitPx = LF(), GPx = LF(), CanopyPx = LF(), SparsePx = LF(),
                Img = new PanoLC { L = new NativeList<float3>(0, Allocator.Persistent) },
                Items = LI<PanoItem>(),
                Line = LF(), Geo = LF(), GeoIdx = LF(), Cuts = LF(),
                OvLines = LF(), OvSpots = LF(), OvHidden = LF(), OvGround = LF(), RoadPts = LF(), RoadAggs = LF(), Places = LF(), OvPlaces = LF(),
            };

        private static PanoAF AF(PanoLF l) => new PanoAF { A = l.L.AsArray() };

        private static PanoAI<T> AI<T>(PanoLI<T> l) where T : unmanaged => new PanoAI<T> { A = l.L.AsArray() };

        /// <summary>The row passes' views of the same lists as they are now (taken after each stage).</summary>
        private static AWork Arrays(ref LWork l) => new AWork
        {
            F = new PanoField<PanoAF> { M = AF(l.F.M), B = AF(l.F.B), WM = AF(l.F.WM), WB = AF(l.F.WB), WS = AF(l.F.WS), MG = l.F.MG, BG = l.F.BG,
                HasM = l.F.HasM, HasB = l.F.HasB, HasW = l.F.HasW, FadeM = l.F.FadeM },
            InTrees = AI(l.InTrees), Trails = AI(l.Trails), Pts = AI(l.Pts), Lifts = AI(l.Lifts), Buildings = AI(l.Buildings),
            Content = AI(l.Content), Stations = AI(l.Stations), Towers = AI(l.Towers), Trees = AI(l.Trees),
            TrailLenM = AF(l.TrailLenM), TrailBox = AF(l.TrailBox), RGroomed = AF(l.RGroomed), RNatural = AF(l.RNatural), RBowl = AF(l.RBowl),
            RId = AF(l.RId), Keep = AF(l.Keep), Cover = AF(l.Cover), Stand = AF(l.Stand), ConShare = AF(l.ConShare),
            RawConifers = AF(l.RawConifers), Valley = AF(l.Valley), BuildingK = AF(l.BuildingK),
            BlurA = AF(l.BlurA), BlurB = AF(l.BlurB), BlurC = AF(l.BlurC), BlurD = AF(l.BlurD), BlurE = AF(l.BlurE), BlurF = AF(l.BlurF),
            Scratch = AF(l.Scratch),
            FTab = AF(l.FTab), CTab = AF(l.CTab), ColSamples = AF(l.ColSamples),
            Depth = AF(l.Depth), Wx = AF(l.Wx), Wz = AF(l.Wz), Wh = AF(l.Wh), LMain = AF(l.LMain), LBack = AF(l.LBack), Sky = AF(l.Sky),
            SkyS = AF(l.SkyS), LitPx = AF(l.LitPx), GPx = AF(l.GPx), CanopyPx = AF(l.CanopyPx), SparsePx = AF(l.SparsePx),
            Img = new PanoAC { A = l.Img.L.AsArray() },
            Items = AI(l.Items),
            Line = AF(l.Line), Geo = AF(l.Geo), GeoIdx = AF(l.GeoIdx), Cuts = AF(l.Cuts),
            OvLines = AF(l.OvLines), OvSpots = AF(l.OvSpots), OvHidden = AF(l.OvHidden), OvGround = AF(l.OvGround), RoadPts = AF(l.RoadPts), RoadAggs = AF(l.RoadAggs),
            Places = AF(l.Places), OvPlaces = AF(l.OvPlaces),
        };

        /// <summary>The longest single free on this thread since the last reset (the export's [cost] line: a large touched block can
        /// take ms to give back to the system).</summary>
        [ThreadStatic] private static double t_FreeMaxMs;

        private static void Free<T>(PanoLI<T> l) where T : unmanaged => Free(l.L);

        private static void Free(PanoLF l) => Free(l.L);

        private static void Free<T>(NativeList<T> l) where T : unmanaged
        {
            if (!l.IsCreated)
                return;
            long t0 = Stopwatch.GetTimestamp();
            l.Dispose();
            t_FreeMaxMs = Math.Max(t_FreeMaxMs, SkiFrameCost.Ms(t0));
        }

        /// <summary>One action on every list of a buffer set (FreeWork frees them, Bytes counts them: one list of fields for both).</summary>
        private interface IListVisitor
        {
            void On<T>(NativeList<T> l) where T : unmanaged;
        }

        private struct FreeVisitor : IListVisitor
        {
            public void On<T>(NativeList<T> l) where T : unmanaged => Free(l);
        }

        private struct BytesVisitor : IListVisitor
        {
            public long Bytes;

            public void On<T>(NativeList<T> l) where T : unmanaged
            {
                if (l.IsCreated)
                    Bytes += (long)l.Capacity * UnsafeUtility.SizeOf<T>();
            }
        }

        private static void Visit<V>(ref LWork l, ref V v) where V : struct, IListVisitor
        {
            v.On(l.F.M.L); v.On(l.F.B.L); v.On(l.F.WM.L); v.On(l.F.WB.L); v.On(l.F.WS.L);
            v.On(l.InTrees.L); v.On(l.Trails.L); v.On(l.Pts.L); v.On(l.Lifts.L); v.On(l.Buildings.L);
            v.On(l.Content.L); v.On(l.Stations.L); v.On(l.Towers.L); v.On(l.Trees.L);
            v.On(l.TrailLenM.L); v.On(l.TrailBox.L); v.On(l.RGroomed.L); v.On(l.RNatural.L); v.On(l.RBowl.L); v.On(l.RId.L); v.On(l.Keep.L);
            v.On(l.Cover.L); v.On(l.Stand.L); v.On(l.ConShare.L); v.On(l.RawConifers.L); v.On(l.Valley.L); v.On(l.BuildingK.L);
            v.On(l.BlurA.L); v.On(l.BlurB.L); v.On(l.BlurC.L); v.On(l.BlurD.L); v.On(l.BlurE.L); v.On(l.BlurF.L); v.On(l.Scratch.L);
            v.On(l.FTab.L); v.On(l.CTab.L); v.On(l.ColSamples.L);
            v.On(l.Depth.L); v.On(l.Wx.L); v.On(l.Wz.L); v.On(l.Wh.L); v.On(l.LMain.L); v.On(l.LBack.L); v.On(l.Sky.L); v.On(l.SkyS.L);
            v.On(l.LitPx.L); v.On(l.GPx.L); v.On(l.CanopyPx.L); v.On(l.SparsePx.L);
            v.On(l.Img.L);
            v.On(l.Items.L);
            v.On(l.Line.L); v.On(l.Geo.L); v.On(l.GeoIdx.L); v.On(l.Cuts.L);
            v.On(l.OvLines.L); v.On(l.OvSpots.L); v.On(l.OvHidden.L); v.On(l.OvGround.L); v.On(l.RoadPts.L); v.On(l.RoadAggs.L);
            v.On(l.Places.L); v.On(l.OvPlaces.L);
        }

        /// <summary>The bytes a buffer set holds (every list's capacity: what the allocator gave it).</summary>
        private static long Bytes(ref LWork l)
        {
            var v = new BytesVisitor();
            Visit(ref l, ref v);
            return v.Bytes;
        }

        /// <summary>Every list of one buffer set (no job may hold it).</summary>
        private static void FreeWork(ref LWork l)
        {
            var v = new FreeVisitor();
            Visit(ref l, ref v);
        }

        /// <summary>The tree prefabs (conifer by SkiGladeSpecies, sizes by GrowthScaleData) and the lodge prefabs, once per load. Main
        /// thread, prefab entities only (no job writes them).</summary>
        private void ReadPrefabs()
        {
            if (m_PrefabsRead)
                return;
            m_PrefabsRead = true;
            if (!m_TreePrefabs.IsCreated)
                m_TreePrefabs = new NativeParallelHashMap<Entity, PanoTreePrefab>(256, Allocator.Persistent);
            if (!m_Lodges.IsCreated)
                m_Lodges = new NativeParallelHashSet<Entity>(64, Allocator.Persistent);
            m_TreePrefabs.Clear();
            m_Lodges.Clear();
            int conifers = 0;
            using (NativeArray<Entity> prefabs = m_TreePrefabQuery.ToEntityArray(Allocator.Temp))
                foreach (Entity e in prefabs)
                {
                    TreeData td = EntityManager.GetComponentData<TreeData>(e);   // main-thread ok: a prefab entity, once per load
                    string name = m_PrefabSystem.TryGetPrefab(e, out PrefabBase prefab) && prefab != null ? prefab.name : "";
                    var tp = new PanoTreePrefab { Conifer = SkiGladeSpecies.GroupOf(name, td.m_WoodAmount) == TreeGroup.Conifer ? 1 : 0 };
                    if (EntityManager.TryGetComponent(e, out GrowthScaleData gs))
                    {
                        tp.Child = gs.m_ChildSize;
                        tp.Teen = gs.m_TeenSize;
                        tp.Adult = gs.m_AdultSize;
                        tp.Elderly = gs.m_ElderlySize;
                        tp.Dead = gs.m_DeadSize;
                    }
                    else if (EntityManager.TryGetComponent(e, out ObjectGeometryData g))
                        tp.Child = tp.Teen = tp.Adult = tp.Elderly = tp.Dead = g.m_Size;
                    m_TreePrefabs[e] = tp;
                    conifers += tp.Conifer;
                }
            // the catalog's sets (lodges, schools, the resort gate: the 7 kinds the name scan found) instead of a name scan over every
            // building prefab on the first build's frame
            SkiPrefabCatalogSystem catalog = World.GetExistingSystemManaged<SkiPrefabCatalogSystem>();
            if (catalog != null)
            {
                foreach (Entity e in catalog.LodgePrefabSet)
                    m_Lodges.Add(e);
                foreach (Entity e in catalog.SchoolPrefabSet)
                    m_Lodges.Add(e);
                foreach (Entity e in catalog.SignPrefabSet)
                    m_Lodges.Add(e);
            }
            ReadPlacePrefabs(catalog);
            ReadTraits(catalog);
            Mod.Log.Info($"{Tag} prefabs: {m_TreePrefabs.Count()} tree kinds ({conifers} conifer), {m_Lodges.Count()} lodge kinds, {m_Traits.Count()} building kinds that may be no houses");
        }

        /// <summary>The bits of PanoramaShapes per building prefab, from the prefab's archetype. The mod's own buildings are always houses (most are
        /// parks to the game).</summary>
        private void ReadTraits(SkiPrefabCatalogSystem catalog)
        {
            if (!m_Traits.IsCreated)
                m_Traits = new NativeParallelHashMap<Entity, int>(256, Allocator.Persistent);
            m_Traits.Clear();
            EntityTypeHandle entities = GetEntityTypeHandle();
            ComponentTypeHandle<BuildingData> data = GetComponentTypeHandle<BuildingData>(true);
            using (NativeArray<ArchetypeChunk> chunks = m_TraitQuery.ToArchetypeChunkArray(Allocator.Temp))
                foreach (ArchetypeChunk chunk in chunks)
                {
                    int traits = (chunk.Has<WindPoweredData>() ? PanoramaShapes.Wind : 0) | (chunk.Has<WaterTowerData>() ? PanoramaShapes.Tower : 0) |
                        (chunk.Has<TelecomFacilityData>() || chunk.Has<DisasterFacilityData>() ? PanoramaShapes.Antenna : 0) |
                        (chunk.Has<PowerPlantData>() || chunk.Has<Game.Prefabs.TransformerData>() || chunk.Has<BatteryData>() || chunk.Has<ExtractorFacilityData>() ||
                         chunk.Has<WaterPumpingStationData>() || chunk.Has<SewageOutletData>() ? PanoramaShapes.Works : 0) |
                        (chunk.Has<PlaceholderBuildingData>() ? PanoramaShapes.Placeholder : 0) | (chunk.Has<ParkData>() || chunk.Has<AttractionData>() ? PanoramaShapes.Grounds : 0);
                    NativeArray<Entity> found = chunk.GetNativeArray(entities);
                    NativeArray<BuildingData> rows = chunk.GetNativeArray(ref data);
                    for (int i = 0; i < found.Length; i++)
                        m_Traits[found[i]] = traits | ((rows[i].m_Flags & BuildingFlags.HasInsideRoom) != 0 ? PanoramaShapes.Room : 0);
                }
            if (catalog == null)
                return;
            foreach (HashSet<Entity> own in new[] { catalog.LodgePrefabSet, catalog.SchoolPrefabSet, catalog.SignPrefabSet, catalog.PatrolPrefabSet, catalog.DepotPrefabSet, catalog.OperationsPrefabSet, catalog.CannonPrefabSet })
                foreach (Entity e in own)
                    m_Traits.Remove(e);
        }

        /// <summary>The road edges a snapshot kept (RoadPts records).</summary>
        private static int RoadCount(ref LWork l)
        {
            int n = 0;
            NativeList<float> r = l.RoadPts.L;
            for (int at = 0; at + PanoramaRoads.Head <= r.Length; at += PanoramaRoads.Head + 3 * (int)r[at])
                n++;
            return n;
        }

        /// <summary>The names of the named roads of a finished snapshot, by name index (null where no kept road uses the name): the
        /// aggregate's rendered label name (NameSystem.GetRenderedLabelName, decompile 1.7.0f1 Game.UI/NameSystem.cs:263: the custom name, else
        /// the localized one). Main thread, a few dozen lookups per build. An unresolved id ("[...]") or a failure gives "" (no label).</summary>
        private string[] RoadNamesOf(ref LWork l)
        {
            NativeList<float> aggs = l.RoadAggs.L, r = l.RoadPts.L;
            int count = aggs.IsCreated ? aggs.Length / 4 : 0;
            var names = new string[count];
            if (count == 0 || m_NameSystem == null)
                return names;
            for (int at = 0; at + PanoramaRoads.Head <= r.Length; at += PanoramaRoads.Head + 3 * (int)r[at])
            {
                int kind = (int)r[at + 2], name = (int)r[at + 3];
                if (!PanoramaRoads.Named(kind, name) || name >= count || names[name] != null)
                    continue;
                var e = new Entity
                {
                    Index = (int)aggs[name * 4] | ((int)aggs[name * 4 + 1] << 16),
                    Version = (int)aggs[name * 4 + 2] | ((int)aggs[name * 4 + 3] << 16),
                };
                string s;
                try
                {
                    s = m_NameSystem.GetRenderedLabelName(e);
                }
                catch (Exception)
                {
                    s = "";
                }
                names[name] = CleanRoadName(s);
            }
            return names;
        }

        /// <summary>A road name fit for the map: trimmed; "" for a missing or unresolved one (a localization id in brackets).</summary>
        internal static string CleanRoadName(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.IndexOf('[') >= 0 || s.IndexOf(']') >= 0)
                return "";
            return s.Trim();
        }

    }
}
