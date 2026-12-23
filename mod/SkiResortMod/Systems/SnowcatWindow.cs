// SnowcatWindow: when the snowcats of the grooming sheds are out. Pure, tests/ResortBatch checks it (GM-14).
// Engine notes: EngineNotes/SnowcatNight.md

using System;

namespace SkiResortMod.Systems
{
    /// <summary>The hours of a night, counted from noon: half an hour after the last chair to an hour before the first one, by the clock (the
    /// machines of a shed do not wait for the dark).</summary>
    internal static class SnowcatWindow
    {
        /// <summary>A game hour on the render clock (s): 262,144 frames a day at 60 a second.</summary>
        public const double HourS = 262144.0 / 24.0 / 60.0;

        /// <summary>The drives are made this long before the window begins (game hours, 27 s).</summary>
        public const double LeadHours = 0.15;

        public static double SinceNoon(double hour) => (hour + 12.0) % 24.0;

        /// <summary>The window's begin, hours since noon. <paramref name="dayClose"/> = today's DaylightRules.DayCloseHour; a day that closes
        /// before noon, or never opens, begins at noon.</summary>
        public static double StartOf(bool nightSkiing, double dayClose = SkiDayRules.CloseHour) =>
            Math.Max(12.0, SkiDayRules.CloseHourOf(nightSkiing, dayClose)) + GroomerRules.SweepLagHours - 12.0;

        private static double End => SinceNoon(SkiDayRules.LiftsOpenHour - GroomerRules.ParkLeadHours);

        /// <summary>From the earliest preparation to the latest way home.</summary>
        public static bool Evening(double sinceNoon, double dayClose = SkiDayRules.CloseHour) => sinceNoon >= StartOf(false, dayClose) - LeadHours && sinceNoon < End;

        /// <summary>The window from a begin on (s of the render clock).</summary>
        public static float LengthS(double start) => (float)(Math.Max(0.0, End - start) * HourS);
    }
}
