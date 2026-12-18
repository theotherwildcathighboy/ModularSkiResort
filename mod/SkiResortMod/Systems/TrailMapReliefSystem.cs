// TrailMapReliefSystem.cs - the trail map's terrain as one smooth texture.
// The hub asks for the box it shows (Request); two Burst jobs on worker threads build a ReliefPx x ReliefPx RGBA32
// image per pixel with the cells' own rule (TrailMapRules.ReliefPixelOf: the three-light relief, the snow tint by height, the forest tint,
// water); the main thread only schedules (once per box) and uploads (SetPixelData + Apply, once per build). The UI shows the texture as one
// <img> under the trails through TrailMapLiveImage (live://). Never saved: nothing here reads or writes save data.
//   ForestJob   the static search tree (BoundsMask.IsTree, the glade census idiom, SkiGladeToolSystem TreeBoundsIterator) over the box:
//               trees per ~8 m cell, then TrailMapRules.ForestShares (Gaussian blur, cover by density). AddStaticSearchTreeReader.
//   ReliefJob   one texture row per index: five TerrainUtils.SampleHeight reads per pixel (center, and the ground one span east, west,
//               north, south: the span is at least one heightmap texel, so the bilinear facets do not show), the forest share bilinear,
//               WaterUtils.SampleDepth. AddCPUHeightReader + AddSurfaceReader. Rows run south to north (Texture2D's row 0 is the bottom).
// Frame budget: main thread per box change = the schedule (two job structs, no wait) and, when the jobs are done,
// one SetPixelData of 1 MB + Apply (a GPU upload); nothing per frame otherwise (one IsCompleted read while a build is in flight). The
// jobs run off the main frame; a new box while one is in flight waits for it and then builds the newest box (the old result is dropped).
// Fallback (never a blank map): any failure (no texture, no UI image manager, a job or upload exception, the UI's image error through
// trailMapReliefFailed) logs ONE line and Url stays "": the map draws its cells (TrailMapRules.Shade). The layout guard
// (GameLayoutGuardSystem) switches this system off when a struct its jobs hold changed size: Url stays "" and the cells draw.
// Registered at UIUpdate after the hub (Mod.cs); the order is not load-bearing (the hub reads Url / Revision one frame late at most).

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Colossal.Collections;          // NativeQuadTree / INativeQuadTreeIterator (Colossal.Collections.dll)
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;   // GraphicsFormat, TextureCreationFlags (the vanilla user image format)

namespace SkiResortMod.Systems
{
    public sealed partial class TrailMapReliefSystem : GameSystemBase
    {
        private const string Tag = "Hub [trail map relief]";

        private struct NativeGrid : TrailMapRules.IFloatGrid
        {
            public NativeArray<float> A;
            public float Get(int i) => A[i];
            public void Set(int i, float v) => A[i] = v;
        }

        /// <summary>Counts the trees in the box per forest cell (bounds center; the static tree holds no Temp, SearchSystem.cs:344-358).</summary>
        private struct TreeCounter : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 Box;
            public float2 Min;
            public float Size;
            public int Cells;
            public NativeArray<float> Counts;
            public int Trees;

            public bool Intersect(QuadTreeBoundsXZ bounds) =>
                (bounds.m_Mask & BoundsMask.IsTree) != 0 && MathUtils.Intersect(bounds.m_Bounds.xz, Box);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (!Intersect(bounds))
                    return;
                float2 c = MathUtils.Center(bounds.m_Bounds.xz);
                int cell = TrailMapRules.ForestCellOf(c.x, c.y, Min, Size, Cells);
                if (cell < 0)
                    return;
                Counts[cell] += 1f;
                Trees++;
            }
        }

        [BurstCompile]
        private struct ForestJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Tree;   // Game.Objects.SearchSystem.GetStaticSearchTree
            public float2 Min;
            public float Size;
            public int Cells;
            public NativeArray<float> Counts;
            public NativeArray<float> Shares;
            public NativeArray<int> Stats;   // [0] trees counted, [1] cells at least half forest (the legend's Forest row)

            public void Execute()
            {
                int n = Cells * Cells;
                for (int i = 0; i < n; i++)
                    Counts[i] = 0f;
                var it = new TreeCounter { Box = new Bounds2(Min, Min + Size), Min = Min, Size = Size, Cells = Cells, Counts = Counts };
                Tree.Iterate(ref it);
                Stats[0] = it.Trees;
                var counts = new NativeGrid { A = Counts };
                var shares = new NativeGrid { A = Shares };
                Stats[1] = TrailMapRules.ForestShares(ref counts, ref shares, Cells, Size / Cells);
            }
        }

        [BurstCompile]
        private struct ReliefJob : IJobParallelFor
        {
            [ReadOnly] public TerrainHeightData Height;
            [ReadOnly] public WaterSurfaceData<SurfaceWater> Water;
            [ReadOnly] public NativeArray<float> Shares;
            public int Cells;
            public float2 Min;
            public float Size, Span, Lo, Hi;
            public int Px;
            [NativeDisableParallelForRestriction] [WriteOnly] public NativeArray<uint> Pixels;
            [WriteOnly] public NativeArray<byte> RowWater;   // 1 when the row draws water (the legend's Water row); one slot per index

            public void Execute(int row)
            {
                float pm = Size / Px;
                float z = Min.y + (row + 0.5f) * pm;
                var grid = new NativeGrid { A = Shares };
                byte wet = 0;
                for (int x = 0; x < Px; x++)
                {
                    float wx = Min.x + (x + 0.5f) * pm;
                    float hC = TerrainUtils.SampleHeight(ref Height, new float3(wx, 0f, z));
                    float hE = TerrainUtils.SampleHeight(ref Height, new float3(wx + Span, 0f, z));
                    float hW = TerrainUtils.SampleHeight(ref Height, new float3(wx - Span, 0f, z));
                    float hN = TerrainUtils.SampleHeight(ref Height, new float3(wx, 0f, z + Span));
                    float hS = TerrainUtils.SampleHeight(ref Height, new float3(wx, 0f, z - Span));
                    float forest = TrailMapRules.ForestAt(ref grid, Cells, x, row, Px);
                    float water = WaterUtils.SampleDepth(ref Water, new float3(wx, hC, z));
                    Pixels[row * Px + x] = TrailMapRules.ReliefPixelOf(hC, hE, hW, hN, hS, Span, Lo, Hi, forest, water);
                    if (water > TrailMapRules.WaterMinDepthM)
                        wet = 1;
                }
                RowWater[row] = wet;
            }
        }

        private TerrainSystem m_Terrain;
        private WaterSystem m_Water;
        private Game.Objects.SearchSystem m_ObjectSearch;

        private NativeArray<uint> m_Pixels;
        private NativeArray<float> m_Counts, m_Shares;
        private NativeArray<int> m_Stats;
        private NativeArray<byte> m_RowWater;
        private Texture2D m_Texture;
        private TrailMapLiveImage m_Live;

        private JobHandle m_Handle;
        private bool m_InFlight;
        private float4 m_InFlightBox;      // min x, min z, size, cells
        private int m_InFlightFrame;
        private double m_ScheduleMs;

        private bool m_HasWanted;
        private float4 m_Wanted;           // min x, min z, size, 0
        private float2 m_WantedRange;      // lo, hi
        private float4 m_Shown = new float4(float.NaN);   // the box the texture holds

        private bool m_Off;                // a failure this load: the cells draw until the next load
        private bool m_Bound;

        /// <summary>The URL the map's image shows while the relief is on, "" once it is off for this load (the map draws its cells).
        /// The URL stays while a new box builds; ShownMin / ShownSize say which box the texture holds (size 0 before the first build), and the
        /// UI places the image by that box, so a box change shows the old image in its true place until the new one lands (no cells flash).</summary>
        internal string Url => !m_Off && Enabled ? TrailMapLiveImage.Url : "";

        /// <summary>The box the texture holds (southwest corner, side in m); size 0 while nothing is built (the UI draws plain paper).</summary>
        internal float2 ShownMin => float.IsNaN(m_Shown.z) ? float2.zero : m_Shown.xy;
        internal float ShownSize => float.IsNaN(m_Shown.z) ? 0f : m_Shown.z;

        /// <summary>What the texture draws, for the legend (bindings.ts TRAIL_MAP_LAYER): 1 forest, 2 water.</summary>
        internal int Layers { get; private set; }
        public const int LayerForest = 1, LayerWater = 2;

        /// <summary>Bumps when the texture got a new box or the relief turned off: the hub pushes the binding again.</summary>
        internal int Revision { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Water = World.GetOrCreateSystemManaged<WaterSystem>();
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            // Job reflection data and JIT before the first Schedule (the SkiLodgeParkingSystem precedent). Schedules nothing.
            IJobExtensions.EarlyJobInit<ForestJob>();
            IJobParallelForExtensions.EarlyJobInit<ReliefJob>();
            Mod.Log.Info($"{nameof(TrailMapReliefSystem)} created ({TrailMapRules.ReliefPx} px texture on the first map box, {TrailMapLiveImage.Url})");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Finish(upload: false);
            m_HasWanted = false;
            m_Shown = new float4(float.NaN);
            Layers = 0;
            m_Off = false;   // a failure is per load: the next city tries again
            Revision++;
        }

        protected override void OnDestroy()
        {
            Finish(upload: false);
            try
            {
                m_Live?.Unbind(TrailMapLiveImage.Name);
            }
            catch (Exception)
            {
                // the UI system may be gone first at quit
            }
            if (m_Texture != null)
                UnityEngine.Object.Destroy(m_Texture);
            if (m_Pixels.IsCreated) m_Pixels.Dispose();
            if (m_Counts.IsCreated) m_Counts.Dispose();
            if (m_Shares.IsCreated) m_Shares.Dispose();
            if (m_Stats.IsCreated) m_Stats.Dispose();
            if (m_RowWater.IsCreated) m_RowWater.Dispose();
            base.OnDestroy();
        }

        /// <summary>The hub's box (m) and its height range (lo, hi: the shade grid's). A box the texture already holds is not built again
        /// unless <paramref name="force"/> (the map was just opened: trees and water may have changed).</summary>
        internal void Request(float2 min, float size, float lo, float hi, bool force)
        {
            if (m_Off || !(size > 0f) || float.IsNaN(lo) || float.IsNaN(hi))
                return;
            var box = new float4(min, size, 0f);
            bool shown = m_Shown.x == box.x && m_Shown.y == box.y && m_Shown.z == box.z;
            bool building = m_InFlight && m_InFlightBox.x == box.x && m_InFlightBox.y == box.y && m_InFlightBox.z == box.z;
            if (!force && (shown || building))
            {
                m_HasWanted = false;   // this box is shown or on its way; an older wish for another box is moot
                return;
            }
            m_HasWanted = true;
            m_Wanted = box;
            m_WantedRange = new float2(lo, hi);
        }

        /// <summary>The UI could not show the image (trailMapReliefFailed): one line, then the cells for the rest of this load.</summary>
        internal void UiFailed(string source)
        {
            if (m_Off)
                return;
            TurnOff($"the UI could not show {TrailMapLiveImage.Url} ({source}; requests {m_Live?.Requests ?? 0}, answered {m_Live?.Answers ?? 0}" +
                    (string.IsNullOrEmpty(m_Live?.LastError) ? ")" : $", last error {m_Live.LastError})"));
        }

        private void TurnOff(string why)
        {
            m_Off = true;
            m_HasWanted = false;
            Revision++;
            Mod.Log.Warn($"{Tag} off for this load: {why}. The trail map draws its terrain as cells.");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailMapReliefSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Off)
                return;
            try
            {
                if (m_InFlight)
                {
                    if (!m_Handle.IsCompleted)
                        return;
                    Finish(upload: true);
                }
                if (m_HasWanted)
                    Schedule();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>The hub calls this before it writes the map, so a finished build is uploaded and its box reaches the binding in the
        /// same frame (the image and its placement change together). Never schedules; no wait.</summary>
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
            Mod.Log.Error($"!!! {Tag} stack (logged once per load, the map keeps its cells):\n{e}");
        }

        private void Schedule()
        {
            long t0 = Stopwatch.GetTimestamp();
            float4 box = m_Wanted;
            float2 range = m_WantedRange;
            if (!EnsureTexture())
                return;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;   // no heightmap on the CPU yet (a load in progress): the wish stays, the next frame tries again
            m_HasWanted = false;
            WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle waterDeps);
            if (!water.depths.IsCreated)
            {
                TurnOff("the water system has no CPU depths");
                return;
            }
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle treeDeps);
            int px = TrailMapRules.ReliefPx;
            int cells = TrailMapRules.ForestCellsFor(box.z);
            float texelM = hd.scale.x > 0f ? 1f / hd.scale.x : 3.5f;   // TerrainSystem.GetHeightData: scale = resolution / 14,336 m
            JobHandle forest = new ForestJob
            {
                Tree = tree,
                Min = box.xy,
                Size = box.z,
                Cells = cells,
                Counts = m_Counts,
                Shares = m_Shares,
                Stats = m_Stats,
            }.Schedule(treeDeps);
            m_ObjectSearch.AddStaticSearchTreeReader(forest);
            JobHandle relief = new ReliefJob
            {
                Height = hd,
                Water = water,
                Shares = m_Shares,
                Cells = cells,
                Min = box.xy,
                Size = box.z,
                Span = math.max(box.z / px, texelM),
                Lo = range.x,
                Hi = range.y,
                Px = px,
                Pixels = m_Pixels,
                RowWater = m_RowWater,
            }.Schedule(px, 8, JobHandle.CombineDependencies(forest, waterDeps));
            m_Terrain.AddCPUHeightReader(relief);
            m_Water.AddSurfaceReader(relief);
            m_Handle = relief;
            m_InFlight = true;
            m_InFlightBox = new float4(box.xy, box.z, cells);
            m_InFlightFrame = UnityEngine.Time.frameCount;
            m_ScheduleMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>Completes the build in flight (no wait when IsCompleted) and, with <paramref name="upload"/>, puts it in the texture
        /// unless a newer box is already wanted (then the result is stale and dropped).</summary>
        private void Finish(bool upload)
        {
            if (!m_InFlight)
                return;
            m_Handle.Complete();
            m_InFlight = false;
            if (!upload || (m_HasWanted && !(m_Wanted.x == m_InFlightBox.x && m_Wanted.y == m_InFlightBox.y && m_Wanted.z == m_InFlightBox.z)))
                return;
            long t0 = Stopwatch.GetTimestamp();
            m_Texture.SetPixelData(m_Pixels, 0);
            m_Texture.Apply(false, false);
            double uploadMs = SkiFrameCost.Ms(t0);
            m_Shown = new float4(m_InFlightBox.xyz, 0f);
            bool wet = false;
            for (int i = 0; i < m_RowWater.Length && !wet; i++)
                wet = m_RowWater[i] != 0;
            Layers = (m_Stats[1] > 0 ? LayerForest : 0) | (wet ? LayerWater : 0);
            Revision++;
            int cells = (int)m_InFlightBox.w;
            Mod.Log.Info(FormattableString.Invariant(
                $"{Tag} built: {TrailMapRules.ReliefPx} px over a {m_InFlightBox.z:F0} m box, {m_Stats[0]} trees in {cells} x {cells} cells ({m_Stats[1]} forest), ") + FormattableString.Invariant(
                $"{UnityEngine.Time.frameCount - m_InFlightFrame} frame(s) on worker threads; main thread: schedule {m_ScheduleMs:F2} ms, upload {uploadMs:F2} ms"));
        }

        /// <summary>The texture, the buffers and the live:// handler, made on the first request. False after a failure (logged once).</summary>
        private bool EnsureTexture()
        {
            if (m_Texture != null && m_Bound)
                return true;
            try
            {
                int px = TrailMapRules.ReliefPx, n = TrailMapRules.ForestCells * TrailMapRules.ForestCells;
                if (!m_Pixels.IsCreated) m_Pixels = new NativeArray<uint>(px * px, Allocator.Persistent);
                if (!m_Counts.IsCreated) m_Counts = new NativeArray<float>(n, Allocator.Persistent);
                if (!m_Shares.IsCreated) m_Shares = new NativeArray<float>(n, Allocator.Persistent);
                if (!m_Stats.IsCreated) m_Stats = new NativeArray<int>(2, Allocator.Persistent);
                if (!m_RowWater.IsCreated) m_RowWater = new NativeArray<byte>(px, Allocator.Persistent);
                // UNorm, not sRGB. The bytes are display colors, as in every vanilla user image (GameUIResourceHandler.cs:239, decompile
                // 1.7.0f1: the avatar texture is GraphicsFormat.R8G8B8A8_UNorm; ScreenCaptureHelper.cs:84 the same for render targets).
                // TextureFormat.RGBA32 with linear: false made an sRGB texture: Gameface sampled it decoded to linear and showed it as is,
                // so the game drew every tone darker (the shadow hue 62/78/104 measured 11/18/31 = its sRGB decode).
                if (m_Texture == null)
                    m_Texture = new Texture2D(px, px, GraphicsFormat.R8G8B8A8_UNorm, TextureCreationFlags.None)
                    {
                        name = TrailMapLiveImage.Name,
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
        private void BindLive()
        {
            m_Live = TrailMapLiveImage.Shared;
            m_Live.Bind(TrailMapLiveImage.Name, m_Texture);
        }

    }
}
