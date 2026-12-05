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
        public const int PosterW = 4096, PosterH = 2560, PosterBandH = 660;
        /// <summary>Screen: the window's pixels, the long side at most ScreenMaxSide, the short side at least ScreenMinSide (a tiny window
        /// still gives a usable picture); no window size known: 1920 x 1080.</summary>
        public const int ScreenMaxSide = 4096, ScreenMinSide = 720, ScreenFallbackW = 1920, ScreenFallbackH = 1080;

        /// <summary>A picture's size: W x H in all, the painting W x PaintH at the top, the band below it (H - PaintH, 0 without one).</summary>
        public struct Size
        {
            public int W, PaintH, H;
            public bool Band => H > PaintH;
        }

        /// <summary>The picture for a size choice. Poster with labels: 4096 x 1900 painting + the 660 px band; poster without labels: the
        /// clean painting at 4096 x 2560. Screen: the window's size (clamped), no band.</summary>
        public static Size SizeOf(int choice, int screenW, int screenH, bool labels)
        {
            if (choice == SizePoster)
                return new Size { W = PosterW, PaintH = labels ? PosterH - PosterBandH : PosterH, H = PosterH };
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

        /// <summary>The working memory of an export (MB, an estimate for the log and the report): the painting's per-pixel buffers
        /// (PanoramaWork: about 15 floats and one float3 a pixel), the canvas (4 bytes a pixel) and the PNG rows (3 bytes a pixel), over a
        /// fixed part for the grids (about 60 MB).</summary>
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
        /// <summary>Alphas of the tokens with one: the name halo (--hubPanoHalo 0.62, raised for a print: the halo carries the text over a
        /// busy painting with no hover), the lift pill (--hubPanoPaper 0.95).</summary>
        public const float HaloAlpha = 0.85f, PillAlpha = 0.95f;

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

        /// <summary>One lift table row: the texts of its four columns.</summary>
        public struct LiftRow
        {
            public string Name, Type, Length, Ride;
        }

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
            public string HeadName = "Lift", HeadType = "Type", HeadLength = "Length", HeadRide = "Ride time";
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

        /// <summary>The band's layout at width w (px; 4096 on the poster, everything scales with w / 4096): margin, the four columns' x and
        /// width (title, stats, key, lifts).</summary>
        public struct BandLayout
        {
            public float K, Margin, Top, Bottom;
            public float TitleX, TitleW, StatsX, StatsW, KeyX, KeyW, LiftsX, LiftsW;
            public float SectionPx, ValuePx, LabelPx, BodyPx, TitlePx, SubtitlePx, RowH, ShareH;
        }

        public static BandLayout LayoutOf(int w, int paintH, int h)
        {
            float k = w / (float)PosterW;
            var b = new BandLayout { K = k, Margin = 48f * k, Top = paintH, Bottom = h };
            b.TitleX = b.Margin;
            b.TitleW = 760f * k;
            b.StatsX = b.TitleX + b.TitleW + b.Margin;
            b.StatsW = 1000f * k;
            b.KeyX = b.StatsX + b.StatsW + b.Margin;
            b.KeyW = 700f * k;
            b.LiftsX = b.KeyX + b.KeyW + b.Margin;
            b.LiftsW = w - b.Margin - b.LiftsX;
            b.SectionPx = 30f * k;
            b.ValuePx = 54f * k;
            b.LabelPx = 22f * k;
            b.BodyPx = 30f * k;
            b.TitlePx = 96f * k;
            b.SubtitlePx = 42f * k;
            b.RowH = 42f * k;
            b.ShareH = 20f * k;
            return b;
        }

        /// <summary>Rows of the lift table per sub-column for a band layout.</summary>
        public static int LiftRowsPerColumn(BandLayout b)
        {
            float top = b.Top + b.Margin + b.SectionPx * 1.9f + b.RowH;   // the section title, then the header row
            return math.max(1, (int)math.floor((b.Bottom - b.Margin - top) / b.RowH));
        }

        /// <summary>The band's commands (and their strings): the paper, a rule, the four columns. Returns the lift rows shown.</summary>
        public static int Band(Facts f, Size s, List<string> strings, List<float> cmd)
        {
            BandLayout b = LayoutOf(s.W, s.PaintH, s.H);
            float k = b.K;
            Rect(cmd, 0, b.Top, s.W, b.Bottom, Paper);
            Rect(cmd, 0, b.Top, s.W, b.Top + math.max(2f, 4f * k), Rule);
            float y0 = b.Top + b.Margin;

            // 1) title: the area's name, "Trail map", the safety line at the bottom
            Text(cmd, AddString(strings, f.Area), b.TitleX, y0 + b.TitlePx * 0.78f, b.TitleW, b.TitlePx, PosterText.WeightBold, AlignLeft, Ink);
            Text(cmd, AddString(strings, f.Title), b.TitleX, y0 + b.TitlePx * 0.78f + b.SubtitlePx * 1.45f, b.TitleW, b.SubtitlePx, PosterText.WeightRegular,
                AlignLeft, Dim);
            float safetyY = b.Bottom - b.Margin;
            Rect(cmd, b.TitleX, safetyY - b.BodyPx * 1.55f, b.TitleX + math.max(3f, 6f * k), safetyY + b.BodyPx * 0.25f, Ink);
            Text(cmd, AddString(strings, f.Safety), b.TitleX + 22f * k, safetyY, b.TitleW - 22f * k, b.BodyPx, PosterText.WeightBold, AlignLeft, Ink);

            // 2) stats: section title, the share bar, two lines of four cells (value over a small caps label)
            float sy = y0;
            Text(cmd, AddString(strings, f.StatsTitle.ToUpperInvariant()), b.StatsX, sy + b.SectionPx * 0.8f, b.StatsW, b.SectionPx, PosterText.WeightBold,
                AlignLeft, Dim, track: 0.08f);
            sy += b.SectionPx * 1.9f;
            int total = 0;
            foreach (int n in f.ShareCounts)
                total += math.max(0, n);
            Rect(cmd, b.StatsX, sy, b.StatsX + b.StatsW, sy + b.ShareH, Track);
            if (total > 0)
            {
                float x = b.StatsX;
                for (int i = 0; i < f.ShareCounts.Count; i++)
                {
                    float wSeg = b.StatsW * math.max(0, f.ShareCounts[i]) / total;
                    if (wSeg <= 0f)
                        continue;
                    Rect(cmd, x, sy, x + wSeg, sy + b.ShareH, f.ShareColors[i]);
                    x += wSeg;
                }
            }
            sy += b.ShareH + b.Margin * 0.9f;
            float cellW = b.StatsW / 4f, cellH = (b.Bottom - b.Margin - sy) / 2f;
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 4; c++)
                {
                    int i = r * 4 + c;
                    float cx = b.StatsX + c * cellW, cy = sy + r * cellH;
                    Text(cmd, AddString(strings, f.StatValue[i] ?? "–"), cx, cy + b.ValuePx * 0.82f, cellW - 16f * k, b.ValuePx, PosterText.WeightBold, AlignLeft, Ink);
                    Text(cmd, AddString(strings, (f.StatLabel[i] ?? "").ToUpperInvariant()), cx, cy + b.ValuePx * 0.82f + b.LabelPx * 1.7f, cellW - 16f * k,
                        b.LabelPx, PosterText.WeightBold, AlignLeft, Dim, track: 0.06f);
                }

            // 3) the key: the ratings in map words, the lift line, the services
            float ky = y0;
            Text(cmd, AddString(strings, f.KeyTitle.ToUpperInvariant()), b.KeyX, ky + b.SectionPx * 0.8f, b.KeyW, b.SectionPx, PosterText.WeightBold,
                AlignLeft, Dim, track: 0.08f);
            ky += b.SectionPx * 1.9f;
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
                if (ky + b.RowH > b.Bottom - b.Margin * 0.5f)
                    break;
                float cy = ky + b.RowH * 0.5f;
                Text(cmd, AddString(strings, sv), b.KeyX, cy + b.BodyPx * 0.36f, b.KeyW, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                ky += b.RowH;
            }

            // 4) the lift table: name, type, length, ride time; two sub-columns when the lifts need them
            float ly = y0;
            Text(cmd, AddString(strings, f.LiftsTitle.ToUpperInvariant()), b.LiftsX, ly + b.SectionPx * 0.8f, b.LiftsW, b.SectionPx, PosterText.WeightBold,
                AlignLeft, Dim, track: 0.08f);
            ly += b.SectionPx * 1.9f;
            int perCol = LiftRowsPerColumn(b);
            int cols = f.Lifts.Count > perCol ? 2 : 1;
            float gap = b.Margin;
            float colW = cols == 2 ? (b.LiftsW - gap) / 2f : math.min(b.LiftsW, 900f * k);
            int capacity = perCol * cols, shown = math.min(f.Lifts.Count, capacity);
            bool more = f.Lifts.Count > capacity;
            if (more)
                shown = capacity - 1;   // the last row says how many more
            for (int c = 0; c < cols; c++)
            {
                float x = b.LiftsX + c * (colW + gap);
                float wName = colW * 0.46f, wType = colW * 0.2f, wLen = colW * 0.16f, wRide = colW * 0.18f;
                float hy = ly + b.RowH * 0.5f + b.LabelPx * 0.36f;
                Text(cmd, AddString(strings, f.HeadName.ToUpperInvariant()), x, hy, wName - 12f * k, b.LabelPx, PosterText.WeightBold, AlignLeft, Dim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadType.ToUpperInvariant()), x + wName, hy, wType - 12f * k, b.LabelPx, PosterText.WeightBold, AlignLeft, Dim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadLength.ToUpperInvariant()), x + wName + wType + wLen - 12f * k, hy, wLen - 12f * k, b.LabelPx, PosterText.WeightBold,
                    AlignRight, Dim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadRide.ToUpperInvariant()), x + colW, hy, wRide - 8f * k, b.LabelPx, PosterText.WeightBold, AlignRight, Dim, track: 0.06f);
                Rect(cmd, x, ly + b.RowH - math.max(1f, 2f * k), x + colW, ly + b.RowH, Rule);
                for (int r = 0; r < perCol; r++)
                {
                    int i = c * perCol + r;
                    float ry = ly + b.RowH * (r + 1), by = ry + b.RowH * 0.5f + b.BodyPx * 0.36f;
                    if (more && i == capacity - 1)
                    {
                        Text(cmd, AddString(strings, f.MoreLifts(f.Lifts.Count - shown)), x, by, colW, b.BodyPx, PosterText.WeightRegular, AlignLeft, Dim);
                        break;
                    }
                    if (i >= shown)
                        break;
                    LiftRow lr = f.Lifts[i];
                    Text(cmd, AddString(strings, lr.Name), x, by, wName - 12f * k, b.BodyPx, PosterText.WeightBold, AlignLeft, Ink);
                    Text(cmd, AddString(strings, lr.Type), x + wName, by, wType - 12f * k, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                    Text(cmd, AddString(strings, lr.Length), x + wName + wType + wLen - 12f * k, by, wLen - 12f * k, b.BodyPx, PosterText.WeightRegular, AlignRight, Ink);
                    Text(cmd, AddString(strings, lr.Ride), x + colW, by, wRide - 8f * k, b.BodyPx, PosterText.WeightRegular, AlignRight, Ink);
                }
            }
            return shown;
        }

        // ---- over the painting: the compass and the screen picture's title plate ------------------------------------------------------------

        /// <summary>The compass (top right of the painting, as in game): a paper disc, the needle turned by minus the view azimuth (north up
        /// the screen when the view looks north), "N" at the north tip. Returns its reserved box (x, y, w, h).</summary>
        public static float4 Compass(List<float> cmd, List<string> strings, string north, int w, float azDeg, float sizePx)
        {
            float r = sizePx * 0.5f, inset = sizePx * 0.3f;
            float2 c = new float2(w - inset - r, inset + r);
            Disc(cmd, c.x, c.y, r, PanoPaper, 0.9f);
            float a = math.radians(-azDeg);
            float2 up = new float2(math.sin(a), -math.cos(a)), side = new float2(up.y, -up.x);
            float len = r * 0.62f, half = r * 0.16f;
            Tri(cmd, c + up * len, c + side * half, c - side * half, PanoLiftInk);
            Tri(cmd, c - up * len, c - side * half, c + side * half, Dim);
            float2 n = c + up * (r * 0.78f);
            Text(cmd, AddString(strings, north), n.x, n.y + sizePx * 0.09f, 0f, sizePx * 0.26f, PosterText.WeightBold, AlignCenter, PanoInk, -azDeg);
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
