// PrintSheet.cs - the printed poster around the paintings: where the whole mountain and the small pictures of its parts go, the small map in
// each of them, the band under the paintings (stats, the split by difficulty in percent, key, lifts, trails) and the sheet of its own that a
// long trail list takes. Commands and strings as in PosterRules; pure (no engine call), so the export and the host build the same sheet.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PrintSheet
    {
        /// <summary>Beside: the whole mountain with the small pictures in a column on its right. Over: the whole mountain across the sheet, the
        /// small pictures framed on ground without a trail or lift.</summary>
        public const int Beside = 0, Over = 1;

        public struct TrailRow
        {
            public int Number, Shape;      // Number 0 = none
            public string Name, Length, Top, Bottom, Drop;
            public float3 Color;
        }

        /// <summary>The words of the trail table and the shapes of the split (one per PosterRules.Facts.ShareCounts entry).</summary>
        public sealed class Facts
        {
            public string TrailsTitle = "Trails", HeadTrail = "Trail", HeadLength = "Length", HeadTop = "Top", HeadBottom = "Bottom", HeadDrop = "Drop";
            public float LongestM;
            public string OtherSheet = "The trail list is on the second sheet.";
            public readonly List<TrailRow> Trails = new List<TrailRow>();
            public readonly List<int> ShareShapes = new List<int>();
        }

        // ---- the split by difficulty -------------------------------------------------------------------------------------------------------

        /// <summary>Whole percents of the counts that add up to 100 (largest remainder; at equal remainders the larger count, then the earlier
        /// one). All zero without a count.</summary>
        public static int[] Percents(IReadOnlyList<int> counts)
        {
            int n = counts?.Count ?? 0, total = 0, given = 0;
            var pct = new int[n];
            for (int i = 0; i < n; i++)
                total += math.max(0, counts[i]);
            if (total == 0)
                return pct;
            var rest = new long[n];
            for (int i = 0; i < n; i++)
            {
                long share = 100L * math.max(0, counts[i]);
                pct[i] = (int)(share / total);
                rest[i] = share % total;
                given += pct[i];
            }
            for (; given < 100; given++)
            {
                int best = -1;
                for (int i = 0; i < n; i++)
                    if (rest[i] > 0 && (best < 0 || rest[i] > rest[best] || rest[i] == rest[best] && counts[i] > counts[best]))
                        best = i;
                pct[best]++;
                rest[best] = 0;
            }
            return pct;
        }

        /// <summary>Labels of width <paramref name="wide"/> centered at <paramref name="at"/> (ascending), pushed apart until none overlap and all
        /// lie in 0 .. room.</summary>
        public static void Spread(float[] at, float wide, float room)
        {
            for (int i = 0; i < at.Length; i++)
                at[i] = math.max(at[i], i == 0 ? 0.5f * wide : at[i - 1] + wide);
            for (int i = at.Length - 1; i >= 0; i--)
                at[i] = math.min(at[i], i == at.Length - 1 ? room - 0.5f * wide : at[i + 1] - wide);
        }

        // ---- the paintings -----------------------------------------------------------------------------------------------------------------

        /// <summary>Beside: the whole mountain's share of the sheet's width.</summary>
        public const float MainShare = 0.75f;

        /// <summary>The type of the small pictures against the whole mountain's.</summary>
        public const float SmallType = 0.74f;

        public static int MainW(int layout, int parts, int w) => layout == Over || parts < 1 ? w : (int)(w * MainShare) & ~1;

        private static PosterRules.InsetLayout Box(float x, float y, float w, float h, int paintH)
        {
            float k = paintH / 1900f, pad = math.max(5f, 9f * k), head = math.max(14f, paintH * 0.0165f);
            var lay = new PosterRules.InsetLayout { X = math.floor(x), Y = math.floor(y), W = math.floor(w), H = math.floor(h), Pad = pad, HeadPx = head, K = k };
            lay.PicX = math.floor(lay.X + pad);
            lay.PicY = math.floor(lay.Y + pad + head * 1.35f);
            lay.PicW = (int)math.floor(lay.X + lay.W - pad - lay.PicX) & ~1;
            lay.PicH = (int)math.floor(lay.Y + lay.H - pad - lay.PicY) & ~1;
            return lay;
        }

        /// <summary>Beside: small picture i of n in the column, all of one size. A column too long for its pictures keeps their shape and centers them.</summary>
        public static PosterRules.InsetLayout Column(int w, int paintH, int n, int i)
        {
            float k = paintH / 1900f, gap = 14f * k, edge = PosterRules.NeatlineReserve * k + 4f * k;
            float x = MainW(Beside, n, w) + gap, cw = w - edge - x, ch = paintH - 2f * edge;
            float h = math.min((ch - (n - 1) * gap) / n, cw * 1.02f), top = edge + 0.5f * (ch - n * h - (n - 1) * gap);
            return Box(x, top + i * (h + gap), cw, h, paintH);
        }

        /// <summary>Over: the sizes tried for the small pictures (shares of the sheet's width) and their shape.</summary>
        public static readonly float[] OverShares = { 0.225f, 0.20f, 0.175f };
        public const float OverAspect = 1.38f;

        /// <summary>Over: a place for each of n small pictures of one size along the left and right edges, clear of the lines (overlay records), of the
        /// taken boxes and of one another, off the pictograms' places and off water and shores (<paramref name="ground"/>:
        /// PanoramaWork.OvGround) where other ground is free. False when not all fit at any size without hiding a lake; the caller takes the
        /// layout Beside then.</summary>
        public static bool Place(int w, int paintH, int n, float[] lines, float[] ground, IReadOnlyList<float2> icons, IReadOnlyList<float4> taken, PosterRules.InsetLayout[] into)
        {
            float k = paintH / 1900f, edge = PosterRules.NeatlineReserve * k + 14f * k, gap = 18f * k, clear = 30f * k, least = float.MaxValue;
            for (int size = 0; size < OverShares.Length; size++)
            {
                float share = OverShares[size], hides = 0f;
                float bw = w * share, bh = bw / OverAspect;
                var boxes = new List<float4>();
                foreach (float4 t in taken)
                    boxes.Add(t);
                int placed = 0;
                for (; placed < n; placed++)
                {
                    float best = float.MaxValue;
                    float2 at = default;
                    float over = 0f;
                    for (int side = 0; side < 2; side++)
                        for (float y = paintH - edge - bh; y >= edge; y -= 12f * k)
                        {
                            float x = side == 0 ? w - edge - bw : edge;
                            // low on the sheet, where the ground is empty; the right edge before the left
                            var box = new float4(x, y, bw, bh);
                            float covers = Covers(box, ground, w, paintH), cost = (paintH - y) / paintH + 0.35f * side + CostWater * covers;
                            if (cost < best && covers < MostWater && Free(box, boxes, gap, lines, w, paintH, clear) && !AnyIn(icons, box, 2f * clear))
                            {
                                best = cost;
                                over = covers;
                                at = new float2(x, y);
                            }
                        }
                    if (best == float.MaxValue)
                        break;
                    boxes.Add(new float4(at, bw, bh));
                    hides += over;
                }
                // a smaller size only when it leaves clearly more of the water in sight
                if (placed < n || hides + 0.1f * size >= least)
                    continue;
                least = hides + 0.1f * size;
                // in reading order: the left edge from the top, then the right one
                boxes.RemoveRange(0, taken.Count);
                boxes.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
                for (int i = 0; i < n; i++)
                    into[i] = Box(boxes[i].x, boxes[i].y, bw, bh, paintH);
            }
            return least < float.MaxValue;
        }

        /// <summary>What a small picture over water costs beside its other wishes, and the most of it one may cover (Covers).</summary>
        public const float CostWater = 4f, MostWater = 0.22f;

        /// <summary>How much of the background's water a box hides: the mean of the ground cells under it.</summary>
        public static float Covers(float4 b, float[] ground, int w, int h)
        {
            const int cols = PanoramaPasses.GroundCols, rows = PanoramaPasses.GroundRows;
            if (ground == null || ground.Length < cols * rows)
                return 0f;
            int2 a = math.clamp((int2)math.floor(b.xy / new float2(w, h) * new float2(cols, rows)), 0, new int2(cols, rows) - 1);
            int2 e = math.clamp((int2)math.floor((b.xy + b.zw) / new float2(w, h) * new float2(cols, rows)), 0, new int2(cols, rows) - 1);
            float sum = 0f;
            for (int y = a.y; y <= e.y; y++)
                for (int x = a.x; x <= e.x; x++)
                    sum += ground[y * cols + x];
            return sum / ((e.x - a.x + 1) * (e.y - a.y + 1));
        }

        private static bool AnyIn(IReadOnlyList<float2> points, float4 b, float clear)
        {
            for (int i = 0; points != null && i < points.Count; i++)
                if (math.all(points[i] > b.xy - clear) && math.all(points[i] < b.xy + b.zw + clear))
                    return true;
            return false;
        }

        private static bool Free(float4 b, List<float4> boxes, float gap, float[] lines, int w, int h, float clear)
        {
            foreach (float4 o in boxes)
                if (b.x < o.x + o.z + gap && b.x + b.z + gap > o.x && b.y < o.y + o.w + gap && b.y + b.w + gap > o.y)
                    return false;
            return LinesIn(b, lines, w, h, clear) == 0;
        }

        /// <summary>How many points of the trails, lifts and buildings lie in a box widened by <paramref name="clear"/> (a crossing segment counts one).</summary>
        public static int LinesIn(float4 b, float[] lines, int w, int h, float clear)
        {
            int hits = 0;
            float2 half = 0.5f * b.zw + clear, c = b.xy + 0.5f * b.zw, scale = new float2(w, h) / TrailMapRules.MapUnits;
            for (int at = 0; at + 2 < lines.Length; at += 3 + 3 * (int)lines[at + 2])
            {
                if ((int)lines[at] == PanoramaPasses.LineRoad)
                    continue;
                float2 prev = default;
                for (int i = 0; i < (int)lines[at + 2]; i++)
                {
                    float2 p = new float2(lines[at + 3 + 3 * i], lines[at + 4 + 3 * i]) * scale - c;
                    if (math.all(math.abs(p) < half) || i > 0 && PosterRules.SegmentInBox(prev, p, half.x, half.y))
                        hits++;
                    prev = p;
                }
            }
            return hits;
        }

        // ---- the small map in a small picture -----------------------------------------------------------------------------------------------

        /// <summary>Its width as a share of the picture's.</summary>
        public const float LocatorShare = 0.22f;

        /// <summary>The corner of a small picture (0..W, 0..H) that covers the fewest lines; the lower corners at equal counts.</summary>
        public static float4 LocatorBox(int w, int h, float aspect, float[] lines)
        {
            int2 size = LocatorSize(w, aspect);
            float lw = size.x, lh = size.y, m = math.floor(w * 0.012f);
            float4 best = default;
            int fewest = int.MaxValue;
            for (int c = 0; c < 4; c++)
            {
                var b = new float4(c % 2 == 0 ? m : w - m - lw, c < 2 ? h - m - lh : m, lw, lh);
                int n = LinesIn(b, lines, w, h, 0.01f * w);
                if (n < fewest)
                {
                    fewest = n;
                    best = b;
                }
            }
            return best;
        }

        /// <summary>How much of the paper's white the small map takes (Thumb).</summary>
        public const float ThumbLighten = 0.35f;

        /// <summary>The small map's size in a picture <paramref name="w"/> px wide; <paramref name="aspect"/>: the whole mountain's picture.</summary>
        public static int2 LocatorSize(int w, float aspect)
        {
            float lw = math.floor(w * LocatorShare);
            return new int2((int)lw, (int)math.floor(lw / math.max(0.5f, aspect)));
        }

        /// <summary>The whole mountain's painting, averaged down into a box of the sheet and lightened, so the marked part stands out.</summary>
        public static void Thumb<TP>(ref TP src, int sw, int sh, ref TP dst, int dw, int4 box, float lighten)
            where TP : struct, PanoramaPasses.IItems<uint>
        {
            for (int y = 0; y < box.w; y++)
                for (int x = 0; x < box.z; x++)
                {
                    int x0 = x * sw / box.z, x1 = math.max(x0 + 1, (x + 1) * sw / box.z), y0 = y * sh / box.w, y1 = math.max(y0 + 1, (y + 1) * sh / box.w);
                    float3 sum = default;
                    int n = 0;
                    for (int v = y0; v < y1; v += 2)
                        for (int u = x0; u < x1; u += 2, n++)
                            sum += PosterText.Unpack(src.Get(v * sw + u));
                    dst.Set((box.y + y) * dw + box.x + x, PosterText.Pack(math.lerp(sum / math.max(1, n), PosterRules.PanoPaper, lighten)));
                }
        }

        /// <summary>The small map's lines over its thumbnail (box in sheet px): the trails and lifts of the marked part in the lift ink, the others faint.
        /// <paramref name="lines"/>: the whole mountain's overlay; <paramref name="ownTrail"/> / <paramref name="ownLift"/>: the marked ones.</summary>
        public static void Locator(List<float> cmd, float4 box, float[] lines, Func<int, bool> ownTrail, Func<int, bool> ownLift, float k)
        {
            float2 scale = box.zw / TrailMapRules.MapUnits;
            for (int pass = 0; pass < 3; pass++)
                for (int at = 0; at + 2 < lines.Length; at += 3 + 3 * (int)lines[at + 2])
                {
                    int kind = (int)lines[at], index = (int)lines[at + 1], n = (int)lines[at + 2];
                    if (kind != PanoramaPasses.LineTrail && kind != PanoramaPasses.LineLift || (kind == PanoramaPasses.LineLift ? ownLift(index) : ownTrail(index)) != (pass > 0))
                        continue;
                    int step = math.max(1, n / 24);
                    for (int i = 0; i + 1 < n; i += step)
                    {
                        int j = math.min(n - 1, i + step);
                        float2 a = math.clamp(box.xy + new float2(lines[at + 3 + 3 * i], lines[at + 4 + 3 * i]) * scale, box.xy, box.xy + box.zw);
                        float2 b = math.clamp(box.xy + new float2(lines[at + 3 + 3 * j], lines[at + 4 + 3 * j]) * scale, box.xy, box.xy + box.zw);
                        PosterRules.Line(cmd, a.x, a.y, b.x, b.y, (pass == 0 ? 1.4f : pass == 1 ? 5f : 2.6f) * k, pass == 0 ? PosterRules.BandDim : pass == 1 ? PosterRules.White : PrintRules.LiftInk, pass == 0 ? 0.55f : 1f);
                    }
                }
            float t = math.max(1.5f, 2f * k);
            PosterRules.Rect(cmd, box.x - t, box.y - t, box.x + box.z + t, box.y, PosterRules.Ink);
            PosterRules.Rect(cmd, box.x - t, box.y + box.w, box.x + box.z + t, box.y + box.w + t, PosterRules.Ink);
            PosterRules.Rect(cmd, box.x - t, box.y, box.x, box.y + box.w, PosterRules.Ink);
            PosterRules.Rect(cmd, box.x + box.z, box.y, box.x + box.z + t, box.y + box.w, PosterRules.Ink);
        }

        // ---- the band -----------------------------------------------------------------------------------------------------------------------

        /// <summary>The band's type at the poster's width: rows, body, column heads, section heads, values.</summary>
        public const float RowH = 37f, BodyPx = 28f, HeadPx = 20f, SectionPx = 29f, SectionH = 54f, ValuePx = 39f, Margin = 58f, Gutter = 56f, PadY = 30f;

        /// <summary>The most trail rows a column of the band holds; a list over two such columns goes to a sheet of its own.</summary>
        public const int BandRows = 12;

        public static bool OwnSheet(int trails) => trails > 2 * BandRows;

        private static int Half(int n) => (n + 1) / 2;

        public static int BandHeight(PosterRules.Facts f, Facts p)
        {
            bool own = OwnSheet(p.Trails.Count);
            int lifts = own && f.Lifts.Count > 8 ? Half(f.Lifts.Count) : f.Lifts.Count, trails = own ? 0 : Half(p.Trails.Count);
            float rows = SectionH + RowH * (1 + math.max(math.min(lifts, BandRows + 1), trails)), stats = SectionH + 90f + 2f * 104f, key = SectionH + RowH * KeyRows(f);
            int h = (int)math.ceil(math.max(rows, math.max(stats, key)) + 2f * PadY + 14f);
            return h + (h & 1);
        }

        private static int KeyRows(PosterRules.Facts f) => PosterRules.KeyRows(f.Key.Count + 1 + f.Services.Count, PosterRules.PictoRows(f.PictoMask)) + 1;

        private static int Put(List<string> s, string t) => PosterRules.AddString(s, t);

        private static void Section(List<float> cmd, List<string> strings, string text, float x, float y, float w)
        {
            PosterRules.Text(cmd, Put(strings, text.ToUpperInvariant()), x, y + SectionPx * 0.8f, w, SectionPx, PosterText.WeightBold, PosterRules.AlignLeft, PosterRules.Accent, track: 0.08f);
            PosterRules.Rect(cmd, x, y + SectionPx * 1.12f, x + 72f, y + SectionPx * 1.12f + 4f, PosterRules.Accent);
        }

        private static void ColumnHead(List<float> cmd, List<string> strings, string text, float x, float y, float w, bool right) =>
            PosterRules.Text(cmd, Put(strings, text.ToUpperInvariant()), x, y + 0.5f * RowH + 0.36f * HeadPx, w, HeadPx, PosterText.WeightBold, right ? PosterRules.AlignRight : PosterRules.AlignLeft, PosterRules.BandDim, track: 0.06f);

        /// <summary>The band under the paintings, on a sheet of the poster's size. <paramref name="title"/>: the painting had no free corner for
        /// the title plate, so the band begins with the area's name.</summary>
        public static void Band(PosterRules.Facts f, Facts p, int w, int top, int h, bool title, List<string> strings, List<float> cmd)
        {
            PosterRules.Rect(cmd, 0, top, w, h, PosterRules.PanoPaper);
            PosterRules.Grain(cmd, 0, top, w, h, 1f);
            PosterRules.Rect(cmd, 0, top, w, top + 4f, PosterRules.Accent);
            bool own = OwnSheet(p.Trails.Count);
            float y0 = top + PadY, statsW = 660f, keyW = f.PictoMask != 0 ? 560f : 400f, x = Margin;
            if (title)
            {
                const float tw = 560f;
                PosterRules.Text(cmd, Put(strings, f.Area), x, y0 + 84f, tw, 96f, PosterText.WeightBold, PosterRules.AlignLeft, PosterRules.Ink);
                PosterRules.Text(cmd, Put(strings, f.Title), x, y0 + 150f, tw, 48f, PosterRules.DisplayWeight, PosterRules.AlignLeft, PosterRules.BandDim);
                PosterRules.Text(cmd, Put(strings, (f.Season ?? "").ToUpperInvariant()), x, y0 + 200f, tw, 29f, PosterText.WeightBold, PosterRules.AlignLeft, PosterRules.Accent, track: 0.08f);
                x += tw + Gutter;
            }
            Stats(f, p, x, y0, statsW, strings, cmd);
            x += statsW + Gutter;
            Key(f, x, y0, keyW, strings, cmd);
            x += keyW + Gutter;
            float room = w - Margin - x;
            if (own)
            {
                Lifts(f, x, y0, room, f.Lifts.Count > 8 ? 2 : 1, strings, cmd);
                PosterRules.Text(cmd, Put(strings, p.OtherSheet), w - Margin, y0 + SectionPx * 0.8f, 0.4f * room, HeadPx * 1.2f, PosterText.WeightRegular, PosterRules.AlignRight, PosterRules.BandDim);
                return;
            }
            float liftsW = 0.37f * (room - Gutter);
            Lifts(f, x, y0, liftsW, 1, strings, cmd);
            x += liftsW + Gutter;
            Section(cmd, strings, p.TrailsTitle, x, y0, 600f);
            int cols = p.Trails.Count > 6 ? 2 : 1;
            Trails(p, x, y0 + SectionH, w - Margin - x, cols, cols == 2 ? Half(p.Trails.Count) : p.Trails.Count, 1f, strings, cmd);
        }

        private static void Stats(PosterRules.Facts f, Facts p, float x, float y, float w, List<string> strings, List<float> cmd)
        {
            Section(cmd, strings, f.StatsTitle, x, y, w);
            y += SectionH;
            int total = 0, shown = 0;
            foreach (int n in f.ShareCounts)
            {
                total += math.max(0, n);
                shown += n > 0 ? 1 : 0;
            }
            PosterRules.Rect(cmd, x, y, x + w, y + 20f, PosterRules.BandTrack);
            if (total > 0)
                PosterRules.ShareBar(cmd, f, x, y, w, 20f, total);
            int[] pct = Percents(f.ShareCounts);
            var at = new float[shown];
            float sum = 0f;
            for (int i = 0, k = 0; i < pct.Length; i++)
            {
                if (f.ShareCounts[i] <= 0)
                    continue;
                at[k++] = w * (sum + 0.5f * f.ShareCounts[i]) / total;
                sum += f.ShareCounts[i];
            }
            Spread(at, 116f, w);
            for (int i = 0, k = 0; i < pct.Length; i++)
            {
                if (f.ShareCounts[i] <= 0)
                    continue;
                int shape = i < p.ShareShapes.Count ? p.ShareShapes[i] : PosterRules.MarkNone;
                float mw = PosterRules.MarkWidth(shape, 22f), cx = x + at[k++] - 0.5f * (mw + 8f + 52f), cy = y + 46f;
                PosterRules.Mark(cmd, shape, cx + 0.5f * mw, cy, 22f, f.ShareColors[i], 1.5f);
                PosterRules.Text(cmd, Put(strings, pct[i].ToString(System.Globalization.CultureInfo.InvariantCulture) + "%"), cx + mw + 8f, cy + 0.36f * BodyPx, 80f, BodyPx, PosterText.WeightBold, PosterRules.AlignLeft, PosterRules.Ink);
            }
            y += 90f;
            for (int i = 0; i < 8; i++)
            {
                float cw = w / 4f, cx = x + i % 4 * cw, cy = y + i / 4 * 104f, icon = i < 3 ? 23f : 0f;
                PosterRules.Text(cmd, Put(strings, f.StatValue[i] ?? "–"), cx, cy + ValuePx * 0.8f, cw - 14f, ValuePx, PosterText.WeightBold, PosterRules.AlignLeft, PosterRules.Ink);
                float ly = cy + ValuePx * 0.8f + 32f;
                if (icon > 0f)
                    PosterRules.Pictogram(cmd, i, cx + 0.5f * icon, ly - 7f, icon);
                PosterRules.Text(cmd, Put(strings, (f.StatLabel[i] ?? "").ToUpperInvariant()), cx + (icon > 0f ? icon + 7f : 0f), ly, cw - 14f - (icon > 0f ? icon + 7f : 0f), HeadPx, PosterText.WeightBold,
                    PosterRules.AlignLeft, PosterRules.BandDim, track: 0.05f);
            }
        }

        private static void Key(PosterRules.Facts f, float x, float y, float w, List<string> strings, List<float> cmd)
        {
            Section(cmd, strings, f.KeyTitle, x, y, w);
            y += SectionH;
            float mark = 26f, word = x + 64f, top = y, left = f.PictoMask != 0 ? 0.5f * w - 12f : w;
            foreach (PosterRules.KeyRow row in f.Key)
            {
                PosterRules.Mark(cmd, row.Shape, x + 0.5f * PosterRules.MarkWidth(row.Shape, mark), y + 0.5f * RowH, mark, row.Color, 2f);
                PosterRules.Text(cmd, Put(strings, row.Word), word, y + 0.5f * RowH + 0.36f * BodyPx, x + left - word, BodyPx, PosterText.WeightRegular, PosterRules.AlignLeft, PosterRules.Ink);
                y += RowH;
            }
            PosterRules.Line(cmd, x + 2f, y + 0.5f * RowH, x + 46f, y + 0.5f * RowH, 7f, PrintRules.LiftInk);
            PosterRules.Text(cmd, Put(strings, f.LiftWord), word, y + 0.5f * RowH + 0.36f * BodyPx, x + left - word, BodyPx, PosterText.WeightRegular, PosterRules.AlignLeft, PosterRules.Ink);
            y += RowH;
            foreach (string service in f.Services)
            {
                PosterRules.Text(cmd, Put(strings, service), x, y + 0.5f * RowH + 0.36f * BodyPx, left, BodyPx, PosterText.WeightRegular, PosterRules.AlignLeft, PosterRules.Ink);
                y += RowH;
            }
            int left0 = f.Key.Count + 1 + f.Services.Count, glyphs = PosterRules.PictoRows(f.PictoMask), rows = PosterRules.KeyRows(left0, glyphs), inLeft = math.max(0, glyphs - rows);
            if (f.PictoMask != 0)
            {
                int slot0 = strings.Count;
                for (int id = 0; id < Pictos.Count; id++)
                    Put(strings, f.PictoWords[id] ?? "");
                PosterRules.KeyPictos(cmd, f.PictoMask, slot0, x, w, left, y, top, RowH, BodyPx, 1f, left0, PosterRules.Ink);
            }
            y = math.max(y + inLeft * RowH, top + RowH * math.max(0, glyphs - inLeft));
            PosterRules.Text(cmd, Put(strings, f.Safety), x, y + 0.6f * RowH + 0.36f * BodyPx, w, BodyPx, PosterText.WeightBold, PosterRules.AlignLeft, PosterRules.Ink);
        }

        private static readonly float[] LiftCols = { 0.33f, 0.25f, 0.14f, 0.13f, 0.15f };

        private static void Lifts(PosterRules.Facts f, float x, float y, float w, int cols, List<string> strings, List<float> cmd)
        {
            Section(cmd, strings, f.LiftsTitle, x, y, w);
            y += SectionH;
            int n = f.Lifts.Count, per = math.min(cols == 2 ? Half(n) : n, BandRows + 1), shown = n > cols * per ? cols * per - 1 : n;
            float cw = (w - (cols - 1) * Gutter) / cols;
            for (int c = 0; c < cols; c++)
            {
                float cx = x + c * (cw + Gutter);
                for (int r = -1; r < per; r++)
                {
                    int i = c * per + r;
                    float ry = y + RowH * (r + 1), by = ry + 0.5f * RowH + 0.36f * BodyPx, at = cx;
                    if (r >= 0 && i == shown && shown < n)
                        PosterRules.Text(cmd, Put(strings, f.MoreLifts(n - shown)), cx, by, cw, BodyPx, PosterText.WeightRegular, PosterRules.AlignLeft, PosterRules.BandDim);
                    if (r >= 0 && i >= shown)
                        break;
                    if (r >= 0 && (r & 1) == 1)
                        PosterRules.Rect(cmd, cx - 8f, ry, cx + cw + 8f, ry + RowH, PosterRules.Accent, PosterRules.ZebraAlpha);
                    for (int q = 0; q < 5; q++)
                    {
                        float qw = cw * LiftCols[q];
                        bool right = q >= 2;
                        if (r < 0)
                            ColumnHead(cmd, strings, q == 0 ? f.HeadName : q == 1 ? f.HeadType : q == 2 ? f.HeadLength : q == 3 ? f.HeadRide : f.HeadCapacity, right ? at + qw : at, ry, qw - 10f, right);
                        else
                        {
                            PosterRules.LiftRow l = f.Lifts[i];
                            PosterRules.Text(cmd, Put(strings, (q == 0 ? l.Name : q == 1 ? l.Type : q == 2 ? l.Length : q == 3 ? l.Ride : l.Capacity) ?? "–"), right ? at + qw : at, by, qw - 10f, BodyPx,
                                q == 0 ? PosterText.WeightBold : PosterText.WeightRegular, right ? PosterRules.AlignRight : PosterRules.AlignLeft, q == 0 ? PosterRules.Accent : PosterRules.Ink);
                        }
                        at += qw;
                    }
                }
                PosterRules.Rect(cmd, cx, y + RowH - 2f, cx + cw, y + RowH, PosterRules.BandRule);
            }
        }

        /// <summary>The trail table's columns: number, mark, name, length, top, bottom, drop.</summary>
        private static readonly float[] TrailCols = { 0.055f, 0.065f, 0.33f, 0.14f, 0.14f, 0.145f, 0.125f };

        private static void Trails(Facts p, float x, float y, float w, int cols, int per, float scale, List<string> strings, List<float> cmd)
        {
            float gutter = Gutter * scale, cw = (w - (cols - 1) * gutter) / cols, rowH = RowH * scale, body = BodyPx * scale, head = HeadPx * scale;
            string[] heads = { "", "", p.HeadTrail, p.HeadLength, p.HeadTop, p.HeadBottom, p.HeadDrop };
            for (int c = 0; c < cols; c++)
            {
                float cx = x + c * (cw + gutter);
                for (int r = -1; r < per; r++)
                {
                    int i = c * per + r;
                    if (r >= 0 && i >= p.Trails.Count)
                        break;
                    float ry = y + rowH * (r + 1), at = cx;
                    if (r >= 0 && (r & 1) == 1)
                        PosterRules.Rect(cmd, cx - 8f, ry, cx + cw + 8f, ry + rowH, PosterRules.Accent, PosterRules.ZebraAlpha);
                    for (int q = 0; q < 7; q++)
                    {
                        float qw = cw * TrailCols[q];
                        bool right = q >= 3;
                        if (r < 0)
                        {
                            if (heads[q].Length > 0)
                                PosterRules.Text(cmd, Put(strings, heads[q].ToUpperInvariant()), right ? at + qw : at, ry + 0.5f * rowH + 0.36f * head, qw - 8f, head, PosterText.WeightBold,
                                    right ? PosterRules.AlignRight : PosterRules.AlignLeft, PosterRules.BandDim, track: 0.06f);
                        }
                        else if (q == 1)
                            PosterRules.Mark(cmd, p.Trails[i].Shape, at + 0.42f * qw, ry + 0.5f * rowH, 0.82f * body, p.Trails[i].Color, 1.5f);
                        else
                        {
                            TrailRow t = p.Trails[i];
                            string text = q == 0 ? (t.Number > 0 ? t.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "") : q == 2 ? t.Name : q == 3 ? t.Length : q == 4 ? t.Top : q == 5 ? t.Bottom : t.Drop;
                            bool end = right || q == 0;
                            PosterRules.Text(cmd, Put(strings, text), end ? at + qw - (q == 0 ? 0.12f * qw : 0f) : at, ry + 0.5f * rowH + 0.36f * body, qw - 8f, body, q == 2 || q == 0 ? PosterText.WeightBold : PosterText.WeightRegular,
                                end ? PosterRules.AlignRight : PosterRules.AlignLeft, PosterRules.Ink);
                        }
                        at += qw;
                    }
                }
                PosterRules.Rect(cmd, cx, y + rowH - 2f, cx + cw, y + rowH, PosterRules.BandRule);
            }
        }

        /// <summary>The drop the table shows: the difference of the two heights as it rounds them, so a row adds up.</summary>
        public static float Drop(float topM, float bottomM, float unitsPerMeter) => (math.round(topM * unitsPerMeter) - math.round(bottomM * unitsPerMeter)) / unitsPerMeter;

        /// <summary>The order of the trail table: by number, then the trails without one by name.</summary>
        public static void Sort(List<TrailRow> rows) =>
            rows.Sort((a, b) => a.Number > 0 != b.Number > 0 ? (a.Number > 0 ? -1 : 1) : a.Number != b.Number ? a.Number.CompareTo(b.Number) : string.CompareOrdinal(a.Name, b.Name));

        /// <summary>The trail list on a sheet of its own (w x h): the area's name, the list in as few columns as keep the type large.</summary>
        public static void TrailSheet(PosterRules.Facts f, Facts p, int w, int h, List<string> strings, List<float> cmd)
        {
            PosterRules.Rect(cmd, 0, 0, w, h, PosterRules.PanoPaper);
            PosterRules.Grain(cmd, 0, 0, w, h, 1f);
            float m = 130f, top = 330f;
            PosterRules.Text(cmd, Put(strings, f.Area), m, 180f, 0.6f * w, 110f, PosterText.WeightBold, PosterRules.AlignLeft, PosterRules.Ink);
            PosterRules.Text(cmd, Put(strings, p.TrailsTitle.ToUpperInvariant()), m, 250f, 0.5f * w, 44f, PosterText.WeightBold, PosterRules.AlignLeft, PosterRules.Accent, track: 0.08f);
            PosterRules.Text(cmd, Put(strings, (f.Season ?? "").ToUpperInvariant()), w - m, 180f, 0.3f * w, 44f, PosterText.WeightBold, PosterRules.AlignRight, PosterRules.BandDim, track: 0.08f);
            PosterRules.Rect(cmd, m, 290f, w - m, 296f, PosterRules.Accent);
            int n = p.Trails.Count, cols = 1;
            float scale = 1f;
            for (; cols < 4; cols++)
            {
                // 1.0 = the band's type at 850 px a column
                scale = math.min((w - 2f * m - (cols - 1) * Gutter * 1.6f) / cols / 850f, (h - top - m) / (RowH * ((n + cols - 1) / cols + 1)));
                if (scale >= 1.35f)
                    break;
            }
            cols = math.min(cols, 4);
            scale = math.min(scale, 1.9f);
            Trails(p, m, top, w - 2f * m, cols, (n + cols - 1) / cols, scale, strings, cmd);
        }
    }
}
