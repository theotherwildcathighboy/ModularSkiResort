// The trail tool: draw a trail with a brush stroke; it is built when the button comes up (TrailStrokeToolSystem.Direct.cs; with "Build on
// release" off it stays pending until Create, TrailStrokeToolSystem.Pending.cs). A click picks a trail: only that one shows its handles.
// Our own prefab-less ToolBaseSystem: it never writes the terrain, and nothing in its path can (no terrain tool, terraforming prefab or
// data, brush entities or creation definitions; preflight TRAILTERRAIN).
// Entry: the hub (SkiResortHubUISystem.DrawRun.cs), the ToggleTrailTool key (TrailHotkeySystem) and the dev trigger (TrailDevUISystem).
// Engine notes: EngineNotes/TrailStrokeToolSystem.md (draw, snap, handles, sections, width, delete, undo, readout, overlay)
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
        private const float ClickPixels = TrailRightClick.ClickPixels;
        private const int LiveEveryFrames = 6;
        private const int RedrawEveryFrames = 120;
        private const int LiftsEveryFrames = 30;

        /// <summary>What the left button does now.</summary>
        internal enum Mode : byte { Idle, Drawing, DragNode, DragEdge }

        /// <summary>The handle under the cursor on the hovered trail.</summary>
        internal enum HandleKind : byte { None, Node, Edge, Body }

        /// <summary>The live readout of the stroke being drawn (null while not drawing or too short).</summary>
        internal sealed class Live
        {
            public TrailShape Shape;
            public TrailProfile Profile;
            /// <summary>The rating shown: the area rater's on the outline ring when it rated, else the profile's (TrailRules.RatingShown).</summary>
            public SlopeBand Band;
            public float Grade;
            public int Fee, SkiersPerDay;
            public bool CanPay, HasGate;
            public float NaturalShare = float.NaN, GunsShare = float.NaN;
            public string Refusal;
            /// <summary>The middle of the spine: the ski area the trail will belong to is asked there.</summary>
            public float2 Mid;
            /// <summary>The pending trails that pay for snow guns, of how many Create builds (0 of 0: the stroke being drawn alone).</summary>
            public int GunsPieces, Pieces;
            /// <summary>The kind and flags this readout was computed with (the fee, the skiers, the snow line). A dock change while
            /// drawing recomputes it (LiveStale).</summary>
            public byte Kind;
            public int Flags;
            /// <summary>The dock's Keep to rating this readout counted to (TrailProfile.LeftM), Flat = any.</summary>
            public SlopeBand Target;
            /// <summary>The band and grade are the spine profile's estimate (the tooltip says "about"): the ring rater runs only once the
            /// stroke has held still RingSettleFrames, and on the release (TrailRules.RingDue).</summary>
            public bool Estimate;
            /// <summary>An estimate of a held stroke over TrailRules.RateLiveMaxM: it is rated once on release (the tooltip says so).</summary>
            public bool RateOnRelease;
            /// <summary>The resort building lots the corridor crosses (TrailLotRules, TrailStrokeToolSystem.Lots.cs; 0 = none) and the first
            /// one's prefab name and custom name (null = none): the readout's warning line.</summary>
            public int LotCount;
            public string LotPrefab, LotCustomName;
            /// <summary>The first lot is the Welcome Sign's (TrailLotKinds.NamedAsSign): the line names the sign, not the resort.</summary>
            public bool LotSign;
            /// <summary>What skiers climb on foot (a cat track: once the stroke is graded), and the warning's text (empty: none).</summary>
            public TrackClimb Climb = TrackClimb.None;
            public GradeMsg ClimbMsg;
            public float ClimbPathM;
        }

        /// <summary>A built trail's overlay on the ground: the spine and both walls, each thinned in plan (TrailOverlayRules.Keep); Colors[j]
        /// is the grade-band color of the spine line from Spine[j - 1] to Spine[j] (UnityEngine.Color's r, g, b, a). The draw job reads the
        /// same polylines from m_Flat.</summary>
        private sealed class Drawn
        {
            public Entity Entity;
            public float3[] Spine, Left, Right;
            public float4[] Colors;
        }

        /// <summary>The ground positions of a live or pending shape's overlay (DrawShape, DrawPendingPiece), cached until the shape object
        /// changes or BuildDrawn runs again (m_DrawnEpoch: the trails, every RedrawEveryFrames, the scheme). Per line i (from point i to
        /// i + 1): the spine ends, the walls on the line's own tangent (L = left, R = right) and the grade-band color (alpha set when drawn).</summary>
        private sealed class ShapeLines
        {
            public TrailShape Src;
            public int Epoch = -1;
            public float3[] Spine, L0, L1, R0, R1;
            public UnityEngine.Color[] Seg;
        }

        private Action<ToolBaseSystem> m_ToolChangedHandler;   // TrailStrokeToolSystem.Pending.cs
        private OverlayRenderSystem m_Overlay;
        private TerrainSystem m_TerrainSystem;
        private TrailSystem m_Trails;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiSnowLineOverlaySystem m_SnowLine;

        private InputBarrier m_ZoomBarrier;
        private bool m_Game, m_Disabled;
        private ErrorLatch m_Error;
        private Mode m_Mode;
        private readonly List<float3> m_Raw = new List<float3>();   // x, z, size
        private int m_RawAtLive = -1, m_LiveFrame, m_Frame, m_DrawnVersion = -1, m_DrawnFrame, m_LiftsFrame = int.MinValue;
        private bool m_DrawnEu;   // the grading scheme m_Drawn was colored in
        private int m_DrawnEpoch;   // + 1 per BuildDrawn: the cached ground positions of the live and pending shapes follow it
        private ShapeLines m_LiveLines, m_DragLines, m_ParkLines;
        private readonly List<ShapeLines> m_PendingLines = new List<ShapeLines>();
        // the overlay's lines this frame (the hot loops: built trails, raw stroke, live / pending / dragged shapes) and since the tool opened
        private int m_LinesBuilt, m_LinesStroke, m_LinesShapes, m_CostFrames, m_CostMax;
        private long m_CostBuilt, m_CostStroke, m_CostShapes;
        // the main thread's draw time of the last frame and of its buffer + schedule part, and their sums and maxima since the tool opened
        private double m_LastDrawMs, m_LastSchedMs, m_CostDrawMs, m_CostSchedMs, m_CostDrawMax, m_CostSchedMax;
        private float3 m_Hit;
        private bool m_HasCursor;
        private float2 m_Cursor;
        private Vector2 m_RightDownAt;
        private bool m_RightDown, m_RightBusy;   // m_RightBusy: a stroke or a drag was in progress at the press
        private float m_RightDownTime;
        private int m_StepsMade, m_RightSteps;   // strokes and drags that became a pending step, in all and at the press
        private float m_WidthM = DefaultWidthM;
        private readonly List<Drawn> m_Drawn = new List<Drawn>();
        private Entity m_ProfiledHover = Entity.Null;
        private Entity m_HoverShapeOf = Entity.Null;
        private int m_HoverShapeVersion = -1;
        private CameraUpdateSystem m_Camera;
        private float m_HandleScale = 1f;   // the handles grow with the camera's zoom (TrailEditRules.HandleScale), read once per update
        private TrailShape m_HoverShape, m_ControlsOf;
        private int[] m_Controls;
        private int m_ProfiledVersion = -1;
        private readonly List<float2> m_LiftTops = new List<float2>(), m_LiftBottoms = new List<float2>();
        private readonly List<TrailShape> m_Shapes = new List<TrailShape>();
        private int m_ShapesVersion = -1;
        // a stroke's snap targets: the built trails, then the pending pieces (a stroke may branch off a piece it does not continue)
        private readonly List<TrailShape> m_StrokeTargets = new List<TrailShape>();
        private int m_TargetsVersion = -1, m_TargetsRevision = -1;
        // the plan boxes of the same lists (TrailBox.Of): the snap calls skip the trails out of reach with them, same answer
        private readonly List<TrailBox> m_ShapeBoxes = new List<TrailBox>(), m_PieceBoxes = new List<TrailBox>(), m_StrokeBoxes = new List<TrailBox>();
        private int m_PieceBoxesRevision = -1;
        private double m_CostSnapMs;
        private int m_CostSnaps;
        // the stroke's own snaps (lift, trail, piece spine; pinned on release) and the pending piece ends it joins (TrailStrokeJoinRules)
        private SnapPoint m_PressSnap, m_EndPin, m_StartAhead, m_EndAhead;
        private StrokeJoin m_StartJoin = StrokeJoin.None, m_EndJoin = StrokeJoin.None;

        // the handle drag
        private Entity m_DragTrail = Entity.Null;
        private TrailShape m_DragBase;
        private int m_DragNode;
        private bool m_DragLeft, m_DragHeld;
        private int m_DragSelf = -1;

        /// <summary>The kind and flags the next stroke draws (groomed, no features; the hub and the dev trigger set others). The snowmaking bit
        /// of Flags counts for nothing: the guns have their own switch (TrailStrokeToolSystem.Guns.cs).</summary>
        internal byte Kind = TrailRules.TrailGroomed;
        internal int Flags;
        /// <summary>The dock's Snapping check (on at start, kept across loads). Off: no lift station or built trail takes an end, and Create
        /// bends no built trail's loose end onto the new one. The pending strokes still join each other.</summary>
        internal bool Snapping { get; private set; } = true;

        internal void SetSnapping(bool on, string source)
        {
            if (Snapping == on)
                return;
            Snapping = on;
            Mod.Log.Info($"{Tag} [snapping] {(on ? "on" : "off")} ({source})");
        }

        public override string toolID => "SkiResort Trail Tool";
        internal bool Active => m_ToolSystem != null && m_ToolSystem.activeTool == this;
        internal bool Drawing => m_Mode == Mode.Drawing;
        internal Mode ModeNow => m_Mode;
        /// <summary>The brush width: the trail width, or the one width of Cat track mode (CatWidthM).</summary>
        internal float WidthM => CatTrackMode ? CatWidthM : m_WidthM;
        internal Live Current { get; private set; }

        /// <summary>The snaps of the stroke being drawn (the start from the press, the end from the cursor now).</summary>
        internal SnapPoint StartSnap { get; private set; }
        internal SnapPoint EndSnap { get; private set; }

        /// <summary>The trail under the cursor (not while drawing or dragging) and its rating (the ring rater) and name.</summary>
        internal Entity Hover { get; private set; } = Entity.Null;
        internal TrailProfile HoverProfile { get; private set; }
        internal SlopeBand HoverBand { get; private set; }
        internal float HoverGrade { get; private set; }
        /// <summary>The rating is easier than the ground of the steepest pitch by the rule: never a pinned band or a cat track.</summary>
        internal bool HoverEasier { get; private set; }
        internal SkiRunName HoverName { get; private set; }
        internal bool HoverHasName { get; private set; }
        internal string HoverCustomName { get; private set; }
        internal bool HoverPinned { get; private set; }
        internal HandleKind HoverHandle { get; private set; }
        internal int HoverNode { get; private set; } = -1;
        internal bool HoverLeft { get; private set; }

        /// <summary>While dragging a handle: the preview shape, the dragged node's width and what the edit would charge.</summary>
        internal TrailShape DragPreview { get; private set; }
        internal float DragWidthM { get; private set; }
        internal int DragCharge { get; private set; }
        /// <summary>Why the release of a built trail's handle would be refused (the key TrailSystem.Edit gives), null when it may go.</summary>
        internal string DragRefusal { get; private set; }
        private TrailShape m_DragOld;   // the dragged built trail as it is

        /// <summary>Strokes finished this load (the dev report) and handle edits sent.</summary>
        internal int Strokes, Edits;

        protected override void OnCreate()
        {
            base.OnCreate();
            TakeLotsTypes();   // FIRSTSYNC: TrailStrokeToolSystem.Lots.cs
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SkiSnowLineOverlaySystem>();
            OverlayJobCreate();   // the draw job's arrays (TrailStrokeToolSystem.OverlayJob.cs)
            PendingCreate();
            m_ToolChangedHandler = OnToolChanged;   // TrailStrokeToolSystem.Pending.cs
            m_ToolSystem.EventToolChanged += m_ToolChangedHandler;
            Mod.Log.Info($"{nameof(TrailStrokeToolSystem)} created (trail tool: own ToolBaseSystem, terrain raycast only; brush stroke with snaps, " +
                         "built on release, node and edge handles of the picked trail, split / join / section cut, right click = one step back, Ctrl+Z undo)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            GuideLoaded();   // TrailStrokeToolSystem.Guide.cs
            Closed();
            m_DrawJob.Complete();
            m_Drawn.Clear();
            m_Flat.Clear();
            m_FlatTrails = 0;
            m_DrawnVersion = -1;
            m_ShapesVersion = -1;
            m_LiftsFrame = int.MinValue;
            Strokes = Edits = BowlStrokes = PendingCreated = PendingDiscarded = 0;
            AreaMode = false;
            CatTrackMode = SkiWay = false;   // Dig only resets on load
            GunsReset();                     // so do the two Snowmaking checks (TrailStrokeToolSystem.Guns.cs)
            m_DigWheel.Reset(GradeParams.NarrowTopWidthM);
            m_WheelOption = float.NaN;       // the Cat track width starts from Options after a load
            ForgetLots();   // the lot warning's prefab table and lots belong to the city (TrailStrokeToolSystem.Lots.cs)
            if (m_Game)
                SkiLog.Armed(Tag, $"{Tag}: ARMED; a stroke is built when the button comes up (Build on release off: Create builds it); " +
                             $"width {TrailRules.MinWidthM:F0}-{TrailRules.MaxWidthM:F0} m (Ctrl + wheel), trails under " +
                             $"{TrailRules.MinLengthM:F0} m refused, undo {TrailRules.UndoDepth} steps (this session); snaps: lift stations within " +
                             $"{TrailEditRules.SnapLiftM:F0} m, trails where the corridors touch (both half widths + {TrailEditRules.TouchMarginM:F0} m); " +
                             $"a stroke that meets a pending piece's end joins it; handles within " +
                             $"{TrailEditRules.HandlePickM:F0} to {TrailEditRules.HandleReachM(TrailEditRules.HandleMaxScale):F0} m; the tool never writes the terrain (own tool, raycast only)");
        }

        protected override void OnDestroy()
        {
            if (m_ToolChangedHandler != null && m_ToolSystem != null)
                m_ToolSystem.EventToolChanged -= m_ToolChangedHandler;
            m_ZoomBarrier?.Dispose();
            OverlayJobDestroy();
            GuideDestroy();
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
            Entity park = m_ParkOnStart;   // ActivatePark on a tool not yet running
            m_ParkOnStart = Entity.Null;
            Entity edit = m_PickOnStart;   // PickTrail on a tool not yet running
            m_PickOnStart = Entity.Null;
            bool kept = TakeKeptForTiles() && park == Entity.Null;   // TrailStrokeToolSystem.Pending.cs
            Closed(kept);
            m_Trails?.ForgetLand();   // the city limits are read again
            GunsOpened();             // TrailStrokeToolSystem.Guns.cs
            if (m_Trails != null)
                m_OpenSerial = m_Trails.UndoSerial;   // a right click goes no further back than this
            if (edit != Entity.Null)
                PickTrail(edit, "open");
            if (park != Entity.Null && m_Trails != null && m_Trails.IsLiveTrail(park))
            {
                ParkTarget = park;
                m_ParkCtxVersion = -1;
            }
            m_DrawnVersion = -1;
        }

        protected override void OnStopRunning()
        {
            LogOverlayCost();
            GuideClosed();
            CancelKeyOff();
            BuildReleasedNow("tool closed");   // a released stroke whose grade is still worked out is built, not lost
            ClosedByStop();   // a stroke, a drag or a pending trail cut by a tool switch is dropped, never built (kept for a map tile purchase)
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
            CancelKeyOff();
            m_PickOnStart = Entity.Null;
            if (m_ZoomBarrier != null)
                m_ZoomBarrier.blocked = false;
            Mod.Log.Info($"{Tag} [close] ({source})");
            return "trail tool: closed";
        }

        /// <summary>The toggle key (TrailHotkeySystem): opens the tool in its last shape, closes it when it is open.</summary>
        internal void Toggle(string source)
        {
            if (Active)
                Deactivate(source);
            else
                Activate(0f, source);
        }

        // ------------------------------------------------------------------------------------------------------------ update

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            long perfT0 = SkiPerfMeter.Begin();
            JobHandle perfDeps = OnUpdateBody(inputDeps);
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailStrokeToolSystem), perfT0);
            return perfDeps;
        }

        private JobHandle OnUpdateBody(JobHandle inputDeps)
        {
            applyMode = ApplyMode.None;   // nothing to apply: the tool emits no definitions; TrailSystem builds the entities
            if (!m_Game || m_Disabled)
                return GuideDeps(inputDeps);
            try
            {
                m_Frame++;
                RefreshTargets();
                UpdateInput();
                UpdateGuns();             // the snow gun switch of the ski area the trail lies in (TrailStrokeToolSystem.Guns.cs)
                UpdateGrade();            // Cat track mode: one width, the pieces' grade preview (TrailStrokeToolSystem.Grade.cs)
                UpdateRegrade();          // the picked trail's regrade (TrailStrokeToolSystem.Regrade.cs)
                UpdateDirect();           // Build on release: the released stroke is built or dropped (TrailStrokeToolSystem.Direct.cs)
                UpdatePendingReadout();   // TrailStrokeToolSystem.Pending.cs
                UpdateGuide();            // the suggested line of Keep to (TrailStrokeToolSystem.Guide.cs)
                Draw();
                CountOverlay();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                if (m_ZoomBarrier != null)
                    m_ZoomBarrier.blocked = false;
                m_Error.Fail(nameof(TrailStrokeToolSystem), ", the trail tool is off until the next load (saved trails are untouched)", e);
                try { Deactivate("exception"); } catch (Exception) { /* logged above */ }
            }
            return GuideDeps(inputDeps);
        }

        private void Closed() => Closed(false);

        /// <summary>The stroke, drag, hover and caches end. <paramref name="keepPending"/> (Trail <-> Cat track, the map tile purchase): the
        /// pending pieces, their undo steps and the picked trail stay; every other close drops them.</summary>
        private void Closed(bool keepPending)
        {
            if (!keepPending)
                Picked = Entity.Null;
            Op = TrailOp.None;
            DropRegrade();
            if (m_ZoomBarrier != null)
                m_ZoomBarrier.blocked = false;
            m_Mode = Mode.Idle;
            m_Raw.Clear();
            m_GuideFollow.Begin();
            m_RawAtLive = -1;
            Current = null;
            m_RightDown = false;
            m_HasCursor = false;
            StartSnap = EndSnap = m_PressSnap = m_EndPin = m_StartAhead = m_EndAhead = SnapPoint.None(float2.zero);
            m_StartJoin = m_EndJoin = StrokeJoin.None;
            EndDrag();
            ClearHover();
            if (keepPending)
                KeepPendingOnSwitch();     // TrailStrokeToolSystem.Pending.cs
            else
                DiscardPendingOnClose();   // a pending trail is never built by a close (TrailStrokeToolSystem.Pending.cs)
            m_LiveLines = m_DragLines = m_ParkLines = null;
            m_PendingLines.Clear();
            AreaClosed();
            ParkClosed();
        }

        /// <summary>The snap targets: lift stations (every LiftsEveryFrames) and the trail shapes (on TrailSystem.Version).</summary>
        private void RefreshTargets()
        {
            if (m_LiftsFrame == int.MinValue || m_Frame - m_LiftsFrame >= LiftsEveryFrames)
            {
                m_LiftsFrame = m_Frame;
                m_Trails.LiftStations(m_LiftTops, m_LiftBottoms);
            }
            if (m_ShapesVersion != m_Trails.Version)
            {
                m_ShapesVersion = m_Trails.Version;
                m_Shapes.Clear();
                IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
                for (int i = 0; i < trails.Count; i++)
                    m_Shapes.Add(trails[i].Shape);
                TrailBox.Of(m_Shapes, m_ShapeBoxes);
            }
        }

        private void UpdateInput()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            bool ctrl = keyboard != null && keyboard.ctrlKey.isPressed;
            bool shift = keyboard != null && keyboard.shiftKey.isPressed;
            bool alt = keyboard != null && keyboard.altKey.isPressed;
            if (m_ZoomBarrier == null)
                m_ZoomBarrier = InputManager.instance.CreateActionBarrier("Camera", "Zoom", "SkiTrailWidth");
            m_ZoomBarrier.blocked = ctrl;
            if (ctrl && mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel != 0f && CatTrackMode)
                    CatWheel(wheel > 0f ? SizeStep : 1f / SizeStep);   // TrailStrokeToolSystem.Grade.cs: 8-32 m, Dig only 8-12 m
                else if (wheel != 0f)
                    m_WidthM = math.clamp(m_WidthM * (wheel > 0f ? SizeStep : 1f / SizeStep), TrailRules.MinWidthM, TrailRules.MaxWidthM);
            }
            bool overWorld = InputManager.instance.controlOverWorld;
            if (applyAction != null && applyAction.shouldBeEnabled != overWorld)
                applyAction.shouldBeEnabled = overWorld;   // the left button belongs to the tool over the world (no vanilla click-through)
            UpdateCancelKey(keyboard);   // Esc drops the stroke, the drag or the waiting act first (TrailStrokeToolSystem.Direct.cs)
            UpdateFocus();               // so does a game window that lost the focus
            if (CatReportIsIn)
                CatCreateReported();     // before the input: a press in this update starts the next stroke (TrailStrokeToolSystem.Grade.cs)
            if (CatCreateInFlight)
            {
                m_RightDown = false;
                return;   // a graded create reports at the next PostTool: no pending edit before it (TrailStrokeToolSystem.Grade.cs)
            }
            // The two keys also work with the mouse over the hub, but not in a text field and not behind the pause menu, a dialog or photo mode
            bool typing = InputManager.instance.hasInputFieldFocus || !SkiWorldPickSystem.ToolInputOpen();
            if (ctrl && keyboard.zKey.wasPressedThisFrame && !typing && m_Mode == Mode.Idle &&
                !PendingUndo("Ctrl+Z"))   // the pending trail's steps first (TrailStrokeToolSystem.Pending.cs), then the built trails'
                m_Trails.RequestUndo("Ctrl+Z");
            if (keyboard != null && keyboard.deleteKey.wasPressedThisFrame)
            {
                TrailDeleteAct act = TrailPressRules.DeleteKey(typing, m_Mode == Mode.Idle, ParkMode, Picked != Entity.Null, HasPending && !BuildOnRelease);
                if (act == TrailDeleteAct.DeletePicked)
                    m_Trails.RequestDelete(Picked, "Delete key");   // as the dock's Delete
                else if (act == TrailDeleteAct.CancelPending)
                    CancelPending("Delete key");                    // as the dock's Cancel
            }

            float2 last = m_Cursor;
            bool hadCursor = m_HasCursor;
            ReadCursor();
            bool held = mouse != null && mouse.leftButton.isPressed;
            bool pressed = mouse != null && mouse.leftButton.wasPressedThisFrame && overWorld;
            if (AreaMode)
            {
                UpdateArea(shift, held, pressed, mouse, overWorld);   // the bowl brush (TrailStrokeToolSystem.Area.cs)
                return;
            }
            if (ParkMode)
            {
                UpdatePark(alt, pressed, keyboard, mouse, overWorld);   // terrain park features (TrailStrokeToolSystem.Park.cs)
                return;
            }

            switch (m_Mode)
            {
                case Mode.Idle:
                    if (!pressed || !m_HasCursor)
                        break;
                    if (HoverPiece >= 0 && PendingPress(shift, alt))
                        break;   // a handle of the pending trail (TrailStrokeToolSystem.Pending.cs); its body starts a stroke below
                    if (!BeginPress(mouse, shift, alt))   // a handle, an act or a pick (TrailStrokeToolSystem.Direct.cs)
                        break;
                    m_Mode = Mode.Drawing;
                    ClearHover();
                    RefreshLots("stroke start");   // the lots of our buildings the readout warns about (TrailStrokeToolSystem.Lots.cs)
                    m_PressSnap = SnapFor(true, m_Cursor, WidthM, true, -1, CatTrackMode);
                    m_EndPin = SnapPoint.None(m_Cursor);
                    TrailRules.AddSegment(m_Raw, m_Cursor, m_Cursor, WidthM);
                    UpdateJoins();
                    break;
                case Mode.Drawing:
                    if (held)
                    {
                        if (m_HasCursor)
                        {
                            m_EndPin = SnapFor(false, m_Cursor, WidthM, true, -1, CatTrackMode);
                            if (!FollowGuide())   // onto the suggested line (TrailStrokeToolSystem.Guide.cs)
                                TrailRules.AddSegment(m_Raw, hadCursor ? last : m_Cursor, m_Cursor, WidthM);
                            UpdateJoins();
                        }
                        TrackPress(mouse);
                        if ((m_Raw.Count != m_RawAtLive || LiveStale) && (Current == null || m_Frame % LiveEveryFrames == 0))
                            Recompute(false);   // the profile's estimate: cheap at the readout cadence; at once until the first price stands
                        else if (Current != null && TrailRules.RingDue(Current.Estimate, m_Raw.Count == m_RawAtLive && !LiveStale, m_Frame - m_LiveFrame,
                                                                       Current.Profile.LengthM))
                            Recompute(true);    // the stroke held still: the ring rater, once (a long stroke: on release only)
                    }
                    else
                    {
                        Finish();
                    }
                    break;
                case Mode.DragNode:
                case Mode.DragEdge:
                    if (m_DragPiece >= 0 ? m_DragPiece >= m_Pending.Count : !m_Trails.IsLiveTrail(m_DragTrail))
                    {
                        EndDrag();   // deleted meanwhile (the hub, a cascade) or the pending trail went (Cancel)
                        break;
                    }
                    if (held)
                    {
                        if (m_HasCursor)
                            UpdateDrag();
                    }
                    else
                    {
                        FinishDrag();
                    }
                    break;
            }

            if (m_Mode == Mode.Idle)
                UpdateHover();

            if (mouse != null && RightClicked(mouse, overWorld))
                RightClick(m_RightBusy, m_StepsMade != m_RightSteps, shift, "right click");
        }

        /// <summary>The right button was clicked (TrailRightClick.IsClick; a drag turns the camera), in the stroke and the bowl brush modes.
        /// m_RightBusy and m_RightSteps hold the state at its press.</summary>
        private bool RightClicked(UnityEngine.InputSystem.Mouse mouse, bool overWorld)
        {
            if (mouse.rightButton.wasPressedThisFrame && overWorld)
            {
                m_RightDown = true;
                m_RightDownAt = mouse.position.ReadValue();
                m_RightDownTime = UnityEngine.Time.unscaledTime;
                m_RightBusy = m_Mode != Mode.Idle;
                m_RightSteps = m_StepsMade;
            }
            if (!m_RightDown || !mouse.rightButton.wasReleasedThisFrame)   // press and release can fall into one slow frame
                return false;
            m_RightDown = false;
            return TrailRightClick.IsClick((mouse.position.ReadValue() - m_RightDownAt).magnitude, UnityEngine.Time.unscaledTime - m_RightDownTime, m_RightBusy);
        }

        /// <summary>One right click (TrailRightClick.Decide): it takes back at most one stroke and deletes nothing built.</summary>
        private RightClickAct RightClick(bool busyAtPress, bool stepMade, bool shift, string source)
        {
            if (Op != TrailOp.None && m_Mode == Mode.Idle)
            {
                SetOp(TrailOp.None, source);   // the waiting act goes first
                return RightClickAct.None;
            }
            RightClickAct act = TrailRightClick.Decide(m_Mode == Mode.Drawing, m_Mode == Mode.DragNode || m_Mode == Mode.DragEdge, busyAtPress, stepMade, shift,
                                                       HoverPiece >= 0, Hover != Entity.Null, Hover != Entity.Null && Hover == Picked, HoverIsBowl,
                                                       HasPending || m_Pending.UndoDepth > 0, CanUndoBuilt);
            switch (act)
            {
                case RightClickAct.DropStroke:
                    m_Mode = Mode.Idle;   // the left button is still down: the next stroke needs a new press
                    Mod.Log.Info($"{Tag} [pending] the stroke being drawn is dropped ({m_Raw.Count} samples), {m_Pending.Count} piece(s) stay ({source})");
                    ClearStroke();
                    break;
                case RightClickAct.DropDrag:
                    Mod.Log.Info($"{Tag} [pending] the handle drag is dropped, nothing changed ({source})");
                    EndDrag();
                    break;
                case RightClickAct.StepBack:
                    PendingUndo(source);
                    ClearHover();   // the hovered piece index may be gone; the next update picks again
                    break;
                case RightClickAct.CutPending:
                    CutPendingSection();
                    ClearHover();
                    break;
                case RightClickAct.RefuseBowlCut:
                    m_Trails.ToolNotice("REFUSE_BOWL_EDIT");
                    break;
                case RightClickAct.CutBuilt:
                    CutUnderCursor("Shift+right click");
                    break;
                case RightClickAct.PickBuilt:
                    PickTrail(Hover, source);
                    break;
                case RightClickAct.UndoBuilt:
                    m_Trails.RequestUndo(source, m_OpenSerial, true);
                    break;
            }
            return act;
        }

        /// <summary>The cursor in plan: this frame's terrain raycast hit (ToolRaycastSystem, Terrain only). No hit (off the map, over
        /// the UI): no cursor ring and no sample; the next hit continues the stroke from its last sample.</summary>
        private void ReadCursor()
        {
            m_HandleScale = TrailEditRules.HandleScale(m_Camera.activeCameraController != null ? m_Camera.activeCameraController.zoom : 0f);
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
            m_Mode = Mode.Idle;
            UpdateJoins();
            StrokeJoin joinStart = m_StartJoin, joinEnd = m_EndJoin;
            SnapPoint start = StartPin, end = EndPin;
            TrailShape shape = StrokeShape();
            int samples = m_Raw.Count;
            bool click = PressWasClick || !TrailPending.Draws(shape);
            ClearStroke();
            if (click)
            {
                ClickOn();   // picks the trail under it (TrailStrokeToolSystem.Direct.cs)
                return;
            }
            Strokes++;
            string src = $"stroke {Strokes}, {samples} samples, start {(joinStart.Joined ? "piece" : start.Kind.ToString())}, " +
                         $"end {(joinEnd.Joined ? "piece" : end.Kind.ToString())}";
            BeginPending(shape, joinStart, joinEnd, src);   // built by UpdateDirect in this update, or waits for Create (TrailStrokeToolSystem.Pending.cs)
        }

        /// <summary>The trail the stroke makes when it is released now. An end that joins a pending piece is bridged by the join, never pinned.</summary>
        private TrailShape StrokeShape()
        {
            SnapPoint start = StartPin, end = EndPin;
            TrailShape shape = SmoothStroke(TrailEditRules.SnapRaw(m_Raw, start, end));
            TrailEditRules.PinEnds(shape, start, end);
            return shape;
        }

        /// <summary>The stroke's samples, readout, snaps and joins go (released or dropped).</summary>
        private void ClearStroke()
        {
            m_Raw.Clear();
            m_RawAtLive = -1;
            Current = null;
            StartSnap = EndSnap = m_PressSnap = m_EndPin = m_StartAhead = m_EndAhead = SnapPoint.None(float2.zero);
            m_StartJoin = m_EndJoin = StrokeJoin.None;
            m_GuideFollow.Begin();
        }

        /// <summary>The snap of a start or an end at <paramref name="p"/>, timed for the [cost] line. <paramref name="pending"/>: a stroke
        /// (<paramref name="self"/> -1) or a pending piece (its index), which also snaps onto the pending pieces; else a built trail (its
        /// index). <paramref name="catTrack"/>: either end takes either station. With Snapping off only a pending piece takes the end, and
        /// only from inside its corridor (the short reach).</summary>
        private SnapPoint SnapFor(bool start, float2 p, float widthM, bool pending, int self, bool catTrack)
        {
            long t0 = SnapClock();
            SnapPoint snap = SnapPoint.None(p);
            if (Snapping)
            {
                List<TrailShape> targets = pending ? StrokeTargets() : m_Shapes;   // first: it refreshes m_StrokeBoxes
                List<TrailBox> boxes = pending ? m_StrokeBoxes : m_ShapeBoxes;
                int skip = pending && self >= 0 ? m_Shapes.Count + self : self;
                snap = TrailEndRules.Snap(start, p, widthM, skip, EndKind(catTrack), EndTargets(targets, boxes));
            }
            else if (pending && HasPending)
            {
                snap = TrailEditRules.SnapToTrail(p, m_Pending.Pieces, self, false, -1f, PieceBoxes());
            }
            SnapDone(t0);
            return snap;
        }

        private static byte EndKind(bool catTrack) => catTrack ? TrailRules.TrailCatTrack : TrailRules.TrailGroomed;

        private TrailEndTargets EndTargets(List<TrailShape> trails, List<TrailBox> boxes) =>
            new TrailEndTargets { LiftTops = m_LiftTops, LiftBottoms = m_LiftBottoms, Trails = trails, Boxes = boxes };

        /// <summary>The pins of the stroke's ends: the snaps of an end that joins no pending piece.</summary>
        private SnapPoint StartPin => m_StartJoin.Joined ? SnapPoint.None(float2.zero) : m_StartAhead;
        private SnapPoint EndPin => m_EndJoin.Joined ? SnapPoint.None(float2.zero) : m_EndAhead;

        /// <summary>The pending piece ends the stroke joins so far (TrailStrokeJoinRules.Find on the raw ends; a lift station snap wins),
        /// the snaps that hold with the stroke's direction (TrailEditRules.Ahead), and the snaps shown: a join shows as the piece end it meets.</summary>
        private void UpdateJoins()
        {
            m_StartJoin = m_EndJoin = StrokeJoin.None;
            m_StartAhead = m_PressSnap;
            m_EndAhead = m_EndPin;
            if (m_Raw.Count > 0)
            {
                TrailStrokeJoinRules.RawEnd(m_Raw, true, out float2 sp, out float2 so, out float sw);
                m_StartAhead = TrailEditRules.Ahead(m_PressSnap, sp, so);
                if (HasPending && !m_PressSnap.OnLift)
                    m_StartJoin = TrailStrokeJoinRules.Find(sp, so, sw, m_Pending.Pieces, -1);
                if (m_Raw.Count > 1)
                {
                    TrailStrokeJoinRules.RawEnd(m_Raw, false, out float2 ep, out float2 eo, out float ew);
                    m_EndAhead = TrailEditRules.Ahead(m_EndPin, ep, eo);
                    if (HasPending && !m_EndPin.OnLift)
                        m_EndJoin = TrailStrokeJoinRules.Find(ep, eo, ew, m_Pending.Pieces, m_StartJoin.Piece);
                }
            }
            StartSnap = m_StartJoin.Joined ? JoinShown(m_StartJoin) : m_StartAhead;
            EndSnap = m_EndJoin.Joined ? JoinShown(m_EndJoin) : m_EndAhead;
        }

        /// <summary>A join as the snap the overlay and the readout show: the met piece end, as a trail's end or start.</summary>
        private static SnapPoint JoinShown(StrokeJoin j) => new SnapPoint
        {
            Kind = j.AtPieceEnd ? SnapKind.TrailEnd : SnapKind.TrailStart, Pos = j.Pos, Target = -1, DistanceM = j.DistanceM,
        };

        /// <summary>The stroke's snap targets: the built trails, then the pending pieces (refreshed on TrailSystem.Version and the pending
        /// revision).</summary>
        private List<TrailShape> StrokeTargets()
        {
            if (m_TargetsVersion != m_ShapesVersion || m_TargetsRevision != m_Pending.Revision)
            {
                m_TargetsVersion = m_ShapesVersion;
                m_TargetsRevision = m_Pending.Revision;
                m_StrokeTargets.Clear();
                m_StrokeTargets.AddRange(m_Shapes);
                m_StrokeTargets.AddRange(m_Pending.Pieces);
                m_StrokeBoxes.Clear();
                m_StrokeBoxes.AddRange(m_ShapeBoxes);
                m_StrokeBoxes.AddRange(PieceBoxes());
            }
            return m_StrokeTargets;
        }

        /// <summary>The plan boxes of the pending pieces (rebuilt on the pending revision, which every piece change bumps).</summary>
        private List<TrailBox> PieceBoxes()
        {
            if (m_PieceBoxesRevision != m_Pending.Revision)
            {
                m_PieceBoxesRevision = m_Pending.Revision;
                TrailBox.Of(m_Pending.Pieces, m_PieceBoxes);
            }
            return m_PieceBoxes;
        }

        /// <summary>The start of a timed snap call: the clock under Measurement diagnostics, else 0 (nothing is measured).</summary>
        private static long SnapClock() => Mod.Settings != null && Mod.Settings.DiagnosticMeasurements ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;

        /// <summary>Adds the snap call that began at <paramref name="t0"/> (SnapClock) to the [cost] line.</summary>
        private void SnapDone(long t0)
        {
            if (t0 == 0L)
                return;
            m_CostSnapMs += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            m_CostSnaps++;
        }

        /// <summary>The dock changed the kind or flags since the live readout.</summary>
        private bool LiveStale => Current != null && (Current.Kind != BuildKind || Current.Flags != StrokeFlags || Current.Target != TargetBand);

        /// <summary>The live readout of the stroke so far (the start snap applied, the end as drawn). <paramref name="rate"/>: with the
        /// ring rater, else the profile's estimate.</summary>
        private void Recompute(bool rate)
        {
            m_RawAtLive = m_Raw.Count;
            m_LiveFrame = m_Frame;
            TrailShape shape = StrokeShape();   // with its snaps: the price shown is the price of the trail the release builds
            Current = shape == null ? null : Readout(shape, StrokeFlags, rate);
        }

        /// <summary>The readout of one shape with the dock's kind and the shape's flags (StrokeFlags, PieceFlags): profile, fee, skiers, sign in range, winter snow shares (the
        /// stroke being drawn, the pending trail). <paramref name="rate"/> false: the band and grade are the profile's, marked Estimate (the
        /// ring rater is about a frame on a long trail, too much at every readout of a drag).</summary>
        private Live Readout(TrailShape shape, int flags, bool rate)
        {
            var live = new Live { Shape = shape, Refusal = TrailRules.Refusal(shape, m_Trails.MajorRoads()) ?? CityLand.Refusal(m_Trails.Land(), shape), Kind = BuildKind, Flags = flags, Target = TargetBand };
            Func<float2, float> height = Height();
            live.Profile = TrailRules.Profile(shape, height, m_Mode == Mode.Drawing && !CatTrackMode, TargetBand);
            // the band and steepest the built trail will show: the same ring rater the catalog and Create use
            SlopeBand ringBand = SlopeBand.Flat;
            float ringGrade = 0f;
            bool ringRated = rate && m_Trails.RateRing(shape, out ringBand, out ringGrade);
            TrailRules.RatingShown(live.Profile, ringRated, ringBand, ringGrade, out live.Band, out live.Grade);
            live.Estimate = !rate;
            live.RateOnRelease = !rate && !TrailRules.RatesLive(live.Profile.LengthM);
            live.Fee = TrailRules.Fee(live.Kind, live.Flags, live.Profile.AreaM2);
            live.CanPay = TrailRules.CanPay(m_Trails.CityMoney, live.Fee);
            live.SkiersPerDay = TrailRules.Capacity(live.Band, live.Kind, live.Flags, live.Profile.AreaM2);
            float[] arc = TrailRules.Arc(shape.Pos);
            float2 mid = live.Mid = TrailRules.PointAt(shape.Pos, arc, arc[arc.Length - 1] * 0.5f);
            live.HasGate = m_Ownership.TryNearestGateEntity(mid, out _, out float d) && d <= SkiRunOwnershipSystem.TetherMeters;
            if (height != null && m_SnowLine.TryWinterLines(out float snow, out float guns))
            {
                TrailRules.SnowShares(shape, height, snow, guns, out float nat, out float g);
                live.NaturalShare = nat;
                live.GunsShare = g;
            }
            LotsOf(live, shape);   // a crossed resort building lot: the readout's warning (TrailLotRules)
            if (height != null)
                ClimbOf(live, height);
            return live;
        }

        private Func<float2, float> Height()
        {
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            if (!hd.isCreated)
                return null;
            return p => { TerrainHeightData h = hd; return TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y)); };
        }

        // ------------------------------------------------------------------------------------------------------------ handles

        private void BeginDrag(Mode mode, Entity trail, int node, bool left)
        {
            m_DragTrail = trail;
            m_DragBase = m_DragOld = m_Trails.ShapeOf(trail);
            m_DragNode = node;
            m_DragLeft = left;
            m_DragSelf = m_Trails.IndexOf(trail);
            m_DragHeld = false;
            if (mode == Mode.DragEdge && (node == 0 || node == m_DragBase.Count - 1))
                m_DragHeld = TrailEndRules.OnHost(node == 0, m_DragBase.Pos[node], m_DragSelf, EndKind(DragIsCatTrack), EndTargets(m_Shapes, m_ShapeBoxes));
            m_Mode = mode;
            DragPreview = null;
            DragWidthM = m_DragBase.Width[node];
            DragCharge = 0;
            DragRefusal = null;
            Grab();
            ClearHover();
        }

        /// <summary>The press took hold of a handle, somewhere within its reach. The handle keeps its distance from the cursor (m_DragGrab), so
        /// it never jumps, and it moves only once the mouse has moved: a click on a handle changes nothing.</summary>
        private void Grab()
        {
            m_DragGrab = (m_Mode == Mode.DragNode ? m_DragBase.Pos[m_DragNode] : TrailEditRules.EdgePoint(m_DragBase, m_DragNode, m_DragLeft)) - m_Cursor;
            StartPress(UnityEngine.InputSystem.Mouse.current);
        }

        private float2 m_DragGrab;

        /// <summary>The dragged trail is a cat track: the mode's for a pending piece, its own kind for a built trail.</summary>
        private bool DragIsCatTrack => m_DragPiece >= 0 ? CatTrackMode
            : m_Trails.IsLiveTrail(m_DragTrail) && EntityManager.GetComponentData<SkiTrail>(m_DragTrail).m_Kind == TrailRules.TrailCatTrack;

        /// <summary>The cursor is on an end node of a built trail: a plain press draws on from it, Alt + press drags it.</summary>
        internal bool HoverBuiltEnd
        {
            get
            {
                if (Hover == Entity.Null || HoverHandle != HandleKind.Node || HoverIsBowl || !m_Trails.IsLiveTrail(Hover))
                    return false;
                TrailShape s = HoverShapeOf(Hover);
                return s != null && TrailEditRules.EndDrawsOn(HoverNode, s.Count, false);
            }
        }

        /// <summary>Alt + press on a trail: a node at the cursor's place on the spine (the preview shape), dragged from there.</summary>
        private void BeginInsert()
        {
            Entity trail = Hover;
            TrailShape s = m_Trails.ShapeOf(trail);
            TrailRules.DistanceToSpine(s, m_Cursor, out float at, out float _);
            TrailShape withNode = TrailEditRules.InsertNode(s, at, out int k);
            BeginDrag(Mode.DragNode, trail, k, false);
            m_DragBase = withNode;
            DragWidthM = withNode.Width[k];
            Grab();
            DragPreview = withNode;   // a click without a move adds the point where it is
        }

        private void UpdateDrag()
        {
            TrackPress(UnityEngine.InputSystem.Mouse.current);
            if (m_PressPx <= TrailRightClick.ClickPixels)
                return;
            TrailShape preview;
            float2 cursor = m_Cursor + m_DragGrab;
            if (m_Mode == Mode.DragNode)
            {
                float2 to = cursor;
                int last = m_DragBase.Count - 1;
                if (m_DragNode == 0 || m_DragNode == last)
                {
                    // a built trail snaps to built trails only; a pending piece also to the other pieces (SnapFor)
                    bool pending = m_DragPiece >= 0;
                    SnapPoint snap = SnapFor(m_DragNode == 0, to, m_DragBase.Width[m_DragNode], pending, pending ? m_DragPiece : m_DragSelf, DragIsCatTrack);
                    EndSnap = snap;
                    to = snap.Pos;
                }
                preview = TrailEditRules.MoveNode(m_DragBase, m_DragNode, to, out int k);
                DragWidthM = preview != null ? preview.Width[k] : DragWidthM;
            }
            else
            {
                float drag = TrailEditRules.EdgeDragOf(m_DragBase, m_DragNode, m_DragLeft, cursor);
                preview = TrailEditRules.EdgeDrag(m_DragBase, m_DragNode, m_DragLeft, drag, m_DragHeld, out int k, out float _);
                DragWidthM = preview != null ? preview.Width[k] : DragWidthM;
            }
            DragPreview = preview;
            DragRefusal = null;
            if (preview != null && m_Trails.IsLiveTrail(m_DragTrail))
            {
                DragRefusal = TrailRules.Refusal(preview, m_Trails.MajorRoads(), m_DragOld) ?? CityLand.Refusal(m_Trails.Land(), preview, m_DragOld);
                SkiTrail t = EntityManager.GetComponentData<SkiTrail>(m_DragTrail);
                DragCharge = TrailRules.EditCharge(TerrainParkRules.GeometryPaid(t.m_Paid, m_Trails.FeaturesPaid(m_DragTrail)),   // geometry share
                    TrailRules.Fee(t.m_Kind, t.m_Flags, TrailRules.AreaM2(preview)), out int _);
            }
        }

        private void FinishDrag()
        {
            TrailShape preview = DragPreview;
            Entity trail = m_DragTrail;
            int piece = m_DragPiece;
            string what = m_Mode == Mode.DragNode ? "node" : m_DragHeld ? "width at a snapped end" : "width";
            EndDrag();
            if (preview == null)
                return;   // a press without a move: nothing changes
            if (piece >= 0)
            {
                FinishPendingDrag(piece, preview, what);   // the pending trail: no charge, one Ctrl+Z step
                return;
            }
            Edits++;
            m_Trails.RequestEdit(trail, preview, what, "handle");
        }

        private void EndDrag()
        {
            m_Mode = m_Mode == Mode.Drawing ? Mode.Drawing : Mode.Idle;
            m_DragTrail = Entity.Null;
            m_DragPiece = -1;
            m_DragBase = m_DragOld = null;
            m_DragSelf = -1;
            DragPreview = null;
            DragCharge = 0;
            DragRefusal = null;
            EndSnap = SnapPoint.None(float2.zero);
        }

        /// <summary>Shift + click on a node: an inner node splits the trail; an end node that meets another trail's start (from its end) or
        /// end (from its start) joins the two.</summary>
        private void SplitOrJoin()
        {
            Entity trail = Hover;
            int k = HoverNode;
            TrailShape s = m_Trails.ShapeOf(trail);
            if (k > 0 && k < s.Count - 1)
            {
                m_Trails.RequestSplit(trail, k, "Shift+click");
                return;
            }
            int self = m_Trails.IndexOf(trail);
            SnapPoint other = TrailEditRules.SnapToTrail(s.Pos[k], m_Shapes, self, false);
            bool chain = TrailEditRules.EndJoins(other, k);
            if (!chain)
            {
                m_Trails.ToolNotice("REFUSE_JOIN");
                return;
            }
            Entity o = m_Trails.Trails()[other.Target].Entity;
            m_Trails.RequestJoin(k == 0 ? o : trail, k == 0 ? trail : o, "Shift+click");
            if (k == 0)
                PickTrail(o, "join");   // the upper trail is the one that stays
        }

        /// <summary>The hovered end node joins a trail on Shift+click (TrailEditRules.EndJoins, the click's own test): a pending piece's end
        /// another pending piece, a built trail's end another built trail. The prompt offers the join only then (a lone stroke's end
        /// has nothing to join).</summary>
        internal bool HoverEndJoins()
        {
            int k = HoverNode;
            if (Hover == Entity.Null && HoverPiece >= 0 && HoverPiece < m_Pending.Count)
            {
                TrailShape p = m_Pending[HoverPiece];
                return p != null && k >= 0 && k < p.Count && TrailEditRules.EndJoins(TrailEditRules.SnapToTrail(p.Pos[k], m_Pending.Pieces, HoverPiece, false, -1f, PieceBoxes()), k);
            }
            if (Hover == Entity.Null || !m_Trails.IsLiveTrail(Hover))
                return false;
            TrailShape s = m_Trails.ShapeOf(Hover);
            return s != null && k >= 0 && k < s.Count && TrailEditRules.EndJoins(TrailEditRules.SnapToTrail(s.Pos[k], m_Shapes, m_Trails.IndexOf(Hover), false, -1f, m_ShapeBoxes), k);
        }

        /// <summary>Cut the section under the cursor out of the picked trail (between its two control nodes): Shift + right click, or the bar's
        /// Cut. A cut that would leave nothing is refused: Delete does that.</summary>
        private void CutUnderCursor(string source)
        {
            TrailShape s = m_Trails.ShapeOf(Hover);
            TrailRules.DistanceToSpine(s, m_Cursor, out float at, out float _);
            TrailEditRules.SectionAt(s, at, out int from, out int to);
            if (TrailEditRules.Cut(s, from, to, out TrailShape head, out TrailShape tail) && head == null && tail == null)
            {
                m_Trails.ToolNotice("REFUSE_CUT_ALL");
                Mod.Log.Info($"{Tag} [cut] {SkiLog.Ent(Hover)}: nothing of the trail would stay, not cut ({source})");
                return;
            }
            m_Trails.RequestCut(Hover, from, to, source);
        }

        private void UpdateHover()
        {
            if (UpdatePendingHover())
                return;   // a handle or the body of the pending trail wins over the built trails under it
            if (Picked != Entity.Null && !m_Trails.IsLiveTrail(Picked))
                PickTrail(Entity.Null, "gone");
            Entity best = Entity.Null, bowl = Entity.Null;
            float bestD = float.MaxValue;
            if (m_HasCursor && PickPickedHandle(out TrailShape own))
            {
                HoverIsBowl = false;
                SetHover(Picked, own);   // a handle of the picked trail wins over every trail under it
                return;
            }
            if (m_HasCursor)
            {
                IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
                for (int i = 0; i < trails.Count; i++)
                {
                    if (trails[i].Trail.m_Kind == TrailRules.TrailBowl)
                    {
                        if (bowl == Entity.Null && BowlHit(trails[i].Entity))
                            bowl = trails[i].Entity;   // a bowl by its mask, under any corridor that crosses it
                        continue;
                    }
                    if (TrailRules.Hits(trails[i].Shape, m_Cursor, HoverMarginM, out float d) && d < bestD)
                    {
                        bestD = d;
                        best = trails[i].Entity;
                    }
                }
            }
            if (best == Entity.Null)
                best = bowl;
            if (best == Entity.Null)
            {
                ClearHover();
                return;
            }
            HoverHandle = HandleKind.Body;   // only the picked trail has handles
            HoverNode = -1;
            HoverIsBowl = best == bowl;
            SetHover(best, HoverShapeOf(best));
        }

        /// <summary>The hovered trail's readout (profile, rating, name), recomputed when the trail or Version changed.</summary>
        private void SetHover(Entity best, TrailShape shape)
        {
            if (best == m_ProfiledHover && m_ProfiledVersion == m_Trails.Version)
                return;
            m_ProfiledHover = best;
            m_ProfiledVersion = m_Trails.Version;
            Hover = best;
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(best);
            HoverProfile = m_Trails.ProfileOf(shape);
            // the hovered trail reads the ring rater's band (the hub's); a pinned band is what the catalog shows until an edit
            if (TrailEditRules.PinnedBand(t.m_Flags, t.m_Rating, out SlopeBand pinned))
            {
                HoverBand = pinned;
                HoverGrade = HoverProfile.MaxGrade;
                HoverPinned = true;
                HoverEasier = false;
            }
            else
            {
                HoverPinned = false;
                HoverEasier = false;
                SlopeBand band;
                float grade;
                bool rated = HoverIsBowl ? m_Trails.RateBowl(best, out band, out grade) : m_Trails.RateRing(shape, out band, out grade);
                TrailRules.RatingShown(HoverProfile, rated, band, grade, out SlopeBand shownBand, out float shownGrade);
                HoverBand = shownBand;
                HoverGrade = shownGrade;
                HoverEasier = t.m_Kind != TrailRules.TrailCatTrack && RatingBandRules.Easier(shownBand, shownGrade);
            }
            HoverHasName = EntityManager.HasComponent<SkiRunName>(best);
            HoverName = HoverHasName ? EntityManager.GetComponentData<SkiRunName>(best) : default;
            HoverCustomName = World.GetOrCreateSystemManaged<Game.UI.NameSystem>().TryGetCustomName(best, out string custom) ? custom : null;
        }

        /// <summary>The handle under the cursor: the nearest node or wall point within HandlePickM, else the trail body when the cursor is
        /// on it, else none (the cursor is beside the trail, in the pick margin). <paramref name="edges"/> false: one width, no wall points.</summary>
        private void PickHandle(TrailShape s, bool edges)
        {
            HoverHandle = HandleKind.None;
            HoverNode = -1;
            float best = TrailEditRules.HandleReachM(m_HandleScale);
            int[] nodes = ControlsOf(s);
            foreach (int k in nodes)
            {
                float dn = math.distance(m_Cursor, s.Pos[k]);
                if (dn <= best)
                {
                    best = dn;
                    HoverHandle = HandleKind.Node;
                    HoverNode = k;
                }
            }
            foreach (int k in edges ? nodes : Array.Empty<int>())
            {
                if (TrailEditRules.PastEnd(s, k, m_Cursor))
                    continue;
                for (int side = 0; side < 2; side++)
                {
                    bool left = side == 0;
                    float de = math.distance(m_Cursor, TrailEditRules.EdgePoint(s, k, left));
                    if (de < best)
                    {
                        best = de;
                        HoverHandle = HandleKind.Edge;
                        HoverNode = k;
                        HoverLeft = left;
                    }
                }
            }
            if (HoverHandle == HandleKind.None && TrailRules.Hits(s, m_Cursor, HoverMarginM, out float _))
                HoverHandle = HandleKind.Body;
        }

        /// <summary>The shape of a trail under the cursor, decoded once per trail and TrailSystem.Version (the hover, its handles and its
        /// steepest window read it every frame). Every edit bumps Version, and a shape is never changed in place.</summary>
        private TrailShape HoverShapeOf(Entity trail)
        {
            if (trail != m_HoverShapeOf || m_HoverShapeVersion != m_Trails.Version || m_HoverShape == null)
            {
                m_HoverShape = m_Trails.ShapeOf(trail);
                m_HoverShapeOf = trail;
                m_HoverShapeVersion = m_Trails.Version;
            }
            return m_HoverShape;
        }

        /// <summary>The control nodes of <paramref name=s/>, kept for the last shape asked (the hovered trail or piece: PickHandle and
        /// DrawHandles ask every frame).</summary>
        private int[] ControlsOf(TrailShape s)
        {
            if (!ReferenceEquals(s, m_ControlsOf))
            {
                m_Controls = TrailEditRules.Controls(s);
                m_ControlsOf = s;
            }
            return m_Controls;
        }

        private void ClearHover()
        {
            Hover = Entity.Null;
            HoverPiece = -1;
            m_ProfiledHover = Entity.Null;
            m_ProfiledVersion = -1;
            HoverCustomName = null;
            HoverHandle = HandleKind.None;
            HoverNode = -1;
            HoverPinned = false;
            HoverIsBowl = false;
        }

        // ------------------------------------------------------------------------------------------------------------ overlay

        /// <summary>The overlay of this frame: the built trails (the draw job, from the flat arrays) and the rest, queued in draw order and
        /// replayed by the same job (TrailOverlayBurst). The main thread only samples what changed and queues the small parts.</summary>
        private void Draw()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_DrawJob.Complete();   // last frame's job (OverlayRenderSystem completed it in its update): the queue and the arrays are free
            m_Queue.Clear();
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            m_LinesBuilt = m_LinesStroke = m_LinesShapes = 0;
            if (TrailOverlayRules.RedrawDue(m_DrawnVersion, m_Trails.Version, m_DrawnFrame, m_Frame, RedrawEveryFrames, m_DrawnEu,
                                            SlopeBandColors.EuNow))
                BuildDrawn(ref hd);
            int hover = -1, skip = -1;
            for (int t = 0; t < m_Drawn.Count; t++)
            {
                if (m_Drawn[t].Entity == m_DragTrail)
                    skip = t;   // the preview stands for it
                else if (m_Drawn[t].Entity == Hover)
                    hover = t;
            }
            m_LinesBuilt = m_Flat.Lines - (skip >= 0 ? m_Flat.Ranges[skip].Lines : 0);
            DrawRest(new TrailOverlayQueue(m_Queue), ref hd);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            ScheduleOverlay(hover, skip);   // TrailStrokeToolSystem.OverlayJob.cs
            m_LastSchedMs = SkiFrameCost.Ms(t1);
            m_LastDrawMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>Everything the overlay draws after the built trails, queued in that order.</summary>
        private void DrawRest(TrailOverlayQueue buffer, ref TerrainHeightData hd)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            DrawJunctions(buffer, ref hd);
            DrawBowls(buffer, ref hd);
            if (ParkMode)
            {
                DrawPark(buffer, ref hd);   // the park mode draws its trail, its features and the candidate only
                return;
            }
            if (m_HasCursor && m_Mode != Mode.DragNode && m_Mode != Mode.DragEdge &&
                ((HoverHandle != HandleKind.Node && HoverHandle != HandleKind.Edge) || HoverPendingEnd || HoverBuiltEnd))
            {
                // The cursor: a ring of the trail width (our stand-in for the vanilla brush outline); a trail's end draws on from there.
                var ring = new UnityEngine.Color(1f, 1f, 1f, m_Mode == Mode.Drawing ? 0.9f : 0.6f);
                buffer.DrawCircle(ring, new UnityEngine.Color(1f, 1f, 1f, 0.06f), math.clamp(WidthM * 0.02f, 0.4f, 3f), projected,
                                  new float2(0f, 1f), m_Hit, WidthM);
            }
            if (AreaMode)
                return;   // the bowl brush draws the bowls only (DrawBowls)
            DrawGuide(buffer);
            DrawPending(buffer, ref hd);   // the pending trail in the vanilla preview tint (TrailStrokeToolSystem.Pending.cs)
            if (Hover != Entity.Null && m_Mode == Mode.Idle && !HoverIsBowl && m_Trails.IsLiveTrail(Hover))
            {
                TrailShape hs = HoverShapeOf(Hover);
                DrawSteepest(buffer, ref hd, hs, HoverProfile);
            }
            DrawRegrade(buffer, ref hd);
            if (Picked != Entity.Null && m_Mode == Mode.Idle && !PickedIsBowl && m_Trails.IsLiveTrail(Picked))
                DrawHandles(buffer, ref hd, PickedShape(), Hover == Picked, true);
            if (m_Mode == Mode.DragNode || m_Mode == Mode.DragEdge)
            {
                TrailShape shown = DragPreview ?? m_DragBase;   // pressed, not moved yet: the trail as it is
                if (shown != null)
                {
                    if (m_DragPiece < 0)
                        DrawShape(buffer, Lines(ref m_DragLines, ref hd, shown), 0.95f, DragRefusal != null);
                    else if (DragPreview != null)   // else DrawPending drew it
                        DrawPendingPiece(buffer, Lines(ref m_DragLines, ref hd, shown), PieceTint(m_DragPiece));   // a pending piece keeps its pending look while dragged
                    DrawHandles(buffer, ref hd, shown, true, m_DragPiece < 0 || !CatTrackMode);
                }
                DrawSnap(buffer, ref hd, EndSnap);
                return;
            }
            if (m_Mode != Mode.Drawing)
                return;
            DrawSnap(buffer, ref hd, StartSnap);
            DrawSnap(buffer, ref hd, EndSnap);
            var white = new UnityEngine.Color(1f, 1f, 1f, 0.9f);
            Live live = Current;
            // the raw stroke only past the live shape, which ends on sample m_RawAtLive - 1 (TrailOverlayRules.RawDrawFrom)
            int from = TrailOverlayRules.RawDrawFrom(live != null, m_RawAtLive);
            for (int i = from; i < m_Raw.Count; i++)
                buffer.DrawLine(white, white, 0f, projected,
                    new Line3.Segment(RunAreaEmit.Ground(ref hd, m_Raw[i - 1].xy), RunAreaEmit.Ground(ref hd, m_Raw[i].xy)), 1.2f, round);
            m_LinesStroke = math.max(0, m_Raw.Count - from);
            if (live == null)
                return;
            DrawShape(buffer, Lines(ref m_LiveLines, ref hd, live.Shape), 0.85f, live.Refusal != null && live.Refusal != "REFUSE_SHORT");
            DrawSteepest(buffer, ref hd, live.Shape, live.Profile);
            DrawClimb(buffer, ref hd, live);
        }

        /// <summary>The overlay's lines of the last frame (the hot loops only: built trails, raw stroke, live / pending / dragged / park
        /// shapes; not the bowls, handles, rings or the steepest window). The dev trigger's "tool" status shows it.</summary>
        internal string OverlayCostText() =>
            $"overlay {m_LinesBuilt + m_LinesStroke + m_LinesShapes} lines (built {m_LinesBuilt}, stroke {m_LinesStroke}, shapes {m_LinesShapes})";

        private void CountOverlay()
        {
            int n = m_LinesBuilt + m_LinesStroke + m_LinesShapes;
            m_CostFrames++;
            m_CostBuilt += m_LinesBuilt;
            m_CostStroke += m_LinesStroke;
            m_CostShapes += m_LinesShapes;
            m_CostMax = math.max(m_CostMax, n);
            m_CostDrawMs += m_LastDrawMs;
            m_CostSchedMs += m_LastSchedMs;
            m_CostDrawMax = math.max(m_CostDrawMax, m_LastDrawMs);
            m_CostSchedMax = math.max(m_CostSchedMax, m_LastSchedMs);
        }

        /// <summary>One always-on [cost] line per open of the tool: the overlay's lines per frame (a draw job writes them: TrailOverlayBurst),
        /// the main thread's draw time (the ground samples, the queue, BuildDrawn) and its part that gets the buffer and schedules the job.
        /// "job Burst" when the last job ran as Burst code, "job managed" when not, "main thread (layout guard)" when the layout guard
        /// sent it to the main thread.</summary>
        private void LogOverlayCost()
        {
            if (m_CostFrames == 0)
                return;
            m_DrawJob.Complete();
            double f = m_CostFrames;
            string how = !GameLayoutGuardSystem.BurstOk(nameof(TrailOverlayBurst)) ? "main thread (layout guard)"
                : m_RanBurst.IsCreated && m_RanBurst[0] == 1 ? "job Burst" : "job managed";
            Mod.Log.Info($"{Tag} [cost] overlay over {m_CostFrames} frame(s): lines per frame mean {(m_CostBuilt + m_CostStroke + m_CostShapes) / f:F0} " +
                         $"(built trails {m_CostBuilt / f:F0}, raw stroke {m_CostStroke / f:F0}, shapes {m_CostShapes / f:F0}), max {m_CostMax}; " +
                         $"{m_Drawn.Count} trail(s) drawn; {how}; main thread draw mean {m_CostDrawMs / f:F3} ms, max {m_CostDrawMax:F2} ms, " +
                         $"of it buffer + schedule mean {m_CostSchedMs / f:F3} ms, max {m_CostSchedMax:F2} ms" +
                         (m_CostSnaps > 0 ? $"; snap calls {m_CostSnaps}, mean {m_CostSnapMs / m_CostSnaps:F4} ms, total {m_CostSnapMs:F2} ms" : string.Empty));
            m_CostSnapMs = 0.0;
            m_CostSnaps = 0;
            m_CostFrames = m_CostMax = 0;
            m_CostBuilt = m_CostStroke = m_CostShapes = 0;
            m_CostDrawMs = m_CostSchedMs = m_CostDrawMax = m_CostSchedMax = 0.0;
        }

        /// <summary>The handles of a trail: a filled dot on each control node, a smaller one on each wall at the node; the one under the
        /// cursor brighter (<paramref name="hovered"/>: the cursor is on this trail). <paramref name="edges"/> false: no wall dots.</summary>
        private void DrawHandles(TrailOverlayQueue buffer, ref TerrainHeightData hd, TrailShape s, bool hovered, bool edges)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var node = new UnityEngine.Color(0.3f, 0.6f, 1f, 0.95f);
            var wall = new UnityEngine.Color(1f, 1f, 1f, 0.85f);
            var hot = new UnityEngine.Color(1f, 0.85f, 0.2f, 1f);
            foreach (int k in ControlsOf(s))
            {
                bool hotNode = hovered && HoverHandle == HandleKind.Node && HoverNode == k;
                UnityEngine.Color c = hotNode ? hot : node;
                buffer.DrawCircle(c, c, 0f, projected, new float2(0f, 1f), RunAreaEmit.Ground(ref hd, s.Pos[k]), 
                                  TrailEditRules.HandleDotM(TrailEditRules.NodeDotM, m_HandleScale, s.Width[k]) * (hotNode ? 1.4f : 1f));
                for (int side = 0; side < (edges ? 2 : 0); side++)
                {
                    bool left = side == 0;
                    bool hotEdge = hovered && HoverHandle == HandleKind.Edge && HoverNode == k && HoverLeft == left;
                    UnityEngine.Color w = hotEdge ? hot : wall;
                    buffer.DrawCircle(w, w, 0f, projected, new float2(0f, 1f), RunAreaEmit.Ground(ref hd, TrailEditRules.EdgePoint(s, k, left)),
                                      TrailEditRules.HandleDotM(TrailEditRules.WallDotM, m_HandleScale, s.Width[k]) * (hotEdge ? 1.4f : 1f));
                }
            }
        }

        private void DrawJunctions(TrailOverlayQueue buffer, ref TerrainHeightData hd)
        {
            IReadOnlyList<TrailJunction> js = m_Trails.Junctions();
            if (js.Count == 0)
                return;
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var c = new UnityEngine.Color(1f, 0.85f, 0.2f, 0.9f);
            var fill = new UnityEngine.Color(1f, 0.85f, 0.2f, 0.25f);
            for (int i = 0; i < js.Count; i++)
                buffer.DrawCircle(c, fill, 0.8f, projected, new float2(0f, 1f), RunAreaEmit.Ground(ref hd, js[i].Pos), 9f);
        }

        /// <summary>The snap target: a ring at the snapped point (blue: a lift station; yellow: another trail).</summary>
        private static void DrawSnap(TrailOverlayQueue buffer, ref TerrainHeightData hd, SnapPoint snap)
        {
            if (!snap.Snapped)
                return;
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            UnityEngine.Color c = snap.OnLift ? new UnityEngine.Color(0.35f, 0.75f, 1f, 1f) : new UnityEngine.Color(1f, 0.85f, 0.2f, 1f);
            buffer.DrawCircle(c, new UnityEngine.Color(c.r, c.g, c.b, 0.15f), 1.2f, projected, new float2(0f, 1f), RunAreaEmit.Ground(ref hd, snap.Pos), 12f);
        }

        private void BuildDrawn(ref TerrainHeightData hd)
        {
            m_DrawnVersion = m_Trails.Version;
            m_DrawnFrame = m_Frame;
            m_DrawnEpoch++;
            bool eu = m_DrawnEu = SlopeBandColors.EuNow;   // the stretches in the shown grading scheme (SchemeColor)
            m_Drawn.Clear();
            BuildDrawnBowls(ref hd);
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            const float spineTol = TrailOverlayRules.ThinWidthShare * TrailOverlayRules.SpineWidthM;
            const float wallTol = TrailOverlayRules.ThinWidthShare * TrailOverlayRules.WallWidthM;
            for (int t = 0; t < trails.Count; t++)
            {
                if (trails[t].Trail.m_Kind == TrailRules.TrailBowl)
                    continue;   // a bowl draws as its outline (DrawBowls), not as a corridor around its fall line
                TrailShape s = trails[t].Shape;
                var spine = new float3[s.Count];
                var left = new float3[s.Count];
                var right = new float3[s.Count];
                var colors = new UnityEngine.Color[s.Count];
                for (int i = 0; i < s.Count; i++)
                {
                    spine[i] = RunAreaEmit.Ground(ref hd, s.Pos[i]);
                    left[i] = RunAreaEmit.Ground(ref hd, TrailOverlayRules.WallAt(s, i, -1f));
                    right[i] = RunAreaEmit.Ground(ref hd, TrailOverlayRules.WallAt(s, i, 1f));
                    if (i > 0)
                    {
                        float run = math.distance(spine[i - 1].xz, spine[i].xz);
                        float grade = run > 0.5f ? math.abs(spine[i - 1].y - spine[i].y) / run : 0f;
                        UnityEngine.Color c = SlopeBandColors.SchemeColor((byte)SkiSlopeClassifier.BandOf(grade), grade, eu);
                        c.a = 0.9f;
                        colors[i] = c;
                    }
                }
                // thinned in plan, each line on its own; the spine keeps every point where the grade-band color changes, so a kept line
                // takes the color of its end point and every color starts and stops where it did (TrailOverlayRules, TB-OV2)
                int[] ks = TrailOverlayRules.Keep(spine, spineTol, TrailOverlayRules.ColorBreaks(colors));
                var keptColors = new float4[ks.Length];
                for (int j = 0; j < ks.Length; j++)
                    keptColors[j] = new float4(colors[ks[j]].r, colors[ks[j]].g, colors[ks[j]].b, colors[ks[j]].a);
                m_Drawn.Add(new Drawn
                {
                    Entity = trails[t].Entity,
                    Spine = TrailOverlayRules.Pick(spine, ks),
                    Colors = keptColors,
                    Left = TrailOverlayRules.Pick(left, TrailOverlayRules.Keep(left, wallTol, null)),
                    Right = TrailOverlayRules.Pick(right, TrailOverlayRules.Keep(right, wallTol, null)),
                });
            }
            m_Flat.Clear();
            for (int t = 0; t < m_Drawn.Count; t++)
                m_Flat.Add(m_Drawn[t].Spine, m_Drawn[t].Colors, m_Drawn[t].Left, m_Drawn[t].Right);
            CopyFlat();   // the draw job's NativeArrays (TrailStrokeToolSystem.OverlayJob.cs)
        }

        /// <summary>The ground positions of a live, pending, dragged or park shape's overlay, from <paramref name="cache"/> while it still
        /// holds this shape object and BuildDrawn has not run since (ShapeLines). The shapes are never changed in place: an edit, a
        /// rebuild or a drag step makes a new one.</summary>
        private ShapeLines Lines(ref ShapeLines cache, ref TerrainHeightData hd, TrailShape s)
        {
            if (cache != null && ReferenceEquals(cache.Src, s) && cache.Epoch == m_DrawnEpoch)
                return cache;
            int n = s.Count, m = math.max(0, n - 1);
            if (cache == null)
                cache = new ShapeLines();
            cache.Src = s;
            cache.Epoch = m_DrawnEpoch;
            cache.Spine = new float3[n];
            cache.L0 = new float3[m];
            cache.L1 = new float3[m];
            cache.R0 = new float3[m];
            cache.R1 = new float3[m];
            cache.Seg = new UnityEngine.Color[m];
            bool eu = m_DrawnEu;   // = SlopeBandColors.EuNow: BuildDrawn ran this frame if it changed
            for (int i = 0; i < n; i++)
                cache.Spine[i] = RunAreaEmit.Ground(ref hd, s.Pos[i]);
            for (int i = 0; i < m; i++)
            {
                float3 a = cache.Spine[i], b = cache.Spine[i + 1];
                float run = math.distance(a.xz, b.xz);
                float grade = run > 0.5f ? math.abs(a.y - b.y) / run : 0f;
                cache.Seg[i] = SlopeBandColors.SchemeColor((byte)SkiSlopeClassifier.BandOf(grade), grade, eu);
                float2 tan = SpineMath.Tangent(s.Pos[i], s.Pos[i + 1]);
                cache.L0[i] = RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i], tan, -s.Width[i] * 0.5f));
                cache.L1[i] = RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i + 1], tan, -s.Width[i + 1] * 0.5f));
                cache.R0[i] = RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i], tan, s.Width[i] * 0.5f));
                cache.R1[i] = RunAreaEmit.Ground(ref hd, SpineMath.Offset(s.Pos[i + 1], tan, s.Width[i + 1] * 0.5f));
            }
            return cache;
        }

        /// <summary>A shape being drawn, dragged or parked: the spine in grade-band colors and two white walls, in the vanilla
        /// error color when it would be <paramref name="refused"/>.</summary>
        private void DrawShape(TrailOverlayQueue buffer, ShapeLines g, float alpha, bool refused = false)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            var edge = new UnityEngine.Color(1f, 1f, 1f, 0.6f);
            if (refused)
            {
                edge = PendingError();
                edge.a = 0.95f;
            }
            for (int i = 0; i < g.Seg.Length; i++)
            {
                UnityEngine.Color c = g.Seg[i];
                c.a = alpha;
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(g.Spine[i], g.Spine[i + 1]), 3f, round);
                buffer.DrawLine(edge, edge, 0f, projected, new Line3.Segment(g.R0[i], g.R1[i]), 0.8f, round);
                buffer.DrawLine(edge, edge, 0f, projected, new Line3.Segment(g.L0[i], g.L1[i]), 0.8f, round);
            }
            m_LinesShapes += 3 * g.Seg.Length;
        }

        private static readonly List<float3> s_SteepPts = new List<float3>();   // DrawSteepest's points (main thread only)

        /// <summary>The stretch that makes the rating as a thick bar with a white rim: a long one in the color of the rating, else the steepest
        /// window in the color of its ground (SteepBand). Every
        /// rim step first, then every color step: a rim drawn after a color step would cover its round cap (stacked arcs at close zoom).</summary>
        private static void DrawSteepest(TrailOverlayQueue buffer, ref TerrainHeightData hd, TrailShape s, TrailProfile p)
        {
            bool drop = p.DropDecides;
            float from = drop ? p.DropFromM : p.SteepFromM, to = drop ? p.DropToM : p.SteepToM;
            if (s == null || s.Count < 2 || !(to > from))
                return;
            UnityEngine.Color c = SlopeBandColors.SchemeColor((byte)(drop ? p.Band : p.SteepBand), drop ? p.DropGrade : p.MaxGrade, SlopeBandColors.EuNow);
            c.a = 1f;
            DrawBar(buffer, ref hd, s, TrailRules.Arc(s.Pos), from, to, c);
        }

        private static void DrawBar(TrailOverlayQueue buffer, ref TerrainHeightData hd, TrailShape s, float[] arc, float fromM, float toM, UnityEngine.Color c)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            var rim = new UnityEngine.Color(1f, 1f, 1f, 0.95f);
            const float stepM = 2f;
            s_SteepPts.Clear();
            s_SteepPts.Add(RunAreaEmit.Ground(ref hd, TrailRules.PointAt(s.Pos, arc, fromM)));
            for (float at = fromM + stepM; ; at += stepM)
            {
                float d = math.min(at, toM);
                s_SteepPts.Add(RunAreaEmit.Ground(ref hd, TrailRules.PointAt(s.Pos, arc, d)));
                if (d >= toM)
                    break;
            }
            for (int i = 1; i < s_SteepPts.Count; i++)
                buffer.DrawLine(rim, rim, 0f, projected, new Line3.Segment(s_SteepPts[i - 1], s_SteepPts[i]), 7f, round);
            for (int i = 1; i < s_SteepPts.Count; i++)
                buffer.DrawLine(c, c, 0f, projected, new Line3.Segment(s_SteepPts[i - 1], s_SteepPts[i]), 5f, round);
        }
    }
}
