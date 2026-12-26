// Pure rules of the sunset rule: sunrise and sunset of a game day, the hours of unlit trails, and what the dark does to a lift.
// The sun's math is vanilla's (SunMoonData.GetSunTimes, 1.7.0f1: sunrise and sunset at -0.833 degrees) at the climate's latitude and
// longitude (PlanetarySystem). One game day moves the calendar by a year / daysPerYear, so each time is solved at its own date.
// Dark is a term of boarding and of route choice, never of a trail's open flag: score and billing do not move at dusk.
// Tests: ResortBatch DaylightTests, LiftBatch DarkLiftTests. SkiDaylightSystem feeds it.
// Engine notes: EngineNotes/DaylightRules.md

using System;

namespace SkiResortMod.Systems
{
    /// <summary>What an unlit trail does now. Day = it takes skiers. Evening = closed until the next morning. Morning = closed, the sun
    /// is not up yet: the line at its lift waits.</summary>
    public enum DarkPhase : byte { Day = 0, Evening = 1, Morning = 2 }

    /// <summary>What the hub says of a closure by avalanche control: its end, the closure without a time (the trail opens no more today), or
    /// only the night (it is closed for the night, and the control ends before it opens again).</summary>
    public enum ControlWords : byte { Until = 0, NoTime = 1, Night = 2 }

    /// <summary>One day's sun, in hours of the game clock. Sunset 24 = the sun does not set, Sunrise 24 with Sunset 0 = it does not
    /// rise.</summary>
    public struct Daylight
    {
        public double Sunrise, Sunset;

        public bool NeverUp => !(Sunset > Sunrise);
        public bool NeverDown => Sunrise <= 0.0 && Sunset >= 24.0;
    }

    public static class DaylightRules
    {
        /// <summary>SunMoonData.h0: the sun's height (degrees) at sunrise and sunset.</summary>
        public const double SunsetDegrees = -0.833;

        /// <summary>The clock with the day/night visual cycle off (the game pins the sun): unlit trails close at SkiDayRules.CloseHour.</summary>
        public const double ClockSunrise = 7.0;

        private const double Rad = Math.PI / 180.0, J2000 = 2451545.0, J0 = 0.0009;

        /// <summary>The day the clock stands in for: the visual cycle is off.</summary>
        public static Daylight Clock => new Daylight { Sunrise = ClockSunrise, Sunset = SkiDayRules.CloseHour };

        /// <summary>Sunrise and sunset of one calendar day (<paramref name="dayOfYear"/> 1..366) in hours of the local clock vanilla uses
        /// (PlanetarySystem.CreateDateTime: UTC less 12 h x longitude / 180).</summary>
        public static Daylight OnDate(int year, int dayOfYear, double latitude, double longitude)
        {
            int y = Math.Min(Math.Max(year, 1), 9998);
            double midnight = new DateTime(y, 1, 1).Ticks / (double)TimeSpan.TicksPerDay + 1721425.5 + (dayOfYear - 1);   // Julian date
            double west = -longitude / 360.0;                                    // lw / 2 pi
            double n = Math.Round(midnight + 0.5 - J2000 - J0);                  // GetJulianCycle at the local noon
            double noon = J0 + west + n;                                         // GetApproximateSolarTransit at hour angle 0
            double m = Rad * (357.5291 + 0.98560028 * noon);
            double l = m + Rad * (1.9148 * Math.Sin(m) + 0.02 * Math.Sin(2.0 * m) + 0.0003 * Math.Sin(3.0 * m)) + Rad * 102.9372 + Math.PI;
            double declination = Math.Asin(Math.Sin(Rad * 23.4397) * Math.Sin(l));
            double phi = Rad * latitude;
            double c = (Math.Sin(Rad * SunsetDegrees) - Math.Sin(phi) * Math.Sin(declination)) / (Math.Cos(phi) * Math.Cos(declination));
            if (!(c < 1.0))
                return new Daylight { Sunrise = 24.0, Sunset = 0.0 };
            if (c <= -1.0)
                return new Daylight { Sunrise = 0.0, Sunset = 24.0 };
            double transit = J2000 + noon + 0.0053 * Math.Sin(m) - 0.0069 * Math.Sin(2.0 * l);
            double noonHour = (transit - (midnight + west)) * 24.0, half = Math.Acos(c) / Math.PI * 12.0;
            return new Daylight { Sunrise = Math.Max(0.0, noonHour - half), Sunset = Math.Min(24.0, noonHour + half) };
        }

        /// <summary>Sunrise and sunset of the game day that starts at <paramref name="yearShareAtMidnight"/> (TimeSystem.normalizedDate at
        /// 00:00). The date runs on during the day (<paramref name="daysPerYear"/> game days a year), so each time is read at the date it
        /// falls on. Bad input: the clock.</summary>
        public static Daylight OfGameDay(int year, double yearShareAtMidnight, int daysPerYear, double latitude, double longitude)
        {
            if (daysPerYear <= 0 || double.IsNaN(yearShareAtMidnight) || double.IsInfinity(yearShareAtMidnight) || !(Math.Abs(latitude) <= 90.0) ||
                !(Math.Abs(longitude) <= 180.0))
                return Clock;
            Daylight noon = At(12.0, year, yearShareAtMidnight, daysPerYear, latitude, longitude);
            if (noon.NeverUp || noon.NeverDown)
                return noon;
            Daylight day = noon;
            for (int pass = 0; pass < 3; pass++)
            {
                Daylight rise = At(day.Sunrise, year, yearShareAtMidnight, daysPerYear, latitude, longitude);
                Daylight set = At(day.Sunset, year, yearShareAtMidnight, daysPerYear, latitude, longitude);
                if (!rise.NeverUp)
                    day.Sunrise = rise.Sunrise;
                if (!set.NeverUp)
                    day.Sunset = set.Sunset;
            }
            return day;
        }

        private static Daylight At(double hour, int year, double yearShareAtMidnight, int daysPerYear, double latitude, double longitude)
        {
            double share = yearShareAtMidnight + hour / 24.0 / daysPerYear;
            double whole = Math.Floor(share);
            return OnDate(year + (int)whole, 1 + (int)Math.Floor((share - whole) * 365.0), latitude, longitude);   // PlanetarySystem.dayOfYear
        }

        /// <summary>The hour an area without an open lit trail closes, and unlit trails close everywhere: sunset, never later than the lit
        /// trails. 0 = they do not open today (no daylight while the lifts run).</summary>
        public static double DayCloseHour(in Daylight day)
        {
            double close = Math.Min(day.Sunset, SkiDayRules.NightCloseHour);
            return !day.NeverUp && close > Math.Max(day.Sunrise, SkiDayRules.LiftsOpenHour) ? close : 0.0;
        }

        /// <summary>The hour unlit trails open: the first chair, or sunrise when that is later. Read with a DayCloseHour above 0.</summary>
        public static double DayOpenHour(in Daylight day) => Math.Max(day.Sunrise, SkiDayRules.LiftsOpenHour);

        /// <summary>What unlit trails do at <paramref name="hour"/>. The night turns from Evening to Morning at the first claim hour, so a
        /// guest who sets out early finds a lift that opens, not a closed one. A day without daylight is Evening all day. NaN: Day.</summary>
        public static DarkPhase PhaseOf(double hour, in Daylight day)
        {
            if (double.IsNaN(hour))
                return DarkPhase.Day;
            double close = DayCloseHour(day);
            if (close <= 0.0 || hour >= close || hour < SkiDayRules.ClaimStartHour)
                return DarkPhase.Evening;
            return hour < day.Sunrise ? DarkPhase.Morning : DarkPhase.Day;
        }

        /// <summary>A control that ends later than this before the trail's close opens it no more that day (game hours).</summary>
        public const double ControlUseHours = 0.25;

        private const double Minute = 1.0 / 60.0;

        /// <summary>The next time the clock reads <paramref name="untilMin"/>, in hours from today's midnight (24 and more = tomorrow).</summary>
        private static double EndHour(int untilMin, double hour)
        {
            double end = untilMin / 60.0;
            return end < hour - Minute ? end + 24.0 : end;
        }

        /// <summary>What a trail with lights (<paramref name="lit"/>) or without says of a control that ends at the clock minute
        /// <paramref name="untilMin"/> (-1 = not known: Until). <paramref name="areaClosed"/> = the area is outside its lift hours,
        /// <paramref name="seasonOver"/> = no trail of it opens in the coming morning.</summary>
        public static ControlWords ControlWordsOf(int untilMin, double hour, bool lit, in Daylight day, bool areaClosed, bool seasonOver)
        {
            if (untilMin < 0 || double.IsNaN(hour))
                return ControlWords.Until;
            double open = lit ? SkiDayRules.LiftsOpenHour : DayOpenHour(day), close = lit ? SkiDayRules.NightCloseHour : DayCloseHour(day);
            double end = EndHour(untilMin, hour);
            if (close > 0.0 && hour >= open && hour < close)
                return end < close - ControlUseHours ? ControlWords.Until : areaClosed ? ControlWords.Night : ControlWords.NoTime;
            double next = hour < open ? 0.0 : 24.0;   // the day it opens again, from today's midnight
            if (close <= 0.0 || seasonOver || end <= next + open + Minute)
                return ControlWords.Night;
            return end < next + close - ControlUseHours ? ControlWords.Until : ControlWords.NoTime;
        }

        /// <summary>The minute that the hub's row reads: -2 = the trail opens no more that day, -1 = the night says it all. A trail that waits for its large
        /// blast (<paramref name="held"/>) has no end, so it is -2 at every hour and the night's line does not name a time for it.</summary>
        public static int HubUntil(ControlWords words, int untilMin, bool held) =>
            held || words == ControlWords.NoTime ? -2 : words == ControlWords.Until ? untilMin : -1;

        /// <summary>ControlWordsOf of a lift that waits for its trails: the most any of them can say. <paramref name="anyMin"/> = the first end
        /// among them, <paramref name="litMin"/> = among the lit ones (-1 = none). <paramref name="opensMin"/> = the time to show, -1 = none:
        /// the opening of the unlit trails when their control ends before it and the lit trail's ends after it.</summary>
        public static ControlWords ControlAtLift(int anyMin, int litMin, double hour, in Daylight day, bool areaClosed, bool seasonOver, out int opensMin)
        {
            ControlWords any = ControlWordsOf(anyMin, hour, false, day, areaClosed, seasonOver);
            ControlWords lit = litMin < 0 ? ControlWords.Night : ControlWordsOf(litMin, hour, true, day, areaClosed, seasonOver);
            opensMin = any == ControlWords.Until ? anyMin : lit == ControlWords.Until ? litMin : -1;
            if (any == ControlWords.Night && lit == ControlWords.Until && DayCloseHour(day) > 0.0)
            {
                double opens = DayOpenHour(day);
                if (EndHour(litMin, hour) > (hour < opens ? opens : opens + 24.0))
                    opensMin = (int)Math.Floor(opens * 60.0);
            }
            return any < lit ? any : lit;
        }

        /// <summary>The trail takes no new skier for the dark: it has no lights and the sun is down.</summary>
        public static bool TrailDark(bool lit, DarkPhase phase) => !lit && phase != DarkPhase.Day;

        /// <summary>A lift whose top reaches open trails, none of them lit (<paramref name="unlitRuns"/> of the
        /// <paramref name="openRuns"/> open ones have no lights): it runs in daylight only. A top with no open trail at all is
        /// TopBlocksBoarding's, and a tram is a sightseeing ride: neither counts.</summary>
        public static bool TopUnlit(int openRuns, int unlitRuns, bool shuttle) => !shuttle && openRuns > 0 && unlitRuns >= openRuns;

        /// <summary>A dark route stays a choice only when no lit one leads on: whoever is up when the sun sets still skis down.</summary>
        public static bool RouteAllowed(bool dark, bool litWayOn) => !dark || !litWayOn;

        /// <summary>The lift takes no new guests for the dark now (Morning: its line waits for sunrise instead).</summary>
        public static bool ClosesLift(bool topUnlit, DarkPhase phase) => topUnlit && phase == DarkPhase.Evening;

        /// <summary>The last boarding minute of a lift: its area's (<paramref name="areaLastMin"/>), and never after the close of its unlit
        /// trails. -1 when they do not open today.</summary>
        public static int LastBoardMinute(int areaLastMin, bool topUnlit, bool nightRunOpen, double dayClose)
        {
            if (dayClose <= 0.0 && (topUnlit || !nightRunOpen))
                return -1;
            return topUnlit ? Math.Min(areaLastMin, (int)Math.Floor(dayClose * 60.0)) : areaLastMin;
        }

        /// <summary>The runs' part of the ski-day capacity: after sunset the lit trails only (<paramref name="litRuns"/>), until they close too.
        /// Outside the lift hours the whole hill: that is what opens in the morning.</summary>
        public static double RunsCapacityNow(double allRuns, double litRuns, double hour, double dayClose) =>
            litRuns > 0.0 && hour >= Math.Max(dayClose, SkiDayRules.LiftsOpenHour) && hour < SkiDayRules.NightCloseHour ? litRuns : allRuns;

        /// <summary>What a frame without room for one more guest counts in the area's month (SkiSeasonMonth.m_FullFrames). 0 while the unlit trails are closed for the
        /// dark: the guests of the day fill the lit ones. In daylight the area's lift hours over the daylight ones, so the month's sum against all its lift hours is
        /// the full share of the daylight, with night skiing or without.</summary>
        public static double FullWeight(double hour, bool nightRunOpen, in Daylight day)
        {
            double close = DayCloseHour(day);
            return hour >= SkiDayRules.LiftsOpenHour && close > 0.0 && !TrailDark(false, PhaseOf(hour, day))
                ? (SkiDayRules.CloseHourOf(nightRunOpen, close) - SkiDayRules.LiftsOpenHour) / (close - DayOpenHour(day))
                : 0.0;
        }
    }
}
