# OffSeasonStaffSystem: how the half-staff write interacts with the game's workplace tick

Decompile baseline `Game.dll` 1.6.0f1. The pure rules and the wage/upkeep reasoning live in `OffSeasonRules.md`.

## Per poll

- Per Welcome Sign: the system runs `OffSeasonRules.Step` on the sign's released score. The score is released when `SkiResortAttractivenessSystem.TryGetAreaScore`
  knows it and it is not `WriteHeld`. noOpenRun = `Result.SeasonRuns == 0`. An area with no released score is not stepped and reads in season.
- The same poll steps the waiting clock (`StepWaiting`): 12 hours without an open run in season. `IsHalf` and the staff target ask
  `IsQuiet` = off-season or waiting. `IsOff`, which closes buildings, asks the season alone.
- An area that has opened stays in season until its own open season ends (`OffSeasonRules.StaysInSeason`, `SkiSeasonSystem.IsOpen`). The sign keeps the
  season it opened in (`SkiSeasonSystem.KeyOf`) as `SkiSeasonOpened` (saved), so a save made while every trail is closed by a thaw loads in season.
  - A sign from an older save has no `SkiSeasonOpened`. Its first look reads the saved buildings (`OffSeasonRules.OpenedBySavedBuildings`):
    the older builds closed the lodges on the off-season edge. No lodge closed by the resort and one switched on means it was in season.
  - Two cases give no answer or a wrong one. With closing turned off, the 12-hour rule's first look stands. An area whose only lodges serve
    a tram (never closed) reads as opened, and keeps its staff until that open season ends.
- `SyncClosing` runs for each top-level lodge, school, bus depot and patrol building, and for each grooming shed and pump house. It never closes a
  bus depot, and opens one that the resort closed before (`SkiDepotRules.StaysOpen`). The sheds and pump houses come from
  `SkiOperationsSystem.AppendUnits`: its last list, no scan. The building's kind gives the action. It is the same policy event with the same `CloseMarker` and the same
  option for all of them. Vanilla then bills a tenth of the building's upkeep, and `SkiOperationsSystem` a tenth of its bought units.
- Per top-level lodge / school with its own `WorkProvider`: `m_MaxWorkers = OffSeasonRules.Target(prefab WorkplaceData.m_MaxWorkers,
  area off, setting)`.
  - Lowering `m_MaxWorkers` lets the game's tick lay the surplus off (`WorkProviderSystem.cs:199-230`).
  - Raising it restarts vanilla's new-workplace grace (`m_EfficiencyCooldown = -m_ServiceBuildingEfficiencyGracePeriod`,
    `CityServiceWorkplaceInitializeSystem.cs:111`, :119). So the hiring weeks do not cut efficiency
    (`WorkProviderSystem.cs:259-263` saturates a negative cooldown to no penalty).
- Every sign of the attractiveness snapshot is stepped, also one without a building (r257: such a sign carries its lifts' jobs).
- The jobs of the hut and of the summit lodge ride on the carrier. `MountainJobsSystem` asks `IsHalf(sign)` and halves them.
- A carrier lodge: `m_MaxWorkers = CarrierTarget(own target, MountainJobsSystem.CarriedBy)`. The system writes no lodge before
  `MountainJobsSystem.TargetsReady`. A first poll with only the own target would lay the carried staff off at load.

## An off-road lodge on a cat track chain
Its own jobs leave (`LodgeSupplyRule.JobsLeave`, read through `SkiResortAttractivenessSystem.IsOffRoadSupplied`). The target is 0.
- The game's tick lays the staff off (RefreshFreeWorkplace, `WorkProviderSystem.cs:199-230`). With 0 workplaces, the tick also resets the
  staffing factors and removes the worker icons (:232-312).
- Once no staff is listed (`MountainJobsRules.CanDropProvider`), the system does these steps:
  1. It removes `WorkProvider` and `FreeWorkplaces`.
  2. It sets the factors NotEnoughEmployees / SickEmployees / EmployeeHappiness to 1.
  3. It removes the two worker icons (`WorkProviderParameterData` m_UneducatedNotificationPrefab, m_EducatedNotificationPrefab).
- The prototype measured that shape: no worker icons, efficiency 1, and it persists through a reload. `EmployeesSection.cs:89` hides the section
  without `WorkProvider`.
- The removal has two steps: the staff leave first, then `WorkProvider` goes. Removing it while staff are listed would orphan their Worker rows.
- Back at a road or off the chain: `WorkProvider` + an `Employee` buffer come back with vanilla's grace, as at Created
  (`CityServiceWorkplaceInitializeSystem.cs:103-121` adds them only then).

## Lifecycle

- Nothing vanilla rewrites `m_MaxWorkers` of a city service building after its Created frame, so this system re-asserts on every poll.
- Turning the setting off restores every building on the next poll.
- The first poll after a load takes the area state at once (`WorkProvider` serializes), with the saved `SkiSeasonOpened`.
- Upkeep is not halved. Only the wage row is halved (see `OffSeasonRules.md`).

## Waits (r239)

- The poll runs every 16 simulation frames (GetUpdateInterval 16). It schedules `StaffBurst.ReadJob` on `Dependency`.
- The job reads WorkProvider, the Employee buffer, Building and the Policy buffer of every sign, lodge and school (read-only lookups).
- Through EntityManager, each of these reads completed every job that writes the type (hiring, upkeep, efficiency).
  On a huge 4-core city that cost 86 to 143 ms in one update (perf-r238).
- SystemBase completes the last `Dependency` before each update. So the next update takes the rows with no wait (`Apply`).
- The `m_MaxWorkers` writes are `StaffBurst.WriteJob` on `Dependency`. A WorkProvider add stays on the main thread (rare, structural).
- The Close policy event goes through an EndFrameBarrier command buffer.
- The areas step after the rows (`StepAreas`, from `Apply`). The first look at an area after a load needs the buildings as the save left them,
  and it reads them from the rows.
- `IsClosedByResort` reads the set from the rows. Before the first rows of a load, it reads one Policy buffer.
- The rows are one poll old. Right before a close or an open, `StaffBurst.CloseJob` reads the Inactive bit and the Policy entry again.
  It sends the policy event only when the fresh state asks for the same action (`OffSeasonRules.StatesFor`). `TakeCloses` counts and logs the
  sent ones at the next update. With Burst off, `SyncClosing` reads the two values itself.
  So a player's own switch-off in the poll window never gets the resort's marker, and the resort never opens it in season.
- The player's switch and the resort's close can come in the same frame. The job cannot see the player's event, which is still in a command
  buffer (1.7.0f1):
  - `GameManager.Update` runs the UI after the main loop, and the panel makes its buffer there (`PoliciesUISystem.cs:238-242`).
    `SimulationSystem` runs later, in LateUpdate (`SystemOrder.cs:74`), and makes the resort's buffer.
  - The EndFrameBarrier plays both at the start of the next main loop, in that order. `ModifiedSystem` applies them in that order and keeps
    the last one.
  - So the resort's close always won, and the building opened again in season. `PlayerSwitchSystem` runs right before `ModifiedSystem`. It
    gives the resort's event the values of the player's event.
- A lodge drops its WorkProvider only when the read showed 0 workplaces and 0 staff (`MountainJobsRules.CanDropProvider`, four values).
  A provider still above 0 is written to 0 first and dropped at the next poll. So no hire is in flight when the component goes.
- `DropProvider` writes the three staffing factors in `StaffBurst.FactorJob` and removes the components through the EndFrameBarrier. A vanilla tick
  in between writes the same factors, because the building has 0 workplaces.
- `StaffBurst` is a layout-guard fallback owner. When a game patch resizes one of its structs, the managed read and write run.
  The system stays on.
