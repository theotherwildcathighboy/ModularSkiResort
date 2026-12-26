# SkiCustodyHeal: the custody heal pass

A save made by a newer build can hold citizens in custody. They are seated on our chairs, cabins and tram carriages, or held by 1.1 carriers
and anchors. An older build does not drive them. Without this pass they would sit forever: a seated rider keeps `EngagedInActivity`, and
`CitizenBehaviorSystem`, `TripNeededSystem`, `WorkerSystem` and `StudentSystem` all skip a citizen with that tag. The vehicles that only 1.1
knows would show as checkered placeholder boxes.

The heal runs at each game load, once more 64 simulation frames later, and every 4096 simulation frames after that.

## Keep rule

A rider on a live carrier of ours stays seated. Three kinds of rider qualify. One is a rider on an unmarked chair prefab with the cart tag.
One is a rider on the marked kinds 1-3. One is a rider on a marked anchor or carrier whose `m_Host` stands. It belongs to `SkiRiderSystem`.
Only riders on placeholders, on kind-0 vehicles and on anchors whose host is gone are released.

A custody system that switches itself off after an exception releases its own riders and calls `NoteCustodyOff`. Its riders are no longer
kept, and a pass runs at once. This is the backstop for a release that threw. When the
system starts again it calls `NoteCustodyOn`. `NoteStuck` does the same for one rider whose own release threw, on any vehicle: the next pass
does not keep that rider, all others stay kept.

## A pass takes two frames

Frame A:

1. A resident creature with `CurrentVehicle` = V is ours in one of these cases.
   - V has `SkiCustodyVehicle`.
   - The prefab of V is one of our carrier prefabs (chair, cabin, carriage: `SkiPrefabCatalogSystem.CarrierGripTops`) and V has
     `AmusementRideCart`.
   - The prefab of V is a missing-prefab placeholder (`PrefabData` disabled, `ResolvePrefabsSystem.cs:536-544`, 1.7.0f1), and V has
     `AmusementRideCart`. V has no `Owner` that is a vanilla ride building (the owner rule of `AmusementRideSeatInitSystem.cs:44-52`).

   Anything else is left alone: vanilla and DLC ride guests and the carts of other mods. Riders on an `AmusementRideCart` are counted as
   "foreign".
2. Release ours with the vanilla recipe (`AmusementRideDeletedBuildingCleanupSystem.DetachOccupant`, `:97-116`, plus the
   `RidePassengerAnimation` removal of `AmusementRideReleaseUtils.DetachOccupant`, `:131-135`). The grounded locomotion is set back.
   `HumanCurrentLane` goes Obsolete (vanilla finds the lane). `CurrentVehicle`, `Relative`, `RidePassengerAnimation` and `Unspawned` come
   off. The trip flags are cleared (`InVehicle`). The `EngagedInActivity` and `CurrentBuilding` of the citizen come off. The pose is the
   composed seat pose, dropped to the terrain. It is the parent `Transform` x `Relative`, because the own transform of a culled rider is
   stale. Never do it by hand (lane buffers, search trees): the seat took the walker out the vanilla way, and vanilla puts it back.

Frame A+1 (the riders are off: `ModificationBarrier4B` played the commands of frame A):

3. Delete every vehicle that carries `SkiCustodyVehicle` and whose prefab is a placeholder (1.1 carriers and anchors), unless a creature
   still sits in it. Never delete a vehicle with a seated creature.
4. A citizen with `EngagedInActivity` whose creature is on no `AmusementRideCart` and who has no `ExpectedRidePassenger` loses the tag.
   Vanilla's rule: the tag exists only during a ride (`AmusementRideOnboardingSystem.cs:393-394` adds it with the seat).
5. One log line per pass: released N, deleted M placeholders, healed K tags, left alone J foreign riders. It also has the placeholder
   census: whether a placeholder kept `AmusementRideCart` and `SkiCustodyVehicle`.

## Phase and thread

`Modification4B`, `UpdateBefore AmusementRideDeletedBuildingCleanupSystem` (`Mod.cs`). This is the slot of the own ride release of vanilla,
and its barrier (`ModificationBarrier4B` plays after every 4B system, `SystemOrder.cs:83` and `:91`). Game mode only. Burst `IJob`s over
entity lists taken once per pass (4 frames per load, nothing per frame otherwise). Structural changes go through the command buffer of the
barrier. The layout guard (`GameLayoutGuardSystem`) switches the system off when a vanilla struct that its jobs read changed size.

## Log discipline

"Custody heal" lines: created, ARMED per load, one line per pass (zeros included), and an EXCEPTION line that disables it for the load.
