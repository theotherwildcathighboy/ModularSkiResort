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
        public const float TurbineM = 75f, MastM = 60f, TankM = 32f, StemM = 6f, TankW = 14f;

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
        /// with a thin dark edge that holds on snow and on forest. No pad and no shadow: it must not read as a house.</summary>
        public static void Paint<TC, TT>(ref TC img, ref TT fTab, ref TT cTab, in PanoramaRules.View v, int shape, float x, float z, float g, float tallM, float fog, uint seed)
            where TC : struct, PanoramaRules.IColorBuffer where TT : struct, TrailMapRules.IFloatGrid
        {
            float2 foot = PanoramaRules.Project(ref fTab, ref cTab, v, x, z, g).xy, top = PanoramaRules.Project(ref fTab, ref cTab, v, x, z, g + tallM).xy;
            float tall = math.max(math.distance(foot, top), 4f), line = math.clamp(0.035f * tall, 0.8f, 3f);
            top = foot - new float2(0f, tall);
            float3 haze = PanoramaRules.Haze, edge = math.lerp(new float3(72f, 84f, 108f), haze, fog), body = math.lerp(new float3(246f, 248f, 252f), haze, fog),
                red = math.lerp(new float3(184f, 52f, 44f), haze, fog);
            if (shape == Turbine)
            {
                // the hub at two thirds of the full height, the blades up to it
                float2 hub = foot - new float2(0f, 0.64f * tall);
                float blade = 0.36f * tall, turn = math.PI * 2f / 3f * PanoramaRules.Hash01(seed * 41u + 3u);
                for (int pass = 0; pass < 2; pass++)
                {
                    float3 c = pass == 0 ? edge : body;
                    float more = pass == 0 ? 1.4f : 0f;
                    PanoramaRules.PaintLine(ref img, v.Width, v.Height, foot, hub, c, 1.3f * line + more, 0.95f);
                    for (int k = 0; k < 3; k++)
                    {
                        math.sincos(turn + k * math.PI * 2f / 3f, out float sin, out float cos);
                        PanoramaRules.PaintLine(ref img, v.Width, v.Height, hub, hub + blade * new float2(sin, -cos), c, line + more, 0.95f);
                    }
                }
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
