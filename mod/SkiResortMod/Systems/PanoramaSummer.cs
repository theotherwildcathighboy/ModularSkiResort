// PanoramaSummer.cs - the painted mountain where no snow lies: the snow line, meadow, scree, mown trails, broadleaves in leaf, bare roofs.
// PanoramaState.Bare says how much of the height is bare: 0 = all under snow (every winter picture, no pixel differs), 1 = summer, between
// them the line's share of the height. The colors are a row of the art style (PanoramaStyle.Summer). Burst-safe, shared with the host.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>An art style's colors without snow. Three keys each: in shade, flat in the sun, facing the sun.</summary>
    public struct SummerLook
    {
        /// <summary>The meadow in the valley, the short dry grass of the heights, a mown trail, scree; Shadow = the deepest shade of all.</summary>
        public float3 Shadow, GrassShade, GrassMid, GrassLit, HighShade, HighMid, HighLit, TrailMid, TrailLit, ScreeShade, ScreeMid, ScreeLit;
        /// <summary>What a cast shadow and a tree's shadow multiply the ground with; the tint on a winter conifer.</summary>
        public float3 Cast, TreeShadow, Fir;
        /// <summary>Broadleaves in leaf, and in fall (three kinds).</summary>
        public float3 LeafShade, LeafMid, LeafLit, FallA, FallB, FallC;
        /// <summary>Hills behind the resort: near, far, their sun side.</summary>
        public float3 BackNear, BackFar, BackSun;

        public static SummerLook Of(int id)
        {
            var s = new SummerLook
            {
                Shadow = new float3(44f, 72f, 74f), GrassShade = new float3(62f, 98f, 78f), GrassMid = new float3(112f, 144f, 86f), GrassLit = new float3(178f, 184f, 104f),
                HighShade = new float3(98f, 108f, 92f), HighMid = new float3(164f, 160f, 106f), HighLit = new float3(204f, 192f, 132f),
                TrailMid = new float3(162f, 182f, 114f), TrailLit = new float3(204f, 206f, 136f),
                ScreeShade = new float3(106f, 108f, 126f), ScreeMid = new float3(162f, 154f, 146f), ScreeLit = new float3(206f, 194f, 176f),
                Cast = new float3(0.52f, 0.62f, 0.78f), TreeShadow = new float3(0.56f, 0.68f, 0.74f), Fir = new float3(0.92f, 1.10f, 0.86f),
                LeafShade = new float3(42f, 78f, 46f), LeafMid = new float3(86f, 124f, 54f), LeafLit = new float3(146f, 172f, 76f),
                FallA = new float3(204f, 124f, 44f), FallB = new float3(216f, 166f, 58f), FallC = new float3(172f, 76f, 44f),
                BackNear = new float3(112f, 142f, 160f), BackFar = new float3(156f, 182f, 206f), BackSun = new float3(176f, 194f, 178f),
            };
            if (id == PanoramaStyle.Alpine)
            {
                s.Shadow = new float3(28f, 62f, 82f);
                s.GrassShade = new float3(54f, 98f, 74f);
                s.GrassMid = new float3(98f, 144f, 74f);
                s.GrassLit = new float3(186f, 200f, 96f);
                s.Cast = new float3(0.42f, 0.55f, 0.76f);
                s.TreeShadow = new float3(0.48f, 0.62f, 0.72f);
                s.Fir = new float3(1f, 1.12f, 0.80f);
                s.BackNear = new float3(76f, 116f, 158f);
                s.BackFar = new float3(128f, 162f, 206f);
                s.BackSun = new float3(156f, 184f, 182f);
            }
            else if (id == PanoramaStyle.Watercolor)
            {
                s.Shadow = new float3(108f, 138f, 138f);
                s.GrassShade = new float3(142f, 166f, 128f);
                s.GrassMid = new float3(172f, 192f, 140f);
                s.GrassLit = new float3(218f, 222f, 164f);
                s.HighShade = new float3(158f, 160f, 142f);
                s.HighMid = new float3(206f, 200f, 158f);
                s.HighLit = new float3(230f, 222f, 182f);
                s.TrailMid = new float3(218f, 224f, 172f);
                s.TrailLit = new float3(234f, 234f, 192f);
                s.Cast = new float3(0.70f, 0.78f, 0.86f);
                s.TreeShadow = new float3(0.76f, 0.82f, 0.86f);
                s.Fir = new float3(1f, 1.04f, 0.92f);
                s.LeafShade = new float3(104f, 138f, 96f);
                s.LeafMid = new float3(142f, 170f, 100f);
                s.LeafLit = new float3(184f, 200f, 122f);
                s.BackNear = new float3(146f, 174f, 186f);
                s.BackFar = new float3(196f, 212f, 222f);
                s.BackSun = new float3(208f, 218f, 206f);
            }
            return s;
        }
    }

    public static class PanoramaSummer
    {
        /// <summary>How far the snow line wanders (shares of the height): over large humps, over small ones, up a slope in the sun.</summary>
        public const float LineLarge = 0.13f, LineSmall = 0.05f, LineSun = 0.10f, LineEdge = 0.006f;

        /// <summary>1 = no snow at this place, 0 = snow. The edge is hard: a soft one reads as thin gray snow. <paramref name="share"/> of the
        /// mountain's height (not capped), <paramref name="light"/> how much the slope faces the sun (-1 .. 1).</summary>
        public static float BareAt(float bare, float share, float x, float z, float light)
        {
            if (bare <= 0f)
                return 0f;
            if (bare >= 1f)
                return 1f;
            float line = bare + LineLarge * (PanoramaRules.Noise(x / 170f, z / 170f, 71u) - 0.5f) + LineSmall * (PanoramaRules.Noise(x / 34f, z / 34f, 72u) - 0.5f) + LineSun * light;
            return 1f - math.smoothstep(line - LineEdge, line + LineEdge, share);
        }

        private static float3 Keys(float3 shade, float3 mid, float3 lit, float t) => t < 0.6f ? math.lerp(shade, mid, t / 0.6f) : math.lerp(mid, lit, (t - 0.6f) / 0.4f);

        /// <summary>The ground without snow at a wash (GroundColor's w: 0 deep shade, 0.6 flat, 1 to the sun): meadow below, dry grass on the
        /// heights, scree where it is steep, a mown lighter band on a trail.</summary>
        public static float3 Ground(in PanoramaRules.Surface s, float w, float lit, float groom, float open, in PanoramaStyle look)
        {
            SummerLook g = look.Summer;
            float high = math.smoothstep(0.45f, 0.95f, s.HeightShare + 0.35f * (s.Meadow - 0.5f)) * math.smoothstep(150f, 420f, s.RangeM);
            float3 c = math.lerp(Keys(g.GrassShade, g.GrassMid, g.GrassLit, w), Keys(g.HighShade, g.HighMid, g.HighLit, w), high);
            // the valley floor lies cooler and darker than the slopes, and meadows differ from field to field: a second, warmer green beside the first
            c *= math.lerp(new float3(0.80f, 0.88f, 0.96f), new float3(1f), math.max(math.smoothstep(0f, 0.4f, s.HeightShare), math.smoothstep(0.6f, 0.8f, w)));
            c = math.lerp(c, c * new float3(1.09f, 1.03f, 0.92f), math.smoothstep(0.48f, 0.62f, s.Meadow) * (1f - high));
            // the grass dries in fall and lies pale through a winter without snow
            c = math.lerp(c, Keys(g.HighShade, g.HighMid, g.HighLit, w) * new float3(1.02f, 0.94f, 0.84f), 0.36f * math.min(s.Fall, 2f) * (1f - high));
            float scree = math.smoothstep(31f, 40f, s.SlopeDeg + 10f * (s.Streak - 0.5f)) * (0.35f + 0.65f * high);
            c = math.lerp(c, Keys(g.ScreeShade, g.ScreeMid, g.ScreeLit, w), scree * (1f - groom));
            float trail = math.max(groom, 0.75f * math.max(s.Natural, s.Bowl));
            c = math.lerp(c, Keys(g.GrassShade * 1.15f, g.TrailMid, g.TrailLit, w) * (1f + 0.05f * (s.Streak - 0.5f)), 0.9f * trail);
            c *= math.lerp(new float3(1f), g.Cast, 1f - lit);
            c = math.lerp(math.lerp(g.Shadow, c, 0.7f), c, open);
            return c * (1f + (s.Brush - 0.5f) * 0.10f * (1f - 0.6f * groom));
        }

        /// <summary>A broadleaf's three keys: green, or one of the fall colors (a fifth stays green).</summary>
        public static float3 Leaf(float t, float fall, uint seed, in SummerLook g)
        {
            float3 c = Keys(g.LeafShade, g.LeafMid, g.LeafLit, math.saturate(t));
            float pick = PanoramaRules.Hash01(seed * 83u + 11u);
            if (fall <= 0f || pick > 0.8f * fall)
                return c;
            float3 f = pick < 0.3f * fall ? g.FallA : pick < 0.6f * fall ? g.FallB : g.FallC;
            return f * math.lerp(0.55f, 1.18f, math.saturate(t));
        }

        /// <summary>The closed crowns of a broadleaf stand seen from above, for the ground pass.</summary>
        public static float3 LeafMass(float canopy, float fall, float patch, in SummerLook g)
        {
            float3 c = math.lerp(g.LeafShade, g.LeafMid, 0.25f + 0.75f * math.saturate(canopy));
            return math.lerp(c, math.lerp(g.FallA, g.FallB, patch) * math.lerp(0.5f, 0.95f, math.saturate(canopy)), 0.75f * math.saturate(fall));
        }

        /// <summary>A broadleaf in leaf: a short trunk and a crown of round dabs, from its shaded foot to its sunny top.</summary>
        public static void PaintCrown<TC>(ref TC img, int w, int h, float bx, float by, float hp, float sunSide, float light, float fall, float fade, uint seed, in PanoramaStyle look)
            where TC : struct, PanoramaRules.IColorBuffer
        {
            float3 trunk = math.lerp(new float3(74f, 60f, 50f), look.Haze, fade);
            PanoramaRules.PaintLine(ref img, w, h, new float2(bx, by), new float2(bx, by - 0.45f * hp), trunk, math.max(0.9f, hp * 0.06f), 0.9f);
            float rx = hp * (0.30f + 0.08f * PanoramaRules.Hash01(seed * 5u)), ry = hp * 0.36f;
            float2 mid = new float2(bx, by - hp + ry);
            int n = (int)math.clamp(hp * 0.55f, 4f, 90f);
            float r = math.max(0.9f, 1.05f * math.sqrt(rx * ry / n) + 0.25f);
            for (int i = 0; i < n; i++)
            {
                // from the crown's foot up: each dab a little lighter, so the last ones are the sunny top
                float up = (i + 0.5f) / n * 2f - 1f;
                float across = (PanoramaRules.Hash01(seed * 29u + (uint)i * 7u) * 2f - 1f) * math.sqrt(math.max(0f, 1f - up * up));
                float2 p = mid + new float2(across * rx, -up * ry);
                float t = 0.42f + 0.30f * up + 0.34f * across * sunSide + 0.22f * (light - 0.5f) + 0.22f * (PanoramaRules.Hash01(seed * 31u + (uint)i * 13u) - 0.5f);
                float3 c = math.lerp(Leaf(t, fall, seed, look.Summer), look.Haze, fade);
                PanoramaRules.PaintLine(ref img, w, h, p - new float2(0.3f * r, 0f), p + new float2(0.3f * r, 0f), c, 2f * r, 0.92f * look.TreeAlpha);
            }
        }

        /// <summary>A roof without snow: slate, weathered wood, dark green or rust red, by building.</summary>
        public static float3 Roof(uint seed, float lit)
        {
            uint k = (uint)(PanoramaRules.Hash01(seed * 6151u + 5u) * 4f);
            float3 c = k == 0u ? new float3(118f, 122f, 136f) : k == 1u ? new float3(134f, 104f, 82f) : k == 2u ? new float3(84f, 112f, 98f) : new float3(148f, 82f, 64f);
            return c * math.lerp(0.62f, 1.22f, lit);
        }
    }
}
