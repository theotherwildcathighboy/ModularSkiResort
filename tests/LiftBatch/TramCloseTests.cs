// A tram closed while its cabins are mid-line finishes its run: each cabin docks at the terminal it is heading to, then the hold latches
// there (no snap back to the terminal it last left). Where-tags `LH171-*`.
// - LH171-RULE   ShuttleProfile.CloseFinishesRun / CloseParkFractionA: the run finishes while the cabins travel; A parks at the top on
//                the way up (B at the base), at the base on the way down; a dwell holds at once at the dock it stands at.
// - LH171-FIELD  the field-check numbers on a 1314 m line: A 58 m below the top heading up (B 67 m above the base heading down) and the empty
//                cabins 519 m up: the tram keeps running, and the hold latched at the next dwell puts A at the top, B at the base.
// - LH171-HOLD   ShuttleProfile.HoldPoint: a power loss holds in place (mid-line too, leg Up / Down, never read as docked) and resumes from
//                the cut; a Close holds at the dock and resumes from the dwell's start; power back on a closed lift finishes the run.
// - LH171-RESUME ResumePhaseS: a held tram that runs again starts where it stands (2000 random cuts and reopens, either hold kind), where
//                the old shared clock place jumped; after a reopen at the top it dwells, then leaves down smoothly.
// - LH171-SRC    the wiring: Gate keeps a powered closed tram Running while it is mid-line (running, or held mid-line by a power loss),
//                MovePass re-gates once the cabins dock, and one line is logged when a Close waits for the cabins.
// - LH171-PHASE-SRC  every profile read goes through the tram's Clock; Rebuild and ApplyState resume the clock before the latch drops;
//                Running → Held latches HoldPoint (in place without power); a held tram's leg is the latched leg.

using System;
using System.IO;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class TramCloseTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";
        private const double L = 1314.0, V = 10.0, A = 0.8, D = 60.0;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Rule(check);
            Field(check);
            Hold(check);
            Resume(check);
            Sources(check);
        }

        private static void Rule(Func<bool, string, string, bool> check)
        {
            const string W = "r171/LH171-RULE";
            check(ShuttleProfile.CloseFinishesRun(ShuttleLeg.Up) && ShuttleProfile.CloseFinishesRun(ShuttleLeg.Down) &&
                  !ShuttleProfile.CloseFinishesRun(ShuttleLeg.DwellBase) && !ShuttleProfile.CloseFinishesRun(ShuttleLeg.DwellTop), W,
                  "CloseFinishesRun: the run finishes only while the cabins travel");
            check(ShuttleProfile.CloseParkFractionA(ShuttleLeg.Up) == 1.0 && ShuttleProfile.CloseParkFractionA(ShuttleLeg.DwellTop) == 1.0 &&
                  ShuttleProfile.CloseParkFractionA(ShuttleLeg.Down) == 0.0 && ShuttleProfile.CloseParkFractionA(ShuttleLeg.DwellBase) == 0.0, W,
                  "CloseParkFractionA: A parks at the terminal it is heading to (top on the way up, base on the way down)");
        }

        /// <summary>The first time on cabin A's up leg at which it is at least dM from the base.</summary>
        private static double TimeUpAt(double dM)
        {
            double trip = ShuttleProfile.TripTimeS(L, V, A);
            for (double t = 0.0; t <= trip; t += 0.01)
                if (ShuttleProfile.DistanceAt(t, L, V, A) >= dM)
                    return D + t;
            return D + trip;
        }

        /// <summary>Simulates a Close at timeS: runs while CloseFinishesRun, latches HoldFractionA at the first dwell. A's park u.</summary>
        private static double ParkAfterClose(double timeS, out double waitedS)
        {
            double t = timeS;
            ShuttleProfile.FractionA(t, L, V, A, D, out ShuttleLeg leg);
            while (ShuttleProfile.CloseFinishesRun(leg))
            {
                t += 0.05;
                ShuttleProfile.FractionA(t, L, V, A, D, out leg);
            }
            waitedS = t - timeS;
            return ShuttleProfile.HoldPoint(t, L, V, A, D, false, out _, out _);
        }

        private static void Field(Func<bool, string, string, bool> check)
        {
            const string W = "r171/LH171-FIELD";
            double trip = ShuttleProfile.TripTimeS(L, V, A);

            // the loaded case: A 58 m below the top heading up, B (u_B = 1 - u_A) 67 m above the base heading down
            double t1 = TimeUpAt(L - 58.0);
            double u1 = ShuttleProfile.FractionA(t1, L, V, A, D, out ShuttleLeg leg1);
            check(leg1 == ShuttleLeg.Up && Math.Abs((1.0 - u1) * L - 58.0) < 1.0, W, $"setup: A is not 58 m below the top heading up ({leg1}, {(1.0 - u1) * L:F1} m)");
            check(ShuttleProfile.CloseFinishesRun(leg1) && ShuttleProfile.CloseParkFractionA(leg1) == 1.0, W,
                  "a Close with A 58 m below the top does not finish the run to the top");
            // the snap this rule avoids: an instant hold puts A back at the base it last left
            check(ShuttleProfile.HoldFractionA(t1, L, V, A, D, out _) == 0.0, W, "the baseline: an instant hold is not the base A last left");
            double park1 = ParkAfterClose(t1, out double wait1);
            check(park1 == 1.0 && 1.0 - park1 == 0.0, W, $"A 58 m below the top does not park at the top with B at the base (A u {park1})");
            check(wait1 > 0.0 && wait1 < trip, W, $"the finish is not shorter than one trip ({wait1:F1} s of {trip:F1} s)");

            // B 67 m above the base heading down = A 67 m below the top heading up: same configuration, A to the top, B to the base
            double t2 = TimeUpAt(L - 67.0);
            double park2 = ParkAfterClose(t2, out _);
            check(park2 == 1.0, W, "B 67 m above the base heading down does not park at the base");

            // the empty repro: cabins 519 m up (A heading up) continue to their next terminal
            double t3 = TimeUpAt(519.0);
            ShuttleProfile.FractionA(t3, L, V, A, D, out ShuttleLeg leg3);
            double park3 = ParkAfterClose(t3, out _);
            check(leg3 == ShuttleLeg.Up && park3 == 1.0, W, $"empty cabins 519 m up do not continue to the top ({leg3}, A u {park3})");

            // the mirror: A 519 m down from the top on the down leg parks at the base
            double t4 = D + trip + D + (t3 - D);
            ShuttleProfile.FractionA(t4, L, V, A, D, out ShuttleLeg leg4);
            double park4 = ParkAfterClose(t4, out _);
            check(leg4 == ShuttleLeg.Down && park4 == 0.0, W, $"A on its way down does not park at the base ({leg4}, A u {park4})");

            // a Close in a dwell holds at once at that dock (the docked unload at the base keeps its hold)
            ParkAfterClose(D * 0.5, out double wait5);
            check(wait5 == 0.0 && ShuttleProfile.HoldFractionA(D * 0.5, L, V, A, D, out _) == 0.0, W,
                  "a Close in the base dwell does not hold at once at the base");
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "r171/LH171-SRC";
            string src = File.ReadAllText(Path.Combine(Dir, "TramShuttleSystem.cs"));
            int gate = src.IndexOf("private ShuttleState Gate(Run run, double timeS, out string why)", StringComparison.Ordinal);
            int guard = gate < 0 ? -1 : src.IndexOf("LiftServedRule.IsPowered(run.Power) && run.StateKnown", gate, StringComparison.Ordinal);
            int running = gate < 0 ? -1 : src.IndexOf("(run.State == ShuttleState.Running && MidLine(run, timeS))", gate, StringComparison.Ordinal);
            int heldMid = gate < 0 ? -1 : src.IndexOf("(run.State == ShuttleState.Held && run.HasLatch && ShuttleProfile.CloseFinishesRun(run.HoldLeg))", gate, StringComparison.Ordinal);
            int finish = gate < 0 ? -1 : src.IndexOf("why = FinishingWhy;", gate, StringComparison.Ordinal);
            int held = gate < 0 ? -1 : src.IndexOf("return ShuttleState.Held;", gate, StringComparison.Ordinal);
            check(gate >= 0 && guard > gate && running > guard && heldMid > running && finish > heldMid && held > finish, W,
                  "Gate does not keep a powered closed tram Running while it is mid-line (running, or held mid-line by a power loss)");
            check(src.Contains("ShuttleProfile.CloseFinishesRun(leg)"), W, "MidLine does not read ShuttleProfile.CloseFinishesRun");
            check(src.Contains("run.State == ShuttleState.Running && run.StateWhy == FinishingWhy && !MidLine(run, timeS)") &&
                  src.Contains("ReGate(run, timeS);"), W, "MovePass does not re-gate once the finishing cabins dock");
            check(src.Contains("LogFinishing(run, timeS);") && src.Contains("closed mid-line: the cabins finish their"), W,
                  "no line is logged when a Close waits for the cabins");

            const string WP = "r171/LH171-PHASE-SRC";
            check(src.Contains("private static double Clock(Run run, double timeS) => timeS - run.PhaseS;") &&
                  !src.Contains("FractionA(timeS, run.L"), WP, "a profile read skips the tram's clock (FractionA(timeS, ...) without Clock)");
            int rebuildResume = src.IndexOf("ResumeFromHold(run, gate, timeS);   // a held tram", StringComparison.Ordinal);
            int assign = rebuildResume < 0 ? -1 : src.IndexOf("AssignCabins(run, gate, timeS, out double holdHint);", rebuildResume, StringComparison.Ordinal);
            check(rebuildResume >= 0 && assign > rebuildResume && assign - rebuildResume < 200, WP,
                  "Rebuild does not resume the held tram's clock before AssignCabins");
            int apply = src.IndexOf("private void ApplyState(", StringComparison.Ordinal);
            int applyResume = apply < 0 ? -1 : src.IndexOf("ResumeFromHold(run, gate, timeS);", apply, StringComparison.Ordinal);
            int applyLatch = apply < 0 ? -1 : src.IndexOf("run.HasLatch = true;", apply, StringComparison.Ordinal);
            check(apply >= 0 && applyResume > apply && applyLatch > applyResume, WP, "ApplyState does not resume the clock before it drops the latch");
            check(src.Contains("bool inPlace = !LiftServedRule.IsPowered(run.Power);") &&
                  src.Contains("inPlace, out run.HoldLeg, out run.HoldTau);"), WP,
                  "Running → Held does not latch ShuttleProfile.HoldPoint (in place at a power loss)");
            check(src.Contains("leg = run.HoldLeg;"), WP, "a held tram's leg is not the latched leg (a mid-line hold would read as docked)");
        }

        private static void Hold(Func<bool, string, string, bool> check)
        {
            const string W = "r171/LH171-HOLD";
            double trip = ShuttleProfile.TripTimeS(L, V, A);
            double period = ShuttleProfile.PeriodS(L, V, A, D);

            // a power loss with A 519 m up: held in place, mid-line, leg Up; resumes from the cut
            double t = TimeUpAt(519.0) + 7.0 * period;
            double uRun = ShuttleProfile.FractionA(t, L, V, A, D, out ShuttleLeg legRun);
            double uHeld = ShuttleProfile.HoldPoint(t, L, V, A, D, true, out ShuttleLeg legHeld, out double tauHeld);
            check(legRun == ShuttleLeg.Up && legHeld == ShuttleLeg.Up && Math.Abs(uHeld - uRun) < 1e-12 && Math.Abs(uHeld * L - 519.0) < 1.0, W,
                  $"a power loss 519 m up does not hold in place (u {uHeld:F4} {legHeld}, running u {uRun:F4})");
            check(Math.Abs(tauHeld - (TimeUpAt(519.0))) < 1e-6, W, $"the resume time of a mid-line hold is not the cut ({tauHeld:F3} s)");
            check(ShuttleProfile.CabinAtBaseDock(legHeld) == -1, W, "a cabin held mid-line reads as docked (riders would unload mid-air)");
            // its power back while the lift is closed: the run finishes to the top (A), the base (B)
            check(ShuttleProfile.CloseFinishesRun(legHeld) && ShuttleProfile.CloseParkFractionA(legHeld) == 1.0, W,
                  "a tram held mid-line does not finish its run when the power is back on a closed lift");

            // a Close (not in place) in the top dwell: A at the top, a full dwell when it runs again
            double tTop = D + trip + 20.0 + 3.0 * period;
            double uTop = ShuttleProfile.HoldPoint(tTop, L, V, A, D, false, out ShuttleLeg legTop, out double tauTop);
            check(uTop == 1.0 && legTop == ShuttleLeg.DwellTop && Math.Abs(tauTop - (D + trip + ShuttleProfile.ResumeIntoDwellS)) < 1e-9, W,
                  $"a Close in the top dwell does not hold at the top from the dwell's start ({uTop} {legTop} τ {tauTop:F2})");
            double uBase = ShuttleProfile.HoldPoint(D * 0.5, L, V, A, D, false, out ShuttleLeg legBase, out double tauBase);
            check(uBase == 0.0 && legBase == ShuttleLeg.DwellBase && tauBase == ShuttleProfile.ResumeIntoDwellS, W, "a Close in the base dwell does not hold at the base (τ just inside the dwell)");
            // a power loss in a dwell: in place = that dock
            double uDock = ShuttleProfile.HoldPoint(tTop, L, V, A, D, true, out ShuttleLeg legDock, out double tauDock);
            check(uDock == 1.0 && legDock == ShuttleLeg.DwellTop && Math.Abs(tauDock - (D + trip + ShuttleProfile.ResumeIntoDwellS)) < 1e-9, W, "a power loss in the top dwell does not hold at the top");
            check(ShuttleProfile.DwellStartTauS(ShuttleLeg.Up, L, V, A, D) == 0.0 && ShuttleProfile.DwellStartTauS(ShuttleLeg.DwellTop, -1.0, V, A, D) == 0.0 &&
                  ShuttleProfile.HoldPoint(double.NaN, L, V, A, D, true, out ShuttleLeg legBad, out double tauBad) == 0.0 &&
                  legBad == ShuttleLeg.DwellBase && tauBad == 0.0, W, "invalid input does not give 0, DwellBase, τ 0");
        }

        private static void Resume(Func<bool, string, string, bool> check)
        {
            const string W = "r171/LH171-RESUME";
            double trip = ShuttleProfile.TripTimeS(L, V, A);
            double period = ShuttleProfile.PeriodS(L, V, A, D);
            var rng = new Random(171);
            double worst = 0.0, worstBaseline = 0.0;
            int legMismatch = 0;
            for (int i = 0; i < 2000; i++)
            {
                bool inPlace = (i & 1) == 0;
                double cut = rng.NextDouble() * 50000.0;
                double held = ShuttleProfile.HoldPoint(cut, L, V, A, D, inPlace, out ShuttleLeg legHeld, out double tau);
                double reopen = cut + rng.NextDouble() * 20000.0;   // any later render time
                double phase = ShuttleProfile.ResumePhaseS(reopen, tau);
                double u = ShuttleProfile.FractionA(reopen - phase, L, V, A, D, out ShuttleLeg leg);
                worst = Math.Max(worst, Math.Abs(u - held) * L);
                if (leg != legHeld)
                    legMismatch++;
                // the old rule jumped to the shared clock place
                worstBaseline = Math.Max(worstBaseline, Math.Abs(ShuttleProfile.FractionA(reopen, L, V, A, D, out _) - held) * L);
            }
            check(worst < 0.01 && legMismatch == 0, W, $"a held tram does not resume where it stands (worst {worst:F4} m, {legMismatch} leg mismatch(es))");
            check(worstBaseline > 100.0, W, $"the baseline: the shared clock place no longer differs from the hold ({worstBaseline:F1} m)");

            // after a Close at the top: the cabins wait one full dwell, then A leaves down without a jump
            double tau0 = ShuttleProfile.DwellStartTauS(ShuttleLeg.DwellTop, L, V, A, D);
            double reopenS = 98765.4;
            double ph = ShuttleProfile.ResumePhaseS(reopenS, tau0);
            double uWait = ShuttleProfile.FractionA(reopenS + D - 0.5 - ph, L, V, A, D, out ShuttleLeg legWait);
            double uGo = ShuttleProfile.FractionA(reopenS + D + 1.0 - ph, L, V, A, D, out ShuttleLeg legGo);
            check(uWait == 1.0 && legWait == ShuttleLeg.DwellTop && legGo == ShuttleLeg.Down && (1.0 - uGo) * L < 1.0, W,
                  $"after a reopen at the top the tram does not dwell, then leave down smoothly ({legWait} {uWait}, {legGo} {(1.0 - uGo) * L:F2} m)");
            check(Math.Abs(period - 2.0 * (trip + D)) < 1e-9, W, "the period changed");
        }
    }
}
