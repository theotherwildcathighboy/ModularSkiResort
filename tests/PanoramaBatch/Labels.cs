// The label layer as map lettering: a separate graphic layer over the painting (research section 1.2), here an SVG over the PNG,
// composed to a preview PNG by a headless browser when one is found. In P2 the hub's own SVG layer and label placer take this job;
// this file fixes the lettering style the placer inherits.
// - Trail names run along the trail (straight text rotated to the stretch's chord, flipped to read left to right), dark ink with a
//   soft white halo, the rating symbol leading, no box. A trail with no stretch long enough gets a numbered disc keyed to the legend.
// - A dashed center line in the rating color where a trail crosses open snow (the painting alone cannot carry a run there).
// - Lifts: a crisp ruled line in one accent color, station dots, the name along the line.
// - Poster furniture: a title cartouche, the legend, a compass mark, summit and base elevations.
// Gameface-safe by construction (cohtml 1.7.0f1 checks, P0b report): no textPath (unverified there; the string table names it but the
// JS bindings expose no SVGTextPathElement), no stroke-dasharray (PIPELINE: Gameface draws no dashed lines, so dashes are separate
// path segments), no paint-order (absent from the property table; the halo is a stroked copy of the text under the fill).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class Labels
    {
        // Lettering: a condensed humanist sans for trails (regular, ink), its bold italic for lifts (the lift accent), a slab for the
        // title. The preview uses Windows faces; P2 uses the game's own font set in the same roles.
        private const string FontTrail = "'Bahnschrift SemiCondensed','Bahnschrift','Arial Narrow',sans-serif";
        private const string FontTitle = "'Rockwell','Roboto Slab','Georgia',serif";
        private const string LiftLine = "#222028";
        private const string Ink = "#1b1e26", Halo = "#ffffff", LiftInk = "#8e1b24", Paper = "#f4efe2", Quiet = "#4a4f5c";
        /// <summary>Names never rotate steeper than this (degrees from horizontal); a steeper trail gets its name flat beside it.</summary>
        private const float MaxNameAngle = 40f;

        private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static string F(float v) => v.ToString("F1", CultureInfo.InvariantCulture);

        private static string RatingColor(int band) => band == 1 ? "#1f9a4c" : band == 2 ? "#1f5fc8" : "#15151a";

        /// <summary>A rating mark beside a name is the name's cap height (the face's caps are about 0.72 em; a circle reads small at
        /// equal height, so it gets a little more).</summary>
        private const float RatingCapShare = 0.74f;

        /// <summary>The rating symbol (NA signage: green circle, blue square, black diamond, double black diamond) at (x, y), size s,
        /// with a thin white keyline.</summary>
        private static string Symbol(int band, float x, float y, float s, float k)
        {
            string key = $" stroke='{Halo}' stroke-width='{F(1.1f * k)}' stroke-linejoin='round'";
            switch (band)
            {
                case 1:
                    return $"<circle cx='{F(x)}' cy='{F(y)}' r='{F(s * 0.5f)}' fill='#1f9a4c'{key}/>";
                case 2:
                    return $"<rect x='{F(x - s * 0.45f)}' y='{F(y - s * 0.45f)}' width='{F(s * 0.9f)}' height='{F(s * 0.9f)}' fill='#1f5fc8'{key}/>";
                case 3:
                    return Diamond(x, y, s, key);
                default:
                    // two diamonds with a clear 2 px (1080p) gap between the tips, so they never read as one blob
                    float dOff = DoubleOff(s, k);
                    return Diamond(x - dOff, y, s * 0.85f, key) + Diamond(x + dOff, y, s * 0.85f, key);
            }
        }

        private static float DoubleOff(float s, float k) => s * 0.85f * 0.48f + 1f * k + 0.55f * k;   // half diamond + half the gap + the keyline

        private static float SymbolW(int band, float s, float k) => band >= 4 ? 2f * DoubleOff(s, k) + s * 0.85f * 0.96f : s;

        private static string Diamond(float x, float y, float s, string key) =>
            $"<path d='M{F(x)},{F(y - s * 0.6f)} L{F(x + s * 0.48f)},{F(y)} L{F(x)},{F(y + s * 0.6f)} L{F(x - s * 0.48f)},{F(y)} Z' fill='#15151a'{key}/>";

        /// <summary>Text with a soft halo: a stroked copy under the fill (no paint-order).</summary>
        private static string HaloText(float x, float y, string text, float fs, string font, string weight, string style, string fill, float haloW,
            string anchor, float letterSpacing = 0f)
        {
            string common = $"x='{F(x)}' y='{F(y)}' font-family=\"{font}\" font-size='{F(fs)}' font-weight='{weight}' font-style='{style}' text-anchor='{anchor}'" +
                            (letterSpacing > 0f ? $" letter-spacing='{F(letterSpacing)}'" : "");
            return $"<text {common} fill='none' stroke='{Halo}' stroke-width='{F(haloW)}' stroke-linejoin='round' stroke-opacity='0.92'>{Esc(text)}</text>" +
                   $"<text {common} fill='{fill}'>{Esc(text)}</text>";
        }

        // ---- occupancy: placed labels as circles ------------------------------------------------------------------------------------

        private sealed class Occ
        {
            private readonly List<float3> m_C = new List<float3>();

            public void AddBox(float x0, float y0, float x1, float y1)
            {
                float r = math.max(4f, math.min(x1 - x0, y1 - y0) * 0.5f);
                for (float y = y0 + r; ; y += r)
                {
                    for (float x = x0 + r; ; x += r)
                    {
                        m_C.Add(new float3(x, y, r * 1.42f));
                        if (x >= x1 - r)
                            break;
                    }
                    if (y >= y1 - r)
                        break;
                }
            }

            /// <summary>Circles along a segment a..b of radius r.</summary>
            public static List<float3> Band(float2 a, float2 b, float r)
            {
                var list = new List<float3>();
                float len = math.distance(a, b);
                int n = math.max(1, (int)math.ceil(len / r));
                for (int i = 0; i <= n; i++)
                {
                    float2 q = math.lerp(a, b, i / (float)n);
                    list.Add(new float3(q, r));
                }
                return list;
            }

            private readonly List<float4> m_R = new List<float4>();
            /// <summary>Every label circle placed with Add (names, pills, discs, elevations): gate FR-2 checks them against the buildings.</summary>
            public readonly List<float3> Placed = new List<float3>();

            /// <summary>A hard rectangle (a painted building's screen box): no label circle may touch it.</summary>
            public void AddRect(float4 b) => m_R.Add(b);

            public void AddObstacle(List<float3> cand) => m_C.AddRange(cand);

            public static bool Hits(float3 c, float4 b)
            {
                float dx = math.max(math.max(b.x - c.x, 0f), c.x - b.z), dy = math.max(math.max(b.y - c.y, 0f), c.y - b.w);
                return dx * dx + dy * dy < c.z * c.z;
            }

            public bool Free(List<float3> cand, int w, int h)
            {
                foreach (float3 c in cand)
                {
                    if (c.x - c.z < 2f || c.y - c.z < 2f || c.x + c.z > w - 2f || c.y + c.z > h - 2f)
                        return false;
                    foreach (float4 b in m_R)
                        if (Hits(c, b))
                            return false;
                    foreach (float3 o in m_C)
                        if (math.distancesq(c.xy, o.xy) < (c.z + o.z) * (c.z + o.z))
                            return false;
                }
                return true;
            }

            public void Add(List<float3> cand)
            {
                m_C.AddRange(cand);
                Placed.AddRange(cand);
            }
        }

        // ---- spine sampling -----------------------------------------------------------------------------------------------------------

        private struct SP
        {
            public float2 S;
            public bool Vis, Open;
            public float T;   // 0..1 along the trail
        }

        private static List<SP> Spine(Prepared p, ViewResult r, float2[] pts, bool loop, float stepM, float lift, bool openTest)
        {
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            var list = new List<SP>();
            int n = pts.Length, segs = loop ? n : n - 1;
            float total = 0f;
            for (int i = 0; i < segs; i++)
                total += math.distance(pts[i], pts[(i + 1) % n]);
            float at = 0f;
            for (int i = 0; i < segs; i++)
            {
                float2 a = pts[i], b = pts[(i + 1) % n];
                float len = math.distance(a, b);
                int k = math.max(1, (int)math.ceil(len / stepM));
                for (int j = 0; j < k || (i == segs - 1 && j == k); j++)
                {
                    float2 q = math.lerp(a, b, j / (float)k);
                    float3 s = PanoramaRules.Project(ref ft, ref ct, r.V, q.x, q.y, p.F.Height(q.x, q.y) + lift);
                    bool vis = Renderer.PointVisible(r, s);
                    list.Add(new SP { S = s.xy, Vis = vis, Open = openTest && vis && p.CoverAt(q.x, q.y) < 0.3f, T = total > 0f ? (at + len * j / k) / total : 0f });
                }
                at += len;
            }
            return list;
        }

        /// <summary>The best straight window of screen length <paramref name="need"/> over the visible samples: the chord's midpoint, its
        /// angle (degrees, flipped to read left to right) and a score (lower = better), or false.</summary>
        private static bool Window(List<SP> sp, float need, float prefT, Occ occ, float bandR, int w, int h, out float2 mid, out float angle,
            out List<float3> band, float maxAng = MaxNameAngle)
        {
            mid = default;
            angle = 0f;
            band = null;
            float best = float.MaxValue;
            for (int i = 0; i < sp.Count; i++)
            {
                if (!sp[i].Vis)
                    continue;
                float run = 0f;
                int j = i;
                while (j + 1 < sp.Count && sp[j + 1].Vis && run < need)
                {
                    run += math.distance(sp[j].S, sp[j + 1].S);
                    j++;
                }
                if (run < need)
                    continue;
                float2 a = sp[i].S, b = sp[j].S;
                float2 d = math.normalizesafe(b - a);
                float dev = 0f;
                for (int k = i + 1; k < j; k++)
                {
                    float2 q = sp[k].S - a;
                    dev = math.max(dev, math.abs(q.x * d.y - q.y * d.x));
                }
                float ang = math.degrees(math.atan2(d.y, d.x));
                if (ang > 90f)
                    ang -= 180f;
                else if (ang < -90f)
                    ang += 180f;
                if (math.abs(ang) > maxAng)
                    continue;
                float t = (sp[i].T + sp[j].T) * 0.5f;
                float score = dev / bandR + 2.5f * math.abs(t - prefT) + math.abs(ang) / 180f;
                if (score >= best)
                    continue;
                List<float3> cand = Occ.Band(a, b, bandR);
                if (!occ.Free(cand, w, h))
                    continue;
                best = score;
                mid = (a + b) * 0.5f;
                angle = ang;
                band = cand;
            }
            return band != null;
        }

        // ---- the layer -------------------------------------------------------------------------------------------------------------------

        /// <summary>Content under the cartouche and the legend in the last layer: x lift ends, y buildings, z trail samples.</summary>
        public static int3 LastFurnitureHits;
        /// <summary>Label circles that touch a painted building or station box in the last Svg call (gate FR-2: must be 0).</summary>
        public static int LastLabelOverBuilding;
        /// <summary>Summit and base elevation marks placed in the last Svg call (x summit, y base; 1 placed, 0 dropped, -1 not in view).</summary>
        public static int2 LastElevations;

        /// <summary>Trail name size on a 1080p screen (px); the other text sizes are fixed ratios of it.</summary>
        public const float NameScreenPx = 16f;

        /// <summary>The label scale k for an image of w x h: names (13 k px in the image) land at NameScreenPx on a 1920 x 1080 screen
        /// when the image is shown fit into it.</summary>
        public static float TextScale(int w, int h) => NameScreenPx / 13f / math.min(1920f / w, 1080f / h);

        /// <summary>Lift geometry in screen space: per lift the support tops (station ends and towers) with depth and visibility, and
        /// the cuts where the farther of two crossing lifts breaks (lift, segment, t).</summary>
        internal static (List<List<(float2 S, float Z, bool Vis, bool Tower, float2 Shadow, bool ShVis)>> Pts, List<(int L, int Seg, float T)> Cuts) LiftGeometry(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            float3 sun = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float2 shadowDir = -math.normalizesafe(new float2(sun.x, sun.z));
            float perM = 1f / math.tan(math.radians(PanoramaRules.SunAltDeg));
            var liftPts = new List<List<(float2 S, float Z, bool Vis, bool Tower, float2 Shadow, bool ShVis)>>();
            for (int l = 0; l < p.S.Lifts.Count; l++)
            {
                var pts = new List<(float2 S, float Z, bool Vis, bool Tower, float2 Shadow, bool ShVis)>();
                bool link = p.S.Lifts[l].Shows == PanoramaParts.LiftBase || p.S.Lifts[l].Shows == PanoramaParts.LiftTop;
                foreach (var e in Renderer.Supports(p, r, l))
                {
                    float3 s = PanoramaRules.Project(ref ft, ref ct, v, e.P.x, e.P.y, e.Top);
                    float2 q = e.P + shadowDir * (e.Top - e.G) * perM;
                    float3 sh = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, p.F.Height(q.x, q.y));
                    float3 foot = PanoramaRules.Project(ref ft, ref ct, v, e.P.x, e.P.y, e.G);
                    bool off = foot.x < 0f || foot.y < 0f || foot.x >= v.Width || foot.y >= v.Height;
                    pts.Add((s.xy, s.z, Renderer.PointVisible(r, foot) || link && off, e.Tower, sh.xy, Renderer.PointVisible(r, sh)));
                }
                liftPts.Add(pts);
            }
            var cuts = new List<(int L, int Seg, float T)>();
            for (int l1 = 0; l1 < liftPts.Count; l1++)
                for (int l2 = l1 + 1; l2 < liftPts.Count; l2++)
                    for (int i = 0; i + 1 < liftPts[l1].Count && p.S.Lifts[l1].Shows != PanoramaParts.LiftPale && p.S.Lifts[l2].Shows != PanoramaParts.LiftPale; i++)
                        for (int j = 0; j + 1 < liftPts[l2].Count; j++)
                        {
                            var a0 = liftPts[l1][i]; var a1 = liftPts[l1][i + 1]; var b0 = liftPts[l2][j]; var b1 = liftPts[l2][j + 1];
                            if (!SegHit(a0.S, a1.S, b0.S, b1.S, out float ta, out float tb))
                                continue;
                            float za = math.lerp(a0.Z, a1.Z, ta), zb = math.lerp(b0.Z, b1.Z, tb);
                            if (za > zb)
                                cuts.Add((l1, i, ta));
                            else
                                cuts.Add((l2, j, tb));
                        }
            return (liftPts, cuts);
        }

        /// <summary>Baked overlay lines (they belong to the painting; only text goes to Gameface): trail center lines wherever the terrain shows them
        /// (TrailLinePx in the rating color at 85 % on a light casing; black runs dashed), each lift's rope shadow on the snow, the lift
        /// line (LiftLinePx near black on a light casing; the farther of two crossing lifts breaks, the near one's casing shows over /
        /// under), tower ticks and red square terminals. Widths scale with the image: 1x at 1024 px wide, 1.5x at 2048.</summary>
        public static void BakeLines(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            var img = new ColorBuf { A = r.Img };
            float kl = (1f + w / 1024f) * 0.5f;
            float3 halo = PanoramaPasses.TrailHalo;
            // T352b (PanoramaWork.BakeLines): one smooth inked line per open trail, every casing in one stroke, then one stroke per ink
            HFloats line = HFloats.New(), raw = HFloats.New(), mask = HFloats.New();
            for (int t = 0; t < p.S.Trails.Count; t++)
                if (!p.S.Trails[t].Loop && p.S.Trails[t].Pale)
                    AppendInk(p, r, t, kl, ref raw, ref line);
            mask.Resize(w * h);
            if (line.Count > 0)
            {
                int4 pale = PanoramaRules.InkBoxEmpty;
                for (int at = 0; at + 1 < line.Count; at += 2 + PanoramaRules.InkStride * (int)line.Get(at + 1))
                    PanoramaRules.InkCoverScaled(ref mask, w, h, ref line, at + 2, (int)line.Get(at + 1), PanoramaParts.PaleAlpha, PanoramaParts.PaleAlpha, PanoramaParts.PaleWidth, 0f, 0f, 0f, ref pale);
                PanoramaRules.InkBlend(ref img, ref mask, w, h, pale, PanoramaParts.PaleInk);
                line.Clear();
                mask.Clear();
                mask.Resize(w * h);
            }
            for (int t = 0; t < p.S.Trails.Count; t++)
                if (!p.S.Trails[t].Loop && !p.S.Trails[t].Pale)
                    AppendInk(p, r, t, kl, ref raw, ref line);
            for (int pass = 0; pass <= PanoramaPasses.InkCount; pass++)
            {
                int4 box = PanoramaRules.InkBoxEmpty;
                for (int at = 0; at + 1 < line.Count; at += 2 + PanoramaRules.InkStride * (int)line.Get(at + 1))
                {
                    TrailIn ti = p.S.Trails[(int)line.Get(at)];
                    int lineInk = ti.Ink > 0 ? ti.Ink : PanoramaPasses.InkClass(ti.Band), n = (int)line.Get(at + 1);   // T352c: PanoramaPasses.InkOf
                    if (pass == 0)
                        PanoramaRules.InkCover(ref mask, w, h, ref line, at + 2, n, PanoramaPasses.TrailHaloAlpha, PanoramaPasses.TrailHaloForestAlpha, 2f * kl, 0f, 0f, ref box);
                    else if (pass == lineInk)
                    {
                        bool dashed = PanoramaPasses.InkDashed(lineInk);
                        PanoramaRules.InkCover(ref mask, w, h, ref line, at + 2, n, PanoramaPasses.TrailInkAlpha, PanoramaPasses.TrailInkAlpha, 0f,
                            dashed ? PanoramaPasses.TrailDashOnKl * kl : 0f, dashed ? PanoramaPasses.TrailDashPeriodKl * kl : 0f, ref box);
                    }
                }
                PanoramaRules.InkBlend(ref img, ref mask, w, h, box, pass == 0 ? halo : PanoramaPasses.TrailInk(pass));
            }
            var (liftPts, cuts) = LiftGeometry(p, r);
            float gap = 4f * kl;
            float3 ink = new float3(34f, 32f, 40f), red = new float3(142f, 27f, 36f), shadow = new float3(70f, 82f, 124f);
            bool Pale(int l) => p.S.Lifts[l].Shows == PanoramaParts.LiftPale;
            for (int l = 0; l < liftPts.Count; l++)
            {
                if (!Pale(l))
                    continue;
                var pts = liftPts[l];
                for (int i = 0; i + 1 < pts.Count; i++)
                    if (pts[i].Vis && pts[i + 1].Vis)
                        PanoramaRules.PaintLine(ref img, w, h, pts[i].S, pts[i + 1].S, PanoramaParts.PaleInk, LiftLinePx * PanoramaParts.PaleWidth * kl, PanoramaParts.PaleAlpha);
                foreach (var e in pts)
                    if (e.Vis && !e.Tower)
                    {
                        float2 half = new float2(PanoramaParts.PaleStationPx * kl, 0f);
                        PanoramaRules.PaintLine(ref img, w, h, e.S - half, e.S + half, PanoramaParts.PaleInk, 2f * half.x, 1f);
                    }
            }
            for (int l = 0; l < liftPts.Count; l++)
            {
                if (Pale(l))
                    continue;
                var pts = liftPts[l];
                for (int i = 0; i + 1 < pts.Count; i++)
                    if (pts[i].ShVis && pts[i + 1].ShVis)
                        PanoramaRules.PaintLine(ref img, w, h, pts[i].Shadow, pts[i + 1].Shadow, shadow, LiftLinePx * kl, 0.3f);
            }
            // far lifts first, so a near lift's casing crosses over a far one
            var order = new List<int>();
            for (int l = 0; l < liftPts.Count; l++)
                order.Add(l);
            float MeanZ(int l)
            {
                float z = 0f;
                foreach (var e in liftPts[l])
                    z += e.Z;
                return z / math.max(1, liftPts[l].Count);
            }
            order.Sort((a, b) => MeanZ(b).CompareTo(MeanZ(a)));
            foreach (int l in order)
            {
                if (Pale(l))
                    continue;
                var pts = liftPts[l];
                for (int pass = 0; pass < 2; pass++)
                    for (int i = 0; i + 1 < pts.Count; i++)
                    {
                        if (!(pts[i].Vis && pts[i + 1].Vis))
                            continue;
                        float2 a = pts[i].S, b = pts[i + 1].S;
                        float len = math.max(math.distance(a, b), 1e-3f);
                        var stops = new List<float> { 0f };
                        foreach (var c in cuts)
                            if (c.L == l && c.Seg == i)
                            {
                                stops.Add(math.max(0f, c.T - gap / len));
                                stops.Add(math.min(1f, c.T + gap / len));
                            }
                        stops.Add(1f);
                        stops.Sort();
                        for (int q = 0; q + 1 < stops.Count; q += 2)
                        {
                            float2 q0 = math.lerp(a, b, stops[q]), q1 = math.lerp(a, b, stops[q + 1]);
                            if (math.distance(q0, q1) <= 0.3f)
                                continue;
                            if (pass == 0)
                                PanoramaRules.PaintLine(ref img, w, h, q0, q1, halo, (LiftLinePx + 2f) * kl, 0.8f);
                            else
                                PanoramaRules.PaintLine(ref img, w, h, q0, q1, ink, LiftLinePx * kl, 1f);
                        }
                    }
                for (int i = 0; i < pts.Count; i++)
                {
                    if (!pts[i].Vis)
                        continue;
                    float2 dir = math.normalizesafe(pts[math.min(i + 1, pts.Count - 1)].S - pts[math.max(i - 1, 0)].S), nrm = new float2(-dir.y, dir.x);
                    if (pts[i].Tower)
                        PanoramaRules.PaintLine(ref img, w, h, pts[i].S - nrm * 2.6f * kl, pts[i].S + nrm * 2.6f * kl, ink, 1f * kl, 1f);
                    else
                    {
                        float hs = 2.6f * kl;
                        PanoramaRules.PaintLine(ref img, w, h, pts[i].S - new float2(hs + kl, 0f), pts[i].S + new float2(hs + kl, 0f), halo, 2f * (hs + kl), 1f);
                        PanoramaRules.PaintLine(ref img, w, h, pts[i].S - new float2(hs, 0f), pts[i].S + new float2(hs, 0f), red, 2f * hs, 1f);
                    }
                }
            }
        }

        /// <summary>T352b (PanoramaWork.TrailSpine + AppendInk): trail <paramref name="t"/>'s raw screen samples every 3 m (x, y, k: -1 hidden,
        /// else the forest share; width) into <paramref name="raw"/>, then its inked line appended to <paramref name="line"/> (record:
        /// trail, count, points).</summary>
        internal static void AppendInk(Prepared p, ViewResult r, int t, float kl, ref HFloats raw, ref HFloats line)
        {
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            raw.Clear();
            float2[] pts = p.S.Trails[t].Pts;
            int segs = pts.Length - 1, count = 0;
            for (int i = 0; i < segs; i++)
            {
                float2 a = pts[i], b = pts[i + 1];
                float len = math.distance(a, b);
                int k = math.max(1, (int)math.ceil(len / 3f));
                for (int j = 0; j < k || (i == segs - 1 && j == k); j++)
                {
                    float2 q = math.lerp(a, b, j / (float)k);
                    float3 s = PanoramaRules.Project(ref ft, ref ct, r.V, q.x, q.y, p.F.Height(q.x, q.y) + 0.5f);
                    bool vis = Renderer.PointVisible(r, s);
                    raw.Add(s.x);
                    raw.Add(s.y);
                    raw.Add(vis ? math.smoothstep(PanoramaPasses.TrailForestFrom, PanoramaPasses.TrailForestTo, p.CoverAt(q.x, q.y)) : -1f);
                    raw.Add(PanoramaPasses.TrailWidthPx(kl));
                    count++;
                }
            }
            int head = line.Count;
            line.Add(t);
            line.Add(0f);
            line.Set(head + 1, PanoramaPasses.InkLine(ref raw, 0, count, ref line, PanoramaPasses.InkStepKl * kl, PanoramaPasses.InkSigmaPx(kl)));
        }

        /// <summary>Baked line widths at 1024 px wide (px): the trail center line and the lift line (each on a 1 px casing per side).</summary>
        public const float TrailLinePx = PanoramaPasses.TrailInkPx, LiftLinePx = 2f;

        public static string Svg(Prepared p, ViewResult r, string pngName)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            // text at its 1080p screen size: the runtime draws labels in screen space at a fixed size, and a view shows fit into a
            // 1920 x 1080 screen; names are NameScreenPx there, everything else scales with them
            float k = TextScale(w, h);
            float fs = 13f * k;
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            var occ = new Occ();
            var under = new StringBuilder();   // dashes, lift lines
            var over = new StringBuilder();    // names, furniture
            var keyed = new List<(int num, TrailIn tr)>();

            // furniture first (the names keep clear of it), each in the corner that covers the least content: lift ends (10), buildings
            // (3), trail samples (1); the cartouche takes a top corner, the compass the other, the legend a bottom corner
            var content = new List<(float2 S, int Kind)>();
            foreach (Station st in p.Stations)
            {
                float3 s0 = PanoramaRules.Project(ref ft, ref ct, v, st.P.x, st.P.y, p.F.Height(st.P.x, st.P.y) + 6f);
                if (Renderer.PointVisible(r, s0))
                    content.Add((s0.xy, 0));
            }
            foreach (BuildingIn b in p.S.Buildings)
            {
                float3 s0 = PanoramaRules.Project(ref ft, ref ct, v, b.X, b.Z, p.F.Height(b.X, b.Z) + b.H);
                if (Renderer.PointVisible(r, s0))
                    content.Add((s0.xy, 1));
            }
            foreach (TrailIn tr in p.S.Trails)
                foreach (SP e in Spine(p, r, tr.Pts, tr.Loop, 15f, 0.5f, false))
                    if (e.Vis)
                        content.Add((e.S, 2));
            int3 Under(float x0, float y0, float x1, float y1)
            {
                int3 n = default;
                float m = 6f * k;
                foreach (var c in content)
                    if (c.S.x > x0 - m && c.S.x < x1 + m && c.S.y > y0 - m && c.S.y < y1 + m)
                        n[c.Kind]++;
                return n;
            }
            int Cost(int3 n) => n.x * 10 + n.y * 3 + n.z;
            string title = p.S.Title ?? "Ski Resort";
            float titleFs = 30f * k, subFs = 10.5f * k;
            float titleW = title.Length * 0.66f * titleFs + 0.08f * titleFs * title.Length + 28f * k, titleH = titleFs + subFs + 30f * k;
            float ty0 = 14f * k;
            float cr = 17f * k, ccy = 16f * k + cr;
            int3 tl = Under(16f * k, ty0, 16f * k + titleW, ty0 + titleH), tr2 = Under(w - 16f * k - titleW, ty0, w - 16f * k, ty0 + titleH);
            bool titleLeft = Cost(tl) <= Cost(tr2);
            float tx0 = titleLeft ? 16f * k : w - 16f * k - titleW;
            int trailRows = 6;   // 4 ratings, lift, stats
            float rowH = 15f * k, legW = 172f * k;
            // the legend's height grows with numbered keys (placed later): reserve room for three
            float legH = (trailRows + 3) * rowH + 18f * k;
            // legend corners: bottom left, bottom right, or the top corner the cartouche leaves free (the compass then sits beside the
            // cartouche)
            float yb = h - 16f * k - legH, yt = 16f * k;
            float xOpp = titleLeft ? w - 16f * k - legW : 16f * k;
            var legC = new[] { (X: 16f * k, Y: yb, Top: false), (X: w - 16f * k - legW, Y: yb, Top: false), (X: xOpp, Y: yt, Top: true) };
            int legI = 0, legCost = int.MaxValue;
            int3 lU = default;
            for (int i = 0; i < legC.Length; i++)
            {
                int3 n = Under(legC[i].X, legC[i].Y, legC[i].X + legW, legC[i].Y + legH);
                if (Cost(n) < legCost)
                {
                    legCost = Cost(n);
                    legI = i;
                    lU = n;
                }
            }
            float lx0 = legC[legI].X, ly0 = legC[legI].Y;
            bool legTop = legC[legI].Top;
            float ccx = !legTop ? (titleLeft ? w - 16f * k - cr : 16f * k + cr) : (titleLeft ? tx0 + titleW + 14f * k + cr : tx0 - 14f * k - cr);
            occ.AddBox(tx0, ty0, tx0 + titleW, ty0 + titleH);
            occ.AddBox(ccx - cr - 4f, ccy - cr - 4f, ccx + cr + 4f, ccy + cr + 12f * k);
            occ.AddBox(lx0, ly0, lx0 + legW, ly0 + legH);
            int3 tU = titleLeft ? tl : tr2;
            LastFurnitureHits = tU + lU;
            foreach (Station st in p.Stations)
            {
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, st.P.x, st.P.y, p.F.Height(st.P.x, st.P.y) + 6f);
                if (Renderer.PointVisible(r, s))
                    occ.AddObstacle(new List<float3> { new float3(s.xy, 5f * k) });
            }
            // painted buildings and lift stations: hard rectangles, no name lands on a roof
            List<float4> boxes = Renderer.BuildingBoxes(p, r);
            foreach (float4 b in boxes)
                occ.AddRect(b);

            // trail center lines and lift lines are baked into the picture (BakeLines); the labels only keep clear of the lifts
            var (liftPts, _) = LiftGeometry(p, r);
            foreach (var pts in liftPts)
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    if (!(pts[i].Vis && pts[i + 1].Vis))
                        continue;
                    float2 a = pts[i].S, b = pts[i + 1].S;
                    float len = math.max(math.distance(a, b), 1e-3f);
                    for (float u = 0f; u <= len; u += 4f)
                        occ.AddObstacle(new List<float3> { new float3(math.lerp(a, b, u / len), 2.8f * k) });
                }

            // reserved before the names: summit (the highest ground the frame shows inside the resort's depth) and base elevations
            {
                float beyond = v.DB + PanoramaRules.KeepM, best = float.MinValue;
                float2 at = default;
                for (int i = 0; i < w * h; i += 3)
                {
                    float d = r.Depth[i];
                    if (PanoramaRules.IsSky(d) || d > beyond || r.Wh[i] <= best)
                        continue;
                    // the marker stays clear of a painted building (a summit lodge would hide it)
                    float3 q = new float3(i % w, i / w, 7f * k);
                    bool onB = false;
                    foreach (float4 b in boxes)
                        onB |= Occ.Hits(q, b);
                    if (onB)
                        continue;
                    best = r.Wh[i];
                    at = new float2(r.Wx[i], r.Wz[i]);
                }
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, at.x, at.y, best);
                LastElevations = new int2(-1, -1);
                if (best > float.MinValue)
                    LastElevations.x = Elevation(over, occ, s.xy, $"Summit {((int)math.round(best)).ToString("N0", CultureInfo.InvariantCulture)} m", fs * 0.85f, k, w, h) ? 1 : 0;
                // the base: the bottom station with the most other bottom stations within 200 m (where the lifts converge; ties: the lowest)
                float baseH = float.MaxValue;
                float2 baseAt = default;
                int bestN = -1;
                foreach (Station st in p.Stations)
                {
                    if (st.Top)
                        continue;
                    int nn = 0;
                    foreach (Station o in p.Stations)
                        if (!o.Top && math.distance(o.P, st.P) < 200f)
                            nn++;
                    float hh = p.F.Height(st.P.x, st.P.y);
                    if (nn > bestN || (nn == bestN && hh < baseH))
                    {
                        bestN = nn;
                        baseH = hh;
                        baseAt = st.P;
                    }
                }
                if (baseH < float.MaxValue)
                {
                    float3 b = PanoramaRules.Project(ref ft, ref ct, v, baseAt.x, baseAt.y, baseH);
                    if (Renderer.PointVisible(r, b))
                        LastElevations.y = Elevation(over, occ, b.xy, $"Base {((int)math.round(baseH)).ToString("N0", CultureInfo.InvariantCulture)} m", fs * 0.85f, k, w, h) ? 1 : 0;
                }
            }

            // trail names along the trail, longest first; bowls horizontal over their middle
            var order = new List<int>();
            for (int t = 0; t < p.S.Trails.Count; t++)
                order.Add(t);
            order.Sort((a, b) => (p.TrailLenM[b] + (p.S.Trails[b].Loop ? 600f : 0f)).CompareTo(p.TrailLenM[a] + (p.S.Trails[a].Loop ? 600f : 0f)));
            float bandR = fs * 0.62f;
            foreach (int t in order)
            {
                TrailIn tr = p.S.Trails[t];
                float s = fs * RatingCapShare, sw = SymbolW(tr.Band, s, k), gap = fs * 0.3f;
                float textW = tr.Name.Length * 0.47f * fs;
                bool placed = false;
                if (tr.Loop)
                {
                    float2 c = float2.zero;
                    foreach (float2 q in tr.Pts)
                        c += q;
                    c /= tr.Pts.Length;
                    float ls = 0.06f * fs, need = sw + gap + textW + ls * tr.Name.Length;
                    // the middle first, then points of the outline pulled halfway in
                    var tries = new List<float2> { c };
                    foreach (float2 q in tr.Pts)
                        tries.Add(math.lerp(c, q, 0.5f));
                    float3 sc = default;
                    List<float3> cand = null;
                    foreach (float2 q in tries)
                    {
                        sc = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, p.F.Height(q.x, q.y));
                        List<float3> cc = Occ.Band(sc.xy - new float2(need * 0.5f, 0f), sc.xy + new float2(need * 0.5f, 0f), bandR);
                        if (Renderer.PointVisible(r, sc) && occ.Free(cc, w, h))
                        {
                            cand = cc;
                            break;
                        }
                    }
                    if (cand != null)
                    {
                        occ.Add(cand);
                        over.Append($"<g transform='translate({F(sc.x)} {F(sc.y)})'>");
                        over.Append(Symbol(tr.Band, -need * 0.5f + sw * 0.5f, 0f, s, k));
                        over.Append(HaloText(-need * 0.5f + sw + gap, fs * 0.34f, tr.Name, fs, FontTrail, "600", "normal", Ink, 3.2f * k, "start", ls));
                        over.Append("</g>");
                        placed = true;
                    }
                }
                else
                {
                    List<SP> sp = Spine(p, r, tr.Pts, false, 3f, 0.5f, false);
                    float visLen = 0f;
                    for (int i = 0; i + 1 < sp.Count; i++)
                        if (sp[i].Vis && sp[i + 1].Vis)
                            visLen += math.distance(sp[i].S, sp[i + 1].S);
                    float baseNeed = sw + gap + textW;
                    // normal tracking (wide letter-spacing reads as single letters at 1024)
                    foreach (float ls in new[] { 0f })
                    {
                        float need = baseNeed + ls * tr.Name.Length;
                        if (!Window(sp, need, 0.45f, occ, bandR, w, h, out float2 mid, out float ang, out List<float3> band))
                            continue;
                        occ.Add(band);
                        over.Append($"<g transform='translate({F(mid.x)} {F(mid.y)}) rotate({F(ang)})'>");
                        over.Append(Symbol(tr.Band, -need * 0.5f + sw * 0.5f, 0f, s, k));
                        over.Append(HaloText(-need * 0.5f + sw + gap, fs * 0.34f, tr.Name, fs, FontTrail, "600", "normal", Ink, 3.2f * k, "start", ls));
                        over.Append("</g>");
                        placed = true;
                        break;
                    }
                    if (!placed)
                        placed = FlatBeside(tr, sp, occ, over, s, sw, gap, textW, fs, bandR, k, w, h);
                    if (!placed)
                        placed = Disc(tr, sp, occ, over, keyed, k, w, h);
                }
                if (!placed && tr.Loop)
                    Disc(tr, Spine(p, r, tr.Pts, true, 6f, 0.5f, false), occ, over, keyed, k, w, h);
            }

            // lift names: a small cream pill with a dark red border, flat, beside the line, the upper third first (the base is crowded)
            for (int l = 0; l < p.S.Lifts.Count; l++)
            {
                LiftIn lift = p.S.Lifts[l];
                var pts = liftPts[l];
                float lfs = fs * 0.78f, pw = lift.Name.Length * 0.5f * lfs + 10f * k, ph = lfs + 6f * k;
                bool done = false;
                foreach (float tt in new[] { 0.7f, 0.62f, 0.78f, 0.55f, 0.85f, 0.45f, 0.35f, 0.25f })
                {
                    float2 at = PointAt(pts, tt, out bool vis, out float2 dir);
                    if (!vis)
                        continue;
                    float2 nrm = math.normalizesafe(new float2(-dir.y, dir.x));
                    foreach (float side in new[] { 1f, -1f })
                    {
                        // the pill's center pushed off the line far enough that its box clears it
                        float2 c = at + nrm * side * (math.abs(nrm.x) * pw * 0.5f + math.abs(nrm.y) * ph * 0.5f + 4f * k);
                        var cand = Occ.Band(c - new float2(pw * 0.5f - ph * 0.5f, 0f), c + new float2(pw * 0.5f - ph * 0.5f, 0f), ph * 0.6f);
                        if (!occ.Free(cand, w, h))
                            continue;
                        occ.Add(cand);
                        over.Append($"<rect x='{F(c.x - pw * 0.5f)}' y='{F(c.y - ph * 0.5f)}' width='{F(pw)}' height='{F(ph)}' rx='{F(ph * 0.5f)}' fill='{Paper}' fill-opacity='0.95' stroke='{LiftInk}' stroke-width='{F(1f * k)}'/>");
                        over.Append($"<text x='{F(c.x)}' y='{F(c.y + lfs * 0.35f)}' font-family=\"{FontTrail}\" font-size='{F(lfs)}' font-weight='600' text-anchor='middle' fill='{LiftInk}'>{Esc(lift.Name)}</text>");
                        done = true;
                        break;
                    }
                    if (done)
                        break;
                }
            }

            // the title cartouche
            var fur = new StringBuilder();
            fur.Append($"<rect x='{F(tx0)}' y='{F(ty0)}' width='{F(titleW)}' height='{F(titleH)}' rx='{F(3f * k)}' fill='{Paper}' fill-opacity='0.9' stroke='{Ink}' stroke-opacity='0.55' stroke-width='{F(1f * k)}'/>");
            fur.Append($"<rect x='{F(tx0 + 4f * k)}' y='{F(ty0 + 4f * k)}' width='{F(titleW - 8f * k)}' height='{F(titleH - 8f * k)}' rx='{F(2f * k)}' fill='none' stroke='{Ink}' stroke-opacity='0.35' stroke-width='{F(0.7f * k)}'/>");
            fur.Append($"<text x='{F(tx0 + titleW * 0.5f)}' y='{F(ty0 + 12f * k + titleFs * 0.82f)}' font-family=\"{FontTitle}\" font-size='{F(titleFs)}' font-weight='700' letter-spacing='{F(0.08f * titleFs)}' text-anchor='middle' fill='{Ink}'>{Esc(title.ToUpperInvariant())}</text>");
            fur.Append($"<text x='{F(tx0 + titleW * 0.5f)}' y='{F(ty0 + titleH - 11f * k)}' font-family=\"{FontTrail}\" font-size='{F(subFs)}' font-weight='600' letter-spacing='{F(0.32f * subFs)}' text-anchor='middle' fill='{LiftInk}'>TRAIL MAP</text>");
            // the compass: screen direction of world north (+z): lateral Right.y, depth Fwd.y foreshortened by the front pitch
            float2 north = math.normalizesafe(new float2(v.Right.y, -v.Fwd.y * math.sin(v.Phi0)));
            // a round card with a needle (P0f): the north half red, the south half ink, split across the needle (a needle split along
            // its length read as a hat when north lies across the screen), four ticks on the rim
            float2 tip = new float2(ccx, ccy) + north * cr * 0.84f, tail = new float2(ccx, ccy) - north * cr * 0.84f;
            float2 side2 = new float2(-north.y, north.x) * cr * 0.24f;
            fur.Append($"<circle cx='{F(ccx)}' cy='{F(ccy)}' r='{F(cr)}' fill='{Paper}' fill-opacity='0.82' stroke='{Ink}' stroke-opacity='0.5' stroke-width='{F(1f * k)}'/>");
            for (int q = 0; q < 4; q++)
            {
                float2 dq = q == 0 ? north : q == 1 ? -north : q == 2 ? new float2(-north.y, north.x) : new float2(north.y, -north.x);
                float2 a0 = new float2(ccx, ccy) + dq * cr * 0.78f, a1 = new float2(ccx, ccy) + dq * cr * 0.96f;
                fur.Append($"<path d='M{F(a0.x)} {F(a0.y)}L{F(a1.x)} {F(a1.y)}' stroke='{Ink}' stroke-opacity='0.55' stroke-width='{F(0.9f * k)}'/>");
            }
            fur.Append($"<path d='M{F(tip.x)} {F(tip.y)}L{F(ccx + side2.x)} {F(ccy + side2.y)}L{F(ccx - side2.x)} {F(ccy - side2.y)}Z' fill='{LiftInk}'/>");
            fur.Append($"<path d='M{F(tail.x)} {F(tail.y)}L{F(ccx + side2.x)} {F(ccy + side2.y)}L{F(ccx - side2.x)} {F(ccy - side2.y)}Z' fill='{Ink}'/>");
            float2 nPos = new float2(ccx, ccy) + north * (cr + 8f * k);
            fur.Append($"<text x='{F(nPos.x)}' y='{F(nPos.y + 4f * k)}' font-family=\"{FontTitle}\" font-size='{F(11f * k)}' font-weight='700' text-anchor='middle' fill='{Ink}' stroke='{Halo}' stroke-width='{F(2.4f * k)}' stroke-opacity='0.8'>N</text>");
            fur.Append($"<text x='{F(nPos.x)}' y='{F(nPos.y + 4f * k)}' font-family=\"{FontTitle}\" font-size='{F(11f * k)}' font-weight='700' text-anchor='middle' fill='{Ink}'>N</text>");
            // the legend
            int rows = trailRows + keyed.Count;
            float lh = rows * rowH + 14f * k, ly = legTop ? ly0 : h - 16f * k - lh;
            fur.Append($"<rect x='{F(lx0)}' y='{F(ly)}' width='{F(legW)}' height='{F(lh)}' rx='{F(3f * k)}' fill='{Paper}' fill-opacity='0.9' stroke='{Ink}' stroke-opacity='0.55' stroke-width='{F(1f * k)}'/>");
            fur.Append($"<rect x='{F(lx0 + 4f * k)}' y='{F(ly + 4f * k)}' width='{F(legW - 8f * k)}' height='{F(lh - 8f * k)}' rx='{F(2f * k)}' fill='none' stroke='{Ink}' stroke-opacity='0.35' stroke-width='{F(0.7f * k)}'/>");
            string[] names = { "Easy", "More difficult", "Most difficult", "Experts only" };   // P3a: the in-game legend words (DECISIONS 784)
            float lfs2 = 11f * k;
            for (int i = 0; i < 4; i++)
            {
                float y = ly + 7f * k + rowH * (i + 0.5f);
                fur.Append(Symbol(i + 1, lx0 + 16f * k, y, 9f * k, k));
                fur.Append($"<text x='{F(lx0 + 32f * k)}' y='{F(y + 3.8f * k)}' font-family=\"{FontTrail}\" font-size='{F(lfs2)}' fill='{Ink}'>{names[i]}</text>");
            }
            {
                float y = ly + 7f * k + rowH * 4.5f;
                // in step with BakeLines: a near-black line on a light casing, a tower tick, red square terminals
                fur.Append($"<path d='M{F(lx0 + 8f * k)} {F(y)}L{F(lx0 + 25f * k)} {F(y)}' stroke='{Halo}' stroke-width='{F(4f * k)}'/>");
                fur.Append($"<path d='M{F(lx0 + 8f * k)} {F(y)}L{F(lx0 + 25f * k)} {F(y)}' stroke='{LiftLine}' stroke-width='{F(2f * k)}'/>");
                fur.Append($"<path d='M{F(lx0 + 16.5f * k)} {F(y - 2.6f * k)}L{F(lx0 + 16.5f * k)} {F(y + 2.6f * k)}' stroke='{LiftLine}' stroke-width='{F(1f * k)}'/>");
                fur.Append($"<rect x='{F(lx0 + 5.4f * k)}' y='{F(y - 2.6f * k)}' width='{F(5.2f * k)}' height='{F(5.2f * k)}' fill='{LiftInk}'/><rect x='{F(lx0 + 22.4f * k)}' y='{F(y - 2.6f * k)}' width='{F(5.2f * k)}' height='{F(5.2f * k)}' fill='{LiftInk}'/>");
                fur.Append($"<text x='{F(lx0 + 32f * k)}' y='{F(y + 3.8f * k)}' font-family=\"{FontTrail}\" font-size='{F(lfs2)}' fill='{Ink}'>Lift</text>");
                y += rowH;
                int nTrails = 0;
                foreach (TrailIn t in p.S.Trails)
                    nTrails++;
                string stats = $"{nTrails} trails, {p.S.Lifts.Count} lifts, {((int)math.round(p.HHi - p.HLo)).ToString("N0", CultureInfo.InvariantCulture)} m vertical";
                fur.Append($"<text x='{F(lx0 + 10f * k)}' y='{F(y + 3.8f * k)}' font-family=\"{FontTrail}\" font-size='{F(lfs2 * 0.92f)}' font-style='italic' fill='{Quiet}'>{Esc(stats)}</text>");
            }
            for (int i = 0; i < keyed.Count; i++)
            {
                float y = ly + 7f * k + rowH * (trailRows + i + 0.5f);
                fur.Append($"<circle cx='{F(lx0 + 16f * k)}' cy='{F(y)}' r='{F(6f * k)}' fill='{RatingColor(keyed[i].tr.Band)}'/>");
                fur.Append($"<text x='{F(lx0 + 16f * k)}' y='{F(y + 3.4f * k)}' font-family=\"{FontTrail}\" font-size='{F(9f * k)}' font-weight='700' text-anchor='middle' fill='#ffffff'>{keyed[i].num}</text>");
                fur.Append($"<text x='{F(lx0 + 32f * k)}' y='{F(y + 3.8f * k)}' font-family=\"{FontTrail}\" font-size='{F(lfs2)}' fill='{Ink}'>{Esc(keyed[i].tr.Name)}</text>");
            }

            int overB = 0;
            foreach (float3 c in occ.Placed)
                foreach (float4 b in boxes)
                    if (Occ.Hits(new float3(c.xy, c.z * 0.8f), b))
                    {
                        overB++;
                        break;
                    }
            LastLabelOverBuilding = overB;
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{w}' height='{h}' viewBox='0 0 {w} {h}'>");
            sb.Append($"<image href='{pngName}' x='0' y='0' width='{w}' height='{h}'/>");
            sb.Append(under).Append(over).Append(fur);
            sb.Append("</svg>");
            return sb.ToString();
        }

        /// <summary>Segment intersection (screen): parameters along each, false if they miss.</summary>
        private static bool SegHit(float2 a0, float2 a1, float2 b0, float2 b1, out float ta, out float tb)
        {
            ta = tb = 0f;
            float2 da = a1 - a0, db = b1 - b0;
            float den = da.x * db.y - da.y * db.x;
            if (math.abs(den) < 1e-6f)
                return false;
            float2 o = b0 - a0;
            ta = (o.x * db.y - o.y * db.x) / den;
            tb = (o.x * da.y - o.y * da.x) / den;
            return ta > 0.02f && ta < 0.98f && tb > 0.02f && tb < 0.98f;
        }

        /// <summary>The point at share <paramref name="t"/> of a polyline's screen length, its visibility and direction.</summary>
        private static float2 PointAt(List<(float2 S, float Z, bool Vis, bool Tower, float2 Shadow, bool ShVis)> pts, float t, out bool vis, out float2 dir)
        {
            float total = 0f;
            for (int i = 0; i + 1 < pts.Count; i++)
                total += math.distance(pts[i].S, pts[i + 1].S);
            float want = t * total, run = 0f;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                float len = math.distance(pts[i].S, pts[i + 1].S);
                if (run + len >= want || i + 2 == pts.Count)
                {
                    vis = pts[i].Vis && pts[i + 1].Vis;
                    dir = math.normalizesafe(pts[i + 1].S - pts[i].S);
                    return math.lerp(pts[i].S, pts[i + 1].S, math.saturate((want - run) / math.max(len, 1e-3f)));
                }
                run += len;
            }
            vis = false;
            dir = new float2(1f, 0f);
            return pts.Count > 0 ? pts[0].S : default;
        }

        /// <summary>A steep trail's name: flat, beside a visible point of the trail (the middle first), the rating mark on the trail and a
        /// short leader to the text when it had to move off.</summary>
        private static bool FlatBeside(TrailIn tr, List<SP> sp, Occ occ, StringBuilder over, float s, float sw, float gap, float textW, float fs,
            float bandR, float k, int w, int h)
        {
            var idx = new List<int>();
            for (int i = 0; i < sp.Count; i++)
                if (sp[i].Vis)
                    idx.Add(i);
            idx.Sort((a, b) => math.abs(sp[a].T - 0.5f).CompareTo(math.abs(sp[b].T - 0.5f)));
            foreach (int i in idx)
            {
                float2 at = sp[i].S;
                foreach (float side in new[] { 1f, -1f })
                {
                    float off = 9f * k;
                    float2 t0 = at + new float2(side > 0f ? off : -off - textW, 0f);
                    var cand = Occ.Band(t0, t0 + new float2(textW, 0f), bandR);
                    cand.Add(new float3(at, sw * 0.7f));
                    if (!occ.Free(cand, w, h))
                        continue;
                    occ.Add(cand);
                    float2 lead0 = at + new float2(side * sw * 0.6f, 0f), lead1 = at + new float2(side * (off - 2f * k), 0f);
                    over.Append($"<path d='M{F(lead0.x)} {F(lead0.y)}L{F(lead1.x)} {F(lead1.y)}' stroke='{Ink}' stroke-width='{F(0.9f * k)}' opacity='0.7'/>");
                    over.Append(Symbol(tr.Band, at.x, at.y, s, k));
                    over.Append(HaloText(t0.x, at.y + fs * 0.34f, tr.Name, fs, FontTrail, "600", "normal", Ink, 3.2f * k, "start"));
                    return true;
                }
            }
            return false;
        }

        /// <summary>A numbered disc in the rating color at the first free visible point, keyed to the legend.</summary>
        private static bool Disc(TrailIn tr, List<SP> sp, Occ occ, StringBuilder over, List<(int num, TrailIn tr)> keyed, float k, int w, int h)
        {
            int num = keyed.Count + 1;
            foreach (SP e in sp)
            {
                if (!e.Vis)
                    continue;
                var cand = new List<float3> { new float3(e.S, 8f * k) };
                if (!occ.Free(cand, w, h))
                    continue;
                occ.Add(cand);
                over.Append($"<circle cx='{F(e.S.x)}' cy='{F(e.S.y)}' r='{F(7f * k)}' fill='{RatingColor(tr.Band)}' stroke='{Halo}' stroke-width='{F(1.4f * k)}'/>");
                over.Append($"<text x='{F(e.S.x)}' y='{F(e.S.y + 3.6f * k)}' font-family=\"{FontTrail}\" font-size='{F(10f * k)}' font-weight='700' text-anchor='middle' fill='#ffffff'>{num}</text>");
                keyed.Add((num, tr));
                return true;
            }
            return false;
        }

        /// <summary>An elevation mark (triangle) with its text in the first free slot: 8 directions around the mark, rings 1..7 out
        /// (beyond the first ring a thin leader joins mark and text). Returns false when no slot is free.</summary>
        private static bool Elevation(StringBuilder sb, Occ occ, float2 at, string text, float fs, float k, int w, int h)
        {
            float tw = text.Length * 0.47f * fs;
            foreach (float ring in new[] { 1f, 2f, 3f, 4.5f, 6f, 7.5f })
                for (int di = 0; di < 8; di++)
                {
                    // right, left, below-right, below-left, below, above, above-right, above-left
                    float2 dir = math.normalize(di switch { 0 => new float2(1f, -0.3f), 1 => new float2(-1f, -0.3f), 2 => new float2(1f, 0.8f),
                        3 => new float2(-1f, 0.8f), 4 => new float2(0f, 1f), 5 => new float2(0f, -1f), 6 => new float2(1f, -1f), _ => new float2(-1f, -1f) });
                    float2 near = at + dir * 10f * k * ring;
                    float x0 = dir.x > 0.3f ? near.x : dir.x < -0.3f ? near.x - tw : near.x - tw * 0.5f;
                    float yb = dir.y > 0.3f ? near.y + fs * 0.8f : dir.y < -0.3f ? near.y : near.y + fs * 0.35f;   // text baseline
                    float2 a = new float2(x0, yb - fs * 0.35f), b = a + new float2(tw, 0f);
                    List<float3> cand = Occ.Band(a, b, fs * 0.6f);
                    if (!occ.Free(cand, w, h))
                        continue;
                    occ.Add(cand);
                    float s = 5f * k;
                    if (ring > 1f)
                    {
                        float2 l0 = at + dir * 6f * k, l1 = near - dir * 2f * k;
                        sb.Append($"<path d='M{F(l0.x)} {F(l0.y)}L{F(l1.x)} {F(l1.y)}' stroke='{Halo}' stroke-width='{F(2.6f * k)}' stroke-opacity='0.7'/>");
                        sb.Append($"<path d='M{F(l0.x)} {F(l0.y)}L{F(l1.x)} {F(l1.y)}' stroke='{Quiet}' stroke-width='{F(0.9f * k)}'/>");
                    }
                    sb.Append($"<path d='M{F(at.x)} {F(at.y - s)}L{F(at.x + s * 0.9f)} {F(at.y + s * 0.6f)}L{F(at.x - s * 0.9f)} {F(at.y + s * 0.6f)}Z' fill='{Quiet}' stroke='{Halo}' stroke-width='{F(1.1f * k)}'/>");
                    sb.Append(HaloText(x0, yb, text, fs, FontTrail, "500", "italic", Ink, 3f * k, "start"));
                    return true;
                }
            return false;
        }

        private static string FindBrowser()
        {
            foreach (string c in new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                                         @"C:\Program Files\Google\Chrome\Application\chrome.exe" })
                if (File.Exists(c))
                    return c;
            return null;
        }

        /// <summary>Composes <paramref name="svgPath"/> to <paramref name="pngOut"/> with a headless browser. False (and a line) when none runs.</summary>
        public static bool Compose(string svgPath, string pngOut, int w, int h, string profileDir)
        {
            string exe = FindBrowser();
            if (exe == null)
            {
                Console.WriteLine("INFO  labels: no headless browser found; the SVG overlay stays next to the PNG");
                return false;
            }
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            foreach (string a in new[] { "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1", "--no-first-run",
                                         "--disable-extensions", $"--user-data-dir={profileDir}", $"--window-size={w},{h}", $"--screenshot={pngOut}",
                                         new Uri(Path.GetFullPath(svgPath)).AbsoluteUri })
                psi.ArgumentList.Add(a);
            using Process pr = Process.Start(psi);
            pr.StandardOutput.ReadToEndAsync();
            pr.StandardError.ReadToEndAsync();
            if (!pr.WaitForExit(60000))
            {
                try { pr.Kill(true); } catch (Exception) { }
                Console.WriteLine("INFO  labels: the headless browser timed out");
                return false;
            }
            return File.Exists(pngOut);
        }
    }
}
