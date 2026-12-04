// The trail tool (1.1, DECISIONS 691; PLAN-1.1 T2a): draw a trail with a brush stroke, delete one with a right click, undo with Ctrl+Z.
// From the T1 spike S6 (T1-SPIKES): the vanilla TerrainToolSystem driven with our runtime TerraformingPrefab "SkiTrailStroke"
// (m_Target = None). Vanilla gives the cursor, the drag interpolation (GenerateBrushesSystem: one Brush every size x 0.25 m along the drag
// segment, GenerateBrushesSystem.cs:94-117 in 1.7.0f1) and the brush size; with m_Target None GenerateBrushesSystem marks every Brush
// Temp + Cancel (:73-76) and ApplyBrushesSystem has no None case (ApplyBrushesSystem.cs:265-290), so the terrain is never touched. That
// holds only if the prefab's TerraformingData really says None: the T2a game slot measured a raise of up to 92 m along 3 strokes, so
// Activate writes and checks the data itself (see there). The terrain check must pass in game before the tool ships (T2a-REPORT 8). BrushRenderSystem draws the cursor with the prefab's m_BrushMaterial (a null
// material throws in Graphics.DrawMesh), copied from a vanilla TerraformingPrefab.
//   * Draw: while the left button is down, the Brush entities of our prefab are the samples (x, z, size = the full width). On release the
//     samples become a shape (TrailRules.Smooth) and TrailSystem.RequestCreate gets it (fee, money, sign link, name: TrailSystem).
//   * Width: Ctrl + mouse wheel scales the brush (TrailRules.MinWidthM-MaxWidthM). While Ctrl is held a vanilla InputBarrier blocks
//     "Camera / Zoom" (InputManager.CreateActionBarrier, InputBarrier.cs:27-40), so the wheel does not also zoom.
//   * Delete: a right click (press and release within ClickPixels) on a trail deletes it with the refund of m_Paid (TrailSystem).
//   * Undo: Ctrl+Z while the tool is open (raw keyboard like Ctrl + wheel; vanilla 1.7.0f1 has no undo action to clash with).
//   * Readout (TrailTooltipSystem): while drawing, the live shape every LiveEveryFrames (rating band and where the steepest window lies,
//     length, drop, width, fee, skiers a day, winter snow shares, a missing sign); on a hovered trail its rating, refund and name.
//   * Overlay: every trail (spine colored by the local grade band, two edge lines), the hovered one brighter, the stroke while drawing,
//     and the steepest window of the live shape or the hovered trail.
// Entry: the ToggleTrailTool key (Options, no default key) and the dev trigger (TrailDevUISystem). The build-strip tile comes with T5.
// Phase: Rendering, before OverlayRenderSystem (Mod.cs): this frame's overlay buffer, and the Brush entities of this frame exist (the
// BrushRenderSystem draws them in the same phase). The toggle key is polled here too (an InputAction press holds for the whole frame).
// Game mode only. An exception disables the tool until the next load (one "!!!" line).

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
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem : GameSystemBase
    {
        private const string Tag = "Trail tool";
        internal const string StrokePrefabName = "SkiTrailStroke";
        private const float SizeStep = 1.12f;
        private const float DefaultWidthM = 30f;
        private const float HoverMarginM = 2f;
        private const float ClickPixels = 6f;
        private const int LiveEveryFrames = 6;
        private const int RedrawEveryFrames = 120;

        /// <summary>The live readout of the stroke being drawn (null while not drawing or too short).</summary>
        internal sealed class Live
        {
            public TrailShape Shape;
            public TrailProfile Profile;
            public int Fee, SkiersPerDay;
            public bool CanPay, HasGate;
            public float NaturalShare = float.NaN, GunsShare = float.NaN;
            public string Refusal;
        }

        private sealed class Drawn
        {
            public Entity Entity;
            public float3[] Spine, Left, Right;
            public UnityEngine.Color[] Colors;
        }

        private ToolSystem m_ToolSystem;
        private TerrainToolSystem m_TerrainTool;
        private PrefabSystem m_PrefabSystem;
        private OverlayRenderSystem m_Overlay;
        private TerrainSystem m_TerrainSystem;
        private TrailSystem m_Trails;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiSnowLineOverlaySystem m_SnowLine;
        private EntityQuery m_BrushQuery;

        private TerraformingPrefab m_StrokePrefab;
        private Entity m_StrokePrefabEntity;
        private InputBarrier m_ZoomBarrier;
        private ProxyAction m_Toggle;
        private bool m_Game, m_Disabled, m_Drawing, m_WasActive, m_KeyLogged;
        private readonly List<float3> m_Raw = new List<float3>();   // x, z, size
        private int m_RawAtLive = -1, m_Frame, m_DrawnVersion = -1, m_DrawnFrame;
        private float2 m_Cursor;
        private bool m_HasCursor;
        private Vector2 m_RightDownAt;
        private bool m_RightDown;
        private float m_WidthM = DefaultWidthM;
        private readonly List<Drawn> m_Drawn = new List<Drawn>();
        private Entity m_ProfiledHover = Entity.Null;
        private int m_ProfiledVersion = -1;

        /// <summary>The kind and flags the next stroke draws (groomed, no features; the dev trigger sets others until the T6 picker).</summary>
        internal byte Kind = TrailRules.TrailGroomed;
        internal int Flags;

        internal bool Active => m_StrokePrefab != null && m_ToolSystem.activeTool == m_TerrainTool && m_TerrainTool.prefab == m_StrokePrefab;
        internal bool Drawing => m_Drawing;
        internal float WidthM => m_TerrainTool != null && Active ? m_TerrainTool.brushSize : m_WidthM;
        internal Live Current { get; private set; }

        /// <summary>The trail under the cursor (not while drawing) and its profile, refund and name.</summary>
        internal Entity Hover { get; private set; } = Entity.Null;
        internal TrailProfile HoverProfile { get; private set; }
        internal int HoverRefund { get; private set; }
        internal SkiRunName HoverName { get; private set; }
        internal bool HoverHasName { get; private set; }
        internal string HoverCustomName { get; private set; }

        /// <summary>Strokes finished this load (the dev report).</summary>
        internal int Strokes;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_TerrainTool = World.GetOrCreateSystemManaged<TerrainToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SkiSnowLineOverlaySystem>();
            m_BrushQuery = GetEntityQuery(ComponentType.ReadOnly<Brush>(), ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>());
            Mod.Log.Info($"{nameof(TrailStrokeToolSystem)} created (trail tool: brush stroke, right-click delete, Ctrl+Z undo)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            m_Drawing = false;
            m_WasActive = false;
            m_KeyLogged = false;
            m_Raw.Clear();
            m_Drawn.Clear();
            m_DrawnVersion = -1;
            Current = null;
            ClearHover();
            Strokes = 0;
            try
            {
                m_Toggle = Mod.Settings != null ? Mod.Settings.GetAction(SkiResortSettings.ActToggleTrailTool) : null;   // ModSetting.cs:289-292
            }
            catch (Exception)
            {
                m_Toggle = null;
            }
            if (m_Toggle != null)
                m_Toggle.shouldBeEnabled = m_Game;
            if (m_Game)
                Mod.Log.Info($"{Tag}: ARMED — key {SkiResortSettings.ActToggleTrailTool}" +
                             (m_Toggle == null ? " NOT REGISTERED (RegisterKeyBindings missing or failed)" : "") +
                             $"; width {TrailRules.MinWidthM:F0}-{TrailRules.MaxWidthM:F0} m (Ctrl + wheel), trails under " +
                             $"{TrailRules.MinLengthM:F0} m refused, undo {TrailRules.UndoDepth} steps (this session)");
        }

        protected override void OnDestroy()
        {
            m_ZoomBarrier?.Dispose();
            base.OnDestroy();
        }

        // ------------------------------------------------------------------------------------------------------------ activation

        /// <summary>Opens the trail tool (registers the runtime prefab once per session). <paramref name="widthM"/> > 0 sets the width.</summary>
        internal string Activate(float widthM, string source)
        {
            if (!m_Game)
                return "trail tool: not in a game";
            if (m_StrokePrefab == null)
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
                {
                    Mod.Log.Warn($"{Tag}: no vanilla TerraformingPrefab with a brush material found; the tool cannot open");
                    return "trail tool: no vanilla brush material";
                }
                var prefab = ScriptableObject.CreateInstance<TerraformingPrefab>();
                prefab.name = StrokePrefabName;
                prefab.m_Type = TerraformingType.Shift;
                prefab.m_Target = TerraformingTarget.None;   // load-bearing: nothing is ever applied to the terrain (header)
                prefab.m_BrushMaterial = template.m_BrushMaterial;
                if (!m_PrefabSystem.AddPrefab(prefab))
                {
                    Mod.Log.Warn($"{Tag}: PrefabSystem.AddPrefab refused {StrokePrefabName}");
                    return "trail tool: AddPrefab refused";
                }
                m_StrokePrefab = prefab;
                m_StrokePrefabEntity = m_PrefabSystem.GetEntity(prefab);
                // T2a game slot: 3 strokes raised the terrain by up to 92 m along the strokes. Suspected cause (unverified): AddPrefab
                // tags the entity Created, but PrefabInitializeSystem (PrefabUpdate, inside PrefabSystem.OnUpdate at the start of
                // MainLoop) runs TerraformingPrefab.Initialize only on Created entities, and a prefab added later in the frame loses
                // Created at that frame's cleanup (PrepareCleanUpSystem). TerraformingData then keeps its default {Shift, Height = 0}
                // (TerraformingTarget.None is -1), which raises the terrain. So the data is written here, logged, and checked before
                // every activation.
                TerraformingData before = EntityManager.GetComponentData<TerraformingData>(m_StrokePrefabEntity);
                EntityManager.SetComponentData(m_StrokePrefabEntity, new TerraformingData { m_Type = TerraformingType.Shift, m_Target = TerraformingTarget.None });
                Mod.Log.Info($"{Tag}: registered {StrokePrefabName} (TerraformingPrefab, target None, brush material of {template.name}); "
                    + $"TerraformingData before the write: type {before.m_Type}, target {before.m_Target}");
            }
            if (!EntityManager.HasComponent<TerraformingData>(m_StrokePrefabEntity)
                || EntityManager.GetComponentData<TerraformingData>(m_StrokePrefabEntity).m_Target != TerraformingTarget.None)
            {
                Mod.Log.Warn($"{Tag}: {StrokePrefabName} TerraformingData target is not None; the tool stays closed (it would edit the terrain)");
                return "trail tool: REFUSED (terraforming target not None)";
            }
            bool ok = m_ToolSystem.ActivatePrefabTool(m_StrokePrefab);
            m_TerrainTool.brushSize = math.clamp(widthM > 0f ? widthM : m_WidthM, TrailRules.MinWidthM, TrailRules.MaxWidthM);
            Mod.Log.Info($"{Tag} [open] {(ok ? "ok" : "REFUSED")} ({source}), width {m_TerrainTool.brushSize:F0} m");
            return $"trail tool: {(ok ? "open" : "REFUSED")}, width {m_TerrainTool.brushSize:F0} m";
        }

        internal string Deactivate(string source)
        {
            if (Active)
                m_ToolSystem.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            if (m_ZoomBarrier != null)
                m_ZoomBarrier.blocked = false;
            Mod.Log.Info($"{Tag} [close] ({source})");
            return "trail tool: closed";
        }

        // ------------------------------------------------------------------------------------------------------------ update

        protected override void OnUpdate()
        {
            if (!m_Game || m_Disabled)
                return;
            try
            {
                PollToggle();
                if (!Active)
                {
                    if (m_WasActive)
                        Closed();
                    return;
                }
                if (!m_WasActive)
                {
                    m_WasActive = true;
                    m_DrawnVersion = -1;
                }
                m_Frame++;
                m_WidthM = m_TerrainTool.brushSize;
                UpdateInput();
                Draw();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                if (m_ZoomBarrier != null)
                    m_ZoomBarrier.blocked = false;
                Mod.Log.Error($"!!! {nameof(TrailStrokeToolSystem)} EXCEPTION — the trail tool is off until the next load (saved trails are " +
                              $"untouched):\n{e}");
            }
        }

        private void PollToggle()
        {
            ProxyAction a = m_Toggle;
            if (a == null || !a.WasPressedThisFrame())
                return;
            if (!m_KeyLogged)
            {
                m_KeyLogged = true;
                Mod.Log.Info($"{Tag} [keys]: first press of {a.name} this load");
            }
            if (Active)
                Deactivate("key");
            else
                Activate(0f, "key");
        }

        private void Closed()
        {
            m_WasActive = false;
            if (m_ZoomBarrier != null)
                m_ZoomBarrier.blocked = false;
            m_Drawing = false;   // a stroke cut by a tool switch is dropped, never built
            m_Raw.Clear();
            Current = null;
            m_RightDown = false;
            ClearHover();
        }

        private void UpdateInput()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            bool ctrl = keyboard != null && keyboard.ctrlKey.isPressed;
            if (m_ZoomBarrier == null)
                m_ZoomBarrier = InputManager.instance.CreateActionBarrier("Camera", "Zoom", "SkiTrailWidth");
            m_ZoomBarrier.blocked = ctrl;
            if (ctrl && mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel != 0f)
                    m_TerrainTool.brushSize = math.clamp(m_TerrainTool.brushSize * (wheel > 0f ? SizeStep : 1f / SizeStep),
                                                         TrailRules.MinWidthM, TrailRules.MaxWidthM);
            }
            bool overWorld = InputManager.instance.controlOverWorld;
            if (ctrl && keyboard.zKey.wasPressedThisFrame && overWorld && !InputManager.instance.hasInputFieldFocus && !m_Drawing)
                m_Trails.RequestUndo("Ctrl+Z");

            ReadCursor();
            bool down = mouse != null && mouse.leftButton.isPressed && (m_Drawing || overWorld);
            if (down)
            {
                SampleBrushes();
                m_Drawing = true;
                if (m_Raw.Count != m_RawAtLive && m_Frame % LiveEveryFrames == 0)
                    Recompute();
            }
            else if (m_Drawing)
            {
                Finish();
            }

            if (!m_Drawing)
                UpdateHover();

            if (mouse != null)
            {
                if (mouse.rightButton.wasPressedThisFrame && overWorld)
                {
                    m_RightDown = true;
                    m_RightDownAt = mouse.position.ReadValue();
                }
                else if (m_RightDown && mouse.rightButton.wasReleasedThisFrame)
                {
                    m_RightDown = false;
                    bool click = (mouse.position.ReadValue() - m_RightDownAt).magnitude <= ClickPixels;   // a drag turns the camera
                    if (click && !m_Drawing && Hover != Entity.Null)
                        m_Trails.RequestDelete(Hover, "right click");
                }
            }
        }

        /// <summary>The cursor in plan: the Brush of our prefab farthest from the last cursor (vanilla interpolates a drag from the last
        /// point to the new one, GenerateBrushesSystem.cs:94-117; idle, there is one Brush at the cursor).</summary>
        private void ReadCursor()
        {
            using (NativeArray<Brush> brushes = m_BrushQuery.ToComponentDataArray<Brush>(Allocator.Temp))
            {
                float best = -1f;
                float2 at = m_Cursor;
                for (int i = 0; i < brushes.Length; i++)
                {
                    if (brushes[i].m_Tool != m_StrokePrefabEntity)
                        continue;
                    float2 p = brushes[i].m_Position.xz;
                    float d = m_HasCursor ? math.distancesq(p, m_Cursor) : 0f;
                    if (d > best)
                    {
                        best = d;
                        at = p;
                    }
                }
                m_HasCursor = best >= 0f;
                m_Cursor = at;
            }
        }

        private void SampleBrushes()
        {
            using (NativeArray<Brush> brushes = m_BrushQuery.ToComponentDataArray<Brush>(Allocator.Temp))
            {
                for (int i = 0; i < brushes.Length; i++)
                {
                    Brush b = brushes[i];
                    if (b.m_Tool == m_StrokePrefabEntity)
                        TrailRules.AddRaw(m_Raw, b.m_Position.x, b.m_Position.z, b.m_Size);
                }
            }
        }

        private void Finish()
        {
            m_Drawing = false;
            TrailShape shape = TrailRules.Smooth(m_Raw);
            int raw = m_Raw.Count;
            m_Raw.Clear();
            m_RawAtLive = -1;
            Current = null;
            Strokes++;
            if (shape == null)
            {
                m_Trails.RequestCreate(null, Kind, Flags, "stroke " + Strokes + ", " + raw + " samples");   // refused there (REFUSE_SHORT)
                return;
            }
            m_Trails.RequestCreate(shape, Kind, Flags, "stroke " + Strokes + ", " + raw + " samples");
        }

        /// <summary>The live readout of the stroke so far.</summary>
        private void Recompute()
        {
            m_RawAtLive = m_Raw.Count;
            TrailShape shape = TrailRules.Smooth(m_Raw);
            if (shape == null)
            {
                Current = null;
                return;
            }
            var live = new Live { Shape = shape, Refusal = TrailRules.Refusal(shape) };
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            Func<float2, float> height = null;
            if (hd.isCreated)
                height = p => { TerrainHeightData h = hd; return TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y)); };
            live.Profile = TrailRules.Profile(shape, height);
            live.Fee = TrailRules.Fee(Kind, Flags, live.Profile.AreaM2);
            live.CanPay = TrailRules.CanPay(m_Trails.CityMoney, live.Fee);
            live.SkiersPerDay = TrailRules.Capacity(live.Profile.Band, Kind, Flags, live.Profile.AreaM2);
            float[] arc = TrailRules.Arc(shape.Pos);
            float2 mid = TrailRules.PointAt(shape.Pos, arc, arc[arc.Length - 1] * 0.5f);
            live.HasGate = m_Ownership.TryNearestGateEntity(mid, out _, out float d) && d <= SkiRunOwnershipSystem.TetherMeters;
            if (height != null && m_SnowLine.TryWinterLines(out float snow, out float guns))
            {
                TrailRules.SnowShares(shape, height, snow, guns, out float nat, out float g);
                live.NaturalShare = nat;
                live.GunsShare = g;
            }
            Current = live;
        }

        private void UpdateHover()
        {
            Entity best = Entity.Null;
            float bestD = float.MaxValue;
            if (m_HasCursor)
            {
                IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
                for (int i = 0; i < trails.Count; i++)
                {
                    if (TrailRules.Hits(trails[i].Shape, m_Cursor, HoverMarginM, out float d) && d < bestD)
                    {
                        bestD = d;
                        best = trails[i].Entity;
                    }
                }
            }
            if (best == Entity.Null)
            {
                ClearHover();
                return;
            }
            if (best == m_ProfiledHover && m_ProfiledVersion == m_Trails.Version)
                return;
            m_ProfiledHover = best;
            m_ProfiledVersion = m_Trails.Version;
            Hover = best;
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(best);
            HoverRefund = TrailRules.Refund(t.m_Paid);
            HoverProfile = m_Trails.ProfileOf(m_Trails.ShapeOf(best));
            HoverHasName = EntityManager.HasComponent<SkiRunName>(best);
            HoverName = HoverHasName ? EntityManager.GetComponentData<SkiRunName>(best) : default;
            HoverCustomName = World.GetOrCreateSystemManaged<Game.UI.NameSystem>().TryGetCustomName(best, out string custom) ? custom : null;
        }

        private void ClearHover()
        {
            Hover = Entity.Null;
            m_ProfiledHover = Entity.Null;
            m_ProfiledVersion = -1;
            HoverCustomName = null;
        }

        // ------------------------------------------------------------------------------------------------------------ overlay

        private void Draw()
        {
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
            deps.Complete();
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            if (m_DrawnVersion != m_Trails.Version || m_Frame - m_DrawnFrame >= RedrawEveryFrames)
                BuildDrawn(ref hd);
            var edge = new UnityEngine.Color(1f, 1f, 1f, 0.45f);
            var edgeHover = new UnityEngine.Color(1f, 0.35f, 0.25f, 0.95f);
            for (int t = 0; t < m_Drawn.Count; t++)
            {
                Drawn d = m_Drawn[t];
                bool hover = d.Entity == Hover;
                UnityEngine.Color e = hover ? edgeHover : edge;
                for (int i = 1; i < d.Spine.Length; i++)
                {
                    buffer.DrawLine(d.Colors[i], d.Colors[i], 0f, projected, new Line3.Segment(d.Spine[i - 1], d.Spine[i]), hover ? 3.5f : 2.5f, round);
                    buffer.DrawLine(e, e, 0f, projected, new Line3.Segment(d.Left[i - 1], d.Left[i]), hover ? 1.4f : 0.8f, round);
                    buffer.DrawLine(e, e, 0f, projected, new Line3.Segment(d.Right[i - 1], d.Right[i]), hover ? 1.4f : 0.8f, round);
                }
            }
            if (Hover != Entity.Null && !m_Drawing && EntityManager.Exists(Hover) && EntityManager.HasBuffer<SkiTrailPoint>(Hover))
                DrawSteepest(buffer, ref hd, m_Trails.ShapeOf(Hover), HoverProfile);
            if (!m_Drawing)
                return;
            var white = new UnityEngine.Color(1f, 1f, 1f, 0.9f);
            for (int i = 1; i < m_Raw.Count; i++)
                buffer.DrawLine(white, white, 0f, projected,
                    new Line3.Segment(RunAreaEmit.Ground(ref hd, m_Raw[i - 1].xy), RunAreaEmit.Ground(ref hd, m_Raw[i].xy)), 1.2f, round);
            Live live = Current;
            if (live == null)
                return;
            DrawShape(buffer, ref hd, live.Shape, 0.85f);
            DrawSteepest(buffer, ref hd, live.Shape, live.Profile);
        }

        private void BuildDrawn(ref TerrainHeightData hd)
        {
            m_DrawnVersion = m_Trails.Version;
            m_DrawnFrame = m_Frame;
            m_Drawn.Clear();
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            UnityEngine.Color[] colors = SkiRunDrawFeedbackSystem.BandColors;
            for (int t = 0; t < trails.Count; t++)
            {
                TrailShape s = trails[t].Shape;
                var d = new Drawn
                {
                    Entity = trails[t].Entity,
                    Spine = new float3[s.Count],
                    Left = new float3[s.Count],
                    Right = new float3[s.Count],
                    Colors = new UnityEngine.Color[s.Count],
                };
                for (int i = 0; i < s.Count; i++)
                {
                    float2 tan = SpineMath.Tangent(i > 0 ? s.Pos[i - 1] : s.Pos[i], i < s.Count - 1 ? s.Pos[i + 1] : s.Pos[i]);
                    d.Spine[i] = RunAreaEmit.Ground(ref hd, s.Pos[i]);
                    d.Left[i] = RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i], tan, -s.Width[i] * 0.5f));
                    d.Right[i] = RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i], tan, s.Width[i] * 0.5f));
                    if (i > 0)
                    {
                        float run = math.distance(d.Spine[i - 1].xz, d.Spine[i].xz);
                        float grade = run > 0.5f ? math.abs(d.Spine[i - 1].y - d.Spine[i].y) / run : 0f;
                        UnityEngine.Color c = colors[(int)SkiSlopeClassifier.BandOf(grade)];
                        c.a = 0.9f;
                        d.Colors[i] = c;
                    }
                }
                m_Drawn.Add(d);
            }
        }

        private void DrawShape(OverlayRenderSystem.Buffer buffer, ref TerrainHeightData hd, TrailShape s, float alpha)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            var edge = new UnityEngine.Color(1f, 1f, 1f, 0.6f);
            UnityEngine.Color[] colors = SkiRunDrawFeedbackSystem.BandColors;
            for (int i = 1; i < s.Count; i++)
            {
                float3 a = RunAreaEmit.Ground(ref hd, s.Pos[i - 1]);
                float3 b = RunAreaEmit.Ground(ref hd, s.Pos[i]);
                float run = math.distance(a.xz, b.xz);
                float grade = run > 0.5f ? math.abs(a.y - b.y) / run : 0f;
                UnityEngine.Color c = colors[(int)SkiSlopeClassifier.BandOf(grade)];
                c.a = alpha;
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(a, b), 3f, round);
                float2 tan = SpineMath.Tangent(s.Pos[i - 1], s.Pos[i]);
                buffer.DrawLine(edge, edge, 0f, projected, new Line3.Segment(
                    RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i - 1], tan, s.Width[i - 1] * 0.5f)),
                    RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i], tan, s.Width[i] * 0.5f))), 0.8f, round);
                buffer.DrawLine(edge, edge, 0f, projected, new Line3.Segment(
                    RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i - 1], tan, -s.Width[i - 1] * 0.5f)),
                    RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i], tan, -s.Width[i] * 0.5f))), 0.8f, round);
            }
        }

        /// <summary>The steepest window (the rating) as a thick band-colored bar with a white rim between its two ends on the spine.</summary>
        private static void DrawSteepest(OverlayRenderSystem.Buffer buffer, ref TerrainHeightData hd, TrailShape s, TrailProfile p)
        {
            if (s == null || s.Count < 2 || !(p.SteepToM > p.SteepFromM))
                return;
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            UnityEngine.Color c = SkiRunDrawFeedbackSystem.BandColors[(int)p.Band];
            c.a = 1f;
            var rim = new UnityEngine.Color(1f, 1f, 1f, 0.95f);
            float[] arc = TrailRules.Arc(s.Pos);
            const float stepM = 2f;
            float3 prev = RunAreaEmit.Ground(ref hd, TrailRules.PointAt(s.Pos, arc, p.SteepFromM));
            for (float at = p.SteepFromM + stepM; ; at += stepM)
            {
                float d = math.min(at, p.SteepToM);
                float3 next = RunAreaEmit.Ground(ref hd, TrailRules.PointAt(s.Pos, arc, d));
                buffer.DrawLine(rim, rim, 0f, projected, new Line3.Segment(prev, next), 7f, round);
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(prev, next), 5f, round);
                prev = next;
                if (d >= p.SteepToM)
                    break;
            }
        }
    }
}
