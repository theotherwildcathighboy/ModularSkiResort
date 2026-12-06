// LD-H (1.1 T354a, T354-DESIGN section 8): a hazard closure reaches a lift only through the Close path. Where-tags `hazard-lift/LD-H-n`.
//   LD-H-1  TopBlocksBoarding: a top whose runs are all closed (the player's Close or a hazard: both read Open = false) and with no
//           transfer blocks boarding; a top with no run, an open run or a transfer never does.
//   LD-H-2  IsClosedForRiders: the player's Close, a blocked top, a destroyed base or top station each close the lift for riders.
//   LD-H-3  ChairPin's gate with that input: the lift runs until empty, then holds (LiftLoopHold.ClosedForGate).
//   LD-H-4  Riders in the line or holding take the Close lift reroute (SkiCustodyRules CloseLift -> Reroute; families keep the R9 capped
//           wait, PartyTests); a rider on a carrier is not touched (rides it out).
//   LD-H-5  HazardRules' mirrors equal the TrailRules constants (saved values: the player's Close bit, the trail kinds).
// The ECS side (SkiCarrierSystem.PublishTopBlocked, SkiRiderSystem.IsLiftClosedForRiders) is test slot 8 (T354A-REPORT).

using System;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class HazardLiftTests
    {
        private const string Tag = "hazard-lift/";
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            TopBlocks();
            ClosedForRiders();
            Gate();
            Custody();
            Mirrors();
        }

        private static void Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static void TopBlocks()
        {
            // a summit with two trails: the player closes both (or a hazard closes both): Open = false for both
            Check(HazardRules.TopBlocksBoarding(2, 0, 0), "LD-H-1", "two runs, none open, no transfer: does not block (player Close case)");
            bool playerOpenA = HazardRules.TakesSkiers(HazardRules.FlagPlayerClosed, false, HazardReason.None);
            bool hazardOpenB = HazardRules.TakesSkiers(0, true, HazardReason.Danger);
            int open = (playerOpenA ? 1 : 0) + (hazardOpenB ? 1 : 0);
            Check(HazardRules.TopBlocksBoarding(2, open, 0), "LD-H-1", "one player-closed and one hazard-closed run: does not block");
            int openOff = (HazardRules.TakesSkiers(0, false, HazardReason.Danger) ? 1 : 0);
            Check(!HazardRules.TopBlocksBoarding(1, openOff, 0), "LD-H-1", "hazards off: a hazard reason blocks the top");
            Check(!HazardRules.TopBlocksBoarding(2, 1, 0), "LD-H-1", "one open run blocks");
            Check(!HazardRules.TopBlocksBoarding(2, 0, 1), "LD-H-1", "a top transfer (another lift leads on) blocks");
            Check(!HazardRules.TopBlocksBoarding(0, 0, 0), "LD-H-1", "a top with no run (a lift before its trails) blocks");
        }

        private static void ClosedForRiders()
        {
            Check(!HazardRules.IsClosedForRiders(false, false, false, false), "LD-H-2", "an open lift reads closed");
            Check(HazardRules.IsClosedForRiders(true, false, false, false), "LD-H-2", "the player's Close does not close");
            Check(HazardRules.IsClosedForRiders(false, true, false, false), "LD-H-2", "a blocked top does not close");
            Check(HazardRules.IsClosedForRiders(false, false, true, false) && HazardRules.IsClosedForRiders(false, false, false, true),
                  "LD-H-2", "a destroyed station does not close");
        }

        private static void Gate()
        {
            bool closed = HazardRules.IsClosedForRiders(false, HazardRules.TopBlocksBoarding(1, 0, 0), false, false);
            Check(!LiftLoopHold.ClosedForGate(false, closed, true), "LD-H-3", "a hazard-blocked lift with riders aboard holds (must run until empty)");
            Check(LiftLoopHold.ClosedForGate(false, closed, false), "LD-H-3", "a hazard-blocked empty lift runs");
            Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, closed, false)) == LoopGate.Hold,
                  "LD-H-3", "GateOf does not hold the empty blocked lift");
            Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, closed, true)) == LoopGate.Run,
                  "LD-H-3", "GateOf holds the occupied blocked lift");
        }

        private static void Custody()
        {
            Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, "LD-H-4",
                  "a line rider at a closed lift is not rerouted");
            Check(SkiCustodyRules.Decide(CustodyState.Holding, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, "LD-H-4",
                  "a holding rider at a closed lift is not rerouted");
        }

        private static void Mirrors()
        {
            Check(HazardRules.FlagPlayerClosed == TrailRules.FlagClosed, "LD-H-5", "FlagPlayerClosed != TrailRules.FlagClosed");
            Check(HazardRules.TrailKindGroomed == TrailRules.TrailGroomed && HazardRules.TrailKindNatural == TrailRules.TrailNatural &&
                  HazardRules.TrailKindBowl == TrailRules.TrailBowl, "LD-H-5", "trail kind mirrors != TrailRules");
        }
    }
}
