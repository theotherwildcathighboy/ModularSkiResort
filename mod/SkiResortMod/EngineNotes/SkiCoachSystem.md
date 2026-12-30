# SkiCoachSystem: the Ski Bus

Citations: `tools/decompile/1.6.2f1/`, and `1.7.0f1/` where noted. Research: docs/research/1.2/R420-SKI-BUS.md.

Each working stop (`SkiBusRules.IsBilled`, plus a hill end, below) has one coach: a `SkiCoachBus` with `PublicTransportFlags.DummyTraffic` and
the stop as its `Owner`. The coach belongs to the hill. It has real lanes, lights and road wear. It is on no line, comes from no bus depot
and has no city bill.

## The day of a coach

`SkiBusRideRules` holds all hours (pure, ResortBatch "bus ride times", "bus hours", "bus stands", "bus weeks"). With the lifts' hours and the
learned rides of the stop:

| Step | When |
| --- | --- |
| Made at the hill, drives empty to the stop | `Day.Start` = the first leave less half an hour less the ride down |
| Leaves the stop with the first ride up | From `Day.FirstLeave` on = half an hour before the lifts open, less the ride up, never before 05:15 |
| Waits for people on the way | At most 1.5 hours (`MaxHold`). It leaves when it is full, or when nobody waits and nobody is on the way |
| Another run | When somebody waits, walks to the stop or wants a later run. The coach is back at the hill 2 hours before the lifts close, and by 14:00 (`HomeFrom`) |
| Stands at the lodge | Until a ride home is due. A home ride before the last one leaves from 14:00 on, while the coach can be back for the last one |
| Last ride home | `Day.LastBus` = one hour after the lifts close |
| Drives up empty and goes | After half an hour at the stop. It stays at the stop when it would not be back before the next `Day.Start` |

- A day has no coach when the area has no open trail, or when the first ride would come too late (`Worth` at `Day.Start`).
- `SkiBusRideRules.NightAtStop` says where the coach spends the night. It is false: the coach drives back to the hill.
- When one ride took so long that no more run is worth it (`Day.Open` without `Day.Runs`), the last ride home is still driven.
- A coach at the hill waits until everybody is off.
- A coach that is late is still the last coach (`Coach.LastToCome`), also after midnight. After a load this memory is gone. So a coach that comes up more than half an
  hour after the last coach's time then goes.
- With an unknown area score (after a load) every standing coach waits.
- Without a working stop a coach goes after 64 ticks. When the stop's entity is gone, the job removes the coach at once.

## The ride times

- The first road search gives a time by the pathfinder. `FromRoad` turns it into hours on the clock: 1 hour is 10,922.67 frames, or 182 s.
- Measured on 7 km: up 1.2 to 1.7 h at dawn, and 2.8 to 3.5 h from 10:00 to 15:00. The way home took 6.2 to 6.7 h after 14:40. So the first guess doubles the
  morning time for a later ride, and doubles that for the way home.
- The first real ride replaces the guess, and each later one moves the number halfway (`Learn`). There are six numbers: up before 10:00 and later, down before
  10:00 and later, home from 14:00 on, and home from 20:00 on. So a ride at 23:00 says nothing about one at 16:00.
- One ride moves a number to at most twice its value (`MostLesson`). A ride with an accident or a missing road teaches nothing, and a lost coach teaches nothing.
- A ride up before 05:15 teaches nothing. It is the empty coach after the last ride, in the late evening's traffic.
- Memory only. A load starts with the guess again.

## The people

The way from home to the hill:

1. **Plan.** `SkiCoachSystem.TellPeople` gives `SkiDaySystem` the next run of each stop (`SkiBusPlanRules.Offer`). People set out only for a coach that
   stands at the stop, or that is on the way down and in time (`Offer.Sure`, below). `BusHomesJob` finds the buildings with
   renters within 500 m. `ClaimJob` step D looks at one fifth of them per pass, from 04:00 on. A household or a tourist party has one roll a day. The free
   people who are awake go together. A child goes only with an adult of the household.
2. **Tests.** `SkiBusPlanRules.Judge`: reaches the coach, skis 2 hours, and is home by bedtime, work or school. The way home counts as learned, at most
   8 hours. Before the first lesson it counts as twice the ride up.
3. **Walk.** The plan is handed over like the plan of a pass holder: `Leisure` and `TripNeeded`, both aimed at the stop. The game walks the guest there.
4. **Wait and ride.** At the door of the stop the guest comes into custody (notes of SkiRiderSystem). The guest boards while the coach stands there.
5. **Off.** At most 4 people per step leave the coach at the hill. `Leisure`, `Target` and the claim now aim at the lodge. The guest walks to its door and is an
   ordinary guest from there: counted once and charged once. Two hours of skiing are left, however late the coach was. A lodge without a road has no
   way on foot from the coach, so this guest goes to the line of the nearest lift.

- The claim aims at the stop first (`BusLeg.ToStop`) and then at the lodge (`BusLeg.AtHill`). It teaches no trip times.
- No more run today for 2048 frames, or the area closes: the waiting people walk home. The same after 2 hours (`MostStopWait`) when the coach on its way
  is not in time.
- **In time.** The job adds up the road that is left: the lane, the `CarNavigationLane` buffer and the `PathElement` buffer. `RestHours` takes the usual
  length of the ride for that part of the road. `PaceHours` takes the pace of the last 0.5 to 1 hour. The later of the two counts. A coach that cannot
  drive now is not in time. Before this rule, 82 people set out for a coach that did 300 m in 3 hours in a jam.
- A guest whom custody cannot take (the group cannot be split) walks into the stop. The game then finds something else for this guest.
- After a load, the residents on the way to a stop get their claims back once (`FindBusGuests`). A tourist who still walks at that time does not.
- The lodge of a stop is the hill lodge, or the lodge with a road that the coach drives to.

## The hill end

T153 (r70): `SkiBusRules.CoachEnd` picks the far end. It starts from the stop's `DepotView.HillLodge`, the lodge that the
bill uses.

1. The hill lodge has `Building.m_RoadEdge`: the hill lodge is the end.
2. Else the end is the public road edge whose middle is nearest the hill lodge, within `CoachRoadRadiusM` (400 m straight xz). The log
   calls it "road near <lodge>".
3. Else (no road within 400 m) the rule before T153 applies: `DepotView.CoachLodge`, the nearest passing hill lodge with a road, even km away.
4. Else the stop has no coach.

The road search (`SkiCoachSystem.NearestRoadEdge`):

- It reads the net search tree (`Game.Net.SearchSystem`) after its writers complete. This is the SkiHazardSystem.Roads idiom.
- It keeps an edge with `Road` and no `Owner` (not a building's own net). The edge is not Temp, not Deleted and not a tunnel
  (`Game.Net.Elevation` below 0 at both ends).
- The edge needs a car lane that the coach can take. `CarLaneData.m_RoadTypes` has Car. `m_MaxSize` is at least the bus's
  `CarData.m_SizeClass` (the bus line check, RouteToolSystem.cs:408, 1.7.0f1). The lane is not `Forbidden` and not `Highway`.
- The stop's own road edge is left out. So a hill lodge beside the stop never makes a coach that turns at its own door.
- The edge entity is the target. The pathfinder takes every sublane of the edge at curve position 0.5 (PathfindTargetSeeker.cs:954-974
  `AddSubLaneTargets`). `FindTargets` gets there through the edge's `SubLane` buffer (:438-449, 1.7.0f1). So the coach stops at the
  middle of the edge, and the distance is measured to that middle.

Cache and log:

- The choice is cached per stop (`Stop.HillEnd`). A new search runs when the hill lodge, its road or the fallback lodge changes. It also runs when
  the road edge is gone, and every `RoadEndRefreshFrames` (16384), for a nearer new road.
- A changed end writes one `Coach [end]` line. The forms:
  "lodge L (the hill lodge, it has a road)". "road E near lodge L, N m from it". "lodge L2 (the hill lodge L has no road ...)".
  "none (...)".
- An end that moves more than 300 m is another ride: the learned hours start again.
- ResortBatch "bus coach end" proves `CoachEnd`. The edge search is main-thread code. A bridge pass must check it in game (unverified).

## The stand (anchor and interval are load-bearing)

Vanilla deletes a dummy at its path end. `VehicleUtils.PathEndReached` needs `EndOfPath | EndReached` (`VehicleUtils.cs:134-137`). The delete
is at `TransportCarAISystem.cs:366-397`. The AI runs on interval 16, offset 1 (`:1634-1642`), every vehicle every tick. The order in the
phase is:

1. `CarNavigationSystem` (`SystemOrder.cs:311`)
2. this system
3. the AI (`:317`)

`UpdateBefore` with the same interval inherits the offset (`UpdateSystem.cs:431-436`). `Coach [armed]` prints the frame's value, which must be 1.

- **Hold:** the job clears `EndOfPath` on each tick. The AI then sees no path end. The navigation sets the flag again on its next tick, because the
  path has no element left.
- **Go:** the job sets the target to the other end with `VehicleUtils.SetTarget` (Obsolete) and clears `EndOfPath` and `EndReached`. The AI looks
  for the new path in the same frame (`RequireNewPath`, `:480`). `SetupPathfind` clears only `EndOfPath` (`VehicleUtils.cs:228`). With `EndReached`
  left on, the coach would count as arrived when the last lane of the new path comes up.
- **Remove:** the job adds `Deleted`. Only at the hill, or without a working stop.
- At a building the bus pulls over beside the lane. At a road end it stops in the lane, so it never stands there. It goes on, or
  the system removes it and makes a new one when a ride home is due.

The system reads the vehicles in a Burst job on the system's `Dependency`. The job runs after that frame's navigation and before the AI. On the
main thread, a read of `CarCurrentLane` waits for navigation. A measurement showed 2 ms per rendered frame at 3x in a city of 355,000.
The orders and the spawns read the job's list of coaches on the next tick. So the first tick after a load only holds, and a saved coach gets no
twin. Of two coaches with one stop, the one with the higher index goes. `Coach [cost]` logs once per load.

A coach is lost only when its entity is gone. `SkiBus [lost]` names the cause, and the next ride that is due makes a new one. When the times leave no
ride in a day, they go halfway back to the first guess at midnight (`Relax`).

## Accidents

All from 1.7.0f1. The game starts an accident on a road with traffic and picks a random moving car there (`RoadSafetySystem`, `AccidentSiteSystem`).
Our coach is such a car.

1. `ImpactSystem` adds `OutOfControl` and `InvolvedInAccident`. The car slides.
2. `CarNavigationSystem.UpdateOutOfControl` (:638-668) sets `CarCurrentLane` and `Blocker` to their defaults and clears the path. The components stay on the
   vehicle. So a place read from the lane was (0, 0), and the place now comes from `Transform`.
3. `AccidentVehicleSystem` stops the car when it is slow. An undamaged car drives on when the police have secured the site, or after 14,400 frames.
   A damaged car is deleted 14,400 frames (1.3 h) after the accident.

In the second game test, three coaches went this way, each about 1.3 h after its last movement. The rule now:

- The coach stays the coach of its stop, and nobody aboard is hurt. The people sit on our anchor, not in the `Passenger` buffer, and only that buffer
  gets injuries (`AddInjuries`).
- When it is at rest and 0.5 h (`AccidentStand`) have passed since the accident, a replacement takes over there: same ride, same target, same people. This holds for
  each ride, with people or without.
- The replacement is the same entity. The job does what `StartVehicle` and `ClearAccident` do, and it also takes `Damaged`, `Destroyed` and `OnFire` away.
  The navigation then finds the nearest lane and asks for a new path. So no seat, anchor or save changes.
- The accident site then has no car of ours. The game ends it, and a police car on its way turns back (`PoliceEmergencyDispatchSystem.ValidateSite`).

## No road to the target

A search without an answer sets `PathFlags.Failed`, and the AI removes a dummy with that mark at once (`TransportCarAISystem.cs:352-363`). A road is also
missing for a short time: a vehicle that stands still blocks its lane for the pathfinder (`LaneDataSystem.CheckBlockage`, `RuleFlags.HasBlockage`). When it is the
only road to the village, no path is left.

- The job takes `Failed` away and sets `Pending`. So the coach waits as during any search. A save turns `Pending` into a new search.
- It looks again each 0.25 h (`RoadAgain`). After 3 h (`RoadGiveUp`) the system removes it, and its people wait at their stop.

## A coach without its parts

The job sees only a coach with `CarCurrentLane`, `PathOwner` and `Target`. When the entity lives without one of them, the coach stays the coach of its stop
and its people stay aboard. After 1.5 h (`MostMissing`) the system removes it.

## Jams

All from 1.7.0f1. `StuckMovingObjectSystem` looks at each vehicle every 64 frames. It follows `Blocker` from vehicle to vehicle. It sets `PathFlags.Stuck`
when the chain comes back to the vehicle (a ring), or when 100 vehicles in a row are slower than 6. A red light (`Temporary`) ends the chain. The AI then
removes a dummy, a returning bus and most other vehicles at once. So the end of a very long queue disappears. In the first game test, this took
the coach of a stop at 9.6 km twice in one morning.

- **It stays in the queue.** The job clears `Stuck` on our coaches. It runs between the check and the AI, so the AI never sees the mark.
- **It never keeps a jam alive.** A coach that is part of a ring for 0.1 h, or that has driven less than 10 m in 1 h, leaves the traffic.
  The job sets `CarLaneFlags.ResetSpeed` with a distance and a duration of 0. This is how the game puts a car onto a road from a building:
  - `VehicleUtils.CheckUnspawned` adds `Unspawned` (the AI calls it on each tick). Other cars ignore an unspawned vehicle
    (`CarLaneSpeedIterator`), and it is not drawn.
  - The coach still waits for the vehicles ahead of it. After about 10 m of driving the navigation clears `ResetSpeed`
    (`CarNavigationSystem.UpdateNavigationTarget`), and the AI removes `Unspawned`.
- So it is the same entity on the same ride all the time. Its start hour stays, and the ride teaches its true length. Nothing is removed and made again.
- The job reads the queue ahead only for the log and for the ring rule. A ring farther ahead does not count: the game removes its vehicles.
- The distance comes from `Odometer`.
- Not driven on a `Connection`, `Area`, `ParkingSpace` or `TransformTarget` lane.

## Spawn

Vanilla never makes a vehicle before its path (`RandomTrafficDispatchSystem.cs:223-310`). A probe entity (`PathInformation` + `PathElement` +
`LivePath`) gets the answer. `PathfindJobs.cs:1237-1266` writes the buffer, clears `Pending` and sets `m_Origin` (null = no road). The first
answer of a stop gives its ride times. A later one, when a coach is due, gives the coach its path. Then the
system adds the components of `TransportVehicleSelectData.cs:168-177` plus `TrafficSpawnerAISystem.cs:368-397` through `EndFrameBarrier`. It
adds `Game.Routes.Color` for the color (`TransportCarAISystem.cs:1101-1104`).

The coach starts at the hill end with the stop as its target. `InitializeRoadVehicle` (`Game.Vehicles/InitializeSystem.cs:606`, 1.7.0f1) places it
through `TripSource` at a lodge. A road edge has none of the parts it looks for, so the coach keeps the `Transform` set at creation: the middle of
the edge.

## Save

The saver's query excludes `LivePath` (`SerializerSystem.cs:171-209`). So the game does not write a probe that is alive at save time (no save
row). A load does not clear a probe either. `ClearSystem` destroys only entities with one of its listed components, `PrefabRef` among them
(`ClearSystem.cs:23-51`), and a probe has none. So OnGamePreload destroys every pending probe
(`Coach [probe] N pending road probe(s) destroyed before the load`). The bus itself saves like a vanilla dummy (it has `PrefabRef`). The system finds it again by `Owner` -> stop prefab. The
system removes a dummy bus whose owner no longer exists.
- The prefab file of the stop has no depot parts. A save of a 1.2 test build can hold a stop with `TransportDepot` and `ServiceDispatch`. The game
  reads `TransportDepotData` of such a building without a check (`TransportPathfindSetup.cs:285`, 1.7.0f1). So both go when the load completes
  (`SkiBus [load]`). `OwnedVehicle` and `Efficiency` are harmless and stay.
- A coach of 1.0.0 to 1.1.3 is the same vehicle with the same owner. The system takes it over wherever it drives.

## Log lines

- `Coach [end]`: the hill end and why. `SkiBus [road]`: the first road search. `SkiBus [stop]`: today's hours, or why there is no coach.
- `Coach [spawn]`, `SkiBus [run]` (each ride with its hours, what was expected, its jams, the people and their longest wait), `SkiBus [removed]`, `SkiBus [lost]`.
- `SkiBus [morning]`: one per stop and morning. How many people live within the walk, were free and awake, planned, set out, boarded and arrived, and why
  the others did not go. Each person counts once, at the last test that person reached.
  It also says what became of those without a ride. They did something else on the way, or they waited at the stop and walked home.
- `SkiBus [people]`: a coach or a stop is gone, or no coach comes, and what the people do.
- `SkiBus [accident]`: the clock, the place and the name of the event, and when the coach drives on. `SkiBus [no road]`: the same for a missing road.
- `SkiBus [stopped]`: the coach is there without the parts it drives with.
- `SkiBus [jam]`: the clock, the place, the blocked vehicles ahead and whether there is a ring. There are three lines. The game wants to remove
  the coach (again only after 100 m). It leaves the traffic. It is back on the road.
- `Coach [off]`: prefab missing. This session has no coach.
- `Coach [no road]`: the probe failed. It retries every 16384 frames.
- `Coach [probe]`: no answer in 2048 frames. The system retries.
