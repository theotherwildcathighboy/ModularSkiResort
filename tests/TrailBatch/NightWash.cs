// The snow look: the night wash of the trail masts and the groomed corduroy.
//   TB-L1a..e  the wash: masts every MastSpacingM on alternating walls, three fanned spots each (TrailLightRules.WashOf), against the
//              old layout (90 m on one wall, three parallel spots): no dark gap on a 25 m trail, several times the light, no hot spot
//              brighter than the old one, the fan rotation equals the authored one at yaw 0, the side lamps turn to their own side
//   TB-L2a..c  the corduroy: the groomed mean is the brightest snow, the passes read (a soft step), the overlap seam is darker
//   TB-L3      the line of a load after the wash threw: it names that load (or the main menu) and the way back (a game restart)
//   TB-L9a..e  the October base: a closed trail whose guns build it draws thin patches (BuildShow), fringed toward its outline and
//              grayer (ThinTint); the islands past the built part break up; an open trail keeps its full sheet
// With TB_PREVIEW_DIR set, it writes the before / after night wash (plan view of a 30 m trail, 200 m) and the corduroy lit near and far.

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void NightWashTests()
        {
            R124Wash();
            R124Corduroy();
            WashOffLine();
            R124Thin();
            R124Previews();
        }

        // TB-L1
        private static void R124Wash()
        {
            TrailLightSpot oldSpot = TrailLightRules.Soft, wash = TrailLightRules.Wash;
            float h = TrailLightRules.MountStandardM, wall = TrailPropRules.EdgeOutsideM;
            float worstGain = float.MaxValue, worstP10 = float.MaxValue, worstHot = 0f;
            foreach (float width in new[] { 25f, 30f, 40f })
            {
                TrailLightRules.WashOf(oldSpot, h, width, 90f, wall, false, false, out float p10Old, out float meanOld, out float mostOld);
                TrailLightRules.WashOf(wash, h, width, TrailPropRules.MastSpacingM, wall, true, true, out float p10, out float mean, out float most);
                Console.WriteLine($"INFO  TB-L1 {width:0} m trail at {h:0} m masts: before p10 {p10Old:F2} / mean {meanOld:F2} / most {mostOld:F1} lux, " +
                                  $"after p10 {p10:F2} / mean {mean:F2} / most {most:F1} lux");
                worstGain = math.min(worstGain, mean / math.max(1e-3f, meanOld));
                worstHot = math.max(worstHot, most / math.max(1e-3f, mostOld));
                if (width <= 30f)
                    worstP10 = math.min(worstP10, p10);
                if (width == 25f)
                    Check(p10Old < 0.05f, "TB-L1a", $"before: a 25 m trail had dark gaps between the pools (10th percentile {p10Old:F3} lux)");
            }
            Check(worstP10 >= 1.5f, "TB-L1b", $"after: no dark gap on a 25-30 m trail, 9 in 10 points at {worstP10:F2} lux or more (the pools overlap)");
            Check(worstGain >= 4f, "TB-L1c", $"after: at least 4 x the light on the trail ({worstGain:F1} x the r118 mean)");
            Check(worstHot <= 1.0f, "TB-L1d", $"after: no spot brighter than the old brightest ({worstHot:F2} of it): an even wash, not new hot spots");
            quaternion q0 = TrailLightRules.SpotRotation(0f);
            float3 left = math.mul(TrailLightRules.SpotRotation(TrailLightRules.SpotYawDeg(-0.65f)), new float3(0f, 0f, 1f));
            float3 right = math.mul(TrailLightRules.SpotRotation(TrailLightRules.SpotYawDeg(0.65f)), new float3(0f, 0f, 1f));
            float3 mid = math.mul(q0, new float3(0f, 0f, 1f));
            Check(math.abs(q0.value.x - 0.21644f) < 1e-4f && math.abs(q0.value.w - 0.976296f) < 1e-4f && math.abs(q0.value.y) < 1e-6f &&
                  left.x < -0.5f && right.x > 0.5f && left.y < 0f && right.y < 0f && mid.z > 0.85f && TrailLightRules.SpotYawDeg(0f) == 0f, "TB-L1e",
                  $"the fan: yaw 0 is the authored rotation ({q0.value.x:F5}, {q0.value.w:F5}); the left lamp aims left ({left.x:F2}), the right one " +
                  $"right ({right.x:F2}), both still down");
        }

        // TB-L3
        private static void WashOffLine()
        {
            string later = TrailLightRules.WashOffLine(3), menu = TrailLightRules.WashOffLine(0);
            Check(later.StartsWith("TrailLights: ", StringComparison.Ordinal) && later.Contains("off since the failure in load 3") &&
                  later.EndsWith("it comes back after a game restart", StringComparison.Ordinal) && menu.Contains("since the failure at the main menu") &&
                  !menu.Contains("load 0"), "TB-L3", $"the wash-off line names the failed load and the restart: \"{later}\" / \"{menu}\"");
        }

        // TB-L2
        private static void R124Corduroy()
        {
            float3 g = TrailRibbonRules.GroomedLinear, s = TrailRibbonRules.SnowLinear;
            float lum(float3 c) => 0.2126f * c.x + 0.7152f * c.y + 0.0722f * c.z;
            Check(lum(g) >= 1.059f * lum(s) && lum(g) > lum(s * TrailRibbonRules.ChopShade) && g.z / g.x >= s.z / s.x - 1e-5f, "TB-L2a",
                  $"the groomed corduroy is the brightest snow (luminance {lum(g):F3} vs natural {lum(s):F3}) and never warmer (r144: the vanilla snow's hue)");
            float a = TrailRibbonRules.PassOf(0.25f * TrailRibbonRules.TileM), b = TrailRibbonRules.PassOf(0.75f * TrailRibbonRules.TileM);
            Check(math.abs(a - TrailRibbonRules.PassShade) < 1e-5f && math.abs(b + TrailRibbonRules.PassShade) < 1e-5f && a - b >= 0.03f, "TB-L2b",
                  $"the two passes differ by {100f * (a - b):F1} % in the middle of each (soft steps, not a hard stripe)");
            float seam = TrailRibbonRules.PassOf(0.5f * TrailRibbonRules.TileM), wrap = TrailRibbonRules.PassOf(0f), wrap2 = TrailRibbonRules.PassOf(TrailRibbonRules.TileM);
            Check(seam <= -TrailRibbonRules.PassSeamShade + 1e-5f && math.abs(wrap - wrap2) < 1e-5f && wrap <= -TrailRibbonRules.PassSeamShade + 1e-5f, "TB-L2c",
                  $"the overlap seam is {100f * -seam:F1} % darker and the tile wraps ({wrap:F4} = {wrap2:F4})");
        }

        /// <summary>The night wash of a straight 30 m trail over 200 m, plan view: before (90 m on the right wall, three parallel spots) or
        /// after (MastSpacingM on alternating walls, fanned). A snow tone times (night ambient + the light), clipped at white.</summary>
        private static void WashPng(string path, bool after)
        {
            const float pxPerM = 3f, width = 30f, lenM = 200f, margin = 15f;
            TrailLightSpot spot = after ? TrailLightRules.Wash : TrailLightRules.Soft;
            float spacing = after ? TrailPropRules.MastSpacingM : 90f, wall = TrailPropRules.EdgeOutsideM, h = TrailLightRules.MountStandardM;
            int w = (int)((width + 2f * margin) * pxPerM), hgt = (int)(lenM * pxPerM);
            var img = new byte[w * hgt * 4];
            for (int y = 0; y < hgt; y++)
                for (int x = 0; x < w; x++)
                {
                    float px = x / pxPerM - margin - 0.5f * width, pz = y / pxPerM + 200f;   // the trail spans px -15..15
                    bool inside = math.abs(px) <= 0.5f * width;
                    float lux = 0f;
                    for (int k = 0; k < (int)(600f / spacing); k++)
                    {
                        float mz = (k + 0.5f) * spacing;
                        if (math.abs(pz - mz) > 120f)
                            continue;
                        float side = after && (k & 1) == 1 ? 1f : -1f;
                        float mx = side * (0.5f * width + wall);
                        lux += TrailLightRules.MastLux(spot, h, (px - mx) * -side, (pz - mz) * -side, after);
                    }
                    float baseTone = inside ? 0.16f : 0.07f;
                    float v = math.saturate(baseTone + 0.09f * lux);
                    bool wallLine = math.abs(math.abs(px) - 0.5f * width) < 0.3f;
                    int o = (y * w + x) * 4;
                    img[o] = (byte)(wallLine ? 200 : v * 230f);
                    img[o + 1] = (byte)(wallLine ? 120 : v * 238f);
                    img[o + 2] = (byte)(wallLine ? 60 : v * 255f);
                    img[o + 3] = 255;
                }
            PngTopDown(path, img, w, hgt);
        }

        private static void R124Previews()
        {
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            WashPng(Path.Combine(dir, "r124-wash-before.png"), false);
            WashPng(Path.Combine(dir, "r124-wash-after.png"), true);
            const int n = 256;
            byte[] ca = TrailRibbonRules.CorduroyAlbedo(n), cn = TrailRibbonRules.CorduroyNormal(n);
            TexLitPng(Path.Combine(dir, "r124-corduroy-lit-near.png"), ca, cn, n, 2, 1);
            TexLitPng(Path.Combine(dir, "r124-corduroy-lit-far.png"), ca, cn, n, 8, 8);
            RibbonPlan full = OctoberPlan(1f), thin = OctoberPlan(TrailRibbonRules.BuildShow);
            PlanPng(Path.Combine(dir, "r124-october-before.png"), full, 2f);
            PlanPng(Path.Combine(dir, "r124-october-after.png"), thin, 2f);
            Console.WriteLine("INFO  TB-L r124 previews written (night wash before / after, corduroy near / far, October base before / after)");
        }

        /// <summary>The October case: a 30 m trail, 400 m long, closed while its guns build it: 0.5 m of made snow on its first 300 m,
        /// bare below except two 15 m stretches the lowest guns reached (the islands past the built part).</summary>
        private static RibbonPlan OctoberPlan(float show)
        {
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 400f), 30f);
            Func<float, RibbonSegment> seg = at =>
                at < 300f || (at >= 330f && at < 345f) || (at >= 370f && at < 385f) ? Seg(0.5f) : Seg(0f);
            return TrailRibbonRules.Lay(s, seg, null, 7u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), show);
        }

        // TB-L9
        private static void R124Thin()
        {
            float b = TrailRibbonRules.BuildShow, hour = 1f;
            float down = TrailRibbonRules.NextShow(1f, false, true, hour), downAll = TrailRibbonRules.NextShow(down, false, true, 5f);
            float up = TrailRibbonRules.NextShow(0f, false, true, hour), upAll = TrailRibbonRules.NextShow(up, false, true, 5f);
            Check(math.abs(down - (1f - 1f / TrailRibbonRules.DissolveGameHours)) < 1e-5f && downAll == b && up > 0f && up < b && upAll == b &&
                  TrailRibbonRules.FirstShow(false, true) == b && TrailRibbonRules.NextShow(b, true, true, 0f) == 1f, "TB-L9a",
                  $"a closed trail whose base is being built moves to BuildShow {b} (from 1 at {down:F2} after an hour, from 0 at {up:F2}) and " +
                  "takes it at first sight; it opens to the full sheet at once");
            RibbonPlan full = OctoberPlan(1f), thin = OctoberPlan(b);
            double fullMid = DrawnArea(full, new float2(-15f, 50f), new float2(15f, 250f));
            double thinMid = DrawnArea(thin, new float2(-15f, 50f), new float2(15f, 250f));
            double share = thinMid / math.max(1e-6, fullMid);
            Console.WriteLine($"INFO  TB-L9 October base: drawn {thinMid:F0} of {fullMid:F0} m2 on the built part ({share:P0})");
            Check(share > 0.30 && share < 0.70, "TB-L9b",
                  $"the built part of a closed trail is thin patches over the grass, not a sheet: {share:P0} of the full trail's drawn area");
            double center = DrawnArea(thin, new float2(-5f, 50f), new float2(5f, 250f)) / 10.0;
            double edge = (DrawnArea(thin, new float2(-15f, 50f), new float2(-12f, 250f)) + DrawnArea(thin, new float2(12f, 50f), new float2(15f, 250f))) / 6.0;
            double fullEdge = (DrawnArea(full, new float2(-15f, 50f), new float2(-12f, 250f)) + DrawnArea(full, new float2(12f, 50f), new float2(15f, 250f))) / 6.0;
            Console.WriteLine($"INFO  TB-L9 October edge: outer 3 m {edge:F1} m2 per m of width, middle {center:F1}; full trail outer 3 m {fullEdge:F1}");
            Check(edge < 0.35 * center && fullEdge > 0.6 * fullMid / 30.0, "TB-L9c",
                  $"the thin snow fades toward the outline (outer 3 m: {edge:F1} m2 per m of width against {center:F1} in the middle), while a full " +
                  $"trail keeps its edge ({fullEdge:F1} against {fullMid / 30.0:F1})");
            double fullIsl = DrawnArea(full, new float2(-15f, 320f), new float2(15f, 400f)), thinIsl = DrawnArea(thin, new float2(-15f, 320f), new float2(15f, 400f));
            Console.WriteLine($"INFO  TB-L9 October islands: drawn {thinIsl:F0} m2, full sheet {fullIsl:F0} m2");
            Check(fullIsl > 300.0 && thinIsl < 0.6 * fullIsl, "TB-L9d",
                  $"the stretches past the built part that the lowest guns reached are patches ({thinIsl:F0} m2), not two whole islands ({fullIsl:F0} m2)");
            float3 t = TrailRibbonRules.ThinTint(b), n = TrailRibbonRules.ThinTint(1f);
            float3 snow = TrailRibbonRules.SnowLinear * t;
            float blueOld = TrailRibbonRules.SnowLinear.z / TrailRibbonRules.SnowLinear.x;
            float lumT = 0.2126f * t.x + 0.7152f * t.y + 0.0722f * t.z;
            Check(math.all(n == new float3(1f, 1f, 1f)) && TrailRibbonRules.ThinFringe(1f, 0f) == 1f && TrailRibbonRules.ThinFringe(1f, 3f) == 1f &&
                  lumT < 0.9f && snow.z / snow.x >= blueOld && snow.z / snow.x < 1.05f * blueOld,
                  "TB-L9e", $"thin snow is grayer ({lumT:P0} of the light) and never warmer than snow (r144; blue / red {snow.z / snow.x:F2} against {blueOld:F2}); a full trail keeps its color and its edge");
        }
    }
}
