// LD-H (1.1 T354a, T354-DESIGN section 8): a hazard closure reaches a lift only through the Close path. Where-tags `hazard-lift/LD-H-n`.
//   LD-H-1  TopBlocksBoarding: a top whose runs are all closed (the player's Close or a hazard: both read Open = false) and with no
//           transfer blocks boarding of a loop lift; a top with no run, an open run or a transfer never does; a tram never (its
//           sightseeing exemption, LiftServedRule.HoldsWhenClosed; critique M4). With the switch off on a released save the only change
//           is the all-player-closed top: it blocks a chair, never the tram.
//   LD-H-2  IsClosedForRiders (boarding): the player's Close, a blocked top, a destroyed base or top station each close the lift for riders.
//   LD-H-3  The loop gate (ChairPin, TramShuttle) reads IsClosedForLoop: the player's Close only. A blocked top keeps the carriers
//           running, empty (critique M4); the player's Close runs until empty, then holds (LiftLoopHold.ClosedForGate), as before T354a.
//   LD-H-4  Riders in the line or holding take the Close lift reroute (SkiCustodyRules CloseLift -> Reroute; families keep the R9 capped
//           wait, PartyTests); a rider on a carrier is not touched (rides it out).
//   LD-H-5  HazardRules' mirrors equal the TrailRules constants (saved values: the player's Close bit, the trail kinds).
//   LD-H-6  A destroyed station, ONE rule (critique M5): a power cut. The loop holds at once, even occupied (no run until empty); chair
//           riders take the power-cut release; line and holding riders take the Close reroute (boarding reads the destroyed station).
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
            DestroyedLift();
        }

        private static void Check(bool cond, string where, string msg) => s_Check(cond, Tag + where, msg);

        private static void TopBlocks()
        {
            // a summit with two trails: the player closes both (or a hazard closes both): Open = false for both
            Check(HazardRules.TopBlocksBoarding(2, 0, 0, false), "LD-H-1", "two runs, none open, no transfer: does not block (player Close case)");
            bool playerOpenA = HazardRules.TakesSkiers(HazardRules.FlagPlayerClosed, false, HazardReason.None);
            bool hazardOpenB = HazardRules.TakesSkiers(0, true, HazardReason.Danger);
            int open = (playerOpenA ? 1 : 0) + (hazardOpenB ? 1 : 0);
            Check(HazardRules.TopBlocksBoarding(2, open, 0, false), "LD-H-1", "one player-closed and one hazard-closed run: does not block");
            Check(!HazardRules.TopBlocksBoarding(2, open, 0, true), "LD-H-1", "the tram is top-blocked (it is a sightseeing ride)");
            int openOff = (HazardRules.TakesSkiers(0, false, HazardReason.Danger) ? 1 : 0);
            Check(!HazardRules.TopBlocksBoarding(1, openOff, 0, false), "LD-H-1", "hazards off: a hazard reason blocks the top");
            Check(!HazardRules.TopBlocksBoarding(2, 1, 0, false), "LD-H-1", "one open run blocks");
            Check(!HazardRules.TopBlocksBoarding(2, 0, 1, false), "LD-H-1", "a top transfer (another lift leads on) blocks");
            Check(!HazardRules.TopBlocksBoarding(0, 0, 0, false), "LD-H-1", "a top with no run (a lift before its trails) blocks");
            // switch off, released save: every run at the top player-closed. The chair stops boarding (the one allowed change), the tram
            // keeps boarding, and neither loop stops (the loop input is the lift's own Close, not pressed)
            int offOpen = (HazardRules.TakesSkiers(HazardRules.FlagPlayerClosed, false, HazardReason.None) ? 1 : 0) +
                          (HazardRules.TakesSkiers(HazardRules.FlagPlayerClosed, false, HazardReason.Danger) ? 1 : 0);
            bool chairBlocked = HazardRules.TopBlocksBoarding(2, offOpen, 0, false), tramBlocked = HazardRules.TopBlocksBoarding(2, offOpen, 0, true);
            Check(chairBlocked && !tramBlocked, "LD-H-1", "switch off, all trails player-closed: chair " + chairBlocked + ", tram " + tramBlocked +
                  " (want true, false)");
            Check(!HazardRules.IsClosedForLoop(false, chairBlocked) && !HazardRules.IsClosedForRiders(false, tramBlocked, false, false), "LD-H-1",
                  "switch off: the chair loop stops or the tram stops boarding");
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
            // a hazard-blocked top: boarding stops, the loop keeps running (empty or not)
            bool blocked = HazardRules.TopBlocksBoarding(1, 0, 0, false);
            bool loop = HazardRules.IsClosedForLoop(false, blocked);
            Check(blocked && HazardRules.IsClosedForRiders(false, blocked, false, false), "LD-H-3", "setup: the blocked top takes riders");
            foreach (bool occupied in new[] { false, true })
                Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, loop, occupied)) == LoopGate.Run,
                      "LD-H-3", "a top-blocked lift (occupied " + occupied + ") holds its carriers");
            // the player's Close: run until empty, then hold (unchanged)
            bool player = HazardRules.IsClosedForLoop(true, false);
            Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, player, true)) == LoopGate.Run,
                  "LD-H-3", "the player-closed lift holds with riders aboard");
            Check(LiftLoopHold.GateOf(true, true, LiftPower.Powered, LiftLoopHold.ClosedForGate(false, player, false)) == LoopGate.Hold,
                  "LD-H-3", "the player-closed empty lift runs");
        }

        private static void Custody()
        {
            Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, "LD-H-4",
                  "a line rider at a closed lift is not rerouted");
            Check(SkiCustodyRules.Decide(CustodyState.Holding, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, "LD-H-4",
                  "a holding rider at a closed lift is not rerouted");
        }

        private static void DestroyedLift()
        {
            foreach ((bool b, bool t) in new[] { (true, false), (false, true), (true, true) })
            {
                LiftPower p = DestroyedRules.LiftPowerOf(LiftPower.Unknown, b, t);
                string at = "base " + b + " top " + t;
                Check(p == LiftPower.NoPower, "LD-H-6", at + ": a destroyed station is not a power cut");
                foreach (bool occupied in new[] { false, true })
                    Check(LiftLoopHold.GateOf(true, true, p, LiftLoopHold.ClosedForGate(false, false, occupied)) == LoopGate.Hold, "LD-H-6",
                          at + ", occupied " + occupied + ": the ruin runs (it must stop at once, no run until empty)");
                Check(HazardRules.IsClosedForRiders(false, false, b, t), "LD-H-6", at + ": boarding stays open at a ruin");
            }
            Check(DestroyedRules.LiftPowerOf(LiftPower.Powered, false, false) == LiftPower.Powered, "LD-H-6", "standing stations changed the power");
            Check(SkiCustodyRules.Decide(CustodyState.Chair, CustodyEvent.PowerCut, true, false) == CustodyOutcome.Release, "LD-H-6",
                  "a chair rider at a ruin is not released by the power cut");
            Check(SkiCustodyRules.PowerDebounceFrames == 2048u, "LD-H-6", "the power-cut debounce moved (the report names 2,048 frames)");
            Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute &&
                  SkiCustodyRules.Decide(CustodyState.Holding, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, "LD-H-6",
                  "line and holding riders at a ruin are not rerouted");
            Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.PowerCut, true, false) == CustodyOutcome.Untouched &&
                  SkiCustodyRules.Decide(CustodyState.Holding, CustodyEvent.PowerCut, true, false) == CustodyOutcome.Untouched, "LD-H-6",
                  "the power cut itself moves line or holding riders (the reroute is the boarding read's job)");
        }

        private static void Mirrors()
        {
            Check(HazardRules.FlagPlayerClosed == TrailRules.FlagClosed, "LD-H-5", "FlagPlayerClosed != TrailRules.FlagClosed");
            Check(HazardRules.TrailKindGroomed == TrailRules.TrailGroomed && HazardRules.TrailKindNatural == TrailRules.TrailNatural &&
                  HazardRules.TrailKindBowl == TrailRules.TrailBowl, "LD-H-5", "trail kind mirrors != TrailRules");
        }
    }
}
