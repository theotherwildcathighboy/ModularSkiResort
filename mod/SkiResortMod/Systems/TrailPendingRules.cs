// The trail tool's pending trail: a released stroke no longer builds at once. It stays pending, editable
// with the same handles as a built trail, until Create (the dock cell or the Build key, Enter by default). Cancel, Esc (the frontend's
// Back closes the tool) and closing the tool discard it. Nothing is charged, no tree falls, no sign or name exists until Create.
// Pure: the pieces (a split or a section cut makes two), their edit history for Ctrl+Z, and the rule that blocks Create. The tool
// (TrailStrokeToolSystem.Pending.cs) drives it with the pure edit rules a built trail uses (TrailEditRules); tests/TrailBatch TB-PD*.
//   * A stroke that makes a shape replaces the pending trail; the replaced one is one Ctrl+Z step back. A click (no shape) keeps it.
//   * Every edit is one history step (TrailRules.UndoDepth deep). Ctrl+Z with no step left discards the pending trail itself (the
//     stroke was the first step); the next Ctrl+Z goes on to the built trails' undo (TrailSystem), as before.
//   * Create is blocked by the first refusal of any piece (TrailRules.Refusal), an unknown kind, or a total fee the city cannot pay.
// Never saved: it lives in the tool only. A load, a tool switch or a mode change drops it.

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

        /// <summary>A released stroke: true when it becomes the pending trail (a shape of two points or more). The pending trail it
        /// replaces is one history step back; after a cut of every piece the old steps go. False (a click, nothing drawn): the pending
        /// trail stays as it was.</summary>
        public bool Begin(TrailShape stroke)
        {
            if (!Replaces(stroke))
                return false;
            if (m_Pieces.Count > 0)
                Push();
            else
                m_History.Clear();   // everything was cut away: the new stroke starts fresh (its first Ctrl+Z discards it)
            m_Pieces.Clear();
            m_Pieces.Add(stroke);
            Revision++;
            return true;
        }

        /// <summary>A stroke replaces the pending trail only when it made a shape: a click on the terrain never drops the work.</summary>
        public static bool Replaces(TrailShape stroke) => stroke != null && stroke.Count >= 2;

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
                int f = TrailRules.Fee(kind, flags, TrailRules.AreaM2(pieces[i]));
                if (f < 0)
                    return "REFUSE_SHAPE";
                sum += f;
            }
            fee = sum > int.MaxValue ? int.MaxValue : (int)sum;
            return TrailRules.CanPay(money, fee) ? null : "REFUSE_MONEY";
        }
    }
}
