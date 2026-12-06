// PB-water (T352c, docs research 1.1 T352-DESIGN sections 3, 9, 10): water on the painting. Two variants of the Ash Flat fixture
// (Fixture.WaterLake: a still lake on the plain east of Lift 2's base, frozen white-blue in the winter painting; Fixture.WaterRiver: an
// open river over the plain west of the resort), painted at the fixture's auto view:
// - W-grid: the loader's surface is flat: every wet cell's height is the water surface (the game's HeightsJob: terrain + depth).
// - W-on: every ground pixel whose plan point lies in full water (the fixture's own depth at least 1.6 m, past the soft shore) is water
//   (coverage 0.98 and up), and enough of the water is in view to judge (at least 400 px).
// - W-off: no ground pixel whose plan point and its 12 m neighborhood are dry carries water.
// - W-shore: the shore's soft edge (coverage 0.98 to 0.02 along rays from the lake's center, across the river) is 2..40 m wide.
// - W-ice: no speckle on the water: the interior's mean local luma deviation (|px - 3x3 mean|) is at most SpeckleMax on ice and
//   GlintMax on open water (its light streaks); W-on and W-off judge pixels where the main grid alone decides (InMainCore); the lake reads ice (mean luma 170 and up, blue over red 8 and up) and the river open water (mean luma 165 or less,
//   blue over red 15 and up, and 25 luma darker than the ice).
// - W-obj: no filler tree on water; the forest mass leaves the water's interior untouched (Massed against Ground).
// - PB-P1 on both: the port paints the host's bytes with water.
// Without water (the fixture, Corwen) the painting is unchanged: PR-9 and the T352c before / after renders.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class WaterGate
    {
        /// <summary>The largest mean local luma deviation (|px - 3x3 mean|) on the water's interior: the snow's brush and fine grain
        /// (PanoramaRules Surface Brush, Fine) on ice would read 3 and up at the panel size; a flat sheet with soft streaks stays near 1.</summary>
        public const float SpeckleMax = 1.5f;
        /// <summary>The same on open water, whose light streaks are meant (PanoramaRules.WaterStreaks): soft bands, not a speckle. The value
        /// follows the river's size on the screen: T352d's foreground band zooms the fixture out (5,624 -> 5,054 interior px) and the same
        /// streaks read 3.68 -> 4.05 (4.44 with a 0.06 band share; the 3x crops look the same). The bound moves with that framing range.</summary>
        public const float GlintMax = 4.6f;

        /// <summary>A plan point where the main grid alone decides (inside it by more than FadeM + 8 m).</summary>
        private static bool InMainCore(Field f, float x, float z)
        {
            float m = f.FadeM + 8f;
            return f.M != null && x >= f.MMinX + m && z >= f.MMinZ + m && x <= f.MMinX + (f.MCols - 1) * f.MCell - m && z <= f.MMinZ + (f.MRows - 1) * f.MCell - m;
        }

        private static float Luma(float[] img, int i) => 0.299f * img[3 * i] + 0.587f * img[3 * i + 1] + 0.114f * img[3 * i + 2];

        public static void Run(string outDir, float az, Action<bool, string, string> check, Action<string> info)
        {
            float iceLuma = -1f;
            foreach (int water in new[] { Fixture.WaterLake, Fixture.WaterRiver })
            {
                string name = water == Fixture.WaterLake ? "lake" : "river";
                string dir = Path.Combine(outDir, "fixture-" + name);
                Fixture.Write(dir, water);
                Scene scene = Scene.Load(dir);
                scene.SmoothTrails();
                Field f = scene.Field();

                // W-grid: the surface is flat
                int wet = 0, still = 0, off = 0;
                float worst = 0f;
                foreach (HeightGrid g in new[] { scene.Main, scene.Back })
                    for (int i = 0; i < g.H.Length; i++)
                        if (g.W[i] != 0f)
                        {
                            wet++;
                            still += g.W[i] > 0f ? 1 : 0;
                            float e = math.abs(g.H[i] - Fixture.WaterSurfaceM);
                            worst = math.max(worst, e);
                            off += e > 0.001f ? 1 : 0;
                        }
                info($"PB-water {name}: {wet:N0} wet cells ({still:N0} still), surface off by {worst:F4} m at most");
                check(wet > 500 && off == 0, "PB-water", $"{name}: every wet cell's height is the flat water surface ({off} off)");
                check(water == Fixture.WaterLake ? still == wet : still == 0, "PB-water", $"{name}: the codes say {(water == Fixture.WaterLake ? "still" : "open")} water");

                // the painting
                Prepared prep = Prepared.Of(scene);
                ViewResult r = Renderer.Render(prep, az, 1024, 1024);
                int w = r.V.Width, h = r.V.Height;
                File.WriteAllBytes(Path.Combine(outDir, $"pano-{name}-auto-1024.png"), Png.EncodeRgb(Renderer.ToRgb(r.Img), w, h));
                int full = 0, fullWet = 0, dry = 0, dryWet = 0;
                float waterMinOnFull = 1f;
                double sr = 0, sg = 0, sb = 0, iceDev = 0, snowDev = 0;
                int interior = 0, snow = 0, dark = 0, deep = 0;
                float hitOff = 0f;
                for (int y = 1; y < h - 1; y++)
                    for (int x = 1; x < w - 1; x++)
                    {
                        int i = y * w + x;
                        if (PanoramaRules.IsSky(r.Depth[i]))
                            continue;
                        float wx = r.Wx[i], wz = r.Wz[i];
                        if (!InMainCore(f, wx, wz))
                            continue;   // the backdrop's 32 m cells and the fade into them carry water coarsely by design
                        float d = Fixture.DepthAt(water, wx, wz);
                        float cov = r.WaterPx[i];
                        if (d >= 1.6f)
                        {
                            full++;
                            fullWet += cov >= 0.98f ? 1 : 0;
                            waterMinOnFull = math.min(waterMinOnFull, cov);
                        }
                        else if (d <= 0f)
                        {
                            bool near = false;
                            for (int k = 0; k < 8 && !near; k++)
                                near = Fixture.DepthAt(water, wx + 12f * math.cos(k * 0.785f), wz + 12f * math.sin(k * 0.785f)) > 0f;
                            if (!near)
                            {
                                dry++;
                                dryWet += cov > 0f ? 1 : 0;
                            }
                        }
                        // the local deviation (3 x 3 mean) on the ground before strokes
                        bool allWater = true, allDry = true;
                        float sum = 0f;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int j = (y + dy) * w + x + dx;
                                bool sky = PanoramaRules.IsSky(r.Depth[j]);
                                allWater &= !sky && r.WaterPx[j] >= 0.99f;
                                allDry &= !sky && r.WaterPx[j] <= 0f && r.GPx[j] <= 0f && prep.CoverAt(r.Wx[j], r.Wz[j]) < 0.05f;
                                sum += Luma(r.Ground, j);
                            }
                        float dev = math.abs(Luma(r.Ground, i) - sum / 9f);
                        if (allWater && d >= 1.6f)
                        {
                            interior++;
                            iceDev += dev;
                            sr += r.Ground[3 * i];
                            sg += r.Ground[3 * i + 1];
                            sb += r.Ground[3 * i + 2];
                            hitOff = math.max(hitOff, math.abs(r.Wh[i] - Fixture.WaterSurfaceM));
                            if (d >= 3f)
                            {
                                deep++;
                                dark += math.abs(Luma(r.Massed, i) - Luma(r.Ground, i)) > 1f ? 1 : 0;   // the forest mass over the water
                            }
                        }
                        else if (allDry && r.V.Scale > 0f && (water == Fixture.WaterLake ? math.abs(wz - Fixture.LakeCenter.y) : math.abs(wx - Fixture.RiverX(wz))) < 400f)
                        {
                            snow++;
                            snowDev += dev;
                        }
                    }
                info($"PB-water {name} 1024: {full:N0} px in full water ({fullWet:N0} painted as water, lowest coverage {waterMinOnFull:F2}), {dry:N0} dry px ({dryWet} with water); " +
                     $"march hit off the surface by {hitOff:F2} m at most");
                check(full >= 400, "PB-water", $"{name}: enough water in view to judge ({full} px in full water)");
                check(fullWet == full, "PB-water", $"{name}: every pixel in full water is painted as water ({full - fullWet} are not)");
                check(dryWet == 0, "PB-water", $"{name}: no dry pixel carries water ({dryWet})");
                float iceD = interior > 0 ? (float)(iceDev / interior) : 0f, snowD = snow > 0 ? (float)(snowDev / snow) : 0f;
                float3 mean = interior > 0 ? new float3((float)(sr / interior), (float)(sg / interior), (float)(sb / interior)) : float3.zero;
                float meanL = 0.299f * mean.x + 0.587f * mean.y + 0.114f * mean.z;
                info($"PB-water {name}: interior {interior:N0} px, mean color {mean.x:F0},{mean.y:F0},{mean.z:F0} (luma {meanL:F0}); local deviation {iceD:F2} against open snow {snowD:F2} ({snow:N0} px); " +
                     $"{dark} of {deep} deep-interior px changed by the forest mass");
                float maxDev = water == Fixture.WaterLake ? SpeckleMax : GlintMax;
                check(interior >= 200 && iceD <= maxDev, "PB-water", $"{name}: no speckle on the water (local deviation {iceD:F2} at most {maxDev:F1}; open snow {snowD:F2})");
                if (water == Fixture.WaterLake)
                {
                    iceLuma = meanL;
                    check(meanL >= 170f && mean.z - mean.x >= 8f, "PB-water", $"{name}: still water reads as ice, white-blue (luma {meanL:F0}, blue over red {mean.z - mean.x:F0})");
                }
                else
                    check(meanL <= 165f && mean.z - mean.x >= 15f && (iceLuma < 0f || iceLuma - meanL >= 25f), "PB-water",
                        $"{name}: flowing water reads as open water, blue-gray and darker than the ice (luma {meanL:F0}, ice {iceLuma:F0}, blue over red {mean.z - mean.x:F0})");
                check(dark == 0, "PB-water", $"{name}: no forest mass on the water's interior ({dark} of {deep} px)");

                // W-shore: along rays from the lake's center, across the river
                var widths = new List<float>();
                for (int k = 0; k < 16; k++)
                {
                    float2 o, dir2;
                    if (water == Fixture.WaterLake)
                    {
                        o = Fixture.LakeCenter;
                        dir2 = new float2(math.cos(k * math.PI / 8f), math.sin(k * math.PI / 8f));
                    }
                    else
                    {
                        float z0 = -1200f + 120f * k;
                        o = new float2(Fixture.RiverX(z0), z0);
                        dir2 = new float2(k % 2 == 0 ? 1f : -1f, 0f);
                    }
                    float inner = -1f, outer = -1f;
                    for (float t = 0f; t < 400f; t += 0.25f)
                    {
                        float c = f.WaterCoverAt(o.x + dir2.x * t, o.y + dir2.y * t);
                        if (c >= 0.98f)
                            inner = t;
                        if (c < 0.02f)
                        {
                            outer = t;
                            break;
                        }
                    }
                    if (inner >= 0f && outer > inner)
                        widths.Add(outer - inner);
                }
                widths.Sort();
                bool shoreOk = widths.Count == 16 && widths[0] >= 2f && widths[widths.Count - 1] <= 40f;
                info($"PB-water {name}: shore width (coverage 0.98 to 0.02) over {widths.Count} transects: " +
                     (widths.Count > 0 ? $"min {widths[0]:F1} m, median {widths[widths.Count / 2]:F1} m, max {widths[widths.Count - 1]:F1} m" : "none"));
                check(shoreOk, "PB-water", $"{name}: a soft shore 2..40 m wide on every transect");

                // W-obj: no filler on water (the game's own trees stand on land: the fixture plants none in the water)
                int fillersOnWater = 0;
                for (int i = prep.Trees.Count - prep.FillersAdded; i < prep.Trees.Count; i++)
                    fillersOnWater += f.WaterCoverAt(prep.Trees[i].X, prep.Trees[i].Z) > PanoramaPasses.WaterNoFillerCover ? 1 : 0;
                info($"PB-water {name}: {prep.FillersAdded:N0} fillers, {fillersOnWater} on water");
                check(fillersOnWater == 0, "PB-water", $"{name}: no filler tree on water ({fillersOnWater})");

                // PB-P1: the port paints the host's bytes with water
                foreach (int2 size in new[] { new int2(320, 200), new int2(1024, 1024) })
                {
                    int diff = Parity.Compare(prep, scene, az, size.x, size.y, out int maxDiff, out string where);
                    info($"PB-P1 {name} {size.x}x{size.y} port vs host: {diff} differing bytes (max {maxDiff}){(where.Length > 0 ? "; " + where : "")}");
                    check(diff == 0, "PB-P1", $"{name}: the shared pass port paints the host's bytes at {size.x} x {size.y} ({diff} differ)");
                }
            }
        }
    }
}
