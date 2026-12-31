// The one place a hazard reaches skiers and lifts (trail closures, lift blocks). Pure file (System only), linked into
// tests/ResortBatch (HZ-OFF, HZ-GATE) and tests/LiftBatch (LD-H).
//   TakesSkiers          a trail takes new skiers: the player has not closed it and, with "Mountain hazards" on, no hazard closes it.
//                        Closures are ENTRY-ONLY: a skier on a closing trail skis it out (PickExit / Finish as for the player's Close).
//   TopBlocksBoarding    a loop lift (chair, gondola) with runs in the reach of its top (its own, and those of the lifts its top
//                        transfers lead to), every one of them closed (player, hazard or snow), takes no new riders. A tram never blocks: it is a sightseeing ride (LiftServedRule.HoldsWhenClosed's
//                        exemption). Independent of the hazard switch: it fixes the player's own Close too.
//                        Without it a day rider that reaches such a top takes the hidden lap down to its line and the Close reroute
//                        (SkiRiderSystem.UnloadAtTop, DayAtTop); only a non-day rider, or one whose line anchor cannot be made, is
//                        released at the top (L1). So the rule stops pointless laps; it does not prevent a release.
//   IsClosedForRiders    BOARDING only (the rider proximity pass, the reroute, the board lamp, the ski-day lift capacity): player ||
//                        top blocked || a destroyed station (call 1 = B, DestroyedRules).
//   IsClosedForLoop      the loop gate's close input (ChairPin, TramShuttle; LiftLoopHold.ClosedForGate: run until empty, then hold):
//                        the player's Close only. A top-blocked lift keeps its carriers moving, empty; a
//                        destroyed station stops them through the power read (DestroyedRules.LiftPowerOf). The hub's Close button and its
//                        state keep IsPlayerClosed; the hub's "no open trail at the top" state is the hub's own.
//   ReadyToPass          the hazard pass runs only once the patrol lists exist.
//   Hazard-driven closures:
//   LiftDebrisClosed     a slide's debris closed the lift (SkiLiftService bit 1 + m_Spare0 = until frame, on the base station), read only
//                        while "Mountain hazards" is on and before the until frame. It is a Close lift: a boarding input AND a loop input
//                        (run until empty, then hold); the hub's Close check box stays the player's.
//   WaitsForOpening      a lift blocked ONLY because every run at its top is in a timed morning Control closure: riders in
//                        its line wait for the opening (no reroute, no leaving for the day) and the ski day keeps its lift capacity
//                        (no "Full, limit Lifts" from 05:00). Any other closure (the player's Close, a Danger or Debris closure at the
//                        top, a destroyed station, a debris lift close) is a real block: reroute, capacity 0.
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
        public const int FlagSnowOpen = 1 << 7;       // TrailRules.FlagOpen
        public const byte TrailKindGroomed = 1, TrailKindNatural = 2, TrailKindCatTrack = 3, TrailKindBowl = 4;   // TrailRules.TrailGroomed / TrailNatural / TrailCatTrack / TrailBowl

        /// <summary>Updates the trail facts and the forest anchor may wait for the static search tree's writer: at most this many
        /// in a row (256 frames each), then the update completes it on the main thread as before.</summary>
        public const int TreeDeferCap = 2;

        /// <summary>The update that is due to count the trees skips (the whole pass with it) while the static search tree's writer job runs
        /// (<paramref name="treeReady"/> = its handle IsCompleted), at most TreeDeferCap times in a row (<paramref name="deferred"/>). Right
        /// after a load that writer is the build of the whole tree: Complete() waited 38-78 ms on a 1M-population city.</summary>
        public static bool DeferForTree(bool treeReady, int deferred) => !treeReady && deferred < TreeDeferCap;

        /// <summary>The steps of an update that new trail facts make due again. A step clears its own bit when it runs (SkiHazardSystem.m_Owed), so
        /// a first pass in slices still runs each one after the facts.</summary>
        [System.Flags]
        public enum Owed : byte { None = 0, Forest = 1, Scales = 2, Replay = 4, Coverage = 8, All = 15 }

        /// <summary>Takes <paramref name="step"/> from <paramref name="owed"/>: true when it was due.</summary>
        public static bool Take(ref Owed owed, Owed step)
        {
            bool due = (owed & step) != 0;
            owed &= ~step;
            return due;
        }

        /// <summary>One update of the first pass of a load works about this long, ms, then the next update goes on.</summary>
        public const double SliceMs = 3.0;

        /// <summary>The first pass of a load ends at most this many updates later (256 frames each).</summary>
        public const int SliceCap = 7;

        /// <summary>The first pass of a load stops here and goes on at the next update. Mono compiles every step at its first call, so the whole pass
        /// took 19 to 39 ms in one update in the first city of a session, and 2 to 9 ms in the next ones. Later passes never stop.</summary>
        /// <param name="spentMs">What this update has used so far.</param>
        /// <param name="slices">The updates that stopped before this one.</param>
        public static bool SliceFirstPass(bool firstPass, double spentMs, int slices) => firstPass && spentMs >= SliceMs && slices < SliceCap;

        /// <summary>A trail takes new skiers. <paramref name="hazardsOn"/> = the "Mountain hazards" switch: off reads the player's Close
        /// only, bit for bit today's open state (HZ-OFF).</summary>
        public static bool TakesSkiers(int trailFlags, bool hazardsOn, HazardReason hazard) =>
            (trailFlags & FlagPlayerClosed) == 0 && !ClosesTrail(hazardsOn, hazard);

        /// <summary>A hazard closes the trail: the switch is on and the trail has a reason. The one rule TakesSkiers and the signs' closed
        /// layer (TrailSignSystem.HazardClosed) share, so a rope never stands on a trail skiers still enter.</summary>
        public static bool ClosesTrail(bool hazardsOn, HazardReason hazard) => hazardsOn && hazard != HazardReason.None;

        /// <summary>A run the skier graph routes new skiers onto: it takes skiers (<paramref name="takesSkiers"/>, the
        /// catalog's Open, TakesSkiers) and its snow holds it open (FlagSnowOpen, the bit the trail signs read, TrailSignRules.ShowsClosed).
        /// The bit gates the pistes and the cat tracks (<paramref name="trailKind"/>; a bare cat track kept a lift running with nothing to
        /// ski): the snow model writes it for each of them, at the patrol's checks in the morning (TrailSnowRules.GatedState), so it does
        /// not flip the graph each poll. A bowl has no snow-open bit: <paramref name="bowlSnowOpen"/> is its measured state with a one-hour
        /// hold (SkiSnowInjectionSystem.BowlRoutes; true until it is measured). A run with no SkiTrail (kind 0, a 1.0.x area run) is not
        /// gated.</summary>
        public static bool RoutesSkiers(bool takesSkiers, byte trailKind, int trailFlags, bool bowlSnowOpen = true)
        {
            if (!takesSkiers)
                return false;
            switch (trailKind)
            {
                case TrailKindGroomed:
                case TrailKindNatural:
                case TrailKindCatTrack:
                    return (trailFlags & FlagSnowOpen) != 0;
                case TrailKindBowl:
                    return bowlSnowOpen;
                default:
                    return true;
            }
        }

        /// <summary>An avalanche danger or a slide's snow is the only thing that keeps the trail shut now: it has its snow, the player leaves it open, a lift that
        /// runs serves it (<paramref name="served"/>), and it is day or the trail is lit. Not the morning control: it is over soon after the lifts open.</summary>
        public static bool ShutByAvalanche(HazardReason reason, bool served, bool dark, bool lit, byte trailKind, int trailFlags, bool bowlSnowOpen) =>
            (reason == HazardReason.Danger || reason == HazardReason.Debris) && served && (!dark || lit) &&
            RoutesSkiers((trailFlags & FlagPlayerClosed) == 0, trailKind, trailFlags, bowlSnowOpen);

        /// <summary>A run with no SkiTrail (a 1.0.x area run) the skier graph routes new skiers onto: it takes skiers (<paramref name="takesSkiers"/>,
        /// the catalog's Open, always true for such a row) and the old-run conversion does not keep it out of service (<paramref name="outOfService"/>,
        /// TrailSystem.IsOutOfService: frozen until the player chooses Convert or Keep). The patrol's rule for the same rows
        /// (SkiPatrolSweepSystem.SnowOpen). Entry only, like every closure: a skier already on it skis it out and goes home at its end
        /// (Finish: no chain onto a closed run). After the conversion the old run leaves the catalog and its trails route as any trail.</summary>
        public static bool LegacyRoutesSkiers(bool takesSkiers, bool outOfService) => takesSkiers && !outOfService;

        /// <summary>The lift's top reaches <paramref name="runsAtTop"/> runs (open or closed), <paramref name="openRunsAtTop"/> of them open.
        /// The game passes the sums over the lift and the lifts its top transfers lead to (SkiRunGraphRules.TopReachOf) and no
        /// <paramref name="transfersAtTop"/>: a transfer alone is not open terrain. Blocks boarding only for a loop lift (not
        /// <paramref name="shuttle"/>) when there are runs and none is open. A reach with no run at all (a lift before any trail, a 1.0.x
        /// area resort the graph does not see) never blocks.</summary>
        public static bool TopBlocksBoarding(int runsAtTop, int openRunsAtTop, int transfersAtTop, bool shuttle) =>
            !shuttle && runsAtTop > 0 && openRunsAtTop <= 0 && transfersAtTop <= 0;

        /// <summary>One run in a lift top's reach, counted for TopBlocksBoarding (SkiCarrierSystem.CountAtTop calls it once per run the
        /// top reaches, open or not: the reach never filters by state). <paramref name="runOpen"/> = the catalog's Open (TakesSkiers: a run
        /// the player closed reads false), <paramref name="closedOnlyTimed"/> = ClosedOnlyTimed (read only for a closed run). So a top whose
        /// only run is closed counts 1 run, 0 open, and blocks.</summary>
        public static void TallyTopRun(bool runOpen, bool closedOnlyTimed, ref int all, ref int open, ref int timed)
        {
            all++;
            if (runOpen)
                open++;
            else if (closedOnlyTimed)
                timed++;
        }

        /// <summary>No new riders at this lift: the player's Close (base or top), its top blocked, or a destroyed base or top station.
        /// Boarding readers only; the loop gate reads IsClosedForLoop.</summary>
        public static bool IsClosedForRiders(bool playerClosed, bool topBlocked, bool baseDestroyed, bool topDestroyed) =>
            playerClosed || topBlocked || baseDestroyed || topDestroyed;

        /// <summary>This lift takes the skiers a lower lift's top transfer brings, so the open runs behind it count for the lower lift
        /// (SkiRunGraphRules.TopReachOf). The player's Close, a debris close and a destroyed station end that at once. A storm hold or a power
        /// cut (<paramref name="outage"/>, standing since <paramref name="outageSince"/>) ends it after OutageHoldFrames, so a short one does
        /// not stop the lower lifts; its end counts at once. Not read here: the lift's own top block (the reach already sees its closed
        /// runs) and the night. Uint-wrap safe.</summary>
        public static bool LeadsOn(bool playerClosed, bool debrisClosed, bool destroyed, bool outage, uint outageSince, uint now) =>
            !playerClosed && !debrisClosed && !destroyed && !(outage && unchecked(now - outageSince) >= OutageHoldFrames);

        /// <summary>How long a storm hold or a power cut stands before the lifts below read the held lift as closed: one game hour.</summary>
        public const uint OutageHoldFrames = LiftClosedRule.HoldFrames;

        /// <summary>The loop gate's close input: the player's Close at either station, nothing else (a top block never stops carriers).</summary>
        public static bool IsClosedForLoop(bool playerClosed, bool topBlocked) => playerClosed;

        /// <summary>The hazard pass may run: the attraction model has published its patrol lists this load (a recompute ran, or the model is
        /// inactive: then every run reads uncovered, logged once) and the run catalog is armed and has rebuilt its rows once this load
        /// (<paramref name="catalogReady"/>). Before that every trail would read uncovered for one pass.</summary>
        public static bool ReadyToPass(bool attractionActive, int attractionRecomputes, bool catalogReady) =>
            catalogReady && (!attractionActive || attractionRecomputes > 0);


        /// <summary>SkiLiftService bit 1 (the base station): a slide's debris closed the lift until m_Spare0 (spare rule: a writer changes
        /// only its own bit and spare). Mirrors SkiLiftService.FlagDebrisClosed (SaveBatch SL-LS4 asserts it).</summary>
        public const int LiftFlagDebrisClosed = 1 << 1;

        /// <summary>The lift's debris close holds now: the bit is set, the until frame lies after <paramref name="now"/> (signed compare,
        /// 0 = none) and "Mountain hazards" is on (off reads the player's Close only: HZ-OFF).</summary>
        public static bool LiftDebrisClosed(int liftFlags, int untilFrame, uint now, bool hazardsOn) =>
            hazardsOn && (liftFlags & LiftFlagDebrisClosed) != 0 && untilFrame != 0 && (int)((uint)untilFrame - now) > 0;

        /// <summary>IsClosedForRiders with a slide's debris close (a Close lift for boarding).</summary>
        public static bool IsClosedForRiders(bool playerClosed, bool topBlocked, bool baseDestroyed, bool topDestroyed, bool debrisClosed) =>
            IsClosedForRiders(playerClosed, topBlocked, baseDestroyed, topDestroyed) || debrisClosed;

        /// <summary>The loop gate's close input with a slide's debris close: the player's Close or the debris close (both run until empty,
        /// then hold). Never the blocked top.</summary>
        public static bool IsClosedForLoop(bool playerClosed, bool topBlocked, bool debrisClosed) => IsClosedForLoop(playerClosed, topBlocked) || debrisClosed;

        /// <summary>A run that is closed only by a timed morning Control (fix-check N1): not player-closed, hazards on, reason Control.</summary>
        public static bool ClosedOnlyTimed(int trailFlags, bool hazardsOn, HazardReason hazard) =>
            (trailFlags & FlagPlayerClosed) == 0 && hazardsOn && hazard == HazardReason.Control;

        /// <summary>A blocked top (TopBlocksBoarding) whose closed runs are ALL timed Control closures (<paramref name="timedRunsAtTop"/>
        /// of the closed ones): it opens by itself at the control's end, so riders wait for it.</summary>
        public static bool TopWaitsForOpening(int runsAtTop, int openRunsAtTop, int timedRunsAtTop, int transfersAtTop, bool shuttle) =>
            TopBlocksBoarding(runsAtTop, openRunsAtTop, transfersAtTop, shuttle) && timedRunsAtTop > 0 && timedRunsAtTop >= runsAtTop - openRunsAtTop;

        /// <summary>The lift is closed for riders only by a timed top block (fix-check N1): its line waits for the opening and the ski day
        /// counts its capacity. Any other closure input makes it a real close.</summary>
        public static bool WaitsForOpening(bool playerClosed, bool topBlocked, bool topWaits, bool baseDestroyed, bool topDestroyed, bool debrisClosed) =>
            topBlocked && topWaits && !playerClosed && !baseDestroyed && !topDestroyed && !debrisClosed;

        /// <summary>WaitsForOpening with a storm hold. A storm hold is a timed wait like the morning Control: the
        /// line waits for the end of the storm (no reroute, no leaving for the day before its normal deadline) and the ski day counts the
        /// lift. It waits when it is held by the storm and nothing else closes it: not the player's Close, a destroyed station, a debris
        /// close, or a real top block (a top block that is not timed). A timed top block still waits.</summary>
        public static bool WaitsForOpening(bool playerClosed, bool topBlocked, bool topWaits, bool baseDestroyed, bool topDestroyed, bool debrisClosed,
                                           bool stormHold) =>
            !playerClosed && !baseDestroyed && !topDestroyed && !debrisClosed && ((topBlocked && topWaits) || (!topBlocked && stormHold));

        /// <summary>The line at a lift waits out its closure: only a timed Control top wait (<paramref name="waitsForOpening"/>) with no
        /// storm hold on the lift. A storm stops the lift for as long as the storm lasts, so its line goes to another lift or home like at
        /// any close, not stand at a stopped chair. The ski day's capacity still counts a storm-held lift
        /// (CountsForDay with WaitsForOpening).</summary>
        public static bool LineWaitsOut(bool waitsForOpening, bool stormHold) => waitsForOpening && !stormHold;

        /// <summary>The ski day's lift capacity counts this lift (SkiDaySystem's lift term): open for riders, or only waiting for a timed
        /// opening. A real close (the player's, a real top block, a ruin, debris) counts 0.</summary>
        public static bool CountsForDay(bool closedForRiders, bool waitsForOpening) => !closedForRiders || waitsForOpening;

        /// <summary>How long a real top block stands before the riders on that lift's chairs are taken off at
        /// the base (the lift downloads them). The same window as the power-cut debounce (SkiCustodyRules.PowerDebounceFrames, about 11
        /// game minutes), so a trail toggled closed and open again moves nobody. A long chair (Gully: 1,284 m at 2.5 m/s, a 2.8-hour
        /// ride) otherwise carried its riders up to a top they could not ski for hours.</summary>
        public const uint TopBlockDownloadFrames = 2048;

        /// <summary>The chair riders of a top-blocked lift get off now: a real top block (not a timed Control wait, which opens by
        /// itself and keeps its wait) that has stood for TopBlockDownloadFrames. <paramref name="blockedSince"/> is the frame the block
        /// began (memory only); uint-wrap safe.</summary>
        public static bool DownloadsRiders(bool topBlocked, bool topWaits, uint blockedSince, uint now) =>
            topBlocked && !topWaits && unchecked(now - blockedSince) >= TopBlockDownloadFrames;
    }
}
