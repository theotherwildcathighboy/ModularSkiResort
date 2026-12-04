// The trail tool (1.1, DECISIONS 691; PLAN-1.1 T2a): draw a trail with a brush stroke, delete one with a right click, undo with Ctrl+Z.
// Our own prefab-less ToolBaseSystem (the skeleton of CatTrackGradeToolSystem / LiftLineToolSystem): a terrain raycast for the cursor,
// our samples, our overlay. It never writes the terrain and nothing in its path can: no terrain tool, no terraforming prefab or data, no
// brush entities, no creation definitions (preflight TRAILTERRAIN). History: the T2a build drove the vanilla terrain tool with a runtime
// terraforming prefab whose target was meant to be None; in game 3 strokes raised the terrain by up to 92 m and the next save kept it
// (T2a-REPORT 8). A guard on that path depends on vanilla defaults and initialization order, so the path itself was removed (weekend call,
// T2a-REPORT 3).
//   * Draw: while the left button is down, each frame's move of the terrain hit is sampled every width x 0.25 m (TrailRules.AddSegment,
//     x, z, width). On release the samples become a shape (TrailRules.Smooth) and TrailSystem.RequestCreate gets it (fee, money, sign
//     link, name: TrailSystem).
//   * Width: Ctrl + mouse wheel scales it (TrailRules.MinWidthM-MaxWidthM), also mid-drag. While Ctrl is held a vanilla InputBarrier blocks
//     "Camera / Zoom" (InputManager.CreateActionBarrier, InputBarrier.cs:27-40), so the wheel does not also zoom.
//   * Delete: a right click (press and release within ClickPixels) on a trail deletes it with the refund of m_Paid (TrailSystem).
//   * Undo: Ctrl+Z while the tool is open (raw keyboard like Ctrl + wheel; vanilla 1.7.0f1 has no undo action to clash with).
//   * Readout (TrailTooltipSystem): while drawing, the live shape every LiveEveryFrames (rating band and where the steepest window lies,
//     length, drop, width, fee, skiers a day, winter snow shares, a missing sign); on a hovered trail its rating, refund and name.
//   * Overlay: the cursor ring (the width), every trail (spine colored by the local grade band, two edge lines), the hovered one brighter,
//     the stroke while drawing, and the steepest window of the live shape or the hovered trail.
// Entry: the ToggleTrailTool key (Options, no default key; TrailHotkeySystem, an inactive tool never ticks) and the dev trigger
// (TrailDevUISystem). The build-strip tile comes with T5.
// Phase: ToolUpdate (Mod.cs; ToolSystem runs only the active tool). Game mode only. An exception disables the tool until the next load
// (one "!!!" line).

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
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem : ToolBaseSystem
    {
        private const string Tag = "Trail tool";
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

        private OverlayRenderSystem m_Overlay;
        private TerrainSystem m_TerrainSystem;
        private TrailSystem m_Trails;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiSnowLineOverlaySystem m_SnowLine;

        private InputBarrier m_ZoomBarrier;
        private bool m_Game, m_Disabled, m_Drawing;
        private readonly List<float3> m_Raw = new List<float3>();   // x, z, size
        private int m_RawAtLive = -1, m_Frame, m_DrawnVersion = -1, m_DrawnFrame;
        private float3 m_Hit;
        private bool m_HasCursor;
        private float2 m_Cursor;
        private Vector2 m_RightDownAt;
        private bool m_RightDown;
        private float m_WidthM = DefaultWidthM;
        private readonly List<Drawn> m_Drawn = new List<Drawn>();
        private Entity m_ProfiledHover = Entity.Null;
        private int m_ProfiledVersion = -1;

        /// <summary>The kind and flags the next stroke draws (groomed, no features; the dev trigger sets others until the T6 picker).</summary>
        internal byte Kind = TrailRules.TrailGroomed;
        internal int Flags;

        public override string toolID => "SkiResort Trail Tool";
        internal bool Active => m_ToolSystem != null && m_ToolSystem.activeTool == this;
        internal bool Drawing => m_Drawing;
        internal float WidthM => m_WidthM;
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
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SkiSnowLineOverlaySystem>();
            Mod.Log.Info($"{nameof(TrailStrokeToolSystem)} created (trail tool: own ToolBaseSystem, terrain raycast only; brush stroke, right-click " +
                         "delete, Ctrl+Z undo)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            Closed();
            m_Drawn.Clear();
            m_DrawnVersion = -1;
            Strokes = 0;
            if (m_Game)
                Mod.Log.Info($"{Tag}: ARMED; width {TrailRules.MinWidthM:F0}-{TrailRules.MaxWidthM:F0} m (Ctrl + wheel), trails under " +
                             $"{TrailRules.MinLengthM:F0} m refused, undo {TrailRules.UndoDepth} steps (this session); the tool never writes " +
                             "the terrain (own tool, raycast only)");
        }

        protected override void OnDestroy()
        {
            m_ZoomBarrier?.Dispose();
            base.OnDestroy();
        }

        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = TypeMask.Terrain;
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            applyMode = ApplyMode.None;
            Closed();
            m_DrawnVersion = -1;
        }

        protected override void OnStopRunning()
        {
            Closed();   // a stroke cut by a tool switch is dropped, never built
            base.OnStopRunning();
        }

        // ------------------------------------------------------------------------------------------------------------ activation

        /// <summary>Opens the trail tool. <paramref name="widthM"/> > 0 sets the width.</summary>
        internal string Activate(float widthM, string source)
        {
            if (!m_Game)
                return "trail tool: not in a game";
            if (m_Disabled)
                return "trail tool: disabled after an exception until the next load";
            if (widthM > 0f)
                m_WidthM = math.clamp(widthM, TrailRules.MinWidthM, TrailRules.MaxWidthM);
            if (!Active)
                m_ToolSystem.activeTool = this;
            bool ok = Active;
            Mod.Log.Info($"{Tag} [open] {(ok ? "ok" : "REFUSED")} ({source}), width {m_WidthM:F0} m");
            return $"trail tool: {(ok ? "open" : "REFUSED")}, width {m_WidthM:F0} m";
        }

        internal string Deactivate(string source)
        {
            if (Active)
                m_ToolSystem.activeTool = m_DefaultToolSystem;
            if (m_ZoomBarrier != null)
                m_ZoomBarrier.blocked = false;
            Mod.Log.Info($"{Tag} [close] ({source})");
            return "trail tool: closed";
        }

        /// <summary>The toggle key (TrailHotkeySystem): opens or closes the tool.</summary>
        internal void Toggle(string source)
        {
            if (Active)
                Deactivate(source);
            else
                Activate(0f, source);
        }

        // ------------------------------------------------------------------------------------------------------------ update

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            applyMode = ApplyMode.None;   // nothing to apply: the tool emits no definitions; TrailSystem builds the entities
            if (!m_Game || m_Disabled)
                return inputDeps;
            try
            {
                m_Frame++;
                UpdateInput();
                Draw();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                if (m_ZoomBarrier != null)
                    m_ZoomBarrier.blocked = false;
                Mod.Log.Error($"!!! {nameof(TrailStrokeToolSystem)} EXCEPTION, the trail tool is off until the next load (saved trails are " +
                              $"untouched):\n{e}");
                try { Deactivate("exception"); } catch (Exception) { /* logged above */ }
            }
            return inputDeps;
        }

        private void Closed()
        {
            if (m_ZoomBarrier != null)
                m_ZoomBarrier.blocked = false;
            m_Drawing = false;
            m_Raw.Clear();
            m_RawAtLive = -1;
            Current = null;
            m_RightDown = false;
            m_HasCursor = false;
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
                    m_WidthM = math.clamp(m_WidthM * (wheel > 0f ? SizeStep : 1f / SizeStep), TrailRules.MinWidthM, TrailRules.MaxWidthM);
            }
            bool overWorld = InputManager.instance.controlOverWorld;
            if (applyAction != null && applyAction.shouldBeEnabled != overWorld)
                applyAction.shouldBeEnabled = overWorld;   // the left button belongs to the tool over the world (no vanilla click-through)
            if (ctrl && keyboard.zKey.wasPressedThisFrame && overWorld && !InputManager.instance.hasInputFieldFocus && !m_Drawing)
                m_Trails.RequestUndo("Ctrl+Z");

            float2 last = m_Cursor;
            bool hadCursor = m_HasCursor;
            ReadCursor();
            bool down = mouse != null && mouse.leftButton.isPressed && (m_Drawing || overWorld);
            if (down)
            {
                if (m_HasCursor)
                    TrailRules.AddSegment(m_Raw, m_Drawing && hadCursor ? last : m_Cursor, m_Cursor, m_WidthM);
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

        /// <summary>The cursor in plan: this frame's terrain raycast hit (ToolRaycastSystem, Terrain only). No hit (off the map, over
        /// the UI): no cursor ring and no sample; the next hit continues the stroke from its last sample.</summary>
        private void ReadCursor()
        {
            if (GetRaycastResult(out Entity _, out RaycastHit hit) && math.all(math.isfinite(hit.m_HitPosition)))
            {
                m_Hit = hit.m_HitPosition;
                m_Cursor = m_Hit.xz;
                m_HasCursor = true;
                return;
            }
            m_HasCursor = false;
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
            if (m_HasCursor)
            {
                // The cursor: a ring of the trail width (our stand-in for the vanilla brush outline).
                var ring = new UnityEngine.Color(1f, 1f, 1f, m_Drawing ? 0.9f : 0.6f);
                buffer.DrawCircle(ring, new UnityEngine.Color(1f, 1f, 1f, 0.06f), math.clamp(m_WidthM * 0.02f, 0.4f, 3f), projected,
                                  new float2(0f, 1f), m_Hit, m_WidthM);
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
