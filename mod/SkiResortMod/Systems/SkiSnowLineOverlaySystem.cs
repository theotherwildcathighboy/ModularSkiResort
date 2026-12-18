// The system draws the winter snow line on the ground while a run or the Welcome Sign is being placed. The line is where the climate's
// mean winter temperature, lapsed with elevation, crosses 0 °C (a pale contour). A fainter, lower line shows where our snow guns start
// (+SnowmakingMargin °C).
// The tooltip (SkiSnowLineTooltipSystem, same file) names both elevations once and the ground height under the cursor. While the sign is
// placed, it also names the site survey: the dry ground within the ski area radius of the cursor (SkiAreaRadiusRules.Survey, clipped to
// the playable area, water deeper than SurveyWetDepthM left out). Game mode only.
// A line at or under the map's lowest ground (ScanFloor) is stated as reaching the valley floor, never as an elevation
// (SnowLineRules.Readout).
// The line widths are the piste map's line scale (VanillaOutline), one line family with the trail outlines.
// Phase: Rendering, anchored UpdateBefore<SkiSnowLineOverlaySystem, Game.Rendering.OverlayRenderSystem> (Mod.cs). Load-bearing:
// OverlayRenderSystem uploads and clears its lists in the same frame, :738-741, :781, :790.
// Logs: ONE INFO line per load (ARMED) with the elevations. WARN once per load for a missing climate and for a slow build. A one-shot
// `!!!` disables the system until the next load. Nothing per frame.
// Engine notes: EngineNotes/SkiSnowLineOverlaySystem.md

using System;
using System.Diagnostics;
using System.Globalization;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Prefabs.Climate;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiSnowLineOverlaySystem : GameSystemBase
    {
        private static class Tuning
        {
            public const float SnowLineWidthM = 3f;      // plan-view width at line scale 1 (× the piste map's line scale, VanillaOutline)
            public const float GunsLineWidthM = 2f;
            public const float SlowBuildWarnMs = 3f;     // one frame of a cache build
            public const string WinterSeasonName = "SeasonWinter";   // ClimateSystem.SeasonInfo.name (the vanilla prefab name)
            public const float SurveyWetDepthM = 0.5f;   // a survey sample under deeper water is not dry ground
            public const int SurveyMinFrames = 6;        // at most one survey per this many frames while the cursor moves
            public const float SlowSurveyWarnMs = 3f;
            public const int FloorStride = 4;            // the map's lowest ground from every 4th texel each way (~1 M reads at 4096)
            public const int FloorMinResolution = 64;    // a heightmap not ready yet reports 2 x 2: no floor then (the elevations show)
        }

        // Pale ice for the snow line, the same hue fainter for the guns line (sRGB / 255: OverlayRenderSystem converts
        // with Color.linear, as SkiPisteMapSystem does).
        private static readonly UnityEngine.Color s_SnowColour = new UnityEngine.Color(190f / 255f, 235f / 255f, 1f, 0.95f);
        private static readonly UnityEngine.Color s_GunsColour = new UnityEngine.Color(190f / 255f, 235f / 255f, 1f, 0.40f);

        private ToolSystem m_ToolSystem;
        private AreaToolSystem m_AreaTool;
        private ObjectToolSystem m_ObjectTool;
        private TrailStrokeToolSystem m_TrailTool;
        private PrefabSystem m_PrefabSystem;
        private SkiRunOwnershipSystem m_Ownership;
        private SnowLineSystem m_SnowLine;
        private ClimateSystem m_Climate;
        private TimeSystem m_Time;
        private TerrainSystem m_Terrain;
        private OverlayRenderSystem m_Overlay;
        private CameraUpdateSystem m_Camera;
        private ToolRaycastSystem m_Raycast;
        private WaterSystem m_Water;

        // tool prefab reference → "ours" caches (re-resolved only when the reference changes).
        private PrefabBase m_AreaPrefabRef, m_ObjectPrefabRef;
        private bool m_AreaPrefabIsRun, m_ObjectPrefabIsGate;

        // The winter numbers (valid once the climate prefab was read).
        private bool m_WinterValid, m_WinterTried;
        private float m_WinterMeanC, m_WinterMinC, m_WinterMaxC, m_WinterStart, m_WinterEnd;
        private int m_WinterSamples;
        private float m_MarginC; // a float on purpose: an int cast drew the guns line ~30 m low
        private float m_BaseHeight, m_Lapse, m_Freezing;
        private float m_SnowLineM = float.NaN, m_GunsLineM = float.NaN;
        private float m_FloorM = float.NaN;   // the map's lowest ground, read once per activation (NaN = unknown)
        private bool m_FloorLogged;
        private string m_ClimateName = "-", m_WinterSource = "-";

        // The cache.
        private readonly float[] m_Grid = new float[SnowLineRules.GridSide * SnowLineRules.GridSide];
        private readonly SnowLineRules.Segment[] m_SnowSegments = new SnowLineRules.Segment[SnowLineRules.MaxSegmentsPerContour];
        private readonly SnowLineRules.Segment[] m_GunsSegments = new SnowLineRules.Segment[SnowLineRules.MaxSegmentsPerContour];
        private int m_SnowCount, m_GunsCount;
        private bool m_Built, m_WasActive, m_Dirty;
        private float m_BuiltX, m_BuiltZ;
        // The build under way (SnowLineRules.BuildRowsPerFrame rows a frame): its pivot, origin, next row, time so far and worst frame.
        private bool m_Staging, m_FirstBuildLogged;
        private int m_StageRow, m_StageFrames;
        private float m_StageX, m_StageZ, m_StageOX, m_StageOZ;
        private double m_StageMs, m_StageWorstMs;

        // Per-load state.
        private bool m_Armed, m_Disabled, m_SlowBuildLogged, m_NoClimateLogged;
        private ErrorLatch m_Error;

        /// <summary>SkiSnowLineTooltipSystem reads it in the same frame's UITooltip phase. This system writes it at Rendering of the
        /// previous frame: one frame of lag, as the run tooltip's readout. True while the contours are drawn and the
        /// elevations are valid.</summary>
        public bool Showing { get; private set; }

        /// <summary>Rounded world elevations of the two lines for the tooltip (valid while <see cref="Showing"/>).</summary>
        public int SnowLineRounded { get; private set; }
        public int GunsLineRounded { get; private set; }

        /// <summary>What the tooltip states about the two lines (SnowLineRules.Readout against the map's lowest ground). Valid while
        /// <see cref="Showing"/>.</summary>
        internal SnowLineRules.LineReadout Readout { get; private set; }

        /// <summary>The ground under the cursor (valid while <see cref="HereValid"/>): rounded height and rounded height minus the snow line.</summary>
        public bool HereValid { get; private set; }
        public int HereRounded { get; private set; }
        public int HereAboveSnowRounded { get; private set; }

        /// <summary>The site survey while the Welcome Sign is placed (valid while <see cref="SurveyValid"/>), and its radius in km.</summary>
        public bool SurveyValid { get; private set; }
        public SkiAreaRadiusRules.SurveyResult Survey { get; private set; }
        public float SurveyRadiusKm { get; private set; }

        public int Surveys;
        public float LastSurveyMs, MaxSurveyMs;
        private float m_SurveyX = float.NaN, m_SurveyZ = float.NaN, m_SurveyRadius = float.NaN, m_SurveySnow = float.NaN, m_SurveyGuns = float.NaN;
        private int m_SurveyFrame = int.MinValue;
        private bool m_SlowSurveyLogged, m_FirstSurveyLogged;

        /// <summary>Builds and draws this load, last/peak build ms (dev tab, DUMP).</summary>
        public int Builds, Draws;
        public float LastBuildMs, MaxBuildMs;


        /// <summary>Dev tab / DUMP text (field reads only).</summary>
        public string StateText()
        {
            var ci = CultureInfo.InvariantCulture;
            return $"armed {m_Armed}, disabled {m_Disabled}, showing {Showing}, winter mean {m_WinterMeanC.ToString("F1", ci)} C " +
                   $"({m_WinterSource}), snow line {m_SnowLineM.ToString("F0", ci)} m, guns line {m_GunsLineM.ToString("F0", ci)} m " +
                   $"(margin {m_MarginC.ToString("F1", ci)} C), lowest ground {m_FloorM.ToString("F0", ci)} m ({Readout}), segments {m_SnowCount}+{m_GunsCount}, builds {Builds} (last {LastBuildMs.ToString("F2", ci)} " +
                   $"ms, max {MaxBuildMs.ToString("F2", ci)}), draws {Draws}, here {(HereValid ? HereRounded.ToString(ci) : "-")} m, surveys {Surveys} " +
                   $"(last {LastSurveyMs.ToString("F2", ci)} ms, max {MaxSurveyMs.ToString("F2", ci)}), survey " +
                   (SurveyValid ? $"{Survey.Samples}/{Survey.InDisc} samples {Survey.MinM.ToString("F0", ci)}..{Survey.MaxM.ToString("F0", ci)} m, " +
                                  $"{Survey.SkiableVerticalM.ToString("F0", ci)} m skiable vertical, {Survey.PctAboveSnow} % above the snow line" : "-");
        }

        private EntityQuery m_OutlineQuery;   // AreaOutlineSettingsData, the line width (VanillaOutline)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_OutlineQuery = GetEntityQuery(ComponentType.ReadOnly<AreaOutlineSettingsData>());
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_AreaTool = World.GetOrCreateSystemManaged<AreaToolSystem>();
            m_ObjectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Raycast = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            m_Water = World.GetOrCreateSystemManaged<WaterSystem>();
            Mod.Log.Info($"{nameof(SkiSnowLineOverlaySystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = false;
            m_Disabled = false;
            m_SlowBuildLogged = false;
            m_NoClimateLogged = false;
            m_Built = false;
            m_WasActive = false;
            m_Dirty = true;
            m_Staging = false;
            m_FirstBuildLogged = false;
            m_SnowCount = m_GunsCount = 0;
            m_AreaPrefabRef = m_ObjectPrefabRef = null;
            m_AreaPrefabIsRun = m_ObjectPrefabIsGate = false;
            m_WinterValid = false;
            m_WinterTried = false;
            m_SnowLineM = m_GunsLineM = float.NaN;
            m_FloorM = float.NaN;
            m_FloorLogged = false;
            Readout = SnowLineRules.LineReadout.Lines;
            Showing = false;
            Builds = Draws = 0;
            LastBuildMs = MaxBuildMs = 0f;
            HereValid = SurveyValid = false;
            Surveys = 0;
            LastSurveyMs = MaxSurveyMs = 0f;
            m_SurveyX = m_SurveyZ = m_SurveyRadius = m_SurveySnow = m_SurveyGuns = float.NaN;
            m_SurveyFrame = int.MinValue;
            m_SlowSurveyLogged = m_FirstSurveyLogged = false;
            if (mode != GameMode.Game)
                return;
            m_Armed = true;
            try
            {
                ComputeWinter(logArmed: true);
            }
            catch (Exception e)
            {
                HandleException(e, "OnGameLoadingComplete");
            }
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiSnowLineOverlaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Armed)
                return;
            try
            {
                if (!WantsOverlay())
                {
                    m_WasActive = false;
                    Showing = false;
                    HereValid = SurveyValid = false;
                    return;
                }
                if (!m_WasActive)
                {
                    m_WasActive = true;
                    m_Dirty = true;                       // the tool changed
                    if (!m_WinterValid && !m_WinterTried) // the climate was not ready at load: one more try per activation
                        ComputeWinter(logArmed: false);
                    ScanFloor();                          // terraforming since the last activation may have moved it
                }
                if (!m_WinterValid)
                {
                    Showing = false;
                    HereValid = SurveyValid = false;
                    return;
                }
                // The guns line follows the option (a slider, read here at the activation rate of a frame).
                float margin = m_SnowLine.GetSnowmakingMarginC();
                if (margin != m_MarginC)
                    ApplyMargin(margin);

                float3 pivot = CameraPoint();
                float dx = pivot.x - m_BuiltX, dz = pivot.z - m_BuiltZ;
                if (m_Dirty || (!m_Staging && (!m_Built || dx * dx + dz * dz > SnowLineRules.RebuildMoveM * SnowLineRules.RebuildMoveM)))
                    BeginBuild(pivot);   // a pivot that moves on during a build waits for it: the next frame after it checks again
                if (m_Staging)
                    BuildStep();

                Draw();
                Showing = true;
                SnowLineRounded = (int)math.round(m_SnowLineM);
                GunsLineRounded = (int)math.round(m_GunsLineM);
                Readout = SnowLineRules.Readout(m_SnowLineM, m_GunsLineM, m_FloorM);
                UpdateCursor();
            }
            catch (Exception e)
            {
                HandleException(e, "OnUpdate");
            }
        }


        /// <summary>The winter snow line and the snowmaking line (m); false while no climate gave them. The trail tool's snow
        /// reliability readout. The guns line follows the margin option while the overlay shows (it does while the trail tool is open).</summary>
        internal bool TryWinterLines(out float snowLineM, out float gunsLineM)
        {
            snowLineM = m_SnowLineM;
            gunsLineM = m_GunsLineM;
            return m_Armed && m_WinterValid && !float.IsNaN(m_SnowLineM) && !float.IsNaN(m_GunsLineM);
        }

        private bool WantsOverlay()
        {
            SkiResortMod.Settings.SkiResortSettings s = Mod.Settings;
            if (s != null && !s.ShowSnowLineWhilePlacing)
                return false;
            if (!m_Ownership.PrefabSetsReady)
                return false;
            // The trail tool shows the lines like the run tool. Looked up here, not in OnCreate: TrailStrokeToolSystem reads this
            // system in its own OnCreate (no creation cycle).
            m_TrailTool ??= World.GetExistingSystemManaged<TrailStrokeToolSystem>();
            if (m_TrailTool != null && m_TrailTool.Active)
                return true;
            ToolBaseSystem tool = m_ToolSystem.activeTool;                    // ToolSystem.cs:84-99
            if (tool == m_AreaTool)
            {
                PrefabBase prefab = m_AreaTool.prefab;                          // AreaToolSystem.cs:2637
                if (!ReferenceEquals(prefab, m_AreaPrefabRef))
                {
                    m_AreaPrefabRef = prefab;
                    m_AreaPrefabIsRun = !ReferenceEquals(prefab, null) &&
                                        m_PrefabSystem.TryGetEntity(prefab, out Entity e) && m_Ownership.IsRunPrefab(e);
                }
                return m_AreaPrefabIsRun;
            }
            if (tool == m_ObjectTool)
            {
                PrefabBase prefab = m_ObjectTool.GetPrefab();                   // null in Upgrade / Move (ObjectToolSystem.cs:2836-2847)
                if (!ReferenceEquals(prefab, m_ObjectPrefabRef))
                {
                    m_ObjectPrefabRef = prefab;
                    m_ObjectPrefabIsGate = !ReferenceEquals(prefab, null) &&
                                           m_PrefabSystem.TryGetEntity(prefab, out Entity e) && m_Ownership.IsGatePrefab(e);
                }
                return m_ObjectPrefabIsGate;
            }
            return false;
        }


        /// <summary>Reads the winter off the current ClimatePrefab and sets the two elevations. Once per load (and one
        /// retry at the first activation when the climate was not ready). Logs the one INFO line per load when asked.</summary>
        private void ComputeWinter(bool logArmed)
        {
            m_WinterTried = true;
            m_WinterValid = false;
            Entity climate = m_Climate.currentClimate;                          // ClimateSystem.cs:205-224
            ClimatePrefab prefab = climate != Entity.Null ? m_PrefabSystem.GetPrefab<ClimatePrefab>(climate) : null;
            if (prefab == null || prefab.m_Temperature == null)
            {
                if (!m_NoClimateLogged)
                {
                    m_NoClimateLogged = true;
                    Mod.Log.Warn($"SnowLine: no climate prefab ({(climate == Entity.Null ? "currentClimate is null" : "no curve")}) — " +
                                 "the winter snow line is not drawn until a climate is present");
                }
                if (logArmed)
                    LogArmed("no climate prefab");
                return;
            }

            // The winter window from the prefab's seasons (SeasonInfo.name, ClimateSystem.cs:73-80), else December-February.
            ClimateSystem.SeasonInfo[] seasons = prefab.m_Seasons;
            int winter = -1;
            float[] starts = null;
            if (seasons != null && seasons.Length > 0)
            {
                starts = new float[seasons.Length];
                for (int i = 0; i < seasons.Length; i++)
                {
                    starts[i] = seasons[i] != null ? seasons[i].m_StartTime : 0f;
                    if (winter < 0 && seasons[i] != null && seasons[i].name == Tuning.WinterSeasonName)
                        winter = i;
                }
            }
            SnowLineRules.WinterWindow(starts, winter, out m_WinterStart, out m_WinterEnd);
            m_WinterSource = winter >= 0 ? "season " + Tuning.WinterSeasonName : "calendar Dec-Feb (no season named " + Tuning.WinterSeasonName + ")";

            int days = m_Time != null ? m_Time.daysPerYear : 12;
            m_WinterMeanC = SnowLineRules.MeanOverWindow(t => m_Climate.SampleClimate(prefab, t).temperature,
                m_WinterStart, m_WinterEnd, days, out m_WinterMinC, out m_WinterMaxC, out m_WinterSamples);
            m_BaseHeight = m_Climate.temperatureBaseHeight;                     // ClimateSystem.cs:226
            m_Lapse = m_Climate.snowTemperatureHeightScale;                     // 0.01 °C / m, ClimateSystem.cs:228
            m_Freezing = m_Climate.freezingTemperature;
            m_ClimateName = prefab.name;
            ApplyMargin(m_SnowLine.GetSnowmakingMarginC());
            m_WinterValid = !float.IsNaN(m_SnowLineM);
            if (logArmed)
                LogArmed(m_WinterValid ? null : "no usable winter mean");
        }

        private void ApplyMargin(float margin)
        {
            m_MarginC = margin;
            m_SnowLineM = SnowLineRules.ElevationAt(m_BaseHeight, m_WinterMeanC, m_Freezing, m_Lapse);
            m_GunsLineM = SnowLineRules.ElevationAt(m_BaseHeight, m_WinterMeanC, m_Freezing + margin, m_Lapse);
            m_Dirty = true;
        }

        private void LogArmed(string problem)
        {
            var ci = CultureInfo.InvariantCulture;
            SkiLog.Armed("SnowLine", "SnowLine: ARMED — while the area tool holds one of our run prefabs or the object tool places the Ski Area " +
                         "Welcome Sign (option ShowSnowLineWhilePlacing), draws the winter snow line and the snowmaking line on the " +
                         $"terrain (OverlayRenderSystem, Projected); climate '{m_ClimateName}': winter window {m_WinterStart.ToString("F4", ci)}-" +
                         $"{m_WinterEnd.ToString("F4", ci)} of the year ({m_WinterSource}, {m_WinterSamples} hourly samples of " +
                         $"ClimatePrefab.m_Temperature), winter mean {m_WinterMeanC.ToString("F1", ci)} C (range {m_WinterMinC.ToString("F1", ci)}.." +
                         $"{m_WinterMaxC.ToString("F1", ci)}), temperatureBaseHeight {m_BaseHeight.ToString("F1", ci)} m, lapse " +
                         $"{m_Lapse.ToString("F3", ci)} C/m, freezing {m_Freezing.ToString("F1", ci)} C, snowmaking margin {m_MarginC.ToString("F1", ci)} C → " +
                         $"winter snow line {m_SnowLineM.ToString("F0", ci)} m, guns work above {m_GunsLineM.ToString("F0", ci)} m; grid " +
                         $"{SnowLineRules.GridSide}x{SnowLineRules.GridSide} @ {SnowLineRules.CellM:0} m ({SnowLineRules.GridSide * SnowLineRules.GridSide} " +
                         $"samples), rebuild beyond {SnowLineRules.RebuildMoveM:0} m of pivot movement" +
                         (problem != null ? $"; PROBLEM: {problem}" : ""));
        }


        /// <summary>The map's lowest ground (world meters) for the readout: the lowest of every FloorStride-th texel each way of the CPU
        /// heightmap (TerrainHeightData.heights, row-major resolution.x by resolution.z, TerrainSystem.cs:2748-2753), in world meters by
        /// TerrainUtils.ToWorldSpace (TerrainUtils.cs:30-33). Water does not count: the sea bed is ground, so "reaches the valley floor" is
        /// true of every dry spot too. A skipped texel can lie a little lower: the tooltip rounds to whole meters. NaN while the heightmap
        /// is not ready. One INFO line per load with the cost.</summary>
        private void ScanFloor()
        {
            long t0 = Stopwatch.GetTimestamp();
            m_FloorM = float.NaN;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;
            Unity.Collections.NativeArray<ushort> heights = hd.heights;
            int resX = hd.resolution.x, resZ = hd.resolution.z;
            if (resX < Tuning.FloorMinResolution || resZ < Tuning.FloorMinResolution || heights.Length != resX * resZ)
                return;
            int lowest = int.MaxValue;
            for (int z = 0; z < resZ; z += Tuning.FloorStride)
            {
                int row = z * resX;
                for (int x = 0; x < resX; x += Tuning.FloorStride)
                {
                    int v = heights[row + x];
                    if (v < lowest)
                        lowest = v;
                }
            }
            m_FloorM = TerrainUtils.ToWorldSpace(ref hd, lowest);
            if (!m_FloorLogged)
            {
                m_FloorLogged = true;
                var ci = CultureInfo.InvariantCulture;
                float ms = (float)SkiFrameCost.Ms(t0);
                Mod.Log.Info($"SnowLine [cost] floor: the map's lowest ground {m_FloorM.ToString("F1", ci)} m from {resX}x{resZ} texels (every " +
                             $"{Tuning.FloorStride}th) in {ms.ToString("F2", ci)} ms; snow line {m_SnowLineM.ToString("F0", ci)} m, guns line " +
                             $"{m_GunsLineM.ToString("F0", ci)} m → {SnowLineRules.Readout(m_SnowLineM, m_GunsLineM, m_FloorM)} (once per load)");
            }
        }

        /// <summary>Starts a grid build around the pivot. A dirty build (the tool changed, the guns margin moved) drops the lines drawn: they
        /// may stand for another level or older terrain. A pivot move keeps them until the new ones are in.</summary>
        private void BeginBuild(float3 pivot)
        {
            if (m_Dirty)
            {
                m_SnowCount = m_GunsCount = 0;
                m_Built = false;
            }
            m_Dirty = false;
            m_Staging = true;
            m_StageRow = m_StageFrames = 0;
            m_StageMs = m_StageWorstMs = 0.0;
            m_StageX = pivot.x;
            m_StageZ = pivot.z;
            m_StageOX = SnowLineRules.Origin(pivot.x, SnowLineRules.GridSide, SnowLineRules.CellM);
            m_StageOZ = SnowLineRules.Origin(pivot.z, SnowLineRules.GridSide, SnowLineRules.CellM);
        }

        /// <summary>The terrain under the grid (TerrainUtils.SampleHeight, the CPU heightmap).</summary>
        private struct TerrainHeights : SnowLineRules.IHeightAt
        {
            public TerrainHeightData Data;

            public float At(float x, float z) => TerrainUtils.SampleHeight(ref Data, new float3(x, 0f, z));
        }

        /// <summary>One frame of the build: the next BuildRowsPerFrame rows. After the last, the two contours replace the lines drawn. One
        /// INFO line for the first build of a load (Measurement diagnostics), one WARN per load for a frame over SlowBuildWarnMs.</summary>
        private void BuildStep()
        {
            long t0 = Stopwatch.GetTimestamp();
            var heights = new TerrainHeights { Data = m_Terrain.GetHeightData() };   // fresh each frame, TerrainSystem.cs:2603
            int side = SnowLineRules.GridSide;
            float cell = SnowLineRules.CellM;
            int to = Math.Min(side, m_StageRow + SnowLineRules.BuildRowsPerFrame);
            SnowLineRules.SampleRows(m_Grid, side, m_StageOX, m_StageOZ, cell, m_StageRow, to, ref heights);
            m_StageRow = to;
            bool done = to >= side;
            if (done)
            {
                m_SnowCount = SnowLineRules.MarchingSquares(m_Grid, side, m_StageOX, m_StageOZ, cell, m_SnowLineM, m_SnowSegments);
                m_GunsCount = SnowLineRules.MarchingSquares(m_Grid, side, m_StageOX, m_StageOZ, cell, m_GunsLineM, m_GunsSegments);
                m_Built = true;
                m_Staging = false;
                m_BuiltX = m_StageX;
                m_BuiltZ = m_StageZ;
            }
            double ms = SkiFrameCost.Ms(t0);
            m_StageMs += ms;
            m_StageFrames++;
            m_StageWorstMs = Math.Max(m_StageWorstMs, ms);
            if (!done)
                return;
            Builds++;
            LastBuildMs = (float)m_StageMs;
            if (LastBuildMs > MaxBuildMs)
                MaxBuildMs = LastBuildMs;
            var ci = CultureInfo.InvariantCulture;
            string text = $"{side * side} samples over {m_StageFrames} frame(s): {m_StageMs.ToString("F2", ci)} ms, the worst frame " +
                          $"{m_StageWorstMs.ToString("F2", ci)} ms; {m_SnowCount}+{m_GunsCount} segment(s)";
            if (m_StageWorstMs > Tuning.SlowBuildWarnMs && !m_SlowBuildLogged)
            {
                m_SlowBuildLogged = true;
                Mod.Log.Warn($"SnowLine [cost]: a grid build frame took {m_StageWorstMs.ToString("F2", ci)} ms (> {Tuning.SlowBuildWarnMs:0} ms) — " +
                             text + " (once per load)");
            }
            else if (!m_FirstBuildLogged && SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                Mod.Log.Info($"SnowLine [cost] grid: the first build this load, {text}");
            m_FirstBuildLogged = true;
        }

        private void Draw()
        {
            if (m_SnowCount == 0 && m_GunsCount == 0)
                return;
            float scale = VanillaOutline.Read(m_OutlineQuery).LineScaleAt(ReadZoom());   // one line family with the piste map (game 1.7)
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);   // :603-634
            deps.Complete();                                                               // main-thread write, no AddBufferWriter
            var flags = OverlayRenderSystem.StyleFlags.Projected;                          // drape on the terrain (:99-104)
            var round = new float2(1f, 1f);
            float guns = m_GunsLineM, snow = m_SnowLineM;
            for (int i = 0; i < m_GunsCount; i++)
            {
                SnowLineRules.Segment g = m_GunsSegments[i];
                buffer.DrawLine(s_GunsColour, s_GunsColour, 0f, flags,
                    new Colossal.Mathematics.Line3.Segment(new float3(g.AX, guns, g.AZ), new float3(g.BX, guns, g.BZ)),
                    Tuning.GunsLineWidthM * scale, round);                                  // :207-211
            }
            for (int i = 0; i < m_SnowCount; i++)
            {
                SnowLineRules.Segment g = m_SnowSegments[i];
                buffer.DrawLine(s_SnowColour, s_SnowColour, 0f, flags,
                    new Colossal.Mathematics.Line3.Segment(new float3(g.AX, snow, g.AZ), new float3(g.BX, snow, g.BZ)),
                    Tuning.SnowLineWidthM * scale, round);
            }
            Draws++;
        }

        /// <summary>The cursor lines show the terrain height under the tool's raycast hit (ToolRaycastSystem.GetRaycastResult,
        /// ToolRaycastSystem.cs:57-67). RaycastSystem.GetResult completes the raycast it already ran this frame. While the object tool
        /// places the Welcome Sign, they also show the site survey around the hit. The system redoes the survey when the cursor moved farther
        /// than SurveyRebuildMoveM, or when the radius or a line changed, at most once per SurveyMinFrames frames.</summary>
        private void UpdateCursor()
        {
            HereValid = false;
            bool sign = m_ToolSystem.activeTool == m_ObjectTool && m_ObjectPrefabIsGate;
            if (!sign)
                SurveyValid = false;
            if (!m_Raycast.GetRaycastResult(out RaycastResult hit))
                return;
            float3 p = hit.m_Hit.m_HitPosition;
            if (!math.all(math.isfinite(p)))
                return;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;
            float h = TerrainUtils.SampleHeight(ref hd, p);
            HereRounded = (int)math.round(h);
            HereAboveSnowRounded = (int)math.round(h - m_SnowLineM);
            HereValid = true;
            if (!sign)
                return;

            float radius = SkiRunOwnershipSystem.TetherMeters;
            int frame = UnityEngine.Time.frameCount;
            float dx = p.x - m_SurveyX, dz = p.z - m_SurveyZ;
            bool moved = !(dx * dx + dz * dz <= SkiAreaRadiusRules.SurveyRebuildMoveM * SkiAreaRadiusRules.SurveyRebuildMoveM);
            bool changed = radius != m_SurveyRadius || m_SnowLineM != m_SurveySnow || m_GunsLineM != m_SurveyGuns;
            if (SurveyValid && !changed && (!moved || frame - m_SurveyFrame < Tuning.SurveyMinFrames))
                return;

            long t0 = Stopwatch.GetTimestamp();
            WaterSurfaceData<SurfaceWater> water = m_Water.GetSurfaceData(out JobHandle wdeps);   // WaterSystem.cs:792
            wdeps.Complete();
            bool hasWater = water.depths.IsCreated;
            TerrainHeightData cpu = hd;
            float wet = Tuning.SurveyWetDepthM;
            Func<float, float, float> dry = (x, z) =>
            {
                var w = new float3(x, 0f, z);
                if (hasWater && WaterUtils.SampleDepth(ref water, w) > wet)              // WaterUtils.cs:80
                    return float.NaN;
                return TerrainUtils.SampleHeight(ref cpu, w);
            };
            float2 lo = m_Terrain.playableOffset, size = m_Terrain.playableArea;          // TerrainSystem.cs:2514-2516
            SkiAreaRadiusRules.SurveyResult r = SkiAreaRadiusRules.Survey(dry, p.x, p.z, radius, lo.x, lo.y, lo.x + size.x, lo.y + size.y,
                m_SnowLineM, m_GunsLineM);
            Survey = r;
            SurveyRadiusKm = radius / 1000f;
            SurveyValid = true;
            m_SurveyX = p.x;
            m_SurveyZ = p.z;
            m_SurveyRadius = radius;
            m_SurveySnow = m_SnowLineM;
            m_SurveyGuns = m_GunsLineM;
            m_SurveyFrame = frame;

            float ms = (float)SkiFrameCost.Ms(t0);
            Surveys++;
            LastSurveyMs = ms;
            if (ms > MaxSurveyMs)
                MaxSurveyMs = ms;
            var ci = CultureInfo.InvariantCulture;
            if (!m_FirstSurveyLogged)
            {
                m_FirstSurveyLogged = true;
                Mod.Log.Info($"SnowLine [cost] survey: first site survey {ms.ToString("F2", ci)} ms, radius {radius.ToString("F0", ci)} m, " +
                             $"{r.Samples} dry of {r.InDisc} samples in the disc (water " + (hasWater ? "read" : "not ready") + "), ground " +
                             $"{r.MinM.ToString("F0", ci)}..{r.MaxM.ToString("F0", ci)} m, {r.SkiableVerticalM.ToString("F0", ci)} m skiable vertical, {r.PctAboveSnow} % above the snow line " +
                             $"{m_SnowLineM.ToString("F0", ci)} m, {r.PctAboveGuns} % above the guns line; playable " +
                             $"{lo.x.ToString("F0", ci)},{lo.y.ToString("F0", ci)} + {size.x.ToString("F0", ci)} x {size.y.ToString("F0", ci)} (once per load)");
            }
            if (ms > Tuning.SlowSurveyWarnMs && !m_SlowSurveyLogged)
            {
                m_SlowSurveyLogged = true;
                Mod.Log.Warn($"SnowLine [cost] survey: one site survey took {ms.ToString("F2", ci)} ms (> {Tuning.SlowSurveyWarnMs:0} ms), " +
                             $"{r.InDisc} samples (once per load)");
            }
        }

        /// <summary>Where the camera looks (the controller's pivot), else the camera position (the hub's CameraPoint rule).</summary>
        private float3 CameraPoint()
        {
            try
            {
                IGameCameraController controller = m_Camera.activeCameraController;
                if (controller != null)
                {
                    UnityEngine.Vector3 p = controller.pivot;
                    return new float3(p.x, p.y, p.z);
                }
            }
            catch (Exception)
            {
                // a controller being torn down: fall back to the camera position
            }
            return m_Camera.position;
        }

        private float ReadZoom()
        {
            try
            {
                IGameCameraController controller = m_Camera.activeCameraController;
                return controller != null ? controller.zoom : 0f;
            }
            catch (Exception)
            {
                return 0f;   // a controller being torn down: width × 1
            }
        }

        private void HandleException(Exception e, string where)
        {
            m_Disabled = true;
            Showing = false;
            m_Error.Fail(nameof(SkiSnowLineOverlaySystem), $" in {where} — the winter snow line is off until the next game load", e);
        }
    }

    /// <summary>The one tooltip line of the overlay: "Winter snow line ≈ N m · guns work above ≈ M m" (locale key
    /// SkiResort.Tooltip.SNOW_LINE with {SNOW_LINE} / {GUN_LINE} as integers). A line at or below the map's lowest ground is never an
    /// elevation (SnowLineRules.Readout): SNOW_LINE_GUNS_FLOOR or SNOW_LINE_FLOOR, and the cursor line then drops the snow line
    /// (HERE). UITooltip phase, anchored after the run
    /// tooltip (Mod.cs). Built like SkiRunTooltipSystem: one StringTooltip widget as a field. It rebuilds the LocalizedString
    /// only when a rounded elevation or the display units change (never per frame: LocalizedString.Id(key, args) builds a Dictionary).
    /// DisplayState.Packed is part of
    /// every line's cache key, as SnowShedTooltipSystem and SkiRunTooltipSystem do.</summary>
    public sealed partial class SkiSnowLineTooltipSystem : TooltipSystemBase
    {
        /// <summary>Same text: the rounded numbers the line shows.</summary>
        private static bool SameShown(SkiAreaRadiusRules.SurveyResult a, SkiAreaRadiusRules.SurveyResult b)
        {
            return a.Samples > 0 == b.Samples > 0 && Math.Round(a.MinM) == Math.Round(b.MinM) && Math.Round(a.MaxM) == Math.Round(b.MaxM) &&
                   a.PctAboveSnow == b.PctAboveSnow && Math.Round(a.SkiableVerticalM) == Math.Round(b.SkiableVerticalM);
        }

        public const string KeySnowLine = "SkiResort.Tooltip.SNOW_LINE";
        public const string KeySnowLineGunsFloor = "SkiResort.Tooltip.SNOW_LINE_GUNS_FLOOR";
        public const string KeySnowLineFloor = "SkiResort.Tooltip.SNOW_LINE_FLOOR";
        public const string KeyHere = "SkiResort.Tooltip.HERE";

        private SkiSnowLineOverlaySystem m_Overlay;
        private TrailStrokeToolSystem m_TrailTool;   // quiet while the trail tool's readout shows (TrailTooltipSystem.ReadoutShown)
        public const string KeyHereAbove = "SkiResort.Tooltip.HERE_ABOVE";
        public const string KeyHereBelow = "SkiResort.Tooltip.HERE_BELOW";
        public const string KeySurvey = "SkiResort.Tooltip.AREA_SURVEY";
        public const string KeySurveyWet = "SkiResort.Tooltip.AREA_SURVEY_WET";
        public const string KeySurveyNoSnow = "SkiResort.Tooltip.AREA_SURVEY_NO_SNOW";

        private StringTooltip m_Line, m_Here, m_Survey;
        private int m_ShownSnow = int.MinValue, m_ShownGuns = int.MinValue;
        private SnowLineRules.LineReadout m_ShownReadout;
        private int m_ShownHere = int.MinValue, m_ShownDiff = int.MinValue;
        private SkiAreaRadiusRules.SurveyResult m_ShownSurvey;
        private float m_ShownRadiusKm = float.NaN;
        private int m_ShownUnits = -1;   // DisplayState.Packed the lines were built in
        private bool m_Disabled;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();   // caches TooltipUISystem (TooltipSystemBase.cs:14-18)
            m_Overlay = World.GetOrCreateSystemManaged<SkiSnowLineOverlaySystem>();
            m_TrailTool = World.GetOrCreateSystemManaged<TrailStrokeToolSystem>();
            m_Line = new StringTooltip
            {
                path = "skiSnowLine",
                color = TooltipColor.Info,
            };
            m_Here = new StringTooltip
            {
                path = "skiSnowHere",
                color = TooltipColor.Info,
            };
            m_Survey = new StringTooltip
            {
                path = "skiAreaSurvey",
                color = TooltipColor.Info,
            };
            Mod.Log.Info($"{nameof(SkiSnowLineTooltipSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Disabled = false;
            m_ShownSnow = m_ShownGuns = int.MinValue;
            m_ShownReadout = SnowLineRules.LineReadout.Lines;
            m_ShownHere = m_ShownDiff = int.MinValue;
            m_ShownSurvey = default;
            m_ShownRadiusKm = float.NaN;
            m_ShownUnits = -1;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiSnowLineTooltipSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Overlay.Showing)
                return;
            // a trail being drawn or pending says its own winter snow; the snow line's three lines made its readout ten chips long
            if (TrailTooltipSystem.ReadoutShown(m_TrailTool))
                return;
            try
            {
                int snow = m_Overlay.SnowLineRounded, guns = m_Overlay.GunsLineRounded;
                SnowLineRules.LineReadout readout = m_Overlay.Readout;
                int units = DisplayState.Packed;   // a units change in Options re-sets every line at once
                bool unitsChanged = units != m_ShownUnits;
                m_ShownUnits = units;
                if (unitsChanged)
                {
                    m_ShownHere = int.MinValue;          // the cursor and survey lines rebuild when they next show, even if hidden now
                    m_ShownRadiusKm = float.NaN;
                }
                bool readoutChanged = readout != m_ShownReadout;
                if (snow != m_ShownSnow || guns != m_ShownGuns || readoutChanged || unitsChanged)
                {
                    m_ShownSnow = snow;
                    m_ShownGuns = guns;
                    m_ShownReadout = readout;
                    m_Line.value = readout == SnowLineRules.LineReadout.SnowFloor
                        ? LocalizedString.Id(KeySnowLineFloor)
                        : readout == SnowLineRules.LineReadout.GunsFloor
                            ? LocalizedString.Id(KeySnowLineGunsFloor, ("SNOW_LINE", DisplayText.Height(snow)))
                            : LocalizedString.Id(KeySnowLine,
                                ("SNOW_LINE", DisplayText.Height(snow)),
                                ("GUN_LINE", DisplayText.Height(guns)));
                }
                AddMouseTooltip(m_Line);

                if (m_Overlay.HereValid)
                {
                    int here = m_Overlay.HereRounded, diff = m_Overlay.HereAboveSnowRounded;
                    if (here != m_ShownHere || diff != m_ShownDiff || readoutChanged)
                    {
                        m_ShownHere = here;
                        m_ShownDiff = diff;
                        m_Here.value = !SnowLineRules.HereNamesSnowLine(readout)
                            ? LocalizedString.Id(KeyHere, ("HERE", DisplayText.Height(here)))
                            : LocalizedString.Id(diff >= 0 ? KeyHereAbove : KeyHereBelow,
                                ("HERE", DisplayText.Height(here)),
                                ("DIFF", DisplayText.Height(Math.Abs(diff))));
                    }
                    AddMouseTooltip(m_Here);
                }

                if (m_Overlay.SurveyValid)
                {
                    SkiAreaRadiusRules.SurveyResult r = m_Overlay.Survey;
                    float km = m_Overlay.SurveyRadiusKm;
                    if (km != m_ShownRadiusKm || !SameShown(r, m_ShownSurvey))
                    {
                        m_ShownRadiusKm = km;
                        m_ShownSurvey = r;
                        var radius = ("RADIUS", DisplayText.Length(km * 1000f));   // km / mi by the game's unit setting
                        int ski = (int)Math.Round(r.SkiableVerticalM);
                        m_Survey.value = r.Samples == 0
                            ? LocalizedString.Id(KeySurveyWet, radius)
                            : ski > 0
                                ? LocalizedString.Id(KeySurvey, radius,
                                    ("LOW", DisplayText.Height(r.MinM)),
                                    ("HIGH", DisplayText.Height(r.MaxM)),
                                    ("VERT", DisplayText.Height(r.VerticalM)),
                                    ("SKI", DisplayText.Height(ski)),
                                    ("PCT", DisplayText.Percent(r.PctAboveSnow)))
                                : LocalizedString.Id(KeySurveyNoSnow, radius,
                                    ("LOW", DisplayText.Height(r.MinM)),
                                    ("HIGH", DisplayText.Height(r.MaxM)),
                                    ("VERT", DisplayText.Height(r.VerticalM)));
                    }
                    AddMouseTooltip(m_Survey);
                }
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiSnowLineTooltipSystem), " — the snow-line tooltip is off until the next game load", e);
            }
        }
    }
}
