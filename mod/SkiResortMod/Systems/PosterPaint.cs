// PosterPaint.cs - the trail map picture's lettering pass ("Save as picture"): on a finished
// painting (the canvas, RGBA rows top first), the names are placed and painted, then the drawing commands of PosterRules (the band, the
// title plate, the compass) run. The text comes from the game's own font files (PosterText). One struct over buffer interfaces, so the
// Burst job (PanoramaSystem.Export) and the host (tests/PanoramaBatch Poster.cs) run the same code; no allocation, no managed object, no
// static array (Burst).
// Placement of the names when PrintWork did not draw them (Printed 0), in picture px with measured text: lift names first (flat beside a
// visible stretch, the upper side first), then trail names by their longest visible open stretch (straight along it, never steeper than
// MaxAngle, else flat beside a visible point), then the summit and base elevations. Every name keeps off the names placed before it, the
// picture's edge, the lift ends (the station marks) and the reserved boxes (compass, title plate); each box is a chain of discs along its
// axis for that test. A spot whose exact box (turned) crosses no visible lift line is tried first: a trail name on one line, then a long
// name wrapped on two lines (flat), then the name set along its own line glyph by glyph, then a callout (a flat box nearby, a leader to
// the line, off the village's buildings when another box is free), then the lift-crossing spots. A name no spot takes is dropped (counted).
// Roads, placed last: a named road's name set along its road (option C: the game's bold capitals with the sketch treatment; the hand
// face when the mod ships one), a highway's name in a boxed tag on the road; both off the trail and lift lines and off every other name.
// An elevation point next to a lift end (the summit is often the top station) carries its mark inside its label, not on the station.
// The place badges (PosterPictos.cs) come after the trail names and before the roads: rows of our own pictograms by the resort's buildings,
// stops and lots, off every name, line and painted roof, a short leader when a row sits away from its anchor. Elevations keep off the roofs
// too (PT-23), except in their very last pass.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public struct PosterWork<TB, TI, TF, TP>
        where TB : struct, PanoramaPasses.IItems<byte> where TI : struct, PanoramaPasses.IItems<int>
        where TF : struct, PanoramaPasses.IFloats where TP : struct, PanoramaPasses.IItems<uint>
    {
        /// <summary>The four font files in one buffer and where each starts (PosterRules.FontFiles order).</summary>
        public TB Font;
        public int FontBase0, FontBase1, FontBase2, FontBase3;
        /// <summary>where the bundled hand face starts in Font (-1: the mod ships none, option C).</summary>
        public int FontBase4;
        /// <summary>The Chinese, Japanese or Korean face (PosterRules.ScriptFont), -1: none is needed.</summary>
        public int FontBase5;
        /// <summary>All strings as code points; Str holds (first, count) per slot.</summary>
        public TI Text, Str;
        /// <summary>PosterRules commands (Stride floats each), drawn after the names.</summary>
        public TF Cmd;
        /// <summary>Per trail (overlay index): mark shape, r, g, b.</summary>
        public TF Marks;
        /// <summary>Boxes no name may cover: x, y, w, h (px).</summary>
        public TF Reserved;
        /// <summary>1: the names of trails, lifts, bases and peaks are drawn already (PrintWork) and stand in Reserved; no leader crosses them.</summary>
        public int Printed;
        /// <summary>The pictograms the pictures on the sheet drew (Out[OutDrawnMask] of their writers): the key explains them.</summary>
        public int DrawnBefore;
        /// <summary>The painting's overlay (PanoramaPasses.Overlay: OvLines records, OvSpots 5 floats each; map units over the painting).</summary>
        public TF Lines, Spots;
        /// <summary>Scratch.</summary>
        public TF Segs, Pts, Cov, Hal, Discs, LiftSegs, Placed, Order, Wins;
        public TP Canvas;
        /// <summary>the places' overlay records (Pictos.OvStride, the panorama's OvPlaces; empty = no badge), the glyph table (Pictos.Table),
        /// the merged rows (Pictos.RowStride) and their scratch.</summary>
        public TF Places, Glyphs, Rows, RowScratch;
        /// <summary>Out: [0] names placed, [1] names dropped, [2] characters no face draws, [3] 1 when the fonts opened; [4] road names and
        /// tags placed, [5] road names and tags dropped, [6] 1 when the hand face drew them; [7] building rows placed, [8] rows dropped
        /// (no free spot; rows past a cap are not tried), [9] P badges placed, [10] 1 when the base row took a fallback spot (beside the
        /// base label or farther out, with a leader), [11] the glyphs the key drew (bit = Pictos id), [12] the glyphs the placed rows drew.</summary>
        public TI Out;
        public int W, H, PaintH;
        /// <summary>1: place and paint the names (0: the clean painting; the commands still run).</summary>
        public int Labels;
        /// <summary>The first string slot of the trail names (by overlay trail index), of the lift names, the summit and base texts.</summary>
        public int TrailSlot, LiftSlot, SummitSlot, BaseSlot;
        /// <summary>the first of PanoramaPasses.PeakSlots height texts of the secondary peaks, and the lowest point's height text.</summary>
        public int PeakSlot, LowSlot;
        /// <summary>the spot being placed keeps its own station clear of its label: discs whose center lies within m_ExR
        /// of (m_ExX, m_ExY) do not block (m_ExR 0 = none).</summary>
        private float m_ExX, m_ExY, m_ExR;
        /// <summary>the first string slot of the road names, by name (PanoramaRoads.LineName of a LineRoad record's index).</summary>
        public int RoadSlot;
        public PosterRules.Lettering L;

        private PosterFaces m_Faces;

        public const int KindTrail = 0, KindLift = 1, KindSpot = 2;
        /// <summary>a road name along its road, a highway tag, a trail name along its own line. A name on a path keeps in its record: split =
        /// the text's offset beside the line (px, along the walk's right-hand normal), anchorX = the line's record (Lines offset), anchorY = the
        /// text's start (px along the walk), markRight = the walk (PathCode).</summary>
        public const int KindRoad = 3, KindTag = 4, KindTrailPath = 5;
        /// <summary>a row of place badges: index = the row, textW = its glyph count, split = its glyph mask (bit = Pictos id), anchorX / anchorY
        /// = its leader's start (the row's anchor; -1 = no leader).</summary>
        public const int KindBadge = 6;
        /// <summary>the Out slots (see Out): [13] number plates placed on their lines, [14] of them the last-resort plates (over
        /// other ink, a paper ring), [15] the legend's rows, [16] numbered trails with a visible point that got neither a name nor a plate (0).</summary>
        public const int OutCount = 17, OutBaseFallback = 10, OutKeyMask = 11, OutDrawnMask = 12, OutDiscs = 13, OutForced = 14, OutLegend = 15, OutLost = 16;
        /// <summary>a trail's number plate ON its line (the name found no spot): index = the trail, split = 1 for a last-resort plate
        /// (set over other ink, a paper ring), textW = the number's width.</summary>
        public const int KindDisc = 8;
        /// <summary>the trails' numbers: string slot NumSlot + overlay trail index holds the number ("12"; empty = none) for
        /// the first Numbers trails (0 = no numbers: Options "Trail numbers" off, or the clean painting).</summary>
        public int NumSlot, Numbers;
        /// <summary>string slot BareSlot + trail index holds the bare name for the legend (0 = none: the legend strips
        /// the number from the trail's text). The trail's own slot may be empty (a back-set trail beside an inset: its plate only).</summary>
        public int BareSlot;
        /// <summary>the legend of the number plates (x, y, w, h px; w 0 = none), set by PlaceLegend.</summary>
        private float4 m_Legend;
        /// <summary>a lift's lead trail ranks above every other trail (the sort key's offset over the longest stretch in px).</summary>
        public const float LeadKey = 1e7f;
        /// <summary>the base row's last-resort rings around its anchor (after Pictos.Rings), each with a leader.</summary>
        public const int BaseFarRings = 10;
        /// <summary>the access road's name straight and unboxed beside its road, when the road is too short
        /// for the name along it (PlaceRoads, RoadPlain): the road lettering's face, size and ink.</summary>
        public const int KindRoadPlain = 7;
        /// <summary>an elevation label may cover a painted roof only in its very last pass.</summary>
        private bool m_SpotRoofOk;
        /// <summary>A name on a path: the largest turn of the line between two neighbor glyph spots and over the whole name (degrees), the
        /// steepest slope of its chord.</summary>
        public const float PathStepTurn = 22f, PathTotalTurn = 70f, PathMaxAngle = 62f;
        /// <summary>Floats per placed label: kind, index, cx, cy, w, h, angle, text width, split (a trail name: the code points on its first
        /// line, 0 = one line; an elevation: 1 = its mark drawn inside the label).</summary>
        public const int PlacedStride = 12;
        /// <summary>A callout's leader: at most this many name heights long (NamePx) and crossing at most this many other trails' lines.</summary>
        public const float LeaderMaxEm = 9f;
        public const int LeaderMaxCross = 1;
        /// <summary>The keep-clear radius around a lift end, in name heights (the station mark is about 0.6 name heights across).</summary>
        public const float StationShare = 0.75f;

        private static float3 InkColor => new float3(27, 30, 38);         // --hubPanoInk
        private static float3 LiftInkColor => new float3(142, 27, 36);    // --hubPanoLiftInk
        private static float3 PillColor => new float3(244, 239, 226);     // --hubPanoPaper
        private static float3 WhiteColor => new float3(255, 255, 255);

        private static float TrailShare(int i)
        {
            switch (i)
            {
                case 0: return 0.5f;
                case 1: return 0.35f;
                case 2: return 0.65f;
                case 3: return 0.2f;
                default: return 0.8f;
            }
        }

        private const int TrailShareCount = 5, LiftShareCount = 8;

        private static float LiftShare(int i)
        {
            switch (i)
            {
                case 0: return 0.7f;
                case 1: return 0.62f;
                case 2: return 0.78f;
                case 3: return 0.55f;
                case 4: return 0.85f;
                case 5: return 0.45f;
                case 6: return 0.35f;
                default: return 0.25f;
            }
        }

        // ---- the whole pass -------------------------------------------------------------------------------------------------------------------

        /// <summary>Where the pictograms go when no name is placed yet: their boxes and leaders (x, y, w, h) join <paramref name="boxes"/>.
        /// Nothing is drawn.</summary>
        public void PlanBadges(ref TF boxes)
        {
            Open();
            Stations();
            PlaceBadges();
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                if ((int)Placed.Get(k) != KindBadge)
                    continue;
                float2 c = new float2(Placed.Get(k + 2), Placed.Get(k + 3)), half = 0.5f * new float2(Placed.Get(k + 4), Placed.Get(k + 5)) + 0.15f * PictoPx;
                boxes.Add(c.x - half.x);
                boxes.Add(c.y - half.y);
                boxes.Add(2f * half.x);
                boxes.Add(2f * half.y);
                float2 a = new float2(Placed.Get(k + 9), Placed.Get(k + 10)), e = math.clamp(a, c - half, c + half);
                int steps = a.x < 0f ? 0 : (int)math.ceil(math.distance(a, e) / (0.3f * PictoPx));
                for (int i = 0; i < steps; i++)
                {
                    float2 p = math.lerp(a, e, i / (float)steps), q = math.lerp(a, e, (i + 1) / (float)steps), lo = math.min(p, q);
                    boxes.Add(lo.x);
                    boxes.Add(lo.y);
                    boxes.Add(math.abs(q.x - p.x) + 1f);
                    boxes.Add(math.abs(q.y - p.y) + 1f);
                }
            }
        }

        public void Run()
        {
            Open();
            bool fonts = m_Faces.Regular.Ok != 0 && m_Faces.Bold.Ok != 0;
            Out.Set(3, fonts ? 1 : 0);
            Out.Set(6, m_Faces.Hand.Ok);
            if (!fonts)
                return;
            if (Labels != 0)
            {
                PlaceLabels();
                PaintLabels();
            }
            Commands();
        }

        private void Open()
        {
            while (Out.Count < OutCount)
                Out.Add(0);
            m_Faces = new PosterFaces
            {
                Regular = PosterText.Open(ref Font, FontBase0),
                Bold = PosterText.Open(ref Font, FontBase1),
                RegularFallback = PosterText.Open(ref Font, FontBase2),
                BoldFallback = PosterText.Open(ref Font, FontBase3),
                Hand = PosterText.Open(ref Font, FontBase4),
                Script = PosterText.Open(ref Font, FontBase5),
            };
        }

        // ---- strings ------------------------------------------------------------------------------------------------------------------------------

        private int First(int slot) => slot >= 0 && 2 * slot + 1 < Str.Count ? Str.Get(2 * slot) : 0;

        private int Count(int slot) => slot >= 0 && 2 * slot + 1 < Str.Count ? Str.Get(2 * slot + 1) : 0;

        public float Width(int slot, int weight, float px, float track)
        {
            return PosterText.Measure(ref Font, m_Faces, weight, ref Text, First(slot), Count(slot), px, track, out _);
        }

        /// <summary>Draws a string: its glyphs into a local bitmap (pad px around), the halo, the blit centered at <paramref name="center"/>
        /// turned by <paramref name="angle"/>.</summary>
        private void DrawString(int slot, int weight, float px, float track, float2 center, float angle, float3 ink, float halo, float haloAlpha) =>
            DrawRange(First(slot), Count(slot), weight, px, track, center, angle, ink, halo, haloAlpha);

        /// <summary>DrawString for code points first .. first + n - 1 of the text (one line of a wrapped name).</summary>
        private void DrawRange(int first, int n, int weight, float px, float track, float2 center, float angle, float3 ink, float halo, float haloAlpha) =>
            DrawRangeInk(first, n, weight, px, track, center, angle, ink, WhiteColor, halo, haloAlpha);

        /// <summary>DrawRange with the halo in <paramref name="haloInk"/> (the road lettering's warm halo).</summary>
        private void DrawRangeInk(int first, int n, int weight, float px, float track, float2 center, float angle, float3 ink, float3 haloInk, float halo, float haloAlpha)
        {
            if (n <= 0)
                return;
            float w = PosterText.Measure(ref Font, m_Faces, weight, ref Text, first, n, px, track, out int miss);
            if (miss > 0)
                Out.Set(2, Out.Get(2) + miss);
            if (w <= 0f)
                return;
            float2 ext = PosterText.Extent(m_Faces, weight, px);
            int pad = (int)math.ceil(halo) + 2;
            int lw = (int)math.ceil(w) + 2 * pad, lh = (int)math.ceil(ext.x + ext.y) + 2 * pad;
            Segs.Clear();
            // the baseline so the bitmap's center is the line's center (between the cap top and the baseline, as the box)
            float cap = PosterText.CapPx(m_Faces, weight, px);
            float baseline = lh * 0.5f + cap * 0.5f;
            PosterText.TextSegs(ref Font, m_Faces, weight, ref Text, first, n, px, track, new float2(pad, baseline), ref Segs, ref Pts);
            PosterText.Fill(ref Segs, ref Cov, lw, lh);
            if (halo > 0f)
                PosterText.Halo(ref Cov, ref Hal, lw, lh, halo);
            PosterText.Blit(ref Canvas, W, H, ref Cov, ref Hal, lw, lh, center, angle, ink, haloInk, halo > 0f ? haloAlpha : 0f);
        }

        /// <summary>Fills the shape now in Segs (canvas px, inside the box x0..x1, y0..y1) with a color at an alpha.</summary>
        private void FillShapeAlpha(float x0, float y0, float x1, float y1, float3 color, float alpha)
        {
            int ix = (int)math.floor(x0) - 1, iy = (int)math.floor(y0) - 1;
            int lw = (int)math.ceil(x1) - ix + 2, lh = (int)math.ceil(y1) - iy + 2;
            if (lw <= 2 || lh <= 0 || lw * lh > 4000000)
                return;
            for (int k = 0; k + 3 < Segs.Count; k += 4)
            {
                Segs.Set(k, Segs.Get(k) - ix);
                Segs.Set(k + 1, Segs.Get(k + 1) - iy);
                Segs.Set(k + 2, Segs.Get(k + 2) - ix);
                Segs.Set(k + 3, Segs.Get(k + 3) - iy);
            }
            PosterText.Fill(ref Segs, ref Cov, lw, lh);
            if (alpha < 1f)
                for (int i = 0; i < lw * lh; i++)
                    Cov.Set(i, Cov.Get(i) * alpha);
            PosterText.Blit(ref Canvas, W, H, ref Cov, ref Hal, lw, lh, new float2(ix + lw * 0.5f, iy + lh * 0.5f), 0f, color, color, 0f);
        }

        /// <summary>A rating mark at a canvas point, turned with its name: shape into Segs around c, then filled (keyline first).</summary>
        private void DrawMark(int shape, float2 c, float size, float3 color, float keyline, float angle)
        {
            if (shape == PosterRules.MarkNone)
                return;
            if (keyline > 0f)
            {
                Segs.Clear();
                MarkSegs(shape, c, size + 2f * keyline, angle);
                float r0 = size * 1.2f + 2f * keyline;
                FillShapeAlpha(c.x - r0, c.y - r0, c.x + r0, c.y + r0, WhiteColor, 1f);
            }
            Segs.Clear();
            MarkSegs(shape, c, size, angle);
            float r = size * 1.2f;
            FillShapeAlpha(c.x - r, c.y - r, c.x + r, c.y + r, color, 1f);
        }

        private static float2 Turn(float2 c, float2 ax, float2 ay, float x, float y) => c + ax * x + ay * y;

        private void MarkSegs(int shape, float2 c, float s, float angle)
        {
            float a = math.radians(angle);
            float2 ax = new float2(math.cos(a), math.sin(a)), ay = new float2(-math.sin(a), math.cos(a));
            switch (shape)
            {
                case PosterRules.MarkCircle:
                    PosterText.AddDisc(ref Segs, c, s * 0.5f);
                    break;
                case PosterRules.MarkSquare:
                {
                    float q = s * 0.45f;
                    PosterText.AddPoly(ref Segs, Turn(c, ax, ay, -q, -q), Turn(c, ax, ay, q, -q), Turn(c, ax, ay, q, q), Turn(c, ax, ay, -q, q));
                    break;
                }
                case PosterRules.MarkDiamond:
                    PosterText.AddPoly(ref Segs, Turn(c, ax, ay, 0f, -s * 0.6f), Turn(c, ax, ay, s * 0.48f, 0f), Turn(c, ax, ay, 0f, s * 0.6f), Turn(c, ax, ay, -s * 0.48f, 0f));
                    break;
                case PosterRules.MarkDouble:
                {
                    float d = s * 0.85f, off = d * 0.48f + s * 0.08f;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float x = side * off;
                        PosterText.AddPoly(ref Segs, Turn(c, ax, ay, x, -d * 0.6f), Turn(c, ax, ay, x + d * 0.48f, 0f), Turn(c, ax, ay, x, d * 0.6f), Turn(c, ax, ay, x - d * 0.48f, 0f));
                    }
                    break;
                }
            }
        }

        // ---- placement ---------------------------------------------------------------------------------------------------------------------------

        private float2 LinePt(int at, int i) => new float2(Lines.Get(at + 3 + 3 * i) * W / TrailMapRules.MapUnits, Lines.Get(at + 4 + 3 * i) * PaintH / TrailMapRules.MapUnits);

        private int LineFlags(int at, int i) => (int)Lines.Get(at + 5 + 3 * i);

        private bool Free(float x, float y, float r)
        {
            if (x - r < 0f || x + r > W || y - r < 0f || y + r > PaintH)
                return false;
            for (int k = 0; k + 2 < Discs.Count; k += 3)
            {
                if (m_ExR > 0f && math.distancesq(new float2(Discs.Get(k), Discs.Get(k + 1)), new float2(m_ExX, m_ExY)) < m_ExR * m_ExR)
                    continue;
                float dx = Discs.Get(k) - x, dy = Discs.Get(k + 1) - y, rr = Discs.Get(k + 2) + r;
                if (dx * dx + dy * dy < rr * rr)
                    return false;
            }
            for (int k = 0; k + 3 < Reserved.Count; k += 4)
            {
                float rx = Reserved.Get(k), ry = Reserved.Get(k + 1), rw = Reserved.Get(k + 2), rh = Reserved.Get(k + 3);
                float nx = math.clamp(x, rx, rx + rw), ny = math.clamp(y, ry, ry + rh);
                if ((nx - x) * (nx - x) + (ny - y) * (ny - y) < r * r)
                    return false;
            }
            return true;
        }

        /// <summary>Does the box (center, w x h, turned by angle degrees) cross a visible lift line?</summary>
        private bool BoxOnLift(float cx, float cy, float w, float h, float angle)
        {
            float a = math.radians(angle);
            float2 u = new float2(math.cos(a), math.sin(a)), v = new float2(-u.y, u.x), c = new float2(cx, cy);
            for (int k = 0; k + 3 < LiftSegs.Count; k += 4)
            {
                float2 p = new float2(LiftSegs.Get(k), LiftSegs.Get(k + 1)) - c, q = new float2(LiftSegs.Get(k + 2), LiftSegs.Get(k + 3)) - c;
                if (PosterRules.SegmentInBox(new float2(math.dot(p, u), math.dot(p, v)), new float2(math.dot(q, u), math.dot(q, v)), w * 0.5f, h * 0.5f))
                    return true;
            }
            return false;
        }

        /// <summary>Is a trail's name box clear of the other trails? No other trail's painted line (both ends visible and open) may cross the box, and the
        /// line nearest the difficulty mark (at the box's left end) must be the name's own trail, so the mark never reads as a neighbor's.</summary>
        private bool TrailsClear(int index, float cx, float cy, float w, float h, float angle, int split, bool leader = false, bool markRight = false)
        {
            float a = math.radians(angle);
            float2 u = new float2(math.cos(a), math.sin(a)), v = new float2(-u.y, u.x), c = new float2(cx, cy);
            int shape = index * 4 < Marks.Count ? (int)Marks.Get(index * 4) : PosterRules.MarkNone;
            bool hasMark = shape != PosterRules.MarkNone, markRule = hasMark && !leader;   // a leader ties the mark to the line: no nearest-line rule
            float mw = hasMark ? PosterRules.MarkWidth(shape, L.MarkPx) : 0f;
            float2 mark = c + u * ((markRight ? 1f : -1f) * (w * 0.5f - L.PadPx - mw * 0.5f)) + (split > 0 ? new float2(0f, -WrapLineH * 0.5f) : float2.zero);
            float own = float.MaxValue, other = float.MaxValue;
            const int Shown = PanoramaPasses.FlagVisible | PanoramaPasses.FlagOpen;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineTrail)
                    continue;
                bool mine = (int)Lines.Get(at + 1) == index;
                int n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                {
                    if ((LineFlags(at, i) & Shown) != Shown || (LineFlags(at, i + 1) & Shown) != Shown)
                        continue;
                    float2 p0 = LinePt(at, i), p1 = LinePt(at, i + 1);
                    if (mine)
                    {
                        if (markRule)
                            own = math.min(own, SegDist(mark, p0, p1));
                        continue;
                    }
                    float2 p = p0 - c, q = p1 - c;
                    if (PosterRules.SegmentInBox(new float2(math.dot(p, u), math.dot(p, v)), new float2(math.dot(q, u), math.dot(q, v)), w * 0.5f, h * 0.5f))
                        return false;
                    if (markRule)
                        other = math.min(other, SegDist(mark, p0, p1));
                }
            }
            return !(markRule && own < float.MaxValue && other < own);
        }

        private static float SegDist(float2 p, float2 a, float2 b)
        {
            float2 d = b - a;
            float t = math.clamp(math.dot(p - a, d) / math.max(1e-6f, math.dot(d, d)), 0f, 1f);
            return math.distance(p, a + d * t);
        }

        /// <summary>Tries a box: its discs free (and its exact box off the lift lines when <paramref name="clean"/>); placed when it fits.</summary>
        private bool TryPut(int kind, int index, float cx, float cy, float w, float h, float angle, float textW, bool clean, int split = 0, float anchorX = -1f, float anchorY = -1f, bool markRight = false, bool commit = true)
        {
            if (clean && BoxOnLift(cx, cy, w, h, angle)) return false;
            if (kind == KindTrail && !TrailsClear(index, cx, cy, w, h, angle, split, anchorX >= 0f, markRight)) return false;
            if (kind == KindSpot && SpotOverTrail(cx, cy, w, h)) return false;   // an elevation never covers another trail's line (PT-18)
            if (kind == KindTag && BoxOnLines(cx, cy, w, h)) return false;
            if (kind == KindSpot && !m_SpotRoofOk && BoxOnBuildings(cx, cy, w, h)) return false;   // PT-22 for the elevations (PT-23)
            // off every line, roof and station (PB-badge; the box itself, not its disc chain: a badge row's corners reach past its discs)
            if (kind == KindBadge && (BoxOnLines(cx, cy, w, h) || BoxOnBuildings(cx, cy, w, h) || BoxAtLiftEnd(cx, cy, w, h) || BoxOnPlaced(cx, cy, w, h))) return false;
            float r = h * 0.5f, span = math.max(0f, w - h);
            int n = math.max(1, (int)math.ceil(span / r) + 1);
            float a = math.radians(angle);
            float2 dir = new float2(math.cos(a), math.sin(a));
            for (int k = 0; k < n; k++)
            {
                float t = n == 1 ? 0f : -span * 0.5f + k * span / (n - 1);
                float2 p = new float2(cx, cy) + dir * t;
                if (!Free(p.x, p.y, r)) return false;
                // a clean trail name keeps off the village's roofs; the lift-crossing passes may still take them (PT-19 first)
                if (clean && kind == KindTrail && BoxOnBuildings(p.x, p.y, r * 1.6f, r * 1.6f)) return false;
            }
            if (!commit)
                return true;
            for (int k = 0; k < n; k++)
            {
                float t = n == 1 ? 0f : -span * 0.5f + k * span / (n - 1);
                float2 p = new float2(cx, cy) + dir * t;
                Discs.Add(p.x);
                Discs.Add(p.y);
                Discs.Add(r);
            }
            Placed.Add(kind);
            Placed.Add(index);
            Placed.Add(cx);
            Placed.Add(cy);
            Placed.Add(w);
            Placed.Add(h);
            Placed.Add(angle);
            Placed.Add(textW);
            Placed.Add(split);
            Placed.Add(anchorX);
            Placed.Add(anchorY);
            Placed.Add(markRight ? 1f : 0f);
            return true;
        }

        private float ArcLen(int at, int first, int last)
        {
            float s = 0f;
            for (int i = first + 1; i <= last; i++)
                s += math.distance(LinePt(at, i - 1), LinePt(at, i));
            return s;
        }

        /// <summary>The point at arc length d along points first..last.</summary>
        private float2 ArcPoint(int at, int first, int last, float d)
        {
            float acc = 0f;
            for (int i = first + 1; i <= last; i++)
            {
                float2 a = LinePt(at, i - 1), b = LinePt(at, i);
                float seg = math.distance(a, b);
                if (acc + seg >= d && seg > 0f)
                    return math.lerp(a, b, (d - acc) / seg);
                acc += seg;
            }
            return LinePt(at, last);
        }

        private float LiftNameBox(int index, out float w, out float h)
        {
            float tw = Width(LiftSlot + index, PosterText.WeightBold, L.LiftPx, 0f);
            w = tw + 2f * L.PadPx + L.LiftPx * 0.5f;
            h = L.LiftPx * 1.3f + L.PadPx;
            return tw;
        }

        private float TrailNameBox(int index, int shape, out float w, out float h)
        {
            float tw = Width(TrailSlot + index, PosterText.WeightBold, L.NamePx, 0f);
            float mw = shape != PosterRules.MarkNone ? PosterRules.MarkWidth(shape, L.MarkPx) + L.GapPx : 0f;
            w = tw + mw + 2f * L.PadPx;
            h = L.NamePx * 1.2f + L.PadPx;
            return tw;
        }

        private bool LiftName(int at, int index, bool clean)
        {
            int n = (int)Lines.Get(at + 2);
            if (n < 2 || Count(LiftSlot + index) == 0)
                return false;
            float tw = LiftNameBox(index, out float w, out float h);
            float total = ArcLen(at, 0, n - 1);
            for (int s = 0; s < LiftShareCount; s++)
            {
                float d = total * LiftShare(s), acc = 0f;
                int k = 0;
                for (; k < n - 2; k++)
                {
                    float seg = math.distance(LinePt(at, k), LinePt(at, k + 1));
                    if (acc + seg >= d)
                        break;
                    acc += seg;
                }
                if ((LineFlags(at, k) & PanoramaPasses.FlagVisible) == 0 || (LineFlags(at, k + 1) & PanoramaPasses.FlagVisible) == 0)
                    continue;
                float2 p = ArcPoint(at, 0, n - 1, d);
                float2 dv = LinePt(at, k + 1) - LinePt(at, k);
                float len = math.max(1e-3f, math.length(dv));
                float2 nrm = new float2(-dv.y, dv.x) / len;
                if (nrm.y > 0f || (nrm.y == 0f && nrm.x < 0f))
                    nrm = -nrm;
                float off = math.abs(nrm.x) * (w * 0.5f) + math.abs(nrm.y) * (h * 0.5f) + L.PadPx * 1.5f;
                if (TryPut(KindLift, index, p.x + nrm.x * off, p.y + nrm.y * off, w, h, 0f, tw, clean)
                    || TryPut(KindLift, index, p.x - nrm.x * off, p.y - nrm.y * off, w, h, 0f, tw, clean))
                    return true;
            }
            return false;
        }

        /// <summary>The runs of visible open points of a trail line into Wins (first, last, arc length px); returns their count.</summary>
        private int CollectWindows(int at, int mask = PanoramaPasses.FlagVisible | PanoramaPasses.FlagOpen)
        {
            Wins.Clear();
            int n = (int)Lines.Get(at + 2), start = -1;
            for (int i = 0; i <= n; i++)
            {
                bool on = i < n && (LineFlags(at, i) & mask) == mask;
                if (on && start < 0)
                    start = i;
                if (!on && start >= 0)
                {
                    if (i - 1 > start)
                    {
                        Wins.Add(start);
                        Wins.Add(i - 1);
                        Wins.Add(ArcLen(at, start, i - 1));
                    }
                    start = -1;
                }
            }
            return Wins.Count / 3;
        }

        /// <summary>The longest window not tried yet (its length set to -1 once taken); -1 when none is left.</summary>
        private int NextWindow()
        {
            int best = -1;
            for (int k = 0; k + 2 < Wins.Count; k += 3)
                if (Wins.Get(k + 2) >= 0f && (best < 0 || Wins.Get(k + 2) > Wins.Get(best + 2)))
                    best = k;
            return best;
        }

        private bool TrailName(int at, int index, bool clean)
        {
            int n = (int)Lines.Get(at + 2);
            if (n < 2 || Count(TrailSlot + index) == 0)
                return false;
            int shape = index * 4 < Marks.Count ? (int)Marks.Get(index * 4) : PosterRules.MarkNone;
            float tw = TrailNameBox(index, shape, out float w, out float h);
            CollectWindows(at);
            for (int win = 0; win < 4; win++)
            {
                int wk = NextWindow();
                if (wk < 0 || Wins.Get(wk + 2) < w)
                    break;
                int first = (int)Wins.Get(wk), last = (int)Wins.Get(wk + 1);
                float lenW = Wins.Get(wk + 2);
                Wins.Set(wk + 2, -1f);
                for (int s = 0; s < TrailShareCount; s++)
                {
                    float c = math.clamp(lenW * TrailShare(s), w * 0.5f, lenW - w * 0.5f);
                    float2 a = ArcPoint(at, first, last, c - w * 0.5f), b = ArcPoint(at, first, last, c + w * 0.5f);
                    float2 mid = (a + b) * 0.5f, dv = b - a;
                    float len = math.max(1e-3f, math.length(dv));
                    float ang = math.degrees(math.atan2(dv.y, dv.x));
                    while (ang > 90f) ang -= 180f;
                    while (ang < -90f) ang += 180f;
                    if (math.abs(ang) > PosterRules.MaxAngle)
                        continue;
                    float dev = 0f;
                    for (int j = first; j <= last; j++)
                    {
                        float2 p = LinePt(at, j) - a;
                        float along = (p.x * dv.x + p.y * dv.y) / len;
                        if (along < 0f || along > len)
                            continue;
                        dev = math.max(dev, math.abs(p.x * dv.y - p.y * dv.x) / len);
                    }
                    if (dev > h * PosterRules.BendShare)
                        continue;
                    float2 nrm = new float2(-dv.y, dv.x) / len;
                    if (nrm.y > 0f || (nrm.y == 0f && nrm.x < 0f))
                        nrm = -nrm;
                    float off = h * 0.5f + L.PadPx;
                    if (TryPut(KindTrail, index, mid.x + nrm.x * off, mid.y + nrm.y * off, w, h, ang, tw, clean)
                        || TryPut(KindTrail, index, mid.x - nrm.x * off, mid.y - nrm.y * off, w, h, ang, tw, clean))
                        return true;
                }
            }
            return FlatBeside(at, index, w, h, tw, clean, 0);
        }

        /// <summary>A flat name beside a visible point of the line, the middle of the line first: right, left, above, below.</summary>
        private bool FlatBeside(int at, int index, float w, float h, float tw, bool clean, int split)
        {
            int n = (int)Lines.Get(at + 2);
            int step0 = math.max(1, (int)math.ceil(n / (float)PosterRules.FlatTries));
            float gap = L.NamePx * 0.6f;
            // the usual sparse sweep first; a finer sweep (every point) only when it found nothing clean
            for (int pass = 0; pass < (step0 > 1 ? 2 : 1); pass++)
            for (int o = 0, step = pass == 0 ? step0 : 1; o <= n; o += step)
                for (int sgn = 0; sgn < 2; sgn++)
                {
                    int j = (n - 1) / 2 + (sgn == 0 ? o / 2 : -(o / 2) - 1);
                    if (j < 0 || j >= n || (LineFlags(at, j) & PanoramaPasses.FlagVisible) == 0)
                        continue;
                    float2 p = LinePt(at, j);
                    if (TryPut(KindTrail, index, p.x + gap + w * 0.5f, p.y, w, h, 0f, tw, clean, split)
                        || TryPut(KindTrail, index, p.x - gap - w * 0.5f, p.y, w, h, 0f, tw, clean, split)
                        || TryPut(KindTrail, index, p.x, p.y - gap - h * 0.5f, w, h, 0f, tw, clean, split)
                        || TryPut(KindTrail, index, p.x, p.y + gap + h * 0.5f, w, h, 0f, tw, clean, split))
                        return true;
                    // last tries, only where the four above found no clean spot: above or below with an end of the box on the point, so the mark stays on the line
                    float lead = L.PadPx * 2f;
                    if (TryPut(KindTrail, index, p.x + w * 0.5f - lead, p.y - gap - h * 0.5f, w, h, 0f, tw, clean, split)
                        || TryPut(KindTrail, index, p.x + w * 0.5f - lead, p.y + gap + h * 0.5f, w, h, 0f, tw, clean, split)
                        || TryPut(KindTrail, index, p.x - w * 0.5f + lead, p.y - gap - h * 0.5f, w, h, 0f, tw, clean, split)
                        || TryPut(KindTrail, index, p.x - w * 0.5f + lead, p.y + gap + h * 0.5f, w, h, 0f, tw, clean, split))
                        return true;
                }
            return false;
        }

        private static bool SegsCross(float2 a, float2 b, float2 c, float2 d)
        {
            float2 r = b - a, q = d - c;
            float den = r.x * q.y - r.y * q.x;
            if (math.abs(den) < 1e-6f)
                return false;
            float2 e = c - a;
            float t = (e.x * q.y - e.y * q.x) / den, u = (e.x * r.y - e.y * r.x) / den;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }

        /// <summary>Is a leader a - b fit to draw? It crosses at most LeaderMaxCross other trails' painted lines and none of the names placed so far.</summary>
        private bool LeaderOk(int index, float2 a, float2 b)
        {
            for (int k = 0; Printed != 0 && k + 3 < Reserved.Count; k += 4)
            {
                float2 half = 0.5f * new float2(Reserved.Get(k + 2), Reserved.Get(k + 3)), c = new float2(Reserved.Get(k), Reserved.Get(k + 1)) + half;
                if (PosterRules.SegmentInBox(a - c, b - c, half.x, half.y))
                    return false;
            }
            int cross = 0;
            const int Shown = PanoramaPasses.FlagVisible | PanoramaPasses.FlagOpen;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineTrail || (int)Lines.Get(at + 1) == index)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                    if ((LineFlags(at, i) & Shown) == Shown && (LineFlags(at, i + 1) & Shown) == Shown && SegsCross(a, b, LinePt(at, i), LinePt(at, i + 1)) && ++cross > LeaderMaxCross)
                        return false;
            }
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                float2 c = new float2(Placed.Get(k + 2), Placed.Get(k + 3));
                float an = math.radians(Placed.Get(k + 6));
                float2 u = new float2(math.cos(an), math.sin(an)), v = new float2(-u.y, u.x), p = a - c, q = b - c;
                if (PosterRules.SegmentInBox(new float2(math.dot(p, u), math.dot(p, v)), new float2(math.dot(q, u), math.dot(q, v)), Placed.Get(k + 4) * 0.5f, Placed.Get(k + 5) * 0.5f))
                    return false;
            }
            return true;
        }

        /// <summary>A callout for a trail name no spot beside its line took: the name in the nearest free flat box (no other trail's line under it
        /// or its mark, inside the picture, off the other names), a thin leader from the box to a point on its own line, the mark at the box's left end.</summary>
        private bool TrailCallout(int at, int index, bool clean)
        {
            int n = (int)Lines.Get(at + 2);
            if (n < 2 || Count(TrailSlot + index) == 0)
                return false;
            int shape = index * 4 < Marks.Count ? (int)Marks.Get(index * 4) : PosterRules.MarkNone;
            float tw1 = TrailNameBox(index, shape, out float w1, out float h1);
            // the same name on two lines, a narrower box that fits tighter spots (variant 1)
            int split = SplitOf(TrailSlot + index, out float sw1, out float sw2);
            float mwid = shape != PosterRules.MarkNone ? PosterRules.MarkWidth(shape, L.MarkPx) + L.GapPx : 0f;
            float tw2 = math.max(sw1, sw2), w2 = tw2 + mwid + 2f * L.PadPx, h2 = 2f * WrapLineH + L.PadPx;
            float maxLen = L.NamePx * LeaderMaxEm, minLen = L.NamePx * 0.5f, markSpan = 2f * L.PadPx + mwid;
            int step = math.max(1, (int)math.ceil(n / (float)PosterRules.FlatTries));
            float sx = math.max(L.NamePx * 0.9f, w1 / 8f), sy = math.max(L.NamePx * 0.5f, h2 * 0.5f);
            int nx = (int)math.ceil((w1 * 0.5f + maxLen) / sx), ny = (int)math.ceil((h2 * 0.5f + maxLen) / sy);
            // a box over the village's buildings (LineBox) is kept as the fallback; it is placed only when no box off them is free
            bool fb = false;
            float fbX = 0f, fbY = 0f, fbW = 0f, fbH = 0f, fbT = 0f, fbPx = 0f, fbPy = 0f;
            int fbSplit = 0;
            bool fbRight = false;
            // the leader's length grows ring by ring (nearest free box first); inside a ring the points of the line, the middle first, then the boxes around the point
            for (int ring = 0; ring < 9; ring++)
            {
                float lo = ring == 0 ? minLen : L.NamePx * (0.9f + ring - 1), hi = L.NamePx * (0.9f + ring);
                for (int o = 0; o <= n; o += step)
                    for (int sgn = 0; sgn < 2; sgn++)
                    {
                        int j = (n - 1) / 2 + (sgn == 0 ? o / 2 : -(o / 2) - 1);
                        if (j < 0 || j >= n || (LineFlags(at, j) & PanoramaPasses.FlagVisible) == 0)
                            continue;
                        float2 p = LinePt(at, j);
                        for (int variant = 0; variant < (split > 0 ? 2 : 1); variant++)
                        {
                            float w = variant == 0 ? w1 : w2, h = variant == 0 ? h1 : h2, tw = variant == 0 ? tw1 : tw2;
                            for (int iy = 0; iy <= 2 * ny; iy++)
                            for (int ix = 0; ix <= 2 * nx; ix++)
                            {
                                float2 c = p + new float2(((ix & 1) == 0 ? ix / 2 : -(ix / 2) - 1) * sx, ((iy & 1) == 0 ? iy / 2 : -(iy / 2) - 1) * sy);
                                float2 e = new float2(math.clamp(p.x, c.x - w * 0.5f, c.x + w * 0.5f), math.clamp(p.y, c.y - h * 0.5f, c.y + h * 0.5f));
                                float len = math.distance(p, e);
                                bool leftOk = p.x <= c.x - w * 0.5f + markSpan, toRight = !leftOk;
                                // the leader ends at the box's end that carries the mark: the left end, or (a box left of the point, one line) the right end
                                if ((toRight && (variant != 0 || p.x < c.x + w * 0.5f - markSpan)) || len < lo || len >= hi || len > maxLen || !LeaderOk(index, p, e))
                                    continue;
                                if (BoxOnBuildings(c.x, c.y, w, h))
                                {
                                    if (!fb && TryPut(KindTrail, index, c.x, c.y, w, h, 0f, tw, clean, variant == 0 ? 0 : split, p.x, p.y, toRight, false))
                                    {
                                        fb = true;
                                        fbX = c.x; fbY = c.y; fbW = w; fbH = h; fbT = tw; fbPx = p.x; fbPy = p.y;
                                        fbSplit = variant == 0 ? 0 : split;
                                        fbRight = toRight;
                                    }
                                    continue;
                                }
                                if (TryPut(KindTrail, index, c.x, c.y, w, h, 0f, tw, clean, variant == 0 ? 0 : split, p.x, p.y, toRight))
                                    return true;
                            }
                        }
                    }
            }
            return fb && TryPut(KindTrail, index, fbX, fbY, fbW, fbH, 0f, fbT, clean, fbSplit, fbPx, fbPy, fbRight);
        }

        /// <summary>does a flat box overlap a visible building box of the overlay (LineBox: corners 0 and 2 span it)?</summary>
        private bool BoxOnBuildings(float cx, float cy, float w, float h)
        {
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineBox || (int)Lines.Get(at + 2) < 4 || (LineFlags(at, 0) & PanoramaPasses.FlagVisible) == 0)
                    continue;
                if (m_HasOwnLot && (int)Lines.Get(at + 1) == m_OwnLot)
                    continue;   // a P / P$ row sits on its own lot
                float2 a = LinePt(at, 0), b = LinePt(at, 2);
                if (cx + w * 0.5f > math.min(a.x, b.x) && cx - w * 0.5f < math.max(a.x, b.x) && cy + h * 0.5f > math.min(a.y, b.y) && cy - h * 0.5f < math.max(a.y, b.y))
                    return true;
            }
            return false;
        }

        /// <summary>the lot row being placed and its own painted lot (a LineBox index below 0, PanoramaPasses.LotBoxIndex):
        /// every other row and every name keeps off a lot as off a roof; the lot's own P / P$ row may sit on it.</summary>
        private int m_OwnLot;
        private bool m_HasOwnLot;

        /// <summary>the visible painted lot box (px) that holds point a; false when none does.</summary>
        private bool LotAt(float2 a, out int index, out float4 box)
        {
            index = 0;
            box = default;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineBox || (int)Lines.Get(at + 1) >= 0 || (int)Lines.Get(at + 2) < 4
                    || (LineFlags(at, 0) & PanoramaPasses.FlagVisible) == 0)
                    continue;
                float2 p = LinePt(at, 0), q = LinePt(at, 2), lo = math.min(p, q), hi = math.max(p, q);
                if (a.x >= lo.x && a.x <= hi.x && a.y >= lo.y && a.y <= hi.y)
                {
                    index = (int)Lines.Get(at + 1);
                    box = new float4(lo, hi);
                    return true;
                }
            }
            return false;
        }

        /// <summary>does a flat box cross a visible road line (LineRoad) other than road <paramref name="except"/>? The access
        /// road's plain label sits beside its road; a highway tag sits on its own road only, never on a junction with another.</summary>
        private bool BoxOnRoads(float cx, float cy, float w, float h, int except = int.MinValue)
        {
            float2 c = new float2(cx, cy);
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineRoad || (int)Lines.Get(at + 1) == except)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                    if ((LineFlags(at, i) & PanoramaPasses.FlagVisible) != 0 && (LineFlags(at, i + 1) & PanoramaPasses.FlagVisible) != 0
                        && PosterRules.SegmentInBox(LinePt(at, i) - c, LinePt(at, i + 1) - c, w * 0.5f, h * 0.5f))
                        return true;
            }
            return false;
        }

        /// <summary>does a flat box cross a visible trail or lift line (a highway tag sits on its road, never on a run or a lift)?</summary>
        private bool BoxOnLines(float cx, float cy, float w, float h)
        {
            float2 c = new float2(cx, cy);
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                int kind = (int)Lines.Get(at);
                if (kind != PanoramaPasses.LineTrail && kind != PanoramaPasses.LineLift)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                    if ((LineFlags(at, i) & PanoramaPasses.FlagVisible) != 0 && (LineFlags(at, i + 1) & PanoramaPasses.FlagVisible) != 0
                        && PosterRules.SegmentInBox(LinePt(at, i) - c, LinePt(at, i + 1) - c, w * 0.5f, h * 0.5f))
                        return true;
            }
            return false;
        }

        /// <summary>does a visible trail or lift line run between a and b? A badge row with a line between it and its place gets a leader,
        /// however near it sits (the line reads as a border; the row would read as the far side's). Twin of trailMapRules lineBetween.</summary>
        private bool LineBetween(float2 a, float2 b)
        {
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                int kind = (int)Lines.Get(at);
                if (kind != PanoramaPasses.LineTrail && kind != PanoramaPasses.LineLift)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                    if ((LineFlags(at, i) & PanoramaPasses.FlagVisible) != 0 && (LineFlags(at, i + 1) & PanoramaPasses.FlagVisible) != 0
                        && SegsCross(a, b, LinePt(at, i), LinePt(at, i + 1)))
                        return true;
            }
            return false;
        }

        private void DrawLeader(float2 a, float2 b)
        {
            float lw = math.max(1.5f, L.NamePx * 0.07f), hw = lw + L.HaloPx;
            float2 lo = math.min(a, b) - hw - 2f, hi = math.max(a, b) + hw + 2f;
            Segs.Clear();
            PosterText.AddStroke(ref Segs, a, b, hw);
            PosterText.AddDisc(ref Segs, a, lw * 1.9f + L.HaloPx * 0.5f);
            FillShapeAlpha(lo.x, lo.y, hi.x, hi.y, WhiteColor, PosterRules.HaloAlpha);
            Segs.Clear();
            PosterText.AddStroke(ref Segs, a, b, lw);
            PosterText.AddDisc(ref Segs, a, lw * 1.9f);
            FillShapeAlpha(lo.x, lo.y, hi.x, hi.y, InkColor, 1f);
        }

        /// <summary>The height of a wrapped name's line (px).</summary>
        private float WrapLineH => L.NamePx * 1.12f;

        /// <summary>Where a name breaks into two lines: the space that makes the longer line shortest; the code points of the first line
        /// (the space not drawn), 0 when the name has no inner space.</summary>
        private int SplitOf(int slot, out float tw1, out float tw2)
        {
            int first = First(slot), n = Count(slot), best = 0;
            tw1 = tw2 = 0f;
            float bestW = float.MaxValue;
            for (int i = 1; i < n - 1; i++)
            {
                if (Text.Get(first + i) != ' ')
                    continue;
                float a = PosterText.Measure(ref Font, m_Faces, PosterText.WeightBold, ref Text, first, i, L.NamePx, 0f, out _);
                float b = PosterText.Measure(ref Font, m_Faces, PosterText.WeightBold, ref Text, first + i + 1, n - i - 1, L.NamePx, 0f, out _);
                if (math.max(a, b) < bestW)
                {
                    bestW = math.max(a, b);
                    best = i;
                    tw1 = a;
                    tw2 = b;
                }
            }
            return best;
        }

        /// <summary>A name with no clean spot on one line, wrapped on two lines (flat, beside a visible point), clean spots only.</summary>
        private bool TrailNameWrapped(int at, int index)
        {
            if ((int)Lines.Get(at + 2) < 2 || Count(TrailSlot + index) == 0)
                return false;
            int split = SplitOf(TrailSlot + index, out float tw1, out float tw2);
            if (split <= 0)
                return false;
            int shape = index * 4 < Marks.Count ? (int)Marks.Get(index * 4) : PosterRules.MarkNone;
            float mw = shape != PosterRules.MarkNone ? PosterRules.MarkWidth(shape, L.MarkPx) + L.GapPx : 0f;
            float tw = math.max(tw1, tw2);
            float w = tw + mw + 2f * L.PadPx, h = 2f * WrapLineH + L.PadPx;
            return FlatBeside(at, index, w, h, tw, true, split);
        }

        private float LongestOpen(int at)
        {
            int n = (int)Lines.Get(at + 2), start = -1;
            int mask = PanoramaPasses.FlagVisible | PanoramaPasses.FlagOpen;
            float best = 0f;
            for (int i = 0; i <= n; i++)
            {
                bool on = i < n && (LineFlags(at, i) & mask) == mask;
                if (on && start < 0)
                    start = i;
                if (!on && start >= 0)
                {
                    if (i - 1 > start)
                        best = math.max(best, ArcLen(at, start, i - 1));
                    start = -1;
                }
            }
            return best;
        }

        public void PlaceLabels()
        {
            Stations();
            m_Legend = float4.zero;
            int named = 0;
            // the elevations come first (the summit above its peak, the base below, the secondary peaks, the lowest point), so no name
            // takes their room; every name placed after them keeps off them
            if (Printed != 0)
            {
                PlaceTrailNames(0);
                return;
            }
            PlaceSpots();
            // lift names (clean spots first: off every other lift line)
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineLift)
                    continue;
                int index = (int)Lines.Get(at + 1);
                if (Count(LiftSlot + index) == 0 || !AnyVisible(at))
                    continue;
                named++;
                if (!LiftName(at, index, true))
                    LiftName(at, index, false);
            }
            PlaceTrailNames(named);
        }

        /// <summary>Clears what is placed and takes in the points every label keeps off: the elevations' points, the lifts' stations and lines.</summary>
        private void Stations()
        {
            Discs.Clear();
            LiftSegs.Clear();
            Placed.Clear();
            Order.Clear();
            // the elevation points stay clear of every name
            for (int i = 0; i + 4 < Spots.Count; i += 5)
                if (Spots.Get(i + 4) > 0.5f)
                {
                    Discs.Add(Spots.Get(i + 1) * W / TrailMapRules.MapUnits);
                    Discs.Add(Spots.Get(i + 2) * PaintH / TrailMapRules.MapUnits);
                    Discs.Add(L.NamePx * 0.4f);
                }
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineLift)
                    continue;
                int n = (int)Lines.Get(at + 2);
                // the stations: no name over a lift's ends (the painting's station marks sit there; a mark beside a base crowd misreads)
                for (int e = 0; e < 2 && n > 0; e++)
                {
                    int j = e == 0 ? 0 : n - 1;
                    if ((LineFlags(at, j) & PanoramaPasses.FlagVisible) == 0)
                        continue;
                    float2 p = LinePt(at, j);
                    Discs.Add(p.x);
                    Discs.Add(p.y);
                    Discs.Add(L.NamePx * StationShare);
                }
                for (int k = 0; k + 1 < n; k++)
                    if ((LineFlags(at, k) & PanoramaPasses.FlagVisible) != 0 && (LineFlags(at, k + 1) & PanoramaPasses.FlagVisible) != 0)
                    {
                        float2 a = LinePt(at, k), b = LinePt(at, k + 1);
                        LiftSegs.Add(a.x);
                        LiftSegs.Add(a.y);
                        LiftSegs.Add(b.x);
                        LiftSegs.Add(b.y);
                    }
            }
        }

        private void PlaceTrailNames(int named)
        {
            int liftsNamed = named;
            // trail names: label hierarchy, each lift's lead trail first (IsLead, trailMapRules panoLeadTrails), then the rest;
            // each group by its longest open stretch (a selection order: n is small)
            for (int at = 0; Printed == 0 && at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
                if ((int)Lines.Get(at) == PanoramaPasses.LineTrail && (Count(TrailSlot + (int)Lines.Get(at + 1)) > 0 || HasNumber((int)Lines.Get(at + 1))))
                {   // a numbered trail with no name on this picture (a back-set trail beside the inset) takes its plate only
                    Order.Add(at);
                    Order.Add(LongestOpen(at) + (IsLead(at) ? LeadKey : 0f));
                }
            int m = Order.Count / 2;
            for (int i = 0; i < m; i++)
            {
                int best = i;
                for (int j = i + 1; j < m; j++)
                    if (Order.Get(2 * j + 1) > Order.Get(2 * best + 1))
                        best = j;
                if (best != i)
                {
                    float a0 = Order.Get(2 * i), a1 = Order.Get(2 * i + 1);
                    Order.Set(2 * i, Order.Get(2 * best));
                    Order.Set(2 * i + 1, Order.Get(2 * best + 1));
                    Order.Set(2 * best, a0);
                    Order.Set(2 * best + 1, a1);
                }
                int at = (int)Order.Get(2 * i), index = (int)Lines.Get(at + 1);
                if (!AnyVisible(at) || Count(TrailSlot + index) == 0)
                    continue;
                named++;
                // off the lifts and off the other trails first, then along its own line, then a callout off the lifts, then a spot over a
                // thin lift line (never over another trail's line), then a callout over a lift; a name none of these takes is dropped and counted
                if (!TrailName(at, index, true) && !TrailNameWrapped(at, index) && !TrailAlong(at, index) && !TrailCallout(at, index, true)
                    && !TrailName(at, index, false))
                    TrailCallout(at, index, false);
            }
            // a numbered trail whose name found no spot keeps its number in a plate ON its line, after every name (a plate never takes
            // a name's room): off the lifts and the other trails' lines first, then over any ink off the other labels, then the last resort
            int discs = 0, forced = 0;
            for (int pass = 0; pass < 3; pass++)
                for (int i = 0; i < m; i++)
                {
                    int at = (int)Order.Get(2 * i), index = (int)Lines.Get(at + 1);
                    if (!HasNumber(index) || !AnyVisible(at) || TrailShown(index))
                        continue;
                    if (TrailDisc(at, index, pass))
                    {
                        discs++;
                        if (pass == 2)
                            forced++;
                    }
                }
            int placedNames = 0, liftsPlaced = 0, unnumberedLost = 0, lost = 0;
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                int kind = (int)Placed.Get(k);
                if (kind == KindTrail || kind == KindLift || kind == KindTrailPath)
                    placedNames++;
                if (kind == KindLift)
                    liftsPlaced++;
            }
            for (int i = 0; i < m; i++)
            {
                int at = (int)Order.Get(2 * i), index = (int)Lines.Get(at + 1);
                if (!AnyVisible(at) || TrailShown(index))
                    continue;
                if (HasNumber(index))
                    lost++;
                else
                    unnumberedLost++;
            }
            Out.Set(0, placedNames);
            // "N names not shown" counts only names without a number: a numbered trail always shows (its name, its plate and the legend)
            Out.Set(1, math.max(0, liftsNamed - liftsPlaced) + unnumberedLost);
            Out.Set(OutDiscs, discs);
            Out.Set(OutForced, forced);
            Out.Set(OutLost, lost);
            PlaceBadges();  // after the trail names, before the roads (elevations, trail names, badges, road names)
            PlaceRoads();   // last, so a road never takes a resort name's spot
            PlaceLegend();  // the plates' legend, after everything, where it covers the fewest labels
        }

        // ---- the label hierarchy, number plates and their legend ----------------------------------------------------------------

        private bool HasNumber(int index) => Numbers > 0 && index >= 0 && index < Numbers && Count(NumSlot + index) > 0;

        /// <summary>Has the trail a placed name or plate?</summary>
        private bool TrailShown(int index)
        {
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                int kind = (int)Placed.Get(k);
                if ((kind == KindTrail || kind == KindTrailPath || kind == KindDisc) && (int)Placed.Get(k + 1) == index)
                    return true;
            }
            return false;
        }

        /// <summary>A line's top: its end higher on the picture (the smaller y; the first end on a tie).</summary>
        private float2 LineTop(int at)
        {
            int n = (int)Lines.Get(at + 2);
            float2 a = LinePt(at, 0), b = LinePt(at, n - 1);
            return b.y < a.y ? b : a;
        }

        /// <summary>The lift line (Lines offset) whose top is nearest p (the first on a tie), -1 none.</summary>
        private int NearestLiftTop(float2 p)
        {
            int best = -1;
            float d = float.MaxValue;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineLift || (int)Lines.Get(at + 2) < 2)
                    continue;
                float dd = math.distance(LineTop(at), p);
                if (dd < d)
                {
                    d = dd;
                    best = at;
                }
            }
            return best;
        }

        /// <summary>is this trail line its lift's lead trail? Every trail line goes to the lift whose top is nearest its own top; per
        /// lift the longest whole line (hidden stretches too; the first on a tie) leads. trailMapRules panoLeadTrails is the twin.</summary>
        private bool IsLead(int at)
        {
            if ((int)Lines.Get(at + 2) < 2)
                return false;
            int lift = NearestLiftTop(LineTop(at));
            if (lift < 0)
                return false;
            float len = ArcLen(at, 0, (int)Lines.Get(at + 2) - 1);
            for (int o = 0; o + 2 < Lines.Count; o += 3 + 3 * (int)Lines.Get(o + 2))
            {
                if (o == at || (int)Lines.Get(o) != PanoramaPasses.LineTrail || (int)Lines.Get(o + 2) < 2 || NearestLiftTop(LineTop(o)) != lift)
                    continue;
                float l2 = ArcLen(o, 0, (int)Lines.Get(o + 2) - 1);
                if (l2 > len || (l2 == len && o < at))
                    return false;
            }
            return true;
        }

        /// <summary>A number plate's box: its height and width (a circle for short numbers, longer for more digits) and the number's width.</summary>
        private float DiscBox(int index, out float w, out float h)
        {
            float tw = Width(NumSlot + index, PosterText.WeightBold, DiscTextPx, 0f);
            h = L.NamePx * 1.2f;
            w = math.max(h, tw + 2f * L.PadPx + L.NamePx * 0.2f);
            return tw;
        }

        private float DiscTextPx => L.NamePx * 0.82f;

        /// <summary>a trail's plate on one of its visible points, the middle first. Pass 0: off the lift lines and the other trails'
        /// lines; pass 1: over any ink, off the other labels; pass 2 (the last resort): the first point that keeps the plate in the picture and
        /// off the reserved boxes, over the other labels, with a paper ring.</summary>
        private bool TrailDisc(int at, int index, int pass)
        {
            int n = (int)Lines.Get(at + 2);
            float tw = DiscBox(index, out float w, out float h);
            int first = -1;
            for (int o = 0; o <= n; o++)
            {
                int j = (n - 1) / 2 + ((o & 1) == 0 ? o / 2 : -(o / 2) - 1);
                if (j < 0 || j >= n || (LineFlags(at, j) & PanoramaPasses.FlagVisible) == 0)
                    continue;
                float2 p = LinePt(at, j);
                if (pass < 2)
                {
                    if (pass == 0 && (BoxOnLift(p.x, p.y, w, h, 0f) || !TrailsClear(index, p.x, p.y, w, h, 0f, 0, true)))
                        continue;
                    if (TryPut(KindDisc, index, p.x, p.y, w, h, 0f, tw, false))
                        return true;
                    continue;
                }
                if (first < 0)
                    first = j;
                if (BoxInside(p.x, p.y, w, h))
                    return PutForced(index, p, w, h, tw);
            }
            if (pass < 2 || first < 0)
                return false;
            float2 q = LinePt(at, first);
            return PutForced(index, new float2(math.clamp(q.x, w * 0.5f, W - w * 0.5f), math.clamp(q.y, h * 0.5f, PaintH - h * 0.5f)), w, h, tw);
        }

        /// <summary>Is the box inside the picture and off every reserved box?</summary>
        private bool BoxInside(float cx, float cy, float w, float h)
        {
            if (cx - w * 0.5f < 0f || cx + w * 0.5f > W || cy - h * 0.5f < 0f || cy + h * 0.5f > PaintH)
                return false;
            for (int k = 0; k + 3 < Reserved.Count; k += 4)
                if (cx + w * 0.5f > Reserved.Get(k) && cx - w * 0.5f < Reserved.Get(k) + Reserved.Get(k + 2)
                    && cy + h * 0.5f > Reserved.Get(k + 1) && cy - h * 0.5f < Reserved.Get(k + 1) + Reserved.Get(k + 3))
                    return false;
            return true;
        }

        private bool PutForced(int index, float2 p, float w, float h, float tw)
        {
            Discs.Add(p.x);
            Discs.Add(p.y);
            Discs.Add(h * 0.5f);
            Placed.Add(KindDisc);
            Placed.Add(index);
            Placed.Add(p.x);
            Placed.Add(p.y);
            Placed.Add(w);
            Placed.Add(h);
            Placed.Add(0f);
            Placed.Add(tw);
            Placed.Add(1f);
            Placed.Add(-1f);
            Placed.Add(-1f);
            Placed.Add(0f);
            return true;
        }

        /// <summary>The number's value (its digits), for the legend's order.</summary>
        private int NumberOf(int index)
        {
            int first = First(NumSlot + index), n = Count(NumSlot + index), v = 0;
            for (int i = 0; i < n; i++)
            {
                int c = Text.Get(first + i);
                if (c >= '0' && c <= '9')
                    v = v * 10 + (c - '0');
            }
            return v;
        }

        /// <summary>The legend's row height and text size.</summary>
        private float LegendRowH => L.NamePx * 1.5f;

        private float LegendPx => L.NamePx * 0.86f;

        /// <summary>the legend of the plates ("12 Falcon Plunge" beside its plate, by number), as a paper box in a corner of the
        /// painting: the first corner that covers no label and no line, else the one covering the fewest labels; never over a reserved box when
        /// a corner off them exists. Columns of at most LegendRows rows.</summary>
        private void PlaceLegend()
        {
            int rows = 0;
            float nameW = 0f, plateW = 0f;
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                if ((int)Placed.Get(k) != KindDisc)
                    continue;
                int index = (int)Placed.Get(k + 1);
                rows++;
                LegendName(index, out int nf, out int nn);
                nameW = math.max(nameW, PosterText.Measure(ref Font, m_Faces, PosterText.WeightBold, ref Text, nf, nn, LegendPx, 0f, out _));
                plateW = math.max(plateW, Placed.Get(k + 4));
            }
            if (nameW <= 0f)
                rows = 0;   // plates without a name to tell (the part pictures name them): no legend
            Out.Set(OutLegend, rows);
            if (rows == 0)
                return;
            int cols = (rows + LegendRows - 1) / LegendRows, perCol = (rows + cols - 1) / cols;
            float pad = L.NamePx * 0.6f, colW = plateW + L.GapPx * 2f + nameW;
            float bw = cols * colW + (cols - 1) * pad * 1.5f + 2f * pad, bh = perCol * LegendRowH + 2f * pad;
            float m = 0.012f * W + L.NamePx * 0.5f;
            float bestScore = float.MaxValue;
            float2 best = new float2(m, PaintH - m - bh);
            for (int c = 0; c < 6; c++)
            {
                float x = c == 0 || c == 2 || c == 4 ? m : W - m - bw;
                float y = c < 2 ? PaintH - m - bh : c < 4 ? m : (PaintH - bh) * 0.5f;
                if (x < 0f || y < 0f || x + bw > W || y + bh > PaintH)
                    continue;
                float score = BoxInside(x + bw * 0.5f, y + bh * 0.5f, bw, bh) ? 0f : 1e6f;
                score += LabelsUnder(x, y, bw, bh) * 1000f + (BoxOnLines(x + bw * 0.5f, y + bh * 0.5f, bw, bh) ? 1f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = new float2(x, y);
                }
            }
            m_Legend = new float4(best.x, best.y, bw, bh);
        }

        /// <summary>The legend's rows per column.</summary>
        public const int LegendRows = 8;

        private int LabelsUnder(float x, float y, float w, float h)
        {
            int n = 0;
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                float cx = Placed.Get(k + 2), cy = Placed.Get(k + 3), pw = Placed.Get(k + 4), ph = Placed.Get(k + 5);
                if (cx + pw * 0.5f > x && cx - pw * 0.5f < x + w && cy + ph * 0.5f > y && cy - ph * 0.5f < y + h)
                    n++;
            }
            return n;
        }

        /// <summary>A number plate: a capsule in the trail's rating color (as the panel's discs; ink without a mark), a paper ring
        /// first for a last-resort plate, a thin white keyline otherwise; the number in paper ink, or in ink on a light plate.</summary>
        private void DrawPlate(int index, float2 c, float w, float h, bool halo)
        {
            float ring = halo ? math.max(2f, L.HaloPx * 1.8f) : math.max(1f, L.HaloPx * 0.6f);
            float3 fill = PlateColor(index);
            Capsule(c, w + 2f * ring, h + 2f * ring, halo ? PillColor : WhiteColor, 1f);
            Capsule(c, w, h, fill, 1f);
            float lum = (0.299f * fill.x + 0.587f * fill.y + 0.114f * fill.z) / 255f;
            DrawString(NumSlot + index, PosterText.WeightBold, DiscTextPx, 0f, c, 0f, lum > PlateLightLum ? InkColor : PillColor, 0f, 0f);
        }

        /// <summary>A plate lighter than this (luma 0..1) carries its number in ink (the flat gray, a European yellow), else in paper.</summary>
        public const float PlateLightLum = 0.62f;

        /// <summary>The plate's fill: the trail's mark color (Marks: shape, r, g, b by trail), ink when it has none.</summary>
        private float3 PlateColor(int index)
        {
            if (index < 0 || index * 4 + 3 >= Marks.Count)
                return InkColor;
            float3 c = new float3(Marks.Get(index * 4 + 1), Marks.Get(index * 4 + 2), Marks.Get(index * 4 + 3));
            return math.all(c == float3.zero) && Marks.Get(index * 4) == 0f ? InkColor : c;
        }

        /// <summary>The legend row's name, the bare name (BareSlot) or the trail's text past its number ("12 Falcon Plunge"
        /// reads "Falcon Plunge" beside plate 12).</summary>
        private void LegendName(int index, out int first, out int n)
        {
            int slot = BareSlot > 0 ? BareSlot + index : TrailSlot + index;
            first = First(slot);
            n = Count(slot);
            if (BareSlot > 0 || !HasNumber(index))
                return;
            int k = Count(NumSlot + index);
            if (n > k + 1 && Text.Get(first + k) == ' ')
            {
                first += k + 1;
                n -= k + 1;
            }
        }

        private void Capsule(float2 c, float w, float h, float3 color, float alpha)
        {
            float r = h * 0.5f;
            Segs.Clear();
            if (w > h)
                PosterText.AddRect(ref Segs, c.x - w * 0.5f + r, c.y - r, c.x + w * 0.5f - r, c.y + r);
            PosterText.AddDisc(ref Segs, new float2(c.x - w * 0.5f + r, c.y), r);
            if (w > h)
                PosterText.AddDisc(ref Segs, new float2(c.x + w * 0.5f - r, c.y), r);
            FillShapeAlpha(c.x - w * 0.5f - 1f, c.y - r - 1f, c.x + w * 0.5f + 1f, c.y + r + 1f, color, alpha);
        }

        /// <summary>the legend box: paper, a thin ink frame, one row per plate by number (the plate, then the trail's name).</summary>
        private void PaintLegend()
        {
            if (m_Legend.z <= 0f)
                return;
            float x0 = m_Legend.x, y0 = m_Legend.y, bw = m_Legend.z, bh = m_Legend.w;
            Segs.Clear();
            PosterText.AddRect(ref Segs, x0, y0, x0 + bw, y0 + bh);
            FillShapeAlpha(x0, y0, x0 + bw, y0 + bh, PillColor, 0.94f);
            float t = math.max(1f, L.NamePx * 0.05f);
            Segs.Clear();
            PosterText.AddRect(ref Segs, x0, y0, x0 + bw, y0 + t);
            PosterText.AddRect(ref Segs, x0, y0 + bh - t, x0 + bw, y0 + bh);
            PosterText.AddRect(ref Segs, x0, y0 + t, x0 + t, y0 + bh - t);
            PosterText.AddRect(ref Segs, x0 + bw - t, y0 + t, x0 + bw, y0 + bh - t);
            FillShapeAlpha(x0, y0, x0 + bw, y0 + bh, InkColor, 0.85f);
            int rows = Out.Get(OutLegend), cols = (rows + LegendRows - 1) / LegendRows, perCol = (rows + cols - 1) / cols;
            float pad = L.NamePx * 0.6f, colW = (bw - 2f * pad - (cols - 1) * pad * 1.5f) / cols;
            // the plates by number: a selection order over the placed records (rows is small)
            int last = int.MinValue, lastIndex = -1;
            for (int r = 0; r < rows; r++)
            {
                int pick = -1, pickNum = int.MaxValue, pickIndex = int.MaxValue;
                float pw = 0f, ph = 0f;
                for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
                {
                    if ((int)Placed.Get(k) != KindDisc)
                        continue;
                    int index = (int)Placed.Get(k + 1), num = NumberOf(index);
                    bool after = num > last || (num == last && index > lastIndex);
                    if (after && (num < pickNum || (num == pickNum && index < pickIndex)))
                    {
                        pick = index;
                        pickNum = num;
                        pickIndex = index;
                        pw = Placed.Get(k + 4);
                        ph = Placed.Get(k + 5);
                    }
                }
                if (pick < 0)
                    break;
                last = pickNum;
                lastIndex = pick;
                int col = r / perCol, row = r % perCol;
                float cx = x0 + pad + col * (colW + pad * 1.5f), cy = y0 + pad + (row + 0.5f) * LegendRowH;
                float s = LegendRowH * 0.78f / math.max(1f, ph);
                DrawPlate(pick, new float2(cx + pw * s * 0.5f, cy), pw * s, ph * s, false);
                LegendName(pick, out int nf, out int nn);
                float tw = PosterText.Measure(ref Font, m_Faces, PosterText.WeightBold, ref Text, nf, nn, LegendPx, 0f, out _);
                float tx = cx + pw * s + L.GapPx * 1.5f;
                DrawRange(nf, nn, PosterText.WeightBold, LegendPx, 0f, new float2(tx + tw * 0.5f, cy), 0f, InkColor, 0f, 0f);
            }
        }

        /// <summary>The string slot of a placed elevation (Placed index = kind x 16 + the peak's ordinal).</summary>
        private int SpotSlotOf(int code)
        {
            int kind = code >> 4, sub = code & 15;
            return kind == PanoramaPasses.SpotSummit ? SummitSlot : kind == PanoramaPasses.SpotBase ? BaseSlot : kind == PanoramaPasses.SpotPeak ? PeakSlot + sub : LowSlot;
        }

        /// <summary>does a box (axis aligned) cross another trail's painted line (both ends visible and open)? An elevation never covers one (PT-18).</summary>
        private bool SpotOverTrail(float cx, float cy, float w, float h)
        {
            const int Shown = PanoramaPasses.FlagVisible | PanoramaPasses.FlagOpen;
            float2 c = new float2(cx, cy);
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineTrail)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                    if ((LineFlags(at, i) & Shown) == Shown && (LineFlags(at, i + 1) & Shown) == Shown
                        && PosterRules.SegmentInBox(LinePt(at, i) - c, LinePt(at, i + 1) - c, w * 0.5f, h * 0.5f))
                        return true;
            }
            return false;
        }

        /// <summary>the elevations, placed before every name. The summit and the secondary peaks take an above-only
        /// fan (straight above the point, then a quarter and a half label width to either side, rings 1-4), the base and the lowest point the same
        /// fan below. The point's own station never blocks its label (its mark stays inside the label, split bit 1); a label two rings or more
        /// away gets a thin tick to the point. Only when every fan spot fails, the older ring order (the other side, right, left, the corners)
        /// is the last resort. No elevation label covers another trail's line.</summary>
        private void PlaceSpots()
        {
            int peaks = 0;
            for (int i = 0; i + 4 < Spots.Count; i += 5)
            {
                if (Spots.Get(i + 4) < 0.5f)
                    continue;
                int kind = (int)Spots.Get(i);
                int code = kind * 16 + (kind == PanoramaPasses.SpotPeak ? math.min(peaks++, PanoramaPasses.PeakSlots - 1) : 0);
                int slot = SpotSlotOf(code);
                if (Count(slot) == 0)
                    continue;
                float x = Spots.Get(i + 1) * W / TrailMapRules.MapUnits, y = Spots.Get(i + 2) * PaintH / TrailMapRules.MapUnits;
                int inline_ = AtLiftEnd(x, y) ? 1 : 0;
                float tw = Width(slot, PosterText.WeightBold, L.SpotPx, 0f);
                float w = tw + 2f * L.PadPx + inline_ * (SpotMarkPx * 2f + L.GapPx), h = L.SpotPx * 1.2f + L.PadPx;
                bool above = kind == PanoramaPasses.SpotSummit || kind == PanoramaPasses.SpotPeak;
                m_ExX = x;
                m_ExY = y;
                m_ExR = L.NamePx * StationShare + SpotMarkPx;
                bool done = false;
                // the fan: clean (off the lift lines) over four rings, then anywhere over two
                for (int pass = 0; pass < 2 && !done; pass++)
                    for (int ring = 1; ring <= (pass == 0 ? 4 : 2) && !done; ring++)
                    {
                        float gapY = ring * (h * 0.5f + L.SpotPx * 0.7f) * (above ? -1f : 1f);
                        for (int c = 0; c < 5 && !done; c++)
                        {
                            float dx = c == 0 ? 0f : (c % 2 == 1 ? -1f : 1f) * (c <= 2 ? 0.25f : 0.5f) * w;
                            done = TryPut(KindSpot, code, x + dx, y + gapY, w, h, 0f, tw, pass == 0, inline_ | (ring << 1), ring >= 2 ? x : -1f, ring >= 2 ? y : -1f);
                        }
                    }
                m_ExR = 0f;
                // the last resort: today's ring order (the other side, right, left, the corners), nearer first; a roof only in its last pass
                for (int pass = 0; pass < 2 && !done; pass++)
                    for (int ring = 1; ring <= (pass == 0 ? 3 : 2) && !done; ring++)
                    {
                        m_SpotRoofOk = pass == 1;
                        float gapY = ring * (h * 0.5f + L.SpotPx * 0.55f), gapX = ring * (w * 0.5f + L.SpotPx * 0.7f);
                        float first = above ? -gapY : gapY;
                        for (int c = 0; c < 8 && !done; c++)
                        {
                            float dx = c == 2 ? gapX : c == 3 ? -gapX : c >= 4 ? (c % 2 == 0 ? gapX : -gapX) : 0f;
                            float dy = c == 0 ? first : c == 1 ? -first : c < 4 ? 0f : (c < 6 ? first : -first);
                            done = TryPut(KindSpot, code, x + dx, y + dy, w, h, 0f, tw, pass == 0, inline_ | (ring << 1), ring >= 2 ? x : -1f, ring >= 2 ? y : -1f);
                        }
                    }
            }
            m_ExR = 0f;
            m_SpotRoofOk = false;
        }

        // ---- the place badges -----------------------------------------------------------------------------------------------------------

        /// <summary>The badge side (px): Pictos.PictoShare name heights, at least Pictos.MinPx.</summary>
        private float PictoPx => Pictos.PxOf(L.NamePx);

        /// <summary>the place rows, merged within Pictos.MergeShare badge sides, in priority order; building rows and P badges
        /// each to their poster cap. A row takes the first free spot of the rings around its anchor (above, above-left, above-right, left, right,
        /// then beside and under its painted cluster, ClusterOf): off every name, station, elevation and reserved box, off every visible trail and
        /// lift line and every painted roof. The first pass takes only spots with no visible line between the row and its
        /// place's body (BodyOf: the painted building under the anchor), so a row never reads as the far side's; only when none is free, the
        /// second pass takes any spot. A row with a line between it and its place's body, or farther than Pictos.LeaderShare sides from the
        /// cluster, gets a leader from the anchor (crossing at most one trail line and no name). A row with no spot is dropped.</summary>
        private void PlaceBadges()
        {
            int rowsPlaced = 0, lotsPlaced = 0, dropped = 0;
            Rows.Clear();
            if (Places.Count >= Pictos.OvStride && Glyphs.Count > 1)
            {
                float s = PictoPx, sx = W / (float)TrailMapRules.MapUnits, sy = PaintH / (float)TrailMapRules.MapUnits;
                Pictos.MergeRows(ref Places, sx, sy, Pictos.MergeShare * s, ref Rows, ref RowScratch);
                int m = Rows.Count / Pictos.RowStride;
                for (int ri = 0; ri < m; ri++)
                {
                    int o = ri * Pictos.RowStride, facts = (int)Rows.Get(o + 2);
                    bool lot = (facts & Pictos.FactParking) != 0;
                    if (lot ? lotsPlaced >= Pictos.PosterLots : rowsPlaced >= Pictos.PosterRows)
                        continue;
                    int n = Pictos.GlyphMask(facts, out int mask);
                    if (n == 0)
                        continue;
                    float2 a = new float2(Rows.Get(o) * sx, Rows.Get(o + 1) * sy), size = Pictos.RowSize(n, s);
                    bool lotRow = (int)Rows.Get(o + 5) == Pictos.KindParking;
                    float4 own = BodyOf(a, lotRow), box = ClusterOf(a, own, lotRow, Pictos.MergeShare * s);
                    float2 body = new float2((own.x + own.z) * 0.5f, (own.y + own.w) * 0.5f);
                    bool done = false;
                    m_BadgeRoadsOk = lot;   // a P badge sits by its lot, often on the road; a building row keeps off the road names' lines
                    // a lot row whose lot is painted sits on the patch's middle (the anchor), no leader
                    m_HasOwnLot = lotRow && LotAt(a, out m_OwnLot, out _);
                    if (m_HasOwnLot)
                        done = TryPut(KindBadge, ri, a.x, a.y, size.x, size.y, 0f, n, true, mask);
                    for (int pass = 0; pass < 2 && !done; pass++)
                        for (int ring = 1; ring <= Pictos.Rings && !done; ring++)
                        {
                            float gap = s * (Pictos.OffsetShare + (ring - 1) * Pictos.RingShare), up = a.y - gap - size.y * 0.5f, side = s * 0.3f;
                            for (int c = 0; c < 10 && !done; c++)
                            {
                                // 0-4 around the anchor (above, above-left, above-right, left, right); 5-7 beside the place's painted cluster and under it;
                                // 8-9 beside the cluster at its middle (a tall cluster: a base lodge under its station)
                                float cx = c == 0 || c == 7 ? a.x : c == 1 ? a.x - size.x * 0.5f - side : c == 2 ? a.x + size.x * 0.5f + side
                                    : c == 3 ? a.x - gap - size.x * 0.5f : c == 4 ? a.x + gap + size.x * 0.5f : c == 5 || c == 8 ? box.x - gap - size.x * 0.5f : box.z + gap + size.x * 0.5f;
                                float cy = c < 3 ? up : c < 5 ? a.y - size.y * 0.5f : c < 7 ? body.y : c == 7 ? box.w + gap + size.y * 0.5f : (box.y + box.w) * 0.5f;
                                done = TryBadgeAt(ri, a, body, box, cx, cy, size, n, mask, s, pass == 0, Pictos.LeaderMaxShare * s);
                            }
                        }
                    m_HasOwnLot = false;
                    // the base row moves before it drops: under, beside or over the base label (the area's base elevation,
                    // PlaceSpots placed it first), then farther rings around its anchor; every such spot reads through its leader.
                    // The fallback keeps the lot and roof obstacles (TryPut) but not the leader length cap (LeaderMaxShare): the far rings are
                    // the base row's last resort before a drop
                    if (!done && !lot && (int)Rows.Get(o + 7) == Pictos.RankBase)
                    {
                        done = BaseFallback(ri, a, body, box, size, n, mask, s);
                        if (!done)
                        {
                            // only now may the base row sit on a named road's line (it keeps off them until then)
                            m_BadgeRoadsOk = true;
                            done = BaseFallback(ri, a, body, box, size, n, mask, s);
                            m_BadgeRoadsOk = false;
                        }
                        if (done)
                            Out.Set(OutBaseFallback, 1);
                    }
                    else if (!done && !lot)
                        done = FarRings(ri, a, body, box, size, n, mask, s, Pictos.Rings + 1, Pictos.Rings + 3);   // a lodge row moves before it drops
                    m_BadgeRoadsOk = false;
                    if (!done)
                        dropped++;
                    else if (lot)
                        lotsPlaced++;
                    else
                        rowsPlaced++;
                }
            }
            Out.Set(7, rowsPlaced);
            Out.Set(8, dropped);
            Out.Set(9, lotsPlaced);
            int drawn = 0;
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
                if ((int)Placed.Get(k) == KindBadge)
                    drawn |= (int)Placed.Get(k + 8);
            Out.Set(OutDrawnMask, drawn);
        }

        /// <summary>One badge row spot (PlaceBadges' rule): on the first pass only a spot with no visible line between the row and its place's
        /// body; a row with a line between, or farther than Pictos.LeaderShare sides from the cluster, takes a leader that crosses no name and at
        /// most LeaderMaxCross trail lines and is at most <paramref name="maxLead"/> px long.</summary>
        private bool TryBadgeAt(int ri, float2 a, float2 body, float4 box, float cx, float cy, float2 size, int n, int mask, float s, bool sideOnly, float maxLead = float.MaxValue)
        {
            float2 e = new float2(math.clamp(a.x, cx - size.x * 0.5f, cx + size.x * 0.5f), math.clamp(a.y, cy - size.y * 0.5f, cy + size.y * 0.5f));
            float2 eb = new float2(math.clamp(body.x, cx - size.x * 0.5f, cx + size.x * 0.5f), math.clamp(body.y, cy - size.y * 0.5f, cy + size.y * 0.5f));
            bool across = LineBetween(body, eb);
            if (sideOnly && across)
                return false;   // PB-side: the first pass keeps the row on its place's side of every line
            float2 near = new float2(math.clamp(e.x, box.x, box.z), math.clamp(e.y, box.y, box.w));
            bool lead = math.distance(near, e) > Pictos.LeaderShare * s || across;   // across: a line between the row and its place's body
            if (lead && (!LeaderOk(-1, a, e) || VisibleCrossings(a, e) > LeaderMaxCross || math.distance(a, e) > maxLead || CrossesLeader(a, e)))
                return false;   // the ring spots cap a leader at Pictos.LeaderMaxShare sides; the base fallback does not
            if (!m_BadgeRoadsOk && BoxOnRoads(cx, cy, size.x, size.y))
                return false;   // a badge row keeps off the named roads' lines
            return TryPut(KindBadge, ri, cx, cy, size.x, size.y, 0f, n, true, mask, lead ? a.x : -1f, lead ? a.y : -1f);
        }

        /// <summary>the base row's spots after
        /// the rings. First beside the placed base label (under it, then left, right, above; the label marks the base, so the row reads as the
        /// base's), then the rings BaseFarRings out from the anchor in eight directions. Each spot keeps PB-badge's rules (TryPut) and the
        /// leader's (no name crossed, at most one trail line); each reads through a leader from the anchor unless it touches the cluster.</summary>
        private bool BaseFallback(int ri, float2 a, float2 body, float4 box, float2 size, int n, int mask, float s)
        {
            float gap = s * Pictos.OffsetShare;
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                if ((int)Placed.Get(k) != KindSpot || ((int)Placed.Get(k + 1) >> 4) != PanoramaPasses.SpotBase)
                    continue;
                float lx = Placed.Get(k + 2), ly = Placed.Get(k + 3), lw = Placed.Get(k + 4), lh = Placed.Get(k + 5);
                for (int c = 0; c < 4; c++)
                {
                    float cx = c == 0 || c == 3 ? lx : c == 1 ? lx - lw * 0.5f - gap - size.x * 0.5f : lx + lw * 0.5f + gap + size.x * 0.5f;
                    float cy = c == 0 ? ly + lh * 0.5f + gap + size.y * 0.5f : c == 3 ? ly - lh * 0.5f - gap - size.y * 0.5f : ly;
                    if (TryBadgeAt(ri, a, body, box, cx, cy, size, n, mask, s, false))
                        return true;
                }
            }
            return FarRings(ri, a, body, box, size, n, mask, s, Pictos.Rings + 1, BaseFarRings);
        }

        /// <summary>The rings ring0..ring1 out from the anchor in eight directions (under, left, right, over, then the corners), each spot with
        /// PB-badge's rules and a leader from the anchor unless it touches the cluster (BaseFallback's far rings, and any lodge row's last try).</summary>
        private bool FarRings(int ri, float2 a, float2 body, float4 box, float2 size, int n, int mask, float s, int ring0, int ring1)
        {
            for (int ring = ring0; ring <= ring1; ring++)
            {
                float g = s * (Pictos.OffsetShare + (ring - 1) * Pictos.RingShare);
                for (int c = 0; c < 8; c++)
                {
                    float dx = c == 1 || c == 4 || c == 6 ? -1f : c == 2 || c == 5 || c == 7 ? 1f : 0f;
                    float dy = c == 0 || c == 6 || c == 7 ? 1f : c == 3 || c == 4 || c == 5 ? -1f : 0f;
                    float cx = a.x + dx * (g + size.x * 0.5f), cy = a.y + dy * (g + size.y * 0.5f);
                    if (TryBadgeAt(ri, a, body, box, cx, cy, size, n, mask, s, false))
                        return true;
                }
            }
            return false;
        }

        /// <summary>a badge row keeps off the named roads' lines (a row on a road covers the road's name);
        /// only the base row's very last tries may take one.</summary>
        private bool m_BadgeRoadsOk;

        /// <summary>does a leader a - b cross a leader already drawn (a trail callout's or another badge row's)?</summary>
        private bool CrossesLeader(float2 a, float2 b)
        {
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                int kind = (int)Placed.Get(k);
                if ((kind != KindTrail && kind != KindBadge && kind != KindSpot) || Placed.Get(k + 9) < 0f)
                    continue;
                float2 p = new float2(Placed.Get(k + 9), Placed.Get(k + 10)), c = new float2(Placed.Get(k + 2), Placed.Get(k + 3));
                float w = Placed.Get(k + 4), h = Placed.Get(k + 5);
                float2 q = new float2(math.clamp(p.x, c.x - w * 0.5f, c.x + w * 0.5f), math.clamp(p.y, c.y - h * 0.5f, c.y + h * 0.5f));
                if (SegsCross(a, b, p, q))
                    return true;
            }
            return false;
        }

        /// <summary>the visible trail lines a badge leader a - b crosses, open or closed (LeaderOk counts the open ones only: a closed
        /// trail is still painted, and PB-badge counts every visible line). A line counts once, however many of its segments meet the leader (a
        /// vertex on the leader). The leader is taken 2 px longer at each end, so a line through the anchor itself counts.</summary>
        private int VisibleCrossings(float2 a, float2 b)
        {
            float2 d = math.normalizesafe(b - a) * 2f;
            a -= d;
            b += d;
            int cross = 0;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineTrail)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                    if ((LineFlags(at, i) & PanoramaPasses.FlagVisible) != 0 && (LineFlags(at, i + 1) & PanoramaPasses.FlagVisible) != 0
                        && SegsCross(a, b, LinePt(at, i), LinePt(at, i + 1)))
                    {
                        cross++;
                        break;
                    }
            }
            return cross;
        }

        /// <summary>a place's visible body as a box (px): the visible painted building box (LineBox) under the anchor (the
        /// anchor within its x span, between its top less a few px and its bottom; the nearest in x wins). A lot, or an anchor on no box: the
        /// anchor itself (an empty box). Twin of the PB-side gate's BodyOf (tests/PanoramaBatch/Places.cs).</summary>
        public float4 BodyOf(float2 a, bool lot)
        {
            float4 body = new float4(a, a);
            if (lot)
                return body;
            float best = float.MaxValue;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineBox || (int)Lines.Get(at + 1) < 0 || (int)Lines.Get(at + 2) < 4 || (LineFlags(at, 0) & PanoramaPasses.FlagVisible) == 0)
                    continue;   // a painted lot (index below 0) is no place's body
                float2 p = LinePt(at, 0), q = LinePt(at, 2), lo = math.min(p, q), hi = math.max(p, q);
                float dx = math.abs((lo.x + hi.x) * 0.5f - a.x);
                if (a.x >= lo.x - 2f && a.x <= hi.x + 2f && a.y >= lo.y - 4f && a.y <= hi.y + 2f && dx < best)
                {
                    best = dx;
                    body = new float4(lo, hi);
                }
            }
            return body;
        }

        /// <summary>the place's painted cluster (px): its own box (BodyOf) and every visible painted building box within
        /// <paramref name="radius"/> of the anchor (the rows merge members that close). A lot: its own (empty) box.</summary>
        public float4 ClusterOf(float2 a, float4 own, bool lot, float radius)
        {
            if (lot)
                return own;
            float4 c = own;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineBox || (int)Lines.Get(at + 1) < 0 || (int)Lines.Get(at + 2) < 4 || (LineFlags(at, 0) & PanoramaPasses.FlagVisible) == 0)
                    continue;   // a painted lot is no part of a place's painted cluster
                float2 p = LinePt(at, 0), q = LinePt(at, 2), lo = math.min(p, q), hi = math.max(p, q);
                if (math.distance(math.clamp(a, lo, hi), a) <= radius)
                    c = new float4(math.min(c.xy, lo), math.max(c.zw, hi));
            }
            return c;
        }

        /// <summary>does a flat badge box overlap a placed label's own box (turned by its angle)? The disc chain of TryPut misses a
        /// box's corners (it can touch an elevation's corner, PB-badge). Names along a path keep their disc chains.</summary>
        private bool BoxOnPlaced(float cx, float cy, float w, float h)
        {
            float2 c0 = new float2(cx, cy), h0 = new float2(w, h) * 0.5f;
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                int kind = (int)Placed.Get(k);
                if (kind == KindTrailPath || kind == KindRoad)
                    continue;
                float2 c1 = new float2(Placed.Get(k + 2), Placed.Get(k + 3)), h1 = new float2(Placed.Get(k + 4), Placed.Get(k + 5)) * 0.5f;
                float ang = math.radians(Placed.Get(k + 6));
                float2 u = new float2(math.cos(ang), math.sin(ang)), v = new float2(-u.y, u.x), d = c1 - c0;
                // separating axes: the badge box's x and y, the label's u and v
                if (math.abs(d.x) >= h0.x + h1.x * math.abs(u.x) + h1.y * math.abs(v.x)) continue;
                if (math.abs(d.y) >= h0.y + h1.x * math.abs(u.y) + h1.y * math.abs(v.y)) continue;
                if (math.abs(math.dot(d, u)) >= h1.x + h0.x * math.abs(u.x) + h0.y * math.abs(u.y)) continue;
                if (math.abs(math.dot(d, v)) >= h1.y + h0.x * math.abs(v.x) + h0.y * math.abs(v.y)) continue;
                return true;
            }
            return false;
        }

        /// <summary>A placed badge row: its leader, then each badge left to right.</summary>
        private void PaintBadgeRow(int k)
        {
            float2 c = new float2(Placed.Get(k + 2), Placed.Get(k + 3));
            float w = Placed.Get(k + 4), h = Placed.Get(k + 5), ax = Placed.Get(k + 9), ay = Placed.Get(k + 10);
            int mask = (int)Placed.Get(k + 8);
            float s = PictoPx, kl = math.max(1f, s * Pictos.KeylineShare);
            if (ax >= 0f)
                DrawLeader(new float2(ax, ay), new float2(math.clamp(ax, c.x - w * 0.5f, c.x + w * 0.5f), math.clamp(ay, c.y - h * 0.5f, c.y + h * 0.5f)));
            float x = c.x - w * 0.5f + kl, y = c.y - h * 0.5f + kl;
            for (int id = 0; id < Pictos.Count; id++)
                if ((mask & (1 << id)) != 0)
                {
                    DrawBadge(id, x, y, s);
                    x += s * (1f + Pictos.GapShare);
                }
        }

        /// <summary>One badge, its top-left corner at x, y, side s (px): the paper keyline, the rounded badge, the white glyph, its cuts.</summary>
        private void DrawBadge(int id, float x, float y, float s)
        {
            if (Glyphs.Count < 2 || s < 2f)
                return;
            float k = math.max(1f, s * Pictos.KeylineShare), r = s * Pictos.CornerShare;
            float3 bg = Pictos.BgColor(Pictos.BgOf(id));
            Segs.Clear();
            Pictos.RoundRect(ref Segs, x - k, y - k, s + 2f * k, s + 2f * k, r + k);
            FillShapeAlpha(x - k, y - k, x + s + k, y + s + k, Pictos.Keyline, 1f);
            Segs.Clear();
            Pictos.RoundRect(ref Segs, x, y, s, s, r);
            FillShapeAlpha(x, y, x + s, y + s, bg, 1f);
            float g = s * Pictos.GlyphShare, o = (s - g) * 0.5f;
            Segs.Clear();
            Pictos.GlyphSegs(ref Glyphs, ref Segs, id, x + o, y + o, g, false);
            FillShapeAlpha(x, y, x + s, y + s, Pictos.Glyph, 1f);
            Segs.Clear();
            Pictos.GlyphSegs(ref Glyphs, ref Segs, id, x + o, y + o, g, true);
            if (Segs.Count > 0)
                FillShapeAlpha(x, y, x + s, y + s, bg, 1f);
        }

        private bool AnyVisible(int at)
        {
            int n = (int)Lines.Get(at + 2);
            for (int i = 0; i < n; i++)
                if ((LineFlags(at, i) & PanoramaPasses.FlagVisible) != 0)
                    return true;
            return false;
        }

        // ---- names on a path, road names, highway tags ----------------------------------------------------------------------------------

        /// <summary>A walk over a line window in one number (a placed record's markRight): its first and last points and its direction.</summary>
        public static int PathCode(int first, int last, bool reverse) => (first + last * 4096 + 1) * (reverse ? -1 : 1);

        private static void PathOf(float code, out int first, out int last, out bool reverse)
        {
            int c = (int)math.abs(code) - 1;
            first = c % 4096;
            last = c / 4096;
            reverse = code < 0f;
        }

        /// <summary>The point at distance <paramref name="t"/> (px) along a walk over points first..last of the line at <paramref name="at"/>
        /// (from the last point when <paramref name="reverse"/>); <paramref name="total"/> is the window's length.</summary>
        private float2 WalkPt(int at, int first, int last, bool reverse, float total, float t)
        {
            t = math.clamp(t, 0f, total);
            return ArcPoint(at, first, last, reverse ? total - t : t);
        }

        /// <summary>The walk's direction at t, smoothed over t - span .. t + span.</summary>
        private float2 WalkDir(int at, int first, int last, bool reverse, float total, float t, float span)
        {
            float2 d = WalkPt(at, first, last, reverse, total, t + span) - WalkPt(at, first, last, reverse, total, t - span);
            float len = math.length(d);
            return len > 1e-4f ? d / len : new float2(1f, 0f);
        }

        private static float TurnDeg(float2 a, float2 b) => math.degrees(math.acos(math.clamp(math.dot(a, b), -1f, 1f)));

        /// <summary>A placed name on a path (KindRoad, KindTrailPath), for the gates: the point of the text's middle line at
        /// <paramref name="t"/> px from the text's start (negative: before it, where a trail's mark sits) and the walk's direction there.</summary>
        public float2 PathPoint(int k, float t, out float2 dir)
        {
            int at = (int)Placed.Get(k + 9);
            PathOf(Placed.Get(k + 11), out int first, out int last, out bool rev);
            float total = ArcLen(at, first, last), s = Placed.Get(k + 10) + t;
            dir = WalkDir(at, first, last, rev, total, s, L.NamePx * 0.6f);
            return WalkPt(at, first, last, rev, total, s) + new float2(-dir.y, dir.x) * Placed.Get(k + 8);
        }

        /// <summary>Is a point within r of a visible open trail line (other than the line at <paramref name="skipAt"/>) or a visible lift line?</summary>
        private bool NearLines(float2 p, float r, int skipAt)
        {
            const int Shown = PanoramaPasses.FlagVisible | PanoramaPasses.FlagOpen;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                int kind = (int)Lines.Get(at);
                if ((kind != PanoramaPasses.LineTrail && kind != PanoramaPasses.LineLift) || at == skipAt)
                    continue;
                int need = kind == PanoramaPasses.LineTrail ? Shown : PanoramaPasses.FlagVisible, n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                    if ((LineFlags(at, i) & need) == need && (LineFlags(at, i + 1) & need) == need && SegDist(p, LinePt(at, i), LinePt(at, i + 1)) < r)
                        return true;
            }
            return false;
        }

        /// <summary>The distance from a point to the shown trail lines of a trail (<paramref name="own"/>) or of every other trail.</summary>
        private float TrailDist(float2 p, int index, bool own)
        {
            const int Shown = PanoramaPasses.FlagVisible | PanoramaPasses.FlagOpen;
            float best = float.MaxValue;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineTrail || ((int)Lines.Get(at + 1) == index) != own)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int i = 0; i + 1 < n; i++)
                    if ((LineFlags(at, i) & Shown) == Shown && (LineFlags(at, i + 1) & Shown) == Shown)
                        best = math.min(best, SegDist(p, LinePt(at, i), LinePt(at, i + 1)));
            }
            return best;
        }

        /// <summary>Tries a name along window first..last (lenW px long) of the line at <paramref name="at"/>: a span of lead + textW px (the lead
        /// holds a trail's mark) at the shares of the window, walked so the text reads left to right, its middle line off px beside the line
        /// (above first). Every spot each half height along the span is free (Free), off every other trail line, every lift line and the roofs; the
        /// line turns at most PathStepTurn between two spots and PathTotalTurn over the span; the chord is at most PathMaxAngle steep; a trail's
        /// mark is nearer its own line than any other trail's.</summary>
        private bool PathPut(int kind, int index, int at, int first, int last, float lenW, float textW, float lead, float h, float off)
        {
            float span = lead + textW, r = h * 0.5f, smooth = h * 0.6f;
            if (span <= 0f || lenW < span + h)
                return false;
            int steps = math.max(2, (int)math.ceil(span / r));
            for (int s = 0; s < TrailShareCount; s++)
            {
                float mid = math.clamp(lenW * TrailShare(s), span * 0.5f + r, lenW - span * 0.5f - r);
                float2 pa = ArcPoint(at, first, last, mid - span * 0.5f), pb = ArcPoint(at, first, last, mid + span * 0.5f);
                bool rev = pb.x < pa.x;
                float2 chord = rev ? pa - pb : pb - pa;
                float cang = math.degrees(math.atan2(chord.y, chord.x));
                if (math.abs(cang) > PathMaxAngle || math.lengthsq(chord) < span * span * 0.36f)
                    continue;
                float s0 = (rev ? lenW - mid : mid) - span * 0.5f;
                bool bent = false;
                float2 d0 = WalkDir(at, first, last, rev, lenW, s0, smooth), dp = d0;
                for (int i = 1; i <= steps && !bent; i++)
                {
                    float2 d = WalkDir(at, first, last, rev, lenW, s0 + span * i / steps, smooth);
                    bent = TurnDeg(dp, d) > PathStepTurn || TurnDeg(d0, d) > PathTotalTurn;
                    dp = d;
                }
                if (bent)
                    continue;
                for (int side = 0; side < 2; side++)
                {
                    // the walk reads left to right, so its right-hand normal points down: above the line first
                    float o = side == 0 ? -off : off;
                    bool clear = true;
                    for (int i = 0; i <= steps && clear; i++)
                    {
                        float t = s0 + span * i / steps;
                        float2 d = WalkDir(at, first, last, rev, lenW, t, smooth);
                        float2 p = WalkPt(at, first, last, rev, lenW, t) + new float2(-d.y, d.x) * o;
                        // off the names, the other lines and the village's roofs (LineBox)
                        clear = Free(p.x, p.y, r) && !NearLines(p, r * 0.9f, kind == KindTrailPath ? at : -1) && !BoxOnBuildings(p.x, p.y, r * 1.6f, r * 1.6f)
                            && !(kind == KindRoad && InCluster(p.x, p.y, r, r));   // no road name in the base village but the access road's
                    }
                    if (clear && kind == KindTrailPath && lead > 0f)
                    {
                        float t = s0 + (lead - L.GapPx) * 0.5f;
                        float2 d = WalkDir(at, first, last, rev, lenW, t, smooth);
                        float2 m = WalkPt(at, first, last, rev, lenW, t) + new float2(-d.y, d.x) * o;
                        clear = TrailDist(m, index, true) <= TrailDist(m, index, false);
                    }
                    if (!clear)
                        continue;
                    for (int i = 0; i <= steps; i++)
                    {
                        float t = s0 + span * i / steps;
                        float2 d = WalkDir(at, first, last, rev, lenW, t, smooth);
                        float2 p = WalkPt(at, first, last, rev, lenW, t) + new float2(-d.y, d.x) * o;
                        Discs.Add(p.x);
                        Discs.Add(p.y);
                        Discs.Add(r);
                    }
                    float2 dm = WalkDir(at, first, last, rev, lenW, s0 + span * 0.5f, smooth);
                    float2 c = WalkPt(at, first, last, rev, lenW, s0 + span * 0.5f) + new float2(-dm.y, dm.x) * o;
                    Placed.Add(kind);
                    Placed.Add(index);
                    Placed.Add(c.x);
                    Placed.Add(c.y);
                    Placed.Add(span);
                    Placed.Add(h);
                    Placed.Add(cang);
                    Placed.Add(textW);
                    Placed.Add(o);
                    Placed.Add(at);
                    Placed.Add(s0 + lead);
                    Placed.Add(PathCode(first, last, rev));
                    return true;
                }
            }
            return false;
        }

        /// <summary>A trail name set along its own line (the longest open windows first, off the lifts), the mark before the text.</summary>
        private bool TrailAlong(int at, int index)
        {
            if ((int)Lines.Get(at + 2) < 2 || Count(TrailSlot + index) == 0)
                return false;
            int shape = index * 4 < Marks.Count ? (int)Marks.Get(index * 4) : PosterRules.MarkNone;
            float tw = Width(TrailSlot + index, PosterText.WeightBold, L.NamePx, 0f);
            float lead = shape != PosterRules.MarkNone ? PosterRules.MarkWidth(shape, L.MarkPx) + L.GapPx : 0f;
            float h = L.NamePx * 1.2f + L.PadPx, off = h * 0.5f + L.PadPx * 0.5f;
            CollectWindows(at);
            for (int win = 0; win < 4; win++)
            {
                int wk = NextWindow();
                if (wk < 0 || Wins.Get(wk + 2) < tw + lead + h)
                    break;
                int first = (int)Wins.Get(wk), last = (int)Wins.Get(wk + 1);
                float lenW = Wins.Get(wk + 2);
                Wins.Set(wk + 2, -1f);
                if (PathPut(KindTrailPath, index, at, first, last, lenW, tw, lead, h, off))
                    return true;
            }
            return false;
        }

        /// <summary>The road lettering's tracking (em): the sketch's wide spacing for option C, a little for a hand face.</summary>
        private float RoadTrack => m_Faces.Hand.Ok != 0 ? 0.02f : PanoramaRoads.SketchTrackEm;

        /// <summary>the road names, few (the painted map's rule, PanoramaRoads.NamesPoster): in PanoramaRoads.RankNames order (the access
        /// road, then a highway, then the major roads, each class by its visible length), one access name, at most TagsMax highway tags, at most
        /// NamesPoster - 1 names besides the access road's (an access name that finds no spot frees no slot). A highway's name in a tag on the
        /// road (off the roofs), any other road's name along it. No name but the access road's touches the base village cluster (PanoramaRoads.BaseCluster).
        /// A tried road no spot takes is dropped and counted (Out[5]); a road past a cap is not tried.</summary>
        private void PlaceRoads()
        {
            m_HasCluster = BaseClusterPx(out m_Cluster);
            PanoramaRoads.RankNames(ref Lines, W / (float)TrailMapRules.MapUnits, PaintH / (float)TrailMapRules.MapUnits, ref Order);
            int placed = 0, tags = 0, access = 0, dropped = 0;
            for (int k = 0; k + 1 < Order.Count && placed - access < PanoramaRoads.NamesPoster - 1; k += 2)
            {
                int index = (int)Order.Get(k), kind = PanoramaRoads.LineKind(index), slot = RoadSlot + PanoramaRoads.LineName(index);
                if (kind == PanoramaRoads.KindHighway && tags >= PanoramaRoads.TagsMax || kind == PanoramaRoads.KindAccess && access >= 1)
                    continue;
                if (Count(slot) == 0 || !(Order.Get(k + 1) > 0f))
                    continue;
                m_RoadKind = kind;
                bool ok = false;
                for (int at = 0; at + 2 < Lines.Count && !ok; at += 3 + 3 * (int)Lines.Get(at + 2))
                {
                    if ((int)Lines.Get(at) != PanoramaPasses.LineRoad || (int)Lines.Get(at + 1) != index || !AnyVisible(at))
                        continue;
                    ok = kind == PanoramaRoads.KindHighway ? RoadTag(at, index, slot) : RoadAlong(at, index, slot);
                }
                // the access road too short for its name along it: the name straight beside the road
                for (int at = 0; at + 2 < Lines.Count && !ok && kind == PanoramaRoads.KindAccess; at += 3 + 3 * (int)Lines.Get(at + 2))
                {
                    if ((int)Lines.Get(at) != PanoramaPasses.LineRoad || (int)Lines.Get(at + 1) != index || !AnyVisible(at))
                        continue;
                    ok = RoadPlain(at, index, slot);
                }
                if (!ok)
                {
                    dropped++;
                    continue;
                }
                placed++;
                if (kind == PanoramaRoads.KindHighway)
                    tags++;
                if (kind == PanoramaRoads.KindAccess)
                    access++;
            }
            Out.Set(4, placed);
            Out.Set(5, dropped);
        }

        /// <summary>the base village cluster in px (PanoramaRoads.BaseCluster around the base spot); false without one.</summary>
        private bool BaseClusterPx(out float4 box)
        {
            box = default;
            for (int i = 0; i + 4 < Spots.Count; i += 5)
            {
                if ((int)Spots.Get(i) != PanoramaPasses.SpotBase)
                    continue;
                if (!PanoramaRoads.BaseCluster(ref Lines, new float2(Spots.Get(i + 1), Spots.Get(i + 2)), out float4 u))
                    return false;
                float sx = W / (float)TrailMapRules.MapUnits, sy = PaintH / (float)TrailMapRules.MapUnits;
                box = new float4(u.x * sx, u.y * sy, u.z * sx, u.w * sy);
                return true;
            }
            return false;
        }

        /// <summary>does a box of half extents (hw, hh) at (cx, cy) touch the base village cluster? Only a name of the road being placed
        /// (m_RoadKind) other than the access road is kept off it.</summary>
        private bool InCluster(float cx, float cy, float hw, float hh) =>
            m_HasCluster && m_RoadKind != PanoramaRoads.KindAccess
            && cx + hw > m_Cluster.x && cx - hw < m_Cluster.z && cy + hh > m_Cluster.y && cy - hh < m_Cluster.w;

        /// <summary>the base village cluster (px) and the kind of the road whose name is being placed.</summary>
        private float4 m_Cluster;
        private bool m_HasCluster;
        private int m_RoadKind;

        private bool RoadAlong(int at, int index, int slot)
        {
            float tw = Width(slot, PosterText.WeightHand, L.RoadPx, RoadTrack);
            float h = L.RoadPx * 1.25f, off = h * 0.5f + L.RoadPx * 0.15f;
            CollectWindows(at, PanoramaPasses.FlagVisible);
            for (int win = 0; win < 4; win++)
            {
                int wk = NextWindow();
                if (wk < 0 || Wins.Get(wk + 2) < tw + h)
                    break;
                int first = (int)Wins.Get(wk), last = (int)Wins.Get(wk + 1);
                float lenW = Wins.Get(wk + 2);
                Wins.Set(wk + 2, -1f);
                if (PathPut(KindRoad, index, at, first, last, lenW, tw, 0f, h, off))
                    return true;
            }
            return false;
        }

        /// <summary>The highway's tag box: the name in a dark box centered on a visible point of the road, the middle of the road first.</summary>
        private bool RoadTag(int at, int index, int slot)
        {
            float tw = Width(slot, PosterText.WeightBold, L.TagPx, TagTrack);
            float w = tw + L.TagPx * 0.9f, h = L.TagPx * 1.45f;
            int n = (int)Lines.Get(at + 2);
            for (int o = 0; o <= n; o++)
                for (int sgn = 0; sgn < 2; sgn++)
                {
                    int j = (n - 1) / 2 + (sgn == 0 ? o / 2 : -(o / 2) - 1);
                    if (j < 0 || j >= n || (LineFlags(at, j) & PanoramaPasses.FlagVisible) == 0)
                        continue;
                    float2 p = LinePt(at, j);
                    // off the roofs and off the base village; on a clear run
                    if (InCluster(p.x, p.y, w * 0.5f, h * 0.5f) || BoxOnBuildings(p.x, p.y, w, h) || PanoramaRoads.ClearRun(ref Lines, at, j) < PanoramaRoads.TagRunU
                        || BoxOnRoads(p.x, p.y, w + h, h * 2f, index))   // a tag height clear of any other road (no tag at a junction)
                        continue;
                    if (TryPut(KindTag, index, p.x, p.y, w, h, 0f, tw, true))
                        return true;
                }
            return false;
        }

        private const float TagTrack = 0.03f;

        /// <summary>the access road's name straight and unboxed beside a visible point of its road (the
        /// middle first), on the side away from the base village (the cluster's middle, else the base spot) first, nearest the road first (up
        /// to PlainRings name heights out), then the village side: off the roofs and the lots, the trail, lift and road lines, the badges and
        /// every name.</summary>
        private bool RoadPlain(int at, int index, int slot)
        {
            float tw = Width(slot, PosterText.WeightHand, L.RoadPx, RoadTrack);
            float h = L.RoadPx * 1.25f, gap = L.RoadPx * 0.45f;
            float2 village = m_HasCluster ? new float2(m_Cluster.x + m_Cluster.z, m_Cluster.y + m_Cluster.w) * 0.5f : BaseSpotPx();
            int n = (int)Lines.Get(at + 2);
            for (int side = 0; side < 2; side++)
                for (int ring = 0; ring < PlainRings; ring++)
                    for (int o = 0; o <= n; o++)
                        for (int sgn = 0; sgn < 2; sgn++)
                        {
                            int j = (n - 1) / 2 + (sgn == 0 ? o / 2 : -(o / 2) - 1);
                            if (j < 0 || j >= n || (LineFlags(at, j) & PanoramaPasses.FlagVisible) == 0)
                                continue;
                            float2 p = LinePt(at, j), d = math.normalizesafe(LinePt(at, math.min(n - 1, j + 1)) - LinePt(at, math.max(0, j - 1)));
                            float2 nrm = new float2(-d.y, d.x);
                            if ((math.dot(nrm, p - village) < 0f) == (side == 0))
                                nrm = -nrm;
                            float off = math.abs(nrm.x) * tw * 0.5f + math.abs(nrm.y) * h * 0.5f + gap + ring * h * 0.75f;
                            // a short offset along the road too, up to PlainShifts steps of
                            // PlainShiftH name heights either way, the smallest first (a flat label beside a straight road finds the gap
                            // between two roofs a vertex apart)
                            for (int sh = 0; sh <= 2 * PlainShifts; sh++)
                            {
                                float steps = sh == 0 ? 0f : ((sh & 1) == 1 ? (sh + 1) / 2 : -(sh / 2));
                                float2 c = p + nrm * off + d * (steps * h * PlainShiftH);
                                if (BoxOnBuildings(c.x, c.y, tw, h) || BoxOnLines(c.x, c.y, tw, h) || BoxOnRoads(c.x, c.y, tw, h) || BoxOnPlaced(c.x, c.y, tw, h))
                                    continue;
                                if (TryPut(KindRoadPlain, index, c.x, c.y, tw, h, 0f, tw, true))
                                    return true;
                            }
                        }
            return false;
        }

        /// <summary>the access road's plain label tries this many steps along the road either way (RoadPlain), each PlainShiftH name heights.</summary>
        public const int PlainShifts = 3;
        public const float PlainShiftH = 1.5f;

        /// <summary>how far out the access road's plain label may sit (rings of 0.75 name heights past the road's edge).</summary>
        public const int PlainRings = 3;

        /// <summary>The base spot (px), else the painting's middle.</summary>
        private float2 BaseSpotPx()
        {
            for (int i = 0; i + 4 < Spots.Count; i += 5)
                if ((int)Spots.Get(i) == PanoramaPasses.SpotBase)
                    return new float2(Spots.Get(i + 1) * W / TrailMapRules.MapUnits, Spots.Get(i + 2) * PaintH / TrailMapRules.MapUnits);
            return new float2(W, PaintH) * 0.5f;
        }

        /// <summary>Sets a string glyph by glyph along a walk into Segs (canvas px): each glyph turned to the walk's direction at its middle, the
        /// text's middle line off px beside the line; <paramref name="jitter"/> 1 adds the sketch's turn and baseline shift (PanoramaRoads.Jitter).</summary>
        private void PathText(int slot, int weight, float px, float track, int at, int first, int last, bool rev, float total, float s, float off, float jitter, uint seed)
        {
            Segs.Clear();
            int f0 = First(slot), n = Count(slot), prevG = -1, prevBase = -1, miss = 0;
            float cap = PosterText.CapPx(m_Faces, weight, px), pen = s, smooth = px * 0.6f;
            for (int i = 0; i < n; i++)
            {
                int g = PosterText.Step(ref Font, m_Faces, weight, ref Text, f0 + i, px, track, ref prevG, ref prevBase, out FontFace face, out float kern, out float adv,
                    out float sc);
                if (g == PosterText.NoGlyph)
                {
                    miss++;
                    continue;
                }
                pen += kern;
                float gw = adv - track * px, tc = pen + gw * 0.5f;
                float2 d = WalkDir(at, first, last, rev, total, tc, smooth);
                float2 j = jitter * PanoramaRoads.Jitter(i, seed);
                float ang = math.degrees(math.atan2(d.y, d.x)) + j.x, a = math.radians(ang);
                float2 u = new float2(math.cos(a), math.sin(a)), dn = new float2(-u.y, u.x);
                float2 mid = WalkPt(at, first, last, rev, total, tc) + new float2(-d.y, d.x) * off;
                float2 origin = mid + dn * (cap * 0.5f + j.y * px) - u * (gw * 0.5f);
                PosterText.Outline(ref Font, face, g, PosterText.Turned(sc, origin, ang), ref Segs, ref Pts);
                pen += adv;
            }
            if (miss > 0)
                Out.Set(2, Out.Get(2) + miss);
        }

        /// <summary>Fills the shape now in Segs (canvas px) with a halo, as DrawRange does for a string.</summary>
        private void BlitSegs(float3 ink, float3 haloInk, float halo, float haloAlpha)
        {
            if (Segs.Count < 4)
                return;
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            for (int k = 0; k + 1 < Segs.Count; k += 2)
            {
                float2 p = new float2(Segs.Get(k), Segs.Get(k + 1));
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            int pad = (int)math.ceil(halo) + 2;
            int ix = (int)math.floor(lo.x) - pad, iy = (int)math.floor(lo.y) - pad;
            int lw = (int)math.ceil(hi.x) - ix + pad, lh = (int)math.ceil(hi.y) - iy + pad;
            if (lw <= 0 || lh <= 0 || lw * lh > 4000000)
                return;
            for (int k = 0; k + 3 < Segs.Count; k += 4)
            {
                Segs.Set(k, Segs.Get(k) - ix);
                Segs.Set(k + 1, Segs.Get(k + 1) - iy);
                Segs.Set(k + 2, Segs.Get(k + 2) - ix);
                Segs.Set(k + 3, Segs.Get(k + 3) - iy);
            }
            PosterText.Fill(ref Segs, ref Cov, lw, lh);
            if (halo > 0f)
                PosterText.Halo(ref Cov, ref Hal, lw, lh, halo);
            PosterText.Blit(ref Canvas, W, H, ref Cov, ref Hal, lw, lh, new float2(ix + lw * 0.5f, iy + lh * 0.5f), 0f, ink, haloInk, halo > 0f ? haloAlpha : 0f);
        }

        /// <summary>Paints a road name, a highway tag or a trail name along its line.</summary>
        private void PaintPathKind(int k)
        {
            int kind = (int)Placed.Get(k), index = (int)Placed.Get(k + 1);
            float2 c = new float2(Placed.Get(k + 2), Placed.Get(k + 3));
            float w = Placed.Get(k + 4), h = Placed.Get(k + 5);
            if (kind == KindTag)
            {
                float kl = math.max(1f, L.TagPx * 0.09f);
                Segs.Clear();
                PosterText.AddRect(ref Segs, c.x - w * 0.5f - kl, c.y - h * 0.5f - kl, c.x + w * 0.5f + kl, c.y + h * 0.5f + kl);
                FillShapeAlpha(c.x - w * 0.5f - kl, c.y - h * 0.5f - kl, c.x + w * 0.5f + kl, c.y + h * 0.5f + kl, PosterRules.TagInk, 1f);
                Segs.Clear();
                PosterText.AddRect(ref Segs, c.x - w * 0.5f, c.y - h * 0.5f, c.x + w * 0.5f, c.y + h * 0.5f);
                FillShapeAlpha(c.x - w * 0.5f, c.y - h * 0.5f, c.x + w * 0.5f, c.y + h * 0.5f, PosterRules.TagFill, 1f);
                DrawString(RoadSlot + PanoramaRoads.LineName(index), PosterText.WeightBold, L.TagPx, TagTrack, c, 0f, PosterRules.TagInk, 0f, 0f);
                return;
            }
            int at = (int)Placed.Get(k + 9);
            PathOf(Placed.Get(k + 11), out int first, out int last, out bool rev);
            float total = ArcLen(at, first, last), s = Placed.Get(k + 10), off = Placed.Get(k + 8);
            if (kind == KindRoad)
            {
                bool hand = m_Faces.Hand.Ok != 0;
                PathText(RoadSlot + PanoramaRoads.LineName(index), PosterText.WeightHand, L.RoadPx, RoadTrack, at, first, last, rev, total, s, off, hand ? 0f : 1f,
                    (uint)index);
                BlitSegs(PosterRules.RoadInk, PosterRules.RoadHalo, L.HaloPx * 0.85f, PosterRules.HaloAlpha);
                return;
            }
            PathText(TrailSlot + index, PosterText.WeightBold, L.NamePx, 0f, at, first, last, rev, total, s, off, 0f, 0u);
            BlitSegs(InkColor, WhiteColor, L.HaloPx, PosterRules.HaloAlpha);
            int shape = index * 4 < Marks.Count ? (int)Marks.Get(index * 4) : PosterRules.MarkNone;
            if (shape == PosterRules.MarkNone)
                return;
            float3 mc = index * 4 + 3 < Marks.Count ? new float3(Marks.Get(index * 4 + 1), Marks.Get(index * 4 + 2), Marks.Get(index * 4 + 3)) : InkColor;
            float mw = PosterRules.MarkWidth(shape, L.MarkPx), tm = s - L.GapPx - mw * 0.5f;
            float2 d = WalkDir(at, first, last, rev, total, tm, L.NamePx * 0.6f);
            float2 p = WalkPt(at, first, last, rev, total, tm) + new float2(-d.y, d.x) * off;
            DrawMark(shape, p, L.MarkPx, mc, math.max(1f, L.MarkPx * 0.09f), math.degrees(math.atan2(d.y, d.x)));
        }

        // ---- painting the names --------------------------------------------------------------------------------------------------------------

        public void PaintLabels()
        {
            for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
            {
                int kind = (int)Placed.Get(k), index = (int)Placed.Get(k + 1);
                float2 c = new float2(Placed.Get(k + 2), Placed.Get(k + 3));
                float w = Placed.Get(k + 4), h = Placed.Get(k + 5), angle = Placed.Get(k + 6), tw = Placed.Get(k + 7);
                int split = (int)Placed.Get(k + 8);
                float a = math.radians(angle);
                float2 ax = new float2(math.cos(a), math.sin(a));
                if (kind == KindRoad || kind == KindTag || kind == KindTrailPath)
                {
                    PaintPathKind(k);
                    continue;
                }
                if (kind == KindBadge)
                {
                    PaintBadgeRow(k);
                    continue;
                }
                if (kind == KindDisc)
                    continue;   // the plates go on after every name (a last-resort plate's ring sits over the names under it)
                if (kind == KindRoadPlain)
                {
                    // the access road's plain name, the along-road lettering's face, size, ink and halo, straight
                    DrawRangeInk(First(RoadSlot + PanoramaRoads.LineName(index)), Count(RoadSlot + PanoramaRoads.LineName(index)), PosterText.WeightHand, L.RoadPx, RoadTrack,
                        c, 0f, PosterRules.RoadInk, PosterRules.RoadHalo, L.HaloPx * 0.85f, PosterRules.HaloAlpha);
                    continue;
                }
                if (kind == KindLift)
                {
                    // a paper pill (a capsule), the name in the lift ink
                    float r = h * 0.5f;
                    Segs.Clear();
                    PosterText.AddRect(ref Segs, c.x - w * 0.5f + r, c.y - r, c.x + w * 0.5f - r, c.y + r);
                    PosterText.AddDisc(ref Segs, new float2(c.x - w * 0.5f + r, c.y), r);
                    PosterText.AddDisc(ref Segs, new float2(c.x + w * 0.5f - r, c.y), r);
                    FillShapeAlpha(c.x - w * 0.5f, c.y - r, c.x + w * 0.5f, c.y + r, PillColor, PosterRules.PillAlpha);
                    DrawString(LiftSlot + index, PosterText.WeightBold, L.LiftPx, 0f, c, 0f, LiftInkColor, 0f, 0f);
                }
                else if (kind == KindTrail)
                {
                    float anchorX = Placed.Get(k + 9), anchorY = Placed.Get(k + 10);
                    if (anchorX >= 0f)
                        DrawLeader(new float2(anchorX, anchorY), new float2(math.clamp(anchorX, c.x - w * 0.5f, c.x + w * 0.5f), math.clamp(anchorY, c.y - h * 0.5f, c.y + h * 0.5f)));
                    int shape = index * 4 < Marks.Count ? (int)Marks.Get(index * 4) : PosterRules.MarkNone;
                    float3 mc = index * 4 + 3 < Marks.Count ? new float3(Marks.Get(index * 4 + 1), Marks.Get(index * 4 + 2), Marks.Get(index * 4 + 3)) : InkColor;
                    float mw = shape != PosterRules.MarkNone ? PosterRules.MarkWidth(shape, L.MarkPx) : 0f;
                    float lead = shape != PosterRules.MarkNone ? mw + L.GapPx : 0f;
                    float left = -w * 0.5f + L.PadPx;
                    if (split > 0)
                    {
                        // two flat lines, the mark beside the first
                        int first = First(TrailSlot + index), n = Count(TrailSlot + index);
                        float lh = WrapLineH;
                        float w1 = PosterText.Measure(ref Font, m_Faces, PosterText.WeightBold, ref Text, first, split, L.NamePx, 0f, out _);
                        float w2 = PosterText.Measure(ref Font, m_Faces, PosterText.WeightBold, ref Text, first + split + 1, n - split - 1, L.NamePx, 0f, out _);
                        DrawRange(first, split, PosterText.WeightBold, L.NamePx, 0f, c + new float2(left + lead + w1 * 0.5f, -lh * 0.5f), 0f, InkColor, L.HaloPx, PosterRules.HaloAlpha);
                        DrawRange(first + split + 1, n - split - 1, PosterText.WeightBold, L.NamePx, 0f, c + new float2(left + lead + w2 * 0.5f, lh * 0.5f), 0f, InkColor,
                            L.HaloPx, PosterRules.HaloAlpha);
                        DrawMark(shape, c + new float2(left + mw * 0.5f, -lh * 0.5f), L.MarkPx, mc, math.max(1f, L.MarkPx * 0.09f), 0f);
                        continue;
                    }
                    bool markRight = Placed.Get(k + 11) > 0.5f;
                    float2 markC = c + ax * (markRight ? w * 0.5f - L.PadPx - mw * 0.5f : left + mw * 0.5f);
                    float2 textC = c + ax * (markRight ? left + tw * 0.5f : left + lead + tw * 0.5f);
                    DrawString(TrailSlot + index, PosterText.WeightBold, L.NamePx, 0f, textC, angle, InkColor, L.HaloPx, PosterRules.HaloAlpha);
                    DrawMark(shape, markC, L.MarkPx, mc, math.max(1f, L.MarkPx * 0.09f), angle);
                }
                else
                {
                    int slot = SpotSlotOf(index), spotKind = index >> 4;
                    float tkx = Placed.Get(k + 9), tky = Placed.Get(k + 10);
                    if (tkx >= 0f)   // a label two rings or more from its point: a thin tick to the point
                        DrawLeader(new float2(tkx, tky), new float2(math.clamp(tkx, c.x - w * 0.5f, c.x + w * 0.5f), math.clamp(tky, c.y - h * 0.5f, c.y + h * 0.5f)));
                    if ((split & 1) != 0)
                    {
                        // the mark inside the label, before the text (the point itself is a lift end: its station mark stays clear);
                        // a white disc under the mark as the halo
                        float lead = SpotMarkPx * 2f + L.GapPx;
                        float2 mc = c + new float2(-w * 0.5f + L.PadPx + SpotMarkPx, 0f);
                        Segs.Clear();
                        PosterText.AddDisc(ref Segs, mc, SpotMarkPx + L.HaloPx);
                        FillShapeAlpha(mc.x - SpotMarkPx - L.HaloPx, mc.y - SpotMarkPx - L.HaloPx, mc.x + SpotMarkPx + L.HaloPx, mc.y + SpotMarkPx + L.HaloPx,
                            WhiteColor, PosterRules.HaloAlpha);
                        SpotMark(spotKind, mc);
                        DrawString(slot, PosterText.WeightBold, L.SpotPx, 0f, c + new float2(-w * 0.5f + L.PadPx + lead + tw * 0.5f, 0f), 0f, InkColor, L.HaloPx,
                            PosterRules.HaloAlpha);
                        continue;
                    }
                    DrawString(slot, PosterText.WeightBold, L.SpotPx, 0f, c, 0f, InkColor, L.HaloPx, PosterRules.HaloAlpha);
                }
            }
            // the elevation points: a small dark triangle at the summit, a dot at the base (at a lift end: inside the label instead)
            for (int i = 0; i + 4 < Spots.Count; i += 5)
            {
                if (Spots.Get(i + 4) < 0.5f)
                    continue;
                float x = Spots.Get(i + 1) * W / TrailMapRules.MapUnits, y = Spots.Get(i + 2) * PaintH / TrailMapRules.MapUnits;
                if (AtLiftEnd(x, y))
                    continue;
                SpotMark((int)Spots.Get(i), new float2(x, y));
            }
            // the number plates over everything placed (plain ones first, the last-resort rings last), then their legend
            for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k + PlacedStride - 1 < Placed.Count; k += PlacedStride)
                    if ((int)Placed.Get(k) == KindDisc && (int)Placed.Get(k + 8) == pass)
                        DrawPlate((int)Placed.Get(k + 1), new float2(Placed.Get(k + 2), Placed.Get(k + 3)), Placed.Get(k + 4), Placed.Get(k + 5), pass == 1);
            PaintLegend();
        }

        /// <summary>The half size of an elevation mark (px).</summary>
        private float SpotMarkPx => L.SpotPx * 0.42f;

        private void SpotMark(int kind, float2 p)
        {
            float s = SpotMarkPx, x = p.x, y = p.y;
            Segs.Clear();
            if (kind == PanoramaPasses.SpotSummit)
                PosterText.AddPoly(ref Segs, new float2(x, y - s), new float2(x + s * 0.9f, y + s * 0.6f), new float2(x - s * 0.9f, y + s * 0.6f), new float2(x, y - s));
            else if (kind == PanoramaPasses.SpotPeak)
            {
                // a secondary peak is an open triangle (the outline of the summit's)
                float2 a = new float2(x, y - s), b = new float2(x + s * 0.9f, y + s * 0.6f), c = new float2(x - s * 0.9f, y + s * 0.6f);
                float hw = math.max(0.8f, s * 0.2f);
                PosterText.AddStroke(ref Segs, a, b, hw);
                PosterText.AddStroke(ref Segs, b, c, hw);
                PosterText.AddStroke(ref Segs, c, a, hw);
            }
            else if (kind == PanoramaPasses.SpotLow)
                PosterText.AddDisc(ref Segs, new float2(x, y), s * 0.4f);   // the lowest point's quiet dot
            else
                PosterText.AddDisc(ref Segs, new float2(x, y), s * 0.55f);
            FillShapeAlpha(x - s - 2f, y - s - 2f, x + s + 2f, y + s + 2f, InkColor, 1f);
        }

        /// <summary>does a box (center cx, cy, size w x h) come within a station's keep-clear radius (StationShare name heights) of a
        /// visible lift end? The nearest point of the box decides.</summary>
        private bool BoxAtLiftEnd(float cx, float cy, float w, float h)
        {
            float r = L.NamePx * StationShare;
            float2 c = new float2(cx, cy), hh = new float2(w, h) * 0.5f;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineLift)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int e = 0; e < 2 && n > 0; e++)
                {
                    int j = e == 0 ? 0 : n - 1;
                    if ((LineFlags(at, j) & PanoramaPasses.FlagVisible) == 0)
                        continue;
                    float2 p = LinePt(at, j);
                    if (math.distancesq(math.clamp(p, c - hh, c + hh), p) < r * r)
                        return true;
                }
            }
            return false;
        }

        /// <summary>Is a point within a station's keep-clear radius of a visible lift end?</summary>
        private bool AtLiftEnd(float x, float y)
        {
            float r = L.NamePx * StationShare + SpotMarkPx;
            for (int at = 0; at + 2 < Lines.Count; at += 3 + 3 * (int)Lines.Get(at + 2))
            {
                if ((int)Lines.Get(at) != PanoramaPasses.LineLift)
                    continue;
                int n = (int)Lines.Get(at + 2);
                for (int e = 0; e < 2 && n > 0; e++)
                {
                    int j = e == 0 ? 0 : n - 1;
                    if ((LineFlags(at, j) & PanoramaPasses.FlagVisible) == 0)
                        continue;
                    float2 p = LinePt(at, j);
                    if (math.distancesq(p, new float2(x, y)) < r * r)
                        return true;
                }
            }
            return false;
        }

        // ---- the commands ------------------------------------------------------------------------------------------------------------------------

        /// <summary>One line of text (PosterRules.Text): the pen at x (by align) on the baseline y, shrunk to fit maxW (0 = no limit).</summary>
        private void TextAt(int slot, float x, float y, float maxW, float px, int weight, int align, float3 rgb, float angle, float halo, float track)
        {
            float tw = Width(slot, weight, px, track);
            if (maxW > 0f && tw > maxW && tw > 0f)
            {
                px *= maxW / tw;   // shrink to fit
                tw = maxW;
            }
            float cap = PosterText.CapPx(m_Faces, weight, px);
            // x, y: the pen on the baseline; the bitmap is drawn by its center (the middle of the cap height)
            float rad = math.radians(angle);
            float2 ax = new float2(math.cos(rad), math.sin(rad)), ay = new float2(-math.sin(rad), math.cos(rad));
            float dx = align == PosterRules.AlignLeft ? tw * 0.5f : align == PosterRules.AlignRight ? -tw * 0.5f : 0f;
            float2 center = new float2(x, y) + ax * dx - ay * (cap * 0.5f);
            DrawString(slot, weight, px, track, center, angle, rgb, halo, halo > 0f ? PosterRules.HaloAlpha : 0f);
        }

        /// <summary>the key's place glyphs, one to a row (the badge and its word), in id order. The key names a glyph only
        /// when a placed badge row drew it (Out[OutDrawnMask], PlaceBadges): never from the places scan alone (the band's height still reserves
        /// the scan's glyphs, <paramref name="mask"/>). Layout as PosterRules.KeyRows: first under the services when they outnumber the left
        /// half's rows, then down the right half. Words in string slots <paramref name="slot0"/> + id.</summary>
        private void KeyPictos(int mask, int slot0, float keyX, float keyW, float leftW, float leftY, float keyTop, float rowH, float bodyPx, float k, int leftRows, float inkPacked)
        {
            int drawn = Labels != 0 && Out.Count > OutDrawnMask ? Out.Get(OutDrawnMask) : DrawnBefore, shown = mask & drawn;
            if (Out.Count > OutKeyMask)
                Out.Set(OutKeyMask, shown);
            int glyphs = PosterRules.PictoRows(shown), rows = PosterRules.KeyRows(leftRows, glyphs), inLeft = math.max(0, glyphs - rows), g = 0;
            int ink = (int)inkPacked;
            float3 rgb = new float3((ink >> 16) & 255, (ink >> 8) & 255, ink & 255);
            float ky = leftY, py = keyTop, pxR = keyX + keyW * 0.5f + 12f * k, side = bodyPx * 1.05f;
            for (int id = 0; id < Pictos.Count; id++)
            {
                if ((shown & (1 << id)) == 0)
                    continue;
                bool left = g++ < inLeft;
                float px0 = left ? keyX : pxR, cy = (left ? ky : py) + rowH * 0.5f;
                DrawBadge(id, px0, cy - side * 0.5f, side);
                float tx = px0 + side + 14f * k;
                TextAt(slot0 + id, tx, cy + bodyPx * 0.36f, (left ? keyX + leftW : keyX + keyW) - tx, bodyPx, PosterText.WeightRegular, PosterRules.AlignLeft, rgb, 0f, 0f, 0f);
                if (left)
                    ky += rowH;
                else
                    py += rowH;
            }
        }

        public void Commands()
        {
            const int S = PosterRules.Stride;
            for (int k = 0; k + S - 1 < Cmd.Count; k += S)
            {
                int op = (int)Cmd.Get(k);
                float a = Cmd.Get(k + 1), b = Cmd.Get(k + 2), c = Cmd.Get(k + 3), d = Cmd.Get(k + 4), e = Cmd.Get(k + 5), f = Cmd.Get(k + 6);
                float g = Cmd.Get(k + 7), h = Cmd.Get(k + 8), i = Cmd.Get(k + 9), j = Cmd.Get(k + 10), l = Cmd.Get(k + 11), m = Cmd.Get(k + 12), n = Cmd.Get(k + 13);
                switch (op)
                {
                    case PosterRules.OpRect:
                        PosterText.FillRect(ref Canvas, W, H, (int)math.round(a), (int)math.round(b), (int)math.round(c), (int)math.round(d), new float3(e, f, g), h);
                        break;
                    case PosterRules.OpText:
                        TextAt((int)a, b, c, d, e, (int)f, (int)g, new float3(h, i, j), l, m, n);
                        break;
                    case PosterRules.OpKeyPictos:
                        KeyPictos((int)a, (int)b, c, d, e, f, g, h, i, j, (int)l, m);   // the key's place glyphs, after the badges are placed
                        break;
                    case PosterRules.OpMark:
                        DrawMark((int)a, new float2(b, c), d, new float3(e, f, g), h, 0f);
                        break;
                    case PosterRules.OpLine:
                        Segs.Clear();
                        PosterText.AddStroke(ref Segs, new float2(a, b), new float2(c, d), e);
                        FillShapeAlpha(math.min(a, c) - e, math.min(b, d) - e, math.max(a, c) + e, math.max(b, d) + e, new float3(f, g, h), i);
                        break;
                    case PosterRules.OpDisc:
                        Segs.Clear();
                        PosterText.AddDisc(ref Segs, new float2(a, b), c);
                        FillShapeAlpha(a - c, b - c, a + c, b + c, new float3(d, e, f), g);
                        break;
                    case PosterRules.OpGrain:
                    {
                        // the paper's fibers, drawn here (a, b, c, d the rectangle, e the scale k)
                        uint seed = PosterRules.GrainSeed;
                        int count = PosterRules.GrainCount(a, b, c, d);
                        for (int q = 0; q < count; q++)
                        {
                            PosterRules.GrainFiber(ref seed, a, b, c, d, e, out float2 g0, out float2 g1, out float gw, out float3 gc, out float ga);
                            Segs.Clear();
                            PosterText.AddStroke(ref Segs, g0, g1, gw);
                            FillShapeAlpha(math.min(g0.x, g1.x) - gw, math.min(g0.y, g1.y) - gw, math.max(g0.x, g1.x) + gw, math.max(g0.y, g1.y) + gw, gc, ga);
                        }
                        break;
                    }
                    case PosterRules.OpPicto:
                        DrawBadge((int)d, a, b, c);   // a key row's badge (x, y its top-left corner, side, glyph id)
                        break;
                    case PosterRules.OpTri:
                        Segs.Clear();
                        PosterText.AddPoly(ref Segs, new float2(a, b), new float2(c, d), new float2(e, f), new float2(a, b));
                        FillShapeAlpha(math.min(a, math.min(c, e)), math.min(b, math.min(d, f)), math.max(a, math.max(c, e)), math.max(b, math.max(d, f)), new float3(g, h, i), 1f);
                        break;
                }
            }
        }
    }
}
