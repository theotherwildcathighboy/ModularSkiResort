// PanoramaShapes.cs - what the painted map makes of a building that is no house. The game's Building component is on wind turbines, oil pumps,
// masts, statues and cemeteries too, and a turbine's bounds are its rotor's circle. The prefab's own data tells the kinds apart, so other
// players' assets count as well. A landmark with a shape of its own is painted small; what has none is left out. Burst-safe, shared with the host.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaShapes
    {
        public const int House = 0, Turbine = 1, Mast = 2, Tank = 3, None = -1;

        /// <summary>What a building's prefab says about it (bits). Works: power, transformers, batteries, pumps, wells, rigs, sewage. Grounds: a
        /// park or an attraction. Room: people can be inside it.</summary>
        public const int Wind = 1, Tower = 2, Antenna = 4, Works = 8, Placeholder = 16, Grounds = 32, Room = 64;

        /// <summary>A mast is this many times as tall as its longer side.</summary>
        public const float SlenderRatio = 1.5f;
        /// <summary>A site, not a house: a short side over SiteM, or over SiteRatio x the height (a yard, a field, an airport).</summary>
        public const float SiteM = 150f, SiteRatio = 8f;
        /// <summary>The painted heights (m) at most, and the widths. Real turbines are three times as tall as the painted houses.</summary>
        public const float TurbineM = 95f, MastM = 60f, TankM = 32f, StemM = 6f, TankW = 14f;

        /// <summary>A turbine shorter than this (px) is left out: a few px of thin line read as scratches on the snow.</summary>
        public const float TurbineReadsPx = 18f;

        public static int Of(int traits, float w, float d, float h)
        {
            bool room = (traits & Room) != 0;
            if ((traits & Placeholder) != 0)
                return None;
            if ((traits & Wind) != 0)
                return Turbine;
            if ((traits & Tower) != 0)
                return Tank;
            if ((traits & Antenna) != 0 && h > SlenderRatio * math.max(w, d))
                return Mast;
            if ((traits & Works) != 0 || (traits & (Antenna | Grounds)) != 0 && !room)
                return None;
            float side = math.min(w, d);
            return side > SiteM || side > SiteRatio * h ? None : House;
        }

        /// <summary>The size a shape is painted at: its bounds hold a rotor or guy wires, not a footprint.</summary>
        public static void Size(int shape, ref float w, ref float d, ref float h)
        {
            if (shape <= House)
                return;
            w = d = shape == Tank ? TankW : StemM;
            h = math.min(h, shape == Turbine ? TurbineM : shape == Mast ? MastM : TankM);
        }

        /// <summary>A turbine, a mast or a water tower at (x, z) on ground height <paramref name="g"/>, <paramref name="tallM"/> high: a slim pale shape
        /// with a thin cool edge that holds on snow and on forest. No pad and no cast shadow of a house, only a turbine stands on a short contact shadow.</summary>
        public static void Paint<TC, TT>(ref TC img, ref TT fTab, ref TT cTab, in PanoramaRules.View v, int shape, float x, float z, float g, float tallM, float fog, uint seed, in PanoramaStyle look)
            where TC : struct, PanoramaRules.IColorBuffer where TT : struct, TrailMapRules.IFloatGrid
        {
            float2 foot = PanoramaRules.Project(ref fTab, ref cTab, v, x, z, g).xy, top = PanoramaRules.Project(ref fTab, ref cTab, v, x, z, g + tallM).xy;
            float tall = math.max(math.distance(foot, top), 4f), line = math.clamp(0.035f * tall, 0.8f, 3f);
            top = foot - new float2(0f, tall);
            float3 haze = look.Haze, edge = math.lerp(new float3(72f, 84f, 108f), haze, fog), body = math.lerp(new float3(246f, 248f, 252f), haze, fog),
                red = math.lerp(new float3(184f, 52f, 44f), haze, fog);
            if (shape == Turbine)
            {
                if (tall < TurbineReadsPx)
                    return;
                // the hub at two thirds of the full height, the blades up to it
                float2 hub = foot - new float2(0f, 0.64f * tall);
                float blade = 0.4f * tall, turn = math.PI * 2f / 3f * PanoramaRules.Hash01(seed * 41u + 3u), away = -v.SunSign;
                float wide = math.max(0.075f * tall, 1.6f);
                float3 shade = math.lerp(new float3(158f, 172f, 208f), haze, fog);
                // its shadow lies short on the snow, away from the sun
                for (int k = 0; k < 3; k++)
                    PanoramaRules.PaintLine(ref img, v.Width, v.Height, foot, foot + new float2(away * (0.12f + 0.09f * k) * tall, 0.012f * (k + 1) * tall), math.lerp(look.SnowShadow, haze, fog), wide * (1.1f - 0.25f * k), 0.28f);
                for (int pass = 0; pass < 3; pass++)
                {
                    // a cool edge that holds on snow, the white body, the side away from the sun
                    float3 c = pass == 0 ? edge : pass == 1 ? body : shade;
                    float more = pass == 0 ? 1.3f : 0f, thin = pass == 2 ? 0.4f : 1f, alpha = pass == 0 ? 0.8f : 0.95f;
                    for (int k = 0; k < 4; k++)
                    {
                        float w = wide * (1f - 0.14f * k);
                        float2 off = new float2(pass == 2 ? away * 0.3f * w : 0f, 0f);
                        PanoramaRules.PaintLine(ref img, v.Width, v.Height, math.lerp(foot, hub, 0.25f * k) + off, math.lerp(foot, hub, 0.25f * (k + 1)) + off, c, w * thin + more, alpha);
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        math.sincos(turn + k * math.PI * 2f / 3f, out float sin, out float cos);
                        float2 dir = new float2(sin, -cos), across = new float2(cos, sin);
                        if (across.x * away < 0f)
                            across = -across;
                        for (int j = 0; j < 3; j++)
                        {
                            float w = wide * (0.8f - 0.2f * j);
                            float2 off = pass == 2 ? 0.3f * w * across : float2.zero;
                            PanoramaRules.PaintLine(ref img, v.Width, v.Height, hub + blade * j / 3f * dir + off, hub + blade * (j + 1) / 3f * dir + off, c, w * thin + more, alpha);
                        }
                    }
                }
                float2 dot = new float2(0.02f * tall, 0f);
                PanoramaRules.PaintLine(ref img, v.Width, v.Height, hub - dot, hub + dot, edge, 1.35f * wide + 1f, 0.8f);
                PanoramaRules.PaintLine(ref img, v.Width, v.Height, hub - dot, hub + dot, body, 1.35f * wide, 0.95f);
                return;
            }
            if (shape == Mast)
            {
                for (int pass = 0; pass < 2; pass++)
                    for (int k = 0; k < 4; k++)
                        PanoramaRules.PaintLine(ref img, v.Width, v.Height, math.lerp(foot, top, 0.25f * k), math.lerp(foot, top, 0.25f * (k + 1)), pass == 0 ? edge : (k & 1) == 0 ? body : red,
                            line + (pass == 0 ? 1.4f : 0f), 0.95f);
                return;
            }
            // a tank on legs
            float r = 0.2f * tall;
            float2 mid = foot - new float2(0f, 0.72f * tall);
            for (int k = -1; k <= 1; k++)
                PanoramaRules.PaintLine(ref img, v.Width, v.Height, foot + new float2(0.8f * k * r, 0f), mid + new float2(0.5f * k * r, 0f), edge, line, 0.95f);
            for (int pass = 0; pass < 2; pass++)
                PanoramaRules.PaintLine(ref img, v.Width, v.Height, mid - new float2(0.45f * r, 0f), mid + new float2(0.45f * r, 0f), pass == 0 ? edge : body, 1.7f * r + (pass == 0 ? 1.6f : 0f), 0.95f);
        }
    }
}
