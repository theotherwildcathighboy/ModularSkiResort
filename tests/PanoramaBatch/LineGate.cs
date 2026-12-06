// LineGate.cs - PB-line (T352b, docs research 1.1 T352-DESIGN section 4): the trail and road lines read like an inked map, on the poster
// (4096 px wide) and on the hub's panel (the 1024 px texture, shown at 1040 px at 4K and 520 px at 1080p). Both checks run on the lines
// exactly as the port draws them (PanoramaWork.InkTrail / InkRoads, the points BakeLines and Roads stroke):
// - wiggle: along every drawn stretch (resampled every 1 px), the curvature never changes side twice within FlipPx (12 px) as shown on
//   the screen. A turn counts from TurnDeg over 2 px arms. On the poster every such flip fails. On the panel shown at 1040 px a flip fails
//   from DepthPx (0.5 px) off its chord. Shown at 520 px (24 texture px) the rule reaches the terrain's own S-bends: Info only.
// - beads: each ink drawn alone on flat paper (its casing first, as BakeLines and Roads do), the luminance at the line's center varies by
//   under LumaPct (6 %) along every solid line: (max - min) / median, the stretch ends (caps) and road fades left out. A PaintLine per
//   segment at alpha under 1 darkens every joint (the old beads).
// The Plan view (hub trail map) draws the raw trail points after TrailMapRules.Simplify as SVG polylines (SkiResortHubUISystem.TrailMap,
// TrailMap.tsx): PlanView measures that path (Info only, the Plan view is not this file's code) and writes its pictures.
// Runs on the fixture (Ash Flat, trails and roads) and on any --scene (Corwen: trails; its host capture has no roads).

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class LineGate
    {
        public const int PosterW = 4096, PanelPx = 1024;   // PanelPx: PanoramaSystem.Px, the shown panorama's texture side
        public const float FlipPx = 12f, TurnDeg = 1.5f, LumaPct = 6f, DepthPx = 0.5f, PlanCornerDeg = 20f;
        /// <summary>The panel's shown sides (px): the map box at 4K and at 1080p.</summary>
        public static readonly int[] PanelShown = { 1040, 520 };
        private const int Stride = PanoramaRules.InkStride;
        private static readonly float3 Paper = new float3(244f, 239f, 226f);
        private static int Width;   // the measured picture's width
        private static List<string> Debug = Environment.GetEnvironmentVariable("PBLINE_DEBUG") != null ? new List<string>() : null;

        /// <summary>One drawn line: its name, the ink class (1 green, 2 blue, 3 black, 4 road), dashed, points (x, y, k, width).</summary>
        private sealed class Ink
        {
            public string Name;
            public int Class;
            public bool Dashed;
            public int Kind;   // T356: a road's PanoramaRoads kind (its ribbon)
            public float[] P;
            public int N => P.Length / Stride;
        }

        public static void Run(Scene scene, string tag, string outDir, Action<bool, string, string> check, Action<string> info)
        {
            scene.SmoothTrails();   // as the game (PrepareJob): smoothed, junctions bent
            float az = Poster.GameAzimuth(scene);
            Measure(scene, tag, az, PosterW, PosterRules.PosterH - PosterRules.PosterBandH, new[] { PosterW }, null, check, info);
            Measure(scene, tag, az, PanelPx, PanelPx, PanelShown, outDir, check, info);
            PlanView(scene, tag, outDir, info);
        }

        /// <summary>PB-line on one picture size. <paramref name="shown"/>: the sides it is shown at (the flip length scales with them).
        /// <paramref name="outDir"/>: when given, the picture is written at each shown side (2 x 2 box for the half size).</summary>
        private static void Measure(Scene scene, string tag, float az, int w, int h, int[] shown, string outDir, Action<bool, string, string> check, Action<string> info)
        {
            const string G = "PB-line";
            Width = w;
            var wk = Parity.Work(scene);
            PanoramaState st = Parity.Run(ref wk, az, w, h);
            if (st.Ok == 0)
            {
                check(false, G, $"{tag}: the scene paints nothing at {w} px");
                return;
            }
            if (outDir != null)
                WritePanel(ref wk, w, h, shown, Path.Combine(outDir, $"panel-{tag}"));
            float kl = (1f + w / 1024f) * 0.5f;
            List<Ink> lines = Lines(ref wk, st, scene);
            int trailLines = 0, roadLines = 0;
            foreach (Ink l in lines)
                if (l.Class >= 4) roadLines++; else trailLines++;
            // wiggles, per shown side
            var flips = new int[shown.Length];
            var deep = new int[shown.Length];
            var worstW = new string[shown.Length];
            for (int si = 0; si < shown.Length; si++)
            {
                float flip = FlipPx * w / shown[si], depth = DepthPx * w / shown[si];
                int worstN = 0;
                worstW[si] = "none";
                foreach (Ink l in lines)
                {
                    int n = 0;
                    foreach (List<float2> s in Stretches(l, 0f))
                    {
                        int2 c = Wiggles(s, flip, depth);
                        n += c.x;
                        deep[si] += c.y;
                    }
                    flips[si] += n;
                    if (Debug != null && Debug.Count > 0)
                    {
                        info($"DEBUG {w} shown {shown[si]} {l.Name}: {string.Join("; ", Debug)}");
                        Debug.Clear();
                    }
                    if (n > worstN)
                    {
                        worstN = n;
                        worstW[si] = $"{l.Name}: {n}";
                    }
                }
            }
            // beads: each class alone on flat paper. A line under a few px wide (the panel) is drawn SS times larger (points, widths, kl):
            // a bead is a double blend inside the stroke, so it scales with the line, while the peak tone of a 1.6 px line also varies with
            // where its center falls in the pixel (no bead, not measured).
            int ss = math.max(1, PosterW / w), sw = w * ss, sh = h * ss;
            float skl = kl * ss;
            List<Ink> big = lines.ConvertAll(l => Scaled(l, ss));
            Width = sw;
            var img = new float[3 * sw * sh];
            var mask = HFloats.New();
            mask.Resize(sw * sh);
            float worstPct = 0f;
            string worstB = "none";
            int measured = 0;
            for (int cls = 1; cls <= 7; cls++)
            {
                var group = big.FindAll(l => l.Class == cls);
                if (group.Count == 0)
                    continue;
                for (int i = 0; i < sw * sh; i++)
                {
                    img[3 * i] = Paper.x;
                    img[3 * i + 1] = Paper.y;
                    img[3 * i + 2] = Paper.z;
                }
                var cb = new ColorBuf { A = img };
                Paint(ref cb, ref mask, sh, skl, group);
                float maxW = 0f;
                foreach (Ink l in group)
                    for (int i = 0; i < l.N; i++)
                        maxW = math.max(maxW, l.P[i * Stride + 3]);
                float capPx = (cls >= 4 ? (PanoramaPasses.RoadMaxPx + PanoramaPasses.RoadHighwayPx) * skl : maxW) + (cls >= 4 ? PanoramaPasses.RoadCasingKl : 2f) * skl + 2f;
                foreach (Ink l in group)
                {
                    if (l.Dashed)
                        continue;
                    var lum = new List<float>();
                    foreach (List<float2> s in Stretches(l, cls >= 4 ? 0.99f : 0f))
                        Sample(s, capPx, img, sh, lum);
                    if (lum.Count < 10)
                        continue;
                    measured++;
                    lum.Sort();
                    float pct = (lum[lum.Count - 1] - lum[0]) / math.max(lum[lum.Count / 2], 1f) * 100f;
                    if (pct > worstPct)
                    {
                        worstPct = pct;
                        worstB = l.Name;
                    }
                }
            }
            var fl = new System.Text.StringBuilder();
            for (int si = 0; si < shown.Length; si++)
                fl.Append($"{(si > 0 ? ", " : "")}shown at {shown[si]} px {flips[si]}, {deep[si]} of them {DepthPx:F1} px deep (worst {worstW[si]})");
            info($"PB-line {tag} {w} x {h}: {trailLines} trail lines, {roadLines} road lines; curvature flips under {FlipPx:F0} screen px: {fl}; " +
                 $"ink center luminance range worst {worstPct:F1} % ({worstB}) over {measured} solid lines");
            // the poster: every flip counts. The panel shown at 1040 px: a flip counts from DepthPx deep (a shallower one is under the
            // half pixel an anti-aliased 2.4 px line can show). At 520 px the 12 px rule reaches the terrain's own S-bends: Info only.
            if (w == PosterW)
                check(flips[0] == 0, G, $"{tag} {w} px: no curvature flip shorter than {FlipPx:F0} px on any trail or road line ({flips[0]}, worst {worstW[0]})");
            else
                check(deep[0] == 0, G, $"{tag} {w} px shown at {shown[0]} px: no curvature flip shorter than {FlipPx:F0} screen px and {DepthPx:F1} px deep on any trail or road line ({deep[0]} of {flips[0]})");
            check(measured > 0 && worstPct < LumaPct, G, $"{tag} {w} px: the ink center luminance varies under {LumaPct:F0} % along every solid line (worst {worstPct:F1} %, {worstB}; no beads)");
        }

        /// <summary>The port's picture at each shown side, sampled as the hub shows the texture (one bilinear sample per shown pixel).</summary>
        private static void WritePanel(ref PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> wk,
            int w, int h, int[] shown, string prefix)
        {
            var rgb = new byte[w * h * 3];
            for (int i = 0; i < w * h; i++)
            {
                float3 c = wk.Img.Get(i);
                for (int k = 0; k < 3; k++)
                    rgb[3 * i + k] = (byte)math.clamp((int)math.round(c[k]), 0, 255);
            }
            foreach (int s in shown)
            {
                if (s == w)
                {
                    File.WriteAllBytes($"{prefix}-{s}.png", Png.EncodeRgb(rgb, w, h));
                    continue;
                }
                // the texture has no mip chain (PanoramaSystem: TextureCreationFlags.None, bilinear): each shown pixel is one bilinear
                // sample at its center (assumed Gameface behavior, unverified), so a 1.6 px line drawn into the 520 px box can alias
                int sh = (int)math.round(h * (float)s / w);
                float f = w / (float)s;
                var small = new byte[s * sh * 3];
                for (int y = 0; y < sh; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float u = (x + 0.5f) * f - 0.5f, v = (y + 0.5f) * f - 0.5f;
                        int x0 = math.clamp((int)math.floor(u), 0, w - 1), y0 = math.clamp((int)math.floor(v), 0, h - 1);
                        int x1 = math.min(x0 + 1, w - 1), y1 = math.min(y0 + 1, h - 1);
                        float fx = math.saturate(u - x0), fy = math.saturate(v - y0);
                        for (int k = 0; k < 3; k++)
                        {
                            float c = math.lerp(math.lerp(rgb[(y0 * w + x0) * 3 + k], rgb[(y0 * w + x1) * 3 + k], fx),
                                                math.lerp(rgb[(y1 * w + x0) * 3 + k], rgb[(y1 * w + x1) * 3 + k], fx), fy);
                            small[(y * s + x) * 3 + k] = (byte)math.clamp((int)math.round(c), 0, 255);
                        }
                    }
                File.WriteAllBytes($"{prefix}-{s}.png", Png.EncodeRgb(small, s, sh));
            }
        }

        /// <summary>The Plan view's trail lines as the hub builds them (SkiResortHubUISystem.TrailMap: the raw points, the map box over
        /// trails and lift ends, TrailMapRules.Simplify at SimplifyShare, ToMap) at each shown side; flips counted as PB-line does, and the
        /// lines drawn on paper (casing w + 4 units, then the color, w = strokeWidthU, at least 5 units). Info only: not this file's code.</summary>
        private static void PlanView(Scene scene, string tag, string outDir, Action<string> info)
        {
            List<float2[]> raw = scene.RawTrailPts ?? new List<float2[]>(Array.ConvertAll(scene.Trails.ToArray(), t => t.Pts));
            var all = new List<float2>();
            foreach (float2[] p in raw)
                all.AddRange(p);
            foreach (LiftIn l in scene.Lifts)
            {
                all.Add(l.Base);
                all.Add(l.Top);
            }
            if (!TrailMapRules.Box(all, out float2 min, out float size))
                return;
            // as built, and an idea for the Plan view's owner: the same points cut at their corners in the page (Chaikin, 3 rounds, ends kept)
            PlanVariant(scene, tag, outDir, info, "as built", raw, TrailMapRules.SimplifyShare, TrailMapRules.MaxPointsPerTrail, min, size, 0);
            PlanVariant(scene, tag, outDir, info, "idea, Chaikin x3 in the page", raw, TrailMapRules.SimplifyShare, TrailMapRules.MaxPointsPerTrail, min, size, 3);
        }

        /// <summary>Chaikin corner cutting (1/4, 3/4), the end points kept.</summary>
        private static List<float2> Chaikin(List<float2> p, int rounds)
        {
            for (int r = 0; r < rounds && p.Count >= 3; r++)
            {
                var q = new List<float2> { p[0] };
                for (int i = 0; i + 1 < p.Count; i++)
                {
                    if (i > 0)
                        q.Add(math.lerp(p[i], p[i + 1], 0.25f));
                    if (i + 2 < p.Count)
                        q.Add(math.lerp(p[i], p[i + 1], 0.75f));
                }
                q.Add(p[p.Count - 1]);
                p = q;
            }
            return p;
        }

        private static void PlanVariant(Scene scene, string tag, string outDir, Action<string> info, string name, List<float2[]> src, float share, int cap,
            float2 min, float size, int chaikin)
        {
            var keep = new List<int>();
            var mapped = new List<(TrailIn tr, List<float2> u)>();
            for (int t = 0; t < scene.Trails.Count; t++)
            {
                TrailIn tr = scene.Trails[t];
                if (tr.Loop || src[t].Length < 2)
                    continue;
                TrailMapRules.Simplify(src[t], size * share, cap, keep);
                var u = new List<float2>();
                foreach (int k in keep)
                {
                    int2 m = TrailMapRules.ToMap(src[t][k], min, size);
                    u.Add(new float2(m.x, m.y));
                }
                mapped.Add((tr, Chaikin(u, chaikin)));
            }
            foreach (int side in PanelShown)
            {
                float s = side / (float)TrailMapRules.MapUnits;
                int flips = 0, deep = 0, worstN = 0, corners = 0, verts = 0;
                float maxTurn = 0f;
                string worst = "none";
                foreach (var (tr, u) in mapped)
                {
                    var px = u.ConvertAll(p => p * s);
                    int2 n = Wiggles(px, FlipPx, DepthPx);
                    flips += n.x;
                    deep += n.y;
                    if (n.x > worstN)
                    {
                        worstN = n.x;
                        worst = $"{tr.Name}: {n.x}";
                    }
                    for (int i = 1; i + 1 < px.Count; i++)   // the polyline's corners (SVG joins them round, no curve between)
                    {
                        float2 a = px[i] - px[i - 1], b = px[i + 1] - px[i];
                        float turn = math.degrees(math.abs(math.atan2(a.x * b.y - a.y * b.x, math.dot(a, b))));
                        verts++;
                        maxTurn = math.max(maxTurn, turn);
                        if (turn >= PlanCornerDeg)
                            corners++;
                    }
                }
                info($"PB-line plan {tag} {name} shown at {side} px (box {size:F0} m, Simplify {size * share:F1} m, at most {cap} points): " +
                     $"{mapped.Count} trail lines, curvature flips under {FlipPx:F0} screen px: {flips}, {deep} of them {DepthPx:F1} px deep (worst {worst}); " +
                     $"corners of {PlanCornerDeg:F0} deg or more: {corners} of {verts} vertices, sharpest {maxTurn:F0} deg");
                if (outDir != null)
                    WritePlan(mapped, size, side, Path.Combine(outDir, $"plan-{tag}-{side}{(chaikin > 0 ? "-chaikin" : "")}.png"));
            }
        }

        private static void WritePlan(List<(TrailIn tr, List<float2> u)> mapped, float size, int side, string path)
        {
            Width = side;
            float s = side / (float)TrailMapRules.MapUnits;
            var img = new float[3 * side * side];
            float3 paper = new float3(232f, 237f, 242f);
            for (int i = 0; i < side * side; i++)
            {
                img[3 * i] = paper.x;
                img[3 * i + 1] = paper.y;
                img[3 * i + 2] = paper.z;
            }
            var cb = new ColorBuf { A = img };
            var mask = HFloats.New();
            mask.Resize(side * side);
            for (int pass = 0; pass < 4; pass++)   // casings, then green, blue, black
            {
                int4 box = PanoramaRules.InkBoxEmpty;
                foreach (var (tr, u) in mapped)
                {
                    int cls = PanoramaPasses.InkClass(tr.Band);
                    if (pass > 0 && cls != pass)
                        continue;
                    float wU = math.max(5f, math.min(28f, tr.WidthM / size * TrailMapRules.MapUnits));
                    float wPx = (pass == 0 ? wU + 4f : wU) * s;
                    var f = new FloatBuf { A = new float[u.Count * Stride] };
                    for (int i = 0; i < u.Count; i++)
                    {
                        f.A[i * Stride] = u[i].x * s;
                        f.A[i * Stride + 1] = u[i].y * s;
                        f.A[i * Stride + 3] = wPx;
                    }
                    PanoramaRules.InkCover(ref mask, side, side, ref f, 0, u.Count, pass == 0 ? 0.85f : 1f, pass == 0 ? 0.85f : 1f, 0f, 0f, 0f, ref box);
                }
                PanoramaRules.InkBlend(ref cb, ref mask, side, side, box, pass == 0 ? new float3(255f, 255f, 255f) : PanoramaPasses.TrailInk(pass));
            }
            var rgb = new byte[side * side * 3];
            for (int i = 0; i < rgb.Length; i++)
                rgb[i] = (byte)math.clamp((int)math.round(img[i]), 0, 255);
            File.WriteAllBytes(path, Png.EncodeRgb(rgb, side, side));
        }

        /// <summary>The lines as the port draws them (the before-worktree's adapter replaces this and Paint).</summary>
        private static List<Ink> Lines(ref PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> wk,
            PanoramaState st, Scene scene)
        {
            var list = new List<Ink>();
            for (int t = 0; t < wk.Trails.Count; t++)
            {
                PanoTrail tr = wk.Trails.Get(t);
                if (tr.Loop != 0)
                    continue;
                int n = wk.InkTrail(st, t);
                list.Add(new Ink { Name = scene.Trails[t].Name ?? $"trail {t}", Class = PanoramaPasses.InkClass(tr.Band), Dashed = tr.Band >= 3, P = Copy(wk.Line, 2, n) });
            }
            wk.InkRoads(st);
            int ri = 0;
            for (int at = 0; at + 1 < wk.Line.Count; at += 2 + Stride * (int)wk.Line.Get(at + 1))
                list.Add(new Ink { Name = $"road {ri++}", Class = 4 + (int)wk.RoadPts.Get((int)wk.Line.Get(at) + 2), Kind = (int)wk.RoadPts.Get((int)wk.Line.Get(at) + 2), P = Copy(wk.Line, at + 2, (int)wk.Line.Get(at + 1)) });
            return list;
        }

        private static float[] Copy(HFloats f, int at, int n)
        {
            var a = new float[n * Stride];
            for (int i = 0; i < a.Length; i++)
                a[i] = f.Get(at + i);
            return a;
        }

        /// <summary>The group's casings in one stroke, then its inks in one (BakeLines / Roads).</summary>
        private static void Paint(ref ColorBuf img, ref HFloats mask, int h, float kl, List<Ink> group)
        {
            bool road = group[0].Class >= 4;
            if (road)
            {
                // T356: the roads' ribbons (PanoramaWork.Roads: PanoramaPasses.StrokeRoads over all roads in one buffer)
                HFloats line = HFloats.New(), kinds = HFloats.New();
                foreach (Ink l in group)
                {
                    line.Add(0f);
                    line.Add(l.N);
                    foreach (float x in l.P)
                        line.Add(x);
                    kinds.Add(l.Kind);
                }
                PanoramaPasses.StrokeRoads(ref img, ref mask, Width, h, ref line, ref kinds, kl);
                return;
            }
            for (int pass = 0; pass < 2; pass++)
            {
                int4 box = PanoramaRules.InkBoxEmpty;
                foreach (Ink l in group)
                {
                    var f = new FloatBuf { A = l.P };
                    if (pass == 0)
                        PanoramaRules.InkCover(ref mask, Width, h, ref f, 0, l.N, PanoramaPasses.TrailHaloAlpha, PanoramaPasses.TrailHaloForestAlpha, 2f * kl, 0f, 0f, ref box);
                    else
                        PanoramaRules.InkCover(ref mask, Width, h, ref f, 0, l.N, PanoramaPasses.TrailInkAlpha, PanoramaPasses.TrailInkAlpha, 0f,
                            l.Dashed ? PanoramaPasses.TrailDashOnKl * kl : 0f, l.Dashed ? PanoramaPasses.TrailDashPeriodKl * kl : 0f, ref box);
                }
                float3 c = pass == 0 ? PanoramaPasses.TrailHalo : PanoramaPasses.TrailInk(group[0].Class);
                PanoramaRules.InkBlend(ref img, ref mask, Width, h, box, c);
            }
        }

        /// <summary>The drawn stretches of a line: runs of points with k at least <paramref name="kMin"/> (hidden points: k below 0).</summary>
        private static IEnumerable<List<float2>> Stretches(Ink l, float kMin)
        {
            var cur = new List<float2>();
            for (int i = 0; i < l.N; i++)
            {
                float k = l.P[i * Stride + 2];
                if (k >= kMin && k >= 0f)
                {
                    cur.Add(new float2(l.P[i * Stride], l.P[i * Stride + 1]));
                    continue;
                }
                if (cur.Count >= 2)
                    yield return cur;
                cur = new List<float2>();
            }
            if (cur.Count >= 2)
                yield return cur;
        }

        /// <summary>The line <paramref name="ss"/> times larger (x, y and width; k kept).</summary>
        private static Ink Scaled(Ink l, int ss)
        {
            if (ss == 1)
                return l;
            var p = (float[])l.P.Clone();
            for (int i = 0; i < l.N; i++)
            {
                p[i * Stride] *= ss;
                p[i * Stride + 1] *= ss;
                p[i * Stride + 3] *= ss;
            }
            return new Ink { Name = l.Name, Class = l.Class, Dashed = l.Dashed, Kind = l.Kind, P = p };
        }

        /// <summary>The stretch resampled every 1 px of arc.</summary>
        private static List<float2> Even(List<float2> s)
        {
            var q = new List<float2> { s[0] };
            float carry = 0f;
            for (int i = 0; i + 1 < s.Count; i++)
            {
                float len = math.distance(s[i], s[i + 1]);
                float u = 1f - carry;
                while (u <= len)
                {
                    q.Add(math.lerp(s[i], s[i + 1], u / math.max(len, 1e-6f)));
                    u += 1f;
                }
                carry = len - (u - 1f);
            }
            return q;
        }

        /// <summary>Lobes shorter than <paramref name="flipPx"/> between two changes of the turn's side (2 px arms, turns from TurnDeg): x all,
        /// y those that leave their chord by <paramref name="depthPx"/> or more.</summary>
        private static int2 Wiggles(List<float2> s, float flipPx, float depthPx)
        {
            List<float2> q = Even(s);
            var lobes = new List<float3>();   // start, end, side
            for (int i = 2; i + 2 < q.Count; i++)
            {
                float2 a = q[i] - q[i - 2], b = q[i + 2] - q[i];
                float ang = math.degrees(math.atan2(a.x * b.y - a.y * b.x, math.dot(a, b)));
                if (math.abs(ang) < TurnDeg)
                    continue;
                float side = math.sign(ang);
                if (lobes.Count > 0 && lobes[lobes.Count - 1].z == side)
                    lobes[lobes.Count - 1] = new float3(lobes[lobes.Count - 1].x, i, side);
                else
                    lobes.Add(new float3(i, i, side));
            }
            int2 n = int2.zero;
            for (int m = 1; m + 1 < lobes.Count; m++)
            {
                float f0 = 0.5f * (lobes[m - 1].y + lobes[m].x), f1 = 0.5f * (lobes[m].y + lobes[m + 1].x);
                if (!(f1 - f0 < flipPx))
                    continue;
                n.x++;
                float2 a = q[(int)f0], b = q[(int)f1];
                float dev = 0f;
                for (int i = (int)f0; i <= (int)f1; i++)
                    dev = math.max(dev, TrailMapRules.DistanceToSegment(q[i], a, b));
                if (dev >= depthPx)
                    n.y++;
                Debug?.Add($"({a.x:F0},{a.y:F0}) len {f1 - f0:F0} dev {dev:F2}");
            }
            return n;
        }

        /// <summary>Luminance of the pixel under each 1 px step of the stretch, its first and last <paramref name="capPx"/> left out.</summary>
        private static void Sample(List<float2> s, float capPx, float[] img, int h, List<float> lum)
        {
            List<float2> q = Even(s);
            for (int i = (int)math.ceil(capPx); i < q.Count - capPx; i++)
            {
                int x = (int)math.floor(q[i].x), y = (int)math.floor(q[i].y);
                if (x < 0 || y < 0 || x >= Width || y >= h)
                    continue;
                int o = 3 * (y * Width + x);
                lum.Add(0.2126f * img[o] + 0.7152f * img[o + 1] + 0.0722f * img[o + 2]);
            }
        }
    }
}
