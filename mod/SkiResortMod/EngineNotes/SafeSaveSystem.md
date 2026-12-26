# The safe save

A guest in a lift line, on a lift, on a trail or at lunch sits on a vehicle of ours. The vehicle has `AmusementRideCart`, and the citizen has
`EngagedInActivity`. Without the mod nobody ends that. `ResidentAISystem` skips everybody on a ride cart (`IsSeatedOnRide`), and the systems
for work, school and trips skip every engaged citizen. So a save with guests on the hill, loaded without the mod, lost these people.

## What is saved

Each guest on a vehicle with `SkiCustodyVehicle` is written as getting off:

- Creature: `Resident.m_Flags` with `Disembarking`. `CurrentVehicle.m_Flags` with `Ready`, without `Entering` and `Exiting`.
- Vehicle: no `AmusementRideCart`. Citizen: no `EngagedInActivity`.
- Walker: `PathOwner.m_State` is `Obsolete` only, and `Blocker` is empty. Every release of ours sets the same (`SkiCustodyRelease`). A seat can
  keep `Failed` or `Stuck` from the walk before it. `ResidentAISystem` deletes a walker with `Stuck` (StuckLoop). `StuckMovingObjectSystem` reads
  `Blocker` on seated guests too, every 4 frames, and sets `Stuck` again. So both are cleared.

The bare game then runs its own way out of a vehicle (`ResidentAISystem.cs`, 1.7.0f1). `TickInVehicle` finds Ready and Disembarking and calls
`ExitVehicle`. That takes `Relative` off, gives the walking components back and puts the guest at the vehicle's place. The next tick takes
`CurrentVehicle` off. Then it finds a new way to its target. A guest far from every walkway (more than about 100 m) finds none, and the game
sends it home. The empty box stays. `RidePassengerAnimation` stays on the creature too. Only `RelativeObjectSystem` reads it, and only
for a creature with `Relative`. So it shows at most in the pose in a later car ride, until the creature goes into a building.

No saved type of ours is needed. `SkiCustodyVehicle` and the seat (`Relative`, `RidePassengerAnimation`) are saved as before.

## The way back

`SaveGameSystem` runs in `MainLoop`, after rendering, and drives the whole `Serialize` phase in one update. Autosave, quick save and the menu
all go through it, paused or not. `SafeSaveSystem` stands before `BeginPrefabSerializationSystem`, `SafeSaveUndoSystem` right after
`SerializerSystem`. `EntitySerializer.Dispose` completes the write jobs before `SerializerSystem` returns, so the way back never races them.
What runs later (`WriteSystem`) works on the written buffer. No frame, no tick and no system of ours sees the saved state.

- `UpdateSystem.Update` catches per system. When the serializer throws, the way back still runs.
- What each guest had is noted before the first change. A second save while something is still pending keeps these notes and changes nothing.
- The first try gives all tags at once, then checks each guest. It runs in the same update, or before the first tick.
- What is still wrong is tried again in `PreSimulation`: in `LateUpdate`, before any tick, also while paused. Ticks can run between two tries. So
  a later try touches only a guest who is still on the same vehicle and not on the way out. It sets back only what still reads as in the save.
  That is the changed flag bits, and a path state or a blocker that nobody wrote since. Tags are given per guest.
- After 60 tries the way back ends. The rider system then repairs only a part by itself. `Riders [assert]` clears Disembarking on a seated
  guest. The tag pass gives a **lift carrier** its cart tag. A carrier of a line, a trail or a lunch gets no cart tag. No citizen gets
  `EngagedInActivity`, so such a guest can start a trip of the game from its seat. This needs a write that fails in 60 frames in a row.
  It has a log line and no repair of its own.
- One fault turns the safe save off until the game restarts. Saves are then written as before. Nothing else is switched off.

Taking a tag off and giving it back moves an entity to another chunk and back. Every value is the same after the save, but the order of
entities in memory can differ. The game gives no order guarantee, and each boarding and each trip changes it the same way. No order version
filter of the game reads these entities (households, prefabs, chirps and tutorials only).

## The load

`Resident.m_Citizen` is not saved. `Game.Serialization.ResidentSystem` sets it from the citizen's `CurrentTransport`. So `SafeSaveLoadSystem`
runs right after that system, not after `RequiredComponentSystem`. A guest of ours with `Disembarking` gets the three values back. A seat of
ours never has that flag otherwise (`SkiCustodyRelease.SeatClearFlags`). Then the rider system adopts the guests as always.

- A save from before 1.2 has no such guest: nothing happens.
- A released older version that loads a new save has no such step. From the code, its guests get off, or its own checks seat them again.
- A save made without the mod drops our marker. The carriers its guests got off come back with the mod, empty, without marker and cart tag, so
  no system knew them. `SafeSaveLoadSystem` deletes each `SkiSkierCarrierA` without marker and owner that holds nobody.

## Tests

`tests/ResortBatch/SafeSaveTests.cs` runs `SafeSaveBook` on a small city with a fault at every step. In the game: bridge op `safesave`
(`read`, `switch`, `fault`, `census`, `pick`, `where`). `census` and `where` work without the mod.
