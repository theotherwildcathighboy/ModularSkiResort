// The avalanche paths of the whole map (option "Avalanches across the whole map", off by default): where a slide can start, how far it can
// run, and what stands in its path. No slide and no damage here. The rules are pure (AvalancheZoneRules); this system runs them and draws.
//   Scan    after a load, once a game day and every ViewRefreshS while the view is open: the heights and the water copied in strips, one a
//           frame (the terrain system waits for its readers every frame), then the paths, then the buildings, roads and tracks in them (the
//           game's search trees). One short job a frame, so none holds up a frame; no wait. The old result stays until the new one is ready.
//   View    the game's own Disaster Control info view: the paths in the colors of AvalancheZoneColors.
// Option off: nothing allocated, no job, nothing drawn. Never saved. Phase Rendering, before OverlayRenderSystem. EngineNotes/SkiAvalancheMapSystem.md

using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiAvalancheMapSystem : GameSystemBase
    {
        /// <summary>The vanilla info view that shows the paths (its prefab name; the UI's own switch names it too).</summary>
        public const string ViewName = "DisasterControl";
        public const int StripRows = 64;           // of AvalancheZoneRules.Cells: a full copy takes 16 frames
        public const int WalksPerJob = 128, ZonesPerJob = 256;   // a few ms of a worker thread each
        public const float ViewRefreshS = 15f;     // the view follows terrain and road edits this often

        private enum Step : byte { Idle, Copy, Mark, Find, Expose }

        internal static SkiAvalancheMapSystem Current { get; private set; }

        private TerrainSystem m_Terrain;
        private WaterSystem m_Water;
        private SimulationSystem m_Simulation;
        private Game.Objects.SearchSystem m_ObjectSearch;
        private Game.Net.SearchSystem m_NetSearch;
        private ToolSystem m_ToolSystem;
        private OverlayRenderSystem m_Overlay;
        private CameraUpdateSystem m_Camera;
        private RenderingSystem m_Rendering;
        private EntityQuery m_OutlineQuery;
        private ExposeJob m_Lookups;

        // the scan in flight
        private Step m_Step;
        private JobHandle m_Handle;
        private int m_At;                          // the next row (Copy, Mark) or path (Expose)
        private NativeArray<float> m_Heights;
        private NativeArray<byte> m_Flags;
        private NativeArray<int> m_Order;
        private NativeList<AvalancheZone> m_NewZones;
        private NativeList<float3> m_NewPoints;
        private NativeArray<ZoneCounts> m_NewCounts;
        private NativeArray<int> m_NewExposed;     // buildings, roads, tracks: the paths that have one
        private double m_MainMs;
        private long m_ScanAt;
        private int m_Jobs;

        // the shown result
        private NativeList<AvalancheZone> m_Zones;
        private NativeList<float3> m_Points;
        private JobHandle m_DrawJob;
        private ZoneCounts m_Counts;
        private int3 m_Exposed;
        private int m_ExposedZones, m_Scans, m_Day;
        private int m_LastJobs;
        private double m_LastMainMs, m_LastTotalMs;
        private float m_NextViewScan;
        private bool m_Has, m_Due, m_Shown, m_WasView;

        private InfoviewPrefab m_LastView;
        private bool m_LastIsOurs;
        private bool m_Game, m_Disabled;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            Current = this;
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Water = World.GetOrCreateSystemManaged<WaterSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_OutlineQuery = GetEntityQuery(ComponentType.ReadOnly<AreaOutlineSettingsData>());
            m_Lookups.Create(this);
            Mod.Log.Info($"{nameof(SkiAvalancheMapSystem)} created");
        }

        protected override void OnDestroy()
        {
            Drop();
            if (Current == this)
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Game = false;
            Drop();   // the old city's paths
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Drop();
            m_Game = mode == GameMode.Game;
            m_Disabled = false;
            m_Scans = 0;
            m_LastView = null;
            m_LastIsOurs = false;
            if (m_Game && SkiResortSettings.AvalanchesWholeMapOn)
                SkiLog.Armed("AvalancheMap", "Avalanche map: ARMED, looks for the avalanche paths of the whole map");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            if (m_Disabled || !m_Game)
                return;
            if (!SkiResortSettings.AvalanchesWholeMapOn)
            {
                if (m_Has || m_Step != Step.Idle)
                {
                    Drop();
                    Mod.Log.Info("Avalanche map: off (option), the paths and their memory are gone");
                }
                return;
            }
            long perfT0 = SkiPerfMeter.Begin();
            try
            {
                bool view = !m_Rendering.hideOverlay && ViewOpen();
                StepScan(view);
                m_Shown = view && m_Has && m_Zones.Length > 0;
                if (m_Shown)
                    Draw();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Drop();
                m_Error.Fail(nameof(SkiAvalancheMapSystem), " — no avalanche paths on the map until the next game load", e);
            }
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiAvalancheMapSystem), perfT0);
        }

        /// <summary>The game shows its Disaster Control info view.</summary>
        private bool ViewOpen()
        {
            InfoviewPrefab view = m_ToolSystem.activeInfoview;
            if (!ReferenceEquals(view, m_LastView))
            {
                m_LastView = view;
                m_LastIsOurs = view != null && view.name == ViewName;
            }
            return m_LastIsOurs;
        }

        /// <summary>A scan at the next frame (the test bridge).</summary>
        internal void RequestScan() => m_Due = true;

        private void StepScan(bool view)
        {
            int day = (int)(m_Simulation.frameIndex / (uint)(24.0 * SkiDayRules.FramesPerHour));
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (m_Step == Step.Idle)
            {
                bool look = view && (!m_WasView || now >= m_NextViewScan);
                m_WasView = view;
                if (m_Has && !m_Due && !look && day == m_Day)
                    return;
                Begin(day);
            }
            if (!m_Handle.IsCompleted)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_Handle.Complete();
            if (Next())
            {
                m_MainMs += SkiFrameCost.Ms(t0);
                return;
            }
            Take(t0);
            m_NextViewScan = now + ViewRefreshS;
        }

        /// <summary>Schedules the scan's next job. False when there is none left.</summary>
        private bool Next()
        {
            if (m_Step == Step.Copy && m_At == AvalancheZoneRules.Cells)
            {
                m_Order = new NativeArray<int>(AvalancheZoneRules.Cells * AvalancheZoneRules.Cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                m_NewCounts = new NativeArray<ZoneCounts>(1, Allocator.Persistent);
                m_At = 0;
                m_Step = Step.Mark;
            }
            if (m_Step == Step.Mark && m_At == AvalancheZoneRules.Cells)
            {
                m_NewZones = new NativeList<AvalancheZone>(1024, Allocator.Persistent);
                m_NewPoints = new NativeList<float3>(8192, Allocator.Persistent);
                m_Step = Step.Find;
            }
            if (m_Step == Step.Find && m_NewCounts[0].Done)
            {
                FreeGrid();
                m_NewExposed = new NativeArray<int>(4, Allocator.Persistent);
                m_At = 0;
                m_Step = Step.Expose;
            }
            if (m_Step == Step.Expose && m_At == m_NewZones.Length)
                return false;
            switch (m_Step)
            {
                case Step.Copy:
                    CopyStrip();
                    return true;   // counts its own jobs: a frame without heights has none
                case Step.Mark:
                    m_Handle = new MarkJob { Heights = m_Heights, Flags = m_Flags, Order = m_Order, Counts = m_NewCounts, FromZ = m_At, ToZ = m_At += 2 * StripRows }.Schedule();
                    break;
                case Step.Find:
                    m_Handle = new FindJob
                    {
                        Heights = m_Heights, Flags = m_Flags, Order = m_Order, Zones = m_NewZones, Points = m_NewPoints, Counts = m_NewCounts, Walks = WalksPerJob,
                    }.Schedule();
                    break;
                case Step.Expose:
                    Expose();
                    break;
            }
            m_Jobs++;
            return true;
        }

        private void Begin(int day)
        {
            const int cells = AvalancheZoneRules.Cells * AvalancheZoneRules.Cells;
            m_Heights = new NativeArray<float>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            m_Flags = new NativeArray<byte>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            m_Step = Step.Copy;
            m_Handle = default;
            m_At = m_Jobs = 0;
            m_Day = day;
            m_Due = false;
            m_MainMs = 0.0;
            m_ScanAt = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        private void CopyStrip()
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle waterDeps);
            if (!heights.isCreated || !water.depths.IsCreated)
                return;   // not read back yet: the next frame tries again
            if (heights.resolution.x != AvalancheZoneRules.Cells * AvalancheZoneRules.TexelsPerCell || heights.resolution.z != heights.resolution.x)
                throw new InvalidOperationException($"the terrain has {heights.resolution.x} x {heights.resolution.z} heights, not {AvalancheZoneRules.Cells * AvalancheZoneRules.TexelsPerCell}");
            m_Handle = new CopyJob
            {
                Terrain = heights, Water = water, FromZ = m_At, ToZ = m_At + StripRows, Heights = m_Heights, Flags = m_Flags,
            }.Schedule(waterDeps);
            m_Terrain.AddCPUHeightReader(m_Handle);
            m_Water.AddSurfaceReader(m_Handle);
            m_At += StripRows;
            m_Jobs++;
        }

        private void Expose()
        {
            ExposeJob job = m_Lookups;
            job.Update(this);
            job.Zones = m_NewZones.AsArray();
            job.From = m_At;
            job.To = m_At = math.min(m_NewZones.Length, m_At + ZonesPerJob);
            job.Points = m_NewPoints.AsArray();
            job.Exposed = m_NewExposed;
            job.Objects = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle objects);
            job.Nets = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle nets);
            m_Handle = job.Schedule(JobHandle.CombineDependencies(Dependency, objects, nets));
            m_ObjectSearch.AddStaticSearchTreeReader(m_Handle);
            m_NetSearch.AddNetSearchTreeReader(m_Handle);
            Dependency = m_Handle;
        }

        private void FreeGrid()
        {
            if (m_Heights.IsCreated) m_Heights.Dispose();
            if (m_Flags.IsCreated) m_Flags.Dispose();
            if (m_Order.IsCreated) m_Order.Dispose();
            m_Heights = default;
            m_Flags = default;
            m_Order = default;
        }

        /// <summary>The finished scan becomes the shown one.</summary>
        private void Take(long t0)
        {
            m_LastJobs = m_Jobs;
            m_LastTotalMs = SkiFrameCost.Ms(m_ScanAt);
            m_DrawJob.Complete();   // last frame's: the renderer waited for it
            if (m_Zones.IsCreated) m_Zones.Dispose();
            if (m_Points.IsCreated) m_Points.Dispose();
            m_Zones = m_NewZones;
            m_Points = m_NewPoints;
            m_NewZones = default;
            m_NewPoints = default;
            ZoneCounts was = m_Counts;
            int3 before = m_Exposed;
            m_Counts = m_NewCounts[0];
            m_Exposed = new int3(m_NewExposed[0], m_NewExposed[1], m_NewExposed[2]);
            m_ExposedZones = m_NewExposed[3];
            m_NewCounts.Dispose();
            m_NewExposed.Dispose();
            m_Step = Step.Idle;
            m_Scans++;
            m_LastMainMs = m_MainMs + SkiFrameCost.Ms(t0);
            bool first = !m_Has;
            m_Has = true;
            if (first || !was.Equals(m_Counts) || !before.Equals(m_Exposed))
                Mod.Log.Info(FormattableString.Invariant(
                    $"Avalanche map: {m_Counts.Zones} paths ({m_Counts.Size2} / {m_Counts.Size3} / {m_Counts.Size4} / {m_Counts.Size5} of size 2 / 3 / 4 / 5){(m_Counts.Full ? ", the list is FULL" : "")}, ") + FormattableString.Invariant(
                    $"{m_ExposedZones} with something in them ({m_Exposed.x} a building, {m_Exposed.y} a road, {m_Exposed.z} a track); {m_Counts.StartCells} start cells; ") + FormattableString.Invariant(
                    $"[cost] scan {m_Scans}: main thread {m_LastMainMs:F2} ms in all, {m_LastJobs} short jobs over {m_LastTotalMs:F0} ms; kept {KeptBytes() / 1024} KB"));
        }

        private int KeptBytes() =>
            (m_Zones.IsCreated ? m_Zones.Capacity * Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<AvalancheZone>() : 0) +
            (m_Points.IsCreated ? m_Points.Capacity * Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<float3>() : 0);

        private void Draw()
        {
            float zoom = m_Camera.activeCameraController != null ? m_Camera.activeCameraController.zoom : 0f;
            m_DrawJob.Complete();   // last frame's: the renderer waited for it
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
            m_DrawJob = new DrawJob { Zones = m_Zones.AsArray(), Points = m_Points.AsArray(), LineScale = VanillaOutline.Read(m_OutlineQuery).LineScaleAt(zoom), Overlay = buffer }.Schedule(deps);
            m_Overlay.AddBufferWriter(m_DrawJob);
        }

        /// <summary>Ends what runs and frees everything. The next scan starts when the option is on.</summary>
        private void Drop()
        {
            m_Handle.Complete();
            m_DrawJob.Complete();
            m_Handle = m_DrawJob = default;
            FreeGrid();
            if (m_NewZones.IsCreated) m_NewZones.Dispose();
            if (m_NewPoints.IsCreated) m_NewPoints.Dispose();
            if (m_NewCounts.IsCreated) m_NewCounts.Dispose();
            if (m_NewExposed.IsCreated) m_NewExposed.Dispose();
            if (m_Zones.IsCreated) m_Zones.Dispose();
            if (m_Points.IsCreated) m_Points.Dispose();
            m_NewZones = default;
            m_NewPoints = default;
            m_NewCounts = default;
            m_NewExposed = default;
            m_Zones = default;
            m_Points = default;
            m_Step = Step.Idle;
            m_Counts = default;
            m_Exposed = default;
            m_ExposedZones = 0;
            m_Has = m_Due = m_Shown = m_WasView = false;
        }

        /// <summary>The numbers for the test bridge (hazard map).</summary>
        internal Dictionary<string, double> Report() => new Dictionary<string, double>
        {
            ["option"] = SkiResortSettings.AvalanchesWholeMapOn ? 1 : 0, ["ready"] = m_Has ? 1 : 0, ["step"] = (int)m_Step, ["scans"] = m_Scans,
            ["disabled"] = m_Disabled ? 1 : 0, ["viewOpen"] = m_LastIsOurs ? 1 : 0, ["overlayShown"] = m_Shown ? 1 : 0,
            ["zones"] = m_Counts.Zones, ["size2"] = m_Counts.Size2, ["size3"] = m_Counts.Size3, ["size4"] = m_Counts.Size4, ["size5"] = m_Counts.Size5,
            ["full"] = m_Counts.Full ? 1 : 0, ["startCells"] = m_Counts.StartCells, ["small"] = m_Counts.Small, ["points"] = m_Counts.Points,
            ["exposed"] = m_ExposedZones, ["withBuilding"] = m_Exposed.x, ["withRoad"] = m_Exposed.y, ["withTrack"] = m_Exposed.z,
            ["mainMs"] = m_LastMainMs, ["jobs"] = m_LastJobs, ["totalMs"] = m_LastTotalMs, ["keptBytes"] = KeptBytes(),
        };

        /// <summary>For the test bridge: the first <paramref name="max"/> paths with something in them, largest size first: release x, z, size,
        /// Exposed bits, length, drop, and the end's x, z.</summary>
        internal List<float[]> ExposedList(int max)
        {
            var list = new List<float[]>();
            for (int size = AvalancheSizeRules.Max; size >= 2 && m_Has; size--)
                for (int i = 0; i < m_Zones.Length && list.Count < max; i++)
                {
                    AvalancheZone z = m_Zones[i];
                    if (z.Size != size || z.Exposed == 0)
                        continue;
                    float3 end = m_Points[z.From + z.Count - 1];
                    list.Add(new[] { z.Release.x, z.Release.y, z.Size, z.Exposed, z.LengthM, z.DropM, end.x, end.z });
                }
            return list;
        }
    }
}
