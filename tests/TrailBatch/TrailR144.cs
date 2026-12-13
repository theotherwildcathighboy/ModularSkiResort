// r144: the snow look as a human sees it, all seasons.
//   TB-V1a..c  color: the groomed corduroy keeps the vanilla snow's hue (never warmer), brighter; chop is SnowLinear; the thin-snow
//              and wet tints are grayer, never warmer than the snow (blue / red at least the snow's)
//   TB-V2a..d  wear patches: the chop noise is turned against the lattice and long along the fall line; the chop leans to the middle
//              (mean kept); the patch tone step is at most 7 %; the sheen step at most 0.03
//   TB-V3a..c  the October base: a closed trail built to a meter draws the full sheet, the thin base keeps its patches (TB-L9)
//   TB-V4a..d  spring: a warm day frays the edges of a deep pack too (D10); thin snow keeps the middle of a narrow connector (no
//              dashed line); a cat track closes at the morning check out of the open season when no piste is open, never in lift hours;
//              (the "closed: thin snow" event only in the open season: ResortBatch RD-10)
// With TB_PREVIEW_DIR set, it writes the r144 previews (toned plan views: surface means in sRGB under one flat light, on a brown
// ground or on vanilla snow).

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void R144Tests()
        {
            R144Color();
            R144Wear();
            R144October();
            R144Spring();
            R144Previews();
        }

        private static float Lum(float3 c) => 0.2126f * c.x + 0.7152f * c.y + 0.0722f * c.z;

        // TB-V1
        private static void R144Color()
        {
            float3 s = TrailRibbonRules.SnowLinear, g = TrailRibbonRules.GroomedLinear, chop = s * TrailRibbonRules.ChopShade;
            float hueS = s.z / s.x, hueG = g.z / g.x;
            Check(math.abs(hueG - hueS) < 1e-4f && math.abs(g.y / g.x - s.y / s.x) < 1e-4f && Lum(g) > Lum(chop) && Lum(g) > Lum(s), "TB-V1a",
                  $"the corduroy keeps the vanilla snow's hue (blue / red {hueG:F3} = {hueS:F3}; was {1.05f / 1.10f * hueS:F3}, the warmest snow) and is the brightest");
            Check(TrailRibbonRules.ChopShade == 1f, "TB-V1b", "chop averages SnowLinear itself");
            bool cool = true;
            string worst = "";
            for (int i = 0; i <= 10; i++)
            {
                float k = i / 10f;
                float3 t = TrailRibbonRules.ThinTint(1f - k * (1f - TrailRibbonRules.BuildShow)) * TrailRibbonRules.WetTint(k);
                float3 c = s * t;
                if (c.z / c.x < hueS - 1e-4f || c.y / c.x < s.y / s.x - 1e-4f || math.any(t > 1f + 1e-5f))
                {
                    cool = false;
                    worst = $" at {k:F1}: {c}";
                }
            }
            Check(cool, "TB-V1c", $"the thin-snow and wet tints only gray the snow, never warm it (blue / red and green / red at least the snow's, no channel brightened){worst}");
        }

        // TB-V2
        private static void R144Wear()
        {
            // the chop noise's sides follow no lattice row: along the trail the change between neighbors is the same in both axes' frames
            uint seed = 7u;
            double alongVar = 0.0, acrossVar = 0.0;
            int n = 0;
            for (float a = 0f; a < 400f; a += 2f)
                for (float o = -15f; o <= 15f; o += 2f)
                {
                    float v = TrailRibbonRules.WearNoise(a, o, seed);
                    float va = TrailRibbonRules.WearNoise(a + 2f, o, seed), vo = TrailRibbonRules.WearNoise(a, o + 2f, seed);
                    alongVar += (va - v) * (va - v);
                    acrossVar += (vo - v) * (vo - v);
                    n++;
                }
            double ratio = math.sqrt(acrossVar / alongVar);
            Console.WriteLine($"INFO  TB-V2 chop noise: change across / along per 2 m = {ratio:F2} (the patches' length / width)");
            Check(ratio > 1.8 && ratio < 3.5, "TB-V2a", $"chop patches run long down the fall line: {ratio:F2} x faster change across than along");
            float t0 = TrailRibbonRules.TurnedNoise(30f, 10f, 0f, 5u), t1 = TrailRibbonRules.TurnedNoise(30f, 10f, TrailRibbonRules.StateNoiseTurnRad, 5u);
            Check(TrailRibbonRules.StateNoiseTurnRad > 0.3f && TrailRibbonRules.StateNoiseTurnRad < 1.2f && t0 == TrailRibbonRules.PatchNoise(30f, 10f, 5u) && t1 != t0,
                  "TB-V2b", "the lattice is turned against the trail's axes (no near-rectangular stickers)");
            // the lean to the middle keeps the share and never leaves 0..1
            bool kept = true, bounded = true;
            foreach (float w in new[] { 0.1f, 0.25f, 0.5f, 0.75f, 0.95f })
            {
                double sum = 0.0;
                const int k = 2001;
                for (int i = 0; i < k; i++)
                {
                    float u = -1f + 2f * i / (k - 1);
                    float x = TrailRibbonRules.CenterLean(w, u, TrailRibbonRules.WearCenterGain);
                    bounded &= x >= -1e-5f && x <= 1f + 1e-5f;
                    sum += x;
                }
                kept &= math.abs(sum / k - w) < 2e-3;
            }
            float mid = TrailRibbonRules.CenterLean(0.5f, 0f, TrailRibbonRules.WearCenterGain), wall = TrailRibbonRules.CenterLean(0.5f, 1f, TrailRibbonRules.WearCenterGain);
            Check(kept && bounded && mid > 0.65f && wall < 0.25f && TrailRibbonRules.CenterLean(1f, 1f, 0.35f) == 1f && TrailRibbonRules.CenterLean(0f, 0f, 0.35f) == 0f,
                  "TB-V2c", $"chop leans to the middle (half worn: {mid:P0} in the middle, {wall:P0} at the walls), the trail's share kept, 0 and 1 as they are");
            // on a laid trail: more chop in the middle third than in the outer thirds
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 400f), 30f);
            double midA = 0.0, outA = 0.0, midAll = 0.0, outAll = 0.0;
            foreach (uint sd in new[] { 13u, 29u, 41u, 57u })
            {
                RibbonPlan p = TrailRibbonRules.Lay(s, _ => Seg(1f, wear: 0.5f), null, sd);
                midA += SurfaceArea(p, TrailRibbonRules.SurfacePacked, new float2(-5f, 30f), new float2(5f, 370f));
                midAll += DrawnArea(p, new float2(-5f, 30f), new float2(5f, 370f));
                outA += SurfaceArea(p, TrailRibbonRules.SurfacePacked, new float2(-15f, 30f), new float2(-10f, 370f)) +
                        SurfaceArea(p, TrailRibbonRules.SurfacePacked, new float2(10f, 30f), new float2(15f, 370f));
                outAll += DrawnArea(p, new float2(-15f, 30f), new float2(-10f, 370f)) + DrawnArea(p, new float2(10f, 30f), new float2(15f, 370f));
            }
            double midS = midA / midAll, outS = outA / math.max(1.0, outAll);
            Console.WriteLine($"INFO  TB-V2 half worn: chop {midS:P0} of the middle 10 m, {outS:P0} of the outer 5 m each side");
            Check(midS > outS + 0.25, "TB-V2d", $"skiers chop the middle first: {midS:P0} of the middle, {outS:P0} of the outer strips");
            float step = Lum(TrailRibbonRules.GroomedLinear) / Lum(TrailRibbonRules.SnowLinear * TrailRibbonRules.ChopShade) - 1f;
            float sheen = TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceGroomed) - TrailRibbonRules.Smoothness(TrailRibbonRules.SurfacePacked);
            Check(step > 0.02f && step <= 0.07f && math.abs(sheen) <= 0.03f, "TB-V2e",
                  $"a worn patch is a {step:P1} tone step (was 11 %) and a {sheen:F2} sheen step (was 0.05): a soft change, not a sticker");
        }

        // TB-V3
        private static void R144October()
        {
            float thin = TrailRibbonRules.BuildTarget(0.5f), deep = TrailRibbonRules.BuildTarget(1.04f), mid = TrailRibbonRules.BuildTarget(0.8f);
            Check(thin == TrailRibbonRules.BuildShow && deep == 1f && mid > thin && mid < 1f && TrailRibbonRules.BuildTarget(float.NaN) == TrailRibbonRules.BuildShow,
                  "TB-V3a", $"a closed trail being built draws BuildShow on a thin base (0.5 m: {thin}), {mid:F2} at 0.8 m, the full sheet on a meter ({deep})");
            float first = TrailRibbonRules.FirstShow(false, true, 1.04f), grow = TrailRibbonRules.NextShow(TrailRibbonRules.BuildShow, false, true, 1f, 1.04f),
                  all = TrailRibbonRules.NextShow(grow, false, true, 5f, 1.04f), gone = TrailRibbonRules.NextShow(1f, false, false, 5f, 1.04f);
            Check(first == 1f && grow > TrailRibbonRules.BuildShow && grow < 1f && all == 1f && gone == 0f &&
                  TrailRibbonRules.FirstShow(false, true, 0.5f) == TrailRibbonRules.FirstShow(false, true), "TB-V3b",
                  $"the October night: a meter of made snow on a closed trail is a white sheet at first sight; a patchy one grows to it ({grow:F2} after an hour); " +
                  "a closed trail with no snow being made still dissolves; the thin base is unchanged (TB-L9)");
            float3 tint = TrailRibbonRules.ThinTint(deep);
            Check(math.all(tint == new float3(1f, 1f, 1f)), "TB-V3c", "the full sheet takes no thin-snow gray");
        }

        // TB-V4
        private static void R144Spring()
        {
            float floor = TrailSnowRules.MeltEdgeFloor;
            int apr = (int)math.round(TrailSnowRules.MeltOf(TrailSnowRules.MeltWarmFullC, 1.7f) * TrailSnowRules.MeltSteps),
                apr2 = (int)math.round(TrailSnowRules.MeltOf(2f, 2.4f) * TrailSnowRules.MeltSteps),
                cold = (int)math.round(TrailSnowRules.MeltOf(0f, 1.7f) * TrailSnowRules.MeltSteps);
            Check(apr >= 1 && apr2 >= 1 && cold == 0 && TrailSnowRules.MeltOf(TrailSnowRules.MeltWarmFullC, 0.5f) == 1f, "TB-V4a",
                  $"D10: a warm April afternoon frays a 166-259 cm pack (melt step {apr} of {TrailSnowRules.MeltSteps} at 1.7 m, {apr2} at 2.4 m and 2 C; " +
                  $"floor {floor}); a cold day none; a thin pack the full melt");
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            float melt = apr / (float)TrailSnowRules.MeltSteps;
            RibbonPlan dry = TrailRibbonRules.Lay(s, _ => Seg(1.7f), null, 7u);
            RibbonPlan wet = TrailRibbonRules.Lay(s, _ => Seg(1.7f), null, 7u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), 1f, melt);
            double edgeDry = DrawnArea(dry, new float2(-16f, 20f), new float2(-11f, 280f)) + DrawnArea(dry, new float2(11f, 20f), new float2(16f, 280f));
            double edgeWet = DrawnArea(wet, new float2(-16f, 20f), new float2(-11f, 280f)) + DrawnArea(wet, new float2(11f, 20f), new float2(16f, 280f));
            Console.WriteLine($"INFO  TB-V4 April deep pack: outer 5 m drawn {edgeWet:F0} m2 (cold day {edgeDry:F0} m2), melt {melt:F2}");
            Check(edgeWet < 0.93 * edgeDry && edgeWet > 0.5 * edgeDry, "TB-V4b",
                  $"the deep pack's edge recedes and frays on a warm day ({edgeWet:F0} of {edgeDry:F0} m2 in the outer 5 m), the trail stays a trail");
            // the narrow connector on thin snow: the middle is drawn much more often than the trail's mean share (a strip, not dashes)
            TrailShape c = TrailRules.Line(float2.zero, new float2(0f, 300f), 10f);
            double midHit = 0.0, area = 0.0, wide = 0.0;
            uint[] seeds = { 17u, 23u, 31u, 47u };
            foreach (uint sd in seeds)
            {
                RibbonPlan p = TrailRibbonRules.Lay(c, _ => Seg(0.12f), null, sd);
                midHit += DrawnArea(p, new float2(-2f, 15f), new float2(2f, 285f)) / (4.0 * 270.0);   // the middle 4 m (triangle centers)
                area += DrawnArea(p, new float2(-6f, 15f), new float2(6f, 285f)) / (10.0 * 270.0);
            }
            midHit /= seeds.Length;
            area /= seeds.Length;
            float cover = TrailRibbonRules.Cover(0.12f);
            Console.WriteLine($"INFO  TB-V4 10 m connector at 0.12 m (cover {cover:F2}): the middle drawn {midHit:P0}, the trail {area:P0}");
            Check(midHit > area + 0.15 && math.abs(area - cover) < 0.12, "TB-V4c",
                  $"a narrow connector on thin snow keeps its middle ({midHit:P0} against {area:P0} of its area, the area still the depth's cover {cover:P0})");
            foreach (float w in new[] { 30f })
            {
                float wideShare = TrailRibbonRules.ThinCenter(0.5f, 0f, 0.5f * w);
                wide = wideShare;
            }
            Check(wide == 0.5 && TrailRibbonRules.ThinCenter(1f, 0f, 5f) == 1f && TrailRibbonRules.ThinCenter(0.5f, 0f, 5f) > 0.6f, "TB-V4d",
                  "a wide trail keeps its thin-snow patches as they were; a full share is untouched");
            // the cat track: closes at the morning check out of the open season once no piste is open; the day log stays quiet
            Check(TrailSnowRules.CatTrackCloses(true, true, false, true) && !TrailSnowRules.CatTrackCloses(true, false, false, true) &&
                  !TrailSnowRules.CatTrackCloses(true, true, true, true) && !TrailSnowRules.CatTrackCloses(true, true, false, false) &&
                  !TrailSnowRules.CatTrackCloses(false, true, false, true) && TrailSnowRules.MorningCheckHour < 9.0, "TB-V4e",   // 9.0 = SkiResortDayRules.LiftsOpenHour (ResortBatch RD-10)
                  "a cat track out of the open season closes at the morning check when no piste is open (not in season, not while a piste runs, never a piste), " +
                  "before the lifts open (no thin-snow event)");
        }

        // ---- previews ------------------------------------------------------------------------------------------------------------

        /// <summary>The October base's shown share for a closed trail built to <paramref name="depthM"/> (r144: by depth).</summary>
        private static float R144OctShow(float depthM) => TrailRibbonRules.FirstShow(false, true, depthM);

        /// <summary>The melt look of a warm April afternoon on a <paramref name="depthM"/> pack (stepped as the ribbon draws it).</summary>
        private static float R144AprMelt(float depthM) =>
            math.round(TrailSnowRules.MeltOf(TrailSnowRules.MeltWarmFullC, depthM) * TrailSnowRules.MeltSteps) / TrailSnowRules.MeltSteps;

        private static float R144Chop => TrailRibbonRules.ChopShade;

        private static void R144Previews()
        {
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            string tag = Environment.GetEnvironmentVariable("TB_PREVIEW_TAG") ?? "now";
            // a busy run: 40 m x 260 m, wear 55 % (the 1400 shot), toned
            TrailShape busy = TrailRules.Line(float2.zero, new float2(0f, 260f), 40f);
            RibbonPlan pb = TrailRibbonRules.Lay(busy, _ => Seg(1.2f, true, false, 0.55f), null, 31u);
            TonePng(Path.Combine(dir, $"r144-busy-{tag}.png"), pb, 1f, 0f, false);
            // a narrow connector on thin snow: 10 m x 300 m, 0.12 m deep (cover about a third), on the brown ground
            TrailShape conn = TrailRules.Line(float2.zero, new float2(0f, 300f), 10f);
            RibbonPlan pc = TrailRibbonRules.Lay(conn, _ => Seg(0.12f), null, 17u);
            TonePng(Path.Combine(dir, $"r144-connector-{tag}.png"), pc, 1f, 0f, false);
            // the October night: a closed trail built to 1.04 m, guns on (E-runsnow-oct-2300)
            float oct = R144OctShow(1.04f);
            TrailShape oc = TrailRules.Line(float2.zero, new float2(0f, 260f), 30f);
            RibbonPlan po = TrailRibbonRules.Lay(oc, _ => Seg(1.04f), null, 7u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), oct);
            TonePng(Path.Combine(dir, $"r144-october-{tag}.png"), po, oct, 0f, false);
            // April: a 1.7 m pack on a warm afternoon (C-runsnow-apr-1530: 166-213 cm, no fray seen)
            float apr = R144AprMelt(1.7f);
            RibbonPlan pa = TrailRibbonRules.Lay(oc, _ => Seg(1.7f), null, 7u, true, default(SlideLook), default(RibbonEnd), default(RibbonEnd), 1f, apr);
            TonePng(Path.Combine(dir, $"r144-april-{tag}.png"), pa, 1f, apr, false);
            // the winter edge against vanilla snow
            RibbonPlan pw = TrailRibbonRules.Lay(oc, _ => Seg(1.2f), null, 7u);
            TonePng(Path.Combine(dir, $"r144-winter-edge-{tag}.png"), pw, 1f, 0f, true, new float2(-25f, 60f), new float2(25f, 160f));
            Console.WriteLine($"INFO  TB-S r144 previews written ({tag}): busy run, narrow connector, October base (show {oct:F2}), April deep pack " +
                              $"(melt {apr:F2}), winter edge");
        }

        /// <summary>A toned plan view: each surface at its texture mean (linear, x the thin and wet tints of the ribbon's property block)
        /// under one flat white light, in sRGB, on a brown ground or on vanilla snow (SnowLinear x 0.97, the terrain snow's shading).</summary>
        private static void TonePng(string path, RibbonPlan p, float show, float melt, bool onSnow, float2? from = null, float2? to = null)
        {
            Bounds(p, from, to, out float2 lo, out float2 hi);
            const float pxPerM = 3f;
            const int pad = 6;
            int w = (int)math.ceil((hi.x - lo.x) * pxPerM) + 2 * pad, h = (int)math.ceil((hi.y - lo.y) * pxPerM) + 2 * pad;
            var img = new byte[w * h * 4];
            float3 ground = onSnow ? TrailRibbonRules.SnowLinear * 0.97f : new float3(0.10f, 0.075f, 0.05f);
            byte[] g = Srgb(ground);
            for (int i = 0; i < img.Length; i += 4)
            {
                img[i] = g[0]; img[i + 1] = g[1]; img[i + 2] = g[2]; img[i + 3] = 255;
            }
            float3 tint = TrailRibbonRules.WetTint(melt) * TrailRibbonRules.ThinTint(show);
            float3[] mean =
            {
                TrailRibbonRules.GroomedLinear, TrailRibbonRules.SnowLinear * R144Chop, TrailRibbonRules.IceLinear,
                new float3(TrailRibbonRules.DebrisAlbedoMean), TrailRibbonRules.SnowLinear,
            };
            var tone = new byte[mean.Length][];
            for (int s = 0; s < mean.Length; s++)
                tone[s] = Srgb(mean[s] * tint);
            RasterTop(p, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
            {
                int o = (y * w + x) * 4;
                img[o] = tone[s][0]; img[o + 1] = tone[s][1]; img[o + 2] = tone[s][2];
            });
            PngTopDown(path, img, w, h);
        }

        private static byte[] Srgb(float3 lin)
        {
            float E(float c) => c <= 0.0031308f ? 12.92f * c : 1.055f * math.pow(c, 1f / 2.4f) - 0.055f;
            lin = math.saturate(lin);
            return new[] { (byte)math.round(E(lin.x) * 255f), (byte)math.round(E(lin.y) * 255f), (byte)math.round(E(lin.z) * 255f) };
        }
    }
}
