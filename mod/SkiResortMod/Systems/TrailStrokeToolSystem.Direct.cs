// The trail tool's press, pick and build on release, the partial of TrailStrokeToolSystem (rules: TrailPressRules, pure).
//   * Build on release (the dock's check, on at start): a released stroke is sent to Create in the same update, a cat track as soon as its
//     grade is solved. A refused stroke is dropped and the cursor says why; nothing was charged. Off: strokes wait for Create.
//   * The picked trail: a click on a trail, or a row's Edit. Only it shows handles; Op is the act of the dock's bar that waits for a press.
//   * A right click undoes a step the tool built since it opened (TrailSystem.UndoTopByTool), Ctrl+Z any step of this session.
// Logs: "Trail tool [pick]" and "[direct]" on player actions. Engine notes: EngineNotes/TrailStrokeToolSystem.Direct.md

using Game.Input;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private TrailPressOn m_PressOn;
        private Entity m_PressTrail = Entity.Null;     // the trail under the press of the stroke being drawn
        private UnityEngine.Vector2 m_PressAt;
        private float m_PressPx, m_PressTime;
        private UnityEngine.Vector3 m_PressCamera;
        private bool m_PressPanned;                    // the camera moved during the press: the stroke grows under a still mouse
        private Entity m_PickOnStart = Entity.Null;    // PickTrail on a tool not yet running (OnStartRunning ends with Closed)
        private int m_OpenSerial;                      // TrailSystem.UndoSerial when the tool opened
        private bool m_CancelKeyOn;
        private bool m_FocusLost;

        /// <summary>A released stroke is built at once. Off: it waits for Create, so several strokes make one build. Kept for the session.</summary>
        internal bool BuildOnRelease { get; private set; } = true;
        /// <summary>The dock's Keep to row: the hardest band a new trail may get (Green, Blue or Black), Flat = any. Kept for the session. It blocks
        /// nothing: the readout counts to its end.</summary>
        internal SlopeBand TargetBand { get; private set; }
        /// <summary>The picked trail: it alone shows handles and takes edits.</summary>
        internal Entity Picked { get; private set; } = Entity.Null;
        internal bool PickedIsBowl { get; private set; }
        /// <summary>The act of the bar that waits for a press on the picked trail.</summary>
        internal TrailOp Op { get; private set; }

        /// <summary>The last step is the tool's own, from this opening: a right click may take it back. A change made in the hub is never such a step.</summary>
        internal bool CanUndoBuilt => m_Trails != null && m_Trails.UndoTopByTool > m_OpenSerial;

        /// <summary>The dock's check. It cannot go on while strokes wait: they would all be built and paid at that click.</summary>
        internal string SetBuildOnRelease(bool on, string source)
        {
            if (BuildOnRelease == on)
                return "no change";
            string r = on && HasPending ? $"refused: {m_Pending.Count} stroke(s) wait for Create" : on ? "on" : "off";
            if (!(on && HasPending))
                BuildOnRelease = on;
            Mod.Log.Info($"{Tag} [direct] build on release {r} ({source})");
            return r;
        }

        internal void SetTarget(int band, string source)
        {
            SlopeBand target = band >= (int)SlopeBand.Green && band <= (int)SlopeBand.Black ? (SlopeBand)band : SlopeBand.Flat;
            if (target == TargetBand)
                return;
            TargetBand = target;
            Mod.Log.Info($"{Tag} [direct] keep to {(target == SlopeBand.Flat ? "any" : target.ToString())} ({source})");
        }

        // ------------------------------------------------------------------------------------------------------------ pick

        /// <summary>Picks a trail or bowl (Null: none). Before the tool runs, OnStartRunning takes it.</summary>
        internal void PickTrail(Entity trail, string source)
        {
            if (!Active || !Enabled)
                m_PickOnStart = trail;
            if (trail != Entity.Null && !m_Trails.IsLiveTrail(trail))
                trail = Entity.Null;
            Op = TrailOp.None;
            if (trail == Picked)
                return;
            Picked = trail;
            PickedIsBowl = trail != Entity.Null && EntityManager.GetComponentData<SkiTrail>(trail).m_Kind == TrailRules.TrailBowl;
            Mod.Log.Info($"{Tag} [pick] {(trail == Entity.Null ? "none" : SkiLog.Ent(trail))} ({source})");
        }

        /// <summary>The bar's Split, Cut and Add point: waits for a press on the picked trail; the same act again takes it off.</summary>
        internal string SetOp(TrailOp op, string source)
        {
            if (op == Op || Picked == Entity.Null || PickedIsBowl)
                op = TrailOp.None;
            Op = op;
            Mod.Log.Info($"{Tag} [pick] act {op} ({source})");
            return "act " + op;
        }

        private TrailShape PickedShape()
        {
            if (Hover == Picked)
                return HoverShapeOf(Picked);
            if (m_PickedShape == null || m_PickedShapeOf != Picked || m_PickedShapeVersion != m_Trails.Version)
            {
                m_PickedShape = m_Trails.ShapeOf(Picked);
                m_PickedShapeOf = Picked;
                m_PickedShapeVersion = m_Trails.Version;
            }
            return m_PickedShape;
        }
        private TrailShape m_PickedShape;
        private Entity m_PickedShapeOf = Entity.Null;
        private int m_PickedShapeVersion = -1;

        /// <summary>The cursor is on a handle of the picked trail (its body counts as any trail's: the nearest one is hovered).</summary>
        private bool PickPickedHandle(out TrailShape shape)
        {
            shape = null;
            if (Picked == Entity.Null || PickedIsBowl)
                return false;
            TrailShape s = PickedShape();
            if (!TrailRules.Hits(s, m_Cursor, TrailEditRules.HandleReachM(m_HandleScale), out float _))
                return false;
            PickHandle(s, true);
            if (HoverHandle != HandleKind.Node && HoverHandle != HandleKind.Edge && Op == TrailOp.None)
                return false;
            if (HoverHandle == HandleKind.None)
                return false;
            shape = s;   // with an act waiting, the whole body of the picked trail takes the press
            return true;
        }

        private TrailPressOn PressOn()
        {
            if (Hover == Entity.Null)
                return TrailPressOn.Ground;
            if (Hover != Picked)
                return HoverIsBowl ? TrailPressOn.Bowl : TrailPressOn.Trail;
            if (HoverIsBowl)
                return TrailPressOn.PickedBody;
            return HoverHandle == HandleKind.Node ? (HoverBuiltEnd ? TrailPressOn.PickedEnd : TrailPressOn.PickedNode)
                : HoverHandle == HandleKind.Edge ? TrailPressOn.PickedEdge : TrailPressOn.PickedBody;
        }

        // ------------------------------------------------------------------------------------------------------------ press and click

        /// <summary>A left press over the world. True: it starts a stroke.</summary>
        private bool BeginPress(UnityEngine.InputSystem.Mouse mouse, bool shift, bool alt)
        {
            m_PressOn = PressOn();
            m_PressTrail = Hover;
            StartPress(mouse);
            switch (TrailPressRules.Press(m_PressOn, Op, shift, alt && !HoverIsBowl))
            {
                case TrailPressAct.Stroke:
                    return true;
                case TrailPressAct.Pick:
                    PickTrail(Hover, "press");
                    break;
                case TrailPressAct.MoveNode:
                    BeginDrag(Mode.DragNode, Hover, HoverNode, false);
                    break;
                case TrailPressAct.MoveEdge:
                    BeginDrag(Mode.DragEdge, Hover, HoverNode, HoverLeft);
                    break;
                case TrailPressAct.AddPoint:
                    Op = TrailOp.None;
                    BeginInsert();
                    break;
                case TrailPressAct.SplitOrJoin:
                    SplitOrJoin();
                    break;
                case TrailPressAct.SplitHere:
                    Op = TrailOp.None;
                    TrailRules.DistanceToSpine(m_Trails.ShapeOf(Hover), m_Cursor, out float at, out float _);
                    m_Trails.RequestSplitAt(Hover, at, "bar");
                    break;
                case TrailPressAct.CutHere:
                    Op = TrailOp.None;
                    CutUnderCursor("bar");
                    break;
            }
            return false;
        }

        private void StartPress(UnityEngine.InputSystem.Mouse mouse)
        {
            m_PressAt = mouse.position.ReadValue();
            m_PressPx = 0f;
            m_PressTime = UnityEngine.Time.unscaledTime;
            m_PressCamera = CameraAt;
            m_PressPanned = false;
        }

        private UnityEngine.Vector3 CameraAt => m_Camera.activeCameraController != null ? m_Camera.activeCameraController.position : default;

        /// <summary>The farthest the mouse went from the press (a stroke or a drag in progress), and whether the camera moved.</summary>
        private void TrackPress(UnityEngine.InputSystem.Mouse mouse)
        {
            m_PressPx = math.max(m_PressPx, (mouse.position.ReadValue() - m_PressAt).magnitude);
            m_PressPanned |= (CameraAt - m_PressCamera).sqrMagnitude > 1f;
        }

        private bool PressWasClick => TrailPressRules.IsClick(m_PressOn, m_PressPx, UnityEngine.Time.unscaledTime - m_PressTime, m_Raw.Count, m_PressPanned);

        private void ClickOn()
        {
            switch (TrailPressRules.Click(m_PressOn, Picked != Entity.Null))
            {
                case TrailClickAct.Pick:
                    PickTrail(m_PressTrail, "click");
                    break;
                case TrailClickAct.Unpick:
                    PickTrail(Entity.Null, "click on the ground");
                    break;
                case TrailClickAct.TooShort:
                    if (!HasPending)
                        m_Trails.ToolNotice("REFUSE_SHORT");
                    break;
            }
        }

        /// <summary>Esc drops the stroke, the drag or the waiting act and the tool stays open. The Cancel action takes Esc from the game's own
        /// Back only while there is something to drop, and until the key is up again.</summary>
        private void UpdateCancelKey(UnityEngine.InputSystem.Keyboard keyboard)
        {
            bool esc = keyboard != null && keyboard.escapeKey.isPressed;
            bool busy = m_Mode != Mode.Idle || Op != TrailOp.None;
            bool on = busy || (m_CancelKeyOn && esc);
            if (cancelAction != null && cancelAction.shouldBeEnabled != on)
                cancelAction.shouldBeEnabled = on;
            m_CancelKeyOn = on;
            if (!busy || keyboard == null || !keyboard.escapeKey.wasPressedThisFrame)
                return;
            DropHeld("Esc");
        }

        /// <summary>The stroke, bowl stroke or drag in the hand goes, else the waiting act. Nothing is built or changed.</summary>
        private void DropHeld(string source)
        {
            if (AreaMode && m_Mode == Mode.Drawing)
            {
                m_Mode = Mode.Idle;
                AreaClosed();
                Mod.Log.Info($"{Tag} [direct] the bowl stroke is dropped ({source})");
                return;
            }
            RightClick(true, false, false, source);
        }

        /// <summary>The window lost the focus (Alt + Tab, a click on another screen). Unity then reads every button as up, which would look like the
        /// release of the stroke (InputManager.mouseOnScreen goes false with it, 1.7.0f1). A release over the hub is a real one and builds.</summary>
        protected override void OnFocusChanged(bool hasfocus)
        {
            base.OnFocusChanged(hasfocus);
            m_FocusLost |= !hasfocus;
        }

        private void UpdateFocus()
        {
            if (!m_FocusLost)
                return;
            m_FocusLost = false;
            m_RightDown = false;   // nor is it a right click
            if (m_Mode != Mode.Idle)
                DropHeld("the window lost the focus");
        }

        private void CancelKeyOff()
        {
            m_CancelKeyOn = false;
            if (cancelAction != null)
                cancelAction.shouldBeEnabled = false;
        }

        // ------------------------------------------------------------------------------------------------------------ build on release

        /// <summary>Every update with "Build on release" on: the released strokes go to Create once their grade is known (a cat track), a refused
        /// one is dropped with its reason at the cursor.</summary>
        private void UpdateDirect()
        {
            if (!BuildOnRelease || !HasPending)
                return;
            bool busy = m_Mode != Mode.Idle || CatCreateInFlight;
            string block = busy ? null : BlockNow();
            if (TrailPressRules.Next(busy, CatTrackMode && Solving(), block) == DirectBuild.Wait)
                return;
            BuildReleasedNow("release");
        }

        private string BlockNow() =>
            TrailPending.Blocker(m_Pending.Pieces, BuildKind, 0, m_Trails.CityMoney, m_Trails.MajorRoads(), m_Trails.Land(), PricedFn, out int _, m_LandVerdicts, PieceFlagsFn);

        private bool Solving()
        {
            if (m_Book.Count < m_Pending.Count)
                return true;
            foreach (TrackPieceGrade e in m_Book.Entries)
                if (!e.Quick || e.Checking)
                    return true;
            return false;
        }

        /// <summary>Sends every released stroke to Create now. A refused one goes and the others are tried again. Also called when the tool closes
        /// or changes its mode while a grade is still worked out: the stroke was let go, so it is built or says why not.</summary>
        private void BuildReleasedNow(string source)
        {
            if (!BuildOnRelease || !HasPending || CatCreateInFlight)
                return;   // in flight: every piece is with TrailSystem, which builds it with the tool closed too
            if (m_Mode != Mode.Idle)
                DropHeld(source);   // the next stroke, still in the hand; it must not take the released one with it
            while (HasPending)
            {
                int n = m_Pending.Count;
                string r = CreatePending(source);
                if (!HasPending || CatCreateInFlight)
                    return;
                Mod.Log.Info($"{Tag} [direct] stroke dropped, nothing charged: {r} ({source})");
                if (n == 1)
                    break;
                m_Pending.Apply(RefusedPiece());   // no shape in its place: it goes
            }
            DropPending();
        }

        /// <summary>The piece a refused Create is about: the first one that cannot be built alone, else the one the grade refusal showed.</summary>
        private int RefusedPiece()
        {
            for (int i = 0; i < m_Pending.Count; i++)
                if (TrailRules.Refusal(m_Pending[i], m_Trails.MajorRoads()) != null || CityLand.Refusal(m_Trails.Land(), m_Pending[i]) != null)
                    return i;
            return math.clamp(m_FocusPiece, 0, m_Pending.Count - 1);
        }
    }
}
