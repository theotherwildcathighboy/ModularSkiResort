// MountainGate.cs - PB-mountain: the hub's painted mountain (PanoramaSystem.Mountain): 880 x 480, no names, the foot of the picture free for
// the hub's words. Every station and rope point lies inside the picture and above the foot, the ropes the hub hangs its chairs on have both ends,
// and a picture without a free foot keeps every pixel. A flat hill of 40 m paints too. With a snow line each pixel is the winter's or the summer's
// (no pale half snow), and MountainGroundRules finds the line, keeps it against small changes and knows the season's leaves.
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
                ps.Trails.Add(new PrintScene.Trail { Name = "", Number = "", Shape = PosterRules.MarkShape(t.Band, 0, false), Color = PosterRules.MarkColor(t.Band, 0, false), Ink = PanoramaPasses.TrailInkOf(t.Band, 0, false), Loop = t.Loop, Pale = t.Pale, Dry = Parity.Bare >= 1f && !(Parity.SnowTrails && ps.Trails.Count % 2 == 0) });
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
            GroundRules(check);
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
                if (Parity.Bare == 0f && name != "ashflat" && name != "large")
                    SnowLine(s, name, name == "hill" || name == "flat", check, info);
            }
        }

        /// <summary>The same view in winter, in summer and with the line at half height.</summary>
        private static void SnowLine(Scene s, string tag, bool flat, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-mountain";
            var pics = new HItems<uint>[3];
            var views = new PanoramaState[3];
            for (int i = 0; i < 3; i++)
            {
                Parity.Bare = 0.5f * i;
                pics[i] = PaintMountain(s, out views[i], out _, out _);
            }
            Parity.Bare = 0f;
            int n = MountainW * MountainH, winter = 0, summer = 0, pale = 0;
            for (int i = 0; i < n; i++)
            {
                int w = Far(pics[1].Get(i), pics[0].Get(i)), g = Far(pics[1].Get(i), pics[2].Get(i));
                if (Far(pics[0].Get(i), pics[2].Get(i)) <= 24)
                    continue;
                winter += w <= 24 && w <= g ? 1 : 0;
                summer += g <= 24 && g < w ? 1 : 0;
                pale += w > 24 && g > 24 ? 1 : 0;
            }
            int all = math.max(1, winter + summer + pale);
            info($"{W} {tag}: with the line at half height {100f * winter / all:F1} % as in winter, {100f * summer / all:F1} % as in summer, {100f * pale / all:F1} % neither");
            check(views[0].V.Scale == views[2].V.Scale && views[0].V.AzDeg == views[2].V.AzDeg, W, $"{tag}: summer and winter share the view");
            check(all > n / 10, W, $"{tag}: summer is not winter ({100f * all / n:F0} % of the picture differs)");
            check(pale < 0.08f * all, W, $"{tag}: a clear snow line, no pale half snow ({100f * pale / all:F1} % is neither)");
            check(views[0].Flat > 0.5f == flat, W, $"{tag}: {(flat ? "a low hill gets the flat view with sky" : "a real mountain is seen from close")}");
        }

        /// <summary>The largest difference of a color channel.</summary>
        private static int Far(uint a, uint b)
        {
            int d = 0;
            for (int k = 0; k < 24; k += 8)
                d = math.max(d, math.abs((int)(a >> k & 255) - (int)(b >> k & 255)));
            return d;
        }

        private static void GroundRules(Action<bool, string, string> check)
        {
            const string W = "PB-mountain";
            List<float2> Area(float from, float to, float line)
            {
                var l = new List<float2>();
                for (int i = 0; i < 196; i++)
                {
                    float h = math.lerp(from, to, i / 195f);
                    l.Add(new float2(h, h >= line ? 1f : 0f));
                }
                return l;
            }
            int Step(List<float2> l, int had) => MountainGroundRules.StepOf(l, had, out _, out _);
            check(Step(Area(300f, 1100f, 0f), -1) == 0 && Step(Area(300f, 1100f, 9999f), -1) == MountainGroundRules.Steps, W, "all white is step 0, all bare the last one");
            int half = MountainGroundRules.StepOf(Area(300f, 1100f, 700f), -1, out float lo, out float hi);
            check(half == 4 && math.abs(MountainGroundRules.LineM(half, lo, hi) - 700f) < 0.5f, W, "the line lies where the snow starts");
            check(Step(Area(300f, 1100f, 730f), 4) == 4 && Step(Area(300f, 1100f, 900f), 4) == 6, W, "a small change keeps the picture, a large one paints a new one");
            check(Step(Area(300f, 360f, 320f), 4) == 0 && Step(Area(300f, 360f, 350f), -1) == MountainGroundRules.Steps, W, "low ground has no line: white or bare by its greater part");
            check(Step(new List<float2>(), 3) == 3, W, "without samples the last step stays");
            float start = 11f / 12f, end = 14f / 12f;
            int[] leaf = { 0, 3, 5, 6, 8, 9, 10, 11 };
            check(string.Join(",", leaf.Select(m => MountainGroundRules.LeafOf((m + 0.5f) / 12f, start, end))) == "2,0,0,0,0,1,1,2", W,
                  "bare twigs in January and December, green from April to September, fall colors in October and November");
            check(MountainGroundRules.TrailSnowy(8, false) && MountainGroundRules.TrailSnowy(5, true) && !MountainGroundRules.TrailSnowy(5, false) && !MountainGroundRules.TrailSnowy(3, true) && MountainGroundRules.TrailSnowy(-1, true), W,
                  "a trail keeps its snow until little is left, and stays as it was without a measurement");
        }
    }
}
