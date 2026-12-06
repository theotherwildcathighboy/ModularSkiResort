// PanoramaSystem.cs - the painted panorama trail map in game (1.1 panorama P1; docs research 1.1 PANORAMA-MAP-RESEARCH section 3.3,
// PANORAMA-P1-REPORT). The hub's trail map has a Plan / Panorama toggle (Plan is the default); in Panorama the map shows one painted
// 1024 x 1024 view of the selected area as a second live:// texture (TrailMapLiveImage.PanoramaUrl) with the text on top in Gameface.
// The painting is PanoramaPasses (scene preparation, raster, cover, frame, march, light, shade, screen passes, strokes, baked lines),
// the same code the test host tests/PanoramaBatch runs (PB-P1: byte-equal there). This system only feeds it and moves its result:
//   main thread, once per build: the hub's trails and lifts (Request) into the input lists, the grids sized, the jobs scheduled (no wait);
//     when the chain is done: one SetPixelData of 4 MB + Apply (a GPU upload) and the overlay copied for the binding. Nothing per frame
//     otherwise (one IsCompleted read while a build runs).
//   worker threads: Heights (Burst, rows: TerrainUtils.SampleHeight into the main grid, box + 900 m, and the 32 m backdrop over the map;
//     T352c: plus WaterUtils.SampleDepth / SampleVelocity on the water readbacks: the grids hold the water surface, the water grids its code),
//     Snapshot (Burst, one job: the static search tree over the main grid; trees by Tree / PrefabRef / Transform and the tree prefab's
//     GrowthScaleData, buildings by Building / Transform / ObjectGeometryData; the only job that holds component lookups, on Dependency),
//     then the pass jobs in order (single jobs for the scene steps, parallel rows / columns for the per-pixel ones), Pack (rows to RGBA).
// Rebuilds: on a request with force (the map opened, the view switched to Panorama), on a box change, and on a changed input (trails,
// lifts) debounced by DebounceFrames; never per frame. Buffers (~50-90 MB at 1024 px) live while the panorama is shown and go on Release.
// Cost: one "[cost]" line per build with the wall time per stage (managed stamp jobs between the stages).
// Fallback (never a blank map): any failure (no texture, no image manager, a job or upload exception, the UI's image error through
// trailMapPanoFailed, an empty scene) logs ONE line and the panorama turns off for this load: the hub shows Plan. The layout guard
// (GameLayoutGuardSystem) switches this system off when a struct its jobs hold changed size: the same fallback.
// Never saved: nothing here reads or writes save data (check-never-saved). Registered at UIUpdate after the hub (Mod.cs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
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
using UnityEngine.Experimental.Rendering;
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

    /// <summary>r9 export memory: a NativeList sized to the exact length, and given back. NativeList.Resize rounds the capacity up to a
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

        /// <summary>The texture's side (px): the map box is square.</summary>
        public const int Px = 1024;
        /// <summary>The main height grid: the hub's box plus MarginM each side, cells of at least MainCellM, at most MainMaxCells per side.</summary>
        public const float MarginM = 900f, MainCellM = 4f;
        public const int MainMaxCells = 1100;
        /// <summary>The backdrop grid: BackCellM over the whole playable map (WorldHalfM each side of the center).</summary>
        public const float BackCellM = 32f, WorldHalfM = 7168f;
        /// <summary>Frames a changed input (trails, lifts) waits before a rebuild while the panorama is shown.</summary>
        public const int DebounceFrames = 60;

        /// <summary>bindings.ts TRAIL_MAP_PANO_STATE: no panorama asked for, being painted (none shown yet), shown, off for this load.</summary>
        public const int StateOff = 0, StateBuilding = 1, StateShown = 2, StateFailed = 3;

        // ---- jobs ----------------------------------------------------------------------------------------------------------------------

        [BurstCompile]
        private struct HeightsJob : IJobParallelFor
        {
            [ReadOnly] public TerrainHeightData Height;
            public PanoGrid Main, Back;
            [NativeDisableParallelForRestriction] public NativeArray<float> M, B;
            // T352c: the water depths (WaterSystem.GetSurfaceData) and the flow (GetVelocitiesSurfaceData; HasFlow 0 = no readback: all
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
                        WM[r * g.Cols + c] = code;
                    }
                    else
                    {
                        B[r * g.Cols + c] = h;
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

        /// <summary>Collects the static objects in the box (the static tree holds no Temp, SearchSystem.cs:344-358).</summary>
        private struct BoxCollector : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 Box;
            public NativeList<Entity> Out;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, Box);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (MathUtils.Intersect(bounds.m_Bounds.xz, Box))
                    Out.Add(entity);
            }
        }

        [BurstCompile]
        private struct SnapshotJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Search;
            [ReadOnly] public ComponentLookup<Game.Objects.Tree> Trees;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<Game.Buildings.Building> Buildings;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> Geometry;
            [ReadOnly] public NativeParallelHashMap<Entity, PanoTreePrefab> TreePrefabs;
            [ReadOnly] public NativeParallelHashSet<Entity> Lodges;
            // T344 (P3a): the major roads (the net search tree holds no Temp either, Game.Net.SearchSystem queries)
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> NetSearch;
            [ReadOnly] public ComponentLookup<Game.Net.Curve> Curves;
            [ReadOnly] public ComponentLookup<Game.Net.Road> Roads;
            [ReadOnly] public ComponentLookup<RoadData> RoadPrefabs;
            [ReadOnly] public ComponentLookup<NetGeometryData> NetGeometry;
            // T352d: the road names (the edge's aggregate, named on the main thread) and the lifts (the anchors of the road selection)
            [ReadOnly] public ComponentLookup<Game.Net.Aggregated> Aggregated;
            [ReadOnly] public NativeArray<PanoLift> Lifts;
            public NativeList<float> OutRoadAggs;
            public PanoGrid Main;
            public NativeList<PanoTree> OutTrees;
            public NativeList<PanoBuilding> OutBuildings;
            public NativeList<float> OutRoads;

            public void Execute()
            {
                OutTrees.Clear();
                OutBuildings.Clear();
                var found = new NativeList<Entity>(1024, Allocator.Temp);
                var it = new BoxCollector { Box = new Bounds2(new float2(Main.MinX, Main.MinZ), new float2(Main.MaxX, Main.MaxZ)), Out = found };
                Search.Iterate(ref it);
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
                    float3 c = p + math.rotate(tf.m_Rotation, new float3(MathUtils.Center(g.m_Bounds).x, 0f, MathUtils.Center(g.m_Bounds).z));
                    float ang = math.degrees(2f * math.atan2(tf.m_Rotation.value.y, tf.m_Rotation.value.w));
                    OutBuildings.Add(new PanoBuilding { X = c.x, Z = c.z, W = w, D = d, H = h, AngleDeg = ang, Lodge = Lodges.Contains(pr.m_Prefab) ? 1 : 0 });
                }
                found.Clear();
                // T352d: every road edge of the box is a candidate (a small one only within PanoramaRoads.AccessReachM of the base anchor);
                // PanoramaRoads.SelectRoads keeps the major roads and highways, the small roads near the resort and the access road, and joins
                // the edges of one named road into one record (the host runs the same function on its scene)
                OutRoads.Clear();
                OutRoadAggs.Clear();
                var anchors = new PanoLF { L = new NativeList<float>(64, Allocator.Temp) };
                var lifts = new PanoAI<PanoLift> { A = Lifts };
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
                    int kind = PanoramaRoads.KindOf((rd.m_Flags & RoadFlags.UseHighwayRules) != 0, rd.m_SpeedLimit);   // T356: the speed bands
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
            /// <summary>r10: the export's managed-run flags (XMarkManaged; not created in the shown panorama's chain), and the warm Run
            /// (1: mark and return, nothing read).</summary>
            public NativeArray<int> Managed;
            public int Warm;

            public void Execute()
            {
                XMarkManaged(Managed, XJobPrepare);
                if (Warm != 0)
                    return;
                PanoramaState st = S[0];
                PanoramaPlan.StepOf(ref W, ref st, PanoramaPlan.StepPrepare);   // SmoothTrails (T344), Prepare
                S[0] = st;
            }
        }

        [BurstCompile]
        private struct RasterJob : IJobParallelFor
        {
            public AWork W;
            [ReadOnly] public NativeArray<PanoramaState> S;

            public void Execute(int r)
            {
                PanoramaState st = S[0];
                W.RasterRow(ref st, r);
            }
        }

        [BurstCompile]
        private struct SuppressJob : IJobParallelForDefer
        {
            public AWork W;
            [ReadOnly] public NativeArray<PanoramaState> S;

            public void Execute(int i)
            {
                PanoramaState st = S[0];
                W.SuppressTree(ref st, i);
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
            /// <summary>r10: as PrepareJob's.</summary>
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

        /// <summary>The per-index passes: march columns (0), light rows main then backdrop (1), shade rows (2), swath edge rows (3),
        /// forest mass rows (4), foreground rows (5), paper rows packed into the texture (6).</summary>
        [BurstCompile]
        private struct RowsJob : IJobParallelFor
        {
            public AWork W;
            [ReadOnly] public NativeArray<PanoramaState> S;
            public int Pass;
            /// <summary>T346: 1 packs rows top down (the export's PNG canvas), 0 bottom up (Texture2D row 0 is the bottom).</summary>
            public int TopDown;
            [NativeDisableParallelForRestriction] public NativeArray<uint> Pixels;

            public void Execute(int i)
            {
                PanoramaState st = S[0];
                PanoramaPlan.RowOf(ref W, st, Pass, i);
                if (Pass == PanoramaPlan.PassPaper)
                    Pack(ref W, st, Pixels, TopDown, i);
            }

            /// <summary>Paper row i into the RGBA pixels (TopDown 0: Texture2D row 0 is the bottom).</summary>
            public static void Pack(ref AWork w, in PanoramaState st, NativeArray<uint> pixels, int topDown, int i)
            {
                if (st.Ok == 0 || i >= st.V.Height)
                    return;
                int wd = st.V.Width, dst = (topDown != 0 ? i : st.V.Height - 1 - i) * wd;
                for (int x = 0; x < wd; x++)
                    pixels[dst + x] = TrailMapRules.PackRgba(w.Img.Get(i * wd + x));
            }
        }

        /// <summary>A wall-clock stamp between two stages (managed on purpose: Stopwatch; the [cost] line's stage times).</summary>
        private struct StampJob : IJob
        {
            public NativeArray<long> T;
            public int K;

            public void Execute() => T[K] = Stopwatch.GetTimestamp();
        }

        private static readonly string[] s_Stages = { "heights", "snapshot", "prepare", "frame", "march", "light", "shade", "strokes", "lines", "paper" };

        // ---- state ---------------------------------------------------------------------------------------------------------------------

        private TerrainSystem m_Terrain;
        private WaterSystem m_Water;   // T352c: the water depths and flow (the heights pass)
        private Game.Objects.SearchSystem m_ObjectSearch;
        private Game.Net.SearchSystem m_NetSearch;
        private PrefabSystem m_PrefabSystem;
        private Game.UI.NameSystem m_NameSystem;   // T352d: road names
        private EntityQuery m_TreePrefabQuery;

        private LWork m_L;
        private bool m_Allocated;
        private NativeArray<PanoramaState> m_State;
        private NativeArray<uint> m_Pixels;
        private NativeArray<long> m_Stamps;
        private NativeParallelHashMap<Entity, PanoTreePrefab> m_TreePrefabs;
        private NativeParallelHashSet<Entity> m_Lodges;
        private bool m_PrefabsRead;
        private Texture2D m_Texture;
        private bool m_Bound;

        /// <summary>One request's input: the hub's trails and lifts (world plan points), names for the labels, the box.</summary>
        private sealed class Input
        {
            public readonly List<PanoTrail> Trails = new List<PanoTrail>();
            public readonly List<PanoLift> Lifts = new List<PanoLift>();
            public readonly List<float2> Pts = new List<float2>();
            public readonly List<string> TrailNames = new List<string>(), LiftNames = new List<string>();
            public readonly List<Entity> TrailEntities = new List<Entity>(), LiftEntities = new List<Entity>();
            public float2 BoxMin;
            public float BoxSize;
            public long Hash;
            /// <summary>r9 slot3-map: the hub's summit and base (x, z, meters, w = 1 when there is one), set by SetAreaPoints.</summary>
            public bool AreaGiven;
            public float4 AreaSummit, AreaBase, AreaLow, AreaPeakA, AreaPeakB;
            /// <summary>T353b: the world places (PanoramaPlaces.PlaceStride records: our buildings, the lot groups, the vanilla places and
            /// stops of the places scan) and the area's parking totals (the poster key).</summary>
            public readonly List<float> Places = new List<float>();
            public int LotSpaces, StreetSpaces;
            /// <summary>T352f step 3: the hub's "Back side" view (the back set of the last main build only; Commit's back).</summary>
            public bool Back;
            /// <summary>T352f fix round (H1): the hub's area (BackSideKeeper.Key) and Refresh: a main build for a Back request whose set was
            /// found on other geometry (it keeps the new set; with a back side it stays off screen and the Back build follows).</summary>
            public long Area;
            public bool Refresh;

            public void Clear()
            {
                Places.Clear();
                Back = false;
                Refresh = false;
                Area = 0;
                LotSpaces = StreetSpaces = 0;
                Trails.Clear();
                Lifts.Clear();
                Pts.Clear();
                TrailNames.Clear();
                LiftNames.Clear();
                TrailEntities.Clear();
                LiftEntities.Clear();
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
                Back = o.Back;
                Area = o.Area;
                Refresh = o.Refresh;
            }
        }

        private readonly Input m_Next = new Input(), m_Wanted = new Input(), m_Flight = new Input(), m_Shown = new Input();
        private bool m_HasWanted, m_WantedNow, m_InFlight, m_HasShown, m_ReleaseWanted;
        private int m_WantedFrame, m_InFlightFrame;
        private JobHandle m_Handle;
        private double m_ScheduleMs;
        private bool m_Off;

        /// <summary>The overlay of the shown build (PanoramaPasses.Overlay records, map units) for the hub's binding.</summary>
        internal float[] ShownLines { get; private set; } = new float[0];
        internal float[] ShownSpots { get; private set; } = new float[0];
        /// <summary>T353b: the shown build's overlay places (PanoramaPlaces.OvStride records, map units).</summary>
        internal float[] ShownPlaces { get; private set; } = new float[0];
        /// <summary>Contract 79 (P3a): the shown build's view azimuth (degrees; the hub's compass).</summary>
        internal float ShownAzDeg { get; private set; }

        internal string TrailName(int i) => i >= 0 && i < m_Shown.TrailNames.Count ? m_Shown.TrailNames[i] : "";
        internal int TrailBand(int i) => i >= 0 && i < m_Shown.Trails.Count ? m_Shown.Trails[i].Band : 0;
        internal Entity TrailEntity(int i) => i >= 0 && i < m_Shown.TrailEntities.Count ? m_Shown.TrailEntities[i] : Entity.Null;
        internal string LiftName(int i) => i >= 0 && i < m_Shown.LiftNames.Count ? m_Shown.LiftNames[i] : "";
        internal Entity LiftEntity(int i) => i >= 0 && i < m_Shown.LiftEntities.Count ? m_Shown.LiftEntities[i] : Entity.Null;
        /// <summary>T352d: the name of a LineRoad overlay line (its index: PanoramaRoads.LineIndex), "" when none.</summary>
        internal string RoadName(int lineIndex)
        {
            int k = PanoramaRoads.LineName(lineIndex);
            return k >= 0 && k < m_ShownRoadNames.Length ? m_ShownRoadNames[k] ?? "" : "";
        }

        private string[] m_ShownRoadNames = new string[0];

        /// <summary>The URL while a build is shown, "" otherwise (the hub's binding: the UI shows Plan without it).</summary>
        internal string Url => m_HasShown && !m_Off && Enabled ? TrailMapLiveImage.PanoramaUrl : "";

        /// <summary>bindings.ts TRAIL_MAP_PANO_STATE.</summary>
        internal int State => m_Off || !Enabled ? StateFailed : m_HasShown ? StateShown : m_InFlight || m_HasWanted ? StateBuilding : StateOff;

        /// <summary>Bumps when a build was shown or the panorama turned off: the hub pushes the binding again.</summary>
        internal int Revision { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Water = World.GetOrCreateSystemManaged<WaterSystem>();
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_NameSystem = World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
            m_TreePrefabQuery = GetEntityQuery(ComponentType.ReadOnly<TreeData>(), ComponentType.ReadOnly<PrefabData>());
            // Job reflection data and JIT before the first Schedule (the SkiLodgeParkingSystem precedent). Schedules nothing.
            IJobParallelForExtensions.EarlyJobInit<HeightsJob>();
            IJobExtensions.EarlyJobInit<SnapshotJob>();
            IJobExtensions.EarlyJobInit<PrepareJob>();
            IJobParallelForExtensions.EarlyJobInit<RasterJob>();
            IJobParallelForDeferExtensions.EarlyJobInit<SuppressJob>();
            IJobExtensions.EarlyJobInit<StepJob>();
            IJobParallelForExtensions.EarlyJobInit<RowsJob>();
            IJobExtensions.EarlyJobInit<StampJob>();
            IJobExtensions.EarlyJobInit<LetterJob>();            // T346: the picture export's lettering and scanlines
            IJobParallelForExtensions.EarlyJobInit<FilterJob>();
            IJobExtensions.EarlyJobInit<XRowsJob>();             // r9: the export threads' row passes (Run) and their probe
            IJobExtensions.EarlyJobInit<XProbeJob>();
            CreatePlaces();   // T353b: the places scan's query and job init
            Mod.Log.Info($"{nameof(PanoramaSystem)} created ({Px} px panorama on request, {TrailMapLiveImage.PanoramaUrl})");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Finish(upload: false);
            CancelExport();   // T346: an export of the last city stops with it
            ExportStatus = ExportIdle;
            ExportFile = "";
            ExportRevision++;
            m_HasWanted = false;
            m_HasShown = false;
            m_Shown.Clear();
            m_Azimuths.Clear();   // T352f: a scanned view belongs to its city's terrain
            m_Keep.Clear();       // T352f fix round (H1): the back set belongs to its area and its load
            m_LastAz.Clear();
            m_Off = false;   // a failure is per load: the next city tries again
            m_PrefabsRead = false;   // prefab sets can change between loads (asset packs)
            ResetPlaces();           // T353b: the places scan of the last city
            if (mode.IsGame())
                StartWarm();   // P3a: the schedule path compiled on a worker thread, once per process
            Dispose();
            Revision++;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode.IsGame())
                ResolveRestroomPrefabs();   // T353b: the restroom line at every load, map opened or not
        }

        protected override void OnDestroy()
        {
            Finish(upload: false);
            EndExport();   // r9: an export thread still running is stopped and waited for (up to 2 s) at the game's end
            try
            {
                TrailMapLiveImage.Shared.Unbind(TrailMapLiveImage.PanoramaName);
            }
            catch (Exception)
            {
                // the UI system may be gone first at quit
            }
            if (m_Texture != null)
                UnityEngine.Object.Destroy(m_Texture);
            Dispose();
            if (m_TreePrefabs.IsCreated) m_TreePrefabs.Dispose();
            if (m_Lodges.IsCreated) m_Lodges.Dispose();
            DisposePlaces();
            base.OnDestroy();
        }

        // ---- the hub's side ------------------------------------------------------------------------------------------------------------

        /// <summary>Starts a request: the hub adds the area's trails and lifts, then calls Commit.</summary>
        internal void BeginInput() => m_Next.Clear();

        /// <summary>One trail: its world plan points (a spine, or an outline when <paramref name="loop"/>), TrailRules.Trail* kind,
        /// rating band, mean width (m), name and entity for the labels. T352c: <paramref name="ink"/> the line's ink in the grading scheme in use
        /// (PanoramaPasses.TrailInkOf, from the same class as the label mark: the hub's TrailMarkAndInk).</summary>
        internal void AddTrail(float2[] pts, bool loop, int trailKind, int band, float widthM, string name, Entity entity, int ink)
        {
            if (pts == null || pts.Length < 2)
                return;
            int kind = trailKind == TrailRules.TrailNatural ? PanoramaRules.SwathNatural : trailKind == TrailRules.TrailCatTrack ? PanoramaRules.SwathCatTrack
                : trailKind == TrailRules.TrailBowl ? PanoramaRules.SwathBowl : PanoramaRules.SwathGroomed;   // a 1.0.x run area: groomed (Scene.cs)
            m_Next.Trails.Add(new PanoTrail { First = m_Next.Pts.Count, Count = pts.Length, Kind = kind, Band = band, Loop = loop ? 1 : 0, WidthM = loop ? 0f : widthM, Ink = ink });
            m_Next.Pts.AddRange(pts);
            m_Next.TrailNames.Add(name ?? "");
            m_Next.TrailEntities.Add(entity);
        }

        /// <summary>One lift: base and top station (world plan points); towers are synthesized every ~115 m (PanoramaPasses.Prepare).</summary>
        internal void AddLift(float2 basePt, float2 topPt, string name, Entity entity)
        {
            m_Next.Lifts.Add(new PanoLift { Base = basePt, Top = topPt, TowerCount = -1 });
            m_Next.LiftNames.Add(name ?? "");
            m_Next.LiftEntities.Add(entity);
        }

        /// <summary>T353b: one world place (PanoramaPlaces: kind, plan point, fact bits, car spaces, height in meters; 0 = a ground point).
        /// At most PanoramaPlaces.MaxPlaces per request.</summary>
        internal void AddPlace(int kind, float2 p, int facts, int spaces, float heightM)
        {
            var l = new PlaceFloats { L = m_Next.Places };
            PanoramaPlaces.AddPlace(ref l, 0, kind, p, facts, spaces, heightM);
        }

        /// <summary>T353b: the area's lot and garage spaces and its street spaces (the poster key's parking line).</summary>
        internal void SetParkingTotals(int lotSpaces, int streetSpaces)
        {
            m_Next.LotSpaces = lotSpaces;
            m_Next.StreetSpaces = streetSpaces;
        }

        /// <summary>r9 slot3-map: the area's summit and base as the hub defines them (its Mountain values): where each is measured (world xz,
        /// NaN = none) and its value in meters. The Summit and Base markers of the painting sit there and carry these values, and so does the
        /// poster. The points come from the trails (already in the input hash), the values are not hashed: a label's text is drawn by the hub.</summary>
        internal void SetAreaPoints(float2 summitAt, float summitM, float2 baseAt, float baseM)
            => SetAreaPoints(summitAt, summitM, baseAt, baseM, new float2(float.NaN), float.NaN, null);

        /// <summary>T353a: also the lowest trail point (NaN = none: the hub gives it only when it lies 100 ft or more below the base) and the
        /// secondary peaks (x, z, meters; the first two are kept).</summary>
        internal void SetAreaPoints(float2 summitAt, float summitM, float2 baseAt, float baseM, float2 lowAt, float lowM, IReadOnlyList<float3> peaks)
        {
            m_Next.AreaGiven = true;
            m_Next.AreaSummit = math.all(math.isfinite(summitAt)) && math.isfinite(summitM) ? new float4(summitAt, summitM, 1f) : float4.zero;
            m_Next.AreaBase = math.all(math.isfinite(baseAt)) && math.isfinite(baseM) ? new float4(baseAt, baseM, 1f) : float4.zero;
            m_Next.AreaLow = math.all(math.isfinite(lowAt)) && math.isfinite(lowM) ? new float4(lowAt, lowM, 1f) : float4.zero;
            m_Next.AreaPeakA = peaks != null && peaks.Count > 0 ? new float4(peaks[0].xy, peaks[0].z, 1f) : float4.zero;
            m_Next.AreaPeakB = peaks != null && peaks.Count > 1 ? new float4(peaks[1].xy, peaks[1].z, 1f) : float4.zero;
        }

        /// <summary>Ends a request for the hub's box. A new input (or <paramref name="force"/>: the map opened, the view switched)
        /// builds; a box change builds at once, another input change after DebounceFrames.
        /// T352f fix round (H1): the hub always gives the area's whole input and its area key; with <paramref name="back"/> the Back build
        /// paints the subset of the area's kept set when that set was found on this geometry, else a main build refreshes the set first (the
        /// Back build follows when the area still has a back side; without one the main build goes on screen and the hub shows Panorama).</summary>
        internal void Commit(float2 boxMin, float boxSize, bool force, bool back, long area)
        {
            if (m_Off || !(boxSize > 0f))
                return;
            m_ReleaseWanted = false;
            m_Next.BoxMin = boxMin;
            m_Next.BoxSize = boxSize;
            m_Next.Area = area;
            m_Next.Refresh = false;
            if (back)
            {
                if (!m_Keep.Fresh(area, GeoKey(m_Next)))
                {
                    m_Next.Refresh = true;   // the set was found on other geometry (or none yet): the main hidden set first
                    back = false;
                }
                else if (!m_Keep.HasBackSide(area))
                    back = false;            // no back side any more: the main view (the hub turns its view to Panorama)
                else
                {
                    SubsetOf(m_Next, m_Keep.Hidden, m_Scratch, m_ScratchMap);
                    m_Next.CopyFrom(m_Scratch);
                }
            }
            m_Next.Back = back;   // T352f step 3
            m_Next.Hash = HashOf(m_Next) ^ (back ? 0x5BD1E9955BD1E995L : 0L) ^ (m_Next.Refresh ? 0x2127599BF4325C37L : 0L);
            Input current = m_HasWanted ? m_Wanted : m_InFlight ? m_Flight : m_HasShown ? m_Shown : null;
            if (!force && current != null && current.Hash == m_Next.Hash)
                return;
            bool boxMoved = current == null || !current.BoxMin.Equals(boxMin) || current.BoxSize != boxSize;
            if (!m_HasWanted)
                m_WantedFrame = UnityEngine.Time.frameCount;
            m_Wanted.CopyFrom(m_Next);
            m_HasWanted = true;
            m_WantedNow |= force || boxMoved || !m_HasShown;
        }

        /// <summary>The panorama is not on screen (Plan, the map closed): nothing pending, the buffers go once no build runs. The texture
        /// stays for the load.</summary>
        internal void Release()
        {
            m_Keep.Clear();   // T352f fix round (H1): a freed panorama keeps no back set (the chip waits for the next Panorama build)
            if (!m_HasWanted && !m_InFlight && !m_HasShown && !m_Allocated)
                return;
            m_HasWanted = false;
            m_ReleaseWanted = true;
            if (m_HasShown)
            {
                m_HasShown = false;
                Revision++;
            }
        }

        /// <summary>The UI could not show the image (trailMapPanoFailed): one line, then Plan for the rest of this load.</summary>
        internal void UiFailed(string source)
        {
            if (m_Off)
                return;
            TrailMapLiveImage live = TrailMapLiveImage.Shared;
            TurnOff($"the UI could not show {TrailMapLiveImage.PanoramaUrl} ({source}; requests {live.Requests}, answered {live.Answers}" +
                    (string.IsNullOrEmpty(live.LastError) ? ")" : $", last error {live.LastError})"));
        }

        private void TurnOff(string why)
        {
            m_Off = true;
            m_Keep.Clear();
            m_HasWanted = false;
            m_HasShown = false;
            m_ReleaseWanted = true;
            Revision++;
            Mod.Log.Warn($"{Tag} off for this load: {why}. The trail map shows Plan.");
        }

        /// <summary>The input hash (PanoramaPlaces.InputHash, PanoramaBatch PB-places tests it). T353b: also the area points and the places,
        /// so a lodge, a lot or an area point change alone rebuilds the overlay (the T353a gap).</summary>
        private static long HashOf(Input i) => PanoramaPlaces.InputHash(i.BoxMin, i.BoxSize, i.Trails, i.Pts, i.Lifts, i.TrailNames, i.LiftNames,
            i.AreaSummit, i.AreaBase, i.AreaLow, i.AreaPeakA, i.AreaPeakB, i.Places, i.LotSpaces, i.StreetSpaces);

        // ---- the frame -----------------------------------------------------------------------------------------------------------------

        protected override void OnUpdate()
        {
            ExportStep();   // T346: its own buffers and jobs, one step a frame (the shown panorama's state does not stop it)
            PlacesStep();   // T353b: the places scan (the Plan needs it too, so a panorama failure does not stop it)
            if (m_Off)
            {
                if (!m_InFlight && m_Allocated)
                    Dispose();
                return;
            }
            try
            {
                if (m_InFlight)
                {
                    if (!m_Handle.IsCompleted)
                        return;
                    Finish(upload: true);
                }
                if (m_HasWanted && (m_WantedNow || UnityEngine.Time.frameCount - m_WantedFrame >= DebounceFrames))
                    Schedule();
                else if (m_ReleaseWanted && !m_HasWanted && m_Allocated)
                {
                    Dispose();
                    m_ReleaseWanted = false;
                }
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>The hub calls this before it writes the map, so a finished build reaches the binding in the same frame.</summary>
        internal void Poll()
        {
            if (m_Off || !m_InFlight || !m_Handle.IsCompleted)
                return;
            try
            {
                Finish(upload: true);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Fail(Exception e)
        {
            Finish(upload: false);
            TurnOff($"build EXCEPTION {e.GetType().Name}: {e.Message}");
            Mod.Log.Error($"!!! {Tag} stack (logged once per load, the map shows Plan):\n{e}");
        }

        private void Schedule()
        {
            if (!PrepStep())
                return;   // P3a: the texture, the prefabs and the buffers each on a frame of their own first (PanoramaSystem.Warm)
            long t0 = Stopwatch.GetTimestamp();
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;   // no heightmap on the CPU yet (a load in progress): the wish stays, the next frame tries again
            m_HasWanted = false;
            m_WantedNow = false;
            m_Flight.CopyFrom(m_Wanted);
            m_Handle = ScheduleChain(ref m_L, m_State, m_Pixels, m_Stamps, m_Flight, hd, Px, Px, 0);
            m_InFlight = true;
            m_InFlightFrame = UnityEngine.Time.frameCount;
            m_ScheduleMs = Ms(Stopwatch.GetTimestamp() - t0);
            if (!m_HasShown)
                Revision++;   // "being painted" reaches the UI
        }

        /// <summary>The painting's job chain over one buffer set (the shown panorama's, or T346's export set at the picture's size): the
        /// input lists filled, the grids sized, every job scheduled (no wait). <paramref name="topDown"/>: the pack's row order.</summary>
        private JobHandle ScheduleChain(ref LWork l, NativeArray<PanoramaState> state, NativeArray<uint> pixels, NativeArray<long> stamps, Input inp,
            TerrainHeightData hd, int w, int ht, int topDown) =>
            ScheduleTail(ref l, state, pixels, stamps, w, ht, topDown, ScheduleFront(ref l, state, stamps, inp, hd, w, ht));

        /// <summary>The chain's first part: the input lists, the grids, Heights and Snapshot (the only jobs on the terrain, the search
        /// trees and the component lookups). r9: the picture export runs the rest on its own threads (PanoramaSystem.Export).</summary>
        private JobHandle ScheduleFront(ref LWork l, NativeArray<PanoramaState> state, NativeArray<long> stamps, Input inp, TerrainHeightData hd, int w, int ht)
        {
            // the input lists (no job holds them now)
            l.Trails.L.Clear();
            l.Pts.L.Clear();
            l.Lifts.L.Clear();
            foreach (PanoTrail t in inp.Trails)
                l.Trails.L.Add(t);
            foreach (float2 p in inp.Pts)
                l.Pts.L.Add(p);
            foreach (PanoLift lift in inp.Lifts)
                l.Lifts.L.Add(lift);
            l.Places.L.Clear();   // T353b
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
            // T352c: the water (the Plan view's read, TrailMapReliefSystem): depths and flow from the CPU readbacks, their writers' deps
            // into Heights, Heights registered as their reader. No readback (a load in progress): no water this build, never a stall.
            WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle waterDeps);
            WaterSurfaceData<SurfaceWater> flow = m_Water.GetVelocitiesSurfaceData(out JobHandle flowDeps);
            bool hasWater = water.isCreated, hasFlow = hasWater && flow.isCreated;
            float seaLevel = m_Water.SeaLevel;
            l.F.WM.Resize(hasWater ? main.Cols * main.Rows : 0);
            l.F.WB.Resize(hasWater ? back.Cols * back.Rows : 0);
            l.F.WS.Resize((main.Rows + back.Rows) * PanoField<PanoLF>.WaterStatStride);
            l.F.HasW = hasWater ? 1 : 0;
            state[0] = new PanoramaState { AzDeg = AzimuthFor(inp, out int azAuto, out float prevAz, out int hasPrev), AzAuto = azAuto, PrevAz = prevAz, HasPrev = hasPrev,
                Width = w, Height = ht, AreaGiven = inp.AreaGiven ? 1 : 0, AreaSummit = inp.AreaSummit, AreaBase = inp.AreaBase,
                AreaLow = inp.AreaLow, AreaPeakA = inp.AreaPeakA, AreaPeakB = inp.AreaPeakB };
            AWork a = Arrays(ref l, true);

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
            h = new StampJob { T = stamps, K = 1 }.Schedule(heights);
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
                TreePrefabs = m_TreePrefabs,
                Lodges = m_Lodges,
                NetSearch = netSearch,
                Curves = GetComponentLookup<Game.Net.Curve>(true),
                Roads = GetComponentLookup<Game.Net.Road>(true),
                RoadPrefabs = GetComponentLookup<RoadData>(true),
                NetGeometry = GetComponentLookup<NetGeometryData>(true),
                Aggregated = GetComponentLookup<Game.Net.Aggregated>(true),
                Lifts = l.Lifts.L.AsArray(),
                OutRoadAggs = l.RoadAggs.L,
                Main = main,
                OutTrees = l.InTrees.L,
                OutBuildings = l.Buildings.L,
                OutRoads = l.RoadPts.L,
            }.Schedule(JobHandle.CombineDependencies(h, JobHandle.CombineDependencies(searchDeps, netDeps), Dependency));
            m_ObjectSearch.AddStaticSearchTreeReader(snap);
            m_NetSearch.AddNetSearchTreeReader(snap);
            Dependency = snap;   // the only job with component lookups: the systems writing those types wait for it alone
            return new StampJob { T = stamps, K = 2 }.Schedule(snap);
        }

        /// <summary>The chain's rest after <paramref name="h"/> (ScheduleFront): the stages of PanoramaPlan in its order, as jobs.</summary>
        private static JobHandle ScheduleTail(ref LWork l, NativeArray<PanoramaState> state, NativeArray<uint> pixels, NativeArray<long> stamps, int w, int ht,
            int topDown, JobHandle h)
        {
            AWork a = Arrays(ref l, true);
            h = new PrepareJob { W = l, S = state }.Schedule(h);
            h = new RasterJob { W = a, S = state }.Schedule(PanoramaPasses.RasterMaxRows, 4, h);
            h = new SuppressJob { W = a, S = state }.Schedule(l.InTrees.L, 64, h);
            h = new StampJob { T = stamps, K = 3 }.Schedule(h);
            h = new StepJob { W = l, S = state, Step = 0 }.Schedule(h);
            h = new StampJob { T = stamps, K = 4 }.Schedule(h);
            h = Rows(a, state, pixels, 0, w, topDown, h);
            h = new StampJob { T = stamps, K = 5 }.Schedule(h);
            h = Rows(a, state, pixels, 1, PanoramaPasses.LightMainMaxRows + PanoramaPasses.LightBackMaxRows, topDown, h);
            h = new StampJob { T = stamps, K = 6 }.Schedule(h);
            h = new StepJob { W = l, S = state, Step = 1 }.Schedule(h);
            h = Rows(a, state, pixels, 2, ht, topDown, h);
            h = new StepJob { W = l, S = state, Step = 2 }.Schedule(h);
            h = Rows(a, state, pixels, 3, ht, topDown, h);
            h = Rows(a, state, pixels, 4, ht, topDown, h);
            h = new StampJob { T = stamps, K = 7 }.Schedule(h);
            h = new StepJob { W = l, S = state, Step = 3 }.Schedule(h);
            h = new StampJob { T = stamps, K = 8 }.Schedule(h);
            h = Rows(a, state, pixels, 5, ht, topDown, h);
            h = new StepJob { W = l, S = state, Step = 4 }.Schedule(h);
            h = new StampJob { T = stamps, K = 9 }.Schedule(h);
            h = Rows(a, state, pixels, 6, ht, topDown, h);
            h = new StampJob { T = stamps, K = 10 }.Schedule(h);
            return h;
        }

        private static JobHandle Rows(AWork a, NativeArray<PanoramaState> state, NativeArray<uint> pixels, int pass, int count, int topDown, JobHandle deps) =>
            new RowsJob { W = a, S = state, Pass = pass, Pixels = pixels, TopDown = topDown }.Schedule(count, 16, deps);

        /// <summary>T352f step 1: the view's azimuth. The frame step scans it (PanoramaWork.ScanAzimuth, the host's PR-4 table) once per new
        /// scene: a scene whose geometry (box, trails, lifts; not the names, the area points or the places) was scanned before reuses that
        /// azimuth (AzAuto 0). Replaces the 1.1 P1 rule (the lifts' summed direction snapped to 15 degrees), whose lifts on two sides of a
        /// ridge cancel out (the back bowl case). Fix round (M6): a new scan gets the area's last view of the same kind (main or Back) as
        /// PrevAz, which it keeps while that view scores within AzKeepShare of the best (a trail edit cannot turn the view).</summary>
        private float AzimuthFor(Input inp, out int auto, out float prevAz, out int hasPrev)
        {
            hasPrev = m_LastAz.TryGetValue(LastAzKey(inp), out prevAz) ? 1 : 0;
            if (m_Azimuths.TryGetValue(GeoKey(inp), out float az))
            {
                auto = 0;
                return az;
            }
            auto = 1;
            return 0f;
        }

        /// <summary>Keeps a scanned azimuth (the last few scenes: the main view and the back side view switch without a new scan) and the
        /// area's last view of its kind (the scan's hysteresis).</summary>
        private void KeepAzimuth(Input inp, float az)
        {
            if (m_Azimuths.Count >= 8)
                m_Azimuths.Clear();
            m_Azimuths[GeoKey(inp)] = az;
            if (m_LastAz.Count >= 16)
                m_LastAz.Clear();
            m_LastAz[LastAzKey(inp)] = az;
        }

        private static long LastAzKey(Input inp) => inp.Area * 2 + (inp.Back ? 1 : 0);

        private readonly Dictionary<long, float> m_LastAz = new Dictionary<long, float>();

        /// <summary>T352f step 2, fix round (H1): the back set of the area's last main build (BackSideKeeper): whether the area has a back
        /// side (the hub's panoBack, the "Back side" chip), the drawn view (Back only for a Back build of this area), and the set's members.</summary>
        internal bool HasBackSide(long area) => !m_Off && Enabled && m_Keep.HasBackSide(area);
        internal bool NoBackSide(long area) => m_Keep.NoBackSide(area);
        internal int DrawnView(long area) => m_Keep.DrawnView(area);
        internal bool AreaIs(long area) => m_Keep.AreaIs(area);
        internal static long KeyOf(Entity e) => BackSideKeeper.Key(e.Index, e.Version);
        internal float HiddenShare { get; private set; }
        private readonly BackSideKeeper m_Keep = new BackSideKeeper();
        private readonly Input m_Scratch = new Input();
        private readonly List<int> m_ScratchMap = new List<int>();
        private readonly List<long> m_TrailKeys = new List<long>(), m_LiftKeys = new List<long>();

        private void KeepBackSet(Input inp, in PanoramaState st)
        {
            HiddenShare = st.HiddenShare;
            float[] h = m_L.OvHidden.L.AsArray().ToArray();
            m_TrailKeys.Clear();
            m_LiftKeys.Clear();
            foreach (Entity e in inp.TrailEntities)
                m_TrailKeys.Add(KeyOf(e));
            foreach (Entity e in inp.LiftEntities)
                m_LiftKeys.Add(KeyOf(e));
            m_Keep.MainBuilt(inp.Area, GeoKey(inp), st.Back != 0, h, m_TrailKeys, m_LiftKeys);
        }

        /// <summary>T352f step 3: the back set's input (the export's inset): the trails and lifts of <paramref name="src"/> that the hidden set
        /// <paramref name="h"/> flags, their points renumbered, everything else (box, places, area points) as in src. <paramref name="trailMap"/>
        /// gets each kept trail's index in src.</summary>
        private static void SubsetOf(Input src, float[] h, Input dst, List<int> trailMap)
        {
            dst.CopyFrom(src);
            dst.Trails.Clear();
            dst.Pts.Clear();
            dst.TrailNames.Clear();
            dst.TrailEntities.Clear();
            dst.Lifts.Clear();
            dst.LiftNames.Clear();
            dst.LiftEntities.Clear();
            dst.Back = false;
            trailMap.Clear();
            for (int t = 0; t < src.Trails.Count; t++)
            {
                if (!PanoramaPasses.BackTrail(h, t))
                    continue;
                PanoTrail tr = src.Trails[t];
                int first = dst.Pts.Count;
                for (int i = 0; i < tr.Count; i++)
                    dst.Pts.Add(src.Pts[tr.First + i]);
                tr.First = first;
                dst.Trails.Add(tr);
                dst.TrailNames.Add(t < src.TrailNames.Count ? src.TrailNames[t] : "");
                dst.TrailEntities.Add(t < src.TrailEntities.Count ? src.TrailEntities[t] : Entity.Null);
                trailMap.Add(t);
            }
            for (int l = 0; l < src.Lifts.Count; l++)
            {
                if (!PanoramaPasses.BackLift(h, l))
                    continue;
                dst.Lifts.Add(src.Lifts[l]);
                dst.LiftNames.Add(l < src.LiftNames.Count ? src.LiftNames[l] : "");
                dst.LiftEntities.Add(l < src.LiftEntities.Count ? src.LiftEntities[l] : Entity.Null);
            }
            dst.Hash = src.Hash ^ 0x2545F4914F6CDD1DL ^ dst.Trails.Count * 31L ^ dst.Lifts.Count;
        }

        private readonly Dictionary<long, float> m_Azimuths = new Dictionary<long, float>();
        private static readonly List<string> s_NoNames = new List<string>();
        private static readonly List<float> s_NoPlaces = new List<float>();

        private static long GeoKey(Input i) => PanoramaPlaces.InputHash(i.BoxMin, i.BoxSize, i.Trails, i.Pts, i.Lifts, s_NoNames, s_NoNames,
            float4.zero, float4.zero, float4.zero, float4.zero, float4.zero, s_NoPlaces, 0, 0);

        /// <summary>Completes the build in flight (no wait when IsCompleted) and, with <paramref name="upload"/>, puts it in the texture
        /// unless a newer box is already wanted at once (then it is stale and dropped).</summary>
        private void Finish(bool upload)
        {
            if (!m_InFlight)
                return;
            m_Handle.Complete();
            m_InFlight = false;
            if (!upload || m_ReleaseWanted || (m_HasWanted && m_WantedNow))
                return;
            PanoramaState st = m_State[0];
            if (st.Ok == 0)
            {
                TurnOff($"the scene has no content to paint ({m_L.Trails.L.Length} trails, {m_L.Lifts.L.Length} lifts)");
                return;
            }
            KeepAzimuth(m_Flight, st.AzDeg);   // T352f step 1
            if (!m_Flight.Back)
            {
                KeepBackSet(m_Flight, st);   // T352f step 2
                if (m_Flight.Refresh && m_Keep.HasBackSide(m_Flight.Area) && m_HasWanted)
                    return;   // a newer request follows (it uses the fresh set or refreshes it again)
                if (m_Flight.Refresh && m_Keep.HasBackSide(m_Flight.Area))
                {
                    // fix round (H1): a Back request on new geometry: the main hidden set is fresh now, the Back build follows at once and
                    // this main picture stays off screen (the shown one stays until the Back build lands)
                    SubsetOf(m_Flight, m_Keep.Hidden, m_Wanted, m_ScratchMap);
                    m_Wanted.Back = true;
                    m_Wanted.Hash = HashOf(m_Wanted) ^ 0x5BD1E9955BD1E995L;
                    m_HasWanted = true;
                    m_WantedNow = true;
                    m_WantedFrame = UnityEngine.Time.frameCount;
                    Mod.Log.Info(FormattableString.Invariant($"{Tag} back set refreshed for a Back side request: {m_Keep.SetCount} trails and lifts, view {st.AzDeg:F0} deg"));
                    return;
                }
                m_Keep.MainShown(m_Flight.Area);
            }
            else
                m_Keep.BackBuilt(m_Flight.Area);
            long t0 = Stopwatch.GetTimestamp();
            m_Texture.SetPixelData(m_Pixels, 0);
            m_Texture.Apply(false, false);
            double uploadMs = Ms(Stopwatch.GetTimestamp() - t0);
            ShownLines = m_L.OvLines.L.AsArray().ToArray();
            ShownSpots = m_L.OvSpots.L.AsArray().ToArray();
            ShownPlaces = m_L.OvPlaces.L.AsArray().ToArray();   // T353b
            m_ShownRoadNames = RoadNamesOf(ref m_L);   // T352d
            ShownAzDeg = st.AzDeg;
            m_Shown.CopyFrom(m_Flight);
            m_HasShown = true;
            Revision++;
            var stages = new System.Text.StringBuilder();
            for (int k = 1; k <= s_Stages.Length; k++)
                stages.Append(k > 1 ? ", " : "").Append(s_Stages[k - 1]).Append(' ').Append(Ms(m_Stamps[k] - m_Stamps[k - 1]).ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            Mod.Log.Info(FormattableString.Invariant(
                $"{Tag} [cost] built {Px} px at az {st.AzDeg:F0}: {m_L.InTrees.L.Length} trees read ({st.TreesSuppressed} cut, {st.FillersAdded} fillers, {st.TreesDrawn} drawn), ") +
                FormattableString.Invariant($"{m_L.Buildings.L.Length} buildings, {RoadCount()} road edges, {m_L.Trails.L.Length} trails, {m_L.Lifts.L.Length} lifts; ") +
                FormattableString.Invariant($"worker ms: {stages}; wall {Ms(m_Stamps[s_Stages.Length] - m_Stamps[0]):F0} ms over {UnityEngine.Time.frameCount - m_InFlightFrame} frame(s); ") +
                FormattableString.Invariant($"main thread: schedule {m_ScheduleMs:F2} ms, upload {uploadMs:F2} ms") + WaterText(ref m_L) + PrepText());
            LogWarm();
        }

        /// <summary>T352c: the main grid's water for the [cost] line (HeightsJob's row stats): wet cells, open ones, sea ones, the flow speed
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

        private void Allocate()
        {
            if (m_Allocated)
                return;
            m_L = NewWork();
            m_State = new NativeArray<PanoramaState>(1, Allocator.Persistent);
            m_Pixels = new NativeArray<uint>(Px * Px, Allocator.Persistent);
            m_Stamps = new NativeArray<long>(s_Stages.Length + 1, Allocator.Persistent);
            m_Allocated = true;
        }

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
                OvLines = LF(), OvSpots = LF(), OvHidden = LF(), RoadPts = LF(), RoadAggs = LF(), Places = LF(), OvPlaces = LF(),
            };

        private static PanoAF AF(PanoLF l, bool d) => new PanoAF { A = d ? l.L.AsDeferredJobArray() : l.L.AsArray() };

        private static PanoAI<T> AI<T>(PanoLI<T> l, bool d) where T : unmanaged => new PanoAI<T> { A = d ? l.L.AsDeferredJobArray() : l.L.AsArray() };

        /// <summary>The parallel jobs' views of the same lists. <paramref name="d"/>: deferred (the lengths read when each scheduled job
        /// runs); false: the lists as they are now (r9: the export's threads take a view after each stage; Run does not patch deferred arrays).</summary>
        private static AWork Arrays(ref LWork l, bool d) => new AWork
        {
            F = new PanoField<PanoAF> { M = AF(l.F.M, d), B = AF(l.F.B, d), WM = AF(l.F.WM, d), WB = AF(l.F.WB, d), WS = AF(l.F.WS, d), MG = l.F.MG, BG = l.F.BG,
                HasM = l.F.HasM, HasB = l.F.HasB, HasW = l.F.HasW, FadeM = l.F.FadeM },
            InTrees = AI(l.InTrees, d), Trails = AI(l.Trails, d), Pts = AI(l.Pts, d), Lifts = AI(l.Lifts, d), Buildings = AI(l.Buildings, d),
            Content = AI(l.Content, d), Stations = AI(l.Stations, d), Towers = AI(l.Towers, d), Trees = AI(l.Trees, d),
            TrailLenM = AF(l.TrailLenM, d), TrailBox = AF(l.TrailBox, d), RGroomed = AF(l.RGroomed, d), RNatural = AF(l.RNatural, d), RBowl = AF(l.RBowl, d),
            RId = AF(l.RId, d), Keep = AF(l.Keep, d), Cover = AF(l.Cover, d), Stand = AF(l.Stand, d), ConShare = AF(l.ConShare, d),
            RawConifers = AF(l.RawConifers, d), Valley = AF(l.Valley, d), BuildingK = AF(l.BuildingK, d),
            BlurA = AF(l.BlurA, d), BlurB = AF(l.BlurB, d), BlurC = AF(l.BlurC, d), BlurD = AF(l.BlurD, d), BlurE = AF(l.BlurE, d), BlurF = AF(l.BlurF, d),
            Scratch = AF(l.Scratch, d),
            FTab = AF(l.FTab, d), CTab = AF(l.CTab, d), ColSamples = AF(l.ColSamples, d),
            Depth = AF(l.Depth, d), Wx = AF(l.Wx, d), Wz = AF(l.Wz, d), Wh = AF(l.Wh, d), LMain = AF(l.LMain, d), LBack = AF(l.LBack, d), Sky = AF(l.Sky, d),
            SkyS = AF(l.SkyS, d), LitPx = AF(l.LitPx, d), GPx = AF(l.GPx, d), CanopyPx = AF(l.CanopyPx, d), SparsePx = AF(l.SparsePx, d),
            Img = new PanoAC { A = d ? l.Img.L.AsDeferredJobArray() : l.Img.L.AsArray() },
            Items = AI(l.Items, d),
            Line = AF(l.Line, d), Geo = AF(l.Geo, d), GeoIdx = AF(l.GeoIdx, d), Cuts = AF(l.Cuts, d),
            OvLines = AF(l.OvLines, d), OvSpots = AF(l.OvSpots, d), OvHidden = AF(l.OvHidden, d), RoadPts = AF(l.RoadPts, d), RoadAggs = AF(l.RoadAggs, d),
            Places = AF(l.Places, d), OvPlaces = AF(l.OvPlaces, d),
        };

        /// <summary>r9: the longest single free on this thread since the last reset (the export's [cost] line: a large touched block can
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
            t_FreeMaxMs = Math.Max(t_FreeMaxMs, Ms(Stopwatch.GetTimestamp() - t0));
        }

        /// <summary>r9: one action on every list of a buffer set (FreeWork frees them, Bytes counts them: one list of fields for both).</summary>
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
            v.On(l.OvLines.L); v.On(l.OvSpots.L); v.On(l.OvHidden.L); v.On(l.RoadPts.L); v.On(l.RoadAggs.L);
            v.On(l.Places.L); v.On(l.OvPlaces.L);
        }

        /// <summary>r9: the bytes a buffer set holds (every list's capacity: what the allocator gave it).</summary>
        private static long Bytes(ref LWork l)
        {
            var v = new BytesVisitor();
            Visit(ref l, ref v);
            return v.Bytes;
        }

        /// <summary>Every buffer (no build may run: Finish first).</summary>
        private void Dispose()
        {
            if (!m_Allocated)
                return;
            FreeWork(ref m_L);
            if (m_State.IsCreated) m_State.Dispose();
            if (m_Pixels.IsCreated) m_Pixels.Dispose();
            if (m_Stamps.IsCreated) m_Stamps.Dispose();
            m_L = default;
            m_Allocated = false;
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
            // P3a: the catalog's sets (lodges, schools, the resort gate: the 7 kinds the name scan found) instead of a name scan over every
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
            ReadPlacePrefabs(catalog);   // T353b
            Mod.Log.Info($"{Tag} prefabs: {m_TreePrefabs.Count()} tree kinds ({conifers} conifer), {m_Lodges.Count()} lodge kinds");
        }

        /// <summary>The texture and the live:// name, made on the first request. False after a failure (logged once).</summary>
        private bool EnsureTexture()
        {
            if (m_Texture != null && m_Bound)
                return true;
            try
            {
                // UNorm, as the relief (T337): the bytes are display colors (GameUIResourceHandler.cs:239, decompile 1.7.0f1).
                if (m_Texture == null)
                    m_Texture = new Texture2D(Px, Px, GraphicsFormat.R8G8B8A8_UNorm, TextureCreationFlags.None)
                    {
                        name = TrailMapLiveImage.PanoramaName,
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp,
                    };
                BindLive();
                m_Bound = true;
                return true;
            }
            catch (Exception e)
            {
                TurnOff($"no live image ({e.GetType().Name}: {e.Message})");
                return false;
            }
        }

        /// <summary>NoInlining: a missing Colossal.UI member after a game patch throws here, inside EnsureTexture's try (PIPELINE section 7).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void BindLive() => TrailMapLiveImage.Shared.Bind(TrailMapLiveImage.PanoramaName, m_Texture);

        /// <summary>The road edges the last snapshot kept (RoadPts records).</summary>
        private int RoadCount()
        {
            int n = 0;
            NativeList<float> r = m_L.RoadPts.L;
            for (int at = 0; at + PanoramaRoads.Head <= r.Length; at += PanoramaRoads.Head + 3 * (int)r[at])
                n++;
            return n;
        }

        /// <summary>T352d: the names of the named roads of a finished snapshot, by name index (null where no kept road uses the name): the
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

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }
}
