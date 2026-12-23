// PanoramaRocks.cs - the rock of the painted map's steep faces. Painters gather rock where the ground breaks: bands along the contour on brows
// and ribs, a few large shapes with small ones at their edge, a warm side to the sun, a violet side away from it, snow on the ledges and in the
// gullies. So the shapes come from the real ribs of the height field, and their noise lies on the face itself (across or along the view, and the
// height), never on the plan, where a steep face is squeezed. Edges are as wide as the pixel is on the face. Burst-safe, shared with the host.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaRocks
    {
        /// <summary>The rock at one pixel: Cover 0..1, Light 0 shade .. 1 sun, Ledge 0..1 (snow lying on it), Under 0..1 (cracks and the dark line
        /// under a ledge), Grain -1..1 (the brush), Shadow 0..1 (on the snow beside it).</summary>
        public struct Rock
        {
            public float Cover, Light, Ledge, Under, Grain, Shadow;
        }

        /// <summary>No rock under this slope: the ground holds its snow (it sloughs off above about 45 to 50 degrees). The spans (m) of the rib and
        /// of the face around it, and how far apart (m) the snow ledges are.</summary>
        public const float FromDeg = 42f, RibM = 20f, FaceM = 40f, LedgeM = 7.5f;
        /// <summary>Ledges closer than this (px) would run into each other in a small picture.</summary>
        private const float LedgePx = 5f;
        /// <summary>A neighbor pixel farther away than this (m) lies behind a skyline.</summary>
        private const float SkylineM = 60f;
        /// <summary>A shape value this far from 0 is plain snow or solid rock.</summary>
        private const float Clear = 0.5f;

        private static readonly float3 Shade = new float3(82f, 86f, 130f), Mid = new float3(130f, 120f, 134f), Sun = new float3(190f, 174f, 166f), Dark = new float3(60f, 62f, 104f),
            LedgeSun = new float3(238f, 240f, 247f), LedgeShade = new float3(168f, 184f, 226f), SnowBeside = new float3(0.86f, 0.9f, 0.97f);

        /// <summary>The rock at pixel <paramref name="i"/> of the picture; the pixels beside and below it tell how much of the face one pixel holds
        /// (a face seen from the side is squeezed). <paramref name="far"/> 0..1 fades the rock out (backdrop, water).</summary>
        public static Rock At<TH, TF>(ref TH hf, ref TF depth, ref TF wx, ref TF wz, ref TF wh, int i, in PanoramaRules.View v, in PanoramaRules.LightSample l, float2 toSun, float far)
            where TH : struct, PanoramaRules.IHeightField where TF : struct, TrailMapRules.IFloatGrid
        {
            if (!(l.SlopeDeg >= FromDeg) || far >= 0.6f)
                return default;
            float3 p = PointAt(ref wx, ref wz, ref wh, i, v);
            int col = i % v.Width, row = i / v.Width;
            float3 right = Beside(ref depth, ref wx, ref wz, ref wh, p, i, col + 1 < v.Width ? i + 1 : i, col > 0 ? i - 1 : i, v);
            float3 below = Beside(ref depth, ref wx, ref wz, ref wh, p, i, row + 1 < v.Height ? i + v.Width : i, row > 0 ? i - v.Width : i, v);
            Ground(ref hf, v, p, out float2 slope, out float2 g);
            // two ways to lie on the face: across the view where it looks at the viewer, along it where it is seen from the side
            float side = math.smoothstep(0.55f, 0.85f, math.abs(math.dot(slope, v.Right)) / math.max(g.x, 0.01f));
            Rock r = side < 1f ? Face(ref hf, v, p, right, below, false, math.dot(toSun, v.Right), l, g) : default;
            if (side > 0f)
            {
                Rock b = Face(ref hf, v, p, right, below, true, math.dot(toSun, v.Fwd), l, g);
                r = new Rock { Cover = math.lerp(r.Cover, b.Cover, side), Light = math.lerp(r.Light, b.Light, side), Ledge = math.lerp(r.Ledge, b.Ledge, side),
                    Under = math.lerp(r.Under, b.Under, side), Grain = math.lerp(r.Grain, b.Grain, side), Shadow = math.lerp(r.Shadow, b.Shadow, side) };
            }
            float keep = 1f - math.smoothstep(0.2f, 0.6f, far);
            r.Cover *= keep;
            r.Shadow *= keep;
            return r;
        }

        /// <summary>A pixel's ground point: x across the view, y along it, z the height (m).</summary>
        private static float3 PointAt<TF>(ref TF wx, ref TF wz, ref TF wh, int i, in PanoramaRules.View v) where TF : struct, TrailMapRules.IFloatGrid
        {
            float2 p = new float2(wx.Get(i), wz.Get(i)) - v.Center;
            return new float3(math.dot(p, v.Right), math.dot(p, v.Fwd), wh.Get(i));
        }

        /// <summary>The ground point one pixel on: the neighbor nearer in space, because the other one may lie across a skyline.</summary>
        private static float3 Beside<TF>(ref TF depth, ref TF wx, ref TF wz, ref TF wh, float3 p, int i, int a, int b, in PanoramaRules.View v) where TF : struct, TrailMapRules.IFloatGrid
        {
            // a sky pixel has no ground point
            float3 pa = PointAt(ref wx, ref wz, ref wh, PanoramaRules.IsSky(depth.Get(a)) ? i : a, v), pb = PointAt(ref wx, ref wz, ref wh, PanoramaRules.IsSky(depth.Get(b)) ? i : b, v);
            float da = math.lengthsq(pa - p), db = math.lengthsq(pb - p);
            float3 near = da > 0f && (da <= db || !(db > 0f)) ? pa : pb;
            return math.lengthsq(near - p) < SkylineM * SkylineM ? near : p;
        }

        /// <summary>The slope at a ground point, and <paramref name="g"/>: x = its size, y = how far the point stands out of the face (1 a rib or a
        /// brow, -1 a gully).</summary>
        private static void Ground<TH>(ref TH hf, in PanoramaRules.View v, float3 p, out float2 slope, out float2 g) where TH : struct, PanoramaRules.IHeightField
        {
            float2 at = v.Center + p.x * v.Right + p.y * v.Fwd;
            float x = at.x, z = at.y, xa = hf.Height(x - RibM, z), xb = hf.Height(x + RibM, z), za = hf.Height(x, z - RibM), zb = hf.Height(x, z + RibM);
            slope = new float2(xb - xa, zb - za) / (2f * RibM);
            float rib = math.clamp((4f * p.z - xa - xb - za - zb) / (0.5f * RibM), -1f, 1f);
            // a leveled pad or a road cut has a steep edge but is no cliff: the face around it must be steep too
            float2 wide = new float2(hf.Height(x + FaceM, z) - hf.Height(x - FaceM, z), hf.Height(x, z + FaceM) - hf.Height(x, z - FaceM)) / (2f * FaceM);
            float face = math.smoothstep(0.55f, 1.05f, math.length(wide));
            g = new float2(math.length(slope), math.max(rib, 0f) * face + math.min(rib, 0f) - 0.6f * (1f - face));
        }

        private static float N(float a, float b, uint seed) => PanoramaRules.Noise(a, b, seed) - 0.5f;

        /// <summary>1 where a feature of this size (m) is a few px wide, 0 where it would be noise.</summary>
        private static float Reads(float sizeM, float mPerPx) => math.smoothstep(2.5f, 6f, sizeM / mPerPx);

        /// <summary>A jump of -0.5..0.5 per layer of this thickness (m), with a short slope between: rock breaks in steps, never in waves.</summary>
        private static float Steps(float x, float layerM, uint seed)
        {
            float k = math.floor(x / layerM), t = math.smoothstep(0.7f, 1f, x / layerM - k);
            return math.lerp(PanoramaRules.Hash01((uint)(int)k * 73856093u ^ seed), PanoramaRules.Hash01((uint)((int)k + 1) * 73856093u ^ seed), t) - 0.5f;
        }

        /// <summary>Above 0 where rock shows, at p (m: x across the face, y the height); g as in Ground, <paramref name="mPerPx"/> = the map's
        /// scale: it sets the pattern, so it is one value for the whole picture. <paramref name="hw"/> = the height along the swinging bands, <paramref name="step"/> = x broken in steps.</summary>
        private static float Shape(float2 p, float2 g, float slopeDeg, float mPerPx, uint seed, out float hw, out float step)
        {
            float a = p.x, h = p.y, small = Reads(9f, mPerPx);
            float steep = math.smoothstep(0.9f, 1.75f, g.x) - 0.6f * (1f - math.smoothstep(FromDeg, FromDeg + 8f, slopeDeg));   // 42 to 60 degrees
            // the bands follow the contour with a slow swing; whole parts of a face stay snow (clump), the gullies cut the bands into blocks
            float clump = N(a / 170f, h / 130f, 300u + seed);
            hw = h + 26f * N(a / 90f, h / 60f, 301u + seed) + 9f * N(a / 34f, h / 40f, 302u + seed);
            float band = PanoramaRules.Noise(hw / 32f, 3.7f + a / 900f, 303u + seed) - 0.56f;
            step = a + 9f * small * Steps(hw, 8f, 331u + seed);
            float block = N(step / 26f, hw / 70f, 304u + seed), bit = N(step / 9f, hw / 14f, 305u + seed) * small;
            return 0.85f * steep + 0.6f * g.y + 1.25f * band + 0.75f * block + 1.6f * clump + 0.26f * bit - 0.56f;
        }

        /// <summary>High where snow lies on a ledge: long thin layers along the bands, <paramref name="lay"/> m apart, on some parts of a face more
        /// than on others; <paramref name="up"/> shifts them by a share of a layer.</summary>
        private static float Ledges(float2 p, float hw, float lay, float up, uint seed) =>
            PanoramaRules.Noise((hw + 0.4f * lay * N(p.x / (1.7f * lay), p.y / 40f, 309u + seed)) / lay + up, p.x / (9f * lay), 306u + seed) + 0.34f * N(p.x / 38f, p.y / 44f, 310u + seed);

        /// <summary>The rock at ground point <paramref name="p3"/> (PointAt), one pixel to the right of it and one below, on a face that lies across the view or,
        /// with <paramref name="side"/>, along it; <paramref name="sunA"/> = the sun's part along the face.</summary>
        private static Rock Face<TH>(ref TH hf, in PanoramaRules.View v, float3 p3, float3 right3, float3 below3, bool side, float sunA, in PanoramaRules.LightSample l, float2 g)
            where TH : struct, PanoramaRules.IHeightField
        {
            uint seed = side ? 100u : 0u;
            float mPerPx = 1f / v.Scale;
            float2 p = side ? p3.yz : p3.xz;
            float f = Shape(p, g, l.SlopeDeg, mPerPx, seed, out float hw, out float step);
            if (f < -Clear)
                return default;
            float2 right = side ? right3.yz : right3.xz, below = side ? below3.yz : below3.xz, m = math.max(math.max(math.abs(right - p), math.abs(below - p)), 0.05f);
            float a = p.x, h = p.y, s = sunA < 0f ? -1f : 1f, edge = math.max(0.025f, 0.055f * math.cmax(m));
            // the edge is as wide as the shape changes from this pixel to the next ones; the ground there matters only near the edge
            float2 gRight = g, gBelow = g;
            if (f < Clear)
            {
                Ground(ref hf, v, right3, out _, out gRight);
                Ground(ref hf, v, below3, out _, out gBelow);
            }
            float fRight = Shape(right, gRight, l.SlopeDeg, mPerPx, seed, out float hwRight, out _), fBelow = Shape(below, gBelow, l.SlopeDeg, mPerPx, seed, out float hwBelow, out _);
            edge = math.max(edge, 1.3f * math.max(math.abs(fRight - f), math.abs(fBelow - f)));
            Rock r = default;
            r.Cover = math.smoothstep(-edge, edge, f);
            r.Shadow = math.smoothstep(-0.22f, 0f, f) * (1f - r.Cover);
            if (r.Cover <= 0f)
                return r;
            float lay = math.max(LedgeM, LedgePx * mPerPx), ledge = Ledges(p, hw, lay, 0f, seed);
            float soft = math.max(0.09f, 1.3f * math.max(math.abs(Ledges(right, hwRight, lay, 0f, seed) - ledge), math.abs(Ledges(below, hwBelow, lay, 0f, seed) - ledge)));
            float holds = 0.1f * (1f - math.smoothstep(0.9f, 1.75f, g.x)) - 0.71f;
            r.Ledge = math.smoothstep(-soft, soft, ledge + holds);
            r.Under = math.smoothstep(-soft, soft, Ledges(p, hw, lay, 0.32f, seed) + holds);
            // pillars down the face: the flank toward the sun is lit, the one behind it in shade, a crack where two meet
            float pillar = N(step / 13f, hw / 40f, 307u + seed), flank = N((step + 4f * s) / 13f, hw / 40f, 307u + seed) - pillar;
            float crack = (1f - math.smoothstep(0f, math.max(1.2f, 0.9f * m.x) / 8f, math.abs(pillar))) * Reads(3.6f, m.x);
            r.Under = math.max(r.Under, 0.8f * crack) * (1f - r.Ledge);
            r.Light = math.saturate(0.5f + 0.9f * (l.Tone - 0.62f) - 2.4f * math.saturate(1.5f / m.x) * flank) * math.lerp(0.46f, 1f, l.Lit);
            r.Grain = 2f * N(a / 3.2f, h / 14f, 308u + seed) * Reads(4f, m.x);
            return r;
        }

        /// <summary>The rock over the snow color <paramref name="c"/>; <paramref name="lit"/> 1 in the sun .. 0 in a cast shadow.</summary>
        public static float3 Paint(float3 c, in Rock r, float lit, float groom)
        {
            float cover = 0.96f * r.Cover * (1f - groom);
            c *= math.lerp(new float3(1f), SnowBeside, r.Shadow * (1f - groom) * (0.4f + 0.6f * lit));
            if (cover <= 0f)
                return c;
            float t = 2f * math.smoothstep(0.12f, 0.88f, r.Light);
            float3 rc = (t < 1f ? math.lerp(Shade, Mid, t) : math.lerp(Mid, Sun, t - 1f)) * (1f + 0.14f * r.Grain);
            rc = math.lerp(math.lerp(rc, Dark, 0.75f * r.Under), math.lerp(LedgeShade, LedgeSun, lit), 0.92f * r.Ledge);
            return math.lerp(c, rc, cover);
        }
    }
}
