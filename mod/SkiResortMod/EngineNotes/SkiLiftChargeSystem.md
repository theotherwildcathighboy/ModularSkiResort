# SkiLiftChargeSystem: how the monthly lift running charge is billed, resolved to a ski area and logged

The lift running charge works as follows:

- Every lift census row bills `SkiMoneyRules.LiftRate` per month (the lift type's two rates, `SkiCatalog.LiftByIndex(row Type)`, else the
  fixed-grip row).
- The charge accrues on `AccrualMeter` (the run upkeep's meter too) and debits from PlayerMoney.
- The ledger books each lift's share under its ski area.

## Rate and power

The charge is full when the lift is complete and can run. It is reduced (`SkiMoneyRules.LiftChargeBillingOf`, precedence in this
order) in four cases:

- 25 %: the lift is unfinished (any census state but Complete, lone stations included).
- 10 %: the lift is complete and the player's Close holds it (ClosedByPlayer, `LiftClosedRule.PlayerHeld`). See the next section.
- 10 %: the lift is complete, its ski area has no counted run, and the lift is held for it (NoOpenRun, `LiftClosedRule.AreaOpenForBilling`,
  `LiftClosedRule.NoOpenRunShare` = `SkiMoneyRules.LiftClosedShare`). This is the tenth that a closed building pays. It comes before the
  power, so a dead lift in a closed ski area does not pay more than its neighbors.
- 25 %: the lift is complete and has had no power past the debounce (NoPower, `LiftClosedRule.NoPowerHeld`): it cannot run. A blip shorter
  than the debounce keeps the full rate.

A lift that runs while its area has no counted run bills in full. That is the summer tram, and a lift that serves an open trail of another area
(`LiftClosedRule.ClosedWith`). A lift that serves a lit open trail of another area closes at 22:00 (`LiftCharge.NightElsewhere`). The hub, the junction signs,
the riders and the station lights read the same flag. A Loop lift also bills in full until
the published closed state follows the run count (`LiftClosedRule.Step`, at most one game hour). The night hold (`LiftHoursRules.OutOfHours` and `Rests`) is no billing input. Within a season day, a lift held for
the night bills in full.

### A lift the player closed

It pays the same tenth as a lift without an open trail (`SkiMoneyRules.PaysClosedShare`), for every lift type, the summer tram included.

- **Start:** when the last rider is off (`SkiRiderSystem.OccupiedLift`, the input of the loop gate). Until then the lift runs and bills as before. A ride
  down in a gondola or a tram starts it again for that ride, so the bill is full for that time. Without power it stands, so its riders do not count.
- **No trick by switching:** the charge accrues on every pass (1,024 frames, about 6 game minutes) at the rate of that pass. So the saving is the share of
  the month in which the lift was closed. The state at the end of the month does not matter.
- **Hours in which the lift would stand anyway** (`LiftClosedRule.StepPlayerClose`): outside the lift hours the tenth needs one whole lift day closed.
  Otherwise two clicks a month, each evening and morning, would save more than half. At night and in a storm the price stays as it was. So a
  lift closed all summer also pays the tenth in the first night of the season. The hub names the full price of a first night
  (`hubRules.liftCostFullClosed`).
- **A short opening:** less than one game hour open in the lift hours changes nothing. The lift bills in full while it is open.
- **What it covers:** the upkeep. The jobs of the lift go away with the close (`MountainJobsRules.LiftJobsFor`), and their wages with them. The base station uses power as
  before.
- **Old saves:** the close is the saved bit 0 of `SkiLiftService`. The state per lift (`PlayerCloseState`) is not saved. After a load in the season a closed lift reads as
  closed for a whole day at once. So it pays the tenth from the first pass, at night too, and adds no attraction. A lift closed
  only for an evening and then saved and loaded gets the same answer. After a load in the off-season it pays the tenth and still counts, as before it.
- **The first state after a load:** the area can still wait for its ratings. Until then the season dates decide (`SkiSeasonSystem.IsOpen`), and the
  first settled snapshot takes the close again.

`LiftCharge.PlayerHeld` has the hold of the last snapshot. The hub reads it as `LiftRow.billedClosed`, and `MonthCosts` gives both prices for the
tooltip of Close lift.

### A lift closed for a whole day

A lift that the player kept closed from the opening to the closing of one lift day counts for nothing (`IsClosedForDay`,
`PlayerCloseState.WholeDay`). It counts again after one game hour open in the lift hours (`LiftClosedRule.HoldFrames`). Without this rule a spare lift would keep its full attraction for a tenth of its cost.

- **Lift days:** only days on which the lift's area is not held for the season. A lift open for less than a game hour in a day was closed that day.
- **Off-season:** no lift is in this state while its area is held outside its season dates. So the prices and the limit before the season count every
  lift, and a load changes nothing. It starts again when the first lift day of the season ends.
- **Attraction:** `SkiResortScore.LiftAdds` is false in every season. The as-if-open score leaves the lift out too, so the pass price and the sale follow. The lifts' room in the pass
  limit leaves it out (`SkiDaySystem.LiftPeopleOf`). It is no lift line for the city's tourism bonus.
- **Trails:** `MarkClosedForDay` sets `LiftServedRule.Lift.ClosedForDay` for the attraction and for the hub. The lift serves no trail and no summit lodge.
  A trail that another open lift reaches keeps its service. The planner reads the lines alone, so nothing changes there.
- **Every lift closed:** no pass is for sale, and the hub says why. The trails count as trails without a lift, by default 40 % and 70 % near a patrol
  hut. So the area stays open. Only with that option at 0 % and no patrol hut near does no trail count. Then the area closes an hour later, as with a
  power cut. The hour open counts in a held area too, and the area opens within an hour after it.
- **Opening:** when the state ends, `ClosedSignature` moves, and the attraction works everything out again.

The raw power read (before the debounce) stays in these places:

- LiftCharge.Powered.
- The Operating count (complete && powered). The ticket gate line and the DUMP print it. It does not feed the gate.
- The `Lifts [state]` "no power" word.
- The power poll.

Power read: `LiftServedRule.IsPowered(LiftCensusSystem.ReadLiftPower(base station))`. It reads the base station's electricity warning flags
with the game's 2-dispatch debounce (DispatchElectricitySystem.cs:126-158). The score, the served rule and the hub all use this one reader
and predicate. The code reads power only for Complete rows, because an unfinished lift must not raise a `Lift [power] ... no power` line.
For the other rows, Powered = true (not read), and the state line says "power not read".

## Ski area

The code calls `SkiResortIndex.TryResolve(xz, SkiRunOwnershipSystem.TetherMeters)` at the first of these positions that is available, in this order:

1. The live base station's Transform xz.
2. The live top station's Transform xz.
3. The anchor edge's start node (Game.Net.Edge.m_Start -> Game.Net.Node).

Live = exists, not Deleted, has a Transform. If no sign is within 5,000 m, the lift is Not linked (Entity.Null), which is billed. The code
rebuilds the sign index on every snapshot from {Building, Game.Buildings.Park, PrefabRef, Transform} None {Temp, Deleted} (nothing saved).

## Snapshot

The system takes a snapshot of the published LiftCharge / ResortLiftCharge tables in these cases:

- On the first tick after a load (the anchor tick, which bills nothing).
- On every charge pass.
- When `LiftCensusSystem.Revision` moved.
- When the power signature moved (`LiftCensusSystem.ComputePowerSignature` polled every Tuning.PowerPollTicks ticks = 256 sim frames).
- When the player closed or opened a lift, or the last rider of a closed lift got off (`PlayerHoldMoved`, on the same poll).

It takes at most one snapshot per Tuning.SnapshotMinFrames sim frames. Revision++ when any value changed. The system reads the area's run
state (`SkiResortAttractivenessSystem.TryGetAreaScore`: released score, RunsCounted) on each snapshot. Every charge pass snapshots right
before it bills. So a run that closes or opens bills from the next pass. The transition pass bills its whole interval at the new rate.

## Billing

Billing runs on `AccrualMeter`, the one meter of the lift charge and the run upkeep (tests/ResortBatch AccrualMeterTests holds the golden
year against both legacy copies):

- The meter gates itself every AccrualMeter.IntervalFrames (1,024) elapsed sim frames (SimulationSystem.frameIndex, wrap-safe uint).
- Accrual: `SkiMoneyRules.Accrue` (carry += rate x elapsed / month, with month = TimeSystem.kTicksPerDay x daysPerYear / 12, TimeSystem.cs:18).
  A rate that is NaN or infinite idles the meter (it would poison the carry for the rest of the load).
- Debit: PlayerMoney.Subtract on the City entity (PlayerMoney.cs:38-41, clamped +-2e9). Without PlayerMoney the debit stays in the carry.

Each ski area's exact AccruedShare goes into the ledger. The shares sum to what accrued, not to the floored debit. The difference is the
carry, < 1 credit. Nothing is owed for the time before a load. The carry is separate from the run upkeep's carry. The Economy panel does
not show the charge (closed enums, BudgetUISystem.cs:61-66). The hub says so.

Reduced precedence: Unfinished, then NoPower, then NoOpenRun. `SkiMoneyRules.LiftAreaRunOpen` false = linked, the area's score released and 0 runs
counted. A lift bills full in these cases: not linked, no score yet, or the first score after a load.

## Phase

GameSimulation, `UpdateAfter<SkiLiftChargeSystem, SkiRunUpkeepSystem>` (Mod.cs). It keeps the two monthly debits next to each other in the
frame and the log. It is not load-bearing. GetUpdateInterval 4 = the upkeep's slot (anchored children with equal intervals inherit the
anchor's offset, UpdateSystem.cs:400-431). The real cadence is self-gated. Pause stops the meter. The Editor never arms it.

## Cost

Between passes, the cost is a frame-index compare, an int compare of the census revision and a tick counter. A snapshot costs O(lift rows +
Park buildings) plus one ElectricityConsumer read per Complete row (the read waits for the dispatch job if one is in flight). A snapshot is
also a Transform sync point. The sign index (m_SignQuery.CompleteDependency) and TryLiveXz complete the move systems' Transform writers.
This happens once per snapshot, never per frame. The positions are needed (a station or sign moved by Move It re-resolves). The system
measures `Lifts [cost]` once per load, after Tuning.CostPasses charge passes whose snapshot had a lift row.

## Logs

- created. ARMED (every type's rate).
- `Lifts [charge]` when the rounded rate changes, else every 32nd billed pass (AccrualMeter.Billed). It folds through the meter's
  LogWindow (AccrualMeter.LogWindowS), with the full / reduced count per type.
- `Lifts [state]`: the first snapshot of a load lists every lift plain, at most Tuning.StateLinesPerPass + "and N more". Later changes go
  through m_StateLog, a 10 s LogWindow. The reason: a brownout can flip a base station's warning every 384 frames.
- `Lifts [idle]` per reason transition. The no-PlayerMoney WARN once per load. `Lifts [cost]` once.
- The one-shot `!!!` (disabled for the load: the system clears the tables and bills nothing).

The system flushes folds in these places:

- On its own tick (TrailingDue), before an idle line.
- In OnGamePreload (try/caught: GameSystemBase.cs:85-96).
- In OnDestroy (LogWindow.cs header).

Per-load reset in OnGameLoadingComplete (Game mode only).

## Sync points (r238)

The debit is `AccrualDebitBurst.DebitJob` on `Dependency` (AccrualMeter.Debit). The run upkeep and bus charges use it too.
The balance in a charge line reads the lookup of the caller without a wait.
A game patch can change the size of PlayerMoney or City. Then the layout guard stops the job, and the debit writes on the main thread.
AccrualDebitBurst is a fallback owner, so the guard never switches the charge systems off.
The sign index copies the gate list of the ownership engine (`SkiRunOwnershipSystem.CopyGates`). It has no query and no Transform reads.

## Sync points (r239)

The snapshot reads our stations' and lodges' Transform, PrefabRef and Building and the lift edges' Edge / Node through read-only lookups
(static objects and nets). Through EntityManager the Transform read completed every move job of the city (up to 32 ms single updates on a
huge 4-core city, perf-r238).
