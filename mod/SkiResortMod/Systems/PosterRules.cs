// PosterRules.cs - the pure rules of the trail map picture (1.1 T346 "Save as picture", DECISIONS 782 / 784 / 788, docs research 1.1
// T346-REPORT): the font files, the sizes, the file name, the lettering sizes, and the drawing commands of the poster's bottom band, the
// title plate and the compass. No Unity engine call: the game's export (PanoramaSystem.Export, main thread) and the host
// (tests/PanoramaBatch Poster.cs) build the same commands; PosterPaint (the Burst job) draws them and places the names.
// The band (4096 x 660 at poster size, research PAPER-TRAIL-MAP-RESEARCH 3.2): the area's name and "Trail map" with the one safety line
// ("Stay off closed trails.", 784: no association's code), the stats block (share bar, two lines of four cells: the in-game frame's
// order, trailMapRules FRAME_ROWS), the key (the ratings in map words, the lift, the services) and the lift table (name, type, length,
// ride time; two sub-columns, then "N more lifts").

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PosterRules
    {
        // ---- the game's fonts --------------------------------------------------------------------------------------------------------------

        /// <summary>The game's UI fonts under the install (EnvPath.kContentPath is "Cities2_Data/Content"): Overpass is the English UI
        /// face (the game's index.css --fontFamily puts it first), Noto Sans is next in that list.</summary>
        public const string FontFolder = "Cities2_Data/Content/Game/UI/Fonts";
        /// <summary>The same folder under Application.dataPath ("Cities2_Data").</summary>
        public const string FontSubFolder = "Content/Game/UI/Fonts";
        /// <summary>Regular, bold, then their fallbacks (PosterFaces order).</summary>
        public static readonly string[] FontFiles = { "Overpass-Regular.ttf", "Overpass-Bold.ttf", "NotoSans-Regular.ttf", "NotoSans-Bold.ttf" };

        /// <summary>The UTF-16 string as code points (surrogate pairs joined, a lone surrogate dropped).</summary>
        public static void CodePoints<TI>(string s, ref TI out_) where TI : struct, PanoramaPasses.IItems<int>
        {
            if (string.IsNullOrEmpty(s))
                return;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    out_.Add(char.ConvertToUtf32(c, s[i + 1]));
                    i++;
                }
                else if (!char.IsSurrogate(c))
                    out_.Add(c);
            }
        }

        // ---- sizes -----------------------------------------------------------------------------------------------------------------------

        /// <summary>bindings.ts TRAIL_MAP_EXPORT_SIZE: the game window's size, or the 4096 x 2560 poster.</summary>
        public const int SizeScreen = 0, SizePoster = 1;
        /// <summary>The poster, and its band's height: fitted to the band's content (BandHeight), between MinBandH and MaxBandH (the
        /// painting takes the rest); PosterBandH without facts.</summary>
        public const int PosterW = 4096, PosterH = 2560, PosterBandH = 480, MinBandH = 360, MaxBandH = 760;
        /// <summary>Screen: the window's pixels, the long side at most ScreenMaxSide, the short side at least ScreenMinSide (a tiny window
        /// still gives a usable picture); no window size known: 1920 x 1080.</summary>
        public const int ScreenMaxSide = 4096, ScreenMinSide = 720, ScreenFallbackW = 1920, ScreenFallbackH = 1080;

        /// <summary>A picture's size: W x H in all, the painting W x PaintH at the top, the band below it (H - PaintH, 0 without one).</summary>
        public struct Size
        {
            public int W, PaintH, H;
            public bool Band => H > PaintH;
        }

        /// <summary>The picture for a size choice. Poster with labels: the painting over the band (<paramref name="bandH"/> px, BandHeight
        /// of the facts, clamped); poster without labels: the clean painting at 4096 x 2560. Screen: the window's size (clamped), no band.</summary>
        public static Size SizeOf(int choice, int screenW, int screenH, bool labels, int bandH = PosterBandH)
        {
            if (choice == SizePoster)
                return new Size { W = PosterW, PaintH = labels ? PosterH - math.clamp(bandH, MinBandH, MaxBandH) : PosterH, H = PosterH };
            int w = screenW, h = screenH;
            if (w < 16 || h < 16)
            {
                w = ScreenFallbackW;
                h = ScreenFallbackH;
            }
            float s = 1f;
            int lo = math.min(w, h), hi = math.max(w, h);
            if (hi > ScreenMaxSide)
                s = ScreenMaxSide / (float)hi;
            else if (lo < ScreenMinSide)
                s = math.min(ScreenMinSide / (float)lo, ScreenMaxSide / (float)hi);
            w = math.max(16, (int)math.round(w * s));
            h = math.max(16, (int)math.round(h * s));
            return new Size { W = w, PaintH = h, H = h };
        }

        /// <summary>r9: the export's peak native memory budget (MB; tests/PanoramaBatch PT-15 at poster size, the [cost] line's "peak native").
        /// Mt Corwen measures 419 MB with labels and 491 MB without (1.1: 823 MB). The floor of the byte-identical painting is the shade
        /// stage: nine full-size buffers at once (44 bytes a pixel). Docs research 1.1 R9-EXPORT-HITCH-REPORT section 7.</summary>
        public const int ExportPeakBudgetMb = 520;

        /// <summary>A coarse upper bound of an export's working memory (MB, PT-2): the painting's per-pixel buffers (about 15 floats and one
        /// float3 a pixel), the canvas (4 bytes a pixel) and the PNG rows (3 bytes a pixel), over a fixed part for the grids (about 60 MB).
        /// The measured peak is PT-15 and the [cost] line's "peak native".</summary>
        public static float MemoryMb(Size s) => (s.W * (float)s.PaintH * (15f * 4f + 12f) + s.W * (float)s.H * 7f) / (1024f * 1024f) + 60f;

        // ---- the file ---------------------------------------------------------------------------------------------------------------------

        /// <summary>The characters a Windows file name cannot hold (Path.GetInvalidFileNameChars on Windows, as a fixed list: the rule
        /// must not change with the host OS).</summary>
        private const string BadNameChars = "<>:\"/\\|?*";

        /// <summary>A name as a safe part of a file name: no path or reserved characters, no control characters, no leading or trailing dots
        /// and spaces, at most 80 characters; empty becomes <paramref name="fallback"/>.</summary>
        public static string SafeFilePart(string s, string fallback)
        {
            var b = new System.Text.StringBuilder();
            foreach (char c in s ?? "")
                b.Append(c < 32 || BadNameChars.IndexOf(c) >= 0 ? ' ' : c);
            string r = System.Text.RegularExpressions.Regex.Replace(b.ToString(), " {2,}", " ").Trim(' ', '.');
            if (r.Length > 80)
                r = r.Substring(0, 80).TrimEnd(' ', '.');
            return r.Length > 0 ? r : fallback;
        }

        /// <summary>The picture's file name: the template ({NAME}, {DATE}; LocaleEN "{NAME} trail map {DATE}") with the area's name and the
        /// date (yyyy-MM-dd), " (n)" before the extension from the second try on (an existing file is never overwritten).</summary>
        public static string FileName(string template, string area, DateTime date, int n, string fallbackArea)
        {
            string t = string.IsNullOrEmpty(template) || template.IndexOf("{NAME}", StringComparison.Ordinal) < 0 ? "{NAME} trail map {DATE}" : template;
            string body = t.Replace("{NAME}", SafeFilePart(area, fallbackArea)).Replace("{DATE}", date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            body = SafeFilePart(body, fallbackArea);
            return body + (n > 1 ? $" ({n})" : "") + ".png";
        }

        // ---- lettering ----------------------------------------------------------------------------------------------------------------------

        /// <summary>The lettering of the names on the painting (px). The game's panorama letters a 520 rem box at 13.5 rem (names); a print
        /// sets names at about 1.8 % of the painting's height (35 px on the 1900 px poster painting, 19 px on a 1080 screen), lift names a
        /// little smaller, elevations between.</summary>
        public struct Lettering
        {
            public float NamePx, LiftPx, SpotPx, HaloPx, PadPx, MarkPx, GapPx, CompassPx;
        }

        public const float NameShare = 0.0185f, LiftShare = 0.016f, SpotShare = 0.017f, MinNamePx = 15f;

        public static Lettering LetteringOf(int paintH)
        {
            float name = math.max(MinNamePx, paintH * NameShare);
            return new Lettering
            {
                NamePx = name,
                LiftPx = math.max(MinNamePx * 0.9f, paintH * LiftShare),
                SpotPx = math.max(MinNamePx * 0.95f, paintH * SpotShare),
                HaloPx = math.max(1.5f, name * 0.13f),
                PadPx = math.max(2f, name * 0.22f),
                MarkPx = name * 0.78f,
                GapPx = name * 0.28f,
                CompassPx = math.max(48f, paintH * 0.065f),
            };
        }

        // ---- colors (DESIGN-SYSTEM tokens: hub.module.scss --hubMap* / --hubPano* / --hubDiff*) ---------------------------------------------

        public static readonly float3 Paper = new float3(232, 237, 242);      // --hubMapPaper
        public static readonly float3 Ink = new float3(20, 24, 32);           // --hubMapLabelText
        public static readonly float3 Dim = new float3(82, 90, 104);          // --hubMapLabelDim
        public static readonly float3 Rule = new float3(170, 180, 190);       // --hubMapStripEdge
        public static readonly float3 Track = new float3(200, 207, 215);      // --hubMapTrack
        public static readonly float3 Lift = new float3(64, 68, 78);          // --hubMapLift
        public static readonly float3 PanoInk = new float3(27, 30, 38);       // --hubPanoInk
        public static readonly float3 PanoLiftInk = new float3(142, 27, 36);  // --hubPanoLiftInk
        public static readonly float3 PanoPaper = new float3(244, 239, 226);  // --hubPanoPaper
        public static readonly float3 White = new float3(255, 255, 255);
        public static readonly float3 Flat = new float3(170, 180, 190);       // --hubDiffFlat
        public static readonly float3 Green = new float3(76, 175, 80);        // --hubDiffGreen
        public static readonly float3 Blue = new float3(52, 120, 220);        // --hubDiffBlue
        public static readonly float3 Red = new float3(214, 48, 40);          // --hubDiffRed
        public static readonly float3 Route = new float3(240, 130, 20);       // --hubDiffRoute
        public static readonly float3 Black = new float3(14, 14, 18);         // --hubDiffBlack
        public static readonly float3 DoubleBlack = new float3(0, 0, 0);      // --hubDiffDoubleBlack
        /// <summary>Alphas of the tokens with one: the name halo (--hubPanoHalo 0.62, raised for a print: the halo carries the text over a
        /// busy painting with no hover), the lift pill (--hubPanoPaper 0.95).</summary>
        public const float HaloAlpha = 0.85f, PillAlpha = 0.95f;
        /// <summary>r10: the share bar's white edges (hub.module.scss .segBlack: --hubDiffEdgeSoft 0.55, 1 rem; .segDoubleBlack: --hubDiffEdge
        /// 0.85, 2 rem), drawn over the segment's own fill as CSS draws a border over its background.</summary>
        public const float EdgeSoftAlpha = 0.55f, EdgeAlpha = 0.85f;
        /// <summary>r10: the map panel's share bar in rem (.mapShare height 6 rem, .mapShareSeg + .mapShareSeg margin 2 rem; the edges
        /// 1 rem and 2 rem). The poster scales them by ShareH / ShareRem.</summary>
        public const float ShareRem = 6f, ShareGapRem = 2f, EdgeSoftRem = 1f, EdgeRem = 2f;

        // ---- rating marks -----------------------------------------------------------------------------------------------------------------

        /// <summary>A mark's shape: none, circle, square, diamond, two diamonds.</summary>
        public const int MarkNone = 0, MarkCircle = 1, MarkSquare = 2, MarkDiamond = 3, MarkDouble = 4;

        /// <summary>The mark of a trail, as the hub draws it (units.ts bandShape): North American by band (1 green circle .. 4 two black
        /// diamonds), European by class (DisplayUnits.EuClassOf: 1 green, 2 blue, 3 red, 4 black as a disc in the class color, 5 the ski
        /// route's orange diamond).</summary>
        public static int MarkShape(int band, int euClass, bool eu)
        {
            if (eu)
                return euClass >= 1 && euClass <= 4 ? MarkCircle : euClass == 5 ? MarkDiamond : MarkNone;
            switch (band)
            {
                case 1: return MarkCircle;
                case 2: return MarkSquare;
                case 3: return MarkDiamond;
                case 4: return MarkDouble;
                default: return MarkNone;
            }
        }

        public static float3 MarkColor(int band, int euClass, bool eu)
        {
            if (eu)
                switch (euClass)
                {
                    case 1: return Green;
                    case 2: return Blue;
                    case 3: return Red;
                    case 4: return Black;
                    case 5: return Route;
                    default: return Flat;
                }
            switch (band)
            {
                case 1: return Green;
                case 2: return Blue;
                case 3:
                case 4: return Black;
                default: return Flat;
            }
        }

        /// <summary>A mark's width for its height (two diamonds side by side are wider).</summary>
        public static float MarkWidth(int shape, float size) => shape == MarkDouble ? size * 1.75f : shape == MarkNone ? 0f : size;

        // ---- drawing commands (PosterPaint.Commands) ------------------------------------------------------------------------------------------

        /// <summary>Floats per command; op first.</summary>
        public const int Stride = 14;
        public const int OpRect = 1, OpText = 2, OpMark = 3, OpLine = 4, OpDisc = 5, OpTri = 6;
        /// <summary>Text alignment against x: the left end, the center, the right end.</summary>
        public const int AlignLeft = 0, AlignCenter = 1, AlignRight = 2;

        private static void Cmd(List<float> c, float op, float a = 0, float b = 0, float d = 0, float e = 0, float f = 0, float g = 0, float h = 0,
            float i = 0, float j = 0, float k = 0, float l = 0, float m = 0, float n = 0)
        {
            c.Add(op); c.Add(a); c.Add(b); c.Add(d); c.Add(e); c.Add(f); c.Add(g); c.Add(h); c.Add(i); c.Add(j); c.Add(k); c.Add(l); c.Add(m); c.Add(n);
        }

        /// <summary>A filled rectangle (px), blended by alpha.</summary>
        public static void Rect(List<float> c, float x0, float y0, float x1, float y1, float3 rgb, float alpha = 1f) =>
            Cmd(c, OpRect, x0, y0, x1, y1, rgb.x, rgb.y, rgb.z, alpha);

        /// <summary>One line of text: string <paramref name="slot"/>, the pen at x (by align) on the baseline y, shrunk to fit maxW (0 = no
        /// limit), px the em size, weight (PosterText.Weight*), turned by angle (degrees, clockwise, about x, y), halo px (0 = none,
        /// white), tracking in em.</summary>
        public static void Text(List<float> c, int slot, float x, float y, float maxW, float px, int weight, int align, float3 rgb, float angle = 0f,
            float halo = 0f, float track = 0f) =>
            Cmd(c, OpText, slot, x, y, maxW, px, weight, align, rgb.x, rgb.y, rgb.z, angle, halo, track);

        /// <summary>A rating mark (MarkShape) centered at x, y, size px high, with a white keyline when keyline > 0 (px).</summary>
        public static void Mark(List<float> c, int shape, float x, float y, float size, float3 rgb, float keyline = 0f) =>
            Cmd(c, OpMark, shape, x, y, size, rgb.x, rgb.y, rgb.z, keyline);

        public static void Line(List<float> c, float x0, float y0, float x1, float y1, float width, float3 rgb, float alpha = 1f) =>
            Cmd(c, OpLine, x0, y0, x1, y1, width, rgb.x, rgb.y, rgb.z, alpha);

        public static void Disc(List<float> c, float x, float y, float r, float3 rgb, float alpha = 1f) =>
            Cmd(c, OpDisc, x, y, r, rgb.x, rgb.y, rgb.z, alpha);

        public static void Tri(List<float> c, float2 a, float2 b, float2 d, float3 rgb) =>
            Cmd(c, OpTri, a.x, a.y, b.x, b.y, d.x, d.y, rgb.x, rgb.y, rgb.z);

        // ---- what the picture says (filled on the main thread from the hub's rows; the host fills it from a scene) ---------------------------------

        /// <summary>One row of the key: a rating mark (shape, color) and its word.</summary>
        public struct KeyRow
        {
            public int Shape;
            public float3 Color;
            public string Word;
        }

        /// <summary>One lift table row: the texts of its five columns (T352a: Capacity, "–" when no chair rides).</summary>
        public struct LiftRow
        {
            public string Name, Type, Length, Ride, Capacity;
        }

        /// <summary>T352a: the lift type word with its seat count ("4-seat detachable"): fmt has {SEATS} and {TYPE}. No seat count
        /// (0 or less) gives the plain word.</summary>
        public static string TypeText(string fmt, string typeWord, int seats) =>
            seats > 0 ? fmt.Replace("{SEATS}", seats.ToString("0", System.Globalization.CultureInfo.InvariantCulture))
                .Replace("{TYPE}", (typeWord ?? "").ToLower(System.Globalization.CultureInfo.CurrentCulture)) : typeWord ?? "";

        /// <summary>T352a: a lift's capacity cell: fmt has {CAP}; a value under 0 (no chair rides) gives the dash.</summary>
        public static string CapacityText(string fmt, float perHour, System.Globalization.CultureInfo inv, string dash) =>
            perHour >= 0f ? fmt.Replace("{CAP}", math.round(perHour).ToString("#,0", inv)) : dash;

        public sealed class Facts
        {
            public string Area = "", Title = "Trail map", Safety = "Stay off closed trails.", North = "N";
            public string StatsTitle = "Mountain stats", KeyTitle = "Map key", LiftsTitle = "Lifts";
            /// <summary>The stats cells in the frame's order (summit, base, vertical, longest; trails, lifts, capacity, snowmaking): value
            /// text ("–" without one) and label.</summary>
            public readonly string[] StatValue = new string[8], StatLabel = new string[8];
            /// <summary>The share bar: trails by rating (counts and colors, the frame's order).</summary>
            public readonly List<int> ShareCounts = new List<int>();
            public readonly List<float3> ShareColors = new List<float3>();
            public readonly List<KeyRow> Key = new List<KeyRow>();
            public string LiftWord = "Lift";
            /// <summary>The services line(s): "Lodges: 3", "Lit trails: 2" (only those there are).</summary>
            public readonly List<string> Services = new List<string>();
            public string HeadName = "Lift", HeadType = "Type", HeadLength = "Length", HeadRide = "Ride time", HeadCapacity = "Capacity";
            public readonly List<LiftRow> Lifts = new List<LiftRow>();
            /// <summary>"{N} more lifts" with N filled (used when the table is full).</summary>
            public Func<int, string> MoreLifts = n => $"{n} more lifts";
        }

        /// <summary>Strings by slot: the caller's list; each AddString returns the slot.</summary>
        public static int AddString(List<string> strings, string s)
        {
            strings.Add(s ?? "");
            return strings.Count - 1;
        }

        // ---- the poster's band ------------------------------------------------------------------------------------------------------------------

        /// <summary>The band's layout at width w (px; 4096 on the poster, everything scales with k = w / 4096): four columns across
        /// the full width between the margins (title, stats, key, lifts) in the shares TitleShare : StatsShare : KeyShare : LiftsShare
        /// (T352a: the lift table has five columns and takes the room), the type sizes, and the lift table's plan (sub-columns, rows).
        /// ContentH is the tallest column; the band is ContentH plus a margin above and below (BandHeight).</summary>
        public struct BandLayout
        {
            public float K, Margin, Gutter, ColW, TitleW, KeyW, LiftsW;
            public float TitleX, StatsX, KeyX, LiftsX;
            public float SectionPx, ValuePx, LabelPx, BodyPx, TitlePx, SubtitlePx, RowH, ShareH, HeadH, StatRowH, StatGap, SubGap;
            public float TitleH, StatsH, KeyH, LiftsH, ContentH;
            public int LiftCols, LiftPerCol, LiftShown;
            public bool LiftMore;
        }

        /// <summary>T352a: the column widths in units of the stats column (they sum to 4, so the four still fill the width).</summary>
        public const float TitleShare = 0.75f, StatsShare = 1f, KeyShare = 0.8f, LiftsShare = 1.45f;

        /// <summary>T352a: the lift table's column shares (name, type, length, ride, capacity; they sum to 1). Two sub-columns give the
        /// type text more room (it carries the seat count).</summary>
        public static readonly float[] LiftShares1 = { 0.34f, 0.20f, 0.14f, 0.14f, 0.18f }, LiftShares2 = { 0.26f, 0.29f, 0.13f, 0.13f, 0.19f };

        /// <summary>The band's metrics at width w (no facts: positions and sizes only).</summary>
        public static BandLayout MetricsOf(int w)
        {
            float k = w / (float)PosterW;
            var b = new BandLayout { K = k, Margin = 56f * k, Gutter = 72f * k };
            b.ColW = (w - 2f * b.Margin - 3f * b.Gutter) / 4f;   // one share unit = the stats column
            b.TitleW = b.ColW * TitleShare;
            b.KeyW = b.ColW * KeyShare;
            b.LiftsW = b.ColW * LiftsShare;
            b.TitleX = b.Margin;
            b.StatsX = b.TitleX + b.TitleW + b.Gutter;
            b.KeyX = b.StatsX + b.ColW + b.Gutter;
            b.LiftsX = b.KeyX + b.KeyW + b.Gutter;
            b.SectionPx = 30f * k;
            b.ValuePx = 54f * k;
            b.LabelPx = 22f * k;
            b.BodyPx = 30f * k;
            b.TitlePx = 96f * k;
            b.SubtitlePx = 42f * k;
            b.RowH = 42f * k;
            b.ShareH = 20f * k;
            b.HeadH = b.SectionPx * 1.9f;                       // a section title and the space under it
            b.StatRowH = b.ValuePx * 0.82f + b.LabelPx * 1.9f;  // a value over its small caps label
            b.StatGap = 30f * k;
            b.SubGap = 40f * k;
            return b;
        }

        /// <summary>Rows of the lift table under its title and header row in a column of height h.</summary>
        private static int LiftRowsIn(BandLayout b, float h) => math.max(1, (int)math.floor((h - b.HeadH - b.RowH) / b.RowH + 1e-3f));

        /// <summary>The band's layout for these facts: each column's height, the tallest one, and the lift table's plan. The lifts fit the
        /// other columns' height first (one sub-column, then two), and only grow the band when even two sub-columns are too short; past
        /// MaxBandH the last row says how many more lifts there are.</summary>
        public static BandLayout PlanBand(Facts f, int w)
        {
            BandLayout b = MetricsOf(w);
            b.TitleH = b.TitlePx * 0.78f + b.SubtitlePx * 1.45f + b.BodyPx * 2.2f + b.BodyPx * 0.3f;
            b.StatsH = b.HeadH + b.ShareH + b.StatGap + 2f * b.StatRowH + b.StatGap * 0.8f;
            b.KeyH = b.HeadH + b.RowH * (f.Key.Count + 1 + f.Services.Count);
            float baseH = math.max(b.TitleH, math.max(b.StatsH, b.KeyH));
            int n = f.Lifts.Count, perBase = LiftRowsIn(b, baseH);
            if (n <= perBase)
            {
                b.LiftCols = 1;
                b.LiftPerCol = math.max(1, n);
            }
            else if (n <= 2 * perBase)
            {
                b.LiftCols = 2;
                b.LiftPerCol = (n + 1) / 2;
            }
            else
            {
                int perMax = LiftRowsIn(b, MaxBandH * b.K - 2f * b.Margin);
                b.LiftCols = 2;
                b.LiftPerCol = math.min((n + 1) / 2, perMax);
            }
            int capacity = b.LiftCols * b.LiftPerCol;
            b.LiftMore = n > capacity;
            b.LiftShown = b.LiftMore ? capacity - 1 : n;   // the last row says how many more
            b.LiftsH = b.HeadH + b.RowH * (1 + b.LiftPerCol);
            b.ContentH = math.max(baseH, b.LiftsH);
            return b;
        }

        /// <summary>The poster band's height for these facts (px at the poster's width, even, MinBandH..MaxBandH).</summary>
        public static int BandHeight(Facts f)
        {
            BandLayout b = PlanBand(f, PosterW);
            int h = (int)math.ceil(b.ContentH + 2f * b.Margin);
            return math.clamp(h + (h & 1), MinBandH, MaxBandH);
        }

        /// <summary>The band's commands (and their strings): the paper, a rule, the four columns. Returns the lift rows shown.</summary>
        public static int Band(Facts f, Size s, List<string> strings, List<float> cmd)
        {
            BandLayout b = PlanBand(f, s.W);
            float k = b.K, top = s.PaintH, bottom = s.H;
            Rect(cmd, 0, top, s.W, bottom, Paper);
            Rect(cmd, 0, top, s.W, top + math.max(2f, 4f * k), Rule);
            // the content sits in the middle of the band (the band is fitted to it; a clamp to MinBandH leaves even space above and below)
            float y0 = top + math.max(b.Margin, (bottom - top - b.ContentH) * 0.5f);

            // 1) title: the area's name, "Trail map", and the safety line under them
            float ty = y0 + b.TitlePx * 0.78f;
            Text(cmd, AddString(strings, f.Area), b.TitleX, ty, b.TitleW, b.TitlePx, PosterText.WeightBold, AlignLeft, Ink);
            ty += b.SubtitlePx * 1.45f;
            Text(cmd, AddString(strings, f.Title), b.TitleX, ty, b.TitleW, b.SubtitlePx, PosterText.WeightRegular, AlignLeft, Dim);
            ty += b.BodyPx * 2.2f;
            Text(cmd, AddString(strings, f.Safety), b.TitleX, ty, b.TitleW, b.BodyPx, PosterText.WeightBold, AlignLeft, Ink);

            // 2) stats: section title, the share bar, two lines of four cells (value over a small caps label)
            float sy = y0;
            Text(cmd, AddString(strings, f.StatsTitle.ToUpperInvariant()), b.StatsX, sy + b.SectionPx * 0.8f, b.ColW, b.SectionPx, PosterText.WeightBold,
                AlignLeft, Dim, track: 0.08f);
            sy += b.HeadH;
            int total = 0;
            foreach (int n in f.ShareCounts)
                total += math.max(0, n);
            Rect(cmd, b.StatsX, sy, b.StatsX + b.ColW, sy + b.ShareH, Track);
            if (total > 0)
                ShareBar(cmd, f, b.StatsX, sy, b.ColW, b.ShareH, total);
            sy += b.ShareH + b.StatGap;
            float cellW = b.ColW / 4f;
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 4; c++)
                {
                    int i = r * 4 + c;
                    float cx = b.StatsX + c * cellW, cy = sy + r * (b.StatRowH + b.StatGap * 0.8f);
                    Text(cmd, AddString(strings, f.StatValue[i] ?? "–"), cx, cy + b.ValuePx * 0.82f, cellW - 16f * k, b.ValuePx, PosterText.WeightBold, AlignLeft, Ink);
                    Text(cmd, AddString(strings, (f.StatLabel[i] ?? "").ToUpperInvariant()), cx, cy + b.ValuePx * 0.82f + b.LabelPx * 1.7f, cellW - 16f * k,
                        b.LabelPx, PosterText.WeightBold, AlignLeft, Dim, track: 0.06f);
                }

            // 3) the key: the ratings in map words, the lift line, the services
            float ky = y0;
            Text(cmd, AddString(strings, f.KeyTitle.ToUpperInvariant()), b.KeyX, ky + b.SectionPx * 0.8f, b.KeyW, b.SectionPx, PosterText.WeightBold,
                AlignLeft, Dim, track: 0.08f);
            ky += b.HeadH;
            float mark = b.BodyPx * 0.95f, wordX = b.KeyX + mark * 1.75f + 18f * k;
            foreach (KeyRow row in f.Key)
            {
                float cy = ky + b.RowH * 0.5f;
                Mark(cmd, row.Shape, b.KeyX + MarkWidth(row.Shape, mark) * 0.5f, cy, mark, row.Color, math.max(1f, 2f * k));
                Text(cmd, AddString(strings, row.Word), wordX, cy + b.BodyPx * 0.36f, b.KeyX + b.KeyW - wordX, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                ky += b.RowH;
            }
            {
                float cy = ky + b.RowH * 0.5f;
                Line(cmd, b.KeyX, cy, b.KeyX + mark * 1.75f, cy, math.max(2f, 6f * k), Lift);
                Text(cmd, AddString(strings, f.LiftWord), wordX, cy + b.BodyPx * 0.36f, b.KeyX + b.KeyW - wordX, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                ky += b.RowH;
            }
            foreach (string sv in f.Services)
            {
                float cy = ky + b.RowH * 0.5f;
                Text(cmd, AddString(strings, sv), b.KeyX, cy + b.BodyPx * 0.36f, b.KeyW, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                ky += b.RowH;
            }

            // 4) the lift table: name, type, length, ride time; two sub-columns when the lifts need them
            float ly = y0;
            Text(cmd, AddString(strings, f.LiftsTitle.ToUpperInvariant()), b.LiftsX, ly + b.SectionPx * 0.8f, b.LiftsW, b.SectionPx, PosterText.WeightBold,
                AlignLeft, Dim, track: 0.08f);
            ly += b.HeadH;
            int cols = b.LiftCols, perCol = b.LiftPerCol, shown = b.LiftShown;
            float colW = cols == 2 ? (b.LiftsW - b.SubGap) / 2f : b.LiftsW;
            float[] sh = cols == 2 ? LiftShares2 : LiftShares1;
            float wName = colW * sh[0], wType = colW * sh[1], wLen = colW * sh[2], wRide = colW * sh[3], wCap = colW * sh[4];
            float eLen = wName + wType + wLen, eRide = eLen + wRide;   // right edges of the length and ride columns (from x)
            for (int c = 0; c < cols; c++)
            {
                float x = b.LiftsX + c * (colW + b.SubGap);
                float hy = ly + b.RowH * 0.5f + b.LabelPx * 0.36f;
                Text(cmd, AddString(strings, f.HeadName.ToUpperInvariant()), x, hy, wName - 12f * k, b.LabelPx, PosterText.WeightBold, AlignLeft, Dim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadType.ToUpperInvariant()), x + wName, hy, wType - 12f * k, b.LabelPx, PosterText.WeightBold, AlignLeft, Dim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadLength.ToUpperInvariant()), x + eLen - 12f * k, hy, wLen - 12f * k, b.LabelPx, PosterText.WeightBold,
                    AlignRight, Dim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadRide.ToUpperInvariant()), x + eRide - 12f * k, hy, wRide - 12f * k, b.LabelPx, PosterText.WeightBold, AlignRight, Dim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadCapacity.ToUpperInvariant()), x + colW, hy, wCap - 8f * k, b.LabelPx, PosterText.WeightBold, AlignRight, Dim, track: 0.06f);
                Rect(cmd, x, ly + b.RowH - math.max(1f, 2f * k), x + colW, ly + b.RowH, Rule);
                for (int r = 0; r < perCol; r++)
                {
                    int i = c * perCol + r;
                    float ry = ly + b.RowH * (r + 1), by = ry + b.RowH * 0.5f + b.BodyPx * 0.36f;
                    if (b.LiftMore && i == cols * perCol - 1)
                    {
                        Text(cmd, AddString(strings, f.MoreLifts(f.Lifts.Count - shown)), x, by, colW, b.BodyPx, PosterText.WeightRegular, AlignLeft, Dim);
                        break;
                    }
                    if (i >= shown)
                        break;
                    LiftRow lr = f.Lifts[i];
                    Text(cmd, AddString(strings, lr.Name), x, by, wName - 12f * k, b.BodyPx, PosterText.WeightBold, AlignLeft, Ink);
                    Text(cmd, AddString(strings, lr.Type), x + wName, by, wType - 12f * k, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                    Text(cmd, AddString(strings, lr.Length), x + eLen - 12f * k, by, wLen - 12f * k, b.BodyPx, PosterText.WeightRegular, AlignRight, Ink);
                    Text(cmd, AddString(strings, lr.Ride), x + eRide - 12f * k, by, wRide - 12f * k, b.BodyPx, PosterText.WeightRegular, AlignRight, Ink);
                    Text(cmd, AddString(strings, lr.Capacity ?? "–"), x + colW, by, wCap - 8f * k, b.BodyPx, PosterText.WeightRegular, AlignRight, Ink);
                }
            }
            return shown;
        }

        /// <summary>r10: the share bar as the map panel draws it (hub.module.scss .mapShare): one segment per rating, its width by count, a
        /// gap of the track between segments. Black (.segBlack) gets a soft white edge; double black (.segDoubleBlack) a wider, brighter edge
        /// around a thin black core, so the two never read as one black run. Every other rating is a plain fill. As in the panel (content
        /// box), the count shares the core: the edges come on top, so even one double black trail of many keeps its black core.</summary>
        public static void ShareBar(List<float> cmd, Facts f, float x0, float y0, float w, float h, int total)
        {
            float u = h / ShareRem;
            int n = 0;
            float edges = 0f;
            for (int i = 0; i < f.ShareCounts.Count; i++)
                if (f.ShareCounts[i] > 0)
                {
                    n++;
                    edges += 2f * ShareEdge(f.ShareColors[i], u);
                }
            if (n == 0 || total <= 0)
                return;
            float gap = math.min(ShareGapRem * u, w / (4f * n));   // a bar too short for its gaps keeps most of its width for the segments
            float room = math.max(0f, w - gap * (n - 1) - edges);
            float x = x0;
            for (int i = 0; i < f.ShareCounts.Count; i++)
            {
                if (f.ShareCounts[i] <= 0)
                    continue;
                float3 c = f.ShareColors[i];
                float e = ShareEdge(c, u), core = room * f.ShareCounts[i] / total, wSeg = core + 2f * e;
                Rect(cmd, x, y0, x + wSeg, y0 + h, c);
                if (e > 0f)
                {
                    Rect(cmd, x, y0, x + wSeg, y0 + h, White, math.all(c == DoubleBlack) ? EdgeAlpha : EdgeSoftAlpha);
                    Rect(cmd, x + e, y0 + e, x + e + core, y0 + h - e, c);
                }
                x += wSeg + gap;
            }
        }

        /// <summary>The share bar's edge (px) of a segment color: double black 2 rem, black 1 rem, the rest none.</summary>
        private static float ShareEdge(float3 c, float u) =>
            math.all(c == DoubleBlack) ? EdgeRem * u : math.all(c == Black) ? EdgeSoftRem * u : 0f;

        // ---- over the painting: the compass and the screen picture's title plate ------------------------------------------------------------

        /// <summary>The compass's parts as shares of its radius: the needle's half length and half width, the "N" (upright, its center on
        /// the north side, inside the disc) and its size.</summary>
        public const float NeedleShare = 0.5f, NeedleHalfShare = 0.15f, NorthAtShare = 0.68f, NorthPxShare = 0.38f;   // r9: was 0.74 / 0.4, the N touched the rim

        /// <summary>The compass (top right of the painting, as in game): a paper disc, the needle turned by minus the view azimuth (north up
        /// the screen when the view looks north), an upright "N" beyond the needle's north tip, inside the disc. Returns its reserved box
        /// (x, y, w, h).</summary>
        public static float4 Compass(List<float> cmd, List<string> strings, string north, int w, float azDeg, float sizePx)
        {
            float r = sizePx * 0.5f, inset = sizePx * 0.3f;
            float2 c = new float2(w - inset - r, inset + r);
            Disc(cmd, c.x, c.y, r, PanoPaper, 0.9f);
            float a = math.radians(-azDeg);
            float2 up = new float2(math.sin(a), -math.cos(a)), side = new float2(up.y, -up.x);
            float len = r * NeedleShare, half = r * NeedleHalfShare;
            Tri(cmd, c + up * len, c + side * half, c - side * half, PanoLiftInk);
            Tri(cmd, c - up * len, c - side * half, c + side * half, Dim);
            // the N's center on the north side; the pen sits on the baseline, half a cap height (Overpass: 0.7 em) under the center
            float npx = r * NorthPxShare;
            float2 n = c + up * (r * NorthAtShare);
            Text(cmd, AddString(strings, north), n.x, n.y + npx * 0.35f, 0f, npx, PosterText.WeightBold, AlignCenter, PanoInk);
            float pad = inset * 0.5f;
            return new float4(c.x - r - pad, c.y - r - pad, 2f * (r + pad), 2f * (r + pad));
        }

        /// <summary>The title plate of a picture without the band (Screen): the area's name over "Trail map" on a paper plate, top left.
        /// Returns its reserved box.</summary>
        public static float4 TitlePlate(List<float> cmd, List<string> strings, string area, string title, int paintH, float maxW)
        {
            float k = paintH / 1080f;
            float big = 30f * k, small = 17f * k, pad = 14f * k;
            // the plate fits its words (an estimate: Overpass averages under 0.62 em bold and 0.55 em regular a character; the text still
            // shrinks to the plate when a name runs wider)
            float fit = math.max((area ?? "").Length * 0.62f * big, (title ?? "").Length * 0.55f * small) + 2f * pad + 4f * k;
            float w = math.clamp(fit, 180f * k, math.min(maxW, 520f * k)), h = big * 1.1f + small * 1.5f + 2f * pad;
            float x0 = 16f * k, y0 = 16f * k;
            Rect(cmd, x0, y0, x0 + w, y0 + h, PanoPaper, 0.9f);
            Rect(cmd, x0, y0, x0 + math.max(2f, 4f * k), y0 + h, Ink);
            Text(cmd, AddString(strings, area), x0 + pad + 4f * k, y0 + pad + big * 0.8f, w - 2f * pad, big, PosterText.WeightBold, AlignLeft, Ink);
            Text(cmd, AddString(strings, title), x0 + pad + 4f * k, y0 + pad + big * 1.1f + small * 1.1f, w - 2f * pad, small, PosterText.WeightRegular, AlignLeft, Dim);
            return new float4(x0, y0, w, h);
        }

        // ---- label placement (PosterPaint.PlaceLabels; the shares and limits of trailMapRules panoLabels, in px) ------------------------------------

        /// <summary>A name never turns steeper than this (degrees from horizontal); a steeper stretch takes the name flat beside it.</summary>
        public const float MaxAngle = 40f;
        /// <summary>A stretch may bend this share of the box height off its chord and still carry a straight name.</summary>
        public const float BendShare = 0.6f;
        public static readonly float[] TrailShares = { 0.5f, 0.35f, 0.65f, 0.2f, 0.8f };
        public static readonly float[] LiftShares = { 0.7f, 0.62f, 0.78f, 0.55f, 0.85f, 0.45f, 0.35f, 0.25f };
        public const int FlatTries = 16;
    }
}
