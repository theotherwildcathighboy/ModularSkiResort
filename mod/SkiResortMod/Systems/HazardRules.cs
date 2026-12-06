// The one place a hazard reaches skiers and lifts (1.1 T354a, T354-DESIGN sections 2.2 and 2.4). Pure file (System only), linked into
// tests/ResortBatch (HZ-OFF) and tests/LiftBatch (LD-H).
//   TakesSkiers          a trail takes new skiers: the player has not closed it and, with "Mountain hazards" on, no hazard closes it.
//                        Closures are ENTRY-ONLY: a skier on a closing trail skis it out (PickExit / Finish as for the player's Close).
//   TopBlocksBoarding    a lift whose top offers runs, every one of them closed (player or hazard), and no top transfer, takes no riders:
//                        without it, closing every trail from a summit releases riders at the top. Independent of the hazard switch (it
//                        fixes the player's own Close too, T354-DESIGN idea 10.1).
//   IsClosedForRiders    the boarding predicate of the readers that meant "player closed" (ChairPin, TramShuttle, the rider proximity
//                        pass, the reroute, the ski-day lift capacity, the board lamp): player || top blocked || a destroyed station
//                        (call 1 = B, DestroyedRules). The hub's Close button keeps IsPlayerClosed. Close semantics: run until empty,
//                        line riders take the L2 reroute.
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
            (trailFlags & FlagPlayerClosed) == 0 && !(hazardsOn && hazard != HazardReason.None);

        /// <summary>The lift's top offers <paramref name="runsAtTop"/> runs (open or closed), <paramref name="openRunsAtTop"/> of them open,
        /// and <paramref name="transfersAtTop"/> top transfers. Blocks boarding only when there are runs and none is open and no transfer
        /// leads on. A top with no run at all (a lift before any trail, a 1.0.x area resort the graph does not see) never blocks.</summary>
        public static bool TopBlocksBoarding(int runsAtTop, int openRunsAtTop, int transfersAtTop) =>
            runsAtTop > 0 && openRunsAtTop <= 0 && transfersAtTop <= 0;

        /// <summary>No new riders at this lift: the player's Close (base or top), its top blocked, or a destroyed base or top station.</summary>
        public static bool IsClosedForRiders(bool playerClosed, bool topBlocked, bool baseDestroyed, bool topDestroyed) =>
            playerClosed || topBlocked || baseDestroyed || topDestroyed;
    }
}
