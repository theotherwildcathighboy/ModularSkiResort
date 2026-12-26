// AvalancheMorningTests - the player's choice of an avalanche morning (AvalancheMorningRules.cs).
//   AV-M1 the saved choice and its day.  AV-M3 which choice follows which; a blast is final.  AV-M2 when a blast opens the trails, and which trails gain by it: the sunset, the lights, the sunrise, the price
//   AV-M4  the until frames: a blast never opens a trail later; "stay closed" and back gives the time of the morning decision
//   AV-M5  a choice and the hourly pass: the pass of the same day keeps the choice, the next morning decides anew
//   AV-M6  source gates: one charge, the blast never with people on the trail or on one it runs over, no harm
//   AV-M7  the quiet morning: its blast prevents the closure of the day, only where one would come, and it never closes an open trail
//   AV-M8  a year on every fixture climate: how many mornings, the forecast against what then happens, and the closed lift hours of a player
//          who does nothing: the same as without the choice

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class AvalancheMorningTests
    {
        private const string SystemsDir = "mod/SkiResortMod/Systems", ClimateDir = "tests/ResortBatch/fixtures/climate";
        private const double Night = SkiDayRules.NightCloseHour;
        private static uint At(double hours) => (uint)math.round(hours * AvalancheRules.FramesPerHour);
        private static bool Near(double a, double b, double eps = 1e-3) => Math.Abs(a - b) <= eps;
        private static double HourOf(int until, double hour, uint now) => hour + (int)((uint)until - now) / AvalancheRules.FramesPerHour;

        public static void Run(Func<bool, string, string, bool> check)
        {
            const MorningChoice None = MorningChoice.None, Blast = MorningChoice.Blast, Closed = MorningChoice.Closed, Wait = MorningChoice.Wait, Bare = MorningChoice.NoPatrol;
            foreach (MorningChoice c in new[] { Blast, Closed, Wait })
            {
                int saved = AvalancheMorningRules.Pack(24312, c);
                check(AvalancheMorningRules.ChoiceOf(saved, 24312) == c && AvalancheMorningRules.ChoiceOf(saved, 24313) == None && AvalancheMorningRules.ChoiceOf(saved, 24311) == None,
                    "AV-M1", c + " is not read back on its day only");
            }
            check(AvalancheMorningRules.ChoiceOf(0, 24312) == None, "AV-M1", "an empty value is a choice");

            check(Near(AvalancheMorningRules.BlastOpenHour(5.0), 9.0) && Near(AvalancheMorningRules.BlastOpenHour(8.0), 9.0) && Near(AvalancheMorningRules.BlastOpenHour(8.5), 9.5) &&
                  Near(AvalancheMorningRules.BlastOpenHour(9.02), 10.0833), "AV-M2", "a blast does not open at 09:00, or one hour later in whole 5 minutes");
            // hour, opens without a blast, first open hour, close, pays
            foreach ((double hour, double wait, double open, double close, bool pays, string what) in new[]
            {
                (6.0, 10.8, 9.0, 16.5, true, "a normal morning"),
                (9.0, 10.8, 9.0, 16.5, true, "at 09:00, open at 10:00"),
                (9.5, 10.8, 9.0, 16.5, false, "a gain of minutes"),
                (14.0, Night, 9.0, 16.5, true, "an Experts-only trail at 14:00, one and a half hours before the sunset"),
                (14.5, Night, 9.0, 16.5, true, "exactly one hour before the sunset"),
                (14.6, Night, 9.0, 16.5, false, "less than one hour before the sunset"),
                (14.0, Night, 9.0, 15.75, false, "an early sunset"),
                (14.6, Night, 9.0, Night, true, "a lit trail after the sunset rule stops an unlit one"),
                (16.0, Night, 9.0, Night, true, "a lit trail late in the day"),
                (6.0, 9.4, 9.0, 16.5, false, "a trail that opens at 09:24 anyway"),
                (6.0, 10.8, 10.5, 15.0, false, "the sun rises at 10:30"),
                (6.0, 12.0, 10.5, 15.0, true, "a late sunrise, and a longer wait"),
                (6.0, Night, 9.0, 0.0, false, "a day without the sun, no lights"),
                (6.0, Night, 9.0, 9.8, false, "a day of 48 minutes"),
            })
                check(AvalancheMorningRules.BlastGains(hour, wait, open, close) == pays, "AV-M2", "the blast's offer is wrong: " + what);
            check(!AvalancheMorningRules.BlastGains(21.5, Night, 9.0, Night), "AV-M2", "a lit trail opens for its last minutes");
            check(AvalancheMorningRules.InWindow(5.0) && !AvalancheMorningRules.InWindow(4.99) && !AvalancheMorningRules.InWindow(16.5), "AV-M2", "the message does not stand from 05:00 until the lifts close");
            check(AvalancheMorningRules.Cost(3, 0) == 4500 && AvalancheMorningRules.Cost(0, 0) == 0 && AvalancheMorningRules.Cost(0, 3) == 1500 && AvalancheMorningRules.Cost(2, 1) == 3500,
                "AV-M2", "the price is not 1,500 for a waiting trail and 500 for a quiet one");

            string can = "", quiet = "";
            foreach (MorningChoice was in new[] { None, Blast, Closed, Wait, Bare })
                foreach (MorningChoice next in new[] { None, Blast, Closed, Wait, Bare })
                {
                    if (AvalancheMorningRules.CanChoose(was, next, true, false))
                        can += was + ">" + next + " ";
                    if (AvalancheMorningRules.CanChoose(was, next, true, true) && was != Closed)
                        quiet += was + ">" + next + " ";
                }
            check(can == "None>Blast None>Closed None>Wait Closed>Blast Closed>Wait Wait>Blast Wait>Closed ", "AV-M3", "wrong choices: " + can);
            check(quiet == "None>Blast None>Wait Wait>Blast ", "AV-M3", "wrong choices on a quiet morning: " + quiet);
            check(!AvalancheMorningRules.CanChoose(None, Blast, false, false) && AvalancheMorningRules.CanChoose(None, Closed, false, false), "AV-M3", "a blast that gains nothing can be chosen");

            foreach (uint now in new[] { At(1000.0), uint.MaxValue - 5000u })   // the second one: the frame counter wraps in the morning
                foreach (double hour in new[] { 5.0, 6.3, 8.9, 9.6 })
                {
                    const double wait = 11.0;   // the morning decision at H 0.5
                    int until = AvalancheRules.FrameIn(now, wait - hour), blast = AvalancheMorningRules.BlastUntil(until, hour, now), held = AvalancheMorningRules.HoldUntil(hour, now);
                    check(Near(HourOf(blast, hour, now), Math.Max(9.0, AvalancheMorningRules.BlastOpenHour(hour))) && AvalancheRules.FrameAfter(until, (uint)blast), "AV-M4", "a blast at " + hour + " does not open sooner");
                    check(Near(HourOf(held, hour, now), Night), "AV-M4", "stay closed at " + hour + " does not last until 22:00");
                    check(AvalancheMorningRules.HeldFrom(until, held, 12.0, hour, now) == until, "AV-M4", "closed and back to wait changes the opening when the danger moved");
                    check(AvalancheMorningRules.HeldFrom(0, until, wait, hour, now) == 0, "AV-M4", "a trail that waits is closed by choice");
                    check(AvalancheMorningRules.HeldFrom(AvalancheRules.FrameIn(now, wait - hour - 24.0 + 48.0), held, Night, hour, now) == 0, "AV-M4", "a frame after the until frame counts");
                    check(AvalancheMorningRules.HeldFrom((int)(until - (int)At(24.0)), held, Night, hour, now) == 0, "AV-M4", "yesterday's frame counts");
                    // a piece of a cut trail has no saved frame: the decision of now; an Experts-only trail closed for the day is not held
                    check(Near(HourOf(AvalancheMorningRules.HeldFrom(0, held, wait, hour, now), hour, now), wait), "AV-M4", "a trail closed until 22:00 without its frame is not held");
                    check(AvalancheMorningRules.HeldFrom(0, held, Night, hour, now) == 0, "AV-M4", "a trail that the danger closes all day is held by choice");
                }
            uint noon = At(1000.0);
            int soon = AvalancheRules.FrameIn(noon, 0.4);
            check(AvalancheMorningRules.BlastUntil(soon, 10.0, noon) == soon, "AV-M4", "a blast makes a trail wait longer that opens in minutes");
            int passed = (int)(noon - At(2.0));   // 13:00, it would have opened at 11:00
            check(AvalancheMorningRules.HeldFrom(passed, AvalancheMorningRules.HoldUntil(13.0, noon), 11.0, 13.0, noon) == passed && !AvalancheRules.FrameAfter(passed, noon), "AV-M4",
                "back from closed after the waiting time does not open at once");

            // The hourly pass over a trail with a choice, at H 0.6 through the day, then the next morning
            var s = new HazardState { DayKey = 9, ArmFrame = 0 };
            uint day = At(2400.0);
            s = AvalancheRules.Step(s, 0.6, 0.6, true, day + At(5.0), 5.0, 10);
            check(AvalancheRules.ReasonOf(s, day + At(5.0)) == HazardReason.Control, "AV-M5", "no control at 05:00 with H 0.6");
            HazardState left = s, blasted = s, stay = s;
            blasted.UntilFrame = AvalancheMorningRules.BlastUntil(s.UntilFrame, 5.5, day + At(5.5));
            stay.UntilFrame = AvalancheMorningRules.HoldUntil(5.5, day + At(5.5));
            for (int h = 6; h < 24; h++)
            {
                uint f = day + At(h);
                left = AvalancheRules.Step(left, 0.6, 0.6, true, f, h, 10);
                blasted = AvalancheRules.Step(blasted, 0.6, 0.6, true, f, h, 10);
                stay = AvalancheRules.Step(stay, 0.6, 0.6, true, f, h, 10);
                bool open = AvalancheRules.ReasonOf(left, f) == HazardReason.None, openB = AvalancheRules.ReasonOf(blasted, f) == HazardReason.None, openC = AvalancheRules.ReasonOf(stay, f) == HazardReason.None;
                check(open == h >= 12 && openB == h >= 9 && openC == h >= 22, "AV-M5", $"at {h}:00 the trail is open {open} without a choice, {openB} after a blast, {openC} after stay closed");
            }
            stay = AvalancheRules.Step(stay, 0.6, 0.6, true, day + At(29.0), 5.0, 11);
            check(stay.DayKey == 11 && Near(HourOf(stay.UntilFrame, 5.0, day + At(29.0)), 11.2), "AV-M5", "the next morning does not decide anew after stay closed");

            Sources(check);
            QuietRules(check);
            Years(check);
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            string morning = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Morning.cs")), look = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Look.cs"));
            int pay = morning.IndexOf("!PayBlast(sign, row.Cost)", StringComparison.Ordinal), write = morning.IndexOf("changed |= Release(", StringComparison.Ordinal);
            check(pay > 0 && write > pay && morning.IndexOf("PayBlast(sign, row.Cost)", pay + 20, StringComparison.Ordinal) < 0, "AV-M6", "a blast is not paid once before the trails change");
            int step = look.IndexOf("private void ControlStep(", StringComparison.Ordinal), own = look.IndexOf("m_Carriers.CarriersOn(trail) != 0", step, StringComparison.Ordinal),
                crossed = look.IndexOf("PeopleOn(crossed)", step, StringComparison.Ordinal), release = look.IndexOf("m_ControlLook[trail] = new ControlLook", step, StringComparison.Ordinal);
            check(own > step && crossed > own && release > crossed && look.Contains("m_Carriers.CarriersOn(c.Trail) != 0"), "AV-M6", "a release does not wait for the people on its trail and on the trails it runs over");
            check(morning.Contains("ControlStep(due.Trail,") && !morning.Contains("SkiAvalancheCloudSystem.Current?.Request"), "AV-M6", "a blast comes down past ControlStep's checks");
            foreach (string no in new[] { "FlagDebris", "WithDebris", "DestroyBuilding", "RoadDebrisFor", "HurtSkiers" })
                check(!morning.Contains(no), "AV-M6", "a blast does harm: " + no);
        }

        private static void QuietRules(Func<bool, string, string, bool> check)
        {
            check(AvalancheMorningRules.MorningAt < AvalancheRules.ControlAt && AvalancheRules.ControlAt == 0.4, "AV-M7", "the control's own bar moved");
            check(AvalancheMorningRules.QuietWindow(5.0) && AvalancheMorningRules.QuietWindow(8.0) && !AvalancheMorningRules.QuietWindow(8.1) && !AvalancheMorningRules.QuietWindow(4.9), "AV-M7",
                "a quiet blast is possible when it closes an open trail");
            foreach ((double hour, double rise, double open, double close, bool pays, string what) in new[]
            {
                (5.5, 12.0, 9.0, 16.5, true, "a closure at noon"), (5.5, 6.0, 9.0, 16.5, false, "a closure that ends before the first chair"), (5.5, 7.0, 9.0, 16.5, false, "a closure until 09:00"),
                (5.5, 8.0, 9.0, 16.5, true, "a closure until 10:00"), (5.5, 16.0, 9.0, 16.5, true, "the last half hour"), (5.5, 16.0, 9.0, 16.2, false, "minutes before the sunset"),
                (5.5, 17.0, 9.0, 16.5, false, "a closure in the dark"), (5.5, 17.0, 9.0, Night, true, "a closure in the evening of a lit trail"), (7.5, 7.0, 9.0, 16.5, false, "a closure that began"),
                (5.5, 12.0, 9.0, 0.0, false, "a day without the sun"),
            })
                check(AvalancheMorningRules.QuietGains(hour, rise, open, close) == pays, "AV-M7", "the quiet offer is wrong: " + what);
            check(AvalancheMorningRules.RiseIn(new[] { 0.2, 0.3, 0.41, 0.5 }, new[] { 0.2, 0.3, 0.41, 0.5 }, false) == 2 && AvalancheMorningRules.RiseIn(new[] { 0.2, 0.3, 0.39 }, new[] { 0.2, 0.5, 0.5 }, false) == 0 &&
                  AvalancheMorningRules.RiseIn(new[] { 0.2, 0.3, 0.39 }, new[] { 0.2, 0.5, 0.5 }, true) == 1, "AV-M7", "the rise of the day is not the pass's");
            // The pass: H 0.3 at 05:00, 0.45 from 12:00
            uint day = At(2400.0);
            var s = AvalancheRules.Step(new HazardState { DayKey = 9 }, 0.3, 0.3, true, day + At(5.0), 5.0, 10);
            check(AvalancheRules.ReasonOf(s, day + At(5.0)) == HazardReason.None && (s.Flags & AvalancheRules.FlagControlToday) == 0, "AV-M7", "a quiet morning closes a trail");
            s.UntilFrame = (int)(day - At(13.0));   // a closure of yesterday
            HazardState b = s;
            b.Flags |= AvalancheRules.FlagControlToday;   // SkiHazardSystem.Release
            b.UntilFrame = AvalancheMorningRules.BlastUntil(b.UntilFrame, 6.0, day + At(6.0));
            for (int h = 6; h < 22; h++)
            {
                double now = h < 12 ? 0.3 : 0.45, before = h <= 12 ? 0.3 : 0.45;
                s = AvalancheRules.Step(s, now, before, true, day + At(h), h, 10);
                b = AvalancheRules.Step(b, now, before, true, day + At(h), h, 10);
                check((AvalancheRules.ReasonOf(s, day + At(h)) == HazardReason.None) == (h < 12 || h >= 14), "AV-M7", "without a blast the trail does not close from 12:00 to 14:00: " + h);
                check((AvalancheRules.ReasonOf(b, day + At(h)) == HazardReason.None) == h >= 9, "AV-M7", "after a blast the trail is not open from 09:00: " + h);
            }
            b = AvalancheRules.Step(b, 0.3, 0.45, true, day + At(29.0), 5.0, 11);
            check((b.Flags & AvalancheRules.FlagControlToday) == 0, "AV-M7", "the blast's flag stays the next morning");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-M8

        private static readonly float[] s_Slopes = { 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1.0f };   // one ski area: six patrolled trails, from T 0.5 to the steepest

        private struct YearResult { public int Control, Quiet, QuietTrails, Moderate, Wrong; public double Hours; }

        /// <summary>One area over the second of two equal years. <paramref name="offer"/>: the morning is read as the city does;
        /// <paramref name="blast"/>: and the player blasts whenever it is on offer.</summary>
        private static YearResult Year(float[] ambient, float[] precip, float startY, int frequency, bool offer, bool blast)
        {
            const double Close = SkiDayRules.CloseHour, Open = SkiDayRules.LiftsOpenHour;
            var r = new YearResult();
            int n = precip.Length, days = n / 24, trails = s_Slopes.Length;
            double scale = AvalancheRules.StormScaleAt(precip, ambient, startY, 0f, 0.01f, 0f, out _, out _);
            var s = new HazardState[trails];
            var prev = new double[trails];
            var rise = new int[trails];
            for (int i = 0; i < trails; i++)
            {
                s[i].DayKey = int.MinValue;
                prev[i] = double.NaN;
            }
            for (int hr = 0; hr < 2 * n; hr++)
            {
                bool counted = hr >= n;
                int day = hr / 24, hod = hr % 24;
                uint now = At(hr + 25);
                AvalancheRules.Weather(precip, ambient, hr, 24, startY, 0f, 0.01f, 0f, out double newCm, out int warm);
                for (int i = 0; i < trails; i++)
                {
                    double h = AvalancheRules.DangerOf(s_Slopes[i], newCm, warm, scale, frequency);
                    bool rose = (s[i].Flags & AvalancheRules.FlagRiseToday) != 0;
                    s[i] = AvalancheRules.Step(s[i], h, prev[i], true, now, hod, day);
                    prev[i] = h;
                    if (counted && offer && !blast && hod > 5 && !rose && (s[i].Flags & AvalancheRules.FlagRiseToday) != 0 && hod != rise[i])
                        r.Wrong++;   // the forecast of 05:00 names another hour
                    if (hod + 1.0 > Open && hod < Close && counted && AvalancheRules.FrameAfter(s[i].UntilFrame, now))
                    {
                        double from = Math.Max(hod, Open), to = Math.Min(hod + 1.0, Close);
                        r.Hours += math.clamp((int)((uint)s[i].UntilFrame - now) / AvalancheRules.FramesPerHour + hod - from, 0.0, to - from);
                    }
                }
                if (hod != 5 || !offer)
                    continue;
                bool control = false, moderate = false;
                int quiet = 0;
                for (int i = 0; i < trails; i++)
                {
                    rise[i] = -1;
                    if ((s[i].Flags & AvalancheRules.FlagControlToday) != 0)
                    {
                        control = true;
                        double wait = HourOf(s[i].UntilFrame, hod, now);
                        if (blast && AvalancheMorningRules.BlastGains(hod, wait, Open, Close))
                            s[i].UntilFrame = AvalancheMorningRules.BlastUntil(s[i].UntilFrame, hod, now);
                        continue;
                    }
                    var own = new double[19];
                    AvalancheMorningRules.Forecast(precip, ambient, hr, 24, startY, 0f, 0.01f, 0f, s_Slopes[i], scale, frequency, own);
                    int k = AvalancheMorningRules.RiseIn(own, own, false);
                    rise[i] = k > 0 ? hod + k : -1;
                    moderate |= prev[i] >= AvalancheMorningRules.MorningAt;
                    if (prev[i] < AvalancheMorningRules.MorningAt || k == 0 || !AvalancheMorningRules.QuietGains(hod, hod + k, Open, Close))
                        continue;
                    quiet++;
                    if (blast)
                    {
                        s[i].Flags |= AvalancheRules.FlagControlToday;
                        s[i].UntilFrame = AvalancheMorningRules.BlastUntil(s[i].UntilFrame, hod, now);
                    }
                }
                if (!counted)
                    continue;
                r.Control += control ? 1 : 0;
                r.Quiet += !control && quiet > 0 ? 1 : 0;
                r.QuietTrails += quiet;
                r.Moderate += !control && moderate ? 1 : 0;
            }
            return r;
        }

        private static void Years(Func<bool, string, string, bool> check)
        {
            foreach ((string name, float[] heights) in HazardTests.Climates)
            {
                string path = Path.Combine(ClimateDir, name + ".csv");
                if (!check(File.Exists(path), "AV-M8", "fixture missing: " + path))
                    continue;
                HazardTests.ReadClimate(path, out float[] tempC, out float[] precip);
                foreach (float above in heights)
                    foreach (int frequency in new[] { 100, 200 })
                    {
                        YearResult without = Year(tempC, precip, above, frequency, false, false), idle = Year(tempC, precip, above, frequency, true, false), blast = Year(tempC, precip, above, frequency, true, true);
                        double replay = 0.0;
                        foreach (float t in s_Slopes)
                            replay += AvalancheRules.ReplaySeason(tempC, precip, above, 0f, 0.01f, 0f, t, frequency, true).ControlLiftHours;
                        string at = string.Format(CultureInfo.InvariantCulture, "{0} +{1} m F{2}", name, above, frequency);
                        check(without.Hours == idle.Hours && Near(idle.Hours, replay, 1e-6), "AV-M8", $"{at}: doing nothing changes the closed hours: {without.Hours:F3}, {idle.Hours:F3}, the season replay {replay:F3}");
                        check(idle.Wrong == 0, "AV-M8", $"{at}: {idle.Wrong} closure(s) of the day came at another hour than the forecast of 05:00 says");
                        check(blast.Hours <= idle.Hours && (idle.QuietTrails + idle.Control == 0 || blast.Hours < idle.Hours), "AV-M8", $"{at}: blasting gains nothing: {blast.Hours:F3} of {idle.Hours:F3}");
                        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                            "INFO  morning/AV-M8 {0,-34} +{1,4} m F{2} mornings a year: control {3}, quiet with a blast on offer {4} (danger from {5:F2} without control: {6}) | closed lift hours of 6 trails: before {7:F2}, does nothing {8:F2}, always blasts {9:F2}",
                            name, above, frequency, idle.Control, idle.Quiet, AvalancheMorningRules.MorningAt, idle.Moderate, without.Hours, idle.Hours, blast.Hours));
                    }
            }
        }
    }
}
