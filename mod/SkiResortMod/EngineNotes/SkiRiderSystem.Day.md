# SkiRiderSystem.Day: the passes of the lift day

`SkiRiderSystem.Day.cs` is the partial of `SkiRiderSystem` that runs a skier's lift day. The pure rules are in `SkiLiftDayRules.cs`. This
partial applies them on top of the custody core in `SkiRiderSystem.cs` (seat, hand, release, anchors). SkiRiderSystem.md describes that
core. The day runs as the passes below.

## Intercept

Every `InterceptEvery` frames, the pass checks each claimed skier (`SkiDaySystem.CopyClaimedCitizens`) whose creature walks (no vehicle,
not hidden) within `SkiLiftDayRules.InterceptRadiusM` of its lodge. The lodge is the creature's Target, which is its Leisure target. Such a
skier is seated on the line anchor of the nearest base station in reach whose lift takes riders. It is hidden there with Unspawned, as
vanilla does for passengers. Its `ReadyAt` is now plus the walk to the load point.

A skier in that radius first walks on to the lodge's door under watch (`SkiRiderSystem.Door.cs`). It is taken at the door, at vanilla's
arrival, or where it stands still for `DoorStallFrames`. A walk around the building is no stall. A wait at a red light or in a queue starts
the count again. `DoorWatchFrames` is the longest watch. The day line counts every end of a watch, and where the stalled ones stood.

Custody starts at the lodge's door, so the ticket counts there. `SkiGuestCounterSystem` reads `CopyDayCustody` as "on site".

The lodge feeds its nearest open lift. It also feeds every open lift whose base lies at most `SkiLiftSpreadRules.EntryExtraM` (150 m)
farther. One seeded draw per arrival picks among them by the extra walk and the line (`EntryLift`). A family draws once per party. A
farther lift that fails `MayBoard` falls back to the nearest.

A family can have a pet or a member without a ski day (`SkiPartyRules.PlanSplit`). The others ski then:

- **with a pet, or a leader without a ski day**: the leader keeps the game's group. It goes into the lodge with all who do not ski. The
  skiing followers are cut out (`CutFromGroups`). A pet never walks alone: the game deletes a pet without a leader at
  the end of its path (`PetAISystem.PathEndReached`, 1.7.0f1). One guest with a pet does not ski.
- **no pet, and the leader skis**: the group is dissolved. The members who do not ski walk on alone to the same lodge.
- **not in reach**: the whole family walks on, as the game leads it.

## Line

Every `DayEvery` frames, each line is laid out again. Ready riders stand in `SkiLiftDayRules.LineOrder` on the corral slots
(`SkiLiftDayRules.CorralSlot`, with the terrain height per slot). They are visible up to `VisibleSlots`, and the rest are hidden. They stand
idle, because WaitingAccess has no clip.

The load gate is in `SkiRiderSystem.Gate.cs`. A drawn rider stands `LineStandFrames`. Then the head of the line skates up to the gate at
the load point and boards from there. The gate stands on the base's load deck, 0.83 m (fixed grip) or 0.30 m (detachable) over the terrain
(`StationDeckRules`, the numbers of the models). A rider climbs it over the last meter before its edge. On a line that bends near its base, the load point
is not beside the station. There the gate stands on the terrain (`StationDeckRules.HeadAtDeck`).

The pass is budgeted: at most `LinePassReleases` releases and `LinePassVisibility` hide or show changes per pass. The rest carries over,
and the pass runs again the next frame.

### A closed lift and its line

- **closed** (the player, no open trail, debris, a ruin, a storm hold, no power, the dark, the season): the next pass sends the line away.
  Each guest goes to another lift in reach, else home (`Reroute`).
- **avalanche control** (every trail in reach of the top is closed only by the timed control): the line waits (`WaitsAt`). Control starts
  at danger 0.4. So the trails open between 10:48 and 12:00. The experts' hold adds two hours or lasts all day.
- **a long wait** (`SkiRiderSystem.WaitOut.cs`, rules `LineWaitRules.cs`): a guest waits one game hour and up to 20 minutes more. The clock
  starts at its arrival, at the start of the block or at 09:00, whichever is last. Then it takes the first of these: an open lift in
  reach, lunch in the lunch hours, home. Before it goes home it checks the end of the control. It stays when that is within an hour.
- **families**: the patience is drawn once per family. A family goes to one lift, to one lunch or home together.
- **no way back**: a guest that went home stands at its lodge and is still a claimed skier. `EntryLiftOf` gives it no waiting lift that
  day, alone or as the leader of a group. An open lift takes it as before, until it walks into the lodge.
- **memory only**: the start of the block, the arrival and the guests that gave up are not saved. After a load the wait starts again.

## Top

A day rider who reached the top skis down as the lap's way down. The lap bookkeeping comes first (`SkiPaceRules.AtTop`). Only the deadline
or a lodge that is gone sends the rider home. A closed lift does not. The run is estimated at the skier's own level
(`SkiPaceRules.VisibleRunFrames`), and a last run may end half an hour past the deadline.

For a lap, `TopHandoff` puts the rider on a ski carrier. Its day is kept in `m_OnCarrier` (`SkiRiderSystem.Carriers.cs`) until
`TakeIntoLine` brings it back. Otherwise the rider runs down hidden on the line anchor on the game clock (`SkiPaceRules.HiddenRunFrames`
by its level). Both count as a lap.

A rider whose day is over skis one last run when that ends within two game hours of its deadline (`LastRun`, `SkiPaceRules.LastRunFits`). It
goes home from the run's end. On a dark or closed trail it does so only from a chairlift. At a gondola or tram top the rest rides down (next
section). Families, and guests of a chairlift whose run takes too long, are hidden for the run down and the walk to the lodge. Then it is released at the lodge's
walk lanes, and its Leisure ends.

## The ride down

`SkiRiderSystem.Down.cs` applies `RideDownRules`. It is for a solo day rider at a gondola or tram top that no ski carrier
took. The rider waits in a line at the top station and rides a cabin back to the base. A leaving rider skis its last run instead while a trail is open for it (`RideDownRules.OpenWay`).
An open trail in reach (`SetTopOpen`) counts in the lift hours only. After sunset it must be lit. The top of a tram follows the same rule.
Families keep the hidden trip (`DayAtTop`).

- **state**: `Rider.Down`, in memory only. State Line on the line anchor of the TOP station, then Chair in a cabin. `Host` is the BASE all the
  way. So every exit of the custody core (Delete all, power cut, custody off) releases the rider at the base. A top can have no road.
- **save**: the anchor's `m_Host` is the top station. `NoteTopLine` reads the ride down back from it, at the adoption and at each loop
  change. A cabin rider is adopted as before and gets off at the base. A rider who was leaving is sent home there by its deadline.
  A guest saved in a cabin on its way down is an ordinary rider after the load and may ride once more. That is accepted: no save data for it.
- **a lift that started at the top is gone**: `NoteTopLine` turns its line into the line for the ride down, and the wait starts then
  (`RideDownRules.WaitsForRide`). A leaving rider goes to its lodge when its time is up. A rider who waits for its family goes home with it.
  Another family member stands there until the hold window ends, then it is released at its lodge.
- **custody off**: `ForgetOccupied` clears the counts, so no lift runs on for riders that are gone.
- **place**: at a gondola the point of the down lane nearest the top station (`LoadPointMemo.FindAtTop`, the base's search with the
  stations swapped). At a tram behind the top hall (`TramTopCorralLocal`). There is no load gate. A rider boards after `LineStandFrames`.
- **boarding**: `BoardDown` asks the lift's own gate only. Hours, deadline, dark, a closed area and Close lift do not stop it.
- **last cabin**: `OccupiedLift` counts the riders on the carriers and in the top line. The loop gates and `ServiceOf` read it.
- **base**: a rider on its way down always gets off there (`RideDownRules.OffAtBase`), however short the ride was.
- **stops** (`DownStop`): station gone, no lift, ruin, debris, storm hold or no power. Also when nobody boarded for `WaitFrames`. That is
  one game hour, and at a tram one trip up and down more. `EndRideDown` then starts the hidden trip, or releases at the lodge without a base station. The
  stations are checked every frame, the rest in the line pass and its budgets.
- **top block**: `TopBlockPass` leaves the day riders outside a family in their cabins. They ride up and back down. The others get off at
  the base, as on a chair.
- A top that is also the base of another lift has no ride down: its line anchor belongs to that lift's line.

## Closing

A day rider boards by its own deadline and by the closing of the lift, whichever is first (`LiftDeadlineOf`). The closing is the area's:
sunset, or 22:00 with its night run. A rider's own deadline can be later. The night run can close after the rider came, and a visit without
a claim has the 22:00 cap only. While the night run is not known yet (after a load) the lift's closing is no cap.

A day rider still in line past that deadline, or too late for the ride plus the grace, leaves. The carriers run until they are empty and nobody waits at the top.
`LiftLoopHold.ClosedForGate` in `ChairPinSystem` and `TramShuttleSystem` reads `OccupiedLift`.

The same deadline caps the way home from a lift (`HomeReadyAt`). A guest leaves custody at most half an hour after it left a closed lift. A
reroute asks for the arrival (`ReachesInTime`): a guest who would come after the last ride of the other lift goes home at once. A resting lift
starts for a guest in its line only when that guest may still board (`LineWaitingAt`). It starts for a patroller at any time.

## Close lift

`RequestClose` and `RequestOpen` queue a change of `SkiLiftService` bit 0 on the lift's base station. This is the only saved bit. When a
lift closes, boarding stops. Riders in line or in holding are rerouted to another lift in reach (`SkiCustodyRules.Decide`: Reroute), or
they leave. When the last rider is off, the lift costs a tenth of its upkeep (`SkiLiftChargeSystem.md`).
