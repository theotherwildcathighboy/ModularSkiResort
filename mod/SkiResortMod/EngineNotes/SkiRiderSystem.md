# SkiRiderSystem: the custody core

Real citizens ride our chairs, gondola cabins and tram cabins as ride passengers (the ride-passenger primitive of vanilla). They wait in a
line on a line anchor at the base station and stay safe in every state and event. The pure rules (removal policy, power debounce, hold
window, slot and seat geometry) are in `SkiCustodyRules.cs`. This system applies them.

## Custody, the vanilla way

- **seat**: the write of `AmusementRideOnboardingSystem` (`:390-427`, 1.7.0f1). `CurrentVehicle` Ready, `Relative` (bone 0,-1,-1) and
  `RidePassengerAnimation` are set. `Moving`, `TransformFrame`, `HumanNavigation` and `HumanCurrentLane` are off. `EngagedInActivity` is on
  the citizen, and `InVehicle`. The walker leaves its place as vanilla boarding does. It leaves the `LaneObject` buffer of its lane, else
  the moving search tree (`ResidentAISystem.cs:4098-4104`). A stale lane entry ends the game after the release.
- **hand**: a rider moves between our vehicles with ONE Set of `CurrentVehicle`, `Relative` and `RidePassengerAnimation`. There is no
  structural change.
- **release**: `AmusementRideDeletedBuildingCleanupSystem.DetachOccupant` (`:97-116`) plus the clean-up of `RidePassengerAnimation` in
  `AmusementRideReleaseUtils.DetachOccupant` (`:131-135`). It happens at the composed pose, upright, on the terrain. `Compose` gives that
  pose as parent `Transform` x `Relative`, because the own `Transform` of a culled rider is stale. `HumanCurrentLane` goes Obsolete (vanilla
  finds the lane). `EngagedInActivity` is removed (every custody exit).
- **never**: remove a seated creature while its vehicle exists (the game ends). Never touch a rider without `Exists` and not `Deleted`
  first. The game removes a seated rider when the citizen dies or moves out. Such a rider is dropped, its seat freed, and logged once.

## Removal policy

- A carrier is `Deleted` while its base station stands. The rider goes to the holding anchor of the station in that frame (one Set) and
  boards a carrier of that station again. With no carrier for `SkiCustodyRules.HoldWindowFrames`, it is released at the anchor.
- Station gone, or `Delete all`: the vanilla release in that frame at the composed pose.
- A lift bulldozed section by section with its station standing is a run of carrier removals. The riders are held, then released at the
  station when the window ends.
- Power cut: `SkiCustodyRules.PowerDebounce` per lift. After `PowerReleaseFrames` (one game hour) on a stopped chair, the chair riders of that lift are released.
- Closed (no open run, or Close lift by the player): the lift runs until it is empty, then holds (`LiftLoopHold.ClosedForGate` in
  `ChairPinSystem` and `TramShuttleSystem`).
- The lift day (`SkiRiderSystem.Day.cs`, `SkiLiftDayRules.cs`): the arrival intercept, the hidden walk, the corral, laps and the end of the
  day. The first chair is `SkiDayRules.LiftsOpenHour` (09:00). The intake and the carriers' spin-up are half an hour before it.
- **outing start**: a sightseeing skier taken in before the first chair gets a drawn start time (`SkiOutingRules.StartAt`). The draw
  falls in `StartSpreadHours` from the intake hour, one draw per citizen and day. Its stay counts from that start
  (`OutingDeadline(citizen, lodge, start)`). An all-outing party starts at the draw of its leader (`ClassifyGroup`). The walk grows
  by the shift, and `ShiftDeadline` keeps the deadline at or before the closing. The skier waits hidden until the start.

## Carriers and anchors

- Every live carrier of a chair loop (`ChairPinSystem`) and every tram cabin (`TramShuttleSystem`) gets two components when the loop lists
  change. One is `AmusementRideCart` (`ResidentAISystem` skips its riders, `:1136-1140`). The other is `SkiCustodyVehicle` with its kind.
- Never a `Temp` tool-preview carrier. The loop lists hold none (`ChairPinSystem.cs:324-330`), and this system checks again.
- Anchors are `SkiSkierCarrierA` entities (`SkiSkierCarrier.cs`), ownerless, with `SkiCustodyVehicle.m_Host` = the base station. The line of
  the ride down stands at a top station (`SkiRiderSystem.Down.cs`).
- **seats**: a boarding takes the lowest FREE seat (`SkiCustodyRules.FreeSeat` over `SeatsTaken`: the seats its riders' `Relative`
  offsets map to, `SeatIndexOf`). A chair that comes in with riders on (a ride-on, a held rider) never gets a second rider on a held seat.
  `SeatsTaken` scans only when the chair carries someone (`LoadOf`).
- **load point**: `ChairPinSystem.TryLoadPoint` takes the point of the straight up lane nearest the station origin
  (`SkiLiftDayRules.FindLoadPoint`). Its travel is within `LoadAlignCos` of base-to-top. A coarse pass and two refines find it. A
  sample on the back of a fixed-grip bullwheel has a lateral tangent and never counts. `LoadPointMemo` keeps the point between rebuilds
  while the loop's length, segments and both station positions stay the same bit for bit.
- **anchor pose**: `RefreshLoops` moves every live line anchor whose pose differs from `LinePose` (`SkiLiftDayRules.AnchorMoves`:
  0.25 m or about 3 deg). This moves the fallback pose of a new lift and an anchor from an older save to the corral beside the up
  lane. Each move writes one "Riders [anchor]" line (`LogAfterFrame`).

## The Ski Bus's guests

`SkiRiderSystem.Bus.cs` (way up) and `SkiRiderSystem.BusHome.cs` (way home), state `CustodyState.Bus`, in a table of their own (`m_BusRiders`). No lift line, no ski day and no hold window sees them.

- The door of the small stop is a walk-in spot (6 m). The Ski Bus Station has none. There custody takes a guest when the game marks the end of his own way
  (`CreatureLaneFlags.EndOfPath`, about 2 m before the place where he will stand). For a walking group the leader counts (`EndsHisWay`).
- **The walk to the bay** (`SkiRiderSystem.BusBay.cs`), only on the way up and only at a station. The game leads most people to the nearest area, the plaza at
  bay 1. In the test that is 76 % from one side of the street and 94 % from the other, and 35 of 44 in the game (r470). Each second on foot counts 1.25 to 10 (`CitizenUtils.GetPathfindWeights`), and the random part of an area at most 60. The next bus can be in bay 2, 3
  or 4 (`BusView.UpBay`). Then a guest within 60 m of the station gets one search for a way to the platform there.
  - The search is a pathfind to `SetupTargetType.AreaLocation` with the area as its entity.
  - The answer is due after 64 frames, as in `SkiCoachSystem.SearchRoad`. With less than 48 frames left the game slows its clock down until an answer is there
    (`SimulationSystem.cs:231-243`, 1.7.0f1).
  - It runs on an entity of our own. `LivePath` keeps that entity out of the save: it is in the `None` list of `SerializerSystem`'s query (1.7.0f1).
  - An answer for an entity that is gone does nothing. `PathfindJobs.ProcessResultsJob` finds its owner by `TryGetComponent` and `TryGetBuffer`.
  - A guest who is gone before the search starts gives no start lane, and an area that is gone gives no target (`PathfindTargetSeeker.FindTargets`,
    `AreaPathfindSetup.SetupAreaLocationJob`). Then the answer has no origin, which counts as no way. `PathfindSetupSystem.PreDeserialize` drops the waiting searches at a load.
  - The new way is handed over as `ResidentAISystem.CurrentVehicleDisembarking` does it: other elements, `m_ElementIndex` 0, `PathFlags.Updated`.
  - `HumanNavigationSystem` first ends his step on the lane he is on. So the new way starts at `HumanCurrentLane.m_CurvePosition.y`.
  - The new way replaces the rest of his path only when he is on it and all of it is on foot. His bus must still be in that bay.
  - An access mark is a part of the way of its own. The owner of its path edge is the mark, a `TakeoffLocation` and no lane (`RoutesModifiedSystem.cs:163`, 1.7.0f1). People
    pass over it (`HumanNavigationSystem.cs:1168-1172`). In r472 the code took it for a way that is not on foot. So guests were asked only when they had passed the last mark, and
    1 of 86 walked on. `IsWalk` allows a mark now when both of its sides are for people on foot.
  - A guest whose own way ends in the area of his bay gets no search.
  - His `Target` does not change.
  - `PathFlags.Updated` then makes the game look at the way as at its own (`ResidentAISystem.CheckPath`). That also picks a random place in the area.
  - His path stays as it was in these cases: no way found, no answer in 1,500 frames, the bus gone, another bay by then. The same when a car or a city bus is
    still to come.
  - The bus leaves while he walks to its platform: custody takes him at the end of his way. He gets on the next bus from there.
  - The station goes away while he walks: its lanes go too. The game looks for a new way or sends him home, as on every other walk.
  - At most 2 searches start and 2 new ways are handed over in one step, and at most 16 searches run. The others ask again after 64 frames, while they still walk.
  - The log line is `SkiBus [bay]`, at most one an hour. It counts each reason why a guest does not walk on (`BayEnd`).
- **Off the bus at a station** (`BesideBus`), in town and at the drop-off. In r474 all came out at one point. It was the walk lane nearest to the station's middle, on the
  crossing where the buses drive out. One guest without a trip stood there for 16 game minutes. Now they stand on the platform of the bay where their own bus stands
  (`SkiCoachSystem.StandsInBay`, not `UpBay`).
  - `SkiBusStationPlan.StepOff` has 25 places on each platform, in two rows between the bus and the benches. `WaitAt` itself is no place to stand: there is a bench on the platforms of bay 2 and 4.
  - The place lies in a triangle of the area, at the height of that triangle. An end of a lane for people is in the same triangle. So the area is 0 m away, and the
    game takes that lane (`HumanNavigationHelpers.FindLaneIterator`, 1.7.0f1).
  - The game can start a way on such a lane (`PathfindTargetSeeker.AddPedestrianLaneTargets`). Area lanes and access marks go both ways
    (`PathUtils.GetSpecification`, `GetSpawnLocationSpecification`), so the way out is the way in.
  - Until he has a way, the game does not set the place to walk to on an area lane (`HumanNavigationSystem.MoveAreaTarget`). A new `HumanNavigation` has zero there, the
    middle of the map. `Game.Creatures.InitializeSystem` writes his own place there, but only in `Modification5`, perhaps after a simulation step. So the release writes it at once.
  - Without a trip and without a home he stays in the area, not on the crossing.
  - Everything else stays as it was: no bus in a bay, no platform, no lane, the small stop and a lodge. The same for a guest who is sent home while he waits.
- Waiting: on a holding anchor whose host is the stop, or the lodge on the way home. Riding: on a holding anchor whose host is the coach. `Rider.Host` is
  the stop in every state. `Rider.Home` says that the ski day is over, and `ReadyAt` says since when.
- `m_BusUp` holds the guests who got off at the hill, until their day ends. There are two ways into the wait at the lodge:
  - `EndDay`: the ordinary end of a ski day in custody (line, run, walk home, lunch). With less than 1 hour of the day left, the guest goes from the seat
    to the lodge's anchor. A fault, an avalanche, a walking group or a removed lift system releases the guest at once.
  - `LookAtGuest`: the day ended outside custody. The game ends the `Leisure` and leads the guest out of the lodge. There custody takes him with the code of
    the stop's door (`TakeAtDoor`).
- **Every guest on foot takes the coach.** After `Leisure` the game does not always send a citizen home (`CitizenBehaviorSystem`, 1.7.0f1). Work and school come
  first, then sleep, shopping and another leisure. Up to the third game test only GoingHome within 150 m of the lodge counted. 18 of 80 left "another
  way". A bus guest has no car at the hill, so that errand is kilometers on foot. Now such an errand waits (`CanWait`). Custody takes the guest wherever he
  walks, while he is nearer the lodge than his stop. It removes the new `Leisure`. From the stop he goes home.
- **In another building.** In the fourth game test 32 of 136 guests went into a shop or a bar next to the lodge after their day. There a citizen has no body, so custody cannot
  take him. A building within 500 m of the lodge, and nearer to it than the stop, does not cost the ride (`ComesBack`). His `Leisure` there ends at once.
  When he comes out on foot, custody takes him. The coaches wait for one hour. After that he waits at the lodge, and a coach comes for him. After 8 h
  he counts as gone another way.
- **Inside the lodge** (`SkiBusHomeTripSystem`). When the `Leisure` of a guest ends in the lodge, the game plans `GoingHome`. On foot the way costs more than the
  game accepts, so the path search finds no route. `TripNeededSystem` (1.7.0f1) then moves a citizen with the purpose GoingHome into his home at once. He never
  comes out of the door. In the game test r464 5 of 5 guests who left "in another building" were at home, 3 to 7 km away. The system gives each such trip of a bus guest the purpose
  `SendMail` before the game acts on it. For that purpose the game makes a body at the lodge, also without a route, and `LookAtGuest` takes him.
  The `[day]` line counts these guests as "led out of the lodge". Without a bus or a lodge for the guest the trip stays as the game planned it.
- Not taken: a guest in a vehicle or in a building farther away. The same for one on the way to a doctor, a shelter or out of the city. The
  same for one who got no place for one hour. The `[day]` line
  counts each of these ways.
- `BusHosts` runs each frame before `SkiCustodyHeal`. When the coach is gone, its people wait at the stop again, or get off at the stop when they ride home.
  When the lodge is gone, its people wait at the new lodge of the stop. When the stop is gone, everybody is released at that place.
- A release sets the creature's `Target` to null and ends the `Leisure`. Then `ResidentAISystem.TickWalking` (:1422, 1.7.0f1)
  sends the citizen home. A release at the hill clears `Rider.Host` first. Else a lodge without a walk lane would release him at the stop.
- **A bus at a drop-off** (Ski Bus Station, EngineNotes/SkiCoachSystem.md). On the way up the guest gets off at the station, and vanilla walks him to the lodge. His
  two hours of skiing start after that walk.
- On the way home he waits at the lodge. While the bus still waits for more people (`BusView.HomeBoards`), as many set out as the bus has seats (`IsAtCoach`).
  They stay hidden, in custody at the lodge, for the time of the walk (`Rider.WalksTo`, `ThereAt`). Then they get on. The bus waits for those on the way
  (`BusCount.HomeComing`), but not for the others when it must leave: they take the next one.
  While the bus decides, the guests at the lodge count as people for the other buses (`Home.Stay`). When those have too few seats, more guests may still set out. That costs one walk at most.
  Without this rule 153 guests and two buses needed three trips: the first bus left with 70 people, and 83 were there for 80 seats.
  After a load one guest can be ready since the early morning. His 8 hours end while the called guests still come, and the bus left with 44 people. So it has `LastHomeHold`.
- So nobody is on foot between the lodge and the bus. When the bus is gone, all of them wait at the lodge as before. The walk is memory only: after a load
  they set out again.
- A load reads the state from the host of the anchor: a stop, a lodge, or a bus with a stop as its `Owner`.
- A guest who walks into the stop's building (the load forgot his plan, or his group cannot be split) is not lost. All from 1.7.0f1. The arrival removes
  his `TravelPurpose` (`CitizenTravelPurposeSystem`). `LeisureSystem` finds no provider at the stop and looks for another place. It finds one, or it
  removes `Leisure`. Then `CitizenBehaviorSystem` sends him to something else or home (a tourist to the hotel).
- See also the notes of SkiCoachSystem.

## Persistence

Nothing persisted of ours beyond `SkiCustodyVehicle`. At load the rider table is rebuilt from the saved ride components (vanilla saves
them). The state comes from the kind of the vehicle. The host comes from the marker (anchors) or the loop (carriers). The slot comes from
the order, and the home lodge from the `Target` of the creature. Nothing is unrebuildable: a rider who had passed the top rides up again,
because the rider system unloads at the top.

## Phase and thread

`Modification4B`, BEFORE `SkiCustodyHeal` and the ride release of vanilla (`AmusementRideDeletedBuildingCleanupSystem`,
`SystemOrder.cs:668`). Chairs carry `Deleted` from `SubObjectSystem` (2B) until `CleanUpSystem` at the end of the frame. `TickInVehicle`
removes a passenger whose vehicle has no `PrefabRef` (`ResidentAISystem.cs:1136-1140`) at the next simulation tick.

Main thread, `EntityManager`. Structural changes are rare (seat, release, anchor create). The per-frame work is a query emptiness check and,
every 8 frames, a proximity pass.

## Log discipline

"Riders" lines: created, the prefab line per session, ARMED and adoption per load. One line comes per removal event, per power unload and
per hold timeout. A vanished summary comes at most once per 64 frames. An EXCEPTION line names one guest or one lift that is out
until the next load, or the full stop (next section).

## Faults

`SkiFaultBook` holds the rules, `SkiRiderSystem.Faults.cs` does the work, `SkiCarrierSystem.Faults.cs` is the part of the skiers.

- Each loop over riders has a guard around one rider. The guest is released alone and never taken again in this load (by creature and by
  citizen). When that release throws too, the guest leaves the tables and the heal releases it one frame later (`NoteStuck`).
- Each loop over lifts has a guard around one lift. The lift leaves the ride loops until the next load and its riders are released.
- A fault that belongs to no guest or lift is the full stop. A second fault of the same guest is one too, and so is the fifth fault of
  one part in a game day. All riders are released. The hub shows the `SkiingOff` row.
- Six game hours after the first stop custody starts again from a clean table, when nobody sits on a vehicle of ours. The faulty guests
  and lifts stay out. A second stop is final until the next load.
- Every fault writes one `!!!` line with its stack. A `try` costs nothing while nothing throws. No guard runs inside a Burst job.
- The bridge op `rider fault {site, times}` throws at a named place.
