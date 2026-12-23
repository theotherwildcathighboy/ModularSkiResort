// PosterText.cs - text and shapes painted into pixels for the trail map picture ("Save as picture").
// The game draws its UI text in Gameface, which gives C# no pixels. So this file reads the game's own font files (the
// TrueType files the game ships for its UI: Content/Game/UI/Fonts, Overpass for English with Noto Sans behind it, the same order as the
// game's --fontFamily) and paints glyphs itself:
//   - a TrueType reader: the table directory, cmap (formats 4 and 12), hmtx, loca, glyf (simple and composite glyphs), and the pair
//     kerning of GPOS (lookup type 2, formats 1 and 2, through the 'kern' feature; extension lookups too);
//   - a CFF reader for the game's Chinese, Japanese and Korean faces: the Type 2 charstrings (cubic curves, subroutines, one or many font dicts);
//   - outlines flattened to line segments (quadratic curves split by their bend), then a signed-area coverage rasterizer (the
//     accumulation method: each segment adds its area to the cells it crosses, a running sum per row gives the coverage, nonzero fill);
//   - a halo (a distance pass over the coverage) and a blit with rotation (bilinear) into an RGBA canvas.
// Shapes (the rating marks, rules, the share bar) take the same path: a polygon into a coverage bitmap, then the blit.
// Pure and allocation-free: struct generics over the PanoramaPasses buffer interfaces, so the Burst job (PanoramaSystem.Export) and the
// host (tests/PanoramaBatch) run the same code. No Unity engine call: the job runs on a worker thread.
// The font bytes: every face's file in ONE buffer (FontFace.Base is the file's start in it).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One TrueType face inside the shared font buffer: the offsets of the tables this reader uses (absolute in the buffer) and
    /// the metrics. Ok = 0: not an outline font this reader can draw (a broken file).</summary>
    public struct FontFace
    {
        public int Ok;
        public int Base, Cmap, CmapFormat, Glyf, Loca, LocaLong, Hmtx, NumHMetrics, NumGlyphs, UnitsPerEm;
        public int Ascender, Descender, LineGap, CapHeight;
        /// <summary>GPOS pair lookups of the 'kern' feature (absolute offsets of lookup tables), at most four.</summary>
        public int Kern0, Kern1, Kern2, Kern3, KernCount;
        /// <summary>A CFF face (Cff > 0): its table, its charstrings, global subroutines and font dicts, and the glyphs' font dicts (0 = one).</summary>
        public int Cff, CharStrings, GlobalSubrs, FontDicts, FdSelect, Private, PrivateLen;
    }

    /// <summary>The faces of the picture: regular and bold, each with its fallback (the game's font order: Overpass, then Noto Sans).
    /// Hand is the bundled hand-lettering face (PosterRules.HandFontFile); its Ok is 0 when the mod ships none, then the hand weights draw
    /// the game's faces.</summary>
    public struct PosterFaces
    {
        public FontFace Regular, Bold, RegularFallback, BoldFallback, Hand;
        /// <summary>One of the game's Chinese, Japanese or Korean faces (PosterRules.ScriptFont), behind every other face. One weight for all.</summary>
        public FontFace Script;
    }

    public static class PosterText
    {
        public const int WeightRegular = 0, WeightBold = 1;
        /// <summary>The hand face when the mod ships one, else Overpass bold (WeightHand) or regular (WeightHandRegular); the
        /// fallbacks stay Noto Sans of that weight.</summary>
        public const int WeightHand = 2, WeightHandRegular = 3;

        /// <summary>Does this weight draw with the bundled hand face?</summary>
        public static bool IsHand(in PosterFaces fs, int weight) => (weight == WeightHand || weight == WeightHandRegular) && fs.Hand.Ok != 0;

        /// <summary>The flattening tolerance of a curve (px): the largest gap between the curve and its segments.</summary>
        public const float CurveTolPx = 0.2f;
        /// <summary>The glyph drawn for a character no face has: none (the character is skipped; Missing counts it).</summary>
        public const int NoGlyph = -1;

        // ---- reading ------------------------------------------------------------------------------------------------------------------

        public static int U8<TB>(ref TB d, int at) where TB : struct, PanoramaPasses.IItems<byte> => d.Get(at);

        public static int U16<TB>(ref TB d, int at) where TB : struct, PanoramaPasses.IItems<byte> => (d.Get(at) << 8) | d.Get(at + 1);

        public static int I16<TB>(ref TB d, int at) where TB : struct, PanoramaPasses.IItems<byte> => (short)U16(ref d, at);

        public static int U32<TB>(ref TB d, int at) where TB : struct, PanoramaPasses.IItems<byte> =>
            (d.Get(at) << 24) | (d.Get(at + 1) << 16) | (d.Get(at + 2) << 8) | d.Get(at + 3);

        private static float F2Dot14<TB>(ref TB d, int at) where TB : struct, PanoramaPasses.IItems<byte> => I16(ref d, at) / 16384f;

        private static int Tag(char a, char b, char c, char e) => (a << 24) | (b << 16) | (c << 8) | e;

        /// <summary>The absolute offset of a table, -1 when the file has none.</summary>
        private static int Table<TB>(ref TB d, int baseAt, int tag) where TB : struct, PanoramaPasses.IItems<byte>
        {
            int n = U16(ref d, baseAt + 4);
            for (int i = 0; i < n; i++)
            {
                int rec = baseAt + 12 + 16 * i;
                if (rec + 16 > d.Count)
                    return -1;
                if (U32(ref d, rec) == tag)
                {
                    int off = baseAt + U32(ref d, rec + 8);
                    return off >= 0 && off < d.Count ? off : -1;
                }
            }
            return -1;
        }

        /// <summary>Reads the face whose file starts at <paramref name="baseAt"/> (a TrueType file, version 0x00010000 or 'true', or a CFF file, 'OTTO').</summary>
        public static FontFace Open<TB>(ref TB d, int baseAt) where TB : struct, PanoramaPasses.IItems<byte>
        {
            var f = new FontFace { Base = baseAt };
            if (baseAt < 0 || baseAt + 12 > d.Count)
                return f;
            int ver = U32(ref d, baseAt);
            bool cff = ver == Tag('O', 'T', 'T', 'O');
            if (!cff && ver != 0x00010000 && ver != Tag('t', 'r', 'u', 'e'))
                return f;
            int head = Table(ref d, baseAt, Tag('h', 'e', 'a', 'd')), hhea = Table(ref d, baseAt, Tag('h', 'h', 'e', 'a'));
            int maxp = Table(ref d, baseAt, Tag('m', 'a', 'x', 'p')), cmap = Table(ref d, baseAt, Tag('c', 'm', 'a', 'p'));
            f.Glyf = cff ? 0 : Table(ref d, baseAt, Tag('g', 'l', 'y', 'f'));
            f.Loca = cff ? 0 : Table(ref d, baseAt, Tag('l', 'o', 'c', 'a'));
            f.Hmtx = Table(ref d, baseAt, Tag('h', 'm', 't', 'x'));
            if (head < 0 || hhea < 0 || maxp < 0 || cmap < 0 || f.Glyf < 0 || f.Loca < 0 || f.Hmtx < 0)
                return f;
            if (cff && !OpenCff(ref d, baseAt, ref f))
                return f;
            f.UnitsPerEm = U16(ref d, head + 18);
            f.LocaLong = I16(ref d, head + 50) != 0 ? 1 : 0;
            f.Ascender = I16(ref d, hhea + 4);
            f.Descender = I16(ref d, hhea + 6);
            f.LineGap = I16(ref d, hhea + 8);
            f.NumHMetrics = U16(ref d, hhea + 34);
            f.NumGlyphs = U16(ref d, maxp + 4);
            int os2 = Table(ref d, baseAt, Tag('O', 'S', '/', '2'));
            f.CapHeight = os2 >= 0 && U16(ref d, os2) >= 2 ? I16(ref d, os2 + 88) : (int)(f.Ascender * 0.7f);
            if (f.CapHeight <= 0)
                f.CapHeight = (int)(f.UnitsPerEm * 0.7f);
            // the best Unicode map: (3, 10) format 12, else (3, 1) or (0, *) format 4
            int n = U16(ref d, cmap + 2), best = -1, bestFmt = 0;
            for (int i = 0; i < n; i++)
            {
                int rec = cmap + 4 + 8 * i;
                int pid = U16(ref d, rec), eid = U16(ref d, rec + 2), sub = cmap + U32(ref d, rec + 4);
                if (sub < 0 || sub + 2 > d.Count)
                    continue;
                int fmt = U16(ref d, sub);
                bool unicode = pid == 0 || (pid == 3 && (eid == 1 || eid == 10));
                if (!unicode || (fmt != 4 && fmt != 12))
                    continue;
                if (best < 0 || (fmt == 12 && bestFmt != 12))
                {
                    best = sub;
                    bestFmt = fmt;
                }
            }
            if (best < 0 || f.UnitsPerEm <= 0 || f.NumGlyphs <= 0)
                return f;
            f.Cmap = best;
            f.CmapFormat = bestFmt;
            if (!cff)
                ReadKern(ref d, baseAt, ref f);   // the CFF faces kern only text set with their proportional widths
            f.Ok = 1;
            return f;
        }

        /// <summary>The GPOS lookups of every 'kern' feature (pair adjustment), at most four.</summary>
        private static void ReadKern<TB>(ref TB d, int baseAt, ref FontFace f) where TB : struct, PanoramaPasses.IItems<byte>
        {
            int gpos = Table(ref d, baseAt, Tag('G', 'P', 'O', 'S'));
            if (gpos < 0)
                return;
            int features = gpos + U16(ref d, gpos + 6), lookups = gpos + U16(ref d, gpos + 8);
            int nf = U16(ref d, features), nl = U16(ref d, lookups);
            for (int i = 0; i < nf; i++)
            {
                int rec = features + 2 + 6 * i;
                if (U32(ref d, rec) != Tag('k', 'e', 'r', 'n'))
                    continue;
                int ft = features + U16(ref d, rec + 4);
                int count = U16(ref d, ft + 2);
                for (int k = 0; k < count; k++)
                {
                    int li = U16(ref d, ft + 4 + 2 * k);
                    if (li >= nl)
                        continue;
                    int lt = lookups + U16(ref d, lookups + 2 + 2 * li);
                    if (lt == f.Kern0 || lt == f.Kern1 || lt == f.Kern2 || lt == f.Kern3 || f.KernCount >= 4)
                        continue;
                    switch (f.KernCount)
                    {
                        case 0: f.Kern0 = lt; break;
                        case 1: f.Kern1 = lt; break;
                        case 2: f.Kern2 = lt; break;
                        default: f.Kern3 = lt; break;
                    }
                    f.KernCount++;
                }
            }
        }

        /// <summary>The glyph of a code point (0 = .notdef: the face has none).</summary>
        public static int GlyphOf<TB>(ref TB d, in FontFace f, int cp) where TB : struct, PanoramaPasses.IItems<byte>
        {
            if (f.Ok == 0 || cp < 0)
                return 0;
            int s = f.Cmap;
            if (f.CmapFormat == 12)
            {
                int groups = U32(ref d, s + 12);
                int lo = 0, hi = groups - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1, g = s + 16 + 12 * mid;
                    int start = U32(ref d, g), end = U32(ref d, g + 4);
                    if (cp < start)
                        hi = mid - 1;
                    else if (cp > end)
                        lo = mid + 1;
                    else
                        return U32(ref d, g + 8) + (cp - start);
                }
                return 0;
            }
            if (cp > 0xFFFF)
                return 0;
            int segX2 = U16(ref d, s + 6), segs = segX2 / 2;
            int ends = s + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ranges = deltas + segX2;
            int a = 0, b = segs - 1;
            while (a < b)
            {
                int m = (a + b) >> 1;
                if (U16(ref d, ends + 2 * m) < cp)
                    a = m + 1;
                else
                    b = m;
            }
            int seg = a;
            int startC = U16(ref d, starts + 2 * seg);
            if (cp < startC || cp > U16(ref d, ends + 2 * seg))
                return 0;
            int delta = U16(ref d, deltas + 2 * seg), ro = U16(ref d, ranges + 2 * seg);
            if (ro == 0)
                return (cp + delta) & 0xFFFF;
            int at = ranges + 2 * seg + ro + 2 * (cp - startC);
            if (at + 2 > d.Count)
                return 0;
            int gid = U16(ref d, at);
            return gid == 0 ? 0 : (gid + delta) & 0xFFFF;
        }

        /// <summary>A glyph's advance width (font units).</summary>
        public static int AdvanceFu<TB>(ref TB d, in FontFace f, int glyph) where TB : struct, PanoramaPasses.IItems<byte>
        {
            if (f.Ok == 0 || f.NumHMetrics <= 0)
                return 0;
            int i = math.min(glyph, f.NumHMetrics - 1);
            return U16(ref d, f.Hmtx + 4 * i);
        }

        // ---- kerning (GPOS pair adjustment) ---------------------------------------------------------------------------------------------

        private static int Coverage<TB>(ref TB d, int cov, int glyph) where TB : struct, PanoramaPasses.IItems<byte>
        {
            int fmt = U16(ref d, cov);
            if (fmt == 1)
            {
                int n = U16(ref d, cov + 2), lo = 0, hi = n - 1;
                while (lo <= hi)
                {
                    int m = (lo + hi) >> 1, g = U16(ref d, cov + 4 + 2 * m);
                    if (g == glyph)
                        return m;
                    if (g < glyph)
                        lo = m + 1;
                    else
                        hi = m - 1;
                }
                return -1;
            }
            if (fmt == 2)
            {
                int n = U16(ref d, cov + 2), lo = 0, hi = n - 1;
                while (lo <= hi)
                {
                    int m = (lo + hi) >> 1, r = cov + 4 + 6 * m;
                    int s = U16(ref d, r), e = U16(ref d, r + 2);
                    if (glyph < s)
                        hi = m - 1;
                    else if (glyph > e)
                        lo = m + 1;
                    else
                        return U16(ref d, r + 4) + glyph - s;
                }
            }
            return -1;
        }

        private static int ClassOf<TB>(ref TB d, int cd, int glyph) where TB : struct, PanoramaPasses.IItems<byte>
        {
            int fmt = U16(ref d, cd);
            if (fmt == 1)
            {
                int start = U16(ref d, cd + 2), n = U16(ref d, cd + 4);
                return glyph >= start && glyph < start + n ? U16(ref d, cd + 6 + 2 * (glyph - start)) : 0;
            }
            if (fmt == 2)
            {
                int n = U16(ref d, cd + 2), lo = 0, hi = n - 1;
                while (lo <= hi)
                {
                    int m = (lo + hi) >> 1, r = cd + 4 + 6 * m;
                    int s = U16(ref d, r), e = U16(ref d, r + 2);
                    if (glyph < s)
                        hi = m - 1;
                    else if (glyph > e)
                        lo = m + 1;
                    else
                        return U16(ref d, r + 4);
                }
            }
            return 0;
        }

        private static int ValueSize(int fmt) => 2 * math.countbits(fmt & 0xFF);

        /// <summary>The XAdvance of a value record (0 when the format has none).</summary>
        private static int XAdvance<TB>(ref TB d, int rec, int fmt) where TB : struct, PanoramaPasses.IItems<byte>
        {
            if ((fmt & 4) == 0)
                return 0;
            int at = rec + ((fmt & 1) != 0 ? 2 : 0) + ((fmt & 2) != 0 ? 2 : 0);
            return I16(ref d, at);
        }

        private static bool PairSub<TB>(ref TB d, int sub, int left, int right, out int adj) where TB : struct, PanoramaPasses.IItems<byte>
        {
            adj = 0;
            int fmt = U16(ref d, sub);
            int cov = Coverage(ref d, sub + U16(ref d, sub + 2), left);
            if (cov < 0)
                return false;
            int vf1 = U16(ref d, sub + 4), vf2 = U16(ref d, sub + 6);
            int s1 = ValueSize(vf1), s2 = ValueSize(vf2);
            if (fmt == 1)
            {
                int sets = U16(ref d, sub + 8);
                if (cov >= sets)
                    return false;
                int ps = sub + U16(ref d, sub + 10 + 2 * cov);
                int n = U16(ref d, ps), rec = 2 + s1 + s2, lo = 0, hi = n - 1;
                while (lo <= hi)
                {
                    int m = (lo + hi) >> 1, r = ps + 2 + rec * m;
                    int g = U16(ref d, r);
                    if (g == right)
                    {
                        adj = XAdvance(ref d, r + 2, vf1);
                        return true;
                    }
                    if (g < right)
                        lo = m + 1;
                    else
                        hi = m - 1;
                }
                return false;
            }
            if (fmt == 2)
            {
                int c1 = ClassOf(ref d, sub + U16(ref d, sub + 8), left), c2 = ClassOf(ref d, sub + U16(ref d, sub + 10), right);
                int n1 = U16(ref d, sub + 12), n2 = U16(ref d, sub + 14);
                if (c1 >= n1 || c2 >= n2)
                    return false;
                int r = sub + 16 + (c1 * n2 + c2) * (s1 + s2);
                adj = XAdvance(ref d, r, vf1);
                return true;
            }
            return false;
        }

        private static int PairLookup<TB>(ref TB d, int lt, int left, int right) where TB : struct, PanoramaPasses.IItems<byte>
        {
            if (lt <= 0)
                return 0;
            int type = U16(ref d, lt), n = U16(ref d, lt + 4);
            for (int i = 0; i < n; i++)
            {
                int sub = lt + U16(ref d, lt + 6 + 2 * i);
                int st = type;
                if (type == 9)
                {
                    st = U16(ref d, sub + 2);
                    sub += U32(ref d, sub + 4);
                }
                if (st != 2)
                    continue;
                if (PairSub(ref d, sub, left, right, out int adj))
                    return adj;
            }
            return 0;
        }

        /// <summary>The kerning between two glyphs of one face (font units).</summary>
        public static int KernFu<TB>(ref TB d, in FontFace f, int left, int right) where TB : struct, PanoramaPasses.IItems<byte>
        {
            if (f.KernCount == 0 || left <= 0 || right <= 0)
                return 0;
            return PairLookup(ref d, f.Kern0, left, right) + PairLookup(ref d, f.Kern1, left, right)
                + PairLookup(ref d, f.Kern2, left, right) + PairLookup(ref d, f.Kern3, left, right);
        }

        // ---- outlines -------------------------------------------------------------------------------------------------------------------

        private static int GlyphStart<TB>(ref TB d, in FontFace f, int glyph, out int len) where TB : struct, PanoramaPasses.IItems<byte>
        {
            len = 0;
            if (glyph < 0 || glyph >= f.NumGlyphs)
                return -1;
            int a, b;
            if (f.LocaLong != 0)
            {
                a = U32(ref d, f.Loca + 4 * glyph);
                b = U32(ref d, f.Loca + 4 * glyph + 4);
            }
            else
            {
                a = 2 * U16(ref d, f.Loca + 2 * glyph);
                b = 2 * U16(ref d, f.Loca + 2 * glyph + 2);
            }
            len = b - a;
            return len > 0 ? f.Glyf + a : -1;
        }

        /// <summary>A 2 x 3 transform from font units to pixels: x' = A.x * x + A.y * y + T.x, y' = B.x * x + B.y * y + T.y.</summary>
        public struct Xform
        {
            public float2 A, B, T;

            public float2 Apply(float2 p) => new float2(A.x * p.x + A.y * p.y + T.x, B.x * p.x + B.y * p.y + T.y);
        }

        /// <summary>Upright text at <paramref name="scale"/> px per font unit, the origin on the baseline, y down.</summary>
        public static Xform Upright(float scale, float2 origin) =>
            new Xform { A = new float2(scale, 0f), B = new float2(0f, -scale), T = origin };

        private static void Seg<TF>(ref TF segs, float2 a, float2 b) where TF : struct, PanoramaPasses.IFloats
        {
            if (a.y == b.y)
                return;   // a horizontal edge adds no area
            segs.Add(a.x);
            segs.Add(a.y);
            segs.Add(b.x);
            segs.Add(b.y);
        }

        private static void Quad<TF>(ref TF segs, float2 p0, float2 c, float2 p1) where TF : struct, PanoramaPasses.IFloats
        {
            float dd = math.length(p0 - 2f * c + p1);
            int n = math.clamp((int)math.ceil(math.sqrt(dd / (4f * CurveTolPx))), 1, 24);
            float2 prev = p0;
            for (int i = 1; i <= n; i++)
            {
                float t = i / (float)n, u = 1f - t;
                float2 q = u * u * p0 + 2f * u * t * c + t * t * p1;
                Seg(ref segs, prev, q);
                prev = q;
            }
        }

        /// <summary>Reads one component record of a composite glyph at <paramref name="at"/> (advanced past it): its flags, glyph and
        /// transform (the parent's transform after the component's own).</summary>
        private static void Component<TB>(ref TB d, ref int at, Xform x, out int flags, out int comp, out Xform cx) where TB : struct, PanoramaPasses.IItems<byte>
        {
            flags = U16(ref d, at);
            comp = U16(ref d, at + 2);
            at += 4;
            float dx, dy;
            if ((flags & 1) != 0)
            {
                dx = I16(ref d, at);
                dy = I16(ref d, at + 2);
                at += 4;
            }
            else
            {
                dx = (sbyte)d.Get(at);
                dy = (sbyte)d.Get(at + 1);
                at += 2;
            }
            if ((flags & 2) == 0)
                dx = dy = 0f;   // point matching: not used by the game's Latin faces
            float a = 1f, b = 0f, c = 0f, e = 1f;
            if ((flags & 8) != 0)
            {
                a = e = F2Dot14(ref d, at);
                at += 2;
            }
            else if ((flags & 0x40) != 0)
            {
                a = F2Dot14(ref d, at);
                e = F2Dot14(ref d, at + 2);
                at += 4;
            }
            else if ((flags & 0x80) != 0)
            {
                a = F2Dot14(ref d, at);
                b = F2Dot14(ref d, at + 2);
                c = F2Dot14(ref d, at + 4);
                e = F2Dot14(ref d, at + 6);
                at += 8;
            }
            // the component's units -> the parent's: (a c; b e) then the offset
            cx = new Xform
            {
                A = new float2(x.A.x * a + x.A.y * b, x.A.x * c + x.A.y * e),
                B = new float2(x.B.x * a + x.B.y * b, x.B.x * c + x.B.y * e),
                T = x.Apply(new float2(dx, dy)),
            };
        }

        /// <summary>Appends the glyph's outline as segments (x0, y0, x1, y1 in px) to <paramref name="segs"/>; <paramref name="pts"/> is
        /// scratch. A composite glyph draws its components two levels deep (no recursion: Burst).</summary>
        public static void Outline<TB, TF>(ref TB d, in FontFace f, int glyph, Xform x, ref TF segs, ref TF pts)
            where TB : struct, PanoramaPasses.IItems<byte> where TF : struct, PanoramaPasses.IFloats
        {
            if (f.Cff > 0)
            {
                CffOutline(ref d, f, glyph, x, ref segs, ref pts);
                return;
            }
            int g = GlyphStart(ref d, f, glyph, out _);
            if (g < 0 || g + 10 > d.Count)
                return;
            if (I16(ref d, g) >= 0)
            {
                Simple(ref d, g, x, ref segs, ref pts);
                return;
            }
            int at = g + 10;
            for (int guard = 0; guard < 64; guard++)
            {
                Component(ref d, ref at, x, out int flags, out int comp, out Xform cx);
                int g1 = GlyphStart(ref d, f, comp, out _);
                if (g1 >= 0 && g1 + 10 <= d.Count)
                {
                    if (I16(ref d, g1) >= 0)
                        Simple(ref d, g1, cx, ref segs, ref pts);
                    else
                    {
                        int at2 = g1 + 10;
                        for (int guard2 = 0; guard2 < 64; guard2++)
                        {
                            Component(ref d, ref at2, cx, out int flags2, out int comp2, out Xform cx2);
                            int g2 = GlyphStart(ref d, f, comp2, out _);
                            if (g2 >= 0 && g2 + 10 <= d.Count && I16(ref d, g2) >= 0)
                                Simple(ref d, g2, cx2, ref segs, ref pts);
                            if ((flags2 & 0x20) == 0)
                                break;
                        }
                    }
                }
                if ((flags & 0x20) == 0)
                    break;
            }
        }

        /// <summary>A simple glyph (its record at <paramref name="g"/>) as segments.</summary>
        private static void Simple<TB, TF>(ref TB d, int g, Xform x, ref TF segs, ref TF pts)
            where TB : struct, PanoramaPasses.IItems<byte> where TF : struct, PanoramaPasses.IFloats
        {
            int contours = I16(ref d, g);
            if (contours == 0)
                return;
            int ends = g + 10;
            int nPts = U16(ref d, ends + 2 * (contours - 1)) + 1;
            int ins = U16(ref d, ends + 2 * contours);
            int fl = ends + 2 * contours + 2 + ins;
            // the flags (repeat runs) to their end, counting the x bytes
            int p = fl, xLen = 0;
            for (int i = 0; i < nPts;)
            {
                int fg = d.Get(p++);
                int rep = (fg & 8) != 0 ? d.Get(p++) + 1 : 1;
                xLen += ((fg & 2) != 0 ? 1 : (fg & 16) != 0 ? 0 : 2) * rep;
                i += rep;
            }
            int xAt = p, yAt = p + xLen;
            // every point decoded once into pts (x, y in px, on-curve 1 / 0)
            pts.Clear();
            int fAt = fl, fRep = 0, fCur = 0, px = 0, py = 0;
            for (int i = 0; i < nPts; i++)
            {
                if (fRep == 0)
                {
                    fCur = d.Get(fAt++);
                    fRep = (fCur & 8) != 0 ? d.Get(fAt++) + 1 : 1;
                }
                fRep--;
                if ((fCur & 2) != 0)
                {
                    int v = d.Get(xAt++);
                    px += (fCur & 16) != 0 ? v : -v;
                }
                else if ((fCur & 16) == 0)
                {
                    px += I16(ref d, xAt);
                    xAt += 2;
                }
                if ((fCur & 4) != 0)
                {
                    int v = d.Get(yAt++);
                    py += (fCur & 32) != 0 ? v : -v;
                }
                else if ((fCur & 32) == 0)
                {
                    py += I16(ref d, yAt);
                    yAt += 2;
                }
                float2 q = x.Apply(new float2(px, py));
                pts.Add(q.x);
                pts.Add(q.y);
                pts.Add((fCur & 1) != 0 ? 1f : 0f);
            }
            int s = 0;
            for (int ci = 0; ci < contours; ci++)
            {
                int e = U16(ref d, ends + 2 * ci);
                if (e >= nPts || e < s)
                    return;
                Contour(ref pts, s, e, ref segs);
                s = e + 1;
            }
        }

        private static float2 P<TF>(ref TF pts, int i) where TF : struct, PanoramaPasses.IFloats => new float2(pts.Get(3 * i), pts.Get(3 * i + 1));

        private static bool On<TF>(ref TF pts, int i) where TF : struct, PanoramaPasses.IFloats => pts.Get(3 * i + 2) > 0.5f;

        /// <summary>One closed contour of points s..e: lines between on-curve points, a quadratic curve through each off-curve point,
        /// the implied on-curve midpoint between two off-curve points.</summary>
        private static void Contour<TF>(ref TF pts, int s, int e, ref TF segs) where TF : struct, PanoramaPasses.IFloats
        {
            if (e - s < 1)
                return;
            float2 start;
            int from, to;
            if (On(ref pts, s))
            {
                start = P(ref pts, s);
                from = s + 1;
                to = e;
            }
            else if (On(ref pts, e))
            {
                start = P(ref pts, e);
                from = s;
                to = e - 1;
            }
            else
            {
                start = (P(ref pts, s) + P(ref pts, e)) * 0.5f;
                from = s;
                to = e;
            }
            float2 cur = start, ctrl = default;
            bool pending = false;
            for (int i = from; i <= to; i++)
            {
                float2 q = P(ref pts, i);
                if (On(ref pts, i))
                {
                    if (pending)
                        Quad(ref segs, cur, ctrl, q);
                    else
                        Seg(ref segs, cur, q);
                    cur = q;
                    pending = false;
                }
                else
                {
                    if (pending)
                    {
                        float2 mid = (ctrl + q) * 0.5f;
                        Quad(ref segs, cur, ctrl, mid);
                        cur = mid;
                    }
                    ctrl = q;
                    pending = true;
                }
            }
            if (pending)
                Quad(ref segs, cur, ctrl, start);
            else
                Seg(ref segs, cur, start);
        }

        // ---- CFF outlines -----------------------------------------------------------------------------------------------------------------

        private const int OpFontDicts = 1236, OpFdSelect = 1237, OpCharStrings = 17, OpPrivate = 18, OpSubrs = 19;
        /// <summary>The charstring's operand stack and its subroutine levels, as the format limits them.</summary>
        private const int CffStack = 48, CffCalls = 10;

        /// <summary>Entry <paramref name="i"/> of an INDEX: its first byte, its end in <paramref name="end"/>; -1 when there is none. With
        /// <paramref name="i"/> = the entry count, <paramref name="end"/> is unused and the result is the byte after the INDEX.</summary>
        private static int IndexAt<TB>(ref TB d, int index, int i, out int end) where TB : struct, PanoramaPasses.IItems<byte>
        {
            end = 0;
            int n = U16(ref d, index);
            if (n == 0)
                return i == 0 ? index + 2 : -1;
            if (i < 0 || i > n)
                return -1;
            int size = d.Get(index + 2), data = index + 2 + (n + 1) * size;
            int a = 0, b = 0;
            for (int k = 0; k < size; k++)
            {
                a = (a << 8) | d.Get(index + 3 + i * size + k);
                if (i < n)
                    b = (b << 8) | d.Get(index + 3 + (i + 1) * size + k);
            }
            end = data + b;
            return data + a;
        }

        /// <summary>The last two operands of operator <paramref name="op"/> (12 x: 1200 + x) in a DICT; false when it is not there.</summary>
        private static bool DictFind<TB>(ref TB d, int at, int end, int op, out int first, out int last) where TB : struct, PanoramaPasses.IItems<byte>
        {
            first = last = 0;
            while (at < end)
            {
                int b = d.Get(at++), v = 0;
                if (b <= 21)
                {
                    if (b == 12)
                        b = 1200 + d.Get(at++);
                    if (b == op)
                        return true;
                    first = last = 0;
                    continue;
                }
                if (b == 28)
                {
                    v = I16(ref d, at);
                    at += 2;
                }
                else if (b == 29)
                {
                    v = U32(ref d, at);
                    at += 4;
                }
                else if (b == 30)
                {
                    while (at < end && (d.Get(at) & 15) != 15)
                        at++;   // a real number: no operator read here has one
                    at++;
                }
                else if (b <= 246)
                    v = b - 139;
                else if (b <= 250)
                    v = (b - 247) * 256 + d.Get(at++) + 108;
                else
                    v = -(b - 251) * 256 - d.Get(at++) - 108;
                first = last;
                last = v;
            }
            return false;
        }

        private static bool OpenCff<TB>(ref TB d, int baseAt, ref FontFace f) where TB : struct, PanoramaPasses.IItems<byte>
        {
            int cff = Table(ref d, baseAt, Tag('C', 'F', 'F', ' '));
            if (cff < 0)
                return false;
            int names = cff + d.Get(cff + 2);
            int tops = IndexAt(ref d, names, U16(ref d, names), out _);
            int top = IndexAt(ref d, tops, 0, out int topEnd);
            int strings = IndexAt(ref d, tops, U16(ref d, tops), out _);
            f.GlobalSubrs = IndexAt(ref d, strings, U16(ref d, strings), out _);
            if (!DictFind(ref d, top, topEnd, OpCharStrings, out _, out int chars))
                return false;
            f.CharStrings = cff + chars;
            if (DictFind(ref d, top, topEnd, OpFontDicts, out _, out int dicts) && DictFind(ref d, top, topEnd, OpFdSelect, out _, out int select))
            {
                f.FontDicts = cff + dicts;
                f.FdSelect = cff + select;
            }
            else if (DictFind(ref d, top, topEnd, OpPrivate, out int len, out int at))
            {
                f.Private = cff + at;
                f.PrivateLen = len;
            }
            f.Cff = cff;
            return true;
        }

        /// <summary>The local subroutines of a glyph's font dict, 0 when it has none.</summary>
        private static int LocalSubrs<TB>(ref TB d, in FontFace f, int glyph) where TB : struct, PanoramaPasses.IItems<byte>
        {
            int priv = f.Private, len = f.PrivateLen;
            if (f.FdSelect > 0)
            {
                int fd = 0, s = f.FdSelect;
                if (d.Get(s) == 0)
                    fd = d.Get(s + 1 + glyph);
                else
                {
                    int lo = 0, hi = U16(ref d, s + 1) - 1;
                    while (lo < hi)
                    {
                        int m = (lo + hi + 1) >> 1;
                        if (U16(ref d, s + 3 + 3 * m) <= glyph)
                            lo = m;
                        else
                            hi = m - 1;
                    }
                    fd = d.Get(s + 5 + 3 * lo);
                }
                int dict = IndexAt(ref d, f.FontDicts, fd, out int dictEnd);
                if (dict < 0 || !DictFind(ref d, dict, dictEnd, OpPrivate, out len, out priv))
                    return 0;
                priv += f.Cff;
            }
            return priv > 0 && DictFind(ref d, priv, priv + len, OpSubrs, out _, out int subrs) ? priv + subrs : 0;
        }

        private static void Cubic<TF>(ref TF segs, float2 p0, float2 c0, float2 c1, float2 p1) where TF : struct, PanoramaPasses.IFloats
        {
            float dd = math.max(math.length(p0 - 2f * c0 + c1), math.length(c0 - 2f * c1 + p1));
            int n = math.clamp((int)math.ceil(math.sqrt(0.75f * dd / CurveTolPx)), 1, 24);
            float2 prev = p0;
            for (int i = 1; i <= n; i++)
            {
                float t = i / (float)n, u = 1f - t;
                float2 q = u * u * u * p0 + 3f * u * u * t * c0 + 3f * u * t * t * c1 + t * t * t * p1;
                Seg(ref segs, q, prev);   // CFF contours turn the other way than TrueType ones: both fill with one sign
                prev = q;
            }
        }

        private static void LineBy<TF>(ref TF segs, Xform x, ref float2 cur, float2 by) where TF : struct, PanoramaPasses.IFloats
        {
            float2 to = cur + by;
            Seg(ref segs, x.Apply(to), x.Apply(cur));
            cur = to;
        }

        private static void CurveBy<TF>(ref TF segs, Xform x, ref float2 cur, float2 a, float2 b, float2 c) where TF : struct, PanoramaPasses.IFloats
        {
            float2 c0 = cur + a, c1 = c0 + b, to = c1 + c;
            Cubic(ref segs, x.Apply(cur), x.Apply(c0), x.Apply(c1), x.Apply(to));
            cur = to;
        }

        private static float2 Pair<TF>(ref TF st, int i) where TF : struct, PanoramaPasses.IFloats => new float2(st.Get(i), st.Get(i + 1));

        /// <summary>A CFF glyph as segments: its Type 2 charstring run once. <paramref name="st"/> holds the operands, then a position and an end per
        /// subroutine level (from the file's start: exact as floats).</summary>
        private static void CffOutline<TB, TF>(ref TB d, in FontFace f, int glyph, Xform x, ref TF segs, ref TF st)
            where TB : struct, PanoramaPasses.IItems<byte> where TF : struct, PanoramaPasses.IFloats
        {
            if (glyph < 0 || glyph >= U16(ref d, f.CharStrings))
                return;
            int at = IndexAt(ref d, f.CharStrings, glyph, out int end), local = LocalSubrs(ref d, f, glyph);
            if (at < 0 || end > d.Count)
                return;
            st.Resize(CffStack + 2 * CffCalls);
            int sp = 0, calls = 0, stems = 0;
            float2 cur = default, start = default;
            for (int guard = 0; guard < 65536; guard++)
            {
                if (at >= end)
                {
                    if (calls == 0)
                        break;
                    calls--;
                    at = f.Base + (int)st.Get(CffStack + 2 * calls);
                    end = f.Base + (int)st.Get(CffStack + 2 * calls + 1);
                    continue;
                }
                int op = d.Get(at++);
                if (op >= 32 || op == 28)
                {
                    float v;
                    if (op == 28)
                    {
                        v = I16(ref d, at);
                        at += 2;
                    }
                    else if (op <= 246)
                        v = op - 139;
                    else if (op <= 250)
                        v = (op - 247) * 256 + d.Get(at++) + 108;
                    else if (op <= 254)
                        v = -(op - 251) * 256 - d.Get(at++) - 108;
                    else
                    {
                        v = U32(ref d, at) / 65536f;
                        at += 4;
                    }
                    if (sp < CffStack)
                        st.Set(sp++, v);
                    continue;
                }
                if (op == 10 || op == 29)   // a subroutine, local or global: the stack stays
                {
                    int subrs = op == 10 ? local : f.GlobalSubrs;
                    if (sp == 0 || subrs <= 0 || calls >= CffCalls)
                        return;
                    int n = U16(ref d, subrs), i = (int)st.Get(--sp) + (n < 1240 ? 107 : n < 33900 ? 1131 : 32768);
                    if (i < 0 || i >= n)
                        return;
                    st.Set(CffStack + 2 * calls, at - f.Base);
                    st.Set(CffStack + 2 * calls + 1, end - f.Base);
                    calls++;
                    at = IndexAt(ref d, subrs, i, out end);
                    continue;
                }
                if (op == 11)
                {
                    at = end;
                    continue;
                }
                if (op == 14)
                    break;
                int k = 0;
                switch (op)
                {
                    case 1: case 3: case 18: case 23:   // hints: only their number counts
                        stems += sp / 2;
                        break;
                    case 19: case 20:
                        stems += sp / 2;
                        at += (stems + 7) / 8;
                        break;
                    case 21: case 22: case 4:   // a move closes the contour and goes on from its last point; a width may stand before its operands
                        Seg(ref segs, x.Apply(start), x.Apply(cur));
                        if (op == 21 && sp >= 2)
                            cur += Pair(ref st, sp - 2);
                        else if (op != 21 && sp >= 1)
                            cur += op == 22 ? new float2(st.Get(sp - 1), 0f) : new float2(0f, st.Get(sp - 1));
                        start = cur;
                        break;
                    case 5:
                    case 25:
                        for (int stop = op == 25 ? sp - 6 : sp; k + 2 <= stop; k += 2)
                            LineBy(ref segs, x, ref cur, Pair(ref st, k));
                        if (op == 25 && k + 6 <= sp)
                            CurveBy(ref segs, x, ref cur, Pair(ref st, k), Pair(ref st, k + 2), Pair(ref st, k + 4));
                        break;
                    case 6:
                    case 7:
                        for (bool flat = op == 6; k < sp; k++, flat = !flat)
                            LineBy(ref segs, x, ref cur, flat ? new float2(st.Get(k), 0f) : new float2(0f, st.Get(k)));
                        break;
                    case 8:
                    case 24:
                        for (; k + 6 <= sp; k += 6)
                            CurveBy(ref segs, x, ref cur, Pair(ref st, k), Pair(ref st, k + 2), Pair(ref st, k + 4));
                        if (op == 24 && k + 2 <= sp)
                            LineBy(ref segs, x, ref cur, Pair(ref st, k));
                        break;
                    case 26:
                    case 27:
                        float side = (sp & 1) != 0 ? st.Get(k++) : 0f;
                        for (; k + 4 <= sp; k += 4, side = 0f)
                            CurveBy(ref segs, x, ref cur, op == 26 ? new float2(side, st.Get(k)) : new float2(st.Get(k), side), Pair(ref st, k + 1),
                                op == 26 ? new float2(0f, st.Get(k + 3)) : new float2(st.Get(k + 3), 0f));
                        break;
                    case 30:
                    case 31:
                        for (bool flat = op == 31; k + 4 <= sp; k += 4, flat = !flat)
                        {
                            float last = sp - k == 5 ? st.Get(k + 4) : 0f;
                            CurveBy(ref segs, x, ref cur, flat ? new float2(st.Get(k), 0f) : new float2(0f, st.Get(k)), Pair(ref st, k + 1),
                                flat ? new float2(last, st.Get(k + 3)) : new float2(st.Get(k + 3), last));
                        }
                        break;
                    case 12:
                        Flex(ref segs, ref st, d.Get(at++), sp, x, ref cur);
                        break;
                }
                sp = 0;
            }
            Seg(ref segs, x.Apply(start), x.Apply(cur));
        }

        /// <summary>The four flex operators: two curves. Every other two-byte operator is arithmetic that fonts no longer use.</summary>
        private static void Flex<TF>(ref TF segs, ref TF st, int op, int sp, Xform x, ref float2 cur) where TF : struct, PanoramaPasses.IFloats
        {
            if (op == 35 && sp >= 12)
            {
                CurveBy(ref segs, x, ref cur, Pair(ref st, 0), Pair(ref st, 2), Pair(ref st, 4));
                CurveBy(ref segs, x, ref cur, Pair(ref st, 6), Pair(ref st, 8), Pair(ref st, 10));
            }
            else if (op == 34 && sp >= 7)
            {
                CurveBy(ref segs, x, ref cur, new float2(st.Get(0), 0f), Pair(ref st, 1), new float2(st.Get(3), 0f));
                CurveBy(ref segs, x, ref cur, new float2(st.Get(4), 0f), new float2(st.Get(5), -st.Get(2)), new float2(st.Get(6), 0f));
            }
            else if (op == 36 && sp >= 9)
            {
                float2 a = Pair(ref st, 0), b = Pair(ref st, 2), e = Pair(ref st, 6);
                CurveBy(ref segs, x, ref cur, a, b, new float2(st.Get(4), 0f));
                CurveBy(ref segs, x, ref cur, new float2(st.Get(5), 0f), e, new float2(st.Get(8), -(a.y + b.y + e.y)));
            }
            else if (op == 37 && sp >= 11)
            {
                float2 sum = Pair(ref st, 0) + Pair(ref st, 2) + Pair(ref st, 4) + Pair(ref st, 6) + Pair(ref st, 8);
                CurveBy(ref segs, x, ref cur, Pair(ref st, 0), Pair(ref st, 2), Pair(ref st, 4));
                CurveBy(ref segs, x, ref cur, Pair(ref st, 6), Pair(ref st, 8), math.abs(sum.x) > math.abs(sum.y) ? new float2(st.Get(10), -sum.y) : new float2(-sum.x, st.Get(10)));
            }
        }

        // ---- runs of text -----------------------------------------------------------------------------------------------------------------

        private static FontFace Primary(in PosterFaces fs, int weight) =>
            IsHand(fs, weight) ? fs.Hand : weight == WeightBold || weight == WeightHand ? fs.Bold : fs.Regular;

        private static FontFace Fallback(in PosterFaces fs, int weight) =>
            weight == WeightBold || weight == WeightHand ? fs.BoldFallback : fs.RegularFallback;

        /// <summary>The face and glyph that draw a code point: the primary face, else its fallback, else the script face; NoGlyph when none has it.</summary>
        public static int Resolve<TB>(ref TB d, in PosterFaces fs, int weight, int cp, out FontFace face) where TB : struct, PanoramaPasses.IItems<byte>
        {
            face = Primary(fs, weight);
            int g = GlyphOf(ref d, face, cp);
            if (g > 0)
                return g;
            face = Fallback(fs, weight);
            g = GlyphOf(ref d, face, cp);
            if (g > 0)
                return g;
            face = fs.Script;
            g = GlyphOf(ref d, face, cp);
            if (g > 0)
                return g;
            face = Primary(fs, weight);
            return NoGlyph;
        }

        /// <summary>The px per font unit of a face at a size: the size is the primary face's em, so a fallback glyph matches its cap height.</summary>
        private static float ScaleOf(in PosterFaces fs, int weight, in FontFace face, float px)
        {
            FontFace pri = Primary(fs, weight);
            float s = px / math.max(1, face.UnitsPerEm);
            if (face.Base == pri.Base || face.CapHeight <= 0 || pri.CapHeight <= 0)
                return s;
            // a fallback glyph at the primary's cap height
            return s * (pri.CapHeight / (float)math.max(1, pri.UnitsPerEm)) / (face.CapHeight / (float)math.max(1, face.UnitsPerEm));
        }

        /// <summary>The width (px) of code points [first, first + count) at <paramref name="px"/> (the em size) with tracking
        /// <paramref name="trackEm"/> (em per gap); <paramref name="missing"/> counts the characters no face draws.</summary>
        public static float Measure<TB, TI>(ref TB d, in PosterFaces fs, int weight, ref TI cps, int first, int count, float px, float trackEm, out int missing)
            where TB : struct, PanoramaPasses.IItems<byte> where TI : struct, PanoramaPasses.IItems<int>
        {
            missing = 0;
            float w = 0f;
            int prevG = -1, prevBase = -1;
            for (int i = 0; i < count; i++)
            {
                int g = Resolve(ref d, fs, weight, cps.Get(first + i), out FontFace face);
                if (g == NoGlyph)
                {
                    missing++;
                    prevG = -1;
                    continue;
                }
                float sc = ScaleOf(fs, weight, face, px);
                if (prevG > 0 && prevBase == face.Base)
                    w += KernFu(ref d, face, prevG, g) * sc;
                w += AdvanceFu(ref d, face, g) * sc + (i < count - 1 ? trackEm * px : 0f);
                prevG = g;
                prevBase = face.Base;
            }
            return w;
        }

        /// <summary>Appends the outlines of code points [first, first + count) to <paramref name="segs"/>, the pen starting at
        /// <paramref name="origin"/> (px, on the baseline, y down). <paramref name="pts"/> is scratch.</summary>
        public static void TextSegs<TB, TI, TF>(ref TB d, in PosterFaces fs, int weight, ref TI cps, int first, int count, float px, float trackEm,
            float2 origin, ref TF segs, ref TF pts)
            where TB : struct, PanoramaPasses.IItems<byte> where TI : struct, PanoramaPasses.IItems<int> where TF : struct, PanoramaPasses.IFloats
        {
            float pen = origin.x;
            int prevG = -1, prevBase = -1;
            for (int i = 0; i < count; i++)
            {
                int g = Resolve(ref d, fs, weight, cps.Get(first + i), out FontFace face);
                if (g == NoGlyph)
                {
                    prevG = -1;
                    continue;
                }
                float sc = ScaleOf(fs, weight, face, px);
                if (prevG > 0 && prevBase == face.Base)
                    pen += KernFu(ref d, face, prevG, g) * sc;
                Outline(ref d, face, g, Upright(sc, new float2(pen, origin.y)), ref segs, ref pts);
                pen += AdvanceFu(ref d, face, g) * sc + trackEm * px;
                prevG = g;
                prevBase = face.Base;
            }
        }

        /// <summary>One glyph of a run set glyph by glyph (text on a path): the glyph of code point <paramref name="at"/> and its face,
        /// the kerning before it (px, against the previous glyph of the same face) and its advance with the tracking (px). NoGlyph for a
        /// character no face has (its advance is 0).</summary>
        public static int Step<TB, TI>(ref TB d, in PosterFaces fs, int weight, ref TI cps, int at, float px, float trackEm, ref int prevG, ref int prevBase,
            out FontFace face, out float kern, out float adv, out float scale)
            where TB : struct, PanoramaPasses.IItems<byte> where TI : struct, PanoramaPasses.IItems<int>
        {
            kern = adv = 0f;
            int g = Resolve(ref d, fs, weight, cps.Get(at), out face);
            scale = ScaleOf(fs, weight, face, px);
            if (g == NoGlyph)
            {
                prevG = -1;
                return g;
            }
            if (prevG > 0 && prevBase == face.Base)
                kern = KernFu(ref d, face, prevG, g) * scale;
            adv = AdvanceFu(ref d, face, g) * scale + trackEm * px;
            prevG = g;
            prevBase = face.Base;
            return g;
        }

        /// <summary>A glyph turned by <paramref name="angleDeg"/> (y down, clockwise on screen), the origin on its baseline.</summary>
        public static Xform Turned(float scale, float2 origin, float angleDeg)
        {
            float a = math.radians(angleDeg), c = math.cos(a) * scale, s = math.sin(a) * scale;
            return new Xform { A = new float2(c, s), B = new float2(s, -c), T = origin };
        }

        /// <summary>The ascent and descent (px, both positive) of the primary face at <paramref name="px"/>.</summary>
        public static float2 Extent(in PosterFaces fs, int weight, float px)
        {
            FontFace f = Primary(fs, weight);
            float s = px / math.max(1, f.UnitsPerEm);
            return new float2(f.Ascender * s, -f.Descender * s);
        }

        /// <summary>The cap height (px) of the primary face at <paramref name="px"/>.</summary>
        public static float CapPx(in PosterFaces fs, int weight, float px)
        {
            FontFace f = Primary(fs, weight);
            return f.CapHeight * px / math.max(1, f.UnitsPerEm);
        }

        // ---- shapes ------------------------------------------------------------------------------------------------------------------------

        public static void AddPoly<TF>(ref TF segs, float2 a, float2 b, float2 c, float2 e) where TF : struct, PanoramaPasses.IFloats
        {
            Seg(ref segs, a, b);
            Seg(ref segs, b, c);
            Seg(ref segs, c, e);
            Seg(ref segs, e, a);
        }

        public static void AddRect<TF>(ref TF segs, float x0, float y0, float x1, float y1) where TF : struct, PanoramaPasses.IFloats =>
            AddPoly(ref segs, new float2(x0, y0), new float2(x1, y0), new float2(x1, y1), new float2(x0, y1));

        public static void AddDisc<TF>(ref TF segs, float2 c, float r) where TF : struct, PanoramaPasses.IFloats
        {
            int n = math.clamp((int)math.ceil(r * 2.5f), 12, 96);
            float2 prev = c + new float2(r, 0f);
            for (int i = 1; i <= n; i++)
            {
                float a = 2f * math.PI * i / n;
                float2 q = c + r * new float2(math.cos(a), math.sin(a));
                Seg(ref segs, prev, q);
                prev = q;
            }
        }

        public static void AddDiamond<TF>(ref TF segs, float2 c, float rx, float ry) where TF : struct, PanoramaPasses.IFloats =>
            AddPoly(ref segs, c + new float2(0f, -ry), c + new float2(rx, 0f), c + new float2(0f, ry), c + new float2(-rx, 0f));

        /// <summary>A straight stroke of width <paramref name="w"/> from a to b (square ends).</summary>
        public static void AddStroke<TF>(ref TF segs, float2 a, float2 b, float w) where TF : struct, PanoramaPasses.IFloats
        {
            float2 t = math.normalizesafe(b - a), n = new float2(-t.y, t.x) * (w * 0.5f);
            AddPoly(ref segs, a + n, b + n, b - n, a - n);
        }

        // ---- the coverage rasterizer -------------------------------------------------------------------------------------------------------

        /// <summary>The coverage (0..1) of the segments over a w x h bitmap (cov resized to w x h): signed area accumulated per cell, then a
        /// running sum per row (nonzero fill).</summary>
        public static void Fill<TF>(ref TF segs, ref TF cov, int w, int h) where TF : struct, PanoramaPasses.IFloats
        {
            cov.Resize(w * h);
            for (int i = 0; i < w * h; i++)
                cov.Set(i, 0f);
            if (w < 3 || h < 1)
                return;
            for (int k = 0; k + 3 < segs.Count; k += 4)
                Accumulate(ref cov, w, h, new float2(segs.Get(k), segs.Get(k + 1)), new float2(segs.Get(k + 2), segs.Get(k + 3)));
            for (int y = 0; y < h; y++)
            {
                float acc = 0f;
                for (int x = 0; x < w; x++)
                {
                    acc += cov.Get(y * w + x);
                    cov.Set(y * w + x, math.min(1f, math.abs(acc)));
                }
            }
        }

        private static void Add<TF>(ref TF a, int i, float v) where TF : struct, PanoramaPasses.IFloats => a.Set(i, a.Get(i) + v);

        private static void Accumulate<TF>(ref TF acc, int w, int h, float2 p0, float2 p1) where TF : struct, PanoramaPasses.IFloats
        {
            if (p0.y == p1.y)
                return;
            float dir = 1f;
            if (p0.y > p1.y)
            {
                dir = -1f;
                float2 t = p0;
                p0 = p1;
                p1 = t;
            }
            float xmax = w - 1.001f;
            p0.x = math.clamp(p0.x, 0f, xmax);
            p1.x = math.clamp(p1.x, 0f, xmax);
            float dxdy = (p1.x - p0.x) / (p1.y - p0.y);
            float x = p0.x;
            if (p0.y < 0f)
                x -= p0.y * dxdy;
            int yStart = math.max(0, (int)math.floor(p0.y)), yEnd = math.min(h, (int)math.ceil(p1.y));
            for (int y = yStart; y < yEnd; y++)
            {
                int row = y * w;
                float dy = math.min(y + 1f, p1.y) - math.max(y, p0.y);
                float xnext = math.clamp(x + dxdy * dy, 0f, xmax);
                float d = dy * dir;
                float x0 = math.min(x, xnext), x1 = math.max(x, xnext);
                float x0f = math.floor(x0);
                int x0i = (int)x0f;
                float x1c = math.ceil(x1);
                int x1i = (int)x1c;
                if (x1i <= x0i + 1)
                {
                    float xmf = 0.5f * (x + xnext) - x0f;
                    Add(ref acc, row + x0i, d - d * xmf);
                    if (x0i + 1 < w)
                        Add(ref acc, row + x0i + 1, d * xmf);
                }
                else
                {
                    float s = 1f / (x1 - x0);
                    float x0r = x0 - x0f;
                    float a0 = 0.5f * s * (1f - x0r) * (1f - x0r);
                    float x1r = x1 - x1c + 1f;
                    float am = 0.5f * s * x1r * x1r;
                    Add(ref acc, row + x0i, d * a0);
                    if (x1i == x0i + 2)
                        Add(ref acc, row + x0i + 1, d * (1f - a0 - am));
                    else
                    {
                        float a1 = s * (1.5f - x0r);
                        Add(ref acc, row + x0i + 1, d * (a1 - a0));
                        for (int xi = x0i + 2; xi < x1i - 1; xi++)
                            Add(ref acc, row + xi, d * s);
                        float a2 = a1 + (x1i - x0i - 3) * s;
                        Add(ref acc, row + x1i - 1, d * (1f - a2 - am));
                    }
                    if (x1i < w)
                        Add(ref acc, row + x1i, d * am);
                }
                x = xnext;
            }
        }

        /// <summary>A halo of radius <paramref name="r"/> (px) around the coverage: 1 within r of the ink, fading over the last pixel
        /// (a two-pass chamfer distance: 1 and 1.414 steps, close to round).</summary>
        public static void Halo<TF>(ref TF cov, ref TF halo, int w, int h, float r) where TF : struct, PanoramaPasses.IFloats
        {
            halo.Resize(w * h);
            const float Far = 1e6f, D1 = 1f, D2 = 1.4142f;
            for (int i = 0; i < w * h; i++)
            {
                float c = cov.Get(i);
                halo.Set(i, c >= 0.5f ? 0f : c > 0.02f ? 0.5f - c + 0.5f : Far);
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    float v = halo.Get(i);
                    if (x > 0) v = math.min(v, halo.Get(i - 1) + D1);
                    if (y > 0)
                    {
                        v = math.min(v, halo.Get(i - w) + D1);
                        if (x > 0) v = math.min(v, halo.Get(i - w - 1) + D2);
                        if (x < w - 1) v = math.min(v, halo.Get(i - w + 1) + D2);
                    }
                    halo.Set(i, v);
                }
            for (int y = h - 1; y >= 0; y--)
                for (int x = w - 1; x >= 0; x--)
                {
                    int i = y * w + x;
                    float v = halo.Get(i);
                    if (x < w - 1) v = math.min(v, halo.Get(i + 1) + D1);
                    if (y < h - 1)
                    {
                        v = math.min(v, halo.Get(i + w) + D1);
                        if (x < w - 1) v = math.min(v, halo.Get(i + w + 1) + D2);
                        if (x > 0) v = math.min(v, halo.Get(i + w - 1) + D2);
                    }
                    halo.Set(i, v);
                }
            for (int i = 0; i < w * h; i++)
                halo.Set(i, math.saturate(r + 0.5f - halo.Get(i)));
        }

        // ---- the canvas (RGBA packed as TrailMapRules.PackRgba, row 0 at the top) ---------------------------------------------------------

        public static float3 Unpack(uint c) => new float3(c & 0xFF, (c >> 8) & 0xFF, (c >> 16) & 0xFF);

        public static uint Pack(float3 c) => TrailMapRules.PackRgba(c);

        private static float Sample<TF>(ref TF a, int w, int h, float u, float v) where TF : struct, PanoramaPasses.IFloats
        {
            int x0 = (int)math.floor(u), y0 = (int)math.floor(v);
            float fx = u - x0, fy = v - y0;
            float s00 = At(ref a, w, h, x0, y0), s10 = At(ref a, w, h, x0 + 1, y0), s01 = At(ref a, w, h, x0, y0 + 1), s11 = At(ref a, w, h, x0 + 1, y0 + 1);
            return math.lerp(math.lerp(s00, s10, fx), math.lerp(s01, s11, fx), fy);
        }

        private static float At<TF>(ref TF a, int w, int h, int x, int y) where TF : struct, PanoramaPasses.IFloats =>
            x < 0 || y < 0 || x >= w || y >= h ? 0f : a.Get(y * w + x);

        /// <summary>Blends a w x h bitmap into the canvas: its center at <paramref name="center"/> (canvas px), turned
        /// <paramref name="angleDeg"/> clockwise. The halo (when <paramref name="haloAlpha"/> > 0) first, then the ink by coverage.</summary>
        public static void Blit<TP, TF>(ref TP canvas, int cw, int ch, ref TF cov, ref TF halo, int w, int h, float2 center, float angleDeg,
            float3 ink, float3 haloColor, float haloAlpha)
            where TP : struct, PanoramaPasses.IItems<uint> where TF : struct, PanoramaPasses.IFloats
        {
            float a = math.radians(angleDeg), cs = math.cos(a), sn = math.sin(a);
            float2 half = new float2(w, h) * 0.5f;
            // the canvas box the turned bitmap covers
            float ex = math.abs(cs) * half.x + math.abs(sn) * half.y + 2f, ey = math.abs(sn) * half.x + math.abs(cs) * half.y + 2f;
            int x0 = math.max(0, (int)math.floor(center.x - ex)), x1 = math.min(cw - 1, (int)math.ceil(center.x + ex));
            int y0 = math.max(0, (int)math.floor(center.y - ey)), y1 = math.min(ch - 1, (int)math.ceil(center.y + ey));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float2 p = new float2(x + 0.5f, y + 0.5f) - center;
                    // the inverse turn: canvas -> bitmap
                    float u = cs * p.x + sn * p.y + half.x - 0.5f, v = -sn * p.x + cs * p.y + half.y - 0.5f;
                    if (u < -1f || v < -1f || u > w || v > h)
                        continue;
                    float k = Sample(ref cov, w, h, u, v);
                    float hk = haloAlpha > 0f ? Sample(ref halo, w, h, u, v) * haloAlpha : 0f;
                    if (k <= 0.002f && hk <= 0.002f)
                        continue;
                    int i = y * cw + x;
                    float3 c = Unpack(canvas.Get(i));
                    if (hk > 0f)
                        c = math.lerp(c, haloColor, hk);
                    if (k > 0f)
                        c = math.lerp(c, ink, k);
                    canvas.Set(i, Pack(c));
                }
        }

        /// <summary>An axis-aligned fill (whole pixels) of the canvas, blended by <paramref name="alpha"/>.</summary>
        public static void FillRect<TP>(ref TP canvas, int cw, int ch, int x0, int y0, int x1, int y1, float3 color, float alpha)
            where TP : struct, PanoramaPasses.IItems<uint>
        {
            x0 = math.max(0, x0);
            y0 = math.max(0, y0);
            x1 = math.min(cw, x1);
            y1 = math.min(ch, y1);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int i = y * cw + x;
                    canvas.Set(i, alpha >= 1f ? Pack(color) : Pack(math.lerp(Unpack(canvas.Get(i)), color, alpha)));
                }
        }
    }
}
