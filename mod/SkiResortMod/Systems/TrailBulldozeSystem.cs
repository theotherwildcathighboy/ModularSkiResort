// The game's bulldozer on our trails. It cannot pick them (its raycast knows objects, nets, lots and surfaces, BulldozeToolSystem.cs:1458-1507),
// so this system does it: while the bulldozer is in hand and has nothing of its own under the cursor, the trail there shows in red, and a click
// deletes it through TrailSystem (refund, undo step). Ctrl+Z takes back what the bulldozer deleted since the player picked it up.
// Runs every frame at ToolUpdate. Its terrain point comes from an own RaycastSystem input (one frame old), so the bulldozer's stays as it is.
// Tooltip: TrailTooltipSystem.Bulldoze.cs. Click rule: TrailBulldozeClick (TrailPressRules.cs). Engine notes: EngineNotes/TrailStrokeToolSystem.md

using System;
using System.Collections.Generic;
using Colossal.Mathematics;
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
using UnityEngine.Scripting;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailBulldozeSystem : GameSystemBase
    {
        private const string Tag = "Trail bulldozer";

        private ToolSystem m_ToolSystem;
        private BulldozeToolSystem m_Bulldozer;
        private ToolRaycastSystem m_ToolRaycast;
        private RaycastSystem m_Raycast;
        private CameraUpdateSystem m_Camera;
        private OverlayRenderSystem m_Overlay;
        private TerrainSystem m_Terrain;
        private TrailSystem m_Trails;
        private EntityQuery m_RenderingSettings;
        private readonly object m_Context = new object();   // our own RaycastSystem input (RaycastSystem.cs:770-803)
        private bool m_Queued, m_Game, m_InHand;
        private readonly List<TrailBox> m_Boxes = new List<TrailBox>();   // one per trail, of m_BoxesVersion: only a trail near the cursor is measured
        private int m_BoxesVersion = -1;
        private TrailBulldozeClick m_Click;
        private UnityEngine.Vector2 m_PressAt;
        private int m_Floor;   // the undo serial when the bulldozer was picked up
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        // the red outline of the trail under the cursor, on the ground
        private readonly List<float3[]> m_Lines = new List<float3[]>();
        private Entity m_LinesOf = Entity.Null;
        private int m_LinesVersion = -1;

        /// <summary>The bulldozer is in hand and above ground.</summary>
        internal bool Active { get; private set; }
        /// <summary>The trail a click deletes now, else Null.</summary>
        internal Entity Hover { get; private set; } = Entity.Null;
        /// <summary>A click deleted a trail in this frame or the one before. The bulldozer's own click on a converted old run under that trail is then
        /// no refusal to tell the player about (TrailConvertSystem.Guard).</summary>
        internal bool JustDeleted => UnityEngine.Time.frameCount - m_DeletedFrame <= 1;
        private int m_DeletedFrame = -100;

        /// <summary>The bulldozer deleted a trail since the player picked it up, and Ctrl+Z brings it back.</summary>
        internal bool CanUndo => Active && m_Trails.UndoTop > m_Floor;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_Bulldozer = World.GetOrCreateSystemManaged<BulldozeToolSystem>();
            m_ToolRaycast = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            m_Raycast = World.GetOrCreateSystemManaged<RaycastSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_RenderingSettings = GetEntityQuery(ComponentType.ReadOnly<RenderingSettingsData>());
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode == GameMode.Game;
            m_Error = default;
            Drop();
            if (m_Game)
                SkiLog.Armed(Tag, $"{Tag}: ARMED; with the bulldozer in hand a click on a trail deletes it (refund, Ctrl+Z)");
        }

        [Preserve]
        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailBulldozeSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game || m_Error.Tripped || m_ToolSystem.activeTool != m_Bulldozer)
            {
                m_InHand = false;
                if (Active)
                    Drop();
                return;
            }
            if (!m_InHand)
            {
                m_InHand = true;
                m_Floor = m_Trails.UndoSerial;   // underground and back keeps it: the bulldozer never left the hand
            }
            if (m_Bulldozer.underground || !ToolInput())
            {
                if (Active)
                    Drop();
                return;
            }
            try
            {
                Active = true;
                Entity hover = HoveredTrail();
                Hover = hover;
                Input(hover);
                if (Hover != Entity.Null)
                    Draw(Hover);
            }
            catch (Exception e)
            {
                Drop();
                m_Error.Fail(nameof(TrailBulldozeSystem), " — the bulldozer leaves trails alone until the next game load", e);
            }
        }

        /// <summary>The mouse works the tools now: not in photo mode, which blocks the game's Tool actions (PhotoModeUISystem.cs:158, ProxyActionMap.cs:130-143), and not with a
        /// gamepad, whose button this system does not read.</summary>
        private static bool ToolInput()
        {
            InputManager input = InputManager.instance;
            if (input == null || !input.isKeyboardAndMouseControlSchemeActive)
                return false;
            ProxyActionMap map = input.FindActionMap(InputManager.kToolMap);
            return map != null && map.enabled;
        }

        private void Drop()
        {
            Active = false;
            Hover = Entity.Null;
            m_Queued = false;
            m_Click = default;
            m_LinesOf = Entity.Null;
            m_Lines.Clear();
        }

        /// <summary>The trail at the cursor. Anything the bulldozer itself would take (a tree, a building, a lift) wins over the trail under it. A
        /// converted old run is no such thing: its trails lie on it, and TrailConvertSystem.Guard takes the bulldozer's delete of it back.</summary>
        private Entity HoveredTrail()
        {
            bool has = TerrainPoint(out float2 at);
            if (!has || !InputManager.instance.controlOverWorld ||
                (m_ToolRaycast.GetRaycastResult(out RaycastResult hit) && !EntityManager.HasComponent<SkiConverted>(hit.m_Owner)))
                return Entity.Null;
            Entity best = Entity.Null, bowl = Entity.Null;
            float bestD = float.MaxValue;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            if (m_BoxesVersion != m_Trails.Version || m_Boxes.Count != trails.Count)
            {
                m_BoxesVersion = m_Trails.Version;
                m_Boxes.Clear();
                for (int i = 0; i < trails.Count; i++)
                    m_Boxes.Add(TrailBox.Of(trails[i].Shape));
            }
            for (int i = 0; i < trails.Count; i++)
            {
                if (trails[i].Trail.m_Kind == TrailRules.TrailBowl)
                {
                    TrailSystem.BowlInfo info = bowl == Entity.Null ? m_Trails.InfoOf(trails[i].Entity) : null;
                    if (info != null && CoverageRules.Hits(info.Mask, at))
                        bowl = trails[i].Entity;   // under any trail that crosses it, as in the trail tool
                    continue;
                }
                TrailBox box = m_Boxes[i];
                float reach = box.MaxWidthM * 0.5f;
                if (!(math.all(at >= box.Box.xy - reach) && math.all(at <= box.Box.zw + reach)))
                    continue;
                if (TrailRules.Hits(trails[i].Shape, at, 0f, out float d) && d < bestD)
                {
                    bestD = d;
                    best = trails[i].Entity;
                }
            }
            return best != Entity.Null ? best : bowl;
        }

        /// <summary>Last frame's terrain point under the cursor, and the raycast for the next frame.</summary>
        private bool TerrainPoint(out float2 at)
        {
            at = default;
            bool has = false;
            if (m_Queued)
            {
                NativeArray<RaycastResult> results = m_Raycast.GetResult(m_Context);
                if (results.Length > 0 && results[0].m_Owner != Entity.Null && math.all(math.isfinite(results[0].m_Hit.m_HitPosition)))
                {
                    at = results[0].m_Hit.m_HitPosition.xz;
                    has = true;
                }
            }
            m_Queued = false;
            if (m_Camera.TryGetViewer(out Viewer viewer) && viewer.camera != null)
            {
                m_Raycast.AddInput(m_Context, new RaycastInput { m_Line = ToolRaycastSystem.CalculateRaycastLine(viewer.camera), m_TypeMask = TypeMask.Terrain });
                m_Queued = true;
            }
            return has;
        }

        private void Input(Entity hover)
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                    hover = Entity.Null;   // a right click during the press calls it off
                bool pressed = mouse.leftButton.wasPressedThisFrame;
                if (pressed)
                    m_PressAt = mouse.position.ReadValue();
                if (m_Click.Step(((long)hover.Version << 32) | (uint)hover.Index, pressed, mouse.leftButton.isPressed, (mouse.position.ReadValue() - m_PressAt).magnitude) && m_Trails.IsLiveTrail(hover))
                {
                    m_Trails.RequestDelete(hover, "bulldozer");
                    m_DeletedFrame = UnityEngine.Time.frameCount;
                    Hover = Entity.Null;
                }
            }
            if (keyboard != null && keyboard.ctrlKey.isPressed && keyboard.zKey.wasPressedThisFrame && CanUndo && InputManager.instance.controlOverWorld &&
                !InputManager.instance.hasInputFieldFocus)
                m_Trails.RequestUndo("Ctrl+Z, bulldozer", m_Floor);
        }

        private void Draw(Entity trail)
        {
            if (trail != m_LinesOf || m_LinesVersion != m_Trails.Version)
                BuildLines(trail);
            if (m_Lines.Count == 0)
                return;
            UnityEngine.Color c = m_RenderingSettings.IsEmptyIgnoreFilter ? new UnityEngine.Color(1f, 0.25f, 0.25f)
                : m_RenderingSettings.GetSingleton<RenderingSettingsData>().m_ErrorColor;
            c.a = 0.95f;
            float zoom = m_Camera.activeCameraController != null ? m_Camera.activeCameraController.zoom : 0f;
            float width = 2f * TrailEditRules.HandleScale(zoom);
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);   // OverlayRenderSystem.cs:603-634
            deps.Complete();                                                               // main-thread write, no AddBufferWriter
            var round = new float2(1f, 1f);
            foreach (float3[] line in m_Lines)
                for (int i = 1; i < line.Length; i++)
                    buffer.DrawLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected, new Line3.Segment(line[i - 1], line[i]), width, round);
        }

        private void BuildLines(Entity trail)
        {
            m_LinesOf = trail;
            m_LinesVersion = m_Trails.Version;
            m_Lines.Clear();
            TerrainHeightData hd = m_Terrain.GetHeightData();
            TrailSystem.BowlInfo bowl = m_Trails.InfoOf(trail);
            if (bowl != null)
            {
                foreach (float2[] loop in bowl.Outline)
                    AddLine(ref hd, loop.Length, (i, n) => loop[i % n], true);
                return;
            }
            TrailShape s = m_Trails.ShapeOf(trail);
            if (s == null || s.Count < 2)
                return;
            int last = s.Count - 1;
            AddLine(ref hd, s.Count, (i, n) => TrailOverlayRules.WallAt(s, i, -1f), false);
            AddLine(ref hd, s.Count, (i, n) => TrailOverlayRules.WallAt(s, i, 1f), false);
            AddLine(ref hd, s.Count, (i, n) => s.Pos[i], false);
            foreach (int end in new[] { 0, last })
                AddLine(ref hd, 2, (i, n) => TrailOverlayRules.WallAt(s, end, i == 0 ? -1f : 1f), false);
        }

        private void AddLine(ref TerrainHeightData hd, int n, Func<int, int, float2> at, bool closed)
        {
            if (n < 2)
                return;
            var pts = new float3[closed ? n + 1 : n];
            for (int i = 0; i < pts.Length; i++)
                pts[i] = RunAreaEmit.Ground(ref hd, at(i, n));
            m_Lines.Add(TrailOverlayRules.Pick(pts, TrailOverlayRules.Keep(pts, TrailOverlayRules.ThinWidthShare * TrailOverlayRules.WallWidthM, null)));
        }
    }
}
