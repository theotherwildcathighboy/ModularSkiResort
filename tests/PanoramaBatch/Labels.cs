// The label layer, as the real craft does it: a separate graphic layer over the painting (research section 1.2). Here an SVG over the
// PNG (name plates with the rating symbol, lift names), composed to a preview PNG by a headless browser when one is found. In P2 the hub's
// own SVG layer and label placer (T337 placeLabels) take this job; this layer only shows where the anchors land in the panorama frame.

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
        private struct Rect
        {
            public float X0, Y0, X1, Y1;
            public bool Hits(Rect o) => X0 < o.X1 && o.X0 < X1 && Y0 < o.Y1 && o.Y0 < Y1;
        }

        private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static string F(float v) => v.ToString("F1", CultureInfo.InvariantCulture);

        /// <summary>The rating symbol (NA signage: green circle, blue square, black diamond, double black diamond) at (x, y), size s.</summary>
        private static string Symbol(int band, float x, float y, float s)
        {
            switch (band)
            {
                case 1:
                    return $"<circle cx='{F(x)}' cy='{F(y)}' r='{F(s * 0.5f)}' fill='#1f9a4c'/>";
                case 2:
                    return $"<rect x='{F(x - s * 0.45f)}' y='{F(y - s * 0.45f)}' width='{F(s * 0.9f)}' height='{F(s * 0.9f)}' fill='#1f5fc8'/>";
                case 3:
                    return Diamond(x, y, s);
                default:
                    return Diamond(x - s * 0.38f, y, s * 0.85f) + Diamond(x + s * 0.38f, y, s * 0.85f);
            }
        }

        private static string Diamond(float x, float y, float s) =>
            $"<path d='M{F(x)},{F(y - s * 0.6f)} L{F(x + s * 0.48f)},{F(y)} L{F(x)},{F(y + s * 0.6f)} L{F(x - s * 0.48f)},{F(y)} Z' fill='#15151a'/>";

        public static string Svg(Prepared p, ViewResult r, string pngName)
        {
            PanoramaRules.View v = r.V;
            float k = v.Width / 1024f;
            float fs = 12.5f * math.max(k, 0.8f);
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            var placed = new List<Rect>();
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{v.Width}' height='{v.Height}' viewBox='0 0 {v.Width} {v.Height}'>");
            sb.Append($"<image href='{pngName}' x='0' y='0' width='{v.Width}' height='{v.Height}'/>");
            sb.Append("<style>text{font-family:'Segoe UI',Arial,sans-serif;}</style>");
            // keep-out: lift stations
            foreach (Station st in p.Stations)
            {
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, st.P.x, st.P.y, p.F.Height(st.P.x, st.P.y));
                placed.Add(new Rect { X0 = s.x - 10f * k, Y0 = s.y - 14f * k, X1 = s.x + 10f * k, Y1 = s.y + 4f * k });
            }
            // trails: longest first; the anchor = a visible spine point near 40 % of the way down, with visible neighbors
            var order = new List<int>();
            for (int t = 0; t < p.S.Trails.Count; t++)
                order.Add(t);
            order.Sort((a, b) => (p.TrailLenM[b] + (p.S.Trails[b].Loop ? 600f : 0f)).CompareTo(p.TrailLenM[a] + (p.S.Trails[a].Loop ? 600f : 0f)));
            foreach (int t in order)
            {
                TrailIn tr = p.S.Trails[t];
                var cands = new List<float3>();   // screen x, y, preference
                if (tr.Loop)
                {
                    float2 c = float2.zero;
                    foreach (float2 q in tr.Pts)
                        c += q;
                    c /= tr.Pts.Length;
                    float3 s = PanoramaRules.Project(ref ft, ref ct, v, c.x, c.y, p.F.Height(c.x, c.y));
                    if (Renderer.PointVisible(r, s))
                        cands.Add(new float3(s.x, s.y, 0f));
                }
                else
                {
                    int n = 40;
                    float total = 0f;
                    var cum = new float[tr.Pts.Length];
                    for (int i = 1; i < tr.Pts.Length; i++)
                        cum[i] = total += math.distance(tr.Pts[i - 1], tr.Pts[i]);
                    for (int j = 1; j < n; j++)
                    {
                        float at = total * j / n;
                        int seg = 1;
                        while (seg < tr.Pts.Length - 1 && cum[seg] < at)
                            seg++;
                        float u = (at - cum[seg - 1]) / math.max(cum[seg] - cum[seg - 1], 1e-3f);
                        float2 q = math.lerp(tr.Pts[seg - 1], tr.Pts[seg], u);
                        float3 s = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, p.F.Height(q.x, q.y));
                        if (Renderer.PointVisible(r, s))
                            cands.Add(new float3(s.x, s.y, math.abs(j / (float)n - 0.4f)));
                    }
                }
                cands.Sort((a, b) => a.z.CompareTo(b.z));
                float tw = (tr.Name.Length * 0.56f + 2.2f) * fs, th = fs * 1.55f;
                foreach (float3 c in cands)
                {
                    bool done = false;
                    foreach (float2 off in new[] { new float2(0f, -th * 0.9f), new float2(0f, th * 0.9f), new float2(tw * 0.6f, 0f), new float2(-tw * 0.6f, 0f) })
                    {
                        var rc = new Rect { X0 = c.x + off.x - tw * 0.5f, X1 = c.x + off.x + tw * 0.5f, Y0 = c.y + off.y - th * 0.5f, Y1 = c.y + off.y + th * 0.5f };
                        if (rc.X0 < 4 || rc.Y0 < 4 || rc.X1 > v.Width - 4 || rc.Y1 > v.Height - 4)
                            continue;
                        bool hit = false;
                        foreach (Rect o in placed)
                            hit |= o.Hits(rc);
                        if (hit)
                            continue;
                        placed.Add(rc);
                        sb.Append($"<line x1='{F(c.x)}' y1='{F(c.y)}' x2='{F(c.x + off.x * 0.55f)}' y2='{F(c.y + off.y * 0.55f)}' stroke='#22252c' stroke-width='{F(0.9f * k)}' opacity='0.6'/>");
                        sb.Append($"<rect x='{F(rc.X0)}' y='{F(rc.Y0)}' width='{F(tw)}' height='{F(th)}' rx='{F(3f * k)}' fill='#ffffff' fill-opacity='0.86' stroke='#2a2d36' stroke-opacity='0.25' stroke-width='{F(0.8f * k)}'/>");
                        sb.Append(Symbol(tr.Band, rc.X0 + fs * 0.85f, (rc.Y0 + rc.Y1) * 0.5f, fs * 0.82f));
                        sb.Append($"<text x='{F(rc.X0 + fs * 1.6f)}' y='{F((rc.Y0 + rc.Y1) * 0.5f + fs * 0.36f)}' font-size='{F(fs)}' font-weight='600' fill='#1d2029'>{Esc(tr.Name)}</text>");
                        done = true;
                        break;
                    }
                    if (done)
                        break;
                }
            }
            // lifts: the name beside the rope's visible middle
            for (int l = 0; l < p.S.Lifts.Count; l++)
            {
                LiftIn lift = p.S.Lifts[l];
                for (int j = 0; j < 9; j++)
                {
                    float u = 0.5f + (j % 2 == 0 ? 1f : -1f) * 0.06f * ((j + 1) / 2);
                    float2 q = math.lerp(lift.Base, lift.Top, u);
                    float3 s = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, p.F.Height(q.x, q.y) + 13f);
                    if (!Renderer.PointVisible(r, s))
                        continue;
                    float tw = lift.Name.Length * 0.52f * fs * 0.9f, th = fs * 1.2f;
                    var rc = new Rect { X0 = s.x + 6f * k, X1 = s.x + 6f * k + tw, Y0 = s.y - th * 0.5f, Y1 = s.y + th * 0.5f };
                    bool hit = false;
                    foreach (Rect o in placed)
                        hit |= o.Hits(rc);
                    if (hit || rc.X1 > v.Width - 4)
                        continue;
                    placed.Add(rc);
                    sb.Append($"<text x='{F(rc.X0)}' y='{F(s.y + fs * 0.32f)}' font-size='{F(fs * 0.9f)}' font-style='italic' font-weight='600' fill='#23262e' stroke='#ffffff' stroke-width='{F(2.6f * k)}' stroke-opacity='0.85' paint-order='stroke'>{Esc(lift.Name)}</text>");
                    break;
                }
            }
            sb.Append("</svg>");
            return sb.ToString();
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
