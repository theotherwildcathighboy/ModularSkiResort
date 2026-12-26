// The sunset rule (DaylightRules), where-tags daylight/DL-*.
// - DL-1  sunrise and sunset on a date against the crossing of vanilla's own sun height (SunMoonData.GetSunPosition, a second formula,
//         stepped and bisected outside this repo): seven latitudes, both hemispheres, no daylight, no night
// - DL-2  one game day runs over a month: each time is at its own date, not the date at midnight; the year's end; bad input = the clock
// - DL-3  the hours: unlit trails from sunrise (never before the lifts) to sunset (never after the lit ones), the phases, the capacity
// - DL-4  the day's close in the ski-day rules: no claim, no closing frame and a finite tilt on a day without daylight
// - DL-5  the lift's word: Dark, after the night and every stronger reason; no guests now, its rated capacity stays for the morning
// - DL-SRC every production caller of a rule with a dayClose passes the day's own (the default is the old 16:30, for tests)

using System;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using GK = SkiResortMod.Systems.SkiDayRules.GuestKind;

namespace ResortBatch
{
    public static class DaylightTests
    {
        internal const string Dir = "mod/SkiResortMod/Systems";
        private const double Minute = 1.0 / 60.0;
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Dates();
            GameDays();
            Hours();
            SkiDay();
            Word();
            Control();
            Sources();
        }

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "daylight/" + where, msg);

        private static string Text(in Daylight d) => $"{d.Sunrise:F3} to {d.Sunset:F3}";

        private static void Dates()
        {
            // year, day of the year, latitude, longitude, sunrise, sunset (hours of the game's clock)
            double[][] rows =
            {
                new[] { 2026.0, 15, 47, 9, 7.702, 16.626 }, new[] { 2026.0, 355, 47, 9, 7.716, 16.224 }, new[] { 2026.0, 172, 47, 9, 4.084, 19.982 },
                new[] { 2026.0, 80, 0, 0, 6.073, 18.182 }, new[] { 2026.0, 355, -44, 170, 4.221, 19.712 }, new[] { 2026.0, 355, 60, 25, 9.034, 14.905 },
                new[] { 2026.0, 355, 64, -20, 9.870, 14.071 }, new[] { 2026.0, 196, 40, -105, 4.731, 19.471 },
            };
            foreach (double[] r in rows)
            {
                Daylight d = DaylightRules.OnDate((int)r[0], (int)r[1], r[2], r[3]);
                Check(Math.Abs(d.Sunrise - r[4]) < 2 * Minute && Math.Abs(d.Sunset - r[5]) < 2 * Minute && !d.NeverUp && !d.NeverDown, "DL-1",
                      $"day {r[1]} at {r[2]} / {r[3]}: {Text(d)}, the sun's height crosses at {r[4]:F3} and {r[5]:F3}");
            }
            Check(DaylightRules.OnDate(2026, 355, 70, 20).NeverUp && !DaylightRules.OnDate(2026, 355, 70, 20).NeverDown, "DL-1", "70 north in December: the sun does not rise");
            Check(DaylightRules.OnDate(2026, 172, 70, 20).NeverDown && !DaylightRules.OnDate(2026, 172, 70, 20).NeverUp, "DL-1", "70 north in June: it does not set");
        }

        private static void GameDays()
        {
            // the month (0 = January) of a 12-day year, latitude, sunrise, sunset
            double[][] rows =
            {
                new[] { 0.0, 47, 7.743, 16.789 }, new[] { 1.0, 47, 7.251, 17.576 }, new[] { 2.0, 47, 6.404, 18.343 }, new[] { 3.0, 47, 5.418, 19.055 },
                new[] { 9.0, 47, 6.152, 16.997 }, new[] { 10.0, 47, 6.900, 16.339 }, new[] { 11.0, 47, 7.591, 16.232 }, new[] { 11.0, 60, 8.887, 14.899 },
                new[] { 2.0, 60, 6.513, 18.472 },
            };
            foreach (double[] r in rows)
            {
                Daylight d = DaylightRules.OfGameDay(2026, r[0] / 12.0, 12, r[1], 9.0);
                Check(Math.Abs(d.Sunrise - r[2]) < 3 * Minute && Math.Abs(d.Sunset - r[3]) < 3 * Minute, "DL-2",
                      $"month {r[0] + 1} at {r[1]}: {Text(d)}, the sun's height crosses at {r[2]:F3} and {r[3]:F3}");
            }
            double drift = DaylightRules.OfGameDay(2026, 1.0 / 12, 12, 47, 9).Sunset - DaylightRules.OnDate(2026, 31, 47, 9).Sunset;
            Check(drift > 0.4, "DL-2", $"a February sunset is {drift * 60:F0} min later than the one of the date at midnight");
            Daylight end = DaylightRules.OfGameDay(2026, 0.999, 12, 47, 9);
            Check(!end.NeverUp && end.Sunset > 16.0 && end.Sunset < 17.5, "DL-2", "a day that runs over the year's end reads the next year: " + Text(end));
            foreach (Daylight bad in new[] { DaylightRules.OfGameDay(2026, double.NaN, 12, 47, 9), DaylightRules.OfGameDay(2026, 0.5, 0, 47, 9),
                                             DaylightRules.OfGameDay(2026, 0.5, 12, double.NaN, 9), DaylightRules.OfGameDay(2026, 0.5, 12, 47, 999) })
                Check(bad.Sunrise == 7.0 && bad.Sunset == 16.5, "DL-2", "bad input reads the clock, 07:00 to 16:30: " + Text(bad));
        }

        private static Daylight Sun(double rise, double set) => new Daylight { Sunrise = rise, Sunset = set };

        private static void Hours()
        {
            Daylight winter = Sun(7.6, 16.2), north = Sun(9.9, 14.1), summer = Sun(4.0, 23.0), none = Sun(24.0, 0.0), always = Sun(0.0, 24.0), late = Sun(8.0, 8.9);
            Check(DaylightRules.DayCloseHour(winter) == 16.2 && DaylightRules.DayOpenHour(winter) == 9.0, "DL-3", "winter: 09:00 to sunset, never before the lifts");
            Check(DaylightRules.DayCloseHour(north) == 14.1 && DaylightRules.DayOpenHour(north) == 9.9, "DL-3", "a late sunrise: from sunrise");
            Check(DaylightRules.DayCloseHour(summer) == 22.0 && DaylightRules.DayCloseHour(always) == 22.0, "DL-3", "a late sunset: never after the lit trails' 22:00");
            Check(DaylightRules.DayCloseHour(none) == 0.0 && DaylightRules.DayCloseHour(late) == 0.0, "DL-3", "no daylight in the lift hours: closed all day");
            Check(DaylightRules.PhaseOf(12.0, winter) == DarkPhase.Day && DaylightRules.PhaseOf(16.2, winter) == DarkPhase.Evening &&
                  DaylightRules.PhaseOf(16.19, winter) == DarkPhase.Day && DaylightRules.PhaseOf(23.0, winter) == DarkPhase.Evening &&
                  DaylightRules.PhaseOf(4.99, winter) == DarkPhase.Evening && DaylightRules.PhaseOf(5.0, winter) == DarkPhase.Morning &&
                  DaylightRules.PhaseOf(7.59, winter) == DarkPhase.Morning && DaylightRules.PhaseOf(7.6, winter) == DarkPhase.Day, "DL-3", "the phases of a winter day");
            Check(DaylightRules.PhaseOf(12.0, none) == DarkPhase.Evening && DaylightRules.PhaseOf(double.NaN, winter) == DarkPhase.Day, "DL-3", "no daylight: dark at noon; no clock: day");
            Check(DaylightRules.TrailDark(false, DarkPhase.Evening) && DaylightRules.TrailDark(false, DarkPhase.Morning) && !DaylightRules.TrailDark(false, DarkPhase.Day) &&
                  !DaylightRules.TrailDark(true, DarkPhase.Evening), "DL-3", "a lit trail is never dark");
            double Cap(double hour, double lit = 100.0) => DaylightRules.RunsCapacityNow(400.0, lit, hour, 16.2);
            Check(Cap(12.0) == 400.0 && Cap(16.2) == 100.0 && Cap(21.9) == 100.0 && Cap(22.0) == 400.0 && Cap(3.0) == 400.0 && Cap(18.0, 0.0) == 400.0, "DL-3",
                  "the lit trails carry the evening's capacity; at night and without a lit trail the count stays the whole hill's");
            Check(DaylightRules.RunsCapacityNow(400.0, 100.0, 12.0, 0.0) == 100.0 && DaylightRules.RunsCapacityNow(400.0, 100.0, 8.0, 0.0) == 400.0, "DL-3",
                  "a day without daylight: the lit trails from the first chair");
            FullHours(winter, north, summer, none);
        }

        /// <summary>One month's share of full hours, a pass every 512 frames: what SkiSeasonReportSystem adds up and ResortStarRules.Look reads.</summary>
        private static int FullPct(in Daylight day, bool night, Func<double, bool> full)
        {
            double close = SkiDayRules.CloseHourOf(night, DaylightRules.DayCloseHour(day));
            var row = new SkiSeasonMonthRow { Key = 24360 };
            for (int pass = 0; pass < 512; pass++)
            {
                double hour = pass * 24.0 / 512;
                if (!SkiResortDayRules.InLiftHours(hour, night, close))
                    continue;
                row.Day += 512;
                row.Full += full(hour) ? (int)Math.Round(512 * DaylightRules.FullWeight(hour, night, day)) : 0;
            }
            return ResortStarRules.Look(new StarMonth { Key = 24360, Guests = 1543 }, new System.Collections.Generic.List<SkiSeasonMonthRow> { row }).FullPct;
        }

        private static void FullHours(Daylight winter, Daylight north, Daylight summer, Daylight none)
        {
            // A long test game: 1,359 guests at 15:27, room for 1,433 with every trail open and for 207 on the lit ones
            Daylight dec = Sun(7.6, 15.45);
            Func<double, bool> dusk = hour => 1359 >= DaylightRules.RunsCapacityNow(1433, 207, hour, 15.45);
            Check(!dusk(15.4) && dusk(15.5) && dusk(21.9), "DL-3", "the case itself: full from sunset on, never before");
            Check(FullPct(dec, true, dusk) == 0, "DL-3", "an evening on the lit trails is not full");
            Check(FullPct(dec, true, _ => true) >= 99 && FullPct(dec, false, _ => true) >= 99, "DL-3", "full all day is full, with night skiing or without");
            int with = FullPct(dec, true, hour => hour >= 14.6), without = FullPct(dec, false, hour => hour >= 14.6);
            Check(Math.Abs(with - 13) <= 1 && Math.Abs(with - without) <= 1, "DL-3", $"full from 14:36 on: {with} % with night skiing, {without} % without");
            int noon = FullPct(dec, true, hour => hour >= 12.0);
            Check(Math.Abs(noon - 53) <= 1 && ResortStarRules.GoodMonth(5, new StarMonthLook { Guests = 1543, OpenPct = 100, FullPct = with }) &&
                  !ResortStarRules.GoodMonth(5, new StarMonthLook { Guests = 1543, OpenPct = 100, FullPct = noon }), "DL-3", $"full from noon on: {noon} %, no good month; the hours before sunset alone are one");
            Check(DaylightRules.FullWeight(12.0, false, winter) == 1.0 && DaylightRules.FullWeight(8.9, true, winter) == 0.0 && DaylightRules.FullWeight(16.2, true, winter) == 0.0, "DL-3", "without night skiing an hour is an hour");
            Check(DaylightRules.FullWeight(9.5, true, north) == 0.0 && Math.Abs(DaylightRules.FullWeight(12.0, true, north) - 13.0 / 4.2) < 1e-9, "DL-3", "before a late sunrise the unlit trails are shut");
            Check(DaylightRules.FullWeight(21.9, true, summer) == 1.0 && DaylightRules.FullWeight(12.0, true, none) == 0.0, "DL-3", "no dark in the lift hours, and no daylight");
        }

        private static void SkiDay()
        {
            Check(SkiDayRules.CloseHourOf(false, 16.2) == 16.2 && SkiDayRules.CloseHourOf(true, 16.2) == 22.0, "DL-4", "without a lit trail the area closes at sunset, with one at 22:00");
            bool ok = SkiDayRules.TryClosingFrame(1000000u, 0.5f, false, out uint closing, 16.2);
            Check(ok && Math.Abs((closing - 1000000u) / SkiDayRules.FramesPerHour - 4.2) < 0.01, "DL-4", "the closing frame at noon is 4.2 h away");
            Check(SkiDayRules.InClaimWindow(16.4f / 24f, false) && !SkiDayRules.InClaimWindow(16.4f / 24f, false, 16.2), "DL-4", "no claim after sunset");
            foreach (double hour in new[] { 5.5, 9.0, 12.0, 16.0 })
                Check(!SkiDayRules.InClaimWindow((float)(hour / 24.0), false, 0.0) && !SkiDayRules.TryClosingFrame(1u, (float)(hour / 24.0), false, out _, 0.0) &&
                      SkiDayRules.MorningTilt(GK.Resident, hour, false, true, 0.0) == 1.0 && SkiDayRules.InClaimWindow((float)(hour / 24.0), true, 0.0), "DL-4",
                      $"{hour} h on a day without daylight: nothing for an area without lights, a lit one opens");
            foreach (double close in new[] { 9.1, 12.0, 14.1, 16.2, 19.0 })
            {
                double sum = 0.0, end = SkiDayRules.TiltWindowEnd(false, close);
                int n = 0;
                for (double h = 5.0; h < end; h += 0.001, n++)
                    sum += SkiDayRules.MorningTilt(GK.Resident, h, false, true, close);
                Check(n > 0 && Math.Abs(sum / n - 1.0) < 0.01, "DL-4", $"the tilt keeps the daily volume with a close at {close}: mean {sum / n:F3}");
            }
        }

        private static void Word()
        {
            LiftClosedWhy Why(bool night = false, bool dark = false, bool player = false, bool storm = false) =>
                HubRules.LiftClosedWhyOf(player, false, false, false, false, storm, night, dark);
            Check((int)LiftClosedWhy.Dark == 8 && Why(dark: true) == LiftClosedWhy.Dark && Why(night: true, dark: true) == LiftClosedWhy.Night &&
                  Why(dark: true, player: true) == LiftClosedWhy.Player && Why(dark: true, storm: true) == LiftClosedWhy.Storm && Why() == LiftClosedWhy.None, "DL-5",
                  "Dark = 8, the lowest reason");
            Check(HubRules.LiftCapacityNow(1800f, LiftClosedWhy.Dark) == 1800f && !HubRules.LiftCarriesNow(0, true, LiftClosedWhy.Dark) && HubRules.LiftCarriesNow(0, true, LiftClosedWhy.None), "DL-5", "no guests now, its rated capacity stays");
        }

        /// <summary>DL-6: the words of an avalanche control beside the trail's own hours. Unlit trails close at 16:46, lit ones at 22:00.</summary>
        private static void Control()
        {
            var day = new Daylight { Sunrise = 7.5, Sunset = 16.0 + 46.0 / 60.0 };
            ControlWords W(int until, double hour, bool lit, bool areaClosed = false, bool over = false) =>
                DaylightRules.ControlWordsOf(until, hour, lit, day, areaClosed, over);
            const double evening = 19.0 + 11.0 / 60.0;
            Check(W(660, 9.5, false) == ControlWords.Until && W(780, 11.0, true) == ControlWords.Until, "DL-6", "a control that ends by day names its end");
            Check(W(1320, 10.0, false) == ControlWords.NoTime && W(1320, 10.0, true) == ControlWords.NoTime && W(1005, 15.0, false) == ControlWords.NoTime &&
                  W(1005, 15.0, true) == ControlWords.Until, "DL-6", "a control up to the trail's close has no time: all day until 22:00, or 16:45 without lights");
            Check(W(1320, evening, false) == ControlWords.Night && W(1260, evening, true) == ControlWords.Until && W(1320, evening, true) == ControlWords.NoTime &&
                  W(1320, evening, true, areaClosed: true) == ControlWords.Night && W(30, 22.5, true) == ControlWords.Night, "DL-6",
                  "19:11: without lights it is the night; a lit trail opens at 21:00, and not again with an end at 22:00");
            Check(W(612, 6.0, true) == ControlWords.Until && W(612, 23.0, false) == ControlWords.Until && W(480, 6.0, false) == ControlWords.Night &&
                  W(1320, 6.0, false) == ControlWords.NoTime, "DL-6", "past the morning's opening the end counts, before it the night, and a whole day has no time");
            Check(W(1320, evening, false, over: true) == ControlWords.Night && W(612, 23.0, true, over: true) == ControlWords.Night && W(840, 13.0, false, over: true) == ControlWords.Until,
                  "DL-6", "the last day: by day the end still counts, from the close on nothing opens");
            var polar = new Daylight { Sunrise = 24.0, Sunset = 0.0 };
            Check(DaylightRules.ControlWordsOf(660, 9.5, false, polar, false, false) == ControlWords.Night && W(-1, 12.0, false) == ControlWords.Until, "DL-6",
                  "no daylight: never the control's end; an unknown end changes nothing");
            foreach (int until in new[] { -1, 0, 540, 1320 })
                for (double hour = 0.0; hour < 24.0; hour += 0.5)
                    Check(DaylightRules.HubUntil(W(until, hour, false), until, held: true) == -2, "DL-6", "a trail that waits for its large blast names an end at " + hour);
            Check(DaylightRules.HubUntil(ControlWords.Until, 540, false) == 540 && DaylightRules.HubUntil(ControlWords.NoTime, 540, false) == -2 && DaylightRules.HubUntil(ControlWords.Night, 540, false) == -1,
                  "DL-6", "the hub's minute of a usual control is wrong");
            ControlWords At(int any, int lit, double hour, out int min) => DaylightRules.ControlAtLift(any, lit, hour, day, false, false, out min);
            Check(At(1320, -1, evening, out int a) == ControlWords.Night && a == -1 && At(1200, 1260, evening, out int b) == ControlWords.Until && b == 1260 &&
                  At(660, 780, 9.5, out int c) == ControlWords.Until && c == 660 && At(1320, 1320, evening, out int d) == ControlWords.NoTime && d == -1, "DL-6",
                  "a lift says the most any of its trails can: the lit trail's 21:00 after sunset, the first end by day");
            var arctic = new Daylight { Sunrise = 10.75, Sunset = 14.0 };
            int Opens(int any, int lit, double hour) => DaylightRules.ControlAtLift(any, lit, hour, arctic, false, false, out int min) == ControlWords.Until ? min : -1;
            Check(Opens(630, 690, 8.0) == 645 && Opens(630, 780, 9.5) == 645 && Opens(630, 690, 23.0) == 645 && Opens(630, 640, 8.0) == 640 && Opens(690, 690, 8.0) == 690 &&
                  Opens(630, 1260, evening) == 1260, "DL-6", "sunrise 10:45, the unlit trails' control over by then: the lift opens at the sunrise or at the lit trail's end, whichever is first");
        }

        private static readonly string[] s_Callers =
        {
            "TryClosingFrame", "CloseHourOf", "InClaimWindow", "AreaStateOf", "MorningTilt", "TiltScale", "TiltWindowEnd", "InLiftHours", "GroomTonight", "LiftSession",
            "SessionBeforeAreasRead", "AreaSession", "PullDeadline", "SnowcatWindow.StartOf", "SnowcatWindow.Evening",
        };

        private static void Sources()
        {
            if (!Check(Directory.Exists(Dir), "DL-SRC", Dir + " missing (run from the repo root)"))
                return;
            int calls = 0;
            foreach (string file in Directory.GetFiles(Dir, "*.cs"))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith("Rules.cs", StringComparison.Ordinal) || name == "SkiDayTiming.cs" || name == "SnowcatWindow.cs")
                    continue;   // the rules pass their own dayClose on; the avalanche's danger window is a fixed clock (HazardWorldRules)
                string text = File.ReadAllText(file);
                foreach (string rule in s_Callers)
                    foreach (Match m in Regex.Matches(text, @"(?<![\w])(?:SkiDayRules\.|SkiResortDayRules\.|DarkSignalRules\.|SkiDayTiming\.)" + Regex.Escape(rule) + @"\(|(?<![\w])" +
                                                            (rule.Contains(".") ? Regex.Escape(rule) + @"\(" : "(?!)")))
                    {
                        string args = Args(text, m.Index + m.Length);
                        calls++;
                        Check(args.Contains("ayClose"), "DL-SRC", $"{name}: {m.Value}{args}) leaves out the day's close");
                    }
            }
            Check(calls >= 25, "DL-SRC", $"the scan found {calls} calls");
            string sys = File.ReadAllText(Path.Combine(Dir, "SkiDaylightSystem.cs"));
            Check(sys.Contains("m_Planet.latitude") && sys.Contains("dayNightVisual") && sys.Contains("DaylightRules.OfGameDay(") && !sys.Contains("EntityQuery"), "DL-SRC",
                  "the system feeds vanilla's latitude and the visual option, with no query");
        }

        private static string Args(string text, int from)
        {
            int depth = 1, i = from;
            for (; i < text.Length && depth > 0; i++)
                depth += text[i] == '(' ? 1 : text[i] == ')' ? -1 : 0;
            return text.Substring(from, Math.Max(0, i - from - 1));
        }
    }
}
