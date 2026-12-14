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
//
// The wash (no "polka dots" at night: masts far apart on one wall with three parallel spots each light round pools with dark snow
// between). Masts stand every TrailPropRules.MastSpacingM (40 m) on alternating walls, and each mast fans its three spots:
// the middle one straight across the trail, the outer two FanYawDeg up and down the trail (the side lamps sit 0.65 m left and right of
// the middle, so the left lamp turns left). The wash look reaches WashRangeM and each spot burns at WashIntensity (the prefab Effect
// m_Intensity, a plain multiplier on the light color: LightCullingSystem.cs:106 at 1.7.0f1). TrailLightLookSystem writes the fan and
// the intensity into the three mast prefabs' Effect buffers at a load (the stations' SkiPisteFloodlightLow included). Wash() is the
// ground light of a straight lit trail under a mast layout; TrailBatch TB-L gates it (overlapping pools, no new hot spot) and draws the
// before / after preview. Light count: three spots a mast, so 75 lights per km of lit trail (was 33): LightCullingSystem sorts every
// light by distance and keeps the nearest maxLightCount (2048 by default, RenderingSystem.cs:125), so a far slope drops first.

using System.Globalization;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One spot as the ground pool model reads it.</summary>
    internal struct TrailLightSpot
    {
        public float InnerPct;   // inner cone, % of the cone (HDRP innerSpotPercent)
        public float RangeM;     // the range window's end
        public float Dimmer;     // HDRP lightDimmer
        public float Intensity;  // the prefab Effect m_Intensity (a multiplier on the light color); 0 reads 1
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

        // ---- the wash (TrailLightLookSystem writes these). The cone keeps the soft look.
        public const float WashRangeM = 50f;
        public const float WashIntensity = 1.5f;
        public const float FanYawDeg = 45f;

        public static TrailLightSpot Authored => new TrailLightSpot { InnerPct = AuthoredInnerPct, RangeM = AuthoredRangeM, Dimmer = AuthoredDimmer };
        public static TrailLightSpot Soft => new TrailLightSpot { InnerPct = SoftInnerPct, RangeM = SoftRangeM, Dimmer = SoftDimmer };
        public static TrailLightSpot Wash => new TrailLightSpot { InnerPct = SoftInnerPct, RangeM = WashRangeM, Dimmer = SoftDimmer, Intensity = WashIntensity };

        /// <summary>The line of each load after the one whose writes threw (load 0 = the main menu at startup): the writes stay off for the
        /// process.</summary>
        public static string WashOffLine(int failedLoad) =>
            "TrailLights: the trail light wash is off since the failure " +
            (failedLoad > 0 ? "in load " + failedLoad.ToString(CultureInfo.InvariantCulture) : "at the main menu") +
            "; it comes back after a game restart";

        /// <summary>The yaw (degrees, + = toward local +x) of a mast spot sitting <paramref name="localX"/> m left or right of the lamp bar's
        /// middle: the middle spot aims straight ahead, a side spot FanYawDeg to its own side.</summary>
        public static float SpotYawDeg(float localX) => localX > 0.1f ? FanYawDeg : localX < -0.1f ? -FanYawDeg : 0f;

        /// <summary>The local rotation of a mast spot: yawed by <paramref name="yawDeg"/>, then pitched PitchDeg down, as the authored
        /// rotation (quaternion x 0.21644, w 0.97630) at yaw 0.</summary>
        public static quaternion SpotRotation(float yawDeg) =>
            math.mul(quaternion.RotateY(math.radians(yawDeg)), quaternion.RotateX(math.radians(PitchDeg)));

        /// <summary>The illuminance (lux) on flat ground of one spot <paramref name="heightM"/> up, aimed along +forward and pitched
        /// PitchDeg down, at a ground point <paramref name="forwardM"/> ahead of the mast and <paramref name="sideM"/> to its side. HDRP's
        /// punctual model: intensity (cd) / d^2 x the ground's cosine x the cone's angular falloff (a linear ramp between the outer
        /// and inner cosines, squared) x the range window (1 - (d / r)^4)^2, times the dimmer.</summary>
        public static float GroundLux(in TrailLightSpot s, float heightM, float forwardM, float sideM) => GroundLux(s, heightM, forwardM, sideM, 0f);

        /// <summary>GroundLux of a spot yawed <paramref name="yawDeg"/> toward +side (SpotYawDeg), times its Intensity.</summary>
        public static float GroundLux(in TrailLightSpot s, float heightM, float forwardM, float sideM, float yawDeg)
        {
            float3 v = new float3(sideM, -heightM, forwardM);
            float d2 = math.lengthsq(v);
            if (!(d2 > 1e-6f))
                return 0f;
            float d = math.sqrt(d2);
            float pitch = math.radians(PitchDeg);
            float yaw = math.radians(yawDeg);
            float3 axis = new float3(math.cos(pitch) * math.sin(yaw), -math.sin(pitch), math.cos(pitch) * math.cos(yaw));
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
            float k = s.Intensity > 0f ? s.Intensity : 1f;
            return k * s.Dimmer * candela / d2 * (heightM / d) * ang * window;
        }

        /// <summary>The light of one mast: its three spots, fanned (SpotYawDeg of -0.65 / 0 / +0.65 m) or, <paramref name="fanned"/> false,
        /// all three straight ahead as authored.</summary>
        public static float MastLux(in TrailLightSpot s, float heightM, float forwardM, float sideM, bool fanned)
        {
            float y = fanned ? FanYawDeg : 0f;
            return GroundLux(s, heightM, forwardM, sideM, -y) + GroundLux(s, heightM, forwardM, sideM, 0f) + GroundLux(s, heightM, forwardM, sideM, y);
        }

        /// <summary>The ground light over a straight lit trail <paramref name="widthM"/> wide: masts every <paramref name="spacingM"/> m,
        /// <paramref name="wallOutM"/> outside a wall, on alternating walls or all on one, aimed straight across. Read on a 1 m grid over
        /// the middle 200 m (well away from the ends), 1 m inside the walls: the 10th percentile, the mean and the most (lux).</summary>
        public static void WashOf(in TrailLightSpot s, float heightM, float widthM, float spacingM, float wallOutM, bool alternate, bool fanned,
                                  out float p10, out float mean, out float most)
        {
            const float lengthM = 600f, fromM = 200f, toM = 400f;
            int masts = (int)(lengthM / spacingM);
            var values = new System.Collections.Generic.List<float>();
            double sum = 0;
            most = 0f;
            for (float z = fromM; z <= toM; z += 1f)
                for (float x = -0.5f * widthM + 1f; x <= 0.5f * widthM - 1f; x += 1f)
                {
                    float e = 0f;
                    for (int k = 0; k < masts; k++)
                    {
                        float mz = (k + 0.5f) * spacingM;
                        if (math.abs(z - mz) > 2f * WashRangeM)
                            continue;
                        float side = alternate && (k & 1) == 1 ? 1f : -1f;      // the wall the mast stands on (-1 = left)
                        float mx = side * (0.5f * widthM + wallOutM);
                        e += MastLux(s, heightM, (x - mx) * -side, (z - mz) * -side, fanned);   // aimed across, toward the other wall
                    }
                    values.Add(e);
                    sum += e;
                    most = math.max(most, e);
                }
            values.Sort();
            p10 = values.Count > 0 ? values[values.Count / 10] : 0f;
            mean = values.Count > 0 ? (float)(sum / values.Count) : 0f;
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
