// PosterRules.cs - the pure rules of the trail map picture ("Save as picture"):
// the font files, the sizes, the file name, the lettering sizes, and the drawing commands of the poster's bottom band, the
// title plate and the compass. No Unity engine call: the game's export (PanoramaSystem.Export, main thread) and the host
// (tests/PanoramaBatch Poster.cs) build the same commands; PosterPaint (the Burst job) draws them and places the names.
// The band (4096 x 660 at poster size): the area's name and "Trail map" with the one safety line
// ("Stay off closed trails.": no association's code), the stats block (share bar, two lines of four cells: the in-game frame's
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

        /// <summary>The game's face for Chinese, Japanese or Korean, "" when a picture needs none (the files are 2 to 9 MB): the one of the player's
        /// language, else the one of the first such letters in <paramref name="texts"/> (Han letters alone say Simplified Chinese).</summary>
        public static string ScriptFont(string locale, System.Collections.Generic.IEnumerable<string> texts)
        {
            string l = locale ?? "";
            string script = l.StartsWith("ja") ? "JP" : l.StartsWith("ko") ? "KR" : l == "zh-HANT" ? "TC" : l.StartsWith("zh") ? "SC" : "";
            if (script == "")
                foreach (string s in texts)
                    foreach (char c in s ?? "")
                        if (c >= 0x3040 && c <= 0x30FF)
                            return FontOf("JP");
                        else if (c >= 0x1100 && c <= 0x11FF || c >= 0x3130 && c <= 0x318F || c >= 0xAC00 && c <= 0xD7A3)
                            return FontOf("KR");
                        else if (c >= 0x3400 && c <= 0x9FFF || c >= 0xF900 && c <= 0xFAFF)
                            script = "SC";
            return script == "" ? "" : FontOf(script);
        }

        private static string FontOf(string script) => "NotoSans" + script + "-Bold.ttf";

        /// <summary>The one font switch of the hand lettering (the road names, DisplayWeight): a static TrueType file (glyf outlines,
        /// cmap 4 or 12; the reader uses no GSUB feature) under the mod's HandFontFolder, with the family's OFL.txt beside it. "" = option C:
        /// the game's Overpass bold in capitals with the sketch treatment (PanoramaRoads.Sketch*). Patrick Hand
        /// (SIL OFL 1.1, Fonts/OFL.txt) is the default; a file that is missing or does not open still gives option C (ReadFonts).</summary>
        public const string HandFontFile = "PatrickHand-Regular.ttf";
        public const string HandFontFolder = "Fonts";

        /// <summary>The sketch treatment draws the road names when no hand face opened (option C).</summary>
        public static bool Sketch(bool handFace) => !handFace;

        /// <summary>A road name as drawn: capitals for option C (the game face), as named for a hand face.</summary>
        public static string RoadText(string name, bool handFace) =>
            string.IsNullOrEmpty(name) ? "" : handFace ? name : name.ToUpperInvariant();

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

        /// <summary>The export's peak native memory budget (MB; tests/PanoramaBatch PT-15 at poster size, the [cost] line's "peak native").
        /// Mt Corwen measures 419 MB with labels and 491 MB without (1.1: 823 MB). The floor of the byte-identical painting is the shade
        /// stage: nine full-size buffers at once (44 bytes a pixel).</summary>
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
            /// <summary>The road names along their roads and the highway tags.</summary>
            public float RoadPx, TagPx;
        }

        public const float NameShare = 0.0185f, LiftShare = 0.016f, SpotShare = 0.017f, MinNamePx = 15f, RoadShare = 0.0145f;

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
                RoadPx = math.max(MinNamePx * 0.85f, paintH * RoadShare),
                TagPx = math.max(MinNamePx * 0.8f, paintH * RoadShare * 0.9f),
            };
        }

        // ---- colors (the hub's design tokens: hub.module.scss --hubMap* / --hubPano* / --hubDiff*) ---------------------------------------------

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
        // Print tokens of the poster's sheet (no panel counterpart: the panel keeps its UI look). Warm inks for the paper band.
        public static readonly float3 BandDim = new float3(112, 98, 84), BandRule = new float3(200, 186, 162), BandTrack = new float3(226, 216, 194);
        public static readonly float3 GrainDark = new float3(120, 96, 66), GrainLight = new float3(255, 252, 242);
        /// <summary>The one font choice point of the sheet's display lettering (the cartouche's subtitle and season line, the band's
        /// "Trail map"). The hand face when the mod ships one (HandFontFile), else the game's Overpass (regular).</summary>
        public const int DisplayWeight = PosterText.WeightHandRegular;
        /// <summary>Road lettering: the warm brown ink of a road name, its paper halo, the highway tag's box and its text.</summary>
        public static readonly float3 RoadInk = new float3(104, 72, 44), RoadHalo = new float3(246, 240, 226);
        public static readonly float3 TagFill = new float3(70, 62, 54), TagInk = new float3(252, 248, 238);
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
        /// <summary>The share bar's white edges (hub.module.scss .segBlack: --hubDiffEdgeSoft 0.55, 1 rem; .segDoubleBlack: --hubDiffEdge
        /// 0.85, 2 rem), drawn over the segment's own fill as CSS draws a border over its background.</summary>
        public const float EdgeSoftAlpha = 0.55f, EdgeAlpha = 0.85f;
        /// <summary>The map panel's share bar in rem (.mapShare height 6 rem, .mapShareSeg + .mapShareSeg margin 2 rem; the edges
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
        public const int OpRect = 1, OpText = 2, OpMark = 3, OpLine = 4, OpDisc = 5, OpTri = 6, OpGrain = 7;
        /// <summary>A place badge (PosterPictos): x, y its top-left corner, side, glyph id.</summary>
        public const int OpPicto = 8;
        /// <summary>The key's place glyphs (PosterPaint.KeyPictos, drawn after the badge rows are placed): the scan's glyph mask, the words'
        /// first string slot (+ id), the key's x and width, the left half's width, the left column's next row y, the key's first row y, the row
        /// height, the body text size, the scale k, the left half's rows and the ink (packed 0xRRGGBB).</summary>
        public const int OpKeyPictos = 9;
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

        /// <summary>The sheet's paper colors as the art style has them. The layouts are written in Classic's; the names on the painting, the trail
        /// inks and the marks keep theirs.</summary>
        public static void Dress(List<float> c, in PanoramaStyle look)
        {
            for (int at = 0; at + Stride <= c.Count; at += Stride)
            {
                int rgb = (int)c[at] switch { OpRect => 5, OpText => 8, OpLine => 6, OpDisc => 4, OpTri => 7, _ => 0 };
                if (rgb == 0)
                    continue;
                var was = new float3(c[at + rgb], c[at + rgb + 1], c[at + rgb + 2]);
                float3 now = was.Equals(PanoPaper) ? look.Paper : was.Equals(BandRule) ? look.Rule : was.Equals(BandTrack) ? look.Track : was.Equals(BandDim) ? look.Dim : was;
                c[at + rgb] = now.x;
                c[at + rgb + 1] = now.y;
                c[at + rgb + 2] = now.z;
            }
        }

        /// <summary>A place badge (Pictos id) with its top-left corner at x, y and side px.</summary>
        public static void Picto(List<float> c, int id, float x, float y, float side) => Cmd(c, OpPicto, x, y, side, id);

        /// <summary>The key's place glyphs (OpKeyPictos), laid out by PosterPaint.KeyPictos from the glyphs the placed rows drew.</summary>
        public static void KeyPictos(List<float> c, int mask, int slot0, float keyX, float keyW, float leftW, float leftY, float keyTop, float rowH, float bodyPx,
            float k, int leftRows, float3 ink) =>
            Cmd(c, OpKeyPictos, mask, slot0, keyX, keyW, leftW, leftY, keyTop, rowH, bodyPx, k, leftRows, PackRgb(ink));

        /// <summary>A color as one float (0xRRGGBB; exact under 2^24).</summary>
        public static float PackRgb(float3 c) => ((int)math.round(c.x) << 16) | ((int)math.round(c.y) << 8) | (int)math.round(c.z);

        // ---- what the picture says (filled on the main thread from the hub's rows; the host fills it from a scene) ---------------------------------

        /// <summary>One row of the key: a rating mark (shape, color) and its word.</summary>
        public struct KeyRow
        {
            public int Shape;
            public float3 Color;
            public string Word;
        }

        /// <summary>One lift table row: the texts of its five columns (Capacity: the rated one, "–" for an unfinished lift).</summary>
        public struct LiftRow
        {
            public string Name, Type, Length, Ride, Capacity;
        }

        /// <summary>The lift type word with its seat count ("4-seat detachable"): fmt has {SEATS} and {TYPE}. No seat count
        /// (0 or less) gives the plain word.</summary>
        public static string TypeText(string fmt, string typeWord, int seats) =>
            seats > 0 ? fmt.Replace("{SEATS}", seats.ToString("0", System.Globalization.CultureInfo.InvariantCulture))
                .Replace("{TYPE}", (typeWord ?? "").ToLower(System.Globalization.CultureInfo.CurrentCulture)) : typeWord ?? "";

        /// <summary>The map's summit: the highest top of any trail it lists. <paramref name="runSummitM"/> (the area's Vertical drop starts there)
        /// leaves the cat tracks out, and the trail table does not. NaN stays NaN: an area without a rated trail has no heights.</summary>
        public static float SummitOf(float runSummitM, IReadOnlyList<float3> lengthTopBottom)
        {
            float top = runSummitM;
            for (int i = 0; !float.IsNaN(runSummitM) && i < lengthTopBottom.Count; i++)
                if (math.isfinite(lengthTopBottom[i].y))
                    top = math.max(top, lengthTopBottom[i].y);
            return top;
        }

        /// <summary>The longest trail of the trail table (hubRules.ts mountainFacts counts the same rows: cat tracks too), -1 = none.</summary>
        public static float LongestOf(IReadOnlyList<float3> lengthTopBottom)
        {
            float longest = -1f;
            for (int i = 0; i < lengthTopBottom.Count; i++)
                if (lengthTopBottom[i].x > longest)
                    longest = lengthTopBottom[i].x;
            return longest;
        }

        /// <summary>Summit minus base as both print (trailMapRules.ts frameVerticalM), -1 without them.</summary>
        public static float VerticalOf(float summitM, float baseM, float unitsPerMeter) =>
            math.isfinite(summitM) && math.isfinite(baseM) && summitM >= baseM ? PrintSheet.Drop(summitM, baseM, unitsPerMeter) : -1f;

        /// <summary>A lift's capacity cell: fmt has {CAP}; a value under 0 (no complete lift) gives the dash.</summary>
        public static string CapacityText(string fmt, float perHour, System.Globalization.CultureInfo inv, string dash) =>
            perHour >= 0f ? fmt.Replace("{CAP}", math.round(perHour).ToString("#,0", inv)) : dash;

        public sealed class Facts
        {
            public string Area = "", Title = "Trail map", Safety = "Stay off closed trails.", North = "N";
            /// <summary>The ski area's resort stars, 0 to 5: a row under its name (Stars).</summary>
            public int Stars;
            /// <summary>The season line from the game's calendar ("Winter 2031-32", SeasonText); empty = none (no line is drawn).</summary>
            public string Season = "";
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
            /// <summary>The place glyphs the key names (bit = Pictos id; known on the trigger frame, the band's height depends on it) and
            /// their words by id. Two to a key row, under the lift line.</summary>
            public int PictoMask;
            public readonly string[] PictoWords = new string[Pictos.Count];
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
        /// (the lift table has five columns and takes the room), the type sizes, and the lift table's plan (sub-columns, rows).
        /// ContentH is the tallest column; the band is ContentH plus a margin above and below (BandHeight).</summary>
        public struct BandLayout
        {
            public float K, Margin, Gutter, ColW, TitleW, StatsW, KeyW, LiftsW;
            public float TitleX, StatsX, KeyX, LiftsX;
            public float SectionPx, ValuePx, LabelPx, BodyPx, TitlePx, SubtitlePx, RowH, ShareH, HeadH, StatRowH, StatGap, SubGap;
            public float TitleH, StatsH, KeyH, LiftsH, ContentH;
            public int LiftCols, LiftPerCol, LiftShown;
            public bool LiftMore;
        }

        /// <summary>The column widths in units of the stats column (they sum to 4, so the four still fill the width).</summary>
        public const float TitleShare = 0.75f, StatsShare = 1f, KeyShare = 0.8f, LiftsShare = 1.45f;
        /// <summary>With the title on the painting the title column is narrow (it holds the season head and the safety line) and the
        /// others take the room (the shares still sum to 4).</summary>
        public const float CartTitleShare = 0f, CartStatsShare = 1.15f, CartKeyShare = 0.95f, CartLiftsShare = 1.9f;

        /// <summary>The lift table's column shares (name, type, length, ride, capacity; they sum to 1). Two sub-columns give the
        /// type text more room (it carries the seat count).</summary>
        public static readonly float[] LiftShares1 = { 0.34f, 0.20f, 0.14f, 0.14f, 0.18f }, LiftShares2 = { 0.26f, 0.29f, 0.13f, 0.13f, 0.19f };

        /// <summary>The band's metrics at width w (no facts: positions and sizes only).</summary>
        public static BandLayout MetricsOf(int w, bool cartouche = false)
        {
            float k = w / (float)PosterW;
            var b = new BandLayout { K = k, Margin = 56f * k, Gutter = 72f * k };
            b.ColW = (w - 2f * b.Margin - (cartouche ? 2f : 3f) * b.Gutter) / 4f;   // one share unit = the stats column (no title column with the cartouche)
            b.TitleW = b.ColW * (cartouche ? CartTitleShare : TitleShare);
            float statsW = b.ColW * (cartouche ? CartStatsShare : StatsShare);
            b.KeyW = b.ColW * (cartouche ? CartKeyShare : KeyShare);
            b.LiftsW = b.ColW * (cartouche ? CartLiftsShare : LiftsShare);
            b.StatsW = statsW;
            b.TitleX = b.Margin;
            b.StatsX = b.TitleX + b.TitleW + (cartouche ? 0f : b.Gutter);
            b.KeyX = b.StatsX + statsW + b.Gutter;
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
        public static BandLayout PlanBand(Facts f, int w, bool cartouche = false)
        {
            BandLayout b = MetricsOf(w, cartouche);
            b.TitleH = b.HeadH + b.TitlePx * 0.78f + b.SubtitlePx * 1.45f + b.BodyPx * 2.2f + b.BodyPx * 0.3f;   // the season head over the three lines
            b.StatsH = b.HeadH + b.ShareH + b.StatGap + 2f * b.StatRowH + b.StatGap * 0.8f;
            b.KeyH = b.HeadH + b.RowH * (KeyRows(f.Key.Count + 1 + f.Services.Count, PictoRows(f.PictoMask)) + 1);   // + the safety line (under the key when the title is on the painting)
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

        /// <summary>The export reserve guard's count of exports in a row that grew the Unity reserve
        /// by more than limitMb. The first export of a game may grow it (count 0); a later one adds 1 when it grew, else the count restarts.
        /// One growth after a grade scheme, unit or season change is a one-time re-reserve, not a leak; two in a row warn (ReserveWarn).</summary>
        public static int ReserveStreak(int saved, double grewMb, int streak, double limitMb) => saved <= 1 ? 0 : grewMb > limitMb ? streak + 1 : 0;

        /// <summary>How far an export's ending Unity reserve (bytes) is above the highest ending of the exports before it, in MB (0 when
        /// none is above, or for the first export, highBytes 0). Ending reserves of 3,659 / 3,556 / 3,659 / 3,659 MB give 0 each time after the first.</summary>
        public static double ReserveRiseMb(long reservedBytes, long highBytes) => highBytes <= 0 ? 0.0 : math.max(0.0, (reservedBytes - highBytes) / 1048576.0);

        public const int ReserveWarnStreak = 2;
        public static bool ReserveWarn(int streak) => streak >= ReserveWarnStreak;

        /// <summary>The European classes the key lists (index = EuClass 1..5; 0 unused): those the area's trails have, by
        /// the trails per band and how many Green-band trails show green (units.ts euCounts, the hub legend's twin). No row or no trail: all five.</summary>
        public static bool[] EuClassesShown(bool hasRow, int flat, int green, int euGreen, int blue, int black, int doubleBlack)
        {
            int g = math.min(math.max(0, green), math.max(0, euGreen));
            int[] n = { math.max(0, flat), g, math.max(0, green) - g, math.max(0, blue), math.max(0, black), math.max(0, doubleBlack) };
            bool any = hasRow && n[1] + n[2] + n[3] + n[4] + n[5] > 0;
            var shown = new bool[6];
            for (int c = 1; c <= 5; c++)
                shown[c] = !any || n[c] > 0;
            return shown;
        }

        /// <summary>The North American bands the key lists (index = SlopeBand 1..4, Easy ..
        /// Experts only; 0 unused): those the area's trails have. No row or no rated trail: all four (an empty legend reads as broken).
        /// Twin of units.ts naBandsShown.</summary>
        public static bool[] NaBandsShown(bool hasRow, int green, int blue, int black, int doubleBlack)
        {
            int[] n = { 0, math.max(0, green), math.max(0, blue), math.max(0, black), math.max(0, doubleBlack) };
            bool any = hasRow && n[1] + n[2] + n[3] + n[4] > 0;
            var shown = new bool[5];
            for (int b = 1; b <= 4; b++)
                shown[b] = !any || n[b] > 0;
            return shown;
        }

        /// <summary>The place glyphs the key names (one glyph and its word to a row).</summary>
        public static int PictoRows(int mask)
        {
            int n = 0;
            for (int id = 0; id < Pictos.Count; id++)
                if ((mask & (1 << id)) != 0)
                    n++;
            return n;
        }

        /// <summary>The key's rows. The ratings, the lift line and the services (<paramref name="left"/> rows) fill the left half,
        /// the place glyphs (<paramref name="glyphs"/>) the right half; glyphs past the left half's rows flow into the left half under the services
        /// (one list in two columns, read down then across), so the band grows half a row per extra glyph, not a row (PT-key).</summary>
        public static int KeyRows(int left, int glyphs) => glyphs <= left ? left : (left + glyphs + 1) / 2;

        /// <summary>The poster band's height for these facts (px at the poster's width, even, MinBandH..MaxBandH).</summary>
        public static int BandHeight(Facts f)
        {
            BandLayout b = PlanBand(f, PosterW);
            int h = (int)math.ceil(b.ContentH + 2f * b.Margin);
            return math.clamp(h + (h & 1), MinBandH, MaxBandH);
        }

        // ---- The printed sheet (warm paper with grain, a double neatline, the accent ink, the title cartouche on the painting) ----------------------

        /// <summary>The accent ink: the lift maroon (--hubPanoLiftInk). Section heads, lift names, the emblem, the season line.</summary>
        public static readonly float3 Accent = PanoLiftInk;

        /// <summary>The season line: the winter's years as "2031-32" (the winter spans the new year) or "2031" (it does not), in
        /// <paramref name="fmt"/> ({YEARS}). <paramref name="seasonKey"/> is the ski season's year (SkiMoneyRules.SeasonKeyOfDate on the
        /// game's calendar, read on the main thread), <paramref name="firstMonth"/> its first calendar month (1..12), winterStart / winterEnd the
        /// climate's winter in normalized year time (SnowLineRules.WinterWindow: the end is past 1 when the winter wraps the year).</summary>
        public static string SeasonText(string fmt, int seasonKey, int firstMonth, float winterStart, float winterEnd)
        {
            if (string.IsNullOrEmpty(fmt) || fmt.IndexOf("{YEARS}", StringComparison.Ordinal) < 0)
                return "";
            float ws = winterStart - math.floor(winterStart);
            int winterMonth = math.clamp((int)math.floor(ws * 12f) + 1, 1, 12);
            int y0 = seasonKey + (winterMonth >= math.clamp(firstMonth, 1, 12) ? 0 : 1);
            bool wraps = winterEnd > 1.0001f;
            string years = wraps ? y0.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "-" +
                                   ((y0 + 1) % 100).ToString("00", System.Globalization.CultureInfo.InvariantCulture)
                                 : y0.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
            return fmt.Replace("{YEARS}", years);
        }

        /// <summary>The skyline bins: the painting's width cut into this many bins, each holding the highest row of terrain (or synthesized
        /// range) in it.</summary>
        public const int HorizonBinCount = 128;

        /// <summary>The top of the terrain per bin (rows from the painting's top; h = no ground in the bin). <paramref name="sky"/> is the
        /// Skyline pass's first ground row per column (PanoramaWork.Sky), <paramref name="synth"/> whether SynthRidges painted distant ranges
        /// (their crests are replayed from the same profile and the 30 % row). A thin real far band is painted as the foot of a range
        /// (FarBand): with <paramref name="depth"/> (the march's depth by pixel index) and <paramref name="beyond"/> its crest is replayed too;
        /// without, FarBandPeak of the height is taken off every column that has ground. Pure: the export (the paint thread, before Sky is released)
        /// and the host run this same function.</summary>
        public static float[] HorizonBins(float[] sky, int w, int h, bool synth, Func<int, float> depth = null, float beyond = 0f)
        {
            var top = new float[HorizonBinCount];
            for (int b = 0; b < top.Length; b++)
                top[b] = h;
            if (sky == null || w <= 0 || h <= 0 || sky.Length < w)
                return top;
            float baseY = 0f;
            if (synth)
            {
                var rows = new List<float>();
                for (int x = 0; x < w; x++)
                    if ((int)sky[x] < h)
                        rows.Add(sky[x]);
                if (rows.Count > 0)
                {
                    rows.Sort();
                    baseY = rows[(int)(rows.Count * 0.3f)];
                }
                else
                    synth = false;
            }
            float[] rise = null;
            if (depth != null)
            {
                // FarBand's weight per column (a thin real band beyond the resort), smoothed over w / 60 columns, and its crest
                var raw = new float[w];
                for (int x = 0; x < w; x++)
                {
                    int y = (int)math.min(sky[x], h), e = y;
                    float thick = PanoramaPasses.FarBandFull * h;
                    while (e < h && e - y <= thick && !PanoramaRules.IsSky(depth(e * w + x)) && depth(e * w + x) > beyond)
                        e++;
                    raw[x] = y < h && e > y && e < h ? 1f - math.smoothstep(PanoramaPasses.FarBandThin * h, PanoramaPasses.FarBandFull * h, e - y) : 0f;
                }
                rise = new float[w];
                int rad = math.max(2, w / 60);
                for (int x = 0; x < w; x++)
                {
                    float sum = 0f;
                    int n = 0;
                    for (int q = -rad; q <= rad; q++)
                        if (x + q >= 0 && x + q < w)
                        {
                            sum += raw[x + q];
                            n++;
                        }
                    float wgt = sum / n;
                    rise[x] = wgt > 0.01f ? h * PanoramaPasses.FarBandPeak * wgt * PanoramaRules.SynthRidgeProfile(x / (float)w, 1, 71u) : 0f;
                }
            }
            for (int x = 0; x < w; x++)
            {
                float t = math.min(sky[x], h);
                bool ground = t < h;
                if (synth)
                {
                    float fx = x / (float)w;
                    for (int layer = 0; layer < PanoramaRules.SynthLayers; layer++)
                    {
                        float lt = layer / (PanoramaRules.SynthLayers - 1f);
                        float lift = math.lerp(PanoramaRules.SynthFarLift, PanoramaRules.SynthNearLift, lt);
                        float amp = math.lerp(PanoramaRules.SynthFarAmp, PanoramaRules.SynthNearAmp, lt);
                        t = math.min(t, baseY - h * (lift + amp * PanoramaRules.SynthRidgeProfile(fx, layer, 61u + (uint)layer)));
                    }
                    ground = true;
                }
                if (ground)
                    t = math.max(0f, t - (rise != null ? rise[x] : h * PanoramaPasses.FarBandPeak));
                int bin = math.min(top.Length - 1, (int)((long)x * top.Length / w));
                top[bin] = math.min(top[bin], t);
            }
            return top;
        }

        /// <summary>Does the segment a-b cross the box [-hw, hw] x [-hh, hh] (box frame)? Liang-Barsky clipping. Burst-safe: the poster job
        /// (PosterWork) calls it too.</summary>
        public static bool SegmentInBox(float2 a, float2 b, float hw, float hh)
        {
            float t0 = 0f, t1 = 1f;
            float2 d = b - a;
            for (int e = 0; e < 4; e++)
            {
                float pv = e == 0 ? -d.x : e == 1 ? d.x : e == 2 ? -d.y : d.y;
                float qv = e == 0 ? a.x + hw : e == 1 ? hw - a.x : e == 2 ? a.y + hh : hh - a.y;
                if (math.abs(pv) < 1e-6f)
                {
                    if (qv < 0f)
                        return false;
                    continue;
                }
                float t = qv / pv;
                if (pv < 0f) t0 = math.max(t0, t);
                else t1 = math.min(t1, t);
                if (t0 > t1)
                    return false;
            }
            return true;
        }

        /// <summary>The cartouche's layout at one scale (px): the plate's size and its rows.</summary>
        public struct CartoucheLayout
        {
            public float Scale, Name, Pad, PadX, W, H, Emblem, Sub, SeasonPx, K;
        }

        /// <summary>Shares of the painting's height: the area name's size, and the cartouche's widest share of the width.</summary>
        public const float CartoucheNameShare = 0.052f, CartoucheMaxWidthShare = 0.36f;
        /// <summary>The scales the cartouche tries, large first.</summary>
        public static readonly float[] CartoucheScales = { 1f, 0.82f, 0.66f };

        public static CartoucheLayout CartoucheLayoutOf(string area, string title, string season, int w, int paintH, float scale)
        {
            float n = paintH * CartoucheNameShare * scale;
            var c = new CartoucheLayout { Scale = scale, Name = n, Pad = n * 0.34f, PadX = n * 0.55f, Emblem = n * 0.62f, Sub = n * 0.44f, SeasonPx = n * 0.27f, K = paintH / 1900f };
            // the plate fits its words (an estimate: Overpass bold averages under 0.6 em a character; the text still shrinks to the plate)
            float wide = math.max((area ?? "").Length * 0.6f * n, n * 3.4f);
            c.W = math.min(wide + 2f * c.PadX, w * CartoucheMaxWidthShare);
            float h = c.Pad + n * 1.0f + n * 0.12f + c.Emblem + n * 0.1f + c.Sub * 1.3f;
            if (!string.IsNullOrEmpty(season))
                h += c.SeasonPx * 1.45f;
            c.H = h + c.Pad * 0.9f;
            return c;
        }

        /// <summary>Is the plate's box free: its columns' sky (the skyline bins) clear under it, the compass, every visible trail and lift
        /// line and every visible elevation spot clear of it by a name's width. <paramref name="lines"/> / <paramref name="spots"/> are the
        /// overlay records (map units over the painting).</summary>
        public static bool CartoucheFree(float x0, float y0, float cw, float ch, int w, int paintH, float[] horizon, float[] lines, float[] spots,
            float4 compass, Lettering lt)
        {
            if (horizon == null || horizon.Length == 0 || x0 < 0f || y0 < 0f || x0 + cw > w || y0 + ch > paintH)
                return false;
            float pad = lt.NamePx * 1.2f;
            int n = horizon.Length;
            int b0 = math.clamp((int)math.floor((x0 - pad) / w * n), 0, n - 1), b1 = math.clamp((int)math.floor((x0 + cw + pad) / w * n), 0, n - 1);
            float need = y0 + ch + 0.02f * paintH;
            for (int b = b0; b <= b1; b++)
                if (horizon[b] < need)
                    return false;
            if (x0 - pad < compass.x + compass.z && x0 + cw + pad > compass.x && y0 - pad < compass.y + compass.w && y0 + ch + pad > compass.y)
                return false;
            float2 c = new float2(x0 + cw * 0.5f, y0 + ch * 0.5f);
            float hw = cw * 0.5f + pad, hh = ch * 0.5f + pad;
            if (lines != null)
            {
                int i = 0;
                while (i + 2 < lines.Length)
                {
                    int cnt = (int)lines[i + 2];
                    bool havePrev = false;
                    float2 prev = default;
                    for (int q = 0; q < cnt && i + 5 + 3 * q < lines.Length; q++)
                    {
                        bool vis = ((int)lines[i + 5 + 3 * q] & PanoramaPasses.FlagVisible) != 0;
                        float2 p = new float2(lines[i + 3 + 3 * q] * w / TrailMapRules.MapUnits, lines[i + 4 + 3 * q] * paintH / TrailMapRules.MapUnits) - c;
                        if (vis)
                        {
                            if (math.abs(p.x) <= hw && math.abs(p.y) <= hh)
                                return false;
                            if (havePrev && SegmentInBox(prev, p, hw, hh))
                                return false;
                        }
                        havePrev = vis;
                        prev = p;
                    }
                    i += 3 + 3 * math.max(0, cnt);
                }
            }
            if (spots != null)
            {
                float ex = lt.SpotPx * 7f, ey = lt.SpotPx * 2.5f;
                for (int i = 0; i + 4 < spots.Length; i += 5)
                {
                    if (spots[i + 4] < 0.5f)
                        continue;
                    float2 p = new float2(spots[i + 1] * w / TrailMapRules.MapUnits, spots[i + 2] * paintH / TrailMapRules.MapUnits) - c;
                    if (math.abs(p.x) <= cw * 0.5f + ex && math.abs(p.y) <= ch * 0.5f + ey)
                        return false;
                }
            }
            return true;
        }

        /// <summary>The title cartouche (call 7): a paper plate with a double border in the painting's top left corner (opposite the compass),
        /// the area's name large, the resort's skyline in the accent ink under it, "Trail map" and the season line. It takes the first scale
        /// that is free (CartoucheFree); false when no corner is free (the band carries the title then) and nothing is drawn. The reserved
        /// box is the plate, so no name is placed over it.</summary>
        public static bool Cartouche(List<float> cmd, List<string> strings, string area, string title, string season, int w, int paintH, float[] horizon,
            float[] resort, float[] lines, float[] spots, float4 compass, out float4 box, int stars = 0)
        {
            box = default;
            Lettering lt = LetteringOf(paintH);
            float inset = math.max(24f, lt.CompassPx * 0.3f);
            foreach (float scale in CartoucheScales)
            {
                CartoucheLayout c = CartoucheLayoutOf(area, title, season, w, paintH, scale);
                if (!CartoucheFree(inset, inset, c.W, c.H, w, paintH, horizon, lines, spots, compass, lt))
                    continue;
                DrawCartouche(cmd, strings, area, title, season, c, inset, inset, resort, paintH, stars);
                box = new float4(inset, inset, c.W, c.H);
                return true;
            }
            return false;
        }

        private static void DrawCartouche(List<float> cmd, List<string> strings, string area, string title, string season, CartoucheLayout c, float x0, float y0,
            float[] resort, int paintH, int stars)
        {
            float k = c.K, x1 = x0 + c.W, y1 = y0 + c.H;
            Rect(cmd, x0, y0, x1, y1, PanoPaper, 0.9f);
            Frame(cmd, x0, y0, x1, y1, 0f, math.max(2f, 3.2f * k), Ink, 0.9f);
            Frame(cmd, x0, y0, x1, y1, math.max(5f, 7f * k), math.max(1f, 1.5f * k), Accent, 0.9f);
            float cx = x0 + c.W * 0.5f, innerW = c.W - 2f * c.PadX;
            float y = y0 + c.Pad;
            Text(cmd, AddString(strings, area), cx, y + c.Name * 0.8f, innerW, c.Name, PosterText.WeightBold, AlignCenter, Ink);
            y += c.Name * 1.0f + c.Name * 0.12f;
            // the stars stand in the emblem's place: the plate has one size, so a star never costs it its free corner of the sky
            float star = c.Emblem * 0.8f;
            if (stars > 0)
                Stars(cmd, stars, cx - StarsWidth(stars, star) * 0.5f, y + c.Emblem * 0.5f, star, Accent);
            else
                Emblem(cmd, resort, paintH, x0 + c.PadX, x1 - c.PadX, y + c.Emblem, c.Emblem, math.max(1f, 2.4f * k));
            y += c.Emblem + c.Name * 0.1f;
            if (!string.IsNullOrEmpty(title))
                Text(cmd, AddString(strings, title), cx, y + c.Sub * 0.92f, innerW, c.Sub, DisplayWeight, AlignCenter, BandDim, track: 0.04f);
            y += c.Sub * 1.3f;
            if (!string.IsNullOrEmpty(season))
                Text(cmd, AddString(strings, season.ToUpperInvariant()), cx, y + c.SeasonPx * 0.95f, innerW, c.SeasonPx, PosterText.WeightBold, AlignCenter, Accent,
                    track: 0.14f);
        }

        /// <summary>A row of <paramref name="n"/> filled stars (0 to 5), each px high, from x on, their centers on y. A star is five triangles, each from a tip
        /// to the far corners of the middle: they overlap, so no seam shows.</summary>
        public static void Stars(List<float> cmd, int n, float x, float y, float px, float3 rgb)
        {
            float r = px * 0.5f, inner = r * 0.381966f;
            for (int i = 0; i < math.clamp(n, 0, MaxStars); i++)
            {
                var c = new float2(x + r + i * px * StarStep, y);
                for (int k = 0; k < 5; k++)
                {
                    float tip = math.PI * (-0.5f + 0.4f * k);
                    Tri(cmd, c + r * new float2(math.cos(tip), math.sin(tip)), c + inner * new float2(math.cos(tip + 0.6f * math.PI), math.sin(tip + 0.6f * math.PI)),
                        c + inner * new float2(math.cos(tip - 0.6f * math.PI), math.sin(tip - 0.6f * math.PI)), rgb);
                }
            }
        }

        public const int MaxStars = 5;
        private const float StarStep = 1.2f;
        public static float StarsWidth(int n, float px) => n > 0 ? px * (1f + (math.min(n, MaxStars) - 1) * StarStep) : 0f;

        /// <summary>Which emblem the cartouche draws. Default 1 (the line drawing). 0: the ski mountain's silhouette as a
        /// solid in the accent ink. 1: the same outline as a fine line over a light fill. (A field, so the host's renders can pick either.)</summary>
        public static int EmblemStyle = 1;

        /// <summary>The ski mountain's own top outline in the painting, per bin: the highest row of terrain the resort itself covers (the main
        /// height grid, not the distant backdrop; h = none in the bin). Pure: the export (the paint thread, before Depth is released) and the
        /// host run it. <paramref name="depth"/> is the march's depth by pixel index, <paramref name="beyond"/> the backdrop's start.</summary>
        public static float[] ResortBins(float[] sky, int w, int h, Func<int, float> depth, float beyond)
        {
            var top = new float[HorizonBinCount];
            for (int b = 0; b < top.Length; b++)
                top[b] = h;
            if (sky == null || depth == null || w <= 0 || h <= 0 || sky.Length < w)
                return top;
            for (int x = 0; x < w; x++)
            {
                int y = (int)math.min(sky[x], h);
                while (y < h)
                {
                    float d = depth(y * w + x);
                    if (!PanoramaRules.IsSky(d) && d <= beyond)
                        break;
                    y++;
                }
                if (y >= h)
                    continue;
                int bin = math.min(top.Length - 1, (int)((long)x * top.Length / w));
                top[bin] = math.min(top[bin], y);
            }
            return top;
        }

        /// <summary>The ski mountain's silhouette as the cartouche's emblem (accent ink), from the resort bins: the highest outline stands the
        /// full box height and the lowest at a twentieth of it, so peaks read as peaks. Columns of about 2.5 px between x0 and x1 on baseline
        /// y over a thin base rule. <paramref name="ground"/> is the value of a bin with no resort terrain (the painting's height).</summary>
        public static void Emblem(List<float> cmd, float[] resort, float ground, float x0, float x1, float baseY, float hMax, float rule)
        {
            if (resort == null || resort.Length < 2 || x1 <= x0)
                return;
            int n = resort.Length;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int b = 0; b < n; b++)
                if (resort[b] < ground)
                {
                    lo = math.min(lo, resort[b]);
                    hi = math.max(hi, resort[b]);
                }
            if (hi < lo)
            {
                lo = 0f;
                hi = ground;
            }
            float range = math.max(1f, hi - lo);
            int cols = math.max(8, (int)((x1 - x0) / 2.5f));
            float cw = (x1 - x0) / cols;
            var hs = new float[cols];
            for (int i = 0; i < cols; i++)
            {
                float u = (i + 0.5f) / cols * n - 0.5f;
                int b0 = math.clamp((int)math.floor(u), 0, n - 1), b1 = math.min(n - 1, b0 + 1);
                float top = math.lerp(math.min(resort[b0], hi), math.min(resort[b1], hi), math.saturate(u - b0));
                hs[i] = 0.05f + 0.95f * math.saturate((hi - top) / range);
            }
            var hp = new float[cols];
            for (int i = 0; i < cols; i++)
                hp[i] = (hs[math.max(0, i - 1)] + hs[i] * 2f + hs[math.min(cols - 1, i + 1)]) * 0.25f * hMax;
            if (EmblemStyle == 1)
            {
                for (int i = 0; i < cols; i++)
                    Rect(cmd, x0 + i * cw, baseY - hp[i], x0 + (i + 1) * cw, baseY, Accent, 0.16f);
                float lw = math.max(1.4f, rule * 0.9f);
                for (int i = 0; i + 1 < cols; i++)
                    Line(cmd, x0 + (i + 0.5f) * cw, baseY - hp[i], x0 + (i + 1.5f) * cw, baseY - hp[i + 1], lw, Accent);
            }
            else
                for (int i = 0; i < cols; i++)
                    Rect(cmd, x0 + i * cw, baseY - hp[i], x0 + (i + 1) * cw, baseY, Accent);
            Rect(cmd, x0, baseY, x1, baseY + rule, Accent);
        }

        /// <summary>A rectangular frame line: the band between the rectangle shrunk by <paramref name="inset"/> and by inset + thick.</summary>
        private static void Frame(List<float> cmd, float x0, float y0, float x1, float y1, float inset, float thick, float3 rgb, float alpha)
        {
            float a0 = x0 + inset, b0 = y0 + inset, a1 = x1 - inset, b1 = y1 - inset;
            Rect(cmd, a0, b0, a1, b0 + thick, rgb, alpha);
            Rect(cmd, a0, b1 - thick, a1, b1, rgb, alpha);
            Rect(cmd, a0, b0 + thick, a0 + thick, b1 - thick, rgb, alpha);
            Rect(cmd, a1 - thick, b0 + thick, a1, b1 - thick, rgb, alpha);
        }

        /// <summary>The thin double neatline round the whole sheet: an ink line, a pale wash, a finer ink line (call 6), drawn last. The
        /// painting's edge strips under it are reserved (<paramref name="reserved"/>), so no name runs into it.</summary>
        public const float NeatlineOuterInset = 10f, NeatlineThick = 3.4f, NeatlineWash = 7f, NeatlineInnerThick = 1.6f, NeatlineReserve = 26f;

        public static void Neatline(List<float> cmd, List<float> reserved, Size s)
        {
            float k = s.W / (float)PosterW;
            float o = NeatlineOuterInset * k, t = math.max(1.5f, NeatlineThick * k), wash = math.max(2f, NeatlineWash * k), ti = math.max(1f, NeatlineInnerThick * k);
            Frame(cmd, 0f, 0f, s.W, s.H, o + t, wash, PanoPaper, 0.55f);
            Frame(cmd, 0f, 0f, s.W, s.H, o, t, Ink, 0.88f);
            Frame(cmd, 0f, 0f, s.W, s.H, o + t + wash, ti, Ink, 0.8f);
            float r = NeatlineReserve * k;
            reserved.Add(0f); reserved.Add(0f); reserved.Add(s.W); reserved.Add(r);
            reserved.Add(0f); reserved.Add(s.PaintH - r); reserved.Add(s.W); reserved.Add(r);
            reserved.Add(0f); reserved.Add(0f); reserved.Add(r); reserved.Add(s.PaintH);
            reserved.Add(s.W - r); reserved.Add(0f); reserved.Add(r); reserved.Add(s.PaintH);
        }

        /// <summary>A faint paper grain over a rectangle: ONE command (the painter job draws the fibers, so the main thread builds no list of
        /// them). Short fibers, mostly a darker warm tone and some lighter, placed by a fixed hash: every export of the same size draws the
        /// same sheet.</summary>
        public static void Grain(List<float> cmd, float x0, float y0, float x1, float y1, float k) => Cmd(cmd, OpGrain, x0, y0, x1, y1, k);

        /// <summary>The fibers of a grain rectangle (OpGrain).</summary>
        public static int GrainCount(float x0, float y0, float x1, float y1) => (int)((x1 - x0) * (y1 - y0) / 1500f);

        /// <summary>One fiber of the grain: the state advances; its two end points, width, color and alpha. Pure and allocation free (the painter
        /// job and the host run it).</summary>
        public static void GrainFiber(ref uint s, float x0, float y0, float x1, float y1, float k, out float2 a, out float2 b, out float width, out float3 rgb, out float alpha)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            float fx = (s & 0xFFFFu) / 65536f;
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            float fy = (s & 0xFFFFu) / 65536f, fa = ((s >> 16) & 0xFFFFu) / 65536f;
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            float len = (3f + (s & 0xFFu) / 255f * 8f) * k, ang = fa * 3.14159f;
            bool dark = ((s >> 8) & 0xFFu) < 180u;
            float x = x0 + fx * (x1 - x0), y = y0 + fy * (y1 - y0);
            float dx = math.cos(ang) * len * 0.5f, dy = math.sin(ang) * len * 0.5f;
            a = new float2(x - dx, y - dy);
            b = new float2(x + dx, y + dy);
            width = math.max(1f, 1.1f * k);
            rgb = dark ? GrainDark : GrainLight;
            alpha = dark ? 0.07f : 0.3f;
        }

        public const uint GrainSeed = 0x9E3779B9u;

        /// <summary>A small pictogram of a stats cell (accent ink), centered at x, y, about s px: 0 summit (a peak), 1 base (a dot on a line),
        /// 2 vertical (a double arrow).</summary>
        public static void Pictogram(List<float> cmd, int kind, float x, float y, float s)
        {
            float h = s * 0.5f;
            switch (kind)
            {
                case 0:
                    Tri(cmd, new float2(x, y - h), new float2(x - h, y + h * 0.8f), new float2(x + h, y + h * 0.8f), Accent);
                    break;
                case 1:
                    Disc(cmd, x, y - h * 0.1f, h * 0.5f, Accent);
                    Rect(cmd, x - h, y + h * 0.65f, x + h, y + h * 0.65f + math.max(1.5f, s * 0.1f), Accent);
                    break;
                default:
                    Line(cmd, x, y - h * 0.6f, x, y + h * 0.6f, math.max(1.5f, s * 0.12f), Accent);
                    Tri(cmd, new float2(x, y - h), new float2(x - h * 0.55f, y - h * 0.3f), new float2(x + h * 0.55f, y - h * 0.3f), Accent);
                    Tri(cmd, new float2(x, y + h), new float2(x - h * 0.55f, y + h * 0.3f), new float2(x + h * 0.55f, y + h * 0.3f), Accent);
                    break;
            }
        }

        /// <summary>The band's commands (and their strings): the warm paper with its grain, a rule, the four columns. Returns the lift rows
        /// shown. <paramref name="cartouche"/>: the title sits on the painting (Cartouche placed), so the title column holds the season line
        /// and the safety line; otherwise it carries the area's name, "Trail map" and the safety line as before.</summary>
        public static int Band(Facts f, Size s, List<string> strings, List<float> cmd, bool cartouche = false)
        {
            BandLayout b = PlanBand(f, s.W, cartouche);
            float k = b.K, top = s.PaintH, bottom = s.H;
            Rect(cmd, 0, top, s.W, bottom, PanoPaper);
            Grain(cmd, 0, top, s.W, bottom, k);
            Rect(cmd, 0, top, s.W, top + math.max(2f, 4f * k), Accent);
            // the content sits in the middle of the band (the band is fitted to it; a clamp to MinBandH leaves even space above and below)
            float y0 = top + math.max(b.Margin, (bottom - top - b.ContentH) * 0.5f);

            // 1) title column. The season line is its head (the accent ink with its bar); with the cartouche it sits over the safety line
            float ty = y0;
            string head = !cartouche && !string.IsNullOrEmpty(f.Season) ? f.Season : "";
            if (cartouche)
            {
                // no title column: the cartouche carries the name and the season; the safety line sits under the key (below)
            }
            else if (head.Length > 0)
            {
                Head(cmd, strings, head, b, b.TitleX, y0, b.TitleW);
                ty = y0 + b.HeadH;
            }
            if (!cartouche)
            {
                ty += b.TitlePx * 0.78f;
                Text(cmd, AddString(strings, f.Area), b.TitleX, ty, b.TitleW, b.TitlePx, PosterText.WeightBold, AlignLeft, Ink);
                ty += b.SubtitlePx * 1.45f;
                Text(cmd, AddString(strings, f.Title), b.TitleX, ty, b.TitleW - StarsWidth(f.Stars, b.SubtitlePx), b.SubtitlePx, DisplayWeight, AlignLeft, BandDim);
                Stars(cmd, f.Stars, b.TitleX + b.TitleW - StarsWidth(f.Stars, b.SubtitlePx), ty - b.SubtitlePx * 0.35f, b.SubtitlePx, Accent);
                ty += b.BodyPx * 2.2f;
                Text(cmd, AddString(strings, f.Safety), b.TitleX, ty, b.TitleW, b.BodyPx, PosterText.WeightBold, AlignLeft, Ink);
            }

            // 2) stats: section title, the share bar, two lines of four cells (value over a small caps label, a pictogram for the heights)
            float sy = y0;
            Head(cmd, strings, f.StatsTitle, b, b.StatsX, sy, b.StatsW);
            sy += b.HeadH;
            int total = 0;
            foreach (int n in f.ShareCounts)
                total += math.max(0, n);
            Rect(cmd, b.StatsX, sy, b.StatsX + b.StatsW, sy + b.ShareH, BandTrack);
            if (total > 0)
                ShareBar(cmd, f, b.StatsX, sy, b.StatsW, b.ShareH, total);
            sy += b.ShareH + b.StatGap;
            float cellW = b.StatsW / 4f;
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 4; c++)
                {
                    int i = r * 4 + c;
                    float cx = b.StatsX + c * cellW, cy = sy + r * (b.StatRowH + b.StatGap * 0.8f);
                    float lbl = cy + b.ValuePx * 0.82f + b.LabelPx * 1.7f, icon = r == 0 && c < 3 ? b.LabelPx * 1.15f : 0f;
                    Text(cmd, AddString(strings, f.StatValue[i] ?? "–"), cx, cy + b.ValuePx * 0.82f, cellW - 16f * k, b.ValuePx, PosterText.WeightBold, AlignLeft, Ink);
                    if (icon > 0f)
                        Pictogram(cmd, c, cx + icon * 0.5f, lbl - b.LabelPx * 0.36f, icon);
                    Text(cmd, AddString(strings, (f.StatLabel[i] ?? "").ToUpperInvariant()), cx + (icon > 0f ? icon + 8f * k : 0f), lbl,
                        cellW - 16f * k - (icon > 0f ? icon + 8f * k : 0f), b.LabelPx, PosterText.WeightBold, AlignLeft, BandDim, track: 0.06f);
                }

            // 3) the key: the ratings in map words, the lift line, the services
            float ky = y0;
            Head(cmd, strings, f.KeyTitle, b, b.KeyX, ky, b.KeyW);
            ky += b.HeadH;
            float mark = b.BodyPx * 0.95f, wordX = b.KeyX + mark * 1.75f + 18f * k;
            // with place glyphs the key has two halves: the ratings, the lift line and the services left, the glyphs right
            bool halves = f.PictoMask != 0;
            float leftW = halves ? b.KeyW * 0.5f - 12f * k : b.KeyW, keyTop = ky;
            foreach (KeyRow row in f.Key)
            {
                float cy = ky + b.RowH * 0.5f;
                Mark(cmd, row.Shape, b.KeyX + MarkWidth(row.Shape, mark) * 0.5f, cy, mark, row.Color, math.max(1f, 2f * k));
                Text(cmd, AddString(strings, row.Word), wordX, cy + b.BodyPx * 0.36f, b.KeyX + leftW - wordX, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                ky += b.RowH;
            }
            {
                float cy = ky + b.RowH * 0.5f;
                Line(cmd, b.KeyX, cy, b.KeyX + mark * 1.75f, cy, math.max(2f, 6f * k), Lift);
                Text(cmd, AddString(strings, f.LiftWord), wordX, cy + b.BodyPx * 0.36f, b.KeyX + leftW - wordX, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                ky += b.RowH;
            }
            foreach (string sv in f.Services)
            {
                float cy = ky + b.RowH * 0.5f;
                Text(cmd, AddString(strings, sv), b.KeyX, cy + b.BodyPx * 0.36f, leftW, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                ky += b.RowH;
            }
            // the place glyphs, one to a row (the badge and its word), in id order: first under the services when they outnumber the left
            // half's rows (KeyRows: one list in two columns), then down the right half. Drawn by PosterPaint.KeyPictos after
            // the badge rows are placed, so the key names only the glyphs the picture drew; the band keeps room for the scan's glyphs (f.PictoMask)
            int glyphs = PictoRows(f.PictoMask), rows = KeyRows(f.Key.Count + 1 + f.Services.Count, glyphs), inLeft = math.max(0, glyphs - rows);
            if (halves)
            {
                int slot0 = strings.Count;
                for (int id = 0; id < Pictos.Count; id++)
                    AddString(strings, f.PictoWords[id] ?? "");
                KeyPictos(cmd, f.PictoMask, slot0, b.KeyX, b.KeyW, leftW, ky, keyTop, b.RowH, b.BodyPx, k, f.Key.Count + 1 + f.Services.Count, Ink);
            }
            float py = keyTop + b.RowH * math.max(0, glyphs - inLeft);
            ky += b.RowH * inLeft;
            ky = math.max(ky, py);
            if (cartouche)
                Text(cmd, AddString(strings, f.Safety), b.KeyX, ky + b.RowH * 0.5f + b.BodyPx * 0.36f + b.RowH * 0.15f, b.KeyW, b.BodyPx, PosterText.WeightBold, AlignLeft, Ink);

            // 4) the lift table: name (accent), type, length, ride time, capacity; faint zebra rows; two sub-columns when the lifts need them
            float ly = y0;
            Head(cmd, strings, f.LiftsTitle, b, b.LiftsX, ly, b.LiftsW);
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
                Text(cmd, AddString(strings, f.HeadName.ToUpperInvariant()), x, hy, wName - 12f * k, b.LabelPx, PosterText.WeightBold, AlignLeft, BandDim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadType.ToUpperInvariant()), x + wName, hy, wType - 12f * k, b.LabelPx, PosterText.WeightBold, AlignLeft, BandDim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadLength.ToUpperInvariant()), x + eLen - 12f * k, hy, wLen - 12f * k, b.LabelPx, PosterText.WeightBold,
                    AlignRight, BandDim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadRide.ToUpperInvariant()), x + eRide - 12f * k, hy, wRide - 12f * k, b.LabelPx, PosterText.WeightBold, AlignRight, BandDim, track: 0.06f);
                Text(cmd, AddString(strings, f.HeadCapacity.ToUpperInvariant()), x + colW, hy, wCap - 8f * k, b.LabelPx, PosterText.WeightBold, AlignRight, BandDim, track: 0.06f);
                Rect(cmd, x, ly + b.RowH - math.max(1f, 2f * k), x + colW, ly + b.RowH, BandRule);
                for (int r = 0; r < perCol; r++)
                {
                    int i = c * perCol + r;
                    float ry = ly + b.RowH * (r + 1), by = ry + b.RowH * 0.5f + b.BodyPx * 0.36f;
                    if (b.LiftMore && i == cols * perCol - 1)
                    {
                        Text(cmd, AddString(strings, f.MoreLifts(f.Lifts.Count - shown)), x, by, colW, b.BodyPx, PosterText.WeightRegular, AlignLeft, BandDim);
                        break;
                    }
                    if (i >= shown)
                        break;
                    if ((r & 1) == 1)
                        Rect(cmd, x - 8f * k, ry, x + colW + 4f * k, ry + b.RowH, Accent, ZebraAlpha);
                    LiftRow lr = f.Lifts[i];
                    Text(cmd, AddString(strings, lr.Name), x, by, wName - 12f * k, b.BodyPx, PosterText.WeightBold, AlignLeft, Accent);
                    Text(cmd, AddString(strings, lr.Type), x + wName, by, wType - 12f * k, b.BodyPx, PosterText.WeightRegular, AlignLeft, Ink);
                    Text(cmd, AddString(strings, lr.Length), x + eLen - 12f * k, by, wLen - 12f * k, b.BodyPx, PosterText.WeightRegular, AlignRight, Ink);
                    Text(cmd, AddString(strings, lr.Ride), x + eRide - 12f * k, by, wRide - 12f * k, b.BodyPx, PosterText.WeightRegular, AlignRight, Ink);
                    Text(cmd, AddString(strings, lr.Capacity ?? "–"), x + colW, by, wCap - 8f * k, b.BodyPx, PosterText.WeightRegular, AlignRight, Ink);
                }
            }
            return shown;
        }

        /// <summary>The alpha of the lift table's zebra rows (the accent ink over the paper).</summary>
        public const float ZebraAlpha = 0.07f;

        /// <summary>A section head: small caps in the accent ink and a short accent bar under it.</summary>
        private static void Head(List<float> cmd, List<string> strings, string text, BandLayout b, float x, float y, float maxW)
        {
            Text(cmd, AddString(strings, text.ToUpperInvariant()), x, y + b.SectionPx * 0.8f, maxW, b.SectionPx, PosterText.WeightBold, AlignLeft, Accent, track: 0.08f);
            float by = y + b.SectionPx * 1.15f;
            Rect(cmd, x, by, x + math.min(maxW, 72f * b.K), by + math.max(2f, 4f * b.K), Accent);
        }

        /// <summary>The share bar as the map panel draws it (hub.module.scss .mapShare): one segment per rating, its width by count, a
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
        public const float NeedleShare = 0.5f, NeedleHalfShare = 0.15f, NorthAtShare = 0.68f, NorthPxShare = 0.38f;   // keeps the N off the rim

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
        public static float4 TitlePlate(List<float> cmd, List<string> strings, string area, string title, int paintH, float maxW, int stars = 0)
        {
            float k = paintH / 1080f;
            float big = 30f * k, small = 17f * k, pad = 14f * k;
            // the plate fits its words (an estimate: Overpass averages under 0.62 em bold and 0.55 em regular a character; the text still
            // shrinks to the plate when a name runs wider)
            float starW = StarsWidth(stars, small);
            float fit = math.max((area ?? "").Length * 0.62f * big, (title ?? "").Length * 0.55f * small + starW + small) + 2f * pad + 4f * k;
            float w = math.clamp(fit, 180f * k, math.min(maxW, 520f * k)), h = big * 1.1f + small * 1.5f + 2f * pad;
            float x0 = 16f * k, y0 = 16f * k;
            Rect(cmd, x0, y0, x0 + w, y0 + h, PanoPaper, 0.9f);
            Rect(cmd, x0, y0, x0 + math.max(2f, 4f * k), y0 + h, Ink);
            Text(cmd, AddString(strings, area), x0 + pad + 4f * k, y0 + pad + big * 0.8f, w - 2f * pad, big, PosterText.WeightBold, AlignLeft, Ink);
            Text(cmd, AddString(strings, title), x0 + pad + 4f * k, y0 + pad + big * 1.1f + small * 1.1f, w - 2f * pad - starW, small, PosterText.WeightRegular, AlignLeft, Dim);
            Stars(cmd, stars, x0 + w - pad - starW, y0 + pad + big * 1.1f + small * 0.75f, small, Accent);
            return new float4(x0, y0, w, h);
        }

        // ---- label placement (PosterPaint.PlaceLabels) ------------------------------------

        /// <summary>A name never turns steeper than this (degrees from horizontal); a steeper stretch takes the name flat beside it.</summary>
        public const float MaxAngle = 40f;
        /// <summary>A stretch may bend this share of the box height off its chord and still carry a straight name.</summary>
        public const float BendShare = 0.6f;
        public const int FlatTries = 16;

        // ---- The back side inset (the trails the main view hides, painted from their own side) ---------------------------------------

        /// <summary>The inset's widths (shares of the picture's width, the largest first) and its picture's aspect (width over height).</summary>
        public static readonly float[] InsetShares = { 0.30f, 0.26f, 0.22f };
        public const float InsetAspect = 2.0f;

        /// <summary>The inset's box (X, Y, W, H px: the paper border included), its picture (PicX, PicY and the integer PicW x PicH the second
        /// painting is made at), the heading's size and the border's width.</summary>
        public struct InsetLayout
        {
            public float X, Y, W, H, PicX, PicY, HeadPx, Pad, K;
            public int PicW, PicH;
        }

        public static InsetLayout InsetLayoutOf(int w, int paintH, float share)
        {
            float k = paintH / 1900f, ow = math.floor(w * share);
            float pad = math.max(6f, 12f * k), head = math.max(14f, paintH * 0.02f);
            int pw = (int)math.floor(ow - 2f * pad);
            pw -= pw & 1;
            int ph = (int)math.floor(pw / InsetAspect);
            ph -= ph & 1;
            return new InsetLayout { W = ow, H = ph + 2f * pad + head * 1.6f, PicW = pw, PicH = ph, Pad = pad, HeadPx = head, K = k };
        }

        /// <summary>Where the inset goes: the sky corner opposite the cartouche (with the cartouche top left: top right under the
        /// compass, then left of the compass; without it: top left first), the largest share first. A box is free when it sits in the painting,
        /// off the compass and the cartouche, and off every visible trail and lift line and elevation spot by a name's height (CartoucheFree
        /// without the sky test: the inset may cover far terrain, never a line). False when no box is free (no inset; the export logs it).</summary>
        public static bool InsetPlace(int w, int paintH, float4 compass, bool cart, float4 cbox, float[] lines, float[] spots, out InsetLayout lay)
        {
            Lettering lt = LetteringOf(paintH);
            float inset = math.max(24f, lt.CompassPx * 0.3f), gap = lt.NamePx * 1.3f;   // over CartoucheFree's own pad (1.2 name heights)
            float[] open = { float.MaxValue };
            foreach (float share in InsetShares)
            {
                lay = InsetLayoutOf(w, paintH, share);
                for (int c = 0; c < 3; c++)
                {
                    float x, y;
                    if (c == 0 && !cart) { x = inset; y = inset; }
                    else if (c == 0 || (c == 2 && !cart)) { x = w - inset - lay.W; y = compass.y + compass.w + gap; }
                    else if (c == 1) { x = compass.x - gap - lay.W; y = inset; }
                    else continue;
                    if (cart && x < cbox.x + cbox.z + gap && x + lay.W + gap > cbox.x && y < cbox.y + cbox.w + gap && y + lay.H + gap > cbox.y)
                        continue;
                    if (!CartoucheFree(x, y, lay.W, lay.H, w, paintH, open, lines, spots, compass, lt))
                        continue;
                    lay.X = math.floor(x);
                    lay.Y = math.floor(y);
                    lay.PicX = math.floor(lay.X + lay.Pad);   // whole pixels: the inset's painting is copied in row by row
                    lay.PicY = math.floor(lay.Y + lay.Pad + lay.HeadPx * 1.6f);
                    return true;
                }
            }
            lay = default;
            return false;
        }

        // ---- The part pictures beside the whole mountain (PanoramaParts) -------------------------------------------------------------

        /// <summary>The whole mountain's share of the painting's width beside the part pictures.</summary>
        public const float PartsMainShare = 0.56f;

        /// <summary>The part pictures' lettering against the whole mountain's.</summary>
        public const float PartsLetterShare = 0.86f;

        public static int PartsMainW(int w) => (int)math.floor(w * PartsMainShare) & ~1;

        /// <summary>Part picture <paramref name="i"/> of <paramref name="n"/> (2 to PanoramaParts.MaxParts) in the column right of the whole
        /// mountain: two share the column's height; of three the one with the most names takes its upper half and the others share the lower one;
        /// four stand two by two. Two side by side share the width by what they name
        /// (<paramref name="names"/>: each part's trails and lifts), so the fuller one keeps room for its names.</summary>
        public static InsetLayout PartLayoutOf(int w, int paintH, int n, int i, int[] names)
        {
            if (n == 3)
            {
                int top = names[1] > names[0] && names[1] >= names[2] ? 1 : names[2] > names[0] ? 2 : 0;
                names = top == 0 ? names : top == 1 ? new[] { names[1], names[0], names[2] } : new[] { names[2], names[0], names[1] };
                i = i == top ? 0 : i < top ? i + 1 : i;
            }
            float k = paintH / 1900f, gap = math.max(6f, 14f * k), edge = NeatlineReserve * k + gap;
            float x0 = PartsMainW(w) + gap, y0 = edge, cw = w - edge - x0, ch = paintH - 2f * edge;
            bool pair = n >= 4 || n == 3 && i > 0;
            int row = n == 2 ? i : n == 3 ? math.min(i, 1) : i / 2, col = !pair ? 0 : n == 3 ? i - 1 : i % 2;
            float h = math.floor((ch - gap) * 0.5f), bw = math.floor(cw), left = 0f;
            if (pair)
            {
                int a = i - col;
                left = math.floor((cw - gap) * math.clamp(names[a] / (float)math.max(1, names[a] + names[a + 1]), 0.38f, 0.62f));
                bw = col == 0 ? left : math.floor(cw - gap - left);
            }
            float pad = math.max(6f, 12f * k), head = math.max(14f, paintH * 0.02f);
            var lay = new InsetLayout { X = math.floor(x0 + col * (left + gap)), Y = math.floor(y0 + row * (h + gap)), W = bw, H = h, Pad = pad, HeadPx = head, K = k };
            lay.PicX = math.floor(lay.X + pad);
            lay.PicY = math.floor(lay.Y + pad + head * 1.6f);
            lay.PicW = (int)math.floor(lay.X + lay.W - pad - lay.PicX) & ~1;
            lay.PicH = (int)math.floor(lay.Y + lay.H - pad - lay.PicY) & ~1;
            return lay;
        }

        /// <summary>The side of the mountain a view at <paramref name="azDeg"/> shows (the face turned toward the viewer, opposite the view's
        /// direction), as an index into the eight sides (0 north, 1 northeast, ... 7 northwest; LocaleEN TRAIL_MAP_SIDE).</summary>
        public static int SideIndex(float azDeg) => (int)math.round(((azDeg + 180f) % 360f + 360f) % 360f / 45f) % 8;

        /// <summary>The inset's frame (the painting is already in the canvas): the paper border as four strips (commands draw after
        /// the names, so no strip covers the picture), a thin ink frame around the box and a finer one around the picture, the heading ("North
        /// side") in the accent's small caps over the picture, and a dashed arrow from <paramref name="from"/> (the shared top station in px;
        /// x below 0 = none) to the box's nearest edge, its head at the box.</summary>
        public static void DrawInset(List<float> cmd, List<string> strings, InsetLayout lay, string heading, float2 from)
        {
            float x0 = lay.X, y0 = lay.Y, x1 = lay.X + lay.W, y1 = lay.Y + lay.H, px1 = lay.PicX + lay.PicW, py1 = lay.PicY + lay.PicH, k = lay.K;
            Rect(cmd, x0, y0, x1, lay.PicY, PanoPaper);
            Rect(cmd, x0, py1, x1, y1, PanoPaper);
            Rect(cmd, x0, lay.PicY, lay.PicX, py1, PanoPaper);
            Rect(cmd, px1, lay.PicY, x1, py1, PanoPaper);
            Frame(cmd, x0, y0, x1, y1, 0f, math.max(2f, 2.6f * k), Ink, 0.9f);
            Frame(cmd, lay.PicX, lay.PicY, px1, py1, 0f, math.max(1f, 1.2f * k), Ink, 0.7f);
            Text(cmd, AddString(strings, (heading ?? "").ToUpperInvariant()), (x0 + x1) * 0.5f, lay.PicY - lay.HeadPx * 0.45f, lay.W - 2f * lay.Pad, lay.HeadPx,
                PosterText.WeightBold, AlignCenter, Accent, track: 0.1f);
            if (from.x < 0f)
                return;
            float2 to = new float2(math.clamp(from.x, x0, x1), math.clamp(from.y, y0, y1));
            float2 d = to - from;
            float len = math.length(d);
            float start = LetteringOf((int)(k * 1900f)).NamePx * 0.7f, head = math.max(10f, 22f * k);
            if (len < start + head * 2f)
                return;
            float2 u = d / len, n = new float2(-u.y, u.x);
            float width = math.max(2f, 3.4f * k), dash = math.max(8f, 20f * k), gap = math.max(6f, 13f * k);
            for (float t = start; t < len - head; t += dash + gap)
            {
                float2 a = from + u * t, b = from + u * math.min(t + dash, len - head);
                Line(cmd, a.x, a.y, b.x, b.y, width + math.max(2f, 4f * k), PanoPaper, 0.75f);
                Line(cmd, a.x, a.y, b.x, b.y, width, Accent);
            }
            float2 tip = to, back = to - u * head;
            Tri(cmd, tip, back + n * head * 0.5f, back - n * head * 0.5f, Accent);
        }

        /// <summary>The arrow's drawn stretch (DrawInset: from its start gap past the station to its head at the box),
        /// false when no arrow is drawn.</summary>
        public static bool ArrowPath(InsetLayout lay, float2 from, out float2 a, out float2 b)
        {
            a = b = float2.zero;
            if (from.x < 0f)
                return false;
            float2 to = new float2(math.clamp(from.x, lay.X, lay.X + lay.W), math.clamp(from.y, lay.Y, lay.Y + lay.H));
            float len = math.length(to - from);
            float start = LetteringOf((int)(lay.K * 1900f)).NamePx * 0.7f, head = math.max(10f, 22f * lay.K);
            if (len < start + head * 2f)
                return false;
            a = from + (to - from) / len * start;
            b = to;
            return true;
        }

        /// <summary>The side of the squares ArrowCorridor reserves along the arrow (px at the inset's scale K).</summary>
        public static float ArrowClearPx(float k) => math.max(14f, 30f * k);

        /// <summary>Reserves the arrow's corridor before the names are placed (squares of ArrowClearPx a side, one every
        /// side along the arrow: a diagonal line stays covered), so no name, pill or plate sits on the arrow.</summary>
        public static void ReserveArrow(List<float> reserved, InsetLayout lay, float2 from)
        {
            if (!ArrowPath(lay, from, out float2 a, out float2 b))
                return;
            float s = ArrowClearPx(lay.K), len = math.distance(a, b);
            int n = math.max(1, (int)math.ceil(len / s));
            for (int i = 0; i <= n; i++)
            {
                float2 p = math.lerp(a, b, i / (float)n);
                reserved.Add(p.x - s * 0.5f);
                reserved.Add(p.y - s * 0.5f);
                reserved.Add(s);
                reserved.Add(s);
            }
        }

        /// <summary>Beside an inset a numbered back-set trail keeps its plate only on the main picture (the inset names it).</summary>
        public static bool PlateOnly(bool inset, float[] hidden, int t, string number) =>
            inset && !string.IsNullOrEmpty(number) && PanoramaPasses.BackTrail(hidden, t);

        /// <summary>Does the inset's own view (its OvHidden copy) show enough of inset trail t to name it?</summary>
        public static bool InsetNamesTrail(float[] insetHidden, int t) => PanoramaPasses.TrailShare(insetHidden, t) >= PanoramaPasses.InsetNameShare;

        /// <summary>Does the inset's own view show inset lift l (its line over half, its base station)?</summary>
        public static bool InsetNamesLift(float[] insetHidden, int l) => !PanoramaPasses.LiftHidden(insetHidden, l);
    }
}
