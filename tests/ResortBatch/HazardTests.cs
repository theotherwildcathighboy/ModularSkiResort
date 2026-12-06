// Mountain hazards (1.1 T354a, docs/research/1.1/T354-DESIGN.md section 8): the pure danger, coverage, closure and destroyed-building
// rules. Where-tags `hazard/AV-n`, `hazard/CV-n`, `hazard/HZ-OFF`, `hazard/DB-n`, `hazard/DB-SRC`. Oracles are literal hand values.
//   AV-1..AV-11  AvalancheRules: terrain (Mt Corwen's steep trails), load, warm, danger and frequency, arm, the weather ring, hysteresis,
//                morning control, covered takeover, uncovered, the danger scale.
//   AV-12        the season replay per fixture climate (tests/ResortBatch/fixtures/climate, the three vanilla climates sampled hourly, copied
//                from the round-2 snowpack appendix): INFO table lines (the tuning sheet of T354A-REPORT) and the owner's target as gates:
//                at frequency 100 an uncovered steep trail closes on at most 1 day a season; a patrolled one sees control on at most 2.
//   CV-1..CV-6   PatrolCoverageRules: determinism, the 1 km radius, capacity, fractional shares, ties, Corwen-sized areas.
//   HZ-OFF       "Mountain hazards" off reads the player's Close only, for every flag and reason.
//   DB-1..DB-6   DestroyedRules. DB-SRC: every reader of our buildings still calls its rule (a source gate, so a refactor cannot drop one).
// Not covered headless: SkiHazardSystem (ECS), the readers' ECS side (test slot 8 in T354A-REPORT).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class HazardTests
    {
        private const string Tag = "hazard/";
        private const string ClimateDir = "tests/ResortBatch/fixtures/climate";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Terrain();
            Load();
            Warm();
            DangerScale();
            Arm();
            WeatherRing();
            Hysteresis();
            Control();
            Takeover();
            Uncovered();
            Levels();
            SeasonReplay();
            Perf();
            Coverage();
            HazardsOff();
            Destroyed();
            ReaderSources();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static bool Near(double a, double b, double eps) => Math.Abs(a - b) <= eps;

        private static double Fph => AvalancheRules.FramesPerHour;

        private static uint At(double hours) => (uint)math.round(hours * Fph);

        // ---------------------------------------------------------------------------------------------------------------------------- AV

        private static void Terrain()
        {
            // Mt Corwen's steepest-window grades (test slot 7 trail table): Steep Gullies and Gully Washer natural, Mountain Goat natural,
            // Falcon Plunge groomed.
            Check(Near(AvalancheRules.Terrain(0.74f, HazardRules.TrailKindNatural), 0.9667, 1e-3), "AV-1", "Steep Gullies 0.74 natural != 0.9667");
            Check(Near(AvalancheRules.Terrain(0.62f, HazardRules.TrailKindNatural), 0.5667, 1e-3), "AV-1", "Gully Washer 0.62 natural != 0.5667");
            Check(Near(AvalancheRules.Terrain(0.52f, HazardRules.TrailKindNatural), 0.2333, 1e-3), "AV-1", "Mountain Goat 0.52 natural != 0.2333");
            Check(Near(AvalancheRules.Terrain(0.55f, HazardRules.TrailKindGroomed), 0.1333, 1e-3), "AV-1", "Falcon Plunge 0.55 groomed != 0.1333");
            Check(Near(AvalancheRules.Terrain(0.90f, HazardRules.TrailKindBowl), 1.0, 1e-6), "AV-1", "a bowl at 0.90 != 1 (saturates)");
            Check(AvalancheRules.Terrain(0.90f, 3) == 0f && AvalancheRules.Terrain(0.90f, 0) == 0f, "AV-1", "cat track / unknown kind != 0");
            Check(AvalancheRules.Terrain(0.45f, HazardRules.TrailKindNatural) == 0f && AvalancheRules.Terrain(0.30f, HazardRules.TrailKindNatural) == 0f,
                  "AV-1", "24 deg and below != 0");
            Check(AvalancheRules.Terrain(float.NaN, HazardRules.TrailKindNatural) == 0f, "AV-1", "NaN grade != 0");
        }

        private static void Load()
        {
            Check(AvalancheRules.LoadTerm(2.0) == 0.0 && AvalancheRules.LoadTerm(0.5) == 0.0, "AV-2", "fresh <= 2 != 0");
            Check(Near(AvalancheRules.LoadTerm(4.5), 0.625, 1e-9), "AV-2", "fresh 4.5 (powder mark) != 0.625");
            Check(AvalancheRules.LoadTerm(6.0) == 1.0 && AvalancheRules.LoadTerm(20.0) == 1.0, "AV-2", "fresh >= 6 != 1");
            Check(AvalancheRules.LoadTerm(double.NaN) == 0.0, "AV-2", "NaN != 0");
        }

        private static void Warm()
        {
            Check(AvalancheRules.WarmTerm(8, 1.9) == 0.0, "AV-3", "fresh 1.9 with 8 warm hours != 0 (needs fresh >= 2)");
            Check(Near(AvalancheRules.WarmTerm(4, 2.0), 0.125, 1e-9), "AV-3", "fresh 2.0 with 4 warm hours != 0.125");
            Check(Near(AvalancheRules.WarmTerm(8, 2.0), 0.25, 1e-9) && Near(AvalancheRules.WarmTerm(24, 5.0), 0.25, 1e-9), "AV-3",
                  "8+ warm hours != 0.25");
            Check(AvalancheRules.WarmTerm(0, 5.0) == 0.0, "AV-3", "no warm hour != 0");
        }

        private static void DangerScale()
        {
            Check(Near(AvalancheRules.Danger(1f, 1.0, 0.0, 100), 1.0, 1e-9), "AV-4", "T 1 W 1 F100 != 1");
            Check(Near(AvalancheRules.Danger(0.5f, 0.5, 0.0, 100), 0.25, 1e-6), "AV-4", "T .5 W .5 F100 != .25");
            Check(Near(AvalancheRules.Danger(0.5f, 0.5, 0.0, 200), 0.5, 1e-6), "AV-4", "F200 does not double");
            Check(Near(AvalancheRules.Danger(0.5f, 0.5, 0.0, 400), 0.5, 1e-6), "AV-4", "F400 not clamped to 200");
            Check(Near(AvalancheRules.Danger(1f, 1.0, 0.0, 10), 0.25, 1e-9), "AV-4", "F10 not clamped to 25");
            Check(Near(AvalancheRules.Danger(1f, 0.9, 0.25, 100), 1.0, 1e-9), "AV-4", "W = load + warm not clamped to 1");
            Check(AvalancheRules.Danger(1f, 1.0, 0.0, 200) == 1.0, "AV-4", "H not clamped to 1 at F200");
            Check(AvalancheRules.Danger(float.NaN, 1.0, 0.0, 100) == 0.0 && AvalancheRules.Danger(1f, double.NaN, 0.0, 100) == 0.0,
                  "AV-4", "NaN terrain or load != 0");
            Check(AvalancheRules.ClampFrequency(0) == 25 && AvalancheRules.ClampFrequency(999) == 200 && AvalancheRules.ClampFrequency(75) == 75,
                  "AV-4", "ClampFrequency");
        }

        private static void Arm()
        {
            uint arm = 1_000_000;
            Check(AvalancheRules.ArmedHours(arm, (int)arm) == 0, "AV-5", "at the arm frame != 0 hours");
            Check(AvalancheRules.ArmedHours(arm + At(1.0) - 1, (int)arm) == 0, "AV-5", "just under 1 h != 0");
            Check(AvalancheRules.ArmedHours(arm + At(1.0) + 1, (int)arm) == 1, "AV-5", "just over 1 h != 1");
            Check(AvalancheRules.ArmedHours(arm + At(30.0), (int)arm) == 24, "AV-5", "30 h != 24 (the ring)");
            Check(AvalancheRules.ArmedHours(arm - 5000, (int)arm) == 0, "AV-5", "an arm in the future != 0");
            // the i32 stamp across the int.MaxValue wrap: arm just under, now just over
            uint wrapArm = (uint)int.MaxValue - 100;
            Check(AvalancheRules.ArmedHours(wrapArm + At(3.0) + 1, unchecked((int)wrapArm)) == 3, "AV-5", "across the i32 wrap != 3 h");
            Check(AvalancheRules.FrameAfter(unchecked((int)(wrapArm + 500)), wrapArm) && !AvalancheRules.FrameAfter(unchecked((int)wrapArm), wrapArm + 500),
                  "AV-5", "FrameAfter not a signed difference across the wrap");
            Check(!AvalancheRules.FrameAfter(0, 5), "AV-5", "frame 0 (none) reads after");
            Check(AvalancheRules.FrameIn(0, 0.0) == 1, "AV-5", "FrameIn never returns 0 (none)");
        }

        private static void WeatherRing()
        {
            // 48 hours: snow 1.0 / h in hours 0..5 at -5 C; hours 40..47 warm (+5 C), dry
            var p = new float[48];
            var a = new float[48];
            for (int h = 0; h < 48; h++)
            {
                p[h] = h < 6 ? 1f : 0f;
                a[h] = h >= 40 ? 5f : -5f;
            }
            AvalancheRules.Weather(p, a, 5, 24, 0f, 0f, 0.01f, 0f, out double fresh, out int warm);
            Check(Near(fresh, 6.0, 1e-6) && warm == 8, "AV-6", "hour 5, 24 armed (wraps to hours 47..30): fresh " + fresh + " warm " + warm + " != 6 / 8");
            AvalancheRules.Weather(p, a, 5, 3, 0f, 0f, 0.01f, 0f, out fresh, out warm);
            Check(Near(fresh, 3.0, 1e-6), "AV-6", "3 armed hours: fresh " + fresh + " != 3 (only the newest samples count)");
            AvalancheRules.Weather(p, a, 5, 0, 0f, 0f, 0.01f, 0f, out fresh, out warm);
            Check(fresh == 0.0 && warm == 0, "AV-6", "0 armed hours != 0");
            // wrap: hour 2 reaches back into hours 47..26 of the year (8 warm hours 40..47)
            AvalancheRules.Weather(p, a, 2, 24, 0f, 0f, 0.01f, 0f, out fresh, out warm);
            Check(Near(fresh, 3.0, 1e-6) && warm == 8, "AV-6", "wrap at hour 2: fresh " + fresh + " warm " + warm + " != 3 / 8");
            // height: 1000 m above the base is 10 C colder: the warm hours there are 5 - 10 = -5, not warm; snow still snow
            AvalancheRules.Weather(p, a, 2, 24, 1000f, 0f, 0.01f, 0f, out fresh, out warm);
            Check(warm == 0, "AV-6", "lapse not applied to warm hours");
            // rain at the base, snow at the start zone: +3 C at the base, 1000 m up -7 C; 2.0 / h in hours 0 and 1 of a 24-hour table
            var rain = new float[24];
            var rp = new float[24];
            for (int h = 0; h < 24; h++)
            {
                rain[h] = 3f;
                rp[h] = h < 2 ? 2f : 0f;
            }
            AvalancheRules.Weather(rp, rain, 1, 24, 1000f, 0f, 0.01f, 0f, out fresh, out warm);
            Check(Near(fresh, 4.0, 1e-6), "AV-6", "snow at StartY above a rain line: fresh " + fresh + " != 4");
            AvalancheRules.Weather(rp, rain, 1, 24, 0f, 0f, 0.01f, 0f, out fresh, out warm);
            Check(fresh == 0.0 && warm == 24, "AV-6", "rain at the base: fresh " + fresh + " warm " + warm + " != 0 / 24");
            AvalancheRules.Weather(null, rain, 1, 24, 0f, 0f, 0.01f, 0f, out fresh, out warm);
            Check(fresh == 0.0 && warm == 0, "AV-6", "no table != 0");
        }

        private static HazardState Fresh() => new HazardState { DayKey = int.MinValue };

        private static void Hysteresis()
        {
            HazardState s = Fresh();
            uint now = At(100.0);
            s = AvalancheRules.Step(s, 0.49, double.NaN, false, now, 12.0, 4);
            Check((s.Flags & AvalancheRules.FlagRiskClosed) == 0, "AV-7", "0.49 closes");
            s = AvalancheRules.Step(s, 0.50, 0.49, false, now + At(1), 13.0, 4);
            Check((s.Flags & AvalancheRules.FlagRiskClosed) != 0, "AV-7", "0.50 does not close");
            Check(AvalancheRules.ReasonOf(s, now + At(1)) == HazardReason.Danger, "AV-7", "reason != Danger");
            s = AvalancheRules.Step(s, 0.35, 0.50, false, now + At(2), 14.0, 4);
            Check((s.Flags & AvalancheRules.FlagRiskClosed) != 0, "AV-7", "0.35 reopens (needs < 0.35)");
            s = AvalancheRules.Step(s, 0.349, 0.35, false, now + At(3), 15.0, 4);
            Check((s.Flags & AvalancheRules.FlagRiskClosed) == 0 && AvalancheRules.ReasonOf(s, now + At(3)) == HazardReason.None,
                  "AV-7", "0.349 does not reopen");
            HazardState n = Fresh();
            n.Flags = 1 << 7 | AvalancheRules.FlagDebris;   // a later build's bit and T354b's debris
            n = AvalancheRules.Step(n, 0.9, double.NaN, false, now, 12.0, 4);
            Check((n.Flags & (1 << 7 | AvalancheRules.FlagDebris)) == (1 << 7 | AvalancheRules.FlagDebris), "AV-7", "Step changed a bit it does not own");
        }

        private static void Control()
        {
            // day 10: 04:00 H 0.6 (no decision before 05:00), 05:00 H 0.6 -> control until 08:00 + (1 + 1.2) h = 10:12
            uint day = At(240.0);
            HazardState s = Fresh();
            s = AvalancheRules.Step(s, 0.6, double.NaN, true, day + At(4), 4.0, 10);
            Check(s.DayKey == int.MinValue && s.UntilFrame == 0, "AV-8", "decided before 05:00");
            s = AvalancheRules.Step(s, 0.6, 0.6, true, day + At(5), 5.0, 10);
            Check(s.DayKey == 10 && (s.Flags & AvalancheRules.FlagControlToday) != 0, "AV-8", "no control decision at 05:00 with H 0.6");
            Check(Near(AvalancheRules.ControlOpenHour(0.6), 10.2, 1e-9), "AV-8", "ControlOpenHour(0.6) != 10.2");
            Check(AvalancheRules.ReasonOf(s, day + At(10.0)) == HazardReason.Control, "AV-8", "not closed at 10:00");
            Check(AvalancheRules.ReasonOf(s, day + At(10.25)) == HazardReason.None, "AV-8", "still closed at 10:15");
            Check((s.Flags & AvalancheRules.FlagRiskClosed) == 0, "AV-8", "covered trail risk-closed");
            // no re-decision the same day: 06:00 at H 0.9 keeps 10:12
            int until = s.UntilFrame;
            s = AvalancheRules.Step(s, 0.9, 0.6, true, day + At(6), 6.0, 10);
            Check(s.UntilFrame == until, "AV-8", "re-decided the same day");
            // the until expires at the first pass after it
            s = AvalancheRules.Step(s, 0.9, 0.9, true, day + At(11), 11.0, 10);
            Check(s.UntilFrame == 0, "AV-8", "until not cleared after it passed");
            // next day 05:00 at H 0.2: no control, the flag clears
            s = AvalancheRules.Step(s, 0.2, 0.9, true, day + At(29), 5.0, 11);
            Check(s.DayKey == 11 && (s.Flags & AvalancheRules.FlagControlToday) == 0 && s.UntilFrame == 0, "AV-8", "H 0.2 at 05:00 controls");
            // a mid-day rise through 0.30 (14:00, 0.2 -> 0.4): closed 2 h, to 16:00
            uint t14 = day + At(38);
            s = AvalancheRules.Step(s, 0.4, 0.2, true, t14, 14.0, 11);
            Check(AvalancheRules.ReasonOf(s, t14 + At(1.9)) == HazardReason.Control && AvalancheRules.ReasonOf(s, t14 + At(2.1)) == HazardReason.None,
                  "AV-8", "a mid-day rise does not close exactly 2 h");
            // load that stays over the line (15:00, 0.4 -> 0.45) does not extend it
            until = s.UntilFrame;
            s = AvalancheRules.Step(s, 0.45, 0.4, true, t14 + At(1), 15.0, 11);
            Check(s.UntilFrame == until, "AV-8", "no rise (already over 0.30) extended the closure");
            // a load that arrives at 14:00 the day AFTER a control-free morning but under 0.30 closes nothing
            HazardState q = Fresh();
            q = AvalancheRules.Step(q, 0.1, double.NaN, true, day + At(5), 5.0, 10);
            q = AvalancheRules.Step(q, 0.29, 0.1, true, day + At(14), 14.0, 10);
            Check(q.UntilFrame == 0 && AvalancheRules.ReasonOf(q, day + At(14)) == HazardReason.None, "AV-8", "H 0.29 at 14:00 closes");
            // the first pass of a load (prevH NaN) at 14:00 is no rise
            HazardState r = Fresh();
            r.DayKey = 10;
            r = AvalancheRules.Step(r, 0.8, double.NaN, true, day + At(14), 14.0, 10);
            Check(r.UntilFrame == 0, "AV-8", "the first pass after a load counted as a rise");
        }

        private static void Takeover()
        {
            uint now = At(500.0);
            HazardState s = Fresh();
            s = AvalancheRules.Step(s, 0.8, double.NaN, false, now, 12.0, 20);
            Check((s.Flags & AvalancheRules.FlagRiskClosed) != 0, "AV-9", "setup: not risk-closed");
            s = AvalancheRules.Step(s, 0.8, 0.8, true, now + At(1), 13.0, 20);
            Check((s.Flags & AvalancheRules.FlagRiskClosed) == 0, "AV-9", "the patrol did not take over");
            Check(AvalancheRules.ReasonOf(s, now + At(2.9)) == HazardReason.Control && AvalancheRules.ReasonOf(s, now + At(3.1)) == HazardReason.None,
                  "AV-9", "takeover not closed exactly 2 h");
        }

        private static void Uncovered()
        {
            uint day = At(240.0);
            HazardState s = Fresh();
            s = AvalancheRules.Step(s, 0.6, double.NaN, true, day + At(5), 5.0, 10);
            Check(s.UntilFrame != 0, "AV-10", "setup: no control");
            s = AvalancheRules.Step(s, 0.4, 0.6, false, day + At(6), 6.0, 10);
            Check(s.UntilFrame == 0 && (s.Flags & AvalancheRules.FlagRiskClosed) == 0 && AvalancheRules.ReasonOf(s, day + At(6)) == HazardReason.None,
                  "AV-10", "losing the patrol at H 0.4 keeps the control closure (or risk-closes under 0.50)");
            s = AvalancheRules.Step(s, 0.55, 0.4, false, day + At(7), 7.0, 10);
            Check(AvalancheRules.ReasonOf(s, day + At(7)) == HazardReason.Danger, "AV-10", "uncovered 0.55 not Danger");
            // debris outranks danger (T354b writes it; the reason order is T354a's)
            s.Flags |= AvalancheRules.FlagDebris;
            s.DebrisUntilFrame = AvalancheRules.FrameIn(day + At(7), 5.0);
            Check(AvalancheRules.ReasonOf(s, day + At(8)) == HazardReason.Debris, "AV-10", "debris not first");
            Check(AvalancheRules.ReasonOf(s, day + At(13)) == HazardReason.Danger, "AV-10", "expired debris still read");
        }

        private static void Levels()
        {
            Check(AvalancheRules.LevelOf(0.0) == DangerLevel.Low && AvalancheRules.LevelOf(0.19) == DangerLevel.Low &&
                  AvalancheRules.LevelOf(double.NaN) == DangerLevel.Low, "AV-11", "Low band");
            Check(AvalancheRules.LevelOf(0.2) == DangerLevel.Moderate && AvalancheRules.LevelOf(0.4) == DangerLevel.Considerable &&
                  AvalancheRules.LevelOf(0.6) == DangerLevel.High && AvalancheRules.LevelOf(0.8) == DangerLevel.Extreme &&
                  AvalancheRules.LevelOf(1.0) == DangerLevel.Extreme, "AV-11", "band lower bounds");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-12

        private static readonly string[] s_Climates = { "ContinentalMountainVillageClimate", "PolarTwinMountainClimate", "TemperateRiverDeltaClimate" };

        private static void SeasonReplay()
        {
            const float steep = 0.9667f;   // Steep Gullies
            foreach (string name in s_Climates)
            {
                string path = Path.Combine(ClimateDir, name + ".csv");
                if (!Check(File.Exists(path), "AV-12", "fixture missing: " + path))
                    continue;
                ReadClimate(path, out float[] tempC, out float[] precip);
                if (!Check(tempC.Length == 288, "AV-12", name + ": " + tempC.Length + " rows != 288 (12 days x 24 h)"))
                    continue;
                foreach (float above in new[] { 0f, 500f, 1000f, 1500f, 2000f })
                {
                    AvalancheRules.ReplayResult open = AvalancheRules.ReplaySeason(tempC, precip, above, steep, 100, false);
                    AvalancheRules.ReplayResult open200 = AvalancheRules.ReplaySeason(tempC, precip, above, steep, 200, false);
                    AvalancheRules.ReplayResult patrol = AvalancheRules.ReplaySeason(tempC, precip, above, steep, 100, true);
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "INFO  hazard/AV-12 {0,-34} +{1,4} m snowH {2,3} maxFresh {3,5:0.00} maxH {4:0.00} | uncovered F100 closed {5} ({6}) {7:0.0} lift h | F200 closed {8} ({9}) | patrol F100 control {10} ({11}) {12:0.0} lift h",
                        name, above, open.SnowHours, open.MaxFresh, open.MaxH, open.ClosedDays, open.ClosedDayList, open.ClosedLiftHours,
                        open200.ClosedDays, open200.ClosedDayList, patrol.ControlDays, patrol.ControlDayList, patrol.ClosedLiftHours));
                    string at = name + " +" + above + " m";
                    Check(open.ClosedDays <= 1, "AV-12", at + ": uncovered steep trail closed on " + open.ClosedDays + " days at F100 (target <= 1)");
                    Check(patrol.ControlDays <= 2, "AV-12", at + ": patrolled trail controlled on " + patrol.ControlDays + " days (target <= 2)");
                    Check(patrol.ClosedDays == 0, "AV-12", at + ": a patrolled trail risk-closed");
                    Check(open200.ClosedDays >= open.ClosedDays && open200.MaxH >= open.MaxH, "AV-12", at + ": F200 below F100");
                }
            }
        }

        private static void ReadClimate(string path, out float[] tempC, out float[] precip)
        {
            var t = new List<float>();
            var p = new List<float>();
            string[] lines = File.ReadAllLines(path);
            for (int i = 1; i < lines.Length; i++)
            {
                string[] c = lines[i].Split(',');
                if (c.Length < 4)
                    continue;
                t.Add(float.Parse(c[2], CultureInfo.InvariantCulture));
                p.Add(float.Parse(c[3], CultureInfo.InvariantCulture));
            }
            tempC = t.ToArray();
            precip = p.ToArray();
        }

        /// <summary>Report only: the rules' share of one hourly pass (Weather + Danger + Step) over 200 trails on this host. The game's
        /// number is the "Hazard [cost]" line (design section 8: pass max under 0.2 ms at 8x).</summary>
        private static void Perf()
        {
            string path = Path.Combine(ClimateDir, s_Climates[1] + ".csv");
            if (!File.Exists(path))
                return;
            ReadClimate(path, out float[] tempC, out float[] precip);
            const int trails = 200, passes = 288;
            var st = new HazardState[trails];
            for (int i = 0; i < trails; i++)
                st[i] = Fresh();
            var times = new List<double>(passes);
            for (int hr = 0; hr < passes; hr++)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                uint now = At(hr + 25);
                for (int i = 0; i < trails; i++)
                {
                    AvalancheRules.Weather(precip, tempC, hr, 24, 500f + 5f * i, 0f, 0.01f, 0f, out double fresh, out int warm);
                    double h = AvalancheRules.Danger(0.3f + 0.003f * i, AvalancheRules.LoadTerm(fresh), AvalancheRules.WarmTerm(warm, fresh), 100);
                    st[i] = AvalancheRules.Step(st[i], h, double.NaN, (i & 1) == 0, now, hr % 24, hr / 24);
                }
                times.Add((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
            times.Sort();
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  hazard/PERF rules of one pass over {0} trails: p50 {1:0.000} ms, max {2:0.000} ms ({3} passes, host)",
                                            trails, times[times.Count / 2], times[times.Count - 1], passes));
        }

        // ---------------------------------------------------------------------------------------------------------------------------- CV

        private static PatrolCoverageRules.Run R(int id, float x, float z, double ha, float t, float exposure = 0f) =>
            new PatrolCoverageRules.Run { Id = id, TopXz = new float2(x, z), AreaM2 = ha * 10000.0, Terrain = t, Exposure = exposure };

        private static PatrolCoverageRules.Patrol P(int id, float x, float z, bool hq = false) =>
            new PatrolCoverageRules.Patrol { Id = id, Xz = new float2(x, z), Hq = hq };

        private static double Assign(List<PatrolCoverageRules.Run> runs, List<PatrolCoverageRules.Patrol> patrols, out double[] ha, out bool[] cov)
        {
            var m2 = new double[runs.Count];
            cov = new bool[runs.Count];
            double share = PatrolCoverageRules.Assign(runs, patrols, m2, cov);
            ha = new double[runs.Count];
            for (int i = 0; i < m2.Length; i++)
                ha[i] = m2[i] / 10000.0;
            return share;
        }

        private static void Coverage()
        {
            // CV-1 determinism: the same runs in another list order assign the same areas by id
            var runs = new List<PatrolCoverageRules.Run> { R(1, 0, 0, 8, 0.9f), R(2, 100, 0, 8, 0.5f), R(3, 0, 200, 8, 0.9f, 1f), R(4, 50, 50, 8, 0.2f) };
            var pats = new List<PatrolCoverageRules.Patrol> { P(10, 0, 0), P(11, 300, 0) };
            double a = Assign(runs, pats, out double[] ha, out bool[] _);
            var byId = new Dictionary<int, double>();
            for (int i = 0; i < runs.Count; i++)
                byId[runs[i].Id] = ha[i];
            var shuffled = new List<PatrolCoverageRules.Run> { runs[3], runs[1], runs[0], runs[2] };
            var pats2 = new List<PatrolCoverageRules.Patrol> { pats[1], pats[0] };
            double b = Assign(shuffled, pats2, out double[] ha2, out bool[] _);
            bool same = a == b;
            for (int i = 0; i < shuffled.Count; i++)
                same &= byId[shuffled[i].Id] == ha2[i];
            Check(same, "CV-1", "list order changed the assignment");
            Check(Near(a, 24.0 / 32.0, 1e-9), "CV-1", "share " + a + " != 24/32 (two huts, 32 ha)");
            // run 3 (T .9, exposure 1) goes first, then run 1 (T .9), then run 2, then run 4 (T .2 last: gets nothing)
            Check(byId[3] == 8 && byId[1] == 8 && byId[2] == 8 && byId[4] == 0, "CV-1",
                  "order T desc, exposure desc: " + byId[1] + "/" + byId[2] + "/" + byId[3] + "/" + byId[4]);

            // CV-2 the 1 km radius, inclusive
            Check(Assign(new List<PatrolCoverageRules.Run> { R(1, 1000, 0, 5, 1f) }, new List<PatrolCoverageRules.Patrol> { P(9, 0, 0) }, out _, out bool[] c2) == 1.0 && c2[0],
                  "CV-2", "a top at 1000 m not covered");
            Check(Assign(new List<PatrolCoverageRules.Run> { R(1, 1000.5f, 0, 5, 1f) }, new List<PatrolCoverageRules.Patrol> { P(9, 0, 0) }, out _, out c2) == 0.0 && !c2[0],
                  "CV-2", "a top at 1000.5 m covered");

            // CV-3 capacity: a hut 12 ha, an HQ 24 ha
            Check(Near(Assign(new List<PatrolCoverageRules.Run> { R(1, 0, 0, 20, 1f) }, new List<PatrolCoverageRules.Patrol> { P(9, 0, 0) }, out ha, out bool[] c3), 0.6, 1e-9)
                  && ha[0] == 12 && c3[0], "CV-3", "hut on a 20 ha run: 12 ha, 60 %, covered");
            Check(Near(Assign(new List<PatrolCoverageRules.Run> { R(1, 0, 0, 30, 1f) }, new List<PatrolCoverageRules.Patrol> { P(9, 0, 0) }, out ha, out c3), 0.4, 1e-9)
                  && !c3[0], "CV-3", "hut on a 30 ha run: 40 %, not covered");
            Check(Near(Assign(new List<PatrolCoverageRules.Run> { R(1, 0, 0, 30, 1f) }, new List<PatrolCoverageRules.Patrol> { P(9, 0, 0, true) }, out ha, out c3), 0.8, 1e-9)
                  && c3[0], "CV-3", "HQ on a 30 ha run: 24 ha, 80 %, covered");

            // CV-4 fractional shares: one hut, two 10 ha runs: 10 + 2
            Assign(new List<PatrolCoverageRules.Run> { R(1, 0, 0, 10, 0.9f), R(2, 0, 0, 10, 0.5f) }, new List<PatrolCoverageRules.Patrol> { P(9, 0, 0) }, out ha, out bool[] c4);
            Check(ha[0] == 10 && Near(ha[1], 2, 1e-9) && c4[0] && !c4[1], "CV-4", "fractional: " + ha[0] + " / " + ha[1]);
            Check(PatrolCoverageRules.Assign(new List<PatrolCoverageRules.Run>(), new List<PatrolCoverageRules.Patrol>(), new double[0], new bool[0]) == 1.0,
                  "CV-4", "no need != 1");
            Check(Assign(new List<PatrolCoverageRules.Run> { R(1, 0, 0, 10, 1f) }, new List<PatrolCoverageRules.Patrol>(), out _, out _) == 0.0, "CV-4", "no patrol != 0");

            // CV-5 ties: runs by id; equidistant huts by id (hut 4 first: run B, only in hut 4's radius, gets its 2 ha left)
            Assign(new List<PatrolCoverageRules.Run> { R(7, 0, 0, 10, 0.5f), R(3, 0, 0, 10, 0.5f) }, new List<PatrolCoverageRules.Patrol> { P(9, 0, 0) }, out ha, out _);
            Check(ha[1] == 10 && Near(ha[0], 2, 1e-9), "CV-5", "equal runs not by id: id7 " + ha[0] + " id3 " + ha[1]);
            Assign(new List<PatrolCoverageRules.Run> { R(1, 0, 0, 10, 0.9f), R(2, -1400, 0, 10, 0.5f) },
                   new List<PatrolCoverageRules.Patrol> { P(9, 500, 0), P(4, -500, 0) }, out ha, out _);
            Check(ha[0] == 10 && Near(ha[1], 2, 1e-9), "CV-5", "equidistant huts not by id: run B " + ha[1] + " != 2");

            // CV-6 Corwen-sized: about 22 ha in four runs with a hut and an HQ: 100 %; 60 ha with two huts: 40 %
            var corwen = new List<PatrolCoverageRules.Run> { R(1, 0, 0, 7, 0.97f), R(2, 200, 0, 6, 0.57f), R(3, 0, 300, 5, 0.23f), R(4, 300, 300, 4, 0.13f) };
            double cs = Assign(corwen, new List<PatrolCoverageRules.Patrol> { P(20, 100, 100), P(21, 400, 0, true) }, out _, out bool[] c6);
            Check(PatrolCoverageRules.Pct(cs) == 100 && c6[0] && c6[1] && c6[2] && c6[3], "CV-6", "Corwen 22 ha, hut + HQ: " + PatrolCoverageRules.Pct(cs) + " % != 100");
            var big = new List<PatrolCoverageRules.Run> { R(1, 0, 0, 20, 0.9f), R(2, 100, 0, 20, 0.6f), R(3, 0, 100, 20, 0.3f) };
            double bs = Assign(big, new List<PatrolCoverageRules.Patrol> { P(20, 0, 0), P(21, 50, 0) }, out ha, out bool[] c6b);
            Check(PatrolCoverageRules.Pct(bs) == 40 && c6b[0] && !c6b[1] && !c6b[2] && Near(ha[1], 4, 1e-9), "CV-6",
                  "60 ha, two huts: " + PatrolCoverageRules.Pct(bs) + " % != 40 (20 + 4 + 0)");
            Check(PatrolCoverageRules.Pct(0.005) == 1 && PatrolCoverageRules.Pct(0.004) == 0 && PatrolCoverageRules.Pct(2.0) == 100, "CV-6", "Pct rounding");
        }

        // ------------------------------------------------------------------------------------------------------------------------ HZ-OFF

        private static void HazardsOff()
        {
            int[] flags = { 0, 1, HazardRules.FlagPlayerClosed, 3, 4, 0x7FFF, ~HazardRules.FlagPlayerClosed };
            HazardReason[] reasons = { HazardReason.None, HazardReason.Control, HazardReason.Danger, HazardReason.Debris };
            bool off = true, on = true;
            foreach (int f in flags)
            {
                bool playerOpen = (f & HazardRules.FlagPlayerClosed) == 0;
                foreach (HazardReason r in reasons)
                {
                    off &= HazardRules.TakesSkiers(f, false, r) == playerOpen;
                    on &= HazardRules.TakesSkiers(f, true, r) == (playerOpen && r == HazardReason.None);
                }
            }
            Check(off, "HZ-OFF", "hazards off differs from the player's open state");
            Check(on, "HZ-OFF", "hazards on: a reason does not close, or None closes");
            Check(HazardRules.FlagPlayerClosed == 2 && HazardRules.TrailKindGroomed == 1 && HazardRules.TrailKindNatural == 2 && HazardRules.TrailKindBowl == 4,
                  "HZ-OFF", "TrailRules mirrors moved (saved values; LiftBatch LD-H checks them against TrailRules)");
        }

        // ------------------------------------------------------------------------------------------------------------------------ DB

        private static void Destroyed()
        {
            Check(DestroyedRules.LiftPowerOf(LiftPower.Unknown, true, false) == LiftPower.NoPower &&
                  DestroyedRules.LiftPowerOf(LiftPower.Powered, false, true) == LiftPower.NoPower, "DB-1", "a destroyed station does not read NoPower");
            Check(DestroyedRules.LiftPowerOf(LiftPower.Unknown, false, false) == LiftPower.Unknown &&
                  DestroyedRules.LiftPowerOf(LiftPower.Powered, false, false) == LiftPower.Powered, "DB-1", "standing stations changed the read");
            Check(HazardRules.IsClosedForRiders(false, false, true, false) && HazardRules.IsClosedForRiders(false, false, false, true) &&
                  !HazardRules.IsClosedForRiders(false, false, false, false), "DB-2", "a destroyed station does not close the lift for riders");
            Check(DestroyedRules.Stands(true, false) && !DestroyedRules.Stands(true, true) && !DestroyedRules.Stands(false, false), "DB-3", "Stands");
            Check(DestroyedRules.Active(true, true, false) && !DestroyedRules.Active(true, true, true) && !DestroyedRules.Active(true, false, false)
                  && !DestroyedRules.Active(false, true, false), "DB-4", "Active");
            Check(DestroyedRules.LunchEligible(true, false) && !DestroyedRules.LunchEligible(true, true) && !DestroyedRules.LunchEligible(false, false),
                  "DB-5", "LunchEligible");
            Check(DestroyedRules.VenueOff(true, false) && DestroyedRules.VenueOff(false, true) && !DestroyedRules.VenueOff(false, false), "DB-6", "VenueOff");
        }

        // Every reader of our buildings and lifts keeps its rule call (T354A-REPORT, the destroyed-building reader table).
        private static readonly (string File, string Call, int Min)[] s_Readers =
        {
            ("LiftCensusSystem.cs", "DestroyedRules.LiftPowerOf(", 1),
            ("SkiRiderSystem.Day.cs", "HazardRules.IsClosedForRiders(", 1),
            ("SkiRiderSystem.Day.cs", "LodgeStands(", 2),
            ("SkiRiderSystem.cs", "DestroyedRules.Stands(", 1),
            ("SkiRiderSystem.cs", "IsLiftClosedForRiders(", 1),
            ("SkiRiderSystem.Lunch.cs", "LodgeStands(", 1),
            ("SkiRiderSystem.Carriers.cs", "LodgeStands(", 1),
            ("SkiDaySystem.cs", "DestroyedRules.LunchEligible(", 1),
            ("SkiDaySystem.cs", "IsLiftClosedForRiders(", 1),
            ("SkiDaySystem.Jobs.cs", "DestroyedRules.VenueOff(", 1),
            ("SkiResortAttractivenessSystem.cs", "DestroyedRules.Active(", 1),
            ("SkiResortAttractivenessSystem.cs", "SkiHazardSystem.ClosesForScore(", 1),
            ("MountainJobsSystem.cs", "DestroyedRules.Stands(", 1),
            ("OffSeasonStaffSystem.cs", "DestroyedRules.Stands(", 1),
            ("ChairPinSystem.cs", "IsLiftClosedForRiders(", 1),
            ("TramShuttleSystem.cs", "IsLiftClosedForRiders(", 1),
            ("TrailSignSystem.Junctions.cs", "IsLiftClosedForRiders(", 1),
            ("TrailRunSource.cs", "HazardRules.TakesSkiers(", 1),
            ("SkiCarrierSystem.Graph.cs", "HazardRules.TopBlocksBoarding(", 1),
            ("SkiRunCatalogSystem.cs", "SkiHazardSystem.Version", 1),
        };

        // IsPlayerClosed means "the player pressed Close": only the hub's button state and the predicate itself may read it.
        private static readonly string[] s_PlayerClosedAllowed = { "SkiRiderSystem.Day.cs", "SkiResortHubUISystem.Riders.cs" };

        private static void ReaderSources()
        {
            if (!Check(Directory.Exists(SystemsDir), "DB-SRC", "no " + SystemsDir + " (run from the repo root)"))
                return;
            foreach ((string file, string call, int min) in s_Readers)
            {
                string path = Path.Combine(SystemsDir, file);
                if (!Check(File.Exists(path), "DB-SRC", "missing " + path))
                    continue;
                int n = Count(File.ReadAllText(path), call);
                Check(n >= min, "DB-SRC", file + " calls " + call + " " + n + " times (< " + min + ")");
            }
            foreach (string path in Directory.GetFiles(SystemsDir, "*.cs", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(path);
                if (Array.IndexOf(s_PlayerClosedAllowed, name) >= 0)
                    continue;
                Check(Count(File.ReadAllText(path), "IsPlayerClosed(") == 0, "DB-SRC",
                      name + " reads IsPlayerClosed: a boarding reader must call IsLiftClosedForRiders (destroyed stations, blocked tops)");
            }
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
