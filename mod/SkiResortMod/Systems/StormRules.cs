// Storm holds (1.1 T354e, T354-DESIGN section 5, owner call 9 = yes). Pure file (System only), linked into tests/ResortBatch (AV-W).
// A storm hold is a Close lift for the lifts high on the mountain while the weather is bad: the same boarding and loop inputs as a slide's
// debris close (HazardRules, "run until empty, then hold"), but nothing is saved: the hold is a pure function of the date's weather table,
// the lifts and the trails, recomputed each game hour (SkiHazardSystem.Storm.cs).
//   Severity     precipitation x the frequency option + 0.3 x the worse of cloudiness and fog. The design's first guess (precipitation >= 0.7
//                and cloudiness >= 0.8 or fog >= 0.6) never holds on any of the four fixture climates (4 hours over 0.7 in a year, none
//                with cloudiness 0.8), so the shipped form is the tuned one below (AV-W3 prints the year per fixture).
//   Thresholds   chair 0.65, gondola 0.80, tram 1.00 (at 100 %): the chair stops first, the tram last. A hold needs precipitation of at
//                least MinPrecip, so dull cloud alone never stops a lift.
//   Hold-over    a lift that stopped in an hour stays stopped through the next hour (HoldOverHours), so a gap of one clear hour inside a
//                storm does not flicker the board lamp.
//   Exposed      a lift whose top lies in the upper third of its ski area's vertical (the area's trails: lowest bottom to highest top),
//                for an area with at least MinVerticalM of vertical. A lift below that never stops.

using System;

namespace SkiResortMod.Systems
{
    public static class StormRules
    {
        public const float MinPrecip = 0.35f;
        public const float VisibilityWeight = 0.3f;
        public const float ChairAt = 0.65f, GondolaAt = 0.80f, TramAt = 1.00f;
        public const int HoldOverHours = 1;
        public const float ExposedFromFraction = 2f / 3f;   // the top is at or above bottom + this x vertical
        public const float MinVerticalM = 30f;
        public const int FrequencyMinPct = 25, FrequencyMaxPct = 200;

        /// <summary>The storm class of a lift type (SkiCatalog LiftTypeDef.Id): 1 chair (fixedGrip, detachable), 2 gondola, 3 tram,
        /// 0 unknown (never held).</summary>
        public static int ClassOf(string liftTypeId)
        {
            switch (liftTypeId)
            {
                case "fixedGrip":
                case "detachable":
                    return 1;
                case "gondola":
                    return 2;
                case "tram":
                    return 3;
                default:
                    return 0;
            }
        }

        /// <summary>The hour's severity. NaN inputs read 0. <paramref name="frequencyPct"/> is the "Hazard frequency" option, clamped.</summary>
        public static float Severity(float precip, float cloud, float fog, int frequencyPct)
        {
            if (!(precip >= MinPrecip))
                return 0f;
            float f = Math.Max(FrequencyMinPct, Math.Min(FrequencyMaxPct, frequencyPct)) / 100f;
            float vis = Math.Max(cloud >= 0f ? cloud : 0f, fog >= 0f ? fog : 0f);
            return precip * f + VisibilityWeight * vis;
        }

        /// <summary>The strongest storm class a severity stops: 0 none, 1 chairs, 2 chairs and gondolas, 3 all.</summary>
        public static int LevelOf(float severity) =>
            severity >= TramAt ? 3 : severity >= GondolaAt ? 2 : severity >= ChairAt ? 1 : 0;

        /// <summary>The level in force at <paramref name="hour"/> of the year table: the strongest of the hour and the HoldOverHours before
        /// it (the table repeats every year: hour -1 is the last hour). 0 for an empty table or an hour outside it.</summary>
        public static int LevelAt(float[] precip, float[] cloud, float[] fog, int hour, int frequencyPct)
        {
            if (precip == null || cloud == null || precip.Length == 0 || hour < 0 || hour >= precip.Length || cloud.Length < precip.Length)
                return 0;
            int level = 0;
            for (int k = 0; k <= HoldOverHours; k++)
            {
                int h = ((hour - k) % precip.Length + precip.Length) % precip.Length;
                float fg = fog != null && h < fog.Length ? fog[h] : 0f;
                level = Math.Max(level, LevelOf(Severity(precip[h], cloud[h], fg, frequencyPct)));
            }
            return level;
        }

        /// <summary>The lift is held at this level: its class is known and not above the level.</summary>
        public static bool Holds(int liftClass, int level) => liftClass > 0 && level >= liftClass;

        /// <summary>The top of a lift is exposed: the area has the vertical for it and the top lies in its upper third.</summary>
        public static bool Exposed(float topY, float areaBottomY, float areaTopY)
        {
            float vertical = areaTopY - areaBottomY;
            if (!(vertical >= MinVerticalM) || float.IsNaN(topY))
                return false;
            return topY >= areaBottomY + ExposedFromFraction * vertical - 1e-3f;
        }

        /// <summary>Storm hours of a year table per class (index 1..3 = hours with a level of at least that class; index 0 = hours with any
        /// level). The year-line numbers of "Hazard [storm]" and AV-W3.</summary>
        public static int[] YearHours(float[] precip, float[] cloud, float[] fog, int frequencyPct)
        {
            var n = new int[4];
            if (precip == null)
                return n;
            for (int h = 0; h < precip.Length; h++)
            {
                int level = LevelAt(precip, cloud, fog, h, frequencyPct);
                if (level > 0)
                    n[0]++;
                for (int c = 1; c <= level; c++)
                    n[c]++;
            }
            return n;
        }
    }
}
