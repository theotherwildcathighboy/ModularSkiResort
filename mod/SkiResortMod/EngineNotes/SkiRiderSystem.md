# SkiRiderSystem: the custody core

Real citizens ride our chairs, gondola cabins and tram cabins as ride passengers (the ride-passenger primitive of vanilla). They wait in a
line on a line anchor at the base station and stay safe in every state and event. The pure rules (removal policy, power debounce, hold
window, slot and seat geometry) are in `SkiCustodyRules.cs`. This system applies them.

## Custody, the vanilla way (`docs/PIPELINE.md` "custody")

- **seat**: the write of `AmusementRideOnboardingSystem` (`:390-427`, 1.7.0f1). `CurrentVehicle` Ready, `Relative` (bone 0,-1,-1) and
  `RidePassengerAnimation` are set. `Moving`, `TransformFrame`, `HumanNavigation` and `HumanCurrentLane` are off. `EngagedInActivity` is on
  the citizen, and `InVehicle`. The walker leaves its place as vanilla boarding does: out of the `LaneObject` buffer of its lane, else out
  of the moving search tree (`ResidentAISystem.cs:4098-4104`). A stale lane entry ends the game after the release.
- **hand**: a rider moves between our vehicles with ONE Set of `CurrentVehicle`, `Relative` and `RidePassengerAnimation`. There is no
  structural change.
- **release**: `AmusementRideDeletedBuildingCleanupSystem.DetachOccupant` (`:97-116`) plus the `RidePassengerAnimation` removal of
  `AmusementRideReleaseUtils.DetachOccupant` (`:131-135`). It happens at the composed pose (`Compose`: parent `Transform` x `Relative`, because
  the own `Transform` of a culled rider is stale), upright, on the terrain. `HumanCurrentLane` goes Obsolete (vanilla finds the lane).
  `EngagedInActivity` is removed (every custody exit).
- **never**: delete a seated creature while its vehicle exists (the game ends). Never touch a rider without `Exists` and not `Deleted`
  first. The game deletes a seated rider when the citizen dies or moves out. Such a rider is dropped, its seat freed, and logged once.

## Removal policy

- A carrier `Deleted` while its base station stands: the rider goes to the holding anchor of the station in that frame (one Set) and boards
  a carrier of that station again. With no carrier for `SkiCustodyRules.HoldWindowFrames`, it is released at the anchor.
- Station gone, or Delete all: the vanilla release in that frame at the composed pose.
- A lift bulldozed section by section with its station standing is a run of carrier deletes: held, then released at the station when the
  window ends.
- Power cut: `SkiCustodyRules.PowerDebounce` per lift. After the window, the chair riders of that lift are released.
- Closed (no open run, or Close lift by the player): the lift runs until it is empty, then holds (`LiftLoopHold.ClosedForGate` in
  `ChairPinSystem` and `TramShuttleSystem`).
- The lift day (`SkiRiderSystem.Day.cs`, `SkiLiftDayRules.cs`): the arrival intercept, the hidden walk, the corral, laps and the end of the
  day.

## Carriers and anchors

- Every live carrier of a chair loop (`ChairPinSystem`) and every tram cabin (`TramShuttleSystem`) gets `AmusementRideCart`
  (`ResidentAISystem` skips its riders, `:1136-1140`) and `SkiCustodyVehicle` with its kind when the loop lists change.
- Never a `Temp` tool-preview carrier. The loop lists hold none (`ChairPinSystem.cs:324-330`), and this system checks again.
- Anchors are `SkiSkierCarrierA` entities (`SkiSkierCarrier.cs`), ownerless, with `SkiCustodyVehicle.m_Host` = the base station.

## Persistence

Nothing persisted of ours beyond `SkiCustodyVehicle`. At load the rider table is rebuilt from the saved ride components (vanilla saves
them). The state comes from the kind of the vehicle, the host from the marker (anchors) or the loop (carriers), the slot from the order,
and the home lodge from the `Target` of the creature. Nothing is unrebuildable: a rider who had passed the top rides up again, because the
rider system unloads at the top.

## Phase and thread

`Modification4B`, BEFORE `SkiCustodyHeal` and the ride release of vanilla (`AmusementRideDeletedBuildingCleanupSystem`,
`SystemOrder.cs:668`). Chairs carry `Deleted` from `SubObjectSystem` (2B) until `CleanUpSystem` at the end of the frame. `TickInVehicle`
deletes a passenger whose vehicle has no `PrefabRef` (`ResidentAISystem.cs:1136-1140`) at the next simulation tick.

Main thread, `EntityManager`. Structural changes are rare (seat, release, anchor create). The per-frame work is a query emptiness check
and, every 8 frames, a proximity pass.

## Log discipline

"Riders" lines: created, the prefab line per session, ARMED and adoption per load, one line per removal event, per power unload, per hold
timeout, a vanished summary at most once per 64 frames, and an EXCEPTION line that disables the system for the load.
