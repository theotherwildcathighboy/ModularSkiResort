// The trail tool draws one trail in several strokes: a stroke end that meets an end of a pending piece joins that piece (TrailPending).
// Two ends meet when their corridors touch (TrailEditRules.TouchReachM) at the end point or on the piece's last stretch, and the stroke
// goes on from the piece instead of turning back over it (MaxTurnDeg). Either end of a piece may be met, so a part drawn uphill joins too.
// The join trims the overlap, bridges the gap with a curve along both directions and blends the width over a short transition; the
// points outside the transition stay as they were. Pure: System + Unity.Mathematics only (tests/TrailBatch TB-SJ*).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What one end of a stroke joins: a pending piece's end or start, or nothing.</summary>
    public struct StrokeJoin
    {
        /// <summary>The pending piece (-1: none).</summary>
        public int Piece;
        /// <summary>The piece's last point is met (true) or its first (false).</summary>
        public bool AtPieceEnd;
        /// <summary>The met point of the piece, and the plan distance from the stroke end to it (m).</summary>
        public float2 Pos;
        public float DistanceM;

        public bool Joined => Piece >= 0;

        public static StrokeJoin None => new StrokeJoin { Piece = -1, DistanceM = float.MaxValue };
    }

    public static class TrailStrokeJoinRules
    {
        /// <summary>The stretch (m) an end's direction is read over (the same as TrailEditRules.EndOf).</summary>
        public const float DirectionM = TrailEditRules.EndDirectionM;
        /// <summary>A stroke joins a piece's end only when it turns less than this (deg) from the piece's direction there: a stroke that
        /// heads back over the piece is a new piece.</summary>
        public const float MaxTurnDeg = 100f;
        /// <summary>The width blends over half the wider width on each side of the joint, kept within these (m).</summary>
        public const float BlendMinM = 10f, BlendMaxM = 40f;

        // ---- ends

        /// <summary>An end of a shape: its point, the unit direction out of the shape there (zero when the shape has no length) and its width.</summary>
        public static void EndOf(TrailShape s, bool atStart, out float2 p, out float2 outward, out float widthM) =>
            TrailEditRules.EndOf(s, atStart, out p, out outward, out widthM);

        /// <summary>An end of a raw stroke (x, z, size): its sample, the unit direction out of the stroke over the last DirectionM (zero
        /// for a click) and the brush size there.</summary>
        public static void RawEnd(IReadOnlyList<float3> raw, bool atStart, out float2 p, out float2 outward, out float widthM)
        {
            int n = raw.Count;
            p = atStart ? raw[0].xy : raw[n - 1].xy;
            widthM = atStart ? raw[0].z : raw[n - 1].z;
            float2 inner = p;
            float run = 0f;
            for (int k = 1; k < n && run < DirectionM; k++)
            {
                int i = atStart ? k : n - 1 - k;
                int prev = atStart ? k - 1 : n - k;
                run += math.distance(raw[prev].xy, raw[i].xy);
                inner = raw[i].xy;
            }
            outward = Unit(p - inner);
        }

        // ---- the join test

        /// <summary>The pending piece end a stroke end at <paramref name="p"/> (heading <paramref name="outward"/> out of the stroke, width
        /// <paramref name="widthM"/>) joins: the nearest piece end whose corridor touches it, either at the end point or on the piece's
        /// last stretch (within twice the reach of the end along the spine), with a turn under MaxTurnDeg. <paramref name="skipPiece"/>
        /// is left out (the piece the other end of the stroke joins). None when nothing qualifies.</summary>
        public static StrokeJoin Find(float2 p, float2 outward, float widthM, IReadOnlyList<TrailShape> pieces, int skipPiece)
        {
            StrokeJoin best = StrokeJoin.None;
            int np = pieces == null ? 0 : pieces.Count;
            float minDot = math.cos(math.radians(MaxTurnDeg));
            for (int i = 0; i < np; i++)
            {
                TrailShape s = pieces[i];
                if (i == skipPiece || s == null || s.Count < 2)
                    continue;
                float len = TrailRules.LengthM(s);
                float spine = TrailRules.DistanceToSpine(s, p, out float at, out float wAt);
                for (int e = 0; e < 2; e++)
                {
                    bool atEnd = e == 1;
                    EndOf(s, !atEnd, out float2 q, out float2 qOut, out float wq);
                    float reach = TrailEditRules.TouchReachM(wq, widthM);
                    float d = math.distance(p, q);
                    bool near = d <= reach;
                    bool onLastStretch = spine <= TrailEditRules.TouchReachM(wAt, widthM) && (atEnd ? len - at : at) <= 2f * reach;
                    if (!near && !onLastStretch)
                        continue;
                    // the stroke goes into itself along -outward; it continues the piece when that is within MaxTurnDeg of the piece's way out
                    if (math.lengthsq(outward) > 0f && math.lengthsq(qOut) > 0f && math.dot(-outward, qOut) < minDot)
                        continue;
                    if (d < best.DistanceM)
                        best = new StrokeJoin { Piece = i, AtPieceEnd = atEnd, Pos = q, DistanceM = d };
                }
            }
            return best;
        }

        // ---- the join

        /// <summary>The stroke joined into the pending pieces: at its start to <paramref name="atStart"/>'s piece, at its end to
        /// <paramref name="atEnd"/>'s (a different piece). A met piece keeps its drawing direction where it can; the stroke is reversed
        /// when it meets a piece start with its start or a piece end with its end. <paramref name="slot"/> = the piece the result
        /// replaces (-1: none joined, the result is the stroke as a new piece); <paramref name="removed"/> = a second piece merged into it
        /// (-1: none). Null for no stroke.</summary>
        public static TrailShape Compose(TrailShape stroke, StrokeJoin atStart, StrokeJoin atEnd, IReadOnlyList<TrailShape> pieces,
                                         out int slot, out int removed)
        {
            slot = removed = -1;
            if (stroke == null || stroke.Count < 2)
                return null;
            int np = pieces == null ? 0 : pieces.Count;
            bool startOk = atStart.Joined && atStart.Piece < np && pieces[atStart.Piece] != null;
            bool endOk = atEnd.Joined && atEnd.Piece < np && atEnd.Piece != atStart.Piece && pieces[atEnd.Piece] != null;
            TrailShape r = stroke;
            bool strokeEndLast = true;   // where the stroke's own end lies in r
            if (startOk)
            {
                TrailShape a = pieces[atStart.Piece];
                if (atStart.AtPieceEnd)
                    r = Bridge(a, r);
                else
                {
                    r = Bridge(TrailRules.Reversed(r), a);
                    strokeEndLast = false;
                }
                slot = atStart.Piece;
            }
            if (endOk)
            {
                TrailShape b = pieces[atEnd.Piece];
                if (!startOk)
                    r = atEnd.AtPieceEnd ? Bridge(b, TrailRules.Reversed(r)) : Bridge(r, b);
                else if (strokeEndLast)
                    r = atEnd.AtPieceEnd ? Bridge(r, TrailRules.Reversed(b)) : Bridge(r, b);
                else
                    r = atEnd.AtPieceEnd ? Bridge(b, r) : Bridge(TrailRules.Reversed(b), r);
                if (slot < 0)
                    slot = atEnd.Piece;
                else
                    removed = atEnd.Piece;
            }
            return r;
        }

        /// <summary>Head's end goes on into tail's start as one shape. Where the tail starts inside the head's corridor before its end
        /// (or the head ends inside the tail's corridor after its start), the overlap is cut away. Then a cubic curve along both
        /// directions runs from the head's point a blend length before the cut to the tail's point a blend length after it, the width
        /// easing (smoothstep) from one to the other, points about every PointStepM; its two ends and its middle are control nodes. Points
        /// outside that stretch keep position, width and flags.</summary>
        public static TrailShape Bridge(TrailShape head, TrailShape tail)
        {
            if (head == null || head.Count < 2)
                return tail;
            if (tail == null || tail.Count < 2)
                return head;
            float[] arcH = TrailRules.Arc(head.Pos), arcT = TrailRules.Arc(tail.Pos);
            float lenH = arcH[head.Count - 1], lenT = arcT[tail.Count - 1];
            float wEnd = head.Width[head.Count - 1], wStart = tail.Width[0];
            float overlapMax = 2f * TrailEditRules.TouchReachM(wEnd, wStart);
            float cutH = lenH, cutT = 0f;
            float dh = TrailRules.DistanceToSpine(head, tail.Pos[0], out float atH, out float wh);
            if (dh <= wh * 0.5f && atH < lenH && lenH - atH <= overlapMax)
                cutH = atH;
            float dt = TrailRules.DistanceToSpine(tail, head.Pos[head.Count - 1], out float atT, out float wt);
            if (dt <= wt * 0.5f && atT > 0f && atT <= overlapMax)
                cutT = atT;
            float blend = math.clamp(0.5f * math.max(wEnd, wStart), BlendMinM, BlendMaxM);
            float a0 = cutH - math.min(blend, 0.5f * cutH);
            float b0 = cutT + math.min(blend, 0.5f * (lenT - cutT));
            float2 p0 = TrailRules.PointAt(head.Pos, arcH, a0), p1 = TrailRules.PointAt(tail.Pos, arcT, b0);
            float w0 = WidthAt(head, arcH, a0), w1 = WidthAt(tail, arcT, b0);
            float2 d0 = DirAt(head.Pos, arcH, a0), d1 = DirAt(tail.Pos, arcT, b0);

            var pos = new List<float2>(head.Count + tail.Count + 16);
            var wid = new List<float>(pos.Capacity);
            var fl = new List<int>(pos.Capacity);
            for (int i = 0; i < head.Count && arcH[i] < a0 - 0.5f; i++)
                Add(pos, wid, fl, head.Pos[i], head.Width[i], head.Flags[i]);
            Curve(p0, d0, w0, p1, d1, w1, pos, wid, fl);
            for (int i = 0; i < tail.Count; i++)
                if (arcT[i] > b0 + 0.5f)
                    Add(pos, wid, fl, tail.Pos[i], tail.Width[i], tail.Flags[i]);
            var r = new TrailShape(pos.Count);
            for (int i = 0; i < pos.Count; i++)
            {
                r.Pos[i] = pos[i];
                r.Width[i] = wid[i];
                r.Flags[i] = fl[i];
            }
            if (r.Count > 0)
            {
                r.Flags[0] |= TrailRules.PointControl;
                r.Flags[r.Count - 1] |= TrailRules.PointControl;
            }
            return r;
        }

        /// <summary>The joint: a cubic Hermite curve p0 -> p1 with tangents d0, d1 scaled by the chord, read at even arc about every
        /// PointStepM (both ends included), widths eased w0 -> w1. Its ends and its middle point are control nodes.</summary>
        private static void Curve(float2 p0, float2 d0, float w0, float2 p1, float2 d1, float w1, List<float2> pos, List<float> wid, List<int> fl)
        {
            float chord = math.distance(p0, p1);
            const int Dense = 64;
            var q = new float2[Dense + 1];
            for (int i = 0; i <= Dense; i++)
            {
                float u = (float)i / Dense, u2 = u * u, u3 = u2 * u;
                q[i] = (2f * u3 - 3f * u2 + 1f) * p0 + (u3 - 2f * u2 + u) * chord * d0 + (-2f * u3 + 3f * u2) * p1 + (u3 - u2) * chord * d1;
            }
            float[] arc = TrailRules.Arc(q);
            float len = arc[Dense];
            int segs = math.max(1, (int)math.round(len / TrailRules.PointStepM));
            int mid = segs / 2;
            for (int t = 0; t <= segs; t++)
            {
                float at = len * t / segs;
                float2 p = t == 0 ? p0 : t == segs ? p1 : TrailRules.PointAt(q, arc, at);
                float u = len > 0f ? at / len : (float)t / segs;
                float w = math.clamp(math.lerp(w0, w1, Smooth(u)), TrailRules.MinWidthM, TrailRules.MaxWidthM);
                bool control = t == 0 || t == segs || (segs >= 4 && t == mid);
                if (pos.Count > 0 && math.distance(pos[pos.Count - 1], p) < 0.01f)
                    continue;
                Add(pos, wid, fl, p, w, control ? TrailRules.PointControl : 0);
            }
        }

        // ---- helpers

        private static float WidthAt(TrailShape s, float[] arc, float d)
        {
            int k = TrailRules.SegmentAt(arc, d);
            float f = math.saturate((d - arc[k]) / math.max(1e-6f, arc[k + 1] - arc[k]));
            return math.lerp(s.Width[k], s.Width[k + 1], f);
        }

        private static float2 DirAt(float2[] pos, float[] arc, float d)
        {
            int k = TrailRules.SegmentAt(arc, d);
            for (int j = k; j < pos.Length - 1; j++)
            {
                float2 v = pos[j + 1] - pos[j];
                if (math.lengthsq(v) > 1e-8f)
                    return math.normalize(v);
            }
            return float2.zero;
        }

        private static float2 Unit(float2 v) => math.lengthsq(v) > 1e-8f ? math.normalize(v) : float2.zero;

        private static float Smooth(float u)
        {
            u = math.saturate(u);
            return u * u * (3f - 2f * u);
        }

        private static void Add(List<float2> pos, List<float> wid, List<int> fl, float2 p, float w, int f)
        {
            pos.Add(p);
            wid.Add(w);
            fl.Add(f);
        }
    }
}
