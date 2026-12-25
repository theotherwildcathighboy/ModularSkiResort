# SkiDaySystem: scheduling anchor, the pass, claim writes into vanilla state, tracking and the cost measurement

Decompile baseline `Game.dll` 1.6.0f1 (1.6.2f1 line numbers are given where they moved).

## Phase and anchor

The system runs in GameSimulation, anchored `UpdateAfter<SkiDaySystem, Game.Simulation.LeisureSystem>` (`Mod.cs`). The anchor AND the
interval are load-bearing:

- `LeisureSystem` is UpdateAt GameSimulation (`SystemOrder.cs:377`, 1.6.2 :378).
- `GetUpdateInterval` returns `LeisureSystem`'s own interval (262144 / `kUpdatePerDay` = 64, `LeisureSystem.cs:914-917`, 1.6.2 :911-914).
- So this follower inherits the offset of `LeisureSystem` (`UpdateSystem.cs:431-436`, :355-356, :457-516).
- So every pass runs on `LeisureSystem`'s frames, before `TripNeededSystem` (`SystemOrder.cs:393`, 1.6.2 :394).

NEVER override `GetUpdateOffset`. A pause stops the system. The Editor never arms it.

## The pass (one per LeisureSystem interval)

1. Complete last pass's jobs. 1b: `HandPlans` gives the pass holders planned by that pass their `Leisure` and trip (see "Pass holders").
2. `ApplyPass` copies every job result into managed state.
3. Month roll.
4. `ApplyCensus`.
5. Powder ring. It makes one `ClimateSystem.SampleClimate` per game hour. It runs on the main thread only (`PrefabSystem.GetPrefab` +
   `AnimationCurve.Evaluate`, `ClimateSystem.cs:625-654`).
6. Area snapshot, rebuilt only on change. 6b: powder year table.
7. No ski area: the pass idles (claims in flight resolve as orphans).
8. Schedule `SiteJob` (when due), `ResolveJob`, `ClaimJob` (plus the car-reserve handshake), `CensusJob` (hourly).

The pass makes no EntityManager read of a citizen, lane or Transform, and no CompleteDependency. Jobs walk citizens through
`ToArchetypeChunkListAsync` + IJob. Jobs read positions through RO lookups. The one exception is the timed `[cost]` pass.

## Writes into vanilla state

The claim writes `Leisure` and `TripNeeded`. These are RW type handles in `ClaimJob`. ECS orders `ClaimJob` after `LeisureSystem`'s job,
and `TripNeededSystem`'s job after `ClaimJob`. There is no main-thread wait. The claim also enqueues on
`CitizenBehaviorSystem.GetCarReserveQueue` with `AddCarReserveWriter` (`WorkerSystem.cs:450-454`, `CitizenBehaviorSystem.cs:1094-1103`,
1.6.2 :1126-1135). Those are the writes of a claim. `HandPlans` makes the only structural change ("Pass holders"). And `ResolveJob` lowers that claim's
`Leisure.m_LastPossibleFrame` when the hill closes early. A guest on site then leaves with the new closing, at least
`SkiDayTiming.OnSiteGraceFrames` from then. Vanilla's `LeisureSystem` still ends the visit (`LeisureSystem.cs:314-317`, 1.6.2 :308-311).
A ski day given before a load finishes as a vanilla leisure trip.

## Pass holders

A person of a household with a pass plans a ski day by himself (rules: `SkiPassDayRules`, code: `SkiDaySystem.Holders.cs`).

- Who: `Citizen.m_PseudoRandom` and `m_BirthDay` are the key. The game saves both and never changes them. An entity index changes at a load.
  So the pick of a day survives a load without saved data of ours.
- Step C of `ClaimJob` walks `SkiSeasonPass` households, one of 16 update slices per pass, with one idle turn (17 turns). Household and citizen
  slices then never lock step, so no person always meets `CitizenBehaviorSystem`.
- A free person has no `Leisure`, no trip and no errand, and is at home. The tests are those by which `CitizenBehaviorSystem` removes a
  `Leisure` (1.7.0f1 :751-934). So it finds nothing to remove at its next visit.
- A person who has a `Leisure` gets no second one from the game: `DoLeisure` is the last branch, after the test for an existing `Leisure`.
- `HandPlans` runs on the main thread one pass later. It tests the person again with an `EntityQueryMask`, which waits for no job. Then it uses
  `EndFrameBarrier`, the barrier of `CitizenBehaviorSystem`. The job itself has no buffer: a producer handle would make the barrier wait for our
  whole chain.
- The buffer plays back once per render frame, at most 8 frames later. A person whose slice `CitizenBehaviorSystem` handles within 8 frames of
  the hand-over is asked again later (`ClearOfBehavior`). Without that both buffers could add a `Leisure` and two trips.
- `ResolveJob` keeps a claim of its own frame as it is, because the `Leisure` is not there yet.
- The car is reserved in the pass of the hand-over. `CitizenBehaviorSystem` gives the car of a person at home without a `Leisure` back.
- `LeisureSeekerCooldown` is not read. It holds back the game's random wish for leisure and says nothing about a person's time.
- A holder with a plan whose game leisure comes first goes with that one (step B, chance 1). `m_HolderSent` lists the holders sent today, so
  nobody goes twice. After a load it is empty. A person on the way or at the hill is not free then.
- A picked person is asked from the hour of the plan to 11:00, about every 6 game minutes. Whoever is still busy, or found no room, gets
  another chance that way. The reason in the log is the one of the last look, just before 11:00.
- There is no plan in the afternoon. A trip in a large city takes about five hours and a stay needs two. The lifts close at 16:30.
- The plans set out by 08:00, because the hill fills in the morning. With departures until 10:00, 4 in 10 holders who
  were free and in time found no room in a large city.
- A holder who was not free in the hours of the plans decides like before for the rest of the day. After a load a second trip on one day is
  possible that way. It is rare and accepted.
- The room has two limits. The share is lowered so that the holders plan at most `PlanRoomShare` of the room. That needs no count, so a load
  changes nothing. And at most `RoomShare` of the room sets out on a plan (`HolderRoom`). That count is memory only and starts at 0 after a load.
- With one limit of 45 % on the plans, a large town sent 16 % of the room, and a higher `DayShare` changed nothing there.
  A pass that is good at two areas counts its people in full at both, because all of them may prefer the same area.
- `SkiDays [holders]` names the people through the gate on a season pass and the tourists on a destination pass apart
  (`SkiLiftTicketSystem.PassVisitsOf`, counted since the load). The ledger's `PassHolders` adds the two up.
- The people are counted over one round of 17 passes from 04:30 on. After a load nobody is planned for that round, about 6 game minutes.

## Tracking

`ResolveJob` compacts `m_Claims` every pass (outcome per claim: `SkiDayTiming.Resolve`). Arrivals and failures feed the per-area,
per-class `ClassTrack` (confidence, learned trip time, "cannot reach"). `AreaMemory` keeps the `ClassTrack`. The name is not `AreaState`,
because `AreaState` here is `SkiDayRules.AreaState`. `TripDay` closes the lessons once a game day (`SkiDayRules.EndTripDay`).

These claim states are no ski day any more. 2 and 4 exist for measurement only (Options > Diagnostics). 3 always runs:

- State 2: visit over, still inside.
- State 3: expired, watched up to 6 game hours for a late arrival.
- State 4: followed after leaving.

None of these states is ever on the way, on site, in `ActiveNow` or in a view. A late arrival feeds the trip time, which the fit check reads, and never the confidence.

## The draw

`RoomPass` works out the free room on the main thread, once per snapshot. It reads `TryCopyPresaleInputs` (the room behind the season pass
limit), the area's saved history and the tourists of the guest ledger. `ClaimJob` reads the population once per pass and works out the draw per
area in step A. The residents on the way or at the hill come from `ResolveJob` of the same pass. Nothing is read per citizen for it.

After a load only half of the extra draw counts (`SkiDayRules.DrawStartPart`), because the trip times are not learned yet. The whole draw counts from the
first 05:00 at which 20 ski days have ended, or two days had guests (`DrawStartOver`, `TripDay`). So a load in the afternoon does not end it, and a small hill does not
wait for long. This is memory only. Two other rules act on bad trips. `Confidence` lowers every chance by the
arrivals of about the last two days. The fit check refuses a trip that would end too late.

The hub row "Guests not arriving in time" (problem 38) comes from the same place. `TripDay` counts the ski days that ended since 05:00: arrived, failed, out of
time. The next morning `SkiDayRules.ManyTooLate` judges them. Where hardly anybody can go, few set out and few fail. So `MostTooLong` looks at the decisions too:
four times as many with a trip too long for the day as with one that fits. A trip that even the best speed cannot make does not count, so an evening
says nothing. A guest who can reach another ski area in time does not count either (`CountsTooLong`). With fewer than 20 the counts run on to the next day. The car row's last 40 outcomes
would be the wrong source: the trips of a day run out of time together, at closing.

The claims are memory only. So `FindBeforeLoadJob` runs once per load, on the first pass with a lodge. It lists the residents whose leisure trip
aims at a lodge or a depot. `CountBeforeLoadJob` counts them each pass until the list is empty. A guest whose trip ended leaves the list and gives the
place back. The tourists of the day come from the ledger, which a save
keeps. In a longer month the day starts at the first look after the load.

## Month and views

Each area has a This and a Last month (`SkiDayRules.MonthFlags`, the ledger's rules). A rolled month with fewer than 95 % of its frames
simulated closes "partial" (`SkiMoneyRules.IsShortMonth`). The system publishes views every armed pass while an area exists. It also does
so with both knobs at 0, because the powder mark is a snow fact. `Revision` moves only when a view is not Same.

Measurement state is memory only and resets at load. It includes the RM / RH / CM rows in `SkiDaySystem.Jobs.cs`, the ring of ended ski
days and the DUMP. Two measured features change behavior: SystemOff (a switched-off vanilla trip system stops ski days) and the deadline
pull.

## Cost

The system measures `[cost]` once per load over `Tuning.CostPasses` passes that scheduled `ClaimJob`. With Options > Diagnostics it
then completes one pass at once. It completes the vanilla inputs of that pass first and times them apart, so they are never in our number.
Without Diagnostics (r240) the line is written on that pass with no synchronous figure. The reason: on a huge 4-core city the wait for
the vanilla inputs took 36.6 ms in one update (r239). With Diagnostics it re-arms the measurement daily at midday. The `[cost]` number is NOT in any main-thread figure. Our one dependency handle covers `ResolveJob`, `ClaimJob` and `CensusJob`
together. Those jobs read about 20 types that the game's movement and AI jobs write. So on a pass frame, those writers wait for the whole
chain.

The line also has the most people of pass households looked at in one pass, the plans handed over and the slowest hand-over.

## Lifecycle contract

- "created" line.
- Per-load reset and arm in `OnGameLoadingComplete` (Game mode only).
- `OnGamePreload` completes and books the last pass, and writes the month in progress. It is try/caught, because `GameSystemBase.cs:85-96`
  disables a system whose `OnGamePreload` throws.
- On an exception: one-shot "!!!", and the system is disabled for the load.
- `OnDestroy` completes, flushes and disposes.
