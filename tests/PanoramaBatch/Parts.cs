// Parts.cs - the part views of a resort whose sides face different ways (PanoramaParts.cs, PanoramaFraming.cs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class Parts
    {
        public static ViewResult Best(Prepared p)
        {
            ViewResult best = null;
            foreach (ViewResult r in Renderer.ScanAzimuths(p, 256, 256, 24))
                if (best == null || r.Score > best.Score)
                    best = r;
            return best;
        }

        private static void Look(Prepared prep, string name, float az, int w, int h, string outDir, Action<string> info)
        {
            ViewResult r = Renderer.Render(prep, az, w, h);
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            info($"{name}: az {r.V.AzDeg:F0}, {w} x {h}, scale {r.V.Scale:F3} px/m, visible {r.VisibleShare * 100f:F1} %, cells {Renderer.CellsOf(prep, r)}, sky {r.SkyShare * 100f:F1} %, " +
                 $"content top {r.ContentTopShare * 100f:F1} %, hidden lift ends {r.HiddenLiftEnds}, pitch x {r.PhiMul:F2}, keep up {r.V.KeepU:F2} left {r.V.KeepL0:F2} right {r.V.KeepL1:F2}, front drop {r.V.FrontDrop:F0} m, far {r.V.KFar:F2}");
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), Png.EncodeRgb(Renderer.ToRgb(r.Img), w, h));
        }

        internal sealed class Split
        {
            public int Count;
            public int[] Trail, LiftBase, LiftTop;
            public float[] Own, NameRows;
            public string[] Names;
            public float Gain;
            public double Ms;
        }

        /// <summary>The English part names as the hub would show them.</summary>
        public static string NameText(PartName n, int number)
        {
            if (n == PartName.Empty)
                return "Area " + number;
            string s = n == PartName.Main ? "Main base" : n == PartName.Upper ? "Upper mountain" : n == PartName.Summit ? "Summit" : n + " side";
            return number > 1 ? s + " " + number : s;
        }

        /// <summary>PanoramaParts.OrderAndName over a split that is not the automatic one: <paramref name="own"/> renumbered, the names returned.</summary>
        public static float[] NameAgain(Scene s, float[] own, int parts)
        {
            Field f = s.Field();
            Lists(s, out HItems<float2> pts, out HItems<PanoTrail> trails, out HItems<PanoLift> lifts);
            var b = new PanoramaParts.Buffers<HFloats> { Own = HFloats.New(), Tmp = HFloats.New() };
            foreach (float v in own)
                b.Own.Add(v);
            HFloats names = HFloats.New();
            PanoramaParts.OrderAndName(ref f, ref pts, ref trails, ref lifts, ref b, parts, ref names);
            for (int i = 0; i < own.Length; i++)
                own[i] = b.Own.Get(i);
            return Enumerable.Range(0, names.Count).Select(names.Get).ToArray();
        }

        private static void Lists(Scene s, out HItems<float2> pts, out HItems<PanoTrail> trails, out HItems<PanoLift> lifts)
        {
            pts = HItems<float2>.New();
            trails = HItems<PanoTrail>.New();
            lifts = HItems<PanoLift>.New();
            foreach (TrailIn t in s.Trails)
            {
                trails.Add(new PanoTrail { First = pts.Count, Count = t.Pts.Length, Loop = t.Loop ? 1 : 0, Kind = t.Kind, Band = t.Band, WidthM = t.WidthM });
                foreach (float2 q in t.Pts)
                    pts.Add(q);
            }
            foreach (LiftIn l in s.Lifts)
                lifts.Add(new PanoLift { Base = l.Base, Top = l.Top });
        }

        /// <summary>PanoramaParts.Split over a scene; <paramref name="kept"/>: the earlier split's Own array (-1 = new), or null.</summary>
        public static Split Of(Scene s, float[] kept = null)
        {
            Field f = s.Field();
            Lists(s, out HItems<float2> pts, out HItems<PanoTrail> trails, out HItems<PanoLift> lifts);
            var b = new PanoramaParts.Buffers<HFloats> { Own = HFloats.New(), Elem = HFloats.New(), Weight = HFloats.New(), Link = HFloats.New(), Loss = HFloats.New(), Group = HFloats.New(), Tmp = HFloats.New() };
            if (kept != null)
                foreach (float v in kept)
                    b.Own.Add(v);
            var sw = Stopwatch.StartNew();
            var r = new Split { Count = PanoramaParts.Split(ref f, ref pts, ref trails, ref lifts, ref b, kept != null, out float gain) };
            HFloats names = HFloats.New();
            PanoramaParts.OrderAndName(ref f, ref pts, ref trails, ref lifts, ref b, r.Count, ref names);
            r.Ms = sw.Elapsed.TotalMilliseconds;
            r.Names = Enumerable.Range(0, r.Count).Select(k => NameText((PartName)(int)names.Get(k * PanoramaParts.NameStride), (int)names.Get(k * PanoramaParts.NameStride + 1))).ToArray();
            r.NameRows = Enumerable.Range(0, names.Count).Select(names.Get).ToArray();
            r.Own = Enumerable.Range(0, b.Own.Count).Select(k => b.Own.Get(k)).ToArray();
            r.Gain = gain;
            int nt = s.Trails.Count;
            r.Trail = Enumerable.Range(0, nt).Select(i => (int)b.Own.Get(i)).ToArray();
            r.LiftBase = Enumerable.Range(0, s.Lifts.Count).Select(l => (int)b.Own.Get(nt + 2 * l)).ToArray();
            r.LiftTop = Enumerable.Range(0, s.Lifts.Count).Select(l => (int)b.Own.Get(nt + 2 * l + 1)).ToArray();
            return r;
        }

        public static void Describe(Scene s, Split p, Action<string> info)
        {
            info($"parts: {p.Count}, gain {p.Gain * 100f:F1} %, {p.Ms:F1} ms");
            for (int k = 0; k < p.Count; k++)
                info($"  part {k} \"{p.Names[k]}\": lifts {string.Join(", ", Enumerable.Range(0, s.Lifts.Count).Where(l => p.LiftBase[l] == k || p.LiftTop[l] == k).Select(l => s.Lifts[l].Name + (p.LiftBase[l] == p.LiftTop[l] ? "" : p.LiftBase[l] == k ? " (base)" : " (top)")))}" +
                     $" | trails {string.Join(", ", Enumerable.Range(0, s.Trails.Count).Where(t => p.Trail[t] == k).Select(t => s.Trails[t].Name))}");
        }

        /// <summary>The whole mountain and every part as the hub would show them: parts-TAG-K.png (1024 px) and parts-TAG.json (each view's
        /// name and overlay), for harness/mockups/panorama-parts.js. Into the harness's git-ignored dumps folder.</summary>
        public static void Harness(Scene scene, string tag, string dir, Action<string> info)
        {
            Directory.CreateDirectory(dir);
            Split split = Of(scene);
            var js = new StringBuilder("{ \"trails\": " + scene.Trails.Count + ", \"lifts\": " + scene.Lifts.Count + ", \"views\": [\n");
            for (int k = -1; k < (split.Count > 1 ? split.Count : 0); k++)
            {
                Scene s = k < 0 ? scene : scene.PartOf(k, split.Trail, split.LiftBase, split.LiftTop);
                var wk = Parity.Work(s);
                AreaPoints ap = AreaPoints.Of(scene);
                const int px = 1024;
                var sw = Stopwatch.StartNew();
                PanoramaState st = Parity.Run(ref wk, float.NaN, px, px, 1, ap.Summit, ap.Base, ap.Low, ap.PeakA, ap.PeakB);
                info($"harness view {k + 1}: az {st.AzDeg:F0}, scale {st.V.Scale:F3} px/m, {sw.Elapsed.TotalMilliseconds:F0} ms one thread, {Poster.WorkBytes(wk) / 1048576f:F0} MB");
                var img = new float[3 * px * px];
                for (int i = 0; i < img.Length; i++)
                    img[i] = wk.Img.Get(i / 3)[i % 3];
                File.WriteAllBytes(Path.Combine(dir, $"parts-{tag}-{k + 1}.png"), Png.EncodeRgb(Renderer.ToRgb(img), px, px));
                js.Append(k < 0 ? "" : ",\n").Append($"{{ \"name\": \"{(k < 0 ? "Whole mountain" : split.Names[k])}\", \"image\": \"parts-{tag}-{k + 1}.png\",\n");
                Program.OverlayJson(js, wk, st, s, s.Trails.Count);
                js.Append("}");
            }
            File.WriteAllText(Path.Combine(dir, $"parts-{tag}.json"), js.Append("\n] }\n").ToString());
            info($"harness: parts-{tag}.json with {(split.Count > 1 ? split.Count : 0) + 1} views in {dir}");
        }

        public static void Pictures(Scene scene, string tag, string outDir, Action<bool, string, string> check, Action<string> info)
        {
            Prepared prep = Prepared.Of(scene);
            Describe(scene, Of(scene), info);
            List<ViewResult> scan = Renderer.ScanAzimuths(prep, 256, 256, 24);
            ViewResult best = scan[0];
            foreach (ViewResult r in scan)
            {
                info($"  {r.V.AzDeg,5:F0} | {r.Score,6:F1} | {r.VisibleShare * 100f,5:F1} | {r.VisibleWeighted,6:F1} | {r.HiddenLiftEnds} | cells {r.Cells} spread {r.Cells / (prep.TrailLenM.Sum() * r.V.Scale * 64f / r.V.Width):F2} | x4 scale {r.V.Scale * 4f:F3} | keep {r.V.KeepU:F2} {r.V.KeepL0:F2} {r.V.KeepL1:F2} | drop {r.V.FrontDrop:F0}");
                if (r.Score > best.Score)
                    best = r;
            }
            Split split = Of(scene);
            for (int k = 0; split.Count > 1 && k < split.Count; k++)
            {
                Prepared pp = Prepared.Of(scene.PartOf(k, split.Trail, split.LiftBase, split.LiftTop));
                List<ViewResult> ps = Renderer.ScanAzimuths(pp, 256, 256, 24);
                ViewResult pb = ps[0];
                foreach (ViewResult r in ps)
                    if (r.Score > pb.Score)
                        pb = r;
                var wk = Parity.Work(pp.S);
                float port = Parity.Run(ref wk, float.NaN, 256, 256).AzDeg, at = ps[(int)math.round(port / 15f) % 24].Score;
                check(at >= pb.Score * 0.99f, "PB-az", $"{tag} \"{split.Names[k]}\": the game's scan picks the host's view (game {port:F0} deg scored {at:F1}, host {pb.V.AzDeg:F0} deg scored {pb.Score:F1})");
                info($"  scan: {string.Join(" ", ps.Select(r => $"{r.V.AzDeg:F0}:{r.Score:F0}"))}; game {port:F0}");
                Look(pp, $"part{k}-{tag}-1024", pb.V.AzDeg, 1024, 1024, outDir, info);
                Look(pp, $"part{k}-{tag}-wide", pb.V.AzDeg, 1600, 820, outDir, info);
            }
            Look(prep, $"whole-{tag}-1024", best.V.AzDeg, 1024, 1024, outDir, info);
            Look(prep, $"whole-{tag}-wide", best.V.AzDeg, 1600, 820, outDir, info);
        }
    }
}
