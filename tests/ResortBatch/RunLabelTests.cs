// Tests for RunLabelRules (the run-name labels' pure rules). Oracles are literal hand values, never a second run of the same code.
// They come from the RULES header of RunLabelRules.cs and the piste map's color table (SkiPisteMapSystem.s_Fill).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;
using static ResortBatch.Tolerance;

namespace ResortBatch
{
    public static class RunLabelTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            SectionA();
            SectionB();
            SectionC();
            SectionD();
            SectionE();
            SectionF();
            SectionG();
            SectionH();
            SectionI();
            SectionJ();
            SectionK();
            SectionL();
            s_Check = null;
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, where, msg);

        private static void SectionA()
        {
            const string W = "RunLabel A";
            Check(RunLabelRules.ClearFraction(0, 5) == -1f, W, "first clearance sample is one edge of the text");
            Check(RunLabelRules.ClearFraction(2, 5) == 0f, W, "middle clearance sample is the center");
            Check(RunLabelRules.ClearFraction(4, 5) == 1f, W, "last clearance sample is the other edge");
            Check(RunLabelRules.ClearFraction(0, 1) == 0f, W, "a single clearance sample is the center");
            Check(RunLabelRules.ClearAlong >= 3 && RunLabelRules.ClearAcross >= 3, W, "clearance samples reach both edges and the middle");

            // A 300 x 40 run along x: the axis is x (either sign is one axis). A 200 x 100 one is still clear. A square has no direction.
            float2[] Rect(float l, float w) => new[] { new float2(-l / 2, -w / 2), new float2(l / 2, -w / 2), new float2(l / 2, w / 2), new float2(-l / 2, w / 2) };
            Check(RunLabelRules.LongAxis(Rect(300f, 40f), out float2 ax) && Near(Math.Abs(ax.x), 1.0, 1e-4), W, "a long run's axis is its length");
            Check(RunLabelRules.LongAxis(Rect(200f, 100f), out _), W, "2 to 1 has a direction");
            Check(!RunLabelRules.LongAxis(Rect(100f, 100f), out _), W, "a square has no direction");
            Check(!RunLabelRules.LongAxis(new[] { new float2(0f, 0f), new float2(1f, 0f) }, out _), W, "two nodes have no direction");
            Check(!RunLabelRules.LongAxis(null, out _), W, "no outline has no direction");
            Check(!RunLabelRules.LongAxis(new[] { new float2(float.NaN, 0f), new float2(1f, 0f), new float2(1f, 1f) }, out _), W, "NaN has no direction");
            // The same 300 x 40 run turned 45 degrees: nodes hand-rotated, axis (0.7071, 0.7071) either sign.
            const float C = 0.70710678f;
            float2[] turned = new[] { new float2((-150f + 20f) * C, (-150f - 20f) * C), new float2((150f + 20f) * C, (150f - 20f) * C), new float2((150f - 20f) * C, (150f + 20f) * C), new float2((-150f - 20f) * C, (-150f + 20f) * C) };
            Check(RunLabelRules.LongAxis(turned, out float2 ad) && Near(Math.Abs(ad.x), C, 1e-3) && Near(Math.Abs(ad.y), C, 1e-3) && ad.x * ad.y > 0f, W, "a turned run's axis turns with it");
            // Extra nodes along one side must not pull the axis (edge-length weights).
            float2[] dense = new[] { new float2(-150f, -20f), new float2(-100f, -20f), new float2(-50f, -20f), new float2(0f, -20f), new float2(50f, -20f), new float2(100f, -20f), new float2(150f, -20f), new float2(150f, 20f), new float2(-150f, 20f) };
            Check(RunLabelRules.LongAxis(dense, out float2 ae) && Near(Math.Abs(ae.x), 1.0, 1e-4), W, "node spacing does not pull the axis");

            float2 right = new float2(1f, 0f);
            Check(!RunLabelRules.ReadsFlipped(new float2(1f, 0f), right, false), W, "axis along camera right reads as is");
            Check(RunLabelRules.ReadsFlipped(new float2(-1f, 0f), right, false), W, "axis against camera right turns over");
            Check(RunLabelRules.ReadsFlipped(new float2(-0.05f, 0.9987f), right, true), W, "just past square keeps the flipped state");
            Check(!RunLabelRules.ReadsFlipped(new float2(-0.05f, 0.9987f), right, false), W, "just past square keeps the unflipped state");
            Check(!RunLabelRules.ReadsFlipped(new float2(0.2f, 0.98f), right, true), W, "well past square clears the flip");

            RunLabelRules.TextBasis(new float2(1f, 0f), 0f, 0f, out float3 bx, out float3 by, out float3 bn);
            Check(Near(bx.x, 1.0, 1e-5) && Near(by.z, 1.0, 1e-5) && Near(bn.y, 1.0, 1e-5), W, "flat ground: the text lies flat, x right, y away");
            RunLabelRules.TextBasis(new float2(1f, 0f), 1f, 0f, out float3 sx, out float3 sy, out float3 sn);
            Check(Near(sx.x, 0.7071, 1e-3) && Near(sx.y, 0.7071, 1e-3) && Near(sy.z, 1.0, 1e-5) && Near(sn.x, -0.7071, 1e-3) && Near(sn.y, 0.7071, 1e-3), W, "45 degrees along the text tilts it and stays up");
            RunLabelRules.TextBasis(new float2(0.6f, 0.8f), 0.4f, -0.7f, out float3 ox, out float3 oy, out float3 on);
            Check(Near(math.dot(ox, oy), 0.0, 1e-5) && Near(math.dot(ox, on), 0.0, 1e-5) && Near(math.dot(oy, on), 0.0, 1e-5) && on.y > 0f, W, "any slope: orthonormal, normal up");
            RunLabelRules.TextBasis(new float2(1f, 0f), 50f, 0f, out float3 cx, out _, out _);
            Check(Near(cx.y / cx.x, RunLabelRules.MaxSlope, 1e-4), W, "a cliff clamps the tilt");
            Check(RunLabelRules.FadeAlpha(0f) == 0f, W, "zoom 0 (no camera) is hidden");
            Check(RunLabelRules.FadeAlpha(-5f) == 0f, W, "negative zoom is hidden");
            Check(RunLabelRules.FadeAlpha(float.NaN) == 0f, W, "NaN zoom is hidden");
            Check(RunLabelRules.FadeAlpha(float.PositiveInfinity) == 0f, W, "infinite zoom is hidden");
            Check(RunLabelRules.FadeAlpha(100f) == 0f, W, "100 m is the hidden edge");
            Check(Near(RunLabelRules.FadeAlpha(175f), 0.5, 1e-6), W, "175 m is half faded in");
            Check(RunLabelRules.FadeAlpha(250f) == 1f, W, "250 m is full");
            Check(RunLabelRules.FadeAlpha(800f) == 1f, W, "800 m is full");
            Check(RunLabelRules.FadeAlpha(1500f) == 1f, W, "1500 m is still full");
            // r50: the far edge moved from 3000 m to 4000 m (1.7 names keep their size on screen)
            Check(Near(RunLabelRules.FadeAlpha(2750f), 0.5, 1e-6), W, "2750 m is half faded out");
            Check(Near(RunLabelRules.FadeAlpha(3000f), 0.4, 1e-6), W, "3000 m (the old far edge) still shows at 0.4");
            Check(Near(RunLabelRules.FadeAlpha(3500f), 0.2, 1e-6), W, "3500 m shows at 0.2");
            Check(RunLabelRules.FadeAlpha(4000f) == 0f, W, "4000 m is the far edge");
            Check(RunLabelRules.FadeAlpha(4500f) == 0f, W, "4500 m (the piste map's widest) has no labels");
        }

        private static void SectionB()
        {
            const string W = "RunLabel B";
            Check(RunLabelRules.AlphaStep(0f) == 0, W, "alpha 0 = step 0");
            Check(RunLabelRules.AlphaStep(-1f) == 0, W, "negative alpha = step 0");
            Check(RunLabelRules.AlphaStep(float.NaN) == 0, W, "NaN alpha = step 0");
            Check(RunLabelRules.AlphaStep(0.01f) == 1, W, "a sliver of alpha is step 1, not 0");
            Check(RunLabelRules.AlphaStep(0.06f) == 1, W, "0.06 * 8 = 0.48 rounds to 0 but is lifted to 1");
            Check(RunLabelRules.AlphaStep(0.5f) == 4, W, "0.5 = step 4");
            Check(RunLabelRules.AlphaStep(0.99f) == 8, W, "0.99 * 8 = 7.92 rounds to 8");
            Check(RunLabelRules.AlphaStep(1f) == 8, W, "1 = step 8");
            Check(RunLabelRules.AlphaByte(0) == 0, W, "byte of step 0");
            Check(RunLabelRules.AlphaByte(8) == 255, W, "byte of step 8");
            Check(RunLabelRules.AlphaByte(9) == 255, W, "byte of a step above the top");
            Check(RunLabelRules.AlphaByte(1) == 32, W, "byte of step 1 (31.875 rounds to 32)");
        }

        private static void SectionC()
        {
            const string W = "RunLabel C";
            (int band, byte r, byte g, byte b)[] table =
            {
                (-2, 246, 200, 140), (-1, 255, 255, 255), (0, 170, 180, 190), (1, 76, 175, 80),
                (2, 52, 120, 220), (3, 14, 14, 18), (4, 0, 0, 0), (9, 255, 255, 255),
            };
            foreach (var t in table)
            {
                RunLabelRules.BandRgb(t.band, out byte r, out byte g, out byte b);
                Check(r == t.r && g == t.g && b == t.b, W, $"band {t.band} = ({t.r},{t.g},{t.b}), got ({r},{g},{b})");
            }
            // at night a black or double-black name reads light; the colored ones keep their color, day or night
            RunLabelRules.LabelRgb(3, GradeScheme.NorthAmerican, 30f, true, out byte nr, out byte ng, out byte nb);
            Check(nr == RunLabelRules.NightLight && ng == nr && nb == nr, W, "black name at night = light");
            RunLabelRules.LabelRgb(4, GradeScheme.NorthAmerican, 50f, false, out nr, out ng, out nb);
            Check(nr == 0 && ng == 0 && nb == 0, W, "double black by day = black");
            RunLabelRules.LabelRgb(2, GradeScheme.NorthAmerican, 20f, true, out nr, out ng, out nb);
            Check(nr == 52 && ng == 120 && nb == 220, W, "blue at night stays blue");
        }

        private static void SectionD()
        {
            const string W = "RunLabel D";
            Check(RunLabelRules.CleanText(null) == "", W, "null");
            Check(RunLabelRules.CleanText("") == "", W, "empty");
            Check(RunLabelRules.CleanText("<>") == "", W, "only mark-up characters");
            Check(RunLabelRules.CleanText("Hawk Run") == "Hawk Run", W, "a plain name is kept");
            Check(RunLabelRules.CleanText("<b>Hello</b>  World") == "bHello/b World", W, "mark-up characters out, spaces collapsed");
            Check(RunLabelRules.CleanText("  a \t b\n") == "a b", W, "trim, tab and newline collapse to one space");
            string longName = new string('x', 40);
            Check(RunLabelRules.CleanText(longName) == new string('x', 29) + "...", W, "40 chars cut to 29 + '...' = 32");
            Check(RunLabelRules.CleanText(new string('y', 32)) == new string('y', 32), W, "exactly 32 chars is kept");
        }

        private static void SectionF()
        {
            const string W = "RunLabel F";
            // A U of 20 m wide legs: its center (0, 50) lies in the notch, off the run. The label moves onto the bar, y = 10, along x.
            var u = new[] { new float2(-60f, 0f), new float2(60f, 0f), new float2(60f, 200f), new float2(40f, 200f), new float2(40f, 20f), new float2(-40f, 20f), new float2(-40f, 200f), new float2(-60f, 200f) };
            Check(RunLabelRules.CurvedAnchor(u, new float2(0f, 50f), false, new float2(1f, 0f), out float2 at, out float2 dir) && Near(at.x, 0.0, 1e-3) && Near(at.y, 10.0, 1e-3) && Near(Math.Abs(dir.x), 1.0, 1e-3), W, "a center off a U moves between the sides of the bar, along the bar");
            // The same U the other way around the ring gives the same spot.
            var back = new float2[u.Length];
            for (int i = 0; i < u.Length; i++)
                back[i] = u[u.Length - 1 - i];
            Check(RunLabelRules.CurvedAnchor(back, new float2(0f, 50f), false, new float2(1f, 0f), out float2 bt, out _) && Near(bt.y, 10.0, 1e-3), W, "ring direction does not matter");

            // A straight 300 x 40 run keeps its overall axis and its center.
            var straight = new[] { new float2(-150f, -20f), new float2(150f, -20f), new float2(150f, 20f), new float2(-150f, 20f) };
            Check(!RunLabelRules.CurvedAnchor(straight, new float2(0f, 0f), true, new float2(1f, 0f), out _, out _), W, "a straight run stays as it is");
            // The same run with an overall axis 45 degrees off the ground under the label counts as curved.
            Check(RunLabelRules.CurvedAnchor(straight, new float2(0f, 0f), true, new float2(0.7071f, 0.7071f), out _, out float2 sd) && Near(Math.Abs(sd.x), 1.0, 1e-3), W, "axis 45 degrees off the local direction: the local one wins");
            // A 100 x 100 bowl is as wide as it is long: it keeps facing the camera.
            var bowl = new[] { new float2(0f, 0f), new float2(100f, 0f), new float2(100f, 100f), new float2(0f, 100f) };
            Check(!RunLabelRules.CurvedAnchor(bowl, new float2(50f, 50f), false, new float2(1f, 0f), out _, out _), W, "a bowl has no local direction");
            Check(!RunLabelRules.CurvedAnchor(null, new float2(0f, 0f), false, new float2(1f, 0f), out _, out _), W, "no outline");
            Check(!RunLabelRules.CurvedAnchor(straight, new float2(float.NaN, 0f), false, new float2(1f, 0f), out _, out _), W, "NaN center");
        }

        private static void SectionE()
        {
            const string W = "RunLabel E";
            Check(RunLabelRules.Extent(null) == 0f, W, "null outline");
            Check(RunLabelRules.Extent(new float2[0]) == 0f, W, "empty outline");
            var rect = new[] { new float2(0f, 0f), new float2(10f, 0f), new float2(10f, 20f), new float2(0f, 20f) };
            Check(RunLabelRules.Extent(rect) == 20f, W, "10 x 20 rectangle = 20");
            var wide = new[] { new float2(-5f, 3f), new float2(95f, 3f), new float2(95f, 13f) };
            Check(RunLabelRules.Extent(wide) == 100f, W, "100 x 10 triangle = 100");
            Check(RunLabelRules.Extent(new[] { new float2(0f, 0f), new float2(float.NaN, 1f) }) == 0f, W, "a NaN node = 0");

            Check(Near(RunLabelRules.FitScale(2f, 100f, 50f), 0.5, 1e-6), W, "text 100 wide on a 50 m run at scale 2 is capped to 0.5");
            Check(RunLabelRules.FitScale(2f, 10f, 50f) == 2f, W, "a short text keeps its scale");
            Check(RunLabelRules.FitScale(2f, 0f, 50f) == 2f, W, "no text width = unchanged");
            Check(RunLabelRules.FitScale(2f, 100f, 0f) == 2f, W, "no extent = unchanged");

            var none = new float2[0];
            float2 bottom = new float2(0f, 0f), top = new float2(0f, 1000f);
            Check(RunLabelRules.LineSpot(bottom, top, none) == 0.5f, W, "the first line name stands in the middle");
            Check(RunLabelRules.LineSpot(bottom, top, new[] { new float2(100f, 500f) }) == 0.2f, W, "a name beside the middle moves this one down the line");
            Check(RunLabelRules.LineSpot(bottom, top, new[] { new float2(400f, 500f) }) == 0.5f, W, "a name 400 m away moves nothing");
            Check(RunLabelRules.LineSpot(bottom, new float2(0f, 100f), new[] { new float2(0f, 60f) }) == 0.2f, W, "a short line takes the spot farthest from the other name");

            Check(Near(RunLabelRules.CullRadius(1000f), 3000.0, 1e-3), W, "cull radius at 1000 m zoom = 500 + 2.5 x 1000");
            Check(RunLabelRules.InRange(3000f, 0f, 1000f), W, "exactly on the cull radius is in");
            Check(!RunLabelRules.InRange(3001f, 0f, 1000f), W, "beyond the cull radius is out");
            Check(RunLabelRules.InRange(1800f, 2400f, 1000f), W, "the 3-4-5 case: 3000 m away is in");
        }

        // r41: the plan labels draw over the plan lines (winter shots 2026-12-09: the overlay curves drew over them). Oracles from HDRP's
        // HDRenderQueue.Priority bands (the game's Unity.RenderPipelines.HighDefinition.Runtime.dll, 1.7.0f1).
        private static void SectionG()
        {
            const string W = "RunLabel G";
            Check(RunLabelRules.QueueAbove(3000, 3000) == 3001, W, "a tie in the transparent band moves the label one after the curves");
            Check(RunLabelRules.QueueAbove(3900, 3900) == 3901, W, "a tie in the after-DRS band (the world UI pass) moves it too");
            Check(RunLabelRules.QueueAbove(2950, 3000) == 3001, W, "a label before the curves in their band moves after them");
            Check(RunLabelRules.QueueAbove(3050, 3000) == 3050, W, "a label already after the curves keeps its queue");
            Check(RunLabelRules.QueueAbove(3100, 3100) == 3100, W, "no room after the curves in the band: the label keeps its queue (never 3101, which no list draws)");
            Check(RunLabelRules.QueueAbove(3950, 3950) == 3950, W, "the after-DRS band's top: no room either");
            Check(RunLabelRules.QueueAbove(3000, 3900) == 3000, W, "a label in an earlier band keeps its queue (its shader may lack the later pass)");
            Check(RunLabelRules.QueueAbove(3000, 3200) == 3000, W, "curves outside every band: the label keeps its queue");
            Check(RunLabelRules.QueueAbove(4000, 4000) == 4001, W, "the overlay band");
        }

        // r48: the name fits across its trail with a gap, halfway between the sides, or hides (r45 critic: "Gully Washer Run" smeared into
        // its outline in a wide view). Oracles are hand values on rectangles.
        private static void SectionH()
        {
            const string W = "RunLabel H";
            // A 300 x 40 run along x, centered on the origin.
            var run = new[] { new float2(-150f, -20f), new float2(150f, -20f), new float2(150f, 20f), new float2(-150f, 20f) };
            Check(RunLabelRules.ChordAt(run, new float2(0f, 5f), new float2(0f, 1f), out float plus, out float minus) && Near(plus, 15.0, 1e-3) && Near(minus, 25.0, 1e-3), W, "chord across from 5 m off center: 15 m one way, 25 m the other");
            Check(RunLabelRules.ChordAt(run, new float2(0f, 5f), new float2(0f, 3f), out float p3, out _) && Near(p3, 15.0, 1e-3), W, "a direction of any length is a direction");
            Check(!RunLabelRules.ChordAt(run, new float2(0f, 60f), new float2(0f, 1f), out _, out _), W, "outside the run: no crossing one way");
            Check(!RunLabelRules.ChordAt(run, new float2(0f, 0f), new float2(0f, 0f), out _, out _), W, "no direction");
            Check(!RunLabelRules.ChordAt(null, new float2(0f, 0f), new float2(0f, 1f), out _, out _), W, "no outline");
            Check(RingMath.Inside(run, new float2(0f, 0f)) && !RingMath.Inside(run, new float2(0f, 30f)), W, "in and out of the ring");

            // With a direction the label moves to the middle of the chord across it and the width is the whole chord.
            Check(RunLabelRules.AcrossAt(run, new float2(10f, 12f), true, new float2(1f, 0f), out float2 mid, out float width) &&
                  Near(mid.x, 10.0, 1e-3) && Near(mid.y, 0.0, 1e-3) && Near(width, 40.0, 1e-3), W, "a label 12 m off the middle moves to it; 40 m across");
            Check(RunLabelRules.AcrossAt(run, new float2(10f, 12f), true, new float2(-1f, 0f), out float2 mid2, out _) && Near(mid2.y, 0.0, 1e-3), W, "the axis sign does not matter");
            // Without a direction: twice the distance to the nearer side, the least over the directions. At (0, 10) the side at y = 20 is 10 m away.
            Check(RunLabelRules.AcrossAt(run, new float2(0f, 10f), false, new float2(1f, 0f), out float2 same, out float w2) &&
                  Near(w2, 20.0, 1e-3) && same.Equals(new float2(0f, 10f)), W, "no direction: 2 x 10 m to the nearer side, the label stays");
            Check(!RunLabelRules.AcrossAt(run, new float2(0f, 30f), true, new float2(1f, 0f), out float2 off, out float w3) && w3 == 0f && off.Equals(new float2(0f, 30f)), W, "off the run: unknown width, the label stays");
            Check(!RunLabelRules.AcrossAt(run, new float2(float.NaN, 0f), true, new float2(1f, 0f), out _, out _), W, "NaN spot");
            // A U run: across its 20 m bar at the bottom.
            var u = new[] { new float2(-60f, 0f), new float2(60f, 0f), new float2(60f, 200f), new float2(40f, 200f), new float2(40f, 20f), new float2(-40f, 20f), new float2(-40f, 200f), new float2(-60f, 200f) };
            Check(RunLabelRules.AcrossAt(u, new float2(0f, 4f), true, new float2(1f, 0f), out float2 um, out float uw) && Near(um.y, 10.0, 1e-3) && Near(uw, 20.0, 1e-3), W, "a U's bar: 20 m, label at 10 m");

            // The stroke inside the trail: half the 3 m outline x the piste map's line scale (r50: the 1.7 district border's, PisteMapRules).
            Check(Near(RunLabelRules.StrokeInside(1f), 1.5, 1e-4), W, "stroke inside at line scale 1 = 1.5 m");
            Check(Near(RunLabelRules.StrokeInside(2f), 3.0, 1e-4), W, "stroke inside at line scale 2 = 3 m");
            Check(RunLabelRules.StrokeInside(0f) == 0f && RunLabelRules.StrokeInside(float.NaN) == 0f, W, "no line scale: no stroke");

            // FitLabel: text 50 x 10 local, zoom scale 1, a 1000 m run. Needed across = 10 x 1.5 = 15 m per unit of scale.
            Check(RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 40f, 0f, false, out float s1) && s1 == 1f, W, "a 40 m trail fits the text at its zoom size");
            Check(RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 12f, 0f, false, out float s2) && Near(s2, 0.8, 1e-5), W, "12 m: shrunk to 0.8 (12 / 15)");
            Check(!RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 6f, 0f, false, out float s3) && Near(s3, 0.4, 1e-5), W, "6 m: 0.4 of the zoom size is under 0.5, hidden");
            Check(RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 8f, 0f, false, out _), W, "8 m: 0.533 shows");
            Check(!RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 8f, 0f, true, out _), W, "8 m, hidden last frame: 0.533 is under 0.6, stays hidden");
            Check(RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 9.5f, 0f, true, out _), W, "9.5 m, hidden last frame: 0.633 shows again");
            Check(!RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 12f, 3f, false, out float s5) && Near(s5, 0.4, 1e-5), W, "12 m less 2 x 3 m of outline: 6 / 15 = 0.4, hidden");
            Check(RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 0f, 3f, false, out float s6) && s6 == 1f, W, "unknown width: no cap across (the old rule)");
            Check(RunLabelRules.FitLabel(2f, 100f, 10f, 150f, 0f, 0f, false, out float s7) && Near(s7, 1.5, 1e-5), W, "along: a 100 wide text on a 150 m run at scale 2 is capped to 1.5");
            Check(!RunLabelRules.FitLabel(2f, 100f, 10f, 50f, 0f, 0f, false, out _), W, "along: 0.5 of scale 2 is under half, hidden");
            Check(!RunLabelRules.FitLabel(0f, 50f, 10f, 1000f, 40f, 0f, false, out _), W, "zoom scale 0 (beyond the label distance): hidden");
            Check(!RunLabelRules.FitLabel(float.NaN, 50f, 10f, 1000f, 40f, 0f, false, out _), W, "NaN zoom scale: hidden");
            Check(!RunLabelRules.FitLabel(1f, 50f, 10f, 1000f, 4f, 3f, false, out _), W, "outline wider than the trail: hidden");
            // The r45 case in numbers (r50 sizes): a wide view, label 1700 m away: zoom scale (0.03 + 1700 x 0.001222) x 0.56 = 1.180, text
            // height 20 local, a 35 m gully. Line scale at 1700 m: 0.8 x 2.6358906 = 2.1087 (stroke inside 3.163 m). Needed across 1.18 x 20 x 1.5
            // = 35.4 m + 2 x 3.163 m > 35 m: capped to (35 - 6.326) / 30 = 0.9558, 0.81 of the zoom size: shows. At 20 m: 0.4558 = 0.39: hidden.
            float far = (0.03f + 1700f * 0.001222f) * 0.56f;
            float farStroke = RunLabelRules.StrokeInside(PisteMapRules.FallbackLineScale(1700f));
            Check(Near(farStroke, 3.163069, 1e-4), W, "stroke inside at 1700 m = 3.163 m");
            Check(RunLabelRules.FitLabel(far, 120f, 20f, 800f, 35f, farStroke, false, out float s8) && Near(s8, 0.9557954, 1e-4), W, "a 35 m gully in a wide view: shrunk to fit, shows");
            Check(!RunLabelRules.FitLabel(far, 120f, 20f, 800f, 20f, farStroke, false, out _), W, "a 20 m gully in a wide view: hidden");
        }

        /// <summary>r50 (game 1.7): the label curve, the name factors, vanilla's fade-out and r48's fit limits on the new sizes.</summary>
        private static void SectionI()
        {
            const string W = "RunLabel I";
            // Vanilla 1.7 (AreaUtils.cs:127-132): (0.03 + min(d, 2100) x 0.001222) x saturate((6500 - d) / 500). 1.6: sqrt(d x 0.001).
            float[] d = { 250f, 500f, 1000f, 2000f, 4000f, 6000f, 6250f, 6500f, 9000f };
            double[] v17 = { 0.3355, 0.641, 1.252, 2.474, 2.5962, 2.5962, 1.2981, 0.0, 0.0 };
            double[] v16 = { 0.5, 0.7071068, 1.0, 1.4142136, 2.0, 2.4494897, 2.5, 2.5495098, 3.0 };
            for (int i = 0; i < d.Length; i++)
            {
                Check(Near(RunLabelRules.VanillaLabelScale(d[i]), v17[i], 1e-4), W, $"1.7 label scale at {d[i]} m = {v17[i]}");
                Check(Near(RunLabelRules.OldLabelScale(d[i]), v16[i], 1e-4), W, $"1.6 label scale at {d[i]} m = {v16[i]}");
            }
            // The factors: at MidZoomM the run name is as large as at 1.6 (0.7 x 1.0), the plan label too (0.6 x 1.0). With 0.7 on the 1.7 curve
            // it would be 0.876 (25 % larger); at 2000 m 0.56 x 2.474 = 1.385 vs 0.99 at 1.6 (1.7 names keep their size on screen).
            Check(RunLabelRules.MidZoomM == 1000f, W, "mid zoom is 1000 m");
            Check(Near(RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(1000f), 0.7 * RunLabelRules.OldLabelScale(1000f), 0.005), W,
                  "a run name at 1000 m is the 1.6 size (0.56 x 1.252 = 0.701 vs 0.700)");
            Check(Near(RunLabelRules.PlanNameScaleK * RunLabelRules.VanillaLabelScale(1000f), 0.6 * RunLabelRules.OldLabelScale(1000f), 0.005), W,
                  "a plan label at 1000 m is the 1.6 size (0.48 x 1.252 = 0.601 vs 0.600)");
            Check(RunLabelRules.NameScaleK < 0.7f && RunLabelRules.PlanNameScaleK < RunLabelRules.NameScaleK, W,
                  "run names stay under a small district's 0.7, plan labels under run names");

            // Vanilla's fade-out: no label where the 1.7 scale is 0, and the zoom fade ends before vanilla's starts.
            Check(!RunLabelRules.InLabelDistance(RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(6500f)), W, "6500 m: beyond the label distance");
            Check(!RunLabelRules.InLabelDistance(RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(8000f)), W, "8000 m: beyond the label distance");
            Check(RunLabelRules.InLabelDistance(RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(6000f)), W, "6000 m: in the label distance");
            Check(!RunLabelRules.InLabelDistance(float.NaN) && !RunLabelRules.InLabelDistance(float.PositiveInfinity), W, "no number: not drawn");
            Check(RunLabelRules.ZoomHideAboveM <= RunLabelRules.LabelFadeFromM && RunLabelRules.FadeAlpha(RunLabelRules.LabelFadeFromM) == 0f, W,
                  "the zoom fade hides the names before vanilla starts to shrink district names");

            // r48's fit limit at mid zoom on the r50 sizes: 1000 m, text 20 local, natural 0.56 x 1.252 = 0.70112, stroke inside 1.5 x 1.0875
            // = 1.63125 m. Hidden under 0.5 x natural: (across - 3.2625) / 30 < 0.35056, across < 13.78 m. At 1.6 the limit was 14.5 m (0.35 x 30 + 4).
            float nat = RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(1000f);
            float mid = RunLabelRules.StrokeInside(PisteMapRules.FallbackLineScale(1000f));
            Check(Near(mid, 1.63125, 1e-4), W, "stroke inside at 1000 m = 1.631 m");
            Check(RunLabelRules.FitLabel(nat, 120f, 20f, 800f, 14f, mid, false, out float a) && Near(a, (14.0 - 3.2625) / 30.0, 1e-4), W, "a 14 m trail at 1000 m: name shrunk, shows");
            Check(!RunLabelRules.FitLabel(nat, 120f, 20f, 800f, 13.5f, mid, false, out _), W, "a 13.5 m trail at 1000 m: hidden");
            Check(RunLabelRules.FitLabel(nat, 120f, 20f, 800f, 25f, mid, false, out float full) && Near(full, nat, 1e-5), W, "a 25 m trail at 1000 m: full size (needs 24.3 m)");
            // Wide view, 2000 m: natural 0.56 x 2.474 = 1.38544, stroke inside 1.5 x 2.6 = 3.9 m. Limit 0.69272 x 30 + 7.8 = 28.58 m (1.6: 22.85 m):
            // the 1.7 names keep their size on screen, so a name needs a wider trail in a wide view.
            float natFar = RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(2000f);
            float wide = RunLabelRules.StrokeInside(PisteMapRules.FallbackLineScale(2000f));
            Check(Near(wide, 3.9, 1e-4), W, "stroke inside at 2000 m = 3.9 m");
            Check(RunLabelRules.FitLabel(natFar, 120f, 20f, 800f, 29f, wide, false, out _), W, "a 29 m trail at 2000 m: shows");
            Check(!RunLabelRules.FitLabel(natFar, 120f, 20f, 800f, 28f, wide, false, out _), W, "a 28 m trail at 2000 m: hidden");

            // r50 follow-up: at the new far edge, 4000 m. Natural 0.56 x 2.5962 = 1.45387, stroke inside 1.5 x 4.8 = 7.2 m. Hidden under
            // 0.72694 x 30 + 14.4 = 36.2 m; full size from 1.45387 x 30 + 14.4 = 58.0 m. FitLabel keeps the narrow trails' names off.
            float nat4 = RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(4000f);
            float edge4 = RunLabelRules.StrokeInside(PisteMapRules.FallbackLineScale(4000f));
            Check(Near(edge4, 7.2, 1e-4), W, "stroke inside at 4000 m = 7.2 m");
            Check(RunLabelRules.FitLabel(nat4, 120f, 20f, 2000f, 37f, edge4, false, out _), W, "a 37 m trail at 4000 m: shows (shrunk)");
            Check(!RunLabelRules.FitLabel(nat4, 120f, 20f, 2000f, 36f, edge4, false, out _), W, "a 36 m trail at 4000 m: hidden");
            Check(RunLabelRules.FitLabel(nat4, 120f, 20f, 2000f, 60f, edge4, false, out float s4) && Near(s4, nat4, 1e-5), W, "a 60 m trail at 4000 m: full size");
        }

        /// <summary>r50 follow-up: the player's 1.7 district name scale (the district panel), and the systems' wiring of it and of the line family.</summary>
        private static void SectionJ()
        {
            const string W = "RunLabel J";
            Check(RunLabelRules.PlayerNameScale(1f) == 1f, W, "default 1");
            Check(RunLabelRules.PlayerNameScale(0.5f) == 0.5f && RunLabelRules.PlayerNameScale(2f) == 2f, W, "the panel's ends 0.5 and 2");
            Check(RunLabelRules.PlayerNameScale(1.4f) == 1.4f, W, "1.4 as set");
            Check(RunLabelRules.PlayerNameScale(0.3f) == 0.5f, W, "under 0.5: clamped to 0.5 (DistrictVisibilitySection clamps the same)");
            Check(RunLabelRules.PlayerNameScale(3f) == 2f, W, "over 2: clamped to 2");
            Check(RunLabelRules.PlayerNameScale(0f) == 1f && RunLabelRules.PlayerNameScale(-1f) == 1f, W, "0 or less (no row written): 1");
            Check(RunLabelRules.PlayerNameScale(float.NaN) == 1f && RunLabelRules.PlayerNameScale(float.PositiveInfinity) == 1f, W, "not a number: 1");
            // The name at 1000 m with the panel at 2: 0.56 x 1.252 x 2 = 1.40224. A 25 m trail fits it at 1 (needs 24.3 m) but not at 2: the
            // fit gives (25 - 3.2625) / 30 = 0.7246 = 0.52 of 1.40224, still shown; a 20 m trail (0.5579 = 0.40) hides.
            float mid = RunLabelRules.StrokeInside(PisteMapRules.FallbackLineScale(1000f));
            float big = RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(1000f) * RunLabelRules.PlayerNameScale(2f);
            Check(Near(big, 1.40224, 1e-4), W, "name scale 2 doubles the name (1.402 at 1000 m)");
            Check(RunLabelRules.FitLabel(big, 120f, 20f, 800f, 25f, mid, false, out float b25) && Near(b25, (25.0 - 3.2625) / 30.0, 1e-4), W, "scale 2, 25 m trail: shrunk, shows");
            Check(!RunLabelRules.FitLabel(big, 120f, 20f, 800f, 20f, mid, false, out _), W, "scale 2, 20 m trail: hidden");
            Check(RunLabelRules.FitLabel(RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(1000f), 120f, 20f, 800f, 20f, mid, false, out _), W, "scale 1, 20 m trail: shows");

            // Wiring (source scan, comments stripped): both label systems multiply by the panel's scale; every line drawer of the family sizes its
            // lines with VanillaOutline's line scale; the snow line and the ski area ring no longer use the marker scale.
            string runLabels = Code("SkiRunLabelSystem.cs"), planLabels = Code("ResortPlanLabelSystem.cs");
            Check(runLabels.Contains("VanillaNameScale.Read(") && runLabels.Contains("Tuning.ScaleK * nameScale"), W, "run names follow the district name scale");
            Check(planLabels.Contains("VanillaNameScale.Read(") && planLabels.Contains("Tuning.ScaleK * nameScale"), W, "plan labels follow the district name scale");
            foreach (string f in new[] { "SkiPisteMapSystem.cs", "QuickRunsToolSystem.Draw.cs", "ResortPlanMarksSystem.cs", "SkiSnowLineOverlaySystem.cs", "SkiAreaRingOverlaySystem.cs", "SkiRunLabelSystem.cs" })
                Check(Code(f).Contains("LineScaleAt("), W, f + " sizes its lines with VanillaOutline's line scale");
            foreach (string f in new[] { "SkiSnowLineOverlaySystem.cs", "SkiAreaRingOverlaySystem.cs" })
            {
                string c = Code(f);
                Check(!c.Contains("PisteMapRules.WidthScale(") && !c.Contains("RefZoomM"), W, f + " no longer uses the marker scale for its lines");
            }
        }

        /// <summary>r55 (field r49 on Corwen, game 1.7): "Gully Washer Run" was drawn over its dashed outline from zoom about 1000 to 1750 and
        /// hidden from 1800; the "Steep Gullies" name sat on its outline. Oracle: geometry. The text bar, its gaps and the outline's inner
        /// half must lie inside the ring at every half meter along the text (Inside), never a second run of FitLabel.</summary>
        // The vertex color the overlay text material needs (it reads LINEAR), and the district panel's name toggle
        private static void SectionL()
        {
            const string W = "RunLabel L";
            Check(RunLabelRules.VertexByte(0) == 0 && RunLabelRules.VertexByte(255) == 255, W, "black and white stay");
            // sRGB 214 -> linear 0.672 -> 171; 48 -> 0.0296 -> 8; 40 -> 0.0212 -> 5 (IEC 61966-2-1, hand values)
            Check(RunLabelRules.VertexByte(214) == 171 && RunLabelRules.VertexByte(48) == 8 && RunLabelRules.VertexByte(40) == 5, W,
                  $"the European red 214,48,40 goes in as {RunLabelRules.VertexByte(214)},{RunLabelRules.VertexByte(48)},{RunLabelRules.VertexByte(40)}");
            Check(RunLabelRules.VertexByte(10) == 1, W, "the linear toe: 10 -> 0.003 -> 1");
            // The plan view's labels (ResortPlanLabelSystem) go through the same conversion: the cat track yellow 240,209,71 -> linear
            // 0.871, 0.638, 0.063 -> 222,163,16 (hand values); its lift names stay white
            Check(RunLabelRules.VertexByte(240) == 222 && RunLabelRules.VertexByte(209) == 163 && RunLabelRules.VertexByte(71) == 16, W,
                  $"the plan view's cat track yellow 240,209,71 goes in as {RunLabelRules.VertexByte(240)},{RunLabelRules.VertexByte(209)},{RunLabelRules.VertexByte(71)}");
            Check(RunLabelRules.NamesShown(0) && RunLabelRules.NamesShown(1) && !RunLabelRules.NamesShown(2), W,
                  "Name and marker, Name only: shown; Marker only: hidden (DistrictVisibilityUtils.IsNameVisible)");
        }

        private static void SectionK()
        {
            const string W = "RunLabel K";
            // The measured case: a 25 m gully (the r48 limits put its chord at 25 m: shown at 1750, needs 24.78 m; hidden at 1800, needs
            // 25.54 m) that bends on a 400 m radius through 70 degrees. Text 170 x 20 local ("Gully Washer Run", 16 characters; the height
            // is r50's 20-unit text, the width an estimate at 0.53 em a character).
            float2[] gully = Arc(400f, 35f, 25f);
            const float textW = 170f, textH = 20f;
            RunLabelRules.LabelPlace place = RunLabelRules.Place(gully, RingCentroid(gully));
            Check(place.HasAxis && !place.OffRun && place.Profile.Known, W, "the gully label has a direction and a profile");
            Check(Near(place.Pos.x, 0.0, 0.5) && Near(place.Pos.y, 0.0, 0.5), W, $"the label sits on the gully's middle (0, 0), got ({place.Pos.x:F2}, {place.Pos.y:F2})");
            Check(Near(Math.Abs(place.Axis.x), 1.0, 1e-3), W, "the label runs along the gully there (x)");
            Check(Near(place.AcrossM, 25.0, 0.05), W, "25 m across, got " + place.AcrossM);
            int oldOver = 0, newOver = 0, oldShown = 0, newShown = 0;
            for (float zoom = 1000f; zoom <= 1750f; zoom += 50f)
            {
                float nat = RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(zoom);
                float stroke = RunLabelRules.StrokeInside(PisteMapRules.FallbackLineScale(zoom));
                // r48's rule (the chord at the middle only): shown at every zoom of the field sweep, and the text runs over the outline
                if (RunLabelRules.FitLabel(nat, textW, textH, 500f, place.AcrossM, stroke, false, out float so))
                {
                    oldShown++;
                    if (!BarInside(gully, place, so, textW, textH, stroke))
                        oldOver++;
                }
                if (RunLabelRules.FitLabel(nat, textW, textH, 500f, place.Profile, stroke, false, out float sn))
                {
                    newShown++;
                    if (!BarInside(gully, place, sn, textW, textH, stroke))
                        newOver++;
                }
            }
            Check(oldShown == 16 && oldOver == 16, W, $"the field case: r48's fit shows the name at all 16 zooms 1000-1750 and it runs over the outline at {oldOver} of {oldShown}");
            Check(newOver == 0, W, $"r55: a shown name never runs over the outline (over at {newOver} of {newShown})");
            Check(newShown > 0 && newShown < 16, W, $"r55: shrunk at the close zooms, hidden in the wide view ({newShown} of 16 shown)");
            float nat18 = RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(1800f);
            float stroke18 = RunLabelRules.StrokeInside(PisteMapRules.FallbackLineScale(1800f));
            Check(!RunLabelRules.FitLabel(nat18, textW, textH, 500f, place.Profile, stroke18, false, out _), W, "1800: hidden, as in the field");

            // A straight trail: the profile fit is r48's fit (the middle sample is half the chord).
            var straight = new[] { new float2(-250f, -12.5f), new float2(250f, -12.5f), new float2(250f, 12.5f), new float2(-250f, 12.5f) };
            RunLabelRules.LabelPlace sp = RunLabelRules.Place(straight, new float2(0f, 3f));
            Check(sp.HasAxis && Near(sp.Pos.y, 0.0, 1e-3) && sp.Profile.Known, W, "straight trail: centered, with a profile");
            for (float zoom = 1000f; zoom <= 1800f; zoom += 100f)
            {
                float nat = RunLabelRules.NameScaleK * RunLabelRules.VanillaLabelScale(zoom);
                float stroke = RunLabelRules.StrokeInside(PisteMapRules.FallbackLineScale(zoom));
                bool a = RunLabelRules.FitLabel(nat, textW, textH, 500f, sp.AcrossM, stroke, false, out float s1);
                bool b = RunLabelRules.FitLabel(nat, textW, textH, 500f, sp.Profile, stroke, false, out float s2);
                Check(a == b && Near(s1, s2, 1e-3), W, $"straight trail at {zoom}: the same fit ({a} {s1:F4} / {b} {s2:F4})");
            }
            // A text longer than the run's room ends hides (the profile ends one sample past half the extent).
            Check(RunLabelRules.ClearOver(sp.Profile, 1000f) == 0f, W, "a text reaching past the run has no room");

            // The spot off the run: a square run (no direction, as wide as long) whose catalog center lies outside it. r48 kept the old rule
            // there (no cap across): the name sat off the run or on its outline. r55: it moves to the deepest point.
            var square = new[] { new float2(0f, 0f), new float2(100f, 0f), new float2(100f, 100f), new float2(0f, 100f) };
            Check(!RunLabelRules.AcrossAt(square, new float2(150f, 50f), false, new float2(1f, 0f), out _, out _), W, "r48: (150, 50) is off the run");
            RunLabelRules.LabelPlace off = RunLabelRules.Place(square, new float2(150f, 50f));
            Check(!off.OffRun && RingMath.Inside(square, off.Pos) && RunLabelRules.EdgeDistance(square, off.Pos) > 45f, W,
                  $"off the run: moved to the deepest point, got ({off.Pos.x:F1}, {off.Pos.y:F1})");
            Check(Near(off.AcrossM, 2.0 * RunLabelRules.EdgeDistance(square, off.Pos), 0.5), W, "and its room is measured there");
            RunLabelRules.LabelPlace edge = RunLabelRules.Place(square, new float2(99.5f, 50f));
            Check(RunLabelRules.EdgeDistance(square, edge.Pos) > 45f, W, $"a spot on the outline: moved to the deepest point, got ({edge.Pos.x:F1}, {edge.Pos.y:F1})");
            RunLabelRules.LabelPlace inner = RunLabelRules.Place(square, new float2(40f, 55f));
            Check(Near(inner.Pos.x, 40.0, 1e-4) && Near(inner.Pos.y, 55.0, 1e-4), W, "a spot with room (40 of the deepest 50 m): stays");
            Check(RunLabelRules.DeepestPoint(gully, out float2 gd, out float gdepth) && gdepth > 11.5f && gdepth <= 12.5f, W,
                  $"the gully's deepest point is about half its width from the sides ({gdepth:F2} m at ({gd.x:F1}, {gd.y:F1}))");
            // A bowl's ring has thousands of edges: the early stop finds exactly the point a full search finds.
            foreach (float2[] ring in new[] { gully, square, BowlRing(1200, 7), BowlRing(3000, 21) })
            {
                bool foundA = RunLabelRules.DeepestPoint(ring, out float2 pa, out float da), foundB = DeepestSlow(ring, out float2 pb, out float db);
                Check(foundA == foundB && pa.Equals(pb) && da == db, W, $"deepest point of a {ring.Length}-node ring: {pa} {da} = the full search {pb} {db}");
            }
            // Which names show: the open hub shows all; else a trail follows its ribbon and a bowl its measured snow.
            Check(RunLabelRules.NameShow(true, true, false, false, 0f) == 1f && RunLabelRules.NameShow(true, true, true, false, 0f) == 1f, W,
                  "hub open: a bare trail and a bare bowl show their names");
            Check(RunLabelRules.NameShow(false, true, false, false, 0.4f) == 0.4f && RunLabelRules.NameShow(false, true, true, false, 1f) == 0f &&
                  RunLabelRules.NameShow(false, true, true, true, 0f) == 1f, W, "hub closed: the trail follows its ribbon, the bowl its snow");
            Check(RunLabelRules.NameShow(false, false, true, false, 0f) == 1f, W, "snow on trails off: every name stays");
            Check(RunLabelRules.BowlHasSnow(true, float.NaN) && !RunLabelRules.BowlHasSnow(false, float.NaN) && !RunLabelRules.BowlHasSnow(false, 0f) &&
                  RunLabelRules.BowlHasSnow(false, 0.05f), W, "a bowl's name: open, or 5 cm measured; unknown = no");
            // A bad ring keeps the old rule.
            RunLabelRules.LabelPlace bad = RunLabelRules.Place(new[] { new float2(0f, 0f), new float2(1f, 0f) }, new float2(0f, 0f));
            Check(!bad.OffRun && bad.AcrossM == 0f && !bad.Profile.Known, W, "a bad ring: no cap, not hidden (the old rule)");
            RunLabelRules.LabelPlace none = RunLabelRules.Place(null, new float2(5f, 5f));
            Check(!none.OffRun && none.Pos.Equals(new float2(5f, 5f)), W, "no ring: the center, not hidden");
            // Wiring: the label system places with Place and fits with the profile, and an OffRun label never draws.
            string sys = Code("SkiRunLabelSystem.cs");
            Check(sys.Contains("RunLabelRules.Place(row.OutlineXZ") && sys.Contains("label.Profile, stroke") && sys.Contains("!label.OffRun &&"), W,
                  "SkiRunLabelSystem uses Place, the profile fit and OffRun");
            Check(sys.Contains("!ReferenceEquals(label.PlacedOutline, row.OutlineXZ)"), W, "a label is placed again only when its outline or center moved");
        }

        /// <summary>A bowl-like ring: a wavy circle of about 400 m walked in axis-aligned steps, as a coverage mask's outline.</summary>
        private static float2[] BowlRing(int steps, int seed)
        {
            var ring = new List<float2>();
            float2 last = default;
            for (int i = 0; i < steps; i++)
            {
                double t = 2.0 * Math.PI * i / steps, r = 400.0 + 60.0 * Math.Sin(3 * t + seed) + 25.0 * Math.Sin(11 * t);
                var p = new float2((float)(Math.Round(r * Math.Cos(t) / 3.5) * 3.5), (float)(Math.Round(0.7 * r * Math.Sin(t) / 3.5) * 3.5));
                if (i > 0 && p.Equals(last))
                    continue;
                if (i > 0 && p.x != last.x && p.y != last.y)
                    ring.Add(new float2(p.x, last.y));
                ring.Add(p);
                last = p;
            }
            return ring.ToArray();
        }

        /// <summary>DeepestPoint as a full search (every inside sample against every edge).</summary>
        private static bool DeepestSlow(float2[] ring, out float2 point, out float depth)
        {
            point = float2.zero;
            depth = 0f;
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            foreach (float2 v in ring)
            {
                lo = math.min(lo, v);
                hi = math.max(hi, v);
            }
            const int G = RunLabelRules.DeepGrid;
            float2 cell = (hi - lo) / G;
            bool found = false;
            for (int pass = 0; pass < 2; pass++)
            {
                float2 from = pass == 0 ? lo + 0.5f * cell : point - cell, size = pass == 0 ? cell : 2f * cell / G;
                for (int ix = 0; ix < G; ix++)
                    for (int iz = 0; iz < G; iz++)
                    {
                        float2 p = from + new float2(ix, iz) * size;
                        if (!RingMath.Inside(ring, p))
                            continue;
                        float dist = RunLabelRules.EdgeDistance(ring, p);
                        if (dist > depth)
                        {
                            depth = dist;
                            point = p;
                            found = true;
                        }
                    }
                if (!found)
                    return false;
            }
            return true;
        }

        /// <summary>A trail ring along an arc: spine (R sin t, R (1 - cos t)) for t in -deg..deg, `width` wide (left wall out, right wall back).</summary>
        private static float2[] Arc(float radius, float deg, float width)
        {
            int n = (int)(2 * deg) + 1;
            var ring = new float2[2 * n];
            for (int i = 0; i < n; i++)
            {
                double t = (-deg + i) * Math.PI / 180.0;
                var p = new float2((float)(radius * Math.Sin(t)), (float)(radius * (1.0 - Math.Cos(t))));
                var normal = new float2((float)-Math.Sin(t), (float)Math.Cos(t));
                ring[i] = p + normal * (0.5f * width);
                ring[2 * n - 1 - i] = p - normal * (0.5f * width);
            }
            return ring;
        }

        /// <summary>Shoelace centroid (the trail rows' center, RunSourceRules.Centroid, which this host does not link).</summary>
        private static float2 RingCentroid(float2[] ring)
        {
            double a2 = 0, cx = 0, cz = 0;
            for (int i = 0; i < ring.Length; i++)
            {
                float2 p = ring[i], q = ring[(i + 1) % ring.Length];
                double cr = (double)p.x * q.y - (double)q.x * p.y;
                a2 += cr;
                cx += (p.x + q.x) * cr;
                cz += (p.y + q.y) * cr;
            }
            return new float2((float)(cx / (3.0 * a2)), (float)(cz / (3.0 * a2)));
        }

        /// <summary>The oracle: the text bar at `scale` (half its length along the axis; across, half its height plus the gaps plus the
        /// outline's inner half, less 5 cm for the profile's sample spacing) lies inside the ring at every half meter.</summary>
        private static bool BarInside(float2[] ring, RunLabelRules.LabelPlace place, float scale, float textW, float textH, float stroke)
        {
            float2 d = math.normalize(place.Axis), side = new float2(-d.y, d.x);
            float half = 0.5f * textW * scale, band = 0.5f * textH * scale * (1f + 2f * RunLabelRules.GapFraction) + stroke - 0.05f;
            for (float a = -half; a <= half; a += 0.5f)
            {
                float2 p = place.Pos + d * a;
                if (!RingMath.Inside(ring, p + side * band) || !RingMath.Inside(ring, p - side * band))
                    return false;
            }
            return true;
        }

        /// <summary>A system file with the // comments removed ("" when missing, so every wiring check fails).</summary>
        private static string Code(string file)
        {
            string path = System.IO.Path.Combine("mod/SkiResortMod/Systems", file);
            if (!System.IO.File.Exists(path))
                return "";
            var sb = new System.Text.StringBuilder();
            foreach (string line in System.IO.File.ReadAllText(path).Split('\n'))
            {
                int c = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(c >= 0 ? line.Substring(0, c) : line).Append('\n');
            }
            return sb.ToString();
        }
    }
}
