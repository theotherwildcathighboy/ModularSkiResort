// The ski area snow report: the pure part. SkiSnowReportSystem reads the game and calls these.
//   Snowfall comes from the climate, not from depth changes. The weather is a pure function of the date and repeats every game year
//   (ClimateSystem.cs:607-654, 1.6.2f1), so the snowfall of any past hour at any elevation follows from that hour's climate sample. An hour
//   snows at an elevation when RunSnowRules.MapAddHour holds (the map's add: precipitation at MapAddPrecipMin and the lapsed air at or under
//   freezing, both measured with the bridge). It adds CmPerSnowHour, a flat amount whatever the precipitation (the snow map's as-fallen add, the snow the depth row
//   settles). Melt and drift do not subtract: the report counts what fell, as a resort's does. The 24-hour row shows that snow settled (SettledNewCm), the season row
//   as fallen. Nothing is saved: a load rebuilds every total from the date.
//   Windows: the last 24 game hours (current hour included), and the season from the first hour of the snow season's first month
//   (SeasonFirstMonthOf: the gun season's) up to now, wrapping over the year start. No "7 days": a game day advances the calendar by a
//   month (12 days a year), so seven days outlast any winter.
// Pure file (System, SkiDayRules, RunSnowRules, SnowGunPlumeRules). tests/ResortBatch links it (SnowReportTests).

using System;

namespace SkiResortMod.Systems
{
    public static class SnowReportRules
    {
        /// <summary>Snow added by one game hour that snows, in cm, at any precipitation: the snow map's as-fallen add
        /// (RunSnowRules.MapAddPerPrecipHourM), so the season row and the depth row read the same snow. The kernel's C# call site alone
        /// (_AddMultiplier 1e-5 x _Timestep 0.2 per dispatch, SnowSystem.cs:455-481, 1.6.2f1) does not give the rate: the add form is compiled HLSL.</summary>
        public const float CmPerSnowHour = RunSnowRules.MapAddPerPrecipHourM * 100f;

        public const int HoursInWindow = 24;   // "last 24 hours"
        public const int MonthsPerYear = 12;

        /// <summary>The snow season's first calendar month (1..12) for a climate winter starting at <paramref name="winterStart"/>
        /// (normalized year, wraps): the gun season's first month, SnowGunPlumeRules.MonthsBeforeWinter before the winter (October for a
        /// December winter, April for a June one). The pass season starts months earlier, in the warmest weeks, which a snow report never
        /// names as its start. A value that is not finite reads the December winter.</summary>
        public static int SeasonFirstMonthOf(float winterStart)
        {
            float w = float.IsNaN(winterStart) || float.IsInfinity(winterStart) ? 11f / MonthsPerYear : winterStart - (float)Math.Floor(winterStart);
            int winterMonth0 = (int)Math.Round(w * MonthsPerYear, MidpointRounding.AwayFromZero) % MonthsPerYear;
            int before = (int)Math.Round(SnowGunPlumeRules.MonthsBeforeWinter);
            return ((winterMonth0 - before) % MonthsPerYear + MonthsPerYear) % MonthsPerYear + 1;
        }

        /// <summary>The first hour key of calendar month <paramref name="month0"/> (0..11): the smallest h with SkiDayRules.MonthOfHour(h) ==
        /// month0, ceil(month0 x 24 x days / 12). Integer arithmetic.</summary>
        public static int MonthStartHour(int month0, int daysPerYear)
        {
            int days = daysPerYear < 1 ? 1 : daysPerYear;
            int m = month0 < 0 ? 0 : month0 > MonthsPerYear - 1 ? MonthsPerYear - 1 : month0;
            return (m * 24 * days + MonthsPerYear - 1) / MonthsPerYear;
        }

        /// <summary>The hours of the season so far, the current hour included: from the season's first hour to <paramref name="hourKey"/>,
        /// wrapping over the year start. 1..hoursPerYear.</summary>
        public static int SeasonHours(int hourKey, int seasonStartHour, int hoursPerYear)
        {
            if (hoursPerYear < 1)
                return 0;
            int d = (hourKey - seasonStartHour) % hoursPerYear;
            if (d < 0)
                d += hoursPerYear;
            return d + 1;
        }

        /// <summary>One hour's snowfall in cm at an elevation: CmPerSnowHour when the hour snows there (RunSnowRules.MapAddHour: precipitation
        /// at the map's add threshold, air at or under the map's add cut), else 0. A light hour counts as much as a heavy one, as the map adds it.</summary>
        public static float HourSnowCm(float precipitation, float ambientC, float elevationM, float baseHeightM, float lapsePerM, float freezingC)
            => RunSnowRules.MapAddHour(precipitation, ambientC, elevationM, baseHeightM, lapsePerM, freezingC) ? CmPerSnowHour : 0f;

        /// <summary>The snowfall in cm over the <paramref name="hours"/> hours ending at <paramref name="hourKey"/> (included), wrapping over
        /// the year start. The arrays hold one climate sample per hour of the year (index = hour key). -1 when they are missing or short.</summary>
        public static float SnowfallCm(float[] precip, float[] ambient, int hourKey, int hours, float elevationM, float baseHeightM,
            float lapsePerM, float freezingC)
        {
            if (precip == null || ambient == null || precip.Length == 0 || ambient.Length != precip.Length || IsBad(elevationM))
                return -1f;
            int n = precip.Length;
            if (hours > n)
                hours = n;
            double sum = 0.0;
            for (int k = 0; k < hours; k++)
            {
                int h = (hourKey - k) % n;
                if (h < 0)
                    h += n;
                sum += HourSnowCm(precip[h], ambient[h], elevationM, baseHeightM, lapsePerM, freezingC);
            }
            return (float)sum;
        }

        /// <summary>Whole cm for the hub (half away from zero). Negative or not finite gives -1 (unknown).</summary>
        public static int WholeCm(float cm)
        {
            if (IsBad(cm) || cm < 0f)
                return -1;
            return (int)Math.Round(cm, MidpointRounding.AwayFromZero);
        }

        /// <summary>The 24-hour new snow settled as the depth row reads it: what fell (<paramref name="fallenCm"/>, as fallen) times the
        /// node's settle ratio now (<paramref name="settledM"/> / <paramref name="rawM"/>: the depth row over the map's as-fallen depth, 0..1).
        /// A storm day's 2 m as fallen on an 8 m map reads about 60 cm, as a cleared snow board would. No ratio (a bare or unknown map read)
        /// keeps what fell; -1 (unknown) stays -1.</summary>
        public static int SettledNewCm(int fallenCm, float settledM, float rawM)
        {
            if (fallenCm < 0)
                return -1;
            if (IsBad(settledM) || IsBad(rawM) || !(rawM > 0f) || settledM < 0f)
                return fallenCm;
            float ratio = Math.Min(1f, settledM / rawM);
            return WholeCm(fallenCm * ratio);
        }

        /// <summary>The 24-hour new snow the report shows: what fell (<paramref name="fallenCm"/>), never more than the depth the ground holds
        /// now at the same node (<paramref name="depthCm"/>). Snow that fell on a cold night and melted in the rain by noon, or that the snow
        /// map never laid on green ground, reads 0: the report never claims snow the ground does not show. -1 (unknown) fallen stays -1; an
        /// unknown depth (-1) keeps the fallen value.</summary>
        public static int NewShownCm(int fallenCm, int depthCm)
        {
            if (fallenCm < 0)
                return -1;
            return depthCm < 0 ? fallenCm : Math.Min(fallenCm, depthCm);
        }

        /// <summary>The season snowfall the report shows: what fell since the season began (<paramref name="fallenCm"/>), never less than the
        /// depth on the ground at the same node now (<paramref name="depthCm"/>, settled). A summit that kept snow from before the season's first
        /// month holds more than this season brought; the report then counts that pack in, so the season row never reads under the depth row.
        /// -1 (unknown) fallen stays -1; an unknown depth (-1) keeps the fallen value.</summary>
        public static int SeasonShownCm(int fallenCm, int depthCm)
        {
            if (fallenCm < 0)
                return -1;
            return depthCm < 0 ? fallenCm : Math.Max(fallenCm, depthCm);
        }

        /// <summary>The report keeps a node's last read when the snow map has no usable snapshot: a measure-only readback in flight leaves none
        /// for about half a second every MeasureIntervalFrames (about 17 s at 1x), and the depth rows blinked to "not measured". It holds
        /// only for a read of the same node (under 1 m away) at most MaxSnapshotAgeFrames sim frames old, so the first read of a load still
        /// reads "not measured".</summary>
        public static bool HoldsLastRead(bool hadRead, float distanceSq, uint ageFrames) =>
            hadRead && distanceSq < 1f && ageFrames <= RunSnowRules.MaxSnapshotAgeFrames;

        /// <summary>A depth in m (0..8, the snow map) as whole cm. Negative or not finite gives -1.</summary>
        public static int DepthCm(float depthM) => IsBad(depthM) || depthM < 0f ? -1 : WholeCm(depthM * 100f);

        private static bool IsBad(float v) => float.IsNaN(v) || float.IsInfinity(v);
    }
}
