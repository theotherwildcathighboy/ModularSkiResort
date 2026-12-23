// RockGate.cs - PB-rock: the rock of the steep faces has brushed edges. Where the painted picture changes from snow to rock, the change takes more
// than one pixel; an edge that jumps within one is a stair step, and many of them make a face look like a camouflage print. Measured on the
// picture at the poster's and at the hub's size, at the edges of the rock only: a cast shadow or a skyline may be as sharp as it likes.

using System;
using System.Diagnostics;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class RockGate
    {
        /// <summary>The picture sizes, and the share of rock edges that may jump within a pixel at each.</summary>
        private static readonly (int2 Size, float MostHard)[] Limits = { (new int2(2048, 1326), 0.2f), (new int2(1040, 1040), 0.25f), (new int2(520, 520), 0.3f) };
        /// <summary>Fewer edges than this are no measurement.</summary>
        private const int FewestEdges = 400;
        private const float SlopeM = 8f, EdgeLuma = 35f, EdgeCover = 0.5f;

        public static void Run(string sceneDir, Action<bool, string, string> check, Action<string> info)
        {
            const string W = "PB-rock";
            Scene s = Scene.Load(sceneDir);
            s.Trees.Clear();
            s.Buildings.Clear();
            Field hf = s.Field();
            foreach ((int2 size, float mostHard) in Limits)
            {
                var wk = Parity.Work(s);
                var watch = Stopwatch.StartNew();
                ExportBench.Paint(ref wk, Poster.GameAzimuth(s), size.x, size.y, 1, out PanoramaState st);
                long ms = watch.ElapsedMilliseconds;
                int n = size.x * size.y, edges = 0, hard = 0, rockPx = 0;
                var luma = new float[n];
                var cover = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float3 c = wk.Img.Get(i);
                    luma[i] = 0.299f * c.x + 0.587f * c.y + 0.114f * c.z;
                    float d = wk.Depth.Get(i);
                    cover[i] = -1f;
                    if (PanoramaRules.IsSky(d) || d > st.V.DB)
                        continue;
                    float x = wk.Wx.Get(i), z = wk.Wz.Get(i);
                    float2 slope = new float2(hf.Height(x + SlopeM, z) - hf.Height(x - SlopeM, z), hf.Height(x, z + SlopeM) - hf.Height(x, z - SlopeM)) / (2f * SlopeM);
                    var light = new PanoramaRules.LightSample { SlopeDeg = math.degrees(math.atan(math.length(slope))) };
                    cover[i] = PanoramaRocks.At(ref hf, ref wk.Depth, ref wk.Wx, ref wk.Wz, ref wk.Wh, i, st.V, light, float2.zero, 0f, Renderer.Look.Rock).Cover;
                    rockPx += cover[i] > 0.5f ? 1 : 0;
                }
                foreach (int step in new[] { 1, size.x })
                    for (int y = 3; y < size.y - 3; y++)
                        for (int x = 3; x < size.x - 3; x++)
                        {
                            int i = y * size.x + x;
                            float lo = float.MaxValue, hi = float.MinValue, most = 0f, bare = 1f, rock = 0f;
                            bool face = true;
                            for (int k = -2; k <= 3 && face; k++)
                            {
                                int j = i + k * step;
                                face = cover[j] >= 0f && math.abs(wk.Depth.Get(j) - wk.Depth.Get(i)) < 25f;
                                lo = math.min(lo, luma[j]);
                                hi = math.max(hi, luma[j]);
                                bare = math.min(bare, cover[j]);
                                rock = math.max(rock, cover[j]);
                                most = k < 3 ? math.max(most, math.abs(luma[j + step] - luma[j])) : most;
                            }
                            float jump = math.abs(luma[i + step] - luma[i]);
                            if (!face || rock - bare < EdgeCover || hi - lo < EdgeLuma || jump < most)
                                continue;
                            edges++;
                            hard += jump > 0.8f * (hi - lo) ? 1 : 0;
                        }
                float share = hard / math.max(1f, edges);
                info($"{W} {s.Name} {size.x} x {size.y}: {rockPx} rock px, {edges} edges, {100f * share:F1} % jump within a pixel, painted in {ms} ms");
                if (edges >= FewestEdges)
                    check(share <= mostHard, W, $"{s.Name} {size.x} px: the edges of the rock are brushed, not stair steps ({100f * share:F1} %, at most {100f * mostHard:F0})");
            }
        }
    }
}
