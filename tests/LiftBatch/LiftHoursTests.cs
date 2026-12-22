// The lift hours, the idle loop gate, the intake half an hour before the opening, snow-closed trails out of the
// skier graph (P24). Where-tags `season/LH108-*`.
// - LH108-HOURS   LiftHoursRules: the guests' hours from the first chair (O = SkiDayRules.LiftsOpenHour, 09:00) to the closing
//                 (16:30, 21:00 with a night run), the carriers' hours from the spin-up at O - 0.5; NaN reads outside. The spin-up
//                 equals SkiLiftDayRules.IntakeStartHour (a line never waits at a resting lift).
// - LH108-IDLE    LiftLoopHold.IdleForGate + the 4-input ClosedForGate: outside the hours with an empty line the lift is idle and
//                 holds once its carriers are empty; a ready rider in the line (a night patroller, a last guest) or a rider aboard keeps
//                 it running; a top with no open trail idles it unless the top only waits for a timed control; the hub shows why
//                 (NoTrail).
// - LH108-DAY     A chair through one game day, hour by hour, no rider: holds 16:30 to O - 0.5 (21:00 with a night run), runs between;
//                 a patroller ready in the line at 18:00 runs it.
// - LH108-INTAKE  SkiLiftDayRules.IntakeReadyAt: a rider taken in at 05:00 stands in the line at O - 0.5, not before; from then on
//                 its walk's end; a walk that ends after O - 0.5 keeps its end; NaN keeps the walk; the frame wrap.
// - LH108-ROUTE   HazardRules.RoutesSkiers: a groomed or natural trail or a cat track without its snow-open bit takes no new skier, nor
//                 does a bowl its measured snow closes; a run with no trail (kind 0) is not snow-gated; the player's Close still closes. FlagSnowOpen == TrailRules.FlagOpen.
// - LH108-SRC     the wiring: ChairPinSystem / TramShuttleSystem read IdleForLoop; the carrier syncs on TrailSnowSystem.OpenVersion and
//                 reads RoutesSkiers; the intake goes through IntakeReadyAt; a season-closed lift hands nobody to a ski carrier and its
//                 walkers carry no skis.

using System;
using System.IO;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class LiftHoursTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";
        private const double Day = SkiDayRules.CloseHour, NightClose = SkiDayRules.NightCloseHour;
        private const double Open = SkiDayRules.LiftsOpenHour, Spin = Open - 0.5;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Hours(check);
            Idle(check);
            DayCycle(check);
            Intake(check);
            Route(check);
            Sources(check);
        }

        private static void Hours(Func<bool, string, string, bool> check)
        {
            check(LiftHoursRules.SpinUpHour == SkiLiftDayRules.IntakeStartHour && LiftHoursRules.SpinUpHour == Spin, "LH108-HOURS",
                  "the spin-up is not the intake hour (half an hour before the first chair)");
            check(LiftHoursRules.OutOfHours(Open - 0.1, Day) && !LiftHoursRules.OutOfHours(Open, Day) && !LiftHoursRules.OutOfHours(16.49, Day) &&
                  LiftHoursRules.OutOfHours(16.5, Day) && LiftHoursRules.OutOfHours(23.0, Day) && LiftHoursRules.OutOfHours(2.0, Day),
                  "LH108-HOURS", "the guests' hours are not the first chair to 16:30");
            check(!LiftHoursRules.OutOfHours(20.9, NightClose) && LiftHoursRules.OutOfHours(21.0, NightClose), "LH108-HOURS",
                  "a night run does not move the closing to 21:00");
            check(LiftHoursRules.Rests(Spin - 0.1, Day) && !LiftHoursRules.Rests(Spin, Day) && !LiftHoursRules.Rests(16.4, Day) &&
                  LiftHoursRules.Rests(16.5, Day), "LH108-HOURS", "the carriers' hours are not the spin-up to 16:30");
            check(LiftHoursRules.OutOfHours(double.NaN, Day) && LiftHoursRules.Rests(double.NaN, Day), "LH108-HOURS", "NaN reads inside");
        }

        private static bool Gate(bool idle, bool occupied, bool area = false, bool player = false) =>
            LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(area, player, occupied, idle)) == LoopGate.Hold;

        private static void Idle(Func<bool, string, string, bool> check)
        {
            check(LiftLoopHold.IdleForGate(true, false, false, false) && !LiftLoopHold.IdleForGate(true, true, false, false) &&
                  !LiftLoopHold.IdleForGate(false, false, false, false), "LH108-IDLE", "outside the hours: idle unless a rider waits ready");
            check(LiftLoopHold.IdleForGate(false, false, true, false) && !LiftLoopHold.IdleForGate(false, false, true, true) &&
                  LiftLoopHold.IdleForGate(false, true, true, false), "LH108-IDLE",
                  "a blocked top: idle (a line does not keep it), a timed opening is not");
            check(Gate(true, false) && !Gate(true, true) && !Gate(false, false), "LH108-IDLE", "idle: run until empty, then hold");
            check(Gate(false, false, area: true) && Gate(false, false, player: true) && !Gate(false, true, player: true), "LH108-IDLE",
                  "the 4-input gate changed the area or player close");
            for (int m = 0; m < 8; m++)
            {
                bool a = (m & 1) != 0, p = (m & 2) != 0, o = (m & 4) != 0;
                check(LiftLoopHold.ClosedForGate(a, p, o, false) == LiftLoopHold.ClosedForGate(a, p, o), "LH108-IDLE",
                      $"not idle differs from the 3-input gate (area {a}, player {p}, occupied {o})");
            }
            check(LiftLoopHold.GateOf(true, true, LiftPower.NoPower, LiftLoopHold.ClosedForGate(false, false, true, false)) == LoopGate.Hold,
                  "LH108-IDLE", "a power cut no longer holds");
        }

        private static void DayCycle(Func<bool, string, string, bool> check)
        {
            foreach (double close in new[] { Day, NightClose })
            {
                int wrong = 0;
                for (int q = 0; q < 96; q++)
                {
                    double hour = q / 4.0;
                    bool hold = Gate(LiftLoopHold.IdleForGate(LiftHoursRules.Rests(hour, close), false, false, false), false);
                    bool expect = hour < Spin || hour >= close;
                    if (hold != expect) wrong++;
                }
                check(wrong == 0, "LH108-DAY", $"closing {close}: {wrong} quarter hours hold wrong");
            }
            bool patrol = Gate(LiftLoopHold.IdleForGate(LiftHoursRules.Rests(18.0, Day), true, false, false), false);
            check(!patrol, "LH108-DAY", "a patroller ready in the line at 18:00 does not start the lift");
        }

        private static void Intake(Func<bool, string, string, bool> check)
        {
            const double framesPerHour = SkiLiftDayRules.FramesPerDay / 24.0;
            uint now = 1000000u, walk = (uint)(framesPerHour / 6);   // a 10-minute walk
            uint at0500 = SkiLiftDayRules.IntakeReadyAt(now, walk, 5.0);
            uint expect = now + (uint)Math.Ceiling((Spin - 5.0) * framesPerHour);
            check(at0500 == expect, "LH108-INTAKE", $"taken in at 05:00: ready at {at0500 - now} frames, expected {expect - now} (the spin-up)");
            check(SkiLiftDayRules.IntakeReadyAt(now, walk, Spin) == now + walk && SkiLiftDayRules.IntakeReadyAt(now, walk, Open + 1.0) == now + walk,
                  "LH108-INTAKE", "from the intake hour on the walk's end is not kept");
            uint longWalk = (uint)(framesPerHour * 0.5);   // 10 min before the intake + 30 min: after the intake
            check(SkiLiftDayRules.IntakeReadyAt(now, longWalk, Spin - 10.0 / 60.0) == now + longWalk, "LH108-INTAKE",
                  "a walk that ends after the intake hour is cut short");
            check(SkiLiftDayRules.IntakeReadyAt(now, walk, double.NaN) == now + walk, "LH108-INTAKE", "NaN does not keep the walk");
            uint wrapNow = uint.MaxValue - 100u;
            uint wrapped = SkiLiftDayRules.IntakeReadyAt(wrapNow, walk, 6.0);
            check(SkiLiftDayRules.AtOrAfter(wrapped, wrapNow + walk) && wrapped - wrapNow == (uint)Math.Ceiling((Spin - 6.0) * framesPerHour),
                  "LH108-INTAKE", "the frame wrap breaks the intake");
        }

        private static void Route(Func<bool, string, string, bool> check)
        {
            int snow = HazardRules.FlagSnowOpen, closed = HazardRules.FlagPlayerClosed;
            check(HazardRules.FlagSnowOpen == TrailRules.FlagOpen, "LH108-ROUTE", "FlagSnowOpen != TrailRules.FlagOpen");
            check(HazardRules.RoutesSkiers(true, TrailRules.TrailGroomed, snow) && HazardRules.RoutesSkiers(true, TrailRules.TrailNatural, snow),
                  "LH108-ROUTE", "an open piste with snow takes no skier");
            check(!HazardRules.RoutesSkiers(true, TrailRules.TrailGroomed, 0) && !HazardRules.RoutesSkiers(true, TrailRules.TrailNatural, 0),
                  "LH108-ROUTE", "a piste closed by snow takes skiers (P24)");
            // a cat track and a bowl follow their snow too: a bare cat track is nothing to ski, so it keeps no lift running
            check(!HazardRules.RoutesSkiers(true, TrailRules.TrailCatTrack, 0) && HazardRules.RoutesSkiers(true, TrailRules.TrailCatTrack, snow),
                  "LH108-ROUTE", "a cat track does not follow its snow-open bit");
            check(HazardRules.RoutesSkiers(true, TrailRules.TrailBowl, 0) && HazardRules.RoutesSkiers(true, TrailRules.TrailBowl, 0, true) &&
                  !HazardRules.RoutesSkiers(true, TrailRules.TrailBowl, snow, false), "LH108-ROUTE",
                  "a bowl does not follow its measured snow (or is closed before the first measure)");
            check(HazardRules.RoutesSkiers(true, TrailRules.TrailUnknown, 0), "LH108-ROUTE", "a non-trail run is snow-gated");
            BowlHold(check);
            bool takes = HazardRules.TakesSkiers(closed | snow, false, HazardReason.None);
            check(!HazardRules.RoutesSkiers(takes, TrailRules.TrailGroomed, closed | snow) && !HazardRules.RoutesSkiers(false, TrailRules.TrailBowl, 0),
                  "LH108-ROUTE", "the player's Close no longer closes");
            // the chain the top block reads: a top whose only piste lost its snow blocks boarding
            int all = 0, open = 0, timed = 0;
            HazardRules.TallyTopRun(HazardRules.RoutesSkiers(true, TrailRules.TrailGroomed, 0), false, ref all, ref open, ref timed);
            check(HazardRules.TopBlocksBoarding(all, open, 0, false) && !HazardRules.TopBlocksBoarding(all, open, 0, true), "LH108-ROUTE",
                  "a top whose only piste is closed by snow keeps boarding (or a tram is blocked)");
        }

        /// <summary>A bowl whose snow hovers at the bar: the measured state flips every 256 frames for a game day and the bowl's routing (the
        /// lift that serves it) never moves; one that stays closed or open moves once, a game hour later.</summary>
        private static void BowlHold(Func<bool, string, string, bool> check)
        {
            AreaClosedState s = default;
            LiftClosedRule.Step(ref s, true, 0u);
            int flips = 0;
            uint f = 0u;
            void Poll(bool open)
            {
                bool was = s.Closed;
                f += 256u;
                if (LiftClosedRule.Step(ref s, open, f) != was)
                    flips++;
            }
            for (int i = 0; i < 1024; i++)
                Poll((i & 1) == 0);
            check(flips == 0 && !s.Closed, "LH108-ROUTE", $"a bowl hovering at the bar moved its lift {flips} times in a game day");
            for (int i = 0; i < 1024; i++)
                Poll(false);
            check(flips == 1 && s.Closed, "LH108-ROUTE", "a bowl closed by its snow does not close once");
            for (int i = 0; i < 1024; i++)
                Poll(true);
            check(flips == 2 && !s.Closed, "LH108-ROUTE", "a bowl open again does not open once");
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            string chair = File.ReadAllText(Path.Combine(Dir, "ChairPinSystem.cs"));
            string tram = File.ReadAllText(Path.Combine(Dir, "TramShuttleSystem.cs"));
            string carrier = File.ReadAllText(Path.Combine(Dir, "SkiCarrierSystem.cs"));
            string walk = File.ReadAllText(Path.Combine(Dir, "SkiCarrierSystem.BootWalk.cs"));
            string riders = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.cs"));
            string day = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Day.cs"));
            string party = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Party.cs"));
            check(chair.Contains("IdleForLoop(") && chair.Contains("RestsOutOfHours(") && tram.Contains("IdleForLoop(") &&
                  tram.Contains("RestsOutOfHours("), "LH108-SRC", "a loop gate does not read the idle input");
            check(carrier.Contains("TrailSnowSystem.OpenVersion != m_SyncedSnow") && carrier.Contains("HazardRules.RoutesSkiers(row.Open, trail.m_Kind, trail.m_Flags,"),
                  "LH108-SRC", "the carrier sync does not read the snow-open bit");
            check(carrier.Contains("SkiSnowInjectionSystem.BowlRouteVersion != m_SyncedBowls"), "LH108-SRC", "the carrier does not sync on a bowl's snow");
            check(day.Contains("SkiLiftDayRules.IntakeReadyAt(") && party.Contains("SkiLiftDayRules.IntakeReadyAt("), "LH108-SRC",
                  "an intake does not go through IntakeReadyAt");
            check(riders.Contains("SeasonClosedAt(loop) ? null : TopHandoff"), "LH108-SRC", "a season-closed top still hands to a ski carrier");
            check(carrier.Contains("m_Riders.SeasonClosedStation(station) ? Entity.Null") &&
                  walk.Contains("CreateWalkGear(pose, line, baseStation)") && walk.Contains("CreateWalkGear(at, line, host)"),
                  "LH108-SRC", "a season-closed walk still carries skis");
        }
    }
}
