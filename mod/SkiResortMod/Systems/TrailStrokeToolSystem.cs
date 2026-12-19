// The trail tool: draw a trail with a brush stroke, then edit it section by section with handles. A stroke stays pending (editable, not
// built, not charged) until Create (TrailStrokeToolSystem.Pending.cs).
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
        private const float ClickPixels = 6f;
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
            /// <summary>The kind and flags this readout was computed with (the fee, the skiers, the snow line). A dock change while
            /// drawing recomputes it (LiveStale).</summary>
            public byte Kind;
            public int Flags;
            /// <summary>The band and grade are the spine profile's estimate (the tooltip says "about"): the ring rater runs only once the
            /// stroke has held still RingSettleFrames, and on the release (TrailRules.RingDue).</summary>
            public bool Estimate;
            /// <summary>The resort building lots the corridor crosses (TrailLotRules, TrailStrokeToolSystem.Lots.cs; 0 = none) and the first
            /// one's prefab name and custom name (null = none): the readout's warning line.</summary>
            public int LotCount;
            public string LotPrefab, LotCustomName;
            /// <summary>The first lot is the Welcome Sign's (TrailLotKinds.NamedAsSign): the line names the sign, not the resort.</summary>
            public bool LotSign;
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
        private bool m_Game, m_Disabled;
        private ErrorLatch m_Error;
        private Mode m_Mode;
        private readonly List<float3> m_Raw = new List<float3>();   // x, z, size
        private int m_RawAtLive = -1, m_LiveFrame, m_Frame, m_DrawnVersion = -1, m_DrawnFrame, m_LiftsFrame = int.MinValue;
        private bool m_DrawnEu;   // the grading scheme m_Drawn was colored in
        private float3 m_Hit;
        private bool m_HasCursor;
        private float2 m_Cursor;
        private Vector2 m_RightDownAt;
        private bool m_RightDown;
        private float m_WidthM = DefaultWidthM;
        private readonly List<Drawn> m_Drawn = new List<Drawn>();
        private Entity m_ProfiledHover = Entity.Null;
        private int m_ProfiledVersion = -1;
        private readonly List<float2> m_LiftTops = new List<float2>(), m_LiftBottoms = new List<float2>();
        private readonly List<TrailShape> m_Shapes = new List<TrailShape>();
        private int m_ShapesVersion = -1;
        // a stroke's snap targets: the built trails, then the pending pieces (a stroke may branch off a piece it does not continue)
        private readonly List<TrailShape> m_StrokeTargets = new List<TrailShape>();
        private int m_TargetsVersion = -1, m_TargetsRevision = -1;
        // the stroke's own snaps (lift, trail, piece spine; pinned on release) and the pending piece ends it joins (TrailStrokeJoinRules)
        private SnapPoint m_PressSnap, m_EndPin, m_StartAhead, m_EndAhead;
        private StrokeJoin m_StartJoin = StrokeJoin.None, m_EndJoin = StrokeJoin.None;

        // the handle drag
        private Entity m_DragTrail = Entity.Null;
        private TrailShape m_DragBase;
        private int m_DragNode;
        private bool m_DragLeft, m_DragHeld;
        private int m_DragSelf = -1;

        /// <summary>The kind and flags the next stroke draws (groomed, no features; the hub and the dev trigger set others).</summary>
        internal byte Kind = TrailRules.TrailGroomed;
        internal int Flags;

        public override string toolID => "SkiResort Trail Tool";
        internal bool Active => m_ToolSystem != null && m_ToolSystem.activeTool == this;
        internal bool Drawing => m_Mode == Mode.Drawing;
        internal Mode ModeNow => m_Mode;
        internal float WidthM => m_WidthM;
        internal Live Current { get; private set; }

        /// <summary>The snaps of the stroke being drawn (the start from the press, the end from the cursor now).</summary>
        internal SnapPoint StartSnap { get; private set; }
        internal SnapPoint EndSnap { get; private set; }

        /// <summary>The trail under the cursor (not while drawing or dragging) and its rating (the ring rater), refund and name.</summary>
        internal Entity Hover { get; private set; } = Entity.Null;
        internal TrailProfile HoverProfile { get; private set; }
        internal SlopeBand HoverBand { get; private set; }
        internal float HoverGrade { get; private set; }
        internal int HoverRefund { get; private set; }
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

        /// <summary>Strokes finished this load (the dev report) and handle edits sent.</summary>
        internal int Strokes, Edits;

        protected override void OnCreate()
        {
            base.OnCreate();
            TakeLotsTypes();   // FIRSTSYNC: TrailStrokeToolSystem.Lots.cs
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SkiSnowLineOverlaySystem>();
            PendingCreate();
            Mod.Log.Info($"{nameof(TrailStrokeToolSystem)} created (trail tool: own ToolBaseSystem, terrain raycast only; brush stroke with snaps, " +
                         "pending until Create, node and edge handles, split / join / section cut, right-click delete, Ctrl+Z undo)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            Closed();
            m_Drawn.Clear();
            m_DrawnVersion = -1;
            m_ShapesVersion = -1;
            m_LiftsFrame = int.MinValue;
            Strokes = Edits = BowlStrokes = PendingCreated = PendingDiscarded = 0;
            AreaMode = false;
            ForgetLots();   // the lot warning's prefab table and lots belong to the city (TrailStrokeToolSystem.Lots.cs)
            if (m_Game)
                SkiLog.Armed(Tag, $"{Tag}: ARMED; a stroke stays pending until Create (Build key or the dock), Cancel or a close drops it; " +
                             $"width {TrailRules.MinWidthM:F0}-{TrailRules.MaxWidthM:F0} m (Ctrl + wheel), trails under " +
                             $"{TrailRules.MinLengthM:F0} m refused, undo {TrailRules.UndoDepth} steps (this session); snaps: lift stations within " +
                             $"{TrailEditRules.SnapLiftM:F0} m, trails where the corridors touch (both half widths + {TrailEditRules.TouchMarginM:F0} m); " +
                             $"a stroke that meets a pending piece's end joins it; handles within " +
                             $"{TrailEditRules.HandlePickM:F0} m; the tool never writes the terrain (own tool, raycast only)");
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
            Entity park = m_ParkOnStart;   // ActivatePark on a tool not yet running
            bool pick = m_ParkPickOnStart;   // BeginParkPick on a tool not yet running, the same reason
            m_ParkOnStart = Entity.Null;
            Closed();
            ParkPicking = pick && park == Entity.Null;
            if (park != Entity.Null && m_Trails != null && m_Trails.IsLiveTrail(park))
            {
                ParkTarget = park;
                m_ParkCtxVersion = -1;
            }
            m_DrawnVersion = -1;
        }

        protected override void OnStopRunning()
        {
            Closed();   // a stroke, a drag or a pending trail cut by a tool switch is dropped, never built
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

        /// <summary>The toggle key (TrailHotkeySystem): cycles closed -> trail tool -> bowl brush (the area mode) -> closed.</summary>
        internal void Toggle(string source)
        {
            if (!Active)
            {
                SetAreaMode(false, source);
                Activate(0f, source);
            }
            else if (!AreaMode)
            {
                SetAreaMode(true, source);
            }
            else
            {
                SetAreaMode(false, source);
                Deactivate(source);
            }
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
                return inputDeps;
            try
            {
                m_Frame++;
                RefreshTargets();
                UpdateInput();
                UpdatePendingReadout();   // TrailStrokeToolSystem.Pending.cs
                Draw();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                if (m_ZoomBarrier != null)
                    m_ZoomBarrier.blocked = false;
                m_Error.Fail(nameof(TrailStrokeToolSystem), ", the trail tool is off until the next load (saved trails are untouched)", e);
                try { Deactivate("exception"); } catch (Exception) { /* logged above */ }
            }
            return inputDeps;
        }

        private void Closed()
        {
            if (m_ZoomBarrier != null)
                m_ZoomBarrier.blocked = false;
            m_Mode = Mode.Idle;
            m_Raw.Clear();
            m_RawAtLive = -1;
            Current = null;
            m_RightDown = false;
            m_HasCursor = false;
            StartSnap = EndSnap = m_PressSnap = m_EndPin = m_StartAhead = m_EndAhead = SnapPoint.None(float2.zero);
            m_StartJoin = m_EndJoin = StrokeJoin.None;
            EndDrag();
            ClearHover();
            DiscardPendingOnClose();   // a pending trail is never built by a close (TrailStrokeToolSystem.Pending.cs)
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
                if (wheel != 0f)
                    m_WidthM = math.clamp(m_WidthM * (wheel > 0f ? SizeStep : 1f / SizeStep), TrailRules.MinWidthM, TrailRules.MaxWidthM);
            }
            bool overWorld = InputManager.instance.controlOverWorld;
            if (applyAction != null && applyAction.shouldBeEnabled != overWorld)
                applyAction.shouldBeEnabled = overWorld;   // the left button belongs to the tool over the world (no vanilla click-through)
            if (ctrl && keyboard.zKey.wasPressedThisFrame && overWorld && !InputManager.instance.hasInputFieldFocus && m_Mode == Mode.Idle &&
                !PendingUndo())   // the pending trail's steps first (TrailStrokeToolSystem.Pending.cs), then the built trails'
                m_Trails.RequestUndo("Ctrl+Z");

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
            if (ParkPicking)
            {
                UpdateParkPick(pressed);   // the dock's Park mode waits for a groomed trail (TrailStrokeToolSystem.ParkPick.cs)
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
                    if (shift)
                    {
                        if (HoverHandle == HandleKind.Node && Hover != Entity.Null)
                            SplitOrJoin();
                        break;   // a Shift click never starts a stroke
                    }
                    if (alt && Hover != Entity.Null && HoverHandle != HandleKind.None && !HoverIsBowl)
                    {
                        BeginInsert();
                        break;
                    }
                    if (HoverHandle == HandleKind.Node && Hover != Entity.Null)
                    {
                        BeginDrag(Mode.DragNode, Hover, HoverNode, false);
                        break;
                    }
                    if (HoverHandle == HandleKind.Edge && Hover != Entity.Null)
                    {
                        BeginDrag(Mode.DragEdge, Hover, HoverNode, HoverLeft);
                        break;
                    }
                    m_Mode = Mode.Drawing;
                    ClearHover();
                    RefreshLots("stroke start");   // the lots of our buildings the readout warns about (TrailStrokeToolSystem.Lots.cs)
                    m_PressSnap = TrailEditRules.SnapStart(m_Cursor, m_LiftTops, StrokeTargets(), -1, m_WidthM);
                    m_EndPin = SnapPoint.None(m_Cursor);
                    TrailRules.AddSegment(m_Raw, m_Cursor, m_Cursor, m_WidthM);
                    UpdateJoins();
                    break;
                case Mode.Drawing:
                    if (held)
                    {
                        if (m_HasCursor)
                        {
                            TrailRules.AddSegment(m_Raw, hadCursor ? last : m_Cursor, m_Cursor, m_WidthM);
                            m_EndPin = TrailEditRules.SnapEnd(m_Cursor, m_LiftBottoms, StrokeTargets(), -1, m_WidthM);
                            UpdateJoins();
                        }
                        if ((m_Raw.Count != m_RawAtLive || LiveStale) && m_Frame % LiveEveryFrames == 0)
                            Recompute(false);   // the profile's estimate: cheap at the readout cadence
                        else if (Current != null && TrailRules.RingDue(Current.Estimate, m_Raw.Count == m_RawAtLive && !LiveStale, m_Frame - m_LiveFrame))
                            Recompute(true);    // the stroke held still: the ring rater, once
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
                    if (click && m_Mode == Mode.Idle && HoverPiece >= 0)
                        PendingRightClick(shift);   // the pending trail: nothing charged, nothing refunded
                    else if (click && m_Mode == Mode.Idle && Hover != Entity.Null)
                    {
                        if (shift && HoverIsBowl)
                            m_Trails.ToolNotice("REFUSE_BOWL_EDIT");
                        else if (shift)
                            CutUnderCursor();
                        else
                            m_Trails.RequestDelete(Hover, "right click");
                    }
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
            m_Mode = Mode.Idle;
            UpdateJoins();
            StrokeJoin joinStart = m_StartJoin, joinEnd = m_EndJoin;
            SnapPoint start = StartPin, end = EndPin;   // an end that joins a pending piece is bridged by the join, never pinned
            List<float3> raw = TrailEditRules.SnapRaw(m_Raw, start, end);
            TrailShape shape = TrailRules.Smooth(raw);
            TrailEditRules.PinEnds(shape, start, end);
            int samples = m_Raw.Count;
            m_Raw.Clear();
            m_RawAtLive = -1;
            Current = null;
            StartSnap = EndSnap = m_PressSnap = m_EndPin = m_StartAhead = m_EndAhead = SnapPoint.None(float2.zero);
            m_StartJoin = m_EndJoin = StrokeJoin.None;
            Strokes++;
            string src = $"stroke {Strokes}, {samples} samples, start {(joinStart.Joined ? "piece" : start.Kind.ToString())}, " +
                         $"end {(joinEnd.Joined ? "piece" : end.Kind.ToString())}";
            BeginPending(shape, joinStart, joinEnd, src);   // pending until Create (TrailStrokeToolSystem.Pending.cs), never built on release
        }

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
            }
            return m_StrokeTargets;
        }

        /// <summary>The dock changed the kind or flags since the live readout.</summary>
        private bool LiveStale => Current != null && (Current.Kind != Kind || Current.Flags != Flags);

        /// <summary>The live readout of the stroke so far (the start snap applied, the end as drawn). <paramref name="rate"/>: with the
        /// ring rater, else the profile's estimate.</summary>
        private void Recompute(bool rate)
        {
            m_RawAtLive = m_Raw.Count;
            m_LiveFrame = m_Frame;
            TrailShape shape = TrailRules.Smooth(TrailEditRules.SnapRaw(m_Raw, StartPin, SnapPoint.None(float2.zero)));
            Current = shape == null ? null : Readout(shape, rate);
        }

        /// <summary>The readout of one shape with the dock's kind and flags: profile, fee, skiers, sign in range, winter snow shares (the
        /// stroke being drawn, the pending trail). <paramref name="rate"/> false: the band and grade are the profile's, marked Estimate (the
        /// ring rater is about a frame on a long trail, too much at every readout of a drag).</summary>
        private Live Readout(TrailShape shape, bool rate)
        {
            var live = new Live { Shape = shape, Refusal = TrailRules.Refusal(shape, m_Trails.MajorRoads()), Kind = Kind, Flags = Flags };
            Func<float2, float> height = Height();
            live.Profile = TrailRules.Profile(shape, height);
            // the band and steepest the built trail will show: the same ring rater the catalog and Create use
            SlopeBand ringBand = SlopeBand.Flat;
            float ringGrade = 0f;
            bool ringRated = rate && m_Trails.RateRing(shape, out ringBand, out ringGrade);
            TrailRules.RatingShown(live.Profile, ringRated, ringBand, ringGrade, out live.Band, out live.Grade);
            live.Estimate = !rate;
            live.Fee = TrailRules.Fee(Kind, Flags, live.Profile.AreaM2);
            live.CanPay = TrailRules.CanPay(m_Trails.CityMoney, live.Fee);
            live.SkiersPerDay = TrailRules.Capacity(live.Band, Kind, Flags, live.Profile.AreaM2);
            float[] arc = TrailRules.Arc(shape.Pos);
            float2 mid = TrailRules.PointAt(shape.Pos, arc, arc[arc.Length - 1] * 0.5f);
            live.HasGate = m_Ownership.TryNearestGateEntity(mid, out _, out float d) && d <= SkiRunOwnershipSystem.TetherMeters;
            if (height != null && m_SnowLine.TryWinterLines(out float snow, out float guns))
            {
                TrailRules.SnowShares(shape, height, snow, guns, out float nat, out float g);
                live.NaturalShare = nat;
                live.GunsShare = g;
            }
            LotsOf(live, shape);   // a crossed resort building lot: the readout's warning (TrailLotRules)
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
            m_DragBase = m_Trails.ShapeOf(trail);
            m_DragNode = node;
            m_DragLeft = left;
            m_DragSelf = m_Trails.IndexOf(trail);
            m_DragHeld = false;
            if (mode == Mode.DragEdge && (node == 0 || node == m_DragBase.Count - 1))
                m_DragHeld = TrailEditRules.Held(m_DragBase.Pos[node], node == 0, m_LiftTops, m_LiftBottoms, m_Shapes, m_DragSelf).Snapped;
            m_Mode = mode;
            DragPreview = null;
            DragWidthM = m_DragBase.Width[node];
            DragCharge = 0;
            ClearHover();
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
        }

        private void UpdateDrag()
        {
            TrailShape preview;
            if (m_Mode == Mode.DragNode)
            {
                float2 to = m_Cursor;
                int last = m_DragBase.Count - 1;
                if (m_DragNode == 0 || m_DragNode == last)
                {
                    // a built trail snaps to built trails only; a pending piece also to the other pieces (StrokeTargets)
                    List<TrailShape> targets = m_DragPiece >= 0 ? StrokeTargets() : m_Shapes;
                    int self = m_DragPiece >= 0 ? m_Shapes.Count + m_DragPiece : m_DragSelf;
                    float w = m_DragBase.Width[m_DragNode];
                    SnapPoint snap = m_DragNode == 0 ? TrailEditRules.SnapStart(to, m_LiftTops, targets, self, w)
                                                     : TrailEditRules.SnapEnd(to, m_LiftBottoms, targets, self, w);
                    EndSnap = snap;
                    to = snap.Pos;
                }
                preview = TrailEditRules.MoveNode(m_DragBase, m_DragNode, to, out int k);
                DragWidthM = preview != null ? preview.Width[k] : DragWidthM;
            }
            else
            {
                float drag = TrailEditRules.EdgeDragOf(m_DragBase, m_DragNode, m_DragLeft, m_Cursor);
                preview = TrailEditRules.EdgeDrag(m_DragBase, m_DragNode, m_DragLeft, drag, m_DragHeld, out int k, out float _);
                DragWidthM = preview != null ? preview.Width[k] : DragWidthM;
            }
            DragPreview = preview;
            if (preview != null && m_Trails.IsLiveTrail(m_DragTrail))
            {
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
            m_DragBase = null;
            m_DragSelf = -1;
            DragPreview = null;
            DragCharge = 0;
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
                return p != null && k >= 0 && k < p.Count && TrailEditRules.EndJoins(TrailEditRules.SnapToTrail(p.Pos[k], m_Pending.Pieces, HoverPiece, false), k);
            }
            if (Hover == Entity.Null || !m_Trails.IsLiveTrail(Hover))
                return false;
            TrailShape s = m_Trails.ShapeOf(Hover);
            return s != null && k >= 0 && k < s.Count && TrailEditRules.EndJoins(TrailEditRules.SnapToTrail(s.Pos[k], m_Shapes, m_Trails.IndexOf(Hover), false), k);
        }

        /// <summary>Shift + right click on a trail: cut the section under the cursor out (between its two control nodes).</summary>
        private void CutUnderCursor()
        {
            TrailShape s = m_Trails.ShapeOf(Hover);
            TrailRules.DistanceToSpine(s, m_Cursor, out float at, out float _);
            TrailEditRules.SectionAt(s, at, out int from, out int to);
            m_Trails.RequestCut(Hover, from, to, "Shift+right click");
        }

        private void UpdateHover()
        {
            if (UpdatePendingHover())
                return;   // a handle or the body of the pending trail wins over the built trails under it
            Entity best = Entity.Null, bowl = Entity.Null;
            float bestD = float.MaxValue;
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
                    // a handle on a wall lies on the edge: reach half the width + the pick distance
                    if (TrailRules.Hits(trails[i].Shape, m_Cursor, math.max(HoverMarginM, TrailEditRules.HandlePickM), out float d) && d < bestD)
                    {
                        bestD = d;
                        best = trails[i].Entity;
                    }
                }
            }
            TrailShape shape = best != Entity.Null ? m_Trails.ShapeOf(best) : null;
            if (shape != null)
                PickHandle(shape);
            if (shape == null || HoverHandle == HandleKind.None)
            {
                if (bowl == Entity.Null)
                {
                    ClearHover();   // nothing, or beside the trail in the handle margin, on no handle: not a hover
                    return;
                }
                best = bowl;   // a bowl shows no handles: a body hover (right click deletes it)
                shape = m_Trails.ShapeOf(bowl);
                HoverHandle = HandleKind.Body;
                HoverNode = -1;
            }
            HoverIsBowl = best == bowl;
            SetHover(best, shape);
        }

        /// <summary>The hovered trail's readout (profile, rating, refund, name), recomputed when the trail or Version changed.</summary>
        private void SetHover(Entity best, TrailShape shape)
        {
            if (best == m_ProfiledHover && m_ProfiledVersion == m_Trails.Version)
                return;
            m_ProfiledHover = best;
            m_ProfiledVersion = m_Trails.Version;
            Hover = best;
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(best);
            HoverRefund = TrailRules.Refund(t.m_Paid);
            HoverProfile = m_Trails.ProfileOf(shape);
            // the hovered trail reads the ring rater's band (the hub's); a pinned band is what the catalog shows until an edit
            if (TrailEditRules.PinnedBand(t.m_Flags, t.m_Rating, out SlopeBand pinned))
            {
                HoverBand = pinned;
                HoverGrade = HoverProfile.MaxGrade;
                HoverPinned = true;
            }
            else
            {
                HoverPinned = false;
                SlopeBand band;
                float grade;
                bool rated = HoverIsBowl ? m_Trails.RateBowl(best, out band, out grade) : m_Trails.RateRing(shape, out band, out grade);
                TrailRules.RatingShown(HoverProfile, rated, band, grade, out SlopeBand shownBand, out float shownGrade);
                HoverBand = shownBand;
                HoverGrade = shownGrade;
            }
            HoverHasName = EntityManager.HasComponent<SkiRunName>(best);
            HoverName = HoverHasName ? EntityManager.GetComponentData<SkiRunName>(best) : default;
            HoverCustomName = World.GetOrCreateSystemManaged<Game.UI.NameSystem>().TryGetCustomName(best, out string custom) ? custom : null;
        }

        /// <summary>The handle under the cursor: the nearest node or wall point within HandlePickM, else the trail body when the cursor is
        /// on it, else none (the cursor is beside the trail, in the pick margin).</summary>
        private void PickHandle(TrailShape s)
        {
            HoverHandle = HandleKind.None;
            HoverNode = -1;
            float best = TrailEditRules.HandlePickM;
            int[] nodes = TrailEditRules.Controls(s);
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
            foreach (int k in nodes)
            {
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

        private void Draw()
        {
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
            deps.Complete();
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            if (m_DrawnVersion != m_Trails.Version || m_Frame - m_DrawnFrame >= RedrawEveryFrames || m_DrawnEu != SkiRunDrawFeedbackSystem.EuNow)
                BuildDrawn(ref hd);
            var edge = new UnityEngine.Color(1f, 1f, 1f, 0.45f);
            var edgeHover = new UnityEngine.Color(1f, 0.35f, 0.25f, 0.95f);
            for (int t = 0; t < m_Drawn.Count; t++)
            {
                Drawn d = m_Drawn[t];
                if (d.Entity == m_DragTrail)
                    continue;   // the preview stands for it
                bool hover = d.Entity == Hover;
                UnityEngine.Color e = hover ? edgeHover : edge;
                for (int i = 1; i < d.Spine.Length; i++)
                {
                    buffer.DrawLine(d.Colors[i], d.Colors[i], 0f, projected, new Line3.Segment(d.Spine[i - 1], d.Spine[i]), hover ? 3.5f : 2.5f, round);
                    buffer.DrawLine(e, e, 0f, projected, new Line3.Segment(d.Left[i - 1], d.Left[i]), hover ? 1.4f : 0.8f, round);
                    buffer.DrawLine(e, e, 0f, projected, new Line3.Segment(d.Right[i - 1], d.Right[i]), hover ? 1.4f : 0.8f, round);
                }
            }
            DrawJunctions(buffer, ref hd);
            DrawBowls(buffer, ref hd);
            if (ParkPicking)
            {
                DrawParkPick(buffer, ref hd);   // the trail under the cursor, green when it can be a park
                return;
            }
            if (ParkMode)
            {
                DrawPark(buffer, ref hd);   // the park mode draws its trail, its features and the candidate only
                return;
            }
            if (m_HasCursor && m_Mode != Mode.DragNode && m_Mode != Mode.DragEdge &&
                ((HoverHandle != HandleKind.Node && HoverHandle != HandleKind.Edge) || HoverPendingEnd))
            {
                // The cursor: a ring of the trail width (our stand-in for the vanilla brush outline); a pending end draws on from there.
                var ring = new UnityEngine.Color(1f, 1f, 1f, m_Mode == Mode.Drawing ? 0.9f : 0.6f);
                buffer.DrawCircle(ring, new UnityEngine.Color(1f, 1f, 1f, 0.06f), math.clamp(m_WidthM * 0.02f, 0.4f, 3f), projected,
                                  new float2(0f, 1f), m_Hit, m_WidthM);
            }
            if (AreaMode)
                return;   // the bowl brush draws the bowls only (DrawBowls)
            DrawPending(buffer, ref hd);   // the pending trail in the vanilla preview tint (TrailStrokeToolSystem.Pending.cs)
            if (Hover != Entity.Null && m_Mode == Mode.Idle && !HoverIsBowl && m_Trails.IsLiveTrail(Hover))
            {
                TrailShape hs = m_Trails.ShapeOf(Hover);
                DrawSteepest(buffer, ref hd, hs, HoverProfile);
                DrawHandles(buffer, ref hd, hs);
            }
            if (m_Mode == Mode.DragNode || m_Mode == Mode.DragEdge)
            {
                if (DragPreview != null)
                {
                    if (m_DragPiece >= 0)
                        DrawPendingPiece(buffer, ref hd, DragPreview);   // a pending piece keeps its pending look while dragged
                    else
                        DrawShape(buffer, ref hd, DragPreview, 0.95f);
                    DrawHandles(buffer, ref hd, DragPreview);
                }
                DrawSnap(buffer, ref hd, EndSnap);
                return;
            }
            if (m_Mode != Mode.Drawing)
                return;
            DrawSnap(buffer, ref hd, StartSnap);
            DrawSnap(buffer, ref hd, EndSnap);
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

        /// <summary>The handles of a trail: a filled dot on each control node, a smaller one on each wall at the node; the one under the
        /// cursor brighter.</summary>
        private void DrawHandles(OverlayRenderSystem.Buffer buffer, ref TerrainHeightData hd, TrailShape s)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var node = new UnityEngine.Color(0.3f, 0.6f, 1f, 0.95f);
            var wall = new UnityEngine.Color(1f, 1f, 1f, 0.85f);
            var hot = new UnityEngine.Color(1f, 0.85f, 0.2f, 1f);
            foreach (int k in TrailEditRules.Controls(s))
            {
                bool hotNode = HoverHandle == HandleKind.Node && HoverNode == k;
                UnityEngine.Color c = hotNode ? hot : node;
                buffer.DrawCircle(c, c, 0f, projected, new float2(0f, 1f), RunAreaEmit.Ground(ref hd, s.Pos[k]), hotNode ? 7f : 5f);
                for (int side = 0; side < 2; side++)
                {
                    bool left = side == 0;
                    bool hotEdge = HoverHandle == HandleKind.Edge && HoverNode == k && HoverLeft == left;
                    UnityEngine.Color w = hotEdge ? hot : wall;
                    buffer.DrawCircle(w, w, 0f, projected, new float2(0f, 1f), RunAreaEmit.Ground(ref hd, TrailEditRules.EdgePoint(s, k, left)),
                                      hotEdge ? 5f : 3.5f);
                }
            }
        }

        private void DrawJunctions(OverlayRenderSystem.Buffer buffer, ref TerrainHeightData hd)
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
        private static void DrawSnap(OverlayRenderSystem.Buffer buffer, ref TerrainHeightData hd, SnapPoint snap)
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
            bool eu = m_DrawnEu = SkiRunDrawFeedbackSystem.EuNow;   // the stretches in the shown grading scheme (SchemeColor)
            m_Drawn.Clear();
            BuildDrawnBowls(ref hd);
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            for (int t = 0; t < trails.Count; t++)
            {
                if (trails[t].Trail.m_Kind == TrailRules.TrailBowl)
                    continue;   // a bowl draws as its outline (DrawBowls), not as a corridor around its fall line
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
                        UnityEngine.Color c = SkiRunDrawFeedbackSystem.SchemeColor((byte)SkiSlopeClassifier.BandOf(grade), grade, eu);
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
            bool eu = SkiRunDrawFeedbackSystem.EuNow;
            for (int i = 1; i < s.Count; i++)
            {
                float3 a = RunAreaEmit.Ground(ref hd, s.Pos[i - 1]);
                float3 b = RunAreaEmit.Ground(ref hd, s.Pos[i]);
                float run = math.distance(a.xz, b.xz);
                float grade = run > 0.5f ? math.abs(a.y - b.y) / run : 0f;
                UnityEngine.Color c = SkiRunDrawFeedbackSystem.SchemeColor((byte)SkiSlopeClassifier.BandOf(grade), grade, eu);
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
            UnityEngine.Color c = SkiRunDrawFeedbackSystem.SchemeColor((byte)p.Band, p.MaxGrade, SkiRunDrawFeedbackSystem.EuNow);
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
