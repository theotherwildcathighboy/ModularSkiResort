// Storm holds. Pure file (System only), linked into
// tests/ResortBatch (AV-W). A storm hold keeps the lifts high on the mountain from taking new riders while the weather is bad. Nothing is
// saved: the hold is a pure function of the date's weather table, the live weather, the lifts and the trails, recomputed each game hour
// (SkiHazardSystem.Storm.cs).
//   Severity     precipitation + 0.3 x cloudiness. No fog term (the natural fog value draws nothing in 1.7.0f1) and no frequency
//                factor (scaling the precipitation collapsed the class order). The design's first guess (precipitation >= 0.7 and
//                cloudiness >= 0.8) never fires on the fixture climates, hence this form.
//   Thresholds   chair 0.65, gondola 0.80, tram 1.00. A storm hour needs precipitation of at least MinPrecip.
//   Budget       BuildPlan turns the year table into a plan of held hours: a storm event is at most MaxEventHours consecutive storm hours (the
//                strongest window of a run), at most one event per game day (the strongest), and the year keeps at most ChairHours /
//                GondolaHours / TramHours held hours per class (at 100 %, per 288-hour table: the frequency option scales the budget, not
//                the weather) and never more than MaxYearShare of the year. The strongest events are served first. A table with more than
//                OverrideShare of its hours in storm is a pinned weather (a developer or mod override): it holds nothing.
//   Live check   the plan is the table's; a held hour also needs the LIVE precipitation at MinPrecip (LevelAt), so table and screen agree and
//                a weather pinned after the table was sampled cannot hold lifts all year.
//   Hold-over    the hour after a planned hour is held too (HoldOverHours; it does not count in the budget).
//   Exposed      a lift whose top lies in the upper third of its ski area's vertical (the area's trails: lowest bottom to highest top), for an
//                Area with at least MinVerticalM of vertical, and within MaxTopToTrailM of the nearest trail top.
//   Wait         a hold is a timed wait like the morning Control (HazardRules.WaitsForOpening with the storm input): riders keep their place in
//                line, the ski day counts the lift, the carriers run until empty and hold.

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public static class StormRules
    {
        public const float MinPrecip = 0.35f;
        public const float CloudWeight = 0.3f;
        public const float ChairAt = 0.65f, GondolaAt = 0.80f, TramAt = 1.00f;
        public const int HoldOverHours = 1;
        public const int MaxEventHours = 3;
        public const int ChairHours = 12, GondolaHours = 6, TramHours = 3;   // per 288-hour table at 100 %
        public const int ReferenceYearHours = 288;
        public const float MaxYearShare = 0.08f, OverrideShare = 0.25f;
        public const float ExposedFromFraction = 2f / 3f;   // the top is at or above bottom + this x vertical
        public const float MinVerticalM = 30f;
        public const float MaxTopToTrailM = 300f;
        public const int FrequencyMinPct = 25, FrequencyMaxPct = 200;

        /// <summary>The storm class of a lift type (SkiCatalog LiftTypeDef.Id): 1 chair (fixedGrip, detachable), 2 gondola, 3 tram,
        /// 0 never held: the T-bar (its riders stand on the snow, nothing hangs in the wind) and an unknown type.</summary>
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
                case "tbar":
                default:
                    return 0;
            }
        }

        /// <summary>The type runs through every storm by design (not for want of a class).</summary>
        public static bool RunsInStorms(string liftTypeId) => liftTypeId == "tbar";

        /// <summary>The hour's severity: precipitation + CloudWeight x cloudiness, 0 under MinPrecip (and for a NaN precipitation).</summary>
        public static float Severity(float precip, float cloud)
        {
            if (!(precip >= MinPrecip))
                return 0f;
            return precip + CloudWeight * (cloud >= 0f ? cloud : 0f);
        }

        /// <summary>The strongest storm class a severity stops: 0 none, 1 chairs, 2 chairs and gondolas, 3 all.</summary>
        public static int LevelOf(float severity) =>
            severity >= TramAt ? 3 : severity >= GondolaAt ? 2 : severity >= ChairAt ? 1 : 0;

        /// <summary>The held hours of a year table, one level (0..3) per hour: the budgeted plan (see the header). <paramref name="rawHours"/>
        /// = hours at any storm level before the budget; <paramref name="pinned"/> = the table reads as a pinned weather (nothing held).
        /// Deterministic. An empty table gives an empty plan.</summary>
        public static byte[] BuildPlan(float[] precip, float[] cloud, int frequencyPct, out int rawHours, out bool pinned)
        {
            rawHours = 0;
            pinned = false;
            int n = precip == null ? 0 : precip.Length;
            var plan = new byte[n];
            if (n == 0 || cloud == null || cloud.Length < n)
                return plan;
            var sev = new float[n];
            var lvl = new int[n];
            for (int h = 0; h < n; h++)
            {
                sev[h] = Severity(precip[h], cloud[h]);
                lvl[h] = LevelOf(sev[h]);
                if (lvl[h] > 0)
                    rawHours++;
            }
            if (rawHours == 0)
                return plan;
            if (rawHours > n * OverrideShare)
            {
                pinned = true;
                return plan;
            }
            // events: per run of storm hours the strongest window of at most MaxEventHours; per day the strongest event
            var events = new List<Event>();
            for (int h = 0; h < n;)
            {
                if (lvl[h] == 0)
                {
                    h++;
                    continue;
                }
                int end = h;
                while (end + 1 < n && lvl[end + 1] > 0)
                    end++;
                int len = Math.Min(MaxEventHours, end - h + 1);
                int bestAt = h;
                float bestSum = -1f;
                for (int s = h; s + len - 1 <= end; s++)
                {
                    float sum = 0f;
                    for (int k = 0; k < len; k++)
                        sum += sev[s + k];
                    if (sum > bestSum)
                    {
                        bestSum = sum;
                        bestAt = s;
                    }
                }
                float peak = 0f;
                for (int k = 0; k < len; k++)
                    peak = Math.Max(peak, sev[bestAt + k]);
                events.Add(new Event { Start = bestAt, Len = len, Peak = peak });
                h = end + 1;
            }
            var perDay = new Dictionary<int, Event>();
            foreach (Event e in events)
            {
                int day = e.Start / 24;
                if (!perDay.TryGetValue(day, out Event cur) || e.Peak > cur.Peak)
                    perDay[day] = e;
            }
            var kept = new List<Event>(perDay.Values);
            kept.Sort((a, b) => b.Peak != a.Peak ? b.Peak.CompareTo(a.Peak) : a.Start.CompareTo(b.Start));
            float f = Math.Max(FrequencyMinPct, Math.Min(FrequencyMaxPct, frequencyPct)) / 100f * n / ReferenceYearHours;
            int[] budget =
            {
                0, (int)Math.Round(ChairHours * f, MidpointRounding.AwayFromZero), (int)Math.Round(GondolaHours * f, MidpointRounding.AwayFromZero),
                (int)Math.Round(TramHours * f, MidpointRounding.AwayFromZero),
            };
            int cap = (int)Math.Floor(MaxYearShare * n);
            var used = new int[4];
            int total = 0;
            foreach (Event e in kept)
            {
                for (int k = 0; k < e.Len; k++)
                {
                    int h = e.Start + k;
                    if (total >= cap)
                        break;
                    int level = 0;
                    for (int c = 1; c <= lvl[h]; c++)
                    {
                        if (used[c] >= budget[c])
                            break;
                        level = c;
                    }
                    if (level == 0)
                        continue;
                    for (int c = 1; c <= level; c++)
                        used[c]++;
                    plan[h] = (byte)level;
                    total++;
                }
            }
            return plan;
        }

        private struct Event
        {
            public int Start, Len;
            public float Peak;
        }

        /// <summary>The level in force at <paramref name="hour"/>: the plan's level when the live precipitation is at MinPrecip (a NaN live
        /// value does not hold), or the hold-over of the hour before it (the table repeats every year: hour -1 is the last hour).</summary>
        public static int LevelAt(byte[] plan, int hour, float livePrecip)
        {
            if (plan == null || plan.Length == 0 || hour < 0 || hour >= plan.Length)
                return 0;
            int level = livePrecip >= MinPrecip ? plan[hour] : 0;
            for (int k = 1; k <= HoldOverHours; k++)
                level = Math.Max(level, plan[((hour - k) % plan.Length + plan.Length) % plan.Length]);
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

        /// <summary>The lift's top is near enough to a trail top to be judged by that trail's area (squared distance in plan).</summary>
        public static bool NearTrail(float nearestTopDist2) => nearestTopDist2 <= MaxTopToTrailM * MaxTopToTrailM;

        /// <summary>Held hours of a plan per class (index 1..3 = hours with a level of at least that class; index 0 = hours with any level).</summary>
        public static int[] YearHours(byte[] plan)
        {
            var n = new int[4];
            if (plan == null)
                return n;
            foreach (byte l in plan)
            {
                if (l > 0)
                    n[0]++;
                for (int c = 1; c <= l && c <= 3; c++)
                    n[c]++;
            }
            return n;
        }
    }
}
