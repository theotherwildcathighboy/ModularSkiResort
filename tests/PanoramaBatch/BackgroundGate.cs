// BackgroundGate.cs - what lies around the trails stays on the printed map: the lake and the river, the village, the pictograms, the road
// names. The closer framing keeps them in the picture, and names and small pictures keep off them.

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
        /// <summary>The share of the picture that shows water, the buildings and the places in sight of one view without names.</summary>
        private static (float Water, int Houses, int Places, int Roads) Seen(Scene s, int framing, int w, int h)
        {
            int was = Renderer.Framing;
            Renderer.Framing = framing;
            var wk = Parity.Work(s);
            Parity.Print = true;
            Parity.Run(ref wk, float.NaN, w, h);
            Parity.Print = false;
            Renderer.Framing = was;
            int wet = 0, houses = 0, places = 0;
            for (int i = 0; i < w * h; i++)
                wet += !PanoramaRules.IsSky(wk.Depth.Get(i)) && wk.F.WaterCoverAt(wk.Wx.Get(i), wk.Wz.Get(i)) > 0.5f ? 1 : 0;
            var roads = new HashSet<int>();
            for (int at = 0; at + 2 < wk.OvLines.Count; at += 3 + 3 * (int)wk.OvLines.Get(at + 2))
            {
                houses += (int)wk.OvLines.Get(at) == PanoramaPasses.LineBox && (int)wk.OvLines.Get(at + 5) != 0 ? 1 : 0;
                if ((int)wk.OvLines.Get(at) == PanoramaPasses.LineRoad && Enumerable.Range(0, (int)wk.OvLines.Get(at + 2)).Any(i => (int)wk.OvLines.Get(at + 5 + 3 * i) != 0))
                    roads.Add(PanoramaRoads.LineName((int)wk.OvLines.Get(at + 1)));
            }
            for (int i = 0; i + PanoramaPlaces.OvStride <= wk.OvPlaces.Count; i += PanoramaPlaces.OvStride)
                places += wk.OvPlaces.Get(i + 5) > 0.5f ? 1 : 0;
            return (wet / (float)(w * h), houses, places, roads.Count);
        }

        public static void Background(Scene s, string tag, string outDir, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "BG";
            string dir = FontDir();
            if (dir == null || !LoadFonts(dir, out HItems<byte> font, out _))
                return;
            foreach ((int w, int h) in new[] { (1040, 1040), (1536, 800) })
            {
                var plain = Seen(s, PanoramaFraming.Plain, w, h);
                var fitted = Seen(s, PanoramaFraming.Fitted, w, h);
                info($"BG {tag} {w} x {h}: the closer framing shows water on {100f * fitted.Water:F1} % of the picture (the shipped framing {100f * plain.Water:F1} %), {fitted.Houses} buildings ({plain.Houses}), {fitted.Places} places ({plain.Places}), {fitted.Roads} named roads ({plain.Roads})");
                check(fitted.Water >= 0.6f * plain.Water, W, $"{tag}: the closer framing keeps the water in the picture");
                check(fitted.Houses >= 0.75f * plain.Houses && fitted.Places >= plain.Places && fitted.Roads >= plain.Roads, W, $"{tag}: the closer framing keeps the village, the places and the named roads");
                Printed p = Print(s, GameAzimuth(s), w, h, true, w == h ? PrintRules.HubShare : PrintRules.PosterShare, new PosterRules.Facts { Area = s.Title ?? "Resort" }, null, font, false);
                var o = p.Letters.Out;
                int rows = o.Get(7) + o.Get(9), dropped = o.Get(8), roads = o.Get(4);
                info($"BG {tag} {w} x {h}: {rows} pictogram rows, {dropped} without room, {roads} road names");
                check(p.Icons.Count == 0 || rows > 0, W, $"{tag}: the pictograms are on the printed map");
                check(dropped == 0, W, $"{tag}: every row of pictograms finds a place ({dropped} dropped)");
                check(fitted.Roads == 0 || roads > 0, W, $"{tag}: a road name is on the printed map");
                // no name on a pictogram, and few on a shore
                var boxes = p.Letters.BadgeBoxes();
                int over = 0, shore = 0, names = 0;
                for (int k = 0; k + Printer.BoxStride <= p.Work.OutBoxes.Count; k += Printer.BoxStride)
                {
                    float2 c = new float2(p.Work.OutBoxes.Get(k), p.Work.OutBoxes.Get(k + 1)), e = 0.8f * new float2(p.Work.OutBoxes.Get(k + 2), p.Work.OutBoxes.Get(k + 3)), u = math.abs(new float2(p.Work.OutBoxes.Get(k + 4), p.Work.OutBoxes.Get(k + 5)));
                    float2 half = new float2(u.x * e.x + u.y * e.y, u.y * e.x + u.x * e.y);
                    over += boxes.Count(b => math.all(math.abs(b.xy + 0.5f * b.zw - c) < half + 0.5f * b.zw)) > 0 ? 1 : 0;
                    names++;
                    shore += PrintSheet.Covers(new float4(c - half, 2f * half), p.Ground, w, h) > 0.5f ? 1 : 0;
                }
                info($"BG {tag} {w} x {h}: of {names} name boxes {shore} on a shore, {over} on a pictogram");
                check(over == 0, W, $"{tag}: no name lies on a pictogram ({over})");
                check(shore <= 0.1f * names, W, $"{tag}: names keep off the shore ({shore} of {names})");
                if (outDir != null)
                    Save(p, outDir, $"bg-{tag}-{w}");
            }
        }

        /// <summary>Small pictures over a lake: with other ground free none covers it, and with none free there is no place at all.</summary>
        public static void SheetWater(Action<bool, string, string> check)
        {
            const int w = 4096, h = 2000, cols = PanoramaPasses.GroundCols, rows = PanoramaPasses.GroundRows;
            var boxes = new PosterRules.InsetLayout[2];
            float[] Lake(float from) => Enumerable.Range(0, cols * rows).Select(i => i % cols / (float)cols >= from && i / cols > rows / 3 ? PanoramaPasses.GroundWater : 0f).ToArray();
            var none = new float4[0];
            bool right = PrintSheet.Place(w, h, 2, new float[0], Lake(0.7f), null, none, boxes);
            check(right && boxes.All(b => PrintSheet.Covers(new float4(b.X, b.Y, b.W, b.H), Lake(0.7f), w, h) < 0.02f), "BG-sheet", "a lake at the right edge: the small pictures go elsewhere");
            check(!PrintSheet.Place(w, h, 2, new float[0], Enumerable.Repeat(1f, cols * rows).ToArray(), null, none, boxes), "BG-sheet", "water everywhere: no small picture over the painting");
            bool icons = PrintSheet.Place(w, h, 1, new float[0], null, new[] { new float2(0.9f * w, 0.9f * h) }, none, boxes);
            check(icons && !(boxes[0].X < 0.9f * w && boxes[0].X + boxes[0].W > 0.9f * w && boxes[0].Y < 0.9f * h && boxes[0].Y + boxes[0].H > 0.9f * h), "BG-sheet", "a small picture keeps off a pictogram's place");
        }
    }
}
