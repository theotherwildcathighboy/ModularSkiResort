#if SKI_DEV
// T1 spikes S6 + S3 (PLAN-1.1 T1 block), the per-frame half. Dev builds only (SKI_DEV), never ships. Commands: TrailSpikeUISystem.
// S6 stroke tool skeleton: the vanilla TerrainToolSystem driven with our own runtime TerraformingPrefab "SkiTrailStrokeProbe"
// (m_Target = None). Vanilla gives the cursor, the drag interpolation (GenerateBrushesSystem: one Brush every size x 0.25 m along the drag
// segment, GenerateBrushesSystem.cs:94-117 in 1.7.0f1) and the brush size knob; with m_Target None GenerateBrushesSystem marks every Brush
// Temp + Cancel (:73-76) and ApplyBrushesSystem's switch has no None case (ApplyBrushesSystem.cs:265-290), so the terrain is never touched.
// BrushRenderSystem draws the cursor with the prefab's m_BrushMaterial (:121-124: a null material would throw in Graphics.DrawMesh), so we
// copy it from a vanilla TerraformingPrefab, and its PreviewHeight call is an empty method (TerrainSystem.cs:4145-4147).
// This system reads the Brush entities while the left button is down, keeps raw samples (position + size), and on release smooths them
// into a spine (TrailStrokeSpine) with a half-width per point and a grade profile. Ctrl + wheel changes the size; while Ctrl is held a
// vanilla InputBarrier blocks the "Camera / Zoom" action (InputManager.CreateActionBarrier, InputBarrier.cs:27-40) so the wheel does not
// also zoom. Overlay: the raw samples while drawing, then the smoothed spine colored by the local 30 m grade band, with its two edges.
// S3 ribbon: holds the TrailRibbonSpike and its options; TrailSpikeUISystem builds it.
// Phase: Rendering, before OverlayRenderSystem (the overlay buffer of this frame; the Brush entities of this frame exist by then:
// BrushRenderSystem draws them in the same phase).
// Logs: one line per finished stroke, per size change burst summary at release; an exception disables the system until the next load.

using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Input;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    /// <summary>A smoothed stroke: points every PointStepM of arc, half-width per point, and the grade profile (pure data).</summary>
    internal sealed class TrailStrokeSpine
    {
        public float2[] Points;
        public float[] HalfWidth;
        public float LengthM, DropM, MeanGrade, MaxGrade30;
        public SlopeBand Band;
        public int RawSamples;
        public float MinSizeM, MaxSizeM;
        public string Describe() =>
            $"{Points.Length} points over {LengthM:F0} m from {RawSamples} raw samples, width {MinSizeM:F0}-{MaxSizeM:F0} m, drop {DropM:F0} m, " +
            $"mean grade {MeanGrade:P0}, steepest 30 m {MaxGrade30:P0} = {Band}";
    }

    public sealed partial class TrailSpikeSystem : GameSystemBase
    {
        internal const string StrokePrefabName = "SkiTrailStrokeProbe";
        internal const float RawMinStepM = 0.5f;
        internal const float SmoothStepM = 2f;
        internal const float PointStepM = 10f;
        internal const float GradeWindowM = 30f;
        internal const float MinSizeM = 6f, MaxSizeM = 400f;
        internal const float SizeStep = 1.12f;

        private ToolSystem m_ToolSystem;
        private TerrainToolSystem m_TerrainTool;
        private PrefabSystem m_PrefabSystem;
        private OverlayRenderSystem m_Overlay;
        private TerrainSystem m_TerrainSystem;
        private EntityQuery m_BrushQuery;

        internal TerraformingPrefab StrokePrefab;
        private Entity m_StrokePrefabEntity;
        private InputBarrier m_ZoomBarrier;
        private bool m_Disabled, m_Drawing;
        private readonly List<float3> m_Raw = new List<float3>();     // x, z, size
        private int m_SizeChanges, m_ZoomBlockedFrames, m_WheelWhileBlocked;
        internal TrailStrokeSpine LastStroke;
        internal int StrokesFinished;
        internal string LastStrokeLog = "none";

        // S3 ribbon state (built by TrailSpikeUISystem)
        internal readonly TrailRibbonSpike Ribbon = new TrailRibbonSpike();
        internal readonly TrailRibbonSpike.Options RibbonOptions = new TrailRibbonSpike.Options();

        internal bool StrokeActive => StrokePrefab != null && m_ToolSystem.activeTool == m_TerrainTool && m_TerrainTool.prefab == StrokePrefab;
        internal float BrushSize => m_TerrainTool != null ? m_TerrainTool.brushSize : 0f;
        internal string InputStats => $"size changes {m_SizeChanges}, frames with the zoom blocked {m_ZoomBlockedFrames}, " +
                                      $"wheel notches while blocked {m_WheelWhileBlocked}";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_TerrainTool = World.GetOrCreateSystemManaged<TerrainToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_BrushQuery = GetEntityQuery(ComponentType.ReadOnly<Brush>(), ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>());
            Mod.Log.Info($"{nameof(TrailSpikeSystem)} created (T1 spikes, dev build only)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Disabled = false;
            m_Drawing = false;
            m_Raw.Clear();
            Ribbon.Dispose();
        }

        protected override void OnDestroy()
        {
            Ribbon.Dispose();
            m_ZoomBarrier?.Dispose();
            base.OnDestroy();
        }

        /// <summary>Registers the runtime prefab once per session and activates the vanilla terrain tool with it.</summary>
        internal string ActivateStroke(float size)
        {
            if (StrokePrefab == null)
            {
                TerraformingPrefab template = null;
                using (EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<TerraformingData>(), ComponentType.ReadOnly<PrefabData>()))
                using (NativeArray<Entity> tools = q.ToEntityArray(Allocator.Temp))
                {
                    for (int i = 0; i < tools.Length; i++)
                    {
                        if (m_PrefabSystem.TryGetPrefab(tools[i], out TerraformingPrefab tp) && tp.m_BrushMaterial != null)
                        {
                            template = tp;
                            if (tp.m_Target == TerraformingTarget.Material)
                                break;
                        }
                    }
                }
                if (template == null)
                    return "stroke: no vanilla TerraformingPrefab with a brush material found";
                var prefab = ScriptableObject.CreateInstance<TerraformingPrefab>();
                prefab.name = StrokePrefabName;
                prefab.m_Type = TerraformingType.Shift;
                prefab.m_Target = TerraformingTarget.None;
                prefab.m_BrushMaterial = template.m_BrushMaterial;
                if (!m_PrefabSystem.AddPrefab(prefab))
                    return "stroke: PrefabSystem.AddPrefab refused " + StrokePrefabName;
                StrokePrefab = prefab;
                m_StrokePrefabEntity = m_PrefabSystem.GetEntity(prefab);
                Mod.Log.Info($"Trail spike [stroke]: registered {StrokePrefabName} (TerraformingPrefab, Shift, target None, brush material of " +
                             $"{template.name})");
            }
            bool ok = m_ToolSystem.ActivatePrefabTool(StrokePrefab);
            if (size > 0f)
                m_TerrainTool.brushSize = math.clamp(size, MinSizeM, MaxSizeM);
            return $"stroke: ActivatePrefabTool {(ok ? "ok" : "REFUSED")}, active tool {m_ToolSystem.activeTool?.toolID}, size {m_TerrainTool.brushSize:F0} m";
        }

        internal string DeactivateStroke()
        {
            if (StrokeActive)
                m_ToolSystem.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            if (m_ZoomBarrier != null)
                m_ZoomBarrier.blocked = false;
            return "stroke: default tool";
        }

        protected override void OnUpdate()
        {
            if (m_Disabled)
                return;
            try
            {
                UpdateStroke();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                if (m_ZoomBarrier != null)
                    m_ZoomBarrier.blocked = false;
                Mod.Log.Error($"!!! Trail spike [stroke]: {e.GetType().Name}: {e.Message} — disabled until the next load\n{e.StackTrace}");
            }
        }

        private void UpdateStroke()
        {
            if (!StrokeActive)
            {
                if (m_ZoomBarrier != null)
                    m_ZoomBarrier.blocked = false;
                if (m_Drawing)
                    Finish();
                if (LastStroke != null && m_ToolSystem.activeTool == m_TerrainTool)
                    return;
                return;
            }
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            bool ctrl = keyboard != null && keyboard.ctrlKey.isPressed;
            if (m_ZoomBarrier == null)
                m_ZoomBarrier = InputManager.instance.CreateActionBarrier("Camera", "Zoom", "SkiTrailStrokeSize");
            m_ZoomBarrier.blocked = ctrl;
            if (ctrl)
            {
                m_ZoomBlockedFrames++;
                float wheel = mouse != null ? mouse.scroll.ReadValue().y : 0f;
                if (wheel != 0f)
                {
                    m_WheelWhileBlocked++;
                    float size = m_TerrainTool.brushSize * (wheel > 0f ? SizeStep : 1f / SizeStep);
                    m_TerrainTool.brushSize = math.clamp(size, MinSizeM, MaxSizeM);
                    m_SizeChanges++;
                }
            }

            bool down = mouse != null && mouse.leftButton.isPressed && !InputManager.instance.mouseOverUI;
            if (down)
            {
                using (NativeArray<Brush> brushes = m_BrushQuery.ToComponentDataArray<Brush>(Allocator.Temp))
                {
                    for (int i = 0; i < brushes.Length; i++)
                    {
                        Brush b = brushes[i];
                        if (b.m_Tool != m_StrokePrefabEntity)
                            continue;
                        var s = new float3(b.m_Position.x, b.m_Size, b.m_Position.z);
                        if (m_Raw.Count == 0 || math.distance(m_Raw[m_Raw.Count - 1].xz, s.xz) >= RawMinStepM)
                            m_Raw.Add(new float3(s.x, s.z, s.y));
                    }
                }
                m_Drawing = true;
            }
            else if (m_Drawing)
            {
                Finish();
            }
            Draw();
        }

        private void Finish()
        {
            m_Drawing = false;
            TerrainHeightData hd = m_TerrainSystem.GetHeightData(true);
            TrailStrokeSpine spine = Smooth(m_Raw, ref hd);
            m_Raw.Clear();
            if (spine == null)
            {
                LastStrokeLog = "stroke too short (under 2 smoothed points)";
                Mod.Log.Info("Trail spike [stroke]: " + LastStrokeLog);
                return;
            }
            LastStroke = spine;
            StrokesFinished++;
            LastStrokeLog = spine.Describe() + "; " + InputStats;
            Mod.Log.Info($"Trail spike [stroke]: stroke {StrokesFinished} finished: {LastStrokeLog}");
        }

        /// <summary>Raw samples (x, z, size) to a spine: resample every SmoothStepM, moving average over about half the mean width (3 passes,
        /// ends fixed), then points every PointStepM with the averaged half-width and the grade profile. Null when too short.</summary>
        internal static TrailStrokeSpine Smooth(List<float3> raw, ref TerrainHeightData hd)
        {
            if (raw.Count < 2)
                return null;
            var arc = new float[raw.Count];
            for (int i = 1; i < raw.Count; i++)
                arc[i] = arc[i - 1] + math.distance(raw[i - 1].xy, raw[i].xy);
            float len = arc[arc.Length - 1];
            if (len < SmoothStepM * 2f)
                return null;
            int m = (int)math.ceil(len / SmoothStepM) + 1;
            var pos = new float2[m];
            var size = new float[m];
            int seg = 0;
            float minS = float.MaxValue, maxS = 0f;
            for (int k = 0; k < m; k++)
            {
                float at = math.min(len, k * SmoothStepM);
                while (seg < raw.Count - 2 && arc[seg + 1] < at)
                    seg++;
                float f = math.saturate((at - arc[seg]) / math.max(1e-4f, arc[seg + 1] - arc[seg]));
                pos[k] = math.lerp(raw[seg].xy, raw[seg + 1].xy, f);
                size[k] = math.lerp(raw[seg].z, raw[seg + 1].z, f);
                minS = math.min(minS, size[k]);
                maxS = math.max(maxS, size[k]);
            }
            float meanSize = 0f;
            for (int k = 0; k < m; k++)
                meanSize += size[k];
            meanSize /= m;
            int half = math.max(1, (int)math.round(math.clamp(meanSize * 0.5f, 4f, 24f) / SmoothStepM / 2f));
            for (int pass = 0; pass < 3; pass++)
            {
                var np = new float2[m];
                var ns = new float[m];
                for (int k = 0; k < m; k++)
                {
                    if (k == 0 || k == m - 1)
                    {
                        np[k] = pos[k];
                        ns[k] = size[k];
                        continue;
                    }
                    int a = math.max(0, k - half), b = math.min(m - 1, k + half);
                    float2 sp = 0f;
                    float ss = 0f;
                    for (int j = a; j <= b; j++)
                    {
                        sp += pos[j];
                        ss += size[j];
                    }
                    np[k] = sp / (b - a + 1);
                    ns[k] = ss / (b - a + 1);
                }
                pos = np;
                size = ns;
            }
            // heights and the 30 m grade window on the smoothed samples
            var h = new float[m];
            var s = new float[m];
            for (int k = 0; k < m; k++)
            {
                h[k] = hd.isCreated ? TerrainUtils.SampleHeight(ref hd, new float3(pos[k].x, 0f, pos[k].y)) : 0f;
                if (k > 0)
                    s[k] = s[k - 1] + math.distance(pos[k - 1], pos[k]);
            }
            float total = s[m - 1];
            float maxGrade = 0f;
            int w = math.max(1, (int)math.round(GradeWindowM / SmoothStepM / 2f));
            for (int k = 0; k < m; k++)
            {
                int a = math.max(0, k - w), b = math.min(m - 1, k + w);
                float run = s[b] - s[a];
                if (run > 1f)
                    maxGrade = math.max(maxGrade, math.abs(h[a] - h[b]) / run);
            }
            int pc = math.max(2, (int)math.ceil(total / PointStepM) + 1);
            var pts = new float2[pc];
            var hw = new float[pc];
            int at2 = 0;
            for (int k = 0; k < pc; k++)
            {
                float target = math.min(total, k * total / (pc - 1));
                while (at2 < m - 2 && s[at2 + 1] < target)
                    at2++;
                float f = math.saturate((target - s[at2]) / math.max(1e-4f, s[at2 + 1] - s[at2]));
                pts[k] = math.lerp(pos[at2], pos[at2 + 1], f);
                hw[k] = math.lerp(size[at2], size[at2 + 1], f) * 0.5f;
            }
            float drop = h[0] - h[m - 1];
            return new TrailStrokeSpine
            {
                Points = pts,
                HalfWidth = hw,
                LengthM = total,
                DropM = drop,
                MeanGrade = total > 1f ? math.abs(drop) / total : 0f,
                MaxGrade30 = maxGrade,
                Band = SkiSlopeClassifier.BandOf(maxGrade),
                RawSamples = raw.Count,
                MinSizeM = minS,
                MaxSizeM = maxS,
            };
        }

        private void Draw()
        {
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
            deps.Complete();
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            if (m_Drawing)
            {
                var white = new UnityEngine.Color(1f, 1f, 1f, 0.9f);
                for (int i = 1; i < m_Raw.Count; i++)
                    buffer.DrawLine(white, white, 0f, projected,
                        new Line3.Segment(RunAreaEmit.Ground(ref hd, m_Raw[i - 1].xy), RunAreaEmit.Ground(ref hd, m_Raw[i].xy)), 1.2f, round);
                return;
            }
            TrailStrokeSpine sp = LastStroke;
            if (sp == null)
                return;
            UnityEngine.Color[] colors = SkiRunDrawFeedbackSystem.BandColors;
            var edge = new UnityEngine.Color(1f, 1f, 1f, 0.6f);
            for (int i = 1; i < sp.Points.Length; i++)
            {
                float3 a = RunAreaEmit.Ground(ref hd, sp.Points[i - 1]);
                float3 b = RunAreaEmit.Ground(ref hd, sp.Points[i]);
                float run = math.distance(a.xz, b.xz);
                float grade = run > 0.5f ? math.abs(a.y - b.y) / run : 0f;
                UnityEngine.Color c = colors[(int)SkiSlopeClassifier.BandOf(grade)];
                c.a = 0.95f;
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(a, b), 3f, round);
                float2 t = math.normalizesafe(sp.Points[i] - sp.Points[i - 1]);
                float2 r = new float2(t.y, -t.x);
                buffer.DrawLine(edge, edge, 0f, projected, new Line3.Segment(
                    RunAreaEmit.Ground(ref hd, sp.Points[i - 1] + r * sp.HalfWidth[i - 1]),
                    RunAreaEmit.Ground(ref hd, sp.Points[i] + r * sp.HalfWidth[i])), 0.8f, round);
                buffer.DrawLine(edge, edge, 0f, projected, new Line3.Segment(
                    RunAreaEmit.Ground(ref hd, sp.Points[i - 1] - r * sp.HalfWidth[i - 1]),
                    RunAreaEmit.Ground(ref hd, sp.Points[i] - r * sp.HalfWidth[i])), 0.8f, round);
            }
        }
    }
}
#endif
