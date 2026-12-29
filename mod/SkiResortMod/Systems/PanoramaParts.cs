// The split of a ski area into parts that get a panorama of their own. Pure code (Unity.Mathematics only; every buffer is the caller's),
// deterministic, and independent of the order of the trails and lifts except between exact ties.
// - A split is worth what its pictures show: each trail counts by how large its part's best view draws it (up to ReadableScale) and by
//   how squarely its slope faces that view. Each further part costs PartCost, each trail or lift cut from its neighbors a little.
// - Greedy: every trail and every lift station starts alone, the two groups that lose least merge until the next merge would lose more
//   than it saves; then single trails and stations move where they gain.
// - A lift whose stations end in two parts is a link lift. It belongs to both.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The automatic part names. The compass ones go by the direction from the main base (the order of BaseName's); Empty: an area whose lifts were all moved out.</summary>
    public enum PartName : byte { Main = 0, Upper = 1, Summit = 2, North = 3, Northeast, East, Southeast, South, Southwest, West, Northwest, Empty }

    public static class PanoramaParts
    {
        /// <summary>At most this many parts; more trails and stations than MaxElements are not split.</summary>
        public const int MaxParts = PanoramaAreaEdits.MaxParts, MaxElements = 384;

        /// <summary>The azimuths a part's view can take (the panorama's own scan steps).</summary>
        public const int Views = PanoramaAreaEdits.Views;

        /// <summary>The drawn scale (px/m in a FramePx square picture) from which a trail reads well: larger is worth nothing more.</summary>
        public const float ReadableScale = 0.55f, FramePx = 1024f;

        /// <summary>Shares of the whole area's weight: what one more part costs, what a split must gain over one picture to be made at all
        /// (a resort that reads well in one picture is not split), and what must be gained to give up a kept split.</summary>
        public const float PartCost = 0.03f, SplitGain = 0.08f, KeepGain = 0.03f;

        /// <summary>The cost of a trail end cut from the station it starts or ends at, as a share of the trail's weight, and of a lift
        /// line cut between two parts, in the weight's unit (the square root of a meter).</summary>
        public const float CutTrail = 0.20f, CutLift = 6f;

        /// <summary>The cost of two lift bases of one base area (BaseAreaRules.LinkM) in two parts: never paid, a base area is not cut.</summary>
        public const float CutBase = 1e4f;

        /// <summary>A trail end belongs to the nearest station within this distance; a trail end within JoinM of another trail joins it.</summary>
        public const float StationM = 250f, JoinM = 60f;

        /// <summary>The room around a part's lines, and the step along a trail (m).</summary>
        public const float PadM = 90f, StepM = 20f;

        // ---- a part's picture: what it shows of the other parts --------------------------------------------------------------------------

        /// <summary>PanoLift.Shows: the whole lift belongs to the picture; a link lift of which only the base (or the top) station does (its
        /// line is drawn in full and runs out of the picture); a lift of another part.</summary>
        public const int LiftWhole = 0, LiftBase = 1, LiftTop = 2, LiftPale = 3;

        public static bool BaseShown(int shows) => shows == LiftWhole || shows == LiftBase;

        public static bool TopShown(int shows) => shows == LiftWhole || shows == LiftTop;

        public static int ShowsOf(bool baseIn, bool topIn) => baseIn ? (topIn ? LiftWhole : LiftBase) : topIn ? LiftTop : LiftPale;

        /// <summary>The trails and lifts of the other parts: one thin quiet line each, no casing, no ticks, no name.</summary>
        public static float3 PaleInk => new float3(112f, 122f, 150f);
        public const float PaleAlpha = 0.62f, PaleWidth = 0.7f, PaleStationPx = 1.7f;

        private const float PitchDeg = 36f;
        private const int Rec = 5;   // per element and view: lateral min, max, screen-up min, max, the weighted facing

        /// <summary>The buffers of one run. Own: the part of every trail, then of every lift base and top (nt + 2 l, nt + 2 l + 1).</summary>
        public struct Buffers<TF> where TF : struct, PanoramaPasses.IFloats
        {
            public TF Own, Elem, Weight, Link, Loss, Group, Tmp;
        }

        /// <summary>Splits the area. <paramref name="b"/>.Own holds the kept split on entry when <paramref name="hasKept"/> (-1 = a new trail or
        /// station) and the split on return, parts numbered 0 .. n-1 (the main part first is the caller's NameOf order). Returns the number
        /// of parts; <paramref name="gain"/>: what the split gains over one picture, as a share of the weight, the parts' cost paid.</summary>
        public static int Split<TH, TF, TT, TL, TP>(ref TH hf, ref TP pts, ref TT trails, ref TL lifts, ref Buffers<TF> b, bool hasKept, out float gain)
            where TH : struct, PanoramaRules.IHeightField where TF : struct, PanoramaPasses.IFloats
            where TT : struct, PanoramaPasses.IItems<PanoTrail> where TL : struct, PanoramaPasses.IItems<PanoLift> where TP : struct, PanoramaPasses.IItems<float2>
        {
            int nt = trails.Count, n = nt + 2 * lifts.Count;
            gain = 0f;
            if (hasKept && b.Own.Count != n)
                hasKept = false;
            if (!hasKept)
            {
                b.Own.Resize(n);
                for (int i = 0; i < n; i++)
                    b.Own.Set(i, -1f);
            }
            if (nt < 2 || lifts.Count == 0 || n > MaxElements)
            {
                for (int i = 0; i < n; i++)
                    b.Own.Set(i, 0f);
                return n > 0 ? 1 : 0;
            }
            Measure(ref hf, ref pts, ref trails, ref lifts, ref b);
            Links(ref pts, ref trails, ref lifts, ref b);
            float all = 0f;
            for (int i = 0; i < n; i++)
                all += b.Weight.Get(i);

            b.Tmp.Resize(n);
            for (int i = 0; i < n; i++)
                b.Tmp.Set(i, b.Own.Get(i));
            Merge(ref b, n, nt, all);
            int parts = Compact(ref b, n);
            parts = Move(ref b, n, nt, parts, all);
            float worth = Worth(ref b, n, parts, all);

            int keptParts = 0;
            if (hasKept)
            {
                // the kept split with the new trails placed: it stays unless the fresh one is clearly better
                for (int i = 0; i < n; i++)
                {
                    float fresh = b.Own.Get(i);
                    b.Own.Set(i, b.Tmp.Get(i));
                    b.Tmp.Set(i, fresh);
                }
                int kept = keptParts = Place(ref b, n, nt, all);
                if (kept > 0 && Worth(ref b, n, kept, all) >= worth - KeepGain * all)
                {
                    parts = kept;
                    worth = Worth(ref b, n, kept, all);
                }
                else
                    for (int i = 0; i < n; i++)
                        b.Own.Set(i, b.Tmp.Get(i));
            }
            for (int i = 0; i < n; i++)
                b.Tmp.Set(i, 0f);
            Pool(ref b, ref b.Tmp, n, 0, 0);
            gain = (worth - Value(ref b, 0, out _)) / math.max(all, 1f);
            // a kept split goes only when it falls clearly under the bar, a new one comes only over it
            if (parts < 2 || gain >= (hasKept && keptParts > 1 ? SplitGain - KeepGain : SplitGain))
                return parts;
            for (int i = 0; i < n; i++)
                b.Own.Set(i, 0f);
            gain = 0f;
            return 1;
        }

        // ---- the elements ---------------------------------------------------------------------------------------------------------------

        private static void Measure<TH, TF, TT, TL, TP>(ref TH hf, ref TP pts, ref TT trails, ref TL lifts, ref Buffers<TF> b)
            where TH : struct, PanoramaRules.IHeightField where TF : struct, PanoramaPasses.IFloats
            where TT : struct, PanoramaPasses.IItems<PanoTrail> where TL : struct, PanoramaPasses.IItems<PanoLift> where TP : struct, PanoramaPasses.IItems<float2>
        {
            int nt = trails.Count, n = nt + 2 * lifts.Count;
            b.Elem.Resize(n * Views * Rec);
            b.Weight.Resize(n);
            for (int e = 0; e < n; e++)
                for (int k = 0; k < Views; k++)
                    Open(ref b.Elem, (e * Views + k) * Rec);
            for (int t = 0; t < nt; t++)
            {
                PanoTrail tr = trails.Get(t);
                bool loop = tr.Loop != 0;
                int segs = loop ? tr.Count : tr.Count - 1;
                float len = 0f;
                for (int i = 0; i < segs; i++)
                    len += math.distance(pts.Get(tr.First + i), pts.Get(tr.First + (i + 1) % tr.Count));
                float w = PanoramaFraming.TrailWeight(len, loop);
                b.Weight.Set(t, w);
                for (int i = 0; i < segs; i++)
                {
                    float2 p = pts.Get(tr.First + i), q = pts.Get(tr.First + (i + 1) % tr.Count);
                    float seg = math.distance(p, q);
                    int m = math.max(1, (int)math.ceil(seg / StepM));
                    for (int j = 0; j < m; j++)
                        Sample(ref hf, ref b.Elem, t, math.lerp(p, q, (j + 0.5f) / m), len > 0f ? w * seg / (m * len) : 0f);
                    if (i == 0)
                        Sample(ref hf, ref b.Elem, t, p, 0f);
                    if (i == segs - 1)
                        Sample(ref hf, ref b.Elem, t, q, 0f);
                }
            }
            for (int l = 0; l < lifts.Count; l++)
            {
                PanoLift lift = lifts.Get(l);
                for (int end = 0; end < 2; end++)
                {
                    b.Weight.Set(nt + 2 * l + end, PanoramaFraming.StationWeight);
                    Sample(ref hf, ref b.Elem, nt + 2 * l + end, end == 0 ? lift.Base : lift.Top, PanoramaFraming.StationWeight);
                }
            }
        }

        private static void Open<TF>(ref TF a, int at) where TF : struct, PanoramaPasses.IFloats
        {
            a.Set(at, float.MaxValue);
            a.Set(at + 1, float.MinValue);
            a.Set(at + 2, float.MaxValue);
            a.Set(at + 3, float.MinValue);
            a.Set(at + 4, 0f);
        }

        private static void Sample<TH, TF>(ref TH hf, ref TF elem, int e, float2 p, float w)
            where TH : struct, PanoramaRules.IHeightField where TF : struct, PanoramaPasses.IFloats
        {
            float h = hf.Height(p.x, p.y);
            const float g = 12f;
            float2 grade = new float2(hf.Height(p.x + g, p.y) - hf.Height(p.x - g, p.y), hf.Height(p.x, p.y + g) - hf.Height(p.x, p.y - g)) / (2f * g);
            float inv = 1f / math.sqrt(1f + math.lengthsq(grade));
            math.sincos(math.radians(PitchDeg), out float sin, out float cos);
            for (int k = 0; k < Views; k++)
            {
                math.sincos(k * 2f * math.PI / Views, out float s, out float c);
                float l = p.x * c - p.y * s, d = p.x * s + p.y * c, u = d * sin + h * PanoramaRules.Exaggeration * cos;
                int at = (e * Views + k) * Rec;
                elem.Set(at, math.min(elem.Get(at), l));
                elem.Set(at + 1, math.max(elem.Get(at + 1), l));
                elem.Set(at + 2, math.min(elem.Get(at + 2), u));
                elem.Set(at + 3, math.max(elem.Get(at + 3), u));
                // the ground's normal toward the viewer: a slope that rises away from the viewer is seen square, one that falls away is hidden
                elem.Set(at + 4, elem.Get(at + 4) + w * math.saturate((sin + (grade.x * s + grade.y * c) * cos) * inv));
            }
        }

        /// <summary>Link[i n + j]: what cutting i from j costs (both halves of the matrix).</summary>
        private static void Links<TF, TT, TL, TP>(ref TP pts, ref TT trails, ref TL lifts, ref Buffers<TF> b) where TF : struct, PanoramaPasses.IFloats
            where TT : struct, PanoramaPasses.IItems<PanoTrail> where TL : struct, PanoramaPasses.IItems<PanoLift> where TP : struct, PanoramaPasses.IItems<float2>
        {
            int nt = trails.Count, n = nt + 2 * lifts.Count;
            b.Link.Resize(n * n);
            for (int i = 0; i < n * n; i++)
                b.Link.Set(i, 0f);
            for (int l = 0; l < lifts.Count; l++)
            {
                Join(ref b.Link, n, nt + 2 * l, nt + 2 * l + 1, CutLift);
                for (int o = 0; o < l; o++)
                    if (math.distance(lifts.Get(l).Base, lifts.Get(o).Base) <= BaseAreaRules.LinkM)
                        Join(ref b.Link, n, nt + 2 * l, nt + 2 * o, CutBase);
            }
            for (int t = 0; t < nt; t++)
            {
                PanoTrail tr = trails.Get(t);
                if (tr.Count == 0)
                    continue;
                float cost = CutTrail * b.Weight.Get(t);
                for (int end = 0; end < (tr.Loop != 0 ? 1 : 2); end++)
                {
                    float2 p = pts.Get(tr.First + (end == 0 ? 0 : tr.Count - 1));
                    int station = -1, trail = -1;
                    float bestS = StationM, bestT = JoinM;
                    for (int l = 0; l < 2 * lifts.Count; l++)
                    {
                        PanoLift lift = lifts.Get(l / 2);
                        float2 at = (l & 1) == 0 ? lift.Base : lift.Top;
                        float dist = tr.Loop != 0 ? Nearest(ref pts, tr, at) : math.distance(p, at);
                        if (dist < bestS)
                        {
                            bestS = dist;
                            station = nt + l;
                        }
                    }
                    if (tr.Loop == 0)
                        for (int o = 0; o < nt; o++)
                        {
                            float dist = o == t ? JoinM : Nearest(ref pts, trails.Get(o), p);
                            if (dist < bestT)
                            {
                                bestT = dist;
                                trail = o;
                            }
                        }
                    if (station >= 0)
                        Join(ref b.Link, n, t, station, cost);
                    if (trail >= 0)
                        Join(ref b.Link, n, t, trail, cost);
                }
            }
        }

        private static void Join<TF>(ref TF link, int n, int i, int j, float cost) where TF : struct, PanoramaPasses.IFloats
        {
            link.Set(i * n + j, link.Get(i * n + j) + cost);
            link.Set(j * n + i, link.Get(j * n + i) + cost);
        }

        private static float Nearest<TP>(ref TP pts, in PanoTrail tr, float2 p) where TP : struct, PanoramaPasses.IItems<float2>
        {
            float best = float.MaxValue;
            for (int i = 0; i < tr.Count - 1; i++)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, pts.Get(tr.First + i), pts.Get(tr.First + i + 1)));
            return best;
        }

        // ---- the groups -----------------------------------------------------------------------------------------------------------------

        /// <summary>The value of the group record <paramref name="g"/>: its weight times drawn size times facing, in its best view.</summary>
        private static float Value<TF>(ref Buffers<TF> b, int g, out int view) where TF : struct, PanoramaPasses.IFloats
        {
            float best = -1f;
            view = 0;
            for (int k = 0; k < Views; k++)
            {
                float v = ValueOf(ref b.Group, (g * Views + k) * Rec);
                if (v > best)
                {
                    best = v;
                    view = k;
                }
            }
            return math.max(best, 0f);
        }

        private static float ValueOf<TF>(ref TF a, int at) where TF : struct, PanoramaPasses.IFloats =>
            ValueOf(a.Get(at), a.Get(at + 1), a.Get(at + 2), a.Get(at + 3), a.Get(at + 4));

        private static float ValueOf(float l0, float l1, float u0, float u1, float face)
        {
            if (l1 < l0)
                return 0f;
            float scale = FramePx * math.min((1f - 2f * PanoramaPasses.SideShare) / (l1 - l0 + 2f * PadM), (PanoramaPasses.BottomShare - PanoramaPasses.TopShare) / (u1 - u0 + 2f * PadM));
            return face * math.min(1f, scale / ReadableScale);
        }

        /// <summary>The value of two groups drawn as one.</summary>
        private static float Both<TF>(ref TF a, int g, int h) where TF : struct, PanoramaPasses.IFloats
        {
            float best = 0f;
            for (int k = 0; k < Views; k++)
            {
                int p = (g * Views + k) * Rec, q = (h * Views + k) * Rec;
                best = math.max(best, ValueOf(math.min(a.Get(p), a.Get(q)), math.max(a.Get(p + 1), a.Get(q + 1)), math.min(a.Get(p + 2), a.Get(q + 2)),
                    math.max(a.Get(p + 3), a.Get(q + 3)), a.Get(p + 4) + a.Get(q + 4)));
            }
            return best;
        }

        private static void Into<TF>(ref TF to, int g, ref TF from, int h) where TF : struct, PanoramaPasses.IFloats
        {
            for (int k = 0; k < Views; k++)
            {
                int p = (g * Views + k) * Rec, q = (h * Views + k) * Rec;
                to.Set(p, math.min(to.Get(p), from.Get(q)));
                to.Set(p + 1, math.max(to.Get(p + 1), from.Get(q + 1)));
                to.Set(p + 2, math.min(to.Get(p + 2), from.Get(q + 2)));
                to.Set(p + 3, math.max(to.Get(p + 3), from.Get(q + 3)));
                to.Set(p + 4, to.Get(p + 4) + from.Get(q + 4));
            }
        }

        /// <summary>Record <paramref name="g"/> = the elements <paramref name="own"/> gives to <paramref name="part"/>.</summary>
        private static void Pool<TF>(ref Buffers<TF> b, ref TF own, int n, int part, int g) where TF : struct, PanoramaPasses.IFloats
        {
            if (b.Group.Count < (g + 1) * Views * Rec)
                b.Group.Resize((g + 1) * Views * Rec);
            for (int k = 0; k < Views; k++)
                Open(ref b.Group, (g * Views + k) * Rec);
            for (int e = 0; e < n; e++)
                if ((int)own.Get(e) == part)
                    Into(ref b.Group, g, ref b.Elem, e);
        }

        /// <summary>A small cost per meter of a group's size: of two merges that lose nothing, the nearer pair goes first.</summary>
        private const float SpanCost = 1e-4f;

        private static float LossOf<TF>(ref Buffers<TF> b, int n, int i, int j) where TF : struct, PanoramaPasses.IFloats
        {
            int p = i * Views * Rec, q = j * Views * Rec, r = Views / 4 * Rec;
            float wide = math.max(b.Group.Get(p + 1), b.Group.Get(q + 1)) - math.min(b.Group.Get(p), b.Group.Get(q));
            float deep = math.max(b.Group.Get(p + r + 1), b.Group.Get(q + r + 1)) - math.min(b.Group.Get(p + r), b.Group.Get(q + r));
            return Value(ref b, i, out _) + Value(ref b, j, out _) - Both(ref b.Group, i, j) - b.Link.Get(i * n + j) + SpanCost * (wide + deep);
        }

        /// <summary>Agglomerates into b.Own. Group i's record sits at its lowest element's index; Loss holds the pairs' losses.</summary>
        private static void Merge<TF>(ref Buffers<TF> b, int n, int nt, float all) where TF : struct, PanoramaPasses.IFloats
        {
            b.Group.Resize(n * Views * Rec);
            for (int i = 0; i < n * Views * Rec; i++)
                b.Group.Set(i, b.Elem.Get(i));
            for (int i = 0; i < n; i++)
                b.Own.Set(i, i);
            // the link matrix is summed over groups while merging, then rebuilt by the caller's need (Cut reads elements): keep a copy
            b.Loss.Resize(2 * n * n);
            for (int i = 0; i < n * n; i++)
                b.Loss.Set(n * n + i, b.Link.Get(i));
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    b.Loss.Set(i * n + j, LossOf(ref b, n, i, j));
            for (int left = n; left > 1; left--)
            {
                int gi = -1, gj = -1, bi = -1, bj = -1;
                float best = float.MaxValue, bad = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    if ((int)b.Own.Get(i) != i)
                        continue;
                    bool okI = Whole(ref b.Own, n, nt, i);
                    for (int j = i + 1; j < n; j++)
                    {
                        if ((int)b.Own.Get(j) != j)
                            continue;
                        float loss = b.Loss.Get(i * n + j);
                        if (loss < best)
                        {
                            best = loss;
                            gi = i;
                            gj = j;
                        }
                        if (loss < bad && (!okI || !Whole(ref b.Own, n, nt, j)))
                        {
                            bad = loss;
                            bi = i;
                            bj = j;
                        }
                    }
                }
                if (best > PartCost * all && left <= MaxParts)
                {
                    // only a group without a trail or without a station still has to go
                    if (bi < 0)
                        break;
                    gi = bi;
                    gj = bj;
                }
                if (gi < 0)
                    break;   // no pair with a loss that is a number
                Into(ref b.Group, gi, ref b.Group, gj);
                for (int e = 0; e < n; e++)
                    if ((int)b.Own.Get(e) == gj)
                        b.Own.Set(e, gi);
                for (int j = 0; j < n; j++)
                {
                    b.Link.Set(gi * n + j, b.Link.Get(gi * n + j) + b.Link.Get(gj * n + j));
                    b.Link.Set(j * n + gi, b.Link.Get(gi * n + j));
                }
                for (int j = 0; j < n; j++)
                    if (j != gi && (int)b.Own.Get(j) == j)
                        b.Loss.Set(math.min(gi, j) * n + math.max(gi, j), LossOf(ref b, n, math.min(gi, j), math.max(gi, j)));
            }
            for (int i = 0; i < n * n; i++)
                b.Link.Set(i, b.Loss.Get(n * n + i));
        }

        /// <summary>A part shows at least one trail and one lift station.</summary>
        private static bool Whole<TF>(ref TF own, int n, int nt, int part) where TF : struct, PanoramaPasses.IFloats
        {
            bool trail = false, station = false;
            for (int e = 0; e < n; e++)
                if ((int)own.Get(e) == part)
                {
                    trail |= e < nt;
                    station |= e >= nt;
                }
            return trail && station;
        }

        /// <summary>Numbers the parts 0 .. n-1 in the order of their first element.</summary>
        private static int Compact<TF>(ref Buffers<TF> b, int n) where TF : struct, PanoramaPasses.IFloats
        {
            int parts = 0;
            for (int e = 0; e < n; e++)
            {
                int old = (int)b.Own.Get(e);
                if (old < 0)
                    continue;
                for (int o = e; o < n; o++)
                    if ((int)b.Own.Get(o) == old)
                        b.Own.Set(o, -2f - parts);
                parts++;
            }
            for (int e = 0; e < n; e++)
                b.Own.Set(e, -2f - b.Own.Get(e));
            return parts;
        }

        private static float Cut<TF>(ref Buffers<TF> b, int n) where TF : struct, PanoramaPasses.IFloats
        {
            float cut = 0f;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (b.Own.Get(i) != b.Own.Get(j))
                        cut += b.Link.Get(i * n + j);
            return cut;
        }

        private static float Worth<TF>(ref Buffers<TF> b, int n, int parts, float all) where TF : struct, PanoramaPasses.IFloats
        {
            float sum = 0f;
            for (int p = 0; p < parts; p++)
            {
                Pool(ref b, ref b.Own, n, p, p);
                sum += Value(ref b, p, out _);
            }
            return sum - Cut(ref b, n) - PartCost * all * (parts - 1);
        }

        /// <summary>Moves single trails and stations to the part where the split is worth most, a few rounds; a part left without a trail or a
        /// station gives the rest to its neighbors.</summary>
        private static int Move<TF>(ref Buffers<TF> b, int n, int nt, int parts, float all) where TF : struct, PanoramaPasses.IFloats
        {
            if (parts < 2)
                return parts;
            float worth = Worth(ref b, n, parts, all);
            for (int round = 0; round < 4; round++)
            {
                bool moved = false;
                for (int e = 0; e < n; e++)
                {
                    int from = (int)b.Own.Get(e), to = from;
                    for (int p = 0; p < parts; p++)
                    {
                        if (p == from)
                            continue;
                        b.Own.Set(e, p);
                        float w = Whole(ref b.Own, n, nt, from) ? Worth(ref b, n, parts, all) : float.MinValue;
                        if (w > worth + 1e-3f * all)
                        {
                            worth = w;
                            to = p;
                        }
                    }
                    b.Own.Set(e, to);
                    moved |= to != from;
                }
                if (!moved)
                    break;
            }
            return parts;
        }

        /// <summary>The kept split with every new element (-1) in the part where it is worth most. 0 = the kept split no longer stands.</summary>
        private static int Place<TF>(ref Buffers<TF> b, int n, int nt, float all) where TF : struct, PanoramaPasses.IFloats
        {
            int parts = Compact(ref b, n);
            if (parts == 0 || parts > MaxParts)
                return 0;
            for (int e = 0; e < n; e++)
            {
                if (b.Own.Get(e) >= 0f)
                    continue;
                float best = float.MinValue;
                int to = 0;
                for (int p = 0; p < parts; p++)
                {
                    b.Own.Set(e, p);
                    float w = Worth(ref b, n, parts, all);
                    if (w > best)
                    {
                        best = w;
                        to = p;
                    }
                }
                b.Own.Set(e, to);
            }
            for (int p = 0; p < parts; p++)
                if (!Whole(ref b.Own, n, nt, p))
                    return 0;
            return parts;
        }

        // ---- order and names --------------------------------------------------------------------------------------------------------------

        /// <summary>A part's middle lies at least this far (m) above the main part's to be called by its height.</summary>
        public const float UpperM = 200f;

        /// <summary>A part's record in the names list: name (PartName), number (0 the first of its name, then 2, 3, ...), the middle x, height, z.</summary>
        public const int NameStride = 5;

        /// <summary>Per element of a split (every trail, then every lift's base and top): the middle x, height, z, and 1 (0 = a trail without points).</summary>
        public const int AtStride = 4;

        /// <summary>What a split needs of the terrain once it is made: <paramref name="at"/> (AtStride) and per trail its highest and its lowest
        /// point (x, z, x, z).</summary>
        public static void Elements<TH, TF, TT, TL, TP>(ref TH hf, ref TP pts, ref TT trails, ref TL lifts, ref TF at, ref TF ends)
            where TH : struct, PanoramaRules.IHeightField where TF : struct, PanoramaPasses.IFloats
            where TT : struct, PanoramaPasses.IItems<PanoTrail> where TL : struct, PanoramaPasses.IItems<PanoLift> where TP : struct, PanoramaPasses.IItems<float2>
        {
            at.Clear();
            ends.Clear();
            void Put(ref TH heights, ref TF to, float2 p, float has)
            {
                to.Add(p.x);
                to.Add(has > 0f ? heights.Height(p.x, p.y) : 0f);
                to.Add(p.y);
                to.Add(has);
            }
            for (int t = 0; t < trails.Count; t++)
            {
                PanoTrail tr = trails.Get(t);
                float2 mid = float2.zero, top = float2.zero, low = float2.zero;
                float hi = float.MinValue, lo = float.MaxValue;
                for (int i = 0; i < tr.Count; i++)
                {
                    float2 p = pts.Get(tr.First + i);
                    float h = hf.Height(p.x, p.y);
                    mid += p / tr.Count;
                    if (h > hi) { hi = h; top = p; }
                    if (h < lo) { lo = h; low = p; }
                }
                Put(ref hf, ref at, mid, tr.Count > 0 ? 1f : 0f);
                ends.Add(top.x);
                ends.Add(top.y);
                ends.Add(low.x);
                ends.Add(low.y);
            }
            for (int l = 0; l < lifts.Count; l++)
            {
                Put(ref hf, ref at, lifts.Get(l).Base, 1f);
                Put(ref hf, ref at, lifts.Get(l).Top, 1f);
            }
        }

        /// <summary>Renumbers the parts of <paramref name="own"/> (the main part first, then from the lowest to the highest) and writes a NameStride record per
        /// part. The main part has the base where most lifts start together (ties: the lowest), so a new trail never makes another part the main one. A part far above it is the upper mountain, the highest of
        /// several the summit; the rest go by the compass from the main part.</summary>
        public static void OrderAndName<TF>(ref TF at, ref TF own, int nt, int parts, ref TF tmp, ref TF names)
            where TF : struct, PanoramaPasses.IFloats
        {
            int n = at.Count / AtStride;
            // per part: middle x, height, z, weight, the most lift bases that stand together, the new number, their height
            const int stride = 7;
            tmp.Resize(parts * stride);
            for (int i = 0; i < parts * stride; i++)
                tmp.Set(i, i % stride == 6 ? float.MaxValue : 0f);
            float3 El(ref TF a, int e) => new float3(a.Get(e * AtStride), a.Get(e * AtStride + 1), a.Get(e * AtStride + 2));
            for (int e = 0; e < n; e++)
            {
                if (at.Get(e * AtStride + 3) < 0.5f)
                    continue;
                float3 p = El(ref at, e);
                int r = (int)own.Get(e) * stride;
                for (int f = 0; f < 3; f++)
                    tmp.Set(r + f, tmp.Get(r + f) + p[f]);
                tmp.Set(r + 3, tmp.Get(r + 3) + 1f);
                if (e >= nt && ((e - nt) & 1) == 0)
                {
                    int near = 0;
                    for (int l = nt; l < n; l += 2)
                        if (math.distance(El(ref at, l).xz, p.xz) <= BaseAreaRules.LinkM)
                            near++;
                    float h = p.y;
                    if (near > tmp.Get(r + 4) || near == tmp.Get(r + 4) && h < tmp.Get(r + 6))
                    {
                        tmp.Set(r + 4, near);
                        tmp.Set(r + 6, h);
                    }
                }
            }
            int main = 0;
            for (int p = 0; p < parts; p++)
            {
                int r = p * stride, m = main * stride;
                float w = math.max(tmp.Get(r + 3), 1f);
                for (int f = 0; f < 3; f++)
                    tmp.Set(r + f, tmp.Get(r + f) / w);
                if (tmp.Get(r + 4) > tmp.Get(m + 4) || tmp.Get(r + 4) == tmp.Get(m + 4) && tmp.Get(r + 6) < tmp.Get(m + 6))
                    main = p;
            }
            int upper = 0, top = main;
            for (int p = 0; p < parts; p++)
            {
                int before = 0;
                float h = tmp.Get(p * stride + 1);
                for (int q = 0; q < parts; q++)
                {
                    float o = tmp.Get(q * stride + 1);
                    if (q != p && (q == main || p != main && (o < h || o == h && q < p)))
                        before++;
                }
                tmp.Set(p * stride + 5, p == main ? 0f : before);
                if (h - tmp.Get(main * stride + 1) >= UpperM)
                {
                    upper++;
                    if (h > tmp.Get(top * stride + 1))
                        top = p;
                }
            }
            names.Resize(parts * NameStride);
            float3 Mid(ref TF t, int p) => new float3(t.Get(p * stride), t.Get(p * stride + 1), t.Get(p * stride + 2));
            float3 mid = Mid(ref tmp, main);
            for (int p = 0; p < parts; p++)
            {
                float3 c = Mid(ref tmp, p);
                PartName name = p == main ? PartName.Main : c.y - mid.y >= UpperM ? (upper > 1 && p == top ? PartName.Summit : PartName.Upper) : PartName.North + (BaseAreaRules.Compass(c.xz - mid.xz) - BaseName.North);
                int r = (int)tmp.Get(p * stride + 5) * NameStride;
                names.Set(r, (int)name);
                names.Set(r + 1, 0f);
                names.Set(r + 2, c.x);
                names.Set(r + 3, c.y);
                names.Set(r + 4, c.z);
            }
            for (int p = 0; p < parts; p++)
            {
                int same = 0;
                for (int q = 0; q < p; q++)
                    if (names.Get(q * NameStride) == names.Get(p * NameStride))
                        same++;
                names.Set(p * NameStride + 1, same > 0 ? same + 1 : 0f);
            }
            for (int e = 0; e < n; e++)
                own.Set(e, tmp.Get((int)own.Get(e) * stride + 5));
        }
    }
}
