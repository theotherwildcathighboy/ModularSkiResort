// MountainGate.cs - PB-mountain: the hub's painted mountain (PanoramaSystem.Mountain): 880 x 480, no names, the foot of the picture free for
// the hub's words. Every station and rope point lies inside the picture and above the foot, the ropes the hub hangs its chairs on have both ends,
// and a picture without a free foot keeps every pixel. A flat hill of 40 m paints too.
// `--mountain` paints the scene of --scene (or the invented scenes) into --out; with `--harness DIR` also mountain-TAG.png and .js for the hub's harness.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    using Printer = PrintWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>;

    internal static partial class Poster
    {
        private const int MountainW = 880, MountainH = 480;   // PanoramaSystem.MountainW, MountainH

        /// <summary>The picture as the game paints it: the scan in its own shape, the painting, the lines without names.</summary>
        private static HItems<uint> PaintMountain(Scene s, out PanoramaState st, out float[] lines, out float[] places)
        {
            var wk = Parity.Work(s);
            Parity.Print = true;
            Parity.Bottom = PrintRules.MountainBottom;
            Parity.Sky = PrintRules.MountainSky;
            st = Parity.Run(ref wk, float.NaN, MountainW, MountainH, 1);
            Parity.Print = false;
            Parity.Bottom = 0f;
            Parity.Sky = 0f;
            var canvas = HItems<uint>.New();
            canvas.Resize(MountainW * MountainH);
            for (int i = 0; i < MountainW * MountainH; i++)
                canvas.Set(i, TrailMapRules.PackRgba(wk.Img.Get(i)));
            var ps = new PrintScene { Area = "", RoadNames = new string[0], W = MountainW, H = MountainH, Share = PrintRules.PosterShare, AzDeg = st.V.AzDeg, Lines = Arr(wk.OvLines), Spots = Arr(wk.OvSpots) };
            foreach (TrailIn t in s.Trails)
                ps.Trails.Add(new PrintScene.Trail { Name = "", Number = "", Shape = PosterRules.MarkShape(t.Band, 0, false), Color = PosterRules.MarkColor(t.Band, 0, false), Ink = PanoramaPasses.TrailInkOf(t.Band, 0, false), Loop = t.Loop, Pale = t.Pale });
            foreach (LiftIn l in s.Lifts)
                ps.Lifts.Add(new PrintScene.Lift { Name = "", Base = l.Base, Top = l.Top, Shows = l.Shows });
            ps.Build(new List<(int Kind, float2 At, float M, string Name)>(), new List<float4>());
            HFloats marks = HFloats.New();
            foreach (float v in ps.Marks)
                marks.Add(v);
            var print = new Printer
            {
                Font = HItems<byte>.New(), Text = HItems<int>.New(), Str = HItems<int>.New(), Lines = wk.OvLines, Marks = marks, Points = HFloats.New(), Reserved = HFloats.New(), Ground = wk.OvGround,
                TrailSlot = 0, LiftSlot = ps.LiftSlot, NumSlot = ps.NumSlot, W = MountainW, H = MountainH, L = PrintRules.MountainStyle(MountainH), Names = 0,
                Poly = HFloats.New(), Recs = HFloats.New(), Raw = HFloats.New(), Mask = HFloats.New(), Segs = HFloats.New(), Pts = HFloats.New(), Cov = HFloats.New(), Hal = HFloats.New(),
                Boxes = HFloats.New(), Best = HFloats.New(), Order = HFloats.New(), House = HFloats.New(), Dots = HFloats.New(), Tmp = HFloats.New(), Canvas = canvas, OutBoxes = HFloats.New(), OutNames = HFloats.New(),
            };
            print.Run();
            lines = Arr(wk.OvLines);
            places = Arr(wk.OvPlaces);
            return print.Canvas;
        }

        public static void Mountain(Scene s, string tag, string outDir, string harnessDir, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-mountain";
            InkGate.ApplyScheme(s, false);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            HItems<uint> canvas = PaintMountain(s, out PanoramaState st, out float[] lines, out float[] places);
            long ms = watch.ElapsedMilliseconds;
            var lifts = new List<object>();
            int seen = 0, ends = 0, off = 0, low = 0;
            float worst = 0f;
            for (int at = 0; at + 2 < lines.Length; at += 3 + 3 * (int)lines[at + 2])
            {
                int n = (int)lines[at + 2], index = (int)lines[at + 1];
                if ((int)lines[at] != PanoramaPasses.LineLift)
                    continue;
                var pts = new List<int>();
                for (int k = 0; k < n; k++)
                {
                    float x = lines[at + 3 + 3 * k], y = lines[at + 4 + 3 * k];
                    bool vis = ((int)lines[at + 5 + 3 * k] & PanoramaPasses.FlagVisible) != 0, inside = x >= 0f && y >= 0f && x <= 1000f && y <= 1000f;
                    off += inside ? 0 : 1;
                    worst = math.max(worst, y);
                    low += y > 1000f * PrintRules.MountainBottom + 25f ? 1 : 0;
                    if (k == 0 || k == n - 1)
                    {
                        ends++;
                        seen += vis && inside ? 1 : 0;
                    }
                    pts.AddRange(new[] { (int)math.round(x * 10f), (int)math.round(y * 10f), vis && inside ? 1 : 0 });
                }
                lifts.Add(new { entity = new { index = 301 + index, version = 1 }, top = new { index = 401 + index, version = 1 }, pts });
            }
            info($"{W} {tag}: {s.Trails.Count} trails, {lifts.Count} lifts, az {st.V.AzDeg:F0}, scale {st.V.Scale:F3} px/m, {seen} of {ends} lift ends seen, lowest rope point at {worst / 10f:F0} % of the height, painted in {ms} ms");
            check(lifts.Count == s.Lifts.Count(l => l.Shows != PanoramaParts.LiftPale), W, $"{tag}: a rope for every lift ({lifts.Count} of {s.Lifts.Count})");
            check(off == 0, W, $"{tag}: every rope point is inside the picture ({off} outside)");
            check(low == 0, W, $"{tag}: no rope point under the words ({low} below {100f * PrintRules.MountainBottom + 2.5f:F0} %, lowest {worst / 10f:F1} %)");
            byte[] rgb = Rgb(canvas, MountainW * MountainH);
            if (outDir != null)
                File.WriteAllBytes(Path.Combine(outDir, $"mountain-{tag}.png"), Png.EncodeRgb(rgb, MountainW, MountainH));
            if (harnessDir == null)
                return;
            var lodges = new List<int>();
            for (int at = 0; at + PanoramaPlaces.OvStride <= places.Length; at += PanoramaPlaces.OvStride)
                if ((int)places[at] == PanoramaPlaces.KindResort && places[at + 5] > 0.5f)
                    lodges.AddRange(new[] { (int)math.round(places[at + 1] * 10f), (int)math.round(places[at + 2] * 10f) });
            File.WriteAllBytes(Path.Combine(harnessDir, $"mountain-{tag}.png"), Png.EncodeRgb(rgb, MountainW, MountainH));
            File.WriteAllText(Path.Combine(harnessDir, $"mountain-{tag}.js"), "// Generated by tests/PanoramaBatch --mountain --harness (do not edit).\nwindow.SkiMountain = window.SkiMountain || {};\n" +
                $"window.SkiMountain[\"{tag}\"] = {System.Text.Json.JsonSerializer.Serialize(new { url = $"/harness/mountain-{tag}.png", lifts, lodges })};\n");
        }

        /// <summary>The five invented scenes: Ash Flat, the ridge with a back side, the large resort, a hill of 40 m and a bank of 10 m.</summary>
        public static void Mountains(string fixtures, string outDir, string harnessDir, Action<bool, string, string> check, Action<string> info)
        {
            Fixture.Write(Path.Combine(fixtures, "fixture-ashflat"));
            BackFixtures.WriteAll(fixtures);
            foreach (string name in new[] { "ashflat", "backbowl", "large", "hill", "flat" })
            {
                Scene s = Scene.Load(Path.Combine(fixtures, "fixture-" + name));
                if (name == "ashflat")
                {
                    // a picture without a free foot: Bottom 0 is the share of before
                    var wk = Parity.Work(s);
                    PanoramaState st = Parity.Run(ref wk, 0f, 320, 200);
                    check(st.Bottom == 0f && PanoramaPasses.BottomShareOf(in st) == PanoramaPasses.BottomShareOf(st.RoadBand), "PB-mountain", "a map's picture ends where it did");
                }
                Mountain(s, name, outDir, harnessDir, check, info);
            }
        }
    }
}
