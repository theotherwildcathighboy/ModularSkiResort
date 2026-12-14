// A tram closed while its cabins are mid-line finishes its run: each cabin docks at the terminal it is heading to, then the hold latches
// there (no snap back to the terminal it last left). Where-tags `LH171-*`.
// - LH171-RULE   ShuttleProfile.CloseFinishesRun / CloseParkFractionA: the run finishes while the cabins travel; A parks at the top on
//                the way up (B at the base), at the base on the way down; a dwell holds at once at the dock it stands at.
// - LH171-R169   the r169 numbers on a 1314 m line: A 58 m below the top heading up (B 67 m above the base heading down) and the empty
//                cabins 519 m up: the tram keeps running, and the hold latched at the next dwell puts A at the top, B at the base.
// - LH171-SRC    the wiring: Gate keeps a powered closed tram Running while MidLine (a power loss still holds at once), MovePass
//                re-gates once the cabins dock, and one line is logged when a Close waits for the cabins.

using System;
using System.IO;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class R171Tests
    {
        private const string Dir = "mod/SkiResortMod/Systems";
        private const double L = 1314.0, V = 10.0, A = 0.8, D = 60.0;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Rule(check);
            R169(check);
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
            return ShuttleProfile.HoldFractionA(t, L, V, A, D, out _);
        }

        private static void R169(Func<bool, string, string, bool> check)
        {
            const string W = "r171/LH171-R169";
            double trip = ShuttleProfile.TripTimeS(L, V, A);

            // the loaded case: A 58 m below the top heading up, B (u_B = 1 - u_A) 67 m above the base heading down
            double t1 = TimeUpAt(L - 58.0);
            double u1 = ShuttleProfile.FractionA(t1, L, V, A, D, out ShuttleLeg leg1);
            check(leg1 == ShuttleLeg.Up && Math.Abs((1.0 - u1) * L - 58.0) < 1.0, W, $"setup: A is not 58 m below the top heading up ({leg1}, {(1.0 - u1) * L:F1} m)");
            check(ShuttleProfile.CloseFinishesRun(leg1) && ShuttleProfile.CloseParkFractionA(leg1) == 1.0, W,
                  "a Close with A 58 m below the top does not finish the run to the top");
            // the old rule: holding at once snapped A back to the base it last left (the r169 defect)
            check(ShuttleProfile.HoldFractionA(t1, L, V, A, D, out _) == 0.0, W, "the r169 baseline: an instant hold is not the base A last left");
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

            // a Close in a dwell holds at once at that dock (r168's docked unload at the base keeps its hold)
            ParkAfterClose(D * 0.5, out double wait5);
            check(wait5 == 0.0 && ShuttleProfile.HoldFractionA(D * 0.5, L, V, A, D, out _) == 0.0, W,
                  "a Close in the base dwell does not hold at once at the base");
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "r171/LH171-SRC";
            string src = File.ReadAllText(Path.Combine(Dir, "TramShuttleSystem.cs"));
            int gate = src.IndexOf("private ShuttleState Gate(Run run, double timeS, out string why)", StringComparison.Ordinal);
            int finish = gate < 0 ? -1 : src.IndexOf("why = FinishingWhy;", gate, StringComparison.Ordinal);
            int guard = gate < 0 ? -1 : src.IndexOf("LiftServedRule.IsPowered(run.Power) && run.StateKnown && run.State == ShuttleState.Running", gate, StringComparison.Ordinal);
            int held = gate < 0 ? -1 : src.IndexOf("return ShuttleState.Held;", gate, StringComparison.Ordinal);
            check(gate >= 0 && guard > gate && finish > guard && held > finish, W,
                  "Gate does not keep a powered, running, mid-line closed tram Running before it holds");
            check(src.Contains("ShuttleProfile.CloseFinishesRun(leg)"), W, "MidLine does not read ShuttleProfile.CloseFinishesRun");
            check(src.Contains("run.State == ShuttleState.Running && run.StateWhy == FinishingWhy && !MidLine(run, timeS)") &&
                  src.Contains("ReGate(run, timeS);"), W, "MovePass does not re-gate once the finishing cabins dock");
            check(src.Contains("LogFinishing(run, timeS);") && src.Contains("closed mid-line: the cabins finish their"), W,
                  "no line is logged when a Close waits for the cabins");
        }
    }
}
