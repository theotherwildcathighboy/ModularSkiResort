# SkiCoachSystem: the Ski Bus

Citations: `tools/decompile/1.6.2f1/`, and `1.7.0f1/` where noted. Research: docs/research/1.2/R420-SKI-BUS.md.

Each working stop (`SkiBusRules.IsBilled`, plus a hill end, below) has one to four coaches: `SkiCoachBus` with `PublicTransportFlags.DummyTraffic` and
the stop as `Owner`. It has real lanes, lights and road wear. It is on no line, comes from no bus depot
and has no city bill.

Its main file `SkiCoachSystem.cs` has the stops, the job, accidents, jams, roads and the bus made at the hill. `.NewBus.cs` has the bus made at the stop, and the number of
people that the game shows. `.Fleet.cs` has the orders, `.Places.cs` where they stand and `.Desk.cs` the hub.

## More than one coach

- **The number** is a `SkiSetting` row of the stop (`SkiSetting.BusCount`, 1 to 4). No row = 1: each save from before. The first one belongs to the stop
  and is never sold. `ChangeBuses` books 45,000 for one more, and half of it back. That is
  the city's money only, with no line in the ledger, like the purchase of a groomer (`SkiOperationsSystem.ChangeUnits`).
- The stop never owns more than its curb has places (`MostOwned`). The hub shows that number as the maximum, and says why when it is below 4.
- A bought coach stands at the stop at once. It waits only when guests at the hill would have no other way home today (`SkiBusFleetRules.StartNow`). A sold one goes when it stands empty at an end (`Leaves`).
- A stop that rides along with another one owns no buses. Its own bus leaves at an end like a sold one, or on the road when it is empty and 1000 m from the camera
  (`SendUnseen`). In the game test r464 two such buses drove 7.6 and 9 hours to stops that had joined a route just after the start.
- **Each coach sleeps at the stop** (`GoesToSleep`). A coach that is not on the road starts for the stop when the curb has a place. The other coaches at the hill must have seats
  for each guest there. That holds at each hour, also in the evening, across midnight and for a coach bought at noon. The coaches start 0.25 h apart. In the
  first test they started at 02:10 and stood 4 h in the jam of the only road. So they arrived after the first run.
- **Each coach keeps the timetable of one coach** (`SkiBusRideRules`). `SkiBusFleetRules` changes only what it sees: the people for whom the others have no
  seat. With one coach each answer is the same as before (ResortBatch "bus fleet").
- At each end one coach at a time takes people (`Loader`). The next one starts to load when the first one leaves, so they leave one after the other.
- The offer to the planning is the next run with a free seat (`LeadOf`). `Offer.MoreSeats` says that later runs have seats. Who finds no seat now then waits for
  one of those, and does not count as "no seat".

## Where they stand

The game knows one place at a building: the middle of the lot's front edge. Each vehicle that comes stands there, one inside the other. A
`TransformTarget` lane blocks no traffic, so a standing coach never closes the road.

That middle is on the sidewalk, and a vehicle stops there with the heading it comes with. So the last meters are ours.

- The places are at the curb of the building's side: parallel to it, in the direction of the lane there, 15 m apart (`SkiBusPlaceRules`). Place 0 is in
  front of the building, the next ones behind it, then ahead of it. So a coach that comes passes few coaches that stand.
- The curb is the far side of the parking lane (`ParkingLaneData.m_SlotSize`). On a road without parking lanes it is the side of the car lane: the
  coach then stands in the lane.
- A lane goes from crossing to crossing at most. A place needs the whole coach and 2 m within that lane. So no coach stands on a crossing. A
  road piece of 80 m has 4 places, one of 45 m has 2 and one of 30 m has 1.
- A coach without a place at the stop does not drive down. It waits in the lodge: the system removes it there and makes a new one when a place is free.
- **On the right side of the road.** A road search to a building ends on either side of the street. Each place has a marker entity with an
  `AccessLane`: `PathfindTargetSeeker.FindTargets` takes exactly that lane and curve position. The job makes the marker the `Target` in the tick in which the AI
  searches (`RequireNewPath`), and the building again in the next tick. The search keeps the entity that it was given. A coach that leaves has the marker as
  its lane, so its road starts beside it. A save in that one tick has no target: the job then sends the coach to its stop.
- **The aim of the last tick.** The navigation takes a new `m_TargetPosition` only near the last one (`CarNavigationSystem.UpdateNavigationTarget`, `num6 < num8`).
  While a coach stands, its aim is the front of the building until `Pose` writes over it. In the tick of an order no pose runs. So the coach drove to the
  front first, came back to its place, and only then took its road. In a station this went through the platforms and the building. The job
  now holds the coach in that tick (`Stay`), so the next aim is its own place.
- When no road leads to that lane, the coach's own search takes the building, so either side. Such a coach stands parallel to the curb too, against the traffic.
- **The pose.** `PullOver` ends the last lane 14 m before the place. From there `Pose` writes `CarNavigation` each tick, after the navigation and before
  `CarMoveSystem`. With a `m_TargetRotation` that system takes the rotation as it is and moves straight to `m_TargetPosition` at `m_MaxSpeed`. The game parks
  cars the same way. `SkiBusPlaceRules.Next` gives an S-curve to the curb. The coach has arrived (`EndReached`) when it stands in its pose.
- `CarCurrentLane` stays on the building. So a save holds a standing coach as before, and after a load it stands on the same place.
- **Parked cars.** The game keeps a parking lane free where it has a `LaneOverlap` (a driveway). `TendCurbs` adds one per place that the stop's buses need,
  and `PathfindUpdated` for the free space. The game makes the overlaps new with the lanes and after each load, so nothing stays in a save. A car that is
  already there gets `FixParkingLocation`: the game moves it to the next free space, as after work on a road.
- The curb is kept free for a stop that works and whose area is open. The same holds under a coach that is there or on its way. All other curbs go back to
  the parked cars. The job runs until that is done, also when no stop works (`HoldsCurbs`).
- **Two buildings on one curb.** A place is not free while a coach of another building has its place within one coach length on the same lane (`Holds`).
  The number on the card leaves out the places that the other stop's coaches need (`PlacesFor`).
- **A place that moves** (the building moved, or a new crossing split the road). A coach that stands takes the nearest free place within 20 m, and moves over
  along the curb. With a longer way it drives there: `Again` tells the navigation to look for its lane. When no place is free, it stays where it is
  until it leaves (`Stay`). The game would drive it onto the sidewalk.
- A lodge with a car entrance (a `Road` spawn location) has the game's own place only: the game leads the coach to that entrance.

## The day of a coach

`SkiBusRideRules` holds all hours (pure, ResortBatch "bus ride times", "bus hours", "bus stands", "bus weeks"). With the lifts' hours and the
learned rides of the stop:

| Step | When |
| --- | --- |
| A new coach: made at the stop, on a free place (see Spawn) | At once, at any hour of a day in the season |
| One that has gone into the lodge: starts at the hill, drives empty to the stop | `Day.Start` = the first leave less half an hour less the ride down |
| Leaves the stop with the first ride up | From `Day.FirstLeave` on = half an hour before the lifts open, less the ride up, never before 05:15 |
| Leaves early on a powder day | The first of two or more buses, when two can stand at the stop and there is time for one more run of that bus. Not on a route with more stops (`HasEarlyRun`). From `Day.EarlyLeave` on: 1.5 hours before the lifts open, less the ride up, never before 05:15 (`SkiBusFleetRules.IsEarly`). It waits for people until `Day.FirstLeave` at most. An empty bus waits for the usual hour |
| After the early run | The other buses wait for people up to 3 hours, not 1.5 (`Day.Hold`). The early bus goes down again empty when no other one is at the hill or on the way down (`GoesAgain`). Without these two rules a village of 450 people lost 5 % of its guests on a powder day: the later buses left half full |
| Waits for people on the way | At most 1.5 hours (`MaxHold`). It leaves when it is full, or when nobody waits and nobody is on the way. The first run of a day waits the 1.5 hours when it has free seats, because most people still sleep. At a station with parking spaces a later run waits longer (see "Park and ride") |
| Another run | When somebody waits, walks to the stop or wants a later run. The coach is back at the hill 2 hours before the lifts close, and by 14:00 (`HomeFrom`) |
| Stands at the lodge | While a guest of the stop is up, or until `Day.LastBus` |
| Rides home (`GoesHome`) | At once when every guest who is up is aboard, or when it is full. When the first guest has waited 1 hour, and this coach can be back before `Day.LastBus` or another one takes the rest. Without either it is the last ride, and it waits for everybody. When the first guest has waited 8 hours (`MostHomeWait`), it leaves in any case. When no bus can be back soon for the others, it takes guests for half an hour more (`LastHomeHold`). At a drop-off it leaves at the hour on the board (`Home.Held`, `Home.Due`). Before it only when it is full or has all its guests |
| Last call (`CallsAll`) | On the last ride only: when the first guest has waited 3 hours, and at once at night or in a closed area. The day of the others ends, and all go home together. The coach waits up to 5 more hours for each of them (`CallHold`). In the game a called guest needed 3 to 3.8 hours on the clock for the lift, the trail and the way to the lodge. With the 2 hours of before, a coach left 22 of 40 guests behind |
| Latest ride home | `Day.LastBus` = one hour after the lifts close. From then on a coach leaves with the first guest who is ready when another one is there for the rest. The last one calls the rest and waits for them. Also when the area closes early |
| Parks by day (`Parks`) | It stays at the stop while nobody is at the hill and nobody wants a ride, also before the first run. Its stand counts from the next guest on |
| The first run, and nobody comes yet | It waits. For a guest who still skis at the hill it leaves at the first run's latest hour. For one who waits there it leaves at once |
| An empty bus behind the one that loads | It stays while the people on the way to the stop need its seats, also when guests wait at the hill (`KeepsSeats`). The bus before it leaves at its latest hour and is there for them. The board at the hill names that bus (`NextHome`). Without this rule one guest at the hill took the second bus away at 05:38. Then 75 people with a seat had none (r487) |
| Drives up again in the evening | After a quarter of an hour when people wait at the lodge |
| The night | At the stop, from the last ride home until the first ride up |

- A day has no coach when the area has no open trail, or when the first ride would come too late (`Worth` at `Day.Start`).
- `SkiBusRideRules.NightAtStop` says where the coach spends the night. It is true: at the stop. So a village has its coach in the morning without an empty ride down. The
  learned ride down can be too long for a day. Then only a stop with a coach, or with a place for a new one (`BeginsHere`), still has runs (`DayOf`, `hasCoach`).
- With nobody up there is no ride home. At `Day.LastBus` the coach drives down to its stop for the night.
- In a closed area the coach drives to the hill and goes. The next open day gets a new one.
- A missing coach is made for people who wait at the lodge at any hour (`Due`), also when the area is closed. They have 512 frames to get
  on, because a new coach drives off at once.
- At a road end the coach never stands in the lane. It takes the people who wait there in a quarter of an hour. Else it goes, and a new one comes.
- A coach waits until everybody is off, at both ends.
- The timetable never removes a coach with people in it. When its stop does not work any more, it takes its people home first.
- The lodge or the road end can be removed while the coach drives there. In the same tick it turns to the new end or back to the stop (`SkiBus [turn]`). The game removes a
  dummy without a target.
- With an unknown area score (after a load) every standing coach waits.
- Without a working stop a coach goes after 64 ticks. When the stop's entity is gone, the job removes the coach at once.

## The ride times

- The first road search gives a time by the pathfinder. `FromRoad` turns it into hours on the clock: 1 hour is 10,922.67 frames, or 182 s.
- Measured on 7 km: up 1.2 to 1.7 h at dawn, and 2.8 to 3.5 h from 10:00 to 15:00. The way home took 6.2 to 6.7 h after 14:40. So the first guess doubles the
  morning time for a later ride, and doubles that for the way home.
- The first real ride replaces the guess, and each later one moves the number halfway (`Learn`). There are six numbers: up before 10:00 and later, down before
  10:00 and later, home from 14:00 on, and home from 20:00 on. So a ride at 23:00 says nothing about one at 16:00.
- One ride moves a number to at most twice its value (`MostLesson`). A ride with an accident or a missing road teaches nothing, and a lost coach teaches nothing.
- A ride up before 05:15 teaches nothing. It is for guests who are still at the hill, in the night's traffic.
- **The ride home in the plans** (`SkiBusPlanRules.WayHome`) is a slower number than the one of the timetable. In the game test r484 one jam made four rides home take 9.6 to 12.8 hours.
  On the next day the plans allowed 8 hours for the way home. Such a day fits only people who go to bed late, and they get up late too. On the day before, 767 people had wanted a seat.
  Now about 25 did.
  - All rides home of one evening are one lesson. It makes the plan longer by at most half an hour (`MostWorse`). A better evening counts by half. The evening ends at 14:00 on the next day.
  - A day without a ride home teaches nothing, so the plan goes halfway back to the guess. Without that, a stop without guests would stay without guests.
  - A jam each evening still ends the service: after five evenings the plan has its 8 hours. From 7 hours on (`FewComeFrom`) the hub says "The ride home takes 11 hours, so few people come."
    That line does not show next to "The bus is stuck in traffic.", because the cause is the same.
  - The cost: guests can come home after their bedtime while the jam lasts. On the day of the test they did so too, and nobody was lost.
- A day without one run up (`RanUp`) moves all six numbers halfway back to the guess (`Relax`), like a ride that is too long for a day.
- Memory only. A load starts with the guess again.
- A later day had normal wind and no accident. The rides home after 14:00 took 1.5 to 2.9 times the hours of the road search. The first guess is 4 times. The rides
  up before 10:00 took 0.8 to 1.5 times these hours, and one ride home at 21:16 took 1.05 times.
- A guess that is too long only makes the first evening after a load careful. The last call then comes 3 hours after the first ready guest. That matters for ways of about
  0.6 to 1.0 h by the road search (estimate). A longer way has no second ride home in any case (`BackForLast`).

## The people

The way from home to the hill:

1. **Plan.** `SkiCoachSystem.TellPeople` gives `SkiDaySystem` the next run of each stop (`SkiBusPlanRules.Offer`). People set out only for a coach that
   stands at the stop, or that is on the way down and in time (`Offer.Sure`, below). `BusHomesJob` finds the buildings with
   renters within 500 m. `ClaimJob` step D looks at one fifth of them per pass, from 04:00 on. A household or a tourist party has one roll a day. The free
   people who are awake go together. A child goes only with an adult of the household.
2. **Tests.** `SkiBusPlanRules.Judge`: reaches the coach, skis 2 hours, and is home by bedtime, work or school. The way home counts as `WayHome` has
   it, at most 8 hours. Before the first lesson it counts as twice the ride up.
3. **Walk.** The plan is handed over like the plan of a pass holder: `Leisure` and `TripNeeded`, both aimed at the stop. The game walks the guest there.
4. **Wait and ride.** At the door of the stop the guest comes into custody (notes of SkiRiderSystem). The guest boards while the coach stands there.
5. **Off.** At most 4 people per step leave the coach at the hill. `Leisure`, `Target` and the claim now aim at the lodge. The guest walks to its door and is an
   ordinary guest from there: counted once and charged once. Two hours of skiing are left, however late the coach was. A lodge without a road has no
   way on foot from the coach, so this guest goes to the line of the nearest lift.

- **Each seat once.** `TellPeople` counts the free seats, and the plans arrive after that. `NewBusGuests` keeps the plans that the count does not know yet, and
  `ScheduleBus` takes them off the seats. Without it, two looks in a row gave the same seats away.
- **Season pass holders.** `ClaimJob` step C asks them, and step D asks the homes near a stop. Step C leaves a home out only when the bus has a free seat and no lodge
  is within a walk. A holder whom the bus cannot take (`CannotRide`) is asked by step C too, because he may drive.
- With custody off after an error (`CustodyOff`) no stop offers a run.
- The claim aims at the stop first (`BusLeg.ToStop`) and then at the lodge (`BusLeg.AtHill`). It teaches no trip times.
- No more run today for 2048 frames, or the area closes: the waiting people walk home. The same after 2 hours (`MostStopWait`) when the coach on its way
  is not in time.
- **In time.** The job adds up the road that is left: the lane, the `CarNavigationLane` buffer and the `PathElement` buffer. `RestHours` takes the usual
  length of the ride for that part of the road. `PaceHours` takes the pace of the last 0.5 to 1 hour. The later of the two counts. A coach that cannot
  drive now is not in time. Before this rule, 82 people set out for a coach that did 300 m in 3 hours in a jam.

The way home:

1. **The day ends.** `Leisure.m_LastPossibleFrame` is the earlier of the lifts' closing and bedtime less the way home (`SkiUntil`). A guest in custody whose day has less
   than 1 hour left goes to the lodge and waits. A guest in the lodge is led out by the game, and there custody takes him. It does not matter where the
   game leads him (notes of SkiRiderSystem).
2. **Wait.** Hidden, on a holding anchor of the lodge. Nobody waits longer than 8 hours (`MostHomeWait`). There is one exception (`EndsWait`): a guest who sits in a bus at the hill, or walks to it.
   That bus leaves after the 8 hours, when those on the way to it are aboard. The guests who are ready later take the next one. If the bus cannot drive, or has not left
   2 hours later (`LeavesWithin`), its guests go home by the ways of the city.
3. **Ride.** The same coach, up to its number of seats. The rest waits for the next one.
4. **Off.** At the stop, 4 people per step. They have no `Target`, so the game sends them home (`ResidentAISystem.ReturnHome`).

- **No more guests up than seats home** (`EveningSeats`). All guests can be ready at the same hour. The second load then waits for a round trip. So a stop takes
  one load of guests up, and one more for each round trip that fits into 4 hours (`MostEveningWait`). The offer's seats go down by all who are at the hill
  or on the way there. Until a real ride home taught its time, it is one load.
- **Last call** (`SkiRiderSystem.CallGuests`). A coach that goes home with the first guests of a far village would come back too late for the others. So their
  day ends after 3 hours of waiting: `Leisure` and the custody deadline move to now. Each guest finishes the run or the lunch and goes to the coach.
  Nobody is called before 2 hours at the hill.
- With less than 1 hour of skiing left, or in a closed area, the people keep their seats for the ride back. They pay nothing.
- No road or no working stop for 2048 frames: the people at the lodge go home by the ways of the city. After 8 hours they do so too.
- A guest whom custody cannot take (the group cannot be split) walks into the stop. The game then finds something else for this guest.
- After a load, a guest on an anchor of a lodge waits for the coach home, and his stop is the one nearest his home. A guest in the coach is on the way up when his
  `Leisure` aims at the stop. Who skis or sits in the lodge is found once by his home (`FindBusUp`). It is within the walk of a stop and more than 900 m from
  the hill end, and the household has no car with it. Tourists inside the lodge are not found. They go home by the ways of the city.
- After a load, the residents on the way to a stop get their claims back with its first offer (`FindBusGuests`). A tourist who still walks at that time does not.
- **All stops first.** Each stop waits for its own road search after a load. Nobody is told which stop is his before all of them have an answer
  (`StopsKnown`, at the latest after 3072 frames). Else a guest rides to the stop that answers first.
- The lodge of a stop is the hill lodge, or the lodge with a road that the coach drives to.

## The hill end

T153 (r70): `SkiBusRules.CoachEnd` picks the far end. It starts from the stop's `DepotView.HillLodge`, the lodge that the
bill uses: the nearest lodge where a ski day can start (`HillFor`, `IsBetterHill`). Only an area without one uses the nearest of the others: a merged building or a lodge
up the mountain. In the player test r483 the buses went to a merged hotel. It stood nearer to the stop than the Grand Lodge, but far from the lifts.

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
twin. `Coach [cost]` logs once per load.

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
  So no seat, anchor or save changes.
- **It goes on from the lane it drove on** (`Coach.Road`, `BackOnRoad`), at the point nearest to the wreck. The navigation takes the nearest lane, whatever its
  direction (`CarNavigationHelpers.FindLaneIterator`). On 2026-12-30 two coaches slid over the median and then drove kilometers the other way to the next
  turn. The same holds for an undamaged coach that the police let go. After a load in the accident the lane is not known, and the nearest lane holds.
- The accident site then has no car of ours. The game ends it, and a police car on its way turns back (`PoliceEmergencyDispatchSystem.ValidateSite`).

## The Ski Bus Station

The station (`SkiBusStation`, `SkiBusStationPlan`) is a stop with four bays on its own lanes. Its catalog name is pending, so the hub shows no tile until the
prefab is there. Without the prefab `m_StationPrefab` is Null and nothing of this part runs. The first test in the game (block model): buses find their bays,
stand in them and leave by the side lane.

- **Bays.** `FindBays` looks through the lanes of the building's own nets (`SubNet`, `SubLane`). A bay's lane passes the point of the table within 0.5 m and
  5 degrees. So the order of the nets in the prefab is free. A bay is a place like one at the curb, but with a lane of its own.
  There is no pull-in, no curb and no parked car.
- The game makes the lanes after the building. Until each bay has its lane, the buses use the street as at a stop. The system looks again after 512 frames. The
  second look without a lane writes one line (`SkiBus [places]`).
- **Two roles.** A station within 200 m of a hill lodge of any kind (`NearestHill`) is the drop-off (`DepotView.DropOff`). It owns no buses, takes no guests and pays no bus bill. Every other
  station is a stop in town with up to four buses. The role follows the lodges: a new lodge beside a station makes it a drop-off. Its buses then leave when
  they are empty, and the saved number stays for the day when it is a stop again.
- **The hill end.** A drop-off with a road comes before the hill lodge (`CoachEndKind.Station`). All stops of the ski area end there: at the one next to their own
  hill lodge, else at the nearest one. With every bay taken, a bus goes to the curb of the lodge (`HillPlace`).
- **Order.** In town bay 1 fills first, next to the street. At the hill bay 4 fills first, next to the way to the lodge.
- **A new bus at the drop-off** starts in a free bay (`SearchStartOf`). The game places it at the start of its path (`InitializeSystem.CalculatePathTransform`).
  With no free bay, or no road out of the bays, it starts on the street in front.
- **Where people wait.** The game leads a guest to a random one of the building's `SpawnLocationElement` entries (`PathfindTargetSeeker.FindTargets`, 1.7.0f1). The
  drawn one costs up to 30 extra, the others 30 to 60. The station's entries are its four Hangaround Areas: the plaza and three islands. An access mark
  (`TakeoffLocation`) is no end of a way. It joins the two nearest of street, path and area (`WaypointConnectionSystem.FindLane`). At first no mark joined
  the red walk to the street or the plaza. So nobody reached the islands from the front. `SkiBusStationTests.WaysIn` checks the plan.
- **No walk-in spots.** The station has no Pedestrian Spawn Location, only areas and access marks. Vanilla CityPark01 and BusStation02 do the same. At a spawn location the
  game deletes the body soon after the arrival. In an area the guest stays and stands until custody takes him.
- **The walk.** The distance to the lodge counts in the plan, both ways (`Offer.Walk`). A guest who gets off walks to the lodge like any guest. For the way home, see
  EngineNotes/SkiRiderSystem.md.
- The upkeep of a station pays its first bus. The bus bill counts from the second one (`SkiBusStationPlan.Billed`).

## Park and ride

People who live too far away to walk to a stop drive to a station in town, park there and take the bus (`SkiBusParkRules`). There are three groups (`CarGuest`). Not tested in the game yet.

- **The order** for seats and parking spaces: people who walk to a stop, `NoWay`, `Driver`, `Chooses`. Each group gets only what the groups before it leave.

- **Drivers to the hill.** Steps B and C of `ClaimJob` decide who skies today and how, as without a station. Only then `ParksAtStation` looks at the drivers. So the
  number of skiers stays the same for them. A driver parks at the station when all of these are true (`SkiBusParkRules.Judge`):
  - He lives more than 3 km from his lodge (`FromLodgeM`), and not within the walk of a stop. With evenly spread homes that is 64 % of the drivers (from
    `DistanceFactor`). With 4 km it was 41 %.
  - The nearest station is less than half as far as the lodge (`OnWayShare`). This cuts more: 9 % of the drivers are left with a station 4 km from the lodge.
  - Nobody else of his household parks at a station today.
  - The car that he keeps, if he keeps one, stands within 500 m of where he is (`CarNear`). Else he would come to the station without it.
  - The bus gives him a seat and two hours of skiing, and brings him home in time.
  - A parking space is left.
  - His household is in its share of the day (`Share`, `DayRoll`). With full lots at the hill (`SkiDayPick.LeavesCar`) all of them park at the station.
- **The share by household** (`Share`): one person 1 in 2, two or more without children 1 in 3, with children 1 in 4. In surveys of ski guests, people alone take the bus much more often than
  couples. Children add a little. Teens count as adults. The shares hold for `Driver` and `Chooses`. `NoWay` has none: for them the bus is the only way.
  The log counts "in families who drive themselves": people in households with children that are not in their share today.
- **Who goes first.** `KeepSeats` adds up the last look at each home, over all stops of the bus. `BusStop.Walkers` counts the people within the walk who want a ride and have
  no seat yet. `First` adds those who cannot drive to the hill. `CarsFirst` is the same for the parking spaces. `NoWay` gets the seats beyond `Walkers`, and `Driver` those beyond
  `First`. Before each home was looked at once from 04:00 on with a bus to come, nobody gets a seat by car.
- **People who would rather take the bus** (`Chooses`). One can drive to the hill from their home, and the station is less than half as far as the lodge (`OnWayShare`).
  A household is asked when it is in its share of the day (`Share`, `ChooseRoll`). The roll is independent of the wish to ski and of `DayRoll`. All other tests are those of a bus guest.
  - **People still asleep, at work or away.** They ask for a seat later than a driver does, because the drive takes longer than the walk. `Kept` is `First` plus everybody of the
    earlier groups who may still take this run (`MayComeLater`). `AnyTime` also counts who can only reach a later run. Both are below 0 while anything is unknown. Then nobody is asked.
  - **Half of the rest** (`Left`). They get half of the seats and spaces beyond `Kept`. The other half stays for the drivers to the hill, who decide at any time.
    The room at the hill has the same rule, beyond `PlacesKept`: everybody at any stop of the ski area who may still come by bus today (`KeepPlaces`).
    Each bus counts for at most the people that it can still take (`Places`). Else one crowded stop in town would keep all the room. While one stop is not known yet, nobody is asked.
  - **A parked bus** (`Open`) leaves a while after its first guest. So they do not call it while somebody of the earlier groups may still want a ride. A spare
    bus is no help. A late riser often has only the last run of the day.
  - **A bus that passes by** has its seats for the stops ahead. They take only the next run from the home stop.
  - **At the bus** they get on after every other guest who waits there has a seat (`GetsOn`, `CountFirst`). This matters when a bus is missing. It holds for both directions.
  - **Yesterday's guests** keep their turn at the bus until the end of the next day, for a bus home after midnight (`ChoseBus`). Who comes in another group the next day gets on like them.
- **Who is asked** (`MayAsk`). One of a household goes by a station on a day. That bars nobody of the household from a ski day by another way.
  A household with a ski day by another way does not choose the bus: its car may be in use (`m_SkiHomes`). Tourists go together as a party, and step C plans the days of pass holders.
  So neither choose the bus. Both still park at the station as drivers to the hill. After a load, the households of all guests of the save do not choose the bus that day.
  Guests on the way to a stop, and those whose car stands at one, count as sent (`m_HolderSent`). So nobody else of their household drives to a station that day.
- **Later runs wait for cars** (`Day.LaterHold`, `IsLater`). People are told the next run only. Who comes by car needs up to 2.6 hours, so with a wait of 1.5 hours most homes never reach a bus.
  At a station with parking spaces a run waits up to 2.5 hours (`ParkHold`) when it is ready after the latest hour of the first run.
  - Only on a day on which people can come by car (`TryCarsToday`). The station is then not full for cars, and a home that is asked has to drive there.
    The answer comes once, after 04:00, and holds for the whole day. So the board does not jump. Until then the answer of the day before counts.
  - The plan of a day counts from the latest hour of such a run (`Offer.Goes`). The bus may stay that long with nobody on the way. Else people with little time are promised hours that they do not get.
    When the bus that loads is full, the plan counts from the latest hour of the one behind it (`Behind`).
    That one may still be on its way down. Its stand counts from the hour when the full one has left.
  - It never leaves earlier than without parking, and is at the hill by 14:00. It leaves at once when it is full. It also waits while nobody is on the way: the board has named its hour.
  - `LatestLeave` is the one place for it. So the offers, the orders, both boards and the rows in the hub have the same hour.
  - The first run keeps its hour. With one bus the rule holds for its second run, and for the first one when nobody came before its hour.
  - After a load the stand of a bus counts from that hour on. When the first run's hour was still to come, each bus that stands there waits like a first run (`FirstAfterLoad`).
    That is up to 1.75 hours after the load, as at every stop. The hour that the board had before is not saved.
  - Not on a route with more stops: people at the next stops are told when the bus can be there first. Not for the early run of a powder day.
  - Why every later run and not only the last one: with four buses the last one is seldom needed, and then nothing changes.
  - In the model (1,172 people in the far homes, 2 or 4 buses) 6 to 11 more people a day come by car. People stand in the bus for up to 2.8 hours, before up to 2 hours, and ski about 1 hour less.
    A longer wait brings few more people and costs more skiing.
- **Which station** (`IsBetter`, `IsFull`). People who drive go to the nearest station that is not full for cars. Without one they stay with the nearest. It is the same rule for the homes of
  step D and for drivers to the hill. For a driver, a station that is not on his way is no better than a full one.
  - A station counts only on a day on which its bus runs (`BusStop.DayRuns`, `Parks`). `DayRuns` is a fact of the whole day, also at night. Without it, homes are sent to a closed ski area
    or to a stop that is too far for a day. Then nobody asks them.
  - At most 400 buildings a day are asked at each station. Its own homes come first, and those from a full station get what is left.
    Homes for which the other station is not on the way to the hill count there too: the search does not know the lodges.
  - A station is full for cars when more walkers found no seat that day than people came by car. So it does not matter for the answer whether cars came at all.
    Without this, a station would be full with cars, open without them, and full again. Up to 4 people without a seat do not make it full. It opens after a day on which nobody is missing a seat.
  - `JudgeStations` decides at the end of a day, for the next one. After a load, or for a new station, nothing is known. Then the first walkers without a seat decide on the same day,
    when they are more than later runs can still take (`BusStop.CanTake`). A single bus that stands full can come back for more.
    Only then the homes change their station within a day, and only once. The next search for homes gives each home to one station. The rolls of the day are by household, so nobody gets a second chance.
  - In the model (`TwoStations`), a station with 5,143 people near it is full on every day after the first. The cars of both stations together go from 20 to 35 a day.
  - **Known limit.** With 600 people near the stop and 4 buses, all walkers find a seat. Nobody who chooses the bus gets one (see the table below).
    Such a station is not full, and the homes near it stay with it.
- **The drive** counts as 1.3 hours plus 15 minutes for each km (`DriveHours`).
  - In one jammed town (r487) 7 guests came when the last bus was gone. So each station learns how much sooner people set out (`LearnDrive`, not saved).
    A guest who misses the bus and needed longer than he was given adds 0.1. Each other one takes 0.03 away. So about 1 in 4 may miss the bus before people set out sooner.
  - The factor is from 1 to 1.25 (`MostSlow`), so at most about half an hour. It is `Offer.Spare` and moves only the time to set out.
    It counts neither for the way home nor for the wish to ski (`TripWorth`): nobody misses a bus then.
  - The game showed why (r487). A factor of 2.4 counted for the whole day, and the station went from 21 drivers to none. Nobody had 2 hours of skiing left, and the log said "no wish to ski".
    The model of that day (`SecondDay`) has 12 drivers with a factor of 1, 5 with 1.25, 2 with 1.5 and none with 2. Two buses leave less than two hours apart, and people are told only the next run.
  - After a day on which nobody was late, half of the extra time is forgotten, also when nobody came by car.
  - Who has too little time and would go with enough of it counts as too late in the log, and not as without a wish (`StaysHome`). It is the same for people who walk.
    A season pass holder among them may drive to the hill, as others whom the bus cannot take (`CannotRide`).
  - The first morning after a load knows nothing yet. Who gives up on the way teaches nothing.
  - Who finds no bus goes into the station, and his outing is over there: the station is no place for leisure. The game looks for another one for him, or he goes home (`LeisureSystem`, 1.7.0f1).
    His car is parked near, and he keeps it. He can still ski that day by a leisure decision of the game. Seen in the game: unverified.
  - The learned time of a car trip to the hill does not fit. It also holds the people who had a car and took the city's buses.
  - The plan counts `DriveHours` for the drive home in the evening.
  - The last bus waits for a driver as for everybody else, in his last 80 m on foot ("The last minutes"). While he is in the car, nobody can tell the hour.
    To wait for all who come within the half hour would add only 45 m.
- **A plan that fails** (step C, the person is busy at the hand-over) keeps no seat and no space. `ScheduleBus` fills `BusStops` again for each pass, from the claims.
  `HandPlans` adds the claim only when the plan was handed over, else `BusPlanDropped` also takes the driver out of `DriverSeen`.
- **People who cannot drive to the hill.** Step D asks homes within 3 km of a station that are not within the walk of a stop. One can drive to the hill from a home
  with a road lodge within the longest trip in Options that has a parking space (`DriveToHill`). People there are `Chooses`, all others `NoWay`. At most 400 buildings a day are asked for each station.
- **One adult of a household a day** by park and ride. Guests get off the evening bus one by one. The game would send the family of the driver home on foot, up to 3 km.
- **The trip** of a driver in step B is the game's own leisure decision, with the station as its target. The others travel like a season pass holder: `Leisure` and `TripNeeded` aimed at the station, and the game's own queue for a car (`HolderPlan.BusCar`).
  The game picks the road and the space. The claim has his group in `BusCar`: he should come by car and needs a space.
  The game may have no car for him. Then `BusCar` goes back to 0 when he sets out (`KeepsCar`). It can also choose a bus of the city for him although he has a car.
  So the card counts a guest only when he set out by car (`BusCar`) and his car is parked near the station (`SkiRiderSystem.NoteCar`).
  The car alone proves nothing. A guest who lives near the stop walks there, and his parked car can stand near his home.
  `BusCar` also goes back to 0 when his car is parked within 600 m of the station as he sets out. He may walk. If he drives those few hundred meters, the card misses him.
- **The spaces** are the game's own within 150 m, from the census of the lodge parking (`SkiLodgeParkingSystem.TryGetStation`). Drivers on the way count
  until they are at the hill. So a parked car counts twice for a while, and the station gets a car too few rather than one too many.
- **The evening.** The guest gets off without a target and the game sends him home. That search starts at his parked car (`ResidentAISystem.cs:3303-3320`).
  If he comes home another way, the game takes the car to his home once he is there with nothing to do, or asleep (`CitizenBehaviorSystem.ReleaseCar`, 1.7.0f1).
- **The parking lot goes away.** The game finds another space for each parked car, near it or near the home. With no space at all the car stays with its household, unseen,
  and has no keeper (`FixParkingLocationSystem.cs:1240-1273`, 1.7.0f1). Without a car the guest goes home by the ways of the city.
- **A car that is gone.** The game deletes a parked car only together with its household (`HouseholdAndCitizenRemoveSystem.cs:228-243`, 1.7.0f1). How long it stood there does not matter.
  A party of visitors without money for its hotel leaves in the evening (`TouristLeaveSystem`). One visitor of the party at the edge of the map is enough, and the whole household goes with its car.
  A household of the city goes when all its people are there (`HouseholdMoveAwaySystem`). The game does this to every parked car. The evening line counts these households.
- **The bus or the station goes away.** The guest goes home from the lodge by the ways of the city, and the car follows as above.
- **A driver who changes his mind.** `ResolveJob` ends his claim, and he still counts as the driver of his household until midnight. The others of the household can
  drive to the hill or go another day. A second car of a household whose first one may stand at the station would be worse.
- **A known gap.** With full lots at the hill, a guest who already keeps a parked car gets no ski day (`SkiDayTargets.Pick`, `NoPick`). So he is not asked for the station
  either. It was so before the station, and it hits only people whose free time starts with a car from an earlier trip. How many is unverified.
- **After a load.** The game saves who keeps which car. A guest whose car is parked within 600 m of a stop belongs to that stop (`SkiRiderSystem.StopOfCar`).
  The card does not count him: nobody knows any more whether he drove or walked to the stop. Only who drives at the load itself still counts (`DrivesNow`).
  His group is not saved either (`CarGuest.Loaded`). After a load nobody is asked to choose the bus until the guests at the hill have their claims back.
- The log lines are `SkiBus [cars]`: one with the morning lines, and one with the day line at 06:00 about the cars (`SkiRiderSystem.LookAtCars`). The morning line counts each group:
  who set out, and who parked near the station and arrived.
- **How many choose the bus** (`SkiBusParkTests.Morning`, mean of 20 mornings, buses with 80 seats, the far homes of one measured city with 2,597 people):

| People within the walk | 1 bus | 2 buses | 4 buses |
|---|---|---|---|
| 5,143 | 0 | 0 | 0 |
| 600 | 0 | 0 | 0 |
| 300 | 0 | 11 | 11 |
| 100 | 20 | 38 | 38 |
| 0, and 920 people in the far homes | 6 | 12 | 12 |

  Of 20 far households, 5 have one person and 6 have children. That part is an assumption. With 1 in 3 for every household the numbers differ by at most 2.

  With 5,143 people near the stop, the walkers fill all 320 seats. The same mornings without anybody who chooses the bus give everybody else the same ride.

## Routes

`SkiBusRouteRules`: up to three more stops ride along with the buses of one stop, the home. The home's fleet and timetable stay as they are. A call at a stop
on the way is a part of the ride, so such a bus reads `Up` or `Down`.

- **What the home's buses see.** `People.OnWay` is the number of people at the other stops for whom no bus on the way up has a seat. With them the bus is
  full earlier, another bus is due earlier, and the next run has fewer seats. Without other stops it is 0.
  Then each answer is the one from before (`bus answers`: a hash over 200,000 states, made on the build before the routes).
- **Who misses a bus on the road** needs a seat of the bus at the home (`People.Comes`, `CanCatch`). In the game (r473) two buses with free seats called at a stop, and
  53 people got there after them. Until then they counted as covered, and the home had sold their seats to 45 guests of its own. That made 98 people for 80 seats. A
  person counts for a bus only when he is at the stop before it leaves. For one in a car, or not out of the door yet, nobody can tell the hour. He does not count.
- **Full with the people further on.** The bus at the home still waits for its own guests who can be there by its latest hour, the one on the board (`AtStop`). Before,
  it left 15 minutes early, and 18 guests walked to an empty bay. When no other bus takes them, they have the first right to its seats (`SkiBusFleetRules.SeatsHere`).
  With another bus at the stop, or one that is down in time, the full bus leaves at once.
- **The last minutes.** After its latest hour the last bus waits for a guest who is nearly there: 80 m on foot (`LastStand`, 20 minutes). That is 60 m to a station and 20 m
  on to its farthest bay. It waits up to half an hour (`LastWait`), but never so long that it comes too late to the hill (`MostWait`). The board keeps its hour.
  - In r475 the limit was a quarter of an hour. The last bus, named 06:55, left at 07:10 while three guests were on the walk to its bay, and a fourth came later.
  - A quarter of an hour was too short for two reasons. The hour of a bus on the road can be a quarter of an hour too early (`Kept.Drift`).
    Until the bus is there, people are told the later one. And since the guests walk on to the bay, their way is up to 20 m longer: 5 minutes. When a guest sets out late, he is later still.
  - A guest cannot hold the bus by standing still. The door watch takes one who has not moved for 7 minutes aboard (`DoorStallFrames`).
- **The way on to the bay** (`SkiBusStationPlan.OnM`): 6, 14 and 21 m for bay 2, 3 and 4. A straight line to the middle of the station does not have these meters. Bay 1 has none.
  - A guest on his way counts it for the bay of his bus (`BusWalker.OnM`). On the lot it is the rest of his way.
  - The plan counts it for the farthest bay, because nobody knows the bay so early. It does not count where the bus can wait for those minutes (`Offer.Waits`).
    To count it for every bus cost up to 4 % of the rides at a stop with its own buses, and helped nobody there.
  - In the model all buses stand in bay 4, and people come up to 12 minutes late. With a stop of its own the rides stay the same or grow by up to 1 %, and nobody finds the
    bay empty. On routes of two stops the rides go up or down by a few percent.
    Over all cases they are 0.45 % fewer (249,709 before, 248,590 now). The people without a bus or with a long wait went from 3,414 to 1,912 (`way to the bay`).
- **After a load** the last bus waits as on any day. A bus that stands at the stop starts its stand again, so it leaves later, not sooner. A guest of the save counts from the first look at him.
- **Seats.** One pool, so nobody is told to come without a seat. The bus comes later to a stop near the hill, so people there are asked last. In the first
  simulation four stops shared one bus, and 35, 22, 17 and 4 people got a seat. So each stop keeps an equal part of the seats while people
  ask there (`SeatsAt`). Now they are 21, 19, 20 and 18.
- **The wait at the home** is 0.5 h on a route with more stops (`Day.Hold`), not 1.5 h. With 1.5 h up to 6 percent of the people waited over 2 hours further on.
- **A bus that is on its way** still has seats for the stops ahead of it (`Passing`). People there who can walk to their stop in time take it, others get the
  next run from the home. This brought up to 21 percent more people than the next run alone (four stops, three buses: 207 a day, not 171).
  Longer waits at the home for later buses did not help. A bus drives past a stop where nobody waits or comes (`NextUp`, `NextDown`).
- **What people are told** (`OfferAt`): the bus is at a stop on the way when the home's part of the ride is over. The share of the way (`Share`) splits all learned
  times, so one ride teaches the times of all its stops.
- **The cost of a call:** 15 minutes on the way up (`CallHours`) and 2 minutes on the way home (`CallHomeHours`). The first estimate was 12 minutes for both. The log measures it
  (`SkiBus [call]`, `MeasureCall`): from 100 m before a stop to 100 m after it, less the time of these meters at the pace before. The game test r464 had normal wind. A call there
  cost 0.18 to 0.33 h on the way up and up to 0.06 h on the way home. In the next test it was 0.12 to 0.31 h up. The streets of the village were full that evening.
  So its numbers for the way home say nothing (-0.36 to 0.68 h, with a stand of 0.05 h at most). The way now has two lengths (`Both`), and the learned times of each direction grow by their own part.

`SkiCoachSystem.Route.cs` uses the rules in the game:

- **Saved:** `SkiBusRoute` on the stop that rides along, with the home and two flags. Without it a stop has its own buses, as in every save before 1.2. The order
  of the stops, the roads and the hours are memory only. A home that is gone, off the area or itself a rider does not count (`Resolve`).
- **A new station** has its own bus from the start: the price of the station includes it. Its link has no flag, so it never joins a route by itself.
- **A new stop** gets the flag `FlagUndecided`, once. Its roads to the other stops are searched one at a time (`TendLegs`). Then it joins the route that grows least,
  by half an hour at most, or it has its own bus (`DecideRoutes`). It gets no bus before that. After 4096 frames the known roads decide.
- **The player** can choose on the card (`ChooseRoute`). A detour of more than half an hour is allowed there, a fifth stop or a day without skiing is not.
- **A stop that rides along** owns no bus on the road. Its bought buses stay saved, cost nothing, and return when it has its own bus again.
- **A bus on its way** has a stop as its target (`Coach.Calls`) and its direction in `Coach.Up`. After a load the people aboard say the direction (`ReadWay`). A guest
  whose Leisure aims at a stop rides up. An empty bus goes home.
- **People who only ask** count for the next call too (`NextUp`). Far from the home nobody sets out before the bus has left there. A bus that calls only where
  people wait would drive past them.
- **Who can catch a bus on its way up** (`OnRoadOf`, `ToCall`). Right after a departure the game has no road for the bus yet. Then its next call is as far away as that part of the ride. The
  whole ride would count people as in time who are not, and their seats would be offered twice.
- **Who walks to his car** for park and ride is farther from the stop than `SkiBusPlanRules.WalkM`. When he comes is not known (`ComesIn`), so a bus that is full only by the people further on waits for him
  until its hour.
- **The rows in the hub** (`SkiBusTripRules`). People on the way to the stop who do not fit into the first bus are booked on the next ones (`Stop.Booked`, `Book`).
  A bus on the way down that they have filled has its row with 0 free seats before the bus of the board (`Stop.ComesNext`).
  The rows and the board also leave out the seats that the evening needs (`Stop.Room`). Without this a later bus shows free seats while people are told that there is none (`NoSeat`).
  Who can still have a seat on a later run is not in that number: he is told `Early`.
- **The departure board** (`SkiBusBoard`, `SkiBusBoardSystem`). Ten faces of the station show the next bus: its hour in steps of 5 minutes and its free seats. The
  digits are flat objects of the building, as on the lift towers. New seats show every quarter of an hour. No bus today or tomorrow: no digits.
  - **In town** (`SkiBusFleetRules.NextUp`) it is the bus that stands at the stop and takes people, with its own free seats. Else it is the next one. The hour is the latest one
    at which that run leaves, in full 5 minutes before it. The hub's card shows the same hour, and "Due now" when it has come. A stop that works has the verdict
    `NoBusRun`, never `None`: do not ask for `None`.
  - **The hour in town is a promise too** (`Stop.KeptUp`, `People.Named`). While that bus stands there, the hour never moves later. The bus leaves by it, also when its first
    guest set out late. The people are told no later hour (`SkiBusPlanRules.By`). The bus still waits for a guest who is nearly there (`LastWait`), and the hour stays. Before,
    the hour moved in three ways. It went from the first possible hour to the latest one. Without a guest it moved by a quarter of an hour, and on the road by 5 minutes.
  - **No run is planned** when nobody waits, comes or is aboard, except for the first run of the day. The parked bus leaves with its first guest, so no hour would be true. The
    board is dark, and the card says "When guests come". A bus that has just come keeps the hour that the board had for it. When nobody has come by then, the board is dark.
  - **The night before the first run** (r484). A bus came home in a traffic jam, and the board changed its hour about 40 times in two hours. The cause was `Offer.Sure`: the hour
    jumped between the plan (07:05) and the pace of the bus (09:50). Until the first run's latest hour the board now ignores the pace. It has the hour of the plan while the rest of
    the road leaves time for it. A change of less than half an hour does not show (`NightDrift`). The people are still told the offer with the pace.
  - **A bus on the road** has an estimate. It moves only when it is a quarter of an hour wrong (`Kept.Drift`). A stop on the way (`SkiBusRouteRules.NextAt`) has the hour of the first stop
    and the ride between them. The promise holds there only while the bus stands at that stop.
  - **It costs no rides.** `TownBoards` runs the same weeks with and without the board: 27 kinds of city, 6 to 450 skiers. The number of people brought is the same within 1 %. A bus
    that left at the full 5 minutes before its latest hour would bring 1 to 2 % fewer. So it keeps its exact hour, and leaves up to 5 minutes after the one on the board.
  - **At a drop-off** (`NextHome`) it is the first bus home of all stops whose buses end there. The hour is the one at which that bus plans to leave (`HomeBy`). When
    another bus takes the rest, that is an hour after the first guest is ready. On the last ride it is the hour when the last guest is ready. After a last call the
    guests have `CallHold`. It is never more than 8 hours after the first guest, or half an hour more with `LastHomeHold`. With no bus at the hill, the next run up of the board in town counts too.
    Without that, a guest who is there before the first bus gets the hour of a bus sent in the afternoon. The plans are `BusWalker.Until`, and a day ends within `EndsWithin` after its plan.
  - **The hour is a promise** (`SkiBusBoard.Kept`). While that bus stands there, the hour stays or moves to an earlier one, at least half an hour away. The bus leaves at that
    hour with those aboard, also when the first of them came late. Before it the bus leaves only when it is full, when all its guests are ready, or with a guest of 8 hours (see `GoesHome`).
    The last call does not wait for it. The hour is not saved.
  - **Why not the first possible hour.** Until r473 the board had the first hour at which the rules let the bus go. Then the bus stood there for hours, and the hour moved on
    with the clock. There were two causes. The seats of other buses were too few for all skiers, and a last call takes hours. A model of 4,000 days shows no cost in rides or
    seats. With the board 299,905 guests get home by bus, without it 299,742, after the same wait.
  - **The card of a drop-off** (`HillOf`, `SkiBusCardRules.DropOff`) reads the same stops as its board. It counts the stops that ride along too. It leaves out a stop without a way
    to the hill or with a ride that is too long. With a next bus home that leaves after the planned last one (guests who were late), the last one does not show. With no stop left the reason is `NoStop`. No open trail is no reason while a bus home is planned.
  - **Two stops with their own buses at one drop-off** (`SkiBusBoard.Next.First`). The board has the bus that stands there. A guess for a bus on its way shows only when no bus there has an hour.
  - **It never leaves guests behind** for whom no other bus can be there within 4 hours (`LeavesWith`). Then it stays. The other bus has left for town, or it has brought more guests.
    An hour that has passed stays for a quarter of an hour (`Kept.Past`). After that the board shows what is planned now, or it is dark. In town the hour stays while the bus can wait
    (`TownPast`), which is a little over half an hour.
  - **People who get off** count for the plan (`ComeUp`, `PeopleUp`). In r475 a bus came at 12:51 with 75 people. For a moment they were no longer on the way up and not yet at the
    hill. So the other bus seemed to have a seat for everybody, and the board moved from 16:00 to 13:25. That plan did not hold. The hour stayed on the board until the bus
    left at 15:57, after the last call at 14:30. The one guest sat in that bus all the time. `CourseOfDay` repeats that day: the board keeps an hour after 16:00.
  - **After the hour of the last bus** the one in town drives up for guests at the hill. Somebody who is still on the way to a stop does not hold it (`AtStop`). Before the first run of
    the day it waits for such people and takes them along.
  - **The board is dark** when nobody can tell the hour. No guest is at the hill, all their planned hours are over and none is ready, or the bus on its way is late. Before,
    it had 14:00 without a guest, and in the other cases an hour that moved on with the clock.
  - **With no bus at the hill** the hour is a guess from the ride times. A change of less than a quarter of an hour does not show (`Kept.Drift`).
  - Guests at the lodge do not fill a bus. While it has a seat left, one more sets out (`SkiBusStationPlan.Boards`). Before the hour on the board only those set out who are
    at the bus by then, unless it waits for all.
  - **One open case, before 14:00 only.** A bus can leave early because people in town ask for one more run. It takes the guests aboard along, before their hour. From 14:00 on
    no such run is worth it (`Worth`).
  - The log has one line `SkiBus [board]` for each station after a load, and one each time the shown hour changes. New seats alone write no line.
- **The digits of the board.** The board has a 24-hour clock. The digits glow: their archetype has the light buffers because their mesh has `EmissiveProperties`
  (`ObjectGeometryPrefab.GetArchetypeComponents`). Without power at the station they are dark (`ObjectInterpolateSystem.RequireElectricity`).
  - **Nobody in the game cares for `Secondary` objects of a building** (1.7.0f1). `SubObjectSystem` skips them. `SecondaryObjectSystem` makes, moves and deletes
    them, but its query leaves out `Building`. So `SkiBusBoardSystem` does these three things itself.
  - **Pointed at, selected or moved** (`Mirror`). `GenerateObjectsSystem` hides the station and makes a copy of it (`Temp`). `SubObjectHiddenSystem` then hides the
    digits too, and adds `Hidden` again when it is removed. The copy had no digits, so the board was empty while the player looked at the card. Now the copy gets
    its own digits: `Temp` with the real digit as `m_Original`, and the flags that `SecondaryObjectSystem.CreateSecondaryObject` hands down. They are written into
    `ModificationBarrier4B` when the copy is new or moves, and one frame after the digits of a station changed. A copy that only stands there costs nothing.
  - They have no `Animation` and no `InterpolatedTransform`, unlike the props of a copy. The sway of a dragged object grows as its height gets smaller
    (`AnimationUpdateSystem`, `m_PushFactor`), and a digit would swing through its board.
  - A station that is moved takes its digits along: `ApplyObjectsSystem` writes the place of the copy's digit to the real one.
  - **A building that goes** (`Clear`): its digits are deleted in the same frame, for a station and for a copy. `ToolClearSystem` leaves the objects of a copy to the
    sub-object systems. Before, the digits of a bulldozed station stayed in the air. A digit left by such a station in an old test city stays there.
- **Before a stop is placed** (`SkiCoachSystem.Preview`, `SkiBusRidePreviewSystem`, `SkiBusPreviewRules`). A line at the cursor says whose buses the new stop would
  have and how long the ride is. The stop on the cursor is a `Stop` without an entity. Its road searches end at the street in front of it. They come from the hill
  and from the stops of the two nearest routes, at most 7 in one batch. The next batch waits for the answers of the last one. The same street is never searched twice. The
  decision is that of `DecideRoutes`. A second line comes when a longer route costs each bus a run (`SkiBusRideRules.RunsUp`). The number is the most that the
  timetable allows, without waits. The path search also runs while the game is paused, but the roads between standing stops need a running game. The first 40 answers
  of a session have a log line `SkiBus [preview]`.
- **On the map** (`SkiBusRoadOverlaySystem`). While a stop is selected, a turquoise line shows the lanes that the road searches found (`RoadOf`). A dot marks each stop,
  and the large dot is the home. A bus in traffic can take another road. The stops have no numbers: the game's overlay draws no text.
- **A stop that is removed.** Who waits there walks home. Who rides, skis or waits for the way home gets off at the next stop of the bus (`HeirOf`). A guest on the way home in a save
  does not know his stop. He gets off at the stop of the route that is nearest to his home.

## No road to the target

A search without an answer sets `PathFlags.Failed`, and the AI removes a dummy with that mark at once (`TransportCarAISystem.cs:352-363`).

**A wreck closes the only road.** A vehicle without `Moving` blocks its lane for the pathfinder (`LaneDataSystem.CheckBlockage`, `RuleFlags.HasBlockage`). A
wreck stays 14,400 frames (1.32 h). A hail storm leaves many wrecks at the same moment. In the third game test the coaches had no road for 1.0 to 1.3 h
after each storm. This also held for a coach at the lodge without an accident of its own. The end of each wait fits the end of the wrecks. The game's own
search for its bus lines ignores this rule (`RoutePathSystem`), the search of a vehicle does not (`FindNewPath`).

- The job takes `Failed` away and sets `Pending`. So the coach waits as during any search. A save turns `Pending` into a new search.
- `TendRoad` then searches at once with `HasBlockage` ignored and gives the coach that path. The game's search comes first, so a way around is found first.
- So the coach drives up to the wreck during the wait. Often the wreck is gone when it comes there.
- **It never drives through a wreck** (`WaitAtWreck`). In front of a standing obstacle the navigation sets `IsBlocked`. With all lanes of the direction closed
  it then drops the path (`CarNavigationSystem.UpdateNavigationLanes`), and no car of the game passes. The job takes the flag away, so the coach keeps its
  path and stands behind the wreck. With a free lane beside it the navigation changes lanes, as for each car. The game removes each wreck
  after 1.32 h at the latest, and the coach drives on.
- During that wait the coach is not in time for anybody (`CanDrive`), and the jam rule leaves it on the road.
- When this search has no answer either, the coach stands on a lane that leads nowhere. After an accident the game takes the nearest lane within 100 m, and
  that can be a parking lot or another private net. So `TendRoad` first searches from the last lane that the coach drove on (`Coach.Road`). The job writes that lane down
  while the coach has a road ahead. It is the lane of the whole direction, since a search knows no other. The game empties the lane of a vehicle
  out of control (`CarNavigationSystem.UpdateOutOfControl`). So after a load in the accident this lane is not known, and the next point holds.
- After that the search starts from the 6 nearest road pieces within 100 m, nearest first, highways included. A piece on a bridge above the lane it drove
  on, or below it, comes last (`IsLevel`). Before, highways and those pieces did not count. A coach that slid 35 m into a field then had no piece at all.
- With an answer the coach goes on from the start of that road (`Seat`), with its people, at most 3 times in a ride. A new accident starts that count again.
- **A new lane never by an empty `CarCurrentLane`.** The navigation takes a vehicle off a lane's `LaneObject` list only when it sees the old lane there. With an
  empty one the list kept the coach, and cars waited for a coach that was gone. The job keeps the lanes and sets `Obsolete` (`Again`).
- A stop whose curb lane has no road to it gets each ride by the second search, to the other side of the street. Such a ride teaches the timetable.
- Without an answer from those pieces too, the road is really missing. The coach looks again each 0.25 h (`RoadAgain`). After 3 h (`RoadGiveUp`) the
  system removes it. Its people wait at their stop, or get off there when they ride home. Nobody comes out where the coach stood. The next coach is a new one
  from the hill, and it does not go to that place.
- An accident during `Pending` clears the mark (nobody would search after it).
- The road search of a new coach ignores wrecks too.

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

### At the stop

In the player test r483 the first bus of a new stop was made at the hill. It needed 6.7 hours through a jam, so the first day brought nobody. The player has paid for that bus. So it
starts where it will stand for the night.

- **When** (`SkiBusFleetRules.StartNow`): the ski area is open and a place of the stop is free. The buses on the road have seats for every guest at the hill.
  Or a bus from the stop can still be there before the last one leaves (`TakesHome`). Before r484 only the buses at the hill counted, and a bought bus could stay away for hours without a word.
  In three cases it comes from the hill. Guests wait there now and no other bus takes them. It has gone into the lodge before (`Stop.InLodge`, not saved). The stop has no place of its own.
- **Roads** (`SkiBusFleetRules.Roads`). This start needs no road search. So a cut road was not seen: the bus was removed after 3 hours, and a new one appeared, again and again.
  Now the stop searches itself after a bus was removed for a missing road. It takes the direction in which that bus drove. Without a road no bus starts at the stop, nobody is sent there,
  and the hub says why. The search goes on every 1.5 hours, also when all buses are on the road. A found road, or a bus that comes to its end, clears it.
- **How** (`MakeBusJob`): the components of a bus from the hill, but no `Unspawned` and no `TripSource`. `CarCurrentLane` is the stop with `TransformTarget` and `EndReached`, as of each bus
  that stands there. `InitializeSystem` keeps the `Transform` then (1.7.0f1). With `Unspawned` it would stay invisible: `CheckUnspawned` never removes that from a vehicle on a
  `TransformTarget` lane.
- **Not in another vehicle.** The job tests the body of the bus (`SkiBusPlaceRules.Touch`) against other vehicles. It reads the lanes of that road piece and of its two ends (`LaneObject`).
  It also reads the moving search tree, which has the vehicles beside the road. Parked cars go first: the curb is kept free while the stop works. With a vehicle there it looks again in the next
  tick. After half an hour (`StartWaitFrames`) the bus comes from the hill, until midnight.
- **The first tick.** Nobody knows the new entity yet, so the job finds its place under the stop's key (`GiveNewPlaces`). Without it, the navigation would lead the bus to the front of the
  building. In `ReadRows` it counts as arrived without a ride, so it teaches the timetable nothing.
- A new station waits for the lanes of its bays, up to two looks of `FindBays`.

### At the hill

Vanilla never makes a vehicle before its path (`RandomTrafficDispatchSystem.cs:223-310`). A probe entity (`PathInformation` + `PathElement` +
`LivePath`) gets the answer. `PathfindJobs.cs:1237-1266` writes the buffer, clears `Pending` and sets `m_Origin` (null = no road). The first
answer of a stop gives its ride times. A later one, when a coach is due, gives the coach its path. Then the
system adds the components of `TransportVehicleSelectData.cs:168-177` plus `TrafficSpawnerAISystem.cs:368-397` through `EndFrameBarrier`. It
adds `Game.Routes.Color` for the color (`TransportCarAISystem.cs:1101-1104`).

The coach starts at the hill end with the stop as its target. `InitializeRoadVehicle` (`Game.Vehicles/InitializeSystem.cs:606`, 1.7.0f1) places it
through `TripSource` at a lodge. A road edge has none of the parts it looks for, so the coach keeps the `Transform` set at creation: the middle of
the edge.

## The number of people that the game shows

Our guests do not sit in the vehicle's `Passenger` buffer. For a vehicle with `DummyTraffic` the game draws a number from its `PseudoRandomSeed`: `PassengersSection.cs:166-180` for the panel
(plus pets) and `BatchDataSystem.cs:660-690` for the lit windows (1.7.0f1). The panel showed 72 people in an empty bus. So `TellGame` writes the seed whose draw is the number aboard,
with no pets, when that number changes. `SkiBusSeedRules` finds one per number in the 65,536 seeds, once per load. ResortBatch "bus seed" replays both readers.

- **The color** does not depend on the seed (`Game.Routes.Color`).
- **The windows** (`kBuildingState`): the game writes them when the bus comes near the camera or gets `Updated`, not when the seed changes. So nothing flickers. The pattern can be another
  one at the next look.
- **The lights** (`kLightState`): the seed moves the hour of dusk at which a vehicle switches its lights on, by at most 0.05 of the light. A bus that loads just then can switch them once.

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
- `SkiBus [late]`: a bus is on the road much longer than its learned time (`IsStuck`: half as much again, and at least an hour). Or that has cost today's first run (`LosesDay`). The hub says
  both (`BusStuck`, `BusWhyNot.Traffic`).
  - Before a ride has taught that time, it is only a guess. Then the margin is wider: two and a half times the guess, and at least 2 hours more. A bus in an accident, without a
    road or without its parts does not count.
  - A load does not say whether today's first run has left. People on their way up, or guests at the hill, say it (`HasRunUp`, on the day of the load).
- `SkiBus [plan]`: at 14:00, the ride home that the plans allow for, when it has changed.
- `Coach [spawn]`: at the stop with its place, or from the hill.
- `SkiBus [run]` (each ride with its hours, what was expected, its jams, the people and their longest wait), `SkiBus [removed]`, `SkiBus [lost]`.
- `SkiBus [morning]`: one per stop and morning. How many people live within the walk, were free and awake, planned, set out, boarded and arrived, and why
  the others did not go. Each person counts once, at the last test that person reached.
  It also says what became of those without a ride. They came to the stop when no bus was left for that day, or they did something else on the way. Others waited
  at the stop and walked home.
- `SkiBus [cars]`: one per station and morning. How many drivers to the hill were looked at, and how many of them each test stopped (`DriverAnswer`). How many set
  out and arrived, and the parking spaces near the station. Then the same for the homes that cannot drive to the hill (`CarAnswer`). Each person counts once, at the
  last test that person reached. "Not looked at" means that no bus was still to come.
- `SkiBus [cars]` with "the evening": how many guests came to the stop by car, and what became of the cars.
- `SkiBus [accident]`: the clock, the place and the name of the event, and when the coach drives on. `SkiBus [no road]`: the same for a missing road.
- `SkiBus [road]` with a bus: a wreck closes its road, it waits behind the wreck, or the road is free again.
- `SkiBus [places]`: how many buses have room at a building. `SkiBus [buy]`, `[sell]`, `[refused]`: a change of the number of buses.
- `SkiBus [stopped]`: the coach is there without the parts it drives with.
- `SkiBus [route]`: whose buses call where, a road between two stops, what a new stop chose, and what the player chose. `SkiBus [call]`: the time that a call cost.
- `SkiBus [day]`: one per stop, at 06:00. How many got off at the hill, stayed 2 hours and waited for the coach home. How many came home with it and without it. In
  brackets: what the game had planned for those who waited, and how the others left.
- `SkiBus [people]`: a coach, a stop or a lodge is gone, or no coach comes, and what its people do.
- `SkiBus [last call]`: how many guests end their day for the coach home. The mod also sets their `LeisureSeekerCooldown`. Without it the game can look for
  a new leisure for them right there. A coach with 78 people once waited 6 hours, long after the call.
- `SkiBus [left]`: a guest who leaves the hill without the coach, and the hours since he got off and since the last call. At most five for each stop and day.
- `SkiBus [turn]`: a coach with a new target, and why.
- `SkiBus [jam]`: the clock, the place, the blocked vehicles ahead and whether there is a ring. There are three lines. The game wants to remove
  the coach (again only after 100 m). It leaves the traffic. It is back on the road.
- `Coach [off]`: prefab missing. This session has no coach.
- `Coach [no road]`: the probe failed. It retries every 16384 frames.
- `Coach [probe]`: no answer in 2048 frames. The system retries.
