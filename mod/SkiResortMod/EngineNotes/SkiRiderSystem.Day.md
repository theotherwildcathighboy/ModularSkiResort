# SkiRiderSystem.Day: the passes of the lift day

`SkiRiderSystem.Day.cs` is the partial of `SkiRiderSystem` that runs a skier's lift day. The pure rules are in `SkiLiftDayRules.cs`. This
partial applies them on top of the custody core in `SkiRiderSystem.cs` (seat, hand, release, anchors). SkiRiderSystem.md describes that
core. The day runs as the passes below.

## Intercept

Every `InterceptEvery` frames, the pass checks each claimed skier (`SkiDaySystem.CopyClaimedCitizens`) whose creature walks (no vehicle,
not hidden) within `SkiLiftDayRules.InterceptRadiusM` of its lodge. The lodge is the creature's Target, which is its Leisure target. Such a
skier is seated on the line anchor of the nearest base station in reach whose lift takes riders. It is hidden there with Unspawned, as
vanilla does for passengers. Its `ReadyAt` is now plus the walk to the load point.

Custody starts at the lodge's door, so the ticket counts there. `SkiGuestCounterSystem` reads `CopyDayCustody` as "on site".

The lodge feeds its nearest open lift. It also feeds every open lift whose base lies at most `SkiLiftSpreadRules.EntryExtraM` (150 m)
farther. One seeded draw per arrival picks among them by the extra walk and the line (`EntryLift`). A family draws once per party. A
farther lift that fails `MayBoard` falls back to the nearest.

## Line

Every `DayEvery` frames, each line is laid out again. Ready riders stand in `SkiLiftDayRules.LineOrder` on the corral slots
(`SkiLiftDayRules.CorralSlot`, with the terrain height per slot). They are visible up to `VisibleSlots`, and the rest are hidden. They stand
idle, because WaitingAccess has no clip.

The load gate is in `SkiRiderSystem.Gate.cs`. A drawn rider stands `LineStandFrames`. Then the head of the line skates up to the gate at
the load point and boards from there.

The pass is budgeted: at most `LinePassReleases` releases and `LinePassVisibility` hide or show changes per pass. The rest carries over,
and the pass runs again the next frame.

## Top

A day rider who reached the top skis down as the lap's way down. The lap bookkeeping comes first (`SkiPaceRules.AtTop`). Only the deadline
or a lodge that is gone sends the rider home. A closed lift does not. The run is estimated at the skier's own level
(`SkiPaceRules.VisibleRunFrames`), and a last run may end half an hour past the deadline.

For a lap, `TopHandoff` puts the rider on a ski carrier. Its day is kept in `m_OnCarrier` (`SkiRiderSystem.Carriers.cs`) until
`TakeIntoLine` brings it back. Otherwise the rider runs down hidden on the line anchor on the game clock (`SkiPaceRules.HiddenRunFrames`
by its level). Both count as a lap.

A rider who goes home never takes a carrier. It is hidden for the run down and the walk to the lodge. Then it is released at the lodge's
walk lanes, and its Leisure ends.

## Closing

A day rider still in line past its deadline plus the grace leaves. The carriers run until they are empty. `LiftLoopHold.ClosedForGate` in
`ChairPinSystem` and `TramShuttleSystem` reads `CarrierRiders`.

## Close lift

`RequestClose` and `RequestOpen` queue a change of `SkiLiftService` bit 0 on the lift's base station. This is the only saved bit. When a
lift closes, boarding stops. Riders in line or in holding are rerouted to another lift in reach (`SkiCustodyRules.Decide`: Reroute), or
they leave.
