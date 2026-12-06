// The trail hazard state across trail edits (1.1 T354b, fix-check L2, critique M3). Pure (SkiTrailHazard, AvalancheRules, TrailRules),
// linked into tests/SaveBatch (SL-HZ6). TrailSystem's edits call it; the ECS side only reads and writes the component.
//   Split / cut   each piece keeps the state as read; the debris span (cm along the old spine) is shifted by where the piece starts and
//                 clipped to its length (SkiTrailHazard.ForPiece). A piece the debris does not reach has none.
//   Join          the kept trail (a, the upper one) keeps its state; the lower trail's debris joins it, shifted by where b starts in the
//                 joined spine; two spans merge to their union with the later until frame. So a split and a join never clear debris.
//   Reshape       the span is clipped to the new length (a redraw cannot map the old spine onto the new one point by point; clipping keeps
//                 the closure and never moves debris onto ground the slide did not reach).
//   Undo          the edited entity gets its snapshot's debris back exactly (set or cleared), unless a slide hit the trail after the
//                 snapshot (that newer debris stays). Every other hazard field stays live: a closure or a slide decision made after the
//                 edit is never undone. A slide after the snapshot on the kept trail or on a piece (fix check N2): the restored trail
//                 gets the snapshot's debris united with every part's debris moved into its spine (UndoneWhole); a join's re-created lower
//                 trail gets the joined trail's debris that falls on it (UndonePiece). A slide is never undone, on any piece.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class TrailHazardEditRules
    {
        /// <summary>The trail's spine length in cm (TrailRules.LengthM).</summary>
        public static int LengthCm(TrailShape shape) => shape == null || shape.Count < 2 ? 0 : (int)math.round(TrailRules.LengthM(shape) * 100f);

        /// <summary>Where point <paramref name="k"/> of <paramref name="shape"/> lies along its spine, in cm (0 for a bad index).</summary>
        public static int OffsetCm(TrailShape shape, int k)
        {
            if (shape == null || shape.Count < 2)
                return 0;
            float[] arc = TrailRules.Arc(shape.Pos);
            return arc == null || arc.Length == 0 ? 0 : (int)math.round(arc[math.clamp(k, 0, arc.Length - 1)] * 100f);
        }

        /// <summary>A piece of a split or a cut that starts <paramref name="offsetCm"/> along the old spine and has <paramref name="piece"/>'s
        /// shape.</summary>
        public static SkiTrailHazard Piece(SkiTrailHazard hz, int offsetCm, TrailShape piece) => hz.ForPiece(offsetCm, LengthCm(piece));

        /// <summary>The joined trail's state: <paramref name="a"/>'s, with <paramref name="b"/>'s debris (when it lies at
        /// <paramref name="now"/>) shifted by <paramref name="bOffsetCm"/> and merged (union span, later until frame).</summary>
        public static SkiTrailHazard Joined(SkiTrailHazard a, bool bHas, SkiTrailHazard b, int bOffsetCm, uint now)
        {
            if (!bHas || !Lies(b, now))
                return a;
            int from = b.m_DebrisFromCm + bOffsetCm, to = b.m_DebrisToCm + bOffsetCm;
            if (!Lies(a, now))
                return a.WithDebris(from, to, b.m_DebrisUntilFrame);
            int until = AvalancheRules.FrameAfter(b.m_DebrisUntilFrame, (uint)a.m_DebrisUntilFrame) ? b.m_DebrisUntilFrame : a.m_DebrisUntilFrame;
            return a.WithDebris(math.min(a.m_DebrisFromCm, from), math.max(a.m_DebrisToCm, to), until);
        }

        /// <summary>Where the lower trail starts in the joined spine (TrailEditRules.Join: its first point is the joint, index
        /// <paramref name="upperCount"/> - 1).</summary>
        public static int JoinOffsetCm(TrailShape joined, int upperCount) => OffsetCm(joined, upperCount - 1);

        /// <summary>A reshaped trail: the span clipped to the new length. <paramref name="what"/> names the change for the log (null: none).</summary>
        public static SkiTrailHazard Reshaped(SkiTrailHazard hz, TrailShape shape, out string what)
        {
            SkiTrailHazard r = hz.ForPiece(0, LengthCm(shape));
            bool had = (hz.m_Flags & AvalancheRules.FlagDebris) != 0, has = (r.m_Flags & AvalancheRules.FlagDebris) != 0;
            what = !had ? null
                 : !has ? "avalanche debris cleared: the new shape does not reach it"
                 : r.m_DebrisToCm != hz.m_DebrisToCm ? "avalanche debris clipped to the new shape"
                 : null;
            return r;
        }

        /// <summary>Undo: <paramref name="now"/> with the snapshot's debris fields (set or cleared), unless <paramref name="slidAfter"/> (a
        /// slide hit the trail after the snapshot: its debris stays). A snapshot debris that no longer lies is restored as none.</summary>
        public static SkiTrailHazard Restored(SkiTrailHazard now, SkiTrailHazard snap, bool slidAfter, uint frame)
        {
            if (slidAfter)
                return now;
            return Lies(snap, frame) ? now.WithDebris(snap.m_DebrisFromCm, snap.m_DebrisToCm, snap.m_DebrisUntilFrame) : now.WithoutDebris();
        }

        /// <summary>Where the point of <paramref name="spine"/> nearest to <paramref name="p"/> (plan) lies along it, in cm (0 for a bad
        /// spine). An undo finds a piece's place in the restored trail this way (fix check N2).</summary>
        public static int OffsetOfCm(TrailShape spine, float2 p)
        {
            if (spine == null || spine.Count < 2)
                return 0;
            float[] arc = TrailRules.Arc(spine.Pos);
            if (arc == null || arc.Length != spine.Count)
                return 0;
            float best = float.MaxValue, at = 0f;
            for (int i = 0; i + 1 < spine.Count; i++)
            {
                float2 a = spine.Pos[i], ab = spine.Pos[i + 1] - a;
                float len2 = math.lengthsq(ab);
                float t = len2 > 1e-6f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
                float d2 = math.lengthsq(p - (a + t * ab));
                if (d2 < best)
                {
                    best = d2;
                    at = arc[i] + t * (arc[i + 1] - arc[i]);
                }
            }
            return (int)math.round(at * 100f);
        }

        /// <summary>Undo of a split, a cut, a join or a reshape after a slide hit one of its trails (fix check N2): the restored trail gets
        /// the snapshot's debris (if it still lies) united with every part's lying debris, each moved from its own spine into the restored
        /// one (<paramref name="partOffsetCm"/>: where the part starts in it) and clipped to <paramref name="snapLengthCm"/>. The parts are
        /// the kept trail as it is now and the pieces the step created. Other fields from <paramref name="now"/> (live). A union of two
        /// spans is their hull (Joined): the safe side.</summary>
        public static SkiTrailHazard UndoneWhole(SkiTrailHazard now, SkiTrailHazard snap, uint frame, int snapLengthCm, SkiTrailHazard[] parts,
                                                 int[] partOffsetCm)
        {
            SkiTrailHazard r = Restored(now, snap, false, frame);
            for (int i = 0; parts != null && i < parts.Length; i++)
            {
                if (!Lies(parts[i], frame))
                    continue;
                SkiTrailHazard moved = parts[i].ForPiece(-partOffsetCm[i], snapLengthCm);
                r = Joined(r, true, moved, 0, frame);
            }
            return r;
        }

        /// <summary>Undo of a join after a slide hit the joined trail (fix check N2): the re-created lower trail gets its snapshot's
        /// state plus the joined trail's lying debris that falls on it (<paramref name="pieceOffsetCm"/>: where it starts in the joined
        /// spine).</summary>
        public static SkiTrailHazard UndonePiece(SkiTrailHazard pieceSnap, SkiTrailHazard whole, int pieceOffsetCm, int pieceLengthCm, uint frame) =>
            Lies(whole, frame) ? Joined(pieceSnap, true, whole.ForPiece(pieceOffsetCm, pieceLengthCm), 0, frame) : pieceSnap;

        /// <summary>The debris flag is set and its until frame lies after <paramref name="now"/>.</summary>
        public static bool Lies(SkiTrailHazard hz, uint now) =>
            (hz.m_Flags & AvalancheRules.FlagDebris) != 0 && AvalancheRules.FrameAfter(hz.m_DebrisUntilFrame, now);
    }
}
