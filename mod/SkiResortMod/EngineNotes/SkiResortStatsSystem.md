# SkiResortStatsSystem: ski-area membership, hub rebuild rules and the per-area numbers

`SkiResortStatsSystem` computes ski-area membership and every per-area number of the Ski Resort hub. `SkiResortHubUISystem` publishes
these rows. The stats system owns no binding and writes nothing to the world. The hub never recomputes the score. It reads every score
number from the last recompute of `SkiResortAttractivenessSystem`.

## Membership

Nothing is stored except the names written by `SkiRunBindTriggerSystem`.

- Ski area = a live Ski Area Welcome Sign (a Destroyed sign stays live: `SkiRunOwnershipSystem.IsLiveGate`).
- Run = the Gate of its `SkiRunCatalogSystem` row (sticky from bind time, re-links free only when its sign died). Entity.Null means
  Not linked.
- Lodge = a lodge-prefab building (top-level, no Owner), active unless its Building carries `BuildingOption.Inactive`
  (BuildingUtils.cs:351). A lodge linked to no live sign is free-standing: Not linked. The lodges, the school and the patrol huts take
  the link of the attraction snapshot (`CopyTopLevelLinks`: nearest live sign within the tether). Each adds its jobs and its own upkeep
  and wages to its area.
- Lift = the nearest live sign within `SkiRunOwnershipSystem.TetherMeters` of its base station (else top station, else the start node
  of the anchor edge), ties by distance, Index, Version (`SkiResortIndex`). None means Not linked. The system works it out every
  rebuild and saves nothing: a new nearer sign takes the lifts but not the runs.
- Station (world selection) = the resort of the first census row that touches it, else `TryResolveResort(its xz)`. That call rebuilds
  the sign index on the spot when it was not built this load or the building count moved (event time only).

## Rebuild

The system runs at UIUpdate, registered between `SkiRunCatalogSystem` and `SkiResortHubUISystem` (UpdateSystem.cs:158-161). It runs
only while Demand is set (the hub sets it every frame) or while a rebuild is requested. It does nothing while the hub is closed. It
runs in these cases:
- The change signature moves (catalog, census, ChairPinSystem loop, attractiveness, injection texel / snow, guest counter, lift charge
  and SkiDaySystem revisions), at most once per `MinRebuildIntervalS`. With the hub closed and only a card
  asking (`NamesOnly`) it is once a second.
- At once on the rising edge of Demand.
- On a 2 s wall-clock heartbeat. The heartbeat covers renames, jobs, the provider walk, the top temperature, the counted month
  fraction, a moved service budget and the settings.

The building count is not in the signature. Per-array content hashes gate the revision of each array. City is a value that the hub
dedups. The slow / live row split keeps the header, switcher and run identity from re-rendering on every snow, guest or money change.
Strings are built only in a rebuild, so there is no per-frame allocation. Cost: the scoped index and the provider job (below).
The building walk and the provider walk are only fallbacks. Also one
`CopyServeLifts` (a power read per Complete row) + Assign + `CountInReach`, and one `GetServiceBudget` per service. `Stats [cost]` is written once per
load.

A cold rebuild is held for its warm-up (`WarmStep`, steps in `StatsWarmRules`, ResortBatch SW-*). When the trails or the lift census moved,
`TrailSystem.LooseEnds` runs on a frame of its own. At the first rebuild of a load with runs, a worker builds a run-link graph over every
catalog row (one area per sign). The rebuild's graph then takes its pair answers (`RunLinks.Adopt`, MigrationBatch MB-LK-ADOPT). The rebuild
waits at most 30 frames for it, then tests the pairs itself. Both caches give the same answers a cold rebuild computes. The first
`Stats [cost]` line names the held frames and the warm-up's times.

## Rules worth knowing
- A lift row's `RunsServed` is `LiftServedRule.CountInReach`: run tops in the lift's reach, power ignored. A lift with no power or with
  power pending reads its runs, and its status word gives the reason it does not run. The power-gated served count stays for service.
  OPEN: a lift with power still pending (paused right after a load) reads "Running" with capacity while its chairs are held.

- Not linked rows: -1 for every score, guest and ticket number. Its lifts still bill, runs do not.
- Net = `HubRules.NetMonth` over what the ledger booked this month and buildings / wages x the share of the month simulated. The eight
  terms go out as rows that add up to it, "~" when a term is unknown.
- Buildings and wages: CityServiceBudgetSystem.cs:392-421 for the sign split into wage part and rest. The value is that split x the
  current service budget (`GetServiceBudget`, once per service per rebuild; it completes its temp arrays, :1060-1072) x
  daysPerYear / 12. The value is -1 when the prefab has no service upkeep or the budget reads 0.
- Last month: the system sends it whenever the ledger knows one (a since-load month too: LastMonthFull false, the hub marks it
  "(partial)"). It sends -1 only before the first month roll. Tickets off (price 0) gives 0, not estimated. The ticket gate is
  `SkiMoneyRules.TicketGateOf` with the counted runs of the Result, known = a result present and not in the first-write hold.
- Gun word: `HubRules.Season` reads the live gun gates once the injection has measured a mask this load and is active. The gates are
  `AreaWork.AnyGunOn` = a bound snowmaking or night run with active texels in the per-run map of the injection. Before that, it uses
  the mean test. An inactive injection reads "no gun running".
- Road edges: the index reads `Building.m_RoadEdge` (set by RoadConnectionSystem.cs:551 / :606 / :634) of every live sign and
  lodge. Entity.Null gives the SignNoRoad / LodgeNoRoad rows.
  - SignNoRoad shows only while the sign carries jobs (`MountainJobsRules.SignNoRoadRow`, `MountainJobsSystem.SignCarriesJobs`: no
    active road lodge in the area and a switched-on carried building). It follows the jobs poll, so it can trail a new road lodge by a
    heartbeat.
  - LodgeNoRoad counts lodges with no road and no cat track chain whose row needs one (`LodgeSupplyRule.CountsAsNoRoad`, Hut and Summit
    lodges are roadless by design).
- Ski days: `ResortLive` carries the last published view of `SkiDaySystem` (main thread, no job sync). The values are -1, State and
  Limit 0, when the system is absent, not armed or has no view of the sign. "Off" = both ski-day settings 0, read once per rebuild. The
  Efficiency row's hysteresis state (`m_EffRowOn`) lives here, and the rule lives in `HubRules`. The system resolves `SkiDaySystem` and
  `SkiLodgeParkingSystem` at each load (`GetExistingSystemManaged`: the creation order stays Mod.cs's, null-safe). The DUMP is the one
  caller of their `AppendDump`.
- Trip planner: `CityStats.TripPlanner` is `SkiDaySystem.TripPlannerLabel` ("" when the game's own trip systems all run, else the
  name(s) of the replacement or "?" = `SkiTripSystems.UnknownLabel`). `TripPlannerBlocksSkiDays` = LeisureSystem or
  CitizenBehaviorSystem off.
- `IfLodgesOn` = `HubRules.AttractionWithLodgeApplied` with the ladder over every lodge of the area switched on, summit-served by the
  lifts of this area. The system computes it only for the LodgesAllOff row that shows it.
- B5b (r103): `IfSummitServed` comes from `CountSummitNotServed`: the ladder over the same lodges with each counted one summit-served
  (`HubRules.AttractionWithLadder`). `HubProblemLift.IfPowered` is asked only for a row that shows LiftNoPower
  (`HubRules.ShowsNoPower`). One such row in the area: `SkiResortAttractivenessSystem.TryAttractionIfPowered`. Two or more (the UI
  folds them): `TryAttractionAllPowered` once, on every row. Both values are raw. `HubProblems.Build` keeps them only above
  `HubProblemInput.Attraction` (`GainOrNone`). The "Stats [problems]" line appends the what-if count and cost.
- Lift capacity: Loop types riding x SeatsPerCarrier x SpeedMps x 3600 / loop. A Shuttle (the tram) reads `TramShuttleSystem` (null-safe,
  resolved per load). State 0 = a shuttle path with >= 1 cabin on it (status Running, or NoPower when unpowered), else 1. Chairs =
  `CabinsHostedBy(base station)` (a tram edge carries no carriers). Capacity = `HubRules.ShuttleCapacityPerHour` only while the mover is
  Running. Ride time = `HubRules.ShuttleRideTimeS` while a path exists. The mover has no generation counter. So a path that appears, or
  a cabin count that moves, reaches the hub within the `HeartbeatS` rebuild while the panel is open.
- Lift bends: `LiftStats` carries the C#-only fields `BendTenths` (`LiftCensus.BendWarnTenths` of the `BendDeg` of the census row),
  `BendTower` and `BendNode`. They are not written to the LiftRow binding. They are hashed in HashLifts (gate tools/check-stats-hash.js).
  They feed `HubProblemLift`. The Subject of the LiftBend problem row is `BendNode` and its SubjectTop is Null, so the focusLift click
  of the UI flies to that tower.
- Every lift row that does not carry (`LiftServedRule.Carries`: complete, powered at its base station, not closed) shows capacity -1
  ("-") and is left out of the area total (`HubRules.LiftCapacityShown`). `powered` is the one reading of the base station by the census
  (the top station is fed through the modeled lift line). It is the `LiftScoreView.Powered` of the score, else `CopyServeLifts`, both
  through `LiftCensusSystem.ReadLiftPower` and its flicker guard. Power never lowers the bill (`SkiMoneyRules.LiftUpkeepBillingOf`).
- A number of trails leaves the cat tracks out: `Rated`, the bands, `Unrateable`, the lift rows, `RunsServed` and the numbers of the problem
  rows. `Runs` and `RunsOpen` still hold them, with `CatTracks` and `CatTracksOpen` beside, because the score, the status and the hub's
  "no trails" rules read them. The UI subtracts (`hubRules.trailsOf`, `trailsBySnow`).

## Logs

- `Stats [arm]` once per load.
- `Stats [rebuild] (why): ...` only when a count or a band problem changed, or on a request / the hub opening, through a LogWindow.
- Every other rebuild is counted into ONE quiet summary line per `QuietSummaryS`. The system flushes it when the hub closes and at a
  load. At quit, it flushes only a pending change fold, because the quit runs after Mod.OnDispose (GameManager.cs:792-793).
- `Stats [problems]` and `Stats [cost]` once per load.
- One-shot `!!!` that disables the system until the next load (the hub keeps the last rows).

## Near ResortLiveStats.CityIncomeEst

`CityIncomeEst` = the SharePct of the resort of the TouristIncome statistic of the game
(`CityStatisticsSystem.GetStatisticValue(StatisticType.TouristIncome)`). It is an int in money: the total of the last entry, the net
money that tourist households brought in (HouseholdInitializeSystem.cs:240-244) minus what they take home
(HouseholdMoveAwaySystem.cs:173). The game samples it `kUpdatesPerDay` = 32 times a game day (CityStatisticsSystem.cs:363).
BudgetSystem.cs:172-174, 280 reads it the same way. -1 means unknown, no share, or Tourism Overhaul detected (the UI hides the row
then). It is an estimate: the window of the statistic (cumulative / daily) is prefab data, not in the decompile.

## Paused heartbeat (r239)

The 5 s heartbeat rebuild reads our park buildings and the providers (see Scoped index).
While the game is paused, a heartbeat rebuilds only when the world signature moved (`StatsWarmRules.HeartbeatRebuilds`).
The signature is the order versions of Building, AttractivenessProvider and CustomName (`StatsWarmRules.PausedWorldSig`).
A placement, the Updated tag of a road connection or a rename moves one of them.
The signature also holds two counters. `SkiResortSettings.AppliedCount` moves on each Apply of the settings.
An Options edit and the default ticket and pass prices of the Money view go through Apply.
`SkiLiftTicketSystem.AreaEditCount` moves on each hub area edit: a price, a pass plan or "Use default".
A SkiPassPlan write moves no order version, and the ticket system does not run while paused.
Without the counters, these paused edits showed only at unpause.
While the game runs, every heartbeat rebuilds as before. The DUMP counts the skipped heartbeats.

## Scoped index and provider job (r249)

Before r249, every rebuild walked every Park building and every AttractivenessProvider of the city. The rebuild is the 5 s heartbeat
while the hub is open and the game is not paused. The building walk synced Building, Park, PrefabRef and Transform. The provider walk
synced the provider writers. Stats WARN: 5.70 ms on hub open (r239, r240), 5.89 ms (r244 old save).

Now the rebuild works as follows:
- **Signs** come from the ownership sign cache (`SkiRunOwnershipSystem.CopyGates`). The cache has the same filter as the walk:
  Building + PrefabRef, None Temp / Deleted, Destroyed kept.
  A cached sign without a Transform has a NaN position and is not in the index (`StatsWarmRules.SignInIndex`). The walk query
  (Transform) also does not include it. The index sorts by Index / Version, so the source order is not important.
- **Lodges** come from the park scope of the attractiveness system (`CopyParkLodges`). This is the walk or replay of the last
  recompute, in walk order, with deleted lodges dropped.
  A lodge placed after that recompute is missing until the next recompute. The watch asks for that recompute at once. When the game is
  paused, it also runs at once (RecomputeWhilePaused). The lodge links come from the same recompute (`CopyTopLevelLinks`).
- Road edges and prefabs come through read-only lookups (no wait). `FillSignLists` also reads PrefabRef through the lookup. Before, it
  read through EntityManager, which waited for the PrefabRef writers.
- Fallback: `BuildIndexWalk` walks the city as before in three cases. Before the first attractiveness recompute of the load, while that
  system is inactive, and after its exception.
- **S_all and our providers**: a due rebuild schedules `StatsProviderSumBurst.SumJob` (IJobChunk over the provider query). Then it waits
  one frame (`StatsWarmRules.ProviderNext`: Schedule, Wait at most 4 frames, Take).
  The job runs on the dependency of the query (`m_ProviderQuery.GetDependency()`). That is the AttractivenessProvider writers only. It is
  not every type the system lists, which includes Transform.
  The job is registered with `AddDependency`. Thus a structural change or a writer waits for the job.
  The job is single-threaded with strict float math. It sums the chunks in the walk order. Thus S_all is the double of the walk, bit
  for bit (ResortBatch SW-14). The control test shows that a parallel per-chunk sum is different.
  The job also reads the value of each of our signs and lodges. If the job did not see a sign or lodge of the rebuild (new in that
  frame), the rebuild uses `WalkProviders`.
- **Layout guard**: the job is in its own class, a fallback owner (`tools/layout-guard-gen.js` FALLBACK_OWNERS). If a game patch changes
  the size of AttractivenessProvider, `BurstOk` is false. Then the rebuild walks (`WalkProviders`), and the hub keeps its share numbers.
- S_all and our provider values are one frame older than the rebuild. Vanilla AttractionSystem writes them again every 16 frames.
  The rebuild reads all other values in the rebuild frame, as before.
- Logs: the first-rebuild text and the WARN section text show the index source and the S_all source. The 32-rebuild `[cost]` line and
  the DUMP count them.
  With diagnostics on, the first job of a load and every 32nd job are compared with a walk (`Stats [scope] check`, after the timer).
  That rebuild then uses the numbers of the walk. A difference is a provider value that moved after the job ran, or a fault.
