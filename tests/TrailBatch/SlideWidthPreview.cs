// Pictures of the slides' outlines (SlideWidthRules) on the recorded ground of two cities: seen from above, and from a game camera.
// TB_SLIDEWIDTH_DIR=<dir> writes them and ends the run; TB_SLIDEWIDTH_TAG names them ("before", "after").
//   above   one slide of each size on one path of the map, hillshaded; blue = the drawn snow, dark blue = its deposit, red = what is hit
//   sheet   twelve of the largest slides with their middle lines laid straight: the outlines alone
//   camera  the largest slide, 1,450 m away

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static bool SlideWidthPreview()
        {
            string dir = Environment.GetEnvironmentVariable("TB_SLIDEWIDTH_DIR"), tag = Environment.GetEnvironmentVariable("TB_SLIDEWIDTH_TAG") ?? "after";
            if (string.IsNullOrEmpty(dir))
                return false;
            Directory.CreateDirectory(dir);
            foreach ((string map, HostGrid grid) in AvalancheMaps())
            {
                HostGrid g = grid;
                Scan(ref g);
                AvalancheZone z = SlideWidthPath(g);
                string name = map.ToLowerInvariant().Replace(' ', '-');
                Console.WriteLine($"INFO  {map}: a path of size {z.Size}, {z.LengthM:F0} m, from ({z.Release.x:F0}, {z.Release.y:F0})");
                SlideWidthAbove(Path.Combine(dir, $"{name}-above-{tag}.png"), g, z);
                SlideWidthSheet(Path.Combine(dir, $"{name}-sheet-{tag}.png"), g);
                SlideWidthCamera(Path.Combine(dir, $"{name}-camera-{tag}.png"), g, z);
            }
            return true;
        }

        /// <summary>The path for the pictures: of the largest size, the one that turns the most without folding.</summary>
        private static AvalancheZone SlideWidthPath(HostGrid g)
        {
            byte top = g.Zones.Max(z => z.Size);
            float Turn(AvalancheZone z)
            {
                float2[] p = g.Path(z);
                float t = 0f;
                for (int i = 2; i < p.Length; i++)
                    t += AvalancheSlabRules.AngleDeg(p[i] - p[i - 1], p[i - 1] - p[i - 2]);
                return t;
            }
            float most = g.Zones.Where(z => z.Size == top).Max(z => z.LengthM);
            List<AvalancheZone> all = g.Zones.Where(z => z.Size == top && z.LengthM > 0.95f * most).OrderBy(Turn).ToList();
            return all[(int)(0.7f * (all.Count - 1))];
        }

        private static float SlideShade(HostGrid g, float2 p)
        {
            const float e = 7f;
            float3 n = math.normalize(new float3(g.At(p - new float2(e, 0f)) - g.At(p + new float2(e, 0f)), 2f * e, g.At(p - new float2(0f, e)) - g.At(p + new float2(0f, e))));
            return math.saturate(0.25f + 0.75f * math.dot(n, math.normalize(new float3(-0.5f, 0.75f, 0.45f))));
        }

        private static void SlideWidthAbove(string path, HostGrid g, AvalancheZone z)
        {
            float[] scale = { 0f, 4f, 3f, 2.2f, 1.5f, 1.1f };
            var panels = new List<(byte size, float2 lo, float2 hi)>();
            for (byte size = 1; size <= z.Size; size++)
            {
                AvalancheZone s = MapSlideRules.SlideOn(z, size);
                float2[] line = MapSlideRules.Lay(g.At, ref s, new List<float3>());
                float2 lo = line[0], hi = line[0];
                foreach (float2 p in line)
                {
                    lo = math.min(lo, p);
                    hi = math.max(hi, p);
                }
                panels.Add((size, lo - s.HalfM - 40f, hi + s.HalfM + 40f));
            }
            int h = panels.Max(p => (int)((p.hi.y - p.lo.y) * scale[p.size])), w = panels.Sum(p => (int)((p.hi.x - p.lo.x) * scale[p.size]) + 6);
            var px = new byte[w * h * 4];
            for (int i = 0; i < px.Length; i++)
                px[i] = 255;
            int x0 = 0;
            foreach ((byte size, float2 lo, float2 hi) in panels)
            {
                DrawnSlide d = DrawnSlideOf(g, MapSlideRules.SlideOn(z, size));
                int pw = (int)((hi.x - lo.x) * scale[size]), ph = (int)((hi.y - lo.y) * scale[size]);
                var hit = new bool[pw * ph];
                for (int y = 0; y < ph; y++)
                    for (int x = 0; x < pw; x++)
                        hit[y * pw + x] = d.Hit(lo + (new float2(x, y) + 0.5f) / scale[size]);
                for (int y = 0; y < ph; y++)
                    for (int x = 0; x < pw; x++)
                    {
                        float2 p = lo + (new float2(x, y) + 0.5f) / scale[size];
                        float3 c = SlideShade(g, p) * new float3(0.93f, 0.92f, 0.86f);
                        float in0 = d.Field.At(p);
                        if (in0 > 0f)
                            c = math.lerp(c, d.Field.Locate(p).x > d.Look.HeadM ? new float3(0.10f, 0.28f, 0.62f) : new float3(0.42f, 0.66f, 0.92f), 0.6f);
                        if (x > 0 && y > 0 && (hit[y * pw + x] != hit[y * pw + x - 1] || hit[y * pw + x] != hit[(y - 1) * pw + x]))
                            c = new float3(0.85f, 0.1f, 0.1f);
                        if (y > 5 && y < 10 && x > 8 && x < 8 + 50f * scale[size])
                            c = 0f;   // a bar of 50 m
                        int at = ((h - ph + y) * w + x0 + x) * 4;
                        px[at] = (byte)(255f * c.x);
                        px[at + 1] = (byte)(255f * c.y);
                        px[at + 2] = (byte)(255f * c.z);
                    }
                x0 += pw + 6;
            }
            Png(path, px, w, h);
        }

        /// <summary>Twelve size 5 slides of the map side by side, each with its own middle line laid straight: only the outline shows.</summary>
        private static void SlideWidthSheet(string path, HostGrid g)
        {
            List<AvalancheZone> all = g.Zones.Where(z => z.Size == 5).ToList();
            const int count = 12, wide = 220, high = 1800;
            var px = new byte[count * wide * high * 4];
            for (int i = 0; i < px.Length; i++)
                px[i] = 255;
            for (int k = 0; k < count; k++)
            {
                DrawnSlide d = DrawnSlideOf(g, all[k * (all.Count - 1) / (count - 1)]);
                for (int y = 0; y < high; y++)
                    for (int x = 4; x < wide; x++)
                    {
                        float at = y * 0.5f, inside = at > d.Look.ToM + 10f ? -1f : AvalancheLookRules.Distance(at, (x - 0.5f * wide) * 0.5f, 0.5f * d.Look.Shape.Width[0], d.Look, d.Look.Seed);
                        int i = ((high - 1 - y) * count * wide + k * wide + x) * 4;
                        px[i] = (byte)(inside > 0f ? at > d.Look.HeadM ? 70 : 130 : 235);
                        px[i + 1] = (byte)(inside > 0f ? at > d.Look.HeadM ? 100 : 170 : 235);
                        px[i + 2] = (byte)(inside > 0f ? at > d.Look.HeadM ? 170 : 220 : 230);
                    }
            }
            Png(path, px, count * wide, high);
        }

        /// <summary>The snow as a player sees it: the bed a little darker, the pile rough and bright, the crown a shadow line. Marched rays.</summary>
        private static void SlideWidthCamera(string path, HostGrid g, AvalancheZone z)
        {
            DrawnSlide d = DrawnSlideOf(g, MapSlideRules.SlideOn(z, z.Size));
            var frame = new SpineFrame(d.Look.Shape);
            float2 mid = frame.Point(0.5f * (d.Look.CrownM + d.Look.ToM), 0f), down = math.normalize(frame.Point(d.Look.ToM, 0f) - frame.Point(d.Look.CrownM, 0f));
            float3 look = new float3(mid.x, g.At(mid), mid.y), dir = math.normalize(new float3(-down.x * 0.82f + down.y * 0.35f, -0.9f, -down.y * 0.82f - down.x * 0.35f)), eye = look - 1450f * dir;
            float3 right = math.normalize(math.cross(new float3(0f, 1f, 0f), dir)), up = math.cross(dir, right);
            const int w = 1400, h = 1250;
            var px = new byte[w * h * 4];
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float3 ray = math.normalize(dir + right * ((x - 0.5f * w) / w * 0.8f) + up * ((y - 0.5f * h) / w * 0.8f));
                    float t = 100f, step = 6f;
                    float3 c = new float3(0.72f, 0.82f, 0.93f);
                    for (; t < 4000f; t += step)
                    {
                        float3 p = eye + t * ray;
                        if (p.y > g.At(p.xz))
                            continue;
                        for (int k = 0; k < 7; k++)
                        {
                            step *= 0.5f;
                            p = eye + t * ray;
                            t += p.y > g.At(p.xz) ? step : -step;
                        }
                        float2 q = (eye + t * ray).xz;
                        c = SlideShade(g, q) * new float3(0.97f, 0.985f, 1f);
                        float inside = d.Field.At(q);
                        if (inside > 0f)
                        {
                            float at = d.Field.Locate(q).x;
                            float pile = math.saturate((at - d.Look.HeadM + 10f) / 20f), rough = TrailRibbonRules.ValueNoise(q.x / 2.2f, q.y / 2.2f, 3u);
                            c *= math.lerp(0.86f, 0.74f + 0.34f * rough, pile);
                            if (inside < 1.6f && at < d.Look.FromM + 20f)
                                c *= 0.55f;   // the crown face
                            else if (inside < 1.8f && pile > 0.5f)
                                c *= 0.75f;   // the pile's front
                        }
                        break;
                    }
                    int i = (y * w + x) * 4;
                    px[i] = (byte)(255f * math.saturate(c.x));
                    px[i + 1] = (byte)(255f * math.saturate(c.y));
                    px[i + 2] = (byte)(255f * math.saturate(c.z));
                    px[i + 3] = 255;
                }
            });
            Png(path, px, w, h);
        }
    }
}
