// PrintWork.cs - draws a trail map's lines and names as a printed map does (PrintRules): the lift lines, the trail lines, the outlines of
// trails that are areas, the names along them, the base areas' markers and the peaks' heights. It runs on the painting (PanoramaState.Print 1
// leaves the lines out) before the poster's commands. One struct over the caller's buffers, no allocation, no engine call: a Burst job and the
// host run the same code.
// How labels find a place, as web maps do it: every label has a rank (lifts, the main base, trails by length, the other bases, peaks) and is
// placed once, in that order, at the cheapest free place its line offers (PrintRules.Cost*). A trail whose name finds none shows its number,
// then may ask the one label in its way to move. No round trades one label for a better sum, so a small change to the resort stays local.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public struct PrintWork<TB, TI, TF, TP>
        where TB : struct, PanoramaPasses.IItems<byte>
        where TI : struct, PanoramaPasses.IItems<int>
        where TF : struct, PanoramaPasses.IFloats
        where TP : struct, PanoramaPasses.IItems<uint>
    {
        // ---- in -----------------------------------------------------------------------------------------------------------------------
        public TB Font;
        public int FontBase0, FontBase1, FontBase2, FontBase3, FontBase5;
        /// <summary>Code points, and (first, count) per string slot.</summary>
        public TI Text, Str;
        /// <summary>The painting's overlay (PanoramaPasses.Overlay with Print 1: map units with fractions, points outside the picture kept).</summary>
        public TF Lines;
        /// <summary>Per trail: mark shape, r, g, b, PanoramaPasses.Ink*, 1 = an area.</summary>
        public TF Marks;
        public const int MarkStride = 7;
        /// <summary>Points with a label, the higher rank first: PointMain (the main base), PointBase or PointPeak, x, y (px), the string slots of the name and the height (an empty one is left out).</summary>
        public TF Points;
        public const int PointStride = 5, PointBase = 0, PointPeak = 1, PointMain = 2;
        /// <summary>Boxes no name may cover: x, y, w, h (px).</summary>
        public TF Reserved;
        /// <summary>What a label covers of the picture's background (PanoramaPasses.Ground*): GroundCols x GroundRows cells, 0 = nothing worth seeing,
        /// 1 = a shore or a village. Empty: nothing known.</summary>
        public TF Ground;
        /// <summary>The first slot of the trail names, the lift names and the trail numbers (by overlay index). A number's slot is empty for a
        /// trail without one.</summary>
        public int TrailSlot, LiftSlot, NumSlot;
        public int W, H;
        public PrintStyle L;
        /// <summary>0: lines only.</summary>
        public int Names;

        // ---- scratch ------------------------------------------------------------------------------------------------------------------
        public TF Poly, Recs, Raw, Mask, Segs, Pts, Cov, Hal, Boxes, Best, Order, House, Dots, Tmp;

        // ---- out ----------------------------------------------------------------------------------------------------------------------
        public TP Canvas;
        /// <summary>The placed names' boxes (cx, cy, half w, half h, cos, sin, owner), BoxStride floats each: the poster's other type keeps off them.
        /// The owner is the name's place in OutNames, or -1 - k for point k.</summary>
        public TF OutBoxes;
        public const int BoxStride = 7;
        /// <summary>Per name: PrintRules.Kind*, overlay index, PrintRules.Set*, price, where along its line (0 .. 1).</summary>
        public TF OutNames;
        public const int NameStride = 5;

        private PosterFaces m_F;
        private const int DotStride = 4;     // x, y, and the way the lift runs on where its line only stops (0, 0 = a station)
        private const int PolyStride = 3;    // x, y, 1 = visible
        private const int RecStride = 11;    // kind, index, first point, points, length, step, 1 = hidden for the most part, 2 = all of it, the line's box (x, y, x, y)
        private const int PlaceStride = 10;  // set, rec, s0 or x, s1 or y, reverse or align, lines, the point a name off its area points to (x, y, 1 = it does), price
        private const int ObstStep = 3;

        // ---- small things ---------------------------------------------------------------------------------------------------------------

        private int First(int slot) => slot >= 0 && slot * 2 + 1 < Str.Count ? Str.Get(slot * 2) : 0;

        private int Count(int slot) => slot >= 0 && slot * 2 + 1 < Str.Count ? Str.Get(slot * 2 + 1) : 0;

        private int RecCount => Recs.Count / RecStride;

        private float Rec(int r, int f) => Recs.Get(r * RecStride + f);

        private float2 PolyPt(int i) => new float2(Poly.Get(i * PolyStride), Poly.Get(i * PolyStride + 1));

        private bool PolyVis(int i) => Poly.Get(i * PolyStride + 2) > 0.5f;

        private float Wide(int first, int count, float px) =>
            count <= 0 ? 0f : PosterText.Measure(ref Font, m_F, PosterText.WeightBold, ref Text, first, count, px, 0f, out _) * PrintRules.Squeeze;

        private float MarkOf(int t, int f) => t * MarkStride + f < Marks.Count ? Marks.Get(t * MarkStride + f) : 0f;

        private float SizeOf(int kind) => kind == PrintRules.KindLift ? L.LiftPx : L.TrailPx;

        private int SlotOf(int kind, int index) => (kind == PrintRules.KindLift ? LiftSlot : TrailSlot) + index;

        private float2 PointAt(int r, float s)
        {
            int first = (int)Rec(r, 2), n = (int)Rec(r, 3);
            float u = math.clamp(s / math.max(Rec(r, 5), 1e-4f), 0f, n - 1);
            int i = math.min((int)u, math.max(0, n - 2));
            return math.lerp(PolyPt(first + i), PolyPt(first + math.min(i + 1, n - 1)), u - i);
        }

        /// <summary>The path a name follows: the line smoothed over the type's own size, run on straight past the line's ends.</summary>
        private float2 PathAt(int r, float s, float px)
        {
            float2 sum = float2.zero;
            const int M = 4;
            float reach = PrintRules.PathSmoothEm * px, len = Rec(r, 4);
            for (int k = -M; k <= M; k++)
            {
                float q = s + reach * k / M;
                float2 p = q < 0f ? 2f * PointAt(r, 0f) - PointAt(r, -q) : q > len ? 2f * PointAt(r, len) - PointAt(r, 2f * len - q) : PointAt(r, q);
                sum += p;
            }
            return sum / (2 * M + 1);
        }

        private float2 DirAt(int r, float s, float px) => math.normalizesafe(PathAt(r, s + 0.5f * px, px) - PathAt(r, s - 0.5f * px, px), new float2(1f, 0f));

        private bool Visible(int r, float s0, float s1)
        {
            int first = (int)Rec(r, 2), n = (int)Rec(r, 3);
            float step = math.max(Rec(r, 5), 1e-4f);
            for (int i = math.max(0, (int)math.floor(s0 / step)); i <= math.min(n - 1, (int)math.ceil(s1 / step)); i++)
                if (!PolyVis(first + i))
                    return false;
            return true;
        }

        // ---- the lines -------------------------------------------------------------------------------------------------------------------

        private void ReadLines()
        {
            Poly.Clear();
            Recs.Clear();
            House.Clear();
            Dots.Clear();
            float sx = W / (float)TrailMapRules.MapUnits, sy = H / (float)TrailMapRules.MapUnits;
            float step = math.max(1.5f, 0.07f * L.TrailPx);
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                int kind = (int)Lines.Get(at), index = (int)Lines.Get(at + 1), n = (int)Lines.Get(at + 2);
                if (kind == PanoramaPasses.LineBox && n == 4)
                {
                    House.Add(Lines.Get(at + 3) * sx);
                    House.Add(Lines.Get(at + 4) * sy);
                    House.Add(Lines.Get(at + 9) * sx);
                    House.Add(Lines.Get(at + 10) * sy);
                }
                if (kind != PanoramaPasses.LineTrail && kind != PanoramaPasses.LineLift || n < 2)
                    continue;
                bool lift = kind == PanoramaPasses.LineLift, area = !lift && MarkOf(index, 5) > 0.5f;
                Raw.Clear();
                for (int i = 0; i < n; i++)
                {
                    Raw.Add(Lines.Get(at + 3 + 3 * i) * sx);
                    Raw.Add(Lines.Get(at + 4 + 3 * i) * sy);
                    Raw.Add(((int)Lines.Get(at + 5 + 3 * i) & PanoramaPasses.FlagVisible) != 0 ? 0f : -1f);
                    Raw.Add(1f);
                }
                if (lift)
                {
                    bool link = (((int)Lines.Get(at + 5) | (int)Lines.Get(at + 2 + 3 * n)) & PanoramaPasses.FlagCut) != 0;
                    Straighten((link ? PrintRules.LinkStraightEm : PrintRules.LiftStraightEm) * L.LiftPx);
                    n = Raw.Count / 4;
                    for (int e = 0; e < 2; e++)
                    {
                        int i = e * (n - 1), j = e == 0 ? 1 : n - 2;
                        float2 a = new float2(Raw.Get(4 * i), Raw.Get(4 * i + 1)), d = math.normalizesafe(a - new float2(Raw.Get(4 * j), Raw.Get(4 * j + 1)));
                        bool cut = ((int)Lines.Get(at + 5 + 3 * i) & PanoramaPasses.FlagCut) != 0;
                        Dots.Add(a.x);
                        Dots.Add(a.y);
                        Dots.Add(cut ? d.x : 0f);
                        Dots.Add(cut ? d.y : 0f);
                    }
                }
                Tmp.Clear();
                int m = PanoramaPasses.InkLine(ref Raw, 0, n, ref Tmp, step, lift ? 0.01f : 0.16f * L.TrailPx);
                int first = Poly.Count / PolyStride, hidden = 0;
                float len = 0f;
                for (int i = 0; i < m; i++)
                {
                    if (i > 0)
                        len += math.distance(new float2(Tmp.Get(4 * i), Tmp.Get(4 * i + 1)), new float2(Tmp.Get(4 * i - 4), Tmp.Get(4 * i - 3)));
                    Poly.Add(Tmp.Get(4 * i));
                    Poly.Add(Tmp.Get(4 * i + 1));
                    Poly.Add(Tmp.Get(4 * i + 2) >= 0f ? 1f : 0f);
                    hidden += Tmp.Get(4 * i + 2) < 0f ? 1 : 0;
                }
                Recs.Add(lift ? PrintRules.KindLift : area ? PrintRules.KindArea : PrintRules.KindTrail);
                Recs.Add(index);
                Recs.Add(first);
                Recs.Add(m);
                Recs.Add(len);
                Recs.Add(m > 1 ? len / (m - 1) : 1f);
                Recs.Add(hidden == m ? 2f : 2 * hidden > m ? 1f : 0f);
                float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
                for (int i = 0; i < m; i++)
                {
                    lo = math.min(lo, PolyPt(first + i));
                    hi = math.max(hi, PolyPt(first + i));
                }
                Recs.Add(lo.x);
                Recs.Add(lo.y);
                Recs.Add(hi.x);
                Recs.Add(hi.y);
            }
        }

        /// <summary>Drops the points of Raw that bend the line by less than tol (the farthest point first, as Douglas and Peucker); a dropped
        /// point leaves its stretch hidden when it was.</summary>
        private void Straighten(float tol)
        {
            int n = Raw.Count / 4;
            Tmp.Clear();
            for (int i = 0; i < n; i++)
                Tmp.Add(i == 0 || i == n - 1 ? 1f : 0f);
            for (bool more = true; more;)
            {
                more = false;
                int a = 0;
                for (int b = 1; b < n; b++)
                {
                    if (Tmp.Get(b) < 0.5f)
                        continue;
                    float2 p = new float2(Raw.Get(4 * a), Raw.Get(4 * a + 1)), q = new float2(Raw.Get(4 * b), Raw.Get(4 * b + 1));
                    float worst = tol;
                    int at = -1;
                    for (int i = a + 1; i < b; i++)
                    {
                        float d = TrailMapRules.DistanceToSegment(new float2(Raw.Get(4 * i), Raw.Get(4 * i + 1)), p, q);
                        if (d > worst)
                        {
                            worst = d;
                            at = i;
                        }
                    }
                    if (at >= 0)
                    {
                        Tmp.Set(at, 1f);
                        more = true;
                    }
                    a = b;
                }
            }
            // the dropped points move onto the straight line, so each keeps what it says about being hidden
            int from = 0;
            for (int b = 1; b < n; b++)
            {
                if (Tmp.Get(b) < 0.5f)
                    continue;
                float2 p = new float2(Raw.Get(4 * from), Raw.Get(4 * from + 1)), q = new float2(Raw.Get(4 * b), Raw.Get(4 * b + 1));
                float len2 = math.max(math.lengthsq(q - p), 1e-4f), last = 0f;
                for (int i = from + 1; i < b; i++)
                {
                    float u = math.clamp(math.dot(new float2(Raw.Get(4 * i), Raw.Get(4 * i + 1)) - p, q - p) / len2, last, 1f);
                    last = u;
                    Raw.Set(4 * i, math.lerp(p.x, q.x, u));
                    Raw.Set(4 * i + 1, math.lerp(p.y, q.y, u));
                }
                from = b;
            }
        }

        // ---- prices ----------------------------------------------------------------------------------------------------------------------

        private void PushBox(ref TF to, float2 c, float hx, float hy, float2 dir, int owner)
        {
            to.Add(c.x);
            to.Add(c.y);
            to.Add(hx);
            to.Add(hy);
            to.Add(dir.x);
            to.Add(dir.y);
            to.Add(owner);
        }

        private bool Hits(float2 c, float hx, float hy, float2 u, int k)
        {
            float2 d = new float2(Boxes.Get(k), Boxes.Get(k + 1)) - c, e = new float2(Boxes.Get(k + 2), Boxes.Get(k + 3)), v = new float2(Boxes.Get(k + 4), Boxes.Get(k + 5));
            float2 un = new float2(-u.y, u.x), vn = new float2(-v.y, v.x);
            float uv = math.abs(math.dot(u, v)), uw = math.abs(math.dot(u, vn));
            return math.abs(math.dot(d, u)) < hx + e.x * uv + e.y * uw && math.abs(math.dot(d, un)) < hy + e.x * uw + e.y * uv
                && math.abs(math.dot(d, v)) < e.x + hx * uv + hy * uw && math.abs(math.dot(d, vn)) < e.y + hx * uw + hy * uv;
        }

        private const float Never = 1e6f;

        /// <summary>The price of a box: Never over another name, a reserved box or the picture's edge; else what it covers. Own: the record whose
        /// line the name belongs to (-1 none); ownPrice: what its line costs under the box.</summary>
        private float BoxCost(float2 c, float hx, float hy, float2 u, int own, float ownPrice, float limit)
        {
            float ex = math.abs(u.x) * hx + math.abs(u.y) * hy, ey = math.abs(u.y) * hx + math.abs(u.x) * hy, pad = 0.35f * L.TrailPx, pushed = 0f;
            if (c.x - ex < pad || c.y - ey < pad || c.x + ex > W - pad || c.y + ey > H - pad)
                return Never;
            for (int k = 0; k + BoxStride <= Boxes.Count; k += BoxStride)
                if ((int)Boxes.Get(k + 6) != m_Skip && Hits(c, hx, hy, u, k))
                {
                    int who = (int)Boxes.Get(k + 6);
                    if (m_Push <= 0f || who < 0)
                        return Never;
                    pushed += m_Push;
                }
            for (int k = 0; k + 3 < Reserved.Count; k += 4)
            {
                float2 lo = new float2(Reserved.Get(k), Reserved.Get(k + 1)), hi = lo + new float2(Reserved.Get(k + 2), Reserved.Get(k + 3));
                if (c.x + ex > lo.x && c.x - ex < hi.x && c.y + ey > lo.y && c.y - ey < hi.y)
                    return Never;
            }
            float cost = pushed + GroundCost(c, hx, hy, u);
            for (int k = 0; k + 3 < House.Count; k += 4)
            {
                float2 lo = math.max(new float2(House.Get(k), House.Get(k + 1)), c - new float2(ex, ey)), hi = math.min(new float2(House.Get(k + 2), House.Get(k + 3)), c + new float2(ex, ey));
                if (hi.x > lo.x && hi.y > lo.y)
                    cost += PrintRules.CostHouse * math.saturate(3f * (hi.x - lo.x) * (hi.y - lo.y) / math.max(1f, 4f * hx * hy));
            }
            float2 n = new float2(-u.y, u.x);
            for (int k = 0; k + 3 < Dots.Count; k += DotStride)
            {
                float2 d = new float2(Dots.Get(k), Dots.Get(k + 1)) - c;
                if (math.abs(math.dot(d, u)) < hx + L.DotR && math.abs(math.dot(d, n)) < hy + L.DotR)
                    cost += PrintRules.CostDot;
            }
            bool liftName = own >= 0 && (int)Rec(own, 0) == PrintRules.KindLift;
            float near = 0.45f * L.TrailPx, reach = hx + hy + near + 2f;
            for (int r = 0; r < RecCount && cost < limit; r++)
            {
                int first = (int)Rec(r, 2), m = (int)Rec(r, 3), kind = (int)Rec(r, 0);
                if (r == own && ownPrice <= 0f || c.x + ex + near < Rec(r, 7) || c.x - ex - near > Rec(r, 9) || c.y + ey + near < Rec(r, 8) || c.y - ey - near > Rec(r, 10))
                    continue;
                bool hit = false, close = false, dashed = kind == PrintRules.KindLift;
                for (int i = 0; i + 1 < m && !hit; i += ObstStep)
                {
                    int j = math.min(i + ObstStep, m - 1);
                    if (!dashed && !(PolyVis(first + i) && PolyVis(first + j)))
                        continue;
                    float2 a = PolyPt(first + i) - c;
                    if (math.abs(a.x) > reach + 8f && math.abs(a.y) > reach + 8f)
                        continue;
                    float2 b = PolyPt(first + j) - c;
                    a = new float2(math.dot(a, u), math.dot(a, n));
                    b = new float2(math.dot(b, u), math.dot(b, n));
                    if (PosterRules.SegmentInBox(a, b, hx, hy))
                        hit = true;
                    else if (!close && PosterRules.SegmentInBox(a, b, hx, hy + near))
                        close = true;
                }
                if (hit)
                    cost += r == own ? ownPrice : kind == PrintRules.KindArea ? PrintRules.CostAreaCross : m_Number ? PrintRules.CostNumberCross : liftName && kind == PrintRules.KindTrail ? PrintRules.CostLiftOverTrail : PrintRules.CostCross;
                else if (close && r != own && kind != PrintRules.KindArea)
                    cost += liftName ? 0f : PrintRules.CostNear;
            }
            return cost;
        }

        /// <summary>What of the background a box covers: the mean of a few samples.</summary>
        private float GroundCost(float2 c, float hx, float hy, float2 u)
        {
            if (Ground.Count < PanoramaPasses.GroundCols * PanoramaPasses.GroundRows)
                return 0f;
            float2 n = new float2(-u.y, u.x), scale = new float2(PanoramaPasses.GroundCols, PanoramaPasses.GroundRows) / new float2(W, H);
            float sum = 0f;
            for (int i = -2; i <= 2; i++)
                for (int j = -1; j <= 1; j++)
                {
                    int2 q = math.clamp((int2)((c + u * (hx * 0.5f * i) + n * (hy * j)) * scale), 0, new int2(PanoramaPasses.GroundCols, PanoramaPasses.GroundRows) - 1);
                    sum += Ground.Get(q.y * PanoramaPasses.GroundCols + q.x);
                }
            return PrintRules.CostGround * sum / 15f;
        }

        // ---- the places of one name -----------------------------------------------------------------------------------------------------

        private float m_Price;
        private int m_Skip;     // the owner whose boxes do not count
        private float m_Push;   // over 0: a place under other names costs this much a box instead of being taken
        private bool m_Number;
        private float4 m_A, m_B;   // the best place so far (set, s0 or x, s1 or y, reverse or align), (lines, leader x, y, 1)

        private void Offer(float price, int set, float a, float b, float c, float lines, float3 leader = default)
        {
            if (!(price < m_Price))
                return;
            m_Price = price;
            m_A = new float4(set, a, b, c);
            m_B = new float4(lines, leader);
        }

        /// <summary>How far a level box is from record r's drawn line, and the line's nearest point. Never when nothing of it comes within limit.</summary>
        private float Off(int r, float2 c, float2 half, float limit, out float2 at)
        {
            at = c;
            float2 lo = new float2(Rec(r, 7), Rec(r, 8)), hi = new float2(Rec(r, 9), Rec(r, 10));
            if (math.length(math.max(0f, math.max(lo - (c + half), c - half - hi))) >= limit)
                return Never;
            int first = (int)Rec(r, 2), n = (int)Rec(r, 3);
            float best = limit;
            bool lift = (int)Rec(r, 0) == PrintRules.KindLift;
            for (int i = 0; i + 1 < n; i++)
            {
                if (!lift && !(PolyVis(first + i) && PolyVis(first + i + 1)))
                    continue;
                float2 a = PolyPt(first + i), u = PolyPt(first + i + 1) - a, p = a;
                float uu = math.max(math.dot(u, u), 1e-6f);
                for (int k = 0; k < 4; k++)   // back and forth between the box and the segment: they meet at their nearest points
                    p = a + u * math.saturate(math.dot((k == 0 ? c : math.clamp(p, c - half, c + half)) - a, u) / uu);
                float d = math.length(math.max(0f, math.abs(p - c) - half));
                if (d >= best)
                    continue;
                best = d;
                at = p;
            }
            return best < limit ? best : Never;
        }

        /// <summary>A lift's name nearer to another lift reads as that one's.</summary>
        private bool NearerLift(int r, float2 c, float2 half)
        {
            float own = Off(r, c, half, Never, out _);
            for (int k = 0; k < RecCount; k++)
                if (k != r && (int)Rec(k, 0) == PrintRules.KindLift && Off(k, c, half, 1.25f * own, out _) < Never)
                    return true;
            return false;
        }

        /// <summary>The price of an area's name that stands outside the area: none while no other trail is as near and no lift is nearer. Else a line leads from the name
        /// to the area, or there is no such place.</summary>
        private float OutsideArea(int r, float2 c, float2 half, out float3 leader)
        {
            leader = default;
            float own = Off(r, c, half, Never, out float2 at);
            bool other = false;
            for (int k = 0; k < RecCount && !other; k++)
                if (k != r)
                    other = Off(k, c, half, own + ((int)Rec(k, 0) == PrintRules.KindLift ? 0f : 0.3f * L.TrailPx), out _) < Never || (int)Rec(k, 0) == PrintRules.KindArea && InArea(k, c);
            if (!other && own < 0.6f * L.TrailPx)
                return 0f;
            if (own < 0.8f * L.TrailPx || own >= Never)
                return Never;
            leader = new float3(at, 1f);
            Leader(c, half, at, out float2 mid, out float2 u, out float reach);
            m_Number = true;
            float cost = PrintRules.CostLeader + BoxCost(mid, reach, L.TrailW, u, r, 0f, m_Price);
            m_Number = false;
            return cost;
        }

        /// <summary>The line from a name's box to the point it names, as a box.</summary>
        private static void Leader(float2 c, float2 half, float2 at, out float2 middle, out float2 dir, out float reach)
        {
            float2 from = math.clamp(at, c - half, c + half);
            middle = 0.5f * (from + at);
            dir = math.normalizesafe(at - from, new float2(1f, 0f));
            reach = 0.5f * math.distance(from, at);
        }

        /// <summary>The boxes of a name set along record r from s0 to s1.</summary>
        private int AlongBoxes(float s0, float s1, float px) => math.clamp((int)math.ceil((s1 - s0) / (2.6f * px)), 1, 24);

        private void Along(int r, float px, float textW, float markW, float gap)
        {
            float need = textW + markW + gap, len = Rec(r, 4), pad = 0.35f * px;
            bool lift = (int)Rec(r, 0) == PrintRules.KindLift;
            float tail = lift ? 1.6f * px + L.DotR : 0.7f * px;   // the line shows on both sides of its name
            if (len < need + 2f * tail)
                return;
            int tries = math.clamp((int)math.ceil((len - need - 2f * tail) / (0.33f * px)), 1, 90);
            for (int q = 0; q <= tries; q++)
            {
                float s0 = tail + (len - need - 2f * tail) * q / tries, s1 = s0 + need, mid = 0.5f * (s0 + s1);
                if (!lift && !Visible(r, s0, s1))
                    continue;
                // a lift's name stands in the lower half of its line, where the eye starts a lift
                float cost = PrintRules.CostOff * math.abs((lift ? s0 + 0.5f * need : mid) / len - (lift ? 0.42f : 0.5f)) * 2f;
                if (lift && !Visible(r, s0, s1))
                    cost += 1.5f;
                // how the path turns under the name
                float2 prev = DirAt(r, s0, px);
                float sum = 0f, lo = 0f, hi = 0f, worst = 0f;
                int steps = math.max(2, (int)math.ceil(need / px));
                for (int i = 1; i <= steps; i++)
                {
                    float2 d = DirAt(r, s0 + need * i / steps, px);
                    float turn = math.degrees(math.atan2(prev.x * d.y - prev.y * d.x, math.dot(prev, d)));
                    sum += turn;
                    lo = math.min(lo, sum);
                    hi = math.max(hi, sum);
                    worst = math.max(worst, math.abs(turn) * px * steps / need);
                    prev = d;
                }
                if (worst > PrintRules.TurnPerEmDeg || hi - lo > PrintRules.TurnMaxDeg)
                    continue;
                cost += PrintRules.CostTurn * (hi - lo) / PrintRules.TurnMaxDeg;
                float2 chord = PathAt(r, s1, px) - PathAt(r, s0, px);
                float steep = math.degrees(math.atan2(math.abs(chord.y), math.abs(chord.x)));
                cost += PrintRules.CostSteep * math.saturate((steep - 50f) / 40f);
                bool reverse = math.abs(chord.x) > 0.05f * math.abs(chord.y) ? chord.x < 0f : chord.y < 0f;
                int boxes = AlongBoxes(s0, s1, px);
                for (int b = 0; b < boxes && cost < m_Price; b++)
                {
                    float at = s0 + need * (b + 0.5f) / boxes;
                    cost += BoxCost(PathAt(r, at, px), 0.5f * need / boxes + (boxes == 1 ? pad : 0f), 0.52f * px + 0.5f * L.HaloPx, DirAt(r, at, px), r, 0f, m_Price);
                }
                Offer(cost, PrintRules.SetAlong, s0, s1, reverse ? 1f : 0f, 1f);
            }
        }

        /// <summary>Where a name breaks into two lines (the space nearest its middle), 0 = nowhere.</summary>
        private int BreakOf(int first, int count)
        {
            int best = 0;
            for (int i = 1; i + 1 < count; i++)
                if (Text.Get(first + i) == ' ' && math.abs(2 * i - count) < math.abs(2 * best - count))
                    best = i;
            return best;
        }

        private float2 BlockSize(int slot, float px, int lines)
        {
            int f = First(slot), n = Count(slot), cut = lines == 2 ? BreakOf(f, n) : 0;
            float w = cut > 0 ? math.max(Wide(f, cut, px), Wide(f + cut + 1, n - cut - 1, px)) : Wide(f, n, px);
            return new float2(w, (cut > 0 ? 1.95f : 1f) * px);
        }

        /// <summary>A name beside its mark (a trail) or beside its line (a lift too short for its name).</summary>
        private void Beside(int r, int slot, float px, float markW)
        {
            float len = Rec(r, 4), gap = L.GapPx, up = PrintRules.Halo.x > 0f ? 0.5f * L.HaloPx : 0f;
            bool lift = (int)Rec(r, 0) == PrintRules.KindLift;
            int two = BreakOf(First(slot), Count(slot)) > 0 ? 2 : 1;
            for (int q = 0; q <= 24; q++)
            {
                float s = len * (0.04f + 0.92f * q / 24f);
                if (!Visible(r, s, s) && !lift)
                    continue;
                float2 c = PointAt(r, s);
                float at = PrintRules.CostOff * math.abs(q / 24f - 0.5f);
                if (!lift)
                {
                    m_Number = true;   // the mark stands on its own line: another line close by does not hide it, as with a number
                    at += BoxCost(c, 0.5f * markW + up, 0.5f * L.MarkPx + up, new float2(1f, 0f), r, 0f, m_Price);
                    m_Number = false;
                }
                if (at >= m_Price)
                    continue;
                for (int lines = 1; lines <= two; lines++)
                {
                    float2 size = BlockSize(slot, px, lines);
                    float side = (lift ? L.LiftW : 0.5f * markW) + gap;
                    for (int p = 0; p < 8; p++)
                    {
                        float dx = p == 0 || p == 2 || p == 4 ? 1f : p == 1 || p == 3 || p == 5 ? -1f : 0f;
                        float dy = p < 2 ? 0f : p < 4 ? -0.62f : p < 6 ? 0.62f : p == 6 ? -1f : 1f;
                        float2 m = c + new float2(dx * (side + 0.5f * size.x), dx != 0f ? dy * size.y : dy * (0.5f * L.MarkPx + gap * 0.6f + 0.5f * size.y));
                        float cost = at + (lift ? PrintRules.CostLiftBeside : PrintRules.CostBeside) + (lines == 2 ? PrintRules.CostTwoLines : 0f) + (p >= 2 ? 0.25f : 0f);
                        if (lift && cost < m_Price && OtherStation(r, m, 0.5f * size, 1.1f * px))
                            cost += PrintRules.CostDot;
                        if (lift && cost < m_Price && (OnStation(m, 0.5f * size, 0.5f * gap) || NearerLift(r, m, 0.5f * size)))
                            cost += RecCount > PrintRules.CrowdNames ? 0f : PrintRules.CostMisread;
                        cost += BoxCost(m, 0.5f * size.x + up, 0.5f * size.y + up, new float2(1f, 0f), r, PrintRules.CostOwnCross, m_Price - cost);
                        Offer(cost, PrintRules.SetBeside, s, p, 0f, lines);
                    }
                }
            }
        }

        /// <summary>A name's first or last letter on a station's dot, the lift's own too.</summary>
        private bool OnStation(float2 c, float2 half, float gap)
        {
            for (int k = 0; k + DotStride <= Dots.Count; k += DotStride)
                if (math.all(math.abs(new float2(Dots.Get(k), Dots.Get(k + 1)) - c) < half + L.DotR + gap))
                    return true;
            return false;
        }

        /// <summary>A lift's name right at another lift's station reads as that one's.</summary>
        private bool OtherStation(int r, float2 c, float2 half, float near)
        {
            float2 a = PointAt(r, 0f), b = PointAt(r, Rec(r, 4));
            for (int k = 0; k + DotStride <= Dots.Count; k += DotStride)
            {
                float2 d = new float2(Dots.Get(k), Dots.Get(k + 1));
                if (math.min(math.distance(d, a), math.distance(d, b)) > L.DotR && math.distance(d, math.clamp(d, c - half, c + half)) < near)
                    return true;
            }
            return false;
        }

        private bool InArea(int r, float2 p)
        {
            int first = (int)Rec(r, 2), n = (int)Rec(r, 3);
            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float2 a = PolyPt(first + i), b = PolyPt(first + j);
                if (a.y > p.y != b.y > p.y && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        private void AreaBox(int r, out float2 lo, out float2 hi)
        {
            lo = new float2(float.MaxValue);
            hi = new float2(float.MinValue);
            int first = (int)Rec(r, 2), n = (int)Rec(r, 3);
            for (int i = 0; i < n; i++)
            {
                lo = math.min(lo, PolyPt(first + i));
                hi = math.max(hi, PolyPt(first + i));
            }
        }

        /// <summary>The name of a trail that is an area: level, its mark over it, inside the outline, right beside it, or off it on a line.</summary>
        private void InsideArea(int r, int slot, float px)
        {
            AreaBox(r, out float2 lo, out float2 hi);
            float2 mid = 0.5f * (lo + hi);
            int two = BreakOf(First(slot), Count(slot)) > 0 ? 2 : 1;
            for (int lines = 1; lines <= two; lines++)
            {
                float2 size = BlockSize(slot, px, lines) + new float2(0f, L.MarkPx * 1.15f);
                float2 a = lo - 0.55f * size, b = hi + 0.55f * size;
                for (int iy = 0; iy <= 14; iy++)
                    for (int ix = 0; ix <= 14; ix++)
                    {
                        float2 c = math.lerp(a, b, new float2(ix, iy) / 14f);
                        bool inside = InArea(r, c);
                        float2 off = math.abs(c - mid) / math.max(b - mid, new float2(1f));
                        float cost = (inside ? 0f : PrintRules.CostBeside) + PrintRules.CostOff * math.length(off) + (lines == 2 ? 0.5f * PrintRules.CostTwoLines : 0f);
                        if (cost >= m_Price)
                            continue;
                        cost += BoxCost(c, 0.5f * size.x + 0.5f * L.HaloPx, 0.5f * size.y + 0.5f * L.HaloPx, new float2(1f, 0f), r, 0.4f, m_Price - cost);
                        float3 leader = default;
                        if (!inside && cost < m_Price)
                            cost += OutsideArea(r, c, 0.5f * size, out leader);
                        Offer(cost, PrintRules.SetBeside, c.x, c.y, 0f, lines, leader);
                    }
            }
        }

        private void Number(int r)
        {
            float len = Rec(r, 4), hx = L.DiscR + 0.5f * L.HaloPx;
            for (int q = 0; q <= 40; q++)
            {
                float s = len * (0.03f + 0.94f * q / 40f);
                if (!Visible(r, s, s))
                    continue;
                Offer(PrintRules.CostDisc + PrintRules.CostOff * math.abs(q / 40f - 0.5f) + BoxCost(PointAt(r, s), hx, hx, new float2(1f, 0f), r, 0f, m_Price), PrintRules.SetNumber, s, 0f, 0f, 1f);
            }
            if (m_Price < Never * 0.5f)
                return;
            // the line lies under other names: the number stands off it, on a leader
            for (int q = 0; q <= 24; q++)
            {
                float s = len * q / 24f;
                if (!Visible(r, s, s))
                    continue;
                for (int k = 0; k < 108; k++)
                {
                    float reach = (2.2f + 1.1f * (k / 12)) * L.DiscR;
                    math.sincos(math.radians(30f * (k % 12)), out float sin, out float cos);
                    float2 off = reach * new float2(cos, sin);
                    Offer(PrintRules.CostDisc + PrintRules.CostLeader * (1f + 0.3f * (k / 12)) + BoxCost(PointAt(r, s) + off, hx, hx, new float2(1f, 0f), r, 0f, m_Price), PrintRules.SetNumber, s, off.x, off.y, 1f);
                }
            }
        }

        /// <summary>The best free place of record r's label into m_Price, m_A and m_B: its name, else its number. False: none.</summary>
        private bool Find(int r, bool number)
        {
            int kind = (int)Rec(r, 0), index = (int)Rec(r, 1), slot = SlotOf(kind, index);
            float px = SizeOf(kind);
            m_Price = Never;
            m_A = m_B = default;
            m_Number = false;
            int first = First(slot), count = Count(slot);
            float markW = kind == PrintRules.KindLift ? 0f : PosterRules.MarkWidth((int)MarkOf(index, 0), L.MarkPx), gap = markW > 0f ? L.GapPx : 0f;
            if (count > 0)
            {
                if (kind == PrintRules.KindArea)
                    InsideArea(r, slot, px);
                else
                {
                    Along(r, px, Wide(first, count, px), markW, gap);
                    if (m_Price > (kind == PrintRules.KindLift ? PrintRules.CostLiftBeside : PrintRules.CostBeside))
                        Beside(r, slot, px, markW);
                }
            }
            if (number && kind != PrintRules.KindLift && m_Price > PrintRules.NameLimit)
            {
                m_Price = Never;
                m_Number = true;
                Number(r);
                m_Number = false;
            }
            return m_Price < Never * 0.5f;
        }

        /// <summary>Writes the place found last as the label of slot i of the order; its boxes join Boxes.</summary>
        private void Put(int i, int r, bool found)
        {
            int o = m_Places + i * PlaceStride;
            Best.Set(o, found ? m_A.x : PrintRules.SetLost);
            Best.Set(o + 1, r);
            Best.Set(o + 2, m_A.y);
            Best.Set(o + 3, m_A.z);
            Best.Set(o + 4, m_A.w);
            Best.Set(o + 5, m_B.x);
            Best.Set(o + 6, m_B.y);
            Best.Set(o + 7, m_B.z);
            Best.Set(o + 8, m_B.w);
            Best.Set(o + PlaceStride - 1, found ? m_Price : PrintRules.CostLost);
            if (found)
                AddBoxes(ref Boxes, o, ref Best);
        }

        private void Remove(int owner)
        {
            int to = 0;
            for (int k = 0; k + BoxStride <= Boxes.Count; k += BoxStride)
            {
                if ((int)Boxes.Get(k + 6) == owner)
                    continue;
                for (int f = 0; f < BoxStride && to != k; f++)
                    Boxes.Set(to + f, Boxes.Get(k + f));
                to += BoxStride;
            }
            Boxes.Resize(to);
        }

        private float2 BesideCenter(int r, float s, int p, float2 size, float markW)
        {
            bool lift = (int)Rec(r, 0) == PrintRules.KindLift;
            float side = (lift ? L.LiftW : 0.5f * markW) + L.GapPx;
            float dx = p == 0 || p == 2 || p == 4 ? 1f : p == 1 || p == 3 || p == 5 ? -1f : 0f;
            float dy = p < 2 ? 0f : p < 4 ? -0.62f : p < 6 ? 0.62f : p == 6 ? -1f : 1f;
            return PointAt(r, s) + new float2(dx * (side + 0.5f * size.x), dx != 0f ? dy * size.y : dy * (0.5f * L.MarkPx + L.GapPx * 0.6f + 0.5f * size.y));
        }

        private void AddBoxes(ref TF to, int o, ref TF places)
        {
            int set = (int)places.Get(o), r = (int)places.Get(o + 1), kind = (int)Rec(r, 0), index = (int)Rec(r, 1), lines = (int)places.Get(o + 5);
            float px = SizeOf(kind), pad = 0.12f * px;
            float2 flat = new float2(1f, 0f);
            float markW = kind == PrintRules.KindLift ? 0f : PosterRules.MarkWidth((int)MarkOf(index, 0), L.MarkPx);
            if (set == PrintRules.SetAlong)
            {
                float s0 = places.Get(o + 2), s1 = places.Get(o + 3);
                int boxes = AlongBoxes(s0, s1, px);
                for (int b = 0; b < boxes; b++)
                {
                    float at = s0 + (s1 - s0) * (b + 0.5f) / boxes;
                    PushBox(ref to, PathAt(r, at, px), 0.5f * (s1 - s0) / boxes + 2f * pad, 0.5f * px + pad, DirAt(r, at, px), r);
                }
            }
            else if (set == PrintRules.SetNumber)
                PushBox(ref to, PointAt(r, places.Get(o + 2)) + new float2(places.Get(o + 3), places.Get(o + 4)), L.DiscR + pad, L.DiscR + pad, flat, r);
            else if (kind == PrintRules.KindArea)
            {
                float2 size = BlockSize(SlotOf(kind, index), px, lines) + new float2(0f, L.MarkPx * 1.15f);
                float2 c = new float2(places.Get(o + 2), places.Get(o + 3));
                PushBox(ref to, c, 0.5f * size.x + pad, 0.5f * size.y + pad, flat, r);
                if (places.Get(o + 8) > 0.5f)
                {
                    Leader(c, 0.5f * size, new float2(places.Get(o + 6), places.Get(o + 7)), out float2 mid, out float2 u, out float reach);
                    PushBox(ref to, mid, reach, L.TrailW, u, r);
                }
            }
            else
            {
                float2 size = BlockSize(SlotOf(kind, index), px, lines);
                if (markW > 0f)
                    PushBox(ref to, PointAt(r, places.Get(o + 2)), 0.5f * markW + pad, 0.5f * L.MarkPx + pad, flat, r);
                PushBox(ref to, BesideCenter(r, places.Get(o + 2), (int)places.Get(o + 3), size, markW), 0.5f * size.x + pad, 0.5f * size.y + pad, flat, r);
            }
        }

        // ---- the points: base areas and peaks -------------------------------------------------------------------------------------------

        private float2 PointSize(int o)
        {
            int kind = (int)Points.Get(o), name = (int)Points.Get(o + 3), height = (int)Points.Get(o + 4);
            if (kind == PointPeak)
            {
                float w = Wide(First(name), Count(name), L.SpotPx);
                float w2 = Wide(First(height), Count(height), L.SpotPx);
                return new float2(w + w2 + (w > 0f && w2 > 0f ? 0.3f * L.SpotPx : 0f) + 0.95f * L.SpotPx, L.SpotPx);
            }
            float px = L.BasePx;
            return new float2(math.max(Wide(First(name), Count(name), px), Wide(First(height), Count(height), 0.86f * px)) + 0.9f * px, (Count(height) > 0 ? 2.15f : 1.35f) * px);
        }

        /// <summary>A height that stands nearer to another station than to its own reads as the other one's.</summary>
        private float Astray(float2 at, float2 c, float2 half)
        {
            float own = math.distance(at, math.clamp(at, c - half, c + half));
            for (int k = 0; k + DotStride <= Dots.Count; k += DotStride)
            {
                float2 d = new float2(Dots.Get(k), Dots.Get(k + 1));
                if (math.distance(d, at) > 1.5f * L.DotR && math.distance(d, math.clamp(d, c - half, c + half)) < 1.5f * own)
                    return PrintRules.CostDot;
            }
            return 0f;
        }

        /// <summary>Places the points of one kind (Best holds their centers); their boxes join Boxes. A base right beside one of higher rank gets no
        /// marker.</summary>
        private void PlacePoints(int kind)
        {
            for (int o = 0, b = 0; o + PointStride <= Points.Count; o += PointStride, b += 3)
            {
                if ((int)Points.Get(o) != kind)
                    continue;
                float2 at = new float2(Points.Get(o + 1), Points.Get(o + 2)), size = PointSize(o), best = at;
                bool peak = kind == PointPeak, hidden = false;
                for (int p = 0; p < o && !peak; p += PointStride)
                    hidden |= Best.Get(p / PointStride * 3) > 0.5f && (int)Points.Get(p) != PointPeak && math.distance(at, new float2(Points.Get(p + 1), Points.Get(p + 2))) < PrintRules.BaseApartEm * L.BasePx;
                if (hidden)
                {
                    Best.Set(b, -1f);
                    continue;
                }
                float price = Never;
                for (int ring = 0; ring < 12; ring++)
                    for (int k = 0; k < 24; k++)
                    {
                        float a = math.radians(15f * k);
                        float2 dir = new float2(math.sin(a), peak ? -math.cos(a) : math.cos(a));   // a peak's label starts above, a base's below
                        float out_ = (peak ? L.DotR + 0.4f * L.SpotPx : 1.1f * L.BasePx) + ring * 0.9f * L.TrailPx;
                        float2 c = at + dir * out_ + new float2(math.clamp(dir.x * 1.6f, -1f, 1f) * 0.5f * size.x, dir.y * 0.5f * size.y);
                        float cost = 0.5f * ring + (k > 12 ? 24 - k : k) * (peak ? 0.22f : 0.06f) + (peak ? Astray(at, c, 0.5f * size) : 0f);
                        if (!peak && Tip(at, c, size, out float2 tc, out float2 tu, out float th))
                        {
                            m_Number = true;
                            cost += 0.6f * BoxCost(tc, th, 0.12f * L.BasePx, tu, -1, 0f, Never);
                            m_Number = false;
                            if (cost >= price)
                                continue;
                        }
                        cost += BoxCost(c, 0.5f * size.x + 0.5f * L.HaloPx, 0.5f * size.y + 0.5f * L.HaloPx, new float2(1f, 0f), -1, 0f, price - cost);
                        if (cost < price)
                        {
                            price = cost;
                            best = c;
                        }
                    }
                Best.Set(b, price < Never * 0.5f ? 1f : 0f);
                Best.Set(b + 1, best.x);
                Best.Set(b + 2, best.y);
                if (price >= Never * 0.5f)
                    continue;
                int owner = -1 - o / PointStride;
                PushBox(ref Boxes, best, 0.5f * size.x + 0.2f * L.SpotPx, 0.5f * size.y + 0.15f * L.SpotPx, new float2(1f, 0f), owner);
                if (!peak && Tip(at, best, size, out float2 t, out float2 u, out float half))
                    PushBox(ref Boxes, t, half, 0.12f * L.BasePx, u, owner);
            }
        }

        /// <summary>The part of a base marker's tip no name may cross, false when the marker stands right at its base.</summary>
        private bool Tip(float2 at, float2 c, float2 size, out float2 middle, out float2 dir, out float half)
        {
            float2 tip = at - math.clamp(at, c - 0.5f * size, c + 0.5f * size);
            float reach = math.length(tip);
            middle = at - 0.6f * tip;
            dir = tip / math.max(reach, 1e-3f);
            half = 0.35f * reach;
            return reach > L.BasePx;
        }

        // ---- the arrangement ------------------------------------------------------------------------------------------------------------

        /// <summary>The order of the labels: record, key. Lifts first, then trails and areas; the longer first, in steps of a quarter, so two
        /// trails of about one length keep the order they were built in.</summary>
        private int Rank()
        {
            Order.Clear();
            int lifts = 0;
            for (int r = 0; r < RecCount; r++)
            {
                int kind = (int)Rec(r, 0), index = (int)Rec(r, 1);
                if (Count(SlotOf(kind, index)) == 0 && (kind == PrintRules.KindLift || Count(NumSlot + index) == 0))
                    continue;
                if (kind != PrintRules.KindLift && Rec(r, 6) > 1.5f)
                    continue;   // behind the mountain from end to end: nothing of it is drawn
                float len = math.max(Rec(r, 4) * (kind == PrintRules.KindArea ? 0.5f : 1f) / W, 1e-4f);
                Order.Add(r);
                Order.Add((kind == PrintRules.KindLift ? 0f : 1000f) - math.floor(math.log2(len) / PrintRules.RankStep));
                lifts += kind == PrintRules.KindLift ? 1 : 0;
            }
            for (int i = 1; i < Order.Count / 2; i++)
                for (int j = i; j > 0 && Order.Get(2 * j + 1) < Order.Get(2 * j - 1); j--)
                    for (int f = 0; f < 2; f++)
                    {
                        float t = Order.Get(2 * j + f);
                        Order.Set(2 * j + f, Order.Get(2 * j - 2 + f));
                        Order.Set(2 * j - 2 + f, t);
                    }
            return lifts;
        }

        private void Arrange()
        {
            int lifts = Rank(), n = Order.Count / 2;
            m_Skip = int.MinValue;
            m_Push = 0f;
            Best.Resize(m_Places + n * PlaceStride);
            for (int i = 0; i < Best.Count; i++)
                Best.Set(i, 0f);
            for (int i = 0; i < n; i++)
            {
                if (i == lifts)
                    PlacePoints(PointMain);
                int r = (int)Order.Get(2 * i);
                Put(i, r, Find(r, true));
            }
            if (n == lifts)
                PlacePoints(PointMain);
            PlacePoints(PointBase);
            PlacePoints(PointPeak);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < n; i++)
                    if ((int)Best.Get(m_Places + i * PlaceStride) >= PrintRules.SetNumber || Best.Get(m_Places + i * PlaceStride + PlaceStride - 1) > PrintRules.NameLimit)
                        MakeRoom(i, n);
        }

        /// <summary>A label without a good place takes one under a single other name when that one has another good place.</summary>
        private void MakeRoom(int i, int n)
        {
            int r = (int)Order.Get(2 * i), o = m_Places + i * PlaceStride;
            Remove(r);
            m_Push = PrintRules.CostPush;
            bool found = Find(r, false) && m_Price < PrintRules.NameLimit;
            m_Push = 0f;
            if (found)
            {
                // who stands there
                int before = Boxes.Count, other = -1;
                float4 a = m_A, b = m_B;
                float price = m_Price;
                float4 oldA = new float4(Best.Get(o), Best.Get(o + 2), Best.Get(o + 3), Best.Get(o + 4)), oldB = new float4(Best.Get(o + 5), Best.Get(o + 6), Best.Get(o + 7), Best.Get(o + 8));
                float oldPrice = Best.Get(o + PlaceStride - 1);
                Put(i, r, true);
                for (int k = 0; k < before && other > -2; k += BoxStride)
                    for (int m = before; m + BoxStride <= Boxes.Count; m += BoxStride)
                        if ((int)Boxes.Get(k + 6) != other && Hits(new float2(Boxes.Get(m), Boxes.Get(m + 1)), Boxes.Get(m + 2), Boxes.Get(m + 3), new float2(Boxes.Get(m + 4), Boxes.Get(m + 5)), k))
                            other = other == -1 && (int)Boxes.Get(k + 6) >= 0 ? (int)Boxes.Get(k + 6) : -2;
                if (other == -1)
                    return;
                for (int j = 0; j < n && other >= 0; j++)
                {
                    int q = m_Places + j * PlaceStride;
                    if ((int)Order.Get(2 * j) != other)
                        continue;
                    m_Skip = other;
                    bool moved = Find(other, (int)Best.Get(q) == PrintRules.SetNumber) && m_Price <= math.max(Best.Get(q + PlaceStride - 1) + 1f, (int)Best.Get(q) == PrintRules.SetNumber ? PrintRules.CostDisc + PrintRules.CostLeader + 3f : 0.6f * PrintRules.NameLimit);
                    m_Skip = int.MinValue;
                    if (!moved)
                        break;
                    Remove(other);
                    Put(j, other, true);
                    return;
                }
                Remove(r);
                m_A = oldA;
                m_B = oldB;
                m_Price = oldPrice;
            }
            else
            {
                m_A = new float4(Best.Get(o), Best.Get(o + 2), Best.Get(o + 3), Best.Get(o + 4));
                m_B = new float4(Best.Get(o + 5), Best.Get(o + 6), Best.Get(o + 7), Best.Get(o + 8));
                m_Price = Best.Get(o + PlaceStride - 1);
            }
            Put(i, r, (int)m_A.x != PrintRules.SetLost);
        }

        // ---- drawing ----------------------------------------------------------------------------------------------------------------------

        private void Blend(int4 box, float3 c)
        {
            for (int y = math.max(box.y, 0); y <= math.min(box.w, H - 1); y++)
                for (int x = math.max(box.x, 0); x <= math.min(box.z, W - 1); x++)
                {
                    int i = y * W + x;
                    float m = Mask.Get(i);
                    if (m <= 0f)
                        continue;
                    Canvas.Set(i, PosterText.Pack(math.lerp(PosterText.Unpack(Canvas.Get(i)), c, math.saturate(m))));
                    Mask.Set(i, 0f);
                }
        }

        /// <summary>Record r's line into Raw as an inked line (PanoramaRules.InkStride): the shown stretches, or (hidden) the others, with the
        /// opening of its name left out.</summary>
        private int InkOf(int r, bool hidden, float width, float g0, float g1)
        {
            int first = (int)Rec(r, 2), n = (int)Rec(r, 3);
            float step = Rec(r, 5);
            bool knock = (int)Rec(r, 0) == PrintRules.KindTrail;
            Raw.Clear();
            for (int i = 0; i < n; i++)
            {
                float2 p = PolyPt(first + i);
                float s = i * step;
                Raw.Add(p.x);
                Raw.Add(p.y);
                Raw.Add(PolyVis(first + i) != hidden && !(s > g0 && s < g1) && !(knock && UnderName(r, p)) ? 0f : -1f);
                Raw.Add(width);
            }
            return n;
        }

        /// <summary>Does another name stand here? A trail's line breaks under it, so the type stays readable.</summary>
        private bool UnderName(int r, float2 p)
        {
            for (int k = 0; k + BoxStride <= Boxes.Count; k += BoxStride)
            {
                if ((int)Boxes.Get(k + 6) == r)
                    continue;
                float2 d = p - new float2(Boxes.Get(k), Boxes.Get(k + 1)), u = new float2(Boxes.Get(k + 4), Boxes.Get(k + 5));
                if (math.abs(math.dot(d, u)) < Boxes.Get(k + 2) && math.abs(d.y * u.x - d.x * u.y) < 0.8f * Boxes.Get(k + 3))
                    return true;
            }
            return false;
        }

        private float2 GapOf(int r)
        {
            for (int o = m_Places; o + PlaceStride <= Best.Count; o += PlaceStride)
                if ((int)Best.Get(o + 1) == r && (int)Best.Get(o) == PrintRules.SetAlong)
                {
                    float pad = (int)Rec(r, 0) == PrintRules.KindLift ? 0.42f * L.LiftPx : 0.30f * L.TrailPx;
                    return new float2(Best.Get(o + 2) - pad, Best.Get(o + 3) + pad);
                }
            return new float2(1f, 0f);
        }

        private int m_Places;

        /// <summary>Fills in hidden stretches of a lift too short to read as dashes.</summary>
        private void BridgeLifts()
        {
            for (int r = 0; r < RecCount; r++)
            {
                bool lift = (int)Rec(r, 0) == PrintRules.KindLift;
                int first = (int)Rec(r, 2), n = (int)Rec(r, 3), from = -1;
                float solid = (lift ? PrintRules.HiddenSolidEm : 0.5f) * L.TrailPx;
                for (int i = 0; i < n; i++)
                {
                    if (PolyVis(first + i))
                    {
                        if (from >= 0 && (from > 0 || lift) && (i - from) * Rec(r, 5) < solid)
                            for (int j = from; j < i; j++)
                                Poly.Set((first + j) * PolyStride + 2, 1f);
                        from = -1;
                    }
                    else if (from < 0)
                        from = i;
                }
            }
        }

        private void DrawAreas()
        {
            for (int r = 0; r < RecCount; r++)
            {
                if ((int)Rec(r, 0) != PrintRules.KindArea)
                    continue;
                int first = (int)Rec(r, 2), n = (int)Rec(r, 3);
                float3 ink = PrintRules.Ink((int)MarkOf((int)Rec(r, 1), 4));
                AreaBox(r, out float2 lo, out float2 hi);
                lo = math.floor(math.max(lo, float2.zero)) - 2f;
                hi = math.ceil(math.min(hi, new float2(W, H))) + 2f;
                int w = (int)(hi.x - lo.x), h = (int)(hi.y - lo.y);
                if (w < 4 || h < 4)
                    continue;
                Segs.Clear();
                for (int i = 0; i < n; i++)
                {
                    float2 a = PolyPt(first + i) - lo, b = PolyPt(first + (i + 1) % n) - lo;
                    Segs.Add(a.x);
                    Segs.Add(a.y);
                    Segs.Add(b.x);
                    Segs.Add(b.y);
                }
                PosterText.Fill(ref Segs, ref Cov, w, h);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int cx = (int)lo.x + x, cy = (int)lo.y + y;
                        float k = Cov.Get(y * w + x) * PrintRules.AreaFillAlpha;
                        if (k > 0f && cx >= 0 && cy >= 0 && cx < W && cy < H)
                            Canvas.Set(cy * W + cx, PosterText.Pack(math.lerp(PosterText.Unpack(Canvas.Get(cy * W + cx)), ink, k)));
                    }
                bool dry = MarkOf((int)Rec(r, 1), 6) > 0.5f;
                float lw = (dry ? PrintRules.DryW : 1f) * PrintRules.AreaLineShare * L.TrailW;
                int m = InkOf(r, false, lw, 1f, 0f);
                int4 box = PanoramaRules.InkBoxEmpty;
                PanoramaRules.InkCover(ref Mask, W, H, ref Raw, 0, m, dry ? PrintRules.DryEdge : 0.75f, dry ? PrintRules.DryEdge : 0.75f, 2f * L.CasingW, 0f, 0f, ref box);
                Blend(box, PrintRules.Halo);
                box = PanoramaRules.InkBoxEmpty;
                PanoramaRules.InkCover(ref Mask, W, H, ref Raw, 0, m, PrintRules.AreaLineAlpha, PrintRules.AreaLineAlpha, 0f, PrintRules.AreaDash * L.TrailW, PrintRules.AreaPeriod * L.TrailW, ref box);
                Blend(box, dry ? math.lerp(ink, PrintRules.DryTo, PrintRules.DryPale) : ink);
            }
        }

        private void DrawTrails()
        {
            for (int pass = 0; pass <= 2 * PanoramaPasses.InkCount + 1; pass++)   // ink 0: every casing first, so none notches the trail it meets; then the dry trails, then the others
            {
                int ink = pass < 2 ? 0 : 1 + (pass - 2) % PanoramaPasses.InkCount;
                bool dry = pass < 2 ? pass == 0 : pass < 2 + PanoramaPasses.InkCount;
                int4 box = PanoramaRules.InkBoxEmpty;
                for (int r = 0; r < RecCount; r++)
                {
                    if ((int)Rec(r, 0) != PrintRules.KindTrail || ink > 0 && (int)MarkOf((int)Rec(r, 1), 4) != ink || MarkOf((int)Rec(r, 1), 6) > 0.5f != dry)
                        continue;
                    float2 g = GapOf(r);
                    int m = InkOf(r, false, (dry ? PrintRules.DryW : 1f) * L.TrailW, g.x, g.y);
                    float a = ink > 0 ? 1f : dry ? PrintRules.DryEdge : 0.8f;
                    PanoramaRules.InkCover(ref Mask, W, H, ref Raw, 0, m, a, a, ink == 0 ? 2f * L.CasingW : 0f, 0f, 0f, ref box);
                }
                Blend(box, ink == 0 ? PrintRules.Halo : dry ? math.lerp(PrintRules.Ink(ink), PrintRules.DryTo, PrintRules.DryPale) : PrintRules.Ink(ink));
            }
        }

        private void DrawLifts()
        {
            for (int pass = 0; pass < 2; pass++)
            {
                int4 box = PanoramaRules.InkBoxEmpty;
                for (int r = 0; r < RecCount; r++)
                {
                    if ((int)Rec(r, 0) != PrintRules.KindLift)
                        continue;
                    float2 g = GapOf(r);
                    for (int hidden = 0; hidden < 2; hidden++)
                    {
                        int m = InkOf(r, hidden == 1, (hidden == 1 ? 0.75f : 1f) * L.LiftW, g.x, g.y);
                        float add = pass == 0 ? 2f * L.CasingW : 0f, on = hidden == 1 ? PrintRules.HiddenDash * L.LiftW : 0f, period = hidden == 1 ? PrintRules.HiddenPeriod * L.LiftW : 0f;
                        PanoramaRules.InkCover(ref Mask, W, H, ref Raw, 0, m, pass == 0 ? L.LiftEdge : 1f, pass == 0 ? L.LiftEdge : 1f, add, pass == 0 ? 0f : on, pass == 0 ? 0f : period, ref box);
                    }
                }
                Blend(box, pass == 0 ? PrintRules.Halo : L.LiftInk);
            }
            for (int k = 0; k + 3 < Dots.Count; k += DotStride)
            {
                float2 c = new float2(Dots.Get(k), Dots.Get(k + 1)), d = new float2(Dots.Get(k + 2), Dots.Get(k + 3)), n = new float2(-d.y, d.x);
                if (math.lengthsq(d) > 0.1f)
                {
                    for (int pass = 0; pass < 2; pass++)
                    {
                        float r = 1.5f * L.DotR + (pass == 0 ? 1.8f * L.CasingW : 0f);
                        Segs.Clear();
                        PosterText.AddPoly(ref Segs, c + 1.1f * r * d, c - 0.7f * r * d + 0.85f * r * n, c - 0.7f * r * d, c - 0.7f * r * d - 0.85f * r * n);
                        Paint(pass == 0 ? PrintRules.Halo : L.LiftInk, 0f, 0f);
                    }
                    continue;
                }
                Disc(c, L.DotR + L.CasingW, PrintRules.Halo);
                Disc(c, L.DotR, L.LiftInk);
            }
        }

        private void Disc(float2 c, float r, float3 col)
        {
            for (int y = math.max(0, (int)math.floor(c.y - r - 1f)); y <= math.min(H - 1, (int)math.ceil(c.y + r + 1f)); y++)
                for (int x = math.max(0, (int)math.floor(c.x - r - 1f)); x <= math.min(W - 1, (int)math.ceil(c.x + r + 1f)); x++)
                {
                    float k = math.saturate(r + 0.5f - math.distance(c, new float2(x + 0.5f, y + 0.5f)));
                    if (k > 0f)
                        Canvas.Set(y * W + x, PosterText.Pack(math.lerp(PosterText.Unpack(Canvas.Get(y * W + x)), col, k)));
                }
        }

        /// <summary>Paints what Segs outlines (canvas px) in one ink, on a halo when haloPx is over 0.</summary>
        private void Paint(float3 ink, float haloPx, float haloAlpha)
        {
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            for (int k = 0; k + 1 < Segs.Count; k += 2)
            {
                float2 p = new float2(Segs.Get(k), Segs.Get(k + 1));
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            if (!(hi.x > lo.x))
                return;
            float pad = math.ceil(haloPx) + 2f;
            lo = math.floor(lo) - pad;
            hi = math.ceil(hi) + pad;
            int w = (int)(hi.x - lo.x), h = (int)(hi.y - lo.y);
            if (w > 8192 || h > 8192 || lo.x > W || lo.y > H || hi.x < 0f || hi.y < 0f)
                return;
            for (int k = 0; k + 1 < Segs.Count; k += 2)
            {
                Segs.Set(k, Segs.Get(k) - lo.x);
                Segs.Set(k + 1, Segs.Get(k + 1) - lo.y);
            }
            PosterText.Fill(ref Segs, ref Cov, w, h);
            if (haloPx > 0f)
                PosterText.Halo(ref Cov, ref Hal, w, h, haloPx);
            PosterText.Blit(ref Canvas, W, H, ref Cov, ref Hal, w, h, lo + 0.5f * new float2(w, h), 0f, ink, PrintRules.Halo, haloPx > 0f ? haloAlpha : 0f);
        }

        private static PosterText.Xform Turned(float scale, float2 at, float2 u) =>
            new PosterText.Xform { A = new float2(u.x * scale * PrintRules.Squeeze, u.y * scale), B = new float2(u.y * scale * PrintRules.Squeeze, -u.x * scale), T = at };

        /// <summary>Appends a level line of type to Segs, centered on c.</summary>
        private void Level(int first, int count, float px, float2 c)
        {
            float pen = c.x - 0.5f * Wide(first, count, px), y = c.y + 0.5f * PosterText.CapPx(m_F, PosterText.WeightBold, px);
            int prev = -1, prevBase = -1;
            for (int i = 0; i < count; i++)
            {
                int g = PosterText.Step(ref Font, m_F, PosterText.WeightBold, ref Text, first + i, px, 0f, ref prev, ref prevBase, out FontFace face, out float kern, out float adv, out float scale);
                if (g == PosterText.NoGlyph)
                    continue;
                pen += kern * PrintRules.Squeeze;
                PosterText.Outline(ref Font, face, g, Turned(scale, new float2(pen, y), new float2(1f, 0f)), ref Segs, ref Pts);
                pen += adv * PrintRules.Squeeze;
            }
        }

        private void Block(int slot, float px, int lines, float2 c)
        {
            int f = First(slot), n = Count(slot), cut = lines == 2 ? BreakOf(f, n) : 0;
            if (cut == 0)
            {
                Level(f, n, px, c);
                return;
            }
            Level(f, cut, px, c - new float2(0f, 0.475f * px));
            Level(f + cut + 1, n - cut - 1, px, c + new float2(0f, 0.475f * px));
        }

        private void MarkSegs(int shape, float2 c, float s)
        {
            switch (shape)
            {
                case PosterRules.MarkCircle:
                    PosterText.AddDisc(ref Segs, c, s * 0.5f);
                    break;
                case PosterRules.MarkSquare:
                    PosterText.AddRect(ref Segs, c.x - 0.45f * s, c.y - 0.45f * s, c.x + 0.45f * s, c.y + 0.45f * s);
                    break;
                case PosterRules.MarkDiamond:
                    PosterText.AddDiamond(ref Segs, c, 0.52f * s, 0.6f * s);
                    break;
                case PosterRules.MarkDouble:
                    PosterText.AddDiamond(ref Segs, c - new float2(0.46f * s, 0f), 0.44f * s, 0.54f * s);
                    PosterText.AddDiamond(ref Segs, c + new float2(0.46f * s, 0f), 0.44f * s, 0.54f * s);
                    break;
            }
        }

        private void DrawAlong(int o)
        {
            int r = (int)Best.Get(o + 1), kind = (int)Rec(r, 0), index = (int)Rec(r, 1), slot = SlotOf(kind, index);
            float px = SizeOf(kind), s0 = Best.Get(o + 2), s1 = Best.Get(o + 3);
            bool reverse = Best.Get(o + 4) > 0.5f;
            float markW = kind == PrintRules.KindLift ? 0f : PosterRules.MarkWidth((int)MarkOf(index, 0), L.MarkPx), gap = markW > 0f ? L.GapPx : 0f;
            float cap = PosterText.CapPx(m_F, PosterText.WeightBold, px), pen = markW + gap;
            int first = First(slot), count = Count(slot), prev = -1, prevBase = -1;
            Segs.Clear();
            for (int i = 0; i < count; i++)
            {
                int g = PosterText.Step(ref Font, m_F, PosterText.WeightBold, ref Text, first + i, px, 0f, ref prev, ref prevBase, out FontFace face, out float kern, out float adv, out float scale);
                if (g == PosterText.NoGlyph)
                    continue;
                kern *= PrintRules.Squeeze;
                adv *= PrintRules.Squeeze;
                float s = pen + kern + 0.5f * adv, at = reverse ? s1 - s : s0 + s;
                float2 u = DirAt(r, at, px) * (reverse ? -1f : 1f), n = new float2(-u.y, u.x);
                PosterText.Outline(ref Font, face, g, Turned(scale, PathAt(r, at, px) - 0.5f * adv * u + 0.5f * cap * n, u), ref Segs, ref Pts);
                pen += kern + adv;
            }
            float3 ink = kind == PrintRules.KindLift ? PrintRules.LiftInk : PrintRules.Ink((int)MarkOf(index, 4));
            Paint(ink, L.HaloPx, 0.95f);
            if (markW > 0f)
            {
                Segs.Clear();
                MarkSegs((int)MarkOf(index, 0), PathAt(r, reverse ? s1 - 0.5f * markW : s0 + 0.5f * markW, px), L.MarkPx);
                Paint(ink, 0.5f * L.HaloPx, 0.95f);
            }
        }

        /// <summary>The lines from the names and discs that stand off their trails: under every label, so that none crosses another one.</summary>
        private void DrawLeaders()
        {
            for (int o = m_Places; o + PlaceStride <= Best.Count; o += PlaceStride)
            {
                int r = (int)Best.Get(o + 1);
                float2 off = new float2(Best.Get(o + 3), Best.Get(o + 4)), c, to;
                bool named = (int)Best.Get(o) == PrintRules.SetBeside && Best.Get(o + 8) > 0.5f;
                if (named)
                {
                    c = new float2(Best.Get(o + 6), Best.Get(o + 7));
                    to = new float2(Best.Get(o + 2), Best.Get(o + 3));
                    float2 half = 0.5f * (BlockSize(SlotOf((int)Rec(r, 0), (int)Rec(r, 1)), SizeOf((int)Rec(r, 0)), (int)Best.Get(o + 5)) + new float2(0f, L.MarkPx * 1.15f));
                    to = math.clamp(c, to - half, to + half);
                }
                else if ((int)Best.Get(o) == PrintRules.SetNumber && math.lengthsq(off) > 1f)
                {
                    c = PointAt(r, Best.Get(o + 2));
                    to = c + off;
                }
                else
                    continue;
                for (int pass = 0; pass < 2; pass++)
                {
                    Segs.Clear();
                    PosterText.AddStroke(ref Segs, c, to, 0.6f * L.TrailW + (pass == 0 ? 2f * L.CasingW : 0f));
                    if (named)
                        PosterText.AddDisc(ref Segs, c, L.TrailW + (pass == 0 ? L.CasingW : 0f));
                    Paint(pass == 0 ? PrintRules.Halo : PrintRules.Ink((int)MarkOf((int)Rec(r, 1), 4)), 0f, 0f);
                }
            }
        }

        private void DrawPlace(int o)
        {
            int set = (int)Best.Get(o), r = (int)Best.Get(o + 1), kind = (int)Rec(r, 0), index = (int)Rec(r, 1), lines = (int)Best.Get(o + 5), slot = SlotOf(kind, index);
            if (set == PrintRules.SetLost)
                return;
            if (set == PrintRules.SetAlong)
            {
                DrawAlong(o);
                return;
            }
            float px = SizeOf(kind);
            float3 ink = kind == PrintRules.KindLift ? PrintRules.LiftInk : PrintRules.Ink((int)MarkOf(index, 4));
            if (set == PrintRules.SetNumber)
            {
                float2 c = PointAt(r, Best.Get(o + 2)) + new float2(Best.Get(o + 3), Best.Get(o + 4));
                int f = First(NumSlot + index), n = Count(NumSlot + index);
                Segs.Clear();
                if (n == 0)
                {
                    MarkSegs((int)MarkOf(index, 0), c, L.MarkPx);
                    Paint(ink, 0.6f * L.HaloPx, 0.95f);
                    return;
                }
                Disc(c, L.DiscR + 1.4f * L.CasingW, PrintRules.Halo);
                Disc(c, L.DiscR, ink);
                Level(f, n, (n > 2 ? 0.7f : 0.88f) * px, c);
                Paint(PrintRules.Halo, 0f, 0f);
                return;
            }
            float2 size = BlockSize(slot, px, lines);
            int shape = kind == PrintRules.KindLift ? PosterRules.MarkNone : (int)MarkOf(index, 0);
            float2 mark, text;
            if (kind == PrintRules.KindArea)
            {
                float2 c = new float2(Best.Get(o + 2), Best.Get(o + 3));
                mark = c - new float2(0f, 0.5f * size.y + 0.075f * L.MarkPx);
                text = c + new float2(0f, 0.575f * L.MarkPx);
            }
            else
            {
                mark = PointAt(r, Best.Get(o + 2));
                text = BesideCenter(r, Best.Get(o + 2), (int)Best.Get(o + 3), size, PosterRules.MarkWidth(shape, L.MarkPx));
            }
            Segs.Clear();
            Block(slot, px, lines, text);
            Paint(ink, L.HaloPx, 0.95f);
            if (shape != PosterRules.MarkNone)
            {
                Segs.Clear();
                MarkSegs(shape, mark, L.MarkPx);
                Paint(ink, 0.6f * L.HaloPx, 0.95f);
            }
        }

        /// <summary>The base markers and peaks; tips: the markers' tips only, which lie under the lifts and their stations.</summary>
        private void DrawPoints(bool tips)
        {
            for (int o = 0, b = 0; o + PointStride <= Points.Count; o += PointStride, b += 3)
            {
                if (Best.Get(b) < 0.5f)
                    continue;
                float2 at = new float2(Points.Get(o + 1), Points.Get(o + 2)), c = new float2(Best.Get(b + 1), Best.Get(b + 2)), size = PointSize(o);
                int name = (int)Points.Get(o + 3), height = (int)Points.Get(o + 4);
                if ((int)Points.Get(o) == PointPeak)
                {
                    if (tips)
                        continue;
                    float px = L.SpotPx, x = c.x - 0.5f * size.x, wn = Wide(First(name), Count(name), px), wh = Wide(First(height), Count(height), px);
                    Segs.Clear();
                    float2 t = new float2(x + 0.36f * px, c.y);
                    PosterText.AddPoly(ref Segs, t + new float2(0f, -0.38f * px), t + new float2(0.36f * px, 0.34f * px), t + new float2(-0.36f * px, 0.34f * px), t + new float2(-0.18f * px, 0f));
                    x += 0.95f * px;
                    if (wn > 0f)
                        Level(First(name), Count(name), px, new float2(x + 0.5f * wn, c.y));
                    Level(First(height), Count(height), px, new float2(x + (wn > 0f ? wn + 0.3f * px : 0f) + 0.5f * wh, c.y));
                    Paint(PrintRules.Black, L.HaloPx, 0.95f);
                    continue;
                }
                float r = 0.32f * L.BasePx;
                float2 half = 0.5f * size, near = math.clamp(at, c - half + 1.4f * r, c + half - 1.4f * r), d = math.normalizesafe(at - near), n = new float2(-d.y, d.x) * 0.42f * L.BasePx;
                for (int pass = 0; pass < 2; pass++)
                {
                    float g = pass == 0 ? 1.6f * L.CasingW : 0f;
                    Segs.Clear();
                    if (tips && math.distance(at, near) > r)
                        PosterText.AddPoly(ref Segs, near + n + math.normalizesafe(n) * g, at + d * g + math.normalizesafe(n) * 0.5f * g, at + d * g - math.normalizesafe(n) * 0.5f * g, near - n - math.normalizesafe(n) * g);
                    Paint(pass == 0 ? PrintRules.Halo : PrintRules.BaseFill, 0f, 0f);
                    if (tips)
                        continue;
                    Segs.Clear();
                    RoundBox(c - half - g, c + half + g, r + g);
                    Paint(pass == 0 ? PrintRules.Halo : PrintRules.BaseFill, 0f, 0f);
                }
                if (tips)
                    continue;
                Segs.Clear();
                bool two = Count(height) > 0;
                Level(First(name), Count(name), L.BasePx, c - new float2(0f, two ? 0.45f * L.BasePx : 0f));
                if (two)
                    Level(First(height), Count(height), 0.86f * L.BasePx, c + new float2(0f, 0.52f * L.BasePx));
                Paint(PrintRules.Halo, 0f, 0f);
            }
        }

        private void RoundBox(float2 a, float2 b, float r)
        {
            float2 first = default, prev = default;
            for (int q = 0; q < 4; q++)
            {
                float2 o = new float2(q == 0 || q == 3 ? b.x - r : a.x + r, q < 2 ? b.y - r : a.y + r);
                for (int k = 0; k <= 6; k++)
                {
                    float t = math.radians(90f * q + 15f * k);
                    float2 p = o + r * new float2(math.cos(t), math.sin(t));
                    if (q == 0 && k == 0)
                        first = p;
                    else
                        Join(prev, p);
                    prev = p;
                }
            }
            Join(prev, first);
        }

        private void Join(float2 a, float2 b)
        {
            Segs.Add(a.x);
            Segs.Add(a.y);
            Segs.Add(b.x);
            Segs.Add(b.y);
        }

        /// <summary>A text whose letters no face has is left out: its trail keeps the number. A symbol or two that is missing leaves the rest.</summary>
        private void DropUnreadable()
        {
            for (int slot = 0; slot * 2 + 1 < Str.Count; slot++)
            {
                int n = Count(slot);
                if (n == 0)
                    continue;
                PosterText.Measure(ref Font, m_F, PosterText.WeightBold, ref Text, First(slot), n, 10f, 0f, out int missing);
                if (missing * 4 > n)
                    Str.Set(slot * 2 + 1, 0);
            }
        }

        public void Run()
        {
            m_F = new PosterFaces
            {
                Regular = PosterText.Open(ref Font, FontBase0), Bold = PosterText.Open(ref Font, FontBase1), RegularFallback = PosterText.Open(ref Font, FontBase2),
                BoldFallback = PosterText.Open(ref Font, FontBase3), Hand = PosterText.Open(ref Font, -1),
                Script = PosterText.Open(ref Font, FontBase5),
            };
            DropUnreadable();
            OutBoxes.Clear();
            OutNames.Clear();
            Boxes.Clear();
            Best.Clear();
            ReadLines();
            BridgeLifts();
            bool names = Names != 0 && m_F.Bold.Ok != 0;
            if (names)
            {
                m_Places = Points.Count / PointStride * 3;
                Arrange();
                for (int o = m_Places; o + PlaceStride <= Best.Count; o += PlaceStride)
                {
                    int r = (int)Best.Get(o + 1);
                    OutNames.Add(Rec(r, 0));
                    OutNames.Add(Rec(r, 1));
                    OutNames.Add(Best.Get(o));
                    OutNames.Add(Best.Get(o + PlaceStride - 1));
                    OutNames.Add((int)Rec(r, 0) == PrintRules.KindArea ? 0.5f : ((int)Best.Get(o) == PrintRules.SetAlong ? 0.5f * (Best.Get(o + 2) + Best.Get(o + 3)) : Best.Get(o + 2)) / math.max(Rec(r, 4), 1f));
                }
                for (int k = 0, was = -1, name = -1; k + BoxStride <= Boxes.Count; k += BoxStride)
                {
                    int owner = (int)Boxes.Get(k + 6);
                    for (int o = m_Places, i = 0; owner >= 0 && owner != was && o + PlaceStride <= Best.Count; o += PlaceStride, i++)
                        if ((int)Best.Get(o + 1) == owner)
                            name = i;
                    was = owner;
                    for (int f = 0; f < BoxStride - 1; f++)
                        OutBoxes.Add(Boxes.Get(k + f));
                    OutBoxes.Add(owner >= 0 ? name : owner);
                }
            }
            else
                m_Places = 0;
            Mask.Resize(W * H);
            for (int i = 0; i < W * H; i++)
                Mask.Set(i, 0f);
            DrawAreas();
            DrawTrails();
            if (names)
                DrawPoints(true);
            DrawLifts();
            if (!names)
                return;
            DrawLeaders();
            DrawPoints(false);
            for (int o = m_Places; o + PlaceStride <= Best.Count; o += PlaceStride)
                DrawPlace(o);
        }
    }
}
