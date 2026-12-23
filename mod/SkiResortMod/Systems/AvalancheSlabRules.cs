// The slide's proportions. Pure: System + Unity.Mathematics, linked into tests/ResortBatch (AV-L1..L5) and tests/TrailBatch
// (through AvalancheLookRules).
// A slide reads as one only when it is long and narrow and runs down the fall line: every width is capped (at most 50 m and a third
// of the length; Schweizer and Luetschg, ISSW 2000). Its line down the slope is SlidePathRules. The why, the sources and the rejected
// designs: EngineNotes/AvalancheSlabRules.md.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class AvalancheSlabRules
    {
        public const float WidthMaxM = 50f;          // the median width of human-triggered slabs (Schweizer and Luetschg, ISSW 2000)
        public const float LengthPerWidth = 3f;      // their median overall length is about three times the width (same source)
        public const float DepositFan = 1.2f;        // the deposit fans this much wider than the track
        public const float MinAspect = LengthPerWidth / DepositFan;   // 2.5: the length over the widest part, at least
        public const float HalfMinM = 8f;            // a slide never narrower than 16 m (the cap; a narrow trail keeps its own walls)
        public const float CapWobble = 0.15f;        // a capped side wobbles in by up to this share of the cap (never a straight cut)
        public const float ControlLengthM = 150f;    // a controlled release crown to toe, when the trail allows
        public const float MaxFallAngleDeg = 20f;    // the gate: the slide's course at most this far off the fall line
        public const float WallInsetM = 4.5f;        // = TrailRibbonRules.DebrisSideMaxInsetM: the center keeps the slide this far off the walls
        public const float CloudStepM = 20f;         // the cloud path's points along the slide's course

        /// <summary>The slab's and the track's half width cap (m) on a slide <paramref name="lengthM"/> long (crown to toe).</summary>
        public static float HalfCap(float lengthM) => HalfCap(lengthM, WidthMaxM);

        /// <summary>HalfCap with another widest track (<paramref name="widthMaxM"/>).</summary>
        public static float HalfCap(float lengthM, float widthMaxM) =>
            math.max(HalfMinM, math.min(0.5f * widthMaxM, 0.5f * math.max(0f, lengthM) / LengthPerWidth));

        /// <summary>The deposit's half width cap (m): the track's, fanned out.</summary>
        public static float DepositHalfCap(float lengthM) => DepositFan * HalfCap(lengthM);

        /// <summary>The gate: a slide <paramref name="lengthM"/> long (crown to toe), <paramref name="widestM"/> wide at its widest, whose
        /// course runs <paramref name="angleDeg"/> off the fall line, reads as a slide (long, narrow, downhill).</summary>
        public static bool ReadsAsSlide(float lengthM, float widestM, float angleDeg) =>
            lengthM >= MinAspect * widestM - 1e-3f && angleDeg <= MaxFallAngleDeg;

        /// <summary>The angle (degrees) between a plan direction and the fall line's plan direction (both any length; 90 for a zero one).</summary>
        public static float AngleDeg(float2 dir, float2 fall)
        {
            float a = math.length(dir), b = math.length(fall);
            if (a < 1e-6f || b < 1e-6f)
                return 90f;
            return math.degrees(math.acos(math.clamp(math.dot(dir, fall) / (a * b), -1f, 1f)));
        }
    }
}
