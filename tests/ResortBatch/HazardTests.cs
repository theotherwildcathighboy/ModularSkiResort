// Mountain hazards (1.1 T354a, docs/research/1.1/T354-DESIGN.md section 8): the pure danger, coverage, closure and destroyed-building
// rules. Where-tags `hazard/AV-n`, `hazard/CV-n`, `hazard/HZ-OFF`, `hazard/DB-n`, `hazard/DB-SRC`. Oracles are literal hand values.
//   AV-1..AV-11  AvalancheRules: terrain (Mt Corwen's steep trails), load, warm, danger and frequency, arm, the weather ring, hysteresis,
//                morning control (one rise closure a day), covered takeover and the load gap (a saved control survives one uncovered pass:
//                critique M1), uncovered, the danger scale.
//   AV-12        the season replay per fixture climate (tests/ResortBatch/fixtures/climate: the three vanilla climates sampled hourly, copied
//                from the round-2 snowpack appendix, and the r2c-g high top, Continental calibrated to the field log's 2,238 m top: critique
//                H1): INFO table lines (the tuning sheet of T354A-REPORT) and the owner's target as gates on all four: at frequency 100 an
//                uncovered trail of T 0.80 and above closes on at most 1 day (1 episode) a season; a patrolled one sees control on at most 2.
//   AV-13        StormScale, YearFresh, DangerOf (the snowy-climate scale) on hand values.
//   AV-14        r14: Corwen's field year (slot 8). ContinentalLakelandClimate is the vanilla Lakeland table from the 1.6.0 prefab dump;
//                CorwenFieldCalibratedClimate is it with precipitation x1.08 + 0.04 on every wet hour, the calibration that reproduces the
//                slot 8 "Hazard [replay]" line at the 821 m start zone (+290 m): year snowfall 13.6, scale 0.88, 47 snow-hours, T 1.0 closed on
//                days 0 and 10, T 0.8 on day 10. Pinned without the guard; with the r14 second-storm guard both close on 1 day. Both tables
//                are in AV-12's set as well.
//   AV-16        the experts' hold: the rules, Step with the area's danger, and how often a season holds an Experts-only trail (INFO
//                per fixture climate; at most 2 held days and 1 all-day closure).
//   AV-15        r15: the measured Corwen year (slot 9, fixtures/climate/CorwenMeasuredClimate.csv): storms 5.2 / 5.0 at scale 0.88; the
//                r14 ratio guard (0.81) closes 2 days, the r15 cap (the second storm scaled to SecondStormFresh = CloseFresh - 0.01)
//                closes 1 day at T 1.0, at most 1 at T 0.8, 0 days on a patrolled trail. INFO: the cap sweep over every fixture climate.
//   CV-1..CV-7   PatrolCoverageRules: determinism, the 1 km radius, capacity, fractional shares, ties, Corwen-sized areas, the stable
//                tie-break across a load (critique M6).
//   HZ-OFF       "Mountain hazards" off reads the player's Close only, for every flag and reason.
//   HZ-GATE      HazardRules.ReadyToPass (critique M1) and the boarding / loop inputs (critique M4).
//   HZ-SEASON    the score, the off-season, the staff and the billing never read a hazard (critique M3): a source gate.
//   HZ-MONEY     r15: the hazard files never reach the feature editor or the money API (a hazard close never charges): a source gate.
//   DB-1..DB-6   DestroyedRules. DB-SRC: every reader of our buildings still calls its rule (a source gate, so a refactor cannot drop one).
// Not covered headless: SkiHazardSystem (ECS), the readers' ECS side (test slot 8 in T354A-REPORT).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;
using static ResortBatch.Tolerance;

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
            StormScale();
            CorwenFieldYear();
            CorwenMeasuredYear();
            ExpertsHold();
            DisplayFloor();
            Perf();
            Coverage();
            HazardsOff();
            Gate();
            SeasonSources();
            Destroyed();
            ReaderSources();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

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
            // day 10: 04:00 H 0.6 (no decision before 05:00), 05:00 H 0.6 -> control until 09:00 + (1 + 1.2) h = 11:12
            uint day = At(240.0);
            HazardState s = Fresh();
            s = AvalancheRules.Step(s, 0.6, double.NaN, true, day + At(4), 4.0, 10);
            Check(s.DayKey == int.MinValue && s.UntilFrame == 0, "AV-8", "decided before 05:00");
            s = AvalancheRules.Step(s, 0.6, 0.6, true, day + At(5), 5.0, 10);
            Check(s.DayKey == 10 && (s.Flags & AvalancheRules.FlagControlToday) != 0, "AV-8", "no control decision at 05:00 with H 0.6");
            Check(Near(AvalancheRules.ControlOpenHour(0.6), 11.2, 1e-9), "AV-8", "ControlOpenHour(0.6) != 11.2");
            Check(AvalancheRules.ReasonOf(s, day + At(11.0)) == HazardReason.Control, "AV-8", "not closed at 11:00");
            Check(AvalancheRules.ReasonOf(s, day + At(11.25)) == HazardReason.None, "AV-8", "still closed at 11:15");
            Check((s.Flags & AvalancheRules.FlagRiskClosed) == 0, "AV-8", "covered trail risk-closed");
            // no re-decision the same day: 06:00 at H 0.9 keeps 11:12
            int until = s.UntilFrame;
            s = AvalancheRules.Step(s, 0.9, 0.6, true, day + At(6), 6.0, 10);
            Check(s.UntilFrame == until, "AV-8", "re-decided the same day");
            // the until expires at the first pass after it
            s = AvalancheRules.Step(s, 0.9, 0.9, true, day + At(12), 12.0, 10);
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
            // one rise closure a day (critique L4): after the 14:00 rise, H falls under 0.30 and crosses it again at 17:00: no second closure
            s = AvalancheRules.Step(s, 0.2, 0.45, true, t14 + At(2), 16.0, 11);
            s = AvalancheRules.Step(s, 0.35, 0.2, true, t14 + At(3), 17.0, 11);
            Check((s.Flags & AvalancheRules.FlagRiseToday) != 0 && AvalancheRules.ReasonOf(s, t14 + At(3)) == HazardReason.None, "AV-8",
                  "a second rise the same day closed again");
            // the next morning clears the rise flag
            s = AvalancheRules.Step(s, 0.1, 0.35, true, day + At(53), 5.0, 12);
            Check((s.Flags & AvalancheRules.FlagRiseToday) == 0 && s.DayKey == 12, "AV-8", "the morning decision kept the rise flag");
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
            // critique M1: a saved control closure, then one pass that reads uncovered (the load gap, H under 0.50), then covered again:
            // the until frame and the control flag are untouched
            uint day = At(600.0);
            HazardState c = Fresh();
            c = AvalancheRules.Step(c, 0.6, double.NaN, true, day + At(5), 5.0, 25);
            int until = c.UntilFrame;
            Check(until != 0, "AV-9", "setup: no control");
            c = AvalancheRules.Step(c, 0.45, double.NaN, false, day + At(6), 6.0, 25);
            Check(c.UntilFrame == until && AvalancheRules.ReasonOf(c, day + At(6)) == HazardReason.Control, "AV-9",
                  "one uncovered pass wiped the saved control time");
            c = AvalancheRules.Step(c, 0.45, 0.45, true, day + At(7), 7.0, 25);
            Check(c.UntilFrame == until && (c.Flags & AvalancheRules.FlagControlToday) != 0 && (c.Flags & AvalancheRules.FlagRiskClosed) == 0,
                  "AV-9", "covered again changed the control closure");
        }

        private static void Uncovered()
        {
            uint day = At(240.0);
            HazardState s = Fresh();
            s = AvalancheRules.Step(s, 0.6, double.NaN, true, day + At(5), 5.0, 10);
            Check(s.UntilFrame != 0, "AV-10", "setup: no control");
            s = AvalancheRules.Step(s, 0.4, 0.6, false, day + At(6), 6.0, 10);
            Check(s.UntilFrame != 0 && (s.Flags & AvalancheRules.FlagRiskClosed) == 0 && AvalancheRules.ReasonOf(s, day + At(6)) == HazardReason.Control,
                  "AV-10", "losing the patrol at H 0.4 ended the control closure early (or risk-closed under 0.50)");
            Check(AvalancheRules.ReasonOf(s, day + At(11.25)) == HazardReason.None, "AV-10", "the control closure outlived its time");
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

        // The three vanilla climates and the r2c-g high top (Continental, precipitation x1.60, air -3.00 C: the field log's 46 powder hours
        // exactly, 61 snow-hours at +1642 m; scratch calib.cjs, T354A-REPORT "Critique fixes" H1). Heights above the climate's base.
        private static readonly (string Name, float[] Heights)[] s_Climates =
        {
            ("ContinentalMountainVillageClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("PolarTwinMountainClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("TemperateRiverDeltaClimate", new[] { 0f, 500f, 1000f, 1500f, 2000f }),
            ("R2cgHighTopCalibratedClimate", new[] { 1000f, 1400f, 1642f, 2000f }),
            ("ContinentalLakelandClimate", new[] { 0f, 290f, 500f, 1000f, 1500f, 2000f }),   // r14: Corwen's climate (raw 1.6.0 dump)
            ("CorwenFieldCalibratedClimate", new[] { 0f, 290f, 500f, 1000f }),               // r14: the slot 8 field year (AV-14)
            ("CorwenMeasuredClimate", new[] { 0f, 290f, 500f, 1000f }),                      // r15: the game's own Corwen year (slot 9, AV-15)
        };
        private static readonly float[] s_TargetBands = { 0.80f, 0.9667f, 1.0f };   // T >= 0.80: the owner's target band (Steep Gullies 0.9667)

        private static AvalancheRules.ReplayResult Replay(float[] tempC, float[] precip, float above, float t, int f, bool covered) =>
            AvalancheRules.ReplaySeason(tempC, precip, above, 0f, 0.01f, 0f, t, f, covered);

        private static void SeasonReplay()
        {
            foreach ((string name, float[] heights) in s_Climates)
            {
                string path = Path.Combine(ClimateDir, name + ".csv");
                if (!Check(File.Exists(path), "AV-12", "fixture missing: " + path))
                    continue;
                ReadClimate(path, out float[] tempC, out float[] precip);
                if (!Check(tempC.Length == 288, "AV-12", name + ": " + tempC.Length + " rows != 288 (12 days x 24 h)"))
                    continue;
                foreach (float above in heights)
                {
                    foreach (float t in s_TargetBands)
                    {
                        AvalancheRules.ReplayResult open = Replay(tempC, precip, above, t, 100, false);
                        AvalancheRules.ReplayResult open200 = Replay(tempC, precip, above, t, 200, false);
                        AvalancheRules.ReplayResult patrol = Replay(tempC, precip, above, t, 100, true);
                        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                            "INFO  hazard/AV-12 {0,-30} +{1,4} m T {2:0.00} yearFresh {3,5:0.0} scale {4:0.00} snowH {5,3} maxFresh {6,5:0.00} maxH {7:0.00} | uncovered F100 closed {8} ({9}) {10} ep {11:0.0} lift h | F200 closed {12} ({13}) | patrol F100 control {14} ({15}) {16:0.0} lift h",
                            name, above, t, open.YearFresh, open.StormScale, open.SnowHours, open.MaxFresh, open.MaxH, open.ClosedDays,
                            open.ClosedDayList, open.Episodes, open.ClosedLiftHours, open200.ClosedDays, open200.ClosedDayList, patrol.ControlDays,
                            patrol.ControlDayList, patrol.ControlLiftHours));
                        string at = name + " +" + above + " m T " + t.ToString("0.00", CultureInfo.InvariantCulture);
                        Check(open.ClosedDays <= 1 && open.Episodes <= 1, "AV-12", at + ": uncovered trail closed on " + open.ClosedDays + " days, " +
                              open.Episodes + " episodes at F100 (target <= 1)");
                        Check(patrol.ControlDays <= 2, "AV-12", at + ": patrolled trail controlled on " + patrol.ControlDays + " days (target <= 2)");
                        Check(patrol.ClosedDays == 0, "AV-12", at + ": a patrolled trail risk-closed");
                        Check(open200.ClosedDays >= open.ClosedDays && open200.MaxH >= open.MaxH, "AV-12", at + ": F200 below F100");
                    }
                }
            }
            // The scale is engaged where it must be: the r2c-g top snows more than the reference, the vanilla Continental +1500 m does not
            string hi = Path.Combine(ClimateDir, "R2cgHighTopCalibratedClimate.csv"), co = Path.Combine(ClimateDir, "ContinentalMountainVillageClimate.csv");
            if (File.Exists(hi) && File.Exists(co))
            {
                ReadClimate(hi, out float[] ht, out float[] hp);
                ReadClimate(co, out float[] ct, out float[] cp);
                AvalancheRules.ReplayResult r2 = Replay(ht, hp, 1642f, 1f, 100, false), c15 = Replay(ct, cp, 1500f, 1f, 100, false);
                Check(r2.StormScale < 1.0 && r2.StormScale > 0.0, "AV-12", "r2c-g +1642 m: storm scale " + r2.StormScale + " not below 1");
                Check(c15.StormScale == 1.0, "AV-12", "Continental +1500 m: storm scale " + c15.StormScale + " != 1 (the vanilla rule moved)");
                // the biggest storm still risk-closes it (an episode, at night on this table: 0 lift hours), so the scale does not erase danger
                Check(r2.Episodes >= 1 && r2.MaxH >= AvalancheRules.CloseAt, "AV-12", "r2c-g +1642 m T 1: its biggest storm closes nothing (the scale overshoots)");
            }
        }

        private static void StormScale()
        {
            Check(AvalancheRules.StormScale(6.0) == 1.0 && AvalancheRules.StormScale(12.0) == 1.0, "AV-13", "at or below the reference != 1");
            Check(Near(AvalancheRules.StormScale(24.0), 0.5, 1e-12), "AV-13", "year fresh 24 != 0.5");
            Check(AvalancheRules.StormScale(double.NaN) == 1.0 && AvalancheRules.StormScale(0.0) == 1.0 && AvalancheRules.StormScale(-3.0) == 1.0,
                  "AV-13", "NaN / 0 / negative != 1");
            Check(Near(AvalancheRules.DangerOf(1f, 6.0, 0, 0.5, 100), 0.25, 1e-9), "AV-13", "fresh 6 at scale 0.5 != LoadTerm(3) = 0.25");
            Check(Near(AvalancheRules.DangerOf(1f, 6.0, 8, 1.0, 100), 1.0, 1e-9) &&
                  Near(AvalancheRules.DangerOf(1f, 6.0, 8, 0.0, 100), 1.0, 1e-9) && Near(AvalancheRules.DangerOf(1f, 6.0, 8, double.NaN, 100), 1.0, 1e-9),
                  "AV-13", "scale 1 / 0 / NaN does not read as 1");
            Check(Near(AvalancheRules.DangerOf(1f, 3.0, 8, 0.5, 100), 0.0, 1e-9), "AV-13", "fresh 3 at scale 0.5 (1.5: under the 2.0 warm floor) != 0");
            // YearFresh: snow hours only (precip >= SnowPrecipMin and air at the start zone at or below freezing), the whole table
            float[] p = { 1f, 0.05f, 2f, 3f }, a = { -5f, -5f, 5f, 5f };
            Check(Near(AvalancheRules.YearFresh(p, a, 0f, 0f, 0.01f, 0f), 1.0, 1e-6), "AV-13", "YearFresh at 0 m != 1");
            Check(Near(AvalancheRules.YearFresh(p, a, 600f, 0f, 0.01f, 0f), 6.0, 1e-6), "AV-13", "YearFresh at 600 m (all four below 0 C) != 6");
            Check(AvalancheRules.YearFresh(null, a, 0f, 0f, 0.01f, 0f) == 0.0 && AvalancheRules.YearFresh(p, new float[2], 0f, 0f, 0.01f, 0f) == 0.0,
                  "AV-13", "no table != 0");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-14

        /// <summary>Corwen's start zone: 821 m on a climate base of 530.75 m (the slot 8 replay line).</summary>
        private const float CorwenAbove = 821f - 530.7532f;

        private static void CorwenFieldYear()
        {
            const string W = "AV-14";
            string cal = Path.Combine(ClimateDir, "CorwenFieldCalibratedClimate.csv"), raw = Path.Combine(ClimateDir, "ContinentalLakelandClimate.csv");
            if (!Check(File.Exists(cal) && File.Exists(raw), W, "fixture missing: " + cal + " or " + raw))
                return;
            ReadClimate(cal, out float[] t, out float[] p);
            // slot 8, as the game logged it (no guard): the pin of the calibration
            AvalancheRules.ReplayResult u10 = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, false, secondStormGuard: false);
            AvalancheRules.ReplayResult u08 = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 0.8f, 100, false, secondStormGuard: false);
            Check(Math.Abs(u10.YearFresh - 13.6) < 0.1, W, $"field year snowfall {u10.YearFresh:F2}, slot 8 logged 13.6");
            Check(Math.Abs(u10.StormScale - 0.88) < 0.006, W, $"field year scale {u10.StormScale:F3}, slot 8 logged 0.88");
            Check(u10.SnowHours == 47, W, $"field year snow-hours {u10.SnowHours}, slot 8 logged 47");
            Check(u10.ClosedDayList == "0 10" && u10.Episodes == 2, W, $"T 1.0 unguarded closed days {u10.ClosedDayList} ({u10.Episodes} ep), slot 8: 0 10");
            Check(u08.ClosedDayList == "10", W, $"T 0.8 unguarded closed days {u08.ClosedDayList}, slot 8: 10");
            Check(Math.Abs(u10.Peak1 - 5.59) < 0.05 && Math.Abs(u10.Peak2 - 4.57) < 0.05, W, $"storm peaks {u10.Peak1:F2} / {u10.Peak2:F2}, want 5.59 / 4.57");
            // r14: the second-storm guard brings it to the target, and the biggest storm still closes
            AvalancheRules.ReplayResult g10 = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, false);
            AvalancheRules.ReplayResult g08 = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 0.8f, 100, false);
            Check(g10.StormScale <= g10.YearScale && g10.Peak2 * g10.StormScale <= AvalancheRules.SecondStormFresh + 1e-9, W,
                  $"guarded scale {g10.StormScale:F3}: the next storm scales to {g10.Peak2 * g10.StormScale:F3}, over the cap");
            Check(g10.ClosedDays == 1 && g10.Episodes == 1 && g10.ClosedDayList == "10", W, $"T 1.0 guarded closed {g10.ClosedDayList} ({g10.Episodes} ep), want day 10 once");
            Check(g08.ClosedDays == 1 && g08.ClosedDayList == "10", W, $"T 0.8 guarded closed {g08.ClosedDayList}, want day 10");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  hazard/AV-14 Corwen field year +{0:0} m: yearFresh {1:0.00} year scale {2:0.000} peaks {3:0.00} / {4:0.00} -> scale {5:0.000}; " +
                "T 1.0 closed {6} ({7}) unguarded, {8} ({9}) guarded; T 0.8 {10} unguarded, {11} guarded",
                CorwenAbove, u10.YearFresh, u10.YearScale, u10.Peak1, u10.Peak2, g10.StormScale, u10.ClosedDays, u10.ClosedDayList, g10.ClosedDays,
                g10.ClosedDayList, u08.ClosedDayList, g08.ClosedDayList));
            // the raw 1.6.0 dump at the same zone snows less than the game logged (the gap: report R14-HAZPERF, unverified cause)
            ReadClimate(raw, out float[] rt, out float[] rp);
            AvalancheRules.ReplayResult r = AvalancheRules.ReplaySeason(rt, rp, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, false);
            Check(r.YearFresh < 11.0 && r.ClosedDays <= 1, W, $"raw Lakeland +290 m: yearFresh {r.YearFresh:F2}, closed {r.ClosedDays}");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  hazard/AV-14 raw Lakeland (1.6.0 dump) +{0:0} m: yearFresh {1:0.00} snowH {2}",
                CorwenAbove, r.YearFresh, r.SnowHours));
            // the guard on hand values: no second storm, a small one, a big one
            Check(AvalancheRules.GuardSecondStorm(0.9, 9.0, 0.0) == 0.9 && AvalancheRules.GuardSecondStorm(0.9, 9.0, AvalancheRules.SecondStormFresh) == 0.9, W,
                  "a second storm at or under the cap moved the scale");
            Check(Near(AvalancheRules.GuardSecondStorm(1.0, 9.0, 7.6), AvalancheRules.SecondStormFresh / 7.6, 1e-12) &&
                  AvalancheRules.GuardSecondStorm(0.3, 9.0, 7.6) == 0.3, W, "the guard is not min(scale, cap / next)");
            // r15 (slot 9 FAIL 2): no ratio pair. The slot 9 storms 5.2 / 5.0: the next scales to the cap (under the closing fresh), the
            // biggest stays over it. Two equal storms: neither closes (the r14 floor closed both).
            double s9 = AvalancheRules.GuardSecondStorm(0.88, 5.2, 5.0);
            Check(Near(s9, AvalancheRules.SecondStormFresh / 5.0, 1e-12) && 5.0 * s9 < AvalancheRules.CloseFresh && 5.2 * s9 >= AvalancheRules.CloseFresh, W,
                  $"storms 5.2 / 5.0 at year scale 0.88: scale {s9:F4} gives {5.2 * s9:F3} / {5.0 * s9:F3}, want the biggest at or over 4.0 and the next under");
            double eq = AvalancheRules.GuardSecondStorm(1.0, 7.6, 7.6);
            Check(7.6 * eq < AvalancheRules.CloseFresh, W, "two equal storms: the guard let them close");
            Check(Near(AvalancheRules.CloseFresh, 4.0, 1e-12) && Near(AvalancheRules.SecondStormFresh, 3.99, 1e-12), W,
                  "CloseFresh != 4.0 or SecondStormFresh != 4.0 - 0.01");            Check(AvalancheRules.StormsPerTable(288) == 1 && AvalancheRules.StormsPerTable(576) == 2 && AvalancheRules.StormsPerTable(24) == 1 &&
                  AvalancheRules.StormsPerTable(0) == 1, W, "StormsPerTable: one storm per 288 h, at least one");
            // StormPeaks on a hand table: 96 h, one wet hour at 0 (1.0) and one at 50 (2.0), both snow: peak 2.0 at hour 50, then 1.0
            var hp = new float[96];
            var ha = new float[96];
            for (int i = 0; i < 96; i++)
                ha[i] = -5f;
            hp[0] = 1f;
            hp[50] = 2f;
            AvalancheRules.StormPeaks(hp, ha, 0f, 0f, 0.01f, 0f, out double k1, out int k1h, out double k2);
            Check(Near(k1, 2.0, 1e-6) && k1h == 50 && Near(k2, 1.0, 1e-6), W, $"StormPeaks hand table: {k1} at {k1h}, {k2}");
            AvalancheRules.StormPeaks(hp, ha, 0f, 0f, 0.01f, 0f, 2, out _, out _, out double k3);
            Check(k3 == 0.0, W, $"StormPeaks with two storms allowed on a two-storm table: the next is {k3}, want 0");
        }

        // ------------------------------------------------------------------------------------------------------------------------ AV-15

        /// <summary>r15 (test slot 9 FAIL 2): the game's own Corwen year (`hazard {action: "climate"}` in slot 9, the fixture
        /// CorwenMeasuredClimate). The slot logged year scale 0.88, storms 5.2 and 5.0, storm scale 0.81 with the r14 guard and T 1.0
        /// uncovered closed on days 0 and 10. Pinned: the unguarded and r14 numbers as logged, then the r15 guard closes 1 day. A cap sweep
        /// (INFO) shows the margin against every AV-12 climate.</summary>
        private static void CorwenMeasuredYear()
        {
            const string W = "AV-15";
            string path = Path.Combine(ClimateDir, "CorwenMeasuredClimate.csv");
            if (!Check(File.Exists(path), W, "fixture missing: " + path))
                return;
            ReadClimate(path, out float[] t, out float[] p);
            AvalancheRules.ReplayResult u10 = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, false, secondStormGuard: false);
            Check(Math.Abs(u10.YearScale - 0.88) < 0.006, W, $"measured year scale {u10.YearScale:F3}, slot 9 logged 0.88");
            Check(Math.Abs(u10.Peak1 - 5.2) < 0.05 && Math.Abs(u10.Peak2 - 5.0) < 0.05, W, $"storm peaks {u10.Peak1:F2} / {u10.Peak2:F2}, slot 9 logged 5.2 / 5.0");
            // the r14 ratio pair, as slot 9 logged it (the cause, proven): max(3.8 / next, 4.2 / biggest) closed both storms
            double r14 = Math.Min(u10.YearScale, Math.Max(3.8 / u10.Peak2, 4.2 / u10.Peak1));
            AvalancheRules.ReplayResult o10 = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, false, secondStormCap: u10.Peak2 * r14);
            Check(Math.Abs(r14 - 0.81) < 0.006 && o10.ClosedDays == 2, W, $"r14 guard: scale {r14:F3} (slot 9: 0.81), T 1.0 closed {o10.ClosedDayList} (slot 9: 0 10)");
            // r15: the next storm capped under the closing fresh: 1 day, the biggest storm
            AvalancheRules.ReplayResult g10 = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, false);
            AvalancheRules.ReplayResult g08 = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 0.8f, 100, false);
            AvalancheRules.ReplayResult gp = AvalancheRules.ReplaySeason(t, p, CorwenAbove, 0f, 0.01f, 0f, 1.0f, 100, true);
            Check(g10.ClosedDays == 1 && g10.Episodes == 1, W, $"T 1.0 uncovered closed {g10.ClosedDayList} ({g10.Episodes} ep), want 1 day");
            Check(g08.ClosedDays <= 1, W, $"T 0.8 uncovered closed {g08.ClosedDayList}, want at most 1 day");
            Check(gp.ClosedDays == 0 && gp.ControlDays <= 2, W, $"T 1.0 patrolled: closed {gp.ClosedDays}, control {gp.ControlDays} days");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  hazard/AV-15 Corwen measured year +{0:0} m: yearFresh {1:0.00} year scale {2:0.000} peaks {3:0.00} / {4:0.00}; r14 scale {5:0.000} closed {6}; " +
                "r15 scale {7:0.000} (scaled {8:0.00} / {9:0.00}) T 1.0 closed {10} ({11:0.0} lift h), T 0.8 closed {12}, patrolled control {13} d",
                CorwenAbove, u10.YearFresh, u10.YearScale, u10.Peak1, u10.Peak2, r14, o10.ClosedDayList, g10.StormScale, g10.Peak1 * g10.StormScale,
                g10.Peak2 * g10.StormScale, g10.ClosedDayList, g10.ClosedLiftHours, g08.ClosedDayList, gp.ControlDays));
            // the cap sweep: T 1.0 uncovered closed days per climate and height at each cap (INFO); the shipped cap must meet AV-12 everywhere
            double[] caps = { 3.80, 3.90, 3.95, 3.98, 3.99, 4.00 };
            foreach ((string name, float[] heights) in s_Climates)
            {
                string fp = Path.Combine(ClimateDir, name + ".csv");
                if (!File.Exists(fp))
                    continue;
                ReadClimate(fp, out float[] ct, out float[] cp);
                foreach (float above in heights)
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (double cap in caps)
                    {
                        AvalancheRules.ReplayResult r = AvalancheRules.ReplaySeason(ct, cp, above, 0f, 0.01f, 0f, 1.0f, 100, false, secondStormCap: cap);
                        sb.Append(string.Format(CultureInfo.InvariantCulture, " | cap {0:0.00}: {1} d ({2})", cap, r.ClosedDays, r.ClosedDayList));
                    }
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  hazard/AV-15 sweep {0,-30} +{1,4} m T 1.00{2}", name, above, sb));
                }
            }
        }

        internal static void ReadClimate(string path, out float[] tempC, out float[] precip)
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

        // ------------------------------------------------------------------------------------------------------------------------ AV-16

        /// <summary>The experts' hold: a covered Experts-only trail opens after the rest on a Considerable day, stays closed on a High one,
        /// and opens with the rest otherwise; how often a season holds it (the area's danger at 05:00, a T 1.0 natural trail as the area's
        /// steepest, every fixture climate).</summary>
        private static void ExpertsHold()
        {
            Check(AvalancheRules.ExpertsHeld(true, 0.45) && !AvalancheRules.ExpertsHeld(true, 0.39) && !AvalancheRules.ExpertsHeld(false, 0.9),
                  "AV-16", "the hold needs an Experts-only trail and the area at Considerable (0.40) or above");
            Check(Near(AvalancheRules.MorningDanger(0.2, 0.45, true), 0.45, 1e-12) && Near(AvalancheRules.MorningDanger(0.2, 0.45, false), 0.2, 1e-12),
                  "AV-16", "the morning decision reads the area's danger for an Experts-only trail only");
            // 09:00 + (1 + 2 x 0.45) h + 2 h = 12:54; High: the night close; not held: the trail's own 09:00 + (1 + 0.7) h = 10:42
            Check(Near(AvalancheRules.MorningOpenHour(0.35, 0.45, true), 12.9, 1e-9) && Near(AvalancheRules.MorningOpenHour(0.35, 0.65, true), 21.0, 1e-9) &&
                  Near(AvalancheRules.MorningOpenHour(0.35, 0.45, false), 10.7, 1e-9), "AV-16", "open hours 12:54 (Considerable), 21:00 (High), 10:42 (no hold)");
            // A groomed steep trail at H 0.2 (under ControlAt) on a Considerable morning: held to 09:00 + 1.9 h + 2 h = 12:54; a Blue beside it
            // at the same H opens at 09:00 (no control)
            uint day = At(240.0);
            HazardState ex = AvalancheRules.Step(Fresh(), 0.2, 0.2, true, day + At(5), 5.0, 10, 0.45, true);
            HazardState blue = AvalancheRules.Step(Fresh(), 0.2, 0.2, true, day + At(5), 5.0, 10, 0.45, false);
            Check((ex.Flags & AvalancheRules.FlagControlToday) != 0 && AvalancheRules.ReasonOf(ex, day + At(12.8)) == HazardReason.Control &&
                  AvalancheRules.ReasonOf(ex, day + At(13.0)) == HazardReason.None, "AV-16", "the Experts-only trail opens at 12:54, not before");
            Check((blue.Flags & AvalancheRules.FlagControlToday) == 0 && blue.UntilFrame == 0, "AV-16", "the Blue opens with the lifts");
            HazardState high = AvalancheRules.Step(Fresh(), 0.3, 0.3, true, day + At(5), 5.0, 10, 0.7, true);
            Check(AvalancheRules.ReasonOf(high, day + At(16.5)) == HazardReason.Control && AvalancheRules.ReasonOf(high, day + At(21.1)) == HazardReason.None,
                  "AV-16", "High: closed through the lift day, open after 21:00 (the next morning decides again)");
            HazardState low = AvalancheRules.Step(Fresh(), 0.2, 0.2, true, day + At(5), 5.0, 10, 0.35, true);
            Check((low.Flags & AvalancheRules.FlagControlToday) == 0, "AV-16", "Moderate: the Experts-only trail opens with the rest");
            // The area reaches Considerable at 13:00 (the trail's own H stays 0.2): the Experts-only trail closes 2 h for control, once
            HazardState mid = AvalancheRules.Step(low, 0.2, 0.2, true, day + At(13), 13.0, 10, 0.45, true);
            HazardState mid2 = AvalancheRules.Step(mid, 0.2, 0.2, true, day + At(16), 16.0, 10, 0.5, true);
            Check((mid.Flags & AvalancheRules.FlagRiseToday) != 0 && AvalancheRules.ReasonOf(mid, day + At(14.9)) == HazardReason.Control &&
                  AvalancheRules.ReasonOf(mid, day + At(15.1)) == HazardReason.None && mid2.UntilFrame == 0, "AV-16",
                  "a mid-day Considerable closes the Experts-only trail 2 h for control, once a day");
            HazardState open = AvalancheRules.Step(Fresh(), 0.2, 0.2, false, day + At(5), 5.0, 10, 0.7, true);
            Check(open.UntilFrame == 0 && (open.Flags & AvalancheRules.FlagRiskClosed) == 0, "AV-16", "an uncovered trail follows its own danger");
            // How often: days whose 05:00 area danger is Considerable or above, and High or above (a T 1.0 natural trail, frequency 100)
            int worstC = 0, worstH = 0;
            foreach ((string name, float[] heights) in s_Climates)
            {
                string path = Path.Combine(ClimateDir, name + ".csv");
                if (!File.Exists(path))
                    continue;
                ReadClimate(path, out float[] tempC, out float[] precip);
                foreach (float above in heights)
                {
                    double scale = AvalancheRules.StormScaleAt(precip, tempC, above, 0f, 0.01f, 0f, out _, out _, out _, out _);
                    int cons = 0, hi = 0;
                    for (int d = 0; d < tempC.Length / 24; d++)
                    {
                        AvalancheRules.Weather(precip, tempC, d * 24 + 5, AvalancheRules.RingHours, above, 0f, 0.01f, 0f, out double fresh, out int warm);
                        double h = AvalancheRules.DangerOf(1f, fresh, warm, scale, 100);
                        if (AvalancheRules.LevelOf(h) >= DangerLevel.Considerable)
                            cons++;
                        if (AvalancheRules.LevelOf(h) >= DangerLevel.High)
                            hi++;
                    }
                    worstC = Math.Max(worstC, cons);
                    worstH = Math.Max(worstH, hi);
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "INFO  hazard/AV-16 {0,-30} +{1,4} m: Experts-only held {2} day(s), closed all day {3} day(s) a season", name, above, cons, hi));
                }
            }
            Check(worstC <= 2 && worstH <= 1, "AV-16", $"the hold stays rare: at most {worstC} held day(s) and {worstH} all-day closure(s) a season (want <= 2 and <= 1)");
        }

        /// <summary>The displayed area word is at least Considerable / High / Extreme at 30 / 60 / 100 cm of settled new snow.</summary>
        private static void DisplayFloor()
        {
            const string W = "AV-17";
            Check(AvalancheRules.DisplayLevel(0, 29) == 0 && AvalancheRules.DisplayLevel(0, 30) == (int)DangerLevel.Considerable
                  && AvalancheRules.DisplayLevel(0, 59) == (int)DangerLevel.Considerable && AvalancheRules.DisplayLevel(0, 60) == (int)DangerLevel.High
                  && AvalancheRules.DisplayLevel(1, 99) == (int)DangerLevel.High && AvalancheRules.DisplayLevel(0, 100) == (int)DangerLevel.Extreme, W,
                "the floor steps at 30 / 60 / 100 cm");
            Check(AvalancheRules.DisplayLevel(4, 40) == 4 && AvalancheRules.DisplayLevel(3, 30) == 3, W, "the floor never lowers the model's word");
            Check(AvalancheRules.DisplayLevel(-1, 160) == -1 && AvalancheRules.DisplayLevel(2, -1) == 2 && AvalancheRules.DisplayLevel(1, 0) == 1, W,
                "no avalanche terrain (-1) stays unread; an unmeasured snow report changes nothing");
            Check(AvalancheRules.PickTestTrail(new[] { 0.4f, 0.9f, 0.9f, 1.0f }, new[] { true, true, true, false }) == 1
                  && AvalancheRules.PickTestTrail(new[] { 0.4f, 0f }, new[] { false, true }) == -1
                  && AvalancheRules.PickTestTrail(new float[0], new bool[0]) == -1, W,
                "the developer button's trail: the steepest eligible one, the first of equals, none when nothing is open with a start zone");
        }

        /// <summary>Report only: the rules' share of one hourly pass (Weather + Danger + Step) over 200 trails on this host. The game's
        /// number is the "Hazard [cost]" line (design section 8: pass max under 0.2 ms at 8x).</summary>
        private static void Perf()
        {
            string path = Path.Combine(ClimateDir, s_Climates[1].Name + ".csv");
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
                    double h = AvalancheRules.DangerOf(0.3f + 0.003f * i, fresh, warm, 0.8, 100);
                    st[i] = AvalancheRules.Step(st[i], h, double.NaN, (i & 1) == 0, now, hr % 24, hr / 24);
                }
                times.Add((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
            times.Sort();
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  hazard/PERF rules of one pass over {0} trails: p50 {1:0.000} ms, max {2:0.000} ms ({3} passes, host)",
                                            trails, times[times.Count / 2], times[times.Count - 1], passes));
        }

        // ---------------------------------------------------------------------------------------------------------------------------- CV

        private static PatrolCoverageRules.Run R(int id, float x, float z, double ha, float t, float exposure = 0f, float grade = 0f) =>
            new PatrolCoverageRules.Run { Id = id, TopXz = new float2(x, z), AreaM2 = ha * 10000.0, Terrain = t, Exposure = exposure, Grade = grade };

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

            // CV-7 the stable tie-break (critique M6): two saturated runs (T 1) with the same exposure. The entity index is reassigned by a
            // load, so the same facts with the ids swapped must assign the same: grade first (0.80 before 0.78), then area, then top x, z.
            foreach ((int idA, int idB) in new[] { (9, 1), (1, 9) })
            {
                Assign(new List<PatrolCoverageRules.Run> { R(idA, 0, 0, 10, 1f, 0f, 0.80f), R(idB, 0, 0, 10, 1f, 0f, 0.78f) },
                       new List<PatrolCoverageRules.Patrol> { P(5, 0, 0) }, out ha, out bool[] c7);
                Check(ha[0] == 10 && Near(ha[1], 2, 1e-9) && c7[0] && !c7[1], "CV-7", "ids " + idA + "/" + idB + ": the steeper run not first (" + ha[0] + " / " + ha[1] + ")");
                Assign(new List<PatrolCoverageRules.Run> { R(idA, 0, 0, 10, 1f, 0f, 0.8f), R(idB, 0, 0, 14, 1f, 0f, 0.8f) },
                       new List<PatrolCoverageRules.Patrol> { P(5, 0, 0) }, out ha, out _);
                Check(ha[1] == 12 && ha[0] == 0, "CV-7", "ids " + idA + "/" + idB + ": the larger run not first at equal grade");
                Assign(new List<PatrolCoverageRules.Run> { R(idA, 30, 0, 10, 1f, 0f, 0.8f), R(idB, -30, 0, 10, 1f, 0f, 0.8f) },
                       new List<PatrolCoverageRules.Patrol> { P(5, 0, 0) }, out ha, out _);
                Check(ha[1] == 10 && Near(ha[0], 2, 1e-9), "CV-7", "ids " + idA + "/" + idB + ": equal runs not by top x");
                // equidistant huts: x before the id (the hut at x -500 first, whatever its id)
                Assign(new List<PatrolCoverageRules.Run> { R(1, 0, 0, 10, 0.9f), R(2, -1400, 0, 10, 0.5f) },
                       new List<PatrolCoverageRules.Patrol> { P(idA, 500, 0), P(idB, -500, 0) }, out ha, out _);
                Check(ha[0] == 10 && Near(ha[1], 2, 1e-9), "CV-7", "hut ids " + idA + "/" + idB + ": equidistant huts not by x (run B " + ha[1] + ")");
            }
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

        // ------------------------------------------------------------------------------------------------------------------------ HZ-GATE

        private static void Gate()
        {
            Check(!HazardRules.ReadyToPass(true, 0, true), "HZ-GATE", "an active attraction model without a recompute lets the pass run");
            Check(HazardRules.ReadyToPass(true, 1, true), "HZ-GATE", "patrol lists published, catalog ready: no pass");
            Check(!HazardRules.ReadyToPass(true, 5, false) && !HazardRules.ReadyToPass(false, 0, false), "HZ-GATE", "the catalog not ready lets it run");
            Check(HazardRules.ReadyToPass(false, 0, true), "HZ-GATE", "an inactive attraction model (no lodge) blocks the pass forever");
            // critique M4: the loop gate reads the player's Close only; a blocked top is a boarding input
            Check(!HazardRules.IsClosedForLoop(false, true) && HazardRules.IsClosedForLoop(true, false) && HazardRules.IsClosedForLoop(true, true) &&
                  !HazardRules.IsClosedForLoop(false, false), "HZ-GATE", "the loop gate reads a blocked top");
            Check(HazardRules.IsClosedForRiders(false, true, false, false), "HZ-GATE", "boarding ignores a blocked top");
            Check(!HazardRules.TopBlocksBoarding(3, 0, 0, true) && HazardRules.TopBlocksBoarding(3, 0, 0, false), "HZ-GATE",
                  "the tram (shuttle) is top-blocked, or a chair is not");
            // The tree wait without a block. A busy tree skips the update at most TreeDeferCap times in a row, a ready tree never.
            Check(HazardRules.DeferForTree(false, 0) && HazardRules.DeferForTree(false, HazardRules.TreeDeferCap - 1), "HZ-GATE",
                  "a busy static tree does not skip the update");
            Check(!HazardRules.DeferForTree(false, HazardRules.TreeDeferCap) && !HazardRules.DeferForTree(true, 0), "HZ-GATE",
                  "the tree skip is unbounded, or a ready tree skips");
            Check(HazardRules.TreeDeferCap >= 1 && HazardRules.TreeDeferCap <= 4, "HZ-GATE", "the tree skip cap is outside 1..4 updates of 256 frames");
        }

        // ------------------------------------------------------------------------------------------------------------------------ HZ-SEASON

        // critique M3: these files decide summer, "no open run", off-season, staff and billing. A hazard closure must never reach them: only
        // snow and the season do. Code only (line comments stripped).
        private static readonly string[] s_SeasonFiles =
        {
            "SkiResortScore.cs", "SkiResortAttractivenessSystem.cs", "SkiLiftChargeSystem.cs", "OffSeasonStaffSystem.cs", "OffSeasonRules.cs",
            "LiftServedRule.cs", "SkiDaySystem.cs", "SkiDaySystem.Jobs.cs", "MountainJobsSystem.cs",
        };
        private static readonly string[] s_HazardSymbols = { "SkiHazardSystem", "HazardReason", "AvalancheRules", "HazardRules", "SkiTrailHazard" };

        private static void SeasonSources()
        {
            if (!Directory.Exists(SystemsDir))
                return;   // DB-SRC reports it
            foreach (string file in s_SeasonFiles)
            {
                string path = Path.Combine(SystemsDir, file);
                if (!Check(File.Exists(path), "HZ-SEASON", "missing " + path))
                    continue;
                string code = StripLineComments(File.ReadAllText(path));
                if (file == "SkiDaySystem.cs")
                {
                    // r21/avaworld, owner call 5b: road debris cuts a ski area off (no new ski days). The ONE allowed read: the cut-off
                    // set and its revision, nothing that carries a trail closure or a reason. One call site each, at most.
                    int area = Count(code, "SkiHazardSystem.CutOffArea("), rev = Count(code, "SkiHazardSystem.CutOffRevision");
                    Check(area <= 1 && rev <= 1, "HZ-SEASON", $"SkiDaySystem.cs reads the cut-off at more than one site ({area} CutOffArea, {rev} CutOffRevision)");
                    code = code.Replace("SkiHazardSystem.CutOffArea(", "CUTOFF(").Replace("SkiHazardSystem.CutOffRevision", "CUTOFFREV");
                }
                foreach (string sym in s_HazardSymbols)
                    Check(Count(code, sym) == 0, "HZ-SEASON", file + " reads " + sym + ": a hazard closure must not reach the score, season, staff or billing");
            }
            // r15 item 5b: a hazard close never charges. The slot-9 charge of 320 was the player Close path (SetFeatures -> EditCharge);
            // the hazard files must not reach the feature editor or the money API at all.
            int hazardFiles = 0;
            foreach (string path in Directory.GetFiles(SystemsDir, "*.cs"))
            {
                string name = Path.GetFileName(path);
                if (!(name.StartsWith("SkiHazardSystem", StringComparison.Ordinal) || Array.IndexOf(s_HazardRuleFiles, name) >= 0))
                    continue;
                hazardFiles++;
                string code = StripLineComments(File.ReadAllText(path));
                foreach (string sym in s_MoneySymbols)
                    Check(Count(code, sym) == 0, "HZ-MONEY", name + " uses " + sym + ": a hazard close must never charge the player");
            }
            Check(hazardFiles >= 5, "HZ-MONEY", "found only " + hazardFiles + " hazard files; the money check would be empty");
        }

        private static readonly string[] s_HazardRuleFiles = { "AvalancheRules.cs", "HazardRules.cs", "HazardSlideRules.cs", "StormRules.cs" };
        private static readonly string[] s_MoneySymbols = { "RequestFeatures", "SetFeatures", "EditCharge", "TryPay", "AddMoney", "PlayerMoney", "m_Paid" };

        private static string StripLineComments(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            foreach (string line in text.Split('\n'))
            {
                int c = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(c >= 0 ? line.Substring(0, c) : line).Append('\n');
            }
            return sb.ToString();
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
            ("SkiDaySystem.cs", "CountsForSkiDay(", 1),   // 1.1 T354b (N1): IsLiftClosedForRiders, except a timed top block (waits)
            ("SkiDaySystem.Jobs.cs", "DestroyedRules.VenueOff(", 1),
            ("SkiResortAttractivenessSystem.cs", "DestroyedRules.Active(", 1),
            ("MountainJobsSystem.cs", "DestroyedRules.Stands(", 1),
            ("OffSeasonStaffSystem.cs", "DestroyedRules.Stands(", 1),
            ("ChairPinSystem.cs", "IsLiftClosedForLoop(", 1),
            ("TramShuttleSystem.cs", "IsLiftClosedForLoop(", 1),
            ("SkiRiderSystem.Day.cs", "HazardRules.IsClosedForLoop(", 1),
            ("SkiGuestCounterSystem.cs", "DestroyedRules.VenueOff(", 2),
            ("TrailSignSystem.Junctions.cs", "IsLiftClosedForRiders(", 1),
            ("TrailRunSource.cs", "HazardRules.TakesSkiers(", 1),
            ("SkiCarrierSystem.Graph.cs", "HazardRules.TopBlocksBoarding(", 1),
            ("SkiRunCatalogSystem.cs", "SkiHazardSystem.Version", 1),
            // 1.1 T354b: the debris close and the timed wait (N1)
            ("SkiRiderSystem.Day.cs", "HazardRules.LiftDebrisClosed(", 1),
            ("SkiRiderSystem.Day.cs", "HazardRules.WaitsForOpening(", 1),
            ("SkiRiderSystem.Day.cs", "HazardRules.CountsForDay(", 1),
            ("SkiCarrierSystem.Graph.cs", "HazardRules.TopWaitsForOpening(", 1),
            ("TrailRunSource.cs", "HazardRules.ClosedOnlyTimed(", 1),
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
                      name + " reads IsPlayerClosed: a boarding reader must call IsLiftClosedForRiders (destroyed stations, blocked tops), the loop " +
                      "gate IsLiftClosedForLoop");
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
