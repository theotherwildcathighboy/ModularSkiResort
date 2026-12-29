// Pure rules of trail editing: handles, snapping, junctions, split / join / section cut, the pinned band.
// Trails are edited section by section, like lifts: a node handle or an edge handle changes only the two sections next to that node,
// a split or a section cut leaves the rest of the trail as it was. Never "delete and redraw".
//   * Control nodes (TrailRules.PointControl; both ends always count as one) are the handles. Moving one regenerates only the points of the
//     two sections it bounds (previous node -> it -> next node): every old point there is displaced by the move times a smoothstep ramp (0
//     at the neighbor node, 1 at the moved one), then the section is resampled about every TrailRules.PointStepM. Points outside the two
//     sections stay byte for byte. The save contract stays "the spine is the polyline through the saved points" (TrailRules header):
//     this displacement is one way to regenerate them and may improve later without a layout change.
//   * The one-sided edge handle (one width per point): dragging one wall by d changes the width by d and moves the point by d / 2
//     toward that wall, so the other wall holds (the same ramp spreads both over the two sections). At a snapped end the point holds
//     and only the width changes (by d), so the snap holds.
//   * Snapping: a stroke's start snaps to a lift top station, its end to a lift bottom station; either end also snaps to another trail:
//     onto its spine (a branch, a junction), or onto its start or end point (a chain). Snaps are positions only: junctions and snaps are
//     rebuilt from the end points (HoldM), never saved.
//   * Junctions: where a trail end lies on another trail (Split = a branch leaves it, Merge = a branch joins it, Chain = an end meets the
//     other's start; Shared = two starts or two ends at one point). Rebuilt from the shapes whenever a trail changes.
//   * Split at a node, join two chained trails, cut one section out (between two nodes): m_Paid moves with the plan area (SplitPaid), so
//     the money of the pieces always adds up to what the trail paid; a cut refunds the cut section's share.
//   * The pinned band: a converted trail keeps the old run's band (SkiTrail.m_Rating, TrailRules.FlagBandPinned) until the player
//     edits its geometry. Every geometry edit clears the bit (ClearPin); a feature or kind edit keeps it.
// Pure file: System + Unity.Mathematics only (net48 mod and the net8 hosts: tests/TrailBatch TB-18..TB-24, tests/SaveBatch SL-TR6).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What a stroke end snapped to.</summary>
    public enum SnapKind : byte
    {
        None = 0,
        LiftTop = 1,
        LiftBottom = 2,
        /// <summary>On another trail's spine, between its ends (a junction: a branch).</summary>
        TrailSpine = 3,
        /// <summary>On another trail's start point.</summary>
        TrailStart = 4,
        /// <summary>On another trail's end point.</summary>
        TrailEnd = 5,
    }

    public struct SnapPoint
    {
        public SnapKind Kind;
        /// <summary>The snapped position (the target's point), or the input point when not snapped.</summary>
        public float2 Pos;
        /// <summary>The index of the target in the caller's list (lift stations or trails), -1 when not snapped.</summary>
        public int Target;
        /// <summary>Trail targets: the arc length (m) on the target's spine.</summary>
        public float AtM;
        /// <summary>Plan distance from the input point to the target (m).</summary>
        public float DistanceM;
        /// <summary>Trail targets: the target's full width at the snapped point (m).</summary>
        public float HostWidthM;

        public bool Snapped => Kind != SnapKind.None;
        public bool OnLift => Kind == SnapKind.LiftTop || Kind == SnapKind.LiftBottom;

        public static SnapPoint None(float2 p) => new SnapPoint { Kind = SnapKind.None, Pos = p, Target = -1, DistanceM = float.MaxValue };
    }

    public enum JunctionKind : byte
    {
        /// <summary>From's end meets To's start: one line in two trails.</summary>
        Chain = 1,
        /// <summary>From's start lies on To's spine: a branch leaves To.</summary>
        Split = 2,
        /// <summary>From's end lies on To's spine: a branch joins To.</summary>
        Merge = 3,
        /// <summary>From's start is To's start (From &lt; To).</summary>
        SharedStart = 4,
        /// <summary>From's end is To's end (From &lt; To).</summary>
        SharedEnd = 5,
    }

    /// <summary>One junction between two trails (indices into the caller's shape list). Never saved.</summary>
    public struct TrailJunction
    {
        public JunctionKind Kind;
        public int From, To;
        /// <summary>Which end of From touches To.</summary>
        public bool FromStart;
        /// <summary>The arc length (m) on To's spine.</summary>
        public float AtM;
        public float2 Pos;
    }

    public static class TrailEditRules
    {
        /// <summary>A stroke end snaps to a lift station within this (plan, m).</summary>
        public const float SnapLiftM = 25f;
        /// <summary>A snap with no width of its own (the planner, the dev trigger) reaches another trail within half its width plus this.</summary>
        public const float SnapTrailMarginM = 4f;
        /// <summary>Corridors touch: an end within the other trail's half width + its own half width + this of the other's spine meets it.
        /// The run graph and the signs use the same gap (TrailRules.CorridorMarginM), so what the tool joins the skiers can take.</summary>
        public const float TouchMarginM = TrailRules.CorridorMarginM;
        /// <summary>A stroke end within this of another trail's start or end point snaps to that point (a chain) rather than the spine.</summary>
        public const float SnapEndM = 15f;
        /// <summary>A saved end within this of a target counts as snapped (rebuilt at load), and a junction needs its end within this of
        /// the other spine. Snapped ends are written in cm, so they lie within 1 cm.</summary>
        public const float HoldM = 1f;
        /// <summary>Two trails join (end to start) when the gap is at most this; the joint is the midpoint.</summary>
        public const float JoinM = 15f;
        /// <summary>An inserted node reuses an existing point within this of arc instead of adding one.</summary>
        public const float MinNodeGapM = 2f;
        /// <summary>The tool picks a node or an edge handle within this (plan, m), seen from up to HandleZoomM away; farther away: HandleReachM.</summary>
        public const float HandlePickM = 8f;
        /// <summary>Up to this camera zoom (m) the handles have their plain size. Beyond it they grow with the zoom, so they keep their size on
        /// the screen, at most HandleMaxScale times.</summary>
        public const float HandleZoomM = 450f, HandleMaxScale = 3f;
        /// <summary>The dots of a node and of a wall point (diameter, m) at plain size.</summary>
        public const float NodeDotM = 5f, WallDotM = 3.5f;

        /// <summary>How much larger the handles are at this camera zoom: 1 to HandleMaxScale (an unknown zoom: 1).</summary>
        public static float HandleScale(float zoom) => zoom > HandleZoomM ? math.min(zoom / HandleZoomM, HandleMaxScale) : 1f;

        /// <summary>The pick reach of a handle. It grows to twice the plain reach: a press farther off is meant for the ground.</summary>
        public static float HandleReachM(float scale) => HandlePickM * math.clamp(scale, 1f, 2f);

        /// <summary>A dot's diameter on a trail of this width: grown by the scale, but the three dots across a trail never touch.</summary>
        public static float HandleDotM(float plainM, float scale, float widthM) =>
            math.max(plainM, math.min(plainM * scale, plainM / (NodeDotM + WallDotM) * 0.8f * widthM));

        /// <summary>A plain press on a node handle: an end draws on from it (a new stroke starts there), an inner node is dragged. Alt + press
        /// drags an end too. The same for a pending piece and a built trail, so going on from an end never bends the trail.</summary>
        public static bool EndDrawsOn(int node, int count, bool alt) => !alt && count > 0 && (node == 0 || node == count - 1);

        /// <summary>A wall handle of an end reaches only this far past the end (m, the radius of its dot).</summary>
        public const float EndWallPastM = 2.5f;

        /// <summary>The point lies past end node <paramref name="k"/> by more than EndWallPastM: a press there goes on from the trail and never
        /// takes the end's wall handle. False at an inner node.</summary>
        public static bool PastEnd(TrailShape s, int k, float2 p)
        {
            if (s == null || s.Count < 2 || (k != 0 && k != s.Count - 1))
                return false;
            float2 outward = s.Pos[k] - s.Pos[k == 0 ? 1 : k - 1];
            float len = math.length(outward);
            return len > 0f && math.dot(p - s.Pos[k], outward) > EndWallPastM * len;
        }

        // ---- control nodes

        /// <summary>Is point i a control node? Both ends always are.</summary>
        public static bool IsControl(TrailShape s, int i) =>
            i == 0 || i == s.Count - 1 || (s.Flags[i] & TrailRules.PointControl) != 0;

        /// <summary>The control node indices in order (both ends included). Empty for a shape under 2 points.</summary>
        public static int[] Controls(TrailShape s)
        {
            int n = s == null ? 0 : s.Count;
            if (n < 2)
                return Array.Empty<int>();
            var list = new List<int>();
            for (int i = 0; i < n; i++)
                if (IsControl(s, i))
                    list.Add(i);
            return list.ToArray();
        }

        /// <summary>The two control nodes around arc <paramref name="atM"/>: the section the point lies in.</summary>
        public static void SectionAt(TrailShape s, float atM, out int fromK, out int toK)
        {
            float[] arc = TrailRules.Arc(s.Pos);
            int seg = TrailRules.SegmentAt(arc, atM);
            fromK = 0;
            toK = s.Count - 1;
            for (int i = seg; i >= 0; i--)
                if (IsControl(s, i)) { fromK = i; break; }
            for (int i = seg + 1; i < s.Count; i++)
                if (IsControl(s, i)) { toK = i; break; }
        }

        /// <summary>A control node at arc <paramref name="atM"/>: a point within MinNodeGapM of arc becomes one, else a new point is
        /// inserted there (width and flags of the segment's nearer end, control set). <paramref name="k"/> = its index. A new shape.</summary>
        public static TrailShape InsertNode(TrailShape s, float atM, out int k)
        {
            float[] arc = TrailRules.Arc(s.Pos);
            atM = math.clamp(atM, 0f, arc[arc.Length - 1]);
            int seg = TrailRules.SegmentAt(arc, atM);
            int near = atM - arc[seg] <= arc[seg + 1] - atM ? seg : seg + 1;
            TrailShape o = Copy(s);
            if (math.abs(arc[near] - atM) <= MinNodeGapM)
            {
                o.Flags[near] |= TrailRules.PointControl;
                k = near;
                return o;
            }
            var r = new TrailShape(s.Count + 1);
            float f = (atM - arc[seg]) / math.max(1e-6f, arc[seg + 1] - arc[seg]);
            for (int i = 0, j = 0; i < s.Count; i++, j++)
            {
                r.Pos[j] = s.Pos[i];
                r.Width[j] = s.Width[i];
                r.Flags[j] = s.Flags[i];
                if (i == seg)
                {
                    j++;
                    r.Pos[j] = math.lerp(s.Pos[seg], s.Pos[seg + 1], f);
                    r.Width[j] = math.lerp(s.Width[seg], s.Width[seg + 1], f);
                    r.Flags[j] = (s.Flags[near] & ~(TrailRules.PointControl | TrailRules.PointCorner)) | TrailRules.PointControl;
                }
            }
            k = seg + 1;
            return r;
        }

        // ---- handles

        /// <summary>The node handle: control node <paramref name="k"/> moved to <paramref name="to"/>, the two sections next to it
        /// regenerated (file header). <paramref name="newK"/> = the node's index in the result. Null when k is not a control node.</summary>
        public static TrailShape MoveNode(TrailShape s, int k, float2 to, out int newK) => Regenerate(s, k, to, 0f, false, out newK);

        /// <summary>The one-sided edge handle. <paramref name="left"/> = the left wall (skiing direction). <paramref name="dragM"/> =
        /// how far that wall moves outward (negative: inward). The width changes by the drag (clamped to the tool's range) and the point
        /// moves half of it toward the dragged wall, so the other wall holds; with <paramref name="held"/> (a snapped end) the point stays and
        /// only the width changes. <paramref name="appliedM"/> = the width change after the clamp. The node gets PointWidthByHand.</summary>
        public static TrailShape EdgeDrag(TrailShape s, int k, bool left, float dragM, bool held, out int newK, out float appliedM)
        {
            newK = k;
            appliedM = 0f;
            if (s == null || k < 0 || k >= s.Count || !IsControl(s, k) || !math.isfinite(dragM))
                return null;
            float w0 = s.Width[k];
            float w1 = math.clamp(w0 + dragM, TrailRules.MinWidthM, TrailRules.MaxWidthM);
            appliedM = w1 - w0;
            float2 n = LeftNormal(s.Pos, k);
            float2 to = held ? s.Pos[k] : s.Pos[k] + n * ((left ? 1f : -1f) * appliedM * 0.5f);
            return Regenerate(s, k, to, appliedM, true, out newK);
        }

        /// <summary>The outward drag of an edge handle for a cursor at <paramref name="cursor"/>: how far past the wall (as it was at the
        /// drag's start) the cursor lies, along that wall's outward normal.</summary>
        public static float EdgeDragOf(TrailShape s, int k, bool left, float2 cursor)
        {
            float2 n = LeftNormal(s.Pos, k) * (left ? 1f : -1f);
            return math.dot(cursor - s.Pos[k], n) - s.Width[k] * 0.5f;
        }

        /// <summary>The wall point of node k (left or right of the skiing direction), where the edge handle sits.</summary>
        public static float2 EdgePoint(TrailShape s, int k, bool left) =>
            s.Pos[k] + LeftNormal(s.Pos, k) * ((left ? 0.5f : -0.5f) * s.Width[k]);

        /// <summary>The unit left normal at point i (the bisector of its two segments; RunSourceRules.NormalAt without the miter).</summary>
        public static float2 LeftNormal(float2[] pos, int i) => RunSourceRules.NormalAt(pos, i, out _);

        private static TrailShape Regenerate(TrailShape s, int k, float2 to, float widthDelta, bool byHand, out int newK)
        {
            newK = k;
            if (s == null || s.Count < 2 || k < 0 || k >= s.Count || !IsControl(s, k) || !math.all(math.isfinite(to)))
                return null;
            int n = s.Count;
            int a = k, b = k;
            for (int i = k - 1; i >= 0; i--)
                if (IsControl(s, i)) { a = i; break; }
            for (int i = k + 1; i < n; i++)
                if (IsControl(s, i)) { b = i; break; }
            float2 move = to - s.Pos[k];
            var pos = new List<float2>(n + 8);
            var wid = new List<float>(n + 8);
            var fl = new List<int>(n + 8);
            for (int i = 0; i < a; i++)
                Add(pos, wid, fl, s.Pos[i], s.Width[i], s.Flags[i]);
            if (a < k)
            {
                Add(pos, wid, fl, s.Pos[a], s.Width[a], s.Flags[a]);
                Section(s, a, k, move, widthDelta, true, pos, wid, fl);
            }
            newK = pos.Count;
            int fk = s.Flags[k] | (k > 0 && k < n - 1 ? TrailRules.PointControl : 0) | (byHand ? TrailRules.PointWidthByHand : 0);
            Add(pos, wid, fl, to, ClampWidth(s.Width[k] + widthDelta), fk);
            if (k < b)
            {
                Section(s, k, b, move, widthDelta, false, pos, wid, fl);
                for (int i = b; i < n; i++)
                    Add(pos, wid, fl, s.Pos[i], s.Width[i], s.Flags[i]);
            }
            return FromLists(pos, wid, fl);
        }

        /// <summary>The interior points of the section i0..i1 (both control nodes), displaced and resampled. <paramref name="towardEnd"/>:
        /// the moved node is i1 (the ramp rises along the section), else i0.</summary>
        private static void Section(TrailShape s, int i0, int i1, float2 move, float widthDelta, bool towardEnd,
                                    List<float2> pos, List<float> wid, List<int> fl)
        {
            int m = i1 - i0 + 1;
            var q = new float2[m];
            var w = new float[m];
            var f = new int[m];
            float oldLen = 0f;
            for (int i = i0 + 1; i <= i1; i++)
                oldLen += math.distance(s.Pos[i - 1], s.Pos[i]);
            float run = 0f;
            for (int j = 0; j < m; j++)
            {
                int i = i0 + j;
                if (j > 0)
                    run += math.distance(s.Pos[i - 1], s.Pos[i]);
                float u = oldLen > 1e-6f ? run / oldLen : (float)j / math.max(1, m - 1);
                float r = Smooth(towardEnd ? u : 1f - u);
                q[j] = s.Pos[i] + move * r;
                w[j] = s.Width[i] + widthDelta * r;
                f[j] = s.Flags[i];
            }
            float[] arc = TrailRules.Arc(q);
            float len = arc[m - 1];
            int segs = math.max(1, (int)math.round(len / TrailRules.PointStepM));
            for (int t = 1; t < segs; t++)
            {
                float at = len * t / segs;
                int sg = TrailRules.SegmentAt(arc, at);
                float g = math.saturate((at - arc[sg]) / math.max(1e-6f, arc[sg + 1] - arc[sg]));
                int nearer = g < 0.5f ? sg : sg + 1;
                int flags = f[nearer] & ~(TrailRules.PointControl | TrailRules.PointCorner);
                Add(pos, wid, fl, math.lerp(q[sg], q[sg + 1], g), ClampWidth(math.lerp(w[sg], w[sg + 1], g)), flags);
            }
        }

        private static float Smooth(float u)
        {
            u = math.saturate(u);
            return u * u * (3f - 2f * u);
        }

        private static float ClampWidth(float w) => math.clamp(w, TrailRules.MinWidthM, TrailRules.MaxWidthM);

        // ---- split, join, cut

        /// <summary>Splits at control node <paramref name="k"/> (not an end): head = points 0..k, tail = k..end, the node a control in both.
        /// False when k is not an inner control node or a piece would be shorter than TrailRules.MinLengthM.</summary>
        public static bool Split(TrailShape s, int k, out TrailShape head, out TrailShape tail)
        {
            head = tail = null;
            if (s == null || k <= 0 || k >= s.Count - 1 || !IsControl(s, k))
                return false;
            head = Slice(s, 0, k);
            tail = Slice(s, k, s.Count - 1);
            if (TrailRules.LengthM(head) < TrailRules.MinLengthM || TrailRules.LengthM(tail) < TrailRules.MinLengthM)
            {
                head = tail = null;
                return false;
            }
            return true;
        }

        /// <summary>Joins <paramref name="a"/> and <paramref name="b"/> when a's end is within JoinM of b's start: a's points, the joint
        /// (the midpoint, the mean width, a control node), then b's points. Null when the gap is larger.</summary>
        public static TrailShape Join(TrailShape a, TrailShape b)
        {
            if (a == null || b == null || a.Count < 2 || b.Count < 2)
                return null;
            float2 ea = a.Pos[a.Count - 1], sb = b.Pos[0];
            if (math.distance(ea, sb) > JoinM)
                return null;
            int n = a.Count + b.Count - 1;
            var r = new TrailShape(n);
            for (int i = 0; i < a.Count - 1; i++)
            {
                r.Pos[i] = a.Pos[i];
                r.Width[i] = a.Width[i];
                r.Flags[i] = a.Flags[i];
            }
            int j = a.Count - 1;
            r.Pos[j] = (ea + sb) * 0.5f;
            r.Width[j] = 0.5f * (a.Width[a.Count - 1] + b.Width[0]);
            r.Flags[j] = (a.Flags[a.Count - 1] | b.Flags[0]) | TrailRules.PointControl;
            for (int i = 1; i < b.Count; i++)
            {
                r.Pos[j + i] = b.Pos[i];
                r.Width[j + i] = b.Width[i];
                r.Flags[j + i] = b.Flags[i];
            }
            return r;
        }

        /// <summary>Cuts the section between control nodes <paramref name="fromK"/> &lt; <paramref name="toK"/> out of the trail: head =
        /// 0..fromK, tail = toK..end; a piece shorter than TrailRules.MinLengthM (or a single point) goes with the section (null). False
        /// when fromK / toK are not control nodes in order.</summary>
        public static bool Cut(TrailShape s, int fromK, int toK, out TrailShape head, out TrailShape tail)
        {
            head = tail = null;
            if (s == null || fromK < 0 || toK >= s.Count || fromK >= toK || !IsControl(s, fromK) || !IsControl(s, toK))
                return false;
            if (fromK > 0)
            {
                head = Slice(s, 0, fromK);
                if (TrailRules.LengthM(head) < TrailRules.MinLengthM)
                    head = null;
            }
            if (toK < s.Count - 1)
            {
                tail = Slice(s, toK, s.Count - 1);
                if (TrailRules.LengthM(tail) < TrailRules.MinLengthM)
                    tail = null;
            }
            return true;
        }

        /// <summary>Points first..last (inclusive) as a new shape; both ends become control nodes.</summary>
        public static TrailShape Slice(TrailShape s, int first, int last)
        {
            int n = last - first + 1;
            var r = new TrailShape(n);
            for (int i = 0; i < n; i++)
            {
                r.Pos[i] = s.Pos[first + i];
                r.Width[i] = s.Width[first + i];
                r.Flags[i] = s.Flags[first + i];
            }
            r.Flags[0] |= TrailRules.PointControl;
            r.Flags[n - 1] |= TrailRules.PointControl;
            return r;
        }

        /// <summary>Splits <paramref name="paid"/> over pieces by their plan area: each gets floor(paid x area / total), the rest goes to the
        /// largest piece, so the shares add up to paid exactly. A zero area total splits evenly. Negative paid reads 0.</summary>
        public static int[] SplitPaid(int paid, float[] areas)
        {
            int n = areas == null ? 0 : areas.Length;
            var r = new int[n];
            if (n == 0)
                return r;
            long p = paid > 0 ? paid : 0;
            double total = 0.0;
            int big = 0;
            for (int i = 0; i < n; i++)
            {
                double a = areas[i] > 0f && !float.IsNaN(areas[i]) ? areas[i] : 0.0;
                total += a;
                if (a > (areas[big] > 0f ? areas[big] : 0f))
                    big = i;
            }
            long given = 0;
            for (int i = 0; i < n; i++)
            {
                double a = areas[i] > 0f && !float.IsNaN(areas[i]) ? areas[i] : 0.0;
                r[i] = total > 0.0 ? (int)Math.Floor(p * a / total) : (int)(p / n);
                given += r[i];
            }
            r[big] += (int)(p - given);
            return r;
        }

        // ---- snapping

        /// <summary>The snap of a stroke's start: a lift top station within SnapLiftM (nearest), else another trail (see SnapToTrail).
        /// <paramref name="self"/> = the index of the trail being edited in <paramref name="trails"/> (-1 for a new stroke).
        /// <paramref name="selfWidthM"/> = the stroke's width there: another trail's spine is in reach when the corridors touch
        /// (TouchReachM); negative = no width (half the other's width + SnapTrailMarginM). <paramref name="boxes"/>: as in SnapToTrail.
        /// <paramref name="liftBottoms"/> (a cat track, driven both ways): the start takes a bottom station too, the nearest of both.</summary>
        public static SnapPoint SnapStart(float2 p, IReadOnlyList<float2> liftTops, IReadOnlyList<TrailShape> trails, int self, float selfWidthM = -1f,
                                           IReadOnlyList<TrailBox> boxes = null, IReadOnlyList<float2> liftBottoms = null) =>
            Snap(p, liftTops, SnapKind.LiftTop, trails, self, false, selfWidthM, boxes, liftBottoms);

        /// <summary>The snap of a stroke's end: a lift bottom station within SnapLiftM, else another trail (SnapStart's width rule).
        /// <paramref name="liftTops"/> (a cat track): the end takes a top station too, the nearest of both.</summary>
        public static SnapPoint SnapEnd(float2 p, IReadOnlyList<float2> liftBottoms, IReadOnlyList<TrailShape> trails, int self, float selfWidthM = -1f,
                                         IReadOnlyList<TrailBox> boxes = null, IReadOnlyList<float2> liftTops = null) =>
            Snap(p, liftBottoms, SnapKind.LiftBottom, trails, self, false, selfWidthM, boxes, liftTops);

        /// <summary>The reach (m, from the other trail's spine) at which two corridors touch: both half widths + TouchMarginM.</summary>
        public static float TouchReachM(float otherWidthM, float selfWidthM) => 0.5f * (otherWidthM + selfWidthM) + TouchMarginM;

        /// <summary>Is a saved end snapped (within HoldM of its lift station or another trail)? Rebuilt at load: snaps are never saved.
        /// <paramref name="eitherStation"/>: a cat track's end, held by a top or a bottom station.</summary>
        public static SnapPoint Held(float2 p, bool start, IReadOnlyList<float2> liftTops, IReadOnlyList<float2> liftBottoms,
                                     IReadOnlyList<TrailShape> trails, int self, IReadOnlyList<TrailBox> boxes = null, bool eitherStation = false) =>
            Snap(p, start ? liftTops : liftBottoms, start ? SnapKind.LiftTop : SnapKind.LiftBottom, trails, self, true, -1f, boxes,
                 !eitherStation ? null : start ? liftBottoms : liftTops);

        private static SnapPoint Snap(float2 p, IReadOnlyList<float2> lifts, SnapKind liftKind, IReadOnlyList<TrailShape> trails, int self, bool hold,
                                      float selfWidthM = -1f, IReadOnlyList<TrailBox> boxes = null, IReadOnlyList<float2> otherLifts = null)
        {
            SnapPoint best = SnapPoint.None(p);
            float liftR = hold ? HoldM : SnapLiftM;
            int nl = lifts == null ? 0 : lifts.Count;
            for (int i = 0; i < nl; i++)
            {
                float d = math.distance(p, lifts[i]);
                if (d <= liftR && d < best.DistanceM)
                    best = new SnapPoint { Kind = liftKind, Pos = lifts[i], Target = i, DistanceM = d };
            }
            int no = otherLifts == null ? 0 : otherLifts.Count;
            for (int i = 0; i < no; i++)
            {
                float d = math.distance(p, otherLifts[i]);
                if (d <= liftR && d < best.DistanceM)
                    best = new SnapPoint
                    {
                        Kind = liftKind == SnapKind.LiftTop ? SnapKind.LiftBottom : SnapKind.LiftTop, Pos = otherLifts[i], Target = i, DistanceM = d,
                    };
            }
            if (best.Snapped)
                return best;   // a lift station wins over a trail
            return SnapToTrail(p, trails, self, hold, selfWidthM, boxes);
        }

        /// <summary>Shift+click on end node <paramref name="k"/> joins the trail <paramref name="other"/> found there (SnapToTrail from that
        /// end): the start node meets another trail's end, a last node meets another trail's start. The click and the prompt that offers it
        /// ("Shift+click joins the trail it meets": never on an end with nothing to join) read this one test.</summary>
        public static bool EndJoins(SnapPoint other, int k) =>
            other.Snapped && ((k == 0 && other.Kind == SnapKind.TrailEnd) || (k > 0 && other.Kind == SnapKind.TrailStart));

        /// <summary>The nearest other trail: its start or end point within SnapEndM (HoldM when holding) wins, else its spine within
        /// TouchReachM of it (<paramref name="selfWidthM"/> = the snapping end's width; negative: half its width + SnapTrailMarginM; HoldM
        /// when holding). None when nothing is in reach. <paramref name="boxes"/> (TrailBox.Of(trails)) skips the trails out of reach: the
        /// same answer, fewer spine scans; null scans every trail.</summary>
        public static SnapPoint SnapToTrail(float2 p, IReadOnlyList<TrailShape> trails, int self, bool hold, float selfWidthM = -1f,
                                            IReadOnlyList<TrailBox> boxes = null)
        {
            SnapPoint best = SnapPoint.None(p);
            int nt = trails == null ? 0 : trails.Count;
            float endR = hold ? HoldM : SnapEndM;
            bool skip = boxes != null && boxes.Count == nt;
            for (int j = 0; j < nt; j++)
            {
                TrailShape s = trails[j];
                if (j == self || s == null || s.Count < 2)
                    continue;
                if (skip && OutOfReach(boxes[j], p, hold, endR, selfWidthM))
                    continue;   // no end point and no spine point within any reach: the scan below would take nothing from it
                float ds = math.distance(p, s.Pos[0]), de = math.distance(p, s.Pos[s.Count - 1]);
                if (ds <= endR || de <= endR)
                {
                    bool start = ds <= de;
                    float d = start ? ds : de;
                    // an end point beats a spine hit of any trail (score it as distance - endR)
                    float score = d - endR;
                    if (score < Score(best, endR))
                        best = new SnapPoint
                        {
                            Kind = start ? SnapKind.TrailStart : SnapKind.TrailEnd, Pos = start ? s.Pos[0] : s.Pos[s.Count - 1],
                            Target = j, AtM = start ? 0f : TrailRules.LengthM(s), DistanceM = d, HostWidthM = start ? s.Width[0] : s.Width[s.Count - 1],
                        };
                    continue;
                }
                float dist = TrailRules.DistanceToSpine(s, p, out float at, out float w, out float2 spinePt);
                float reach = hold ? HoldM : selfWidthM >= 0f ? TouchReachM(w, selfWidthM) : w * 0.5f + SnapTrailMarginM;
                if (dist <= reach && dist < Score(best, endR))
                {
                    best = new SnapPoint
                    {
                        Kind = SnapKind.TrailSpine, Pos = spinePt, Target = j, AtM = at, DistanceM = dist, HostWidthM = w,
                    };
                }
            }
            return best;
        }

        /// <summary>A trail snap past the short reach (half the target's width + SnapTrailMarginM) holds only ahead of or beside the end
        /// (<paramref name="outward"/> = the unit direction out of the trail there; zero = unknown): a target behind it means the trail
        /// already crossed that trail, and pulling the end back would fold it. Lift snaps and short snaps always hold.</summary>
        public static SnapPoint Ahead(SnapPoint snap, float2 end, float2 outward)
        {
            if (!snap.Snapped || snap.OnLift || math.lengthsq(outward) < 1e-8f || snap.DistanceM <= snap.HostWidthM * 0.5f + SnapTrailMarginM)
                return snap;
            float2 to = snap.Pos - end;
            return math.dot(to, outward) < -0.5f * math.length(to) ? SnapPoint.None(end) : snap;
        }

        /// <summary>An end of a shape: its point, the unit direction out of the shape there over its last EndDirectionM (zero when the
        /// shape has no length) and its width.</summary>
        public static void EndOf(TrailShape s, bool atStart, out float2 p, out float2 outward, out float widthM)
        {
            int n = s.Count;
            p = atStart ? s.Pos[0] : s.Pos[n - 1];
            widthM = atStart ? s.Width[0] : s.Width[n - 1];
            float[] arc = TrailRules.Arc(s.Pos);
            float len = arc[n - 1];
            float2 inner = TrailRules.PointAt(s.Pos, arc, atStart ? math.min(len, EndDirectionM) : math.max(0f, len - EndDirectionM));
            float2 v = p - inner;
            outward = math.lengthsq(v) > 1e-8f ? math.normalize(v) : float2.zero;
        }

        /// <summary>The stretch (m) an end's direction is read over.</summary>
        public const float EndDirectionM = 15f;

        private static float Score(SnapPoint s, float endR) =>
            !s.Snapped ? float.MaxValue : s.Kind == SnapKind.TrailSpine ? s.DistanceM : s.DistanceM - endR;

        /// <summary>The box's slack (m) in OutOfReach: a projected spine point can land outside the box by float rounding (millimeters on
        /// a map's coordinates). A larger slack only costs time.</summary>
        private const float BoxSlackM = 1f;

        /// <summary>Is <paramref name="box"/> farther from <paramref name="p"/> than SnapToTrail's end radius and its widest spine reach
        /// (TouchReachM grows with the host's width, so the widest point bounds it)? Then no point of that trail can snap.</summary>
        private static bool OutOfReach(TrailBox box, float2 p, bool hold, float endR, float selfWidthM)
        {
            if (float.IsNaN(box.MaxWidthM))
                return false;
            float w = box.MaxWidthM;
            float reach = hold ? HoldM : selfWidthM >= 0f ? TouchReachM(w, selfWidthM) : w * 0.5f + SnapTrailMarginM;
            float r = (reach > endR ? reach : endR) + BoxSlackM;
            float2 d = math.max(float2.zero, math.max(box.Box.xy - p, p - box.Box.zw));
            return math.lengthsq(d) > r * r;
        }

        /// <summary>A raw stroke with its ends snapped: the first sample moved onto <paramref name="start"/>, the last onto
        /// <paramref name="end"/> (when snapped), width kept. The samples near a moved end follow it with a smoothstep ramp over
        /// BendLengthM, so a gap up to the touch reach closes in a bend, not a hook. A new list.</summary>
        public static List<float3> SnapRaw(IReadOnlyList<float3> raw, SnapPoint start, SnapPoint end)
        {
            var r = new List<float3>(raw);
            if (r.Count == 0)
                return r;
            int n = r.Count;   // one sample stays one: two snaps alone draw no trail
            var arc = new float[n];
            for (int i = 1; i < n; i++)
                arc[i] = arc[i - 1] + math.distance(r[i - 1].xy, r[i].xy);
            float total = arc[n - 1];
            var moved = new List<float3>(r);
            if (start.Snapped)
                Bend(moved, r, arc, start.Pos - r[0].xy, total, true);
            if (end.Snapped && n > 1)
                Bend(moved, r, arc, end.Pos - r[n - 1].xy, total, false);
            if (start.Snapped)
                moved[0] = new float3(start.Pos, r[0].z);
            if (end.Snapped)
                moved[n - 1] = new float3(end.Pos, r[n - 1].z);
            return moved;
        }

        /// <summary>The stretch (m) behind a snapped end that bends toward its target: three times the gap (at most about 27 deg off the
        /// stroke's way), at least 10 m, at most 45 % of the stroke.</summary>
        public static float BendLengthM(float gapM, float strokeM) => math.min(math.max(3f * gapM, 10f), 0.45f * strokeM);

        private static void Bend(List<float3> into, List<float3> raw, float[] arc, float2 move, float total, bool fromStart)
        {
            float bend = BendLengthM(math.length(move), total);
            if (!(bend > 0f))
                return;
            for (int i = 0; i < raw.Count; i++)
            {
                float s = fromStart ? arc[i] : total - arc[i];
                if (s >= bend)
                    continue;
                float w = 1f - Smooth(s / bend);
                into[i] = new float3(into[i].xy + move * w, into[i].z);
            }
        }

        /// <summary>Sets the shape's end points exactly onto the snaps (Smooth keeps the ends within float error; the save must be exact).</summary>
        public static void PinEnds(TrailShape s, SnapPoint start, SnapPoint end)
        {
            if (s == null || s.Count < 2)
                return;
            if (start.Snapped)
                s.Pos[0] = start.Pos;
            if (end.Snapped)
                s.Pos[s.Count - 1] = end.Pos;
        }

        /// <summary>A loose end of a saved or planned trail (held by nothing within HoldM) whose corridor touches another trail
        /// (SnapToTrail with its own width there): the end bent onto it (BendEnd), the join a stroke end makes while drawing. Null when
        /// the end is held or nothing is in reach. <paramref name="self"/> = its index in <paramref name="trails"/> (skipped).
        /// <paramref name="boxes"/>: as in SnapToTrail.</summary>
        public static TrailShape JoinLooseEnd(TrailShape s, bool atStart, IReadOnlyList<TrailShape> trails, int self, out SnapPoint host,
                                              IReadOnlyList<TrailBox> boxes = null)
        {
            host = SnapPoint.None(float2.zero);
            if (s == null || s.Count < 2)
                return null;
            int k = atStart ? 0 : s.Count - 1;
            if (SnapToTrail(s.Pos[k], trails, self, true, -1f, boxes).Snapped)
                return null;
            EndOf(s, atStart, out float2 p, out float2 outward, out float w);
            host = Ahead(SnapToTrail(p, trails, self, false, w, boxes), p, outward);
            return host.Snapped ? BendEnd(s, atStart, host.Pos) : null;
        }

        /// <summary>The shape with one end moved to <paramref name="to"/>: the points within BendLengthM of that end follow it with
        /// SnapRaw's smoothstep ramp, a span stretched past 1.5 PointStepM gets a point in its middle, and the rest stays byte for byte.
        /// The end lands exactly on <paramref name="to"/> with its width and flags.</summary>
        public static TrailShape BendEnd(TrailShape s, bool atStart, float2 to)
        {
            int n = s.Count;
            int k = atStart ? 0 : n - 1;
            float2 move = to - s.Pos[k];
            float[] arc = TrailRules.Arc(s.Pos);
            float total = arc[n - 1];
            float bend = BendLengthM(math.length(move), total);
            var moved = new float2[n];
            for (int i = 0; i < n; i++)
            {
                float d = atStart ? arc[i] : total - arc[i];
                moved[i] = bend > 0f && d < bend ? s.Pos[i] + move * (1f - Smooth(d / bend)) : s.Pos[i];
            }
            moved[k] = to;
            var pos = new List<float2>(n + 8);
            var wid = new List<float>(n + 8);
            var fl = new List<int>(n + 8);
            for (int i = 0; i < n; i++)
            {
                if (i > 0 && math.distance(moved[i - 1], moved[i]) > 1.5f * TrailRules.PointStepM)
                    Add(pos, wid, fl, 0.5f * (moved[i - 1] + moved[i]), 0.5f * (s.Width[i - 1] + s.Width[i]),
                        s.Flags[i - 1] & ~(TrailRules.PointControl | TrailRules.PointCorner));
                Add(pos, wid, fl, moved[i], s.Width[i], s.Flags[i]);
            }
            return FromLists(pos, wid, fl);
        }

        // ---- junctions

        /// <summary>Every junction between the shapes (file header). An end that lies on another trail's spine within HoldM: Chain when it
        /// meets the other's start / end in the right order, Shared for two starts or two ends (recorded once, From &lt; To), else Split
        /// (a start on the spine) or Merge (an end on the spine). <paramref name="into"/> is cleared first. Deterministic order.
        /// A trail whose box is out of reach is skipped: same list, few spine scans. The boxes are local (the sign planner calls from a worker).</summary>
        public static void FindJunctions(IReadOnlyList<TrailShape> shapes, List<TrailJunction> into)
        {
            into.Clear();
            int n = shapes == null ? 0 : shapes.Count;
            List<TrailBox> boxes = TrailBox.Of(shapes);
            for (int i = 0; i < n; i++)
            {
                TrailShape a = shapes[i];
                if (a == null || a.Count < 2)
                    continue;
                for (int e = 0; e < 2; e++)
                {
                    bool fromStart = e == 0;
                    float2 p = fromStart ? a.Pos[0] : a.Pos[a.Count - 1];
                    for (int j = 0; j < n; j++)
                    {
                        TrailShape b = shapes[j];
                        if (j == i || b == null || b.Count < 2 || OutOfReach(boxes[j], p, true, HoldM, 0f))
                            continue;
                        float ds = math.distance(p, b.Pos[0]), de = math.distance(p, b.Pos[b.Count - 1]);
                        if (ds <= HoldM || de <= HoldM)
                        {
                            bool onStart = ds <= de;
                            if (!fromStart && onStart)
                                into.Add(new TrailJunction { Kind = JunctionKind.Chain, From = i, To = j, FromStart = false, AtM = 0f, Pos = p });
                            else if (fromStart == onStart && i < j)
                                into.Add(new TrailJunction
                                {
                                    Kind = fromStart ? JunctionKind.SharedStart : JunctionKind.SharedEnd, From = i, To = j, FromStart = fromStart,
                                    AtM = onStart ? 0f : TrailRules.LengthM(b), Pos = p,
                                });
                            continue;   // a start on the other's end is the other's Chain (recorded from there)
                        }
                        float d = TrailRules.DistanceToSpine(b, p, out float at, out _);
                        if (d <= HoldM)
                            into.Add(new TrailJunction
                            {
                                Kind = fromStart ? JunctionKind.Split : JunctionKind.Merge, From = i, To = j, FromStart = fromStart, AtM = at, Pos = p,
                            });
                    }
                }
            }
        }

        /// <summary>How many distinct junction points (within HoldM of each other) the list holds.</summary>
        public static int JunctionPoints(List<TrailJunction> js)
        {
            var pts = new List<float2>();
            foreach (TrailJunction j in js)
            {
                bool seen = false;
                foreach (float2 q in pts)
                    if (math.distance(q, j.Pos) <= HoldM) { seen = true; break; }
                if (!seen)
                    pts.Add(j.Pos);
            }
            return pts.Count;
        }

        // ---- the pinned band

        /// <summary>m_Flags after a geometry edit (stroke, handle, width, split, join, cut): the pinned band bit cleared, every other bit as
        /// read (spare rule).</summary>
        public static int ClearPin(int flags) => flags & ~TrailRules.FlagBandPinned;

        /// <summary>A geometry edit's pin clear on the whole value: with the bit set, m_Rating held the pinned band, so it goes to 0 with the
        /// bit (a later meaning of m_Rating 1-4, the player's override, must never inherit an old run's band). Without the bit, both stay.</summary>
        public static void ClearPin(ref int flags, ref byte rating)
        {
            if ((flags & TrailRules.FlagBandPinned) == 0)
                return;
            flags &= ~TrailRules.FlagBandPinned;
            rating = 0;
        }

        /// <summary>The pinned band of a trail: true with the band when the pin bit is set and m_Rating holds a band (1-4 = SlopeBand Green
        /// .. DoubleBlack); otherwise false (the trail is rated from its geometry).</summary>
        public static bool PinnedBand(int flags, byte rating, out SlopeBand band)
        {
            band = SlopeBand.Flat;
            if ((flags & TrailRules.FlagBandPinned) == 0 || rating < (byte)SlopeBand.Green || rating > (byte)SlopeBand.DoubleBlack)
                return false;
            band = (SlopeBand)rating;
            return true;
        }

        // ---- helpers

        public static TrailShape Copy(TrailShape s)
        {
            var r = new TrailShape(s.Count);
            Array.Copy(s.Pos, r.Pos, s.Count);
            Array.Copy(s.Width, r.Width, s.Count);
            Array.Copy(s.Flags, r.Flags, s.Count);
            return r;
        }

        /// <summary>The shape from a grade-tool center line (cat track as a trail): points about every PointStepM of the line's arc (ends
        /// kept), one width, control nodes at both ends and about every ControlEveryM. Null for fewer than 2 points or no length.</summary>
        public static TrailShape FromLine(IReadOnlyList<float2> line, float widthM)
        {
            if (line == null || line.Count < 2)
                return null;
            var pts = new float2[line.Count];
            for (int i = 0; i < pts.Length; i++)
                pts[i] = line[i];
            float[] arc = TrailRules.Arc(pts);
            float total = arc[arc.Length - 1];
            if (!(total > 0f))
                return null;
            int pc = math.clamp((int)math.ceil(total / TrailRules.PointStepM) + 1, 2, TrailRules.MaxPoints);
            var s = new TrailShape(pc);
            int every = math.max(1, (int)math.round(TrailRules.ControlEveryM / (total / (pc - 1))));
            for (int k = 0; k < pc; k++)
            {
                s.Pos[k] = TrailRules.PointAt(pts, arc, math.min(total, k * total / (pc - 1)));
                s.Width[k] = ClampWidth(widthM);
                s.Flags[k] = k == 0 || k == pc - 1 || k % every == 0 ? TrailRules.PointControl : 0;
            }
            s.Pos[0] = pts[0];
            s.Pos[pc - 1] = pts[pts.Length - 1];
            return s;
        }

        private static void Add(List<float2> pos, List<float> wid, List<int> fl, float2 p, float w, int f)
        {
            pos.Add(p);
            wid.Add(w);
            fl.Add(f);
        }

        private static TrailShape FromLists(List<float2> pos, List<float> wid, List<int> fl)
        {
            var r = new TrailShape(pos.Count);
            for (int i = 0; i < pos.Count; i++)
            {
                r.Pos[i] = pos[i];
                r.Width[i] = wid[i];
                r.Flags[i] = fl[i];
            }
            return r;
        }
    }
}
