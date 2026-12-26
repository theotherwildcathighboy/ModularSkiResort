// A closed tram unloads a cabin still docked at its base; the lift row counts no frozen old run; the logs never call a walker a skier.
// Where-tags `LH168-*`.
// - LH168-DOCK   ShuttleProfile.CabinAtBaseDock: cabin A at the base in DwellBase, cabin B (u_B = 1 - u_A) in DwellTop, none while
//                both travel; the leg of the profile at a dwell agrees with the cabin's u (A at u 0, B at u_B 0).
// - LH168-RULE   SkiLiftDayRules.OffAtBaseOnClose: closed AND docked at the base AND riders aboard; an open tram, a cabin on its way
//                or an empty cabin keep their state.
// - LH168-SRC    the wiring: the proximity pass reads the close (the player's Close, a debris or storm close, the area closed) for a
//                tram only, asks the tram whether the cabin is docked at the base, unloads every rider through OffAtBase (a day rider
//                to its line, any other released), asks the tram to re-gate at once and logs one line per event after the frame.
// - LH168-REACH  the lift row's trail count (RunsServed) counts run tops without an old run frozen while the conversion waits.
// - LH168-WALK   "Skiers: N on the runs" and the Riders [day] "skiing" leave the boot walkers out and name them "walking".

using System;
using System.IO;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class TramDockTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Dock(check);
            Rule(check);
            Sources(check);
        }

        private static void Dock(Func<bool, string, string, bool> check)
        {
            const string W = "r168/LH168-DOCK";
            check(ShuttleProfile.CabinAtBaseDock(ShuttleLeg.DwellBase) == 0 && ShuttleProfile.CabinAtBaseDock(ShuttleLeg.DwellTop) == 1 &&
                  ShuttleProfile.CabinAtBaseDock(ShuttleLeg.Up) == -1 && ShuttleProfile.CabinAtBaseDock(ShuttleLeg.Down) == -1, W,
                  "CabinAtBaseDock: A at the base in DwellBase, B in DwellTop, none while they travel");
            // the profile itself: in its base dwell u_A is 0 (A at the base); in its top dwell u_A is 1, so u_B = 1 - u_A = 0 (B at the base)
            const double L = 1200.0, V = 10.0, A = 0.8, D = 60.0;
            double trip = ShuttleProfile.TripTimeS(L, V, A);
            double uBase = ShuttleProfile.FractionA(D * 0.5, L, V, A, D, out ShuttleLeg legBase);
            double uTop = ShuttleProfile.FractionA(D + trip + D * 0.5, L, V, A, D, out ShuttleLeg legTop);
            double uUp = ShuttleProfile.FractionA(D + trip * 0.5, L, V, A, D, out ShuttleLeg legUp);
            check(legBase == ShuttleLeg.DwellBase && Math.Abs(uBase) < 1e-9 && legTop == ShuttleLeg.DwellTop && Math.Abs(1.0 - uTop) < 1e-9 &&
                  legUp == ShuttleLeg.Up && ShuttleProfile.CabinAtBaseDock(legUp) == -1, W,
                  $"the profile's dwell legs do not put the docked cabin at the base (base {legBase} u {uBase}, top {legTop} u {uTop}, up {legUp})");
            // a hold latched in the base dwell keeps the cabins at the dock (no snap up or down when the emptied tram holds)
            double hold = ShuttleProfile.HoldFractionA(D * 0.5, L, V, A, D, out ShuttleLeg holdLeg);
            double holdTop = ShuttleProfile.HoldFractionA(D + trip + D * 0.5, L, V, A, D, out ShuttleLeg holdTopLeg);
            check(hold == 0.0 && holdLeg == ShuttleLeg.DwellBase && holdTop == 1.0 && holdTopLeg == ShuttleLeg.DwellTop, W,
                  "a hold latched in a dwell does not stay at that dock");
        }

        private static void Rule(Func<bool, string, string, bool> check)
        {
            const string W = "r168/LH168-RULE";
            check(SkiLiftDayRules.OffAtBaseOnClose(true, true, 40), W, "a closed tram's cabin docked at the base with 40 riders does not unload");
            check(!SkiLiftDayRules.OffAtBaseOnClose(false, true, 40), W, "an open tram unloads its docked cabin");
            check(!SkiLiftDayRules.OffAtBaseOnClose(true, false, 40), W, "a closed tram unloads a cabin on its way (riders would vanish mid-air)");
            check(!SkiLiftDayRules.OffAtBaseOnClose(true, true, 0) && !SkiLiftDayRules.OffAtBaseOnClose(false, false, 0), W,
                  "an empty cabin unloads");
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "r168/LH168-SRC";
            string riders = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.cs"));
            string tramRiders = File.ReadAllText(Path.Combine(Dir, "TramShuttleSystem.Riders.cs"));
            check(riders.Contains("bool closeOff = loop.Shuttle && (IsLiftClosedForLoop(loop.Base, loop.Top) || (m_Charge != null && m_Charge.IsLiftClosed(loop.Base, loop.Top)));"),
                  W, "the proximity pass does not read the tram's close (the player's Close, debris, storm, the area closed)");
            check(riders.Contains("else if (closeOff && atBase && SkiLiftDayRules.OffAtBaseOnClose(closeOff, m_Tram.CabinDocksAtBase(v), LoadOf(v)))") &&
                  riders.Contains("CloseUnloadAtBase(loop, v, now);"), W, "the proximity pass does not unload a closed tram's docked cabin");
            int at = riders.IndexOf("private void CloseUnloadAtBase(", StringComparison.Ordinal);
            int end = at < 0 ? -1 : riders.IndexOf("\n        }\n", at, StringComparison.Ordinal);
            string body = at >= 0 && end > at ? riders.Substring(at, end - at) : "";
            check(body.Contains("r.Vehicle == v && r.State == CustodyState.Chair && !r.RideOn") && body.Contains("OffAtBase(loop, r, line, now);") &&
                  body.Contains("m_Tram.RegateSoon();") && body.Contains("LogAfterFrame($\"Riders [service]: tram at station") &&
                  !body.Contains("Mod.Log."), W, "CloseUnloadAtBase does not hand every rider off at the base, re-gate the tram and log after the frame");
            check(tramRiders.Contains("ShuttleProfile.CabinAtBaseDock(run.Leg) == c") && tramRiders.Contains("run.State != ShuttleState.Parked") &&
                  tramRiders.Contains("internal void RegateSoon() => m_PowerPollFrame = uint.MaxValue;"), W,
                  "the tram's dock query or its re-gate hook is off");

            const string WR = "r168/LH168-REACH";
            string stats = File.ReadAllText(Path.Combine(Dir, "SkiResortStatsSystem.cs"));
            check(stats.Contains("if (!m_FrozenTrails.IsFrozenArea(row.Entity) && !catTrack)") && stats.Contains("m_ReachTops.Add(row.NodeTopPos);") &&
                  stats.Contains("LiftServedRule.CountInReach(m_ReachTops, m_ServeLifts, m_Chords, m_InReachCount);") &&
                  stats.Contains("m_ReachTops.Clear();"), WR, "the lift row's trail count still counts the frozen old runs");

            const string WW = "r168/LH168-WALK";
            string carrier = File.ReadAllText(Path.Combine(Dir, "SkiCarrierSystem.cs"));
            string day = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Day.cs"));
            string outings = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Outings.cs"));
            check(carrier.Contains("Skiers: {m_States.Length - WalkersNow()} on the runs, {WalkersNow()} walking;"), WW,
                  "the Skiers line counts the boot walkers as on the runs");
            check(day.Contains("{m_OnCarrier.Count - walking} skiing ({OutingSkiing() - outingWalking} on an outing), {walking} walking;") &&
                  day.Contains("int walking = WalkingOnCarrier(out int outingWalking);") && outings.Contains("if (!d.Walk)"), WW,
                  "the Riders [day] line counts the boot walkers as skiing");
        }
    }
}
