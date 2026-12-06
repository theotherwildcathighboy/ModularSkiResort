// The one place a hazard reaches skiers and lifts (1.1 T354a, T354-DESIGN sections 2.2 and 2.4). Pure file (System only), linked into
// tests/ResortBatch (HZ-OFF, HZ-GATE) and tests/LiftBatch (LD-H).
//   TakesSkiers          a trail takes new skiers: the player has not closed it and, with "Mountain hazards" on, no hazard closes it.
//                        Closures are ENTRY-ONLY: a skier on a closing trail skis it out (PickExit / Finish as for the player's Close).
//   TopBlocksBoarding    a loop lift (chair, gondola) whose top offers runs, every one of them closed (player or hazard), and no top
//                        transfer, takes no new riders. A tram never blocks: it is a sightseeing ride (LiftServedRule.HoldsWhenClosed's
//                        exemption). Independent of the hazard switch: it fixes the player's own Close too (T354-DESIGN idea 10.1).
//                        Without it a day rider that reaches such a top takes the hidden lap down to its line and the Close reroute
//                        (SkiRiderSystem.UnloadAtTop, DayAtTop); only a non-day rider, or one whose line anchor cannot be made, is
//                        released at the top (L1). So the rule stops pointless laps; it does not prevent a release (critique M5).
//   IsClosedForRiders    BOARDING only (the rider proximity pass, the reroute, the board lamp, the ski-day lift capacity): player ||
//                        top blocked || a destroyed station (call 1 = B, DestroyedRules).
//   IsClosedForLoop      the loop gate's close input (ChairPin, TramShuttle; LiftLoopHold.ClosedForGate: run until empty, then hold):
//                        the player's Close only, as before T354a (critique M4). A top-blocked lift keeps its carriers moving, empty; a
//                        destroyed station stops them through the power read (DestroyedRules.LiftPowerOf). The hub's Close button and its
//                        state keep IsPlayerClosed; the hub's "no open trail at the top" state is T354c's.
//   ReadyToPass          the hazard pass runs only once the patrol lists exist (critique M1).
// The hazard system never calls a custody API (gate HAZARDCUSTODY, tools/check-custody.js).

namespace SkiResortMod.Systems
{
    /// <summary>Why a trail takes no skiers for a hazard (the hub's reason; None = it takes skiers as far as hazards go).</summary>
    public enum HazardReason : byte { None = 0, Control = 1, Danger = 2, Debris = 3 }

    public static class HazardRules
    {
        // Mirrors of TrailRules (saved values that never change), so this file and AvalancheRules stay pure without TrailRules' chain.
        // Gate: LiftBatch LD-H asserts each equals its TrailRules constant.
        public const int FlagPlayerClosed = 1 << 1;   // TrailRules.FlagClosed
        public const byte TrailKindGroomed = 1, TrailKindNatural = 2, TrailKindBowl = 4;   // TrailRules.TrailGroomed / TrailNatural / TrailBowl

        /// <summary>A trail takes new skiers. <paramref name="hazardsOn"/> = the "Mountain hazards" switch: off reads the player's Close
        /// only, bit for bit today's open state (HZ-OFF).</summary>
        public static bool TakesSkiers(int trailFlags, bool hazardsOn, HazardReason hazard) =>
            (trailFlags & FlagPlayerClosed) == 0 && !ClosesTrail(hazardsOn, hazard);

        /// <summary>A hazard closes the trail: the switch is on and the trail has a reason. The one rule TakesSkiers and the signs' closed
        /// layer (TrailSignSystem.HazardClosed, T355b, r13 batch 4) share, so a rope never stands on a trail skiers still enter.</summary>
        public static bool ClosesTrail(bool hazardsOn, HazardReason hazard) => hazardsOn && hazard != HazardReason.None;

        /// <summary>The lift's top offers <paramref name="runsAtTop"/> runs (open or closed), <paramref name="openRunsAtTop"/> of them open,
        /// and <paramref name="transfersAtTop"/> top transfers. Blocks boarding only for a loop lift (not <paramref name="shuttle"/>) when
        /// there are runs and none is open and no transfer leads on. A top with no run at all (a lift before any trail, a 1.0.x area resort
        /// the graph does not see) never blocks.</summary>
        public static bool TopBlocksBoarding(int runsAtTop, int openRunsAtTop, int transfersAtTop, bool shuttle) =>
            !shuttle && runsAtTop > 0 && openRunsAtTop <= 0 && transfersAtTop <= 0;

        /// <summary>No new riders at this lift: the player's Close (base or top), its top blocked, or a destroyed base or top station.
        /// Boarding readers only; the loop gate reads IsClosedForLoop.</summary>
        public static bool IsClosedForRiders(bool playerClosed, bool topBlocked, bool baseDestroyed, bool topDestroyed) =>
            playerClosed || topBlocked || baseDestroyed || topDestroyed;

        /// <summary>The loop gate's close input: the player's Close at either station, nothing else (a top block never stops carriers).</summary>
        public static bool IsClosedForLoop(bool playerClosed, bool topBlocked) => playerClosed;

        /// <summary>The hazard pass may run: the attraction model has published its patrol lists this load (a recompute ran, or the model is
        /// inactive: then every run reads uncovered, logged once) and the run catalog is armed and has rebuilt its rows once this load
        /// (<paramref name="catalogReady"/>). Before that every trail would read uncovered for one pass (critique M1).</summary>
        public static bool ReadyToPass(bool attractionActive, int attractionRecomputes, bool catalogReady) =>
            catalogReady && (!attractionActive || attractionRecomputes > 0);
    }
}
