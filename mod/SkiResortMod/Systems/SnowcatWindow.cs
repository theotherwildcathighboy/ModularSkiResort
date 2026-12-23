// SnowcatWindow: when the snowcats of the grooming sheds are out, and when each trail is groomed. Pure, tests/ResortBatch checks it
// (GM-14, GM-15).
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

        /// <summary>A shed's drives may still wait for guests who ski (GroomerRules.GuestWaitHours). They are made LeadHours before the end
        /// of the wait, so a cat track knows by then whether a snowcat of a shed comes by.</summary>
        public static bool MayWait(double sinceNoon, bool nightSkiing, double dayClose = SkiDayRules.CloseHour) =>
            sinceNoon < StartOf(nightSkiing, dayClose) - GroomerRules.SweepLagHours + GroomerRules.GuestWaitHours - LeadHours;

        private static double End => SinceNoon(SkiDayRules.LiftsOpenHour - GroomerRules.ParkLeadHours);

        /// <summary>From the earliest preparation to the latest way home.</summary>
        public static bool Evening(double sinceNoon, double dayClose = SkiDayRules.CloseHour) => sinceNoon >= StartOf(false, dayClose) - LeadHours && sinceNoon < End;

        /// <summary>A trail's own window is never shorter than this (game hours), else the dark does not count.</summary>
        public const double LeastDarkHours = 1.0;

        /// <summary>A trail may be groomed now: it is closed (half an hour after its own closing: sunset without lights, 22:00 with them) and
        /// the sun is down, until an hour before the lifts open. Where the sun hardly sets, closed is enough: each trail has a window every
        /// night. The grooming plan is per night, so the trail that opens first takes nothing from another. NaN: no.</summary>
        public static bool TrailNow(bool lit, double hour, in Daylight day)
        {
            double x = SinceNoon(hour), start = StartOf(lit, DaylightRules.DayCloseHour(day));
            double from = Math.Max(start, day.Sunset - 12.0), to = Math.Min(End, day.Sunrise + 12.0);
            return to - from >= LeastDarkHours ? x >= from && x < to : x >= start && x < End;
        }

        /// <summary>The frame of the last midday: a grooming stamp after it is tonight's (TrailSnowEnv.NoonFrame).</summary>
        public static uint NoonFrame(uint frame, double hour) => unchecked(frame - (uint)(SinceNoon(hour) * SkiDayRules.FramesPerHour));

        /// <summary>The window from a begin on (s of the render clock).</summary>
        public static float LengthS(double start) => (float)(Math.Max(0.0, End - start) * HourS);
    }
}
