# SkiBuildingLightsSystem: how the presence write reaches the lit windows

Decompile baseline `Game.dll` 1.7.0f1. The pure rules live in `Systems/BuildingLightRules.cs` (tests: BuildingBatch BL1-BL10).

## The renderer

- `BatchDataHelpers.GetBuildingState` (`BatchDataHelpers.cs:59-66`) writes `colossal_BuildingState` per building: x = a random from the
  instance's saved PseudoRandomSeed, y = (0.2 + m_Presence x 0.0031372549) x lightFactor, 0 when not `Illuminated` or abandoned.
- A `_Win` room lights when a hash of (room, x) is below y. Proven in game: stable over frames and over a reload, a higher
  y only adds rooms, two identical lodges light different rooms.
- `BatchDataSystem` re-stamps every building's state when `CitizenPresenceSystem.LastSystemVersion` or the light factor changes
  (`BatchDataSystem.cs:2591, :2612-2619`).

## Vanilla presence

- `CitizenPresenceSystem` (interval 64, `CitizenPresenceSystem.cs:159`) applies `m_Delta` to `m_Presence`, scaled by capacity = max
  workers + household citizens, and resets the delta. Capacity 0 sets 0, but only on a frame with a delta (`:56-95`).
- Only workers and residents add a delta (`CitizenTravelPurposeSystem.cs:358-366, :440-452`). A visitor goes to the LocationVisitor
  buffer. So vanilla keeps a staffed lodge at 172-255 all day and all night (Corwen, measured), and a building with no workplace at 0.
- Readers of `m_Presence`: `BatchDataHelpers` and one Editor UI panel (the animation controls, line 866). Nothing in the simulation.
- `CitizenPresence` is ISerializable (vanilla saved data). `RequiredComponentSystem.cs:1172-1177` adds it to a building without it.

## The write

- The system is registered `UpdateAfter<SkiBuildingLightsSystem, CitizenPresenceSystem>` in GameSimulation with the same interval (64).
  So it inherits the offset (`UpdateSystem.cs:356`), and the write lands in the frame of vanilla's tick, after it. BatchDataSystem sees the
  version move in that frame.
- It writes `m_Presence` only, never `m_Delta`. A worker who arrives between two passes nudges the value for at most 64 frames.
- Paused: GameSimulation does not run, nothing changes.
- Destroyed or abandoned: skipped (y is 0 there anyway).

## Inputs

- Hour: `TimeSystem.normalizedTime` (`SkiDayRules.HourOf`).
- Lift close: `SkiDayRules.CloseHourOf(SkiDaySystem.TryNightRunOpen(sign))`, 22:00 also with `LiftCharge.NightElsewhere`, the sign from `SkiResortAttractivenessSystem.CopyTopLevelLinks`.
- Open: not `BuildingOption.Inactive` and not `OffSeasonStaffSystem.IsOffSeason(sign)`.
- Guests: `SkiDayLunchShareSystem.TryGetSeat`: the seats (vanilla's capacity) and the LocationVisitor count its own job reads each ski-day
  pass, with or without the hub open. Not known yet (a load, a new lodge): half full.

## Which buildings

The system writes the presence of each of our top-level lodges, the ski school and the patrol buildings. Then it does the lift stations
(`BuildingLightKind.Station`). The stations are every base and top of a complete lift (`SkiLiftChargeSystem.CopyStationLifts`, the last
lift snapshot). A station lights its `_Win` panes while the lift runs (in its hours, not closed, powered). Otherwise it gets y 0.2. Old
saves get this too. A
night run moves the lift close from sunset to 22:00. The grooming sheds and pump houses (`BuildingLightKind.Operations`) have no sign link, so
`CopyTopLevelLinks` does not list them. `SyncOperations` finds them with a query over the city's service buildings (`CityServiceUpkeep`,
from `CityServiceBuilding.GetArchetypeComponents`) and the catalog's prefab set, and writes nothing when the city has none. Only buildings whose prefab is one of ours (`BuildingLightRules.KindOf` over the catalog rows)
are touched, and `m_Delta` (vanilla's pending arrivals) is left alone.

## Saves

Nothing of ours is saved. `CitizenPresence` is vanilla saved data, and this system recomputes it every pass. So an old save gets the
curve at the first pass, and a save loaded without the mod resumes vanilla's count from the last byte. Presence feeds only the renderer,
so nothing in the simulation changes.

## Sync points (r238)

The Burst job `WritePresenceJob` writes CitizenPresence on `Dependency`. The target is the same as before.
The job also reads `Building.m_OptionMask` for the Inactive option.
A pass takes the results of the last job only when that job is finished. While the job still runs, the pass does not run (no wait).
PrefabRef comes from a read-only lookup.
Before, EntityManager reads and writes waited for the vanilla presence jobs (single updates of 41.8 ms on 4 cores).
Nothing of ours is saved. Vanilla recomputes the saved m_Presence every pass, and presence feeds only the renderer.
While the game is paused, GameSimulation does not run, so the value holds.
The system skips destroyed and abandoned buildings (vanilla's value is 0 there). DevRead shows the last finished job.
