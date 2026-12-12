// The trail light pools (seen in game as hard-edged opaque white ovals, "fried eggs", lined up along the run and spilling into
// the forest). Our run masts (SkiPisteFloodlight / Low / Tall, tools/shipped-prefabs.json) carry three SkiPisteFloodSource spots each, 8,
// 12 or 16 m up, pitched PitchDeg below the horizon and aimed into the trail (MastAimRules). As authored (the prefab JSON, kept as is) the
// spot's inner cone is 75 % of its 110 degree cone, so the light is flat over most of the cone and drops at its rim: on bright snow a
// flat white half oval with a hard rim, its brightest spot about 5 m from the mast and over-exposed. The look here keeps the cone, the
// range (the range window is the far guard: a 30 m range ends the pool near the far wall of a 30 m trail), the color and the dimmer (a
// dimmer over 1 is not proven in HDRP), and narrows the inner cone (SoftInnerPct): the light falls off from the axis to the rim, no flat
// top, and the brightest spot moves to about 10 m from the mast, into the trail, at about a third of the old peak. TrailLightLookSystem
// writes it onto our own effect prefab at a load; vanilla's
// LightCullingSystem reads these managed fields every frame (1.7.0f1 Game.Effects/LightCullingSystem.cs:417-495). Pure: the ground
// illuminance model below drives the host gates (TrailBatch TB-Y6) and the CPU preview. No Unity types.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One spot as the ground pool model reads it.</summary>
    internal struct TrailLightSpot
    {
        public float InnerPct;   // inner cone, % of the cone (HDRP innerSpotPercent)
        public float RangeM;     // the range window's end
        public float Dimmer;     // HDRP lightDimmer
    }

    internal static class TrailLightRules
    {
        // ---- as authored (gamedata-mirror SkiPisteFloodSource.Prefab, SkiPisteFloodlight*.Prefab)
        public const float SpotAngleDeg = 110f;
        public const float AuthoredInnerPct = 75f;
        public const float AuthoredRangeM = 30f;
        public const float AuthoredDimmer = 1f;
        public const float LuxAt = 10f, LuxAtDistanceM = 17f;    // m_Intensity 10 lux at m_LuxAtDistance 17 m (LightUnit 2 = lux)
        public const float PitchDeg = 25f;                       // the effect's rotation: quaternion x 0.21644, w 0.97630
        public const float MountStandardM = 12.03f, MountLowM = 8.03f, MountTallM = 16.03f;

        // ---- the soft look (TrailLightLookSystem writes these)
        public const float SoftInnerPct = 20f;
        public const float SoftDimmer = AuthoredDimmer;
        public const float SoftRangeM = AuthoredRangeM;

        public static TrailLightSpot Authored => new TrailLightSpot { InnerPct = AuthoredInnerPct, RangeM = AuthoredRangeM, Dimmer = AuthoredDimmer };
        public static TrailLightSpot Soft => new TrailLightSpot { InnerPct = SoftInnerPct, RangeM = SoftRangeM, Dimmer = SoftDimmer };

        /// <summary>The illuminance (lux) on flat ground of one spot <paramref name="heightM"/> up, aimed along +forward and pitched
        /// PitchDeg down, at a ground point <paramref name="forwardM"/> ahead of the mast and <paramref name="sideM"/> to its side. HDRP's
        /// punctual model: intensity (cd) / d^2 x the ground's cosine x the cone's angular falloff (a linear ramp between the outer
        /// and inner cosines, squared) x the range window (1 - (d / r)^4)^2, times the dimmer.</summary>
        public static float GroundLux(in TrailLightSpot s, float heightM, float forwardM, float sideM)
        {
            float3 v = new float3(sideM, -heightM, forwardM);
            float d2 = math.lengthsq(v);
            if (!(d2 > 1e-6f))
                return 0f;
            float d = math.sqrt(d2);
            float pitch = math.radians(PitchDeg);
            float3 axis = new float3(0f, -math.sin(pitch), math.cos(pitch));
            float cosA = math.dot(v / d, axis);
            float outer = math.radians(0.5f * SpotAngleDeg);
            float inner = outer * math.saturate(s.InnerPct / 100f);
            float cosOuter = math.cos(outer), cosInner = math.cos(inner);
            float ang = cosInner - cosOuter > 1e-5f ? math.saturate((cosA - cosOuter) / (cosInner - cosOuter)) : (cosA >= cosOuter ? 1f : 0f);
            ang *= ang;
            float ratio = d / math.max(0.1f, s.RangeM);
            float window = math.saturate(1f - ratio * ratio * ratio * ratio);
            window *= window;
            float candela = LuxAt * LuxAtDistanceM * LuxAtDistanceM;
            return s.Dimmer * candela / d2 * (heightM / d) * ang * window;
        }

        /// <summary>The steepest fall of a pool's light per meter, relative to its brightest point, over a ground window ahead of the mast:
        /// how hard its rim reads (a soft pool falls a few % a meter, a flat top with a rim drops much faster at the rim).</summary>
        public static float RimSharpness(in TrailLightSpot s, float heightM, float stepM = 0.5f)
        {
            float peak = 0f;
            for (float f = 0f; f <= 40f; f += stepM)
                for (float x = -30f; x <= 30f; x += stepM)
                    peak = math.max(peak, GroundLux(s, heightM, f, x));
            if (!(peak > 0f))
                return 0f;
            float worst = 0f;
            for (float f = 0f; f <= 40f; f += stepM)
                for (float x = -30f; x <= 30f; x += stepM)
                {
                    float e = GroundLux(s, heightM, f, x);
                    worst = math.max(worst, math.abs(GroundLux(s, heightM, f + stepM, x) - e) / stepM);
                    worst = math.max(worst, math.abs(GroundLux(s, heightM, f, x + stepM) - e) / stepM);
                }
            return worst / peak;
        }
    }
}
