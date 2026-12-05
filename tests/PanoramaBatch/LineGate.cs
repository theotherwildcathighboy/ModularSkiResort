// LineGate.cs - PB-line (T352b, docs research 1.1 T352-DESIGN section 4): the trail and road lines read like an inked map at poster
// scale (4096 px wide). Both checks run on the lines exactly as the port draws them (PanoramaWork.InkTrail / InkRoads, the points
// BakeLines and Roads stroke):
// - wiggle: along every drawn stretch (resampled every 1 px), the curvature never changes side twice within FlipPx (12 px). A turn counts
//   from TurnDeg over 2 px arms (a 0.2 px wobble of a 24 px wave reaches it).
// - beads: each ink drawn alone on flat paper (its casing first, as BakeLines and Roads do), the luminance at the line's center varies by
//   under LumaPct (6 %) along every solid line: (max - min) / median, the stretch ends (caps) and road fades left out. A PaintLine per
//   segment at alpha under 1 darkens every joint (the old beads).
// Runs on the fixture (Ash Flat, trails and roads) and on any --scene (Corwen: trails; its host capture has no roads).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class LineGate
    {
        public const int Width = 4096;
        public const float FlipPx = 12f, TurnDeg = 1.5f, LumaPct = 6f;
        private static readonly float3 Paper = new float3(244f, 239f, 226f);

        /// <summary>One drawn line: its name, the ink class (1 green, 2 blue, 3 black, 4 road), dashed, points (x, y, k, width).</summary>
        private sealed class Ink
        {
            public string Name;
            public int Class;
            public bool Dashed;
            public float[] P;
            public int N => P.Length / PanoramaRules.InkStride;
        }

        public static void Run(Scene scene, string tag, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-line";
            scene.SmoothTrails();   // as the game (PrepareJob): smoothed, junctions bent
            int h = PosterRules.PosterH - PosterRules.PosterBandH;
            var wk = Parity.Work(scene);
            PanoramaState st = Parity.Run(ref wk, Poster.GameAzimuth(scene), Width, h);
            if (st.Ok == 0)
            {
                check(false, W, $"{tag}: the scene paints nothing at {Width} px");
                return;
            }
            float kl = (1f + Width / 1024f) * 0.5f;
            List<Ink> lines = Lines(ref wk, st, scene);
            // wiggles
            int wiggles = 0, trailLines = 0, roadLines = 0;
            string worstW = "none";
            int worstWn = 0;
            foreach (Ink l in lines)
            {
                if (l.Class == 4) roadLines++; else trailLines++;
                int n = 0;
                foreach (List<float2> s in Stretches(l, 0f))
                    n += Wiggles(s);
                wiggles += n;
                if (n > worstWn)
                {
                    worstWn = n;
                    worstW = l.Name;
                }
            }
            // beads: each class alone on flat paper
            var img = new float[3 * Width * h];
            var mask = HFloats.New();
            mask.Resize(Width * h);
            float worstPct = 0f;
            string worstB = "none";
            int measured = 0;
            for (int cls = 1; cls <= 4; cls++)
            {
                var group = lines.FindAll(l => l.Class == cls);
                if (group.Count == 0)
                    continue;
                for (int i = 0; i < Width * h; i++)
                {
                    img[3 * i] = Paper.x;
                    img[3 * i + 1] = Paper.y;
                    img[3 * i + 2] = Paper.z;
                }
                var cb = new ColorBuf { A = img };
                Paint(ref cb, ref mask, h, kl, group);
                float capPx = (cls == 4 ? PanoramaPasses.RoadMaxPx + PanoramaPasses.RoadHighwayPx : Labels.TrailLinePx) * kl + 2f * kl + 2f;
                foreach (Ink l in group)
                {
                    if (l.Dashed)
                        continue;
                    var lum = new List<float>();
                    foreach (List<float2> s in Stretches(l, cls == 4 ? 0.99f : 0f))
                        Sample(s, capPx, img, h, lum);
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
            info($"PB-line {tag} {Width} x {h}: {trailLines} trail lines, {roadLines} road lines; curvature flips under {FlipPx:F0} px: {wiggles} " +
                 $"(worst {worstW}: {worstWn}); ink center luminance range worst {worstPct:F1} % ({worstB}) over {measured} solid lines");
            check(wiggles == 0, W, $"{tag}: no curvature flip shorter than {FlipPx:F0} px on any trail or road line at {Width} px ({wiggles}, worst {worstW})");
            check(measured > 0 && worstPct < LumaPct, W, $"{tag}: the ink center luminance varies under {LumaPct:F0} % along every solid line (worst {worstPct:F1} %, {worstB}; no beads)");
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
            for (int at = 0; at + 1 < wk.Line.Count; at += 2 + PanoramaRules.InkStride * (int)wk.Line.Get(at + 1))
                list.Add(new Ink { Name = $"road {ri++}", Class = 4, P = Copy(wk.Line, at + 2, (int)wk.Line.Get(at + 1)) });
            return list;
        }

        private static float[] Copy(HFloats f, int at, int n)
        {
            var a = new float[n * PanoramaRules.InkStride];
            for (int i = 0; i < a.Length; i++)
                a[i] = f.Get(at + i);
            return a;
        }

        /// <summary>The group's casings in one stroke, then its inks in one (BakeLines / Roads).</summary>
        private static void Paint(ref ColorBuf img, ref HFloats mask, int h, float kl, List<Ink> group)
        {
            bool road = group[0].Class == 4;
            for (int pass = 0; pass < 2; pass++)
            {
                int4 box = PanoramaRules.InkBoxEmpty;
                foreach (Ink l in group)
                {
                    var f = new FloatBuf { A = l.P };
                    if (road)
                        PanoramaRules.InkCover(ref mask, Width, h, ref f, 0, l.N, 0f, pass == 0 ? PanoramaPasses.RoadCasingAlpha : PanoramaPasses.RoadAlpha,
                            pass == 0 ? 2f * kl : 0f, 0f, 0f, ref box);
                    else if (pass == 0)
                        PanoramaRules.InkCover(ref mask, Width, h, ref f, 0, l.N, PanoramaPasses.TrailHaloAlpha, PanoramaPasses.TrailHaloForestAlpha, 2f * kl, 0f, 0f, ref box);
                    else
                        PanoramaRules.InkCover(ref mask, Width, h, ref f, 0, l.N, PanoramaPasses.TrailInkAlpha, PanoramaPasses.TrailInkAlpha, 0f,
                            l.Dashed ? PanoramaPasses.TrailDashOnKl * kl : 0f, l.Dashed ? PanoramaPasses.TrailDashPeriodKl * kl : 0f, ref box);
                }
                float3 c = road ? (pass == 0 ? PanoramaPasses.RoadCasing : PanoramaPasses.RoadInk) : pass == 0 ? PanoramaPasses.TrailHalo : PanoramaPasses.TrailInk(group[0].Class);
                PanoramaRules.InkBlend(ref img, ref mask, Width, h, box, c);
            }
        }

        /// <summary>The drawn stretches of a line: runs of points with k at least <paramref name="kMin"/> (hidden points: k below 0).</summary>
        private static IEnumerable<List<float2>> Stretches(Ink l, float kMin)
        {
            var cur = new List<float2>();
            for (int i = 0; i < l.N; i++)
            {
                float k = l.P[i * PanoramaRules.InkStride + 2];
                if (k >= kMin && k >= 0f)
                {
                    cur.Add(new float2(l.P[i * PanoramaRules.InkStride], l.P[i * PanoramaRules.InkStride + 1]));
                    continue;
                }
                if (cur.Count >= 2)
                    yield return cur;
                cur = new List<float2>();
            }
            if (cur.Count >= 2)
                yield return cur;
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

        /// <summary>Lobes shorter than FlipPx between two changes of the turn's side (2 px arms, turns from TurnDeg).</summary>
        private static int Wiggles(List<float2> s)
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
            int n = 0;
            for (int m = 1; m + 1 < lobes.Count; m++)
            {
                float f0 = 0.5f * (lobes[m - 1].y + lobes[m].x), f1 = 0.5f * (lobes[m].y + lobes[m + 1].x);
                if (f1 - f0 < FlipPx)
                    n++;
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
