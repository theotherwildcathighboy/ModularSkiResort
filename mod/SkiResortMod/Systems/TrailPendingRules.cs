// The trail tool's pending trail: a released stroke stays pending, editable with the same handles as a built trail, until Create (the
// dock cell or the Build key, Enter by default). Cancel, Esc and closing the tool discard it. Nothing is charged until Create.
// Pure: the pieces (a split or a section cut makes two), their edit history for Ctrl+Z, and the rule that blocks Create. The tool
// (TrailStrokeToolSystem.Pending.cs) drives it with the pure edit rules a built trail uses (TrailEditRules); tests/TrailBatch TB-PD*.
// A stroke joins the piece whose end it meets (TrailStrokeJoinRules), else it is one more piece. Each stroke and edit is one Ctrl+Z
// step (TrailRules.UndoDepth deep); with no step left Ctrl+Z discards the pending trail, then goes on to the built trails (TrailSystem).
// Create is blocked by the first refusal of any piece (TrailRules.Refusal), an unknown kind, or a total fee the city cannot pay.
// Never saved: it lives in the tool only. A load, a tool switch or a mode change drops it.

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
        /// <summary>Steps Ctrl+Z can take back before it discards the pending trail.</summary>
        public int UndoDepth => m_History.Count;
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
                m_History.Clear();   // everything was cut away: the new stroke starts fresh (its first Ctrl+Z discards it)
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
            for (int i = 0; i < m_Pieces.Count; i++)
            {
                TrailShape r = map(m_Pieces[i]);
                if (r != null && !ReferenceEquals(r, m_Pieces[i]))
                {
                    m_Pieces[i] = r;
                    changed++;
                }
            }
            foreach (TrailShape[] step in m_History)
                for (int i = 0; i < step.Length; i++)
                {
                    TrailShape r = map(step[i]);
                    if (r != null)
                        step[i] = r;
                }
            if (changed > 0)
                Revision++;
            return changed;
        }

        /// <summary>A graded create built <paramref name="built"/> (by object): they leave, the other pieces stay. The undo steps go too,
        /// because an older step still holds a built piece. Returns the pieces removed.</summary>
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
            Revision++;
        }

        private void Push()
        {
            m_History.Add(m_Pieces.ToArray());
            if (m_History.Count > TrailRules.UndoDepth)
                m_History.RemoveAt(0);
        }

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
        {
            fee = 0;
            if (pieces == null || pieces.Count == 0)
                return "REFUSE_SHORT";
            long sum = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                string refusal = TrailRules.Refusal(pieces[i], roads);
                if (refusal != null)
                    return refusal;
                int f = TrailRules.Fee(kind, flags, TrailRules.AreaM2(priced?.Invoke(i) ?? pieces[i]));
                if (f < 0)
                    return "REFUSE_SHAPE";
                sum += f;
            }
            fee = sum > int.MaxValue ? int.MaxValue : (int)sum;
            return TrailRules.CanPay(money, fee) ? null : "REFUSE_MONEY";
        }
    }
}
