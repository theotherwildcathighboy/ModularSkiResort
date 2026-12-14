// Tests for the shared dark signal (DarkSignalRules.cs, T250).
//   DS-1 light hysteresis: dark below 0.20, light again from 0.30, no flicker between
//   DS-2 first look of a load, NaN
//   DS-3 clock fallback 17:00-07:00 and the source choice
//   DS-4 the light gate and the required flags it writes; the snow gun beacon also needs the run-gun lease (Disaster) in a Game load
//   DS-5 the floods' night session and gate (off after the night close + 30 min, off out of season, off without a night run)
//   DS-6 an unknown night run after a load (the caller's assumption) and the floods held while a patrol sweep is out; DS-7 before the areas are read
// Oracles are literal hand values.

using System;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.DarkSignalRules;

namespace ResortBatch
{
    public static class DarkSignalTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Hysteresis();
            FirstLook();
            Clock();
            Gate();
            Floods();
        }

        private static void C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private static void Hysteresis()
        {
            C(R.DarkBelow == 0.20f && R.LightFrom == 0.30f, "DS-1 the band", $"{R.DarkBelow} / {R.LightFrom}");
            // Dusk: the sun dims from day. Light until under 0.20
            bool dark = false;
            float[] dusk = { 0.9f, 0.5f, 0.31f, 0.25f, 0.2001f };
            foreach (float b in dusk)
            {
                dark = R.StepLight(dark, b);
                C(!dark, "DS-1 still light at dusk", $"{b}");
            }
            dark = R.StepLight(dark, 0.19f);
            C(dark, "DS-1 dark under 0.20", "0.19");
            // Hovering in the band does not flicker
            foreach (float b in new[] { 0.21f, 0.25f, 0.29f, 0.22f })
            {
                dark = R.StepLight(dark, b);
                C(dark, "DS-1 stays dark in the band", $"{b}");
            }
            dark = R.StepLight(dark, 0.30f);
            C(!dark, "DS-1 light again from 0.30", "0.30");
            foreach (float b in new[] { 0.29f, 0.21f })
            {
                dark = R.StepLight(dark, b);
                C(!dark, "DS-1 stays light in the band", $"{b}");
            }
            // Night: 0 is dark, NaN keeps the last value
            C(R.StepLight(false, 0f), "DS-1 night", "0");
            C(R.StepLight(true, float.NaN) && !R.StepLight(false, float.NaN), "DS-1 NaN keeps the value", "NaN");
        }

        private static void FirstLook()
        {
            C(R.FirstLight(0f) && R.FirstLight(0.24f), "DS-2 first look dark under the midpoint", "0 / 0.24");
            C(!R.FirstLight(0.25f) && !R.FirstLight(1f), "DS-2 first look light from the midpoint", "0.25 / 1");
            C(!R.FirstLight(float.NaN), "DS-2 NaN is light", "NaN");
        }

        private static void Clock()
        {
            // normalizedTime: hours / 24
            C(!R.ClockDark(16.99f / 24f), "DS-3 16:59 light", "");
            C(R.ClockDark(17f / 24f), "DS-3 17:00 dark", "");
            C(R.ClockDark(0f) && R.ClockDark(3f / 24f), "DS-3 midnight and 03:00 dark", "");
            C(R.ClockDark(6.99f / 24f), "DS-3 06:59 dark", "");
            C(!R.ClockDark(7f / 24f) && !R.ClockDark(12f / 24f), "DS-3 07:00 and noon light", "");
            C(R.ClockDark(1f + 18f / 24f), "DS-3 wraps above 1", "");
            C(!R.ClockDark(float.NaN), "DS-3 NaN light", "");
            C(R.SourceFor(true, true) == DarkSource.Light, "DS-3 the sun decides", "visual on");
            C(R.SourceFor(false, true) == DarkSource.Clock, "DS-3 visual cycle off: the clock", "the sun is pinned at 14:30");
            C(R.SourceFor(true, false) == DarkSource.Clock, "DS-3 no lighting: the clock", "");
        }

        private static void Gate()
        {
            C(R.GateFor(DarkSource.Light, true) == LightGate.On && R.GateFor(DarkSource.Light, false) == LightGate.Off,
                "DS-4 the sun moves the lights", "on / off");
            C(R.GateFor(DarkSource.Clock, true) == LightGate.Vanilla && R.GateFor(DarkSource.None, false) == LightGate.Vanilla,
                "DS-4 the clock leaves the game's Night flag", "vanilla");
            // Our effects require Night (8192) only
            C(R.RequiredFor(LightGate.Vanilla, 0x2000) == 0x2000, "DS-4 vanilla keeps Night", "");
            C(R.RequiredFor(LightGate.On, 0x2000) == 0, "DS-4 on: no condition", "");
            C(R.RequiredFor(LightGate.Off, 0x2000) == 0x1000, "DS-4 off: Occurring, never true on a prop", "");
            // Other bits stay; an effect that never required Night is never touched
            C(R.RequiredFor(LightGate.On, 0x2000 | 0x4) == 0x4 && R.RequiredFor(LightGate.Off, 0x2000 | 0x4) == (0x1000 | 0x4),
                "DS-4 other bits stay", "");
            C(R.RequiredFor(LightGate.Off, 0x4) == 0x4 && R.RequiredFor(LightGate.On, 0) == 0, "DS-4 not Night-gated: untouched", "");
            C(R.LightsOn(LightGate.Vanilla, true) && !R.LightsOn(LightGate.Vanilla, false), "DS-4 vanilla follows the flag", "");
            C(R.LightsOn(LightGate.On, false) && !R.LightsOn(LightGate.Off, true), "DS-4 the gate beats the flag", "");
            // The beacon: an idle gun stays dark at night (Disaster = the lease, 0x800); dark and leased lights it
            C(R.BeaconRequiredFor(LightGate.On, 0x2000, true) == 0x800 && R.BeaconRequiredFor(LightGate.Vanilla, 0x2000, true) == (0x2000 | 0x800),
                "DS-4 beacon in a Game load: the gate plus the lease", "on -> Disaster only; clock fallback -> Night and Disaster");
            C(R.BeaconRequiredFor(LightGate.Off, 0x2000, true) == (0x1000 | 0x800), "DS-4 beacon by day: off, leased or not", "");
            C(R.BeaconRequiredFor(LightGate.Vanilla, 0x2000, false) == 0x2000 && R.BeaconRequiredFor(LightGate.On, 0x2000, false) == 0,
                "DS-4 beacon outside a Game load: the gate alone", "the Editor and a failure restore the authored Night");
            C(R.DisasterFlag == 0x800 && R.OccurringFlag == 0x1000,
                "DS-4 Disaster is 0x800 (EffectConditionFlags)", "");
        }

        private static void Floods()
        {
            const string w = "DS-5 floods";
            C(R.FloodGraceHours == 0.5, w, "grace " + R.FloodGraceHours);
            // The flood session: the lift hours + the grace. In season, night run open: the first chair (09:00) to 21:30
            C(!R.FloodSession(true, false, 8.99), w, "08:59 before the opening");
            C(R.FloodSession(true, false, 9.0), w, "09:00 the opening");
            C(R.FloodSession(true, false, 17.5), w, "17:30 the evening");
            C(R.FloodSession(true, false, 21.0), w, "21:00 the night close: still lit (grace)");
            C(R.FloodSession(true, false, 21.49), w, "21:29 inside the grace");
            C(!R.FloodSession(true, false, 21.5), w, "21:30 the grace is over");
            C(!R.FloodSession(true, false, 22.75), w, "22:45 (the playtest): off");
            C(!R.FloodSession(true, false, double.NaN), w, "NaN: no session");
            // No night run: the day's lift hours, 09:00 to 16:30 + the grace (the station floods light a 16:00 winter dusk)
            C(R.FloodSession(false, false, 16.25), w, "16:15 no night run: the lifts still run, lit when dark");
            C(R.FloodSession(false, false, 16.99), w, "16:59 no night run: inside the grace");
            C(!R.FloodSession(false, false, 17.0), w, "17:00 no night run: off");
            C(!R.FloodSession(false, false, 18.0), w, "18:00 no night run: off");
            // Out of season (November before the snow, summer): never
            C(!R.FloodSession(true, true, 18.0) && !R.FloodSession(false, true, 12.0), w, "off-season: off");
            // The lift hours with a lead and a lag (the groomers' park window: an hour before the first chair, half an hour after the last)
            C(R.LiftSession(false, false, 8.0, 1.0, 0.5) && !R.LiftSession(false, false, 7.99, 1.0, 0.5), w, "lead: from 08:00");
            C(R.LiftSession(true, false, 21.49, 1.0, 0.5) && !R.LiftSession(true, false, 21.5, 1.0, 0.5), w, "lag: to 21:30 with a night run");
            C(!R.LiftSession(false, false, double.NaN, 1.0, 0.5), w, "NaN: no session");
            // The gate: the dark gate in a session, else Off whatever the sun says
            C(R.FloodGateFor(LightGate.On, true) == LightGate.On && R.FloodGateFor(LightGate.Off, true) == LightGate.Off &&
              R.FloodGateFor(LightGate.Vanilla, true) == LightGate.Vanilla, w, "in a session the floods follow the dark gate");
            C(R.FloodGateFor(LightGate.On, false) == LightGate.Off && R.FloodGateFor(LightGate.Vanilla, false) == LightGate.Off, w,
              "no session: Off even when dark");
            C(!R.LightsOn(R.FloodGateFor(LightGate.Vanilla, false), true), w, "no session on the clock fallback at night: not lit");
            // DS-6: a load at 20:45 into a night session: the night run is unknown for a game minute, and the sweep runs past the grace
            const string w6 = "DS-6 the night session after a load and the sweep";
            C(R.SessionNightRun(false, false, true) && !R.SessionNightRun(false, true, false), w6, "unknown: the caller's assumption decides");
            C(R.SessionNightRun(true, true, false) && !R.SessionNightRun(true, false, true), w6, "known: the area's last pass decides");
            C(R.LiftSession(R.SessionNightRun(false, false, true), false, 20.75, 0.0, R.FloodGraceHours), w6,
              "20:45 load in the open season: the floods' session holds from the first frame");
            C(R.LiftSession(R.SessionNightRun(false, false, true), false, 20.75, 1.0, 0.5), w6,
              "20:45 load: the groomers stay parked until the night run is known");
            C(R.FloodsWanted(false, true) && R.FloodsWanted(true, false) && !R.FloodsWanted(false, false), w6,
              "21:38 with patrollers still out: lit; off once the sweep is done");
            // DS-7: before the first ski-day pass of a load no area has a pass; one in-season area with an unknown night run stands in
            const string w7 = "DS-7 the session before the areas are read";
            C(R.SessionBeforeAreasRead(true, 20.75, 0.0, R.FloodGraceHours), w7,
              "20:45 load in the open season: the floods' session holds before the first pass (no off-flip in the load minute)");
            C(R.SessionBeforeAreasRead(true, 9.633, 0.0, R.FloodGraceHours), w7, "09:38 load: lift hours, no off-flip either");
            C(!R.SessionBeforeAreasRead(false, 20.75, 0.0, R.FloodGraceHours), w7,
              "20:45 load out of the open season: no night run assumed, past 16:30 + 0.5 h, off");
            C(!R.SessionBeforeAreasRead(true, 21.6, 0.0, R.FloodGraceHours) && !R.SessionBeforeAreasRead(true, 3.0, 0.0, R.FloodGraceHours), w7,
              "21:36 and 03:00 loads: past 21:00 + 0.5 h, off at once");
        }
    }
}
