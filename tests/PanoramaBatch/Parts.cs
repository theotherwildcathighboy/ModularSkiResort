// Parts.cs - the part views of a resort whose sides face different ways (PanoramaParts.cs, PanoramaFraming.cs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
            public float[] Own;
            public string[] Names;
            public float Gain;
            public double Ms;
        }

        /// <summary>The English part names as the hub would show them.</summary>
        public static string NameText(PartName n, int number)
        {
            string s = n == PartName.Main ? "Main base" : n == PartName.Upper ? "Upper mountain" : n == PartName.Summit ? "Summit" : n + " side";
            return number > 1 ? s + " " + number : s;
        }

        /// <summary>PanoramaParts.Split over a scene; <paramref name="kept"/>: the earlier split's Own array (-1 = new), or null.</summary>
        public static Split Of(Scene s, float[] kept = null)
        {
            Field f = s.Field();
            HItems<float2> pts = HItems<float2>.New();
            HItems<PanoTrail> trails = HItems<PanoTrail>.New();
            HItems<PanoLift> lifts = HItems<PanoLift>.New();
            foreach (TrailIn t in s.Trails)
            {
                trails.Add(new PanoTrail { First = pts.Count, Count = t.Pts.Length, Loop = t.Loop ? 1 : 0, Kind = t.Kind, Band = t.Band, WidthM = t.WidthM });
                foreach (float2 q in t.Pts)
                    pts.Add(q);
            }
            foreach (LiftIn l in s.Lifts)
                lifts.Add(new PanoLift { Base = l.Base, Top = l.Top });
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

        public static void Pictures(Scene scene, string tag, string outDir, Action<bool, string, string> check, Action<string> info)
        {
            Prepared prep = Prepared.Of(scene);
            Describe(scene, Of(scene), info);
            if (Environment.GetEnvironmentVariable("PT_SPLIT") != null)
                return;
            List<ViewResult> scan = Renderer.ScanAzimuths(prep, 256, 256, 24);
            ViewResult best = scan[0];
            foreach (ViewResult r in scan)
            {
                info($"  {r.V.AzDeg,5:F0} | {r.Score,6:F1} | {r.VisibleShare * 100f,5:F1} | {r.VisibleWeighted,6:F1} | {r.HiddenLiftEnds} | cells {r.Cells} | x4 scale {r.V.Scale * 4f:F3} | keep {r.V.KeepU:F2} {r.V.KeepL0:F2} {r.V.KeepL1:F2} | drop {r.V.FrontDrop:F0}");
                if (r.Score > best.Score)
                    best = r;
            }
            if (Environment.GetEnvironmentVariable("PT_AZ") is string azs)
            {
                foreach (string a in azs.Split(','))
                {
                    Look(prep, $"whole-{tag}-{a}", float.Parse(a), 1024, 1024, outDir, info);
                    Look(prep, $"whole-{tag}-{a}-wide", float.Parse(a), 1600, 820, outDir, info);
                }
                return;
            }
            Split split = Of(scene);
            for (int k = 0; split.Count > 1 && k < split.Count; k++)
            {
                Prepared pp = Prepared.Of(scene.PartOf(k, split.Trail, split.LiftBase, split.LiftTop));
                ViewResult pb = null;
                foreach (ViewResult r in Renderer.ScanAzimuths(pp, 256, 256, 24))
                    if (pb == null || r.Score > pb.Score)
                        pb = r;
                if (Environment.GetEnvironmentVariable("PT_PAZ") is string paz)
                {
                    Look(pp, $"part{k}-{tag}-at{paz}", float.Parse(paz), 1024, 1024, outDir, info);
                    continue;
                }
                Look(pp, $"part{k}-{tag}-1024", pb.V.AzDeg, 1024, 1024, outDir, info);
                Look(pp, $"part{k}-{tag}-wide", pb.V.AzDeg, 1600, 820, outDir, info);
            }
            Look(prep, $"whole-{tag}-1024", best.V.AzDeg, 1024, 1024, outDir, info);
            Look(prep, $"whole-{tag}-wide", best.V.AzDeg, 1600, 820, outDir, info);
        }
    }
}
