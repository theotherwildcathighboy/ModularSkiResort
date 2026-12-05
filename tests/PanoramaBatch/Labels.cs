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
        private const string Ink = "#1b1e26", Halo = "#ffffff", LiftInk = "#8e1b24", Paper = "#f4efe2";

        private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static string F(float v) => v.ToString("F1", CultureInfo.InvariantCulture);

        private static string RatingColor(int band) => band == 1 ? "#1f9a4c" : band == 2 ? "#1f5fc8" : "#15151a";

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
                    return Diamond(x - s * 0.36f, y, s * 0.85f, key) + Diamond(x + s * 0.36f, y, s * 0.85f, key);
            }
        }

        private static float SymbolW(int band, float s) => band >= 4 ? s * 1.6f : s;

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

            public bool Free(List<float3> cand, int w, int h)
            {
                foreach (float3 c in cand)
                {
                    if (c.x - c.z < 2f || c.y - c.z < 2f || c.x + c.z > w - 2f || c.y + c.z > h - 2f)
                        return false;
                    foreach (float3 o in m_C)
                        if (math.distancesq(c.xy, o.xy) < (c.z + o.z) * (c.z + o.z))
                            return false;
                }
                return true;
            }

            public void Add(List<float3> cand) => m_C.AddRange(cand);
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
            out List<float3> band)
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
                float t = (sp[i].T + sp[j].T) * 0.5f;
                float score = dev / bandR + 2.5f * math.abs(t - prefT) + (math.abs(ang) > 62f ? 0.8f : 0f) + math.abs(ang) / 180f;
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

        public static string Svg(Prepared p, ViewResult r, string pngName)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            float k = math.max(w, h * 1.2f) / 1024f;
            float fs = 13f * math.max(k, 0.85f);
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            var occ = new Occ();
            var under = new StringBuilder();   // dashes, lift lines
            var over = new StringBuilder();    // names, furniture
            var keyed = new List<(int num, TrailIn tr)>();

            // furniture boxes first (the names keep clear of them)
            string title = p.S.Title ?? "Ski Resort";
            float titleFs = 30f * k, subFs = 10.5f * k;
            float titleW = title.Length * 0.66f * titleFs + 0.08f * titleFs * title.Length + 28f * k, titleH = titleFs + subFs + 30f * k;
            float tx0 = 16f * k, ty0 = 14f * k;
            occ.AddBox(tx0, ty0, tx0 + titleW, ty0 + titleH);
            float cr = 17f * k, ccx = w - 16f * k - cr, ccy = 16f * k + cr;
            occ.AddBox(ccx - cr - 4f, ccy - cr - 4f, ccx + cr + 4f, ccy + cr + 12f * k);
            int trailRows = 6;
            float rowH = 15f * k, legW = 172f * k;
            // the legend's height grows with numbered keys (placed later): reserve room for three
            float legH = (trailRows + 3) * rowH + 18f * k;
            float lx0 = 16f * k, ly0 = h - 16f * k - legH;
            occ.AddBox(lx0, ly0, lx0 + legW, h - 16f * k);
            foreach (Station st in p.Stations)
            {
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, st.P.x, st.P.y, p.F.Height(st.P.x, st.P.y) + 6f);
                if (Renderer.PointVisible(r, s))
                    occ.Add(new List<float3> { new float3(s.xy, 5f * k) });
            }

            // dashed center lines on open snow (separate segments: Gameface draws no stroke-dasharray)
            float dashOn = 6f * k, dashOff = 4.5f * k;
            foreach (TrailIn tr in p.S.Trails)
            {
                if (tr.Loop)
                    continue;
                List<SP> sp = Spine(p, r, tr.Pts, false, 3f, 0.5f, true);
                var d = new StringBuilder();
                float phase = 0f;
                for (int i = 0; i + 1 < sp.Count; i++)
                {
                    float2 a = sp[i].S, b = sp[i + 1].S;
                    float len = math.distance(a, b);
                    if (!(sp[i].Open && sp[i + 1].Open))
                    {
                        phase = 0f;
                        continue;
                    }
                    float u = 0f;
                    while (u < len)
                    {
                        float period = dashOn + dashOff;
                        float inP = phase % period;
                        float step = inP < dashOn ? math.min(dashOn - inP, len - u) : math.min(period - inP, len - u);
                        if (inP < dashOn && step > 0.3f)
                        {
                            float2 q0 = math.lerp(a, b, u / len), q1 = math.lerp(a, b, (u + step) / len);
                            d.Append($"M{F(q0.x)} {F(q0.y)}L{F(q1.x)} {F(q1.y)}");
                        }
                        u += math.max(step, 0.01f);
                        phase += math.max(step, 0.01f);
                    }
                }
                if (d.Length > 0)
                    under.Append($"<path d='{d}' stroke='{RatingColor(tr.Band)}' stroke-width='{F(1.7f * k)}' stroke-linecap='round' fill='none' opacity='0.9'/>");
            }

            // lifts: the rope line, station dots
            const float ropeM = 13f, clearM = 10f;
            var liftSpines = new List<List<SP>>();
            for (int l = 0; l < p.S.Lifts.Count; l++)
            {
                LiftIn lift = p.S.Lifts[l];
                float2 dir = math.normalizesafe(lift.Top - lift.Base);
                float2 a = lift.Base - dir * Prepared.StationOffsetM * 0.4f, b = lift.Top + dir * Prepared.StationOffsetM * 0.4f;
                float ha = p.F.Height(a.x, a.y) + ropeM, hb = p.F.Height(b.x, b.y) + ropeM;
                float len = math.distance(a, b);
                int n = math.max(2, (int)math.ceil(len / 4f));
                var sp = new List<SP>();
                for (int i = 0; i <= n; i++)
                {
                    float t = i / (float)n;
                    float2 q = math.lerp(a, b, t);
                    float hr = math.max(math.lerp(ha, hb, t), p.F.Height(q.x, q.y) + clearM);
                    float3 s = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, hr);
                    sp.Add(new SP { S = s.xy, Vis = Renderer.PointVisible(r, s), T = t });
                }
                liftSpines.Add(sp);
                var d = new StringBuilder();
                for (int i = 0; i < sp.Count; i++)
                {
                    if (!sp[i].Vis)
                        continue;
                    d.Append(i > 0 && sp[i - 1].Vis ? "L" : "M").Append($"{F(sp[i].S.x)} {F(sp[i].S.y)}");
                }
                under.Append($"<path d='{d}' stroke='{Halo}' stroke-width='{F(3.6f * k)}' stroke-opacity='0.55' fill='none' stroke-linejoin='round'/>");
                under.Append($"<path d='{d}' stroke='{LiftInk}' stroke-width='{F(1.6f * k)}' fill='none' stroke-linejoin='round'/>");
                foreach (SP e in new[] { sp[0], sp[sp.Count - 1] })
                    if (e.Vis)
                        under.Append($"<circle cx='{F(e.S.x)}' cy='{F(e.S.y)}' r='{F(3.2f * k)}' fill='{LiftInk}' stroke='{Halo}' stroke-width='{F(1.3f * k)}'/>");
                foreach (SP e in sp)
                    if (e.Vis)
                        occ.Add(new List<float3> { new float3(e.S, 2.5f * k) });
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
                float s = fs * 0.78f, sw = SymbolW(tr.Band, s), gap = fs * 0.3f;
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
                    // a long trail spreads its name (letter-spaced), as map lettering does along long features
                    float spread = tr.Name.Length < 10 ? 0f : math.clamp((visLen * 0.5f - baseNeed) / math.max(tr.Name.Length, 1), 0f, 0.16f * fs);
                    foreach (float ls in spread > 0.5f ? new[] { spread, 0f } : new[] { 0f })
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
                        placed = Disc(tr, sp, occ, over, keyed, k, w, h);
                }
                if (!placed && tr.Loop)
                    Disc(tr, Spine(p, r, tr.Pts, true, 6f, 0.5f, false), occ, over, keyed, k, w, h);
            }

            // lift names along the line, beside it
            for (int l = 0; l < p.S.Lifts.Count; l++)
            {
                LiftIn lift = p.S.Lifts[l];
                List<SP> sp = liftSpines[l];
                float lfs = fs * 0.95f, need = lift.Name.Length * 0.5f * lfs;
                foreach (float side in new[] { 1f, -1f })
                {
                    var shifted = new List<SP>(sp.Count);
                    for (int i = 0; i < sp.Count; i++)
                    {
                        float2 d = math.normalizesafe(sp[math.min(i + 1, sp.Count - 1)].S - sp[math.max(i - 1, 0)].S);
                        float2 nrm = new float2(-d.y, d.x) * side * lfs * 0.85f;
                        shifted.Add(new SP { S = sp[i].S + nrm, Vis = sp[i].Vis, T = sp[i].T });
                    }
                    if (!Window(shifted, need, 0.55f, occ, lfs * 0.6f, w, h, out float2 mid, out float ang, out List<float3> band))
                        continue;
                    occ.Add(band);
                    over.Append($"<g transform='translate({F(mid.x)} {F(mid.y)}) rotate({F(ang)})'>");
                    over.Append(HaloText(0f, lfs * 0.34f, lift.Name, lfs, FontTrail, "700", "italic", LiftInk, 3.2f * k, "middle"));
                    over.Append("</g>");
                    break;
                }
            }

            // summit (the highest ground the frame shows inside the resort's depth) and base elevations
            {
                float beyond = v.DB + PanoramaRules.KeepM, best = float.MinValue;
                float2 at = default;
                for (int i = 0; i < w * h; i += 3)
                {
                    float d = r.Depth[i];
                    if (PanoramaRules.IsSky(d) || d > beyond || r.Wh[i] <= best)
                        continue;
                    best = r.Wh[i];
                    at = new float2(r.Wx[i], r.Wz[i]);
                }
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, at.x, at.y, best);
                if (best > float.MinValue)
                    Elevation(over, occ, s.xy, $"Summit {((int)math.round(best)).ToString("N0", CultureInfo.InvariantCulture)} m", fs * 0.85f, k, w, h);
                float baseH = float.MaxValue;
                float2 baseAt = default;
                foreach (Station st in p.Stations)
                    if (!st.Top && p.F.Height(st.P.x, st.P.y) < baseH)
                    {
                        baseH = p.F.Height(st.P.x, st.P.y);
                        baseAt = st.P;
                    }
                if (baseH < float.MaxValue)
                {
                    float3 b = PanoramaRules.Project(ref ft, ref ct, v, baseAt.x, baseAt.y, baseH);
                    if (Renderer.PointVisible(r, b))
                        Elevation(over, occ, b.xy, $"Base {((int)math.round(baseH)).ToString("N0", CultureInfo.InvariantCulture)} m", fs * 0.85f, k, w, h);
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
            float2 tip = new float2(ccx, ccy) + north * cr * 0.95f, tail = new float2(ccx, ccy) - north * cr * 0.7f;
            float2 side2 = new float2(-north.y, north.x) * cr * 0.32f;
            fur.Append($"<circle cx='{F(ccx)}' cy='{F(ccy)}' r='{F(cr)}' fill='{Paper}' fill-opacity='0.82' stroke='{Ink}' stroke-opacity='0.5' stroke-width='{F(1f * k)}'/>");
            fur.Append($"<path d='M{F(tip.x)} {F(tip.y)}L{F(ccx + side2.x)} {F(ccy + side2.y)}L{F(tail.x)} {F(tail.y)}Z' fill='{LiftInk}'/>");
            fur.Append($"<path d='M{F(tip.x)} {F(tip.y)}L{F(ccx - side2.x)} {F(ccy - side2.y)}L{F(tail.x)} {F(tail.y)}Z' fill='{Ink}'/>");
            float2 nPos = new float2(ccx, ccy) + north * (cr + 8f * k);
            fur.Append($"<text x='{F(nPos.x)}' y='{F(nPos.y + 4f * k)}' font-family=\"{FontTitle}\" font-size='{F(11f * k)}' font-weight='700' text-anchor='middle' fill='{Ink}' stroke='{Halo}' stroke-width='{F(2.4f * k)}' stroke-opacity='0.8'>N</text>");
            fur.Append($"<text x='{F(nPos.x)}' y='{F(nPos.y + 4f * k)}' font-family=\"{FontTitle}\" font-size='{F(11f * k)}' font-weight='700' text-anchor='middle' fill='{Ink}'>N</text>");
            // the legend
            int rows = trailRows + keyed.Count;
            float lh = rows * rowH + 14f * k, ly = h - 16f * k - lh;
            fur.Append($"<rect x='{F(lx0)}' y='{F(ly)}' width='{F(legW)}' height='{F(lh)}' rx='{F(3f * k)}' fill='{Paper}' fill-opacity='0.9' stroke='{Ink}' stroke-opacity='0.5' stroke-width='{F(1f * k)}'/>");
            string[] names = { "Easier", "More difficult", "Most difficult", "Experts only" };
            float lfs2 = 11f * k;
            for (int i = 0; i < 4; i++)
            {
                float y = ly + 7f * k + rowH * (i + 0.5f);
                fur.Append(Symbol(i + 1, lx0 + 16f * k, y, 9f * k, k));
                fur.Append($"<text x='{F(lx0 + 32f * k)}' y='{F(y + 3.8f * k)}' font-family=\"{FontTrail}\" font-size='{F(lfs2)}' fill='{Ink}'>{names[i]}</text>");
            }
            {
                float y = ly + 7f * k + rowH * 4.5f;
                fur.Append($"<path d='M{F(lx0 + 8f * k)} {F(y)}L{F(lx0 + 25f * k)} {F(y)}' stroke='{LiftInk}' stroke-width='{F(1.6f * k)}'/>");
                fur.Append($"<circle cx='{F(lx0 + 8f * k)}' cy='{F(y)}' r='{F(2.6f * k)}' fill='{LiftInk}'/><circle cx='{F(lx0 + 25f * k)}' cy='{F(y)}' r='{F(2.6f * k)}' fill='{LiftInk}'/>");
                fur.Append($"<text x='{F(lx0 + 32f * k)}' y='{F(y + 3.8f * k)}' font-family=\"{FontTrail}\" font-size='{F(lfs2)}' font-style='italic' fill='{Ink}'>Lift</text>");
                y += rowH;
                fur.Append($"<path d='M{F(lx0 + 7f * k)} {F(y)}L{F(lx0 + 12f * k)} {F(y)}M{F(lx0 + 15f * k)} {F(y)}L{F(lx0 + 20f * k)} {F(y)}M{F(lx0 + 23f * k)} {F(y)}L{F(lx0 + 27f * k)} {F(y)}' stroke='#1f5fc8' stroke-width='{F(1.7f * k)}' stroke-linecap='round'/>");
                fur.Append($"<text x='{F(lx0 + 32f * k)}' y='{F(y + 3.8f * k)}' font-family=\"{FontTrail}\" font-size='{F(lfs2)}' fill='{Ink}'>Trail across open snow</text>");
            }
            for (int i = 0; i < keyed.Count; i++)
            {
                float y = ly + 7f * k + rowH * (trailRows + i + 0.5f);
                fur.Append($"<circle cx='{F(lx0 + 16f * k)}' cy='{F(y)}' r='{F(6f * k)}' fill='{RatingColor(keyed[i].tr.Band)}'/>");
                fur.Append($"<text x='{F(lx0 + 16f * k)}' y='{F(y + 3.4f * k)}' font-family=\"{FontTrail}\" font-size='{F(9f * k)}' font-weight='700' text-anchor='middle' fill='#ffffff'>{keyed[i].num}</text>");
                fur.Append($"<text x='{F(lx0 + 32f * k)}' y='{F(y + 3.8f * k)}' font-family=\"{FontTrail}\" font-size='{F(lfs2)}' fill='{Ink}'>{Esc(keyed[i].tr.Name)}</text>");
            }

            var sb = new StringBuilder();
            sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{w}' height='{h}' viewBox='0 0 {w} {h}'>");
            sb.Append($"<image href='{pngName}' x='0' y='0' width='{w}' height='{h}'/>");
            sb.Append(under).Append(over).Append(fur);
            sb.Append("</svg>");
            return sb.ToString();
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

        private static void Elevation(StringBuilder sb, Occ occ, float2 at, string text, float fs, float k, int w, int h)
        {
            float tw = text.Length * 0.47f * fs;
            foreach (float2 off in new[] { new float2(9f * k, -6f * k), new float2(-9f * k - tw, -6f * k), new float2(9f * k, 10f * k) })
            {
                float2 a = at + off + new float2(0f, -fs * 0.3f), b = a + new float2(tw, 0f);
                List<float3> cand = Occ.Band(a, b, fs * 0.6f);
                if (!occ.Free(cand, w, h))
                    continue;
                occ.Add(cand);
                float s = 5f * k;
                sb.Append($"<path d='M{F(at.x)} {F(at.y - s)}L{F(at.x + s * 0.9f)} {F(at.y + s * 0.6f)}L{F(at.x - s * 0.9f)} {F(at.y + s * 0.6f)}Z' fill='{Ink}' stroke='{Halo}' stroke-width='{F(1.1f * k)}'/>");
                sb.Append(HaloText(at.x + off.x, at.y + off.y + fs * 0.05f, text, fs, FontTrail, "600", "italic", Ink, 3f * k, "start"));
                return;
            }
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
