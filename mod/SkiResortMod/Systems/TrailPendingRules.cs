// The trail tool's pending trail. "Build on release" (the default): a released stroke passes through here, built or dropped at once
// (TrailPressRules.Next). Off: it stays, editable with handles, until Create; Cancel, Esc or a close discard it. No charge before Create.
// Pure: the pieces (a split or a section cut makes two), their edit history for Ctrl+Z, and the rule that blocks Create. The tool
// (TrailStrokeToolSystem.Pending.cs) drives it with the pure edit rules a built trail uses (TrailEditRules); tests/TrailBatch TB-PD*.
// A stroke joins the piece whose end it meets (TrailStrokeJoinRules), else it is one more piece. Each stroke and edit is one step back
// (Ctrl+Z or a right click), all kept; past them the first stroke goes. Only Ctrl+Z goes on to the built trails (TrailRightClick).
// Create is blocked by the first refusal of any piece (TrailRules.Refusal), an unknown kind, or a total fee the city cannot pay.
// Never saved: it lives in the tool only. A load, a tool switch (but to the map tile purchase) or a mode change drops it.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed class TrailPending
    {
        private readonly List<TrailShape> m_Pieces = new List<TrailShape>();
        private readonly List<TrailShape[]> m_History = new List<TrailShape[]>();

        /// <summary>The pending pieces (0 = nothing pending).</summary>
        public int Count => m_Pieces.Count;
        public TrailShape this[int i] => m_Pieces[i];
        public IReadOnlyList<TrailShape> Pieces => m_Pieces;
        /// <summary>Steps back before the pending trail is its first stroke. Not capped: a dropped old step would leave several strokes
        /// for the last step back to discard at once.</summary>
        public int UndoDepth => m_History.Count;
        /// <summary>A partly built graded create took the steps away (RemoveBuilt): the pieces under the oldest step may be several
        /// strokes, so no step back discards them (only Cancel).</summary>
        public bool StepsLost { get; private set; }
        /// <summary>Bumped on every change (the tool recomputes its readout and redraw on it).</summary>
        public int Revision { get; private set; }

        /// <summary>A released stroke that joins no piece: one more piece (AddStroke with no join).</summary>
        public bool AddStroke(TrailShape stroke) => AddStroke(stroke, StrokeJoin.None, StrokeJoin.None, out int _);

        /// <summary>A released stroke: true when it made a shape (two points or more). Its start joins <paramref name="atStart"/>'s piece
        /// and its end <paramref name="atEnd"/>'s (TrailStrokeJoinRules.Compose); with no join it is one more piece. The pieces as they were
        /// are one history step back, so Ctrl+Z takes back exactly this stroke; after a cut of every piece the old steps go.
        /// <paramref name="focus"/> = the piece that holds the stroke now. False (a click, nothing drawn): nothing changes.</summary>
        public bool AddStroke(TrailShape stroke, StrokeJoin atStart, StrokeJoin atEnd, out int focus)
        {
            focus = -1;
            if (!Draws(stroke))
                return false;
            TrailShape joined = TrailStrokeJoinRules.Compose(stroke, atStart, atEnd, m_Pieces, out int slot, out int removed);
            if (m_Pieces.Count > 0)
                Push();
            else
            {
                m_History.Clear();   // everything was cut away: the new stroke starts fresh (its first Ctrl+Z discards it)
                StepsLost = false;
            }
            if (slot >= 0 && joined != null)
            {
                m_Pieces[slot] = joined;
                focus = slot;
                if (removed >= 0)
                {
                    m_Pieces.RemoveAt(removed);
                    if (removed < slot)
                        focus--;
                }
            }
            else
            {
                m_Pieces.Add(stroke);
                focus = m_Pieces.Count - 1;
            }
            Revision++;
            return true;
        }

        /// <summary>Every piece at <paramref name="widthM"/> (Cat track mode's one width). A piece at another width is replaced by a copy;
        /// no history step (the width is the mode's, not an edit: an undo that brings an old width back is set again). True when one
        /// changed (Revision bumped).</summary>
        public bool OneWidth(float widthM)
        {
            bool changed = false;
            for (int i = 0; i < m_Pieces.Count; i++)
            {
                TrailShape s = m_Pieces[i];
                bool same = true;
                for (int k = 0; k < s.Count && same; k++)
                    same = s.Width[k] == widthM;
                if (same)
                    continue;
                TrailShape r = TrailEditRules.Copy(s);
                for (int k = 0; k < r.Count; k++)
                    r.Width[k] = widthM;
                m_Pieces[i] = r;
                changed = true;
            }
            if (changed)
                Revision++;
            return changed;
        }

        /// <summary>A stroke counts only when it made a shape: a click on the terrain never changes the work.</summary>
        public static bool Draws(TrailShape stroke) => stroke != null && stroke.Count >= 2;

        /// <summary>One edit of piece <paramref name="piece"/>: it becomes <paramref name="with"/> (none = removed, two = split or cut).
        /// Null pieces in <paramref name="with"/> are skipped (a cut piece too short to keep). False (nothing changes) for a bad index.</summary>
        public bool Apply(int piece, params TrailShape[] with)
        {
            if (piece < 0 || piece >= m_Pieces.Count)
                return false;
            Push();
            m_Pieces.RemoveAt(piece);
            int at = piece;
            if (with != null)
                foreach (TrailShape s in with)
                    if (s != null && s.Count >= 2)
                        m_Pieces.Insert(at++, s);
            Revision++;
            return true;
        }

        /// <summary>Two pieces become one (a join): <paramref name="first"/>'s end meets <paramref name="second"/>'s start. False when
        /// either index is bad, they are the same piece, or the joined shape is null.</summary>
        public bool Join(int first, int second, TrailShape joined)
        {
            if (first < 0 || second < 0 || first >= m_Pieces.Count || second >= m_Pieces.Count || first == second || joined == null)
                return false;
            Push();
            int keep = System.Math.Min(first, second);
            m_Pieces.RemoveAt(System.Math.Max(first, second));
            m_Pieces[keep] = joined;
            Revision++;
            return true;
        }

        /// <summary>Ctrl+Z: the last step back. False when no step is left (the caller then discards or passes the undo on).</summary>
        public bool Undo()
        {
            if (m_History.Count == 0)
                return false;
            TrailShape[] last = m_History[m_History.Count - 1];
            m_History.RemoveAt(m_History.Count - 1);
            m_Pieces.Clear();
            m_Pieces.AddRange(last);
            Revision++;
            return true;
        }

        /// <summary>Every piece, and every piece of every undo step, through <paramref name="map"/> (a mode switch: the steps stay valid
        /// for the new mode). No history step. A map that returns its argument changes nothing. Returns the pieces replaced now.</summary>
        public int Retype(System.Func<TrailShape, TrailShape> map)
        {
            int changed = 0;
            var done = new Dictionary<TrailShape, TrailShape>();   // the steps share most shapes: each is mapped once
            TrailShape Map(TrailShape s) => done.TryGetValue(s, out TrailShape r) ? r : done[s] = map(s);
            for (int i = 0; i < m_Pieces.Count; i++)
            {
                TrailShape r = Map(m_Pieces[i]);
                if (r != null && !ReferenceEquals(r, m_Pieces[i]))
                {
                    m_Pieces[i] = r;
                    changed++;
                }
            }
            foreach (TrailShape[] step in m_History)
                for (int i = 0; i < step.Length; i++)
                {
                    TrailShape r = Map(step[i]);
                    if (r != null)
                        step[i] = r;
                }
            if (changed > 0)
                Revision++;
            return changed;
        }

        /// <summary>A graded create built <paramref name="built"/> (by object): they leave, the other pieces stay. The undo steps go too,
        /// because an older step still holds a built piece (StepsLost). Returns the pieces removed.</summary>
        public int RemoveBuilt(IReadOnlyList<TrailShape> built)
        {
            int removed = 0;
            for (int i = m_Pieces.Count - 1; i >= 0; i--)
                foreach (TrailShape b in built)
                    if (ReferenceEquals(m_Pieces[i], b))
                    {
                        m_Pieces.RemoveAt(i);
                        removed++;
                        break;
                    }
            if (removed > 0)
            {
                m_History.Clear();
                StepsLost = m_Pieces.Count > 0;
                Revision++;
            }
            return removed;
        }

        /// <summary>Drops everything (Create, Cancel, a closed tool, a load).</summary>
        public void Clear()
        {
            if (m_Pieces.Count == 0 && m_History.Count == 0)
                return;
            m_Pieces.Clear();
            m_History.Clear();
            StepsLost = false;
            Revision++;
        }

        private void Push() => m_History.Add(m_Pieces.ToArray());

        /// <summary>Why Create is off: the first piece's TrailRules.Refusal key (with <paramref name="roads"/>, "REFUSE_HIGHWAY" for a
        /// piece across a major road), "REFUSE_SHAPE" for a kind without a fee, "REFUSE_MONEY" when the city cannot pay the total; null =
        /// Create may go. <paramref name="fee"/> = the total fee of all pieces (0 when a piece is refused or the kind is unknown).</summary>
        public static string Blocker(IReadOnlyList<TrailShape> pieces, byte kind, int flags, long money, out int fee)
            => Blocker(pieces, kind, flags, money, null, out fee);

        public static string Blocker(IReadOnlyList<TrailShape> pieces, byte kind, int flags, long money, IReadOnlyList<float2[]> roads, out int fee)
            => Blocker(pieces, kind, flags, money, roads, null, out fee);

        /// <summary>As above; <paramref name="priced"/> (piece index to shape) gives the shape each fee is taken from, the piece itself
        /// when null. Cat track mode prices the graded center line that Create builds (CatTrackModeRules.PricedShape).</summary>
        public static string Blocker(IReadOnlyList<TrailShape> pieces, byte kind, int flags, long money, IReadOnlyList<float2[]> roads,
                                     Func<int, TrailShape> priced, out int fee)
            => Blocker(pieces, kind, flags, money, roads, null, priced, out fee);

        /// <summary>As above, and "REFUSE_LAND" for a piece outside the city (<paramref name="land"/> null: the city owns every tile).
        /// <paramref name="known"/>: the caller's cache of that verdict, null = asked again. <paramref name="flagsOf"/>: the flags of each piece,
        /// null = <paramref name="flags"/> for all.</summary>
        public static string Blocker(IReadOnlyList<TrailShape> pieces, byte kind, int flags, long money, IReadOnlyList<float2[]> roads,
                                     CityLand land, Func<int, TrailShape> priced, out int fee, LandVerdicts known = null, Func<int, int> flagsOf = null)
            => Blocker(pieces, kind, flags, money, roads, land, priced, out fee, out _, known, flagsOf);

        /// <summary>As above; <paramref name="refused"/>: bit i = piece i is refused itself (the first 64). 0 with a block: it is about all of
        /// them together (the money, the kind).</summary>
        public static string Blocker(IReadOnlyList<TrailShape> pieces, byte kind, int flags, long money, IReadOnlyList<float2[]> roads,
                                     CityLand land, Func<int, TrailShape> priced, out int fee, out ulong refused, LandVerdicts known = null, Func<int, int> flagsOf = null)
        {
            fee = 0;
            refused = 0UL;
            string first = null;
            if (pieces == null || pieces.Count == 0)
                return "REFUSE_SHORT";
            long sum = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                string refusal = TrailRules.Refusal(pieces[i], roads) ?? (known != null ? known.Of(land, pieces, i) : CityLand.Refusal(land, pieces[i]));
                if (refusal != null)
                {
                    first = first ?? refusal;
                    if (i < 64)
                        refused |= 1UL << i;
                }
                if (first != null)
                    continue;
                int f = TrailRules.Fee(kind, flagsOf?.Invoke(i) ?? flags, TrailRules.AreaM2(priced?.Invoke(i) ?? pieces[i]));
                if (f < 0)
                    return "REFUSE_SHAPE";
                sum += f;
            }
            if (first != null)
                return first;
            fee = sum > int.MaxValue ? int.MaxValue : (int)sum;
            return TrailRules.CanPay(money, fee) ? null : "REFUSE_MONEY";
        }
    }

    /// <summary>The city limits verdict of each pending piece. Create's check runs every frame, so a verdict holds while the piece and the land
    /// are the same objects: a changed piece is a new shape, and TrailSystem.Land gives a new land when a tile was bought.</summary>
    public sealed class LandVerdicts
    {
        private CityLand m_Land;
        private readonly List<TrailShape> m_Of = new List<TrailShape>();
        private readonly List<string> m_Why = new List<string>();

        /// <summary>Verdicts worked out so far (tests).</summary>
        public int Asked { get; private set; }

        /// <summary>CityLand.Refusal of piece <paramref name="i"/>.</summary>
        public string Of(CityLand land, IReadOnlyList<TrailShape> pieces, int i)
        {
            if (land == null)
                return null;
            if (!ReferenceEquals(land, m_Land) || m_Of.Count != pieces.Count)
            {
                m_Land = land;
                m_Of.Clear();
                m_Why.Clear();
                for (int k = 0; k < pieces.Count; k++)
                {
                    m_Of.Add(null);
                    m_Why.Add(null);
                }
            }
            if (!ReferenceEquals(m_Of[i], pieces[i]))
            {
                m_Of[i] = pieces[i];
                m_Why[i] = CityLand.Refusal(land, pieces[i]);
                Asked++;
            }
            return m_Why[i];
        }
    }

    /// <summary>What a right click of the trail tool does (TrailRightClick.Decide).</summary>
    public enum RightClickAct : byte { None, DropStroke, DropDrag, StepBack, CutPending, CutBuilt, RefuseBowlCut, PickBuilt, UndoBuilt }

    /// <summary>The trail tool's right click: at most one step back, wherever the cursor is. A step built since the tool opened is undone with its
    /// money, an older trail is never touched. Shift+right click cuts the section of the picked trail under the cursor.</summary>
    public static class TrailRightClick
    {
        /// <summary>A press and release within this many pixels is a click; a longer way is a camera drag.</summary>
        public const float ClickPixels = 6f;
        /// <summary>With a stroke or a handle in the left hand the mouse moves: a press this short is a click at any distance.</summary>
        public const float TapSeconds = 0.3f;

        /// <summary><paramref name="busyAtPress"/>: a stroke or a handle drag was in progress when the button went down.</summary>
        public static bool IsClick(float movedPx, float heldS, bool busyAtPress) =>
            movedPx <= ClickPixels || (busyAtPress && heldS <= TapSeconds);

        /// <summary>The act of a click. <paramref name="drawing"/>, <paramref name="dragging"/>: now, at the release. When the left button
        /// came up between the press and the release, the click still means that stroke or drag: <paramref name="stepMade"/> = it became a
        /// step, which goes; else nothing does. <paramref name="canStep"/>: a pending piece or step exists. <paramref name="canUndo"/>: the last
        /// built step is from this opening of the tool. <paramref name="overBuilt"/>, <paramref name="overPicked"/>: a trail, the picked one.</summary>
        public static RightClickAct Decide(bool drawing, bool dragging, bool busyAtPress, bool stepMade, bool shift, bool overPending, bool overBuilt,
                                           bool overPicked, bool overBowl, bool canStep, bool canUndo)
        {
            RightClickAct back = canStep ? RightClickAct.StepBack : canUndo ? RightClickAct.UndoBuilt : RightClickAct.None;
            if (drawing)
                return RightClickAct.DropStroke;
            if (dragging)
                return RightClickAct.DropDrag;
            if (busyAtPress)
                return stepMade ? back : RightClickAct.None;
            if (shift)
                return overPending ? RightClickAct.CutPending
                    : !overBuilt ? RightClickAct.None
                    : !overPicked ? RightClickAct.PickBuilt
                    : overBowl ? RightClickAct.RefuseBowlCut : RightClickAct.CutBuilt;
            return back;
        }
    }
}
