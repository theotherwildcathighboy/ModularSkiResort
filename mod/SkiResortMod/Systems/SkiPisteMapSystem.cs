// The piste-map overlay draws the shown ski area's run outlines draped on the terrain in their difficulty colors. It draws only while
// the hub is open with its Piste map toggle on (and the tree tool and the Quick runs tool off). Every outline is a solid line (dashed natural
// runs read as floating bits cut by the trees). Off season (the shown area closed for the summer) the outlines draw faint
// (PisteMapRules.SeasonAlpha): the trails stay findable for building, without a winter map over green slopes. The hovered run is twice as wide.
// The line widths follow vanilla's zoom-scaled district border, per segment by its distance to the camera (VanillaOutline,
// PisteMapRules.LineScale), so a trail outline is as wide as a 1.7 district border next to it.
// It reads hub state (PisteMapVisible, ShownSign, HoveredRun), SkiGladeToolSystem.IsActive, QuickRunsToolSystem.IsActive, SkiRunCatalogSystem rows and each run's
// Game.Areas.Node buffer. It makes no ECS write. m_Segments is written only in Build, after CompleteDraw(). The draw job reads no ECS data.
// Phase: Rendering, UpdateBefore<SkiPisteMapSystem, Game.Rendering.OverlayRenderSystem> (Mod.cs). The order is load-bearing: the job must be
// registered before OverlayRenderSystem completes and clears the lists in the same frame. It reads the hub state written at UIUpdate
// earlier in the same MainLoop frame (SystemOrder.cs:67-68).
// An old 1.0 run that waits for the conversion and has a plan (TrailConvertSystem, a corridor or a network) draws as the trails it becomes:
// their outline rings (RunSourceRules.TrailRing) in its band color, the 1.1 look. Its polygon drew under the preview's corridor lines as a
// band-colored ring with the preview's green on top (the wide neon-green outlines of an old save at night), and the preview then leaves those
// runs to the map (TrailConvertOverlaySystem, DrawsPlanOf). Bowls, lost runs and unplanned old runs keep their polygon.
// Engine notes: EngineNotes/SkiPisteMapSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Colossal.Entities;                 // EntityManager.TryGetBuffer
using Colossal.Mathematics;              // Line3
using Colossal.Serialization.Entities;   // Purpose
using Game;
using Game.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiPisteMapSystem : GameSystemBase
    {
        private static class Tuning
        {
            public const float BaseWidthM = PisteMapRules.OutlineBaseWidthM;   // outline width at line scale 1 (× PisteMapRules.LineScale)
            // A cat track is a 10-20 m strip. Its ring in BaseWidthM x the zoom scale (up to 18 m per edge) read as
            // one fat band in the green of the green runs after a planner build (44 tracks). A track draws both edges thin in CatTrackLine, the
            // planner preview's cat-track color, and stops growing at CatTrackMaxScale: two thin lines, a track and not a run.
            public const float CatTrackWidthM = 0.8f;
            public const float CatTrackMaxScale = 2.5f;      // line scale cap of a cat track: 2 m per edge from about 2100 m out
            public const float HoverWidthFactor = 2f;        // the hovered run
            public const float OutlineBlackM = 0.6f;         // white edge of black runs (× width scale)
            public const float OutlineDoubleBlackM = 1.0f;   // white edge of double-black runs
            public const float BackstopS = 5f;               // rebuild the cache at least this often while drawn (a pure move keeps the catalog hash)
            // A buffer of 4096 cut 89 of 245 planner runs (about 37 segments per run measured: 3967 for 106 runs). 32768 holds
            // ~880 such runs (about 3x the tested resort). Memory: 64 B per segment, 2 MB native + 2 MB managed stage. This is the overlay
            // draw list, not a UI binding: no Gameface payload. A build costs about 0.1 ms per 1000 segments, so ~28000 take ~3 ms (every BackstopS).
            public const int MaxSegments = 32768;
            public const int CostLogAfterDraws = 600;
            public const float SlowDrawWarnMs = 0.5f;        // main-thread part of one draw
            public const float SlowBuildWarnMs = 6f;         // one cache build (a full list of MaxSegments takes about 3.7 ms)
        }

        private struct PisteSegment
        {
            public float3 A, B;
            public float Width;          // m, before the zoom scale
            public float OutlineWidth;   // m, before the zoom scale. 0 = none
            public float MaxScale;       // the zoom scale this segment stops growing at (a cat track's thin line: CatTrackMaxScale)
            public int Slot;             // run slot in this cache (hover emphasis)
            public UnityEngine.Color Fill, Outline;
        }

        /// <summary>One draw: every cached segment into the overlay buffer. Field layout follows AreaBorderRenderSystem.cs:40-41, 97
        /// (the Buffer field carries no attribute), as StripDrawJob. Reads only our own NativeArray, no ECS data. Each segment's line
        /// scale comes from its middle's distance to the camera, as vanilla's CalculateZoomScale (AreaBorderRenderSystem.cs:659-666 at 1.7.0f1).</summary>
        [BurstCompile]
        private struct PisteDrawJob : IJob
        {
            [ReadOnly] public NativeArray<PisteSegment> Segments;
            public int Count;
            public int HoverSlot;            // −1 = none
            public VanillaOutline Outline;   // Vanilla's curve and border width (or the fallback)
            public float3 CameraPos;
            public bool PerSegment;          // false (no camera): FlatScale for every segment
            public float FlatScale;
            public float HoverWidthFactor;
            public OverlayRenderSystem.Buffer Overlay;

            public void Execute()
            {
                var flags = OverlayRenderSystem.StyleFlags.Projected;          // drape on terrain (:99-104)
                var round = new float2(1f, 1f);                                // rounded joints (the glade outline's choice)
                int n = Count < Segments.Length ? Count : Segments.Length;
                for (int s = 0; s < n; s++)
                {
                    PisteSegment g = Segments[s];
                    bool hover = g.Slot == HoverSlot;
                    float scale = PerSegment ? Outline.LineScaleAt(math.distance(CameraPos, 0.5f * (g.A + g.B))) : FlatScale;
                    float k = (scale < g.MaxScale ? scale : g.MaxScale) * (hover ? HoverWidthFactor : 1f);
                    UnityEngine.Color fill = g.Fill, outline = g.Outline;
                    if (hover)
                    {
                        fill.a = 1f;
                        outline.a = 1f;
                    }
                    Overlay.DrawLine(outline, fill, g.OutlineWidth * k, flags, new Line3.Segment(g.A, g.B), g.Width * k, round);   // :207-211
                }
            }
        }

        // Colors by (int)PisteStyle (Pending, Unrateable, Flat, Green, Blue, Black, DoubleBlack): the hub's band colors, sRGB / 255.
        // Unrateable is a pale orange: the saturated orange it had read as the European ski route (orange, black edge).
        // Outline = fill and width 0 except the black runs' white edge.
        // Red and Route (European grading only): the red piste, and the ski route's orange with a black edge like its marker.
        // One palette for both schemes: the scheme picks the style (PisteMapRules.StyleOf(band, scheme, gradePct)), the colors per style
        // stay the same (DisplayUnits.ClassRgb / EuRgb, sRGB bytes).
        private static readonly UnityEngine.Color[] s_Fill =
        {
            Rgb(255, 255, 255, 0.45f), Rgb(246, 200, 140, 0.9f), Rgb(170, 180, 190, 0.9f), Rgb(76, 175, 80, 0.95f),
            Rgb(52, 120, 220, 0.95f), Rgb(14, 14, 18, 0.95f), Rgb(0, 0, 0, 1f), Rgb(214, 48, 40, 0.95f), Rgb(240, 130, 20, 0.95f),
        };
        private static readonly UnityEngine.Color[] s_Outline =
        {
            Rgb(255, 255, 255, 0.45f), Rgb(246, 200, 140, 0.9f), Rgb(170, 180, 190, 0.9f), Rgb(76, 175, 80, 0.95f),
            Rgb(52, 120, 220, 0.95f), Rgb(255, 255, 255, 0.85f), Rgb(255, 255, 255, 0.95f), Rgb(214, 48, 40, 0.95f), Rgb(14, 14, 18, 0.95f),
        };
        private static readonly float[] s_OutlineWidth = { 0f, 0f, 0f, 0f, 0f, Tuning.OutlineBlackM, Tuning.OutlineDoubleBlackM, 0f, Tuning.OutlineBlackM };

        // The palette by PisteStyle, read by the Quick runs tool's preview too (one palette for the map and the preview, never written).
        internal static UnityEngine.Color[] PisteFill => s_Fill;
        internal static UnityEngine.Color[] PisteOutline => s_Outline;
        /// <summary>The cat-track color of the map and of the Resort Planner preview (not a band color, not a lift color).</summary>
        internal static readonly UnityEngine.Color CatTrackLine = new UnityEngine.Color(0.94f, 0.82f, 0.28f, 0.95f);
        internal static float[] PisteOutlineWidth => s_OutlineWidth;

        private SkiResortHubUISystem m_Hub;
        private SkiResortStatsSystem m_Stats;   // the shown area's summer (the faint outlines)
        private bool m_BuiltSummer;
        private SkiRunCatalogSystem m_Catalog;
        private SkiGladeToolSystem m_GladeTool;
        private QuickRunsToolSystem m_QuickRuns;   // the map steps aside while the Quick runs preview draws in the same colors
        private CatTrackGradeToolSystem m_CatGrade;   // ... and while the cat track tool is in Delete mode (its red ring)
        private OverlayRenderSystem m_Overlay;
        private CameraUpdateSystem m_Camera;
        private TrailConvertSystem m_Convert;   // the old runs' plans (drawn as the trails they become)
        private Game.Simulation.TerrainSystem m_Terrain;   // the planned rings' heights
        private int m_BuiltConvertRevision = int.MinValue;
        private readonly HashSet<Entity> m_PlannedDrawn = new HashSet<Entity>();   // the old runs the last build drew as their planned trails
        private EntityQuery m_OutlineQuery;   // AreaOutlineSettingsData (VanillaOutline)
        private string m_OutlineSource = "-";

        private NativeArray<PisteSegment> m_Segments;                       // Persistent, MaxSegments
        private readonly PisteSegment[] m_Stage = new PisteSegment[Tuning.MaxSegments];
        private readonly List<float3> m_Ring = new List<float3>(64);
        private readonly List<float3> m_PieceA = new List<float3>(256);
        private readonly List<float3> m_PieceB = new List<float3>(256);
        private readonly Dictionary<Entity, int> m_SlotOfRun = new Dictionary<Entity, int>();
        private int m_Count, m_Runs, m_Natural;
        private Entity m_BuiltShown;
        private string m_BuiltArea = "-";
        private int m_BuiltCatalogRevision = int.MinValue;
        private GradeScheme m_BuiltScheme;   // The colors follow the run grading: a change rebuilds
        private float m_NextBackstop;
        private bool m_WasVisible;
        private Entity m_LastHover;
        private int m_HoverSlot = -1;
        private bool m_Truncated;
        private JobHandle m_DrawHandle;

        // Per-load counters and timings (dev tab, dump, the cost line)
        public int Builds, Draws;
        public float LastBuildMs, MaxBuildMs, LastDrawMs, MaxDrawMs;
        private double m_DrawMsSum, m_BuildMsSum;
        private int m_CostDraws;
        private string m_LastBuildWhy = "-";
        private float m_LastWidthScale = 1f;

        private bool m_Armed, m_Disabled, m_ErrorLogged, m_FirstBuildLogged, m_TruncLogged, m_SlowDrawLogged,
            m_SlowBuildLogged, m_CostLogged;
        private static bool s_FirstDrawDone;   // per PROCESS (the JIT of Schedule<PisteDrawJob> is paid once)

        /// <summary>The glade tool or the Quick runs tool is open, or the cat track tool is in Delete mode: the map hides. Their overlays use
        /// the same space and colors, and the map's wider green ring would cover the armed track's red ring.</summary>
        private bool ToolHidesMap => m_GladeTool.IsActive || (m_QuickRuns != null && m_QuickRuns.IsActive) ||
                                     (m_CatGrade != null && m_CatGrade.IsActive && m_CatGrade.DeleteMode);

        private static UnityEngine.Color Rgb(int r, int g, int b, float a) => new UnityEngine.Color(r / 255f, g / 255f, b / 255f, a);

        /// <summary>Dev tab (10 Hz, field reads only).</summary>
        public string StateText()
        {
            bool on = m_Hub != null && m_Hub.PisteMapOn;
            bool visible = m_Armed && !m_Disabled && m_Hub != null && m_Hub.PisteMapVisible && m_GladeTool != null && !ToolHidesMap;
            return $"{(on ? "on" : "off")}, visible {visible}, '{m_BuiltArea}', {m_Runs} run(s), {m_Count} segment(s), draw " +
                   $"{LastDrawMs.ToString("F3", CultureInfo.InvariantCulture)}/{MaxDrawMs.ToString("F3", CultureInfo.InvariantCulture)} ms, " +
                   $"hover slot {m_HoverSlot}";
        }

        /// <summary>The one `piste map:` dump line (called by the hub's DumpToLog after the stats dump). Appends only. Never throws.</summary>
        public void AppendDump(StringBuilder sb)
        {
            try
            {
                bool hubOpen = m_Hub != null && m_Hub.IsOpen;
                bool toggle = m_Hub != null && m_Hub.PisteMapOn;
                bool contractOk = m_Hub != null && m_Hub.UiContractOk;
                bool tree = m_GladeTool != null && ToolHidesMap;
                bool visible = m_Hub != null && m_Hub.PisteMapVisible && !tree;
                Entity shown = m_Hub != null ? m_Hub.ShownSign : Entity.Null;
                string area = m_Hub != null ? m_Hub.AreaLabel(shown) : "-";
                sb.Append("  piste map: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled)
                  .Append(", visible ").Append(visible).Append(" (hub open ").Append(hubOpen).Append(", toggle ").Append(toggle)
                  .Append(", UI contract ok ").Append(contractOk).Append(", tree tool active ").Append(tree).Append("), shown '")
                  .Append(area).Append("' ").Append(shown == Entity.Null ? "null" : shown.Index + ":" + shown.Version)
                  .Append(", runs ").Append(m_Runs).Append(" (natural ").Append(m_Natural).Append("), segments ").Append(m_Count)
                  .Append(" of ").Append(Tuning.MaxSegments).Append(m_Truncated ? ", truncated" : "")
                  .Append(", builds ").Append(Builds).Append(" (last '").Append(m_LastBuildWhy).Append("' ")
                  .Append(LastBuildMs.ToString("F2", CultureInfo.InvariantCulture)).Append(" ms, max ")
                  .Append(MaxBuildMs.ToString("F2", CultureInfo.InvariantCulture)).Append("), draws ").Append(Draws)
                  .Append(" (last ").Append(LastDrawMs.ToString("F3", CultureInfo.InvariantCulture)).Append(" ms, max ")
                  .Append(MaxDrawMs.ToString("F3", CultureInfo.InvariantCulture)).Append("), hover slot ").Append(m_HoverSlot)
                  .Append(", width scale ").Append(m_LastWidthScale.ToString("F2", CultureInfo.InvariantCulture))
                  .Append(" at the pivot (r50: run outline ").Append((Tuning.BaseWidthM * m_LastWidthScale).ToString("F2", CultureInfo.InvariantCulture))
                  .Append(" m, ").Append(m_OutlineSource).Append(")\n");
            }
            catch (Exception e)
            {
                sb.Append("  piste map: DUMP failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
        }


        protected override void OnCreate()
        {
            base.OnCreate();
            m_Hub = World.GetOrCreateSystemManaged<SkiResortHubUISystem>();
            m_Stats = World.GetOrCreateSystemManaged<SkiResortStatsSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_GladeTool = World.GetOrCreateSystemManaged<SkiGladeToolSystem>();
            m_QuickRuns = World.GetOrCreateSystemManaged<QuickRunsToolSystem>();
            m_CatGrade = World.GetOrCreateSystemManaged<CatTrackGradeToolSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Convert = World.GetOrCreateSystemManaged<TrailConvertSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<Game.Simulation.TerrainSystem>();
            m_OutlineQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Prefabs.AreaOutlineSettingsData>());
            m_Segments = new NativeArray<PisteSegment>(Tuning.MaxSegments, Allocator.Persistent);
            try
            {
                // The first job.Schedule of a process otherwise creates the job's reflection data inside the first draw's timing window
                // (SkiRunDrawFeedbackSystem.PrewarmJit, the same call).
                IJobExtensions.EarlyJobInit<PisteDrawJob>();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"{nameof(SkiPisteMapSystem)}: EarlyJobInit<PisteDrawJob> failed ({e.GetType().Name}: {e.Message}) — " +
                             "the first draw pays the job setup instead (logged apart)");
            }
            Mod.Log.Info($"{nameof(SkiPisteMapSystem)} created");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                CompleteDraw();
            }
            catch (Exception e)
            {
                HandleException(e);
            }
            m_Armed = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            try
            {
                CompleteDraw();
            }
            catch (Exception e)
            {
                Mod.Log.Error($"!!! {nameof(SkiPisteMapSystem)} EXCEPTION completing the draw job at load:\n{e}");
            }
            m_Disabled = false;
            m_ErrorLogged = false;
            m_WasVisible = false;
            m_BuiltShown = Entity.Null;
            m_BuiltArea = "-";
            m_BuiltCatalogRevision = int.MinValue;
            m_BuiltConvertRevision = int.MinValue;
            m_PlannedDrawn.Clear();
            m_NextBackstop = 0f;
            m_LastHover = Entity.Null;
            m_HoverSlot = -1;
            m_Count = m_Runs = m_Natural = 0;
            m_SlotOfRun.Clear();
            m_Truncated = false;
            Builds = Draws = 0;
            LastBuildMs = MaxBuildMs = LastDrawMs = MaxDrawMs = 0f;
            m_DrawMsSum = m_BuildMsSum = 0.0;
            m_CostDraws = 0;
            m_LastBuildWhy = "-";
            m_LastWidthScale = 1f;
            m_OutlineSource = "-";
            m_FirstBuildLogged = m_TruncLogged = m_SlowDrawLogged = m_SlowBuildLogged = m_CostLogged = false;
            m_Armed = mode == GameMode.Game;
            if (!m_Armed)
                return;
            SkiLog.Armed("PisteMap", "PisteMap: ARMED — while the hub is open with its Piste map toggle on (and the tree tool off), draws " +
                         "the shown ski area's run outlines on the ground before OverlayRenderSystem (Rendering, every frame, " +
                         "paused included): color by difficulty (flat gray, green, blue, black and double black with a white " +
                         "edge, being rated faint white, cannot be rated amber), every run solid, faint off season (alpha x " +
                         $"{PisteMapRules.OffSeasonAlpha:0.00}), width BaseWidthM={Tuning.BaseWidthM:0} m × the line scale " +
                         $"(r50: {PisteMapRules.TrailBorderFactor:0.##} vanilla district border wide per segment by its camera distance, cat tracks " +
                         $"{Tuning.CatTrackWidthM:0.0} m × at most {Tuning.CatTrackMaxScale:0.0}), the run " +
                         $"under the mouse in the hub's list HoverWidthFactor={Tuning.HoverWidthFactor:0}× wider; outlines cached " +
                         "(rebuilt on a ski-area change, a catalog revision, or every " +
                         $"BackstopS={Tuning.BackstopS:0} s while drawn; at most MaxSegments={Tuning.MaxSegments} segments) and " +
                         "drawn by one Burst job per frame (main thread: GetBuffer + schedule + AddBufferWriter); nothing runs " +
                         "while hidden; cost logged once per load");
            VanillaOutline outline = VanillaOutline.Read(m_OutlineQuery);
            m_OutlineSource = outline.HasCurve ? "vanilla curve" : "fallback curve";
            Mod.Log.Info("PisteMap: line widths from " + outline.Describe() + $" (run outline = {Tuning.BaseWidthM:0} m × line scale)");
        }

        protected override void OnStopRunning()
        {
            try
            {
                CompleteDraw();
            }
            catch (Exception e)
            {
                HandleException(e);
            }
            base.OnStopRunning();
        }

        protected override void OnDestroy()
        {
            try
            {
                CompleteDraw();   // never dispose m_Segments while a draw job may read it
            }
            catch (Exception e)
            {
                Mod.Log.Error($"!!! {nameof(SkiPisteMapSystem)} EXCEPTION completing the draw job in OnDestroy:\n{e}");
            }
            if (m_Segments.IsCreated)
                m_Segments.Dispose();
            base.OnDestroy();
        }


        protected override void OnUpdate()
        {
            if (m_Disabled || !m_Armed)
                return;
            try
            {
                // Guard (per frame while hidden: two bool reads and a return)
                bool visible = m_Hub.PisteMapVisible && !ToolHidesMap;         
                if (!visible)
                {
                    m_WasVisible = false;
                    return;
                }

                float now = UnityEngine.Time.realtimeSinceStartup;
                Entity shown = m_Hub.ShownSign;
                int catalogRevision = m_Catalog.Revision;
                string why = !m_WasVisible ? "shown" : shown != m_BuiltShown ? "ski area changed"
                           : catalogRevision != m_BuiltCatalogRevision ? "runs changed" : m_BuiltScheme != DisplayState.Scheme ? "grading changed"
                           : m_Stats.SummerOf(shown) != m_BuiltSummer ? "season changed"
                           : m_Convert.Revision != m_BuiltConvertRevision ? "conversion changed"
                           : now >= m_NextBackstop ? "backstop" : null;
                m_WasVisible = true;
                if (why != null)
                    Build(shown, catalogRevision, now, why);                               

                Entity hover = m_Hub.HoveredRun;                                              // one compare per frame
                if (hover != m_LastHover)
                {
                    m_LastHover = hover;
                    m_HoverSlot = hover != Entity.Null && m_SlotOfRun.TryGetValue(hover, out int slot) ? slot : -1;
                }
                Draw();                                                                    
            }
            catch (Exception e)
            {
                HandleException(e);
            }
        }


        /// <summary>True while the map is shown and its last build drew this old run as its planned trails: the conversion preview then
        /// leaves the run to the map (one outline per run, never the preview's lines on top of the map's).</summary>
        internal bool DrawsPlanOf(Entity run) => m_WasVisible && m_PlannedDrawn.Contains(run);

        /// <summary>An old run with a conversion plan of trails (a corridor or a network): their outline rings (RunSourceRules.TrailRing,
        /// heights from the terrain) cut into m_PieceA / m_PieceB, at most <paramref name="room"/> pieces. False (nothing added) without
        /// such a plan or without terrain heights: the caller draws the old polygon.</summary>
        private bool PlannedPieces(Entity run, int room, out int pieces)
        {
            pieces = 0;
            if (!m_Convert.TryPlannedTrails(run, out ConvertPlan plan))
                return false;
            Game.Simulation.TerrainHeightData hd = m_Terrain.GetHeightData(true);
            if (!hd.isCreated)
                return false;
            foreach (ConvertTrail t in plan.Trails)
            {
                if (t.Shape == null || t.Shape.Count < 2 || pieces >= room)
                    continue;
                float2[] ring = RunSourceRules.TrailRing(t.Shape);
                if (ring == null || ring.Length < 3)
                    continue;
                m_Ring.Clear();
                for (int k = 0; k < ring.Length; k++)
                    m_Ring.Add(new float3(ring[k].x, Game.Simulation.TerrainUtils.SampleHeight(ref hd, new float3(ring[k].x, 0f, ring[k].y)), ring[k].y));
                pieces += PisteMapRules.SolidRing(m_Ring, room - pieces, m_PieceA, m_PieceB);
            }
            return true;
        }

        private void Build(Entity shown, int catalogRevision, float now, string why)
        {
            CompleteDraw();   // the job must not read m_Segments while we write it
            long t0 = Stopwatch.GetTimestamp();
            m_Count = 0;
            m_BuiltScheme = DisplayState.Scheme;
            m_BuiltSummer = m_Stats.SummerOf(shown);
            float seasonAlpha = PisteMapRules.SeasonAlpha(m_BuiltSummer);
            UnityEngine.Color[] fills = PisteFill, outlines = PisteOutline;
            m_Runs = 0;
            m_Natural = 0;
            m_SlotOfRun.Clear();
            int dropped = 0;
            m_PlannedDrawn.Clear();
            int rows = m_Catalog.RowCount;
            for (int i = 0; i < rows; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                if (row.Gate != shown)
                    continue;   // shown Null = the Not linked entry → the unlinked runs
                if (!EntityManager.Exists(row.Entity))
                    continue;
                m_Ring.Clear();
                m_PieceA.Clear();
                m_PieceB.Clear();
                int room = Tuning.MaxSegments - m_Count;
                int n;
                if (row.IsTrail)
                {
                    // A trail row (T2c): its outline ring and heights from the catalog row (no Node buffer)
                    if (row.OutlineXZ == null || row.OutlineXZ.Length < 2)
                        continue;
                    for (int k = 0; k < row.OutlineXZ.Length; k++)
                        m_Ring.Add(new float3(row.OutlineXZ[k].x, row.OutlineY != null && k < row.OutlineY.Length ? row.OutlineY[k] : 0f,
                            row.OutlineXZ[k].y));
                    n = room <= 0 ? 0 : PisteMapRules.SolidRing(m_Ring, room, m_PieceA, m_PieceB);
                }
                else if (PlannedPieces(row.Entity, room, out n))
                    m_PlannedDrawn.Add(row.Entity);   // an old run with a plan: the trails it becomes
                else
                {
                    if (!EntityManager.TryGetBuffer(row.Entity, isReadOnly: true, out DynamicBuffer<Game.Areas.Node> nodes) || nodes.Length < 2)
                        continue;
                    for (int k = 0; k < nodes.Length; k++)
                        m_Ring.Add(nodes[k].m_Position);
                    n = room <= 0 ? 0 : PisteMapRules.SolidRing(m_Ring, room, m_PieceA, m_PieceB);
                }
                bool natural = PisteMapRules.IsDashed(row.Kind);   // counted for the log; drawn solid like the others (r133)
                if (room <= 0 || n == room)
                    dropped++;   // the cap was reached (an exact fit also counts — harmless, the WARN is once per load)
                if (n == 0)
                    continue;
                int slot = m_Runs++;
                m_SlotOfRun[row.Entity] = slot;
                if (natural)
                    m_Natural++;
                int style = (int)PisteMapRules.StyleOf(row.Band, m_BuiltScheme, row.GradePct);   // European class by the crux
                bool track = row.Features.IsCatTrack;
                UnityEngine.Color fill = track ? CatTrackLine : fills[style], outline = track ? CatTrackLine : outlines[style];
                fill.a *= seasonAlpha;
                outline.a *= seasonAlpha;
                float outlineWidth = track ? 0f : s_OutlineWidth[style];
                float width = track ? Tuning.CatTrackWidthM : Tuning.BaseWidthM;
                float maxScale = track ? Tuning.CatTrackMaxScale : PisteMapRules.MaxWidthScale;
                for (int k = 0; k < n && m_Count < Tuning.MaxSegments; k++)
                {
                    m_Stage[m_Count++] = new PisteSegment
                    {
                        A = m_PieceA[k], B = m_PieceB[k], Width = width, OutlineWidth = outlineWidth, MaxScale = maxScale, Slot = slot,
                        Fill = fill, Outline = outline,
                    };
                }
            }
            if (m_Count > 0)
                NativeArray<PisteSegment>.Copy(m_Stage, m_Segments, m_Count);
            m_BuiltShown = shown;
            m_BuiltCatalogRevision = catalogRevision;
            m_BuiltConvertRevision = m_Convert.Revision;
            m_NextBackstop = now + Tuning.BackstopS;
            m_HoverSlot = m_LastHover != Entity.Null && m_SlotOfRun.TryGetValue(m_LastHover, out int s) ? s : -1;
            m_Truncated = dropped > 0;

            float ms = (float)SkiFrameCost.Ms(t0);
            Builds++;
            LastBuildMs = ms;
            if (ms > MaxBuildMs)
                MaxBuildMs = ms;
            m_BuildMsSum += ms;
            m_LastBuildWhy = why;
            m_BuiltArea = m_Hub.AreaLabel(shown);   // event time (a build), log and dev-tab text
            if (!m_FirstBuildLogged)
            {
                m_FirstBuildLogged = true;
                Mod.Log.Info($"PisteMap [build] first outline build this load: '{m_BuiltArea}' — {m_Runs} run(s) ({m_Natural} " +
                             $"natural), {m_Count} segment(s) in {ms:F2} ms ({why})");
            }
            if (dropped > 0 && !m_TruncLogged)
            {
                m_TruncLogged = true;
                Mod.Log.Warn($"PisteMap [build]: '{m_BuiltArea}' needs more than MaxSegments={Tuning.MaxSegments} segment(s) — " +
                             $"{dropped} run outline(s) cut short, {m_Count} segment(s) kept for {m_Runs} run(s) of {rows} catalog row(s) (warned once per load)");
            }
            if (ms > Tuning.SlowBuildWarnMs && !m_SlowBuildLogged)
            {
                m_SlowBuildLogged = true;
                Mod.Log.Warn($"PisteMap [build]: one outline build took {ms:F2} ms (> {Tuning.SlowBuildWarnMs:0} ms) — " +
                             $"'{m_BuiltArea}', {m_Runs} run(s), {m_Count} segment(s) (once per load)");
            }
        }


        private void Draw()
        {
            if (m_Count == 0 || !m_Segments.IsCreated)
                return;
            // Timed with raw timestamps (no allocation): GetBuffer + schedule + AddBufferWriter only.
            long t0 = Stopwatch.GetTimestamp();
            VanillaOutline outline = VanillaOutline.Read(m_OutlineQuery);
            float zoom = ReadZoom(m_Camera);
            float scale = outline.LineScaleAt(zoom);   // the pivot's: the dump line and a frame with no camera
            m_LastWidthScale = scale;
            float3 camPos = m_Camera.position;
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);   // :603-634
            var job = new PisteDrawJob
            {
                Segments = m_Segments,
                Count = m_Count,
                HoverSlot = m_HoverSlot,
                Outline = outline,
                CameraPos = camPos,
                PerSegment = zoom > 0f && math.all(math.isfinite(camPos)),
                FlatScale = scale,
                HoverWidthFactor = Tuning.HoverWidthFactor,
                Overlay = buffer,
            };
            JobHandle handle = job.Schedule(deps);   // after every earlier overlay writer, ours included
            m_Overlay.AddBufferWriter(handle);       // :636-639. Completed at OverlayRenderSystem.OnUpdate :738-741
            m_DrawHandle = handle;
            float ms = (float)SkiFrameCost.Ms(t0);
            Draws++;
            LastDrawMs = ms;
            if (!s_FirstDrawDone)
            {
                // The first draw of the process pays the one-time JIT of Schedule<PisteDrawJob>. It is reported on its own, kept out of the peak, the
                // mean and the slow-draw WARN.
                s_FirstDrawDone = true;
                Mod.Log.Info($"PisteMap: first overlay draw of this process {ms:F2} ms ({m_Count} segments; one-time first call " +
                             "of the draw-job schedule, kept out of the draw peak; logged once per process)");
                return;
            }
            if (ms > MaxDrawMs)
                MaxDrawMs = ms;
            m_DrawMsSum += ms;
            m_CostDraws++;
            if (ms > Tuning.SlowDrawWarnMs && !m_SlowDrawLogged)
            {
                m_SlowDrawLogged = true;
                Mod.Log.Warn($"PisteMap [cost]: one draw took {ms:F2} ms on the main thread (> {Tuning.SlowDrawWarnMs:0.0} ms) — " +
                             $"{m_Count} segment(s) (once per load)");
            }
            if (!m_CostLogged && Draws >= Tuning.CostLogAfterDraws)
            {
                m_CostLogged = true;
                double mean = m_CostDraws > 0 ? m_DrawMsSum / m_CostDraws : 0.0;
                double buildMean = Builds > 0 ? m_BuildMsSum / Builds : 0.0;
                Mod.Log.Info($"PisteMap [cost] first {Tuning.CostLogAfterDraws} draws this load: main thread mean {mean:F3} ms, max " +
                             $"{MaxDrawMs:F3} ms per draw (GetBuffer + schedule + AddBufferWriter); {Builds} outline build(s), " +
                             $"mean {buildMean:F2} ms, max {MaxBuildMs:F2} ms; last: {m_Count} segment(s) for {m_Runs} run(s)");
            }
        }

        /// <summary>The active camera controller's zoom (IGameCameraController.zoom, Game.Rendering/IGameCameraController.cs:8). It is 0 when
        /// there is none or it is being torn down (width x1).</summary>
        internal static float ReadZoom(CameraUpdateSystem camera)
        {
            try
            {
                IGameCameraController controller = camera.activeCameraController;
                return controller != null ? controller.zoom : 0f;
            }
            catch (Exception)
            {
                return 0f;   // a controller being torn down (the CameraPoint precedent): width × 1
            }
        }

        private void CompleteDraw()
        {
            m_DrawHandle.Complete();
            m_DrawHandle = default;
        }

        private void HandleException(Exception e)
        {
            m_Disabled = true;
            try
            {
                CompleteDraw();
            }
            catch (Exception)
            {
                // already in the failure path. The "!!!" line carries the cause
            }
            if (!m_ErrorLogged)
            {
                m_ErrorLogged = true;
                Mod.Log.Error($"!!! {nameof(SkiPisteMapSystem)} EXCEPTION — the piste map is off until the next game load (the " +
                              $"hub keeps working). Please report this stack:\n{e}");
            }
        }
    }
}
