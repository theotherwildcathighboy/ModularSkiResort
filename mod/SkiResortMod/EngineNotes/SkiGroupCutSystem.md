# SkiGroupCutSystem: a walking follower never boards a vehicle the game cannot read

`SkiGroupCutSystem` takes a follower out of its walking group before vanilla lets it board a vehicle that would crash the game. There
are two cases. In the first, the vehicle has no `Passenger` buffer (our own vehicles). In the second, the vehicle is gone (any vehicle,
any city). Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## The vanilla code that crashes

A family walks as a group: one leader with a `GroupCreature` buffer, and followers with `GroupMember`. The leader boards first.
A follower then copies the leader's `CurrentVehicle` when it reaches its lane end (`ResidentAISystem.TickGroupMemberWalking`, :1386-1401).
It boards the controller of that vehicle when there is one (:1392-1399). It does not check that the vehicle exists.

- **No `Passenger` buffer:** `BoardingJob.TryEnterVehicle` calls `m_Passengers[vehicle].Add` (:3984) with no `HasBuffer` check.
- **The vehicle is gone:** `BoardingJob.TryFindVehicle` reads `m_Transforms[vehicle].m_Position` (:3853) with no `Exists` check.

A release build has no safety checks. The lookup reads garbage, and the game ends with an access violation.
The dump of one field crash proves the second case. The leader was alive, its vehicle entity was destroyed, and three followers still
had to board. The dump does not hold the kind of the vehicle.

Pets cannot crash this way. `PetAISystem.BoardingJob.TryEnterVehicle` checks `HasBuffer` first.

## How a leader's vehicle goes while the group gets in

Vanilla holds a private car until the leader is `Ready`, and the leader is `Ready` only when every member sits (`HasEveryoneBoarded`,
:1792). A taxi or a bus has no such rule when it is stuck. `StuckMovingObjectSystem` sets `PathFlags.Stuck` on a vehicle in a blocked
loop. `TaxiAISystem` (:335-352) and `TransportCarAISystem` (:352-361) then end the boarding and delete the vehicle, passengers or not.

Nothing clears the `CurrentVehicle` of the passengers. Vanilla deletes each passenger at its own next tick (`TickInVehicle`, :1134).
Creatures tick in 16 groups, so the leader can stand for up to 15 more simulation steps with a vehicle that is gone. A follower that
ticks in between boards it.

Every other way ends in the same `Deleted` tag on the vehicle:

| Cause | Where |
|---|---|
| Accident | `AccidentVehicleSystem` |
| Owner or citizen gone | `PersonalCarOwnerSystem`, `HouseholdAndCitizenRemoveSystem` |
| Depot or building bulldozed | `SubElementDeleteSystem` (the `OwnedVehicle` list) |
| Trains, police, ambulance, aircraft | their own AI systems |

`VehicleUtils.DeleteVehicle` tags every member of a layout. If only the controller is tagged, `Game.Vehicles.ReferencesSystem`
(:105-145, Modification5) sets the `Controller` of the other members to null in the same frame. They then board as single vehicles.
`ImpactSystem.DetachVehicle` (:240-252) does the same for a trailer in an accident. So a passenger of a member that stands is safe.

## Why ModificationEnd

The order in one frame:

1. `EndFrameBarrier` plays the `Deleted` tags of the last simulation steps (`SystemOrder.cs:49`).
2. The Modification phases run. `GroupSystem` forms and repairs groups in Modification5.
3. **ModificationEnd: this system.** The vehicle still exists, with `Deleted`.
4. Cleanup destroys every entity with `Deleted`.
5. LateUpdate runs the simulation steps. A follower would board here.

So the system sees each vehicle in its last frame. The `CurrentVehicle` of a leader and its `Passenger` entry come from the same
`BoardingJob`, so a leader is always in the buffer.

**Not covered on purpose:** another mod that sets `Deleted` directly after ModificationEnd (for example in UIUpdate). Vanilla does not do
this: its UI uses `EndFrameBarrier`.

## A passenger that becomes the leader later

A second member of the family can sit in the vehicle too. It also lives for up to 15 more steps. Vanilla can delete the leader first. Then
`GroupSystem` can make the seated member the new leader, and a walking member follows it into the missing vehicle.

So the change scan of the first case also runs for 32 simulation steps after a vehicle with passengers is deleted, in every city
(`PerfScaleRules.GoneHolds`). It cuts a follower whose new leader sits in a vehicle that no longer exists. The time is counted in steps,
because 8x speed runs 8 steps in one frame.

## What a cut follower does next

`SkiRiderSystem.CutFromGroups` does what vanilla's `GroupSystem.RemoveGroupMember` does (:495-509). `GroupMember` goes, and the path is
cleared and marked `Obsolete`. The follower keeps its `Target`. At its next tick it is a single walker (`TickWalking`, :1404). It asks for
a path to the same target (`FindNewPath`, :3238), on foot, by transit or by taxi. That code does not ask for an age, so a child does the same.

- No path: it goes home (`ReturnHome`, :2755). With no home, vanilla lets it wait or deletes it.
- Stuck: vanilla deletes the creature.

A follower that waits at a taxi pickup (`ParkingSpace`, `Taxi` and `EndReached` on its lane) first goes through `ParkingSpaceReached`
(:3006). It gets a `RideNeeder` and calls its own taxi with an empty path. Vanilla leaves the same state after `RemoveGroupMember`.

So nobody stands in the street for good. Without the cut, vanilla deletes the leader and makes the next member the leader
(`GroupSystem.CheckDeletedGroupLeader`, :243). With the cut, the members walk on one by one. A follower that already sits in the vehicle
is left alone, and vanilla deletes it because the vehicle is gone.

A pet stays in the group, and vanilla deletes the leader soon after. A pet without a leader has no path of its own. So its lane ends
(`EndOfPath`, AnimalNavigationSystem) and `PetAISystem.PathEndReached` (:610) deletes the animal. The family loses sight of its dog on this
trip, as in vanilla when the only leader is deleted.

## Our own vehicles

Our vehicles have no `Passenger` buffer, so the first case covers them. A creature in our custody leads nobody. `DissolveGroup` ends its
group before it sits down. This system cuts each new follower in the frame the group forms. So a stale `CurrentVehicle` on one of
our riders cannot crash the boarding job. The paths that delete a vehicle of ours were read for this:

- A chair or cabin deleted with its lift: `OnCarriersDeleted` holds or releases every rider in the same frame.
- A ski carrier: `OnCarrierGone` seats the skier on a new carrier or releases it, also when the carrier is already destroyed.
- Retired carriers and anchors: deleted only when nobody sits on them.
- Carriers of a refused hand-off: `HandOff` refuses before it seats anybody.
- Custody switched off after an error: `ReleaseAllOnDisable`, then `SkiCustodyHeal`.
- The lodge bus: dummy traffic without passengers. It has the buffer, so the second case would cover it.

## Load

A save made in the few steps between the two deletions can hold such a leader. A paused game can stay there for long. The save format is
not decompiled, so the check takes both a null vehicle and one that does not exist. So the system reads all group members once in `OnGameLoadingComplete`.
That is before `GameManager` reports WorldReady, and `SimulationSystem` (:200-215) makes no step before that. If the check fails, it writes
one error line and the load goes on. The change scan runs for the first 32 steps after a load, and its first pass reads all members.

## Cost

- **Every frame:** one empty check of the query `Deleted` + `Passenger`. No vehicle is read.
- **A frame with a deleted vehicle:** the passenger lists of those vehicles only.
- **A frame that cuts:** one structural change, which completes the running jobs.
- **Load:** one pass over the group members. The log line gives its time.
- **The change scan** runs while the city has a vehicle of ours or a ride cart. In every city it also runs for 32 steps after a vehicle
  with passengers is deleted. A Burst job then reads the changed chunks.

## Log

All lines start with `Riders [groupcut]` and need no diagnostics option. Each deleted vehicle with a cut gets one line with its prefab, "stuck" or "not
stuck", and the number of followers cut. A game day has at most 5 of these lines. The others are counted in the next line or in the line
when the city closes.
