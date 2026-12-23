// PartsPoster.cs - the 4096 x 2560 poster of a resort in parts: the whole mountain on the left with its lift names and trail numbers, one
// smaller picture per part on the right with a heading and the trail names (PosterRules.PartLayoutOf, PanoramaParts).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static partial class Poster
    {
        private sealed class Lettered
        {
            public HItems<uint> Canvas;
            public int Placed, Dropped, Discs, Lost, LegendRows, RoadsPlaced;
            public double PaintMs, LetterMs;
            public long PaintBytes;
            public PanoramaState St;
        }

        /// <summary>One painting with its names. <paramref name="overview"/>: the whole mountain (lift names, trail numbers, elevations, road
        /// names, the title and the compass); else a part (names of its own trails and of the lifts it shows, nothing on the pale ones).</summary>
        private static Lettered Letter(Scene s, float az, int w, int h, bool overview, PosterRules.Facts fx, float4[] edges, HItems<byte> font, PosterRules.Lettering lt, bool eu, out bool cart)
        {
            var r = new Lettered();
            cart = false;
            var sw = Stopwatch.StartNew();
            var inks = s.Trails.Select(t => t.Ink).ToArray();
            InkGate.ApplyScheme(s, eu);
            var wk = Parity.Work(s);
            for (int i = 0; i < inks.Length; i++)
                s.Trails[i].Ink = inks[i];
            AreaPoints ap = AreaPoints.Of(s);
            r.St = overview ? Parity.Run(ref wk, az, w, h, 1, ap.Summit, ap.Base, ap.Low, ap.PeakA, ap.PeakB) : Parity.Run(ref wk, az, w, h);
            r.PaintMs = sw.Elapsed.TotalMilliseconds;
            r.PaintBytes = WorkBytes(wk);
            r.Canvas = HItems<uint>.New();
            r.Canvas.Resize(w * h);
            for (int i = 0; i < w * h; i++)
                r.Canvas.Set(i, TrailMapRules.PackRgba(wk.Img.Get(i)));
            sw.Restart();
            float[] hid = Arr(wk.OvHidden);
            var strings = new List<string>();
            for (int i = 0; i < s.Trails.Count; i++)
                strings.Add(!overview && !s.Trails[i].Pale && PosterRules.InsetNamesTrail(hid, i) ? TrailText(s, i) : "");
            int liftSlot = strings.Count;
            for (int l = 0; l < s.Lifts.Count; l++)
                strings.Add(s.Lifts[l].Shows != PanoramaParts.LiftPale && (overview || s.Lifts[l].Shows != PanoramaParts.LiftWhole || PosterRules.InsetNamesLift(hid, l)) ? s.Lifts[l].Name ?? "" : "");
            int numSlot = strings.Count;
            for (int i = 0; i < s.Trails.Count; i++)
                strings.Add(!s.Trails[i].Pale && (overview || PosterRules.InsetNamesTrail(hid, i)) ? NumberText(s, i) : "");
            int empty = PosterRules.AddString(strings, ""), summitSlot = empty, baseSlot = empty, roadSlot = empty, peakSlot = strings.Count, lowSlot = peakSlot + PanoramaPasses.PeakSlots;
            for (int i = 0; i <= PanoramaPasses.PeakSlots; i++)
                strings.Add("");
            var cmd = new List<float>();
            var reserved = new List<float>();
            int[] bases = FontBases();
            bool hand = bases.Length > 4 && bases[4] >= 0;
            if (overview)
            {
                foreach (float4 e in edges)
                    reserved.AddRange(new[] { e.x, e.y, e.z, e.w });
                for (int i = 0, peaks = 0; i + 4 < wk.OvSpots.Count; i += 5)
                {
                    int k = (int)wk.OvSpots.Get(i);
                    if (k == PanoramaPasses.SpotSummit)
                        summitSlot = PosterRules.AddString(strings, "Summit " + (fx.StatValue[0] = Height(wk.OvSpots.Get(i + 3))));
                    else if (k == PanoramaPasses.SpotBase)
                        baseSlot = PosterRules.AddString(strings, "Base " + (fx.StatValue[1] = Height(wk.OvSpots.Get(i + 3))));
                    else if (k == PanoramaPasses.SpotPeak && wk.OvSpots.Get(i + 4) > 0.5f && peaks < PanoramaPasses.PeakSlots)
                        strings[peakSlot + peaks++] = Height(wk.OvSpots.Get(i + 3));
                    else if (k == PanoramaPasses.SpotLow && wk.OvSpots.Get(i + 4) > 0.5f)
                        strings[lowSlot] = Height(wk.OvSpots.Get(i + 3));
                }
                roadSlot = strings.Count;
                foreach (string rn in s.RoadNames)
                    strings.Add(PosterRules.RoadText(rn, hand));
                float4 comp = PosterRules.Compass(cmd, strings, "N", w, r.St.V.AzDeg, lt.CompassPx);
                reserved.AddRange(new[] { comp.x, comp.y, comp.z, comp.w });
                var size = new PosterRules.Size { W = w, PaintH = h, H = h };
                cart = PosterRules.Cartouche(cmd, strings, !string.IsNullOrEmpty(fx.Area) ? fx.Area : "Ski area", "Trail map", fx.Season, w, h, HorizonOf(wk, r.St, size),
                    ResortOf(wk, r.St, size), Arr(wk.OvLines), Arr(wk.OvSpots), comp, out float4 cbox);
                if (cart)
                    reserved.AddRange(new[] { cbox.x, cbox.y, cbox.z, cbox.w });
            }
            var glyphs = HFloats.New();
            Pictos.Table(ref glyphs);
            var marks = HFloats.New();
            foreach (TrailIn t in s.Trails)
            {
                int cls = (int)DisplayUnits.EuClassOf(t.Band, t.GradePct);
                float3 c = PosterRules.MarkColor(t.Band, cls, eu);
                marks.Add(PosterRules.MarkShape(t.Band, cls, eu));
                marks.Add(c.x);
                marks.Add(c.y);
                marks.Add(c.z);
            }
            var pw = Writer(r.Canvas, w, h, h, strings, cmd, reserved, font, lt, glyphs);
            pw.Places = overview ? wk.OvPlaces : HFloats.New();
            pw.Marks = marks;
            pw.Lines = wk.OvLines;
            pw.Spots = overview ? wk.OvSpots : HFloats.New();
            pw.FontBase4 = overview && hand ? bases[4] : -1;
            pw.Labels = 1;
            pw.LiftSlot = liftSlot;
            pw.NumSlot = numSlot;
            pw.Numbers = s.Trails.Count;
            pw.SummitSlot = summitSlot;
            pw.BaseSlot = baseSlot;
            pw.PeakSlot = peakSlot;
            pw.LowSlot = lowSlot;
            pw.RoadSlot = roadSlot;
            pw.Run();
            r.Canvas = pw.Canvas;
            r.LetterMs = sw.Elapsed.TotalMilliseconds;
            r.Placed = pw.Out.Get(0);
            r.Dropped = pw.Out.Get(1);
            r.RoadsPlaced = pw.Out.Get(4);
            r.Discs = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutDiscs);
            r.LegendRows = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutLegend);
            r.Lost = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutLost);
            return r;
        }

        private static PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>> Writer(HItems<uint> canvas, int w, int h, int paintH, List<string> strings, List<float> cmd,
            List<float> reserved, HItems<byte> font, PosterRules.Lettering lt, HFloats glyphs)
        {
            PosterRules.Dress(cmd, Renderer.Look);
            int[] bases = FontBases();
            var text = HItems<int>.New();
            var str = HItems<int>.New();
            foreach (string sv in strings)
            {
                str.Add(text.Count);
                PosterRules.CodePoints(sv, ref text);
                str.Add(text.Count - str.Get(str.Count - 1));
            }
            HFloats List(List<float> a)
            {
                var f = HFloats.New();
                foreach (float v in a)
                    f.Add(v);
                return f;
            }
            return new PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>
            {
                Places = HFloats.New(), Glyphs = glyphs, Rows = HFloats.New(), RowScratch = HFloats.New(),
                Font = font, FontBase0 = bases[0], FontBase1 = bases[1], FontBase2 = bases[2], FontBase3 = bases[3], FontBase4 = -1, FontBase5 = bases[5],
                Text = text, Str = str, Cmd = List(cmd), Marks = HFloats.New(), Reserved = List(reserved), Lines = HFloats.New(), Spots = HFloats.New(),
                Segs = HFloats.New(), Pts = HFloats.New(), Cov = HFloats.New(), Hal = HFloats.New(), Discs = HFloats.New(), LiftSegs = HFloats.New(),
                Placed = HFloats.New(), Order = HFloats.New(), Wins = HFloats.New(), Canvas = canvas, Out = HItems<int>.New(), W = w, H = h, PaintH = paintH, L = lt,
            };
        }

        private static void Copy(HItems<uint> from, int w, int h, HItems<uint> to, int toW, int x0, int y0)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    to.Set((y0 + y) * toW + x0 + x, from.Get(y * w + x));
        }

        public static void PartsPoster(Scene scene, string tag, string outDir, Action<bool, string, string> check, Action<string> info, bool eu = false)
        {
            string dir = FontDir();
            if (dir == null || !LoadFonts(dir, out HItems<byte> font, out _))
            {
                info("SKIP parts poster: no game install found (the poster draws with the game's own fonts)");
                return;
            }
            Parts.Split split = Parts.Of(scene);
            if (split.Count < 2)
            {
                info($"parts poster {tag}: one part, the poster stays as it is");
                return;
            }
            s_Imperial = scene.Imperial;
            PosterRules.Facts fx = FactsOf(scene, Field.Of(scene.Main, scene.Back), out _, out _);
            PosterRules.Size size = PosterRules.SizeOf(PosterRules.SizePoster, 0, 0, true, PosterRules.BandHeight(fx));
            PosterRules.Lettering lt = PosterRules.LetteringOf(size.PaintH);
            int mainW = PosterRules.PartsMainW(size.W);
            var cmd = new List<float>();
            var edge = new List<float>();
            var strings = new List<string>();
            PosterRules.Neatline(cmd, edge, size);
            var edges = new List<float4>();
            for (int i = 0; i + 3 < edge.Count; i += 4)
                edges.Add(new float4(edge[i], edge[i + 1], edge[i + 2], edge[i + 3]));

            Lettered main = Letter(scene, GameAzimuth(scene), mainW, size.PaintH, true, fx, edges.ToArray(), font, lt, eu, out bool cart);
            var canvas = HItems<uint>.New();
            canvas.Resize(size.W * size.H);
            uint paper = TrailMapRules.PackRgba(Renderer.Look.Paper);
            for (int i = 0; i < size.W * size.H; i++)
                canvas.Set(i, paper);
            Copy(main.Canvas, mainW, size.PaintH, canvas, size.W, 0, 0);
            info($"parts poster {tag}: whole mountain {mainW} x {size.PaintH}, scale {main.St.V.Scale:F3} px/m, az {main.St.V.AzDeg:F0}, names {main.Placed} placed {main.Dropped} dropped, " +
                 $"number plates {main.Discs}, lost {main.Lost}, roads {main.RoadsPlaced}, cartouche {(cart ? "yes" : "no")}, paint {main.PaintMs:F0} ms, letter {main.LetterMs:F0} ms, {main.PaintBytes / 1048576f:F0} MB");
            int lost = main.Lost;
            int[] names = Enumerable.Range(0, split.Count).Select(k => split.Trail.Count(t => t == k) + Enumerable.Range(0, scene.Lifts.Count).Count(l => split.LiftBase[l] == k || split.LiftTop[l] == k)).ToArray();
            for (int k = 0; k < split.Count; k++)
            {
                PosterRules.InsetLayout lay = PosterRules.PartLayoutOf(size.W, size.PaintH, split.Count, k, names);
                Scene ps = scene.PartOf(k, split.Trail, split.LiftBase, split.LiftTop);
                Lettered p = Letter(ps, float.NaN, lay.PicW, lay.PicH, false, fx, null, font, PosterRules.LetteringOf((int)(size.PaintH * PosterRules.PartsLetterShare)), eu, out _);
                Copy(p.Canvas, lay.PicW, lay.PicH, canvas, size.W, (int)lay.PicX, (int)lay.PicY);
                PosterRules.DrawInset(cmd, strings, lay, split.Names[k], new float2(-1f));
                lost += p.Lost + p.Dropped;
                info($"  \"{split.Names[k]}\" {lay.PicW} x {lay.PicH}: scale {p.St.V.Scale:F3} px/m, az {p.St.V.AzDeg:F0}, trails {split.Trail.Count(t => t == k)}, names {p.Placed} placed {p.Dropped} dropped, plates {p.Discs}, " +
                     $"legend rows {p.LegendRows}, lost {p.Lost}, paint {p.PaintMs:F0} ms, letter {p.LetterMs:F0} ms, {p.PaintBytes / 1048576f:F0} MB");
            }
            PosterRules.Band(fx, size, strings, cmd, cart);
            var glyphs = HFloats.New();
            Pictos.Table(ref glyphs);
            var frame = Writer(canvas, size.W, size.H, size.PaintH, strings, cmd, new List<float>(), font, lt, glyphs);
            frame.Run();
            check(lost == 0, "PB-poster", $"{tag}: every name and number of the parts poster finds room ({lost} lost)");
            File.WriteAllBytes(Path.Combine(outDir, $"poster-{tag}.png"), Png.EncodeRgb(Rgb(frame.Canvas, size.W * size.H), size.W, size.H));
        }
    }
}
