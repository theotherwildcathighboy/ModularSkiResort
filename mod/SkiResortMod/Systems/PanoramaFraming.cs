// The panorama's framing rules: how much of the picture the skiing gets. Pure code (Unity.Mathematics only, no allocation), shared by
// the frame step (PanoramaWork.FrameAt, ScanScore) and the test host.
// - Squeeze: ground far outside the trails (one long lift, one tall peak) is drawn at a smaller scale, as a painter of trail maps does.
//   The map from plan to picture stays monotone in both axes, so what hides what does not change.
// - FrontDrop: ground nearer than the resort that stands above the picture's bottom edge falls away toward the viewer.
// - ViewScore: a view is worth more when its trails cover more of the picture.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaFraming
    {
        /// <summary>PanoramaState.Framing: Plain fits every trail, lift and peak at one scale; Fitted uses the rules of this file.</summary>
        public const int Plain = 0, Fitted = 1;

        /// <summary>The share of the trail weight that may lie outside the core: above it, and beside it on each side.</summary>
        public const float OutsideUp = 0.08f, OutsideSide = 0.04f;

        /// <summary>The ground outside the core gets at most this share of the core's size before it is squeezed, and is never drawn
        /// smaller than KeepUp / KeepSide of the core's scale (a peak must still read as the mountain's top; a peak squeezed more
        /// from the side than from above turns into a needle).</summary>
        public const float RoomUp = 0.40f, RoomSide = 0.20f, KeepUp = 0.45f, KeepSide = 0.70f;

        /// <summary>The scale eases over this share of the core's size, so no trail or ridge shows a kink.</summary>
        public const float EaseShare = 0.15f;

        /// <summary>A trail's weight: the square root of its length, no more than a trail of this length counts (a bowl's outline is long).</summary>
        public const float WeightCapM = 1200f;
        public const float StationWeight = 6f;
        public static float TrailWeight(float lengthM, bool loop) => math.sqrt(math.min(loop ? 0.5f * lengthM : lengthM, WeightCapM));

        public const int Bins = 256;

        /// <summary>The view score's picture grid: Cells x Cells over the frame.</summary>
        public const int Cells = 64;

        /// <summary>From this scale on (px/m in a 1024 px picture) a larger drawing is worth nothing more to the view's score, and from this
        /// spread on (the cells the trails cross over the cells their full length would cross at the view's scale) a wider one.</summary>
        public const float FullScale = 0.42f, FullSpread = 0.70f;

        /// <summary>What a view straight down the mountain loses of its score (ViewScore).</summary>
        public const float DownLoss = 0.6f;

        /// <summary>The azimuth score times the square roots of the drawn size and of the spread: trails drawn large and side by side beat
        /// trails drawn small or on top of each other, yet a hidden trail still costs more than a smaller picture. A view down the mountain (<paramref name="uphillCos"/> below 0)
        /// loses up to DownLoss, by how far the lifts agree on a direction (<paramref name="agree"/>: 1 = all the same, 0 = they cancel).</summary>
        public static float ViewScore(float azimuthScore, int cells, float trailM, float uphillCos, float agree, in PanoramaRules.View v)
        {
            float size = v.Scale * 1024f / v.Width / FullScale;
            float spread = trailM > 0f ? cells / (trailM * v.Scale * Cells / v.Width) / FullSpread : 1f;
            return azimuthScore * (1f + DownLoss * agree * math.min(0f, uphillCos)) * math.sqrt(math.clamp(size, 0.05f, 1f) * math.clamp(spread, 0.05f, 1f));
        }

        /// <summary>A lake or a river in sight makes a view worth up to WaterGain more, all of it from this share of the picture on.</summary>
        public const float WaterGain = 0.20f, WaterFull = 0.08f;

        public static float WaterWorth(float share) => 1f + WaterGain * math.saturate(share / WaterFull);

        /// <summary>A distance <paramref name="s"/> past a knee, drawn at scale 1 easing to <paramref name="keep"/> over <paramref name="ease"/>.</summary>
        public static float Ease(float s, float keep, float ease) =>
            s <= 0f ? s : s < ease ? s - (1f - keep) * s * s / (2f * ease) : ease * (1f + keep) * 0.5f + keep * (s - ease);

        /// <summary>The inverse of Ease.</summary>
        public static float Unease(float y, float keep, float ease)
        {
            if (y <= 0f)
                return y;
            float full = ease * (1f + keep) * 0.5f;
            if (y >= full)
                return ease + (y - full) / keep;
            float a = (1f - keep) / (2f * ease);
            return a < 1e-7f ? y : (1f - math.sqrt(math.max(0f, 1f - 4f * a * y))) / (2f * a);
        }

        /// <summary>The value below which <paramref name="share"/> of the weight lies. Samples: records of <paramref name="stride"/> floats, the
        /// value at <paramref name="at"/>, the weight last. A histogram, so no sort and the same result in any order.</summary>
        public static float Quantile<TF>(ref TF samples, int count, int stride, int at, float lo, float hi, float share, ref TF bins) where TF : struct, PanoramaPasses.IFloats
        {
            bins.Resize(Bins);
            for (int i = 0; i < Bins; i++)
                bins.Set(i, 0f);
            float inv = Bins / math.max(hi - lo, 1e-3f), total = 0f;
            for (int i = 0; i < count; i++)
            {
                float w = samples.Get(i * stride + stride - 1);
                int b = math.clamp((int)((samples.Get(i * stride + at) - lo) * inv), 0, Bins - 1);
                bins.Set(b, bins.Get(b) + w);
                total += w;
            }
            float want = share * total, sum = 0f;
            for (int i = 0; i < Bins; i++)
            {
                float w = bins.Get(i);
                if (sum + w >= want)
                    return lo + (i + (w > 0f ? math.saturate((want - sum) / w) : 0f)) / inv;
                sum += w;
            }
            return hi;
        }

        /// <summary>The scale kept outside the core for <paramref name="outside"/> meters with <paramref name="room"/> meters of picture.</summary>
        public static float KeepOf(float outside, float room, float least) => outside <= room ? 1f : math.clamp(room / outside, least, 1f);

        /// <summary>Sets the view's squeeze from the content's samples (records: lateral, up, weight; both raw) and the frame's raw box, and
        /// returns the box as drawn. Only the axis that limits the scale is squeezed, and no more than until the other one does.</summary>
        public static void Squeeze<TF>(ref PanoramaRules.View v, ref TF samples, int count, ref TF bins, float bandAspect,
            ref float lMin, ref float lMax, ref float uMin, ref float uMax) where TF : struct, PanoramaPasses.IFloats
        {
            v.KeepU = v.KeepL0 = v.KeepL1 = 0f;
            if (count == 0)
                return;
            float a = Quantile(ref samples, count, 3, 0, lMin, lMax, OutsideSide, ref bins);
            float b = Quantile(ref samples, count, 3, 0, lMin, lMax, 1f - OutsideSide, ref bins);
            float top = Quantile(ref samples, count, 3, 1, uMin, uMax, 1f - OutsideUp, ref bins);
            float core = math.max(b - a, 1f), coreU = math.max(top - uMin, 1f);
            float k0 = KeepOf(a - lMin, RoomSide * core, KeepSide), k1 = KeepOf(lMax - b, RoomSide * core, KeepSide), ku = KeepOf(uMax - top, RoomUp * coreU, KeepUp);
            v.KneeL0 = a;
            v.KneeL1 = b;
            v.KneeU = top;
            v.EaseL = EaseShare * core;
            v.EaseU = EaseShare * coreU;
            float l0 = lMin, l1 = lMax, u1 = uMax, floor = uMin;
            float Wide(float t) => (b - a) + Ease(a - l0, math.lerp(1f, k0, t), EaseShare * core) + Ease(l1 - b, math.lerp(1f, k1, t), EaseShare * core);
            float Tall(float t) => (top - floor) + Ease(u1 - top, math.lerp(1f, ku, t), EaseShare * coreU);
            // full squeeze on both axes, then the axis with room to spare gives its squeeze back
            float tl = 1f, tu = 1f;
            float wide = Wide(1f), tall = Tall(1f);
            if (tall > wide * bandAspect)
                tl = Relax(Wide(0f), wide, tall / bandAspect);
            else
                tu = Relax(Tall(0f), tall, wide * bandAspect);
            v.KeepL0 = Off(math.lerp(1f, k0, tl));
            v.KeepL1 = Off(math.lerp(1f, k1, tl));
            v.KeepU = Off(math.lerp(1f, ku, tu));
            lMin = SideOf(v, lMin);
            lMax = SideOf(v, lMax);
            uMax = UpwardOf(v, uMax);
        }

        /// <summary>How much of the squeeze an axis needs (0 .. 1) to go from <paramref name="open"/> to <paramref name="limit"/> meters.</summary>
        private static float Relax(float open, float tight, float limit) =>
            open <= limit ? 0f : open - tight < 1f ? 1f : math.saturate((open - limit) / (open - tight));

        private static float Off(float keep) => keep > 0.985f ? 0f : keep;

        /// <summary>A raw screen-up value (m) as the view draws it.</summary>
        public static float UpwardOf(in PanoramaRules.View v, float u) =>
            v.KeepU <= 0f || u <= v.KneeU ? u : v.KneeU + Ease(u - v.KneeU, v.KeepU, v.EaseU);

        /// <summary>A raw lateral value (m) as the view draws it.</summary>
        public static float SideOf(in PanoramaRules.View v, float l) =>
            v.KeepL0 > 0f && l < v.KneeL0 ? v.KneeL0 - Ease(v.KneeL0 - l, v.KeepL0, v.EaseL)
            : v.KeepL1 > 0f && l > v.KneeL1 ? v.KneeL1 + Ease(l - v.KneeL1, v.KeepL1, v.EaseL) : l;

        /// <summary>The inverse of SideOf.</summary>
        public static float SideFrom(in PanoramaRules.View v, float s) =>
            v.KeepL0 > 0f && s < v.KneeL0 ? v.KneeL0 - Unease(v.KneeL0 - s, v.KeepL0, v.EaseL)
            : v.KeepL1 > 0f && s > v.KneeL1 ? v.KneeL1 + Unease(s - v.KneeL1, v.KeepL1, v.EaseL) : s;

        /// <summary>The front columns sampled for the ground above the picture's bottom edge, and the drop's margin (m of screen-up).</summary>
        public const int FrontColumns = 128;
        public const float FrontMarginM = 20f;

        /// <summary>How far (m of screen-up) the ground at the view's front edge stands above the picture's bottom edge: 0 when every column
        /// starts below it. A column that starts above it would repeat its first point down to the edge (vertical stripes).</summary>
        public static float FrontShort<TH, TT>(ref TH hf, ref TT fTab, ref TT cTab, in PanoramaRules.View v)
            where TH : struct, PanoramaRules.IHeightField where TT : struct, TrailMapRules.IFloatGrid
        {
            float worst = 0f;
            for (int i = 0; i <= FrontColumns; i++)
            {
                float2 q = PanoramaRules.WorldOf(v, PanoramaRules.LateralAt(v, v.Width * i / (float)FrontColumns), v.DMin);
                float row = v.RowBase - PanoramaRules.UpOf(ref fTab, ref cTab, v, v.DMin, hf.Height(q.x, q.y)) * v.Scale;
                worst = math.max(worst, (v.Height - row) / v.Scale);
            }
            return worst > 0f ? worst + FrontMarginM : 0f;
        }
    }
}
