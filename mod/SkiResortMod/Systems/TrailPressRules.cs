// The trail tool's left button (pure; tests/TrailBatch TB-PR*). The tool draws: a press on any ground or trail starts a stroke, which builds
// when the button comes up (DirectBuild). A press and release on one spot is a click: it picks the trail there. Only the picked trail shows
// handles and takes edits: drag a point or an edge, or one of the bar's acts (TrailOp: Split, Cut, Add point), which waits for one press on it.
// The old gestures stay as short ways on the picked trail (Shift + click, Alt + drag, Shift + right click); on another trail they pick it.
// The right click is TrailRightClick (TrailPendingRules.cs).

namespace SkiResortMod.Systems
{
    /// <summary>What lies under the cursor. The Picked values are the picked trail's handles and body, Trail and Bowl any other one.</summary>
    public enum TrailPressOn : byte { Ground, Trail, Bowl, PickedBody, PickedNode, PickedEnd, PickedEdge }

    /// <summary>An act of the picked trail's bar. It waits for one press on that trail.</summary>
    public enum TrailOp : byte { None, Split, Cut, Point }

    /// <summary>What a left press does.</summary>
    public enum TrailPressAct : byte { None, Stroke, MoveNode, MoveEdge, AddPoint, SplitOrJoin, SplitHere, CutHere, Pick }

    /// <summary>What a click does (a press that drew nothing).</summary>
    public enum TrailClickAct : byte { None, Pick, Unpick, TooShort }

    /// <summary>What a released stroke does while the tool builds on release.</summary>
    public enum DirectBuild : byte { Wait, Build, Drop }

    /// <summary>What the Delete key does in the trail tool.</summary>
    public enum TrailDeleteAct : byte { None, DeletePicked, CancelPending }

    /// <summary>A click of the game's bulldozer on a trail (TrailBulldozeSystem): the button went down and came up on the same trail, and the
    /// mouse stayed on its spot. A press on anything else, or a drag over trees that ends on a trail, never deletes one.</summary>
    public struct TrailBulldozeClick
    {
        private long m_Held;   // the trail's id, 0 = none

        /// <summary>One frame. True: the held trail is to be deleted.</summary>
        public bool Step(long hover, bool pressed, bool held, float movedPx)
        {
            if (pressed)
                m_Held = hover;
            else if (hover != m_Held || movedPx > TrailRightClick.ClickPixels)
                m_Held = 0;
            if (held)
                return false;
            bool click = m_Held != 0;
            m_Held = 0;
            return click;
        }
    }

    public static class TrailPressRules
    {
        public static bool OnPicked(TrailPressOn on) => on >= TrailPressOn.PickedBody;

        public static TrailPressAct Press(TrailPressOn on, TrailOp op, bool shift, bool alt)
        {
            bool other = on == TrailPressOn.Trail || on == TrailPressOn.Bowl;
            if (op != TrailOp.None)
                return OnPicked(on) ? op == TrailOp.Split ? TrailPressAct.SplitHere : op == TrailOp.Cut ? TrailPressAct.CutHere : TrailPressAct.AddPoint
                    : other ? TrailPressAct.Pick : TrailPressAct.None;
            if (shift)   // a Shift click never starts a stroke
                return on == TrailPressOn.PickedNode || on == TrailPressOn.PickedEnd ? TrailPressAct.SplitOrJoin
                    : other ? TrailPressAct.Pick : TrailPressAct.None;
            if (alt && on != TrailPressOn.Ground)
                return on == TrailPressOn.PickedEnd ? TrailPressAct.MoveNode : other ? TrailPressAct.Pick : TrailPressAct.AddPoint;
            return on == TrailPressOn.PickedNode ? TrailPressAct.MoveNode : on == TrailPressOn.PickedEdge ? TrailPressAct.MoveEdge : TrailPressAct.Stroke;
        }

        /// <summary>Was the released press a click? It stayed on its spot, and it was short, drew nothing (one raw sample) or began on a trail:
        /// a long still press between two snap targets must not build a trail from one to the other, and a slow press on a trail means that
        /// trail. From far away 6 pixels are a whole trail. <paramref name="panned"/>: the camera moved, which draws a stroke under a still mouse.</summary>
        public static bool IsClick(TrailPressOn on, float movedPx, float heldS, int samples, bool panned = false) =>
            movedPx <= TrailRightClick.ClickPixels && (on != TrailPressOn.Ground && !panned || heldS <= TrailRightClick.TapSeconds || samples <= 1);

        /// <summary>The Delete key. It counts wherever the mouse is, since the dock shows it, but never while the player types in a text field or
        /// holds a stroke or a handle (<paramref name="idle"/> false). In park mode the player means a feature. <paramref name="waits"/>: a drawn
        /// trail waits for Create. It goes first, as the dock shows Create and Cancel then, and a picked trail stays.</summary>
        public static TrailDeleteAct DeleteKey(bool typing, bool idle, bool park, bool picked, bool waits) =>
            typing || !idle || park ? TrailDeleteAct.None
            : waits ? TrailDeleteAct.CancelPending
            : picked ? TrailDeleteAct.DeletePicked : TrailDeleteAct.None;

        /// <summary>A press that became a stroke came up on one spot. <paramref name="on"/>: what lay under the press.
        /// <paramref name="picked"/>: a trail is picked.</summary>
        public static TrailClickAct Click(TrailPressOn on, bool picked) =>
            on == TrailPressOn.Trail || on == TrailPressOn.Bowl ? TrailClickAct.Pick
            : OnPicked(on) ? TrailClickAct.None
            : picked ? TrailClickAct.Unpick : TrailClickAct.TooShort;

        /// <summary>A released stroke, every update until it is built or dropped. <paramref name="busy"/>: the next stroke is being drawn, or a
        /// create is out. <paramref name="solving"/>: a cat track's grade is not known yet. <paramref name="block"/>: why it cannot be built.
        /// A refused stroke is dropped, never kept.</summary>
        public static DirectBuild Next(bool busy, bool solving, string block) =>
            busy ? DirectBuild.Wait : block != null ? DirectBuild.Drop : solving ? DirectBuild.Wait : DirectBuild.Build;
    }
}
