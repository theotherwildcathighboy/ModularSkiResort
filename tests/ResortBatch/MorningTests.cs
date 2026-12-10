// r53 (travel-scope R-a): the morning tilt (L1, SkiDayRules.MorningTilt / WithTilt) and the trip measure (L3, SkiDayTiming.TripPhasesOf,
// SkiDayTripDay, SkiParkingRules.AddFee). Where-tags `morning/TL-n` (tilt) and `morning/TR-n` (trip measure).
//   TL-1  shape: 1.46 / 0.49 on a day hill, 1.75 / 0.58 with a night run, the ramp 09:00-11:00, 1 outside the claim window, never rising.
//   TL-2  volume: the mean over the fit window [05:00, closing - 2 h) is exactly 1 (closed form and a numeric sum), and a flat decision curve
//         rolled with the real ResidentRoll keeps its daily claims (within 1.5 %) while the share before 09:00 rises.
//   TL-3  caps: the tilt acts after Chance (ResidentCap bounds the base only), so a capped chance keeps its volume. Only the clamp at 1 loses
//         volume, from a chance over 1 / peak. The highest chance at the default knobs (0.48) never reaches it.
//   TL-4  tourists and the rush: tourists always 1; the rush multiplies after the tilt and the result stays in [0, 1].
//   TL-OFF  off (or a tourist) equals the old chance bit for bit over a sweep of every Chance input and the whole day.
//   TL-SRC  ClaimJob applies WithTilt at both Chance calls before the rush; the option, its default and its locale exist.
//   TR-1  TripPhasesOf: on foot, with a first wait, without one, a wait only after the first ride, wrapping frames; the phases add up.
//   TR-2  SkiDayTripDay: the hour bins, the shares by 11:00, the cell sums and means, the exact line formats, the reset.
//   TR-3  the parking fees: SkiParkingRules.AddFee and ParkingFees.AddLodge.
//   TR-4  r58, the r56 field day lines: a give-up wait is no walk (foot 12.45 h, bike 7.27 h, car 2.06 h wait), a lift seat at the
//         arrival is no ride (car class by foot 6.56 / 4.52 / 0 / 0), the game's wait limit is the logged 4.9 h, a park-and-ride is Car.
//   TR-SRC  the job measures every on-time arrival, the claim starts with FirstStopM NaN and Fare -1, the system folds every row.
// Not covered headless: ClaimJob / ResolveJob themselves (ECS), the guest counter's meeting scan, the log in game (bridge steps in the round report).

using System;
using System.IO;
using SkiResortMod.Systems;
using GK = SkiResortMod.Systems.SkiDayRules.GuestKind;
using Rules = SkiResortMod.Systems.SkiDayRules;

namespace ResortBatch
{
    public static class MorningTests
    {
        private const string Tag = "morning/";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private const string SettingsFile = "mod/SkiResortMod/Settings/SkiResortSettings.cs";
        private const string SettingsLocale = "mod/SkiResortMod/Settings/LocaleEN.cs";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Shape();
            Volume();
            Caps();
            TouristsAndRush();
            Off();
            Sources();
            Phases();
            FieldDayTrips();
            Day();
            Fees();
            TripSources();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static bool Near(double a, double b, double eps) => Math.Abs(a - b) <= eps;

        // TL-1
        private static void Shape()
        {
            double dayHi = 3.0 * 9.5 / 19.5, dayLo = 9.5 / 19.5, nightHi = 3.0 * 14.0 / 24.0, nightLo = 14.0 / 24.0;
            Check(Near(Rules.TiltWindowEnd(false), 14.5, 1e-12) && Near(Rules.TiltWindowEnd(true), 19.0, 1e-12), "TL-1", "the fit windows end at 14:30 and 19:00");
            Check(Near(Rules.TiltRawIntegral(14.5), 19.5, 1e-12) && Near(Rules.TiltRawIntegral(19.0), 24.0, 1e-12) &&
                  Near(Rules.TiltRawIntegral(10.0), 12.0 + 2.5, 1e-12) && Rules.TiltRawIntegral(4.0) == 0.0, "TL-1", "the raw integral (hand values)");
            Check(Near(Rules.MorningTilt(GK.Resident, 5.0, false, true), dayHi, 1e-12) && Near(Rules.MorningTilt(GK.Resident, 8.99, false, true), dayHi, 1e-12),
                  "TL-1", $"day hill 05:00-09:00 is {dayHi:F4}");
            Check(Near(Rules.MorningTilt(GK.Resident, 10.0, false, true), 2.0 * dayLo, 1e-12), "TL-1", "the ramp is linear: 10:00 is raw 2");
            Check(Near(Rules.MorningTilt(GK.Resident, 11.0, false, true), dayLo, 1e-12) && Near(Rules.MorningTilt(GK.Resident, 16.49, false, true), dayLo, 1e-12),
                  "TL-1", $"day hill after 11:00 is {dayLo:F4}");
            Check(Near(Rules.MorningTilt(GK.Resident, 6.0, true, true), nightHi, 1e-12) && Near(Rules.MorningTilt(GK.Resident, 20.0, true, true), nightLo, 1e-12),
                  "TL-1", $"night hill {nightHi:F4} / {nightLo:F4}");
            Check(Near(nightHi, 1.75, 1e-12) && Near(dayHi, 1.4615384615, 1e-9), "TL-1", "the published peaks 1.46 and 1.75");
            Check(Rules.MorningTilt(GK.Resident, 4.99, false, true) == 1.0 && Rules.MorningTilt(GK.Resident, 16.5, false, true) == 1.0 &&
                  Rules.MorningTilt(GK.Resident, 21.0, true, true) == 1.0 && Rules.MorningTilt(GK.Resident, double.NaN, true, true) == 1.0 &&
                  Rules.MorningTilt(GK.Resident, double.PositiveInfinity, true, true) == 1.0, "TL-1", "1 outside the claim window and for a bad clock");
            bool mono = true, cont = true;
            foreach (bool night in new[] { false, true })
            {
                double prev = double.PositiveInfinity;
                for (double h = 5.0; h < Rules.CloseHourOf(night); h += 0.01)
                {
                    double f = Rules.MorningTilt(GK.Resident, h, night, true);
                    mono &= f <= prev + 1e-12;
                    prev = f;
                }
                foreach (double edge in new[] { 9.0, 11.0 })
                    cont &= Near(Rules.MorningTilt(GK.Resident, edge - 1e-9, night, true), Rules.MorningTilt(GK.Resident, edge + 1e-9, night, true), 1e-6);
            }
            Check(mono, "TL-1", "the tilt never rises during the claim window");
            Check(cont, "TL-1", "no jump at 09:00 or at 11:00");
        }

        // TL-2
        private static void Volume()
        {
            foreach (bool night in new[] { false, true })
            {
                double end = Rules.TiltWindowEnd(night);
                Check(Near(Rules.TiltRawIntegral(end) * Rules.TiltScale(night), end - Rules.ClaimStartHour, 1e-12), "TL-2",
                      $"closed form: the scaled integral is the window length (night {night})");
                // A numeric sum over the fit window (midpoints, 1/600 h): the mean tilt is 1.
                double step = 1.0 / 600.0, sum = 0.0;
                int n = 0;
                for (double h = Rules.ClaimStartHour + step / 2; h < end; h += step, n++)
                    sum += Rules.MorningTilt(GK.Resident, h, night, true);
                Check(Near(sum / n, 1.0, 1e-4), "TL-2", $"numeric mean over the fit window {sum / n:F6} (night {night})");

                // A flat decision curve with the real roll: 1,500 residents, one decision every 0.05 h over the fit window, chance 0.1.
                long off = 0, on = 0, offEarly = 0, onEarly = 0;
                for (int c = 1; c <= 1500; c++)
                    for (double h = Rules.ClaimStartHour + 0.025; h < end; h += 0.05)
                    {
                        uint frame = (uint)(h * Rules.FramesPerHour) + (uint)c * 7u;
                        double roll = Rules.ResidentRoll(c, 1, frame);
                        if (Rules.Hit(roll, 0.1))
                        {
                            off++;
                            if (h < 9.0)
                                offEarly++;
                        }
                        if (Rules.Hit(roll, Rules.WithTilt(0.1, Rules.MorningTilt(GK.Resident, h, night, true))))
                        {
                            on++;
                            if (h < 9.0)
                                onEarly++;
                        }
                    }
                double ratio = on / (double)off;
                Check(Math.Abs(ratio - 1.0) < 0.015, "TL-2", $"daily claims tilt on / off = {on} / {off} = {ratio:F4} (night {night})");
                double shareOff = offEarly / (double)off, shareOn = onEarly / (double)on;
                double wantOn = 12.0 / Rules.TiltRawIntegral(end), wantOff = 4.0 / (end - Rules.ClaimStartHour);
                Check(Near(shareOff, wantOff, 0.02) && Near(shareOn, wantOn, 0.02) && shareOn > shareOff + 0.15, "TL-2",
                      $"share before 09:00 off {shareOff:F3} (want {wantOff:F3}), on {shareOn:F3} (want {wantOn:F3}) (night {night})");
            }
        }

        // TL-3
        private static void Caps()
        {
            // The tilt sits outside the cap: a hill at ResidentCap (A 200, 0.5 km) keeps the full shape, so its volume stays.
            Rules.Knobs k = Rules.DefaultKnobs();
            double capped = Rules.Chance(GK.Resident, 200, 0.5, 1.0, 0.0, 40, 1.0, k);
            Check(Near(capped, Rules.ResidentCap, 1e-12), "TL-3", $"the test hill sits at the cap ({capped})");
            foreach (bool night in new[] { false, true })
            {
                double end = Rules.TiltWindowEnd(night), peak = Rules.MorningTilt(GK.Resident, 6.0, night, true);
                Check(Near(Expected(capped, night), capped * (end - Rules.ClaimStartHour), 1e-3), "TL-3",
                      $"a capped chance keeps its daily volume (night {night})");
                double safe = 1.0 / peak;
                Check(Near(Expected(safe, night), safe * (end - Rules.ClaimStartHour), 1e-3), "TL-3", $"up to 1 / peak = {safe:F3} nothing is lost");
                double hi = 0.9, lost = hi * (end - Rules.ClaimStartHour) - Expected(hi, night);
                double wantLost = (hi * peak - 1.0) * 4.0 + RampLoss(hi, night);
                Check(lost > 0.0 && Near(lost, wantLost, 2e-3), "TL-3", $"chance 0.9 loses {lost:F3} game hours of claims at the clamp (want {wantLost:F3})");
            }
            // The highest resident chance at the default knobs: cap 0.2 x W 2 (open 1, full powder, pull 100) x school 1.2 = 0.48.
            double top = Rules.Chance(GK.Resident, 200, 0.5, 1.0, 1.0, 40, 0, 1.2, 1.0, k, false);
            Check(Near(top, 0.48, 1e-12), "TL-3", $"the default-knob maximum is 0.48 ({top})");
            Check(top * Rules.MorningTilt(GK.Resident, 6.0, true, true) <= 1.0, "TL-3", "the default maximum x the night peak stays under the clamp");
        }

        /// <summary>The expected claims of a flat curve (one decision per game hour) over the fit window at chance c: the integral of
        /// WithTilt(c, tilt), numeric.</summary>
        private static double Expected(double c, bool night)
        {
            double end = Rules.TiltWindowEnd(night), step = 1.0 / 2000.0, sum = 0.0;
            for (double h = Rules.ClaimStartHour + step / 2; h < end; h += step)
                sum += Rules.WithTilt(c, Rules.MorningTilt(GK.Resident, h, night, true)) * step;
            return sum;
        }

        /// <summary>The clamp's loss on the 09:00-11:00 ramp at chance c (numeric, the oracle for TL-3's hand formula).</summary>
        private static double RampLoss(double c, bool night)
        {
            double step = 1.0 / 2000.0, sum = 0.0;
            for (double h = 9.0 + step / 2; h < 11.0; h += step)
                sum += Math.Max(0.0, c * Rules.MorningTilt(GK.Resident, h, night, true) - 1.0) * step;
            return sum;
        }

        // TL-4
        private static void TouristsAndRush()
        {
            bool one = true;
            for (double h = 0; h < 24; h += 0.25)
                one &= Rules.MorningTilt(GK.Tourist, h, false, true) == 1.0 && Rules.MorningTilt(GK.Tourist, h, true, true) == 1.0;
            Check(one, "TL-4", "tourists keep 1 at every hour (their roll is once per party per day)");
            bool inRange = true;
            foreach (double c in new[] { 0.0, 0.05, 0.2, 0.48, 0.6, 0.72 })
                for (double h = 4; h < 22; h += 0.25)
                {
                    double p = Rules.WithRush(Rules.WithTilt(c, Rules.MorningTilt(GK.Resident, h, true, true)), Rules.RushFactor(GK.Resident, 1.0, h, true));
                    inRange &= p >= 0.0 && p <= 1.0;
                }
            Check(inRange, "TL-4", "tilt then rush stays in [0, 1]");
            Check(Near(Rules.WithRush(Rules.WithTilt(0.2, 1.75), 2.0), 0.7, 1e-12), "TL-4", "a powder morning on a night hill: 0.2 x 1.75 x 2 = 0.7");
        }

        // TL-OFF
        private static void Off()
        {
            Rules.Knobs[] knobs = { Rules.DefaultKnobs(), new Rules.Knobs { LocalsPct = 50, TouristsPct = 100, ReachKm = 12, PowderPct = 200 } };
            int[] attractions = { 0, 25, 100, 200 };
            double[] dists = { 0.5, 3.0, 6.9 };
            double[] powders = { double.NaN, 0.0, 1.0 };
            long n = 0;
            bool same = true;
            foreach (Rules.Knobs k in knobs)
                foreach (GK who in new[] { GK.Resident, GK.Tourist })
                    foreach (int a in attractions)
                        foreach (double d in dists)
                            foreach (double pw in powders)
                                foreach (double sc in new[] { 1.0, 1.2 })
                                    foreach (bool holder in new[] { false, true })
                                    {
                                        double before = Rules.Chance(who, a, d, 0.8, pw, 150, 0, sc, 0.9, k, holder);
                                        for (double h = 0; h < 24; h += 0.25)
                                            foreach (bool night in new[] { false, true })
                                            {
                                                double fOff = Rules.MorningTilt(who, h, night, false);
                                                double after = Rules.WithTilt(before, fOff);
                                                n++;
                                                same &= fOff == 1.0 && BitConverter.DoubleToInt64Bits(after) == BitConverter.DoubleToInt64Bits(before);
                                                if (who == GK.Tourist)
                                                    same &= BitConverter.DoubleToInt64Bits(Rules.WithTilt(before, Rules.MorningTilt(who, h, night, true))) ==
                                                            BitConverter.DoubleToInt64Bits(before);
                                            }
                                    }
            Check(same, "TL-OFF", $"off (and every tourist) gives Chance bit for bit over {n} (input, hour, hill) cases");
            double c = 0.123456789012345;
            Check(BitConverter.DoubleToInt64Bits(Rules.WithTilt(c, 1.0)) == BitConverter.DoubleToInt64Bits(c) &&
                  double.IsNaN(Rules.WithTilt(double.NaN, 1.0)), "TL-OFF", "a factor of 1 returns the chance untouched (even NaN)");
        }

        // TL-SRC
        private static void Sources()
        {
            string jobs = Path.Combine(SystemsDir, "SkiDaySystem.Jobs.cs"), sys = Path.Combine(SystemsDir, "SkiDaySystem.cs");
            if (!Check(File.Exists(jobs) && File.Exists(sys) && File.Exists(SettingsFile) && File.Exists(SettingsLocale), "TL-SRC",
                       "files missing (run from the repo root)"))
                return;
            string j = File.ReadAllText(jobs), s = File.ReadAllText(sys), st = File.ReadAllText(SettingsFile), lo = File.ReadAllText(SettingsLocale);
            Check(Count(j, "SkiDayRules.WithTilt(") == 2 && Count(j, "SkiDayRules.MorningTilt(") == 1 && j.Contains("public byte TiltOn;"), "TL-SRC",
                  "ClaimJob applies WithTilt at both Chance calls (the claim and the too-late measure), one MorningTilt call, the TiltOn field");
            int tilt = j.IndexOf("p = SkiDayRules.WithTilt(p, TiltOf(who, aj));", StringComparison.Ordinal);
            int p0 = j.IndexOf("double p0 = p;", StringComparison.Ordinal), rush = j.IndexOf("p = SkiDayRules.WithRush(p, RushOf(who, aj));", StringComparison.Ordinal);
            Check(tilt > 0 && tilt < p0 && p0 < rush, "TL-SRC", "the claim's order is Chance, tilt, the rush's base p0, rush");
            Check(j.Contains("SkiDayRules.WithRush(SkiDayRules.WithTilt(") && j.Contains("aj.NightRunOpen != 0, TiltOn != 0"), "TL-SRC",
                  "the too-late measure has the same order, and the tilt reads the area's night run");
            Check(s.Contains("TiltOn = (byte)(m_PassTiltOn ? 1 : 0)") && s.Contains("m_PassTiltOn = SkiResortSettings.MorningTiltOn;"), "TL-SRC",
                  "the pass reads the option once and hands it to ClaimJob");
            Check(st.Contains("DefaultMorningTilt = true") && st.Contains("MorningTilt = DefaultMorningTilt;") && st.Contains("public bool MorningTilt { get; set; }"),
                  "TL-SRC", "the option is on by default and reset to it");
            Check(lo.Contains("GetOptionLabelLocaleID(nameof(SkiResortSettings.MorningTilt))") && lo.Contains("GetOptionDescLocaleID(nameof(SkiResortSettings.MorningTilt))"),
                  "TL-SRC", "the option has a label and a description");
        }

        // TR-1
        private static void Phases()
        {
            const double F = Rules.FramesPerHour;
            uint move = 1000u, wait = move + (uint)(0.5 * F), ride = wait + (uint)(0.25 * F), last = ride + (uint)(1.0 * F), arr = last + (uint)(0.2 * F);
            SkiDayTiming.TripPhases p = SkiDayTiming.TripPhasesOf(true, move, wait, ride, last, arr, 0.25, 0.0);
            Check(p.Waited && Near(p.WalkTo, 0.5, 1e-3) && Near(p.Wait, 0.25, 1e-3) && Near(p.Ride, 1.0, 1e-3) && Near(p.WalkFrom, 0.2, 1e-3), "TR-1",
                  $"a bus trip: {p.WalkTo} / {p.Wait} / {p.Ride} / {p.WalkFrom}");
            Check(Near(p.WalkTo + p.Wait + p.Ride + p.WalkFrom, SkiDayTiming.HoursAfter(arr, move), 1e-12), "TR-1", "the phases add up to move-off -> arrival");
            p = SkiDayTiming.TripPhasesOf(true, move, 0u, wait, last, arr, 0.0, 0.0);
            Check(!p.Waited && Near(p.WalkTo, 0.5, 1e-3) && p.Wait == 0.0, "TR-1", "a car trip (no wait seen): the walk ends at the first ride");
            p = SkiDayTiming.TripPhasesOf(true, move, last, ride, arr, arr + 100u, 0.0, 0.0);
            Check(!p.Waited && p.Wait == 0.0 && Near(p.WalkTo, 0.75, 1e-3), "TR-1", "a wait only after the first ride (a transfer) is no first-stop wait");
            p = SkiDayTiming.TripPhasesOf(false, move, wait, ride, last, arr, 0.0, 0.0);
            Check(!p.Waited && Near(p.WalkTo, SkiDayTiming.HoursAfter(arr, move), 1e-12) && p.Ride == 0.0 && p.WalkFrom == 0.0, "TR-1",
                  "on foot: the whole trip is the walk");
            uint m2 = uint.MaxValue - 500u;
            p = SkiDayTiming.TripPhasesOf(true, m2, m2 + 2000u, m2 + 3000u, m2 + 9000u, m2 + 9500u, 1000 / F, 0.0);   // wraps past 0
            Check(p.Waited && Near(p.WalkTo, 2000 / F, 1e-12) && Near(p.Wait + p.Ride + p.WalkFrom, 7500 / F, 1e-12), "TR-1", "wrapping frames");
            p = SkiDayTiming.TripPhasesOf(true, ride + 5u, wait, ride, last, arr, 0.25, 0.0);
            Check(p.WalkTo == 0.0 && p.Waited, "TR-1", "a stop seen before the move-off reads a 0 walk, never negative");
            Check(SkiDayTiming.TripCellOf(1, 2) == 7 && SkiDayTiming.TripCellOf(0, 0) == 0 && SkiDayTiming.TripCellOf(2, 4) == 14 &&
                  SkiDayTiming.TripCellOf(9, -3) == 10, "TR-1", "TripCellOf: class x 5 + mode, clamped");
        }

        // TR-4 (r58): the r56 field days (2026-12-09, SkiResortMod.Mod-after-dayB / dayC / partB-final), one trip per logged cell mean.
        private static void FieldDayTrips()
        {
            const double F = Rules.FramesPerHour;
            uint H(double h) => (uint)Math.Round(h * F);
            const double eps = 2e-3;   // the frames round to 1 / F h
            // The game's wait limit (5000 queue ticks of 1.5 per 16-frame update) is the logged stop wait of the give-up cells.
            Check(Near(SkiDayTiming.StopWaitLimitHours, 4.883, 1e-3), "TR-4", "the game's wait limit is " + SkiDayTiming.StopWaitLimitHours);
            foreach (double logged in new[] { 4.87, 4.88, 4.89, 4.95 })
                Check(Math.Abs(logged - SkiDayTiming.StopWaitLimitHours) < 0.07, "TR-4", $"the logged stop wait {logged} h is one wait limit");

            // "no car by foot 5: 12.45 / 0.00 / 0.00 / 0.00 h, waits 4.87 h, walk 409 m (5), waited 0": no ride, one give-up wait.
            uint move = 5000u, waitAt = move + H(0.30), arr = move + H(12.45);
            SkiDayTiming.TripPhases p = SkiDayTiming.TripPhasesOf(false, move, waitAt, 0u, 0u, arr, 0.0, 0.0);
            Check(Near(p.WalkTo, 12.45, eps) && p.Wait == 0.0 && !p.Waited, "TR-4", "r53 booking reproduced (no waits handed over): the 12.45 h is all walk");
            p = SkiDayTiming.TripPhasesOf(false, move, waitAt, 0u, 0u, arr, 4.87, 0.0);
            Check(Near(p.WalkTo, 7.58, eps) && Near(p.Wait, 4.87, 1e-9) && p.Ride == 0.0 && p.WalkFrom == 0.0 && p.Waited, "TR-4",
                  $"foot with a give-up: {p.WalkTo:F2} / {p.Wait:F2} / 0 / 0 h, waited");
            Check(Near(p.WalkTo + p.Wait + p.Ride + p.WalkFrom, SkiDayTiming.HoursAfter(arr, move), 1e-12), "TR-4", "foot: the phases add up");
            p = SkiDayTiming.TripPhasesOf(false, move, waitAt, 0u, 0u, arr, 20.0, 0.0);
            Check(Near(p.Wait, 12.45, eps) && p.WalkTo == 0.0, "TR-4", "a wait over the whole trip is clamped to it");

            // "car class by foot 6 (held a car 6): 6.56 / 4.52 / 0.00 / 0.00 h, waits 4.95 h, waited 3": a seat in our lift chair at the
            // arrival pass (the custody "at") booked as the first and last ride: an Other leg, main mode Foot.
            uint stop = move + H(6.56), seat = stop + H(4.52);
            p = SkiDayTiming.TripPhasesOf(true, move, stop, seat, seat, seat, 4.95, 0.0);
            Check(Near(p.WalkTo, 6.56, eps) && Near(p.Wait, 4.52, eps) && p.Ride == 0.0 && p.WalkFrom == 0.0, "TR-4",
                  $"r53 booking reproduced with the lift seat as a ride: {p.WalkTo:F2} / {p.Wait:F2} / 0 / 0");
            Check(Rules.MainMode(Rules.LegOther) == Rules.ArrivalMode.Foot && Rules.MainMode(0) == Rules.ArrivalMode.Foot, "TR-4",
                  "the cell stays foot with the seat skipped (Other alone and no leg are both Foot)");
            p = SkiDayTiming.TripPhasesOf(false, move, stop, 0u, 0u, seat, 4.95, 0.0);
            Check(Near(p.WalkTo, 6.13, eps) && Near(p.Wait, 4.95, 1e-9) && p.Ride == 0.0 && p.Waited, "TR-4",
                  $"the seat skipped (r58): {p.WalkTo:F2} / {p.Wait:F2} / 0 / 0, the give-up wait is a wait");

            // "no car by bike 2: 0.00 / 0.00 / 4.21 / 7.27 h, waits 4.88 h, walk 12 m (2), waited 0".
            uint bike = move + H(0.005), off = bike + H(4.21), arrB = off + H(7.27);
            p = SkiDayTiming.TripPhasesOf(true, move, 0u, bike, off, arrB, 0.0, 0.0);
            Check(Near(p.Ride, 4.21, eps) && Near(p.WalkFrom, 7.27, eps) && p.Wait == 0.0, "TR-4", "r53 booking reproduced: a 7.27 h walk after the bike");
            p = SkiDayTiming.TripPhasesOf(true, move, 0u, bike, off, arrB, 0.0, 4.88);
            Check(Near(p.WalkFrom, 2.39, eps) && Near(p.Wait, 4.88, 1e-9) && Near(p.Ride, 4.21, eps) && !p.Waited, "TR-4",
                  $"a give-up after the last ride is a wait: {p.WalkTo:F2} / {p.Wait:F2} / {p.Ride:F2} / {p.WalkFrom:F2}");
            Check(Near(p.WalkTo + p.Wait + p.Ride + p.WalkFrom, SkiDayTiming.HoursAfter(arrB, move), 1e-12), "TR-4", "bike: the phases add up");

            // "car class by car 33 (held a car 33): 1.37 / 2.06 / 2.00 / 0.06 h, waits 1.79 h, waited 11": waited at a stop until the wait
            // limit, gave up, walked back to the car and drove (one such trip: 0.5 h walk, 4.88 h wait, 1.5 h back, 2.0 h drive, 0.06 h walk).
            uint atStop = move + H(0.5), car = atStop + H(4.88 + 1.5), parked = car + H(2.0), arrC = parked + H(0.06);
            p = SkiDayTiming.TripPhasesOf(true, move, atStop, car, parked, arrC, 6.38, 0.0);
            Check(Near(p.WalkTo, 0.5, eps) && Near(p.Wait, 6.38, eps), "TR-4", "r53 reading reproduced: the walk back to the car is booked as the wait");
            p = SkiDayTiming.TripPhasesOf(true, move, atStop, car, parked, arrC, SkiDayTiming.StopWaitLimitHours, 0.0);
            Check(Near(p.WalkTo, 2.0, 3e-3) && Near(p.Wait, SkiDayTiming.StopWaitLimitHours, 1e-9) && Near(p.Ride, 2.0, eps) && Near(p.WalkFrom, 0.06, eps) &&
                  p.Waited, "TR-4", $"r58: {p.WalkTo:F2} / {p.Wait:F2} / {p.Ride:F2} / {p.WalkFrom:F2}, the walk back is walking");
            Check(Near(p.WalkTo + p.Wait + p.Ride + p.WalkFrom, SkiDayTiming.HoursAfter(arrC, move), 1e-12), "TR-4", "car: the phases add up");
            // A normal boarding keeps its r53 phases: the passes waited equal the frames from the first wait to the ride.
            uint board = atStop + H(0.4);
            p = SkiDayTiming.TripPhasesOf(true, move, atStop, board, board + H(1.0), board + H(1.1), SkiDayTiming.HoursAfter(board, atStop), 0.0);
            Check(Near(p.WalkTo, 0.5, eps) && Near(p.Wait, 0.4, eps) && Near(p.WalkFrom, 0.1, eps), "TR-4", "a bus boarded after a 0.4 h wait reads as before");
            // "fare 1.0 (1)" in that car cell: one trip with a car leg and a transit leg (a park-and-ride). Car wins, as in the arrival
            // modes and the parking gate's drive share (MainMode, unchanged).
            Check(Rules.MainMode((byte)(Rules.LegCar | Rules.LegTransit)) == Rules.ArrivalMode.Car, "TR-4", "a park-and-ride is a car trip");

            var d = new SkiDayTripDay();
            d.Reset(7);
            d.AddCell(SkiDayTiming.TripCellOf(2, 0), 5, 5, 0, 0, 5, 5, 37.9, 24.35, 0.0, 0.0, 24.35, 2045.0, 0.0);
            Check(d.CellText(10) == "no car by foot 5: 7.58 / 4.87 / 0.00 / 0.00 h, waits 4.87 h, walk 409 m (5), waited 5, gave up 5, fare n/a",
                  "TR-4", "the r58 cell text: " + d.CellText(10));
        }

        // TR-2
        private static void Day()
        {
            var d = new SkiDayTripDay();
            d.Reset(100);
            Check(!d.HasData && d.DayKey == 100, "TR-2", "a reset day holds nothing");
            d.AddPass(5 * 60 + 3, true, 2, 1, 30, 20, 0);
            d.AddPass(7 * 60 + 30, true, 3, 0, 25, 10, 1);
            d.AddPass(10 * 60 + 59, true, 1, 0, 10, 5, 4);
            d.AddPass(11 * 60, true, 4, 1, 40, 30, 5);
            d.AddPass(23 * 60 + 59, true, 0, 0, 0, 0, 2);
            d.AddOuting(9 * 60, 6, 2, 4);
            d.AddOuting(13 * 60, 4, 1, 0);
            Check(d.Sent[5] == 2 && d.Sent[7] == 3 && d.Sent[10] == 1 && d.Sent[11] == 4 && d.Arrived[23] == 2 && d.FirstMinute == 303, "TR-2", "hour bins");
            Check(SkiDayTripDay.SumBefore(d.Sent, 11) == 6 && SkiDayTripDay.Total(d.Sent) == 10 && Near(SkiDayTripDay.ShareBeforeMorningEnd(d.Arrived), 5.0 / 12.0, 1e-12),
                  "TR-2", "by 11:00: the 10:00 hour counts, the 11:00 hour does not");
            Check(double.IsNaN(SkiDayTripDay.ShareBeforeMorningEnd(new int[24])) && SkiDayTripDay.Pct(1, 0) == "n/a" && SkiDayTripDay.Pct(1, 3) == "33 %",
                  "TR-2", "empty shares and Pct");
            string hour = d.HourLine("2028-02", 7);
            Check(hour == "SkiDays [hour] 2028-02 07:00-08:00, morning tilt on: sent 3 (tourists 0), fresh decisions 25 (10 with a car), arrived 1, " +
                          "outing arrivals 0 people in 0 parties (0 at a lodge); day so far: sent 5, arrived 1, outing people 0", "TR-2", "hour line: " + hour);
            // Two passes of cell car class by transit (cls 1, mode 2 = cell 7), one by car (cell 6).
            d.AddCell(7, 2, 2, 1, 2, 2, 0, 1.0, 1.5, 2.0, 0.6, 2.0, 900.0, 2.0);
            d.AddCell(7, 2, 1, 1, 2, 1, 1, 0.2, 0.5, 0.6, 0.4, 0.4, 300.0, 2.0);
            d.AddCell(6, 1, 1, 1, 0, 0, 0, 0.1, 0.0, 1.2, 0.3, 0.0, 80.0, 0.0);
            d.AddCell(99, 5, 5, 5, 5, 5, 5, 1, 1, 1, 1, 1, 1, 1);   // out of range: ignored
            Check(d.N[7] == 4 && d.GaveUp[7] == 1 && d.Held[7] == 2 && d.StopN[7] == 3 && Near(d.StopM[7], 1200.0, 1e-12), "TR-2", "cell sums");
            string cell = d.CellText(7);
            Check(cell == "car class by transit 4 (held a car 2): 0.30 / 0.50 / 0.65 / 0.25 h, waits 0.60 h, walk 400 m (3), waited 3, gave up 1, fare 1.0 (4)",
                  "TR-2", "cell text: " + cell);
            Check(d.CellText(6) == "car class by car 1 (held a car 1): 0.10 / 0.00 / 1.20 / 0.30 h, waits 0.00 h, walk 80 m (1), waited 0, gave up 0, fare n/a",
                  "TR-2", "car cell text: " + d.CellText(6));
            var fees = ParkingFees.None;
            fees.AddLodge(500, 20, 0, 10, 4800);
            string line = d.DayLine("2028-02", fees);
            Check(line.StartsWith("SkiDays [trips] 2028-02 (from 05:03, since the load), all ski areas, morning tilt on: sent 10 (6 by 11:00 = 60 %), " +
                                  "arrived 12 (5 by 11:00 = 42 %), fresh decisions 105 (65 by 11:00 = 62 %), outing arrivals 10 people in 3 parties " +
                                  "(4 at a lodge, 6 people by 11:00 = 60 %); trips (arrivals, held a car, mean h walk before the first ride / stop waits " +
                                  "before the first and after the last ride / first to last ride / walk after the last ride, all stop waits h, mean walk m " +
                                  "to the first stop or vehicle, waited at a stop, gave up at a stop, mean fare): car class by car 1", StringComparison.Ordinal), "TR-2", "day line head: " + line);
            Check(line.Contains("; car class by transit 4 (held a car 2)") &&
                  line.Contains("; parking at the target lodges: 500 spaces at 1 lodge(s), 20 free, fee 0-10, mean 9.6; by hour 00-23: sent 0,0,0,0,0,2,0,3,0,0,1,4,") &&
                  line.EndsWith(", outing people 0,0,0,0,0,0,0,0,0,6,0,0,0,4,0,0,0,0,0,0,0,0,0,0", StringComparison.Ordinal), "TR-2", "day line body: " + line);
            d.AddPass(12 * 60, false, 0, 0, 0, 0, 0);
            Check(d.TiltText() == "mixed (on in 5 of 6 passes)", "TR-2", "a day with the option changed reads mixed: " + d.TiltText());
            d.Reset(101);
            Check(!d.HasData && SkiDayTripDay.Total(d.Sent) == 0 && d.N[7] == 0 && d.StopM[7] == 0.0 && d.TiltText() == "on", "TR-2", "reset clears every count");
            d.AddPass(0, false, 1, 0, 0, 0, 0);
            Check(d.TiltText() == "off" && d.DayLine("x", ParkingFees.None).Contains("morning tilt off: sent 1 (1 by 11:00 = 100 %)") &&
                  !d.DayLine("x", ParkingFees.None).Contains("since the load") && d.DayLine("x", ParkingFees.None).Contains("trips (") &&
                  d.DayLine("x", ParkingFees.None).Contains("mean fare): none; parking at the target lodges: no counted space at 0 lodge(s)"),
                  "TR-2", "a full day from 00:00, no trips, no lodge");
        }

        // TR-3
        private static void Fees()
        {
            int min = -1, max = 0, free = 0;
            long sum = 0;
            SkiParkingRules.AddFee(ref min, ref max, ref sum, ref free, 10, 40);
            SkiParkingRules.AddFee(ref min, ref max, ref sum, ref free, 0, 20);
            SkiParkingRules.AddFee(ref min, ref max, ref sum, ref free, 25, 0);    // no spaces: nothing
            SkiParkingRules.AddFee(ref min, ref max, ref sum, ref free, -5, 10);   // a negative fee reads 0
            Check(min == 0 && max == 10 && sum == 400 && free == 30, "TR-3", $"AddFee: min {min}, max {max}, sum {sum}, free {free}");
            var f = ParkingFees.None;
            f.AddLodge(0, 0, -1, 0, 0);
            f.AddLodge(70, 30, 0, 10, 400);
            f.AddLodge(50, 0, 5, 20, 600);
            Check(f.Lodges == 3 && f.Spaces == 120 && f.FreeSpaces == 30 && f.FeeMin == 0 && f.FeeMax == 20 && f.FeeSpaceSum == 1000, "TR-3", "AddLodge sums");
            Check(SkiDayTripDay.FeesText(f) == "120 spaces at 3 lodge(s), 30 free, fee 0-20, mean 8.3", "TR-3", "fees text: " + SkiDayTripDay.FeesText(f));
        }

        // TR-SRC
        private static void TripSources()
        {
            string jobs = Path.Combine(SystemsDir, "SkiDaySystem.Jobs.cs"), sys = Path.Combine(SystemsDir, "SkiDaySystem.cs"),
                   counter = Path.Combine(SystemsDir, "SkiGuestCounterSystem.cs"), park = Path.Combine(SystemsDir, "SkiLodgeParkingSystem.cs");
            if (!Check(File.Exists(jobs) && File.Exists(sys) && File.Exists(counter) && File.Exists(park), "TR-SRC", "files missing (run from the repo root)"))
                return;
            string j = File.ReadAllText(jobs), s = File.ReadAllText(sys), g = File.ReadAllText(counter), pk = File.ReadAllText(park);
            Check(Count(j, "TripMeasure(c, mb, hb, cls);") == 1 && j.Contains("FirstStopM = float.NaN,") && j.Contains("Fare = -1,"), "TR-SRC",
                  "Arrival measures every on-time arrival once; a claim starts with no first stop and no fare");
            Check(j.Contains("public const int Count = 794;") && j.Contains("public const int TripGaveUp = 779;") && j.Contains("public const int TripWaited = 764;") && j.Contains("public const int Count = 172;") &&
                  j.Contains("public const int TripFare = 157;"), "TR-SRC", "the RM / RH blocks end where Count says");
            Check(j.Contains("c.Fare = FareOf(v, lead);") && j.Contains("FirstStop(ref c, walker);") && j.Contains("FirstStop(ref c, lead);"), "TR-SRC",
                  "the sample reads the fare, the first stop and the first vehicle");
            // TR-4 wiring (r58): the waits before any ride and since the last ride reach TripPhasesOf, a ride pass ends the waits since
            // the last ride, the game's give-up mark is kept and counted, and a seat in lift custody is never read as a ride.
            Check(j.Contains("c.WaitPassesBeforeRide++;") && j.Contains("c.WaitPassesSinceRide++;") && j.Contains("c.WaitPassesSinceRide = 0;") &&
                  j.Contains("SkiDayTiming.HoursFor((uint)c.WaitPassesBeforeRide * PassInterval),") &&
                  j.Contains("SkiDayTiming.HoursFor((uint)c.WaitPassesSinceRide * PassInterval));"), "TR-SRC", "the stop waits reach the phases");
            Check(j.Contains("(SkiDayTiming.ResidentIgnoreTransport | SkiDayTiming.ResidentIgnoreTaxi)) != 0u)") &&
                  j.Contains("c.Flags2 |= ClaimFlag2.GaveUpWait;") && j.Contains("MeasureWrite.Bump(Measure, mb + RM.TripGaveUp + cell);") &&
                  s.Contains("rm[mb + RM.TripGaveUp + cell]"), "TR-SRC", "the give-ups are marked, counted and folded");
            int seat = j.IndexOf("if (!Custody.ContainsKey(c.Citizen) &&", StringComparison.Ordinal);
            int read = j.IndexOf("CurrentVehicles.TryGetComponent(walker, out Game.Creatures.CurrentVehicle cv)", StringComparison.Ordinal);
            Check(seat > 0 && read > seat && read - seat < 120, "TR-SRC", "the sample skips the vehicle read for a guest in lift custody");
            Check(s.Contains("TripDayPass(sent, sentTourists, arrivedPass);") && s.Contains("for (int r = 0; r < rows; r++)") &&
                  s.Contains("WriteTripLines(\" (until the load)\");"), "TR-SRC", "the system folds every measure row each pass and writes the partial day at a load");
            Check(g.Contains("OutingPeopleTotal += a.People;") && g.Contains("if (!a.OnLeisure)"), "TR-SRC", "the guest counter totals the outing (meeting) arrivals");
            Check(Count(pk, "SkiParkingRules.AddFee(") == 2 && pk.Contains("FeeMin = -1"), "TR-SRC", "the census adds the fee of every counted lane and garage");
        }

        private static int Count(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal))
                n++;
            return n;
        }
    }
}
